using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// Hints under the cursor: what a glyph button does and which key does the same, the exact
    /// time behind "Yesterday", the whole of a path that did not fit.
    ///
    /// Not System.Windows.Forms.ToolTip: that one is a light system window with square corners,
    /// and most of what needs a hint here is not a control at all but a part of a drawn one — a
    /// star in a row, a date in a tile. So there are two ways in: Set for a whole control, and
    /// Zone for a control that knows itself what is under the cursor.
    /// </summary>
    public static class Tips
    {
        const int DelayMs = 450;      // long enough not to flicker while the cursor passes by
        const int WarmMs = 400;       // a neighbour right after another one needs no waiting

        /// <summary>No hints at all — a switch in the settings, for those who know the program by
        /// heart.</summary>
        public static bool Off;

        static readonly Timer _timer = new Timer();
        static TipWindow _window;
        static Control _owner;        // whose hint is shown or being waited for
        static Rectangle _anchor;     // in the owner's coordinates
        static string _text = "", _keys = "";
        static int _hiddenAt;

        static Tips()
        {
            _timer.Tick += delegate { _timer.Stop(); Open(); };
        }

        /// <summary>A hint for the whole control: a name and the key that does the
        /// same.</summary>
        public static void Set(Control c, string text, string keys)
        {
            Set(c, delegate { return text; }, keys);
        }

        /// <summary>The same, for a name that changes — Play and Pause.</summary>
        public static void Set(Control c, Func<string> text, string keys)
        {
            c.MouseEnter += delegate { Zone(c, c.ClientRectangle, text(), keys); };
            c.MouseLeave += delegate { Hide(c); };
            c.MouseDown += delegate { Hide(c); };
            c.VisibleChanged += delegate { if (!c.Visible) Hide(c); };
        }

        /// <summary>
        /// What is under the cursor right now, told on every move: the same zone again changes
        /// nothing, another one starts the waiting anew, an empty text takes the hint away.
        /// </summary>
        public static void Zone(Control c, Rectangle anchor, string text, string keys)
        {
            if (Off || string.IsNullOrEmpty(text)) { Hide(c); return; }
            if (_owner == c && _anchor == anchor && _text == text) return;

            bool warm = Shown || Environment.TickCount - _hiddenAt < WarmMs;
            Close();
            _owner = c;
            _anchor = anchor;
            _text = text;
            _keys = keys ?? "";
            _timer.Interval = warm ? 60 : DelayMs;
            _timer.Start();
        }

        /// <summary>Take the hint away, if it is this control's.</summary>
        public static void Hide(Control c)
        {
            if (_owner != c) return;
            Close();
            _owner = null;
            _text = "";
        }

        static bool Shown { get { return _window != null && _window.Visible; } }

        static void Close()
        {
            _timer.Stop();
            if (!Shown) return;
            _window.Visible = false;
            _hiddenAt = Environment.TickCount;
        }

        static void Open()
        {
            Control c = _owner;
            if (c == null || c.IsDisposed || !c.Visible || !c.IsHandleCreated) return;
            if (Control.MouseButtons != MouseButtons.None) return;

            if (_window == null || _window.IsDisposed) _window = new TipWindow();
            _window.Put(_text, _keys, c.RectangleToScreen(_anchor));
        }

        /// <summary>The scale or the colours have changed — the next hint is made
        /// anew.</summary>
        public static void Reset()
        {
            Close();
            _owner = null;
            if (_window != null) { _window.Dispose(); _window = null; }
        }

        sealed class TipWindow : Form
        {
            string _text = "", _keys = "";

            const TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix
                                        | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl
                                        | TextFormatFlags.NoPadding;

            public TipWindow()
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                BackColor = Theme.SolidSurface;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.UserPaint, true);
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ClassStyle |= 0x00020000;              // CS_DROPSHADOW
                    cp.Style |= 0x08000000;                   // WS_DISABLED: it takes no clicks at all
                    cp.ExStyle |= 0x08000000 | 0x00000080     // WS_EX_NOACTIVATE, WS_EX_TOOLWINDOW
                                | 0x00000020 | 0x00000008;    // WS_EX_TRANSPARENT, WS_EX_TOPMOST
                    return cp;
                }
            }

            [DllImport("user32.dll")]
            static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);

            int PadX { get { return Theme.Sc(11); } }
            int PadY { get { return Theme.Sc(7); } }
            int KeyPad { get { return Theme.Sc(7); } }

            static Size KeySize(string keys)
            {
                return TextRenderer.MeasureText(keys, Theme.FBadge, Size.Empty, TextFormatFlags.SingleLine
                                                | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }

            public void Put(string text, string keys, Rectangle near)
            {
                _text = text;
                _keys = keys;
                Size t = TextRenderer.MeasureText(_text, Theme.FSmall, new Size(Theme.Sc(460), int.MaxValue), Flags);
                int kw = _keys.Length == 0 ? 0
                       : KeySize(_keys).Width + KeyPad * 2 + Theme.Sc(10);
                Size sz = new Size(PadX * 2 + t.Width + kw, PadY * 2 + t.Height);

                Rectangle screen = Screen.FromRectangle(near).WorkingArea;
                int gap = Theme.Sc(7);
                int x = near.Left + (near.Width - sz.Width) / 2;
                int y = near.Bottom + gap;
                if (y + sz.Height > screen.Bottom) y = near.Top - gap - sz.Height;
                x = Math.Max(screen.Left + gap, Math.Min(screen.Right - gap - sz.Width, x));

                IntPtr h = Handle;
                Glass.RoundPopup(h, Theme.Hairline);
                Bounds = new Rectangle(x, y, sz.Width, sz.Height);
                Invalidate();
                Visible = true;
                // Over a dialog as well: no size, no move, no activation.
                SetWindowPos(h, (IntPtr)(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(Theme.SolidSurface);
                Theme.Smooth(g);

                int kw = 0;
                if (_keys.Length > 0)
                {
                    Size k = KeySize(_keys);
                    kw = k.Width + KeyPad * 2;
                    int kh = k.Height + Theme.Sc(2);
                    Rectangle cap = new Rectangle(Width - PadX - kw, (Height - kh) / 2, kw, kh);
                    Theme.FillRound(g, cap, Theme.Sc(4), Theme.SolidPressed);
                    Chrome.DrawText(g, _keys, Theme.FBadge, cap, Theme.TextDim, Chrome.Center);
                    kw += Theme.Sc(10);
                }
                TextRenderer.DrawText(g, _text, Theme.FSmall,
                    new Rectangle(PadX, PadY, Width - PadX * 2 - kw + 1, Height - PadY * 2 + 1), Theme.Text, Flags);
            }
        }
    }
}
