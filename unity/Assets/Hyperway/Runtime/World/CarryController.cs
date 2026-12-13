using Hyperway.Input;
using UnityEngine;
using PhysicsApi = UnityEngine.Physics;

namespace Hyperway.World
{
    [DefaultExecutionOrder(50)]
    public sealed class CarryController : MonoBehaviour
    {
        private const float Reach = 2.5f;
        private static readonly float DownwardAimCosine = Mathf.Cos(12f * Mathf.Deg2Rad);
        private readonly RaycastHit[] _hits = new RaycastHit[16];
        private RuntimeWorld _world;
        private Camera _view;
        private ExplorerHands _hands;
        public float GripClosure => _hands?.Closure ?? 0f;
        public float LeftClosure => _hands?.LeftClosure ?? 0f;
        public float RightClosure => _hands?.RightClosure ?? 0f;
        public GripHand PrimaryHand => _hands.PrimaryHand;

        public Vector3 WristViewport(GripHand side) => _hands.WristViewport(side);

        public Vector3 KnuckleViewport(GripHand side) => _hands.KnuckleViewport(side);

        public Vector3 SleeveViewport(GripHand side, bool nearWrist) =>
            _hands.SleeveViewport(side, nearWrist);

        public Vector3 PalmViewport(GripHand side) => _hands.PalmViewport(side);

        public bool SupportGrip => _world.HeldBody != null && _hands.SupportGrip;
        private bool _holding;
        private bool _waitForRelease;
        public Rigidbody TargetBody { get; private set; }
        public bool CanGrabTarget => TargetBody != null;

        public void Configure(RuntimeWorld world, Camera view)
        {
            _world = world;
            _view = view;
            _hands = new ExplorerHands(view);
            _world.ResetPerformed += CancelUntilRelease;
        }

        private void CancelUntilRelease()
        {
            _world.Release();
            _holding = false;
            _waitForRelease = true;
            TargetBody = null;
        }

        private void OnDestroy()
        {
            if (_world != null)
                _world.ResetPerformed -= CancelUntilRelease;
            _hands?.Dispose();
        }

        public void RequestHold(
            bool hold,
            bool previewTarget = false,
            GripHand hand = GripHand.Right,
            bool support = false
        )
        {
            if (_world == null)
                return;
            if (_waitForRelease)
            {
                if (!hold)
                    _waitForRelease = false;
                return;
            }
            TargetBody = null;
            if (!hold)
            {
                _world.Release();
                TargetBody = previewTarget ? FindTarget()?.Body : null;
            }
            else if (!_holding && _world.HeldBody == null)
            {
                ObjectBinding target = FindTarget();
                if (target != null && _world.Grab(target.Id))
                    _hands.PrimaryHand = hand;
            }
            _hands.SupportGrip = hold && _world.HeldBody != null && support;
            _holding = hold;
        }

        private ObjectBinding FindTarget()
        {
            Vector3 eye = _view.transform.position;
            Vector3 forward = _view.transform.forward;
            int count = PhysicsApi.SphereCastNonAlloc(
                eye,
                0.12f,
                forward,
                _hits,
                Reach,
                ~0,
                QueryTriggerInteraction.Ignore
            );
            RaycastHit[] hits = _hits;
            if (count == hits.Length)
            {
                // NonAlloc may omit the nearest hit when its buffer fills.
                hits = PhysicsApi.SphereCastAll(
                    eye,
                    0.12f,
                    forward,
                    Reach,
                    ~0,
                    QueryTriggerInteraction.Ignore
                );
                count = hits.Length;
            }
            Rigidbody first = null;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.rigidbody != _world.Explorer && hit.distance < nearest)
                {
                    nearest = hit.distance;
                    first = hit.rigidbody;
                }
            }
            // Preserve direct pickup in every gravity regime. A static obstacle has no rigidbody.
            if (first != null)
                foreach (ObjectBinding item in _world.Objects)
                    if (item.Body == first && _world.CanPickUp(item))
                        return item;

            if (Vector3.Dot(forward, _world.GravityAt(_world.Session.CurrentNode, eye)) <= 0)
                return null;

            // When looking down, the floor can be the closest hit beside a small dropped object.
            // Test a narrow cone and require a direct, in-reach sightline to the actual body.
            ObjectBinding best = null;
            float bestCosine = DownwardAimCosine;
            float bestDistance = float.PositiveInfinity;
            foreach (ObjectBinding item in _world.Objects)
            {
                if (!_world.CanPickUp(item))
                    continue;
                Vector3 offset = item.Body.worldCenterOfMass - eye;
                float cosine = Vector3.Dot(forward, offset.normalized);
                if (
                    cosine < bestCosine
                    || (cosine == bestCosine && offset.sqrMagnitude >= bestDistance)
                )
                    continue;
                if (
                    !PhysicsApi.Raycast(
                        eye,
                        offset,
                        out RaycastHit visible,
                        Reach,
                        ~0,
                        QueryTriggerInteraction.Ignore
                    )
                    || visible.rigidbody != item.Body
                )
                    continue;
                best = item;
                bestCosine = cosine;
                bestDistance = offset.sqrMagnitude;
            }
            return best;
        }

        private void FixedUpdate()
        {
            Rigidbody body = _world?.HeldBody;
            if (!_holding || body == null)
                return;
            Rigidbody explorer = _world.Explorer;
            Transform view = _view.transform;
            // Use the physics pose for the spring and the interpolated poses for drawing.
            Quaternion viewRotation = explorer.rotation * view.localRotation;
            Vector3 viewPosition = explorer.position + explorer.rotation * view.localPosition;
            Vector3 offset =
                viewPosition + viewRotation * _hands.HoldPointInView - body.worldCenterOfMass;
            Vector3 relativeVelocity = body.velocity - explorer.velocity;
            Vector3 acceleration = Vector3.ClampMagnitude(
                offset * 155
                    - relativeVelocity * 23
                    - _world.GravityAt(_world.Session.CurrentNode, body.worldCenterOfMass),
                165
            );
            body.AddForce(acceleration, ForceMode.Acceleration);

            // Turn the same dynamic cylinder into the opposed-thumb grip without
            // freezing its rotation. Contact with an obstacle still resists the hand.
            Quaternion delta = viewRotation * _hands.GripInView * Quaternion.Inverse(body.rotation);
            delta.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180)
                angle -= 360;
            Vector3 torque = axis * (angle * Mathf.Deg2Rad * 105) - 17 * body.angularVelocity;
            body.AddTorque(Vector3.ClampMagnitude(torque, 85), ForceMode.Acceleration);
        }

        private void LateUpdate()
        {
            if (_hands == null)
                return;
            Rigidbody explorer = _world.Explorer;
            bool floating =
                _world
                    .GravityAt(_world.Session.CurrentNode, explorer.worldCenterOfMass)
                    .sqrMagnitude <= .01f;
            _hands.Draw(_world.HeldBody, explorer.velocity.magnitude, floating);
        }

        private void OnEnable() => _hands?.SetVisible(true);

        private void OnDisable()
        {
            RequestHold(false);
            _hands?.SetVisible(false);
            _holding = false;
        }
    }
}
