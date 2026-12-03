using Stratosphere.Core.Maths;

namespace Stratosphere.Core.Spatial;

/// <summary>
/// An answer to "what's currently near here?" anywhere in the universe, for things of any size, using an octree.
/// 
/// It's kept as a hash instead of a tree of nodes.
/// Level 0 is just the world grid itself, but level L is the 2^L^3 block of them. A cell's parent is theoretically its coordinates RSH'd by 1.
/// A tiny thing is obviously going to be level 0 and a planet is going to be a level that can fit it in a few instead of billions of cells.
/// 
/// Queries look at each level that has anything in it, checks the few cells that could hold something touching the query box.
/// Results come back in the same order for the same sequence of calls...
/// NOT thread safe! Reading from several threads at once should be fine as long as nothing changes it.
/// </summary>
public sealed class SpacialIndex<TKey> where TKey : notnull
{
    public const int MaxLevel = 48; /* most course level */
    private readonly record struct CellKey(long X, long Y, long Z);

    private sealed class Entry
    {
        public WorldBox Box;
        public int Level;
        public CellKey Cell;
    }

    private sealed class Level { public readonly Dictionary<CellKey, List<TKey>> Cells = new(); }

    private readonly Dictionary<TKey, Entry> _entries = new();
    private readonly Level?[] _levels = new Level?[MaxLevel+1];
    public int Count => _entries.Count;

    public int CellCount => _levels.Sum(l => l?.Cells.Count ?? 0);
    public bool Contains(TKey key) => _entries.ContainsKey(key);

    public bool TryGetBox(TKey key, out WorldBox box)
    {
        if (_entries.TryGetValue(key, out var entry)) { box = entry.Box; return true; }
        box = default; return false;
    }

    public void Set(TKey key, in WorldBox box)
    {
        var half = box.HalfExtents;
        if (!double.IsFinite(half.X) || !double.IsFinite(half.Y) || !double.IsFinite(half.Z) || half.X < 0 || half.Y < 0 || half.Z < 0)
            throw new ArgumentException($"Box can't have {half} half-extents.", nameof(box));

        var center = box.Center.Normalized();
        var stored = box with { Center = center };

        int level = LevelFor(box.LargestHalfExtent);
        var cell = CellAt(center.Cell, level);

        if (_entries.TryGetValue(key, out var entry))
        {
            entry.Box = stored;
            if (entry.Level == level && entry.Cell == cell) return;
            Unfile(key, entry);
            entry.Level = level;
            entry.Cell = cell;
            File(key, entry);
            return;
        }

        entry = new Entry { Box=stored, Level=level, Cell=cell };
        _entries.Add(key, entry);
        File(key, entry);
    }

    public bool Remove(TKey key)
    {
        if (!_entries.Remove(key, out var entry)) return false;
        Unfile(key, entry);
        return true;
    }

    public void Clear()
    {
        _entries.Clear();
        for (int i = 0; i < _levels.Length; i++) _levels[i] = null;
    }

    public void Query(in WorldBox query, List<TKey> results)
    {
        var half = query.HalfExtents;
        if (!double.IsFinite(half.X) || !double.IsFinite(half.Y) || !double.IsFinite(half.Z)) throw new ArgumentException($"Box can't have {half} half-extents.", nameof(query));
        var center = query.Center.Normalized();
        for (int level = 0; level <= MaxLevel; level++)
        {
            var l = _levels[level];
            if (l == null) continue;

            /* A box of this level reaches, at most, half a cell from its center. So, its center is within half a cell (plus the reach of the query) of the query. */
            double halfCell = WorldGrid.HalfCell * Math.Pow(2, level); /* I need to start adding more comments. I think I'll try. */
            var reach = new Vector3d(half.X + halfCell, half.Y + halfCell, half.Z + halfCell);
            var low = CellAt((center + (-reach)).Cell, level);
            var high = CellAt((center + reach).Cell, level);
            double span = ((double) (high.X - low.X) + 1) * ((double) (high.Y - low.Y) + 1) * ((double) (high.Z - low.Z) + 1);
            if (span <= l.Cells.Count)
            {
                for (long x = low.X; x <= high.X; x++)
                for (long y = low.Y; y <= high.Y; y++)
                for (long z = low.Z; z <= high.Z; z++)
                    if (l.Cells.TryGetValue(new CellKey(x, y, z), out var items)) Collect(items, query, results);
            }
            else /* Very large query over a few cells. It's better to ask each existing cell at this point. */
            {
                foreach (var (cell, items) in l.Cells)
                    if (cell.X >= low.X && cell.X <= high.X && cell.Y >= low.Y && cell.Y <= high.Y && cell.Z >= low.Z && cell.Z <= high.Z)
                        Collect(items, query, results);
            }
        }
    }

    public List<TKey> Query(in WorldBox query)
    {
        var results = new List<TKey>();
        Query(query, results);
        return results;
    }

    public void QueryPoint(WorldPosition point, List<TKey> results) => Query(new WorldBox(point, Vector3d.Zero), results);

    private void Collect(List<TKey> items, in WorldBox query, List<TKey> results)
    {
        foreach (var key in items)
            if (_entries[key].Box.Overlaps(query)) results.Add(key);
    }

    private static int LevelFor(double LargestHalfExtent)
    {
        int level = 0;
        double halfCell = WorldGrid.HalfCell;
        while (halfCell < LargestHalfExtent)
        {
            if (++level > MaxLevel) throw new ArgumentException($"A box reaching {LargestHalfExtent} meters is bigger than the index can hold.");
            halfCell *= 2;
        }

        return level;
    }

    private static CellKey CellAt(CellCoord cell, int level) => new(cell.X >> level, cell.Y >> level, cell.Z >> level);

    private void File(TKey key, Entry entry)
    {
        var level = _levels[entry.Level] ??= new Level();
        if (!level.Cells.TryGetValue(entry.Cell, out var items)) level.Cells.Add(entry.Cell, items = new List<TKey>());
        items.Add(key);
    }

    private void Unfile(TKey key, Entry entry)
    {
        var level = _levels[entry.Level]!;
        var items = level.Cells[entry.Cell];
        items.Remove(key);
        if (items.Count > 0) return;
        level.Cells.Remove(entry.Cell);
        if (level.Cells.Count == 0) _levels[entry.Level] = null;
    }
}
