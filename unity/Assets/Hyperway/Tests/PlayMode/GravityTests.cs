using System.Collections;
using Hyperway.Physics;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Hyperway.Tests
{
    public class GravityTests
    {
        [UnityTest]
        public IEnumerator BodyUsesPhysicalAccelerationInUpSideAndZeroGravity()
        {
            var item = new GameObject("Physics test body");
            var rigidbody = item.AddComponent<Rigidbody>();
            var gravity = item.AddComponent<GravityBody>();
            try
            {
                foreach (
                    Vector3 acceleration in new[]
                    {
                        Vector3.up * 9.81f,
                        Vector3.right * 9.81f,
                        Vector3.zero,
                    }
                )
                {
                    rigidbody.position = Vector3.zero;
                    rigidbody.velocity = Vector3.zero;
                    gravity.Acceleration = acceleration;
                    float start = Time.fixedTime;
                    while (Time.fixedTime - start < 0.2f)
                        yield return new WaitForFixedUpdate();
                    if (acceleration.sqrMagnitude > 0)
                    {
                        Assert.That(
                            Vector3.Dot(rigidbody.velocity, acceleration.normalized),
                            Is.GreaterThan(1.5f)
                        );
                        Assert.That(
                            Vector3.Cross(rigidbody.velocity, acceleration.normalized).magnitude,
                            Is.LessThan(0.001f)
                        );
                    }
                    else
                        Assert.That(rigidbody.velocity.magnitude, Is.LessThan(0.001f));
                }
            }
            finally
            {
                Object.Destroy(item);
            }
        }

        [UnityTest]
        public IEnumerator GravityBodyCollidesWithFloorInsteadOfPassingThrough()
        {
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = new Vector3(0, -0.5f, 0);
            floor.transform.localScale = new Vector3(10, 1, 10);
            GameObject item = GameObject.CreatePrimitive(PrimitiveType.Cube);
            item.transform.position = Vector3.up * 2;
            var rigidbody = item.AddComponent<Rigidbody>();
            item.AddComponent<GravityBody>();
            try
            {
                yield return new WaitForSeconds(1.5f);
                Assert.That(rigidbody.position.y, Is.InRange(0.45f, 0.6f));
                Assert.That(Mathf.Abs(rigidbody.velocity.y), Is.LessThan(0.1f));
            }
            finally
            {
                Object.Destroy(item);
                Object.Destroy(floor);
            }
        }
    }
}
