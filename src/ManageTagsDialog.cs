using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// Every tag in the library, with how many projects carry it: rename one, merge two
    /// (rename into a name that already exists), or take one off everywhere. For typos above
    /// all — "wip", "WIP ", "w.i.p." that grew up side by side.
    ///
    /// Only notes.cfg changes; the projects are not touched.
    /// </summary>
    public sealed class ManageTagsDialog : GlassDialog
    {
        public override bool UseGlass { get { return false; } }

        readonly TagSuggest _all = new TagSuggest();
        readonly FieldBox _name = new FieldBox();
        readonly GlassButton _delete = new GlassButton();
        readonly GlassButton _close = new GlassButton();
        readonly GlassButton _rename = new GlassButton();

        readonly Dictionary<string, int> _counts =
            new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        string _picked;
        string _done = "";

        /// <summary>Whether anything was renamed or deleted — the main window rebuilds its
        /// list then.</summary>
        public bool AnyChange { get; private set; }

        /// <summary>Renames made here, old name to new — so the main window can carry them
        /// over to its tag filters.</summary>
        public readonly List<KeyValuePair<string, string>> Renames = new List<KeyValuePair<string, string>>();

        public ManageTagsDialog()
        {
            Caption = "Tags in the library";
            ClientSize = new Size(Sc(560), Sc(460));

            _all.Label = delegate (string tag)
            {
                int n;
                _counts.TryGetValue(tag, out n);
                return tag + "  " + n;
            };
            _all.MaxRows = 6;
            _all.Picked += Pick;
            Controls.Add(_all);

            _name.Cue = "pick a tag above";
            _name.Box.TextChanged += delegate { UpdateButtons(); };
            _name.Box.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { DoRename(); e.Handled = e.SuppressKeyPress = true; }
            };
            Controls.Add(_name);

            _delete.Text = "Remove everywhere";
            _delete.Quiet = true;
            _delete.FitToText(12);
            _delete.Click += delegate { DoDelete(); };
            Controls.Add(_delete);

            _close.Text = "Close";
            _close.FitToText(16);
            _close.Click += delegate { DialogResult = AnyChange ? DialogResult.OK : DialogResult.Cancel; Close(); };
            Controls.Add(_close);

            _rename.Text = "Rename";
            _rename.Primary = true;
            _rename.FitToText(20);
            _rename.Click += delegate { DoRename(); };
            Controls.Add(_rename);

            Reload();
            UpdateButtons();
            Relayout();
        }

        void Reload()
        {
            _counts.Clear();
            List<string> order = new List<string>();
            foreach (KeyValuePair<string, int> kv in ProjectMeta.TagCounts(ProjectMeta.AllDirs()))
            {
                _counts[kv.Key] = kv.Value;
                order.Add(kv.Key);
            }
            order.Sort(StringComparer.CurrentCultureIgnoreCase);
            _all.SetItems(order);
        }

        void Pick(string tag)
        {
            _picked = tag;
            _done = "";
            _name.Box.Text = tag;
            _name.Box.Focus();
            _name.Box.SelectAll();
            UpdateButtons();
            Invalidate();
        }

        /// <summary>The tag the new name collides with, if any — then Rename is a
        /// merge.</summary>
        string Existing(string name)
        {
            foreach (string t in _counts.Keys)
                if (string.Equals(t, name, StringComparison.CurrentCultureIgnoreCase)
                    && !string.Equals(t, _picked, StringComparison.CurrentCultureIgnoreCase))
                    return t;
            return null;
        }

        void UpdateButtons()
        {
            string name = _name.Box.Text.Trim();
            bool picked = _picked != null;
            _rename.Text = picked && Existing(name) != null ? "Merge" : "Rename";
            _rename.FitToText(20);
            _rename.Enabled = picked && name.Length > 0 && name != _picked;
            _delete.Text = "Remove everywhere";
            _delete.FitToText(12);
            _delete.Enabled = picked;
            _delete.Visible = picked;
            Relayout();
        }

        void DoRename()
        {
            if (_picked == null) return;
            string name = _name.Box.Text.Trim().Replace(",", " ").Trim();
            if (name.Length == 0 || name == _picked) return;
            string into = Existing(name);
            int n = 0;
            Undo.Do(into != null ? "merging tags" : "renaming a tag", _picked, into ?? name,
                    delegate { n = ProjectMeta.RenameTag(_picked, into ?? name); });
            if (n > 0)
            {
                AnyChange = true;
                _undoable++;
                Renames.Add(new KeyValuePair<string, string>(_picked, into ?? name));
            }
            _done = (into != null ? "Merged into “" + into + "”" : "Renamed to “" + name + "”")
                  + " on " + n + (n == 1 ? " project" : " projects");
            AfterChange();
        }

        void DoDelete()
        {
            if (_picked == null) return;
            // One press: it used to take two, while there was no way back. Now there is Ctrl+Z.
            int n = 0;
            Undo.Do("removing a tag", delegate { n = ProjectMeta.EditTags(ProjectMeta.AllDirs(), null, new[] { _picked }); });
            if (n > 0)
            {
                AnyChange = true;
                _undoable++;
                Renames.Add(new KeyValuePair<string, string>(_picked, null));
            }
            _done = "“" + _picked + "” removed from " + n + (n == 1 ? " project" : " projects") + ". Ctrl+Z brings it back";
            AfterChange();
        }

        /// <summary>Ctrl+Z here takes back what was just done to the tags — while the name
        /// field is empty: with text in it the key is the field's own.</summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Z) && _name.Box.Text.Length == 0 && _undoable > 0)
            {
                string what = Undo.Back(delegate (string from, string to)
                    { Renames.Add(new KeyValuePair<string, string>(from, to)); });
                if (what != null)
                {
                    _undoable--;
                    AnyChange = true;
                    _done = "Undone: " + what;
                    AfterChange();
                }
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        int _undoable;      // steps made in this window: older ones are not this list's business

        void AfterChange()
        {
            _picked = null;
            _name.Box.Text = "";
            Reload();
            UpdateButtons();
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Relayout();
        }

        Rectangle _labelAll, _labelName, _labelDone;

        void Relayout()
        {
            if (_rename == null || _close == null) return;

            int pad = Sc(Theme.Pad);
            int x = Card.Left + pad;
            int w = Card.Width - pad * 2;
            int y = Card.Top + Sc(66);

            _labelAll = new Rectangle(x, y, w, Sc(20));
            y += Sc(30);
            _all.SetBounds(x, y, w, Sc(24));
            int ah = _all.Relayout();
            _all.Height = Math.Max(1, ah);
            y += Math.Max(ah, Sc(20)) + Sc(22);

            _labelName = new Rectangle(x, y, w, Sc(20));
            y += Sc(30);
            _name.SetBounds(x, y, w, Sc(Theme.ControlH));
            y += _name.Height + Sc(12);

            _delete.Location = new Point(x - Sc(12), y);   // a quiet button: its text, not its pad, on the edge
            _labelDone = new Rectangle(x, y + _delete.Height + Sc(8), w, Sc(20));

            int by = Card.Bottom - pad - _rename.Height;
            _rename.Location = new Point(Card.Right - pad - _rename.Width, by);
            _close.Location = new Point(_rename.Left - Sc(10) - _close.Width, by);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            Theme.Smooth(g);

            Chrome.DrawText(g, _all.IsEmpty ? "No tags yet" : "Click a tag to rename, merge or remove it",
                            Theme.FLabel, _labelAll, Theme.TextDim,
                            Chrome.Left | TextFormatFlags.NoClipping);
            Chrome.DrawText(g, _picked == null ? "New name" : "New name for “" + _picked + "”",
                            Theme.FLabel, _labelName, Theme.TextDim,
                            Chrome.Left | TextFormatFlags.NoClipping);
            if (_done.Length > 0)
                Chrome.DrawText(g, _done, Theme.FBadge, _labelDone, Theme.TextDim,
                                Chrome.Left | TextFormatFlags.NoClipping);

            Chrome.DrawText(g, "Typing an existing name merges the two",
                            Theme.FBadge,
                            new Rectangle(Card.Left + Sc(Theme.Pad), _rename.Top,
                                          Card.Width, _rename.Height),
                            Theme.TextDim, Chrome.Left | TextFormatFlags.VerticalCenter);
        }
    }
}
