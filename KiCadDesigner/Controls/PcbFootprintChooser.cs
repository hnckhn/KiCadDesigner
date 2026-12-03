using System.Text.Json;
using System.Text.RegularExpressions;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed partial class PcbFootprintChooser : ThemedDialog
{
    private sealed record Entry(string Id, string? Path, string Description, string Keywords = "", int BoardIndex = -1)
    {
        public string Category => Id.Contains(':') ? Id[..Id.IndexOf(':')] : "기타";
        public string Name => BoardIndex >= 0 ? Keywords : Id.Contains(':') ? Id[(Id.IndexOf(':') + 1)..] : Id;
    }
    private sealed record Catalog(TabPage Page, TreeView Tree, List<Entry> Entries);
    private static readonly Regex Metadata = new(
        @"\((descr|tags)\s+""((?:\\.|[^""\\])*)""", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly List<Entry> Recent = ReadRecent();
    private static readonly List<string> ExternalFolders = ReadFolders();
    private static string RecentPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GreenEnco", "KiCadDesigner", "recent-footprints.json");
    private static string FoldersPath => Path.Combine(Path.GetDirectoryName(RecentPath)!, "footprint-chooser-folders.json");

    private readonly ThemedTabControl _sources = new() { Dock = DockStyle.Fill, ShowToolTips = true };
    private readonly Dictionary<string, Catalog> _external = new(StringComparer.OrdinalIgnoreCase);
    private readonly Catalog _kicad, _recent;
    private readonly PcbFootprint[] _boardFootprints;
    private readonly string? _boardPath;
    private readonly TextBox _search = new() { Dock = DockStyle.Fill, PlaceholderText = "이름, 라이브러리 또는 설명 검색" };
    private readonly Panel _preview = new PcbSizePreviewPanel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(12, 26, 43) };
    private readonly TextBox _details = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
        ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None };
    private readonly Button _choose = new() { Text = "확인", AutoSize = true, Enabled = false };
    private readonly System.Windows.Forms.Timer _searchDelay = new() { Interval = 140 };
    private volatile bool _indexStopped;
    private Entry? _currentEntry;
    private PcbFootprint? _current;
    private bool _updating, _bestMatch = true;
    private float _zoom = 1;
    private PointF _previewOffset;
    internal PcbFootprint? SelectedFootprint { get; private set; }

    internal PcbFootprintChooser(PcbBoard? board = null, string? boardPath = null)
    {
        _boardFootprints = board?.Footprints.ToArray() ?? [];
        _boardPath = boardPath;
        Text = "풋프린트 선택기";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(1060, 720);
        MinimumSize = new(720, 460);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(8), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var catalogArea = new Panel { Dock = DockStyle.Fill };
        var searchRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, RowCount = 1,
            BackColor = Theme.BgSecondary };
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++) searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _search.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        searchRow.Controls.Add(_search, 0, 0);
        searchRow.Controls.Add(MakeButton("지우기", "undo", () => { _search.Clear(); _search.Focus(); }), 1, 0);
        searchRow.Controls.Add(MakeButton("폴더 열기…", "footprint", AddFolder), 2, 0);
        var options = MakeButton("옵션", "settings", () => { });
        options.AccessibleName = "정렬 및 트리 옵션";
        searchRow.Controls.Add(options, 3, 0);
        FitButtonRow(searchRow, searchWidth: 100);
        var menu = new ContextMenuStrip();
        var match = menu.Items.Add("가장 일치하는 순으로 정렬", null, (_, _) => { _bestMatch = true; Filter(); });
        var alphabet = menu.Items.Add("알파벳순으로 정렬", null, (_, _) => { _bestMatch = false; Filter(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("모두 확장", null, (_, _) => ExpandCatalog());
        menu.Items.Add("모두 접기", null, (_, _) => ActiveCatalog?.Tree.CollapseAll());
        options.Click += (_, _) =>
        {
            ((ToolStripMenuItem)match).Checked = _bestMatch;
            ((ToolStripMenuItem)alphabet).Checked = !_bestMatch;
            menu.Show(options, new Point(0, options.Height));
        };
        bool cleaned = false;
        FormClosed += (_, _) => _indexStopped = true;
        Disposed += (_, _) =>
        {
            if (cleaned) return;
            cleaned = true;
            _indexStopped = true;
            menu.Dispose();
            _searchDelay.Dispose();
        };

        _kicad = CreateCatalog("KiCad");
        _recent = CreateCatalog("최근 사용", recent: true);
        if (board != null)
        {
            var currentBoard = CreateCatalog("현재 PCB");
            currentBoard.Entries.AddRange(_boardFootprints.Select((fp, index) =>
                new Entry(fp.LibId, null, string.Join(" · ", new[] { fp.Value, fp.Description }.Where(value => !string.IsNullOrWhiteSpace(value))),
                    $"{fp.Reference} · {fp.LibId.Split(':').Last()}", index)));
        }
        _kicad.Entries.AddRange(PcbFootprintLibrary.BuiltinIds.Select(id => new Entry(id, null, PcbFootprintLibrary.GetDescription(id))));
        _recent.Entries.AddRange(Recent);
        var registered = PcbFootprintLibrary.GetAll().Except(PcbFootprintLibrary.BuiltinIds, StringComparer.OrdinalIgnoreCase).ToArray();
        if (registered.Length > 0)
            CreateCatalog("불러온 라이브러리").Entries.AddRange(registered.Select(id =>
                new Entry(id, null, PcbFootprintLibrary.GetDescription(id))));
        foreach (string folder in ExternalFolders.Where(Directory.Exists)) GetExternalCatalog(folder);
        _sources.SelectedIndexChanged += (_, _) => Filter();
        _search.TextChanged += (_, _) => { _searchDelay.Stop(); _searchDelay.Start(); };
        _searchDelay.Tick += (_, _) => { _searchDelay.Stop(); Filter(); };
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Down || ActiveCatalog is not { } catalog) return;
            _searchDelay.Stop();
            Filter();
            catalog.Tree.Focus();
            catalog.Tree.SelectedNode ??= catalog.Tree.Nodes.Cast<TreeNode>().FirstOrDefault();
            e.SuppressKeyPress = true;
        };
        _preview.Paint += DrawPreview;
        _preview.MouseWheel += (_, e) =>
        {
            _zoom = Math.Clamp(_zoom * MathF.Pow(1.2f, e.Delta / 120f), .25f, 8);
            _preview.Invalidate();
        };
        Point? drag = null;
        _preview.MouseDown += (_, e) =>
        {
            if (e.Button is not (MouseButtons.Right or MouseButtons.Middle)) return;
            drag = e.Location;
            _preview.Capture = true;
        };
        _preview.MouseUp += (_, _) => { if (drag != null) _preview.Capture = false; drag = null; };
        _preview.MouseCaptureChanged += (_, _) => { if (!_preview.Capture) drag = null; };
        _preview.MouseMove += (_, e) =>
        {
            if (drag is not { } prior) return;
            _previewOffset = new(_previewOffset.X + e.X - prior.X, _previewOffset.Y + e.Y - prior.Y);
            drag = e.Location;
            _preview.Invalidate();
        };
        catalogArea.Controls.Add(_sources);
        catalogArea.Controls.Add(searchRow);
        split.Controls.Add(catalogArea, 0, 0);
        split.Controls.Add(BuildPreviewArea(), 1, 0);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        var cancel = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        StyleButton(cancel);
        StyleButton(_choose);
        buttons.Controls.AddRange([cancel, _choose, MakeButton("미리보기 맞춤", "zoom", ResetPreview)]);
        FitButtonRow(buttons);
        _choose.Click += (_, _) => AcceptSelection();
        layout.Controls.Add(split, 0, 0);
        layout.Controls.Add(_details, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        Controls.Add(layout);
        CancelButton = cancel;
        AcceptButton = _choose;
        _sources.SelectedTab = _kicad.Page;
        Filter();
        Shown += async (_, _) =>
        {
            Filter();
            _search.Focus();
            string folder = PcbFootprintPickerPanel.InstalledFootprintDirectory();
            var loads = _external.Select(pair => IndexFolder(pair.Key, pair.Value)).ToList();
            if (folder.Length > 0) loads.Add(IndexFolder(folder, _kicad));
            await Task.WhenAll(loads);
        };
    }

    private Catalog? ActiveCatalog => _sources.SelectedTab?.Tag as Catalog;

    private Catalog CreateCatalog(string title, bool recent = false)
    {
        var tree = new TreeView { Dock = DockStyle.Fill, FullRowSelect = true, HideSelection = false,
            BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary, DrawMode = TreeViewDrawMode.OwnerDrawText, ShowLines = false, ShowRootLines = true,
            ShowNodeToolTips = true, BorderStyle = BorderStyle.None };
        var page = new TabPage(title) { BackColor = Theme.BorderSubtle, Padding = new Padding(1) };
        var catalog = new Catalog(page, tree, []);
        page.Tag = catalog;
        var columns = new TableLayoutPanel { Dock = DockStyle.Top, Height = 26, ColumnCount = 2, BackColor = Theme.BgSecondary };
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53));
        foreach (var (column, text) in new[] { (0, "항목"), (1, "설명") })
            columns.Controls.Add(new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(4, 0, 0, 0), ForeColor = Theme.TextPrimary }, column, 0);
        tree.DrawNode += (_, e) =>
        {
            if (e.Node == null) return;
            bool selected = recent && e.Node.Tag is Entry row
                ? _recentSelection.Contains(row) : (e.State & TreeNodeStates.Selected) != 0;
            using var fill = new SolidBrush(selected ? ThemedTree.SelectionBackground : tree.BackColor);
            e.Graphics.FillRectangle(fill, e.Bounds.Left, e.Bounds.Top, Math.Max(0, tree.ClientSize.Width - e.Bounds.Left), e.Bounds.Height);
            int middle = tree.ClientSize.Width * 47 / 100;
            var ink = selected ? ThemedTree.SelectionForeground : tree.ForeColor;
            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
            if (middle > e.Bounds.Left)
                TextRenderer.DrawText(e.Graphics, e.Node.Text, tree.Font,
                    new Rectangle(e.Bounds.Left, e.Bounds.Top, middle - e.Bounds.Left - 1, e.Bounds.Height), ink, flags);
            var description = e.Node.Tag is Entry entry ? entry.Description :
                e.Node.Tag is Entry[] children ? $"풋프린트 {children.Length:N0}개" : "";
            TextRenderer.DrawText(e.Graphics, description, tree.Font,
                new Rectangle(middle + 3, e.Bounds.Top, Math.Max(0, tree.ClientSize.Width - middle - 4), e.Bounds.Height), ink, flags);
        };
        tree.Resize += (_, _) => tree.Invalidate();
        tree.BeforeExpand += (_, e) => { if (e.Node != null) PopulateBranch(e.Node); };
        tree.AfterSelect += (_, e) => { if (!_updating) SelectEntry(e.Node?.Tag as Entry); };
        tree.NodeMouseDoubleClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || e.Node?.Tag is not Entry entry) return;
            SelectEntry(entry);
            AcceptSelection();
        };
        tree.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || tree.SelectedNode?.Tag is not Entry) return;
            e.SuppressKeyPress = true;
            AcceptSelection();
        };
        if (recent) AttachRecentMenu(tree);
        page.Controls.Add(tree);
        page.Controls.Add(columns);
        _sources.TabPages.Add(page);
        return catalog;
    }

    internal static void StyleButton(ButtonBase button)
    {
        button.AutoSize = false;
        button.MinimumSize = new Size(0, 34);
        button.Padding = new Padding(5, 3, 5, 3);
        button.Margin = new Padding(3);
        button.UseVisualStyleBackColor = true;
    }

    private void FitButtonRow(Control row, int searchWidth = 0) => FitChooserButtons(this, row, searchWidth);

    internal static void FitChooserButtons(Control owner, Control row, int searchWidth = 0)
    {
        var buttons = row.Controls.OfType<ButtonBase>().ToArray();
        Font? fittedFont = null;
        bool resizing = false;
        void Fit()
        {
            if (resizing || row.IsDisposed) return;
            resizing = true;
            row.SuspendLayout();
            try
            {
                int Scale(int logical) => (int)Math.Round(logical * row.DeviceDpi / 96f);
                int ButtonWidth(ButtonBase button, Font font) =>
                    Math.Max(Scale(38), TextRenderer.MeasureText(button.Text, font).Width + button.Padding.Horizontal +
                        Scale(10) + (button.Image is { } image ? image.Width + Scale(5) : 0));
                int available = row.ClientSize.Width - row.Padding.Horizontal - Scale(searchWidth);
                int Needed(Font font) => buttons.Sum(button => ButtonWidth(button, font) + button.Margin.Horizontal);
                var baseFont = owner.Font;
                float original = baseFont.SizeInPoints;
                float size = original;
                if (available > 0 && Needed(baseFont) > available)
                {
                    float minimum = Math.Min(original, Math.Max(7f, original * .72f));
                    for (size = Math.Max(minimum, original - .5f); size > minimum; size = Math.Max(minimum, size - .5f))
                    {
                        using var candidate = new Font(baseFont.FontFamily, size, baseFont.Style, GraphicsUnit.Point);
                        if (Needed(candidate) <= available) break;
                    }
                }
                Font? old = fittedFont;
                if (size == original) fittedFont = null;
                else if (fittedFont?.SizeInPoints != size || fittedFont.FontFamily.Name != baseFont.FontFamily.Name || fittedFont.Style != baseFont.Style)
                    fittedFont = new Font(baseFont.FontFamily, size, baseFont.Style, GraphicsUnit.Point);
                Font font = fittedFont ?? baseFont;
                int height = Math.Max(Scale(34), TextRenderer.MeasureText("가Ag", baseFont).Height + Scale(12));
                foreach (var button in buttons)
                {
                    button.Font = font;
                    button.MinimumSize = new Size(0, height);
                    button.Size = new Size(ButtonWidth(button, font), height);
                }
                if (!ReferenceEquals(old, fittedFont)) old?.Dispose();
            }
            finally
            {
                row.ResumeLayout(true);
                resizing = false;
            }
        }
        row.SizeChanged += (_, _) => Fit();
        row.DpiChangedAfterParent += (_, _) => Fit();
        row.FontChanged += (_, _) => Fit();
        row.Disposed += (_, _) => { fittedFont?.Dispose(); fittedFont = null; };
        Fit();
    }

    internal static Button MakeButton(string label, string icon, Action action)
    {
        var bitmap = SchematicMenuIcons.Create(icon, icon);
        var button = new Button { Text = label, Image = bitmap, TextImageRelation = TextImageRelation.ImageBeforeText };
        StyleButton(button);
        button.Click += (_, _) => action();
        button.Disposed += (_, _) => bitmap.Dispose();
        return button;
    }

    private async void AddFolder()
    {
        using var picker = new FolderBrowserDialog { Description = ".pretty 풋프린트 라이브러리 또는 상위 폴더", UseDescriptionForTitle = true };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        string folder = Path.GetFullPath(picker.SelectedPath);
        if (_external.TryGetValue(folder, out var existing))
        {
            _sources.SelectedTab = existing.Page;
            return;
        }
        var catalog = GetExternalCatalog(folder);
        _sources.SelectedTab = catalog.Page;
        await IndexFolder(folder, catalog);
        if (_indexStopped || catalog.Entries.Count == 0 || ExternalFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) return;
        ExternalFolders.Add(folder);
        SaveChooserSettings(FoldersPath, ExternalFolders);
    }

    private Catalog GetExternalCatalog(string folder)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        if (name.EndsWith(".pretty", StringComparison.OrdinalIgnoreCase)) name = name[..^7];
        var catalog = CreateCatalog(name.Length > 0 ? name : folder);
        catalog.Page.ToolTipText = folder;
        _external.Add(folder, catalog);
        return catalog;
    }

    private async Task IndexFolder(string folder, Catalog catalog)
    {
        if (_indexStopped) return;
        if (ActiveCatalog == catalog) _details.Text = $"{catalog.Page.Text} 라이브러리 읽는 중…";
        try
        {
            var files = await Task.Run(() => Directory.EnumerateFiles(folder, "*.kicad_mod")
                .Concat(Directory.EnumerateDirectories(folder, "*.pretty").SelectMany(path => Directory.EnumerateFiles(path, "*.kicad_mod")))
                .TakeWhile(_ => !_indexStopped)
                .Select(path => new Entry($"{Path.GetFileNameWithoutExtension(Path.GetDirectoryName(path))}:{Path.GetFileNameWithoutExtension(path)}",
                    path, "")).ToArray());
            if (_indexStopped || IsDisposed) return;
            if (catalog == _kicad)
            {
                var ids = files.Select(entry => entry.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                catalog.Entries.RemoveAll(entry => ids.Contains(entry.Id));
            }
            catalog.Entries.AddRange(files);
            if (ActiveCatalog == catalog) Filter();
            var described = await Task.Run(() => files.TakeWhile(_ => !_indexStopped).Select(DescribeEntry).ToArray());
            if (_indexStopped || IsDisposed) return;
            var metadata = described.ToDictionary(entry => entry.Path!, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < catalog.Entries.Count; i++)
                if (catalog.Entries[i].Path is { } path && metadata.TryGetValue(path, out var entry))
                    catalog.Entries[i] = entry;
            if (ActiveCatalog == catalog) Filter();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!_indexStopped && !IsDisposed && ActiveCatalog == catalog) _details.Text = error.Message;
        }
    }

    private static Entry DescribeEntry(Entry entry)
    {
        try
        {
            using var reader = File.OpenText(entry.Path!);
            char[] buffer = new char[4096];
            string prefix = new(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
            string description = "", keywords = "";
            foreach (Match match in Metadata.Matches(prefix))
            {
                string value = match.Groups[2].Value.Replace("\\\"", "\"").Replace("\\\\", "\\");
                if (match.Groups[1].Value == "descr") description = value;
                else keywords = value;
            }
            return entry with { Description = description, Keywords = keywords };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return entry; }
    }

    private void Filter()
    {
        if (ActiveCatalog is not { } catalog) return;
        string[] terms = _search.Text.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var wildcards = terms.Select(term => term.IndexOfAny(['*', '?']) >= 0
            ? new Regex(Regex.Escape(term).Replace("\\*", ".*").Replace("\\?", "."), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            : null).ToArray();
        bool Includes(Entry entry)
        {
            string text = $"{entry.Id} {entry.Description} {entry.Keywords}";
            return terms.Select((term, index) => wildcards[index]?.IsMatch(text) ??
                text.Contains(term, StringComparison.OrdinalIgnoreCase)).All(value => value);
        }
        int Score(Entry entry) => terms.Sum(term => entry.Name.Equals(term, StringComparison.OrdinalIgnoreCase) ? 8
            : entry.Name.StartsWith(term, StringComparison.OrdinalIgnoreCase) ? 4
            : entry.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ? 2 : 0);
        var visible = catalog.Entries.Where(Includes).ToArray();
        if (catalog == _recent) _recentSelection.IntersectWith(visible);
        IEnumerable<Entry> ordered = visible;
        if (terms.Length > 0 && _bestMatch) ordered = visible.OrderByDescending(Score).ThenBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase);
        else if (catalog != _recent || !_bestMatch) ordered = visible.OrderBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase);
        var previous = catalog.Tree.SelectedNode?.Tag as Entry ?? _currentEntry;
        var expanded = catalog.Tree.Nodes.Cast<TreeNode>().Where(node => node.IsExpanded)
            .Select(node => node.Text).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _updating = true;
        catalog.Tree.BeginUpdate();
        TreeNode? restore = null;
        try
        {
            catalog.Tree.Nodes.Clear();
            foreach (var group in ordered.GroupBy(entry => entry.Category, StringComparer.OrdinalIgnoreCase))
            {
                var entries = group.ToArray();
                var branch = catalog.Tree.Nodes.Add(group.Key);
                branch.Tag = entries;
                branch.Nodes.Add("…");
                bool hasSelection = previous != null && entries.Any(entry => SameEntry(entry, previous));
                if (hasSelection || expanded.Contains(branch.Text) || (terms.Length > 0 && visible.Length <= 300))
                    branch.Expand();
                if (hasSelection)
                    restore = branch.Nodes.Cast<TreeNode>().FirstOrDefault(node => node.Tag is Entry entry && SameEntry(entry, previous!));
            }
            catalog.Tree.SelectedNode = restore;
            restore?.EnsureVisible();
        }
        finally { catalog.Tree.EndUpdate(); _updating = false; }
        if (restore?.Tag is Entry entryToRestore) SelectEntry(entryToRestore);
        else SelectEntry(null);
        Text = $"풋프린트 선택기 · {visible.Length:N0} / {catalog.Entries.Count:N0}";
    }

    private static bool SameEntry(Entry a, Entry b) => a.Id.Equals(b.Id, StringComparison.OrdinalIgnoreCase) &&
        a.BoardIndex == b.BoardIndex && string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);

    private static void PopulateBranch(TreeNode branch)
    {
        if (branch.Tag is not Entry[] entries || branch.Nodes.Count != 1 || branch.Nodes[0].Tag != null) return;
        branch.Nodes.Clear();
        branch.Nodes.AddRange(entries.Select(entry => new TreeNode(entry.Name) { Tag = entry,
            ToolTipText = entry.Description.Length > 0 ? $"{entry.Id}\n{entry.Description}" : entry.Id }).ToArray());
    }

    private void ExpandCatalog()
    {
        if (ActiveCatalog?.Tree is not { } tree) return;
        tree.BeginUpdate();
        try
        {
            foreach (TreeNode node in tree.Nodes) node.Expand();
        }
        finally { tree.EndUpdate(); }
    }

    private void SelectEntry(Entry? entry)
    {
        if (entry != null && _currentEntry != null && _current != null && SameEntry(entry, _currentEntry)) return;
        _currentEntry = entry;
        _current = null;
        try
        {
            if (entry != null)
                _current = entry.BoardIndex >= 0 ? PcbFootprintLibrary.Clone(_boardFootprints[entry.BoardIndex])
                    : entry.Path is { } path ? PcbFileIo.LoadFootprint(path) : PcbFootprintLibrary.Get(entry.Id);
            _details.Text = _current is { } fp ? $"{entry!.Name}  ·  패드 {fp.Pads.Count}개{Environment.NewLine}{fp.Description}"
                : "라이브러리를 펼친 뒤 풋프린트를 선택하세요.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or FormatException)
        { _details.Text = error.Message; }
        _choose.Enabled = _current != null;
        UpdateSelectedPreview(entry is { BoardIndex: >= 0 } ? _boardPath : entry?.Path);
    }

    private static List<Entry> ReadRecent()
    {
        try
        {
            if (File.Exists(RecentPath))
                return (JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(RecentPath)) ?? [])
                    .Where(entry => entry != null && !string.IsNullOrWhiteSpace(entry.Id) &&
                        (entry.Path == null || File.Exists(entry.Path))).Take(24).ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return [];
    }

    private static List<string> ReadFolders()
    {
        try
        {
            if (File.Exists(FoldersPath))
                return (JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FoldersPath)) ?? [])
                    .Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return [];
    }

    private static void SaveChooserSettings<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(value));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private void AcceptSelection()
    {
        if (_current == null || _currentEntry == null) return;
        if (_currentEntry.BoardIndex >= 0)
        {
            SelectedFootprint = _current;
            _indexStopped = true;
            DialogResult = DialogResult.OK;
            return;
        }
        var selected = _currentEntry with { Description = _current.Description };
        Recent.RemoveAll(entry => SameEntry(entry, selected));
        Recent.Insert(0, selected);
        if (Recent.Count > 24) Recent.RemoveAt(24);
        SaveChooserSettings(RecentPath, Recent);
        PcbFootprintLibrary.Register([_current]);
        SelectedFootprint = PcbFootprintLibrary.Get(_current.LibId);
        _indexStopped = true;
        DialogResult = DialogResult.OK;
    }

    private void ResetPreview()
    {
        _zoom = 1;
        _previewOffset = default;
        _preview.Invalidate();
        if (_show3D || _modeSplit.Checked) _threeDimensional?.HandleShortcut(Keys.Home);
    }

    private void DrawPreview(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        LibraryPickerLayout.DrawGrid(g, _preview.ClientSize);
        if (_current is not { } fp || _preview.ClientSize.Width < 2 || _preview.ClientSize.Height < 2) return;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var vt = PreviewTransform(fp);
        fp.Draw(g, vt, PcbLayerInfo.VisibleByDefault);
        using var ink = new SolidBrush(Color.WhiteSmoke);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        foreach (var pad in fp.Pads)
            g.DrawString(pad.Number, Theme.FontSmall, ink, vt.ToScreen(fp.PadPosition(pad)), format);
        DrawMeasurement(g, vt);
    }
}

