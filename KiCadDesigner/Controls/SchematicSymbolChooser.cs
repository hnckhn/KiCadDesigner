using System.Text.Json;
using System.Text.RegularExpressions;
using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner.Controls;

internal sealed class SchematicSymbolChooser : ThemedDialog
{
    internal sealed record Choice(SchSymbolDef Symbol, SchSymbolDef[] Units, string Footprint, bool Repeat, bool AllUnits);
    private sealed record Entry(string Id, string? Path, string Description, string Keywords, bool Power, string? SheetReference = null)
    {
        public string Category => Id.Split(':', 2)[0];
        public string Name => SheetReference is { } reference ? $"{reference} · {Id.Split(':', 2).Last()}" : Id.Split(':', 2).Last();
    }
    private sealed record Catalog(TabPage Page, TreeView Tree, List<Entry> Entries);
    private sealed record Preferences(Entry[] Recent, string[] Files);
    private static string SettingsFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GreenEnco", "KiCadDesigner", "symbol-chooser.json");
    private static readonly Preferences Settings = LoadSettings();
    private static readonly List<Entry> RecentlyUsed = Settings.Recent.ToList();
    private static readonly List<string> ExternalFiles = Settings.Files.ToList();
    private readonly Dictionary<string, Catalog> _external = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<SchSymbolDef>> _definitions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SchSymbolDef[]> _sheetDefinitions;
    private readonly Dictionary<string, SchComponent> _sheetComponents;
    private readonly string? _boardPath;
    private readonly Func<string, PcbFootprint?>? _footprintLookup;
    private PcbFootprint? _previewFootprint;
    private PcbBoard? _previewBoard;
    private PcbThreeDimensionalView? _footprint3D;
    private readonly Panel _footprintHost = new() { Dock = DockStyle.Fill };
    private readonly RadioButton _footprint2DMode = new() { Text = "2D", Checked = true, Appearance = Appearance.Button };
    private readonly RadioButton _footprint3DMode = new() { Text = "3D", Appearance = Appearance.Button };
    private readonly ThemedTabControl _tabs = new() { Dock = DockStyle.Fill, ShowToolTips = true };
    private readonly TextBox _search = new() { Anchor = AnchorStyles.Left | AnchorStyles.Right, PlaceholderText = "이름, 라이브러리 또는 설명 검색" };
    private readonly MeasuredLibraryPreview _symbolPreview = new(Color.FromArgb(244, 242, 236));
    private readonly MeasuredLibraryPreview _footprintPreview = new(Color.FromArgb(12, 26, 43));
    private readonly ComboBox _units = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
    private readonly ComboBox _footprints = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
    private readonly CheckBox _measure = new() { Text = "거리 측정", Appearance = Appearance.Button, TextImageRelation = TextImageRelation.ImageBeforeText };
    private readonly CheckBox _repeat = new() { Text = "복사본 반복 배치", AutoSize = true, Margin = new Padding(7, 8, 7, 0) };
    private readonly CheckBox _allUnits = new() { Text = "모든 유닛 배치", AutoSize = true, Checked = true, Margin = new Padding(7, 8, 7, 0) };
    private readonly Label _info = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button _ok = new() { Text = "확인", Enabled = false };
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 140 };
    private readonly Catalog _kicad, _recent;
    private readonly bool _powerOnly;
    private bool _refreshing, _bestMatch = true;
    private volatile bool _closed;
    private Entry? _selected;
    private SchSymbolDef[] _selectedUnits = [];
    private Choice? _result;

    public static Choice? Choose(IWin32Window owner, bool powerOnly, SchSheet sheet, Func<string, PcbFootprint?>? lookup = null, string? boardPath = null)
    {
        using var dialog = new SchematicSymbolChooser(powerOnly, sheet, lookup, boardPath);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog._result : null;
    }

    internal SchematicSymbolChooser(bool powerOnly, SchSheet sheet, Func<string, PcbFootprint?>? lookup = null, string? boardPath = null)
    {
        _powerOnly = powerOnly;
        _boardPath = boardPath;
        _footprintLookup = lookup;
        _sheetComponents = sheet.Components.Where(component => component.Def != null)
            .GroupBy(component => component.Reference, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        _sheetDefinitions = sheet.Components.Select(c => c.Def).OfType<SchSymbolDef>()
            .GroupBy(def => def.LibId, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key,
                group => group.DistinctBy(def => def.Unit).ToArray(), StringComparer.OrdinalIgnoreCase);
        Text = powerOnly ? "전원 심볼 선택" : "회로도 심볼 선택";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1080, 720);
        MinimumSize = new Size(715, 440);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var left = new Panel { Dock = DockStyle.Fill };
        var search = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, RowCount = 1,
            BackColor = Theme.BgSecondary };
        search.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++) search.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        search.Controls.Add(_search, 0, 0);
        search.Controls.Add(PcbFootprintChooser.MakeButton("지우기", "undo", () => _search.Clear()), 1, 0);
        search.Controls.Add(PcbFootprintChooser.MakeButton("라이브러리 열기…", "file", OpenExternal), 2, 0);
        var options = PcbFootprintChooser.MakeButton("옵션", "settings", () => { });
        search.Controls.Add(options, 3, 0);
        PcbFootprintChooser.FitChooserButtons(this, search, 100);
        var menu = new ContextMenuStrip();
        var match = menu.Items.Add("가장 일치하는 순으로 정렬", null, (_, _) => { _bestMatch = true; Filter(); });
        var alphabet = menu.Items.Add("알파벳순으로 정렬", null, (_, _) => { _bestMatch = false; Filter(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("모두 확장", null, (_, _) => { if (Active?.Tree is { } tree) foreach (TreeNode node in tree.Nodes) node.Expand(); });
        menu.Items.Add("모두 접기", null, (_, _) => Active?.Tree.CollapseAll());
        options.Click += (_, _) =>
        {
            ((ToolStripMenuItem)match).Checked = _bestMatch;
            ((ToolStripMenuItem)alphabet).Checked = !_bestMatch;
            menu.Show(options, new(0, options.Height));
        };
        left.Controls.Add(_tabs);
        left.Controls.Add(search);
        columns.Controls.Add(left, 0, 0);
        columns.Controls.Add(BuildPreviews(), 1, 0);
        var footer = new Panel { Dock = DockStyle.Fill, AutoSize = true };
        var rightButtons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel };
        foreach (var button in new[] { _ok, cancel }) PcbFootprintChooser.StyleButton(button);
        rightButtons.Controls.AddRange([_ok, cancel]);
        PcbFootprintChooser.FitChooserButtons(this, rightButtons);
        var checks = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        checks.Controls.AddRange([_repeat, _allUnits]);
        footer.Controls.Add(checks);
        footer.Controls.Add(rightButtons);
        layout.Controls.Add(columns, 0, 0);
        layout.Controls.Add(_info, 0, 1);
        layout.Controls.Add(footer, 0, 2);
        Controls.Add(layout);
        CancelButton = cancel;
        AcceptButton = _ok;
        _ok.Click += (_, _) => AcceptSymbol();

        _kicad = CreateCatalog("KiCad");
        _kicad.Entries.AddRange(SchSymbolLibrary.All.Values.Where(def => def.Unit == 1).Select(FromDefinition));
        _recent = CreateCatalog("최근 사용");
        _recent.Entries.AddRange(RecentlyUsed);
        CreateCatalog("현재 회로도").Entries.AddRange(_sheetComponents.Values.Select(component =>
            FromDefinition(component.Def!) with { SheetReference = component.Reference, Keywords = $"{component.Value} {component.Footprint}" }));
        foreach (string path in ExternalFiles.Where(File.Exists)) ExternalCatalog(path);
        _tabs.SelectedTab = _kicad.Page;
        _tabs.SelectedIndexChanged += (_, _) => Filter();
        _search.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Filter(); };
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Down || Active?.Tree is not { } tree) return;
            _debounce.Stop();
            Filter();
            tree.Focus();
            e.SuppressKeyPress = true;
        };
        FormClosed += (_, _) => _closed = true;
        Disposed += (_, _) => { _closed = true; menu.Dispose(); _debounce.Dispose(); };
        Shown += async (_, _) =>
        {
            Filter();
            _search.Focus();
            var dir = SchSymbolPickerPanel.InstalledSymbolDirectory();
            var tasks = _external.Select(pair => LoadCatalog(pair.Value, [pair.Key])).ToList();
            if (Directory.Exists(dir)) tasks.Add(LoadCatalog(_kicad, null, dir));
            await Task.WhenAll(tasks);
        };
    }

    private Catalog? Active => _tabs.SelectedTab?.Tag as Catalog;

    private Catalog CreateCatalog(string name)
    {
        var page = new TabPage(name) { BackColor = Theme.BorderSubtle, Padding = new Padding(1) };
        var tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, FullRowSelect = true, ShowLines = false, BorderStyle = BorderStyle.None,
            ShowNodeToolTips = true, BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary, DrawMode = TreeViewDrawMode.OwnerDrawText };
        var catalog = new Catalog(page, tree, []);
        page.Tag = catalog;
        var heading = new TableLayoutPanel { Dock = DockStyle.Top, Height = 26, ColumnCount = 2, BackColor = Theme.BgSecondary };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        heading.Controls.Add(new Label { Text = "항목", ForeColor = Theme.TextPrimary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        heading.Controls.Add(new Label { Text = "설명", ForeColor = Theme.TextPrimary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 1, 0);
        tree.DrawNode += (_, e) =>
        {
            if (e.Node == null) return;
            bool selected = (e.State & TreeNodeStates.Selected) != 0;
            int middle = tree.ClientSize.Width * 48 / 100;
            using var fill = new SolidBrush(selected ? ThemedTree.SelectionBackground : tree.BackColor);
            e.Graphics.FillRectangle(fill, e.Bounds.Left, e.Bounds.Top, Math.Max(0, tree.ClientSize.Width - e.Bounds.Left), e.Bounds.Height);
            Color color = selected ? ThemedTree.SelectionForeground : tree.ForeColor;
            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
            if (middle > e.Bounds.Left)
                TextRenderer.DrawText(e.Graphics, e.Node.Text, tree.Font, new Rectangle(e.Bounds.Left, e.Bounds.Top,
                    middle - e.Bounds.Left, e.Bounds.Height), color, flags);
            string description = e.Node.Tag is Entry item ? item.Description :
                e.Node.Tag is Entry[] entries ? $"심볼 {entries.Length:N0}개" : "";
            TextRenderer.DrawText(e.Graphics, description, tree.Font, new Rectangle(middle + 3, e.Bounds.Top,
                Math.Max(0, tree.ClientSize.Width - middle - 4), e.Bounds.Height), color, flags);
        };
        tree.Resize += (_, _) => tree.Invalidate();
        tree.BeforeExpand += (_, e) =>
        {
            if (e.Node is not { Tag: Entry[] list } group || group.Nodes.Count != 1 || group.Nodes[0].Tag != null) return;
            group.Nodes.Clear();
            group.Nodes.AddRange(list.Select(entry => new TreeNode(entry.Name) { Tag = entry,
                ToolTipText = entry.Id + Environment.NewLine + entry.Description }).ToArray());
        };
        tree.AfterSelect += (_, e) => { if (!_refreshing) SelectSymbol(e.Node?.Tag as Entry); };
        tree.NodeMouseDoubleClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || e.Node?.Tag is not Entry entry) return;
            SelectSymbol(entry);
            AcceptSymbol();
        };
        tree.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || tree.SelectedNode?.Tag is not Entry) return;
            e.SuppressKeyPress = true;
            AcceptSymbol();
        };
        page.Controls.Add(tree);
        page.Controls.Add(heading);
        _tabs.TabPages.Add(page);
        return catalog;
    }

    private Control BuildPreviews()
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var image = SchematicMenuIcons.Create("measure", "dimension");
        _measure.Image = image;
        _measure.Disposed += (_, _) => image.Dispose();
        PcbFootprintChooser.StyleButton(_measure);
        tools.Controls.AddRange([_measure, PcbFootprintChooser.MakeButton("화면 맞춤", "zoom", () =>
        { _symbolPreview.Fit(); _footprintPreview.Fit(); _footprint3D?.HandleShortcut(Keys.Home); })]);
        foreach (var mode in new[] { _footprint2DMode, _footprint3DMode }) PcbFootprintChooser.StyleButton(mode);
        tools.Controls.AddRange([_footprint2DMode, _footprint3DMode]);
        _footprint2DMode.CheckedChanged += (_, _) => { if (_footprint2DMode.Checked) UpdateFootprintMode(); };
        _footprint3DMode.CheckedChanged += (_, _) => { if (_footprint3DMode.Checked) UpdateFootprintMode(); };
        PcbFootprintChooser.FitChooserButtons(this, tools);
        layout.Controls.Add(tools, 0, 0);
        var symbol = new Panel { Dock = DockStyle.Fill };
        symbol.Controls.Add(_symbolPreview);
        symbol.Controls.Add(_units);
        layout.Controls.Add(symbol, 0, 1);
        var footprint = new Panel { Dock = DockStyle.Fill };
        _footprintHost.Controls.Add(_footprintPreview);
        footprint.Controls.Add(_footprintHost);
        footprint.Controls.Add(_footprints);
        layout.Controls.Add(footprint, 0, 2);
        var distance = new Label { Dock = DockStyle.Fill, Height = 26, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        distance.Visible = false;
        layout.Controls.Add(distance, 0, 3);
        _measure.CheckedChanged += (_, _) =>
        {
            distance.Visible = _measure.Checked;
            _symbolPreview.SetRuler(_measure.Checked);
            _footprintPreview.SetRuler(_measure.Checked);
        };
        _symbolPreview.MeasurementChanged += (_, text) => distance.Text = text;
        _footprintPreview.MeasurementChanged += (_, text) => distance.Text = text;
        _units.SelectedIndexChanged += (_, _) => { if (!_refreshing) UpdateSymbolPreview(); };
        _footprints.SelectedIndexChanged += (_, _) => { if (!_refreshing) UpdateFootprintPreview(); };
        return layout;
    }

    private static Entry FromDefinition(SchSymbolDef def) => new(def.LibId, null, def.Desc, def.Keyword,
        def.LibId.StartsWith("power:", StringComparison.OrdinalIgnoreCase) || def.ReferencePrefix.StartsWith("#PWR", StringComparison.OrdinalIgnoreCase));

    private Catalog ExternalCatalog(string path)
    {
        if (_external.TryGetValue(path, out var result)) return result;
        var catalog = CreateCatalog(Path.GetFileNameWithoutExtension(path));
        catalog.Page.ToolTipText = path;
        return _external[path] = catalog;
    }

    private async void OpenExternal()
    {
        using var dialog = new OpenFileDialog { Filter = "KiCad 심볼 라이브러리 (*.kicad_sym)|*.kicad_sym", Multiselect = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        foreach (string path in dialog.FileNames)
        {
            if (_closed) break;
            var catalog = ExternalCatalog(path);
            _tabs.SelectedTab = catalog.Page;
            if (catalog.Entries.Count == 0) await LoadCatalog(catalog, [path]);
            if (catalog.Entries.Count > 0 && !ExternalFiles.Contains(path, StringComparer.OrdinalIgnoreCase)) ExternalFiles.Add(path);
        }
        SaveSettings();
    }

    private async Task LoadCatalog(Catalog catalog, string[]? files, string? directory = null)
    {
        if (Active == catalog) _info.Text = $"{catalog.Page.Text} 심볼 라이브러리 읽는 중…";
        try
        {
            var entries = await Task.Run(() => (files ?? Directory.GetFiles(directory!, "*.kicad_sym"))
                .TakeWhile(_ => !_closed).SelectMany(IndexFile).ToArray());
            if (_closed || IsDisposed) return;
            var ids = entries.Select(entry => entry.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            catalog.Entries.RemoveAll(entry => ids.Contains(entry.Id));
            catalog.Entries.AddRange(entries);
            if (Active == catalog) Filter();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        { if (!_closed && Active == catalog) _info.Text = error.Message; }
    }

    private static IEnumerable<Entry> IndexFile(string file)
    {
        try
        {
            var root = PcbFileIo.ParseDocument(File.ReadAllText(file));
            if (root.Name != "kicad_symbol_lib") return [];
            string library = Path.GetFileNameWithoutExtension(file);
            return root.Children.Where(node => node.Name == "symbol").Select(node =>
            {
                string Prop(string key) => node.Children.Find(child => child.Name == "property" && child.StrAt(0) == key)?.StrAt(1) ?? "";
                return new Entry(library + ":" + node.StrAt(0), file, Prop("Description"), Prop("ki_keywords"),
                    library.Equals("power", StringComparison.OrdinalIgnoreCase) || node.Child("power") != null ||
                    Prop("Reference").StartsWith("#PWR", StringComparison.OrdinalIgnoreCase));
            }).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        { return []; }
    }

    private void Filter()
    {
        if (_closed || Active is not { } catalog) return;
        var previous = catalog.Tree.SelectedNode?.Tag as Entry ?? _selected;
        string[] terms = _search.Text.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var wildcards = terms.Select(term => term.IndexOfAny(['*', '?']) >= 0 ? Glob(term) : null).ToArray();
        var visible = catalog.Entries.Where(entry => (!_powerOnly || entry.Power) &&
            terms.Select((term, index) => wildcards[index]?.IsMatch($"{entry.Id} {entry.SheetReference} {entry.Description} {entry.Keywords}") ??
                $"{entry.Id} {entry.SheetReference} {entry.Description} {entry.Keywords}".Contains(term, StringComparison.OrdinalIgnoreCase)).All(match => match)).ToArray();
        int Score(Entry entry) => terms.Sum(term => entry.Name.Equals(term, StringComparison.OrdinalIgnoreCase) ? 8 :
            entry.Name.StartsWith(term, StringComparison.OrdinalIgnoreCase) ? 4 : entry.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ? 2 : 0);
        var ordered = terms.Length > 0 && _bestMatch
            ? visible.OrderByDescending(Score).ThenBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase)
            : ReferenceEquals(catalog, _recent) && _bestMatch ? visible.AsEnumerable()
            : visible.OrderBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase);
        var expanded = catalog.Tree.Nodes.Cast<TreeNode>().Where(node => node.IsExpanded).Select(node => node.Text).ToHashSet();
        TreeNode? restore = null;
        _refreshing = true;
        catalog.Tree.BeginUpdate();
        try
        {
            catalog.Tree.Nodes.Clear();
            foreach (var group in ordered.GroupBy(entry => entry.Category, StringComparer.OrdinalIgnoreCase))
            {
                var entries = group.ToArray();
                var branch = catalog.Tree.Nodes.Add(group.Key);
                branch.Tag = entries;
                branch.Nodes.Add("…");
                bool selected = previous != null && entries.Any(entry => SameEntry(entry, previous));
                if (selected || expanded.Contains(branch.Text) || terms.Length > 0 && visible.Length <= 300) branch.Expand();
                if (selected) restore = branch.Nodes.Cast<TreeNode>().FirstOrDefault(node => node.Tag is Entry entry && SameEntry(entry, previous!));
            }
            catalog.Tree.SelectedNode = restore;
            restore?.EnsureVisible();
        }
        finally { catalog.Tree.EndUpdate(); _refreshing = false; }
        Text = $"회로도 심볼 선택 · {visible.Length:N0} / {catalog.Entries.Count:N0}";
        SelectSymbol(restore?.Tag as Entry);
    }

    private static bool SameEntry(Entry a, Entry b) => a.Id.Equals(b.Id, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.SheetReference, b.SheetReference, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
    private static Regex Glob(string text) => new(Regex.Escape(text).Replace("\\*", ".*").Replace("\\?", "."),
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private void SelectSymbol(Entry? entry)
    {
        if (entry != null && _selected != null && SameEntry(entry, _selected) && _selectedUnits.Length > 0) return;
        _selected = entry;
        _selectedUnits = [];
        try
        {
            if (entry?.Path is { } path)
            {
                if (!_definitions.TryGetValue(path, out var defs)) _definitions[path] = defs = SchFileIo.LoadSymLib(path);
                _selectedUnits = defs.Where(def => def.LibId.Equals(entry.Id, StringComparison.OrdinalIgnoreCase)).OrderBy(def => def.Unit).ToArray();
            }
            else if (entry != null)
                _selectedUnits = entry.SheetReference != null && _sheetDefinitions.TryGetValue(entry.Id, out var sheet)
                    ? sheet.OrderBy(def => def.Unit).ToArray()
                    : SchSymbolLibrary.All.Values.Where(def => def.LibId == entry.Id).OrderBy(def => def.Unit).ToArray();
            _info.Text = _selectedUnits.FirstOrDefault() is { } selected ? $"{selected.Name}  ·  {selected.Desc}" : "심볼을 선택하세요.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        { _info.Text = error.Message; }
        _refreshing = true;
        try
        {
            _units.Items.Clear();
            _units.Items.AddRange(_selectedUnits.Select(def => (object)$"유닛 {def.Unit}").ToArray());
            if (_units.Items.Count > 0) _units.SelectedIndex = 0;
            _units.Enabled = _units.Items.Count > 1;
            _allUnits.Enabled = _selectedUnits.Length > 1;
            _ok.Enabled = _selectedUnits.Length > 0;
            _footprints.Items.Clear();
            var def = _selectedUnits.FirstOrDefault();
            var component = entry?.SheetReference is { } reference ? _sheetComponents[reference] : null;
            if (component != null && Array.FindIndex(_selectedUnits, unit => unit.Unit == component.Unit) is int index && index >= 0)
                _units.SelectedIndex = index;
            var defaultId = component?.Footprint ?? def?.Footprint ?? "";
            _footprints.Items.Add(defaultId.Length > 0 ? defaultId : "기본 풋프린트 없음");
            try
            {
                if (def != null) _footprints.Items.AddRange(AlternateFootprints(def).Where(id => id != defaultId).ToArray());
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or RegexMatchTimeoutException)
            {
                _info.Text = $"대체 풋프린트 검색 실패 · {error.Message}";
            }
            _footprints.SelectedIndex = 0;
            _footprints.Enabled = _footprints.Items.Count > 1;
        }
        finally { _refreshing = false; }
        UpdateSymbolPreview();
        UpdateFootprintPreview();
    }

    private string[]? _installedFootprintIds;
    private IEnumerable<string> AlternateFootprints(SchSymbolDef def)
    {
        if (def.KiCadDefinition is not { } raw) return [];
        var node = PcbFileIo.ParseDocument(raw);
        string filter = node.Children.Find(child => child.Name == "property" && child.StrAt(0) == "ki_fp_filters")?.StrAt(1) ?? "";
        if (string.IsNullOrWhiteSpace(filter)) return [];
        var terms = filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(value => (value.Contains(':'), Pattern: new Regex("^" + Glob(value) + "$", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100)))).ToArray();
        string folder = PcbFootprintPickerPanel.InstalledFootprintDirectory();
        var candidates = PcbFootprintLibrary.GetAll().Concat(_installedFootprintIds ??= (Directory.Exists(folder)
            ? Directory.EnumerateDirectories(folder, "*.pretty").SelectMany(path =>
                Directory.EnumerateFiles(path, "*.kicad_mod").Select(file => Path.GetFileNameWithoutExtension(path) + ":" +
                    Path.GetFileNameWithoutExtension(file))) : Enumerable.Empty<string>()).ToArray());
        return candidates.Where(id => terms.Any(term => term.Pattern.IsMatch(term.Item1 ? id : id.Split(':', 2).Last())))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();
    }

    private SchSymbolDef? CurrentUnit => _units.SelectedIndex >= 0 ? _selectedUnits[_units.SelectedIndex] : null;
    private string SelectedFootprint => _footprints.SelectedItem as string is { } name && name != "기본 풋프린트 없음" ? name : "";

    private void UpdateSymbolPreview()
    {
        if (CurrentUnit is not { } symbol) { _symbolPreview.SetContent("선택된 심볼 없음"); return; }
        _symbolPreview.SetContent("", symbol.GetDrawingBounds, (g, view) =>
        {
            g.TranslateTransform(view.OffsetX, view.OffsetY);
            g.ScaleTransform(view.Scale, view.Scale);
            SchComponent.DrawSymbolDef(g, symbol);
        }, symbol.Pins.Select(pin => new PcbPoint(pin.At.X, pin.At.Y)));
    }

    private void UpdateFootprintPreview()
    {
        string id = SelectedFootprint;
        PcbFootprint? fp = null;
        try { if (id.Length > 0) fp = _footprintLookup?.Invoke(id) ?? PcbFootprintLibrary.FindForSchematic(id); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
        _previewFootprint = fp;
        _previewBoard = null;
        _footprint3D?.InvalidateBoard();
        if (fp == null) { _footprintPreview.SetContent(id.Length > 0 ? "풋프린트 라이브러리를 찾을 수 없습니다." : "기본 풋프린트 없음"); return; }
        _footprintPreview.SetContent("", () => fp.BoundingBox, (g, view) => fp.Draw(g, view, PcbLayerInfo.VisibleByDefault),
            fp.Pads.Select(fp.PadPosition));
    }

    private void UpdateFootprintMode()
    {
        bool show3D = _footprint3DMode.Checked;
        if (show3D && _footprint3D == null)
        {
            _footprint3D = new PcbThreeDimensionalView(
                () => (_previewBoard ??= PcbFootprintChooser.MakePreviewBoard(_previewFootprint), _boardPath),
                _ => true, compact: true) { Dock = DockStyle.Fill };
            _footprintHost.Controls.Add(_footprint3D);
            _footprint3D.BringToFront();
        }
        _footprintPreview.Visible = !show3D;
        if (_footprint3D is { } view)
        {
            view.Visible = show3D;
            view.SetActive(show3D);
        }
    }

    private void AcceptSymbol()
    {
        if (CurrentUnit is not { } symbol || _selected == null) return;
        _result = new(symbol, _selectedUnits, SelectedFootprint, _repeat.Checked, _allUnits.Checked && _selectedUnits.Length > 1);

        var entry = _selected;
        if (_selected.SheetReference == null)
        {
            SchSymbolLibrary.Register(_selectedUnits);
            RecentlyUsed.RemoveAll(row => SameEntry(entry, row));
            RecentlyUsed.Insert(0, entry);
            if (RecentlyUsed.Count > 24) RecentlyUsed.RemoveAt(24);
            SaveSettings();
        }
        _closed = true;
        DialogResult = DialogResult.OK;
    }

    private static Preferences LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsFile) && JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsFile)) is { } saved)
                return new(saved.Recent?.Where(item => item != null && (item.Path == null || File.Exists(item.Path))).ToArray() ?? [],
                    saved.Files?.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? []);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return new([], []);
    }

    private static void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new Preferences(RecentlyUsed.ToArray(), ExternalFiles.ToArray())));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        if (keys == (Keys.Control | Keys.Shift | Keys.M)) { _measure.Checked = !_measure.Checked; return true; }
        if (keys == Keys.Escape && _measure.Checked) { _measure.Checked = false; return true; }
        return base.ProcessCmdKey(ref msg, keys);
    }
}

