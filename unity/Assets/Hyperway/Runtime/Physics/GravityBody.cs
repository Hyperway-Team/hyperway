using System;
using UnityEngine;

namespace Hyperway.Physics
{
    [RequireComponent(typeof(Rigidbody))]
    // Apply the gravity of the occupied node after PortalNetwork commits a crossing.
    [DefaultExecutionOrder(200)]
    public sealed class GravityBody : MonoBehaviour
    {
        public Vector3 Acceleration { get; set; } = Vector3.down * 9.81f;
        public Func<Vector3, Vector3> Query { get; set; }
        public Vector3 CurrentAcceleration =>
            Query == null ? Acceleration : Query(_body.worldCenterOfMass);
        private Rigidbody _body;

        private void Awake()
        {
            _body = GetComponent<Rigidbody>();
            _body.useGravity = false;
        }

        private void FixedUpdate() => _body.AddForce(CurrentAcceleration, ForceMode.Acceleration);
    }
}
