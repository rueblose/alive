using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// Tags for several projects at once: what to add to all of them and what to take off all
    /// of them. Everything else on each project — its other tags, its note — stays as it was:
    /// the selection rarely has one common set of tags, so showing "the" tags and saving them
    /// back would quietly overwrite whatever differed.
    ///
    /// Only Alive's own notes.cfg is written. The projects themselves are not touched.
    ///
    /// Glass is off for the same reason as in NotesDialog: the tag fields hold native TextBoxes.
    /// </summary>
    public sealed class BulkTagsDialog : GlassDialog
    {
        public override bool UseGlass { get { return false; } }

        readonly TagEditor _add = new TagEditor();
        readonly TagSuggest _addSuggest = new TagSuggest();
        readonly TagEditor _remove = new TagEditor();
        readonly TagSuggest _present = new TagSuggest();
        readonly GlassButton _cancel = new GlassButton();
        readonly GlassButton _save = new GlassButton();

        readonly List<string> _dirs;
        readonly Dictionary<string, int> _counts =
            new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        readonly List<string> _presentOrder = new List<string>();

        /// <summary>How many projects the last Apply changed — for the main window's
        /// message.</summary>
        public int ChangedCount { get; private set; }

        public BulkTagsDialog(List<string> projectDirs)
        {
            _dirs = projectDirs;
            Caption = "Tags for " + _dirs.Count + " projects";
            ClientSize = new Size(Sc(560), Sc(500));

            foreach (KeyValuePair<string, int> kv in ProjectMeta.TagCounts(_dirs))
            {
                _counts[kv.Key] = kv.Value;
                _presentOrder.Add(kv.Key);
            }

            _add.Cue = "type a tag, then comma";
            _add.MaxRows = 2;
            _add.Changed += delegate { Drop(_remove, _add.Tags); RefreshSuggestions(); Relayout(); };
            Controls.Add(_add);

            _addSuggest.Picked += delegate (string tag) { _add.AddTag(tag); _add.Box.Focus(); };
            Controls.Add(_addSuggest);

            _remove.Cue = "pick below or type";
            _remove.MaxRows = 2;
            _remove.Changed += delegate { Drop(_add, _remove.Tags); RefreshSuggestions(); Relayout(); };
            Controls.Add(_remove);

            // "drums · 3/5" — the count says whether a tag is on all of them or only on some.
            _present.Label = delegate (string tag)
            {
                int n;
                _counts.TryGetValue(tag, out n);
                return tag + "  " + n + "/" + _dirs.Count;
            };
            _present.MaxRows = 3;
            _present.Picked += delegate (string tag) { _remove.AddTag(tag); };
            Controls.Add(_present);

            RefreshSuggestions();

            _cancel.Text = "Cancel";
            _cancel.FitToText(16);
            _cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(_cancel);

            _save.Text = "Apply";
            _save.Primary = true;
            _save.FitToText(20);
            _save.Click += delegate { Commit(); };
            Controls.Add(_save);

            Shown += delegate { _add.Box.Focus(); };

            // ClientSize above laid the window out while the suggestion rows were still empty.
            Relayout();
        }

        /// <summary>A tag can be either added or removed, not both: the newer choice
        /// wins.</summary>
        static void Drop(TagEditor from, List<string> tags)
        {
            List<string> keep = new List<string>();
            bool dropped = false;
            foreach (string t in from.Tags)
            {
                if (Contains(tags, t)) dropped = true;
                else keep.Add(t);
            }
            if (dropped) from.SetTags(keep);
        }

        static bool Contains(List<string> list, string tag)
        {
            foreach (string t in list)
                if (string.Equals(t, tag, StringComparison.CurrentCultureIgnoreCase)) return true;
            return false;
        }

        void RefreshSuggestions()
        {
            // To add: every tag in use, minus what is already on all of the selected and what
            // is already picked.
            List<string> addable = new List<string>();
            foreach (string tag in ProjectMeta.AllTags())
            {
                int n;
                bool onAll = _counts.TryGetValue(tag, out n) && n >= _dirs.Count;
                if (!onAll && !Contains(_add.Tags, tag)) addable.Add(tag);
            }
            _addSuggest.SetItems(addable);

            List<string> removable = new List<string>();
            foreach (string tag in _presentOrder)
                if (!Contains(_remove.Tags, tag)) removable.Add(tag);
            _present.SetItems(removable);
        }

        void Commit()
        {
            _add.CommitPending();
            _remove.CommitPending();
            Undo.Do("tags on " + Chrome.Plural(_dirs.Count, "project"),
                    delegate { ChangedCount = ProjectMeta.EditTags(_dirs, _add.Tags, _remove.Tags); });
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.Enter) { Commit(); e.Handled = true; return; }
            base.OnKeyDown(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Relayout();
        }

        Rectangle _labelAdd, _labelRemove, _labelPresent;

        void Relayout()
        {
            if (_save == null) return;

            int pad = Sc(Theme.Pad);
            int x = Card.Left + pad;
            int w = Card.Width - pad * 2;
            int y = Card.Top + Sc(66);

            _labelAdd = new Rectangle(x, y, w, Sc(20));
            y += Sc(30);
            _add.SetBounds(x, y, w, Sc(Theme.ControlH));
            _add.Height = _add.Relayout();
            y += _add.Height + Sc(10);

            _addSuggest.SetBounds(x, y, w, Sc(24));
            int sh = _addSuggest.Relayout();
            _addSuggest.Visible = sh > 0;
            _addSuggest.Height = Math.Max(1, sh);
            y += (sh > 0 ? sh + Sc(22) : Sc(12));

            _labelRemove = new Rectangle(x, y, w, Sc(20));
            y += Sc(30);
            _remove.SetBounds(x, y, w, Sc(Theme.ControlH));
            _remove.Height = _remove.Relayout();
            y += _remove.Height + Sc(10);

            _labelPresent = new Rectangle(x, y, w, Sc(18));
            if (!_present.IsEmpty) y += Sc(24);
            _present.SetBounds(x, y, w, Sc(24));
            int ph = _present.Relayout();
            _present.Visible = ph > 0;
            _present.Height = Math.Max(1, ph);

            int by = Card.Bottom - pad - _save.Height;
            _save.Location = new Point(Card.Right - pad - _save.Width, by);
            _cancel.Location = new Point(_save.Left - Sc(10) - _cancel.Width, by);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            Theme.Smooth(g);

            Chrome.DrawText(g, "Add to all", Theme.FLabel, _labelAdd, Theme.TextDim,
                            Chrome.Left | TextFormatFlags.NoClipping);
            Chrome.DrawText(g, "Remove from all", Theme.FLabel, _labelRemove, Theme.TextDim,
                            Chrome.Left | TextFormatFlags.NoClipping);
            if (!_present.IsEmpty)
                Chrome.DrawText(g, "On the selected now — click to remove", Theme.FBadge,
                                _labelPresent, Theme.TextDim,
                                Chrome.Left | TextFormatFlags.NoClipping);

            Chrome.DrawText(g, "Other tags and notes stay as they are",
                            Theme.FBadge,
                            new Rectangle(Card.Left + Sc(Theme.Pad), _save.Top,
                                          Card.Width, _save.Height),
                            Theme.TextDim, Chrome.Left | TextFormatFlags.VerticalCenter);
        }
    }
}
