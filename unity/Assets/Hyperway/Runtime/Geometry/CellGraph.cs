using System;
using System.Collections.Generic;

namespace Hyperway.Geometry
{
    /// <summary>A boundary cube fixes one of four tesseract coordinates to ±1.</summary>
    public readonly struct Cell : IEquatable<Cell>
    {
        public int Axis { get; }
        public int Sign { get; }

        public Cell(int axis, int sign)
        {
            if (axis < 0 || axis > 3 || (sign != -1 && sign != 1))
                throw new ArgumentOutOfRangeException(nameof(axis));
            Axis = axis;
            Sign = sign;
        }

        public bool Equals(Cell other) => Axis == other.Axis && Sign == other.Sign;

        public override bool Equals(object other) => other is Cell cell && Equals(cell);

        public override int GetHashCode() => Axis * 2 + (Sign + 1) / 2;

        public override string ToString() => $"cell-{Axis}-{Sign}";
    }

    public static class CellGraph
    {
        public static IReadOnlyList<Cell> Cells { get; } =
            Array.AsReadOnly(
                new[]
                {
                    new Cell(0, -1),
                    new Cell(0, 1),
                    new Cell(1, -1),
                    new Cell(1, 1),
                    new Cell(2, -1),
                    new Cell(2, 1),
                    new Cell(3, -1),
                    new Cell(3, 1),
                }
            );

        // Different fixed axes intersect at a square; opposite cubes never share a face.
        public static bool ShareFace(Cell a, Cell b) => a.Axis != b.Axis;
    }
}
