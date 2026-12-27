using System;
using System.Collections.Generic;
using System.Globalization;

namespace AbletonManager
{
    /// <summary>
    /// The set of conditions for the sets list. An empty condition filters nothing out, so "no
    /// filters" and "filters reset" are one and the same state.
    /// </summary>
    public sealed class SetFilter
    {
        public DateTime? From, To;                                  // by modification date
        // The same counted back from today: "last 30 days" in a saved collection has to mean
        // the last thirty days whenever it is opened.
        public int WithinDays = -1, OlderDays = -1;
        public int BpmMin = -1, BpmMax = -1;
        public readonly List<string> Versions = new List<string>(); // ShortVersion, «12.4.3»
        // 0..11 (C..B); -1 — a set with no key; -2 — "any key" (it has one at all)
        public readonly List<int> KeyRoots = new List<int>();
        public readonly List<int> KeyScales = new List<int>();      // scale index
        public readonly List<string> Tags = new List<string>();     // project tags, any of the selected ones
        // Projects with any of these tags are hidden — "done", "archive": tags then work as a
        // to-do list without a separate status.
        public readonly List<string> HiddenTags = new List<string>();
        public int TracksMin = -1, TracksMax = -1;
        public int PluginsMin = -1, PluginsMax = -1;
        public bool FilesComplete, FilesMissing, FilesUnreadable;   // none = any
        public bool PluginsMissingOnly;                             // only sets with holes in their plugins
        public bool PluginsAllInstalled;                           // only sets where everything is installed
        public bool PreviewHasRenders, PreviewNoRenders;

        public bool IsEmpty { get { return ActiveCount == 0; } }

        /// <summary>How many condition groups are on — this number sits on the
        /// button.</summary>
        public int ActiveCount
        {
            get
            {
                int n = 0;
                if (From.HasValue || To.HasValue || WithinDays >= 0 || OlderDays >= 0) n++;
                if (BpmMin >= 0 || BpmMax >= 0) n++;
                if (Versions.Count > 0) n++;
                if (KeyRoots.Count > 0 || KeyScales.Count > 0) n++;
                if (Tags.Count > 0) n++;
                if (HiddenTags.Count > 0) n++;
                if (TracksMin >= 0 || TracksMax >= 0) n++;
                if (PluginsMin >= 0 || PluginsMax >= 0 || PluginsMissingOnly || PluginsAllInstalled) n++;
                if (FilesComplete || FilesMissing || FilesUnreadable) n++;
                if (PreviewHasRenders || PreviewNoRenders) n++;
                return n;
            }
        }

        public bool Matches(SetEntry s, bool ignoreVersions = false, bool ignoreKeyRoots = false, bool ignoreKeyScales = false,
                            bool ignorePluginsState = false, bool ignoreFileState = false, bool ignoreRenders = false,
                            bool ignoreTags = false)
        {
            DateTime modified = s.Modified.ToLocalTime();
            if (From.HasValue && modified < From.Value) return false;
            if (To.HasValue && modified > To.Value) return false;
            if (WithinDays >= 0 && modified.Date < DateTime.Today.AddDays(-WithinDays)) return false;
            if (OlderDays >= 0 && modified.Date >= DateTime.Today.AddDays(-OlderDays)) return false;

            if (BpmMin >= 0 || BpmMax >= 0)
            {
                int bpm = Bpm(s);
                if (bpm <= 0 || BpmMin >= 0 && bpm < BpmMin || BpmMax >= 0 && bpm > BpmMax) return false;
            }

            if (!ignoreVersions && Versions.Count > 0 && !Versions.Contains(s.ShortVersion)) return false;

            // Keys are compared by number, not by text: "C#" and "Db" are one note, and how it
            // gets written depends on the PreferFlatRootNote box in the set itself. Special
            // values: -1 — "no key", -2 — "any key" (it has one at all).
            if (!ignoreKeyRoots && KeyRoots.Count > 0)
            {
                bool ok = KeyRoots.Contains(s.ScaleRoot)
                       || (s.ScaleRoot >= 0 && KeyRoots.Contains(-2));
                if (!ok) return false;
            }
            if (!ignoreKeyScales && KeyScales.Count > 0 && !KeyScales.Contains(s.ScaleIndex)) return false;

            // Several tags mean "or", just like versions: pick "drum" and "vocal" and we show
            // everything marked with at least one of them. Tags live in a separate file rather
            // than in the set, so we only reach for them when the filter on them is actually
            // on.
            if (!ignoreTags && Tags.Count > 0)
            {
                bool any = false;
                foreach (string t in ProjectMeta.TagsOf(s.ProjectDir))
                    if (Tags.Contains(t)) { any = true; break; }
                if (!any) return false;
            }
            // Not under ignoreTags: that one is for counting which tags can still be picked,
            // and a hidden project should not offer its tags there either.
            if (HiddenTags.Count > 0)
                foreach (string t in ProjectMeta.TagsOf(s.ProjectDir))
                    if (HiddenTags.Contains(t)) return false;

            if (TracksMin >= 0 && s.Tracks < TracksMin) return false;
            if (TracksMax >= 0 && s.Tracks > TracksMax) return false;
            if (PluginsMin >= 0 && s.Plugins.Length < PluginsMin) return false;
            if (PluginsMax >= 0 && s.Plugins.Length > PluginsMax) return false;

            if (!ignorePluginsState)
            {
                if (PluginsMissingOnly && s.MissingPlugins == 0) return false;
                if (PluginsAllInstalled && s.MissingPlugins > 0) return false;
            }

            if (!ignoreFileState && (FilesComplete || FilesMissing || FilesUnreadable))
            {
                bool unreadable = s.Error.Length > 0;
                bool missing = !unreadable && s.MissingFiles > 0;
                bool complete = !unreadable && !missing;
                if (!((FilesComplete && complete) || (FilesMissing && missing)
                                                  || (FilesUnreadable && unreadable))) return false;
            }

            if (!ignoreRenders && (PreviewHasRenders || PreviewNoRenders))
            {
                bool has = s.HasRenders;
                bool no = !s.HasRenders;
                if (!((PreviewHasRenders && has) || (PreviewNoRenders && no))) return false;
            }

            return true;
        }

        /// <summary>
        /// The search field's rule — one for both views of the catalog. The tiles used to look
        /// at the name alone while the table also searched plugins, tags and notes, and one
        /// query gave two different answers on Home and on Sets.
        /// </summary>
        public static bool MatchesSearch(SetEntry s, string q)
        {
            if (s.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0) return true;
            if (s.ProjectName.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0) return true;
            if (s.Path.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0) return true;
            foreach (string p in s.Plugins)
                if (p.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0) return true;

            // A render is the same "project name" for somebody searching by sound rather than
            // by a set's name. The selection is the same as the preview uses (without Samples),
            // see RenderNames.
            foreach (string r in s.RenderNames)
                if (r.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0) return true;

            // One's own tags and notes are search material too: otherwise a label put on by
            // hand would be visible only to the eye in the panel on the right.
            foreach (string tag in ProjectMeta.TagsOf(s.ProjectDir))
                if (tag.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0) return true;
            if (ProjectMeta.NoteOf(s.ProjectDir).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)
                return true;

            return false;
        }

        public void Clear()
        {
            From = To = null;
            WithinDays = OlderDays = BpmMin = BpmMax = -1;
            Versions.Clear(); KeyRoots.Clear(); KeyScales.Clear(); Tags.Clear(); HiddenTags.Clear();
            TracksMin = TracksMax = PluginsMin = PluginsMax = -1;
            FilesComplete = FilesMissing = FilesUnreadable = false;
            PluginsMissingOnly = PluginsAllInstalled = false;
            PreviewHasRenders = PreviewNoRenders = false;
        }

        public void CopyFrom(SetFilter o)
        {
            Clear();
            From = o.From; To = o.To;
            WithinDays = o.WithinDays; OlderDays = o.OlderDays;
            BpmMin = o.BpmMin; BpmMax = o.BpmMax;
            Versions.AddRange(o.Versions);
            KeyRoots.AddRange(o.KeyRoots);
            KeyScales.AddRange(o.KeyScales);
            Tags.AddRange(o.Tags);
            HiddenTags.AddRange(o.HiddenTags);
            TracksMin = o.TracksMin; TracksMax = o.TracksMax;
            PluginsMin = o.PluginsMin; PluginsMax = o.PluginsMax;
            PluginsMissingOnly = o.PluginsMissingOnly;
            PluginsAllInstalled = o.PluginsAllInstalled;
            FilesComplete = o.FilesComplete;
            FilesMissing = o.FilesMissing;
            FilesUnreadable = o.FilesUnreadable;
            PreviewHasRenders = o.PreviewHasRenders;
            PreviewNoRenders = o.PreviewNoRenders;
        }

        /// <summary>The tempo as it is written in the table: a set at 139.98 is a set at
        /// 140.</summary>
        public static int Bpm(SetEntry s) { return (int)Math.Round(s.Tempo); }

        // ------------------------------------------------------------------ in words

        /// <summary>The conditions one by one, the way they are read above the list. Remove
        /// takes only that one off.</summary>
        public List<FilterChip> Chips()
        {
            List<FilterChip> l = new List<FilterChip>();
            Values(l, Tags, delegate (string t) { return t; });
            Values(l, HiddenTags, delegate (string t) { return "not " + t; });
            if (BpmMin >= 0 || BpmMax >= 0)
                l.Add(new FilterChip(RangeText(BpmMin, BpmMax, "BPM"), delegate { BpmMin = BpmMax = -1; }));
            Values(l, KeyRoots, delegate (int r)
            { return r == -2 ? "Any key" : r < 0 ? "No key" : "Key " + Scales.RootChoices[r]; });
            Values(l, KeyScales, delegate (int s) { return Scales.ScaleName(s); });
            if (WithinDays >= 0) l.Add(new FilterChip(WithinText(WithinDays), delegate { WithinDays = -1; }));
            if (OlderDays >= 0) l.Add(new FilterChip(OlderText(OlderDays), delegate { OlderDays = -1; }));
            if (From.HasValue) l.Add(new FilterChip("From " + DayText(From.Value), delegate { From = null; }));
            if (To.HasValue) l.Add(new FilterChip("Until " + DayText(To.Value), delegate { To = null; }));
            Values(l, Versions, delegate (string v) { return "Live " + v; });
            if (TracksMin >= 0 || TracksMax >= 0)
                l.Add(new FilterChip(RangeText(TracksMin, TracksMax, "tracks"), delegate { TracksMin = TracksMax = -1; }));
            if (PluginsMin >= 0 || PluginsMax >= 0)
                l.Add(new FilterChip(RangeText(PluginsMin, PluginsMax, "plugins"), delegate { PluginsMin = PluginsMax = -1; }));
            if (PluginsMissingOnly) l.Add(new FilterChip("Plugins missing", delegate { PluginsMissingOnly = false; }));
            if (PluginsAllInstalled) l.Add(new FilterChip("All plugins installed", delegate { PluginsAllInstalled = false; }));
            if (FilesComplete) l.Add(new FilterChip("Files complete", delegate { FilesComplete = false; }));
            if (FilesMissing) l.Add(new FilterChip("Files missing", delegate { FilesMissing = false; }));
            if (FilesUnreadable) l.Add(new FilterChip("Unreadable", delegate { FilesUnreadable = false; }));
            if (PreviewHasRenders) l.Add(new FilterChip("Has renders", delegate { PreviewHasRenders = false; }));
            if (PreviewNoRenders) l.Add(new FilterChip("No renders", delegate { PreviewNoRenders = false; }));
            return l;
        }

        static void Values<T>(List<FilterChip> l, List<T> values, Func<T, string> text)
        {
            foreach (T v in values)
            {
                T value = v;
                l.Add(new FilterChip(text(v), delegate { values.Remove(value); }));
            }
        }

        static string DayText(DateTime d) { return d.ToString("d MMM yyyy", CultureInfo.InvariantCulture); }

        public static string WithinText(int days) { return "Last " + days + " days"; }

        public static string OlderText(int days)
        {
            return days == 365 ? "Untouched for a year" : "Untouched for " + days + " days";
        }

        /// <summary>"140 BPM", "120–140 BPM", "120+ BPM", "up to 100 BPM".</summary>
        public static string RangeText(int min, int max, string unit)
        {
            return (min >= 0 && max >= 0 ? (min == max ? min.ToString(CultureInfo.InvariantCulture) : min + "–" + max)
                  : min >= 0 ? min + "+" : "up to " + max) + " " + unit;
        }

        // ------------------------------------------------------------------ as a line

        /// <summary>The conditions as one line without spaces, for a saved collection:
        /// "tags=wip,bass;bpm=140-140". Sorted, so that equal conditions are equal
        /// lines.</summary>
        public string ToText()
        {
            List<string> p = new List<string>();
            if (From.HasValue) p.Add("from=" + FormatDate(From));
            if (To.HasValue) p.Add("to=" + FormatDate(To));
            if (WithinDays >= 0) p.Add("within=" + WithinDays);
            if (OlderDays >= 0) p.Add("older=" + OlderDays);
            Put(p, "bpm", BpmMin, BpmMax);
            Put(p, "tracks", TracksMin, TracksMax);
            Put(p, "plugins", PluginsMin, PluginsMax);
            Put(p, "live", Versions);
            Put(p, "root", Texts(KeyRoots));
            Put(p, "scale", Texts(KeyScales));
            Put(p, "tags", Tags);
            Put(p, "hide", HiddenTags);
            List<string> state = new List<string>();
            if (PluginsMissingOnly) state.Add("pluginsmissing");
            if (PluginsAllInstalled) state.Add("pluginsall");
            if (FilesComplete) state.Add("complete");
            if (FilesMissing) state.Add("filesmissing");
            if (FilesUnreadable) state.Add("unreadable");
            Put(p, "state", state);
            if (PreviewHasRenders) p.Add("renders=yes");
            if (PreviewNoRenders) p.Add("renders=no");
            return string.Join(";", p.ToArray());
        }

        public static SetFilter FromText(string text)
        {
            SetFilter f = new SetFilter();
            foreach (string part in (text ?? "").Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq < 0) continue;
                string key = part.Substring(0, eq), val = part.Substring(eq + 1);
                List<string> list = new List<string>();
                foreach (string v in val.Split(','))
                    if (v.Length > 0) list.Add(Uri.UnescapeDataString(v));
                if (key == "from") f.From = ParseDate(val, false);
                else if (key == "to") f.To = ParseDate(val, true);
                else if (key == "within") f.WithinDays = ParseCount(val);
                else if (key == "older") f.OlderDays = ParseCount(val);
                else if (key == "bpm") Take(val, out f.BpmMin, out f.BpmMax);
                else if (key == "tracks") Take(val, out f.TracksMin, out f.TracksMax);
                else if (key == "plugins") Take(val, out f.PluginsMin, out f.PluginsMax);
                else if (key == "live") f.Versions.AddRange(list);
                else if (key == "root") Numbers(list, f.KeyRoots, -2, 11);
                else if (key == "scale") Numbers(list, f.KeyScales, 0, Scales.ScaleCount - 1);
                else if (key == "tags") f.Tags.AddRange(list);
                else if (key == "hide") f.HiddenTags.AddRange(list);
                else if (key == "state")
                {
                    f.PluginsMissingOnly = list.Contains("pluginsmissing");
                    f.PluginsAllInstalled = list.Contains("pluginsall");
                    f.FilesComplete = list.Contains("complete");
                    f.FilesMissing = list.Contains("filesmissing");
                    f.FilesUnreadable = list.Contains("unreadable");
                }
                else if (key == "renders") { f.PreviewHasRenders = val == "yes"; f.PreviewNoRenders = val == "no"; }
            }
            return f;
        }

        static void Put(List<string> p, string key, int min, int max)
        {
            if (min >= 0 || max >= 0) p.Add(key + "=" + FormatCount(min) + "-" + FormatCount(max));
        }

        static void Put(List<string> p, string key, List<string> values)
        {
            if (values.Count == 0) return;
            List<string> v = new List<string>();
            foreach (string s in values) v.Add(Uri.EscapeDataString(s));
            v.Sort(StringComparer.Ordinal);
            p.Add(key + "=" + string.Join(",", v.ToArray()));
        }

        static List<string> Texts(List<int> values)
        {
            return values.ConvertAll(delegate (int v) { return v.ToString(CultureInfo.InvariantCulture); });
        }

        static void Take(string val, out int min, out int max)
        {
            int dash = val.IndexOf('-');
            min = ParseCount(dash < 0 ? val : val.Substring(0, dash));
            max = ParseCount(dash < 0 ? val : val.Substring(dash + 1));
        }

        static void Numbers(List<string> from, List<int> to, int lowest, int highest)
        {
            int v;
            foreach (string s in from)
                if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v >= lowest && v <= highest) to.Add(v);
        }

        // -------------------------------------------------------------------- dates

        /// <summary>
        /// Parses a date leniently: "2026" is the whole year, "2026-08" the whole month,
        /// "2026-08-07" the day. For an upper bound the end of the period is taken, or "up to
        /// 2026" would cut off everything past the first of January.
        /// </summary>
        public static DateTime? ParseDate(string text, bool upperBound)
        {
            if (text == null) return null;
            string t = text.Trim().Replace('/', '-').Replace('.', '-');
            if (t.Length == 0) return null;

            string[] parts = t.Split('-');
            int year, month = 1, day = 1;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out year)) return null;
            if (year < 1900 || year > 2200) return null;

            bool hasMonth = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer,
                                                             CultureInfo.InvariantCulture, out month);
            bool hasDay = parts.Length > 2 && int.TryParse(parts[2], NumberStyles.Integer,
                                                          CultureInfo.InvariantCulture, out day);
            if (hasMonth && (month < 1 || month > 12)) return null;
            if (!hasMonth) month = 1;
            if (hasDay && (day < 1 || day > DateTime.DaysInMonth(year, month))) return null;
            if (!hasDay) day = 1;

            DateTime d = new DateTime(year, month, day);
            if (!upperBound) return d;

            if (!hasMonth) return new DateTime(year, 12, 31, 23, 59, 59);
            if (!hasDay) return new DateTime(year, month, DateTime.DaysInMonth(year, month), 23, 59, 59);
            return d.AddDays(1).AddSeconds(-1);
        }

        public static string FormatDate(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("yyyy-MM-dd") : "";
        }

        /// <summary>A number from the field; empty or junk means "no limit".</summary>
        public static int ParseCount(string text)
        {
            if (text == null) return -1;
            int v;
            if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return -1;
            return v < 0 ? -1 : v;
        }

        public static string FormatCount(int v) { return v < 0 ? "" : v.ToString(CultureInfo.InvariantCulture); }
    }
}
