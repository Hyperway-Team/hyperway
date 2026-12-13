using System;
using Hyperway.Input;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    // The two original hands are sculpted around the station cartridge in metres.
    // Their origin is its centre, so contact follows the actual rigidbody on turns,
    // collisions and portal crossings, including the short trip from floor to hand.
    public sealed class ExplorerHands
    {
        public const int RenderLayer = 9;
        private readonly Camera _view;
        private readonly CapsuleCollider _torso;
        private readonly GameObject _model;
        private readonly Glove[] _gloves;
        private Vector3 _gripInView;
        private Quaternion _rotationInView = Quaternion.identity;
        private float _stride;
        private Rigidbody _contactBody;

        // Centroid of the 48 points at the rolled cuff lip and index MCP vertex
        // 1996 from the sculpt's relaxed / gripped frames, in the right hand.
        private static readonly Vector3 Wrist = new Vector3(.11759997f, -.00227803f, -.1178f);
        private static readonly Vector3 OpenKnuckle = new Vector3(
            .09644888f,
            .03038047f,
            -.00122236f
        );
        private static readonly Vector3 ClosedKnuckle = new Vector3(
            .09369956f,
            .03039627f,
            .00777077f
        );

        // Cross-section centroids on the authored arm. The palm sample is the
        // midpoint of the dorsal and volar skin surfaces at z=-16 mm, y=-2 mm.
        private static readonly Vector3 SleeveMiddle = new Vector3(.14060f, -.00032f, -.199f);
        private static readonly Vector3 SleeveNear = new Vector3(.12390f, -.00140f, -.136f);
        private static readonly Vector3 OpenPalmAxis = new Vector3(.08714072f, -.002f, -.016f);
        private static readonly Vector3 ClosedPalmAxis = new Vector3(.09022246f, -.002f, -.016f);

        public Vector3 SleeveViewport(GripHand side, bool nearWrist)
        {
            var glove = _gloves[side == GripHand.Left ? 0 : 1];
            return _view.WorldToViewportPoint(
                glove.WorldPoint(nearWrist ? SleeveNear : SleeveMiddle)
            );
        }

        public Vector3 PalmViewport(GripHand side)
        {
            var glove = _gloves[side == GripHand.Left ? 0 : 1];
            return _view.WorldToViewportPoint(
                glove.WorldPoint(Vector3.Lerp(OpenPalmAxis, ClosedPalmAxis, glove.Closure))
            );
        }

        private static Vector3 Sided(Vector3 point, int side) =>
            new Vector3(side * point.x, point.y, point.z);

        public Vector3 WristViewport(GripHand side) =>
            _view.WorldToViewportPoint(_gloves[side == GripHand.Left ? 0 : 1].WristWorld);

        public Vector3 KnuckleViewport(GripHand side) =>
            _view.WorldToViewportPoint(_gloves[side == GripHand.Left ? 0 : 1].KnuckleWorld);

        public GripHand PrimaryHand { get; set; } = GripHand.Right;
        public bool SupportGrip { get; set; }
        public float LeftClosure => _gloves[0].Closure;
        public float RightClosure => _gloves[1].Closure;
        public float Closure => PrimaryHand == GripHand.Right ? RightClosure : LeftClosure;

        public ExplorerHands(Camera view)
        {
            _view = view;
            _torso = view.GetComponentInParent<CapsuleCollider>();
            var source = Resources.Load<GameObject>("ExplorerGlove");
            if (source == null)
                throw new InvalidOperationException(
                    "The ExplorerGlove Player resource is missing."
                );
            _model = UnityEngine.Object.Instantiate(source, view.transform, false);
            _model.name = "Explorer's gloves";
            _gloves = new[]
            {
                new Glove(_model, "LeftGlove", -1),
                new Glove(_model, "RightGlove", 1),
            };
            Draw(null, 0);
        }

        private float LensTangent => Mathf.Tan(_view.fieldOfView * Mathf.Deg2Rad * .5f);

        private Quaternion CarryRotationInView =>
            SupportGrip
                ? Quaternion.Euler(5, 0, 0)
                : Quaternion.Euler(5, (int)PrimaryHand * 6, (int)PrimaryHand * -11);

        private static Quaternion GripTwist(int side) => Quaternion.Euler(0, side * 15, 0);

        // Frame the visible wrist rather than the grip pivot. The free wrist can
        // mirror it without leaving the picture. Two seated hands flank one low centre.
        public Vector3 HoldPointInView
        {
            get
            {
                int side = (int)PrimaryHand;
                float depth = SupportGrip
                    ? Mathf.Clamp(.39f / LensTangent, .55f, .86f)
                    : Mathf.Clamp(.375f / LensTangent, .53f, .815f);
                Vector3 cuff = CarryRotationInView * GripTwist(side) * Sided(Wrist, side);
                float wristHalfHeight = (depth + cuff.z) * LensTangent;
                float lateral = SupportGrip
                    ? 0
                    : Mathf.Min(
                        .36f,
                        Mathf.Max(0, .765f * wristHalfHeight * _view.aspect - side * cuff.x)
                    );
                float wristY = (SupportGrip ? -.918f : -.896f) * wristHalfHeight;
                var goal = new Vector3(side * lateral, wristY - cuff.y, depth);
                if (_torso == null)
                    return goal;

                // Looking down turns the low pose back toward the player's chest.
                // Keep a cartridge-sized clearance in front of the actual capsule.
                var camera = _view.transform;
                Vector3 local = camera.localPosition + camera.localRotation * goal - _torso.center;
                float clearance = _torso.radius + .135f;
                float front = Mathf.Sqrt(Mathf.Max(0, clearance * clearance - local.x * local.x));
                return goal
                    + Quaternion.Inverse(camera.localRotation)
                        * Vector3.forward
                        * Mathf.Max(0, front - local.z);
            }
        }

        public Quaternion GripInView => CarryRotationInView;

        public void SetVisible(bool visible)
        {
            foreach (var glove in _gloves)
                glove.SetVisible(visible);
            if (_model != null)
                _model.SetActive(visible);
        }

        public void Dispose()
        {
            if (_model != null)
                UnityEngine.Object.Destroy(_model);
        }

        public void Draw(Rigidbody body, float speed, bool floating = false)
        {
            float seconds = Time.deltaTime;
            float available = 0;
            if (body != null)
            {
                Vector3 center = body.transform.TransformPoint(body.centerOfMass);
                float gap = Vector3.Distance(
                    _view.transform.InverseTransformPoint(center),
                    HoldPointInView
                );
                if (gap < .12f)
                    _contactBody = body;
                available =
                    _contactBody == body
                        ? 1
                        : 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.12f, .58f, gap));
                if (available > 0)
                {
                    _gripInView = _view.transform.InverseTransformPoint(center);
                    _rotationInView =
                        Quaternion.Inverse(_view.transform.rotation) * body.transform.rotation;
                }
            }
            else
                _contactBody = null;
            float walkSpeed = floating ? 0f : Mathf.Min(speed, 3f);
            _stride = Mathf.Repeat(_stride + seconds * walkSpeed * 2.8f, 2 * Mathf.PI);
            int primaryIndex = PrimaryHand == GripHand.Right ? 1 : 0;
            Glove lead = _gloves[primaryIndex];
            for (int i = 0; i < 2; i++)
            {
                bool primary = i == 0;
                Glove glove = primary ? lead : _gloves[1 - primaryIndex];
                int side = glove.Side;
                float motion = walkSpeed / 3f * Mathf.Sin(_stride + side * .25f);
                float breathing = floating ? 0f : Mathf.Sin(Time.time * 1.45f + side * .15f);
                float depth = Mathf.Clamp(.245f / LensTangent, .40f, .60f);
                float x = Mathf.Min(.195f, depth * LensTangent * _view.aspect * .49f);
                float y = -.88f * depth * LensTangent + .0017f * breathing + .0025f * motion;
                var restRotation = Quaternion.Euler(-15 + motion, 0, side * -7);
                Vector3 wristInView = new Vector3(side * x, y, depth);
                if (!primary && lead.Reach > 0)
                {
                    // Pair the wrist positions. Keep the free palm's own relaxed
                    // orientation instead of forcing its finger roots toward the load.
                    Vector3 reflectedWrist = Sided(
                        _view.transform.InverseTransformPoint(lead.WristWorld),
                        -1
                    );
                    restRotation = Quaternion.Slerp(
                        restRotation,
                        Quaternion.Euler(-9 + motion, side * 16, side * -6),
                        lead.Reach
                    );
                    wristInView = Vector3.Lerp(wristInView, reflectedWrist, lead.Reach);
                }
                Vector3 rest = wristInView - restRotation * Sided(Wrist, side);
                bool engaged = body != null && (primary || SupportGrip);
                float reach = glove.Advance(engaged ? available : 0f, seconds);
                var twist = GripTwist(side);
                var contact = _gripInView;
                float arch = Mathf.Sin(Mathf.PI * reach);
                glove.Place(
                    Vector3.Lerp(rest, contact, reach)
                        + new Vector3(side * .011f, -.018f, 0) * arch,
                    Quaternion.Slerp(restRotation, _rotationInView * twist, reach)
                );
            }
        }

        private sealed class Glove
        {
            private readonly Transform _root;
            private readonly SkinnedMeshRenderer[] _skins;
            private float _previousClosure = -1;
            public readonly int Side;
            private float _reach;
            public float Closure { get; private set; }
            public float Reach => Mathf.SmoothStep(0, 1, _reach);
            public Vector3 WristWorld => _root.TransformPoint(Sided(Wrist, Side));
            public Vector3 KnuckleWorld =>
                _root.TransformPoint(
                    Sided(Vector3.Lerp(OpenKnuckle, ClosedKnuckle, Closure), Side)
                );

            public Vector3 WorldPoint(Vector3 rightLocal) =>
                _root.TransformPoint(Sided(rightLocal, Side));

            public float Advance(float available, float seconds)
            {
                _reach = Mathf.MoveTowards(_reach, available, seconds * 5.7f);
                float wrap = Mathf.InverseLerp(.53f, .97f, _reach) * available;
                Closure = Mathf.MoveTowards(Closure, wrap, seconds * 7f);
                return Mathf.SmoothStep(0, 1, _reach);
            }

            public Glove(GameObject model, string name, int side)
            {
                Side = side;
                var parts = model.GetComponentsInChildren<Transform>(true);
                _root = Array.Find(parts, part => part.name == name);
                if (_root == null)
                    throw new InvalidOperationException("Missing explorer hand: " + name);
                // glTFast can add a scene container. Make these poses relative to the
                // actual camera and keep the owning model as the visibility switch.
                _root.SetParent(model.transform, false);
                foreach (Transform part in _root.GetComponentsInChildren<Transform>(true))
                    part.gameObject.layer = RenderLayer;
                _skins = _root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (_skins.Length == 0)
                    throw new InvalidOperationException("Missing glove grip morph: " + name);
                foreach (var skin in _skins)
                {
                    skin.shadowCastingMode = ShadowCastingMode.Off;
                    skin.updateWhenOffscreen = true;
                }
            }

            public void SetVisible(bool visible)
            {
                foreach (var skin in _skins)
                    if (skin != null)
                        skin.enabled = visible;
            }

            public void Place(Vector3 position, Quaternion rotation)
            {
                _root.SetLocalPositionAndRotation(position, rotation);
                if (Closure == _previousClosure)
                    return;
                _previousClosure = Closure;
                foreach (var skin in _skins)
                    skin.SetBlendShapeWeight(
                        0,
                        Closure
                            * skin.sharedMesh.GetBlendShapeFrameWeight(
                                0,
                                skin.sharedMesh.GetBlendShapeFrameCount(0) - 1
                            )
                    );
            }
        }
    }
}
