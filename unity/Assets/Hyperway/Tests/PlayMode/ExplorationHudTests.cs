#if UNITY_EDITOR
using System.Collections;
using Hyperway.Input;
using Hyperway.UI;
using Hyperway.World;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Hyperway.Tests
{
    public class ExplorationHudTests
    {
        private GameObject _scene;
        private Material _surface;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(_scene);
            Object.Destroy(_surface);
            yield return null;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MapProjectionChangesWhenItsSceneGeometryMoves(bool cutaway)
        {
            _scene = new GameObject("Map geometry test");
            _scene.transform.position = new Vector3(1200, 2500, 4200);
            var block = new GameObject("Surveyable structure");
            block.transform.SetParent(_scene.transform, false);

            block.AddComponent<BoxCollider>().size = Vector3.one * 2.2f;
            var node = new NodeSpace(
                new NodeId("survey", "map"),
                _scene.transform,
                "Map",
                0,
                Vector3.down * 9.81f
            );
            using var survey = new LocalMapSurvey();
            var projection = Quaternion.Euler(cutaway ? LocalMapSurvey.CutawayTilt : 90f, 0, 0);
            Vector3 depth = projection * Vector3.forward * 2f;
            block.transform.localPosition = depth + Vector3.left * 2f;
            UnityEngine.Physics.SyncTransforms();
            survey.Refresh(
                node,
                _scene.transform.position,
                Quaternion.identity,
                projection,
                5f,
                1f,
                cutaway
            );
            var texture = (Texture2D)survey.Texture;
            int left = Mathf.RoundToInt(texture.width * .3f);
            int right = Mathf.RoundToInt(texture.width * .7f);
            int middle = texture.height / 2;
            Color structure = texture.GetPixel(left, middle);
            Color empty = texture.GetPixel(right, middle);
            Assert.That(structure.grayscale - empty.grayscale, Is.GreaterThan(.12f));

            block.transform.localPosition = depth + Vector3.right * 2f;
            UnityEngine.Physics.SyncTransforms();
            survey.Invalidate();
            survey.Refresh(
                node,
                _scene.transform.position,
                Quaternion.identity,
                projection,
                5f,
                1f,
                cutaway
            );
            Assert.That(
                texture.GetPixel(left, middle).grayscale,
                Is.EqualTo(empty.grayscale).Within(.01f)
            );
            Assert.That(
                texture.GetPixel(right, middle).grayscale,
                Is.EqualTo(structure.grayscale).Within(.01f)
            );
        }

        [UnityTest]
        public IEnumerator TutorialRecognizesACameraTurnProducedAfterOneMouseImpulse()
        {
            foreach (var host in Object.FindObjectsOfType<M0Sandbox>())
                Object.Destroy(host.gameObject);
            yield return null;
            _scene = new GameObject("Deferred yaw tutorial");
            var motor = ExplorerMotor.Create(
                _scene.transform,
                Vector3.zero,
                40,
                out Rigidbody actor,
                out Camera view
            );
            var tutorial = new ExplorationTutorial();
            tutorial.Begin(actor.position - Vector3.right, view.transform.forward);
            tutorial.Observe(actor.position, view.transform.forward, true, false, 0);
            Assert.That(tutorial.Step, Is.EqualTo(TutorialStep.Look));

            motor.Read(default, Time.deltaTime, new Vector2(18, 0));
            Assert.That(
                tutorial.Observe(actor.position, view.transform.forward, false, true, 0.01f),
                Is.False
            );
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(Vector3.Angle(view.transform.forward, Vector3.forward), Is.GreaterThan(12));
            Assert.That(
                tutorial.Observe(actor.position, view.transform.forward, false, false, 0.09f),
                Is.True
            );
        }

        [UnityTest]
        public IEnumerator WalkRecordsBothFacesAndReturnButtonGuidesWithoutMovingPlayer()
        {
            var station = AssetDatabase.LoadAssetAtPath<GameObject>(M0Corridor.StationAssetPath);
            Assert.That(station, Is.Not.Null, "The sealed station is required for M1.");
            foreach (var host in Object.FindObjectsOfType<M0Sandbox>())
                Object.Destroy(host.gameObject);
            yield return null;
            _scene = new GameObject("Navigation route test");
            _surface = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            var route = _scene.AddComponent<M0Corridor>();
            route.Configure(station, _surface, _surface, false);
            var canvas = new GameObject("Exploration HUD", typeof(RectTransform));
            canvas.transform.SetParent(_scene.transform, false);
            var hud = canvas.AddComponent<M0Hud>();
            hud.Configure(compact: true);
            using var profile = new ExplorationProfile();
            hud.ConfigureNavigation(route, profile);
            hud.NavigationInput(null, true, false, false);
            var panel = canvas.transform.Find("Local exploration");
            Canvas.ForceUpdateCanvases();
            var map = panel.GetComponentInChildren<LocalMapGraphic>();
            Assert.That(map.canvasRenderer, Is.Not.Null);
            Assert.That(map.canvasRenderer.GetMesh().vertexCount, Is.GreaterThan(3));
            Assert.That(panel.GetComponent<Image>(), Is.Null);
            var captions = panel.Find("Map captions");
            Assert.That(captions.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1));
            var opening = captions.Find("Return direction").GetComponent<Text>();
            var guide = canvas.transform.Find("Field guide");
            var tutorial = guide.Find("教程").GetComponent<Button>();
            Assert.That(guide.gameObject.activeSelf, Is.False);
            Assert.That(panel.gameObject.activeSelf, Is.True);
            yield return new WaitForSecondsRealtime(3.55f);
            Assert.That(captions.GetComponent<CanvasGroup>().alpha, Is.EqualTo(0));
            Assert.That(map.isActiveAndEnabled, Is.True);
            hud.ToggleHelp();
            Assert.That(panel.gameObject.activeSelf, Is.False);
            Assert.That(profile.Visited(M0Corridor.Origin), Is.True);
            Assert.That(profile.TutorialDone, Is.False);
            tutorial.onClick.Invoke();
            Assert.That(profile.TutorialDone, Is.True);
            hud.ToggleHelp();
            Assert.That(tutorial.GetComponentInChildren<Text>().text, Does.Contain("重播"));
            tutorial.onClick.Invoke();
            hud.ToggleHelp();
            yield return null;
            Assert.That(tutorial.GetComponentInChildren<Text>().text, Does.Contain("跳过"));

            hud.ToggleHelp();
            Rigidbody actor = route.World.Explorer;
            actor.position =
                route.SharedFace.Frame.position + route.SharedFace.Frame.forward * 0.7f;
            route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), 0);
            float deadline = Time.realtimeSinceStartup + 3;
            while (
                !route.World.Session.CurrentNode.Equals(M0Corridor.Adjacent)
                && Time.realtimeSinceStartup < deadline
            )
                yield return new WaitForFixedUpdate();
            route.Motor.ClearIntent();
            Assert.That(profile.Visited(M0Corridor.Adjacent), Is.True);
            Assert.That(profile.Walked(route.SharedFace.Id), Is.True);
            Assert.That(profile.Walked(route.SharedFace.Target.Id), Is.True);
            Assert.That(profile.Footprints(M0Corridor.Origin).Count, Is.GreaterThan(0));
            Assert.That(profile.Footprints(M0Corridor.Adjacent).Count, Is.GreaterThan(0));
            hud.ToggleHelp();
            guide.Find("返程引导  H").GetComponent<Button>().onClick.Invoke();
            yield return null;
            yield return null;
            Assert.That(opening.text, Does.Contain("m"));
            Assert.That(opening.text, Does.Contain("返程"));
            Assert.That(route.World.Session.CurrentNode, Is.EqualTo(M0Corridor.Adjacent));
            hud.ToggleHelp();
            guide.Find("返程引导  H").GetComponent<Button>().onClick.Invoke();
            yield return null;
            yield return null;
            Assert.That(opening.text, Does.Not.Contain("返程"));
        }
    }
}
#endif
