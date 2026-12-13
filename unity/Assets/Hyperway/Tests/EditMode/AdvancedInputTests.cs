using System.Text;
using System.Threading;
using Hyperway.Input;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Hyperway.Tests
{
    public class AdvancedInputTests
    {
        private static JObject Hand(string side, string gesture, float x = 0.5f, float y = 0.5f)
        {
            var points = new JArray();
            for (int i = 0; i < 21; i++)
                points.Add(
                    new JObject
                    {
                        ["x"] = x,
                        ["y"] = y,
                        ["z"] = 0,
                    }
                );
            points[5]["x"] = x + 0.1f;
            points[17]["x"] = x - 0.1f;
            points[4]["x"] = x - 0.05f;
            points[8]["x"] = x + 0.05f;
            return new JObject
            {
                ["handedness"] = side,
                ["gesture"] = gesture,
                ["gestureScore"] = 0.95,
                ["handednessScore"] = 0.95,
                ["landmarks"] = points,
            };
        }

        private static HandObservation Frame(long sequence, params JObject[] hands) =>
            HandObservation.Parse(
                Encoding.UTF8.GetBytes(
                    new JObject
                    {
                        ["schemaVersion"] = 1,
                        ["sessionId"] = "0123456789abcdef0123456789abcdef",
                        ["sequence"] = sequence,
                        ["capturedAtUnixMs"] = 1000,
                        ["source"] = "camera",
                        ["status"] = "tracking",
                        ["errorCode"] = "",
                        ["hands"] = new JArray(hands),
                    }.ToString(Formatting.None) + "\n"
                )
            );

        private static JObject RouteHand(
            string side,
            string pose = "open",
            float x = 0.5f,
            float? depth = 0.8f,
            float y = 0.5f
        )
        {
            JObject hand = Hand(
                side,
                pose == "fist" ? "Closed_Fist"
                    : pose == "open" ? "Open_Palm"
                    : "None",
                x,
                y
            );
            JToken points = hand["landmarks"];
            points[5]["x"] = x - 0.055f;
            points[17]["x"] = x + 0.055f;
            points[4]["x"] = x;
            points[8]["x"] = x + (pose is "index" or "both" or "fist" ? 0.01f : 0.075f);
            points[12]["x"] = x + (pose == "both" ? 0.01f : 0.075f);
            if (depth.HasValue)
                hand["palmCenterMeters"] = new JObject
                {
                    ["x"] = 0,
                    ["y"] = 0,
                    ["z"] = depth.Value,
                };
            return hand;
        }

        [TestCase("Left")]
        [TestCase("Right")]
        public void ShelfThumbOnlyOperatesInReachAndOnceUntilThatHandOpens(string side)
        {
            var gestures = new RouteGestures();
            var thumb = RouteHand(side, "index");
            thumb["gesture"] = "Thumb_Up";
            var palm = RouteHand(side);
            var other = RouteHand(side == "Left" ? "Right" : "Left");
            long sequence = 0;
            bool Read(double time, bool near, params JObject[] hands)
            {
                var intent = gestures.Read(Frame(++sequence, hands), time, near);
                Assert.That(intent.Move, Is.EqualTo(Vector2.zero));
                Assert.That(intent.Hold, Is.False);
                return intent.Confirm;
            }
            for (int i = 0; i <= 5; i++)
                Assert.False(Read(i * 100, false, thumb));
            for (int i = 6; i <= 12; i++)
                Assert.False(Read(i * 100, true, palm));
            for (int i = 13; i < 18; i++)
                Assert.False(Read(i * 100, true, thumb, other));
            Assert.True(Read(1800, true, thumb, other));
            Assert.False(Read(1900, true, thumb));
            gestures.ReadCurrent(null, "no_hands", true, 2000, true);
            for (int i = 21; i <= 28; i++)
                Assert.False(Read(i * 100, true, thumb, other));
            palm["gestureScore"] = 0.62;
            Assert.False(Read(2900, true, palm));
            Assert.False(Read(3040, true, palm));
            for (int i = 31; i < 36; i++)
                Assert.False(Read(i * 100, true, thumb));
            Assert.True(Read(3600, true, thumb));
        }

        [Test]
        public void RightPalmJumpKeepsLeftFistDrivingAndRequiresASecondStroke()
        {
            var input = new RouteGestures();
            JObject Left(float depth) => RouteHand("Left", "fist", .7f, depth);
            JObject Right(float y) => RouteHand("Right", "open", .3f, y: y);
            input.Read(Frame(1, Left(.8f), Right(.61f)), 0);
            input.Read(Frame(2, Left(.8f), Right(.60f)), 80);
            var raised = Frame(3, Left(.76f), Right(.47f));
            OperationIntent movingJump = input.Read(raised, 150);
            Assert.That(movingJump.Move.y, Is.GreaterThan(0));
            Assert.True(movingJump.Jump);
            Assert.False(input.Read(raised, 165).Jump);
            Assert.False(input.Read(Frame(4, Left(.74f), Right(.44f)), 220).Jump);
            Assert.True(input.JumpGestureActive);
            Assert.False(input.Read(Frame(5, Left(.74f), Right(.59f)), 280).Jump);
            Assert.True(input.Read(Frame(6, Left(.74f), Right(.45f)), 360).Jump);
            input.ReadCurrent(null, "input_timeout", true, 400);
            Assert.False(input.JumpGestureActive);
            Assert.False(input.Read(Frame(7, Right(.31f)), 455).Jump);
        }

        [Test]
        public void ShelfDwellNeedsFreshUninterruptedObservationsFromOneHand()
        {
            var gestures = new RouteGestures();
            var left = Hand("Left", "Thumb_Up");
            var right = Hand("Right", "Thumb_Up");
            var first = Frame(1, left);
            Assert.False(gestures.Read(first, 0, true).Confirm);
            Assert.False(gestures.Read(first, 500, true).Confirm);
            Assert.False(gestures.Read(Frame(2, left), 520, true).Confirm);
            Assert.False(gestures.Read(Frame(3, left), 720, true).Confirm);
            Assert.False(gestures.Read(Frame(4, right), 920, true).Confirm);
            Assert.False(gestures.Read(Frame(5, right), 1120, true).Confirm);
            gestures.ReadCurrent(null, "input_timeout", true, 1210, true);
            Assert.False(gestures.Read(Frame(6, right), 1320, true).Confirm);
            Assert.False(gestures.Read(Frame(7, right), 1520, true).Confirm);
            Assert.False(gestures.Read(Frame(8, right), 1720, true).Confirm);
            Assert.True(gestures.Read(Frame(9, right), 1820, true).Confirm);
        }

        [Test]
        public void PointingForNavigationPreservesTheCarriedObjectUntilANewPinch()
        {
            var route = new RouteGestures();
            route.Read(Frame(1, RouteHand("Right", "index")), 0);
            Assert.That(route.Read(Frame(2, RouteHand("Right", "index")), 140).Hold, Is.True);
            route.Read(Frame(3, RouteHand("Right")), 160);
            var finger = RouteHand("Right", "index");
            finger["gesture"] = "Pointing_Up";
            Assert.That(RouteGestures.NavigationPoint(Frame(4, finger)), Is.Not.Null);
            for (int i = 4; i < 18; i++)
                Assert.That(route.Read(Frame(i, finger), 100 * i).Hold, Is.True);
            route.Read(Frame(18, RouteHand("Right", "index")), 1800);
            Assert.That(route.Read(Frame(19, RouteHand("Right", "index")), 1970).Hold, Is.True);
            route.Read(Frame(20, RouteHand("Right")), 2000);
            route.Read(Frame(21, RouteHand("Right", "index")), 2050);
            Assert.That(route.Read(Frame(22, RouteHand("Right", "index")), 2200).Hold, Is.False);
        }

        [Test]
        public void LeftFistUsesDepthAndASeparateAnchorForEachStroke()
        {
            var input = new RouteGestures();
            var first = Frame(1, RouteHand("Left", "fist"));
            Assert.That(input.Read(first, 0).Move, Is.EqualTo(Vector2.zero));
            Assert.That(input.Read(first, 150).Move, Is.EqualTo(Vector2.zero));
            Assert.That(
                input.Read(Frame(2, RouteHand("Left", "fist")), 160).Move,
                Is.EqualTo(Vector2.zero)
            );
            Assert.That(
                input.Read(Frame(3, RouteHand("Left", "fist", depth: 0.795f)), 190).Move,
                Is.EqualTo(Vector2.zero)
            );
            var pushed = Frame(4, RouteHand("Left", "fist", depth: 0.60f));
            Assert.That(input.Read(pushed, 220).Move.y, Is.GreaterThan(0.99f));
            Assert.That(input.Read(pushed, 240).Move.y, Is.GreaterThan(0.99f));
            Assert.That(input.Read(pushed, 245).Hold, Is.False);
            Assert.That(
                input.Read(Frame(5, RouteHand("Left", depth: 0.60f)), 250).Move,
                Is.EqualTo(Vector2.zero)
            );
            Assert.That(
                input.Read(Frame(6, RouteHand("Left", depth: 0.88f)), 290).Move,
                Is.EqualTo(Vector2.zero)
            );

            input.Read(Frame(7, RouteHand("Left", "fist", depth: 0.88f)), 330);
            Assert.That(
                input.Read(Frame(8, RouteHand("Left", "fist", depth: 0.88f)), 410).Move,
                Is.EqualTo(Vector2.zero)
            );
            Assert.That(
                input.Read(Frame(9, RouteHand("Left", "fist", depth: 1.09f)), 440).Move.y,
                Is.LessThan(-0.98f)
            );
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
            Assert.That(
                input.Read(Frame(10, RouteHand("Left", "fist", depth: null)), 470).Move,
                Is.EqualTo(Vector2.zero)
            );
            Assert.That(
                input.Read(Frame(11, RouteHand("Left", "fist", depth: 1.30f)), 500).Move,
                Is.EqualTo(Vector2.zero)
            );
        }

        [Test]
        public void RightFistTurnsOnFreshFramesAndDisengagesOnReleaseOrLoss()
        {
            var input = new RouteGestures();
            input.Read(Frame(1, RouteHand("Right", "fist", depth: null)), 0);
            input.Read(Frame(2, RouteHand("Right", "fist", depth: null)), 80);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));

            var slightlyWeakerFist = RouteHand("Right", "fist", 0.45f, depth: null);
            slightlyWeakerFist["gestureScore"] = 0.60f;
            var dragged = Frame(3, slightlyWeakerFist);
            Assert.That(input.Read(dragged, 110).Move, Is.EqualTo(Vector2.zero));
            Assert.That(input.Turn.x, Is.EqualTo(48f).Within(0.01f));
            Assert.That(input.Turn.y, Is.Zero);
            input.Read(dragged, 120);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
            input.Read(Frame(4, RouteHand("Right", x: 0.6f)), 140);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
            input.Read(Frame(5, RouteHand("Right", "fist", 0.6f)), 170);
            input.Read(Frame(6, RouteHand("Right", "fist", 0.6f)), 250);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
            input.Read(Frame(7, RouteHand("Right", "fist", 0.54f)), 280);
            Assert.That(input.Turn.x, Is.EqualTo(57.6f).Within(0.01f));

            input.Read(Frame(8, RouteHand("Left")), 310);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
            input.Read(Frame(9, RouteHand("Right", "fist", 0.7f)), 340);
            input.Read(Frame(10, RouteHand("Right", "fist", 0.65f)), 450);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void RightFistTracksPitchIndependentlyAndReanchorsAfterReleaseOrLoss()
        {
            var input = new RouteGestures();
            input.Read(Frame(1, RouteHand("Right", "fist")), 0);
            input.Read(Frame(2, RouteHand("Right", "fist", y: 0.48f)), 80);
            Assert.That(input.Turn.y, Is.EqualTo(6f).Within(0.01f));
            Assert.That(input.Turn.x, Is.Zero);

            // A horizontal update must not swallow subthreshold vertical displacement.
            input.Read(Frame(3, RouteHand("Right", "fist", x: 0.49f, y: 0.481f)), 100);
            Assert.That(input.Turn.y, Is.Zero);
            var diagonal = Frame(4, RouteHand("Right", "fist", x: 0.48f, y: 0.483f));
            input.Read(diagonal, 120);
            Assert.That(input.Turn.x, Is.EqualTo(9.6f).Within(0.01f));
            Assert.That(input.Turn.y, Is.EqualTo(-0.9f).Within(0.01f));
            input.Read(diagonal, 140);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
            input.Read(null, 150);
            input.Read(Frame(5, RouteHand("Right", "fist", y: 0.6f)), 170);
            input.Read(Frame(6, RouteHand("Right", "fist", y: 0.52f)), 260);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
            input.Read(Frame(7, RouteHand("Right", y: 0.60f)), 290);
            input.Read(Frame(8, RouteHand("Right", "fist", y: 0.62f)), 330);
            input.Read(Frame(9, RouteHand("Right", "fist", y: 0.62f)), 420);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
            input.Read(Frame(10, RouteHand("Right", "fist", y: 0.65f)), 460);
            Assert.That(input.Turn.y, Is.EqualTo(-9f).Within(0.01f));
        }

        [Test]
        public void SmallDragsDuringFistConfirmationCountOnlyOnceConfirmed()
        {
            var input = new RouteGestures();
            input.Read(Frame(1, RouteHand("Left", "fist"), RouteHand("Right", "fist")), 0);
            var small = Frame(
                2,
                RouteHand("Left", "fist", depth: 0.775f),
                RouteHand("Right", "fist", x: 0.495f)
            );
            Assert.That(input.Read(small, 40).Move.y, Is.Zero);
            Assert.That(input.Turn.x, Is.Zero);
            var confirmed = Frame(
                3,
                RouteHand("Left", "fist", depth: 0.775f),
                RouteHand("Right", "fist", x: 0.495f)
            );
            Assert.That(input.Read(confirmed, 80).Move.y, Is.GreaterThan(0.10f));
            Assert.That(input.Turn.x, Is.EqualTo(4.8f).Within(0.01f));
            Assert.That(input.Read(confirmed, 90).Move.y, Is.GreaterThan(0.10f));
            Assert.That(input.Turn.x, Is.Zero);

            // The turn follows the whole palm even if one knuckle stays fixed.
            var hand = RouteHand("Right", "fist", x: 0.490f);
            hand["landmarks"][9]["x"] = 0.495f;
            input.Read(Frame(4, hand), 120);
            Assert.That(input.Turn.x, Is.EqualTo(4.2f).Within(0.01f));
        }

        [Test]
        public void DepthDropoutAndOutlierStopTravelWithoutLosingAShortStroke()
        {
            var input = new RouteGestures();
            long seq = 0;
            float Move(double time, float? depth) =>
                input.Read(Frame(++seq, RouteHand("Left", "fist", depth: depth)), time).Move.y;
            Assert.That(Move(0, 0.8f), Is.Zero);
            Assert.That(Move(80, 0.8f), Is.Zero);
            Assert.That(Move(120, 0.77f), Is.GreaterThan(0.15f));
            Assert.That(Move(160, null), Is.Zero);
            Assert.That(Move(200, 0.77f), Is.GreaterThan(0.15f));
            Assert.That(Move(240, 0.42f), Is.Zero);
            Assert.That(Move(280, 0.77f), Is.GreaterThan(0.15f));
            Assert.That(Move(320, 0.52f), Is.Zero);
            Assert.That(Move(360, 0.53f), Is.EqualTo(1));
            Assert.That(Move(400, null), Is.Zero);
            Assert.That(Move(600, 0.53f), Is.Zero);
            Assert.That(Move(640, 0.56f), Is.LessThan(-0.15f));
        }

        [Test]
        public void ClosingLeftHandCanReachConfirmedFistAfterAmbiguousContact()
        {
            var input = new RouteGestures();
            input.Read(Frame(1, RouteHand("Left", "both")), 0);
            input.Read(Frame(2, RouteHand("Left", "index")), 40);
            Assert.That(input.Read(Frame(3, RouteHand("Left", "index")), 180).Hold, Is.False);
            input.Read(Frame(4, RouteHand("Left", "fist")), 220);
            var push = input.Read(Frame(5, RouteHand("Left", "fist", depth: 0.73f)), 300);
            Assert.That(push.Move.y, Is.GreaterThan(0.5f));
            Assert.That(push.Hold, Is.False);
            Assert.That(input.Read(Frame(6, RouteHand("Left", "index")), 340).Move.y, Is.Zero);
            Assert.That(input.Read(Frame(7, RouteHand("Left", "index")), 480).Hold, Is.False);
            input.Read(Frame(8, RouteHand("Left")), 520);
            input.Read(Frame(9, RouteHand("Left", "index")), 560);
            Assert.That(input.Read(Frame(10, RouteHand("Left", "index")), 700).Hold, Is.True);
        }

        [Test]
        public void UnconfirmedLeftPinchCanFinishClosingButCommittedPinchRequiresRelease()
        {
            var input = new RouteGestures();
            input.Read(Frame(1, RouteHand("Left", "index")), 0);
            input.Read(Frame(2, RouteHand("Left", "fist")), 40);
            var moved = input.Read(Frame(3, RouteHand("Left", "fist", depth: 0.70f)), 120);
            Assert.That(moved.Move.y, Is.GreaterThan(0.8f));
            Assert.That(moved.Hold, Is.False);
            input.Read(Frame(4, RouteHand("Left")), 160);
            input.Read(Frame(5, RouteHand("Left", "index")), 200);
            Assert.That(input.Read(Frame(6, RouteHand("Left", "index")), 340).Hold, Is.True);
            input.Read(Frame(7, RouteHand("Left", "fist")), 380);
            Assert.That(
                input.Read(Frame(8, RouteHand("Left", "fist", depth: 0.70f)), 480).Move.y,
                Is.Zero
            );
        }

        [TestCase("both")]
        [TestCase("index")]
        public void RightFistDragsAfterClosingContactAndRequiresOpeningAfterActualPinch(
            string contact
        )
        {
            var input = new RouteGestures();
            input.Read(Frame(1, RouteHand("Right", contact)), 0);
            input.Read(Frame(2, RouteHand("Right", "fist")), 40);
            var intent = input.Read(Frame(3, RouteHand("Right", "fist", x: 0.48f)), 120);
            Assert.That(intent.Hold, Is.False);
            Assert.That(intent.Move, Is.EqualTo(Vector2.zero));
            Assert.That(input.Turn.x, Is.EqualTo(19.2f).Within(0.01f));
            input.Read(Frame(4, RouteHand("Right", "fist", x: 0.52f)), 160);
            Assert.That(input.Turn.x, Is.EqualTo(-38.4f).Within(0.01f));
            input.Read(Frame(5, RouteHand("Right")), 200);
            input.Read(Frame(6, RouteHand("Right", "index")), 240);
            Assert.That(input.Read(Frame(7, RouteHand("Right", "index")), 370).Hold, Is.True);
            input.Read(Frame(8, RouteHand("Right", "fist")), 410);
            input.Read(Frame(9, RouteHand("Right", "fist", x: 0.47f)), 510);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void WeakFistPausesAndRearmsAtNewPositionButLossRequiresOpening()
        {
            var input = new RouteGestures();
            input.Read(Frame(1, RouteHand("Left", "fist")), 0);
            input.Read(Frame(2, RouteHand("Left", "fist")), 80);
            var weak = RouteHand("Left", "fist", depth: 0.75f);
            weak["gestureScore"] = 0.51f;
            Assert.That(input.Read(Frame(3, weak), 120).Move.y, Is.Zero);
            Assert.That(
                input.Read(Frame(4, RouteHand("Left", "fist", depth: 0.70f)), 160).Move.y,
                Is.Zero
            );
            Assert.That(
                input.Read(Frame(5, RouteHand("Left", "fist", depth: 0.70f)), 240).Move.y,
                Is.Zero
            );
            Assert.That(
                input.Read(Frame(6, RouteHand("Left", "fist", depth: 0.72f)), 280).Move.y,
                Is.LessThan(0)
            );
            Assert.That(input.Read(null, 300).Move.y, Is.Zero);
            input.Read(Frame(7, RouteHand("Left", "fist")), 320);
            Assert.That(
                input.Read(Frame(8, RouteHand("Left", "fist", depth: 0.73f)), 420).Move.y,
                Is.Zero
            );
            input.Read(Frame(9, RouteHand("Left")), 460);
            input.Read(Frame(10, RouteHand("Left", "fist")), 500);
            Assert.That(
                input.Read(Frame(11, RouteHand("Left", "fist", depth: 0.73f)), 580).Move.y,
                Is.GreaterThan(0)
            );
        }

        [Test]
        public void FistsActIndependentlyAndIndexOnOneHandDoesNotStopTheOther()
        {
            var input = new RouteGestures();
            var left = RouteHand("Left", "fist");
            var right = RouteHand("Right", "fist");
            input.Read(Frame(1, left, right), 0);
            input.Read(Frame(2, right, left), 80);
            left = RouteHand("Left", "fist", depth: 0.61f);
            var both = input.Read(Frame(3, RouteHand("Right", "fist", 0.45f), left), 110);
            Assert.That(both.Move.y, Is.GreaterThan(0.98f));
            Assert.That(input.Turn.x, Is.EqualTo(48f).Within(0.01f));
            Assert.That(both.Hold, Is.False);

            var continuedWalk = input.Read(Frame(4, left, RouteHand("Right", x: 0.7f)), 140);
            Assert.That(continuedWalk.Move.y, Is.GreaterThan(0.98f));
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
            var index = RouteHand("Right", "index", x: 0.70f);
            input.Read(Frame(5, left, index), 170);
            var walkAndGrab = input.Read(Frame(6, left, index), 300);
            Assert.That(walkAndGrab.Move.y, Is.GreaterThan(0.98f));
            Assert.That(walkAndGrab.Hold, Is.True);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void FistAndIndexPinchCannotSwitchUntilTheHandOpens()
        {
            var input = new RouteGestures();
            var index = RouteHand("Right", "index");
            var unstableFist = RouteHand("Right", "fist");
            unstableFist["gestureScore"] = 0.4f;
            input.Read(Frame(1, unstableFist), 0);
            var weak = input.Read(Frame(2, unstableFist), 150);
            Assert.That(weak.Hold, Is.False);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));

            var ambiguous = RouteHand("Right", "both");
            input.Read(Frame(3, ambiguous), 180);
            Assert.That(input.Read(Frame(4, index), 330).Hold, Is.False);

            input.Read(Frame(5, RouteHand("Right")), 350);
            var fist = RouteHand("Right", "fist");
            input.Read(Frame(6, fist), 380);
            input.Read(Frame(7, fist), 460);
            var dragged = input.Read(Frame(8, RouteHand("Right", "fist", 0.47f)), 520);
            Assert.That(dragged.Hold, Is.False);
            Assert.That(dragged.Cancel, Is.False);
            Assert.That(input.Turn.x, Is.EqualTo(28.8f).Within(0.01f));

            Assert.That(input.Read(Frame(9, index), 550).Hold, Is.False);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
            Assert.That(input.Read(Frame(10, index), 710).Hold, Is.False);
            input.Read(Frame(11, RouteHand("Right")), 740);
            input.Read(Frame(12, index), 770);
            Assert.That(input.Read(Frame(13, index), 900).Hold, Is.True);
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));

            // A fist after a clear release carries the object through the turn.
            input.Read(Frame(14, RouteHand("Right")), 930);
            input.Read(Frame(15, fist), 960);
            input.Read(Frame(16, fist), 1040);
            var carrying = input.Read(Frame(17, RouteHand("Right", "fist", 0.47f)), 1120);
            Assert.That(carrying.Hold, Is.True);
            Assert.That(carrying.Cancel, Is.False);
            Assert.That(input.Turn.x, Is.EqualTo(28.8f).Within(0.01f));
        }

        [Test]
        public void IndexGrabStaysLatchedAcrossLossAndASecondHandUntilReleased()
        {
            var input = new RouteGestures();
            JObject pinch = RouteHand("Left", "index");
            Assert.That(input.Read(Frame(1, pinch), 0).Hold, Is.False);
            Assert.That(input.Read(Frame(2, pinch), 150).Hold, Is.True);
            Assert.That(input.Read(null, 160).Hold, Is.True);
            JObject second = RouteHand("Right", "index");
            Assert.That(input.Read(Frame(3, pinch, second), 180).Hold, Is.True);
            Assert.That(input.Read(Frame(4, pinch, second), 330).Hold, Is.True);
            Assert.That(input.Read(Frame(5, RouteHand("Left"), second), 350).Hold, Is.True);
            Assert.That(input.Read(Frame(6, pinch, second), 370).Hold, Is.True);
            Assert.That(input.Read(Frame(7, pinch, second), 520).Hold, Is.False);
        }

        [TestCase("Left", GripHand.Left, "Right")]
        [TestCase("Right", GripHand.Right, "Left")]
        public void InitiatingHandOwnsTheGripAndTheOtherHandCanSupport(
            string first,
            GripHand primary,
            string other
        )
        {
            var input = new RouteGestures();
            var pinch = RouteHand(first, "index");
            var open = RouteHand(first);
            var support = RouteHand(other, "index");
            input.Read(Frame(1, pinch), 0);
            Assert.That(input.Read(Frame(2, pinch), 150).Hold, Is.True);
            Assert.That(input.PrimaryHand, Is.EqualTo(primary));
            Assert.That(input.SupportGrip, Is.False);
            input.Read(Frame(3, open, support), 180);
            Assert.That(input.Read(Frame(4, open, support), 330).Hold, Is.True);
            Assert.That(input.PrimaryHand, Is.EqualTo(primary));
            Assert.That(input.SupportGrip, Is.True);
            Assert.That(input.Read(Frame(5, open, RouteHand(other)), 360).Hold, Is.True);
            Assert.That(input.SupportGrip, Is.False);
            input.Read(Frame(6, pinch), 400);
            Assert.That(input.Read(Frame(7, pinch), 550).Hold, Is.False);
        }

        [TestCase("no_hands")]
        [TestCase("input_timeout")]
        public void TrackingGapStopsMotionAndKeepsCarryUntilNewPinch(string status)
        {
            var input = new RouteGestures();
            JObject pinch = RouteHand("Right", "index");
            input.ReadCurrent(Frame(1, pinch), "tracking", true, 0);
            Assert.That(input.ReadCurrent(Frame(2, pinch), "tracking", true, 150).Hold, Is.True);
            var paused = input.ReadCurrent(null, status, true, 160);
            Assert.That(paused.Hold, Is.True);
            Assert.That(paused.Move, Is.EqualTo(Vector2.zero));
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));
            Assert.That(input.ReadCurrent(Frame(3, pinch), "tracking", true, 400).Hold, Is.True);
            input.ReadCurrent(Frame(4, RouteHand("Right")), "tracking", true, 430);
            input.ReadCurrent(Frame(5, pinch), "tracking", true, 460);
            Assert.That(input.ReadCurrent(Frame(6, pinch), "tracking", true, 610).Hold, Is.False);
        }

        [TestCase("camera_process_exited", true)]
        [TestCase("camera_unavailable", true)]
        [TestCase("tracking", false)]
        public void LiveLossReleasesGestureCarryWhileKeyboardStillWorks(string status, bool focused)
        {
            var input = new RouteGestures();
            JObject pinch = RouteHand("Right", "index");
            input.ReadCurrent(Frame(1, pinch), "tracking", true, 0);
            var ready = Frame(2, pinch);
            Assert.That(input.ReadCurrent(ready, "tracking", true, 150).Hold, Is.True);

            var stopped = input.ReadCurrent(
                status == "tracking" ? ready : null,
                status,
                focused,
                160
            );
            Assert.That(stopped.Hold, Is.False);
            Assert.That(stopped.Move, Is.EqualTo(Vector2.zero));
            Assert.That(input.Turn, Is.EqualTo(Vector2.zero));

            var keyboard = new OperationIntent(Vector2.up, Vector2.right, hold: true);
            var continued = GestureIntents.Combine(keyboard, stopped);
            Assert.That(continued.Hold, Is.True);
            Assert.That(continued.Move, Is.EqualTo(Vector2.up));
            Assert.That(continued.Look, Is.EqualTo(Vector2.right));

            Assert.That(input.ReadCurrent(Frame(3, pinch), "tracking", true, 300).Hold, Is.False);
            input.ReadCurrent(Frame(4, RouteHand("Right")), "tracking", true, 330);
            input.ReadCurrent(Frame(5, pinch), "tracking", true, 350);
            Assert.That(input.ReadCurrent(Frame(6, pinch), "tracking", true, 500).Hold, Is.True);
        }

        [TestCase(.20f, .23f, 0f)]
        [TestCase(.40f, .23f, 0f)]
        [TestCase(.80f, .80f, 2.88f)]
        public void RightFistRejectsSmallImageJitterWhenBothHandsAreClose(
            float left,
            float right,
            float turn
        )
        {
            var input = new RouteGestures();
            var companion = RouteHand("Left", depth: left);
            var fist = RouteHand("Right", "fist", depth: right);
            input.Read(Frame(1, companion, fist), 0);
            input.Read(Frame(2, companion, fist), 80);
            input.Read(Frame(3, companion, RouteHand("Right", "fist", .497f, right)), 110);
            Assert.That(input.Turn.x, Is.EqualTo(turn).Within(.02f));
            input.Read(Frame(4, companion, RouteHand("Right", "fist", .45f, right)), 140);
            Assert.That(input.Turn.x, Is.InRange(8f, 50f), "A deliberate drag still turns");
            if (turn == 0)
                Assert.That(input.Turn.x, Is.LessThan(15f));
        }

        [Test]
        public void PalmCenterMustBeFiniteAndInFrontOfCamera()
        {
            var hand = RouteHand("Left", depth: 0.9f);
            Assert.That(Frame(1, hand).Hands[0].PalmCenterMeters.Value.z, Is.EqualTo(0.9f));
            hand["palmCenterMeters"]["z"] = -0.5f;
            Assert.Throws<System.FormatException>(() => Frame(2, hand));
        }

        [Test]
        public void CameraPreviewSupportsNoHandsAndClearsOnDisconnectOrTimeout()
        {
            var gate = new ObservationGate("0123456789abcdef0123456789abcdef");
            var message = new JObject
            {
                ["schemaVersion"] = 1,
                ["sessionId"] = "0123456789abcdef0123456789abcdef",
                ["sequence"] = 1,
                ["capturedAtUnixMs"] = 1000,
                ["source"] = "camera",
                ["status"] = "no_hands",
                ["hands"] = new JArray(),
                ["errorCode"] = "",
                ["previewRgb"] = System.Convert.ToBase64String(
                    new byte[HandObservation.PreviewWidth * HandObservation.PreviewHeight * 3]
                ),
            };
            var preview = HandObservation.Parse(
                Encoding.UTF8.GetBytes(message.ToString(Formatting.None) + "\n")
            );
            Assert.That(gate.Accept(preview, 1000, 0), Is.True);
            Assert.That(gate.Current(30), Is.Null);
            Assert.That(gate.Preview(30), Is.SameAs(preview));
            Assert.That(gate.Preview(251), Is.Null);
            gate.Clear("disconnected");
            Assert.That(gate.Preview(252), Is.Null);
            message["previewRgb"] = "AAAA";
            Assert.Throws<System.FormatException>(() =>
                HandObservation.Parse(
                    Encoding.UTF8.GetBytes(message.ToString(Formatting.None) + "\n")
                )
            );
        }

        [Test]
        public void CalibrationRequiresNewSamplesAndUsesTheComfortableCenter()
        {
            var input = new GestureIntents();
            input.Calibration.Begin(0);
            JObject palm = Hand("Right", "Open_Palm", 0.7f, 0.3f);
            for (int i = 0; i <= 16; i++)
                Assert.That(input.Read(Frame(1, palm), i * 50).Confirm, Is.False);
            Assert.That(input.Calibration.Collecting, Is.True);
            for (int i = 1; i <= 16; i++)
                input.Read(Frame(i + 1, palm), 800 + i * 50);
            Assert.That(input.Calibration.Collecting, Is.False);
            Assert.That(
                Vector2.Distance(input.Calibration.Center("Right"), new Vector2(0.7f, 0.3f)),
                Is.LessThan(0.001f)
            );
            JObject move = Hand("Right", "Victory", 0.7f, 0.3f);
            input.Read(Frame(20, move), 1700);
            Assert.That(input.Read(Frame(21, move), 1900).Move.magnitude, Is.LessThan(0.001f));
            move["landmarks"][9]["x"] = 0.55;
            Assert.That(input.Read(Frame(22, move), 1950).Move.x, Is.GreaterThan(0.4f));
        }

        [Test]
        public void CalibrationLossJitterAndTimeoutDoNotReplaceThePriorCenter()
        {
            var calibration = new GestureCalibration();
            calibration.Begin(0);
            for (int i = 0; i < 15; i++)
                calibration.Feed(
                    Frame(i + 1, Hand("Left", "Open_Palm", i % 2 == 0 ? 0.3f : 0.7f)),
                    i * 100
                );
            Assert.That(calibration.Collecting, Is.True);
            calibration.Feed(null, 1600);
            calibration.Feed(null, 12001);
            Assert.That(calibration.Collecting, Is.False);
            Assert.That(calibration.Center("Left"), Is.EqualTo(Vector2.one * 0.5f));
        }

        [Test]
        public void WavePreviewsOnceAndCannotAlsoConfirmUntilTheHandIsReleased()
        {
            var input = new GestureIntents();
            input.Read(Frame(1, Hand("Right", "Open_Palm", 0.65f)), 0);
            OperationIntent wave = input.Read(Frame(2, Hand("Right", "Open_Palm", 0.4f)), 200);
            Assert.That(wave.StageStep, Is.EqualTo(1));
            Assert.That(wave.Confirm, Is.False);
            OperationIntent held = input.Read(Frame(3, Hand("Right", "Open_Palm", 0.4f)), 700);
            Assert.That(held.StageStep, Is.Zero);
            Assert.That(held.Confirm, Is.False);
            input.Read(null, 701);
            input.Read(Frame(4, Hand("Right", "Open_Palm")), 702);
            Assert.That(input.Read(Frame(5, Hand("Right", "Open_Palm")), 1052).Confirm, Is.True);
        }

        [Test]
        public void TwoPalmsChangeViewWithoutConfirmingAndStopOnLoss()
        {
            var input = new GestureIntents();
            HandObservation start = Frame(
                1,
                Hand("Left", "Open_Palm", 0.3f),
                Hand("Right", "Open_Palm", 0.7f)
            );
            input.Read(start, 0);
            input.Read(start, 200);
            HandObservation wider = Frame(
                2,
                Hand("Left", "Open_Palm", 0.2f),
                Hand("Right", "Open_Palm", 0.8f)
            );
            OperationIntent spread = input.Read(wider, 400);
            Assert.That(spread.ViewChange, Is.GreaterThan(0));
            Assert.That(spread.Confirm, Is.False);
            Assert.That(input.Read(wider, 800).ViewChange, Is.Zero);
            Assert.That(input.Read(null, 801).ViewChange, Is.Zero);
        }

        [Test]
        public void WristTurnRequiresTheThumbPoseAndNeutralRearming()
        {
            var input = new GestureIntents();
            JObject thumb = Hand("Right", "Thumb_Up");
            input.Read(Frame(1, thumb), 0);
            JObject turned = (JObject)thumb.DeepClone();
            turned["landmarks"][5]["y"] = 0.6;
            turned["landmarks"][17]["y"] = 0.4;
            Assert.That(input.Read(Frame(2, turned), 200).GravityStep, Is.EqualTo(1));
            Assert.That(input.Read(Frame(3, turned), 500).GravityStep, Is.Zero);
            input.Read(Frame(4, thumb), 550);
            Assert.That(input.Read(Frame(5, turned), 600).GravityStep, Is.EqualTo(1));
        }

        [Test]
        public void SeparateHandsCanMoveAndLookAndLeftPinchIsNotMaskedByRightMovement()
        {
            var input = new GestureIntents();
            JObject move = Hand("Right", "Victory", 0.25f);
            JObject look = Hand("Left", "Pointing_Up", 0.2f);
            input.Read(Frame(1, move, look), 0);
            OperationIntent both = input.Read(Frame(2, move, look), 200);
            Assert.That(both.Move.x, Is.GreaterThan(0.5f));
            Assert.That(both.Look.x, Is.GreaterThan(0.5f));
            JObject pinch = Hand("Left", "None");
            pinch["landmarks"][8]["x"] = pinch["landmarks"][4]["x"].DeepClone();
            input.Read(Frame(3, move, pinch), 201);
            Assert.That(input.Read(Frame(4, move, pinch), 321).Hold, Is.True);
        }

        [Test]
        public void InvalidPalmGeometryRequiresNewWristAndSpreadBaselines()
        {
            var input = new GestureIntents();
            input.Read(Frame(1, Hand("Right", "Thumb_Up")), 0);
            JObject invalid = Hand("Right", "Thumb_Up");
            invalid["landmarks"][5]["x"] = 0.5;
            invalid["landmarks"][17]["x"] = 0.5;
            input.Read(Frame(2, invalid), 300);
            JObject turned = Hand("Right", "Thumb_Up");
            turned["landmarks"][5]["y"] = 0.6;
            turned["landmarks"][17]["y"] = 0.4;
            Assert.That(input.Read(Frame(3, turned), 500).GravityStep, Is.Zero);
            var motion = new GestureMotion();
            motion.Read(
                Frame(4, Hand("Left", "Open_Palm", 0.3f), Hand("Right", "Open_Palm", 0.7f)),
                0
            );
            JObject left = Hand("Left", "Open_Palm", 0.3f),
                right = Hand("Right", "Open_Palm", 0.7f);
            foreach (JObject hand in new[] { left, right })
            {
                hand["landmarks"][5]["x"] = hand["landmarks"][9]["x"].DeepClone();
                hand["landmarks"][17]["x"] = hand["landmarks"][9]["x"].DeepClone();
            }
            motion.Read(Frame(5, left, right), 300);
            Assert.That(
                motion
                    .Read(
                        Frame(6, Hand("Left", "Open_Palm", 0.1f), Hand("Right", "Open_Palm", 0.9f)),
                        500
                    )
                    .ViewChange,
                Is.Zero
            );
        }

        [Test]
        public void DiagnosticRequestsRejectConflictsAndNeverSucceedAtAnIncompleteDeadline()
        {
            Assert.That(new DiagnosticRequest(true, true, false).Failure, Is.Not.Empty);
            Assert.That(new DiagnosticRequest(false, true, true).Failure, Is.Not.Empty);
            Assert.That(new DiagnosticRequest(false, true, false).DeadlineExitCode, Is.EqualTo(1));
            Assert.That(new DiagnosticRequest(true, false, true).DeadlineExitCode, Is.EqualTo(1));
            Assert.That(new DiagnosticRequest(false, false, true).DeadlineExitCode, Is.Zero);
        }

        [Test]
        public void CameraLifecycleCanCloseDuringRestartWithoutStartingAnUnownedProcess()
        {
            using var camera = new CameraSupervisor();
            camera.Start("missing-camera-program-directory", false);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            string status;
            do
            {
                camera.Current(out status);
                if (status != "camera_restarting")
                    break;
                Thread.Sleep(1);
            } while (timer.ElapsedMilliseconds < 2000);
            Assert.That(status, Is.EqualTo("camera_program_missing"));
            camera.Start("missing-camera-program-directory", false);
            camera.Dispose();
            Assert.That(camera.Current(out _), Is.Null);
            Assert.That(camera.Starts, Is.Zero);
            Assert.That(camera.AcceptedFrames, Is.Zero);
            Assert.That(camera.Failure, Is.Not.EqualTo("camera_cleanup_failed"));
        }

        [Test]
        public void FistCancelsEveryActionIncludingKeyboardAndCalibration()
        {
            var input = new GestureIntents();
            input.Calibration.Begin(0);
            OperationIntent fist = input.Read(Frame(1, Hand("Left", "Closed_Fist")), 1);
            OperationIntent result = GestureIntents.Combine(
                new OperationIntent(
                    Vector2.one,
                    Vector2.one,
                    confirm: true,
                    hold: true,
                    stageStep: 1,
                    gravityStep: 1,
                    viewChange: 1
                ),
                fist
            );
            Assert.That(result.Cancel, Is.True);
            Assert.That(result.StageStep + result.GravityStep + result.ViewChange, Is.Zero);
            Assert.That(result.Confirm || result.Hold || input.Calibration.Collecting, Is.False);
        }
    }
}
