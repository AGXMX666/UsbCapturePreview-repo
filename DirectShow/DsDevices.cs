using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace UsbCapturePreview.DirectShow
{
    public sealed class VideoDevice
    {
        public string Name;
        public string DevicePath;
        internal IMoniker Moniker;

        public override string ToString() => Name ?? "(未命名设备)";
    }

    internal static class DsDevices
    {
        public static List<VideoDevice> EnumerateVideoDevices()
        {
            var result = new List<VideoDevice>();
            ICreateDevEnum devEnum = null;
            IEnumMoniker enumMoniker = null;
            try
            {
                devEnum = (ICreateDevEnum)new SystemDeviceEnumClass();
                Guid category = DsId.VideoInputDeviceCategory;
                int hr = devEnum.CreateClassEnumerator(ref category, out enumMoniker, 0);
                if (hr != 0 || enumMoniker == null)
                    return result;

                while (true)
                {
                    hr = enumMoniker.Next(1, out IMoniker moniker, out int fetched);
                    if (hr < 0 || fetched == 0 || moniker == null)
                        break;

                    var dev = ReadMoniker(moniker);
                    if (dev != null) result.Add(dev);
                }
            }
            finally
            {
                Release(enumMoniker);
                Release(devEnum);
            }
            return result;
        }

        private static VideoDevice ReadMoniker(IMoniker moniker)
        {
            IPropertyBag bag = null;
            try
            {
                Guid iid = DsId.IID_IPropertyBag;
                int hr = moniker.BindToStorage(IntPtr.Zero, IntPtr.Zero, ref iid, out object bagObj);
                if (hr < 0 || bagObj == null)
                {
                    Release(moniker);
                    return null;
                }

                bag = (IPropertyBag)bagObj;
                string name = ReadString(bag, "FriendlyName") ?? ReadString(bag, "Description");
                string path = ReadString(bag, "DevicePath");

                return new VideoDevice
                {
                    Name = string.IsNullOrWhiteSpace(name) ? "(未命名设备)" : name,
                    DevicePath = path,
                    Moniker = moniker,
                };
            }
            catch
            {
                Release(moniker);
                return null;
            }
            finally
            {
                Release(bag);
            }
        }

        private static string ReadString(IPropertyBag bag, string name)
        {
            try
            {
                int hr = bag.Read(name, out object value, IntPtr.Zero);
                if (hr < 0 || value == null) return null;
                return value as string;
            }
            catch
            {
                return null;
            }
        }

        public static IBaseFilter CreateFilter(VideoDevice device)
        {
            Guid iid = DsId.IID_IBaseFilter;
            int hr = device.Moniker.BindToObject(IntPtr.Zero, IntPtr.Zero, ref iid, out object obj);
            if (hr < 0 || obj == null)
                throw new COMException("无法创建设备过滤器 0x" + hr.ToString("X8"), hr);
            return (IBaseFilter)obj;
        }

        /// <summary>读取设备的输出格式列表（分辨率 / 帧率 / 像素格式）。</summary>
        public static List<VideoFormatCaps> QueryCaps(VideoDevice device)
        {
            var caps = new List<VideoFormatCaps>();
            IBaseFilter filter = null;
            IPin pin = null;
            try
            {
                filter = CreateFilter(device);
                pin = DsPins.FindOutputPin(filter, DsId.MediaType_Video);
                if (pin == null) return caps;

                if (!(pin is IAMStreamConfig config)) return caps;

                int hr = config.GetNumberOfCapabilities(out int count, out int size);
                if (hr < 0 || count <= 0) return caps;

                IntPtr scc = Marshal.AllocHGlobal(Math.Max(size, 1));
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        hr = config.GetStreamCaps(i, out IntPtr pmt, scc);
                        if (hr < 0 || pmt == IntPtr.Zero) continue;

                        var mt = Marshal.PtrToStructure<AM_MEDIA_TYPE>(pmt);
                        var item = new VideoFormatCaps
                        {
                            MajorType = mt.majorType,
                            SubType = mt.subType,
                            FormatType = mt.formatType,
                            SampleSize = mt.sampleSize,
                        };

                        DsFormat.ParseVideoInfo(item.FormatType, mt.pbFormat, out item.Width, out item.Height, out item.Fps);

                        if (mt.cbFormat > 0 && mt.pbFormat != IntPtr.Zero)
                        {
                            item.FormatData = new byte[mt.cbFormat];
                            Marshal.Copy(mt.pbFormat, item.FormatData, 0, mt.cbFormat);
                        }

                        if (mt.pbFormat != IntPtr.Zero) Marshal.FreeCoTaskMem(mt.pbFormat);
                        if (mt.pUnk != IntPtr.Zero) Marshal.Release(mt.pUnk);
                        Marshal.FreeCoTaskMem(pmt);

                        if (item.Width <= 0 || item.Height <= 0) continue;
                        if (item.Fps <= 0.01) item.Fps = 30.0;
                        caps.Add(item);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(scc);
                }
            }
            catch
            {
                // 个别驱动取能力时会失败，按“无自定义格式”处理
            }
            finally
            {
                Release(pin);
                Release(filter);
            }
            return caps;
        }

        private static void Release(object obj)
        {
            if (obj == null) return;
            try { Marshal.ReleaseComObject(obj); } catch { }
        }
    }

    internal static class DsPins
    {
        public const int DirInput = 0;
        public const int DirOutput = 1;

        public static IPin FindOutputPin(IBaseFilter filter, Guid mediaType)
        {
            IEnumPins pins = null;
            try
            {
                if (filter.EnumPins(out pins) < 0 || pins == null) return null;

                while (pins.Next(1, out IPin pin, out int fetched) == 0 && fetched == 1 && pin != null)
                {
                    if (pin.QueryDirection(out int dir) < 0 || dir != DirOutput)
                    {
                        Release(pin);
                        continue;
                    }
                    return pin;
                }
            }
            finally
            {
                Release(pins);
            }
            return null;
        }

        public static IPin FindPin(IBaseFilter filter, int direction)
        {
            IEnumPins pins = null;
            try
            {
                if (filter.EnumPins(out pins) < 0 || pins == null) return null;

                while (pins.Next(1, out IPin pin, out int fetched) == 0 && fetched == 1 && pin != null)
                {
                    if (pin.QueryDirection(out int dir) < 0 || dir != direction)
                    {
                        Release(pin);
                        continue;
                    }
                    return pin;
                }
            }
            finally
            {
                Release(pins);
            }
            return null;
        }

        private static void Release(object obj)
        {
            if (obj == null) return;
            try { Marshal.ReleaseComObject(obj); } catch { }
        }
    }
}
