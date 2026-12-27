using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// Dark text on glass. GDI writes its letters with zero alpha (measured: 001D2430 where
    /// GDI+ leaves FF1D1D20), and DWM adds such a pixel to what is behind the window: a light
    /// letter stays light, a dark one is gone. So on light glass the letters are drawn by GDI
    /// aside, black on white, and what comes out is used as the density of the colour, alpha
    /// and all. The shapes, widths and line breaks stay GDI's own, the ones everything has been
    /// measured by.
    /// </summary>
    public static class GlassText
    {
        /// <summary>Is it needed: on dark glass zero alpha does no harm, and without glass
        /// nobody reads it.</summary>
        public static bool Needed { get { return Glass.Enabled && !Theme.Dark; } }

        struct Key : IEquatable<Key>
        {
            public string Text;
            public Font Font;
            public int Color, W, H;
            public TextFormatFlags Flags;

            public bool Equals(Key o)
            {
                return Color == o.Color && W == o.W && H == o.H && Flags == o.Flags
                    && ReferenceEquals(Font, o.Font) && Text == o.Text;
            }
            public override bool Equals(object o) { return o is Key && Equals((Key)o); }
            public override int GetHashCode()
            {
                unchecked
                {
                    return ((((Text.GetHashCode() * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Font)) * 31
                             + Color) * 31 + W) * 31 + H) * 31 + (int)Flags;
                }
            }
        }

        sealed class Ink
        {
            public Bitmap Image;       // null — nothing but blanks
            public int X, Y;           // from the corner of the text's rectangle
            public LinkedListNode<Key> Used;
        }

        // A screenful is a few hundred pieces; the same ones come back every frame of a scroll.
        const int Keep = 1500;
        static readonly Dictionary<Key, Ink> _made = new Dictionary<Key, Ink>();
        static readonly LinkedList<Key> _order = new LinkedList<Key>();
        static int[] _line = new int[0];
        static readonly object _gate = new object();      // pictures are drawn on other threads too

        /// <summary>
        /// Where the letters are tried out: a DIB of our own, whose bits can be read where they
        /// lie. In a Bitmap every GetHdc copies the whole picture there and back — a
        /// millisecond a word, and a fast scroll brings hundreds. One per thread: a memory DC
        /// dies with the thread that made it.
        /// </summary>
        sealed class Paper
        {
            [StructLayout(LayoutKind.Sequential)]
            struct Header
            {
                public int Size, Width, Height;
                public short Planes, Bits;
                public int Compression, ImageSize, XPels, YPels, Used, Important, Color;
            }

            [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
            [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
            [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
            [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
            [DllImport("gdi32.dll")] static extern bool PatBlt(IntPtr dc, int x, int y, int w, int h, int op);
            [DllImport("gdi32.dll")] static extern bool GdiFlush();
            [DllImport("gdi32.dll")]
            static extern IntPtr CreateDIBSection(IntPtr dc, ref Header h, int usage, out IntPtr bits, IntPtr section, int offset);

            public readonly int Width, Height;
            readonly IntPtr _dc, _dib, _was, _bits;
            readonly Graphics _g;

            public Paper(int w, int h)
            {
                Width = w;
                Height = h;
                Header b = new Header();
                b.Size = 40;
                b.Width = w;
                b.Height = -h;            // the top line first
                b.Planes = 1;
                b.Bits = 32;
                _dc = CreateCompatibleDC(IntPtr.Zero);
                _dib = CreateDIBSection(_dc, ref b, 0, out _bits, IntPtr.Zero, 0);
                if (_dib == IntPtr.Zero) { DeleteDC(_dc); GC.SuppressFinalize(this); throw new OutOfMemoryException(); }
                _was = SelectObject(_dc, _dib);
                _g = Graphics.FromHdc(_dc);
                _g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            }

            ~Paper() { Free(); }

            public void Dispose()
            {
                _g.Dispose();
                Free();
                GC.SuppressFinalize(this);
            }

            void Free()
            {
                SelectObject(_dc, _was);
                DeleteDC(_dc);
                DeleteObject(_dib);
            }

            /// <summary>Black on white, in the left top w × h.</summary>
            public void Write(int w, int h, string text, Font font, Rectangle at, TextFormatFlags flags)
            {
                PatBlt(_dc, 0, 0, w, h, 0x00FF0062 /* WHITENESS */);
                TextRenderer.DrawText(_g, text, font, at, Color.Black, Color.White, flags);
                GdiFlush();
            }

            public void Read(int y, int[] into, int at, int w)
            {
                Marshal.Copy(new IntPtr(_bits.ToInt64() + (long)y * Width * 4), into, at, w);
            }
        }

        [ThreadStatic] static Paper _paper;

        public static void Draw(Graphics g, string text, Font font, Rectangle rect, Color color, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text) || rect.Width <= 0 || rect.Height <= 0 || color.A == 0) return;
            lock (_gate)
            {
                Key key = new Key { Text = text, Font = font, Color = color.ToArgb(), W = rect.Width, H = rect.Height, Flags = flags };
                Ink ink;
                if (_made.TryGetValue(key, out ink)) { _order.Remove(ink.Used); _order.AddFirst(ink.Used); }
                else
                {
                    ink = Make(text, font, rect.Size, color, flags);
                    ink.Used = _order.AddFirst(key);
                    _made[key] = ink;
                    if (_made.Count > Keep)
                    {
                        Ink old = _made[_order.Last.Value];
                        _made.Remove(_order.Last.Value);
                        _order.RemoveLast();
                        if (old.Image != null) old.Image.Dispose();
                    }
                }
                if (ink.Image == null) return;

                // Pixel for pixel, whatever the caller has set for its shapes.
                CompositingMode mode = g.CompositingMode;
                InterpolationMode inter = g.InterpolationMode;
                PixelOffsetMode offset = g.PixelOffsetMode;
                g.CompositingMode = CompositingMode.SourceOver;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(ink.Image, new Rectangle(rect.X + ink.X, rect.Y + ink.Y, ink.Image.Width, ink.Image.Height),
                            0, 0, ink.Image.Width, ink.Image.Height, GraphicsUnit.Pixel);
                g.PixelOffsetMode = offset;
                g.InterpolationMode = inter;
                g.CompositingMode = mode;
            }
        }

        static Ink Make(string text, Font font, Size size, Color color, TextFormatFlags flags)
        {
            // Text without clipping may stick out of its rectangle — but only as far as it is
            // long.
            int pad = 4, wide = size.Width, high = size.Height;
            if ((flags & TextFormatFlags.NoClipping) != 0)
            {
                Size full = TextRenderer.MeasureText(text, font, size, flags);
                pad = Math.Max(4, font.Height / 2);
                pad = Math.Max(pad, Math.Max(full.Width - wide, full.Height - high) + 4);
            }
            int w = wide + pad * 2, h = high + pad * 2;
            if (_paper == null || _paper.Width < w || _paper.Height < h)
            {
                int pw = Math.Max(w, _paper == null ? 600 : _paper.Width), ph = Math.Max(h, _paper == null ? 80 : _paper.Height);
                if (_paper != null) _paper.Dispose();
                _paper = null;
                _paper = new Paper(pw, ph);
            }
            _paper.Write(w, h, text, font, new Rectangle(pad, pad, wide, high),
                         flags & ~(TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform));

            Ink ink = new Ink();
            if (_line.Length < w * h) _line = new int[w * h];
            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            for (int y = 0; y < h; y++)
            {
                int at = y * w;
                _paper.Read(y, _line, at, w);
                for (int x = 0; x < w; x++)
                {
                    // The window has one alpha for the three colours, so ClearType's three
                    // densities become one.
                    int c = _line[at + x];
                    int d = 255 - ((c & 0xFF) + (c >> 8 & 0xFF) + (c >> 16 & 0xFF) + 1) / 3;
                    _line[at + x] = d;
                    if (d <= 0) continue;
                    if (x < x0) x0 = x;
                    if (x > x1) x1 = x;
                    if (y < y0) y0 = y;
                    if (y > y1) y1 = y;
                }
            }
            if (x1 < 0) return ink;

            int iw = x1 - x0 + 1, ih = y1 - y0 + 1;
            int[] row = new int[iw];
            ink.X = x0 - pad;
            ink.Y = y0 - pad;
            ink.Image = new Bitmap(iw, ih, PixelFormat.Format32bppPArgb);
            BitmapData to = ink.Image.LockBits(new Rectangle(0, 0, iw, ih), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            for (int y = 0; y < ih; y++)
            {
                for (int x = 0; x < iw; x++)
                {
                    int a = _line[(y0 + y) * w + x0 + x] * color.A / 255;
                    row[x] = a << 24 | color.R * a / 255 << 16 | color.G * a / 255 << 8 | color.B * a / 255;
                }
                Marshal.Copy(row, 0, new IntPtr(to.Scan0.ToInt64() + (long)y * to.Stride), iw);
            }
            ink.Image.UnlockBits(to);
            return ink;
        }
    }
}
