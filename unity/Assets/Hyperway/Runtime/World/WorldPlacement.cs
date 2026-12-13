using System.Collections.Generic;
using UnityEngine;
using PhysicsApi = UnityEngine.Physics;

namespace Hyperway.World
{
    public static class WorldPlacement
    {
        public static bool InFrontOfEntrance(
            Rigidbody body,
            BodyState candidate,
            Transform entrance
        )
        {
            Quaternion delta = candidate.Rotation * Quaternion.Inverse(body.rotation);
            bool found = false;
            foreach (Collider shape in body.GetComponentsInChildren<Collider>())
            {
                if (!shape.enabled || shape.isTrigger || shape.attachedRigidbody != body)
                    continue;
                found = true;
                Vector3 center = candidate.Position + delta * (shape.bounds.center - body.position);
                Vector3 normal = Quaternion.Inverse(delta) * entrance.forward;
                Vector3 extents = shape.bounds.extents;
                float radius =
                    Mathf.Abs(normal.x) * extents.x
                    + Mathf.Abs(normal.y) * extents.y
                    + Mathf.Abs(normal.z) * extents.z;
                if (Vector3.Dot(center - entrance.position, entrance.forward) < radius + 0.015f)
                    return false;
            }
            return found;
        }

        /// <summary>Query a candidate without moving its collider or changing the active node.</summary>
        public static bool Clear(
            Rigidbody body,
            BodyState candidate,
            ISet<Rigidbody> ignored,
            Vector3? movement = null
        )
        {
            Quaternion delta = candidate.Rotation * Quaternion.Inverse(body.rotation);
            foreach (Collider shape in body.GetComponentsInChildren<Collider>())
            {
                if (!shape.enabled || shape.isTrigger || shape.attachedRigidbody != body)
                    continue;
                Vector3 center = candidate.Position + delta * (shape.bounds.center - body.position);
                Vector3 position =
                    candidate.Position + delta * (shape.transform.position - body.position);
                Quaternion rotation = delta * shape.transform.rotation;
                foreach (
                    Collider obstacle in PhysicsApi.OverlapSphere(
                        center,
                        shape.bounds.extents.magnitude + 0.02f,
                        ~0,
                        QueryTriggerInteraction.Ignore
                    )
                )
                {
                    if (
                        obstacle.attachedRigidbody != null
                        && ignored.Contains(obstacle.attachedRigidbody)
                    )
                        continue;
                    if (
                        PhysicsApi.ComputePenetration(
                            shape,
                            position,
                            rotation,
                            obstacle,
                            obstacle.transform.position,
                            obstacle.transform.rotation,
                            out Vector3 separation,
                            out float depth
                        )
                        && (
                            depth > 0.015f
                            || (
                                movement.HasValue
                                && Vector3.Dot(separation, movement.Value.normalized) < -0.0001f
                            )
                        )
                    )
                        return false;
                }
            }
            return true;
        }

        public static bool Support(Vector3 center, Vector3 up, float distance)
        {
            foreach (
                RaycastHit hit in PhysicsApi.RaycastAll(
                    center,
                    -up,
                    distance,
                    ~0,
                    QueryTriggerInteraction.Ignore
                )
            )
                if (hit.collider.attachedRigidbody == null && Vector3.Dot(hit.normal, up) > 0.65f)
                    return true;
            return false;
        }

        public static bool ClearEntrancePath(
            Rigidbody body,
            BodyState candidate,
            Transform exit,
            ISet<Rigidbody> ignored
        )
        {
            Vector3 start =
                candidate.Position
                - exit.forward * Vector3.Dot(candidate.Position - exit.position, exit.forward);
            BodyState startState = new BodyState(
                start,
                candidate.Rotation,
                candidate.Velocity,
                candidate.AngularVelocity
            );
            Vector3 travel = candidate.Position - start;
            if (!Clear(body, startState, ignored, travel))
                return false;
            if (travel.sqrMagnitude < 0.000001f)
                return true;
            Quaternion delta = candidate.Rotation * Quaternion.Inverse(body.rotation);
            foreach (Collider shape in body.GetComponentsInChildren<Collider>())
            {
                if (!shape.enabled || shape.isTrigger || shape.attachedRigidbody != body)
                    continue;
                Vector3 center = start + delta * (shape.bounds.center - body.position);
                Vector3 extents = Vector3.Max(
                    shape.bounds.extents - Vector3.one * 0.005f,
                    Vector3.one * 0.001f
                );
                foreach (
                    RaycastHit hit in PhysicsApi.BoxCastAll(
                        center,
                        extents,
                        travel.normalized,
                        delta,
                        travel.magnitude,
                        ~0,
                        QueryTriggerInteraction.Ignore
                    )
                )
                {
                    if (hit.rigidbody != null && ignored.Contains(hit.rigidbody))
                        continue;
                    if (hit.distance > 0.001f)
                        return false;
                    // Tangent floor contacts are harmless; an initial overlap with a thin
                    // blocker ahead must not be discarded as a zero-distance cast hit.
                    Vector3 outward = center - hit.collider.ClosestPoint(center);
                    if (
                        outward.sqrMagnitude < 0.000001f
                        || Vector3.Dot(outward.normalized, travel.normalized) < -0.0001f
                    )
                        return false;
                }
            }
            return true;
        }

        public static BodyState Offset(BodyState state, Vector3 offset) =>
            new BodyState(
                state.Position + offset,
                state.Rotation,
                state.Velocity,
                state.AngularVelocity
            );
    }
}
