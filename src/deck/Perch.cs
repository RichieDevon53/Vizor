using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // Inky sitting on the edge of the widget. A window that never takes the keyboard.
    class Perch : IDisposable
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint how);
        class Seat : LayeredForm
        {
            public Action Hit = delegate { }; bool down; public Seat() { Text = "Inky"; Cursor = Cursors.Hand; }
            public void Put(Rectangle r, Stage c, int k) { if (Bounds != r) Bounds = r; Present(r, 1, g => c.Show(g, 0, 0, k)); }   // drawing moves the window without telling the form
            protected override void OnMouseDown(MouseEventArgs e) { down = e.Button == MouseButtons.Left; base.OnMouseDown(e); }
            protected override void OnMouseUp(MouseEventArgs e) { bool hit = down && ClientRectangle.Contains(e.Location); down = false; base.OnMouseUp(e); if (hit) Hit(); }
        }
        // Where he sits: on the edge itself, or beside the widget when the edge has no room. Hang: he holds on from below.
        public struct Spot { public Point At; public bool Hang, Room; }

        public Action Clicked = delegate { };                     // open the PET page
        public const int W = 116, H = 84, GX = 58, GY = 68, Bite = 2;   // Bite: how many art pixels he may cover of what he sits on
        readonly Inky life; readonly Visor body = Body(); readonly Stage clay = new Stage(W, H); readonly Timer clock = new Timer(); Seat seat; readonly Stopwatch run = Stopwatch.StartNew();
        Rectangle widget; bool below, wanted, shown, dead; Spot spot; string fitKey = "", key = ""; int low = GY + 12, high = 20; long sum; double last; public int Drawn;   // Drawn: pictures handed to Windows, for tests

        // The same Inky as on his page, at the size of a small figure and seen from the front.
        static Visor Body() { return new Visor { Calm = true, Size = 0.66, Extra = 0.12, Face = Math.PI / 2 - 0.42 }; }
        static void Pose(Stage g, Visor b, Inky l) { b.Size = 0.66 * Visor.Grown(l.Growth); g.Clear(); g.Eye(0.30); g.View(GX, GY, 0, 0, 0, 1); b.Paint(g, l); g.Finish(); }
        public Perch(Inky life) { this.life = life; life.Changed += Wake; clock.Interval = 90; clock.Tick += delegate { try { Tick(); } catch (Exception e) { Log.Write("perch: " + e.GetType().Name); } }; }
        // Called whenever the widget moves; below: the widget hangs at the top, so sit under it.
        public void Sit(Rectangle widget, bool below, bool shown)
        {
            if (dead || widget == this.widget && below == this.below && shown == wanted) return; this.widget = widget; this.below = below; wanted = shown;
            try { Settle(); } catch (Exception e) { Log.Write("perch: " + e.GetType().Name); }
        }
        // Hide from screen capture, as PixelForm.Hidden says. If Windows refuses, he is not shown at all.
        public void Shield() { if (seat != null) { bool ok = SetWindowDisplayAffinity(seat.Handle, PixelForm.Hidden ? 0x11u : 0u); if (!ok && PixelForm.Hidden) { Log.Write("perch cannot be hidden from capture"); Hide(); } else if (wanted && !shown) Settle(); } }
        public void Look() { fitKey = key = ""; sum = 0; Wake(); }  // the palette changed
        public void Dispose() { if (dead) return; Hide(); dead = true; life.Changed -= Wake; clock.Dispose(); if (seat != null) seat.Dispose(); clay.Dispose(); }
        void Hide() { clock.Stop(); if (shown) { shown = false; life.Eyes--; } if (seat != null && seat.Visible) seat.Hide(); }
        void Wake() { if (shown && !dead) clock.Interval = 90; }

        /* ---- the place ---- */
        static List<Rectangle> Others(int k)
        {
            // Cards slide in: where they will be counts as much as where they are.
            List<Rectangle> l = new List<Rectangle>(); foreach (Form f in Application.OpenForms) if (f.Visible && (f is Card || f is Compose || f is AnswerWindow)) { l.Add(f.Bounds); Card c = f as Card; if (c != null) { Point to = c.Goal; if (!to.IsEmpty) l.Add(new Rectangle(to, f.Size)); } } return l;
        }
        // low, high: the last and the first art row he uses when he rests.
        public static Spot Find(Rectangle widget, bool below, List<Rectangle> cards, Rectangle area, int low, int high, int k)
        {
            int w = W * k, tall = (low - high + 1) * k, x = Math.Max(area.X, Math.Min(widget.X + 4 * k, area.Right - w)), edge = below ? widget.Bottom : widget.Top; Spot s = new Spot { Room = true, Hang = below };
            for (int i = 0; i <= cards.Count; i++)
            {
                Rectangle me = below ? new Rectangle(x, edge, w, tall) : new Rectangle(x, edge - tall, w, tall); List<Rectangle> hit = cards.Where(c => c.IntersectsWith(me)).ToList();
                if (hit.Count == 0) break; edge = below ? hit.Max(c => c.Bottom) : hit.Min(c => c.Top);   // up onto the card
            }
            if (!below && edge - tall >= area.Y) { s.At = new Point(x, edge + Bite * k - (low + 1) * k); return s; } if (below && edge + tall <= area.Bottom) { s.At = new Point(x, edge - Bite * k - high * k); return s; }
            s.Hang = false; int y = widget.Bottom - (low + 1) * k;    // on the ground next to the widget
            foreach (int side in new[] { widget.X - w, widget.Right }) { Rectangle me = new Rectangle(side, widget.Bottom - tall, w, tall); if (side >= area.X && side + w <= area.Right && !cards.Any(c => c.IntersectsWith(me))) { s.At = new Point(side, y); return s; } }
            s.Room = false; return s;
        }
        void Fit()
        {
            string k = Math.Round(life.Growth, 1) + "|" + Math.Round(life.Growth, 2) + "|" + life.Wear; if (k == fitKey) return; fitKey = k;
            Inky calm = new Inky("") { Turns = life.Turns, Good = life.Good, Days = life.Days, Night = life.Night, Wear = life.Wear }; Visor o = Body(); o.Step(0.01, calm); Pose(clay, o, calm); low = clay.Lowest(); high = clay.Highest(); sum = 0; key = "";
        }
        void Settle()
        {
            if (!wanted || widget.Width == 0) { Hide(); return; } Fit(); Spot s = Find(widget, below, Others(PixelForm.K), Screen.FromRectangle(widget).WorkingArea, low, high, PixelForm.K); if (!s.Room) { spot = s; if (shown) { shown = false; life.Eyes--; } if (seat != null && seat.Visible) seat.Hide(); if (!clock.Enabled) clock.Start(); return; }
            bool came = seat == null || !seat.Visible, turned = s.Hang != body.Hang; if (!came && !turned && s.At == spot.At) return; spot = s; body.Hang = s.Hang;
            if (seat == null) { seat = new Seat { Hit = () => { life.Touch(); Clicked(); } }; IntPtr h = seat.Handle; }
            if (came && PixelForm.Hidden && !SetWindowDisplayAffinity(seat.Handle, 0x11u)) { Log.Write("perch cannot be hidden from capture"); wanted = false; return; }
            if (!shown) { shown = true; life.Eyes++; } if (came || turned) { last = run.Elapsed.TotalSeconds; body.Step(turned ? 5 : 0.01, life); sum = 0; Paint(); if (came) seat.Show(); clock.Interval = 90; clock.Start(); } else seat.Location = s.At;
        }

        /* ---- frames ---- */
        void Tick()
        {
            if (!wanted) { Hide(); return; } Settle(); if (seat == null || !seat.Visible) { clock.Interval = 500; return; }
            double now = run.Elapsed.TotalSeconds, dt = Math.Min(0.6, now - last); last = now; Mood m = life.Mood; if (m == Mood.Sleep && key == "sleep") { clock.Interval = 500; return; }
            body.Look = Gaze(); body.Step(dt, life); bool move = Lounge.Moves && (m == Mood.Busy && life.Arm.Any(s => s != null && s.Quiet == 0) || m == Mood.Happy || m == Mood.Ink) || !body.Still;
            string k = m == Mood.Sleep && body.Still ? "sleep" : body.Blinks + "|" + body.Look + "|" + life.Music + life.News + life.Wear + m + "|" + string.Join("", life.Arm.Select(s => s == null ? "-" : Visor.Act(s)).ToArray());
            if (move || k != key) { key = move ? "" : k; Paint(); } clock.Interval = move ? 90 : 160;
        }
        // Few steps, so a mouse that drifts by does not make him redraw all the time.
        PointF Gaze()
        {
            if (life.Mood == Mood.Sleep) return PointF.Empty; Point c = Cursor.Position; int k = PixelForm.K; double x = c.X - (spot.At.X + GX * k), y = c.Y - (spot.At.Y + (GY - 16) * k); if (Math.Abs(x) + Math.Abs(y) > 420 * k) return body.Mind(life);
            return new PointF((float)Math.Round(Math.Max(-1, Math.Min(1, x / (90 * k))) * 2) / 2, (float)Math.Round(Math.Max(-1, Math.Min(1, y / (90 * k))) * 2) / 2);
        }
        void Paint()
        {
            Fit(); Pose(clay, body, life); long s = clay.Sum(); if (s == sum) return; sum = s; Drawn++; seat.Put(new Rectangle(spot.At, new Size(W * PixelForm.K, H * PixelForm.K)), clay, PixelForm.K);
        }

        public static void Tests(Action<string, bool> Is)
        {
            Rectangle area = new Rectangle(0, 0, 1920, 1040), w = new Rectangle(1480, 500, 420, 526); List<Rectangle> none = new List<Rectangle>(); int low = 68, high = 26, tall = 43; Func<Spot, Rectangle> box = s => new Rectangle(s.At.X, s.At.Y + high, W, tall);
            Spot a = Find(w, false, none, area, low, high, 1); Is("perch: sits on the edge and covers two pixels", a.Room && !a.Hang && box(a).Bottom == w.Top + Bite && box(a).X >= w.X);
            Spot two = Find(new Rectangle(1060, 500, 840, 526), false, none, area, low, high, 2); Is("perch: the same at twice the size", two.At.Y + (low + 1) * 2 == 500 + 2 * Bite);
            List<Rectangle> cards = new List<Rectangle> { new Rectangle(1480, 380, 420, 112), new Rectangle(1480, 260, 420, 112) }; Spot b = Find(w, false, cards, area, low, high, 1); Is("perch: climbs on top of the cards", b.Room && box(b).Bottom == 260 + Bite);
            cards.Add(new Rectangle(1480, 10, 420, 240)); Spot c = Find(w, false, cards, area, low, high, 1); Is("perch: no room above, so he stands beside it", c.Room && box(c).Right <= w.X && box(c).Bottom == w.Bottom);
            Spot d = Find(new Rectangle(0, 10, 420, 526), true, none, area, low, high, 1); Is("perch: hangs under a widget at the top", d.Hang && box(d).Y == 536 - Bite && d.At.X >= 0);
            Spot e = Find(new Rectangle(0, 10, 420, 1000), false, none, area, low, high, 1); Is("perch: beside it on the other side at the screen edge", e.Room && e.At.X == 420); Is("perch: a screen left of the first one works too", Find(new Rectangle(-1000, 400, 420, 500), false, none, new Rectangle(-1080, -185, 1080, 1920), low, high, 1).At.X == -996);
            Is("perch: hides where nothing is free", !Find(new Rectangle(0, 0, 420, 1040), false, none, new Rectangle(0, 0, 440, 1040), low, high, 1).Room);
            bool whole = true, small = true; foreach (int turns in new[] { 0, 120, 1600 }) foreach (Mood m in Enum.GetValues(typeof(Mood))) foreach (bool hang in new[] { false, true })
            {
                Inky i = Inky.Demo(turns, m, m == Mood.Busy ? new[] { "terminal", "read", "search", "edit", "delegate", "think", "web", "write" } : m == Mood.Waiting ? new[] { "wait" } : new string[0]); i.Wear = 32; Stage q = new Stage(W, H); Visor o = Body(); o.Hang = hang; o.Step(0.01, i); Pose(q, o, i); int rest = 0; bool cut = false;
                for (int n = 0; n < 60; n++) { o.Step(0.09, i); Pose(q, o, i); rest = Math.Max(rest, q.Lowest()); for (int x = 0; x < W; x++) cut |= q.Solid(x, 0) || q.Solid(x, H - 1); for (int y = 0; y < H; y++) cut |= q.Solid(0, y) || q.Solid(W - 1, y); } q.Dispose(); whole &= !cut;
                if (!hang) { Perch p = new Perch(Inky.Demo(turns, Mood.Idle)); p.life.Wear = 32; p.Fit(); int over = rest - p.low + Bite; p.Dispose(); small &= over <= 8; }
            }
            Is("perch: every mood fits its window", whole); Is("perch: at work he covers eight pixels at most", small);
        }
    }
}
