using System.Globalization;
using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;
using Node = KiCadDesigner.PCB.PcbFileIo.SNode;

namespace KiCadDesigner.Controls;

internal sealed partial class LibraryEditor : UserControl
{
    private readonly bool _footprint;
    private readonly TreeView _library = new() { Dock = DockStyle.Fill, HideSelection = false };
    private readonly TextBox _search = new() { Dock = DockStyle.Top, PlaceholderText = "라이브러리 필터" };
    private readonly DataGridView _properties = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
    };
    private readonly ToolStrip _toolbar = new() { GripStyle = ToolStripGripStyle.Hidden, ImageScalingSize = new(24, 24) };
    private readonly FlowLayoutPanel _icons = new() { Dock = DockStyle.Top, AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(2), BackColor = Theme.BgTertiary };
    private readonly List<(string Name, string Fallback)> _glyphs = [];
    private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 24, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ComboBox _unit = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 105 };
    private readonly ToolStripComboBox _layer = new() { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 115 };
    private readonly ToolStripComboBox _gridSize = new() { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 86 };
    private readonly ToolStripComboBox _padType = new() { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 92 };
    private readonly ToolStripComboBox _zoomBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false };
    private readonly Dictionary<PcbLayer, CheckBox> _layers = [];
    private readonly Dictionary<PcbLayer, Button> _layerLabels = [];
    private readonly bool[] _visibleCategories = [true, true, true];
    private readonly Dictionary<string, VisibilityButton> _fieldVisibility = new(StringComparer.OrdinalIgnoreCase);
    private VisibilityButton? _symbolNameVisibility;
    internal Control? LayerPanel { get; }
    private readonly Dictionary<string, string[]> _symbols = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _sources = [];
    private readonly System.Windows.Forms.Timer _indexTimer = new() { Interval = 300 };
    private readonly HashSet<string> _readOnlySources = new(StringComparer.OrdinalIgnoreCase);
    private readonly CheckBox[] _selectionFilter;
    internal Control SelectionFilterPanel { get; }
    private readonly Stack<Snapshot> _undo = new(), _redo = new();
    private readonly EditorCanvas _canvas;
    private Node? _document, _item, _selected;
    private string? _path, _saved;
    private Action<string>? _savePlaced;
    private bool _initialized;
    private bool _grid = true;
    private string _tool = "select";
    private PointF? _start;
    private PointF? _mid;
    private Button _undoButton = null!, _redoButton = null!, _saveButton = null!, _saveAsButton = null!;
    private readonly ToolStripLabel _docName = new();
    private readonly Dictionary<string, Button> _modeButtons = new();
    private bool _refreshing;
    private record Entry(string Path, string? Name);
    private record Snapshot(string Data, int Index);
    private record Atom(Node Node, int Index, bool Numeric);
    private static readonly string[] LayerNames =
        ["F.Cu", "B.Cu", "F.SilkS", "B.SilkS", "F.Mask", "B.Mask", "F.Paste", "B.Paste",
         "F.Fab", "B.Fab", "F.CrtYd", "B.CrtYd", "Edge.Cuts", "Dwgs.User", "Cmts.User"];
    private static readonly string[] PinTypes =
        ["input", "output", "bidirectional", "tri_state", "passive", "free", "unspecified", "power_in",
         "power_out", "open_collector", "open_emitter", "no_connect"];
    private static readonly string[] PinShapes =
        ["line", "inverted", "clock", "inverted_clock", "input_low", "clock_low", "output_low", "edge_clock_high", "non_logic"];
    private string Format => _footprint ? ".kicad_mod" : ".kicad_sym";
    private string FileFilter => $"KiCad (*{Format})|*{Format}";
    private bool Dirty => _document != null && _document.Serialize() != _saved;

    internal LibraryEditor(bool footprint)
    {
        _footprint = footprint;
        Dock = DockStyle.Fill;
        _canvas = new EditorCanvas(this) { Dock = DockStyle.Fill };
        _properties.Columns.Add("name", "속성");
        _properties.Columns[0].ReadOnly = true;
        _properties.Columns.Add("value", "값");
        _properties.CellValidating += ValidateProperty;
        _properties.CellEndEdit += (_, e) => ApplyProperty(e.RowIndex);
        _library.BeforeExpand += (_, e) => { if (e.Node is { } node) PopulateLibrary(node); };
        _library.NodeMouseDoubleClick += (_, e) => { if (e.Node?.Tag is Entry entry) Run(() => Open(entry)); };
        _library.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && _library.SelectedNode?.Tag is Entry entry)
            {
                Run(() => Open(entry));
                e.SuppressKeyPress = true;
            }
        };
        _search.TextChanged += (_, _) =>
        {
            RefreshLibrary();
            _indexTimer.Stop();
            if (_search.Text.Trim().Length > 0) _indexTimer.Start();
        };
        _indexTimer.Tick += async (_, _) =>
        {
            _indexTimer.Stop();
            await IndexLibraries();
        };
        Disposed += (_, _) => _indexTimer.Dispose();
        _unit.SelectedIndexChanged += (_, _) =>
        {
            if (!_refreshing) Select(_item);
        };

        var sidebar = new ThemedSplitContainer { Dock = DockStyle.Fill, BackColor = Theme.BorderSubtle, Orientation = Orientation.Horizontal,
            Size = new(260, 520), SplitterDistance = 255, Panel1MinSize = 60, Panel2MinSize = 65 };
        sidebar.Panel1.Padding = new Padding(1);
        sidebar.Panel2.Padding = new Padding(1);
        sidebar.Panel1.Controls.Add(_library);
        sidebar.Panel1.Controls.Add(_search);
        sidebar.Panel1.Controls.Add(Header("라이브러리 · 더블 클릭하여 열기"));
        sidebar.Panel2.Controls.Add(_properties);
        _selectionFilter = new[] { footprint ? "패드" : "핀", "텍스트", "그래픽" }
            .Select(label => new CheckBox { Text = label, Checked = true, AutoSize = true }).ToArray();
        var all = new CheckBox { Text = "모든 항목", Checked = true, AutoSize = true };
        var filter = new Panel { BackColor = Theme.BgSecondary, AutoScroll = true };
        var options = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8) };
        options.Controls.Add(all);
        for (int i = 0; i < _selectionFilter.Length; i++)
        {
            var box = _selectionFilter[i];
            if (_footprint) options.Controls.Add(box);
            else
            {
                int category = i;
                var group = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(4, 0, 5, 0) };
                var eye = new VisibilityButton(box.Text, visible =>
                {
                    _visibleCategories[category] = visible;
                    if (!visible && _selected != null && _selected != _item && Category(_selected) == category)
                        Select(_item);
                    _canvas.Invalidate();
                });
                group.Controls.AddRange([eye, box]);
                options.Controls.Add(group);
            }
        }
        if (!footprint) filter.Controls.Add(BuildSymbolFieldVisibility());
        filter.Controls.Add(options);
        SelectionFilterPanel = filter;
        bool syncing = false;
        void ApplyFilter()
        {
            if (_selected != null && _selected != _item && !PassesFilter(_selected)) Select(_item);
        }
        all.CheckedChanged += (_, _) =>
        {
            if (syncing) return;
            syncing = true;
            foreach (var box in _selectionFilter) box.Checked = all.Checked;
            syncing = false;
            ApplyFilter();
        };
        foreach (var box in _selectionFilter)
            box.CheckedChanged += (_, _) =>
            {
                if (syncing) return;
                syncing = true;
                all.Checked = _selectionFilter.All(item => item.Checked);
                syncing = false;
                ApplyFilter();
            };
        sidebar.Panel2.Controls.Add(Header("속성"));
        var layout = new ThemedSplitContainer { Dock = DockStyle.Fill, BackColor = Theme.BorderSubtle, Size = new(870, 560),
            SplitterDistance = 260, Panel1MinSize = 140, Panel2MinSize = 150 };
        layout.Panel1.Controls.Add(sidebar);
        layout.Panel2.Controls.Add(_canvas);

        _saveButton = AddButton("save", "save", "저장  Ctrl+S", () => Save(false));
        _saveAsButton = AddButton("save_as", "copy", "다른 이름으로 저장  Ctrl+Shift+S", () => Save(true));
        AddButton("new", "file", "새 항목", NewItem);
        AddButton("open_document", "project", "KiCad 파일 열기", OpenFile);
        _undoButton = AddButton("undo", "undo", "실행 취소  Ctrl+Z", () => Restore(_undo, _redo));
        _redoButton = AddButton("redo", "redo", "다시 실행  Ctrl+Y", () => Restore(_redo, _undo));
        _gridSize.Items.AddRange(footprint ? [0.25f, 0.5f, 1f, 1.27f, 2.54f] : [0.254f, 0.635f, 1.27f, 2.54f]);
        _gridSize.SelectedItem = footprint ? 0.5f : 1.27f;
        _gridSize.ToolTipText = "그리드 간격 (mm)";
        _gridSize.SelectedIndexChanged += (_, _) => _canvas.Invalidate();
        if (_footprint)
        {
            _layer.Items.AddRange(PcbLayerPanel.Layers.Select(PcbLayerInfo.Name).ToArray());
            _layer.SelectedItem = "F.SilkS";
            LayerPanel = BuildLayerPanel();
            _padType.Items.AddRange(["관통 패드", "전면 SMD", "후면 SMD"]);
            _padType.SelectedIndex = 0;
            _padType.ToolTipText = "새 패드 유형";
            ConfigureFootprintToolbar();
        }
        else
        {
            _toolbar.Items.Add(_gridSize);
            _toolbar.Items.Add(new ToolStripControlHost(_unit));
        }
        _toolbar.Items.Add(_docName);
        AddMode("select", "cursor", "cursor", "선택 / 이동");
        AddMode("terminal", footprint ? "pad" : "pin", footprint ? "via" : "dimension",
            footprint ? "패드 배치" : "핀 배치");
        AddMode("line", "add_line", "line", "선 그리기");
        AddMode("rect", "add_rectangle", "rect", "사각형 그리기");
        AddMode("circle", "add_circle", "circle", "원 그리기");
        AddMode("arc", "add_arc", "arc", "원호 그리기 · 시작, 중간, 끝");
        AddMode("text", "add_text", "text", "텍스트 배치");
        AddButton("zoom_in", "zoomIn", "확대", () => _canvas.Zoom(1.25f, _canvas.Center));
        AddButton("zoom_out", "zoomOut", "축소", () => _canvas.Zoom(0.8f, _canvas.Center));
        AddButton("zoom_fit_in_page", "zoom", "화면 맞춤  Home", _canvas.Fit);
        AddButton("grid", "grid", "그리드 표시", () => SetLibraryGrid(!_grid));
        AddButton("rotate_ccw", "redo", "선택 항목 90° 회전  R", RotateSelection);
        AddButton("delete", "delete", "선택 항목 삭제  Delete", DeleteSelection);

        Controls.Add(layout);
        Controls.Add(_status);
        if (_footprint)
        {
            _toolbar.Dock = DockStyle.None;
            _toolbar.AutoSize = false;
            _toolbar.BackColor = Theme.BgTertiary;
            _icons.Controls.Add(_toolbar);
            _icons.SizeChanged += (_, _) => SizeFootprintToolbar();
            _toolbar.DpiChangedAfterParent += (_, _) => SizeFootprintToolbar();
        }
        else Controls.Add(_toolbar);
        Controls.Add(_icons);
        MainForm.UseToolbarIcons(_icons, _glyphs.ToArray());
        if (_footprint) SizeFootprintToolbar();
        SetTool("select");
        UpdateButtons();
    }

    private static Label Header(string text) => new()
    {
        Text = text, Dock = DockStyle.Top, Height = 25,
        Padding = new(7, 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft,
        BackColor = Theme.BgSecondary, ForeColor = Theme.TextPrimary
    };

    private Button AddButton(string icon, string fallback, string title, Action command)
    {
        var button = new Button
        {
            Text = title, FlatStyle = FlatStyle.Flat, BackColor = Theme.BgSecondary, ForeColor = Theme.TextPrimary
        };
        button.FlatAppearance.BorderColor = Theme.BorderSubtle;
        button.Click += (_, _) => Run(command);
        _icons.Controls.Add(button);
        _glyphs.Add((icon, fallback));
        return button;
    }

    private void AddMode(string id, string icon, string fallback, string title) =>
        _modeButtons.Add(id, AddButton(icon, fallback, title, () =>
        {
            SetTool(id);
            _canvas.Focus();
        }));

    private void SetTool(string tool)
    {
        _tool = tool;
        _start = null;
        _mid = null;
        foreach (var (id, button) in _modeButtons)
            button.BackColor = id == tool ? Theme.BgSelected : Theme.BgSecondary;
        _canvas.Cursor = tool == "select" ? Cursors.Default : Cursors.Cross;
        _canvas.Invalidate();
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or FormatException or InvalidOperationException)
        {
            MessageBox.Show(this, error.Message, _footprint ? "풋프린트 편집기" : "심볼 편집기",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData) =>
        (_savePlaced != null && HandleShortcut(keyData)) || base.ProcessCmdKey(ref message, keyData);

    internal bool HandleShortcut(Keys key)
    {
        if (_footprint && key == (Keys.Control | Keys.Tab) && _libraryPresets is { Items.Count: > 0 } presets)
        {
            presets.SelectedIndex = (presets.SelectedIndex + 1) % presets.Items.Count;
            return true;
        }
        if (key == (Keys.Control | Keys.S)) Run(() => Save(false));
        else if (key == (Keys.Control | Keys.Shift | Keys.S)) Run(() => Save(true));
        else if (key == (Keys.Control | Keys.O)) Run(OpenFile);
        else if (key == (Keys.Control | Keys.N)) Run(NewItem);
        else if (_canvas.Focused && key == Keys.Delete) DeleteSelection();
        else if (_canvas.Focused && key == Keys.R) RotateSelection();
        else if (_canvas.Focused && key == Keys.Home) _canvas.Fit();
        else if (_canvas.Focused && key == Keys.Escape) { SetTool("select"); Select(_item); }
        else if (!_search.Focused && !_properties.IsCurrentCellInEditMode && key == (Keys.Control | Keys.Z)) Restore(_undo, _redo);
        else if (!_search.Focused && !_properties.IsCurrentCellInEditMode && key == (Keys.Control | Keys.Y)) Restore(_redo, _undo);
        else return false;
        return true;
    }

    internal void InitializeLibrary(string? projectDirectory)
    {
        if (projectDirectory != null && Directory.Exists(projectDirectory))
        {
            Run(() =>
            {
                int count = _sources.Count;
                AddRoot(projectDirectory, false);
                if (_sources.Count != count) RefreshLibrary();
            });
        }
        if (_initialized) return;
        _initialized = true;
        Run(() =>
        {
            string subfolder = _footprint ? "footprints" : "symbols";
            string? configured = DesignerSettings.PathValue(_footprint ? "KICAD10_FOOTPRINT_DIR" : "KICAD10_SYMBOL_DIR");
            if (Directory.Exists(configured)) AddRoot(configured!, false);
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "KiCad");
            if (Directory.Exists(root))
            {
                var installed = Directory.EnumerateDirectories(root).OrderByDescending(path => Path.GetFileName(path),
                    Comparer<string>.Create((a, b) => Version.TryParse(a, out var va) && Version.TryParse(b, out var vb)
                        ? va.CompareTo(vb) : StringComparer.OrdinalIgnoreCase.Compare(a, b)))
                    .Select(folder => Path.Combine(folder, "share", "kicad", subfolder))
                    .FirstOrDefault(Directory.Exists);
                if (installed != null) AddRoot(installed, true);
            }
            RefreshLibrary();
        });
    }

    private void AddRoot(string root, bool readOnly)
    {
        var sources = _footprint ? Directory.EnumerateDirectories(root, "*.pretty") : Directory.EnumerateFiles(root, "*.kicad_sym");
        foreach (string source in sources)
        {
            if (!_sources.Contains(source, StringComparer.OrdinalIgnoreCase)) _sources.Add(source);
            if (readOnly) _readOnlySources.Add(source);
        }
    }

    private void RefreshLibrary()
    {
        string term = _search.Text.Trim();
        _library.BeginUpdate();
        try
        {
            _library.Nodes.Clear();
            foreach (string source in _sources.OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase))
            {
                var names = _symbols.GetValueOrDefault(source);
                bool matches = Path.GetFileNameWithoutExtension(source).Contains(term, StringComparison.OrdinalIgnoreCase);
                if (!matches && names?.Any(name => name.Contains(term, StringComparison.OrdinalIgnoreCase)) != true)
                    continue;
                var node = _library.Nodes.Add(Path.GetFileNameWithoutExtension(source));
                node.Tag = source;
                node.ToolTipText = source;
                node.Nodes.Add("…");
                if (!matches && term.Length >= 2) node.Expand();
            }
        }
        finally { _library.EndUpdate(); }
    }

    private bool _indexing;

    private async Task IndexLibraries()
    {
        if (_indexing) return;
        string[] pending = _sources.Where(path => !_symbols.ContainsKey(path)).ToArray();
        if (pending.Length == 0) return;
        _indexing = true;
        try
        {
            var index = await Task.Run(() =>
            {
                var names = new Dictionary<string, string[]>();
                foreach (string path in pending)
                {
                    try
                    {
                        names[path] = _footprint
                            ? Directory.Exists(path) ? Directory.EnumerateFiles(path, "*.kicad_mod")
                                .Select(Path.GetFileNameWithoutExtension).OfType<string>().ToArray()
                                : [Path.GetFileNameWithoutExtension(path)]
                            : ParseFile(path).Children.Where(node => node.Name == "symbol")
                                .Select(node => node.StrAt(0)).ToArray();
                    }
                    catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                    {
                        names[path] = [];
                    }
                }
                return names;
            });
            if (IsDisposed) return;
            foreach (var (path, names) in index)
                _symbols.TryAdd(path, names);
            if (_search.Text.Trim().Length > 0) RefreshLibrary();
        }
        finally { _indexing = false; }
    }

    private void PopulateLibrary(TreeNode group)
    {
        if (group.Tag is not string path || group.Nodes.Count != 1 || group.Nodes[0].Tag != null) return;
        Run(() =>
        {
            if (_footprint && Directory.Exists(path))
            {
                var files = Directory.GetFiles(path, "*.kicad_mod");
                _symbols[path] = files.Select(Path.GetFileNameWithoutExtension).OfType<string>().ToArray();
                group.Nodes.Clear();
                foreach (string file in files.OrderBy(Path.GetFileName))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (ChildMatches(group, name)) group.Nodes.Add(name).Tag = new Entry(file, null);
                }
            }
            else
            {
                var root = ParseFile(path);
                group.Nodes.Clear();
                if (_footprint)
                    group.Nodes.Add(root.StrAt(0)).Tag = new Entry(path, null);
                else
                {
                    var names = root.Children.Where(node => node.Name == "symbol").Select(node => node.StrAt(0)).ToArray();
                    _symbols[path] = names;
                    foreach (string name in names.Order())
                        if (ChildMatches(group, name)) group.Nodes.Add(name).Tag = new Entry(path, name);
                }
            }
        });
    }

    private bool ChildMatches(TreeNode group, string name) =>
        group.Text.Contains(_search.Text.Trim(), StringComparison.OrdinalIgnoreCase) ||
        name.Contains(_search.Text.Trim(), StringComparison.OrdinalIgnoreCase);

    private Node ParseFile(string path)
    {
        var root = PcbFileIo.ParseDocument(File.ReadAllText(path));
        if (_footprint ? root.Name != "footprint" : root.Name != "kicad_symbol_lib")
            throw new InvalidDataException($"지원되는 KiCad {Format} 파일을 선택하세요.");
        return root;
    }

    private void OpenFile()
    {
        using var dialog = new OpenFileDialog { Filter = FileFilter };
        if (dialog.ShowDialog(this) == DialogResult.OK) Open(new Entry(dialog.FileName, null));
    }

    private bool Open(Entry entry)
    {
        if (!ConfirmLeave()) return false;
        var root = ParseFile(entry.Path);
        var selected = _footprint ? root : root.Children.Find(node =>
            node.Name == "symbol" && (entry.Name == null || node.StrAt(0) == entry.Name));
        if (selected == null) throw new InvalidDataException("라이브러리에 심볼이 없습니다.");
        if (entry.Name == null && (!_footprint || !_sources.Contains(Path.GetDirectoryName(entry.Path) ?? "",
                StringComparer.OrdinalIgnoreCase)))
        {
            _sources.RemoveAll(path => string.Equals(path, entry.Path, StringComparison.OrdinalIgnoreCase));
            _sources.Add(entry.Path);
            _symbols[entry.Path] = _footprint ? [root.StrAt(0)] :
                root.Children.Where(node => node.Name == "symbol").Select(node => node.StrAt(0)).ToArray();
            RefreshLibrary();
        }
        LoadDocument(root, selected, entry.Path);
        return true;
    }

    private void NewItem()
    {
        if (!ConfirmLeave()) return;
        var root = PcbFileIo.ParseDocument(_footprint
            ? """(footprint "New_Footprint" (version 20241229) (generator "KiCadDesigner") (layer "F.Cu") (property "Reference" "REF**" (at 0 -2 0) (layer "F.SilkS") (effects (font (size 1 1) (thickness 0.15)))) (property "Value" "New_Footprint" (at 0 2 0) (layer "F.Fab") (effects (font (size 1 1) (thickness 0.15)))))"""
            : """
                (kicad_symbol_lib (version 20241209) (generator "KiCadDesigner")
                  (symbol "New_Symbol" (in_bom yes) (on_board yes)
                    (property "Reference" "U" (at 0 2.54 0) (effects (font (size 1.27 1.27))))
                    (property "Value" "New_Symbol" (at 0 -2.54 0) (effects (font (size 1.27 1.27))))
                    (property "Footprint" "" (at 0 0 0) (effects (font (size 1.27 1.27)) (hide yes)))
                    (property "Datasheet" "" (at 0 0 0) (effects (font (size 1.27 1.27)) (hide yes)))
                    (property "Description" "" (at 0 0 0) (effects (font (size 1.27 1.27)) (hide yes)))
                    (symbol "New_Symbol_1_1")))
                """);
        LoadDocument(root, _footprint ? root : root.Children.First(node => node.Name == "symbol"), null);
        _saved = null;
        UpdateButtons();
    }

    internal bool ConfirmLeave()
    {
        if (!_properties.EndEdit()) return false;
        if (!Dirty) return true;
        return MessageBox.Show(this, "현재 라이브러리 편집 내용을 저장할까요?", "라이브러리 편집기",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question) switch
        {
            DialogResult.Yes => TrySave(),
            DialogResult.No => true,
            _ => false
        };
    }

    private bool TrySave()
    {
        bool saved = false;
        Run(() => saved = Save(false));
        return saved;
    }

    internal bool OpenLibraryItem(string path, string? name)
    {
        bool opened = false;
        Run(() => opened = Open(new Entry(path, name)));
        return opened;
    }

    internal void OpenPlacedItem(string data, Action<string> save)
    {
        var root = PcbFileIo.ParseDocument(data);
        var document = _footprint ? root : new Node { Name = "kicad_symbol_lib" };
        if (!_footprint) document.Children.Add(root);
        LoadDocument(document, root, null);
        _savePlaced = save;
        UpdateButtons();
    }

    private void LoadDocument(Node root, Node item, string? path)
    {
        _savePlaced = null;
        _document = root;
        _item = item;
        _path = path;
        _saved = root.Serialize();
        _undo.Clear();
        _redo.Clear();
        RebuildUnits();
        SetTool("select");
        Select(item);
        _canvas.Fit();
    }

    private bool Save(bool saveAs)
    {
        if (_document == null || _item == null || !_properties.EndEdit()) return false;
        if (_savePlaced != null)
        {
            if (saveAs) return false;
            _savePlaced(_item.Serialize());
            _saved = _document.Serialize();
            UpdateButtons();
            return true;
        }
        string? target = _path;
        if (saveAs || target == null || _readOnlySources.Contains(target) ||
            _readOnlySources.Contains(Path.GetDirectoryName(target) ?? ""))
        {
            using var dialog = new SaveFileDialog { Filter = FileFilter, DefaultExt = Format[1..],
                FileName = _path == null ? "" : Path.GetFileName(_path) };
            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            target = dialog.FileName;
        }
        if (_readOnlySources.Contains(target) || _readOnlySources.Contains(Path.GetDirectoryName(target) ?? ""))
            throw new InvalidOperationException("KiCad 기본 라이브러리는 다른 폴더에 복사본으로 저장하세요.");
        return SaveTo(target);
    }

    private bool SaveTo(string target)
    {
        string data = _document!.Serialize();
        if (_path != null && target.Equals(_path, StringComparison.OrdinalIgnoreCase) &&
            (!File.Exists(target) || ParseFile(target).Serialize() != _saved))
            throw new InvalidOperationException("파일이 외부에서 변경되었습니다. 다른 이름으로 저장하세요.");
        string temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, data + Environment.NewLine);
            if (_footprint) _ = PcbFileIo.LoadFootprint(temp);
            else _ = SchFileIo.LoadSymLib(temp);
            File.Move(temp, target, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        _path = target;
        _saved = data;

        if (_footprint) PcbFootprintLibrary.Register([PcbFileIo.LoadFootprint(target)]);
        else SchSymbolLibrary.Register(SchFileIo.LoadSymLib(target));
        _sources.RemoveAll(path => string.Equals(path, target, StringComparison.OrdinalIgnoreCase));
        _sources.Add(target);
        if (!_footprint) _symbols[target] = _document.Children.Where(node => node.Name == "symbol")
            .Select(node => node.StrAt(0)).ToArray();
        RefreshLibrary();
        UpdateButtons();
        return true;
    }

    private Snapshot CaptureSnapshot() => new(_document!.Serialize(), _document.Children.IndexOf(_item!));

    private void RecordChange()
    {
        if (_document == null) return;
        _undo.Push(CaptureSnapshot());
        _redo.Clear();
    }

    private void Restore(Stack<Snapshot> source, Stack<Snapshot> destination)
    {
        if (_document == null || !source.TryPop(out var snapshot)) return;
        destination.Push(CaptureSnapshot());
        _document = PcbFileIo.ParseDocument(snapshot.Data);
        _item = _footprint ? _document : _document.Children[snapshot.Index];
        _start = null;
        _mid = null;
        RebuildUnits();
        Select(_item);
    }

    private void UpdateButtons()
    {
        _saveButton.Enabled = _item != null;
        _undoButton.Enabled = _undo.Count != 0;
        _redoButton.Enabled = _redo.Count != 0;
        foreach (var (id, button) in _modeButtons)
            button.Enabled = id == "select" || (_item != null && _item.Child("extends") == null);
        _saveAsButton.Enabled = _savePlaced == null && _item != null;
        _docName.Text = _item == null ? "열린 항목 없음" : (Dirty ? "● " : "") + _item.StrAt(0);
        if (_footprint) SizeFootprintToolbar();
        FootprintContentChanged?.Invoke();
    }

    private static string Q(string value) => PcbFileIo.Quote(value);
    private static string N(float value) => value.ToString("0.######", CultureInfo.InvariantCulture);
    private static string XY(PointF point) => $"{N(point.X)} {N(point.Y)}";

    private void Select(Node? node)
    {
        _selected = node;
        _properties.Rows.Clear();
        if (node != null) AddProperties(node);
        UpdateButtons();
        _canvas.Invalidate();
    }

    private void AddProperties(Node node)
    {
        if (node == _item)
        {
            AddAtom(node, 0, "이름");
            foreach (var field in node.Children.Where(child => child.Name is "property" or "descr" or "tags"))
                AddAtom(field, field.Name == "property" ? 1 : 0,
                    field.Name == "property" ? field.StrAt(0) : field.Name);
            return;
        }
        if (node.Name is "pin" or "pad" or "property" or "fp_text" or "text")
        {
            switch (node.Name)
            {
                case "pin":
                    if (node.Child("number") is { } number) AddAtom(number, 0, "핀 번호");
                    if (node.Child("name") is { } name) AddAtom(name, 0, "핀 이름");
                    AddNumeric(node.Child("number")?.Child("effects")?.Child("font")?.Child("size"),
                        "핀 번호 글자 폭 (mm)", "핀 번호 글자 높이 (mm)");
                    AddNumeric(node.Child("name")?.Child("effects")?.Child("font")?.Child("size"),
                        "핀 이름 글자 폭 (mm)", "핀 이름 글자 높이 (mm)");
                    AddChoice(node, 0, "전기적 유형", PinTypes);
                    AddChoice(node, 1, "핀 모양", PinShapes);
                    break;
                case "pad":
                    AddAtom(node, 0, "패드 번호");
                    AddChoice(node, 2, "패드 모양", ["circle", "rect", "oval", "roundrect"]);
                    break;
                default: AddAtom(node, node.Name == "text" ? 0 : 1, "텍스트"); break;
            }
        }
        if (node.Child("layer") is { } layer)
            AddChoice(layer, 0, "레이어", _footprint ? PcbLayerPanel.Layers.Select(PcbLayerInfo.Name).ToArray() : LayerNames);
        foreach (var coordinate in Coordinates(node))
        {
            AddAtom(coordinate, 0, coordinate.Name + " X", true);
            AddAtom(coordinate, 1, coordinate.Name + " Y", true);
            if (coordinate.Name == "at") AddAtom(coordinate, 2, "각도 (°)", true);
        }
        AddNumeric(node.Child("size"), "폭 (mm)", "높이 (mm)");
        AddNumeric(node.Child("radius"), "반지름 (mm)");
        AddNumeric(node.Child("length"), "핀 길이 (mm)");
        AddNumeric(node.Child("stroke")?.Child("width") ?? node.Child("width"), "선 굵기 (mm)");
        if (node.Child("drill") is { } drill)
        {
            int offset = drill.StrAt(0) == "oval" ? 1 : 0;
            AddAtom(drill, offset, "드릴 (mm)", true);
            AddAtom(drill, offset + 1, "드릴 높이 (mm)", true);
        }
        var font = node.Child("effects")?.Child("font");
        AddNumeric(font?.Child("size"), "글자 폭 (mm)", "글자 높이 (mm)");
        AddNumeric(font?.Child("thickness"), "글자 굵기 (mm)");
    }

    private void AddNumeric(Node? node, params string[] labels)
    {
        if (node == null) return;
        for (int i = 0; i < labels.Length; i++) AddAtom(node, i, labels[i], true);
    }

    private void AddAtom(Node node, int index, string label, bool numeric = false)
    {
        if (index >= node.RawAtoms.Count || (numeric && !float.TryParse(node.StrAt(index), NumberStyles.Float,
                CultureInfo.InvariantCulture, out _))) return;
        _properties.Rows[_properties.Rows.Add(label, node.StrAt(index))].Tag = new Atom(node, index, numeric);
    }

    private void AddChoice(Node node, int index, string label, string[] options)
    {
        if (index >= node.RawAtoms.Count) return;
        string current = node.StrAt(index);
        var row = _properties.Rows[_properties.Rows.Add(label, "")];
        var cell = new DataGridViewComboBoxCell();
        cell.Items.AddRange(options);
        if (!cell.Items.Contains(current)) cell.Items.Add(current);
        row.Cells[1] = cell;
        cell.Value = current;
        row.Tag = new Atom(node, index, false);
    }

    private void ValidateProperty(object? sender, DataGridViewCellValidatingEventArgs e)
    {
        if (e.ColumnIndex != 1 || _properties.Rows[e.RowIndex].Tag is not Atom atom) return;
        var row = _properties.Rows[e.RowIndex];
        string input = e.FormattedValue?.ToString() ?? "";
        bool valid = true;
        if (atom.Numeric)
        {
            valid = float.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                float.IsFinite(value) && Math.Abs(value) <= 10000 &&
                (atom.Node.Name is "at" or "start" or "mid" or "end" or "center" or "xy" || value >= 0) &&
                (atom.Node.Name is not ("size" or "drill" or "radius") || value > 0);
        }
        else if (atom.Node == _item)
        {
            valid = !string.IsNullOrWhiteSpace(input) && !_document!.Children.Any(node =>
                node != _item && node.Name == "symbol" && node.StrAt(0) == input);
        }
        row.ErrorText = valid ? "" : "유효한 값으로 수정하세요.";
        e.Cancel = !valid;
    }

    private void ApplyProperty(int rowIndex)
    {
        if (rowIndex < 0 || _properties.Rows[rowIndex].Tag is not Atom atom) return;
        string value = _properties.Rows[rowIndex].Cells[1].Value?.ToString() ?? "";
        string old = atom.Node.StrAt(atom.Index);
        if (value == old) return;
        RecordChange();
        string previous = atom.Node.RawAtoms[atom.Index];
        atom.Node.RawAtoms[atom.Index] = atom.Numeric
            ? N(float.Parse(value, CultureInfo.InvariantCulture)) :
            previous.StartsWith('"') || atom.Node.Name is "symbol" or "footprint" or "property" or "layer" or "pad" && atom.Index == 0
                ? Q(value) : value;
        if (atom.Node.Name == "pad" && atom.Index == 2 && value == "roundrect" && atom.Node.Child("roundrect_rratio") == null)
            atom.Node.Replace("roundrect_rratio", "0.25");
        if (!_footprint && atom.Node == _item)
        {
            foreach (var group in _item!.Children.Where(node => node.Name == "symbol" &&
                node.StrAt(0).StartsWith(old + "_", StringComparison.Ordinal)))
                group.RawAtoms[0] = Q(value + group.StrAt(0)[old.Length..]);
        }
        UpdateButtons();
        _canvas.Invalidate();
    }

    private void RebuildUnits()
    {
        if (_footprint) return;
        string? previous = _unit.SelectedItem as string;
        _refreshing = true;
        _unit.Items.Clear();
        if (_item != null)
        {
            var units = _item.Children.Where(node => node.Name == "symbol")
                .Select(node => UnitStyle(node.StrAt(0))).Where(unit => unit != "0_1" && !unit.StartsWith("0_"))
                .Distinct().Order().ToArray();
            _unit.Items.AddRange(units.Length > 0 ? units : ["1_1"]);
            _unit.SelectedItem = previous;
            if (_unit.SelectedIndex < 0) _unit.SelectedIndex = 0;
        }
        _refreshing = false;
    }

    private static string UnitStyle(string name)
    {
        int last = name.LastIndexOf('_');
        int first = last > 0 ? name.LastIndexOf('_', last - 1) : -1;
        return first >= 0 ? name[(first + 1)..] : "1_1";
    }

    private IEnumerable<Node> EditableObjects()
    {
        if (_item == null) return [];
        if (_footprint) return _item.Children.Where(node => node.Name is "pad" or "property" ||
            node.Name.StartsWith("fp_", StringComparison.Ordinal));
        string unit = _unit.SelectedItem as string ?? "1_1";
        return _item.Children.Where(node => node.Name == "property")
            .Concat(_item.Children.Where(node => node.Name == "symbol" &&
                (UnitStyle(node.StrAt(0)) == unit || UnitStyle(node.StrAt(0)) is "0_0" or "0_1" ||
                    UnitStyle(node.StrAt(0)) == unit.Split('_')[0] + "_0"))
                .SelectMany(node => node.Children));
    }

    private static IEnumerable<Node> Coordinates(Node node) =>
        node.Children.Where(child => child.Name is "at" or "start" or "mid" or "end" or "center")
            .Concat(node.Child("pts")?.Children.Where(child => child.Name == "xy") ?? []);

    private static int Category(Node node) => node.Name switch
    {
        "pin" or "pad" => 0,
        "text" or "fp_text" or "property" => 1,
        _ => 2
    };

    private bool PassesFilter(Node node) => _selectionFilter[Category(node)].Checked;

    private void Place(PointF point)
    {
        if (_item == null || _item.Child("extends") != null) return;
        string layer = (string?)_layer.SelectedItem ?? "F.SilkS";
        string effects = "(effects (font (size 1.27 1.27)))";
        string stroke = "(stroke (width 0.15) (type default)) (fill " + (_footprint ? "none" : "(type none)") + ")";
        string position = $"(at {XY(point)} 0)";
        string groupName = _item.StrAt(0) + "_" + (_unit.SelectedItem as string ?? "1_1");
        Node? parent = _footprint ? _item : _item.Children.Find(node => node.Name == "symbol" && node.StrAt(0) == groupName);
        string definition;
        if (_tool == "terminal")
        {
            var used = EditableObjects().Where(node => node.Name == (_footprint ? "pad" : "pin"))
                .Select(node => _footprint ? node.StrAt(0) : node.Child("number")?.StrAt(0)).ToHashSet();
            int number = 1;
            while (used.Contains(number.ToString(CultureInfo.InvariantCulture))) number++;
            bool through = _padType.SelectedIndex <= 0;
            string side = _padType.SelectedIndex == 2 ? "B" : "F";
            definition = !_footprint
                ? $"(pin passive line {position} (length 2.54) (name ~ {effects}) (number {Q(number.ToString())} {effects}))"
                : through
                    ? $"(pad {Q(number.ToString())} thru_hole circle {position} (size 1.8 1.8) (drill 0.8) (layers \"*.Cu\" \"*.Mask\"))"
                    : $"(pad {Q(number.ToString())} smd roundrect {position} (size 1.6 1) (layers \"{side}.Cu\" \"{side}.Paste\" \"{side}.Mask\") (roundrect_rratio 0.25))";
        }
        else if (_tool == "text")
        {
            definition = _footprint
                ? $"(fp_text user \"Text\" {position} (layer {Q(layer)}) (effects (font (size 1 1) (thickness 0.15))))"
                : $"(text \"Text\" {position} {effects})";
        }
        else
        {
            if (_start is not { } start) { _start = point; _canvas.Invalidate(); return; }
            if (start == point) return;
            if (_tool == "arc")
            {
                if (_mid == null) { _mid = point; _canvas.Invalidate(); return; }
                if (_mid == point) return;
                var mid = _mid.Value;
                float cross = (mid.X - start.X) * (point.Y - start.Y) - (mid.Y - start.Y) * (point.X - start.X);
                if (Math.Abs(cross) < 0.00001f)
                    throw new InvalidOperationException("원호의 세 점이 한 직선 위에 있습니다.");
            }
            definition = BuildShape(_tool, start, point, stroke, layer);
        }
        var placed = PcbFileIo.ParseDocument(definition);
        RecordChange();
        if (parent == null)
        {
            parent = PcbFileIo.ParseDocument($"(symbol {Q(groupName)})");
            _item.Children.Add(parent);
        }
        parent.Children.Add(placed);
        _start = null;
        _mid = null;
        Select(placed);
    }

    private string BuildShape(string tool, PointF start, PointF end, string stroke, string layer)
    {
        string coordinates = $"(start {XY(start)}) (end {XY(end)})";
        string layerTag = _footprint ? $" (layer {Q(layer)})" : "";
        return tool switch
        {
            "arc" => $"({(_footprint ? "fp_arc" : "arc")} {coordinates} (mid {XY(_mid!.Value)}) {stroke}{layerTag})",
            "circle" when _footprint => $"(fp_circle (center {XY(start)}) (end {XY(end)}) {stroke}{layerTag})",
            "circle" => $"(circle (center {XY(start)}) (radius {N(Distance(start, end))}) {stroke})",
            "rect" => $"({(_footprint ? "fp_rect" : "rectangle")} {coordinates} {stroke}{layerTag})",
            "line" when _footprint => $"(fp_line {coordinates} (stroke (width 0.15) (type default)){layerTag})",
            _ => $"(polyline (pts (xy {XY(start)}) (xy {XY(end)})) {stroke})"
        };
    }

    private static float Distance(PointF a, PointF b) =>
        MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private void DeleteSelection()
    {
        if (_selected == null || _selected == _item || _selected.Name == "property") return;
        var parent = _item!.Children.Contains(_selected) ? _item :
            _item.Children.Find(node => node.Name == "symbol" && node.Children.Contains(_selected));
        if (parent == null) return;
        RecordChange();
        parent.Children.Remove(_selected);
        Select(_item);
    }

    private void RotateSelection()
    {
        if (_selected == null || _selected == _item || _selected.Child("at") is not { } at) return;
        RecordChange();
        if (at.RawAtoms.Count == 2) at.RawAtoms.Add("0");
        at.RawAtoms[2] = N((at.F(2) + 90) % 360);
        Select(_selected);
    }

    private void MoveSelection(PointF delta)
    {
        if (_selected == null || _selected == _item || delta.IsEmpty) return;
        var points = Coordinates(_selected).Where(node => node.RawAtoms.Count >= 2).ToArray();
        if (points.Length == 0) return;
        RecordChange();
        foreach (var point in points)
        {
            point.RawAtoms[0] = N(point.F(0) + delta.X);
            point.RawAtoms[1] = N(point.F(1) + delta.Y);
        }
        Select(_selected);
    }
}
