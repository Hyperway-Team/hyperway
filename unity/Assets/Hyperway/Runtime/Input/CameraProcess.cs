using System;
using System.Diagnostics;
using System.IO;

namespace Hyperway.Input
{
    public interface ICameraSession : IDisposable
    {
        ObservationReceiver Receiver { get; }
        string Failure { get; }
        int Starts { get; }
        long AcceptedFrames { get; }
        long TrackingFrames { get; }
        int MaxHands { get; }
        void Start(string directory, bool editor);
        HandObservation Current(out string status);
        void TerminateOwnedProcessForDiagnostic();
    }

    public sealed class CameraProcess : ICameraSession
    {
        internal const string RestartableFailure = "recognizer_packet_ownership";
        private readonly bool _preview;
        private Process _process;
        private long _accepted;
        private long _tracking;
        private int _maxHands;
        public int Starts { get; private set; }
        public long AcceptedFrames => _accepted + (Receiver?.AcceptedFrames ?? 0);
        public long TrackingFrames => _tracking + (Receiver?.TrackingFrames ?? 0);
        public int MaxHands => Math.Max(_maxHands, Receiver?.MaxHands ?? 0);
        public ObservationReceiver Receiver { get; private set; }
        public string Failure { get; private set; } = "not_started";

        public CameraProcess(bool preview = false) => _preview = preview;

        private static string Quote(string path)
        {
            if (path.Contains("\""))
                throw new ArgumentException("Invalid executable path");
            return "\"" + path.TrimEnd('\\') + "\"";
        }

        public void Start(string applicationDirectory, bool editor)
        {
            Dispose();
            if (Failure == "camera_cleanup_failed")
                return;
            string executable = Path.Combine(
                applicationDirectory,
                "Gesture",
                "HyperwayGesture.exe"
            );
            string prefix = "";
            string workingDirectory = applicationDirectory;
            if (editor)
            {
                executable = Environment.GetEnvironmentVariable("HYPERWAY_GESTURE_PYTHON");
                string model = Environment.GetEnvironmentVariable("HYPERWAY_GESTURE_MODEL");
                if (string.IsNullOrWhiteSpace(executable) || string.IsNullOrWhiteSpace(model))
                {
                    Failure = "editor_camera_not_configured";
                    return;
                }
                prefix = "-m gesture --model " + Quote(model) + " ";
            }
            if (!File.Exists(executable))
            {
                Failure = "camera_program_missing";
                return;
            }
            Receiver = new ObservationReceiver();
            try
            {
                _process = Process.Start(
                    new ProcessStartInfo
                    {
                        FileName = executable,
                        Arguments =
                            prefix
                            + "--port "
                            + Receiver.Port
                            + " --session "
                            + Receiver.SessionId
                            + (_preview ? " --preview" : ""),
                        WorkingDirectory = workingDirectory,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    }
                );
                Failure = _process == null ? "camera_start_failed" : "";
                if (_process != null)
                    Starts++;
            }
            catch (Exception error)
                when (error is IOException
                    || error is System.ComponentModel.Win32Exception
                    || error is InvalidOperationException
                )
            {
                Failure = "camera_start_failed";
            }
            if (Failure != "")
                Dispose();
        }

        public HandObservation Current(out string status)
        {
            if (_process == null || Receiver == null)
            {
                status = Failure;
                return null;
            }
            if (_process.HasExited)
            {
                status = _process.ExitCode switch
                {
                    4 => "camera_unavailable",
                    5 => "recognizer_failed",
                    6 => RestartableFailure,
                    _ => "camera_process_exited",
                };
                return null;
            }
            return Receiver.Current(out status);
        }

        public void Dispose()
        {
            try
            {
                Receiver?.Dispose();
            }
            catch (TimeoutException)
            {
                Failure = "camera_cleanup_failed";
            }
            finally
            {
                if (Receiver != null)
                {
                    _accepted += Receiver.AcceptedFrames;
                    _tracking += Receiver.TrackingFrames;
                    _maxHands = Math.Max(_maxHands, Receiver.MaxHands);
                }
                Receiver = null;
                if (_process != null)
                {
                    try
                    {
                        // TCP shutdown lets capture close normally; terminate only a stalled owned process.
                        if (!_process.HasExited && !_process.WaitForExit(2500))
                        {
                            _process.Kill();
                            if (!_process.WaitForExit(2000))
                                Failure = "camera_cleanup_failed";
                        }
                    }
                    catch (Exception error)
                        when (error is System.ComponentModel.Win32Exception
                            || error is InvalidOperationException
                            || error is NotSupportedException
                        )
                    {
                        Failure = "camera_cleanup_failed";
                    }
                    finally
                    {
                        _process.Dispose();
                        _process = null;
                    }
                }
            }
        }

        public void TerminateOwnedProcessForDiagnostic()
        {
            if (_process != null && !_process.HasExited)
                _process.Kill();
        }
    }
}
