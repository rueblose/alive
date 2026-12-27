using System;
using System.Collections.Generic;

namespace AbletonManager
{
    /// <summary>
    /// Ctrl+Z for what a person writes about their projects: tags, notes, to-dos and stars —
    /// one project's or the whole library's (a tag renamed, merged or removed everywhere).
    ///
    /// A step remembers what every touched project had before and after, not the whole file: an
    /// edit from the phone may come in between, and undoing must put back only its own change.
    /// Where the project has been changed since, tags are put back one by one and a note that is
    /// no longer the one this step wrote is left alone.
    ///
    /// Lives in memory only: what was done yesterday is no longer a slip of the hand.
    /// </summary>
    public static class Undo
    {
        sealed class Change
        {
            public string Dir;
            public List<string> TagsWas, TagsNow;
            public string NoteWas, NoteNow;
        }

        sealed class Step
        {
            public string Name;
            public readonly List<Change> Changes = new List<Change>();
            public readonly List<string> PinsWas = new List<string>();
            public readonly List<string> PinsNow = new List<string>();
            public bool PinsTouched;
            public string RenamedFrom, RenamedTo;
        }

        const int Keep = 50;
        static readonly List<Step> _back = new List<Step>(), _forward = new List<Step>();
        static int _depth;

        public static bool CanUndo { get { return _back.Count > 0; } }
        public static bool CanRedo { get { return _forward.Count > 0; } }

        /// <summary>Make an edit that Ctrl+Z will take back under this name ("Tags on 3
        /// projects"). An edit that changed nothing leaves no step.</summary>
        public static void Do(string name, Action edit) { Do(name, null, null, edit); }

        /// <summary>The same for a tag renamed everywhere: whoever holds the tag's name (a
        /// filter) learns on undo that it is called the old way again.</summary>
        public static void Do(string name, string renamedFrom, string renamedTo, Action edit)
        {
            if (_depth > 0) { edit(); return; }

            Dictionary<string, KeyValuePair<List<string>, string>> was = ProjectMeta.Snapshot();
            List<string> pins = HomeStore.Pins;
            _depth++;
            try { edit(); }
            finally { _depth--; }

            Step s = new Step { Name = name, RenamedFrom = renamedFrom, RenamedTo = renamedTo };
            Dictionary<string, KeyValuePair<List<string>, string>> now = ProjectMeta.Snapshot();
            HashSet<string> dirs = new HashSet<string>(was.Keys, StringComparer.OrdinalIgnoreCase);
            dirs.UnionWith(now.Keys);
            foreach (string d in dirs)
            {
                KeyValuePair<List<string>, string> a = Of(was, d), b = Of(now, d);
                if (a.Value == b.Value && Same(a.Key, b.Key)) continue;
                s.Changes.Add(new Change { Dir = d, TagsWas = a.Key, TagsNow = b.Key, NoteWas = a.Value, NoteNow = b.Value });
            }

            List<string> pinsNow = HomeStore.Pins;
            if (!Same(pins, pinsNow))
            {
                s.PinsTouched = true;
                s.PinsWas.AddRange(pins);
                s.PinsNow.AddRange(pinsNow);
            }

            if (s.Changes.Count == 0 && !s.PinsTouched) return;
            _back.Add(s);
            if (_back.Count > Keep) _back.RemoveAt(0);
            _forward.Clear();
        }

        /// <summary>Take the last step back. Returns its name, or null when there is
        /// none.</summary>
        public static string Back(Action<string, string> renamed)
        {
            return Move(_back, _forward, true, renamed);
        }

        /// <summary>Do the last undone step again.</summary>
        public static string Forward(Action<string, string> renamed)
        {
            return Move(_forward, _back, false, renamed);
        }

        static string Move(List<Step> from, List<Step> to, bool back, Action<string, string> renamed)
        {
            if (from.Count == 0) return null;
            Step s = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            to.Add(s);

            Dictionary<string, KeyValuePair<List<string>, string>> state = ProjectMeta.Snapshot();
            Dictionary<string, KeyValuePair<List<string>, string>> want =
                new Dictionary<string, KeyValuePair<List<string>, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (Change c in s.Changes)
            {
                KeyValuePair<List<string>, string> cur = Of(state, c.Dir);
                List<string> tagsLeft = back ? c.TagsNow : c.TagsWas, tagsWant = back ? c.TagsWas : c.TagsNow;
                string noteLeft = back ? c.NoteNow : c.NoteWas, noteWant = back ? c.NoteWas : c.NoteNow;
                want[c.Dir] = new KeyValuePair<List<string>, string>(
                    Same(cur.Key, tagsLeft) ? tagsWant : Merge(cur.Key, tagsLeft, tagsWant),
                    cur.Value == noteLeft ? noteWant : cur.Value);
            }
            if (want.Count > 0) ProjectMeta.Restore(want);
            if (s.PinsTouched)
            {
                List<string> left = back ? s.PinsNow : s.PinsWas, wantPins = back ? s.PinsWas : s.PinsNow;
                List<string> cur = HomeStore.Pins;
                HomeStore.Restore(Same(cur, left) ? wantPins : Merge(cur, left, wantPins));
            }

            if (renamed != null && s.RenamedFrom != null)
            {
                if (back) renamed(s.RenamedTo, s.RenamedFrom); else renamed(s.RenamedFrom, s.RenamedTo);
            }
            return s.Name;
        }

        /// <summary>The list has moved on since: only what the step added goes and only what it
        /// took off comes back.</summary>
        static List<string> Merge(List<string> current, List<string> left, List<string> want)
        {
            List<string> r = new List<string>();
            foreach (string t in current) if (!left.Contains(t) || want.Contains(t)) r.Add(t);
            foreach (string t in want) if (!left.Contains(t) && !r.Contains(t)) r.Add(t);
            return r;
        }

        static KeyValuePair<List<string>, string> Of(Dictionary<string, KeyValuePair<List<string>, string>> all, string dir)
        {
            KeyValuePair<List<string>, string> v;
            return all.TryGetValue(dir, out v) ? v : new KeyValuePair<List<string>, string>(new List<string>(), "");
        }

        static bool Same(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
