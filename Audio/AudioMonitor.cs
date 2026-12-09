using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace UsbCapturePreview.Audio
{
    /// <summary>
    /// 采集卡音频：waveIn 取声，可选 waveOut 监听回放。
    /// 所有设备调用都在独立线程上做，界面线程不碰驱动，避免卡死。
    /// </summary>
    internal sealed class AudioMonitor : IDisposable
    {
        private const int WIM_DATA = 0x3C0;
        private const int WOM_DONE = 0x3BD;
        private const int CALLBACK_FUNCTION = 0x00030000;
        private const int CALLBACK_NULL = 0;

        private const int SampleRate = 48000;
        private const int Channels = 2;
        private const int BytesPerSecond = SampleRate * Channels * 2;
        private const int BufferMs = 40;
        private const int BufferBytes = BytesPerSecond * BufferMs / 1000;
        private const int BufferCount = 4;

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WAVEINCAPS
        {
            public ushort wMid;
            public ushort wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public uint dwFormats;
            public ushort wChannels;
            public ushort wReserved1;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        private delegate void WaveProc(IntPtr handle, uint msg, IntPtr instance, IntPtr param1, IntPtr param2);

        [DllImport("winmm.dll")] private static extern int waveInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int waveInGetDevCaps(IntPtr uDeviceID, ref WAVEINCAPS pwic, int cbwic);
        [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr phwi, int uDeviceID, ref WAVEFORMATEX pwfx, WaveProc dwCallback, IntPtr dwInstance, int fdwOpen);
        [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr hwi);
        [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr hwi, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr hwi, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr hwi);
        [DllImport("winmm.dll")] private static extern int waveInStop(IntPtr hwi);
        [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr hwi);

        [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr phwo, int uDeviceID, ref WAVEFORMATEX pwfx, WaveProc dwCallback, IntPtr dwInstance, int fdwOpen);
        [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr hwo);
        [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr hwo);

        private readonly object _sync = new object();
        private readonly ManualResetEvent _stopEvent = new ManualResetEvent(false);

        private Thread _worker;
        private volatile bool _stopping;
        private volatile bool _running;
        private volatile bool _monitor;
        private int _deviceIndex = -1;

        private WaveProc _inCallback;
        private WaveProc _outCallback;

        private IntPtr _waveIn = IntPtr.Zero;
        private IntPtr _waveOut = IntPtr.Zero;
        private readonly List<IntPtr> _inHeaders = new List<IntPtr>();
        private readonly List<IntPtr> _inData = new List<IntPtr>();
        private readonly List<IntPtr> _outHeaders = new List<IntPtr>();
        private readonly List<IntPtr> _outData = new List<IntPtr>();

        private byte[] _ring;
        private long _ringHead;
        private long _ringTail;
        private byte[] _scratch;
        private byte[] _playBuffer;

        private int _rawLevel;
        private float _level;

        public bool IsRunning => _running;
        public float Level => _level;
        public bool PlaybackActive { get; private set; }
        public string LastError { get; private set; } = "";

        // ---------- 设备 ----------

        public static List<string> DeviceNames()
        {
            var list = new List<string>();
            try
            {
                int count = waveInGetNumDevs();
                for (int i = 0; i < count; i++)
                {
                    var caps = new WAVEINCAPS();
                    if (waveInGetDevCaps((IntPtr)i, ref caps, Marshal.SizeOf<WAVEINCAPS>()) == 0)
                        list.Add(string.IsNullOrWhiteSpace(caps.szPname) ? "音频设备 " + (i + 1) : caps.szPname);
                    else
                        list.Add("音频设备 " + (i + 1));
                }
            }
            catch
            {
            }
            return list;
        }

        public static int FindDevice(string captureDeviceName)
        {
            var names = DeviceNames();
            string key = (captureDeviceName ?? string.Empty).Replace(" ", string.Empty);
            if (key.Length >= 4)
            {
                string probe = key.Substring(0, Math.Min(6, key.Length));
                for (int i = 0; i < names.Count; i++)
                {
                    string n = names[i].Replace(" ", string.Empty);
                    if (n.IndexOf(probe, StringComparison.OrdinalIgnoreCase) >= 0) return i;
                }
            }
            return names.Count > 0 ? 0 : -1;
        }

        // ---------- 生命周期 ----------

        public void Start(int deviceIndex, bool monitor)
        {
            Stop();

            _deviceIndex = deviceIndex;
            _monitor = monitor;
            LastError = "";
            _level = 0;
            _rawLevel = 0;
            _stopping = false;

            _ring = new byte[BytesPerSecond];   // 1 秒缓冲
            _ringHead = 0;
            _ringTail = 0;
            _scratch = new byte[BufferBytes];
            _stopEvent.Reset();

            _worker = new Thread(Worker) { IsBackground = true, Name = "AudioEngine" };
            _worker.Start();
        }

        public void Stop()
        {
            _stopping = true;
            _stopEvent.Set();

            var thread = _worker;
            _worker = null;
            if (thread != null && thread != Thread.CurrentThread)
            {
                // 驱动异常时最多等 1.5 秒，绝不让界面跟着卡住
                try { thread.Join(1500); } catch { }
            }

            _running = false;
            _level = 0;
            _rawLevel = 0;
        }

        private void Worker()
        {
            try
            {
                if (!OpenCapture()) return;

                if (_monitor)
                    OpenPlayback();     // 打不开就只做电平，不影响采集

                _running = true;

                while (!_stopEvent.WaitOne(50))
                {
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            finally
            {
                _running = false;
                CloseCapture();
                ClosePlayback();
            }
        }

        private WAVEFORMATEX CreateFormat()
        {
            return new WAVEFORMATEX
            {
                wFormatTag = 1,
                nChannels = Channels,
                nSamplesPerSec = SampleRate,
                nAvgBytesPerSec = BytesPerSecond,
                nBlockAlign = Channels * 2,
                wBitsPerSample = 16,
                cbSize = 0,
            };
        }

        private bool OpenCapture()
        {
            var format = CreateFormat();
            _inCallback = OnWaveIn;

            int hr = waveInOpen(out _waveIn, _deviceIndex, ref format, _inCallback, IntPtr.Zero, CALLBACK_FUNCTION);
            if (hr != 0 || _waveIn == IntPtr.Zero)
            {
                _waveIn = IntPtr.Zero;
                LastError = "打开录音设备失败 0x" + hr.ToString("X8");
                return false;
            }

            int headerSize = Marshal.SizeOf<WAVEHDR>();
            for (int i = 0; i < BufferCount; i++)
            {
                IntPtr data = Marshal.AllocHGlobal(BufferBytes);
                _inData.Add(data);

                IntPtr header = Marshal.AllocHGlobal(headerSize);
                for (int b = 0; b < headerSize; b++) Marshal.WriteByte(header, b, 0);
                var hdr = new WAVEHDR { lpData = data, dwBufferLength = BufferBytes };
                Marshal.StructureToPtr(hdr, header, false);
                _inHeaders.Add(header);

                if (waveInPrepareHeader(_waveIn, header, headerSize) != 0 || waveInAddBuffer(_waveIn, header, headerSize) != 0)
                {
                    LastError = "录音缓冲准备失败";
                    return false;
                }
            }

            if (waveInStart(_waveIn) != 0)
            {
                LastError = "启动录音失败";
                return false;
            }
            return true;
        }

        private void CloseCapture()
        {
            if (_waveIn == IntPtr.Zero)
            {
                FreeHeaders(_inHeaders, _inData);
                return;
            }

            try { waveInStop(_waveIn); } catch { }
            try { waveInReset(_waveIn); } catch { }

            int headerSize = Marshal.SizeOf<WAVEHDR>();
            foreach (var header in _inHeaders)
            {
                try { waveInUnprepareHeader(_waveIn, header, headerSize); } catch { }
                Marshal.FreeHGlobal(header);
            }
            _inHeaders.Clear();
            FreeHeaders(null, _inData);

            try { waveInClose(_waveIn); } catch { }
            _waveIn = IntPtr.Zero;
        }

        private void OpenPlayback()
        {
            var format = CreateFormat();
            _outCallback = OnWaveOut;

            int hr = waveOutOpen(out _waveOut, -1, ref format, _outCallback, IntPtr.Zero, CALLBACK_FUNCTION);
            if (hr != 0 || _waveOut == IntPtr.Zero)
            {
                _waveOut = IntPtr.Zero;
                LastError = "打开播放设备失败 0x" + hr.ToString("X8");
                return;
            }

            PlaybackActive = true;

            _playBuffer = new byte[BufferBytes];
            int headerSize = Marshal.SizeOf<WAVEHDR>();
            for (int i = 0; i < BufferCount; i++)
            {
                IntPtr data = Marshal.AllocHGlobal(BufferBytes);
                _outData.Add(data);
                for (int b = 0; b < BufferBytes; b++) Marshal.WriteByte(data, b, 0);

                IntPtr header = Marshal.AllocHGlobal(headerSize);
                for (int b = 0; b < headerSize; b++) Marshal.WriteByte(header, b, 0);
                var hdr = new WAVEHDR { lpData = data, dwBufferLength = BufferBytes };
                Marshal.StructureToPtr(hdr, header, false);
                _outHeaders.Add(header);

                if (waveOutPrepareHeader(_waveOut, header, headerSize) != 0 ||
                    waveOutWrite(_waveOut, header, headerSize) != 0)
                {
                    ClosePlayback();
                    return;
                }
            }
        }

        private void ClosePlayback()
        {
            PlaybackActive = false;
            if (_waveOut == IntPtr.Zero)
            {
                FreeHeaders(_outHeaders, _outData);
                return;
            }

            try { waveOutReset(_waveOut); } catch { }

            int headerSize = Marshal.SizeOf<WAVEHDR>();
            foreach (var header in _outHeaders)
            {
                try { waveOutUnprepareHeader(_waveOut, header, headerSize); } catch { }
                Marshal.FreeHGlobal(header);
            }
            _outHeaders.Clear();
            FreeHeaders(null, _outData);

            try { waveOutClose(_waveOut); } catch { }
            _waveOut = IntPtr.Zero;
        }

        private static void FreeHeaders(List<IntPtr> headers, List<IntPtr> data)
        {
            if (headers != null) headers.Clear();
            if (data == null) return;
            foreach (var item in data) Marshal.FreeHGlobal(item);
            data.Clear();
        }

        // ---------- 回调 ----------

        private void OnWaveIn(IntPtr handle, uint msg, IntPtr instance, IntPtr headerPtr, IntPtr user)
        {
            if (msg != WIM_DATA || headerPtr == IntPtr.Zero) return;

            try
            {
                var header = Marshal.PtrToStructure<WAVEHDR>(headerPtr);
                int length = (int)header.dwBytesRecorded;

                if (length > 0)
                {
                    if (_scratch.Length < length) _scratch = new byte[length];
                    Marshal.Copy(header.lpData, _scratch, 0, length);
                    WriteRing(_scratch, length);
                    MeasureLevel(_scratch, length);
                }

                if (!_stopping)
                    waveInAddBuffer(handle, headerPtr, Marshal.SizeOf<WAVEHDR>());
            }
            catch
            {
            }
        }

        private void OnWaveOut(IntPtr handle, uint msg, IntPtr instance, IntPtr headerPtr, IntPtr user)
        {
            if (msg != WOM_DONE || headerPtr == IntPtr.Zero) return;

            try
            {
                var header = Marshal.PtrToStructure<WAVEHDR>(headerPtr);
                int length = (int)header.dwBufferLength;

                if (_playBuffer == null || _playBuffer.Length < length) _playBuffer = new byte[length];
                ReadRing(_playBuffer, length);
                Marshal.Copy(_playBuffer, 0, header.lpData, length);

                if (!_stopping)
                    waveOutWrite(handle, headerPtr, Marshal.SizeOf<WAVEHDR>());
            }
            catch
            {
            }
        }

        private void MeasureLevel(byte[] data, int length)
        {
            int samples = length / 2;
            if (samples <= 0) return;

            double sum = 0;
            for (int i = 0; i < samples; i++)
            {
                short sample = (short)(data[i * 2] | (data[i * 2 + 1] << 8));
                double v = sample / 32768.0;
                sum += v * v;
            }

            double rms = Math.Sqrt(sum / samples);
            double db = 20 * Math.Log10(rms + 1e-7);
            int level = (int)Math.Max(0, Math.Min(100, (db + 60) / 60 * 100));
            Volatile.Write(ref _rawLevel, level);
        }

        // ---------- 环形缓冲 ----------

        private void WriteRing(byte[] data, int length)
        {
            var ring = _ring;
            if (ring == null) return;

            int capacity = ring.Length;
            long head = Interlocked.Read(ref _ringHead);
            long tail = Interlocked.Read(ref _ringTail);

            if (head - tail + length > capacity)
                tail = head - (capacity - length);   // 满了丢旧数据

            int start = (int)(head % capacity);
            int first = Math.Min(length, capacity - start);
            Buffer.BlockCopy(data, 0, ring, start, first);
            if (length > first)
                Buffer.BlockCopy(data, first, ring, 0, length - first);

            Interlocked.Exchange(ref _ringHead, head + length);
            Interlocked.Exchange(ref _ringTail, Math.Max(tail, head + length - capacity));
        }

        private void ReadRing(byte[] destination, int length)
        {
            var ring = _ring;
            int capacity = ring != null ? ring.Length : 0;
            int filled = 0;

            if (ring != null)
            {
                long head = Interlocked.Read(ref _ringHead);
                long tail = Interlocked.Read(ref _ringTail);
                long available = head - tail;
                filled = (int)Math.Min(available, length);

                if (filled > 0)
                {
                    int start = (int)(tail % capacity);
                    int first = Math.Min(filled, capacity - start);
                    Buffer.BlockCopy(ring, start, destination, 0, first);
                    if (filled > first)
                        Buffer.BlockCopy(ring, 0, destination, first, filled - first);
                    Interlocked.Exchange(ref _ringTail, tail + filled);
                }
            }

            // 欠载补静音，避免断续的爆音之外还留脏数据
            for (int i = filled; i < length; i++) destination[i] = 0;
        }

        /// <summary>界面定时器调用，做电平平滑。</summary>
        public void Tick()
        {
            int raw = Volatile.Read(ref _rawLevel);
            float target = raw / 100f;
            _level = _level * 0.72f + target * 0.28f;
            if (_level < 0.002f) _level = 0f;
        }

        public void Dispose() => Stop();
    }
}
