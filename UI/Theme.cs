using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UsbCapturePreview.UI
{
    internal static class Theme
    {
        public static readonly Color Window = Color.FromArgb(15, 16, 19);
        public static readonly Color Panel = Color.FromArgb(21, 22, 26);
        public static readonly Color Field = Color.FromArgb(27, 29, 34);
        public static readonly Color FieldHover = Color.FromArgb(34, 37, 43);
        public static readonly Color FieldPressed = Color.FromArgb(23, 25, 29);
        public static readonly Color Line = Color.FromArgb(37, 40, 46);
        public static readonly Color LineStrong = Color.FromArgb(55, 59, 68);
        public static readonly Color Text = Color.FromArgb(229, 231, 236);
        public static readonly Color TextDim = Color.FromArgb(132, 138, 148);
        public static readonly Color TextFaint = Color.FromArgb(92, 98, 108);
        public static readonly Color Accent = Color.FromArgb(76, 137, 255);
        public static readonly Color AccentHover = Color.FromArgb(96, 152, 255);
        public static readonly Color AccentPressed = Color.FromArgb(58, 112, 220);
        public static readonly Color VideoBack = Color.FromArgb(9, 9, 11);

        public static float Scale = 1f;
        public static int S(int value) => (int)Math.Round(value * Scale);
        public static float SF(float value) => value * Scale;

        public static string FontFamily = "Microsoft YaHei UI";

        public static Font BaseFont = new Font(FontFamily, 9f * Scale);
        public static Font SmallFont = new Font(FontFamily, 8.25f * Scale);
        public static Font SectionFont = new Font(FontFamily, 8.25f * Scale);
        public static Font ValueFont = new Font(FontFamily, 9f * Scale);
        public static Font TitleFont = new Font(FontFamily, 10f * Scale);

        public static void ApplyScale(float scale)
        {
            if (Math.Abs(scale - Scale) < 0.01f && BaseFont != null) return;
            Scale = scale;

            var old = new[] { BaseFont, SmallFont, SectionFont, ValueFont, TitleFont };
            BaseFont = new Font(FontFamily, 9f * Scale);
            SmallFont = new Font(FontFamily, 8.25f * Scale);
            SectionFont = new Font(FontFamily, 8.25f * Scale);
            ValueFont = new Font(FontFamily, 9f * Scale);
            TitleFont = new Font(FontFamily, 10f * Scale);

            foreach (var f in old) { try { f.Dispose(); } catch { } }
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color color)
        {
            using (var path = RoundRect(r, radius))
            using (var brush = new SolidBrush(color))
                g.FillPath(brush, path);
        }

        public static void DrawRound(Graphics g, RectangleF r, float radius, Color color, float width = 1f)
        {
            using (var path = RoundRect(r, radius))
            using (var pen = new Pen(color, width))
                g.DrawPath(pen, path);
        }

        public static Color Blend(Color a, Color b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static void EnableModern(Font font)
        {
            try
            {
                Application.SetDefaultFont(font);
            }
            catch
            {
            }
        }
    }
}
