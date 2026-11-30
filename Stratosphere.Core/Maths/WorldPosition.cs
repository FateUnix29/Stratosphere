namespace Stratosphere.Core.Maths;

public readonly record struct WorldPosition(CellCoord Cell, Vector3d Local)
{
    public static WorldPosition FromMeters(Vector3d meters) => new WorldPosition(CellCoord.Zero, meters).Normalized();

    public WorldPosition Normalized()
    {
        var x = Shift(Local.X); var y = Shift(Local.Y); var z = Shift(Local.Z);
        if (x == 0 && y == 0 && z == 0) return this;

        var size = (double)WorldGrid.CellSize;
        return new WorldPosition(
            Cell + new CellCoord(x,y,z),
            new Vector3d(Local.X - x * size, Local.Y - y * size, Local.Z - z * size)
        );
    }

    private static long Shift(double v)
    {
        if (!double.IsFinite(v)) throw new ArgumentException($"Positions cannot be {v}.");
        var cells = Math.Floor((v + WorldGrid.HalfCell) / WorldGrid.CellSize);
        if (Math.Abs(cells) > WorldGrid.MaxCells) throw new ArgumentException($"{v} meters is further than the grid can handle.");
        return (long)cells;
    }

    public static Vector3d operator -(WorldPosition a, WorldPosition b)      => (a.Cell - b.Cell).ToMeters() + (a.Local - b.Local);
    public static WorldPosition operator +(WorldPosition a, Vector3d offset) => (a with { Local = a.Local + offset }).Normalized();
    public static WorldPosition operator -(WorldPosition a, Vector3d offset) => (a with { Local = a.Local - offset }).Normalized();

    /// <summary>
    /// See <see cref="CellCoord.ToMeters"/>. A single double for the full position.
    /// This is fine near the origin, but the grid system was built to avoid the very inaccuracy that would happen if you used this far out.
    /// Try to avoid.
    /// </summary>
    public Vector3d ToMeters() => Cell.ToMeters() + Local;

    public override string ToString() => $"{Cell} + {Local}";
}
