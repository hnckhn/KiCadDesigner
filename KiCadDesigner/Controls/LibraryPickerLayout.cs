namespace KiCadDesigner.Controls;

internal static class LibraryPickerLayout
{
    internal static SplitContainer Create(TreeView libraries, ListView items, Panel preview, out TextBox details)
    {
        var catalog = new ThemedSplitContainer
        {
            AccessibleName = "라이브러리와 항목 목록 크기 조절",
            Dock = DockStyle.Fill, Size = new Size(350, 230), SplitterWidth = 3, SplitterDistance = 104,
            Panel1MinSize = 48, Panel2MinSize = 56, BackColor = Theme.BorderDefault
        };
        catalog.Panel1.Padding = new Padding(1);
        catalog.Panel1.BackColor = Theme.BorderSubtle;
        catalog.Panel1.Controls.Add(libraries);
        catalog.Panel2.Controls.Add(items);
        libraries.AccessibleName = "라이브러리";
        items.AccessibleName = "라이브러리 항목 및 설명";
        items.HideSelection = false;
        items.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        items.Columns.Add("설명", 130);
        items.Resize += (_, _) => SizeColumns();
        SizeColumns();

        preview.Dock = DockStyle.Fill;
        preview.AccessibleName = "형태 미리보기";
        preview.Resize += (_, _) => preview.Invalidate();
        details = new TextBox
        {
            AccessibleName = "선택한 라이브러리 항목 정보", Dock = DockStyle.Bottom,
            Height = 72, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.BgTertiary, ForeColor = Theme.TextPrimary, Font = Theme.FontSmall
        };
        var info = details;
        var layout = new ThemedSplitContainer
        {
            AccessibleName = "목록과 형태 미리보기 크기 조절", Orientation = Orientation.Horizontal,
            Dock = DockStyle.Fill, Size = new Size(350, 540), SplitterWidth = 3, SplitterDistance = 200,
            Panel1MinSize = 40, Panel2MinSize = 48, BackColor = Theme.BorderDefault
        };
        layout.Panel1.Controls.Add(catalog);
        layout.Panel2.Controls.Add(preview);
        layout.Panel2.Controls.Add(info);
        layout.Panel2.Resize += (_, _) => ResizeDetails();
        ResizeDetails();
        return layout;

        void ResizeDetails()
        {
            // Reserve most of the pane for the drawing even in a short floating window.
            int height = Math.Min(84, layout.Panel2.ClientSize.Height / 4);
            info.Visible = height >= 23;
            info.Height = Math.Max(23, height);
        }

        void SizeColumns()
        {
            int width = Math.Max(85, items.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
            items.Columns[0].Width = width * 3 / 5;
            items.Columns[1].Width = width - items.Columns[0].Width;
        }
    }

    internal static void DrawGrid(Graphics graphics, Size size)
    {
        using var ink = new SolidBrush(Theme.BorderDefault);
        const int step = 14;
        var clip = graphics.ClipBounds;
        for (int y = size.Height / 2 % step; y < Math.Min(size.Height, clip.Bottom); y += step)
            for (int x = size.Width / 2 % step; x < Math.Min(size.Width, clip.Right); x += step)
                if (x >= clip.Left && y >= clip.Top) graphics.FillRectangle(ink, x, y, 1, 1);
    }
}
