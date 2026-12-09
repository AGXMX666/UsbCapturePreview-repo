using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace UsbCapturePreview.DirectShow
{
    internal static class DsFormat
    {
        public static string NameOf(Guid subType)
        {
            if (subType == DsId.SubType_MJPG) return "MJPG";
            if (subType == DsId.SubType_YUY2) return "YUY2";
            if (subType == DsId.SubType_UYVY) return "UYVY";
            if (subType == DsId.SubType_YVYU) return "YVYU";
            if (subType == DsId.SubType_NV12) return "NV12";
            if (subType == DsId.SubType_I420) return "I420";
            if (subType == DsId.SubType_YV12) return "YV12";
            if (subType == DsId.SubType_RGB24) return "RGB24";
            if (subType == DsId.SubType_RGB32) return "RGB32";
            if (subType == DsId.SubType_RGB565) return "RGB565";
            if (subType == DsId.SubType_RGB555) return "RGB555";
            if (subType == Guid.Empty) return "任意";
            return subType.ToString("B").Substring(1, 8).ToUpperInvariant();
        }

        public static bool IsCompressed(Guid subType) => subType == DsId.SubType_MJPG;

        public static bool IsRgb(Guid subType) =>
            subType == DsId.SubType_RGB24 || subType == DsId.SubType_RGB32 ||
            subType == DsId.SubType_RGB565 || subType == DsId.SubType_RGB555;

        public static bool IsYuv(Guid subType) =>
            subType == DsId.SubType_YUY2 || subType == DsId.SubType_UYVY || subType == DsId.SubType_YVYU ||
            subType == DsId.SubType_NV12 || subType == DsId.SubType_I420 || subType == DsId.SubType_YV12;

        /// <summary>从 VIDEOINFOHEADER / VIDEOINFOHEADER2 读尺寸和帧率。</summary>
        public static void ParseVideoInfo(Guid formatType, IntPtr pbFormat, out int width, out int height, out double fps)
        {
            width = 0;
            height = 0;
            fps = 0;
            if (pbFormat == IntPtr.Zero) return;

            int bmiOffset = formatType == DsId.Format_VideoInfo2 ? 72 : 48;
            try
            {
                long avg = Marshal.ReadInt64(pbFormat, 40);
                if (avg > 0) fps = 10000000.0 / avg;
                width = Marshal.ReadInt32(pbFormat, bmiOffset + 4);
                height = Math.Abs(Marshal.ReadInt32(pbFormat, bmiOffset + 8));
            }
            catch
            {
                // 格式块不可读时保持 0，由调用方决定是否忽略
            }
        }
    }

    public sealed class VideoFormatCaps
    {
        public Guid MajorType;
        public Guid SubType;
        public Guid FormatType;
        public int SampleSize;
        public byte[] FormatData;

        public int Width;
        public int Height;
        public double Fps;

        public string FormatName => DsFormat.NameOf(SubType);

        public string Key => Width + "x" + Height + "@" + Fps.ToString("0.###") + "_" + FormatName;

        internal AM_MEDIA_TYPE BuildMediaType()
        {
            var mt = new AM_MEDIA_TYPE
            {
                majorType = MajorType,
                subType = SubType,
                formatType = FormatType,
                fixedSizeSamples = true,
                temporalCompression = DsFormat.IsCompressed(SubType),
                sampleSize = SampleSize,
                cbFormat = FormatData != null ? FormatData.Length : 0,
            };
            return mt;
        }
    }
}
