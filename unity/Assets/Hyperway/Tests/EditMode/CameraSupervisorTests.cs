using System;
using System.Threading;
using Hyperway.Input;
using NUnit.Framework;

namespace Hyperway.Tests
{
    public class CameraSupervisorTests
    {
        private sealed class FakeSession : ICameraSession
        {
            public ManualResetEventSlim Started,
                Release;
            public bool FailCleanup;
            public string Status = "";
            public long TailFrames;
            public int Starts { get; private set; }
            public long AcceptedFrames { get; private set; }
            public long TrackingFrames => 0;
            public int MaxHands => 0;
            public string Failure { get; private set; } = "";
            public ObservationReceiver Receiver => null;

            public void Start(string directory, bool editor)
            {
                Starts++;
                Started?.Set();
                if (Release != null && !Release.Wait(2000))
                    throw new TimeoutException("Test worker release missing");
            }

            public void Dispose()
            {
                AcceptedFrames += TailFrames;
                TailFrames = 0;
                if (FailCleanup)
                    Failure = "camera_cleanup_failed";
            }

            public HandObservation Current(out string status)
            {
                status = Status;
                return null;
            }

            public void TerminateOwnedProcessForDiagnostic() { }
        }

        private static void Poll(CameraSupervisor camera)
        {
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            do
            {
                camera.Current(out string status);
                if (status != "camera_restarting")
                    return;
                Thread.Sleep(1);
            } while (deadline.ElapsedMilliseconds < 2000);
            Assert.Fail("Camera worker did not complete");
        }

        [Test]
        public void ClosingDuringNewStartPreservesCleanupFailureAndStarts()
        {
            using var started = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var fake = new FakeSession
            {
                Started = started,
                Release = release,
                FailCleanup = true,
                TailFrames = 7,
            };
            using var camera = new CameraSupervisor(() => fake);
            camera.Start("unused", false);
            Assert.That(started.Wait(2000), Is.True);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(20);
                release.Set();
            });
            camera.Dispose();
            Assert.That(camera.Failure, Is.EqualTo("camera_cleanup_failed"));
            Assert.That(camera.Starts, Is.EqualTo(1));
            Assert.That(camera.AcceptedFrames, Is.EqualTo(7));
        }

        [Test]
        public void RecognizerPacketFailureRestartsOnceAndManualRetryRearmsIt()
        {
            const string packetError = "recognizer_packet_ownership";
            var sessions = new[]
            {
                new FakeSession { TailFrames = 7 },
                new FakeSession(),
                new FakeSession(),
                new FakeSession(),
            };
            int started = 0;
            using var camera = new CameraSupervisor(() => sessions[started++]);
            camera.Start("unused", false);
            Poll(camera);

            sessions[0].Status = packetError;
            Assert.That(camera.Current(out string status), Is.Null);
            Assert.That(status, Is.EqualTo("camera_restarting"));
            Poll(camera);
            Assert.That(camera.Starts, Is.EqualTo(2));
            Assert.That(camera.AcceptedFrames, Is.EqualTo(7));

            sessions[1].Status = packetError;
            Assert.That(camera.Current(out status), Is.Null);
            Assert.That(status, Is.EqualTo("recognizer_failed"));
            Assert.That(camera.Starts, Is.EqualTo(2));

            camera.Start("unused", false);
            Poll(camera);
            sessions[2].Status = packetError;
            camera.Current(out status);
            Assert.That(status, Is.EqualTo("camera_restarting"));
            Poll(camera);
            Assert.That(camera.Starts, Is.EqualTo(4));
        }

        [Test]
        public void OldTailFramesAreExcludedFromNewSessionEvidence()
        {
            var old = new FakeSession { TailFrames = 20 };
            var next = new FakeSession();
            int count = 0;
            using var camera = new CameraSupervisor(() => count++ == 0 ? old : next);
            camera.Start("unused", false);
            Poll(camera);
            camera.Start("unused", false);
            Poll(camera);
            Assert.That(camera.AcceptedFrames, Is.EqualTo(20));
            Assert.That(camera.CurrentSessionFrames, Is.Zero);
            Assert.That(camera.Starts, Is.EqualTo(2));
        }
    }
}
