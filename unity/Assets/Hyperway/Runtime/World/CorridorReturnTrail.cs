using System.Collections.Generic;
using UnityEngine;

namespace Hyperway.World
{
    // Positions are in the original corridor frame. Translating the physics origin
    // never changes a turn. Store corners rather than every frame on a long straight run.
    internal sealed class CorridorReturnTrail
    {
        private readonly List<Vector3> _walk = new List<Vector3>();
        private Vector3[] _return;
        private int _next;
        private Vector3 _segmentDirection;
        private Vector3 _guidePosition;

        public void Reset(Vector3 doorway)
        {
            _walk.Clear();
            _segmentDirection = Vector3.zero;
            _walk.Add(doorway);
            EndGuide();
        }

        public void Record(Vector3 point)
        {
            int end = _walk.Count - 1;
            if (end < 0 || Vector3.Distance(point, _walk[end]) < .35f)
                return;
            if (end > 0)
            {
                var previous = _walk[end - 1];
                var axis = _segmentDirection;
                float along = Vector3.Dot(point - previous, axis);
                float side = (point - previous - along * axis).magnitude;
                if (side < .06f)
                {
                    if (along > .3f)
                        _walk[end] = point;
                    else
                    {
                        _walk.RemoveAt(end);
                        if (Vector3.Distance(previous, point) >= .35f)
                        {
                            _segmentDirection = (point - previous).normalized;
                            _walk.Add(point);
                        }
                        else if (_walk.Count >= 2)
                            _segmentDirection = (previous - _walk[_walk.Count - 2]).normalized;
                    }
                    return;
                }
            }
            _segmentDirection = (point - _walk[end]).normalized;
            _walk.Add(point);
        }

        public void BeginGuide(Vector3 point)
        {
            Record(point);
            _guidePosition = point;
            _return = _walk.ToArray();
            _next = _return.Length - 1;
        }

        public void EndGuide() => _return = null;

        public bool Next(Vector3 point, out Vector3 target)
        {
            target = default;
            if (_return == null || _next < 0)
                return false;
            Vector3 travel = point - _guidePosition;
            float length = travel.magnitude;
            var direction = length > .001f ? travel / length : Vector3.zero;
            while (_next >= 0)
            {
                // Refresh can span several metres at flight speed. Detect a waypoint
                // passed between samples as well as one reached at the current pose.
                float along = Mathf.Clamp(
                    Vector3.Dot(_return[_next] - _guidePosition, direction),
                    0,
                    length
                );
                if (Vector3.Distance(_guidePosition + direction * along, _return[_next]) >= .72f)
                    break;
                _next--;
            }
            _guidePosition = point;
            if (_next < 0)
                return false;
            // Show at most the local segment of a long verified straight path.
            target = Vector3.MoveTowards(point, _return[_next], 6f);
            return true;
        }
    }
}
