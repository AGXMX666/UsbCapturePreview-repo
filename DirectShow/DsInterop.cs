using System;
using System.Runtime.InteropServices;

namespace UsbCapturePreview.DirectShow
{
    /// <summary>
    /// DirectShow 的 GUID 与 CLSID 常量。
    /// </summary>
    internal static class DsId
    {
        public static readonly Guid CLSID_SystemDeviceEnum = new Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86");
        public static readonly Guid CLSID_FilterGraph = new Guid("E436EBB3-524F-11CE-9F53-0020AF0BA770");
        public static readonly Guid CLSID_CaptureGraphBuilder2 = new Guid("BF87B6E1-8C27-11D0-B3F0-00AA003761C5");
        public static readonly Guid CLSID_SampleGrabber = new Guid("C1F400A0-3F08-11D3-9F0B-006008039E37");
        public static readonly Guid CLSID_NullRenderer = new Guid("C1F400A4-3F08-11D3-9F0B-006008039E37");

        public static readonly Guid IID_IBaseFilter = new Guid("56A86895-0AD4-11CE-B03A-0020AF0BA770");
        public static readonly Guid IID_IPin = new Guid("56A86891-0AD4-11CE-B03A-0020AF0BA770");
        public static readonly Guid IID_IPropertyBag = new Guid("55272A00-42CB-11CE-8135-00AA004BB851");
        public static readonly Guid IID_IAMStreamConfig = new Guid("C6E13340-30AC-11D0-A18C-00A0C9118956");
        public static readonly Guid IID_IAMCrossbar = new Guid("C6E13380-30AC-11D0-A18C-00A0C9118956");

        // 视频输入设备类别
        public static readonly Guid VideoInputDeviceCategory = new Guid("860BB310-5D01-11D0-BD3B-00A0C911CE86");
        public static readonly Guid MediaType_Video = new Guid("73646976-0000-0010-8000-00AA00389B71");

        public static readonly Guid PinCategory_Capture = new Guid("FB6C4281-0353-11D1-905F-0000C0CC16BA");
        public static readonly Guid PinCategory_Preview = new Guid("FB6C4282-0353-11D1-905F-0000C0CC16BA");

        public static readonly Guid Format_VideoInfo = new Guid("05589F80-C356-11CE-BF01-00AA0055595A");
        public static readonly Guid Format_VideoInfo2 = new Guid("F72A76A0-EB0A-11D0-ACE4-0000C0CC16BA");

        // 常见像素格式
        public static readonly Guid SubType_RGB24 = new Guid("E436EB7D-524F-11CE-9F53-0020AF0BA770");
        public static readonly Guid SubType_RGB32 = new Guid("E436EB7E-524F-11CE-9F53-0020AF0BA770");
        public static readonly Guid SubType_RGB565 = new Guid("E436EB7B-524F-11CE-9F53-0020AF0BA770");
        public static readonly Guid SubType_RGB555 = new Guid("E436EB7C-524F-11CE-9F53-0020AF0BA770");
        public static readonly Guid SubType_YUY2 = new Guid("32595559-0000-0010-8000-00AA00389B71");
        public static readonly Guid SubType_UYVY = new Guid("59565955-0000-0010-8000-00AA00389B71");
        public static readonly Guid SubType_YVYU = new Guid("55595659-0000-0010-8000-00AA00389B71");
        public static readonly Guid SubType_MJPG = new Guid("47504A4D-0000-0010-8000-00AA00389B71");
        public static readonly Guid SubType_NV12 = new Guid("3231564E-0000-0010-8000-00AA00389B71");
        public static readonly Guid SubType_I420 = new Guid("30323449-0000-0010-8000-00AA00389B71");
        public static readonly Guid SubType_YV12 = new Guid("32315659-0000-0010-8000-00AA00389B71");
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AM_MEDIA_TYPE
    {
        public Guid majorType;
        public Guid subType;
        [MarshalAs(UnmanagedType.Bool)] public bool fixedSizeSamples;
        [MarshalAs(UnmanagedType.Bool)] public bool temporalCompression;
        public int sampleSize;
        public Guid formatType;
        public IntPtr pUnk;
        public int cbFormat;
        public IntPtr pbFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CAUUID
    {
        public uint cElems;
        public IntPtr pElems;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct PIN_INFO
    {
        public IntPtr pFilter;
        public int dir;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string achName;
    }

    internal static class DsHr
    {
        public static void Check(int hr, string what)
        {
            if (hr < 0)
                Marshal.ThrowExceptionForHR(hr);
        }

        public static bool Failed(int hr) => hr < 0;
    }

    [ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ICreateDevEnum
    {
        [PreserveSig] int CreateClassEnumerator([In] ref Guid pType, out IEnumMoniker ppEnumMoniker, int dwFlags);
    }

    [ComImport, Guid("00000102-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEnumMoniker
    {
        [PreserveSig] int Next(int celt, out IMoniker rgelt, out int pceltFetched);
        [PreserveSig] int Skip(int celt);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out IEnumMoniker ppenum);
    }

    [ComImport, Guid("0000000f-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMoniker
    {
        // IPersist
        [PreserveSig] int GetClassID(out Guid pClassID);
        // IPersistStream
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load(IntPtr pStm);
        [PreserveSig] int Save(IntPtr pStm, [MarshalAs(UnmanagedType.Bool)] bool fClearDirty);
        [PreserveSig] int GetSizeMax(out long pcbSize);
        // IMoniker
        [PreserveSig] int BindToObject(IntPtr pbc, IntPtr pmkToLeft, [In] ref Guid riidResult, [MarshalAs(UnmanagedType.Interface)] out object ppvResult);
        [PreserveSig] int BindToStorage(IntPtr pbc, IntPtr pmkToLeft, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppvObj);
        [PreserveSig] int Reduce(IntPtr pmkToLeft, IntPtr dwReduceHowFar, ref IntPtr ppmkToRight, out int dwReduced);
        [PreserveSig] int ComposeWith(IntPtr pmkRight, [MarshalAs(UnmanagedType.Bool)] bool fOnlyIfNotGeneric, out IntPtr ppmkComposite);
        [PreserveSig] int Enum([MarshalAs(UnmanagedType.Bool)] bool fForward, out IntPtr ppenumMoniker);
        [PreserveSig] int IsEqual(IntPtr pmkOtherMoniker);
        [PreserveSig] int Hash(out int pdwHash);
        [PreserveSig] int IsSystemMoniker(out int pdwMksys);
    }

    [ComImport, Guid("55272A00-42CB-11CE-8135-00AA004BB851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyBag
    {
        [PreserveSig] int Read([MarshalAs(UnmanagedType.LPWStr)] string pszPropName,
                              [MarshalAs(UnmanagedType.Struct)] out object pVar,
                              IntPtr pErrorLog);
        [PreserveSig] int Write([MarshalAs(UnmanagedType.LPWStr)] string pszPropName,
                                [MarshalAs(UnmanagedType.Struct)] ref object pVar);
    }

    [ComImport, Guid("56A86895-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IBaseFilter
    {
        // IPersist
        [PreserveSig] int GetClassID(out Guid pClassID);
        // IMediaFilter
        [PreserveSig] int Stop();
        [PreserveSig] int Pause();
        [PreserveSig] int Run(long tStart);
        [PreserveSig] int GetState(int dwMilliSecsTimeout, out int filtState);
        [PreserveSig] int SetSyncSource(IntPtr pClock);
        [PreserveSig] int GetSyncSource(out IntPtr pClock);
        // IBaseFilter
        [PreserveSig] int EnumPins(out IEnumPins ppEnum);
        [PreserveSig] int FindPin([MarshalAs(UnmanagedType.LPWStr)] string id, out IPin ppPin);
        [PreserveSig] int QueryFilterInfo(IntPtr pInfo);
        [PreserveSig] int JoinFilterGraph(IntPtr pGraph, [MarshalAs(UnmanagedType.LPWStr)] string pName);
        [PreserveSig] int QueryVendorInfo(out IntPtr pVendorInfo);
    }

    [ComImport, Guid("56A86892-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEnumPins
    {
        [PreserveSig] int Next(int cPins, out IPin ppPins, out int pcFetched);
        [PreserveSig] int Skip(int cPins);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out IEnumPins ppEnum);
    }

    [ComImport, Guid("56A86891-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPin
    {
        [PreserveSig] int Connect(IPin pReceivePin, IntPtr pmt);
        [PreserveSig] int ReceiveConnection(IPin pConnector, IntPtr pmt);
        [PreserveSig] int Disconnect();
        [PreserveSig] int ConnectedTo(out IPin ppPin);
        [PreserveSig] int ConnectionMediaType(ref AM_MEDIA_TYPE pmt);
        [PreserveSig] int QueryPinInfo(IntPtr pInfo);
        [PreserveSig] int QueryDirection(out int pPinDir);
        [PreserveSig] int QueryId(out IntPtr id);
        [PreserveSig] int QueryAccept(IntPtr pmt);
        [PreserveSig] int EnumMediaTypes(out IntPtr ppEnum);
        [PreserveSig] int QueryInternalConnections(IntPtr apPin, ref int nPin);
        [PreserveSig] int EndOfStream();
        [PreserveSig] int BeginFlush();
        [PreserveSig] int EndFlush();
        [PreserveSig] int NewSegment(long tStart, long tStop, double dRate);
    }

    [ComImport, Guid("56A868B1-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMediaControl
    {
        [PreserveSig] int Run();
        [PreserveSig] int Pause();
        [PreserveSig] int Stop();
        [PreserveSig] int GetState(int msTimeout, out int pfs);
        [PreserveSig] int RenderFile([MarshalAs(UnmanagedType.LPWStr)] string strFilename);
        [PreserveSig] int AddSourceFilter([MarshalAs(UnmanagedType.LPWStr)] string strFilename, out object ppUnk);
        [PreserveSig] int SetFilterGraph(IGraphBuilder pgraph);
        [PreserveSig] int GetFilterGraph(out IGraphBuilder ppGrf);
    }

    [ComImport, Guid("56A868A9-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IGraphBuilder
    {
        // IFilterGraph
        [PreserveSig] int AddFilter(IBaseFilter pFilter, [MarshalAs(UnmanagedType.LPWStr)] string pName);
        [PreserveSig] int RemoveFilter(IBaseFilter pFilter);
        [PreserveSig] int EnumFilters(out IntPtr ppEnum);
        [PreserveSig] int FindFilterByName([MarshalAs(UnmanagedType.LPWStr)] string pName, out IBaseFilter ppFilter);
        [PreserveSig] int ConnectDirect(IPin ppinOut, IPin ppinIn, IntPtr pmt);
        [PreserveSig] int Reconnect(IPin ppin);
        [PreserveSig] int Disconnect(IPin ppin);
        [PreserveSig] int SetDefaultSyncSource();
        // IGraphBuilder
        [PreserveSig] int Connect(IPin ppinOut, IPin ppinIn);
        [PreserveSig] int Render(IPin ppinOut);
        [PreserveSig] int RenderFile([MarshalAs(UnmanagedType.LPWStr)] string lpcwstrFile, [MarshalAs(UnmanagedType.LPWStr)] string lpcwstrPlayList);
        [PreserveSig] int AddSourceFilter([MarshalAs(UnmanagedType.LPWStr)] string lpcwstrFileName, [MarshalAs(UnmanagedType.LPWStr)] string lpcwstrFilterName, out IBaseFilter ppFilter);
        [PreserveSig] int SetLogFile(IntPtr hFile);
        [PreserveSig] int Abort();
        [PreserveSig] int ShouldOperationContinue();
    }

    [ComImport, Guid("93E5A4E0-2D50-11D2-ABFA-00A0C9C6E38D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ICaptureGraphBuilder2
    {
        [PreserveSig] int SetFiltergraph(IGraphBuilder pfg);
        [PreserveSig] int GetFiltergraph(out IGraphBuilder ppfg);
        [PreserveSig] int SetOutputFileName(ref Guid pType,
                                            [MarshalAs(UnmanagedType.LPWStr)] string lpstrFile,
                                            out IBaseFilter ppf,
                                            out IntPtr ppSink);
        [PreserveSig] int FindInterface(ref Guid pCategory,
                                        ref Guid pType,
                                        IntPtr pf,
                                        ref Guid riid,
                                        out IntPtr ppint);
        [PreserveSig] int RenderStream(ref Guid pCategory,
                                       ref Guid pType,
                                       [MarshalAs(UnmanagedType.IUnknown)] object pSource,
                                       IBaseFilter pfCompressor,
                                       IBaseFilter pfRenderer);
        [PreserveSig] int ControlStream(ref Guid pCategory,
                                        ref Guid pType,
                                        IBaseFilter pFilter,
                                        long pstart,
                                        long pstop,
                                        short wStartCookie,
                                        short wStopCookie);
        [PreserveSig] int AllocCapFile([MarshalAs(UnmanagedType.LPWStr)] string lpstrFile, long dwlSize);
        [PreserveSig] int CopyCaptureFile([MarshalAs(UnmanagedType.LPWStr)] string lpwstrOld,
                                          [MarshalAs(UnmanagedType.LPWStr)] string lpwstrNew,
                                          int fAllowEscAbort,
                                          IntPtr pCallback);
        [PreserveSig] int FindPin([MarshalAs(UnmanagedType.IUnknown)] object pSource,
                                  int pindir,
                                  ref Guid pCategory,
                                  ref Guid pType,
                                  [MarshalAs(UnmanagedType.Bool)] bool fUnconnected,
                                  int num,
                                  out IPin ppPin);
    }

    [ComImport, Guid("C6E13340-30AC-11D0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAMStreamConfig
    {
        [PreserveSig] int SetFormat(ref AM_MEDIA_TYPE pmt);
        [PreserveSig] int GetFormat(out IntPtr ppmt);
        [PreserveSig] int GetNumberOfCapabilities(out int piCount, out int piSize);
        [PreserveSig] int GetStreamCaps(int iIndex, out IntPtr ppmt, IntPtr pSCC);
    }

    [ComImport, Guid("C6E13380-30AC-11D0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAMCrossbar
    {
        [PreserveSig] int get_PinCounts(out int outputPinCount, out int inputPinCount);
        [PreserveSig] int get_IsRoutedTo(int outputPinIndex, out int inputPinIndex);
        [PreserveSig] int get_CrossbarPinInfo([MarshalAs(UnmanagedType.Bool)] bool isInputPin, int pinIndex, out int pinIndexRelated, out int physicalType);
        [PreserveSig] int Route(int outputPinIndex, int inputPinIndex);
    }

    [ComImport, Guid("B196B28B-BAB4-101A-B69C-00AA00341D07"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISpecifyPropertyPages
    {
        [PreserveSig] int GetPages(out CAUUID pPages);
    }

    [ComImport, Guid("6B652FFF-11FE-4FCE-92AD-0266B5D7C78F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISampleGrabber
    {
        [PreserveSig] int SetOneShot([MarshalAs(UnmanagedType.Bool)] bool oneShot);
        [PreserveSig] int SetMediaType(ref AM_MEDIA_TYPE pType);
        [PreserveSig] int GetConnectedMediaType(ref AM_MEDIA_TYPE pType);
        [PreserveSig] int SetBufferSamples([MarshalAs(UnmanagedType.Bool)] bool bufferThem);
        [PreserveSig] int GetCurrentBuffer(ref int pBufferSize, IntPtr pBuffer);
        [PreserveSig] int GetCurrentSample(out IntPtr ppSample);
        [PreserveSig] int SetCallback(ISampleGrabberCB pCallback, int methodToCall);
    }

    [ComImport, Guid("0579154A-2B53-4994-B0D0-E773148EFF85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISampleGrabberCB
    {
        [PreserveSig] int SampleCB(double sampleTime, IntPtr sample);
        [PreserveSig] int BufferCB(double sampleTime, IntPtr buffer, int bufferLen);
    }

    // COM 组件
    [ComImport, Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86")]
    internal class SystemDeviceEnumClass { }

    [ComImport, Guid("E436EBB3-524F-11CE-9F53-0020AF0BA770")]
    internal class FilterGraphClass { }

    [ComImport, Guid("BF87B6E1-8C27-11D0-B3F0-00AA003761C5")]
    internal class CaptureGraphBuilder2Class { }

    [ComImport, Guid("C1F400A0-3F08-11D3-9F0B-006008039E37")]
    internal class SampleGrabberClass { }

    [ComImport, Guid("C1F400A4-3F08-11D3-9F0B-006008039E37")]
    internal class NullRendererClass { }
}
