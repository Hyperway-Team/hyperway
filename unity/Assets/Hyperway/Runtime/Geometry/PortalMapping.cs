using UnityEngine;

namespace Hyperway.Geometry
{
    /// <summary>Rigid portal mapping in metres; source and exit frames have unit scale.</summary>
    public readonly struct PortalMapping
    {
        private readonly Vector3 _source;
        private readonly Vector3 _destination;
        private readonly Quaternion _rotation;

        public PortalMapping(
            Vector3 source,
            Quaternion sourceRotation,
            Vector3 destination,
            Quaternion destinationRotation
        )
        {
            _source = source;
            _destination = destination;
            _rotation =
                destinationRotation
                * Quaternion.AngleAxis(180, Vector3.up)
                * Quaternion.Inverse(sourceRotation);
        }

        public Vector3 Position(Vector3 worldPosition) =>
            _destination + _rotation * (worldPosition - _source);

        public Vector3 Direction(Vector3 worldDirection) => _rotation * worldDirection;

        private PortalMapping(Vector3 source, Vector3 destination, Quaternion rotation)
        {
            _source = source;
            _destination = destination;
            _rotation = rotation;
        }

        /// <summary>Same local position in another stage; no portal-facing half turn.</summary>
        public static PortalMapping BetweenFrames(
            Vector3 source,
            Quaternion sourceRotation,
            Vector3 destination,
            Quaternion destinationRotation
        ) =>
            new PortalMapping(
                source,
                destination,
                destinationRotation * Quaternion.Inverse(sourceRotation)
            );

        public Quaternion Rotation(Quaternion worldRotation) => _rotation * worldRotation;
    }
}
