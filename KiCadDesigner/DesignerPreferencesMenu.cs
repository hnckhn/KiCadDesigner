using System.ComponentModel;
using System.Diagnostics;
using KiCadDesigner.Controls;
using KiCadDesigner.PCB;

namespace KiCadDesigner;

public partial class MainForm
{
    private void RememberDesignerFile(string path)
    {
        try { DesignerSettings.RememberFile(Path.GetFullPath(path)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { UpdateStatus("최근 파일 기록을 저장하지 못했습니다."); }
    }

    private async Task RestoreDesignerSession()
    {
        if (!DesignerSettings.Current.RememberSession) return;
        int failures = 0;
        var paths = DesignerSettings.ReadSession().Where(File.Exists).ToArray();
        for (int i = 0; i < paths.Length; i++)
        {
            try { await OpenDocument(paths[i], remember: false, batch: $" ({i + 1}/{paths.Length})"); }
            catch (Exception error) when (IsDocumentFileError(error)) { failures++; }
        }
        if (failures != 0) UpdateStatus($"이전 세션의 파일 {failures}개를 복원하지 못했습니다.");
    }

    private void AddRecentDocuments(ToolStripMenuItem file, bool pcb)
    {
        var menu = new ToolStripMenuItem("최근 파일");
        file.DropDownItems.Add(menu);
        file.DropDownOpening += (_, _) =>
        {
            while (menu.DropDownItems.Count > 0)
            {
                var old = menu.DropDownItems[0];
                menu.DropDownItems.RemoveAt(0);
                old.Dispose();
            }
            string extension = pcb ? ".kicad_pcb" : ".kicad_sch";
            foreach (string path in DesignerSettings.ReadRecent().Where(path =>
                path.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                .Take(Math.Clamp(DesignerSettings.Current.RecentFiles, 0, 30)))
            {
                var item = new ToolStripMenuItem(Path.GetFileName(path)) { ToolTipText = path };
                item.Click += async (_, _) =>
                {
                    try { await OpenDocument(path); }
                    catch (Exception error) when (IsDocumentFileError(error)) { MessageBox.Show(this, error.Message, "파일 열기"); }
                };
                menu.DropDownItems.Add(item);
            }
            menu.Enabled = menu.DropDownItems.Count > 0;
        };
    }

    private void BuildPreferencesMenu()
    {
        var settings = new ToolStripMenuItem("설정(&P)");
        menuStrip.Items.Insert(menuStrip.Items.IndexOf(tsmiHelp), settings);
        Add("경로 구성…", "path", "origin", EditConfiguredPaths);
        Add("심볼 라이브러리 관리…", "library_table", "file", ShowSchematicLibrary);
        Add("풋프린트 라이브러리 관리…", "library_table", "footprint", ShowFootprintLibrary);
        Add("디자인 블록 라이브러리 관리…", "library_table", "file", ShowDesignBlockLibraries);
        var preferences = Add("환경설정…", "preference", "settings", EditDesignerPreferences);
        preferences.ShortcutKeyDisplayString = "Ctrl+,";
        settings.DropDownItems.Add(new ToolStripSeparator());
        var language = Add("언어 설정", "language", "settings", null);
        language.ToolTipText = "KiCad 도움말에 사용할 언어를 선택합니다.";
        foreach (var (caption, locale) in new[] { ("도움말 English", "en"), ("도움말 日本語", "ja") })
        {
            var item = new ToolStripMenuItem(caption);
            item.Click += (_, _) => SettingsAction(() => DesignerSettings.SavePreferences(
                DesignerSettings.Current with { HelpLanguage = locale }));
            language.DropDownOpening += (_, _) => item.Checked = DesignerSettings.Current.HelpLanguage == locale;
            language.DropDownItems.Add(item);
        }
        settings.DropDownItems.Add(new ToolStripSeparator());
        Add("텍스트 파일 열기…", "text", "file", () => OpenHelper(false));
        Add("PDF 파일 열기…", "file_pdf", "file", () => OpenHelper(true));

        ToolStripMenuItem Add(string title, string icon, string fallback, Action? action)
        {
            var item = new ToolStripMenuItem(title, SchematicMenuIcons.Create(icon, fallback))
            {
                ImageScaling = ToolStripItemImageScaling.None
            };
            _schematicMenuIcons.Add((item, icon, fallback));
            item.Disposed += (_, _) => item.Image?.Dispose();
            if (action != null) item.Click += (_, _) => SettingsAction(action);
            settings.DropDownItems.Add(item);
            return item;
        }
    }

    private void SettingsAction(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException or InvalidDataException)
        {
            MessageBox.Show(this, error.Message, "설정", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void EditConfiguredPaths()
    {
        string? folder = ActiveDocument.Path is { } path ? Path.GetDirectoryName(Path.GetFullPath(path)) : null;
        using var dialog = new ConfigurePathsDialog(folder);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Result is { } paths)
        {
            DesignerSettings.SavePaths(paths);
            UpdateStatus("라이브러리 경로 적용됨");
        }
    }

    private void EditDesignerPreferences()
    {
        var previous = DesignerSettings.Current;
        using var dialog = new DesignerPreferencesDialog(EditCanvasGrid, () => EditPcbBoardSetup());
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var preferences = dialog.Result;
        DesignerSettings.SavePreferences(preferences);
        CanvasColors.SetMany(("Schematic", dialog.SchematicBackground), ("PCB", dialog.PcbBackground));
        ApplyDesignerPreferences(previous.Accelerated != preferences.Accelerated);
        UpdateStatus("환경설정 적용됨");
    }

    private void ApplyDesignerPreferences(bool rendererChanged)
    {
        var preferences = DesignerSettings.Current;
        if (DesignerSettings.LightTheme(preferences) is bool light)
        {
            Theme.Apply(this, light);
            RefreshSchematicMenuIcons();
            _pcbLayerPanel.RefreshLayerAppearance();
        }

        void ApplyIcons(ToolStripItemCollection items)
        {
            foreach (var item in items.OfType<ToolStripMenuItem>())
            {
                if (item.Image != null) item.DisplayStyle = preferences.MenuIcons
                    ? ToolStripItemDisplayStyle.ImageAndText : ToolStripItemDisplayStyle.Text;
                if (item.HasDropDownItems) ApplyIcons(item.DropDownItems);
            }
        }
        ApplyIcons(menuStrip.Items);
        _pcbCanvas.ShowNetNames = preferences.PcbNetNames;
        _netNamesToggle.Checked = preferences.PcbNetNames;
        _pcbCanvas.SetRealTimeRouteDrc(preferences.PcbLiveDrc);
        if (rendererChanged)
        {
            _pcbCanvas.RefreshRenderer();
            _schCanvas.RefreshRenderer();
            _gerberView.RefreshRenderer();
        }
        else
        {
            _pcbCanvas.Invalidate();
            _schCanvas.Invalidate();
            _gerberView.RefreshCanvas();
        }
    }

    private void ShowFootprintLibrary()
    {
        ShowProjectTree();
        if (_pcbPicker.Parent is TabPage page && page.Parent is TabControl tabs) tabs.SelectedTab = page;
        _pcbPicker.Focus();
    }

    private void ShowDesignBlockLibraries()
    {
        const string variable = "KICAD10_DESIGN_BLOCK_DIR";
        const string title = "디자인 블록 라이브러리 관리";
        using var dialog = new ThemedDialog { Text = title, StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(690, 360), MinimizeBox = false, ShowInTaskbar = false };
        var libraries = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 41 };
        Button Add(string text, Action click)
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += (_, _) => SettingsAction(click);
            buttons.Controls.Add(button);
            return button;
        }
        void RefreshList()
        {
            libraries.Items.Clear();
            if (DesignerSettings.PathValue(variable) is not { } root || !Directory.Exists(root)) return;
            if (root.EndsWith(".kicad_blocks", StringComparison.OrdinalIgnoreCase)) libraries.Items.Add(root);
            else libraries.Items.AddRange(Directory.GetDirectories(root, "*.kicad_blocks"));
            if (libraries.Items.Count > 0) libraries.SelectedIndex = 0;
        }
        var change = Add("라이브러리 폴더 지정…", () =>
        {
            using var picker = new FolderBrowserDialog { Description = "KiCad 디자인 블록 라이브러리 폴더 선택" };
            if (DesignerSettings.PathValue(variable) is { } root && Directory.Exists(root)) picker.SelectedPath = root;
            if (picker.ShowDialog(dialog) != DialogResult.OK) return;
            var paths = new Dictionary<string, string>(DesignerSettings.Paths, StringComparer.OrdinalIgnoreCase)
                { [variable] = picker.SelectedPath };
            DesignerSettings.SavePaths(paths);
            RefreshList();
        });
        change.Enabled = Environment.GetEnvironmentVariable(variable) == null;
        Add("선택한 폴더 열기", () =>
        {
            if (libraries.SelectedItem is string directory)
                Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true })?.Dispose();
        });
        Add("닫기", dialog.Close).DialogResult = DialogResult.Cancel;
        dialog.Controls.Add(libraries);
        dialog.Controls.Add(buttons);
        RefreshList();
        dialog.ShowDialog(this);
    }

    private void OpenHelper(bool pdf)
    {
        using var dialog = new OpenFileDialog
        {
            Filter = pdf ? "PDF (*.pdf)|*.pdf" : "텍스트 파일 (*.txt;*.log;*.kicad_dru)|*.txt;*.log;*.kicad_dru|모든 파일|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string configured = pdf ? DesignerSettings.Current.PdfViewer : DesignerSettings.Current.TextEditor;
        if (string.IsNullOrWhiteSpace(configured))
        {
            if (pdf) Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true })?.Dispose();
            else Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { dialog.FileName } })?.Dispose();
            return;
        }
        var executable = DesignerSettings.ExpandPath(configured);
        if (executable == null || !File.Exists(executable))
            throw new FileNotFoundException("환경설정에서 지정한 프로그램을 찾을 수 없습니다.", configured);
        Process.Start(new ProcessStartInfo(executable) { ArgumentList = { dialog.FileName } })?.Dispose();
    }
}
