using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Vizor.Deck
{
    // One page of the Lounge. All sizes are logical pixels; the window does the zoom.
    abstract class Mode
    {
        public Lounge Host;
        public Rectangle R;                                       // the page, in window coordinates
        public abstract string Name { get; }                      // tab label, capitals
        public virtual string Foot { get { return ""; } }         // one line at the bottom left: keys or status
        public virtual bool Live { get { return false; } }        // true while something moves: about 60 frames a second
        public virtual int FrameMs { get { return 15; } }            // milliseconds between two frames while Live
        // How a page uses a bigger window. Scaled: its 760 x 480 grow as a whole. Roomy: it gets a larger R and grows a little. Whole: a larger R at normal size.
        public enum Space { Scaled, Roomy, Whole }
        public virtual Space Fill { get { return Space.Scaled; } }
        public virtual List<Rectangle> Changed { get { return null; } }   // the only parts that look different since the last frame; null when the page cannot say
        public virtual void Fitted() { }                          // R or the zoom has changed
        public virtual void Enter() { }                           // the page became visible
        public virtual void Leave() { }                           // hidden or another page: pause, stop engines and timers
        public virtual void Step(double dt) { }                   // seconds since the last frame, at most 0.1
        public virtual void Lay(List<Hit> hits) { }               // add this frame's buttons
        public abstract void Draw(Graphics g);                    // already clipped to R; draws its own buttons with Host.Btn
        public virtual bool Key(Keys k) { return false; }         // key code with modifiers; true when used
        public virtual void KeyUp(Keys k) { }
        public virtual void Press(Point p, MouseButtons b) { }    // only when no button of the page was hit
        public virtual void Drag(Point p) { }                     // every move, pressed or not
        public virtual void Release(Point p, MouseButtons b) { }
        public virtual void Wheel(int delta) { }
        public virtual void Demo(string state) { }                // invented data for a picture: no network, engine or sound
        public virtual void Shut() { }                            // the app ends
        // Games only: shown as a quarter of the page with all games, or played by the AI on a board of its own.
        public bool Quarter, Bot;
        public virtual Rectangle Crop { get { return R; } }       // the part a small view shows
        public virtual string Brief { get { return ""; } }         // score and state in a few words
        public virtual Hit Next { get { return null; } }          // the button a small view needs now, or nothing
        public virtual void Auto() { }                            // the AI plays from here on, game after game
    }

    // A window for breaks: music, television and games. Unlike the widget it takes the keyboard.
    class Lounge : PixelForm
    {
        public const int Wide = 760, HeadH = 34, TabH = 28, BodyH = 480, FootH = 28, Tall = HeadH + TabH + BodyH + FootH;
        public readonly List<Mode> Modes = new List<Mode>();
        readonly Fx fx = new Fx(); public Fx Fx { get { return Aim ?? fx; } }
        public readonly List<Mode> Tabs;                          // the pages with a tab of their own; the games share one
        public Mode Now { get { return Modes[at]; } }
        bool Played { get { return Games.All.Contains(Now.Name); } }
        public int Tab { get { return Math.Max(0, Tabs.FindIndex(m => m == Now || Played && m is Games)); } }
        public bool Repeat;                                       // the key now given to Key is held down, not pressed again
        public bool Fake;                                         // a picture or a test: nothing is saved
        readonly Timer clock = new Timer(); DateTime last = DateTime.Now; int at; bool inside; double zoom = 1, ox, oy; int own; Bitmap grid; string gridKey = ""; Canvas small, large; double cost;
        Dictionary<string, object> kept; double glide; // where the tab underline is

        protected override bool Typed { get { return true; } }
        protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle &= ~(0x80 | 0x8); c.Style |= 0xC00000 | 0x40000 | 0x20000 | 0x10000 | 0x80000; return c; } }   // a real window to Windows, so it can snap, resize and maximise

        public Lounge(bool fake)
        {
            Fake = fake; TopMost = false; ShowInTaskbar = true; KeyPreview = true; Text = "Vizor Lounge";
            foreach (Mode m in new Mode[] { new Orbit(), new Pet(), new Music(), new Tv(), new Games(), new Blocks(), new Chess(), new Mines(), new Tiles(), new Sketch(), new Trophy() }) { m.Host = this; m.R = new Rectangle(0, HeadH + TabH, Wide, BodyH); Modes.Add(m); }
            Tabs = Modes.Where(m => !Games.All.Contains(m.Name)).ToList(); at = Math.Max(0, Modes.FindIndex(m => m.Name == Str("page", ""))); glide = Tab; MinimumSize = new Size(Wide * 4 / 5 * K, (Tall - 90) * 4 / 5 * K + 90 * K); Size = new Size(Wide * K, Tall * K); BackColor = He.T.Bg; Arrange();
            clock.Interval = 15; clock.Tick += delegate { Tick(); };
        }

        // Without a real border the client area is the window. WinForms would add the border again at every restore.
        // Windows has already put it back where it was, so what WinForms sets while a restore is handled is ignored.
        FormWindowState state; bool handling;
        protected override void SetBoundsCore(int x, int y, int w, int h, BoundsSpecified s) { if (handling && state != FormWindowState.Normal) return; base.SetBoundsCore(x, y, w, h, s); }
        // A page that is slow at this size gets fewer frames, so the widget on the same thread stays quick.
        protected override void OnPaint(PaintEventArgs e) { System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); base.OnPaint(e); cost += (w.Elapsed.TotalMilliseconds - cost) * 0.2; }

        /* ---- the frame: Windows moves, snaps and resizes it, the drawing is ours ---- */
        [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x83 && m.WParam != IntPtr.Zero)   // no title bar and no border; a maximised window hangs over the screen by its border
            {
                if (IsZoomed(Handle)) { Box b = (Box)Marshal.PtrToStructure(m.LParam, typeof(Box)); int x = GetSystemMetrics(32) + GetSystemMetrics(92), y = GetSystemMetrics(33) + GetSystemMetrics(92); b.L += x; b.R -= x; b.T += y; b.B -= y; Marshal.StructureToPtr(b, m.LParam, false); }
                m.Result = IntPtr.Zero; return;
            }
            if (m.Msg == 0x84) { long l = m.LParam.ToInt64(); m.Result = (IntPtr)Zone(PointToClient(new Point((short)(l & 0xFFFF), (short)(l >> 16 & 0xFFFF)))); return; }
            if (m.Msg == 0x86) m.LParam = (IntPtr)(-1);     // do not let Windows paint its own title
            bool outer = !handling && (m.Msg == 0x5 || m.Msg == 0x47); if (outer) handling = true;
            try { base.WndProc(ref m); } finally { if (outer) { handling = false; state = WindowState; } }
            if (m.Msg == 0x232) Remember();
        }
        // 1 page, 2 title bar, 10 to 17 the edges and corners.
        int Zone(Point p)
        {
            int e = 6 * K, w = ClientSize.Width, h = ClientSize.Height;
            if (WindowState == FormWindowState.Normal)
            {
                bool l = p.X < e, r = p.X >= w - e, t = p.Y < e, b = p.Y >= h - e; int c = 14 * K;
                if (t && p.X < c || l && p.Y < c) return 13; if (t && p.X >= w - c || r && p.Y < c) return 14; if (b && p.X < c || l && p.Y >= h - c) return 16; if (b && p.X >= w - c || r && p.Y >= h - c) return 17;
                if (l) return 10; if (r) return 11; if (t) return 12; if (b) return 15;
            }
            return p.Y < HeadH * K && At(p) == null ? 2 : 1;
        }
        void Remember()
        {
            if (Fake || !Visible) return; bool big = WindowState == FormWindowState.Maximized; Rectangle b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            Keep("max", big ? 1 : 0); Keep("x", b.X); Keep("y", b.Y); Keep("w", b.Width); Keep("h", b.Height);
        }
        void Grow() { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; Remember(); }
        void Arrange()
        {
            if (Modes.Count == 0 || WindowState == FormWindowState.Minimized) return; Size s = IsHandleCreated ? ClientSize : Size; W = Math.Max(1, s.Width / K); H = Math.Max(1, s.Height / K);
            int w = W, h = Math.Max(1, H - HeadH - TabH - FootH); double fit = Math.Min(w / (double)Wide, h / (double)BodyH);
            foreach (Mode m in Modes)
            {
                double z = m.Fill == Mode.Space.Whole ? 1 : m.Fill == Mode.Space.Roomy ? fit < 1 ? fit : Math.Max(1, Math.Floor(fit * 0.72 + 0.35)) : fit; if (z > 1 && z - Math.Floor(z) < 0.1) z = Math.Floor(z);   // whole steps are the sharpest
                m.R = m.Fill == Mode.Space.Scaled ? new Rectangle(0, HeadH + TabH, Wide, BodyH) : new Rectangle(0, HeadH + TabH, (int)Math.Ceiling(w / z), (int)Math.Ceiling(h / z));
                if (m != Now) continue; zoom = z; ox = m.Fill == Mode.Space.Scaled ? Math.Floor((w - Wide * z) / 2) : 0; oy = HeadH + TabH + (m.Fill == Mode.Space.Scaled ? Math.Floor((h - BodyH * z) / 2) : 0);
            }
            Now.Fitted(); Fresh(Lay); Invalidate();
        }
        // From a pixel of the window to a point of the page.
        Point ToPage(Point p) { return new Point((int)Math.Floor((p.X / (double)K - ox) / zoom) + Now.R.X, (int)Math.Floor((p.Y / (double)K - oy) / zoom) + Now.R.Y); }
        Rectangle PageBox { get { return Rectangle.FromLTRB((int)(ox * K), (int)(oy * K), (int)Math.Ceiling((ox + Now.R.Width * zoom) * K), (int)Math.Ceiling((oy + Now.R.Height * zoom) * K)); } }
        bool InPage(Point p) { return p.Y >= (HeadH + TabH) * K && p.Y < (H - FootH) * K; }
        protected override Hit At(Point p) { if (Modes.Count == 0) return null; if (InPage(p)) { Point q = ToPage(p); return Hits.Take(own).LastOrDefault(h => h.R.Contains(q)); } p = new Point(p.X / K, p.Y / K); return Hits.Skip(own).LastOrDefault(h => h.R.Contains(p)); }

        /* ---- what is remembered: %APPDATA%\vizor\lounge.json ---- */
        static string File_ { get { return Path.Combine(ConfigStore.DataDir, "lounge.json"); } }
        bool blind;   // could not be read: changes last until Vizor closes, the file stays as it is
        Dictionary<string, object> Kept
        {
            get
            {
                if (kept == null) kept = Fake ? new Dictionary<string, object>() : Disk.Read(File_, out blind);
                return kept;
            }
        }
        public double Num(string key, double other) { object v; try { return Kept.TryGetValue(key, out v) && v != null ? Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture) : other; } catch { return other; } }
        public object Get(string key) { object v; return Kept.TryGetValue(key, out v) ? v : null; }
        public string Str(string key, string other) { object v; return Kept.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : other; }
        public void Keep(string key, object value)
        {
            Kept[key] = value; if (Fake || blind) return;
            try { Disk.Write(File_, J.Text(Kept)); } catch (Exception e) { Log.Write("lounge save: " + e.GetType().Name); }
        }

        /* ---- open, close, switch ---- */
        public void Open()
        {
            if (!Visible)
            {
                Size = new Size(Math.Max(MinimumSize.Width, (int)Num("w", Wide * K)), Math.Max(MinimumSize.Height, (int)Num("h", Tall * K)));
                Rectangle a = Screen.FromPoint(Cursor.Position).WorkingArea; Point p = new Point(a.X + (a.Width - Width) / 2, a.Y + (a.Height - Height) / 2);
                Point was = new Point((int)Num("x", int.MinValue), (int)Num("y", int.MinValue));
                if (Screen.AllScreens.Any(s => Rectangle.Intersect(s.WorkingArea, new Rectangle(was.X, was.Y, Width, HeadH * K)).Width > 200 * K && was.Y >= s.WorkingArea.Y - 8)) p = was;
                Location = p; if (Num("max", 0) > 0) WindowState = FormWindowState.Maximized; Show(); Arrange(); last = DateTime.Now; clock.Start(); inside = true; Now.Enter();
            }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }
        bool asleep;   // minimised: the page rests as if it was left
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e); Arrange(); if (!Visible) return; bool low = WindowState == FormWindowState.Minimized;
            if (low && inside) { asleep = true; inside = false; Now.Leave(); clock.Stop(); } else if (!low && asleep) { asleep = false; inside = true; last = DateTime.Now; clock.Start(); Now.Enter(); }
        }
        public void Away() { if (!Visible) return; Remember(); asleep = false; if (inside) { inside = false; Now.Leave(); } clock.Stop(); Hide(); }
        public void Go(int i)
        {
            if (i == at || i < 0 || i >= Modes.Count) return;
            if (inside) Now.Leave(); Fx.Clear(); at = i; Over = Down = null; Arrange(); if (inside) Now.Enter(); Keep("page", Now.Name); Tick();
        }
        public void Next() { Go(Tabs[(Tab + 1) % Tabs.Count].Name); }
        // Out of a game to the choice of games.
        public bool Back() { if (!Played) return false; Go("GAMES"); return true; }
        // For the page with all games: draws one of them into a picture, with its own buttons and effects.
        public Fx Aim; public bool Mute; public Func<Point, Point> Lens;
        public List<Hit> Buttons { get { return Hits; } }
        public void Into(Canvas c, Mode m, Rectangle crop, int k, List<Hit> own_, Hit over, Fx fx)
        {
            List<Hit> kept_ = Hits.ToList(); Hit o = Over, d = Down; int k0 = K;
            try { Hits.Clear(); Hits.AddRange(own_); Over = over; Down = null; K = k; using (Graphics g = Graphics.FromImage(c.B)) { g.Clear(He.T.Bg); g.ScaleTransform(k, k); g.TranslateTransform(-crop.X, -crop.Y); Px.Prep(g); m.Draw(g); fx.Draw(g); } }
            finally { K = k0; Hits.Clear(); Hits.AddRange(kept_); Over = o; Down = d; }
        }
        public void Go(string name) { Go(Modes.FindIndex(m => m.Name == name)); }
        public bool Shows(string name) { return Visible && Now.Name == name; }
        public void Look() { BackColor = He.T.Bg; Invalidate(); }
        public void Shut() { Away(); foreach (Mode m in Modes) try { m.Shut(); } catch (Exception e) { Log.Write("lounge end: " + e.GetType().Name); } }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.TaskManagerClosing) { e.Cancel = true; Away(); } base.OnFormClosing(e); }

        /* ---- frames ---- */
        void Tick()
        {
            DateTime now = DateTime.Now; double dt = Math.Max(0, Math.Min(0.1, (now - last).TotalSeconds)); last = now; Frame++;
            Now.Step(dt); Fx.Step(dt); int tab = Tab; glide = Motion ? He.Ease(glide, tab, 18, dt) : tab; if (Math.Abs(glide - tab) < 0.005) glide = tab;
            Fresh(Lay); bool live = Now.Live || Fx.Busy || glide != tab; clock.Interval = Fx.Busy || glide != tab ? Math.Min(Now.FrameMs, 30) : live ? Now.FrameMs : 100; if (cost > 8) clock.Interval = Math.Max(clock.Interval, (int)Math.Min(120, cost * 1.5));
            List<Rectangle> few = glide != tab || Fx.Busy ? null : Now.Changed; if (few != null && Frame % 40 != 0) { foreach (Rectangle r in few) Invalidate(new Rectangle((int)((ox + (r.X - Now.R.X) * zoom) * K) - 1, (int)((oy + (r.Y - Now.R.Y) * zoom) * K) - 1, (int)Math.Ceiling(r.Width * zoom * K) + 3, (int)Math.Ceiling(r.Height * zoom * K) + 3)); return; }
            if (glide != tab || Frame % 4 == 0) Invalidate(); else if (live) Invalidate(PageBox);   // the frame around the page rarely changes
        }
        void Lay()
        {
            Now.Lay(Hits); own = Hits.Count;
            for (int i = 0; i < Tabs.Count; i++) { string n = Tabs[i].Name; Hits.Add(new Hit { R = TabAt(i), Label = "tab" + i, Do = delegate { Go(n); } }); } if (Played) Hits.Add(new Hit { R = new Rectangle(148, 4, 92, 26), Label = "back", Do = delegate { Back(); } });
            Hits.Add(new Hit { R = new Rectangle(W - 34, 4, 28, 26), Label = "close", Do = Away });
            Hits.Add(new Hit { R = new Rectangle(W - 64, 4, 28, 26), Label = "grow", Do = Grow }); Hits.Add(new Hit { R = new Rectangle(W - 94, 4, 28, 26), Label = "low", Do = delegate { WindowState = FormWindowState.Minimized; } });
        }
        Rectangle TabAt(int i) { int w = (W - 16) / Tabs.Count; return new Rectangle(8 + i * w, HeadH, w, TabH); }

        /* ---- for the pages ---- */
        public void Btn(Graphics g, Hit h) { Button(g, h); }
        public bool Hot(Hit h) { return h != null && Over != null && Over.R == h.R && Over.Label == h.Label; }
        public Hit Find(string label) { return Hits.FirstOrDefault(h => h.Label == label); }
        public Point Mouse { get { Point p = ToPage(PointToClient(Cursor.Position)); return Lens == null ? p : Lens(p); } }
        public static bool Moves { get { return Motion; } }       // false: skip straight to the end of every animation
        public void Sfx(string name) { if (!Fake && !Mute) Px.Blip(name); }

        public override void Draw(Graphics g)
        {
            Skin t = He.T; g.Clear(t.Bg); if (Now.Fill == Mode.Space.Scaled && (Now.R.Width * zoom < W - 1 || Now.R.Height * zoom < H - HeadH - TabH - FootH - 1)) { GraphicsState q = g.Save(); g.SetClip(new RectangleF((float)ox, (float)oy, (float)(Now.R.Width * zoom), (float)(Now.R.Height * zoom)), CombineMode.Exclude); Grid(g); g.Restore(q); }
            // Pages keep pictures of what is slow to draw, K times as fine as their own pixels, so they are only fast at whole steps.
            // Between two steps the page is drawn at a whole one and the finished picture is scaled.
            GraphicsState st = g.Save(); int k0 = K; double real = zoom * k0; bool whole = Math.Abs(real - Math.Round(real)) < 0.001; Rectangle to = PageBox;
            if (whole)
            {
                g.SetClip(new RectangleF((float)ox, (float)oy, (float)(Now.R.Width * zoom), (float)(Now.R.Height * zoom))); g.TranslateTransform((float)ox, (float)oy); g.ScaleTransform((float)zoom, (float)zoom); g.TranslateTransform(-Now.R.X, -Now.R.Y);
                K = Math.Max(1, (int)Math.Round(real)); try { Now.Draw(g); Fx.Draw(g); } finally { K = k0; }
            }
            else
            {
                int k = real > 1.15 ? 2 : 1; Canvas.Fit(ref small, Now.R.Width * k, Now.R.Height * k); Canvas.Fit(ref large, to.Width, to.Height);
                using (Graphics page = Graphics.FromImage(small.B)) { page.Clear(t.Bg); page.ScaleTransform(k, k); page.TranslateTransform(-Now.R.X, -Now.R.Y); Px.Prep(page); K = k; try { Now.Draw(page); Fx.Draw(page); } finally { K = k0; } }
                small.To(large); g.CompositingMode = CompositingMode.SourceCopy; Ink.Blit(g, large.B, to.X / (float)k0, to.Y / (float)k0);
            }
            g.Restore(st);
            He.Fill(g, t.Muted, 0, 0, W, HeadH); g.SmoothingMode = SmoothingMode.AntiAlias; using (SolidBrush b = new SolidBrush(t.Accent)) g.FillEllipse(b, 14, 14, 6, 6); g.SmoothingMode = SmoothingMode.None;
            float x = Ink.Track(g, "VIZOR", He.MonoB, t.Fg, 30, 9, 1.4f); Ink.Track(g, "LOUNGE", He.Mono, t.Fg3, x + 8, 9, 1.4f);
            Hit bk = Find("back"); if (bk != null) { Color q = Hot(bk) ? t.Accent : t.Fg2; for (int i = 0; i < 5; i++) { He.Fill(g, q, 156 + i, 17 - i, 1, 1); He.Fill(g, q, 156 + i, 17 + i, 1, 1); } Ink.Text(g, "ALL GAMES", He.SmallB, q, 168, 10); }
            Hit c = Find("close"); for (int i = 0; i < 9; i++) { Color k = Hot(c) ? t.Accent : t.Fg2; He.Fill(g, k, W - 25 + i, 13 + i, 1, 1); He.Fill(g, k, W - 17 - i, 13 + i, 1, 1); }
            Hit u = Find("grow"), d = Find("low"); Color uc = Hot(u) ? t.Accent : t.Fg2; bool big = WindowState == FormWindowState.Maximized; int gx = W - 54, gy = 13; He.Fill(g, Hot(d) ? t.Accent : t.Fg2, W - 85, 21, 9, 1);
            if (big) He.Brackets(g, new Rectangle(gx + 2, gy - 1, 8, 8), uc, 8); else He.Brackets(g, new Rectangle(gx, gy, 9, 9), uc, 9); if (big) { He.Fill(g, t.Muted, gx, gy + 2, 7, 7); He.Brackets(g, new Rectangle(gx - 1, gy + 2, 8, 8), uc, 8); }
            He.Fill(g, t.Muted, 0, HeadH, W, TabH); He.Fill(g, t.Border, 0, HeadH, W, 1); He.Fill(g, t.Border, 0, HeadH + TabH - 1, W, 1);
            for (int i = 0; i < Tabs.Count; i++) { string n = Tabs[i].Name; Rectangle r = TabAt(i); Ink.Text(g, n, He.SmallB, i == Tab ? t.Fg : Hot(Find("tab" + i)) ? t.Accent : t.Fg3, r.X + (r.Width - He.Width(n, He.SmallB)) / 2, r.Y + 7); }
            int tw = TabAt(0).Width; He.Fill(g, t.Accent, (float)(8 + glide * tw + 6), HeadH + TabH - 2, tw - 12, 2);
            He.Fill(g, t.Muted, 0, H - FootH, W, FootH); He.Fill(g, t.Border, 0, H - FootH, W, 1); Ink.Text(g, He.Fit(Now.Foot, He.Small, W - 28), He.Small, t.Fg3, 14, H - 21);
            Hud.Edge(g, W, H, t.Accent);
        }

        // The room beside a scaled page: the dot grid of the cockpit, kept as one picture.
        void Grid(Graphics g)
        {
            string key = He.Key + W + "x" + H + "x" + K;
            if (key != gridKey) { if (grid != null) grid.Dispose(); grid = new Bitmap(W * K, H * K, PixelFormat.Format32bppPArgb); gridKey = key; using (Graphics x = Graphics.FromImage(grid)) { x.Clear(He.T.Bg); if (K != 1) x.ScaleTransform(K, K); Px.Prep(x); He.Field(x, W, H, 0, 0, 0); } }
            Ink.Blit(g, grid, 0, 0);
        }

        /* ---- keyboard and mouse ---- */
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            Repeat = (m.LParam.ToInt64() & 0x40000000) != 0;
            if (k == (Keys.Control | Keys.Tab)) { Next(); return true; }
            if (Now.Key(k)) { Invalidate(); return true; }
            if (k == Keys.Escape) { if (!Back()) Away(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }
        protected override void OnKeyUp(KeyEventArgs e) { Now.KeyUp(e.KeyCode); base.OnKeyUp(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (e.Button == MouseButtons.Left && Down != null) return;
            Point p = ToPage(e.Location); if (InPage(e.Location) && Now.R.Contains(p) && At(e.Location) == null) Now.Press(p, e.Button);
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Now.Drag(ToPage(e.Location)); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool page = Down == null; base.OnMouseUp(e); if (page) Now.Release(ToPage(e.Location), e.Button);
        }
        protected override void OnMouseWheel(MouseEventArgs e) { Now.Wheel(e.Delta); base.OnMouseWheel(e); }

        /* ---- a picture of one page: Vizor.exe --lounge out.png theme MODE state ---- */
        public static void Shot(string file, string theme, string mode, string state)
        {
            int w = Wide, h = Tall; string[] at_ = state.Split('@'); if (at_.Length > 1) { w = int.Parse(at_[1].Split('x')[0]); h = int.Parse(at_[1].Split('x')[1]); state = at_[0]; }   // play@1720x1392
            He.Use(theme); K = 1; Hidden = false;
            using (Lounge l = new Lounge(true))
            using (Bitmap b = new Bitmap(w, h)) using (Graphics g = Graphics.FromImage(b))
            {
                l.at = Math.Max(0, l.Modes.FindIndex(m => m.Name == mode)); l.glide = l.Tab; l.MinimumSize = Size.Empty; l.Size = new Size(w, h); l.Arrange(); l.Now.Demo(state); l.Fresh(l.Lay); Px.Prep(g); l.Draw(g); b.Save(file, ImageFormat.Png); l.Now.Shut();
            }
        }
    }

    // Drawing letters is the slow part of a frame, and most words stay the same: they are drawn once and kept as pictures.
    static class Ink
    {
        static readonly Dictionary<string, Bitmap> kept = new Dictionary<string, Bitmap>();
        public static void Text(Graphics g, string s, Font f, Color c, float x, float y)
        {
            if (s == "") return; float k = Scale(g); string key = c.ToArgb() + "|" + f.Name + f.Size + "|" + k + "|" + s; Bitmap b;
            if (!kept.TryGetValue(key, out b))
            {
                if (kept.Count > 500) { foreach (Bitmap o in kept.Values) o.Dispose(); kept.Clear(); }
                b = new Bitmap((int)Math.Ceiling((He.Width(s, f) + 4) * k), (int)Math.Ceiling((f.Size * 1.6 + 4) * k), PixelFormat.Format32bppPArgb);
                using (Graphics n = Graphics.FromImage(b)) { if (k != 1) n.ScaleTransform(k, k); Px.Prep(n); He.Text(n, s, f, c, 1, 1); } kept[key] = b;
            }
            Blit(g, b, (float)Math.Round(x) - 1, (float)Math.Round(y) - 1);
        }
        // Real pixels per unit of drawing.
        public static float Scale(Graphics g) { using (Matrix m = g.Transform) return (float)Math.Round(m.Elements[0], 3); }
        // A picture that is already made of real pixels, one to one.
        public static void Blit(Graphics g, Bitmap b, float x, float y)
        {
            GraphicsState st = g.Save(); using (Matrix m = g.Transform) { float[] e = m.Elements; g.ResetTransform(); g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(b, new Rectangle((int)Math.Round(e[4] + x * e[0]), (int)Math.Round(e[5] + y * e[3]), b.Width, b.Height), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel); } g.Restore(st);
        }
        public static float Track(Graphics g, string s, Font f, Color c, float x, float y, float gap) { foreach (char ch in s) { Text(g, ch.ToString(), f, c, x, y); x += He.Width(ch.ToString(), f) + gap; } return x; }
    }

    // A picture whose pixels can be reached as an array.
    class Canvas
    {
        public readonly Bitmap B; readonly int[] P; readonly int W, H; GCHandle pin;
        Canvas(int w, int h) { W = w; H = h; P = new int[w * h]; pin = GCHandle.Alloc(P, GCHandleType.Pinned); B = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, pin.AddrOfPinnedObject()); }
        public static void Fit(ref Canvas c, int w, int h) { if (c != null && c.W == w && c.H == h) return; if (c != null) { c.B.Dispose(); c.pin.Free(); } c = new Canvas(Math.Max(1, w), Math.Max(1, h)); }
        public static void Free(ref Canvas c) { if (c == null) return; c.B.Dispose(); c.pin.Free(); c = null; }
        // Bilinear, on all cores: GDI+ does this on one and takes a third of a second for a large window.
        public void To(Canvas o)
        {
            int[] s = P, d = o.P; int w = W, h = H, ow = o.W, oh = o.H; int[] xi = new int[ow], xf = new int[ow];
            for (int x = 0; x < ow; x++) { double v = Math.Max(0, Math.Min(w - 1.001, (x + 0.5) * w / ow - 0.5)); xi[x] = (int)v; xf[x] = (int)((v - (int)v) * 256); }
            System.Threading.Tasks.Parallel.For(0, oh, y =>
            {
                double v = Math.Max(0, Math.Min(h - 1.001, (y + 0.5) * h / oh - 0.5)); int y0 = (int)v, fy = (int)((v - y0) * 256), gy = 256 - fy, a = y0 * w, b = Math.Min(h - 1, y0 + 1) * w, n = y * ow;
                for (int x = 0; x < ow; x++)
                {
                    int i = xi[x]; uint p = (uint)s[a + i], q = (uint)s[a + i + 1], r = (uint)s[b + i], t = (uint)s[b + i + 1]; if (p == q && p == r && p == t) { d[n + x] = (int)p; continue; }
                    uint fx = (uint)xf[x], gx = 256 - fx, w0 = gx * (uint)gy >> 8, w1 = fx * (uint)gy >> 8, w2 = gx * (uint)fy >> 8, w3 = 256 - w0 - w1 - w2;
                    uint m = (p & 0xFF00FF) * w0 + (q & 0xFF00FF) * w1 + (r & 0xFF00FF) * w2 + (t & 0xFF00FF) * w3, l = (p >> 8 & 0xFF00FF) * w0 + (q >> 8 & 0xFF00FF) * w1 + (r >> 8 & 0xFF00FF) * w2 + (t >> 8 & 0xFF00FF) * w3;
                    d[n + x] = (int)(m >> 8 & 0xFF00FF | l & 0xFF00FF00);
                }
            });
        }
    }

    // Short effects shared by the pages, in the language of the widget: 1 px shards, closing brackets, sweeps.
    class Fx
    {
        class Bit { public int Kind; public double X, Y, VX, VY, Age, Life, Size, Delay; public Color C; public Rectangle R; }
        readonly List<Bit> bits = new List<Bit>(); readonly Random dice = new Random();
        public bool Busy { get { return bits.Count > 0; } }
        public void Clear() { bits.Clear(); }
        // Shards fly out and fade.
        public void Burst(double x, double y, Color c, int count, double speed)
        {
            if (!PixelForm.Motion) return;
            for (int i = 0; i < count && bits.Count < 900; i++) { double a = dice.NextDouble() * Math.PI * 2, v = speed * (0.35 + 0.65 * dice.NextDouble()); bits.Add(new Bit { X = x, Y = y, VX = Math.Cos(a) * v, VY = Math.Sin(a) * v, C = c, Life = 0.35 + dice.NextDouble() * 0.4, Size = 2 + dice.Next(5) }); }
        }
        // Brackets close in on a rectangle and let go.
        public void Lock(Rectangle r, Color c, double life = 0.7, double delay = 0) { if (PixelForm.Motion) bits.Add(new Bit { Kind = 1, R = r, C = c, Life = life, Delay = delay }); }
        // A bright line runs across a rectangle from left to right, leaving a fading tint.
        public void Sweep(Rectangle r, Color c, double life = 0.45, double delay = 0) { if (PixelForm.Motion) bits.Add(new Bit { Kind = 2, R = r, C = c, Life = life, Delay = delay }); }
        // A ring with degree ticks grows from a point.
        public void Ring(double x, double y, Color c, double radius, double life = 0.6, double delay = 0) { if (PixelForm.Motion) bits.Add(new Bit { Kind = 3, X = x, Y = y, C = c, Size = radius, Life = life, Delay = delay }); }
        public void Step(double dt)
        {
            foreach (Bit b in bits) { if (b.Delay > 0) { b.Delay -= dt; continue; } b.Age += dt; b.X += b.VX * dt; b.Y += b.VY * dt; double drag = Math.Exp(-3.2 * dt); b.VX *= drag; b.VY *= drag; }
            bits.RemoveAll(b => b.Age >= b.Life);
        }
        public void Draw(Graphics g)
        {
            foreach (Bit b in bits)
            {
                if (b.Delay > 0) continue; double u = b.Age / b.Life, fade = 1 - u * u;
                if (b.Kind == 0) { bool flat = Math.Abs(b.VX) > Math.Abs(b.VY); He.Fill(g, He.A(b.C, fade), (float)b.X, (float)b.Y, flat ? (float)b.Size : 1, flat ? 1 : (float)b.Size); }
                else if (b.Kind == 1) { Rectangle r = b.R; int d = (int)Math.Round(18 * (1 - He.Quart(u * 2.2))) + 2; r.Inflate(d, d); He.Brackets(g, r, He.A(b.C, u < 0.6 ? 1 : (1 - u) / 0.4), Math.Max(6, Math.Min(r.Width, r.Height) / 4)); }
                else if (b.Kind == 2) { float x = b.R.X + (float)(b.R.Width * He.Quart(u)); He.Fill(g, He.A(b.C, 0.26 * (1 - u)), b.R.X, b.R.Y, x - b.R.X, b.R.Height); He.Fill(g, He.A(b.C, fade), x - 2, b.R.Y, 2, b.R.Height); }
                else
                {
                    SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; float r = (float)(b.Size * He.Quart(u)) + 1;
                    using (Pen p = new Pen(He.A(b.C, fade), 1.3f)) { g.DrawEllipse(p, (float)b.X - r, (float)b.Y - r, 2 * r, 2 * r); for (int i = 0; i < 24; i++) { double a = i * Math.PI / 12; float o = r + (i % 6 == 0 ? 7 : 3); g.DrawLine(p, (float)(b.X + Math.Cos(a) * r), (float)(b.Y + Math.Sin(a) * r), (float)(b.X + Math.Cos(a) * o), (float)(b.Y + Math.Sin(a) * o)); } }
                    g.SmoothingMode = old;
                }
            }
        }
    }
}
