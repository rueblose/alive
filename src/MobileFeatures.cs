using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// The phone companion's second half: waveforms, project covers, the few edits the phone
    /// may make, and shared links.
    ///
    /// The edits touch Alive's own data only — tags and notes (notes.cfg) and pins (home.cfg),
    /// the same files Alive's own windows write. A project's folder and its .als are still
    /// only ever read. Every edit needs the token in a header (see Authorized), which a page
    /// elsewhere cannot add to a request.
    /// </summary>
    public static partial class MobileServer
    {
        static bool IsWriteRoute(string path)
        {
            return path.StartsWith("/api/project/", StringComparison.Ordinal);
        }

        static SetEntry FindProject(string id)
        {
            SetEntry set;
            lock (_projects) _projects.TryGetValue(id, out set);
            if (set != null) return set;
            ProjectsJson();
            lock (_projects) _projects.TryGetValue(id, out set);
            return set;
        }

        // ------------------------------------------------------------------ reads

        static bool TryFeature(Stream s, Request r)
        {
            const string peaks = "/api/peaks/";
            if (r.Path.StartsWith(peaks, StringComparison.Ordinal))
            {
                string path;
                lock (_projects) _files.TryGetValue(r.Path.Substring(peaks.Length), out path);
                if (path == null) { Text(s, r, 404, "No such file — reload the list"); return true; }
                Json(s, r, "{\"peaks\":" + PeaksJson(path) + "}");
                return true;
            }

            // The cover of a tile: the project's first render (the pinned one, else the newest
            // — what Alive's own preview would play) with its waveform.
            const string cover = "/api/cover/";
            if (r.Path.StartsWith(cover, StringComparison.Ordinal))
            {
                SetEntry set = FindProject(r.Path.Substring(cover.Length));
                if (set == null) { Text(s, r, 404, "No such project — reload the list"); return true; }
                List<RenderFile> files = RenderScan.Find(set);
                Remember(set, files);
                if (files.Count == 0) { Json(s, r, "{\"render\":null}"); return true; }
                RenderFile f = files[0];
                string id = Id(f.Path);
                lock (_projects) _files[id] = f.Path;
                Json(s, r, "{\"render\":{\"id\":" + Str(id) + ",\"name\":" + Str(f.Name) + ",\"ext\":" + Str(f.Ext.ToLowerInvariant())
                         + ",\"modified\":" + Time(f.Modified) + "},\"peaks\":" + PeaksJson(f.Path) + "}");
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ waveforms

        const int PeakCount = 240;
        static readonly Dictionary<string, string> _peaks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The render's envelope as 240 numbers 0..100, read by the same WaveReader the
        /// player window uses. Kept in memory and on disk next to the AAC copies, keyed by the
        /// file's size and time, so a re-export is read again and nothing else is.
        /// </summary>
        static string PeaksJson(string path)
        {
            string key;
            try
            {
                FileInfo fi = new FileInfo(path);
                key = Id(path) + "-" + fi.Length.ToString(CultureInfo.InvariantCulture) + "-"
                    + fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
            }
            catch { return "[]"; }

            lock (_peaks) { string have; if (_peaks.TryGetValue(key, out have)) return have; }

            string dir = Path.Combine(Settings.Dir, "phone-cache");
            string file = Path.Combine(dir, key + ".peaks");
            string json = null;
            try { if (File.Exists(file)) json = File.ReadAllText(file); } catch { }

            if (json == null)
            {
                Waveform w = WaveReader.Read(path, PeakCount);
                StringBuilder sb = new StringBuilder("[");
                if (w != null && w.Ok)
                {
                    float top = 0f;
                    for (int i = 0; i < w.Max.Length; i++) top = Math.Max(top, Math.Max(Math.Abs(w.Max[i]), Math.Abs(w.Min[i])));
                    if (top <= 0f) top = 1f;
                    for (int i = 0; i < w.Max.Length; i++)
                    {
                        float v = Math.Max(Math.Abs(w.Max[i]), Math.Abs(w.Min[i])) / top;
                        if (i > 0) sb.Append(',');
                        sb.Append((int)Math.Round(v * 100));
                    }
                }
                sb.Append(']');
                json = sb.ToString();
                if (json.Length > 2)
                    try { Directory.CreateDirectory(dir); File.WriteAllText(file, json); } catch { }
            }

            lock (_peaks)
            {
                if (_peaks.Count > 2000) _peaks.Clear();
                _peaks[key] = json;
            }
            return json;
        }

        // ------------------------------------------------------------------ writes

        static bool HandleWrite(Stream s, Request r)
        {
            Dictionary<string, object> body = MiniJson.Parse(Encoding.UTF8.GetString(r.Body));
            if (body == null) { Text(s, r, 400, "Bad JSON"); return true; }

            SetEntry set = FindProject(r.Path.Substring("/api/project/".Length));
            if (set == null) { Text(s, r, 404, "No such project — reload the list"); return true; }

            string error = null;
            OnUi(delegate
            {
                try { error = Edit(set, body); }
                catch (Exception ex) { error = ex.Message; }
            });
            if (error != null) { Text(s, r, 400, error); return true; }

            // The project as it is now, so the phone can redraw it without a second request.
            string dir = set.ProjectDir;
            List<string> tags = null;
            string note = "";
            bool pinned = false;
            OnUi(delegate
            {
                tags = ProjectMeta.TagsOf(dir);
                note = ProjectMeta.NoteOf(dir);
                pinned = PinnedInFolder(set);
            });
            StringBuilder sb = new StringBuilder("{\"tags\":[");
            if (tags != null)
                for (int i = 0; i < tags.Count; i++) { if (i > 0) sb.Append(','); sb.Append(Str(tags[i])); }
            sb.Append("],\"note\":").Append(Str(note)).Append(",\"pinned\":").Append(pinned ? "true" : "false").Append('}');
            return Json(s, r, sb.ToString());
        }

        /// <summary>One edit of Alive's own data about a project; null when it went
        /// through. Runs where tags and pins may be touched (see OnUi).</summary>
        static string Edit(SetEntry set, Dictionary<string, object> body)
        {
            string dir = set.ProjectDir;
            List<string> tags = ProjectMeta.TagsOf(dir);
            string note = ProjectMeta.NoteOf(dir);
            bool metaChanged = false;

            object v;
            if (body.TryGetValue("tags", out v))
            {
                List<object> list = v as List<object>;
                if (list == null) return "tags must be a list";
                tags = new List<string>();
                foreach (object t in list)
                {
                    string tag = (t as string ?? "").Trim().Replace(",", " ");
                    if (tag.Length > 0 && tag.Length <= 60 && !tags.Contains(tag)) tags.Add(tag);
                }
                metaChanged = true;
            }
            if (body.TryGetValue("note", out v))
            {
                string text = v as string;
                if (text == null) return "note must be text";
                if (text.Length > 20000) return "The note is too long";
                // Alive's notes box is a Windows text box: it shows a line break only for CRLF.
                note = text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
                metaChanged = true;
            }
            if (body.TryGetValue("append", out v))
            {
                string line = (v as string ?? "").Trim();
                if (line.Length == 0 || line.Length > 2000) return "Nothing to add";
                note = note.Length == 0 ? line : note.TrimEnd() + "\r\n" + line.Replace("\r", " ").Replace("\n", " ");
                metaChanged = true;
            }
            if (metaChanged) ProjectMeta.Set(dir, tags, note);

            if (body.TryGetValue("pinned", out v))
            {
                if (!(v is bool)) return "pinned must be true or false";
                bool want = (bool)v;
                if (want && !PinnedInFolder(set)) HomeStore.TogglePin(set.Path);
                if (!want)
                    foreach (SetEntry other in SetsInFolder(set))
                        if (HomeStore.IsPinned(other.Path)) HomeStore.TogglePin(other.Path);
            }
            return null;
        }

        static List<SetEntry> SetsInFolder(SetEntry set)
        {
            List<SetEntry> result = new List<SetEntry>();
            List<SetEntry> all = _sets != null ? _sets() : new List<SetEntry>();
            foreach (SetEntry s in all)
                if (string.Equals(s.Directory, set.Directory, StringComparison.OrdinalIgnoreCase)) result.Add(s);
            if (result.Count == 0) result.Add(set);
            return result;
        }

        static bool PinnedInFolder(SetEntry set)
        {
            foreach (SetEntry s in SetsInFolder(set)) if (HomeStore.IsPinned(s.Path)) return true;
            return false;
        }

    }

    /// <summary>
    /// Just enough JSON for the phone's small requests: objects, arrays, strings, numbers,
    /// true, false, null. Numbers come back as double. Null on anything malformed.
    /// </summary>
    static class MiniJson
    {
        public static Dictionary<string, object> Parse(string text)
        {
            try
            {
                int i = 0;
                object v = Value(text, ref i);
                Skip(text, ref i);
                if (i != text.Length) return null;
                return v as Dictionary<string, object>;
            }
            catch { return null; }
        }

        static void Skip(string t, ref int i) { while (i < t.Length && char.IsWhiteSpace(t[i])) i++; }

        static object Value(string t, ref int i)
        {
            Skip(t, ref i);
            char c = t[i];
            if (c == '{')
            {
                Dictionary<string, object> o = new Dictionary<string, object>(StringComparer.Ordinal);
                i++; Skip(t, ref i);
                if (t[i] == '}') { i++; return o; }
                while (true)
                {
                    Skip(t, ref i);
                    string k = (string)Value(t, ref i);
                    Skip(t, ref i);
                    if (t[i++] != ':') throw new FormatException();
                    o[k] = Value(t, ref i);
                    Skip(t, ref i);
                    if (t[i] == ',') { i++; continue; }
                    if (t[i] == '}') { i++; return o; }
                    throw new FormatException();
                }
            }
            if (c == '[')
            {
                List<object> a = new List<object>();
                i++; Skip(t, ref i);
                if (t[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Add(Value(t, ref i));
                    Skip(t, ref i);
                    if (t[i] == ',') { i++; continue; }
                    if (t[i] == ']') { i++; return a; }
                    throw new FormatException();
                }
            }
            if (c == '"')
            {
                StringBuilder sb = new StringBuilder();
                i++;
                while (t[i] != '"')
                {
                    if (t[i] == '\\')
                    {
                        i++;
                        char e = t[i++];
                        switch (e)
                        {
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'u': sb.Append((char)int.Parse(t.Substring(i, 4), NumberStyles.HexNumber)); i += 4; break;
                            default: sb.Append(e); break;
                        }
                    }
                    else sb.Append(t[i++]);
                }
                i++;
                return sb.ToString();
            }
            if (t.Length - i >= 4 && string.CompareOrdinal(t, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (t.Length - i >= 5 && string.CompareOrdinal(t, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (t.Length - i >= 4 && string.CompareOrdinal(t, i, "null", 0, 4) == 0) { i += 4; return null; }

            int start = i;
            while (i < t.Length && "+-0123456789.eE".IndexOf(t[i]) >= 0) i++;
            return double.Parse(t.Substring(start, i - start), CultureInfo.InvariantCulture);
        }
    }
}
