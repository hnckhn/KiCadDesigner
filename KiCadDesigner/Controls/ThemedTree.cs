namespace KiCadDesigner.Controls;

internal static class ThemedTree
{
    internal static Color SelectionBackground => Theme.IsLight ? SystemColors.Highlight : Theme.BgSelected;
    internal static Color SelectionForeground => Theme.IsLight ? SystemColors.HighlightText : Theme.TextPrimary;

    internal static void Style(TreeView tree)
    {
        tree.BorderStyle = BorderStyle.None;
        tree.HideSelection = false;
        tree.LineColor = Theme.BorderDefault;
        tree.DrawMode = TreeViewDrawMode.OwnerDrawText;
        tree.DrawNode += (_, e) =>
        {
            if (e.Node is not { } node || e.Bounds.Width <= 0) return;
            if (Theme.IsLight)
            {
                e.DrawDefault = true;
                return;
            }

            bool selected = (e.State & TreeNodeStates.Selected) != 0;
            var background = selected ? SelectionBackground : tree.BackColor;
            var bounds = new Rectangle(e.Bounds.Left, e.Bounds.Top,
                Math.Max(0, tree.ClientSize.Width - e.Bounds.Left), e.Bounds.Height);
            using var fill = new SolidBrush(background);
            e.Graphics.FillRectangle(fill, bounds);
            TextRenderer.DrawText(e.Graphics, node.Text, node.NodeFont ?? tree.Font, bounds,
                selected ? SelectionForeground : node.ForeColor.IsEmpty ? tree.ForeColor : node.ForeColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        };
    }
}
