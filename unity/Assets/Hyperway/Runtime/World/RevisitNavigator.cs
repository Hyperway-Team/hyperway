using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hyperway.Input;
using UnityEngine;

namespace Hyperway.World
{
    public sealed class RevisitNavigator : MonoBehaviour
    {
        private M0Corridor _route;
        private Coroutine _journey;
        private RuntimeWorld World => _route.World;
        private Rigidbody Actor => World.Explorer;
        private InteriorJourney Interior => _route.Journey;
        private NodeId Current => World.Session.CurrentNode;
        private Vector3 Position => Actor.position;
        private string _status;
        private float _statusUntil;
        private Vector3? _localWaypoint;
        private NodeSpace _waypointSpace;
        private bool _legArrived;
        public const int TraversalSeconds = 18;
        private const float TransitionReserveSeconds = 3f;
        private RevisitPoint _target;
        private double _arriveAt;

        private float SecondsLeft => Mathf.Max(0f, (float)(_arriveAt - Time.unscaledTimeAsDouble));

        public bool Active { get; private set; }
        public bool Arrived { get; private set; }
        public string Status =>
            Active
                ? (
                    SecondsLeft > 0f
                        ? $"自动再访　{Mathf.CeilToInt(SecondsLeft)} 秒　·　Esc 停止"
                        : "自动再访　正在通过通路　·　Esc 停止"
                )
            : Time.unscaledTime < _statusUntil ? _status
            : null;
        public Vector3? Waypoint =>
            Active && _localWaypoint.HasValue
                ? _waypointSpace.Frame.TransformPoint(_localWaypoint.Value)
                : (Vector3?)null;

        public void Configure(M0Corridor route)
        {
            _route = route;
            World.ResetPerformed += Cancel;
        }

        public RevisitPoint RecordPosition() =>
            new RevisitPoint(
                Current,
                World.Node(Current).Frame.InverseTransformPoint(Position),
                DateTimeOffset.UtcNow
            );

        public void Navigate(RevisitPoint target)
        {
            Cancel();
            Arrived = false;
            if (!World.TryGetNode(target.Node, out _))
            {
                Finish("此标记所指的时空位置已无法定位。");
                return;
            }
            _target = target;
            _arriveAt = Time.unscaledTimeAsDouble + TraversalSeconds;
            Active = true;
            _journey = StartCoroutine(Travel(target));
        }

        public void Cancel()
        {
            if (!Active)
                return;
            if (_journey != null)
                StopCoroutine(_journey);
            Finish("已停止自动再访。");
        }

        private void Finish(string status, bool arrived = false)
        {
            _journey = null;
            Active = false;
            Arrived = arrived;
            _localWaypoint = null;
            _route.Motor.ClearIntent();
            _route.Motor.Lift = 0;
            _route.Motor.Roll = 0;
            Interior.SetReturnGuide(false);
            _status = status;
            _statusUntil = Time.unscaledTime + 4;
        }

        private IEnumerator Travel(RevisitPoint target)
        {
            // Give the modal which started the route a chance to close before consuming motion.
            yield return null;
            World.Timeline.Pause();
            Interior.Cancel();
            if (FinishIfAtTarget(target))
                yield break;

            if (Interior.InDestination && Current.Place != target.Node.Place)
            {
                NodeId from = Current;
                Interior.Confirm();
                if (Current.Equals(from))
                {
                    Finish("返回回廊的入口受阻。");
                    yield break;
                }
                yield return PauseAtCrossing();
            }

            if (Interior.InBedroom && !target.Node.Equals(InteriorJourney.Bedroom))
            {
                yield return LeaveBedroom();
                if (Interior.InBedroom)
                {
                    Finish("书架通路受阻，已停止再访。");
                    yield break;
                }
            }

            if (Interior.InHistory && target.Node.Equals(InteriorJourney.Bedroom))
            {
                yield return ReturnBedroom();
                if (!Interior.InBedroom)
                {
                    Finish("回卧室的通路受阻，已停止再访。");
                    yield break;
                }
            }

            if (
                (Interior.InHistory && target.Node.Place != "corridor")
                || (Interior.InDestination && Current.Place == target.Node.Place)
            )
            {
                yield return SelectDestination(target.Node);
                if (!Active)
                    yield break;
            }

            if (FinishIfAtTarget(target))
                yield break;

            NodeSpace destination = World.Node(target.Node);
            if (!Current.Equals(target.Node) && !Interior.InHistory)
            {
                Finish("未抵达标记所在的时空节点。");
                yield break;
            }
            if (Interior.InHistory)
            {
                yield return ApproachRecordedCell(destination, target.LocalPosition);
                if (!_legArrived)
                {
                    Finish("记录点方向的回廊受阻，已停止再访。");
                    yield break;
                }
            }

            bool triedAnotherEntrance = false;
            while (true)
            {
                Vector3 goal = destination.Frame.TransformPoint(target.LocalPosition);
                WaypointAt(goal);
                _route.Motor.ClearIntent();
                var solver = new RevisitPath(World);
                List<Vector3> path = null;
                yield return solver.PlanRevisit(Position, goal, points => path = points);

                // A historical change can leave the player on a disconnected floor.
                // Try the site's physical entrance when the recorded spot itself is sound.
                if (
                    !triedAnotherEntrance
                    && Interior.InDestination
                    && (path == null || (path[path.Count - 1] - goal).sqrMagnitude > .36f)
                    && solver.TryStop(goal, .35f, out Vector3 standing)
                    && (standing - goal).sqrMagnitude < .01f
                )
                {
                    NodeId from = Current;
                    Interior.Confirm();
                    if (!Current.Equals(from))
                    {
                        triedAnotherEntrance = true;
                        yield return PauseAtCrossing();
                        yield return SelectDestination(target.Node);
                        if (!Active)
                            yield break;
                        continue;
                    }
                }

                if (path != null)
                {
                    Vector3 stop = destination.Frame.InverseTransformPoint(path[path.Count - 1]);
                    yield return WalkPath(World.Node(Current), path, timedArrival: true);
                    if (_legArrived && Current.Equals(target.Node))
                    {
                        while (Time.unscaledTimeAsDouble < _arriveAt && Current.Equals(target.Node))
                            yield return null;
                        if (!Current.Equals(target.Node))
                        {
                            Finish("已离开记录位置所在的时空节点。");
                            yield break;
                        }
                        bool adjusted = (stop - target.LocalPosition).sqrMagnitude > .12f * .12f;
                        Finish(
                            adjusted
                                ? "原位置无法安全停驻，已到同一时空的附近安全处。"
                                : "已到达记录位置。",
                            true
                        );
                        yield break;
                    }
                }
                Finish("目标附近通路受阻，已停止再访。");
                yield break;
            }
        }

        private bool FinishIfAtTarget(RevisitPoint target)
        {
            if (!Current.Equals(target.Node))
                return false;

            Vector3 goal = World.Node(Current).Frame.TransformPoint(target.LocalPosition);
            if ((goal - Position).sqrMagnitude >= .19f * .19f)
                return false;

            Finish("已在记录位置附近。", true);
            return true;
        }

        private IEnumerator SelectDestination(NodeId target)
        {
            if (Interior.InHistory)
            {
                yield return EnterSite(Array.IndexOf(HistoryJunction.Places, target.Place));
                if (!Interior.InDestination || Current.Place != target.Place)
                {
                    Finish("前往此地的历史交界受阻。");
                    yield break;
                }
            }

            int targetOrder = World.Node(target).StageOrder;
            while (!Current.Equals(target))
            {
                int direction = Math.Sign(targetOrder - World.Node(Current).StageOrder);
                if (direction == 0 || !World.ShiftStage(direction))
                {
                    Finish("穿越至目标年代时受阻。");
                    yield break;
                }
                yield return PauseAtCrossing();
            }
        }

        private IEnumerator ApproachRecordedCell(NodeSpace destination, Vector3 target)
        {
            // Streamed corridors can span many origin shifts. Plan each local
            // stretch against the currently loaded colliders, then resume in node coordinates.
            const float segmentLength = 110f;
            _legArrived = true;
            while (Interior.InHistory)
            {
                Vector3 delta = destination.Frame.TransformPoint(target) - Position;
                float remaining = delta.magnitude;
                if (remaining < segmentLength * 1.25f)
                    yield break;

                Vector3 forward = delta / remaining;
                var solver = new RevisitPath(World);
                Vector3 candidate = Position + forward * segmentLength;
                bool advanced = false;
                foreach (Vector3 point in solver.LandingCandidates(candidate).Take(3))
                {
                    yield return Walk(point);
                    if (
                        _legArrived
                        && Vector3.Distance(Position, destination.Frame.TransformPoint(target))
                            < remaining - 12f
                    )
                    {
                        advanced = true;
                        break;
                    }
                }
                if (!advanced)
                {
                    _legArrived = false;
                    yield break;
                }
            }
            _legArrived = false;
        }

        private IEnumerator LeaveBedroom()
        {
            Transform room = Interior.Room.Frame;
            PortalEndpoint door = Door("bookshelf-out");
            if (!Interior.BedroomPassageOpen)
            {
                yield return Walk(room.TransformPoint(new Vector3(.56f, .925f, -.55f)));
                if (!_legArrived || !Interior.WithinBookshelfReach)
                    yield break;
                Interior.Focus();
                float deadline = Time.unscaledTime + 3;
                while (!Interior.BedroomPassageOpen && Time.unscaledTime < deadline)
                    yield return null;
            }
            if (!Interior.BedroomPassageOpen)
                yield break;
            Vector3 front = door.Frame.position + door.Frame.forward * .34f - door.Frame.up * .195f;
            yield return Walk(front);
            if (!_legArrived)
                yield break;
            yield return CrossDoor(door);
            if (!Interior.InHistory)
                yield break;

            // Clear the narrow threshold before turning toward a history.
            yield return Walk(_route.Junction.Point(0, 0, 0, -3.35f));
            if (_legArrived)
                yield return Walk(_route.Junction.Point(0, 0, 0, 0));
        }

        private IEnumerator ReturnBedroom()
        {
            PortalEndpoint door = Door("bookshelf-home");
            if (!door.Open)
                yield break;
            Vector3 front = door.Frame.position + door.Frame.forward * 1.05f;
            if ((Position - front).sqrMagnitude > 35f * 35f)
            {
                Interior.SetReturnGuide(true);
                for (int i = 0; i < 240 && Interior.TryReturnWaypoint(out var step); i++)
                {
                    yield return Walk(step);
                    if (
                        !_legArrived
                        || (Position - (door.Frame.position + door.Frame.forward)).sqrMagnitude < 16
                    )
                        break;
                }
                Interior.SetReturnGuide(false);
            }
            yield return Walk(door.Frame.position + door.Frame.forward * 1.05f);
            if (_legArrived)
                yield return CrossDoor(door);
        }

        private PortalEndpoint Door(string id) =>
            _route.Network.Endpoints.First(door => door.Id == id);

        private IEnumerator CrossDoor(PortalEndpoint door)
        {
            NodeId departure = Current;
            float deadline = Time.unscaledTime + 4;
            while (Current.Equals(departure) && Time.unscaledTime < deadline)
            {
                Vector3 point = door.Frame.position - door.Frame.forward * 1.25f;
                if (Interior.InBedroom)
                    point.y = Position.y;
                WaypointAt(point);
                Drive(point - Position, -door.Frame.forward, true);
                yield return null;
            }
            _route.Motor.ClearIntent();
            yield return PauseAtCrossing();
        }

        private IEnumerator EnterSite(int site)
        {
            if (site < 0)
                yield break;
            Vector3 start = Position;
            var candidates = PortalApproaches(site)
                .OrderBy(p => (p.position - start).sqrMagnitude)
                .Take(10)
                .ToArray();
            foreach (var entry in candidates)
            {
                if (entry.peek == null)
                    continue;
                if ((Position - entry.position).sqrMagnitude > .16f)
                {
                    yield return Walk(entry.position, finalApproach: true);
                    if (!_legArrived || entry.peek == null)
                        continue;
                }
                for (float end = Time.unscaledTime + 3; Time.unscaledTime < end; )
                {
                    if (_route.Junction.AimedAt(_route.View) == entry.peek)
                    {
                        Interior.Confirm();
                        if (Interior.InDestination)
                        {
                            yield return PauseAtCrossing();
                            yield break;
                        }
                        break;
                    }
                    Drive(
                        Vector3.zero,
                        entry.peek.transform.position - _route.View.transform.position,
                        false
                    );
                    yield return null;
                }
            }
        }

        private IEnumerable<(HistoryPeek peek, Vector3 position)> PortalApproaches(int site)
        {
            var layout = _route.Junction.Layout;
            var view = _route.View.transform;
            var viewOffset = view.position - Position;
            foreach (
                HistoryPeek peek in _route
                    .Junction.Peeks.Where(peek => peek.Site == site)
                    .OrderBy(peek => (peek.transform.position - Position).sqrMagnitude)
                    .Take(8)
            )
            {
                Vector3 center = peek.transform.position;
                Vector3 incoming = (center - view.position).normalized;
                if (
                    Mathf.Abs(incoming.y) < .94f
                    && _route.Junction.AimedAt(new Ray(view.position, incoming)) == peek
                )
                    yield return (peek, Position);

                if (layout == null)
                {
                    yield return (peek, center - peek.transform.forward * 3f - viewOffset);
                    continue;
                }

                Vector3 preferred =
                    site == 0 ? -layout.Normal + layout.Upright * .14f
                    : site == 1 ? layout.Upright - layout.Normal * .38f
                    : layout.Across + layout.Upright * .13f;
                foreach (Vector3 side in new[] { preferred, -preferred })
                {
                    Vector3 eye = center + side.normalized * 95;
                    if (_route.Junction.AimedAt(new Ray(eye, (center - eye).normalized)) == peek)
                        yield return (peek, eye - viewOffset);
                }
            }
        }

        private IEnumerator Walk(Vector3 target, bool finalApproach = false)
        {
            _legArrived = false;
            var node = World.Node(Current);
            var position = Position;
            WaypointAt(target);
            _route.Motor.ClearIntent();
            List<Vector3> path = null;
            yield return new RevisitPath(World).Plan(position, target, points => path = points);
            if (path != null)
                yield return WalkPath(node, path, finalApproach: finalApproach);
        }

        private double LegDeadline(
            Vector3 start,
            IReadOnlyList<Vector3> path,
            float after,
            bool finalApproach
        )
        {
            var stop = path[path.Count - 1];
            float length = Vector3.Distance(start, path[0]) + after;
            float left = SecondsLeft;
            var junction = _route.Junction;
            Vector3 junctionCenter = junction.Point(0, 0, 0, 0);
            float bedroomApproach = Vector3.Distance(
                junction.Point(0, 0, 0, -3.35f),
                junctionCenter
            );
            float future;
            if (_target.Node.Place == "corridor")
            {
                future = Interior.InHistory
                    ? Vector3.Distance(
                        stop,
                        World.Node(_target.Node).Frame.TransformPoint(_target.LocalPosition)
                    )
                    : Vector3.Distance(stop, Door("bookshelf-out").Frame.position)
                        + bedroomApproach;
            }
            else if (_target.Node.Equals(InteriorJourney.Bedroom))
            {
                var door = Door("bookshelf-home");
                future =
                    Vector3.Distance(stop, door.Frame.position)
                    + Vector3.Distance(new Vector3(0, .93f, -3f), _target.LocalPosition);
            }
            else
            {
                int place = Array.IndexOf(HistoryJunction.Places, _target.Node.Place);
                int stage = World.Node(_target.Node).StageOrder;
                future = Vector3.Distance(
                    DestinationHistory.Landing(place, stage),
                    _target.LocalPosition
                );
                if (!finalApproach)
                    future += Interior.InBedroom
                        ? Vector3.Distance(stop, Door("bookshelf-out").Frame.position)
                            + bedroomApproach
                        : Vector3.Distance(stop, junctionCenter);
            }
            // Leave time for the portal transition and for the next piece to be planned
            // after the destination collision geometry becomes active.
            float walking = Mathf.Max(0f, left - TransitionReserveSeconds);
            return Time.unscaledTimeAsDouble + walking * length / Mathf.Max(.25f, length + future);
        }

        private IEnumerator WalkPath(
            NodeSpace node,
            List<Vector3> path,
            bool timedArrival = false,
            bool finalApproach = false
        )
        {
            _legArrived = false;
            if (path.Count == 0)
                yield break;
            Vector3[] local = path.Select(node.Frame.InverseTransformPoint).ToArray();
            var after = new float[local.Length];
            for (int index = local.Length - 2; index >= 0; index--)
                after[index] = after[index + 1] + Vector3.Distance(local[index], local[index + 1]);
            double finishBy = timedArrival
                ? _arriveAt
                : LegDeadline(Position, path, after[0], finalApproach);
            for (int index = 0; index < local.Length; index++)
            {
                Vector3 point = local[index];
                float best = float.PositiveInfinity;
                float deadline = Time.unscaledTime + 4;
                while (
                    Current.Equals(node.Id) || (Interior.InHistory && node.Id.Place == "corridor")
                )
                {
                    var step = node.Frame.TransformPoint(point);
                    var delta = step - Position;
                    float distance = delta.magnitude;
                    if (
                        !Interior.InHistory
                        && World.GravityAt(Current, Position).sqrMagnitude > .01f
                    )
                    {
                        Vector3 up = -World.GravityAt(Current, Position).normalized;
                        if (Mathf.Abs(Vector3.Dot(delta, up)) < .28f)
                            distance = Vector3.ProjectOnPlane(delta, up).magnitude;
                    }
                    if (distance < .19f)
                        break;
                    if (distance < best - .012f)
                    {
                        best = distance;
                        deadline = Time.unscaledTime + 3;
                    }
                    if (Time.unscaledTime >= deadline)
                    {
                        _route.Motor.ClearIntent();
                        yield break;
                    }
                    WaypointAt(step);
                    float remaining = Mathf.Max(0f, distance + after[index] - .19f);
                    float seconds = (float)(finishBy - Time.unscaledTimeAsDouble);
                    // If a very slow approach stops at a riser or uneven ground, retry
                    // at the ordinary walking pace before declaring the leg blocked.
                    bool stuck = Time.unscaledTime >= deadline - 1f;
                    Drive(delta, delta, false, remaining, stuck ? 0f : seconds);
                    yield return null;
                }
                if (
                    !Current.Equals(node.Id) && !(Interior.InHistory && node.Id.Place == "corridor")
                )
                    yield break;
            }
            _route.Motor.ClearIntent();
            _legArrived = true;
        }

        private void WaypointAt(Vector3 point)
        {
            _waypointSpace = World.Node(Current);
            _localWaypoint = _waypointSpace.Frame.InverseTransformPoint(point);
        }

        private IEnumerator PauseAtCrossing()
        {
            _localWaypoint = null;
            _route.Motor.ClearIntent();
            yield return new WaitForSecondsRealtime(.38f);
        }

        private void Drive(
            Vector3 delta,
            Vector3 facing,
            bool crossing,
            float remaining = -1f,
            float seconds = 0f
        )
        {
            var motor = _route.Motor;
            var view = _route.View.transform;
            Vector3 gravity = World.GravityAt(Current, Position);
            bool floating = gravity.sqrMagnitude <= .01f;
            Vector3 up = floating ? Actor.rotation * Vector3.up : -gravity.normalized;
            Vector3 forward = Vector3.ProjectOnPlane(view.forward, up).normalized;
            if (forward.sqrMagnitude < .1f)
                forward = Actor.rotation * Vector3.forward;
            Vector3 right = Vector3.Cross(up, forward);
            Vector3 desired = Vector3.ProjectOnPlane(facing, up);
            float yaw =
                desired.sqrMagnitude < .001f ? 0 : Vector3.SignedAngle(forward, desired, up);
            float elevation =
                facing.sqrMagnitude < .001f
                    ? 0
                    : Mathf.Asin(Vector3.Dot(facing.normalized, up)) * Mathf.Rad2Deg;
            float pitch = Mathf.Asin(Vector3.Dot(view.forward, up)) * Mathf.Rad2Deg;
            if (!floating)
                elevation = Mathf.Clamp(elevation, -14, 14);
            float normalSpeed = floating ? motor.FlightSpeed : 3f;
            float cruise = normalSpeed * .8f;
            float ceiling = World.HeldBody == null ? normalSpeed * 1.25f : normalSpeed;
            float speed =
                crossing ? Mathf.Min(cruise, 2f)
                : remaining >= 0f && seconds > .12f
                    ? Mathf.Clamp(remaining / (seconds - .12f), .04f, ceiling)
                : Mathf.Min(cruise, ceiling);
            float scale = Mathf.Max(1f, speed / normalSpeed);
            float basisSpeed = normalSpeed * scale;
            Vector3 velocity = Vector3.ClampMagnitude(delta * 2.5f, speed);
            if (Mathf.Abs(yaw) > 70f)
                velocity *= .2f;
            float limit = Mathf.Max(.5f, Time.unscaledDeltaTime * 160);
            float advance = Vector3.Dot(velocity, forward) / basisSpeed;
            float slide = Vector3.Dot(velocity, right) / basisSpeed;
            if (floating)
                advance /= Mathf.Max(.3f, Vector3.Dot(view.forward, forward));
            motor.Roll = 0;
            motor.Lift = floating
                ? Vector3.Dot(velocity, up) / basisSpeed - Vector3.Dot(view.forward, up) * advance
                : 0;
            motor.Read(
                new OperationIntent(
                    Vector2.ClampMagnitude(new Vector2(slide, advance), 1f),
                    Vector2.zero
                ),
                Time.unscaledDeltaTime,
                new Vector2(
                    Mathf.Clamp(yaw, -limit, limit),
                    Mathf.Clamp(elevation - pitch, -limit, limit)
                ) / motor.TurnSensitivity
            );
            motor.SetRevisitMotion(scale, !floating && remaining >= 0f && speed < .8f);
        }

        private void OnDestroy()
        {
            if (_route != null)
                World.ResetPerformed -= Cancel;
        }
    }
}
