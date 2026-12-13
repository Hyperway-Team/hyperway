using UnityEngine;

namespace Hyperway.Input
{
    public enum GripHand
    {
        Left = -1,
        Right = 1,
    }

    /// <summary>Left fist drives travel, right fist drags yaw and pitch, and an index pinch toggles grasp.</summary>
    public sealed class RouteGestures
    {
        private const float TravelDeadZoneMeters = 0.012f;
        private const float FullSpeedMeters = 0.12f;
        private const float TurnStep = 0.0018f;
        private const float FullTurnDistanceMeters = .65f;
        private const float MinimumTurnGain = .20f;
        private const float MaxTurnImageStep = 0.16f;
        private const float YawDegreesPerCameraWidth = 960f;
        private const float PitchDegreesPerCameraHeight = 300f;
        private const string IdleStatus = "张手可停 · 回位后再握拳";

        private enum Pose
        {
            None,
            Fist,
            IndexPinch,
        }

        private sealed class HandStroke
        {
            private const float FistStartScore = 0.70f;
            private const float FistHoldScore = 0.55f;
            private const float PinchStartRatio = ObservedHand.PinchStartRatio;
            private const float PinchHoldRatio = 0.36f;
            private const float OpenRatio = ObservedHand.OpenFingerRatio;
            private Pose _candidate;
            private double _since;
            private bool _weakFist;
            private bool _pinchNeedsOpen;
            public bool TrackingFist => _candidate == Pose.Fist && !_weakFist;
            public Pose Active { get; private set; }
            public bool Open { get; private set; }
            public bool Blocked { get; private set; }

            /// <returns>True only when a new pose becomes active.</returns>
            public bool Read(ObservedHand hand, double nowMs)
            {
                Open = false;
                if (hand == null || hand.HandednessScore < 0.5 || !InFrame(hand.Landmarks[9]))
                {
                    Interrupt();
                    return false;
                }

                // Honor the recognizer's fist classification before testing finger contacts.
                // The thumb can rest on the index finger while making a fist.
                if (hand.Gesture == "Closed_Fist")
                {
                    DiscardPendingPinch();
                    float minimum = Active == Pose.Fist ? FistHoldScore : FistStartScore;
                    if (hand.GestureScore >= minimum)
                    {
                        if (_weakFist)
                        {
                            _since = nowMs;
                            _weakFist = false;
                        }
                        return ReadCandidate(Pose.Fist, nowMs);
                    }
                    if (_candidate == Pose.Fist)
                    {
                        // Suspend immediately. Only this same pose can re-arm without opening.
                        Active = Pose.None;
                        _weakFist = true;
                    }
                    else
                        Interrupt();
                    return false;
                }

                // A classified thumbs-up can also bring the curled index finger near the thumb.
                if (hand.Gesture == "Thumb_Up" && hand.GestureScore >= 0.55)
                {
                    ReserveForCommand();
                    return false;
                }

                var points = hand.Landmarks;
                Vector3 thumb = points[4];
                Vector3 indexTip = points[8];
                Vector3 middleTip = points[12];
                float palm = hand.PalmSpan;
                if (palm < 0.025f || !InFrame(thumb) || !InFrame(indexTip) || !InFrame(middleTip))
                {
                    Interrupt();
                    return false;
                }

                float index = Vector3.Distance(thumb, indexTip) / palm;
                float middle = Vector3.Distance(thumb, middleTip) / palm;
                if (
                    (hand.Gesture == "Open_Palm" && hand.GestureScore >= FistStartScore)
                    || (index >= OpenRatio && middle >= OpenRatio)
                )
                {
                    _candidate = Pose.None;
                    Active = Pose.None;
                    _weakFist = false;
                    Open = true;
                    Blocked = false;
                    _pinchNeedsOpen = false;
                    return false;
                }

                float limit = Active == Pose.IndexPinch ? PinchHoldRatio : PinchStartRatio;
                if (index <= limit && middle >= OpenRatio)
                    return ReadCandidate(Pose.IndexPinch, nowMs);

                DiscardPendingPinch();
                Interrupt();
                if (index <= PinchStartRatio && middle < OpenRatio)
                {
                    // Tip contact while closing either hand disarms pinch until release.
                    // A confirmed fist can still begin unless a previous stroke was interrupted.
                    _pinchNeedsOpen = true;
                }
                return false;
            }

            private void DiscardPendingPinch()
            {
                if (_candidate == Pose.IndexPinch && Active == Pose.None)
                {
                    _candidate = Pose.None;
                    _pinchNeedsOpen = true;
                }
            }

            private bool ReadCandidate(Pose pose, double nowMs)
            {
                if (Blocked || (pose == Pose.IndexPinch && _pinchNeedsOpen))
                    return false;
                if (_candidate == Pose.None)
                {
                    _candidate = pose;
                    _since = nowMs;
                    return false;
                }
                if (_candidate != pose)
                {
                    // Switching directly between fist and pinch is not a new stroke.
                    Interrupt();
                    return false;
                }

                double dwell = pose == Pose.IndexPinch ? 120 : 75;
                if (Active != Pose.None || nowMs - _since < dwell)
                    return false;
                Active = pose;
                return true;
            }

            public void ReserveForCommand()
            {
                Interrupt();
                _pinchNeedsOpen = true;
            }

            public void Interrupt()
            {
                _weakFist = false;
                Blocked |= _candidate != Pose.None;
                _candidate = Pose.None;
                Active = Pose.None;
                Open = false;
            }

            private static bool InFrame(Vector3 point) =>
                point.x >= 0 && point.x <= 1 && point.y >= 0 && point.y <= 1;
        }

        private readonly HandStroke _left = new HandStroke();
        private readonly HandStroke _right = new HandStroke();
        private HandStroke _grabContact;
        private bool _grabbing;
        private HandStroke _primaryStroke;
        public GripHand PrimaryHand => _primaryStroke == _left ? GripHand.Left : GripHand.Right;
        public bool SupportGrip { get; private set; }
        private float _jumpStartHeight;
        private double _jumpStartMs = -1;
        private double _jumpSampleMs;
        private bool _jumpFired;
        private float _speed;
        private float _startDepth;
        private float? _lastDepth;
        private float? _suspectDepth;
        private bool _depthGap;
        private double _lastDepthMs;
        private float? _turnX;
        private float? _turnY;
        private float? _turnDistance;
        private double _lastTurnMs;
        private string _session;
        private long _sequence = -1;
        private string _shelfHand;
        private string _usedShelfHand;
        private double _shelfSince;
        private double _lastShelfSample;
        private double _releaseSince = -1;
        public Vector2 Turn { get; private set; }
        public bool JumpGestureActive => _jumpStartMs >= 0 && _jumpFired;
        public string Status { get; private set; } = IdleStatus;

        public static ObservedHand NavigationPoint(HandObservation observation)
        {
            if (observation == null || observation.Hands.Count != 1)
                return null;
            ObservedHand hand = observation.Hands[0];
            return
                hand.Gesture == "Pointing_Up"
                && hand.GestureScore >= 0.8f
                && hand.HandednessScore >= 0.8f
                ? hand
                : null;
        }

        public OperationIntent ReadCurrent(
            HandObservation observation,
            string status,
            bool focused,
            double nowMs,
            bool withinBookshelfReach = false
        )
        {
            if (focused && status is "no_hands" or "input_timeout")
            {
                Recenter();
                _shelfHand = null;
                _releaseSince = -1;
                Status = _grabbing ? "持握保留 · 主手回到画面后再捏合放下" : IdleStatus;
                return Intent();
            }
            if (!focused || observation == null || status != "tracking")
            {
                Reset();
                return default;
            }
            return Read(observation, nowMs, withinBookshelfReach);
        }

        public OperationIntent Read(
            HandObservation observation,
            double nowMs,
            bool withinBookshelfReach = false
        )
        {
            Turn = Vector2.zero;
            if (observation == null)
            {
                _shelfHand = null;
                Recenter();
                return Intent();
            }

            if (_session != observation.SessionId)
            {
                Reset();
                _session = observation.SessionId;
                _grabContact = null;
                _sequence = -1;
            }
            if (_sequence == observation.Sequence)
                return Intent();
            _sequence = observation.Sequence;

            if (ReadShelfThumb(observation, nowMs, withinBookshelfReach, out var latch))
                return latch;

            ObservedHand navigation = NavigationPoint(observation);
            if (navigation != null)
            {
                Recenter();
                (navigation.Handedness == "Left" ? _left : _right).ReserveForCommand();
                Status = navigation.Handedness == "Left" ? "左食指 · 返程" : "右食指 · 教程";
                return Intent();
            }
            ObservedHand left = null;
            ObservedHand right = null;
            foreach (ObservedHand hand in observation.Hands)
            {
                if (hand.Handedness == "Left")
                    left = hand;
                else
                    right = hand;
            }

            bool leftStarted = _left.Read(left, nowMs);
            bool rightStarted = _right.Read(right, nowMs);
            bool jump = ReadJump(right, nowMs);
            if (_grabContact?.Open == true)
                _grabContact = null;
            HandStroke grab =
                rightStarted
                && _right.Active == Pose.IndexPinch
                && (!_grabbing || _primaryStroke == _right)
                    ? _right
                : leftStarted
                && _left.Active == Pose.IndexPinch
                && (!_grabbing || _primaryStroke == _left)
                    ? _left
                : null;
            bool toggledGrab = grab != null && _grabContact == null;
            if (toggledGrab)
            {
                _grabContact = grab;
                _grabbing = !_grabbing;
                _primaryStroke = _grabbing ? grab : null;
            }

            HandStroke support = _primaryStroke == _left ? _right : _left;
            if (!_grabbing || support.Open || support.Active == Pose.Fist)
                SupportGrip = false;
            else if (support.Active == Pose.IndexPinch)
                SupportGrip = true;

            _speed = ReadMove(left?.PalmCenterMeters, nowMs);
            Turn = ReadTurn(left, right, nowMs);

            string drive =
                _left.Active != Pose.Fist ? null
                : (_depthGap || _suspectDepth.HasValue) ? "左手深度不稳 · 暂停移动"
                : _speed > 0 ? "左手前进"
                : _speed < 0 ? "左手后退"
                : "左手握拳 · 前后拖动";
            string look =
                Turn.x > 0 ? "向右转"
                : Turn.x < 0 ? "向左转"
                : "";
            if (Turn.y > 0)
                look += "抬头";
            else if (Turn.y < 0)
                look += "低头";
            if (look.Length == 0)
                look = "右拳就绪";
            Status =
                toggledGrab ? (_grabbing ? "食指捏合 · 抓取" : "食指捏合 · 放下")
                : jump ? "右掌上抬 · 跳跃"
                : _right.Active == Pose.Fist ? (drive == null ? look : drive + " / " + look)
                : _grabbing
                    ? (
                        SupportGrip
                            ? "双手持握 · 主手再捏合放下"
                            : (
                                PrimaryHand == GripHand.Left
                                    ? "左手持握 · 左手再捏合放下"
                                    : "右手持握 · 右手再捏合放下"
                            )
                    )
                : drive
                    ?? (
                        _left.Blocked || _right.Blocked ? "张手后再握拳或捏食指"
                        : left != null && !_left.Open ? "左拳未启用"
                        : right != null && !_right.Open ? "右拳未启用"
                        : IdleStatus
                    );
            return Intent(jump);
        }

        private bool ReadJump(ObservedHand right, double nowMs)
        {
            if (
                right?.Gesture != "Open_Palm"
                || right.GestureScore < .70f
                || right.HandednessScore < .65f
                || right.Landmarks[9].y is <= .05f or >= .95f
            )
            {
                _jumpStartMs = -1;
                return false;
            }

            // Image Y grows downward. The right palm can lift while the left fist drives travel.
            float height = right.Landmarks[9].y;
            bool fresh = nowMs - _jumpSampleMs < 200;
            _jumpSampleMs = nowMs;
            if (!fresh || _jumpStartMs < 0)
            {
                _jumpStartHeight = height;
                _jumpStartMs = nowMs;
                _jumpFired = false;
                return false;
            }

            float rise = _jumpStartHeight - height;
            if (_jumpFired && rise > .035f)
                return false;
            double elapsed = nowMs - _jumpStartMs;
            if (_jumpFired || elapsed > 420 || rise < -.035f)
            {
                _jumpStartHeight = height;
                _jumpStartMs = nowMs;
                _jumpFired = false;
                return false;
            }
            _jumpFired = elapsed >= 65 && rise >= .11f;
            return _jumpFired;
        }

        private bool ReadShelfThumb(
            HandObservation observation,
            double nowMs,
            bool inReach,
            out OperationIntent intent
        )
        {
            intent = default;
            ObservedHand thumb = null;
            bool onlyRelaxedCompanion = true;
            bool openingUsedHand = false;
            foreach (ObservedHand hand in observation.Hands)
            {
                if (hand.Gesture == "Open_Palm" && hand.GestureScore >= 0.55)
                    openingUsedHand |=
                        hand.Handedness == _usedShelfHand && hand.HandednessScore >= 0.5;
                else if (
                    thumb == null
                    && hand.Gesture == "Thumb_Up"
                    && hand.GestureScore >= (_shelfHand == hand.Handedness ? 0.55 : 0.65)
                    && hand.HandednessScore >= 0.5
                )
                    thumb = hand;
                else
                    onlyRelaxedCompanion = false;
            }

            bool fresh = nowMs - _lastShelfSample < 250;
            _lastShelfSample = nowMs;
            if (!openingUsedHand)
                _releaseSince = -1;
            else if (!fresh || _releaseSince < 0)
                _releaseSince = nowMs;
            else if (nowMs - _releaseSince >= 120)
                _usedShelfHand = null;

            if (!inReach || thumb == null || !onlyRelaxedCompanion)
            {
                _shelfHand = null;
                return false;
            }

            Recenter();
            (thumb.Handedness == "Left" ? _left : _right).ReserveForCommand();
            if (_shelfHand != thumb.Handedness || !fresh)
            {
                _shelfHand = thumb.Handedness;
                _shelfSince = nowMs;
            }
            bool operate = _usedShelfHand == null && nowMs - _shelfSince >= 500;
            if (operate)
                _usedShelfHand = thumb.Handedness;
            Status = _usedShelfHand == null ? "保持竖拇指 · 书架" : "张开刚才的手可再次操作";
            intent = new OperationIntent(
                Vector2.zero,
                Vector2.zero,
                confirm: operate,
                hold: _grabbing
            );
            return true;
        }

        private float ReadMove(Vector3? palmCenter, double nowMs)
        {
            if (!_left.TrackingFist)
            {
                _lastDepth = null;
                _suspectDepth = null;
                _depthGap = false;
                return 0;
            }
            if (!palmCenter.HasValue)
            {
                _depthGap = true;
                _suspectDepth = null;
                return 0;
            }

            float depth = palmCenter.Value.z;
            float step = Mathf.Abs(depth - _lastDepth.GetValueOrDefault(depth));
            if (!_lastDepth.HasValue || (_depthGap && (nowMs - _lastDepthMs > 160 || step > 0.05f)))
                _startDepth = depth;
            else if (
                step > Mathf.Max(0.12f, 0.28f * _lastDepth.Value)
                && (!_suspectDepth.HasValue || Mathf.Abs(depth - _suspectDepth.Value) > 0.05f)
            )
            {
                // Ignore an isolated fit spike. A second nearby fit confirms a fast push or pull.
                _suspectDepth = depth;
                return 0;
            }

            _lastDepth = depth;
            _lastDepthMs = nowMs;
            _depthGap = false;
            _suspectDepth = null;
            float offset = _startDepth - depth;
            return _left.Active == Pose.Fist
                ? Mathf.Sign(offset)
                    * Mathf.InverseLerp(TravelDeadZoneMeters, FullSpeedMeters, Mathf.Abs(offset))
                : 0;
        }

        private Vector2 ReadTurn(ObservedHand left, ObservedHand right, double nowMs)
        {
            if (!_right.TrackingFist)
            {
                _turnX = _turnY = _turnDistance = null;
                return Vector2.zero;
            }
            float? leftDepth = EstimatedTurnDepth(left);
            float? rightDepth = EstimatedTurnDepth(right);
            float measured = leftDepth ?? rightDepth ?? _turnDistance ?? FullTurnDistanceMeters;
            if (leftDepth.HasValue && rightDepth.HasValue)
                measured = Mathf.Min(
                    (leftDepth.Value + rightDepth.Value) * .5f,
                    rightDepth.Value + .10f
                );
            measured = Mathf.Clamp(measured, .16f, FullTurnDistanceMeters);
            float filtered = _turnDistance ?? measured;
            float weight = 1 - Mathf.Exp(-Mathf.Max(0, (float)(nowMs - _lastTurnMs)) / 140f);
            // Reduce gain promptly on approach, and restore it smoothly as hands move back.
            float distance = Mathf.Min(measured, Mathf.Lerp(filtered, measured, weight));
            _turnDistance = distance;
            _lastTurnMs = nowMs;
            float ratio = distance / FullTurnDistanceMeters;
            float gain = Mathf.Max(MinimumTurnGain, ratio * ratio);
            float deadband = Mathf.Lerp(TurnStep, .005f, 1 - gain);
            Vector2 position = right.PalmImageCenter;
            return new Vector2(
                    ReadTurnAxis(position.x, ref _turnX, deadband) * YawDegreesPerCameraWidth,
                    ReadTurnAxis(position.y, ref _turnY, deadband) * PitchDegreesPerCameraHeight
                ) * gain;
        }

        private static float? EstimatedTurnDepth(ObservedHand hand)
        {
            if (hand == null || hand.HandednessScore < .5f)
                return null;
            // An unusually large palm still indicates proximity if the metric fit fails.
            return hand.PalmCenterMeters?.z
                ?? (hand.PalmSpan > .18f ? .073f / hand.PalmSpan : (float?)null);
        }

        private float ReadTurnAxis(float position, ref float? anchor, float deadband)
        {
            float delta = position - anchor.GetValueOrDefault(position);
            if (!anchor.HasValue || Mathf.Abs(delta) > MaxTurnImageStep)
            {
                anchor = position;
                return 0;
            }
            if (_right.Active != Pose.Fist || Mathf.Abs(delta) < deadband)
                return 0;

            anchor = position;
            // Camera X increases to preview-left and image Y increases downward.
            return -delta;
        }

        private OperationIntent Intent(bool jump = false) =>
            new OperationIntent(new Vector2(0, _speed), Vector2.zero, hold: _grabbing, jump: jump);

        public void ConfirmHeldObject(bool held)
        {
            if (!held)
            {
                _grabbing = false;
                SupportGrip = false;
            }
        }

        public void Recenter()
        {
            _left.Interrupt();
            _right.Interrupt();
            _lastDepth = null;
            _depthGap = false;
            _suspectDepth = null;
            _turnX = _turnY = _turnDistance = null;
            _jumpStartMs = -1;
            _speed = 0;
            Turn = Vector2.zero;
            Status = IdleStatus;
        }

        public void Reset()
        {
            Recenter();
            _shelfHand = null;
            _releaseSince = -1;
            _grabbing = false;
            SupportGrip = false;
        }
    }
}
