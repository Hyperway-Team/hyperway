using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Hyperway.World;
using UnityEngine;
using PhysicsApi = UnityEngine.Physics;

[assembly: InternalsVisibleTo("Hyperway.PlayModeTests")]

namespace Hyperway.UI
{
    // Sample the same surfaces that support or block the explorer. The local cutaway
    // starts inside the occupied stretch of the corridor and never sees beyond it.
    internal sealed class LocalMapSurvey : IDisposable
    {
        internal const float CutawayTilt = 34f;
        private const int Columns = 88;
        private const int Rows = 60;
        private static readonly Color Empty = new Color(.10f, .072f, .048f, 0f);
        private static readonly Color LowGround = new Color(.23f, .16f, .10f);
        private static readonly Color HighGround = new Color(.48f, .36f, .23f);
        private static readonly Color Structure = new Color(.69f, .53f, .34f);
        private static readonly Color Fiber = new Color(.75f, .62f, .43f);
        private static readonly Color Contour = new Color(.11f, .075f, .044f);
        private static readonly Color Landmark = new Color(.79f, .63f, .42f);
        private static readonly Vector3 TerrainLight = new Vector3(-.45f, .82f, .35f).normalized;
        private static readonly (string Label, string Part)[] StationLandmarks =
        {
            ("主步道", "station.gallery.promenade"),
            ("舷窗", "station.gallery.panorama-glass"),
            ("联络桥", "station.habitation.access-bridge"),
            ("检修台", "station.service.platform-deck"),
        };
        private static readonly (string Label, string Part)[] GateLandmarks =
        {
            ("城楼", "yongdingmen.original.lower-eave"),
            ("城楼", "yongdingmen.reconstruction.lower-eave"),
            ("箭楼", "yongdingmen.original.arrow-gate-arch"),
            ("南广场", "yongdingmen.reconstruction.visit-plaza"),
        };
        private static readonly (string Label, string Part)[] CourtLandmarks =
        {
            ("石桥", "ruin.bridge.deck"),
            ("东石鳍", "ruin.tide-court.east-fin"),
            ("西石鳍", "ruin.tide-court.west-fin"),
        };
        private readonly Color32[] _pixels = new Color32[Columns * Rows];
        private readonly float[] _depths = new float[Columns * Rows];
        private readonly Texture2D _texture;
        private readonly List<(string Label, Renderer Model)> _landmarks =
            new List<(string, Renderer)>();
        private readonly HashSet<Collider> _landmarkSurfaces = new HashSet<Collider>();
        private NodeSpace _space;
        private Quaternion _chart;
        private float _nextSurvey;
        private bool _bedroom;
        internal Vector3 Center { get; private set; }
        internal Texture Texture => _texture;
        internal IReadOnlyList<(string Label, Renderer Model)> Landmarks => _landmarks;

        internal LocalMapSurvey()
        {
            _texture = new Texture2D(Columns, Rows, TextureFormat.RGBA32, false)
            {
                name = "Surveyed nearby surfaces",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
        }

        public void Dispose() => UnityEngine.Object.Destroy(_texture);

        internal void Invalidate() => _space = null;

        internal void Refresh(
            NodeSpace space,
            Vector3 player,
            Quaternion chart,
            Quaternion projection,
            float radius,
            float aspect,
            bool cutaway
        )
        {
            Vector3 local = space.Frame.InverseTransformPoint(player);
            float move = Mathf.Max(.7f, radius * .055f);
            float now = Time.unscaledTime;
            bool sameChart = _space == space && Quaternion.Angle(chart, _chart) < 5f;
            if (sameChart && now < _nextSurvey)
                return;
            if (sameChart && (local - Center).sqrMagnitude < move * move && now < _nextSurvey + 2f)
                return;
            if (_space != space)
                FindLandmarks(space);
            _bedroom = space.Id.Equals(InteriorJourney.Bedroom);
            _space = space;
            _chart = chart;
            _nextSurvey = now + .55f;
            Center = _bedroom ? new Vector3(0, local.y, .5f) : local;
            Vector3 center = space.Frame.TransformPoint(Center);
            Vector3 chartUp = chart * Vector3.up;
            Vector3 right = projection * Vector3.right;
            Vector3 top = projection * Vector3.up;
            Vector3 ray = projection * Vector3.forward;
            float front =
                cutaway ? radius * .23f
                : _bedroom ? .94f
                : space.Id.Place == "station" ? 2.8f
                : Mathf.Clamp(radius * .82f, 8f, 30f);
            float thickness = cutaway ? radius * 1.14f : front + Mathf.Max(4f, radius * .38f);
            Vector3 basePoint = center - ray * front;
            Vector3 light = chart * TerrainLight;

            for (int row = 0; row < Rows; row++)
            for (int column = 0; column < Columns; column++)
            {
                float x = ((column + .5f) / Columns * 2f - 1f) * radius * aspect;
                float y = ((row + .5f) / Rows * 2f - 1f) * radius;
                int index = row * Columns + column;
                Vector3 origin = basePoint + right * x + top * y;
                if (
                    !PhysicsApi.Raycast(
                        origin,
                        ray,
                        out var hit,
                        thickness,
                        PhysicsApi.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore
                    )
                    || hit.rigidbody != null
                )
                {
                    _pixels[index] = Empty;
                    _depths[index] = float.PositiveInfinity;
                    continue;
                }

                Vector3 relative = hit.point - center;
                Color color;
                if (cutaway)
                    color = Color.Lerp(
                        Fiber,
                        LowGround,
                        Mathf.SmoothStep(0f, 1f, hit.distance / thickness)
                    );
                else
                {
                    float elevation = Vector3.Dot(relative, chartUp);
                    bool highStructure =
                        Vector3.Dot(hit.normal, chartUp) < .68f
                        || elevation > (_bedroom ? -.63f : 1.2f);
                    color = highStructure
                        ? Structure
                        : Color.Lerp(LowGround, HighGround, Mathf.InverseLerp(-4f, 0f, elevation));
                    if (_landmarkSurfaces.Contains(hit.collider))
                        color = Landmark;
                }
                float shade = Mathf.Lerp(.66f, 1.13f, Vector3.Dot(hit.normal, light) * .5f + .5f);
                float horizontalEdge = Mathf.Min(column, Columns - 1 - column);
                float verticalEdge = Mathf.Min(row, Rows - 1 - row);
                float opacity = Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.Min(horizontalEdge, verticalEdge) / 4f
                );
                _depths[index] = hit.distance;
                _pixels[index] = color * new Color(shade, shade, shade, opacity);
            }

            float crease = cutaway ? radius * .08f : .48f;
            for (int row = 1; row < Rows; row++)
            for (int column = 1; column < Columns; column++)
            {
                int index = row * Columns + column;
                float depth = _depths[index];
                if (float.IsPositiveInfinity(depth))
                    continue;
                if (
                    Mathf.Abs(depth - _depths[index - 1]) > crease
                    || Mathf.Abs(depth - _depths[index - Columns]) > crease
                )
                {
                    Color surface = _pixels[index];
                    Color creaseColor = Color.Lerp(surface, Contour, .57f);
                    creaseColor.a = surface.a;
                    _pixels[index] = creaseColor;
                }
            }
            _texture.SetPixels32(_pixels);
            _texture.Apply(false, false);
        }

        private void FindLandmarks(NodeSpace space)
        {
            _landmarks.Clear();
            _landmarkSurfaces.Clear();
            var definitions = space.Id.Place switch
            {
                "station" => StationLandmarks,
                "yongdingmen" => GateLandmarks,
                "ruin" => CourtLandmarks,
                _ => Array.Empty<(string Label, string Part)>(),
            };
            if (definitions.Length == 0)
                return;
            var models = space.Frame.GetComponentsInChildren<Renderer>();
            foreach (var definition in definitions)
            {
                var model = Array.Find(
                    models,
                    item => item.enabled && item.name == definition.Part
                );
                if (model == null)
                    continue;
                _landmarks.Add((definition.Label, model));
                if (model.TryGetComponent(out Collider surface))
                    _landmarkSurfaces.Add(surface);
            }
        }
    }
}
