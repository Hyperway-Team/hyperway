using System;
using UnityEngine;

namespace Hyperway.Input
{
    public readonly struct OperationIntent
    {
        public Vector2 Move { get; }
        public Vector2 Look { get; }
        public bool Cancel { get; }
        public bool Confirm { get; }
        public bool Hold { get; }
        public bool Jump { get; }
        public int StageStep { get; }
        public int GravityStep { get; }
        public float ViewChange { get; }

        public OperationIntent(
            Vector2 move,
            Vector2 look,
            bool cancel = false,
            bool confirm = false,
            bool hold = false,
            int stageStep = 0,
            int gravityStep = 0,
            float viewChange = 0,
            bool jump = false
        )
        {
            Move = cancel ? Vector2.zero : Vector2.ClampMagnitude(move, 1);
            Look = cancel ? Vector2.zero : Vector2.ClampMagnitude(look, 1);
            Cancel = cancel;
            Confirm = confirm && !cancel;
            Hold = hold && !cancel;
            Jump = jump && !cancel;
            StageStep = cancel ? 0 : Math.Sign(stageStep);
            GravityStep = cancel ? 0 : Math.Sign(gravityStep);
            ViewChange = cancel ? 0 : Mathf.Clamp(viewChange, -1, 1);
        }
    }

    /// <summary>Provisional M0 thresholds, measured in monotonic milliseconds and image units.</summary>
    public sealed class GestureIntents
    {
        private string _moveHand;
        private string _lookHand;
        private double _moveSince;
        private double _lookSince;
        private readonly PinchIntent _pinch = new PinchIntent();
        private readonly GestureMotion _motion = new GestureMotion();
        public GestureCalibration Calibration { get; } = new GestureCalibration();

        private Vector2 Offset(ObservedHand hand)
        {
            Vector3 palm = hand.Landmarks[9];
            // Unmirrored image X runs opposite a subject moving their hand to the right.
            Vector2 center = Calibration.Center(hand.Handedness);
            var offset = new Vector2(center.x - palm.x, center.y - palm.y);
            offset.x = Mathf.Sign(offset.x) * Mathf.Max(0, Mathf.Abs(offset.x) - 0.05f) / 0.2f;
            offset.y = Mathf.Sign(offset.y) * Mathf.Max(0, Mathf.Abs(offset.y) - 0.05f) / 0.2f;
            return Vector2.ClampMagnitude(offset, 1);
        }

        public OperationIntent Read(HandObservation observation, double nowMs)
        {
            ObservedHand move = null,
                look = null;
            if (observation != null)
            {
                foreach (ObservedHand hand in observation.Hands)
                {
                    if (hand.GestureScore < 0.7 || hand.HandednessScore < 0.5)
                        continue;
                    if (hand.Gesture == "Closed_Fist")
                    {
                        Reset();
                        return new OperationIntent(Vector2.zero, Vector2.zero, cancel: true);
                    }
                    if (hand.Gesture == "Victory")
                        move = hand;
                    if (hand.Gesture == "Pointing_Up")
                        look = hand;
                }
            }
            if (Calibration.Collecting)
            {
                Calibration.Feed(observation, nowMs);
                _motion.Reset();
                return default;
            }
            if (move?.Handedness != _moveHand)
            {
                _moveHand = move?.Handedness;
                _moveSince = nowMs;
            }
            if (look?.Handedness != _lookHand)
            {
                _lookHand = look?.Handedness;
                _lookSince = nowMs;
            }
            GestureActions actions = _motion.Read(observation, nowMs);
            return new OperationIntent(
                move != null && nowMs - _moveSince >= 200 ? Offset(move) : Vector2.zero,
                look != null && nowMs - _lookSince >= 200 ? Offset(look) : Vector2.zero,
                confirm: actions.Confirm,
                hold: _pinch.Read(observation, nowMs),
                stageStep: actions.StageStep,
                gravityStep: actions.GravityStep,
                viewChange: actions.ViewChange
            );
        }

        public void Reset()
        {
            _moveHand = null;
            _lookHand = null;
            _pinch.Reset();
            _motion.Reset();
            Calibration.Cancel();
        }

        public static OperationIntent Combine(OperationIntent keyboard, OperationIntent gesture)
        {
            if (keyboard.Cancel || gesture.Cancel)
                return new OperationIntent(Vector2.zero, Vector2.zero, cancel: true);
            return new OperationIntent(
                keyboard.Move.sqrMagnitude > 0 ? keyboard.Move : gesture.Move,
                keyboard.Look.sqrMagnitude > 0 ? keyboard.Look : gesture.Look,
                confirm: keyboard.Confirm || gesture.Confirm,
                hold: keyboard.Hold || gesture.Hold,
                stageStep: keyboard.StageStep != 0 ? keyboard.StageStep : gesture.StageStep,
                gravityStep: keyboard.GravityStep != 0 ? keyboard.GravityStep : gesture.GravityStep,
                viewChange: keyboard.ViewChange != 0 ? keyboard.ViewChange : gesture.ViewChange,
                jump: keyboard.Jump || gesture.Jump
            );
        }
    }
}
