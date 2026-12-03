namespace KiCadDesigner.PCB;

// Broad-phase index in board coordinates. Large items stay in a separate list
// so long tracks and keepouts do not occupy hundreds of grid cells.
internal sealed class PcbSpatialIndex<T>
{
    private const float CellSize = 4f;
    private readonly List<(RectangleF Bounds, T Value)> _entries = [];
    private readonly List<int> _large = [];
    private readonly Dictionary<(int X, int Y), List<int>> _cells = [];

    internal void Add(RectangleF bounds, T value)
    {
        var (left, top, right, bottom) = Cells(bounds);
        int index = _entries.Count;
        _entries.Add((bounds, value));
        if (CellCount(left, top, right, bottom) > 64)
        {
            _large.Add(index);
            return;
        }
        for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
            {
                if (!_cells.TryGetValue((x, y), out var cell)) _cells[(x, y)] = cell = [];
                cell.Add(index);
            }
    }

    internal IEnumerable<T> Query(RectangleF bounds)
    {
        var (left, top, right, bottom) = Cells(bounds);
        if (CellCount(left, top, right, bottom) > 256)
        {
            foreach (var entry in _entries)
                if (PcbCopperShape.Overlaps(entry.Bounds, bounds, 0)) yield return entry.Value;
            yield break;
        }
        var visited = left == right && top == bottom ? null : new HashSet<int>();
        foreach (int index in _large)
            if (PcbCopperShape.Overlaps(_entries[index].Bounds, bounds, 0)) yield return _entries[index].Value;
        for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
                if (_cells.TryGetValue((x, y), out var cell))
                    foreach (int index in cell)
                        if ((visited == null || visited.Add(index)) && PcbCopperShape.Overlaps(_entries[index].Bounds, bounds, 0))
                            yield return _entries[index].Value;
    }

    private static (int Left, int Top, int Right, int Bottom) Cells(RectangleF bounds) =>
        (Cell(bounds.Left), Cell(bounds.Top), Cell(bounds.Right), Cell(bounds.Bottom));

    private static int Cell(float coordinate) => (int)Math.Clamp(MathF.Floor(coordinate / CellSize), -1_000_000, 1_000_000);

    private static long CellCount(int left, int top, int right, int bottom) =>
        (long)(right - left + 1) * (bottom - top + 1);
}
