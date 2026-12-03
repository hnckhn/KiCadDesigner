using KiCadDesigner.PCB;

namespace KiCadDesigner;

public partial class DrcDialog : ThemedDialog
{
    private readonly PcbBoard _board;
    private bool _checking;

    public DrcDialog(PcbBoard board)
    {
        _board = board;
        InitializeComponent();
        lblTitle.Text = "PCB 설계 규칙 검사 (KiCad DRC)";
        lvResults.Columns[3].Text = "검사 유형";
    }

    private async void btnRun_Click(object? sender, EventArgs e)
    {
        _checking = true;
        btnRun.Enabled = false;
        btnClose.Enabled = false;
        lvResults.Items.Clear();
        lblTitle.Text = "PCB 설계 규칙 검사 중…";
        try
        {
            var findings = await PcbManufacturing.CheckAsync(_board);
            foreach (var finding in findings)
            {
                var row = new ListViewItem(finding.Severity);
                row.SubItems.Add(finding.Description);
                row.SubItems.Add(finding.Location);
                row.SubItems.Add(finding.Type);
                lvResults.Items.Add(row);
            }
            lblTitle.Text = $"PCB 설계 규칙 검사 · {findings.Count}개 항목";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            lblTitle.Text = "검사에 실패했습니다.";
            MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _checking = false;
            btnRun.Enabled = true;
            btnClose.Enabled = true;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (_checking) e.Cancel = true;
    }

    private void btnClose_Click(object? sender, EventArgs e) => Close();
}
