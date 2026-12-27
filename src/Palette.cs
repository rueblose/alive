using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>One line of the search-everything window.</summary>
    public sealed class PaletteItem
    {
        public string Group = "", Text = "", Detail = "", Keys = "";
        public Action Run;
        public Action RunAlt;       // Ctrl+Enter: a project opens in Live straight away
    }

    /// <summary>
    /// Ctrl+K: one field over everything — projects, plugins, samples and what the program can
    /// do. The search in the toolbar looks only through the tab that is open, so finding a
    /// plugin from the projects meant knowing which tab to go to first.
    ///
    /// It closes by itself when anything else is clicked: it is a question, not a window.
    /// </summary>
    public sealed class Palette : GlassDialog
    {
        public override bool UseGlass { get { return false; } }

        readonly FieldBox _field = new FieldBox();
        readonly PaletteList _list = new PaletteList();
        readonly Func<string, List<PaletteItem>> _find;
        readonly int _maxHeight;
        Action _chosen;

        /// <summary>What was chosen, to be run once the window is gone.</summary>
        public event Action<Action> Chosen;

        public Palette(Form owner, Func<string, List<PaletteItem>> find)
        {
            _find = find;
            Text = "Search";
            CloseBtn.Visible = false;
            StartPosition = FormStartPosition.Manual;

            Rectangle o = owner.Bounds, work = Screen.FromControl(owner).WorkingArea;
            int w = Math.Min(Sc(680), o.Width - Sc(40));
            int top = Math.Max(work.Top, o.Top + Sc(76));
            _maxHeight = work.Bottom - top - Sc(20);
            Bounds = new Rectangle(o.Left + (o.Width - w) / 2, top, w, Sc(80));

            _field.Cue = "Search projects, plugins, samples and commands";
            _field.CueAlways = true;
            _field.ShowClear = true;
            _field.Box.TextChanged += delegate { Search(); };
            Controls.Add(_field);
            _list.Surface = Theme.Bg;
            _list.Picked += delegate (int i) { Pick(i, false); };
            Controls.Add(_list);

            Shown += delegate { _field.Box.Focus(); };
            Search();
        }

        void Search()
        {
            _list.SetItems(_find(_field.Box.Text.Trim()));
            int pad = Sc(14), fieldH = Sc(Theme.ControlH + 5);
            _field.SetBounds(pad, pad, ClientSize.Width - pad * 2, fieldH);
            int room = _maxHeight - fieldH - pad * 3;
            int h = Math.Min(room, _list.WantedHeight);
            _list.SetBounds(pad, _field.Bottom + pad, ClientSize.Width - pad * 2, Math.Max(0, h));
            int want = _list.Bottom + pad;
            if (ClientSize.Height != want) ClientSize = new Size(ClientSize.Width, want);
        }

        void Pick(int i, bool alt)
        {
            PaletteItem it = _list.At(i);
            if (it == null) return;
            _chosen = alt && it.RunAlt != null ? it.RunAlt : it.Run;
            Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (_chosen != null && Chosen != null) Chosen(_chosen);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            // Closing from inside the deactivation would hand the activation to whatever window
            // Windows picks next.
            if (!IsDisposed && IsHandleCreated) BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) Close(); });
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Down: _list.Move(+1); return true;
                case Keys.Up: _list.Move(-1); return true;
                case Keys.PageDown: _list.Move(+8); return true;
                case Keys.PageUp: _list.Move(-8); return true;
                case Keys.Enter: Pick(_list.Selected, false); return true;
                case Keys.Control | Keys.Enter: Pick(_list.Selected, true); return true;
                case Keys.Control | Keys.K: Close(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>The results: groups with headings, one line selected at all times — Enter
        /// always has something to do.</summary>
        sealed class PaletteList : GlassControl
        {
            List<PaletteItem> _items = new List<PaletteItem>();
            readonly List<Rectangle> _rows = new List<Rectangle>();
            int _sel, _scroll, _total;
            Point _still;          // where the mouse stood when the list changed under it

            public event Action<int> Picked;

            int RowH { get { return Sc(38); } }
            int HeadH { get { return Sc(28); } }

            public int Selected { get { return _sel; } }
            public int WantedHeight { get { return Math.Max(_total, Sc(64)); } }
            public PaletteItem At(int i) { return i >= 0 && i < _items.Count ? _items[i] : null; }

            public void SetItems(List<PaletteItem> items)
            {
                _items = items;
                _rows.Clear();
                int y = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    if (i == 0 || items[i].Group != items[i - 1].Group) y += HeadH;
                    _rows.Add(new Rectangle(0, y, 0, RowH));
                    y += RowH;
                }
                _total = y;
                _sel = 0;
                _scroll = 0;
                _still = PointToClient(MousePosition);
                Invalidate();
            }

            public void Move(int by)
            {
                if (_items.Count == 0) return;
                // Past the end comes the beginning — but only step by step.
                int to = _sel + by;
                if (Math.Abs(by) == 1) to = (to + _items.Count) % _items.Count;
                _sel = Math.Max(0, Math.Min(_items.Count - 1, to));
                Rectangle r = _rows[_sel];
                int head = _sel == 0 || _items[_sel].Group != _items[_sel - 1].Group ? HeadH : 0;
                if (r.Y - head < _scroll) _scroll = r.Y - head;
                if (r.Bottom > _scroll + Height) _scroll = r.Bottom - Height;
                Invalidate();
            }

            int Hit(Point p)
            {
                for (int i = 0; i < _rows.Count; i++)
                    if (p.Y + _scroll >= _rows[i].Y && p.Y + _scroll < _rows[i].Bottom) return i;
                return -1;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                // The window opened or the list changed under a resting mouse: that is not a
                // choice.
                if (e.Location == _still) return;
                _still = new Point(-1, -1);
                int h = Hit(e.Location);
                Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
                if (h >= 0 && h != _sel) { _sel = h; Invalidate(); }
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                int h = Hit(e.Location);
                if (e.Button == MouseButtons.Left && h >= 0 && Picked != null) Picked(h);
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                _scroll = Math.Max(0, Math.Min(Math.Max(0, _total - Height), _scroll - e.Delta * RowH / 120));
                Invalidate();
                base.OnMouseWheel(e);
            }

            protected override void OnPaintBackground(PaintEventArgs e) { }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                PaintSurface(g);
                Theme.Smooth(g);
                if (_items.Count == 0)
                {
                    Chrome.DrawText(g, "Nothing found", Theme.FBody, ClientRectangle, Theme.TextDim, Chrome.Center);
                    return;
                }
                int pad = Sc(14);
                TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                                      | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
                for (int i = 0; i < _items.Count; i++)
                {
                    PaletteItem it = _items[i];
                    Rectangle r = new Rectangle(0, _rows[i].Y - _scroll, Width, RowH);
                    if (r.Top - HeadH > Height || r.Bottom < 0) continue;
                    if (i == 0 || it.Group != _items[i - 1].Group)
                        Chrome.DrawText(g, it.Group, Theme.FBadge, new Rectangle(pad, r.Y - HeadH, Width - pad * 2, HeadH),
                                        Theme.TextDim, Chrome.Left);
                    if (i == _sel) Theme.FillRound(g, r, Sc(9), Theme.SolidPressed);

                    string side = it.Keys.Length > 0 ? it.Keys : it.Detail;
                    int sideW = side.Length == 0 ? 0
                              : Math.Min(Width * 45 / 100, TextRenderer.MeasureText(side, Theme.FSmall).Width + Sc(6));
                    Chrome.DrawText(g, it.Text, Theme.FBody, new Rectangle(pad, r.Y, Width - pad * 2 - sideW - Sc(10), r.Height),
                                    Theme.Text, Chrome.Left | TextFormatFlags.EndEllipsis);
                    if (sideW > 0)
                        Chrome.DrawText(g, side, Theme.FSmall, new Rectangle(Width - pad - sideW, r.Y, sideW, r.Height),
                                        Theme.TextDim, right);
                }
            }
        }
    }

    public sealed partial class MainForm
    {
        Palette _palette;

        void ShowPalette()
        {
            if (_palette != null && !_palette.IsDisposed) { _palette.Activate(); return; }
            _palette = new Palette(this, FindEverything);
            _palette.Chosen += delegate (Action run)
            {
                Activate();
                BeginInvoke((MethodInvoker)delegate { run(); });
            };
            _palette.Show(this);
        }

        /// <summary>How well a name answers the query: 0 — begins with it, 1 — a word in it
        /// does, 2 — somewhere inside, 3 — only the rest (tags, vendor) does; -1 — not at
        /// all. Every word of the query has to be found.</summary>
        internal static int Score(string[] words, string q, string name, string rest)
        {
            bool inName = true;
            foreach (string w in words)
            {
                if (name.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0) continue;
                inName = false;
                if (rest.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) < 0) return -1;
            }
            if (!inName) return 3;
            int at = name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase);
            if (at == 0) return 0;
            return at > 0 && !char.IsLetterOrDigit(name[at - 1]) ? 1 : 2;
        }

        sealed class Scored<T> { public T Value; public int Score; public string Shown; }

        static List<Scored<T>> Best<T>(List<Scored<T>> all, int take, Comparison<T> tie)
        {
            all.Sort(delegate (Scored<T> a, Scored<T> b)
            { return a.Score != b.Score ? a.Score.CompareTo(b.Score) : tie(a.Value, b.Value); });
            if (all.Count > take) all.RemoveRange(take, all.Count - take);
            return all;
        }

        List<PaletteItem> FindEverything(string q)
        {
            List<PaletteItem> found = Look(q);
            string other = found.Count == 0 ? Layouts.Swap(q) : null;
            return other != null ? Look(other) : found;
        }

        List<PaletteItem> Look(string q)
        {
            string[] words = q.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            List<PaletteItem> commands = FindCommands(words, q), items = new List<PaletteItem>();
            // A command named exactly so goes first: "settings" means the settings.
            bool first = q.Length > 0 && commands.Count > 0 && Score(words, q, commands[0].Text, "") == 0;
            if (first) items.AddRange(commands);
            FindProjects(items, words, q);
            if (q.Length > 0)
            {
                FindPlugins(items, words, q);
                if (q.Length > 1) FindSamples(items, words, q);
            }
            if (!first) items.AddRange(commands);
            return items;
        }

        void FindProjects(List<PaletteItem> items, string[] words, string q)
        {
            // One line per project, as in the catalog: the freshest set of the folder stands for
            // it, whichever version the words were found in.
            Dictionary<string, Scored<SetEntry>> byDir = new Dictionary<string, Scored<SetEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (SetEntry s in _index.Sets)
            {
                int score = q.Length == 0 ? 0
                          : Score(words, q, s.Name, s.ProjectName + "\n" + ProjectMeta.JoinTags(ProjectMeta.TagsOf(s.ProjectDir))
                                                    + "\n" + ProjectMeta.NoteOf(s.ProjectDir));
                string key = _settings.GroupByFolder ? s.Directory ?? "" : s.Path;
                Scored<SetEntry> was;
                if (!byDir.TryGetValue(key, out was))
                {
                    byDir[key] = new Scored<SetEntry> { Value = s, Score = score, Shown = s.Name };
                    continue;
                }
                if (score >= 0 && (was.Score < 0 || score < was.Score || score == was.Score && s.Modified > was.Value.Modified))
                { was.Score = score; was.Shown = s.Name; }
                if (s.Modified > was.Value.Modified) was.Value = s;
            }
            List<Scored<SetEntry>> found = new List<Scored<SetEntry>>();
            foreach (Scored<SetEntry> x in byDir.Values) if (x.Score >= 0) found.Add(x);

            foreach (Scored<SetEntry> x in Best(found, q.Length == 0 ? 5 : 6,
                         delegate (SetEntry a, SetEntry b) { return b.Modified.CompareTo(a.Modified); }))
            {
                SetEntry s = x.Value;
                items.Add(new PaletteItem
                {
                    Group = q.Length == 0 ? "Recent projects" : "Projects",
                    Text = x.Shown,
                    Detail = (s.Tempo > 0 ? SetFilter.Bpm(s) + " BPM   " : "") + Dates.Short(s.Modified),
                    Run = delegate { NavigateToSet(s); RevealPanel(); },
                    RunAlt = delegate { OpenSet(s); }
                });
            }
        }

        void FindPlugins(List<PaletteItem> items, string[] words, string q)
        {
            List<Scored<PluginStat>> found = new List<Scored<PluginStat>>();
            foreach (PluginStat p in _index.PluginUsage())
            {
                int score = Score(words, q, p.Name, p.Vendor);
                if (score >= 0) found.Add(new Scored<PluginStat> { Value = p, Score = score });
            }
            foreach (Scored<PluginStat> x in Best(found, 4, delegate (PluginStat a, PluginStat b)
                         { int c = b.Sets.CompareTo(a.Sets); return c != 0 ? c : Natural(a.Name, b.Name); }))
            {
                PluginStat p = x.Value;
                items.Add(new PaletteItem
                {
                    Group = "Plugins",
                    Text = p.Name,
                    Detail = (p.Vendor.Length > 0 ? p.Vendor + "   " : "") + (p.IsUnused ? "not used" : Chrome.Plural(p.Sets, "set")),
                    Run = delegate
                    {
                        if (!_pluginFilterObj.Matches(p)) { _pluginFilterObj.Clear(); UpdateFiltersButton(); }
                        OnPluginRequested(p.Name);
                        RevealPanel();
                    }
                });
            }
        }

        void FindSamples(List<PaletteItem> items, string[] words, string q)
        {
            List<Scored<SampleFile>> found = new List<Scored<SampleFile>>();
            // Two hundred thousand names on every letter: the plain comparison first, the
            // scoring only for what has passed it, and no more than can matter.
            foreach (SampleFile f in _samples.Files)
            {
                if (f.Name.IndexOf(words[0], StringComparison.OrdinalIgnoreCase) < 0) continue;
                int score = Score(words, q, f.Name, "");
                if (score < 0) continue;
                found.Add(new Scored<SampleFile> { Value = f, Score = score });
                if (found.Count >= SearchCap) break;
            }
            foreach (Scored<SampleFile> x in Best(found, 4, delegate (SampleFile a, SampleFile b) { return Natural(a.Name, b.Name); }))
            {
                SampleFile f = x.Value;
                items.Add(new PaletteItem
                {
                    Group = "Samples",
                    Text = f.Name,
                    Detail = f.Folder.Name,
                    Run = delegate
                    {
                        _mode.SelectedIndex = ModeSamples;
                        ShowSampleInTree(f.Folder, f.Path);
                        RevealPanel();
                    }
                });
            }
        }

        List<PaletteItem> FindCommands(string[] words, string q)
        {
            List<PaletteItem> all = new List<PaletteItem>();
            Command(all, "Settings", "Ctrl+,", "options preferences scale theme", ShowSettings);
            Command(all, "Pick a random set", "", "dice shuffle", delegate
            {
                if (!SetsDomain) _mode.SelectedIndex = ModeSets;
                RollDiceFace(); RollRandomSet();
            });
            Command(all, "Manage tags", "Ctrl+Shift+T", "rename merge delete tag", ManageTags);
            Command(all, "New Live Set", "Ctrl+N", "create project ableton", NewProject);
            Command(all, "Rescan the library", "F5", "refresh update index", delegate { StartScan(true); });
            Command(all, "Project folders", "Shift+F", "add scan roots", delegate { EditFolders(false, false); });
            Command(all, "Sample folders", "", "add scan roots", delegate { EditFolders(true, false); });
            Command(all, "Library map", "", "stat nebula statistics", RequestStat);
            Command(all, "Keyboard shortcuts", "F1", "help keys", ShowHelp);
            Command(all, "All filters", "", "conditions window", delegate
            {
                if (!SetsDomain) _mode.SelectedIndex = ModeSets;
                EditFilters();
            });
            Command(all, "Go to Home", "Ctrl+1", "tab", delegate { _mode.SelectedIndex = ModeHome; });
            Command(all, "Go to Sets", "Ctrl+2", "tab projects", delegate { _mode.SelectedIndex = ModeSets; });
            Command(all, "Go to Plugins", "Ctrl+3", "tab vst", delegate { _mode.SelectedIndex = ModePlugins; });
            Command(all, "Go to Samples", "Ctrl+4", "tab sounds", delegate { _mode.SelectedIndex = ModeSamples; });
            if (Undo.CanUndo) Command(all, "Undo", "Ctrl+Z", "back revert", delegate { UndoEdit(true); });
            if (Undo.CanRedo) Command(all, "Redo", "Ctrl+Shift+Z", "again", delegate { UndoEdit(false); });
            if (Filtering) Command(all, "Clear search and filters", "", "reset", ResetSearchAndFilters);
            if (q.Length == 0)
            {
                all.RemoveRange(5, all.Count - 5);
                foreach (PaletteItem it in all) it.Detail = "";
                return all;
            }

            foreach (FilterCollection c in FilterCollection.Parse(_settings.Collections))
            {
                FilterCollection pick = c;
                Command(all, "Show " + c.Name, "", "collection filter", delegate { ToSets(); ApplyCollection(pick); });
            }
            foreach (string t in ProjectMeta.AllTags())
            {
                string tag = t;
                Command(all, "Show tag " + t, "", "filter", delegate
                {
                    ToSets();
                    _filter.HiddenTags.Remove(tag);
                    if (!_filter.Tags.Contains(tag)) { _filter.Tags.Clear(); _filter.Tags.Add(tag); }
                    FiltersChanged();
                });
            }

            List<Scored<PaletteItem>> found = new List<Scored<PaletteItem>>();
            for (int i = 0; i < all.Count; i++)
            {
                int score = Score(words, q, all[i].Text, all[i].Detail);
                if (score >= 0) found.Add(new Scored<PaletteItem> { Value = all[i], Score = score });
            }
            List<PaletteItem> res = new List<PaletteItem>();
            foreach (Scored<PaletteItem> x in Best(found, 5, delegate (PaletteItem a, PaletteItem b)
                         { return all.IndexOf(a).CompareTo(all.IndexOf(b)); }))
            {
                x.Value.Detail = "";
                res.Add(x.Value);
            }
            return res;
        }

        void ToSets() { if (!SetsDomain) _mode.SelectedIndex = ModeSets; }

        /// <summary>also — other words the command is looked for by; they are not
        /// shown.</summary>
        static void Command(List<PaletteItem> to, string text, string keys, string also, Action run)
        {
            to.Add(new PaletteItem { Group = "Commands", Text = text, Keys = keys, Detail = also, Run = run });
        }
    }
}
