using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Hyperway.Input
{
    /// <summary>Session-local neutral points in unmirrored image coordinates, never world metres.</summary>
    public sealed class GestureCalibration
    {
        private readonly Dictionary<string, Vector2> _centers = new Dictionary<string, Vector2>();
        private string _hand;
        private Vector2 _anchor;
        private Vector2 _sum;
        private int _samples;
        private long _sequence = -1;
        private double _since;
        private double _started;
        public bool Collecting { get; private set; }
        public string Status { get; private set; } = "使用默认中心；C 开始本次运行校准";

        public Vector2 Center(string hand) =>
            _centers.TryGetValue(hand, out Vector2 center) ? center : Vector2.one * 0.5f;

        public void Begin(double nowMs)
        {
            Collecting = true;
            _started = nowMs;
            ClearSamples();
            Status = "校准中：在舒适中心保持单手张掌 0.8 秒；握拳取消";
        }

        public void Cancel()
        {
            if (Collecting)
                Status = "校准已取消，保留原中心；C 重试";
            Collecting = false;
            ClearSamples();
        }

        private void ClearSamples()
        {
            _hand = null;
            _samples = 0;
            _sum = Vector2.zero;
            _sequence = -1;
        }

        public void Feed(HandObservation observation, double nowMs)
        {
            if (!Collecting)
                return;
            if (nowMs - _started > 12000)
            {
                Cancel();
                Status = "校准超时，保留原中心；C 重试";
                return;
            }
            ObservedHand hand =
                observation?.Hands.Count == 1
                    ? observation.Hands.FirstOrDefault(item =>
                        item.Gesture == "Open_Palm"
                        && item.GestureScore >= 0.7
                        && item.HandednessScore >= 0.5
                    )
                    : null;
            if (hand == null)
            {
                ClearSamples();
                return;
            }
            Vector2 point = hand.Landmarks[9];
            if (_hand != hand.Handedness || Vector2.Distance(_anchor, point) > 0.035f)
            {
                ClearSamples();
                _hand = hand.Handedness;
                _anchor = point;
                _since = nowMs;
            }
            if (observation.Sequence != _sequence)
            {
                _sequence = observation.Sequence;
                _sum += point;
                _samples++;
            }
            if (nowMs - _since >= 800 && _samples >= 12)
            {
                _centers[_hand] = _sum / _samples;
                Status = $"已校准 {_hand} 的舒适中心（仅本次运行）；另一只手可再次按 C";
                Collecting = false;
                ClearSamples();
            }
        }
    }
}
