using System;
using System.Drawing;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// What stands in place of the list when the search and the filters let nothing through:
    /// what was looked for and a button that takes it off. An empty table with a header said
    /// nothing — neither that this is a result nor how to get out of it.
    /// </summary>
    public sealed class EmptyState : GlassControl
    {
        readonly GlassButton _reset = new GlassButton();
        string _title = "", _hint = "";

        public event Action ResetRequested;

        public EmptyState()
        {
            Visible = false;
            _reset.Click += delegate { if (ResetRequested != null) ResetRequested(); };
            Controls.Add(_reset);
        }

        public void Say(string title, string hint, string button)
        {
            if (_title == title && _hint == hint && _reset.Text == button) return;
            _title = title;
            _hint = hint;
            _reset.Text = button;
            _reset.Height = Sc(Theme.ControlH);
            _reset.FitToText(18);
            PlaceButton();
            Invalidate();
        }

        int TitleH { get { return TextRenderer.MeasureText("Ag", Theme.FHead).Height; } }
        int HintH { get { return _hint.Length == 0 ? -Sc(8) : TextRenderer.MeasureText("Ag", Theme.FBody).Height; } }
        int BlockTop
        {
            get { return Math.Max(0, (Height - TitleH - Sc(8) - HintH - Sc(24) - Sc(Theme.ControlH)) / 2 - Sc(20)); }
        }

        void PlaceButton()
        {
            _reset.Location = new Point((Width - _reset.Width) / 2, BlockTop + TitleH + Sc(8) + HintH + Sc(24));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            PlaceButton();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            PaintSurface(g);
            Theme.Smooth(g);
            TextFormatFlags f = Chrome.CellCenter | TextFormatFlags.EndEllipsis;
            Chrome.DrawText(g, _title, Theme.FHead, new Rectangle(0, BlockTop, Width, TitleH), Theme.Text, f);
            if (_hint.Length > 0) Chrome.DrawText(g, _hint, Theme.FBody, new Rectangle(0, BlockTop + TitleH + Sc(8), Width, HintH), Theme.TextDim, f);
        }
    }
}
