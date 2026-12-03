using System.Drawing.Printing;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed partial class PcbBomView : UserControl
{
    private sealed record Row(string References, int Quantity, string Value, string Footprint,
        string Description, string Datasheet, string Side, string Status, PcbFootprint[] Parts);
    private static readonly string[] Columns = ["참조 번호", "수량", "값", "풋프린트", "설명", "데이터시트", "면", "상태"];
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
        RowHeadersVisible = false, AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, AccessibleName = "PCB BOM 그리드" };
    private readonly ToolStripTextBox _search = new() { ToolTipText = "참조 번호, 값, 풋프린트 검색", AccessibleName = "BOM 검색" };
    private readonly ToolStripButton _grouped = new("그룹 보기") { CheckOnClick = true, Checked = true };
    private readonly ToolStripButton _dnp = new("미장착 포함") { CheckOnClick = true };
    private readonly ToolStripLabel _summary = new();
    private PcbBoard? _board;
    private string _name = "PCB";
    private Row[] _rows = [];
    internal event Action<IReadOnlyList<PcbFootprint>>? FootprintsActivated;
    internal event Action<IReadOnlyList<PcbFootprint>>? FootprintsReplaceRequested;

    internal PcbBomView()
    {
        Dock = DockStyle.Fill;
        var toolbar = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden };
        toolbar.Items.AddRange([new ToolStripLabel("검색"), _search, _grouped, _dnp, new ToolStripSeparator()]);
        AddButton("CSV 저장…", "file", ExportCsv);
        AddButton("BOM 인쇄…", "print", Print);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(_summary);
        for (int index = 0; index < Columns.Length; index++)
        {
            DataGridViewColumn column = index == 1 ? new DataGridViewTextBoxColumn { ValueType = typeof(int) } :
                new DataGridViewTextBoxColumn();
            column.Name = $"bom{index}";
            column.HeaderText = Columns[index];
            column.SortMode = DataGridViewColumnSortMode.Automatic;
            column.FillWeight = new float[] { 130, 45, 93, 172, 160, 105, 55, 65 }[index];
            _grid.Columns.Add(column);
        }
        var shape = new DataGridViewTextBoxColumn { Name = "footprintShape", HeaderText = "형태",
            FillWeight = 82, MinimumWidth = 60, SortMode = DataGridViewColumnSortMode.NotSortable };
        _grid.Columns.Add(shape);
        shape.DisplayIndex = 4;
        _grid.RowTemplate.Height = 44;
        _grid.CellPainting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != shape.Index || e.Graphics == null ||
                _grid.Rows[e.RowIndex].Tag is not Row row) return;
            e.PaintBackground(e.CellBounds, cellsPaintSelectionBackground: true);
            PcbFootprintThumbnail.Draw(e.Graphics, Rectangle.Inflate(e.CellBounds, -4, -3), row.Parts[0]);
            e.Handled = true;
        };
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _grid.Rows[e.RowIndex].Tag is Row row) FootprintsActivated?.Invoke(row.Parts);
        };
        var menu = new ContextMenuStrip();
        _grid.Disposed += (_, _) => menu.Dispose();
        menu.Items.Add("선택한 부품의 풋프린트 교체…", null, (_, _) =>
        {
            var parts = _grid.SelectedRows.Cast<DataGridViewRow>().Select(row => row.Tag).OfType<Row>()
                .SelectMany(row => row.Parts).Distinct().ToArray();
            if (parts.Length != 0) FootprintsReplaceRequested?.Invoke(parts);
        });
        _grid.CellMouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || e.RowIndex < 0) return;
            var row = _grid.Rows[e.RowIndex];
            if (!row.Selected)
            {
                _grid.ClearSelection();
                row.Selected = true;
            }
            menu.Show(_grid, _grid.PointToClient(MousePosition));
        };
        _grid.AlternatingRowsDefaultCellStyle.BackColor = SystemColors.ControlLightLight;
        Controls.Add(_grid);
        Controls.Add(toolbar);
        _search.TextChanged += (_, _) => RefreshRows();
        _grouped.CheckedChanged += (_, _) => RefreshRows();
        _dnp.CheckedChanged += (_, _) => RefreshRows();

        void AddButton(string text, string icon, Action action)
        {
            var image = PcbCanvas.PlacementIcon(icon);
            var button = new ToolStripButton(text, image, (_, _) => action());
            button.Disposed += (_, _) => image.Dispose();
            toolbar.Items.Add(button);
        }
    }

    internal void SetBoard(PcbBoard board, string name)
    {
        _board = board;
        _name = name;
        RefreshRows();
    }

    private void RefreshRows()
    {
        if (_board == null) return;
        string query = _search.Text.Trim();
        var parts = _board.Footprints.Where(fp => !fp.ExcludeBom && (_dnp.Checked || !fp.DoNotPopulate) &&
            (query.Length == 0 || new[] { fp.Reference, fp.Value, fp.LibId, fp.Description, fp.Datasheet }
                .Any(value => value.Contains(query, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(fp => ReferenceKey(fp.Reference).Prefix, StringComparer.OrdinalIgnoreCase)
            .ThenBy(fp => ReferenceKey(fp.Reference).Number).ThenBy(fp => fp.Reference, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _rows = _grouped.Checked
            ? parts.GroupBy(fp => (fp.Value, fp.LibId, fp.Description, fp.Datasheet, fp.DoNotPopulate))
                .Select(group => BuildRow(group.ToArray())).ToArray()
            : parts.Select(fp => BuildRow([fp])).ToArray();
        _grid.SuspendLayout();
        try
        {
            _grid.Rows.Clear();
            foreach (var row in _rows)
            {
                int index = _grid.Rows.Add(row.References, row.Quantity, row.Value, row.Footprint,
                    row.Description, row.Datasheet, row.Side, row.Status);
                _grid.Rows[index].Tag = row;
            }
        }
        finally { _grid.ResumeLayout(); }
        _summary.Text = $"{_rows.Length:N0}개 행 · 부품 {parts.Length:N0}개";
    }

    [GeneratedRegex(@"^(\D+)(\d+)")] private static partial Regex ReferencePattern();
    private static (string Prefix, int Number) ReferenceKey(string name)
    {
        var match = ReferencePattern().Match(name);
        return match.Success && int.TryParse(match.Groups[2].Value, out int number) ? (match.Groups[1].Value, number) : (name, 0);
    }

    private static Row BuildRow(PcbFootprint[] parts)
    {
        var part = parts[0];
        string side = parts.All(fp => fp.Layer == PcbLayer.BCu) ? "후면" :
            parts.All(fp => fp.Layer != PcbLayer.BCu) ? "전면" : "양면";
        return new(string.Join(", ", parts.Select(fp => fp.Reference)), parts.Length, part.Value,
            part.LibId, part.Description, part.Datasheet, side, part.DoNotPopulate ? "미장착" : "장착", parts);
    }

    private string[][] DisplayRows() => _grid.Rows.Cast<DataGridViewRow>()
        .Select(row => row.Cells.Cast<DataGridViewCell>().Take(Columns.Length).Select(cell =>
            Convert.ToString(cell.Value, CultureInfo.InvariantCulture) ?? "").ToArray()).ToArray();

    private void ExportCsv()
    {
        using var picker = new SaveFileDialog { Title = "PCB BOM CSV 저장", Filter = "CSV (*.csv)|*.csv",
            DefaultExt = "csv", FileName = Path.GetFileNameWithoutExtension(_name) + "-BOM.csv" };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try { File.WriteAllLines(picker.FileName, new[] { Columns }.Concat(DisplayRows()).Select(CsvLine), new UTF8Encoding(true)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, error.Message, "BOM 저장 실패"); }
    }

    internal static string CsvLine(IEnumerable<string> values) =>
        string.Join(",", values.Select(value =>
        {
            if (value.TrimStart().StartsWith('=') || value.TrimStart().StartsWith('+') ||
                value.TrimStart().StartsWith('-') || value.TrimStart().StartsWith('@')) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }));

    private void Print()
    {
        using var document = new PrintDocument { DocumentName = _name + " BOM" };
        document.DefaultPageSettings.Landscape = true;
        using var dialog = new PrintDialog { Document = document, UseEXDialog = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var rows = DisplayRows();
        int cursor = 0, page = 0;
        document.BeginPrint += (_, _) => { cursor = 0; page = 0; };
        document.PrintPage += (_, e) =>
        {
            var g = e.Graphics!;
            var area = e.MarginBounds;
            using var header = new Font("Segoe UI", 13, FontStyle.Bold);
            using var font = new Font("Segoe UI", 9);
            using var titleInk = new SolidBrush(Color.FromArgb(30, 50, 67));
            using var rule = new Pen(Color.LightGray);
            using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.LineLimit };
            g.DrawString($"{_name} · BOM   ({++page})", header, titleInk, area.Left, area.Top);
            float[] weights = [1.35f, .43f, .9f, 1.55f, 1.8f, 1f, .48f, .57f];
            float divisor = weights.Sum();
            const int height = 31;
            float y = area.Top + 34;
            DrawRow(Columns, y, true);
            y += height;
            do
            {
                if (cursor >= rows.Length) break;
                DrawRow(rows[cursor++], y, false);
                y += height;
            } while (y + height <= area.Bottom);
            e.HasMorePages = cursor < rows.Length;

            void DrawRow(string[] values, float top, bool captions)
            {
                float x = area.Left;
                for (int i = 0; i < Columns.Length; i++)
                {
                    float w = area.Width * weights[i] / divisor;
                    if (captions) g.FillRectangle(Brushes.Gainsboro, x, top, w, height);
                    g.DrawRectangle(rule, x, top, w, height);
                    g.DrawString(values[i], font, titleInk, new RectangleF(x + 3, top + 3, w - 6, height - 6), format);
                    x += w;
                }
            }
        };
        try { document.Print(); }
        catch (Exception error) when (error is InvalidPrinterException or System.ComponentModel.Win32Exception)
        { MessageBox.Show(this, error.Message, "BOM 인쇄 실패"); }
    }
}
