using System;
using System.Collections.Generic;
using System.Linq;
using Hyperway.Geometry;
using Hyperway.Physics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    public sealed partial class M0Corridor
    {
        public HistoryJunction Junction { get; private set; }
        public InteriorJourney Journey { get; private set; }
        public NodeId Home => Journey != null ? InteriorJourney.Bedroom : Origin;

        private GameObject _cartridgeModel;

        internal ObjectBinding CreateCartridge(string id, NodeId home, Vector3 position)
        {
            var item = Instantiate(_cartridgeModel, transform);
            item.name = id == CartridgeId ? CartridgeId : "滤芯";
            item.transform.position = position;
            var box = item.AddComponent<BoxCollider>();
            Bounds bounds = item.GetComponent<MeshFilter>().sharedMesh.bounds;
            box.center = bounds.center;
            box.size = bounds.size;
            var body = item.AddComponent<Rigidbody>();
            body.mass = .36f;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            item.AddComponent<GravityBody>();
            return new ObjectBinding(id, home, body);
        }

        public bool ReturnToReferenceView()
        {
            if (
                Junction?.Layout == null
                || !World.EnterAt(
                    Origin,
                    ReferenceFiberLayout.Eye - Junction.Layout.OriginOffset - Vector3.up * .75f,
                    Quaternion.identity,
                    false
                )
            )
                return false;
            World.Explorer.velocity = Vector3.zero;
            World.Explorer.angularVelocity = Vector3.zero;
            Motor.ResetLook();
            return true;
        }

        public void ConfigureInterior(
            InteriorAssets assets,
            GameObject station,
            bool preview,
            Material doorView = null
        )
        {
            Junction = new GameObject("三地历史交界").AddComponent<HistoryJunction>();
            Junction.transform.SetParent(transform, false);
            Junction.Build(assets, station);
            Journey = gameObject.AddComponent<InteriorJourney>();
            Journey.Build(this, assets);
            Vector3 spawn = preview ? Junction.Point(0, 0, 0, -8.8f) : Journey.BedroomSpawn;
            if (assets.LayoutReview)
                spawn = ReferenceFiberLayout.Eye - Vector3.up * .75f;
            Motor = ExplorerMotor.Create(
                transform,
                spawn,
                160,
                out Rigidbody actor,
                out Camera view
            );
            if (!preview)
                actor.rotation = Quaternion.Euler(0, 180, 0);
            View = view;
            View.transform.localPosition = Vector3.up * 0.75f;
            View.fieldOfView = preview ? 68 : 34.28f;
            View.backgroundColor = new Color(0.135f, 0.165f, 0.205f);
            World = gameObject.AddComponent<RuntimeWorld>();
            _cartridgeModel = station
                .GetComponentsInChildren<MeshFilter>()
                .Single(part => part.name == CartridgeId)
                .gameObject;
            var original = CreateCartridge(CartridgeId, Origin, Junction.Point(1, .8f, 0, -2));
            World.Configure(
                Journey.Nodes,
                new[] { original },
                actor,
                preview ? Origin : InteriorJourney.Bedroom
            );
            Carry = gameObject.AddComponent<CarryController>();
            Carry.Configure(World, View);
            Network = gameObject.AddComponent<PortalNetwork>();
            Network.Configure(World, Journey.Doors);
            Journey.Bind(doorView);
            if (assets.LayoutReview)
                original.Body.gameObject.SetActive(false);
            var light = new GameObject("斜入的日光").AddComponent<Light>();
            light.transform.SetParent(transform, false);
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(37, -34, 0);
            light.color = new Color(1f, 0.91f, 0.78f);
            light.intensity = 1.04f;
            RenderSettings.sun = light;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.76f;
            light.shadowBias = 0.035f;
            var fill = new GameObject("散射光").AddComponent<Light>();
            fill.transform.SetParent(transform, false);
            fill.type = LightType.Directional;
            fill.transform.rotation = Quaternion.Euler(-12, 146, 0);
            fill.color = new Color(0.65f, 0.80f, 1f);
            fill.intensity = 0.37f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.58f, 0.64f, 0.73f);
            RenderSettings.ambientEquatorColor = new Color(0.43f, 0.43f, 0.43f);
            RenderSettings.ambientGroundColor = new Color(0.30f, 0.25f, 0.21f);
            var ambient = new SphericalHarmonicsL2();
            ambient.AddAmbientLight(new Color(0.38f, 0.39f, 0.42f));
            RenderSettings.ambientProbe = ambient;
            for (int i = 0; i < 3; i++)
            {
                var glow = new GameObject("Local reflected light").AddComponent<Light>();
                glow.transform.SetParent(transform, false);
                glow.transform.position = Junction.Point(i, 2.3f, 1.8f, -4.5f);
                glow.type = LightType.Point;
                glow.range = 8;
                glow.intensity = 0.52f;
                glow.color =
                    i == 0 ? new Color(1f, 0.77f, 0.56f)
                    : i == 1 ? new Color(0.60f, 0.83f, 1f)
                    : new Color(0.79f, 0.93f, 0.88f);
            }
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.019f;
            RenderSettings.fogColor = View.backgroundColor;
            RenderSettings.fog = preview;
            gameObject.AddComponent<InteriorLighting>().Configure(this, light, fill);
            UnityEngine.Physics.SyncTransforms();
        }
    }
}
