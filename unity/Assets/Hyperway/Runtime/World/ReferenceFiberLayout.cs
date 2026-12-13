using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    // The reference supplies screen-space alignment only. Everything visible here
    // is a metre-scale surface in the physics scene, including the distant crossings.
    public sealed class ReferenceFiberLayout : MonoBehaviour
    {
        public const float FieldOfView = 57f;
        public const float SpaceUnit = 5.5f;
        public const float AcrossPitch = 54f * SpaceUnit,
            UprightPitch = 42.5f * SpaceUnit,
            LayerSpacing = 35.8f * SpaceUnit;
        private const float UprightWidth = 21.0f * SpaceUnit,
            AcrossWidth = 14.0f * SpaceUnit,
            Thickness = 9.6f * SpaceUnit;
        private const int Radius = 4,
            Side = Radius * 2 + 1;
        public static readonly Vector3 Eye = new Vector3(0, .75f, 0);
        private readonly Dictionary<(int, int, int, int), Mesh> _shapes =
            new Dictionary<(int, int, int, int), Mesh>();
        private readonly Transform[,,] _runs = new Transform[4, Side, Side];
        private readonly Transform[] _referenceRing = new Transform[6];
        private Vector3Int _cell;
        private bool _placed;
        private Transform _horizon;
        private Material _farMaterial,
            _surface,
            _veil;
        private Material[] _layerMaterials;
        public Vector3 Cross { get; private set; }
        public Vector3 Across { get; private set; }
        public Vector3 Upright { get; private set; }
        public Vector3 Normal { get; private set; }

        // Cell coordinates count transverse periods and individual layers in depth.
        // Their half-period translation exchanges neighboring layers exactly.
        public Vector3 Point(float x, float y, float layer) =>
            Cross
            + Across * (x * AcrossPitch)
            + Upright * (y * UprightPitch)
            + Normal * (layer * LayerSpacing);

        public Vector3 Step => Point(.5f, .5f, 1) - Cross;

        public static readonly Quaternion FrameRotation = CreateFrameRotation();

        private static Quaternion CreateFrameRotation()
        {
            float tangent = Mathf.Tan(FieldOfView * Mathf.Deg2Rad * .5f);
            var ray = new Vector3((.472f - .5f) * tangent * 32 / 9, (.5f - .404f) * tangent * 2, 1);
            var across = (new Vector3(1, -.357f, 0) + ray * .345f).normalized;
            var projected = new Vector3(.265f, 1, 0);
            var upright = (
                projected - ray * (Vector3.Dot(across, projected) / Vector3.Dot(across, ray))
            ).normalized;
            return Quaternion.LookRotation(Vector3.Cross(across, upright), upright);
        }

        public void Build(Material surface)
        {
            UpdateLightAddress();
            _surface = surface != null ? new Material(surface) : null;
            if (surface != null)
            {
                _veil = new Material(surface)
                {
                    name = "Transmitting fiber plies",
                    renderQueue = (int)RenderQueue.Transparent,
                };
                _veil.SetInt("_Veil", 1);
                _veil.SetInt("_SourceBlend", (int)BlendMode.SrcAlpha);
                _veil.SetInt("_DestBlend", (int)BlendMode.OneMinusSrcAlpha);
                _veil.SetInt("_DepthWrite", 0);
            }
            _layerMaterials = new[] { _surface, _veil };
            float tangent = Mathf.Tan(FieldOfView * Mathf.Deg2Rad * .5f);
            var ray = new Vector3((.472f - .5f) * tangent * 32 / 9, (.5f - .404f) * tangent * 2, 1);
            Cross = Eye + ray * (39f * SpaceUnit);
            Across = FrameRotation * Vector3.right;
            Upright = FrameRotation * Vector3.up;
            Normal = FrameRotation * Vector3.forward;
            Follow(Eye);
            _horizon = new GameObject("Unresolved distant material").transform;
            _horizon.SetParent(transform, false);
            // Opaque radiance beyond the last resolved fiber. Its closed surface is
            // rendered before the transmissive crossings in every look direction.
            if (surface != null)
            {
                var backdrop = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                backdrop.name = "Beyond the resolved weave";
                backdrop.GetComponent<Collider>().enabled = false;
                backdrop.transform.SetParent(_horizon, false);
                backdrop.transform.localScale = Vector3.one * (485 * SpaceUnit);
                _farMaterial = new Material(surface);
                _farMaterial.SetFloat("_Distant", 1);
                _farMaterial.SetFloat("_Cull", (float)CullMode.Front);
                _farMaterial.renderQueue = (int)RenderQueue.Background;
                var renderer = backdrop.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = _farMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            for (int i = 0; i < 6; i++)
            {
                var q =
                    i < 4
                        ? Quaternion.Euler(0, i * 90, 0)
                        : Quaternion.Euler(i == 4 ? 90 : -90, 0, 0);
                Band(
                    _horizon,
                    q * Vector3.forward * (215 * SpaceUnit),
                    q * Vector3.right,
                    q * Vector3.back,
                    440 * SpaceUnit,
                    1.2f,
                    440 * SpaceUnit,
                    5,
                    false
                );
            }
        }

        // Both bundles share one interval per axis at a crossing. The six
        // intersection planes are also the optical and physical exhibit limits.
        public static readonly Vector3 SliceHalf =
            new Vector3(UprightWidth, AcrossWidth, Thickness) * .5f;
        private readonly Vector3[] _sitePivot = new Vector3[3];
        private readonly float[] _siteScales = new float[3];
        private GameObject[] _sliceAssets;
        public readonly List<HistoryPeek> Views = new List<HistoryPeek>();
        private Material _viewMaterial;

        public HistoryPeek ClosestSpace(Vector3 position)
        {
            HistoryPeek best = null;
            float distance = float.PositiveInfinity;
            foreach (var view in Views)
            {
                float d = (view.transform.position - position).sqrMagnitude;
                if (d < distance)
                {
                    best = view;
                    distance = d;
                }
            }
            return best;
        }

        public HistoryPeek TargetSpace(Camera camera) =>
            TargetSpace(new Ray(camera.transform.position, camera.transform.forward));

        internal HistoryPeek TargetSpace(Ray sight)
        {
            var eye = sight.origin;
            var direction = sight.direction;
            HistoryPeek best = null;
            float distance = float.PositiveInfinity;
            var bounds = new Bounds(Vector3.zero, SliceHalf * 2);
            foreach (var view in Views)
            {
                var frame = view.transform;
                var ray = new Ray(
                    frame.InverseTransformPoint(eye),
                    frame.InverseTransformDirection(direction)
                );
                if (bounds.Contains(ray.origin))
                    return view;
                if (bounds.IntersectRay(ray, out float d) && d < distance)
                {
                    best = view;
                    distance = d;
                }
            }
            if (
                best != null
                && UnityEngine.Physics.Raycast(
                    eye,
                    direction,
                    out var hit,
                    Mathf.Max(0, distance - .15f),
                    UnityEngine.Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore
                )
                && hit.transform.IsChildOf(transform)
            )
                return null;
            return best;
        }

        public void BindSpaceViews(Material viewMaterial)
        {
            _viewMaterial = viewMaterial;
            foreach (var view in Views)
                view.CreateSurface(viewMaterial);
        }

        private readonly Dictionary<(int, int, int, int), GameObject> _slices =
            new Dictionary<(int, int, int, int), GameObject>();

        // The same unbounded lattice carries three finite histories. Only local
        // metres are rebased. Epochs always use the original signed grid address.
        private Vector3Int _originGrid;
        public Vector3 OriginOffset =>
            Across * (_originGrid.x * AcrossPitch)
            + Upright * (_originGrid.y * UprightPitch)
            + Normal * (_originGrid.z * LayerSpacing);

        public static int EpochAt(int site, int i, int j, int k)
        {
            int step =
                site == 0 ? i
                : site == 1 ? (k >> 1) + 2
                : j + 2;
            return Mathf.Clamp(step, 0, DestinationHistory.StageCount - 1);
        }

        public int BoundaryAt(int site, Vector3 position)
        {
            var local = position - Cross;
            int layer = Mathf.RoundToInt(Vector3.Dot(local, Normal) / LayerSpacing);
            float stagger = (layer & 1) * .5f;
            float progress =
                site == 0 ? _originGrid.x + Vector3.Dot(local, Across) / AcrossPitch - stagger
                : site == 1 ? (_originGrid.z + Vector3.Dot(local, Normal) / LayerSpacing) * .5f + 2
                : _originGrid.y + Vector3.Dot(local, Upright) / UprightPitch - stagger + 1.5f;
            return progress < -.5f ? -1
                : progress >= DestinationHistory.StageCount - .5f ? 1
                : 0;
        }

        public Vector3 Rebase(Vector3 observer)
        {
            var x = Vector3.Dot(observer, Across);
            var y = Vector3.Dot(observer, Upright);
            var z = Vector3.Dot(observer, Normal);
            if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(y), Mathf.Abs(z)) < 900f)
                return Vector3.zero;
            // Always move by an even number of layers to retain their half-cell stagger.
            var periods = new Vector3Int(
                Mathf.RoundToInt(x / AcrossPitch),
                Mathf.RoundToInt(y / UprightPitch),
                2 * Mathf.RoundToInt(z / (2 * LayerSpacing))
            );
            var shift =
                Across * (periods.x * AcrossPitch)
                + Upright * (periods.y * UprightPitch)
                + Normal * (periods.z * LayerSpacing);
            _originGrid += periods;
            var old = new Dictionary<(int, int, int, int), GameObject>(_slices);
            _slices.Clear();
            foreach (var entry in old)
            {
                var (site, i, j, k) = entry.Key;
                var slice = entry.Value;
                slice.transform.position -= shift;
                slice.GetComponent<HistoryPeek>().UpdateBeamOrigin();
                _slices.Add((site, i - periods.x, j - periods.y, k - periods.z), slice);
            }
            _placed = false;
            UpdateLightAddress();
            return shift;
        }

        public Vector3 ResetAddress()
        {
            var shift = OriginOffset;
            if (_originGrid == Vector3Int.zero)
                return shift;
            foreach (var slice in _slices.Values)
            {
                slice.SetActive(false);
                Destroy(slice);
            }
            _slices.Clear();
            Views.Clear();
            _originGrid = Vector3Int.zero;
            _placed = false;
            UpdateLightAddress();
            Follow(Eye);
            return shift;
        }

        private void UpdateLightAddress()
        {
            // Only nearby sources can be sampled. Saturation here keeps shader
            // coordinates precise even thousands of pitches past an endpoint.
            Shader.SetGlobalVector(
                "_BeamEpochOffset",
                new Vector4(
                    Mathf.Clamp(_originGrid.x, -128, 128),
                    Mathf.Clamp(_originGrid.y, -128, 128),
                    Mathf.Clamp(_originGrid.z / 2, -128, 128),
                    DestinationHistory.StageCount
                )
            );
        }

        // Midway between transverse layers and a quarter pitch from both depth
        // strands lies a free-flight aisle. Its nearest local crossing always stays
        // at the same metric position as the surrounding solid runs.
        public Vector3 DistantAisle(Vector3 observer)
        {
            var relative = observer - Cross;
            float x = Mathf.Round(Vector3.Dot(relative, Across) / AcrossPitch - .25f) + .25f;
            float y = Mathf.Round(Vector3.Dot(relative, Upright) / UprightPitch - .25f) + .25f;
            float z = Mathf.Round(Vector3.Dot(relative, Normal) / LayerSpacing - .5f) + .5f;
            return Point(x, y, z);
        }

        public Vector3 EpochStep(int site) =>
            site == 0 ? Across * AcrossPitch
            : site == 1 ? Normal * (2 * LayerSpacing)
            : Upright * UprightPitch;

        public Vector3 SliceCenter(int site, int i = 0, int j = 0, int k = 0)
        {
            float shift = (k & 1) * .5f;
            return Point(i + shift + (site == 1 ? .5f : 0), j + shift + (site == 2 ? .5f : 0), k);
        }

        // Measure against the two generated bundle colliders, even while their shared
        // interval is transmissive. Check each baked corner in the same basis as the six faces.
        public float CheckVolume(HistoryPeek view)
        {
            var frame = view.transform;
            var lower = Vector3.one * float.NegativeInfinity;
            var upper = Vector3.one * float.PositiveInfinity;
            int matching = 0;
            foreach (var run in _runs)
            {
                if (run == null)
                    continue;
                var point = run.InverseTransformPoint(frame.position);
                if (point.x * point.x + point.y * point.y > .002f)
                    continue;
                var shape = run.GetComponent<BoxCollider>();
                if (Mathf.Abs(point.z) > shape.size.z * .5f)
                    continue;
                var ext = shape.size * .5f;
                var axes = new[] { Across, Upright, Normal };
                var span = Vector3.zero;
                for (int i = 0; i < 3; i++)
                {
                    var axis = run.InverseTransformDirection(axes[i]);
                    span[i] =
                        Mathf.Abs(axis.x) * ext.x
                        + Mathf.Abs(axis.y) * ext.y
                        + Mathf.Abs(axis.z) * ext.z;
                }
                var mid = frame.InverseTransformPoint(run.TransformPoint(shape.center));
                lower = Vector3.Max(lower, mid - span);
                upper = Vector3.Min(upper, mid + span);
                matching++;
            }
            if (matching != 2)
                throw new InvalidOperationException(
                    "Expected a pair of intersecting fibers, got " + matching
                );
            float error = Mathf.Max((lower + SliceHalf).magnitude, (upper - SliceHalf).magnitude);
            foreach (var collider in frame.GetComponentsInChildren<MeshCollider>(true))
            {
                var bounds = collider.sharedMesh.bounds;
                for (int mask = 0; mask < 8; mask++)
                {
                    var p = bounds.min;
                    for (int n = 0; n < 3; n++)
                        if ((mask & (1 << n)) != 0)
                            p[n] = bounds.max[n];
                    var local = frame.InverseTransformPoint(collider.transform.TransformPoint(p));
                    for (int n = 0; n < 3; n++)
                        error = Mathf.Max(error, lower[n] - local[n], local[n] - upper[n]);
                }
            }
            return error;
        }

        public void BuildSlices(GameObject[] scenes)
        {
            _sliceAssets = scenes;
            for (int site = 0; site < 3; site++)
            {
                var bounds = scenes[site * DestinationHistory.StageCount]
                    .GetComponent<MeshCollider>()
                    .sharedMesh.bounds;
                for (int stage = 1; stage < DestinationHistory.StageCount; stage++)
                    bounds.Encapsulate(
                        scenes[site * DestinationHistory.StageCount + stage]
                            .GetComponent<MeshCollider>()
                            .sharedMesh.bounds
                    );
                var allowed = SliceHalf * 1.94f;
                _siteScales[site] = Mathf.Min(
                    1.65f,
                    Mathf.Min(
                        allowed.x / bounds.size.x,
                        Mathf.Min(allowed.y / bounds.size.y, allowed.z / bounds.size.z)
                    )
                );
                var pivot = bounds.center;
                if (site == 0)
                {
                    // Leave a shallow section of earth below the road while fitting
                    // every epoch, including its foundations, within the same planes.
                    float scale = _siteScales[site];
                    float grade =
                        DestinationEnvironment.GateGrade - DestinationHistory.SpaceOrigin(site).y;
                    float low = bounds.max.y - allowed.y * .5f / scale;
                    float high = bounds.min.y + allowed.y * .5f / scale;
                    pivot.y = Mathf.Clamp(grade + (SliceHalf.y - 6f) / scale, low, high);
                }
                _sitePivot[site] = pivot;
            }
            foreach (var mat in _layerMaterials)
            {
                mat.SetVector(
                    "_StudyPitch",
                    new Vector4(AcrossPitch, UprightPitch, LayerSpacing, 0)
                );
                mat.SetVector("_StudyOrigin", Cross);
                mat.SetVector("_SliceHalf", SliceHalf);
            }
            StreamSlices();
            FitRunColliders();
        }

        private void StreamSlices()
        {
            if (_sliceAssets == null)
                return;
            var streamCenter = Point(_cell.x, _cell.y, _cell.z);
            var expired = new HashSet<(int, int, int, int)>(_slices.Keys);
            for (int k = _cell.z - 2; k <= _cell.z + 2; k++)
            for (int j = _cell.y - 2; j <= _cell.y + 2; j++)
            for (int i = _cell.x - 2; i <= _cell.x + 2; i++)
            for (int site = 0; site < 3; site++)
            {
                int stage = EpochAt(site, i + _originGrid.x, j + _originGrid.y, k + _originGrid.z);
                var center = SliceCenter(site, i, j, k);
                if ((streamCenter - center).sqrMagnitude > 100 * 100 * SpaceUnit * SpaceUnit)
                    continue;
                var key = (site, i, j, k);
                expired.Remove(key);
                if (_slices.ContainsKey(key))
                    continue;
                var slice = new GameObject(HistoryJunction.Labels[site]);
                slice.transform.SetParent(transform, false);
                slice.transform.SetPositionAndRotation(
                    center,
                    Quaternion.LookRotation(Normal, Upright)
                );
                var content = Instantiate(
                    _sliceAssets[site * DestinationHistory.StageCount + stage],
                    slice.transform,
                    false
                ).transform;
                content.localScale = Vector3.one * _siteScales[site];
                content.localPosition = -_sitePivot[site] * _siteScales[site];
                var view = slice.AddComponent<HistoryPeek>();
                view.ExhibitOffset = _sitePivot[site];
                view.ExhibitScale = _siteScales[site];
                view.Site = site;
                view.Stage = stage;
                view.Volume = true;
                Views.Add(view);
                if (_viewMaterial != null)
                    view.CreateSurface(_viewMaterial);
                _slices.Add(key, slice);
            }
            foreach (var key in expired)
            {
                Views.Remove(_slices[key].GetComponent<HistoryPeek>());
                Destroy(_slices[key]);
                _slices.Remove(key);
            }
        }

        // The crossing volume displaces the middle of both solid runs. Keep the
        // collider for each surviving interval and let real site triangles fill the cut.
        private readonly Dictionary<Transform, List<BoxCollider>> _segments =
            new Dictionary<Transform, List<BoxCollider>>();

        private void FitRunColliders()
        {
            if (_sliceAssets == null)
                return;
            var holes = new List<float>();
            foreach (var run in _runs)
            {
                var whole = run.GetComponent<BoxCollider>();
                holes.Clear();
                foreach (var slice in _slices.Values)
                {
                    Vector3 local = run.InverseTransformPoint(slice.transform.position);
                    if (local.x * local.x + local.y * local.y < .001f)
                        holes.Add(local.z);
                }
                whole.enabled = holes.Count == 0;
                if (!_segments.TryGetValue(run, out var segments))
                    _segments[run] = segments = new List<BoxCollider>();
                int count = 0;
                if (holes.Count != 0)
                {
                    holes.Sort();
                    float half = whole.size.z * .5f,
                        first = -half;
                    Vector3 dir = run.forward;
                    float gap =
                        Mathf.Abs(Vector3.Dot(dir, Across)) * SliceHalf.x
                        + Mathf.Abs(Vector3.Dot(dir, Upright)) * SliceHalf.y
                        + Mathf.Abs(Vector3.Dot(dir, Normal)) * SliceHalf.z;
                    void Segment(float end)
                    {
                        if (end - first <= .001f)
                            return;
                        if (count == segments.Count)
                            segments.Add(run.gameObject.AddComponent<BoxCollider>());
                        var part = segments[count++];
                        part.center = Vector3.forward * ((end + first) * .5f);
                        part.size = new Vector3(whole.size.x, whole.size.y, end - first);
                        part.enabled = true;
                    }
                    foreach (float hole in holes)
                    {
                        Segment(Mathf.Min(half, hole - gap));
                        first = Mathf.Max(first, hole + gap);
                    }
                    Segment(half);
                }
                for (int i = count; i < segments.Count; i++)
                    segments[i].enabled = false;
            }
        }

        private static int Slot(int index) => ((index % Side) + Side) % Side;

        private Transform Place(int family, int i, int j, Vector3 center)
        {
            int a = Slot(i),
                b = Slot(j);
            var run = _runs[family, a, b];
            if (run == null)
            {
                bool across = family == 0,
                    upright = family == 1;
                float pitch =
                    across ? AcrossPitch
                    : upright ? UprightPitch
                    : LayerSpacing;
                float span = pitch * (Side + 2);
                float width =
                    across ? AcrossWidth
                    : upright ? UprightWidth
                    : family == 2 ? AcrossWidth
                    : UprightWidth;
                var axis =
                    across ? Across
                    : upright ? Upright
                    : Normal;
                var front =
                    family < 2 ? -Normal
                    : family == 2 ? Across
                    : -Upright;
                // Every run uses the same extent on each shared transverse axis.
                // A depth run alternately meets an across and an upright run.
                float thickness =
                    family < 2 ? Thickness
                    : family == 2 ? UprightWidth
                    : AcrossWidth;
                var band = Band(transform, center, axis, front, width, thickness, span, family);
                var properties = new MaterialPropertyBlock();
                properties.SetFloat("_CrossPeriod", pitch);
                properties.SetFloat("_Family", family);
                properties.SetVector("_BasisAcross", Across);
                properties.SetVector("_BasisUpright", Upright);
                properties.SetVector("_BasisNormal", Normal);
                properties.SetFloat("_LayerOffset", Vector3.Dot(Cross, Normal) / LayerSpacing);
                properties.SetFloat("_LayerSpacing", LayerSpacing);
                properties.SetFloat("_RunHalfLength", span * .5f);
                float first =
                    across ? UprightWidth * .5f
                    : upright ? AcrossWidth * .5f
                    : Thickness * .5f;
                // The rails in depth meet just one transverse run per layer.
                properties.SetVector("_CrossCenters", new Vector4(0, pitch * .5f, 0, 0));
                properties.SetVector(
                    "_CrossWidths",
                    new Vector4(first, family < 2 ? first : 0, 0, 0)
                );
                var renderer = band.GetComponent<MeshRenderer>();
                renderer.SetPropertyBlock(properties);
                renderer.sharedMaterials = _layerMaterials;
                run = _runs[family, a, b] = band.transform;
            }
            run.localPosition = center;
            return run;
        }

        public void Follow(Vector3 observer)
        {
            if (_horizon != null)
                _horizon.position = observer;
            var offset = observer - Cross;
            var cell = new Vector3Int(
                Mathf.RoundToInt(Vector3.Dot(offset, Across) / AcrossPitch),
                Mathf.RoundToInt(Vector3.Dot(offset, Upright) / UprightPitch),
                Mathf.RoundToInt(Vector3.Dot(offset, Normal) / LayerSpacing)
            );
            if (_placed && cell == _cell)
                return;
            _placed = true;
            _cell = cell;
            for (int j = -Radius; j <= Radius; j++)
            {
                int layer = cell.z + j;
                float shift = (layer & 1) * .5f;
                for (int i = -Radius; i <= Radius; i++)
                {
                    int row = cell.y + i,
                        column = cell.x + i;
                    var horizontal = Place(
                        0,
                        row,
                        layer,
                        Point(cell.x + shift, row + shift, layer)
                    );
                    var vertical = Place(
                        1,
                        column,
                        layer,
                        Point(column + shift, cell.y + shift, layer)
                    );
                    if (layer == 0 && row == 0)
                        _referenceRing[0] = horizontal;
                    if (layer == -1 && column == 0)
                        _referenceRing[2] = vertical;
                    if (layer == -1 && row == 0)
                        _referenceRing[3] = horizontal;
                    if (layer == 0 && column == 0)
                        _referenceRing[5] = vertical;
                    row = cell.y + j;
                    var first = Place(2, column, row, Point(column + .5f, row, cell.z));
                    var second = Place(3, column, row, Point(column, row + .5f, cell.z));
                    if (column == 0 && row == 0)
                    {
                        _referenceRing[1] = first;
                        _referenceRing[4] = second;
                    }
                }
            }
            StreamSlices();
            FitRunColliders();
        }

        public void ShowTransmission(bool enabled)
        {
            if (_surface != null)
                _surface.SetFloat("_Weave", enabled ? 1 : 0);
            if (_veil != null)
                _veil.SetFloat("_Weave", enabled ? 1 : 0);
        }

        public float[] RightRingAngles()
        {
            var result = new float[_referenceRing.Length];
            for (int i = 0; i < result.Length; i++)
                result[i] = Vector3.Angle(
                    _referenceRing[i].forward,
                    _referenceRing[(i + 1) % result.Length].forward
                );
            return result;
        }

        public float RightRingJointGap()
        {
            float largest = 0;
            for (int i = 0; i < _referenceRing.Length; i++)
            {
                var first = _referenceRing[i];
                var second = _referenceRing[(i + 1) % _referenceRing.Length];
                // Closest points on the two orthogonal finite runs. Even the
                // shortest visible ply must reach the crossing after end trimming.
                Vector3 span = second.position - first.position;
                float alongFirst = first.GetComponent<BoxCollider>().size.z * .5f - 1.3f;
                float alongSecond = second.GetComponent<BoxCollider>().size.z * .5f - 1.3f;
                var p =
                    first.position
                    + first.forward
                        * Mathf.Clamp(Vector3.Dot(span, first.forward), -alongFirst, alongFirst);
                var q =
                    second.position
                    + second.forward
                        * Mathf.Clamp(
                            Vector3.Dot(-span, second.forward),
                            -alongSecond,
                            alongSecond
                        );
                largest = Mathf.Max(largest, Vector3.Distance(p, q));
            }
            return largest;
        }

        // Measure the emitted triangles, including their signed plane positions.
        // A single strand on a protruding crown does not qualify as a shared face.
        public float[] RightRingFaceSteps()
        {
            var result = new float[_referenceRing.Length];
            for (int i = 0; i < result.Length; i++)
            {
                var a = _referenceRing[i];
                var b = _referenceRing[(i + 1) % result.Length];
                var normal = Vector3.Cross(a.forward, b.forward).normalized;
                float best = float.PositiveInfinity;
                foreach (float sign in new[] { -1f, 1f })
                {
                    var side = normal * sign;
                    if (
                        TryFlatSide(a, side, out float first)
                        && TryFlatSide(b, side, out float second)
                    )
                        best = Mathf.Min(best, Mathf.Abs(first - second));
                }
                result[i] = best;
            }
            return result;
        }

        private static bool TryFlatSide(Transform run, Vector3 side, out float distance)
        {
            var mesh = run.GetComponent<MeshFilter>().sharedMesh;
            var vertices = mesh.vertices;
            var indices = mesh.GetTriangles(mesh.subMeshCount - 1); // Full original surface, once.
            Vector3 dir = run.InverseTransformDirection(side);
            float support = float.NegativeInfinity;
            foreach (var v in vertices)
                support = Mathf.Max(support, Vector3.Dot(dir, v));
            float area = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                var a = vertices[indices[i]];
                var b = vertices[indices[i + 1]];
                var c = vertices[indices[i + 2]];
                if (
                    support - Vector3.Dot(dir, a) > .0005f
                    || support - Vector3.Dot(dir, b) > .0005f
                    || support - Vector3.Dot(dir, c) > .0005f
                )
                    continue;
                area += Mathf.Max(0, Vector3.Dot(dir, Vector3.Cross(b - a, c - a))) * .5f;
            }
            var size = run.GetComponent<BoxCollider>().size;
            float full = size.z * (Mathf.Abs(dir.x) > .5f ? size.y : size.x);
            distance = Vector3.Dot(run.position, side) + support;
            return area > .85f * full;
        }

        public float MaxGrainAxisError(out int bundles)
        {
            bundles = 0;
            float worst = 0;
            foreach (var run in _runs)
            {
                if (run == null)
                    continue;
                var dir = run.forward;
                float error = Mathf.Min(
                    Vector3.Cross(dir, Across).magnitude,
                    Mathf.Min(
                        Vector3.Cross(dir, Upright).magnitude,
                        Vector3.Cross(dir, Normal).magnitude
                    )
                );
                worst = Mathf.Max(worst, Mathf.Asin(Mathf.Clamp01(error)) * Mathf.Rad2Deg);
                bundles++;
            }
            return worst;
        }

        private GameObject Band(
            Transform parent,
            Vector3 center,
            Vector3 lengthAxis,
            Vector3 front,
            float width,
            float thickness,
            float length,
            int kind,
            bool solid = true
        )
        {
            var key = (
                Mathf.RoundToInt(width * 100),
                Mathf.RoundToInt(thickness * 100),
                Mathf.RoundToInt(length * 100),
                kind
            );
            if (!_shapes.TryGetValue(key, out var mesh))
            {
                mesh = Ribbon(width, thickness, length, kind);
                _shapes.Add(key, mesh);
            }
            var go = new GameObject(kind == 5 ? "Distant surface" : "Continuous material bundle");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = Quaternion.LookRotation(lengthAxis, front);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var draw = go.AddComponent<MeshRenderer>();
            draw.sharedMaterial = _surface;
            draw.shadowCastingMode = ShadowCastingMode.Off;
            if (solid)
            {
                var col = go.AddComponent<BoxCollider>();
                col.size = new Vector3(width, thickness, length);
            }
            return go;
        }

        public float ClearDiameter(Vector3 eye)
        {
            UnityEngine.Physics.SyncTransforms();
            float low = 0,
                high = AcrossPitch * 2f;
            for (int i = 0; i < 12; i++)
            {
                float radius = (low + high) * .5f;
                bool touches = Array.Exists(
                    UnityEngine.Physics.OverlapSphere(eye, radius),
                    hit => hit.transform.IsChildOf(transform)
                );
                if (touches)
                    high = radius;
                else
                    low = radius;
            }
            return low * 2;
        }

        private static float Noise(int i, int salt)
        {
            unchecked
            {
                uint x = (uint)(i * 2654435761L + salt * 2246822519L);
                x ^= x >> 15;
                x *= 2246822519U;
                x ^= x >> 13;
                return (x & 65535) / 65535f;
            }
        }

        private static Mesh Ribbon(float width, float depth, float length, int kind)
        {
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var colors = new List<Color>();
            var plies = new List<Vector2>();
            float ply = 0,
                thread = .5f,
                trimStart = 0,
                trimEnd = 0;
            var triangles = new List<int>();
            var opaqueTriangles = new List<int>();
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
            {
                int j = vertices.Count;
                foreach (var point in new[] { a, b, c, d })
                {
                    var p = point;
                    p.z += p.z < 0 ? trimStart : -trimEnd;
                    vertices.Add(p);
                    uv.Add(new Vector2(p.x, p.z));
                    colors.Add(color);
                    plies.Add(new Vector2(thread, ply));
                }
                var indices = new[] { j, j + 1, j + 2, j, j + 2, j + 3 };
                triangles.AddRange(indices);
                // Inner plies never reach the opaque pass's .998 alpha cutoff.
                if (ply == 0)
                    opaqueTriangles.AddRange(indices);
            }

            float z = length * .5f,
                y = -depth * .5f,
                xmin = -width * .5f,
                xmax = width * .5f;
            int count =
                kind == 5 ? 1 : Mathf.RoundToInt(width / SpaceUnit * (kind == 2 ? 4.2f : 6.8f));
            float sum = 0;
            var widths = new float[count];
            for (int i = 0; i < count; i++)
            {
                widths[i] = .28f + Mathf.Pow(Noise(i, kind + 22), 1.6f) * 2.3f;
                sum += widths[i];
            }
            float left = xmin,
                previousCrown = 0;
            for (int i = 0; i < count; i++)
            {
                thread = Noise(i, kind + 44);
                if (kind != 5)
                {
                    trimStart = .96f * Noise(i / 2, kind + 71) + .25f * thread;
                    trimEnd = 1.05f * Noise(i / 3, kind + 93) + .22f * (1 - thread);
                }
                float w = widths[i] / sum * width,
                    right = left + w;
                float r = Noise(i, kind + 7),
                    group = Noise(i / 5, kind + 111);
                float tint = .09f + .30f * group + .075f * r,
                    polish = .025f + .12f * r;
                Color shade =
                    kind == 0
                        ? new Color(tint * 1.08f, tint * .94f, tint * .72f)
                        : new Color(tint * .96f, tint * .87f, tint * .71f);
                float lane = (left - xmin) / width;
                if (kind == 0 && ((lane > .20f && lane < .259f) || (lane > .605f && lane < .652f)))
                {
                    shade = new Color(.99f, .94f, .82f);
                    polish = .89f;
                }
                else if (kind == 0 && lane > .72f && lane < .77f)
                {
                    shade = new Color(.50f, .63f, .65f);
                    polish = .7f;
                }
                else if ((lane > .37f && lane < .49f) || (kind == 1 && lane > .65f && lane < .79f))
                {
                    shade = new Color(.052f, .077f, .069f);
                    polish = .026f;
                }
                else if (i % 37 == 4)
                {
                    shade = new Color(.64f, .56f, .42f);
                    polish = .48f;
                }
                if (kind == 2)
                {
                    shade = Color.Lerp(shade, new Color(.16f, .18f, .16f), .45f);
                    polish *= .72f;
                }
                if (kind == 1 && (lane > .526f && lane < .538f || lane > .18f && lane < .194f))
                {
                    shade = new Color(.68f, .55f, .37f);
                    polish = .29f;
                }
                if (kind == 3)
                {
                    shade = new Color(tint * .63f, tint * .78f, tint * .76f);
                    polish = lane > .72f && lane < .77f ? .42f : .065f;
                }
                if (kind == 4)
                {
                    shade = new Color(tint * 1.14f, tint * .85f, tint * .73f);
                    polish = .12f + group * .23f;
                }
                if (kind == 5)
                {
                    shade = new Color(.008f, .011f, .012f);
                    polish = 0;
                }
                var color = shade.linear;
                color.a = polish;
                float crown =
                    depth * .5f + (r - .48f) * .12f + (kind == 0 && i % 6 == 2 ? .074f : 0);
                if (kind == 0)
                    crown += .16f * Mathf.Cos(lane * 31f);
                if (kind == 1)
                    crown += .085f * Mathf.Sin(lane * 17f);
                crown = Mathf.Min(crown, depth * .5f - .018f);
                float groove = Mathf.Min(w * .22f, .075f);
                float x1 = left + groove,
                    x2 = right - groove;
                void Strip(float x0, float y0, float x3, float y3, Color tone)
                {
                    Quad(
                        new Vector3(x0, y0, -z),
                        new Vector3(x0, y0, z),
                        new Vector3(x3, y3, z),
                        new Vector3(x3, y3, -z),
                        tone
                    );
                }
                var underside = color * .67f;
                underside.a = color.a * .75f;
                Strip(right, y, left, y, underside);
                Strip(left, crown - .12f, x1, crown, color);
                Strip(x1, crown, x2, crown + .015f, color);
                Strip(x2, crown + .015f, right, crown - .12f, color);
                if (kind != 5 && thread > .28f)
                {
                    ply = 1;
                    Strip(x1, crown - .55f, x2, crown - .55f, color);
                    if (thread > .69f)
                    {
                        ply = 2;
                        Strip(x1, crown - 1.28f, x2, crown - 1.28f, color);
                    }
                    Strip(x2, y + .55f, x1, y + .55f, color);
                    ply = 0;
                }
                if (i > 0)
                    Strip(left, previousCrown - .12f, left, crown - .12f, color);
                previousCrown = crown;
                if (i == 0 || i == count - 1)
                {
                    // The exposed returns consist of the edges of material sheets.
                    // They occupy most of the visible area when looking down a branch.
                    int layers = kind == 5 ? 1 : Mathf.CeilToInt(depth / .19f);
                    for (int j = 0; j < layers; j++)
                    {
                        float low = Mathf.Lerp(y, crown - .12f, (float)j / layers);
                        float high = Mathf.Lerp(y, crown - .12f, (float)(j + 1) / layers);
                        float t = .17f + .25f * Noise(j / 3, kind + 31) + .12f * Noise(j, 88);
                        var edge = (
                            kind == 0
                                ? new Color(t * .83f, t, t * 1.03f)
                                : new Color(t * 1.15f, t * .86f, t * .67f)
                        ).linear;
                        edge.a = j % 8 == 2 ? .36f : .10f;
                        if (i == 0)
                            Strip(left, low, left, high, edge);
                        if (i == count - 1)
                            Strip(right, high, right, low, edge);
                    }
                }
                Quad(
                    new Vector3(left, y, -z),
                    new Vector3(left, crown, -z),
                    new Vector3(right, crown, -z),
                    new Vector3(right, y, -z),
                    color
                );
                Quad(
                    new Vector3(right, y, z),
                    new Vector3(right, crown, z),
                    new Vector3(left, crown, z),
                    new Vector3(left, y, z),
                    color
                );
                left = right;
            }
            var mesh = new Mesh { name = "Full-scale ribbon profile" };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uv);
            mesh.SetUVs(1, plies);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            if (kind != 5 && !DestinationFaceViews.ReferenceRendering)
            {
                // Keep the complete ribbon for the transmitted pass. Both submeshes
                // share the authored vertices and the original full-mesh normals.
                mesh.subMeshCount = 2;
                mesh.SetTriangles(opaqueTriangles, 0);
                mesh.SetTriangles(triangles, 1);
            }
            mesh.RecalculateBounds();
            return mesh;
        }

        private void OnDestroy()
        {
            if (_farMaterial != null)
                Destroy(_farMaterial);
            if (_veil != null)
                Destroy(_veil);
            if (_surface != null)
                Destroy(_surface);
            foreach (var mesh in _shapes.Values)
                if (mesh != null)
                    Destroy(mesh);
        }
    }
}
