using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace UsbCapturePreview.Media
{
    internal enum ColorSpaceMode
    {
        Auto = 0,
        Bt601 = 1,
        Bt709 = 2,
    }

    internal enum ColorRangeMode
    {
        Auto = 0,
        Full = 1,
        Limited = 2,
    }

    public struct VideoFrame
    {
        public IntPtr Data;
        public int Length;
        public Guid SubType;
        public int Width;
        public int Height;
    }
    /// <summary>
    /// 把采集回调里的原始缓冲解码成 32 位位图，并做双缓冲。
    /// BufferMs 大于 0 时会压一段延迟，用来吃掉抖动。
    /// </summary>
    internal sealed class VideoRenderer : IDisposable
    {
        private struct Coeff
        {
            public int YOff;
            public int YScale;
            public int RV;
            public int GU;
            public int GV;
            public int BU;
        }

        private readonly object _sync = new object();
        private readonly List<Bitmap> _all = new List<Bitmap>();
        private readonly List<Bitmap> _pool = new List<Bitmap>();
        private readonly List<KeyValuePair<Bitmap, long>> _queue = new List<KeyValuePair<Bitmap, long>>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private Bitmap _front;
        private int _width;
        private int _height;
        private long _version;
        private long _frontTick;
        private int _drawing;
        private Bitmap _pendingRecycle;

        public long Version
        {
            get { lock (_sync) return _version; }
        }

        public ColorSpaceMode ColorSpace { get; set; } = ColorSpaceMode.Auto;
        public ColorRangeMode ColorRange { get; set; } = ColorRangeMode.Auto;
        public int BufferMs { get; set; }

        public bool HasFrame
        {
            get { lock (_sync) return _front != null; }
        }

        public int FrameWidth
        {
            get { lock (_sync) return _width; }
        }

        public int FrameHeight
        {
            get { lock (_sync) return _height; }
        }

        public bool UnsupportedFormat { get; private set; }
        public double LastDecodeMs { get; private set; }

        /// <summary>采集回调到画面真正画出来之间的耗时，越低越跟手。</summary>
        public double LastPipelineMs { get; private set; }

        public void Reset()
        {
            lock (_sync)
            {
                foreach (var b in _all) b.Dispose();
                _all.Clear();
                _pool.Clear();
                _queue.Clear();
                _front = null;
                _pendingRecycle = null;
                _width = 0;
                _height = 0;
            }
        }

        /// <summary>采集线程调用。</summary>
        public void Submit(VideoFrame frame)
        {
            if (frame.Data == IntPtr.Zero || frame.Width <= 0 || frame.Height <= 0)
                return;

            long submitTick = Environment.TickCount64;

            Bitmap target;
            lock (_sync)
            {
                if (_width != frame.Width || _height != frame.Height)
                    RebuildBuffers(frame.Width, frame.Height);

                target = TakeBuffer();
            }

            if (target == null)
                return;

            var decodeWatch = Stopwatch.StartNew();
            bool ok = Decode(frame, target);
            LastDecodeMs = decodeWatch.Elapsed.TotalMilliseconds;
            lock (_sync)
            {
                if (!ok)
                {
                    _pool.Add(target);
                    return;
                }

                if (BufferMs <= 0)
                {
                    if (_front != null) RetireFrontLocked();
                    _front = target;
                    _frontTick = submitTick;
                    _version++;
                    return;
                }

                _queue.Add(new KeyValuePair<Bitmap, long>(target, _clock.ElapsedMilliseconds));
                int maxQueue = Math.Max(2, BufferMs / 8 + 2);
                while (_queue.Count > maxQueue)
                {
                    _pool.Add(_queue[0].Key);
                    _queue.RemoveAt(0);
                }
            }
        }

        /// <summary>界面线程调用：按缓冲时间把帧送到前台。</summary>
        public bool Pump()
        {
            if (BufferMs <= 0) return false;

            bool changed = false;
            long now = _clock.ElapsedMilliseconds;
            lock (_sync)
            {
                while (_queue.Count > 0 && now - _queue[0].Value >= BufferMs)
                {
                    if (_front != null) RetireFrontLocked();
                    _front = _queue[0].Key;
                    _frontTick = Environment.TickCount64;
                    _queue.RemoveAt(0);
                    changed = true;
                }
                if (changed) _version++;
            }
            return changed;
        }

        /// <summary>
        /// 把旧的前台缓冲退休。正在被绘制时先挂着，等画完再回池，
        /// 这样解码线程不会被界面线程的绘制拖住。
        /// </summary>
        private void RetireFrontLocked()
        {
            if (_drawing > 0)
            {
                if (_pendingRecycle != null) _pool.Add(_pendingRecycle);
                _pendingRecycle = _front;
            }
            else
            {
                _pool.Add(_front);
            }
        }

        public void Draw(Graphics g, Rectangle dest, bool flipVertical, int rotation, InterpolationMode mode)
        {
            Bitmap bmp;
            long frameTick;
            lock (_sync)
            {
                bmp = _front;
                if (bmp == null) return;
                frameTick = _frontTick;
                _drawing++;          // 画的时候不持有锁，解码线程不用等
            }

            try
            {
                LastPipelineMs = Environment.TickCount64 - frameTick;

                var state = g.Save();
                try
                {
                    g.SmoothingMode = SmoothingMode.None;
                    g.InterpolationMode = mode;
                    g.PixelOffsetMode = PixelOffsetMode.HighSpeed;

                    float cx = dest.X + dest.Width / 2f;
                    float cy = dest.Y + dest.Height / 2f;
                    g.TranslateTransform(cx, cy);
                    if (rotation != 0) g.RotateTransform(rotation);
                    if (flipVertical) g.ScaleTransform(1f, -1f);

                    bool sideways = ((rotation % 180) + 180) % 180 != 0;
                    float w = sideways ? dest.Height : dest.Width;
                    float h = sideways ? dest.Width : dest.Height;
                    g.DrawImage(bmp, new RectangleF(-w / 2f, -h / 2f, w, h));
                }
                finally
                {
                    g.Restore(state);
                }
            }
            finally
            {
                lock (_sync)
                {
                    _drawing--;
                    if (_drawing <= 0 && _pendingRecycle != null)
                    {
                        _pool.Add(_pendingRecycle);
                        _pendingRecycle = null;
                    }
                }
            }
        }

        public Size GetDisplaySize()
        {
            lock (_sync)
            {
                return new Size(_width, _height);
            }
        }

        private Bitmap TakeBuffer()
        {
            if (_pool.Count > 0)
            {
                var b = _pool[_pool.Count - 1];
                _pool.RemoveAt(_pool.Count - 1);
                return b;
            }
            return null;
        }

        private void RebuildBuffers(int w, int h)
        {
            foreach (var b in _all) b.Dispose();
            _all.Clear();
            _pool.Clear();
            _queue.Clear();
            _front = null;
            _width = w;
            _height = h;

            for (int i = 0; i < 4; i++)
            {
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                _all.Add(bmp);
                _pool.Add(bmp);
            }
        }

        private bool Decode(VideoFrame f, Bitmap target)
        {
            var g = f.SubType;

            if (g == DirectShow.DsId.SubType_MJPG)
                return DecodeMjpeg(f, target);

            bool limited = ColorRange != ColorRangeMode.Full;

            var c = new Coeff();
            bool bt709 = ColorSpace == ColorSpaceMode.Bt709;
            c.YOff = limited ? 16 : 0;
            c.YScale = limited ? 298 : 256;
            if (bt709)
            {
                c.RV = limited ? 459 : 403;
                c.GU = limited ? 55 : 48;
                c.GV = limited ? 136 : 120;
                c.BU = limited ? 541 : 475;
            }
            else
            {
                c.RV = limited ? 409 : 359;
                c.GU = limited ? 100 : 88;
                c.GV = limited ? 208 : 183;
                c.BU = limited ? 516 : 454;
            }

            var rect = new Rectangle(0, 0, f.Width, f.Height);
            BitmapData bd;
            try
            {
                bd = target.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            }
            catch
            {
                return false;
            }

            try
            {
                unsafe
                {
                    byte* dst = (byte*)bd.Scan0;
                    int dstStride = bd.Stride;

                    if (g == DirectShow.DsId.SubType_YUY2)
                    {
                        Yuy2ToBgra((byte*)f.Data, f.Width * 2, dst, dstStride, f.Width, f.Height, c);
                    }
                    else if (g == DirectShow.DsId.SubType_UYVY)
                    {
                        UyvyToBgra((byte*)f.Data, f.Width * 2, dst, dstStride, f.Width, f.Height, c);
                    }
                    else if (g == DirectShow.DsId.SubType_YVYU)
                    {
                        YvyuToBgra((byte*)f.Data, f.Width * 2, dst, dstStride, f.Width, f.Height, c);
                    }
                    else if (g == DirectShow.DsId.SubType_NV12)
                    {
                        Nv12ToBgra((byte*)f.Data, f.Width, dst, dstStride, f.Width, f.Height, c);
                    }
                    else if (g == DirectShow.DsId.SubType_I420)
                    {
                        PlanarToBgra((byte*)f.Data, f.Width, dst, dstStride, f.Width, f.Height, c, false);
                    }
                    else if (g == DirectShow.DsId.SubType_YV12)
                    {
                        PlanarToBgra((byte*)f.Data, f.Width, dst, dstStride, f.Width, f.Height, c, true);
                    }
                    else if (g == DirectShow.DsId.SubType_RGB24)
                    {
                        Rgb24ToBgra((byte*)f.Data, f.Width * 3, dst, dstStride, f.Width, f.Height);
                    }
                    else if (g == DirectShow.DsId.SubType_RGB32)
                    {
                        Rgb32ToBgra((byte*)f.Data, f.Width * 4, dst, dstStride, f.Width, f.Height);
                    }
                    else if (g == DirectShow.DsId.SubType_RGB565)
                    {
                        Rgb16ToBgra((byte*)f.Data, f.Width * 2, dst, dstStride, f.Width, f.Height, false);
                    }
                    else if (g == DirectShow.DsId.SubType_RGB555)
                    {
                        Rgb16ToBgra((byte*)f.Data, f.Width * 2, dst, dstStride, f.Width, f.Height, true);
                    }
                    else
                    {
                        UnsupportedFormat = true;
                        return false;
                    }
                }

                UnsupportedFormat = false;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                try { target.UnlockBits(bd); } catch { }
            }
        }

        private bool DecodeMjpeg(VideoFrame f, Bitmap target)
        {
            try
            {
                unsafe
                {
                    // 直接用非托管内存流，省掉一次整帧拷贝
                    using (var ms = new UnmanagedMemoryStream((byte*)f.Data, f.Length))
                    using (var img = Image.FromStream(ms, false, false))
                    {
                        using (var g = Graphics.FromImage(target))
                        {
                            g.InterpolationMode = InterpolationMode.Bilinear;
                            g.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                            g.DrawImage(img, new Rectangle(0, 0, target.Width, target.Height));
                        }
                    }
                }
                UnsupportedFormat = false;
                return true;
            }
            catch
            {
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe void Pixel(byte* d, int y, int u, int v, in Coeff c)
        {
            int yy = (y - c.YOff) * c.YScale;
            int du = u - 128;
            int dv = v - 128;

            int r = (yy + c.RV * dv + 128) >> 8;
            int gg = (yy - c.GU * du - c.GV * dv + 128) >> 8;
            int b = (yy + c.BU * du + 128) >> 8;

            d[0] = (byte)(b < 0 ? 0 : b > 255 ? 255 : b);
            d[1] = (byte)(gg < 0 ? 0 : gg > 255 ? 255 : gg);
            d[2] = (byte)(r < 0 ? 0 : r > 255 ? 255 : r);
            d[3] = 255;
        }

        private static unsafe void ParallelRows(int height, Action<int> rowAction)
        {
            int threads = Math.Max(1, Environment.ProcessorCount);
            if (height < 120 || threads == 1)
            {
                for (int y = 0; y < height; y++) rowAction(y);
                return;
            }

            int chunks = Math.Min(threads, Math.Max(2, height / 60));
            System.Threading.Tasks.Parallel.For(0, chunks, chunk =>
            {
                int from = height * chunk / chunks;
                int to = height * (chunk + 1) / chunks;
                for (int y = from; y < to; y++) rowAction(y);
            });
        }

        private static unsafe void Yuy2ToBgra(byte* src, int srcStride, byte* dst, int dstStride, int w, int h, in Coeff c)
        {
            int pairs = w >> 1;
            IntPtr sp = (IntPtr)src;
            IntPtr dp = (IntPtr)dst;
            Coeff coeff = c;

            ParallelRows(h, y =>
            {
                unsafe
                {
                    byte* s = (byte*)sp + (long)y * srcStride;
                    byte* d = (byte*)dp + (long)y * dstStride;
                    for (int i = 0; i < pairs; i++)
                    {
                        int y0 = s[0], u = s[1], y1 = s[2], v = s[3];
                        s += 4;
                        Pixel(d, y0, u, v, coeff); d += 4;
                        Pixel(d, y1, u, v, coeff); d += 4;
                    }
                }
            });
        }

        private static unsafe void UyvyToBgra(byte* src, int srcStride, byte* dst, int dstStride, int w, int h, in Coeff c)
        {
            int pairs = w >> 1;
            IntPtr sp = (IntPtr)src;
            IntPtr dp = (IntPtr)dst;
            Coeff coeff = c;

            ParallelRows(h, y =>
            {
                unsafe
                {
                    byte* s = (byte*)sp + (long)y * srcStride;
                    byte* d = (byte*)dp + (long)y * dstStride;
                    for (int i = 0; i < pairs; i++)
                    {
                        int u = s[0], y0 = s[1], v = s[2], y1 = s[3];
                        s += 4;
                        Pixel(d, y0, u, v, coeff); d += 4;
                        Pixel(d, y1, u, v, coeff); d += 4;
                    }
                }
            });
        }

        private static unsafe void YvyuToBgra(byte* src, int srcStride, byte* dst, int dstStride, int w, int h, in Coeff c)
        {
            int pairs = w >> 1;
            IntPtr sp = (IntPtr)src;
            IntPtr dp = (IntPtr)dst;
            Coeff coeff = c;

            ParallelRows(h, y =>
            {
                unsafe
                {
                    byte* s = (byte*)sp + (long)y * srcStride;
                    byte* d = (byte*)dp + (long)y * dstStride;
                    for (int i = 0; i < pairs; i++)
                    {
                        int y0 = s[0], v = s[1], y1 = s[2], u = s[3];
                        s += 4;
                        Pixel(d, y0, u, v, coeff); d += 4;
                        Pixel(d, y1, u, v, coeff); d += 4;
                    }
                }
            });
        }

        private static unsafe void Nv12ToBgra(byte* src, int srcStride, byte* dst, int dstStride, int w, int h, in Coeff c)
        {
            int pairs = w >> 1;
            IntPtr sp = (IntPtr)src;
            IntPtr dp = (IntPtr)dst;
            Coeff coeff = c;
            long uvOffset = (long)srcStride * h;

            ParallelRows(h, y =>
            {
                unsafe
                {
                    byte* s = (byte*)sp + (long)y * srcStride;
                    byte* uv = (byte*)sp + uvOffset + (long)(y >> 1) * srcStride;
                    byte* d = (byte*)dp + (long)y * dstStride;
                    for (int i = 0; i < pairs; i++)
                    {
                        int u = uv[0], v = uv[1];
                        uv += 2;
                        Pixel(d, s[0], u, v, coeff); d += 4;
                        Pixel(d, s[1], u, v, coeff); d += 4;
                        s += 2;
                    }
                }
            });
        }

        private static unsafe void PlanarToBgra(byte* src, int srcStride, byte* dst, int dstStride, int w, int h, in Coeff c, bool yv12)
        {
            int ch = h >> 1;
            int chromaStride = srcStride >> 1;
            long plane1Offset = (long)srcStride * h;
            long plane2Offset = plane1Offset + (long)chromaStride * ch * 2;

            IntPtr sp = (IntPtr)src;
            IntPtr dp = (IntPtr)dst;
            Coeff coeff = c;
            long uOffset = yv12 ? plane2Offset : plane1Offset;
            long vOffset = yv12 ? plane1Offset : plane2Offset;

            ParallelRows(h, y =>
            {
                unsafe
                {
                    byte* s = (byte*)sp + (long)y * srcStride;
                    byte* uRow = (byte*)sp + uOffset + (long)(y >> 1) * chromaStride;
                    byte* vRow = (byte*)sp + vOffset + (long)(y >> 1) * chromaStride;
                    byte* d = (byte*)dp + (long)y * dstStride;
                    for (int x = 0; x < w; x++)
                    {
                        Pixel(d, s[x], uRow[x >> 1], vRow[x >> 1], coeff);
                        d += 4;
                    }
                }
            });
        }

        private static unsafe void Rgb24ToBgra(byte* src, int srcStride, byte* dst, int dstStride, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                byte* s = src + (long)y * srcStride;
                byte* d = dst + (long)y * dstStride;
                for (int x = 0; x < w; x++)
                {
                    d[0] = s[0];
                    d[1] = s[1];
                    d[2] = s[2];
                    d[3] = 255;
                    s += 3;
                    d += 4;
                }
            }
        }

        private static unsafe void Rgb32ToBgra(byte* src, int srcStride, byte* dst, int dstStride, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                byte* s = src + (long)y * srcStride;
                byte* d = dst + (long)y * dstStride;
                for (int x = 0; x < w; x++)
                {
                    d[0] = s[0];
                    d[1] = s[1];
                    d[2] = s[2];
                    d[3] = 255;
                    s += 4;
                    d += 4;
                }
            }
        }

        private static unsafe void Rgb16ToBgra(byte* src, int srcStride, byte* dst, int dstStride, int w, int h, bool is555)
        {
            for (int y = 0; y < h; y++)
            {
                byte* s = src + (long)y * srcStride;
                byte* d = dst + (long)y * dstStride;
                for (int x = 0; x < w; x++)
                {
                    int v = s[0] | (s[1] << 8);
                    int r, gg, b;
                    if (is555)
                    {
                        r = (v >> 10) & 0x1F;
                        gg = (v >> 5) & 0x1F;
                        b = v & 0x1F;
                        r = (r << 3) | (r >> 2);
                        gg = (gg << 3) | (gg >> 2);
                        b = (b << 3) | (b >> 2);
                    }
                    else
                    {
                        r = (v >> 11) & 0x1F;
                        gg = (v >> 5) & 0x3F;
                        b = v & 0x1F;
                        r = (r << 3) | (r >> 2);
                        gg = (gg << 2) | (gg >> 4);
                        b = (b << 3) | (b >> 2);
                    }
                    d[0] = (byte)b;
                    d[1] = (byte)gg;
                    d[2] = (byte)r;
                    d[3] = 255;
                    s += 2;
                    d += 4;
                }
            }
        }

        public void Dispose()
        {
            Reset();
        }
    }
}
