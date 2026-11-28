using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed partial class PcbFootprintChooser
{
    private readonly TableLayoutPanel _previewHost = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
        BackColor = Theme.BorderDefault };
    private readonly Label _measureReadout = new() { Dock = DockStyle.Bottom, Height = 31, AutoEllipsis = true,
        TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0), BackColor = Theme.BgSecondary,
        ForeColor = Theme.TextPrimary };
    private readonly RadioButton _mode2D = new() { Text = "2D", Appearance = Appearance.Button, AutoSize = true, Checked = true };
    private readonly RadioButton _mode3D = new() { Text = "3D", Appearance = Appearance.Button, AutoSize = true };
    private readonly RadioButton _modeSplit = new() { Text = "2D + 3D", Appearance = Appearance.Button, AutoSize = true };
    private readonly CheckBox _separate3D = new() { Text = "3D 별도 창", Appearance = Appearance.Button };
    private readonly CheckBox _ruler = new() { Text = "거리 측정", Appearance = Appearance.Button, AutoSize = true,
        TextImageRelation = TextImageRelation.ImageBeforeText, AccessibleName = "거리 측정 (Ctrl+Shift+M)" };
    private PcbThreeDimensionalView? _threeDimensional;
    private Form? _threeDimensionalWindow;
    private PcbBoard? _previewBoard;
    private string? _previewSource;
    private bool _show3D;
    private PcbPoint? _measureStart, _measureEnd;
    private bool _measureComplete;

    private Control BuildPreviewArea()
    {
        var layout = new Panel { Dock = DockStyle.Fill };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(2),
            BackColor = Theme.BgTertiary };
        _ruler.Image = SchematicMenuIcons.Create("measure", "dimension");
        _ruler.Disposed += (_, _) => _ruler.Image?.Dispose();
        foreach (var button in new ButtonBase[] { _mode2D, _mode3D, _modeSplit, _ruler, _separate3D }) StyleButton(button);
        bar.Controls.AddRange([_mode2D, _mode3D, _modeSplit, _ruler, _separate3D]);
        FitButtonRow(bar);
        layout.Controls.Add(_previewHost);
        layout.Controls.Add(_measureReadout);
        layout.Controls.Add(bar);
        _previewHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _previewHost.RowStyles.Add(new RowStyle(SizeType.Percent, 0));
        _preview.Margin = Padding.Empty;
        _previewHost.Controls.Add(_preview, 0, 0);
        _mode2D.CheckedChanged += (_, _) => { if (_mode2D.Checked) UpdatePreviewMode(); };
        _mode3D.CheckedChanged += (_, _) => { if (_mode3D.Checked) UpdatePreviewMode(); };
        _modeSplit.CheckedChanged += (_, _) => { if (_modeSplit.Checked) UpdatePreviewMode(); };
        _separate3D.CheckedChanged += (_, _) =>
        {
            if (_separate3D.Checked && _mode2D.Checked) _modeSplit.Checked = true;
            else UpdatePreviewMode();
        };
        FormClosing += (_, _) => ClosePreviewWindow();
        _ruler.CheckedChanged += (_, _) =>
        {
            ClearMeasurement();
            _preview.Cursor = _ruler.Checked ? Cursors.Cross : Cursors.Default;
        };
        _preview.MouseDown += (_, e) =>
        {
            if (!_ruler.Checked || e.Button != MouseButtons.Left || _current == null) return;
            var point = MeasurePoint(e.Location);
            if (_measureStart == null || _measureComplete)
            {
                _measureStart = _measureEnd = point;
                _measureComplete = false;
            }
            else
            {
                _measureEnd = point;
                _measureComplete = true;
            }
            UpdateMeasurement();
        };
        _preview.MouseMove += (_, e) =>
        {
            if (_ruler.Checked && _measureStart.HasValue && !_measureComplete && e.Button == MouseButtons.None)
            {
                _measureEnd = MeasurePoint(e.Location);
                UpdateMeasurement();
            }
        };
        _measureReadout.Visible = false;
        return layout;
    }

    private void UpdatePreviewMode()
    {
        _show3D = _mode3D.Checked;
        bool show = _show3D || _modeSplit.Checked;
        bool separate = show && _separate3D.Checked;
        bool show2D = !_show3D || separate;
        _ruler.Enabled = show2D;
        _measureReadout.Visible = show2D && _ruler.Checked;
        _preview.Visible = show2D;
        _previewHost.RowStyles[0].Height = show2D ? show && !separate ? 50 : 100 : 0;
        _previewHost.RowStyles[1].Height = !show || separate ? 0 : show2D ? 50 : 100;
        if (show)
        {
            if (_threeDimensional == null)
            {
                _threeDimensional = new PcbThreeDimensionalView(
                    () => (_previewBoard ??= MakePreviewBoard(_current), _previewSource), _ => true, compact: true);
                _threeDimensional.Margin = Padding.Empty;
                _previewHost.Controls.Add(_threeDimensional, 0, 1);
            }
            if (separate) OpenPreviewWindow();
            else ClosePreviewWindow();
            _threeDimensional.Visible = true;
            _threeDimensional.SetActive(true);
        }
        else if (_threeDimensional != null)
        {
            ClosePreviewWindow();
            _threeDimensional.SetActive(false);
            _threeDimensional.Visible = false;
            _preview.Invalidate();
        }
    }

    private void OpenPreviewWindow()
    {
        if (_threeDimensionalWindow != null || _threeDimensional == null) return;
        var window = _threeDimensionalWindow = new ThemedDialog
        {
            Text = "풋프린트 3D 미리보기", ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(660, 480), MinimumSize = new Size(300, 240)
        };
        window.Controls.Add(_threeDimensional);
        window.FormClosing += (_, e) =>
        {
            if (_threeDimensionalWindow != window || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            BeginInvoke(() => _separate3D.Checked = false);
        };
        window.Show(this);
    }

    private void ClosePreviewWindow()
    {
        if (_threeDimensionalWindow is not { } window) return;
        _threeDimensionalWindow = null;
        if (_threeDimensional is { IsDisposed: false }) _previewHost.Controls.Add(_threeDimensional, 0, 1);
        if (!window.IsDisposed) window.Close();
    }

    private void UpdateSelectedPreview(string? source)
    {
        _previewSource = source;
        _previewBoard = null;
        ClearMeasurement();
        ResetPreview();
        _threeDimensional?.InvalidateBoard();
    }

    internal static PcbBoard MakePreviewBoard(PcbFootprint? footprint)
    {
        var board = new PcbBoard();
        if (footprint == null) return board;
        var fp = PcbFootprintLibrary.Clone(footprint);
        board.Footprints.Add(fp);
        var bounds = fp.BoundingBox;
        float margin = Math.Max(1.5f, Math.Max(bounds.Width, bounds.Height) * .09f);
        var corners = new PcbPoint[]
        {
            new(bounds.Left - margin, bounds.Top - margin), new(bounds.Right + margin, bounds.Top - margin),
            new(bounds.Right + margin, bounds.Bottom + margin), new(bounds.Left - margin, bounds.Bottom + margin)
        };
        for (int i = 0; i < corners.Length; i++)
            board.GLines.Add(new PcbGraphicLine { Start = corners[i], End = corners[(i + 1) % corners.Length],
                Width = .05f, Layer = PcbLayer.EdgeCuts });
        return board;
    }

    private PcbViewTransform PreviewTransform(PcbFootprint fp)
    {
        var bounds = fp.BoundingBox;
        var transform = new PcbViewTransform();
        (transform.Scale, _, _) = CanvasSelection.Fit(_preview.ClientSize, bounds);
        transform.Scale *= _zoom;
        transform.OffsetX = _preview.Width / 2f - (bounds.Left + bounds.Width / 2f) * transform.Scale + _previewOffset.X;
        transform.OffsetY = _preview.Height / 2f - (bounds.Top + bounds.Height / 2f) * transform.Scale + _previewOffset.Y;
        return transform;
    }

    private PcbPoint MeasurePoint(Point point)
    {
        var fp = _current!;
        var transform = PreviewTransform(fp);
        if ((ModifierKeys & Keys.Shift) == 0)
        {
            float best = 10f * _preview.DeviceDpi / 96;
            PcbPoint? snapped = null;
            foreach (var pad in fp.Pads)
            {
                PcbPoint position = fp.PadPosition(pad);
                PointF screen = transform.ToScreen(position);
                float distance = new PcbPoint(screen.X, screen.Y).DistanceTo(new PcbPoint(point.X, point.Y));
                if (distance >= best) continue;
                best = distance;
                snapped = position;
            }
            if (snapped.HasValue) return snapped.Value;
        }
        return transform.ToWorld(point);
    }

    private void ClearMeasurement()
    {
        _measureStart = _measureEnd = null;
        _measureComplete = false;
        UpdateMeasurement();
    }

    private void UpdateMeasurement()
    {
        _measureReadout.Visible = _ruler.Checked && _preview.Visible;
        if (_measureStart is { } start && _measureEnd is { } end)
        {
            var delta = end - start;
            float angle = MathF.Atan2(-delta.Y, delta.X) * 180 / MathF.PI;
            _measureReadout.Text = $"거리 {start.DistanceTo(end):0.000} mm   X {delta.X:0.000} mm   Y {delta.Y:0.000} mm   각도 {angle:0.0}°";
        }
        else _measureReadout.Text = "시작점과 끝점을 클릭하세요. 패드 중심에 스냅합니다. Shift로 스냅 해제.";
        _preview.Invalidate();
    }

    private void DrawMeasurement(Graphics graphics, PcbViewTransform transform)
    {
        if (!_ruler.Checked || _measureStart is not { } start || _measureEnd is not { } end) return;
        PointF a = transform.ToScreen(start), b = transform.ToScreen(end);
        using var outline = new Pen(Color.FromArgb(15, 27, 43), 4);
        using var pen = new Pen(Color.FromArgb(110, 220, 250), 1.5f);
        graphics.DrawLine(outline, a, b);
        graphics.DrawLine(pen, a, b);
        foreach (var point in new[] { a, b })
        {
            graphics.DrawLine(pen, point.X - 5, point.Y, point.X + 5, point.Y);
            graphics.DrawLine(pen, point.X, point.Y - 5, point.X, point.Y + 5);
        }
        float length = start.DistanceTo(end);
        if (length <= 0) return;
        var axis = new PointF((b.X - a.X) / length, (b.Y - a.Y) / length);
        float pixelLength = MathF.Sqrt(axis.X * axis.X + axis.Y * axis.Y);
        if (pixelLength < 1) return;
        var normal = new PointF(-axis.Y / pixelLength, axis.X / pixelLength);
        float step = .1f;
        while (step * pixelLength < 10 || length / step > 100) step *= 2;
        for (int i = 1; i * step < length; i++)
        {
            var point = new PointF(a.X + axis.X * i * step, a.Y + axis.Y * i * step);
            float tick = i % 5 == 0 ? 7 : 4;
            graphics.DrawLine(pen, point, new PointF(point.X + normal.X * tick, point.Y + normal.Y * tick));
        }
        string label = $"{length:0.000} mm";
        Size text = TextRenderer.MeasureText(label, Theme.FontSmall);
        var badge = new Rectangle((int)Math.Clamp((a.X + b.X - text.Width) / 2, 0, Math.Max(0, _preview.Width - text.Width)),
            (int)Math.Clamp((a.Y + b.Y) / 2 - text.Height - 5, 0, Math.Max(0, _preview.Height - text.Height)), text.Width, text.Height);
        using var background = new SolidBrush(Color.FromArgb(232, 15, 27, 43));
        graphics.FillRectangle(background, badge);
        TextRenderer.DrawText(graphics, label, Theme.FontSmall, badge, pen.Color, TextFormatFlags.NoPrefix);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Shift | Keys.M))
        {
            if (_show3D && !_separate3D.Checked) _mode2D.Checked = true;
            _ruler.Checked = !_ruler.Checked;
            return true;
        }
        if (keyData == Keys.Escape && _preview.Visible && _ruler.Checked)
        {
            _ruler.Checked = false;
            return true;
        }
        if ((_show3D || _modeSplit.Checked) && _threeDimensional?.ContainsFocus == true &&
            _threeDimensional.HandleShortcut(keyData)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
