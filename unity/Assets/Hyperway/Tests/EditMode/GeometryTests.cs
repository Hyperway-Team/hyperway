using System.Linq;
using Hyperway.Geometry;
using Hyperway.Physics;
using NUnit.Framework;
using UnityEngine;

namespace Hyperway.Tests
{
    public class GeometryTests
    {
        [Test]
        public void GravityBasisRemainsOrthonormalWhenTheOldRightAxisIsTheNewUp()
        {
            foreach (
                Vector3 up in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.down }
            )
            {
                GravityFrame.Basis(up, Quaternion.identity, out Vector3 right, out Vector3 forward);
                Assert.That(right.magnitude, Is.EqualTo(1).Within(0.0001f));
                Assert.That(forward.magnitude, Is.EqualTo(1).Within(0.0001f));
                Assert.That(Mathf.Abs(Vector3.Dot(right, up)), Is.LessThan(0.0001f));
                Assert.That(Mathf.Abs(Vector3.Dot(forward, up)), Is.LessThan(0.0001f));
            }
        }

        [Test]
        public void EightBoundaryCellsHaveSixSymmetricNeighboursAnd24SharedFaces()
        {
            Assert.That(CellGraph.Cells.Distinct().Count(), Is.EqualTo(8));
            int directedFaces = 0;
            foreach (Cell a in CellGraph.Cells)
            {
                Assert.That(CellGraph.Cells.Count(b => CellGraph.ShareFace(a, b)), Is.EqualTo(6));
                foreach (Cell b in CellGraph.Cells)
                {
                    Assert.That(CellGraph.ShareFace(a, b), Is.EqualTo(CellGraph.ShareFace(b, a)));
                    if (CellGraph.ShareFace(a, b))
                        directedFaces++;
                    else
                        Assert.That(a.Axis, Is.EqualTo(b.Axis));
                }
            }
            Assert.That(directedFaces / 2, Is.EqualTo(24));
        }

        [Test]
        public void OpenFacesPreserveAllFourCornersInBothCubeCharts()
        {
            var charts = CorridorLayout.OpenCells();
            Assert.That(charts.Select(chart => chart.Cell).Distinct().Count(), Is.EqualTo(8));
            foreach (var chart in charts.Where(chart => chart.Parent != null))
            {
                var normal = chart.OutwardFromParent;
                Assert.That(chart.DirectionTo(chart.Parent.Cell), Is.EqualTo(-normal));
                Assert.That(chart.Floor - chart.Parent.Floor, Is.EqualTo(normal * CellChart.Side));
                for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                for (int z = -1; z <= 1; z += 2)
                {
                    var corner = new Vector3(x, y, z);
                    if (Vector3.Dot(corner, normal) == 1)
                        Assert.That(
                            chart.Parent.BoundaryPoint(corner),
                            Is.EqualTo(chart.BoundaryPoint(corner - 2 * normal))
                        );
                }
            }
        }

        [Test]
        public void PortalRoundTripPreservesPositionOrientationAndVelocityMagnitude()
        {
            var a = new Vector3(3, -1, 5);
            var b = new Vector3(-11, 8, 6);
            Quaternion ar = Quaternion.Euler(20, 45, 7);
            Quaternion br = Quaternion.Euler(-35, 110, 90);
            var forward = new PortalMapping(a, ar, b, br);
            var backward = new PortalMapping(b, br, a, ar);
            var position = new Vector3(1.3f, 2.8f, -4);
            var velocity = new Vector3(3, -7, 2);
            Quaternion rotation = Quaternion.Euler(71, 13, -40);
            Assert.That(
                Vector3.Distance(backward.Position(forward.Position(position)), position),
                Is.LessThan(0.0001f)
            );
            Assert.That(
                Quaternion.Angle(backward.Rotation(forward.Rotation(rotation)), rotation),
                Is.LessThan(0.01f)
            );
            Assert.That(
                Vector3.Distance(backward.Direction(forward.Direction(velocity)), velocity),
                Is.LessThan(0.0001f)
            );
            Assert.That(
                forward.Direction(velocity).magnitude,
                Is.EqualTo(velocity.magnitude).Within(0.0001f)
            );
            Assert.That(
                Vector3.Distance(
                    forward.Position(position),
                    forward.Position(position + Vector3.one)
                ),
                Is.EqualTo(Vector3.one.magnitude).Within(0.0001f)
            );
        }

        [Test]
        public void GravityOverlapUsesPriorityThenStableIdAndFallsBackOutside()
        {
            var bounds = new Bounds(Vector3.zero, Vector3.one * 2);
            var zones = new[]
            {
                new GravityZone("b", bounds, 1, Vector3.left * 9.81f),
                new GravityZone("z", bounds, 0, Vector3.down * 9.81f),
                new GravityZone("a", bounds, 1, Vector3.zero),
            };
            Assert.That(
                GravityField.At(Vector3.one, zones, Vector3.down),
                Is.EqualTo(Vector3.zero)
            );
            Assert.That(
                GravityField.At(Vector3.zero, zones.Reverse().ToArray(), Vector3.down),
                Is.EqualTo(Vector3.zero)
            );
            Assert.That(
                GravityField.At(Vector3.one * 2, zones, Vector3.down),
                Is.EqualTo(Vector3.down)
            );
        }
    }
}
