using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// The right third of the summary: the left says how much was done, this part is where one
    /// goes on from. Three tabs over one place: the project worked on last, the open to-dos of
    /// every project, and the latest renders.
    ///
    /// Drawn by the panel like the rest of it: the rectangles are set in LayoutSide, painting
    /// and the mouse only read them. The actions on a project belong to the owner and go out as
    /// events.
    /// </summary>
    public sealed partial class OverviewPanel
    {
        const int TabContinue = 0, TabTodo = 1, TabRenders = 2;
        static readonly string[] TabNames = { "Continue", "To do", "Renders" };

        int _tab;

        /// <summary>The open tab, 0..2 — remembered between runs.</summary>
        public int Tab
        {
            get { return _tab; }
            set { _tab = Math.Max(0, Math.Min(TabNames.Length - 1, value)); }
        }

        /// <summary>The control the panel is drawn on — answers of the background reading come
        /// back through it.</summary>
        public Control Owner;

        /// <summary>Is the project put away by a hidden tag ("done", "archive")? It is not what
        /// one goes on with, and its to-dos are not to be done.</summary>
        public Func<SetEntry, bool> PutAway;

        /// <summary>The picture of the arrangement, or null while there is none.</summary>
        public Func<SetEntry, Bitmap> Art;

        public Func<SetEntry, bool> Sounding;

        public event Action<SetEntry> OpenRequested;
        public event Action<SetEntry> PlayRequested;
        public event Action<SetEntry> PreviewRequested;
        public event Action<SetEntry> PickRequested;    // to the project's tile

        public event Action<SetEntry> AddRequested;             // the "Add a to-do" row
        public event Action<SetEntry, int, string> EditRequested;
        public event Action Ticked;
        public event Action TargetRequested;                    // which project the new one is for

        // ---------------------------------------------------------------- the data

        sealed class Row
        {
            public SetEntry Set;
            public Rectangle Bounds;

            // A to-do: its line in the note and whether it is ticked by now. A ticked one stays
            // in place until the next layout: vanishing under the cursor it could not be
            // unticked, and the next one would slide under the second click.
            public int Line = -1;
            public string Text = "";
            public bool Done;

            public RenderFile File;
        }

        Font _tabFont = Theme.FHead;

        object _projectsOf;
        readonly List<SetEntry> _projects = new List<SetEntry>();

        /// <summary>One set per project folder, its newest version, the latest worked on
        /// first.</summary>
        List<SetEntry> ProjectsByDate()
        {
            if (Index == null) { _projects.Clear(); return _projects; }
            if (ReferenceEquals(_projectsOf, Index.Sets)) return _projects;

            _projectsOf = Index.Sets;
            Dictionary<string, SetEntry> newest = new Dictionary<string, SetEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (SetEntry s in Index.Sets)
            {
                SetEntry had;
                if (s.IsBackup || string.IsNullOrEmpty(s.ProjectDir)) continue;
                if (!newest.TryGetValue(s.ProjectDir, out had) || s.Modified > had.Modified) newest[s.ProjectDir] = s;
            }
            _projects.Clear();
            _projects.AddRange(newest.Values);
            _projects.Sort(delegate (SetEntry a, SetEntry b) { return b.Modified.CompareTo(a.Modified); });
            return _projects;
        }

        static void OpenTasks(SetEntry s, List<Row> into)
        {
            string note = ProjectMeta.NoteOf(s.ProjectDir);
            if (note.Length == 0) return;
            foreach (Todo t in ProjectMeta.TasksIn(note))
                if (!t.Done) into.Add(new Row { Set = s, Line = t.Line, Text = t.Text });
        }

        // ---------------------------------------------------------------- layout

        enum Part { None, Tab, Tick, Task, Add, AddTo, Project, Listen, Open, Art, Render, More }

        /// <summary>A place that answers the mouse.</summary>
        sealed class Zone
        {
            public Part Part;
            public int Index;
            public Rectangle Bounds;
        }

        readonly List<Zone> _zones = new List<Zone>();
        readonly List<Row> _rows = new List<Row>();
        readonly List<int> _tabX = new List<int>();
        Rectangle _side, _art, _name, _info, _open, _listen, _note, _more, _add, _addTo;
        SetEntry _last;

        /// <summary>The project a new to-do goes to: on the To do tab one can pick it, until
        /// then it is the one worked on last.</summary>
        SetEntry _target;
        string _targetDir = "";
        int _openCount, _left;
        bool _expanded;
        string _noteText = "";
        int _width, _top;
        int _hotZone = -1;

        const int TaskH = 34;
        const int RenderRows = 4;

        void Add(Part part, int index, Rectangle r)
        {
            _zones.Add(new Zone { Part = part, Index = index, Bounds = r });
        }

        /// <summary>
        /// Lay out the block right of the calendar and return its bottom edge. A window too
        /// narrow for it goes without: the block squeezed under the calendar would push the
        /// projects themselves off a small screen.
        /// </summary>
        int LayoutSide(int x, int width, int headY, int y, int bottom)
        {
            _zones.Clear();
            _rows.Clear();
            _tabX.Clear();
            _hotZone = -1;
            _side = _art = _name = _info = _open = _listen = _note = _more = _add = _addTo = Rectangle.Empty;
            _last = _target = null;
            _left = 0;

            List<SetEntry> projects = new List<SetEntry>();
            foreach (SetEntry s in ProjectsByDate())
                if (PutAway == null || !PutAway(s)) projects.Add(s);
            if (projects.Count == 0 || width < Sc(250)) return bottom;

            _target = projects[0];
            if (_tab == TabTodo)
                foreach (SetEntry s in projects)
                    if (string.Equals(s.ProjectDir, _targetDir, StringComparison.OrdinalIgnoreCase)) { _target = s; break; }

            List<Row> tasks = new List<Row>();
            foreach (SetEntry s in projects) OpenTasks(s, tasks);
            _openCount = tasks.Count;

            // In a narrow window three headings do not fit in their size, and "Renders" was cut.
            _tabFont = Theme.FHead;
            int all = _openCount > 0 ? TextRenderer.MeasureText(_openCount.ToString(), Theme.FLabel).Width : 0;
            foreach (string name in TabNames) all += TextRenderer.MeasureText(name, Theme.FHead).Width;
            if (all > width) _tabFont = Theme.FTitle;

            int tx = x;
            for (int i = 0; i < TabNames.Length; i++)
            {
                int tw = TextRenderer.MeasureText(TabNames[i], _tabFont).Width;
                _tabX.Add(tx);
                if (i == TabTodo && _openCount > 0)
                    tw += TextRenderer.MeasureText(_openCount.ToString(), Theme.FLabel).Width - Sc(4);
                Add(Part.Tab, i, new Rectangle(tx, headY, tw, _headH));
                tx += tw + Sc(width < Sc(400) ? 2 : 10);
            }

            int h = Math.Max(bottom - y, Sc(224));
            _side = new Rectangle(x, y, width, h);
            if (_tab == TabContinue) LayoutContinue(projects[0]);
            else if (_tab == TabTodo) LayoutTodo(tasks);
            else LayoutRenders(projects);
            return _side.Bottom;
        }

        void LayoutContinue(SetEntry s)
        {
            _last = s;
            int pad = Sc(10);
            int x = _side.X + Sc(14), right = _side.Right - Sc(14);

            if (_side.Width >= Sc(400))
            {
                _art = new Rectangle(_side.X + pad, _side.Y + pad, _side.Width * 46 / 100, _side.Height - pad * 2);
                x = _art.Right + Sc(14);
            }

            int nameH = TextRenderer.MeasureText("Ag", Theme.FTitle).Height;
            int infoH = TextRenderer.MeasureText("Ag", Theme.FLabel).Height;
            // Four points back: GDI sets the first letter that far inside its box, and the words
            // have to start where the ticks and the button under them do.
            int tx = x - Sc(4);
            _name = new Rectangle(tx, _side.Y + Sc(12), right - tx, nameH);
            _info = new Rectangle(tx, _name.Bottom + Sc(1), right - tx, infoH);

            int bh = Sc(32), by = _side.Bottom - Sc(12) - bh;
            int bw = Math.Min(right - x, TextRenderer.MeasureText("Open in Live", Theme.FButton).Width + Sc(24));
            _open = new Rectangle(x, by, bw, bh);
            if (s.HasRenders)
            {
                int d = Sc(34);
                _listen = _art.IsEmpty
                    ? new Rectangle(_open.Right + Sc(8), by, bh, bh)
                    : new Rectangle(_art.Right - d - Sc(8), _art.Bottom - d - Sc(8), d, d);
            }

            int y = _info.Bottom + Sc(8), end = by - Sc(6), step = Sc(26);
            List<Row> tasks = new List<Row>();
            OpenTasks(s, tasks);
            if (tasks.Count > 0)
            {
                int room = Math.Max(2, (end - y) / step - 1);        // one row is for adding
                int n = tasks.Count <= room ? tasks.Count : room - 1;
                _left = tasks.Count - n;
                for (int i = 0; i < n; i++, y += step)
                {
                    tasks[i].Bounds = new Rectangle(x, y, right - x, step);
                    _rows.Add(tasks[i]);
                    AddTask(i, tasks[i].Bounds);
                }
                if (_left > 0) { _more = new Rectangle(x, y, right - x, step); Add(Part.More, 0, _more); y += step; }
            }
            else
            {
                // No to-dos: the note itself says where the work stopped.
                _noteText = ProjectMeta.PlainOf(ProjectMeta.NoteOf(s.ProjectDir));
                int lines = (end - step - y) / Math.Max(1, infoH);
                if (_noteText.Length > 0 && lines > 0)
                {
                    _note = new Rectangle(tx, y, right - tx, lines * infoH);
                    y = _note.Bottom + Sc(2);
                }
            }
            _add = new Rectangle(x, y, right - x, step);
            Add(Part.Add, 0, _add);

            Add(Part.Open, 0, _open);
            if (!_listen.IsEmpty) Add(Part.Listen, 0, _listen);
            if (!_art.IsEmpty) Add(Part.Art, 0, _art);
            Add(Part.Project, -1, Rectangle.Union(_name, _info));
        }

        void LayoutTodo(List<Row> tasks)
        {
            int pad = Sc(10), step = Sc(TaskH);
            int room = Math.Max(2, (_side.Height - pad * 2) / step - 1);     // the first row is for adding
            bool all = _expanded || tasks.Count <= room;
            int n = all ? tasks.Count : room - 1;
            _left = tasks.Count - n;
            bool more = tasks.Count > room;      // "Show less" as well once it is unfolded

            int used = pad * 2 + (1 + n + (more ? 1 : 0)) * step;
            if (used > _side.Height) _side.Height = used;

            int y = _side.Y + pad;
            _add = new Rectangle(_side.X + Sc(14), y, _side.Width - Sc(28), step);
            int tw = Math.Min(_add.Width * 2 / 5, TextRenderer.MeasureText(_target.Name, Theme.FLabel).Width + Sc(18));
            _addTo = new Rectangle(_add.Right - tw, y, tw, step);
            _add.Width -= tw + Sc(8);
            Add(Part.AddTo, 0, _addTo);
            Add(Part.Add, 0, _add);
            y += step;

            for (int i = 0; i < n; i++, y += step)
            {
                Row r = tasks[i];
                r.Bounds = new Rectangle(_side.X + Sc(14), y, _side.Width - Sc(28), step);
                _rows.Add(r);
                Rectangle p = ProjectOf(r);
                Add(Part.Project, i, p);
                AddTask(i, new Rectangle(r.Bounds.X, y, p.X - r.Bounds.X - Sc(8), step));
            }
            if (more)
            {
                _more = new Rectangle(_side.X + Sc(14), y, _side.Width - Sc(28), step);
                Add(Part.More, 0, _more);
            }
        }

        /// <summary>A to-do is two places: the box ticks it, the words are there to be
        /// changed.</summary>
        void AddTask(int i, Rectangle r)
        {
            int box = Sc(24);
            Add(Part.Tick, i, new Rectangle(r.X - Sc(6), r.Y, box, r.Height));
            Add(Part.Task, i, new Rectangle(r.X + box - Sc(6), r.Y, r.Width - box + Sc(6), r.Height));
        }

        /// <summary>The project's name at the right end of a to-do, as wide as the name but no
        /// more than two fifths of the row.</summary>
        Rectangle ProjectOf(Row r)
        {
            int w = Math.Min(r.Bounds.Width * 2 / 5, TextRenderer.MeasureText(r.Set.Name, Theme.FLabel).Width + Sc(4));
            return new Rectangle(r.Bounds.Right - w, r.Bounds.Y, w, r.Bounds.Height);
        }

        void LayoutRenders(List<SetEntry> projects)
        {
            // One row per project, its latest render — the one the play button of its tile
            // plays. The walk over the disk is the scan's, see SetEntry.LastRender.
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<Row> all = new List<Row>();
            foreach (SetEntry s in projects)
                if (s.LastRender != null && seen.Add(s.LastRender.Path)) all.Add(new Row { Set = s, File = s.LastRender });
            all.Sort(delegate (Row a, Row b) { return b.File.Modified.CompareTo(a.File.Modified); });

            int gap = Sc(CardGap);
            int h = (_side.Height - gap * (RenderRows - 1)) / RenderRows;
            for (int i = 0; i < all.Count && i < RenderRows; i++)
            {
                all[i].Bounds = new Rectangle(_side.X, _side.Y + i * (h + gap), _side.Width, h);
                _rows.Add(all[i]);
                Add(Part.Listen, i, DiscOf(all[i]));
                Add(Part.Render, i, all[i].Bounds);
            }
        }

        Rectangle DiscOf(Row r)
        {
            int d = Sc(30);
            return new Rectangle(r.Bounds.X + Sc(12), r.Bounds.Y + (r.Bounds.Height - d) / 2, d, d);
        }

        /// <summary>The block changed by itself: only if the height did does the owner have
        /// anything to move.</summary>
        void Relayout()
        {
            int was = Bounds.Height;
            Layout(_width, _top);
            if (Bounds.Height != was && LayoutChanged != null) LayoutChanged();
            else if (Repaint != null) Repaint();
        }

        // ---------------------------------------------------------------- drawing

        bool IsHot(Part part, int index)
        {
            return _hotZone >= 0 && _hotZone < _zones.Count
                && _zones[_hotZone].Part == part && _zones[_hotZone].Index == index;
        }

        void PaintSide(Graphics g, Control owner, int dy)
        {
            if (_side.IsEmpty) return;

            for (int i = 0; i < TabNames.Length; i++)
            {
                Color ink = i == _tab ? Theme.Text
                          : IsHot(Part.Tab, i) ? Theme.Interpolate(Theme.TextDim, Theme.Text, 0.6f) : Theme.TextDim;
                int w = TextRenderer.MeasureText(TabNames[i], _tabFont).Width;
                Rectangle head = new Rectangle(_tabX[i], _title.Y + dy, w, _title.Height);
                Chrome.DrawText(g, TabNames[i], _tabFont, head, ink, Chrome.Left);
                if (i == TabTodo && _openCount > 0)
                    Chrome.DrawText(g, _openCount.ToString(), Theme.FLabel,
                                    new Rectangle(head.Right - Sc(4), head.Y + Sc(1), Sc(60), head.Height), Theme.TextDim, Chrome.Left);
            }

            if (_tab == TabContinue) PaintContinue(g, owner, dy);
            else if (_tab == TabTodo) PaintTodo(g, owner, dy);
            else PaintRenders(g, owner, dy);
        }

        void PaintContinue(Graphics g, Control owner, int dy)
        {
            SetEntry s = _last;
            if (s == null) return;
            Theme.PaintGlassSurface(owner, g, Shift(_side, dy), Sc(10), Theme.GlassSurfaceAlpha);
            if (!_art.IsEmpty) PaintArt(g, s, Shift(_art, dy));

            Chrome.DrawText(g, s.Name, Theme.FTitle, Shift(_name, dy),
                            IsHot(Part.Project, -1) ? Theme.Bright : Theme.Text, Chrome.CellLeft);
            string info = Dates.Short(s.Modified);
            if (s.Tempo > 0) info += "  ·  " + s.Tempo.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " BPM";
            if (s.Key.Length > 0) info += "  ·  " + s.Key;
            Chrome.DrawText(g, info, Theme.FLabel, Shift(_info, dy), Theme.TextDim, Chrome.CellLeft);

            for (int i = 0; i < _rows.Count; i++)
                PaintTask(g, _rows[i], Shift(_rows[i].Bounds, dy), IsHot(Part.Tick, i));
            PaintAdd(g, dy);
            if (!_more.IsEmpty) PaintMore(g, _left + " more", dy);
            if (!_note.IsEmpty)
                Chrome.DrawText(g, _noteText, Theme.FLabel, Shift(_note, dy), Theme.TextDim,
                                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak
                                | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

            Rectangle o = Shift(_open, dy);
            Theme.FillRound(g, o, o.Height / 2f, IsHot(Part.Open, 0) ? Theme.Bright : Theme.Light);
            Chrome.DrawText(g, "Open in Live", Theme.FButton, o, Theme.OnLight, Chrome.CellCenter);
            if (!_listen.IsEmpty) PaintDisc(g, s, Shift(_listen, dy), IsHot(Part.Listen, 0));
        }

        Bitmap _artCache;
        Bitmap _artOf;

        /// <summary>The arrangement across the whole width, in the proportions of a tile: the
        /// block is taller than that, and stretched to fill it the tracks would come out as
        /// slabs.</summary>
        void PaintArt(Graphics g, SetEntry s, Rectangle r)
        {
            Theme.FillRound(g, r, Sc(Theme.ThumbR), Theme.Bg);
            Bitmap art = Art != null ? Art(s) : null;
            if (art == null) return;

            Rectangle fit = Rectangle.Inflate(r, -Sc(6), -Sc(6));
            int h = Math.Min(fit.Height, fit.Width * 56 / 100);
            fit = new Rectangle(fit.X, fit.Y + (fit.Height - h) / 2, fit.Width, h);
            if (fit.Width <= 0 || h <= 0) return;

            // Scaled once and then drawn as it is. The original belongs to the owner, who may
            // throw it away at any time — it is only ever compared by reference here.
            if (_artCache == null || !ReferenceEquals(_artOf, art) || _artCache.Size != fit.Size)
            {
                if (_artCache != null) _artCache.Dispose();
                _artCache = new Bitmap(fit.Width, fit.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (Graphics ag = Graphics.FromImage(_artCache))
                {
                    ag.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    ag.DrawImage(art, 0, 0, fit.Width, fit.Height);
                }
                _artOf = art;
            }
            g.DrawImageUnscaled(_artCache, fit.X, fit.Y);
        }

        void PaintTodo(Graphics g, Control owner, int dy)
        {
            Theme.PaintGlassSurface(owner, g, Shift(_side, dy), Sc(10), Theme.GlassSurfaceAlpha);
            PaintAdd(g, dy);
            Rectangle to = Shift(_addTo, dy);
            Color toInk = IsHot(Part.AddTo, 0) ? Theme.Text : Theme.TextDim;
            Chrome.DrawText(g, _target.Name, Theme.FLabel, new Rectangle(to.X, to.Y, to.Width - Sc(14), to.Height), toInk, Chrome.CellRight);
            Icons.Draw(g, Glyph.ChevronDown, new RectangleF(to.Right - Sc(13), to.Y + (to.Height - Sc(10)) / 2f, Sc(10), Sc(10)), toInk, 1.3f);
            if (_rows.Count == 0)
            {
                PaintEmpty(g, dy, "Nothing left to do", "");
                return;
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                Row r = _rows[i];
                Rectangle p = ProjectOf(r);
                Rectangle t = new Rectangle(r.Bounds.X, r.Bounds.Y, p.X - r.Bounds.X - Sc(8), r.Bounds.Height);
                PaintTask(g, r, Shift(t, dy), IsHot(Part.Tick, i));
                Chrome.DrawText(g, r.Set.Name, Theme.FLabel, Shift(p, dy),
                                IsHot(Part.Project, i) ? Theme.Text : Theme.TextDim, Chrome.CellRight);
            }
            if (!_more.IsEmpty) PaintMore(g, _left > 0 ? _left + " more" : "Show less", dy);
        }

        void PaintAdd(Graphics g, int dy)
        {
            Rectangle r = Shift(_add, dy);
            Color ink = IsHot(Part.Add, 0) ? Theme.Text : Theme.TextDim;
            int box = Sc(14);
            Icons.Draw(g, Glyph.Plus, new RectangleF(r.X, r.Y + (r.Height - box) / 2f, box, box), ink, 1.4f);
            Chrome.DrawText(g, "Add a to-do", Theme.FLabel,
                            new Rectangle(r.X + box + Sc(6), r.Y, r.Width - box - Sc(6), r.Height), ink, Chrome.CellLeft);
        }

        void PaintMore(Graphics g, string text, int dy)
        {
            Rectangle r = Shift(_more, dy);
            int x = Sc(14) + Sc(6);                 // under the texts, past the boxes
            Chrome.DrawText(g, text, Theme.FLabel, new Rectangle(r.X + x, r.Y, r.Width - x, r.Height),
                            IsHot(Part.More, 0) ? Theme.Text : Theme.TextDim, Chrome.CellLeft);
        }

        Font _strike;

        void PaintTask(Graphics g, Row r, Rectangle at, bool hot)
        {
            int box = Sc(14);
            Chrome.PaintTick(g, new Rectangle(at.X, at.Y + (at.Height - box) / 2, box, box), r.Done, hot,
                             Theme.Surface);
            if (r.Done && _strike == null) _strike = new Font(Theme.FLabel, Theme.FLabel.Style | FontStyle.Strikeout);
            Rectangle text = new Rectangle(at.X + box + Sc(6), at.Y, at.Width - box - Sc(6), at.Height);
            Chrome.DrawText(g, r.Text, r.Done ? _strike : Theme.FLabel, text,
                            r.Done ? Theme.TextDim : Theme.Text, Chrome.CellLeft);
        }

        void PaintRenders(Graphics g, Control owner, int dy)
        {
            if (_rows.Count == 0)
            {
                Theme.PaintGlassSurface(owner, g, Shift(_side, dy), Sc(10), Theme.GlassSurfaceAlpha);
                if (Index != null && !Index.RendersKnown) PaintEmpty(g, dy, "Looking for renders…", "");
                else PaintEmpty(g, dy, "No renders yet", "Export a track into its project's folder and it shows up here");
                return;
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                Row r = _rows[i];
                Rectangle b = Shift(r.Bounds, dy);
                bool hot = IsHot(Part.Render, i) || IsHot(Part.Listen, i);
                Theme.PaintGlassSurface(owner, g, b, Sc(10), hot ? Theme.GlassSurfaceHotAlpha : Theme.GlassSurfaceAlpha);
                if (hot) Theme.DrawRound(g, b, Sc(10), Theme.Ink(0x30), 1.2f);
                Rectangle disc = Shift(DiscOf(r), dy);
                PaintDisc(g, r.Set, disc, IsHot(Part.Listen, i));

                Clip c = ClipOf(r.File);
                int right = b.Right - Sc(12);
                string time = c.Ms > 0 ? c.Ms / 60000 + ":" + (c.Ms / 1000 % 60).ToString("00") : "";
                int timeW = Sc(48);
                Chrome.DrawText(g, time, Theme.FLabel, new Rectangle(right - timeW, b.Y, timeW, b.Height), Theme.TextDim, Chrome.CellRight);
                right -= timeW + Sc(8);

                int x = disc.Right + Sc(8);
                if (b.Width >= Sc(400))
                {
                    Rectangle wave = new Rectangle(x + (right - x) * 48 / 100, b.Y + Sc(9), (right - x) * 52 / 100, b.Height - Sc(18));
                    PaintClip(g, c, wave);
                    right = wave.X - Sc(8);
                }

                // Two lines as on a tile: the project, and under it the file with its day.
                int h1 = TextRenderer.MeasureText("Ag", Theme.FTitle).Height, h2 = TextRenderer.MeasureText("Ag", Theme.FBadge).Height;
                int y = b.Y + (b.Height - h1 - h2) / 2;
                string day = Dates.Short(r.File.Modified);
                Chrome.DrawText(g, r.Set.Name, Theme.FTitle, new Rectangle(x, y, right - x, h1), Theme.Text, Chrome.CellLeft);
                Chrome.DrawText(g, string.Equals(r.File.Name, r.Set.Name, StringComparison.OrdinalIgnoreCase) ? day : day + "  ·  " + r.File.Name,
                                Theme.FBadge, new Rectangle(x, y + h1, right - x, h2), Theme.TextDim, Chrome.CellLeft);
            }
        }

        void PaintDisc(Graphics g, SetEntry s, Rectangle r, bool hot)
        {
            Theme.FillRound(g, r, r.Height / 2f, hot ? Theme.Bright : Theme.Light);
            Icons.Draw(g, Sounding != null && Sounding(s) ? Glyph.Pause : Glyph.Play,
                       RectangleF.Inflate(r, -r.Width * 0.27f, -r.Height * 0.27f), Theme.OnLight, 1.4f);
        }

        void PaintEmpty(Graphics g, int dy, string head, string text)
        {
            Rectangle r = Rectangle.Inflate(Shift(_side, dy), -Sc(20), 0);
            int h1 = TextRenderer.MeasureText("Ag", Theme.FTitle).Height;
            int h2 = TextRenderer.MeasureText("Ag", Theme.FLabel).Height * 2;
            int y = r.Y + (r.Height - h1 - Sc(4) - h2) / 2;
            Chrome.DrawText(g, head, Theme.FTitle, new Rectangle(r.X, y, r.Width, h1), Theme.Text, Chrome.CellCenter);
            Chrome.DrawText(g, text, Theme.FLabel, new Rectangle(r.X, y + h1 + Sc(4), r.Width, h2), Theme.TextDim,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        // ------------------------------------------------------- waves of the renders

        /// <summary>What is read out of a render: its length and the envelope.</summary>
        sealed class Clip
        {
            public bool Ready;
            public int Ms;
            public float[] Peaks;
        }

        // Shared by every panel of the program: the window is made anew for another theme or
        // size, and the files need not be read again for that. Touched on the UI thread only.
        static readonly Dictionary<string, Clip> Clips = new Dictionary<string, Clip>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Queue<KeyValuePair<string, string>> _reading = new Queue<KeyValuePair<string, string>>();
        bool _busy;

        const int Buckets = 160;
        const long MaxWaveBytes = 400L << 20;

        Clip ClipOf(RenderFile f)
        {
            string key = f.Path + "|" + f.Modified.Ticks;
            Clip c;
            if (!Clips.TryGetValue(key, out c))
            {
                if (Clips.Count > 64) { Clips.Clear(); _asked.Clear(); }
                Clips[key] = c = new Clip();
            }
            if (!c.Ready && _asked.Add(key))
            {
                _reading.Enqueue(new KeyValuePair<string, string>(key, f.Path));
                ReadNext();
            }
            return c;
        }

        /// <summary>One file at a time: a render is tens of megabytes, and four at once would
        /// make a hard drive do nothing else.</summary>
        void ReadNext()
        {
            if (_busy || _reading.Count == 0 || Owner == null || !Owner.IsHandleCreated) return;
            _busy = true;
            KeyValuePair<string, string> job = _reading.Dequeue();
            ThreadPool.QueueUserWorkItem(delegate
            {
                int ms;
                float[] peaks = ReadClip(job.Value, out ms);
                try
                {
                    Owner.BeginInvoke((MethodInvoker)delegate
                    {
                        _busy = false;
                        Clip c;
                        if (Clips.TryGetValue(job.Key, out c)) { c.Ready = true; c.Ms = ms; c.Peaks = peaks; }
                        if (Repaint != null) Repaint();
                        ReadNext();
                    });
                }
                catch { }           // the window is gone, and with it whoever asked
            });
        }

        static float[] ReadClip(string path, out int ms)
        {
            ms = 0;
            try
            {
                // A file that is only in the cloud would be downloaded whole for the sake of a
                // picture: FILE_ATTRIBUTE_OFFLINE and RECALL_ON_DATA_ACCESS.
                if (((int)File.GetAttributes(path) & 0x401000) != 0) return null;
                MediaDecoder.Describe(path, out ms);
                if (new FileInfo(path).Length > MaxWaveBytes) return null;

                Waveform w = WaveReader.Read(path, Buckets);
                if (!w.Ok || w.Max.Length == 0) return null;
                float[] peaks = new float[w.Max.Length];
                float top = 0.001f;
                for (int i = 0; i < peaks.Length; i++)
                {
                    peaks[i] = Math.Max(Math.Abs(w.Max[i]), Math.Abs(w.Min[i]));
                    if (peaks[i] > top) top = peaks[i];
                }
                for (int i = 0; i < peaks.Length; i++) peaks[i] /= top;
                return peaks;
            }
            catch (Exception ex) { Diag.Line("overview render: " + ex.Message); return null; }
        }

        void PaintClip(Graphics g, Clip c, Rectangle r)
        {
            if (c.Peaks == null) return;
            int step = Math.Max(3, Sc(4)), bar = Math.Max(1, Sc(2));
            int n = r.Width / step;
            SolidBrush ink = Theme.GetBrush(Theme.Ink(0x70));
            for (int i = 0; i < n; i++)
            {
                float peak = 0f;
                int to = Math.Max(i * c.Peaks.Length / n + 1, (i + 1) * c.Peaks.Length / n);
                for (int k = i * c.Peaks.Length / n; k < to && k < c.Peaks.Length; k++) peak = Math.Max(peak, c.Peaks[k]);
                float h = Math.Max(bar, r.Height * peak);
                g.FillRectangle(ink, r.X + i * step, r.Y + (r.Height - h) / 2f, bar, h);
            }
        }

        // ------------------------------------------------------------------- mouse

        int ZoneAt(Point p)
        {
            if (!Open) return -1;
            for (int i = 0; i < _zones.Count; i++) if (_zones[i].Bounds.Contains(p)) return i;
            return -1;
        }

        SetEntry SetOf(Zone z)
        {
            if (z.Part == Part.Tab || z.Part == Part.More || z.Part == Part.AddTo) return null;
            if (z.Part == Part.Add) return _target;
            if (_tab == TabContinue) return _last;
            return z.Index >= 0 && z.Index < _rows.Count ? _rows[z.Index].Set : null;
        }

        /// <summary>The project under the cursor, for its menu; null if there is none.</summary>
        public SetEntry SetAt(Point p)
        {
            int i = ZoneAt(p);
            return i < 0 ? null : SetOf(_zones[i]);
        }

        /// <summary>The to-do under the cursor, for its menu.</summary>
        public bool TaskAt(Point p, out SetEntry set, out int line, out string text)
        {
            set = null; line = -1; text = "";
            int i = ZoneAt(p);
            if (i < 0 || _zones[i].Part != Part.Task && _zones[i].Part != Part.Tick) return false;
            Row r = _rows[_zones[i].Index];
            set = r.Set; line = r.Line; text = r.Text;
            return true;
        }

        /// <summary>Is the point on the choice of the project for a new to-do?</summary>
        public bool OnTarget(Point p)
        {
            int i = ZoneAt(p);
            return i >= 0 && _zones[i].Part == Part.AddTo;
        }

        /// <summary>The projects a new to-do can go to, the latest first.</summary>
        public List<SetEntry> Targets(int max)
        {
            List<SetEntry> list = new List<SetEntry>();
            foreach (SetEntry s in ProjectsByDate())
                if (list.Count < max && (PutAway == null || !PutAway(s))) list.Add(s);
            return list;
        }

        public void SetTarget(SetEntry s) { _targetDir = s.ProjectDir; Relayout(); }

        /// <summary>Where the field for writing a to-do goes: over the row being changed, or on
        /// the one for adding. Empty if that place is not on screen.</summary>
        public Rectangle PlaceOf(TodoField f)
        {
            if (!Open || _side.IsEmpty) return Rectangle.Empty;
            Rectangle r = Rectangle.Empty;
            if (f.Adding)
            {
                if (_target != null && string.Equals(f.Dir, _target.ProjectDir, StringComparison.OrdinalIgnoreCase)) r = _add;
            }
            else
                for (int i = 0; i < _zones.Count; i++)
                {
                    Zone z = _zones[i];
                    if (z.Part != Part.Task || _rows[z.Index].Line != f.Line
                        || !string.Equals(_rows[z.Index].Set.ProjectDir, f.Dir, StringComparison.OrdinalIgnoreCase)) continue;
                    r = z.Bounds;
                    break;
                }
            if (r.IsEmpty) return r;
            int h = Math.Min(r.Height, Sc(28));
            return new Rectangle(r.X, r.Y + (r.Height - h) / 2, r.Width, h);
        }

        /// <summary>A to-do was written: the lists anew, and the new one in sight even if it
        /// belongs below the fold.</summary>
        public void TaskWritten(string dir)
        {
            Relayout();
            if (_tab != TabTodo || _left <= 0) return;
            int all = 0, shown = 0;
            foreach (Todo t in ProjectMeta.TasksIn(ProjectMeta.NoteOf(dir))) if (!t.Done) all++;
            foreach (Row r in _rows) if (string.Equals(r.Set.ProjectDir, dir, StringComparison.OrdinalIgnoreCase)) shown++;
            if (shown < all) { _expanded = true; Relayout(); }
        }

        Zone _pressed;

        /// <summary>The project whose picture or render is held down: led away, its render goes
        /// with the cursor, let go in place, it is a click — see Release.</summary>
        public SetEntry Pressed { get { return _pressed != null ? SetOf(_pressed) : null; } }

        bool SideDown(Point p, int clicks)
        {
            _pressed = null;
            int at = ZoneAt(p);
            if (at < 0) return false;
            Zone z = _zones[at];
            SetEntry s = SetOf(z);

            switch (z.Part)
            {
                case Part.Tab:
                    if (_tab == z.Index) break;
                    GoTo(z.Index);
                    break;
                case Part.More:
                    if (_tab == TabContinue) { GoTo(TabTodo); break; }
                    _expanded = !_expanded;
                    Relayout();
                    break;
                case Part.Tick:
                    Tick(_rows[z.Index]);
                    break;
                case Part.Task:
                    if (EditRequested != null) EditRequested(s, _rows[z.Index].Line, _rows[z.Index].Text);
                    break;
                case Part.Add:
                    if (AddRequested != null) AddRequested(s);
                    break;
                case Part.AddTo:
                    if (TargetRequested != null) TargetRequested();
                    break;
                case Part.Project:
                    if (PickRequested != null) PickRequested(s);
                    break;
                case Part.Listen:
                    if (PlayRequested != null) PlayRequested(s);
                    break;
                case Part.Open:
                    // The second press of a double click would open the set twice.
                    if (clicks < 2 && OpenRequested != null) OpenRequested(s);
                    break;
                default:
                    _pressed = z;
                    break;
            }
            return true;
        }

        /// <summary>The button went up where it went down.</summary>
        public void Release()
        {
            Zone z = _pressed;
            SetEntry s = Pressed;
            _pressed = null;
            if (s == null) return;
            if (z.Part == Part.Art && PreviewRequested != null) PreviewRequested(s);
            if (z.Part == Part.Render && PlayRequested != null) PlayRequested(s);
        }

        void GoTo(int tab)
        {
            _tab = tab;
            _expanded = false;
            Relayout();
            if (StateChanged != null) StateChanged();
        }

        void Tick(Row r)
        {
            // The note may have been rewritten since the layout, from the phone for one: the
            // line has to be the very same to-do still, or somebody else's would get the tick.
            string[] lines = ProjectMeta.NoteLines(ProjectMeta.NoteOf(r.Set.ProjectDir));
            bool done; string text;
            if (r.Line >= lines.Length || !ProjectMeta.ParseTask(lines[r.Line], out done, out text) || text != r.Text)
            {
                Relayout();
                return;
            }
            Undo.Do("to-do", delegate { ProjectMeta.ToggleTask(r.Set.ProjectDir, r.Line); });
            r.Done = !done;
            _openCount += done ? 1 : -1;
            if (Repaint != null) Repaint();
            if (Ticked != null) Ticked();
        }

        /// <summary>A hint for what is under the cursor; false if there is nothing to
        /// add.</summary>
        public bool Hint(out Rectangle zone, out string text, out string keys)
        {
            zone = Rectangle.Empty;
            text = keys = "";
            if (_hotZone < 0 || _hotZone >= _zones.Count) return false;
            Zone z = _zones[_hotZone];
            zone = z.Bounds;
            SetEntry s = SetOf(z);
            if (s == null) return false;

            if (z.Part == Part.Listen) text = Sounding != null && Sounding(s) ? "Pause" : "Listen";
            else if (z.Part == Part.Art) { text = "Look at the arrangement"; keys = "Ctrl+Space"; }
            else if (z.Part == Part.Render)
            {
                RenderFile f = _rows[z.Index].File;
                text = "Listen, or drag it into Live\n" + Dates.Full(f.Modified) + "\n" + f.Path;
            }
            else if (z.Part == Part.Task)
            {
                // Only what did not fit: a to-do read in full needs no second copy of itself.
                Row r = _rows[z.Index];
                if (TextRenderer.MeasureText(r.Text, Theme.FLabel).Width > z.Bounds.Width) text = r.Text;
            }
            return text.Length > 0;
        }

        void DisposeSide()
        {
            if (_artCache != null) { _artCache.Dispose(); _artCache = null; }
            if (_strike != null) { _strike.Dispose(); _strike = null; }
        }
    }
}
