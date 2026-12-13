using System;
using System.Collections.Generic;
using System.Linq;
using Hyperway.Geometry;
using Hyperway.Physics;
using UnityEngine;

namespace Hyperway.World
{
    public sealed class InteriorJourney : MonoBehaviour
    {
        public static readonly NodeId Bedroom = new NodeId("origin", "bedroom");
        private static readonly Cell Central = M0Corridor.OriginCell;
        private static readonly Cell Far = new Cell(3, -1);
        private M0Corridor _route;
        private DestinationHistory _destinations;
        private Transform _hinge;
        private MeshCollider[] _leafColliders;
        private BoxCollider _openShelfCore;
        private bool _leafSolid = true;
        public Vector3 BedroomSpawn => Room.Frame.TransformPoint(new Vector3(.17f, .99f, 4));
        private Transform _distantAisle;
        private readonly List<PortalEndpoint> _distantFaces = new List<PortalEndpoint>();
        private PortalEndpoint _shelf;
        private PortalEndpoint _threshold;
        private readonly List<NodeSpace> _nodes = new List<NodeSpace>();
        private readonly List<PortalEndpoint> _doors = new List<PortalEndpoint>();
        private readonly Dictionary<NodeId, NodeSpace> _cells = new Dictionary<NodeId, NodeSpace>();
        private readonly Dictionary<NodeId, (Vector3 landing, Vector3 history)> _anchors =
            new Dictionary<NodeId, (Vector3, Vector3)>();
        private readonly Dictionary<string, PortalEndpoint> _historyPaths =
            new Dictionary<string, PortalEndpoint>();
        private readonly HashSet<NodeId> _regional = new HashSet<NodeId>();
        private readonly HistoryObservation _observation = new HistoryObservation();

        // At a right angle the leaf tip and the bed leave less space than the
        // 60 cm capsule. Swing past the bed foot so the front approach stays usable.
        private const float ShelfOpenAngle = 112f;
        private float _angle;
        private bool _opening;
        private readonly CorridorReturnTrail _trail = new CorridorReturnTrail();
        private bool _leftBedroom;
        private bool _trailGuide;

        public void SetReturnGuide(bool enabled)
        {
            _trailGuide = enabled;
            if (enabled && InHistory && _leftBedroom)
                _trail.BeginGuide(World.Explorer.position - _cells[Current].Frame.position);
            else
                _trail.EndGuide();
        }

        public bool TryReturnWaypoint(out Vector3 point)
        {
            point = default;
            if (!InHistory || !_trailGuide || !_leftBedroom)
                return false;
            if (
                Current.Equals(_threshold.Node)
                && (_threshold.Frame.position - World.Explorer.position).sqrMagnitude < 4f
            )
                return false;
            var origin = _cells[Current].Frame.position;
            if (!_trail.Next(World.Explorer.position - origin, out var local))
                return false;
            point = origin + local;
            return true;
        }

        private readonly int[] _boundaries = new int[3];
        private bool _showRoomView;
        private readonly HashSet<NodeId> _seenThroughWalls = new HashSet<NodeId>();
        private readonly Plane[] _planes = new Plane[6];
        private bool _canRenderPeeks;
        private readonly List<HistoryPeek> _visiblePeeks = new List<HistoryPeek>();

        public void PreparePeek(HistoryPeek peek, int resolution = 0)
        {
            _destinations.Prepare(peek.Target);
            var node = World.Node(peek.Target);
            peek.Show(
                _route.View,
                node,
                peek.Volume
                    ? DestinationHistory.SpaceOrigin(peek.Site)
                    : ObservationBay.Anchor[peek.Site],
                peek.Volume
                    ? DestinationHistory.SpaceOrigin(peek.Site)
                        + DestinationHistory.SpaceRotation(peek.Site) * Vector3.forward
                    : ObservationBay.Focus[peek.Site],
                resolution > 0 ? resolution : _viewResolution
            );
            if (peek.Volume)
                Junction.BeamLight?.Offer(peek);
        }

        private int _viewResolution = 800;
        private int _ordinaryLayers;

        public void PeekResolution(bool low) => _viewResolution = low ? 512 : 960;

        private void UpdatePeeks()
        {
            if (InHistory)
                Junction.Follow(World.Explorer.position);
            _seenThroughWalls.Clear();
            if (!_canRenderPeeks)
                return;
            _visiblePeeks.Clear();
            if (InHistory)
            {
                GeometryUtility.CalculateFrustumPlanes(_route.View, _planes);
                foreach (var peek in Junction.Peeks)
                    if (peek.Visible(_route.View, _planes))
                        _visiblePeeks.Add(peek);
                Vector3 eye = _route.View.transform.position;
                _visiblePeeks.Sort(
                    (a, b) =>
                        (eye - a.transform.position).sqrMagnitude.CompareTo(
                            (eye - b.transform.position).sqrMagnitude
                        )
                );
            }
            if (Junction.Layout == null && _visiblePeeks.Count > 3)
                _visiblePeeks.RemoveRange(3, _visiblePeeks.Count - 3);
            foreach (var peek in Junction.Peeks)
                if (!_visiblePeeks.Contains(peek))
                    peek.Hide();
            HistoryPeek.BeginFaceCulling();
            for (int i = 0; i < _visiblePeeks.Count; i++)
            {
                var peek = _visiblePeeks[i];
                _seenThroughWalls.Add(peek.Target);
                PreparePeek(peek, peek.Volume || i < 3 ? _viewResolution : _viewResolution / 3);
            }
            HistoryPeek.EndFaceCulling();
            DestinationFaceViews.RefreshVisible(_viewResolution <= 512);
        }

        private bool _focused;
        private bool _hasEntrance;
        private NodeId _entranceNode;
        private Vector3 _entrancePosition;
        private Quaternion _entranceFacing;
        private float _entrancePitch;
        private int _place;
        private int _stage;
        private Vector3 _rememberedHistory;

        private string _notice;
        private float _noticeUntil;
        private float _arrivalCueUntil;
        public IEnumerable<NodeSpace> Nodes => _nodes.Concat(_destinations.Nodes);
        public IEnumerable<PortalEndpoint> Doors => _doors;
        public NodeSpace Room { get; private set; }
        private RuntimeWorld World => _route.World;
        private HistoryJunction Junction => _route.Junction;
        private NodeId Current => World.Session.CurrentNode;
        public bool InHistory => Current.Place == "corridor";
        internal bool BedroomPassageOpen => _shelf.Open;
        public bool InBedroom => Current.Equals(Bedroom);
        public bool InDestination => !InBedroom && !InHistory;
        public bool Regions => _regional.Contains(Current);
        public bool Selecting => _focused;

        public void Build(M0Corridor route, InteriorAssets assets)
        {
            _route = route;
            _destinations = new DestinationHistory(transform, assets);
            var centre = CellChart.Origin();
            CellNode(Central, "三地历史交界");
            CellNode(Far, "远处的历史");
            for (int site = 0; site < 3; site++)
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var side = new Cell(site, sign);
                CellNode(side, HistoryJunction.Labels[site] + " · 历史井");
                // One smooth local chart is embedded along each skew shaft. Each
                // face is shared in the four-dimensional source charts as well.
                var child = centre.Unfold(side, "");
                var outer = child.Unfold(Far, "");
                if (
                    !CellGraph.ShareFace(centre.Cell, child.Cell)
                    || !CellGraph.ShareFace(child.Cell, outer.Cell)
                )
                    throw new InvalidOperationException("Invalid tesseract junction");
                ConnectBanks(site, sign, 10, Central, side);
                ConnectBanks(site, sign, 27, side, Far);
            }
            if (Junction.Layout != null)
                BuildDistantFaces();
            var room = new GameObject("起源卧室").transform;
            room.SetParent(transform, false);
            room.localPosition = Vector3.left * 3000;
            Room = new NodeSpace(Bedroom, room, "起源卧室", 0, Vector3.down * 9.81f);
            _nodes.Add(Room);
            var daylight = new GameObject("窗边散射日光").AddComponent<Light>();
            daylight.transform.SetParent(room, false);
            daylight.transform.localPosition = new Vector3(2.25f, 2.15f, 0.15f);
            daylight.transform.localRotation = Quaternion.LookRotation(
                new Vector3(-1, -0.35f, -0.32f)
            );
            daylight.type = LightType.Spot;
            daylight.spotAngle = 124;
            daylight.range = 9;
            daylight.intensity = 6.0f;
            daylight.color = new Color(1f, 0.86f, 0.69f);
            daylight.shadows = LightShadows.Soft;
            var model = Instantiate(assets.Bedroom, room, false);
            foreach (Camera camera in model.GetComponentsInChildren<Camera>(true))
                camera.enabled = false;
            _hinge = model
                .GetComponentsInChildren<Transform>(true)
                .Single(t => t.name == "Bedroom_BookcaseHinge");
            foreach (MeshFilter mesh in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mesh.name == "PortalVeil")
                {
                    mesh.gameObject.SetActive(false);
                    continue;
                }
                if (IsBedroomBedPart(mesh.name))
                    mesh.transform.position += room.forward * .95f;
                if (
                    mesh.transform.IsChildOf(_hinge)
                    || mesh.name == "Bedroom_Shell"
                    || mesh.name == "Bedroom_SouthDoor"
                    || mesh.name.Contains("CabinetBay")
                    || mesh.name.Contains("CabinetBack")
                    || mesh.name.Contains("CabinetStiles")
                    || mesh.name.Contains("BedFrame")
                    || mesh.name.Contains("Mattress")
                    || mesh.name.Contains("ReclinerSeat")
                    || mesh.name.Contains("WritingTable")
                    || mesh.name.Contains("CastIronRadiator")
                )
                    mesh.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh.sharedMesh;
            }
            _leafColliders = _hinge.GetComponentsInChildren<MeshCollider>();
            // At rest the open shelf still has a solid core. Permit the capsule to
            // brush the book spines and the protruding outer stile next to the bed.
            _openShelfCore = _hinge.gameObject.AddComponent<BoxCollider>();
            _openShelfCore.center = new Vector3(-.62f, 1.15f, -.20f);
            _openShelfCore.size = new Vector3(.98f, 2.25f, .12f);
            _openShelfCore.enabled = false;
            // The visible shell ends only 10 cm behind the crossing. Support the full
            // capsule until the physics tick that commits its change of space.
            var sill = new GameObject("书架门槛承重").AddComponent<BoxCollider>();
            sill.transform.SetParent(room, false);
            sill.center = new Vector3(0, -.105f, -3.24f);
            sill.size = new Vector3(1.84f, .20f, 1.46f);
            _shelf = Door(
                Bedroom,
                room.TransformPoint(new Vector3(0, 1.12f, -3.03f)),
                Vector3.forward,
                0.704f,
                1.12f,
                "bookshelf-out",
                "书架暗门"
            );
            _threshold = Door(
                M0Corridor.Origin,
                Junction.Point(0, 3.0f, 0, -7.55f),
                Vector3.forward,
                0.704f,
                1.12f,
                "bookshelf-home",
                "起源卧室"
            );
            // These two timber jambs allow a little shoulder overlap. Other folds
            // continue to use clearance for the entire body and carried objects.
            _shelf.TraversalMargin = _threshold.TraversalMargin = new Vector2(.12f, .10f);
            Pair(_shelf, _threshold);
            _shelf.Open = _threshold.Open = false;
        }

        public void Bind(Material doorView)
        {
            int worldLayers = 0;
            for (int site = 0; site < 3; site++)
            for (int stage = 0; stage < DestinationHistory.StageCount; stage++)
                worldLayers |= 1 << DestinationHistory.RenderLayer(site, stage);
            _ordinaryLayers = _route.View.cullingMask & ~worldLayers;
            _showRoomView = doorView != null;
            _canRenderPeeks = doorView != null;
            if (_canRenderPeeks && Junction.Layout != null)
                Junction.Layout.BindSpaceViews(doorView);
            else if (_canRenderPeeks)
                foreach (var peek in Junction.Peeks)
                    peek.CreateSurface(doorView);
            if (_showRoomView)
                PortalView.Create(_shelf, World, _route.View, doorView);
            World.Preparing += target =>
            {
                if (target.Place == "corridor")
                    Junction.gameObject.SetActive(true);
                else if (target.Equals(Bedroom))
                    Room.Frame.gameObject.SetActive(true);
                else
                    _destinations.Prepare(target, true);
                UnityEngine.Physics.SyncTransforms();
            };
            World.Changed += Changed;
            World.ResetPerformed += ResetJourney;
            Changed();
        }

        private void LateUpdate()
        {
            if (_route?.World?.Session == null)
                return;
            UpdatePeeks();
            _destinations.ShowOnly(Current, _seenThroughWalls);
            bool needsHistory = InHistory || (InBedroom && _showRoomView && _shelf.Open);
            if (Junction.gameObject.activeSelf != needsHistory)
                Junction.gameObject.SetActive(needsHistory);
            if (Room.Frame.gameObject.activeSelf != InBedroom)
                Room.Frame.gameObject.SetActive(InBedroom);
        }

        private void Changed()
        {
            if (InBedroom)
            {
                _leftBedroom = false;
                SetReturnGuide(false);
            }
            else if (InHistory && !_leftBedroom && _threshold.Open)
            {
                // A grounded step can still carry a downward contact velocity over the sill.
                _route.Motor.BeginFlightFromFloor();
                var up = _threshold.Frame.up;
                float descent = Vector3.Dot(World.Explorer.velocity, up);
                if (descent < 0)
                    World.Explorer.velocity -= up * descent;
                _trail.Reset(
                    _threshold.Frame.position
                        + _threshold.Frame.forward * .8f
                        - _cells[Current].Frame.position
                );
                _leftBedroom = true;
            }
            else if (InHistory && _trailGuide && _hasEntrance)
                SetReturnGuide(true);
            _route.View.cullingMask = _ordinaryLayers;
            if (InDestination)
            {
                int site = Array.IndexOf(HistoryJunction.Places, Current.Place);
                _route.View.cullingMask |=
                    1 << DestinationHistory.RenderLayer(site, World.Node(Current).StageOrder);
                if (_hasEntrance && !_anchors.ContainsKey(Current))
                {
                    _anchors[Current] = (DestinationHistory.Landing(site), _rememberedHistory);
                    RegisterPath(
                        _entranceNode,
                        Current,
                        _entrancePosition,
                        World.Explorer.position
                    );
                }
            }
            _observation.RestoreStructure();
            _noticeUntil = 0;
            _arrivalCueUntil = Time.unscaledTime + 3;
            Cancel();
            _route.Motor.FlightSpeed =
                InHistory && Junction.Layout != null ? 3 * ReferenceFiberLayout.SpaceUnit : 3;
            _route.View.fieldOfView =
                InHistory && Junction.Layout != null ? ReferenceFiberLayout.FieldOfView
                : InBedroom ? 34.28f
                : 68f;
            _route.View.farClipPlane =
                InHistory ? HistoryJunction.SightRange
                : Current.Place == "station" ? 2050
                : 148;
            if (InHistory && Junction.Layout != null)
                _route.View.farClipPlane = 480 * ReferenceFiberLayout.SpaceUnit;
            if (InDestination)
                _route.View.backgroundColor = ObservationBay.Sky(
                    Array.IndexOf(HistoryJunction.Places, Current.Place)
                );
            if (InDestination && Junction.Layout != null)
                _route.View.farClipPlane = 2800;
            _route.View.nearClipPlane = InHistory ? 0.12f : 0.04f;
            RenderSettings.fog = InHistory;
        }

        private void ShiftLandmarks(Vector3 shift)
        {
            foreach (var node in _cells.Values)
                node.Frame.position -= shift;
            foreach (var door in _doors.Concat(_historyPaths.Values).Distinct())
                if (door.Node.Place == "corridor" && door.Frame.parent != _distantAisle)
                    door.Frame.position -= shift;
            if (_distantAisle != null)
                _distantAisle.position -= shift;
            if (_hasEntrance)
                _entrancePosition -= shift;
        }

        private void FixedUpdate()
        {
            if (_route?.World?.Session == null)
                return;
            if (InBedroom)
            {
                if (Room.Frame.InverseTransformPoint(World.Explorer.position).y < -1.5f)
                    RecoverBedroomFall();
                return;
            }
            if (!InHistory)
            {
                if (Current.Place == "station")
                    RecoverStationFall();
                return;
            }
            UpdateDistantFaces(World.Explorer.position);
            if (_leftBedroom)
                _trail.Record(World.Explorer.position - _cells[Current].Frame.position);
            var shift = Junction.ShiftIfNeeded(World.Explorer.position);
            if (shift == Vector3.zero)
                return;
            World.RebaseHistory(shift);
            ShiftLandmarks(shift);
            Junction.Follow(World.Explorer.position);
            _route.Network.ResetTracking();
            UnityEngine.Physics.SyncTransforms();
        }

        private void RecoverStationFall()
        {
            var explorer = World.Explorer;
            if (explorer.position.y >= -1.5f)
                return;
            var frame = World.Node(Current).Frame;
            // The lower pressure hull is outside the walkable station in downward gravity.
            Vector3 gravity = World.GravityAt(Current, explorer.worldCenterOfMass);
            if (
                Vector3.Dot(gravity, -frame.up) < .99f * gravity.magnitude
                || gravity.sqrMagnitude <= .01f
            )
                return;
            Vector3 deck = frame.TransformPoint(DestinationHistory.Landing(1));
            if (
                !World.EnterAt(
                    Current,
                    deck,
                    frame.rotation * DestinationHistory.LandingFacing(1),
                    true
                )
            )
                return;
            explorer.velocity = Vector3.zero;
            if (World.HeldBody != null)
                World.HeldBody.velocity = Vector3.zero;
            _route.Motor.ResetLook();
            Notice("已返回栖居站中央步道");
        }

        private void RecoverBedroomFall()
        {
            // Stay inside the room. A vertical landing search can select the top of the roof.
            Quaternion facing = Room.Frame.rotation * Quaternion.Euler(0, 180, 0);
            var aisle = Room.Frame.TransformPoint(new Vector3(.55f, .96f, .30f));
            if (
                !World.EnterAt(Bedroom, aisle, facing, false)
                && !World.EnterAt(Bedroom, BedroomSpawn - Room.Frame.forward * .4f, facing, false)
            )
            {
                World.Explorer.velocity = Vector3.zero;
                return;
            }
            World.Explorer.velocity = Vector3.zero;
            World.Explorer.angularVelocity = Vector3.zero;
            if (World.HeldBody != null)
                World.HeldBody.velocity = Vector3.zero;
            _route.Motor.ResetLook();
            Notice("已回到卧室地面");
        }

        private void ResetJourney()
        {
            var shifted = Junction.ResetOffset();
            if (shifted != Vector3.zero)
                ShiftLandmarks(-shifted);
            Array.Clear(_boundaries, 0, _boundaries.Length);
            _rememberedHistory = default;
            _angle = 0;
            _opening = false;
            _hinge.localRotation = Quaternion.identity;
            SetLeafSolid(true);
            _shelf.Open = _threshold.Open = false;
            _regional.Clear();
            _anchors.Clear();
            _hasEntrance = false;
        }

        private void CellNode(Cell cell, string label)
        {
            var frame = new GameObject(label).transform;
            frame.SetParent(transform, false);
            var id = new NodeId("corridor", cell.ToString());
            var node = new NodeSpace(id, frame, label, 0, Vector3.zero);
            _nodes.Add(node);
            _cells.Add(id, node);
        }

        private void BuildDistantFaces()
        {
            _distantAisle = new GameObject("远处光束之间的八胞共享面").transform;
            _distantAisle.SetParent(transform, false);
            var layout = Junction.Layout;
            var central = CellChart.Origin();
            for (int site = 0; site < 3; site++)
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var side = new Cell(site, sign);
                var path = central.Unfold(side, "");
                var outer = path.Unfold(Far, "");
                Vector3 direction = layout.EpochStep(site).normalized * sign;
                Vector3 up = site == 2 ? layout.Normal : layout.Upright;
                void Face(Cell a, Cell b, int distance)
                {
                    var start = new NodeId("corridor", a.ToString());
                    var end = new NodeId("corridor", b.ToString());
                    string id = $"outer-aisle-{site}-{sign}-{distance}";
                    var first = Door(
                        start,
                        direction * distance,
                        -direction,
                        7,
                        7,
                        id + "-out",
                        _cells[end].Label,
                        up
                    );
                    var second = Door(
                        end,
                        direction * distance,
                        direction,
                        7,
                        7,
                        id + "-in",
                        _cells[start].Label,
                        up
                    );
                    first.Frame.SetParent(_distantAisle, true);
                    second.Frame.SetParent(_distantAisle, true);
                    first.Open = second.Open = false;
                    _distantFaces.Add(first);
                    _distantFaces.Add(second);
                    Pair(first, second);
                }
                Face(central.Cell, path.Cell, 10);
                Face(path.Cell, outer.Cell, 27);
            }
            _distantAisle.gameObject.SetActive(false);
        }

        private void UpdateDistantFaces(Vector3 player)
        {
            if (_distantAisle == null)
                return;
            Vector3 center = Junction.Layout.DistantAisle(player);
            // The accepted bedroom and the original 10 m and 27 m crossings
            // continue to own their whole region around the physical origin.
            bool available = (center + Junction.Layout.OriginOffset).sqrMagnitude > 120f * 120f;
            _distantAisle.position = center;
            if (_distantAisle.gameObject.activeSelf == available)
                return;
            _distantAisle.gameObject.SetActive(available);
            foreach (var face in _distantFaces)
                face.Open = available;
        }

        private void ConnectBanks(int site, int sign, float distance, Cell inner, Cell outer)
        {
            var a = new NodeId("corridor", inner.ToString());
            var b = new NodeId("corridor", outer.ToString());
            Vector3 first = Junction.Point(site, 0, 0, sign * distance);
            Vector3 second = Junction.Point(site, HistoryJunction.LaneSpacing, 0, sign * distance);
            Vector3 center = (first + second) * 0.5f;
            float width = Vector3.Distance(first, second) * 0.5f + 3.65f;
            Vector3 dir = (
                Junction.Point(site, 0, 0, sign) - Junction.Point(site, 0, 0, 0)
            ).normalized;
            string key = HistoryJunction.Places[site] + "-" + sign + "-" + distance;
            Pair(
                Door(
                    a,
                    center,
                    -dir,
                    width,
                    5.6f,
                    key + "-out",
                    _cells[b].Label,
                    HistoryJunction.BankRotation(site) * Vector3.up
                ),
                Door(
                    b,
                    center,
                    dir,
                    width,
                    5.6f,
                    key + "-in",
                    _cells[a].Label,
                    HistoryJunction.BankRotation(site) * Vector3.up
                )
            );
        }

        private PortalEndpoint Door(
            NodeId node,
            Vector3 position,
            Vector3 inward,
            float width,
            float height,
            string id,
            string label,
            Vector3? up = null
        )
        {
            var frame = new GameObject(id).transform;
            frame.SetParent(transform, false);
            frame.SetPositionAndRotation(
                position,
                Quaternion.LookRotation(inward, up ?? Vector3.up)
            );
            return new PortalEndpoint(id, node, frame, new Vector2(width, height), label);
        }

        private void Pair(PortalEndpoint a, PortalEndpoint b)
        {
            a.Target = b;
            b.Target = a;
            _doors.Add(a);
            _doors.Add(b);
        }

        public void Cancel()
        {
            _focused = false;
            _observation.ClearComparison();
        }

        public bool WithinBookshelfReach =>
            InBedroom
            && Vector3.Distance(
                World.Explorer.position,
                _shelf.Frame.position + _shelf.Frame.forward * .5f
            ) <= 3f;

        private void SetLeafSolid(bool solid)
        {
            bool openPose = _angle == ShelfOpenAngle;
            foreach (var collider in _leafColliders)
                collider.enabled = solid && !openPose;
            _openShelfCore.enabled = solid && openPose;
            _leafSolid = solid;
        }

        private bool LeafTouchesPlayer()
        {
            Bounds player = World.Explorer.GetComponent<Collider>().bounds;
            Collider held = World.HeldBody != null ? World.HeldBody.GetComponent<Collider>() : null;
            foreach (var collider in _leafColliders)
            {
                Bounds leaf = collider.GetComponent<Renderer>().bounds;
                if (leaf.Intersects(player) || (held != null && leaf.Intersects(held.bounds)))
                    return true;
            }
            return false;
        }

        public void Focus()
        {
            if (InBedroom)
            {
                if (WithinBookshelfReach)
                {
                    _opening = !_opening;
                    SetLeafSolid(false);
                    _shelf.Open = _threshold.Open = true;
                    _noticeUntil = 0;
                }
                else
                    Notice("靠近书架约三米后即可开门");
                return;
            }
            if (_focused)
            {
                Cancel();
                return;
            }
            if (!SelectWorld())
                return;
            _focused = true;
            _noticeUntil = 0;
            if (InDestination)
            {
                var neighbor = DestinationHistory.Id(
                    _place,
                    _stage == DestinationHistory.StageCount - 1 ? _stage - 1 : _stage + 1
                );
                _destinations.Prepare(neighbor);
                _observation.Compare(World.Node(Current), World.Node(neighbor));
            }
        }

        private bool SelectWorld()
        {
            if (InDestination)
            {
                _place = Array.IndexOf(HistoryJunction.Places, Current.Place);
                _stage = World.Node(Current).StageOrder;
                return _place >= 0;
            }
            var peek = Junction.AimedAt(_route.View);
            if (peek == null)
            {
                Notice("面向要进入的场景，再按 Enter 或稳定张掌");
                return false;
            }
            _place = peek.Site;
            _stage = peek.Stage;
            return true;
        }

        public void Confirm()
        {
            if (InBedroom)
                Focus();
            else if (_focused || SelectWorld())
                CrossEra();
        }

        public void ObserveStructure()
        {
            if (!InDestination)
                return;
            Cancel();
            Notice(_observation.Observe(World.Node(Current), _route.View));
        }

        private void OnDestroy() => _observation.Dispose();

        public PlayerPrompt ActionPrompt(bool usingHands)
        {
            if (Time.unscaledTime < _noticeUntil)
                return new PlayerPrompt(_notice);
            if (InBedroom)
            {
                // Use the swing leaf's free edge so the mark travels with the door.
                Vector3 latch = _hinge.TransformPoint(new Vector3(-1.09f, 1.17f, -.23f));
                if (!WithinBookshelfReach)
                    return default;
                return new PlayerPrompt(
                    _opening ? "合上书架" : "开启书架",
                    usingHands ? "竖拇指" : "F",
                    latch
                );
            }

            string confirm = usingHands ? "张掌" : "Enter";
            if (_focused)
                return new PlayerPrompt(Hint());
            if (InDestination)
                return _trailGuide || Time.unscaledTime < _arrivalCueUntil
                    ? new PlayerPrompt("返回交界", confirm)
                    : default;
            if (
                _threshold.Open
                && Vector3.Distance(World.Explorer.position, _threshold.Frame.position) < 3f
            )
                return new PlayerPrompt("穿过书架，返回卧室", position: _threshold.Frame.position);
            var peek = Junction.AimedAt(_route.View);
            if (peek == null)
                return default;
            return new PlayerPrompt(
                $"进入{HistoryJunction.Labels[peek.Site]} · {DestinationHistory.Label(peek.Site, peek.Stage)}",
                confirm,
                peek.transform.position
            );
        }

        public string Hint()
        {
            if (Time.unscaledTime < _noticeUntil)
                return _notice;
            if (InBedroom)
            {
                if (WithinBookshelfReach)
                    return _opening
                        ? "书架已开启　穿过空隙进入；竖拇指半秒或按 F 关门"
                        : "可开启书架　竖拇指半秒或按 F";
                return _opening ? "书架已开启　从空隙穿入回廊" : "靠近书架约三米即可开门";
            }
            if (_focused)
                return (
                        InHistory
                            ? DestinationHistory.Label(_place, _stage)
                            : "金色为当前年代独有构件　蓝色对照 "
                                + DestinationHistory.Label(
                                    _place,
                                    _stage == DestinationHistory.StageCount - 1
                                        ? _stage - 1
                                        : _stage + 1
                                )
                                + "　仅当前年代有碰撞"
                    ) + "　Enter / 张掌确认　Esc 取消";
            if (InHistory)
            {
                if (
                    _threshold.Open
                    && Vector3.Distance(World.Explorer.position, _threshold.Frame.position) < 3.0f
                )
                {
                    float height = _threshold.Frame.position.y - World.Explorer.position.y;
                    return "卧室书架背面　"
                        + (
                            height > 0.16f ? "略微升高"
                            : height < -0.16f ? "略微降低"
                            : "已对齐门槛"
                        )
                        + "　朝来路穿过";
                }
                var peek = Junction.AimedAt(_route.View);
                return peek != null ? HistoryHint(peek) : "面向交界中的场景　Enter / 稳定张掌进入";
            }
            string clock =
                World.Timeline.Direction > 0 ? "正向播放"
                : World.Timeline.Direction < 0 ? "回溯中"
                : "停驻";
            return World.Node(Current).Label
                + "　"
                + clock
                + "　Enter / 稳定张掌原地返回　F 比较　V 结构";
        }

        private string HistoryHint(HistoryPeek peek)
        {
            string label =
                HistoryJunction.Labels[peek.Site]
                + " · "
                + DestinationHistory.Label(peek.Site, peek.Stage);
            if (Junction.Layout == null)
                return label + "　Enter / 稳定张掌进入";
            var step = Junction.Layout.EpochStep(peek.Site).normalized;
            var camera = _route.View.transform;
            string Direction(Vector3 world)
            {
                var dir = camera.InverseTransformDirection(world);
                var extent = new Vector3(Mathf.Abs(dir.x), Mathf.Abs(dir.y), Mathf.Abs(dir.z));
                if (extent.z > extent.x && extent.z > extent.y)
                    return dir.z > 0 ? "向前" : "向后";
                if (extent.x > extent.y)
                    return dir.x > 0 ? "向右" : "向左";
                return dir.y > 0 ? "向上" : "向下";
            }
            string previous = peek.Stage == 0 ? "本段最早" : Direction(-step) + "更早";
            string next =
                peek.Stage == DestinationHistory.StageCount - 1
                    ? "本段最晚"
                    : Direction(step) + "更晚";
            return label
                + $"　{peek.Stage + 1}/{DestinationHistory.StageCount}　{previous} · {next}　Enter / 稳定张掌进入";
        }

        private void Notice(string text)
        {
            _notice = text;
            _noticeUntil = Time.unscaledTime + 3;
        }

        private void Update()
        {
            if (_route == null || _route.World == null)
                return;
            if (InHistory && Junction.Layout != null)
            {
                // Observe physical position, independently of the distant aperture being aimed at.
                for (int site = 0; site < _boundaries.Length; site++)
                {
                    int side = Junction.Layout.BoundaryAt(site, World.Explorer.position);
                    if (side == _boundaries[site])
                        continue;
                    _boundaries[site] = side;
                    if (side != 0)
                        Notice(
                            HistoryJunction.Labels[site]
                                + (side < 0 ? " · 最早时刻" : " · 最晚时刻")
                                + "   折返可继续浏览"
                        );
                }
            }
            if (_angle != (_opening ? ShelfOpenAngle : 0))
            {
                _angle = Mathf.MoveTowards(
                    _angle,
                    _opening ? ShelfOpenAngle : 0,
                    Time.deltaTime * 85
                );
                _hinge.localRotation = Quaternion.Euler(0, _angle, 0);
            }
            if (
                !_leafSolid
                && _angle == (_opening ? ShelfOpenAngle : 0)
                && (!InBedroom || !LeafTouchesPlayer())
            )
            {
                SetLeafSolid(true);
                _shelf.Open = _threshold.Open = _opening;
            }
        }

        private static bool IsBedroomBedPart(string name) =>
            name
                is "Bedroom_DoubleBedFrame"
                    or "Bedroom_FittedSheet"
                    or "Bedroom_Mattress"
                    or "Bedroom_MattressPlatform"
                    or "Bedroom_SlateDuvet"
                    or "Bedroom_ThrowFringe"
                    or "Bedroom_UnderCover"
                    or "Bedroom_WoolThrow"
            || name.StartsWith("Bedroom_Pillow_", StringComparison.Ordinal);

        private void CrossEra()
        {
            NodeId from = Current;
            Vector3 fromPos = World.Explorer.position;
            bool intoEra = InHistory;
            Quaternion fromFacing = World.Explorer.rotation;
            float fromPitch = _route.Motor.Pitch;
            NodeId to;
            Vector3 target;
            Quaternion facing;
            if (intoEra)
            {
                to = DestinationHistory.Id(_place, _stage);
                _destinations.Prepare(to, true);
                Vector3 landing = DestinationHistory.Landing(_place, _stage);
                target = World.Node(to).Frame.TransformPoint(landing);
                facing = DestinationHistory.LandingFacing(_place, _stage);
            }
            else if (_hasEntrance)
            {
                target = _entrancePosition;
                to = _entranceNode;
                facing = _entranceFacing;
            }
            else
            {
                Vector3 local = World.Node(Current).Frame.InverseTransformPoint(fromPos);
                var origin = _anchors.TryGetValue(from, out var saved)
                    ? saved
                    : (landing: DestinationHistory.Landing(_place), history: _rememberedHistory);
                Vector3 at = origin.history + Vector3.ClampMagnitude(local - origin.landing, 1.25f);
                target = Junction.Point(_place, at.x, at.y, at.z);
                to = CellAt(_place, at.z);
                facing = Quaternion.LookRotation(
                    Junction.Point(_place, 0, 0, 1) - Junction.Point(_place, 0, 0, 0),
                    Vector3.up
                );
                facing = Quaternion.Euler(0, facing.eulerAngles.y, 0);
            }
            if (World.EnterAt(to, target, facing, intoEra))
            {
                if (intoEra)
                {
                    _hasEntrance = true;
                    _entranceNode = from;
                    _entrancePosition = fromPos;
                    _entranceFacing = fromFacing;
                    _entrancePitch = fromPitch;
                    _rememberedHistory = Junction.Local(_place, fromPos);

                    _anchors[to] = (
                        World.Node(to).Frame.InverseTransformPoint(World.Explorer.position),
                        _rememberedHistory
                    );
                }
                RegisterPath(from, to, fromPos, World.Explorer.position);
                _route.Motor.ResetLook(
                    intoEra ? DestinationHistory.LandingPitch(_place)
                    : _hasEntrance ? _entrancePitch
                    : 0f
                );
                if (!intoEra)
                    _hasEntrance = false;
            }
            else
                Notice(World.Feedback);
            Cancel();
        }

        public static NodeId CellAt(int site, float depth) =>
            new NodeId(
                "corridor",
                (
                    Mathf.Abs(depth) < 10 ? Central
                    : Mathf.Abs(depth) < 27 ? new Cell(site, depth > 0 ? 1 : -1)
                    : Far
                ).ToString()
            );

        private void RegisterPath(NodeId from, NodeId to, Vector3 start, Vector3 end)
        {
            PortalEndpoint Get(NodeId a, NodeId b, Vector3 at)
            {
                string key = "history:" + a + ">" + b;
                if (!_historyPaths.TryGetValue(key, out PortalEndpoint path))
                {
                    path = Door(a, at, Vector3.forward, 1, 1.5f, key, World.Node(b).Label);
                    path.Open = false;
                    _historyPaths.Add(key, path);
                }
                path.Frame.position = at;
                return path;
            }
            var source = Get(from, to, start);
            var dest = Get(to, from, end);
            source.Target = dest;
            dest.Target = source;
            _route.Network.RegisterJourney(source, dest);
        }

        public void SetRegions()
        {
            if (!InDestination)
                return;
            if (_regional.Remove(Current))
                World.SetRegions(Current, Array.Empty<GravityZone>());
            else
            {
                _regional.Add(Current);
                Vector3 p = World.Explorer.position;
                World.SetRegions(
                    Current,
                    new[]
                    {
                        new GravityZone(
                            "left",
                            new Bounds(p + Vector3.left * 2, new Vector3(2.6f, 5, 5)),
                            1,
                            Vector3.up * 9.81f
                        ),
                        new GravityZone(
                            "right",
                            new Bounds(p + Vector3.right * 2, new Vector3(2.6f, 5, 5)),
                            1,
                            Vector3.right * 9.81f
                        ),
                    }
                );
            }
        }
    }
}
