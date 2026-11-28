using System.Drawing;
using System.Windows.Forms;

namespace KiCadDesigner.Controls
{
    /// <summary>
    /// 다크 테마 메뉴 렌더러
    /// </summary>
    public class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (SystemInformation.HighContrast)
            {
                base.OnRenderButtonBackground(e);
                return;
            }
            bool selected = e.Item.Pressed || e.Item is ToolStripButton { Checked: true };
            using var brush = new SolidBrush(selected ? Theme.BgSelected :
                e.Item.Selected ? Theme.BgHover : (e.ToolStrip?.BackColor ?? Theme.BgSecondary));
            e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            using var br = new SolidBrush(e.Item.Selected ? Theme.BgHover : e.ToolStrip is ToolStripDropDown ? Theme.BgSecondary : (e.ToolStrip?.BackColor ?? Theme.BgSecondary));
            e.Graphics.FillRectangle(br, new Rectangle(Point.Empty, e.Item.Size));
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var br = new SolidBrush(e.ToolStrip is ToolStripDropDown ? Theme.BgSecondary : (e.ToolStrip?.BackColor ?? Theme.BgSecondary));
            e.Graphics.FillRectangle(br, e.AffectedBounds);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(Theme.BorderDefault);
            if (e.Vertical)
                e.Graphics.DrawLine(pen, e.Item.Width / 2, 3, e.Item.Width / 2, e.Item.Height - 3);
            else
                e.Graphics.DrawLine(pen, 4, e.Item.Height / 2, e.Item.Width - 4, e.Item.Height / 2);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.TextPrimary : Theme.TextDisabled;
            base.OnRenderItemText(e);
        }
    }

    public class DarkColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder                        => Theme.BorderSubtle;
        public override Color MenuItemBorder                   => Color.Transparent;
        public override Color MenuItemSelected                 => Theme.BgHover;
        public override Color MenuItemSelectedGradientBegin   => Theme.BgHover;
        public override Color MenuItemSelectedGradientEnd     => Theme.BgHover;
        public override Color MenuItemPressedGradientBegin    => Theme.BgTertiary;
        public override Color MenuItemPressedGradientEnd      => Theme.BgTertiary;
        public override Color ToolStripDropDownBackground     => Theme.BgSecondary;
        public override Color ImageMarginGradientBegin        => Theme.BgSecondary;
        public override Color ImageMarginGradientMiddle       => Theme.BgSecondary;
        public override Color ImageMarginGradientEnd          => Theme.BgSecondary;
        public override Color SeparatorDark                   => Theme.BorderSubtle;
        public override Color SeparatorLight                  => Theme.BorderSubtle;
    }
}
