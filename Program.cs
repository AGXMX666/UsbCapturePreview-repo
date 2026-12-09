using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace UsbCapturePreview
{
    internal static class Program
    {
        public static bool DemoMode { get; private set; }
        public static bool PerfMode { get; private set; }
        public static bool FastPaint { get; private set; }
        public static int SimulateLostSeconds { get; private set; }

        [STAThread]
        private static void Main(string[] args)
        {
            if (args != null && args.Length > 0 && (args[0] == "--selftest" || args[0] == "/selftest"))
            {
                SelfTest.Run(args);
                return;
            }

            DemoMode = args != null && args.Any(a => string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase));
            PerfMode = args != null && args.Any(a => string.Equals(a, "--perf", StringComparison.OrdinalIgnoreCase));
            FastPaint = args != null && args.Any(a => string.Equals(a, "--paint-fast", StringComparison.OrdinalIgnoreCase));

            int lostIndex = args == null ? -1 : Array.FindIndex(args, a => string.Equals(a, "--sim-lost", StringComparison.OrdinalIgnoreCase));
            if (lostIndex >= 0 && lostIndex + 1 < args.Length && int.TryParse(args[lostIndex + 1], out int seconds))
                SimulateLostSeconds = Math.Max(1, seconds);

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            using (var screen = Graphics.FromHwnd(IntPtr.Zero))
                UI.Theme.ApplyScale(screen.DpiX / 96f);

            try
            {
                Application.Run(new UI.MainForm());
            }
            catch (Exception ex)
            {
                try
                {
                    var log = Path.Combine(AppContext.BaseDirectory, "error.log");
                    File.AppendAllText(log, DateTime.Now + " " + ex + Environment.NewLine);
                }
                catch { }
                MessageBox.Show(ex.Message, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
