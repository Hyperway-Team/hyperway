using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    public sealed class HistoryJunction : MonoBehaviour
    {
        public const float Spacing = 20f,
            LaneSpacing = Spacing,
            BaySpacing = Spacing;
        public const int Bands = 6;
        public const float SightRange = 260f;
        public const float Repeat = 2 * Spacing;
        public static readonly string[] Places = { "yongdingmen", "station", "ruin" };
        public static readonly string[] Labels = { "永定门", "轨道栖居站", "听潮庭" };
        public static readonly string[] Fabric =
        {
            "yongdingmen.original.pavilion-bay-4",
            "station.gallery.porthole-rib.operational",
            "ruin.tide-court.west-fin",
        };

        // A rigid tilt makes the vertical history readable from the initial approach.
        public static readonly Quaternion Basis = Quaternion.Euler(-9, 13, -8);
        private static readonly Quaternion[] Axes =
        {
            Quaternion.identity,
            Quaternion.LookRotation(Vector3.right, Vector3.forward),
            Quaternion.LookRotation(Vector3.up, Vector3.right),
        };
        private readonly List<HistoryPeek> _peeks = new List<HistoryPeek>();
        private readonly List<float> _depths = new List<float>();
        private readonly HistoryPeek[] _studies = new HistoryPeek[3];
        private Transform _fabric;
        private long _periodX,
            _periodY,
            _periodZ;
        private Vector3 Offset =>
            new Vector3(_periodX * Repeat, _periodY * Repeat, _periodZ * Repeat);
        private bool _shifted;

        public Vector3 ShiftIfNeeded(Vector3 eye)
        {
            if (Layout != null)
                return Layout.Rebase(eye);
            var local = Quaternion.Inverse(Basis) * transform.InverseTransformPoint(eye);
            if (Mathf.Max(Mathf.Abs(local.x), Mathf.Abs(local.y), Mathf.Abs(local.z)) < Repeat * 12)
                return Vector3.zero;
            var periods = Vector3Int.RoundToInt(local / Repeat);
            _periodX += periods.x;
            _periodY += periods.y;
            _periodZ += periods.z;
            _shifted = true;
            return transform.TransformVector(Basis * ((Vector3)periods * Repeat));
        }

        public Vector3 ResetOffset()
        {
            if (Layout != null)
                return Layout.ResetAddress();
            var shift = transform.TransformVector(Basis * Offset);
            _periodX = _periodY = _periodZ = 0;
            _shifted = true;
            return shift;
        }

        public IReadOnlyList<HistoryPeek> Peeks => Layout != null ? Layout.Views : _peeks;
        public Transform VisibleFabric => _fabric;

        public static Quaternion BankRotation(int site) => Basis * Axes[site];

        public Vector3 Point(int site, float x, float y, float z) =>
            transform.TransformPoint(Basis * (Axes[site] * new Vector3(x, y, z) - Offset))
            - (Layout != null ? Layout.OriginOffset : Vector3.zero);

        public Vector3 Local(int site, Vector3 p) =>
            Quaternion.Inverse(Axes[site])
            * (
                Quaternion.Inverse(Basis)
                    * transform.InverseTransformPoint(
                        p + (Layout != null ? Layout.OriginOffset : Vector3.zero)
                    )
                + Offset
            );

        public int NearestSite(Vector3 point)
        {
            if (Layout != null && Local(0, point).sqrMagnitude > 45f * 45f)
            {
                var nearestView = Layout.ClosestSpace(point);
                if (
                    nearestView != null
                    && (nearestView.transform.position - point).sqrMagnitude
                        < ReferenceFiberLayout.SliceHalf.sqrMagnitude
                )
                    return nearestView.Site;
            }
            float best = float.PositiveInfinity;
            int nearest = 0;
            for (int i = 0; i < 3; i++)
            {
                var p = Local(i, point);
                float dx = Mathf.Min(Mathf.Abs(p.x), Mathf.Abs(p.x - LaneSpacing));
                float distance = dx * dx + p.y * p.y;
                if (distance < best)
                {
                    best = distance;
                    nearest = i;
                }
            }
            return nearest;
        }

        // The three sets of parallels meet pairwise on alternating offsets.
        // Z meets Y at one level and X at the next. No site is a triple crossing.
        public static bool HasStrand(int site, int a, int b) => (((a ^ b) & 1) == 0) == (site != 2);

        public static Vector3 Knot(int site) =>
            new Vector3(site == 0 ? 1 : -1, site == 2 ? -1 : 1, site == 1 ? 1 : -1) * Spacing * .5f;

        private static Vector3 Window(int site)
        {
            Vector3 center = Knot(site);
            if (site == 0)
                return center - Vector3.right * 4.56f;
            if (site == 1)
                return center - Vector3.forward * 4.56f;
            return center + Vector3.up * 4.59f;
        }

        public HistoryPeek AimedAt(Camera view) =>
            AimedAt(new Ray(view.transform.position, view.transform.forward));

        internal HistoryPeek AimedAt(Ray ray)
        {
            if (Layout != null)
                return Layout.TargetSpace(ray);
            foreach (var peek in _peeks)
            {
                var f = peek.transform;
                float cosine = Vector3.Dot(ray.direction, f.forward);
                if (cosine < .35f)
                    continue;
                float distance = Vector3.Dot(f.position - ray.origin, f.forward) / cosine;
                if (distance < 0 || distance > 10)
                    continue;
                var p = f.InverseTransformPoint(ray.GetPoint(distance));
                if (Mathf.Abs(p.x) < peek.Size.x * .5f && Mathf.Abs(p.y) < peek.Size.y * .5f)
                    return peek;
            }
            return null;
        }

        public HistoryPeek Study(int site) => _studies[site];

        public Vector3 WallEye(int site, float along)
        {
            var f = Study(site).transform;
            return f.position
                - f.forward * 2.35f
                + f.right * (along * .73f - .28f)
                - Vector3.up * .75f;
        }

        public Vector3 WallLook(int site, float along) =>
            WallEye(site, along) + Vector3.up * .75f + Study(site).transform.forward * 8;

        public void Follow(Vector3 observer)
        {
            if (Layout != null)
            {
                Layout.Follow(observer);
                return;
            }
            var local = Quaternion.Inverse(Basis) * transform.InverseTransformPoint(observer);
            var center =
                new Vector3(
                    Mathf.Round(local.x / Repeat),
                    Mathf.Round(local.y / Repeat),
                    Mathf.Round(local.z / Repeat)
                ) * Repeat;
            if (!_shifted && (_fabric.localPosition - Basis * center).sqrMagnitude < .001f)
                return;
            _shifted = false;
            _fabric.localPosition = Basis * center;
            for (int i = 0; i < _peeks.Count; i++)
            {
                var peek = _peeks[i];
                peek.Stage = DestinationHistory.StageAt(
                    peek.Site,
                    _depths[i] + (Quaternion.Inverse(Axes[peek.Site]) * (center + Offset)).z
                );
            }
        }

        public ReferenceFiberLayout Layout { get; private set; }
        internal BeamLightField BeamLight { get; private set; }

        public void Build(InteriorAssets assets, GameObject station)
        {
            if (
                assets.SceneSlices != null
                && assets.SceneSlices.Length == Places.Length * DestinationHistory.StageCount
            )
            {
                Layout = new GameObject("回廊光束").AddComponent<ReferenceFiberLayout>();
                _fabric = Layout.transform;
                _fabric.SetParent(transform, false);
                Layout.Build(assets.FiberMaterial);
                Layout.BuildSlices(assets.SceneSlices);
                if (assets.BeamLight != null)
                {
                    BeamLight = Layout.gameObject.AddComponent<BeamLightField>();
                    BeamLight.Build(assets.BeamLight, Layout);
                }
                return;
            }
            _fabric = new GameObject("相接的场景实物与历史延伸").transform;
            _fabric.SetParent(transform, false);
            _fabric.localRotation = Basis;
            var sources = assets
                .Stages.Concat(new[] { assets.Gate, station, assets.Court })
                .SelectMany(model => model.GetComponentsInChildren<Renderer>(true))
                .ToLookup(v => v.name);
            float far = Bands * Spacing;
            for (int site = 0; site < 3; site++)
            {
                var frame = new GameObject(Labels[site]).transform;
                frame.SetParent(_fabric, false);
                frame.localRotation = Axes[site];
                var mesh = assets.Walls[site];
                Material[] mats = sources[mesh.name].First().sharedMaterials;
                for (int a = -Bands; a < Bands; a++)
                for (int b = -Bands; b < Bands; b++)
                {
                    if (!HasStrand(site, a, b))
                        continue;
                    var pos = new Vector3((a + .5f) * Spacing, (b + .5f) * Spacing, 0);
                    var go = new GameObject(mesh.name);
                    go.transform.SetParent(frame, false);
                    go.transform.localPosition = pos;
                    go.AddComponent<MeshFilter>().sharedMesh =
                        (Mathf.Abs(a + .5f) > 2.4f || Mathf.Abs(b + .5f) > 2.4f)
                            ? assets.Walls[6 + site]
                            : mesh;
                    var render = go.AddComponent<MeshRenderer>();
                    render.sharedMaterials = mats;
                    render.shadowCastingMode = ShadowCastingMode.Off;
                    // Collider lies inside the continuous solid core of the swept profile.
                    go.AddComponent<MeshCollider>().sharedMesh = mesh;
                    var solid = go.AddComponent<BoxCollider>();
                    solid.size = new Vector3(7.86f, 7.86f, far * 2);
                }
                // Last visible strata are carried outside the fog distance on each
                // shift. They enclose the render volume and are never an end to travel.
                foreach (int sign in new[] { -1, 1 })
                {
                    Draw(
                        frame,
                        "远处的" + mesh.name,
                        assets.Walls[3 + site],
                        mats,
                        Vector3.forward * far * sign,
                        Quaternion.Euler(0, sign > 0 ? 180 : 0, 0)
                    );
                }
                for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                for (int k = -1; k <= 1; k++)
                {
                    // The ordinary site's openwork meets a transverse material band;
                    // the centre of every opening remains clear in all six directions.
                    Vector3 window = Window(site) + Axes[site] * new Vector3(i, j, k) * Repeat;
                    var f = new GameObject(Places[site] + "/" + i + "/" + j + "/" + k).transform;
                    f.SetParent(frame, false);
                    f.localPosition = Quaternion.Inverse(Axes[site]) * window;
                    var normal =
                        site == 0 ? Vector3.right
                        : site == 1 ? Vector3.forward
                        : Vector3.down;
                    // Both tangents of this shared plane are the actual strand directions.
                    var up = site == 2 ? Vector3.forward : Vector3.up;
                    f.rotation = Basis * Quaternion.LookRotation(normal, up);
                    float z = f.localPosition.z;
                    var peek = f.gameObject.AddComponent<HistoryPeek>();
                    peek.Site = site;
                    peek.Stage = DestinationHistory.StageAt(site, z);
                    peek.Size = ObservationBay.Size(site);
                    _peeks.Add(peek);
                    _depths.Add(z);
                    if (i == 0 && j == 0 && k == 0)
                        _studies[site] = peek;
                }
            }
        }

        internal static void Draw(
            Transform parent,
            string id,
            Mesh mesh,
            Material[] materials,
            Vector3 offset,
            Quaternion rotation
        )
        {
            var go = new GameObject(id);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = offset;
            go.transform.localRotation = rotation;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }
    }
}
