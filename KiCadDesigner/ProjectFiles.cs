using KiCadDesigner.Controls;
using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner;

public partial class MainForm
{
    private sealed record DocumentCopy(bool IsPcb, string Name, string Contents);
    private DocumentCopy? _documentClipboard;
    private DesignDocument? SelectedDocument => AppTreeView.SelectedNode?.Tag as DesignDocument;

    private static string DocumentExtension(bool pcb) => pcb ? ".kicad_pcb" : ".kicad_sch";

    private static string DocumentName(DesignDocument document) =>
        document.Path != null ? Path.GetFileName(document.Path) :
        document.DraftName ?? (document.IsPcb ? "새 PCB" : "새 회로도");

    private void BuildProjectFileMenu()
    {
        var menu = new ContextMenuStrip { Renderer = menuStrip.Renderer };
        menu.Items.Add("회로도 파일 추가…", null, (_, _) => OpenDocuments(false));
        menu.Items.Add("PCB 파일 추가…", null, (_, _) => OpenDocuments(true));
        menu.Items.Add(new ToolStripSeparator());
        var copy = menu.Items.Add("복사", null, (_, _) => CopyProjectFile());
        var paste = menu.Items.Add("붙여넣기", null, (_, _) => PasteProjectFile());
        var saveCopy = menu.Items.Add("사본 저장…", null, (_, _) => SaveProjectCopy());
        var rename = menu.Items.Add("이름 바꾸기…", null, (_, _) => RenameProjectFile());
        var up = menu.Items.Add("위로 이동", null, (_, _) => MoveProjectFile(-1));
        var down = menu.Items.Add("아래로 이동", null, (_, _) => MoveProjectFile(1));
        menu.Items.Add(new ToolStripSeparator());
        var remove = menu.Items.Add("프로젝트에서 제거", null, (_, _) => RemoveProjectFile(recycle: false));
        var recycle = menu.Items.Add("파일을 휴지통으로 이동…", null, (_, _) => RemoveProjectFile(recycle: true));
        ((ToolStripMenuItem)copy).ShortcutKeyDisplayString = "Ctrl+C";
        ((ToolStripMenuItem)paste).ShortcutKeyDisplayString = "Ctrl+V";
        ((ToolStripMenuItem)rename).ShortcutKeyDisplayString = "F2";
        ((ToolStripMenuItem)up).ShortcutKeyDisplayString = "Alt+↑";
        ((ToolStripMenuItem)down).ShortcutKeyDisplayString = "Alt+↓";
        ((ToolStripMenuItem)remove).ShortcutKeyDisplayString = "Delete";
        menu.Opening += (_, _) =>
        {
            var document = SelectedDocument;
            copy.Enabled = saveCopy.Enabled = rename.Enabled = remove.Enabled = document != null;
            recycle.Enabled = document?.Path != null;
            paste.Enabled = CanPasteProjectFile();
            up.Enabled = document?.Node?.PrevNode != null;
            down.Enabled = document?.Node?.NextNode != null;
        };
        AppTreeView.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) AppTreeView.SelectedNode = AppTreeView.GetNodeAt(e.Location);
        };
        AppTreeView.ContextMenuStrip = menu;
    }

    private bool ProcessProjectKey(Keys keys)
    {
        switch (keys)
        {
            case Keys.Control | Keys.C: CopyProjectFile(); return true;
            case Keys.Control | Keys.V: PasteProjectFile(); return true;
            case Keys.F2: RenameProjectFile(); return true;
            case Keys.Delete: RemoveProjectFile(recycle: false); return true;
            case Keys.Alt | Keys.Up: MoveProjectFile(-1); return true;
            case Keys.Alt | Keys.Down: MoveProjectFile(1); return true;
            default: return false;
        }
    }

    private void ProjectFileAction(string title, Action action)
    {
        try { action(); }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException)
        {
            MessageBox.Show(this, error.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string SnapshotDocument(DesignDocument document) => document.IsPcb
        ? PcbFileIo.Serialize((PcbBoard)document.Model) : SchFileIo.Serialize((SchSheet)document.Model);

    private void CopyProjectFile()
    {
        if (SelectedDocument is not { } document) return;
        ProjectFileAction("파일 복사", () =>
        {
            _documentClipboard = new DocumentCopy(document.IsPcb, DocumentName(document), SnapshotDocument(document));
            UpdateStatus($"복사됨 · {_documentClipboard.Name}");
        });
    }

    private bool CanPasteProjectFile()
    {
        if (_documentClipboard is not { } copy) return false;
        var node = AppTreeView.SelectedNode;
        var branch = copy.IsPcb ? _pcbBranch : _schematicBranch;
        return node == null || node == branch || node == branch.Parent || node.Parent == branch;
    }

    private string CopyName(bool pcb, string original)
    {
        string stem = Path.GetFileNameWithoutExtension(original) + " - 사본";
        string extension = DocumentExtension(pcb);
        var names = Documents.Where(document => document.IsPcb == pcb)
            .Select(DocumentName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string name = stem + extension;
        for (int number = 2; names.Contains(name); number++) name = $"{stem} {number}{extension}";
        return name;
    }

    private void PasteProjectFile()
    {
        if (!CanPasteProjectFile() || _documentClipboard is not { } copy) return;
        ProjectFileAction("파일 붙여넣기", () =>
        {
            object model = copy.IsPcb ? PcbFileIo.Deserialize(copy.Contents) : SchFileIo.Deserialize(copy.Contents);
            var document = AddDocument(new DesignDocument(copy.IsPcb, model)
            {
                DraftName = CopyName(copy.IsPcb, copy.Name), Dirty = true
            });
            ActivateDocument(document);
        });
    }

    private void SaveProjectCopy()
    {
        if (SelectedDocument is not { } document) return;
        string extension = DocumentExtension(document.IsPcb);
        using var dialog = new SaveFileDialog
        {
            Title = "사본 저장",
            Filter = document.IsPcb ? "KiCad PCB (*.kicad_pcb)|*.kicad_pcb" : "KiCad 회로도 (*.kicad_sch)|*.kicad_sch",
            DefaultExt = extension.TrimStart('.'), AddExtension = true, OverwritePrompt = true,
            FileName = CopyName(document.IsPcb, DocumentName(document)),
            InitialDirectory = document.Path == null ? "" : Path.GetDirectoryName(document.Path)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ProjectFileAction("사본 저장", () =>
        {
            var path = Path.GetFullPath(dialog.FileName);
            if (!Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"{extension} 확장자로 저장하세요.");
            if (Documents.Any(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("프로젝트에 열린 파일과 다른 경로를 선택하세요.");
            File.WriteAllText(path, SnapshotDocument(document));
            UpdateStatus($"사본 저장됨 · {Path.GetFileName(path)}");
        });
    }

    private void RenameProjectFile()
    {
        if (SelectedDocument is not { } document) return;
        using var dialog = new InputDialog("새 파일 이름", Path.GetFileNameWithoutExtension(DocumentName(document)));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ProjectFileAction("이름 바꾸기", () => RenameProjectDocument(document, dialog.InputText));
    }

    private void RenameProjectDocument(DesignDocument document, string input)
    {
        string extension = DocumentExtension(document.IsPcb);
        string name = input.Trim();
        if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name = name[..^extension.Length];
        if (name.Length == 0 || name.EndsWith('.') || name.EndsWith(' ') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new IOException("올바른 파일 이름을 입력하세요.");
        name += extension;
        if (document.Path is { } source)
        {
            var target = Path.Combine(Path.GetDirectoryName(source)!, name);
            if (target.Equals(source, StringComparison.Ordinal)) return;
            if (Documents.Any(item => item != document && string.Equals(item.Path, target, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("같은 경로의 문서가 이미 프로젝트에 열려 있습니다.");
            File.Move(source, target);
            document.Path = target;
        }
        else
        {
            if (Documents.Any(item => item != document && item.IsPcb == document.IsPcb &&
                string.Equals(DocumentName(item), name, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("같은 이름의 문서가 이미 프로젝트에 있습니다.");
            document.DraftName = name;
            document.Dirty = true;
        }
        UpdateNode(document);
        UpdateTitle();
    }

    private void MoveProjectFile(int offset)
    {
        if (SelectedDocument?.Node is not { Parent: { } branch } node) return;
        int index = node.Index + offset;
        if (index < 0 || index >= branch.Nodes.Count) return;
        node.Remove();
        branch.Nodes.Insert(index, node);
        AppTreeView.SelectedNode = node;
        node.EnsureVisible();
    }

    private void RemoveProjectFile(bool recycle)
    {
        if (SelectedDocument is not { } document || (recycle && document.Path == null)) return;
        if (document.Dirty || recycle)
        {
            string action = recycle ? "파일을 휴지통으로 이동할까요?" : "프로젝트에서 제거할까요?";
            string message = $"{DocumentName(document)}{Environment.NewLine}{action}";
            if (document.Dirty) message += $"{Environment.NewLine}저장하지 않은 변경 사항은 사라집니다.";
            if (MessageBox.Show(this, message, "프로젝트 문서", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        }
        ProjectFileAction("파일 삭제", () =>
        {
            if (recycle)
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(document.Path!,
                    Microsoft.VisualBasic.FileIO.UIOption.AllDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
                    Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
            DetachProjectDocument(document);
        });
    }

    private void DetachProjectDocument(DesignDocument document)
    {
        if (document.Node is not { Parent: { } branch } node) return;
        var next = node.NextNode ?? node.PrevNode;
        node.Remove();
        document.Node = null;
        if (document == _activeSheet || document == _activeBoard)
        {
            var replacement = next?.Tag as DesignDocument ?? AddDocument(new DesignDocument(document.IsPcb,
                document.IsPcb ? new PcbBoard() : new SchSheet()));
            ActivateDocument(replacement);
        }
        else AppTreeView.SelectedNode = next ?? branch;
    }
}
