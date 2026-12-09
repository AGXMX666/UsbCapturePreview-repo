using System;
using System.IO;

namespace UsbCapturePreview
{
    internal static class Log
    {
        private static readonly object Sync = new object();
        private static readonly string Path = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UsbCapturePreview", "capture.log");

        public static void Write(string message)
        {
            try
            {
                lock (Sync)
                {
                    var dir = System.IO.Path.GetDirectoryName(Path);
                    if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                    File.AppendAllText(Path, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message + Environment.NewLine);
                }
            }
            catch
            {
            }
        }
    }
}
