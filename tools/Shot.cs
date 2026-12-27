using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace AliveTools
{
    /// <summary>
    /// Starts the program, waits for it to finish reading the plugin database and parsing a
    /// set, and captures its window to a PNG. It exists for exactly one reason: so a window can
    /// be looked at without sitting at the machine. A built exe that "compiles without errors"
    /// still says nothing about what got drawn.
    ///
    /// Build: see tools\build-rescue-test.cmd.
    /// </summary>
    internal static class Shot
    {
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] static extern bool MoveWindow(IntPtr hWnd, int x, int y, int w, int h, bool repaint);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        // Clicking an element of a window without a real mouse: the control under the point is
        // found, and the messages go straight to it. Touching SetCursorPos is not an option —
        // the cursor belongs to somebody else, and the click would land on whichever window is
        // on top rather than the one being checked. WindowFromPoint had the same flaw: it
        // answers with the window on top of the screen, and after a long --wait that was another
        // program's — the clicks went to it. So the control is looked up among the program's
        // own windows only: its popups first (see PopupAt), then the children of the window.
        [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr parent, POINT p, uint flags);
        [DllImport("user32.dll")] static extern int MapWindowPoints(IntPtr from, IntPtr to, ref POINT p, int count);
        const uint CWP_SKIPINVISIBLE = 0x1, CWP_SKIPTRANSPARENT = 0x4;
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hWnd, ref POINT p);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hWnd, ref POINT p);
        [DllImport("user32.dll")] static extern IntPtr PostMessage(IntPtr hWnd, uint msg, IntPtr wp, IntPtr lp);

        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);

        /// <summary>The main window as of now: a change of theme or scale puts another one in
        /// its place.</summary>
        static IntPtr MainOf(Process p, IntPtr was)
        {
            for (int i = 0; i < 20 && !IsWindow(was); i++)
            {
                p.Refresh();
                if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle;
                Thread.Sleep(100);
            }
            return was;
        }

        delegate bool EnumProc(IntPtr hWnd, IntPtr param);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr param);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }

        const uint WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_MOUSEMOVE = 0x0200;
        const uint WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205;
        const uint WM_LBUTTONDBLCLK = 0x0203;

        /// <summary>
        /// The window draws itself into the given context. Capturing through CopyFromScreen
        /// will not do: Windows does not let a background process bring someone else's window
        /// to the front, and whatever was on top ends up in the frame instead. Flag 2 is
        /// PW_RENDERFULLCONTENT; without it windows with hardware composition come out blank.
        /// </summary>
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        /// <summary>
        /// A modal dialog is a separate top-level window and does not land in the parent's
        /// frame. We recognise it by the same sign a person sees it by: while the dialog is
        /// open, the owner window is disabled and the dialog itself is enabled.
        /// </summary>
        static IntPtr ModalOf(Process p, IntPtr owner)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr param)
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid != (uint)p.Id) return true;
                if (h == owner || !IsWindowVisible(h) || !IsWindowEnabled(h)) return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>A click at a point in the window's client coordinates.</summary>
        static void Click(IntPtr window, int x, int y) { Click(window, x, y, Kind.Left); }

        /// <summary>
        /// Double: the four messages Windows really sends for a quick double tap — DOWN, UP,
        /// DBLCLK, UP. The second press arrives as its own message, not as a second DOWN, and
        /// a control that miscounts it can only be caught by sending the genuine sequence.
        /// </summary>
        enum Kind { Left, Right, Double, Text, Drag, Hover, Key }

        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] state);
        [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
        const uint WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101;

        [StructLayout(LayoutKind.Sequential)]
        struct GUIINFO
        {
            public int Size, Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public RECT CaretRect;
        }
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint tid, ref GUIINFO info);

        /// <summary>
        /// A key, with modifiers — "Ctrl+K", "Down", "F1". The modifiers are put into the
        /// program's own key state (its input queue is shared for the moment), not into the
        /// real keyboard: whoever sits at the machine notices nothing.
        /// </summary>
        static void PressKey(IntPtr window, string chord)
        {
            uint pid, tid = GetWindowThreadProcessId(window, out pid), me = GetCurrentThreadId();
            string[] parts = chord.Split('+');
            byte vk = (byte)(ConsoleKey)Enum.Parse(typeof(ConsoleKey), parts[parts.Length - 1], true);

            GUIINFO gi = new GUIINFO();
            gi.Size = Marshal.SizeOf(typeof(GUIINFO));
            IntPtr target = GetGUIThreadInfo(tid, ref gi) && gi.Focus != IntPtr.Zero ? gi.Focus : window;

            AttachThreadInput(me, tid, true);
            byte[] old = new byte[256], now;
            GetKeyboardState(old);
            now = (byte[])old.Clone();
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string m = parts[i].ToLowerInvariant();
                now[m == "ctrl" ? 0x11 : m == "shift" ? 0x10 : 0x12] = 0x80;
            }
            SetKeyboardState(now);
            IntPtr down = (IntPtr)(1 | (int)(MapVirtualKey(vk, 0) << 16));
            PostMessage(target, WM_KEYDOWN, (IntPtr)vk, down);
            Thread.Sleep(150);
            PostMessage(target, WM_KEYUP, (IntPtr)vk, down);
            Thread.Sleep(50);
            SetKeyboardState(old);
            AttachThreadInput(me, tid, false);
            Console.WriteLine("pressed " + chord + " -> hwnd " + target.ToInt64());
        }

        /// <summary>Every other visible window of the program over the main one's picture — a
        /// menu, a tooltip — where it stands on the screen, the topmost last.</summary>
        static void DrawPopups(IntPtr main, Graphics g, RECT at)
        {
            uint pid;
            GetWindowThreadProcessId(main, out pid);
            List<IntPtr> found = new List<IntPtr>();
            EnumWindows(delegate(IntPtr h, IntPtr param)
            {
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p == pid && h != main && IsWindowVisible(h)) found.Insert(0, h);
                return true;
            }, IntPtr.Zero);
            foreach (IntPtr h in found)
            {
                RECT r;
                if (!GetWindowRect(h, out r) || r.Right <= r.Left || r.Bottom <= r.Top) continue;
                using (Bitmap b = new Bitmap(r.Right - r.Left, r.Bottom - r.Top))
                {
                    using (Graphics bg = Graphics.FromImage(b))
                    {
                        IntPtr hdc = bg.GetHdc();
                        try { PrintWindow(h, hdc, 2); }
                        finally { bg.ReleaseHdc(hdc); }
                    }
                    g.DrawImage(b, r.Left - at.Left, r.Top - at.Top);
                }
            }
        }

        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder name, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wp, string lp);
        const uint WM_SETTEXT = 0x000C, GW_ENABLEDPOPUP = 6;

        [DllImport("user32.dll")]
        static extern IntPtr GetWindow(IntPtr h, uint what);

        /// <summary>
        /// Type into the window's text field without a keyboard: the first EDIT child gets the
        /// text by WM_SETTEXT, which a WinForms TextBox answers with TextChanged — the search in
        /// the catalog rebuilds exactly as it does under typing.
        /// </summary>
        static void SetText(IntPtr window, string text)
        {
            IntPtr edit = IntPtr.Zero;
            EnumChildWindows(window, delegate(IntPtr h, IntPtr param)
            {
                System.Text.StringBuilder name = new System.Text.StringBuilder(256);
                GetClassName(h, name, name.Capacity);
                if (name.ToString().IndexOf("EDIT", StringComparison.OrdinalIgnoreCase) < 0) return true;
                edit = h;
                return false;
            }, IntPtr.Zero);
            if (edit == IntPtr.Zero) { Console.WriteLine("no text field to type into"); return; }
            SendMessage(edit, WM_SETTEXT, IntPtr.Zero, text);
            Console.WriteLine("typed \"" + text + "\"");
        }

        /// <summary>
        /// The program's own other window under a screen point — a dropped menu, say — the one
        /// on top if there are several: EnumWindows goes from the top of the z-order down. Asked
        /// of the program's windows only: WindowFromPoint answers with whatever lies on top of
        /// the screen there, and with the program in the background that is somebody else's.
        /// </summary>
        static IntPtr PopupAt(IntPtr main, POINT screen)
        {
            uint pid;
            GetWindowThreadProcessId(main, out pid);
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr param)
            {
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p != pid || h == main || !IsWindowVisible(h)) return true;
                RECT r;
                GetWindowRect(h, out r);
                if (screen.X < r.Left || screen.X >= r.Right || screen.Y < r.Top || screen.Y >= r.Bottom) return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>The control under a point of the window's client area, and that point in
        /// the control's own coordinates: the program's popup there (its menu, say), or else the
        /// deepest visible child of the window. Another program's window is never the
        /// answer.</summary>
        static IntPtr TargetAt(IntPtr window, int x, int y, out POINT local)
        {
            POINT screen = new POINT(x, y);
            ClientToScreen(window, ref screen);
            IntPtr popup = PopupAt(window, screen);
            // A popup may be a dialog, and it has controls of its own.
            IntPtr cur = popup != IntPtr.Zero ? popup : window;
            local = screen;
            ScreenToClient(cur, ref local);
            for (int depth = 0; depth < 16; depth++)
            {
                IntPtr child = ChildWindowFromPointEx(cur, local, CWP_SKIPINVISIBLE | CWP_SKIPTRANSPARENT);
                if (child == IntPtr.Zero || child == cur) break;
                MapWindowPoints(cur, child, ref local, 1);
                cur = child;
            }
            return cur;
        }

        static void Click(IntPtr window, int x, int y, Kind kind)
        {
            POINT local;
            IntPtr target = TargetAt(window, x, y, out local);
            IntPtr lp = (IntPtr)((local.Y << 16) | (local.X & 0xFFFF));

            // The pause between press and release is mandatory: WinForms counts a click as a
            // pair of messages spread out in time, while a down+up stuck together in one queue
            // is handled by some controls as "the mouse was jerked", with no Click.
            bool right = kind == Kind.Right;
            PostMessage(target, WM_MOUSEMOVE, IntPtr.Zero, lp);
            Thread.Sleep(60);
            PostMessage(target, right ? WM_RBUTTONDOWN : WM_LBUTTONDOWN, (IntPtr)(right ? 2 : 1), lp);
            Thread.Sleep(120);
            PostMessage(target, right ? WM_RBUTTONUP : WM_LBUTTONUP, IntPtr.Zero, lp);
            if (kind == Kind.Double)
            {
                Thread.Sleep(60);
                PostMessage(target, WM_LBUTTONDBLCLK, (IntPtr)1, lp);
                Thread.Sleep(60);
                PostMessage(target, WM_LBUTTONUP, IntPtr.Zero, lp);
            }

            Console.WriteLine(kind.ToString().ToLowerInvariant() + "-clicked " + x + "," + y + " -> hwnd " + target.ToInt64()
                            + (target == window ? " (the window itself, not a control)" : " (child control)"));
        }

        /// <summary>A drag with the left button: press at the start, a few moves on the way —
        /// all sent to the control under the start, as Windows does while the button is held —
        /// and release at the end. A column edge in a table is taken hold of like this.</summary>
        static void Drag(IntPtr window, Point from, Point to)
        {
            POINT start;
            IntPtr target = TargetAt(window, from.X, from.Y, out start);

            const int steps = 8;
            for (int i = 0; i <= steps + 1; i++)
            {
                int k = Math.Min(i, steps);
                POINT p = new POINT(from.X + (to.X - from.X) * k / steps, from.Y + (to.Y - from.Y) * k / steps);
                ClientToScreen(window, ref p);
                ScreenToClient(target, ref p);
                IntPtr lp = (IntPtr)((p.Y << 16) | (p.X & 0xFFFF));
                if (i == 0)
                {
                    PostMessage(target, WM_MOUSEMOVE, IntPtr.Zero, lp);
                    Thread.Sleep(60);
                    PostMessage(target, WM_LBUTTONDOWN, (IntPtr)1, lp);
                }
                else if (i <= steps) PostMessage(target, WM_MOUSEMOVE, (IntPtr)1, lp);
                else PostMessage(target, WM_LBUTTONUP, IntPtr.Zero, lp);
                Thread.Sleep(40);
            }
            Console.WriteLine("dragged " + from.X + "," + from.Y + " -> " + to.X + "," + to.Y + " in hwnd " + target.ToInt64());
        }

        static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                Console.WriteLine("usage: Shot.exe <exe> <out.png> [--wait S] [--size W,H] [--click X,Y] [--rclick X,Y] [--dbl X,Y] [--drag X1,Y1,X2,Y2] [--hover X,Y] [--key CHORD] [--settext TEXT] [--popups] [args...]");
                return 2;
            }

            try { SetProcessDPIAware(); } catch { }

            string exe = args[0];
            string png = args[1];
            string rest = "";
            List<Point> clicks = new List<Point>();
            List<Kind> kinds = new List<Kind>();
            List<string> texts = new List<string>();
            List<Point> ends = new List<Point>();       // where a drag lets go; empty for the rest
            Size size = Size.Empty;
            int settle = 6000;
            bool popups = false;

            for (int i = 2; i < args.Length; i++)
            {
                // --click X,Y — click a point in the window's client coordinates before
                // capturing
                if ((args[i] == "--click" || args[i] == "--rclick" || args[i] == "--dbl")
                    && i + 1 < args.Length)
                {
                    Kind kind = args[i] == "--rclick" ? Kind.Right
                              : args[i] == "--dbl" ? Kind.Double : Kind.Left;
                    string[] xy = args[++i].Split(',');
                    clicks.Add(new Point(int.Parse(xy[0]), int.Parse(xy[1])));
                    kinds.Add(kind);
                    texts.Add(null);
                    ends.Add(Point.Empty);
                    continue;
                }
                // --drag X1,Y1,X2,Y2 - hold the left button at one point and let go at another
                if (args[i] == "--drag" && i + 1 < args.Length)
                {
                    string[] q = args[++i].Split(',');
                    clicks.Add(new Point(int.Parse(q[0]), int.Parse(q[1])));
                    kinds.Add(Kind.Drag);
                    texts.Add(null);
                    ends.Add(new Point(int.Parse(q[2]), int.Parse(q[3])));
                    continue;
                }
                // --popups - draw the program's menus and tooltips over the window's picture
                if (args[i] == "--popups") { popups = true; continue; }
                // --hover X,Y - move the mouse there and leave it for a second
                if (args[i] == "--hover" && i + 1 < args.Length)
                {
                    string[] xy = args[++i].Split(',');
                    clicks.Add(new Point(int.Parse(xy[0]), int.Parse(xy[1])));
                    kinds.Add(Kind.Hover);
                    texts.Add(null);
                    ends.Add(Point.Empty);
                    continue;
                }
                // --key CHORD - press Ctrl+K, Down, F1...
                if (args[i] == "--key" && i + 1 < args.Length)
                {
                    clicks.Add(Point.Empty);
                    kinds.Add(Kind.Key);
                    texts.Add(args[++i]);
                    ends.Add(Point.Empty);
                    continue;
                }
                // --settext TEXT - put TEXT into the window's text field, in order with the clicks
                if (args[i] == "--settext" && i + 1 < args.Length)
                {
                    clicks.Add(Point.Empty);
                    kinds.Add(Kind.Text);
                    texts.Add(args[++i]);
                    ends.Add(Point.Empty);
                    continue;
                }
                // --size W,H - resize the window before capturing, in physical pixels. A
                // list draws as many rows as fit and clips the last one; the frame looks
                // right only at a height that lands in the gap between two rows.
                // --wait SECONDS - how long to let the program get itself together before
                // the shot. Six is enough to read a plugin database and a set; a full scan of
                // a real library, or anything that only happens after it, needs more.
                if (args[i] == "--wait" && i + 1 < args.Length)
                {
                    settle = (int)(double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture) * 1000);
                    continue;
                }
                if (args[i] == "--size" && i + 1 < args.Length)
                {
                    string[] wh = args[++i].Split(',');
                    size = new Size(int.Parse(wh[0]), int.Parse(wh[1]));
                    continue;
                }
                rest += "\"" + args[i] + "\" ";
            }

            ProcessStartInfo psi = new ProcessStartInfo(exe, rest.Trim());
            psi.UseShellExecute = false;
            Process p = Process.Start(psi);
            if (p == null) { Console.WriteLine("could not start"); return 1; }

            try
            {
                p.WaitForInputIdle(10000);

                IntPtr hwnd = IntPtr.Zero;
                for (int i = 0; i < 60 && hwnd == IntPtr.Zero; i++)
                {
                    Thread.Sleep(250);
                    p.Refresh();
                    hwnd = p.MainWindowHandle;
                }
                if (hwnd == IntPtr.Zero) { Console.WriteLine("no window"); return 1; }

                // The plugin database and the set are read in the background — a shot taken
                // before that would show empty panels and "reading...".
                Thread.Sleep(settle);

                ShowWindow(hwnd, 5);
                Thread.Sleep(800);

                if (!size.IsEmpty)
                {
                    RECT cur;
                    GetWindowRect(hwnd, out cur);
                    MoveWindow(hwnd, cur.Left, cur.Top, size.Width, size.Height, true);
                    Thread.Sleep(900);      // relayout, then the lists settle
                }

                for (int i = 0; i < clicks.Count; i++)
                {
                    hwnd = MainOf(p, hwnd);
                    IntPtr over = ModalOf(p, hwnd);
                    // Text goes into whatever the program has opened last: a window that is not
                    // modal (search everything) is not in the way of the main one's clicks.
                    if (kinds[i] == Kind.Text)
                        SetText(over != IntPtr.Zero ? over : GetWindow(hwnd, GW_ENABLEDPOPUP), texts[i]);
                    else if (kinds[i] == Kind.Key) PressKey(over != IntPtr.Zero ? over : hwnd, texts[i]);
                    else if (kinds[i] == Kind.Hover)
                    {
                        POINT at;
                        IntPtr t = TargetAt(hwnd, clicks[i].X, clicks[i].Y, out at);
                        PostMessage(t, WM_MOUSEMOVE, IntPtr.Zero, (IntPtr)((at.Y << 16) | (at.X & 0xFFFF)));
                        Thread.Sleep(300);
                    }
                    else if (kinds[i] == Kind.Drag) Drag(hwnd, clicks[i], ends[i]);
                    else Click(hwnd, clicks[i].X, clicks[i].Y, kinds[i]);
                    Thread.Sleep(900);      // the window gets time to rebuild the list
                }

                hwnd = MainOf(p, hwnd);
                if (clicks.Count > 0 && !popups)
                {
                    IntPtr modal = ModalOf(p, hwnd);
                    if (modal != IntPtr.Zero)
                    {
                        Console.WriteLine("modal dialog opened, capturing it instead");
                        hwnd = modal;
                    }
                }

                RECT r;
                if (!GetWindowRect(hwnd, out r)) { Console.WriteLine("no rect"); return 1; }
                int w = r.Right - r.Left, h = r.Bottom - r.Top;
                if (w <= 0 || h <= 0) { Console.WriteLine("empty rect"); return 1; }

                using (Bitmap bmp = new Bitmap(w, h))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        bool ok;
                        try { ok = PrintWindow(hwnd, hdc, 2); }
                        finally { g.ReleaseHdc(hdc); }
                        if (!ok) { Console.WriteLine("PrintWindow failed"); return 1; }
                        if (popups) DrawPopups(hwnd, g, r);
                    }
                    bmp.Save(png, ImageFormat.Png);
                }
                Console.WriteLine("saved " + png + "  " + w + "x" + h);
                return 0;
            }
            finally
            {
                try
                {
                    if (!p.HasExited) { p.CloseMainWindow(); if (!p.WaitForExit(4000)) p.Kill(); }
                }
                catch { }
            }
        }
    }
}
