using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // The one window of the widget that takes the keyboard: an instruction for a session.
    class Compose : PixelForm
    {
        const int Wide = 420, Tall = 214;
        readonly Sess s; readonly TextBox box = new TextBox(); readonly Timer clock = new Timer();
        public Func<Sess, string, string, Task<string>> Send;
        string error = ""; bool busy, sentOk, wasOn;
        protected override bool Typed { get { return true; } }

        public Compose(Sess s)
        {
            this.s = s; wasOn = s.Active; Text = "Reply, Vizor";
            box.Multiline = true; box.BorderStyle = BorderStyle.None; box.Font = Theme.Font(10f * K, FontStyle.Regular); box.MaxLength = 20000; box.Text = s.Draft; box.AccessibleName = "Reply to " + Tracker.Name(s);
            box.BackColor = He.T.Surface; box.ForeColor = He.T.Fg; box.Bounds = new Rectangle(27 * K, 84 * K, (Wide - 54) * K, 62 * K);
            box.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Close(); }
                else if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; Go(); }
                else if (e.Control && e.KeyCode == Keys.A) { e.SuppressKeyPress = true; box.SelectAll(); }
            };
            box.TextChanged += delegate { error = ""; Build(); };
            Controls.Add(box); Build();
            clock.Interval = 500; clock.Tick += delegate { if (s.Active != wasOn) { wasOn = s.Active; Invalidate(); } }; clock.Start();
        }
        public void Ready() { Activate(); box.Focus(); box.SelectionStart = box.TextLength; }
        public void Place(Rectangle by, bool up)
        {
            Rectangle a = by.IsEmpty ? Screen.PrimaryScreen.WorkingArea : Screen.FromRectangle(by).WorkingArea;
            int x = (by.IsEmpty ? a.Right - 14 : by.Right) - Width, y = by.IsEmpty ? a.Bottom - 14 - Height : up ? by.Top - 8 - Height : by.Bottom + 8;
            if (y < a.Y || y + Height > a.Bottom) y = Math.Max(a.Y, Math.Min(by.Top, a.Bottom - Height)); // no room outside the widget: cover it
            Location = new Point(Math.Max(a.X, Math.Min(x, a.Right - Width)), y);
        }
        void Build()
        {
            Fresh(delegate
            {
                Hits.Add(new Hit { R = new Rectangle(Wide - 16 - 96, Tall - 44, 96, 32), Label = busy ? "SENDING" : "SEND", Style = 1, Off = busy || box.Text.Trim() == "", Do = Go });
                Hits.Add(new Hit { R = new Rectangle(Wide - 16 - 96 - 10 - 88, Tall - 44, 88, 32), Label = "CANCEL", Off = busy, Do = Close });
            });
            SetSize(Wide, Tall); Invalidate();
        }
        async void Go()
        {
            string text = box.Text.Trim(); if (busy || text == "") return;
            if (text != s.SentText) { s.SentText = text; s.SentId = Guid.NewGuid().ToString("N"); } // the same text again is a retry, and must not run twice
            busy = true; error = ""; box.ReadOnly = true; box.BackColor = He.T.Surface; Build();
            string bad = await Send(s, text, s.SentId);
            if (bad == "") { sentOk = true; s.Draft = s.SentText = ""; if (!IsDisposed) Close(); return; }
            s.Draft = text; if (IsDisposed) return;
            busy = false; box.ReadOnly = false; error = bad; Build(); box.Focus();
        }
        public override void Draw(Graphics g)
        {
            Skin t = He.T; g.Clear(t.Bg); He.Fill(g, t.Muted, 0, 0, W, 34); He.Fill(g, t.Border, 0, 33, W, 1);
            He.Glyph(g, "wait", t.Accent, 16, 11, 0); He.Track(g, "REPLY", He.MonoB, t.Accent, 36, 9, 1.2f);
            He.Text(g, He.Fit(Tracker.Name(s), He.Title, W - 32), He.Title, t.Fg, 16, 43);
            He.Box(g, new Rectangle(16, 74, W - 32, 82), t.Surface, t.Accent);
            string say = error != "" ? error : s.Active ? "Runs after this turn." : "Enter sends.";
            He.Text(g, He.Fit(say, He.Prose, W - 32 - 204), He.Prose, error != "" ? t.Tension : t.Fg3, 16, H - 37);
            foreach (Hit h in Hits) Button(g, h);
            Hud.Edge(g, W, H, t.Accent);
        }
        protected override void OnFormClosed(FormClosedEventArgs e) { if (!sentOk) s.Draft = box.Text; clock.Dispose(); base.OnFormClosed(e); }
    }
}
