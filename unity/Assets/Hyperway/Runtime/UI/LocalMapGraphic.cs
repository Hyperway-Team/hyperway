using System.Collections.Generic;
using Hyperway.World;
using UnityEngine;
using UnityEngine.UI;

namespace Hyperway.UI
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class LocalMapGraphic : MaskableGraphic
    {
        private const float SiteRadius = 14f;
        private const float StationRadius = 26f;
        private const float BedroomRadius = 5.75f;
        private const float CorridorRadius = 66f;
        private const float GateRadius = 48f;
        private static readonly Color Passage = new Color(.83f, .63f, .40f, .88f);
        private static readonly Color Shadow = new Color(.061f, .041f, .029f, .88f);
        internal static readonly Vector2 LandmarkLabelSize = new Vector2(44, 17);
        private static readonly Vector2[] LabelOffsets =
        {
            new Vector2(0, 13),
            new Vector2(0, -13),
            new Vector2(25, 0),
            new Vector2(-25, 0),
            new Vector2(25, 17),
            new Vector2(-25, 17),
            new Vector2(25, -17),
            new Vector2(-25, -17),
        };
        private readonly List<Vector3> _landmarkPoints = new List<Vector3>(4);
        private readonly List<Rect> _landmarkLabels = new List<Rect>(4);

        private LocalMapSurvey _survey;
        private RawImage _surface;
        private Text[] _landmarkText;
        private Quaternion _chartToMap;
        private bool _cutaway;
        private NodeSpace _space;
        private Vector3 _worldPlayer;
        private Vector3 _cellCenter;
        private Quaternion _toChart;
        private Quaternion _localToChart;
        private Vector3 _player;
        private Vector2 _facing;
        private IReadOnlyList<PortalEndpoint> _doors;
        private IReadOnlyList<Vector3> _footprints;
        private ExplorationProfile _profile;
        private PortalEndpoint _returnDoor;
        private Vector3? _returnTarget;
        private float _radius;
        private Vector2 _center;
        private float _unit;
        private float _scale;

        internal void SetSurface(RawImage surface, Text[] landmarkText)
        {
            _surface = surface;
            _landmarkText = landmarkText;
            _survey = new LocalMapSurvey();
            _surface.texture = _survey.Texture;
        }

        internal void Invalidate() => _survey?.Invalidate();

        protected override void OnDestroy()
        {
            _survey?.Dispose();
            base.OnDestroy();
        }

        internal void Refresh(
            NodeSpace space,
            Vector3 player,
            Vector3 forward,
            Vector3 up,
            IReadOnlyList<PortalEndpoint> doors,
            ExplorationProfile profile,
            PortalEndpoint returnDoor,
            Vector3? target
        )
        {
            _space = space;
            _worldPlayer = player;
            _cutaway = space.Id.Place == "corridor";
            _radius =
                space.Id.Place == "corridor" ? CorridorRadius
                : space.Id.Equals(InteriorJourney.Bedroom) ? BedroomRadius
                : space.Id.Place == "yongdingmen" ? GateRadius
                : space.Id.Place == "station" ? StationRadius
                : SiteRadius;
            Quaternion chart = ExplorationNavigation.MapHeading(
                space.Frame.forward,
                up,
                space.Frame.right
            );
            _toChart = Quaternion.Inverse(chart);
            _localToChart = _toChart * space.Frame.rotation;
            // The chart remains aligned with the location. Only the viewing angle changes.
            var projection = _cutaway
                ? Quaternion.Euler(LocalMapSurvey.CutawayTilt, 0, 0)
                : Quaternion.Euler(90, 0, 0);
            _chartToMap = Quaternion.Inverse(projection);
            Rect canvas = rectTransform.rect;
            if (_survey != null && canvas.height > 0)
            {
                _survey.Refresh(
                    space,
                    player,
                    chart,
                    chart * projection,
                    _radius,
                    canvas.width / canvas.height,
                    _cutaway
                );
                _cellCenter = _survey.Center;
            }
            _player = WorldOffset(player);
            _facing = Project(_toChart * forward).normalized;
            _doors = doors;
            _footprints = profile.Footprints(space.Id);
            _profile = profile;
            _returnDoor = returnDoor;
            _returnTarget = target.HasValue ? WorldOffset(target.Value) : (Vector3?)null;
            RefreshLandmarks(canvas);
            SetVerticesDirty();
        }

        private void RefreshLandmarks(Rect canvas)
        {
            _landmarkPoints.Clear();
            _landmarkLabels.Clear();
            if (_survey == null)
                return;
            float scale = canvas.height * .5f / _radius;
            Vector2 half = LandmarkLabelSize * .5f;
            Vector2 labelLimit = canvas.size * .5f - half;
            Vector2 player = Project(_player) * scale;
            var playerArea = new Rect(player - Vector2.one * 9f, Vector2.one * 18f);
            int used = 0;
            foreach (var landmark in _survey.Landmarks)
            {
                if (
                    landmark.Model == null
                    || !landmark.Model.enabled
                    || !landmark.Model.gameObject.activeInHierarchy
                )
                    continue;
                Vector3 point = WorldOffset(landmark.Model.bounds.center);
                Vector2 mark = Project(point) * scale;
                if (!canvas.Contains(canvas.center + mark))
                    continue;
                _landmarkPoints.Add(point);
                foreach (Vector2 offset in LabelOffsets)
                {
                    Vector2 center = Vector2.Min(
                        Vector2.Max(mark + offset, -labelLimit),
                        labelLimit
                    );
                    var area = new Rect(center - half, LandmarkLabelSize);
                    if (area.Overlaps(playerArea) || _landmarkLabels.Exists(area.Overlaps))
                        continue;
                    var label = _landmarkText[used++];
                    label.text = landmark.Label;
                    label.rectTransform.anchoredPosition = center;
                    label.gameObject.SetActive(true);
                    _landmarkLabels.Add(area);
                    break;
                }
                if (used == _landmarkText.Length)
                    break;
            }
            for (int i = used; i < _landmarkText.Length; i++)
                _landmarkText[i].gameObject.SetActive(false);
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_space == null)
                return;
            Rect rect = rectTransform.rect;
            float size = rect.height;
            if (size <= 0)
                return;
            _unit = size / 144f;
            _center = rect.center;
            _scale = size * .5f / _radius;

            foreach (Vector3 point in _landmarkPoints)
            {
                Vector2 at = Plot(point);
                Diamond(mesh, at, 4.8f * _unit, Shadow);
                Diamond(mesh, at, 3.8f * _unit, M0Hud.Muted);
                Diamond(mesh, at, 2.1f * _unit, Shadow);
            }
            DrawFootprints(mesh);
            DrawDoors(mesh);
            if (_returnTarget.HasValue)
                DrawGuide(mesh, _returnTarget.Value);
            DrawPlayer(mesh);
        }

        private Vector3 WorldOffset(Vector3 worldPoint) =>
            LocalOffset(_space.Frame.InverseTransformPoint(worldPoint));

        private Vector3 LocalOffset(Vector3 localPoint) =>
            _localToChart * (localPoint - _cellCenter);

        private Vector2 Project(Vector3 point)
        {
            if (!_cutaway)
                return new Vector2(point.x, point.z);
            Vector3 projected = _chartToMap * point;
            return new Vector2(projected.x, projected.y);
        }

        private Vector2 Plot(Vector3 point) => _center + Project(point) * _scale;

        private void DrawFootprints(VertexHelper mesh)
        {
            // The saved samples include separate visits and resets. A dotted path
            // preserves each observed point without linking unrelated visits.
            for (int i = 0; i < _footprints.Count; i++)
            {
                Vector3 point = LocalOffset(_footprints[i]);
                if (point.sqrMagnitude > _radius * _radius || (point - _player).sqrMagnitude < .16f)
                    continue;
                Color tint = M0Hud.Pale;
                tint.a = Mathf.Lerp(.28f, .78f, (i + 1f) / _footprints.Count);
                DotWithBorder(mesh, Plot(point), 1.36f, tint);
            }
        }

        private void DrawDoors(VertexHelper mesh)
        {
            foreach (PortalEndpoint door in _doors)
            {
                if (!door.Node.Equals(_space.Id) || door == _returnDoor)
                    continue;
                bool bookshelf = door.Id == "bookshelf-out";
                if (!door.Open && !bookshelf)
                    continue;
                Transform frame = door.Frame;
                Vector3 at = frame.InverseTransformPoint(_worldPlayer);
                Vector3 point = WorldOffset(
                    frame.TransformPoint(
                        new Vector3(
                            Mathf.Clamp(at.x, -door.HalfSize.x, door.HalfSize.x),
                            Mathf.Clamp(at.y, -door.HalfSize.y, door.HalfSize.y),
                            0
                        )
                    )
                );
                if (point.sqrMagnitude > _radius * _radius)
                    continue;

                if (bookshelf)
                {
                    DoorFrame(mesh, door);
                    if (!door.Open)
                        continue;
                }
                DrawMarker(
                    mesh,
                    point,
                    door.Open && _profile.Walked(door.Id) ? M0Hud.Pale : Passage
                );
            }
        }

        private void DoorFrame(VertexHelper mesh, PortalEndpoint door)
        {
            Transform frame = door.Frame;
            Vector3 x = frame.right * door.HalfSize.x;
            Vector2 left = Plot(WorldOffset(frame.position - x));
            Vector2 right = Plot(WorldOffset(frame.position + x));
            Line(mesh, left, right, 2.8f * _unit, M0Hud.Accent);
        }

        private void DrawGuide(VertexHelper mesh, Vector3 point)
        {
            Vector3 start = _player;
            if (!ExplorationNavigation.ClipMapSegment(ref start, ref point, _radius))
                return;
            Vector2 from = Plot(start);
            Vector2 to = Plot(point);
            Vector2 delta = to - from;
            Dash(mesh, from, to, 1.8f, M0Hud.Accent);
            if (delta.sqrMagnitude < 81f * _unit * _unit)
            {
                // Short steps can project underneath the player at corridor scale.
                // Keep their measured location and show the bearing beside the player.
                Vector2 direction = delta.normalized;
                if (delta.sqrMagnitude < .0025f)
                    direction = Vector2.up * Mathf.Sign(point.y - start.y);
                Dash(
                    mesh,
                    from + direction * (7f * _unit),
                    from + direction * (14f * _unit),
                    1.65f,
                    M0Hud.Accent
                );
                Vector2 bearing = from + direction * (16f * _unit);
                Arrow(mesh, bearing, direction, 5f, M0Hud.Accent);
                return;
            }
            DrawMarker(mesh, point, M0Hud.Accent);
        }

        private void DrawMarker(VertexHelper mesh, Vector3 offset, Color tint)
        {
            Vector2 point = Plot(offset);
            float height = offset.y - _player.y;
            if (Mathf.Abs(height) < .57f)
            {
                DotWithBorder(mesh, point, 3.1f, tint);
                return;
            }

            DotWithBorder(mesh, point, 2.4f, tint);
            Arrow(
                mesh,
                point + Vector2.right * 6f * _unit,
                Vector2.up * Mathf.Sign(height),
                3.4f,
                tint
            );
        }

        private void DrawPlayer(VertexHelper mesh)
        {
            Vector2 actor = Plot(_player);
            DotWithBorder(mesh, actor, 7f, Shadow);
            Vector2 direction = _facing.sqrMagnitude > .01f ? _facing : Vector2.up;
            Arrow(mesh, actor, direction, 6.5f, M0Hud.Pale);
        }

        private void Arrow(VertexHelper mesh, Vector2 at, Vector2 direction, float size, Color tint)
        {
            Vector2 ahead = direction * _unit * size;
            Vector2 side = new Vector2(direction.y, -direction.x) * _unit * size;
            Triangle(
                mesh,
                at + ahead * 1.28f,
                at - ahead * .88f - side * .95f,
                at - ahead * .88f + side * .95f,
                Shadow
            );
            Triangle(
                mesh,
                at + ahead,
                at - ahead * .52f - side * .68f,
                at - ahead * .52f + side * .68f,
                tint
            );
        }

        private void Dash(VertexHelper mesh, Vector2 a, Vector2 b, float width, Color tint)
        {
            Vector2 span = b - a;
            float length = span.magnitude;
            if (length < 1f)
                return;
            Vector2 step = span / length;
            for (float t = 0; t < length; t += 5f * _unit)
            {
                Vector2 start = a + step * t;
                Vector2 end = a + step * Mathf.Min(length, t + 2.8f * _unit);
                Line(mesh, start, end, (width + 1.5f) * _unit, Shadow);
                Line(mesh, start, end, width * _unit, tint);
            }
        }

        private void DotWithBorder(VertexHelper mesh, Vector2 at, float radius, Color tint)
        {
            Diamond(mesh, at, (radius + 1.1f) * _unit, Shadow * new Color(1, 1, 1, tint.a));
            Diamond(mesh, at, radius * _unit, tint);
        }

        private static void Diamond(VertexHelper mesh, Vector2 at, float radius, Color tint)
        {
            Vector2 right = Vector2.right * radius;
            Vector2 up = Vector2.up * radius;
            Quad(mesh, at - up, at - right, at + up, at + right, tint);
        }

        private static void Line(VertexHelper mesh, Vector2 a, Vector2 b, float width, Color tint)
        {
            Vector2 direction = (b - a).normalized;
            Vector2 normal = new Vector2(-direction.y, direction.x) * width * 0.5f;
            Quad(mesh, a - normal, a + normal, b + normal, b - normal, tint);
        }

        private static void Quad(
            VertexHelper mesh,
            Vector2 a,
            Vector2 b,
            Vector2 c,
            Vector2 d,
            Color tint
        )
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddVert(d, tint, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }

        private static void Triangle(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Color tint)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
        }
    }
}
