using System;
using System.Collections.Generic;
using UnityEngine;

namespace Hyperway.Physics
{
    public readonly struct GravityZone
    {
        public string Id { get; }
        public Bounds Bounds { get; }
        public int Priority { get; }
        public Vector3 Acceleration { get; }

        public GravityZone(string id, Bounds bounds, int priority, Vector3 acceleration)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("Region ID must not be blank", nameof(id));
            Id = id;
            Bounds = bounds;
            Priority = priority;
            Acceleration = acceleration;
        }
    }

    public static class GravityField
    {
        /// <summary>World acceleration in m/s². Equal priorities use ordinal stable IDs.</summary>
        public static Vector3 At(Vector3 point, IReadOnlyList<GravityZone> zones, Vector3 fallback)
        {
            GravityZone? selected = null;
            foreach (GravityZone zone in zones)
            {
                if (
                    zone.Bounds.Contains(point)
                    && (
                        !selected.HasValue
                        || zone.Priority > selected.Value.Priority
                        || (
                            zone.Priority == selected.Value.Priority
                            && string.CompareOrdinal(zone.Id, selected.Value.Id) < 0
                        )
                    )
                )
                    selected = zone;
            }
            return selected.HasValue ? selected.Value.Acceleration : fallback;
        }
    }
}
