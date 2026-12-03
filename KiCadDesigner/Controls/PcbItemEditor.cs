using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed partial class PcbItemEditor : ThemedDialog
{
    private readonly ThemedTabControl _tabs = new() { Dock = DockStyle.Fill };
    private TableLayoutPanel _fields = null!;
    private Func<string?>? _apply;

    private PcbItemEditor(string title)
    {
        Text = title;
        ClientSize = new(590, 540);
        MinimumSize = new(480, 360);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        BackColor = Theme.BgSecondary;
        ForeColor = Theme.TextPrimary;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44,
            FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8, 5, 8, 3) };
        var ok = new Button { Text = "확인", AutoSize = true };
        var cancel = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) =>
        {
            ValidateChildren();
            if (_apply?.Invoke() is { } error)
                MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else DialogResult = DialogResult.OK;
        };
        buttons.Controls.AddRange([cancel, ok]);
        Controls.Add(_tabs);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        Tab("일반");
    }

    public static bool Edit(IWin32Window owner, PcbBoard board, PcbItem item, PcbFootprint? footprint,
        PadType? padType = null, PadShape? padShape = null)
    {
        string? title = item switch
        {
            PcbFootprint => "풋프린트 속성",
            PcbTrack or PcbVia => "배선과 비아 속성",
            PcbPad => "패드 속성",
            PcbText { FootprintField: "reference" } => "풋프린트 참조 속성",
            PcbText { FootprintField: "value" } => "풋프린트 값 속성",
            PcbText => "텍스트 속성",
            PcbZone { IsCopperZone: true } => "구리 영역 속성",
            _ => null
        };
        if (title == null) return false;
        using var dialog = new PcbItemEditor(title);
        if (item is PcbZone) dialog.ClientSize = new(650, 550);
        if (item is PcbFootprint) dialog.ClientSize = new(1180, 750);
        if (item is PcbVia or PcbPad or PcbTrack) dialog.ClientSize = new(880, 655);
        dialog._apply = item switch
        {
            PcbFootprint fp => dialog.Footprint(board, fp),
            PcbTrack track => dialog.Track(board, track),
            PcbVia via => dialog.Via(board, via),
            PcbPad pad => dialog.Pad(board, pad, footprint!, padType, padShape),
            PcbText text => dialog.PcbTextFields(board, text, footprint),
            PcbZone zone => dialog.Zone(board, zone),
            _ => null
        };
        return dialog.ShowDialog(owner) == DialogResult.OK;
    }

    private void Tab(string name)
    {
        var page = new TabPage(name) { BackColor = Theme.BgSecondary, AutoScroll = true };
        _fields = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2,
            Padding = new Padding(12), GrowStyle = TableLayoutPanelGrowStyle.AddRows };
        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 156));
        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.Controls.Add(_fields);
        _tabs.TabPages.Add(page);
    }

    private T Add<T>(string title, T control, int height = 32) where T : Control
    {
        int row = _fields.RowCount++;
        _fields.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        _fields.Controls.Add(new Label { Text = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
        control.Dock = DockStyle.Fill;
        control.AccessibleName = title;
        _fields.Controls.Add(control, 1, row);
        return control;
    }

    private TextBox TextInput(string label, string value, bool multiline = false, bool readOnly = false) =>
        Add(label, new TextBox { Text = value.ReplaceLineEndings(Environment.NewLine), Multiline = multiline,
            AcceptsReturn = multiline, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None, ReadOnly = readOnly },
            multiline ? 98 : 32);

    private NumericUpDown Number(string label, float value, decimal min = -10000, decimal max = 10000) =>
        Add(label, new NumericUpDown { DecimalPlaces = 5, Minimum = min, Maximum = max, Increment = 0.05m,
            Value = Math.Clamp(float.IsFinite(value) ? (decimal)value : 0, min, max) });

    private (CheckBox Override, NumericUpDown Number) OptionalNumber(string label, float? value)
    {
        var row = new FlowLayoutPanel { WrapContents = false, Margin = Padding.Empty };
        var use = new CheckBox { Text = "재정의", Checked = value.HasValue, AutoSize = true };
        var number = new NumericUpDown { DecimalPlaces = 5, Minimum = -10000, Maximum = 10000,
            Increment = 0.05m, Value = Math.Clamp((decimal)(value ?? 0), -10000, 10000), Width = 128, Enabled = use.Checked };
        use.CheckedChanged += (_, _) => number.Enabled = use.Checked;
        row.Controls.AddRange([use, number]);
        Add(label, row);
        return (use, number);
    }

    private static float? OptionalValue((CheckBox Override, NumericUpDown Number) field) =>
        field.Override.Checked ? (float)field.Number.Value : null;

    private CheckBox Toggle(string label, bool value) => Add(label, new CheckBox { Checked = value });

    private ComboBox Options<T>(string label, IEnumerable<T> items, T selected, bool editable = false)
    {
        var input = Add(label, new ComboBox
        {
            DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList
        });
        input.Items.AddRange(items.Cast<object>().ToArray());
        input.SelectedItem = selected;
        if (editable) input.Text = selected?.ToString() ?? "";
        return input;
    }

    private sealed record LayerOption(PcbLayer Layer)
    {
        public override string ToString() => PcbLayerInfo.Name(Layer);
    }

    private ComboBox Layer(string label, IEnumerable<PcbLayer> layers, PcbLayer current) =>
        Options(label, layers.Append(current).Distinct().Select(layer => new LayerOption(layer)), new LayerOption(current));

    private static PcbLayer LayerValue(ComboBox field) => ((LayerOption)field.SelectedItem!).Layer;
    private static float Value(NumericUpDown field) => (float)field.Value;
    private ComboBox Net(PcbBoard board, string current) => Options("넷", board.AllItems().SelectMany(item => item switch
    {
        PcbTrack track => [track.Net],
        PcbVia via => [via.Net],
        PcbZone zone => [zone.Net],
        PcbFootprint fp => fp.Pads.Select(pad => pad.Net),
        _ => Enumerable.Empty<string>()
    }).Append("").Append(current).Distinct().OrderBy(value => value), current, editable: true);

    private (NumericUpDown X, NumericUpDown Y) Point(string label, PcbPoint initial) =>
        (Number($"{label} X (mm)", initial.X), Number($"{label} Y (mm)", initial.Y));
    private static PcbPoint Position((NumericUpDown X, NumericUpDown Y) fields) => new(Value(fields.X), Value(fields.Y));

    private static bool ValidReference(PcbBoard board, PcbFootprint footprint, string reference) =>
        reference.Length > 0 && (reference == footprint.Reference || !board.Footprints.Any(other =>
            other != footprint && other.Reference.Equals(reference, StringComparison.OrdinalIgnoreCase)));

    private void AddLivePreview(Action<Graphics, Rectangle> draw, params Control[] fields)
    {
        var panel = new PcbSizePreviewPanel { Dock = DockStyle.Right, Width = 278, BackColor = Color.FromArgb(18, 30, 46) };
        panel.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            draw(e.Graphics, panel.ClientRectangle);
        };
        foreach (var field in fields)
        {
            if (field is NumericUpDown numeric) numeric.ValueChanged += (_, _) => panel.Invalidate();
            if (field is ComboBox combo) combo.SelectedIndexChanged += (_, _) => panel.Invalidate();
            if (field is TextBox text) text.TextChanged += (_, _) => panel.Invalidate();
            if (field is CheckBox check) check.CheckedChanged += (_, _) => panel.Invalidate();
        }
        Controls.Add(panel);
        Controls.SetChildIndex(panel, 1);
    }

    private static void DrawSection(Graphics graphics, Rectangle area, string title, Color ink,
        float width, float height, float drillWidth, float drillHeight, PadShape shape, float angle,
        string label, int span, bool closed)
    {
        using var text = new SolidBrush(Color.WhiteSmoke);
        using var axis = new Pen(Color.FromArgb(125, 156, 170));
        using var copper = new SolidBrush(ink);
        using var dark = new SolidBrush(Color.FromArgb(10, 21, 34));
        using var drill = new SolidBrush(Color.FromArgb(246, 231, 175));
        graphics.DrawString(title, Theme.FontSmall, text, 14, 14);
        int layerCount = Math.Clamp(span, 1, 8);
        float pitch = Math.Min(15, 100f / layerCount);
        float center = area.Width / 2f;
        if (layerCount > 1) graphics.FillRectangle(copper, center - 5, 49, 10, (layerCount - 1) * pitch);
        for (int i = 0; i < layerCount; i++) graphics.FillEllipse(copper, center - 34, 44 + i * pitch, 68, 12);
        float y = area.Height * .62f;
        graphics.DrawLine(axis, center - 103, y, center + 103, y);
        graphics.DrawLine(axis, center, y - 100, center, y + 100);
        float scale = 155 / Math.Max(.001f, Math.Max(width, height));
        var state = graphics.Save();
        graphics.TranslateTransform(center, y);
        graphics.RotateTransform(-angle);
        var rect = new RectangleF(-width * scale / 2, -height * scale / 2, width * scale, height * scale);
        if (shape is PadShape.Round or PadShape.Oval) graphics.FillEllipse(copper, rect);
        else graphics.FillRectangle(copper, rect);
        if (drillWidth > 0 && drillHeight > 0)
        {
            var hole = new RectangleF(-drillWidth * scale / 2, -drillHeight * scale / 2,
                drillWidth * scale, drillHeight * scale);
            graphics.FillEllipse(closed ? drill : dark, hole);
            using var rim = new Pen(drill.Color, 1.6f);
            graphics.DrawEllipse(rim, hole);
        }
        graphics.Restore(state);
        using var format = new StringFormat { Alignment = StringAlignment.Center };
        graphics.DrawString(label, Theme.FontSmall, text, new PointF(center, y + 104), format);
    }

    private Func<string?> Track(PcbBoard board, PcbTrack track)
    {
        var net = Net(board, track.Net);
        var locked = Toggle("잠금", track.Locked);
        var start = Point("시작", track.Start);
        var end = Point("끝", track.End);
        var layer = Layer("구리 레이어", board.CopperStack(), track.Layer);
        var width = Number("배선 폭 (mm)", track.Width, 0.0001m, 1000);
        var widths = PcbBoardSettings.PresetTrackWidths(board);
        var preset = Options("사전 정의된 배선 폭", widths
            .Select(value => $"{value:0.#####} mm").Prepend("직접 입력"), "직접 입력");
        preset.SelectedIndex = Array.FindIndex(widths, value => Math.Abs(value - track.Width) < .00005f) + 1;
        bool syncingWidth = false;
        width.ValueChanged += (_, _) =>
        {
            if (syncingWidth) return;
            syncingWidth = true;
            preset.SelectedIndex = Array.FindIndex(widths, value => Math.Abs(value - Value(width)) < .00005f) + 1;
            syncingWidth = false;
        };
        preset.SelectedIndexChanged += (_, _) =>
        {
            if (!syncingWidth && preset.SelectedIndex > 0)
                width.Value = Math.Clamp((decimal)widths[preset.SelectedIndex - 1], width.Minimum, width.Maximum);
        };
        var mask = Toggle("솔더 마스크 개구부", track.MaskOpening);
        var margin = OptionalNumber("마스크 확장 (mm)", track.MaskExpansion);
        void UpdateMask()
        {
            mask.Enabled = LayerValue(layer) is PcbLayer.FCu or PcbLayer.BCu;
            margin.Override.Enabled = mask.Enabled && mask.Checked;
            margin.Number.Enabled = margin.Override.Enabled && margin.Override.Checked;
        }
        mask.CheckedChanged += (_, _) => UpdateMask();
        layer.SelectedIndexChanged += (_, _) => UpdateMask();
        UpdateMask();
        AddLivePreview((g, area) =>
        {
            using var ink = new SolidBrush(Color.WhiteSmoke);
            g.DrawString("배선 미리보기", Theme.FontSmall, ink, 14, 14);
            var delta = Position(end) - Position(start);
            float length = delta.DistanceTo(default);
            float stroke = Value(width);
            float scale = 174 / Math.Max(.001f, length + stroke);
            var center = new PointF(area.Width / 2f, area.Height * .57f);
            using var pen = new Pen(PcbLayerInfo.Get(LayerValue(layer)), Math.Max(2, stroke * scale))
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round
            };
            g.DrawLine(pen, center.X - delta.X * scale / 2, center.Y - delta.Y * scale / 2,
                center.X + delta.X * scale / 2, center.Y + delta.Y * scale / 2);
            g.DrawString($"{net.Text}    {stroke:0.#####} mm", Theme.FontSmall, ink, 14, area.Height - 33);
        }, start.X, start.Y, end.X, end.Y, width, layer, net);
        return () =>
        {
            var targetStart = Position(start);
            var targetEnd = Position(end);
            if (Value(width) != track.Width && Value(width) < board.TrackRules.MinimumWidth)
                return "배선 폭이 기판에서 허용하는 최소 폭보다 작습니다.";
            if (targetStart.DistanceTo(targetEnd) < .001f && (targetStart != track.Start || targetEnd != track.End))
                return "시작점과 끝점 사이에 거리가 필요합니다.";
            var original = (track.Start, track.End, track.Mid, track.ArcVertices, track.Width, track.Layer, track.Net);
            if ((targetStart, targetEnd, Value(width), LayerValue(layer), net.Text.Trim()) !=
                (track.Start, track.End, track.Width, track.Layer, track.Net))
            {
                if (track.Mid is { } mid && (targetStart != track.Start || targetEnd != track.End))
                {
                    var before = track.End - track.Start;
                    var after = targetEnd - targetStart;
                    float length = before.X * before.X + before.Y * before.Y;
                    if (length < 1e-9f) return "호의 끝점이 같아 방향을 계산할 수 없습니다.";
                    float real = (after.X * before.X + after.Y * before.Y) / length;
                    float imaginary = (after.Y * before.X - after.X * before.Y) / length;
                    PcbPoint Transform(PcbPoint p)
                    {
                        var d = p - original.Start;
                        return targetStart + new PcbPoint(real * d.X - imaginary * d.Y, imaginary * d.X + real * d.Y);
                    }
                    track.Mid = Transform(mid);
                    track.ArcVertices = track.ArcVertices?.Select(Transform).ToArray();
                }
                track.Start = targetStart; track.End = targetEnd;
                track.Width = Value(width); track.Layer = LayerValue(layer); track.Net = net.Text.Trim();
                string? error = new PcbTrackDrag(board, track, track.Start, 0).ValidateWidth();
                if (error != null)
                {
                    (track.Start, track.End, track.Mid, track.ArcVertices, track.Width, track.Layer, track.Net) = original;
                    return error;
                }
            }
            track.Locked = locked.Checked;
            track.MaskOpening = mask.Enabled && mask.Checked;
            track.MaskExpansion = track.MaskOpening ? OptionalValue(margin) : null;
            return null;
        };
    }

    private Func<string?> Via(PcbBoard board, PcbVia via)
    {
        var net = Net(board, via.Net);
        var locked = Toggle("잠금", via.Locked);
        var at = Point("위치", via.At);
        var size = Number("비아 직경 (mm)", via.Size, 0.001m, 1000);
        var drill = Number("드릴 직경 (mm)", via.Drill, 0.001m, 1000);
        var from = Layer("시작 레이어", board.CopperStack(), via.LayerFrom);
        var to = Layer("끝 레이어", board.CopperStack(), via.LayerTo);
        string[] kinds = ["관통", "블라인드 / 매립", "마이크로"];
        var kind = Options("비아 형식", kinds, kinds[via.ViaKind == "blind" ? 1 : via.ViaKind == "micro" ? 2 : 0]);
        string[] tenting = ["보드 설정", "덮음", "개방"];
        var front = Options("전면 마스크", tenting, tenting[via.FrontTented == true ? 1 : via.FrontTented == false ? 2 : 0]);
        var back = Options("후면 마스크", tenting, tenting[via.BackTented == true ? 1 : via.BackTented == false ? 2 : 0]);
        var sizes = PcbBoardSettings.PresetVias(board);
        var preset = Options("사전 정의된 비아 크기", sizes.Select(v => $"Ø {v.Size:0.#####} / {v.Drill:0.#####} mm").Prepend("직접 입력"), "직접 입력");
        preset.SelectedIndex = Array.FindIndex(sizes, value => Math.Abs(value.Size - via.Size) < .00005f &&
            Math.Abs(value.Drill - via.Drill) < .00005f) + 1;
        bool syncingVia = false;
        void SyncViaPreset()
        {
            if (syncingVia) return;
            syncingVia = true;
            preset.SelectedIndex = Array.FindIndex(sizes, value => Math.Abs(value.Size - Value(size)) < .00005f &&
                Math.Abs(value.Drill - Value(drill)) < .00005f) + 1;
            syncingVia = false;
        }
        size.ValueChanged += (_, _) => SyncViaPreset();
        drill.ValueChanged += (_, _) => SyncViaPreset();
        preset.SelectedIndexChanged += (_, _) =>
        {
            if (syncingVia || preset.SelectedIndex < 1) return;
            var choice = sizes[preset.SelectedIndex - 1];
            syncingVia = true;
            size.Value = Math.Clamp((decimal)choice.Size, size.Minimum, size.Maximum);
            drill.Value = Math.Clamp((decimal)choice.Drill, drill.Minimum, drill.Maximum);
            syncingVia = false;
        };
        var copper = board.CopperStack().ToList();
        void ApplySpan()
        {
            bool through = kind.SelectedIndex == 0;
            from.Enabled = to.Enabled = !through;
            if (!through) return;
            from.SelectedItem = new LayerOption(copper[0]);
            to.SelectedItem = new LayerOption(copper[^1]);
        }
        kind.SelectedIndexChanged += (_, _) => ApplySpan();
        ApplySpan();
        Tab("홀 보호");
        string[] treatments = ["보드 설정", "예", "아니오"];
        var filling = Options("비아 메움", treatments, treatments[via.HoleTreatment.Filled == true ? 1 : via.HoleTreatment.Filled == false ? 2 : 0]);
        var capping = Options("비아 캡핑", treatments, treatments[via.HoleTreatment.Capped == true ? 1 : via.HoleTreatment.Capped == false ? 2 : 0]);
        bool? Treatment(ComboBox field) => field.SelectedIndex == 0 ? null : field.SelectedIndex == 1;
        var boardTreatment = PcbFileIo.ReadBoardViaHoleTreatment(board.NativeSetup);
        AddLivePreview((g, area) => DrawSection(g, area, "비아 단면 · 평면", PcbLayerInfo.Get(LayerValue(from)),
            Value(size), Value(size), Value(drill), Value(drill), PadShape.Round, 0,
            $"{net.Text}   Ø {Value(size):0.###} / {Value(drill):0.###} mm",
            copper.IndexOf(LayerValue(to)) - copper.IndexOf(LayerValue(from)) + 1,
            kind.SelectedIndex == 0 || (via.HoleTreatment with { Filled = Treatment(filling), Capped = Treatment(capping) })
                .IsClosed(false, boardTreatment)), size, drill, from, to, kind, net, filling, capping);
        return () =>
        {
            if (Value(drill) >= Value(size)) return "드릴 직경은 비아 직경보다 작아야 합니다.";
            var stack = board.CopperStack().ToList();
            int first = stack.IndexOf(LayerValue(from)), last = stack.IndexOf(LayerValue(to));
            if (first >= last || first < 0) return "시작 레이어는 끝 레이어보다 앞에 있어야 합니다.";
            string viaKind = kind.SelectedIndex switch { 1 => "blind", 2 => "micro", _ => "" };
            if ((Value(size) != via.Size || Value(drill) != via.Drill || viaKind != via.ViaKind) &&
                !board.TrackRules.ValidVia(Value(size), Value(drill), viaKind == "micro"))
                return "직경, 드릴 및 환형 링의 기판 최소 치수를 확인하세요.";
            if (viaKind == "" && (first != 0 || last != stack.Count - 1)) return "관통 비아는 전면과 후면을 연결해야 합니다.";
            if (viaKind == "micro" && last - first != 1) return "마이크로 비아는 인접한 구리 레이어를 연결해야 합니다.";
            via.At = Position(at); via.Size = Value(size); via.Drill = Value(drill);
            via.Net = net.Text.Trim(); via.Locked = locked.Checked; via.ViaKind = viaKind;
            via.LayerFrom = LayerValue(from); via.LayerTo = LayerValue(to);
            via.FrontTented = front.SelectedIndex == 0 ? null : front.SelectedIndex == 1;
            via.BackTented = back.SelectedIndex == 0 ? null : back.SelectedIndex == 1;
            via.HoleTreatment = via.HoleTreatment with { Filled = Treatment(filling), Capped = Treatment(capping) };
            return null;
        };
    }

    private Func<string?> Pad(PcbBoard board, PcbPad pad, PcbFootprint footprint, PadType? presetType, PadShape? presetShape)
    {
        TextInput("풋프린트", footprint.Reference, readOnly: true);
        var number = TextInput("패드 번호", pad.Number);
        var net = Net(board, pad.Net);
        var type = Options("패드 형식", Enum.GetValues<PadType>(), presetType ?? pad.Type);
        var shape = Options("패드 모양", Enum.GetValues<PadShape>().Where(shape => shape != PadShape.Custom || pad.Shape == shape), presetShape ?? pad.Shape);
        var at = Point("풋프린트 기준 위치", pad.At);
        var angle = Number("방향 (°)", pad.Angle);
        var width = Number("너비 (mm)", pad.Size.Width, 0.001m, 1000);
        var height = Number("높이 (mm)", pad.Size.Height, 0.001m, 1000);
        var drill = Number("드릴 너비 (mm)", pad.Drill, 0, 1000);
        var drillHeight = Number("드릴 높이 (mm)", pad.DrillHeight > 0 ? pad.DrillHeight : pad.Drill, 0, 1000);
        var locked = Toggle("잠금", pad.Locked);
        AddLivePreview((g, area) =>
        {
            var padType = (PadType)type.SelectedItem!;
            var padShape = (PadShape)shape.SelectedItem!;
            DrawSection(g, area, "패드 단면 · 평면", PcbLayerInfo.Get(footprint.Layer), Value(width),
                padShape == PadShape.Round ? Value(width) : Value(height),
                padType == PadType.SMD ? 0 : Value(drill), padType == PadType.SMD ? 0 : Value(drillHeight),
                padShape, Value(angle), $"{number.Text}   {net.Text}",
                padType == PadType.SMD ? 1 : board.CopperStack().Count, false);
        }, type, shape, width, height, drill, drillHeight, angle, number, net);
        Tab("레이어 및 간격");
        var layers = TextInput("레이어 (쉼표 구분)", string.Join(", ", pad.Layers ?? []));
        TextInput("레이어 예", "*.Cu, *.Mask 또는 F.Cu, F.Paste, F.Mask", readOnly: true);
        var clearance = OptionalNumber("구리 간격 (mm)", pad.Clearance);
        var mask = OptionalNumber("마스크 여유 (mm)", pad.MaskMargin);
        var paste = OptionalNumber("페이스트 여유 (mm)", pad.PasteMargin);
        var ratio = OptionalNumber("페이스트 비율", pad.PasteRatio);
        return () =>
        {
            var nextType = (PadType)type.SelectedItem!;
            var nextShape = (PadShape)shape.SelectedItem!;
            float w = Value(width), h = Value(height);
            if (nextShape == PadShape.Round) h = w;
            if (nextType != PadType.SMD && (Value(drill) <= 0 || Value(drillHeight) <= 0 ||
                Value(drill) > w || Value(drillHeight) > h)) return "드릴 크기는 0보다 크고 패드 크기 이하여야 합니다.";
            string[] requested = layers.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var valid = Enum.GetValues<PcbLayer>().Select(PcbLayerInfo.Name).Concat(["*.Cu", "*.Mask", "*.Paste", "F&B.Cu"]).ToHashSet();
            if (requested.Any(layer => !valid.Contains(layer))) return "레이어 이름을 확인하세요.";
            pad.PadEdited = true;
            pad.ShapeEdited |= pad.Shape != nextShape;
            pad.Type = nextType; pad.Shape = nextShape; pad.Number = number.Text.Trim();
            pad.Net = nextType == PadType.NPTH ? "" : net.Text.Trim();
            pad.At = Position(at); pad.Angle = Value(angle); pad.Size = new(w, h); pad.Locked = locked.Checked;
            pad.Drill = nextType == PadType.SMD ? 0 : Value(drill);
            pad.DrillHeight = nextType == PadType.SMD ? 0 : Value(drillHeight);
            pad.Layers = requested.Length == 0 ? null : requested;
            pad.Clearance = OptionalValue(clearance);
            pad.MaskMargin = OptionalValue(mask); pad.PasteMargin = OptionalValue(paste); pad.PasteRatio = OptionalValue(ratio);
            return null;
        };
    }

    private Func<string?> Zone(PcbBoard board, PcbZone zone)
    {
        var original = zone.Settings;
        var layers = Add("구리 레이어", new CheckedListBox { CheckOnClick = true }, 116);
        foreach (var layer in board.CopperStack().Concat(zone.ZoneLayers).Append(zone.Layer).Distinct())
            layers.Items.Add(new LayerOption(layer), zone.IsOnLayer(layer));
        var name = TextInput("영역 이름", original.Name);
        var net = Net(board, zone.Net);
        var locked = Toggle("잠금", zone.Locked);
        Tab("클리어런스 및 패드 연결");
        var clearance = Number("공간거리 (mm)", zone.Clearance, 0, 1000);
        var minimum = Number("최소 폭 (mm)", zone.MinWidth, 0.001m, 1000);
        string[] connectionCodes = ["", "thru_hole_only", "yes", "no"];
        string[] connectionLabels = ["서멀 릴리프", "스루홀만 서멀 릴리프", "직접 연결", "연결 안 함"];
        var connection = Options("패드 연결", connectionLabels, connectionLabels[Math.Max(0, Array.IndexOf(connectionCodes, original.PadConnection))]);
        var gap = Number("서멀 간격 (mm)", original.ThermalGap, 0, 1000);
        var spoke = Number("서멀 스포크 폭 (mm)", original.ThermalWidth, 0.001m, 1000);
        string[] cornerCodes = ["", "chamfer", "fillet"];
        string[] cornerLabels = ["없음", "모따기", "둥글게"];
        var corner = Options("모서리 다듬기", cornerLabels, cornerLabels[Math.Max(0, Array.IndexOf(cornerCodes, original.Smoothing))]);
        var radius = Number("모서리 크기 (mm)", original.Radius, 0, 1000);
        string[] islands = ["항상", "제거 안 함", "최소 면적 미만"];
        var island = Options("고립된 영역 제거", islands, islands[Math.Clamp(original.IslandMode, 0, 2)]);
        var area = Number("최소 면적 (mm²)", original.IslandArea, 0, 10000);
        Tab("윤곽 표시");
        string[] outlineCodes = ["none", "edge", "full"];
        string[] outlineLabels = ["실선", "가장자리 해칭", "전체 해칭"];
        var outline = Options("윤곽 스타일", outlineLabels, outlineLabels[Math.Max(0, Array.IndexOf(outlineCodes, original.OutlineHatch))]);
        var pitch = Number("윤곽 해칭 간격 (mm)", original.OutlinePitch, 0.001m, 1000);
        Tab("해칭 채움");
        var hatched = Toggle("해칭 채움", original.Hatched);
        var hatchWidth = Number("해칭 선폭 (mm)", original.HatchWidth, 0.001m, 1000);
        var hatchGap = Number("해칭 간격 (mm)", original.HatchGap, 0.001m, 1000);
        var hatchAngle = Number("해칭 방향 (°)", original.HatchAngle, -360, 360);
        var hatchSmoothing = Number("해칭 모서리 수준", original.HatchSmoothing, 0, 3);
        var hatchSmoothValue = Number("해칭 모서리 비율", original.HatchSmoothingValue, 0, 1);
        var minimumHole = Number("최소 해칭 홀 비율", original.HatchMinHoleArea, 0, 1);
        return () =>
        {
            var selected = layers.CheckedItems.Cast<LayerOption>().Select(item => item.Layer).ToArray();
            if (selected.Length == 0) return "동판에 사용할 구리 레이어를 선택하세요.";
            if (connection.SelectedIndex <= 1 && Value(spoke) < Value(minimum))
                return "서멀 스포크 폭은 동판의 최소 폭 이상이어야 합니다.";
            if (corner.SelectedIndex > 0 && Value(radius) <= 0) return "모서리 크기를 입력하세요.";
            if (hatched.Checked && Value(hatchWidth) < Value(minimum))
                return "해칭 선폭은 동판의 최소 폭 이상이어야 합니다.";

            var next = original with
            {
                Name = name.Text.Trim(), PadConnection = connectionCodes[connection.SelectedIndex],
                ThermalGap = Value(gap), ThermalWidth = Value(spoke),
                Smoothing = cornerCodes[corner.SelectedIndex], Radius = Value(radius),
                IslandMode = island.SelectedIndex, IslandArea = Value(area),
                OutlineHatch = outlineCodes[outline.SelectedIndex], OutlinePitch = Value(pitch),
                Hatched = hatched.Checked, HatchWidth = Value(hatchWidth), HatchGap = Value(hatchGap),
                HatchAngle = Value(hatchAngle), HatchSmoothing = (int)Value(hatchSmoothing),
                HatchSmoothingValue = Value(hatchSmoothValue), HatchMinHoleArea = Value(minimumHole)
            };
            string netName = net.Text.Trim();
            PcbLayer[] previousLayers = zone.ZoneLayers.Length == 0 ? [zone.Layer] : zone.ZoneLayers;
            var displayOnly = next with { Name = original.Name, OutlineHatch = original.OutlineHatch, OutlinePitch = original.OutlinePitch };
            if (displayOnly != original || zone.Net != netName || zone.Clearance != Value(clearance) ||
                zone.MinWidth != Value(minimum) || !previousLayers.ToHashSet().SetEquals(selected))
                zone.InvalidateFill();

            zone.Layer = selected[0];
            zone.ZoneLayers = selected.Length == 1 ? [] : selected;
            zone.Net = netName;
            zone.Locked = locked.Checked;
            zone.Clearance = Value(clearance);
            zone.MinWidth = Value(minimum);
            zone.Settings = next;
            return null;
        };
    }

    private Func<string?> PcbTextFields(PcbBoard board, PcbText text, PcbFootprint? footprint)
    {
        string current = text.FootprintField switch { "reference" => footprint?.Reference ?? text.Text,
            "value" => footprint?.Value ?? text.Text, _ => text.Text };
        var content = TextInput(text.FootprintField switch { "reference" => "참조", "value" => "값", _ => "텍스트" },
            current, multiline: text.FootprintField == null);
        var layer = Layer("레이어", Enum.GetValues<PcbLayer>().Where(layer => !PcbLayerInfo.IsCopper(layer)), text.Layer);
        var at = Point(footprint == null ? "위치" : "풋프린트 기준 위치", footprint == null ? text.At : text.At - footprint.At);
        var angle = Number("방향 (°)", text.Angle);
        var locked = Toggle("잠금", text.Locked);
        var visible = Toggle("표시", !text.Hidden);
        var knockout = Toggle("밑색 빼기", text.Knockout);
        var upright = footprint == null ? null : Toggle("읽기 방향 유지", text.KeepUpright);
        Tab("서식");
        var font = Options("글꼴", FontFamily.Families.Select(family => family.Name).Prepend(""), text.FontName, editable: true);
        var width = Number("너비 (mm)", text.TextWidth, .001m, 100);
        var height = Number("높이 (mm)", text.Size, .001m, 100);
        var thickness = Number("선 두께 (mm)", text.Thickness, 0, 100);
        var bold = Toggle("굵게", text.Bold);
        var italic = Toggle("기울임", text.Italic);
        var mirror = Toggle("좌우 반전", text.Mirrored);
        var horizontal = Options("가로 정렬", new[] { "left", "center", "right" }, text.Horizontal);
        var vertical = Options("세로 정렬", new[] { "top", "center", "bottom" }, text.Vertical);
        return () =>
        {
            string result = content.Text.ReplaceLineEndings("\n");
            if (text.FootprintField == "reference" && footprint != null)
            {
                result = result.Trim();
                if (!ValidReference(board, footprint, result)) return "참조 번호가 비어 있거나 중복됩니다.";
                footprint.Reference = result;
            }
            if (text.FootprintField == "value" && footprint != null) footprint.Value = result;
            text.Text = result; text.Layer = LayerValue(layer);
            text.At = Position(at) + (footprint?.At ?? default); text.Angle = Value(angle);
            text.Locked = locked.Checked; text.Hidden = !visible.Checked; text.Mirrored = mirror.Checked;
            text.FontName = font.Text; text.TextWidth = Value(width); text.Size = Value(height); text.Thickness = Value(thickness);
            text.Bold = bold.Checked; text.Italic = italic.Checked;
            text.Knockout = knockout.Checked;
            text.KeepUpright = upright?.Checked ?? false;
            text.Horizontal = (string)horizontal.SelectedItem!; text.Vertical = (string)vertical.SelectedItem!;
            text.StyleEdited = true;
            return null;
        };
    }
}
