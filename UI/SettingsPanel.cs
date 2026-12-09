using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace UsbCapturePreview.UI
{
    internal sealed class SettingsPanel : Control
    {
        public enum ChangeKind
        {
            Device,
            Format,
            Visual,
            Audio,
            Active,
            Configure,
        }

        private readonly Dictionary<Control, int> _baseTop = new Dictionary<Control, int>();
        private readonly List<Control> _rows = new List<Control>();
        private int _scrollY;
        private int _contentHeight;

        private Dropdown _deviceCombo;
        private FlatButton _activeButton;
        private FlatButton _videoButton;
        private FlatButton _crossbarButton;
        private FlatCheck _hiddenCheck;

        private Label _formatSection;
        private Label _modeLabel;
        private Dropdown _modeCombo;
        private Label _resolutionLabel;
        private Dropdown _resolutionCombo;
        private Label _fpsLabel;
        private Dropdown _fpsCombo;
        private Label _pixelLabel;
        private Dropdown _pixelCombo;
        private Label _spaceLabel;
        private Dropdown _spaceCombo;
        private Label _rangeLabel;
        private Dropdown _rangeCombo;
        private Label _bufferLabel;
        private Dropdown _bufferCombo;
        private Dropdown _bufferMsCombo;

        private FlatCheck _lowLatencyCheck;

        private FlatCheck _flipCheck;
        private FlatCheck _rotationCheck;
        private FlatCheck _hardwareCheck;

        private Label _audioSection;
        private Label _audioModeLabel;
        private Dropdown _audioModeCombo;
        private FlatCheck _monitorCheck;
        private FlatCheck _customAudioCheck;
        private Label _audioDeviceLabel;
        private Dropdown _audioDeviceCombo;

        private List<FormatOption> _options = new List<FormatOption>();
        private List<Size> _resolutions = new List<Size>();
        private List<double> _fpsValues = new List<double>();
        private List<string> _formats = new List<string>();

        private bool _suppress;

        public event Action<ChangeKind> Changed;
        public event EventHandler ActiveClicked;
        public event EventHandler ConfigureVideoClicked;
        public event EventHandler ConfigureCrossbarClicked;

        public SettingsPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Panel;
            Font = Theme.BaseFont;
            BuildControls();
        }

        public bool CustomFormat => _modeCombo.SelectedIndex == 1;
        public int BufferMode => _bufferCombo.SelectedIndex;
        public int BufferMs
        {
            get
            {
                string text = _bufferMsCombo.SelectedText;
                if (string.IsNullOrEmpty(text)) return 80;
                var digits = new string(text.TakeWhile(char.IsDigit).ToArray());
                return int.TryParse(digits, out int v) ? v : 80;
            }
        }

        private void BuildControls()
        {
            _deviceCombo = AddDropdown();
            _deviceCombo.SelectionChanged += (s, e) => Emit(ChangeKind.Device);

            _activeButton = AddButton("取消激活");
            _activeButton.Click += (s, e) => ActiveClicked?.Invoke(this, EventArgs.Empty);

            _videoButton = AddButton("配置视频");
            _videoButton.Click += (s, e) => ConfigureVideoClicked?.Invoke(this, EventArgs.Empty);

            _crossbarButton = AddButton("配置 Crossbar");
            _crossbarButton.Click += (s, e) => ConfigureCrossbarClicked?.Invoke(this, EventArgs.Empty);

            _hiddenCheck = AddCheck("当不显示时禁用");

            _formatSection = AddSection("采集格式");
            _modeLabel = AddLabel("分辨率/帧率类型");
            _modeCombo = AddDropdown();
            _modeCombo.SetItems(new[] { "设备默认", "自定义" }, 0);
            _modeCombo.SelectionChanged += (s, e) => { UpdateEnabledState(); Emit(ChangeKind.Format); };

            _resolutionLabel = AddLabel("分辨率");
            _resolutionCombo = AddDropdown();
            _resolutionCombo.SelectionChanged += (s, e) => { RebuildFps(); RebuildFormats(); Emit(ChangeKind.Format); };

            _fpsLabel = AddLabel("帧率");
            _fpsCombo = AddDropdown();
            _fpsCombo.SelectionChanged += (s, e) => { RebuildFormats(); Emit(ChangeKind.Format); };

            _pixelLabel = AddLabel("视频格式");
            _pixelCombo = AddDropdown();
            _pixelCombo.SelectionChanged += (s, e) => Emit(ChangeKind.Format);

            _spaceLabel = AddLabel("色彩空间");
            _spaceCombo = AddDropdown();
            _spaceCombo.SetItems(new[] { "默认", "BT.601", "BT.709" }, 0);
            _spaceCombo.SelectionChanged += (s, e) => Emit(ChangeKind.Visual);

            _rangeLabel = AddLabel("色彩范围");
            _rangeCombo = AddDropdown();
            _rangeCombo.SetItems(new[] { "默认", "全部", "有限" }, 0);
            _rangeCombo.SelectionChanged += (s, e) => Emit(ChangeKind.Visual);

            _bufferLabel = AddLabel("缓冲");
            _bufferCombo = AddDropdown();
            _bufferCombo.SetItems(new[] { "禁用", "自动", "手动" }, 0);
            _bufferCombo.SelectionChanged += (s, e) => { UpdateBufferRow(); Emit(ChangeKind.Visual); };

            _bufferMsCombo = AddDropdown();
            _bufferMsCombo.SetItems(new[] { "20 毫秒", "40 毫秒", "80 毫秒", "120 毫秒", "160 毫秒", "240 毫秒" }, 2);
            _bufferMsCombo.SelectionChanged += (s, e) => Emit(ChangeKind.Visual);

            _flipCheck = AddCheck("垂直翻转");
            _flipCheck.CheckedChanged += (s, e) => Emit(ChangeKind.Visual);

            _lowLatencyCheck = AddCheck("低延迟绘制（不做缩放平滑）");
            _lowLatencyCheck.CheckedChanged += (s, e) => Emit(ChangeKind.Visual);

            _rotationCheck = AddCheck("应用摄像机旋转数据（如果存在）");
            _rotationCheck.CheckedChanged += (s, e) => Emit(ChangeKind.Visual);

            _hardwareCheck = AddCheck("优先使用硬件解码");
            _hardwareCheck.CheckedChanged += (s, e) => Emit(ChangeKind.Format);

            _audioSection = AddSection("音频");
            _audioModeLabel = AddLabel("音频输出模式");
            _audioModeCombo = AddDropdown();
            _audioModeCombo.SetItems(new[] { "禁用音频", "采集音频", "只采集音频" }, 0);
            _audioModeCombo.SelectionChanged += (s, e) => { UpdateAudioRow(); Emit(ChangeKind.Audio); };

            _monitorCheck = AddCheck("播放采集的声音");
            _monitorCheck.CheckedChanged += (s, e) => Emit(ChangeKind.Audio);

            _customAudioCheck = AddCheck("使用自定义的音频设备");
            _customAudioCheck.CheckedChanged += (s, e) => { UpdateAudioRow(); Emit(ChangeKind.Audio); };

            _audioDeviceLabel = AddLabel("音频设备");
            _audioDeviceCombo = AddDropdown();
            _audioDeviceCombo.SelectionChanged += (s, e) => Emit(ChangeKind.Audio);

            UpdateEnabledState();
            UpdateBufferRow();
            UpdateAudioRow();
        }

        private Dropdown AddDropdown()
        {
            var d = new Dropdown { Font = Theme.ValueFont };
            _rows.Add(d);
            Controls.Add(d);
            return d;
        }

        private FlatButton AddButton(string text)
        {
            var b = new FlatButton { Text = text };
            _rows.Add(b);
            Controls.Add(b);
            return b;
        }

        private FlatCheck AddCheck(string text)
        {
            var c = new FlatCheck { Text = text };
            _rows.Add(c);
            Controls.Add(c);
            return c;
        }

        private Label AddLabel(string text)
        {
            var l = new Label
            {
                Text = text,
                AutoSize = false,
                Font = Theme.BaseFont,
                ForeColor = Theme.TextDim,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false,
            };
            _rows.Add(l);
            Controls.Add(l);
            return l;
        }

        private Label AddSection(string text)
        {
            var l = new Label
            {
                Text = text,
                AutoSize = false,
                Font = Theme.SmallFont,
                ForeColor = Color.FromArgb(112, 118, 128),
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false,
            };
            _rows.Add(l);
            Controls.Add(l);
            return l;
        }

        private void Emit(ChangeKind kind)
        {
            if (_suppress) return;
            Changed?.Invoke(kind);
        }

        // ---------- 数据装载 ----------

        public void SetDevices(IList<string> names, string selectedName)
        {
            _suppress = true;
            int index = Math.Max(0, names.IndexOf(selectedName ?? string.Empty));
            _deviceCombo.SetItems(names, index);
            _suppress = false;
        }

        public string SelectedDevice => _deviceCombo.SelectedText;

        public void SetFormats(IList<FormatOption> options, AppSettings settings)
        {
            _suppress = true;
            _options = (options ?? new List<FormatOption>()).ToList();

            if (_options.Count == 0)
            {
                _modeCombo.Enabled = false;
                _modeCombo.SetItems(new[] { "设备默认" }, 0);
                _resolutionCombo.SetItems(Array.Empty<string>(), -1);
                _fpsCombo.SetItems(Array.Empty<string>(), -1);
                _pixelCombo.SetItems(Array.Empty<string>(), -1);
                _suppress = false;
                UpdateEnabledState();
                return;
            }

            _modeCombo.Enabled = true;
            int mode = Math.Max(0, Math.Min(settings.FormatMode, 1));
            _modeCombo.SetItems(new[] { "设备默认", "自定义" }, mode);

            _resolutions = _options
                .GroupBy(o => new { o.Width, o.Height })
                .Select(g => new Size(g.Key.Width, g.Key.Height))
                .OrderByDescending(s => s.Width * s.Height)
                .ThenByDescending(s => s.Width)
                .ToList();

            var resLabels = _resolutions.Select(s => s.Width + " × " + s.Height).ToList();
            int resIndex = Math.Max(0, resLabels.IndexOf(settings.Resolution ?? string.Empty));
            if (resIndex < 0) resIndex = 0;
            _resolutionCombo.SetItems(resLabels, resIndex);

            RebuildFps(settings.FrameRate);
            RebuildFormats(settings.PixelFormat);

            _suppress = false;
            UpdateEnabledState();
        }

        private void RebuildFps(string preferred = null)
        {
            _suppress = true;
            Size size = SelectedSize();

            _fpsValues = _options
                .Where(o => o.Width == size.Width && o.Height == size.Height)
                .Select(o => Math.Round(o.Fps, 2))
                .Distinct()
                .OrderByDescending(f => f)
                .ToList();

            var labels = _fpsValues.Select(FormatOption.FpsText).ToList();
            int index = preferred == null ? 0 : Math.Max(0, labels.IndexOf(preferred));
            _fpsCombo.SetItems(labels, index);
            _suppress = false;
        }

        private void RebuildFormats(string preferred = null)
        {
            _suppress = true;
            Size size = SelectedSize();
            double fps = SelectedFps();

            var names = _options
                .Where(o => o.Width == size.Width && o.Height == size.Height && Math.Abs(Math.Round(o.Fps, 2) - fps) < 0.05)
                .Select(o => o.FormatName)
                .Distinct()
                .OrderBy(n => FormatRank(n))
                .ToList();

            _formats = names;
            var labels = new List<string> { "任意" };
            labels.AddRange(names);

            int index = preferred == null ? 0 : Math.Max(0, labels.IndexOf(preferred));
            _pixelCombo.SetItems(labels, index);
            _suppress = false;
        }

        private static int FormatRank(string name)
        {
            switch (name)
            {
                case "MJPG": return 0;
                case "NV12": return 1;
                case "YUY2": return 2;
                case "H264": return 3;
                case "RGB24": return 4;
                case "RGB32": return 5;
                default: return 6;
            }
        }

        private Size SelectedSize()
        {
            int i = _resolutionCombo.SelectedIndex;
            if (i < 0 || i >= _resolutions.Count) return _resolutions.Count > 0 ? _resolutions[0] : Size.Empty;
            return _resolutions[i];
        }

        private double SelectedFps()
        {
            int i = _fpsCombo.SelectedIndex;
            if (i < 0 || i >= _fpsValues.Count) return 30;
            return _fpsValues[i];
        }

        /// <summary>按当前选择挑一个实际格式；返回 null 表示使用设备默认。</summary>
        public FormatOption ResolveFormat(bool preferHardware)
        {
            if (!CustomFormat || _options.Count == 0) return null;

            Size size = SelectedSize();
            double fps = SelectedFps();
            string pixel = _pixelCombo.SelectedText;
            bool any = string.IsNullOrEmpty(pixel) || pixel == "任意";

            var candidates = _options
                .Where(o => o.Width == size.Width && o.Height == size.Height)
                .ToList();
            if (candidates.Count == 0) return null;

            if (!any)
            {
                var exact = candidates.Where(o => o.FormatName == pixel).ToList();
                if (exact.Count > 0) candidates = exact;
            }

            var best = candidates
                .OrderBy(o => Math.Abs(o.Fps - fps))
                .ThenBy(o => FormatRank(o.FormatName))
                .First();

            if (preferHardware && best.FormatName == "MJPG")
            {
                var rgb = candidates
                    .Where(o => (o.FormatName == "RGB24" || o.FormatName == "RGB32") && Math.Abs(o.Fps - best.Fps) < 0.05)
                    .OrderBy(o => FormatRank(o.FormatName))
                    .FirstOrDefault();
                if (rgb != null) best = rgb;
            }

            return best;
        }

        public void SetActive(bool active)
        {
            _activeButton.Text = active ? "取消激活" : "激活";
            _activeButton.Primary = !active;
            _activeButton.Invalidate();
        }

        public void SetConfigureEnabled(bool video, bool crossbar)
        {
            _videoButton.Enabled = video;
            _crossbarButton.Enabled = crossbar;
        }

        public void SetAudioDevices(IList<string> names, string selected)
        {
            _suppress = true;
            int index = Math.Max(0, names.IndexOf(selected ?? string.Empty));
            _audioDeviceCombo.SetItems(names, index);
            _suppress = false;
            UpdateAudioRow();
        }

        public string SelectedAudioDevice => _audioDeviceCombo.SelectedText;
        public int SelectedAudioDeviceIndex => _audioDeviceCombo.SelectedIndex;
        public int AudioMode => _audioModeCombo.SelectedIndex;
        public bool MonitorAudio => _monitorCheck.Checked;
        public bool UseCustomAudio => _customAudioCheck.Checked;
        public bool DisableWhenHidden => _hiddenCheck.Checked;

        public int ColorSpaceIndex => Math.Max(0, _spaceCombo.SelectedIndex);
        public int ColorRangeIndex => Math.Max(0, _rangeCombo.SelectedIndex);
        public bool FlipVertical => _flipCheck.Checked;
        public bool LowLatencyPaint => _lowLatencyCheck.Checked;
        public bool ApplyRotation => _rotationCheck.Checked;
        public bool PreferHardware => _hardwareCheck.Checked;

        public void LoadFrom(AppSettings s)
        {
            _suppress = true;
            _modeCombo.SelectSilently(s.FormatMode);
            _spaceCombo.SelectSilently(s.ColorSpace);
            _rangeCombo.SelectSilently(s.ColorRange);
            _bufferCombo.SelectSilently(s.BufferMode);
            _flipCheck.Checked = s.FlipVertical;
            _lowLatencyCheck.Checked = s.LowLatencyPaint;
            _rotationCheck.Checked = s.ApplyRotation;
            _hardwareCheck.Checked = s.PreferHardware;
            _hiddenCheck.Checked = s.DisableWhenHidden;
            _audioModeCombo.SelectSilently(s.AudioMode);
            _monitorCheck.Checked = s.MonitorAudio;
            _customAudioCheck.Checked = s.UseCustomAudio;

            int msIndex = s.BufferMs <= 20 ? 0 : s.BufferMs <= 40 ? 1 : s.BufferMs <= 80 ? 2 :
                          s.BufferMs <= 120 ? 3 : s.BufferMs <= 160 ? 4 : 5;
            _bufferMsCombo.SelectSilently(msIndex);
            _suppress = false;

            UpdateBufferRow();
            UpdateAudioRow();
        }

        public void StoreTo(AppSettings s)
        {
            s.DeviceName = _deviceCombo.SelectedText;
            s.FormatMode = Math.Max(0, _modeCombo.SelectedIndex);
            s.Resolution = _resolutionCombo.SelectedText;
            s.FrameRate = _fpsCombo.SelectedText;
            s.PixelFormat = _pixelCombo.SelectedText;
            s.ColorSpace = ColorSpaceIndex;
            s.ColorRange = ColorRangeIndex;
            s.BufferMode = BufferMode;
            s.BufferMs = BufferMs;
            s.FlipVertical = _flipCheck.Checked;
            s.LowLatencyPaint = _lowLatencyCheck.Checked;
            s.ApplyRotation = _rotationCheck.Checked;
            s.PreferHardware = _hardwareCheck.Checked;
            s.DisableWhenHidden = _hiddenCheck.Checked;
            s.AudioMode = Math.Max(0, _audioModeCombo.SelectedIndex);
            s.MonitorAudio = _monitorCheck.Checked;
            s.UseCustomAudio = _customAudioCheck.Checked;
            s.AudioDevice = _audioDeviceCombo.SelectedText;
        }

        private void UpdateEnabledState()
        {
            bool custom = CustomFormat && _options.Count > 0;

            _resolutionCombo.Placeholder = "设备默认";
            _fpsCombo.Placeholder = "匹配输出帧率";
            _pixelCombo.Placeholder = "任意";
            _resolutionCombo.UsePlaceholder = !custom;
            _fpsCombo.UsePlaceholder = !custom;
            _pixelCombo.UsePlaceholder = !custom;

            _resolutionLabel.Enabled = custom;
            _resolutionCombo.Enabled = custom;
            _fpsLabel.Enabled = custom;
            _fpsCombo.Enabled = custom;
            _pixelLabel.Enabled = custom;
            _pixelCombo.Enabled = custom;
            _resolutionLabel.ForeColor = custom ? Theme.TextDim : Theme.TextFaint;
            _fpsLabel.ForeColor = custom ? Theme.TextDim : Theme.TextFaint;
            _pixelLabel.ForeColor = custom ? Theme.TextDim : Theme.TextFaint;
            LayoutRows();
        }

        private void UpdateBufferRow()
        {
            bool manual = _bufferCombo.SelectedIndex == 2;
            _bufferMsCombo.Visible = manual;
            LayoutRows();
        }

        private void UpdateAudioRow()
        {
            bool enabled = _audioModeCombo.SelectedIndex != 0 && _customAudioCheck.Checked;
            _audioDeviceLabel.Enabled = enabled;
            _audioDeviceCombo.Enabled = enabled;
            _audioDeviceLabel.ForeColor = enabled ? Theme.TextDim : Theme.TextFaint;
            _monitorCheck.Enabled = _audioModeCombo.SelectedIndex != 0;
            LayoutRows();
        }

        // ---------- 布局 ----------

        private int RowHeight => Theme.S(30);
        private int Gap => Theme.S(8);
        private int LabelWidth => Theme.S(108);
        private int PadX => Theme.S(18);

        private void Place(Control c, int x, int y, int w, int h)
        {
            _baseTop[c] = y;
            c.SetBounds(x, y - _scrollY, w, h);
        }

        private void PlaceRow(Control label, Control field, int y, int fieldWidth = -1)
        {
            int left = PadX;
            int width = Width - PadX * 2;
            if (label != null)
            {
                Place(label, left, y, LabelWidth, RowHeight);
                left += LabelWidth + Theme.S(8);
                width -= LabelWidth + Theme.S(8);
            }
            if (field != null)
            {
                int w = fieldWidth > 0 ? fieldWidth : width;
                Place(field, left, y, w, RowHeight);
            }
        }

        private void PlaceCheck(Control c, int y)
        {
            Place(c, PadX, y, Width - PadX * 2, Theme.S(24));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutRows();
        }

        private void LayoutRows()
        {
            if (Width <= 0) return;

            int width = Width - PadX * 2;
            int y = Theme.S(16);

            Place(_deviceCombo, PadX, y, width, RowHeight);
            y += RowHeight + Gap;

            int bw = (width - Gap * 2) / 3;
            Place(_activeButton, PadX, y, bw, RowHeight);
            Place(_videoButton, PadX + bw + Gap, y, bw, RowHeight);
            Place(_crossbarButton, PadX + (bw + Gap) * 2, y, width - (bw + Gap) * 2, RowHeight);
            y += RowHeight + Theme.S(10);

            PlaceCheck(_hiddenCheck, y);
            y += Theme.S(24) + Theme.S(4);

            Place(_formatSection, PadX, y, width, Theme.S(18));
            y += Theme.S(18) + Theme.S(6);

            PlaceRow(_modeLabel, _modeCombo, y);
            y += RowHeight + Gap;

            PlaceRow(_resolutionLabel, _resolutionCombo, y);
            y += RowHeight + Gap;

            PlaceRow(_fpsLabel, _fpsCombo, y);
            y += RowHeight + Gap;

            PlaceRow(_pixelLabel, _pixelCombo, y);
            y += RowHeight + Gap;

            PlaceRow(_spaceLabel, _spaceCombo, y);
            y += RowHeight + Gap;

            PlaceRow(_rangeLabel, _rangeCombo, y);
            y += RowHeight + Gap;

            bool manual = _bufferCombo.SelectedIndex == 2;
            if (manual)
            {
                int half = (width - Theme.S(8)) / 2;
                PlaceRow(_bufferLabel, _bufferCombo, y, half);
                Place(_bufferMsCombo, PadX + LabelWidth + Theme.S(8) + half + Theme.S(8), y, width - LabelWidth - Theme.S(16) - half, RowHeight);
            }
            else
            {
                PlaceRow(_bufferLabel, _bufferCombo, y);
            }
            y += RowHeight + Theme.S(10);

            PlaceCheck(_flipCheck, y);
            y += Theme.S(24) + Theme.S(4);

            PlaceCheck(_lowLatencyCheck, y);
            y += Theme.S(24) + Theme.S(4);

            PlaceCheck(_rotationCheck, y);
            y += Theme.S(24) + Theme.S(4);

            PlaceCheck(_hardwareCheck, y);
            y += Theme.S(24) + Theme.S(4);

            Place(_audioSection, PadX, y, width, Theme.S(18));
            y += Theme.S(18) + Theme.S(6);

            PlaceRow(_audioModeLabel, _audioModeCombo, y);
            y += RowHeight + Gap;

            PlaceCheck(_monitorCheck, y);
            y += Theme.S(24) + Theme.S(4);

            PlaceCheck(_customAudioCheck, y);
            y += Theme.S(24) + Theme.S(4);

            PlaceRow(_audioDeviceLabel, _audioDeviceCombo, y);
            y += RowHeight + Theme.S(18);

            _contentHeight = y;
            ClampScroll();
        }

        private void ClampScroll()
        {
            int max = Math.Max(0, _contentHeight - Height + Theme.S(8));
            if (_scrollY > max) _scrollY = max;
            if (_scrollY < 0) _scrollY = 0;
        }

        public void ScrollBy(int delta)
        {
            if (_contentHeight <= Height) return;
            _scrollY += delta;
            ClampScroll();
            LayoutRows();
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ScrollBy(-e.Delta / 4);
            base.OnMouseWheel(e);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Panel);

            using (var pen = new Pen(Theme.Line))
                g.DrawLine(pen, 0, 0, 0, Height);

            if (_contentHeight > Height)
            {
                int trackTop = Theme.S(10);
                int trackBottom = Height - Theme.S(10);
                int trackHeight = Math.Max(1, trackBottom - trackTop);
                float ratio = (float)Height / _contentHeight;
                int thumbHeight = Math.Max(Theme.S(28), (int)(trackHeight * ratio));
                int max = Math.Max(1, _contentHeight - Height);
                int offset = (int)((trackHeight - thumbHeight) * ((float)_scrollY / max));

                var track = new RectangleF(Width - Theme.S(6), trackTop, Theme.S(3), trackHeight);
                Theme.FillRound(g, track, Theme.SF(1.5f), Theme.Blend(Theme.Panel, Theme.Line, 0.6));

                var thumb = new RectangleF(Width - Theme.S(6), trackTop + offset, Theme.S(3), thumbHeight);
                Theme.FillRound(g, thumb, Theme.SF(1.5f), Theme.LineStrong);
            }
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            e.Control.MouseWheel += ChildMouseWheel;
        }

        private void ChildMouseWheel(object sender, MouseEventArgs e)
        {
            ScrollBy(-e.Delta / 4);
        }
    }
}
