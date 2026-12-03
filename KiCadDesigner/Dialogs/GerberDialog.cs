using KiCadDesigner.PCB;

namespace KiCadDesigner;

public partial class GerberDialog : ThemedDialog
{
    private readonly PcbBoard _board;
    private readonly CheckBox _checkDrc;
    private bool _exporting;

    public GerberDialog(PcbBoard board)
    {
        _board = board;
        InitializeComponent();
        Text = "Gerber / Excellon 제조 파일";
        lblTitle.Text = Text;
        lblStatus.Text = "선택한 레이어와 드릴을 새 폴더 또는 ZIP에 저장합니다.";
        chkDrillMerge.Checked = false;
        _checkDrc = new CheckBox
        {
            Text = "출력 전 전체 DRC 실행", AutoSize = true,
            ForeColor = Theme.TextPrimary, Location = new Point(235, 22)
        };
        grpOptions.Controls.Add(_checkDrc);
        int y = 4;
        foreach (var layer in PcbManufacturing.Layers(board).Append("Drill"))
        {
            pnlLayers.Controls.Add(new CheckBox
            {
                Text = layer == "Drill" ? "Excellon 드릴 (.drl)" : layer,
                Tag = layer,
                Checked = true,
                ForeColor = Theme.TextPrimary,
                Font = Theme.FontMono,
                Location = new Point(8, y),
                AutoSize = true
            });
            y += 24;
        }
    }

    private async void btnExport_Click(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog { Description = "제조 파일을 저장할 위치" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var selected = pnlLayers.Controls.OfType<CheckBox>().Where(check => check.Checked)
            .Select(check => (string)check.Tag!).ToArray();
        var layers = selected.Where(layer => layer != "Drill").ToArray();
        bool drill = selected.Contains("Drill"), merge = chkDrillMerge.Checked, zip = chkZipOutput.Checked;
        bool checkDrc = _checkDrc.Checked;
        string destination = dialog.SelectedPath;
        _exporting = true;
        btnExport.Enabled = false;
        btnClose.Enabled = false;
        grpOptions.Enabled = false;
        lblStatus.Text = "KiCad에서 제조 파일 생성 중…";
        progressBar.Style = ProgressBarStyle.Marquee;
        try
        {
            var progress = new Progress<string>(status => { if (_exporting) lblStatus.Text = status; });
            var result = await Task.Run(() => PcbManufacturing.ExportAsync(_board, destination,
                layers, drill, merge, zip, checkDrc, progress));
            lblStatus.Text = "제조 파일을 저장했습니다.";
            var summary = result.DrcFindings switch
            {
                null => layers.Length > 0 ? "Edge.Cuts 검사 완료 · 전체 DRC 미실행" : "드릴 전용 출력 · 전체 DRC 미실행",
                0 => "전체 DRC 검사 항목 없음",
                _ => $"DRC 검사 항목 {result.DrcFindings}개"
            };
            if (result.OmittedEdges > 0)
                summary += $"{Environment.NewLine}제조용 복사본에서 길이 0의 Edge.Cuts 선 {result.OmittedEdges}개를 제외했습니다.";
            MessageBox.Show(this, $"{result.Path}{Environment.NewLine}{Environment.NewLine}{summary}",
                Text, MessageBoxButtons.OK, result.DrcFindings > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            lblStatus.Text = "내보내기에 실패했습니다.";
            MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            progressBar.Style = ProgressBarStyle.Continuous;
            _exporting = false;
            btnExport.Enabled = true;
            btnClose.Enabled = true;
            grpOptions.Enabled = true;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (_exporting) e.Cancel = true;
    }

    private void btnClose_Click(object? sender, EventArgs e) => Close();
    private void btnSelectAll_Click(object? sender, EventArgs e) => SelectLayers(true);
    private void btnSelectNone_Click(object? sender, EventArgs e) => SelectLayers(false);

    private void SelectLayers(bool selected)
    {
        foreach (var check in pnlLayers.Controls.OfType<CheckBox>()) check.Checked = selected;
    }
}
