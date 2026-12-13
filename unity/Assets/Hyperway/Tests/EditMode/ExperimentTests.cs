using System;
using System.Collections.Generic;
using Hyperway.Geometry;
using Hyperway.World;
using NUnit.Framework;
using UnityEngine;

namespace Hyperway.Tests
{
    public class ExperimentTests
    {
        private readonly NodeId _early = new NodeId("fixture", "early");
        private readonly NodeId _middle = new NodeId("fixture", "middle");
        private readonly NodeId _elsewhere = new NodeId("other", "early");

        private static BodyState State(float x) =>
            new BodyState(Vector3.right * x, Quaternion.identity, new Vector3(1, 2, 3), Vector3.up);

        private ExperimentSession Create() =>
            new ExperimentSession(
                new Dictionary<NodeId, Vector3>
                {
                    [_early] = Vector3.down * 9.81f,
                    [_middle] = Vector3.down * 9.81f,
                    [_elsewhere] = Vector3.zero,
                },
                _early
            );

        [Test]
        public void CarriedObjectKeepsOneIdentityAcrossPlacesStagesReleaseAndRevisit()
        {
            ExperimentSession session = Create();
            ExperimentObject item = session.Register("sample", _early, State(0));
            Assert.That(session.Grab("sample"), Is.True);
            session.Enter(_middle, State(20));
            session.Enter(_elsewhere, State(40));
            session.Release();
            session.Capture("sample", State(42));
            session.Enter(_early, null);
            Assert.That(session.Grab("sample"), Is.False);
            session.Enter(_elsewhere, null);
            Assert.That(session.Object("sample"), Is.SameAs(item));
            Assert.That(item.Node, Is.EqualTo(_elsewhere));
            Assert.That(item.State.Position.x, Is.EqualTo(42));
            Assert.That(session.Objects.Count, Is.EqualTo(1));
            Assert.That(session.Grab("sample"), Is.True);
        }

        [Test]
        public void NodeGravityAndObjectExperimentsDoNotRewriteAnotherStage()
        {
            ExperimentSession session = Create();
            session.Register("early-object", _early, State(0));
            session.Register("middle-object", _middle, State(20));
            session.SetGravity(Vector3.right * 4);
            session.Capture("early-object", State(3));
            session.Enter(_middle, null);
            Assert.That(session.Gravity(_middle), Is.EqualTo(Vector3.down * 9.81f));
            Assert.That(session.Object("middle-object").State.Position.x, Is.EqualTo(20));
            session.SetGravity(Vector3.zero);
            session.Enter(_early, null);
            Assert.That(session.Gravity(_early), Is.EqualTo(Vector3.right * 4));
            Assert.That(session.Object("early-object").State.Position.x, Is.EqualTo(3));
        }

        [Test]
        public void ResetRestoresAllHomesOnceIncludingAnObjectCurrentlyHeldElsewhere()
        {
            ExperimentSession session = Create();
            ExperimentObject item = session.Register("sample", _early, State(0));
            session.SetGravity(Vector3.left);
            session.Grab("sample");
            session.Enter(_middle, State(20));
            for (int i = 0; i < 5; i++)
                session.ResetAll();
            Assert.That(session.HeldId, Is.Null);
            Assert.That(session.CurrentNode, Is.EqualTo(_early));
            Assert.That(item.Node, Is.EqualTo(_early));
            Assert.That(item.State.Position.x, Is.Zero);
            Assert.That(session.Objects.Count, Is.EqualTo(1));
            Assert.That(session.Gravity(_early), Is.EqualTo(Vector3.down * 9.81f));
        }

        [Test]
        public void InvalidTransfersFailBeforeChangingOwnershipAndDuplicateIdsAreRejected()
        {
            ExperimentSession session = Create();
            session.Register("sample", _early, State(0));
            Assert.Throws<ArgumentException>(() => session.Register("sample", _middle, State(20)));
            session.Grab("sample");
            Assert.Throws<InvalidOperationException>(() => session.Enter(_middle, null));
            Assert.Throws<ArgumentException>(() => session.Enter(_middle, default(BodyState)));
            Assert.Throws<ArgumentException>(() =>
                session.Enter(new NodeId("unknown", "stage"), State(20))
            );
            Assert.Throws<InvalidOperationException>(() =>
                session.TransferFree("sample", _middle, State(20))
            );
            Assert.That(session.CurrentNode, Is.EqualTo(_early));
            Assert.That(session.Object("sample").Node, Is.EqualTo(_early));
        }

        [Test]
        public void TimelineIsPausedByDefaultAndAdvancesOnlyDefinedStepsWithoutCatchupStorm()
        {
            var clock = new TimelineClock(2);
            Assert.That(clock.Tick(30, out _), Is.False);
            clock.Play(1);
            Assert.That(clock.Tick(1.99, out _), Is.False);
            Assert.That(clock.Tick(0.01, out int direction), Is.True);
            Assert.That(direction, Is.EqualTo(1));
            Assert.That(clock.Tick(1000, out _), Is.True);
            Assert.That(clock.Tick(0, out _), Is.False);
            clock.Pause();
            Assert.That(clock.Tick(10, out _), Is.False);
            clock.Play(-1);
            Assert.That(clock.Tick(2, out direction), Is.True);
            Assert.That(direction, Is.EqualTo(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.Tick(double.NaN, out _));
        }

        [Test]
        public void EntranceCrossingTestsTheSegmentAndWholeBodyAgainstTheOpening()
        {
            Assert.That(
                PortalCrossing.Fits(
                    new Vector3(0, 0, 2),
                    new Vector3(0, 0, -3),
                    Vector2.one,
                    Vector2.one * 0.3f
                ),
                Is.True
            );
            Assert.That(
                PortalCrossing.Fits(
                    new Vector3(0, 0, -2),
                    new Vector3(0, 0, 3),
                    Vector2.one,
                    Vector2.one * 0.3f
                ),
                Is.False
            );
            Assert.That(
                PortalCrossing.Fits(
                    new Vector3(0.8f, 0, 2),
                    new Vector3(0.8f, 0, -3),
                    Vector2.one,
                    Vector2.one * 0.3f
                ),
                Is.False
            );
        }

        [Test]
        public void DoorwayFloorContactUsesTheSameSmallSkinAsCollisionPlacement()
        {
            Assert.That(
                PortalCrossing.Fits(
                    new Vector3(0, -0.8001f, 1),
                    new Vector3(0, -0.8001f, -1),
                    new Vector2(1.4f, 1.7f),
                    new Vector2(0.3f, 0.9f)
                ),
                Is.True
            );
            Assert.That(
                PortalCrossing.Fits(
                    new Vector3(0, -0.82f, 1),
                    new Vector3(0, -0.82f, -1),
                    new Vector2(1.4f, 1.7f),
                    new Vector2(0.3f, 0.9f)
                ),
                Is.False
            );
        }
    }
}
