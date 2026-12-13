using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    /// <summary>Disposable engineering geometry. Representative Blender assets are supplied separately.</summary>
    public sealed class M0Fixture : MonoBehaviour
    {
        private readonly List<Material> _materials = new List<Material>();
        private Material _surfaceMaterial;
        public RuntimeWorld World { get; private set; }
        public PortalNetwork Network { get; private set; }
        public CarryController Carry { get; private set; }
        public ExplorerMotor Motor { get; private set; }
        public Camera View { get; private set; }
        public IReadOnlyList<NodeSpace> Nodes { get; private set; }
        public bool RegionsEnabled { get; private set; }

        public void SetRegionDemo(bool enabled)
        {
            RegionsEnabled = enabled;
            foreach (NodeSpace node in Nodes)
                World.SetRegions(
                    node.Id,
                    enabled
                        ? new[]
                        {
                            new Physics.GravityZone(
                                "left-up",
                                new Bounds(
                                    node.Frame.TransformPoint(new Vector3(-2, 2, 0)),
                                    new Vector3(2.4f, 4, 3.2f)
                                ),
                                10,
                                Vector3.up * 9.81f
                            ),
                            new Physics.GravityZone(
                                "right-side",
                                new Bounds(
                                    node.Frame.TransformPoint(new Vector3(2, 2, 0)),
                                    new Vector3(2.4f, 4, 3.2f)
                                ),
                                10,
                                node.Frame.right * 9.81f
                            ),
                        }
                        : System.Array.Empty<Physics.GravityZone>()
                );
        }

        public GameObject Box(
            Transform frame,
            string label,
            Vector3 localPosition,
            Vector3 scale,
            Color color
        )
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = label;
            box.transform.SetParent(frame, false);
            box.transform.localPosition = localPosition;
            box.transform.localScale = scale;
            var material = new Material(_surfaceMaterial) { color = color };
            _materials.Add(material);
            box.GetComponent<Renderer>().sharedMaterial = material;
            return box;
        }

        public void RemoveBox(GameObject box)
        {
            Material material = box.GetComponent<Renderer>().sharedMaterial;
            if (_materials.Remove(material))
                Destroy(material);
            Destroy(box);
        }

        public void Configure(
            Material surfaceMaterial,
            Material portalMaterial,
            bool renderViews = true
        )
        {
            _surfaceMaterial = surfaceMaterial;
            var nodes = new List<NodeSpace>();
            string[] stages = { "early", "middle", "late" };
            string[] labels = { "初始结构", "中间施工阶段", "后期结构" };
            for (int i = 0; i < 4; i++)
            {
                var frame = new GameObject("Node " + i).transform;
                frame.SetParent(transform, false);
                frame.position = Vector3.right * (i * 20);
                if (i == 3)
                    frame.rotation = Quaternion.Euler(0, 90, 0);
                nodes.Add(
                    new NodeSpace(
                        new NodeId(
                            i == 3 ? "control" : "history-fixture",
                            i == 3 ? "reference" : stages[i]
                        ),
                        frame,
                        i == 3 ? "对照地点｜原创夹具" : labels[i] + "｜虚构阶段",
                        i == 3 ? 0 : i,
                        Vector3.down * 9.81f
                    )
                );
                Room(frame, i);
            }
            Nodes = nodes.AsReadOnly();
            var bodies = new List<ObjectBinding>();
            for (int i = 0; i < nodes.Count; i++)
            {
                Box(
                    nodes[i].Frame,
                    "Fixed sample stand",
                    new Vector3(0, 0.6f, -1.5f),
                    new Vector3(0.7f, 1.2f, 0.7f),
                    new Color(0.18f, 0.25f, 0.3f)
                );
                GameObject sample = Box(
                    nodes[i].Frame,
                    "Portable sample " + i,
                    new Vector3(0, 1.43f, -1.5f),
                    Vector3.one * 0.45f,
                    new Color(0.2f, 0.6f + i * 0.07f, 0.85f - i * 0.12f)
                );
                sample.transform.SetParent(transform, true);
                Rigidbody body = sample.AddComponent<Rigidbody>();
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                sample.AddComponent<Physics.GravityBody>();
                bodies.Add(new ObjectBinding("fixture-sample-" + i, nodes[i].Id, body));
            }
            Motor = ExplorerMotor.Create(
                transform,
                new Vector3(0, 0.95f, -3.7f),
                30,
                out Rigidbody actor,
                out Camera view
            );
            View = view;
            World = gameObject.AddComponent<RuntimeWorld>();
            World.Configure(nodes, bodies, actor, nodes[0].Id);
            World.ResetPerformed += () => RegionsEnabled = false;
            Carry = gameObject.AddComponent<CarryController>();
            Carry.Configure(World, View);
            var endpoints = new List<PortalEndpoint>();
            PortalEndpoint Add(NodeSpace node, string id, Vector3 position, float yaw, string label)
            {
                var frame = new GameObject("Entrance " + id).transform;
                frame.SetParent(node.Frame, false);
                frame.localPosition = position;
                frame.localRotation = Quaternion.Euler(0, yaw, 0);
                var endpoint = new PortalEndpoint(
                    id,
                    node.Id,
                    frame,
                    new Vector2(1.4f, 1.7f),
                    label
                );
                endpoints.Add(endpoint);
                if (renderViews)
                    PortalView.Create(endpoint, World, View, portalMaterial);
                return endpoint;
            }
            PortalEndpoint[] past = new PortalEndpoint[4],
                future = new PortalEndpoint[4],
                side = new PortalEndpoint[4];
            for (int i = 0; i < 4; i++)
            {
                if (i > 0)
                    past[i] = Add(nodes[i], "past-" + i, new Vector3(0, 1.7f, -5), 0, "前一阶段");
                else
                    Box(
                        nodes[i].Frame,
                        "Defined history boundary",
                        new Vector3(0, 1.7f, -5),
                        new Vector3(2.8f, 3.4f, 0.3f),
                        Color.gray
                    );
                if (i != 2)
                    future[i] = Add(
                        nodes[i],
                        "future-" + i,
                        new Vector3(0, 1.7f, 5),
                        180,
                        "后一阶段"
                    );
                else
                    Box(
                        nodes[i].Frame,
                        "Defined history boundary",
                        new Vector3(0, 1.7f, 5),
                        new Vector3(2.8f, 3.4f, 0.3f),
                        Color.gray
                    );
                side[i] = Add(nodes[i], "side-" + i, new Vector3(5, 1.7f, 0), -90, "另一地点");
            }
            void Link(PortalEndpoint a, PortalEndpoint b)
            {
                a.Target = b;
                b.Target = a;
            }
            Link(future[0], past[1]);
            Link(future[1], past[2]);
            Link(side[0], past[3]);
            Link(side[1], future[3]);
            Link(side[2], side[3]);
            Network = gameObject.AddComponent<PortalNetwork>();
            Network.Configure(World, endpoints);
            var light = new GameObject("Fixture light").AddComponent<Light>();
            light.transform.SetParent(transform, false);
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(40, -30, 0);
            light.intensity = 1.2f;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.35f, 0.4f, 0.5f);
        }

        private void Room(Transform frame, int stage)
        {
            Color color = Color.Lerp(
                new Color(0.1f, 0.16f, 0.23f),
                new Color(0.3f, 0.22f, 0.14f),
                stage / 3f
            );
            Box(
                frame,
                "Fixture floor",
                new Vector3(0, -0.25f, 0),
                new Vector3(10, 0.5f, 10),
                color
            );
            Box(
                frame,
                "Fixture ceiling",
                new Vector3(0, 5.25f, 0),
                new Vector3(10, 0.5f, 10),
                color
            );
            Box(frame, "Left wall", new Vector3(-5, 2.5f, 0), new Vector3(0.3f, 5, 10), color);
            foreach (float sign in new[] { -1f, 1f })
            {
                Box(
                    frame,
                    "Entrance wall left",
                    new Vector3(-3.2f, 2.5f, sign * 5),
                    new Vector3(3.6f, 5, 0.3f),
                    color
                );
                Box(
                    frame,
                    "Entrance wall right",
                    new Vector3(3.2f, 2.5f, sign * 5),
                    new Vector3(3.6f, 5, 0.3f),
                    color
                );
                Box(
                    frame,
                    "Entrance lintel",
                    new Vector3(0, 4.2f, sign * 5),
                    new Vector3(2.8f, 1.6f, 0.3f),
                    color
                );
                Box(
                    frame,
                    "Side wall",
                    new Vector3(5, 2.5f, sign * 3.2f),
                    new Vector3(0.3f, 5, 3.6f),
                    color
                );
            }
            Box(
                frame,
                "Side lintel",
                new Vector3(5, 4.2f, 0),
                new Vector3(0.3f, 1.6f, 2.8f),
                color
            );
            Box(
                frame,
                "Stage fixture column",
                new Vector3(-2.8f, 1.5f, 0.8f),
                new Vector3(0.45f, 3, 0.45f),
                color * 1.5f
            );
            if (stage > 0)
                Box(
                    frame,
                    "Added stage beam",
                    new Vector3(0, 3.1f, 0.8f),
                    new Vector3(6, 0.3f, 0.4f),
                    color * 1.7f
                );
            if (stage == 1)
                Box(
                    frame,
                    "Intermediate construction fixture",
                    new Vector3(0, 1.25f, -3),
                    new Vector3(2.5f, 2.5f, 1),
                    color * 1.4f
                );
            if (stage == 2)
                Box(
                    frame,
                    "Replacement stage column",
                    new Vector3(2.8f, 1.5f, 0.8f),
                    new Vector3(0.5f, 3, 0.5f),
                    color * 1.8f
                );
        }

        private void OnDestroy()
        {
            foreach (Material material in _materials)
                Destroy(material);
        }
    }
}
