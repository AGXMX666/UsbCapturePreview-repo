using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UsbCapturePreview.UI
{
    internal sealed class FlatButton : Control
    {
        private bool _hover;
        private bool _pressed;

        public bool Primary { get; set; }

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = false;
            Font = Theme.ValueFont;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = false;
                Invalidate();
            }
            // Click 交给基类在 WM_LBUTTONUP 里触发，这里不要再手动 OnClick，否则一次点击会触发两次
            base.OnMouseUp(e);
        }

        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);

            var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float radius = Theme.SF(6f);

            Color fill;
            Color border;
            Color text;

            if (Primary)
            {
                fill = !Enabled ? Theme.Blend(Theme.Accent, Theme.Panel, 0.65)
                     : _pressed ? Theme.AccentPressed
                     : _hover ? Theme.AccentHover
                     : Theme.Accent;
                border = fill;
                text = Enabled ? Color.White : Theme.TextDim;
            }
            else
            {
                fill = !Enabled ? Theme.Panel
                     : _pressed ? Theme.FieldPressed
                     : _hover ? Theme.FieldHover
                     : Theme.Field;
                border = !Enabled ? Theme.Line : _hover ? Theme.LineStrong : Theme.Line;
                text = Enabled ? Theme.Text : Theme.TextFaint;
            }

            Theme.FillRound(g, r, radius, fill);
            Theme.DrawRound(g, r, radius, border);

            TextRenderer.DrawText(g, Text, Font, Rectangle.Round(new RectangleF(0, 0, Width, Height)), text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class FlatCheck : Control
    {
        private bool _checked;
        private bool _hover;

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get => _checked;
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                CheckedChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public FlatCheck()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = false;
            Font = Theme.BaseFont;
            Height = Theme.S(24);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnClick(EventArgs e)
        {
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);

            int box = Theme.S(15);
            float top = (Height - box) / 2f;
            var boxRect = new RectangleF(Theme.S(1), top, box, box);

            Color fill = _checked
                ? (_hover ? Theme.AccentHover : Theme.Accent)
                : (_hover ? Theme.FieldHover : Theme.Field);
            Color border = _checked ? fill : (_hover ? Theme.LineStrong : Theme.Blend(Theme.LineStrong, Theme.TextDim, 0.35));

            Theme.FillRound(g, boxRect, Theme.SF(4f), fill);
            Theme.DrawRound(g, boxRect, Theme.SF(4f), border);

            if (_checked)
            {
                using (var pen = new Pen(Color.White, Theme.SF(1.7f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    var p1 = new PointF(boxRect.X + box * 0.26f, boxRect.Y + box * 0.52f);
                    var p2 = new PointF(boxRect.X + box * 0.44f, boxRect.Y + box * 0.70f);
                    var p3 = new PointF(boxRect.X + box * 0.75f, boxRect.Y + box * 0.31f);
                    g.DrawLines(pen, new[] { p1, p2, p3 });
                }
            }

            int textLeft = Theme.S(15) + Theme.S(10);
            TextRenderer.DrawText(g, Text, Font,
                new Rectangle(textLeft, 0, Width - textLeft, Height),
                Enabled ? Theme.Text : Theme.TextFaint,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class Dropdown : Control
    {
        private readonly List<string> _items = new List<string>();
        private int _index = -1;
        private bool _hover;
        private bool _open;
        private bool _focused;

        private ToolStripDropDown _popup;
        private ToolStripControlHost _host;
        private ListBox _list;
        private int _hoverItem = -1;

        public event EventHandler SelectionChanged;

        public Dropdown()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            Font = Theme.ValueFont;
        }

        public int Count => _items.Count;

        public int SelectedIndex
        {
            get => _index;
            set
            {
                int v = _items.Count == 0 ? -1 : Math.Max(-1, Math.Min(value, _items.Count - 1));
                if (_index == v) return;
                _index = v;
                Invalidate();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public string SelectedText => _index >= 0 && _index < _items.Count ? _items[_index] : string.Empty;

        public string Placeholder { get; set; } = string.Empty;
        public bool UsePlaceholder { get; set; }

        public IReadOnlyList<string> Items => _items;

        public void SetItems(IEnumerable<string> items, int selected)
        {
            _items.Clear();
            if (items != null) _items.AddRange(items);
            _index = _items.Count == 0 ? -1 : Math.Max(0, Math.Min(selected, _items.Count - 1));
            Invalidate();
        }

        public void SelectSilently(int index)
        {
            if (_items.Count == 0) { _index = -1; Invalidate(); return; }
            _index = Math.Max(0, Math.Min(index, _items.Count - 1));
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { _focused = true; Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { _focused = false; Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button == MouseButtons.Left) TogglePopup();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!Enabled) { base.OnKeyDown(e); return; }

            if (!_open && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down || e.KeyCode == Keys.Up))
            {
                ShowPopup();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Down && _index < _items.Count - 1)
            {
                SelectedIndex = _index + 1;
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Up && _index > 0)
            {
                SelectedIndex = _index - 1;
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        private void TogglePopup()
        {
            if (_open) HidePopup();
            else ShowPopup();
        }

        private void EnsurePopup()
        {
            if (_popup != null) return;

            _list = new ListBox
            {
                BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed,
                IntegralHeight = false,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = Theme.ValueFont,
                TabStop = false,
            };
            _list.DrawItem += OnListDrawItem;
            _list.MouseMove += (s, e) =>
            {
                int idx = _list.IndexFromPoint(e.Location);
                if (idx != _hoverItem) { _hoverItem = idx; _list.Invalidate(); }
            };
            _list.MouseLeave += (s, e) => { _hoverItem = -1; _list.Invalidate(); };
            _list.MouseUp += OnListMouseUp;

            _host = new ToolStripControlHost(_list)
            {
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                AutoSize = false,
            };

            _popup = new ToolStripDropDown
            {
                AutoSize = false,
                Padding = new Padding(1),
                Margin = Padding.Empty,
                BackColor = Theme.LineStrong,
                DropShadowEnabled = true,
                AutoClose = true,
            };
            _popup.Items.Add(_host);
            _popup.Closed += (s, e) => { _open = false; Invalidate(); };
        }

        private void ShowPopup()
        {
            if (!Enabled || _items.Count == 0) return;

            EnsurePopup();

            int itemHeight = Theme.S(26);
            _list.ItemHeight = itemHeight;
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var item in _items) _list.Items.Add(item);
            _list.EndUpdate();

            int visible = Math.Min(_items.Count, 11);
            int height = visible * itemHeight + Theme.S(2);
            int width = Math.Max(Width, Theme.S(120));

            _list.Size = new Size(width - Theme.S(2), height - Theme.S(2));
            _host.Size = _list.Size;
            _popup.Size = new Size(width, height);

            _list.SelectedIndex = _index;
            _hoverItem = -1;
            _open = true;
            Invalidate();

            var screen = PointToScreen(new Point(0, Height + Theme.S(4)));
            _popup.Show(screen);
            _list.Focus();
        }

        private void HidePopup()
        {
            if (_popup != null && _popup.Visible) _popup.Close();
            _open = false;
            Invalidate();
        }

        private void OnListDrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _list.Items.Count) return;

            bool selected = (e.State & DrawItemState.Selected) != 0;
            bool hovered = e.Index == _hoverItem;

            Color back = selected ? Theme.Accent : hovered ? Theme.FieldHover : Theme.Panel;
            using (var brush = new SolidBrush(back))
                e.Graphics.FillRectangle(brush, e.Bounds);

            var text = _list.Items[e.Index]?.ToString() ?? string.Empty;
            TextRenderer.DrawText(e.Graphics, text, _list.Font,
                new Rectangle(e.Bounds.X + Theme.S(10), e.Bounds.Y, e.Bounds.Width - Theme.S(12), e.Bounds.Height),
                selected ? Color.White : Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private void OnListMouseUp(object sender, MouseEventArgs e)
        {
            int idx = _list.IndexFromPoint(e.Location);
            if (idx < 0) return;

            HidePopup();
            if (idx != _index)
            {
                _index = idx;
                Invalidate();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);

            var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float radius = Theme.SF(6f);

            Color fill = !Enabled ? Theme.Panel : _open ? Theme.FieldPressed : _hover ? Theme.FieldHover : Theme.Field;
            Color border = !Enabled ? Theme.Line : (_open || _focused) ? Theme.Accent : (_hover ? Theme.LineStrong : Theme.Line);

            Theme.FillRound(g, r, radius, fill);
            Theme.DrawRound(g, r, radius, border);

            int pad = Theme.S(11);
            int arrowArea = Theme.S(24);
            var textRect = new Rectangle(pad, 0, Width - pad - arrowArea, Height);
            string caption = UsePlaceholder ? Placeholder : SelectedText;
            Color captionColor = !Enabled || UsePlaceholder ? Theme.TextFaint : Theme.Text;
            TextRenderer.DrawText(g, caption, Font, textRect,
                captionColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            float cx = Width - Theme.S(13);
            float cy = Height / 2f;
            float s = Theme.SF(3.6f);
            using (var pen = new Pen(Enabled ? Theme.TextDim : Theme.TextFaint, Theme.SF(1.4f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - s, cy - s * 0.5f),
                    new PointF(cx, cy + s * 0.55f),
                    new PointF(cx + s, cy - s * 0.5f),
                });
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_popup != null) { _popup.Dispose(); _popup = null; }
            }
            base.Dispose(disposing);
        }
    }
}
