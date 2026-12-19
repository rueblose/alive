using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AbletonManager
{
    /// <summary>
    /// Pairing a phone: the QR code with the link (address, port and token), the link itself
    /// in words for when the camera will not cooperate, and a way to cut every paired phone
    /// off at once by making a new token. Opened from Settings → Phone.
    /// </summary>
    public sealed class PhoneDialog : GlassDialog
    {
        readonly Settings _s;
        readonly GlassButton _copy = new GlassButton();
        readonly GlassButton _newToken = new GlassButton();
        readonly GlassButton _nextAddress = new GlassButton();

        List<string> _addresses = new List<string>();
        int _addressAt;
        QrCode _qr;
        string _url = "";
        string _note = "";

        public PhoneDialog(Settings s)
        {
            _s = s;
            Caption = "Pair a phone";
            ClientSize = new Size(Sc(460), Sc(720));

            _copy.Text = "Copy link";
            _copy.FitToText(16);
            _copy.Click += delegate
            {
                try { Clipboard.SetText(_url); _note = "Link copied"; }
                catch (Exception ex) { _note = ex.Message; }
                Invalidate();
            };
            Controls.Add(_copy);

            _nextAddress.Text = "Other address";
            // The computer may have several network addresses; the phone needs the one it shares.
            _nextAddress.FitToText(16);
            _nextAddress.Click += delegate
            {
                if (_addresses.Count < 2) return;
                _addressAt = (_addressAt + 1) % _addresses.Count;
                Rebuild();
            };
            Controls.Add(_nextAddress);

            _newToken.Text = "New link";
            _newToken.FitToText(16);
            _newToken.Click += delegate
            {
                _s.MobileToken = MobileServer.NewToken();
                _s.Save();
                MobileServer.Apply(_s);
                _note = "Phones paired before have to scan again";
                Rebuild();
            };
            Controls.Add(_newToken);

            _addresses = MobileServer.BaseUrls(_s);
            Rebuild();

            // In background mode the addresses live in another process, which reports
            // through a file: look again every two seconds.
            _poll.Interval = 2000;
            _poll.Tick += delegate
            {
                if (!_s.MobileBackground) return;
                List<string> now = MobileServer.BaseUrls(_s);
                if (string.Join("|", now.ToArray()) != string.Join("|", _addresses.ToArray())) OnAddresses();
            };
            _poll.Start();
        }

        readonly Timer _poll = new Timer();

        void OnAddresses()
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    string was = _addresses.Count > 0 ? _addresses[_addressAt] : "";
                    _addresses = MobileServer.BaseUrls(_s);
                    _addressAt = Math.Max(0, _addresses.IndexOf(was));
                    Rebuild();
                });
            }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            _poll.Stop();
            _poll.Dispose();
            base.Dispose(disposing);
        }

        void Rebuild()
        {
            if (_addressAt >= _addresses.Count) _addressAt = 0;
            string address = _addresses.Count > 0 ? _addresses[_addressAt] : "";
            _url = address.Length > 0 ? MobileServer.PairingUrl(address, _s) : "";
            _qr = null;
            if (_url.Length > 0)
            {
                try { _qr = QrCode.Encode(_url); }
                catch (Exception ex) { _note = ex.Message; }
            }
            _nextAddress.Visible = _addresses.Count > 1;
            _copy.Enabled = _url.Length > 0;
            OnResize(EventArgs.Empty);
            Invalidate(true);
        }

        Rectangle QrRect
        {
            get
            {
                int side = Card.Width - Sc(Theme.Pad) * 2 - Sc(40);
                return new Rectangle(Card.Left + (Card.Width - side) / 2, Card.Top + Sc(80), side, side);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_copy == null) return;
            int pad = Sc(Theme.Pad);
            int h = Sc(Theme.ControlH);
            int y = Card.Bottom - pad - h;

            _newToken.SetBounds(Card.Left + pad, y, _newToken.Width, h);
            _copy.SetBounds(Card.Right - pad - _copy.Width, y, _copy.Width, h);
            _nextAddress.SetBounds(_copy.Left - Sc(10) - _nextAddress.Width, y, _nextAddress.Width, h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            Rectangle q = QrRect;

            const TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.Top |
                                           TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix |
                                           TextFormatFlags.NoPadding;

            PhoneStatus st = PhoneStatus.Current(_s);
            if (!st.Running)
            {
                string why = st.Error.Length > 0 ? st.Error : "The phone companion is off";
                Chrome.DrawText(g, why, Theme.FBody, q, Theme.TextDim,
                                center | TextFormatFlags.VerticalCenter);
                return;
            }

            if (_qr == null)
            {
                Chrome.DrawText(g, "This computer has no address on a local network. Connect it to the same Wi-Fi or router as the phone.",
                                Theme.FBody, q, Theme.TextDim, center | TextFormatFlags.VerticalCenter);
                return;
            }

            // A white card with a quiet zone of four modules — cameras want light around the
            // code, and a dark theme gives them none.
            int n = _qr.Size + 8;
            int cell = Math.Max(1, q.Width / n);
            int side = cell * n;
            Rectangle card = new Rectangle(q.Left + (q.Width - side) / 2, q.Top + (q.Height - side) / 2, side, side);
            g.FillRectangle(Brushes.White, card);
            for (int y = 0; y < _qr.Size; y++)
                for (int x = 0; x < _qr.Size; x++)
                    if (_qr[x, y])
                        g.FillRectangle(Brushes.Black, card.Left + (x + 4) * cell, card.Top + (y + 4) * cell, cell, cell);

            int pad = Sc(Theme.Pad);
            Rectangle text = new Rectangle(Card.Left + pad, q.Bottom + Sc(16), Card.Width - pad * 2, Sc(160));
            string lines = "Scan with the phone's camera. The phone has to be on the same network as this computer.";
            lines += "\n\n" + _url;
            if (_note.Length > 0) lines += "\n\n" + _note;
            Chrome.DrawText(g, lines, Theme.FSmall, text, Theme.TextDim, center);
        }
    }
}
