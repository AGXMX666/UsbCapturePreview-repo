using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using UsbCapturePreview.Media;

namespace UsbCapturePreview
{
    /// <summary>
    /// 内部测试图源：命令行加 --demo 时用它验证界面与渲染链路，不参与正常采集。
    /// </summary>
    internal sealed class SyntheticSource : IDisposable
    {
        private IntPtr _buffer;
        private int _width;
        private int _height;
        private Thread _thread;
        private volatile bool _stop;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public event Action<VideoFrame> Frame;
        public double LastGenerateMs { get; private set; }

        public void Start(int width, int height)
        {
            _width = width;
            _height = height;
            _buffer = Marshal.AllocHGlobal(width * height * 2);
            _stop = false;
            _thread = new Thread(Loop) { IsBackground = true, Name = "SyntheticSource" };
            _thread.Start();
        }

        private void Loop()
        {
            var sw = Stopwatch.StartNew();
            long frame = 0;
            while (!_stop)
            {
                double t = _clock.Elapsed.TotalSeconds;
                var genWatch = Stopwatch.StartNew();
                DrawFrame(t);
                LastGenerateMs = genWatch.Elapsed.TotalMilliseconds;

                var handler = Frame;
                if (handler != null)
                {
                    handler(new VideoFrame
                    {
                        Data = _buffer,
                        Length = _width * _height * 2,
                        SubType = DirectShow.DsId.SubType_YUY2,
                        Width = _width,
                        Height = _height,
                    });
                }

                frame++;
                long target = (long)(frame * 1000 / 30.0);
                while (!_stop)
                {
                    long wait = target - sw.ElapsedMilliseconds;
                    if (wait <= 0) break;
                    Thread.Sleep(wait > 2 ? (int)(wait - 1) : 0);
                }
            }
        }

        private void DrawFrame(double t)
        {
            int w = _width;
            int h = _height;
            int barsTop = (int)(h * 0.78);
            int stripeX = (int)((t * 300) % w);

            unsafe
            {
                byte* data = (byte*)_buffer;
                for (int y = 0; y < h; y++)
                {
                    byte* row = data + (long)y * w * 2;

                    if (y < barsTop)
                    {
                        int lum = 36 + 150 * y / Math.Max(1, barsTop);
                        for (int x = 0; x < w; x += 2)
                        {
                            row[x * 2 + 0] = (byte)lum;
                            row[x * 2 + 1] = 128;
                            row[x * 2 + 2] = (byte)lum;
                            row[x * 2 + 3] = 128;
                        }

                        int stripeWidth = Math.Max(8, w / 28);
                        for (int x = stripeX; x < stripeX + stripeWidth && x < w; x++)
                        {
                            row[x * 2 + 0] = 235;
                            row[x * 2 + 1] = 128;
                            row[x * 2 + 2] = 235;
                            row[x * 2 + 3] = 128;
                        }
                    }
                    else
                    {
                        for (int x = 0; x < w; x += 2)
                        {
                            int bar = Math.Min(7, x * 8 / w);
                            row[x * 2 + 0] = (byte)BarLum(bar);
                            row[x * 2 + 1] = (byte)BarU(bar);
                            row[x * 2 + 2] = (byte)BarLum(bar);
                            row[x * 2 + 3] = (byte)BarV(bar);
                        }
                    }
                }
            }
        }

        private static readonly int[] Lum = { 235, 210, 170, 145, 106, 81, 41, 16 };
        private static readonly int[] Cb = { 128, 16, 166, 54, 202, 90, 240, 128 };
        private static readonly int[] Cr = { 128, 146, 16, 34, 222, 240, 110, 128 };

        private static int BarLum(int i) => Lum[Math.Min(7, i)];
        private static int BarU(int i) => Cb[Math.Min(7, i)];
        private static int BarV(int i) => Cr[Math.Min(7, i)];

        public void Stop()
        {
            _stop = true;
            try { _thread?.Join(500); } catch { }
            _thread = null;
            if (_buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
            }
        }

        public void Dispose() => Stop();
    }
}
