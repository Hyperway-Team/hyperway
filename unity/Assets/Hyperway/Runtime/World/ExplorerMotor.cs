using Hyperway.Input;
using Hyperway.Physics;
using UnityEngine;
using PhysicsApi = UnityEngine.Physics;

namespace Hyperway.World
{
    [RequireComponent(typeof(Rigidbody), typeof(GravityBody), typeof(CapsuleCollider))]
    public sealed class ExplorerMotor : MonoBehaviour
    {
        private const float StepHeight = .55f;
        private const float StepSkin = .022f;
        private const float JumpHeight = 1f;
        private Rigidbody _body;
        private CapsuleCollider _capsule;
        private GravityBody _gravity;
        private Camera _view;
        private OperationIntent _intent;
        private bool _jumpRequested;
        private float _revisitSpeedScale = 1f;
        private PhysicMaterial _movementSurface;
        private PhysicMaterial _revisitSurface;
        private bool _lowSpeedRevisit;
        private float _pitch;
        private float _pointerYaw;
        private bool _walkingIntoFlight;
        private float _doorwayPitch;
        public float TurnSensitivity { get; set; } = 1f;
        public float FlightSpeed { get; set; } = 3f;
        public float Lift { get; set; }
        public float Roll { get; set; }
        public bool ComfortTurn { get; set; }

        private void Awake()
        {
            _body = GetComponent<Rigidbody>();
            _capsule = GetComponent<CapsuleCollider>();
            _movementSurface = _capsule.sharedMaterial;
            _gravity = GetComponent<GravityBody>();
        }

        public void Configure(Camera view) => _view = view;

        public static ExplorerMotor Create(
            Transform parent,
            Vector3 position,
            float farClip,
            out Rigidbody actor,
            out Camera view
        )
        {
            var explorer = new GameObject("Explorer");
            explorer.transform.SetParent(parent, false);
            explorer.transform.localPosition = position;
            CapsuleCollider capsule = explorer.AddComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = 0.3f;
            actor = explorer.AddComponent<Rigidbody>();
            actor.constraints = RigidbodyConstraints.FreezeRotation;
            actor.interpolation = RigidbodyInterpolation.Interpolate;
            actor.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            explorer.AddComponent<GravityBody>();
            view = new GameObject("Local first-person view").AddComponent<Camera>();
            view.transform.SetParent(explorer.transform, false);
            view.transform.localPosition = Vector3.up * 0.65f;
            view.nearClipPlane = 0.04f;
            view.farClipPlane = farClip;
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(0.02f, 0.03f, 0.05f);
            view.gameObject.AddComponent<AudioListener>();
            var motor = explorer.AddComponent<ExplorerMotor>();
            motor.Configure(view);
            return motor;
        }

        public void ClearIntent()
        {
            _intent = default;
            _jumpRequested = false;
            SetRevisitMotion(1f, false);
            _walkingIntoFlight = false;
            _pointerYaw = 0;
            Lift = 0;
            Roll = 0;
        }

        public float Pitch => _pitch;

        internal void BeginFlightFromFloor()
        {
            _walkingIntoFlight = _intent.Move.y > .001f;
            _doorwayPitch = _pitch;
        }

        public void ResetLook(float pitch = 0)
        {
            _pitch = pitch;
            _view.transform.localRotation = Quaternion.Euler(pitch, 0, 0);
            ClearIntent();
        }

        public void Reorient(Vector3 referenceForward, bool upright = false)
        {
            ResetLook();
            Vector3 acceleration = _gravity.CurrentAcceleration;
            Vector3 up =
                acceleration.sqrMagnitude > 0.01f ? -acceleration.normalized
                : upright ? Vector3.up
                : _body.rotation * Vector3.up;
            var heading = Vector3.ProjectOnPlane(referenceForward, up);
            if (heading.sqrMagnitude > 0.001f)
                _body.rotation = Quaternion.LookRotation(heading, up);
        }

        // Default ground friction can absorb the whole displacement of a very slow
        // timed walk. Apply the low-friction surface only while the navigator needs it.
        internal void SetRevisitMotion(float speedScale, bool lowSpeed)
        {
            _revisitSpeedScale = speedScale;
            if (_lowSpeedRevisit == lowSpeed)
                return;
            _lowSpeedRevisit = lowSpeed;
            if (lowSpeed && _revisitSurface == null)
                _revisitSurface = new PhysicMaterial("Slow revisit traction")
                {
                    dynamicFriction = 0f,
                    staticFriction = 0f,
                    frictionCombine = PhysicMaterialCombine.Minimum,
                };
            _capsule.sharedMaterial = lowSpeed ? _revisitSurface : _movementSurface;
        }

        private void OnDestroy()
        {
            if (_revisitSurface != null)
                Destroy(_revisitSurface);
        }

        public void Read(OperationIntent intent, float deltaSeconds, Vector2 pointerTurn = default)
        {
            _intent = intent;
            _jumpRequested = !intent.Cancel && (_jumpRequested || intent.Jump);
            if (intent.Move.y <= .001f)
                _walkingIntoFlight = false;
            // Mouse axes report displacement since the previous frame. Rate-based inputs use time.
            pointerTurn *= TurnSensitivity;
            if (ComfortTurn)
                pointerTurn = Vector2.ClampMagnitude(
                    pointerTurn,
                    100f * Mathf.Clamp(deltaSeconds, 0, 0.05f)
                );
            _pointerYaw += pointerTurn.x;
            float pitchRate = intent.Look.y * TurnSensitivity * 65f;
            if (ComfortTurn)
                pitchRate = Mathf.Clamp(pitchRate, -75f, 75f);
            _pitch = Mathf.Clamp(_pitch - pitchRate * deltaSeconds - pointerTurn.y, -75, 75);
            _view.transform.localRotation = Quaternion.Euler(_pitch, 0, 0);
        }

        // Probe the riser, reachable tread and headroom in the active gravity frame.
        // Raising the capsule only after those checks lets the normal movement cross the edge.
        private void StepUp(Vector3 up, Vector3 planarVelocity)
        {
            float speed = planarVelocity.magnitude;
            if (speed < .05f || Mathf.Abs(Vector3.Dot(_body.velocity, up)) > .8f)
                return;

            float radius = _capsule.radius - StepSkin;
            float halfSpine = _capsule.height * .5f - _capsule.radius;
            Vector3 center = _body.position;
            Vector3 lower = center - up * halfSpine;
            Vector3 upper = center + up * halfSpine;
            Vector3 foot = Foot(up);
            const QueryTriggerInteraction triggers = QueryTriggerInteraction.Ignore;
            int layers = PhysicsApi.DefaultRaycastLayers;
            if (!HasGround(up))
                return;

            Vector3 direction = planarVelocity / speed;
            float travel = speed * Time.fixedDeltaTime + StepSkin * 2;
            if (
                !PhysicsApi.CapsuleCast(
                    lower,
                    upper,
                    radius,
                    direction,
                    out var wall,
                    travel,
                    layers,
                    triggers
                )
                || wall.rigidbody != null
                || Vector3.Dot(wall.normal, up) >= .65f
            )
                return;

            Vector3 beyond = Vector3.ProjectOnPlane(wall.point - foot, up) + direction * .08f;
            if (
                !PhysicsApi.Raycast(
                    foot + beyond + up * (StepHeight + .04f),
                    -up,
                    out var tread,
                    StepHeight + .04f,
                    layers,
                    triggers
                )
                || tread.rigidbody != null
                || Vector3.Dot(tread.normal, up) < .65f
            )
                return;

            float rise = Vector3.Dot(tread.point - foot, up);
            if (rise < .035f || rise > StepHeight)
                return;

            Vector3 lift = up * (rise + StepSkin);
            if (
                PhysicsApi.CapsuleCast(lower, upper, radius, up, lift.magnitude, layers, triggers)
                || PhysicsApi.CapsuleCast(
                    lower + lift,
                    upper + lift,
                    radius,
                    direction,
                    travel,
                    layers,
                    triggers
                )
            )
                return;
            _body.position += lift;
            _body.velocity = planarVelocity;
        }

        private Vector3 Foot(Vector3 up) => _body.position - up * (_capsule.height * .5f);

        private bool HasGround(Vector3 up) =>
            PhysicsApi.Raycast(
                Foot(up) + up * .12f,
                -up,
                out var ground,
                .24f,
                PhysicsApi.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore
            )
            && Vector3.Dot(ground.normal, up) >= .65f;

        private void FixedUpdate()
        {
            bool jump = _jumpRequested;
            _jumpRequested = false;
            Vector3 acceleration = _gravity.CurrentAcceleration;
            bool floating = acceleration.sqrMagnitude <= 0.01f;
            Vector3 up = floating ? _body.rotation * Vector3.up : -acceleration.normalized;
            float yawRate = _intent.Look.x * TurnSensitivity * 80f;
            if (ComfortTurn)
                yawRate = Mathf.Clamp(yawRate, -100f, 100f);
            Quaternion rotation =
                Quaternion.FromToRotation(_body.rotation * Vector3.up, up)
                * _body.rotation
                * Quaternion.AngleAxis(yawRate * Time.fixedDeltaTime + _pointerYaw, Vector3.up);
            _pointerYaw = 0;
            if (floating && Mathf.Abs(Roll) > 0.001f)
                rotation *= Quaternion.AngleAxis(Roll * 55 * Time.fixedDeltaTime, Vector3.forward);
            _body.MoveRotation(rotation);
            GravityFrame.Basis(up, rotation, out Vector3 right, out Vector3 forward);
            if (floating)
            {
                Vector3 lookForward = rotation * Quaternion.Euler(_pitch, 0, 0) * Vector3.forward;
                if (Mathf.Abs(_pitch - _doorwayPitch) > 6f || Mathf.Abs(Lift) > .001f)
                    _walkingIntoFlight = false;
                // Finish the existing floor step at walking speed, even if looking down
                // at the sill. A fresh forward stroke or a deliberate pitch/lift starts flight.
                var travelForward = _walkingIntoFlight ? forward : lookForward;
                _body.velocity =
                    Vector3.ClampMagnitude(
                        right * _intent.Move.x + travelForward * _intent.Move.y + up * Lift,
                        1f
                    ) * (_walkingIntoFlight ? 3f : FlightSpeed * _revisitSpeedScale);
            }
            else
            {
                Vector3 planarVelocity =
                    (right * _intent.Move.x + forward * _intent.Move.y) * (3f * _revisitSpeedScale);
                _body.velocity = Vector3.Project(_body.velocity, up) + planarVelocity;
                if (jump && Mathf.Abs(Vector3.Dot(_body.velocity, up)) <= .6f && HasGround(up))
                    _body.velocity =
                        planarVelocity + up * Mathf.Sqrt(2f * acceleration.magnitude * JumpHeight);
                else
                    StepUp(up, planarVelocity);
            }
        }
    }
}
