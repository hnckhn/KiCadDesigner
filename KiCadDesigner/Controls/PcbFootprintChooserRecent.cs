namespace KiCadDesigner.Controls;

internal sealed partial class PcbFootprintChooser
{
    private readonly HashSet<Entry> _recentSelection = [];
    private Entry? _recentAnchor;

    private void AttachRecentMenu(TreeView tree)
    {
        var menu = new ContextMenuStrip();
        var remove = menu.Items.Add("선택 항목 삭제", null, (_, _) => RemoveRecentSelection());
        var clear = menu.Items.Add("최근 사용 기록 전체 삭제…", null, (_, _) =>
        {
            if (Recent.Count > 0 && MessageBox.Show(this, "최근 사용 기록을 모두 삭제할까요?",
                    "최근 사용 풋프린트", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                UpdateRecentHistory(Recent.ToArray(), RecentPath);
        });
        menu.Opening += (_, _) =>
        {
            int count = _recentSelection.Count;
            remove.Text = count > 1 ? $"선택 항목 {count}개 삭제" : "선택 항목 삭제";
            remove.Enabled = count > 0;
            clear.Enabled = Recent.Count > 0;
        };
        tree.ContextMenuStrip = menu;
        tree.Disposed += (_, _) => menu.Dispose();

        tree.NodeMouseClick += (_, e) =>
        {
            if (e.Node?.Tag is not Entry entry)
            {
                if (e.Button == MouseButtons.Left)
                {
                    _recentSelection.Clear();
                    _recentAnchor = null;
                    tree.Invalidate();
                }
                return;
            }
            ChangeRecentSelection(tree, entry, ModifierKeys, e.Button == MouseButtons.Right);
        };
        tree.AfterSelect += (_, e) =>
        {
            if (!_updating && e.Action == TreeViewAction.ByKeyboard && e.Node?.Tag is Entry entry)
                ChangeRecentSelection(tree, entry, ModifierKeys, rightClick: false);
        };
        tree.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete && _recentSelection.Count > 0)
            {
                RemoveRecentSelection();
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.A && e.Control && !e.Shift && !e.Alt)
            {
                _recentSelection.UnionWith(VisibleRecentLeaves(tree));
                tree.Invalidate();
                e.SuppressKeyPress = true;
            }
        };
    }

    private static IEnumerable<Entry> VisibleRecentLeaves(TreeView tree) =>
        tree.Nodes.Cast<TreeNode>().Where(node => node.IsExpanded)
            .SelectMany(node => node.Nodes.Cast<TreeNode>().Select(child => child.Tag).OfType<Entry>());

    private void ChangeRecentSelection(TreeView tree, Entry entry, Keys modifiers, bool rightClick)
    {
        if (rightClick && _recentSelection.Contains(entry)) return;
        if (!rightClick && (modifiers & Keys.Shift) != 0 && _recentAnchor != null)
        {
            var rows = VisibleRecentLeaves(tree).ToArray();
            int anchor = Array.IndexOf(rows, _recentAnchor);
            int target = Array.IndexOf(rows, entry);
            if (anchor >= 0 && target >= 0)
            {
                if ((modifiers & Keys.Control) == 0) _recentSelection.Clear();
                _recentSelection.UnionWith(rows.Skip(Math.Min(anchor, target)).Take(Math.Abs(anchor - target) + 1));
                tree.Invalidate();
                return;
            }
        }
        if (!rightClick && (modifiers & Keys.Control) != 0)
        {
            if (!_recentSelection.Add(entry)) _recentSelection.Remove(entry);
        }
        else
        {
            _recentSelection.Clear();
            _recentSelection.Add(entry);
        }
        _recentAnchor = entry;
        tree.Invalidate();
    }

    private void RemoveRecentSelection() => UpdateRecentHistory(_recentSelection.ToArray(), RecentPath);

    private void UpdateRecentHistory(IReadOnlyCollection<Entry> entries, string path)
    {
        if (entries.Count == 0) return;
        bool Removed(Entry row) => entries.Any(entry => SameEntry(row, entry));
        var remaining = Recent.Where(row => !Removed(row)).ToList();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, System.Text.Json.JsonSerializer.Serialize(remaining));
                File.Move(temp, path, overwrite: true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, error.Message, "최근 사용 기록 저장 실패", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Recent.Clear();
        Recent.AddRange(remaining);
        _recent.Entries.RemoveAll(Removed);
        _recentSelection.Clear();
        _recentAnchor = null;
        Filter();
    }
}
