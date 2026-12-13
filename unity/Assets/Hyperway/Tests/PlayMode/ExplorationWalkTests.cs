#if UNITY_EDITOR
using System.Collections;
using Hyperway.World;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Hyperway.Tests
{
    public class ExplorationWalkTests
    {
        [UnityTest]
        public IEnumerator WalksEveryOpenCellAndBringsBackOriginalCartridge()
        {
            foreach (var host in Object.FindObjectsOfType<M0Sandbox>())
                Object.Destroy(host.gameObject);
            yield return null;
            var root = new GameObject("Corridor traversal test");
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            float previous = Time.timeScale;
            try
            {
                var route = root.AddComponent<M0Corridor>();
                var station = AssetDatabase.LoadAssetAtPath<GameObject>(
                    M0Corridor.StationAssetPath
                );
                Assert.That(station, Is.Not.Null);
                route.Configure(station, material, material, false);
                yield return new WaitForFixedUpdate();
                var walk = new ExplorationWalk(route);
                Time.timeScale = 3;
                yield return walk.RoundTrip();
                Debug.Log("M1_WALK " + JsonUtility.ToJson(walk.Result));
                Assert.That(walk.Result.failure, Is.Empty);
                Assert.That(walk.Result.cells, Is.EqualTo(8));
                Assert.That(walk.Result.crossings, Has.Length.EqualTo(14));
                Assert.That(walk.Result.returned, Is.True);
                Assert.That(walk.Result.maxSpeed, Is.GreaterThan(2.5f));
                Assert.That(walk.Result.objectTravel, Is.GreaterThan(20));
            }
            finally
            {
                Time.timeScale = previous;
                Object.Destroy(root);
                Object.Destroy(material);
            }
        }
    }
}
#endif
