using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// The panel on the right: the details of the selected set, plugin, library folder or
    /// sample. A card of one colour, the primary action pinned to the bottom, and everything
    /// else a column of blocks with identical insets.
    /// </summary>
    public sealed class DetailPanel : GlassControl
    {
        readonly GlassButton _action = new GlassButton();
        readonly IconButton _toggle = new IconButton();

        ContextMenuStrip _openMenu;   // the popup of secondary actions, while it is open
        int _menuClosedTick;          // when it closed — see ShowActionMenu

        enum PanelMode { Set, Plugin, Folder, Sample }
        PanelMode _mode = PanelMode.Set;

        SetEntry _set;
        PluginStat _plugin;

        // A folder or a sample of the library, and what the sets use of it. _unknown — the
        // sets are still being read, and "never" would be a lie.
        SampleFolder _folder;
        SampleFile _sample;
        SampleUsage _use = SampleUsage.Empty;
        bool _unknown;
        readonly List<SampleFile> _topFiles = new List<SampleFile>();
        readonly List<SetEntry> _projects = new List<SetEntry>();
        SampleCopies _copies = SampleCopies.Empty;
        List<SampleFile> _others = new List<SampleFile>();       // the other places the shown sample lies in

        // Rows that lead somewhere else — a sample of "Most used", another copy of a sample, a
        // folder of the library a set takes samples from. Laid out anew by every paint, like
        // the other clickable rows.
        readonly List<Rectangle> _linkRects = new List<Rectangle>();
        readonly List<Action> _linkClicks = new List<Action>();
        int _linkRowHot = -1;

        // Sections of a set folded shut by a click on their heading — Versions, Samples,
        // Plugins. Not everyone needs those lists every time; the choice outlives the run
        // (Settings.CollapsedSections, saved by MainForm on FoldChanged).
        readonly HashSet<string> _collapsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<Rectangle> _foldRects = new List<Rectangle>();
        readonly List<string> _foldKeys = new List<string>();
        int _foldHot = -1;
        public event Action FoldChanged;

        public void SetCollapsed(string text)
        {
            _collapsed.Clear();
            foreach (string k in (text ?? "").Split(','))
                if (k.Trim().Length > 0) _collapsed.Add(k.Trim());
            Invalidate();
        }

        public string CollapsedText
        {
            get { List<string> l = new List<string>(_collapsed); l.Sort(StringComparer.Ordinal); return string.Join(",", l.ToArray()); }
        }

        bool Folded(string key) { return _collapsed.Contains(key); }

        void ToggleFold(string key)
        {
            if (!_collapsed.Remove(key)) _collapsed.Add(key);
            Invalidate();
            if (FoldChanged != null) FoldChanged();
        }

        /// <summary>A section heading that folds: a small arrow — pointing right when shut,
        /// down when open — then the title. The arrow and the title together are the hit
        /// target, so whatever sits opposite the heading (missing count, "copy list") stays
        /// its own. Returns the left edge after the arrow and the width of the target.</summary>
        int FoldArrow(Graphics g, string key, int y, out bool hot)
        {
            hot = _foldHot == _foldKeys.Count;
            int box = Sc(16);
            if (!Below(y + Sc(28)))
            {
                float cx = Pad + box / 2f - Sc(2), cy = y + Sc(28) / 2f, a = Sc(4);
                using (Pen pen = new Pen(hot ? Theme.Bright : Theme.TextDim, 1.6f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    PointF[] pts = Folded(key)
                        ? new PointF[] { new PointF(cx - a * 0.5f, cy - a), new PointF(cx + a * 0.5f, cy), new PointF(cx - a * 0.5f, cy + a) }
                        : new PointF[] { new PointF(cx - a, cy - a * 0.5f), new PointF(cx, cy + a * 0.5f), new PointF(cx + a, cy - a * 0.5f) };
                    g.DrawLines(pen, pts);
                }
            }
            return Pad + box;
        }

        /// <summary>Where to pick a set: the map has no list beside it.</summary>
        public string EmptyHint = "Pick one from the list";

        /// <summary>The arrow and a dim title on one line of 28; registers the hit target and
        /// returns the y under the line.</summary>
        int FoldHead(Graphics g, string key, string title, int y, int w)
        {
            bool hot;
            int x = FoldArrow(g, key, y, out hot);
            int tw = TextRenderer.MeasureText(g, title, Theme.FLabel, new Size(w, Sc(28)), PanelLeft).Width;
            if (!Below(y + Sc(28)))
                Chrome.DrawText(g, title, Theme.FLabel, new Rectangle(x, y, Pad + w - x, Sc(28)),
                                hot ? Theme.Bright : Theme.TextDim, PanelLeft);
            _foldRects.Add(new Rectangle(Pad, y, x - Pad + tw, Sc(28)));
            _foldKeys.Add(key);
            return y + Sc(28);
        }

        // Projects by month for a folder or a sample: a count a month from _monthsFrom up to
        // this month; empty — nothing to draw. See CountMonths and UsageChart.
        int[] _months = new int[0];
        DateTime _monthsFrom;
        Rectangle _chartRect;
        int _chartHot = -1;

        // The library folders the shown set takes its samples from, and how many from each.
        List<KeyValuePair<SampleFolder, int>> _setFolders;

        // The sample's picture and what it is — read in the background when it is picked, and
        // kept for its path: the list re-selects the same row after every refill.
        Waveform _wave;
        string _waveFor = "";
        string _format = "";
        int _durationMs;
        float _waveProgress;
        bool _wavePlaying;
        Rectangle _waveRect;
        bool _waveHot;

        // The preview's volume: a slider drawn right under the wave, scrolling with it.
        Rectangle _volRect;
        bool _volHot, _volDrag;
        float _volume = 0.8f;

        int _scroll;
        int _contentHeight;
        float _scrollTarget, _scrollCurrent;
        readonly SmoothScroller _scroller;

        Arrangement _arr;
        Bitmap _thumb;
        Size _thumbSize;
        Rectangle _thumbRect, _linkRect, _notesRect, _topRect;

        // The checkboxes of the note's to-do lines: where each is and which line of the note
        // it stands for. The whole row is the target, not only the little box.
        readonly List<Rectangle> _taskRects = new List<Rectangle>();
        int _taskHot = -1;
        bool _thumbHot, _linkHot, _notesHot, _topHot;
        bool _thumbRendering;

        // The "Sets" list on a plugin: the rows are clickable and jump to a set, but we
        // underline only the one currently under the cursor rather than all of them at once.
        readonly List<Rectangle> _setRowRects = new List<Rectangle>();
        readonly List<SetEntry> _setRowSets = new List<SetEntry>();
        int _setRowHot = -1;

        // The "Plugins" list on a set: the same logic in reverse — a jump to a plugin.
        readonly List<Rectangle> _pluginRowRects = new List<Rectangle>();
        readonly List<string> _pluginRowNames = new List<string>();
        int _pluginRowHot = -1;

        Rectangle _plugHeadRect;
        Rectangle _plugSectionRect;
        Rectangle _copyPluginsRect;
        bool _copyPluginsHot;
        bool _pluginsSectionHot;

        public event Action<string> StatusToastRequested;

        public ProjectIndex Index;
        public ArrangementLoader Loader;

        public event Action PreviewRequested;
        public event Action RevealRequested;
        public event Action OpenRequested;
        public event Action RescueRequested;

        /// <summary>Collect the project into a portable folder — see CollectDialog.</summary>
        public event Action CollectRequested;

        Action _showInListRequested;
        public event Action ShowInListRequested
        {
            add
            {
                _showInListRequested += value;
                ApplyAction();
            }
            remove
            {
                _showInListRequested -= value;
                ApplyAction();
            }
        }

        /// <summary>A click on the tags-and-note block opens the editor.</summary>
        public event Action<SetEntry> NotesRequested;

        /// <summary>A to-do in the note was ticked or unticked right in the panel.</summary>
        public event Action<string> TasksChanged;
        public event Action<SetEntry> SetRequested;
        public event Action<string> PluginRequested;

        /// <summary>A sample picked in a folder's "Most used" list.</summary>
        public event Action<SampleFile> SampleRequested;

        /// <summary>A click on a sample's wave, 0..1 across it.</summary>
        public event Action<float> WaveClicked;

        /// <summary>The library folders a set takes its samples from, the most first — asked of
        /// MainForm when a set is shown. null — the panel has no such section.</summary>
        public Func<SetEntry, List<KeyValuePair<SampleFolder, int>>> LibraryFoldersOf;

        /// <summary>A folder picked in a set's "Sample folders".</summary>
        public event Action<SampleFolder> LibraryFolderRequested;

        public DetailPanel()
        {
            Cursor = Cursors.Default;
            Surface = Theme.Backdrop;

            _action.Primary = true;
            // The button lies on the panel's card rather than on the bare window, so its corners
            // are filled with the card's own fill. The window background with an opaque Surface
            // over it matched the card only without glass: on glass the button stood in a solid
            // grey rectangle.
            _action.Surface = Theme.CardFill;
            _action.Click += delegate
            {
                if (_mode != PanelMode.Set) { if (RevealRequested != null) RevealRequested(); }
                else if (OpenRequested != null) OpenRequested();
            };
            Controls.Add(_action);

            // Secondary actions for a set are for a set only: a plugin has no .als of its own,
            // so there is nothing to mend. They live in a popup that rises from this button —
            // where they used to stand as separate pills.
            _field.Surface = Theme.CardFill;
            _field.Written += TaskWritten;
            Controls.Add(_field);

            _toggle.Icon = Glyph.HiddenBtnsOpen;
            _toggle.Surface = Theme.CardFill;
            _toggle.Click += delegate { ShowActionMenu(); };
            Tips.Set(_toggle, "More actions", "");
            Controls.Add(_toggle);

            _scroller = new SmoothScroller(this,
                delegate (int s) { _scroll = s; _scrollCurrent = s; ClampScroll(); },
                delegate { return Math.Max(0, _contentHeight - BodyBottom); });
            ApplyAction();
        }

        int Pad { get { return Sc(Theme.PanelPad); } }

        /// <summary>How far the panel is scrolled; set, it goes there at once.</summary>
        public int ScrollOffset
        {
            get { return _scroll; }
            set
            {
                // The length of the content is only known once it has been drawn.
                _scroll = Math.Max(0, value);
                _scrollTarget = _scrollCurrent = _scroll;
                _scroller.SyncPosition(_scroll);
                Invalidate();
            }
        }

        /// <summary>The sample preview's volume, 0..1 — the slider right under a sample's wave.
        /// Set from outside quietly; moved by hand, it raises PreviewVolumeChanged.</summary>
        public float PreviewVolume
        {
            get { return _volume; }
            set { _volume = Math.Max(0f, Math.Min(1f, value)); Invalidate(_volRect); }
        }

        public event Action<float> PreviewVolumeChanged;

        /// <summary>A press on an empty spot of the panel — nothing there to click. A playing
        /// sample stops on it.</summary>
        public event Action EmptyClicked;

        void MoveVolume(float v)
        {
            v = Math.Max(0f, Math.Min(1f, v));
            if (Math.Abs(v - _volume) < 0.001f) return;
            _volume = v;
            Invalidate(_volRect);
            if (PreviewVolumeChanged != null) PreviewVolumeChanged(v);
        }

        void VolumeAt(int x)
        {
            Rectangle t = VolumeSlider.TrackOf(_volRect, Theme.Dpi);
            MoveVolume((x - t.X) / (float)Math.Max(1, t.Width));
        }

        static readonly TextFormatFlags PanelLeft =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

        static readonly TextFormatFlags PanelRight =
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

        /// <summary>
        /// With PanelLeft (TextFormatFlags.NoPadding) the first pixel of text is drawn exactly
        /// from the edge of rr.X.
        /// </summary>
        int UnderlinePad { get { return 0; } }

        // ------------------------------------------------------------------ content

        public void Show(SetEntry s)
        {
            bool same = _set != null && s != null && _set.Path == s.Path;
            _plugin = null;
            _folder = null;
            _sample = null;
            _mode = PanelMode.Set;
            _set = s;
            _scroll = 0;
            _scrollTarget = _scrollCurrent = 0;
            if (_scroller != null) _scroller.SyncPosition(0);
            _topHot = false;
            _topRect = Rectangle.Empty;
            _pluginRowHot = -1;
            _linkRowHot = -1;
            _setFolders = s != null && LibraryFoldersOf != null ? LibraryFoldersOf(s) : null;
            if (!same)
            {
                _arr = null;
                DropThumb();
                if (s != null && Loader != null)
                {
                    _arr = Loader.Cached(s.Path);
                    if (_arr == null) Loader.Request(s.Path);
                }
            }
            ApplyAction();
            Invalidate();
        }

        /// <summary>
        /// The sets the displayed plugin is in. We count once when a plugin is selected rather
        /// than in OnPaint: the walk here is every set against every one of its plugins, and
        /// the panel is repainted often (hover, scrolling). There is deliberately no length
        /// limit — the list used to break off at the sixtieth set silently, and "not all the
        /// projects show up" was exactly that.
        /// </summary>
        readonly List<SetEntry> _users = new List<SetEntry>();
        readonly List<int> _userMore = new List<int>();

        public void ShowPlugin(PluginStat p)
        {
            _plugin = p;
            _folder = null;
            _sample = null;
            _mode = PanelMode.Plugin;
            _set = null;
            _arr = null;
            DropThumb();
            _scroll = 0;
            _scrollTarget = _scrollCurrent = 0;
            if (_scroller != null) _scroller.SyncPosition(0);
            _topHot = false;
            _topRect = Rectangle.Empty;
            _setRowHot = -1;
            _pluginRowHot = -1;

            _users.Clear();
            if (p != null && Index != null && p.Sets > 0)
                foreach (SetEntry s in Index.Sets)
                    foreach (string n in s.Plugins)
                        if (string.Equals(n, p.Name, StringComparison.OrdinalIgnoreCase))
                        { _users.Add(s); break; }
            GroupUsers();

            ApplyAction();
            Invalidate();
        }

        /// <summary>
        /// One row per project, like the Sets table: the newest version and how many more of it
        /// use the plugin. Every version on a row of its own filled the panel with one and the
        /// same name. Counted apart from SetEntry.CollapsedCount: that one belongs to the table.
        /// </summary>
        void GroupUsers()
        {
            _userMore.Clear();
            Dictionary<string, int> at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            List<SetEntry> heads = new List<SetEntry>();
            foreach (SetEntry s in _users)
            {
                int i;
                if (!at.TryGetValue(s.Directory ?? "", out i))
                {
                    at[s.Directory ?? ""] = heads.Count;
                    heads.Add(s);
                    _userMore.Add(0);
                    continue;
                }
                if (s.Modified > heads[i].Modified) heads[i] = s;
                _userMore[i]++;
            }
            _users.Clear();
            _users.AddRange(heads);
        }

        /// <summary>A folder of the sample library: its numbers and copies, its use by month,
        /// its most used samples, the projects that use it. d == null — nothing is
        /// selected.</summary>
        public void ShowFolder(SampleFolder d, SampleUsage use, SampleCopies copies, bool unknown)
        {
            ShowLibrary(PanelMode.Folder, use, copies, unknown);
            _folder = d;
            if (d == null || unknown) return;

            List<SetEntry> sets = new List<SetEntry>();
            foreach (SampleFile x in _use.UsedUnder(d))
            {
                sets.AddRange(_use.Of(x).Sets);
                if (_topFiles.Count < 10) _topFiles.Add(x);
            }
            _projects.AddRange(SampleUsage.Newest(sets));
            CountMonths(sets);
        }

        /// <summary>One sample: its wave and format (read in the background), its path, its use
        /// by month, its other copies, the projects that use it.</summary>
        public void ShowSample(SampleFile f, SampleUsage use, SampleCopies copies, bool unknown)
        {
            ShowLibrary(PanelMode.Sample, use, copies, unknown);
            _sample = f;
            if (f == null) return;
            if (!string.Equals(_waveFor, f.Path, StringComparison.OrdinalIgnoreCase)) LoadWave(f);
            _others = _copies.Others(f);
            SampleUse u = unknown ? null : _use.Of(f);
            if (u == null) return;
            _projects.AddRange(SampleUsage.Newest(u.Sets));
            CountMonths(u.Sets);
        }

        /// <summary>
        /// How many projects saved a set that uses it, month by month — what UsageChart draws. A
        /// project counts once a month however many of its sets were saved then. The window ends
        /// at this month and reaches back to the first use, a year at least and four at most:
        /// past that a column would be too thin to read, and the older use is still in the
        /// projects list.
        /// </summary>
        void CountMonths(IEnumerable<SetEntry> sets)
        {
            DateTime now = DateTime.Now;
            int last = now.Year * 12 + now.Month - 1, first = last;
            Dictionary<int, HashSet<string>> byMonth = new Dictionary<int, HashSet<string>>();
            foreach (SetEntry s in sets)
            {
                if (s.Modified == default(DateTime)) continue;
                DateTime m = s.Modified.ToLocalTime();
                int key = m.Year * 12 + m.Month - 1;
                if (key > last || key <= last - 48) continue;
                HashSet<string> p;
                if (!byMonth.TryGetValue(key, out p))
                {
                    p = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    byMonth[key] = p;
                }
                p.Add(s.ProjectDir);
                if (key < first) first = key;
            }
            if (byMonth.Count == 0) { _months = new int[0]; return; }
            first = Math.Min(first, last - 11);
            _months = new int[last - first + 1];
            foreach (KeyValuePair<int, HashSet<string>> kv in byMonth) _months[kv.Key - first] = kv.Value.Count;
            _monthsFrom = new DateTime(first / 12, first % 12 + 1, 1);
        }

        void ShowLibrary(PanelMode mode, SampleUsage use, SampleCopies copies, bool unknown)
        {
            _mode = mode;
            _set = null;
            _plugin = null;
            _arr = null;
            DropThumb();
            _folder = null;
            _sample = null;
            _use = use ?? SampleUsage.Empty;
            _copies = copies ?? SampleCopies.Empty;
            _unknown = unknown;
            _topFiles.Clear();
            _projects.Clear();
            _others = new List<SampleFile>();
            _months = new int[0];
            _chartHot = -1;
            _linkRowHot = -1;
            _scroll = 0;
            _scrollTarget = _scrollCurrent = 0;
            if (_scroller != null) _scroller.SyncPosition(0);
            _topHot = _waveHot = false;
            _topRect = Rectangle.Empty;
            _setRowHot = _pluginRowHot = -1;
            ApplyAction();
            Invalidate();
        }

        public bool ShowsSample(SampleFile f)
        {
            return _mode == PanelMode.Sample && _sample != null && f != null
                && string.Equals(_sample.Path, f.Path, StringComparison.OrdinalIgnoreCase);
        }

        public int SampleDurationMs { get { return _durationMs; } }

        public void SetWaveProgress(float t)
        {
            if (_wavePlaying && Math.Abs(t - _waveProgress) < 0.001f) return;
            _wavePlaying = true;
            _waveProgress = t;
            Invalidate(_waveRect);
        }

        public void StopWave()
        {
            if (!_wavePlaying) return;
            _wavePlaying = false;
            _waveProgress = 0f;
            Invalidate(_waveRect);
        }

        /// <summary>The wave and the format line, off the UI thread. A file only Live plays gets
        /// the format alone — there is no wave to read out of it.</summary>
        void LoadWave(SampleFile f)
        {
            string path = f.Path;
            bool wave = f.CanPreview;
            _waveFor = path;
            _wave = null;
            _format = "";
            _durationMs = 0;
            _wavePlaying = false;
            _waveProgress = 0f;
            int buckets = Math.Max(120, Width - Pad * 2);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                int ms = 0;
                string fmt = "";
                Waveform w = null;
                // A drive that went away mid-read throws — on a pool thread that would take
                // the whole program down.
                try
                {
                    fmt = MediaDecoder.Describe(path, out ms);
                    if (wave) w = WaveReader.Read(path, buckets);
                }
                catch (Exception ex)
                {
                    Diag.Line("samples: wave: " + ex.Message);
                    w = new Waveform();
                    w.Note = "cannot decode";
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        // Another sample was picked meanwhile — this answer is nobody's now.
                        if (!string.Equals(_waveFor, path, StringComparison.OrdinalIgnoreCase)) return;
                        _wave = w;
                        _format = fmt;
                        _durationMs = ms;
                        Invalidate();
                    });
                }
                catch { }
            });
        }

        public void OnArrangement(Arrangement a)
        {
            if (a == null || _set == null || a.Path != _set.Path) return;
            _arr = a;
            DropThumb();
            Invalidate();
        }

        void ApplyAction()
        {
            if (_mode != PanelMode.Set)
            {
                // The "Show in Explorer" button was removed: the plugin path became a link
                // itself, and the button at the bottom repeated what one wants to click anyway.
                _action.Visible = false;
                _toggle.Visible = false;
            }
            else
            {
                _action.Text = "Open in Live";
                _action.Visible = _set != null;
                _toggle.Visible = _set != null;
            }
        }

        /// <summary>
        /// Secondary actions as a popup rising from the button, exactly where the separate
        /// pills used to stand. The set of them depends on whether the set is already shown in
        /// the list on the left: there "Show in list", otherwise mending and collecting.
        /// </summary>
        void ShowActionMenu()
        {
            if (_set == null || _mode != PanelMode.Set) return;

            // A click on the button while the popup is open closes it first — the popup leaves
            // on any click outside itself, and only then does the click reach the button.
            // Without this check the button would reopen it at once, and the popup would look
            // impossible to close.
            if (Environment.TickCount - _menuClosedTick < 250) return;

            ContextMenuStrip m = DarkMenu.Create();
            if (_showInListRequested != null)
            {
                ToolStripMenuItem show = new ToolStripMenuItem("Show in list");
                show.Click += delegate { if (_showInListRequested != null) _showInListRequested(); };
                m.Items.Add(show);
            }
            else
            {
                // The order is that of the former column of pills: Collect All on top.
                ToolStripMenuItem collect = new ToolStripMenuItem("Export…");
                collect.ShortcutKeyDisplayString = "Ctrl+E";
                collect.Click += delegate { if (CollectRequested != null) CollectRequested(); };
                m.Items.Add(collect);

                ToolStripMenuItem rescue = new ToolStripMenuItem("Rescue project…");
                rescue.ShortcutKeyDisplayString = "Ctrl+R";
                rescue.Click += delegate { if (RescueRequested != null) RescueRequested(); };
                m.Items.Add(rescue);
            }

            // While the popup is open the button glyph is flipped — as on an expanded list.
            _openMenu = m;
            _toggle.Icon = Glyph.HiddenBtnsClose;
            _toggle.Invalidate();
            m.Closed += delegate
            {
                _openMenu = null;
                _menuClosedTick = Environment.TickCount;
                _toggle.Icon = Glyph.HiddenBtnsOpen;
                _toggle.Invalidate();
            };

            m.Show(_toggle, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        }

        void DropThumb()
        {
            if (_thumb != null) { _thumb.Dispose(); _thumb = null; }
            _thumbSize = Size.Empty;
        }

        // ------------------------------------------------------------------ layout

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int h = Sc(Theme.ControlH);
            int gap = Sc(8);
            _toggle.SetBounds(Pad, Height - Pad - h, h, h);
            _action.SetBounds(Pad + h + gap, Height - Pad - h, Math.Max(Sc(40), Width - Pad * 2) - h - gap, h);
            ClampScroll();
        }

        /// <summary>
        /// How far down content may be drawn (and where the "to the top" button stands, see
        /// PaintScrollTop). Room for the buttons is always reserved so the list does not jump
        /// when the button is there and then is not: a plugin has no row at all, a set has one
        /// (Open in Live and the secondary actions button). Secondary actions live in a popup
        /// and take up no room in the panel.
        /// </summary>
        int BodyBottom
        {
            get
            {
                int buttons = _mode != PanelMode.Set ? 0 : Sc(Theme.ControlH);
                return Height - Pad - buttons - Sc(16);
            }
        }

        /// <summary>
        /// We simply stop drawing list rows past the bottom boundary: clipping through
        /// Graphics.Clip will not do — TextRenderer draws past GDI+ and ignores the clip.
        /// </summary>
        bool Below(int y) { return y > BodyBottom; }

        void ClampScroll()
        {
            int max = Math.Max(0, _contentHeight - BodyBottom);
            if (_scroll > max) _scroll = max;
            if (_scroll < 0) _scroll = 0;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            // Over the volume the wheel turns it, in the player slider's steps of 5%.
            if (!_volRect.IsEmpty && _volRect.Contains(e.Location))
            {
                int steps = e.Delta / 120;
                if (steps == 0) steps = e.Delta > 0 ? 1 : -1;
                MoveVolume((float)Math.Round((_volume + steps * 0.05f) / 0.05f) * 0.05f);
            }
            else _scroller.OnMouseWheel(e.Delta, Sc(60));
            base.OnMouseWheel(e);
        }

        // ------------------------------------------------------------------- mouse

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_volDrag) VolumeAt(e.X);
            else { UpdateHot(e.Location); ShowTip(e.Location); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_volDrag) { _volDrag = false; Invalidate(_volRect); }
            base.OnMouseUp(e);
        }

        /// <summary>
        /// What is under the point: the hover state of every clickable thing in the panel. A
        /// press asks it again rather than trusting the last move — a pen or a tap may press
        /// with no move before it, and a move that came from somewhere else than the real
        /// cursor is followed at once by the system's "the mouse has left".
        /// </summary>
        void UpdateHot(Point p)
        {
            bool t = _arr != null && _arr.HasContent && _thumbRect.Contains(p);
            bool l = !_linkRect.IsEmpty && _linkRect.Contains(p);

            int rowHot = -1;
            for (int i = 0; i < _setRowRects.Count; i++)
                if (_setRowRects[i].Contains(p)) { rowHot = i; break; }

            int pluginRowHot = -1;
            for (int i = 0; i < _pluginRowRects.Count; i++)
                if (_pluginRowRects[i].Contains(p)) { pluginRowHot = i; break; }

            int linkRowHot = -1;
            for (int i = 0; i < _linkRects.Count; i++)
                if (_linkRects[i].Contains(p)) { linkRowHot = i; break; }

            // The chart's hit target is the column's whole slot, not only the painted column.
            int chartHot = -1;
            if (!_chartRect.IsEmpty && _chartRect.Contains(p) && _months.Length > 0)
                chartHot = Math.Min(_months.Length - 1,
                                    (p.X - _chartRect.X) * _months.Length / Math.Max(1, _chartRect.Width));

            // The wave is a button only where something will sound.
            bool wave = WaveClicked != null && _sample != null && _sample.CanPreview
                     && !_waveRect.IsEmpty && _waveRect.Contains(p);

            int taskHot = -1;
            if (_set != null && _mode == PanelMode.Set)
                for (int i = 0; i < _taskRects.Count; i++)
                    if (_taskRects[i].Contains(p)) { taskHot = i; break; }
            bool n = taskHot < 0 && _set != null && _mode == PanelMode.Set && _notesRect.Contains(p);
            bool add = _set != null && _mode == PanelMode.Set && _addRect.Contains(p);
            bool vol = !_volRect.IsEmpty && _volRect.Contains(p);
            bool up = !_topRect.IsEmpty && _topRect.Contains(p);
            int foldHot = -1;
            if (_mode == PanelMode.Set && _set != null)
                for (int i = 0; i < _foldRects.Count; i++)
                    if (_foldRects[i].Contains(p)) { foldHot = i; break; }
            if (up) { add = false; taskHot = -1; t = l = n = wave = vol = false; rowHot = pluginRowHot = linkRowHot = chartHot = foldHot = -1; }

            bool copyPluginsHot = false;
            bool pluginsSectionHot = false;
            if (_mode == PanelMode.Set && _set != null && _set.Plugins != null && _set.Plugins.Length > 0)
            {
                copyPluginsHot = !_copyPluginsRect.IsEmpty && _copyPluginsRect.Contains(p);
                pluginsSectionHot = copyPluginsHot
                    || (!_plugHeadRect.IsEmpty && _plugHeadRect.Contains(p))
                    || pluginRowHot >= 0
                    || (!_plugSectionRect.IsEmpty && _plugSectionRect.Contains(p));
            }

            if (t != _thumbHot || l != _linkHot || n != _notesHot || up != _topHot || wave != _waveHot
                || vol != _volHot || taskHot != _taskHot || add != _addHot
                || rowHot != _setRowHot || pluginRowHot != _pluginRowHot || linkRowHot != _linkRowHot
                || chartHot != _chartHot || copyPluginsHot != _copyPluginsHot || pluginsSectionHot != _pluginsSectionHot
                || foldHot != _foldHot)
            {
                _thumbHot = t; _linkHot = l; _notesHot = n; _topHot = up; _waveHot = wave; _volHot = vol;
                _taskHot = taskHot;
                _addHot = add;
                _setRowHot = rowHot; _pluginRowHot = pluginRowHot; _linkRowHot = linkRowHot; _chartHot = chartHot;
                _copyPluginsHot = copyPluginsHot; _pluginsSectionHot = pluginsSectionHot;
                _foldHot = foldHot;
                Cursor = (t || l || n || up || add || wave || vol || taskHot >= 0 || rowHot >= 0 || pluginRowHot >= 0 || linkRowHot >= 0 || _copyPluginsHot || foldHot >= 0)
                       ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            Tips.Hide(this);
            if (_thumbHot || _linkHot || _notesHot || _topHot || _waveHot || _volHot || _taskHot >= 0 || _addHot
                || _setRowHot >= 0 || _pluginRowHot >= 0 || _linkRowHot >= 0 || _chartHot >= 0
                || _copyPluginsHot || _pluginsSectionHot || _foldHot >= 0)
            {
                _foldHot = -1;
                _thumbHot = _linkHot = _notesHot = _topHot = _waveHot = _volHot = false;
                _taskHot = -1;
                _addHot = false;
                _setRowHot = -1;
                _pluginRowHot = -1;
                _linkRowHot = -1;
                _chartHot = -1;
                _copyPluginsHot = false;
                _pluginsSectionHot = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override bool WantsRightClick { get { return true; } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Tips.Hide(this);
            if (e.Button == MouseButtons.Left)
            {
                UpdateHot(e.Location);
                if (_copyPluginsHot)
                {
                    CopyPluginsToClipboard();
                    return;
                }
                if (_foldHot >= 0 && _foldHot < _foldKeys.Count)
                {
                    ToggleFold(_foldKeys[_foldHot]);
                    return;
                }
                if (_volHot)
                {
                    _volDrag = true;
                    VolumeAt(e.X);
                    return;
                }
                if (_topHot)
                {
                    _scroll = 0;
                    _scrollTarget = _scrollCurrent = 0;
                    if (_scroller != null) _scroller.SyncPosition(0);
                    _topHot = false;
                    Invalidate();
                    return;
                }
                if (_thumbHot && PreviewRequested != null) { PreviewRequested(); return; }
                if (_linkHot && RevealRequested != null) { RevealRequested(); return; }
                if (_taskHot >= 0 && _taskHot < _tasks.Count && _set != null)
                {
                    // The box ticks it, the words are there to be changed.
                    if (e.X >= Pad + Sc(18)) { EditTask(_taskHot); return; }
                    string dir = _set.ProjectDir;
                    int line = _tasks[_taskHot].Line;
                    Undo.Do("to-do", delegate { ProjectMeta.ToggleTask(dir, line); });
                    TaskWritten(dir);
                    return;
                }
                if (_addHot && _set != null)
                {
                    _field.Add(_set.ProjectDir);
                    PlaceField();
                    return;
                }
                if (_notesHot && _set != null && NotesRequested != null)
                {
                    NotesRequested(_set);
                    return;
                }
                if (_setRowHot >= 0 && _setRowHot < _setRowSets.Count && SetRequested != null)
                {
                    SetRequested(_setRowSets[_setRowHot]);
                    return;
                }
                if (_pluginRowHot >= 0 && _pluginRowHot < _pluginRowNames.Count && PluginRequested != null)
                {
                    PluginRequested(_pluginRowNames[_pluginRowHot]);
                    return;
                }
                if (_linkRowHot >= 0 && _linkRowHot < _linkClicks.Count)
                {
                    _linkClicks[_linkRowHot]();
                    return;
                }
                if (_waveHot && WaveClicked != null)
                {
                    // The same inset as the wave's own box in WaveView.PaintWave.
                    int inset = Sc(10);
                    float at = (e.X - _waveRect.X - inset) / (float)Math.Max(1, _waveRect.Width - inset * 2);
                    WaveClicked(Math.Max(0f, Math.Min(1f, at)));
                    return;
                }
                if (EmptyClicked != null) EmptyClicked();
            }
            else if (e.Button == MouseButtons.Right && TaskMenu(e.Location)) return;
            base.OnMouseDown(e);
        }

        // ---------------------------------------------------------------- drawing

        void PaintCard(Graphics g)
        {
            RectangleF card = new RectangleF(0, 0, Width, Height);
            Theme.PaintGlassSurface(this, g, card, Sc(Theme.CardR), Theme.GlassAlpha);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            _addRect = Rectangle.Empty;
            PaintAll(e);
            PlaceField();
        }

        void PaintAll(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            // The control's corners outside the rounded card are painted with the window
            // background — on glass that is Backdrop, and the corners then merge seamlessly
            // with the same glass around the panel, as on ordinary pills.
            Chrome.PaintBase(this, g, e.ClipRectangle, Surface);
            Theme.Smooth(g);

            PaintCard(g);

            int w = Width - Pad * 2;

            // The rubber-band overshoot past the edge — the same as in the list and on the
            // tiles.
            int over = _scroller != null ? (int)Math.Round(_scroller.Overscroll) : 0;
            int y = Pad - _scroll - over;

            // Every clickable rectangle is laid out anew by the paint below.
            _thumbRect = _linkRect = _topRect = _waveRect = _chartRect = _volRect = Rectangle.Empty;
            _copyPluginsRect = _plugHeadRect = _plugSectionRect = Rectangle.Empty;
            _setRowRects.Clear();
            _setRowSets.Clear();
            _pluginRowRects.Clear();
            _pluginRowNames.Clear();
            _linkRects.Clear();
            _tipRects.Clear();
            _tipTexts.Clear();
            _linkClicks.Clear();
            _foldRects.Clear();
            _foldKeys.Clear();

            if (_mode == PanelMode.Plugin) { PaintPlugin(g, Pad, y, w, over); return; }
            if (_mode == PanelMode.Folder) { PaintFolder(g, y, w, over); return; }
            if (_mode == PanelMode.Sample) { PaintSample(g, y, w, over); return; }

            if (_set == null)
            {
                PaintEmpty(g, Pad, w, "No set selected", EmptyHint);
                return;
            }

            // The heading and the weight of the whole project folder on one line — the same
            // number as in the list column.
            y = Header(g, _set.Name, MainForm.SizeMB(_set.ProjectSize), y, w) + Sc(16);

            y = Thumb(g, Pad, y, w) + Sc(16);

            // The path is itself the link: a separate "Show in Explorer…" line repeated what
            // one wants to click anyway. We do not underline it — it merely lightens.
            y = PathLine(g, _set.Path, Theme.FLabel, _linkHot ? Theme.Text : Theme.TextDim, Pad, y, w) + Sc(20);

            y = TagsAndNote(g, y, w);
            y = Versions(g, y, w);

            // Samples: TotalRefs counts only distinct clip samples (see ProjectIndex), so the
            // number sits in the heading, and the folders of the sample library the set takes
            // from follow under it — a click opens the folder on the Samples tab. A separate
            // "Files" heading over one number said little.
            int samplesY = y;
            string samplesHead = "Samples (" + _set.TotalRefs.ToString("N0", Inv) + ")";
            if (_setFolders != null && _setFolders.Count > 0 && !Folded("samples"))
            {
                List<KeyValuePair<SampleFolder, int>> folders = _setFolders;
                y = FoldHead(g, "samples", samplesHead, y, w);
                y = LinkList(g, "", folders.Count, folders.Count,
                             delegate (int i) { return LibraryTitle(folders[i].Key); },
                             delegate (int i) { return folders[i].Value.ToString("N0", Inv); },
                             delegate (int i)
                             {
                                 SampleFolder d = folders[i].Key;
                                 return (Action)delegate { if (LibraryFolderRequested != null) LibraryFolderRequested(d); };
                             }, y, w) + Sc(24);
            }
            else if (_setFolders != null && _setFolders.Count > 0)
                y = FoldHead(g, "samples", samplesHead, y, w) + Sc(24);
            else
                y = Line(g, samplesHead, Theme.FLabel, Theme.TextDim, Pad, y, w) + Sc(24);
            // Colour only when things are bad: the missing ones opposite the heading, as with
            // Plugins. A green zero promised an event that is not there.
            if (_set.MissingFiles > 0 && !Below(samplesY + Sc(28)))
                Chrome.DrawText(g, _set.MissingFiles + " missing", Theme.FLabel,
                    new Rectangle(Pad, samplesY, w, Sc(28)), Theme.Red, PanelRight);

            if (_set.Error.Length > 0)
                y = Wrapped(g, _set.Error, Theme.FLabel, Theme.Red, Pad, y, w) + Sc(24);

            // Plugins — the count of missing ones opposite the heading, by the same device as
            // Files.
            int plugSecY = y;
            Rectangle plugHead = new Rectangle(Pad, y, w, Sc(28));
            _plugHeadRect = plugHead;
            int missingW = 0;
            // Folds only when there is a list to fold: "only Live's own devices" is one line.
            bool canFold = _set.Plugins.Length > 0;
            bool plugFolded = canFold && Folded("plugins");
            int titleX = Pad;
            bool foldHot = false;
            string plugTitle = "Plugins" + " (" + _set.Plugins.Length + ")" + (plugFolded ? "" : ":");
            if (canFold)
            {
                titleX = FoldArrow(g, "plugins", y, out foldHot);
                int tw0 = TextRenderer.MeasureText(g, plugTitle, Theme.FLabel, new Size(w, Sc(28)), PanelLeft).Width;
                _foldRects.Add(new Rectangle(Pad, y, titleX - Pad + tw0, Sc(28)));
                _foldKeys.Add("plugins");
            }
            if (!Below(plugHead.Bottom))
            {
                Chrome.DrawText(g, plugTitle,
                                Theme.FLabel, new Rectangle(titleX, plugHead.Y, Pad + w - titleX, plugHead.Height),
                                foldHot ? Theme.Bright : Theme.TextDim, PanelLeft);
                if (_set.MissingPlugins > 0)
                {
                    string missingText = _set.MissingPlugins + " missing";
                    missingW = TextRenderer.MeasureText(missingText, Theme.FLabel).Width;
                    Chrome.DrawText(g, missingText, Theme.FLabel,
                        plugHead, Theme.Red, PanelRight);
                }

                if (_set.Plugins.Length > 0)
                {
                    int titleW = TextRenderer.MeasureText(plugTitle, Theme.FLabel).Width;
                    string btnText = "copy list";
                    int btnW = TextRenderer.MeasureText(g, btnText, Theme.FLabel, new Size(w, plugHead.Height), PanelLeft).Width;
                    int btnX = titleX + titleW + Sc(12);
                    int maxRight = Pad + w - (_set.MissingPlugins > 0 ? missingW + Sc(12) : 0);
                    if (btnX + btnW > maxRight) btnX = Math.Max(Pad, maxRight - btnW);
                    _copyPluginsRect = new Rectangle(btnX, plugHead.Y, btnW, plugHead.Height);

                    if (_pluginsSectionHot)
                    {
                        Color btnInk = _copyPluginsHot ? Theme.Bright : Theme.TextDim;
                        Chrome.DrawText(g, btnText, Theme.FLabel, _copyPluginsRect, btnInk, PanelLeft);
                        if (_copyPluginsHot)
                            Underline(g, btnText, Theme.FLabel, _copyPluginsRect, Theme.Bright);
                    }
                }
            }
            y += Sc(28) + Sc(8);

            if (plugFolded)
                _plugSectionRect = new Rectangle(Pad, plugSecY, w, Sc(28));
            else if (_set.Plugins.Length == 0)
                y = Line(g, "only Live's own devices",
                         Theme.FLabel, Theme.TextDim, Pad, y, w);
            else
            {
                int shown = 0;
                for (int i = 0; i < _set.Plugins.Length; i++)
                {
                    if (Below(y + Sc(28))) break;
                    MatchKind m = MatchKind.Exact;
                    if (Index != null)
                        m = Index.Inventory.Match(
                                i < _set.PluginUids.Length ? _set.PluginUids[i] : "", _set.Plugins[i]).Kind;

                    // A missing plugin is visible from the red text as it is — a caption next
                    // to each of them only duplicates what the number opposite the "Plugins"
                    // heading has already said. We do not change the colour under the cursor:
                    // red on a plugin that is not installed is a message rather than
                    // decoration, and a "white on hover" highlight erased it at exactly the
                    // moment the row is being looked at. That the row is clickable is said by
                    // the underline below.
                    bool hot = _pluginRowHot == shown;
                    Color c = m == MatchKind.Missing ? Theme.Red : Theme.Text;
                    Rectangle rr = new Rectangle(Pad, y, w, Sc(28));
                    Chrome.DrawText(g, _set.Plugins[i], Theme.FLabel, rr, c, PanelLeft);
                    if (m == MatchKind.OtherFormat)
                        Chrome.DrawText(g, "other format", Theme.FLabel,
                                        rr, Theme.TextDim, PanelRight);
                    // The same presentation as the clickable sets in a plugin's panel.
                    if (hot) Underline(g, _set.Plugins[i], Theme.FLabel, rr, c);
                    _pluginRowRects.Add(rr);
                    _pluginRowNames.Add(_set.Plugins[i]);
                    y += Sc(28);
                    shown++;
                }
                // The list can be longer than fits above the button at the bottom - as in the
                // list of sets on a plugin, we say outright how many more are hidden rather
                // than breaking off silently.
                if (_set.Plugins.Length > shown)
                {
                    if (!Below(y + Sc(28)))
                        y = Line(g, "… " + (_set.Plugins.Length - shown) + " more",
                                 Theme.FLabel, Theme.TextDim, Pad, y, w);
                    else
                        y += Sc(28) * (_set.Plugins.Length - shown);
                }
                _plugSectionRect = new Rectangle(Pad, plugSecY, w, Math.Max(Sc(28), y - plugSecY));
            }

            _contentHeight = y + _scroll + over + Pad;
            ClampScroll();

            PaintScrollTop(g);
        }

        /// <summary>
        /// The "to the top" button in the bottom-right corner of the panel body. A plugin's
        /// list of sets can run to a hundred rows, and going back to the header with the wheel
        /// takes a while.
        /// </summary>
        void PaintScrollTop(Graphics g)
        {
            if (_scroll < Sc(120)) { _topRect = Rectangle.Empty; return; }

            int d = Sc(30);
            _topRect = new Rectangle(Width - Pad - d, BodyBottom - d, d, d);
            Theme.PaintGlassSurface(this, g, _topRect, d / 2f,
                _topHot ? Theme.GlassSurfacePressedAlpha : Theme.GlassSurfaceHotAlpha);

            float cx = _topRect.X + d / 2f, cy = _topRect.Y + d / 2f, a = Sc(5);
            using (Pen pen = new Pen(_topHot ? Theme.Text : Theme.TextDim, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLines(pen, new PointF[] {
                    new PointF(cx - a, cy + a * 0.45f),
                    new PointF(cx, cy - a * 0.55f),
                    new PointF(cx + a, cy + a * 0.45f) });
            }
        }

        /// <summary>
        /// A project's tags and note. While there are none, one dim line with a glyph, so the
        /// feature can be discovered at all; as soon as something has been written, the line
        /// turns into tag chips and the text of the note. A click anywhere on the block opens
        /// the editor.
        /// </summary>
        int TagsAndNote(Graphics g, int y, int w)
        {
            string dir = _set.ProjectDir;
            List<string> tags = ProjectMeta.TagsOf(dir);
            string note = ProjectMeta.PlainOf(ProjectMeta.NoteOf(dir));
            _taskRects.Clear();
            _tasks.Clear();
            List<Todo> tasks = ProjectMeta.TasksIn(ProjectMeta.NoteOf(dir));

            int icon = Sc(15);
            int iconOffset = (int)Math.Round(icon * 0.16f);
            int iconLeft = Pad - iconOffset;
            int textX = Pad + Sc(14) + Sc(8);      // as in the to-dos under it, see Tasks
            int textW = w - (textX - Pad);
            int top = y;

            if (tags.Count == 0 && note.Length == 0)
            {
                Rectangle line = new Rectangle(iconLeft, y, w + iconOffset, Sc(24));
                Icons.Draw(g, Glyph.Tag,
                           // Exactly on the centre of the line: the 2 px lift here was fitted
                           // to text that the former correction in Chrome.DrawText raised by
                           // the same amount. The correction is gone — and so is the fitting.
                           new RectangleF(iconLeft, y + (Sc(24) - icon) / 2f, icon, icon),
                           _notesHot ? Theme.Text : Theme.TextDim, 1.3f);
                Chrome.DrawText(g, "Add tags or a note…",
                                Theme.FBadge, new Rectangle(textX, y, textW, Sc(24)),
                                _notesHot ? Theme.Text : Theme.TextDim, PanelLeft);
                _notesRect = line;
                return Tasks(g, tasks, y + Sc(24) + Sc(6), w) + Sc(14);
            }

            if (tags.Count > 0)
            {
                // The height comes from the font, by one calculation shared with every other
                // pill.
                int chipH = Chrome.PillHeight(Theme.FBadge);
                // No glyph: the pills read as tags by themselves, and the icon only ate into
                // the room for the first line.
                int cx = Pad, cy = y;
                foreach (string tag in tags)
                {
                    Size ts = TextRenderer.MeasureText(tag, Theme.FBadge);
                    int cw = Math.Min(w, ts.Width + Sc(18));
                    if (cx > Pad && cx + cw > Pad + w) { cx = Pad; cy += chipH + Sc(3); }
                    Rectangle chip = new Rectangle(cx, cy, cw, chipH);
                    Theme.FillRound(g, chip, chip.Height / 2f, Theme.Ink(0x26));
                    Chrome.DrawText(g, tag, Theme.FBadge,
                                    new Rectangle(chip.X, chip.Y + Chrome.PillTop(g, Theme.FBadge, chip.Height),
                                                  chip.Width, chip.Height),
                                    Theme.Text, Chrome.PillText);
                    cx += cw + Sc(6);
                }
                y = cy + chipH + Sc(8);
            }

            // The note is a section of the panel just like "Samples (8)" and "Plugins (8)": a dim
            // heading and text under it, in the same type size and on the same left boundary.
            // There is no glyph: the neighbouring sections have none either, and it alone stuck
            // out of the row.
            if (note.Length > 0)
            {
                y = Line(g, "Note", Theme.FLabel, _notesHot ? Theme.Text : Theme.TextDim,
                         Pad, y, w) + Sc(8);
                y = Wrapped(g, note, Theme.FLabel, Theme.Text, Pad, y, w) + Sc(4);
            }

            _notesRect = new Rectangle(iconLeft, top, w + iconOffset, Math.Max(Sc(24), y - top));
            return Tasks(g, tasks, y + Sc(8), w) + Sc(14);
        }

        /// <summary>The to-dos with their boxes, and a row to add one. The heading only over a
        /// list: alone, the row says enough by itself.</summary>
        int Tasks(Graphics g, List<Todo> tasks, int y, int w)
        {
            int box = Sc(14);
            int textX = Pad + box + Sc(8);
            int textW = Math.Max(Sc(40), w - box - Sc(8));

            if (tasks.Count > 0) y = Line(g, "To do", Theme.FLabel, Theme.TextDim, Pad, y, w) + Sc(8);
            foreach (Todo t in tasks)
            {
                int th = TextRenderer.MeasureText(g, t.Text, Theme.FLabel, new Size(textW, int.MaxValue), Chrome.Wrap).Height;
                int rowH = Math.Max(th, Sc(22));
                bool hot = _taskRects.Count == _taskHot;
                if (!Below(y + rowH))
                {
                    Rectangle b = new Rectangle(Pad, y + (Math.Min(rowH, Sc(22)) - box) / 2, box, box);
                    Chrome.PaintTick(g, b, t.Done, hot, Theme.Surface);
                    int ty = y + Math.Max(0, (Sc(22) - TextRenderer.MeasureText(g, "Ag", Theme.FLabel).Height) / 2);
                    Chrome.DrawText(g, t.Text, t.Done ? StrikeFont() : Theme.FLabel,
                                    new Rectangle(textX, ty, textW, th),
                                    t.Done ? Theme.TextDim : Theme.Text, Chrome.Wrap);
                }
                _taskRects.Add(new Rectangle(Pad - Sc(4), y, w + Sc(4), rowH));
                _tasks.Add(t);
                y += rowH + Sc(4);
            }

            _addRect = new Rectangle(Pad - Sc(4), y, w + Sc(4), Sc(24));
            if (!Below(_addRect.Bottom))
            {
                Color ink = _addHot ? Theme.Text : Theme.TextDim;
                Icons.Draw(g, Glyph.Plus, new RectangleF(Pad, y + (Sc(24) - box) / 2f, box, box), ink, 1.4f);
                Chrome.DrawText(g, "Add a to-do", Theme.FLabel, new Rectangle(textX, y, textW, Sc(24)), ink, PanelLeft);
            }
            return _addRect.Bottom;
        }

        // ------------------------------------------------------------- writing a to-do

        readonly TodoField _field = new TodoField();
        readonly List<Todo> _tasks = new List<Todo>();
        Rectangle _addRect;
        bool _addHot;

        /// <summary>A to-do is being typed: the keys belong to it, not to the list.</summary>
        public bool Typing { get { return _field.Typing; } }
        public bool TypedAnything { get { return _field.Box.Text.Length > 0; } }

        /// <summary>The field onto its row — after every paint, for that is where the rows get
        /// their places.</summary>
        void PlaceField()
        {
            if (!_field.Visible) return;
            Rectangle r = Rectangle.Empty;
            if (_set != null && _mode == PanelMode.Set
                && string.Equals(_field.Dir, _set.ProjectDir, StringComparison.OrdinalIgnoreCase))
            {
                if (_field.Adding) r = _addRect;
                else
                    for (int i = 0; i < _tasks.Count && i < _taskRects.Count; i++)
                        if (_tasks[i].Line == _field.Line)
                            r = new Rectangle(Pad + Sc(16), _taskRects[i].Y, _taskRects[i].Right - Pad - Sc(16), Sc(22));
            }
            // Another project came up in the panel: what is typed is kept for its own one. Not
            // from within a paint, though.
            if (r.IsEmpty) { _field.FinishLater(); return; }
            int h = Sc(28);
            r = new Rectangle(r.X, r.Y + (r.Height - h) / 2, r.Width, h);
            if (_field.Bounds != r) _field.Bounds = r;
        }

        void TaskWritten(string dir)
        {
            Invalidate();
            if (TasksChanged != null) TasksChanged(dir);
        }

        void EditTask(int i)
        {
            _field.Edit(_set.ProjectDir, _tasks[i].Line, _tasks[i].Text);
            PlaceField();
        }

        /// <summary>The right button: only a to-do has a menu here.</summary>
        bool TaskMenu(Point at)
        {
            if (_set == null || _mode != PanelMode.Set) return false;
            int i = _taskRects.FindIndex(delegate (Rectangle r) { return r.Contains(at); });
            if (i < 0 || i >= _tasks.Count) return false;
            string dir = _set.ProjectDir;
            Todo t = _tasks[i];
            TodoField.Menu(this, at,
                delegate { _field.Edit(dir, t.Line, t.Text); PlaceField(); },
                delegate
                {
                    Undo.Do("to-do", delegate { ProjectMeta.EditTask(dir, t.Line, t.Text, ""); });
                    TaskWritten(dir);
                }, null);
            return true;
        }

        Font _strike;
        Font StrikeFont()
        {
            if (_strike == null || _strike.Size != Theme.FLabel.Size || _strike.FontFamily.Name != Theme.FLabel.FontFamily.Name)
            {
                if (_strike != null) _strike.Dispose();
                _strike = new Font(Theme.FLabel, Theme.FLabel.Style | FontStyle.Strikeout);
            }
            return _strike;
        }

        /// <summary>
        /// The other .als files of the same folder. The sets list collapses them into one row,
        /// and without this block there would be nowhere to see what exactly is hidden under
        /// "+3". The rows are clickable: they show the chosen version even when it has no row
        /// of its own in the list.
        /// </summary>
        int Versions(Graphics g, int y, int w)
        {
            if (Index == null) return y;
            List<SetEntry> all = Index.InSameFolder(_set);
            if (all.Count < 2) return y;

            if (Folded("versions"))
                return FoldHead(g, "versions", "Versions (" + all.Count + ")", y, w) + Sc(14);
            y = FoldHead(g, "versions", "Versions (" + all.Count + ")", y, w) + Sc(4);

            foreach (SetEntry v in all)
            {
                if (Below(y + Sc(24))) break;
                bool current = ReferenceEquals(v, _set);
                bool hot = _setRowHot == _setRowRects.Count;
                Rectangle rr = new Rectangle(Pad, y, w, Sc(24));

                Color c = current ? Theme.Text : Theme.TextDim;
                string stamp = VersionStamp(v, all);
                Size ds = TextRenderer.MeasureText(g, stamp, Theme.FBadge, new Size(rr.Width, rr.Height), PanelRight);
                Chrome.DrawText(g, v.Name, Theme.FBadge,
                                new Rectangle(rr.X, rr.Y, rr.Width - ds.Width - Sc(8), rr.Height),
                                hot ? Theme.Bright : c, PanelLeft);
                Chrome.DrawText(g, stamp, Theme.FBadge, rr, Theme.TextDim, PanelRight);

                // We do not underline the current one even under the cursor: there is no point
                // clicking it.
                if (hot && !current) Underline(g, v.Name, Theme.FBadge, rr, Theme.Bright);

                _setRowRects.Add(rr);
                _setRowSets.Add(v);
                Tip(new Rectangle(rr.Right - ds.Width, rr.Y, ds.Width, rr.Height), Dates.Full(v.Modified));
                y += Sc(24);
            }
            return y + Sc(14);
        }

        /// <summary>A version's date in the Versions block, with the time when another version
        /// of the folder was saved the same day — two equal dates told nothing apart.</summary>
        internal static string VersionStamp(SetEntry v, List<SetEntry> all)
        {
            DateTime t = v.Modified.ToLocalTime();
            foreach (SetEntry o in all)
                if (!ReferenceEquals(o, v) && o.Modified.ToLocalTime().Date == t.Date)
                    return Dates.ShortWithTime(v.Modified);
            return Dates.Short(v.Modified);
        }

        /// <summary>
        /// An empty panel: a heading and what to do next. The glyph is gone from here — three
        /// grey bars above the words "nothing selected" read as a list item that for some
        /// reason does not click. We measure line heights with the font rather than with
        /// constants: at a fixed 24 and 22 pixels the tails of "g" and "p" were shaved off and
        /// the lines themselves merged into one.
        /// </summary>
        void PaintEmpty(Graphics g, int pad, int w, string title, string hint)
        {
            int th = TextRenderer.MeasureText("Ayg", Theme.FTitle).Height;
            int hh = TextRenderer.MeasureText("Ayg", Theme.FLabel).Height;
            int gap = Sc(10);
            int top = (Height - th - gap - hh) / 2;

            Chrome.DrawText(g, title, Theme.FTitle, new Rectangle(pad, top, w, th),
                            Theme.Ink(0xB4), Chrome.Center);
            Chrome.DrawText(g, hint, Theme.FLabel, new Rectangle(pad, top + th + gap, w, hh),
                            Theme.TextDim, Chrome.Center);
        }

        void PaintPlugin(Graphics g, int pad, int y, int w, int over)
        {
            PluginStat p = _plugin;
            if (p == null)
            {
                PaintEmpty(g, pad, w, "No plugin selected", "Pick one to see where it is used");
                return;
            }
            InstalledPlugin inst = p.Installed;

            y = Line(g, p.Name, Theme.FTitle, Theme.Text, pad, y, w) + Sc(2);
            y = Line(g, p.Vendor.Length > 0 ? p.Vendor : "unknown developer",
                     Theme.FLabel, Theme.TextDim, pad, y, w) + Sc(16);

            string state;
            Color stateColor;
            if (p.Match == MatchKind.Exact && (inst == null || !inst.FileMissing))
            {
                state = "installed";
                stateColor = Theme.Green;
            }
            else if (p.Match == MatchKind.OtherFormat)
            {
                state = "installed as " + (inst != null ? inst.Format : "?");
                stateColor = Theme.TextDim;
            }
            else
            {
                state = "not installed";
                stateColor = Theme.Red;
            }

            y = Row(g, "Status:", state, stateColor, pad, y, w);
            y = Row(g, "Format:", p.Format, Theme.Text, pad, y, w);
            if (inst != null)
            {
                y = Row(g, "Version:", inst.Version, Theme.Text, pad, y, w);
                y = Row(g, "Category:", inst.Category.Replace("|", " · "), Theme.Text, pad, y, w);
            }
            // The brackets are mandatory: "+" binds tighter than "?:", and without them the
            // expression collapsed into the single word " sets" and the number vanished.
            y = Row(g, "Used in:", Chrome.Plural(p.Sets, "set"),
                    p.Sets == 0 ? Theme.TextDim : Theme.Text, pad, y, w);
            y += Sc(16);

            // A plugin path is a link in itself, like a set path on a set.
            if (inst != null && inst.Path.Length > 0)
            {
                y = PathLine(g, inst.Path, Theme.FSmall,
                             inst.FileMissing ? Theme.Red : (_linkHot ? Theme.Text : Theme.TextDim),
                             pad, y, w) + Sc(20);
            }
            else _linkRect = Rectangle.Empty;

            List<SetEntry> users = _users;

            y = Line(g, "Projects (" + users.Count + ")", Theme.FLabel, Theme.TextDim, pad, y, w) + Sc(8);
            // if (users.Count == 0)
            //     y = Line(g, "not used anywhere — safe to uninstall",
            //              Theme.FLabel, Theme.TextDim, pad, y, w);
            int shown = 0;
            foreach (SetEntry s in users)
            {
                if (Below(y + Sc(28))) break;
                Rectangle rr = new Rectangle(pad, y, w, Sc(28));
                bool hot = _setRowHot == shown;
                Rectangle nr = rr;
                if (_userMore[shown] > 0)
                {
                    string more = "+" + _userMore[shown];
                    int mw = TextRenderer.MeasureText(more, Theme.FLabel).Width;
                    int nw = TextRenderer.MeasureText(s.Name, Theme.FLabel).Width;
                    nr.Width = Math.Min(w - mw - Sc(4), nw);
                    Chrome.DrawText(g, more, Theme.FLabel, new Rectangle(nr.Right + (nr.Width < nw ? Sc(4) : -Sc(4)), y, mw, rr.Height), Theme.TextDim, PanelLeft);
                }
                Chrome.DrawText(g, s.Name, Theme.FLabel, nr, hot ? Theme.Bright : Theme.Text, PanelLeft);
                if (hot) Underline(g, s.Name, Theme.FLabel, nr, Theme.Bright);
                _setRowRects.Add(rr);
                _setRowSets.Add(s);
                y += Sc(28);
                shown++;
            }
            // We count by the actual length of the list rather than by p.Sets: they ought to
            // match, but should they diverge, lying about "N more" is worse than showing
            // nothing.
            if (users.Count > shown)
            {
                if (!Below(y + Sc(28)))
                    y = Line(g, "… " + (users.Count - shown) + " more",
                             Theme.FLabel, Theme.TextDim, pad, y, w);
                else
                    // We allow for the height of the rows not drawn all the same, or the panel
                    // thinks itself shorter than it is and the tail cannot be scrolled to.
                    y += Sc(28) * (users.Count - shown);
            }

            _contentHeight = y + _scroll + over + pad;
            ClampScroll();

            PaintScrollTop(g);
        }

        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        void PaintFolder(Graphics g, int y, int w, int over)
        {
            SampleFolder d = _folder;
            if (d == null)
            {
                PaintEmpty(g, Pad, w, "No folder selected", "Pick a folder or a sample");
                return;
            }

            // A root's name is its whole path — as a heading it broke in the middle of a word;
            // the path stands in full right below it.
            string title = d.Name;
            if (d.Parent == null)
            {
                string last = System.IO.Path.GetFileName(d.Path.TrimEnd('\\'));
                if (last.Length > 0) title = last;
            }
            y = Header(g, title, MainForm.SizeMB(d.TotalBytes), y, w) + Sc(10);
            y = PathLink(g, d.Path, y, w) + Sc(16);

            FolderUse u = _unknown ? null : _use.Of(d);
            y = Row(g, "Samples:", d.TotalSamples.ToString("N0", Inv), Theme.Text, Pad, y, w);
            y = UseRow(g, "Used:", u == null ? null : u.Used.ToString("N0", Inv) + " · " + Share(u.Used, d.TotalSamples), "none", y, w);
            y = UseRow(g, "Projects:", u == null ? null : u.Projects.ToString("N0", Inv), "none", y, w);
            int dateY = y;
            y = UseRow(g, "Last used:", u == null ? null : Day(u.LastUsed), "never", y, w);
            if (u != null) Tip(new Rectangle(Pad, dateY, w, y - dateY), Dates.Full(u.LastUsed));
            dateY = y;
            if (d.Created != default(DateTime)) y = Row(g, "Created:", Day(d.Created), Theme.Text, Pad, y, w);
            if (y > dateY) Tip(new Rectangle(Pad, dateY, w, y - dateY), Dates.Full(d.Created));
            // How many of its samples lie elsewhere too, and what they weigh — the Copies column.
            int dupes = _copies.FilesIn(d);
            if (dupes > 0)
                y = Row(g, "Copies:", dupes.ToString("N0", Inv) + " · " + MainForm.SampleSize(_copies.BytesIn(d)),
                        Theme.Text, Pad, y, w);
            y += Sc(16);

            y = UsageChart(g, y, w);

            if (u != null && _topFiles.Count > 0)
            {
                // Ten at most, on purpose: the whole list is the Most used lens. At the right, how
                // many projects — the reason a sample is in the list.
                List<SampleFile> top = _topFiles;
                y = LinkList(g, "Most used (" + u.Used.ToString("N0", Inv) + ")", top.Count, u.Used,
                             delegate (int i) { return top[i].Name; },
                             delegate (int i) { return _use.Of(top[i]).Projects.ToString("N0", Inv); },
                             delegate (int i)
                             {
                                 SampleFile f = top[i];
                                 return (Action)delegate { if (SampleRequested != null) SampleRequested(f); };
                             }, y, w) + Sc(16);
            }

            y = ProjectsList(g, y, w);
            _contentHeight = y + _scroll + over + Pad;
            ClampScroll();
            PaintScrollTop(g);
        }

        void PaintSample(Graphics g, int y, int w, int over)
        {
            SampleFile f = _sample;
            if (f == null)
            {
                PaintEmpty(g, Pad, w, "No sample selected", "Pick a folder or a sample");
                return;
            }

            y = Header(g, f.Name, MainForm.SampleSize(f.Size), y, w) + Sc(16);

            // Where a set shows its arrangement, a sample shows its wave.
            _waveRect = new Rectangle(Pad, y, w, Sc(96));
            string hint = !f.CanPreview ? "only Live plays this file"
                        : _wave == null ? "reading…"
                        : _wave.Ok ? "" : _wave.Note;
            WaveView.PaintWave(g, _waveRect, _wave, _waveProgress, _wavePlaying, hint, Theme.Dpi);
            y = _waveRect.Bottom + Sc(16);

            // How loud it previews, right under what is heard — at the bottom of the panel it
            // was far from it. A file only Live plays has nothing to turn up.
            if (f.CanPreview)
            {
                _volRect = new Rectangle(Pad, _waveRect.Bottom + Sc(4), w, Sc(30));
                VolumeSlider.PaintSlider(g, _volRect, _volume, _volHot || _volDrag, Theme.SurfacePressed, Theme.Dpi);
                y = _volRect.Bottom + Sc(10);
            }

            y = PathLink(g, f.Path, y, w) + Sc(16);

            SampleUse u = _unknown ? null : _use.Of(f);
            if (_durationMs > 0) y = Row(g, "Duration:", Duration(_durationMs), Theme.Text, Pad, y, w);
            if (_format.Length > 0) y = Row(g, "Format:", _format, Theme.Text, Pad, y, w);
            y = UseRow(g, "Projects:", u == null ? null : u.Projects.ToString("N0", Inv), "none", y, w);
            int dateY = y;
            y = UseRow(g, "Last used:", u == null ? null : Day(u.LastUsed), "never", y, w);
            if (u != null) Tip(new Rectangle(Pad, dateY, w, y - dateY), Dates.Full(u.LastUsed));
            dateY = y;
            if (f.Created != default(DateTime)) y = Row(g, "Created:", Day(f.Created), Theme.Text, Pad, y, w);
            if (y > dateY) Tip(new Rectangle(Pad, dateY, w, y - dateY), Dates.Full(f.Created));
            y += Sc(16);

            y = UsageChart(g, y, w);

            // The same sound elsewhere in the library. Which copy the sets use says which one to
            // keep; a click shows it in the tree.
            if (_others.Count > 0)
            {
                List<SampleFile> others = _others;
                y = LinkList(g, "Copies (" + others.Count.ToString("N0", Inv) + ")", others.Count, others.Count,
                             delegate (int i) { return SampleIndex.Location(others[i].Folder); },
                             // "used" says which copy the sets take; the path needs the rest of the row.
                             delegate (int i) { return !_unknown && _use.Of(others[i]) != null ? "used" : ""; },
                             delegate (int i)
                             {
                                 SampleFile c = others[i];
                                 return (Action)delegate { if (SampleRequested != null) SampleRequested(c); };
                             }, y, w) + Sc(16);
            }

            y = ProjectsList(g, y, w);
            _contentHeight = y + _scroll + over + Pad;
            ClampScroll();
            PaintScrollTop(g);
        }

        /// <summary>A library folder as a set's panel lists it: under its root's own name, so the
        /// Samples of the User Library and a root called Samples do not read alike.</summary>
        static string LibraryTitle(SampleFolder d)
        {
            SampleFolder root = SampleIndex.RootOf(d);
            if (d == root) return d.Path;
            string r = System.IO.Path.GetFileName(root.Path.TrimEnd('\\'));
            return (r.Length > 0 ? r : root.Path.TrimEnd('\\')) + "\\" + d.Name;
        }

        static string Day(DateTime utc)
        {
            return Dates.Short(utc);
        }

        // ------------------------------------------------------------------- hints

        // The parts of the panel with something more to say than fits: the whole path, the
        // exact time of a short date. Collected as they are painted.
        readonly List<Rectangle> _tipRects = new List<Rectangle>();
        readonly List<string> _tipTexts = new List<string>();

        void Tip(Rectangle r, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            _tipRects.Add(r);
            _tipTexts.Add(text);
        }

        void ShowTip(Point p)
        {
            for (int i = 0; i < _tipRects.Count; i++)
                if (_tipRects[i].Contains(p) && p.Y < BodyBottom)
                { Tips.Zone(this, _tipRects[i], _tipTexts[i], ""); return; }
            Tips.Hide(this);
        }

        /// <summary>
        /// A heading and a column of rows that lead somewhere (see _linkRects). count rows are at
        /// hand out of total; "… N more" says the rest. Rows that do not fit above the bottom
        /// keep their height, so the tail can be scrolled to — as in the projects list.
        /// </summary>
        int LinkList(Graphics g, string heading, int count, int total, Func<int, string> text,
                     Func<int, string> note, Func<int, Action> click, int y, int w)
        {
            y = Line(g, heading, Theme.FLabel, Theme.TextDim, Pad, y, w) + Sc(8);
            int shown = 0;
            for (int i = 0; i < count; i++)
            {
                if (Below(y + Sc(28))) break;
                y = LinkRow(g, text(i), note(i), y, w, click(i));
                shown++;
            }
            if (shown < count) y += Sc(28) * (count - shown);
            else if (total > shown && !Below(y + Sc(28)))
                y = Line(g, "… " + (total - shown).ToString("N0", Inv) + " more", Theme.FLabel, Theme.TextDim, Pad, y, w);
            return y;
        }

        /// <summary>One such row: the text cut in the middle — a path keeps its last folder, a
        /// name its end, so "Kick 01.wav" and "Kick 02.wav" never look alike — a dim note at the
        /// right, and an underline under the cursor.</summary>
        int LinkRow(Graphics g, string text, string note, int y, int w, Action click)
        {
            Rectangle rr = new Rectangle(Pad, y, w, Sc(28));
            Rectangle nr = rr;
            if (!string.IsNullOrEmpty(note))
            {
                Chrome.DrawText(g, note, Theme.FLabel, rr, Theme.TextDim, PanelRight);
                int cw = TextRenderer.MeasureText(g, note, Theme.FLabel, rr.Size, PanelRight).Width;
                nr = new Rectangle(rr.X, rr.Y, Math.Max(0, rr.Width - cw - Sc(8)), rr.Height);
            }
            bool hot = _linkRowHot == _linkRects.Count;
            string shown = RowListView.FitPath(text, Theme.FLabel, nr.Width);
            Chrome.DrawText(g, shown, Theme.FLabel, nr, hot ? Theme.Bright : Theme.Text, PanelLeft);
            if (hot) Underline(g, shown, Theme.FLabel, nr, Theme.Bright);
            _linkRects.Add(rr);
            _linkClicks.Add(click);
            return y + Sc(28);
        }

        /// <summary>
        /// Projects by month (see CountMonths): a column a month, up to this one. One series, so
        /// no legend — the heading says what is counted. The peak carries its number; under the
        /// cursor a column lights up and the line below reads its count and month, where the two
        /// ends of the time axis stand otherwise. Thin columns with a gap between them, rounded
        /// at the value end and square on a hairline baseline — the chart specs of the dataviz
        /// method, in the panel's own inks.
        /// </summary>
        int UsageChart(Graphics g, int y, int w)
        {
            int n = _months.Length;
            if (n == 0) return y;
            y = Line(g, "Projects by month", Theme.FLabel, Theme.TextDim, Pad, y, w) + Sc(4);

            int peak = 0, peakAt = 0;
            for (int i = 0; i < n; i++) if (_months[i] > peak) { peak = _months[i]; peakAt = i; }

            int labelH = TextRenderer.MeasureText("0", Theme.FSmall).Height;
            int plotH = Sc(40);
            int lh = TextRenderer.MeasureText("Ag", Theme.FSmall).Height;
            Rectangle plot = new Rectangle(Pad, y + labelH, w, plotH);
            Rectangle axis = new Rectangle(Pad, plot.Bottom + Sc(4), w, lh);
            if (Below(axis.Bottom)) return axis.Bottom + Sc(16);       // scrolled to, it is drawn whole
            _chartRect = new Rectangle(Pad, y, w, labelH + plotH);

            float slot = plot.Width / (float)n;
            float gap = Math.Min(Sc(2), slot / 3f);
            float colW = Math.Min(Sc(24), slot - gap);
            float rad = Math.Min(Sc(4), colW / 2f);
            using (Pen baseline = new Pen(Theme.Hairline))
                g.DrawLine(baseline, plot.X, plot.Bottom, plot.Right, plot.Bottom);

            for (int i = 0; i < n; i++)
            {
                if (_months[i] == 0) continue;
                float h = Math.Max(Sc(3), plotH * _months[i] / (float)peak);
                RectangleF col = new RectangleF(plot.X + slot * i + (slot - colW) / 2f, plot.Bottom - h, colW, h);
                Color c = i == _chartHot ? Theme.Light : Color.FromArgb(0xFF, 0x8E, 0x8E, 0x93);
                using (GraphicsPath p = TopRounded(col, rad))
                using (SolidBrush b = new SolidBrush(c))
                    g.FillPath(b, p);
            }

            // The extreme gets its number, right above its column.
            string peakText = peak.ToString("N0", Inv);
            int pw = TextRenderer.MeasureText(g, peakText, Theme.FSmall).Width;
            int px = (int)Math.Round(plot.X + slot * peakAt + slot / 2f - pw / 2f);
            px = Math.Max(plot.X, Math.Min(plot.Right - pw, px));
            Chrome.DrawText(g, peakText, Theme.FSmall, new Rectangle(px, y, pw, labelH), Theme.TextDim, PanelLeft);

            if (_chartHot >= 0 && _chartHot < n)
            {
                // The value leads, the month follows.
                string value = Chrome.Plural(_months[_chartHot], "project");
                int vw = TextRenderer.MeasureText(g, value, Theme.FSmall, axis.Size, PanelLeft).Width;
                Chrome.DrawText(g, value, Theme.FSmall, axis, Theme.Text, PanelLeft);
                Chrome.DrawText(g, " · " + _monthsFrom.AddMonths(_chartHot).ToString("yyyy-MM"), Theme.FSmall,
                                new Rectangle(axis.X + vw, axis.Y, Math.Max(0, axis.Width - vw), axis.Height),
                                Theme.TextDim, PanelLeft);
            }
            else
            {
                Chrome.DrawText(g, _monthsFrom.ToString("yyyy-MM"), Theme.FSmall, axis, Theme.TextDim, PanelLeft);
                Chrome.DrawText(g, _monthsFrom.AddMonths(n - 1).ToString("yyyy-MM"), Theme.FSmall, axis, Theme.TextDim, PanelRight);
            }
            return axis.Bottom + Sc(16);
        }

        /// <summary>A column rounded at its value end and square at the baseline.</summary>
        static GraphicsPath TopRounded(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            if (rad < 0.5f || r.Height < rad * 2) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, rad * 2, rad * 2, 180, 90);
            p.AddArc(r.Right - rad * 2, r.Y, rad * 2, rad * 2, 270, 90);
            p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
            p.CloseFigure();
            return p;
        }

        /// <summary>A usage line: the value, or — while the sets are still being read — "…", or
        /// dim "none"/"never" when nothing uses it.</summary>
        int UseRow(Graphics g, string label, string value, string nothing, int y, int w)
        {
            if (value != null) return Row(g, label, value, Theme.Text, Pad, y, w);
            return Row(g, label, _unknown ? "…" : nothing, Theme.TextDim, Pad, y, w);
        }

        /// <summary>The projects of a folder or a sample, newest first, each under its newest
        /// set — a click goes to that set on the Sets tab, as from a plugin's panel. Names
        /// only, as there: a date beside them cut the longer ones short.</summary>
        int ProjectsList(Graphics g, int y, int w)
        {
            if (_projects.Count == 0) return y;
            y = Line(g, "Projects (" + _projects.Count.ToString("N0", Inv) + ")", Theme.FLabel, Theme.TextDim, Pad, y, w) + Sc(8);
            int shown = 0;
            foreach (SetEntry s in _projects)
            {
                if (Below(y + Sc(28))) break;
                bool hot = _setRowHot == shown;
                Rectangle rr = new Rectangle(Pad, y, w, Sc(28));
                Chrome.DrawText(g, s.Name, Theme.FLabel, rr, hot ? Theme.Bright : Theme.Text, PanelLeft);
                if (hot) Underline(g, s.Name, Theme.FLabel, rr, Theme.Bright);
                _setRowRects.Add(rr);
                _setRowSets.Add(s);
                y += Sc(28);
                shown++;
            }
            // As on a plugin: what did not fit is counted, and its height is kept so the tail
            // can be scrolled to.
            if (_projects.Count > shown)
            {
                if (!Below(y + Sc(28)))
                    y = Line(g, "… " + (_projects.Count - shown) + " more", Theme.FLabel, Theme.TextDim, Pad, y, w);
                else
                    y += Sc(28) * (_projects.Count - shown);
            }
            return y;
        }

        static string Share(int part, int whole)
        {
            if (whole <= 0) return "";
            double p = part * 100.0 / whole;
            if (p > 0 && p < 0.1) return "<0.1%";
            return p.ToString(p < 10 ? "0.0" : "0", Inv) + "%";
        }

        static string Duration(int ms)
        {
            if (ms < 60000) return (ms / 1000.0).ToString("0.0", Inv) + " s";
            int s = ms / 1000;
            return (s / 60) + ":" + (s % 60).ToString("00");
        }

        // ------------------------------------------------------------------ pieces

        /// <summary>
        /// The name and the weight on one line — the heading of every kind of panel. A name too
        /// long for it takes a second line rather than losing its end: names in a sample library
        /// run long ("Session Drums Multimic" already does not fit beside "12.31 GB").
        /// </summary>
        int Header(Graphics g, string name, string size, int y, int w)
        {
            int titleH = Sc(26);
            Size sw = TextRenderer.MeasureText(g, size, Theme.FLabel, new Size(w, titleH), PanelRight);
            int nw = w - sw.Width - Sc(10);
            Chrome.DrawText(g, size, Theme.FLabel, new Rectangle(Pad, y, w, titleH), Theme.TextDim, PanelRight);

            const TextFormatFlags oneLine = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            if (TextRenderer.MeasureText(g, name, Theme.FTitle, Size.Empty, oneLine).Width <= nw)
            {
                Chrome.DrawText(g, name, Theme.FTitle, new Rectangle(Pad, y, nw, titleH), Theme.Text, PanelLeft);
                return y + titleH;
            }

            // The first line stands where the one-line title would; the second, if even two
            // are not enough, ends in an ellipsis.
            int line = TextRenderer.MeasureText(g, "Ag", Theme.FTitle).Height;
            int top = y + (titleH - line) / 2;
            int h = Math.Min(line * 2, TextRenderer.MeasureText(g, name, Theme.FTitle, new Size(nw, int.MaxValue), Chrome.Wrap).Height);
            Chrome.DrawText(g, name, Theme.FTitle, new Rectangle(Pad, top, nw, h), Theme.Text,
                            Chrome.Wrap | TextFormatFlags.EndEllipsis);
            return top + h + (titleH - line) / 2;
        }

        /// <summary>A path that is itself the link to Explorer, as on a plugin.</summary>
        int PathLink(Graphics g, string path, int y, int w)
        {
            return PathLine(g, path, Theme.FSmall, _linkHot ? Theme.Text : Theme.TextDim, Pad, y, w);
        }

        /// <summary>One line, however long the path: three lines of folders pushed down
        /// everything the panel is opened for. The middle gives way (see FitPath), the whole of
        /// it is in the hint.</summary>
        int PathLine(Graphics g, string path, Font f, Color c, int x, int y, int w)
        {
            int h = TextRenderer.MeasureText(g, "Ag", f).Height + Sc(4);
            _linkRect = new Rectangle(x, y, w, h);
            Chrome.DrawText(g, RowListView.FitPath(path, f, w), f, _linkRect, c, PanelLeft);
            Tip(_linkRect, path);
            return _linkRect.Bottom;
        }

        /// <summary>Only this row and only to the width of its text — a link, not a
        /// button.</summary>
        void Underline(Graphics g, string text, Font f, Rectangle rr, Color c)
        {
            Size ts = TextRenderer.MeasureText(g, text, f, new Size(rr.Width, rr.Height), PanelLeft);
            int ly = rr.Y + (rr.Height + ts.Height) / 2;
            int lx = rr.X + UnderlinePad;
            using (Pen ln = new Pen(c))
                g.DrawLine(ln, lx, ly, lx + Math.Min(ts.Width, rr.Width - UnderlinePad), ly);
        }

        int Thumb(Graphics g, int x, int y, int w)
        {
            int h = (int)Math.Round(w * 180f / 302f);      // proportions from the mockup
            _thumbRect = new Rectangle(x, y, w, h);
            Theme.FillRound(g, _thumbRect, Sc(Theme.ThumbR), Theme.Bg);

            string hint = null;
            if (_arr == null) hint = "reading…";
            else if (_arr.Error != null) hint = "could not read the set";
            else if (!_arr.HasContent) hint = "arrangement is empty";

            if (hint != null)
            {
                Chrome.DrawText(g, hint, Theme.FSmall, _thumbRect, Theme.TextDim, Chrome.Center);
                return y + h;
            }

            int inset = Sc(6);
            Rectangle inner = Rectangle.Inflate(_thumbRect, -inset, -inset);
            if (inner.Width > 0 && inner.Height > 0)
            {
                if (_thumb == null || _thumbSize != inner.Size)
                {
                    if (!_thumbRendering)
                    {
                        _thumbRendering = true;
                        DropThumb();
                        Size sz = inner.Size;
                        float dpi = Theme.Dpi;
                        Arrangement arr = _arr;
                        System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                        {
                            RenderOptions o = new RenderOptions();
                            o.Dpi = dpi;
                            o.MaxLane = 10;
                            Bitmap bmp = ArrangementRender.ToBitmap(arr, sz.Width, sz.Height, o);
                            try
                            {
                                BeginInvoke((MethodInvoker)delegate
                                {
                                    _thumbRendering = false;
                                    // Another set was picked while this one was drawing (the
                                    // arrows run through the list faster than a picture draws):
                                    // the late picture is not this set's, and it went up under
                                    // the new name. The repaint draws the set on show instead.
                                    if (!ReferenceEquals(arr, _arr))
                                    {
                                        if (bmp != null) bmp.Dispose();
                                        Invalidate(_thumbRect);
                                        return;
                                    }
                                    DropThumb();
                                    _thumb = bmp;
                                    _thumbSize = sz;
                                    Invalidate(_thumbRect);
                                });
                            }
                            catch { if (bmp != null) bmp.Dispose(); }
                        });
                    }
                }
                if (_thumb != null) g.DrawImageUnscaled(_thumb, inner.Location);
            }

            // The magnifier in the corner hints that the preview opens full screen.
            int mg = Sc(18);
            RectangleF mr = new RectangleF(_thumbRect.Right - mg - Sc(8), _thumbRect.Bottom - mg - Sc(8), mg, mg);
            Icons.Draw(g, Glyph.Magnifier, mr, _thumbHot ? Theme.Bright : Theme.TextDim, 1.6f);
            return y + h;
        }

        // Every piece of text keeps its room but is drawn only above the bottom (see Below):
        // under the buttons it showed through the gap between them.
        int Line(Graphics g, string text, Font f, Color c, int x, int y, int w)
        {
            if (string.IsNullOrEmpty(text)) return y;
            int h = Sc(28);
            if (!Below(y + h)) Chrome.DrawText(g, text, f, new Rectangle(x, y, w, h), c, PanelLeft);
            return y + h;
        }

        int Wrapped(Graphics g, string text, Font f, Color c, int x, int y, int w)
        {
            if (string.IsNullOrEmpty(text)) return y;
            int h = TextRenderer.MeasureText(g, text, f, new Size(w, int.MaxValue), Chrome.Wrap).Height;
            if (!Below(y + h)) Chrome.DrawText(g, text, f, new Rectangle(x, y, w, h), c, Chrome.Wrap);
            return y + h;
        }

        /// <summary>
        /// A "label — value" line. The value is pushed right but not across the full width: a
        /// long value covered the label with itself (on "Category: Fx · Dynamics · Mastering"
        /// the colon disappeared under the first word of the value). The width for the value is
        /// counted as what remains after the label, and if it does not fit — an ellipsis.
        /// </summary>
        int Row(Graphics g, string label, string value, Color valueColor, int x, int y, int w)
        {
            if (string.IsNullOrEmpty(value)) return y;
            int h = Sc(28);
            if (Below(y + h)) return y + h;
            Chrome.DrawText(g, label, Theme.FLabel, new Rectangle(x, y, w, h), Theme.TextDim, PanelLeft);

            int lw = TextRenderer.MeasureText(g, label, Theme.FLabel, new Size(w, h), PanelLeft).Width;
            int vx = x + lw + Sc(12);
            int vw = Math.Max(Sc(24), x + w - vx);
            Chrome.DrawText(g, value, Theme.FLabel, new Rectangle(vx, y, vw, h), valueColor, PanelRight);
            return y + h;
        }

        void CopyPluginsToClipboard()
        {
            if (_set == null || _set.Plugins == null || _set.Plugins.Length == 0) return;

            List<string> installedLines = new List<string>();
            List<string> missingLines = new List<string>();

            for (int i = 0; i < _set.Plugins.Length; i++)
            {
                string name = _set.Plugins[i] ?? "";
                string uid = (i < _set.PluginUids.Length && _set.PluginUids[i] != null) ? _set.PluginUids[i] : "";

                PluginMatch match = default(PluginMatch);
                if (Index != null && Index.Inventory != null)
                {
                    match = Index.Inventory.Match(uid, name);
                }

                string plugin_name = name;
                string version = match.Plugin != null ? (match.Plugin.Version ?? "") : "";
                string format = match.Plugin != null
                    ? match.Plugin.Format
                    : (uid.StartsWith("vst3", StringComparison.OrdinalIgnoreCase) ? "VST3"
                       : uid.StartsWith("vst2", StringComparison.OrdinalIgnoreCase) ? "VST2"
                       : uid.StartsWith("au", StringComparison.OrdinalIgnoreCase) ? "AU" : "");
                string developer = (match.Plugin != null && !string.IsNullOrEmpty(match.Plugin.Vendor))
                    ? match.Plugin.Vendor
                    : (i < _set.PluginVendors.Length && _set.PluginVendors[i] != null ? _set.PluginVendors[i] : "");

                string line = string.Format("{0}\t{1}\t{2}\t{3}", plugin_name, version, format, developer);
                if (match.Found)
                    installedLines.Add(line);
                else
                    missingLines.Add(line);
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine(_set.Name);
            if (installedLines.Count > 0)
            {
                sb.AppendLine("Installed:");
                foreach (string line in installedLines)
                    sb.AppendLine(line);
            }
            if (missingLines.Count > 0)
            {
                sb.AppendLine("Missing:");
                foreach (string line in missingLines)
                    sb.AppendLine(line);
            }

            try
            {
                Clipboard.SetText(sb.ToString().TrimEnd());
                if (StatusToastRequested != null)
                    StatusToastRequested("Plugin list copied to clipboard");
            }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_scroller != null) _scroller.Dispose();
                DropThumb();
            }
            base.Dispose(disposing);
        }
    }
}


