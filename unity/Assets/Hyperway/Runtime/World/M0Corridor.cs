using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Hyperway.Geometry;
using Hyperway.Physics;
using UnityEngine;
using UnityEngine.Rendering;
using PhysicsApi = UnityEngine.Physics;

namespace Hyperway.World
{
    public sealed partial class M0Corridor : MonoBehaviour
    {
        public const string StationAssetPath = "Assets/External/M0Route/orbital-gallery.glb";
        public const string CartridgeId = "station.service.filter-cartridge";
        public static readonly Cell OriginCell = new Cell(3, 1);
        public static readonly Cell AdjacentCell = new Cell(2, 1);
        public static readonly NodeId Origin = new NodeId("corridor", OriginCell.ToString());
        public static readonly NodeId Adjacent = new NodeId("corridor", AdjacentCell.ToString());
        public static readonly NodeId Station = new NodeId("station", "operational");
        private const float Side = CellChart.Side;
        private const float ThresholdHeight = 1.8f;
        private const float ThresholdHalfWidth = 1.65f;
        private static readonly Vector3 StationGravity = Vector3.down * 9.81f;
        private readonly List<Material> _materials = new List<Material>();
        private Material _shell;
        private Material _ribs;
        private Material _history;
        private Material _seam;
        private Material _entrance;

        public RuntimeWorld World { get; private set; }
        public PortalNetwork Network { get; private set; }
        public CarryController Carry { get; private set; }
        public ExplorerMotor Motor { get; private set; }
        public Camera View { get; private set; }
        public PortalEndpoint SharedFace { get; private set; }
        public PortalEndpoint StationEntrance { get; private set; }

        public void Configure(
            GameObject stationAsset,
            Material lit,
            Material portal,
            bool renderViews,
            bool trace = false
        )
        {
            _shell = Surface(lit, new Color(0.095f, 0.13f, 0.17f));
            _ribs = Surface(lit, new Color(0.24f, 0.34f, 0.42f));
            _history = Surface(lit, new Color(0.27f, 0.41f, 0.47f), 0.4f);
            _seam = Surface(lit, new Color(0.21f, 0.84f, 0.91f), 1.15f);
            _entrance = Surface(lit, new Color(0.98f, 0.58f, 0.25f), 1.1f);

            var charts = CorridorLayout.OpenCells();
            var rooms = charts.ToDictionary(
                chart => chart,
                chart =>
                    Space(
                        new NodeId("corridor", chart.Cell.ToString()),
                        chart.Label,
                        chart.Floor,
                        Vector3.zero
                    )
            );
            var endpoints = new List<PortalEndpoint>();
            NodeSpace adjacent = rooms[charts[1]];
            // The entire imported scene, including its distant Earth mesh, stays outside the corridor.
            NodeSpace station = Space(
                Station,
                "轨道栖居站 · 运行期",
                Vector3.right * 4096,
                StationGravity
            );
            GameObject gallery = Instantiate(stationAsset, station.Frame, false);
            MeshFilter[] parts = gallery.GetComponentsInChildren<MeshFilter>();
            MeshFilter arc = Part(parts, "station.gallery.pressure-arc");
            foreach (MeshFilter part in parts)
                if (StationCollision(part.name))
                    part.gameObject.AddComponent<MeshCollider>().sharedMesh = part.sharedMesh;

            // Keep the built route on the imported promenade. These are the same component and
            // authored mass from the sealed scene, staged in the corridor for the round trip.
            MeshFilter cartridge = Part(parts, CartridgeId);
            cartridge.transform.SetParent(transform, true);
            cartridge.transform.SetPositionAndRotation(
                new Vector3(0, 1.69f, 4.25f),
                Quaternion.identity
            );
            var cartridgeShape = cartridge.gameObject.AddComponent<BoxCollider>();
            cartridgeShape.center = cartridge.sharedMesh.bounds.center;
            cartridgeShape.size = cartridge.sharedMesh.bounds.size;
            var cartridgeBody = cartridge.gameObject.AddComponent<Rigidbody>();
            cartridgeBody.mass = 0.36f;
            cartridgeBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            cartridgeBody.interpolation = RigidbodyInterpolation.Interpolate;
            cartridge.gameObject.AddComponent<GravityBody>();

            foreach (CellChart chart in charts)
            {
                NodeSpace room = rooms[chart];
                var open = new HashSet<Vector3>();
                foreach (CellChart other in charts)
                    if (other.Parent == chart)
                        open.Add(other.OutwardFromParent);
                if (chart.Parent != null)
                    open.Add(-chart.OutwardFromParent);
                bool hasStation = room.Id.Equals(Adjacent);
                if (hasStation)
                    open.Add(Vector3.forward);
                Material trail = Surface(lit, StrandColor(chart.Cell), 0.85f);
                CellInterior(room.Frame, arc.sharedMesh, chart.Parent != null, open, trail);
                foreach (Vector3 normal in FaceNormals)
                    if (!open.Contains(normal))
                        ClosedWall(room.Frame, normal, _shell);
                if (chart.Parent == null)
                    continue;
                NodeSpace parent = rooms[chart.Parent];
                bool original = room.Id.Equals(Adjacent);
                PortalEndpoint outward = CellDoor(
                    parent,
                    chart.OutwardFromParent,
                    original ? "shared-origin" : parent.Id.Stage + "-to-" + room.Id.Stage,
                    room.Label,
                    original,
                    buildWall: true
                );
                PortalEndpoint inward = CellDoor(
                    room,
                    -chart.OutwardFromParent,
                    original ? "shared-adjacent" : room.Id.Stage + "-to-" + parent.Id.Stage,
                    parent.Label,
                    original,
                    buildWall: false
                );
                Link(outward, inward);
                endpoints.Add(outward);
                endpoints.Add(inward);
                if (original)
                    SharedFace = outward;
            }

            var opening = new Vector2(ThresholdHalfWidth, ThresholdHeight);
            StationEntrance = Endpoint(
                adjacent,
                "entry-station",
                new Vector3(0, ThresholdHeight, Side / 2),
                180,
                opening,
                "轨道栖居站入口"
            );
            PortalEndpoint stationReturn = Endpoint(
                station,
                "entry-corridor",
                new Vector3(0, ThresholdHeight, 10.5f),
                180,
                opening,
                "回廊入口"
            );
            Link(StationEntrance, stationReturn);
            ThresholdWall(adjacent.Frame, Side / 2);
            Box(
                adjacent.Frame,
                "Entrance recess",
                new Vector3(0, ThresholdHeight, Side / 2 + 2.4f),
                new Vector3(3.4f, 3.6f, 0.15f),
                _shell
            );
            Frame(
                transform,
                StationEntrance.Frame.position + StationEntrance.Frame.forward * 0.14f,
                2 * opening.x + 0.13f,
                2 * opening.y + 0.13f,
                _entrance,
                0.09f
            );
            Frame(
                station.Frame,
                stationReturn.Frame.localPosition,
                2 * opening.x + 0.13f,
                2 * opening.y + 0.13f,
                _entrance,
                0.09f
            );

            Motor = ExplorerMotor.Create(
                transform,
                new Vector3(0, 1.04f, 2.4f),
                2200,
                out Rigidbody actor,
                out Camera view
            );
            View = view;
            World = gameObject.AddComponent<RuntimeWorld>();
            World.Configure(
                rooms.Values.Concat(new[] { station }),
                new[] { new ObjectBinding(CartridgeId, Origin, cartridgeBody) },
                actor,
                Origin
            );
            Carry = gameObject.AddComponent<CarryController>();
            Carry.Configure(World, View);
            Network = gameObject.AddComponent<PortalNetwork>();
            endpoints.Add(StationEntrance);
            endpoints.Add(stationReturn);
            Network.Configure(World, endpoints);
            if (renderViews)
            {
                PortalView.Create(StationEntrance, World, View, portal);
                PortalView.Create(stationReturn, World, View, portal);
            }
            if (trace)
                Network.Traversed += TraceTraversal;

            var light = new GameObject("Route directional light").AddComponent<Light>();
            light.transform.SetParent(transform, false);
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(47, -28, 0);
            light.intensity = 1.2f;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.49f, 0.53f, 0.58f);
            PhysicsApi.SyncTransforms();
        }

        private static MeshFilter Part(IEnumerable<MeshFilter> parts, string id) =>
            parts.Single(part => part.name == id && part.sharedMesh != null);

        private static bool StationCollision(string id) =>
            DestinationHistory.StationChannelCollision(id)
            || id
                is "station.gallery.promenade"
                    or "station.gallery.hatches"
                    or "station.gallery.rail-and-deck-hardware"
                    or "station.gallery.upper-guard-glass"
                    or "station.gallery.window-walk"
                    or "station.gallery.sill-plinth"
                    or "station.gallery.pressure-arc"
                    or "station.gallery.panorama-glass"
                    or "station.habitation.outer-walks"
                    or "station.habitation.outer-walk-rails"
                    or "station.habitation.access-bridge"
                    or "station.habitation.access-handrails"
                    or "station.habitation.stairs"
                    or "station.habitation.stair-handrails"
                    or "station.habitation.terraces"
                    or "station.habitation.balcony-glazing"
                    or "station.habitation.rear-corridors"
                    or "station.habitation.cabins"
                    or "station.habitation.planter-shells"
                    or "station.service.platform-deck"
                    or "station.service.platform-steps"
                    or "station.service.platform-rails"
                    or "station.service.maintenance-bay";

        private NodeSpace Space(NodeId id, string label, Vector3 center, Vector3 gravity)
        {
            var frame = new GameObject(label).transform;
            frame.SetParent(transform, false);
            frame.localPosition = center;
            return new NodeSpace(id, frame, label, 0, gravity);
        }

        private static PortalEndpoint Endpoint(
            NodeSpace node,
            string id,
            Vector3 localPosition,
            float yaw,
            Vector2 halfSize,
            string label
        )
        {
            var frame = new GameObject(id).transform;
            frame.SetParent(node.Frame, false);
            frame.localPosition = localPosition;
            frame.localRotation = Quaternion.Euler(0, yaw, 0);
            return new PortalEndpoint(id, node.Id, frame, halfSize, label);
        }

        private static void Link(PortalEndpoint a, PortalEndpoint b)
        {
            a.Target = b;
            b.Target = a;
        }

        private static readonly Vector3[] FaceNormals =
        {
            Vector3.right,
            Vector3.left,
            Vector3.up,
            Vector3.down,
            Vector3.forward,
            Vector3.back,
        };

        // Keep the same tangent-up vector on both ends, including the horizontal hatches.
        private static Quaternion Facing(Vector3 inward) =>
            Quaternion.LookRotation(
                inward,
                Mathf.Abs(inward.y) > 0.5f ? Vector3.forward : Vector3.up
            );

        private static void ClosedWall(Transform room, Vector3 normal, Material material)
        {
            Vector3 thickness = new Vector3(
                Mathf.Abs(normal.x),
                Mathf.Abs(normal.y),
                Mathf.Abs(normal.z)
            );
            Box(
                room,
                "Enclosed cell face",
                Vector3.up * (Side / 2) + normal * (Side / 2 + 0.12f),
                Vector3.one * Side - thickness * (Side - 0.24f),
                material
            );
        }

        private PortalEndpoint CellDoor(
            NodeSpace room,
            Vector3 outward,
            string id,
            string label,
            bool full,
            bool buildWall
        )
        {
            bool shaft = outward.y != 0;
            float height = full || shaft ? Side / 2 : 2.25f;
            var half = full ? Vector2.one * (Side / 2) : new Vector2(1.65f, shaft ? 1.65f : height);
            var frame = new GameObject(id).transform;
            frame.SetParent(room.Frame, false);
            frame.localPosition = Vector3.up * height + outward * (Side / 2);
            frame.localRotation = Facing(-outward);
            if (!full && buildWall)
            {
                float jamb = Side / 2 - half.x;
                for (int sign = -1; sign <= 1; sign += 2)
                    Box(
                        frame,
                        "Shared face jamb",
                        new Vector3(sign * (half.x + jamb / 2), shaft ? 0 : Side / 2 - height, 0),
                        new Vector3(jamb, Side, 0.17f),
                        _shell
                    );
                float band = shaft ? Side / 2 - half.y : Side - 2 * height;
                Box(
                    frame,
                    "Shared face head",
                    Vector3.up * (half.y + band / 2),
                    new Vector3(2 * half.x, band, 0.17f),
                    _shell
                );
                if (shaft)
                    Box(
                        frame,
                        "Shared face sill",
                        Vector3.down * (half.y + band / 2),
                        new Vector3(2 * half.x, band, 0.17f),
                        _shell
                    );
            }
            Frame(
                frame,
                Vector3.forward * 0.12f,
                2 * half.x - 0.1f,
                2 * half.y - 0.1f,
                _seam,
                0.055f
            );
            return new PortalEndpoint(id, room.Id, frame, half, label);
        }

        private static Color StrandColor(Cell cell)
        {
            var color = cell.Axis switch
            {
                0 => new Color(0.28f, 0.74f, 0.66f),
                1 => new Color(0.52f, 0.57f, 0.86f),
                2 => new Color(0.85f, 0.64f, 0.37f),
                _ => new Color(0.28f, 0.69f, 0.81f),
            };
            return cell.Sign > 0 ? color : Color.Lerp(color, new Color(0.68f, 0.32f, 0.45f), 0.48f);
        }

        private void CellInterior(
            Transform cell,
            Mesh pressureArc,
            bool following,
            HashSet<Vector3> open,
            Material trail
        )
        {
            float half = Side / 2;
            foreach (int sign in new[] { -1, 1 })
            {
                bool sideDoor = open.Contains(Vector3.right * sign);
                if (!sideDoor)
                    foreach (float height in new[] { 0.28f, 2.65f, 5.0f, 7.5f })
                    {
                        Box(
                            cell,
                            "Longitudinal support",
                            new Vector3(sign * 3.72f, height, 0),
                            new Vector3(0.21f, 0.11f, Side),
                            _ribs
                        );
                        Box(
                            cell,
                            "History strand",
                            new Vector3(sign * 3.58f, height, 0),
                            new Vector3(0.035f, 0.035f, Side),
                            _history,
                            false
                        );
                    }
                for (int slot = 0; slot < 3; slot++)
                {
                    float depth = -2.65f + slot * 2.45f;
                    if (sideDoor && Mathf.Abs(depth) < 2.1f)
                        continue;
                    Box(
                        cell,
                        "Cross support",
                        new Vector3(sign * 3.49f, half, depth),
                        new Vector3(0.24f, 7.7f, 0.18f),
                        _ribs
                    );
                    if (sign < 0 && (!open.Contains(Vector3.up) || Mathf.Abs(depth) > 2))
                        Box(
                            cell,
                            "Overhead support",
                            new Vector3(0, 6.8f - slot * 0.28f, depth),
                            new Vector3(6.85f, 0.2f, 0.24f),
                            _ribs
                        );
                    // Three-dimensional instances of the station pressure arc mark successive
                    // construction states along the side strands of the corridor.
                    if (following)
                        ArcInstance(
                            cell,
                            pressureArc,
                            new Vector3(sign * 2.74f, 3.7f + slot * 0.7f, depth),
                            sign
                        );
                }
            }
            if (!following)
                OriginHistory(cell, pressureArc, trail);
            // Vertical wells expose the progression of pressure arcs at different heights.
            // The central flight volume stays clear for the explorer and carried cartridge.
            if (open.Contains(Vector3.up) || open.Contains(Vector3.down))
            {
                for (int tier = 0; tier < 4; tier++)
                    ArcInstance(
                        cell,
                        pressureArc,
                        new Vector3(-2.9f, 1.3f + 1.53f * tier, 2.85f),
                        -1
                    );
                foreach (int sign in new[] { -1, 1 })
                    Box(
                        cell,
                        "Well light",
                        new Vector3(sign * 2.2f, half, 2.24f),
                        new Vector3(0.06f, Side, 0.06f),
                        trail,
                        false
                    );
            }
            foreach (float x in new[] { -1.9f, 1.9f })
                Box(
                    cell,
                    "Route light",
                    new Vector3(x, 0.013f, 0),
                    new Vector3(0.07f, 0.026f, Side),
                    trail,
                    false
                );
        }

        // The station pressure shell recurs at body scale on either side of the spawn.
        // Corresponding sections continue along two visible rails as the arc rises and opens.
        private void OriginHistory(Transform cell, Mesh arc, Material strand)
        {
            foreach (int side in new[] { -1, 1 })
            {
                Vector3 previous = default;
                for (int stage = 0; stage < 5; stage++)
                {
                    Vector3 center = new Vector3(
                        side * (2.83f + 0.06f * stage),
                        1.85f + 0.5f * stage + (side > 0 ? 0.55f : 0),
                        -3.2f + 1.52f * stage
                    );
                    ArcInstance(cell, arc, center, side, 1.25f + stage * 0.19f);
                    if (stage > 0)
                    {
                        foreach (float height in new[] { -0.27f, 0.23f })
                        {
                            Vector3 delta = center - previous;
                            var rail = Box(
                                cell,
                                "Pressure shell timeline",
                                (previous + center) / 2 + Vector3.up * height,
                                new Vector3(0.045f, 0.045f, delta.magnitude),
                                strand,
                                false
                            );
                            rail.transform.localRotation = Quaternion.LookRotation(delta);
                        }
                    }
                    previous = center;
                }
            }
        }

        private void ArcInstance(
            Transform parent,
            Mesh mesh,
            Vector3 center,
            int sign,
            float span = 2.15f
        )
        {
            var instance = new GameObject("Station pressure arc history");
            instance.transform.SetParent(parent, false);
            float scale = span / mesh.bounds.size.x;
            Quaternion turn = Quaternion.Euler(0, 90 * sign, -11 * sign);
            instance.transform.localRotation = turn;
            instance.transform.localScale = Vector3.one * scale;
            instance.transform.localPosition = center - turn * (mesh.bounds.center * scale);
            instance.AddComponent<MeshFilter>().sharedMesh = mesh;
            instance.AddComponent<MeshCollider>().sharedMesh = mesh;
            var renderer = instance.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = Enumerable.Repeat(_history, mesh.subMeshCount).ToArray();
        }

        private void ThresholdWall(Transform parent, float depth)
        {
            float width = Side / 2 - ThresholdHalfWidth;
            foreach (int sign in new[] { -1, 1 })
                Box(
                    parent,
                    "Entrance jamb wall",
                    new Vector3(sign * (ThresholdHalfWidth + width / 2), Side / 2, depth),
                    new Vector3(width, Side, 0.22f),
                    _shell
                );
            float lintel = Side - 2 * ThresholdHeight;
            Box(
                parent,
                "Entrance head wall",
                new Vector3(0, Side - lintel / 2, depth),
                new Vector3(2 * ThresholdHalfWidth, lintel, 0.22f),
                _shell
            );
        }

        private void Frame(
            Transform parent,
            Vector3 center,
            float width,
            float height,
            Material material,
            float stroke
        )
        {
            foreach (int sign in new[] { -1, 1 })
            {
                Box(
                    parent,
                    "Frame side",
                    center + Vector3.right * (sign * width / 2),
                    new Vector3(stroke, height + stroke, 0.16f),
                    material,
                    false
                );
                Box(
                    parent,
                    "Frame crossbar",
                    center + Vector3.up * (sign * height / 2),
                    new Vector3(width, stroke, 0.16f),
                    material,
                    false
                );
            }
        }

        private static GameObject Box(
            Transform parent,
            string label,
            Vector3 center,
            Vector3 size,
            Material material,
            bool solid = true
        )
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = label;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = center;
            box.transform.localScale = size;
            box.GetComponent<Renderer>().sharedMaterial = material;
            box.GetComponent<Collider>().enabled = solid;
            return box;
        }

        private Material Surface(Material template, Color color, float glow = 0)
        {
            var material = new Material(template) { color = color };
            if (glow > 0)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * glow);
            }
            _materials.Add(material);
            return material;
        }

        private void TraceTraversal(PortalEndpoint entrance)
        {
            Rigidbody actor = World.Explorer;
            ObjectBinding cartridge = World.Objects.Single();
            Rigidbody body = cartridge.Body;
            Vector3 scale = body.transform.lossyScale;
            NodeId node = World.Session.CurrentNode;
            Vector3 gravity = World.GravityAt(node, actor.position);
            string held = World.Session.HeldId ?? "-";
            float forward = Vector3.Dot(
                actor.rotation * Vector3.forward,
                entrance.Target.Frame.forward
            );
            float up = Vector3.Dot(actor.rotation * Vector3.up, Vector3.up);
            string dimensions = scale.ToString("F4", CultureInfo.InvariantCulture);
            string motion = FormattableString.Invariant(
                $"mass={body.mass:F2} gravity={gravity.y:F2} facing={forward:F3} up={up:F3} speed={actor.velocity.magnitude:F2}"
            );
            Debug.Log(
                $"M0_ROUTE {entrance.Id} held={held} owner={World.Session.Object(CartridgeId).Node} "
                    + $"instance={body.GetInstanceID()} scale={dimensions} {motion} blocked={World.BlockedTransfers}"
            );
        }

        private void OnDestroy()
        {
            if (Network != null)
                Network.Traversed -= TraceTraversal;
            foreach (Material material in _materials)
                Destroy(material);
        }
    }
}
