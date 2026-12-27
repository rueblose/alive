using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// The phone companion's background process: Alive.exe --companion. No window, an icon in
    /// the tray, the server inside. It starts with Windows (if the person asked
    /// for it) and keeps the phone served while Alive itself is closed. The computer still has
    /// to be on and awake — a sleeping PC answers nobody.
    ///
    /// It never scans anything and never writes anything of the catalog's. It reads what Alive
    /// leaves in the data folder — index.cache, notes.cfg, home.cfg, previews.cfg — and reads
    /// it again whenever Alive changes it. settings.cfg is how Alive talks to it: switch the
    /// companion or the background mode off there and this process quits within a second.
    /// The renders of a project are walked live on every request, so a fresh export is there
    /// at once; a project created while Alive is closed shows up after Alive's next scan.
    /// </summary>
    public static class Companion
    {
        public const string Arg = "--companion";

        static string MutexName
        {
            get
            {
                // One per data folder: a test bench with its own ALIVE_HOME gets its own.
                int h = Settings.Dir.ToLowerInvariant().GetHashCode();
                return "Local\\AlivePhoneCompanion-" + h.ToString("x8", CultureInfo.InvariantCulture);
            }
        }

        static string StatusPath { get { return Path.Combine(Settings.Dir, "phone-status.cfg"); } }

        // ------------------------------------------------------------------ from Alive

        /// <summary>Whether the background process is up.</summary>
        public static bool Running
        {
            get
            {
                try
                {
                    Mutex m;
                    if (!Mutex.TryOpenExisting(MutexName, out m)) return false;
                    m.Dispose();
                    return true;
                }
                catch (UnauthorizedAccessException) { return true; }
                catch { return false; }
            }
        }

        public static void WaitGone(int ms)
        {
            for (int waited = 0; waited < ms && Running; waited += 200) Thread.Sleep(200);
        }

        /// <summary>Start the background process unless it is already there.</summary>
        public static void Ensure()
        {
            if (Running) return;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, Arg);
                psi.UseShellExecute = false;
                Process.Start(psi);
                Diag.Line("companion: started");
            }
            catch (Exception ex) { Diag.Line("companion: cannot start: " + ex.Message); }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValue = "Alive phone companion";

        /// <summary>Start with Windows, or not. Only for the owner's own data folder — a run
        /// with ALIVE_HOME must leave the machine as it found it.</summary>
        public static void SetAutostart(bool on)
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALIVE_HOME"))) return;
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    string want = "\"" + Application.ExecutablePath + "\" " + Arg;
                    if (on)
                    {
                        if (!string.Equals(k.GetValue(RunValue) as string, want, StringComparison.OrdinalIgnoreCase))
                            k.SetValue(RunValue, want);
                    }
                    else if (k.GetValue(RunValue) != null) k.DeleteValue(RunValue, false);
                }
            }
            catch (Exception ex) { Diag.Line("companion: autostart: " + ex.Message); }
        }

        // ------------------------------------------------------------------ the process

        static readonly object DataGate = new object();
        static Mutex _held;
        static ProjectIndex _index = new ProjectIndex();
        static Settings _settings;
        static NotifyIcon _tray;
        static System.Threading.Timer _debounce;
        static FileSystemWatcher _watch;
        static Control _ui;     // a window-less handle: what file events are marshalled onto
        static readonly HashSet<string> _dirty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The whole life of Alive.exe --companion.</summary>
        public static void Run()
        {
            Diag.StartAs("companion.log");
            bool mine;
            try { _held = new Mutex(true, MutexName, out mine); }
            catch { mine = false; }
            if (!mine) { Diag.Line("companion: already running"); return; }

            _settings = Settings.Load();
            if (!Wanted(_settings)) { Diag.Line("companion: not switched on, leaving"); return; }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            _ui = new Control();
            _ui.CreateControl();
            IntPtr handle = _ui.Handle;

            _index.LoadFromCache();
            MobileServer.Host = true;
            MobileServer.Attach(delegate (MethodInvoker work) { lock (DataGate) work(); },
                                delegate { lock (DataGate) return _index.Sets; });

            MobileServer.Apply(_settings);
            WriteStatus();

            BuildTray();
            Watch();

            Application.ApplicationExit += delegate { Shutdown(); };
            Application.Run();
        }

        static bool Wanted(Settings s) { return s.MobileOn && s.MobileBackground; }

        static void Shutdown()
        {
            try { if (_watch != null) _watch.Dispose(); } catch { }
            MobileServer.Stop();
            try { File.Delete(StatusPath); File.Delete(StatusPath + ".bak"); } catch { }
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            Diag.Line("companion: stopped");
        }

        static void BuildTray()
        {
            _tray = new NotifyIcon();
            try { _tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { _tray.Icon = SystemIcons.Application; }
            _tray.Text = "Alive — phone access";

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem state = new ToolStripMenuItem("…") { Enabled = false };
            menu.Items.Add(state);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Open Alive", null, delegate { OpenAlive(); });
            menu.Items.Add("Copy phone link", null, delegate
            {
                List<string> urls = MobileServer.BaseUrls(_settings);
                if (urls.Count > 0) { try { Clipboard.SetText(MobileServer.PairingUrl(urls[0], _settings)); } catch { } }
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Stop until next start", null, delegate { Application.Exit(); });
            menu.Opening += delegate { state.Text = StateLine(); };
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += delegate { OpenAlive(); };
            _tray.Visible = true;
        }

        static string StateLine()
        {
            if (!MobileServer.Running) return "Not running: " + MobileServer.Error;
            return "Serving the phone: home network";
        }

        static void OpenAlive()
        {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = false }); }
            catch { }
        }

        // ------------------------------------------------------------------ following Alive

        static void Watch()
        {
            _watch = new FileSystemWatcher(Settings.Dir);
            _watch.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
            FileSystemEventHandler on = delegate (object s, FileSystemEventArgs e) { Touched(e.Name); };
            _watch.Changed += on;
            _watch.Created += on;
            _watch.Renamed += delegate (object s, RenamedEventArgs e) { Touched(e.Name); };
            _watch.EnableRaisingEvents = true;
            _debounce = new System.Threading.Timer(delegate
            {
                try { _ui.BeginInvoke((MethodInvoker)Refresh); } catch { }
            });
        }

        static void Touched(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (n != "settings.cfg" && n != "index.cache" && n != "notes.cfg" && n != "home.cfg" && n != "previews.cfg")
                return;
            lock (_dirty) _dirty.Add(n);
            // Files are written as .tmp and swapped in (Settings.WriteFile): wait for the dust.
            _debounce.Change(700, Timeout.Infinite);
        }

        static void Refresh()
        {
            string[] names;
            lock (_dirty) { names = new string[_dirty.Count]; _dirty.CopyTo(names); _dirty.Clear(); }

            foreach (string n in names)
            {
                try
                {
                    if (n == "settings.cfg")
                    {
                        Settings s = Settings.Load();
                        _settings = s;
                        if (!Wanted(s)) { Diag.Line("companion: switched off in Alive"); Application.Exit(); return; }
                        MobileServer.Apply(s);
                        WriteStatus();
                    }
                    else if (n == "index.cache")
                    {
                        ProjectIndex fresh = new ProjectIndex();
                        if (fresh.LoadFromCache()) lock (DataGate) _index = fresh;
                    }
                    else if (n == "notes.cfg") lock (DataGate) ProjectMeta.Reload();
                    else if (n == "home.cfg") lock (DataGate) HomeStore.Reload();
                    else if (n == "previews.cfg") PreviewPins.Reload();
                }
                catch (Exception ex) { Diag.Line("companion: reload " + n + ": " + ex.Message); }
            }
        }

        /// <summary>What Alive's settings and pairing windows show while this process does
        /// the serving.</summary>
        static void WriteStatus()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("pid=").AppendLine(Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture));
                sb.Append("running=").AppendLine(MobileServer.Running ? "1" : "0");
                sb.Append("port=").AppendLine(MobileServer.Port.ToString(CultureInfo.InvariantCulture));
                sb.Append("error=").AppendLine(MobileServer.Error);
                Settings.WriteFile(StatusPath, sb.ToString());
            }
            catch { }
        }

        internal static PhoneStatus ReadStatus()
        {
            PhoneStatus st = new PhoneStatus();
            st.Background = true;
            if (!Running) { st.Error = "The background companion is not running"; return st; }
            try
            {
                foreach (string line in File.ReadAllLines(StatusPath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq), v = line.Substring(eq + 1).Trim();
                    if (k == "running") st.Running = v == "1";
                    else if (k == "port") int.TryParse(v, out st.Port);
                    else if (k == "error") st.Error = v;
                }
            }
            catch { st.Error = "Starting…"; }
            return st;
        }
    }

    /// <summary>
    /// What the phone companion is doing right now, wherever it runs: in this window, or in the
    /// background process (read from its status file).
    /// </summary>
    public sealed class PhoneStatus
    {
        public bool Background;
        public bool Running;
        public int Port;
        public string Error = "";

        public static PhoneStatus Current(Settings s)
        {
            if (!MobileServer.Host && s != null && s.MobileOn && s.MobileBackground) return Companion.ReadStatus();
            PhoneStatus st = new PhoneStatus();
            st.Running = MobileServer.Running;
            st.Port = MobileServer.Port;
            st.Error = MobileServer.Error;
            return st;
        }

    }
}

namespace AbletonManager
{
    /// <summary>
    /// Alive's side of edits made from the phone. With the background process serving, the
    /// phone's tag, note and pin edits land in notes.cfg and home.cfg from another process;
    /// Alive keeps both in memory and would never see them — and would write its stale copy
    /// over them on the next edit of its own. So it watches the two files and reads them again
    /// when they change, then redraws.
    /// </summary>
    public static class MetaSync
    {
        static FileSystemWatcher _watch;
        static System.Threading.Timer _debounce;
        static volatile bool _notes;        // notes.cfg is among what changed
        static string _shownPins;

        static string PinsText()
        {
            try { return File.ReadAllText(Path.Combine(Settings.Dir, "home.cfg")); }
            catch { return null; }
        }

        /// <summary>
        /// The window has just changed a pin itself and shows it already. The watcher does not
        /// tell its own window's writes from the phone's: half a second after every star the
        /// whole list was built anew and thrown to the top, the selection with it.
        /// </summary>
        public static void PinsShown() { _shownPins = PinsText(); }

        static Control _ui;
        static MethodInvoker _refresh;

        /// <summary>Called again by a window that took another's place: from then on it is the
        /// one told.</summary>
        public static void Start(Control ui, MethodInvoker refresh)
        {
            _ui = ui;
            _refresh = refresh;
            if (_watch != null) return;
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                _watch = new FileSystemWatcher(Settings.Dir);
                _watch.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
                FileSystemEventHandler on = delegate (object s, FileSystemEventArgs e) { Touched(e.Name); };
                _watch.Changed += on;
                _watch.Created += on;
                _watch.Renamed += delegate (object s, RenamedEventArgs e) { Touched(e.Name); };
                _debounce = new System.Threading.Timer(delegate
                {
                    try
                    {
                        Control now = _ui;
                        if (now.IsDisposed || !now.IsHandleCreated) return;
                        now.BeginInvoke((MethodInvoker)delegate
                        {
                            bool notes = _notes;
                            _notes = false;
                            string pins = PinsText();
                            if (!notes && pins != null && pins == _shownPins) return;
                            _shownPins = pins;
                            ProjectMeta.Reload();
                            HomeStore.Reload();
                            _refresh();
                        });
                    }
                    catch { }
                });
                _watch.EnableRaisingEvents = true;
            }
            catch (Exception ex) { Diag.Line("metasync: " + ex.Message); }
        }

        static void Touched(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (n == "notes.cfg") _notes = true;
            if (n == "notes.cfg" || n == "home.cfg") _debounce.Change(500, Timeout.Infinite);
        }
    }
}
