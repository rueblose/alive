using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AbletonManager
{
    /// <summary>Search roots and small settings. The format is line-based so the file can be
    /// edited by hand.</summary>
    public sealed class Settings
    {
        public readonly List<string> Roots = new List<string>();
        // A subset of Roots temporarily excluded from scanning — the folder stays in the list
        // (and in the UI), but Scan() skips it until it is put back.
        public readonly List<string> DisabledRoots = new List<string>();

        /// <summary>Folders of the sample library — the Samples tab. The same shape as Roots
        /// and DisabledRoots: a folder switched off stays in the list but is not walked.</summary>
        public readonly List<string> SampleRoots = new List<string>();
        public readonly List<string> DisabledSampleRoots = new List<string>();

        /// <summary>
        /// Columns of the sets list: visibility, order and widths in one string of the form
        /// "Set,Modified:150,BPM:81,…". Empty means the default set. It is stored as is; the
        /// list itself parses and builds that string — the settings have no business knowing
        /// its format.
        /// </summary>
        public string SetColumns = "";

        /// <summary>The same for the plugins table — it is configurable on equal terms with the
        /// sets.</summary>
        public string PluginColumns = "";

        /// <summary>The same for the Samples tab — its columns in the same form as the sets',
        /// "Name,Location,Samples:140,…". The key is "samplecols": an unreleased build kept
        /// widths only under "samplecolumns", and that line is simply not read.</summary>
        public string SampleColumns = "";

        /// <summary>
        /// Column order has already been brought back to the catalog's. A column switched on
        /// used to go to the end, and the table stopped matching the menu. A one-off repair:
        /// after it the order is anyone's again — the headers are still dragged with the mouse.
        /// </summary>
        public bool ColumnsSorted;

        /// <summary>Whether to keep pinned sets at the top of the list — the star in the
        /// header.</summary>
        public bool PinnedFirst;

        /// <summary>Projects with these tags are hidden from the lists ("done", "archive") —
        /// the one filter that outlives a restart, since a finished track should stay out of
        /// the way.</summary>
        public string HiddenTags = "";

        /// <summary>Projects taken out of the taskbar menu by hand, see JumpList.</summary>
        public string JumpRemoved = "";

        /// <summary>Saved collections: conditions of the sets filter under a name, see
        /// FilterCollection.</summary>
        public string Collections = "";

        /// <summary>Whether the summary above the project list is expanded.</summary>
        public bool OverviewOpen = true;
        public int OverviewTab;                // Continue, To do or Renders — see OverviewSide.cs
        /// <summary>Sections of the set panel folded shut by their heading: "versions",
        /// "samples", "plugins", comma-separated.</summary>
        public string CollapsedSections = "";

        /// <summary>
        /// Turn the translucent window background off for good — the windows become flat and
        /// dark.
        ///
        /// Needed because of Windows 10: acrylic there goes through the undocumented
        /// SetWindowCompositionAttribute, and DWM recomputes the blur on every window move.
        /// While dragging, the message queue builds up, the window trails behind the cursor and
        /// keeps moving for a couple of seconds after the mouse has stopped. Windows 11 runs a
        /// different branch (the system backdrop) and does not have this — which is why we do
        /// not switch it off ourselves but hand over a toggle.
        ///
        /// On by default — a fresh install starts flat, and the glass is the person's to turn
        /// on. A settings.cfg that already says noglass=0 keeps its glass.
        /// </summary>
        public bool DisableGlass = true;


        /// <summary>
        /// Whether smooth vertical scrolling is on (settling by timer). With false, scrolling
        /// in every list and panel is instant. Off by default, like the glass.
        /// </summary>
        public bool SmoothScroll;

        /// <summary>Hints under the cursor, see Tips.</summary>
        public bool Hints = true;

        /// <summary>
        /// The program's own scale on top of the Windows one, in percent: 75, 100 or 125 — see
        /// Look.
        /// </summary>
        public int UiScale = 100;

        public static readonly int[] UiScales = { 75, 100, 125 };

        /// <summary>Light, dark or after Windows — see Look. After Windows by default.</summary>
        public string Appearance = Look.System;

        /// <summary>
        /// Whether to collapse the sets of one folder into a single row. On by default: a
        /// project usually holds a dozen .als files (v1, v2, final, final2), and without this
        /// the catalog is a list of versions rather than a list of projects.
        /// </summary>
        public bool GroupByFolder = true;

        /// <summary>How loud a sample previews on the Samples tab, 0..1 — the slider under the
        /// sample's wave. Its own, apart from the render player's: a sample is heard in passing,
        /// a render is listened to.</summary>
        public float PreviewVolume = 0.8f;

        // ------------------------------------------------------------------ plugins

        /// <summary>
        /// Where to take the list of installed plugins from: false — from Live's own database
        /// (the default, and almost always right: Live has already walked every folder from its
        /// settings, parsed the binaries, and expanded shells like Waves into hundreds of
        /// separate plugins); true — walk the folders ourselves by the settings below. The
        /// second is needed when Live's database is empty or lying.
        /// </summary>
        public bool PluginsFromFolders;

        /// <summary>
        /// Which Live installation to ask: empty means all of them at once, newest wins.
        /// Otherwise a folder name ("Live 12.4.3"). Choosing by hand is needed because of
        /// betas: they have their own settings folder, and the freshest scanner log there is
        /// sometimes about the single plugin currently being developed.
        /// </summary>
        public string PluginSource = "";

        /// <summary>Folders for the manual walk — the same three switches Live has.</summary>
        public bool Vst2CustomOn;
        public string Vst2CustomPath = "";
        public bool Vst3SystemOn = true;
        public bool Vst3CustomOn;
        public string Vst3CustomPath = "";

        // ------------------------------------------------------- collecting a project

        /// <summary>
        /// The Collect All dialog's boxes — the same four "Collect All and Save" has in Live.
        /// Packs are off by default: they weigh an order of magnitude more than everything
        /// else, and anyone who bought them has them already.
        /// </summary>
        public bool CollectElsewhere = true;
        public bool CollectOtherProjects = true;
        public bool CollectUserLibrary = true;
        public bool CollectFactoryPacks;

        /// <summary>Put the collected material into a .zip instead of a folder.</summary>
        public bool CollectToZip;

        /// <summary>
        /// Where the main window stood and how big it was, as "x,y,w,h" — empty until it has
        /// been closed once. Physical pixels of the screen it was left on, which is what the
        /// window is measured in; restoring is refused if the rectangle no longer meets any
        /// screen (see MainForm.RestoreGeometry).
        /// </summary>
        public string WindowBounds = "";

        /// <summary>Whether it was left maximized. The bounds above are then the size it
        /// unfolds back to, not the size of the screen.</summary>
        public bool WindowMaximized;

        // ------------------------------------------------------------------ updates

        /// <summary>
        /// Whether the program may ask GitHub about a newer release on its own. This is the
        /// only network request it ever makes — see UpdateCheck — and the only setting here
        /// that decides whether anything leaves the machine at all. Off by default: a fresh
        /// install touches the network only when the person asks it to.
        /// </summary>
        public bool CheckUpdates;

        /// <summary>The day it last asked, yyyy-MM-dd. Once a day is plenty for a program
        /// that gets a release every few weeks.</summary>
        public string LastUpdateCheck = "";

        /// <summary>The newest version we know of. The dot on the gear burns until the
        /// settings are opened, and opening them writes this down.</summary>
        public string SeenUpdate = "";

        // ------------------------------------------------------------------ phone

        /// <summary>
        /// Whether the phone companion listens on the local network — see MobileServer. Off by
        /// default, like the update check: a fresh install opens no port.
        /// </summary>
        public bool MobileOn;

        /// <summary>The TCP port it listens on.</summary>
        public int MobilePort = MobileServer.DefaultPort;

        /// <summary>The secret a paired phone shows with every request. Made the first time
        /// the companion is switched on; a new one unpairs every phone at once.</summary>
        public string MobileToken = "";

        /// <summary>
        /// Keep serving the phone when Alive is closed: a small process in the tray (Alive.exe
        /// --companion, see Companion) that starts with Windows and holds the server. Off by
        /// default.
        /// </summary>
        public bool MobileBackground;

        /// <summary>
        /// Where everything the program keeps lives. ALIVE_HOME moves all of it at once — every
        /// file goes through this one property — so a test bench or a screenshot session works
        /// on settings, a catalog and caches of its own and never touches the owner's.
        /// </summary>
        public static string Dir
        {
            get
            {
                string home = Environment.GetEnvironmentVariable("ALIVE_HOME");
                if (!string.IsNullOrEmpty(home)) return home;
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Alive");
            }
        }

        static string FilePath { get { return Path.Combine(Dir, "settings.cfg"); } }

        /// <summary>
        /// Write one of the program's files whole or not at all: into a temporary file beside
        /// it, then swapped in, with the previous version kept as .bak. Written straight over, a
        /// computer switched off halfway left a stump in place of the file — and nothing can
        /// rebuild notes.cfg (see README, "Data folder").
        /// </summary>
        internal static void WriteFile(string path, string text)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
            else File.Move(tmp, path);
        }

        public bool IsFirstRun { get { return Roots.Count == 0; } }

        /// <summary>
        /// settings.cfg is there but would not be read (another program held it). What this
        /// copy holds is then defaults, and saving them would put them in place of everything
        /// on disk — so nothing is saved until the next start reads the file.
        /// </summary>
        bool _unread;

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    if (key == "root" && val.Length > 0 && !Has(s.Roots, val)) s.Roots.Add(val);
                    else if (key == "root_off" && val.Length > 0 && !Has(s.DisabledRoots, val))
                        s.DisabledRoots.Add(val);
                    else if (key == "samplefolder" && val.Length > 0 && !Has(s.SampleRoots, val))
                        s.SampleRoots.Add(val);
                    else if (key == "samplefolder_off" && val.Length > 0 && !Has(s.DisabledSampleRoots, val))
                        s.DisabledSampleRoots.Add(val);
                    else if (key == "setcolumns") s.SetColumns = val;
                    else if (key == "plugincolumns") s.PluginColumns = val;
                    else if (key == "samplecols") s.SampleColumns = val;
                    else if (key == "columnssorted") s.ColumnsSorted = val == "1";
                    else if (key == "pinnedfirst") s.PinnedFirst = val == "1";
                    else if (key == "hiddentags") s.HiddenTags = val;
                    else if (key == "jumpremoved") s.JumpRemoved = val;
                    else if (key == "collections") s.Collections = FilterCollection.WithoutExample(val);
                    else if (key == "overviewopen") s.OverviewOpen = val == "1";
                    else if (key == "overviewtab") int.TryParse(val, out s.OverviewTab);
                    else if (key == "collapsedsections") s.CollapsedSections = val;
                    else if (key == "noglass") s.DisableGlass = val == "1";
                    else if (key == "smoothscroll") s.SmoothScroll = val == "1";
                    else if (key == "hints") s.Hints = val != "0";
                    else if (key == "nosmoothscroll") s.SmoothScroll = val == "0";
                    else if (key == "uiscale")
                    {
                        int v;
                        if (int.TryParse(val, out v) && Array.IndexOf(UiScales, v) >= 0) s.UiScale = v;
                    }
                    else if (key == "theme" && (val == Look.System || val == Look.Light || val == Look.Dark)) s.Appearance = val;
                    else if (key == "groupbyfolder") s.GroupByFolder = val == "1";
                    else if (key == "previewvolume")
                    {
                        float v;
                        if (float.TryParse(val, System.Globalization.NumberStyles.Float,
                                           System.Globalization.CultureInfo.InvariantCulture, out v))
                            s.PreviewVolume = Math.Max(0f, Math.Min(1f, v));
                    }
                    else if (key == "pluginfolders") s.PluginsFromFolders = val == "1";
                    else if (key == "pluginsource") s.PluginSource = val;
                    else if (key == "vst2custom") s.Vst2CustomOn = val == "1";
                    else if (key == "vst2path") s.Vst2CustomPath = val;
                    else if (key == "vst3system") s.Vst3SystemOn = val == "1";
                    else if (key == "vst3custom") s.Vst3CustomOn = val == "1";
                    else if (key == "vst3path") s.Vst3CustomPath = val;
                    else if (key == "collectelsewhere") s.CollectElsewhere = val == "1";
                    else if (key == "collectotherprojects") s.CollectOtherProjects = val == "1";
                    else if (key == "collectuserlibrary") s.CollectUserLibrary = val == "1";
                    else if (key == "collectfactorypacks") s.CollectFactoryPacks = val == "1";
                    else if (key == "collecttozip") s.CollectToZip = val == "1";
                    else if (key == "window") s.WindowBounds = val;
                    else if (key == "windowmax") s.WindowMaximized = val == "1";
                    else if (key == "checkupdates") s.CheckUpdates = val == "1";
                    else if (key == "lastupdatecheck") s.LastUpdateCheck = val;
                    else if (key == "seenupdate") s.SeenUpdate = val;
                    else if (key == "mobile") s.MobileOn = val == "1";
                    else if (key == "mobileport")
                    {
                        int v;
                        if (int.TryParse(val, out v) && v > 1023 && v < 65536) s.MobilePort = v;
                    }
                    else if (key == "mobiletoken") s.MobileToken = val;
                    else if (key == "mobilebackground") s.MobileBackground = val == "1";
                }
            }
            catch (Exception ex) { s._unread = true; Diag.Fail("settings.cfg: read", ex); }
            Theme.SmoothScroll = s.SmoothScroll;
            Tips.Off = !s.Hints;
            return s;
        }

        // Paths on Windows are case-insensitive while List<string>.Contains is not, so without
        // this helper "C:\Ableton" and "c:\ableton" would count as different roots.
        static bool Has(List<string> list, string value)
        {
            foreach (string s in list)
                if (string.Equals(s, value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static event Action<object> RootsChanged;

        public static void NotifyRootsChanged(object source)
        {
            Action<object> h = RootsChanged;
            if (h != null)
            {
                try { h(source); } catch { }
            }
        }

        public void ReloadRoots()
        {
            Settings s = Load();
            if (s._unread) return;          // keep the roots we have rather than none
            Roots.Clear();
            Roots.AddRange(s.Roots);
            DisabledRoots.Clear();
            DisabledRoots.AddRange(s.DisabledRoots);
        }

        public void Save()
        {
            if (_unread) return;
            try
            {
                if (!Directory.Exists(Dir)) Directory.CreateDirectory(Dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# Alive - folders to scan for projects");
                foreach (string r in Roots) sb.Append("root=").AppendLine(r);
                foreach (string r in DisabledRoots) sb.Append("root_off=").AppendLine(r);
                foreach (string r in SampleRoots) sb.Append("samplefolder=").AppendLine(r);
                foreach (string r in DisabledSampleRoots) sb.Append("samplefolder_off=").AppendLine(r);
                sb.Append("pinnedfirst=").AppendLine(PinnedFirst ? "1" : "0");
                if (HiddenTags.Length > 0) sb.Append("hiddentags=").AppendLine(HiddenTags);
                // Written even when empty: the example deleted by the person stays deleted.
                sb.Append("jumpremoved=").AppendLine(JumpRemoved);
                sb.Append("collections=").AppendLine(Collections);
                sb.Append("overviewopen=").AppendLine(OverviewOpen ? "1" : "0");
                sb.Append("overviewtab=").AppendLine(OverviewTab.ToString());
                if (CollapsedSections.Length > 0) sb.Append("collapsedsections=").AppendLine(CollapsedSections);
                sb.Append("noglass=").AppendLine(DisableGlass ? "1" : "0");
                sb.Append("hints=").AppendLine(Hints ? "1" : "0");
                sb.Append("smoothscroll=").AppendLine(SmoothScroll ? "1" : "0");
                sb.Append("uiscale=").AppendLine(UiScale.ToString(System.Globalization.CultureInfo.InvariantCulture));
                sb.Append("theme=").AppendLine(Appearance);
                sb.Append("groupbyfolder=").AppendLine(GroupByFolder ? "1" : "0");
                sb.Append("previewvolume=").AppendLine(PreviewVolume.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append("pluginfolders=").AppendLine(PluginsFromFolders ? "1" : "0");
                sb.Append("pluginsource=").AppendLine(PluginSource);
                sb.Append("vst2custom=").AppendLine(Vst2CustomOn ? "1" : "0");
                sb.Append("vst2path=").AppendLine(Vst2CustomPath);
                sb.Append("vst3system=").AppendLine(Vst3SystemOn ? "1" : "0");
                sb.Append("vst3custom=").AppendLine(Vst3CustomOn ? "1" : "0");
                sb.Append("vst3path=").AppendLine(Vst3CustomPath);
                sb.Append("collectelsewhere=").AppendLine(CollectElsewhere ? "1" : "0");
                sb.Append("collectotherprojects=").AppendLine(CollectOtherProjects ? "1" : "0");
                sb.Append("collectuserlibrary=").AppendLine(CollectUserLibrary ? "1" : "0");
                sb.Append("collectfactorypacks=").AppendLine(CollectFactoryPacks ? "1" : "0");
                sb.Append("collecttozip=").AppendLine(CollectToZip ? "1" : "0");
                if (SetColumns.Length > 0) sb.Append("setcolumns=").AppendLine(SetColumns);
                if (PluginColumns.Length > 0) sb.Append("plugincolumns=").AppendLine(PluginColumns);
                if (SampleColumns.Length > 0) sb.Append("samplecols=").AppendLine(SampleColumns);
                sb.Append("columnssorted=").AppendLine(ColumnsSorted ? "1" : "0");
                if (WindowBounds.Length > 0) sb.Append("window=").AppendLine(WindowBounds);
                sb.Append("windowmax=").AppendLine(WindowMaximized ? "1" : "0");
                sb.Append("checkupdates=").AppendLine(CheckUpdates ? "1" : "0");
                if (LastUpdateCheck.Length > 0) sb.Append("lastupdatecheck=").AppendLine(LastUpdateCheck);
                if (SeenUpdate.Length > 0) sb.Append("seenupdate=").AppendLine(SeenUpdate);
                sb.Append("mobile=").AppendLine(MobileOn ? "1" : "0");
                sb.Append("mobileport=").AppendLine(MobilePort.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (MobileToken.Length > 0) sb.Append("mobiletoken=").AppendLine(MobileToken);
                sb.Append("mobilebackground=").AppendLine(MobileBackground ? "1" : "0");
                WriteFile(FilePath, sb.ToString());
            }
            catch { }
        }
    }
}
