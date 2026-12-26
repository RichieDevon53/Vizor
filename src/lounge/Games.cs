using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // All games on one page, a quarter each. They are the real games seen through a window; the AI has boards of its own, so it never touches the user's.
    class Games : Mode
    {
        public static readonly string[] All = { "BLOCKS", "CHESS", "MINES", "2048" };
        const int Bar = 42, Head = 30, Gap = 8;
        sealed class Cell { public string Name; public Mode Mine, Bot; public readonly Fx FxA = new Fx(), FxB = new Fx(); public Canvas Small, Large; public bool Dirty = true; public int Falls; public double Again; public Rectangle Crop, To; public string Skin = "", Said = ""; public double Still; }
        Cell[] cells = new Cell[0]; bool ai, inside; int sel, big = -1; double t; bool pressed;

        public override string Name { get { return "GAMES"; } }
        public override Space Fill { get { return Space.Whole; } }
        public override string Foot { get { return ai ? "The AI plays on its own boards. Your games wait where you left them." : "Click a game to play it here. Tab goes to the next one."; } }
        public override bool Live { get { return ai || cells.Any(c => Seen(c) && (c.Again > 0 || Now(c).Live || F(c).Busy)); } }
        public override int FrameMs { get { return 33; } }
        public override List<Rectangle> Changed { get { List<Rectangle> l = new List<Rectangle>(); for (int i = 0; i < cells.Length; i++) if (Seen(cells[i]) && cells[i].Dirty) l.Add(Box(i)); return l; } }

        /* ---- pace of the AI: what a person would need, never the same twice ---- */
        public static double Human(Random r, double usual) { double n = Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble()), v = usual * Math.Exp(0.45 * n); if (r.Next(14) == 0) v += usual * (1.5 + 2.5 * r.NextDouble()); return Math.Max(0.12, Math.Min(usual * 6, v)); }

        Mode Now(Cell c) { return ai ? c.Bot : c.Mine; }
        Fx F(Cell c) { return ai ? c.FxB : c.FxA; }
        bool Seen(Cell c) { return big < 0 || cells[big] == c; }
        static Mode Make(string n) { return n == "BLOCKS" ? new Blocks() : n == "CHESS" ? new Chess() : n == "MINES" ? (Mode)new Mines() : new Tiles(); }
        Mode NewBot(string n) { Mode m = Make(n); m.Host = Host; m.Bot = m.Quarter = true; m.R = new Rectangle(0, Lounge.HeadH + Lounge.TabH, Lounge.Wide, Lounge.BodyH); return m; }
        void Wire() { if (cells.Length == 0) cells = All.Select(n => new Cell { Name = n, Mine = Host.Modes.First(m => m.Name == n) }).ToArray(); }

        // One game that fails stops alone, and the AI's gets a new board.
        void Try(Cell c, Action act)
        {
            if (c.Again > 0) return; Fx f = F(c); Host.Aim = f; Host.Mute = ai; Host.Lens = p => In(c, p);
            try { act(); } catch (Exception e) { Log.Write("game " + c.Name + (ai ? " ai: " : ": ") + e.GetType().Name + " " + (e.StackTrace ?? "").Split('\n')[0].Trim()); c.Falls++; c.Again = c.Falls > 5 ? 1e9 : 4; f.Clear(); if (ai && c.Bot != null) { try { c.Bot.Shut(); } catch (Exception) { } c.Bot = null; } }
            finally { Host.Aim = null; Host.Mute = false; Host.Lens = null; }
        }
        void Revive(Cell c) { c.Again = 0; c.Dirty = true; if (ai && c.Bot == null) { c.Bot = NewBot(c.Name); Try(c, delegate { c.Bot.Enter(); c.Bot.Auto(); }); } }

        public override void Enter() { Wire(); inside = true; foreach (Cell c in cells) { c.Mine.Quarter = true; c.Dirty = true; Wake(c); } }
        public override void Leave() { if (!inside) return; inside = pressed = false; foreach (Cell c in cells) { Rest(c); c.Mine.Quarter = false; } }
        public override void Shut() { Leave(); foreach (Cell c in cells) { if (c.Bot != null) try { c.Bot.Shut(); } catch (Exception e) { Log.Write("game end: " + e.GetType().Name); } c.Bot = null; Canvas.Free(ref c.Small); Canvas.Free(ref c.Large); } }
        // Of the user's games only the chosen one runs against the clock.
        void Wake(Cell c) { if (Now(c) == null) return; if (ai || c.Name == "CHESS" || c.Name == "2048" || cells[sel] == c) Try(c, delegate { Now(c).Enter(); if (ai) c.Bot.Auto(); }); }
        void Rest(Cell c) { if (Now(c) != null) Try(c, delegate { Now(c).Leave(); }); }
        public void Play(bool on)
        {
            if (on == ai) return; foreach (Cell c in cells) Rest(c); ai = on; pressed = false; foreach (Cell c in cells) { if (c.Again > 0) { c.Again = 0; c.Falls = 0; } if (ai && c.Bot == null) c.Bot = NewBot(c.Name); c.Dirty = true; Wake(c); } Host.Invalidate();
        }
        void Choose(int i) { if (i == sel || ai) return; Cell old = cells[sel], c = cells[i]; if (old.Name == "BLOCKS" || old.Name == "MINES") Rest(old); sel = i; old.Dirty = c.Dirty = true; if (c.Name == "BLOCKS" || c.Name == "MINES") Wake(c); }
        void Large(int i) { if (!ai) { Host.Go(All[i]); return; } big = big == i ? -1 : i; foreach (Cell c in cells) c.Dirty = true; }

        /* ---- places ---- */
        Rectangle Box(int i)
        {
            Rectangle a = new Rectangle(R.X + 12, R.Y + Bar, R.Width - 24, R.Height - Bar - 10); if (big >= 0) return a; int w = (a.Width - Gap) / 2, h = (a.Height - Gap) / 2; return new Rectangle(a.X + i % 2 * (w + Gap), a.Y + i / 2 * (h + Gap), w, h);
        }
        static double Scale(Rectangle b, Rectangle crop) { return Math.Min((b.Width - 12) / (double)crop.Width, (b.Height - Head - 8) / (double)crop.Height); }
        void Fit(Cell c, int i) { Rectangle b = Box(i); c.Crop = Now(c).Crop; double s = Scale(b, c.Crop); int w = Math.Max(1, (int)(c.Crop.Width * s)), h = Math.Max(1, (int)(c.Crop.Height * s)); c.To = new Rectangle(b.X + (b.Width - w) / 2, b.Y + Head + (b.Height - Head - 4 - h) / 2, w, h); }
        // From the page into the game that is shown there, and back.
        Point In(Cell c, Point p) { if (c.To.Width == 0) return new Point(-1, -1); return new Point(c.Crop.X + (int)Math.Floor((p.X - c.To.X) * (double)c.Crop.Width / c.To.Width), c.Crop.Y + (int)Math.Floor((p.Y - c.To.Y) * (double)c.Crop.Height / c.To.Height)); }
        Rectangle Out(Cell c, Rectangle r) { double k = c.To.Width / (double)c.Crop.Width; return new Rectangle(c.To.X + (int)Math.Round((r.X - c.Crop.X) * k), c.To.Y + (int)Math.Round((r.Y - c.Crop.Y) * k), (int)Math.Round(r.Width * k), (int)Math.Round(r.Height * k)); }
        int Under(Point p) { for (int i = 0; i < cells.Length; i++) if (Seen(cells[i]) && Box(i).Contains(p)) return i; return -1; }

        /* ---- frames ---- */
        public override void Step(double dt)
        {
            t += dt; foreach (Cell c in cells)
            {
                if (c.Again > 0) { if (c.Again < 1e8 && (c.Again -= dt) <= 0) Revive(c); c.Dirty = true; continue; } Mode m = Now(c); if (m == null) continue; bool was = m.Live;
                Try(c, delegate { m.Step(dt); }); F(c).Step(dt); string say = ""; if (Now(c) != null) Try(c, delegate { say = Now(c).Brief; }); c.Still += dt; if (was || Now(c) != null && Now(c).Live || F(c).Busy || say != c.Said && c.Name != "MINES" || c.Still > 1) { c.Dirty = true; c.Still = 0; } c.Said = say;
            }
        }
        public override void Lay(List<Hit> hits)
        {
            hits.Add(new Hit { R = new Rectangle(R.Right - 12 - 132, R.Y + 8, 132, 26), Label = ai ? "STOP AI" : "AI PLAYS ALL", Style = 1, Do = delegate { Play(!ai); } });
            for (int i = 0; i < cells.Length; i++)
            {
                Cell c = cells[i]; if (!Seen(c)) continue; int n = i; Rectangle b = Box(i); int x = b.Right - 6 - 76; hits.Add(new Hit { R = new Rectangle(x, b.Y + 4, 76, 22), Label = big == i ? "SMALLER" : "ENLARGE", Do = delegate { Large(n); } }); if (c.Again > 0) { if (!ai || c.Again > 1e8) hits.Add(new Hit { R = new Rectangle(x - 90, b.Y + 4, 84, 22), Label = "TRY AGAIN", Style = 1, Do = delegate { c.Falls = 0; Revive(c); } }); continue; } if (Now(c) == null) continue;
                Fit(c, i); if (ai) continue; Hit go = null; Try(c, delegate { go = Now(c).Next; }); if (go != null) { int w = Math.Max(64, (int)He.Width(go.Label, He.SmallB) + 20); Action act = go.Do; hits.Add(new Hit { R = new Rectangle(x - 6 - w, b.Y + 4, w, 22), Label = go.Label, Style = 1, Do = delegate { Choose(n); Try(c, act); c.Dirty = true; } }); }
                List<Hit> own = new List<Hit>(); Try(c, delegate { Now(c).Lay(own); }); foreach (Hit h in own) { Hit q = h; hits.Add(new Hit { R = Out(c, h.R), Label = c.Name + ":" + h.Label, Do = delegate { Choose(n); Try(c, q.Do); c.Dirty = true; } }); }
            }
        }
        public override void Draw(Graphics g)
        {
            Skin s = He.T; Ink.Text(g, ai ? "The AI plays all four" : "Your games", He.Title, s.Fg, R.X + 14, R.Y + 9); string sub = ai ? "It thinks as long as a person would, and starts again after every game." : ""; float sx = R.X + 14 + He.Width(ai ? "The AI plays all four" : "Your games", He.Title) + 14; if (sub != "" && sx + He.Width(sub, He.Small) < R.Right - 160) Ink.Text(g, sub, He.Small, s.Fg3, sx, R.Y + 15);
            for (int i = 0; i < cells.Length; i++)
            {
                Cell c = cells[i]; if (!Seen(c)) continue; Rectangle b = Box(i); bool on = !ai && i == sel; He.Box(g, b, s.Bg, on ? s.Accent : s.Border); He.Fill(g, s.Surface, b.X + 1, b.Y + 1, b.Width - 2, Head - 1); float x = b.X + 10; Ink.Text(g, c.Name, He.SmallB, on ? s.Accent : s.Fg, x, b.Y + 8); x += He.Width(c.Name, He.SmallB) + 12;
                float end = Host.Buttons.Where(h => h.R.Y == b.Y + 4 && h.R.X >= b.X && h.R.Right <= b.Right).Select(h => (float)h.R.X).DefaultIfEmpty(b.Right).Min() - 8; Mode m = Now(c); string line = "";
                if (c.Again > 0) { string w = "This game stopped" + (ai && c.Again < 1e8 ? ". A new one starts in a moment." : "."); Ink.Text(g, w, He.Prose, s.Fg2, b.X + (b.Width - He.Width(w, He.Prose)) / 2, b.Y + b.Height / 2); continue; } if (m == null) continue;
                Try(c, delegate { line = m.Brief; }); if (end - x > 30) Ink.Text(g, He.Fit(line, He.Small, end - x), He.Small, s.Fg2, x, b.Y + 8); Picture(g, c, i, m);
            }
            foreach (Hit h in Host.Buttons.ToList()) if (h.R.Height == 22 || h.R.Height == 26 && h.R.Y == R.Y + 8) Host.Btn(g, h);
        }
        // The board is drawn at a whole step and then scaled, and only when something on it has changed.
        void Picture(Graphics g, Cell c, int i, Mode m)
        {
            Fit(c, i); int k0 = PixelForm.K, w = c.To.Width * k0, h = c.To.Height * k0, k = w > c.Crop.Width * 1.15 ? 2 : 1; string key = He.Key + w + "x" + h + "x" + k + c.Crop;
            if (c.Dirty || key != c.Skin || c.Large == null) { bool ok = false; Try(c, delegate { Canvas.Fit(ref c.Small, c.Crop.Width * k, c.Crop.Height * k); Canvas.Fit(ref c.Large, w, h); List<Hit> own = new List<Hit>(); m.Lay(own); Point p = Host.Lens == null ? Point.Empty : Host.Mouse; Host.Into(c.Small, m, c.Crop, k, own, own.LastOrDefault(x => x.R.Contains(p)), F(c)); ok = true; }); if (!ok) return; c.Small.To(c.Large); c.Skin = key; c.Dirty = false; }
            Ink.Blit(g, c.Large.B, c.To.X, c.To.Y);
        }

        /* ---- input: to the chosen game, unless the AI plays ---- */
        public override void Press(Point p, MouseButtons b)
        {
            int i = Under(p); if (i < 0) return; if (ai) return; Choose(i); Cell c = cells[i]; c.Dirty = true; if (!c.To.Contains(p) || c.Again > 0) return; pressed = true; Hit go = null; Try(c, delegate { go = c.Mine.Next; }); if (go != null && c.Name == "BLOCKS") { Try(c, go.Do); return; } Try(c, delegate { c.Mine.Press(In(c, p), b); });
        }
        public override void Drag(Point p) { if (ai || cells.Length == 0) return; Cell c = cells[sel]; if (c.Again <= 0) { Try(c, delegate { c.Mine.Drag(In(c, p)); }); if (pressed || c.To.Contains(p)) c.Dirty = true; } }
        public override void Release(Point p, MouseButtons b) { if (ai || !pressed) return; pressed = false; Cell c = cells[sel]; Try(c, delegate { c.Mine.Release(In(c, p), b); }); c.Dirty = true; }
        public override bool Key(Keys k)
        {
            if (k == Keys.Escape && big >= 0) { Large(big); return true; } if (ai || cells.Length == 0) return false; if (k == Keys.Tab) { if (!Host.Repeat) Choose((sel + 1) % 4); return true; } if (k == (Keys.Shift | Keys.Tab)) { if (!Host.Repeat) Choose((sel + 3) % 4); return true; }
            bool used = false; Cell c = cells[sel]; Try(c, delegate { used = c.Mine.Key(k); }); c.Dirty = true; return used;
        }
        public override void KeyUp(Keys k) { if (!ai && cells.Length > 0) { Cell c = cells[sel]; Try(c, delegate { c.Mine.KeyUp(k); }); } }

        public override void Demo(string state)
        {
            Wire(); inside = true; string[] how = { "play", "turn", "one", "slide" }; ai = state != "mine" && state != "new"; for (int i = 0; i < 4; i++) { Cell c = cells[i]; Mode m = ai ? c.Bot = NewBot(c.Name) : c.Mine; m.Quarter = true; int n = i; Host.Aim = F(c); try { if (state != "new") m.Demo(i == 0 && ai ? "ai" : i == 1 && ai ? "watch" : how[n]); } finally { Host.Aim = null; } } if (state == "big") big = 1; if (state == "fail") { cells[2].Again = 4; } sel = 1;
        }

        public static void Tests(Action<string, bool> Is)
        {
            bool old = PixelForm.Motion; PixelForm.Motion = true;
            try
            {
                using (Lounge l = new Lounge(true))
                {
                    Is("games: the games share one tab", l.Tabs.Select(m => m.Name).SequenceEqual(new[] { "ORBIT", "PET", "MUSIC", "TV", "GAMES", "DRAW", "TROPHIES" }) && All.All(n => l.Modes.Any(m => m.Name == n)));
                    l.Go("GAMES"); Games p = (Games)l.Now; p.Enter(); List<Hit> h = new List<Hit>(); p.Lay(h); Is("games: all four are there at once, side by side", p.cells.Length == 4 && Enumerable.Range(0, 4).All(i => p.R.Contains(p.Box(i)) && Enumerable.Range(0, i).All(k => !p.Box(i).IntersectsWith(p.Box(k)))));
                    foreach (Cell c in p.cells) { Rectangle q = new Rectangle(c.Crop.X + 100, c.Crop.Y + 90, 40, 40), o = p.Out(c, q); Point b = p.In(c, new Point(o.X + o.Width / 2, o.Y + o.Height / 2)); Is("games: a click lands in the right place, " + c.Name, q.Contains(b) && Math.Abs(b.X - q.X - 20) < 4 && Math.Abs(b.Y - q.Y - 20) < 4); }
                    Cell tiles = p.cells[3]; Rectangle at = p.Box(3); p.Press(new Point(at.X + 40, at.Y + 60), MouseButtons.Left); string was = tiles.Mine.Brief; bool moved = false; foreach (Keys k in new[] { Keys.Left, Keys.Up, Keys.Right, Keys.Down, Keys.Left, Keys.Up }) { p.Key(k); moved |= tiles.Mine.Brief != was; } Is("games: keys go to the chosen game", p.sel == 3 && moved);
                    string mine = tiles.Mine.Brief; p.Play(true); Is("games: the AI gets boards of its own", p.ai && p.cells.All(c => c.Bot != null && c.Bot != c.Mine) && tiles.Mine.Brief == mine); p.Key(Keys.Left); p.Press(new Point(at.X + 40, at.Y + 60), MouseButtons.Left); System.Diagnostics.Stopwatch w_ = System.Diagnostics.Stopwatch.StartNew(); bool saw0 = false, saw2 = false; for (int i = 0; i < 60 || w_.ElapsedMilliseconds < 12000 && !(saw0 && saw2 && !p.cells[3].Bot.Brief.StartsWith("0 ")); i++) { p.Step(0.05); saw0 |= p.cells[0].Bot.Live; saw2 |= p.cells[2].Bot.Live; System.Threading.Thread.Sleep(4); } Is("games: and leaves mine alone", tiles.Mine.Brief == mine);
                    Is("games: Blocks, Mines and 2048 are played", saw0 && saw2 && p.cells[3].Bot.Brief.StartsWith("0 ") == false && p.Live); Cell bad = p.cells[2]; p.Try(bad, delegate { throw new InvalidOperationException("test"); }); Is("games: one failure stops one game", bad.Again > 0 && p.cells.Count(c => c.Again > 0) == 1); for (int i = 0; i < 90; i++) p.Step(0.05); Is("games: and it comes back", bad.Again <= 0 && bad.Bot != null && bad.Bot.Live);
                    p.Large(1); Is("games: one can fill the page", p.cells.Count(p.Seen) == 1 && p.Key(Keys.Escape) && p.big < 0); p.Play(false); Is("games: stopping brings mine back", !p.ai && tiles.Mine.Brief == mine);
                    p.Leave(); Is("games: a full page is not left small", p.cells.All(c => !c.Mine.Quarter)); l.Go("MINES"); Is("games: back leads here, not out", l.Back() && l.Now == p && !l.Back()); Random r = new Random(5); double[] w = Enumerable.Range(0, 4000).Select(i => Human(r, 1)).ToArray(); Is("games: the pace is that of a person", w.Average() > 0.9 && w.Average() < 1.6 && w.Min() < 0.5 && w.Max() > 3 && w.Max() <= 6); p.Shut();
                }
            }
            catch (Exception e) { Is("games: " + e, false); } finally { PixelForm.Motion = old; }
        }
    }
}
