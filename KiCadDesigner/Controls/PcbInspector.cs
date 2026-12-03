using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed class PcbInspector : UserControl
{
    private readonly DataGridView _grid;
    private readonly Button _edit;
    private readonly PcbCanvas _canvas;

    public PcbInspector(PcbCanvas canvas)
    {
        _canvas = canvas;
        BackColor = Theme.BgSecondary;
        _grid = new DataGridView
        {
            Dock = DockStyle.Fill, BackgroundColor = Theme.BgSecondary, BorderStyle = BorderStyle.None,
            ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            DefaultCellStyle = new DataGridViewCellStyle { BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary }
        };
        _grid.Columns.Add("name", "속성");
        _grid.Columns.Add("value", "값");
        _grid.Columns[0].FillWeight = 45;
        _grid.Columns[1].FillWeight = 55;
        foreach (DataGridViewColumn column in _grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
        _edit = new Button { Text = "속성 편집…", Dock = DockStyle.Bottom, Height = 32 };
        _edit.Click += (_, _) => canvas.EditSelectedProperties();
        Controls.Add(_grid);
        Controls.Add(_edit);
        canvas.SelectionChanged += (_, _) => RefreshSelection();
        canvas.BoardChanged += (_, _) => RefreshSelection();
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        _grid.Rows.Clear();
        var items = _canvas.Selection;
        _edit.Enabled = items.Count == 1 && items[0] is PcbFootprint or PcbPad or PcbTrack or PcbVia or PcbText or PcbZone { IsCopperZone: true };
        if (items.Count == 0)
        {
            _grid.Rows.Add("선택", "선택한 항목 없음");
            return;
        }
        if (items.Count > 1)
        {
            _grid.Rows.Add("선택", $"{items.Count}개");
            var shared = Describe(items[0], _canvas.OwnerOf(items[0])).ToList();
            foreach (var item in items.Skip(1))
            {
                var other = Describe(item, _canvas.OwnerOf(item)).ToDictionary(pair => pair.Name, pair => pair.Value);
                shared = shared.Where(pair => other.ContainsKey(pair.Name)).Select(pair =>
                    (pair.Name, Equals(pair.Value, other[pair.Name]) ? pair.Value : "여러 값")).ToList();
            }
            foreach (var (name, value) in shared) _grid.Rows.Add(name, value ?? "");
            return;
        }
        foreach (var (name, value) in Describe(items[0], _canvas.OwnerOf(items[0])))
            _grid.Rows.Add(name, value ?? "");
    }

    private static IEnumerable<(string Name, object? Value)> Describe(PcbItem item, PcbFootprint? owner)
    {
        static string Pos(PcbPoint point) => $"{point.X:0.#####}, {point.Y:0.#####} mm";
        static string Mm(float value) => $"{value:0.#####} mm";
        yield return ("잠금", item.Locked || owner?.Locked == true ? "예" : "아니요");
        switch (item)
        {
            case PcbFootprint fp:
                yield return ("항목", "풋프린트");
                yield return ("위치", Pos(fp.At));
                yield return ("방향", $"{fp.Angle:0.###}°");
                yield return ("레이어", PcbLayerInfo.Name(fp.Layer));
                yield return ("참조 번호", fp.Reference);
                yield return ("부품값", fp.Value);
                yield return ("데이터시트", fp.Datasheet);
                yield return ("설명", fp.Description);
                yield return ("라이브러리", fp.LibId);
                yield return ("유형", fp.ComponentType);
                yield return ("패드 수", fp.Pads.Count);
                yield return ("부착하지 않음", fp.DoNotPopulate ? "예" : "아니요");
                break;
            case PcbTrack track:
                yield return ("항목", track.Mid == null ? "배선" : "호 배선");
                yield return ("넷", track.Net);
                yield return ("레이어", PcbLayerInfo.Name(track.Layer));
                yield return ("시작 위치", Pos(track.Start));
                yield return ("끝 위치", Pos(track.End));
                yield return ("폭", Mm(track.Width));
                break;
            case PcbVia via:
                yield return ("항목", "비아");
                yield return ("넷", via.Net);
                yield return ("위치", Pos(via.At));
                yield return ("직경", Mm(via.Size));
                yield return ("드릴", Mm(via.Drill));
                yield return ("레이어", $"{PcbLayerInfo.Name(via.LayerFrom)} → {PcbLayerInfo.Name(via.LayerTo)}");
                break;
            case PcbPad pad:
                yield return ("항목", pad.Type == PadType.NPTH ? "비도금 홀" : "패드");
                yield return ("풋프린트", owner?.Reference);
                yield return ("번호", pad.Number);
                yield return ("넷", pad.Net);
                yield return ("위치", Pos(owner?.PadPosition(pad) ?? pad.At));
                yield return ("크기", $"{pad.Size.Width:0.#####} × {pad.Size.Height:0.#####} mm");
                yield return ("드릴", Mm(pad.Drill));
                yield return ("레이어", string.Join(", ", pad.Layers ?? []));
                yield return ("모양", pad.Shape);
                break;
            case PcbText text:
                yield return ("항목", text.FootprintField switch { "reference" => "참조 번호", "value" => "부품값", _ => "텍스트" });
                yield return ("텍스트", text.FootprintField switch { "reference" => owner?.Reference ?? text.Text,
                    "value" => owner?.Value ?? text.Text, _ => text.Text });
                yield return ("레이어", PcbLayerInfo.Name(text.Layer));
                yield return ("방향", $"{text.Angle:0.###}°");
                yield return ("위치", Pos(text.At));
                yield return ("글꼴", text.FontName);
                yield return ("크기", $"{text.TextWidth:0.#####} × {text.Size:0.#####} mm");
                break;
            case PcbZone zone:
                yield return ("항목", zone.TracksProhibited ? "배선 금지 영역" : "동판 존");
                yield return ("넷", zone.Net);
                yield return ("레이어", PcbLayerInfo.Name(zone.Layer));
                yield return ("영역 이름", zone.Settings.Name);
                yield return ("간격", Mm(zone.Clearance));
                yield return ("최소 폭", Mm(zone.MinWidth));
                yield return ("채움", zone.NeedsRefill ? "다시 채우기 필요" : zone.Filled ? "예" : "아니요");
                break;
            case PcbGraphicLine line:
                yield return ("항목", "그래픽 선");
                yield return ("레이어", PcbLayerInfo.Name(line.Layer));
                yield return ("시작 위치", Pos(line.Start));
                yield return ("끝 위치", Pos(line.End));
                yield return ("폭", Mm(line.Width));
                break;
            case PcbGraphicCircle circle:
                yield return ("항목", "그래픽 원");
                yield return ("레이어", PcbLayerInfo.Name(circle.Layer));
                yield return ("위치", Pos(circle.Center));
                yield return ("반지름", Mm(circle.Radius));
                break;
            case PcbGraphicPath path:
                yield return ("항목", "그래픽 윤곽");
                yield return ("레이어", PcbLayerInfo.Name(path.Layer));
                yield return ("폭", Mm(path.Width));
                break;
        }
    }
}

internal sealed class PcbFilterPanel : UserControl
{
    public PcbFilterPanel(PcbCanvas canvas)
    {
        BackColor = Theme.BgSecondary;
        AutoScroll = true;
        var options = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8) };
        var all = new CheckBox { Text = "모든 항목", Checked = true, AutoSize = true };
        var locked = new CheckBox { Text = "잠긴 항목", AutoSize = true };
        var isolated = new CheckBox { Text = "선택한 항목만 표시", AutoSize = true };
        options.Controls.AddRange([all, locked, isolated]);
        var categories = new (PcbPick Kind, string Name)[]
        {
            (PcbPick.Footprint, "풋프린트"), (PcbPick.Track, "배선"), (PcbPick.Via, "비아"),
            (PcbPick.Pad, "패드"), (PcbPick.Hole, "홀"), (PcbPick.Text, "텍스트"), (PcbPick.Reference, "참조 번호"),
            (PcbPick.Value, "부품값"), (PcbPick.Zone, "동판 존"), (PcbPick.RuleArea, "규칙 영역"), (PcbPick.Graphic, "그래픽")
        };
        var boxes = categories.Select(category => (category.Kind,
            Box: new CheckBox { Text = category.Name, Checked = true, AutoSize = true })).ToArray();
        foreach (var (_, box) in boxes) options.Controls.Add(box);
        Controls.Add(options);
        bool syncing = false;
        void Apply()
        {
            if (syncing) return;
            syncing = true;
            all.Checked = boxes.All(item => item.Box.Checked);
            syncing = false;
            var mask = boxes.Where(item => item.Box.Checked).Aggregate(PcbPick.None, (flags, item) => flags | item.Kind);
            canvas.SetSelectionFilter(mask, locked.Checked, isolated.Checked);
        }
        all.CheckedChanged += (_, _) =>
        {
            if (syncing) return;
            syncing = true;
            foreach (var (_, box) in boxes) box.Checked = all.Checked;
            syncing = false;
            Apply();
        };
        foreach (var (_, box) in boxes) box.CheckedChanged += (_, _) => Apply();
        locked.CheckedChanged += (_, _) => Apply();
        isolated.CheckedChanged += (_, _) => Apply();
    }
}
