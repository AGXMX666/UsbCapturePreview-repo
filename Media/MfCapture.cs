using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using UsbCapturePreview.DirectShow;

namespace UsbCapturePreview.Media
{
    /// <summary>
    /// Media Foundation 采集通道。DirectShow 打不开设备时用它拿到原始帧，
    /// 格式选择、颜色转换仍复用同一套渲染代码。
    /// </summary>
    internal sealed class MfCapture : IDisposable
    {
        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr reserved, int coInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        private static int _mfUsers;
        private static readonly object MfSync = new object();
        private static readonly Dictionary<string, int> RotationCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim(false);
        private readonly object _sync = new object();

        private Thread _thread;
        private volatile bool _stop;
        private volatile bool _running;
        private volatile IMFSourceReader _reader;

        private string _deviceName;
        private string _devicePath;
        private FormatOption _option;

        private volatile int _width;
        private volatile int _height;
        private volatile int _rotation;
        private Guid _subType = Guid.Empty;

        public event Action<VideoFrame> Frame;

        public bool IsRunning => _running;
        public string LastError { get; private set; } = "";
        public string ActiveFormatName { get; private set; } = "";
        public int Rotation => _rotation;
        public int FrameWidth => _width;
        public int FrameHeight => _height;

        public static void Startup()
        {
            lock (MfSync)
            {
                if (_mfUsers++ == 0)
                {
                    try { MfApi.MFStartup(MfId.MF_VERSION, 0); } catch { }
                }
            }
        }

        public static void Shutdown()
        {
            lock (MfSync)
            {
                if (_mfUsers > 0 && --_mfUsers == 0)
                {
                    try { MfApi.MFShutdown(); } catch { }
                }
            }
        }

        public bool Start(VideoDevice device, FormatOption option)
        {
            Stop();

            _deviceName = device?.Name ?? "";
            _devicePath = device?.DevicePath;
            _option = option;
            _stop = false;
            _running = false;
            _width = 0;
            _height = 0;
            _rotation = 0;
            _subType = Guid.Empty;
            LastError = "";
            _ready.Reset();

            _thread = new Thread(Run) { IsBackground = true, Name = "MfCapture" };
            _thread.Start();

            bool ok = _ready.Wait(6000);
            if (!ok)
            {
                LastError = "打开 Media Foundation 设备超时";
                Stop();
                return false;
            }

            if (!_running && string.IsNullOrEmpty(LastError))
                LastError = "Media Foundation 无法打开该设备";

            return _running;
        }

        private void Run()
        {
            CoInitializeEx(IntPtr.Zero, 0);
            IMFMediaSource source = null;
            IMFAttributes readerAttrs = null;
            IMFSourceReader reader = null;
            try
            {
                Startup();

                source = CreateSource(_deviceName, _devicePath);
                if (source == null)
                {
                    LastError = "Media Foundation 中找不到设备";
                    return;
                }

                MfApi.MFCreateAttributes(out readerAttrs, 0);
                int hr = MfApi.MFCreateSourceReaderFromMediaSource(source, readerAttrs, out reader);
                if (hr < 0 || reader == null)
                {
                    LastError = "创建 Source Reader 失败 0x" + hr.ToString("X8");
                    return;
                }

                SelectNativeType(reader, _option);
                ReadCurrentInfo(reader);

                ActiveFormatName = DsFormat.NameOf(_subType);
                _reader = reader;
                _running = true;

                ReadLoop(reader);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            finally
            {
                _running = false;
                _ready.Set();

                try { if (reader != null) Marshal.ReleaseComObject(reader); } catch { }
                try { if (readerAttrs != null) Marshal.ReleaseComObject(readerAttrs); } catch { }
                try { if (source != null) Marshal.ReleaseComObject(source); } catch { }
                Shutdown();
                CoUninitialize();
            }
        }

        private void ReadLoop(IMFSourceReader reader)
        {
            while (!_stop)
            {
                int hr = reader.ReadSample(MfId.MF_SOURCE_READER_FIRST_VIDEO_STREAM, 0,
                    out int actualStream, out int flags, out long timestamp, out IMFSample sample);

                if (_stop) break;

                if (hr < 0)
                {
                    LastError = "读取画面失败 0x" + hr.ToString("X8");
                    break;
                }

                if ((flags & MfId.MF_SOURCE_READERF_ENDOFSTREAM) != 0) break;
                if (sample == null) continue;

                try
                {
                    if (sample.ConvertToContiguousBuffer(out IMFMediaBuffer buffer) < 0 || buffer == null)
                        continue;

                    try
                    {
                        if (buffer.Lock(out IntPtr data, out int maxLength, out int length) < 0)
                            continue;

                        try
                        {
                            var handler = Frame;
                            if (handler != null && length > 0)
                            {
                                handler(new VideoFrame
                                {
                                    Data = data,
                                    Length = length,
                                    SubType = _subType,
                                    Width = _width,
                                    Height = _height,
                                });
                            }
                        }
                        finally
                        {
                            buffer.Unlock();
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(buffer);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(sample);
                }
            }
        }

        private void SelectNativeType(IMFSourceReader reader, FormatOption option)
        {
            if (option == null) return;

            IMFMediaType best = null;
            double bestScore = double.MaxValue;

            for (int i = 0; ; i++)
            {
                int hr = reader.GetNativeMediaType(MfId.MF_SOURCE_READER_FIRST_VIDEO_STREAM, i, out IMFMediaType type);
                if (hr < 0 || type == null) break;

                int width, height;
                double fps;
                Guid subType;
                GetTypeInfo(type, out width, out height, out fps, out subType);

                double score = 100000;
                if (width == option.Width && height == option.Height) score = 0;
                if (subType == ToMfSubType(option.FormatName)) score -= 50;
                score += Math.Abs(fps - option.Fps);

                if (score < bestScore)
                {
                    bestScore = score;
                    if (best != null) Marshal.ReleaseComObject(best);
                    best = type;
                }
                else
                {
                    Marshal.ReleaseComObject(type);
                }
            }

            if (best != null)
            {
                // Source Reader 的 SetCurrentMediaType 是两参数版本（dwStreamIndex, pMediaType）
                reader.SetCurrentMediaType(MfId.MF_SOURCE_READER_FIRST_VIDEO_STREAM, best);
                Marshal.ReleaseComObject(best);
            }
        }

        private void ReadCurrentInfo(IMFSourceReader reader)
        {
            int hr = reader.GetCurrentMediaType(MfId.MF_SOURCE_READER_FIRST_VIDEO_STREAM, out IMFMediaType type);
            if (hr < 0 || type == null) return;

            try
            {
                int width, height;
                double fps;
                Guid subType;
                GetTypeInfo(type, out width, out height, out fps, out subType);

                _width = width;
                _height = height;
                _subType = subType;

                Guid key = MfId.MF_MT_VIDEO_ROTATION;
                if (type.GetUINT32(ref key, out int rotation) >= 0)
                    _rotation = NormalizeRotation(rotation);

                if (_width <= 0 || _height <= 0)
                {
                    _width = 1920;
                    _height = 1080;
                }
            }
            finally
            {
                Marshal.ReleaseComObject(type);
            }
        }

        private static void GetTypeInfo(IMFMediaType type, out int width, out int height, out double fps, out Guid subType)
        {
            width = 0;
            height = 0;
            fps = 0;
            subType = Guid.Empty;

            Guid sizeKey = MfId.MF_MT_FRAME_SIZE;
            if (type.GetUINT64(ref sizeKey, out ulong size) >= 0)
            {
                width = (int)(size >> 32);
                height = (int)(size & 0xFFFFFFFF);
            }

            Guid rateKey = MfId.MF_MT_FRAME_RATE;
            if (type.GetUINT64(ref rateKey, out ulong rate) >= 0)
            {
                long num = (long)(rate >> 32);
                long den = (long)(rate & 0xFFFFFFFF);
                if (den > 0) fps = (double)num / den;
            }
            if (fps <= 0.01) fps = 30;

            Guid subKey = MfId.MF_MT_SUBTYPE;
            type.GetGUID(ref subKey, out subType);
        }

        private static int NormalizeRotation(int value)
        {
            int v = ((value % 360) + 360) % 360;
            if (Math.Abs(v - 90) < 5) return 90;
            if (Math.Abs(v - 180) < 5) return 180;
            if (Math.Abs(v - 270) < 5) return 270;
            return 0;
        }

        private static Guid ToMfSubType(string name)
        {
            switch (name)
            {
                case "MJPG": return MfId.MFVideoFormat_MJPG;
                case "YUY2": return MfId.MFVideoFormat_YUY2;
                case "UYVY": return MfId.MFVideoFormat_UYVY;
                case "NV12": return MfId.MFVideoFormat_NV12;
                case "I420": return MfId.MFVideoFormat_I420;
                case "YV12": return MfId.MFVideoFormat_YV12;
                case "RGB24": return MfId.MFVideoFormat_RGB24;
                case "RGB32": return MfId.MFVideoFormat_RGB32;
                default: return Guid.Empty;
            }
        }

        private static IMFMediaSource CreateSource(string friendlyName, string dshowPath = null)
        {
            IMFAttributes attributes = null;
            IntPtr arrayPtr = IntPtr.Zero;
            try
            {
                if (MfApi.MFCreateAttributes(out attributes, 2) < 0) return null;

                Guid typeKey = MfId.MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE;
                Guid videoGuid = MfId.MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID;
                attributes.SetGUID(ref typeKey, ref videoGuid);

                if (MfApi.MFEnumDeviceSources(attributes, out arrayPtr, out int count) < 0) return null;

                for (int i = 0; i < count; i++)
                {
                    IntPtr activatePtr = Marshal.ReadIntPtr(arrayPtr, i * IntPtr.Size);
                    if (activatePtr == IntPtr.Zero) continue;

                    IMFActivate activate = null;
                    try
                    {
                        activate = (IMFActivate)Marshal.GetObjectForIUnknown(activatePtr);

                        string name = GetFriendlyName(activate);
                        if (!string.Equals(name?.Trim(), friendlyName?.Trim(), StringComparison.OrdinalIgnoreCase))
                            continue;

                        Guid iid = MfId.IID_IMFMediaSource;
                        if (activate.ActivateObject(ref iid, out IntPtr sourcePtr) >= 0 && sourcePtr != IntPtr.Zero)
                        {
                            var source = (IMFMediaSource)Marshal.GetObjectForIUnknown(sourcePtr);
                            Marshal.Release(sourcePtr);
                            return source;
                        }
                    }
                    finally
                    {
                        if (activate != null) Marshal.ReleaseComObject(activate);
                        Marshal.Release(activatePtr);
                    }
                }
            }
            finally
            {
                if (arrayPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(arrayPtr);
                if (attributes != null) Marshal.ReleaseComObject(attributes);
            }

            // 枚举失败时，按设备路径直接创建设备源
            return CreateSourceFromLink(BuildSymbolicLink(dshowPath));
        }

        private static IMFMediaSource CreateSourceFromLink(string link)
        {
            if (string.IsNullOrEmpty(link)) return null;

            IMFAttributes attributes = null;
            try
            {
                if (MfApi.MFCreateAttributes(out attributes, 2) < 0) return null;

                Guid typeKey = MfId.MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE;
                Guid videoGuid = MfId.MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID;
                Guid linkKey = MfId.MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK;

                attributes.SetGUID(ref typeKey, ref videoGuid);
                attributes.SetString(ref linkKey, link);

                if (MfApi.MFCreateDeviceSource(attributes, out IMFMediaSource source) >= 0 && source != null)
                    return source;
            }
            catch
            {
            }
            finally
            {
                if (attributes != null) Marshal.ReleaseComObject(attributes);
            }
            return null;
        }

        private static string GetFriendlyName(IMFActivate activate)
        {
            Guid key = MfId.MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME;
            if (activate.GetAllocatedString(ref key, out IntPtr text, out int length) < 0 || text == IntPtr.Zero)
                return null;

            try
            {
                return Marshal.PtrToStringUni(text);
            }
            finally
            {
                Marshal.FreeCoTaskMem(text);
            }
        }

        public static string Diagnostics { get; private set; } = "";

        private static string BuildSymbolicLink(string dshowPath)
        {
            if (string.IsNullOrEmpty(dshowPath)) return null;

            string link = dshowPath;
            const string dshowGuid = "{65e8773d-8f56-11d0-a3b9-00a0c9223196}";
            const string mfGuid = "{e5323777-f976-4f5b-9b55-b94699c46e44}";
            link = link.Replace(dshowGuid, mfGuid);
            link = link.Replace(dshowGuid.ToUpperInvariant(), mfGuid);
            if (link.EndsWith("\\global", StringComparison.OrdinalIgnoreCase))
                link = link.Substring(0, link.Length - "\\global".Length) + "\\GLOBAL";
            return link;
        }

        public static List<string> ListDeviceNames(string dshowDevicePath = null)
        {
            var names = new List<string>();
            var diag = new System.Text.StringBuilder();
            Startup();
            IMFAttributes attributes = null;
            IntPtr arrayPtr = IntPtr.Zero;
            try
            {
                int hr = MfApi.MFCreateAttributes(out attributes, 2);
                diag.Append("attrs=0x").Append(hr.ToString("X8")).Append(' ');
                if (hr < 0) return names;

                Guid typeKey = MfId.MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE;
                Guid videoGuid = MfId.MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID;
                hr = attributes.SetGUID(ref typeKey, ref videoGuid);
                diag.Append("setguid=0x").Append(hr.ToString("X8")).Append(' ');

                // 自检：属性存储读写是否正常
                Guid probeKey = MfId.MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME;
                int setStr = attributes.SetString(ref probeKey, "probe");
                int getStr = attributes.GetAllocatedString(ref probeKey, out IntPtr probeText, out int probeLen);
                string probeValue = probeText != IntPtr.Zero ? Marshal.PtrToStringUni(probeText) : "(null)";
                if (probeText != IntPtr.Zero) Marshal.FreeCoTaskMem(probeText);
                attributes.DeleteItem(ref probeKey);
                diag.Append("probe[set=0x").Append(setStr.ToString("X8")).Append(" get=0x").Append(getStr.ToString("X8"))
                    .Append(" val=").Append(probeValue).Append("] ");

                hr = MfApi.MFEnumDeviceSources(attributes, out arrayPtr, out int count);
                diag.Append("enum=0x").Append(hr.ToString("X8")).Append(" count=").Append(count).Append(' ');

                Guid readBack;
                if (attributes.GetGUID(ref typeKey, out readBack) == 0)
                    diag.Append("guidok=").Append(readBack == videoGuid).Append(' ');

                if (hr < 0)
                {
                    // 直接按符号链接创建设备源，绕过枚举
                    string link = BuildSymbolicLink(dshowDevicePath);
                    diag.Append("link=").Append(link ?? "(null)").Append(' ');
                    if (link != null)
                    {
                        IMFAttributes linkAttrs = null;
                        try
                        {
                            MfApi.MFCreateAttributes(out linkAttrs, 2);
                            Guid linkKey = MfId.MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK;
                            linkAttrs.SetGUID(ref typeKey, ref videoGuid);
                            linkAttrs.SetString(ref linkKey, link);
                            int srcHr = MfApi.MFCreateDeviceSource(linkAttrs, out IMFMediaSource source);
                            diag.Append("createsource=0x").Append(srcHr.ToString("X8")).Append(' ');
                            if (srcHr >= 0 && source != null)
                            {
                                names.Add("source-ok:" + link);
                                Marshal.ReleaseComObject(source);
                            }
                        }
                        finally
                        {
                            if (linkAttrs != null) Marshal.ReleaseComObject(linkAttrs);
                        }
                    }
                    return names;
                }

                for (int i = 0; i < count; i++)
                {
                    IntPtr activatePtr = Marshal.ReadIntPtr(arrayPtr, i * IntPtr.Size);
                    if (activatePtr == IntPtr.Zero) continue;

                    IMFActivate activate = null;
                    try
                    {
                        activate = (IMFActivate)Marshal.GetObjectForIUnknown(activatePtr);
                        names.Add(GetFriendlyName(activate) ?? "(no name)");
                    }
                    catch (Exception ex)
                    {
                        diag.Append("activate ").Append(i).Append(": ").Append(ex.GetType().Name).Append(' ');
                    }
                    finally
                    {
                        if (activate != null) Marshal.ReleaseComObject(activate);
                        Marshal.Release(activatePtr);
                    }
                }
            }
            catch (Exception ex)
            {
                diag.Append("fatal: ").Append(ex);
            }
            finally
            {
                if (arrayPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(arrayPtr);
                if (attributes != null) Marshal.ReleaseComObject(attributes);
                Shutdown();
                Diagnostics = diag.ToString();
            }
            return names;
        }

        public static List<FormatOption> QueryFormats(VideoDevice device)
        {
            var list = new List<FormatOption>();
            if (device == null) return list;

            Startup();
            IMFMediaSource source = null;
            IMFAttributes attributes = null;
            IMFSourceReader reader = null;
            try
            {
                source = CreateSource(device.Name);
                if (source == null) return list;

                MfApi.MFCreateAttributes(out attributes, 0);
                if (MfApi.MFCreateSourceReaderFromMediaSource(source, attributes, out reader) < 0 || reader == null)
                    return list;

                for (int i = 0; ; i++)
                {
                    int hr = reader.GetNativeMediaType(MfId.MF_SOURCE_READER_FIRST_VIDEO_STREAM, i, out IMFMediaType type);
                    if (hr < 0 || type == null) break;

                    try
                    {
                        GetTypeInfo(type, out int width, out int height, out double fps, out Guid subType);
                        if (width <= 0 || height <= 0) continue;

                        string name = DsFormat.NameOf(subType);
                        if (name == "任意") continue;

                        list.Add(new FormatOption
                        {
                            Width = width,
                            Height = height,
                            Fps = Math.Round(fps, 2),
                            FormatName = name,
                        });
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(type);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                try { if (reader != null) Marshal.ReleaseComObject(reader); } catch { }
                try { if (attributes != null) Marshal.ReleaseComObject(attributes); } catch { }
                try { if (source != null) Marshal.ReleaseComObject(source); } catch { }
                Shutdown();
            }

            return list;
        }

        public static int QueryRotation(VideoDevice device)
        {
            if (device == null || string.IsNullOrEmpty(device.Name)) return 0;

            lock (RotationCache)
            {
                if (RotationCache.TryGetValue(device.Name, out int cached)) return cached;
            }

            int rotation = 0;
            Startup();
            IMFMediaSource source = null;
            IMFAttributes attributes = null;
            IMFSourceReader reader = null;
            try
            {
                source = CreateSource(device.Name);
                if (source == null) return 0;

                MfApi.MFCreateAttributes(out attributes, 0);
                if (MfApi.MFCreateSourceReaderFromMediaSource(source, attributes, out reader) < 0 || reader == null)
                    return 0;

                if (reader.GetCurrentMediaType(MfId.MF_SOURCE_READER_FIRST_VIDEO_STREAM, out IMFMediaType type) >= 0 && type != null)
                {
                    try
                    {
                        Guid key = MfId.MF_MT_VIDEO_ROTATION;
                        if (type.GetUINT32(ref key, out int value) >= 0)
                            rotation = NormalizeRotation(value);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(type);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                try { if (reader != null) Marshal.ReleaseComObject(reader); } catch { }
                try { if (attributes != null) Marshal.ReleaseComObject(attributes); } catch { }
                try { if (source != null) Marshal.ReleaseComObject(source); } catch { }
                Shutdown();
            }

            lock (RotationCache)
            {
                RotationCache[device.Name] = rotation;
            }
            return rotation;
        }

        public void Stop()
        {
            _stop = true;

            var reader = _reader;
            if (reader != null)
            {
                try { reader.Flush(MfId.MF_SOURCE_READER_FIRST_VIDEO_STREAM); } catch { }
            }

            var thread = _thread;
            if (thread != null)
            {
                try { thread.Join(2500); } catch { }
            }

            _thread = null;
            _reader = null;
            _running = false;
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
