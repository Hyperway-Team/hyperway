using System;
using System.Collections.Generic;
using System.Linq;
using Hyperway.Geometry;
using UnityEngine;
using PhysicsApi = UnityEngine.Physics;

namespace Hyperway.World
{
    public sealed class PortalEndpoint
    {
        public string Id { get; }
        public NodeId Node { get; }
        public Transform Frame { get; }
        public Vector2 HalfSize { get; }
        public PortalEndpoint Target { get; set; }
        internal Vector2 TraversalMargin { get; set; }
        public bool Open { get; set; } = true;
        public string Label { get; }

        public PortalEndpoint(
            string id,
            NodeId node,
            Transform frame,
            Vector2 halfSize,
            string label
        )
        {
            RuntimeWorld.RequireUnitFrame(frame);
            if (halfSize.x <= 0 || halfSize.y <= 0)
                throw new ArgumentOutOfRangeException(nameof(halfSize));
            Id = id;
            Node = node;
            Frame = frame;
            HalfSize = halfSize;
            Label = label;
        }
    }

    [DefaultExecutionOrder(100)]
    public sealed class PortalNetwork : MonoBehaviour
    {
        private RuntimeWorld _world;
        private PortalEndpoint[] _endpoints;
        private readonly Dictionary<Rigidbody, BodyState> _previous =
            new Dictionary<Rigidbody, BodyState>();
        private readonly Dictionary<Rigidbody, LeadingCarry> _leading =
            new Dictionary<Rigidbody, LeadingCarry>();

        private sealed class LeadingCarry
        {
            public string Id;
            public PortalEndpoint Entrance;
            public BodyState FrontState;
        }

        public IReadOnlyList<PortalEndpoint> Endpoints => _endpoints;
        public event Action<PortalEndpoint> Traversed;

        public void Configure(RuntimeWorld world, IEnumerable<PortalEndpoint> endpoints)
        {
            _world = world;
            _endpoints = endpoints.ToArray();
            foreach (PortalEndpoint endpoint in _endpoints)
                if (endpoint.Target == null || !_endpoints.Contains(endpoint.Target))
                    throw new ArgumentException("Unlinked entrance");
            _world.Changed += ClearHistory;
        }

        private void ClearHistory()
        {
            _previous.Clear();
            _leading.Clear();
        }

        public void RegisterJourney(PortalEndpoint source, PortalEndpoint destination)
        {
            _endpoints = _endpoints
                .Where(endpoint => endpoint.Id != source.Id && endpoint.Id != destination.Id)
                .Concat(new[] { source, destination })
                .ToArray();
            Traversed?.Invoke(source);
        }

        public void ResetTracking() => ClearHistory();

        private void OnDestroy()
        {
            if (_world != null)
                _world.Changed -= ClearHistory;
        }

        private void FixedUpdate()
        {
            if (_world?.Session == null)
                return;
            ResolveReleasedCarries();
            RememberLeadingCarry();
            foreach (PortalEndpoint entrance in _endpoints)
            {
                if (!entrance.Open || !entrance.Node.Equals(_world.Session.CurrentNode))
                    continue;
                if (Crossed(_world.Explorer, entrance, out BodyState previous))
                {
                    if (
                        _world.Traverse(entrance.Target.Node, entrance.Frame, entrance.Target.Frame)
                    )
                    {
                        // Seed the mapped pose immediately so an immediate reverse step can
                        // cross the target plane, even at a continuous shared face.
                        RememberCurrent();
                        Traversed?.Invoke(entrance);
                        return;
                    }
                    StopAtEntrance(_world.Explorer, previous, entrance.Frame.forward);
                }
                foreach (ObjectBinding item in _world.Objects)
                {
                    if (
                        item.Body == _world.HeldBody
                        || !_world.Session.Object(item.Id).Node.Equals(_world.Session.CurrentNode)
                    )
                        continue;
                    if (!Crossed(item.Body, entrance, out previous))
                        continue;
                    if (
                        _world.TransferFree(
                            item.Id,
                            entrance.Target.Node,
                            entrance.Frame,
                            entrance.Target.Frame
                        )
                    )
                        _previous.Remove(item.Body);
                    else
                        StopAtEntrance(item.Body, previous, entrance.Frame.forward);
                }
            }
            RememberCurrent();
        }

        private void RememberCurrent()
        {
            _previous[_world.Explorer] = BodyState.Read(_world.Explorer);
            foreach (ObjectBinding item in _world.Objects)
                if (_world.Session.Object(item.Id).Node.Equals(_world.Session.CurrentNode))
                    _previous[item.Body] = BodyState.Read(item.Body);
        }

        private bool Crossed(Rigidbody body, PortalEndpoint entrance, out BodyState previous)
        {
            if (!_previous.TryGetValue(body, out previous))
                return false;
            if (!TryBodyBounds(body, out Bounds bounds))
                return false;
            Vector3 centerOffset = bounds.center - body.position;
            Vector3 previousCenter =
                previous.Position
                + previous.Rotation * Quaternion.Inverse(body.rotation) * centerOffset;
            Vector3 right = entrance.Frame.right,
                up = entrance.Frame.up;
            Vector3 extents = bounds.extents;
            var halfBody = new Vector2(
                Mathf.Abs(right.x) * extents.x
                    + Mathf.Abs(right.y) * extents.y
                    + Mathf.Abs(right.z) * extents.z,
                Mathf.Abs(up.x) * extents.x
                    + Mathf.Abs(up.y) * extents.y
                    + Mathf.Abs(up.z) * extents.z
            );
            return PortalCrossing.Fits(
                entrance.Frame.InverseTransformPoint(previousCenter),
                entrance.Frame.InverseTransformPoint(bounds.center),
                entrance.HalfSize + entrance.TraversalMargin,
                halfBody
            );
        }

        private static bool TryBodyBounds(Rigidbody body, out Bounds bounds)
        {
            bounds = default;
            bool found = false;
            foreach (Collider shape in body.GetComponentsInChildren<Collider>())
            {
                if (!shape.enabled || shape.isTrigger || shape.attachedRigidbody != body)
                    continue;
                if (found)
                    bounds.Encapsulate(shape.bounds);
                else
                    bounds = shape.bounds;
                found = true;
            }
            return found;
        }

        private static bool BehindEntrance(Rigidbody body, PortalEndpoint entrance) =>
            TryBodyBounds(body, out Bounds bounds)
            && entrance.Frame.InverseTransformPoint(bounds.center).z < 0;

        private void RememberLeadingCarry()
        {
            Rigidbody body = _world.HeldBody;
            if (body == null)
                return;
            if (
                _leading.TryGetValue(body, out LeadingCarry pending)
                && !BehindEntrance(body, pending.Entrance)
            )
                _leading.Remove(body);
            foreach (PortalEndpoint entrance in _endpoints)
                if (
                    entrance.Open
                    && entrance.Node.Equals(_world.Session.CurrentNode)
                    && Crossed(body, entrance, out BodyState previous)
                )
                {
                    _leading[body] = new LeadingCarry
                    {
                        Id = _world.Session.HeldId,
                        Entrance = entrance,
                        FrontState = previous,
                    };
                    break;
                }
        }

        private void ResolveReleasedCarries()
        {
            foreach (var pair in _leading.ToArray())
            {
                Rigidbody body = pair.Key;
                if (body == _world.HeldBody)
                    continue;
                LeadingCarry pending = pair.Value;
                if (
                    body != null
                    && pending.Entrance.Node.Equals(_world.Session.CurrentNode)
                    && BehindEntrance(body, pending.Entrance)
                )
                {
                    PortalEndpoint target = pending.Entrance.Target;
                    if (
                        _world.TransferFree(
                            pending.Id,
                            target.Node,
                            pending.Entrance.Frame,
                            target.Frame
                        )
                    )
                        _previous.Remove(body);
                    else
                    {
                        _world.ReturnBlockedRelease(
                            pending.Id,
                            pending.FrontState,
                            pending.Entrance.Frame
                        );
                        _previous[body] = BodyState.Read(body);
                    }
                }
                _leading.Remove(body);
            }
        }

        private static void StopAtEntrance(Rigidbody body, BodyState previous, Vector3 normal)
        {
            body.position = previous.Position;
            body.transform.position = previous.Position;
            body.velocity = Vector3.ProjectOnPlane(body.velocity, normal);
            PhysicsApi.SyncTransforms();
        }
    }
}
