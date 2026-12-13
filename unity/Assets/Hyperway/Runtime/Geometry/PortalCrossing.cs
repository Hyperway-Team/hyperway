using UnityEngine;

namespace Hyperway.Geometry
{
    public static class PortalCrossing
    {
        private const float ContactSkin = 0.015f;

        /// <summary>Front to back segment-plane crossing in a unit-scale entrance frame.</summary>
        public static bool Fits(
            Vector3 previous,
            Vector3 current,
            Vector2 openingHalfSize,
            Vector2 bodyHalfSize
        )
        {
            if (
                previous.z < 0
                || current.z >= 0
                || openingHalfSize.x <= bodyHalfSize.x
                || openingHalfSize.y <= bodyHalfSize.y
            )
                return false;
            float fraction = previous.z / (previous.z - current.z);
            Vector3 crossing = Vector3.LerpUnclamped(previous, current, fraction);
            return Mathf.Abs(crossing.x) + bodyHalfSize.x <= openingHalfSize.x + ContactSkin
                && Mathf.Abs(crossing.y) + bodyHalfSize.y <= openingHalfSize.y + ContactSkin;
        }
    }
}
