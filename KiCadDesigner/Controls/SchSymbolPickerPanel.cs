using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using KiCadDesigner.Schematic;

namespace KiCadDesigner.Controls
{
    /// <summary>심볼 라이브러리 브라우저 패널</summary>
    public class SchSymbolPickerPanel : Panel
    {
        public event EventHandler<SchSymbolDef>? SymbolSelected;

        private readonly TreeView  _tree;
        private readonly ListView  _list;
        private readonly Label     _lblPreview;
        private readonly TextBox   _searchBox;
        private readonly Panel     _previewPanel;
        private readonly TextBox   _details;

        private SchSymbolDef? _currentDef;

        public SchSymbolPickerPanel()
        {
            BackColor = Theme.BgSecondary;
            Dock      = DockStyle.Fill;

            // ── 검색창
            _searchBox = new TextBox
            {
                PlaceholderText = "이름, 라이브러리, 키워드 검색",
                BackColor = Theme.BgTertiary,
                ForeColor = Theme.TextPrimary,
                Font      = Theme.FontNormal,
                BorderStyle = BorderStyle.FixedSingle,
                Dock      = DockStyle.Top,
                Height    = 26
            };
            _searchBox.TextChanged += OnSearchChanged;

            // ── 카테고리 트리
            _tree = new TreeView
            {
                Dock        = DockStyle.Fill,
                Width       = 130,
                BackColor   = Theme.BgTertiary,
                ForeColor   = Theme.TextPrimary,
                Font        = Theme.FontSmall,
                BorderStyle = BorderStyle.None,
                ShowLines   = true,
                ShowPlusMinus = true,
                FullRowSelect = true
            };
            ThemedTree.Style(_tree);
            _tree.AfterSelect += OnTreeSelect;

            // ── 심볼 목록
            _list = new ListView
            {
                Dock        = DockStyle.Fill,
                View        = View.Details,
                HeaderStyle = ColumnHeaderStyle.None,
                BackColor   = Theme.BgPrimary,
                ForeColor   = Theme.TextPrimary,
                Font        = Theme.FontSmall,
                BorderStyle = BorderStyle.None,
                MultiSelect = false,
                FullRowSelect = true
            };
            _list.Columns.Add("심볼", 180);
            _list.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                OnListDoubleClick(this, EventArgs.Empty);
                e.Handled = true;
                e.SuppressKeyPress = true;
            };
            _list.DoubleClick += OnListDoubleClick;
            _list.SelectedIndexChanged += OnListSelect;

            // ── 프리뷰 패널
            _previewPanel = new Panel
            {
                BackColor = Theme.BgPrimary,
                BorderStyle = BorderStyle.None
            };
            _previewPanel.Paint += OnPreviewPaint;

            _lblPreview = new Label
            {
                Dock      = DockStyle.Bottom,
                Height    = 20,
                BackColor = Theme.BgTertiary,
                ForeColor = Theme.TextSecondary,
                Font      = Theme.FontSmall,
                TextAlign = ContentAlignment.MiddleCenter,
                Text      = "더블클릭으로 배치"
            };

            Controls.Add(LibraryPickerLayout.Create(_tree, _list, _previewPanel, out _details));
            Controls.Add(_lblPreview);
            Controls.Add(_searchBox);

            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 40,
                Padding = new Padding(3),
                WrapContents = false
            };
            actions.Controls.Add(ImportButton("+ KiCad 파일", ImportFiles));
            actions.Controls.Add(ImportButton("라이브러리 폴더", ImportFolder));
            Controls.Add(actions);
            PopulateTree();
        }

        private static Button ImportButton(string text, EventHandler click)
        {
            var button = new Button
            {
                Text = text, AutoSize = true, Height = 28,
                FlatStyle = FlatStyle.Flat, ForeColor = Theme.TextPrimary,
                BackColor = Theme.BgSelected, Font = Theme.FontNormal
            };
            button.FlatAppearance.BorderColor = Theme.BorderDefault;
            button.Click += click;
            return button;
        }

        internal static string InstalledSymbolDirectory()
        {
            if (DesignerSettings.PathValue("KICAD10_SYMBOL_DIR") is { } configured && Directory.Exists(configured))
                return configured;
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "KiCad");
            if (!Directory.Exists(root)) return "";
            return Directory.EnumerateDirectories(root)
                .OrderByDescending(p => Version.TryParse(Path.GetFileName(p), out var version) ? version : new Version())
                .Select(p => Path.Combine(p, "share", "kicad", "symbols"))
                .FirstOrDefault(Directory.Exists) ?? "";
        }

        private async void ImportFiles(object? sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Title = "KiCad 심볼 라이브러리 가져오기",
                InitialDirectory = InstalledSymbolDirectory(),
                Filter = "KiCad 심볼 라이브러리 (*.kicad_sym)|*.kicad_sym",
                Multiselect = true
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                await ImportLibraries(dialog.FileNames);
        }

        private async void ImportFolder(object? sender, EventArgs e)
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "KiCad 심볼 라이브러리 폴더",
                SelectedPath = InstalledSymbolDirectory()
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                await ImportLibraries(Directory.GetFiles(dialog.SelectedPath, "*.kicad_sym"));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, error.Message, "심볼 가져오기");
            }
        }

        private async Task ImportLibraries(string[] paths)
        {
            if (paths.Length == 0)
            {
                MessageBox.Show(this, ".kicad_sym 파일을 찾을 수 없습니다.", "심볼 가져오기");
                return;
            }

            Enabled = false;
            _lblPreview.Text = "KiCad 라이브러리 읽는 중…";
            var definitions = new List<SchSymbolDef>();
            var errors = new List<string>();
            try
            {
                await Task.Run(() =>
                {
                    foreach (var path in paths)
                    {
                        try { definitions.AddRange(SchFileIo.LoadSymLib(path)); }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
                        {
                            errors.Add($"{Path.GetFileName(path)} — {error.Message}");
                        }
                    }
                });
                if (IsDisposed) return;
                SchSymbolLibrary.Register(definitions);
                PopulateTree();
                if (_searchBox.TextLength > 0) OnSearchChanged(this, EventArgs.Empty);
                else if (definitions.Count > 0)
                {
                    var category = definitions[0].LibId.Split(':')[0];
                    _tree.SelectedNode = _tree.Nodes.Cast<TreeNode>().FirstOrDefault(n => n.Text == category);
                }
                _lblPreview.Text = $"{definitions.Select(d => d.LibId).Distinct().Count():N0}개 심볼을 가져왔습니다.";
                if (errors.Count > 0)
                    MessageBox.Show(this, string.Join(Environment.NewLine, errors.Take(12)) +
                        (errors.Count > 12 ? $"{Environment.NewLine}외 {errors.Count - 12}개" : ""), "읽을 수 없는 라이브러리");
            }
            finally
            {
                if (!IsDisposed) Enabled = true;
            }
        }

        private void PopulateTree()
        {
            _tree.BeginUpdate();
            _tree.Nodes.Clear();

            foreach (var cat in SchSymbolLibrary.GetCategories())
            {
                var node = new TreeNode(cat) { Tag = cat };
                _tree.Nodes.Add(node);
            }

            _tree.EndUpdate();
            if (_tree.Nodes.Count > 0)
                _tree.SelectedNode = _tree.Nodes[0];
        }

        private void OnTreeSelect(object? s, TreeViewEventArgs e)
        {
            if (e.Node?.Tag is string cat)
                PopulateList(SchSymbolLibrary.GetByCategory(cat));
        }

        private void PopulateList(IEnumerable<SchSymbolDef> defs)
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var def in defs)
            {
                var item = new ListViewItem(def.DisplayName) { Tag = def };
                item.SubItems.Add(def.Desc);
                _list.Items.Add(item);
            }
            _list.EndUpdate();
        }

        private void OnSearchChanged(object? s, EventArgs e)
        {
            string q = _searchBox.Text.Trim().ToLower();
            if (string.IsNullOrEmpty(q))
            {
                PopulateTree();
                return;
            }

            // 전체 검색
            var results = SchSymbolLibrary.SearchAll(q);
            PopulateList(results);
        }

        private void OnListSelect(object? s, EventArgs e)
        {
            _currentDef = _list.SelectedItems.Count == 0 ? null : _list.SelectedItems[0].Tag as SchSymbolDef;
            _lblPreview.Text = _currentDef != null ? "Enter 또는 더블클릭으로 배치" : "심볼을 선택하세요";
            _details.Text = _currentDef is { } symbol ? string.Join(Environment.NewLine, new[]
            {
                symbol.LibId, symbol.Desc,
                $"핀 {symbol.Pins.Count}개  ·  유닛 {symbol.Unit}/{symbol.UnitCount}",
                string.IsNullOrWhiteSpace(symbol.Keyword) ? "" : $"키워드  {symbol.Keyword}",
                string.IsNullOrWhiteSpace(symbol.Footprint) ? "" : $"풋프린트  {symbol.Footprint}",
                symbol.Datasheet is "" or "~" ? "" : $"데이터시트  {symbol.Datasheet}"
            }.Where(line => !string.IsNullOrWhiteSpace(line))) : "";
            _previewPanel.Invalidate();
        }

        private void OnListDoubleClick(object? s, EventArgs e)
        {
            if (_currentDef == null) return;
            SymbolSelected?.Invoke(this, _currentDef);
        }

        private void OnPreviewPaint(object? s, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(CanvasColors.Paper);
            LibraryPickerLayout.DrawGrid(g, _previewPanel.ClientSize);
            if (_currentDef == null) return;

            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            var bounds = _currentDef.GetDrawingBounds();
            float scale = Math.Min((_previewPanel.Width - 30f) / bounds.Width,
                (_previewPanel.Height - 30f) / bounds.Height);
            if (scale <= 0) return;
            g.TranslateTransform(_previewPanel.Width / 2f, _previewPanel.Height / 2f);
            g.ScaleTransform(scale, scale);
            g.TranslateTransform(-bounds.Left - bounds.Width / 2f, -bounds.Top - bounds.Height / 2f);
            SchComponent.DrawSymbolDef(g, _currentDef);
            g.ResetTransform();
        }
    }
}
