using System;
using System.Collections.Generic;
using UnityEngine;

namespace Hyperway.World
{
    public readonly struct NodeId : IEquatable<NodeId>
    {
        public string Place { get; }
        public string Stage { get; }

        public NodeId(string place, string stage)
        {
            if (string.IsNullOrWhiteSpace(place) || string.IsNullOrWhiteSpace(stage))
                throw new ArgumentException("A spacetime node needs a place and stage");
            Place = place;
            Stage = stage;
        }

        public bool Equals(NodeId other) => Place == other.Place && Stage == other.Stage;

        public override bool Equals(object obj) => obj is NodeId node && Equals(node);

        public override int GetHashCode() =>
            (Place?.GetHashCode() ?? 0) * 397 ^ (Stage?.GetHashCode() ?? 0);

        public override string ToString() => $"{Place}/{Stage}";
    }

    /// <summary>World-space metres, unit quaternion, m/s and radians/s. Never stores a clone.</summary>
    public readonly struct BodyState
    {
        public Vector3 Position { get; }
        public Quaternion Rotation { get; }
        public Vector3 Velocity { get; }
        public Vector3 AngularVelocity { get; }

        public BodyState(
            Vector3 position,
            Quaternion rotation,
            Vector3 velocity,
            Vector3 angularVelocity
        )
        {
            Validate(position);
            Validate(velocity);
            Validate(angularVelocity);
            float norm =
                rotation.x * rotation.x
                + rotation.y * rotation.y
                + rotation.z * rotation.z
                + rotation.w * rotation.w;
            if (float.IsNaN(norm) || float.IsInfinity(norm) || Mathf.Abs(norm - 1) > 0.001f)
                throw new ArgumentException("Body orientation must be a unit quaternion");
            Position = position;
            Rotation = rotation;
            Velocity = velocity;
            AngularVelocity = angularVelocity;
        }

        internal static void Validate(Vector3 value)
        {
            if (
                float.IsNaN(value.x)
                || float.IsNaN(value.y)
                || float.IsNaN(value.z)
                || float.IsInfinity(value.x)
                || float.IsInfinity(value.y)
                || float.IsInfinity(value.z)
            )
                throw new ArgumentException("World values must be finite");
        }

        public static BodyState Read(Rigidbody body) =>
            new BodyState(body.position, body.rotation, body.velocity, body.angularVelocity);

        public void Apply(Rigidbody body, bool active)
        {
            body.isKinematic = !active;
            body.position = Position;
            body.rotation = Rotation;
            body.transform.SetPositionAndRotation(Position, Rotation);
            if (active)
            {
                body.velocity = Velocity;
                body.angularVelocity = AngularVelocity;
                body.WakeUp();
            }
        }
    }

    public sealed class ExperimentObject
    {
        public string Id { get; }
        public NodeId Home { get; }
        public BodyState InitialState { get; }
        public NodeId Node { get; internal set; }
        public BodyState State { get; internal set; }

        internal ExperimentObject(string id, NodeId home, BodyState state)
        {
            Id = id;
            Home = home;
            Node = home;
            InitialState = state;
            State = state;
        }
    }

    /// <summary>One runtime session; immutable history is deliberately outside this ledger.</summary>
    public sealed class ExperimentSession
    {
        private readonly Dictionary<NodeId, Vector3> _initialGravity;
        private readonly Dictionary<NodeId, Vector3> _gravity;
        private readonly Dictionary<string, ExperimentObject> _objects = new Dictionary<
            string,
            ExperimentObject
        >(StringComparer.Ordinal);
        private readonly NodeId _initialNode;
        public NodeId CurrentNode { get; private set; }
        public string HeldId { get; private set; }
        public IReadOnlyCollection<ExperimentObject> Objects => _objects.Values;

        public ExperimentSession(IReadOnlyDictionary<NodeId, Vector3> nodes, NodeId initialNode)
        {
            if (nodes == null || !nodes.ContainsKey(initialNode))
                throw new ArgumentException("Initial node is not registered");
            foreach (var pair in nodes)
            {
                if (
                    string.IsNullOrWhiteSpace(pair.Key.Place)
                    || string.IsNullOrWhiteSpace(pair.Key.Stage)
                )
                    throw new ArgumentException("Invalid node");
                BodyState.Validate(pair.Value);
            }
            _initialGravity = new Dictionary<NodeId, Vector3>(nodes);
            _gravity = new Dictionary<NodeId, Vector3>(nodes);
            _initialNode = initialNode;
            CurrentNode = initialNode;
        }

        public ExperimentObject Register(string id, NodeId node, BodyState state)
        {
            RequireNode(node);
            ValidateState(state);
            if (string.IsNullOrWhiteSpace(id) || _objects.ContainsKey(id))
                throw new ArgumentException("Object ID must be unique");
            var item = new ExperimentObject(id, node, state);
            _objects.Add(id, item);
            return item;
        }

        public ExperimentObject Object(string id) => _objects[id];

        public Vector3 Gravity(NodeId node) => _gravity[node];

        public void SetGravity(Vector3 acceleration)
        {
            BodyState.Validate(acceleration);
            _gravity[CurrentNode] = acceleration;
        }

        internal void ShiftPlace(string place, Vector3 shift)
        {
            foreach (var item in _objects.Values)
            {
                if (item.Node.Place != place)
                    continue;
                var p = item.State;
                item.State = new BodyState(
                    p.Position - shift,
                    p.Rotation,
                    p.Velocity,
                    p.AngularVelocity
                );
            }
        }

        public void Capture(string id, BodyState state)
        {
            ValidateState(state);
            ExperimentObject item = _objects[id];
            if (!item.Node.Equals(CurrentNode))
                throw new InvalidOperationException("Inactive node snapshots are frozen");
            item.State = state;
        }

        public bool Grab(string id)
        {
            if (
                HeldId != null
                || !_objects.TryGetValue(id, out ExperimentObject item)
                || !item.Node.Equals(CurrentNode)
            )
                return false;
            HeldId = id;
            return true;
        }

        public void Release() => HeldId = null;

        public void Enter(NodeId destination, BodyState? heldState)
        {
            RequireNode(destination);
            if ((HeldId != null) != heldState.HasValue)
                throw new InvalidOperationException(
                    "A held transfer needs exactly one mapped state"
                );
            if (heldState.HasValue)
                ValidateState(heldState.Value);
            if (HeldId != null)
            {
                _objects[HeldId].Node = destination;
                _objects[HeldId].State = heldState.Value;
            }
            CurrentNode = destination;
        }

        public void TransferFree(string id, NodeId destination, BodyState state)
        {
            RequireNode(destination);
            ValidateState(state);
            if (id == HeldId)
                throw new InvalidOperationException("Held objects travel with the explorer");
            ExperimentObject item = _objects[id];
            if (!item.Node.Equals(CurrentNode))
                throw new InvalidOperationException("Only active objects can cross an entrance");
            item.Node = destination;
            item.State = state;
        }

        internal ExperimentObject RestoreObject(string id)
        {
            ExperimentObject item = Object(id);
            if (HeldId == id)
                Release();
            item.Node = item.Home;
            item.State = item.InitialState;
            return item;
        }

        public void ResetAll()
        {
            HeldId = null;
            CurrentNode = _initialNode;
            foreach (NodeId node in _initialGravity.Keys)
                _gravity[node] = _initialGravity[node];
            foreach (ExperimentObject item in _objects.Values)
            {
                item.Node = item.Home;
                item.State = item.InitialState;
            }
        }

        private void RequireNode(NodeId node)
        {
            if (!_gravity.ContainsKey(node))
                throw new ArgumentException("Unknown spacetime node");
        }

        private static void ValidateState(BodyState state) =>
            _ = new BodyState(
                state.Position,
                state.Rotation,
                state.Velocity,
                state.AngularVelocity
            );
    }
}
