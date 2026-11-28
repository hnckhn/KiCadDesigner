using System.Globalization;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed partial class LibraryEditor
{
    private bool _updatingZoomBox;
    private const string FitZoom = "화면 맞춤";
    private static readonly float[] CommonZoom = [0.25f, 0.5f, 1f, 2f, 4f, 8f, 16f];
    private static string ZoomText(float ratio) => "줌 " + ratio.ToString("0.00", CultureInfo.InvariantCulture);

    private void ConfigureFootprintToolbar()
    {
        _gridSize.ComboBox.FormattingEnabled = true;
        _gridSize.ComboBox.Format += (_, e) =>
        {
            if (e.ListItem is float step)
                e.Value = FormattableString.Invariant($"{step:0.0000} mm ({step / 0.0254f:0.00} mils)");
        };
        _layer.ComboBox.DrawMode = DrawMode.OwnerDrawFixed;
        _layer.ComboBox.DrawItem += (_, e) =>
        {
            e.DrawBackground();
            if (e.Index < 0 || _layer.Items[e.Index] is not string name) return;
            int swatch = Math.Max(8, e.Bounds.Height / 2);
            var box = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + (e.Bounds.Height - swatch) / 2, swatch, swatch);
            using var fill = new SolidBrush(_footprintAppearance.BaseColor(PcbFileIo.ParseLayer(name)));
            e.Graphics.FillRectangle(fill, box);
            e.Graphics.DrawRectangle(SystemPens.ControlDarkDark, box);
            var text = Rectangle.FromLTRB(box.Right + 6, e.Bounds.Top, e.Bounds.Right - 2, e.Bounds.Bottom);
            TextRenderer.DrawText(e.Graphics, LayerCaption(name), e.Font, text, e.ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            e.DrawFocusRectangle();
        };
        _layer.ToolTipText = "활성 레이어";
        FootprintAppearanceChanged += () => _layer.ComboBox.Invalidate();
        _zoomBox.ToolTipText = "확대 배율";
        _zoomBox.SelectedIndexChanged += (_, _) =>
        {
            if (_updatingZoomBox) return;
            if (_zoomBox.SelectedItem as string == FitZoom) _canvas.Fit();
            else if (_zoomBox.SelectedItem is string text && text.StartsWith("줌 ", StringComparison.Ordinal) &&
                float.TryParse(text.AsSpan(2), NumberStyles.Float, CultureInfo.InvariantCulture, out float ratio))
                _canvas.Zoom(ratio / _canvas.ZoomRatio, _canvas.Center);
        };
        _toolbar.Items.AddRange([_gridSize, _zoomBox, _layer, _padType]);
        RefreshFootprintZoom();
    }

    private static string LayerCaption(string name) => name switch
    {
        "F.SilkS" => "F.Silkscreen",
        "B.SilkS" => "B.Silkscreen",
        "F.Adhes" => "F.Adhesive",
        "B.Adhes" => "B.Adhesive",
        "F.CrtYd" => "F.Courtyard",
        "B.CrtYd" => "B.Courtyard",
        "Dwgs.User" => "User.Drawings",
        "Cmts.User" => "User.Comments",
        "Eco1.User" => "User.Eco1",
        "Eco2.User" => "User.Eco2",
        _ => name
    };

    private void RefreshFootprintZoom()
    {
        if (!_footprint) return;
        string current = ZoomText(_canvas.ZoomRatio);
        if (Equals(_zoomBox.SelectedItem, current)) return;
        _updatingZoomBox = true;
        try
        {
            _zoomBox.Items.Clear();
            _zoomBox.Items.Add(FitZoom);
            _zoomBox.Items.AddRange(CommonZoom.Select(ZoomText).Append(current).Distinct().ToArray());
            _zoomBox.SelectedItem = current;
        }
        finally { _updatingZoomBox = false; }
    }

    private void SizeFootprintToolbar()
    {
        if (!_footprint || _toolbar.Parent == null) return;
        int Scale(int size) => (int)Math.Round(size * _icons.DeviceDpi / 96f);
        int TextWidth(string text) => TextRenderer.MeasureText(text, _toolbar.Font).Width;
        void SizeCombo(ToolStripComboBox box, int minimum, int extra, IEnumerable<string> labels)
        {
            int width = Math.Max(Scale(minimum), labels.Select(TextWidth).DefaultIfEmpty().Max() + Scale(extra));
            box.Width = width;
            box.DropDownWidth = width;
        }
        SizeCombo(_gridSize, 173, 30, _gridSize.Items.OfType<float>()
            .Select(step => FormattableString.Invariant($"{step:0.0000} mm ({step / 0.0254f:0.00} mils)")));
        SizeCombo(_zoomBox, 83, 29, [FitZoom, "줌 20.31"]);
        SizeCombo(_layer, 150, 50, _layer.Items.OfType<string>().Select(LayerCaption));
        SizeCombo(_padType, 100, 28, _padType.Items.OfType<string>());
        _docName.ToolTipText = _docName.Text;
        int preferred = new ToolStripItem[] { _gridSize, _zoomBox, _layer, _padType, _docName }
            .Sum(item => item.GetPreferredSize(Size.Empty).Width > item.Width && item is ToolStripLabel
                ? item.GetPreferredSize(Size.Empty).Width + item.Margin.Horizontal : item.Width + item.Margin.Horizontal);
        int available = _icons.ClientSize.Width - _icons.Padding.Horizontal - Scale(8);
        int height = Math.Max(Scale(29), _gridSize.GetPreferredSize(Size.Empty).Height + Scale(3));
        var size = new Size(Math.Min(preferred + Scale(8), Math.Max(Scale(120), available)), height);
        if (_toolbar.Size != size) _toolbar.Size = size;
    }
}
