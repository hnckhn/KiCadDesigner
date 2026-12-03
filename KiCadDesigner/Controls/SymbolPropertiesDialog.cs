using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner.Controls;

internal sealed class SymbolPropertiesDialog : ThemedDialog
{
    private static readonly string[] Standard = ["Reference", "Value", "Footprint", "Datasheet", "Description"];
    private static readonly string[] Korean = ["참조", "값", "풋프린트", "데이터 시트", "설명"];
    private readonly Func<string, PcbFootprint?>? _lookup;
    private readonly SchSheet _sheet;
    private readonly DataGridView _fields = Grid();
    private readonly DataGridView _pins = Grid();
    private readonly ComboBox _unit = Choice();
    private readonly ComboBox _body = Choice();
    private readonly Label _link = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _fpName = new() { Dock = DockStyle.Top, Height = 29, AutoEllipsis = true };
    private readonly Panel _symbolPreview = new() { Dock = DockStyle.Fill, BackColor = Theme.BgPrimary };
    private readonly Panel _footprintPreview = new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(29, 42, 57) };
    private readonly TextBox _embedded = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false };
    private bool _syncing;
    private PcbFootprint? _footprint;
    internal SchComponent Draft { get; }

    internal SymbolPropertiesDialog(SchComponent component, Func<string, PcbFootprint?>? lookup, Action<bool>? editGraphics, SchSheet? sheet = null)
    {
        _lookup = lookup;
        _sheet = sheet ?? new SchSheet();
        Draft = new SchComponent
        {
            LibId = component.LibId, At = component.At, Angle = component.Angle, MirrorX = component.MirrorX,
            MirrorY = component.MirrorY, Def = component.Def, Unit = component.Unit, BodyStyle = component.BodyStyle,
            InBom = component.InBom, OnBoard = component.OnBoard, DoNotPopulate = component.DoNotPopulate,
            ExcludeSimulation = component.ExcludeSimulation, ExcludePositionFiles = component.ExcludePositionFiles,
            ShowPinNames = component.ShowPinNames, ShowPinNumbers = component.ShowPinNumbers
        };
        Draft.Fields.Clear();
        foreach (var entry in component.Fields.Values) Draft.Fields.Add(entry.Name, entry with { });
        Draft.ExtraProperties.AddRange(component.ExtraProperties);
        foreach (var pin in component.PinFunctions) Draft.PinFunctions.Add(pin.Key, pin.Value);
        _embedded.Text = string.Join(Environment.NewLine, Draft.ExtraProperties.Where(text => text.StartsWith("(embedded_files", StringComparison.Ordinal)));
        Text = "심볼 속성";
        ClientSize = new(1200, 680);
        MinimumSize = new(930, 575);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.BgSecondary;
        ForeColor = Theme.TextPrimary;
        Font = Theme.FontNormal;
        ShowInTaskbar = false;
        using (var image = SchematicMenuIcons.Create("add_component", "schematic"))
        {
            // The same symbol icon is also used for the library actions inside the dialog.
            var iconHandle = image.GetHicon();
            try { using var temporary = Icon.FromHandle(iconHandle); Icon = (Icon)temporary.Clone(); }
            finally { DestroyIcon(iconHandle); }
        }

        var tabs = new ThemedTabControl { Dock = DockStyle.Fill };
        var general = new TabPage("일반") { BackColor = Theme.BgSecondary };
        var pins = new TabPage("핀 기능");
        var files = new TabPage("내장 파일");
        tabs.TabPages.AddRange([general, pins, files]);
        pins.Controls.Add(_pins);
        files.Controls.Add(_embedded);
        files.Controls.Add(new Label { Text = "심볼에 저장된 KiCad 내장 파일 데이터", Dock = DockStyle.Top, Height = 30 });
        BuildFields();
        _pins.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "핀 번호", ReadOnly = true });
        _pins.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "핀 이름", ReadOnly = true });
        _pins.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "핀 기능" });

        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 73));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 27));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var fieldGroup = new GroupBox { Text = "필드", Dock = DockStyle.Fill, Padding = new(8) };
        fieldGroup.Controls.Add(_fields);
        var fieldButtons = Buttons();
        Add(fieldButtons, "+", () => AddField(), "add_library", "file");
        Add(fieldButtons, "↑", () => MoveField(-1));
        Add(fieldButtons, "↓", () => MoveField(1));
        Add(fieldButtons, "삭제", DeleteField, "delete_cursor", "delete");
        Add(fieldButtons, "서식…", EditField);
        Add(fieldButtons, "풋프린트 선택…", ChooseFootprint, "icon_footprint_browser", "footprint");
        fieldGroup.Controls.Add(fieldButtons);
        split.Controls.Add(fieldGroup, 0, 0);
        var preview = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        preview.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        preview.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        var symbolBox = new GroupBox { Text = "심볼 미리보기", Dock = DockStyle.Fill };
        var footprintBox = new GroupBox { Text = "연결된 풋프린트", Dock = DockStyle.Fill };
        symbolBox.Controls.Add(_symbolPreview);
        footprintBox.Controls.Add(_footprintPreview);
        footprintBox.Controls.Add(_fpName);
        preview.Controls.Add(symbolBox, 0, 0);
        preview.Controls.Add(footprintBox, 0, 1);
        split.Controls.Add(preview, 1, 0);
        general.Controls.Add(split);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 174, ColumnCount = 3, Padding = new(4) };
        foreach (float width in new[] { 35f, 30f, 35f }) bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
        var placement = Group("일반");
        Row(placement, "유닛", _unit);
        Row(placement, "바디 스타일", _body);
        var angle = Choice();
        angle.DropDownStyle = ComboBoxStyle.DropDown;
        angle.Items.AddRange(["0", "90", "180", "270"]);
        angle.Text = Draft.Angle.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Row(placement, "각도", angle);
        var mirror = Choice();
        mirror.Items.AddRange(["반전되지 않음", "X 반전", "Y 반전", "X 및 Y 반전"]);
        mirror.SelectedIndex = (Draft.MirrorX ? 1 : 0) + (Draft.MirrorY ? 2 : 0);
        Row(placement, "반전", mirror);
        var pinOptions = new FlowLayoutPanel { AutoSize = true };
        var numbers = Check(pinOptions, "핀 번호 표시", Draft.ShowPinNumbers ?? Draft.Def?.ShowPinNumbers ?? false);
        var names = Check(pinOptions, "핀 이름 표시", Draft.ShowPinNames ?? Draft.Def?.ShowPinNames ?? false);
        placement.Controls.Add(pinOptions);
        var attributes = Group("속성");
        var noSim = Check(attributes, "시뮬레이션에서 제외", Draft.ExcludeSimulation);
        var noBom = Check(attributes, "BOM에서 제외", !Draft.InBom);
        var noBoard = Check(attributes, "기판에서 제외", !Draft.OnBoard);
        var noPosition = Check(attributes, "부품 배치 파일에서 제외", Draft.ExcludePositionFiles);
        var dnp = Check(attributes, "부착하지 않음", Draft.DoNotPopulate);
        var library = Group("라이브러리");
        Add(library, "라이브러리에서 심볼 업데이트…", UpdateFromLibrary, "refresh", "redo");
        Add(library, "심볼 변경…", ChangeSymbol, "new_component", "schematic");
        Add(library, "회로도 심볼 그래픽 편집…", () => OpenGraphics(false), "add_component", "schematic").Enabled = editGraphics != null;
        Add(library, "라이브러리 심볼 편집…", () => OpenGraphics(true), "library", "file").Enabled = editGraphics != null;
        void OpenGraphics(bool fromLibrary)
        {
            if (editGraphics == null) return;
            DialogResult = DialogResult.Cancel;
            editGraphics(fromLibrary);
        }
        bottom.Controls.Add(placement.Parent!, 0, 0);
        bottom.Controls.Add(attributes.Parent!, 1, 0);
        bottom.Controls.Add(library.Parent!, 2, 0);
        general.Controls.Add(bottom);

        var actionBar = new Panel { Dock = DockStyle.Bottom, Height = 47, Padding = new(8) };
        var actions = Buttons();
        actions.Dock = DockStyle.Right;
        actions.AutoSize = true;
        Add(actions, "시뮬레이션 모델 속성…", EditSimulationFields, "simulator", "curve");
        var ok = Add(actions, "확인", Commit);
        var cancel = Add(actions, "취소", () => DialogResult = DialogResult.Cancel);
        cancel.DialogResult = DialogResult.Cancel;
        actionBar.Controls.Add(_link);
        actionBar.Controls.Add(actions);
        Controls.Add(tabs);
        Controls.Add(actionBar);
        AcceptButton = ok;
        CancelButton = cancel;

        _unit.SelectedIndexChanged += (_, _) => ChangeVariant();
        _body.SelectedIndexChanged += (_, _) => ChangeVariant();
        numbers.CheckedChanged += (_, _) => { Draft.ShowPinNumbers = numbers.Checked; _symbolPreview.Invalidate(); };
        names.CheckedChanged += (_, _) => { Draft.ShowPinNames = names.Checked; _symbolPreview.Invalidate(); };
        _symbolPreview.Paint += (_, e) => DrawSymbol(e.Graphics);
        _footprintPreview.Paint += (_, e) => DrawFootprint(e.Graphics);
        _symbolPreview.Resize += (_, _) => _symbolPreview.Invalidate();
        _footprintPreview.Resize += (_, _) => _footprintPreview.Invalidate();
        RefreshFields();
        RefreshVariants();

        void Commit()
        {
            CommitFields();
            CommitPins();
            if (!float.TryParse(angle.Text, out var degrees) || !float.IsFinite(degrees) || degrees % 90 != 0)
            {
                MessageBox.Show(this, "각도는 90° 단위로 입력하세요.", Text);
                return;
            }
            try
            {
                var block = PcbFileIo.ValidateEmbedded(_embedded.Text);
                Draft.ExtraProperties.RemoveAll(line => line.StartsWith("(embedded_files", StringComparison.Ordinal));
                if (block != null) Draft.ExtraProperties.Add(block);
            }
            catch (InvalidDataException error)
            {
                MessageBox.Show(this, error.Message, Text);
                tabs.SelectedTab = files;
                return;
            }
            Draft.Angle = (degrees % 360 + 360) % 360;
            Draft.MirrorX = (mirror.SelectedIndex & 1) != 0;
            Draft.MirrorY = (mirror.SelectedIndex & 2) != 0;
            Draft.ExcludeSimulation = noSim.Checked;
            Draft.ExcludePositionFiles = noPosition.Checked;
            Draft.InBom = !noBom.Checked;
            Draft.OnBoard = !noBoard.Checked;
            Draft.DoNotPopulate = dnp.Checked;
            DialogResult = DialogResult.OK;
        }
    }

    private void BuildFields()
    {
        _fields.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "이름", ReadOnly = true, FillWeight = 34 });
        _fields.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "값", FillWeight = 53 });
        _fields.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "표시", FillWeight = 9 });
        _fields.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "이름 표시", FillWeight = 14 });
        _fields.Columns.Add(Alignment("H 정렬", ["left", "center", "right"]));
        _fields.Columns.Add(Alignment("V 정렬", ["top", "center", "bottom"]));
        _fields.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "이탤릭체", FillWeight = 13 });
        _fields.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "굵게", FillWeight = 9 });
        _fields.CurrentCellDirtyStateChanged += (_, _) => { if (_fields.IsCurrentCellDirty) _fields.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        _fields.CellValueChanged += (_, e) =>
        {
            if (_syncing || e.RowIndex < 0) return;
            ApplyRow(_fields.Rows[e.RowIndex]);
            if (_fields.Rows[e.RowIndex].Tag as string == "Footprint") RefreshFootprint();
        };
        _fields.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex == 0) EditField(); };

        static DataGridViewComboBoxColumn Alignment(string caption, string[] values)
        {
            var column = new DataGridViewComboBoxColumn { HeaderText = caption, FillWeight = 14,
                DisplayMember = nameof(Align.Name), ValueMember = nameof(Align.Value) };
            column.DataSource = values.Select(value => new Align(value, value switch
            { "left" => "좌", "right" => "우", "top" => "상", "bottom" => "하", _ => "중" })).ToArray();
            return column;
        }
    }

    private sealed record Align(string Value, string Name);
    private void CommitFields() { _fields.EndEdit(); foreach (DataGridViewRow row in _fields.Rows) ApplyRow(row); }

    private void ApplyRow(DataGridViewRow row)
    {
        if (row.Tag is not string key || !Draft.Fields.TryGetValue(key, out var field)) return;
        field.Value = Convert.ToString(row.Cells[1].Value) ?? "";
        field.Hidden = row.Cells[2].Value is not true;
        field.ShowName = row.Cells[3].Value is true;
        field.Horizontal = row.Cells[4].Value as string ?? "center";
        field.Vertical = row.Cells[5].Value as string ?? "center";
        field.Italic = row.Cells[6].Value is true;
        field.Bold = row.Cells[7].Value is true;
    }

    private void RefreshFields(string? selected = null)
    {
        _syncing = true;
        _fields.Rows.Clear();
        foreach (var field in Draft.Fields.Values)
        {
            int standard = Array.IndexOf(Standard, field.Name);
            var row = _fields.Rows[_fields.Rows.Add(standard >= 0 ? Korean[standard] : field.Name, field.Value,
                !field.Hidden, field.ShowName, field.Horizontal, field.Vertical, field.Italic, field.Bold)];
            row.Tag = field.Name;
            if (field.Name == selected) _fields.CurrentCell = row.Cells[1];
        }
        _syncing = false;
        RefreshFootprint();
    }

    private void EditField()
    {
        CommitFields();
        if (_fields.CurrentRow?.Tag is not string name ||
            SymbolEditors.EditField(this, Draft, Draft.Fields[name]) is not { } edited) return;
        Draft.Fields[name] = edited;
        RefreshFields(name);
    }

    private void AddField()
    {
        CommitFields();
        using var dialog = new InputDialog("새 필드 이름");
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string name = dialog.InputText.Trim();
        if (name.Length == 0 || Draft.Fields.ContainsKey(name)) return;
        Draft.Fields.Add(name, new SchField(name));
        RefreshFields(name);
    }

    private void MoveField(int step)
    {
        CommitFields();
        if (_fields.CurrentRow?.Tag is not string name) return;
        var rows = Draft.Fields.Values.ToList();
        int from = rows.FindIndex(row => row.Name == name), to = from + step;
        if (from < Standard.Length || to < Standard.Length || to >= rows.Count) return;
        (rows[from], rows[to]) = (rows[to], rows[from]);
        Draft.Fields.Clear();
        foreach (var field in rows) Draft.Fields.Add(field.Name, field);
        RefreshFields(name);
    }

    private void DeleteField()
    {
        CommitFields();
        if (_fields.CurrentRow?.Tag is string name && !Standard.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            Draft.Fields.Remove(name);
            RefreshFields();
        }
    }

    private void ChooseFootprint()
    {
        CommitFields();
        using var picker = new PcbFootprintChooser();
        if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedFootprint is not { } footprint) return;
        Draft.Footprint = footprint.LibId;
        RefreshFields("Footprint");
    }

    private void RefreshFootprint()
    {
        string id = Draft.Footprint.Trim();
        try { _footprint = id.Length == 0 ? null : _lookup?.Invoke(id) ?? PcbFootprintLibrary.FindForSchematic(id); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        { _footprint = null; }
        _fpName.Text = id.Length == 0 ? "할당된 풋프린트 없음" : _footprint == null ? $"풋프린트를 찾을 수 없음 · {id}" : id;
        _footprintPreview.Invalidate();
    }

    private void DrawSymbol(Graphics g)
    {
        if (Draft.Def is not { } symbol || _symbolPreview.Width < 20 || _symbolPreview.Height < 20) return;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var (scale, x, y) = CanvasSelection.Fit(_symbolPreview.ClientSize, symbol.GetDrawingBounds());
        var state = g.Save();
        g.TranslateTransform(x, y);
        g.ScaleTransform(scale, scale);
        SchComponent.DrawSymbolDef(g, symbol, Draft.ShowPinNames, Draft.ShowPinNumbers, pinFunctions: Draft.PinFunctions);
        g.Restore(state);
    }

    private void DrawFootprint(Graphics g)
    {
        if (_footprint is not { } fp || _footprintPreview.Width < 20 || _footprintPreview.Height < 20) return;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var (scale, x, y) = CanvasSelection.Fit(_footprintPreview.ClientSize, fp.BoundingBox);
        var view = new PcbViewTransform { Scale = scale, OffsetX = x, OffsetY = y, ActiveLayer = fp.Layer };
        fp.Draw(g, view, PcbLayerInfo.VisibleByDefault);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        foreach (var pad in fp.Pads)
            if (Math.Min(pad.Size.Width, pad.Size.Height) * scale >= 8)
                g.DrawString(pad.Number, Theme.FontSmall, Brushes.WhiteSmoke, view.ToScreen(fp.PadPosition(pad)), format);
    }

    private void RefreshVariants()
    {
        _syncing = true;
        _unit.Items.Clear();
        _unit.Items.AddRange(Enumerable.Range(1, Math.Max(Draft.Unit, Draft.Def?.UnitCount ?? 1)).Cast<object>().ToArray());
        _unit.SelectedItem = Draft.Unit;
        _unit.Enabled = _unit.Items.Count > 1;
        _body.Items.Clear();
        _body.Items.AddRange(SchFileIo.SymbolBodyStyles(Draft.Def).Append(Draft.BodyStyle).Distinct().Order().Cast<object>().ToArray());
        _body.SelectedItem = Draft.BodyStyle;
        _body.Enabled = _body.Items.Count > 1;
        _syncing = false;
        _link.Text = $"라이브러리 링크  {Draft.LibId}";
        RefreshPins();
    }

    private void ChangeVariant()
    {
        if (_syncing || _unit.SelectedItem is not int unit || _body.SelectedItem is not int style) return;
        CommitPins();
        Draft.Unit = unit;
        Draft.BodyStyle = style;
        Draft.Def = SchFileIo.ResolveSymbolVariant(Draft.Def, unit, style) ?? SchSymbolLibrary.Get(Draft.LibId, unit) ?? Draft.Def;
        RefreshPins();
    }

    private void RefreshPins()
    {
        _pins.Rows.Clear();
        foreach (var pin in Draft.Def?.Pins.DistinctBy(pin => pin.Number) ?? [])
        {
            var row = _pins.Rows[_pins.Rows.Add(pin.Number, pin.Name)];
            var cell = (DataGridViewComboBoxCell)row.Cells[2];
            var current = Draft.PinFunctions.GetValueOrDefault(pin.Number, "기본");
            cell.Items.AddRange(pin.AlternateFunctions.Prepend("기본").Append(current).Distinct().Cast<object>().ToArray());
            cell.Value = current;
        }
        _symbolPreview.Invalidate();
    }

    private void CommitPins()
    {
        _pins.EndEdit();
        foreach (DataGridViewRow row in _pins.Rows)
        {
            if (row.Cells[0].Value is not string number) continue;
            if (row.Cells[2].Value is string function && function != "기본") Draft.PinFunctions[number] = function;
            else Draft.PinFunctions.Remove(number);
        }
    }

    private void EditSimulationFields()
    {
        CommitFields();
        string[] keys = ["Sim.Device", "Sim.Type", "Sim.Library", "Sim.Name", "Sim.Params", "Sim.Pins"];
        using var dialog = new ThemedDialog { Text = "시뮬레이션 모델 속성", ClientSize = new Size(540, 280),
            StartPosition = FormStartPosition.CenterParent };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(8) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var inputs = keys.Select(key => new TextBox { Dock = DockStyle.Fill,
            Text = Draft.Fields.GetValueOrDefault(key)?.Value ?? "" }).ToArray();
        for (int i = 0; i < keys.Length; i++)
        {
            table.Controls.Add(new Label { Text = keys[i], AutoSize = true }, 0, i);
            table.Controls.Add(inputs[i], 1, i);
        }
        var apply = new Button { Text = "적용", Dock = DockStyle.Bottom, Height = 34, DialogResult = DialogResult.OK };
        dialog.Controls.Add(table);
        dialog.Controls.Add(apply);
        dialog.AcceptButton = apply;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        for (int i = 0; i < keys.Length; i++)
        {
            if (Draft.Fields.TryGetValue(keys[i], out var field)) field.Value = inputs[i].Text;
            else if (inputs[i].Text.Length != 0) Draft.Fields.Add(keys[i], new SchField(keys[i]) { Value = inputs[i].Text, Hidden = true });
        }
        RefreshFields();
    }

    private void UpdateFromLibrary()
    {
        if (SchSymbolLibrary.Get(Draft.LibId, Draft.Unit) is not { } symbol)
        {
            MessageBox.Show(this, "같은 심볼을 등록된 라이브러리에서 찾을 수 없습니다.", Text);
            return;
        }
        CommitPins();
        Draft.Def = SchFileIo.ResolveSymbolVariant(symbol, Draft.Unit, Draft.BodyStyle) ?? symbol;
        RefreshVariants();
    }

    private void ChangeSymbol()
    {
        if (SchematicSymbolChooser.Choose(this, false, _sheet, _lookup) is not { } choice) return;
        CommitFields();
        var symbol = choice.Symbol;
        Draft.LibId = symbol.LibId;
        Draft.Def = symbol;
        Draft.Unit = symbol.Unit;
        Draft.BodyStyle = 1;
        Draft.PinFunctions.Clear();
        RefreshVariants();
    }

    private static DataGridView Grid() => new()
    {
        Dock = DockStyle.Fill, RowHeadersVisible = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        MultiSelect = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Theme.BgPrimary,
        DefaultCellStyle = new DataGridViewCellStyle { BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary },
        EditMode = DataGridViewEditMode.EditOnEnter
    };

    private static ComboBox Choice() => new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList };
    private static FlowLayoutPanel Buttons() => new() { Dock = DockStyle.Bottom, Height = 37, WrapContents = false };
    private static FlowLayoutPanel Group(string title)
    {
        var box = new GroupBox { Text = title, Dock = DockStyle.Fill };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        box.Controls.Add(flow);
        return flow;
    }
    private static void Row(Control parent, string caption, Control value)
    {
        var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        flow.Controls.Add(new Label { Text = caption, Width = 94, Height = 24, TextAlign = ContentAlignment.MiddleLeft });
        flow.Controls.Add(value);
        parent.Controls.Add(flow);
    }
    private static CheckBox Check(Control parent, string caption, bool value)
    {
        var check = new CheckBox { Text = caption, Checked = value, AutoSize = true, Margin = new Padding(4, 2, 4, 2) };
        parent.Controls.Add(check);
        return check;
    }
    private static Button Add(Control parent, string caption, Action click, string? icon = null, string fallback = "file")
    {
        var button = new Button { Text = caption, AutoSize = true, MinimumSize = new Size(34, 26) };
        if (icon != null)
        {
            var image = SchematicMenuIcons.Create(icon, fallback);
            button.Image = image;
            button.TextImageRelation = TextImageRelation.ImageBeforeText;
            button.Disposed += (_, _) => image.Dispose();
        }
        button.Click += (_, _) => click();
        parent.Controls.Add(button);
        return button;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
