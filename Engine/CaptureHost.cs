using System;
using System.Collections.Generic;
using System.Linq;
using UsbCapturePreview.DirectShow;
using UsbCapturePreview.Media;

namespace UsbCapturePreview
{
    /// <summary>
    /// 采集入口：优先 DirectShow（功能最全），打不开设备时退回 Media Foundation。
    /// </summary>
    internal sealed class CaptureHost : IDisposable
    {
        private CaptureController _dshow;
        private MfCapture _mf;
        private string _backend = "";
        private string _activeFormat = "";
        private int _rotation;
        private string _lastError = "";

        public event Action<VideoFrame> Frame;

        public bool IsRunning { get; private set; }
        public bool UsingFallback => _backend == "Media Foundation";
        public string Backend => _backend;
        public string ActiveFormat => _activeFormat;
        public int Rotation => _rotation;
        public string LastError => _lastError;

        /// <summary>最后一帧的时间戳（Environment.TickCount64），用于检测断流。</summary>
        public long LastFrameTick { get; private set; }

        public void TouchFrameClock()
        {
            LastFrameTick = Environment.TickCount64;
        }

        public bool CanConfigureVideo => _dshow != null && _dshow.CanConfigureVideo;
        public bool CanConfigureCrossbar => _dshow != null && _dshow.CanConfigureCrossbar;

        public bool ConfigureVideo(IntPtr owner)
        {
            return _dshow != null && _dshow.ShowVideoProperties(owner);
        }

        public bool ConfigureCrossbar(IntPtr owner)
        {
            return _dshow != null && _dshow.ShowCrossbarProperties(owner);
        }

        public List<FormatOption> QueryFormats(VideoDevice device)
        {
            var list = new List<FormatOption>();
            if (device == null) return list;

            List<VideoFormatCaps> caps = null;
            try { caps = DsDevices.QueryCaps(device); } catch { }

            if (caps != null && caps.Count > 0)
            {
                foreach (var cap in caps)
                    list.Add(ToOption(cap));
                return list;
            }

            // DirectShow 拿不到能力列表时，这一查询改用 Media Foundation，但不影响下次启动选路
            try
            {
                list.AddRange(MfCapture.QueryFormats(device));
            }
            catch
            {
            }
            return list;
        }

        public bool Start(VideoDevice device, FormatOption option)
        {
            Stop();
            DisposeDirectShow();
            DisposeMf();
            _lastError = "";
            _backend = "";

            if (device == null) return false;

            // 每次启动都先试 DirectShow，失败再试 Media Foundation；
            // 不用“一次失败就永久降级”的标记，否则切换设备后可能一直卡在备选通道上。
            try
            {
                _dshow = new CaptureController();
                _dshow.Frame += OnDirectShowFrame;
                _dshow.Failed += OnDirectShowFailed;
                _dshow.Start(device, option?.Native as VideoFormatCaps);

                if (_dshow.IsRunning)
                {
                    _backend = "DirectShow";
                    _activeFormat = DsFormat.NameOf(_dshow.FrameSubType);
                    _rotation = MfCapture.QueryRotation(device);
                    IsRunning = true;
                    TouchFrameClock();
                    return true;
                }

                _lastError = _dshow.LastError;
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
            }

            DisposeDirectShow();

            try
            {
                _mf = new MfCapture();
                _mf.Frame += OnMfFrame;

                bool ok = _mf.Start(device, option);
                if (ok)
                {
                    _backend = "Media Foundation";
                    _activeFormat = _mf.ActiveFormatName;
                    _rotation = _mf.Rotation;
                    IsRunning = true;
                    TouchFrameClock();
                    return true;
                }

                if (string.IsNullOrEmpty(_lastError)) _lastError = _mf.LastError;
            }
            catch (Exception ex)
            {
                if (string.IsNullOrEmpty(_lastError)) _lastError = ex.Message;
            }

            DisposeMf();
            IsRunning = false;
            return false;
        }

        public void Stop()
        {
            if (_dshow != null)
            {
                try { _dshow.Stop(); } catch { }
            }
            if (_mf != null)
            {
                try { _mf.Stop(); } catch { }
            }
            IsRunning = false;
        }

        private void DisposeDirectShow()
        {
            if (_dshow == null) return;
            try
            {
                _dshow.Frame -= OnDirectShowFrame;
                _dshow.Failed -= OnDirectShowFailed;
                _dshow.Dispose();
            }
            catch { }
            _dshow = null;
        }

        private void DisposeMf()
        {
            if (_mf == null) return;
            try
            {
                _mf.Frame -= OnMfFrame;
                _mf.Dispose();
            }
            catch { }
            _mf = null;
        }

        private void OnDirectShowFrame(VideoFrame frame)
        {
            LastFrameTick = Environment.TickCount64;
            Frame?.Invoke(frame);
        }

        private void OnMfFrame(VideoFrame frame)
        {
            LastFrameTick = Environment.TickCount64;
            Frame?.Invoke(frame);
        }

        private void OnDirectShowFailed(Exception ex)
        {
            _lastError = ex != null ? ex.Message : "";
        }

        private static FormatOption ToOption(VideoFormatCaps cap)
        {
            return new FormatOption
            {
                Width = cap.Width,
                Height = cap.Height,
                Fps = cap.Fps,
                FormatName = cap.FormatName,
                Native = cap,
            };
        }

        public void Dispose()
        {
            Stop();
            DisposeDirectShow();
            DisposeMf();
        }
    }
}
