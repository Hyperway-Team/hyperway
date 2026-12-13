using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using PhysicsApi = UnityEngine.Physics;

namespace Hyperway.World
{
    /// <summary>Plans a capsule-clear route over the active surfaces or through free space.</summary>
    internal sealed class RevisitPath
    {
        private readonly RuntimeWorld _world;
        private readonly Rigidbody _actor;
        private readonly Transform _nodeFrame;
        private readonly CapsuleCollider _capsule;
        private readonly RaycastHit[] _hits = new RaycastHit[32];
        private readonly Collider[] _overlaps = new Collider[32];
        private readonly Vector3 _up;
        private readonly Vector3 _across;
        private readonly Vector3 _forward;
        private readonly bool _flying;
        private readonly float _stem;
        private readonly float _radius;
        private const float StepHeight = .48f;
        private const float Skin = .025f;
        private const float GroundSpacing = .32f;
        private const int MaxGroundSearch = 12000;
        private const int MaxSpaceSearch = 3600;

        public RevisitPath(RuntimeWorld world)
        {
            _world = world;
            _actor = world.Explorer;
            _nodeFrame = world.Node(world.Session.CurrentNode).Frame;
            _capsule = _actor.GetComponent<CapsuleCollider>();
            Vector3 gravity = world.GravityAt(world.Session.CurrentNode, _actor.position);
            _flying = gravity.sqrMagnitude <= .01f;
            _up = _flying ? _actor.rotation * Vector3.up : -gravity.normalized;
            _forward = Vector3.ProjectOnPlane(_actor.rotation * Vector3.forward, _up).normalized;
            if (_forward.sqrMagnitude < .1f)
                _forward = Vector3.ProjectOnPlane(Vector3.right, _up).normalized;
            _across = Vector3.Cross(_up, _forward);
            _stem = _capsule.height / 2 - _capsule.radius;
            _radius = _capsule.radius + .015f;
        }

        public bool TryStop(Vector3 requested, float depth, out Vector3 point)
        {
            point = requested;
            if (_flying)
                return Clear(point);

            Vector3 origin = requested + _up * (StepHeight - _capsule.height / 2);
            int count = PhysicsApi.RaycastNonAlloc(
                origin,
                -_up,
                _hits,
                StepHeight + depth,
                ~0,
                QueryTriggerInteraction.Ignore
            );
            RaycastHit[] hits = _hits;
            if (count == _hits.Length)
            {
                hits = PhysicsApi.RaycastAll(
                    origin,
                    -_up,
                    StepHeight + depth,
                    ~0,
                    QueryTriggerInteraction.Ignore
                );
                count = hits.Length;
            }
            float best = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                if (!Supports(hit))
                    continue;
                Vector3 candidate = hit.point + _up * (_capsule.height / 2 + Skin);
                float distance = (candidate - requested).sqrMagnitude;
                if (distance < best && Clear(candidate))
                {
                    best = distance;
                    point = candidate;
                }
            }
            return !float.IsPositiveInfinity(best);
        }

        public List<Vector3> LandingCandidates(Vector3 requested)
        {
            var points = new List<Vector3>();
            if (TryStop(requested, .6f, out var first))
                points.Add(first);
            for (int ring = 1; ring <= 8; ring++)
            {
                float radius = ring * .55f;
                for (int angle = 0; angle < 12; angle++)
                {
                    float radians = angle * Mathf.PI / 6;
                    var offset =
                        (_across * Mathf.Cos(radians) + _forward * Mathf.Sin(radians)) * radius;
                    if (TryStop(requested + offset, 5f, out var alternative))
                        points.Add(alternative);
                    if (_flying && TryStop(requested + offset + _up * radius, 5f, out alternative))
                        points.Add(alternative);
                    if (_flying && TryStop(requested + offset - _up * radius, 5f, out alternative))
                        points.Add(alternative);
                }
            }
            if (!_flying && TryStop(requested, 20f, out var below) && !points.Contains(below))
                points.Add(below);
            points.Sort(
                (a, b) => (a - requested).sqrMagnitude.CompareTo((b - requested).sqrMagnitude)
            );
            return points;
        }

        private bool Ignore(Collider collider) =>
            collider.attachedRigidbody == _actor
            || (_world.HeldBody != null && collider.attachedRigidbody == _world.HeldBody);

        private bool Floor(Vector3 source, float stepUp, float depth, out Vector3 point)
        {
            Vector3 origin = source + _up * (stepUp - _capsule.height / 2);
            int count = PhysicsApi.RaycastNonAlloc(
                origin,
                -_up,
                _hits,
                stepUp + depth,
                ~0,
                QueryTriggerInteraction.Ignore
            );
            point = default;
            float distance = float.PositiveInfinity;
            for (int n = 0; n < count; n++)
            {
                RaycastHit hit = _hits[n];
                if (Supports(hit) && hit.distance < distance)
                {
                    distance = hit.distance;
                    point = hit.point + _up * (_capsule.height / 2 + Skin);
                }
            }
            return !float.IsPositiveInfinity(distance);
        }

        private bool Supports(RaycastHit hit) =>
            hit.rigidbody == null
            && hit.transform.IsChildOf(_nodeFrame)
            && Vector3.Dot(hit.normal, _up) > .65f;

        private bool Clear(Vector3 point)
        {
            int count = PhysicsApi.OverlapCapsuleNonAlloc(
                point + _up * _stem,
                point - _up * _stem,
                _radius,
                _overlaps,
                ~0,
                QueryTriggerInteraction.Ignore
            );
            if (count == _overlaps.Length)
                return false;
            for (int n = 0; n < count; n++)
                if (!Ignore(_overlaps[n]))
                    return false;
            return true;
        }

        private bool Sweep(Vector3 from, Vector3 to, bool step)
        {
            if (step)
            {
                from += _up * .12f;
                to += _up * .12f;
            }
            Vector3 delta = to - from;
            if (delta.sqrMagnitude < .0001f)
                return true;
            int count = PhysicsApi.CapsuleCastNonAlloc(
                from + _up * _stem,
                from - _up * _stem,
                _radius,
                delta.normalized,
                _hits,
                delta.magnitude,
                ~0,
                QueryTriggerInteraction.Ignore
            );
            if (count == _hits.Length)
                return false;
            for (int n = 0; n < count; n++)
            {
                RaycastHit hit = _hits[n];
                if (!Ignore(hit.collider) && (_flying || Vector3.Dot(hit.normal, _up) < .65f))
                    return false;
            }
            return true;
        }

        private bool Direct(Vector3 from, Vector3 to)
        {
            if (!Sweep(from, to, false))
                return false;
            if (_flying)
                return true;
            int samples = Mathf.CeilToInt(Vector3.Distance(from, to) / .55f);
            if (samples > 45)
                return false;
            Vector3 previous = from;
            for (int i = 1; i <= samples; i++)
            {
                Vector3 baseline = Vector3.Lerp(from, to, (float)i / samples);
                if (
                    !Floor(baseline, .3f, .38f, out var floor)
                    || Mathf.Abs(Vector3.Dot(floor - previous, _up)) > StepHeight
                    || !Clear(floor)
                )
                    return false;
                previous = floor;
            }
            return true;
        }

        private sealed class Step
        {
            public Vector3Int Grid;
            public Vector3 Point;
            public Step Previous;
            public float Distance;
        }

        public IEnumerator Plan(Vector3 start, Vector3 end, Action<List<Vector3>> complete) =>
            Search(start, end, false, complete);

        public IEnumerator PlanRevisit(
            Vector3 start,
            Vector3 requested,
            Action<List<Vector3>> complete
        )
        {
            if (TryStop(requested, .35f, out var exact) && (exact - requested).sqrMagnitude < .01f)
            {
                List<Vector3> path = null;
                yield return Plan(start, exact, result => path = result);
                if (path != null)
                {
                    complete(path);
                    yield break;
                }
            }

            // On uneven ground a saved centre can be a few centimetres inside the
            // expanded planning capsule. Prefer a directly reachable stop within one step.
            if (!_flying && TryDirectGroundStop(start, requested, out Vector3 nearby))
            {
                complete(new List<Vector3> { nearby });
                yield break;
            }

            yield return Search(start, requested, true, complete);
        }

        private bool TryDirectGroundStop(Vector3 start, Vector3 requested, out Vector3 stop)
        {
            stop = default;
            for (int ring = 1; ring <= 2; ring++)
            {
                float best = float.PositiveInfinity;
                for (int index = 0; index < 8; index++)
                {
                    float angle = index * Mathf.PI * .25f;
                    Vector3 sample =
                        requested
                        + ring * .15f * (_across * Mathf.Cos(angle) + _forward * Mathf.Sin(angle));
                    if (!TryStop(sample, .35f, out var candidate))
                        continue;
                    float distance = (candidate - requested).sqrMagnitude;
                    if (distance > .12f || distance >= best || !Direct(start, candidate))
                        continue;
                    stop = candidate;
                    best = distance;
                }
                if (!float.IsPositiveInfinity(best))
                    return true;
            }
            return false;
        }

        private IEnumerator Search(
            Vector3 start,
            Vector3 end,
            bool nearestReachable,
            Action<List<Vector3>> complete
        )
        {
            bool exactClear =
                Clear(end)
                && (
                    !nearestReachable
                    || _flying
                    || (
                        TryStop(end, .12f, out var support) && (support - end).sqrMagnitude < .0036f
                    )
                );
            if (!nearestReachable && !exactClear)
            {
                complete(null);
                yield break;
            }
            if (exactClear && Direct(start, end))
            {
                complete(new List<Vector3> { end });
                yield break;
            }

            float grip = Vector3.Distance(start, end);
            float spacing = _flying ? Mathf.Clamp(grip / 22f, .9f, 12f) : GroundSpacing;
            int maxSearch = _flying ? MaxSpaceSearch : MaxGroundSearch;
            var origin = new Step { Point = start };
            var reached = new Dictionary<Vector3Int, Step> { [Vector3Int.zero] = origin };
            // Track the closest safe point that this search can actually reach.
            Step closest = null;
            Vector3 closestStop = default;
            float bestDistance = float.PositiveInfinity;
            float bestTravel = float.PositiveInfinity;
            var open = new SortedSet<(float priority, int id, Step step)>();
            open.Add((grip, 0, origin));
            int nextId = 1;
            int work = 0;
            for (int explored = 0; explored < maxSearch && open.Count > 0; explored++)
            {
                var item = open.Min;
                open.Remove(item);
                var at = item.step;
                if (!ReferenceEquals(reached[at.Grid], at))
                    continue;
                float remaining = Vector3.Distance(at.Point, end);
                if (
                    nearestReachable
                    && remaining < bestDistance + spacing
                    && TryStop(at.Point, .2f, out var standing)
                    && (standing - at.Point).sqrMagnitude < .0064f
                )
                {
                    Vector3 stop = RefineStop(at.Point, end, spacing);
                    float distance = Vector3.Distance(stop, end);
                    float travel = at.Distance + Vector3.Distance(at.Point, stop);
                    if (
                        distance < bestDistance - .02f
                        || (Mathf.Abs(distance - bestDistance) <= .02f && travel < bestTravel)
                    )
                    {
                        closest = at;
                        closestStop = stop;
                        bestDistance = distance;
                        bestTravel = travel;
                        if (distance <= .08f)
                        {
                            complete(Trace(at, start, stop));
                            yield break;
                        }
                    }
                }
                if (exactClear && remaining <= spacing * 3 && Direct(at.Point, end))
                {
                    complete(Trace(at, start, end));
                    yield break;
                }

                foreach (Vector3Int step in _flying ? SpaceNeighbors : FloorNeighbors)
                {
                    Vector3Int grid = at.Grid + step;
                    float existingHeight = Vector3.Dot(at.Point - start, _up);
                    Vector3 point =
                        start
                        + (_across * grid.x + _forward * grid.z) * spacing
                        + _up * (_flying ? grid.y * spacing : existingHeight);
                    if (!_flying)
                    {
                        if (!Floor(point, StepHeight, .58f, out point))
                            continue;
                        grid.y = Mathf.RoundToInt(Vector3.Dot(point - start, _up) / StepHeight);
                        if (Mathf.Abs(Vector3.Dot(point - at.Point, _up)) > StepHeight)
                            continue;
                    }
                    float distance = at.Distance + Vector3.Distance(at.Point, point);
                    if (reached.TryGetValue(grid, out var known) && known.Distance <= distance)
                        continue;

                    if (++work % 72 == 0)
                        yield return null;
                    if (!Clear(point) || !Sweep(at.Point, point, !_flying))
                        continue;
                    var next = new Step
                    {
                        Grid = grid,
                        Point = point,
                        Distance = distance,
                        Previous = at,
                    };
                    reached[grid] = next;
                    open.Add((distance + 1.16f * Vector3.Distance(point, end), nextId++, next));
                }
            }
            if (closest == null)
            {
                complete(null);
                yield break;
            }

            complete(Trace(closest, start, closestStop));
        }

        private Vector3 RefineStop(Vector3 point, Vector3 requested, float spacing)
        {
            Vector3 approach = point;
            float distance = (point - requested).sqrMagnitude;
            for (float step = spacing * .5f; step >= .025f; step *= .5f)
            {
                Vector3 anchor = point;
                foreach (Vector3Int offset in _flying ? SpaceNeighbors : FloorNeighbors)
                {
                    Vector3 sample =
                        anchor + (_across * offset.x + _up * offset.y + _forward * offset.z) * step;
                    if (!TryStop(sample, .55f, out Vector3 candidate))
                        continue;
                    float delta = (candidate - requested).sqrMagnitude;
                    if (delta < distance && Direct(approach, candidate))
                    {
                        point = candidate;
                        distance = delta;
                    }
                }
            }
            return point;
        }

        private List<Vector3> Trace(Step at, Vector3 start, Vector3 end)
        {
            var path = new List<Vector3> { end };
            for (Step step = at; step.Previous != null; step = step.Previous)
                path.Add(step.Point);
            path.Reverse();
            var route = new List<Vector3>();
            for (int i = 0; i < path.Count; i++)
            {
                while (i + 1 < path.Count && Direct(start, path[i + 1]))
                    i++;
                route.Add(path[i]);
                start = path[i];
            }
            return route;
        }

        private static readonly Vector3Int[] FloorNeighbors =
        {
            new Vector3Int(0, 0, 1),
            new Vector3Int(1, 0, 0),
            new Vector3Int(0, 0, -1),
            new Vector3Int(-1, 0, 0),
            new Vector3Int(1, 0, 1),
            new Vector3Int(-1, 0, 1),
            new Vector3Int(1, 0, -1),
            new Vector3Int(-1, 0, -1),
        };

        private static readonly Vector3Int[] SpaceNeighbors =
        {
            new Vector3Int(0, 0, 1),
            new Vector3Int(1, 0, 0),
            new Vector3Int(0, 0, -1),
            new Vector3Int(-1, 0, 0),
            Vector3Int.up,
            Vector3Int.down,
        };
    }
}
