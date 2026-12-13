using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    // A crossing shows the live destination registered to its six metric faces.
    // The older single-plane doorway uses rigid camera mapping.
    public sealed class HistoryPeek : MonoBehaviour
    {
        public int Site,
            Stage;
        public Vector2 Size;
        public bool Volume;
        public Vector3 ExhibitOffset;
        public float ExhibitScale = 1f;
        public NodeId Target => DestinationHistory.Id(Site, Stage);
        public int RenderedFrames { get; private set; }
        public Camera SceneCamera { get; private set; }
        public Vector3 DestinationEye { get; private set; }
        public Quaternion DestinationRotation { get; private set; }
        private MeshRenderer _glass;
        private Light _reflected;
        private Material _material;
        private RenderTexture _texture;

        public void CreateSurface(Material portal)
        {
            var plane = GameObject.CreatePrimitive(
                Volume ? PrimitiveType.Cube : PrimitiveType.Quad
            );
            plane.name = "Sight through opening";
            plane.transform.SetParent(transform, false);
            plane.transform.localPosition = Volume ? Vector3.zero : Vector3.forward * 0.19f;
            plane.transform.localScale = Volume
                ? ReferenceFiberLayout.SliceHalf * 2f - Vector3.one * .025f
                : new Vector3(Size.x, Size.y, 1);
            plane.layer = PortalView.SurfaceLayer;
            plane.GetComponent<Collider>().enabled = false;
            _glass = plane.GetComponent<MeshRenderer>();
            _glass.shadowCastingMode = ShadowCastingMode.Off;
            _glass.receiveShadows = false;
            _glass.enabled = false;
            _reflected = new GameObject("缝边的反射光").AddComponent<Light>();
            _reflected.transform.SetParent(transform, false);
            _reflected.transform.localPosition = Vector3.back * .85f;
            _reflected.type = LightType.Point;
            _reflected.range = 6.5f;
            _reflected.intensity = 1.3f;
            _reflected.color =
                Site == 0 ? new Color(1, .79f, .57f)
                : Site == 1 ? new Color(.73f, .86f, 1)
                : new Color(.65f, .83f, .84f);
            _reflected.enabled = false;
            _material = new Material(portal);
            if (Volume)
            {
                // The complete destination draws before the two transmissive fiber layers.
                _material.renderQueue = (int)RenderQueue.Transparent - 10;
                _material.SetInt("_FaceCull", (int)CullMode.Front);
                _material.SetFloat("_CrossedVolume", 1);
                if (Site == 0)
                {
                    float grade =
                        DestinationEnvironment.GateGrade - DestinationHistory.SpaceOrigin(0).y;
                    float road = (grade - ExhibitOffset.y) * ExhibitScale;
                    _material.SetFloat("_CutGrade", road);
                    Vector3 size = plane.transform.localScale;
                    float bottom = -.5f * size.y;
                    if (road > bottom)
                    {
                        var earth = gameObject.AddComponent<BoxCollider>();
                        earth.center = Vector3.up * ((road + bottom) * .5f);
                        earth.size = new Vector3(size.x, road - bottom, size.z);
                    }
                }
                UpdateBeamOrigin();
                _material.SetVector("_SliceHalf", ReferenceFiberLayout.SliceHalf);
                _material.SetVector("_BoxSize", plane.transform.localScale);
                _material.SetVector("_BundleA", Site == 2 ? Vector3.up : Vector3.right);
                _material.SetVector("_BundleB", Site == 0 ? Vector3.up : Vector3.forward);
            }
            _glass.sharedMaterial = _material;
        }

        internal void UpdateBeamOrigin()
        {
            if (_material != null && Volume)
                _material.SetVector(
                    "_BeamOrigin",
                    Quaternion.Inverse(transform.rotation) * transform.position
                );
        }

        // The recording probe isolates each optical layer at the same player pose.
        internal void SetStrandsForInspection(float first, float second, float sceneLighting)
        {
            _material.SetVector("_StrandMix", new Vector4(first, second, sceneLighting, 0));
        }

        public bool Visible(Camera main, Plane[] frustum)
        {
            if (_glass == null)
                return false;
            Vector3 to = transform.position - main.transform.position;
            if (Volume)
                return GeometryUtility.TestPlanesAABB(frustum, _glass.bounds);
            return to.sqrMagnitude < 15 * 15
                && Vector3.Dot(to, transform.forward) > 0.1f
                && GeometryUtility.TestPlanesAABB(frustum, _glass.bounds);
        }

        // A fixed similarity places the station aperture inside the occupied pressure hull.
        // All directions and every distance use the same scale for a given site.
        internal float MetresScale =>
            !Volume ? ExhibitScale
            : Site == 1 ? 8.5f
            : Site == 2 ? 6.35f
            : ExhibitScale;

        internal void InvalidateWorld() => _faces?.Invalidate();

        public Quaternion Mapping => DestinationRotation * Quaternion.Inverse(transform.rotation);

        public Vector3 MapPoint(Vector3 position) =>
            DestinationEye + Mapping * (position - transform.position) / MetresScale;

        public Vector3 ExhibitPoint(Vector3 world) =>
            transform.position
            + Quaternion.Inverse(Mapping) * (world - DestinationEye) * MetresScale;

        private DestinationFaceViews _faces;

        // A fully covered aperture needs no camera. Projected convex quads permit
        // a conservative test without a GPU readback or sampling visibility rays.
        private struct ScreenFace
        {
            public Vector2 a,
                b,
                c,
                d;
            public float minX,
                maxX,
                minY,
                maxY,
                farDepth;

            private static float Side(Vector2 a, Vector2 b, Vector2 p) =>
                (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

            private static bool InsideEdge(Vector2 a, Vector2 b, Vector2 p)
            {
                float distance = Side(a, b, p);
                return distance > 0 && distance * distance > (b - a).sqrMagnitude;
            }

            public bool Contains(Vector2 p) =>
                InsideEdge(a, b, p)
                && InsideEdge(b, c, p)
                && InsideEdge(c, d, p)
                && InsideEdge(d, a, p);

            public static ScreenFace From(
                Vector2 a,
                Vector2 b,
                Vector2 c,
                Vector2 d,
                float farDepth
            )
            {
                if (Side(a, b, c) < 0)
                    (b, d) = (d, b);
                return new ScreenFace
                {
                    a = a,
                    b = b,
                    c = c,
                    d = d,
                    farDepth = farDepth,
                    minX = Mathf.Min(Mathf.Min(a.x, b.x), Mathf.Min(c.x, d.x)),
                    maxX = Mathf.Max(Mathf.Max(a.x, b.x), Mathf.Max(c.x, d.x)),
                    minY = Mathf.Min(Mathf.Min(a.y, b.y), Mathf.Min(c.y, d.y)),
                    maxY = Mathf.Max(Mathf.Max(a.y, b.y), Mathf.Max(c.y, d.y)),
                };
            }
        }

        private static readonly List<ScreenFace> CoveringFaces = new();
        private static bool _collectCover;
        internal static int CoveredFaces { get; private set; }

        internal static void BeginFaceCulling()
        {
            CoveringFaces.Clear();
            CoveredFaces = 0;
            _collectCover = !DestinationFaceViews.ReferenceRendering;
        }

        internal static void EndFaceCulling() => _collectCover = false;

        private float ProjectedFaceSize(
            Camera main,
            int axis,
            float side,
            bool testCover = false,
            bool registerCover = false
        )
        {
            // Project the exact rasterised cube, slightly inset from its physics volume.
            var half = DestinationFaceViews.ReferenceRendering
                ? ReferenceFiberLayout.SliceHalf
                : _glass.transform.localScale * .5f;
            int u = axis == 0 ? 2 : 0,
                v = axis == 1 ? 2 : 1;
            var pivot = Vector3.zero;
            pivot[axis] = side * half[axis];
            var right = Vector3.zero;
            var up = Vector3.zero;
            right[u] = half[u];
            up[v] = half[v];
            Vector3 ScreenPoint(Vector3 local) =>
                main.WorldToScreenPoint(transform.TransformPoint(local));
            var a = ScreenPoint(pivot - right - up);
            var b = ScreenPoint(pivot + right - up);
            var c = ScreenPoint(pivot + right + up);
            var e = ScreenPoint(pivot - right + up);
            if (Mathf.Max(Mathf.Max(a.z, b.z), Mathf.Max(c.z, e.z)) <= main.nearClipPlane)
                return 0;
            if (Mathf.Min(Mathf.Min(a.z, b.z), Mathf.Min(c.z, e.z)) <= main.nearClipPlane)
                return Mathf.Max(main.pixelWidth, main.pixelHeight);
            if (
                Mathf.Max(Mathf.Max(a.x, b.x), Mathf.Max(c.x, e.x)) < 0
                || Mathf.Min(Mathf.Min(a.x, b.x), Mathf.Min(c.x, e.x)) > main.pixelWidth
                || Mathf.Max(Mathf.Max(a.y, b.y), Mathf.Max(c.y, e.y)) < 0
                || Mathf.Min(Mathf.Min(a.y, b.y), Mathf.Min(c.y, e.y)) > main.pixelHeight
            )
                return 0;
            if (testCover && _collectCover)
            {
                // The portal shader writes depth from the BACK of its box. Require
                // the entire nearer box to precede the candidate's nearest point.
                float nearDepth = Mathf.Min(Mathf.Min(a.z, b.z), Mathf.Min(c.z, e.z));
                Vector3 thickness = Vector3.zero;
                thickness[axis] = 2f * half[axis];
                float farDepth =
                    Mathf.Max(Mathf.Max(a.z, b.z), Mathf.Max(c.z, e.z))
                    + Mathf.Abs(
                        Vector3.Dot(main.transform.forward, transform.TransformVector(thickness))
                    );
                var candidate = ScreenFace.From(a, b, c, e, farDepth);
                foreach (var cover in CoveringFaces)
                {
                    if (
                        nearDepth <= cover.farDepth + .02f
                        || candidate.minX <= cover.minX
                        || candidate.maxX >= cover.maxX
                        || candidate.minY <= cover.minY
                        || candidate.maxY >= cover.maxY
                    )
                        continue;
                    if (
                        cover.Contains(a)
                        && cover.Contains(b)
                        && cover.Contains(c)
                        && cover.Contains(e)
                    )
                    {
                        CoveredFaces++;
                        return 0;
                    }
                }
                // Ignore subpixel and near/far-clipped occluders.
                if (
                    registerCover
                    && farDepth < main.farClipPlane
                    && candidate.maxX - candidate.minX >= 64
                    && candidate.maxY - candidate.minY >= 64
                )
                    CoveringFaces.Add(candidate);
            }
            float aspect = half[u] / half[v];
            float w = Mathf.Max(Vector2.Distance(a, b), Vector2.Distance(c, e));
            float h = Mathf.Max(Vector2.Distance(a, e), Vector2.Distance(b, c));
            float demand = Mathf.Max(w * Mathf.Max(1, 1 / aspect), h * Mathf.Max(1, aspect));
            return demand;
        }

        private void ShowFaces(Camera main, NodeSpace node, int resolution)
        {
            if (_faces == null)
                _faces = gameObject.AddComponent<DestinationFaceViews>();
            var eye = transform.InverseTransformPoint(main.transform.position);
            var half = ReferenceFiberLayout.SliceHalf;
            bool inside =
                Mathf.Abs(eye.x) <= half.x
                && Mathf.Abs(eye.y) <= half.y
                && Mathf.Abs(eye.z) <= half.z;
            float best = float.NegativeInfinity;
            for (int face = 0; face < 6; face++)
            {
                int axis = face / 2;
                float depth = eye[axis] * (face % 2 == 0 ? 1 : -1) / half[axis];
                if (!inside && depth < .999f)
                    continue;
                float demand = ProjectedFaceSize(main, axis, face % 2 == 0 ? 1 : -1, true, !inside);
                if (demand <= 0)
                    continue;
                int cap = resolution <= 512 ? 1280 : 2048;
                int quantum = DestinationFaceViews.ReferenceRendering ? 128 : 64;
                int minimum = DestinationFaceViews.ReferenceRendering ? 256 : 64;
                int pixels = Mathf.Clamp(
                    Mathf.CeilToInt(demand * 1.12f / quantum) * quantum,
                    minimum,
                    cap
                );
                var cam = _faces.Acquire(
                    this,
                    node.Frame,
                    face,
                    pixels,
                    eye / MetresScale,
                    inside,
                    resolution <= 512
                );
                _material.SetTexture(DestinationFaceViews.Textures[face], cam.targetTexture);
                if (depth >= best)
                {
                    best = depth;
                    SceneCamera = cam;
                }
            }
            _glass.enabled = true;
        }

        internal void ReadFaceDetail(
            Camera main,
            Vector3 contact,
            out float demand,
            out int resolution
        )
        {
            var point = transform.InverseTransformPoint(contact);
            var half = ReferenceFiberLayout.SliceHalf;
            var normal = new Vector3(
                Mathf.Abs(point.x) / half.x,
                Mathf.Abs(point.y) / half.y,
                Mathf.Abs(point.z) / half.z
            );
            int axis =
                normal.x >= normal.y && normal.x >= normal.z ? 0
                : normal.y >= normal.z ? 1
                : 2;
            int face = axis * 2 + (point[axis] >= 0 ? 0 : 1);
            var tex = _material.GetTexture(DestinationFaceViews.Textures[face]);
            demand = ProjectedFaceSize(main, axis, Mathf.Sign(point[axis]));
            resolution = tex == null ? 0 : Mathf.Max(tex.width, tex.height);
        }

        public void Show(Camera main, NodeSpace node, Vector3 anchor, Vector3 focus, int resolution)
        {
            DestinationEye = node.Frame.TransformPoint(
                anchor
                    + (
                        Volume
                            ? DestinationHistory.SpaceRotation(Site) * ExhibitOffset
                            : Vector3.zero
                    )
            );
            DestinationRotation =
                node.Frame.rotation
                * (
                    Volume
                        ? DestinationHistory.SpaceRotation(Site)
                        : Quaternion.LookRotation(focus - anchor, Vector3.up)
                );
            if (Volume && Site == 1)
                DestinationEye = node.Frame.TransformPoint(new Vector3(-2, 6.35f, -4));
            else if (Volume && Site == 2)
                DestinationEye = node.Frame.TransformPoint(new Vector3(.9f, 6.7f, -5.8f));
            if (_glass == null)
                return;
            if (Volume)
            {
                ShowFaces(main, node, resolution);
                return;
            }
            if (SceneCamera == null)
            {
                SceneCamera = new GameObject("Destination view " + Target).AddComponent<Camera>();
                SceneCamera.transform.SetParent(transform, false);
                SceneCamera.clearFlags = CameraClearFlags.SolidColor;
                SceneCamera.depth = -15;
                SceneCamera.allowMSAA = false;
                SceneCamera.cullingMask = ~((1 << PortalView.SurfaceLayer) | (1 << ExplorerHands.RenderLayer));
                RenderPipelineManager.endCameraRendering += Rendered;
            }
            int height = Mathf.Max(1, Mathf.RoundToInt(resolution / main.aspect));
            if (_texture == null || _texture.width != resolution || _texture.height != height)
            {
                ReleaseTexture();
                _texture = RenderTexture.GetTemporary(
                    resolution,
                    height,
                    24,
                    RenderTextureFormat.ARGB32
                );
                _texture.name = "View into " + Target;
                _texture.filterMode = FilterMode.Bilinear;
                SceneCamera.targetTexture = _texture;
                _material.SetTexture("_PortalTexture", _texture);
            }
            SceneCamera.enabled = true;
            _reflected.enabled = !Volume;
            _glass.enabled = true;
            SceneCamera.backgroundColor =
                Volume && Site == 1
                    ? new Color(.14f, .17f, .19f, 1)
                    : DestinationEnvironment.Haze(Site);
            SceneCamera.transform.SetPositionAndRotation(
                MapPoint(main.transform.position),
                Mapping * main.transform.rotation
            );
            SceneCamera.fieldOfView = main.fieldOfView;
            SceneCamera.aspect = main.aspect;
            SceneCamera.nearClipPlane = 0.04f;
            SceneCamera.farClipPlane = Site == 1 ? 2050 : 148;
            SceneCamera.ResetProjectionMatrix();
            var normal = SceneCamera.worldToCameraMatrix.MultiplyVector(
                DestinationRotation * Vector3.forward
            );
            var point = SceneCamera.worldToCameraMatrix.MultiplyPoint(
                DestinationEye + DestinationRotation * Vector3.forward * 0.21f
            );
            SceneCamera.projectionMatrix = SceneCamera.CalculateObliqueMatrix(
                new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(point, normal))
            );
        }

        public void Hide()
        {
            if (!Volume && SceneCamera != null)
                SceneCamera.enabled = false;
            if (_glass != null)
                _glass.enabled = false;
            if (_reflected != null)
                _reflected.enabled = false;
            if (_texture != null)
                ReleaseTexture();
        }

        private void Rendered(ScriptableRenderContext _, Camera cam)
        {
            if (cam == SceneCamera)
                RenderedFrames++;
        }

        private void ReleaseTexture()
        {
            if (_texture == null)
                return;
            if (SceneCamera != null)
                SceneCamera.targetTexture = null;
            RenderTexture.ReleaseTemporary(_texture);
            _texture = null;
        }

        private void OnDisable() => Hide();

        private void OnDestroy()
        {
            RenderPipelineManager.endCameraRendering -= Rendered;
            ReleaseTexture();
            if (_material != null)
                Destroy(_material);
        }
    }
}
