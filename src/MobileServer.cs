using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// The phone companion: a small web server on the local network that shows the project list
    /// and plays the renders, and the page it serves (src\mobile\index.html) is the whole app on
    /// the phone side. Off by default (Settings.MobileOn); the second network door the program
    /// has after UpdateCheck, and this one only listens.
    ///
    /// Read-only by construction. There is no route that takes a body, every method but GET and
    /// HEAD is refused, and the only files that can be read are the renders RenderScan.Find
    /// turned up for a project the list itself offered — a request names a file by an id this
    /// server handed out, never by a path. Tags, notes and pins are shown, not edited.
    ///
    /// Built on a bare TcpListener rather than HttpListener on purpose: HttpListener goes
    /// through http.sys, and listening on anything but localhost there takes an URL ACL that
    /// only an administrator can add. A socket needs nothing of the kind — Windows only asks
    /// once, through its firewall prompt, whether the program may accept connections.
    ///
    /// Who may ask: a device on a private network (10/8, 172.16/12, 192.168/16, link-local,
    /// loopback, IPv6 ULA) that knows the token. The token reaches the phone through the QR
    /// code in Settings, in the fragment of the link (#t=…), which a browser never sends to the
    /// server; the page keeps it and puts it in a header (in ?t= for the audio element, which
    /// cannot send headers).
    /// </summary>
    public static partial class MobileServer
    {
        public const int DefaultPort = 47800;

        static readonly object Gate = new object();
        static TcpListener _listener;
        static int _port;
        static string _token = "";
        static string _error = "";

        static Action<MethodInvoker> _onUi;
        static Func<List<SetEntry>> _sets;
        static Settings _settings;

        /// <summary>True in the background process (Alive.exe --companion): it is the one that
        /// serves, and Apply must not hand the work on to itself.</summary>
        public static bool Host;

        // id -> what it stands for; filled as the lists are handed out.
        static readonly Dictionary<string, SetEntry> _projects = new Dictionary<string, SetEntry>();
        static readonly Dictionary<string, string> _files = new Dictionary<string, string>();

        /// <summary>The window whose thread owns the tags, notes and pins (none of them may be
        /// read from another thread), and where the catalog comes from.</summary>
        public static void Attach(Control ui, Func<List<SetEntry>> sets)
        {
            Attach(delegate (MethodInvoker work)
            {
                if (ui == null || ui.IsDisposed || !ui.IsHandleCreated || !ui.InvokeRequired) { work(); return; }
                IAsyncResult ar = ui.BeginInvoke(work);
                // Not Invoke: a window that is closing never gets to it, and the request would
                // hang the thread for good. Five seconds and the answer goes out without tags.
                ar.AsyncWaitHandle.WaitOne(5000);
            }, sets);
        }

        /// <summary>The same with any way of getting onto the thread that owns the tags —
        /// the background process has no window and uses a lock instead.</summary>
        public static void Attach(Action<MethodInvoker> onUi, Func<List<SetEntry>> sets)
        {
            _onUi = onUi;
            _sets = sets;
        }

        public static bool Running { get { lock (Gate) return _listener != null; } }
        public static int Port { get { lock (Gate) return _port; } }

        /// <summary>Why the server is not running although it was asked to; empty when it
        /// is.</summary>
        public static string Error { get { lock (Gate) return _error; } }

        /// <summary>A fresh token: 256 random bits, URL-safe.</summary>
        public static string NewToken()
        {
            byte[] b = new byte[32];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        /// <summary>Bring the server in line with the settings: start, stop, or restart on a
        /// new port or token. Safe to call as often as one likes.</summary>
        public static void Apply(Settings s)
        {
            _settings = s;
            if (!Host)
            {
                bool changed = false;
                if (s.MobileOn && s.MobileToken.Length == 0)
                { s.MobileToken = NewToken(); changed = true; }
                if (changed) s.Save();

                Companion.SetAutostart(s.MobileOn && s.MobileBackground);

                // Background mode: the tray process serves, this window does not. Started here
                // if it is not up yet; it reads the same settings.cfg and follows its changes.
                if (s.MobileOn && s.MobileBackground)
                {
                    lock (Gate) { StopLocked(); _error = ""; }
                    Companion.Ensure();
                    return;
                }

                // Background mode was just switched off: the tray process sees that in
                // settings.cfg and quits, but holds the port until it does. Come back once it
                // has gone.
                if (Companion.Running)
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        Companion.WaitGone(6000);
                        if (!Companion.Running) Apply(s);
                    });
                    return;
                }
            }

            lock (Gate)
            {
                bool want = s.MobileOn;
                if (_listener != null && (!want || _port != s.MobilePort || _token != s.MobileToken))
                    StopLocked();
                _token = s.MobileToken;
                if (!want) _error = "";
                else if (_listener == null) StartLocked(s);
            }
        }

        static void StartLocked(Settings s)
        {
            try
            {
                TcpListener l = new TcpListener(IPAddress.Any, s.MobilePort);
                l.Start();
                _listener = l;
                _port = s.MobilePort;
                _error = "";
                Thread t = new Thread(delegate () { AcceptLoop(l); });
                t.IsBackground = true;
                t.Name = "mobile server";
                t.Start();
                Diag.Line("mobile: listening on port " + _port);
            }
            catch (Exception ex)
            {
                _error = ex is SocketException && ((SocketException)ex).SocketErrorCode == SocketError.AddressAlreadyInUse
                    ? "Port " + s.MobilePort + " is taken by another program"
                    : ex.Message;
                Diag.Line("mobile: cannot listen on " + s.MobilePort + ": " + ex.Message);
            }
        }

        public static void Stop()
        {
            lock (Gate) StopLocked();
        }

        static void StopLocked()
        {
            if (_listener == null) return;
            try { _listener.Stop(); } catch { }
            _listener = null;
            lock (_projects) { _projects.Clear(); _files.Clear(); }
            Diag.Line("mobile: stopped");
        }

        // ------------------------------------------------------------------ addresses

        /// <summary>
        /// The IPv4 addresses a phone on the same network can reach this machine at, the likely
        /// one first: an interface with a gateway, not a virtual adapter or a VPN.
        /// </summary>
        public static List<string> LanAddresses()
        {
            List<KeyValuePair<int, string>> found = new List<KeyValuePair<int, string>>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    IPInterfaceProperties p = ni.GetIPProperties();
                    bool gateway = false;
                    foreach (GatewayIPAddressInformation g in p.GatewayAddresses)
                        if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))
                            gateway = true;

                    string name = (ni.Name + " " + ni.Description).ToLowerInvariant();
                    bool virt = false;
                    foreach (string v in new string[] { "virtual", "vethernet", "vmware", "virtualbox",
                                                        "hyper-v", "tailscale", "zerotier", "wsl", "vpn", "tap-" })
                        if (name.Contains(v)) virt = true;

                    foreach (UnicastIPAddressInformation a in p.UnicastAddresses)
                    {
                        if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (!IsPrivate(a.Address) || IPAddress.IsLoopback(a.Address)) continue;
                        byte[] b = a.Address.GetAddressBytes();
                        if (b[0] == 169 && b[1] == 254) continue;
                        int rank = (gateway ? 0 : 2) + (virt ? 1 : 0);
                        found.Add(new KeyValuePair<int, string>(rank, a.Address.ToString()));
                    }
                }
            }
            catch (Exception ex) { Diag.Line("mobile: addresses: " + ex.Message); }

            found.Sort(delegate (KeyValuePair<int, string> x, KeyValuePair<int, string> y) { return x.Key.CompareTo(y.Key); });
            List<string> result = new List<string>();
            foreach (KeyValuePair<int, string> kv in found)
                if (!result.Contains(kv.Value)) result.Add(kv.Value);
            return result;
        }

        /// <summary>Where the phone can find the server on the local network.</summary>
        public static List<string> BaseUrls(Settings s)
        {
            List<string> result = new List<string>();
            foreach (string a in LanAddresses())
                result.Add("http://" + a + ":" + s.MobilePort.ToString(CultureInfo.InvariantCulture));
            return result;
        }

        /// <summary>The link the QR code carries.</summary>
        public static string PairingUrl(string baseUrl, Settings s)
        {
            return baseUrl + "/#t=" + s.MobileToken;
        }

        static bool IsPrivate(IPAddress a)
        {
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            if (IPAddress.IsLoopback(a)) return true;
            byte[] b = a.GetAddressBytes();
            if (a.AddressFamily == AddressFamily.InterNetwork)
                return b[0] == 10
                    || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                    || (b[0] == 192 && b[1] == 168)
                    || (b[0] == 169 && b[1] == 254);
            if (a.AddressFamily == AddressFamily.InterNetworkV6)
                return a.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC;
            return false;
        }

        // ------------------------------------------------------------------ connections

        static void AcceptLoop(TcpListener l)
        {
            while (true)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); }
                catch { return; }      // Stop() closes the socket and ends the loop here
                ThreadPool.QueueUserWorkItem(delegate { Serve(c); });
            }
        }

        sealed class Request
        {
            public string Method = "", Path = "", Query = "";
            public byte[] Body = new byte[0];
            public readonly Dictionary<string, string> Headers =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        static void Serve(TcpClient c)
        {
            try
            {
                using (c)
                {
                    c.NoDelay = true;
                    c.ReceiveTimeout = 15000;
                    c.SendTimeout = 30000;
                    IPEndPoint remote = c.Client.RemoteEndPoint as IPEndPoint;
                    NetworkStream ns = c.GetStream();

                    // Keep-alive: Safari asks for a file in many small ranges, and a new
                    // connection for each costs more than the range itself.
                    for (int served = 0; served < 100; served++)
                    {
                        Request r = ReadRequest(ns);
                        if (r == null) return;
                        if (remote == null || !IsPrivate(remote.Address))
                        {
                            Text(ns, r, 403, "Only devices on the local network");
                            return;
                        }
                        // A tunnel (a cloudflared left running from somewhere else) delivers
                        // every request from 127.0.0.1 with Cloudflare's headers on it. Refused:
                        // it must not turn "local network only" into "the whole internet".
                        bool viaTunnel = IPAddress.IsLoopback(remote.Address) &&
                                         (r.Headers.ContainsKey("Cf-Ray") || r.Headers.ContainsKey("Cf-Connecting-Ip"));
                        if (viaTunnel)
                        {
                            Text(ns, r, 403, "Only devices on the local network");
                            return;
                        }
                        if (!Handle(ns, r)) return;
                        string conn;
                        if (r.Headers.TryGetValue("Connection", out conn) &&
                            conn.Equals("close", StringComparison.OrdinalIgnoreCase)) return;
                    }
                }
            }
            catch (IOException) { }          // the phone hung up mid-file: normal when seeking
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Diag.Line("mobile: " + ex.GetType().Name + ": " + ex.Message); }
        }

        static Request ReadRequest(Stream s)
        {
            // Headers only — nothing here accepts a body. 16 KB is plenty for a GET.
            byte[] buf = new byte[16384];
            int len = 0;
            while (true)
            {
                int b;
                try { b = s.ReadByte(); }
                catch (IOException) { return null; }
                if (b < 0) return null;
                if (len == buf.Length) return null;
                buf[len++] = (byte)b;
                if (len >= 4 && buf[len - 4] == '\r' && buf[len - 3] == '\n' && buf[len - 2] == '\r' && buf[len - 1] == '\n')
                    break;
            }

            string[] lines = Encoding.ASCII.GetString(buf, 0, len).Split(new string[] { "\r\n" }, StringSplitOptions.None);
            string[] first = lines[0].Split(' ');
            if (first.Length < 3) return null;

            Request r = new Request();
            r.Method = first[0];
            string target = first[1];
            int q = target.IndexOf('?');
            r.Path = q < 0 ? target : target.Substring(0, q);
            r.Query = q < 0 ? "" : target.Substring(q + 1);
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0) r.Headers[lines[i].Substring(0, colon).Trim()] = lines[i].Substring(colon + 1).Trim();
            }

            // A body only for the few POSTs (tags, notes, pins): small JSON.
            string lenText;
            int bodyLen;
            if (r.Headers.TryGetValue("Content-Length", out lenText) && int.TryParse(lenText, out bodyLen) && bodyLen > 0)
            {
                if (bodyLen > 65536) return null;
                r.Body = new byte[bodyLen];
                int got = 0;
                while (got < bodyLen)
                {
                    int n = s.Read(r.Body, got, bodyLen - got);
                    if (n <= 0) return null;
                    got += n;
                }
            }
            return r;
        }

        /// <summary>Answer one request; false when the connection must be closed
        /// after.</summary>
        static bool Handle(Stream s, Request r)
        {
            bool write = r.Method == "POST" && IsWriteRoute(r.Path);
            if (r.Method != "GET" && r.Method != "HEAD" && !write)
            {
                Text(s, r, 405, "Read-only");
                return false;
            }

            // The page and its pieces carry no data and need no token: the token arrives in
            // the fragment of the address, which only the page itself can read.
            if (r.Path == "/" || r.Path == "/index.html") return Asset(s, r, "index.html", "text/html; charset=utf-8");
            if (r.Path == "/manifest.webmanifest") return Asset(s, r, "manifest.webmanifest", "application/manifest+json");
            if (r.Path == "/icon.png") return Asset(s, r, "icon.png", "image/png");

            if (r.Path == "/ping")
                return Body(s, r, 200, "OK", "text/plain", Encoding.ASCII.GetBytes("ok"), "Cache-Control: no-store\r\n");

            if (!r.Path.StartsWith("/api/", StringComparison.Ordinal)) { Text(s, r, 404, "Not found"); return true; }

            if (!Authorized(r, write)) { Text(s, r, 401, "Pair again: scan the QR code in Alive's settings"); return true; }

            if (write) return HandleWrite(s, r);
            if (TryFeature(s, r)) return true;

            if (r.Path == "/api/projects") return Json(s, r, ProjectsJson());

            const string rendersPrefix = "/api/renders/";
            if (r.Path.StartsWith(rendersPrefix, StringComparison.Ordinal))
            {
                string json = RendersJson(r.Path.Substring(rendersPrefix.Length));
                if (json == null) { Text(s, r, 404, "No such project — reload the list"); return true; }
                return Json(s, r, json);
            }

            const string audioPrefix = "/api/audio/";
            if (r.Path.StartsWith(audioPrefix, StringComparison.Ordinal))
            {
                string path;
                lock (_projects) _files.TryGetValue(r.Path.Substring(audioPrefix.Length), out path);
                if (path == null) { Text(s, r, 404, "No such file — reload the list"); return true; }

                // ?q=aac: the phone is on mobile data (or cannot play the original) and wants
                // the light copy. If Windows cannot make one, the original goes out instead.
                // ?dl=1: the same file as an attachment — "save to the phone" rather than play.
                string name = QueryValue(r.Query, "dl") == "1" ? Path.GetFileNameWithoutExtension(path) : null;
                if (QueryValue(r.Query, "q") == "aac" && Transcoder.Worth(path))
                {
                    string light = Transcoder.Get(path);
                    if (light != null) return Audio(s, r, light, name == null ? null : name + ".m4a");
                }
                return Audio(s, r, path, name == null ? null : name + Path.GetExtension(path));
            }

            Text(s, r, 404, "Not found");
            return true;
        }

        static bool Authorized(Request r, bool write)
        {
            string given;
            // A write takes the token from the header only: a page elsewhere cannot set one on
            // a cross-site request, so it cannot make the phone's browser write for it.
            if (!r.Headers.TryGetValue("X-Alive-Token", out given) && !write)
                given = QueryValue(r.Query, "t");
            string token;
            lock (Gate) token = _token;
            if (string.IsNullOrEmpty(given) || token.Length == 0 || given.Length != token.Length) return false;
            int diff = 0;
            for (int i = 0; i < token.Length; i++) diff |= given[i] ^ token[i];
            return diff == 0;
        }

        static string QueryValue(string query, string key)
        {
            foreach (string part in query.Split('&'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0 && part.Substring(0, eq) == key) return Uri.UnescapeDataString(part.Substring(eq + 1));
            }
            return null;
        }

        // ------------------------------------------------------------------ data

        /// <summary>An id that stays the same between scans for the same path.</summary>
        static string Id(string path)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes((path ?? "").ToLowerInvariant()));
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 9; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        sealed class Row
        {
            public SetEntry Set;
            public string Id = "";
            public int Versions;
            public List<string> Tags = new List<string>();
            public string Note = "";
            public bool Pinned;
            public bool HasRenders;
            public DateTime RenderTime;
        }

        // ------------------------------------------------------------------ renders present

        // Project folder -> whether it has anything to listen to, the newest render's time, and
        // when that was looked at.
        sealed class RenderInfo
        {
            public bool Any;
            public DateTime Latest;
            public DateTime Looked;
        }

        static readonly Dictionary<string, RenderInfo> _renderInfo =
            new Dictionary<string, RenderInfo>(StringComparer.OrdinalIgnoreCase);
        static int _refreshing;

        /// <summary>
        /// Whether a project has renders, and when the newest was made — for "With renders" and
        /// for sorting by render date. SetEntry.HasRenders cannot be used: it is filled by a
        /// scan and never cached, so a catalog read back from index.cache (the background
        /// process's only kind) says "none" everywhere, and it knows no dates anyway. So the
        /// folders are looked at here: all at once the first time, then again in the
        /// background every ten minutes. A render opened from the phone refreshes its project
        /// on the spot (see RendersJson).
        /// </summary>
        static void FillRenders(List<Row> rows, List<SetEntry> live)
        {
            List<Row> missing = new List<Row>(), stale = new List<Row>();
            DateTime now = DateTime.UtcNow;
            lock (_renderInfo)
            {
                foreach (Row row in rows)
                {
                    RenderInfo known;
                    if (!_renderInfo.TryGetValue(row.Set.Directory ?? "", out known)) { missing.Add(row); continue; }
                    row.HasRenders = known.Any;
                    row.RenderTime = known.Latest;
                    if (now - known.Looked > TimeSpan.FromMinutes(10)) stale.Add(row);
                }
            }

            Look(missing);
            lock (_renderInfo)
                foreach (Row row in missing)
                {
                    RenderInfo known = _renderInfo[row.Set.Directory ?? ""];
                    row.HasRenders = known.Any;
                    row.RenderTime = known.Latest;
                }

            if (stale.Count > 0 && Interlocked.CompareExchange(ref _refreshing, 1, 0) == 0)
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { Look(stale); } finally { Interlocked.Exchange(ref _refreshing, 0); }
                });
        }

        static void Remember(SetEntry set, List<RenderFile> files)
        {
            RenderInfo info = new RenderInfo();
            info.Any = files.Count > 0;
            foreach (RenderFile f in files) if (f.Modified > info.Latest) info.Latest = f.Modified;
            info.Looked = DateTime.UtcNow;
            lock (_renderInfo) _renderInfo[set.Directory ?? ""] = info;
        }

        static void Look(List<Row> rows)
        {
            if (rows.Count == 0) return;
            System.Threading.Tasks.ParallelOptions po = new System.Threading.Tasks.ParallelOptions();
            po.MaxDegreeOfParallelism = 8;
            System.Threading.Tasks.Parallel.ForEach(rows, po, delegate (Row row)
            {
                List<RenderFile> files;
                try { files = RenderScan.Find(row.Set); } catch { files = new List<RenderFile>(); }
                Remember(row.Set, files);
            });
        }

        /// <summary>
        /// One row per folder, the newest set standing for it — what the catalog shows with
        /// "group by folder" on. Backups are left out: the phone is for listening, not for
        /// digging through Live's autosaves.
        /// </summary>
        static string ProjectsJson()
        {
            List<SetEntry> sets = _sets != null ? _sets() : new List<SetEntry>();
            List<SetEntry> live = new List<SetEntry>();
            foreach (SetEntry s in sets) if (!s.IsBackup) live.Add(s);

            Dictionary<string, Row> byDir = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
            List<Row> rows = new List<Row>();
            foreach (SetEntry s in live)
            {
                string dir = s.Directory ?? "";
                Row row;
                if (!byDir.TryGetValue(dir, out row))
                {
                    row = new Row();
                    row.Set = s;
                    row.Id = Id(dir);
                    byDir[dir] = row;
                    rows.Add(row);
                }
                else if (s.Modified > row.Set.Modified) row.Set = s;
                row.Versions++;
            }

            // Tags, notes and pins belong to the window's thread.
            OnUi(delegate
            {
                foreach (Row row in rows)
                {
                    row.Tags = ProjectMeta.TagsOf(row.Set.ProjectDir);
                    row.Note = ProjectMeta.NoteOf(row.Set.ProjectDir);
                    foreach (SetEntry s in live)
                        if (string.Equals(s.Directory, row.Set.Directory, StringComparison.OrdinalIgnoreCase) &&
                            HomeStore.IsPinned(s.Path)) { row.Pinned = true; break; }
                }
            });

            rows.Sort(delegate (Row a, Row b) { return b.Set.Modified.CompareTo(a.Set.Modified); });
            FillRenders(rows, live);

            lock (_projects)
            {
                _projects.Clear();
                foreach (Row row in rows) _projects[row.Id] = row.Set;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("{\"machine\":").Append(Str(Environment.MachineName));
            sb.Append(",\"version\":").Append(Str(Application.ProductVersion));
            sb.Append(",\"projects\":[");
            for (int i = 0; i < rows.Count; i++)
            {
                Row row = rows[i];
                SetEntry s = row.Set;
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(Str(row.Id));
                sb.Append(",\"name\":").Append(Str(ProjectTitle(s)));
                sb.Append(",\"set\":").Append(Str(s.Name));
                sb.Append(",\"place\":").Append(Str(s.Place));
                sb.Append(",\"modified\":").Append(Time(s.Modified));
                sb.Append(",\"tempo\":").Append(s.Tempo > 0 ? s.Tempo.ToString("0.##", CultureInfo.InvariantCulture) : "null");
                sb.Append(",\"key\":").Append(Str(s.Key));
                sb.Append(",\"live\":").Append(Str(s.ShortVersion));
                sb.Append(",\"versions\":").Append(row.Versions);
                sb.Append(",\"hasRenders\":").Append(row.HasRenders ? "true" : "false");
                sb.Append(",\"renderTime\":").Append(row.HasRenders ? Time(row.RenderTime) : "null");
                sb.Append(",\"created\":").Append(Time(s.Created));
                sb.Append(",\"tracks\":").Append(s.Tracks);
                sb.Append(",\"pinned\":").Append(row.Pinned ? "true" : "false");
                sb.Append(",\"tags\":[");
                for (int t = 0; t < row.Tags.Count; t++) { if (t > 0) sb.Append(','); sb.Append(Str(row.Tags[t])); }
                sb.Append("],\"note\":").Append(Str(row.Note));
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        static string ProjectTitle(SetEntry s)
        {
            string dir = Path.GetFileName(s.ProjectDir ?? "");
            if (dir.EndsWith(" Project", StringComparison.OrdinalIgnoreCase)) dir = dir.Substring(0, dir.Length - 8);
            return dir.Length > 0 ? dir : s.Name;
        }

        static string RendersJson(string projectId)
        {
            SetEntry set;
            lock (_projects) _projects.TryGetValue(projectId, out set);
            if (set == null)
            {
                // The ids are handed out by the list; after a restart of the server (a new
                // token, a new port) the phone may still hold one from before.
                ProjectsJson();
                lock (_projects) _projects.TryGetValue(projectId, out set);
            }
            if (set == null) return null;

            List<RenderFile> files = RenderScan.Find(set);
            Remember(set, files);
            StringBuilder sb = new StringBuilder("{\"renders\":[");
            lock (_projects)
            {
                for (int i = 0; i < files.Count; i++)
                {
                    RenderFile f = files[i];
                    string id = Id(f.Path);
                    _files[id] = f.Path;
                    if (i > 0) sb.Append(',');
                    sb.Append("{\"id\":").Append(Str(id));
                    sb.Append(",\"name\":").Append(Str(f.Name));
                    sb.Append(",\"folder\":").Append(Str(f.Folder));
                    sb.Append(",\"ext\":").Append(Str(f.Ext.ToLowerInvariant()));
                    sb.Append(",\"size\":").Append(f.Size.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"modified\":").Append(Time(f.Modified));
                    sb.Append(",\"pinned\":").Append(f.Pinned ? "true" : "false");
                    sb.Append('}');
                }
            }
            sb.Append("]}");
            return sb.ToString();
        }

        static void OnUi(MethodInvoker work)
        {
            Action<MethodInvoker> on = _onUi;
            if (on == null) work(); else on(work);
        }

        static string Time(DateTime t)
        {
            if (t == DateTime.MinValue) return "null";
            DateTime u = t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : t;
            return ((long)(u - new DateTime(1970, 1, 1)).TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
        }

        static string Str(string s)
        {
            if (s == null) return "\"\"";
            StringBuilder sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c == (char)0x2028 || c == (char)0x2029) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        // ------------------------------------------------------------------ responses

        static readonly Dictionary<string, string> AudioTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { ".wav", "audio/wav" }, { ".mp3", "audio/mpeg" }, { ".aif", "audio/aiff" }, { ".aiff", "audio/aiff" },
            { ".flac", "audio/flac" }, { ".m4a", "audio/mp4" }, { ".ogg", "audio/ogg" }, { ".wma", "audio/x-ms-wma" },
        };

        static bool Audio(Stream s, Request r, string path, string downloadAs)
        {
            FileStream f;
            // FileShare.ReadWrite | Delete: Live may be writing a render with the same name
            // right now, and the phone must never be the reason that fails.
            try { f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536); }
            catch { Text(s, r, 404, "The file is gone"); return true; }

            using (f)
            {
                long total = f.Length;
                long from = 0, to = total - 1;
                bool partial = false;

                string range;
                if (r.Headers.TryGetValue("Range", out range) && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                {
                    string spec = range.Substring(6).Split(',')[0].Trim();
                    int dash = spec.IndexOf('-');
                    long a, b;
                    if (dash == 0 && long.TryParse(spec.Substring(1), out b))
                    { from = Math.Max(0, total - b); partial = true; }               // the last b bytes
                    else if (dash > 0 && long.TryParse(spec.Substring(0, dash), out a))
                    {
                        from = a;
                        if (dash + 1 < spec.Length && long.TryParse(spec.Substring(dash + 1), out b)) to = Math.Min(b, total - 1);
                        partial = true;
                    }
                    if (partial && (from >= total || from > to))
                    {
                        Head(s, 416, "Range Not Satisfiable", "text/plain", 0,
                             "Content-Range: bytes */" + total + "\r\n");
                        return true;
                    }
                }

                string type;
                if (!AudioTypes.TryGetValue(Path.GetExtension(path), out type)) type = "application/octet-stream";
                long len = to - from + 1;
                string extra = "Accept-Ranges: bytes\r\nCache-Control: no-store\r\n";
                if (downloadAs != null)
                {
                    // An ASCII fallback for old browsers, the real name in RFC 5987 form.
                    string ascii = System.Text.RegularExpressions.Regex.Replace(downloadAs, "[^A-Za-z0-9 ._()-]", "_");
                    extra += "Content-Disposition: attachment; filename=\"" + ascii + "\"; filename*=UTF-8''"
                           + Uri.EscapeDataString(downloadAs) + "\r\n";
                }
                if (partial) extra += "Content-Range: bytes " + from + "-" + to + "/" + total + "\r\n";
                Head(s, partial ? 206 : 200, partial ? "Partial Content" : "OK", type, len, extra);
                if (r.Method == "HEAD") return true;

                f.Seek(from, SeekOrigin.Begin);
                byte[] buf = new byte[65536];
                while (len > 0)
                {
                    int n = f.Read(buf, 0, (int)Math.Min(buf.Length, len));
                    if (n <= 0) return false;        // the file got shorter under us
                    s.Write(buf, 0, n);
                    len -= n;
                }
                return true;
            }
        }

        static bool Asset(Stream s, Request r, string name, string type)
        {
            byte[] body = null;
            try
            {
                using (Stream res = Assembly.GetExecutingAssembly().GetManifestResourceStream("Alive.Mobile." + name))
                    if (res != null)
                        using (MemoryStream ms = new MemoryStream()) { res.CopyTo(ms); body = ms.ToArray(); }
            }
            catch { }
            if (body == null) { Text(s, r, 404, "This build has no phone page"); return true; }
            // Nobody may show the page in a frame.
            string frame = "Content-Security-Policy: frame-ancestors 'self'\r\n";
            return Body(s, r, 200, "OK", type, body, "Cache-Control: no-cache\r\n" + frame);
        }

        static bool Json(Stream s, Request r, string json)
        {
            return Body(s, r, 200, "OK", "application/json; charset=utf-8",
                        new UTF8Encoding(false).GetBytes(json), "Cache-Control: no-store\r\n");
        }

        static void Text(Stream s, Request r, int code, string text)
        {
            string reason = code == 400 ? "Bad Request" : code == 410 ? "Gone" : code == 401 ? "Unauthorized" : code == 403 ? "Forbidden"
                          : code == 404 ? "Not Found" : code == 405 ? "Method Not Allowed" : "Error";
            Body(s, r, code, reason, "text/plain; charset=utf-8", new UTF8Encoding(false).GetBytes(text),
                 code == 405 ? "Allow: GET, HEAD\r\n" : "");
        }

        static bool Body(Stream s, Request r, int code, string reason, string type, byte[] body, string extra)
        {
            Head(s, code, reason, type, body.Length, extra);
            if (r.Method != "HEAD") s.Write(body, 0, body.Length);
            return true;
        }

        static void Head(Stream s, int code, string reason, string type, long length, string extra)
        {
            string h = "HTTP/1.1 " + code + " " + reason + "\r\n"
                     + "Content-Type: " + type + "\r\n"
                     + "Content-Length: " + length.ToString(CultureInfo.InvariantCulture) + "\r\n"
                     + "X-Content-Type-Options: nosniff\r\n"
                     + "Referrer-Policy: no-referrer\r\n"
                     + extra
                     + "\r\n";
            byte[] b = Encoding.ASCII.GetBytes(h);
            s.Write(b, 0, b.Length);
        }
    }
}
