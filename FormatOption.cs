using System;

namespace UsbCapturePreview
{
    /// <summary>
    /// 界面上可选的采集格式。Native 在不同通道里指向不同的底层格式对象。
    /// </summary>
    internal sealed class FormatOption
    {
        public int Width;
        public int Height;
        public double Fps;
        public string FormatName;
        public object Native;

        public string ResolutionLabel => Width + " × " + Height;
        public string FpsLabel => FpsText(Fps);

        public static string FpsText(double fps)
        {
            double rounded = Math.Round(fps);
            string text = Math.Abs(fps - rounded) < 0.05 ? rounded.ToString("0") : fps.ToString("0.##");
            return text + " fps";
        }
    }
}
