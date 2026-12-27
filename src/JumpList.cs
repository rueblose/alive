using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// The menu of the taskbar button (a right click on it): the projects worked on last. A
    /// click opens the set in Live, whether Alive is running or not.
    ///
    /// Windows keeps the menu itself, by the path of the exe, and shows it while the program is
    /// closed too. An item is a shortcut to Alive.exe with "--live path": that copy opens the
    /// set and leaves, with no window — see Program. Not a shortcut to the .als: for a set
    /// deleted since, Windows would offer to delete "the shortcut".
    /// </summary>
    static class JumpList
    {
        /// <summary>"Alive.exe --live path.als" — open the set in Live and quit.</summary>
        public const string Arg = "--live";

        /// <summary>As many as Windows shows by default without a setting of its own.</summary>
        const int Most = 10;

        public sealed class Item
        {
            public string Path = "", Title = "";
            public long Modified;
        }

        static string _last;            // what the menu holds already
        static int _running;

        // ------------------------------------------------------------------ choosing

        /// <summary>One line per project, the freshest set stands for it, the way the home page
        /// shows them. Projects hidden by a tag stay hidden here too.</summary>
        public static List<Item> Pick(List<SetEntry> sets, List<string> hiddenTags, string removed)
        {
            Dictionary<string, long> gone = ParseRemoved(removed);
            List<SetEntry> all = new List<SetEntry>();
            foreach (SetEntry s in sets) if (!s.IsBackup) all.Add(s);
            all = ProjectIndex.CollapseByFolder(all);
            all.Sort(delegate (SetEntry a, SetEntry b) { return b.Modified.CompareTo(a.Modified); });

            List<Item> items = new List<Item>();
            List<SetEntry> from = new List<SetEntry>();
            foreach (SetEntry s in all)
            {
                if (items.Count == Most) break;
                bool hidden = false;
                foreach (string t in ProjectMeta.TagsOf(s.ProjectDir)) if (hiddenTags.Contains(t)) hidden = true;
                long at;
                if (hidden || gone.TryGetValue(s.Path, out at) && s.Modified.Ticks <= at) continue;
                items.Add(new Item { Path = s.Path, Title = s.Name, Modified = s.Modified.Ticks });
                from.Add(s);
            }

            // Two "untitled" in one menu cannot be told apart: the folder is added to both.
            Dictionary<string, int> met = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
            foreach (Item i in items) { int n; met.TryGetValue(i.Title, out n); met[i.Title] = n + 1; }
            for (int i = 0; i < items.Count; i++)
                if (met[from[i].Name] > 1 && from[i].ProjectName.Length > 0)
                    items[i].Title = from[i].Name + " (" + from[i].ProjectName + ")";
            return items;
        }

        // ------------------------------------------------------------------ taken out by hand

        /// <summary>What the person took out with "Remove from this list" stays out until the
        /// project is saved again. In settings.cfg: path|time, separated by spaces.</summary>
        static Dictionary<string, long> ParseRemoved(string line)
        {
            Dictionary<string, long> d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (line ?? "").Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int bar = part.IndexOf('|');
                long at;
                if (bar > 0 && long.TryParse(part.Substring(bar + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out at))
                    d[Uri.UnescapeDataString(part.Substring(0, bar))] = at;
            }
            return d;
        }

        /// <summary>The line with these added. The oldest go once there are too many.</summary>
        public static string AddRemoved(string line, List<Item> more)
        {
            Dictionary<string, long> d = ParseRemoved(line);
            foreach (Item i in more) d[i.Path] = i.Modified;
            List<KeyValuePair<string, long>> l = new List<KeyValuePair<string, long>>(d);
            l.Sort(delegate (KeyValuePair<string, long> a, KeyValuePair<string, long> b) { return b.Value.CompareTo(a.Value); });
            if (l.Count > 50) l.RemoveRange(50, l.Count - 50);
            List<string> parts = new List<string>();
            foreach (KeyValuePair<string, long> p in l)
                parts.Add(Uri.EscapeDataString(p.Key) + "|" + p.Value.ToString(CultureInfo.InvariantCulture));
            return string.Join(" ", parts.ToArray());
        }

        // ------------------------------------------------------------------ writing

        /// <summary>Put the menu together in the background: it is a conversation with the
        /// shell, and the window has no reason to wait for it. removed is called on that thread
        /// with what the person has taken out since the last time.</summary>
        public static void Update(List<Item> items, Action<List<Item>> removed)
        {
            StringBuilder key = new StringBuilder();
            foreach (Item i in items) key.Append(i.Path).Append('|').Append(i.Title).Append('\n');
            if (key.ToString() == _last) return;
            if (Interlocked.Exchange(ref _running, 1) == 1) return;     // the next scan brings it again

            string now = key.ToString();
            Thread t = new Thread(delegate ()
            {
                try
                {
                    List<Item> gone = Write(items);
                    _last = now;
                    if (gone.Count > 0) removed(gone);
                }
                // Recent items may be switched off in Windows itself; then there is no menu.
                catch (Exception ex) { _last = now; Diag.Line("jump list: " + ex.Message); }
                finally { Interlocked.Exchange(ref _running, 0); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        static List<Item> Write(List<Item> items)
        {
            List<Item> gone = new List<Item>();
            ICustomDestinationList list = (ICustomDestinationList)new DestinationList();
            try
            {
                Guid iid = typeof(IObjectArray).GUID;
                uint slots;
                object taken;
                list.BeginList(out slots, ref iid, out taken);

                // Windows refuses the whole list if something just taken out is put back.
                HashSet<string> away = Arguments((IObjectArray)taken);
                IObjectCollection links = (IObjectCollection)new ObjectCollection();
                string icon;
                int index;
                SetIcon(out icon, out index);
                uint n = 0;
                foreach (Item i in items)
                {
                    if (away.Contains(ArgumentsOf(i.Path))) { gone.Add(i); continue; }
                    links.AddObject(Link(i, icon, index));
                    n++;
                }
                if (n > 0) list.AppendCategory("Recent projects", links);
                list.CommitList();
            }
            catch { try { list.AbortList(); } catch { } throw; }
            finally { Marshal.ReleaseComObject(list); }
            return gone;
        }

        static string ArgumentsOf(string path) { return Arg + " \"" + path + "\""; }

        static HashSet<string> Arguments(IObjectArray links)
        {
            HashSet<string> found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            uint n;
            links.GetCount(out n);
            Guid iid = typeof(IShellLinkW).GUID;
            for (uint i = 0; i < n; i++)
            {
                try
                {
                    object o;
                    links.GetAt(i, ref iid, out o);
                    StringBuilder sb = new StringBuilder(2048);
                    ((IShellLinkW)o).GetArguments(sb, sb.Capacity);
                    found.Add(sb.ToString());
                }
                catch { }
            }
            return found;
        }

        static object Link(Item i, string icon, int index)
        {
            IShellLinkW link = (IShellLinkW)new ShellLink();
            link.SetPath(Application.ExecutablePath);
            link.SetArguments(ArgumentsOf(i.Path));
            link.SetDescription(i.Path.Length < 260 ? i.Path : i.Title);     // the hint of the item
            link.SetIconLocation(icon, index);

            IPropertyStore props = (IPropertyStore)link;
            PropertyKey title = new PropertyKey();
            title.Format = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9");
            title.Id = 2;       // PKEY_Title
            PropVariant v = new PropVariant();
            v.Type = 31;        // VT_LPWSTR
            v.Value = Marshal.StringToCoTaskMemUni(i.Title);
            try { props.SetValue(ref title, ref v); props.Commit(); }
            finally { Marshal.FreeCoTaskMem(v.Value); }
            return link;
        }

        /// <summary>The icon a set has in Explorer; without Live installed — our own.</summary>
        static void SetIcon(out string file, out int index)
        {
            file = Application.ExecutablePath;
            index = 0;
            try
            {
                uint size = 1024;
                StringBuilder sb = new StringBuilder((int)size);
                if (AssocQueryString(0x400 /* INIT_IGNOREUNKNOWN */, 15 /* DEFAULTICON */, ".als", null, sb, ref size) != 0) return;
                string s = Environment.ExpandEnvironmentVariables(sb.ToString().Trim());
                int comma = s.LastIndexOf(','), at = 0;
                if (comma > 0 && int.TryParse(s.Substring(comma + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out at))
                    s = s.Substring(0, comma);
                s = s.Trim().Trim('"');
                if (File.Exists(s)) { file = s; index = at; }
            }
            catch { }
        }

        // ------------------------------------------------------------------ opening

        /// <summary>The other end of an item: open the set in Live. Only an existing .als: what
        /// else could stand on a command line is not ours to start.</summary>
        public static void Open(string path)
        {
            if (!path.EndsWith(".als", StringComparison.OrdinalIgnoreCase)) return;
            string wrong = null;
            if (!File.Exists(path)) wrong = "This set is no longer there. It may have been moved or renamed:\n\n" + path;
            else
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                catch (Exception ex) { wrong = "Could not open the set: " + ex.Message + "\n\n" + path; }
            if (wrong == null) return;
            Application.EnableVisualStyles();
            MessageBox.Show(wrong, "Alive", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ------------------------------------------------------------------ the shell

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int AssocQueryString(int flags, int what, string assoc, string extra, StringBuilder o, ref uint size);

        [ComImport, Guid("77f10cf0-3db5-4966-b520-b7c54fd35ed6")] class DestinationList { }
        [ComImport, Guid("2d3468c1-36a7-43b6-ac24-d3f02fd9607a")] class ObjectCollection { }
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct PropertyKey { public Guid Format; public uint Id; }

        [StructLayout(LayoutKind.Sequential)]
        struct PropVariant { public ushort Type, R1, R2, R3; public IntPtr Value, More; }

        [ComImport, Guid("6332debf-87b5-4670-90c0-5e57b408a49e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICustomDestinationList
        {
            void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string id);
            void BeginList(out uint slots, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object removed);
            void AppendCategory([MarshalAs(UnmanagedType.LPWStr)] string name, IObjectCollection items);
            void AppendKnownCategory(int which);
            void AddUserTasks(IObjectCollection items);
            void CommitList();
            void GetRemovedDestinations(ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object removed);
            void DeleteList([MarshalAs(UnmanagedType.LPWStr)] string id);
            void AbortList();
        }

        [ComImport, Guid("92CA9DCD-5622-4bba-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IObjectArray
        {
            void GetCount(out uint n);
            void GetAt(uint i, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object o);
        }

        // IObjectArray's two methods first: the COM table of a derived interface starts with
        // its parent's, and .NET does not add them by itself.
        [ComImport, Guid("5632b1a4-e38a-400a-928a-d4cd63230295"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IObjectCollection
        {
            void GetCount(out uint n);
            void GetAt(uint i, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object o);
            void AddObject([MarshalAs(UnmanagedType.IUnknown)] object o);
            void AddFromArray(IObjectArray a);
            void RemoveObjectAt(uint i);
            void Clear();
        }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max, IntPtr find, uint flags);
            void GetIDList(out IntPtr id);
            void SetIDList(IntPtr id);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetHotkey(out short k);
            void SetHotkey(short k);
            void GetShowCmd(out int c);
            void SetShowCmd(int c);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max, out int i);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, uint r);
            void Resolve(IntPtr h, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            void GetCount(out uint n);
            void GetAt(uint i, out PropertyKey k);
            void GetValue(ref PropertyKey k, out PropVariant v);
            void SetValue(ref PropertyKey k, ref PropVariant v);
            void Commit();
        }
    }
}
