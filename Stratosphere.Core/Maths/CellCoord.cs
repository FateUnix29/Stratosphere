using System.Runtime.InteropServices;
using Stratosphere.Core.Serialization;

namespace Stratosphere.Core.Maths;

/// <summary>
/// Stratosphere has to handle worlds.
///
/// Extremely big worlds.
/// 
/// To accomplish this, it is split up into a grid. No position is ever represented in absolute values... Instead, everything is relative, and it just works out.
/// </summary>
public static class WorldGrid
{
    public const int CellSizeLog2 = 10; /* Should be 1024 meters */
    public const long CellSize = 1L << CellSizeLog2;
    public const double HalfCell = CellSize / 2.0;
    internal const long MaxCells = 9_000_000_000_000_000;
}

public readonly struct CellCoord : IEquatable<CellCoord>, IDataParsable<CellCoord>
{
    public readonly long X,Y,Z;
    public static readonly CellCoord Zero = default;

    public CellCoord(long x, long y, long z) { X = x; Y = y; Z = z; }

    public static CellCoord operator +(CellCoord a, CellCoord b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static CellCoord operator -(CellCoord a, CellCoord b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static CellCoord operator -(CellCoord a)              => new(-a.X, -a.Y, -a.Z);

    /// <summary> Distance from the origin to the center of the cell. Should be avoided if possible. Only accurate for cell numbers out to 9e15. </summary>
    public Vector3d ToMeters() => new((double)X*WorldGrid.CellSize, (double)Y*WorldGrid.CellSize, (double)Z*WorldGrid.CellSize);

    public static bool operator ==(CellCoord a, CellCoord b) => a.Equals(b);
    public static bool operator !=(CellCoord a, CellCoord b) => !a.Equals(b);
    public bool Equals(CellCoord o) => X == o.X && Y == o.Y && Z == o.Z;
    public override bool Equals(object? o) => o is CellCoord c && Equals(c);
    public override int GetHashCode() => HashCode.Combine(X, Y, Z);
    public override string ToString() => $"cell({X}, {Y}, {Z})";

    public static CellCoord ParseData(object raw)
    {
        var n = DataParse.Numbers(raw, 3, 3, "a cell", "[0, 0, 0]");
        for (int i = 0; i < 3; i++)
            if (n[i] != Math.Floor(n[i]) || Math.Abs(n[i]) > WorldGrid.MaxCells)
                throw new DataFormatException($"Cells are made of integers, and not absurdly large ones either. Found {n[i]}.");

        return new CellCoord((long)n[0], (long)n[1], (long)n[2]);
    }
}
