using System.Globalization;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed partial class PcbItemEditor
{
    private Func<string?> Footprint(PcbBoard board, PcbFootprint footprint)
    {
        var icons = new ImageList { ImageSize = new Size(18,18), ColorDepth = ColorDepth.Depth32Bit };
        _tabs.ImageList = icons;
        foreach (string icon in new[] { "footprint", "settings", "3d", "file" })
        {
            using var bitmap = PcbCanvas.PlacementIcon(icon);
            icons.Images.Add((Image)bitmap.Clone());
        }
        Disposed += (_, _) => icons.Dispose();
        _tabs.TabPages[0].ImageIndex = 0;

        var draft = PcbFileIo.ReadFootprintEditor(footprint);
        var fields = FootprintTable("필드", 256);
        fields.Columns.Add("name", "이름");
        fields.Columns.Add("value", "값");
        fields.Columns.Add(new DataGridViewCheckBoxColumn { Name = "visible", HeaderText = "표시" });
        fields.Columns.Add("width", "폭 (mm)");
        fields.Columns.Add("height", "높이 (mm)");
        fields.Columns.Add("thickness", "두께 (mm)");
        var layerColumn = new DataGridViewComboBoxColumn { Name = "layer", HeaderText = "레이어", FlatStyle = FlatStyle.Flat };
        layerColumn.Items.AddRange(Enum.GetValues<PcbLayer>().Distinct().Select(layer => (object)new LayerOption(layer)).ToArray());
        fields.Columns.Add(layerColumn);
        fields.Columns["value"]!.FillWeight = 180;
        fields.Columns["layer"]!.FillWeight = 115;
        fields.Columns["visible"]!.FillWeight = 55;
        layerColumn.DefaultCellStyle.Padding = new Padding(20, 0, 0, 0);
        fields.CellPainting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != layerColumn.Index ||
                fields.Rows[e.RowIndex].Cells[e.ColumnIndex].Value is not LayerOption item) return;
            e.Paint(e.ClipBounds, e.PaintParts);
            using var swatch = new SolidBrush(PcbLayerInfo.Get(item.Layer));
            e.Graphics?.FillRectangle(swatch, e.CellBounds.Left + 5, e.CellBounds.Top + (e.CellBounds.Height - 12) / 2, 12, 12);
            e.Handled = true;
        };
        foreach (var field in draft.Fields)
        {
            var row = fields.Rows[fields.Rows.Add(field.Name, field.Value, field.Visible, field.Width,
                field.Height, field.Thickness, new LayerOption(field.Layer))];
            row.Tag = field.Original;
            row.Cells[0].ReadOnly = IsStandard(field.Name);
        }
        TableActions(fields, () =>
        {
            int n = 1;
            while (fields.Rows.Cast<DataGridViewRow>().Any(row => Cell(row, 0) == $"Field{n}")) n++;
            var layer = footprint.Layer == PcbLayer.BCu ? PcbLayer.BFab : PcbLayer.FFab;
            return fields.Rows.Add($"Field{n}", "", false, 1.27f, 1.27f, .15f, new LayerOption(layer));
        }, row => !row.Cells[0].ReadOnly);
        var generalFields = _fields;
        var groupLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        groupLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        groupLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        Span("", groupLayout, 206);
        _fields = FootprintGroup(groupLayout, "위치", 0);
        var position = Point("위치", footprint.At);
        var angle = Number("방향 (°)", footprint.Angle);
        string[] sides = ["전면", "후면"];
        var side = Options("면", sides, sides[footprint.Layer == PcbLayer.BCu ? 1 : 0]);
        var locked = Toggle("잠금", footprint.Locked);
        _fields = FootprintGroup(groupLayout, "기판 제조 속성", 1);
        string[] typeNames = ["지정하지 않음", "표면 실장", "스루홀"];
        string[] typeCodes = ["", "smd", "through_hole"];
        var type = Options("풋프린트 유형", typeNames, typeNames[Math.Max(0, Array.IndexOf(typeCodes, footprint.ComponentType))]);
        var boardOnly = Toggle("회로도에 없음", footprint.BoardOnly);
        var excludePosition = Toggle("부품 배치 파일에서 제외", footprint.ExcludePosition);
        var excludeBom = Toggle("BOM에서 제외", footprint.ExcludeBom);
        var dnp = Toggle("부착하지 않음", footprint.DoNotPopulate);

        _fields = generalFields;
        TextInput("라이브러리 링크", footprint.LibId, readOnly: true);

        Tab("클리어런스 재정의 및 패드 연결");
        _tabs.TabPages[^1].ImageIndex = 1;
        var clearance = OptionalNumber("구리 간격 (mm)", footprint.Clearance);
        var mask = OptionalNumber("마스크 여유 (mm)", footprint.MaskMargin);
        var paste = OptionalNumber("페이스트 여유 (mm)", footprint.PasteMargin);
        var ratio = OptionalNumber("페이스트 비율 (%)", footprint.PasteRatio * 100);
        var thermalGap = OptionalNumber("서멀 간격 (mm)", draft.ThermalGap);
        var thermalWidth = OptionalNumber("서멀 스포크 폭 (mm)", draft.ThermalWidth);
        int?[] connectionCodes = [null, 0, 1, 2, 3];
        string[] connectionNames = ["상속", "연결 안 함", "서멀 릴리프", "직접 연결", "스루홀만 서멀 릴리프"];
        var connection = Options("영역 연결", connectionNames,
            connectionNames[Math.Max(0, Array.IndexOf(connectionCodes, draft.ZoneConnection))]);

        Tab("3D 모델");
        _tabs.TabPages[^1].ImageIndex = 2;
        var models = FootprintTable("모델", 283);
        models.Columns.Add("path", "모델 경로");
        models.Columns["path"]!.FillWeight = 230;
        models.Columns.Add(new DataGridViewCheckBoxColumn { Name = "visible", HeaderText = "표시" });
        foreach (var (key, label) in new[] { ("x", "X (mm)"), ("y", "Y (mm)"), ("z", "Z (mm)"),
            ("sx", "배율 X"), ("sy", "배율 Y"), ("sz", "배율 Z"), ("rx", "회전 X"), ("ry", "회전 Y"), ("rz", "회전 Z") })
            models.Columns.Add(key, label);
        foreach (var model in draft.Models)
            models.Rows[models.Rows.Add(model.Path, model.Visible, model.X, model.Y, model.Z, model.ScaleX, model.ScaleY,
                model.ScaleZ, model.RotateX, model.RotateY, model.RotateZ)].Tag = model.Original;
        TableActions(models, () => models.Rows.Add("", true, 0, 0, 0, 1, 1, 1, 0, 0, 0), _ => true,
            ("모델 찾아보기…", () =>
            {
                using var picker = new OpenFileDialog { Filter = "3D 모델|*.step;*.stp;*.wrl|모든 파일|*.*" };
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                int row = models.CurrentCell?.RowIndex ?? models.Rows.Add("", true, 0, 0, 0, 1, 1, 1, 0, 0, 0);
                models.Rows[row].Cells[0].Value = picker.FileName;
            }));
        TextInput("미리보기", "오른쪽 패널에는 풋프린트의 2D 형상이 표시됩니다.", readOnly: true);

        Tab("내장 파일");
        _tabs.TabPages[^1].ImageIndex = 3;
        var embedded = Add("KiCad 내장 파일 블록", new TextBox { Multiline = true, AcceptsReturn = true,
            ScrollBars = ScrollBars.Both, WordWrap = false, Text = draft.Embedded ?? "" }, 440);

        AddLivePreview((g, area) =>
        {
            using var title = new SolidBrush(Color.WhiteSmoke);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString($"{footprint.Reference} · 풋프린트 미리보기", Theme.FontSmall, title, 12, 12);
            var bounds = footprint.BoundingBox;
            var turn = (Value(angle) - footprint.Angle) * MathF.PI / 180;
            var span = Math.Max(2, MathF.Sqrt(bounds.Width * bounds.Width + bounds.Height * bounds.Height));
            float scale = Math.Min((area.Width - 40) / span, (area.Height - 95) / span);
            if (scale <= 0) return;
            var vt = new PcbViewTransform { Scale = scale, OffsetX = area.Width / 2f - (bounds.Left + bounds.Width / 2) * scale,
                OffsetY = area.Height / 2f - (bounds.Top + bounds.Height / 2) * scale };
            var state = g.Save();
            g.TranslateTransform(area.Width / 2f, area.Height / 2f);
            if ((side.SelectedIndex == 1) != (footprint.Layer == PcbLayer.BCu)) g.ScaleTransform(-1, 1);
            g.RotateTransform(-turn * 180 / MathF.PI);
            g.TranslateTransform(-area.Width / 2f, -area.Height / 2f);
            footprint.Draw(g, vt, PcbLayerInfo.VisibleByDefault);
            g.Restore(state);
            g.DrawString($"패드 {footprint.Pads.Count}개", Theme.FontSmall, title,
                new PointF(area.Width / 2f, area.Height - 30), format);
        }, angle, side);

        return () =>
        {
            if (!fields.EndEdit() || !models.EndEdit()) return "편집 중인 칸의 값을 확인하세요.";
            try
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var newFields = new List<FootprintFieldEdit>();
                foreach (DataGridViewRow row in fields.Rows)
                {
                    var name = Cell(row, 0).Trim();
                    if (name.Length == 0 || name.Equals("Footprint", StringComparison.OrdinalIgnoreCase) || !names.Add(name))
                        return "필드 이름이 비어 있거나 중복됩니다.";
                    if (row.Cells[6].Value is not LayerOption layer) return $"{name}의 레이어를 선택하세요.";
                    newFields.Add(new((string?)row.Tag ?? "", name, Cell(row, 1), row.Cells[2].Value is true,
                        ReadNumber(row, 3, .001f), ReadNumber(row, 4, .001f), ReadNumber(row, 5, 0), layer.Layer));
                }
                if (!ValidReference(board, footprint, newFields.First(field => field.Name == "Reference").Value.Trim()))
                    return "참조 번호가 비어 있거나 중복됩니다.";
                int referenceIndex = newFields.FindIndex(field => field.Name == "Reference");
                newFields[referenceIndex] = newFields[referenceIndex] with { Value = newFields[referenceIndex].Value.Trim() };
                var newModels = new List<FootprintModelEdit>();
                foreach (DataGridViewRow row in models.Rows)
                {
                    string path = Cell(row, 0).Trim();
                    if (path.Length == 0) return "3D 모델 경로를 입력하세요.";
                    newModels.Add(new(row.Tag is int index ? index : -1, path, row.Cells[1].Value is true,
                        ReadNumber(row, 2), ReadNumber(row, 3), ReadNumber(row, 4),
                        ReadNumber(row, 5, .00001f), ReadNumber(row, 6, .00001f), ReadNumber(row, 7, .00001f),
                        ReadNumber(row, 8), ReadNumber(row, 9), ReadNumber(row, 10)));
                }
                var next = new FootprintNativeEdit(newFields, newModels, PcbFileIo.ValidateEmbedded(embedded.Text),
                    connectionCodes[connection.SelectedIndex], OptionalValue(thermalGap), OptionalValue(thermalWidth));
                PcbFileIo.ApplyFootprintEditor(footprint, next, Position(position), Value(angle),
                    side.SelectedIndex == 1 ? PcbLayer.BCu : PcbLayer.FCu);
                footprint.Clearance = OptionalValue(clearance);
                footprint.MaskMargin = OptionalValue(mask);
                footprint.PasteMargin = OptionalValue(paste);
                footprint.PasteRatio = OptionalValue(ratio) / 100;
                footprint.Locked = locked.Checked;
                footprint.ComponentType = typeCodes[type.SelectedIndex];
                footprint.BoardOnly = boardOnly.Checked;
                footprint.ExcludePosition = excludePosition.Checked;
                footprint.ExcludeBom = excludeBom.Checked;
                footprint.DoNotPopulate = dnp.Checked;
                return null;
            }
            catch (Exception error) when (error is FormatException or InvalidDataException)
            { return error.Message; }
        };
    }

    private static bool IsStandard(string name) => name is "Reference" or "Value" or "Datasheet" or "Description";

    private static TableLayoutPanel FootprintGroup(TableLayoutPanel parent, string title, int column)
    {
        var group = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8) };
        var content = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
            ColumnCount = 2, GrowStyle = TableLayoutPanelGrowStyle.AddRows };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        group.Controls.Add(content);
        parent.Controls.Add(group, column, 0);
        return content;
    }

    private DataGridView FootprintTable(string label, int height)
    {
        var grid = new DataGridView { AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, BackgroundColor = Theme.BgPrimary };
        Span(label, grid, height);
        return grid;
    }

    private void TableActions(DataGridView table, Func<int> add, Func<DataGridViewRow, bool> delete,
        (string Label, Action Click)? extra = null)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var addButton = new Button { Text = "추가", AutoSize = true };
        var deleteButton = new Button { Text = "삭제", AutoSize = true };
        addButton.Click += (_, _) =>
        {
            if (!table.EndEdit()) return;
            int index = add();
            table.CurrentCell = table.Rows[index].Cells[0];
            table.Focus();
        };
        deleteButton.Click += (_, _) =>
        {
            if (table.CurrentRow is { } row && delete(row) && table.EndEdit()) table.Rows.Remove(row);
        };
        panel.Controls.AddRange([addButton, deleteButton]);
        if (extra is { } option)
        {
            var button = new Button { Text = option.Label, AutoSize = true };
            button.Click += (_, _) => option.Click();
            panel.Controls.Add(button);
        }
        Span("", panel, 33);
    }

    private void Span(string label, Control item, int height)
    {
        int row = _fields.RowCount++;
        _fields.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        item.Dock = DockStyle.Fill;
        item.AccessibleName = label;
        _fields.Controls.Add(item, 0, row);
        _fields.SetColumnSpan(item, 2);
    }

    private static string Cell(DataGridViewRow row, int index) => Convert.ToString(row.Cells[index].Value, CultureInfo.CurrentCulture) ?? "";

    private static float ReadNumber(DataGridViewRow row, int index, float minimum = float.NegativeInfinity)
    {
        string text = Cell(row, index);
        if ((!float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out float value) &&
             !float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) ||
            !float.IsFinite(value) || value < minimum)
            throw new InvalidDataException($"{row.DataGridView!.Columns[index].HeaderText} 값을 확인하세요.");
        return value;
    }
}
