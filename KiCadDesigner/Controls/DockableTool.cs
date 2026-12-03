namespace KiCadDesigner.Controls;

internal enum ToolPosition { Left, Right, Top, Bottom, Floating, Hidden }

internal sealed class DockableTool
{
    private readonly Form _owner;
    private readonly Panel _workspace;
    private readonly Panel _pane;
    private readonly Splitter _splitter;
    private readonly string _title;
    private readonly Control _content;
    private readonly Label _name;
    private readonly Button _options;
    private readonly Button _collapse;
    private readonly ToolTip _hints = new();
    private bool _collapsed;
    private bool _restoreFloating;
    private ToolPosition _lastDock = ToolPosition.Right;
    private Form? _floating;
    private Rectangle? _floatingBounds;
    private bool _active;
    private bool _reparenting;
    private int _sideSize = Theme.RightPanelWidth;
    private int _rowSize = 245;
    public ToolPosition Position { get; private set; } = ToolPosition.Right;

    public DockableTool(Form owner, Panel workspace, string title, Control content, ToolPosition initial = ToolPosition.Right,
        int sideSize = Theme.RightPanelWidth, int rowSize = 245)
    {
        _sideSize = sideSize;
        _rowSize = rowSize;
        _owner = owner;
        _workspace = workspace;
        _title = title;
        _content = content;
        _pane = new Panel { BackColor = Theme.BorderSubtle, Padding = new Padding(1), Width = _sideSize };
        _splitter = new ThemedSplitter { Width = 3, Height = 3, MinSize = 155, MinExtra = 300, BackColor = Theme.BorderSubtle };
        var header = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = Theme.BgTertiary };
        _name = new Label { Text = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(9, 0, 0, 0), ForeColor = Theme.TextPrimary };
        _options = new Button { Text = "도킹 ▾", Dock = DockStyle.Right, Width = 78, FlatStyle = FlatStyle.Flat,
            BackColor = Theme.BgSecondary, ForeColor = Theme.TextPrimary, AccessibleName = title + " 도킹 메뉴" };
        _options.FlatAppearance.BorderColor = Theme.BorderDefault;
        var menu = new ContextMenuStrip { Renderer = new DarkMenuRenderer() };
        foreach (var (position, text) in new[]
        {
            (ToolPosition.Left, "왼쪽에 도킹"), (ToolPosition.Right, "오른쪽에 도킹"),
            (ToolPosition.Top, "위쪽에 도킹"), (ToolPosition.Bottom, "아래쪽에 도킹"),
            (ToolPosition.Floating, "별도 창으로 분리"), (ToolPosition.Hidden, "숨기기")
        })
            menu.Items.Add(text, null, (_, _) => SetPosition(position));
        _options.Click += (_, _) => menu.Show(_options, new Point(0, _options.Height));
        _collapse = new Button { Text = "»", Dock = DockStyle.Right, Width = 34, FlatStyle = FlatStyle.Flat,
            BackColor = Theme.BgSecondary, ForeColor = Theme.TextPrimary };
        _collapse.FlatAppearance.BorderColor = Theme.BorderDefault;
        _collapse.Click += (_, _) => ToggleCollapsed();
        header.Controls.Add(_name);
        header.Controls.Add(_options);
        header.Controls.Add(_collapse);
        content.Dock = DockStyle.Fill;
        _pane.Controls.Add(content);
        _pane.Controls.Add(header);
        _pane.Visible = false;
        _splitter.Visible = false;
        workspace.Controls.Add(_splitter);
        workspace.Controls.Add(_pane);
        _splitter.SplitterMoved += (_, _) => RememberDockSize();
        _owner.FormClosed += (_, _) =>
        {
            menu.Dispose();
            _hints.Dispose();
            if (_floating == null) return;
            _reparenting = true;
            _floating.Dispose();
        };
        _pane.DpiChangedAfterParent += (_, _) => { if (_collapsed) UpdateVisibility(); };
        SetPosition(initial);
    }

    private void RememberDockSize()
    {
        if (_collapsed) return;
        if (Position is ToolPosition.Left or ToolPosition.Right && _pane.Width >= 155) _sideSize = _pane.Width;
        if (Position is ToolPosition.Top or ToolPosition.Bottom && _pane.Height >= 155) _rowSize = _pane.Height;
    }

    public void SetActive(bool active)
    {
        _active = active;
        UpdateVisibility();
    }

    public void RestoreHidden()
    {
        if (Position == ToolPosition.Hidden) SetPosition(_lastDock);
    }

    public void SetPosition(ToolPosition position)
    {
        if (!_reparenting) RememberDockSize();
        _collapsed = false;
        _restoreFloating = false;
        if (position is ToolPosition.Left or ToolPosition.Right or ToolPosition.Top or ToolPosition.Bottom)
            _lastDock = position;
        if (_floating != null)
        {
            _floatingBounds = _floating.Bounds;
            _reparenting = true;
            _floating.Controls.Remove(_pane);
            _floating.Dispose();
            _floating = null;
            _reparenting = false;
        }
        Position = position;
        if (position == ToolPosition.Floating)
        {
            var window = new ThemedDialog { Text = _title, FormBorderStyle = FormBorderStyle.SizableToolWindow,
                ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, MinimumSize = new Size(240, 180),
                Bounds = _floatingBounds ?? new Rectangle(_owner.Right - 330, _owner.Top + 100, 315, 540) };
            window.FormClosing += (_, e) =>
            {
                if (_reparenting || e.CloseReason != CloseReason.UserClosing) return;
                e.Cancel = true;
                window.BeginInvoke(() => SetPosition(ToolPosition.Hidden));
            };
            _pane.Dock = DockStyle.Fill;
            window.Controls.Add(_pane);
            _floating = window;
        }
        else
        {
            if (_pane.Parent != _workspace) _workspace.Controls.Add(_pane);
            DockStyle edge = position switch
            {
                ToolPosition.Left => DockStyle.Left, ToolPosition.Top => DockStyle.Top,
                ToolPosition.Bottom => DockStyle.Bottom, _ => DockStyle.Right
            };
            _pane.Dock = edge;
            _splitter.Dock = edge;
            RestoreDockSize();
            _workspace.Controls.SetChildIndex(_pane, _workspace.Controls.Count - 1);
            _workspace.Controls.SetChildIndex(_splitter, _workspace.Controls.Count - 2);
        }
        UpdateVisibility();
    }

    private void RestoreDockSize()
    {
        if (Position is ToolPosition.Left or ToolPosition.Right)
        {
            _pane.Width = Math.Min(_sideSize, _workspace.ClientSize.Width < 450 ? _sideSize : _workspace.ClientSize.Width - 310);
            _splitter.Width = 3;
        }
        else if (Position is ToolPosition.Top or ToolPosition.Bottom)
        {
            _pane.Height = Math.Min(_rowSize, _workspace.ClientSize.Height < 400 ? _rowSize : _workspace.ClientSize.Height - 245);
            _splitter.Height = 3;
        }
    }

    private void ToggleCollapsed()
    {
        if (_collapsed && _restoreFloating)
        {
            SetPosition(ToolPosition.Floating);
            return;
        }
        if (!_collapsed)
        {
            bool floating = Position == ToolPosition.Floating;
            if (floating) SetPosition(_lastDock);
            RememberDockSize();
            _restoreFloating = floating;
        }
        _collapsed = !_collapsed;
        if (!_collapsed) RestoreDockSize();
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        bool show = _active && Position != ToolPosition.Hidden;
        bool narrow = _collapsed && Position is ToolPosition.Left or ToolPosition.Right;
        int strip = Math.Max(34, 34 * _pane.DeviceDpi / 96);
        _content.Visible = !_collapsed;
        _options.Visible = !_collapsed;
        _name.Visible = !narrow;
        _collapse.Width = narrow ? strip : 34;
        _collapse.Text = _collapsed ? "«" : "»";
        _collapse.AccessibleName = _title + (_collapsed ? " 펼치기" : " 접기");
        _hints.SetToolTip(_collapse, _collapse.AccessibleName);
        if (narrow) _pane.Width = strip;
        else if (_collapsed) _pane.Height = _collapse.Parent!.Height;
        _pane.Visible = show;
        _splitter.Visible = show && !_collapsed && Position != ToolPosition.Floating;
        if (_floating != null)
        {
            if (_active && !_floating.Visible && _owner.Visible) _floating.Show(_owner);
            else if (!_active) _floating.Hide();
        }
        _workspace.PerformLayout();
    }
}
