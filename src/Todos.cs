using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>One to-do of a project. In notes.cfg it is a line of the note ("[ ] fix sub"),
    /// but nobody has to know that: every place that shows or takes one works with
    /// these.</summary>
    public sealed class Todo
    {
        public int Line = -1;       // of the note it was read from; -1 for a new one
        public string Text = "";
        public bool Done;
    }

    /// <summary>
    /// The field a to-do is written in, right where the list is: on Home and in the project
    /// panel. Opened on the "Add a to-do" row, or over an existing one to change it.
    ///
    /// As in any reminders list: Enter keeps it and, when adding, waits for the next one; a
    /// click elsewhere keeps it too; Esc drops it; an existing one emptied and entered is
    /// deleted.
    /// </summary>
    public sealed class TodoField : FieldBox
    {
        string _dir = "";
        int _line = -1;
        string _was = "";
        bool _closing;

        /// <summary>A to-do of this project folder was added, changed or deleted.</summary>
        public event Action<string> Written;

        /// <summary>Asked when the focus leaves: true — it left for something that belongs to
        /// the field, and what is typed waits.</summary>
        public Func<bool> Waits;

        public TodoField()
        {
            Visible = false;
            Font = Theme.FLabel;
            Cue = "What is left to do?";
            CueAlways = true;
            Box.KeyDown += OnFieldKey;
            Box.LostFocus += delegate { Left(); };
        }

        public bool Typing { get { return Visible && Box.Focused; } }
        public bool Adding { get { return Visible && _line < 0; } }
        public string Dir { get { return _dir; } }
        public int Line { get { return _line; } }

        public void Add(string dir)
        {
            // Another project picked for what is already typed: only the address changes.
            bool keep = Adding;
            _dir = dir;
            _line = -1;
            _was = "";
            Begin(keep ? Box.Text : "");
        }

        public void Edit(string dir, int line, string text)
        {
            _dir = dir;
            _line = line;
            _was = text;
            Begin(text);
        }

        void Begin(string text)
        {
            if (Box.Text != text) Box.Text = text;
            Visible = true;
            BringToFront();
            Box.Focus();
            Box.Select(Box.Text.Length, 0);
        }

        public void CloseField()
        {
            if (!Visible || _closing) return;
            _closing = true;
            if (Box.Focused && Parent != null) Parent.Focus();
            Visible = false;
            Box.Text = "";
            _closing = false;
        }

        void OnFieldKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { CloseField(); e.Handled = e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                bool adding = _line < 0, typed = Box.Text.Trim().Length > 0;
                string dir = _dir;
                bool wrote = Write(true);
                if (adding && typed) Box.Text = "";
                else CloseField();
                if (wrote && Written != null) Written(dir);
            }
        }

        /// <summary>Its row is gone from the screen: keep what is typed and close, once the
        /// paint that found this out is over.</summary>
        public void FinishLater()
        {
            if (_finishing || !IsHandleCreated) return;
            _finishing = true;
            BeginInvoke((MethodInvoker)delegate { _finishing = false; Finish(); });
        }
        bool _finishing;

        void Left()
        {
            if (_closing || !Visible || IsDisposed || Disposing) return;
            // Another program came to the front — the sentence is not finished, it waits.
            if (Form.ActiveForm == null || Waits != null && Waits()) return;
            Finish();
        }

        void Finish()
        {
            if (_closing || !Visible || IsDisposed || Disposing) return;
            string dir = _dir;
            bool wrote = Write(false);
            CloseField();
            if (!wrote || Written == null || !IsHandleCreated) return;
            // Later rather than now: the focus goes on the press of a mouse button, before the
            // click itself. Told at once, the list would shift, and the click would land on the
            // row that moved in under it.
            BeginInvoke((MethodInvoker)delegate { if (Written != null) Written(dir); });
        }

        /// <summary>true if anything changed. entered — by Enter: only that deletes an emptied
        /// one; a click elsewhere leaves it as it was.</summary>
        bool Write(bool entered)
        {
            string text = Box.Text.Trim(), dir = _dir, was = _was;
            int line = _line;
            if (text == was || text.Length == 0 && (line < 0 || !entered)) return false;
            Undo.Do("to-do", delegate
            {
                if (line < 0) ProjectMeta.AddTask(dir, text);
                else ProjectMeta.EditTask(dir, line, was, text);
            });
            return true;
        }

        /// <summary>The right-click menu of a to-do. go is null where the project is the one
        /// already on screen.</summary>
        public static void Menu(Control owner, Point at, Action edit, Action delete, Action go)
        {
            ContextMenuStrip m = DarkMenu.Create();
            ToolStripMenuItem e = new ToolStripMenuItem("Edit");
            e.Click += delegate { edit(); };
            m.Items.Add(e);
            ToolStripMenuItem d = new ToolStripMenuItem("Delete");
            d.Click += delegate { delete(); };
            m.Items.Add(d);
            if (go != null)
            {
                m.Items.Add(new ToolStripSeparator());
                ToolStripMenuItem p = new ToolStripMenuItem("Go to project");
                p.Click += delegate { go(); };
                m.Items.Add(p);
            }
            m.Show(owner, at);
        }
    }

    /// <summary>
    /// The to-dos in the tags and notes window: the rows with their boxes, and under them a
    /// field for the next one. Edits a copy — it is the window that saves.
    /// </summary>
    public sealed class TodoList : GlassControl
    {
        public readonly List<Todo> Items = new List<Todo>();
        readonly FieldBox _add = new FieldBox();
        readonly FieldBox _edit = new FieldBox();

        /// <summary>The number of rows changed — the window has to make room.</summary>
        public event Action Resized;

        public int MaxRows = 4;
        int _scroll, _hot = -1, _editing = -1;
        bool _hotCross, _ending;

        public int RowH { get { return Sc(30); } }
        int Shown { get { return Math.Min(MaxRows, Items.Count); } }
        int MaxScroll { get { return Math.Max(0, Items.Count - Shown); } }

        public TodoList()
        {
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            _add.Cue = "Add a to-do and press Enter";
            _add.CueAlways = true;
            _add.IconLeft = Glyph.Plus;
            _add.IconLeftClicked += delegate { CommitPending(); _add.Box.Focus(); };
            _add.Box.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter || e.Modifiers != Keys.None || _add.Box.Text.Trim().Length == 0) return;
                CommitPending();
                e.Handled = e.SuppressKeyPress = true;
            };
            _add.Box.MouseWheel += delegate (object s, MouseEventArgs e) { Wheel(e.Delta); };
            Controls.Add(_add);

            _edit.Visible = false;
            _edit.Box.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && e.Modifiers == Keys.None) { EndEdit(true); _add.Box.Focus(); }
                else if (e.KeyCode == Keys.Escape) EndEdit(false);
                else return;
                e.Handled = e.SuppressKeyPress = true;
            };
            _edit.Box.LostFocus += delegate { if (Form.ActiveForm != null) EndEdit(true); };
            Controls.Add(_edit);
        }

        public TextBox AddBox { get { return _add.Box; } }

        public int WantedHeight { get { return Shown * RowH + (Shown > 0 ? Sc(6) : 0) + Sc(Theme.ControlH); } }

        /// <summary>What is typed but not entered yet counts too: Save must not lose
        /// it.</summary>
        public void CommitPending()
        {
            EndEdit(true);
            string text = _add.Box.Text.Trim();
            if (text.Length == 0) return;
            Items.Add(new Todo { Text = text });
            _add.Box.Text = "";
            Changed();
            _scroll = MaxScroll;
            Invalidate();
        }

        void Changed()
        {
            _hot = -1;
            _scroll = Math.Min(_scroll, MaxScroll);
            if (Resized != null) Resized();
            Invalidate();
        }

        Rectangle RowRect(int i) { return new Rectangle(0, (i - _scroll) * RowH, Width, RowH); }

        void BeginEdit(int i)
        {
            EndEdit(true);
            if (i >= Items.Count) return;
            _editing = i;
            Rectangle r = RowRect(i);
            int x = Sc(22);
            _edit.SetBounds(x, r.Y + Sc(1), r.Width - x - Sc(30), r.Height - Sc(2));
            _edit.Box.Text = Items[i].Text;
            _edit.Visible = true;
            _edit.BringToFront();
            _edit.Box.Focus();
            _edit.Box.Select(_edit.Box.Text.Length, 0);
        }

        void EndEdit(bool keep)
        {
            if (_editing < 0 || _ending) return;
            _ending = true;
            int i = _editing;
            _editing = -1;
            string text = _edit.Box.Text.Trim();
            _edit.Visible = false;
            if (keep && i < Items.Count)
            {
                if (text.Length > 0) Items[i].Text = text;
                else { Items.RemoveAt(i); Changed(); }
            }
            _ending = false;
            Invalidate();
        }

        void Wheel(int delta)
        {
            int to = Math.Max(0, Math.Min(MaxScroll, _scroll - Math.Sign(delta)));
            if (to == _scroll) return;
            EndEdit(true);
            _scroll = to;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e) { Wheel(e.Delta); base.OnMouseWheel(e); }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_add == null) return;
            _add.SetBounds(0, Height - Sc(Theme.ControlH), Width, Sc(Theme.ControlH));
        }

        Rectangle CrossOf(Rectangle row) { return new Rectangle(row.Right - Sc(26), row.Y, Sc(26), row.Height); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = e.Y >= 0 && e.Y < Shown * RowH ? e.Y / RowH + _scroll : -1;
            bool cross = i >= 0 && CrossOf(RowRect(i)).Contains(e.Location);
            if (i != _hot || cross != _hotCross)
            {
                _hot = i;
                _hotCross = cross;
                Cursor = i >= 0 ? (cross || e.X < Sc(22) ? Cursors.Hand : Cursors.IBeam) : Cursors.Default;
                Invalidate();
            }
            else if (i >= 0) Cursor = cross || e.X < Sc(22) ? Cursors.Hand : Cursors.IBeam;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hot = -1;
            _hotCross = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = e.Y >= 0 && e.Y < Shown * RowH ? e.Y / RowH + _scroll : -1;
            if (e.Button != MouseButtons.Left || i < 0 || i >= Items.Count) return;
            Todo t = Items[i];
            EndEdit(true);                       // may take an emptied row away, hence by object
            i = Items.IndexOf(t);
            if (i < 0) return;
            if (CrossOf(RowRect(i)).Contains(e.Location)) { Items.RemoveAt(i); Changed(); }
            else if (e.X < Sc(22)) { t.Done = !t.Done; Invalidate(); }
            else BeginEdit(i);
        }

        Font _strike;

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Chrome.PaintBase(this, g, Surface);
            Theme.Smooth(g);
            int box = Sc(14);
            // More above or below: said in words, the wheel does the rest.
            string part = MaxScroll > 0 && _hot < 0 && _editing < 0
                        ? (_scroll + 1) + "–" + (_scroll + Shown) + " of " + Items.Count : "";
            int partW = part.Length == 0 ? 0 : TextRenderer.MeasureText(part, Theme.FBadge).Width + Sc(8);
            for (int k = 0; k < Shown; k++)
            {
                int i = k + _scroll;
                if (i >= Items.Count) break;
                Todo t = Items[i];
                Rectangle r = RowRect(i);
                Chrome.PaintTick(g, new Rectangle(Sc(1), r.Y + (r.Height - box) / 2, box, box), t.Done,
                                 i == _hot && !_hotCross, Theme.Bg, Theme.Dpi);
                if (t.Done && _strike == null) _strike = new Font(Theme.FBody, Theme.FBody.Style | FontStyle.Strikeout);
                Chrome.DrawText(g, t.Text, t.Done ? _strike : Theme.FBody,
                                new Rectangle(Sc(20), r.Y, r.Width - Sc(20) - Math.Max(Sc(30), k == 0 ? partW : 0), r.Height),
                                t.Done ? Theme.TextDim : Theme.Text, Chrome.CellLeft);
                if (i == _hot)
                {
                    Rectangle c = CrossOf(r);
                    int s = Sc(10);
                    Icons.Draw(g, Glyph.Close, new RectangleF(c.X + (c.Width - s) / 2f, c.Y + (c.Height - s) / 2f, s, s),
                               _hotCross ? Theme.Text : Theme.TextDim, 1.3f);
                }
            }
            if (partW > 0)
                Chrome.DrawText(g, part, Theme.FBadge,
                                new Rectangle(0, 0, Width, RowH), Theme.TextDim, Chrome.CellRight);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _strike != null) { _strike.Dispose(); _strike = null; }
            base.Dispose(disposing);
        }
    }
}
