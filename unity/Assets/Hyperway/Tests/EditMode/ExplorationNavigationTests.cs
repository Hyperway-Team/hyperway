using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hyperway.Input;
using Hyperway.UI;
using Hyperway.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

namespace Hyperway.Tests
{
    public class ExplorationNavigationTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("Navigation test");

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private PortalEndpoint Door(NodeId from, string name)
        {
            var frame = new GameObject(name).transform;
            frame.SetParent(_root.transform);
            return new PortalEndpoint(name, from, frame, Vector2.one * 4, name);
        }

        [Test]
        public void AxonometricMapProjectsSeparateAxesAndDistinguishesElevations()
        {
            Vector3 ahead = Vector3.forward * 4f;
            Vector2 level = ExplorationNavigation.ProjectMapOffset(ahead);
            Vector2 raised = ExplorationNavigation.ProjectMapOffset(ahead + Vector3.up * 2f);
            Vector2 lowered = ExplorationNavigation.ProjectMapOffset(ahead - Vector3.up * 2f);
            Assert.That(raised.x, Is.EqualTo(level.x).Within(0.001f));
            Assert.That(raised.y, Is.GreaterThan(level.y));
            Assert.That(lowered.y, Is.LessThan(level.y));
            Vector2 turned = ExplorationNavigation.ProjectMapOffset(Vector3.right * 4f);
            Assert.That(turned.x, Is.GreaterThan(0f));
            Assert.That(turned.y, Is.EqualTo(level.y).Within(0.001f));
        }

        [Test]
        public void LocalRangeClipsCrossingSegmentsAndRejectsRemoteGeometry()
        {
            var a = new Vector3(-15, 0, 0);
            var b = new Vector3(15, 0, 0);
            Assert.That(ExplorationNavigation.ClipMapSegment(ref a, ref b, 12), Is.True);
            Assert.That(a.x, Is.EqualTo(-12).Within(0.001f));
            Assert.That(b.x, Is.EqualTo(12).Within(0.001f));

            a = new Vector3(-15, 13, 0);
            b = new Vector3(15, 13, 0);
            Assert.That(ExplorationNavigation.ClipMapSegment(ref a, ref b, 12), Is.False);
        }

        [Test]
        public void MapUsesExplorerUpAndRetainsHeadingWhenLookingDirectlyAlongIt()
        {
            Quaternion heading = ExplorationNavigation.MapHeading(
                Vector3.right,
                Vector3.right,
                Vector3.forward
            );
            Assert.That(
                Vector3.Dot(heading * Vector3.up, Vector3.right),
                Is.EqualTo(1).Within(0.001f)
            );
            Assert.That(
                Vector3.Dot(heading * Vector3.forward, Vector3.forward),
                Is.EqualTo(1).Within(0.001f)
            );
            Vector2 raised = ExplorationNavigation.ProjectMapOffset(
                Quaternion.Inverse(heading) * Vector3.right
            );
            Assert.That(raised.y, Is.GreaterThan(0f));
        }

        [Test]
        public void StationGuidePicksOneWalkedStepAndExcludesAnUnwalkedShortcut()
        {
            var doors = new List<PortalEndpoint>();
            var walked = new HashSet<string>();
            PortalEndpoint Pair(NodeId from, NodeId to, bool known)
            {
                PortalEndpoint a = Door(from, from + " to " + to);
                PortalEndpoint b = Door(to, to + " to " + from);
                a.Target = b;
                b.Target = a;
                doors.Add(a);
                doors.Add(b);
                if (known)
                {
                    walked.Add(a.Id);
                    walked.Add(b.Id);
                }
                return a;
            }

            NodeId home = M0Corridor.Origin,
                mid = M0Corridor.Adjacent,
                station = M0Corridor.Station;
            Pair(station, home, false);
            var exit = Pair(station, mid, true);
            var shared = Pair(mid, home, true);
            Assert.That(
                ExplorationNavigation.NextHome(station, home, doors, walked.Contains),
                Is.SameAs(exit)
            );
            Assert.That(
                ExplorationNavigation.NextHome(mid, home, doors, walked.Contains),
                Is.SameAs(shared)
            );
            Assert.That(
                ExplorationNavigation.NextHome(home, home, doors, walked.Contains),
                Is.Null
            );
            walked.Clear();
            Assert.That(
                ExplorationNavigation.NextHome(station, home, doors, walked.Contains),
                Is.Null
            );
        }

        [Test]
        public void BroadOpeningKeepsCurrentHeightAndVerticalOpeningDirectsPlayerUp()
        {
            var door = Door(M0Corridor.Origin, "gate");
            door.Frame.position = new Vector3(0, 4, 4);
            door.Frame.rotation = Quaternion.Euler(0, 180, 0);
            var capsule = _root.AddComponent<CapsuleCollider>();
            capsule.radius = 0.3f;
            capsule.height = 1.8f;
            var player = new Vector3(1, 0.9f, 0);
            Vector3 target = ExplorationNavigation.ThroughPoint(door, player, capsule);
            Assert.That(target.x, Is.EqualTo(1).Within(0.001f));
            Assert.That(target.y, Is.EqualTo(0.9f).Within(0.001f));
            Assert.That(door.Frame.InverseTransformPoint(target).z, Is.LessThan(0));
            Assert.That(ExplorationNavigation.Bearing(target - player), Is.EqualTo("前方"));

            door.Frame.position = new Vector3(0, 8, 0);
            door.Frame.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            target = ExplorationNavigation.ThroughPoint(door, player, capsule);
            Assert.That(ExplorationNavigation.Bearing(target - player), Does.Contain("抬头推进"));
            Assert.That(ExplorationNavigation.Bearing(Vector3.down), Does.Contain("低头推进"));

            var narrow = new PortalEndpoint(
                "narrow",
                door.Node,
                door.Frame,
                Vector2.one * 1.65f,
                "窄门"
            );
            // A floor/ceiling hatch projects the radius onto both tangents.
            target = ExplorationNavigation.ThroughPoint(narrow, new Vector3(3, 1, 3), capsule);
            Assert.That(target.x, Is.InRange(1.2f, 1.3f));
            Assert.That(target.z, Is.InRange(1.2f, 1.3f));
            Assert.That(target.y, Is.LessThan(8 - 0.9f));
            narrow.Frame.position = new Vector3(0, 1.65f, 4);
            narrow.Frame.rotation = Quaternion.Euler(0, 180, 0);
            target = ExplorationNavigation.ThroughPoint(narrow, new Vector3(0, 6, 0), capsule);
            Assert.That(target.y + capsule.height / 2, Is.LessThan(3.3f));
            Assert.That(
                narrow.Frame.InverseTransformPoint(target).z,
                Is.GreaterThan(capsule.radius)
            );
            target = ExplorationNavigation.ThroughPoint(narrow, target, capsule);
            Assert.That(narrow.Frame.InverseTransformPoint(target).z, Is.LessThan(0));
        }

        [Test]
        public void PracticeRequiresRealMotionAllowsSkippingAndReplaysFromCurrentPose()
        {
            var tutorial = new ExplorationTutorial();
            tutorial.Begin(Vector3.zero, Vector3.forward);
            tutorial.Observe(Vector3.zero, Vector3.back, true, true, 0);
            tutorial.Observe(Vector3.one, Vector3.forward, false, false, 1);
            Assert.That(tutorial.Step, Is.EqualTo(TutorialStep.Move));
            tutorial.Observe(Vector3.one + Vector3.forward, Vector3.forward, true, false, 2);
            Assert.That(tutorial.Step, Is.EqualTo(TutorialStep.Look));
            tutorial.ResetPose(Vector3.zero, Vector3.back);
            Assert.That(tutorial.Observe(Vector3.zero, Vector3.back, false, true, 3), Is.False);
            Assert.That(tutorial.Observe(Vector3.zero, Vector3.left, false, true, 4), Is.True);
            Assert.That(tutorial.Step, Is.EqualTo(TutorialStep.Free));
            tutorial.Begin(Vector3.right, Vector3.left);
            Assert.That(tutorial.Step, Is.EqualTo(TutorialStep.Move));
            tutorial.Finish();
            Assert.That(tutorial.Step, Is.EqualTo(TutorialStep.Free));
        }

        [Test]
        public void LateRotationNeedsRecentInputInTheSameFocusedVisit()
        {
            var tutorial = new ExplorationTutorial();
            tutorial.Begin(Vector3.zero, Vector3.forward);
            tutorial.Observe(Vector3.right, Vector3.forward, true, false, 0);
            tutorial.Observe(Vector3.right, Vector3.forward, false, true, 0.1f);
            // No rotation was produced during the input window.
            Assert.That(
                tutorial.Observe(Vector3.right, Vector3.left, false, false, 0.5f),
                Is.False
            );
            tutorial.Observe(Vector3.right, Vector3.left, false, true, 0.6f);
            tutorial.Observe(Vector3.right, Vector3.left, false, false, 0.61f, enabled: false);
            Assert.That(
                tutorial.Observe(Vector3.right, Vector3.forward, false, false, 0.62f),
                Is.False
            );
            tutorial.Observe(Vector3.right, Vector3.forward, false, true, 0.7f);
            tutorial.ResetPose(Vector3.zero, Vector3.left);
            Assert.That(
                tutorial.Observe(Vector3.zero, Vector3.right, false, false, 0.72f),
                Is.False
            );
            tutorial.Observe(Vector3.zero, Vector3.right, false, true, 0.8f);
            Assert.That(
                tutorial.Observe(Vector3.zero, Vector3.forward, false, false, 0.84f),
                Is.True
            );
            tutorial.Begin(Vector3.zero, Vector3.forward);
            tutorial.Observe(Vector3.one, Vector3.forward, false, false, 0.85f);
            Assert.That(tutorial.Step, Is.EqualTo(TutorialStep.Move));
        }

        private static HandObservation Pose(int sequence, string side, string pose)
        {
            var point = new
            {
                x = 0.5,
                y = 0.5,
                z = 0.0,
            };
            var hand = new
            {
                handedness = side,
                handednessScore = 0.99,
                gesture = pose,
                gestureScore = 0.99,
                landmarks = Enumerable.Repeat(point, 21).ToArray(),
            };
            var frame = new
            {
                schemaVersion = 1,
                sessionId = "0123456789abcdef0123456789abcdef",
                sequence,
                capturedAtUnixMs = 1000,
                source = "synthetic",
                status = "tracking",
                errorCode = "",
                hands = new[] { hand },
            };
            return HandObservation.Parse(
                Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(frame) + "\n")
            );
        }

        [TestCase("Left", NavigationAction.Return)]
        [TestCase("Right", NavigationAction.Tutorial)]
        public void PointNeedsFreshContinuousFramesAndOpenPalmToRearm(
            string side,
            NavigationAction action
        )
        {
            var input = new NavigationPointHold();
            var first = Pose(0, side, "Pointing_Up");
            Assert.That(input.Read(first, 0), Is.EqualTo(NavigationAction.None));
            Assert.That(input.Read(first, 2), Is.EqualTo(NavigationAction.None));
            int fires = 0;
            for (int i = 1; i <= 36; i++)
            {
                if (i == 17)
                    input.Read(null, 2 + 0.1f * i);
                if (input.Read(Pose(i, side, "Pointing_Up"), 2 + 0.1f * i) == action)
                    fires++;
            }
            Assert.That(fires, Is.EqualTo(1));
            input.Read(Pose(37, side, "Open_Palm"), 5.7f);
            for (int i = 38; i <= 55; i++)
                if (input.Read(Pose(i, side, "Pointing_Up"), 2 + 0.1f * i) == action)
                    fires++;
            Assert.That(fires, Is.EqualTo(2));
        }
    }
}
