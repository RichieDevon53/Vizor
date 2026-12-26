using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // The rules of 2048 and its solver. A board is one number: 16 cells of 4 bits, each the power of two in it, the first cell lowest.
    static class TileMath
    {
        static readonly ushort[] left = new ushort[65536], right = new ushort[65536]; static readonly int[] gain = new int[65536]; static readonly float[] worth = new float[65536];
        static ushort Flip(int r) { return (ushort)(r >> 12 & 15 | r >> 4 & 0xF0 | r << 4 & 0xF00 | r << 12 & 0xF000); }
        static TileMath()
        {
            for (int r = 0; r < 65536; r++)
            {
                int[] c = { r & 15, r >> 4 & 15, r >> 8 & 15, r >> 12 & 15 }; int n = 0, last = 0, got = 0; int[] o = new int[4];
                foreach (int v in c) { if (v == 0) continue; if (last == v && v < 15) { o[n - 1] = v + 1; got += 1 << v + 1; last = 0; } else { o[n++] = v; last = v; } }
                ushort l = (ushort)(o[0] | o[1] << 4 | o[2] << 8 | o[3] << 12); left[r] = l; gain[r] = got; right[Flip(r)] = Flip(l);
                double sum = 0, up = 0, down = 0; int empty = 0, merges = 0, prev = 0, run = 0; foreach (int v in c) { sum += Math.Pow(v, 3.5); if (v == 0) empty++; else { if (prev == v) run++; else if (run > 0) { merges += 1 + run; run = 0; } prev = v; } } if (run > 0) merges += 1 + run;
                for (int i = 1; i < 4; i++) if (c[i - 1] > c[i]) up += Math.Pow(c[i - 1], 4) - Math.Pow(c[i], 4); else down += Math.Pow(c[i], 4) - Math.Pow(c[i - 1], 4);
                worth[r] = (float)(200000 + 270 * empty + 700 * merges - 47 * Math.Min(up, down) - 11 * sum);
            }
        }
        public static ulong Turn(ulong b)   // rows become columns
        {
            ulong a = b & 0xF0F00F0FF0F00F0FUL, x = b & 0x0000F0F00000F0F0UL, y = b & 0x0F0F00000F0F0000UL; a |= x << 12 | y >> 12;
            ulong p = a & 0xFF00FF0000FF00FFUL, q = a & 0x00FF00FF00000000UL, s = a & 0x00000000FF00FF00UL; return p | q >> 24 | s << 24;
        }
        static ulong Rows(ulong b, ushort[] t) { return t[b & 65535] | (ulong)t[b >> 16 & 65535] << 16 | (ulong)t[b >> 32 & 65535] << 32 | (ulong)t[b >> 48] << 48; }
        // 0 up, 1 right, 2 down, 3 left.
        public static ulong Move(ulong b, int d) { return d == 3 ? Rows(b, left) : d == 1 ? Rows(b, right) : d == 0 ? Turn(Rows(Turn(b), left)) : Turn(Rows(Turn(b), right)); }
        public static int Gain(ulong b, int d) { if (d == 0 || d == 2) b = Turn(b); int g = 0; for (int i = 0; i < 4; i++) { int r = (int)(b >> 16 * i & 65535); g += gain[d == 1 || d == 2 ? Flip(r) : r]; } return g; }
        public static int At(ulong b, int i) { return (int)(b >> 4 * i & 15); }
        public static bool Over(ulong b) { for (int d = 0; d < 4; d++) if (Move(b, d) != b) return false; return true; }
        static double Judge(ulong b) { ulong t = Turn(b); double v = 0; for (int i = 0; i < 4; i++) v += worth[b >> 16 * i & 65535] + worth[t >> 16 * i & 65535]; return v; }

        // Looks at every move and every tile that can appear after it, deeper as long as there is time.
        public class Search
        {
            readonly Dictionary<ulong, double>[] seen = new Dictionary<ulong, double>[8]; readonly System.Diagnostics.Stopwatch w = new System.Diagnostics.Stopwatch(); public volatile bool Stop; public readonly double[] Value = new double[4]; public int Best = -1, Depth;
            public int Think(ulong b, int ms)
            {
                w.Start();
                for (int deep = 1; deep <= 5; deep++)
                {
                    for (int i = 0; i < 8; i++) seen[i] = new Dictionary<ulong, double>(); double[] v = new double[4]; int best = -1;
                    for (int d = 0; d < 4 && !Stop; d++) { ulong n = Move(b, d); v[d] = n == b ? -1 : Chance(n, deep, 1, deep == 1 ? int.MaxValue : ms * 3); if (n != b && (best < 0 || v[d] > v[best])) best = d; }
                    if (Stop || deep > 1 && w.ElapsedMilliseconds > ms * 3) break; v.CopyTo(Value, 0); Best = best; Depth = deep; if (w.ElapsedMilliseconds > ms / 4) break;
                }
                return Best;
            }
            double Chance(ulong b, int deep, double odds, int limit)
            {
                if (deep == 0 || odds < 0.0004) return Judge(b); double v; if (seen[deep].TryGetValue(b, out v)) return v; if (Stop || w.ElapsedMilliseconds > limit) return 0;
                int empty = 0; for (int i = 0; i < 16; i++) if (At(b, i) == 0) empty++; if (empty == 0) return Judge(b); double sum = 0; odds /= empty;
                for (int i = 0; i < 16; i++) if (At(b, i) == 0) sum += 0.9 * After(b | 1UL << 4 * i, deep - 1, odds * 0.9, limit) + 0.1 * After(b | 2UL << 4 * i, deep - 1, odds * 0.1, limit); return seen[deep][b] = sum / empty;
            }
            double After(ulong b, int deep, double odds, int limit) { double best = 0; for (int d = 0; d < 4; d++) { ulong n = Move(b, d); if (n != b) best = Math.Max(best, Chance(n, deep, odds, limit)); } return best; }
        }
    }

    class Tiles : Mode
    {
        const int Cell = 98, Gap = 8, PX = 468, PW = 278; const double Slide = 0.11, Pop = 0.14;
        class Bit { public int V, From, To; public bool New, Merged; }
        sealed class Job { public TileMath.Search S = new TileMath.Search(); public volatile bool Done; public volatile bool Failed; }
        ulong board; int score, moves; bool ai, over, byHand, byAi, record, banked, started, proud; double t = 10, movedAt, overAt, readyAt = -1; List<Bit> bits = new List<Bit>(); Job job; Random dice; readonly Dictionary<int, Font> fonts = new Dictionary<int, Font>();

        public Tiles() { dice = new Random(Guid.NewGuid().GetHashCode()); New(); }
        public override string Name { get { return "2048"; } }
        public override string Foot { get { return ai ? "Any arrow key takes over   N new game" : "Arrow keys move all tiles   Equal tiles join   N new game   A let the AI play"; } }
        public override bool Live { get { return t - movedAt < Slide + Pop + 0.05 || over && t - overAt < 1; } }
        public override void Leave() { Drop(); Bank(); }
        public override void Shut() { Leave(); foreach (Font f in fonts.Values) f.Dispose(); fonts.Clear(); }
        void Drop() { if (job != null) job.S.Stop = true; job = null; readyAt = -1; }

        /* ---- the game ---- */
        void New() { Drop(); board = 0; score = moves = 0; over = byHand = byAi = record = banked = started = proud = false; bits = new List<Bit>(); Spawn(); Spawn(); movedAt = t; }
        void Spawn() { List<int> free = Enumerable.Range(0, 16).Where(i => TileMath.At(board, i) == 0).ToList(); if (free.Count == 0) return; int at = free[dice.Next(free.Count)], v = dice.Next(10) == 0 ? 2 : 1; board |= (ulong)v << 4 * at; bits.Add(new Bit { V = v, From = at, To = at, New = true }); }
        bool Move(int d)
        {
            if (over) return false; ulong next = TileMath.Move(board, d); if (next == board) return false; int won = TileMath.Gain(board, d); List<Bit> l = new List<Bit>();
            // The same walk as the rules, to know which tile goes where.
            for (int line = 0; line < 4; line++)
            {
                int to = 0; Bit last = null; for (int k = 0; k < 4; k++) { int from = Place(line, k, d), v = TileMath.At(board, from); if (v == 0) continue; if (last != null && last.V == v && v < 15) { l.Add(new Bit { V = v, From = from, To = last.To }); l.Add(new Bit { V = v + 1, From = last.To, To = last.To, Merged = true }); last = null; } else { last = new Bit { V = v, From = from, To = Place(line, to++, d) }; l.Add(last); } }
            }
            board = next; bits = l; score += won; moves++; started = true; if (ai) byAi = true; else byHand = true; movedAt = t; Spawn(); int top = 0; foreach (Bit b in l) if (b.Merged) { top = Math.Max(top, b.V); if (b.V >= 7) Host.Fx.Lock(Box(b.To), He.T.Accent, 0.6, Slide); if (b.V >= 9) { Rectangle r = Box(b.To); Host.Fx.Ring(r.X + Cell / 2, r.Y + Cell / 2, He.T.Accent, 90, 0.7, Slide); Host.Fx.Burst(r.X + Cell / 2, r.Y + Cell / 2, He.T.Accent, 30, 260); } }
            if (top >= 11 && !proud) { proud = true; Host.Fx.Sweep(Board, He.T.Accent, 0.8, Slide); Host.Sfx("done"); }
            if (TileMath.Over(board)) { over = true; overAt = t; Drop(); Bank(); Host.Sfx("fail"); } return true;
        }
        static int Place(int line, int k, int d) { return d == 3 ? line * 4 + k : d == 1 ? line * 4 + 3 - k : d == 0 ? k * 4 + line : (3 - k) * 4 + line; }
        // As in Blocks: a score counts for whoever played all of the game.
        void Bank() { if (banked || byHand == byAi) return; string k = byHand ? "tiles.best" : "tiles.aibest"; if (score > Host.Num(k, 0)) { Host.Keep(k, score); record = true; } if (over) banked = true; }
        void Give(bool on) { if (over) New(); Bank(); ai = on; Drop(); }
        public override void Auto() { if (over || !ai) New(); ai = true; }

        public override void Step(double dt)
        {
            t += dt; if (!ai) return; if (over) { if (Bot ? t - overAt > 4.5 : t - overAt > 6) New(); return; }
            if (job == null) { ulong b = board; Job j = job = new Job(); readyAt = -1; ThreadPool.QueueUserWorkItem(delegate { try { j.S.Think(b, 40); } catch (Exception e) { j.Failed = true; Log.Write("2048: " + e.GetType().Name); } j.Done = true; }); return; }
            if (!job.Done) return; if (job.Failed || job.S.Best < 0) { Drop(); return; } if (readyAt < 0) readyAt = movedAt + Pause(job.S); if (t < readyAt) return; int d = job.S.Best; job = null; if (!Move(d)) Drop();
        }
        // A clear move comes quickly; two that are nearly as good, or a full board, take longer.
        double Pause(TileMath.Search s) { double[] v = s.Value.Where(x => x >= 0).OrderByDescending(x => x).ToArray(); int free = Enumerable.Range(0, 16).Count(i => TileMath.At(board, i) == 0); return Games.Human(dice, v.Length < 2 ? 0.22 : v[0] - v[1] > 2500 ? 0.3 : free < 4 ? 0.75 : 0.45); }

        /* ---- input ---- */
        public override bool Key(Keys k)
        {
            int d = k == Keys.Up ? 0 : k == Keys.Right ? 1 : k == Keys.Down ? 2 : k == Keys.Left ? 3 : -1; if (d >= 0) { if (ai) { if (!Host.Repeat) Give(false); } else Move(d); return true; }
            if (Host.Repeat) return k == Keys.N || k == Keys.A || k == Keys.Enter; if (k == Keys.N || k == Keys.Enter && over) { New(); return true; } if (k == Keys.A) { Give(!ai); return true; } return false;
        }
        public override void Lay(List<Hit> hits)
        {
            if (Quarter) return; int x = R.X + PX, y = R.Y + 376; hits.Add(new Hit { R = new Rectangle(x, y, PW, 32), Label = over ? "PLAY AGAIN" : "NEW GAME", Style = over ? 1 : 0, Do = delegate { ai = false; New(); } }); hits.Add(new Hit { R = new Rectangle(x, y + 40, PW, 32), Label = ai ? "TAKE OVER" : "LET AI PLAY", Style = ai ? 1 : 0, Do = delegate { Give(!ai); } });
        }

        /* ---- the small view ---- */
        public override Rectangle Crop { get { return Rectangle.Inflate(Board, 10, 10); } }
        public override string Brief { get { return N(score) + "   best tile " + N(Top) + (over ? "   no moves left" : ""); } }
        public override Hit Next { get { return over ? new Hit { Label = "PLAY AGAIN", Do = delegate { ai = false; New(); } } : ai && !Bot ? new Hit { Label = "TAKE OVER", Do = delegate { Give(false); } } : null; } }

        /* ---- drawing ---- */
        static string N(double v) { return v.ToString("#,0", CultureInfo.InvariantCulture); }
        int Top { get { int m = 0; for (int i = 0; i < 16; i++) m = Math.Max(m, TileMath.At(board, i)); return 1 << m; } }
        Rectangle Board { get { return new Rectangle(R.X + 34, R.Y + 32, 416, 416); } }
        Rectangle Box(int i) { return new Rectangle(Board.X + i % 4 * (Cell + Gap), Board.Y + i / 4 * (Cell + Gap), Cell, Cell); }
        Font Big(int size) { Font f; if (!fonts.TryGetValue(size, out f)) fonts[size] = f = new Font(He.MonoB.FontFamily, size, He.MonoB.Style, GraphicsUnit.Pixel); return f; }
        // Small tiles are quiet, the accent grows with the value, and from 2048 on a tile is solid light.
        static Color Face(int v) { Skin s = He.T; return v <= 5 ? He.Mix(s.Surface, s.Strong, 0.35 + v * 0.13) : v <= 10 ? He.Mix(s.Strong, s.Accent, (v - 5) * 0.17) : v == 11 ? s.Accent : s.Fg; }
        static double Light(Color c) { return (0.3 * c.R + 0.59 * c.G + 0.11 * c.B) / 255; }
        void Tile(Graphics g, int v, double x, double y, double size)
        {
            Skin s = He.T; if (size < 4) return; double o = (Cell - size) / 2; Rectangle r = new Rectangle((int)Math.Round(x + o), (int)Math.Round(y + o), (int)Math.Round(size), (int)Math.Round(size)); Color f = Face(v); He.Box(g, r, f, He.Mix(f, s.Fg, 0.22)); if (v >= 7) He.Brackets(g, Rectangle.Inflate(r, -5, -5), He.Mix(f, s.Fg, 0.55), 10);
            string w = (1 << v).ToString(); Font n = Big(w.Length < 3 ? 40 : w.Length == 3 ? 34 : w.Length == 4 ? 27 : 22); Color ink = Light(f) > 0.45 ? (Light(s.Bg) < Light(s.Fg) ? s.Bg : s.Fg) : Light(s.Bg) < Light(s.Fg) ? s.Fg : s.Bg; if (size > Cell * 0.6) He.Text(g, w, n, ink, r.X + (r.Width - He.Width(w, n)) / 2, r.Y + (r.Height - n.Size * 1.32f) / 2);
        }
        public override void Draw(Graphics g)
        {
            Skin s = He.T; He.Fill(g, s.Bg, R.X, R.Y, R.Width, R.Height); Rectangle b = Board; He.Box(g, Rectangle.Inflate(b, 7, 7), s.Muted, s.Strong); for (int i = 0; i < 16; i++) { Rectangle r = Box(i); He.Fill(g, He.Mix(s.Muted, s.Strong, 0.3), r.X, r.Y, r.Width, r.Height); }
            double go = Lounge.Moves ? t - movedAt : 9, u = He.Quad(He.Clamp(go / Slide)), p = He.Clamp((go - Slide) / Pop);
            foreach (Bit k in bits) if (!k.New && !k.Merged) { if (u >= 1 && bits.Any(m => m.Merged && m.To == k.To)) continue; Rectangle a = Box(k.From), z = Box(k.To); Tile(g, k.V, a.X + (z.X - a.X) * u, a.Y + (z.Y - a.Y) * u, Cell); }
            foreach (Bit k in bits) if (u >= 1 && (k.New || k.Merged)) { Rectangle z = Box(k.To); Tile(g, k.V, z.X, z.Y, k.New ? Cell * He.Quart(p) : Cell * (1 + 0.09 * Math.Sin(Math.PI * p))); }
            if (over) { double d = Lounge.Moves ? He.Clamp((t - overAt - 0.4) / 0.4) : 1; He.Fill(g, He.A(s.Bg, 0.66 * d), b.X - 6, b.Y - 6, b.Width + 12, b.Height + 12); if (d > 0.5) { Rectangle n = new Rectangle(b.X + 98, b.Y + 172, 220, 72); He.Box(g, n, s.Surface, s.Strong); He.Brackets(g, Rectangle.Inflate(n, 4, 4), s.Tension, 9); string h = "NO MOVES LEFT", q = record ? byAi ? "New AI best" : "Your new best" : N(score) + " points"; He.Text(g, h, He.Title, s.Fg, n.X + (n.Width - He.Width(h, He.Title)) / 2, n.Y + 12); He.Text(g, q, He.Small, s.Fg2, n.X + (n.Width - He.Width(q, He.Small)) / 2, n.Y + 43); } }
            if (Quarter) return; int x = R.X + PX, y = R.Y + 32; He.Box(g, new Rectangle(x, y, PW, 146), s.Surface, s.Border); He.Text(g, "SCORE", He.SmallB, s.Fg3, x + 14, y + 12); He.Text(g, N(score), Big(34), s.Fg, x + 14, y + 26);
            string[] a_ = { "Moves", "Best tile", "Your best", "AI best" }; double mine = Host.Num("tiles.best", 0), its = Host.Num("tiles.aibest", 0); string[] v_ = { N(moves), N(Top), mine > 0 ? N(mine) : "none", its > 0 ? N(its) : "none" }; for (int i = 0; i < 4; i++) { int ry = y + 76 + i * 16; He.Text(g, a_[i], He.Small, s.Fg2, x + 14, ry); He.Text(g, v_[i], He.SmallB, s.Fg, x + PW - 14 - He.Width(v_[i], He.SmallB), ry); }
            int hy = y + 166; if (ai) { He.Text(g, "THE AI PLAYS", He.SmallB, s.Accent, x, hy); hy += 20; foreach (string q in He.Wrap("It tries every move, then every tile that can appear, a few turns ahead.", He.Prose, PW)) { He.Text(g, q, He.Prose, s.Fg2, x, hy); hy += 17; } }
            else { He.Text(g, "HOW TO PLAY", He.SmallB, s.Fg3, x, hy); hy += 20; foreach (string q in He.Wrap("An arrow key pushes all tiles to that side. Two equal tiles join into one. Try to reach 2048.", He.Prose, PW)) { He.Text(g, q, He.Prose, s.Fg2, x, hy); hy += 17; } }
            foreach (string n in new[] { "NEW GAME", "PLAY AGAIN", "TAKE OVER", "LET AI PLAY" }) { Hit h = Host.Find(n); if (h != null) Host.Btn(g, h); }
        }
        public override void Demo(string state)
        {
            dice = new Random(4); New(); if (state == "new") return; ai = true; TileMath.Search s; for (int i = 0; i < (state == "over" ? 5000 : 420) && !over; i++) { if (state == "over") { if (!Move(dice.Next(4))) continue; } else { s = new TileMath.Search(); Move(s.Think(board, 1)); } t += 1; } Host.Fx.Clear(); if (state == "play") ai = false; t += state == "slide" ? Slide * 0.5 : 2; if (state == "slide") movedAt = t - Slide * 0.5; else movedAt = t - 5;
        }

        public static void Tests(Action<string, bool> Is)
        {
            Func<int[], ulong> make = c => { ulong b = 0; for (int i = 0; i < c.Length; i++) b |= (ulong)c[i] << 4 * i; return b; }; ulong a = make(new[] { 1, 1, 1, 1, 2, 0, 2, 3, 0, 0, 0, 1, 1, 2, 3, 4 });
            Is("2048: tiles join once per move", TileMath.Move(a, 3) == make(new[] { 2, 2, 0, 0, 3, 3, 0, 0, 1, 0, 0, 0, 1, 2, 3, 4 }) && TileMath.Gain(a, 3) == 16); Is("2048: right is left in a mirror", TileMath.Move(a, 1) == make(new[] { 0, 0, 2, 2, 0, 0, 3, 3, 0, 0, 0, 1, 1, 2, 3, 4 }));
            Is("2048: up and down use columns", TileMath.Move(make(new[] { 1, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 5 }), 0) == make(new[] { 2, 0, 0, 5, 2, 0, 0, 0 }) && TileMath.Move(make(new[] { 1, 0, 0, 0, 1 }), 2) == make(new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2 })); Is("2048: a full board without pairs is over", TileMath.Over(make(new[] { 1, 2, 1, 2, 2, 1, 2, 1, 1, 2, 1, 2, 2, 1, 2, 1 })) && !TileMath.Over(a));
            using (Lounge l = new Lounge(true))
            {
                Tiles p = new Tiles { Host = l, R = new Rectangle(0, 62, 760, 480) }; p.dice = new Random(2); p.New(); bool same = true; Random r = new Random(3);
                for (int i = 0; i < 4000 && !p.over; i++) { if (!p.Move(r.Next(4))) continue; ulong b = 0; foreach (Bit k in p.bits.Where(k => k.New || k.Merged || !p.bits.Any(m => m.Merged && m.To == k.To))) b |= (ulong)k.V << 4 * k.To; same &= b == p.board; } Is("2048: what is drawn is the board", same); Is("2048: a game of hand counts for the hand", p.over && l.Num("tiles.best", 0) == p.score && l.Num("tiles.aibest", 0) == 0);
                int reached = 0; for (int n = 0; n < 3; n++) { p.New(); p.ai = true; for (int i = 0; i < 6000 && !p.over; i++) { TileMath.Search s = new TileMath.Search(); if (!p.Move(s.Think(p.board, 2))) break; if (p.Top >= 1024) break; } if (p.Top >= 1024) reached++; } Is("2048: the solver plays well, " + reached + " of 3 to 1024", reached >= 2);
                p.New(); p.Bot = true; p.Auto(); System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); Is("2048: a still board asks for no frames", !new Tiles { Host = l, t = 99 }.Live); while (p.moves < 5 && w.ElapsedMilliseconds < 8000) { p.Step(0.05); Thread.Sleep(5); } Is("2048: the AI moves by itself, at its own pace", p.moves >= 5); p.over = true; p.overAt = p.t; for (int i = 0; i < 100; i++) p.Step(0.05); Is("2048: and starts again after the end", !p.over); p.Shut();
            }
        }
    }
}
