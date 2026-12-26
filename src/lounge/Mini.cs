using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // The television in a corner of the screen. The player itself moves in here, so the programme goes on without a break.
    // Its strip never takes the keyboard; only a click into the picture does.
    class Mini : PixelForm
    {
        public const int Bar = 26, Rim = 4, Least = 360;           // YouTube asks for a player of at least 200 x 200
        public Func<string> Title = () => "", Trouble = () => ""; public Action<int> Step = delegate { }; public Action Back = delegate { }, Off = delegate { }, Fitted = delegate { }; public bool Steps;
        public Mini(int width) { Text = "Vizor TV"; MinimumSize = new Size(Least * K, Tall(Least) * K); int w = Math.Max(Least, Math.Min(1280, width)); ClientSize = new Size(w * K, Tall(w) * K); }
        // The picture stays 16:9 whatever the window does.
        public static int Tall(int w) { return Bar + (int)Math.Round((w - 2 * Rim) * 9 / 16.0) + Rim; }
        public Rectangle Picture { get { return new Rectangle(Rim * K, Bar * K, Math.Max(1, ClientSize.Width - 2 * Rim * K), Math.Max(1, ClientSize.Height - (Bar + Rim) * K)); } }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e); W = Math.Max(1, ClientSize.Width / K); H = Math.Max(1, ClientSize.Height / K); Region old = Region; Region = He.Shape(W, H, K); if (old != null) old.Dispose(); Build(); if (Fitted != null) Fitted();
        }
        // Alt+F4 would destroy the player with the window.
        protected override void OnFormClosing(FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.TaskManagerClosing) { e.Cancel = true; BeginInvoke((Action)(() => Off())); } base.OnFormClosing(e); }
        public void Build()
        {
            Fresh(delegate
            {
                int r = W - 6; Hits.Add(new Hit { R = new Rectangle(r -= 22, 3, 22, 20), Label = "close", Do = () => Off() }); Hits.Add(new Hit { R = new Rectangle(r -= 58, 3, 56, 20), Label = "LOUNGE", Do = () => Back() });
                if (Steps) { Hits.Add(new Hit { R = new Rectangle(r -= 22, 3, 20, 20), Label = "next", Do = () => Step(1) }); Hits.Add(new Hit { R = new Rectangle(r -= 22, 3, 20, 20), Label = "last", Do = () => Step(-1) }); }
            });
            Invalidate();
        }

        /* ---- Windows moves and sizes it ---- */
        [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { long l = m.LParam.ToInt64(); m.Result = (IntPtr)Zone(PointToClient(new Point((short)(l & 0xFFFF), (short)(l >> 16 & 0xFFFF)))); return; }
            if (m.Msg == 0x214)
            {
                Box b = (Box)Marshal.PtrToStructure(m.LParam, typeof(Box)); int edge = m.WParam.ToInt32(); bool tallest = edge == 3 || edge == 6; int w = b.R - b.L, h = b.B - b.T;
                if (tallest) { w = (int)(((h / (double)K - Bar - Rim) * 16 / 9 + 2 * Rim) * K); } w = Math.Max(Least * K, w); h = Tall(w / K) * K;
                if (edge == 1 || edge == 4 || edge == 7) b.L = b.R - w; else b.R = b.L + w; if (edge == 3 || edge == 4 || edge == 5) b.T = b.B - h; else b.B = b.T + h; Marshal.StructureToPtr(b, m.LParam, false); m.Result = (IntPtr)1; return;
            }
            base.WndProc(ref m); if (m.Msg == 0x232) { Snap(); if (Moved != null) Moved(); }
        }
        public Action Moved = delegate { };
        int Zone(Point p)
        {
            int e = Rim * K, c = 12 * K, w = ClientSize.Width, h = ClientSize.Height; bool l = p.X < e, r = p.X >= w - e, t = p.Y < e / 2, b = p.Y >= h - e;
            if (t && p.X < c || l && p.Y < c) return 13; if (t && p.X >= w - c || r && p.Y < c) return 14; if (b && p.X < c || l && p.Y >= h - c) return 16; if (b && p.X >= w - c || r && p.Y >= h - c) return 17;
            return l ? 10 : r ? 11 : t ? 12 : b ? 15 : p.Y < Bar * K && At(p) == null ? 2 : 1;
        }
        // Near an edge it lines up with the margin the widget keeps.
        public static Point Beside(Rectangle me, Rectangle a, int near, int gap)
        {
            int x = me.X, y = me.Y; if (Math.Abs(me.Left - a.Left) < near) x = a.Left + gap; else if (Math.Abs(me.Right - a.Right) < near) x = a.Right - gap - me.Width; if (Math.Abs(me.Top - a.Top) < near) y = a.Top + gap; else if (Math.Abs(me.Bottom - a.Bottom) < near) y = a.Bottom - gap - me.Height; return new Point(x, y);
        }
        void Snap() { Location = Beside(Bounds, Screen.FromRectangle(Bounds).WorkingArea, 36 * K, 14); }

        public override void Draw(Graphics g)
        {
            Skin t = He.T; g.Clear(t.Muted); He.Fill(g, t.Bg, Rim, Bar, W - 2 * Rim, H - Bar - Rim); g.SmoothingMode = SmoothingMode.AntiAlias; string bad = Trouble(); using (SolidBrush b = new SolidBrush(bad != "" ? t.Tension : t.Accent)) g.FillEllipse(b, 10, 10, 6, 6); g.SmoothingMode = SmoothingMode.None;
            int end = W - 6; foreach (Hit h in Hits)
            {
                end = Math.Min(end, h.R.X); Color c = Over == h ? t.Accent : t.Fg2; int x = h.R.X, y = h.R.Y;
                if (h.Label == "LOUNGE") He.Text(g, h.Label, He.SmallB, c, x + (h.R.Width - He.Width(h.Label, He.SmallB)) / 2, y + 3);
                else if (h.Label == "close") for (int i = 0; i < 8; i++) { He.Fill(g, c, x + 7 + i, y + 6 + i, 1, 1); He.Fill(g, c, x + 14 - i, y + 6 + i, 1, 1); }
                else for (int i = 0; i < 5; i++) { int n = h.Label == "next" ? i : 4 - i; He.Fill(g, c, x + 10 - n, y + 8 + i, 1 + 2 * n, 1); }
            }
            He.Text(g, He.Fit(Title(), He.Small, end - 32), He.Small, t.Fg, 22, 5);
            if (bad != "") { List(g, bad); } Hud.Edge(g, W, H, bad != "" ? t.Tension : t.Accent);
        }
        void List(Graphics g, string say) { int y = Bar + (H - Bar) / 2 - 12; foreach (string l in He.Wrap(say, He.Prose, W - 48)) { He.Text(g, l, He.Prose, He.T.Fg2, (W - He.Width(l, He.Prose)) / 2, y); y += 19; } }

        public static void Tests(Action<string, bool> Is)
        {
            Rectangle a = new Rectangle(0, 0, 1920, 1040); Is("mini tv: lines up near a corner, stays put elsewhere", Beside(new Rectangle(20, 760, 480, 290), a, 36, 14) == new Point(14, 736) && Beside(new Rectangle(700, 300, 480, 290), a, 36, 14) == new Point(700, 300));
            Is("mini tv: the picture is 16:9 and large enough for YouTube", Math.Abs((Least - 2 * Rim) / (double)(Tall(Least) - Bar - Rim) - 16 / 9.0) < 0.02 && Tall(Least) - Bar - Rim >= 198);
        }
    }
}
