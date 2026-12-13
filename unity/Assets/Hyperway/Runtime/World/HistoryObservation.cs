using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    // Uses the same meshes and registered coordinates as the two playable epochs.
    // Only the current epoch owns collisions. Overlays have no physics components.
    internal sealed class HistoryObservation : IDisposable
    {
        private const string Liner = "Sealed gallery inner liner";
        private GameObject _overlays;
        private Material _registered;
        private Material _present;
        private Material _adjacent;
        private Renderer[] _hidden = Array.Empty<Renderer>();
        private int _mode;

        private static MeshRenderer[] Parts(NodeSpace node)
        {
            var world = node.Frame.GetComponentInChildren<DestinationEnvironment>();
            var structure = world.transform.Find(DestinationHistory.StructureRoot);
            return structure
                .GetComponentsInChildren<MeshRenderer>()
                .Where(r => r.enabled && r.TryGetComponent<MeshFilter>(out var f) && f.sharedMesh)
                .ToArray();
        }

        public void Compare(NodeSpace current, NodeSpace adjacent)
        {
            RestoreStructure();
            ClearComparison();
            if (!_registered)
            {
                var shader = Resources.Load<Shader>("HistoryComparison");
                _registered = Tint(shader, new Color(.31f, .73f, .92f, .18f));
                _present = Tint(shader, new Color(1f, .58f, .16f, .59f));
                _adjacent = Tint(shader, new Color(.19f, .81f, 1f, .65f));
            }
            _overlays = new GameObject("身边构件的相邻时刻");
            _overlays.transform.SetParent(current.Frame, false);
            var present = Parts(current);
            var other = Parts(adjacent);
            var candidates = present.ToLookup(r =>
                (r.name, r.GetComponent<MeshFilter>().sharedMesh)
            );
            var registered = new HashSet<MeshRenderer>();
            foreach (var renderer in other)
            {
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                Vector3 local = adjacent.Frame.InverseTransformPoint(renderer.transform.position);
                var match = candidates[(renderer.name, mesh)]
                    .FirstOrDefault(r =>
                        (
                            current.Frame.InverseTransformPoint(r.transform.position) - local
                        ).sqrMagnitude < .0001f
                        && Quaternion.Angle(r.transform.rotation, renderer.transform.rotation)
                            < .05f
                        && (r.transform.lossyScale - renderer.transform.lossyScale).sqrMagnitude
                            < .000001f
                    );
                if (match)
                    registered.Add(match);
                Overlay(renderer, adjacent.Frame, match ? _registered : _adjacent);
            }
            foreach (var renderer in present)
                if (!registered.Contains(renderer))
                    Overlay(renderer, current.Frame, _present);
        }

        private static Material Tint(Shader shader, Color color) =>
            new Material(shader) { color = color };

        private void Overlay(MeshRenderer source, Transform frame, Material tint)
        {
            var mesh = source.GetComponent<MeshFilter>().sharedMesh;
            var part = new GameObject(source.name);
            part.transform.SetParent(_overlays.transform, false);
            part.transform.localPosition = frame.InverseTransformPoint(source.transform.position);
            part.transform.localRotation =
                Quaternion.Inverse(frame.rotation) * source.transform.rotation;
            part.transform.localScale = source.transform.lossyScale; // Node frames are rigid and unit scale.
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sharedMaterials = Enumerable.Repeat(tint, mesh.subMeshCount).ToArray();
        }

        public void ClearComparison()
        {
            if (!_overlays)
                return;
            _overlays.SetActive(false);
            UnityEngine.Object.Destroy(_overlays);
            _overlays = null;
        }

        public void RestoreStructure()
        {
            foreach (var part in _hidden)
                if (part)
                    part.forceRenderingOff = false;
            _hidden = Array.Empty<Renderer>();
            _mode = 0;
        }

        public string Observe(NodeSpace node, Camera view)
        {
            ClearComparison();
            int next = (_mode + 1) % 3;
            RestoreStructure();
            _mode = next;
            if (_mode == 0)
                return "完整外观";
            var parts = Parts(node);
            var liner = node
                .Frame.GetComponentInChildren<DestinationEnvironment>()
                .transform.Find(Liner);
            var hidden = new List<Renderer>();
            if (liner)
                hidden.Add(liner.GetComponent<Renderer>());
            if (_mode == 1)
            {
                hidden.AddRange(parts.Where(part => Cover(part.name)));
            }
            else
            {
                // A site can span dozens of metres. Inspect what the player is looking at,
                // including an aimed-at part beyond the original seven-metre neighbourhood.
                var ray = new Ray(view.transform.position, view.transform.forward);
                var selected = parts
                    .OrderBy(part => AimDistance(part.bounds, ray))
                    .FirstOrDefault();
                hidden.AddRange(parts.Where(part => part != selected));
            }
            _hidden = hidden.ToArray();
            foreach (var part in _hidden)
                part.forceRenderingOff = true;
            if (_mode == 1 && hidden.Count == 0)
                return "此年代没有可移开的外壳";
            return (_mode == 1 ? "内部结构观察" : "局部构件观察") + "　当前年代保持碰撞";
        }

        private static bool Cover(string id) =>
            id.Contains("roof")
            || id.Contains("eave")
            || id.Contains("platform-coping")
            || id.Contains("panorama-glass")
            || DestinationHistory.CabinEnvelope(id)
            || id.Contains("west-fin")
            || id.Contains("exterior");

        private static float AimDistance(Bounds bounds, Ray ray)
        {
            if (bounds.IntersectRay(ray, out float distance))
                return distance + (bounds.Contains(ray.origin) ? 1000f : 0f);
            var point = bounds.ClosestPoint(ray.origin);
            var delta = point - ray.origin;
            return 10000f + Vector3.Angle(ray.direction, delta) * 10f + delta.magnitude;
        }

        public void Dispose()
        {
            ClearComparison();
            RestoreStructure();
            foreach (var material in new[] { _registered, _present, _adjacent })
                if (material)
                    UnityEngine.Object.Destroy(material);
        }
    }
}
