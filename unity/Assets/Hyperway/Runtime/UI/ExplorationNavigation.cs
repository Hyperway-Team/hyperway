using System;
using System.Collections.Generic;
using Hyperway.Input;
using Hyperway.World;
using UnityEngine;

namespace Hyperway.UI
{
    public static class ExplorationNavigation
    {
        public static Quaternion MapHeading(Vector3 forward, Vector3 up, Vector3 fallback)
        {
            Vector3 heading = Vector3.ProjectOnPlane(forward, up);
            if (heading.sqrMagnitude < 0.001f)
                heading = Vector3.ProjectOnPlane(fallback, up);
            if (heading.sqrMagnitude < 0.001f)
                heading = Vector3.ProjectOnPlane(
                    Mathf.Abs(up.y) < 0.95f ? Vector3.up : Vector3.forward,
                    up
                );
            return Quaternion.LookRotation(heading, up);
        }

        // Orthographic view tilted above the heading plane, with a separate height
        // stem for markers that lie above or below it.
        public static Vector2 ProjectMapOffset(Vector3 headingOffset) =>
            new Vector2(
                (headingOffset.x - headingOffset.z) * .7071f,
                (-headingOffset.x - headingOffset.z) * .396f + headingOffset.y * .8285f
            );

        // Keep only the part of a surveyed line inside the local 3D range.
        public static bool ClipMapSegment(ref Vector3 a, ref Vector3 b, float radius)
        {
            float radiusSquared = radius * radius;
            if (a.sqrMagnitude <= radiusSquared && b.sqrMagnitude <= radiusSquared)
                return true;
            Vector3 span = b - a;
            float lengthSquared = span.sqrMagnitude;
            if (lengthSquared <= 0.000001f)
                return false;
            float middle = -Vector3.Dot(a, span) / lengthSquared;
            float distanceSquared = (a + middle * span).sqrMagnitude;
            if (distanceSquared >= radiusSquared)
                return false;
            float reach = Mathf.Sqrt((radiusSquared - distanceSquared) / lengthSquared);
            float from = Mathf.Max(0, middle - reach);
            float to = Mathf.Min(1, middle + reach);
            if (to <= from)
                return false;
            b = a + to * span;
            a += from * span;
            return true;
        }

        // Only the next entrance in a previously traversed route is returned to the HUD.
        public static PortalEndpoint NextHome(
            NodeId current,
            NodeId origin,
            IReadOnlyList<PortalEndpoint> doors,
            Func<string, bool> walked
        )
        {
            if (current.Equals(origin))
                return null;
            var seen = new HashSet<NodeId> { current };
            var queue = new Queue<(NodeId node, PortalEndpoint first)>();
            queue.Enqueue((current, null));
            while (queue.Count > 0)
            {
                var step = queue.Dequeue();
                foreach (PortalEndpoint door in doors)
                {
                    if (!door.Open || !door.Node.Equals(step.node) || !walked(door.Id))
                        continue;
                    NodeId target = door.Target.Node;
                    if (!seen.Add(target))
                        continue;
                    PortalEndpoint first = step.first ?? door;
                    if (target.Equals(origin))
                        return first;
                    queue.Enqueue((target, first));
                }
            }
            return null;
        }

        // Unit-scale explorer and entrance frames. First align on the source side when
        // the capsule cannot fit; aiming behind the lintel would steer into the wall.
        public static Vector3 ThroughPoint(
            PortalEndpoint door,
            Vector3 player,
            CapsuleCollider capsule
        )
        {
            Transform frame = door.Frame;
            Vector3 at = frame.InverseTransformPoint(player);
            Vector3 axis = capsule.transform.up; // ExplorerMotor creates a Y-axis capsule.
            float radius = capsule.radius;
            float stem = Mathf.Max(0, capsule.height / 2 - radius);
            float Extent(Vector3 tangent) => radius + stem * Mathf.Abs(Vector3.Dot(axis, tangent));

            float x = Mathf.Max(0, door.HalfSize.x - Extent(frame.right) - 0.08f);
            float y = Mathf.Max(0, door.HalfSize.y - Extent(frame.up));
            // Side entrances begin flush with the floor. Preserve the supported capsule
            // height and the portal's contact skin when walking horizontally across it.
            float bottom =
                Vector3.Dot(frame.up, axis) > 0.99f ? -y - 0.015f : -Mathf.Max(0, y - 0.08f);
            Vector3 target = new Vector3(
                Mathf.Clamp(at.x, -x, x),
                Mathf.Clamp(at.y, bottom, Mathf.Max(0, y - 0.08f)),
                -0.5f
            );
            if (Mathf.Abs(target.x - at.x) > 0.005f || Mathf.Abs(target.y - at.y) > 0.005f)
                target.z = Extent(frame.forward) + 0.20f;
            return frame.TransformPoint(target);
        }

        public static string Bearing(Vector3 localDirection)
        {
            if (localDirection.sqrMagnitude < 0.01f)
                return "穿过边框";
            localDirection.Normalize();
            string height =
                localDirection.y > 0.42f ? "抬头"
                : localDirection.y < -0.42f ? "低头"
                : "";
            if (Mathf.Abs(localDirection.y) > 0.90f)
                return height + "推进";
            float angle = Mathf.Atan2(localDirection.x, localDirection.z) * Mathf.Rad2Deg;
            string side =
                Mathf.Abs(angle) > 145 ? "后方"
                : angle < -35 ? "左侧"
                : angle > 35 ? "右侧"
                : "前方";
            return height.Length == 0 ? side : side + " · " + height;
        }
    }

    public enum TutorialStep
    {
        Free,
        Move,
        Look,
    }

    public sealed class ExplorationTutorial
    {
        private Vector3 _previousPosition;
        private Vector3 _previousForward;
        private float _practice;
        private float _practiceUntil;
        private const float PhysicsResponseSeconds = 0.12f;
        public TutorialStep Step { get; private set; }

        public void Begin(Vector3 position, Vector3 forward)
        {
            Step = TutorialStep.Move;
            ResetPose(position, forward);
        }

        public void ResetPose(Vector3 position, Vector3 forward)
        {
            _previousPosition = position;
            _previousForward = forward;
            _practice = 0;
            _practiceUntil = float.NegativeInfinity;
        }

        public void Finish() => Step = TutorialStep.Free;

        // A blocked movement command or a camera packet alone cannot finish practice.
        public bool Observe(
            Vector3 position,
            Vector3 forward,
            bool moving,
            bool looking,
            float now,
            bool enabled = true
        )
        {
            // Pointer pitch changes in Update, yaw in FixedUpdate, with interpolation
            // visible on a later render frame. Attribute only a brief response window.
            if (!enabled)
                _practiceUntil = float.NegativeInfinity;
            else if (
                (Step == TutorialStep.Move && moving) || (Step == TutorialStep.Look && looking)
            )
                _practiceUntil = now + PhysicsResponseSeconds;
            if (now <= _practiceUntil)
            {
                if (Step == TutorialStep.Move)
                    _practice += Vector3.Distance(position, _previousPosition);
                else if (Step == TutorialStep.Look)
                    _practice += Vector3.Angle(forward, _previousForward);
            }
            _previousPosition = position;
            _previousForward = forward;
            if (Step == TutorialStep.Move && _practice >= 0.6f)
            {
                Step = TutorialStep.Look;
                _practice = 0;
                _practiceUntil = float.NegativeInfinity;
            }
            else if (Step == TutorialStep.Look && _practice >= 12f)
            {
                Finish();
                return true;
            }
            return false;
        }
    }

    public enum NavigationAction
    {
        None,
        Return,
        Tutorial,
    }

    public sealed class NavigationPointHold
    {
        private string _session;
        private long _sequence = -1;
        private NavigationAction _candidate;
        private float _started;
        private float _lastFrame;
        private bool _fired;

        public NavigationAction Read(HandObservation observation, float now)
        {
            if (observation == null)
            {
                _candidate = NavigationAction.None;
                return NavigationAction.None;
            }
            if (_session != observation.SessionId || now - _lastFrame >= 0.25f)
                _candidate = NavigationAction.None;
            if (_session == observation.SessionId && _sequence >= observation.Sequence)
                return NavigationAction.None;
            _session = observation.SessionId;
            _sequence = observation.Sequence;
            _lastFrame = now;
            var hand = observation.Hands.Count == 1 ? observation.Hands[0] : null;
            NavigationAction choice =
                RouteGestures.NavigationPoint(observation) != null
                    ? (
                        hand.Handedness == "Left"
                            ? NavigationAction.Return
                            : NavigationAction.Tutorial
                    )
                    : NavigationAction.None;
            if (
                hand?.Gesture == "Open_Palm"
                && hand.GestureScore >= 0.8
                && hand.HandednessScore >= 0.8
            )
                _fired = false;
            if (_candidate != choice)
            {
                _candidate = choice;
                _started = now;
            }
            if (_candidate == NavigationAction.None || _fired || now - _started < 1.2f)
                return NavigationAction.None;
            _fired = true;
            return _candidate;
        }
    }
}
