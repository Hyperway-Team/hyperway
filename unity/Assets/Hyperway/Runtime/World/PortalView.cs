using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    [DefaultExecutionOrder(200)]
    public sealed class PortalView : MonoBehaviour
    {
        public const int SurfaceLayer = 8;
        private PortalEndpoint _entrance;
        private RuntimeWorld _world;
        private Camera _main;
        private Camera _remote;
        private Renderer _surface;
        private Material _material;
        private RenderTexture _texture;
        public int RenderedFrames { get; private set; }

        public static void Create(
            PortalEndpoint endpoint,
            RuntimeWorld world,
            Camera main,
            Material material
        )
        {
            GameObject surface = GameObject.CreatePrimitive(PrimitiveType.Quad);
            surface.name = "Local entrance surface";
            surface.layer = SurfaceLayer;
            surface.transform.SetParent(endpoint.Frame, false);
            // Keep the picture behind the near plane until crossing commits. The small
            // overlap is masked by the solid frame surrounding the entrance.
            surface.transform.localPosition = Vector3.back * 0.065f;
            surface.transform.localScale = new Vector3(
                endpoint.HalfSize.x * 2 + 0.15f,
                endpoint.HalfSize.y * 2 + 0.15f,
                1
            );
            surface.GetComponent<Collider>().enabled = false;
            surface
                .AddComponent<PortalView>()
                .Configure(endpoint, world, main, surface.GetComponent<Renderer>(), material);
        }

        public void SetResolution(int width)
        {
            width = Mathf.Clamp(width, 160, 1280);
            if (_texture != null && _texture.width == width)
                return;
            if (_texture != null)
            {
                if (_remote != null)
                    _remote.targetTexture = null;
                _texture.Release();
                Destroy(_texture);
            }
            _texture = new RenderTexture(width, width * 9 / 16, 24)
            {
                name = "Local entrance view",
            };
            _texture.Create();
            _material.SetTexture("_PortalTexture", _texture);
            if (_remote != null)
                _remote.targetTexture = _texture;
        }

        public void Configure(
            PortalEndpoint entrance,
            RuntimeWorld world,
            Camera main,
            Renderer surface,
            Material material
        )
        {
            _entrance = entrance;
            _world = world;
            _main = main;
            _surface = surface;
            _material = new Material(material);
            _surface.sharedMaterial = _material;
            SetResolution(640);
            _remote = new GameObject("Entrance camera " + entrance.Id).AddComponent<Camera>();
            _remote.transform.SetParent(_world.transform, false);
            _remote.targetTexture = _texture;
            _remote.clearFlags = CameraClearFlags.SolidColor;
            _remote.backgroundColor = new Color(0.03f, 0.05f, 0.08f);
            _remote.cullingMask = ~((1 << SurfaceLayer) | (1 << ExplorerHands.RenderLayer)); // One level; no accidental recursive cameras.
            _remote.depth = -10;
            _remote.allowHDR = false;
            _remote.allowMSAA = false;
            RenderPipelineManager.endCameraRendering += Rendered;
        }

        private void Rendered(ScriptableRenderContext context, Camera camera)
        {
            if (camera == _remote)
                RenderedFrames++;
        }

        private void LateUpdate()
        {
            if (_remote == null)
                return;
            bool visible =
                _entrance.Open
                && _world.Session.CurrentNode.Equals(_entrance.Node)
                && Vector3.Dot(
                    _main.transform.position - _entrance.Frame.position,
                    _entrance.Frame.forward
                ) > -0.01f;
            _surface.enabled = visible;
            _remote.enabled =
                visible
                && GeometryUtility.TestPlanesAABB(
                    GeometryUtility.CalculateFrustumPlanes(_main),
                    _surface.bounds
                );
            if (!_remote.enabled)
                return;
            var mapping = new Geometry.PortalMapping(
                _entrance.Frame.position,
                _entrance.Frame.rotation,
                _entrance.Target.Frame.position,
                _entrance.Target.Frame.rotation
            );
            _remote.transform.SetPositionAndRotation(
                mapping.Position(_main.transform.position),
                mapping.Rotation(_main.transform.rotation)
            );
            _remote.fieldOfView = _main.fieldOfView;
            _remote.aspect = _main.aspect;
            _remote.nearClipPlane = 0.02f;
            _remote.farClipPlane =
                _entrance.Id == "bookshelf-out" ? HistoryJunction.SightRange : _main.farClipPlane;
            _remote.ResetProjectionMatrix();
            Transform exit = _entrance.Target.Frame;
            Vector3 point = _remote.worldToCameraMatrix.MultiplyPoint(
                exit.position + exit.forward * 0.025f
            );
            Vector3 normal = _remote.worldToCameraMatrix.MultiplyVector(exit.forward).normalized;
            var plane = new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(point, normal));
            _remote.projectionMatrix = _remote.CalculateObliqueMatrix(plane);
        }

        private void OnDestroy()
        {
            RenderPipelineManager.endCameraRendering -= Rendered;
            if (_remote != null)
            {
                _remote.enabled = false;
                _remote.targetTexture = null;
                Destroy(_remote.gameObject);
            }
            if (_texture != null)
            {
                _texture.Release();
                Destroy(_texture);
            }
            if (_material != null)
                Destroy(_material);
        }
    }
}
