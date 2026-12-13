#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hyperway.Geometry;
using Hyperway.Input;
using Hyperway.UI;
using Hyperway.World;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Hyperway.Tests
{
    public class M0RouteTests
    {
        private GameObject _root;
        private Material _material;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(_root);
            Object.Destroy(_material);
            yield return null;
        }

        [UnityTest]
        public IEnumerator WalkingStepsUpLowRisersAndStopsAtAHighWall()
        {
            _root = new GameObject("Walking step test");
            void Surface(Vector3 center, Vector3 size)
            {
                var block = new GameObject("Stone");
                block.transform.SetParent(_root.transform, false);
                block.transform.localPosition = center;
                block.AddComponent<BoxCollider>().size = size;
            }
            Surface(new Vector3(0, -.1f, 0), new Vector3(8, .2f, 8));
            Surface(new Vector3(0, .10f, 1.0f), new Vector3(3, .2f, .6f));
            Surface(new Vector3(0, .25f, 1.6f), new Vector3(3, .5f, .6f));
            Surface(new Vector3(0, 1.25f, 2.5f), new Vector3(3, 2.5f, 1.2f));
            var motor = ExplorerMotor.Create(
                _root.transform,
                Vector3.up * .91f,
                40,
                out var explorer,
                out _
            );
            explorer.GetComponent<Hyperway.Physics.GravityBody>().Acceleration =
                Vector3.down * 9.81f;
            UnityEngine.Physics.SyncTransforms();
            motor.Read(new OperationIntent(Vector2.up, Vector2.zero), .02f);
            for (int i = 0; i < 70; i++)
                yield return new WaitForFixedUpdate();
            Assert.That(explorer.position.z, Is.InRange(1.5f, 1.7f));
            Assert.That(explorer.position.y, Is.InRange(1.37f, 1.45f));
        }

        [UnityTest]
        public IEnumerator CameraPanelShowsWaitingLiveAndInterruptedStates()
        {
            _root = new GameObject("Camera panel test", typeof(RectTransform));
            var hud = _root.AddComponent<M0Hud>();
            hud.Configure(compact: true);
            var panel = _root.transform.Find("Camera panel");
            var image = panel.Find("Camera preview").GetComponent<RawImage>();
            var details = panel.Find("Recognition details");
            var message = details.Find("Camera message").GetComponent<Text>();
            var recognition = details.Find("左姿态").GetComponent<Text>();
            var position = details.Find("左位置").GetComponent<Text>();
            hud.CameraPreview(true, null, "starting", "");
            Assert.That(
                panel.gameObject.activeSelf,
                Is.False,
                "Saved preview preferences must not open an empty panel."
            );
            Assert.That(hud.ToggleCamera(), Is.True);
            hud.CameraPreview(true, null, "starting", "");
            Assert.That(panel.gameObject.activeSelf, Is.True);
            float offlineHeight = ((RectTransform)details).rect.height;
            Assert.That(image.enabled, Is.False);
            Assert.That(message.text, Does.Contain("等待摄像头画面"));

            var frame = new JObject
            {
                ["schemaVersion"] = 1,
                ["sessionId"] = "0123456789abcdef0123456789abcdef",
                ["sequence"] = 1,
                ["capturedAtUnixMs"] = 1000,
                ["source"] = "camera",
                ["status"] = "no_hands",
                ["errorCode"] = "",
                ["hands"] = new JArray(),
                ["previewRgb"] = System.Convert.ToBase64String(
                    new byte[HandObservation.PreviewWidth * HandObservation.PreviewHeight * 3]
                ),
            };
            var pixels = HandObservation.Parse(
                Encoding.UTF8.GetBytes(frame.ToString(Formatting.None) + "\n")
            );
            hud.CameraPreview(true, pixels, "no_hands", "校准中位", 0.5f, 1.50f);
            var motion = details.Find("左移动").GetComponent<Text>();
            Assert.That(motion.text, Is.Empty);
            Assert.That(((RectTransform)details).rect.height, Is.GreaterThan(offlineHeight));
            Assert.That(image.enabled, Is.True);
            Assert.That(image.texture.width, Is.EqualTo(HandObservation.PreviewWidth));
            Assert.That(recognition.text, Is.EqualTo("左手"));
            Assert.That(position.text, Is.Empty);

            var named = TrackedHand(
                2,
                "Right",
                "Victory",
                x: .76f,
                leftDepth: .45f,
                includePreview: true
            );
            hud.CameraPreview(true, named, "tracking", "");
            Assert.That(recognition.text, Does.Contain("V 字"));
            Assert.That(details.Find("左概率").GetComponent<Text>().text, Does.Contain("%"));
            Assert.That(position.text, Does.Contain("45 cm").And.Not.Contain("%"));
            var rightPosition = details.Find("右位置").GetComponent<Text>();
            Assert.That(rightPosition.text, Does.Contain("偏左").And.Not.Contain("cm"));
            hud.CameraPreview(true, pixels, "no_hands", "");
            Assert.That(rightPosition.text, Is.Empty);
            hud.ToggleHelp();
            Assert.That(hud.HelpOpen, Is.True);
            hud.CameraPreview(true, pixels, "no_hands", "");
            Assert.That(panel.gameObject.activeSelf && image.enabled, Is.True);
            Assert.That(hud.ToggleCamera(), Is.False);
            hud.CameraPreview(false, pixels, "no_hands", "");
            Assert.That(details.gameObject.activeSelf, Is.False);
            Assert.That(panel.gameObject.activeSelf && image.enabled, Is.True);
            Assert.That(hud.ToggleCamera(), Is.True);
            hud.CameraPreview(true, null, "input_timeout", "");
            Assert.That(motion.text, Is.Empty);
            Assert.That(image.enabled, Is.False);
            Assert.That(message.text, Does.Contain("画面中断"));
            hud.CameraPreview(true, null, "camera_restarting", "");
            Assert.That(image.enabled, Is.False);
            Assert.That(message.text, Does.Contain("正在重启手势识别"));
            hud.CameraPreview(true, null, "recognizer_failed", "");
            Assert.That(message.text, Does.Contain("按 R 重试识别"));
            hud.ToggleCamera();
            hud.CameraPreview(false, null, "input_timeout", "");
            Assert.That(panel.gameObject.activeSelf, Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator PointerTurnUsesDisplacementAndConsumesYawOnlyOnce()
        {
            foreach (M0Sandbox host in Object.FindObjectsOfType<M0Sandbox>())
                Object.Destroy(host.gameObject);
            yield return null;
            _root = new GameObject("Mouse look test");
            ExplorerMotor motor = ExplorerMotor.Create(
                _root.transform,
                Vector3.zero,
                40,
                out Rigidbody body,
                out Camera view
            );
            motor.Read(default, 0, new Vector2(12, 8));
            motor.Read(default, 0, new Vector2(6, 4));
            Assert.That(
                Quaternion.Angle(view.transform.localRotation, Quaternion.Euler(-12, 0, 0)),
                Is.LessThan(0.05f)
            );
            yield return new WaitForSeconds(0.12f);
            Quaternion turned = Quaternion.Euler(0, 18, 0);
            Assert.That(Quaternion.Angle(body.rotation, turned), Is.LessThan(0.05f));

            motor.Read(default, 0, new Vector2(30, 0));
            motor.ClearIntent();
            yield return new WaitForSeconds(0.08f);
            Assert.That(Quaternion.Angle(body.rotation, turned), Is.LessThan(0.05f));

            body.GetComponent<Hyperway.Physics.GravityBody>().Acceleration = Vector3.zero;
            motor.Read(new OperationIntent(Vector2.up, Vector2.zero), 0);
            yield return new WaitForSeconds(0.08f);
            Assert.That(body.velocity.y, Is.GreaterThan(0.5f));
            motor.Read(new OperationIntent(Vector2.down, Vector2.zero), 0);
            yield return new WaitForSeconds(0.08f);
            Assert.That(body.velocity.y, Is.LessThan(-0.5f));
        }

        [UnityTest]
        public IEnumerator FistTurnKeepsHeadingWhenOpenedAndCanContinueFromANewAnchor()
        {
            foreach (M0Sandbox host in Object.FindObjectsOfType<M0Sandbox>())
                Object.Destroy(host.gameObject);
            yield return null;
            _root = new GameObject("Fist half-turn test");
            ExplorerMotor motor = ExplorerMotor.Create(
                _root.transform,
                Vector3.zero,
                40,
                out Rigidbody body,
                out Camera view
            );
            body.GetComponent<Hyperway.Physics.GravityBody>().Acceleration = Vector3.zero;
            var gestures = new RouteGestures();
            motor.Read(gestures.Read(TrackedHand(1, "Right", x: 0.65f), 0), 0, gestures.Turn);
            motor.Read(gestures.Read(TrackedHand(2, "Right", x: 0.65f), 80), 0, gestures.Turn);
            for (int i = 1; i <= 5; i++)
            {
                var turn = gestures.Read(
                    TrackedHand(2 + i, "Right", x: 0.65f - i * 0.0375f),
                    80 + i * 33
                );
                motor.Read(turn, 0, gestures.Turn);
                yield return new WaitForFixedUpdate();
            }
            yield return new WaitForSeconds(0.06f);
            Assert.That(Vector3.Angle(view.transform.forward, Vector3.back), Is.LessThan(0.5f));

            // Open fingers on the same frame the hand starts returning.
            motor.Read(
                gestures.Read(TrackedHand(8, "Right", pose: "Open_Palm", x: 0.48f), 270),
                0,
                gestures.Turn
            );
            motor.Read(
                gestures.Read(TrackedHand(9, "Right", pose: "Open_Palm", x: 0.64f), 320),
                0,
                gestures.Turn
            );
            yield return new WaitForSeconds(0.06f);
            Assert.That(Vector3.Angle(view.transform.forward, Vector3.back), Is.LessThan(0.5f));

            motor.Read(gestures.Read(TrackedHand(10, "Right", x: 0.64f), 350), 0, gestures.Turn);
            motor.Read(gestures.Read(TrackedHand(11, "Right", x: 0.64f), 435), 0, gestures.Turn);
            motor.Read(
                gestures.Read(TrackedHand(12, "Right", x: 0.593125f), 470),
                0,
                gestures.Turn
            );
            yield return new WaitForSeconds(0.06f);
            Vector3 expected = Quaternion.Euler(0, 225, 0) * Vector3.forward;
            Assert.That(Vector3.Angle(view.transform.forward, expected), Is.LessThan(0.5f));
            Assert.That(body.position.sqrMagnitude, Is.LessThan(0.000001f));
        }

        [UnityTest]
        public IEnumerator BothFistsDriveActualVelocityAndDiagonalViewThenStopOnLostInput()
        {
            foreach (M0Sandbox host in Object.FindObjectsOfType<M0Sandbox>())
                Object.Destroy(host.gameObject);
            yield return null;
            _root = new GameObject("Route hand drive test");
            var motor = ExplorerMotor.Create(
                _root.transform,
                Vector3.zero,
                40,
                out var body,
                out var camera
            );
            body.GetComponent<Hyperway.Physics.GravityBody>().Acceleration = Vector3.zero;
            var gestures = new RouteGestures();
            var gate = new ObservationGate("0123456789abcdef0123456789abcdef");
            void Read(
                double now,
                HandObservation frame = null,
                bool focus = true,
                OperationIntent keyboard = default
            )
            {
                if (frame != null)
                    Assert.That(gate.Accept(frame, 1000, now), Is.True);
                var observation = gate.Current(now);
                var gesture = gestures.ReadCurrent(observation, gate.Status, focus, now);
                motor.Read(GestureIntents.Combine(keyboard, gesture), 1f / 60f, gestures.Turn);
            }
            Read(0, TrackedHand(1, "Right", leftDepth: 0.8f));
            Read(85, TrackedHand(2, "Right", leftDepth: 0.8f));
            Read(120, TrackedHand(3, "Right", x: 0.47f, y: 0.47f, leftDepth: 0.715f));
            yield return new WaitForSeconds(0.1f);
            Assert.That(Vector3.Dot(body.velocity, camera.transform.forward), Is.GreaterThan(1.5f));
            Vector3 highRight =
                Quaternion.Euler(0, 28.8f, 0) * Quaternion.Euler(-9, 0, 0) * Vector3.forward;
            Assert.That(Vector3.Angle(camera.transform.forward, highRight), Is.LessThan(0.3f));

            Read(160, TrackedHand(4, "Right", x: 0.53f, y: 0.53f, leftDepth: 0.89f));
            yield return new WaitForSeconds(0.1f);
            Assert.That(Vector3.Dot(body.velocity, camera.transform.forward), Is.LessThan(-1.5f));
            Vector3 lowLeft =
                Quaternion.Euler(0, -28.8f, 0) * Quaternion.Euler(9, 0, 0) * Vector3.forward;
            Assert.That(Vector3.Angle(camera.transform.forward, lowLeft), Is.LessThan(0.3f));

            Read(410);
            Assert.That(gate.Status, Is.EqualTo("input_timeout"));
            yield return new WaitForSeconds(0.08f);
            Assert.That(body.velocity.sqrMagnitude, Is.LessThan(0.001f));
            Assert.That(Vector3.Angle(camera.transform.forward, lowLeft), Is.LessThan(0.3f));
            Read(440, TrackedHand(5, "Right", pose: "Open_Palm", leftDepth: 0.8f));
            Read(470, TrackedHand(6, "Right", leftDepth: 0.8f));
            Read(555, TrackedHand(7, "Right", leftDepth: 0.8f));
            Read(600, TrackedHand(8, "Right", leftDepth: 0.715f));
            yield return new WaitForSeconds(0.08f);
            Assert.That(body.velocity.magnitude, Is.GreaterThan(1.5f));
            Read(601, focus: false);
            yield return new WaitForSeconds(0.08f);
            Assert.That(body.velocity.sqrMagnitude, Is.LessThan(0.001f));
            gate.Clear("recognizer_failed");
            Read(605, keyboard: new OperationIntent(Vector2.up, Vector2.zero));
            yield return new WaitForSeconds(0.08f);
            Assert.That(Vector3.Dot(body.velocity, camera.transform.forward), Is.GreaterThan(2.9f));
        }

        [UnityTest]
        public IEnumerator PreferencesScaleActualTurnLimitSuddenDragsAndReorientInPlace()
        {
            foreach (M0Sandbox host in Object.FindObjectsOfType<M0Sandbox>())
                Object.Destroy(host.gameObject);
            yield return null;
            _root = new GameObject("View control preferences test");
            var motor = ExplorerMotor.Create(
                _root.transform,
                Vector3.zero,
                40,
                out var body,
                out var view
            );
            body.GetComponent<Hyperway.Physics.GravityBody>().Acceleration = Vector3.zero;
            motor.TurnSensitivity = 1.5f;
            motor.Read(default, 0.02f, new Vector2(10, 6));
            yield return new WaitForSeconds(0.08f);
            var expected = Quaternion.Euler(0, 15, 0) * Quaternion.Euler(-9, 0, 0);
            Assert.That(Quaternion.Angle(view.transform.rotation, expected), Is.LessThan(0.1f));
            motor.ComfortTurn = true;
            motor.Read(default, 0.02f, new Vector2(90f, 0));
            yield return new WaitForSeconds(0.08f);
            Assert.That(
                Quaternion.Angle(body.rotation, Quaternion.Euler(0, 17, 0)),
                Is.LessThan(0.1f)
            );
            motor.Reorient(Vector3.left);
            yield return new WaitForSeconds(0.08f);
            Assert.That(Vector3.Angle(view.transform.forward, Vector3.left), Is.LessThan(0.1f));
            Assert.That(body.position.sqrMagnitude, Is.LessThan(0.001f));
        }

        [UnityTest]
        public IEnumerator WalksTheSharedFaceAndStationEntranceWithOnePhysicalCartridge()
        {
            GameObject station = AssetDatabase.LoadAssetAtPath<GameObject>(
                M0Corridor.StationAssetPath
            );
            if (station == null)
                Assert.Ignore("The sealed local orbital gallery export is required for this test.");

            foreach (M0Sandbox host in Object.FindObjectsOfType<M0Sandbox>())
                Object.Destroy(host.gameObject);
            yield return null;
            _root = new GameObject("M0 sealed station route test");
            _material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            var route = _root.AddComponent<M0Corridor>();
            route.Configure(station, _material, _material, false);
            RuntimeWorld world = route.World;
            Rigidbody actor = world.Explorer;
            ObjectBinding cartridge = world.Objects.Single();
            int instance = cartridge.Body.GetInstanceID();
            Vector3 scale = cartridge.Body.transform.lossyScale;
            var transitions = new List<PortalEndpoint>();
            route.Network.Traversed += transitions.Add;
            var face = route.SharedFace;
            Assert.That(
                CellGraph.ShareFace(M0Corridor.OriginCell, M0Corridor.AdjacentCell),
                Is.True
            );
            Assert.That(face.Frame.position, Is.EqualTo(face.Target.Frame.position));
            Assert.That(face.HalfSize, Is.EqualTo(Vector2.one * 4));
            Assert.That(
                Vector3.Dot(face.Frame.forward, face.Target.Frame.forward),
                Is.LessThan(-0.999f)
            );
            Assert.That(world.Session.CurrentNode, Is.EqualTo(M0Corridor.Origin));
            Assert.That(actor.position.z, Is.InRange(0f, 8f));

            // Feed the same intents the Player reads, with the explorer at the actual start.
            var gestures = new RouteGestures();
            route.Motor.Read(gestures.Read(TrackedHand(1, "Left"), 0), 0);
            route.Motor.Read(gestures.Read(TrackedHand(2, "Left"), 80), 0);
            float startZ = actor.position.z;
            var forwardIntent = gestures.Read(TrackedHand(3, "Left", depth: 0.775f), 120);
            route.Motor.Read(GestureIntents.Combine(default, forwardIntent), 0);
            yield return new WaitForSeconds(0.16f);
            Assert.That(actor.position.z, Is.GreaterThan(startZ + 0.025f));
            route.Motor.Read(
                gestures.Read(TrackedHand(4, "Left", pose: "Open_Palm", depth: 0.775f), 300),
                0
            );
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(actor.velocity.sqrMagnitude, Is.LessThan(0.001f));

            gestures.Read(TrackedHand(5, "Left", pose: "None"), 340);
            OperationIntent grab = gestures.Read(TrackedHand(6, "Left", pose: "None"), 480);
            route.Carry.RequestHold(
                grab.Hold,
                hand: gestures.PrimaryHand,
                support: gestures.SupportGrip
            );
            Assert.That(route.Carry.PrimaryHand, Is.EqualTo(GripHand.Left));
            Assert.That(world.HeldBody, Is.SameAs(cartridge.Body));
            yield return Drive(route, Vector2.up, M0Corridor.Adjacent);
            Assert.That(
                Vector3.Dot(actor.rotation * Vector3.forward, Vector3.forward),
                Is.GreaterThan(0.999f)
            );
            Assert.That(
                world.GravityAt(M0Corridor.Adjacent, actor.position),
                Is.EqualTo(Vector3.zero)
            );

            yield return Drive(route, Vector2.up, M0Corridor.Station);
            route.Motor.ClearIntent();
            yield return new WaitForSeconds(0.55f);
            Assert.That(
                Vector3.Dot(actor.rotation * Vector3.forward, Vector3.back),
                Is.GreaterThan(0.999f)
            );
            Assert.That(
                Vector3.Dot(actor.rotation * Vector3.up, Vector3.up),
                Is.GreaterThan(0.999f)
            );
            Assert.That(actor.position.y, Is.InRange(0.89f, 0.94f));
            Assert.That(WorldPlacement.Support(actor.position, Vector3.up, 1f), Is.True);
            Assert.That(
                cartridge.Gravity.CurrentAcceleration.y,
                Is.EqualTo(-9.81f).Within(0.0001f)
            );
            Assert.That(world.HeldBody, Is.SameAs(cartridge.Body));

            AssertGlovesAtCartridge(route, cartridge.Body);
            route.Carry.RequestHold(true, hand: GripHand.Left, support: true);
            yield return new WaitForSeconds(.45f);
            Assert.That(route.Carry.SupportGrip, Is.True);
            AssertGlovesAtCartridge(route, cartridge.Body);
            route.Carry.RequestHold(true, hand: GripHand.Left);
            yield return new WaitForSeconds(.45f);
            Assert.That(route.Carry.SupportGrip, Is.False);
            AssertGlovesAtCartridge(route, cartridge.Body);

            var walkable = world
                .Node(M0Corridor.Station)
                .Frame.GetComponentsInChildren<MeshCollider>()
                .Select(shape => shape.name);
            Assert.That(
                walkable,
                Is.SupersetOf(
                    new[]
                    {
                        "station.gallery.promenade",
                        "station.gallery.rail-and-deck-hardware",
                        "station.habitation.outer-walks",
                        "station.habitation.access-bridge",
                        "station.habitation.stairs",
                        "station.service.platform-deck",
                    }
                )
            );

            // Walk both hatch regions under gravity before returning to the shared face.
            route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero, hold: true), 0);
            float walkDeadline = Time.realtimeSinceStartup + 7;
            while (actor.position.z > 0.8f && Time.realtimeSinceStartup < walkDeadline)
            {
                Assert.That(
                    actor.position.y,
                    Is.GreaterThan(0.86f),
                    "Lost support at " + actor.position
                );
                yield return new WaitForFixedUpdate();
            }
            Assert.That(
                actor.position.z,
                Is.LessThanOrEqualTo(0.8f),
                "Hatch walk did not complete"
            );

            yield return Drive(route, Vector2.down, M0Corridor.Adjacent);
            yield return Drive(route, Vector2.down, M0Corridor.Origin);
            route.Motor.ClearIntent();
            Assert.That(
                transitions,
                Is.EqualTo(
                    new[] { face, route.StationEntrance, route.StationEntrance.Target, face.Target }
                )
            );
            Assert.That(world.BlockedTransfers, Is.Zero);
            Assert.That(world.Traversals, Is.EqualTo(4));
            Assert.That(world.HeldBody, Is.SameAs(cartridge.Body));
            Assert.That(cartridge.Body.GetInstanceID(), Is.EqualTo(instance));
            Assert.That(
                (cartridge.Body.transform.lossyScale - scale).magnitude,
                Is.LessThan(1e-6f)
            );
            Assert.That(cartridge.Body.transform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(cartridge.Body.mass, Is.EqualTo(0.36f));
            Assert.That(world.Session.Object(cartridge.Id).Node, Is.EqualTo(M0Corridor.Origin));
            var seatedHand = route
                .View.transform.Find("Explorer's gloves/LeftGlove")
                .GetComponent<SkinnedMeshRenderer>();
            route.Carry.RequestHold(false);
            Assert.That(world.HeldBody, Is.Null);
            Assert.That(cartridge.Body.isKinematic, Is.False);
            route.Carry.enabled = false;
            Assert.That(
                seatedHand.enabled,
                Is.False,
                "Grip renderers obey the player visibility switch"
            );
            route.Carry.enabled = true;
            yield return new WaitForSeconds(.4f);
            Assert.That(seatedHand.enabled, Is.True);
            Assert.That(
                seatedHand.transform.parent,
                Is.SameAs(route.View.transform.Find("Explorer's gloves"))
            );
        }

        // The landmarks are the five authored fingertip centres in the relaxed right
        // glove. Identify each pad in the baked relaxed pose, then use those exact
        // vertex indices in the baked live pose (mirrored for the left glove).
        private static readonly Vector3[] RelaxedTips =
        {
            new Vector3(.05232296f, .04265f, .00434255f),
            new Vector3(.05692199f, .02865f, .07108656f),
            new Vector3(.04926975f, .00842f, .08112350f),
            new Vector3(.04392293f, -.00839f, .06968406f),
            new Vector3(.04726914f, -.02346f, .04432164f),
        };

        [Test]
        public void RelaxedHandsKeepTheSculptedPalmArchAndStayWithinReachAcrossPlayerLenses()
        {
            _root = new GameObject("Resting hand geometry");
            var view = _root.AddComponent<Camera>();
            var hands = new ExplorerHands(view);
            foreach (float lens in new[] { 34.28f, 57f, 68f })
            foreach (float aspect in new[] { 4f / 3, 16f / 9, 21f / 9 })
            {
                view.fieldOfView = lens;
                view.aspect = aspect;
                hands.Draw(null, 0);
                AssertMirrorPair(
                    hands.WristViewport(GripHand.Left),
                    hands.WristViewport(GripHand.Right),
                    "Resting wrists"
                );
                AssertMirrorPair(
                    hands.KnuckleViewport(GripHand.Left),
                    hands.KnuckleViewport(GripHand.Right),
                    "Resting index knuckles"
                );
                foreach (int side in new[] { -1, 1 })
                {
                    string name = side < 0 ? "LeftGlove" : "RightGlove";
                    var hand = view.transform.Find("Explorer's gloves/" + name);
                    var wrist = hands.WristViewport((GripHand)side);
                    Assert.That(wrist.z, Is.InRange(.395f, .605f), "Resting wrist depth in metres");
                    Assert.That(wrist.y, Is.InRange(.045f, .072f), "Low visible wrist");
                    Vector3 mid = hands.SleeveViewport((GripHand)side, false);
                    Vector3 near = hands.SleeveViewport((GripHand)side, true);
                    Vector3 palm = hands.PalmViewport((GripHand)side);
                    Vector2 ScreenAxis(Vector3 a, Vector3 b) =>
                        new Vector2((b.x - a.x) * view.aspect, b.y - a.y);
                    // The previous straight palm is a fixed reference for this small rest-only change.
                    var straightPalm = view.WorldToViewportPoint(
                        hand.TransformPoint(new Vector3(side * .09170013f, -.002f, -.016f))
                    );
                    float inward =
                        side
                        * Vector2.SignedAngle(
                            ScreenAxis(wrist, straightPalm),
                            ScreenAxis(wrist, palm)
                        );
                    Assert.That(inward, Is.InRange(1.2f, 3f), "Slight inward wrist deviation");
                    Vector2 shaft = ScreenAxis(mid, near);
                    Vector2 handAxis = ScreenAxis(wrist, palm);
                    Assert.That(mid.y, Is.LessThan(0), "Sleeve enters from the bottom");
                    Assert.That(near.y, Is.GreaterThan(0), "Cuff remains visible");
                    Assert.That(
                        handAxis.y,
                        Is.GreaterThan(Mathf.Abs(handAxis.x) * .74f),
                        "Palm angles up from the wrist in the player's view"
                    );
                    Assert.That(
                        Vector2.Angle(shaft, handAxis),
                        Is.LessThan(8),
                        "The projected sleeve and palm share one axis"
                    );
                    float topFinger = RelaxedTips.Max(tip =>
                        view.WorldToViewportPoint(
                            hand.TransformPoint(new Vector3(side * tip.x, tip.y, tip.z))
                        ).y
                    );
                    Assert.That(topFinger, Is.InRange(.08f, .35f), name + " at lower frame edge");
                }
            }

            var baked = new Mesh();
            try
            {
                foreach (int side in new[] { -1, 1 })
                {
                    string name = side < 0 ? "LeftGlove" : "RightGlove";
                    var hand = view.transform.Find("Explorer's gloves/" + name);
                    var renderer = hand.GetComponent<SkinnedMeshRenderer>();
                    AssertCuffSurroundsWrist(renderer, baked, side);
                    AssertRelaxedFingerSpacing(renderer, baked, side);
                    renderer.BakeMesh(baked);
                    var vertices = baked.vertices;
                    float Inside(float y) =>
                        vertices
                            .Where(p =>
                                Mathf.Abs(p.z + .032f) < .009f && Mathf.Abs(p.y - y) < .0055f
                            )
                            .Min(p => p.x * side);
                    // The palm faces inward. In this cross-section the palm centre
                    // recedes between the radial and ulnar pads of the actual sculpt.
                    Assert.That(Inside(-.005f) - Inside(-.023f), Is.GreaterThan(.0025f));
                    Assert.That(Inside(-.005f) - Inside(.022f), Is.GreaterThan(.005f));
                }
            }
            finally
            {
                Object.Destroy(baked);
            }
        }

        private static void AssertRelaxedFingerSpacing(
            SkinnedMeshRenderer renderer,
            Mesh mesh,
            int side
        )
        {
            // Locate the opposing skin vertices on the unchanged grip frame
            // and measure their separation after baking the relaxed frame.
            var edges = new[]
            {
                new Vector3(.0631968f, .0183582f, .0442281f),
                new Vector3(.0627769f, .0154194f, .0450661f),
                new Vector3(.0640794f, -.0019927f, .0410056f),
                new Vector3(.0700106f, -.0077606f, .0411154f),
                new Vector3(.0631610f, -.0216366f, .0356728f),
                new Vector3(.0677965f, -.0274444f, .0397026f),
            };
            var source = renderer.sharedMesh;
            float old = renderer.GetBlendShapeWeight(0);
            try
            {
                renderer.SetBlendShapeWeight(
                    0,
                    source.GetBlendShapeFrameWeight(0, source.GetBlendShapeFrameCount(0) - 1)
                );
                renderer.BakeMesh(mesh);
                var grip = mesh.vertices;
                renderer.SetBlendShapeWeight(0, 0);
                renderer.BakeMesh(mesh);
                var rest = mesh.vertices;
                var indices = edges
                    .Select(p =>
                        System.Array.FindIndex(
                            grip,
                            v => (v - new Vector3(side * p.x, p.y, p.z)).sqrMagnitude < 1e-10f
                        )
                    )
                    .ToArray();
                Assert.That(
                    indices.All(i => i >= 0),
                    Is.True,
                    "All six adjacent phalanx skin points exist"
                );
                for (int pair = 0; pair < indices.Length; pair += 2)
                    Assert.That(
                        Vector3.Distance(rest[indices[pair]], rest[indices[pair + 1]]),
                        Is.InRange(.001f, .0055f),
                        "Narrow relaxed skin gap between neighbouring fingers"
                    );
            }
            finally
            {
                renderer.SetBlendShapeWeight(0, old);
            }
        }

        private static Vector2 SurfaceDistances(
            Vector3[] vertices,
            int[] indices,
            Vector3 origin,
            Vector3 ray
        )
        {
            var span = new Vector2(float.PositiveInfinity, float.NegativeInfinity);
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 a = vertices[indices[i]];
                Vector3 e1 = vertices[indices[i + 1]] - a;
                Vector3 e2 = vertices[indices[i + 2]] - a;
                Vector3 cross = Vector3.Cross(ray, e2);
                float det = Vector3.Dot(e1, cross);
                if (Mathf.Abs(det) < 1e-10f)
                    continue;
                Vector3 delta = origin - a;
                float u = Vector3.Dot(delta, cross) / det;
                Vector3 second = Vector3.Cross(delta, e1);
                float v = Vector3.Dot(ray, second) / det;
                float t = Vector3.Dot(e2, second) / det;
                if (u < 0 || v < 0 || u + v > 1 || t <= 0)
                    continue;
                span.x = Mathf.Min(span.x, t);
                span.y = Mathf.Max(span.y, t);
            }
            return span;
        }

        private static void AssertCuffSurroundsWrist(
            SkinnedMeshRenderer renderer,
            Mesh mesh,
            int side
        )
        {
            var materials = renderer.sharedMaterials;
            int skin = System.Array.FindIndex(materials, m => m.name.StartsWith("Fair skin"));
            int cuff = System.Array.FindIndex(materials, m => m.name.StartsWith("Deep indigo"));
            Assert.That(skin, Is.GreaterThanOrEqualTo(0));
            Assert.That(cuff, Is.GreaterThanOrEqualTo(0));
            float old = renderer.GetBlendShapeWeight(0);
            var source = renderer.sharedMesh;
            float full = source.GetBlendShapeFrameWeight(0, source.GetBlendShapeFrameCount(0) - 1);
            try
            {
                foreach (float pose in new[] { 0f, .5f, 1f })
                {
                    renderer.SetBlendShapeWeight(0, pose * full);
                    renderer.BakeMesh(mesh);
                    var vertices = mesh.vertices;
                    var skinTriangles = mesh.GetTriangles(skin);
                    var cuffTriangles = mesh.GetTriangles(cuff);
                    // Measure the garment sections and the actual dorsal/volar
                    // surfaces in the baked mesh, including halfway through a grip.
                    int cloth = System.Array.FindIndex(
                        materials,
                        m => m.name.StartsWith("Dusk blue")
                    );
                    Assert.That(cloth, Is.GreaterThanOrEqualTo(0));
                    Vector3 Section(int part, float z)
                    {
                        var ring = mesh.GetTriangles(part)
                            .Select(i => vertices[i])
                            .Where(v => Mathf.Abs(v.z - z) < .00001f)
                            .Distinct()
                            .ToArray();
                        Assert.That(ring.Length, Is.GreaterThanOrEqualTo(32));
                        return ring.Aggregate(Vector3.zero, (sum, point) => sum + point)
                            / ring.Length;
                    }
                    Vector3 back = Section(cloth, -.345f);
                    Vector3 mid = Section(cloth, -.199f);
                    Vector3 wristCentre = Section(cuff, -.1178f);
                    var palmOrigin = new Vector3(side * .09f, -.002f, -.016f);
                    float toRight = SurfaceDistances(
                        vertices,
                        skinTriangles,
                        palmOrigin,
                        Vector3.right
                    ).x;
                    float toLeft = SurfaceDistances(
                        vertices,
                        skinTriangles,
                        palmOrigin,
                        Vector3.left
                    ).x;
                    Assert.That(float.IsInfinity(toRight) || float.IsInfinity(toLeft), Is.False);
                    var palmCentre = palmOrigin + Vector3.right * ((toRight - toLeft) * .5f);
                    Assert.That(
                        Vector3.Angle(mid - back, wristCentre - mid),
                        Is.LessThan(6),
                        "Straight sleeve through its taper"
                    );
                    Assert.That(
                        Vector3.Angle(wristCentre - back, palmCentre - wristCentre),
                        Is.LessThan(6),
                        "Forearm continues through wrist into hand"
                    );
                    float skinEnd = skinTriangles.Min(i => vertices[i].z);
                    float cuffLip = cuffTriangles.Max(i => vertices[i].z);
                    Assert.That(
                        cuffLip - skinEnd,
                        Is.InRange(.035f, .055f),
                        "Skin extends inside sleeve"
                    );
                    foreach (float z in new[] { -.13f, -.144f, -.151f })
                        for (int j = 0; j < 12; j++)
                        {
                            float angle = (j + .35f) * 2 * Mathf.PI / 12;
                            var origin = new Vector3(side * .122f, -.001f, z);
                            var ray = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                            Vector2 wrist = SurfaceDistances(vertices, skinTriangles, origin, ray);
                            Vector2 lining = SurfaceDistances(vertices, cuffTriangles, origin, ray);
                            Assert.That(
                                wrist.x - lining.x,
                                Is.InRange(.0003f, .005f),
                                "Inner lining intersects the wrist"
                            );
                            Assert.That(
                                lining.y - wrist.x,
                                Is.InRange(.0005f, .015f),
                                "Outer cuff encloses skin"
                            );
                        }
                }
            }
            finally
            {
                renderer.SetBlendShapeWeight(0, old);
            }
        }

        private static void AssertMirrorPair(
            Vector3 left,
            Vector3 right,
            string label,
            float heightTolerance = .035f
        )
        {
            Assert.That(left.x, Is.InRange(.025f, .485f), label + " left visible");
            Assert.That(right.x, Is.InRange(.515f, .975f), label + " right visible");
            Assert.That(left.y, Is.InRange(.012f, .29f), label + " left height");
            Assert.That(right.y, Is.InRange(.012f, .29f), label + " right height");
            Assert.That(
                Mathf.Abs(left.x + right.x - 1),
                Is.LessThan(.035f),
                label + " mirrored lateral position"
            );
            Assert.That(
                Mathf.Abs(left.y - right.y),
                Is.LessThan(heightTolerance),
                label + " paired height"
            );
        }

        private static void AssertCartridgeLeavesTheWalkwayVisible(
            Camera view,
            Mesh mesh,
            Matrix4x4 pose,
            GripHand hand,
            bool both
        )
        {
            Vector3 center = view.WorldToViewportPoint(pose.MultiplyPoint3x4(mesh.bounds.center));
            int side = (int)hand;
            var points = mesh
                .vertices.Select(vertex => view.WorldToViewportPoint(pose.MultiplyPoint3x4(vertex)))
                .ToArray();
            float top = points.Max(point => point.y);
            if (both)
            {
                Assert.That(
                    center.x,
                    Is.EqualTo(.5f).Within(.035f),
                    "Both hands share the low centre"
                );
                Assert.That(
                    top,
                    Is.InRange(.17f, .33f),
                    "Two-hand load below the central walking view"
                );
            }
            else
            {
                Assert.That(
                    side * (center.x - .5f),
                    Is.InRange(.16f, .39f),
                    "Item beside the initiating hand"
                );
                Assert.That(top, Is.InRange(.19f, .42f), "Visible side carry below the horizon");
                // Clip each projected triangle edge to the top of the lower field.
                // This includes triangles whose vertices straddle the sightline.
                const float sightline = .32f;
                int[] triangles = mesh.triangles;
                for (int i = 0; i < triangles.Length; i += 3)
                for (int j = 0; j < 3; j++)
                {
                    Vector3 a = points[triangles[i + j]],
                        b = points[triangles[i + (j + 1) % 3]];
                    if (a.y >= sightline)
                        Assert.That(side * (a.x - .5f), Is.GreaterThan(.105f));
                    if ((a.y < sightline) != (b.y < sightline))
                    {
                        float x = Mathf.Lerp(a.x, b.x, (sightline - a.y) / (b.y - a.y));
                        Assert.That(side * (x - .5f), Is.GreaterThan(.105f));
                    }
                }
            }
            Assert.That(center.y, Is.InRange(-.015f, .19f), "Load at lower edge of view");
        }

        [Test]
        public void SideCarryKeepsTheRealFilterBelowTheWalkingSightlineAcrossLensesAndWindows()
        {
            var station = AssetDatabase.LoadAssetAtPath<GameObject>(M0Corridor.StationAssetPath);
            var mesh = station
                .GetComponentsInChildren<MeshFilter>(true)
                .Single(part => part.name == M0Corridor.CartridgeId)
                .sharedMesh;
            _root = new GameObject("Side carry projection");
            var view = _root.AddComponent<Camera>();
            var hands = new ExplorerHands(view);
            foreach (var hand in new[] { GripHand.Left, GripHand.Right })
            foreach (bool both in new[] { false, true })
            foreach (float lens in new[] { 34.28f, 57f, 68f })
            foreach (float aspect in new[] { 4f / 3, 16f / 9, 21f / 9 })
            {
                hands.PrimaryHand = hand;
                hands.SupportGrip = both;
                view.fieldOfView = lens;
                view.aspect = aspect;
                var pose = Matrix4x4.TRS(hands.HoldPointInView, hands.GripInView, Vector3.one);
                AssertCartridgeLeavesTheWalkwayVisible(view, mesh, pose, hand, both);
            }
        }

        private static void AssertGlovesAtCartridge(M0Corridor route, Rigidbody item)
        {
            Assert.That(route.Carry.GripClosure, Is.GreaterThan(.98f));
            AssertCartridgeLeavesTheWalkwayVisible(
                route.View,
                item.GetComponent<MeshFilter>().sharedMesh,
                item.transform.localToWorldMatrix,
                route.Carry.PrimaryHand,
                route.Carry.SupportGrip
            );
            AssertMirrorPair(
                route.Carry.WristViewport(GripHand.Left),
                route.Carry.WristViewport(GripHand.Right),
                "Carrying wrists"
            );
            AssertMirrorPair(
                route.Carry.KnuckleViewport(GripHand.Left),
                route.Carry.KnuckleViewport(GripHand.Right),
                "Carrying index knuckles",
                route.Carry.SupportGrip ? .035f : .075f
            );
            foreach (int side in new[] { -1, 1 })
            {
                string name = side < 0 ? "LeftGlove" : "RightGlove";
                var hand = route.View.transform.Find("Explorer's gloves/" + name);
                Assert.That(hand, Is.Not.Null, name + " should stay on the camera rig");
                var skin = hand.GetComponent<SkinnedMeshRenderer>();
                float weight = skin.GetBlendShapeWeight(0);
                float closure = side < 0 ? route.Carry.LeftClosure : route.Carry.RightClosure;
                if (side != (int)route.Carry.PrimaryHand && !route.Carry.SupportGrip)
                {
                    Assert.That(closure, Is.LessThan(.01f));
                    Assert.That(weight, Is.EqualTo(0).Within(.0001f));
                    continue;
                }
                Assert.That(closure, Is.GreaterThan(.98f));
                Vector3 seat = item.transform.TransformPoint(item.centerOfMass);
                Assert.That(
                    Vector3.Distance(hand.position, seat),
                    Is.LessThan(.0005f),
                    "Grip registration on the moving body"
                );
                var baked = new Mesh();
                try
                {
                    skin.BakeMesh(baked);
                    var actual = baked.vertices;
                    var protectedView = new Rect(.36f, .32f, .28f, .52f);
                    Assert.That(
                        actual.Any(vertex =>
                        {
                            var screen = route.View.WorldToViewportPoint(
                                skin.transform.TransformPoint(vertex)
                            );
                            return screen.z > route.View.nearClipPlane
                                && protectedView.Contains(screen);
                        }),
                        Is.False,
                        name + " clears the middle walking sightline"
                    );
                    skin.SetBlendShapeWeight(0, 0);
                    skin.BakeMesh(baked);
                    var relaxed = baked.vertices;
                    // Verify recorded landmarks against this rendered mesh. The front
                    // cuff ring remains static; the index knuckle deforms with closure.
                    int cuffMat = System.Array.FindIndex(
                        skin.sharedMaterials,
                        m => m.name.StartsWith("Deep indigo")
                    );
                    var ring = baked
                        .GetTriangles(cuffMat)
                        .Select(index => actual[index])
                        .Where(v => Mathf.Abs(v.z + .1178f) < .00001f)
                        .Distinct()
                        .ToArray();
                    Assert.That(ring.Length, Is.GreaterThanOrEqualTo(48));
                    Vector3 center =
                        ring.Aggregate(Vector3.zero, (total, v) => total + v) / ring.Length;
                    Vector3 observed = route.View.WorldToViewportPoint(hand.TransformPoint(center));
                    Assert.That(
                        (observed - route.Carry.WristViewport((GripHand)side)).magnitude,
                        Is.LessThan(.002f)
                    );
                    int knuckle = System.Array.FindIndex(
                        relaxed,
                        v =>
                            (
                                v - new Vector3(side * .09644888f, .03038047f, -.00122236f)
                            ).sqrMagnitude < 1e-10f
                    );
                    Assert.That(knuckle, Is.GreaterThanOrEqualTo(0));
                    observed = route.View.WorldToViewportPoint(
                        hand.TransformPoint(actual[knuckle])
                    );
                    Assert.That(
                        (observed - route.Carry.KnuckleViewport((GripHand)side)).magnitude,
                        Is.LessThan(.002f)
                    );
                    var closestRadius = Enumerable.Repeat(float.PositiveInfinity, 5).ToArray();

                    // The full sleeve, palm and fingers fit in a 36 x 36 x 60 cm
                    // envelope. Check every rendered vertex, including static parts.
                    var bounds = new Bounds(
                        new Vector3(.16f * side, -.10f, -.18f),
                        new Vector3(.36f, .36f, .60f)
                    );
                    for (int i = 0; i < actual.Length; i++)
                    {
                        Assert.That(bounds.Contains(actual[i]), Is.True, name + " glove envelope");
                        Assert.That(
                            (actual[i] - relaxed[i]).sqrMagnitude,
                            Is.LessThan(.12f * .12f)
                        );

                        Vector3 rest = relaxed[i];
                        rest.x *= side;
                        Vector3 point = item.transform.InverseTransformPoint(
                            skin.transform.TransformPoint(actual[i])
                        );
                        for (int digit = 0; digit < RelaxedTips.Length; digit++)
                        {
                            if ((rest - RelaxedTips[digit]).sqrMagnitude > .016f * .016f)
                                continue;
                            if (
                                Mathf.Abs(point.y) > .084f
                                || (digit == 0 ? point.z > -.044f : point.z < .012f)
                            )
                                continue;
                            float radial = new Vector2(point.x, point.z).magnitude;
                            closestRadius[digit] = Mathf.Min(closestRadius[digit], radial);
                        }
                    }
                    for (int digit = 0; digit < closestRadius.Length; digit++)
                        Assert.That(
                            closestRadius[digit],
                            Is.InRange(.063f, .0745f),
                            name + " distal pad " + digit + " against the 70–73 mm barrel"
                        );
                }
                finally
                {
                    skin.SetBlendShapeWeight(0, weight);
                    Object.Destroy(baked);
                }
            }
        }

        [UnityTest]
        public IEnumerator ReleasedCartridgeCanBePickedUpAgainOnTheStationFloor()
        {
            foreach (M0Sandbox host in Object.FindObjectsOfType<M0Sandbox>())
                Object.Destroy(host.gameObject);
            yield return null;
            var station = AssetDatabase.LoadAssetAtPath<GameObject>(M0Corridor.StationAssetPath);
            Assert.That(station, Is.Not.Null);
            _root = new GameObject("Station floor pickup");
            _material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            var route = _root.AddComponent<M0Corridor>();
            route.Configure(station, _material, _material, false);
            var world = route.World;
            var item = world.Objects.Single().Body;
            var camera = route.View.transform;
            var input = new RouteGestures();
            int sequence = 0;
            void Feed(string pose)
            {
                var intent = input.Read(TrackedHand(++sequence, "Right", pose), sequence * 70);
                route.Carry.RequestHold(
                    intent.Hold,
                    hand: input.PrimaryHand,
                    support: input.SupportGrip
                );
                input.ConfirmHeldObject(world.HeldBody != null);
            }
            void Pinch()
            {
                Feed("Open_Palm");
                Feed("None");
                Feed("None");
                Feed("None");
            }

            Pinch();
            Assert.That(world.HeldBody, Is.SameAs(item));
            yield return Drive(route, Vector2.up, M0Corridor.Adjacent);
            yield return Drive(route, Vector2.up, M0Corridor.Station);
            route.Motor.ClearIntent();
            yield return new WaitForSeconds(0.8f);
            Pinch();
            Assert.That(world.HeldBody, Is.Null);
            yield return new WaitForSeconds(1.2f);
            Assert.That(
                item.position.y,
                Is.InRange(0.04f, 0.35f),
                "Object should rest on the promenade"
            );
            Assert.That(route.Carry.GripClosure, Is.LessThan(.01f), "Released fingers reopen");
            var center = item.GetComponent<Collider>().bounds.center;
            var direction = center - camera.position;
            float down = Mathf.Asin(-direction.normalized.y) * Mathf.Rad2Deg;
            float yaw = Vector3.SignedAngle(
                Vector3.ProjectOnPlane(camera.forward, Vector3.up),
                Vector3.ProjectOnPlane(direction, Vector3.up),
                Vector3.up
            );
            // Aim at the walkway just beside the small cartridge, within normal hand jitter.
            route.Motor.Read(default, 0, new Vector2(yaw + 13.5f, -down));
            yield return new WaitForSeconds(0.10f);
            TestContext.WriteLine(
                $"Floor y={item.position.y:F3}, camera distance={direction.magnitude:F3}, pitch={down:F1}, angle={Vector3.Angle(camera.forward, direction):F1}"
            );
            route.Carry.RequestHold(false, previewTarget: true);
            Assert.That(route.Carry.CanGrabTarget, Is.True, "Visible within reach");

            var barrier = GameObject.CreatePrimitive(PrimitiveType.Cube);
            barrier.transform.SetParent(_root.transform);
            barrier.transform.position = camera.position + direction * 0.5f;
            barrier.transform.rotation = Quaternion.LookRotation(direction);
            barrier.transform.localScale = new Vector3(0.85f, 0.85f, 0.10f);
            UnityEngine.Physics.SyncTransforms();
            route.Carry.RequestHold(false, previewTarget: true);
            Assert.That(route.Carry.CanGrabTarget, Is.False, "Solid cover must block pickup");
            Pinch();
            Assert.That(world.HeldBody, Is.Null);
            Object.Destroy(barrier);
            yield return new WaitForFixedUpdate();
            yield return null;

            Pinch();
            Assert.That(world.HeldBody, Is.SameAs(item), "Re-grab the same settled cartridge");
            route.Motor.ResetLook();
            yield return new WaitForSeconds(0.65f);
            Assert.That(item.position.y, Is.GreaterThan(0.7f), "Cartridge lifts off the floor");

            AssertGlovesAtCartridge(route, item);

            // Put it down a second time farther along the promenade, and back away.
            route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), 0);
            yield return new WaitForSeconds(0.95f);
            route.Motor.ClearIntent();
            yield return new WaitForSeconds(0.6f);
            Pinch();
            Assert.That(world.HeldBody, Is.Null);
            yield return new WaitForSeconds(1.2f);
            var itemShape = item.GetComponent<Collider>();
            float startDistance = Vector3.Distance(itemShape.bounds.center, camera.position);
            route.Motor.Read(new OperationIntent(Vector2.down, Vector2.zero), 0);
            float retreatDeadline = Time.realtimeSinceStartup + 5;
            while (
                Vector3.Distance(itemShape.bounds.center, camera.position) < 3.12f
                && Time.realtimeSinceStartup < retreatDeadline
            )
                yield return new WaitForFixedUpdate();
            route.Motor.ClearIntent();
            yield return new WaitForFixedUpdate();
            Vector3 far = item.GetComponent<Collider>().bounds.center - camera.position;
            Assert.That(far.magnitude, Is.GreaterThan(3f));
            route.Motor.Read(
                default,
                0,
                new Vector2(0, Mathf.Asin(far.normalized.y) * Mathf.Rad2Deg)
            );
            route.Carry.RequestHold(false, previewTarget: true);
            Assert.That(route.Carry.CanGrabTarget, Is.False);
            route.Carry.RequestHold(true);
            Assert.That(world.HeldBody, Is.Null, "Out of reach");
            route.Carry.RequestHold(false);

            route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), 0);
            float approachDeadline = Time.realtimeSinceStartup + 5;
            while (
                Vector3.Distance(itemShape.bounds.center, camera.position) > startDistance + .05f
                && Time.realtimeSinceStartup < approachDeadline
            )
                yield return new WaitForFixedUpdate();
            route.Motor.ClearIntent();
            yield return new WaitForFixedUpdate();
            route.Motor.ResetLook();
            Vector3 near = item.GetComponent<Collider>().bounds.center - camera.position;
            // A sided grip drops the cartridge beside the path. Turn toward its actual floor position.
            float nearYaw = Vector3.SignedAngle(
                Vector3.ProjectOnPlane(camera.forward, Vector3.up),
                Vector3.ProjectOnPlane(near, Vector3.up),
                Vector3.up
            );
            route.Motor.Read(
                default,
                0,
                new Vector2(nearYaw, Mathf.Asin(near.normalized.y) * Mathf.Rad2Deg)
            );
            yield return new WaitForSeconds(.1f);
            route.Carry.RequestHold(false, previewTarget: true);
            Assert.That(route.Carry.CanGrabTarget, Is.True);
            route.Carry.RequestHold(true);
            Assert.That(world.HeldBody, Is.SameAs(item), "Keyboard pickup after approaching again");
            Assert.That(route.Carry.PrimaryHand, Is.EqualTo(GripHand.Right));
            Assert.That(route.Carry.SupportGrip, Is.False);

            route.Motor.ResetLook(72f);
            yield return new WaitForSeconds(.85f);
            var actorShape = world.Explorer.GetComponent<CapsuleCollider>();
            Assert.That(
                itemShape.bounds.min.y,
                Is.GreaterThan(-.015f),
                "Cartridge above station floor when looking down"
            );
            Assert.That(
                UnityEngine.Physics.ComputePenetration(
                    itemShape,
                    item.position,
                    item.rotation,
                    actorShape,
                    world.Explorer.position,
                    world.Explorer.rotation,
                    out _,
                    out float intoTorso
                )
                    && intoTorso > .01f,
                Is.False,
                "Lowered carry stays outside the player capsule"
            );
            route.Motor.ResetLook();
            yield return new WaitForSeconds(.65f);
            Vector3 outward = camera.right;
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.transform.SetParent(_root.transform);
            wall.transform.SetPositionAndRotation(
                camera.position + outward * .58f,
                camera.rotation
            );
            wall.transform.localScale = new Vector3(.12f, 3f, 3f);
            UnityEngine.Physics.SyncTransforms();
            route.Motor.Read(new OperationIntent(Vector2.right, Vector2.zero), 0);
            yield return new WaitForSeconds(.24f);
            route.Motor.ClearIntent();
            yield return new WaitForSeconds(.25f);
            float outsideFace =
                item.GetComponent<MeshFilter>()
                    .sharedMesh.vertices.Max(vertex =>
                        Vector3.Dot(
                            item.transform.TransformPoint(vertex) - wall.transform.position,
                            outward
                        )
                    ) + .06f;
            Assert.That(
                outsideFace,
                Is.LessThan(.015f),
                "Lowered physical cartridge stops against the side wall"
            );
            Assert.That(world.HeldBody, Is.SameAs(item));
            Transform hand = route.View.transform.Find("Explorer's gloves/RightGlove");
            var currentSeat = item.transform.TransformPoint(item.centerOfMass);
            Assert.That(
                Vector3.Distance(hand.position, currentSeat),
                Is.LessThan(.002f),
                "Gripping hand stays registered at the wall"
            );
        }

        private static HandObservation TrackedHand(
            int sequence,
            string side,
            string pose = "Closed_Fist",
            float x = 0.5f,
            float depth = 0.8f,
            float y = 0.5f,
            float? leftDepth = null,
            bool includePreview = false
        )
        {
            var landmarks = new JArray(
                Enumerable
                    .Range(0, 21)
                    .Select(_ => new JObject
                    {
                        ["x"] = x,
                        ["y"] = y,
                        ["z"] = 0,
                    })
            );
            landmarks[5]["x"] = x - 0.055f;
            landmarks[17]["x"] = x + 0.055f;
            landmarks[8]["x"] = x + (pose == "Open_Palm" ? 0.075f : 0.01f);
            landmarks[12]["x"] = x + 0.075f;
            var hand = new JObject
            {
                ["handedness"] = side,
                ["handednessScore"] = 0.9,
                ["gesture"] = pose,
                ["gestureScore"] = 0.9,
                ["palmCenterMeters"] = new JObject
                {
                    ["x"] = 0,
                    ["y"] = 0,
                    ["z"] = depth,
                },
                ["landmarks"] = landmarks,
            };
            var hands = new JArray(hand);
            if (leftDepth.HasValue)
            {
                var left = (JObject)hand.DeepClone();
                left["handedness"] = "Left";
                left["palmCenterMeters"]["z"] = leftDepth.Value;
                hands.Add(left);
            }
            var frame = new JObject
            {
                ["schemaVersion"] = 1,
                ["sessionId"] = "0123456789abcdef0123456789abcdef",
                ["sequence"] = sequence,
                ["capturedAtUnixMs"] = 1000,
                ["source"] = "camera",
                ["status"] = "tracking",
                ["hands"] = hands,
                ["errorCode"] = "",
            };
            if (includePreview)
                frame["previewRgb"] = System.Convert.ToBase64String(
                    new byte[HandObservation.PreviewWidth * HandObservation.PreviewHeight * 3]
                );
            return HandObservation.Parse(
                Encoding.UTF8.GetBytes(frame.ToString(Formatting.None) + "\n")
            );
        }

        private static IEnumerator Drive(M0Corridor route, Vector2 move, NodeId destination)
        {
            route.Motor.Read(new OperationIntent(move, Vector2.zero, hold: true), 0);
            float deadline = Time.realtimeSinceStartup + 6;
            RuntimeWorld world = route.World;
            while (
                !world.Session.CurrentNode.Equals(destination)
                && Time.realtimeSinceStartup < deadline
            )
                yield return new WaitForFixedUpdate();
            Assert.That(
                world.Session.CurrentNode,
                Is.EqualTo(destination),
                world.Feedback + " at " + world.Explorer.position
            );
        }
    }
}
#endif
