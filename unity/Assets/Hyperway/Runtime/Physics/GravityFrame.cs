using UnityEngine;

namespace Hyperway.Physics
{
    public static class GravityFrame
    {
        public static void Basis(
            Vector3 up,
            Quaternion orientation,
            out Vector3 right,
            out Vector3 forward
        )
        {
            up.Normalize();
            right = Vector3.ProjectOnPlane(orientation * Vector3.right, up);
            if (right.sqrMagnitude < 0.000001f)
                right = Vector3.ProjectOnPlane(
                    Mathf.Abs(Vector3.Dot(up, Vector3.right)) < 0.9f
                        ? Vector3.right
                        : Vector3.forward,
                    up
                );
            right.Normalize();
            forward = Vector3.Cross(right, up).normalized;
        }
    }
}
