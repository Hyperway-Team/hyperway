using System;
using System.Linq;
using UnityEngine;

namespace Hyperway.Input
{
    public readonly struct GestureActions
    {
        public bool Confirm { get; }
        public int StageStep { get; }
        public int GravityStep { get; }
        public float ViewChange { get; }

        public GestureActions(
            bool confirm = false,
            int stageStep = 0,
            int gravityStep = 0,
            float viewChange = 0
        )
        {
            Confirm = confirm;
            StageStep = stageStep;
            GravityStep = gravityStep;
            ViewChange = viewChange;
        }
    }

    /// <summary>Exclusive palm, two-palm and thumb-up contexts; thresholds are M0 trial values.</summary>
    public sealed class GestureMotion
    {
        private string _context;
        private double _since;
        private double _stableSince;
        private Vector2 _anchor;
        private Vector2 _stablePoint;
        private bool _fired;
        private float _baseline;
        private float _lastSpan;

        public void Reset() => _context = null;

        public GestureActions Read(HandObservation observation, double nowMs)
        {
            ObservedHand[] hands =
                observation
                    ?.Hands.Where(hand => hand.GestureScore >= 0.7 && hand.HandednessScore >= 0.5)
                    .ToArray()
                ?? Array.Empty<ObservedHand>();
            ObservedHand[] palms = hands
                .Where(hand => hand.Gesture == "Open_Palm")
                .OrderBy(hand => hand.Handedness, StringComparer.Ordinal)
                .ToArray();
            string context =
                palms.Length == 2 ? "spread"
                : palms.Length == 1 ? "palm-" + palms[0].Handedness
                : hands.Length == 1 && hands[0].Gesture == "Thumb_Up"
                    ? "wrist-" + hands[0].Handedness
                : null;
            if (context == null)
            {
                Reset();
                return default;
            }
            bool entered = context != _context;
            if (entered)
            {
                _context = context;
                _since = _stableSince = nowMs;
                _fired = false;
                _anchor = _stablePoint = (palms.Length > 0 ? palms[0] : hands[0]).Landmarks[9];
                _baseline = float.NaN;
                _lastSpan = 0;
            }
            if (context == "spread")
            {
                float scale = (PalmWidth(palms[0]) + PalmWidth(palms[1])) * 0.5f;
                if (scale < 0.04f)
                {
                    Reset();
                    return default;
                }
                float span = Vector2.Distance(palms[0].Landmarks[9], palms[1].Landmarks[9]) / scale;
                if (float.IsNaN(_baseline))
                    _baseline = _lastSpan = span;
                if (nowMs - _since < 200)
                {
                    _lastSpan = span;
                    return default;
                }
                float delta = Mathf.Clamp(span - _lastSpan, -0.4f, 0.4f);
                _lastSpan = span;
                return new GestureActions(viewChange: delta);
            }
            if (context.StartsWith("wrist-", StringComparison.Ordinal))
            {
                ObservedHand hand = hands[0];
                if (PalmWidth(hand) < 0.04f)
                {
                    Reset();
                    return default;
                }
                Vector2 across = hand.Landmarks[5] - hand.Landmarks[17];
                float angle = Mathf.Atan2(across.y, across.x) * Mathf.Rad2Deg;
                if (float.IsNaN(_baseline))
                    _baseline = angle;
                float turn = Mathf.DeltaAngle(_baseline, angle);
                if (Mathf.Abs(turn) < 12)
                    _fired = false;
                if (!_fired && nowMs - _since >= 200 && Mathf.Abs(turn) >= 30)
                {
                    _fired = true;
                    return new GestureActions(gravityStep: turn > 0 ? 1 : -1);
                }
                return default;
            }
            Vector2 current = palms[0].Landmarks[9];
            if (Vector2.Distance(current, _stablePoint) > 0.035f)
            {
                _stablePoint = current;
                _stableSince = nowMs;
            }
            Vector2 displacement = current - _anchor;
            double age = nowMs - _since;
            if (
                !_fired
                && age >= 120
                && age <= 650
                && Mathf.Abs(displacement.x) >= 0.18f
                && Mathf.Abs(displacement.y) < 0.10f
            )
            {
                _fired = true;
                return new GestureActions(stageStep: displacement.x < 0 ? 1 : -1);
            }
            if (!_fired && nowMs - _stableSince >= 350)
            {
                _fired = true;
                return new GestureActions(confirm: true);
            }
            return default;
        }

        private static float PalmWidth(ObservedHand hand) =>
            Vector2.Distance(hand.Landmarks[5], hand.Landmarks[17]);
    }
}
