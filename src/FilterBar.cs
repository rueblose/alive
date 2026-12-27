using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>One condition as it stands above the list: what it says and how to take it
    /// off.</summary>
    public sealed class FilterChip
    {
        public string Text;
        public Action Remove;

        public FilterChip(string text, Action remove) { Text = text; Remove = remove; }
    }

    /// <summary>
    /// The filters that are on, as a row of pills above the list: "140 BPM ×", "wip ×". A
    /// number on the Filters button said that something was hidden but not what, and taking one
    /// condition off meant opening the whole window.
    /// </summary>
    public sealed class FilterBar : GlassControl
    {
        sealed class Item
        {
            public string Text;
            public Action Run;
            public bool Cross;         // a condition; without it — an action at the end
            public Rectangle Bounds;
        }

        readonly List<FilterChip> _chips = new List<FilterChip>();
        readonly List<Item> _actions = new List<Item>();
        readonly List<Item> _shown = new List<Item>();
        string _name = "";
        Rectangle _nameRect;
        int _hot = -1, _down = -1;

        /// <summary>The conditions did not all fit, and the "+3" was pressed.</summary>
        public event Action MoreRequested;

        public FilterBar() { Visible = false; }

        public static int BarHeight { get { return Theme.Sc(32); } }

        /// <summary>name — the collection these conditions are saved as, empty if they are
        /// not.</summary>
        public void Set(string name, List<FilterChip> chips)
        {
            _name = name ?? "";
            _chips.Clear();
            _chips.AddRange(chips);
            _actions.Clear();
        }

        public void AddAction(string text, Action run) { _actions.Add(new Item { Text = text, Run = run }); }

        static int TextW(string s, Font f)
        {
            return TextRenderer.MeasureText(s, f, Size.Empty, TextFormatFlags.NoPrefix
                                            | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
        }

        int CrossW { get { return Sc(22); } }

        /// <summary>One line, always: what does not fit goes into a "+3" that opens the whole
        /// window.</summary>
        public void Arrange()
        {
            _shown.Clear();
            _hot = _down = -1;
            int gap = Sc(8), pad = Sc(12), x = 0;

            _nameRect = Rectangle.Empty;
            if (_name.Length > 0)
            {
                int w = Math.Min(TextW(_name, Theme.FTitle), Width / 3);
                _nameRect = new Rectangle(Sc(6), 0, w + Sc(2), Height);
                x = _nameRect.Right + Sc(14);
            }

            int tail = 0;
            foreach (Item a in _actions) tail += TextW(a.Text, Theme.FSmall) + pad * 2;
            int room = Width - tail;
            // An action that leaves no place for the conditions themselves is not worth it.
            bool actions = room - x > Sc(160);
            if (!actions) room = Width;

            int moreW = TextW("+99", Theme.FSmall) + pad * 2;
            for (int i = 0; i < _chips.Count; i++)
            {
                FilterChip c = _chips[i];
                int w = pad + Math.Min(TextW(c.Text, Theme.FSmall), Sc(240)) + CrossW;
                bool last = i == _chips.Count - 1;
                if (x + w > room - (last ? 0 : moreW + gap))
                {
                    string more = "+" + (_chips.Count - i);
                    _shown.Add(new Item
                    {
                        Text = more,
                        Bounds = new Rectangle(x, 0, TextW(more, Theme.FSmall) + pad * 2, Height),
                        Run = delegate { if (MoreRequested != null) MoreRequested(); }
                    });
                    x = _shown[_shown.Count - 1].Bounds.Right + gap;
                    break;
                }
                _shown.Add(new Item { Text = c.Text, Run = c.Remove, Cross = true, Bounds = new Rectangle(x, 0, w, Height) });
                x += w + gap;
            }

            if (actions)
                foreach (Item a in _actions)
                {
                    a.Bounds = new Rectangle(x, 0, TextW(a.Text, Theme.FSmall) + pad * 2, Height);
                    _shown.Add(a);
                    x = a.Bounds.Right;
                }
            Invalidate();
        }

        int At(Point p)
        {
            for (int i = 0; i < _shown.Count; i++) if (_shown[i].Bounds.Contains(p)) return i;
            return -1;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Arrange();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = At(e.Location);
            if (h != _hot)
            {
                _hot = h;
                Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            if (h >= 0 && _shown[h].Cross) Tips.Zone(this, _shown[h].Bounds, "Remove this filter", "");
            else Tips.Hide(this);
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            Tips.Hide(this);
            if (_hot >= 0) { _hot = -1; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Tips.Hide(this);
            _down = e.Button == MouseButtons.Left ? At(e.Location) : -1;
            Invalidate();
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            int d = _down;
            _down = -1;
            Invalidate();
            base.OnMouseUp(e);
            if (d >= 0 && d < _shown.Count && At(e.Location) == d) _shown[d].Run();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            PaintSurface(g);
            Theme.Smooth(g);

            if (!_nameRect.IsEmpty)
                Chrome.DrawText(g, _name, Theme.FTitle, _nameRect, Theme.Text, Chrome.Left | TextFormatFlags.EndEllipsis);

            for (int i = 0; i < _shown.Count; i++)
            {
                Item it = _shown[i];
                bool hot = i == _hot, action = !it.Cross && _actions.Contains(it);
                Rectangle b = it.Bounds;
                if (!action)
                    Theme.FillRound(g, b, b.Height / 2f,
                                    i == _down ? Theme.SolidPressed : hot ? Theme.Interpolate(Theme.Surface, Theme.SolidPressed, 0.6f)
                                                                          : Theme.Surface);
                Color ink = hot || !action ? Theme.Text : Theme.TextDim;
                if (!it.Cross) { Chrome.DrawText(g, it.Text, Theme.FSmall, b, ink, Chrome.Center); continue; }

                Rectangle text = new Rectangle(b.X + Sc(12), b.Y, b.Width - Sc(12) - CrossW, b.Height);
                Chrome.DrawText(g, it.Text, Theme.FSmall, text, ink, Chrome.Left | TextFormatFlags.EndEllipsis);
                float s = Sc(9);
                Icons.Draw(g, Glyph.Close,
                           new RectangleF(b.Right - Sc(9) - s, b.Y + (b.Height - s) / 2f, s, s),
                           hot ? Theme.Text : Theme.TextDim, 1.2f);
            }
        }
    }

    /// <summary>One line of text asked for: the name of a collection.</summary>
    public sealed class NameDialog : GlassDialog
    {
        readonly FieldBox _name = new FieldBox();
        readonly GlassButton _ok = new GlassButton();

        public string Value { get { return _name.Box.Text.Trim(); } }

        public NameDialog(string caption, string cue, string value, string button)
        {
            Caption = caption;
            ClientSize = new Size(Sc(440), Sc(178));

            _name.Cue = cue;
            _name.Box.Text = value;
            _name.Box.TextChanged += delegate { _ok.Enabled = Value.Length > 0; };
            Controls.Add(_name);

            _ok.Text = button;
            _ok.Primary = true;
            _ok.FitToText(20);
            _ok.Enabled = value.Trim().Length > 0;
            _ok.Click += delegate { Accept(); };
            Controls.Add(_ok);

            int pad = Sc(Theme.Pad), h = Sc(Theme.ControlH);
            _name.SetBounds(pad, Sc(70), ClientSize.Width - pad * 2, h);
            _ok.Location = new Point(ClientSize.Width - pad - _ok.Width, _name.Bottom + Sc(18));
            Shown += delegate { _name.Box.Focus(); _name.Box.SelectAll(); };
        }

        void Accept()
        {
            if (Value.Length == 0) return;
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { Accept(); e.Handled = e.SuppressKeyPress = true; return; }
            base.OnKeyDown(e);
        }
    }
}
