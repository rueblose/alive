using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>Choosing the folders to look in: for projects and for samples, a tab each.
    /// Shown on first run and from the folder button.</summary>
    public sealed class RootsDialog : GlassDialog
    {
        /// <summary>
        /// What the dialog is about. The project folders and the sample folders are one and the
        /// same list — only the counter, the words and the Live suggestions differ.
        /// </summary>
        public sealed class Kind
        {
            public string Caption = "";
            public string Tab = "";          // the tab's name when the dialog holds several kinds
            public string CountTitle = "";
            public string PickTitle = "";

            /// <summary>Scan may be pressed with nothing in the list: no sample folders is a
            /// state, while no project folders is only a first run not finished yet.</summary>
            public bool AllowEmpty;

            /// <summary>What a folder holds, -1 when it will not open. The second argument says
            /// the dialog has closed and the counting can stop.</summary>
            public Func<string, Func<bool>, int> Count;

            /// <summary>A folder inside another folder of the list belongs to that one's tree
            /// and is not counted separately — the sample walk skips it the same way.</summary>
            public bool NestedInside;

            /// <summary>Folders Live itself knows about; null — no From Live button.</summary>
            public List<Suggestion> FromLive;
        }

        public sealed class Suggestion
        {
            public string Title = "";
            public string Path = "";
            public bool Projects;        // a project folder: offered, but marked, and not ticked by "Add from Live"
            public bool StartsGroup;     // a separator above it in the menu
        }

        public static readonly Kind Projects = new Kind
        {
            Caption = "Where to look for projects",
            Tab = "Projects",
            CountTitle = "Sets",
            PickTitle = "Pick a folder with Ableton projects",
            Count = CountSets
        };

        /// <summary>The sample folders: counted by the walk's own rules, with Live's Places,
        /// the User Library, the packs and the Core Library on offer.</summary>
        public static Kind Samples(LiveEnvironment env, IList<string> projectRoots)
        {
            Kind k = new Kind();
            k.Caption = "Sample folders";
            k.Tab = "Samples";
            k.AllowEmpty = true;
            k.CountTitle = "Samples";
            k.PickTitle = "Pick a folder with samples";
            k.Count = SampleIndex.CountIn;
            k.NestedInside = true;
            k.FromLive = LiveSuggestions(env, projectRoots);
            return k;
        }

        public static List<Suggestion> LiveSuggestions(LiveEnvironment env, IList<string> projectRoots)
        {
            List<Suggestion> list = new List<Suggestion>();
            if (env == null) return list;

            foreach (KeyValuePair<string, string> p in env.Places)
            {
                Suggestion s = new Suggestion();
                s.Title = p.Key;
                s.Path = p.Value;
                foreach (string r in projectRoots)
                    if (SampleIndex.ContainsPath(new string[] { r }, p.Value) || SampleIndex.Inside(p.Value, r))
                    { s.Projects = true; break; }
                list.Add(s);
            }

            int group = list.Count;
            AddLibrary(list, "User Library", env.UserLibrary);
            if (env.PacksFolder.Length > 0) AddLibrary(list, "Packs", env.PacksFolder);
            else
                foreach (KeyValuePair<string, string> pack in env.Packs)
                {
                    if (pack.Key == "Core Library") continue;
                    AddLibrary(list, "Packs", System.IO.Path.GetDirectoryName(pack.Value));
                }
            AddLibrary(list, "Core Library", env.CoreLibrary);
            if (group < list.Count) list[group].StartsGroup = true;
            return list;
        }

        static void AddLibrary(List<Suggestion> list, string title, string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            foreach (Suggestion s in list)
                if (string.Equals(s.Path.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            Suggestion n = new Suggestion();
            n.Title = title;
            n.Path = path;
            list.Add(n);
        }

        /// <summary>
        /// One tab of the dialog: a kind of folders and the list being edited. The counts live
        /// here too, so switching tabs back and forth does not walk the same trees again.
        /// </summary>
        public sealed class Page
        {
            public readonly Kind Kind;
            public readonly List<string> Roots = new List<string>();
            // The folder stays in the list but is temporarily left out of scanning — not the
            // same as "remove": its settings (filters and so on) need not be rebuilt from
            // scratch.
            public readonly HashSet<string> Disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            internal readonly Dictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            internal readonly HashSet<string> Counting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public Page(Kind kind, IEnumerable<string> roots, IEnumerable<string> disabled)
            {
                Kind = kind;
                foreach (string r in roots) if (!Roots.Contains(r)) Roots.Add(r);
                if (disabled != null) foreach (string r in disabled) Disabled.Add(r);
            }

            public List<string> DisabledList { get { return new List<string>(Disabled); } }

            /// <summary>Whether the list is still exactly what it was given — then there is
            /// nothing new to scan for.</summary>
            public bool Same(IList<string> roots, IEnumerable<string> disabled)
            {
                if (roots.Count != Roots.Count) return false;
                for (int i = 0; i < roots.Count; i++)
                    if (!string.Equals(roots[i], Roots[i], StringComparison.OrdinalIgnoreCase)) return false;
                HashSet<string> off = new HashSet<string>(disabled, StringComparer.OrdinalIgnoreCase);
                return off.SetEquals(Disabled);
            }
        }

        readonly RowListView _list = new RowListView();
        readonly Segmented _tabs = new Segmented();
        readonly GlassButton _remove = new GlassButton();
        readonly GlassButton _ok = new GlassButton();
        readonly GlassButton _cancel = new GlassButton();
        readonly GlassButton _fromLive = new GlassButton();
        readonly Page[] _pages;
        Page _page;

        // The size the person stretched the window to — kept for as long as the program runs,
        // like the player's place: a list that needed a taller window will need it next time.
        static Size _lastSize;

        public List<string> Result { get { return _pages[0].Roots; } }
        public List<string> DisabledRoots { get { return _pages[0].DisabledList; } }

        /// <summary>Which tab is shown — set before ShowDialog, read after it.</summary>
        public int Tab
        {
            get { return Array.IndexOf(_pages, _page); }
            set { _tabs.SelectedIndex = Math.Max(0, Math.Min(_pages.Length - 1, value)); }
        }

        public RootsDialog(IEnumerable<string> current, IEnumerable<string> disabledRoots)
            : this(new Page(Projects, current, disabledRoots)) { }

        public RootsDialog(IEnumerable<string> current, IEnumerable<string> disabledRoots, Kind kind)
            : this(new Page(kind, current, disabledRoots)) { }

        /// <summary>Several kinds of folders in one window, a tab each — the project folders
        /// and the sample folders are edited in the same place.</summary>
        public RootsDialog(params Page[] pages)
        {
            _pages = pages;
            _page = pages[0];
            Caption = pages.Length > 1 ? "Folders" : _page.Kind.Caption;
            ClientSize = _lastSize.IsEmpty ? new Size(Sc(820), Sc(470)) : _lastSize;
            Resizable = true;
            MinimumSize = new Size(Sc(640), Sc(380));

            if (pages.Length > 1)
            {
                string[] names = new string[pages.Length];
                for (int i = 0; i < pages.Length; i++) names[i] = pages[i].Kind.Tab;
                _tabs.SetItems(names);
                _tabs.SelectedChanged += delegate { ShowPage(_pages[_tabs.SelectedIndex]); };
                Controls.Add(_tabs);
            }

            _list.ShowCheckboxes = true;
            _list.RowCheckedChanged += OnRowCheckedChanged;
            Controls.Add(_list);

            _remove.Text = "Remove";
            _remove.FitToText(16);
            _remove.Click += delegate { RemoveSelected(); };
            Controls.Add(_remove);

            _ok.Text = "Scan";
            _ok.Primary = true;
            _ok.FitToText(20);
            _ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(_ok);

            _cancel.Text = "Cancel";
            _cancel.FitToText(16);
            _cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(_cancel);

            _fromLive.Text = "From Live";
            _fromLive.FitToText(16);
            _fromLive.Click += delegate { ShowFromLive(); };
            Controls.Add(_fromLive);

            AllowDrop = true;
            _list.AllowDrop = true;
            _list.DragEnter += delegate (object s, DragEventArgs e) { OnDragEnter(e); };
            _list.DragLeave += delegate (object s, EventArgs e) { OnDragLeave(e); };
            _list.DragDrop += delegate (object s, DragEventArgs e) { OnDragDrop(e); };

            ShowPage(_page);
        }

        void ShowPage(Page page)
        {
            _page = page;
            _list.SetColumns(new Column("Folder", 0) { PathEllipsis = true },
                             new Column(page.Kind.CountTitle, 150) { Right = true });
            _fromLive.Visible = page.Kind.FromLive != null && page.Kind.FromLive.Count > 0;
            Refill();
        }

        // Counting the sets in a folder means walking its whole tree. On a real library that
        // costs hundreds of milliseconds per root (measured: 469 ms for three folders with a
        // warm filesystem cache and an SSD; on a cold cache, an HDD or a network drive —
        // seconds), and it used to run right in the dialog's constructor, synchronously, and
        // repeated in full on every checkbox click. That is where "it thinks for several
        // seconds when the folder list opens" came from.
        //
        // Now we count in the background and remember the answer: the dialog opens instantly
        // and the numbers arrive after it. A tab counts only when it is shown.
        volatile bool _closed;

        // the Backup flag is gone — the switch was removed, sets in Backup are always excluded
        string CountKey(string root) { return (false ? "1|" : "0|") + root; }

        void Refill()
        {
            List<RowData> rows = new List<RowData>();
            List<string> pending = new List<string>();

            foreach (string r in _page.Roots)
            {
                RowData row = new RowData();
                bool missing = !Directory.Exists(r);

                string cell;
                if (missing) cell = "";
                else if (_page.Kind.NestedInside && !_page.Disabled.Contains(r) && !IsWalked(r)) cell = "inside";
                else
                {
                    int n;
                    if (_page.Counts.TryGetValue(CountKey(r), out n))
                        cell = n < 0 ? "no access" : n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
                    else { cell = "…"; pending.Add(r); }
                }

                // When the folder is missing entirely, the red "not found" mark already carries
                // the whole meaning — we do not repeat it as text in the very same column on
                // top of it.
                row.Cells = new string[] { r, cell };
                row.Tag = r;
                row.Checked = !_page.Disabled.Contains(r);
                if (missing)
                    row.Marks.Add(new CellMark(1, Theme.Red, "not found"));
                rows.Add(row);
            }

            _list.SetRows(rows);
            // An empty list of project folders would scan nothing into the catalog; an empty
            // list of sample folders is a way to clear the Samples tab.
            _ok.Enabled = _page.Roots.Count > 0 || _page.Kind.AllowEmpty;

            foreach (string r in pending) StartCount(_page, r);
        }

        /// <summary>Switched on but lying inside another switched-on folder of the list — the
        /// walk takes it as part of that one.</summary>
        bool IsWalked(string root)
        {
            return SampleIndex.ContainsPath(SampleIndex.Effective(_page.Roots, _page.DisabledList), root);
        }

        void StartCount(Page page, string root)
        {
            string key = CountKey(root);
            if (!page.Counting.Add(key)) return;          // this count is already running

            Thread t = new Thread(delegate ()
            {
                int n = page.Kind.Count(root, delegate { return _closed; });
                if (_closed) return;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        page.Counts[key] = n;
                        page.Counting.Remove(key);
                        // The answer is kept either way; it is written into the list only if
                        // its tab is the one on screen.
                        if (page == _page) ShowCount(root, key);
                    });
                }
                catch { /* the window closed while we counted - nobody needs the answer now */ }
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        /// <summary>
        /// The finished number is written straight into its own row rather than rebuilding the
        /// whole list: SetRows resets the selection and the scroll position, and they would
        /// jump under the hand every time another answer arrived.
        /// </summary>
        void ShowCount(string root, string key)
        {
            int n = _page.Counts[key];
            foreach (RowData r in _list.Rows)
            {
                string path = r.Tag as string;
                if (path == null || !string.Equals(path, root, StringComparison.OrdinalIgnoreCase)) continue;
                if (r.Cells.Length > 1)
                    r.Cells[1] = n < 0 ? "no access" : n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
                break;
            }
            _list.Invalidate();
        }

        void OnRowCheckedChanged(int idx)
        {
            RowData row = idx >= 0 && idx < _list.Rows.Count ? _list.Rows[idx] : null;
            if (row == null) return;
            string path = (string)row.Tag;
            if (row.Checked) _page.Disabled.Remove(path); else _page.Disabled.Add(path);
            // Refill() used to sit here for "recount the sets without the folder that was
            // switched off", but there is nothing to recount: the number shown is each folder's
            // own and does not depend on the neighbours' checkboxes — Refill simply walked
            // every tree again.
        }

        /// <summary>
        /// How many sets are in a folder. It counts with exactly the same walk the scan itself
        /// later uses — otherwise the number in the column disagrees with what ends up in the
        /// catalog. There used to be a separate walk here with a depth cap of 8 folders: under
        /// a root like D:\ the projects lie deeper, and the column showed zero for a folder the
        /// scan then honestly parsed.
        ///
        /// cancelled — so a closed dialog stops hammering the disk in the background.
        /// </summary>
        static int CountSets(string dir, Func<bool> cancelled)
        {
            if (!Directory.Exists(dir)) return -1;
            FolderScan.Result r = FolderScan.Find(dir, ".als", false, null,
                                                  delegate { return cancelled(); });
            return r.RootFailed ? -1 : r.Files;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _closed = true;
            if (WindowState == FormWindowState.Normal) _lastSize = ClientSize;
            base.OnFormClosed(e);
        }

        void AddFolder()
        {
            string path = ModernFolderPicker.PickFolder(Handle, _page.Kind.PickTitle);
            if (string.IsNullOrEmpty(path)) return;
            if (!_page.Roots.Contains(path))
            {
                _page.Roots.Add(path);
                _page.Disabled.Remove(path);
                Refill();
            }
        }

        /// <summary>
        /// Live's own folders as a menu of ticks: ticked is in the list. A click is a toggle
        /// rather than a command, so the menu stays open for several in a row — the same as the
        /// column menu of the tables.
        /// </summary>
        void ShowFromLive()
        {
            ContextMenuStrip menu = DarkMenu.Create();
            menu.ShowCheckMargin = true;
            menu.Closing += delegate (object s, ToolStripDropDownClosingEventArgs e)
            {
                if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true;
            };

            Page page = _page;
            foreach (Suggestion sg in page.Kind.FromLive)
            {
                if (sg.StartsGroup && menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
                ToolStripMenuItem mi = new ToolStripMenuItem(sg.Title);
                mi.ShortcutKeyDisplayString = sg.Projects ? "projects" : sg.Path;
                mi.Checked = IndexOfRoot(sg.Path) >= 0;
                Suggestion cur = sg;
                ToolStripMenuItem box = mi;
                mi.Click += delegate
                {
                    int at = IndexOfRoot(cur.Path);
                    if (at >= 0)
                    {
                        page.Disabled.Remove(page.Roots[at]);
                        page.Roots.RemoveAt(at);
                    }
                    else
                    {
                        page.Roots.Add(cur.Path);
                        page.Disabled.Remove(cur.Path);
                    }
                    box.Checked = IndexOfRoot(cur.Path) >= 0;
                    Refill();
                };
                menu.Items.Add(mi);
            }
            menu.Show(_fromLive, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        }

        int IndexOfRoot(string path)
        {
            for (int i = 0; i < _page.Roots.Count; i++)
                if (string.Equals(_page.Roots[i].TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

        void RemoveSelected()
        {
            RowData sel = _list.Selected;
            if (sel == null) return;
            string path = (string)sel.Tag;
            _page.Roots.Remove(path);
            _page.Disabled.Remove(path);
            Refill();
        }

        bool _isDragOver;
        bool _dropZoneHot;
        Rectangle _rDropZone;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hot = _rDropZone.Contains(e.Location);
            if (hot != _dropZoneHot)
            {
                _dropZoneHot = hot;
                Cursor = hot ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_dropZoneHot)
            {
                _dropZoneHot = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && _rDropZone.Contains(e.Location))
            {
                AddFolder();
            }
        }

        protected override void OnDragEnter(DragEventArgs drgevent)
        {
            base.OnDragEnter(drgevent);
            if (drgevent.Data.GetDataPresent(DataFormats.FileDrop))
            {
                drgevent.Effect = DragDropEffects.Copy;
                _isDragOver = true;
                Invalidate();
            }
        }

        protected override void OnDragLeave(EventArgs e)
        {
            base.OnDragLeave(e);
            _isDragOver = false;
            Invalidate();
        }

        protected override void OnDragDrop(DragEventArgs drgevent)
        {
            base.OnDragDrop(drgevent);
            _isDragOver = false;
            Invalidate();

            string[] files = drgevent.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null)
            {
                bool added = false;
                foreach (string path in files)
                {
                    string folder = path;
                    if (File.Exists(path)) folder = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder) && !_page.Roots.Contains(folder))
                    {
                        _page.Roots.Add(folder);
                        _page.Disabled.Remove(folder);
                        added = true;
                    }
                }
                if (added) Refill();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_list == null || _pages == null) return;
            int pad = Sc(Theme.Pad);
            int w = Card.Width - pad * 2;

            // The tabs stand beside the heading, on its middle line; the list then starts a
            // little lower than under a bare heading.
            int top = Math.Max(Card.Top + Sc(56), CloseBtn.Bottom + Sc(8));
            if (_pages.Length > 1)
            {
                int h = Sc(Theme.ControlH);
                int captionW = TextRenderer.MeasureText(Caption, Theme.FTitle).Width;
                _tabs.Height = h;
                _tabs.Location = new Point(Card.Left + pad + captionW + Sc(16), Card.Top + Sc(38) - h / 2);
                top = _tabs.Bottom + Sc(12);
            }

            int dropH = Sc(42);
            int bottom = Card.Bottom - pad - _ok.Height - Sc(18) - dropH - Sc(10);
            _list.SetBounds(Card.Left + pad - Sc(Theme.CellPadX), top,
                            w + Sc(Theme.CellPadX) * 2, Math.Max(Sc(80), bottom - top));

            int dropY = _list.Bottom + Sc(10);
            _rDropZone = new Rectangle(Card.Left + pad, dropY, w, dropH);

            int by = Card.Bottom - pad - _ok.Height;
            _remove.Location = new Point(Card.Left + pad, by);
            _fromLive.Location = new Point(_remove.Right + Sc(10), by);
            _ok.Location = new Point(Card.Right - pad - _ok.Width, by);
            _cancel.Location = new Point(_ok.Left - Sc(10) - _cancel.Width, by);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;

            if (_rDropZone.Width > 0 && _rDropZone.Height > 0)
            {
                Theme.Smooth(g);
                bool active = _isDragOver || _dropZoneHot;
                Color border = _isDragOver ? Theme.Light : (active ? Theme.Ink(140) : Theme.Hairline);
                Color textCol = Theme.TextDim;

                using (GraphicsPath path = Theme.Round(_rDropZone, Sc(10)))
                using (Pen pen = new Pen(border, active ? 1.4f : 1.2f))
                {
                    pen.DashPattern = new float[] { 4f, 3f };
                    g.DrawPath(pen, path);
                }

                string hint = _isDragOver
                    ? "Release to add folders"
                    : "Drag and drop folders here or click to browse…";

                Font font = Theme.FSmall;
                Size sz = TextRenderer.MeasureText(hint, font);
                int iconSize = Sc(16);
                int gap = Sc(8);
                int totalW = iconSize + gap + sz.Width;

                float startX = _rDropZone.X + (_rDropZone.Width - totalW) / 2f;
                float iconY = _rDropZone.Y + (_rDropZone.Height - iconSize) / 2f;

                RectangleF iconRect = new RectangleF(startX, iconY, iconSize, iconSize);
                Icons.Draw(g, Glyph.Folder, iconRect, textCol, 1.4f);

                Rectangle textRect = new Rectangle((int)(startX + iconSize + gap), _rDropZone.Y, sz.Width + Sc(4), _rDropZone.Height);
                Chrome.DrawText(g, hint, font, textRect, textCol, Chrome.Left);
            }
        }
    }

    internal static class ModernFolderPicker
    {
        [ComImport]
        [Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        [ClassInterface(ClassInterfaceType.None)]
        private class FileOpenDialogRC { }

        [ComImport]
        [Guid("42f85136-db7e-439c-85f1-e4075d135fc8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint cNames, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint foptions);
            void GetOptions(out uint pfoptions);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, uint fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close([MarshalAs(UnmanagedType.Error)] int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter([MarshalAs(UnmanagedType.IUnknown)] object pFilter);
        }

        [ComImport]
        [Guid("d57c7288-d4ad-4768-be02-9d969532d960")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog : IFileDialog
        {
            void GetResults(out IntPtr ppenum);
            void GetSelectedItems(out IntPtr ppsai);
        }

        [ComImport]
        [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }

        private const uint FOS_PICKFOLDERS = 0x00000020;
        private const uint FOS_FORCEFILESYSTEM = 0x00000040;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            ref Guid riid,
            out IShellItem ppv);

        public static string PickFolder(IntPtr ownerHandle, string title)
        {
            return PickFolder(ownerHandle, title, null);
        }

        public static string PickFolder(IntPtr ownerHandle, string title, string initialFolder)
        {
            try
            {
                IFileOpenDialog dialog = (IFileOpenDialog)new FileOpenDialogRC();
                uint options;
                dialog.GetOptions(out options);
                options |= FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM;
                dialog.SetOptions(options);
                if (!string.IsNullOrEmpty(title))
                    dialog.SetTitle(title);

                if (!string.IsNullOrEmpty(initialFolder) && Directory.Exists(initialFolder))
                {
                    try
                    {
                        Guid riid = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
                        IShellItem folderItem;
                        if (SHCreateItemFromParsingName(initialFolder, IntPtr.Zero, ref riid, out folderItem) == 0 && folderItem != null)
                        {
                            dialog.SetFolder(folderItem);
                        }
                    }
                    catch { }
                }

                int hr = dialog.Show(ownerHandle);
                if (hr == 0) // S_OK
                {
                    IShellItem result;
                    dialog.GetResult(out result);
                    if (result != null)
                    {
                        string path;
                        result.GetDisplayName(0x80058000, out path); // SIGDN_FILESYSPATH
                        return path;
                    }
                }
                return null;
            }
            catch
            {
                using (FolderBrowserDialog dlg = new FolderBrowserDialog())
                {
                    dlg.Description = title;
                    if (!string.IsNullOrEmpty(initialFolder) && Directory.Exists(initialFolder))
                        dlg.SelectedPath = initialFolder;
                    if (dlg.ShowDialog() == DialogResult.OK)
                        return dlg.SelectedPath;
                }
                return null;
            }
        }
    }
}
