using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed class PcbThreeDimensionalView : UserControl
{
    private readonly Func<(PcbBoard Board, string? Path)> _getBoard;
    private readonly Func<PcbLayer, bool> _pcbLayerVisible;
    private readonly FlowLayoutPanel _toolbar = new() { Dock = DockStyle.Top, AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(2), BackColor = Theme.BgTertiary };
    private readonly List<(string Name, string Fallback)> _icons = [];
    private readonly Panel _appearance = new() { BackColor = Theme.BgSecondary };
    private readonly Label _status = new() { Dock = DockStyle.Fill, Padding = new Padding(7, 0, 0, 0),
        TextAlign = ContentAlignment.MiddleLeft, BackColor = Theme.BgSecondary, ForeColor = Theme.TextPrimary, AutoEllipsis = true };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Right, Width = 180, Maximum = 100,
        AccessibleName = "3D 렌더링 진행률" };
    internal Control AppearancePanel => _appearance;
    internal event Action? AppearanceToggleRequested;
    private readonly Viewport _viewport;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 65 };
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _renderCancellation;
    private PcbThreeDimensionalRender.PreviewWorkspace? _previewWorkspace;
    private readonly List<(PreviewKey Key, Bitmap Frame)> _recentFrames = [];
    private PreviewKey? _inFlight;
    private sealed record PreviewKey(PcbThreeDimensionalCamera Camera, Size Size, bool High, bool Floor,
        bool Stackup, string Appearance);
    private PcbThreeDimensionalCamera _camera = PcbThreeDimensionalCamera.Default;
    private PcbThreeDimensionalCamera _renderedCamera = PcbThreeDimensionalCamera.Default;
    private readonly Dictionary<string, CheckBox> _layers = [];
    private readonly Dictionary<string, Color> _colors = [];
    private readonly List<PcbThreeDimensionalCamera> _savedViews = [];
    private readonly ComboBox _viewports = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _stackup = new() { Text = "기판 스택업 색상 사용", AutoSize = true, Checked = true };
    private readonly CheckBox _floor = new() { Text = "바닥 · 그림자", AutoSize = true };
    private readonly CheckBox _grid = new() { Text = "3D 격자", AutoSize = true };
    private readonly CheckBox _axis = new() { Text = "방향 축", AutoSize = true, Checked = true };
    private Bitmap? _frame;
    private string? _boardText;
    private string? _sourcePath;
    private bool _active, _busy, _pending, _highQuality, _bulkUpdating, _renderError;
    private Button _perspectiveButton = null!, _qualityButton = null!, _draftButton = null!;
    private int _progressGeneration;
    private bool _exporting;
    private Point? _lastMouse;
    private MouseButtons _dragButton;
    private int _boardRevision;

    internal PcbThreeDimensionalView(Func<(PcbBoard Board, string? Path)> getBoard, Func<PcbLayer, bool> pcbLayerVisible,
        bool compact = false)
    {
        _getBoard = getBoard;
        _pcbLayerVisible = pcbLayerVisible;
        Dock = DockStyle.Fill;
        _viewport = new Viewport(this) { Dock = DockStyle.Fill };
        if (!compact) BuildToolbar();
        BuildAppearance();
        Controls.Add(_viewport);
        var statusBar = new Panel { Dock = DockStyle.Bottom, Height = 26, BackColor = Theme.BgSecondary };
        statusBar.Controls.Add(_status);
        statusBar.Controls.Add(_progress);
        Controls.Add(statusBar);
        if (compact)
        {
            _appearance.Visible = false;
            Controls.Add(_appearance);
        }
        else
        {
            Controls.Add(_toolbar);
            MainForm.UseToolbarIcons(_toolbar, _icons.ToArray());
            AddQualityButtons();
            RefreshButtons();
        }
        _timer.Tick += async (_, _) =>
        {
            _timer.Stop();
            if (!_active || !_pending || _lastMouse != null) return;
            if (_busy)
            {
                if (_inFlight != CurrentPreviewKey()) _renderCancellation?.Cancel();
                return;
            }
            await RenderPreview();
        };
        _viewport.SizeChanged += (_, _) => RequestRender();
        Disposed += (_, _) =>
        {
            _timer.Dispose();
            _lifetime.Cancel();
            _lifetime.Dispose();
            ClearFrames();
            if (!_busy) _previewWorkspace?.Dispose();
        };
    }

    internal void FocusCanvas() => _viewport.Focus();

    internal void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        if (active)
        {
            if (_boardText == null || _frame == null || _pending) RequestRender();
        }
        else
        {
            _lastMouse = null;
            _timer.Stop();
            _renderCancellation?.Cancel();
        }
    }

    internal void InvalidateBoard()
    {
        _boardRevision++;
        _boardText = null;
        _renderCancellation?.Cancel();
        ClearFrames();
        RequestRender();
    }

    private void ClearFrames()
    {
        _frame = null;
        foreach (var entry in _recentFrames) entry.Frame.Dispose();
        _recentFrames.Clear();
    }

    private void BuildToolbar()
    {
        Add("3D 모델 다시 불러오기 (F5)", "import3d", "redo", InvalidateBoard);
        Add("이미지 복사 (Ctrl+C)", "copy", "copy", CopyImage);
        Add("이미지 내보내기 (Ctrl+E)", "save_as", "save", () => _ = ExportImage());
        Add("확대", "zoom_in", "zoomIn", () => Zoom(1.2f));
        Add("축소", "zoom_out", "zoomOut", () => Zoom(1 / 1.2f));
        Add("화면 맞춤 (Home)", "zoom_fit_in_page", "zoom", Fit);
        Add("등각 보기", "zoom_center", "3d", () => Face("iso"));
        Add("상면", "view_top", "layer", () => Face("top"));
        Add("하면", "view_bottom", "layer", () => Face("bottom"));
        Add("좌측", "view_left", "mirror_h", () => Face("left"));
        Add("우측", "view_right", "mirror_h", () => Face("right"));
        Add("정면", "view_front", "layer", () => Face("front"));
        Add("후면", "view_back", "layer", () => Face("back"));
        Add("X축 회전", "rotate_cw_x", "redo", () => Rotate(15, 0, 0));
        Add("Y축 회전", "rotate_cw_y", "redo", () => Rotate(0, 15, 0));
        Add("Z축 회전", "rotate_cw_z", "redo", () => Rotate(0, 0, 15));
        _perspectiveButton = Add("원근 / 직교 투영", "ortho", "3d", () => ChangeCamera(_camera with { Perspective = !_camera.Perspective }));
        Add("모양 패널 표시 / 숨기기", "layers_manager", "settings", () => AppearanceToggleRequested?.Invoke());

        Button Add(string title, string icon, string fallback, Action action)
        {
            var button = new Button { Text = title, FlatStyle = FlatStyle.Flat, BackColor = Theme.BgSecondary };
            button.FlatAppearance.BorderColor = Theme.BorderSubtle;
            button.Click += (_, _) => { action(); _viewport.Focus(); };
            _toolbar.Controls.Add(button);
            _icons.Add((icon, fallback));
            return button;
        }
    }

    private void AddQualityButtons()
    {
        Button AddMode(string text, string icon, string fallback, bool high)
        {
            var button = PcbLayerPanel.NewButton(text);
            button.AutoSize = true;
            button.TextImageRelation = TextImageRelation.ImageBeforeText;
            button.Padding = new Padding(4, 0, 4, 0);
            button.Image = SchematicMenuIcons.Create(icon, fallback, 16);
            button.Disposed += (_, _) => button.Image?.Dispose();
            button.Click += (_, _) =>
            {
                if (_highQuality != high)
                {
                    _highQuality = high;
                    RefreshButtons();
                    RequestRender();
                }
                _viewport.Focus();
            };
            _toolbar.Controls.Add(button);
            return button;
        }
        _draftButton = AddMode("간략히 보기", "3d_viewer", "3d", false);
        _qualityButton = AddMode("고품질", "ray_tracing", "settings", true);
    }

    private static readonly (string Key, string Name, PcbLayer? Layer, bool Enabled, Color? Color)[] Layers =
    [
        ("board", "기판 본체", null, true, Color.FromArgb(171, 134, 78)),
        ("copper", "전면 구리", PcbLayer.FCu, true, Color.Goldenrod),
        ("copper_bottom", "후면 구리", PcbLayer.BCu, true, Color.Goldenrod),
        ("soldermask_top", "전면 솔더 마스크", PcbLayer.FMask, true, Color.SeaGreen),
        ("soldermask_bottom", "후면 솔더 마스크", PcbLayer.BMask, true, Color.SeaGreen),
        ("silkscreen_top", "전면 실크", PcbLayer.FSilkS, true, Color.WhiteSmoke),
        ("silkscreen_bottom", "후면 실크", PcbLayer.BSilkS, true, Color.WhiteSmoke),
        ("solderpaste", "솔더 페이스트", PcbLayer.FPaste, false, Color.LightGray),
        ("adhesive", "접착제", PcbLayer.FAdhes, false, Color.Maroon),
        ("plated_barrels", "도금 홀 벽", null, true, null),
        ("fp_references", "참조 번호", null, true, null),
        ("fp_values", "부품값", null, true, null),
        ("fp_text", "풋프린트 텍스트", null, true, null),
        ("smd_models", "SMD 모델", null, true, null),
        ("th_models", "관통 부품 모델", null, true, null),
        ("virtual_models", "가상 부품 모델", null, true, null),
        ("non_pos_file_models", "배치 파일 제외 부품", null, true, null),
        ("dnp_models", "미실장 부품", null, false, null)
    ];

    private void BuildAppearance()
    {
        var tabs = PcbLayerPanel.CreateLayerTabs();
        var options = new TabPage("표시 옵션") { BackColor = Theme.BgSecondary, AutoScroll = true };
        var objects = new TabPage("객체") { BackColor = Theme.BgSecondary, AutoScroll = true };
        tabs.TabPages.AddRange([objects, options]);
        var rows = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(8) };
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 37));
        foreach (var item in Layers)
        {
            int index = rows.RowCount++;
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
            var check = new CheckBox { Text = item.Name, Checked = item.Enabled, Dock = DockStyle.Fill,
                ForeColor = Theme.TextPrimary };
            _layers.Add(item.Key, check);
            check.CheckedChanged += (_, _) => { if (!_bulkUpdating) RequestRender(); };
            rows.Controls.Add(check, 0, index);
            if (item.Color is not { } initial) continue;
            var swatch = PcbLayerPanel.NewButton("");
            swatch.BackColor = initial;
            swatch.Dock = DockStyle.Fill;
            swatch.AccessibleName = item.Name + " 색상";
            swatch.Click += (_, _) =>
            {
                using var dialog = new ColorDialog { Color = swatch.BackColor, FullOpen = true };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                _colors[item.Key] = swatch.BackColor = dialog.Color;
                _stackup.Checked = false;
                RequestRender();
            };
            rows.Controls.Add(swatch, 1, index);
        }
        objects.Controls.Add(rows);

        var settings = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1,
            Padding = new Padding(10) };
        var defaults = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        defaults.Items.AddRange(["기본 3D 표시", "PCB 표시 레이어 따르기", "기판만 보기", "모든 항목 표시"]);
        defaults.SelectedIndex = 0;
        defaults.SelectionChangeCommitted += (_, _) =>
        {
            _bulkUpdating = true;
            foreach (var item in Layers)
                _layers[item.Key].Checked = defaults.SelectedIndex switch
                {
                    1 when item.Layer is { } layer => _pcbLayerVisible(layer) ||
                        (item.Key == "solderpaste" && _pcbLayerVisible(PcbLayer.BPaste)) ||
                        (item.Key == "adhesive" && _pcbLayerVisible(PcbLayer.BAdhes)),
                    2 => item.Enabled && !item.Key.EndsWith("_models", StringComparison.Ordinal),
                    3 => true,
                    _ => item.Enabled
                };
            _bulkUpdating = false;
            RequestRender();
        };
        settings.Controls.Add(new Label { Text = "모양 사전 설정", AutoSize = true });
        settings.Controls.Add(defaults);
        settings.Controls.Add(_stackup);
        settings.Controls.Add(_floor);
        settings.Controls.Add(_grid);
        settings.Controls.Add(_axis);
        _stackup.CheckedChanged += (_, _) => RequestRender();
        _floor.CheckedChanged += (_, _) => RequestRender();
        _grid.CheckedChanged += (_, _) => _viewport.Invalidate();
        _axis.CheckedChanged += (_, _) => _viewport.Invalidate();

        settings.Controls.Add(new Label { Text = "저장한 뷰 (Shift+Tab)", AutoSize = true, Margin = new Padding(3, 14, 3, 4) });
        settings.Controls.Add(_viewports);
        _viewports.SelectedIndexChanged += (_, _) =>
        {
            if (_viewports.SelectedIndex >= 0 && _viewports.SelectedIndex < _savedViews.Count)
                ChangeCamera(_savedViews[_viewports.SelectedIndex]);
        };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var save = PcbLayerPanel.NewButton("현재 뷰 저장");
        var remove = PcbLayerPanel.NewButton("삭제");
        save.Click += (_, _) =>
        {
            using var dialog = new InputDialog("뷰 이름");
            if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dialog.InputText)) return;
            _savedViews.Add(_camera);
            _viewports.Items.Add(dialog.InputText.Trim());
            _viewports.SelectedIndex = _savedViews.Count - 1;
        };
        remove.Click += (_, _) =>
        {
            int i = _viewports.SelectedIndex;
            if (i < 0) return;
            _savedViews.RemoveAt(i);
            _viewports.Items.RemoveAt(i);
        };
        actions.Controls.AddRange([save, remove]);
        settings.Controls.Add(actions);
        options.Controls.Add(settings);
        _appearance.Controls.Add(tabs);
    }

    private void RequestRender()
    {
        if (IsDisposed) return;
        _pending = true;
        _viewport.Invalidate();
        if (!_active) return;
        _timer.Stop();
        if (_lastMouse != null || ShowCachedFrame(CurrentPreviewKey())) return;
        _timer.Start();
    }

    private PreviewKey CurrentPreviewKey()
    {
        var size = BoundedSize(_viewport.ClientSize, _highQuality ? 2400 : 1000);
        string appearance = string.Join(",", _layers.Where(pair => pair.Value.Checked).Select(pair => pair.Key)) +
            "|" + string.Join(",", _colors.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value.ToArgb()}"));
        return new(_camera with { Pan = PointF.Empty }, size, _highQuality, _floor.Checked, _stackup.Checked, appearance);
    }

    private bool ShowCachedFrame(PreviewKey key)
    {
        int index = _recentFrames.FindIndex(entry => entry.Key == key);
        if (index < 0) return false;
        var entry = _recentFrames[index];
        _recentFrames.RemoveAt(index);
        _recentFrames.Insert(0, entry);
        SetPreviewFrame(key, entry.Frame);
        _pending = false;
        return true;
    }

    private void SetPreviewFrame(PreviewKey key, Bitmap frame)
    {
        _frame = frame;
        _renderedCamera = key.Camera;
        _renderError = false;
        if (!_exporting)
        {
            ++_progressGeneration;
            FinishProgress($"KiCad 3D  ·  {(key.High ? "고품질" : "간략히 보기")}  ·  {key.Size.Width} × {key.Size.Height}", true);
        }
        _viewport.Invalidate();
    }

    private void RefreshButtons()
    {
        if (_perspectiveButton == null) return;
        _perspectiveButton.BackColor = _camera.Perspective ? Theme.BgSelected : Theme.BgSecondary;
        _qualityButton.BackColor = _highQuality ? Theme.BgSelected : Theme.BgSecondary;
        _draftButton.BackColor = !_highQuality ? Theme.BgSelected : Theme.BgSecondary;
        _qualityButton.FlatAppearance.BorderColor = _highQuality ? Theme.AccentPrimary : Theme.BorderDefault;
        _draftButton.FlatAppearance.BorderColor = !_highQuality ? Theme.AccentPrimary : Theme.BorderDefault;
    }

    private void ChangeCamera(PcbThreeDimensionalCamera camera)
    {
        bool needRender = (_camera with { Pan = camera.Pan }) != camera;
        _camera = camera;
        RefreshButtons();
        if (needRender) RequestRender(); else _viewport.Invalidate();
    }

    private void Face(string side) => ChangeCamera(side == "iso"
        ? PcbThreeDimensionalCamera.Default with { Perspective = _camera.Perspective }
        : new(side, 0, 0, 0, 1, PointF.Empty, _camera.Perspective));

    private void Rotate(float x, float y, float z) => ChangeCamera(_camera with
    {
        X = (_camera.X + x) % 360, Y = (_camera.Y + y) % 360, Z = (_camera.Z + z) % 360
    });

    private void Zoom(float factor) => ChangeCamera(_camera with { Zoom = Math.Clamp(_camera.Zoom * factor, 0.12f, 25f) });
    private void Fit() => ChangeCamera(_camera with { Zoom = PcbThreeDimensionalCamera.Default.Zoom, Pan = PointF.Empty });

    internal bool HandleShortcut(Keys keys)
    {
        if (keys == Keys.F5) InvalidateBoard();
        else if (keys == (Keys.Control | Keys.F)) Face(_camera.Side == "bottom" ? "top" : "bottom");
        else if (keys == Keys.Home) Fit();
        else if (keys == (Keys.Control | Keys.C)) CopyImage();
        else if (keys == (Keys.Control | Keys.E)) _ = ExportImage();
        else if (keys == (Keys.Shift | Keys.Tab) && _viewports.Items.Count > 0)
            _viewports.SelectedIndex = (_viewports.SelectedIndex + 1) % _viewports.Items.Count;
        else if (keys == Keys.Left) Rotate(0, -15, 0);
        else if (keys == Keys.Right) Rotate(0, 15, 0);
        else if (keys == Keys.Up) Rotate(-15, 0, 0);
        else if (keys == Keys.Down) Rotate(15, 0, 0);
        else return false;
        return true;
    }

    private string BoardSnapshot()
    {
        if (_boardText != null) return _boardText;
        var (board, path) = _getBoard();
        if (!board.AllItems().Any()) throw new InvalidOperationException("3D로 표시할 PCB가 없습니다.");
        _sourcePath = path;
        return _boardText = PcbThreeDimensionalRender.Snapshot(board, path);
    }

    private Task<Bitmap> Render(Size size, PcbThreeDimensionalCamera camera, bool high, CancellationToken token,
        PcbThreeDimensionalRender.PreviewWorkspace? preview = null, IProgress<string>? progress = null) =>
        PcbThreeDimensionalRender.RenderAsync(BoardSnapshot(), _sourcePath, camera,
            _layers.Where(pair => pair.Value.Checked).Select(pair => pair.Key).ToArray(),
            new Dictionary<string, Color>(_colors), size, high, _floor.Checked, _stackup.Checked, token, preview, progress);

    private (int Job, IProgress<string> Reporter) BeginProgress(string title)
    {
        int job = ++_progressGeneration;
        _status.Text = title + " · 기판 준비 중…";
        _progress.Value = 0;
        _progress.Style = ProgressBarStyle.Marquee;
        _progress.MarqueeAnimationSpeed = 25;
        var reporter = new Progress<string>(line =>
        {
            if (IsDisposed || _progressGeneration != job) return;
            var match = System.Text.RegularExpressions.Regex.Match(line,
                @"^(?:Rendering|렌더링)\s*:\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success && int.TryParse(match.Groups[1].Value, out int value))
            {
                _progress.Style = ProgressBarStyle.Continuous;
                _progress.Value = Math.Clamp(value, 0, _progress.Maximum);
                _status.Text = $"{title} · {_progress.Value}%";
            }
            else if (_progress.Style == ProgressBarStyle.Marquee)
            {
                _status.Text = title + " · " + line;
                _status.AccessibleDescription = line;
            }
        });
        return (job, reporter);
    }

    private void FinishProgress(string text, bool complete)
    {
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Value = complete ? _progress.Maximum : 0;
        _status.Text = text;
    }

    private async Task RenderPreview()
    {
        var key = CurrentPreviewKey();
        if (ShowCachedFrame(key)) return;
        _pending = false;
        _busy = true;
        _inFlight = key;
        _renderError = false;
        var progress = _exporting ? default : BeginProgress("3D 미리보기 렌더링");
        int revision = _boardRevision;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _renderCancellation = cancellation;
        try
        {
            _previewWorkspace ??= new PcbThreeDimensionalRender.PreviewWorkspace();
            var frame = await Render(key.Size, key.Camera, key.High, cancellation.Token, _previewWorkspace,
                progress.Reporter);
            if (IsDisposed || revision != _boardRevision || !_active || cancellation.IsCancellationRequested)
            {
                frame.Dispose();
                return;
            }
            _recentFrames.Insert(0, (key, frame));
            if (_frame == null || CurrentPreviewKey() == key) SetPreviewFrame(key, frame);
            if (_recentFrames.Count > 6)
            {
                int oldest = _recentFrames.FindLastIndex(entry => !ReferenceEquals(entry.Frame, _frame));
                _recentFrames[oldest].Frame.Dispose();
                _recentFrames.RemoveAt(oldest);
            }
        }
        catch (OperationCanceledException)
        {
            _pending = true;
            if (!IsDisposed && progress.Job == _progressGeneration)
            {
                ++_progressGeneration;
                FinishProgress("3D 렌더링 대기 중", false);
            }
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException or
            UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (!IsDisposed)
            {
                _renderError = true;
                if (progress.Job == _progressGeneration)
                {
                    ++_progressGeneration;
                    FinishProgress(error.Message.Split('\n')[0], false);
                    _status.AccessibleDescription = error.Message;
                }
            }
        }
        finally
        {
            _renderCancellation = null;
            _inFlight = null;
            _busy = false;
            if (IsDisposed) _previewWorkspace?.Dispose();
            else
            {
                _viewport.Invalidate();
                if (_active && _pending) RequestRender();
            }
        }
    }

    private static Size BoundedSize(Size size, int maximum)
    {
        float factor = Math.Min(1, maximum / (float)Math.Max(1, Math.Max(size.Width, size.Height)));
        return new(Math.Max(64, (int)(size.Width * factor)), Math.Max(64, (int)(size.Height * factor)));
    }

    private void CopyImage()
    {
        if (_frame == null) return;
        using var image = new Bitmap(Math.Max(1, _viewport.Width), Math.Max(1, _viewport.Height));
        using (var g = Graphics.FromImage(image)) DrawViewport(g, new Rectangle(Point.Empty, image.Size), overlays: false);
        try { Clipboard.SetImage(image); }
        catch (System.Runtime.InteropServices.ExternalException) { _status.Text = "클립보드에 접근할 수 없습니다."; }
    }

    private async Task ExportImage()
    {
        if (_exporting) return;
        using var file = new SaveFileDialog { Filter = "PNG 이미지 (*.png)|*.png|JPEG 이미지 (*.jpg)|*.jpg",
            DefaultExt = "png", FileName = "PCB-3D" };
        if (file.ShowDialog(this) != DialogResult.OK) return;
        using var settings = new ThemedDialog { Text = "3D 이미지 내보내기", ClientSize = new Size(320, 170),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false };
        var size = BoundedSize(_viewport.ClientSize, 2400);
        var width = new NumericUpDown { Minimum = 64, Maximum = 4000, Value = size.Width, Dock = DockStyle.Fill };
        var height = new NumericUpDown { Minimum = 64, Maximum = 4000, Value = size.Height, Dock = DockStyle.Fill };
        var high = new CheckBox { Text = "고품질 렌더링", Checked = true, AutoSize = true };
        var transparent = new CheckBox { Text = "투명 배경", AutoSize = true, Enabled = file.FilterIndex == 1 };
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(8) };
        PcbLayerPanel.AddSetting(table, "가로 (px)", width);
        PcbLayerPanel.AddSetting(table, "세로 (px)", height);
        PcbLayerPanel.AddSetting(table, "", high);
        PcbLayerPanel.AddSetting(table, "", transparent);
        var accept = new Button { Text = "내보내기", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom };
        settings.AcceptButton = accept;
        settings.Controls.Add(table);
        settings.Controls.Add(accept);
        if (settings.ShowDialog(this) != DialogResult.OK) return;
        var camera = _camera;
        _exporting = true;
        var progress = BeginProgress("3D 이미지 내보내기");
        try
        {
            var outputSize = new Size((int)width.Value, (int)height.Value);
            using var frame = await Render(outputSize, camera, high.Checked, _lifetime.Token, progress: progress.Reporter);
            using var image = new Bitmap(outputSize.Width, outputSize.Height);
            using (var g = Graphics.FromImage(image))
            {
                var rect = new Rectangle(Point.Empty, outputSize);
                if (!transparent.Checked) PaintBackground(g, rect);
                g.DrawImage(frame, new RectangleF(camera.Pan.X * rect.Width, camera.Pan.Y * rect.Height, rect.Width, rect.Height));
            }
            image.Save(file.FileName, file.FilterIndex == 2 ? ImageFormat.Jpeg : ImageFormat.Png);
            if (!IsDisposed)
            {
                ++_progressGeneration;
                FinishProgress("3D 이미지 저장 완료", true);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException or
            UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
        {
            if (!IsDisposed)
            {
                ++_progressGeneration;
                FinishProgress("3D 이미지 내보내기 실패", false);
                MessageBox.Show(this, error.Message, "3D 이미지", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally { _exporting = false; }
    }

    private static void PaintBackground(Graphics g, Rectangle bounds)
    {
        if (bounds.Width < 1 || bounds.Height < 1) return;
        using var brush = new LinearGradientBrush(bounds, Color.FromArgb(209, 218, 235),
            Color.FromArgb(77, 87, 111), LinearGradientMode.Vertical);
        g.FillRectangle(brush, bounds);
    }

    private void DrawViewport(Graphics g, Rectangle bounds, bool overlays)
    {
        PaintBackground(g, bounds);
        if (_frame != null)
        {
            var state = g.Save();
            g.InterpolationMode = _lastMouse != null ? InterpolationMode.Low :
                _highQuality ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear;
            g.TranslateTransform(bounds.Width * (0.5f + _camera.Pan.X), bounds.Height * (0.5f + _camera.Pan.Y));
            bool sameSide = _renderedCamera.Side == _camera.Side;
            if (sameSide) g.RotateTransform(-(_camera.Z - _renderedCamera.Z));
            float zoom = sameSide ? _camera.Zoom / _renderedCamera.Zoom : 1;
            float Tilt(float current, float rendered) =>
                Math.Clamp((1 + Math.Abs(MathF.Cos(current * MathF.PI / 180))) /
                    (1 + Math.Abs(MathF.Cos(rendered * MathF.PI / 180))), 0.65f, 1.45f);
            float w = bounds.Width * zoom * (sameSide ? Tilt(_camera.Y, _renderedCamera.Y) : 1);
            float h = bounds.Height * zoom * (sameSide ? Tilt(_camera.X, _renderedCamera.X) : 1);
            g.DrawImage(_frame, new RectangleF(-w / 2, -h / 2, w, h));
            g.Restore(state);
        }
        else if (overlays)
        {
            TextRenderer.DrawText(g, _renderError ? _status.Text : "PCB 3D 보기 준비 중…", Theme.FontNormal, bounds,
                Color.FromArgb(35, 44, 61), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis);
        }
        if (!overlays) return;
        if (_grid.Checked)
        {
            using var pen = new Pen(Color.FromArgb(46, 242, 247, 255));
            for (int x = bounds.Width / 2 % 32; x < bounds.Width; x += 32) g.DrawLine(pen, x, 0, x, bounds.Height);
            for (int y = bounds.Height / 2 % 32; y < bounds.Height; y += 32) g.DrawLine(pen, 0, y, bounds.Width, y);
        }
        if (_axis.Checked)
        {
            var origin = new Point(40, bounds.Height - 38);
            var state = g.Save();
            g.TranslateTransform(origin.X, origin.Y);
            g.RotateTransform(-_camera.Z);
            var axis = new[] { (Color.Firebrick, "X", new Point(23, 0)),
                (Color.ForestGreen, "Y", new Point(0, -22)), (Color.RoyalBlue, "Z", new Point(-12, 13)) };
            foreach (var (color, label, point) in axis)
            {
                using var pen = new Pen(color, 2);
                g.DrawLine(pen, Point.Empty, point);
                using var brush = new SolidBrush(color);
                g.DrawString(label, Theme.FontSmall, brush, point);
            }
            g.Restore(state);
        }
    }

    private sealed class Viewport : Control
    {
        private readonly PcbThreeDimensionalView _owner;
        internal Viewport(PcbThreeDimensionalView owner)
        {
            _owner = owner;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            TabStop = true;
        }
        protected override void OnPaint(PaintEventArgs e) => _owner.DrawViewport(e.Graphics, ClientRectangle, overlays: true);
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            _owner._lastMouse = e.Location;
            _owner._dragButton = e.Button;
            Capture = true;
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_owner._lastMouse is not { } last) return;
            int dx = e.X - last.X, dy = e.Y - last.Y;
            _owner._lastMouse = e.Location;
            if (_owner._dragButton == MouseButtons.Left && (ModifierKeys & Keys.Shift) == 0)
                _owner.Rotate(dy * 0.55f, dx * 0.55f, 0);
            else
            {
                var camera = _owner._camera;
                _owner.ChangeCamera(camera with { Pan = new PointF(camera.Pan.X + dx / (float)Math.Max(1, Width),
                    camera.Pan.Y + dy / (float)Math.Max(1, Height)) });
            }
            base.OnMouseMove(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            _owner._lastMouse = null;
            Capture = false;
            if (_owner._pending) _owner.RequestRender();
            base.OnMouseUp(e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture && _owner._lastMouse != null)
            {
                _owner._lastMouse = null;
                if (_owner._pending) _owner.RequestRender();
            }
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            _owner.Zoom(MathF.Pow(1.2f, e.Delta / 120f));
            base.OnMouseWheel(e);
        }
    }
}
