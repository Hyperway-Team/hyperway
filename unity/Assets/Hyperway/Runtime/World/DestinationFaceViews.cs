using System.Collections.Generic;
using UnityEngine;

namespace Hyperway.World
{
    // The six apertures of a crossing share one physical eye in destination coordinates.
    // Each face clips the same pinhole perspective at its own entry plane.
    [DefaultExecutionOrder(450)]
    public sealed class DestinationFaceViews : MonoBehaviour
    {
        private readonly Camera[] _cameras = new Camera[6];
        private readonly int[] _lastUsed = new int[6];
        private readonly int[] _requested = new int[6];
        private readonly int[] _lastLargeDemand = new int[6];
        private readonly float[] _nextRefresh = new float[6];
        private readonly int[] _immediate = new int[6];
        private static readonly List<(DestinationFaceViews owner, int face)> Due = new();
        private static int _queueFrame = -1;
        private readonly float[] _intervals = new float[6];
        private DestinationEnvironment _environment;
        private static float _refreshCredit;

        // Reproduce the previous renderer in the same executable for paired measurements.
        internal static readonly bool ReferenceRendering =
            System.Array.IndexOf(
                System.Environment.GetCommandLineArgs(),
                "--reference-crossing-rendering"
            ) >= 0;
        private static readonly HashSet<Camera> FaceCameras = new();

        internal static bool IsWorldFace(Camera camera) => FaceCameras.Contains(camera);

        internal void Invalidate()
        {
            for (int face = 0; face < 6; face++)
                _nextRefresh[face] = float.NegativeInfinity;
        }

        private static float Interval(
            int site,
            int pixels,
            bool cloudVisible,
            bool moving,
            bool low
        )
        {
            if (ReferenceRendering)
                return pixels < 640 ? .25f
                    : site == 2 ? .05f
                    : .125f;
            // No sky animation in the sealed cabin. In the gate shader the moving
            // cloud term is exactly zero on or below the horizon.
            if (!moving && (site == 1 || site == 0 && !cloudVisible))
                return float.PositiveInfinity;
            if (!moving && site == 0)
                return pixels >= 640 ? (low ? 1f : .55f) : (low ? 2f : 1.2f);
            // Tidal water is shader-animated even without an Animator.
            if (pixels >= 640)
                return low ? .10f : .05f;
            if (pixels >= 320)
                return low ? .32f : .16f;
            return low ? .8f : .45f;
        }

        private float Priority(int face) =>
            (Time.unscaledTime - _nextRefresh[face]) / _intervals[face];

        private void Refresh(int face)
        {
            _cameras[face].enabled = true;
            _nextRefresh[face] = Time.unscaledTime + _intervals[face];
        }

        // Diagnostic control at a stationary pose. First-use, resize and translation
        // still produce real pixels immediately; only time-driven world redraws stop.
        internal static bool HoldTimedRefresh { get; set; }

        internal static void RefreshVisible(bool low)
        {
            if (_queueFrame != Time.frameCount)
                return;
            if (HoldTimedRefresh)
            {
                Due.Clear();
                return;
            }
            // Timed redraws are budgeted per second. Eye changes, invalidation and
            // newly exposed faces bypass this budget so registration stays immediate.
            if (!ReferenceRendering)
                _refreshCredit = Mathf.Min(
                    2f,
                    _refreshCredit + Time.unscaledDeltaTime * (low ? 15f : 30f)
                );
            int remaining = ReferenceRendering
                ? 2
                : Mathf.Min(low ? 1 : 2, Mathf.FloorToInt(_refreshCredit));
            if (remaining == 0)
            {
                Due.Clear();
                return;
            }
            Due.Sort((a, b) => b.owner.Priority(b.face).CompareTo(a.owner.Priority(a.face)));
            foreach (var (owner, face) in Due)
            {
                if (owner._immediate[face] == Time.frameCount)
                    continue;
                owner.Refresh(face);
                if (!ReferenceRendering)
                    _refreshCredit -= 1f;
                if (--remaining == 0)
                    break;
            }
            Due.Clear();
        }

        internal static readonly int[] Textures =
        {
            Shader.PropertyToID("_FacePX"),
            Shader.PropertyToID("_FaceNX"),
            Shader.PropertyToID("_FacePY"),
            Shader.PropertyToID("_FaceNY"),
            Shader.PropertyToID("_FacePZ"),
            Shader.PropertyToID("_FaceNZ"),
        };

        internal Camera Acquire(
            HistoryPeek opening,
            Transform world,
            int face,
            int resolution,
            Vector3 eye,
            bool inside,
            bool low
        )
        {
            int site = opening.Site;
            int axis = face / 2;
            float side = face % 2 == 0 ? 1f : -1f;
            var half = ReferenceFiberLayout.SliceHalf / opening.MetresScale;
            int u = axis == 0 ? 2 : 0,
                v = axis == 1 ? 2 : 1;
            float aspect = half[u] / half[v];
            var cam = _cameras[face];
            if (cam == null)
            {
                cam = new GameObject(
                    "World beyond " + opening.Target + " face " + face
                ).AddComponent<Camera>();
                cam.transform.SetParent(world, false);
                cam.enabled = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = DestinationEnvironment.Haze(site);
                cam.cullingMask = 1 << DestinationHistory.RenderLayer(site, opening.Stage);
                cam.allowMSAA = false;
                cam.depth = -15;
                _cameras[face] = cam;
                FaceCameras.Add(cam);
            }
            Vector3 outward = Vector3.zero;
            outward[axis] = side;
            var right =
                axis == 0 ? Vector3.forward * side
                : axis == 1 ? Vector3.right
                : Vector3.left * side;
            var up = axis == 1 ? Vector3.forward * side : Vector3.up;
            if (inside)
                right = -right;
            var forward = inside ? outward : -outward;
            Quaternion rotation = opening.DestinationRotation;
            Vector3 position = opening.DestinationEye + rotation * eye;
            var relative = outward * half[axis] - eye;
            float distance = Mathf.Max(.0005f, Vector3.Dot(relative, forward));
            float near = inside ? .003f : distance;
            float far = distance + 2800;
            float factor = near / distance;
            float x = Vector3.Dot(relative, right),
                y = Vector3.Dot(relative, up);
            // Project through the physical corners. The texture contains the correctly
            // displaced rays even when viewed from an edge or across two faces.
            bool viewpointChanged =
                (cam.transform.position - position).sqrMagnitude > .000001f
                || Vector3.Dot(cam.transform.forward, rotation * forward) < .99999f;
            cam.transform.SetPositionAndRotation(
                position,
                rotation * Quaternion.LookRotation(forward, up)
            );
            cam.nearClipPlane = near;
            cam.farClipPlane = far;
            cam.aspect = aspect;
            cam.projectionMatrix = Matrix4x4.Frustum(
                (x - half[u]) * factor,
                (x + half[u]) * factor,
                (y - half[v]) * factor,
                (y + half[v]) * factor,
                near,
                far
            );
            int frame = Time.frameCount;
            bool first = _lastUsed[face] != frame;
            _requested[face] = first ? resolution : Mathf.Max(resolution, _requested[face]);
            var tex = cam.targetTexture;
            int size = tex != null ? Mathf.Max(tex.width, tex.height) : 0;
            if (2 * _requested[face] >= size)
                _lastLargeDemand[face] = frame;
            bool resize =
                size < _requested[face]
                || (size > 2 * _requested[face] && frame - _lastLargeDemand[face] > 90);
            if (resize)
            {
                int width = Mathf.RoundToInt(_requested[face] * Mathf.Min(1, aspect));
                int height = Mathf.RoundToInt(_requested[face] / Mathf.Max(1, aspect));
                if (tex == null)
                {
                    tex = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
                    tex.filterMode = FilterMode.Bilinear;
                    tex.wrapMode = TextureWrapMode.Clamp;
                }
                else
                {
                    cam.targetTexture = null;
                    tex.Release();
                    tex.width = width;
                    tex.height = height;
                }
                tex.Create();
                cam.targetTexture = tex;
                cam.aspect = aspect;
                _lastLargeDemand[face] = frame;
            }
            bool reusedAfterHiding = !ReferenceRendering && _lastUsed[face] < frame - 1;
            bool wasStatic = float.IsPositiveInfinity(_intervals[face]);
            bool moving = false;
            bool cloudVisible = false;
            if (!ReferenceRendering)
            {
                if (!_environment)
                    _environment = world.GetComponentInChildren<DestinationEnvironment>(true);
                moving = !_environment || _environment.HasLiveMotion();
                if (site == 0)
                {
                    // Maximum Y of the four unnormalised rays into this face.
                    float upperRay =
                        (rotation * relative).y
                        + Mathf.Abs((rotation * right).y) * half[u]
                        + Mathf.Abs((rotation * up).y) * half[v];
                    cloudVisible = upperRay > 0;
                }
            }
            _intervals[face] = Interval(site, _requested[face], cloudVisible, moving, low);
            bool motionChanged =
                !ReferenceRendering && wasStatic != float.IsPositiveInfinity(_intervals[face]);
            if (_queueFrame != frame)
            {
                Due.Clear();
                _queueFrame = frame;
            }
            if (first)
                cam.enabled = false;
            if (
                viewpointChanged
                || resize
                || reusedAfterHiding
                || motionChanged
                || float.IsNegativeInfinity(_nextRefresh[face])
            )
            {
                // A new render target must have real pixels before the main camera samples it.
                _immediate[face] = frame;
                Refresh(face);
            }
            else if (first && Time.unscaledTime >= _nextRefresh[face])
                Due.Add((this, face));
            _lastUsed[face] = frame;
            return cam;
        }

        private void LateUpdate()
        {
            for (int i = 0; i < _cameras.Length; i++)
            {
                var cam = _cameras[i];
                if (cam == null || _lastUsed[i] == Time.frameCount)
                    continue;
                cam.enabled = false;
                if (Time.frameCount - _lastUsed[i] > 12)
                    Release(cam);
            }
        }

        private static void Release(Camera cam)
        {
            var texture = cam.targetTexture;
            if (texture == null)
                return;
            cam.targetTexture = null;
            texture.Release();
            Destroy(texture);
        }

        private void OnDestroy()
        {
            foreach (var cam in _cameras)
                if (cam != null)
                {
                    FaceCameras.Remove(cam);
                    Destroy(cam.gameObject);
                }
        }

        private void OnDisable()
        {
            foreach (var cam in _cameras)
                if (cam != null)
                {
                    cam.enabled = false;
                    Release(cam);
                }
        }
    }
}
