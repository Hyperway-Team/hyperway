using System;
using System.Threading.Tasks;

namespace Hyperway.Input
{
    /// <summary>Main-thread facade; a detached camera belongs exclusively to the lifecycle worker.</summary>
    public sealed class CameraSupervisor : IDisposable
    {
        private sealed class RestartResult
        {
            public ICameraSession Next;
            public long ExtraFrames,
                ExtraTracking;
            public int MaxHands;
            public int ExtraStarts;
            public string Failure = "";
        }

        private ICameraSession _current;
        private readonly Func<ICameraSession> _create;
        private Task<RestartResult> _pending;
        private volatile bool _closing;
        private string _directory;
        private bool _editor;
        private bool _canRecover;
        private long _frames,
            _tracking;
        private int _maxHands,
            _starts;
        public string Failure { get; private set; } = "not_started";
        public ObservationReceiver Receiver => _current?.Receiver;
        public long AcceptedFrames => _frames + (_current?.AcceptedFrames ?? 0);
        public long TrackingFrames => _tracking + (_current?.TrackingFrames ?? 0);
        public int MaxHands => Math.Max(_maxHands, _current?.MaxHands ?? 0);
        public int Starts => _starts + (_current?.Starts ?? 0);
        public long CurrentSessionFrames => _current?.AcceptedFrames ?? 0;

        // Factories transfer fresh ownership; sessions use only background-safe .NET/OS APIs.
        public CameraSupervisor(Func<ICameraSession> create = null) =>
            _create = create ?? (() => new CameraProcess());

        public void Start(string directory, bool editor)
        {
            Poll();
            if (_closing || _pending != null || Failure == "camera_cleanup_failed")
                return;
            _directory = directory;
            _editor = editor;
            _canRecover = true;
            StartSession();
        }

        private void StartSession()
        {
            string directory = _directory;
            bool editor = _editor;
            ICameraSession old = _current;
            long frames = old?.AcceptedFrames ?? 0,
                tracking = old?.TrackingFrames ?? 0;
            _frames += frames;
            _tracking += tracking;
            _maxHands = Math.Max(_maxHands, old?.MaxHands ?? 0);
            _starts += old?.Starts ?? 0;
            _current = null; // No main-thread reads race the worker's Dispose.
            Failure = "camera_restarting";
            _pending = Task.Run(() =>
            {
                var result = new RestartResult();
                old?.Dispose();
                if (old != null)
                {
                    result.ExtraFrames = old.AcceptedFrames - frames;
                    result.ExtraTracking = old.TrackingFrames - tracking;
                    result.MaxHands = old.MaxHands;
                    if (old.Failure == "camera_cleanup_failed")
                        result.Failure = old.Failure;
                }
                if (_closing || result.Failure != "")
                    return result;
                ICameraSession next =
                    _create() ?? throw new InvalidOperationException("Missing camera session");
                try
                {
                    next.Start(directory, editor);
                    if (_closing)
                    {
                        next.Dispose();
                        result.ExtraFrames += next.AcceptedFrames;
                        result.ExtraTracking += next.TrackingFrames;
                        result.ExtraStarts += next.Starts;
                        result.MaxHands = Math.Max(result.MaxHands, next.MaxHands);
                        if (next.Failure == "camera_cleanup_failed")
                            result.Failure = next.Failure;
                        return result;
                    }
                    result.Next = next;
                    return result;
                }
                catch
                {
                    next.Dispose();
                    throw;
                }
            });
        }

        private void Poll()
        {
            if (_pending == null || !_pending.IsCompleted)
                return;
            try
            {
                RestartResult result = _pending.GetAwaiter().GetResult();
                _frames += result.ExtraFrames;
                _tracking += result.ExtraTracking;
                _maxHands = Math.Max(_maxHands, result.MaxHands);
                _starts += result.ExtraStarts;
                _current = result.Next;
                Failure = result.Failure != "" ? result.Failure : _current?.Failure ?? "stopping";
            }
            catch (Exception)
            {
                Failure = "camera_cleanup_failed";
            }
            finally
            {
                _pending.Dispose();
                _pending = null;
            }
        }

        public HandObservation Current(out string status)
        {
            Poll();
            if (_current == null)
            {
                status = Failure;
                return null;
            }

            HandObservation observation = _current.Current(out status);
            if (status != CameraProcess.RestartableFailure)
                return observation;

            if (_canRecover && !_closing)
            {
                _canRecover = false;
                StartSession();
                status = Failure;
            }
            else
                status = "recognizer_failed";
            return null;
        }

        public void TerminateOwnedProcessForDiagnostic() =>
            _current?.TerminateOwnedProcessForDiagnostic();

        public void Dispose()
        {
            _closing = true;
            if (_pending != null)
            {
                // Only application shutdown waits; every owned stop has bounded I/O/process waits.
                try
                {
                    _pending.GetAwaiter().GetResult();
                }
                catch (Exception)
                {
                    Failure = "camera_cleanup_failed";
                }
                Poll();
            }
            if (_current == null)
                return;
            _current.Dispose();
            _frames += _current.AcceptedFrames;
            _tracking += _current.TrackingFrames;
            _maxHands = Math.Max(_maxHands, _current.MaxHands);
            _starts += _current.Starts;
            if (_current.Failure == "camera_cleanup_failed")
                Failure = _current.Failure;
            _current = null;
        }
    }
}
