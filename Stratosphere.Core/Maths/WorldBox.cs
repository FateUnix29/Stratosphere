namespace Stratosphere.Core.Maths;

/// <summary> Axis-aligned box anywhere in the universe, mostly for checking overlaps. </summary>
public readonly record struct WorldBox(WorldPosition Center, Vector3d HalfExtents)
{
    public static WorldBox Around(WorldPosition center, double radius) => new(center, new Vector3d(radius, radius, radius));

    public bool Overlaps(in WorldBox other)
    {
        var d = Center - other.Center;
        return Math.Abs(d.X) <= HalfExtents.X + other.HalfExtents.X
            && Math.Abs(d.Y) <= HalfExtents.Y + other.HalfExtents.Y
            && Math.Abs(d.Z) <= HalfExtents.Z + other.HalfExtents.Z;
    }

    public bool Contains(WorldPosition point)
    {
        var d = point - Center;
        return Math.Abs(d.X) <= HalfExtents.X && Math.Abs(d.Y) <= HalfExtents.Y && Math.Abs(d.Z) <= HalfExtents.Z;
    }

    public WorldBox Expanded(double amount) => this with { HalfExtents = HalfExtents + new Vector3d(amount, amount, amount) };
    public WorldBox Expanded(Vector3d amount) => this with { HalfExtents = HalfExtents + amount };
    public double LargestHalfExtent => Math.Max(HalfExtents.X, Math.Max(HalfExtents.Y, HalfExtents.Z));
}
