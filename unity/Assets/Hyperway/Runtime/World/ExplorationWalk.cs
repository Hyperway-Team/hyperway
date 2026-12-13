using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hyperway.Geometry;
using Hyperway.Input;
using UnityEngine;

namespace Hyperway.World
{
    /// <summary>Player diagnostic: travel by turning the camera and driving the motor from spawn.</summary>
    public sealed class ExplorationWalk
    {
        [Serializable]
        public sealed class Evidence
        {
            public string failure = "";
            public string[] crossings;
            public int cells;
            public int instance;
            public float maxSpeed;
            public float objectTravel;
            public int blocked;
            public bool returned;
        }

        public readonly Evidence Result = new Evidence();
        private readonly List<string> _crossings = new List<string>();
        private readonly M0Corridor _route;
        private Rigidbody Actor => _route.World.Explorer;
        private Vector3 _previousItem;

        public ExplorationWalk(M0Corridor route) => _route = route;

        public IEnumerator RoundTrip(Action<int> capture = null)
        {
            var world = _route.World;
            Rigidbody item = world.Objects.Single().Body;
            _previousItem = item.position;
            Result.instance = item.GetInstanceID();
            _route.Carry.RequestHold(true);
            if (world.HeldBody != item)
            {
                Result.failure = "The original cartridge could not be picked up.";
                yield break;
            }
            var seen = new HashSet<NodeId> { M0Corridor.Origin };
            var visited = new HashSet<NodeId> { world.Session.CurrentNode };
            void Record(PortalEndpoint door)
            {
                _crossings.Add(door.Id);
                visited.Add(world.Session.CurrentNode);
            }
            _route.Network.Traversed += Record;
            IEnumerator Explore(NodeId here)
            {
                foreach (PortalEndpoint door in _route.Network.Endpoints)
                {
                    var next = door.Target.Node;
                    if (!door.Node.Equals(here) || next.Place != "corridor" || !seen.Add(next))
                        continue;
                    yield return Cross(door, item);
                    if (Result.failure.Length != 0)
                        yield break;
                    capture?.Invoke(seen.Count);
                    yield return Explore(next);
                    if (Result.failure.Length != 0)
                        yield break;
                    yield return Cross(door.Target, item);
                    if (Result.failure.Length != 0)
                        yield break;
                }
            }
            try
            {
                yield return Explore(M0Corridor.Origin);
                Result.cells = visited.Count;
                var expectedCells = CellGraph.Cells.Select(cell => new NodeId(
                    "corridor",
                    cell.ToString()
                ));
                var expectedDoors = _route
                    .Network.Endpoints.Where(door =>
                        door.Node.Place == "corridor" && door.Target.Node.Place == "corridor"
                    )
                    .Select(door => door.Id);
                bool allFaces =
                    _crossings.Count == 14
                    && _crossings.Distinct().Count() == 14
                    && new HashSet<string>(_crossings).SetEquals(expectedDoors);
                Result.blocked = world.BlockedTransfers;
                Result.returned =
                    world.Session.CurrentNode.Equals(M0Corridor.Origin)
                    && world.HeldBody == item
                    && item.GetInstanceID() == Result.instance
                    && world.Session.Object(M0Corridor.CartridgeId).Node.Equals(M0Corridor.Origin);
                if (
                    Result.failure.Length == 0
                    && (
                        !Result.returned
                        || Result.blocked != 0
                        || !visited.SetEquals(expectedCells)
                        || !allFaces
                    )
                )
                    Result.failure = "Missing cell, physical return, or unexpected crossing.";
            }
            finally
            {
                Result.crossings = _crossings.ToArray();
                _route.Network.Traversed -= Record;
                _route.Motor.Lift = 0;
                _route.Motor.ClearIntent();
            }
        }

        private IEnumerator Cross(PortalEndpoint door, Rigidbody item)
        {
            var frame = door.Frame;
            Vector3 direction = -frame.forward;
            Vector3 center = _route.World.Node(door.Node).Frame.position + Vector3.up * 2.25f;
            // For a floor/ceiling hatch, line up a short sloping approach within the 75° view limit.
            if (Mathf.Abs(direction.y) > 0.5f)
                center -= Vector3.forward * 1.2f;
            yield return Approach(center, item, door.Id);
            if (Result.failure.Length != 0)
                yield break;
            Vector3 target = frame.position + direction * 1.5f;
            if (door.HalfSize.y == 4 && Mathf.Abs(direction.y) < 0.5f)
                target.y = center.y;
            if (Mathf.Abs(direction.y) > 0.5f)
                target += Vector3.forward * 0.8f;
            yield return Approach(target, item, door.Id);
            if (
                Result.failure.Length == 0
                && (
                    !_route.World.Session.CurrentNode.Equals(door.Target.Node)
                    || !_route
                        .World.Session.Object(M0Corridor.CartridgeId)
                        .Node.Equals(door.Target.Node)
                )
            )
                Result.failure = "Wrong side after " + door.Id;
        }

        private IEnumerator Approach(Vector3 target, Rigidbody item, string door)
        {
            for (int tick = 0; tick < 630; tick++)
            {
                Vector3 offset = target - Actor.position;
                const float arrivalRadius = .18f;
                if (offset.magnitude < arrivalRadius)
                {
                    _route.Motor.Lift = 0;
                    _route.Motor.ClearIntent();
                    yield break;
                }
                // A near-vertical target has no meaningful heading. In free flight,
                // use the regular lift axis to close the remaining vertical distance.
                Vector3 local = Quaternion.Inverse(Actor.rotation) * offset;
                float planar = new Vector2(local.x, local.z).magnitude;
                bool liftOnly =
                    planar < arrivalRadius
                    && _route
                        .World.GravityAt(_route.World.Session.CurrentNode, Actor.position)
                        .sqrMagnitude <= .01f;
                _route.Motor.Lift = liftOnly ? Mathf.Clamp(local.y * 1.8f, -1f, 1f) : 0f;
                float yawStep = liftOnly ? 0 : Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                float elevation = Mathf.Atan2(local.y, planar) * Mathf.Rad2Deg;
                float pitch = Mathf.DeltaAngle(0, _route.View.transform.localEulerAngles.x);
                float pitchStep = liftOnly ? 0 : Mathf.Clamp(elevation, -75, 75) + pitch;
                bool linedUp = Mathf.Abs(yawStep) < 12 && Mathf.Abs(pitchStep) < 8;
                var move =
                    !liftOnly && linedUp
                        ? Vector2.up * Mathf.Clamp01(offset.magnitude * 1.8f)
                        : Vector2.zero;
                _route.Motor.Read(
                    new OperationIntent(move, Vector2.zero, hold: true),
                    Time.fixedDeltaTime,
                    new Vector2(Mathf.Clamp(yawStep, -6, 6), Mathf.Clamp(pitchStep, -5, 5))
                );
                yield return new WaitForFixedUpdate();
                Result.maxSpeed = Mathf.Max(Result.maxSpeed, Actor.velocity.magnitude);
                Result.objectTravel += Vector3.Distance(_previousItem, item.position);
                _previousItem = item.position;
                if (_route.World.HeldBody != item || item.isKinematic)
                    break;
            }
            Result.failure =
                $"Approach {door}: actor {Actor.position}, target {target}, "
                + $"item {item.position}, feedback {_route.World.Feedback}";
        }
    }
}
