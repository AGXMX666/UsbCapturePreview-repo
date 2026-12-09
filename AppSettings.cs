using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UsbCapturePreview
{
    internal sealed class AppSettings
    {
        public string DeviceName { get; set; } = "";
        public int FormatMode { get; set; }              // 0 设备默认 / 1 自定义
        public string Resolution { get; set; } = "";
        public string FrameRate { get; set; } = "";
        public string PixelFormat { get; set; } = "任意";
        public int ColorSpace { get; set; }              // 0 默认 / 1 BT.601 / 2 BT.709
        public int ColorRange { get; set; }              // 0 默认 / 1 全部 / 2 有限
        public int BufferMode { get; set; }              // 0 禁用 / 1 自动 / 2 手动
        public int BufferMs { get; set; } = 80;
        public bool FlipVertical { get; set; }
        public bool LowLatencyPaint { get; set; }
        public bool ApplyRotation { get; set; } = true;
        public bool PreferHardware { get; set; } = true;
        public int AudioMode { get; set; }               // 0 禁用 / 1 采集音频 / 2 只采集音频
        public bool MonitorAudio { get; set; } = true;   // 播放采集到的声音
        public bool UseCustomAudio { get; set; }
        public string AudioDevice { get; set; } = "";
        public bool DisableWhenHidden { get; set; }

        public int WindowX { get; set; } = int.MinValue;
        public int WindowY { get; set; } = int.MinValue;
        public int WindowWidth { get; set; } = 1240;
        public int WindowHeight { get; set; } = 812;
        public bool WindowMaximized { get; set; }

        private static string FilePath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "UsbCapturePreview", "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var json = File.ReadAllText(FilePath);
                    var s = JsonSerializer.Deserialize<AppSettings>(json, Options);
                    if (s != null) return s;
                }
            }
            catch
            {
                // 配置损坏时用默认值，不阻塞启动
            }
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                var dir = Path.GetDirectoryName(FilePath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
            }
            catch
            {
            }
        }

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        };
    }
}
