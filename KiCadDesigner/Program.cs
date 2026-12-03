using System;
using System.Windows.Forms;

namespace KiCadDesigner
{
    internal static class Program
    {
        /// <summary>
        /// 애플리케이션의 주 진입점입니다.
        /// </summary>
        [STAThread]
        static void Main()
        {
            // 고DPI 지원 설정
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Theme.LoadPreference();
            Theme.SetNativeColorMode();
            ApplicationConfiguration.Initialize();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            using var splash = new StartupSplash();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            splash.Show();
            splash.Update();
            using var main = new MainForm { WindowState = FormWindowState.Maximized };
            using var dismiss = new System.Windows.Forms.Timer { Interval = Math.Max(1, 1600 - (int)elapsed.ElapsedMilliseconds) };
            dismiss.Tick += (_, _) => { dismiss.Stop(); splash.Close(); };
            main.Shown += (_, _) => dismiss.Start();
            Application.Run(main);
        }
    }
}
