using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Hyperway.World
{
    public sealed class DestinationHistory
    {
        public const int StageCount = 6;
        internal static readonly Vector3 StationAssemblyOffset = new Vector3(13.5f, .48f, -16.7f);
        private static readonly string[,] Stages =
        {
            {
                "before-demolition",
                "partial-removal",
                "tower-absent",
                "partial-rebuild",
                "eaves-installed",
                "modern-reconstruction",
            },
            {
                "construction",
                "fitting-out",
                "operational",
                "decommissioning",
                "service-stripout",
                "retired",
            },
            { "intact", "fracturing", "damaged", "silting", "lowered-bridge", "eroded" },
        };
        private static readonly string[,] Titles =
        {
            { "拆楼前双楼", "局部拆除", "拆楼后", "复建施工", "复建檐部装配", "现代复建" },
            { "建设骨架", "安装设备", "运行期", "停止维护", "检修区拆整", "废弃期" },
            { "庭院完整", "石鳍断裂中", "荒废损坏", "淤积中", "桥岸进一步沉降", "潮水侵蚀后" },
        };
        private readonly InteriorAssets _assets;
        private readonly Dictionary<NodeId, NodeSpace> _nodes = new Dictionary<NodeId, NodeSpace>();
        private readonly HashSet<NodeId> _loaded = new HashSet<NodeId>();
        private readonly Dictionary<NodeId, Collider[]> _solids =
            new Dictionary<NodeId, Collider[]>();
        private readonly HashSet<NodeId> _physical = new HashSet<NodeId>();
        public IEnumerable<NodeSpace> Nodes => _nodes.Values;

        public static NodeId Id(int place, int stage) =>
            new NodeId(HistoryJunction.Places[place], Stages[place, stage]);

        public static string Label(int place, int stage) => Titles[place, stage];

        // Every successive parallel joint can display the next playable epoch.
        public static int StageAt(int place, float depth)
        {
            float index = (depth + HistoryJunction.Spacing * .5f) / HistoryJunction.Repeat;
            return Mathf.Clamp(
                Mathf.FloorToInt(index + .5f) + (place == 0 ? 0 : 2),
                0,
                StageCount - 1
            );
        }

        public static float Depth(int place, int stage) =>
            (stage - (place == 0 ? 0 : 2)) * HistoryJunction.Repeat - HistoryJunction.Spacing * .5f;

        public DestinationHistory(Transform root, InteriorAssets assets)
        {
            _assets = assets;
            if (
                assets.EpochWorlds == null
                || assets.EpochWorlds.Length != Stages.Length
                || Array.Exists(assets.EpochWorlds, world => !world || world.activeSelf)
            )
                throw new InvalidOperationException(
                    "Missing complete, inactive destination prefab"
                );
            for (int place = 0; place < 3; place++)
            for (int stage = 0; stage < StageCount; stage++)
            {
                NodeId id = Id(place, stage);
                var frame = new GameObject(id.ToString()).transform;
                frame.SetParent(root, false);
                frame.localPosition = new Vector3(5000 + stage * 2200, 0, 2400 * place);
                _nodes[id] = new NodeSpace(
                    id,
                    frame,
                    HistoryJunction.Labels[place] + " · " + Label(place, stage),
                    stage,
                    Vector3.down * 9.81f,
                    allowsAirborneArrival: true
                );
            }
        }

        // A whole place shares one rigid coordinate frame across every viewing direction.
        public static int RenderLayer(int site, int stage) => 10 + site * StageCount + stage;

        // Preserve the five shipped prefab names and GUIDs when inserting a stage.
        public static string AssetSuffix(int stage) =>
            stage == 4 ? "transition" : (stage == 5 ? 4 : stage).ToString();

        public static bool TryRenderEpoch(int mask, out int site, out int stage)
        {
            for (int i = 0; i < 3 * StageCount; i++)
                if (mask == 1 << (10 + i))
                {
                    site = i / StageCount;
                    stage = i % StageCount;
                    return true;
                }
            site = stage = -1;
            return false;
        }

        public static Vector3 SpaceOrigin(int site) =>
            site == 0 ? new Vector3(0, 11, 6)
            : site == 1 ? new Vector3(-2, 7, -4)
            : new Vector3(0, 3, -10);

        // Y is the crossing's upright axis. The facade and the deck edges run
        // along its two horizontal axes in both the baked mesh and the live view.
        public static Quaternion SpaceRotation(int site) =>
            Quaternion.Euler(0, site == 1 ? 180f : -90f, 0);

        private static readonly Vector3 GateApproach = new Vector3(26f, 1.04f, 37f);
        private static readonly Vector3 TwinTowerApproach = new Vector3(34f, 1.04f, 51f);

        public static Vector3 Landing(int place, int stage = -1) =>
            place == 0 ? (stage == 0 ? TwinTowerApproach : GateApproach)
            : place == 2 ? new Vector3(3.8f, 1.04f, 4.05f)
            : new Vector3(0, 1.03f, 4.8f);

        public static Quaternion LandingFacing(int place, int stage = -1)
        {
            if (place != 0)
                return Quaternion.Euler(0, 180, 0);
            Vector3 approach = Landing(place, stage);
            float focus = stage == 0 ? 16f : 5f;
            return Quaternion.LookRotation(new Vector3(-approach.x, 0f, focus - approach.z));
        }

        public static float LandingPitch(int place) => place == 0 ? -10f : 0f;

        public void Prepare(NodeId id, bool forPhysics = false)
        {
            if (!_nodes.TryGetValue(id, out NodeSpace node))
                return;
            if (_loaded.Contains(id))
            {
                if (!node.Frame.gameObject.activeSelf)
                    node.Frame.gameObject.SetActive(true);
                if (forPhysics)
                    SetPhysics(id, true);
                return;
            }
            int site = Array.IndexOf(HistoryJunction.Places, id.Place);
            var prefab = _assets.EpochWorlds[site * StageCount + node.StageOrder];
            var world = UnityEngine.Object.Instantiate(prefab, node.Frame, false);
            try
            {
                world.GetComponent<DestinationEnvironment>().BindPlacement();
                // Decorative colliders disabled by the baker stay disabled.
                _solids[id] = world
                    .GetComponentsInChildren<Collider>(true)
                    .Where(collider => collider.enabled)
                    .ToArray();
                _physical.Add(id);
                SetPhysics(id, forPhysics);
                world.SetActive(true);
                node.Frame.gameObject.SetActive(true);
                _loaded.Add(id);
                UnityEngine.Physics.SyncTransforms();
            }
            catch
            {
                _physical.Remove(id);
                _solids.Remove(id);
                world.SetActive(false);
                UnityEngine.Object.Destroy(world);
                throw;
            }
        }

        public const string StructureRoot = "Site structure";

#if UNITY_EDITOR
        // Build a single destination asset containing both the epoch's authored
        // structure and everything visible around it before the player is packaged.
        public static DestinationEnvironment Assemble(
            Transform root,
            InteriorAssets assets,
            GameObject station,
            int site,
            int stage
        )
        {
            var structure = new GameObject(StructureRoot).transform;
            structure.SetParent(root, false);
            VisitModels(
                assets,
                station,
                site,
                stage,
                (model, keep) =>
                    Add(
                        model,
                        structure,
                        keep,
                        site,
                        stage,
                        site == 0 && model == assets.Stages[1],
                        site == 1 && model != station ? StationAssemblyOffset : Vector3.zero
                    )
            );
            var environment = root.gameObject.AddComponent<DestinationEnvironment>();
            environment.Build(assets, site, stage);
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                renderer.gameObject.layer = RenderLayer(site, stage);
            return environment;
        }
#endif

        public static bool CabinEnvelope(string name) =>
            name == "station.gallery.pressure-arc"
            || name == "station.gallery.ceiling-seams"
            || name == "station.habitation.under-walk-fairing";

        public static void VisitModels(
            InteriorAssets assets,
            GameObject station,
            int site,
            int stage,
            Action<GameObject, Func<string, bool>> visit
        )
        {
            if (site == 0)
            {
                if (stage <= 2)
                    visit(assets.Stages[1], name => true);
                if (stage != 2)
                    visit(
                        stage < 2 ? assets.Stages[0] : assets.Gate,
                        name => KeepGatePart(stage, name)
                    );
                // The south plaza pair was installed in 2009, after the tower rebuild.
                if (stage == StageCount - 1)
                    visit(assets.GateGuardians, name => true);
            }
            else
            {
                GameObject full = site == 1 ? station : assets.Court;
                visit(full, name => KeepFullPart(site, stage, name));
                if (site == 1 && stage != 2)
                    visit(assets.Stages[2 * site + (stage >= 3 ? 1 : 0)], name => true);
            }
        }

        private void SetPhysics(NodeId id, bool enabled)
        {
            if (enabled ? !_physical.Add(id) : !_physical.Remove(id))
                return;
            foreach (var collider in _solids[id])
                collider.enabled = enabled;
        }

        public void ShowOnly(NodeId current, HashSet<NodeId> sightlines = null)
        {
            foreach (NodeId id in _loaded)
            {
                var root = _nodes[id].Frame.gameObject;
                SetPhysics(id, id.Equals(current));
                bool active = id.Equals(current) || (sightlines != null && sightlines.Contains(id));
                if (root.activeSelf != active)
                    root.SetActive(active);
            }
        }

        private static bool KeepGatePart(int stage, string name)
        {
            if (stage == 1)
                return !name.Contains("arrow-");
            if (stage == 3)
                return !name.Contains("roof")
                    && !name.Contains("eave")
                    && !name.Contains("name-tablet");
            if (stage == 4)
                return !name.Contains("roof") && !name.Contains("name-tablet");
            return true;
        }

        private static bool KeepFullPart(int site, int stage, string name)
        {
            if (site == 1 && name == M0Corridor.CartridgeId)
                return false;
            if (stage == 2)
                return true;
            if (site == 1)
            {
                // The promenade, pressure hull and glazing register every epoch.
                // The fittings on either side of them change in a readable sequence.
                if (name.StartsWith("station.habitation."))
                {
                    if (name.Contains("stair"))
                        return stage > 0; // Upper landing and its rails arrive with the terraces.
                    if (name.Contains("under-walk") || name.Contains("outer-walk"))
                        return true;
                    if (stage == 0)
                        return false;
                    if (stage == 1)
                        return name.Contains("terraces")
                            || name.Contains("access-")
                            || name.Contains("planter-shells")
                            || name.Contains("rear-corridors")
                            || name == "station.habitation.cabins";
                    if (stage == 3)
                        return name.Contains("cabins")
                            || name.Contains("corridors")
                            || name.Contains("terraces")
                            || name.Contains("balcony-glazing")
                            || name.Contains("access-")
                            || name.Contains("planter-shells");
                    if (stage == 4)
                        return name.Contains("cabins")
                            || name.Contains("corridors")
                            || name.Contains("terraces")
                            || name.Contains("access-");
                    return name.Contains("terraces") || name.Contains("rear-corridors");
                }
                if (name.StartsWith("station.service."))
                    return stage == 1 ? !name.Contains("robot") && !name.Contains("arm-castings")
                        : stage == 3 ? name.Contains("platform") || name.Contains("maintenance-bay")
                        : stage == 4 ? name.Contains("platform")
                        : stage == 5 && name.Contains("platform-braces");
                if (
                    name.Contains("water-circuit")
                    || name.Contains("lit-channel")
                    || name.Contains("entrained-bubbles")
                    || name.Contains("refracted-light")
                )
                    return false;
                return true;
            }
            if (stage == 0 && name == "ruin.tide-court.split-bedding")
                return false;
            if (
                stage < 2
                && (
                    name.Contains("spall")
                    || name.Contains("scree")
                    || name.Contains("fractured")
                    || name.Contains("fault-lips")
                    || name.Contains("broken-coping")
                )
            )
                return false;
            if (stage == 4 && name.Contains("transported-foam"))
                return false;
            return stage != 5
                || !(
                    name.Contains("bridge.deck")
                    || name.Contains("aeration")
                    || name.Contains("transported-foam")
                    || name.Contains("spill-crests")
                );
        }

        // The surveyed damaged court is the common registration datum. The
        // foundation settles vertically during silting and erosion. Stone and
        // its attached details move together while the water and shore stay fixed.
        public static float SettlementDepth(int site, int stage, string name)
        {
            if (site != 2 || stage < 3)
                return 0f;
            switch (name)
            {
                case "ruin.tide-court.east-fin":
                case "ruin.tide-court.middle-fin":
                case "ruin.tide-court.west-fin":
                case "ruin.court.submerged-toes":
                case "ruin.bridge.deck":
                case "ruin.bridge.stair":
                case "ruin.tide-court.broken-coping":
                case "ruin.tide-court.fault-lips":
                case "ruin.tide-court.fractured-iron-lens":
                case "ruin.tide-court.split-bedding":
                case "ruin.tide-court.calcite-scales":
                    return stage == 3 ? .36f
                        : stage == 4 ? .82f
                        : 1.45f;
                default:
                    return 0f;
            }
        }

        internal static bool StationChannelCollision(string name) =>
            name
                is "station.gallery.hatch-floor-plates"
                    or "station.gallery.channel-casings"
                    or "station.gallery.channel-glazing"
                    or "station.gallery.return-hood-1"
                    or "station.gallery.return-hood--1";

#if UNITY_EDITOR
        private static void Add(
            GameObject prefab,
            Transform parent,
            Func<string, bool> keep,
            int site,
            int stage,
            bool intervalRoad,
            Vector3 placementOffset
        )
        {
            GameObject model = UnityEngine.Object.Instantiate(prefab, parent, false);
            // Seat the station's staged frame as one assembly on the side deck.
            model.transform.localPosition += placementOffset;
            foreach (Camera camera in model.GetComponentsInChildren<Camera>(true))
                camera.enabled = false;
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                // The importer can use the GLB filename for a single-node scene.
                if (intervalRoad)
                    renderer.name = "yongdingmen.interval.road-surface";
                string name = renderer.name;
                if (!keep(name))
                {
                    renderer.gameObject.SetActive(false);
                    continue;
                }
                // Bed the paving into the avenue and keep the guardians seated on its surface.
                if (
                    intervalRoad
                    || name == "yongdingmen.reconstruction.visit-plaza"
                    || name.StartsWith(
                        "yongdingmen.reconstruction.guardian-",
                        StringComparison.Ordinal
                    )
                )
                    renderer.transform.position += parent.up * .032f;
                // The fitted graphite tread is a surface plate above the adjacent enamel deck.
                // Their authored tops coincide; seat the plate 12 mm proud to avoid depth fighting.
                if (site == 1 && name == "station.habitation.access-bridge")
                    renderer.transform.position += parent.up * .012f;
                float depth = SettlementDepth(site, stage, name);
                if (depth > 0f)
                    renderer.transform.position -= parent.up * depth;
                var filter = renderer.GetComponent<MeshFilter>();
                if (
                    filter == null
                    || (!Solid(name) && !name.StartsWith("yongdingmen-tower-absent"))
                )
                    continue;
                renderer.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
            }
        }

        private static bool Solid(string name)
        {
            if (
                name.Contains("exterior")
                || name.Contains("tidal-flow")
                || name.Contains("foliage")
                || name.Contains("glazing-gaskets")
                || name.Contains("water-circuit")
                || name.Contains("lit-channel")
            )
                return false;
            if (name.StartsWith("yongdingmen."))
                return true;
            if (name.StartsWith("ruin."))
                return name.Contains("processional")
                    || name.Contains("bridge.")
                    || name.Contains("pool-bed")
                    || name.Contains("carved-bed")
                    || name.Contains("-fin")
                    || name.Contains("intertidal-bank")
                    || name.Contains("overflow-sills");
            // The glass covers and square return hoods close the channels at deck height.
            if (StationChannelCollision(name))
                return true;
            return name.Contains("promenade")
                || name.Contains("pressure-arc")
                || name.Contains("panorama-glass")
                || name.Contains("rail")
                || name.Contains("walk")
                || name.Contains("access-bridge")
                || name.Contains("rear-corridors")
                || name.Contains("stairs")
                || name.Contains("deck")
                || name.Contains("terraces")
                || name.Contains("cabins")
                || name.Contains("pressure-channel")
                || name.Contains("keel");
        }
#endif
    }
}
