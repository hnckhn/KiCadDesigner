using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed class GerberViewer : UserControl
{
    private static readonly Color[] Palette =
        [Color.IndianRed, Color.SteelBlue, Color.Khaki, Color.MediumSeaGreen, Color.Violet, Color.Turquoise, Color.Orange];
    private readonly List<GerberLayer> _layers = [];
    private readonly CheckedListBox _layerList = new() { Dock = DockStyle.Fill, CheckOnClick = true,
        AccessibleName = "Gerber 레이어", IntegralHeight = false };
    private readonly ArtworkSurface _surface;
    private readonly CanvasFrame<(float Scale, float X, float Y)> _frame = new();
    private readonly ToolStripLabel _state = new() { Text = "Gerber 또는 Excellon 파일을 여세요." };
    private float _scale = 10;
    private PointF _offset = new(20, 20);
    private Point? _drag;
    private bool _fit = true;
    private bool _navigating;
    internal void RefreshRenderer() => _surface.RefreshRenderer();
    internal void RefreshCanvas() => _surface.Invalidate();

    internal GerberViewer()
    {
        Dock = DockStyle.Fill;
        _surface = new ArtworkSurface(() => _frame.IsNavigating) { Dock = DockStyle.Fill, BackColor = Color.FromArgb(12, 24, 40),
            TabStop = true, AccessibleName = "Gerber 캔버스" };
        var toolbar = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden };
        Button("레이어 열기…", "file", OpenArtwork);
        Button("선택 제거", "delete", RemoveLayer);
        Button("전체 맞춤", "zoom", Fit);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(_state);

        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 235));
        var panel = new GroupBox { Text = "레이어", Dock = DockStyle.Fill };
        panel.Controls.Add(_layerList);
        split.Controls.Add(_surface, 0, 0);
        split.Controls.Add(panel, 1, 0);
        Controls.Add(split);
        Controls.Add(toolbar);

        _layerList.ItemCheck += (_, _) => { if (IsHandleCreated) BeginInvoke(FitIfActive); };
        _layerList.SelectedIndexChanged += (_, _) => UpdateStatus();
        _surface.Paint += PaintCanvas;
        _surface.Invalidated += (_, _) => { if (!_navigating) _frame.Invalidate(); };
        _surface.Disposed += (_, _) => _frame.Dispose();
        _surface.Resize += (_, _) => FitIfActive();
        _surface.MouseDown += (_, e) =>
        {
            if (e.Button is not (MouseButtons.Left or MouseButtons.Middle or MouseButtons.Right)) return;
            _surface.Focus(); _drag = e.Location; _surface.Capture = true;
        };
        _surface.MouseUp += (_, _) => _surface.Capture = false;
        _surface.MouseCaptureChanged += (_, _) =>
        {
            if (_surface.Capture || _drag == null) return;
            _drag = null;
            _frame.FinishNavigation();
        };
        _surface.MouseMove += (_, e) =>
        {
            if (_drag is not { } previous) return;
            _fit = false;
            _offset = new(_offset.X + e.X - previous.X, _offset.Y + e.Y - previous.Y);
            _drag = e.Location;
            PresentNavigation();
        };
        _surface.MouseWheel += (_, e) =>
        {
            _fit = false;
            float next = Math.Clamp(_scale * DesignerSettings.ZoomFactor(e.Delta), .02f, 200f);
            float factor = next / _scale;
            _offset = new(e.X - (e.X - _offset.X) * factor, e.Y - (e.Y - _offset.Y) * factor);
            _scale = next;
            PresentNavigation();
        };
        _surface.KeyDown += (_, e) => { if (e.KeyCode == Keys.Home) Fit(); };

        void Button(string text, string icon, Action run)
        {
            var image = PcbCanvas.PlacementIcon(icon);
            var item = new ToolStripButton(text, image, (_, _) => run());
            item.Disposed += (_, _) => image.Dispose();
            toolbar.Items.Add(item);
        }
    }

    private async void OpenArtwork()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Gerber / Excellon 열기", Multiselect = true,
            Filter = "제조 레이어|*.gbr;*.ger;*.GBR;*.gtl;*.gbl;*.gts;*.gbs;*.gto;*.gbo;*.gko;*.gm1;*.drl;*.xln;*.exc|모든 파일|*.*"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var files = dialog.FileNames;
        var open = dialog.FileName;
        var filesLabel = files.Length == 1 ? open : "Gerber · Excellon";
        var loadedCount = 0;
        var errors = new List<string>();
        if (FindForm() is MainForm owner)
        {
            try { await owner.RunFileOperation(filesLabel, "제조 레이어 열기", Load, Apply); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException)
            { errors.Add(error.Message); }
        }
        else Apply(await Task.Run(() => Load(message => { })));
        if (!IsDisposed && errors.Count != 0)
        {
            _state.Text = $"{loadedCount}개 열림 · {errors.Count}개 실패";
            MessageBox.Show(this, string.Join(Environment.NewLine, errors), "레이어를 열 수 없음");
        }

        List<GerberLayer> Load(Action<string> report)
        {
            var layers = new List<GerberLayer>();
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                report($"({i + 1}/{files.Length}) {Path.GetFileName(file)} 읽는 중…");
                try { layers.Add(GerberLayer.Read(file)); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException)
                { errors.Add($"{Path.GetFileName(file)} · {error.Message}"); }
            }
            return layers;
        }

        void Apply(List<GerberLayer> loaded)
        {
            if (IsDisposed) return;
            foreach (var layer in loaded) AddLayer(layer);
            loadedCount = loaded.Count;
            Fit();
        }
    }

    internal void AddLayer(GerberLayer layer)
    {
        _layers.Add(layer);
        _layerList.Items.Add($"{layer.Name}{(layer.Warnings.Count > 0 ? "  ⚠" : "")}", true);
        _layerList.SelectedIndex = _layers.Count - 1;
        UpdateStatus();
        FitIfActive();
    }

    private void RemoveLayer()
    {
        int index = _layerList.SelectedIndex;
        if (index < 0) return;
        _layers.RemoveAt(index);
        _layerList.Items.RemoveAt(index);
        _layerList.SelectedIndex = Math.Min(index, _layers.Count - 1);
        Fit();
    }

    private void UpdateStatus()
    {
        int index = _layerList.SelectedIndex;
        _state.Text = index < 0 ? $"{_layers.Count}개 레이어" : $"{_layers[index].Name} · {_layers[index].Marks.Count:N0}개 요소";
        if (index >= 0 && _layers[index].Warnings.Count > 0)
            _state.Text += $" · {_layers[index].Warnings.Count}개 표시 제한";
        _state.ToolTipText = index < 0 ? "" : string.Join(Environment.NewLine, _layers[index].Warnings);
        _surface.Invalidate();
    }

    private void FitIfActive()
    {
        if (_fit) Fit();
        else _surface.Invalidate();
    }

    private void Fit()
    {
        _fit = true;
        var boxes = _layers.Where((layer, i) => _layerList.GetItemChecked(i) && layer.Marks.Count != 0)
            .Select(layer => layer.Bounds).ToArray();
        if (boxes.Length != 0)
        {
            var bounds = boxes.Aggregate(RectangleF.Union);
            _scale = Math.Clamp(Math.Min(Math.Max(1, _surface.Width - 48) / Math.Max(1, bounds.Width),
                Math.Max(1, _surface.Height - 48) / Math.Max(1, bounds.Height)), .02f, 200);
            _offset = new(_surface.Width / 2f - (bounds.Left + bounds.Width / 2) * _scale,
                _surface.Height / 2f + (bounds.Top + bounds.Height / 2) * _scale);
        }
        _surface.Invalidate();
    }

    private PointF ToScreen(PointF point) => new(_offset.X + point.X * _scale, _offset.Y - point.Y * _scale);

    private void PresentNavigation()
    {
        _frame.Navigating(_surface.Invalidate, dragging: _drag != null);
        _navigating = true;
        try { _surface.Invalidate(); }
        finally { _navigating = false; }
    }

    private void PaintCanvas(object? sender, PaintEventArgs e)
    {
        var size = _surface.ClientSize;
        if (size.Width <= 0 || size.Height <= 0) return;
        var camera = (_scale, _offset.X, _offset.Y);
        _frame.Draw(e.Graphics, size, camera, camera, (graphics, expanded, margin, resolution) =>
        {
            var previous = _offset;
            float exactScale = _scale;
            _scale *= resolution;
            _offset = new(previous.X * resolution + margin.X, previous.Y * resolution + margin.Y);
            try { RenderArtwork(graphics, expanded); }
            finally { (_scale, _offset) = (exactScale, previous); }
        }, _surface, _surface.BackColor);

        if (!_frame.IsNavigating && _layerList.CheckedItems.Count > 0)
        {
            string status = $"{_scale:0.##} px/mm   ·   휠 확대 / 드래그 이동";
            using var ink = new SolidBrush(Color.Gainsboro);
            e.Graphics.DrawString(status, Theme.FontSmall, ink, 5, size.Height - 20);
        }
    }

    private void RenderArtwork(Graphics graphics, Size size)
    {
        graphics.Clear(_surface.BackColor);
        var indexes = Enumerable.Range(0, _layers.Count).Where(i => _layerList.GetItemChecked(i)).ToArray();
        int active = _layerList.SelectedIndex;
        if (indexes.Length == 0)
        {
            TextRenderer.DrawText(graphics, "Gerber / Excellon 레이어 열기", Theme.FontNormal, new Rectangle(Point.Empty, size),
                Color.Gainsboro, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        var visible = RectangleF.FromLTRB(-_offset.X / _scale, (_offset.Y - size.Height) / _scale,
            (size.Width - _offset.X) / _scale, _offset.Y / _scale);
        visible.Inflate(3 / _scale, 3 / _scale);
        using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using var layerGraphics = Graphics.FromImage(bitmap);
        layerGraphics.SmoothingMode = DesignerSettings.Smoothing;
        layerGraphics.CompositingMode = CompositingMode.SourceCopy;
        foreach (int index in indexes.OrderBy(index => index == active))
        {
            layerGraphics.Clear(Color.Transparent);
            Color color = Color.FromArgb(index == active ? 245 : 164, Palette[index % Palette.Length]);
            using var ink = new SolidBrush(color);
            using var clear = new SolidBrush(Color.Transparent);
            using var stroke = new Pen(color) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            foreach (var mark in _layers[index].Marks)
            {
                if (!visible.IntersectsWith(mark.Bounds)) continue;
                var brush = mark.Dark ? ink : clear;
                if (mark.Aperture == null)
                {
                    using var outline = new GraphicsPath(FillMode.Alternate);
                    foreach (var contour in mark.Paths) outline.AddPolygon(contour.Select(ToScreen).ToArray());
                    layerGraphics.FillPath(brush, outline);
                }
                else if (mark.Flash) DrawFlash(layerGraphics, mark.Aperture, ToScreen(mark.Paths[0][0]), brush);
                else
                {
                    stroke.Color = brush.Color;
                    stroke.Width = Math.Max(.8f, mark.Aperture.Width * _scale);
                    layerGraphics.DrawLines(stroke, mark.Paths[0].Select(ToScreen).ToArray());
                }
            }
            graphics.DrawImageUnscaled(bitmap, 0, 0);
        }
    }

    private void DrawFlash(Graphics g, GerberAperture a, PointF center, Brush brush)
    {
        if (a.Corners is { Length: >= 3 } corners)
        {
            var polygon = corners.Select(point => new PointF(center.X + point.X * _scale, center.Y - point.Y * _scale)).ToArray();
            g.FillPolygon(brush, polygon);
            using var rounding = new Pen(brush, Math.Max(.8f, a.Radius * _scale * 2)) { LineJoin = LineJoin.Round };
            g.DrawPolygon(rounding, polygon);
            return;
        }

        float w = Math.Max(.8f, a.Width * _scale), h = Math.Max(.8f, a.Height * _scale);
        var box = new RectangleF(center.X - w / 2, center.Y - h / 2, w, h);
        using var path = new GraphicsPath(FillMode.Alternate);
        if (a.Shape == 'R') path.AddRectangle(box);
        else if (a.Shape == 'O' && Math.Abs(w - h) > .01f)
        {
            if (w > h)
            {
                path.AddArc(box.Left, box.Top, h, h, 90, 180);
                path.AddArc(box.Right - h, box.Top, h, h, 270, 180);
            }
            else
            {
                path.AddArc(box.Left, box.Top, w, w, 180, 180);
                path.AddArc(box.Left, box.Bottom - w, w, w, 0, 180);
            }
            path.CloseFigure();
        }
        else if (a.Shape == 'P' && a.Vertices is >= 3 and <= 64)
            path.AddPolygon(Enumerable.Range(0, a.Vertices).Select(i =>
            {
                float angle = -(a.Rotation * MathF.PI / 180 + MathF.Tau * i / a.Vertices);
                return new PointF(center.X + MathF.Cos(angle) * w / 2, center.Y + MathF.Sin(angle) * w / 2);
            }).ToArray());
        else path.AddEllipse(box);
        float hole = a.Hole * _scale;
        if (hole > 0 && hole < Math.Min(w, h)) path.AddEllipse(center.X - hole / 2, center.Y - hole / 2, hole, hole);
        g.FillPath(brush, path);
    }

    private sealed class ArtworkSurface : BufferedCanvasControl
    {
        private readonly Func<bool> _navigating;
        internal ArtworkSurface(Func<bool> navigating)
        {
            _navigating = navigating;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
        protected override bool IsCanvasNavigating => _navigating();
        protected override void OnPaintBackground(PaintEventArgs e) { }
    }
}
