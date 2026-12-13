using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hyperway.Input;
using UnityEngine;

namespace Hyperway.World
{
    // Development replay. Only movement/look commands reach the motor. A missed
    // waypoint fails the run. All media comes from the active Player back buffer.
    public sealed partial class JunctionRecording : MonoBehaviour
    {
        private M0Corridor _route;
        private string _output;
        private Texture2D _frame;
        private int _index;
        private bool _filming;
        private bool _inspectWalls;
        private Color32 _clearPixel;
        private bool _done;
        private bool _captureVideo;
        public string Result { get; private set; }
        private string _still;
        private float _lastError;
        private string _leg;
        private readonly List<string> _checks = new List<string>();
        private readonly WaitForEndOfFrame _end = new WaitForEndOfFrame();
        private Vector3 Position => _route.World.Explorer.position;

        private Vector3 P(int i, float x, float z) => _route.Junction.Point(i, x, 0, z);

        private static readonly Vector3 Hub = new Vector3(0, 0, 0);

        public void Begin(
            M0Corridor route,
            string output,
            bool full = false,
            bool captureVideo = true
        )
        {
            _route = route;
            _output = output;
            _captureVideo = captureVideo;
            Directory.CreateDirectory(Path.Combine(output, "frames"));
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--crossing-benchmark") >= 0)
            {
                // Capture mode fixes the simulation clock. Measure actual rendered
                // frame times instead and keep recording I/O outside each sample.
                StartCoroutine(Guard(BenchmarkCrossings()));
                return;
            }
            Time.captureFramerate = 20;
            StartCoroutine(Guard(Capture()));
            StartCoroutine(
                Guard(
                    Array.IndexOf(Environment.GetCommandLineArgs(), "--space-samples") >= 0
                        ? SampleWorlds()
                    : _route.Junction.Layout != null && !full ? LayoutFlight()
                    : full ? Explore()
                    : Travel()
                )
            );
        }

        // Unity otherwise stops only the failing nested iterator and leaves the
        // unattended Player open. Drive each nested replay under one failure boundary.
        private IEnumerator Guard(IEnumerator root, Action update = null)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(root);
            try
            {
                while (stack.Count > 0 && !_done)
                {
                    var iterator = stack.Peek();
                    object instruction = null;
                    bool more = false;
                    try
                    {
                        update?.Invoke();
                        more = iterator.MoveNext();
                        if (more)
                            instruction = iterator.Current;
                    }
                    catch (Exception error)
                    {
                        if (!_done)
                        {
                            Debug.LogException(error);
                            Finish(error.Message);
                        }
                    }
                    if (_done)
                        yield break;
                    if (!more)
                    {
                        stack.Pop();
                        (iterator as IDisposable)?.Dispose();
                    }
                    else if (
                        instruction is IEnumerator nested
                        && !(instruction is CustomYieldInstruction)
                    )
                        stack.Push(nested);
                    else
                        yield return instruction;
                }
            }
            finally
            {
                while (stack.Count > 0)
                    (stack.Pop() as IDisposable)?.Dispose();
            }
        }

        // Test poses use the authored sites' metre frame. Players retain free movement.
        private static Vector3 Subject(int site) =>
            site == 0 ? new Vector3(0, 11, 4)
            : site == 1 ? new Vector3(-2, 3, -10)
            : new Vector3(1.2f, 2.4f, -4.2f);

        private static Vector3 ExteriorEye(int site) =>
            site == 0 ? new Vector3(43, 18, 40)
            : site == 1 ? new Vector3(5, 11, 39)
            : new Vector3(0, 7, 32);

        private static Vector3 RaisedEye(int site) =>
            site == 0 ? new Vector3(32, 27, 29)
            : site == 1 ? new Vector3(8, 19, 19)
            : new Vector3(.8f, 9, 7.5f);

        // Optional engineering replay. XYZ triplets are the centre of the
        // authored shore path in Blender metres, sampled from front to rear.
        private static Vector3[] ReadCourtRoute(string option)
        {
            var args = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(args, option);
            if (flag < 0)
                return Array.Empty<Vector3>();
            if (flag + 1 >= args.Length)
                throw new ArgumentException("Missing court route sample file");
            var points = new List<Vector3>();
            foreach (string line in File.ReadAllLines(args[flag + 1]))
            {
                var row = line.Trim();
                if (
                    row == "x,y,z"
                    || row.Length == 0
                    || row.StartsWith("#", StringComparison.Ordinal)
                )
                    continue;
                var fields = row.Split(',');
                if (fields.Length != 3)
                    throw new InvalidDataException("Court route requires Blender X,Y,Z metres");
                var culture = System.Globalization.CultureInfo.InvariantCulture;
                float x = float.Parse(fields[0], culture);
                float y = float.Parse(fields[1], culture);
                float z = float.Parse(fields[2], culture);
                points.Add(new Vector3(-x, z, -y));
            }
            if (points.Count < 3)
                throw new InvalidDataException("Missing front, middle or rear route samples");
            return points.ToArray();
        }

        private static bool IsCourtRoad(Collider part)
        {
            string name = part.name;
            return name.StartsWith("ruin.processional-way", StringComparison.Ordinal)
                || name.StartsWith("ruin.bridge.", StringComparison.Ordinal);
        }

        private void CheckCourtFooting(Transform frame, int stage, Vector3[] track)
        {
            if (track.Length == 0)
                return;
            int steps = 0;
            int mask = 1 << DestinationHistory.RenderLayer(2, stage);
            for (int i = 1; i < track.Length; i++)
            {
                int samples = Mathf.Max(
                    1,
                    Mathf.CeilToInt(Vector3.Distance(track[i - 1], track[i]) / .20f)
                );
                for (int j = 0; j <= samples; j++)
                {
                    Vector3 p = Vector3.Lerp(track[i - 1], track[i], (float)j / samples);
                    var start = frame.TransformPoint(p + Vector3.up * .62f);
                    if (
                        !UnityEngine.Physics.SphereCast(
                            start,
                            .16f,
                            -frame.up,
                            out var hit,
                            1.15f,
                            mask,
                            QueryTriggerInteraction.Ignore
                        )
                        || !IsCourtRoad(hit.collider)
                        || Vector3.Dot(hit.normal, frame.up) < .50f
                    )
                        Fail(
                            $"Court path obstructed or missing at {p} in epoch {stage}: {hit.collider?.name}"
                        );
                    steps++;
                }
            }
            _checks.Add(
                $"Court walking surface: epoch {stage}, {steps} supported probes at <=0.20 m spacing"
            );
        }

        private IEnumerator WalkCourt(NodeSpace node, Vector3[] local, bool stairs = false)
        {
            Vector3 At(int index) => node.Frame.TransformPoint(local[index]);
            Vector3 direction = Vector3.ProjectOnPlane(At(1) - At(0), Vector3.up);
            var body = _route.World.Explorer;
            if (
                !_route.World.EnterAt(
                    node.Id,
                    At(0) + Vector3.up * 1.04f,
                    Quaternion.LookRotation(direction.normalized),
                    false
                )
            )
                Fail("could not begin ground traversal at the front stone fin");
            body.velocity = Vector3.zero;
            _route.Motor.ResetLook();
            _route.Motor.ClearIntent();
            yield return null;
            if (
                Vector3.Dot(
                    body.GetComponent<Hyperway.Physics.GravityBody>().CurrentAcceleration,
                    Vector3.down
                ) < .5f
            )
                Fail("ground traversal requires native gravity");
            float length = 0;
            if (stairs)
            {
                // Look from the approach at the actual five stone treads before climbing.
                yield return Look(At(local.Length - 1) + Vector3.up * .15f, "ruin-original-steps");
                bool tread = false;
                int layerMask = 1 << DestinationHistory.RenderLayer(2, 2);
                foreach (Vector3 point in local)
                {
                    if (
                        UnityEngine.Physics.Raycast(
                            node.Frame.TransformPoint(point) + Vector3.up * .75f,
                            Vector3.down,
                            out var contact,
                            1.1f,
                            layerMask,
                            QueryTriggerInteraction.Ignore
                        )
                        && contact.collider.name.StartsWith(
                            "ruin.bridge.stair",
                            StringComparison.Ordinal
                        )
                    )
                        tread = true;
                }
                if (!tread)
                    Fail("missing original stone stair at the first fin");
            }
            for (int i = 1; i < local.Length; i++)
            {
                Vector3 target = At(i);
                float leg = Vector3.Distance(local[i - 1], local[i]);
                if (!stairs && i == local.Length / 2)
                    yield return Look(
                        At(Mathf.Min(i + 3, local.Length - 1)) + Vector3.up * .60f,
                        "ruin-road-mid"
                    );
                length += leg;
                float timeout = Time.time + 3.2f + leg * 2;
                while (true)
                {
                    Vector3 delta = target - body.position;
                    Vector3 flat = Vector3.ProjectOnPlane(delta, Vector3.up);
                    if (flat.magnitude < .22f)
                        break;
                    if (Time.time > timeout || Mathf.Abs(delta.y + .90f) > .85f)
                        Fail(
                            $"Ground walk left the shore path at sample {i}, local foot "
                                + node.Frame.InverseTransformPoint(body.position - Vector3.up * .9f)
                        );
                    var aim = flat.normalized;
                    var heading = Vector3
                        .ProjectOnPlane(body.transform.forward, Vector3.up)
                        .normalized;
                    var right = Vector3.Cross(Vector3.up, heading);
                    var movement = new Vector2(Vector3.Dot(aim, right), Vector3.Dot(aim, heading));
                    _route.Motor.Read(
                        new OperationIntent(movement * .78f, Vector2.zero),
                        Time.deltaTime,
                        Vector2.zero
                    );
                    yield return null;
                }
            }
            _route.Motor.ClearIntent();
            if (stairs)
            {
                for (int tick = 0; tick < 12; tick++)
                    yield return new WaitForFixedUpdate();
                Vector3 foot = body.position - Vector3.up * .90f;
                int mask = 1 << DestinationHistory.RenderLayer(2, 2);
                if (
                    !UnityEngine.Physics.Raycast(
                        body.position,
                        Vector3.down,
                        out var floor,
                        1.15f,
                        mask,
                        QueryTriggerInteraction.Ignore
                    )
                    || floor.collider.name != "ruin.bridge.deck"
                    || Mathf.Abs(foot.y - floor.point.y) > .16f
                    || foot.y - At(0).y < .65f
                )
                    Fail(
                        "the explorer did not land on the original bridge after climbing the five stone steps"
                    );
                yield return Look(At(0), "ruin-stair-landing");
                _checks.Add(
                    $"Ground motor climbed original front steps to the native bridge deck, {length:F1} m"
                );
                yield break;
            }
            yield return Look(At(local.Length / 2) + Vector3.up * 1.2f, "ruin-road-return-view");
            _checks.Add(
                $"Ground motor walked {length:F1} m between the three fin roots with native gravity"
            );
        }

        private void CheckTidalAge(Transform datum, Transform frame, int age)
        {
            var original = datum.GetComponentsInChildren<MeshFilter>(true);
            var current = frame.GetComponentsInChildren<MeshFilter>(true);
            int fins = 0;
            foreach (var part in current)
            {
                if (!part.gameObject.activeSelf || part.sharedMesh == null)
                    continue;
                bool fin = part.name.EndsWith("-fin", StringComparison.Ordinal);
                bool deck = part.name == "ruin.bridge.deck" || part.name == "ruin.bridge.stair";
                bool shore = part.name == "ruin.processional-way.cliff-walk";
                if (!(fin || deck || shore))
                    continue;
                var source = Array.Find(original, f => f.name == part.name);
                if (source == null || source.sharedMesh != part.sharedMesh)
                    Fail("court age lost its original stone " + part.name);
                var centre = part.sharedMesh.bounds.center;
                var a = datum.InverseTransformPoint(source.transform.TransformPoint(centre));
                var b = frame.InverseTransformPoint(part.transform.TransformPoint(centre));
                float expected =
                    shore ? 0
                    : age == 3 ? .36f
                    : age == 4 ? .82f
                    : age == 5 ? 1.45f
                    : 0;
                if (
                    Vector3.Distance(a + Vector3.down * expected, b) > .006f
                    || Quaternion.Angle(
                        Quaternion.Inverse(datum.rotation) * source.transform.rotation,
                        Quaternion.Inverse(frame.rotation) * part.transform.rotation
                    ) > .02f
                    || part.GetComponent<MeshCollider>()?.sharedMesh != part.sharedMesh
                )
                    Fail(
                        "court age changed stone attitude, footing or collision "
                            + age
                            + " "
                            + part.name
                    );
                if (fin)
                    fins++;
            }
            if (fins != 3)
                Fail("missing tidal fin at age " + age);
            _checks.Add(
                $"Court epoch {age}: three translated fins, original attitude, shore datum and matching colliders"
            );
        }

        private void CheckGatePaving(Transform frame, int age)
        {
            var parts = frame.GetComponentsInChildren<MeshRenderer>(true);
            var ground = Array.Find(parts, r => r.name == "Ground and distant slopes");
            var road = Array.Find(parts, r => r.name == "yongdingmen.interval.road-surface");
            var trees = Array.Find(parts, r => r.name == "Gate tree crowns");
            if (
                !ground
                || !road
                || !trees
                || !trees.gameObject.activeInHierarchy
                || Array.Exists(road.sharedMaterials, material => material != ground.sharedMaterial)
                || road.GetComponent<MeshCollider>() == null
            )
                Fail(
                    $"gate epoch {age}: ground={ground}, road={road}, trees={trees}, active={trees && trees.gameObject.activeInHierarchy}, collider={road && road.GetComponent<MeshCollider>()}"
                );
            var placement = new MaterialPropertyBlock();
            ground.GetPropertyBlock(placement);
            var origin = placement.GetMatrix("_GateWorldToLocal").MultiplyPoint3x4(frame.position);
            if (origin.magnitude > .01f)
                Fail("gate paving phase is not registered in native metres");
            _checks.Add(
                $"Gate epoch {age}: centre paving and avenue use one material in site metres; trees in playable scene"
            );
        }

        private void CheckCompleteDestination(Transform frame, int site, int age, HistoryPeek peek)
        {
            var worlds = frame.GetComponentsInChildren<DestinationEnvironment>(true);
            if (worlds.Length != 1 || !worlds[0].gameObject.activeInHierarchy)
                Fail("missing or duplicate complete world " + peek.Target);
            var required =
                site == 0
                    ? new[]
                    {
                        "Ground and distant slopes",
                        "Gate tree crowns",
                        "Gate tree trunks",
                        age == 2 ? "yongdingmen.interval.road-surface"
                        : age < 2 ? "yongdingmen.original.pavilion-bay-4"
                        : "yongdingmen.reconstruction.pavilion-bay-4",
                    }
                : site == 1
                    ? new[]
                    {
                        "station.gallery.panorama-glass",
                        "Sealed gallery inner liner",
                        "station.gallery.pressure-arc",
                    }
                : new[]
                {
                    "ruin.tide-court.west-fin",
                    "ruin.processional-way.cliff-walk",
                    "ruin.tide-court.tidal-flow",
                    "Water beyond the tidal banks",
                };
            var parts = worlds[0].GetComponentsInChildren<Renderer>();
            int layer = DestinationHistory.RenderLayer(site, age);
            foreach (string name in required)
            {
                var part = Array.Find(parts, r => r.name == name);
                var mesh = part is SkinnedMeshRenderer skin
                    ? skin.sharedMesh
                    : part?.GetComponent<MeshFilter>()?.sharedMesh;
                if (
                    !part
                    || !part.enabled
                    || part.gameObject.layer != layer
                    || !mesh
                    || Array.Exists(part.sharedMaterials, material => !material || !material.shader)
                )
                    Fail("incomplete prepared destination " + peek.Target + " " + name);
            }
            if (!peek.SceneCamera || (peek.SceneCamera.cullingMask & (1 << layer)) == 0)
                Fail("camera cannot see complete destination " + peek.Target);
            _checks.Add("Complete destination ready before face draw: " + peek.Target);
        }

        private IEnumerator FrameWorldPose(Vector3 eye, Vector3 target, string name)
        {
            var layout = _route.Junction.Layout;
            Vector3 absoluteTarget = target;
            eye -= layout.OriginOffset;
            target -= layout.OriginOffset;
            layout.Follow(eye);
            UnityEngine.Physics.SyncTransforms();
            eye = ClearEye(eye, target, layout);
            var heading = Vector3.ProjectOnPlane(target - eye, Vector3.up);
            if (
                !_route.World.EnterAt(
                    M0Corridor.Origin,
                    eye - Vector3.up * .75f,
                    Quaternion.LookRotation(heading),
                    false
                )
            )
                Fail("inspection position");
            _route.World.Explorer.velocity = Vector3.zero;
            _route.Motor.ResetLook();
            yield return new WaitForFixedUpdate();
            yield return Look(absoluteTarget - layout.OriginOffset, name);
        }

        private IEnumerator BenchmarkCrossings()
        {
            yield return null;
            _inspectWalls = true;
            var layout = _route.Junction.Layout;
            bool measureCached =
                Array.IndexOf(Environment.GetCommandLineArgs(), "--measure-face-cost") >= 0;
            var pair = (layout.SliceCenter(0) + layout.SliceCenter(1)) * .5f;
            var station = layout.SliceCenter(1);
            yield return Measure(
                "two-sites-1",
                pair - layout.Normal * 187 + layout.Upright * 66,
                pair + layout.Upright * 10
            );
            yield return Measure(
                "station-approach-0",
                station + (layout.Upright - layout.Normal * .38f).normalized * 144,
                station + layout.Upright * ReferenceFiberLayout.SliceHalf.y
            );
            Finish("passed");

            IEnumerator Measure(string name, Vector3 eye, Vector3 target)
            {
                yield return FrameWorldPose(eye, target, null);
                _route.Motor.ClearIntent();
                yield return _end;
                var camera = _route.View;
                _checks.Add(
                    FormattableString.Invariant(
                        $"{name} eye {camera.transform.position:F4} facing {camera.transform.forward:F6} FOV {camera.fieldOfView:F3}"
                    )
                );
                // A fully static view can legitimately submit zero new face draws after warm-up.
                // Verify the camera targets exist before comparing time-driven repaint costs.
                if (
                    !Resources
                        .FindObjectsOfTypeAll<Camera>()
                        .Any(face =>
                            DestinationFaceViews.IsWorldFace(face)
                            && face.targetTexture != null
                            && face.targetTexture.IsCreated()
                        )
                )
                    Fail("No initialized world-face texture at " + name);
                var screenshot = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(_output, name + ".png"), screenshot.EncodeToPNG());
                Destroy(screenshot);
                yield return Collect(name, false);
                if (measureCached)
                    yield return Collect(name + "-cached", true);
            }

            IEnumerator Collect(string name, bool useCachedFaces)
            {
                var metrics = new PlayerMetrics();
                DestinationFaceViews.HoldTimedRefresh = useCachedFaces;
                try
                {
                    float start = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - start < 40f)
                    {
                        yield return null;
                        metrics.Sample(Time.unscaledDeltaTime);
                    }
                }
                finally
                {
                    DestinationFaceViews.HoldTimedRefresh = false;
                    metrics.Finish();
                }
                var report = metrics.Result;
                if (
                    report.storedFrameSamples < 30
                    || (useCachedFaces && report.renderedWorldFaces != 0)
                )
                    Fail("insufficient or unexpected world-face samples at " + name);
                File.WriteAllText(
                    Path.Combine(_output, name + ".json"),
                    JsonUtility.ToJson(report, true)
                );
            }
        }

        private IEnumerator SampleWorlds()
        {
            yield return null;
            var layout = _route.Junction.Layout;
            _inspectWalls = true;
            var courtTrack = ReadCourtRoute("--court-route");
            var courtStairs = ReadCourtRoute("--court-stairs");
            int mostDetailed = 0;
            int bestCoverage = 0;
            IEnumerator Pose(Vector3 eye, Vector3 target, string name)
            {
                yield return FrameWorldPose(eye, target, name);
                if (name == null || name.Contains("control"))
                    yield break;
                var boxes = new Bounds(Vector3.zero, ReferenceFiberLayout.SliceHalf * 2);
                var visible = new HashSet<HistoryPeek>();
                var details = new List<string>();
                var hits = new int[3];
                for (int col = 0; col < 12; col++)
                for (int row = 0; row < 7; row++)
                {
                    var ray = _route.View.ViewportPointToRay(
                        new Vector3((col + .5f) / 12, (row + .5f) / 7, 0)
                    );
                    HistoryPeek closest = null;
                    float distance = float.PositiveInfinity;
                    foreach (var candidate in layout.Views)
                    {
                        var frame = candidate.transform;
                        if (
                            boxes.IntersectRay(
                                new Ray(
                                    frame.InverseTransformPoint(ray.origin),
                                    frame.InverseTransformDirection(ray.direction)
                                ),
                                out float t
                            )
                            && t >= 0
                            && t < distance
                        )
                        {
                            closest = candidate;
                            distance = t;
                        }
                    }
                    if (
                        closest == null
                        || distance < .1f
                        || UnityEngine.Physics.Raycast(ray, distance - .1f)
                    )
                        continue;
                    closest.ReadFaceDetail(
                        _route.View,
                        ray.GetPoint(distance),
                        out float pixels,
                        out int texels
                    );
                    if (pixels < 100 || pixels > 1800)
                        continue;
                    if (texels < Mathf.Min(1280, pixels) - 2)
                        Fail(
                            "under-resolved visible face at "
                                + name
                                + " "
                                + closest.Target
                                + " "
                                + texels
                                + "/"
                                + pixels
                                + " origin "
                                + ray.origin
                                + " hit "
                                + ray.GetPoint(distance)
                                + " local "
                                + closest.transform.InverseTransformPoint(ray.GetPoint(distance))
                        );
                    hits[closest.Site]++;
                    if (!visible.Add(closest))
                        continue;
                    details.Add($"{closest.Target} {pixels:F0}px / {texels} texels");
                }
                mostDetailed = Mathf.Max(mostDetailed, details.Count);
                Array.Sort(hits);
                int coverage = hits[1] * 100 + hits[2];
                if (coverage > bestCoverage && details.Count >= 2)
                {
                    bestCoverage = coverage;
                    _checks.Add(
                        "simultaneously visible at " + name + ": " + string.Join(", ", details)
                    );
                    _still = "multiple-worlds";
                    yield return null;
                }
            }
            var pair = (layout.SliceCenter(0) + layout.SliceCenter(1)) * .5f;
            for (int i = 0; i < 3; i++)
            {
                var eye = pair + layout.Normal * (-160 - 27 * i) + layout.Upright * (54 + 12 * i);
                yield return Pose(eye, pair + layout.Upright * 10, "two-sites-" + i);
            }
            foreach (int site in new[] { 2, 0, 1 })
            {
                var c = layout.SliceCenter(site);
                var space = layout.ClosestSpace(c);
                _route.Journey.PreparePeek(space);
                var nodeSpace = _route.World.Node(space.Target);
                Vector3 At(Vector3 point) =>
                    space.ExhibitPoint(nodeSpace.Frame.TransformPoint(point));
                var subject = At(Subject(site));
                var eye1 =
                    site == 1
                        ? c + layout.Upright * 59 - layout.Normal * 15
                        : At(ExteriorEye(site));
                var eye2 =
                    site == 1
                        ? c + layout.Upright * 47 - layout.Normal * 8 + layout.Across * 17
                        : At(RaisedEye(site));
                string place = HistoryJunction.Places[site];
                var up = Quaternion.Inverse(space.Mapping) * nodeSpace.Frame.up;
                var floorAngle = Vector3.Angle(up, layout.Upright);
                if (floorAngle > .05f)
                    Fail("scene floor tilted relative to the crossing at " + place);
                _checks.Add($"{place} floor normal vs crossing upright {floorAngle:F4} degrees");

                // Approach the exposed face of the same crossing on a straight line.
                // Record the same four fibre-plane points for image registration.
                var radial =
                    site == 0 ? -layout.Normal + layout.Upright * .14f
                    : site == 1 ? layout.Upright - layout.Normal * .38f
                    : layout.Across + layout.Upright * .13f;
                radial.Normalize();
                var faceHalf = ReferenceFiberLayout.SliceHalf;
                var centre =
                    site == 0 ? c - layout.Normal * faceHalf.z
                    : site == 1 ? c + layout.Upright * faceHalf.y
                    : c + layout.Across * faceHalf.x;
                var dx =
                    (site == 2 ? layout.Normal * faceHalf.z : layout.Across * faceHalf.x) * .63f;
                var dy =
                    (site == 1 ? layout.Normal * faceHalf.z : layout.Upright * faceHalf.y) * .60f;
                var coordinates = new List<string>();
                yield return Pose(c + radial * 144, centre, place + "-approach-0");
                var registered = space.ExhibitPoint(nodeSpace.Frame.TransformPoint(Subject(site)));
                void RegisterFace(int step)
                {
                    var values = new List<string>();
                    foreach (
                        var corner in new[]
                        {
                            centre - dx + dy,
                            centre + dx + dy,
                            centre + dx - dy,
                            centre - dx - dy,
                        }
                    )
                    {
                        Vector3 pt = _route.View.WorldToViewportPoint(corner);
                        values.Add(FormattableString.Invariant($"{pt.x:F7},{1f - pt.y:F7}"));
                    }
                    coordinates.Add(string.Join(" ", values));
                    if (
                        !_route.Journey.InHistory
                        || Vector3.Distance(
                            registered,
                            space.ExhibitPoint(nodeSpace.Frame.TransformPoint(Subject(site)))
                        ) > .003f
                        || Vector3.Distance(
                            space.MapPoint(_route.View.transform.position),
                            space.SceneCamera.transform.position
                        ) > .01f
                    )
                        Fail("optical world moved during approach " + place + step);
                }
                RegisterFace(0);
                int approach = 0;
                foreach (float dist in new[] { 118f, 95f, 76f })
                {
                    yield return Go(
                        c + radial * dist - Vector3.up * .75f,
                        centre,
                        "approach " + place
                    );
                    yield return Look(centre, place + "-approach-" + (++approach));
                    RegisterFace(approach);
                }
                File.WriteAllLines(Path.Combine(_output, place + "-face.txt"), coordinates);
                if (_route.Junction.AimedAt(_route.View) != space)
                    Fail("incorrect aimed epoch " + place);
                var seenWorld = nodeSpace.Frame.GetComponentInChildren<DestinationEnvironment>();
                Vector3 entry = Position;
                _route.Journey.Confirm();
                yield return null;
                yield return null;
                if (
                    !_route.World.Session.CurrentNode.Equals(space.Target)
                    || layout.gameObject.activeInHierarchy
                )
                    Fail("unconfirmed entry or fibers in native world " + place);
                if (
                    !seenWorld
                    || _route
                        .World.Node(space.Target)
                        .Frame.GetComponentInChildren<DestinationEnvironment>() != seenWorld
                )
                    Fail("entry replaced the complete destination " + place);
                _checks.Add(
                    "Entered the same live destination hierarchy seen at the crossing: " + place
                );
                yield return Look(
                    Position + Vector3.back * 10 + Vector3.up * 1.7f,
                    place + "-inside"
                );
                if (site == 2 && courtTrack.Length > 0)
                    yield return WalkCourt(nodeSpace, courtTrack);
                if (site == 2 && courtStairs.Length > 0)
                    yield return WalkCourt(nodeSpace, courtStairs, true);
                _route.Journey.Confirm();
                if (!_route.Journey.InHistory || Vector3.Distance(Position, entry) > .08f)
                    Fail("did not return to selected crossing " + place);
                yield return null;
                _checks.Add(
                    place
                        + " continuous approach, fixed site geometry and metrically mapped eye, explicit entry, isolated scene and return to the same pose"
                );
                yield return Pose(c + radial * 115, centre, null);
                space = layout.ClosestSpace(c);
                if (
                    !space
                    || !space.Target.Equals(nodeSpace.Id)
                    || Vector3.Distance(space.transform.position, c) > .08f
                )
                    Fail("canonical crossing changed before optical comparison: " + place);
                _route.Journey.PreparePeek(space);
                // Isolate the environment in the real destination at an unchanged player pose.
                // The stills include the normal fiber, depth and optical compositing passes.
                IEnumerator ContextControl(string name)
                {
                    var context = new List<Renderer>();
                    foreach (var part in nodeSpace.Frame.GetComponentsInChildren<Renderer>())
                    {
                        bool include =
                            site == 0
                                ? part.name == "Ground and distant slopes"
                                    || part.name == "Gate tree crowns"
                                    || part.name == "Gate tree trunks"
                            : site == 1
                                ? part.name == "Sealed gallery inner liner"
                                    || part.name.StartsWith(
                                        "station.gallery.",
                                        StringComparison.Ordinal
                                    )
                                    || part.name.StartsWith(
                                        "station.habitation.",
                                        StringComparison.Ordinal
                                    )
                            : part.name == "Water beyond the tidal banks"
                                || part.name.StartsWith("ruin.court.", StringComparison.Ordinal)
                                || part.name == "ruin.tide-court.tidal-flow";
                        if (include && part.enabled)
                            context.Add(part);
                    }
                    if (context.Count == 0)
                        Fail("missing environment for " + place);
                    try
                    {
                        foreach (var part in context)
                            part.enabled = false;
                        space.InvalidateWorld();
                        yield return null;
                        _still = name + "-control";
                        yield return null;
                    }
                    finally
                    {
                        foreach (var part in context)
                            part.enabled = true;
                        space.InvalidateWorld();
                    }
                }

                if (site == 0)
                {
                    yield return Pose(
                        ReferenceFiberLayout.Eye,
                        ReferenceFiberLayout.Eye + Vector3.forward * 50,
                        "gate-reference"
                    );
                    // Hold the same eye and independent worlds still, and suppress just the
                    // shared scene-light source to check its effect on both sides of the opening.
                    var lightAtlas = Shader.GetGlobalTexture("_HistorySceneLight");
                    if (lightAtlas == null)
                        Fail("missing scene-light atlas");
                    try
                    {
                        Shader.SetGlobalTexture("_HistorySceneLight", Texture2D.blackTexture);
                        yield return null;
                        _still = "gate-reference-source-control";
                        yield return null;
                    }
                    finally
                    {
                        Shader.SetGlobalTexture("_HistorySceneLight", lightAtlas);
                    }
                    var sight = new Ray(
                        space.transform.InverseTransformPoint(_route.View.transform.position),
                        space.transform.InverseTransformDirection(
                            (c - _route.View.transform.position).normalized
                        )
                    );
                    var bounds = new Bounds(Vector3.zero, ReferenceFiberLayout.SliceHalf * 2);
                    if (!bounds.IntersectRay(sight, out float entryDistance))
                        Fail("reference view misses the gate");
                    var entryPoint = space.transform.TransformPoint(sight.GetPoint(entryDistance));
                    var localEye = nodeSpace.Frame.InverseTransformPoint(
                        space.MapPoint(entryPoint)
                    );
                    float clearance =
                        localEye.y - DestinationEnvironment.GateSurface(localEye.x, localEye.z);
                    if (clearance < 1.5f)
                        Fail("gate surroundings viewed from below terrain at the reference pose");
                    _checks.Add($"Gate reference optical entrance above terrain {clearance:F2} m");
                    yield return ContextControl("gate-reference");
                    // Close, downward view of the pre-demolition gate from the corridor.
                    var closeEye = c - layout.Normal * 100f;
                    var corridor = _route.World.Node(M0Corridor.Origin).Frame;
                    closeEye.y = corridor.position.y + 30.6f + .75f;
                    var gateHeading = Vector3.ProjectOnPlane(c - closeEye, Vector3.up);
                    var closeTarget =
                        closeEye
                        + gateHeading
                        - Vector3.up * (gateHeading.magnitude * Mathf.Tan(11f * Mathf.Deg2Rad));
                    yield return Pose(closeEye, closeTarget, "gate-close-oblique");
                    float pitch = Mathf.Asin(-_route.View.transform.forward.y) * Mathf.Rad2Deg;
                    _checks.Add(
                        $"Gate oblique view: height {corridor.InverseTransformPoint(Position).y:F1} m, downward pitch {pitch:F1} degrees"
                    );
                }
                foreach (int distance in new[] { 112, 210 })
                {
                    string name = place + "-" + distance;
                    yield return Pose(
                        ClearDistanceEye(space, layout, subject, distance),
                        subject,
                        name
                    );
                    _checks.Add(
                        $"{name} eye distance {Vector3.Distance(c, _route.View.transform.position):F2} m"
                    );
                    yield return ContextControl(name);
                }
                yield return Pose(eye1, subject, HistoryJunction.Places[site] + "-exterior");
                yield return Pose(eye2, subject, HistoryJunction.Places[site] + "-overhead");
                float escape = layout.CheckVolume(space);
                if (escape > .003f)
                    Fail("world extends outside the intersecting fibers");
                _checks.Add(
                    $"site {site} uniform scale {space.ExhibitScale:F3}; maximum physical or optical escape {escape:F5} m; overlap {2 * ReferenceFiberLayout.SliceHalf}"
                );
                if (site == 0)
                {
                    var view = _route.View;
                    var normalBackground = view.backgroundColor;
                    try
                    {
                        view.backgroundColor = Color.magenta;
                        yield return Pose(
                            c - layout.Normal * 78 + layout.Upright * 16,
                            c,
                            "gate-clear-stress"
                        );
                    }
                    finally
                    {
                        view.backgroundColor = normalBackground;
                    }
                }
                if (site == 2)
                {
                    float lowerEdge =
                        nodeSpace.Frame.InverseTransformPoint(space.DestinationEye).y
                        - ReferenceFiberLayout.SliceHalf.y / space.MetresScale;
                    if (lowerEdge < .25f || space.MetresScale < 6)
                        Fail("tidal aperture exposes the underside of the banks");
                    _checks.Add(
                        $"Court crop: width {2 * ReferenceFiberLayout.SliceHalf.x / space.MetresScale:F1} m, lower edge {lowerEdge:F2} m above datum"
                    );
                    var height = nodeSpace
                        .Frame.InverseTransformPoint(space.SceneCamera.transform.position)
                        .y;
                    if (height < 2.9f)
                        Fail("view below the bridge deck");
                    _checks.Add(
                        $"Tidal court inspection eye {height:F2} m above site datum; deck crown 2.9 m, authored water at or below 0 m."
                    );
                }
                if (site == 2)
                {
                    if (
                        nodeSpace == null
                        || !System.Array.Exists(
                            nodeSpace.Frame.GetComponentsInChildren<Renderer>(true),
                            part =>
                                part.name == "ruin.court.pool-bed.continuous-shore" && part.enabled
                        )
                    )
                        Fail("missing repaired tidal terrain");
                    yield return Pose(c + radial * 90 + layout.Normal * 27, centre, "ruin-bank");
                    yield return Pose(
                        c + radial * 87 - layout.Normal * 28 + layout.Upright * 14,
                        centre,
                        "ruin-bridge"
                    );
                    // The upper opening shares its axis with a solid run. Look
                    // down through the exposed side just below its upper lip.
                    bool sawCourt = false;
                    foreach (float rise in new[] { .98f, .85f, .74f })
                    {
                        Vector3 lip = centre + layout.Upright * (faceHalf.y * rise);
                        yield return Pose(
                            lip + layout.Across * 17 + layout.Upright * 6,
                            lip - layout.Upright * 14,
                            null
                        );
                        if (_route.Junction.AimedAt(_route.View) != space)
                            continue;
                        _still = "ruin-top";
                        yield return null;
                        sawCourt = true;
                        break;
                    }
                    if (!sawCourt)
                        Fail("court unavailable on the downward sightline");
                }
                if (site != 1)
                    continue;
                var siteView = layout.ClosestSpace(c);
                _route.Journey.PreparePeek(siteView);
                var node = _route.World.Node(siteView.Target);
                yield return Pose(
                    c + layout.Upright * 59 - layout.Normal * 15,
                    c,
                    "station-top-comparison"
                );
                IEnumerator StrandSample(float a, float b, float lit, string name)
                {
                    siteView.SetStrandsForInspection(a, b, lit);
                    yield return null;
                    _still = name;
                    yield return null;
                }
                try
                {
                    yield return StrandSample(1, 1, 1, "strands-crossed");
                    yield return StrandSample(1, 0, 1, "strands-across");
                    yield return StrandSample(0, 1, 1, "strands-depth");
                    yield return StrandSample(0, 0, 1, "strands-clear");
                    yield return StrandSample(1, 1, 0, "strands-neutral");
                }
                finally
                {
                    siteView.SetStrandsForInspection(1, 1, 1);
                }
                var lens = siteView.SceneCamera;
                var axis = lens.transform;
                var marker = axis.position + axis.forward * (lens.nearClipPlane + 8);
                var origin = lens.WorldToViewportPoint(marker);
                float horizontal =
                    (lens.WorldToViewportPoint(marker + axis.right).x - origin.x)
                    * lens.targetTexture.width;
                float vertical =
                    (lens.WorldToViewportPoint(marker + axis.up).y - origin.y)
                    * lens.targetTexture.height;
                if (Mathf.Abs(horizontal / vertical - 1f) > .008f)
                    Fail("unequal horizontal and vertical metre spans");
                var aperture = siteView.MapPoint(
                    c + layout.Upright * ReferenceFiberLayout.SliceHalf.y
                );
                var local = node.Frame.InverseTransformPoint(aperture);
                if (
                    local.y < 1.63f
                    || local.y > 11.52f
                    || node.Frame.GetComponentInChildren<DestinationEnvironment>(true)
                        .transform.Find("Sealed gallery inner liner") == null
                )
                    Fail("optical cut outside occupied pressure hull");
                _checks.Add(
                    $"Cabin aperture {local}, equal metre spans {horizontal:F2}/{vertical:F2} texels."
                );
                var panel = c + layout.Upright * ReferenceFiberLayout.SliceHalf.y;
                var initial = c + layout.Upright * 85 - layout.Normal * 15;
                yield return Pose(initial, panel, "station-front");
                lens = siteView.SceneCamera;
                var nearMarker = aperture + lens.transform.forward * 1.5f;
                var farMarker = aperture + lens.transform.forward * 13f;
                Vector2 beforeNear = lens.WorldToViewportPoint(nearMarker);
                Vector2 beforeFar = lens.WorldToViewportPoint(farMarker);
                var shift = layout.Across * 15;
                yield return Pose(initial + shift, panel + shift, "station-side");
                Vector2 nearShift = (Vector2)lens.WorldToViewportPoint(nearMarker) - beforeNear;
                Vector2 farShift = (Vector2)lens.WorldToViewportPoint(farMarker) - beforeFar;
                float disparity = (nearShift - farShift).magnitude;
                if (disparity < .015f)
                    Fail("flat cabin on lateral motion");
                _checks.Add(
                    $"Cabin lateral parallax at 1.5/13 m behind aperture: {disparity:F4} face widths."
                );
                yield return Pose(
                    c + layout.Upright * 76 + layout.Across * 90 - layout.Normal * 37,
                    c,
                    "station-oblique"
                );
                yield return Pose(
                    c + layout.Upright * 59 - layout.Normal * 15 + layout.Across * 3.5f,
                    c + layout.Across * 3.5f,
                    "strands-shift"
                );
                Renderer pane = null;
                foreach (var part in node.Frame.GetComponentsInChildren<Renderer>(true))
                    if (part.name == "station.gallery.panorama-glass")
                    {
                        pane = part;
                        break;
                    }
                if (pane == null)
                    Fail("missing orbital glazing");
                var nativeEye = node.Frame.TransformPoint(new Vector3(0, 2.5f, 4.5f));
                var eye = siteView.ExhibitPoint(nativeEye);
                var target = siteView.ExhibitPoint(pane.bounds.center);
                yield return Pose(eye, target, "cabin-window");
                var slots = pane.sharedMaterials;
                foreach (var m in slots)
                    m.SetFloat("_ShowEarth", 0);
                siteView.InvalidateWorld();
                yield return Look(target, "cabin-window-control");
                foreach (var m in slots)
                    m.SetFloat("_ShowEarth", 1);
                int visibleEarth = 0;
                foreach (var part in node.Frame.GetComponentsInChildren<Renderer>())
                    if (part.enabled && part.name.StartsWith("station.exterior."))
                        visibleEarth++;
                if (visibleEarth != 0)
                    Fail("orbital exterior geometry in cabin");
                _checks.Add(
                    "Only the authored panorama glazing supplies the Earth view; paired pictures use the same player camera."
                );
            }
            if (_route.Junction.BeamLight == null || _route.Junction.BeamLight.Captures == 0)
                Fail("no live destination light samples");
            _checks.Add($"Native scene-light atlas updates: {_route.Junction.BeamLight.Captures}");
            if (mostDetailed < 2)
                Fail("insufficient simultaneous visible worlds");
            // Keep all fixed-pose optical comparisons in their original order,
            // before any traversal moves the physics origin or streams out their subjects.
            yield return RecordEpochJourneys(layout, courtTrack);
            Finish("passed");
        }

        private IEnumerator RecordEpochJourneys(ReferenceFiberLayout layout, Vector3[] courtTrack)
        {
            foreach (int site in new[] { 2, 0, 1 })
            {
                // These are canonical, absolute corridor addresses. No streamed
                // transform survives the trip; acquire a fresh crossing after every pose.
                string place = HistoryJunction.Places[site];
                var absoluteBase = layout.SliceCenter(site);
                int baseStage = ReferenceFiberLayout.EpochAt(site, 0, 0, 0);
                var radial = (
                    site == 0 ? -layout.Normal + layout.Upright * .14f
                    : site == 1 ? layout.Upright - layout.Normal * .38f
                    : layout.Across + layout.Upright * .13f
                ).normalized;
                int count = DestinationHistory.StageCount;
                var epochs = new Dictionary<int, DestinationEnvironment>();
                // Fixed logical addresses span both endpoints. The return pass revisits every crossing.
                var addresses = Enumerable.Range(-2, count + 4).ToArray();
                foreach (bool reverse in new[] { false, true })
                foreach (int address in reverse ? addresses.Reverse() : addresses.AsEnumerable())
                {
                    int age = Mathf.Clamp(address, 0, count - 1);
                    var absoluteCenter =
                        absoluteBase + layout.EpochStep(site) * (address - baseStage);
                    yield return FrameWorldPose(absoluteCenter + radial * 95, absoluteCenter, null);
                    var here = absoluteCenter - layout.OriginOffset;
                    var other = layout.ClosestSpace(here);
                    if (
                        other == null
                        || other.Site != site
                        || other.Stage != age
                        || Vector3.Distance(other.transform.position, here) > .08f
                        || _route.Junction.AimedAt(_route.View) != other
                    )
                        Fail($"incorrect crossing or reticle {place} at {address}, expected {age}");
                    _route.Journey.PreparePeek(other);
                    var ageNode = _route.World.Node(other.Target);
                    var scene = ageNode.Frame.GetComponentInChildren<DestinationEnvironment>();
                    if (!scene || epochs.TryGetValue(age, out var seen) && seen != scene)
                        Fail("epoch changed instance on revisit " + other.Target);
                    epochs[age] = scene;
                    bool endpoint = address != age;
                    bool outbound = !reverse && !endpoint;
                    string prefix = place + (reverse ? "-reverse-" : "-crossing-") + address;
                    yield return _end;
                    var crossing = ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(
                        Path.Combine(_output, prefix + ".png"),
                        crossing.EncodeToPNG()
                    );
                    Destroy(crossing);
                    if (outbound)
                    {
                        CheckCompleteDestination(ageNode.Frame, site, age, other);
                        var rt = other.SceneCamera.targetTexture;
                        var previous = RenderTexture.active;
                        RenderTexture.active = rt;
                        var copy = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                        copy.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                        copy.Apply();
                        File.WriteAllBytes(
                            Path.Combine(_output, place + "-epoch-" + age + ".png"),
                            copy.EncodeToPNG()
                        );
                        RenderTexture.active = previous;
                        Destroy(copy);
                    }
                    if (outbound || (!reverse && (address == -2 || address == count + 1)))
                    {
                        var saved = Position + layout.OriginOffset;
                        var enteredEpoch = other.Target;
                        _route.Journey.Confirm();
                        yield return new WaitForFixedUpdate();
                        if (
                            !_route.World.Session.CurrentNode.Equals(enteredEpoch)
                            || scene
                                != ageNode.Frame.GetComponentInChildren<DestinationEnvironment>()
                        )
                            Fail("preview and entered epoch differ " + enteredEpoch);
                        yield return Look(
                            Position + Vector3.back * 10 + Vector3.up * 1.7f,
                            place + "-entered-" + address
                        );
                        if (outbound && site == 2)
                        {
                            CheckCourtFooting(ageNode.Frame, age, courtTrack);
                            CheckTidalAge(
                                _route.World.Node(DestinationHistory.Id(2, 2)).Frame,
                                ageNode.Frame,
                                age
                            );
                        }
                        if (outbound && site == 0 && age <= 2)
                            CheckGatePaving(ageNode.Frame, age);
                        _route.Journey.Confirm();
                        if (
                            !_route.Journey.InHistory
                            || Vector3.Distance(saved, Position + layout.OriginOffset) > .12f
                        )
                            Fail("return to selected epoch crossing " + enteredEpoch);
                    }
                    _checks.Add(
                        $"{place} address {address} => {age}, reverse={reverse}, instance={scene.GetInstanceID()}"
                    );
                }
            }
        }

        private IEnumerator LayoutFlight()
        {
            yield return null;
            var layout = _route.Junction.Layout;
            var camera = _route.View;
            yield return CalibrateClear(camera);
            _inspectWalls = true;
            _filming = true;
            Vector3 start = Position,
                eye = ReferenceFiberLayout.Eye,
                straight = eye + Vector3.forward * 50;
            yield return Look(straight, "reference");
            _checks.Add(
                "reference eye " + camera.transform.position + " fov " + camera.fieldOfView
            );
            var projected = camera.WorldToViewportPoint(layout.Cross);
            var h =
                camera.WorldToScreenPoint(layout.Cross + layout.Across)
                - camera.WorldToScreenPoint(layout.Cross);
            var v =
                camera.WorldToScreenPoint(layout.Cross + layout.Upright)
                - camera.WorldToScreenPoint(layout.Cross);
            _checks.Add(
                $"cross top-left UV {projected.x:F4} {1 - projected.y:F4}, angles from horizontal / vertical {Mathf.Atan2(-h.y, h.x) * Mathf.Rad2Deg:F2} {Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg:F2}, world angle {Vector3.Angle(layout.Across, layout.Upright):F2}"
            );
            _checks.Add(
                $"collider-free diameter at eye {layout.ClearDiameter(camera.transform.position):F2} m"
            );
            yield return Go(start + new Vector3(2.8f, .55f, 1.1f), straight, "near parallax");
            yield return Look(straight, "parallax");
            var angles = layout.RightRingAngles();
            foreach (float angle in angles)
                if (Mathf.Abs(angle - 90f) > .01f)
                    Fail("oblique ring intersection");
            var faces = layout.RightRingFaceSteps();
            foreach (float face in faces)
                if (face > .001f)
                    Fail("visible step between contact side faces");
            _checks.Add(
                "common mesh face steps, metres "
                    + string.Join(" ", Array.ConvertAll(faces, f => f.ToString("F6")))
            );
            float gap = layout.RightRingJointGap();
            if (gap > .001f)
                Fail("disconnected right ring axes");
            _checks.Add($"largest centerline separation at marked joints {gap:F6} m");
            float error = layout.MaxGrainAxisError(out int bundles);
            if (error > .01f)
                Fail("skew fiber direction");
            _checks.Add(
                "upper ring angles in order "
                    + string.Join(" ", Array.ConvertAll(angles, angle => angle.ToString("F4")))
            );
            _checks.Add($"all {bundles} fiber axes maximum deviation {error:F6} deg");
            Vector3 mouth = layout.Point(.25f, .25f, -.5f) - Vector3.up * .75f;
            yield return Go(mouth, layout.Cross, "enter shared space");
            for (int site = 0; site < 3; site++)
            {
                string name = HistoryJunction.Places[site];
                var center = layout.SliceCenter(site);
                Vector3 baseOffset = Vector3.up * .75f;
                var room = layout.ClosestSpace(center);
                _route.Journey.PreparePeek(room);
                var node = _route.World.Node(room.Target);
                Vector3 At(Vector3 p) => room.ExhibitPoint(node.Frame.TransformPoint(p));
                var subject = At(Subject(site));
                var front =
                    ClearEye(
                        site == 1
                            ? center + layout.Upright * 59 - layout.Normal * 15
                            : At(ExteriorEye(site)),
                        subject,
                        layout
                    ) - baseOffset;
                yield return FlyAround(layout, center, front, subject, "front " + name);
                yield return Look(subject, name);
                var overhead =
                    ClearEye(
                        site == 1
                            ? center + layout.Upright * 47 - layout.Normal * 8 + layout.Across * 17
                            : At(RaisedEye(site)),
                        subject,
                        layout
                    ) - baseOffset;
                var upper =
                    ClearEye(Vector3.Lerp(front, overhead, .55f) + baseOffset, subject, layout)
                    - baseOffset;
                yield return FlyAround(layout, center, upper, subject, "rise above " + name);
                yield return FlyAround(
                    layout,
                    center,
                    overhead,
                    subject,
                    "look over the edge " + name
                );
                yield return Look(subject, name + "-above");
                var lateral =
                    overhead + (At(RaisedEye(site) + Vector3.right * 3f) - At(RaisedEye(site)));
                yield return FlyAround(
                    layout,
                    center,
                    lateral,
                    subject,
                    "overhead parallax " + name
                );
                yield return Look(subject, name + "-side");
                yield return FlyAround(layout, center, upper, center, "withdraw above " + name);
                yield return FlyAround(layout, center, front, center, "return to face " + name);
                yield return FlyAround(layout, center, mouth, center, "rejoin junction " + name);
            }
            yield return Look(layout.Cross, "junction");
            yield return Go(
                mouth + layout.Step * .5f,
                mouth + layout.Step,
                "through crossing plane"
            );
            yield return ObserveDirections(layout, "mid-plane", layout.Step);
            yield return Go(mouth, eye, "retrace inclined opening");
            yield return Go(start, straight, "return to reference position");
            yield return Look(straight, "returned");
            _filming = false;
            if (!_route.ReturnToReferenceView())
                Fail("reference reset");
            yield return new WaitForFixedUpdate();
            yield return _end;
            float eyeError = Vector3.Distance(camera.transform.position, eye);
            float angleError = Quaternion.Angle(camera.transform.rotation, Quaternion.identity);
            _checks.Add($"reference reset error {eyeError:F4} m {angleError:F3} deg");
            if (eyeError > .01f || angleError > .05f)
                Fail("reference reset pose");
            // Capture an identical-pose control outside the continuous movement take.
            layout.ShowTransmission(false);
            yield return Look(straight, "opaque-control");
            layout.ShowTransmission(true);
            Finish("passed");
        }

        private IEnumerator ObserveDirections(
            ReferenceFiberLayout layout,
            string still,
            Vector3 preferred
        )
        {
            Vector3 eye = _route.View.transform.position;
            // Use different axes, including sloped runs through the staggered holes.
            var choices = new List<Vector3>();
            foreach (int a in new[] { -1, 0, 1 })
            foreach (int b in new[] { -1, 0, 1 })
            foreach (int c in new[] { -1, 0, 1 })
            {
                if (a == 0 && b == 0 && c == 0)
                    continue;
                Vector3 dir = (layout.Point(a * .5f, b * .5f, c) - layout.Cross).normalized;
                if (
                    !UnityEngine.Physics.SphereCast(
                        eye,
                        .7f,
                        dir,
                        out _,
                        75f,
                        ~0,
                        QueryTriggerInteraction.Ignore
                    )
                )
                    choices.Add(dir);
            }
            Camera view = _route.View;
            Vector3 best = Vector3.zero,
                first = Vector3.zero,
                second = Vector3.zero;
            float bestScore = float.NegativeInfinity;
            for (int a = 0; a < choices.Count; a++)
            for (int b = a + 1; b < choices.Count; b++)
            {
                var u = choices[a];
                var v = choices[b];
                float angle = Vector3.Angle(u, v);
                if (angle < 28 || angle > 74)
                    continue;
                Vector3 bisector = (u + v).normalized;
                var inverse = Quaternion.Inverse(Quaternion.LookRotation(bisector, Vector3.up));
                var p = inverse * u;
                var q = inverse * v;
                float limit = Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f) * .89f;
                bool InFrame(Vector3 d) =>
                    Mathf.Abs(d.y) < d.z * limit && Mathf.Abs(d.x) < d.z * view.aspect * limit;
                if (!InFrame(p) || !InFrame(q))
                    continue;
                float score =
                    Vector3.Dot(bisector, preferred.normalized) - .006f * Mathf.Abs(angle - 53f);
                if (score <= bestScore)
                    continue;
                bestScore = score;
                best = bisector;
                first = u;
                second = v;
            }
            if (best == Vector3.zero)
                Fail("no pair of traversable directions in the same view at " + still);
            yield return Look(eye + best * 30, still);
            var aUV = view.WorldToViewportPoint(eye + first * 75);
            var bUV = view.WorldToViewportPoint(eye + second * 75);
            bool Visible(Vector3 uv) =>
                uv.z > 0 && uv.x > .015f && uv.x < .985f && uv.y > .015f && uv.y < .985f;
            if (!Visible(aUV) || !Visible(bUV))
                Fail("directions outside recorded frame " + still);
            _checks.Add(
                $"{still} clear directions {choices.Count}; in one frame {Vector3.Angle(first, second):F1} deg; two 75 m sweeps r=0.70 m; viewport {aUV.x:F3},{aUV.y:F3} and {bUV.x:F3},{bUV.y:F3}; eye {eye}"
            );
        }

        // Select a reachable inspection position with a clear line to the target.
        // Opaque crossing volumes count as foreground even when their optical
        // faces have no collider. Ordinary browsing still uses the player's pose.
        private static Vector3 ClearDistanceEye(
            HistoryPeek target,
            ReferenceFiberLayout layout,
            Vector3 subject,
            float distance
        )
        {
            var frame = target.transform;
            var bounds = new Bounds(Vector3.zero, ReferenceFiberLayout.SliceHalf * 2);
            Vector3 preferred =
                target.Site == 0 ? new Vector3(.23f, .23f, -1)
                : target.Site == 1 ? new Vector3(.76f, .56f, -.76f)
                : new Vector3(-.57f, .76f, -.85f);
            preferred.Normalize();
            var points = new[]
            {
                subject,
                subject + layout.Across * 9,
                subject - layout.Across * 9,
                subject + layout.Upright * 7,
                subject - layout.Upright * 7,
            };
            float best = float.NegativeInfinity;
            Vector3 eye = Vector3.zero;
            UnityEngine.Physics.SyncTransforms();
            for (int i = 0; i <= 160; i++)
            {
                float y = 1 - 2 * Mathf.Max(0, i - .5f) / 160;
                float r = Mathf.Sqrt(Mathf.Max(0, 1 - y * y));
                Vector3 dir =
                    i == 0
                        ? preferred
                        : new Vector3(
                            r * Mathf.Cos(i * 2.399963f),
                            y,
                            r * Mathf.Sin(i * 2.399963f)
                        );
                float preference = Vector3.Dot(preferred, dir);
                if (preference < .28f || best >= 5 + preference)
                    continue;
                Vector3 candidate = frame.position + frame.TransformDirection(dir) * distance;
                if (layout.ClearDiameter(candidate - Vector3.up * .75f) < 2.8f)
                    continue;
                int visible = 0;
                foreach (var point in points)
                {
                    Vector3 ray = (point - candidate).normalized;
                    bool Hits(Transform box, out float t) =>
                        bounds.IntersectRay(
                            new Ray(
                                box.InverseTransformPoint(candidate),
                                box.InverseTransformDirection(ray)
                            ),
                            out t
                        );
                    if (!Hits(frame, out float entry))
                        continue;
                    bool blocked = layout.Views.Exists(other =>
                        other != target && Hits(other.transform, out float t) && t < entry
                    );
                    if (!blocked)
                        blocked = Array.Exists(
                            UnityEngine.Physics.RaycastAll(
                                candidate,
                                ray,
                                Mathf.Max(0, entry - .15f)
                            ),
                            hit => hit.transform.IsChildOf(layout.transform)
                        );
                    if (!blocked)
                        visible++;
                    else if (point == subject)
                        break;
                }
                if (visible < 3 || visible + preference <= best)
                    continue;
                best = visible + preference;
                eye = candidate;
            }
            if (float.IsNegativeInfinity(best))
                throw new InvalidOperationException("No open sightline to " + target.Target);
            return eye;
        }

        private static Vector3 ClearEye(Vector3 eye, Vector3 target, ReferenceFiberLayout layout)
        {
            Vector3 offset = Vector3.up * .75f;
            if (layout.ClearDiameter(eye - offset) > 2.6f)
                return eye;
            var directions = new[]
            {
                Vector3.up,
                (eye - target).normalized,
                layout.Upright,
                -layout.Normal,
                layout.Normal,
                layout.Across,
                -layout.Across,
            };
            for (float distance = 2; distance <= 52; distance += 2)
                foreach (var dir in directions)
                {
                    var at = eye + dir * distance;
                    if (layout.ClearDiameter(at - offset) > 2.6f)
                        return at;
                }
            throw new InvalidOperationException("Cannot frame a walkable inspection eye");
        }

        private IEnumerator FlyAround(
            ReferenceFiberLayout layout,
            Vector3 center,
            Vector3 goal,
            Vector3 look,
            string label
        )
        {
            bool Clear(Vector3 a, Vector3 b)
            {
                var delta = b - a;
                foreach (
                    var hit in UnityEngine.Physics.SphereCastAll(
                        a,
                        1.05f,
                        delta.normalized,
                        delta.magnitude,
                        ~0,
                        QueryTriggerInteraction.Ignore
                    )
                )
                    if (hit.collider.transform.IsChildOf(layout.transform))
                        return false;
                return true;
            }
            if (!Clear(Position, goal))
            {
                var points = new List<Vector3> { Position, goal };
                var span = ReferenceFiberLayout.SliceHalf + Vector3.one * 7;
                for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                for (int k = -1; k <= 1; k++)
                {
                    var p =
                        center
                        + layout.Across * (i * span.x)
                        + layout.Upright * (j * span.y)
                        + layout.Normal * (k * span.z);
                    if (layout.ClearDiameter(p) > 3)
                        points.Add(p);
                }
                var parent = new int[points.Count];
                var queue = new Queue<int>();
                queue.Enqueue(0);
                while (queue.Count > 0 && parent[1] == 0)
                {
                    int current = queue.Dequeue();
                    for (int next = 1; next < points.Count; next++)
                        if (parent[next] == 0 && Clear(points[current], points[next]))
                        {
                            parent[next] = current + 1;
                            queue.Enqueue(next);
                        }
                }
                if (parent[1] == 0)
                    Fail("no open flight to " + label);
                var path = new Stack<Vector3>();
                for (int j = parent[1] - 1; j > 0; j = parent[j] - 1)
                    path.Push(points[j]);
                foreach (var p in path)
                    yield return Go(p, look, "clear side of " + label);
            }
            yield return Go(goal, look, label);
        }

        private IEnumerator CalibrateClear(Camera camera)
        {
            // The calibration frame never enters the recording. Restore all camera
            // state before starting the same rendering path as a normal player.
            var color = camera.backgroundColor;
            var flags = camera.clearFlags;
            int mask = camera.cullingMask;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.magenta;
            camera.cullingMask = 0;
            yield return _end;
            var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
            pixel.ReadPixels(new Rect(Screen.width / 2, Screen.height / 2, 1, 1), 0, 0);
            _clearPixel = pixel.GetPixel(0, 0);
            Destroy(pixel);
            camera.cullingMask = mask;
            camera.clearFlags = flags;
            camera.backgroundColor = color;
            if (_clearPixel.r < 150 || _clearPixel.b < 150 || _clearPixel.g > 65)
                Fail("missing clear colour calibration");
        }

        private IEnumerator Capture()
        {
            while (!_done)
            {
                yield return _end;
                if ((!_filming && _still == null) || _done)
                    continue;
                if (_frame == null)
                    _frame = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                _frame.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
                if (_filming)
                    File.WriteAllBytes(
                        Path.Combine(_output, "frames", (_index++).ToString("D5") + ".jpg"),
                        _frame.EncodeToJPG(88)
                    );
                if (_still != null)
                {
                    if (_inspectWalls)
                    {
                        var bytes = _frame.GetRawTextureData<byte>();
                        int clear = 0;
                        for (int i = 0; i < bytes.Length; i += 3)
                        {
                            int low = Mathf.Min(bytes[i], bytes[i + 2]);
                            if (low >= 125 && low - bytes[i + 1] >= 49)
                                clear++;
                        }
                        _checks.Add(
                            "magenta and blended magenta pixels "
                                + _still
                                + " "
                                + clear
                                + " / "
                                + (bytes.Length / 3)
                        );
                        if (clear > 0)
                        {
                            File.WriteAllBytes(
                                Path.Combine(_output, _still + "-leak.png"),
                                _frame.EncodeToPNG()
                            );
                            Fail("visible exterior in " + _still);
                        }
                    }
                    File.WriteAllBytes(
                        Path.Combine(_output, _still + ".png"),
                        _frame.EncodeToPNG()
                    );
                    _still = null;
                }
            }
        }

        private IEnumerator Explore()
        {
            yield return null;
            _filming = _captureVideo;
            Transform room = _route.Journey.Room.Frame;
            Vector3 Shelf(float x, float z) => room.TransformPoint(new Vector3(x, 0.92f, z));
            Vector3 shelf = Shelf(-0.17f, -3.03f);
            yield return Look(Position + Vector3.up * 0.75f + Vector3.back * 8, "bedroom");
            yield return Go(Shelf(0.52f, 1f), shelf + Vector3.up * 0.65f, "bedroom aisle");
            yield return Go(Shelf(0.56f, -0.55f), shelf + Vector3.up * 0.65f, "bookcase approach");
            foreach (Vector3 point in FloorRoute(Shelf(-0.90f, -1.70f)))
                yield return Go(point, shelf + Vector3.up * 0.65f, "bookcase latch");
            _route.Journey.Focus();
            float openingDeadline = Time.time + 3f;
            while (!_route.Journey.BedroomPassageOpen && Time.time < openingDeadline)
                yield return null;
            if (!_route.Journey.BedroomPassageOpen)
                Fail("bedroom latch did not open the passage");
            yield return Look(shelf + Vector3.up * 0.65f, "bookshelf-open");
            foreach (Vector3 point in FloorRoute(shelf + Vector3.forward * 0.20f))
                yield return Go(point, shelf + Vector3.up * 0.65f, "open bookcase aisle");
            yield return CrossTo(M0Corridor.Origin, Vector3.back, "bookcase exit");
            yield return Go(P(0, 0, -3.35f), P(0, 0, 6), "enter junction");
            yield return Side(0, true);
            yield return Side(1, false);
            var cartridge = System.Linq.Enumerable.Single(_route.World.Objects);
            Vector3 filter = cartridge.Body.position;
            yield return Go(P(1, 0, -3.7f), filter, "reach filter");
            yield return Look(filter, "filter");
            _route.Carry.RequestHold(true);
            if (_route.World.HeldBody != cartridge.Body)
                Fail("filter pickup");
            _checks.Add("original filter picked up");
            var seen = new HashSet<NodeId>();
            _route.World.Changed += () => seen.Add(_route.World.Session.CurrentNode);
            seen.Add(_route.World.Session.CurrentNode);
            foreach (int site in new[] { 1, 2, 0 })
            {
                if (site != 1)
                    yield return Side(site, false);
                foreach (int sign in new[] { 1, -1 })
                {
                    yield return Go(
                        P(site, 0, sign * 28f),
                        P(site, 0, sign * 36f),
                        "far history " + site + "/" + sign
                    );
                    yield return Look(
                        P(site, 0, sign * 37f),
                        sign == 1 ? HistoryJunction.Places[site] + "-far" : null
                    );
                    yield return Go(P(site, 0, -3.35f), P(site, 0, -3.35f), "back to junction");
                }
                var original = _route.World.Session.CurrentNode;
                var hubPose = Position;
                var hubFacing = _route.World.Explorer.rotation;
                var layout = _route.Junction.Layout;
                NodeId era;
                if (layout != null)
                {
                    var centre = layout.SliceCenter(site);
                    var outward = (
                        site == 0 ? -layout.Normal + layout.Upright * .14f
                        : site == 1 ? layout.Upright - layout.Normal * .38f
                        : layout.Across + layout.Upright * .13f
                    ).normalized;
                    Vector3 eye = centre + outward * 95;
                    var yaw = Quaternion.LookRotation(Vector3.ProjectOnPlane(-outward, Vector3.up));
                    if (!_route.World.EnterAt(original, eye - Vector3.up * .75f, yaw, false))
                        Fail("place carrying player on crossing sightline");
                    _route.Motor.ResetLook();
                    yield return Look(centre, null);
                    var peek = _route.Junction.AimedAt(_route.View);
                    if (peek == null || peek.Site != site)
                        Fail("wrong epoch on carried journey");
                    era = peek.Target;
                }
                else
                {
                    yield return Look(_route.Junction.WallLook(site, 0), null);
                    var peek = _route.Junction.AimedAt(_route.View);
                    if (peek == null)
                        Fail("no epoch on carried journey");
                    era = peek.Target;
                }
                _route.Journey.Confirm();
                if (!_route.World.Session.CurrentNode.Equals(era))
                    Fail("explicit entry " + era);
                if (_route.World.HeldBody != cartridge.Body)
                    Fail("carried object lost");
                yield return Look(
                    Position + Vector3.back * 5 + Vector3.up * 1.4f,
                    HistoryJunction.Places[site] + "-visit"
                );
                _route.World.SetGravity(Vector3.zero);
                yield return Go(
                    Position + Vector3.up * 0.80f,
                    Position + Vector3.back * 5 + Vector3.up,
                    "zero gravity in " + era
                );
                _route.World.SetGravity(Vector3.down * 9.81f);
                _route.Journey.Focus();
                yield return Look(Position + Vector3.back * 4 + Vector3.up, "history-" + site);
                _route.Journey.Confirm();
                if (!_route.World.Session.CurrentNode.Equals(original))
                    Fail("explicit return " + era);
                if (layout != null && !_route.World.EnterAt(original, hubPose, hubFacing, false))
                    Fail("resume corridor traversal with carried body");
                _route.Motor.ResetLook();
                yield return Go(P(site, 0, -3.35f), Hub, "local return");
                if (site != 0)
                    yield return Side(site, true);
            }
            if (System.Linq.Enumerable.Count(seen, n => n.Place == "corridor") != 8)
                Fail("eight cells not visited");
            _checks.Add(
                "all eight corridor cells visited; three eras entered with original rigidbody"
            );
            var threshold = System.Linq.Enumerable.Single(
                _route.Network.Endpoints,
                door => door.Id == "bookshelf-home"
            );
            yield return Go(
                threshold.Frame.position + threshold.Frame.forward * 1.1f,
                threshold.Frame.position - threshold.Frame.forward * 3f + Vector3.up * 0.7f,
                "bedroom return"
            );
            yield return Look(
                threshold.Frame.position - threshold.Frame.forward * 5f + Vector3.up * 0.75f,
                null
            );
            yield return CrossTo(InteriorJourney.Bedroom, Vector3.back, "return through bookshelf");
            _route.Carry.RequestHold(false);
            yield return Look(room.TransformPoint(new Vector3(0.1f, 1.4f, 2.8f)), "home-return");
            Finish("passed");
        }

        // Plan the diagnostic walk against the accepted room's real furniture colliders.
        // Normal movement is then driven along that route and checked by Go.
        private IEnumerable<Vector3> FloorRoute(Vector3 target) => BedroomPath(_route, target);

        internal static IEnumerable<Vector3> BedroomPath(M0Corridor route, Vector3 target)
        {
            Transform room = route.Journey.Room.Frame;
            const float cell = 0.12f;
            Vector2Int Grid(Vector3 pos)
            {
                Vector3 local = room.InverseTransformPoint(pos);
                return new Vector2Int(
                    Mathf.RoundToInt(local.x / cell),
                    Mathf.RoundToInt(local.z / cell)
                );
            }
            Vector3 Point(Vector2Int p) =>
                room.TransformPoint(new Vector3(p.x * cell, 0.93f, p.y * cell));
            var actor = route.World.Explorer;
            bool Clear(Vector3 a, Vector3 b)
            {
                Vector3 delta = b - a;
                var hits = UnityEngine.Physics.CapsuleCastAll(
                    a + Vector3.up * 0.6f,
                    a - Vector3.up * 0.6f,
                    0.303f,
                    delta.normalized,
                    delta.magnitude
                );
                return !System.Array.Exists(hits, h => h.rigidbody != actor);
            }
            Vector2Int start = Grid(actor.position),
                end = Grid(target);
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(start);
            var previous = new Dictionary<Vector2Int, Vector2Int> { [start] = start };
            while (queue.Count > 0 && !previous.ContainsKey(end))
            {
                Vector2Int at = queue.Dequeue();
                foreach (
                    var step in new[]
                    {
                        Vector2Int.up,
                        Vector2Int.down,
                        Vector2Int.left,
                        Vector2Int.right,
                    }
                )
                {
                    var next = at + step;
                    if (
                        Mathf.Abs(next.x) > 20
                        || next.y < -27
                        || next.y > 33
                        || previous.ContainsKey(next)
                        || !Clear(Point(at), Point(next))
                    )
                        continue;
                    previous[next] = at;
                    queue.Enqueue(next);
                }
            }
            if (!previous.ContainsKey(end))
                yield break;
            var path = new List<Vector3>();
            for (var at = end; at != start; at = previous[at])
                path.Add(Point(at));
            path.Reverse();
            Vector3 origin = actor.position;
            for (int i = 0; i < path.Count; i++)
            {
                while (i + 1 < path.Count && Clear(origin, path[i + 1]))
                    i++;
                yield return path[i];
                origin = path[i];
            }
        }

        private IEnumerator CrossTo(NodeId node, Vector3 direction, string label)
        {
            _leg = label;
            float start = Time.time;
            while (!_route.World.Session.CurrentNode.Equals(node))
            {
                if (Time.time - start > 5)
                    Fail(label + ": " + _route.World.Feedback);
                Drive(direction.normalized * 1.7f, Position + direction * 5f + Vector3.up * 0.65f);
                yield return null;
            }
            _route.Motor.ClearIntent();
            _checks.Add(label);
        }

        private IEnumerator Travel()
        {
            yield return null;
            var camera = _route.View;
            yield return CalibrateClear(camera);
            _inspectWalls = true;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--wall-study") >= 0)
            {
                for (int place = 0; place < 3; place++)
                {
                    var eye = _route.Junction.WallEye(place, 0);
                    var target = _route.Junction.WallLook(place, 0);
                    var rotation = Quaternion.LookRotation(
                        target - eye - Vector3.up * 0.75f,
                        Vector3.up
                    );
                    if (!_route.World.EnterAt(M0Corridor.Origin, eye, rotation, false))
                        Fail("inspection starting position");
                    _route.Motor.ResetLook();
                    string id = HistoryJunction.Places[place];
                    yield return Look(target, id + "-through-wall");
                    CheckAperture(place);
                    yield return Go(
                        _route.Junction.WallEye(place, 0.85f),
                        _route.Junction.WallLook(place, 0.85f),
                        id + "-along-wall"
                    );
                    yield return Look(
                        _route.Junction.WallLook(place, 0.85f),
                        id + "-through-wall-moved"
                    );
                    yield return OrdinaryView(place);
                }
                Finish("passed");
                yield break;
            }
            _filming = _captureVideo && !File.Exists(Path.Combine(_output, "verify-only"));
            Vector3 W(float x, float y, float z) => _route.Junction.Point(0, x, y, z);
            var axis = HistoryJunction.Basis;
            Vector3 diagonal = axis * new Vector3(.75f, .36f, 1f) * 12;
            yield return Go(W(0, 0, -1.8f), W(0, 0, -1.8f) + diagonal, "approach shared histories");
            yield return Look(Position + diagonal, "junction-oblique");
            var opening = _route.Junction.Study(0).transform;
            var front = opening.position - opening.forward * 9.2f - Vector3.up * .75f;
            yield return Go(front, opening.position, "face both material directions");
            yield return Look(opening.position, "junction-face");
            var outside = front + opening.right * 4.4f;
            yield return Go(outside, opening.position, "approach shared material joint");
            yield return Look(opening.position, "junction-scene");
            yield return Go(
                _route.Junction.WallEye(0, 0),
                _route.Junction.WallLook(0, 0),
                "enter the near layers"
            );
            yield return Look(_route.Junction.WallLook(0, 0), "junction-scene-close");
            CheckAperture(0);
            yield return Go(Hub, diagonal, "leave material joint");
            yield return Go(W(0, 0, 20), W(8, 4, 25), "through the gate history");
            yield return Look(Position + axis * new Vector3(1, .26f, .72f) * 14, "junction-side");
            yield return Go(W(20, 0, 20), W(38, 12, 28), "sideways into the station history");
            yield return Go(W(20, 20, 20), W(29, 39, 28), "rise through the tidal history");
            yield return Look(
                Position + axis * new Vector3(-.66f, -.61f, -1) * 14,
                "junction-return"
            );
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--fabric-study") >= 0)
            {
                Finish("passed");
                yield break;
            }
            yield return Go(W(20, 0, 20), W(5, -8, 8), "descend");
            yield return Go(W(0, 0, 20), W(-12, 4, 2), "retrace transverse");
            yield return Go(Hub, diagonal, "return to crossing");
            for (int site = 0; site < 3; site++)
            {
                string place = HistoryJunction.Places[site];
                var dir = HistoryJunction.BankRotation(site) * Vector3.forward;
                yield return Go(P(site, 0, 38), P(site, 0, 49), "straight " + place);
                if (_route.Junction.NearestSite(Position) != site)
                    Fail("left local history " + place);
                yield return Look(
                    Position - dir * 22 + axis * new Vector3(2, 3, 1),
                    place + "-back"
                );
                yield return Go(Hub, dir * 12, "return " + place);
                var eye = _route.Junction.WallEye(site, 0);
                yield return Go(eye, _route.Junction.WallLook(site, 0), place + "-approach-wall");
                yield return Look(_route.Junction.WallLook(site, 0), place + "-through-wall");
                CheckAperture(site);
                yield return Go(
                    _route.Junction.WallEye(site, .85f),
                    _route.Junction.WallLook(site, .85f),
                    place + "-along-wall"
                );
                yield return Look(
                    _route.Junction.WallLook(site, .85f),
                    place + "-through-wall-moved"
                );
                yield return Go(Hub, diagonal, "return from scene opening");
            }
            for (int i = 0; i < 3; i++)
            {
                yield return Go(P(i, 0, -4), Hub, "from " + i);
                for (int j = 0; j < 3; j++)
                {
                    if (i == j)
                        continue;
                    yield return Go(Hub, P(j, 0, 8), "turn");
                    yield return Go(P(j, 0, 14), P(j, 0, 22), "enter " + j);
                    yield return Look(Hub, null);
                    yield return Go(Hub, P(i, 0, -8), "retrace " + j);
                    yield return Go(P(i, 0, -4), Hub, "rejoin " + i);
                    _checks.Add("round-trip " + i + ">" + j + ">" + i);
                }
            }
            Finish("passed");
        }

        private IEnumerator OrdinaryView(int site)
        {
            var peek = _route.Junction.Study(site);
            var body = _route.World.Explorer;
            Vector3 eye = peek.SceneCamera.transform.position;
            Quaternion rotation = peek.SceneCamera.transform.rotation;
            var constraints = body.constraints;
            _inspectWalls = false;
            body.constraints = RigidbodyConstraints.FreezeAll;
            if (
                !_route.World.EnterAt(
                    peek.Target,
                    eye - rotation * Vector3.up * 0.75f,
                    rotation,
                    false
                )
            )
                Fail("ordinary destination view " + peek.Target);
            _route.Motor.ResetLook();
            yield return null;
            yield return null;
            _still = HistoryJunction.Places[site] + "-destination-eye";
            yield return _end;
            yield return null;
            // Cross the thickness of the same window to record its landscape side.
            body.position += peek.DestinationRotation * Vector3.forward * 2.6f;
            yield return null;
            yield return null;
            _still = HistoryJunction.Places[site] + "-destination";
            yield return _end;
            yield return null;
            body.constraints = constraints;
            _inspectWalls = true;
        }

        private void CheckAperture(int site)
        {
            var peek = _route.Junction.Study(site);
            var cam = peek.SceneCamera;
            var player = _route.View;
            float error =
                cam == null
                    ? float.PositiveInfinity
                    : Vector3.Distance(
                        cam.transform.position,
                        peek.MapPoint(player.transform.position)
                    );
            if (
                peek.RenderedFrames < 1
                || cam == null
                || !cam.enabled
                || error > 0.04f
                || Mathf.Abs(cam.fieldOfView - player.fieldOfView) > 0.001f
            )
                Fail("Inactive or misaligned destination view " + peek.Target);
            _checks.Add(
                "live view "
                    + peek.Target
                    + " frames="
                    + peek.RenderedFrames
                    + " eye error(m)="
                    + error.ToString("F4")
                    + " fov="
                    + cam.fieldOfView
            );
        }

        private IEnumerator Side(int site, bool leaving)
        {
            Vector3 mouth = P(site, 0, -3.35f);
            Vector3 side = P(site, -4.2f, -3.35f);
            yield return Go(side, leaving ? Hub : mouth, "side-" + site);
            yield return Go(leaving ? Hub : mouth, leaving ? Hub : P(site, 0, 9), "mouth-" + site);
            if (!leaving && _route.Junction.NearestSite(Position) != site)
                Fail("incorrect side branch");
        }

        private IEnumerator Look(Vector3 target, string still)
        {
            int settled = 0;
            for (int i = 0; i < 36 && (!_inspectWalls || settled < 4); i++)
            {
                Drive(Vector3.zero, target);
                yield return null;
                var camera = _route.View.transform;
                settled =
                    Vector3.Angle(camera.forward, target - camera.position) < .2f ? settled + 1 : 0;
            }
            _still = still;
            yield return null;
        }

        private IEnumerator Go(Vector3 goal, Vector3 look, string label)
        {
            _leg = label;
            float start = Time.time;
            float distance = Vector3.Distance(Position, goal);
            while ((_lastError = Vector3.Distance(Position, goal)) > 0.14f)
            {
                if (Time.time - start > 5f + distance / (_route.Motor.FlightSpeed * .42f))
                    Fail("unreached waypoint");
                Vector3 delta = goal - Position;
                Drive(Vector3.ClampMagnitude(delta * 2, _route.Motor.FlightSpeed * .95f), look);
                yield return null;
            }
            _checks.Add(label);
            _route.Motor.ClearIntent();
        }

        private void Drive(Vector3 velocity, Vector3 look)
        {
            Transform eye = _route.View.transform;
            Vector3 desired = look - eye.position;
            if (desired.sqrMagnitude < 0.04f)
                desired = eye.forward;
            float yaw = Vector3.SignedAngle(
                Vector3.ProjectOnPlane(eye.forward, Vector3.up),
                Vector3.ProjectOnPlane(desired, Vector3.up),
                Vector3.up
            );
            float pitch =
                Mathf.Asin(desired.normalized.y) * Mathf.Rad2Deg
                - Mathf.Asin(eye.forward.y) * Mathf.Rad2Deg;
            Vector3 forward = Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized;
            float advance =
                Vector3.Dot(velocity, forward)
                / (_route.Motor.FlightSpeed * Mathf.Max(0.3f, Vector3.Dot(forward, eye.forward)));
            float strafe = Vector3.Dot(velocity, eye.right) / _route.Motor.FlightSpeed;
            _route.Motor.Lift = Mathf.Clamp(
                velocity.y / _route.Motor.FlightSpeed - eye.forward.y * advance,
                -1,
                1
            );
            _route.Motor.Read(
                new OperationIntent(new Vector2(strafe, advance), Vector2.zero),
                Time.deltaTime,
                new Vector2(Mathf.Clamp(yaw, -5, 5), Mathf.Clamp(pitch, -4, 4))
            );
        }

        private void Fail(string reason)
        {
            foreach (var hit in UnityEngine.Physics.OverlapSphere(Position, 1.25f))
                _checks.Add("near " + hit.name + " in " + hit.transform.parent?.name);
            Finish(reason);
            throw new InvalidOperationException(reason + " " + _leg + " " + Position);
        }

        private void Finish(string result)
        {
            _done = true;
            Result = result;
            bool success = result == "passed";
            try
            {
                if (_soak != null)
                    FinishSoak(result);
                File.WriteAllLines(
                    Path.Combine(_output, "route.txt"),
                    new[]
                    {
                        result,
                        "leg " + _leg,
                        "position " + Position,
                        "remaining " + _lastError,
                        "frames " + _index,
                        "screen " + Screen.width + " x " + Screen.height,
                    }
                );
                File.WriteAllLines(Path.Combine(_output, "checks.txt"), _checks);
            }
            catch (Exception error)
            {
                success = false;
                Debug.LogException(error);
            }
            finally
            {
                Application.Quit(success ? 0 : 1);
            }
        }

        private void OnDestroy()
        {
            if (_frame != null)
                Destroy(_frame);
        }
    }
}
