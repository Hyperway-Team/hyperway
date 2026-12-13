using System.Collections;
using Hyperway.UI;
using Hyperway.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Hyperway.Tests
{
    public class FieldPromptTests
    {
        [UnityTest]
        public IEnumerator AvailableActionFollowsWorldPointAndDisappearsBehindViewer()
        {
            var root = new GameObject("Field prompt test", typeof(RectTransform));
            var cameraObject = new GameObject("Viewer", typeof(Camera));
            try
            {
                Camera view = cameraObject.GetComponent<Camera>();
                var hud = root.AddComponent<M0Hud>();
                hud.Configure(compact: true);
                yield return null;
                Vector3 point = new Vector3(0, .1f, 3);
                var prompt = new PlayerPrompt("开启书架", "F", point);
                hud.Status(prompt, view);
                var mark = (RectTransform)root.transform.Find("World action");
                Assert.That(mark.gameObject.activeSelf, Is.True);
                Assert.That(
                    mark.Find("Inscription/Control outline/Control").GetComponent<Text>().text,
                    Is.EqualTo("F")
                );
                Vector2 previous = mark.anchoredPosition;
                view.transform.position = Vector3.right * .3f;
                hud.Status(prompt, view);
                Assert.That(mark.anchoredPosition.x, Is.LessThan(previous.x));
                view.transform.rotation = Quaternion.Euler(0, 180, 0);
                hud.Status(prompt, view);
                Assert.That(mark.gameObject.activeSelf, Is.False);
                hud.Status(new PlayerPrompt("转向灵敏度 1 倍"), view);
                Assert.That(root.transform.Find("Exploration cue").gameObject.activeSelf, Is.True);
                hud.ToggleHelp();
                hud.Status(prompt, view);
                Assert.That(mark.gameObject.activeSelf, Is.False);
                Assert.That(root.transform.Find("Exploration cue").gameObject.activeSelf, Is.False);
            }
            finally
            {
                Object.Destroy(root);
                Object.Destroy(cameraObject);
            }
        }
    }
}
