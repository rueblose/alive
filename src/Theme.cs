using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// A single design system: colours, type sizes, corner radii and insets. The values are
    /// taken from the mockup (1475×898 at 96 dpi) — wherever the mockup sets a number, that
    /// number stands here rather than something picked by eye. The rest of the window is built
    /// from these same quantities so that elements are of one height and do not drift apart.
    /// </summary>
    public static class Theme
    {
        /// <summary>
        /// Whether smooth vertical scrolling is on (settling by timer). With false, scrolling
        /// in every list and panel is instant.
        /// </summary>
        public static bool SmoothScroll;

        // ------------------------------------------------------------------ colours

        /// <summary>The dark theme is on. Set by Use together with every colour below.</summary>
        public static bool Dark { get; private set; }

        static Theme() { SetColors(true); }

        /// <summary>
        /// Take a theme and a scale: the colours are set, the fonts and the pixel sizes are
        /// worked out anew on first use. Everything already on the screen has been measured by
        /// the old ones, so the windows are made again after this — see Look.
        ///
        /// The old fonts are dropped rather than disposed: the windows on their way out may
        /// still paint a frame with them.
        /// </summary>
        public static void Use(bool dark, float zoom)
        {
            Zoom = zoom;
            _dpi = 0f;
            _fTitle = _fBody = _fButton = _fLabel = _fSmall = _fBadge = _fMini = _fHead = _fDialogTitle = _fValue = null;
            SetColors(dark);
        }

        static Color Rgb(int rgb) { return Color.FromArgb(unchecked((int)0xFF000000) | rgb); }

        static void SetColors(bool dark)
        {
            Dark = dark;
            Bg             = Rgb(dark ? 0x1B1B1D : 0xF4F4F6);
            Surface        = Rgb(dark ? 0x28282A : 0xFFFFFF);
            SurfacePressed = Rgb(dark ? 0x3A3A3E : 0xE3E3E8);
            Sunken         = Rgb(dark ? 0x151519 : 0xE8E8EC);
            Light          = Rgb(dark ? 0xCACACB : 0x2E2E31);
            LightTop       = Rgb(dark ? 0xF2F2F4 : 0x48484D);
            LightPressed   = Rgb(dark ? 0x9E9EA2 : 0x111113);
            Text           = Rgb(dark ? 0xE9E9EB : 0x1D1D20);
            TextDim        = Rgb(!dark ? (Glass.Enabled ? 0x5A5A60 : 0x717177) : Glass.Enabled ? 0x919196 : 0x6B6B6D);
            OnLight        = Rgb(dark ? 0x1B1B1D : 0xF7F7F9);
            Green          = Rgb(dark ? 0x61E170 : 0x1F9A3C);
            Red            = Rgb(dark ? 0xE16161 : 0xD03A3A);
            RowHover       = Ink(dark ? 0x14 : 0x0D);
            Hairline       = Rgb(dark ? 0x3A3A3D : 0xDADADF);
            Bright         = dark ? Color.White : Color.Black;
            Disabled       = Rgb(dark ? 0x48484C : 0xB3B3B9);
            Selection      = Rgb(dark ? 0x3A3A5E : 0xC5D3FA);
            PopupFill      = Color.FromArgb(0xF4, Rgb(dark ? 0x1A1A1D : 0xFFFFFF));
            ChipFill       = Color.FromArgb(0xEE, Rgb(dark ? 0x3A3A3D : 0xFFFFFF));

            // On white the edge has to be drawn whole: a highlight from above is only seen on
            // dark.
            _borderPen    = new Pen(Ink(dark ? 10 : 24), 1.5f);
            _highlightPen = new Pen(dark ? Ink(20) : Color.Transparent, 1.5f);
        }

        /// <summary>A translucent touch of the ink colour: white on dark, black on light. Tracks
        /// of sliders, outlines, the backing of a button.</summary>
        public static Color Ink(int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), Dark ? Color.White : Color.Black);
        }

        /// <summary>The strongest ink there is: what a glyph or a link turns into under the
        /// cursor.</summary>
        public static Color Bright { get; private set; }

        /// <summary>The empty part of a slider or a progress strip.</summary>
        public static Color Groove { get { return Dark ? Surface : Ink(0x24); } }

        /// <summary>A caption that cannot be pressed now.</summary>
        public static Color Disabled { get; private set; }

        /// <summary>Behind selected text in a field.</summary>
        public static Color Selection { get; private set; }

        /// <summary>A popup drawn over the content rather than in a window of its own.</summary>
        public static Color PopupFill { get; private set; }

        /// <summary>A pill lying on a preview.</summary>
        public static Color ChipFill { get; private set; }

        public static Color Bg { get; private set; }

        /// <summary>
        /// How dense the window background is over the blur. Dimming the wallpaper with this
        /// value is a bad idea: the blur disappears before the text stops going pink (the edges
        /// of GDI letters inherit the background's alpha and mix with what is behind the
        /// window). The darkness lives in <see cref="Glass.AccentTint"/> — the layer UNDER the
        /// window's content — while exactly enough density is left here for the background not
        /// to look full of holes.
        /// </summary>
        public static int GlassAlpha = 0x0f;

        /// <summary>
        /// The window background: the same colour but, with glass, translucent. Everything
        /// lying directly on the window (rather than inside a card) has to be filled with
        /// precisely this, or the window ends up full of holes in some places and solid in
        /// others.
        /// </summary>
        public static Color Backdrop
        {
            get { return Glass.Enabled ? Color.FromArgb(GlassAlpha, Bg) : Bg; }
        }

        // Cards and pills — the opaque reference colours. Used as they are where glass is
        // impossible (a popup menu is a separate window with no alpha of its own), and as a
        // fallback should Glass.Enabled turn out to be false.
        public static Color Surface        { get; private set; }
        public static Color SurfacePressed { get; private set; }

        /// <summary>The former names are now merely synonyms: absolutely everything is
        /// opaque.</summary>
        public static Color SolidSurface { get { return Surface; } }
        public static Color SolidPressed { get { return SurfacePressed; } }

        /// <summary>
        /// The fill of a card or a pill on glass, by the same scale from rest to pressed. On
        /// dark it is the window's own tone, denser and denser. On light that would be grey on
        /// grey: there a card is white, as it is without glass, and even at rest dense enough to
        /// tell it from the window. Below the resting state it still fades out to nothing.
        /// </summary>
        public static Color GlassFill(int alpha)
        {
            if (Dark) return Color.FromArgb(alpha, Bg);
            int a = alpha >= GlassAlpha ? 0x50 + alpha * 95 / 100 : 0x5E * alpha / GlassAlpha;
            return Color.FromArgb(Math.Max(0, Math.Min(255, a)), Surface);
        }

        /// <summary>
        /// What the detail panel's card is filled with — the same formula as in
        /// DetailPanel.PaintCard (PaintGlassSurface with GlassAlpha): on glass an almost
        /// transparent dark tone, without glass a solid Surface. A control lying on the card
        /// has to paint the background under its own rounding with this rather than with
        /// Backdrop: otherwise in opaque mode the corners fall through to the window background
        /// and a rectangle outlines the pill.
        /// </summary>
        public static Color CardFill
        {
            get { return Glass.Enabled ? GlassFill(GlassAlpha) : Surface; }
        }

        /// <summary>The same for a card drawn at rest with GlassSurfaceAlpha — the blocks of the
        /// overview. A shade denser than the panel's.</summary>
        public static Color QuietCardFill
        {
            get { return Glass.Enabled ? GlassFill(GlassSurfaceAlpha) : Surface; }
        }

        // The degree of "filling" in glass cards and buttons (see PaintGlassSurface) —
        // increasing for rest / hover / press-or-selected, in the same dark tone as the window
        // background itself, only denser. The numbers are not the alpha proportions of the flat
        // version's states (0x28→0x32→0x3A) — that scale only makes sense for the opaque one,
        // whereas here even the "pressed" state has to stay glass rather than sticking to a
        // solid colour.
        public const int GlassSurfaceAlpha        = 0x14;   // ~8%, the resting state
        public const int GlassSurfaceHotAlpha     = 0x86;   // hover: on a blurred background 0x49 was barely legible
        public const int GlassSurfacePressedAlpha = 0xb0;   // ~23%, press / selected

        public static Color Sunken { get; private set; }  // the search field
        // The primary button. A flat 0xCACACB next to the outlined buttons looked disabled, so
        // it is now a vertical gradient: LightTop on top, Light below, LightPressed while
        // pressed.
        // In the light theme it is the other way round — a dark button — so the names mean the
        // role: Light is the strong accent, OnLight what is written on it.
        public static Color Light        { get; private set; }
        public static Color LightTop     { get; private set; }
        public static Color LightPressed { get; private set; }

        public static Color Text { get; private set; }

        // Secondary text was raised from 0x6B: on glass it sits on a background that already
        // has blur mixed into it, and dark grey read as a dirty smudge on it.
        public static Color TextDim { get; private set; }
        public static Color OnLight { get; private set; }

        public static Color Green { get; private set; }
        public static Color Red   { get; private set; }

        public static Color RowHover { get; private set; }

        // The rules are opaque. A translucent line crossing another one just like it adds to
        // itself and gives a noticeably lighter pixel at the junction — which is exactly what
        // could be seen where the vertical divider met the header. The colour is picked to
        // match the former 15% white over Bg.
        public static Color Hairline { get; private set; }

        // ------------------------------------------------------------------ sizes
        public const int Pad        = 30;   // the window margin left/right/top
        public const int ControlH   = 35;   // the height of every pill and field in the toolbar
        public const int IconSize   = 35;   // a round icon button
        public const int IconGap    = 10;
        public const int ContentY   = 98;   // where the content under the toolbar begins
        public const int RowH       = 57;   // the table row pitch
        public const int RowPillH   = 55;   // the row highlight itself
        public const int CellPadX   = 24;   // the text inset from the edge of a row
        public const int PanelW     = 332;  // the detail panel
        public const int PanelPad   = 16;
        // The radii are nested concentrically: inner = outer − inset, or the corner reads as
        // two different arcs side by side. 30 on a 1475×950 window looked like a phone rather
        // than an application.
        public const int WindowR    = 18;
        public const int CardR      = 14;
        public const int ThumbR     = 6;

        // ------------------------------------------------------------------ screen scale
        static float _dpi;

        /// <summary>
        /// The program's own scale on top of the screen's — Settings.UiScale, 0.75 / 1 / 1.25.
        /// Set by Use: Dpi and the fonts below are computed on first use after it and kept.
        /// </summary>
        public static float Zoom { get; private set; }

        /// <summary>
        /// The screen scale, 1 at 100%, 2 at 200% (times Zoom): the one factor every pixel size
        /// in the window is multiplied by. It is taken from the screen DC — the same LOGPIXELSY that
        /// GDI turns the point sizes below into pixels with — so a pill and the text inside it
        /// grow together.
        ///
        /// Not Control.DeviceDpi: on .NET Framework it stays 96 unless WinForms high-DPI is
        /// switched on in app.config, which a single exe does not have. The text grew with the
        /// screen while every inset, pill and icon stayed at 100%, and at 200% the letters ran
        /// out of their boxes (issue #1).
        /// </summary>
        public static float Dpi
        {
            get
            {
                if (_dpi <= 0f)
                {
                    float k = 1f;
                    try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiY / 96f; }
                    catch { }
                    _dpi = (k > 0f ? k : 1f) * (Zoom > 0f ? Zoom : 1f);
                }
                return _dpi;
            }
        }

        /// <summary>A mockup size (96 dpi) in screen pixels.</summary>
        public static int Sc(int v) { return (int)Math.Round(v * Dpi); }

        // ------------------------------------------------------------------ fonts The type
        // sizes were picked by measurement: glyph heights and line widths match the mockup (a
        // table row is 13 pt, "F Phrygian" 93 px against 95 px in the mockup).
        static string _uiFamily;

        static string UiFamily
        {
            get
            {
                if (_uiFamily == null)
                {
                    _uiFamily = "Segoe UI";
                    using (InstalledFontCollection c = new InstalledFontCollection())
                        foreach (FontFamily f in c.Families)
                            if (f.Name == "Segoe UI Variable Text") { _uiFamily = f.Name; break; }
                }
                return _uiFamily;
            }
        }

        public static Font UI(float size, FontStyle style)
        {
            return new Font(UiFamily, size * Zoom, style, GraphicsUnit.Point);
        }

        /// <summary>Semibold as a separate family: GDI+ has only two weights, and Bold is too
        /// heavy.</summary>
        public static Font UISemibold(float size)
        {
            foreach (string name in new string[] { "Segoe UI Variable Text Semibold", "Segoe UI Semibold" })
                if (HasFamily(name)) return new Font(name, size * Zoom, FontStyle.Regular, GraphicsUnit.Point);
            return new Font(UiFamily, size * Zoom, FontStyle.Bold, GraphicsUnit.Point);
        }

        static bool HasFamily(string name)
        {
            using (InstalledFontCollection c = new InstalledFontCollection())
                foreach (FontFamily f in c.Families)
                    if (f.Name == name) return true;
            return false;
        }

        // Created on first use rather than with the class: Settings.Load already touches Theme
        // (SmoothScroll), and that happens before Program has set Zoom from the same settings.
        static Font _fTitle, _fBody, _fButton, _fLabel, _fSmall, _fBadge, _fMini, _fHead, _fDialogTitle, _fValue;

        public static Font FTitle       { get { return _fTitle ?? (_fTitle = UISemibold(13f)); } }    // a set name, a panel heading
        public static Font FBody        { get { return _fBody ?? (_fBody = UI(13f, FontStyle.Regular)); } }
        public static Font FButton      { get { return _fButton ?? (_fButton = UI(13f, FontStyle.Regular)); } }     // a button, not a caption
        public static Font FLabel       { get { return _fLabel ?? (_fLabel = UI(12f, FontStyle.Regular)); } }     // the table header, captions
        public static Font FSmall       { get { return _fSmall ?? (_fSmall = UI(12f, FontStyle.Regular)); } }
        public static Font FBadge       { get { return _fBadge ?? (_fBadge = UI(11f, FontStyle.Regular)); } }
        public static Font FMini        { get { return _fMini ?? (_fMini = UI(9.5f, FontStyle.Regular)); } }
        public static Font FHead        { get { return _fHead ?? (_fHead = UISemibold(17f)); } }
        public static Font FValue       { get { return _fValue ?? (_fValue = UISemibold(15f)); } }    // a number on the overview
        public static Font FDialogTitle { get { return _fDialogTitle ?? (_fDialogTitle = UISemibold(22f)); } }

        /// <summary>
        /// The offset from the top of a line to its baseline, in pixels. TextRenderer seats a
        /// line by the top of its box, and the box for 13 and for 9.5 points differs in height
        /// — without this correction captions of different sizes stand on different lines.
        /// </summary>
        public static int Baseline(Font f)
        {
            FontFamily fam = f.FontFamily;
            return (int)Math.Round(TextRenderer.MeasureText("Ag", f).Height
                                   * fam.GetCellAscent(f.Style) / (float)fam.GetLineSpacing(f.Style));
        }

        // ------------------------------------------------------------------ drawing

        // Pens for PaintGlassSurface: the colours only change with the theme.
        static Pen _borderPen, _highlightPen;

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = radius * 2f;
            GraphicsPath p = new GraphicsPath();
            if (radius <= 0f) { p.AddRectangle(r); return p; }
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>
        /// Only the top arc of a rounded rectangle — no sides and no bottom. Needed for the
        /// highlight along a card's top edge (in Figma it is an inner shadow offset by 1px in Y
        /// with zero blur: the light falls only where the edge faces upward, and is invisible
        /// at the sides and the bottom).
        /// </summary>
        public static GraphicsPath RoundTop(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            if (radius <= 0f) { p.AddLine(r.X, r.Y, r.Right, r.Y); return p; }
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            return p;
        }

        public static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * Math.Max(0f, Math.Min(1f, t));
        }

        public static Color Interpolate(Color c1, Color c2, float factor)
        {
            float f = Math.Max(0f, Math.Min(1f, factor));
            int a = (int)Math.Round(c1.A + (c2.A - c1.A) * f);
            int r = (int)Math.Round(c1.R + (c2.R - c1.R) * f);
            int g = (int)Math.Round(c1.G + (c2.G - c1.G) * f);
            int b = (int)Math.Round(c1.B + (c2.B - c1.B) * f);
            return Color.FromArgb(a, r, g, b);
        }

        static readonly System.Collections.Generic.Dictionary<int, SolidBrush> _brushCache =
            new System.Collections.Generic.Dictionary<int, SolidBrush>();

        public static SolidBrush GetBrush(Color color)
        {
            int argb = color.ToArgb();
            SolidBrush b;
            if (!_brushCache.TryGetValue(argb, out b))
            {
                b = new SolidBrush(color);
                _brushCache[argb] = b;
            }
            return b;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color fill)
        {
            if (fill.A == 0) return;
            using (GraphicsPath p = Round(r, radius))
                g.FillPath(GetBrush(fill), p);
        }

        public static void DrawRound(Graphics g, RectangleF r, float radius, Color line, float width)
        {
            if (line.A == 0) return;
            RectangleF rr = new RectangleF(r.X + width / 2f, r.Y + width / 2f,
                                           r.Width - width, r.Height - width);
            using (GraphicsPath p = Round(rr, radius))
            using (Pen pen = new Pen(line, width))
                g.DrawPath(pen, p);
        }

        /// <summary>A variant of DrawRound with a ready Pen — no allocation per
        /// frame.</summary>
        static void DrawRoundCached(Graphics g, RectangleF r, float radius, Pen pen)
        {
            float w = pen.Width;
            RectangleF rr = new RectangleF(r.X + w / 2f, r.Y + w / 2f,
                                           r.Width - w, r.Height - w);
            using (GraphicsPath p = Round(rr, radius))
                g.DrawPath(pen, p);
        }

        /// <summary>
        /// A glass card, button or pill — the same trick as the detail panel: an almost
        /// transparent fill in the window's dark tone, a thin 1px outline in 4% white and a
        /// highlight along the top edge in 1px 8% white (in Figma an inner shadow, offset Y=1,
        /// blur 0). fillAlpha is the degree of "filling", see GlassSurfaceAlpha/Hot/Pressed.
        ///
        /// SourceCopy on the fill is not cosmetic: without it the alpha adds over the control's
        /// already written background (Chrome.PaintBase draws earlier), and the middle comes
        /// out noticeably denser than its own edges — the same seam that was caught on the
        /// pills of the input fields. Without glass (Glass.Enabled=false) the fill is solid —
        /// just as it was before this whole experiment.
        /// </summary>
        /// <summary>
        /// Whether THIS window is really acrylic right now — which is not the same as
        /// Glass.Enabled (support in the OS itself). On dialogs like NotesDialog the glass is
        /// off deliberately (see GlassDialog.UseGlass — a real multi-line TextBox lives there,
        /// and acrylic breaks native child windows), and DWM blurs nothing behind them.
        /// PaintGlassSurface has to know that: the SourceCopy below was devised for a window
        /// whose final alpha channel DWM really reads, while on an ordinary opaque window it
        /// simply erases the highlight, leaving the background colour behind it — and the pills
        /// come out invisible (see the report from NotesDialog).
        /// </summary>
        public static bool IsBlurred(Control owner)
        {
            if (!Glass.Enabled || owner == null) return false;
            GlassDialog gd = owner.FindForm() as GlassDialog;
            return gd == null || gd.UseGlass;
        }

        /// <summary>
        /// A glass outline — a thin 1px contour in 4% white and a highlight along the top edge
        /// in 1px 8% white. Exactly the same outline as on the cards, the dialogs and the
        /// properties window (DetailPanel).
        /// </summary>
        public static void PaintGlassBorder(Graphics g, RectangleF r, float radius, float k = 1.0f)
        {
            if (k <= 0.001f) return;
            Pen borderPen = k < 0.999f
                ? new Pen(Color.FromArgb((int)Math.Round(_borderPen.Color.A * k), _borderPen.Color), 1.5f)
                : _borderPen;
            Pen highlightPen = k < 0.999f
                ? new Pen(Color.FromArgb((int)Math.Round(_highlightPen.Color.A * k), _highlightPen.Color), 1.5f)
                : _highlightPen;

            RectangleF border = RectangleF.Inflate(r, -0.5f, -0.5f);
            DrawRoundCached(g, border, Math.Max(0f, radius - 0.5f), borderPen);                           // 4%

            RectangleF hi = RectangleF.Inflate(r, -1.5f, -1.5f);
            using (GraphicsPath top = RoundTop(hi, Math.Max(0f, radius - 1.5f)))
                g.DrawPath(highlightPen, top);                                                            // 8%

            if (borderPen != _borderPen) borderPen.Dispose();
            if (highlightPen != _highlightPen) highlightPen.Dispose();
        }

        public static void PaintGlassSurface(Control owner, Graphics g, RectangleF r, float radius, int fillAlpha)
        {
            bool blurred = IsBlurred(owner);
            Color fill = blurred ? GlassFill(fillAlpha) : Surface;
            CompositingMode old = g.CompositingMode;
            if (blurred) g.CompositingMode = CompositingMode.SourceCopy;
            FillRound(g, r, radius, fill);
            g.CompositingMode = old;

            // The outline and the highlight hold a constant alpha until the fill drops below
            // the resting state. Quiet buttons have no resting state: without this fade the
            // contour hung at full strength through the whole tail of the animation and
            // "unstuck" itself with a jerk at the end.
            float k = Math.Min(1f, fillAlpha / (float)GlassSurfaceAlpha);
            PaintGlassBorder(g, r, radius, k);
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        /// <summary>
        /// A lighter Graphics setup for scrolling: without the HighQuality PixelOffsetMode,
        /// which slows every GDI+ operation down.
        ///
        /// But not Default either: with it GDI+ puts a shape half a pixel lower and further
        /// right than the rectangle says (measured: a pill at 8..31 draws solid from 9 to 31
        /// and as a pale line at 32). While scrolling everything slid half a pixel and stood
        /// back when the list came to rest. Half gives the same accuracy as HighQuality without
        /// its price.
        /// </summary>
        public static void SmoothFast(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
        }
    }

}
