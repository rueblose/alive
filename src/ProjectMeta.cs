using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AbletonManager
{
    /// <summary>
    /// Tags and notes written by the user. A separate notes.cfg next to the settings — this is
    /// data about projects, not a program setting.
    ///
    /// The key is the project folder, not the path to the .als. A project has a dozen versions
    /// lying next to each other, and tags bound to a file would have to be re-applied to each
    /// one; besides, "final2.als" appears only after the project has been marked, and the label
    /// would not carry over to it. The folder, meanwhile, is the same for every version.
    ///
    /// Tags deliberately come with no vocabulary: no genres, no statuses, no ratings set up in
    /// advance — whatever the person writes is what it is.
    /// </summary>
    public static class ProjectMeta
    {
        sealed class Entry
        {
            public readonly List<string> Tags = new List<string>();
            public string Note = "";
            public bool Empty { get { return Tags.Count == 0 && Note.Length == 0; } }
        }

        static readonly Dictionary<string, Entry> _byDir =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        static bool _loaded;

        /// <summary>
        /// notes.cfg is there but would not be read (another program held it). Saving then
        /// would put the few entries made since in place of every tag and note on disk, so
        /// nothing is saved until the next start reads the file.
        /// </summary>
        static bool _unread;

        static string FilePath { get { return Path.Combine(Settings.Dir, "notes.cfg"); } }

        /// <summary>Has the tag set grown — time for the window to rebuild its list.</summary>
        public static event Action Changed;

        // ------------------------------------------------------------------ reading

        /// <summary>Forget what was read and read notes.cfg again on the next ask — for the
        /// phone companion's background process, which does not write the file but sees Alive
        /// change it.</summary>
        internal static void Reload()
        {
            _byDir.Clear();
            _loaded = false;
            _unread = false;
        }

        static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;

                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string key = line.Substring(0, eq);
                    string rest = line.Substring(eq + 1);

                    // The path and the value are separated by a tab: paths never contain one,
                    // while equals signs and commas turn up all the time.
                    int tab = rest.IndexOf('\t');
                    if (tab < 0) continue;
                    string dir = rest.Substring(0, tab);
                    string val = rest.Substring(tab + 1);
                    if (dir.Length == 0) continue;

                    Entry e = Slot(dir);
                    if (key == "tags")
                    {
                        foreach (string t in val.Split(','))
                        {
                            string tag = t.Trim();
                            if (tag.Length > 0 && !Has(e.Tags, tag)) e.Tags.Add(tag);
                        }
                    }
                    else if (key == "note") e.Note = Unescape(val);
                }
            }
            catch (Exception ex) { _unread = true; Diag.Fail("notes.cfg: read", ex); }
        }

        static Entry Slot(string dir)
        {
            Entry e;
            if (!_byDir.TryGetValue(dir, out e)) { e = new Entry(); _byDir[dir] = e; }
            return e;
        }

        static bool Has(List<string> list, string value)
        {
            foreach (string s in list)
                if (string.Equals(s, value, StringComparison.CurrentCultureIgnoreCase)) return true;
            return false;
        }

        static void Save()
        {
            if (_unread) return;
            try
            {
                if (!Directory.Exists(Settings.Dir)) Directory.CreateDirectory(Settings.Dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# Alive - tags and notes, one project folder per key");
                foreach (KeyValuePair<string, Entry> kv in _byDir)
                {
                    if (kv.Value.Empty) continue;
                    if (kv.Value.Tags.Count > 0)
                        sb.Append("tags=").Append(kv.Key).Append('\t')
                          .AppendLine(string.Join(", ", kv.Value.Tags.ToArray()));
                    if (kv.Value.Note.Length > 0)
                        sb.Append("note=").Append(kv.Key).Append('\t')
                          .AppendLine(Escape(kv.Value.Note));
                }
                Settings.WriteFile(FilePath, sb.ToString());
            }
            catch { }
        }

        // The note is multi-line and the file is line-based — breaks go out as "\n".
        static string Escape(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\\n");
        }

        static string Unescape(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i]); continue; }
                char next = s[++i];
                if (next == 'n') sb.Append("\r\n");
                else sb.Append(next);          // "\\" and everything else — as is
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------- access

        public static List<string> TagsOf(string dir)
        {
            Load();
            Entry e;
            if (string.IsNullOrEmpty(dir) || !_byDir.TryGetValue(dir, out e)) return new List<string>();
            return new List<string>(e.Tags);
        }

        public static string NoteOf(string dir)
        {
            Load();
            Entry e;
            if (string.IsNullOrEmpty(dir) || !_byDir.TryGetValue(dir, out e)) return "";
            return e.Note;
        }

        public static bool HasAnything(string dir)
        {
            Load();
            Entry e;
            return !string.IsNullOrEmpty(dir) && _byDir.TryGetValue(dir, out e) && !e.Empty;
        }

        public static void Set(string dir, IEnumerable<string> tags, string note)
        {
            Load();
            if (string.IsNullOrEmpty(dir)) return;

            Entry e = Slot(dir);
            e.Tags.Clear();
            if (tags != null)
                foreach (string t in tags)
                {
                    string tag = (t ?? "").Trim();
                    if (tag.Length > 0 && !Has(e.Tags, tag)) e.Tags.Add(tag);
                }
            e.Note = (note ?? "").Trim();

            if (e.Empty) _byDir.Remove(dir);
            Save();
            if (Changed != null) Changed();
        }

        /// <summary>
        /// One edit for many projects at once: add these tags, take those off, leave the rest of
        /// each project's tags and its note as they are. A tag in both lists is added — the
        /// dialog does not let that happen, this is only so the result is defined. One write of
        /// notes.cfg for the whole batch, not one per project. Returns how many projects
        /// actually changed.
        /// </summary>
        public static int EditTags(IEnumerable<string> dirs, IEnumerable<string> add, IEnumerable<string> remove)
        {
            Load();
            List<string> plus = new List<string>(), minus = new List<string>();
            if (add != null)
                foreach (string t in add)
                {
                    string tag = (t ?? "").Trim();
                    if (tag.Length > 0 && !Has(plus, tag)) plus.Add(tag);
                }
            if (remove != null)
                foreach (string t in remove)
                {
                    string tag = (t ?? "").Trim();
                    if (tag.Length > 0 && !Has(plus, tag) && !Has(minus, tag)) minus.Add(tag);
                }

            int changed = 0;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in dirs)
            {
                if (string.IsNullOrEmpty(dir) || !seen.Add(dir)) continue;
                Entry e = Slot(dir);
                bool touched = false;
                for (int i = e.Tags.Count - 1; i >= 0; i--)
                    if (Has(minus, e.Tags[i])) { e.Tags.RemoveAt(i); touched = true; }
                foreach (string tag in plus)
                    if (!Has(e.Tags, tag)) { e.Tags.Add(tag); touched = true; }
                if (e.Empty) _byDir.Remove(dir);
                if (touched) changed++;
            }

            if (changed > 0)
            {
                Save();
                if (Changed != null) Changed();
            }
            return changed;
        }

        /// <summary>How many of these project folders carry each tag — for the bulk editor,
        /// which shows what is already on the selection. Most used first.</summary>
        public static List<KeyValuePair<string, int>> TagCounts(IEnumerable<string> dirs)
        {
            Load();
            List<KeyValuePair<string, int>> result = new List<KeyValuePair<string, int>>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in dirs)
            {
                Entry e;
                if (string.IsNullOrEmpty(dir) || !seen.Add(dir) || !_byDir.TryGetValue(dir, out e)) continue;
                foreach (string tag in e.Tags)
                {
                    int at = -1;
                    for (int i = 0; i < result.Count; i++)
                        if (string.Equals(result[i].Key, tag, StringComparison.CurrentCultureIgnoreCase)) { at = i; break; }
                    if (at < 0) result.Add(new KeyValuePair<string, int>(tag, 1));
                    else result[at] = new KeyValuePair<string, int>(result[at].Key, result[at].Value + 1);
                }
            }
            result.Sort(delegate (KeyValuePair<string, int> a, KeyValuePair<string, int> b)
            {
                int c = b.Value.CompareTo(a.Value);
                return c != 0 ? c : string.Compare(a.Key, b.Key, StringComparison.CurrentCultureIgnoreCase);
            });
            return result;
        }

        // ------------------------------------------------------------------- to-dos

        /// <summary>
        /// A to-do is simply a line of the note that starts with "[ ]" or "[x]" (a leading "- "
        /// or "* " is allowed, as in Markdown). No separate list and no new file: the note stays
        /// plain text, readable and editable as before, and the checkboxes are just a way of
        /// showing it.
        /// </summary>
        public static bool ParseTask(string line, out bool done, out string text)
        {
            done = false;
            text = null;
            if (line == null) return false;
            int i = 0;
            while (i < line.Length && (line[i] == ' ' || line[i] == '\t')) i++;
            if (i + 1 < line.Length && (line[i] == '-' || line[i] == '*') && line[i + 1] == ' ') i += 2;
            if (i + 3 > line.Length) return false;
            if (line[i] != '[' || line[i + 2] != ']') return false;
            char m = line[i + 1];
            if (m == ' ') done = false;
            else if (m == 'x' || m == 'X') done = true;
            else return false;
            text = line.Substring(i + 3).Trim();
            return true;
        }

        public static string[] NoteLines(string note)
        {
            return (note ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        /// <summary>How many to-dos the project's note has and how many are ticked.</summary>
        public static void TaskCounts(string dir, out int done, out int total)
        {
            done = total = 0;
            foreach (Todo t in TasksIn(NoteOf(dir)))
            {
                total++;
                if (t.Done) done++;
            }
        }

        /// <summary>The to-dos of a note, in its order.</summary>
        public static List<Todo> TasksIn(string note)
        {
            List<Todo> list = new List<Todo>();
            string[] lines = NoteLines(note);
            for (int i = 0; i < lines.Length; i++)
            {
                bool done; string text;
                if (ParseTask(lines[i], out done, out text) && text.Length > 0)
                    list.Add(new Todo { Line = i, Text = text, Done = done });
            }
            return list;
        }

        /// <summary>The note without its to-dos: what the person wrote as text.</summary>
        public static string PlainOf(string note)
        {
            List<string> plain = new List<string>();
            foreach (string line in NoteLines(note))
            {
                bool done; string text;
                if (!ParseTask(line, out done, out text)) plain.Add(line);
            }
            return string.Join("\r\n", plain.ToArray()).Trim();
        }

        /// <summary>
        /// The note again out of its text and its to-dos. While the text is the same, every
        /// to-do stays on its line: somebody may have grouped them under headings. With the text
        /// rewritten there is no telling where they belonged, and they go after it.
        /// </summary>
        public static string Compose(string old, string plain, IList<Todo> tasks)
        {
            plain = (plain ?? "").Trim();
            List<string> lines = new List<string>();
            int after = -1;                               // where the new ones go
            if (string.Join("\n", NoteLines(plain)) == string.Join("\n", NoteLines(PlainOf(old))))
            {
                string[] was = NoteLines(old);
                for (int i = 0; i < was.Length; i++)
                {
                    bool done; string text;
                    if (!ParseTask(was[i], out done, out text)) { lines.Add(was[i]); continue; }
                    foreach (Todo t in tasks)
                        if (t.Line == i)
                        {
                            lines.Add(t.Done == done && t.Text == text ? was[i] : TaskLine(t));
                            after = lines.Count;
                        }
                }
            }
            else
            {
                if (plain.Length > 0) lines.AddRange(NoteLines(plain));
                foreach (Todo t in tasks) if (t.Line >= 0) lines.Add(TaskLine(t));
            }
            if (after < 0) after = lines.Count;
            foreach (Todo t in tasks) if (t.Line < 0) lines.Insert(after++, TaskLine(t));
            return string.Join("\r\n", lines.ToArray()).Trim();
        }

        static string TaskLine(Todo t)
        {
            return (t.Done ? "[x] " : "[ ] ") + t.Text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        public static void AddTask(string dir, string text)
        {
            string note = NoteOf(dir);
            List<Todo> tasks = TasksIn(note);
            tasks.Add(new Todo { Text = text });
            Set(dir, TagsOf(dir), Compose(note, PlainOf(note), tasks));
        }

        /// <summary>Another text for the to-do on this line; an empty one deletes it. was — what
        /// it read when it was shown: the note may have been rewritten since, from the phone for
        /// one, and then nothing is touched.</summary>
        public static void EditTask(string dir, int line, string was, string text)
        {
            string note = NoteOf(dir);
            List<Todo> tasks = TasksIn(note);
            Todo t = tasks.Find(delegate (Todo x) { return x.Line == line && x.Text == was; });
            if (t == null) return;
            t.Text = (text ?? "").Trim();
            if (t.Text.Length == 0) tasks.Remove(t);
            Set(dir, TagsOf(dir), Compose(note, PlainOf(note), tasks));
        }

        /// <summary>Tick or untick the to-do on line lineIndex of the note — only the mark
        /// inside the brackets changes.</summary>
        public static void ToggleTask(string dir, int lineIndex)
        {
            Load();
            Entry e;
            if (string.IsNullOrEmpty(dir) || !_byDir.TryGetValue(dir, out e)) return;
            string[] lines = NoteLines(e.Note);
            if (lineIndex < 0 || lineIndex >= lines.Length) return;
            bool d; string t;
            if (!ParseTask(lines[lineIndex], out d, out t)) return;
            string line = lines[lineIndex];
            int at = line.IndexOf('[');
            lines[lineIndex] = line.Substring(0, at + 1) + (d ? " " : "x") + line.Substring(at + 2);
            e.Note = string.Join("\r\n", lines);
            Save();
            if (Changed != null) Changed();
        }

        /// <summary>Every project folder that has any tags or a note.</summary>
        public static List<string> AllDirs()
        {
            Load();
            return new List<string>(_byDir.Keys);
        }

        /// <summary>
        /// Rename a tag on every project. If the new name is already a tag, the two merge: a
        /// project that had both keeps one. A change of case alone ("Wip" to "wip") is a rename
        /// too. Returns how many projects changed.
        /// </summary>
        public static int RenameTag(string from, string to)
        {
            Load();
            from = (from ?? "").Trim();
            to = (to ?? "").Trim().Replace(",", " ").Trim();
            if (from.Length == 0 || to.Length == 0 || from == to) return 0;

            int changed = 0;
            foreach (Entry e in _byDir.Values)
            {
                int at = -1;
                for (int i = 0; i < e.Tags.Count; i++)
                    if (string.Equals(e.Tags[i], from, StringComparison.CurrentCultureIgnoreCase)) { at = i; break; }
                if (at < 0) continue;
                if (e.Tags[at] == to) continue;

                // The new name may already be on this project under another spelling — then
                // the old one simply goes.
                int dup = -1;
                for (int i = 0; i < e.Tags.Count; i++)
                    if (i != at && string.Equals(e.Tags[i], to, StringComparison.CurrentCultureIgnoreCase)) { dup = i; break; }
                if (dup >= 0) { e.Tags.RemoveAt(at); if (dup > at) dup--; e.Tags[dup] = to; }
                else e.Tags[at] = to;
                changed++;
            }
            if (changed > 0)
            {
                Save();
                if (Changed != null) Changed();
            }
            return changed;
        }

        /// <summary>Everything written so far, folder by folder: tags and the note — see
        /// Undo.</summary>
        internal static Dictionary<string, KeyValuePair<List<string>, string>> Snapshot()
        {
            Load();
            Dictionary<string, KeyValuePair<List<string>, string>> all =
                new Dictionary<string, KeyValuePair<List<string>, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, Entry> kv in _byDir)
                all[kv.Key] = new KeyValuePair<List<string>, string>(new List<string>(kv.Value.Tags), kv.Value.Note);
            return all;
        }

        /// <summary>Put these folders' tags and notes back, in one write.</summary>
        internal static void Restore(Dictionary<string, KeyValuePair<List<string>, string>> dirs)
        {
            Load();
            foreach (KeyValuePair<string, KeyValuePair<List<string>, string>> kv in dirs)
            {
                Entry e = Slot(kv.Key);
                e.Tags.Clear();
                e.Tags.AddRange(kv.Value.Key);
                e.Note = kv.Value.Value;
                if (e.Empty) _byDir.Remove(kv.Key);
            }
            Save();
            if (Changed != null) Changed();
        }

        /// <summary>Parses the string "drum, vocal, beat" into tags.</summary>
        public static List<string> ParseTags(string text)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(text)) return result;
            foreach (string t in text.Split(','))
            {
                string tag = t.Trim();
                if (tag.Length > 0 && !Has(result, tag)) result.Add(tag);
            }
            return result;
        }

        public static string JoinTags(IEnumerable<string> tags)
        {
            List<string> list = new List<string>();
            foreach (string t in tags) list.Add(t);
            return string.Join(", ", list.ToArray());
        }

        /// <summary>
        /// Every tag already used somewhere, alphabetically. Needed so that the second time the
        /// same tag can be picked from a list instead of recalling how it was spelled.
        /// </summary>
        public static List<string> AllTags()
        {
            Load();
            List<string> all = new List<string>();
            foreach (KeyValuePair<string, Entry> kv in _byDir)
                foreach (string t in kv.Value.Tags)
                    if (!Has(all, t)) all.Add(t);
            all.Sort(StringComparer.CurrentCultureIgnoreCase);
            return all;
        }
    }
}
