using System.Diagnostics;
using KiCadDesigner.Controls;
using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner;

public partial class MainForm
{
    private void ShowProjectTree()
    {
        if (_projectTool.Position == ToolPosition.Hidden) _projectTool.SetPosition(ToolPosition.Left);
        if (AppTreeView.Parent is TabPage page && page.Parent is TabControl tabs) tabs.SelectedTab = page;
        AppTreeView.Focus();
    }

    private void LaunchKiCad(string executable, string? boardPath = null)
    {
        try
        {
            var directory = Path.GetDirectoryName(PcbManufacturing.FindCli())!;
            var start = new ProcessStartInfo(Path.Combine(directory, executable)) { UseShellExecute = false };
            DesignerSettings.ApplyExternalPaths(start, boardPath);
            if (boardPath != null) start.ArgumentList.Add(boardPath);
            using var process = Process.Start(start);
        }
        catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, error.Message, "KiCad 실행", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenBoardCopyInKiCad(string command)
    {
        using var dialog = new SaveFileDialog { Title = $"KiCad에서 {command.TrimEnd('…')} 실행용 기판 복사본 저장",
            Filter = "KiCad PCB (*.kicad_pcb)|*.kicad_pcb", DefaultExt = "kicad_pcb",
            FileName = Path.GetFileNameWithoutExtension(_activeBoard.Path ?? "Board") + "-KiCad" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string destination = Path.GetFullPath(dialog.FileName);
        if (Documents.Any(doc => doc.Path is { } path &&
                string.Equals(Path.GetFullPath(path), destination, StringComparison.OrdinalIgnoreCase)) ||
            File.Exists(Path.ChangeExtension(destination, ".kicad_pro")) ||
            File.Exists(Path.ChangeExtension(destination, ".kicad_dru")))
        {
            MessageBox.Show(this, "열려 있는 기판이나 기존 프로젝트 설정과 다른 이름으로 복사본을 저장하세요.", command);
            return;
        }
        try
        {
            _ = PcbManufacturing.FindCli();
            PcbFileIo.Save(_pcbCanvas.Board, destination);
            PcbBoardSettings.WriteCompanions(_pcbCanvas.Board, destination);
            LaunchKiCad("pcbnew.exe", destination);
            UpdateStatus("KiCad에서 복사본을 편집한 뒤 파일 메뉴에서 다시 열 수 있습니다.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, error.Message, command, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void MigrateModelPaths()
    {
        const string title = "3D 모델 경로 마이그레이션";
        try
        {
            string binary = PcbManufacturing.FindCli();
            string version = FileVersionInfo.GetVersionInfo(binary).FileMajorPart.ToString();
            if (version == "0")
                version = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(binary)))!.Split('.')[0];
            if (!int.TryParse(version, out int major) || major < 6)
                throw new InvalidDataException("설치된 KiCad의 버전을 확인할 수 없습니다.");
            var variable = $"KICAD{major}_3DMODEL_DIR";
            var models = DesignerSettings.PathValue(variable) ??
                Path.GetFullPath(Path.Combine(Path.GetDirectoryName(binary)!, "..", "share", "kicad", "3dmodels"));
            _pcbCanvas.MigrateModelPaths(variable, models);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, error.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowZoneManager()
    {
        using var dialog = new ThemedDialog { Text = "영역 관리자", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(615, 345), MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false };
        var list = new ListBox { Dock = DockStyle.Fill };
        var zones = _pcbCanvas.Board.Zones.ToArray();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 43, Padding = new Padding(5) };
        var edit = new Button { Text = "속성…", AutoSize = true };
        var locate = new Button { Text = "기판에서 보기", AutoSize = true };
        var fill = new Button { Text = "동판 다시 채우기", AutoSize = true, DialogResult = DialogResult.Yes };
        var close = new Button { Text = "닫기", AutoSize = true, DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([edit, locate, fill, close]);
        dialog.Controls.Add(list);
        dialog.Controls.Add(buttons);
        dialog.CancelButton = close;
        foreach (var zone in zones) list.Items.Add(ZoneTitle(zone));
        edit.Enabled = locate.Enabled = zones.Length > 0;
        fill.Enabled = zones.Any(zone => zone.IsCopperZone);
        if (zones.Length > 0) list.SelectedIndex = 0;
        edit.Click += (_, _) => EditZone();
        list.DoubleClick += (_, _) => EditZone();
        locate.Click += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            _pcbCanvas.FocusZone(zones[list.SelectedIndex]);
            dialog.Close();
        };
        if (dialog.ShowDialog(this) == DialogResult.Yes) RefillPcbZones(this, EventArgs.Empty);

        void EditZone()
        {
            int index = list.SelectedIndex;
            if (index >= 0 && _pcbCanvas.EditBoardZone(dialog, zones[index]))
                list.Items[index] = ZoneTitle(zones[index]);
        }
        static string ZoneTitle(PcbZone zone) =>
            $"{(zone.IsRuleArea ? "규칙 영역" : "구리 영역")}  ·  {zone.Settings.Name}  ·  {zone.Net}  ·  " +
            string.Join(", ", zone.ZoneLayers.DefaultIfEmpty(zone.Layer).Select(PcbLayerInfo.Name));
    }

    private void BackAnnotateActiveSheet()
    {
        var sheet = (SchSheet)_activeSheet.Model;
        var linked = _pcbCanvas.Board.Footprints.Where(fp => !fp.BoardOnly && !string.IsNullOrEmpty(fp.SchematicPath))
            .ToLookup(fp => fp.SchematicPath!.Split('/').Last(), StringComparer.OrdinalIgnoreCase);
        var changes = new Dictionary<SchComponent, PcbFootprint>();
        foreach (var units in sheet.Components.GroupBy(symbol => symbol.Reference, StringComparer.OrdinalIgnoreCase))
        {
            var matches = units.SelectMany(symbol => linked[symbol.Uuid]).Distinct().Take(2).ToArray();
            if (matches is not [var footprint]) continue;
            foreach (var symbol in units.Where(symbol => symbol.Reference != footprint.Reference ||
                symbol.Value != footprint.Value || symbol.Footprint != footprint.LibId ||
                symbol.InBom == footprint.ExcludeBom || symbol.DoNotPopulate != footprint.DoNotPopulate ||
                symbol.ExcludePositionFiles != footprint.ExcludePosition))
                changes.Add(symbol, footprint);
        }
        if (changes.Count == 0)
        {
            MessageBox.Show(this, "현재 회로도에서 갱신할 연결 심볼이 없습니다.", "PCB에서 회로도 업데이트");
            return;
        }
        var duplicate = sheet.Components.GroupBy(symbol => changes.GetValueOrDefault(symbol)?.Reference ?? symbol.Reference,
            StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1 &&
                group.Select(symbol => symbol.Reference).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1);
        if (duplicate != null)
        {
            MessageBox.Show(this, $"참조 {duplicate.Key}가 중복됩니다.", "PCB에서 회로도 업데이트");
            return;
        }
        if (MessageBox.Show(this, $"현재 회로도에서 심볼 {changes.Count}개의 참조, 값, 풋프린트 및 제조 속성을 갱신하시겠습니까?",
            "PCB에서 회로도 업데이트", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        foreach (var (symbol, footprint) in changes)
        {
            symbol.Instances = SchFileIo.UpdateInstanceReference(symbol.Instances, symbol.Reference, footprint.Reference);
            symbol.Reference = footprint.Reference;
            symbol.Value = footprint.Value;
            symbol.Footprint = footprint.LibId;
            symbol.InBom = !footprint.ExcludeBom;
            symbol.DoNotPopulate = footprint.DoNotPopulate;
            symbol.ExcludePositionFiles = footprint.ExcludePosition;
        }
        ActivateDocument(_activeSheet);
        _schCanvas.RecordBackAnnotation();
    }
}
