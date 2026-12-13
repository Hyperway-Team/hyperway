using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Newtonsoft.Json;

namespace Hyperway.Input
{
    /// <summary>Single peer, bounded frames and a latest observation; never queues world actions.</summary>
    public sealed class ObservationReceiver : IDisposable
    {
        private readonly object _sync = new object();
        private readonly TcpListener _listener;
        private readonly Thread _worker;
        private readonly ObservationGate _gate;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private TcpClient _client;
        private bool _disposed;
        private long _acceptedFrames;
        private long _trackingFrames;
        private int _maxHands;
        private string _failure = "";
        public long AcceptedFrames
        {
            get
            {
                lock (_sync)
                    return _acceptedFrames;
            }
        }
        public long TrackingFrames
        {
            get
            {
                lock (_sync)
                    return _trackingFrames;
            }
        }
        public int MaxHands
        {
            get
            {
                lock (_sync)
                    return _maxHands;
            }
        }
        public string Failure
        {
            get
            {
                lock (_sync)
                    return _failure;
            }
        }
        public int Port { get; }
        public string SessionId { get; } = Guid.NewGuid().ToString("N");

        public ObservationReceiver()
        {
            _gate = new ObservationGate(SessionId);
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start(1);
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _worker = new Thread(Receive) { IsBackground = true, Name = "Gesture observations" };
            _worker.Start();
        }

        public HandObservation Current(out string status)
        {
            lock (_sync)
            {
                HandObservation observation = _gate.Current(_clock.Elapsed.TotalMilliseconds);
                status = _gate.Status;
                return observation;
            }
        }

        public HandObservation Preview()
        {
            lock (_sync)
                return _gate.Preview(_clock.Elapsed.TotalMilliseconds);
        }

        private void Receive()
        {
            try
            {
                TcpClient accepted = _listener.AcceptTcpClient();
                lock (_sync)
                {
                    if (_disposed)
                    {
                        accepted.Dispose();
                        return;
                    }
                    _client = accepted;
                }
                using (accepted)
                using (NetworkStream stream = accepted.GetStream())
                using (var frame = new MemoryStream())
                {
                    var buffer = new byte[8192];
                    int count;
                    while ((count = stream.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        int offset = 0;
                        while (offset < count)
                        {
                            int newline = Array.IndexOf(buffer, (byte)10, offset, count - offset);
                            int end = newline >= 0 ? newline + 1 : count;
                            if (frame.Length + end - offset > HandObservation.MaxFrameBytes)
                                throw new FormatException("Frame limit");
                            frame.Write(buffer, offset, end - offset);
                            offset = end;
                            if (newline < 0)
                                continue;
                            AcceptFrame(frame.ToArray());
                            frame.SetLength(0);
                        }
                    }
                    if (frame.Length != 0)
                        throw new FormatException("Truncated frame");
                }
            }
            catch (Exception error)
                when (error is IOException
                    || error is SocketException
                    || error is ObjectDisposedException
                    || error is FormatException
                )
            {
                // Invalid peers and disposal both terminate this session. Restart creates a new one.
                lock (_sync)
                    if (!_disposed)
                        _failure = error.GetType().Name;
            }
            finally
            {
                lock (_sync)
                    _gate.Clear("disconnected");
                _listener.Stop();
            }
        }

        private void AcceptFrame(byte[] bytes)
        {
            HandObservation observation;
            try
            {
                observation = HandObservation.Parse(bytes);
            }
            catch (Exception error)
                when (error is FormatException
                    || error is JsonException
                    || error is ArgumentException
                    || error is InvalidOperationException
                    || error is InvalidCastException
                    || error is OverflowException
                )
            {
                // We already have the newline. Drop this frame and resume at the next boundary.
                lock (_sync)
                {
                    _failure = error.GetType().Name;
                    _gate.Clear("invalid_observation");
                }
                return;
            }
            if (observation.SessionId != SessionId || observation.Source != "camera")
                throw new FormatException("Unexpected observation peer");
            lock (_sync)
            {
                if (
                    !_gate.Accept(
                        observation,
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        _clock.Elapsed.TotalMilliseconds
                    )
                )
                    return;
                _failure = "";
                _acceptedFrames++;
                if (observation.Status == "tracking")
                    _trackingFrames++;
                _maxHands = Math.Max(_maxHands, observation.Hands.Count);
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                    return;
                _disposed = true;
                _gate.Clear("stopping");
                _client?.Close();
                _listener.Stop();
            }
            if (!_worker.Join(2000))
                throw new TimeoutException("Gesture receive worker did not stop");
        }
    }
}
