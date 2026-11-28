using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner;

public partial class MainForm
{
    private readonly ToolStripProgressBar _fileProgress = new()
    {
        Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 25, Visible = false,
        Width = 145, Alignment = ToolStripItemAlignment.Right, AccessibleName = "파일 작업 진행"
    };
    private readonly ToolStripStatusLabel _fileStatus = new()
    {
        Visible = false, Spring = true, TextAlign = ContentAlignment.MiddleLeft
    };
    private bool _fileIoBusy;
    private int _fileIoGeneration;

    private static bool IsDocumentFileError(Exception error) => error is IOException or UnauthorizedAccessException or
        InvalidDataException or ArgumentException or System.Text.Json.JsonException or FormatException;

    internal async Task RunFileOperation<T>(string path, string operation, Func<Action<string>, T> work, Action<T> apply)
    {
        if (InvokeRequired)
        {
            await InvokeAsync(async _ => await RunFileOperation(path, operation, work, apply));
            return;
        }
        if (_fileIoBusy) throw new IOException("다른 파일 작업이 끝난 뒤 다시 시도하세요.");
        string caption = $"{Path.GetFileName(path)} · {operation}";
        int job = ++_fileIoGeneration;
        bool previousEnabled = Enabled;
        _fileIoBusy = true;
        _fileStatus.Text = caption + " · 준비 중…";
        _fileStatus.Visible = _fileProgress.Visible = true;
        _statusLabel.Visible = false;
        UseWaitCursor = true;
        Enabled = false;
        AppStatusStrip.Update();
        void Report(string step) => BeginInvoke(() =>
        {
            if (_fileIoBusy && _fileIoGeneration == job) _fileStatus.Text = caption + " · " + step;
        });
        try
        {
            var result = await Task.Run(() => work(Report));
            await InvokeAsync(() =>
            {
                ++_fileIoGeneration;
                _fileStatus.Text = caption + " · 화면에 반영 중…";
                AppStatusStrip.Update();
                apply(result);
                UpdateStatus(caption + " 완료");
            });
        }
        catch
        {
            await InvokeAsync(() => UpdateStatus(caption + " 실패"));
            throw;
        }
        finally
        {
            await InvokeAsync(() =>
            {
                _fileIoBusy = false;
                _fileStatus.Visible = _fileProgress.Visible = false;
                _statusLabel.Visible = true;
                UseWaitCursor = false;
                Enabled = previousEnabled;
            });
        }
    }

    private Task ReadDocumentFile(string path, bool pcb, string operation, Action<object> apply) =>
        RunFileOperation<object>(path, operation, report =>
        {
            report("파일 읽는 중…");
            string contents = File.ReadAllText(path);
            report(pcb ? "기판 데이터 분석 중…" : "회로도 데이터 분석 중…");
            if (!pcb) return SchFileIo.Deserialize(contents);
            var board = PcbFileIo.Deserialize(contents);
            report("프로젝트 설정 읽는 중…");
            PcbTrackRules.ReadProject(board, path);
            return board;
        }, apply);

    private Task WriteDocumentFile(string path, object model, string operation, bool backup, Action? apply = null) =>
        RunFileOperation(path, operation, report =>
        {
            if (backup)
            {
                report("이전 파일 백업 중…");
                DesignerSettings.BackupPreviousFile(path);
            }
            report("문서 데이터 변환 중…");
            string contents = model is PcbBoard board ? PcbFileIo.Serialize(board) : SchFileIo.Serialize((SchSheet)model);
            report("파일 쓰는 중…");
            File.WriteAllText(path, contents);
            if (model is PcbBoard pcb)
            {
                report("프로젝트 설정 저장 중…");
                PcbBoardSettings.WriteCompanions(pcb, path);
            }
            return true;
        }, _ => apply?.Invoke());

    private async Task DocumentFileAction(string title, Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception error) when (IsDocumentFileError(error))
        {
            MessageBox.Show(this, error.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
