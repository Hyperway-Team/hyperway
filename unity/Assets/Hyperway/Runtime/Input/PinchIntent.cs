using System;
using System.Linq;
using UnityEngine;

namespace Hyperway.Input
{
    /// <summary>Provisional 2D thumb/index ratio, hysteresis and dwell; not a classifier probability.</summary>
    public sealed class PinchIntent
    {
        private string _hand;
        private double _since = double.NaN;
        private bool _holding;
        internal string Hand => _hand;

        public bool Read(HandObservation observation, double nowMs)
        {
            ObservedHand hand = observation?.Hands.FirstOrDefault(item => item.Handedness == _hand);
            if (_hand == null)
                hand = observation
                    ?.Hands.Where(item =>
                        item.HandednessScore >= 0.5
                        && (item.Gesture == "None" || item.Gesture == "Unknown")
                        && Vector2.Distance(item.Landmarks[5], item.Landmarks[17]) >= 0.04f
                        && Vector2.Distance(item.Landmarks[4], item.Landmarks[8])
                            <= Vector2.Distance(item.Landmarks[5], item.Landmarks[17]) * 0.28f
                    )
                    .OrderByDescending(item => item.Handedness == "Right")
                    .FirstOrDefault();
            if (
                hand == null
                || hand.HandednessScore < 0.5
                || (hand.Gesture != "None" && hand.Gesture != "Unknown")
            )
            {
                Reset();
                return false;
            }
            float span = Vector2.Distance(hand.Landmarks[5], hand.Landmarks[17]);
            if (span < 0.04f)
            {
                Reset();
                return false;
            }
            float ratio = Vector2.Distance(hand.Landmarks[4], hand.Landmarks[8]) / span;
            if (_holding && ratio < 0.42f)
                return true;
            if (ratio > 0.28f)
            {
                Reset();
                return false;
            }
            if (_hand != hand.Handedness || double.IsNaN(_since))
            {
                _hand = hand.Handedness;
                _since = nowMs;
            }
            _holding = nowMs - _since >= 120;
            return _holding;
        }

        internal static bool IsReleased(ObservedHand hand)
        {
            float span = Vector2.Distance(hand.Landmarks[5], hand.Landmarks[17]);
            return hand.HandednessScore >= 0.5
                && span >= 0.04f
                && Vector2.Distance(hand.Landmarks[4], hand.Landmarks[8]) >= 0.42f * span;
        }

        public void Reset()
        {
            _hand = null;
            _since = double.NaN;
            _holding = false;
        }
    }
}
