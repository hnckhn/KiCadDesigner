using KiCadDesigner.Controls;

namespace KiCadDesigner;

public partial class MainForm
{
    private void ToggleProjectPane() =>
        _projectTool.SetPosition(_projectTool.Position == ToolPosition.Hidden ? ToolPosition.Left : ToolPosition.Hidden);

    private void InstallProjectTreeIcons()
    {
        var icons = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(20, 20) };
        var sources = new List<Bitmap>();
        foreach (var key in new[] { "project", "folder", "pcb", "pcb-dirty", "schematic", "schematic-dirty" })
        {
            var image = ProjectIcon(key);
            sources.Add(image);
            icons.Images.Add(key, image);
        }
        AppTreeView.ImageList = icons;
        Disposed += (_, _) =>
        {
            icons.Dispose();
            foreach (var image in sources) image.Dispose();
        };
    }

    private static Bitmap ProjectIcon(string key)
    {
        var image = new Bitmap(20, 20);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var gold = new SolidBrush(Color.FromArgb(214, 171, 83));
        using var paper = new SolidBrush(Color.FromArgb(222, 233, 243));
        using var copper = new SolidBrush(Color.FromArgb(48, 155, 119));
        using var blue = new Pen(Color.FromArgb(52, 115, 170), 1.4f);
        if (key is "folder" or "project")
        {
            g.FillPolygon(gold, [new(1, 4), new(8, 4), new(10, 7), new(19, 7), new(18, 17), new(1, 17)]);
            if (key == "project")
            {
                g.FillRectangle(paper, 7, 7, 11, 12);
                for (int y = 10; y < 18; y += 3) g.DrawLine(blue, 9, y, 16, y);
            }
        }
        else if (key.StartsWith("pcb", StringComparison.Ordinal))
        {
            g.FillRectangle(copper, 2, 3, 16, 14);
            g.FillRectangle(paper, 7, 7, 7, 6);
            for (int y = 6; y <= 14; y += 4)
            {
                g.FillRectangle(gold, 3, y, 3, 2);
                g.FillRectangle(gold, 15, y, 2, 2);
            }
        }
        else
        {
            g.FillPolygon(paper, [new(3, 2), new(13, 2), new(17, 6), new(17, 18), new(3, 18)]);
            g.DrawLines(blue, [new(5, 13), new(8, 13), new(8, 8), new(14, 8), new(14, 12)]);
            g.DrawEllipse(blue, 12, 12, 3, 3);
        }
        if (key.EndsWith("-dirty", StringComparison.Ordinal))
        {
            using var dot = new SolidBrush(Color.OrangeRed);
            g.FillEllipse(dot, 13, 13, 7, 7);
        }
        return image;
    }
}
