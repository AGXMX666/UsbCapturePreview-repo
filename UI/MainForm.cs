using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using UsbCapturePreview.Audio;
using UsbCapturePreview.DirectShow;
using UsbCapturePreview.Media;

namespace UsbCapturePreview.UI
{
    internal sealed class MainForm : Form
    {
        private readonly AppSettings _settings;
        private readonly SettingsPanel _panel;
        private readonly VideoSurface _surface;
        private readonly StatusBar _statusBar;
        private readonly Panel _stage;
        private readonly CaptureHost _capture = new CaptureHost();
        private readonly AudioMonitor _audio = new AudioMonitor();
        private SyntheticSource _demo;
        private readonly Timer _restartTimer;
        private readonly Timer _uiTimer;

        private List<VideoDevice> _devices = new List<VideoDevice>();
        private List<FormatOption> _formats = new List<FormatOption>();
        private bool _active;
        private bool _starting;
        private bool _paused;      // 用户手动「取消激活」后，切设备不要自动开
        private int _perfTick;

        private readonly Timer _deviceChangeTimer;
        private readonly Timer _saveTimer;
        private string _captureDeviceName = string.Empty;
        private bool _wasDisconnected;
        private bool _audioLogged;
        private long _lastStartTick;
        private long _lastHealthCheck;

        private bool _fullscreen;
        private FormBorderStyle _prevBorder;
        private Rectangle _prevBounds;
        private FormWindowState _prevState;
        private bool _prevTopMost;
        private string _status = "就绪";
        private string _detail = string.Empty;
        private Color _statusDot = Theme.TextFaint;

        public MainForm()
        {
            _settings = AppSettings.Load();

            Text = "采集预览";
            BackColor = Theme.Window;
            ForeColor = Theme.Text;
            Font = Theme.BaseFont;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Theme.S(1240), Theme.S(812));
            MinimumSize = new Size(Theme.S(1000), Theme.S(660));
            DoubleBuffered = true;
            KeyPreview = true;

            if (_settings.WindowWidth > Theme.S(700) && _settings.WindowHeight > Theme.S(500))
                Size = new Size(_settings.WindowWidth, _settings.WindowHeight);

            _panel = new SettingsPanel { Width = Theme.S(356), Font = Theme.BaseFont };
            _statusBar = new StatusBar { Height = Theme.S(30) };
            _stage = new Panel { BackColor = Theme.Window, Padding = new Padding(Theme.S(14)) };
            _surface = new VideoSurface { Dock = DockStyle.Fill, FastPaint = Program.FastPaint };

            _stage.Controls.Add(_surface);
            Controls.Add(_stage);
            Controls.Add(_panel);
            Controls.Add(_statusBar);

            _restartTimer = new Timer { Interval = 160 };
            _restartTimer.Tick += (s, e) => { _restartTimer.Stop(); Restart(); };

            _uiTimer = new Timer { Interval = 40 };
            _uiTimer.Tick += (s, e) => UpdateUiTick();

            _deviceChangeTimer = new Timer { Interval = 600 };
            _deviceChangeTimer.Tick += (s, e) => { _deviceChangeTimer.Stop(); OnDeviceTopologyChanged(); };

            _saveTimer = new Timer { Interval = 500 };
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); SaveSettings(); };

            _capture.Frame += OnFrame;
            _panel.Changed += OnSettingChanged;
            _panel.ActiveClicked += (s, e) => ToggleActive();
            _panel.ConfigureVideoClicked += (s, e) => _capture.ConfigureVideo(Handle);
            _panel.ConfigureCrossbarClicked += (s, e) => _capture.ConfigureCrossbar(Handle);
            _surface.FpsUpdated += (s, e) => UpdateStatusDetail();
            _surface.FullscreenRequested += (s, e) => ToggleFullscreen();

            Log.Write("ctor done: back=" + BackColor.ToArgb().ToString("X8") + " client=" + ClientSize + " window=" + Theme.Window.ToArgb().ToString("X8"));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            DarkTitleBar.Apply(Handle);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ApplyWindowPlacement();
            LayoutChrome();

            _panel.LoadFrom(_settings);
            _panel.SetFormats(new List<FormatOption>(), _settings);

            LoadDevices();
            LoadAudioDevices();

            _uiTimer.Start();
            StartCapture();

            if (Program.SimulateLostSeconds > 0)
            {
                var sim = new Timer { Interval = Program.SimulateLostSeconds * 1000 };
                sim.Tick += (s, e) => { sim.Stop(); sim.Dispose(); HandleDeviceLost(); };
                sim.Start();
            }

            Log.Write("load done: client=" + ClientSize + " stage=" + _stage.Bounds + " surface=" + _surface.Bounds + " panel=" + _panel.Bounds);
        }

        private void ApplyWindowPlacement()
        {
            if (_settings.WindowX != int.MinValue && _settings.WindowY != int.MinValue)
            {
                var bounds = new Rectangle(_settings.WindowX, _settings.WindowY, _settings.WindowWidth, _settings.WindowHeight);
                var screen = Screen.AllScreens.FirstOrDefault(s => s.WorkingArea.IntersectsWith(bounds));
                if (screen != null) Bounds = bounds;
            }
            if (_settings.WindowMaximized) WindowState = FormWindowState.Maximized;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutChrome();

            if (WindowState == FormWindowState.Minimized && _panel != null && _panel.DisableWhenHidden && _active)
                StopCapture("已停止");
            else if (WindowState != FormWindowState.Minimized && _panel != null && _panel.DisableWhenHidden && !_active && _devices.Count > 0)
                StartCapture();
        }

        private void LayoutChrome()
        {
            if (_panel == null || _stage == null || _statusBar == null) return;
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;

            if (_fullscreen)
            {
                _stage.Padding = Padding.Empty;
                _stage.SetBounds(0, 0, ClientSize.Width, ClientSize.Height);
                return;
            }

            _stage.Padding = new Padding(Theme.S(14));
            int statusH = Theme.S(30);
            int panelW = Math.Min(Theme.S(356), Math.Max(Theme.S(280), ClientSize.Width / 3));
            _statusBar.SetBounds(0, ClientSize.Height - statusH, ClientSize.Width, statusH);
            _panel.SetBounds(ClientSize.Width - panelW, 0, panelW, ClientSize.Height - statusH);
            _stage.SetBounds(0, 0, ClientSize.Width - panelW, ClientSize.Height - statusH);
        }

        // ---------- 全屏 ----------

        private void ToggleFullscreen()
        {
            if (_fullscreen) ExitFullscreen();
            else EnterFullscreen();
        }

        private void EnterFullscreen()
        {
            if (_fullscreen) return;

            _prevBorder = FormBorderStyle;
            _prevBounds = Bounds;
            _prevState = WindowState;
            _prevTopMost = TopMost;

            _fullscreen = true;
            _panel.Visible = false;
            _statusBar.Visible = false;
            _surface.FullscreenMode = true;

            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            Bounds = Screen.FromControl(this).Bounds;
            TopMost = true;

            LayoutChrome();
            _surface.Focus();
            _surface.ShowFullscreenHint();
        }

        private void ExitFullscreen()
        {
            if (!_fullscreen) return;

            _fullscreen = false;
            _surface.FullscreenMode = false;
            TopMost = _prevTopMost;
            FormBorderStyle = _prevBorder;
            Bounds = _prevBounds;
            WindowState = _prevState;

            _panel.Visible = true;
            _statusBar.Visible = true;
            LayoutChrome();
            _surface.Focus();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F11)
            {
                ToggleFullscreen();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Escape && _fullscreen)
            {
                ExitFullscreen();
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        // ---------- 设备 / 格式 ----------

        private void LoadDevices()
        {
            _devices = DsDevices.EnumerateVideoDevices();
            UpdateDeviceList(_settings.DeviceName);

            var device = CurrentDevice;
            if (device != null)
                _settings.DeviceName = device.Name;

            RefreshFormats();
        }

        private void UpdateDeviceList(string preferred)
        {
            var names = _devices.Select(d => d.Name).ToList();
            if (names.Count == 0) names.Add("未检测到设备");
            _panel.SetDevices(names, preferred ?? string.Empty);
        }

        /// <summary>USB 设备插拔后重新枚举，必要时停图或自动恢复。</summary>
        private void OnDeviceTopologyChanged()
        {
            if (IsDisposed || !IsHandleCreated) return;

            string previous = _panel.SelectedDevice;
            string wanted = _wasDisconnected && !string.IsNullOrEmpty(_captureDeviceName)
                ? _captureDeviceName
                : previous;

            var before = _devices.Select(d => d.Name).ToList();
            _devices = DsDevices.EnumerateVideoDevices();
            var after = _devices.Select(d => d.Name).ToList();

            bool present = !string.IsNullOrEmpty(wanted) && after.Contains(wanted);
            if (before.SequenceEqual(after) && present)
                return;   // 跟采集设备无关的变化

            _panel.StoreTo(_settings);
            if (_wasDisconnected && !string.IsNullOrEmpty(_captureDeviceName))
                _settings.DeviceName = _captureDeviceName;   // 断开期间别把偏好设备改成别的
            UpdateDeviceList(present ? wanted : (after.Count > 0 ? after[0] : string.Empty));

            if (!present)
            {
                if (_active) HandleDeviceLost();
                else
                {
                    _panel.SetFormats(new List<FormatOption>(), _settings);
                    _panel.SetConfigureEnabled(false, false);
                }
                return;
            }

            if (_wasDisconnected)
            {
                _wasDisconnected = false;
                RefreshFormats();
                if (_paused) SetStatus("已停止", Theme.TextFaint, string.Empty);
                else StartCapture();
                return;
            }

            RefreshFormats();
        }

        private void HandleDeviceLost()
        {
            _wasDisconnected = true;
            _demo?.Stop();
            _capture.Stop();
            _audio.Stop();
            _active = false;

            _surface.Placeholder = "设备已断开";
            _surface.Clear();
            _panel.SetActive(false);
            _panel.SetConfigureEnabled(false, false);
            SetStatus("设备已断开，等待重新连接", Color.FromArgb(226, 96, 96), string.Empty);
        }

        /// <summary>没有新帧时兜底：设备没了就停图，只是暂时没画面就清掉定格帧。</summary>
        private void CheckStreamHealth()
        {
            if (!_active || !_capture.IsRunning) return;

            long last = _capture.LastFrameTick;
            if (last == 0 || Environment.TickCount64 - last < 3000) return;

            var device = CurrentDevice;
            bool present = device != null &&
                           DsDevices.EnumerateVideoDevices().Any(d => d.Name == device.Name);

            if (!present)
            {
                HandleDeviceLost();
                return;
            }

            if (_surface.HasFrame)
            {
                _surface.Placeholder = "无信号";
                _surface.Clear();
                SetStatus("等待画面", Theme.TextFaint, string.Empty);
            }
        }

        private void LoadAudioDevices()
        {
            var names = AudioMonitor.DeviceNames();
            if (names.Count == 0) names.Add("(无音频设备)");
            _panel.SetAudioDevices(names, _settings.AudioDevice);
        }

        private VideoDevice CurrentDevice
        {
            get
            {
                if (_devices.Count == 0) return null;
                string name = _panel.SelectedDevice;
                return _devices.FirstOrDefault(d => d.Name == name) ?? _devices[0];
            }
        }

        private void RefreshFormats()
        {
            var device = CurrentDevice;
            _formats = device == null ? new List<FormatOption>() : _capture.QueryFormats(device);
            _panel.SetFormats(_formats, _settings);
            _panel.SetConfigureEnabled(_capture.CanConfigureVideo, _capture.CanConfigureCrossbar);
        }

        // ---------- 采集 ----------

        private void StartCapture()
        {
            if (_starting) return;

            if (Program.DemoMode)
            {
                StartDemo();
                return;
            }

            var device = CurrentDevice;
            if (device == null)
            {
                SetStatus("没有找到采集设备", Theme.TextFaint, string.Empty);
                _panel.SetActive(false);
                return;
            }

            _starting = true;
            UseWaitCursor = true;
            try
            {
                _capture.Stop();
                _surface.Placeholder = "无信号";
                _surface.Clear();
                _captureDeviceName = device.Name;

                var option = _panel.ResolveFormat(_panel.PreferHardware);
                bool ok = _capture.Start(device, option);

                _active = ok;
                _panel.SetActive(ok);
                _panel.SetConfigureEnabled(_capture.CanConfigureVideo, _capture.CanConfigureCrossbar);

                if (ok)
                {
                    _wasDisconnected = false;
                    _surface.SetColor(ToColorSpace(_panel.ColorSpaceIndex), ToColorRange(_panel.ColorRangeIndex));
                    _surface.SetBuffer(ResolveBufferMs());
                    _surface.FlipVertical = _panel.FlipVertical;
                    _surface.FastPaint = _panel.LowLatencyPaint || Program.FastPaint;
                    _surface.RotationDegrees = _panel.ApplyRotation ? _capture.Rotation : 0;
                    UpdateStatusDetail();
                    SetStatus("正在采集", Theme.Accent, null);
                    StartAudio();
                }
                else
                {
                    SetStatus(FriendlyMessage(_capture.LastError), Color.FromArgb(229, 96, 96), string.Empty);
                    StartAudio();
                }
            }
            finally
            {
                _starting = false;
                UseWaitCursor = false;
                _lastStartTick = Environment.TickCount64;
            }

            _panel.SetConfigureEnabled(_capture.CanConfigureVideo, _capture.CanConfigureCrossbar);
        }

        private void StopCapture(string status)
        {
            _demo?.Stop();
            _capture.Stop();
            _audio.Stop();
            _active = false;
            _surface.Placeholder = "无信号";
            _surface.Clear();
            _panel.SetActive(false);
            _panel.SetConfigureEnabled(false, false);
            SetStatus(status, Theme.TextFaint, string.Empty);
        }

        private void StartDemo()
        {
            _demo?.Stop();
            _demo = new SyntheticSource();
            _demo.Frame += OnFrame;
            _demo.Start(1920, 1080);

            _active = true;
            _panel.SetActive(true);
            _panel.SetConfigureEnabled(false, false);
            _surface.SetColor(ToColorSpace(_panel.ColorSpaceIndex), ToColorRange(_panel.ColorRangeIndex));
            _surface.SetBuffer(ResolveBufferMs());
            _surface.FlipVertical = _panel.FlipVertical;
            _surface.RotationDegrees = 0;
            SetStatus("测试图", Theme.Accent, string.Empty);
        }

        private void ToggleActive()
        {
            if (_active)
            {
                _paused = true;
                StopCapture("已停止");
            }
            else
            {
                _paused = false;
                StartCapture();
            }
        }

        private void Restart()
        {
            if (_starting || _paused) return;
            // 刚手动激活或刚启动过就别再开一次，避免同一设备被连开两次导致第二次失败
            if (Environment.TickCount64 - _lastStartTick < 400) return;
            if (_active || _panel.SelectedDevice.Length > 0)
                StartCapture();
        }

        private void StartAudio()
        {
            _audio.Stop();
            int mode = _panel.AudioMode;
            if (mode == 0)
            {
                _statusBar.ShowMeter = false;
                return;
            }

            int index = _panel.UseCustomAudio ? _panel.SelectedAudioDeviceIndex : AudioMonitor.FindDevice(_panel.SelectedDevice);
            _audio.Start(index, _panel.MonitorAudio);
            _statusBar.ShowMeter = _audio.IsRunning;
        }

        private int ResolveBufferMs()
        {
            switch (_panel.BufferMode)
            {
                case 1: return 40;
                case 2: return _panel.BufferMs;
                default: return 0;
            }
        }

        private static ColorSpaceMode ToColorSpace(int index)
        {
            switch (index)
            {
                case 1: return ColorSpaceMode.Bt601;
                case 2: return ColorSpaceMode.Bt709;
                default: return ColorSpaceMode.Auto;
            }
        }

        private static ColorRangeMode ToColorRange(int index)
        {
            switch (index)
            {
                case 1: return ColorRangeMode.Full;
                case 2: return ColorRangeMode.Limited;
                default: return ColorRangeMode.Auto;
            }
        }

        private void OnFrame(VideoFrame frame)
        {
            _surface.Submit(frame);
        }

        private void OnSettingChanged(SettingsPanel.ChangeKind kind)
        {
            _saveTimer.Stop();
            _saveTimer.Start();

            switch (kind)
            {
                case SettingsPanel.ChangeKind.Device:
                    RefreshFormats();
                    _restartTimer.Stop();
                    // 采集在跑才自动换设备重开；用户手动停用过就等他点「激活」
                    if (!_paused) _restartTimer.Start();
                    break;

                case SettingsPanel.ChangeKind.Format:
                    _restartTimer.Stop();
                    _restartTimer.Start();
                    break;

                case SettingsPanel.ChangeKind.Visual:
                    _surface.SetColor(ToColorSpace(_panel.ColorSpaceIndex), ToColorRange(_panel.ColorRangeIndex));
                    _surface.SetBuffer(ResolveBufferMs());
                    _surface.FlipVertical = _panel.FlipVertical;
                    _surface.FastPaint = _panel.LowLatencyPaint;
                    _surface.RotationDegrees = _panel.ApplyRotation ? _capture.Rotation : 0;
                    _surface.Invalidate();
                    break;

                case SettingsPanel.ChangeKind.Audio:
                    StartAudio();
                    break;

                case SettingsPanel.ChangeKind.Active:
                    ToggleActive();
                    break;
            }
        }

        // ---------- 状态栏 ----------

        private static string FriendlyMessage(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "无法打开设备";

            string lower = raw.ToLowerInvariant();
            if (lower.Contains("0x80070005") || lower.Contains("access") || lower.Contains("找不到设备"))
                return "设备无法打开：可能被安全软件拦截，或被其他程序占用";
            if (lower.Contains("0x80070057"))
                return "设备无法打开：系统拒绝了采集请求";
            if (lower.Contains("0x8007007e"))
                return "设备无法打开：驱动组件缺失";

            return raw.Length > 64 ? raw.Substring(0, 64) + "…" : raw;
        }

        private void SetStatus(string text, Color dot, string detail)
        {
            _status = text;
            _statusDot = dot;
            if (detail != null) _detail = detail;
            _statusBar.Status = _status;
            _statusBar.Detail = _detail;
            _statusBar.DotColor = _statusDot;
            _statusBar.Invalidate();
        }

        private void UpdateStatusDetail()
        {
            if (Program.DemoMode)
            {
                string demoFps = _surface.Fps > 0.5 ? _surface.Fps.ToString("0.0") + " fps" : "";
                _detail = string.Join("  ·  ", new[] { "1920 × 1080", demoFps, "YUY2" }.Where(s => !string.IsNullOrEmpty(s)));
                if (Program.PerfMode)
                    _detail += "  ·  gen " + (_demo != null ? _demo.LastGenerateMs.ToString("0") : "-") + "ms  ·  decode " + _surface.LastDecodeMs.ToString("0") + "ms  ·  paint " + _surface.LastPaintMs.ToString("0") + "ms" + "  ·  pipe " + _surface.LastPipelineMs.ToString("0") + "ms";
                _statusBar.Detail = _detail;
                _statusBar.Invalidate();
                return;
            }

            if (!_capture.IsRunning)
            {
                _detail = string.Empty;
            }
            else
            {
                int w = _surface.SourceWidth;
                int h = _surface.SourceHeight;
                double fps = _surface.Fps > 0.5 ? _surface.Fps : 0;
                string res = w > 0 ? w + " × " + h : "";
                string fpsText = fps > 0 ? fps.ToString("0.0") + " fps" : "";
                string fmt = _capture.ActiveFormat;
                _detail = string.Join("  ·  ", new[] { res, fpsText, fmt }.Where(s => !string.IsNullOrEmpty(s)));
                if (_capture.UsingFallback) _detail += "  ·  " + _capture.Backend;
                if (Program.PerfMode)
                    _detail += "  ·  decode " + _surface.LastDecodeMs.ToString("0") + "ms  ·  paint " +
                               _surface.LastPaintMs.ToString("0") + "ms  ·  pipe " +
                               _surface.LastPipelineMs.ToString("0") + "ms";
            }

            _statusBar.Detail = _detail;
            _statusBar.Invalidate();
        }

        private void SaveSettings()
        {
            _panel.StoreTo(_settings);
            if (_wasDisconnected && !string.IsNullOrEmpty(_captureDeviceName))
                _settings.DeviceName = _captureDeviceName;
            _settings.Save();
        }

        private void UpdateUiTick()
        {
            _audio.Tick();
            float level = _audio.IsRunning ? _audio.Level : 0f;
            _statusBar.Level = level;
            _statusBar.ShowMeter = _audio.IsRunning;
            _statusBar.Invalidate();

            if (_audio.IsRunning && !_audioLogged)
            {
                _audioLogged = true;
                if (!string.IsNullOrEmpty(_audio.LastError) || (_panel.MonitorAudio && !_audio.PlaybackActive))
                    Log.Write("audio problem: playback=" + _audio.PlaybackActive + " err=" + _audio.LastError);
            }
            else if (!_audio.IsRunning)
            {
                _audioLogged = false;
            }

            _perfTick++;
            if (Program.PerfMode && _perfTick % 50 == 0)
                Log.Write("perf fps=" + _surface.Fps.ToString("0.0") + " decode=" + _surface.LastDecodeMs.ToString("0.0") + "ms paint=" + _surface.LastPaintMs.ToString("0.0") + "ms");

            if ((Program.DemoMode || _capture.IsRunning) && _surface.Fps > 0)
                UpdateStatusDetail();

            if (Environment.TickCount64 - _lastHealthCheck >= 1500)
            {
                _lastHealthCheck = Environment.TickCount64;
                CheckStreamHealth();
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_DEVICECHANGE = 0x0219;
            const int DBT_DEVICEARRIVAL = 0x8000;
            const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
            const int DBT_DEVNODES_CHANGED = 0x0007;

            if (m.Msg == WM_DEVICECHANGE)
            {
                int evt = m.WParam.ToInt32();
                if (evt == DBT_DEVICEARRIVAL || evt == DBT_DEVICEREMOVECOMPLETE || evt == DBT_DEVNODES_CHANGED)
                {
                    if (_deviceChangeTimer != null)
                    {
                        _deviceChangeTimer.Stop();
                        _deviceChangeTimer.Start();
                    }
                }
            }

            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _uiTimer.Stop();
            _restartTimer.Stop();
            _deviceChangeTimer.Stop();
            _saveTimer.Stop();
            try { _demo?.Stop(); } catch { }
            _audio.Dispose();
            _capture.Dispose();

            _panel.StoreTo(_settings);
            _settings.WindowMaximized = !_fullscreen && WindowState == FormWindowState.Maximized;
            var b = _fullscreen ? _prevBounds
                  : WindowState == FormWindowState.Normal ? Bounds
                  : RestoreBounds;
            _settings.WindowX = b.X;
            _settings.WindowY = b.Y;
            _settings.WindowWidth = b.Width;
            _settings.WindowHeight = b.Height;
            _settings.WindowHeight = Math.Max(_settings.WindowHeight, Theme.S(660));
            _settings.Save();

            base.OnFormClosing(e);
        }

        private sealed class StatusBar : Control
        {
            public string Status = "就绪";
            public string Detail = string.Empty;
            public Color DotColor = Theme.TextFaint;
            public float Level;
            public bool ShowMeter;

            public StatusBar()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Theme.Window);
                using (var pen = new Pen(Theme.Line))
                    g.DrawLine(pen, 0, 0, Width, 0);

                int cy = Height / 2;
                var dot = new RectangleF(Theme.S(16), cy - Theme.S(3), Theme.S(6), Theme.S(6));
                using (var brush = new SolidBrush(DotColor))
                    g.FillEllipse(brush, dot);

                TextRenderer.DrawText(g, Status, Theme.BaseFont,
                    new Rectangle(Theme.S(30), 0, Width / 2, Height), Theme.TextDim,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

                int right = Width - Theme.S(16);

                if (ShowMeter)
                {
                    int meterW = Theme.S(86);
                    var track = new RectangleF(right - meterW, cy - Theme.SF(1.5f), meterW, Theme.SF(3f));
                    using (var brush = new SolidBrush(Theme.Field))
                        g.FillRectangle(brush, track);

                    float level = Math.Max(0f, Math.Min(1f, Level));
                    if (level > 0.001f)
                    {
                        var fill = new RectangleF(track.X, track.Y, track.Width * level, track.Height);
                        using (var brush = new SolidBrush(Theme.Blend(Theme.Accent, Color.FromArgb(255, 196, 92), level > 0.75f ? 1 : 0)))
                            g.FillRectangle(brush, fill);
                    }

                    right -= meterW + Theme.S(14);
                }

                if (!string.IsNullOrEmpty(Detail))
                {
                    var size = TextRenderer.MeasureText(g, Detail, Theme.SmallFont, Size.Empty, TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(g, Detail, Theme.SmallFont,
                        new Rectangle(right - size.Width - Theme.S(4), 0, size.Width + Theme.S(8), Height),
                        Theme.TextFaint, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix);
                }
            }
        }

        private static class DarkTitleBar
        {
            [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
            private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

            public static void Apply(IntPtr handle)
            {
                try
                {
                    int on = 1;
                    if (DwmSetWindowAttribute(handle, 20, ref on, sizeof(int)) != 0)
                        DwmSetWindowAttribute(handle, 19, ref on, sizeof(int));
                }
                catch
                {
                }
            }
        }
    }
}
