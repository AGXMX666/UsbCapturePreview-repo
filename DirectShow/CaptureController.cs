using System;
using System.Runtime.InteropServices;
using UsbCapturePreview.Media;

namespace UsbCapturePreview.DirectShow
{
    [ComVisible(true)]
    public sealed class SampleGrabberCallback : ISampleGrabberCB
    {
        public Action<IntPtr, int> Handler;

        public int SampleCB(double sampleTime, IntPtr sample) => 0;

        public int BufferCB(double sampleTime, IntPtr buffer, int bufferLen)
        {
            try
            {
                var h = Handler;
                if (h != null) h(buffer, bufferLen);
            }
            catch
            {
                // 回调里不能抛异常，否则会打断采集线程
            }
            return 0;
        }
    }

    /// <summary>
    /// 建立 DirectShow 采集链路：采集过滤器 -> SampleGrabber -> Null Renderer。
    /// </summary>
    public sealed class CaptureController : IDisposable
    {
        private IGraphBuilder _graph;
        private ICaptureGraphBuilder2 _builder;
        private IBaseFilter _sourceFilter;
        private IBaseFilter _grabberFilter;
        private IBaseFilter _nullRenderer;
        private ISampleGrabber _grabber;
        private IMediaControl _control;
        private IPin _sourcePin;
        private IPin _grabberInput;
        private IPin _grabberOutput;
        private IPin _rendererInput;
        private IAMStreamConfig _streamConfig;
        private IAMCrossbar _crossbar;
        private ISpecifyPropertyPages _videoPages;
        private ISpecifyPropertyPages _pinPages;
        private ISpecifyPropertyPages _crossbarPages;
        private SampleGrabberCallback _callback;

        private volatile bool _running;
        private int _width;
        private int _height;
        private Guid _subType;
        private double _fps;

        public event Action<VideoFrame> Frame;
        public event Action<Exception> Failed;

        public bool IsRunning => _running;
        public VideoDevice Device { get; private set; }
        public string LastError { get; private set; } = "";
        public int FrameWidth => _width;
        public int FrameHeight => _height;
        public Guid FrameSubType => _subType;
        public double FrameRate => _fps;

        public bool CanConfigureVideo => _videoPages != null || _pinPages != null;
        public bool CanConfigureCrossbar => _crossbarPages != null;
        public bool HasCrossbar => _crossbar != null;

        public void Start(VideoDevice device, VideoFormatCaps caps)
        {
            Stop();
            try
            {
                Build(device, caps);
                Run();
            }
            catch (Exception ex)
            {
                Stop();
                LastError = ex.Message;
                var handler = Failed;
                if (handler != null) handler(ex);
            }
        }

        private void Build(VideoDevice device, VideoFormatCaps caps)
        {
            Device = device;

            object graphObject = new FilterGraphClass();
            _graph = (IGraphBuilder)graphObject;
            _control = (IMediaControl)graphObject;

            _builder = (ICaptureGraphBuilder2)new CaptureGraphBuilder2Class();
            DsHr.Check(_builder.SetFiltergraph(_graph), "SetFiltergraph");

            _sourceFilter = DsDevices.CreateFilter(device);
            DsHr.Check(_graph.AddFilter(_sourceFilter, "Capture"), "AddFilter(Capture)");

            _sourcePin = DsPins.FindOutputPin(_sourceFilter, DsId.MediaType_Video);
            if (_sourcePin == null)
                throw new InvalidOperationException("设备没有可用的视频输出引脚");

            _streamConfig = _sourcePin as IAMStreamConfig;

            if (caps != null && _streamConfig != null)
                TrySetFormat(caps);

            _grabberFilter = (IBaseFilter)new SampleGrabberClass();
            _grabber = (ISampleGrabber)_grabberFilter;

            var request = new AM_MEDIA_TYPE
            {
                majorType = DsId.MediaType_Video,
                subType = caps != null ? caps.SubType : Guid.Empty,
                formatType = Guid.Empty,
                fixedSizeSamples = false,
                temporalCompression = false,
                cbFormat = 0,
                pbFormat = IntPtr.Zero,
            };
            _grabber.SetMediaType(ref request);
            _grabber.SetOneShot(false);
            _grabber.SetBufferSamples(false);

            DsHr.Check(_graph.AddFilter(_grabberFilter, "Grabber"), "AddFilter(Grabber)");

            _nullRenderer = (IBaseFilter)new NullRendererClass();
            DsHr.Check(_graph.AddFilter(_nullRenderer, "NullRenderer"), "AddFilter(NullRenderer)");

            _grabberInput = DsPins.FindPin(_grabberFilter, DsPins.DirInput);
            _grabberOutput = DsPins.FindPin(_grabberFilter, DsPins.DirOutput);
            _rendererInput = DsPins.FindPin(_nullRenderer, DsPins.DirInput);
            if (_grabberInput == null || _grabberOutput == null || _rendererInput == null)
                throw new InvalidOperationException("过滤器引脚不完整");

            int hr = _graph.Connect(_sourcePin, _grabberInput);
            if (hr < 0)
                hr = _graph.ConnectDirect(_sourcePin, _grabberInput, IntPtr.Zero);
            if (hr < 0)
                throw new COMException("无法连接采集引脚（该格式可能不被支持）", hr);

            hr = _graph.Connect(_grabberOutput, _rendererInput);
            if (hr < 0)
                throw new COMException("无法连接渲染引脚", hr);

            ReadNegotiatedFormat();

            _callback = new SampleGrabberCallback { Handler = OnSample };
            _grabber.SetCallback(_callback, 1);

            _videoPages = _sourceFilter as ISpecifyPropertyPages;
            _pinPages = _sourcePin as ISpecifyPropertyPages;
            FindCrossbar();
        }

        private void TrySetFormat(VideoFormatCaps caps)
        {
            if (caps.FormatData == null || caps.FormatData.Length == 0) return;

            var mt = caps.BuildMediaType();
            var handle = GCHandle.Alloc(caps.FormatData, GCHandleType.Pinned);
            try
            {
                mt.pbFormat = handle.AddrOfPinnedObject();
                mt.cbFormat = caps.FormatData.Length;
                _streamConfig.SetFormat(ref mt);
            }
            catch
            {
                // 驱动拒绝该格式时继续用设备默认
            }
            finally
            {
                handle.Free();
            }
        }

        private void ReadNegotiatedFormat()
        {
            // 取进入 SampleGrabber 的实际格式（可能经过解码器）
            if (_grabberInput != null)
            {
                var grabberType = new AM_MEDIA_TYPE();
                if (_grabberInput.ConnectionMediaType(ref grabberType) >= 0)
                {
                    _subType = grabberType.subType;
                    if (grabberType.pbFormat != IntPtr.Zero)
                    {
                        DsFormat.ParseVideoInfo(grabberType.formatType, grabberType.pbFormat, out _width, out _height, out _fps);
                        Marshal.FreeCoTaskMem(grabberType.pbFormat);
                    }
                    if (grabberType.pUnk != IntPtr.Zero) Marshal.Release(grabberType.pUnk);
                }
            }

            var mt = new AM_MEDIA_TYPE();
            int hr = _sourcePin.ConnectionMediaType(ref mt);
            if (hr >= 0)
            {
                if (_subType == Guid.Empty) _subType = mt.subType;
                if (mt.cbFormat > 0 && mt.pbFormat != IntPtr.Zero)
                {
                    DsFormat.ParseVideoInfo(mt.formatType, mt.pbFormat, out _width, out _height, out _fps);
                    Marshal.FreeCoTaskMem(mt.pbFormat);
                }
                if (mt.pUnk != IntPtr.Zero) Marshal.Release(mt.pUnk);
            }

            if (_width <= 0 || _height <= 0)
            {
                var fmt = new AM_MEDIA_TYPE();
                hr = _grabber.GetConnectedMediaType(ref fmt);
                if (hr >= 0)
                {
                    if (_subType == Guid.Empty) _subType = fmt.subType;
                    if (fmt.pbFormat != IntPtr.Zero)
                    {
                        DsFormat.ParseVideoInfo(fmt.formatType, fmt.pbFormat, out _width, out _height, out _fps);
                        Marshal.FreeCoTaskMem(fmt.pbFormat);
                    }
                    if (fmt.pUnk != IntPtr.Zero) Marshal.Release(fmt.pUnk);
                }
            }

            if (_width <= 0) _width = 640;
            if (_height <= 0) _height = 480;
        }

        /// <summary>
        /// 找 Crossbar：先看源过滤器本身，再看它输入引脚上游的过滤器。
        /// 不用 ICaptureGraphBuilder2::FindInterface，那个调用在部分驱动上会崩。
        /// </summary>
        private void FindCrossbar()
        {
            try
            {
                _crossbar = _sourceFilter as IAMCrossbar;
                _crossbarPages = _crossbar as ISpecifyPropertyPages;
                if (_crossbar != null) return;

                IEnumPins pins = null;
                if (_sourceFilter.EnumPins(out pins) < 0 || pins == null) return;

                try
                {
                    while (pins.Next(1, out IPin pin, out int fetched) == 0 && fetched == 1 && pin != null)
                    {
                        try
                        {
                            if (pin.QueryDirection(out int dir) < 0 || dir != DsPins.DirInput) continue;

                            IPin upstream = null;
                            try
                            {
                                if (pin.ConnectedTo(out upstream) < 0 || upstream == null) continue;

                                var infoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<PIN_INFO>());
                                PIN_INFO info;
                                try
                                {
                                    if (upstream.QueryPinInfo(infoPtr) < 0) continue;
                                    info = Marshal.PtrToStructure<PIN_INFO>(infoPtr);
                                }
                                finally
                                {
                                    Marshal.FreeHGlobal(infoPtr);
                                }

                                if (info.pFilter == IntPtr.Zero) continue;

                                object filter = Marshal.GetObjectForIUnknown(info.pFilter);
                                Marshal.Release(info.pFilter);

                                var crossbar = filter as IAMCrossbar;
                                if (crossbar != null)
                                {
                                    _crossbar = crossbar;
                                    _crossbarPages = filter as ISpecifyPropertyPages;
                                    return;
                                }
                            }
                            finally
                            {
                                if (upstream != null) Marshal.ReleaseComObject(upstream);
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(pin);
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(pins);
                }
            }
            catch
            {
                _crossbar = null;
                _crossbarPages = null;
            }
        }

        private void Run()
        {
            // 不用 IMediaControl（部分环境下 Run 会直接崩），逐个过滤器启动
            DsHr.Check(_nullRenderer.Run(0), "Run(null)");
            DsHr.Check(_grabberFilter.Run(0), "Run(grabber)");
            DsHr.Check(_sourceFilter.Run(0), "Run(source)");
            _running = true;
        }

        private void OnSample(IntPtr buffer, int length)
        {
            if (!_running || buffer == IntPtr.Zero || length <= 0) return;

            var frame = new VideoFrame
            {
                Data = buffer,
                Length = length,
                SubType = _subType,
                Width = _width,
                Height = _height,
            };

            var handler = Frame;
            if (handler == null) return;
            try
            {
                handler(frame);
            }
            catch
            {
                // 渲染异常不能影响采集
            }
        }

        public void Stop()
        {
            _running = false;

            try { if (_sourceFilter != null) _sourceFilter.Stop(); } catch { }
            try { if (_grabberFilter != null) _grabberFilter.Stop(); } catch { }
            try { if (_nullRenderer != null) _nullRenderer.Stop(); } catch { }
            try { if (_grabber != null) _grabber.SetCallback(null, 0); } catch { }

            ReleasePin(ref _sourcePin);
            ReleasePin(ref _grabberInput);
            ReleasePin(ref _grabberOutput);
            ReleasePin(ref _rendererInput);

            ReleaseCom(ref _streamConfig);
            ReleaseCom(ref _crossbar);
            ReleaseCom(ref _videoPages);
            ReleaseCom(ref _pinPages);
            ReleaseCom(ref _crossbarPages);
            ReleaseCom(ref _grabber);
            ReleaseCom(ref _control);
            ReleaseCom(ref _nullRenderer);
            ReleaseCom(ref _grabberFilter);
            ReleaseCom(ref _sourceFilter);
            ReleaseCom(ref _builder);
            ReleaseCom(ref _graph);

            _callback = null;
            _width = 0;
            _height = 0;
            _fps = 0;
            _subType = Guid.Empty;
        }

        public bool ShowVideoProperties(IntPtr owner)
        {
            if (_videoPages != null && PropertyPageHost.Show(owner, "视频属性", _videoPages)) return true;
            if (_pinPages != null && PropertyPageHost.Show(owner, "视频属性", _pinPages)) return true;
            return false;
        }

        public bool ShowCrossbarProperties(IntPtr owner)
        {
            if (_crossbarPages == null) return false;
            return PropertyPageHost.Show(owner, "Crossbar 属性", _crossbarPages);
        }

        public void Dispose() => Stop();

        private static void ReleasePin(ref IPin pin)
        {
            if (pin == null) return;
            var p = pin;
            pin = null;
            try { Marshal.ReleaseComObject(p); } catch { }
        }

        private static void ReleaseCom<T>(ref T obj) where T : class
        {
            if (obj == null) return;
            var o = obj;
            obj = null;
            try { Marshal.ReleaseComObject(o); } catch { }
        }
    }

    internal static class PropertyPageHost
    {
        [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)]
        private static extern int OleCreatePropertyFrame(
            IntPtr hwndOwner, int x, int y, string lpszCaption,
            int cObjects, IntPtr[] ppUnk, int cPages, IntPtr lpPageClsID,
            int lcid, int dwReserved, IntPtr lpvReserved);

        public static bool Show(IntPtr owner, string caption, object comObject)
        {
            if (comObject == null) return false;

            IntPtr unknown = IntPtr.Zero;
            CAUUID pages = default;
            try
            {
                var specify = comObject as ISpecifyPropertyPages;
                if (specify == null) return false;
                if (specify.GetPages(out pages) < 0 || pages.cElems == 0) return false;

                unknown = Marshal.GetIUnknownForObject(comObject);
                int hr = OleCreatePropertyFrame(owner, 0, 0, caption, 1, new[] { unknown },
                    (int)pages.cElems, pages.pElems, 0, 0, IntPtr.Zero);
                return hr >= 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (unknown != IntPtr.Zero) Marshal.Release(unknown);
                if (pages.pElems != IntPtr.Zero) Marshal.FreeCoTaskMem(pages.pElems);
            }
        }
    }
}
