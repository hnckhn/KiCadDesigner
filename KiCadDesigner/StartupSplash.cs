using System.Drawing.Drawing2D;

namespace KiCadDesigner;

internal sealed class StartupSplash : Form
{
    internal static string Version => typeof(StartupSplash).Assembly.GetName().Version?.ToString(3) ?? Application.ProductVersion;

    internal StartupSplash(bool about = false)
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = about ? new Size(660, 360) : new Size(990, 540);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = about ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        TopMost = !about;
        DoubleBuffered = true;
        Text = "KiCadDesigner";
        AccessibleName = about ? "KiCadDesigner 정보" : "KiCadDesigner 시작 화면";
        if (about)
        {
            var close = new Button
            {
                Text = "닫기", Location = new Point(529, 301), Size = new Size(91, 34),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right, DialogResult = DialogResult.OK,
                FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(29, 63, 73), ForeColor = Color.White,
                Font = Theme.FontNormal
            };
            close.FlatAppearance.BorderColor = Color.FromArgb(112, 216, 196);
            Controls.Add(close);
            AcceptButton = CancelButton = close;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.ScaleTransform(ClientSize.Width / 580f, ClientSize.Height / 316f);
        var bounds = new Rectangle(0, 0, 580, 316);
        using var background = new LinearGradientBrush(bounds, Color.FromArgb(12, 23, 37),
            Color.FromArgb(19, 51, 65), 30f);
        g.FillRectangle(background, bounds);

        using var dots = new SolidBrush(Color.FromArgb(43, 98, 120));
        for (int x = 368; x < 570; x += 14)
        for (int y = 20; y < 284; y += 14)
            g.FillEllipse(dots, x, y, 2, 2);
        using var trace = new Pen(Color.FromArgb(53, 135, 142), 2f) { LineJoin = LineJoin.Round };
        using var pad = new SolidBrush(Color.FromArgb(112, 216, 196));
        for (int i = 0; i < 5; i++)
        {
            int y = 47 + i * 43;
            Point[] route = [new(580, y), new(530, y), new(506, y + 24), new(456 - i * 8, y + 24)];
            g.DrawLines(trace, route);
            g.FillEllipse(pad, route[^1].X - 4, route[^1].Y - 4, 8, 8);
        }
        g.FillRectangle(pad, 0, 0, 5, 316);
        using var titleFont = new Font("Segoe UI", 36f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var bodyFont = new Font("Malgun Gothic", 17f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var detailFont = new Font("Malgun Gothic", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var noteFont = new Font("Malgun Gothic", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var white = new SolidBrush(Color.FromArgb(241, 249, 252));
        using var muted = new SolidBrush(Color.FromArgb(172, 202, 215));
        g.DrawString(Version, detailFont, pad, 35, 41);
        g.DrawString("KiCadDesigner", titleFont, white, 32, 75);
        g.DrawString("회로도 및 PCB 설계", bodyFont, muted, 35, 131);
        g.DrawString("KiCad를 참고하여 제작", detailFont, white, 35, 195);
        g.DrawString("제작자 H.N Kim  ·  2026-11-28", detailFont, muted, 35, 223);
        g.DrawString("사용하기 전에 반드시 KiCad를 설치해 주세요.", noteFont, muted, 35, 275);
    }
}
