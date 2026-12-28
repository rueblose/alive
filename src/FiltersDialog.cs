using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// Every filter condition in one window. How many sets pass is visible at the bottom at all
    /// times — otherwise filters get set blind, with the window closed each time to see the
    /// result.
    /// </summary>
    public sealed class FiltersDialog : GlassDialog
    {
        readonly SetFilter _filter = new SetFilter();
        readonly List<SetEntry> _sets;

        // What else decides the rows of the list behind: the search, and one row per project
        // folder. Without them the count below disagreed with the list's "N shown".
        readonly string _search;
        readonly bool _perFolder;

        readonly FieldBox _from = new FieldBox();
        readonly FieldBox _to = new FieldBox();
        readonly TagField _versions = new TagField();
        readonly TagField _roots = new TagField();
        readonly TagField _scales = new TagField();
        readonly TagField _tags = new TagField();
        readonly TagField _hidden = new TagField();
        readonly FieldBox _bpmMin = new FieldBox();
        readonly FieldBox _bpmMax = new FieldBox();
        readonly FieldBox _tracksMin = new FieldBox();
        readonly FieldBox _tracksMax = new FieldBox();
        readonly FieldBox _pluginsMin = new FieldBox();
        readonly FieldBox _pluginsMax = new FieldBox();
        readonly PillToggle _pluginsMissing = new PillToggle();
        readonly PillToggle _pluginsAll = new PillToggle();

        // Tag fields only show what actually occurs in the sets, so an item's index no longer
        // equals its value — we keep a separate map.
        readonly List<int> _rootValues = new List<int>();    // -1 = "no key"
        readonly List<int> _scaleValues = new List<int>();
        readonly PillToggle _complete = new PillToggle();
        readonly PillToggle _missing = new PillToggle();
        readonly PillToggle _unreadable = new PillToggle();
        readonly PillToggle _previewHasRenders = new PillToggle();
        readonly PillToggle _previewNoRenders = new PillToggle();
        readonly GlassButton _reset = new GlassButton();

        // The saved collections, a pill each. The row is there only when something is saved.
        readonly List<SavedPill> _saved = new List<SavedPill>();
        bool _loading;

        sealed class SavedPill : PillToggle
        {
            public FilterCollection What;

            // A right click opens the menu and must not pick the collection on the way.
            protected override void OnClick(EventArgs e)
            {
                MouseEventArgs m = e as MouseEventArgs;
                if (m == null || m.Button == MouseButtons.Left) base.OnClick(e);
            }
        }
        readonly GlassButton _apply = new GlassButton();

        /// <summary>
        /// Conditions apply live: the window covers the list it filters, and without a live
        /// response filters had to be set blind. The button at the bottom is now simply "Done" —
        /// close, not "apply".
        /// </summary>
        public event Action Changed;

        readonly List<Rectangle> _labels = new List<Rectangle>();
        readonly List<string> _labelTexts = new List<string>();
        bool _laying;
        int _matches;

        /// <summary>The finished set of conditions — collect it after
        /// DialogResult.OK.</summary>
        public SetFilter Result { get { return _filter; } }

        public FiltersDialog(SetFilter current, List<SetEntry> sets, List<string> versions, string search, bool perFolder)
        {
            _sets = sets;
            _search = search ?? "";
            _perFolder = perFolder;
            _filter.CopyFrom(current);
            Caption = "Filters";
            ClientSize = new Size(Sc(760), Sc(568));

            _from.Box.Text = SetFilter.FormatDate(_filter.From);
            _to.Box.Text = SetFilter.FormatDate(_filter.To);
            _bpmMin.Box.Text = SetFilter.FormatCount(_filter.BpmMin);
            _bpmMax.Box.Text = SetFilter.FormatCount(_filter.BpmMax);
            _tracksMin.Box.Text = SetFilter.FormatCount(_filter.TracksMin);
            _tracksMax.Box.Text = SetFilter.FormatCount(_filter.TracksMax);
            _pluginsMin.Box.Text = SetFilter.FormatCount(_filter.PluginsMin);
            _pluginsMax.Box.Text = SetFilter.FormatCount(_filter.PluginsMax);

            foreach (FieldBox f in new FieldBox[] { _from, _to, _bpmMin, _bpmMax, _tracksMin, _tracksMax, _pluginsMin, _pluginsMax })
            {
                f.Box.TextChanged += delegate { Collect(); };
                Controls.Add(f);
            }
            Cue(_from, "from  2026-01");
            Cue(_to, "to  2026-08-07");

            // A date can still be typed by hand — ParseDate understands both "2026" and
            // "2026-08". The calendar on the left is for the cases where pointing is easier.
            DatePicker(_from, false);
            DatePicker(_to, true);
            Cue(_bpmMin, "min");
            Cue(_bpmMax, "max");
            Cue(_tracksMin, "min");
            Cue(_tracksMax, "max");
            Cue(_pluginsMin, "min");
            Cue(_pluginsMax, "max");

            _versions.SetOptions(versions);
            _versions.Placeholder = "any version";
            _versions.SetSelected(IndexesOf(versions, _filter.Versions));

            BuildKeyOptions();
            _roots.Placeholder = "any root";
            _roots.SetSelected(IndexesForValues(_rootValues, _filter.KeyRoots));

            _scales.Placeholder = "any scale";
            _scales.SetSelected(IndexesForValues(_scaleValues, _filter.KeyScales));

            _tags.SetOptions(TagsInSets());
            _tags.Placeholder = "any tag";
            _tags.SetSelected(IndexesOf(_tags.Options, _filter.Tags));

            // Every tag in use, not only the ones still visible: a hidden tag has to stay
            // pickable to be un-hidden.
            List<string> hideable = TagsInSets();
            foreach (string t in _filter.HiddenTags) if (!hideable.Contains(t)) hideable.Add(t);
            _hidden.SetOptions(hideable);
            _hidden.Placeholder = "nothing hidden";
            _hidden.SetSelected(IndexesOf(_hidden.Options, _filter.HiddenTags));

            foreach (TagField t in new TagField[] { _versions, _roots, _scales, _tags, _hidden })
            {
                t.Changed += delegate { Collect(); LayoutRows(); };
                Controls.Add(t);
            }

            // Two mutually exclusive boxes: "has holes" and "all present".
            _pluginsMissing.Text = "some not installed";
            _pluginsMissing.Checked = _filter.PluginsMissingOnly;
            _pluginsMissing.FitToText();
            _pluginsMissing.CheckedChanged += delegate
            {
                if (_pluginsMissing.Checked) _pluginsAll.Checked = false;
                Collect();
            };
            Controls.Add(_pluginsMissing);

            _pluginsAll.Text = "all installed";
            _pluginsAll.Checked = _filter.PluginsAllInstalled;
            _pluginsAll.FitToText();
            _pluginsAll.CheckedChanged += delegate
            {
                if (_pluginsAll.Checked) _pluginsMissing.Checked = false;
                Collect();
            };
            Controls.Add(_pluginsAll);

            _complete.Text = "complete";
            _missing.Text = "missing files";
            _unreadable.Text = "unreadable";
            _complete.Checked = _filter.FilesComplete;
            _missing.Checked = _filter.FilesMissing;
            _unreadable.Checked = _filter.FilesUnreadable;
            foreach (PillToggle p in new PillToggle[] { _complete, _missing, _unreadable })
            {
                p.FitToText();
                p.CheckedChanged += delegate { Collect(); };
                Controls.Add(p);
            }

            _previewHasRenders.Text = "has renders";
            _previewNoRenders.Text = "no renders";
            _previewHasRenders.Checked = _filter.PreviewHasRenders;
            _previewNoRenders.Checked = _filter.PreviewNoRenders;
            foreach (PillToggle p in new PillToggle[] { _previewHasRenders, _previewNoRenders })
            {
                p.FitToText();
                p.CheckedChanged += delegate { Collect(); };
                Controls.Add(p);
            }

            _reset.Text = "Reset";
            _reset.Click += delegate { ResetAll(); };
            _reset.FitToText(18);
            Controls.Add(_reset);

            _apply.Text = "Done";
            _apply.Primary = true;
            _apply.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            _apply.FitToText(18);
            Controls.Add(_apply);

            // Exactly one width for both buttons: "Done" is shorter than "Reset" and came out
            // noticeably narrower on its own text — the pair read as accidental rather than as
            // a pair.
            int pairW = Math.Max(_reset.Width, _apply.Width);
            _reset.Width = _apply.Width = pairW;

            Collect();
        }

        /// <summary>The collections to offer at the top, and what deletes one of them by
        /// name.</summary>
        public void SetSaved(List<FilterCollection> all, Action<string> delete)
        {
            foreach (FilterCollection c in all)
            {
                SavedPill p = new SavedPill();
                p.What = c;
                p.Text = c.Name;
                p.FitToText();
                p.CheckedChanged += delegate { if (!_loading) Pick(p); };
                p.MouseUp += delegate (object s, MouseEventArgs e)
                {
                    if (e.Button != MouseButtons.Right) return;
                    ContextMenuStrip m = DarkMenu.Create();
                    m.Items.Add("Delete collection").Click += delegate
                    {
                        delete(p.What.Name);
                        _saved.Remove(p);
                        Controls.Remove(p);
                        LayoutRows();
                    };
                    m.Show(p, e.Location);
                };
                Tips.Set(p, "Right-click to delete", "");
                _saved.Add(p);
                Controls.Add(p);
            }
            MarkSaved();
            LayoutRows();
        }

        /// <summary>A second click takes the collection off, all but the tags that were hidden
        /// besides it.</summary>
        void Pick(SavedPill p)
        {
            SetFilter rest = FilterCollection.Hidden(Saved(), _filter);
            Fill(p.Checked ? p.What.Over(rest) : rest);
        }

        List<FilterCollection> Saved()
        {
            List<FilterCollection> all = new List<FilterCollection>();
            foreach (SavedPill p in _saved) all.Add(p.What);
            return all;
        }

        void MarkSaved()
        {
            if (_saved.Count == 0) return;
            FilterCollection cur = FilterCollection.Current(Saved(), _filter);
            bool was = _loading;
            _loading = true;
            foreach (SavedPill p in _saved) p.Checked = p.What == cur;
            _loading = was;
        }

        // Our own placeholder rather than the system EM_SETCUEBANNER — see the comment on
        // FieldBox.Cue.
        static void Cue(FieldBox f, string text) { f.Cue = text; f.Invalidate(); }

        /// <summary>A calendar glyph on the left of the field; the chosen day goes into the
        /// text — from there the same ParseDate handles it as it does a typed one.</summary>
        static void DatePicker(FieldBox f, bool upperBound)
        {
            f.IconLeft = Glyph.Calendar;
            f.IconLeftClicked += delegate
            {
                CalendarPopup.Show(f, SetFilter.ParseDate(f.Box.Text, upperBound),
                                   delegate (DateTime d) { f.Box.Text = SetFilter.FormatDate(d); });
            };
        }

        static List<int> IndexesOf(List<string> options, List<string> values)
        {
            List<int> res = new List<int>();
            for (int i = 0; i < options.Count; i++)
                if (values.Contains(options[i])) res.Add(i);
            return res;
        }

        static List<int> IndexesForValues(List<int> optionValues, List<int> selected)
        {
            List<int> res = new List<int>();
            for (int i = 0; i < optionValues.Count; i++)
                if (selected.Contains(optionValues[i])) res.Add(i);
            return res;
        }

        /// <summary>
        /// The note and scale lists hold only what actually occurs in the sets — otherwise one
        /// has to page through 35 scales of which five are used. Plus a separate "no key" item
        /// for older sets that have none at all.
        /// </summary>
        void BuildKeyOptions()
        {
            bool[] rootSeen = new bool[12];
            bool[] scaleSeen = new bool[Scales.ScaleCount];
            bool noKey = false;

            if (_sets != null)
                foreach (SetEntry s in _sets)
                {
                    if (s.ScaleRoot < 0) { noKey = true; continue; }
                    if (s.ScaleRoot < 12) rootSeen[s.ScaleRoot] = true;
                    if (s.ScaleIndex >= 0 && s.ScaleIndex < scaleSeen.Length) scaleSeen[s.ScaleIndex] = true;
                }

            bool anyKey = false;
            for (int r = 0; r < 12; r++) if (rootSeen[r]) { anyKey = true; break; }

            List<string> rootLabels = new List<string>();
            _rootValues.Clear();
            if (anyKey) { rootLabels.Add("(any key)"); _rootValues.Add(-2); }
            if (noKey) { rootLabels.Add("(no key)"); _rootValues.Add(-1); }
            for (int r = 0; r < 12; r++)
                if (rootSeen[r]) { rootLabels.Add(Scales.RootChoices[r]); _rootValues.Add(r); }
            _roots.SetOptions(rootLabels);

            List<string> scaleLabels = new List<string>();
            _scaleValues.Clear();
            for (int i = 0; i < scaleSeen.Length; i++)
                if (scaleSeen[i]) { scaleLabels.Add(Scales.ScaleName(i)); _scaleValues.Add(i); }
            _scales.SetOptions(scaleLabels);
        }

        /// <summary>
        /// The tags actually present on these sets, alphabetically. Not ProjectMeta.AllTags():
        /// that also holds labels of projects no longer in the list, and there is nothing to
        /// filter by them.
        /// </summary>
        List<string> TagsInSets()
        {
            List<string> all = new List<string>();
            if (_sets != null)
                foreach (SetEntry s in _sets)
                    foreach (string t in ProjectMeta.TagsOf(s.ProjectDir))
                        if (!all.Contains(t)) all.Add(t);
            all.Sort(StringComparer.CurrentCultureIgnoreCase);
            return all;
        }

        // ------------------------------------------------------------------- data

        void Collect()
        {
            if (_loading) return;
            _filter.From = SetFilter.ParseDate(_from.Box.Text, false);
            _filter.To = SetFilter.ParseDate(_to.Box.Text, true);

            _filter.Versions.Clear();
            foreach (int i in _versions.Selected) _filter.Versions.Add(_versions.Options[i]);

            _filter.KeyRoots.Clear();
            foreach (int i in _roots.Selected) _filter.KeyRoots.Add(_rootValues[i]);
            _filter.KeyScales.Clear();
            foreach (int i in _scales.Selected) _filter.KeyScales.Add(_scaleValues[i]);

            _filter.Tags.Clear();
            foreach (int i in _tags.Selected) _filter.Tags.Add(_tags.Options[i]);
            _filter.HiddenTags.Clear();
            foreach (int i in _hidden.Selected) _filter.HiddenTags.Add(_hidden.Options[i]);

            // A date typed here takes the place of "last 30 days" from the menu.
            if (_filter.From.HasValue || _filter.To.HasValue) _filter.WithinDays = _filter.OlderDays = -1;

            _filter.BpmMin = SetFilter.ParseCount(_bpmMin.Box.Text);
            _filter.BpmMax = SetFilter.ParseCount(_bpmMax.Box.Text);
            _filter.TracksMin = SetFilter.ParseCount(_tracksMin.Box.Text);
            _filter.TracksMax = SetFilter.ParseCount(_tracksMax.Box.Text);
            _filter.PluginsMin = SetFilter.ParseCount(_pluginsMin.Box.Text);
            _filter.PluginsMax = SetFilter.ParseCount(_pluginsMax.Box.Text);
            _filter.PluginsMissingOnly = _pluginsMissing.Checked;
            _filter.PluginsAllInstalled = _pluginsAll.Checked;

            _filter.FilesComplete = _complete.Checked;
            _filter.FilesMissing = _missing.Checked;
            _filter.FilesUnreadable = _unreadable.Checked;

            _filter.PreviewHasRenders = _previewHasRenders.Checked;
            _filter.PreviewNoRenders = _previewNoRenders.Checked;

            // Counted the way MainForm.FillSets builds the rows: the filter, the search, then
            // one row per folder (ProjectIndex.CollapseByFolder keys on the same Directory).
            _matches = 0;
            HashSet<string> folders = _perFolder ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
            if (_sets != null)
                foreach (SetEntry s in _sets)
                {
                    if (!_filter.Matches(s)) continue;
                    if (_search.Length > 0 && !SetFilter.MatchesSearch(s, _search)) continue;
                    if (folders == null || folders.Add(s.Directory ?? "")) _matches++;
                }

            UpdateFacets();
            MarkSaved();
            Invalidate();
            if (Changed != null) Changed();
        }

        void UpdateFacets()
        {
            if (_sets == null) return;

            // 1. Versions
            _versions.DisabledOptions.Clear();
            HashSet<string> validVersions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SetEntry s in _sets)
            {
                if (_filter.Matches(s, ignoreVersions: true))
                    if (!string.IsNullOrEmpty(s.ShortVersion)) validVersions.Add(s.ShortVersion);
            }
            for (int i = 0; i < _versions.Options.Count; i++)
            {
                if (!validVersions.Contains(_versions.Options[i]))
                    _versions.DisabledOptions.Add(i);
            }

            // 2. Key Roots
            _roots.DisabledOptions.Clear();
            HashSet<int> validRoots = new HashSet<int>();
            foreach (SetEntry s in _sets)
            {
                if (_filter.Matches(s, ignoreKeyRoots: true))
                {
                    validRoots.Add(s.ScaleRoot);
                    if (s.ScaleRoot >= 0) validRoots.Add(-2); // any key
                }
            }
            for (int i = 0; i < _rootValues.Count; i++)
            {
                if (!validRoots.Contains(_rootValues[i]))
                    _roots.DisabledOptions.Add(i);
            }

            // 3. Key Scales
            _scales.DisabledOptions.Clear();
            HashSet<int> validScales = new HashSet<int>();
            foreach (SetEntry s in _sets)
            {
                if (_filter.Matches(s, ignoreKeyScales: true))
                {
                    if (s.ScaleIndex >= 0) validScales.Add(s.ScaleIndex);
                }
            }
            for (int i = 0; i < _scaleValues.Count; i++)
            {
                if (!validScales.Contains(_scaleValues[i]))
                    _scales.DisabledOptions.Add(i);
            }

            // 4. Tags
            _tags.DisabledOptions.Clear();
            HashSet<string> validTags = new HashSet<string>();
            foreach (SetEntry s in _sets)
            {
                if (_filter.Matches(s, ignoreTags: true))
                    foreach (string t in ProjectMeta.TagsOf(s.ProjectDir)) validTags.Add(t);
            }
            for (int i = 0; i < _tags.Options.Count; i++)
            {
                if (!validTags.Contains(_tags.Options[i]))
                    _tags.DisabledOptions.Add(i);
            }

            // 5. Plugins State Toggles
            int countPluginsMissing = 0, countPluginsAll = 0;
            foreach (SetEntry s in _sets)
            {
                if (_filter.Matches(s, ignorePluginsState: true))
                {
                    if (s.MissingPlugins > 0) countPluginsMissing++;
                    if (s.MissingPlugins == 0) countPluginsAll++;
                }
            }
            _pluginsMissing.Enabled = countPluginsMissing > 0 || _pluginsMissing.Checked;
            _pluginsAll.Enabled = countPluginsAll > 0 || _pluginsAll.Checked;

            // 6. File Integrity Toggles
            int countComplete = 0, countFileMissing = 0, countUnreadable = 0;
            foreach (SetEntry s in _sets)
            {
                if (_filter.Matches(s, ignoreFileState: true))
                {
                    bool unreadable = s.Error.Length > 0;
                    bool missing = !unreadable && s.MissingFiles > 0;
                    bool complete = !unreadable && !missing;
                    if (complete) countComplete++;
                    if (missing) countFileMissing++;
                    if (unreadable) countUnreadable++;
                }
            }
            _complete.Enabled = countComplete > 0 || _complete.Checked;
            _missing.Enabled = countFileMissing > 0 || _missing.Checked;
            _unreadable.Enabled = countUnreadable > 0 || _unreadable.Checked;

            // 7. Render Preview Toggles
            int countHasRenders = 0, countNoRenders = 0;
            foreach (SetEntry s in _sets)
            {
                if (_filter.Matches(s, ignoreRenders: true))
                {
                    if (s.HasRenders) countHasRenders++;
                    else countNoRenders++;
                }
            }
            _previewHasRenders.Enabled = countHasRenders > 0 || _previewHasRenders.Checked;
            _previewNoRenders.Enabled = countNoRenders > 0 || _previewNoRenders.Checked;
        }

        void ResetAll() { Fill(new SetFilter()); }

        /// <summary>Put these conditions into the fields, all at once: the list behind is
        /// filled anew one time and not once per field.</summary>
        void Fill(SetFilter f)
        {
            _loading = true;
            try
            {
                _from.Box.Text = SetFilter.FormatDate(f.From);
                _to.Box.Text = SetFilter.FormatDate(f.To);
                _bpmMin.Box.Text = SetFilter.FormatCount(f.BpmMin);
                _bpmMax.Box.Text = SetFilter.FormatCount(f.BpmMax);
                _tracksMin.Box.Text = SetFilter.FormatCount(f.TracksMin);
                _tracksMax.Box.Text = SetFilter.FormatCount(f.TracksMax);
                _pluginsMin.Box.Text = SetFilter.FormatCount(f.PluginsMin);
                _pluginsMax.Box.Text = SetFilter.FormatCount(f.PluginsMax);
                _pluginsMissing.Checked = f.PluginsMissingOnly;
                _pluginsAll.Checked = f.PluginsAllInstalled;
                _versions.SetSelected(IndexesOf(_versions.Options, f.Versions));
                _roots.SetSelected(IndexesForValues(_rootValues, f.KeyRoots));
                _scales.SetSelected(IndexesForValues(_scaleValues, f.KeyScales));
                _tags.SetSelected(IndexesOf(_tags.Options, f.Tags));
                _hidden.SetSelected(IndexesOf(_hidden.Options, f.HiddenTags));
                _complete.Checked = f.FilesComplete;
                _missing.Checked = f.FilesMissing;
                _unreadable.Checked = f.FilesUnreadable;
                _previewHasRenders.Checked = f.PreviewHasRenders;
                _previewNoRenders.Checked = f.PreviewNoRenders;
                _filter.WithinDays = f.WithinDays;
                _filter.OlderDays = f.OlderDays;
            }
            finally { _loading = false; }
            Collect();
            LayoutRows();
        }

        // ---------------------------------------------------------------- layout

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutRows();
        }

        void LayoutRows()
        {
            if (_laying) return;
            _laying = true;
            try
            {
                _labels.Clear(); _labelTexts.Clear();

                int pad = Sc(Theme.Pad);
                int labelW = Sc(170);   // "Plugin count" did not fit in 140 and was clipped
                int left = pad + labelW;
                int right = ClientSize.Width - pad;
                int fieldW = right - left;
                int ch = Sc(Theme.ControlH);
                int y = Sc(72);   // with no explanatory line the first row has enough of a gap from the heading
                int rowGap = Sc(14);

                if (_saved.Count > 0)
                {
                    Label("Saved", pad, y, labelW);
                    int sx = left;
                    foreach (SavedPill p in _saved)
                    {
                        if (sx > left && sx + p.Width > right) { sx = left; y += ch + Sc(8); }
                        p.SetBounds(sx, y, Math.Min(p.Width, fieldW), ch);
                        sx += p.Width + Sc(8);
                    }
                    y += ch + rowGap;
                }

                // date
                int half = (fieldW - Sc(10)) / 2;
                Label("Modified", pad, y, labelW);
                _from.SetBounds(left, y, half, ch);
                _to.SetBounds(left + half + Sc(10), y, half, ch);
                y += ch + rowGap;

                Label("BPM", pad, y, labelW);
                _bpmMin.SetBounds(left, y, half, ch);
                _bpmMax.SetBounds(left + half + Sc(10), y, half, ch);
                y += ch + rowGap;

                // versions
                Label("Live version", pad, y, labelW);
                y = TagRow(_versions, left, y, fieldW) + rowGap;

                // key
                Label("Key root", pad, y, labelW);
                y = TagRow(_roots, left, y, fieldW) + rowGap;

                Label("Scale", pad, y, labelW);
                y = TagRow(_scales, left, y, fieldW) + rowGap;

                Label("Tags", pad, y, labelW);
                y = TagRow(_tags, left, y, fieldW) + rowGap;

                Label("Hide tags", pad, y, labelW);
                y = TagRow(_hidden, left, y, fieldW) + rowGap;

                // Counters as halves across the full width, like the "from/to" above: a pair of
                // short fields used to end on its own vertical, leaving four different right
                // edges in one column.
                Label("Tracks", pad, y, labelW);
                _tracksMin.SetBounds(left, y, half, ch);
                _tracksMax.SetBounds(left + half + Sc(10), y, half, ch);
                y += ch + rowGap;

                Label("Plugin count", pad, y, labelW);
                _pluginsMin.SetBounds(left, y, half, ch);
                _pluginsMax.SetBounds(left + half + Sc(10), y, half, ch);
                y += ch + rowGap;

                Label("Plugins", pad, y, labelW);
                _pluginsAll.Location = new Point(left, y);
                _pluginsMissing.Location = new Point(_pluginsAll.Right + Sc(8), y);
                y += ch + rowGap;

                // file state
                Label("Files", pad, y, labelW);
                int x = left;
                foreach (PillToggle p in new PillToggle[] { _complete, _missing, _unreadable })
                {
                    p.Location = new Point(x, y);
                    x += p.Width + Sc(8);
                }
                y += ch + rowGap;

                // preview
                Label("Preview", pad, y, labelW);
                int px = left;
                foreach (PillToggle p in new PillToggle[] { _previewHasRenders, _previewNoRenders })
                {
                    p.Location = new Point(px, y);
                    px += p.Width + Sc(8);
                }
                y += ch + Sc(22);

                int by = y + Sc(4);
                _apply.Location = new Point(right - _apply.Width, by);
                _reset.Location = new Point(_apply.Left - Sc(10) - _reset.Width, by);

                int need = by + _apply.Height + pad;
                if (ClientSize.Height != need) ClientSize = new Size(ClientSize.Width, need);
                Invalidate();
            }
            finally { _laying = false; }
        }

        void Label(string text, int x, int y, int w)
        {
            _labelTexts.Add(text);
            _labels.Add(new Rectangle(x, y, w - Sc(10), Sc(Theme.ControlH)));
        }

        int TagRow(TagField t, int x, int y, int w)
        {
            t.SetBounds(x, y, w, Sc(Theme.ControlH));
            int h = t.Relayout();
            t.Height = h;
            return y + h;
        }

        // --------------------------------------------------------------- drawing

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;

            for (int i = 0; i < _labels.Count; i++)
                Chrome.DrawText(g, _labelTexts[i], Theme.FBody, _labels[i], Theme.TextDim, Chrome.Left);

            string noun = _perFolder ? "project" : "set";
            string count = _matches == 1 ? "1 " + noun + " matches" : _matches + " " + noun + "s match";
            Chrome.DrawText(g, count, Theme.FBody,
                new Rectangle(Sc(Theme.Pad), _apply.Top, Math.Max(0, _reset.Left - Sc(40)), _apply.Height),
                _matches == 0 ? Theme.Red : Theme.TextDim, Chrome.Left);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                DialogResult = DialogResult.OK;
                Close();
                e.Handled = e.SuppressKeyPress = true;
                return;
            }
            base.OnKeyDown(e);
        }
    }
}
