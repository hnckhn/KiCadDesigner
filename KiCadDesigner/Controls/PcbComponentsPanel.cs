using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed class PcbComponentsPanel : Panel
{
    private readonly PcbCanvas _canvas;
    private readonly Func<Func<PcbFootprint, string>> _locations;
    private readonly Action<PcbFootprint> _open;
    private readonly DataGridView _list = new()
    {
        Dock = DockStyle.Fill, VirtualMode = true, ReadOnly = true, RowHeadersVisible = false,
        AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
        MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Theme.BgPrimary,
        DefaultCellStyle = new DataGridViewCellStyle { BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary },
        AccessibleName = "PCB 부품 참조 목록"
    };
    private readonly TextBox _filter = new() { Dock = DockStyle.Top, PlaceholderText = "참조, 값, 풋프린트 검색" };
    private PcbFootprint[] _rows = [];
    private Func<PcbFootprint, string> _locate = _ => "";
    private readonly Dictionary<PcbFootprint, string> _locationCache = new();

    internal PcbComponentsPanel(PcbCanvas canvas, Func<Func<PcbFootprint, string>> locations, Action<PcbFootprint> open)
    {
        _canvas = canvas;
        _locations = locations;
        _open = open;
        Dock = DockStyle.Fill;
        _list.RowTemplate.Height = 35;
        _list.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "참조", FillWeight = 23, MinimumWidth = 51 });
        _list.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "형태", FillWeight = 21, MinimumWidth = 50 });
        _list.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "풋프린트", FillWeight = 45, MinimumWidth = 65 });
        _list.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "회로도 위치", FillWeight = 60, MinimumWidth = 75 });
        _list.CellValueNeeded += (_, e) =>
        {
            if ((uint)e.RowIndex >= _rows.Length) return;
            var fp = _rows[e.RowIndex];
            e.Value = e.ColumnIndex switch { 0 => fp.Reference, 2 => fp.LibId[(fp.LibId.LastIndexOf(':') + 1)..],
                3 => SchematicLocation(fp), _ => "" };
        };
        _list.CellPainting += (_, e) =>
        {
            if ((uint)e.RowIndex >= _rows.Length || e.ColumnIndex != 1 || e.Graphics == null) return;
            e.PaintBackground(e.CellBounds, cellsPaintSelectionBackground: true);
            var area = Rectangle.Inflate(e.CellBounds, -3, -3);
            PcbFootprintThumbnail.Draw(e.Graphics, area, _rows[e.RowIndex]);
            e.Handled = true;
        };
        _list.CellToolTipTextNeeded += (_, e) =>
        {
            if ((uint)e.RowIndex >= _rows.Length) return;
            var fp = _rows[e.RowIndex];
            e.ToolTipText = $"{fp.Reference} · {fp.Value}{Environment.NewLine}{fp.LibId}{Environment.NewLine}{SchematicLocation(fp)}";
        };
        _list.CellDoubleClick += (_, e) => Open(e.RowIndex);
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || _list.CurrentRow == null) return;
            e.SuppressKeyPress = true;
            Open(_list.CurrentRow.Index);
        };
        _filter.TextChanged += (_, _) => RefreshRows(resetLocations: false);
        canvas.BoardOpened += Opened;
        canvas.BoardChanged += Changed;
        Disposed += (_, _) => { canvas.BoardOpened -= Opened; canvas.BoardChanged -= Changed; };
        VisibleChanged += (_, _) => { if (Visible) RefreshRows(); };
        Controls.Add(_list);
        Controls.Add(_filter);
    }

    private void Opened(object? sender, EventArgs e) { if (Visible) RefreshRows(); }
    private void Changed(object? sender, EventArgs e)
    {
        _locationCache.Clear();
        if (Visible) RefreshRows(resetLocations: false);
    }

    private void RefreshRows(bool resetLocations = true)
    {
        if (resetLocations)
        {
            _locate = _locations();
            _locationCache.Clear();
        }
        string filter = _filter.Text.Trim();
        _rows = _canvas.Board.Footprints.Where(fp => filter.Length == 0 ||
            fp.Reference.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
            fp.Value.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
            fp.LibId.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(fp => fp.Reference.TrimEnd("0123456789".ToCharArray()), StringComparer.OrdinalIgnoreCase)
            .ThenBy(fp => int.TryParse(System.Text.RegularExpressions.Regex.Match(fp.Reference, @"\d+$").Value, out int number) ? number : int.MaxValue)
            .ThenBy(fp => fp.Reference, StringComparer.OrdinalIgnoreCase).ToArray();
        _list.RowCount = _rows.Length;
        _list.Invalidate();
    }

    private string SchematicLocation(PcbFootprint fp)
    {
        if (!_locationCache.TryGetValue(fp, out var location)) _locationCache[fp] = location = _locate(fp);
        return location;
    }

    private void Open(int row)
    {
        if ((uint)row < _rows.Length) _open(_rows[row]);
    }

}

internal static class PcbFootprintThumbnail
{
    internal static void Draw(Graphics graphics, Rectangle area, PcbFootprint footprint)
    {
        if (area.Width <= 8 || area.Height <= 8) return;
        var state = graphics.Save();
        try
        {
            graphics.SetClip(area, System.Drawing.Drawing2D.CombineMode.Intersect);
            graphics.FillRectangle(Brushes.DarkSlateGray, area);
            graphics.TranslateTransform(area.X, area.Y);
            // Thumbnails can be considerably smaller than an editor viewport.
            var box = footprint.BoundingBox;
            float scale = Math.Min((area.Width - 6f) / Math.Max(box.Width, .1f), (area.Height - 6f) / Math.Max(box.Height, .1f));
            if (!float.IsFinite(scale) || scale <= 0) return;
            float x = area.Width / 2f - (box.Left + box.Width / 2f) * scale;
            float y = area.Height / 2f - (box.Top + box.Height / 2f) * scale;
            footprint.DrawLayer(graphics, new PcbViewTransform { Scale = scale, OffsetX = x, OffsetY = y,
                ActiveLayer = footprint.Layer }, layer => layer == footprint.Layer || layer == footprint.ReferenceLayer,
                item => item is not PcbText);
        }
        finally { graphics.Restore(state); }
    }
}
