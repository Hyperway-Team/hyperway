using System;
using System.Collections.Generic;
using System.Linq;
using Hyperway.Geometry;
using Hyperway.Physics;
using UnityEngine;
using PhysicsApi = UnityEngine.Physics;

namespace Hyperway.World
{
    public sealed class NodeSpace
    {
        public NodeId Id { get; }
        public Transform Frame { get; }
        public string Label { get; }
        public int StageOrder { get; }
        public Vector3 InitialGravity { get; }
        public bool AllowsAirborneArrival { get; }

        public NodeSpace(
            NodeId id,
            Transform frame,
            string label,
            int stageOrder,
            Vector3 gravity,
            bool allowsAirborneArrival = false
        )
        {
            Id = id;
            Frame = frame;
            Label = label;
            StageOrder = stageOrder;
            InitialGravity = gravity;
            AllowsAirborneArrival = allowsAirborneArrival;
        }
    }

    public sealed class ObjectBinding
    {
        public string Id { get; }
        public NodeId Home { get; }
        public Rigidbody Body { get; }
        public GravityBody Gravity { get; }

        public ObjectBinding(string id, NodeId home, Rigidbody body)
        {
            Id = id;
            Home = home;
            Body = body;
            Gravity = body.GetComponent<GravityBody>();
        }
    }

    /// <summary>Main-thread owner of node activation and atomic explorer/carry transfers.</summary>
    public sealed class RuntimeWorld : MonoBehaviour
    {
        private Dictionary<NodeId, NodeSpace> _nodes;
        private Dictionary<string, ObjectBinding> _objects;
        private readonly Dictionary<NodeId, GravityZone[]> _regions =
            new Dictionary<NodeId, GravityZone[]>();
        private readonly HashSet<string> _parkedObjects = new HashSet<string>(
            StringComparer.Ordinal
        );
        private BodyState _initialExplorer;
        public ExperimentSession Session { get; private set; }
        public Rigidbody Explorer { get; private set; }
        public TimelineClock Timeline { get; } = new TimelineClock(5);
        public string Feedback { get; private set; } = "年代已停驻，物理继续运行";
        public IReadOnlyCollection<NodeSpace> Nodes => _nodes.Values;
        public IReadOnlyCollection<ObjectBinding> Objects => _objects.Values;
        public event Action Changed;
        public event Action<NodeId> Preparing;
        public event Action ResetPerformed;
        public int Traversals { get; private set; }
        public int BlockedTransfers { get; private set; }
        public int StageChanges { get; private set; }
        public int Resets { get; private set; }
        public int ParkedObjects => _parkedObjects.Count;

        public void Configure(
            IEnumerable<NodeSpace> nodes,
            IEnumerable<ObjectBinding> objects,
            Rigidbody explorer,
            NodeId initialNode
        )
        {
            _nodes = nodes.ToDictionary(node => node.Id);
            _objects = objects.ToDictionary(item => item.Id, StringComparer.Ordinal);
            foreach (NodeSpace node in _nodes.Values)
                RequireUnitFrame(node.Frame);
            Session = new ExperimentSession(
                _nodes.ToDictionary(pair => pair.Key, pair => pair.Value.InitialGravity),
                initialNode
            );
            Explorer = explorer;
            _initialExplorer = BodyState.Read(explorer);
            foreach (ObjectBinding item in _objects.Values)
                RegisterObjectState(item);
            Explorer.GetComponent<GravityBody>().Query = point =>
                GravityAt(Session.CurrentNode, point);
            ApplyResidency();
        }

        private void RegisterObjectState(ObjectBinding item)
        {
            Session.Register(item.Id, item.Home, BodyState.Read(item.Body));
            item.Gravity.Query = point => GravityAt(Session.Object(item.Id).Node, point);
        }

        internal void AddExplorationObject(ObjectBinding item)
        {
            RegisterObjectState(item);
            _objects.Add(item.Id, item);
            item.Gravity.Acceleration = Session.Gravity(item.Home);
        }

        internal bool RestoreExplorationObject(string id)
        {
            if (!_objects.TryGetValue(id, out ObjectBinding item))
                return false;

            ExperimentObject state = Session.Object(id);
            bool active = state.Home.Equals(Session.CurrentNode);
            if (
                !WorldPlacement.Clear(
                    item.Body,
                    state.InitialState,
                    new HashSet<Rigidbody> { item.Body }
                )
            )
                return false;

            if (Session.HeldId == id)
                Release();
            Session.RestoreObject(id);
            _parkedObjects.Remove(id);
            state.State.Apply(item.Body, active);
            item.Gravity.Acceleration = Session.Gravity(state.Home);
            item.Gravity.enabled = active;
            PhysicsApi.SyncTransforms();
            return true;
        }

        public void SetRegions(NodeId node, IEnumerable<GravityZone> zones)
        {
            Node(node);
            _regions[node] = zones.ToArray();
        }

        public Vector3 GravityAt(NodeId node, Vector3 point) =>
            _regions.TryGetValue(node, out GravityZone[] zones)
                ? GravityField.At(point, zones, Session.Gravity(node))
                : Session.Gravity(node);

        public static void RequireUnitFrame(Transform frame)
        {
            if (frame == null || (frame.lossyScale - Vector3.one).sqrMagnitude > 0.000001f)
                throw new ArgumentException("Entrance and node frames must have unit scale");
        }

        public NodeSpace Node(NodeId id) => _nodes[id];

        public bool TryGetNode(NodeId id, out NodeSpace space) => _nodes.TryGetValue(id, out space);

        public Rigidbody HeldBody => Session.HeldId == null ? null : _objects[Session.HeldId].Body;

        internal bool CanPickUp(ObjectBinding item) =>
            !_parkedObjects.Contains(item.Id)
            && Session.Object(item.Id).Node.Equals(Session.CurrentNode);

        public bool Grab(string id)
        {
            if (_parkedObjects.Contains(id))
            {
                Feedback = "此物体因无安全释放点暂时冻结；请重置实验恢复";
                return false;
            }
            if (!Session.Grab(id))
                return false;
            Session.Capture(id, BodyState.Read(_objects[id].Body));
            Feedback = "已抓取：保持 E / 捏合；松开释放";
            return true;
        }

        public void Release()
        {
            if (Session.HeldId == null)
                return;
            Session.Capture(Session.HeldId, BodyState.Read(HeldBody));
            Session.Release();
            Feedback = "已释放，物体继续参与当前节点物理";
        }

        public void SetGravity(Vector3 acceleration)
        {
            Session.SetGravity(acceleration);
            Explorer.GetComponent<GravityBody>().Acceleration = acceleration;
            foreach (ObjectBinding item in _objects.Values)
                if (Session.Object(item.Id).Node.Equals(Session.CurrentNode))
                    item.Gravity.Acceleration = acceleration;
            Feedback = "当前节点重力已更新；其他年代保留原实验";
        }

        public void AdvanceTimeline(float deltaSeconds)
        {
            if (!Timeline.Tick(deltaSeconds, out int direction))
                return;
            if (!ShiftStage(direction, true))
                Timeline.Pause();
        }

        public bool ShiftStage(int direction, bool keepPlaying = false)
        {
            if (direction != -1 && direction != 1)
                throw new ArgumentOutOfRangeException(nameof(direction));
            NodeSpace current = Node(Session.CurrentNode);
            NodeSpace next = _nodes.Values.FirstOrDefault(node =>
                node.Id.Place == current.Id.Place
                && node.StageOrder == current.StageOrder + direction
            );
            if (next == null)
            {
                Feedback = "已到已定义阶段的边界，年代停驻";
                Timeline.Pause();
                return false;
            }
            var mapping = PortalMapping.BetweenFrames(
                current.Frame.position,
                current.Frame.rotation,
                next.Frame.position,
                next.Frame.rotation
            );
            return Travel(next.Id, mapping, true, keepPlaying);
        }

        public bool Traverse(NodeId destination, Transform source, Transform exit)
        {
            RequireUnitFrame(source);
            RequireUnitFrame(exit);
            var mapping = new PortalMapping(
                source.position,
                source.rotation,
                exit.position,
                exit.rotation
            );
            bool result = Travel(destination, mapping, false, false, exit);
            if (result)
                Traversals++;
            return result;
        }

        public bool TransferFree(string id, NodeId destination, Transform source, Transform exit)
        {
            Node(destination);
            RequireUnitFrame(source);
            RequireUnitFrame(exit);
            ObjectBinding item = _objects[id];
            BodyState mapped = Map(
                BodyState.Read(item.Body),
                new PortalMapping(source.position, source.rotation, exit.position, exit.rotation)
            );
            var ignored = new HashSet<Rigidbody> { item.Body };
            if (
                !WorldPlacement.Clear(item.Body, mapped, ignored)
                || !WorldPlacement.ClearEntrancePath(item.Body, mapped, exit, ignored)
            )
            {
                BlockedTransfers++;
                Feedback = "物体出口受阻，保持原归属";
                return false;
            }
            Session.TransferFree(id, destination, mapped);
            mapped.Apply(item.Body, destination.Equals(Session.CurrentNode));
            item.Gravity.enabled = destination.Equals(Session.CurrentNode);
            item.Gravity.Acceleration = Session.Gravity(destination);
            PhysicsApi.SyncTransforms();
            return true;
        }

        public bool EnterAt(NodeId destination, Vector3 position, Quaternion rotation, bool land)
        {
            return Travel(
                destination,
                PortalMapping.BetweenFrames(
                    Explorer.position,
                    Explorer.rotation,
                    position,
                    rotation
                ),
                land,
                false
            );
        }

        private bool Travel(
            NodeId destination,
            PortalMapping mapping,
            bool findLanding,
            bool keepPlaying,
            Transform exit = null
        )
        {
            Preparing?.Invoke(destination);
            NodeSpace target = Node(destination);
            BodyState explorer = Map(BodyState.Read(Explorer), mapping);
            BodyState? held =
                HeldBody == null ? (BodyState?)null : Map(BodyState.Read(HeldBody), mapping);
            Vector3 gravity = GravityAt(destination, explorer.Position);
            Vector3 up =
                gravity.sqrMagnitude > 0.01f ? -gravity.normalized : explorer.Rotation * Vector3.up;
            Quaternion alignment = Quaternion.FromToRotation(explorer.Rotation * Vector3.up, up);
            // Gravity alignment changes the supported pose, not the rigidly mapped inertial velocities.
            if (held.HasValue)
            {
                BodyState carried = held.Value;
                held = new BodyState(
                    explorer.Position + alignment * (carried.Position - explorer.Position),
                    alignment * carried.Rotation,
                    carried.Velocity,
                    carried.AngularVelocity
                );
            }
            explorer = new BodyState(
                explorer.Position,
                alignment * explorer.Rotation,
                explorer.Velocity,
                explorer.AngularVelocity
            );
            var ignored = new HashSet<Rigidbody> { Explorer };
            if (HeldBody != null)
                ignored.Add(HeldBody);
            bool Clear(BodyState actor, BodyState? carried) =>
                (GravityAt(destination, actor.Position) - gravity).sqrMagnitude < 0.0001f
                && WorldPlacement.Clear(Explorer, actor, ignored)
                && (!carried.HasValue || WorldPlacement.Clear(HeldBody, carried.Value, ignored));
            if (findLanding)
            {
                // A destination can be revisited after changing its gravity. Its authored
                // entrance is still valid in open air even when there is no floor in that direction.
                bool airborne =
                    target.AllowsAirborneArrival
                    && (
                        (gravity - target.InitialGravity).sqrMagnitude > 0.01f
                        || destination.Place == Session.CurrentNode.Place
                    );
                bool needsSupport = !airborne || gravity.sqrMagnitude > 0.01f;
                bool initiallyClear = Clear(explorer, held);
                if (
                    !initiallyClear
                    || (needsSupport && !WorldPlacement.Support(explorer.Position, up, 1.3f))
                )
                {
                    bool ClearAtOffset(Vector3 offset) =>
                        Clear(
                            WorldPlacement.Offset(explorer, offset),
                            held.HasValue
                                ? WorldPlacement.Offset(held.Value, offset)
                                : (BodyState?)null
                        );

                    Vector3? landingOffset = needsSupport
                        ? FindSupportedArrival(
                            explorer.Position,
                            explorer.Rotation,
                            up,
                            ClearAtOffset
                        )
                        : null;
                    if (!landingOffset.HasValue && airborne)
                        landingOffset = initiallyClear
                            ? Vector3.zero
                            : FindClearArrival(target.Frame, ClearAtOffset);
                    if (!landingOffset.HasValue)
                        return Blocked("目标阶段没有可容纳玩家与携物的安全位置");
                    explorer = WorldPlacement.Offset(explorer, landingOffset.Value);
                    if (held.HasValue)
                        held = WorldPlacement.Offset(held.Value, landingOffset.Value);
                }
            }
            else if (!Clear(explorer, held))
                return Blocked("入口出口受阻，未穿越；请移开障碍物");
            if (
                exit != null
                && (
                    !WorldPlacement.ClearEntrancePath(Explorer, explorer, exit, ignored)
                    || (
                        held.HasValue
                        && !WorldPlacement.ClearEntrancePath(HeldBody, held.Value, exit, ignored)
                    )
                )
            )
                return Blocked("入口后的路径受阻，未穿越");

            CaptureActive();
            Session.Enter(destination, held);
            explorer.Apply(Explorer, true);
            ApplyResidency();
            PhysicsApi.SyncTransforms();
            if (!keepPlaying)
                Timeline.Pause();
            StageChanges++;
            Feedback = $"已进入 {Node(destination).Label}；节点实验已恢复";
            Changed?.Invoke();
            return true;
        }

        private static Vector3? FindSupportedArrival(
            Vector3 center,
            Quaternion orientation,
            Vector3 up,
            Func<Vector3, bool> clear
        )
        {
            float best = float.PositiveInfinity;
            Vector3? landingOffset = null;
            GravityFrame.Basis(up, orientation, out Vector3 right, out Vector3 forward);
            for (int x = -3; x <= 3; x++)
            for (int z = -3; z <= 3; z++)
            {
                Vector3 horizontal = right * (x * 0.8f) + forward * (z * 0.8f);
                foreach (
                    RaycastHit hit in PhysicsApi.RaycastAll(
                        center + horizontal + up * 4,
                        -up,
                        10,
                        ~0,
                        QueryTriggerInteraction.Ignore
                    )
                )
                {
                    if (
                        hit.collider.attachedRigidbody != null
                        || Vector3.Dot(hit.normal, up) < 0.65f
                    )
                        continue;
                    Vector3 offset = hit.point + up * 0.95f - center;
                    if (offset.sqrMagnitude >= best || !clear(offset))
                        continue;
                    best = offset.sqrMagnitude;
                    landingOffset = offset;
                }
            }
            return landingOffset;
        }

        private static Vector3? FindClearArrival(Transform frame, Func<Vector3, bool> clear)
        {
            // The staged structures have a shared authored up direction. Try away
            // from their ground first when a rotated carried item would overlap it.
            Vector3[] directions =
            {
                frame.up,
                frame.right,
                -frame.right,
                frame.forward,
                -frame.forward,
                -frame.up,
            };
            for (int i = 1; i <= 5; i++)
                foreach (Vector3 direction in directions)
                {
                    Vector3 offset = direction * (0.5f * i);
                    if (clear(offset))
                        return offset;
                }
            return null;
        }

        private bool Blocked(string feedback)
        {
            BlockedTransfers++;
            Feedback = feedback;
            return false;
        }

        internal void RebaseHistory(Vector3 shift)
        {
            CaptureActive();
            Session.ShiftPlace("corridor", shift);
            Explorer.position -= shift;
            Explorer.transform.position = Explorer.position;
            foreach (var item in _objects.Values)
            {
                var state = Session.Object(item.Id);
                if (state.Node.Place != "corridor")
                    continue;
                item.Body.position = state.State.Position;
                item.Body.transform.position = state.State.Position;
            }
        }

        private void CaptureActive()
        {
            foreach (ObjectBinding item in _objects.Values)
                if (Session.Object(item.Id).Node.Equals(Session.CurrentNode))
                    Session.Capture(item.Id, BodyState.Read(item.Body));
        }

        private void ApplyResidency()
        {
            foreach (ObjectBinding item in _objects.Values)
            {
                ExperimentObject state = Session.Object(item.Id);
                bool active =
                    state.Node.Equals(Session.CurrentNode) && !_parkedObjects.Contains(item.Id);
                state.State.Apply(item.Body, active);
                item.Gravity.Acceleration = Session.Gravity(state.Node);
                item.Gravity.enabled = active;
            }
            Explorer.GetComponent<GravityBody>().Acceleration = Session.Gravity(
                Session.CurrentNode
            );
        }

        public void ResetExperiments()
        {
            Timeline.Pause();
            _regions.Clear();
            _parkedObjects.Clear();
            Session.ResetAll();
            _initialExplorer.Apply(Explorer, true);
            ApplyResidency();
            PhysicsApi.SyncTransforms();
            Resets++;
            Feedback = "已重置全部本次实验：物体和重力恢复初态";
            ResetPerformed?.Invoke();
            Changed?.Invoke();
        }

        public bool ReturnBlockedRelease(string id, BodyState frontState, Transform entrance)
        {
            ObjectBinding item = _objects[id];
            if (!Session.Object(id).Node.Equals(Session.CurrentNode) || Session.HeldId == id)
                throw new InvalidOperationException(
                    "Only a released source object can be returned"
                );
            BodyState stopped = new BodyState(
                frontState.Position,
                frontState.Rotation,
                Vector3.ProjectOnPlane(frontState.Velocity, entrance.forward),
                frontState.AngularVelocity
            );
            var ignored = new HashSet<Rigidbody> { item.Body };
            var candidates = new List<Vector3>();
            foreach (float forward in new[] { 0.4f, 0.8f, 1.2f, 1.6f, 2f })
            foreach (float side in new[] { 0f, 0.6f, -0.6f, 1.2f, -1.2f })
                candidates.Add(
                    stopped.Position + entrance.forward * forward + entrance.right * side
                );
            Transform node = Node(Session.CurrentNode).Frame;
            for (int x = -3; x <= 3; x++)
            for (int z = -3; z <= 3; z++)
                candidates.Add(node.TransformPoint(new Vector3(x, 1, z)));
            foreach (Vector3 position in candidates)
            {
                BodyState candidate = WorldPlacement.Offset(stopped, position - stopped.Position);
                if (
                    !WorldPlacement.InFrontOfEntrance(item.Body, candidate, entrance)
                    || !WorldPlacement.Clear(item.Body, candidate, ignored)
                )
                    continue;
                candidate.Apply(item.Body, true);
                Session.Capture(id, candidate);
                PhysicsApi.SyncTransforms();
                Feedback = "出口受阻：松开的物体已安全留在来源节点";
                return true;
            }
            // Explicit, recoverable failure: no endless carry force or falling into an unowned void.
            item.Body.velocity = Vector3.zero;
            item.Body.angularVelocity = Vector3.zero;
            Session.Capture(id, BodyState.Read(item.Body));
            _parkedObjects.Add(id);
            item.Body.isKinematic = true;
            item.Gravity.enabled = false;
            Feedback = "来源节点没有安全释放点，物体暂时冻结；重置全部本次实验可恢复";
            return false;
        }

        public static BodyState Map(BodyState state, PortalMapping mapping) =>
            new BodyState(
                mapping.Position(state.Position),
                mapping.Rotation(state.Rotation),
                mapping.Direction(state.Velocity),
                mapping.Direction(state.AngularVelocity)
            );
    }
}
