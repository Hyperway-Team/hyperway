using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    // Each destination pass uses the same light and atmosphere as a visit to that
    // world. Restore pipeline state before the next camera draws the crossing.
    public sealed class InteriorLighting : MonoBehaviour
    {
        private M0Corridor _route;
        private Light _key,
            _fill;
        private Camera _applied;
        private float _keyLevel,
            _fillLevel,
            _density;
        private Quaternion _sunDirection,
            _fillDirection;
        private Color _keyColor,
            _fillColor,
            _sky,
            _equator,
            _ground,
            _fogColor;
        private SphericalHarmonicsL2 _probe;
        private bool _fog;

        public void Configure(M0Corridor route, Light key, Light fill)
        {
            _route = route;
            _key = key;
            _fill = fill;
            RenderPipelineManager.beginCameraRendering += Begin;
            RenderPipelineManager.endCameraRendering += End;
        }

        private void Begin(ScriptableRenderContext context, Camera camera)
        {
            // Volume face cameras belong to the remote node, and the colour sampler
            // belongs to the lattice. Their single render layer identifies the epoch.
            if (!DestinationHistory.TryRenderEpoch(camera.cullingMask, out int site, out int stage))
            {
                var peek = camera.GetComponentInParent<HistoryPeek>();
                if (peek != null)
                {
                    site = peek.Site;
                    stage = peek.Stage;
                }
                else if (camera == _route.View && _route.Journey.InDestination)
                {
                    var current = _route.World.Session.CurrentNode;
                    site = Array.IndexOf(HistoryJunction.Places, current.Place);
                    stage = _route.World.Node(current).StageOrder;
                }
            }
            bool interior =
                (camera == _route.View && _route.Journey.InHistory)
                || camera.name == "Entrance camera bookshelf-out";
            bool bedroom = camera == _route.View && _route.Journey.InBedroom;
            if (site < 0 && !interior && !bedroom)
                return;
            _applied = camera;
            _keyLevel = _key.intensity;
            _fillLevel = _fill.intensity;
            _keyColor = _key.color;
            _fillColor = _fill.color;
            _sunDirection = _key.transform.rotation;
            _fillDirection = _fill.transform.rotation;
            _sky = RenderSettings.ambientSkyColor;
            _equator = RenderSettings.ambientEquatorColor;
            _ground = RenderSettings.ambientGroundColor;
            _probe = RenderSettings.ambientProbe;
            _density = RenderSettings.fogDensity;
            _fog = RenderSettings.fog;
            _fogColor = RenderSettings.fogColor;
            if (site >= 0)
            {
                _key.transform.rotation = DestinationEnvironment.SunRotation(site, stage);
                _key.color = DestinationEnvironment.SunColor(site);
                _key.intensity = DestinationEnvironment.SunIntensity(site, stage);
                _fill.color = DestinationEnvironment.Ambient(site);
                _fill.intensity = site == 1 ? .36f : .54f;
                _fill.transform.rotation = Quaternion.Euler(23, site == 1 ? 76 : 196, 0);
                RenderSettings.fog = site != 1;
                RenderSettings.fogDensity = site == 0 ? .0018f : .0030f;
                RenderSettings.fogColor = DestinationEnvironment.Haze(site);
            }
            else if (bedroom)
            {
                // A room-sized pool of daylight comes from the actual window spotlight.
                _key.intensity = .56f;
                _key.color = new Color(1f, .84f, .64f);
                _fill.color = new Color(.68f, .73f, .80f);
                _fill.intensity = .27f;
            }
            else
            {
                _key.intensity = .38f;
                _fill.intensity = .15f;
                RenderSettings.fog = _route.Junction.Layout == null;
                RenderSettings.fogDensity = .032f;
                RenderSettings.fogColor = new Color(.032f, .041f, .061f);
            }
            var ambient =
                bedroom ? new Color(.39f, .35f, .32f)
                : site < 0 ? new Color(.14f, .17f, .22f)
                : DestinationEnvironment.Ambient(site);
            RenderSettings.ambientSkyColor = ambient;
            RenderSettings.ambientEquatorColor = ambient * .78f;
            RenderSettings.ambientGroundColor = ambient * .50f;
            var probe = new SphericalHarmonicsL2();
            probe.AddAmbientLight(ambient * .8f);
            RenderSettings.ambientProbe = probe;
        }

        private void End(ScriptableRenderContext context, Camera camera)
        {
            if (camera != _applied)
                return;
            _key.intensity = _keyLevel;
            _fill.intensity = _fillLevel;
            _key.transform.rotation = _sunDirection;
            _fill.transform.rotation = _fillDirection;
            _key.color = _keyColor;
            _fill.color = _fillColor;
            RenderSettings.ambientSkyColor = _sky;
            RenderSettings.ambientEquatorColor = _equator;
            RenderSettings.ambientGroundColor = _ground;
            RenderSettings.ambientProbe = _probe;
            RenderSettings.fogDensity = _density;
            RenderSettings.fog = _fog;
            RenderSettings.fogColor = _fogColor;
            _applied = null;
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= Begin;
            RenderPipelineManager.endCameraRendering -= End;
        }
    }
}
