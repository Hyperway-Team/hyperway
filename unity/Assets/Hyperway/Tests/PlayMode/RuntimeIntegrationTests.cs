using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Hyperway.Geometry;
using Hyperway.Input;
using Hyperway.World;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using PhysicsApi = UnityEngine.Physics;

namespace Hyperway.Tests
{
    public class RuntimeIntegrationTests
    {
        private GameObject _root;
        private M0Fixture _fixture;
        private Material _surface;
        private RuntimeWorld World => _fixture.World;
        private Rigidbody Sample => World.Objects.First(item => item.Id == "fixture-sample-0").Body;

        private PortalEndpoint Entrance(string id) =>
            _fixture.Network.Endpoints.First(item => item.Id == id);

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            foreach (M0Sandbox scene in Object.FindObjectsOfType<M0Sandbox>())
                Object.Destroy(scene.gameObject);
            yield return null;
            _root = new GameObject("Runtime integration test");
            _surface = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            _fixture = _root.AddComponent<M0Fixture>();
            _fixture.Configure(_surface, _surface, false);
            _fixture.Motor.enabled = false;
            _fixture.Carry.enabled = false;
            _fixture.Network.enabled = false;
            PhysicsApi.SyncTransforms();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(_root);
            Object.Destroy(_surface);
            yield return null;
        }

        private void AtCrossing(PortalEndpoint entrance, bool carrying)
        {
            Vector3 position = entrance.Frame.TransformPoint(new Vector3(0, -0.75f, -0.06f));
            Quaternion rotation = Quaternion.LookRotation(
                -entrance.Frame.forward,
                entrance.Frame.up
            );
            new BodyState(position, rotation, -entrance.Frame.forward * 3, Vector3.zero).Apply(
                World.Explorer,
                true
            );
            if (carrying)
                new BodyState(
                    position - entrance.Frame.forward * 0.7f + entrance.Frame.up * 0.45f,
                    rotation,
                    -entrance.Frame.forward * 4,
                    new Vector3(0.1f, 0.2f, 0.3f)
                ).Apply(Sample, true);
            PhysicsApi.SyncTransforms();
        }

        [UnityTest]
        public IEnumerator PhysicalPlaneCrossingEntersTargetWithoutMenuOrDirectTravelCall()
        {
            PortalEndpoint entrance = Entrance("future-0");
            new BodyState(
                entrance.Frame.TransformPoint(new Vector3(0, -0.75f, 1.2f)),
                Quaternion.identity,
                -entrance.Frame.forward * 3,
                Vector3.zero
            ).Apply(World.Explorer, true);
            _fixture.Network.enabled = true;
            _fixture.Motor.enabled = true;
            _fixture.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), 0);
            PhysicsApi.SyncTransforms();
            float deadline = Time.realtimeSinceStartup + 2;
            while (
                World.Session.CurrentNode.Equals(entrance.Node)
                && Time.realtimeSinceStartup < deadline
            )
                yield return new WaitForFixedUpdate();
            Assert.That(
                World.Session.CurrentNode,
                Is.EqualTo(entrance.Target.Node),
                World.Feedback + " at " + World.Explorer.position
            );
            Assert.That(World.Traversals, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator CarryRoundTripMapsVelocityAndAngularVelocityWithoutCloningOrScaling()
        {
            Assert.That(World.Grab("fixture-sample-0"), Is.True);
            Assert.That(World.ShiftStage(1), Is.True);
            Assert.That(World.ShiftStage(1), Is.True);
            PortalEndpoint entrance = Entrance("side-2");
            AtCrossing(entrance, true);
            BodyState before = BodyState.Read(Sample);
            int identity = Sample.GetInstanceID();
            Vector3 scale = Sample.transform.lossyScale;
            var mapping = new PortalMapping(
                entrance.Frame.position,
                entrance.Frame.rotation,
                entrance.Target.Frame.position,
                entrance.Target.Frame.rotation
            );
            Assert.That(
                World.Traverse(entrance.Target.Node, entrance.Frame, entrance.Target.Frame),
                Is.True,
                World.Feedback
            );
            Assert.That(Sample.GetInstanceID(), Is.EqualTo(identity));
            Assert.That(
                Vector3.Distance(Sample.transform.lossyScale, scale),
                Is.LessThan(0.000001f)
            );
            Assert.That(
                Vector3.Distance(Sample.position, mapping.Position(before.Position)),
                Is.LessThan(0.0001f)
            );
            Assert.That(
                Vector3.Distance(Sample.velocity, mapping.Direction(before.Velocity)),
                Is.LessThan(0.0001f)
            );
            Assert.That(
                Vector3.Distance(Sample.angularVelocity, mapping.Direction(before.AngularVelocity)),
                Is.LessThan(0.0001f)
            );
            Assert.That(
                World.Session.Object("fixture-sample-0").Node,
                Is.EqualTo(entrance.Target.Node)
            );
            Assert.That(
                World.Traverse(entrance.Node, entrance.Target.Frame, entrance.Frame),
                Is.True,
                World.Feedback
            );
            Assert.That(Vector3.Distance(Sample.position, before.Position), Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(Sample.velocity, before.Velocity), Is.LessThan(0.0001f));
            Assert.That(World.Objects.Count, Is.EqualTo(4));
            yield return null;
        }

        [UnityTest]
        public IEnumerator RotatedDoorwayFloorContactAllowsThePhysicalReturnTrip()
        {
            World.ShiftStage(1);
            World.ShiftStage(1);
            PortalEndpoint outward = Entrance("side-2");
            AtCrossing(outward, false);
            Assert.That(
                World.Traverse(outward.Target.Node, outward.Frame, outward.Target.Frame),
                Is.True,
                World.Feedback
            );
            PortalEndpoint back = outward.Target;
            new BodyState(
                back.Frame.TransformPoint(new Vector3(0, -0.8001f, 1.2f)),
                Quaternion.LookRotation(-back.Frame.forward, back.Frame.up),
                Vector3.zero,
                Vector3.zero
            ).Apply(World.Explorer, true);
            _fixture.Motor.enabled = true;
            _fixture.Network.enabled = true;
            _fixture.Network.ResetTracking();
            _fixture.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), 0);
            PhysicsApi.SyncTransforms();
            float deadline = Time.realtimeSinceStartup + 2;
            while (
                World.Session.CurrentNode.Equals(back.Node) && Time.realtimeSinceStartup < deadline
            )
                yield return new WaitForFixedUpdate();
            Assert.That(
                World.Session.CurrentNode,
                Is.EqualTo(back.Target.Node),
                World.Feedback + " at " + World.Explorer.position
            );
        }

        [UnityTest]
        public IEnumerator BlockedExitLeavesExplorerAndCarryOwnershipUnchanged()
        {
            PortalEndpoint entrance = Entrance("future-0");
            World.Grab("fixture-sample-0");
            AtCrossing(entrance, true);
            BodyState actor = BodyState.Read(World.Explorer),
                carried = BodyState.Read(Sample);
            _fixture.Box(
                entrance.Target.Frame,
                "Blocked destination",
                new Vector3(0, 0, 0.45f),
                new Vector3(2.6f, 3.2f, 0.8f),
                Color.red
            );
            PhysicsApi.SyncTransforms();
            Assert.That(
                World.Traverse(entrance.Target.Node, entrance.Frame, entrance.Target.Frame),
                Is.False
            );
            Assert.That(World.Explorer.position, Is.EqualTo(actor.Position));
            Assert.That(Sample.position, Is.EqualTo(carried.Position));
            Assert.That(World.Session.CurrentNode, Is.EqualTo(entrance.Node));
            Assert.That(World.Session.Object("fixture-sample-0").Node, Is.EqualTo(entrance.Node));
            Assert.That(World.Session.HeldId, Is.EqualTo("fixture-sample-0"));
            yield return null;
        }

        [UnityTest]
        public IEnumerator FastFreeBodyCannotSkipAnObstacleJustBeyondTheExit()
        {
            PortalEndpoint entrance = Entrance("future-0");
            _fixture.Box(
                entrance.Target.Frame,
                "Thin blocked exit",
                new Vector3(0, 0, 0.45f),
                new Vector3(2.6f, 3.2f, 0.15f),
                Color.red
            );
            Vector3 position = entrance.Frame.TransformPoint(new Vector3(0, -0.6f, -1.2f));
            new BodyState(
                position,
                Quaternion.identity,
                -entrance.Frame.forward * 100,
                Vector3.zero
            ).Apply(Sample, true);
            PhysicsApi.SyncTransforms();
            Assert.That(
                World.TransferFree(
                    "fixture-sample-0",
                    entrance.Target.Node,
                    entrance.Frame,
                    entrance.Target.Frame
                ),
                Is.False
            );
            Assert.That(World.Session.Object("fixture-sample-0").Node, Is.EqualTo(entrance.Node));
            Assert.That(Sample.position, Is.EqualTo(position));
            yield return null;
        }

        [UnityTest]
        public IEnumerator MillimetreInitialOverlapWithAThinExitBlockerIsStillRejected()
        {
            PortalEndpoint entrance = Entrance("future-0");
            _fixture.Box(
                entrance.Target.Frame,
                "Thin initial overlap",
                new Vector3(0, 0, 0.225f),
                new Vector3(2.6f, 3.2f, 0.003f),
                Color.red
            );
            new BodyState(
                entrance.Frame.TransformPoint(new Vector3(0, -0.6f, -1.2f)),
                Quaternion.identity,
                -entrance.Frame.forward * 100,
                Vector3.zero
            ).Apply(Sample, true);
            PhysicsApi.SyncTransforms();
            Assert.That(
                World.TransferFree(
                    "fixture-sample-0",
                    entrance.Target.Node,
                    entrance.Frame,
                    entrance.Target.Frame
                ),
                Is.False
            );
            Assert.That(World.Session.Object("fixture-sample-0").Node, Is.EqualTo(entrance.Node));
            yield return null;
        }

        [UnityTest]
        public IEnumerator EnteringASidewaysGravityStageAlignsAndFindsANondegenerateLanding()
        {
            Assert.That(World.ShiftStage(1), Is.True);
            World.SetGravity(Vector3.right * 9.81f);
            Assert.That(World.ShiftStage(-1), Is.True);
            new BodyState(
                new Vector3(0, 0.95f, -3.7f),
                Quaternion.identity,
                Vector3.zero,
                Vector3.zero
            ).Apply(World.Explorer, true);
            PhysicsApi.SyncTransforms();
            Assert.That(World.ShiftStage(1), Is.True, World.Feedback);
            Assert.That(
                Vector3.Dot(World.Explorer.rotation * Vector3.up, Vector3.left),
                Is.GreaterThan(0.999f)
            );
            Assert.That(
                WorldPlacement.Clear(
                    World.Explorer,
                    BodyState.Read(World.Explorer),
                    new HashSet<Rigidbody> { World.Explorer }
                ),
                Is.True
            );
            yield return new WaitForFixedUpdate();
            Assert.That(
                WorldPlacement.Clear(
                    World.Explorer,
                    BodyState.Read(World.Explorer),
                    new HashSet<Rigidbody> { World.Explorer }
                ),
                Is.True
            );
        }

        [UnityTest]
        public IEnumerator StageConstructionRelocatesToSafeGroundOrRejectsWithoutPartialMutation()
        {
            Vector3 mapped = World.Explorer.position + Vector3.right * 20;
            Assert.That(World.ShiftStage(1), Is.True, World.Feedback);
            Assert.That(Vector3.Distance(World.Explorer.position, mapped), Is.GreaterThan(0.2f));
            Assert.That(
                WorldPlacement.Clear(
                    World.Explorer,
                    BodyState.Read(World.Explorer),
                    new HashSet<Rigidbody> { World.Explorer }
                ),
                Is.True
            );
            World.ResetExperiments();
            _fixture.Box(
                _fixture.Nodes[1].Frame,
                "No valid landing",
                new Vector3(0, 2.5f, 0),
                new Vector3(14, 8, 14),
                Color.red
            );
            PhysicsApi.SyncTransforms();
            Vector3 before = World.Explorer.position;
            Assert.That(World.ShiftStage(1), Is.False);
            Assert.That(World.Session.CurrentNode, Is.EqualTo(_fixture.Nodes[0].Id));
            Assert.That(World.Explorer.position, Is.EqualTo(before));
            yield return null;
        }

        [UnityTest]
        public IEnumerator RevisitRestoresFrozenExperimentAndPausedTimelineDoesNotFreezePhysics()
        {
            World.SetGravity(Vector3.zero);
            new BodyState(
                new Vector3(2, 2, 0),
                Quaternion.identity,
                Vector3.right,
                Vector3.zero
            ).Apply(Sample, true);
            Vector3 before = Sample.position;
            yield return new WaitForSeconds(0.3f);
            Assert.That(Sample.position.x - before.x, Is.GreaterThan(0.15f));
            Assert.That(World.Timeline.Playing, Is.False);
            Assert.That(World.Session.CurrentNode, Is.EqualTo(_fixture.Nodes[0].Id));
            Assert.That(World.ShiftStage(1), Is.True, World.Feedback);
            Vector3 stored = World.Session.Object("fixture-sample-0").State.Position;
            Assert.That(Sample.isKinematic, Is.True);
            yield return new WaitForSeconds(0.2f);
            Assert.That(Sample.position, Is.EqualTo(stored));
            Assert.That(
                World.Session.Gravity(_fixture.Nodes[1].Id),
                Is.EqualTo(Vector3.down * 9.81f)
            );
            Assert.That(World.ShiftStage(-1), Is.True);
            Assert.That(World.Session.Gravity(_fixture.Nodes[0].Id), Is.EqualTo(Vector3.zero));
            Assert.That(Vector3.Distance(Sample.position, stored), Is.LessThan(0.001f));
            Assert.That(Sample.velocity.x, Is.EqualTo(1).Within(0.01f));
        }

        [UnityTest]
        public IEnumerator ResetKeepsExactlyTheSameBodiesAndRestoresTheirHomeNodes()
        {
            int[] identities = World
                .Objects.Select(item => item.Body.GetInstanceID())
                .OrderBy(id => id)
                .ToArray();
            World.Grab("fixture-sample-0");
            World.ShiftStage(1);
            World.SetGravity(Vector3.zero);
            for (int i = 0; i < 4; i++)
                World.ResetExperiments();
            Assert.That(World.Session.HeldId, Is.Null);
            Assert.That(
                World.Objects.Select(item => item.Body.GetInstanceID()).OrderBy(id => id).ToArray(),
                Is.EqualTo(identities)
            );
            Assert.That(World.Session.Objects.All(item => item.Node.Equals(item.Home)), Is.True);
            Assert.That(World.Session.CurrentNode, Is.EqualTo(_fixture.Nodes[0].Id));
            foreach (NodeSpace node in World.Nodes)
                Assert.That(World.Session.Gravity(node.Id), Is.EqualTo(node.InitialGravity));
            yield return null;
        }

        [UnityTest]
        public IEnumerator ReleasingALeadingCarryBeforeTheExplorerCrossesResolvesItsEntrance()
        {
            PortalEndpoint entrance = Entrance("future-0");
            _fixture.Network.enabled = true;
            foreach (bool blocked in new[] { false, true })
            {
                World.ResetExperiments();
                new BodyState(
                    entrance.Frame.TransformPoint(new Vector3(0, -0.75f, 1.2f)),
                    Quaternion.identity,
                    Vector3.zero,
                    Vector3.zero
                ).Apply(World.Explorer, true);
                new BodyState(
                    entrance.Frame.TransformPoint(new Vector3(0, -0.3f, 0.4f)),
                    Quaternion.identity,
                    -entrance.Frame.forward * 3,
                    Vector3.zero
                ).Apply(Sample, true);
                Assert.That(World.Grab("fixture-sample-0"), Is.True);
                GameObject obstacle = blocked
                    ? _fixture.Box(
                        entrance.Target.Frame,
                        "Release blocked exit",
                        new Vector3(0, 0, 0.5f),
                        new Vector3(2.6f, 3.2f, 1),
                        Color.red
                    )
                    : null;
                PhysicsApi.SyncTransforms();
                float deadline = Time.realtimeSinceStartup + 1;
                while (
                    entrance.Frame.InverseTransformPoint(Sample.position).z > -0.1f
                    && Time.realtimeSinceStartup < deadline
                )
                    yield return new WaitForFixedUpdate();
                Sample.velocity = Vector3.zero;
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Assert.That(
                    entrance.Frame.InverseTransformPoint(Sample.position).z,
                    Is.LessThan(0)
                );
                World.Release();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Assert.That(World.Session.CurrentNode, Is.EqualTo(entrance.Node));
                Assert.That(
                    World.Session.Object("fixture-sample-0").Node,
                    Is.EqualTo(blocked ? entrance.Node : entrance.Target.Node)
                );
                if (blocked)
                    Assert.That(
                        entrance.Frame.InverseTransformPoint(Sample.position).z,
                        Is.GreaterThan(0)
                    );
                if (obstacle != null)
                    Object.Destroy(obstacle);
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator OffsetColliderCarryCanBeReleasedAfterItsCenterCrossesBeforeItsRoot()
        {
            PortalEndpoint entrance = Entrance("future-0");
            World.SetGravity(Vector3.zero);
            BoxCollider shape = Sample.GetComponent<BoxCollider>();
            shape.center = Sample.transform.InverseTransformVector(-entrance.Frame.forward * 0.65f);
            new BodyState(
                entrance.Frame.TransformPoint(new Vector3(0, -0.75f, 1.8f)),
                Quaternion.identity,
                Vector3.zero,
                Vector3.zero
            ).Apply(World.Explorer, true);
            new BodyState(
                entrance.Frame.TransformPoint(new Vector3(0, -0.3f, 1)),
                Quaternion.identity,
                -entrance.Frame.forward * 3,
                Vector3.zero
            ).Apply(Sample, true);
            Assert.That(World.Grab("fixture-sample-0"), Is.True);
            _fixture.Network.enabled = true;
            PhysicsApi.SyncTransforms();
            float deadline = Time.realtimeSinceStartup + 1;
            while (
                entrance.Frame.InverseTransformPoint(shape.bounds.center).z > -0.1f
                && Time.realtimeSinceStartup < deadline
            )
                yield return new WaitForFixedUpdate();
            Sample.velocity = Vector3.zero;
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(entrance.Frame.InverseTransformPoint(Sample.position).z, Is.GreaterThan(0));
            Assert.That(
                entrance.Frame.InverseTransformPoint(shape.bounds.center).z,
                Is.LessThan(0)
            );
            int identity = Sample.GetInstanceID();
            World.Release();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(
                World.Session.Object("fixture-sample-0").Node,
                Is.EqualTo(entrance.Target.Node)
            );
            Assert.That(Sample.GetInstanceID(), Is.EqualTo(identity));
            Assert.That(World.Session.CurrentNode, Is.EqualTo(entrance.Node));
        }

        [UnityTest]
        public IEnumerator ActiveTimelineStepsDefinedStagesAndStopsAtTheBoundary()
        {
            World.Timeline.Play(1);
            World.AdvanceTimeline(5);
            Assert.That(World.Session.CurrentNode, Is.EqualTo(_fixture.Nodes[1].Id));
            Assert.That(World.Timeline.Playing, Is.True);
            World.AdvanceTimeline(5);
            Assert.That(World.Session.CurrentNode, Is.EqualTo(_fixture.Nodes[2].Id));
            World.AdvanceTimeline(5);
            Assert.That(World.Timeline.Playing, Is.False);
            Assert.That(Time.timeScale, Is.EqualTo(1));
            yield return null;
        }

        [UnityTest]
        public IEnumerator NoReleaseParkingPointFreezesExplicitlyAndResetRecoversTheSameObject()
        {
            PortalEndpoint entrance = Entrance("future-0");
            BodyState safe = BodyState.Read(Sample);
            int identity = Sample.GetInstanceID();
            GameObject obstacle = _fixture.Box(
                _fixture.Nodes[0].Frame,
                "No source parking",
                new Vector3(0, 2, 0),
                new Vector3(14, 10, 14),
                Color.red
            );
            PhysicsApi.SyncTransforms();
            Assert.That(
                World.ReturnBlockedRelease("fixture-sample-0", safe, entrance.Frame),
                Is.False
            );
            Assert.That(World.ParkedObjects, Is.EqualTo(1));
            Assert.That(Sample.isKinematic, Is.True);
            Assert.That(World.Grab("fixture-sample-0"), Is.False);
            Object.Destroy(obstacle);
            yield return null;
            World.ResetExperiments();
            Assert.That(World.ParkedObjects, Is.Zero);
            Assert.That(Sample.isKinematic, Is.False);
            Assert.That(Sample.GetInstanceID(), Is.EqualTo(identity));
            Assert.That(World.Objects.Count, Is.EqualTo(4));
        }

        [UnityTest]
        public IEnumerator SourceParkingRejectsFrontRootsWhoseOffsetCollidersRemainBehindTheDoor()
        {
            PortalEndpoint entrance = Entrance("future-0");
            BodyState front = BodyState.Read(Sample);
            BoxCollider shape = Sample.GetComponent<BoxCollider>();
            // An extreme pivot puts every bounded search candidate's actual shape behind the door.
            shape.center = Sample.transform.InverseTransformVector(-entrance.Frame.forward * 20);
            PhysicsApi.SyncTransforms();
            Assert.That(
                World.ReturnBlockedRelease("fixture-sample-0", front, entrance.Frame),
                Is.False
            );
            Assert.That(World.ParkedObjects, Is.EqualTo(1));
            Assert.That(Sample.isKinematic, Is.True);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SimultaneousRegionsAccelerateTheExplorerAndObjectAndRestoreFallbackOutside()
        {
            _fixture.SetRegionDemo(true);
            new BodyState(
                new Vector3(-2, 2, -1),
                Quaternion.identity,
                Vector3.zero,
                Vector3.zero
            ).Apply(World.Explorer, true);
            new BodyState(
                new Vector3(2, 2, 1),
                Quaternion.identity,
                Vector3.zero,
                Vector3.zero
            ).Apply(Sample, true);
            PhysicsApi.SyncTransforms();
            yield return new WaitForSeconds(0.18f);
            Assert.That(World.Explorer.velocity.y, Is.GreaterThan(1));
            Assert.That(Sample.velocity.x, Is.GreaterThan(1));
            Assert.That(Mathf.Abs(Sample.velocity.y), Is.LessThan(0.01f));
            World.SetGravity(Vector3.zero);
            new BodyState(
                new Vector3(0, 2.5f, 0),
                Quaternion.identity,
                Vector3.zero,
                Vector3.zero
            ).Apply(Sample, true);
            PhysicsApi.SyncTransforms();
            yield return new WaitForSeconds(0.18f);
            Assert.That(Sample.velocity.magnitude, Is.LessThan(0.01f));
            Assert.That(
                World.Explorer.GetComponent<Hyperway.Physics.GravityBody>().CurrentAcceleration,
                Is.EqualTo(Vector3.up * 9.81f)
            );
        }

        [UnityTest]
        public IEnumerator RegionQueryTracksNewOwnershipAndGlobalResetRemovesTheDemo()
        {
            World.SetRegions(
                _fixture.Nodes[0].Id,
                new[]
                {
                    new Hyperway.Physics.GravityZone(
                        "source-up",
                        new Bounds(Vector3.zero, Vector3.one * 18),
                        1,
                        Vector3.up * 9.81f
                    ),
                }
            );
            Assert.That(
                Sample.GetComponent<Hyperway.Physics.GravityBody>().CurrentAcceleration,
                Is.EqualTo(Vector3.up * 9.81f)
            );
            Assert.That(World.Grab("fixture-sample-0"), Is.True);
            Assert.That(World.ShiftStage(1), Is.True);
            Assert.That(
                Sample.GetComponent<Hyperway.Physics.GravityBody>().CurrentAcceleration,
                Is.EqualTo(Vector3.down * 9.81f)
            );
            World.ResetExperiments();
            Assert.That(
                Sample.GetComponent<Hyperway.Physics.GravityBody>().CurrentAcceleration,
                Is.EqualTo(Vector3.down * 9.81f)
            );
            Assert.That(_fixture.RegionsEnabled, Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator LoopbackObservationsDrivePhysicsAndTimeoutOrDisconnectStopsMovement()
        {
            using var receiver = new ObservationReceiver();
            using var client = new TcpClient();
            client.Connect(IPAddress.Loopback, receiver.Port);
            var points = new JArray();
            for (int i = 0; i < 21; i++)
                points.Add(
                    new JObject
                    {
                        ["x"] = 0.15,
                        ["y"] = 0.5,
                        ["z"] = 0,
                    }
                );
            var document = new JObject
            {
                ["schemaVersion"] = 1,
                ["sessionId"] = receiver.SessionId,
                ["sequence"] = 1,
                ["capturedAtUnixMs"] = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                ["source"] = "camera",
                ["status"] = "tracking",
                ["errorCode"] = "",
                ["hands"] = new JArray(
                    new JObject
                    {
                        ["handedness"] = "Right",
                        ["handednessScore"] = 0.95,
                        ["gesture"] = "Victory",
                        ["gestureScore"] = 0.95,
                        ["landmarks"] = points,
                    }
                ),
            };
            void Send()
            {
                byte[] bytes = Encoding.UTF8.GetBytes(document.ToString(Formatting.None) + "\n");
                client.GetStream().Write(bytes, 0, bytes.Length);
            }
            Send();
            float deadline = Time.realtimeSinceStartup + 1;
            while (receiver.AcceptedFrames < 1 && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(receiver.AcceptedFrames, Is.EqualTo(1));
            var intents = new GestureIntents();
            intents.Read(receiver.Current(out _), 0);
            _fixture.Motor.enabled = true;
            _fixture.Motor.Read(intents.Read(receiver.Current(out _), 200), 0);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(World.Explorer.velocity.x, Is.GreaterThan(2));
            yield return new WaitForSeconds(0.3f);
            Assert.That(receiver.Current(out string status), Is.Null);
            Assert.That(status, Is.EqualTo("input_timeout"));
            _fixture.Motor.Read(intents.Read(null, 501), 0);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(Mathf.Abs(World.Explorer.velocity.x), Is.LessThan(0.01f));
            document["sequence"] = 2;
            document["capturedAtUnixMs"] = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Send();
            deadline = Time.realtimeSinceStartup + 1;
            while (receiver.AcceptedFrames < 2 && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(receiver.AcceptedFrames, Is.EqualTo(2));
            intents.Read(receiver.Current(out _), 502);
            _fixture.Motor.Read(intents.Read(receiver.Current(out _), 702), 0);
            client.Close();
            deadline = Time.realtimeSinceStartup + 1;
            while (receiver.Current(out _) != null && Time.realtimeSinceStartup < deadline)
                yield return null;
            _fixture.Motor.Read(intents.Read(receiver.Current(out _), 703), 0);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(Mathf.Abs(World.Explorer.velocity.x), Is.LessThan(0.01f));
        }

        [UnityTest]
        public IEnumerator RegionGravityAlignsWalkingUpWithTheSameFieldAsObjects()
        {
            _fixture.SetRegionDemo(true);
            new BodyState(
                new Vector3(2, 2, 0),
                Quaternion.identity,
                Vector3.zero,
                Vector3.zero
            ).Apply(World.Explorer, true);
            _fixture.Motor.enabled = true;
            PhysicsApi.SyncTransforms();
            yield return new WaitForSeconds(0.16f);
            Assert.That(
                Vector3.Dot(World.Explorer.rotation * Vector3.up, Vector3.left),
                Is.GreaterThan(0.99f)
            );
            Assert.That(World.Explorer.velocity.x, Is.GreaterThan(1));
        }

        [UnityTest]
        public IEnumerator ResetClearsCarryUntilTheHeldInputIsReleasedAndPressedAgain()
        {
            _fixture.Carry.enabled = true;
            _fixture.Carry.RequestHold(true);
            Assert.That(World.Session.HeldId, Is.EqualTo("fixture-sample-0"));
            World.ResetExperiments();
            _fixture.Carry.RequestHold(true);
            Assert.That(World.Session.HeldId, Is.Null);
            _fixture.Carry.RequestHold(false);
            _fixture.Carry.RequestHold(true);
            Assert.That(World.Session.HeldId, Is.EqualTo("fixture-sample-0"));
            _fixture.Carry.RequestHold(false);
            yield return null;
        }
    }
}
