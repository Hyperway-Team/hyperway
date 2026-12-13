using System;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Hyperway.Input;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Hyperway.Tests
{
    public class InputTests
    {
        private const string Session = "0123456789abcdef0123456789abcdef";

        private static JObject Frame(
            string status = "tracking",
            long sequence = 1,
            string session = Session,
            long captured = 1000
        )
        {
            var points = new JArray();
            for (int i = 0; i < 21; i++)
                points.Add(
                    new JObject
                    {
                        ["x"] = 0.5,
                        ["y"] = 0.4,
                        ["z"] = -0.01,
                    }
                );
            var hand = new JObject
            {
                ["handedness"] = "Right",
                ["handednessScore"] = 0.9,
                ["gesture"] = "Victory",
                ["gestureScore"] = 0.9,
                ["landmarks"] = points,
            };
            return new JObject
            {
                ["schemaVersion"] = 1,
                ["sessionId"] = session,
                ["sequence"] = sequence,
                ["capturedAtUnixMs"] = captured,
                ["source"] = "camera",
                ["status"] = status,
                ["hands"] = status == "tracking" ? new JArray(hand) : new JArray(),
                ["errorCode"] = "",
            };
        }

        private static byte[] Bytes(JObject document) =>
            Encoding.UTF8.GetBytes(document.ToString(Formatting.None) + "\n");

        private static HandObservation Decode(JObject document) =>
            HandObservation.Parse(Bytes(document));

        private static JObject PinchFrame()
        {
            JObject frame = Frame();
            frame["hands"][0]["gesture"] = "None";
            frame["hands"][0]["gestureScore"] = 0;
            foreach (int index in new[] { 4, 8, 5, 17 })
                frame["hands"][0]["landmarks"][index]["y"] = 0.4;
            frame["hands"][0]["landmarks"][5]["x"] = 0.2;
            frame["hands"][0]["landmarks"][17]["x"] = 0.8;
            frame["hands"][0]["landmarks"][4]["x"] = 0.4;
            frame["hands"][0]["landmarks"][8]["x"] = 0.41;
            return frame;
        }

        [Test]
        public void PinchUsesDwellHysteresisAndReleasesOnLossWithoutInventingAScore()
        {
            var input = new GestureIntents();
            JObject pinch = PinchFrame();
            Assert.That(input.Read(Decode(pinch), 0).Hold, Is.False);
            Assert.That(input.Read(Decode(pinch), 119).Hold, Is.False);
            Assert.That(input.Read(Decode(pinch), 120).Hold, Is.True);
            pinch["hands"][0]["landmarks"][8]["x"] = 0.61;
            Assert.That(input.Read(Decode(pinch), 130).Hold, Is.True);
            pinch["hands"][0]["landmarks"][8]["x"] = 0.75;
            Assert.That(input.Read(Decode(pinch), 140).Hold, Is.False);
            pinch = PinchFrame();
            input.Read(Decode(pinch), 150);
            Assert.That(input.Read(Decode(pinch), 270).Hold, Is.True);
            Assert.That(input.Read(null, 271).Hold, Is.False);
            Assert.That(input.Read(Decode(pinch), 272).Hold, Is.False);
        }

        [Test]
        public void FistCancelsBothGestureAndKeyboardCarryAndNewDwellIsRequired()
        {
            var input = new GestureIntents();
            JObject frame = PinchFrame();
            input.Read(Decode(frame), 0);
            Assert.That(input.Read(Decode(frame), 120).Hold, Is.True);
            frame["hands"][0]["gesture"] = "Closed_Fist";
            frame["hands"][0]["gestureScore"] = 0.9;
            OperationIntent fist = input.Read(Decode(frame), 121);
            Assert.That(
                GestureIntents
                    .Combine(
                        new OperationIntent(
                            UnityEngine.Vector2.zero,
                            UnityEngine.Vector2.zero,
                            hold: true
                        ),
                        fist
                    )
                    .Hold,
                Is.False
            );
            Assert.That(input.Read(Decode(PinchFrame()), 122).Hold, Is.False);
        }

        [Test]
        public void FreshObservationExpiresOnMonotonicDeadlineAndNoHandsAdvancesSequence()
        {
            var gate = new ObservationGate(Session);
            Assert.That(gate.Accept(Decode(Frame()), 1000, 10), Is.True);
            Assert.That(gate.Current(259), Is.Not.Null);
            Assert.That(gate.Current(260), Is.Null);
            Assert.That(gate.Accept(Decode(Frame("no_hands", 3)), 1001, 270), Is.True);
            Assert.That(gate.Current(271), Is.Null);
            Assert.That(gate.Accept(Decode(Frame(sequence: 2)), 1001, 272), Is.False);
            Assert.That(gate.Current(273), Is.Null);
            gate.Clear("disconnected");
            gate.Current(10000);
            Assert.That(gate.Status, Is.EqualTo("disconnected"));
        }

        [TestCase("session")]
        [TestCase("stale")]
        [TestCase("future")]
        [TestCase("synthetic")]
        public void InvalidObservationImmediatelyClearsPriorInput(string fault)
        {
            var gate = new ObservationGate(Session);
            Assert.That(gate.Accept(Decode(Frame()), 1000, 0), Is.True);
            JObject bad = Frame(sequence: 2);
            if (fault == "session")
                bad["sessionId"] = new string('a', 32);
            if (fault == "stale")
                bad["capturedAtUnixMs"] = 0;
            if (fault == "future")
                bad["capturedAtUnixMs"] = 1200;
            if (fault == "synthetic")
                bad["source"] = "synthetic";
            Assert.That(gate.Accept(Decode(bad), 1001, 10), Is.False);
            Assert.That(gate.Current(11), Is.Null);
        }

        [Test]
        public void GestureDwellDropoutAndFistPriorityUseTheSameIntentAsKeyboard()
        {
            var intents = new GestureIntents();
            JObject move = Frame();
            move["hands"][0]["landmarks"][9]["x"] = 0.1;
            Assert.That(intents.Read(Decode(move), 0).Move, Is.EqualTo(UnityEngine.Vector2.zero));
            Assert.That(intents.Read(Decode(move), 199).Move, Is.EqualTo(UnityEngine.Vector2.zero));
            Assert.That(intents.Read(Decode(move), 200).Move.x, Is.GreaterThan(0.5f));
            Assert.That(intents.Read(null, 201).Move, Is.EqualTo(UnityEngine.Vector2.zero));
            Assert.That(intents.Read(Decode(move), 202).Move, Is.EqualTo(UnityEngine.Vector2.zero));
            move["hands"][0]["gesture"] = "Closed_Fist";
            OperationIntent fist = intents.Read(Decode(move), 203);
            var keys = new OperationIntent(
                UnityEngine.Vector2.up,
                UnityEngine.Vector2.right,
                confirm: true
            );
            OperationIntent combined = GestureIntents.Combine(keys, fist);
            Assert.That(combined.Cancel, Is.True);
            Assert.That(combined.Move, Is.EqualTo(UnityEngine.Vector2.zero));
            Assert.That(combined.Look, Is.EqualTo(UnityEngine.Vector2.zero));
            Assert.That(combined.Confirm, Is.False);
        }

        [Test]
        public void OpenPalmConfirmsOncePerHoldAndCanRearmAfterRelease()
        {
            var intents = new GestureIntents();
            JObject palm = Frame();
            palm["hands"][0]["gesture"] = "Open_Palm";
            Assert.That(intents.Read(Decode(palm), 0).Confirm, Is.False);
            Assert.That(intents.Read(Decode(palm), 349).Confirm, Is.False);
            Assert.That(intents.Read(Decode(palm), 350).Confirm, Is.True);
            Assert.That(intents.Read(Decode(palm), 2000).Confirm, Is.False);
            intents.Read(null, 2001);
            intents.Read(Decode(palm), 2002);
            Assert.That(intents.Read(Decode(palm), 2352).Confirm, Is.True);
        }

        [Test]
        public void ParserRejectsMissingFieldsDuplicateKeysInvalidNumbersAndTruncation()
        {
            JObject missing = Frame();
            missing.Remove("sequence");
            Assert.Catch(() => Decode(missing));
            JObject boolean = Frame();
            boolean["schemaVersion"] = true;
            Assert.Catch(() => Decode(boolean));
            JObject nan = Frame();
            nan["hands"][0]["gestureScore"] = double.NaN;
            Assert.Catch(() => Decode(nan));
            JObject duplicateHand = Frame();
            ((JArray)duplicateHand["hands"]).Add(duplicateHand["hands"][0].DeepClone());
            Assert.Catch(() => Decode(duplicateHand));
            Assert.Catch(() =>
                HandObservation.Parse(Encoding.UTF8.GetBytes("{\"a\":1,\"a\":2}\n"))
            );
            Assert.Catch(() => HandObservation.Parse(Encoding.UTF8.GetBytes(Frame().ToString())));
            Assert.Catch(() => HandObservation.Parse(new byte[] { 255, 10 }));
            Assert.Catch(() => HandObservation.Parse(new byte[HandObservation.MaxFrameBytes + 1]));
        }

        [TestCase("{\"unused\":NaN,")]
        [TestCase("{\"unused\":1e999,")]
        [TestCase("{unused:1,")]
        [TestCase("{\"unused\":01,")]
        [TestCase("{\"unused\":'text',")]
        [TestCase("{/* comment */")]
        public void ParserRejectsJavaScriptExtensionsEvenInUnknownFields(string prefix)
        {
            string valid = Frame().ToString();
            Assert.Catch(() =>
                HandObservation.Parse(Encoding.UTF8.GetBytes(prefix + valid.Substring(1) + "\n"))
            );
            Assert.Catch(() =>
                HandObservation.Parse(Encoding.UTF8.GetBytes(valid.TrimEnd().TrimEnd('}') + ",}\n"))
            );
        }

        [Test]
        public void ReceiverHandlesFragmentationCoalescenceAndDisconnect()
        {
            using var receiver = new ObservationReceiver();
            using var client = new TcpClient("127.0.0.1", receiver.Port);
            using NetworkStream stream = client.GetStream();
            byte[] first = Bytes(
                Frame(
                    session: receiver.SessionId,
                    captured: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                )
            );
            stream.Write(first, 0, 7);
            Assert.That(receiver.Current(out _), Is.Null);
            stream.Write(first, 7, first.Length - 7);
            Assert.That(SpinWait.SpinUntil(() => receiver.Current(out _) != null, 1000), Is.True);
            byte[] noHands = Bytes(
                Frame(
                    "no_hands",
                    2,
                    receiver.SessionId,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                )
            );
            byte[] last = Bytes(
                Frame(
                    sequence: 3,
                    session: receiver.SessionId,
                    captured: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                )
            );
            var joined = new byte[noHands.Length + last.Length];
            noHands.CopyTo(joined, 0);
            last.CopyTo(joined, noHands.Length);
            stream.Write(joined, 0, joined.Length);
            Assert.That(
                SpinWait.SpinUntil(() => receiver.Current(out _)?.Sequence == 3, 1000),
                Is.True
            );
            client.Close();
            Assert.That(SpinWait.SpinUntil(() => receiver.Current(out _) == null, 1000), Is.True);
        }

        [Test]
        public void ReceiverContinuesAfterBadFrameAndAcceptsFullCameraPreview()
        {
            using var receiver = new ObservationReceiver();
            using var client = new TcpClient("127.0.0.1", receiver.Port);
            using NetworkStream stream = client.GetStream();
            byte[] broken = Encoding.UTF8.GetBytes("{bad}\n");
            stream.Write(broken, 0, broken.Length);
            Assert.That(SpinWait.SpinUntil(() => receiver.Failure != "", 2000), Is.True);
            Assert.That(receiver.Current(out string status), Is.Null);
            Assert.That(status, Is.EqualTo("invalid_observation"));

            var rgb = new byte[HandObservation.PreviewWidth * HandObservation.PreviewHeight * 3];
            new Random(15).NextBytes(rgb);
            var frame = Frame(session: receiver.SessionId);
            frame["previewRgb"] = Convert.ToBase64String(rgb);
            frame["capturedAtUnixMs"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            byte[] valid = Bytes(frame);
            stream.Write(valid, 0, valid.Length);
            Assert.That(SpinWait.SpinUntil(() => receiver.AcceptedFrames == 1, 2000), Is.True);
            Assert.That(receiver.TrackingFrames, Is.EqualTo(1));
            Assert.That(receiver.Preview()?.PreviewRgb, Is.EqualTo(rgb));
            Assert.That(receiver.Failure, Is.Empty);
        }

        [Test]
        public void ReceiverRejectsOversizedUnterminatedPeerAndCanBeDisposedWhileAccepting()
        {
            using var idle = new ObservationReceiver();
            using var receiver = new ObservationReceiver();
            using var client = new TcpClient("127.0.0.1", receiver.Port);
            byte[] bytes = new byte[HandObservation.MaxFrameBytes + 1];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = 32;
            client.GetStream().Write(bytes, 0, bytes.Length);
            Assert.That(
                SpinWait.SpinUntil(
                    () =>
                    {
                        receiver.Current(out string status);
                        return status == "disconnected";
                    },
                    1000
                ),
                Is.True
            );
        }

        [Test]
        public void InvalidSessionEndsConnectionAndFreshReceiverCanRecover()
        {
            using (var rejected = new ObservationReceiver())
            using (var client = new TcpClient("127.0.0.1", rejected.Port))
            {
                byte[] invalid = Bytes(
                    Frame(
                        session: Session,
                        captured: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    )
                );
                byte[] valid = Bytes(
                    Frame(
                        sequence: 2,
                        session: rejected.SessionId,
                        captured: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    )
                );
                var joined = new byte[invalid.Length + valid.Length];
                invalid.CopyTo(joined, 0);
                valid.CopyTo(joined, invalid.Length);
                client.GetStream().Write(joined, 0, joined.Length);
                Assert.That(
                    SpinWait.SpinUntil(
                        () =>
                        {
                            rejected.Current(out string status);
                            return status == "disconnected";
                        },
                        1000
                    ),
                    Is.True
                );
                Assert.That(rejected.Current(out _), Is.Null);
            }
            using var restored = new ObservationReceiver();
            using var restoredClient = new TcpClient("127.0.0.1", restored.Port);
            byte[] fresh = Bytes(
                Frame(
                    session: restored.SessionId,
                    captured: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                )
            );
            restoredClient.GetStream().Write(fresh, 0, fresh.Length);
            Assert.That(SpinWait.SpinUntil(() => restored.Current(out _) != null, 1000), Is.True);
        }
    }
}
