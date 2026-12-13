using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Resource = UnityEngine.Object;

namespace Hyperway.World
{
    public sealed partial class JunctionRecording
    {
        [Serializable]
        private sealed class SoakReport
        {
            public string status = "running";
            public string failure = "";
            public string startedUtc;
            public double targetSeconds;
            public double elapsedSeconds;
            public int renderedFrames;
            public int referencePlacements;
            public int roundTrips;
            public int[] tripsBySite = new int[3];
            public string[] sites = HistoryJunction.Places;
            public int playedTransitions;
            public int reversedTransitions;
            public float motorDisplacementMeters;
            public string graphicsDevice;
            public string graphicsApi;
            public int width;
            public int height;
            public List<SoakSample> samples = new List<SoakSample>();
        }

        [Serializable]
        private sealed class SoakSample
        {
            public double elapsedSeconds;
            public int renderedFrames;
            public int framesInInterval;
            public double intervalSeconds;
            public double framesPerSecond;
            public string node;
            public int roundTrips;
            public int timelineTransitions;
            public long workingSetBytes;
            public long managedBytes;
            public int controllableObjects;
            public int interactableHere;
            public int gameObjects;
            public int cameras;
            public int renderTextures;
            public int materials;
        }

        private SoakReport _soak;
        private Stopwatch _soakClock;
        private int _soakFirstFrame;
        private int[] _soakItemIdentities;

        public void BeginSoak(M0Corridor route, string output, int minutes)
        {
            _route = route;
            _output = output;
            Directory.CreateDirectory(output);
            if (File.Exists(Path.Combine(output, "soak.json")))
                throw new IOException("Choose a new output folder for the soak run.");
            _soak = new SoakReport
            {
                startedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                targetSeconds = minutes * 60d,
                graphicsDevice = SystemInfo.graphicsDeviceName,
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                width = Screen.width,
                height = Screen.height,
            };
            _soakFirstFrame = Time.frameCount;
            _soakItemIdentities = ControllableIdentities();
            _soakClock = Stopwatch.StartNew();
            StartCoroutine(Guard(Soak(), UpdateSoakSample));
        }

        private int[] ControllableIdentities() =>
            _route
                .World.Objects.Select(item => item.Body.GetInstanceID())
                .OrderBy(id => id)
                .ToArray();

        private IEnumerator Soak()
        {
            yield return null;
            var layout = _route.Junction.Layout;
            if (layout == null)
                Fail("soak requires the playable three-way junction");
            _inspectWalls = true;
            int cycle = 0;
            while (_soakClock.Elapsed.TotalSeconds < _soak.targetSeconds)
            {
                foreach (int site in new[] { 0, 1, 2 })
                {
                    if (_soakClock.Elapsed.TotalSeconds >= _soak.targetSeconds)
                        break;
                    yield return SoakRoundTrip(layout, site, cycle);
                }
                cycle++;
            }

            int minimumTrips = _soak.targetSeconds < 120 ? 1 : 2;
            if (
                _soak.tripsBySite.Any(trips => trips < minimumTrips)
                || _soak.motorDisplacementMeters <= 0
            )
                Fail(
                    "wall-clock run did not complete the required return trips and physical movement"
                );
            if (
                _soak.targetSeconds >= 120
                && (_soak.playedTransitions == 0 || _soak.reversedTransitions == 0)
            )
                Fail("the soak did not cover both timeline directions");
            SampleSoak(force: true);
            var samples = _soak.samples;
            if (
                samples.Count < 2
                || samples.Skip(1).Any(sample => sample.framesInInterval <= 0)
                || samples.Any(sample => sample.workingSetBytes <= 0)
            )
                Fail("missing actual rendered frames or Windows working-set samples");
            Finish("passed");
        }

        private IEnumerator SoakRoundTrip(ReferenceFiberLayout layout, int site, int cycle)
        {
            var world = _route.World;
            string place = HistoryJunction.Places[site];
            var center = layout.SliceCenter(site);
            var radial = (
                site == 0 ? -layout.Normal + layout.Upright * .14f
                : site == 1 ? layout.Upright - layout.Normal * .38f
                : layout.Across + layout.Upright * .13f
            ).normalized;
            _leg = "soak approach " + place;
            yield return FrameWorldPose(center + radial * 95, center, null);
            _soak.referencePlacements++;
            yield return SoakRoam(layout, center, true);
            yield return Look(center - layout.OriginOffset, null);
            var peek = _route.Junction.AimedAt(_route.View);
            if (peek == null || peek.Site != site)
                Fail("player reticle missed the intended destination " + place);

            var destination = peek.Target;
            var before = world.Session.CurrentNode;
            Vector3 origin = Position + layout.OriginOffset;
            Quaternion facing = world.Explorer.rotation;
            float pitch = _route.Motor.Pitch;
            _leg = "soak enter " + destination;
            _route.Journey.Confirm();
            if (!world.Session.CurrentNode.Equals(destination))
                Fail("ordinary confirmation did not enter " + destination + ": " + world.Feedback);

            Vector3 gravity = world.Session.Gravity(destination);
            world.SetGravity(Vector3.zero);
            yield return SoakRoam(layout, Position + _route.View.transform.forward * 6, false);
            world.SetGravity(gravity);
            yield return new WaitForFixedUpdate();

            _leg = "soak timeline " + destination;
            int age = world.Node(destination).StageOrder;
            int direction =
                age == 0 ? 1
                : age == DestinationHistory.StageCount - 1 ? -1
                : (cycle + site) % 2 == 0 ? 1
                : -1;
            world.Timeline.Play(direction);
            double start = _soakClock.Elapsed.TotalSeconds;
            while (
                world.Session.CurrentNode.Equals(destination)
                && world.Timeline.Playing
                && _soakClock.Elapsed.TotalSeconds - start < 30
            )
            {
                yield return null;
                world.AdvanceTimeline(Time.deltaTime);
            }
            world.Timeline.Pause();
            var changed = world.Node(world.Session.CurrentNode);
            if (changed.Id.Place != place || changed.StageOrder != age + direction)
                Fail("timeline did not advance to the adjacent era: " + world.Feedback);
            if (direction > 0)
                _soak.playedTransitions++;
            else
                _soak.reversedTransitions++;

            _leg = "soak return from " + changed.Label;
            _route.Journey.Confirm();
            if (
                !world.Session.CurrentNode.Equals(before)
                || Vector3.Distance(origin, Position + layout.OriginOffset) > .12f
                || Quaternion.Angle(facing, world.Explorer.rotation) > .5f
                || Mathf.Abs(pitch - _route.Motor.Pitch) > .5f
            )
                Fail(
                    "ordinary confirmation did not restore the original crossing pose: "
                        + world.Feedback
                );
            if (!_soakItemIdentities.SequenceEqual(ControllableIdentities()))
                Fail("controllable object identity changed during traversal");
            _soak.tripsBySite[site]++;
            _soak.roundTrips++;
        }

        private IEnumerator SoakRoam(ReferenceFiberLayout layout, Vector3 focus, bool corridor)
        {
            Vector3 anchor = Position;
            Vector3 lateral = _route.View.transform.right;
            Vector3 forward = Vector3
                .ProjectOnPlane(_route.View.transform.forward, Vector3.up)
                .normalized;
            var directions = corridor
                ? new[] { lateral, -lateral, Vector3.up, forward, -forward }
                : new[] { Vector3.up, lateral, -lateral, -forward, forward };
            var distances = corridor ? new[] { 4f, 2f, 1f } : new[] { .8f, .5f, .35f };
            Vector3? target = null;
            foreach (float distance in distances)
            {
                foreach (Vector3 direction in directions)
                {
                    const float radius = .31f;
                    var above = Vector3.up * .59f;
                    if (
                        UnityEngine
                            .Physics.CapsuleCastAll(
                                anchor - above,
                                anchor + above,
                                radius,
                                direction,
                                distance + .18f,
                                ~0,
                                QueryTriggerInteraction.Ignore
                            )
                            .Any(hit => hit.rigidbody != _route.World.Explorer)
                    )
                        continue;
                    target = anchor + distance * direction;
                    break;
                }
                if (target.HasValue)
                    break;
            }
            if (!target.HasValue)
                Fail("no unobstructed motor route near the active player camera");

            Vector3 shift = corridor ? layout.OriginOffset : Vector3.zero;
            yield return Move(target.Value + shift);
            yield return Move(anchor + shift);

            IEnumerator Move(Vector3 absoluteGoal)
            {
                _leg = "soak physical roam at " + _route.World.Session.CurrentNode;
                Vector3 first = Position + (corridor ? layout.OriginOffset : Vector3.zero);
                double start = _soakClock.Elapsed.TotalSeconds;
                while (true)
                {
                    Vector3 deltaOrigin = corridor ? layout.OriginOffset : Vector3.zero;
                    Vector3 error = absoluteGoal - deltaOrigin - Position;
                    if (error.sqrMagnitude < .16f * .16f)
                    {
                        _soak.motorDisplacementMeters += Vector3.Distance(
                            first,
                            Position + deltaOrigin
                        );
                        break;
                    }
                    if (_soakClock.Elapsed.TotalSeconds - start > 16)
                        Fail("motor did not reach the unobstructed soak waypoint");
                    Drive(Vector3.ClampMagnitude(error * 1.9f, 2.5f), focus - deltaOrigin);
                    yield return null;
                }
                _route.Motor.ClearIntent();
                yield return new WaitForFixedUpdate();
            }
        }

        private void UpdateSoakSample() => SampleSoak(force: false);

        private void SampleSoak(bool force)
        {
            var samples = _soak.samples;
            double now = _soakClock.Elapsed.TotalSeconds;
            var previous = samples.Count == 0 ? null : samples[samples.Count - 1];
            double interval = now - (previous?.elapsedSeconds ?? 0);
            if (previous != null && (force ? interval < .02 : interval < 60))
                return;
            int total = Time.frameCount - _soakFirstFrame;
            int frames = total - (previous?.renderedFrames ?? 0);
            _soak.elapsedSeconds = now;
            _soak.renderedFrames = total;
            samples.Add(
                new SoakSample
                {
                    elapsedSeconds = now,
                    renderedFrames = total,
                    framesInInterval = frames,
                    intervalSeconds = interval,
                    framesPerSecond = interval > 0 ? frames / interval : 0,
                    node = _route.World.Session.CurrentNode.ToString(),
                    roundTrips = _soak.roundTrips,
                    timelineTransitions = _soak.playedTransitions + _soak.reversedTransitions,
                    workingSetBytes = WindowsMemory.WorkingSetBytes(),
                    managedBytes = GC.GetTotalMemory(false),
                    controllableObjects = _route.World.Objects.Count,
                    interactableHere = _route.World.Objects.Count(_route.World.CanPickUp),
                    gameObjects = Resource.FindObjectsOfType<GameObject>(true).Length,
                    cameras = Resource.FindObjectsOfType<Camera>(true).Length,
                    renderTextures = Resources.FindObjectsOfTypeAll<RenderTexture>().Length,
                    materials = Resources.FindObjectsOfTypeAll<Material>().Length,
                }
            );
            WriteSoak();
        }

        private void FinishSoak(string result)
        {
            _soak.status = result == "passed" ? "passed" : "failed";
            if (result != "passed")
                _soak.failure = result;
            SampleSoak(force: true);
            _soak.elapsedSeconds = _soakClock.Elapsed.TotalSeconds;
            _soak.renderedFrames = Time.frameCount - _soakFirstFrame;
            WriteSoak();
            Debug.Log($"Hyperway soak {_soak.status}, {_soak.roundTrips} completed round trips.");
        }

        private void WriteSoak()
        {
            string path = Path.Combine(_output, "soak.json");
            string staging = path + ".tmp";
            File.WriteAllText(staging, JsonUtility.ToJson(_soak, true));
            if (File.Exists(path))
                File.Replace(staging, path, null);
            else
                File.Move(staging, path);
        }
    }
}
