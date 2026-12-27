using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AbletonManager
{
    public interface IAnimatable
    {
        /// <summary>One frame. How long it lasted is in AnimEngine.Seconds — a step of a fixed
        /// size would run at a different speed on every monitor, so use AnimEngine.Ease and
        /// AnimEngine.Frames. Returns false when there is nothing left to animate.</summary>
        bool OnAnimTick();
    }

    /// <summary>
    /// Every animation of the interface, one step per refresh of the monitor.
    ///
    /// It used to be a 16 ms WinForms timer, that is 64 frames a second at best whatever the
    /// monitor, and scrolling had a loop of its own that never looked at the refresh at all: on
    /// a fast monitor some refreshes got two steps and some none. Now both go by FrameClock.
    /// </summary>
    public static class AnimEngine
    {
        /// <summary>The frame the speeds were tuned on: Ease(0.35f) is "35% of the remainder
        /// per 16 ms", however long the real frame is.</summary>
        const float RefSeconds = 0.016f;

        static readonly List<IAnimatable> _active = new List<IAnimatable>();
        static readonly List<Control> _dirty = new List<Control>();
        static readonly Stopwatch _sw = new Stopwatch();
        static bool _running;

        /// <summary>The length of the current frame.</summary>
        public static float Seconds = RefSeconds;

        /// <summary>The current frame in 16 ms frames — for steps of a constant speed.</summary>
        public static float Frames { get { return Seconds / RefSeconds; } }

        /// <summary>The fraction of the remainder to cover in the current frame, given the
        /// fraction for a 16 ms one.</summary>
        public static float Ease(float perFrame)
        {
            return 1f - (float)Math.Pow(1f - perFrame, Frames);
        }

        public static void Register(IAnimatable anim)
        {
            if (anim == null) return;
            if (!_active.Contains(anim)) _active.Add(anim);
            if (_running) return;
            _running = true;
            _sw.Restart();
            FrameClock.Start(Tick);
        }

        static void Tick()
        {
            // After a hang the animation goes on from where it was rather than jumping.
            Seconds = Math.Max(0.0005f, Math.Min(0.05f, (float)_sw.Elapsed.TotalSeconds));
            _sw.Restart();

            _dirty.Clear();
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                IAnimatable a = _active[i];
                bool more;
                try { more = a.OnAnimTick(); }
                catch { more = false; }
                if (!more) _active.Remove(a);

                FrameAnim part = a as FrameAnim;
                Control c = part != null ? part.Owner : a as Control;
                if (c != null && !_dirty.Contains(c)) _dirty.Add(c);
            }

            // Painted here and not whenever WM_PAINT gets its turn: that message comes after
            // everything else in the queue, and the frame would miss its refresh. After all the
            // steps, so a list that scrolls, lights a row and fades its bar is painted once.
            Control seen = null;
            foreach (Control c in _dirty)
            {
                if (c.IsDisposed || !c.IsHandleCreated || !c.Visible) continue;
                c.Update();
                seen = c;
            }

            if (_active.Count == 0)
            {
                _running = false;
                FrameClock.Stop();
            }
            else if (seen != null) FrameClock.Follow(seen);
        }
    }

    /// <summary>An animation that is a part of a control rather than the control itself: its
    /// scrolling, its scrollbar, the appearance of a window.</summary>
    public sealed class FrameAnim : IAnimatable
    {
        readonly Func<bool> _step;

        /// <summary>The control the step repaints.</summary>
        public readonly Control Owner;

        public FrameAnim(Control owner, Func<bool> step) { Owner = owner; _step = step; }
        public bool OnAnimTick() { return _step(); }
        public void Start() { AnimEngine.Register(this); }
    }

    /// <summary>
    /// Calls back on the UI thread once per refresh of the monitor the window is on.
    ///
    /// A thread of its own waits for the vertical blank and posts a message; the next wait
    /// begins only after the frame is finished, so frames never pile up and the mouse and the
    /// keyboard always get their turn in between. While nothing is animated the thread sleeps.
    /// </summary>
    static class FrameClock
    {
        const int WM_FRAME = 0x8000 + 0x51;     // WM_APP + n

        [StructLayout(LayoutKind.Sequential)]
        struct OpenAdapter { public IntPtr Hdc; public uint Adapter; public uint LuidLow; public int LuidHigh; public uint Source; }
        [StructLayout(LayoutKind.Sequential)]
        struct WaitBlank { public uint Adapter; public uint Device; public uint Source; }
        [StructLayout(LayoutKind.Sequential)]
        struct CloseAdapter { public uint Adapter; }

        [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromHdc(ref OpenAdapter a);
        [DllImport("gdi32.dll")] static extern int D3DKMTWaitForVerticalBlankEvent(ref WaitBlank w);
        [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref CloseAdapter c);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateDCW(string driver, string device, string output, IntPtr mode);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        sealed class Pump : NativeWindow
        {
            public Pump()
            {
                CreateParams p = new CreateParams();
                p.Parent = new IntPtr(-3);      // HWND_MESSAGE: only messages, never on screen
                CreateHandle(p);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg != WM_FRAME) { base.WndProc(ref m); return; }
                try { if (_on && _frame != null) _frame(); }
                finally { _done.Set(); }
            }
        }

        static Pump _pump;
        static IntPtr _hwnd;
        static Action _frame;
        static volatile bool _on;
        static volatile string _monitor;
        static int _followed;
        static readonly AutoResetEvent _wake = new AutoResetEvent(false);
        static readonly AutoResetEvent _done = new AutoResetEvent(false);

        /// <summary>The bench's stand-in for the monitor: blocks until the next refresh. null in
        /// the program itself.</summary>
        internal static Action TestWait;

        public static void Start(Action frame)
        {
            _frame = frame;
            if (_pump == null)
            {
                _pump = new Pump();
                _hwnd = _pump.Handle;
                Thread t = new Thread(Loop);
                t.IsBackground = true;
                t.Name = "Frame clock";
                t.Priority = ThreadPriority.AboveNormal;
                t.Start();
            }
            _on = true;
            _wake.Set();
        }

        public static void Stop() { _on = false; }

        /// <summary>Go by the monitor this control is on — with two monitors the refresh rates
        /// may differ. Looked up twice a second at most: windows do not change monitors every
        /// frame.</summary>
        public static void Follow(Control c)
        {
            int now = Environment.TickCount;
            if (_monitor != null && now - _followed < 500) return;
            _followed = now;
            try { _monitor = Screen.FromControl(c).DeviceName; }
            catch { }
        }

        static void Loop()
        {
            Stopwatch since = Stopwatch.StartNew();
            while (true)
            {
                if (!_on) { _wake.WaitOne(); continue; }

                WaitRefresh();
                // A wait that returns at once (the monitor is asleep, the driver is restarting)
                // must not turn into a busy loop.
                if (since.Elapsed.TotalMilliseconds < 1.5) Thread.Sleep(5);
                since.Restart();

                if (!_on) continue;
                if (!PostMessage(_hwnd, WM_FRAME, IntPtr.Zero, IntPtr.Zero)) { Thread.Sleep(16); continue; }
                _done.WaitOne(1000);
            }
        }

        // ------------------------------------------------ the thread's own state

        static string _openName;
        static bool _open;
        static WaitBlank _blank;
        static int _retryAt;

        static void WaitRefresh()
        {
            Action test = TestWait;
            if (test != null) { test(); return; }

            try
            {
                string want = _monitor;
                if (want != null && want != _openName) { Close(); _openName = want; _retryAt = Environment.TickCount; }
                if (!_open && _openName != null && Environment.TickCount - _retryAt >= 0) Open();
                if (_open)
                {
                    if (D3DKMTWaitForVerticalBlankEvent(ref _blank) == 0) return;
                    Close();
                    _retryAt = Environment.TickCount + 1000;
                }
                // Not this monitor's own refresh but the desktop's — a remote session, say.
                if (DwmFlush() == 0) return;
            }
            catch { }
            Thread.Sleep(8);
        }

        static void Open()
        {
            _retryAt = Environment.TickCount + 1000;
            IntPtr dc = CreateDCW(null, _openName, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return;
            try
            {
                OpenAdapter a = new OpenAdapter();
                a.Hdc = dc;
                if (D3DKMTOpenAdapterFromHdc(ref a) != 0) return;
                _blank = new WaitBlank();
                _blank.Adapter = a.Adapter;
                _blank.Source = a.Source;
                _open = true;
            }
            finally { DeleteDC(dc); }
        }

        static void Close()
        {
            if (!_open) return;
            _open = false;
            CloseAdapter c = new CloseAdapter();
            c.Adapter = _blank.Adapter;
            D3DKMTCloseAdapter(ref c);
        }
    }
}
