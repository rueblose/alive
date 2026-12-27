using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// The conditions that are on as pills above the list, and collections — a set of conditions
    /// kept under a name.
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

        // ------------------------------------------------------- the filters button

        /// <summary>What the Filters button opens on this tab.</summary>
        void ShowFilters()
        {
            if (SetsDomain) EditFilters();
            else if (PluginsDomain) EditPluginFilters();
            else ShowSampleLens();
        }

        // ------------------------------------------------------------ collections

        /// <summary>The collection whose conditions are exactly the ones that are on.</summary>
        FilterCollection CurrentCollection()
        {
            return FilterCollection.Current(FilterCollection.Parse(_settings.Collections), _filter);
        }

        void ApplyCollection(FilterCollection c)
        {
            _filter.CopyFrom(c.Over(FilterCollection.Hidden(FilterCollection.Parse(_settings.Collections), _filter)));
            FiltersChanged();
        }

        void SaveCollection()
        {
            using (NameDialog d = new NameDialog("Save as collection", "a name", "", "Save"))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                List<FilterCollection> all = FilterCollection.Parse(_settings.Collections);
                // The same name means the same collection, with new conditions.
                all.RemoveAll(delegate (FilterCollection c)
                    { return string.Equals(c.Name, d.Value, StringComparison.CurrentCultureIgnoreCase); });
                all.Add(new FilterCollection { Name = d.Value, Filter = _filter.ToText() });
                StoreCollections(all);
                Notify("Saved “" + d.Value + "”. It is at the top of the Filters window");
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

        /// <summary>The example the first builds with collections put into the settings by
        /// themselves. Nobody asked for it, so it is dropped on reading.</summary>
        const string OldExample = "Unfinished|renders=no";

        public static string WithoutExample(string line)
        {
            List<string> parts = new List<string>((line ?? "").Split(' '));
            parts.Remove(OldExample);
            return string.Join(" ", parts.ToArray());
        }

        /// <summary>The conditions of the collection as they come out when it is picked over the
        /// ones that are on. The tags hidden for good ("archive") stay hidden: a collection adds
        /// its own to them.</summary>
        public SetFilter Over(SetFilter now)
        {
            SetFilter f = SetFilter.FromText(Filter);
            List<string> own = new List<string>(f.HiddenTags);
            f.HiddenTags.Clear();
            f.HiddenTags.AddRange(now.HiddenTags);
            foreach (string t in own) if (!f.HiddenTags.Contains(t)) f.HiddenTags.Add(t);
            return f;
        }

        /// <summary>Only the tags hidden besides the collection that is on: what the next one is
        /// picked over, or the tags hidden by the first would stay hidden for good.</summary>
        public static SetFilter Hidden(List<FilterCollection> all, SetFilter now)
        {
            SetFilter f = new SetFilter();
            f.HiddenTags.AddRange(now.HiddenTags);
            FilterCollection cur = Current(all, now);
            if (cur != null) foreach (string t in SetFilter.FromText(cur.Filter).HiddenTags) f.HiddenTags.Remove(t);
            return f;
        }

        /// <summary>The collection whose conditions are exactly the ones that are on, or
        /// null.</summary>
        public static FilterCollection Current(List<FilterCollection> all, SetFilter now)
        {
            if (now.IsEmpty) return null;
            string text = now.ToText();
            foreach (FilterCollection c in all) if (c.Over(now).ToText() == text) return c;
            return null;
        }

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
