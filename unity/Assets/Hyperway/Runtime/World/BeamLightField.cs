using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    // One fixed native-world probe updates an atlas shared by openings and solid runs.
    public sealed class BeamLightField : MonoBehaviour
    {
        private const int Tile = 32;
        private readonly float[] _lastCapture = new float[3 * DestinationHistory.StageCount];
        private RenderTexture _atlas,
            _tile;
        private Camera _probe;
        private float _nextCapture;
        private int _pending = -1;
        internal int Captures { get; private set; }

        internal void Build(Texture2D seed, ReferenceFiberLayout layout)
        {
            _atlas = Target(8 * Tile, 4 * Tile, 0);
            _tile = Target(Tile, Tile, 24);
            Graphics.Blit(seed, _atlas);
            Shader.SetGlobalTexture("_HistorySceneLight", _atlas);
            Shader.SetGlobalVector(
                "_BeamLatticeOrigin",
                Quaternion.Inverse(ReferenceFiberLayout.FrameRotation) * layout.Cross
            );
            Shader.SetGlobalVector(
                "_BeamLatticePitch",
                new Vector3(
                    ReferenceFiberLayout.AcrossPitch,
                    ReferenceFiberLayout.UprightPitch,
                    ReferenceFiberLayout.LayerSpacing
                )
            );
            for (int i = 0; i < _lastCapture.Length; i++)
                _lastCapture[i] = float.NegativeInfinity;
            _probe = new GameObject("Scene light sampler").AddComponent<Camera>();
            _probe.transform.SetParent(transform, false);
            _probe.enabled = false;
            _probe.targetTexture = _tile;
            _probe.allowHDR = false;
            _probe.allowMSAA = false;
            _probe.clearFlags = CameraClearFlags.SolidColor;
            _probe.depth = -24;
            RenderPipelineManager.endCameraRendering += Capture;
        }

        private static RenderTexture Target(int width, int height, int depth)
        {
            var texture = new RenderTexture(
                width,
                height,
                depth,
                RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB
            )
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.Create();
            return texture;
        }

        internal void Offer(HistoryPeek view)
        {
            float now = Time.unscaledTime;
            int slot = view.Site * DestinationHistory.StageCount + view.Stage;
            if (
                _probe == null
                || _pending >= 0
                || now < _nextCapture
                || now - _lastCapture[slot] < 8f
            )
                return;
            // Match the canonical world-face capture used to initialise an unseen epoch.
            Vector3 radial =
                view.Site == 0 ? new Vector3(0, .14f, -1)
                : view.Site == 1 ? new Vector3(0, 1, -.38f)
                : new Vector3(1, .13f, 0);
            Vector3 eye = radial.normalized * (115f / view.MetresScale);
            Vector3 half = ReferenceFiberLayout.SliceHalf / view.MetresScale;
            int axis =
                view.Site == 0 ? 2
                : view.Site == 1 ? 1
                : 0;
            float side = view.Site == 0 ? -1f : 1f;
            Vector3 outward = Vector3.zero;
            outward[axis] = side;
            Vector3 right =
                axis == 0 ? Vector3.forward * side
                : axis == 1 ? Vector3.right
                : Vector3.left * side;
            Vector3 up = axis == 1 ? Vector3.forward * side : Vector3.up;
            Vector3 plane = outward * half[axis] - eye;
            float near = Vector3.Dot(plane, -outward);
            float x = Vector3.Dot(plane, right),
                y = Vector3.Dot(plane, up);
            float w = half[axis == 0 ? 2 : 0],
                h = half[axis == 1 ? 2 : 1];
            _probe.transform.SetPositionAndRotation(
                view.DestinationEye + view.DestinationRotation * eye,
                view.DestinationRotation * Quaternion.LookRotation(-outward, up)
            );
            _probe.cullingMask = 1 << DestinationHistory.RenderLayer(view.Site, view.Stage);
            _probe.backgroundColor = DestinationEnvironment.Haze(view.Site);
            _probe.nearClipPlane = near;
            _probe.farClipPlane = near + 2800;
            _probe.projectionMatrix = Matrix4x4.Frustum(
                x - w,
                x + w,
                y - h,
                y + h,
                near,
                _probe.farClipPlane
            );
            _pending = slot;
            _lastCapture[slot] = now;
            _nextCapture = now + .65f;
            _probe.enabled = true;
        }

        private void Capture(ScriptableRenderContext context, Camera cam)
        {
            if (cam != _probe || _pending < 0)
                return;
            Graphics.CopyTexture(
                _tile,
                0,
                0,
                0,
                0,
                Tile,
                Tile,
                _atlas,
                0,
                0,
                (_pending % DestinationHistory.StageCount) * Tile,
                (_pending / DestinationHistory.StageCount) * Tile
            );
            Captures++;
            _pending = -1;
            _probe.enabled = false;
        }

        private void OnDisable()
        {
            if (_probe != null)
                _probe.enabled = false;
            _pending = -1;
        }

        private void OnDestroy()
        {
            RenderPipelineManager.endCameraRendering -= Capture;
            if (_probe != null)
                _probe.targetTexture = null;
            if (Shader.GetGlobalTexture("_HistorySceneLight") == _atlas)
                Shader.SetGlobalTexture("_HistorySceneLight", null);
            if (_tile != null)
            {
                _tile.Release();
                Destroy(_tile);
            }
            if (_atlas != null)
            {
                _atlas.Release();
                Destroy(_atlas);
            }
        }
    }
}
