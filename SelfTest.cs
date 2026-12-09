using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using UsbCapturePreview.DirectShow;
using UsbCapturePreview.Media;

namespace UsbCapturePreview
{
    /// <summary>
    /// 鏃犵晫闈㈣嚜妫€锛氭灇涓捐澶囥€佸彇鏍煎紡銆佽窇涓€灏忔閲囬泦銆佽惤涓€寮?PNG銆傜敤浜庨獙璇侀噰闆嗛摼璺€?    /// 鍛戒护琛岋細UsbCapturePreview.exe --selftest [杈撳嚭鐩綍]
    /// </summary>
    internal static class SelfTest
    {
        public static void Run(string[] args)
        {
            var sb = new StringBuilder();
            string outDir = args.Length > 1 ? args[1] : AppContext.BaseDirectory;

            try
            {
                var devices = DsDevices.EnumerateVideoDevices();
                sb.AppendLine("devices=" + devices.Count);
                foreach (var d in devices)
                    sb.AppendLine("  - " + d.Name + " | " + d.DevicePath);

                if (devices.Count == 0)
                {
                    Finish(sb, outDir, null);
                    return;
                }

                var dev = devices[0];
                foreach (var d in devices)
                {
                    try
                    {
                        var f = DsDevices.CreateFilter(d);
                        sb.AppendLine("bind ok: " + d.Name);
                        if (f != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(f);
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine("bind fail: " + d.Name + " -> " + ex.Message);
                    }
                }
                var caps = DsDevices.QueryCaps(dev);
                sb.AppendLine("audiobind=" + AudioProbe());
                sb.AppendLine("mfdevices=" + string.Join(" | ", MfCapture.ListDeviceNames(dev.DevicePath)));
                sb.AppendLine("mfdiag=" + MfCapture.Diagnostics);
                sb.AppendLine("mfrotation=" + MfCapture.QueryRotation(dev));
                sb.AppendLine("mfformats=" + string.Join(" | ", MfCapture.QueryFormats(dev).Select(f => f.ResolutionLabel + " " + f.FpsLabel + " " + f.FormatName)));
                sb.AppendLine("caps=" + caps.Count);
                foreach (var c in caps)
                    sb.AppendLine("  " + c.Width + "x" + c.Height + " " + c.Fps.ToString("0.###") + " " + c.FormatName + " len=" + (c.FormatData?.Length ?? 0));

                VideoFormatCaps pick = null;
                foreach (var c in caps)
                {
                    if (c.Width == 1920 && c.Height == 1080 && c.FormatName == "MJPG")
                    {
                        pick = c;
                        break;
                    }
                }
                if (pick == null && caps.Count > 0) pick = caps[0];
                sb.AppendLine("pick=" + (pick != null ? pick.Key : "device default"));

                int frames = 0;
                var renderer = new VideoRenderer();
                using (var capture = new CaptureController())
                {
                    capture.Failed += ex => sb.AppendLine("FAILED: " + ex);
                    capture.Frame += f =>
                    {
                        renderer.Submit(f);
                        Interlocked.Increment(ref frames);
                    };

                    var sw = Stopwatch.StartNew();
                    capture.Start(dev, pick);
                    sb.AppendLine("negotiated=" + capture.FrameWidth + "x" + capture.FrameHeight + " " +
                                  capture.FrameRate.ToString("0.###") + " " + DsFormat.NameOf(capture.FrameSubType));
                    Thread.Sleep(2000);
                    capture.Stop();
                    sw.Stop();
                    sb.AppendLine("frames=" + frames + " in " + sw.ElapsedMilliseconds + "ms");
                }

                if (frames > 0)
                {
                    var sz = renderer.GetDisplaySize();
                    if (sz.Width > 0 && sz.Height > 0)
                    {
                        using (var bmp = new Bitmap(sz.Width, sz.Height))
                        {
                            using (var g = Graphics.FromImage(bmp))
                                renderer.Draw(g, new Rectangle(0, 0, sz.Width, sz.Height), false, 0, InterpolationMode.NearestNeighbor);
                            string path = Path.Combine(outDir, "selftest-frame.png");
                            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                            sb.AppendLine("saved=" + path);
                        }
                    }
                }

                Finish(sb, outDir, null);
            }
            catch (Exception ex)
            {
                sb.AppendLine("EXCEPTION: " + ex);
                Finish(sb, outDir, ex);
            }
        }

        private static string AudioProbe()
        {
            try
            {
                var category = new Guid("33D9A762-90C8-11D0-BD43-00A0C911CE86");
                var devEnum = (ICreateDevEnum)new SystemDeviceEnumClass();
                int hr = devEnum.CreateClassEnumerator(ref category, out IEnumMoniker en, 0);
                if (hr != 0 || en == null) return "no audio enum";
                int n = 0;
                while (en.Next(1, out IMoniker mon, out int fetched) == 0 && fetched == 1 && mon != null)
                {
                    Guid iid = DsId.IID_IBaseFilter;
                    int bhr = mon.BindToObject(IntPtr.Zero, IntPtr.Zero, ref iid, out object obj);
                    n++;
                    if (bhr >= 0)
                    {
                        if (obj != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(obj);
                        return "audio bind ok (" + n + ")";
                    }
                    return "audio bind 0x" + bhr.ToString("X8") + " (" + n + ")";
                }
                return "no audio devices";
            }
            catch (Exception ex)
            {
                return "audio probe error: " + ex.Message;
            }
        }

        private static void Finish(StringBuilder sb, string outDir, Exception ex)
        {
            string log = Path.Combine(outDir, "selftest.txt");
            try { File.WriteAllText(log, sb.ToString()); } catch { }
            Environment.ExitCode = ex == null ? 0 : 1;
        }
    }
}

