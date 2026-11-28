using System.Text.RegularExpressions;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

public partial class PcbCanvas
{
    internal void EditFootprintFromTools()
    {
        if (ToolbarFootprint != null)
        {
            ToolbarEditFootprint();
            return;
        }
        using var dialog = new ThemedDialog { Text = "편집할 풋프린트 선택", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(440, 340), ShowInTaskbar = false };
        var footprints = Board.Footprints.OrderBy(fp => fp.Reference, StringComparer.OrdinalIgnoreCase).ToArray();
        var list = new ListBox { Dock = DockStyle.Fill };
        list.Items.AddRange(footprints.Select(fp => $"{fp.Reference}  ·  {fp.Value}  ·  {fp.LibId}").ToArray());
        var edit = new Button { Text = "속성 편집…", Dock = DockStyle.Bottom, Height = 36 };
        edit.Enabled = footprints.Length > 0;
        if (edit.Enabled) list.SelectedIndex = 0;
        dialog.Controls.Add(list);
        dialog.Controls.Add(edit);
        dialog.AcceptButton = edit;
        edit.Click += (_, _) => Edit();
        list.DoubleClick += (_, _) => Edit();
        dialog.ShowDialog(this);

        void Edit()
        {
            if (list.SelectedIndex < 0 || !PcbItemEditor.Edit(dialog, Board, footprints[list.SelectedIndex], null)) return;
            RecordEdit();
            NotifySelection();
            dialog.Close();
        }
    }

    internal bool EditBoardZone(IWin32Window owner, PcbZone zone)
    {
        if (!PcbItemEditor.Edit(owner, Board, zone, null)) return false;
        RecordEdit();
        NotifySelection();
        return true;
    }

    internal void FocusZone(PcbZone zone)
    {
        ClearSelection();
        zone.Selected = true;
        _selected.Add(zone);
        NotifySelection();
        FitItems(selection: true);
    }

    internal void FocusFootprint(PcbFootprint footprint) => FocusFootprints([footprint], fitBoard: false);

    internal void FocusFootprints(IReadOnlyList<PcbFootprint> footprints, bool fitBoard)
    {
        if (footprints.Count == 0) return;
        SetTool(PcbTool.Select);
        ClearSelection();
        _bomFootprintFocus = fitBoard;
        foreach (var footprint in footprints)
        {
            footprint.Selected = true;
            _selected.Add(footprint);
        }
        FitItems(selection: !fitBoard);
        NotifySelection();
        Focus();
    }

    internal void CleanupBoardGraphics(bool graphics)
    {
        string title = graphics ? "그래픽 정리" : "배선 및 비아 정리";
        var lines = graphics ? Redundant(Board.GLines, line => (line.Layer, line.Width, Endpoints(line.Start, line.End)),
            line => line.Start == line.End) : [];
        var tracks = graphics ? [] : Redundant(Board.Tracks.Where(track => track.Mid == null && track.ArcVertices == null),
            track => (track.Layer, track.Net, track.Width, track.MaskOpening, track.MaskExpansion, Endpoints(track.Start, track.End)),
            track => track.Start == track.End);
        // Native vias can carry pad stacks, backdrill, and protection settings.
        var vias = graphics ? [] : Redundant(Board.Vias.Where(via => via.NativeDefinition == null),
            via => (via.At, via.Net, via.Size, via.Drill, via.LayerFrom, via.LayerTo, via.ViaKind,
                via.FrontTented, via.BackTented, via.HoleTreatment), _ => false);
        if (lines.Length + tracks.Length + vias.Length == 0)
        {
            MessageBox.Show(this, "정리할 중복 항목이나 길이가 0인 항목이 없습니다.", title);
            return;
        }
        string preview = graphics ? $"중복 또는 길이가 0인 그래픽 선 {lines.Length}개" :
            $"중복 또는 길이가 0인 배선 {tracks.Length}개, 중복 비아 {vias.Length}개";
        if (MessageBox.Show(this, $"{preview}를 삭제하시겠습니까?", title,
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        ClearSelection();
        Board.GLines.RemoveAll(lines.ToHashSet().Contains);
        Board.Tracks.RemoveAll(tracks.ToHashSet().Contains);
        Board.Vias.RemoveAll(vias.ToHashSet().Contains);
        if (tracks.Length + vias.Length > 0)
            foreach (var zone in Board.Zones.Where(zone => zone.IsCopperZone)) zone.InvalidateFill();
        RecordEdit();

        static T[] Redundant<T, TKey>(IEnumerable<T> items, Func<T, TKey> key, Predicate<T> empty) where T : PcbItem =>
            items.GroupBy(key).SelectMany(group => group.OrderByDescending(item => item.Locked)
                .Where((item, index) => !item.Locked && (index > 0 || empty(item)))).ToArray();

        static (PcbPoint, PcbPoint) Endpoints(PcbPoint a, PcbPoint b) =>
            a.X < b.X || (a.X == b.X && a.Y <= b.Y) ? (a, b) : (b, a);
    }

    internal void ReannotateFootprints()
    {
        const string title = "지리적 재주석";
        var rows = Board.Footprints.Select(fp => (Footprint: fp, Match: Regex.Match(fp.Reference, @"^([A-Za-z]+)\d+$")))
            .Where(item => !item.Footprint.Locked && item.Match.Success).ToArray();
        var eligible = rows.Select(item => item.Footprint).ToHashSet();
        var reserved = Board.Footprints.Where(fp => !eligible.Contains(fp)).Select(fp => fp.Reference)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changes = new Dictionary<PcbFootprint, string>();
        foreach (var group in rows.GroupBy(item => item.Match.Groups[1].Value.ToUpperInvariant()))
        {
            int number = 1;
            foreach (var (footprint, _) in group.OrderBy(item => item.Footprint.At.Y).ThenBy(item => item.Footprint.At.X))
            {
                string candidate;
                do { candidate = group.Key + number++; } while (!reserved.Add(candidate));
                if (footprint.Reference != candidate) changes.Add(footprint, candidate);
            }
        }
        if (changes.Count == 0)
        {
            MessageBox.Show(this, "위치 순서에 따라 바꿀 참조가 없습니다.", title);
            return;
        }
        string preview = string.Join(Environment.NewLine, changes.Take(10).Select(change => $"{change.Key.Reference} → {change.Value}"));
        if (MessageBox.Show(this, $"위에서 아래, 왼쪽에서 오른쪽 순서로 참조 {changes.Count}개를 바꿉니다.\n\n{preview}",
            title, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        foreach (var (footprint, reference) in changes) footprint.Reference = reference;
        RecordEdit();
        NotifySelection();
    }

    internal void MigrateModelPaths(string variable, string directory)
    {
        const string title = "3D 모델 경로 마이그레이션";
        var changes = Board.Footprints.Where(fp => !fp.Locked)
            .Select(fp => (Footprint: fp, Definition: PcbFileIo.MigrateFootprintModelPaths(fp, variable, directory)))
            .Where(change => change.Definition != null).ToArray();
        if (changes.Length == 0)
        {
            MessageBox.Show(this, "설치된 라이브러리에서 대체할 수 있는 이전 3D 모델 경로가 없습니다.", title);
            return;
        }
        if (MessageBox.Show(this, $"풋프린트 {changes.Length}개의 이전 3D 모델 경로를 변경하시겠습니까?",
            title, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        foreach (var (footprint, definition) in changes) footprint.NativeDefinition = definition;
        RecordEdit();
    }
}
