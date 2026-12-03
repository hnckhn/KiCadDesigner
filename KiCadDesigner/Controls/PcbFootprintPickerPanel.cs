using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls
{
    /// <summary>풋프린트 라이브러리 브라우저</summary>
    public class PcbFootprintPickerPanel : Panel
    {
        public event EventHandler<PcbFootprint>? FootprintSelected;

        private readonly TreeView  _tree;
        private readonly ListView  _list;
        private readonly Panel     _previewPanel;
        private readonly Label     _lblInfo;
        private readonly TextBox   _searchBox;
        private readonly TextBox   _details;

        private PcbFootprint? _currentFp;
        private bool _restoring;
        private readonly List<string> _libraryPaths = new();

        private static string LibrarySettingsPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GreenEnco", "KiCadDesigner", "footprint-libraries.json");

        public PcbFootprintPickerPanel()
        {
            BackColor = Theme.BgSecondary;
            Dock      = DockStyle.Fill;

            _searchBox = new TextBox
            {
                PlaceholderText = "이름, 라이브러리, 설명 검색",
                BackColor = Theme.BgTertiary, ForeColor = Theme.TextPrimary,
                Font = Theme.FontNormal, BorderStyle = BorderStyle.FixedSingle,
                Dock = DockStyle.Top, Height = 26
            };
            _searchBox.TextChanged += OnSearchChanged;

            _tree = new TreeView
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgTertiary, ForeColor = Theme.TextPrimary,
                Font = Theme.FontSmall, BorderStyle = BorderStyle.None, ShowLines = true
            };
            ThemedTree.Style(_tree);
            _tree.AfterSelect += OnTreeSelect;

            _list = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details,
                BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary,
                Font = Theme.FontSmall, BorderStyle = BorderStyle.None,
                FullRowSelect = true, MultiSelect = false, GridLines = false, HeaderStyle = ColumnHeaderStyle.None
            };
            _list.Columns.Add("풋프린트", 200);
            _list.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.Handled = true;
                e.SuppressKeyPress = true;
                OnListDoubleClick(this, EventArgs.Empty);
            };
            _list.DoubleClick += OnListDoubleClick;
            _list.SelectedIndexChanged += OnListSelect;

            _previewPanel = new Panel
            {
                BackColor = Theme.BgPrimary
            };
            _previewPanel.Paint += OnPreviewPaint;

            _lblInfo = new Label
            {
                Dock = DockStyle.Bottom, Height = 20,
                BackColor = Theme.BgTertiary, ForeColor = Theme.TextSecondary,
                Font = Theme.FontSmall, TextAlign = ContentAlignment.MiddleCenter,
                Text = "더블클릭으로 배치"
            };

            Controls.Add(LibraryPickerLayout.Create(_tree, _list, _previewPanel, out _details));
            Controls.Add(_lblInfo);
            Controls.Add(_searchBox);

            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, Height = 42, WrapContents = false, Padding = new Padding(3)
            };
            actions.Controls.Add(CreateButton("+ KiCad 파일", ImportFiles));
            actions.Controls.Add(CreateButton(".pretty 폴더", ImportFolder));
            Controls.Add(actions);

            PopulateTree();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            BeginInvoke(RestoreLibraries);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            RestoreLibraries();
        }

        private async void RestoreLibraries()
        {
            if (!Visible || _restoring || !IsHandleCreated || IsDisposed) return;
            _restoring = true;
            try
            {
                if (File.Exists(LibrarySettingsPath))
                {
                    var paths = System.Text.Json.JsonSerializer.Deserialize<string[]>(File.ReadAllText(LibrarySettingsPath)) ?? [];
                    _libraryPaths.AddRange(paths);
                    await ImportAsync(paths, remember: false);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                if (!IsDisposed) _lblInfo.Text = "저장된 라이브러리 목록을 열 수 없습니다.";
            }
        }

        private static Button CreateButton(string text, EventHandler click)
        {
            var button = new Button
            {
                Text = text, AutoSize = true, Height = 29, FlatStyle = FlatStyle.Flat,
                BackColor = Theme.BgSelected, ForeColor = Theme.TextPrimary, Font = Theme.FontNormal
            };
            button.FlatAppearance.BorderColor = Theme.BorderDefault;
            button.Click += click;
            return button;
        }

        internal static string InstalledFootprintDirectory()
        {
            if (DesignerSettings.PathValue("KICAD10_FOOTPRINT_DIR") is { } configured && Directory.Exists(configured))
                return configured;
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "KiCad");
            if (!Directory.Exists(root)) return "";
            return Directory.EnumerateDirectories(root)
                .OrderByDescending(p => Version.TryParse(Path.GetFileName(p), out var version) ? version : new Version())
                .Select(p => Path.Combine(p, "share", "kicad", "footprints"))
                .FirstOrDefault(Directory.Exists) ?? "";
        }

        private async void ImportFiles(object? sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Title = "KiCad 풋프린트 추가",
                Filter = "KiCad 풋프린트 (*.kicad_mod)|*.kicad_mod",
                InitialDirectory = InstalledFootprintDirectory(),
                Multiselect = true
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                await ImportAsync(dialog.FileNames, remember: true);
        }

        private async void ImportFolder(object? sender, EventArgs e)
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = ".pretty 폴더 또는 여러 .pretty 라이브러리가 들어 있는 폴더 선택",
                SelectedPath = InstalledFootprintDirectory()
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var files = await Task.Run(() => Directory.EnumerateFiles(dialog.SelectedPath, "*.kicad_mod")
                    .Concat(Directory.EnumerateDirectories(dialog.SelectedPath, "*.pretty")
                        .SelectMany(path => Directory.EnumerateFiles(path, "*.kicad_mod")))
                    .Order(StringComparer.OrdinalIgnoreCase).ToArray());
                if (!IsDisposed) await ImportAsync(files, remember: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (!IsDisposed) MessageBox.Show(this, error.Message, "풋프린트 추가");
            }
        }

        private async Task ImportAsync(string[] paths, bool remember)
        {
            if (paths.Length == 0)
            {
                if (remember) MessageBox.Show(this, ".kicad_mod 파일을 찾을 수 없습니다.", "풋프린트 추가");
                return;
            }

            Enabled = false;
            _lblInfo.Text = "KiCad 풋프린트 읽는 중…";
            var loaded = new List<(string Path, PcbFootprint Footprint)>();
            var errors = new List<string>();
            try
            {
                await Task.Run(() =>
                {
                    foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        try { loaded.Add((path, PcbFileIo.LoadFootprint(path))); }
                        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                        {
                            errors.Add($"{Path.GetFileName(path)} · {error.Message}");
                        }
                    }
                });
                if (IsDisposed) return;
                PcbFootprintLibrary.Register(loaded.Select(item => item.Footprint));
                PopulateTree();
                if (_searchBox.TextLength > 0) OnSearchChanged(this, EventArgs.Empty);
                else if (loaded.Count > 0)
                {
                    var category = loaded[0].Footprint.LibId.Split(':')[0];
                    _tree.SelectedNode = _tree.Nodes.Cast<TreeNode>().FirstOrDefault(node => node.Text == category);
                }
                _lblInfo.Text = errors.Count == 0 ? $"{loaded.Count:N0}개 풋프린트 로드" : $"{loaded.Count:N0}개 로드 · {errors.Count:N0}개 실패";

                if (remember && loaded.Count > 0)
                {
                    var additions = loaded.Select(item => item.Path).ToArray();
                    var replacing = additions.ToHashSet(StringComparer.OrdinalIgnoreCase);
                    _libraryPaths.RemoveAll(replacing.Contains);
                    _libraryPaths.AddRange(additions);
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(LibrarySettingsPath)!);
                        var pending = LibrarySettingsPath + ".tmp";
                        File.WriteAllText(pending, System.Text.Json.JsonSerializer.Serialize(_libraryPaths));
                        File.Move(pending, LibrarySettingsPath, overwrite: true);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        errors.Add("라이브러리 경로를 다음 실행에 사용할 수 있도록 저장하지 못했습니다. " + error.Message);
                    }
                }
                if (remember && errors.Count > 0)
                    MessageBox.Show(this, string.Join(Environment.NewLine, errors.Take(12)) +
                        (errors.Count > 12 ? $"{Environment.NewLine}외 {errors.Count - 12}개" : ""), "풋프린트 추가");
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
            foreach (var cat in PcbFootprintLibrary.GetCategories().Order(StringComparer.OrdinalIgnoreCase))
                _tree.Nodes.Add(new TreeNode(cat) { Tag = cat });
            _tree.EndUpdate();
            if (_tree.Nodes.Count > 0) _tree.SelectedNode = _tree.Nodes[0];
        }

        private void OnTreeSelect(object? s, TreeViewEventArgs e)
        {
            if (e.Node?.Tag is string cat) PopulateList(cat);
        }

        private void PopulateList(string cat)
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var libId in PcbFootprintLibrary.GetByCategory(cat).Order(StringComparer.OrdinalIgnoreCase))
            {
                AddFootprintRow(libId, PcbFootprintLibrary.GetDescription(libId), showLibrary: false);
            }
            _list.EndUpdate();
        }

        private void OnSearchChanged(object? s, EventArgs e)
        {
            string q = _searchBox.Text.Trim();
            if (q.Length == 0 && _tree.SelectedNode?.Tag is string category)
            {
                PopulateList(category);
                return;
            }
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var libId in PcbFootprintLibrary.GetAll().Order(StringComparer.OrdinalIgnoreCase))
            {
                string description = PcbFootprintLibrary.GetDescription(libId);
                if (libId.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    description.Contains(q, StringComparison.OrdinalIgnoreCase))
                    AddFootprintRow(libId, description, showLibrary: true);
            }
            _list.EndUpdate();
        }

        private void AddFootprintRow(string libId, string description, bool showLibrary)
        {
            int nameStart = showLibrary ? 0 : libId.IndexOf(':') + 1;
            var item = new ListViewItem(libId[nameStart..]) { Tag = libId };
            item.SubItems.Add(description);
            _list.Items.Add(item);
        }

        private void OnListSelect(object? s, EventArgs e)
        {
            if (_list.SelectedItems.Count == 0)
            {
                _currentFp = null;
                _lblInfo.Text = "풋프린트를 선택하세요";
                _details.Clear();
                _previewPanel.Invalidate();
                return;
            }
            string libId = (_list.SelectedItems[0].Tag as string) ?? "";
            _currentFp = PcbFootprintLibrary.Get(libId);
            _lblInfo.Text = _currentFp != null ? "Enter 또는 더블클릭으로 배치" : "풋프린트를 선택하세요";
            _details.Text = _currentFp is { } footprint ? string.Join(Environment.NewLine, new[]
            {
                libId, footprint.Description,
                $"패드 {footprint.Pads.Count}개",
                string.IsNullOrWhiteSpace(footprint.ComponentType) ? "" : $"유형  {footprint.ComponentType}",
                footprint.Datasheet is "" or "~" ? "" : $"데이터시트  {footprint.Datasheet}"
            }.Where(line => !string.IsNullOrWhiteSpace(line))) : "";
            _previewPanel.Invalidate();
        }

        private void OnListDoubleClick(object? s, EventArgs e)
        {
            if (_currentFp == null) return;
            FootprintSelected?.Invoke(this, _currentFp);
        }

        private void OnPreviewPaint(object? s, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(CanvasColors.Paper);
            LibraryPickerLayout.DrawGrid(g, _previewPanel.ClientSize);
            if (_currentFp == null) return;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            var box = _currentFp.BoundingBox;
            var width = _previewPanel.ClientSize.Width - 30f;
            var height = _previewPanel.ClientSize.Height - 30f;
            float scale = Math.Min(width / Math.Max(box.Width, 1), height / Math.Max(box.Height, 1));
            if (!float.IsFinite(scale) || scale <= 0) return;
            var vt = new PcbViewTransform
            {
                Scale = scale,
                OffsetX = _previewPanel.Width / 2f - (box.Left + box.Width / 2f) * scale,
                OffsetY = _previewPanel.Height / 2f - (box.Top + box.Height / 2f) * scale,
                ActiveLayer = _currentFp.Layer
            };
            _currentFp.Draw(g, vt, _ => true);
            using var ink = new SolidBrush(Theme.TextPrimary);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            foreach (var pad in _currentFp.Pads)
                if (Math.Min(pad.Size.Width, pad.Size.Height) * scale >= 12)
                    g.DrawString(pad.Number, Theme.FontSmall, ink, vt.ToScreen(_currentFp.PadPosition(pad)), format);
        }
    }
}
