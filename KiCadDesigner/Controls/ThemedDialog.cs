namespace KiCadDesigner;

public class ThemedDialog : Form
{
    protected override void OnLoad(EventArgs e)
    {
        if (!Theme.IsLight && !SystemInformation.HighContrast) ApplyDarkSurface(this);
        AttachChrome(this);
        base.OnLoad(e);
    }

    internal static void ApplyDarkSurface(Control control)
    {
        if (control.BackColor.IsSystemColor) control.BackColor = control is TextBoxBase or ListControl or TreeView or ListView
            ? Theme.BgPrimary : Theme.BgSecondary;
        if (control.ForeColor.IsSystemColor) control.ForeColor = Theme.TextPrimary;

        switch (control)
        {
            case SplitContainer split:
                split.BackColor = Theme.BorderSubtle;
                split.BorderStyle = BorderStyle.None;
                split.Panel1.BackColor = Theme.BgSecondary;
                split.Panel2.BackColor = Theme.BgSecondary;
                break;
            case Splitter splitter:
                splitter.BackColor = Theme.BorderSubtle;
                splitter.BorderStyle = BorderStyle.None;
                break;
            case DataGridView grid:
                grid.BackgroundColor = Theme.BgPrimary;
                grid.GridColor = Theme.BorderDefault;
                grid.EnableHeadersVisualStyles = false;
                StyleGridCells(grid.DefaultCellStyle, Theme.BgPrimary);
                StyleGridCells(grid.RowsDefaultCellStyle, Theme.BgPrimary);
                StyleGridCells(grid.AlternatingRowsDefaultCellStyle, Theme.BgPrimary);
                StyleGridCells(grid.ColumnHeadersDefaultCellStyle, Theme.BgSecondary);
                StyleGridCells(grid.RowHeadersDefaultCellStyle, Theme.BgSecondary);
                break;
            case PropertyGrid properties:
                properties.ViewBackColor = Theme.BgPrimary;
                properties.ViewForeColor = Theme.TextPrimary;
                properties.CategoryForeColor = Theme.TextPrimary;
                properties.CategorySplitterColor = Theme.BgSecondary;
                properties.LineColor = Theme.BorderSubtle;
                break;
        }

        foreach (Control child in control.Controls) ApplyDarkSurface(child);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> ChromeAttached = new();

    internal static void AttachChrome(Control control)
    {
        if (ChromeAttached.TryGetValue(control, out _)) return;
        ChromeAttached.Add(control, new object());
        if (control is ButtonBase button) ApplyButtonBorder(button);
        KiCadDesigner.Controls.ThemedScrollBar.Attach(control);
        foreach (Control child in control.Controls) AttachChrome(child);
        control.ControlAdded += (_, e) => { if (e.Control is { } child) AttachChrome(child); };
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ButtonBase, ButtonFrame> ButtonFrames = new();
    private sealed record ButtonFrame(FlatStyle Style, Color Border, int BorderSize);

    internal static void ApplyButtonBorder(ButtonBase button)
    {
        if (SystemInformation.HighContrast)
        {
            if (ButtonFrames.TryGetValue(button, out var original))
            {
                button.FlatStyle = original.Style;
                button.FlatAppearance.BorderColor = original.Border;
                button.FlatAppearance.BorderSize = original.BorderSize;
                ButtonFrames.Remove(button);
            }
            return;
        }

        if (button is not Button &&
            button is not CheckBox { Appearance: Appearance.Button } &&
            button is not RadioButton { Appearance: Appearance.Button }) return;
        if (ButtonFrames.TryGetValue(button, out _)) return;
        ButtonFrames.Add(button, new ButtonFrame(button.FlatStyle, button.FlatAppearance.BorderColor,
            button.FlatAppearance.BorderSize));
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
    }

    private static void StyleGridCells(DataGridViewCellStyle style, Color background)
    {
        if (style.BackColor.IsEmpty || style.BackColor.IsSystemColor) style.BackColor = background;
        if (style.ForeColor.IsEmpty || style.ForeColor.IsSystemColor) style.ForeColor = Theme.TextPrimary;
        style.SelectionBackColor = Theme.BgSelected;
        style.SelectionForeColor = Theme.TextPrimary;
    }
}
