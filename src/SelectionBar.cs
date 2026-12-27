using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// A floating bar at the bottom of the list while several rows are selected: how many, and
    /// the actions for all of them at once. The same actions sit in the right-click menu, but
    /// nothing on screen said they were there — the bar puts them in sight the moment a second
    /// row is picked.
    ///
    /// Opaque and drawn by hand, like the toast: the buttons are areas of one control rather
    /// than child controls, so there is no glass to compose over the list underneath.
    /// </summary>
    public sealed class SelectionBar : Control
    {
        sealed class Item
        {
            public string Text;
            public Action Run;
            public bool Close;
            public Rectangle Bounds;
        }

        string _caption = "";
        readonly List<Item> _items = new List<Item>();
        int _hot = -1, _down = -1;

        static int Sc(int v) { return Theme.Sc(v); }

        int H { get { return Sc(48); } }
        int Inner { get { return Sc(8); } }
        int ButtonH { get { return Sc(32); } }
        int ButtonPad { get { return Sc(14); } }

        public SelectionBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.StandardDoubleClick, false);
            Visible = false;
            Font = Theme.FButton;
            BackColor = Theme.SolidSurface;
        }

        public void Clear()
        {
            _items.Clear();
            _hot = _down = -1;
        }

        public string Caption { get { return _caption; } set { _caption = value ?? ""; } }

        public void Add(string text, Action run)
        {
            _items.Add(new Item { Text = text, Run = run });
        }

        /// <summary>The × at the end: drops the selection, and with it the bar.</summary>
        public void AddClose(Action run)
        {
            _items.Add(new Item { Text = "", Run = run, Close = true });
        }

        /// <summary>Lay the buttons out and sit centred near the bottom of the area.</summary>
        public void PlaceIn(Rectangle area)
        {
            int x = Inner + Sc(10);
            int capW = TextRenderer.MeasureText(_caption, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            x += capW + Sc(12);
            int by = (H - ButtonH) / 2;

            // On a narrow list the last buttons go rather than run past the edge: the same
            // actions are in the right-click menu. The cross stays — it is the way out.
            int room = area.Width - Sc(24) - x - Inner - ButtonH - Sc(6);
            for (int i = 0; i < _items.Count; i++)
            {
                Item it = _items[i];
                if (it.Close) continue;
                int need = TextRenderer.MeasureText(it.Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width
                         + ButtonPad * 2 + Sc(2);
                room -= need;
                if (room >= 0) continue;
                for (int j = _items.Count - 1; j >= i; j--)
                    if (!_items[j].Close) _items.RemoveAt(j);
                break;
            }

            foreach (Item it in _items)
            {
                int w = it.Close
                    ? ButtonH
                    : TextRenderer.MeasureText(it.Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + ButtonPad * 2;
                if (it.Close) x += Sc(4);
                it.Bounds = new Rectangle(x, by, w, ButtonH);
                x += w + Sc(2);
            }
            int width = Math.Min(Math.Max(Sc(200), area.Width - Sc(24)), x + Inner - Sc(2));
            int margin = Sc(18);
            SetBounds(area.Left + (area.Width - width) / 2, Math.Max(area.Top, area.Bottom - H - margin), width, H);
            UpdateRegion();
            Invalidate();
        }

        void UpdateRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using (GraphicsPath p = Theme.Round(new RectangleF(0, 0, Width, Height), Height / 2f))
            {
                Region old = Region;
                Region = new Region(p);
                if (old != null) old.Dispose();
            }
        }

        int HitTest(Point p)
        {
            for (int i = 0; i < _items.Count; i++)
                if (_items[i].Bounds.Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitTest(e.Location);
            if (h == _hot) return;
            _hot = h;
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hot < 0 && _down < 0) return;
            _hot = _down = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _down = HitTest(e.Location);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int was = _down;
            _down = -1;
            Invalidate();
            if (e.Button != MouseButtons.Left || was < 0 || was != HitTest(e.Location)) return;
            Action run = _items[was].Run;
            if (run != null) run();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.SolidSurface);
            Theme.Smooth(g);

            RectangleF b = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath p = Theme.Round(b, b.Height / 2f))
            using (Pen pen = new Pen(Theme.Hairline, 1f))
                g.DrawPath(pen, p);

            int capX = Inner + Sc(10);
            Chrome.DrawText(g, _caption, Font, new Rectangle(capX, 0, Math.Max(0, Width - capX), Height),
                            Theme.TextDim, Chrome.Left);

            for (int i = 0; i < _items.Count; i++)
            {
                Item it = _items[i];
                RectangleF r = it.Bounds;
                if (i == _hot || i == _down)
                    Theme.FillRound(g, r, r.Height / 2f, i == _down ? Theme.Interpolate(Theme.SolidPressed, Theme.Bg, 0.3f) : Theme.SolidPressed);

                if (it.Close)
                {
                    float s = Sc(5);
                    float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                    using (Pen pen = new Pen(i == _hot ? Theme.Text : Theme.TextDim, 1.5f))
                    {
                        g.DrawLine(pen, cx - s, cy - s, cx + s, cy + s);
                        g.DrawLine(pen, cx - s, cy + s, cx + s, cy - s);
                    }
                }
                else
                {
                    Chrome.DrawText(g, it.Text, Font, it.Bounds, Theme.Text, Chrome.Center);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Region != null) { Region.Dispose(); Region = null; }
            base.Dispose(disposing);
        }
    }
}
