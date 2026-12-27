using System;
using System.Drawing;
using System.IO;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;
using AbletonManager;

namespace Alive
{
    /// <summary>
    /// Application entry point: the Alive main window plus Stat, the scatter plot over the
    /// whole library.
    ///
    /// Stat attaches to a finished MainForm from the outside, through public events and
    /// properties (RowListView.Selected -> SetEntry.Path), rather than by editing the catalog
    /// itself. No reflection over private fields: what cannot be asked for publicly is not
    /// asked for here either.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Before anything else, and before the log in particular: Diag.Start() truncates
            // alive.log, and a second copy doing that would wipe the running one's log — the
            // very file we ask people to send when something goes wrong.
            // A run with its own ALIVE_HOME (see Settings.Dir) is a separate program as far as
            // the owner is concerned: it must neither hand its arguments to the copy they have
            // open nor be turned away by it.
            // An item of the taskbar menu: open one set in Live and leave, whether another copy
            // is running or not.
            if (args.Length > 1 && args[0] == JumpList.Arg) { JumpList.Open(args[1]); return; }

            // The phone companion's background process: no window, its own single-instance
            // guard and its own log — see Companion.
            if (args.Length > 0 && args[0] == Companion.Arg)
            {
                CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("en-US");
                try { Companion.Run(); }
                catch (Exception ex) { Diag.Fail("companion", ex); }
                return;
            }

            bool isolated = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALIVE_HOME"));
            if (!isolated && !SingleInstance.Claim())
            {
                SingleInstance.HandOver(args);
                return;
            }

            // Order of the preamble matters: the log is opened first (some crashes happen
            // before any window exists), and the runtime's message language is pinned to
            // English.
            Diag.Start();

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                Report(e.Exception, false);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Report(e.ExceptionObject as Exception, true);
            };

            CultureInfo en = new CultureInfo("en-US");
            CultureInfo.DefaultThreadCurrentUICulture = en;
            Thread.CurrentThread.CurrentUICulture = en;

            // Before the first window: it measures and colours itself by this.
            Look.Apply(Settings.Load());

            // The rescue helper's probe copies live inside other people's project folders and
            // have to disappear the moment the probe is over. If the last run was killed
            // halfway, they are still there — clear them before the first scan, so the catalog
            // never even sees them.
            RescueProbe.CleanupStale();

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                MainForm main = new MainForm();
                _app = new ApplicationContext(main);
                Attach(main);
                main.OpenPaths(args);      // queued until the catalog is on its feet
                Application.Run(_app);
            }
            catch (Exception ex) { Report(ex, true); }
        }

        static ApplicationContext _app;

        static void Attach(MainForm main)
        {
            main.StatRequested += delegate { OpenStat(main); };
            main.LookChanged += delegate { Rebuild(main); };
        }

        /// <summary>
        /// The theme, the scale or the glass changed: every window is made anew over the old
        /// one, with what it was showing — see MainForm.Replace. The program's life hangs on
        /// the main window, so the new one is put in charge before the old one goes.
        /// </summary>
        static void Rebuild(MainForm old)
        {
            Rectangle stat = Rectangle.Empty;
            FormWindowState statState = FormWindowState.Normal;
            if (_stat != null && !_stat.IsDisposed)
            {
                statState = _stat.WindowState;
                stat = statState == FormWindowState.Normal ? _stat.Bounds : _stat.RestoreBounds;
                _stat.Close();
            }

            Look.Apply(old.CurrentSettings);
            MainForm.RebuildCatalogs();

            MainForm next = new MainForm(old);
            Attach(next);
            _app.MainForm = next;
            next.Replace();

            if (!stat.IsEmpty)
            {
                OpenStat(next);
                _stat.Bounds = stat;
                if (statState != FormWindowState.Normal) _stat.WindowState = statState;
                next.Activate();
            }
            if (old.SettingsAgain != null) next.ShowSettings(old.SettingsAgain);
        }

        // ------------------------------------------------------------------ Stat

        static Form _stat;

        /// <summary>
        /// Stat — a point cloud over the whole library (nebula\): every project is a dot, and
        /// six of its properties carry six values of the set. The button for it stands in the
        /// main window's toolbar, which only says that it was pressed: the catalog does not
        /// know about nebula\.
        /// </summary>
        static void OpenStat(Form owner)
        {
            if (_stat != null && !_stat.IsDisposed)
            {
                if (_stat.WindowState == FormWindowState.Minimized)
                    _stat.WindowState = FormWindowState.Normal;
                _stat.BringToFront();
                _stat.Focus();
                return;
            }

            AbletonManager.Nebula.NebulaForm nf = new AbletonManager.Nebula.NebulaForm();
            string selPath = SelectedSet(owner);
            if (!string.IsNullOrEmpty(selPath))
                nf.InitialPath = selPath;

            nf.ShowInListRequested += delegate (string path)
            {
                MainForm mf = owner as MainForm;
                if (mf != null && !string.IsNullOrEmpty(path))
                {
                    mf.SelectSetByPath(path);
                }
            };

            // One catalog for both windows: Stat shows the main window's index and hears its
            // rescans, and its F5 is the main window's.
            MainForm main = owner as MainForm;
            if (main != null)
            {
                nf.Share(main.Index, main.Rescan);
                Action rebuilt = nf.CatalogRebuilt;
                main.CatalogRebuilt += rebuilt;
                nf.FormClosed += delegate { main.CatalogRebuilt -= rebuilt; };
            }

            _stat = nf;
            _stat.FormClosed += delegate { _stat = null; };
            if (owner != null)
                owner.FormClosed += delegate { if (_stat != null && !_stat.IsDisposed) _stat.Close(); };
            _stat.Show();
        }

        /// <summary>
        /// Which set is selected in the catalog right now. We ask the table over its public API:
        /// RowListView and SetEntry are public classes, Selected and Path are public properties.
        /// Nothing found — return null, and Stat opens without a starting point.
        /// </summary>
        static string SelectedSet(Form owner)
        {
            if (owner == null) return null;
            foreach (Control c in owner.Controls)
            {
                RowListView list = c as RowListView;
                if (list == null || !list.Visible) continue;

                RowData row = list.Selected;
                SetEntry set = row != null ? row.Tag as SetEntry : null;
                if (set != null && !string.IsNullOrEmpty(set.Path) && File.Exists(set.Path))
                    return set.Path;
            }
            return null;
        }

        // ------------------------------------------------------------------ crashes

        static int _told;

        static void Report(Exception ex, bool fatal)
        {
            Diag.Fail(fatal ? "fatal" : "ui thread", ex);

            if (Interlocked.Exchange(ref _told, 1) == 0)
            {
                try
                {
                    MessageBox.Show(
                        (ex == null ? "Unknown error." : ex.GetType().Name + ": " + ex.Message)
                        + "\r\n\r\nDetails were written to:\r\n" + Diag.LogPath
                        + "\r\n\r\nSend that file over and it will be fixed.",
                        "Alive", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
            }

            if (fatal) Environment.Exit(1);
        }
    }
}
