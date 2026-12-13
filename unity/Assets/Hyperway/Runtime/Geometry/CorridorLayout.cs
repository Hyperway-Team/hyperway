using System;
using System.Collections.Generic;
using UnityEngine;

namespace Hyperway.Geometry
{
    /// <summary>An unfolded cube chart. The three local dimensions carry signed 4D axes.</summary>
    public sealed class CellChart
    {
        public const float Side = 8;
        public readonly Cell Cell;
        public readonly string Label;
        public readonly Vector3 Floor;
        public readonly CellChart Parent;
        public readonly Vector3 OutwardFromParent;
        private readonly Cell[] _basis;

        private CellChart(
            Cell cell,
            string label,
            Vector3 floor,
            Cell[] basis,
            CellChart parent = null,
            Vector3 outward = default
        )
        {
            Cell = cell;
            Label = label;
            Floor = floor;
            _basis = basis;
            Parent = parent;
            OutwardFromParent = outward;
        }

        public static CellChart Origin() =>
            new CellChart(
                new Cell(3, 1),
                "起源之室 W+",
                Vector3.forward * (Side / 2),
                new[] { new Cell(0, 1), new Cell(1, 1), new Cell(2, 1) }
            );

        // Fix a second signed coordinate to reach the shared square. Unfold through
        // 90 degrees: retain the two tangent axes and replace only the crossing axis.
        public Vector3 DirectionTo(Cell neighbor)
        {
            for (int i = 0; i < 3; i++)
                if (_basis[i].Axis == neighbor.Axis)
                {
                    var direction = Vector3.zero;
                    direction[i] = _basis[i].Sign * neighbor.Sign;
                    return direction;
                }
            throw new ArgumentException("Opposite or identical cells have no shared face.");
        }

        /// <summary>Map centred unit-cube coordinates into the tesseract boundary for validation.</summary>
        public Vector4 BoundaryPoint(Vector3 local)
        {
            var point = Vector4.zero;
            point[Cell.Axis] = Cell.Sign;
            for (int i = 0; i < 3; i++)
                point[_basis[i].Axis] = _basis[i].Sign * local[i];
            return point;
        }

        public CellChart Unfold(Cell next, string label)
        {
            Vector3 direction = DirectionTo(next);
            var basis = (Cell[])_basis.Clone();
            for (int i = 0; i < 3; i++)
                if (direction[i] != 0)
                    basis[i] = new Cell(Cell.Axis, -Cell.Sign * (int)direction[i]);
            return new CellChart(next, label, Floor + Side * direction, basis, this, direction);
        }
    }

    public static class CorridorLayout
    {
        public static IReadOnlyList<CellChart> OpenCells()
        {
            var origin = CellChart.Origin();
            var junction = origin.Unfold(new Cell(2, 1), "分流廊 Z+");
            var east = junction.Unfold(new Cell(0, 1), "升弦井 X+");
            var west = junction.Unfold(new Cell(0, -1), "沉弦井 X−");
            var far = east.Unfold(new Cell(3, -1), "回声廊 W−");
            var terminus = far.Unfold(new Cell(2, -1), "收束室 Z−");
            var high = east.Unfold(new Cell(1, 1), "上层拱室 Y+");
            var low = west.Unfold(new Cell(1, -1), "下层环室 Y−");
            return new[] { origin, junction, east, high, far, terminus, west, low };
        }
    }
}
