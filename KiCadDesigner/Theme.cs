using System.Drawing;

namespace KiCadDesigner
{
    /// <summary>
    /// 편집기 테마 색상 및 폰트 정의
    /// </summary>
    public static class Theme
    {
        public static bool IsLight { get; private set; }
        private static string PreferencePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GreenEnco", "KiCadDesigner", "theme.txt");

        public static void LoadPreference()
        {
            try { IsLight = File.Exists(PreferencePath) && File.ReadAllText(PreferencePath) == "light"; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        internal static void SetNativeColorMode()
        {
            Application.SetColorMode(IsLight ? SystemColorMode.Classic : SystemColorMode.Dark);
            if (SystemInformation.HighContrast)
                ToolStripManager.RenderMode = ToolStripManagerRenderMode.Professional;
            else
                ToolStripManager.Renderer = new Controls.DarkMenuRenderer();
        }

        private static Color[] Palette() => [BgPrimary, BgSecondary, BgTertiary, BgHover, BgSelected, BgCanvas, BorderSubtle, BorderDefault, BorderStrong, TextPrimary, TextSecondary, TextMuted, TextDisabled, AccentPrimary, AccentHover, AccentMuted];

        public static void Apply(Form form, bool light)
        {
            if (light == IsLight) return;
            var previous = Palette();
            IsLight = light;
            var current = Palette();
            Color Replace(Color color)
            {
                int index = Array.IndexOf(previous, color);
                return index >= 0 ? current[index] : color;
            }

            void ApplyItems(ToolStripItemCollection items)
            {
                foreach (ToolStripItem item in items)
                {
                    item.BackColor = Replace(item.BackColor);
                    item.ForeColor = Replace(item.ForeColor);
                    if (item is ToolStripDropDownItem menu) ApplyItems(menu.DropDownItems);
                }
            }

            void ApplyControl(Control control)
            {
                control.BackColor = Replace(control.BackColor);
                control.ForeColor = Replace(control.ForeColor);
                if (control is ButtonBase button)
                {
                    button.FlatAppearance.BorderColor = Replace(button.FlatAppearance.BorderColor);
                    ThemedDialog.ApplyButtonBorder(button);
                }
                if (control is TreeView tree) tree.LineColor = Replace(tree.LineColor);
                if (control is PropertyGrid grid)
                {
                    grid.ViewBackColor = Replace(grid.ViewBackColor);
                    grid.ViewForeColor = Replace(grid.ViewForeColor);
                    grid.LineColor = Replace(grid.LineColor);
                    grid.CategoryForeColor = Replace(grid.CategoryForeColor);
                    grid.CategorySplitterColor = Replace(grid.CategorySplitterColor);
                }
                if (control is DataGridView data)
                {
                    data.BackgroundColor = Replace(data.BackgroundColor);
                    data.GridColor = Replace(data.GridColor);
                    foreach (var style in new[] { data.DefaultCellStyle, data.RowsDefaultCellStyle,
                        data.AlternatingRowsDefaultCellStyle, data.ColumnHeadersDefaultCellStyle, data.RowHeadersDefaultCellStyle })
                    {
                        style.BackColor = Replace(style.BackColor);
                        style.ForeColor = Replace(style.ForeColor);
                        style.SelectionBackColor = Replace(style.SelectionBackColor);
                        style.SelectionForeColor = Replace(style.SelectionForeColor);
                    }
                }
                if (control is ToolStrip strip) ApplyItems(strip.Items);
                foreach (Control child in control.Controls) ApplyControl(child);
                control.Invalidate();
            }

            ApplyControl(form);
            foreach (Form owned in form.OwnedForms) ApplyControl(owned);
            SetNativeColorMode();
            Controls.ThemedScrollBar.RefreshFrame(form);
            foreach (Form owned in form.OwnedForms) Controls.ThemedScrollBar.RefreshFrame(owned);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath)!);
                File.WriteAllText(PreferencePath, light ? "light" : "dark");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        // === Background Colors ===
        public static Color BgPrimary => IsLight ? Color.FromArgb(249, 250, 252) : Color.FromArgb(58, 66, 80);
        public static Color BgSecondary => IsLight ? Color.FromArgb(238, 242, 247) : Color.FromArgb(48, 55, 67);
        public static Color BgTertiary => IsLight ? Color.FromArgb(230, 235, 242) : Color.FromArgb(57, 65, 79);
        public static Color BgHover => IsLight ? Color.FromArgb(220, 230, 239) : Color.FromArgb(69, 80, 97);
        public static Color BgSelected => IsLight ? Color.FromArgb(204, 223, 232) : Color.FromArgb(77, 89, 107);
        public static Color BgCanvas => Color.FromArgb(223, 230, 237);

        // === Border Colors ===
        public static Color BorderSubtle => IsLight ? Color.FromArgb(204, 213, 222) : Color.FromArgb(51, 59, 72);
        public static Color BorderDefault => IsLight ? Color.FromArgb(166, 179, 194) : Color.FromArgb(81, 93, 111);
        public static Color BorderStrong => IsLight ? Color.FromArgb(125, 140, 155) : Color.FromArgb(107, 121, 142);

        // === Text Colors ===
        public static Color TextPrimary => IsLight ? Color.FromArgb(25, 34, 45) : Color.FromArgb(231, 235, 241);
        public static Color TextSecondary => IsLight ? Color.FromArgb(61, 76, 92) : Color.FromArgb(197, 205, 216);
        public static Color TextMuted => IsLight ? Color.FromArgb(79, 96, 113) : Color.FromArgb(169, 178, 191);
        public static Color TextDisabled => IsLight ? Color.FromArgb(112, 124, 137) : Color.FromArgb(143, 154, 170);

        // === Accent Colors ===
        public static Color AccentPrimary => IsLight ? Color.FromArgb(17, 105, 101) : Color.FromArgb(82, 168, 246);
        public static Color AccentHover => IsLight ? Color.FromArgb(16, 84, 82) : Color.FromArgb(134, 197, 255);
        public static Color AccentMuted => IsLight ? Color.FromArgb(190, 224, 218) : Color.FromArgb(49, 76, 106);

        // === Status Colors ===
        public static readonly Color StatusSuccess = Color.FromArgb(72, 185, 120);
        public static readonly Color StatusWarning = Color.FromArgb(240, 180, 60);
        public static readonly Color StatusError   = Color.FromArgb(220, 80, 80);
        public static readonly Color StatusInfo    = Color.FromArgb(80, 160, 220);

        // === PCB Layer Colors ===
        public static readonly Color LayerFCu      = Color.FromArgb(180, 70, 70);
        public static readonly Color LayerBCu      = Color.FromArgb(70, 100, 180);
        public static readonly Color LayerFSilk    = Color.FromArgb(240, 240, 240);
        public static readonly Color LayerBSilk    = Color.FromArgb(100, 220, 220);
        public static readonly Color LayerEdgeCuts = Color.FromArgb(220, 180, 50);
        public static readonly Color LayerVias     = Color.FromArgb(140, 200, 100);
        public static readonly Color GridColor     = Color.FromArgb(40, 42, 50);

        // === Fonts ===
        public static readonly Font FontSmall   = new Font("Segoe UI", 8f);
        public static readonly Font FontNormal  = new Font("Segoe UI", 9f);
        public static readonly Font FontMedium  = new Font("Segoe UI", 10f);
        public static readonly Font FontBold    = new Font("Segoe UI", 9f, FontStyle.Bold);
        public static readonly Font FontHeader  = new Font("Segoe UI", 11f, FontStyle.Bold);
        public static readonly Font FontMono    = new Font("Consolas", 9f);
        public static readonly Font FontTree    = new Font("Segoe UI", 9f);

        // === Layout ===
        public const int SidebarWidth    = 240;
        public const int RightPanelWidth = 294;
        public const int StatusBarHeight = 24;
        public const int ToolbarHeight   = 42;
        public const int TabHeight       = 34;
        public const int TreeItemHeight  = 26;
    }
}

