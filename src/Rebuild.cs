using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// The window made anew over itself when its scale, theme or glass changes — see Look.
    ///
    /// Every control here measures itself and picks its fonts when it is made, so a new window
    /// is the honest way to change them all. The person must not notice the swap: the new one
    /// takes the old one's catalog, tab, search, filters, selection and scroll, the player goes
    /// on sounding, a scan goes on scanning, and it is shown behind the old window, which then
    /// leaves.
    /// </summary>
    public sealed partial class MainForm
    {
        /// <summary>The scale, the theme or the glass in the settings is no longer what is on
        /// the screen: whoever made this window makes the next one — see Program.</summary>
        public event Action LookChanged;

        /// <summary>The window a background walk reports to: the walk may outlive the window it
        /// was started from.</summary>
        sealed class Holder { public volatile MainForm Form; }

        readonly Holder _self;
        readonly SynchronizationContext _ui;
        MainForm _from;          // the window this one replaces; let go once everything is taken
        bool _handedOver;
        readonly bool _replaced;  // made in the place of another window

        public Settings CurrentSettings { get { return _settings; } }

        /// <summary>Run on the window's thread in whichever window is there by then.</summary>
        void Report(Action<MainForm> work)
        {
            Holder self = _self;
            _ui.Post(delegate
            {
                MainForm f = self.Form;
                if (f != null && !f.IsDisposed) work(f);
            }, null);
        }

        // ------------------------------------------------------------- what is taken over

        /// <summary>Before anything is built: the state the controls are built from.</summary>
        void TakeState(MainForm from)
        {
            _samples = from._samples;
            _samplesWalked = from._samplesWalked;
            _usage = from._usage; _usageSets = from._usageSets; _usageIndex = from._usageIndex;
            _copies = from._copies; _copiesIndex = from._copiesIndex;

            _scanning = from._scanning; _manualScan = from._manualScan;
            _scanDone = from._scanDone; _scanTotal = from._scanTotal;
            _scanThread = from._scanThread; _cancel = from._cancel; _rescanPending = from._rescanPending;
            _sampleScanning = from._sampleScanning; _sampleManual = from._sampleManual;
            _sampleRestart = from._sampleRestart; _sampleCancel = from._sampleCancel;
            _sampleFound = from._sampleFound; _sampleEstimate = from._sampleEstimate;

            _status = from._status;
            _lastSetPath = from._lastSetPath;
            _panelOpen = from._panelOpen;
            _preMuteVolume = from._preMuteVolume;
            _dotVersion = from._dotVersion;
            _pendingOpen.AddRange(from._pendingOpen);
            _settingsRescan = from._settingsRescan;
            _expandedDirs.UnionWith(from._expandedDirs);
            _openSampleDirs.UnionWith(from._openSampleDirs);
        }

        /// <summary>The new window is on the screen, still behind the old one: the tab, the
        /// search and the place in the list.</summary>
        void TakeView()
        {
            MainForm from = _from;
            float k = Theme.Dpi / from._dpiWas;

            _settingsBtn.Dot = _moreBtn.Dot = from._settingsBtn.Dot;
            RefreshVersions();
            SetSearchCue();

            _mode.SelectedIndex = from._mode.SelectedIndex;
            _lens = from._lens;
            _setSortId = from._setSortId; _pluginSortId = from._pluginSortId;
            _sampleSortId = from._sampleSortId; _sortDesc = from._sortDesc;
            _pluginView = from._pluginView;
            _summary.Selected = from._summary.Selected;
            _search.Box.Text = from._search.Box.Text;
            UpdateFiltersButton();
            Refill(false);

            RowData row = from._list.Selected;
            if (SamplesDomain)
            {
                string path = from.SelectedSamplePath();
                if (path != null) _list.SelectRow(delegate (RowData r) { return SamePath(r.Tag, path); });
            }
            else if (PluginsDomain)
            {
                if (row != null && row.Cells.Length > 0)
                    _list.SelectRow(delegate (RowData r) { return r.Tag == row.Tag || r.Cells.Length > 0 && r.Cells[0] == row.Cells[0]; });
            }
            else
            {
                SetEntry s = from.SelectedSet();
                if (s != null) RestoreSelectedPaths(from.SelectedPaths(), s.Path);
                else if (Tiles) _home.Selected = null;
            }

            _home.ScrollOffset = (int)Math.Round(from._home.ScrollOffset * k);
            _list.ScrollOffset = (int)Math.Round(from._list.ScrollOffset * k);
            _list.ScrollOffsetX = (int)Math.Round(from._list.ScrollOffsetX * k);
            _detail.ScrollOffset = (int)Math.Round(from._detail.ScrollOffset * k);
        }

        readonly float _dpiWas = Theme.Dpi;

        /// <summary>The player with what it plays: the sound itself is handed over, so not a
        /// moment of it is lost.</summary>
        void TakePlayer()
        {
            PlayerDialog old = _from._player;
            if (old == null || old.IsDisposed || old.CurrentSet == null) return;

            bool shown = old.Visible;
            CreatePlayer();
            _player.TakeOver(old);
            _list.PlayingTag = SamplesDomain ? null : _player.CurrentSet;
            _home.PlayingTag = _player.CurrentSet;
            LayoutAll();
            UpdatePlayerTransport();
            if (shown) _player.Show(this);
        }

        /// <summary>
        /// Take the place of the window this one was made from. Shown right behind it, filled
        /// and painted there, and only then is the old one taken away: neither an empty frame
        /// nor the desktop is seen in between.
        /// </summary>
        public void Replace()
        {
            MainForm from = _from;
            if (from == null) return;

            bool active = ActiveForm != null;
            Glass.NoTransitions(from);
            Glass.NoTransitions(this);
            SetWindowPos(Handle, from.Handle, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /* NOSIZE, NOMOVE, NOACTIVATE */);
            Show();
            TakeView();
            TakePlayer();
            Update();
            foreach (Control c in Controls) if (c.Visible) c.Update();

            _from = null;
            _self.Form = this;
            from._handedOver = true;
            from.Close();
            if (active) Activate();
        }

        /// <summary>The old window leaves without waking anybody: nothing is raised above the
        /// one in front, and the taskbar does not blink.</summary>
        protected override bool ShowWithoutActivation { get { return _from != null; } }

        // ------------------------------------------------------------------ after Windows

        readonly System.Windows.Forms.Timer _lookTimer = new System.Windows.Forms.Timer();

        /// <summary>Windows said its colours changed. It says so several times in a row, and
        /// the window may be in the middle of something: we wait for a quiet moment.</summary>
        void LookLater()
        {
            if (_lookTimer.Tag == null)
            {
                _lookTimer.Tag = this;
                _lookTimer.Tick += delegate
                {
                    if (AbletonManager.Look.Matches(_settings)) { _lookTimer.Stop(); return; }
                    _lookTimer.Interval = 1000;
                    if (Busy()) return;
                    _lookTimer.Stop();
                    RaiseLookChanged();
                };
            }
            _lookTimer.Stop();
            _lookTimer.Interval = 300;
            _lookTimer.Start();
        }

        /// <summary>A dialog or a menu is open, the window is being dragged or is folded away:
        /// not the time to replace it.</summary>
        bool Busy()
        {
            if (!_shown || _inSizeMove || !Enabled || Capture || WindowState == FormWindowState.Minimized) return true;
            if (DarkMenu.AnyOpen || _help.Visible) return true;
            foreach (Form f in Application.OpenForms) if (f.Modal || f is Palette) return true;
            return MouseButtons != MouseButtons.None;
        }

        void RaiseLookChanged()
        {
            // Out of whatever called us: this window is about to be closed.
            _ui.Post(delegate { if (!IsDisposed && !_handedOver && LookChanged != null) LookChanged(); }, null);
        }

        // ---------------------------------------------------------------- the settings

        bool _settingsRescan;        // asked for in Settings before the window was replaced

        /// <summary>
        /// Open the settings dialog. When something in it changes the look, the dialog closes,
        /// the window is replaced and the dialog comes back at the same place.
        /// </summary>
        public void ShowSettings(SettingsDialog.Place again)
        {
            bool look;
            SettingsDialog.Place place;
            using (SettingsDialog d = new SettingsDialog(_settings, again))
            {
                d.ShowDialog(this);
                _settingsRescan |= d.RescanWanted;
                look = d.LookWanted;
                place = d.Where();
                if (d.SeenVersion.Length > 0) _settings.SeenUpdate = d.SeenVersion;
            }

            _settings.Save();
            if (look) { SettingsAgain = place; RaiseLookChanged(); return; }

            SettingsAgain = null;
            if (_settingsRescan) { _settingsRescan = false; StartScan(true); }
        }

        /// <summary>Set when the dialog has to be opened again by the next window.</summary>
        public SettingsDialog.Place SettingsAgain;
    }
}
