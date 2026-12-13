using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hyperway.Input;
using UnityEngine;
using PhysicsApi = UnityEngine.Physics;

namespace Hyperway.World
{
    /// <summary>Explicit synthetic diagnostic route in the real Player; never claims camera gesture proof.</summary>
    public sealed class M0RuntimeProbe : MonoBehaviour
    {
        [Serializable]
        public sealed class Report
        {
            public string source = "synthetic";
            public bool completed;
            public bool passed;
            public string failure = "";
            public string[] steps = Array.Empty<string>();
            public int traversals;
            public int blockedTransfers;
            public int objectCount;
            public int portalRenderFrames;
            public int cyclesRequested;
            public int cyclesCompleted;
            public string finalNode;
            public Vector3 explorerPosition;
            public Vector3 explorerVelocity;
            public string worldFeedback;
        }

        private sealed class ProbeFailure : Exception
        {
            public ProbeFailure(string code)
                : base(code) { }
        }

        private M0Sandbox _host;
        private readonly List<string> _steps = new List<string>();
        public Report Result { get; } = new Report();
        public bool Completed => Result.completed;
        private M0Fixture Fixture => _host.Fixture;
        private RuntimeWorld World => Fixture.World;

        public void Configure(M0Sandbox host, int cycles = 1)
        {
            _host = host;
            Result.cyclesRequested = Mathf.Clamp(cycles, 1, 200);
            StartCoroutine(Drive());
        }

        private IEnumerator Drive()
        {
            var routes = new Stack<IEnumerator>();
            routes.Push(RunCycles());
            while (routes.Count > 0)
            {
                bool more = false;
                object waiting = null;
                try
                {
                    more = routes.Peek().MoveNext();
                    if (more)
                        waiting = routes.Peek().Current;
                }
                catch (Exception error)
                {
                    Result.failure = error is ProbeFailure ? error.Message : error.GetType().Name;
                    Debug.LogException(error);
                }
                if (Result.failure != "")
                    break;
                if (!more)
                {
                    routes.Pop();
                    continue;
                }
                if (waiting is IEnumerator nested)
                {
                    routes.Push(nested);
                    continue;
                }
                yield return waiting;
            }
            Fixture.Motor.ClearIntent();
            Fixture.Carry.RequestHold(false);
            Result.traversals = World.Traversals;
            Result.blockedTransfers = World.BlockedTransfers;
            Result.objectCount = World.Objects.Count;
            Result.finalNode = World.Session.CurrentNode.ToString();
            Result.explorerPosition = World.Explorer.position;
            Result.explorerVelocity = World.Explorer.velocity;
            Result.worldFeedback = World.Feedback;
            Result.portalRenderFrames = Fixture
                .GetComponentsInChildren<PortalView>()
                .Sum(view => view.RenderedFrames);
            if (Result.failure == "" && Result.portalRenderFrames == 0)
                Result.failure = "entrance-cameras-never-rendered";
            Result.passed = Result.failure == "";
            Result.completed = true;
        }

        private void Check(string step, bool result)
        {
            if (!result)
                throw new ProbeFailure(step);
            if (!_steps.Contains(step))
                _steps.Add(step);
            Result.steps = _steps.ToArray();
        }

        private IEnumerator RunCycles()
        {
            for (int i = 0; i < Result.cyclesRequested; i++)
            {
                Fixture.Carry.RequestHold(false);
                yield return Run();
                Result.cyclesCompleted++;
                if (_host.ProbeCameraEnabled && (i + 1) % 15 == 0 && i + 1 < Result.cyclesRequested)
                    _host.RestartCameraForProbe();
            }
        }

        private PortalEndpoint Entrance(string id) =>
            Fixture.Network.Endpoints.First(endpoint => endpoint.Id == id);

        private void PositionAt(PortalEndpoint endpoint, float distance = 1.2f)
        {
            Vector3 position = endpoint.Frame.TransformPoint(new Vector3(0, -0.75f, distance));
            Quaternion rotation = Quaternion.LookRotation(
                -endpoint.Frame.forward,
                endpoint.Frame.up
            );
            new BodyState(position, rotation, Vector3.zero, Vector3.zero).Apply(
                World.Explorer,
                true
            );
            Fixture.Motor.ResetLook();
            if (World.HeldBody != null)
                new BodyState(
                    position + rotation * new Vector3(0, 0.45f, 0.8f),
                    rotation,
                    Vector3.zero,
                    Vector3.zero
                ).Apply(World.HeldBody, true);
            Fixture.Network.ResetTracking();
            PhysicsApi.SyncTransforms();
        }

        private IEnumerator Walk(PortalEndpoint entrance)
        {
            PositionAt(entrance);
            yield return new WaitForFixedUpdate();
            Fixture.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), 0);
            float deadline = Time.realtimeSinceStartup + 4;
            while (
                World.Session.CurrentNode.Equals(entrance.Node)
                && Time.realtimeSinceStartup < deadline
            )
                yield return new WaitForFixedUpdate();
            Fixture.Motor.ClearIntent();
            Check(
                "physical-crossing-" + entrance.Id,
                World.Session.CurrentNode.Equals(entrance.Target.Node)
            );
            yield return new WaitForFixedUpdate();
        }

        private void Screen(string suffix)
        {
            if (string.IsNullOrWhiteSpace(_host.ScreenshotPath))
                return;
            string path = Path.Combine(
                Path.GetDirectoryName(_host.ScreenshotPath),
                Path.GetFileNameWithoutExtension(_host.ScreenshotPath) + "-" + suffix + ".png"
            );
            ScreenCapture.CaptureScreenshot(path);
        }

        private IEnumerator Run()
        {
            yield return new WaitForSeconds(0.6f);
            NodeId early = Fixture.Nodes[0].Id,
                middle = Fixture.Nodes[1].Id;
            string sample = "fixture-sample-0";
            Rigidbody body = World.Objects.First(item => item.Id == sample).Body;
            int identity = body.GetInstanceID();
            Vector3 scale = body.transform.lossyScale;
            int objectCount = World.Objects.Count;
            Check("initial-paused-unique-registry", !World.Timeline.Playing && objectCount == 4);
            PositionAt(Entrance("future-0"), 3.2f);
            yield return new WaitForSeconds(0.2f);
            Screen("clear-time-entrance");
            yield return new WaitForEndOfFrame();
            PositionAt(Entrance("future-0"));
            new BodyState(
                World.Explorer.position + World.Explorer.rotation * new Vector3(0, 0.5f, 0.8f),
                Quaternion.identity,
                Vector3.zero,
                Vector3.zero
            ).Apply(body, true);
            PhysicsApi.SyncTransforms();
            Fixture.Carry.RequestHold(true);
            Check("ray-grab-sample", World.Session.HeldId == sample);
            yield return new WaitForSeconds(0.3f);
            Screen("time-entrance");
            yield return Walk(Entrance("future-0"));
            Check(
                "carried-identity-scale-node",
                World.HeldBody == body
                    && body.GetInstanceID() == identity
                    && (body.transform.lossyScale - scale).sqrMagnitude < 0.000001f
                    && World.Session.Object(sample).Node.Equals(middle)
            );
            Fixture.Carry.RequestHold(false);
            World.SetGravity(Vector3.zero);
            new BodyState(
                Fixture.Nodes[1].Frame.TransformPoint(new Vector3(2, 1, 0)),
                Quaternion.identity,
                Vector3.right,
                Vector3.zero
            ).Apply(body, true);
            Vector3 before = body.position;
            yield return new WaitForSeconds(0.3f);
            Check(
                "paused-timeline-keeps-physics",
                !World.Timeline.Playing
                    && World.Session.CurrentNode.Equals(middle)
                    && Vector3.Distance(before, body.position) > 0.15f
            );
            body.velocity = Vector3.zero;
            yield return Walk(Entrance("past-1"));
            Vector3 saved = World.Session.Object(sample).State.Position;
            Check(
                "released-object-stays-away",
                body.isKinematic
                    && World.Session.Object(sample).Node.Equals(middle)
                    && World.Session.Gravity(early) == Vector3.down * 9.81f
                    && World.Objects.Count == objectCount
            );
            yield return Walk(Entrance("future-0"));
            Check(
                "revisit-restores-experiment",
                !body.isKinematic
                    && (body.position - saved).sqrMagnitude < 0.01f
                    && World.Session.Gravity(middle) == Vector3.zero
                    && body.GetInstanceID() == identity
            );

            // Reposition only the diagnostic grab setup; crossing itself still uses physical movement.
            PositionAt(Entrance("future-1"));
            new BodyState(
                World.Explorer.position + World.Explorer.rotation * new Vector3(0, 0.5f, 0.8f),
                Quaternion.identity,
                Vector3.zero,
                Vector3.zero
            ).Apply(body, true);
            PhysicsApi.SyncTransforms();
            Fixture.Carry.RequestHold(true);
            Check("regrab-same-instance", World.HeldBody == body);
            Check(
                "defined-stage-transfer",
                World.ShiftStage(1)
                    && World.Session.HeldId == sample
                    && World.Session.Object(sample).Node.Equals(Fixture.Nodes[2].Id)
            );
            PortalEndpoint side = Entrance("side-2");
            PositionAt(side, 3.2f);
            yield return new WaitForSeconds(0.2f);
            Screen("turning-entrance");
            yield return new WaitForEndOfFrame();
            int blocked = World.BlockedTransfers;
            GameObject obstacle = Fixture.Box(
                side.Target.Frame,
                "Diagnostic blocked exit",
                new Vector3(0, 0, 0.45f),
                new Vector3(2.6f, 3.2f, 0.8f),
                Color.red
            );
            PhysicsApi.SyncTransforms();
            yield return new WaitForFixedUpdate();
            Fixture.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), 0);
            float deadline = Time.realtimeSinceStartup + 3;
            while (World.BlockedTransfers == blocked && Time.realtimeSinceStartup < deadline)
                yield return new WaitForFixedUpdate();
            Fixture.Motor.ClearIntent();
            Check(
                "blocked-exit-is-atomic",
                World.BlockedTransfers > blocked
                    && World.Session.CurrentNode.Equals(side.Node)
                    && World.Session.Object(sample).Node.Equals(side.Node)
                    && World.HeldBody == body
            );
            Fixture.RemoveBox(obstacle);
            yield return null;
            yield return Walk(side);
            Check(
                "turning-entrance-carry",
                World.HeldBody == body
                    && body.GetInstanceID() == identity
                    && World.Session.Object(sample).Node.Equals(Fixture.Nodes[3].Id)
            );
            yield return Walk(Entrance("side-3"));
            Check(
                "space-return-keeps-scale",
                World.HeldBody == body
                    && (body.transform.lossyScale - scale).sqrMagnitude < 0.000001f
            );
            Fixture.Carry.RequestHold(false);
            World.ResetExperiments();
            Fixture.Motor.ResetLook();
            Check(
                "reset-is-unique-and-complete",
                World.Session.CurrentNode.Equals(early)
                    && World.Session.HeldId == null
                    && World.Objects.Count == objectCount
                    && body.GetInstanceID() == identity
                    && World.Session.Objects.All(item => item.Node.Equals(item.Home))
                    && World.Session.Gravity(middle) == Vector3.down * 9.81f
            );
            yield return new WaitForSeconds(0.3f);
        }
    }
}
