using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using UsbCapturePreview.Media;

namespace UsbCapturePreview.UI
{
    /// <summary>
    /// 预览画布：等比缩放、上下翻转、按旋转角度修正长宽比。支持全屏。
    /// </summary>
    internal sealed class VideoSurface : Control
    {
        private readonly VideoRenderer _renderer = new VideoRenderer();
        private readonly Timer _tick;
        private int _framesInSecond;
        private long _fpsWindowStart;
        private bool _wasFrame;
        private bool _hover;
        private bool _chipHover;
        private long _hintUntil;
        private long _submitted;
        private long _countedFrames;

        public event EventHandler FpsUpdated;
        public event EventHandler FullscreenRequested;

        public bool FlipVertical { get; set; }
        public int RotationDegrees { get; set; }
        public double Fps { get; private set; }
        public int SourceWidth => _renderer.FrameWidth;
        public int SourceHeight => _renderer.FrameHeight;
        public bool HasFrame => _renderer.HasFrame;
        public bool FullscreenMode { get; set; }
        public string Placeholder { get; set; } = "无信号";

        public double LastPaintMs { get; private set; }
        public double LastDecodeMs => _renderer.LastDecodeMs;
        public double LastPipelineMs => _renderer.LastPipelineMs;

        /// <summary>低延迟绘制：缩放时用最近邻，省掉双线性重采样。</summary>
        public bool FastPaint { get; set; }

        private InterpolationMode PickInterpolation(RectangleF dest, Size src)
        {
            bool sameSize = Math.Abs(dest.Width - src.Width) < 1.5f && Math.Abs(dest.Height - src.Height) < 1.5f;
            if (sameSize) return InterpolationMode.NearestNeighbor;      // 1:1 不重采样，最快
            if (FastPaint) return InterpolationMode.NearestNeighbor;
            return dest.Width < src.Width ? InterpolationMode.Bilinear : InterpolationMode.NearestNeighbor;
        }

        public VideoSurface()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Window;

            _tick = new Timer { Interval = 15 };
            _tick.Tick += OnTick;
            _tick.Start();
        }

        public void SetColor(ColorSpaceMode space, ColorRangeMode range)
        {
            _renderer.ColorSpace = space;
            _renderer.ColorRange = range;
        }

        public void SetBuffer(int ms)
        {
            _renderer.BufferMs = ms;
        }

        /// <summary>采集线程调用。</summary>
        public void Submit(VideoFrame frame)
        {
            _renderer.Submit(frame);
            System.Threading.Interlocked.Increment(ref _submitted);
            RequestPaint();
        }

        private int _paintPending;
        private long _paintCount;

        public long FrameCount => System.Threading.Interlocked.Read(ref _submitted);
        public long PaintCount => System.Threading.Interlocked.Read(ref _paintCount);

        /// <summary>收到新帧立刻触发一次重绘，不等定时器轮询。</summary>
        private void RequestPaint()
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (System.Threading.Interlocked.Exchange(ref _paintPending, 1) != 0) return;
            try
            {
                BeginInvoke((Action)OnPaintRequested);
            }
            catch
            {
                System.Threading.Volatile.Write(ref _paintPending, 0);
            }
        }

        private void OnPaintRequested()
        {
            System.Threading.Volatile.Write(ref _paintPending, 0);
            Invalidate();
        }

        public void Clear()
        {
            _renderer.Reset();
            _wasFrame = false;
            Fps = 0;
            if (IsHandleCreated && !IsDisposed) Invalidate();
        }

        /// <summary>进入全屏后显示一小会儿操作提示。</summary>
        public void ShowFullscreenHint()
        {
            _hintUntil = Environment.TickCount64 + 2200;
            Invalidate();
        }

        private void OnTick(object sender, EventArgs e)
        {
            bool changed = _renderer.Pump();

            long submitted = System.Threading.Interlocked.Read(ref _submitted);
            long delta = submitted - _countedFrames;
            if (delta > 0)
            {
                _countedFrames = submitted;
                _framesInSecond += (int)delta;

                long now = Environment.TickCount64;
                if (_fpsWindowStart == 0) _fpsWindowStart = now;
                if (now - _fpsWindowStart >= 1000)
                {
                    Fps = _framesInSecond * 1000.0 / (now - _fpsWindowStart);
                    _framesInSecond = 0;
                    _fpsWindowStart = now;
                    FpsUpdated?.Invoke(this, EventArgs.Empty);
                }
            }

            bool hasFrame = _renderer.HasFrame;
            if (hasFrame != _wasFrame)
            {
                _wasFrame = hasFrame;
                changed = true;
            }

            if (_hintUntil != 0)
            {
                if (Environment.TickCount64 >= _hintUntil)
                {
                    _hintUntil = 0;
                }
                changed = true;
            }

            if (changed) Invalidate();
        }

        private Rectangle ChipRect()
        {
            int size = Theme.S(30);
            return new Rectangle(Width - size - Theme.S(12), Height - size - Theme.S(12), size, size);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            _chipHover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool over = !FullscreenMode && ChipRect().Contains(e.Location);
            if (over != _chipHover)
            {
                _chipHover = over;
                Cursor = over ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && !FullscreenMode && ChipRect().Contains(e.Location))
            {
                FullscreenRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            FullscreenRequested?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var paintWatch = System.Diagnostics.Stopwatch.StartNew();
            System.Threading.Interlocked.Increment(ref _paintCount);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(FullscreenMode ? Theme.VideoBack : Theme.Window);

            var area = new Rectangle(0, 0, Width, Height);

            if (FullscreenMode)
            {
                using (var brush = new SolidBrush(Theme.VideoBack))
                    g.FillRectangle(brush, area);

                if (_renderer.HasFrame)
                {
                    var src = _renderer.GetDisplaySize();
                    RectangleF dest = FitRect(area, src, RotationDegrees);
                    _renderer.Draw(g, Rectangle.Round(dest), FlipVertical, RotationDegrees, PickInterpolation(dest, src));
                }

                if (_hintUntil != 0) DrawHint(g, area);
                LastPaintMs = paintWatch.Elapsed.TotalMilliseconds;
                return;
            }

            float radius = Theme.SF(8f);
            var frameRect = new RectangleF(area.X + 0.5f, area.Y + 0.5f, area.Width - 1f, area.Height - 1f);

            // 画面正好铺满时走最快路径：不裁剪、不铺底
            if (_renderer.HasFrame)
            {
                var size = _renderer.GetDisplaySize();
                var full = FitRect(area, size, RotationDegrees);
                if (Math.Abs(full.Width - area.Width) < 1.5f && Math.Abs(full.Height - area.Height) < 1.5f)
                {
                    _renderer.Draw(g, Rectangle.Round(full), FlipVertical, RotationDegrees, PickInterpolation(full, size));
                    if (_hover || _chipHover) DrawFullscreenChip(g);
                    LastPaintMs = paintWatch.Elapsed.TotalMilliseconds;
                    return;
                }
            }

            using (var path = Theme.RoundRect(frameRect, radius))
            {
                var oldClip = g.Clip;
                g.SetClip(path);
                using (var brush = new SolidBrush(Theme.VideoBack))
                    g.FillRectangle(brush, area);

                if (_renderer.HasFrame)
                {
                    var src = _renderer.GetDisplaySize();
                    RectangleF dest = FitRect(area, src, RotationDegrees);
                    _renderer.Draw(g, Rectangle.Round(dest), FlipVertical, RotationDegrees, PickInterpolation(dest, src));
                }

                g.Clip = oldClip;
            }

            using (var pen = new Pen(Theme.Line, 1f))
            using (var path = Theme.RoundRect(frameRect, radius))
                g.DrawPath(pen, path);

            if (!_renderer.HasFrame)
                DrawPlaceholder(g, area);
            else if (_renderer.HasFrame && (_hover || _chipHover))
                DrawFullscreenChip(g);

            LastPaintMs = paintWatch.Elapsed.TotalMilliseconds;
        }

        private void DrawFullscreenChip(Graphics g)
        {
            var rect = ChipRect();
            var r = new RectangleF(rect.X + 0.5f, rect.Y + 0.5f, rect.Width - 1f, rect.Height - 1f);
            Theme.FillRound(g, r, Theme.SF(6f), Color.FromArgb(_chipHover ? 220 : 170, 18, 19, 23));
            Theme.DrawRound(g, r, Theme.SF(6f), _chipHover ? Theme.LineStrong : Color.FromArgb(150, 60, 64, 74));

            float x = rect.X;
            float y = rect.Y;
            float s = rect.Width;
            float pad = s * 0.28f;
            float len = s * 0.20f;
            using (var pen = new Pen(Color.FromArgb(230, 226, 228, 234), Theme.SF(1.5f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                // 四角外扩
                g.DrawLines(pen, new[] { new PointF(x + pad + len, y + pad), new PointF(x + pad, y + pad), new PointF(x + pad, y + pad + len) });
                g.DrawLines(pen, new[] { new PointF(x + s - pad - len, y + pad), new PointF(x + s - pad, y + pad), new PointF(x + s - pad, y + pad + len) });
                g.DrawLines(pen, new[] { new PointF(x + pad, y + s - pad - len), new PointF(x + pad, y + s - pad), new PointF(x + pad + len, y + s - pad) });
                g.DrawLines(pen, new[] { new PointF(x + s - pad, y + s - pad - len), new PointF(x + s - pad, y + s - pad), new PointF(x + s - pad - len, y + s - pad) });
            }
        }

        private void DrawHint(Graphics g, Rectangle area)
        {
            string text = "双击画面或按 Esc 退出全屏";
            using (var font = new Font(Theme.FontFamily, 9.5f * Theme.Scale))
            {
                var size = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding);
                var rect = new Rectangle(area.X + (area.Width - size.Width) / 2 - Theme.S(16),
                                         area.Bottom - size.Height - Theme.S(44),
                                         size.Width + Theme.S(32), size.Height + Theme.S(14));

                Theme.FillRound(g, rect, Theme.SF(7f), Color.FromArgb(190, 18, 19, 23));
                TextRenderer.DrawText(g, text, font, rect, Theme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        private void DrawPlaceholder(Graphics g, Rectangle area)
        {
            string text = string.IsNullOrEmpty(Placeholder) ? "无信号" : Placeholder;
            using (var font = new Font(Theme.FontFamily, 11f * Theme.Scale))
            {
                var size = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding);
                var rect = new Rectangle(area.X, area.Y + (area.Height - size.Height) / 2, area.Width, size.Height);
                TextRenderer.DrawText(g, text, font, rect, Theme.TextFaint,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        private static RectangleF FitRect(Rectangle area, Size src, int rotation)
        {
            bool rotated = ((rotation % 180) + 180) % 180 != 0;
            double ar = rotated ? (double)src.Height / Math.Max(1, src.Width) : (double)src.Width / Math.Max(1, src.Height);
            if (ar <= 0 || double.IsNaN(ar)) ar = 16.0 / 9.0;

            double availW = area.Width;
            double availH = area.Height;
            double w = availW;
            double h = w / ar;
            if (h > availH)
            {
                h = availH;
                w = h * ar;
            }

            return new RectangleF(
                area.X + (float)((availW - w) / 2),
                area.Y + (float)((availH - h) / 2),
                (float)w, (float)h);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _tick.Stop();
                _tick.Dispose();
                _renderer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
