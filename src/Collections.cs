using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// The filters without a window: the conditions as pills above the list, the menu that adds
    /// them one by one, and collections — a set of conditions kept under a name ("Unfinished").
    /// </summary>
    public sealed partial class MainForm
    {
        readonly FilterBar _chips = new FilterBar();

        /// <summary>The height the row of pills takes above the content, the gap under it
        /// included.</summary>
        int ChipsHeight { get { return _chips.Visible ? FilterBar.BarHeight + Sc(14) : 0; } }

        /// <summary>The conditions have changed: the row above the list is put together anew,
        /// and the content moves if the row has appeared or gone.</summary>
        void UpdateChips()
        {
            List<FilterChip> chips = SetsDomain ? SetChips() : PluginsDomain ? PluginChips() : SampleChips();
            FilterCollection saved = SetsDomain ? CurrentCollection() : null;
            _chips.Set(saved != null ? saved.Name : "", chips);
            if (SetsDomain && saved == null && chips.Count > 0) _chips.AddAction("Save as collection…", SaveCollection);
            if (chips.Count > 1) _chips.AddAction("Clear", ClearFilters);
            _chips.Arrange();

            bool on = chips.Count > 0;
            if (_chips.Visible == on && !on) return;
            bool moved = _chips.Visible != on;
            _chips.Visible = on;
            if (moved) LayoutAll();
        }

        void FiltersChanged()
        {
            RememberHiddenTags();
            UpdateFiltersButton();
            Refill(false);
        }

        void ClearFilters()
        {
            if (SetsDomain) _filter.Clear();
            else if (PluginsDomain) _pluginFilterObj.Clear();
            FiltersChanged();
        }

        List<FilterChip> SetChips()
        {
            List<FilterChip> chips = _filter.Chips();
            return Wired(chips);
        }

        List<FilterChip> Wired(List<FilterChip> chips)
        {
            foreach (FilterChip c in chips)
            {
                Action off = c.Remove;
                c.Remove = delegate { off(); FiltersChanged(); };
            }
            return chips;
        }

        List<FilterChip> PluginChips()
        {
            PluginFilter f = _pluginFilterObj;
            List<FilterChip> l = new List<FilterChip>();
            if (f.StatusInstalled) l.Add(new FilterChip("Installed", delegate { f.StatusInstalled = false; }));
            if (f.StatusOtherFormat) l.Add(new FilterChip("Other format", delegate { f.StatusOtherFormat = false; }));
            if (f.StatusMissing) l.Add(new FilterChip("Not installed", delegate { f.StatusMissing = false; }));
            foreach (HashSet<string> set in new HashSet<string>[] { f.Formats, f.Vendors, f.Categories })
                foreach (string v in new List<string>(set))
                {
                    HashSet<string> from = set;
                    string value = v;
                    l.Add(new FilterChip(v, delegate { from.Remove(value); }));
                }
            if (f.SetsMin >= 0 || f.SetsMax >= 0)
                l.Add(new FilterChip(SetFilter.RangeText(f.SetsMin, f.SetsMax, "sets"),
                                     delegate { f.SetsMin = f.SetsMax = -1; }));
            return Wired(l);
        }

        List<FilterChip> SampleChips()
        {
            List<FilterChip> l = new List<FilterChip>();
            if (_lens == SampleLens.All) return l;
            string name = _lens == SampleLens.NeverUsed ? "Never used"
                        : _lens == SampleLens.MostUsed ? "Most used" : "Duplicates";
            l.Add(new FilterChip(name, delegate { _lens = SampleLens.All; _sampleSortId = null; UpdateFiltersButton(); Refill(); }));
            return l;
        }

        // ------------------------------------------------------- the filters menu

        /// <summary>What the Filters button opens on this tab.</summary>
        void ShowFilters()
        {
            if (SetsDomain) ShowFiltersMenu();
            else if (PluginsDomain) EditPluginFilters();
            else ShowSampleLens();
        }

        /// <summary>
        /// The conditions one click away, by what is really in the library: the tags in use,
        /// the tempos met most, the versions. The ranges and the rest stay in the window behind
        /// "All filters…".
        /// </summary>
        void ShowFiltersMenu()
        {
            ContextMenuStrip m = DarkMenu.Create();
            m.ShowCheckMargin = true;

            List<FilterCollection> saved = FilterCollection.Parse(_settings.Collections);
            FilterCollection cur = CurrentCollection();
            foreach (FilterCollection c in saved)
            {
                FilterCollection pick = c;
                bool on = cur != null && cur.Name == c.Name;
                Check(m.Items, c.Name, on, delegate { if (on) ClearFilters(); else ApplyCollection(pick); });
            }
            if (saved.Count > 0) m.Items.Add(new ToolStripSeparator());

            SetFilter f = _filter;
            ToolStripMenuItem tags = DarkMenu.Sub(m, "Tag"), hide = DarkMenu.Sub(m, "Hide tag");
            List<string> all = new List<string>();
            foreach (SetEntry s in _index.Sets)
                foreach (string t in ProjectMeta.TagsOf(s.ProjectDir)) if (!all.Contains(t)) all.Add(t);
            foreach (string t in f.HiddenTags) if (!all.Contains(t)) all.Add(t);
            all.Sort(StringComparer.CurrentCultureIgnoreCase);
            foreach (string t in all)
            {
                Toggle(tags.DropDownItems, t, f.Tags, t);
                Toggle(hide.DropDownItems, t, f.HiddenTags, t);
            }
            tags.Enabled = hide.Enabled = all.Count > 0;

            BpmMenu(DarkMenu.Sub(m, "BPM"));

            ToolStripMenuItem keys = DarkMenu.Sub(m, "Key");
            bool[] roots = new bool[12];
            foreach (SetEntry s in _index.Sets) if (s.ScaleRoot >= 0 && s.ScaleRoot < 12) roots[s.ScaleRoot] = true;
            for (int r = 0; r < 12; r++) if (roots[r]) Toggle(keys.DropDownItems, Scales.RootChoices[r], f.KeyRoots, r);
            keys.Enabled = keys.DropDownItems.Count > 0;

            ToolStripMenuItem date = DarkMenu.Sub(m, "Modified");
            foreach (int d in new int[] { 7, 30, 90 })
            {
                int days = d;
                bool on = f.WithinDays == days;
                Check(date.DropDownItems, SetFilter.WithinText(days), on, delegate
                { f.WithinDays = on ? -1 : days; f.OlderDays = -1; f.From = f.To = null; FiltersChanged(); });
            }
            date.DropDownItems.Add(new ToolStripSeparator());
            foreach (int d in new int[] { 90, 365 })
            {
                int days = d;
                bool on = f.OlderDays == days;
                Check(date.DropDownItems, SetFilter.OlderText(days), on, delegate
                { f.OlderDays = on ? -1 : days; f.WithinDays = -1; f.From = f.To = null; FiltersChanged(); });
            }

            ToolStripMenuItem ver = DarkMenu.Sub(m, "Live version");
            foreach (string v in _versions) Toggle(ver.DropDownItems, v, f.Versions, v);
            ver.Enabled = ver.DropDownItems.Count > 0;

            ToolStripMenuItem ren = DarkMenu.Sub(m, "Renders");
            Check(ren.DropDownItems, "Has renders", f.PreviewHasRenders, delegate
            { f.PreviewHasRenders = !f.PreviewHasRenders; f.PreviewNoRenders = false; FiltersChanged(); });
            Check(ren.DropDownItems, "No renders", f.PreviewNoRenders, delegate
            { f.PreviewNoRenders = !f.PreviewNoRenders; f.PreviewHasRenders = false; FiltersChanged(); });

            ToolStripMenuItem miss = DarkMenu.Sub(m, "Missing");
            Check(miss.DropDownItems, "Some plugins not installed", f.PluginsMissingOnly, delegate
            { f.PluginsMissingOnly = !f.PluginsMissingOnly; f.PluginsAllInstalled = false; FiltersChanged(); });
            Check(miss.DropDownItems, "Files missing", f.FilesMissing, delegate
            { f.FilesMissing = !f.FilesMissing; FiltersChanged(); });

            m.Items.Add(new ToolStripSeparator());
            Check(m.Items, "All filters…", false, EditFilters);
            if (!f.IsEmpty)
            {
                if (cur == null) Check(m.Items, "Save as collection…", false, SaveCollection);
                Check(m.Items, "Clear filters", false, ClearFilters);
            }
            if (saved.Count > 0)
            {
                ToolStripMenuItem del = DarkMenu.Sub(m, "Delete collection");
                foreach (FilterCollection c in saved)
                {
                    string name = c.Name;
                    Check(del.DropDownItems, name, false, delegate { DeleteCollection(name); });
                }
            }
            m.Show(_filtersBtn, new System.Drawing.Point(0, _filtersBtn.Height + Sc(6)));
        }

        /// <summary>The tempos met most often, in order of tempo, with how many projects
        /// each.</summary>
        void BpmMenu(ToolStripMenuItem sub)
        {
            Dictionary<int, HashSet<string>> met = new Dictionary<int, HashSet<string>>();
            foreach (SetEntry s in _index.Sets)
            {
                int b = SetFilter.Bpm(s);
                if (b <= 0) continue;
                HashSet<string> dirs;
                if (!met.TryGetValue(b, out dirs)) met[b] = dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                dirs.Add(s.Directory ?? s.Path);
            }
            List<int> top = new List<int>(met.Keys);
            top.Sort(delegate (int a, int b)
            { int c = met[b].Count.CompareTo(met[a].Count); return c != 0 ? c : a.CompareTo(b); });
            if (top.Count > 14) top.RemoveRange(14, top.Count - 14);
            top.Sort();
            foreach (int b in top)
            {
                int bpm = b;
                bool on = _filter.BpmMin == bpm && _filter.BpmMax == bpm;
                ToolStripMenuItem it = Check(sub.DropDownItems, bpm + " BPM", on, delegate
                { _filter.BpmMin = _filter.BpmMax = on ? -1 : bpm; FiltersChanged(); });
                it.ShortcutKeyDisplayString = met[bpm].Count.ToString(CultureInfo.InvariantCulture);
            }
            if (top.Count > 0) sub.DropDownItems.Add(new ToolStripSeparator());
            Check(sub.DropDownItems, "Range…", false, EditFilters);
        }

        static ToolStripMenuItem Check(ToolStripItemCollection to, string text, bool on, Action run)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text.Replace("&", "&&"));
            it.Checked = on;
            it.Click += delegate { run(); };
            to.Add(it);
            return it;
        }

        void Toggle<T>(ToolStripItemCollection to, string text, List<T> list, T value)
        {
            Check(to, text, list.Contains(value), delegate
            {
                if (!list.Remove(value)) list.Add(value);
                FiltersChanged();
            });
        }

        // ------------------------------------------------------------ collections

        /// <summary>The collection whose conditions are exactly the ones that are on.</summary>
        FilterCollection CurrentCollection()
        {
            if (_filter.IsEmpty) return null;
            string now = _filter.ToText();
            foreach (FilterCollection c in FilterCollection.Parse(_settings.Collections))
                if (Applied(c).ToText() == now) return c;
            return null;
        }

        /// <summary>The conditions of a collection as they come out when it is picked. The tags
        /// hidden for good ("archive") stay hidden: a collection adds its own to them.</summary>
        SetFilter Applied(FilterCollection c)
        {
            SetFilter f = SetFilter.FromText(c.Filter);
            List<string> own = new List<string>(f.HiddenTags);
            f.HiddenTags.Clear();
            f.HiddenTags.AddRange(_filter.HiddenTags);
            foreach (string t in own) if (!f.HiddenTags.Contains(t)) f.HiddenTags.Add(t);
            return f;
        }

        void ApplyCollection(FilterCollection c)
        {
            _filter.CopyFrom(Applied(c));
            FiltersChanged();
        }

        void SaveCollection()
        {
            using (NameDialog d = new NameDialog("Save as collection", "a name, like “Unfinished”", "", "Save"))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                List<FilterCollection> all = FilterCollection.Parse(_settings.Collections);
                // The same name means the same collection, with new conditions.
                all.RemoveAll(delegate (FilterCollection c)
                    { return string.Equals(c.Name, d.Value, StringComparison.CurrentCultureIgnoreCase); });
                all.Add(new FilterCollection { Name = d.Value, Filter = _filter.ToText() });
                StoreCollections(all);
                Notify("Saved “" + d.Value + "”. It is in the Filters menu");
            }
        }

        void DeleteCollection(string name)
        {
            List<FilterCollection> all = FilterCollection.Parse(_settings.Collections);
            all.RemoveAll(delegate (FilterCollection c) { return c.Name == name; });
            StoreCollections(all);
            Notify("Deleted the collection “" + name + "”");
        }

        void StoreCollections(List<FilterCollection> all)
        {
            _settings.Collections = FilterCollection.Join(all);
            _settings.Save();
            UpdateChips();
        }

        /// <summary>A tag was renamed or removed everywhere: whatever filters by it learns the
        /// new name — the filter that is on and the saved ones.</summary>
        void RenameTagInFilters(string from, string to)
        {
            RenameInList(_filter.Tags, from, to);
            RenameInList(_filter.HiddenTags, from, to);

            List<FilterCollection> all = FilterCollection.Parse(_settings.Collections);
            bool changed = false;
            foreach (FilterCollection c in all)
            {
                SetFilter f = SetFilter.FromText(c.Filter);
                // A tag removed everywhere stays in the collection: without its only condition
                // it would turn into "everything", and the tag may be back in a moment (Ctrl+Z).
                if (to == null || !f.Tags.Contains(from) && !f.HiddenTags.Contains(from)) continue;
                RenameInList(f.Tags, from, to);
                RenameInList(f.HiddenTags, from, to);
                c.Filter = f.ToText();
                changed = true;
            }
            if (changed) StoreCollections(all);
        }
    }

    /// <summary>Conditions kept under a name. In settings.cfg all of them are one line:
    /// name|conditions, separated by spaces, with the values escaped.</summary>
    public sealed class FilterCollection
    {
        public string Name = "", Filter = "";

        /// <summary>What a fresh install starts with — an example rather than a rule:
        /// projects nothing has been exported from yet.</summary>
        public const string Default = "Unfinished|renders=no";

        public static List<FilterCollection> Parse(string line)
        {
            List<FilterCollection> l = new List<FilterCollection>();
            foreach (string part in (line ?? "").Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int bar = part.IndexOf('|');
                if (bar <= 0) continue;
                l.Add(new FilterCollection { Name = Uri.UnescapeDataString(part.Substring(0, bar)), Filter = part.Substring(bar + 1) });
            }
            return l;
        }

        public static string Join(List<FilterCollection> all)
        {
            List<string> parts = new List<string>();
            foreach (FilterCollection c in all) parts.Add(Uri.EscapeDataString(c.Name) + "|" + c.Filter);
            return string.Join(" ", parts.ToArray());
        }
    }
}
