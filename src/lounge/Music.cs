using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // What is playing on this PC and a picture of its real sound. Sound and titles stay in memory only;
    // both background threads live between Enter and Leave.
    class Music : Mode
    {
        const int B = Spectrum.Bands, SkyH = 364, DeckH = 116, Past = 132, Ring = 104, Big = 124, Small = 88;
        const double Beat = 1 / 60.0;                             // one line of history
        static readonly string[] Views = { "SONAR", "HORIZON" };
        Media media; Ear ear; Track now = new Track { None = true };
        int view; double glide; bool demo;                        // glide: the cover travels between the reticle and the deck
        readonly float[] level = new float[2 * B], peak = new float[2 * B], want = new float[2 * B];
        readonly float[][] past = new float[Past][], shape = new float[Past][]; const int Fine = 200; int head, born; double due, quiet = 9, top = -30, sinceKick;
        double loudL = -99, loudR = -99, hz, balance, lift; string earState = "";
        double age = 9; bool guess; double guessFor, sought, soughtAt, soughtFor; long soughtMark;
        Hit prev, play, next, bar; readonly Hit[] chips = new Hit[2];
        Glass glass; Bitmap coverBig, coverSmall; int coverMade = -1, coverK;

        public Music() { for (int i = 0; i < Past; i++) { past[i] = new float[2 * B]; shape[i] = new float[2 * Fine + 2]; } }
        public override string Name { get { return "MUSIC"; } }
        public override string Foot { get { return now.None ? "V changes the view" : "Space plays or pauses    Left and Right change the song    V changes the view"; } }
        bool Playing { get { return guessFor > 0 ? guess : now.Playing; } }
        public override bool Live { get { return quiet < Past * Beat || glide != view || Lounge.Moves && age < 0.7; } }
        Rectangle Sky { get { return new Rectangle(R.X, R.Y, R.Width, SkyH); } }
        int DeckY { get { return R.Y + SkyH; } }

        public override void Enter()
        {
            view = Math.Max(0, Math.Min(1, (int)Host.Num("music.view", 0))); glide = view;
            if (Host.Fake || media != null) return;
            media = new Media(); ear = new Ear();
        }
        public override void Leave()
        {
            if (media != null) media.Stop(); if (ear != null) ear.Stop(); media = null; ear = null;
            Rest();
        }
        public override void Shut() { Leave(); if (glass != null) glass.Dispose(); glass = null; Drop(); }
        void Drop() { if (coverBig != null) coverBig.Dispose(); if (coverSmall != null) coverSmall.Dispose(); coverBig = coverSmall = null; coverMade = -1; }
        void Rest()
        {
            Array.Clear(level, 0, 2 * B); Array.Clear(peak, 0, 2 * B); foreach (float[] p in past) Array.Clear(p, 0, 2 * B); foreach (float[] p in shape) Array.Clear(p, 0, p.Length);
            quiet = 9; loudL = loudR = -99; hz = 0; balance = lift = 0;
        }

        /* ---- each frame ---- */
        public override void Step(double dt)
        {
            if (media != null) { Track t = media.Now; if (t != null && t != now) Take(t); }
            age += dt; guessFor -= dt; soughtFor -= dt;
            glide = Lounge.Moves ? He.Ease(glide, view, 11, dt) : view; if (Math.Abs(glide - view) < 0.004) glide = view;
            if (ear != null) { earState = ear.State; Sound f = ear.Now; Hear(f != null && ear.Clock.Elapsed.TotalSeconds - f.At < 0.15 ? f : null, dt); }
            else if (!demo) Hear(null, dt);
        }
        void Take(Track t)
        {
            bool song = t.Key != now.Key, art = t.CoverId != now.CoverId; now = t; if (guess == t.Playing) guessFor = 0;
            if (song) { age = 0; guessFor = 0; } if (song || t.Updated != soughtMark) soughtFor = 0;
            if (song && !t.None) Host.Fx.Sweep(new Rectangle(R.X, DeckY + 1, R.Width, DeckH - 1), He.T.Accent);
            if ((song || art) && t.Cover != null) Host.Fx.Lock(CoverAt(), He.T.Accent);
        }
        // Levels rise at once and fall slowly. The scale follows the loudest part, so quiet playback is still readable.
        void Hear(Sound f, double dt)
        {
            if (f != null)
            {
                double max = -120; for (int i = 0; i < 2 * B; i++) max = Math.Max(max, f.Db[i] + Spectrum.Tilt(i % B));
                if (max > -80) top = Math.Max(-45, max > top ? He.Ease(top, max, 6, dt) : Math.Max(max, top - 2 * dt));
                for (int i = 0; i < 2 * B; i++) want[i] = (float)Spectrum.Scale(f.Db[i] + Spectrum.Tilt(i % B), top);
                loudL = Math.Max(f.L, loudL - 30 * dt); loudR = Math.Max(f.R, loudR - 30 * dt); if (Math.Max(f.L, f.R) > -70) hz = f.Hz;
            }
            else { Array.Clear(want, 0, 2 * B); loudL -= 45 * dt; loudR -= 45 * dt; }
            loudL = Math.Max(-99, loudL); loudR = Math.Max(-99, loudR); if (Loud < -70) hz = 0;
            bool any = false; double jump = 0; int at = 0; sinceKick += dt;
            for (int i = 0; i < 2 * B; i++)
            {
                float was = level[i], v = want[i];
                if (Lounge.Moves) v = v > was ? (float)He.Ease(was, v, 45, dt) : Math.Max(v, was - (float)((0.5 + 1.6 * was) * dt));
                if (v < 0.004f) v = 0; level[i] = v; if (v > 0) any = true; if (v - was > jump) { jump = v - was; at = i; }
                peak[i] = Math.Max(v, peak[i] - (float)(0.28 * dt)); if (!Lounge.Moves) peak[i] = v;
            }
            quiet = any ? 0 : quiet + dt;
            balance = He.Ease(balance, Loud < -70 ? 0 : He.Clamp((loudR - loudL) / 24 + 0.5) * 2 - 1, 8, dt); lift = He.Ease(lift, He.Clamp((Loud + 60) / 60), 14, dt);
            due += dt; while (due >= Beat) { due -= Beat; head = (head + 1) % Past; born++; Array.Copy(level, past[head], 2 * B); for (int i = 0; i <= 2 * Fine; i++) shape[head][i] = any ? (float)Ground(level, (i - Fine) / (double)Fine) : 0; }
            // A sudden rise throws sparks from the needle that rose.
            if (jump > 0.16 && level[at] > 0.5 && sinceKick > 0.11 && view == 0 && glide == view && Host != null && Lounge.Moves)
            {
                sinceKick = 0; PointF d = Aim(at); double r = Ring + 8 + level[at] * 40; Host.Fx.Burst(R.X + 380 + d.X * r, R.Y + SkyH / 2 + d.Y * r, He.T.Accent, 6, 120);
            }
        }
        double Loud { get { return Math.Max(loudL, loudR); } }
        // Low notes at the bottom, high ones at the top; the left channel is the left half.
        static PointF Aim(double side, double band) { double a = Math.PI * (0.03 + 0.94 * (band + 0.5) / B); return new PointF((float)(Math.Sin(a) * side), (float)Math.Cos(a)); }
        static PointF Aim(int i) { return Aim(i < B ? -1 : 1, i % B); }

        /* ---- buttons and keys ---- */
        public override void Lay(List<Hit> hits)
        {
            for (int i = 0; i < 2; i++) { int n = i; hits.Add(chips[i] = new Hit { R = ChipAt(i), Label = Views[i], Do = delegate { Show(n); } }); }
            int y = DeckY + 15, x = R.Right - 20;
            hits.Add(next = new Hit { R = new Rectangle(x - 40, y, 40, 34), Off = !now.CanNext, Do = delegate { Send("next"); } });
            hits.Add(play = new Hit { R = new Rectangle(x - 100, y, 54, 34), Style = 1, Off = !now.CanToggle, Do = delegate { Send("toggle"); } });
            hits.Add(prev = new Hit { R = new Rectangle(x - 146, y, 40, 34), Off = !now.CanPrev, Do = delegate { Send("prev"); } });
            bar = null; if (now.CanSeek && now.Len > 0) hits.Add(bar = new Hit { R = Rectangle.Inflate(BarAt(), 0, 5), Label = "seek", Do = delegate { Seek(Host.Mouse.X); } });
        }
        Rectangle ChipAt(int i) { return new Rectangle(R.Right - 98 - (1 - i) * 84, R.Y + 16, 78, 24); }
        void Show(int i) { if (i == view) return; view = i; Host.Keep("music.view", view); if (!Lounge.Moves) glide = view; }
        void Send(string what)
        {
            if (now.None || media == null || what == "toggle" && !now.CanToggle || what == "next" && !now.CanNext || what == "prev" && !now.CanPrev) return;
            if (what == "toggle") { Hold(Where, 1.5); guess = !Playing; guessFor = 1.5; }
            media.Send(what, 0);
        }
        void Seek(int x)
        {
            if (!now.CanSeek || now.Len <= 0) return; Rectangle b = BarAt();
            Hold(He.Clamp((x - b.X) / (double)b.Width) * now.Len, 8); Host.Fx.Ring(b.X + b.Width * sought / now.Len, b.Y + b.Height / 2, He.T.Accent, 14, 0.4); if (media != null) media.Send("seek", sought);
        }
        // Some apps report a new position seconds later; until then the clock runs on from where it was put.
        void Hold(double at, double seconds) { sought = at; soughtAt = Track.Tick(); soughtFor = seconds; soughtMark = now.Updated; }
        double Where { get { return soughtFor > 0 ? sought + (Playing ? Track.Tick() - soughtAt : 0) : now.At(Track.Tick()); } }
        public override bool Key(Keys k)
        {
            if (Host.Repeat && (k == Keys.V || k == Keys.Space || k == Keys.Left || k == Keys.Right)) return true;
            if (k == Keys.V) { Show(1 - view); return true; }
            if (k == Keys.Space) { Send("toggle"); return true; }
            if (k == Keys.Left) { Send("prev"); return true; }
            if (k == Keys.Right) { Send("next"); return true; }
            return false;
        }

        /* ---- the picture ---- */
        Rectangle CoverAt()
        {
            double u = glide, v = 1 - Math.Pow(1 - He.Clamp(u), 3); int size = (int)Math.Round(Big + (Small - Big) * u);
            return new Rectangle((int)Math.Round(R.X + 380 - Big / 2 + (20 - 380 + Big / 2) * v), (int)Math.Round(R.Y + SkyH / 2 - Big / 2 + (SkyH + 14 - SkyH / 2 + Big / 2) * u), size, size);
        }
        Rectangle BarAt() { int x = R.X + 20 + (int)Math.Round((Small + 18) * glide), m = now.Len >= 3600 ? 64 : 46; return new Rectangle(x + m, DeckY + 86, R.Right - 20 - x - 2 * m, 12); }

        public override void Draw(Graphics g)
        {
            Skin t = He.T; if (glass == null || glass.W != R.Width) { if (glass != null) glass.Dispose(); glass = new Glass(R.Width, SkyH); }
            glass.Clear(t.Bg); double s = 1 - He.Clamp(glide * 2), h = He.Clamp(glide * 2 - 1);
            if (s > 0) Sonar(glass, s); if (h > 0) Horizon(glass, h);
            glass.Show(g, R.X, R.Y);
            if (s > 0) Reticle(g, s); if (h > 0) Scales(g, h);
            Readings(g); Deck(g); Cover(g);
        }

        // The dot grid of the cockpit as water: every ring outwards is a moment further back, every direction a pitch.
        struct Mote { public float X, Y, DX, DY, Band, Lag, Fade; public int Side; public bool Main, Cross; }
        static Mote[] motes;
        static Mote[] Motes()
        {
            if (motes != null) return motes; List<Mote> l = new List<Mote>();
            for (int ix = 0; ix * 9 + 9 < 760; ix++) for (int iy = 0; iy * 9 + 9 < SkyH; iy++)
            {
                float x = 9 + ix * 9, y = 9 + iy * 9, dx = x - 380, dy = y - SkyH / 2; double r = Math.Sqrt(dx * dx + dy * dy);
                if (r < Ring + 8 || y < 48 && (x < 150 || x > 560)) continue;
                double a = Math.Acos(dy / r) / Math.PI, far = (r - Ring) / 320;
                l.Add(new Mote { X = x, Y = y, DX = (float)(dx / r), DY = (float)(dy / r), Side = dx < 0 ? 0 : B, Band = (float)Math.Max(0, Math.Min(B - 1.001, (a - 0.03) / 0.94 * B - 0.5)), Lag = (float)((r - Ring) / 210 / Beat), Fade = (float)Math.Max(0.12, 1 - 0.8 * far), Main = ix % 2 == 0 && iy % 2 == 0, Cross = ix % 8 == 2 && iy % 8 == 2 });
            }
            return motes = l.ToArray();
        }
        float[] Ago(int n) { return past[((head - Math.Min(n, Past - 1)) % Past + Past) % Past]; }
        static double Lerp(float[] v, int side, double band)
        {
            band = Math.Max(0, Math.Min(B - 1.001, band)); int i = (int)band; double u = band - i, b = v[side + i], c = v[side + i + 1], a = i > 0 ? v[side + i - 1] : b, d = i < B - 2 ? v[side + i + 2] : c;
            return He.Clamp(b + 0.5 * u * (c - a + u * (2 * a - 5 * b + 4 * c - d + u * (3 * (b - c) + d - a)))); // a smooth curve through the bands
        }
        void Sonar(Glass c, double op)
        {
            Skin t = He.T; Color[] heat = new Color[33]; for (int i = 0; i <= 32; i++) heat[i] = He.Mix(t.Accent, t.Fg, Math.Pow(i / 32.0, 3)); bool still = quiet > Past * Beat;
            foreach (Mote m in Motes())
            {
                double e = 0;
                if (!still)
                {
                    int n = Lounge.Moves ? (int)m.Lag : 0; double u = Lounge.Moves ? m.Lag - n : 0;
                    e = Lerp(Ago(n), m.Side, m.Band) * (1 - u) + Lerp(Ago(n + 1), m.Side, m.Band) * u; e = He.Clamp((e - 0.22) / 0.78); e = e * e * (3 - 2 * e);
                }
                double push = e * 11; float x = m.X + (float)(m.DX * push), y = m.Y + (float)(m.DY * push); double v = e * m.Fade;
                if (m.Main && v < 0.5) { if (m.Cross && e < 0.02) c.Cross((int)m.X, (int)m.Y, t.Grid, 0.24 * op); else c.Dot(x, y, t.Grid, (0.14 + 0.2 * e) * op); }
                if (v > 0.03) { float len = (float)(0.6 + v * 11); c.Line(x, y, x + m.DX * len, y + m.DY * len, heat[(int)(32 * e)], Math.Min(1, v * 1.25) * op); }
            }
            // The needles are the spectrum of this moment, the marks above them its recent peaks.
            for (int side = -1; side <= 1; side += 2) for (int i = 0; i < 2 * B - 1; i++)
            {
                int from = side < 0 ? 0 : B; double e = Lerp(level, from, i / 2.0), p = Lerp(peak, from, i / 2.0); PointF d = Aim(side, i / 2.0); float a = Ring + 3, b = a + 2 + (float)(e * 38); const float cx = 380, cy = SkyH / 2;
                c.Line(cx + d.X * a, cy + d.Y * a, cx + d.X * b, cy + d.Y * b, He.Mix(i % 2 == 0 ? t.Strong : t.Edge, He.Mix(t.Accent, t.Fg, e * e * 0.7), He.Clamp(e * 5)), op * (i % 2 == 0 ? 1 : 0.6));
                if (i % 2 == 0 && p > 0.04) { float q = a + 6 + (float)(p * 38); c.Line(cx + d.X * q - d.Y * 1.6f, cy + d.Y * q + d.X * 1.6f, cx + d.X * q + d.Y * 1.6f, cy + d.Y * q - d.X * 1.6f, t.Fg2, 0.8 * op); }
            }
        }
        double Bass { get { double s = 0; for (int i = 0; i < 9; i++) s = Math.Max(s, Math.Max(level[i], level[B + i])); return s; } }
        void Reticle(Graphics g, double op)
        {
            Skin t = He.T; float cx = R.X + 380, cy = R.Y + SkyH / 2; SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; float r = Ring - 1;
            using (Pen p = new Pen(He.A(t.Accent, 0.55 * op), 1)) using (Pen q = new Pen(He.A(t.Fg3, 0.6 * op), 1))
            {
                RectangleF box = new RectangleF(cx - r, cy - r, 2 * r, 2 * r);
                if (He.Key == "elite") { g.DrawArc(p, box, -62, 124); g.DrawArc(p, box, 118, 124); }
                else if (He.Key == "nasa") g.DrawEllipse(q, box);
                else for (int i = 0; i < 4; i++) g.DrawArc(p, box, i * 90 + 12, 66);
                // The lit arc is how loud each side is now, from the bottom up.
                using (Pen w = new Pen(He.A(t.Accent, op), 2.2f)) { RectangleF inner = RectangleF.Inflate(box, -5, -5); float l = (float)(170 * He.Clamp((loudL + 60) / 60)), k = (float)(170 * He.Clamp((loudR + 60) / 60)); if (l > 1) g.DrawArc(w, inner, 95, l); if (k > 1) g.DrawArc(w, inner, 85, -k); }
            }
            g.SmoothingMode = old; Color c = He.A(t.Fg3, op);
            Mid(g, "16k", c, cx, cy - 84); Mid(g, "40 Hz", c, cx, cy + 70); Mid(g, "L", c, cx - 80, cy - 7); Mid(g, "R", c, cx + 80, cy - 7);
        }
        static void Mid(Graphics g, string s, Color c, float x, float y) { He.Text(g, s, He.Small, c, (int)(x - He.Width(s, He.Small) / 2), y); }

        // The last two seconds as terrain. The front line is now; low notes are the outer walls, high ones the pass between them.
        const int Eye = 128, Near = 334, Rows = 32, Gap = 4, High = 150;
        void Horizon(Glass c, double op)
        {
            Skin t = He.T; int[] roof = new int[c.W]; for (int x = 0; x < c.W; x++) roof[x] = SkyH; bool still = quiet > Past * Beat; int[] ground = new int[65], edge = new int[65]; for (int i = 0; i <= 64; i++) { ground[i] = He.Mix(t.Strong, t.Accent, i / 64.0 * 2.2).ToArgb(); edge[i] = He.Mix(t.Accent, t.Fg, i / 64.0 * 1.3 - 0.3).ToArgb(); }
            for (int iy = 0; 9 + iy * 18 < Eye - 6; iy++) for (int ix = 0; ix < 42; ix++) { int x = 9 + ix * 18, y = 9 + iy * 18; if (y < 48 && (x < 150 || x > 560)) continue; if (ix % 4 == 1 && iy % 4 == 1) c.Cross(x, y, t.Grid, 0.24 * op); else c.Dot(x, y, t.Grid, 0.14 * op); }
            c.Line(0, Eye, c.W, Eye, t.Strong, 0.8 * op);
            float[] ys = new float[c.W]; double wasHalf = 0, wasT = 0; float[] wasV = null; double wasY = 0;
            for (int row = 0; row < (Lounge.Moves ? Rows : 1); row++)
            {
                int ago = row == 0 ? 0 : (row - 1) * Gap + born % Gap + 1; double z = ago / (double)((Rows - 1) * Gap + 1), s = 1 / (1 + z * 3.4), half = 362 * s, y0 = Eye + (Near - Eye) * (s - 0.227 * z) , tall = High * s; float[] v = shape[((head - ago) % Past + Past) % Past];
                double fade = Math.Pow(1 - z, 1.2); int from = Math.Max(1, (int)(380 - half)), to = Math.Min(c.W - 2, (int)(380 + half));
                for (int x = from - 1; x <= to + 1; x++) { double u = (x - 380) / half; ys[x] = (float)(y0 - (still ? 0 : tall * Along(v, u))); }
                // Rails join this line to the one in front of it, hidden behind nearer ground.
                if (wasV != null) for (int k = -10; k <= 10; k++)
                {
                    double u = k / 10.0, e0 = still ? 0 : Along(wasV, u), e1 = still ? 0 : Along(v, u);
                    c.Hidden(380 + u * wasHalf, wasY - High * wasT * e0, 380 + u * half, y0 - tall * e1, roof, He.Mix(t.Strong, t.Accent, (e0 + e1) * 0.6), (0.18 + 0.4 * e1) * fade * op);
                }
                for (int x = from; x <= to; x++)
                {
                    float a = ys[x - 1], b = ys[x], hi = Math.Min(a, b), lo = Math.Max(a, b); double e = He.Clamp((y0 - b) / tall); int end = roof[x];
                    if (hi < end) { double lit = 0.22 + 0.78 * Math.Min(1, e * 1.5); 
                    c.Post(x, hi, lo, end, (row == 0 ? edge : ground)[(int)(e * 64)], (row == 0 ? 1 : lit * fade) * op); roof[x] = Math.Min(end, (int)b); }
                }
                wasV = v; wasHalf = half; wasY = y0; wasT = s;
            }
        }
        static double Along(float[] v, double u) { double k = (He.Clamp((u + 1) / 2)) * 2 * Fine; int i = (int)k; return v[i] + (v[i + 1] - v[i]) * (k - i); }
        // Left and right meet at the highest band, so the last step on each side leans towards their mean.
        static double Ground(float[] v, double u)
        {
            double a = Math.Min(1, Math.Abs(u)), band = (1 - a) * (B - 1), h = Lerp(v, u < 0 ? 0 : B, band); if (a > 0.06) return h; double w = 0.5 * (1 - a / 0.06); return h * (1 - w) + Lerp(v, u < 0 ? B : 0, band) * w;
        }
        void Scales(Graphics g, double op)
        {
            Skin t = He.T; float cx = R.X + 380; Color c = He.A(t.Fg3, op);
            foreach (int side in new[] { -1, 1 })
            {
                foreach (int f in new[] { 40, 100, 400, 1600, 6300 }) { double band = Math.Log(f / 40.0) / Math.Log(400) * B - 0.5, u = 1 - Math.Max(0, band) / (B - 1); float x = (int)(cx + side * u * 362); He.Fill(g, He.A(t.Strong, op), x, R.Y + Near + 5, 1, 4); Mid(g, f >= 1000 ? (f / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k" : f.ToString(), c, Math.Max(R.X + 26, Math.Min(R.Right - 26, x)), R.Y + Near + 12); }
            }
            Mid(g, "16k", c, cx, R.Y + Near + 12);
            // The flight marker climbs with the loudness and drifts to the louder side.
            float mx = (float)(cx + balance * 120), my = (float)(R.Y + Eye - 8 - lift * 74); SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; bool on = Loud > -70;
            for (int i = -5; i <= 5; i++) He.Fill(g, He.A(i == 0 ? t.Fg3 : t.Strong, op), cx + i * 24, R.Y + Eye - (i == 0 ? 7 : 4), 1, i == 0 ? 7 : 4);
            using (Pen p = new Pen(He.A(on ? t.Accent : t.Fg3, op), 1.5f)) { g.DrawEllipse(p, mx - 6, my - 6, 12, 12); g.DrawLine(p, mx - 20, my, mx - 6, my); g.DrawLine(p, mx + 6, my, mx + 20, my); g.DrawLine(p, mx, my - 6, mx, my - 13); }
            g.SmoothingMode = old;
        }
        void Readings(Graphics g)
        {
            Skin t = He.T; int x = R.X + 20, y = R.Y + 14; bool on = Loud > -70; string bad = earState == "none" ? "NO SOUND DEVICE" : "";
            if (bad != "") He.Text(g, bad, He.SmallB, t.Tension, x, y);
            else
            {
                He.Text(g, "LEVEL", He.Small, t.Fg3, x, y); He.Text(g, on ? Math.Round(Loud).ToString("0", CultureInfo.InvariantCulture) + " dB" : "silent", He.SmallB, on ? t.Fg : t.Fg3, x + 44, y);
                He.Text(g, "PEAK", He.Small, t.Fg3, x, y + 16); He.Text(g, hz > 0 ? Pitch(hz) : "none", He.SmallB, hz > 0 ? t.Fg : t.Fg3, x + 44, y + 16);
            }
            for (int i = 0; i < 2; i++)
            {
                if (chips[i] == null) continue; Rectangle r = ChipAt(i); bool hot = Host.Hot(chips[i]), me = view == i;
                He.Box(g, r, me ? t.Focus : t.Surface, me || hot ? t.Accent : t.Strong); He.Text(g, Views[i], He.SmallB, me ? t.Fg : hot ? t.Accent : t.Fg3, r.X + (int)((r.Width - He.Width(Views[i], He.SmallB)) / 2), r.Y + 5);
            }
        }
        static string Pitch(double f) { return f >= 1000 ? (f / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " kHz" : Math.Round(f).ToString("0", CultureInfo.InvariantCulture) + " Hz"; }

        void Deck(Graphics g)
        {
            Skin t = He.T; int y = DeckY, x = R.X + 20 + (int)Math.Round((Small + 18) * glide), w = R.Right - 20 - 146 - 18 - x; double ms = Lounge.Moves && !demo ? age * 1000 : 1e9;
            He.Fill(g, t.Surface, R.X, y, R.Width, DeckH); He.Fill(g, t.Border, R.X, y, R.Width, 1);
            string title = now.None ? now.Missing ? "Song details are not available" : "Nothing is playing" : now.Title == "" ? "Untitled" : now.Title;
            string by = now.None ? now.Missing ? "This Windows version does not share them. The visuals still work." : "Start a song in a browser or a music app. It shows up here." : now.Artist;
            string from = now.None ? "" : now.Album;
            Say(g, title, 0, now.None ? t.Fg2 : t.Fg, x, y + 12, w, ms, 0); Say(g, by, 1, t.Fg2, x, y + 38, w, ms, 60);
            if (!now.None)
            {
                string app = Text.Clean(now.App) + (Playing ? "" : ", paused"); float ax = x; app = Text.Cut(app, Text.Pick(app, 2), 200); He.Text(g, app, Text.Pick(app, 2), Playing ? t.Accent : t.Fg3, ax, y + 60); ax += He.Width(app, Text.Pick(app, 2)) + 12;
                if (from != "") Say(g, from, 2, t.Fg3, ax, y + 60, x + w - ax, ms, 120);
            }
            Icon(g, prev, "prev"); Icon(g, play, Playing ? "pause" : "play"); Icon(g, next, "next");
            Rectangle b = BarAt(); if (now.None) return;
            if (now.Len <= 0) { He.Text(g, "No length given", He.Small, t.Fg3, x, b.Y - 1); return; }
            double at = Math.Min(now.Len, Where); string a = Time(at), z = Time(now.Len); He.Text(g, a, He.Small, t.Fg2, x, b.Y - 1); He.Text(g, z, He.Small, t.Fg3, R.Right - 20 - He.Width(z, He.Small), b.Y - 1);
            int n = b.Width / 4, on = (int)(at / now.Len * (n - 1)); bool over = Host.Hot(bar); int mouse = over ? Math.Max(0, Math.Min(n - 1, (Host.Mouse.X - b.X) / 4)) : -1;
            for (int i = 0; i < n; i++) { bool tall = i % 10 == 0; He.Fill(g, i < on ? He.A(t.Accent, 0.85) : over && i <= mouse ? t.Fg3 : t.Strong, b.X + i * 4, b.Y + (tall ? 2 : 4), 1, tall ? 8 : 4); }
            He.Fill(g, t.Fg, b.X + on * 4 - 1, b.Y, 3, 12);
            if (over) { string to = Time(He.Clamp((Host.Mouse.X - b.X) / (double)b.Width) * now.Len); float tw = He.Width(to, He.Small) + 10; int tx = (int)Math.Min(b.Right - tw, b.X + mouse * 4 - tw / 2); He.Box(g, new Rectangle(tx, b.Y - 21, (int)tw, 18), t.Bg, t.Accent); He.Text(g, to, He.Small, t.Fg, tx + 5, b.Y - 19); }
        }
        static void Say(Graphics g, string s, int size, Color c, float x, float y, float w, double ms, double delay)
        {
            if (w < 20) return; s = Text.Clean(s); Font f = Text.Pick(s, size); s = Text.Cut(s, f, w); if (!Text.Own(f)) y -= size == 0 ? 3 : 2;
            if (Text.Own(f)) He.Print(g, s, f, c, He.T.Accent, x, y, ms, delay, 260); else if (ms > delay) He.Text(g, s, f, c, x, y);
        }
        internal static string Time(double s) { int n = (int)Math.Max(0, s); return n >= 3600 ? string.Format("{0}:{1:00}:{2:00}", n / 3600, n / 60 % 60, n % 60) : string.Format("{0}:{1:00}", n / 60, n % 60); }
        void Icon(Graphics g, Hit h, string kind)
        {
            if (h == null) return; Host.Btn(g, h); Color c = h.Off ? He.A(He.T.Fg3, 0.6) : h.Style == 1 ? He.T.Invert : He.T.Fg; float x = h.R.X + h.R.Width / 2, y = h.R.Y + h.R.Height / 2;
            if (kind == "pause") { He.Fill(g, c, x - 5, y - 6, 3, 12); He.Fill(g, c, x + 2, y - 6, 3, 12); return; }
            SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(c))
                if (kind == "play") g.FillPolygon(b, new[] { new PointF(x - 4, y - 7), new PointF(x + 7, y), new PointF(x - 4, y + 7) });
                else { int s = kind == "next" ? 1 : -1; g.FillPolygon(b, new[] { new PointF(x - 5 * s, y - 6), new PointF(x + 4 * s, y), new PointF(x - 5 * s, y + 6) }); g.FillRectangle(b, s > 0 ? x + 4 : x - 6, y - 6, 2, 12); }
            g.SmoothingMode = old;
        }

        void Cover(Graphics g)
        {
            Skin t = He.T; Rectangle r = CoverAt(); int k = PixelForm.K;
            if (now.Cover != null)
            {
                if (coverMade != now.CoverId || coverK != k) { Drop(); coverBig = Media.Square(now.Cover, Big * k); coverSmall = Media.Square(now.Cover, Small * k); coverMade = now.CoverId; coverK = k; }
                InterpolationMode was = g.InterpolationMode; if (glide != 0 && glide != 1) g.InterpolationMode = InterpolationMode.Bilinear; g.DrawImage(glide > 0.5 ? coverSmall : coverBig, r); g.InterpolationMode = was;
            }
            else
            {
                // No picture: a quiet target, never a made-up one.
                He.Box(g, r, t.Muted, t.Border); int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2; Color c = now.None ? t.Strong : t.Fg3;
                SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
                using (Pen p = new Pen(c, 1.5f)) using (SolidBrush b = new SolidBrush(c)) { g.FillEllipse(b, cx - 12, cy + 6, 9, 7); g.FillEllipse(b, cx + 4, cy + 3, 9, 7); g.DrawLines(p, new[] { new PointF(cx - 4, cy + 9), new PointF(cx - 4, cy - 12), new PointF(cx + 12, cy - 15), new PointF(cx + 12, cy + 6) }); g.DrawLine(p, cx - 4, cy - 7, cx + 12, cy - 10); }
                g.SmoothingMode = old;
            }
            Rectangle o = r; int d = 4 + (int)Math.Round(Bass * 7 * (1 - glide)); o.Inflate(d, d); He.Brackets(g, o, He.A(t.Accent, 0.5 + 0.5 * Bass), 12);
        }

        /* ---- pictures: invented songs and an invented sound that goes through the real analysis ---- */
        public override void Demo(string state)
        {
            demo = true; age = 9; view = state.StartsWith("horizon") ? 1 : 0; glide = state == "switch" ? 0.6 : view;
            now = new Track { Title = "Night Approach", Artist = "Glass Meridian", Album = "Low Orbit Sessions", App = "YouTube Music", Playing = true, CanPrev = true, CanNext = true, CanToggle = true, CanSeek = true, Pos = 97, Len = 254, Stamp = Track.Tick(), Rate = 0, Cover = Art(), CoverId = 1, Key = "demo" };
            if (state.EndsWith("none") || state == "old") { now = new Track { None = true, Missing = state == "old" }; }
            if (state.EndsWith("japanese")) { now.Title = "\u591c\u9593\u98db\u884c \u2014 Night Flight"; now.Artist = "\u30ac\u30e9\u30b9\u306e\u5b50\u5348\u7dda"; now.Album = "\u4f4e\u8ecc\u9053\u30bb\u30c3\u30b7\u30e7\u30f3"; }
            if (state.EndsWith("korean")) { now.Title = "\ubc24\ud558\ub298 \uc544\ub798 (feat. \u0e1f\u0e49\u0e32)"; now.Artist = "\uc720\ub9ac \uc790\uc624\uc120"; now.Album = "\uc800\uada4\ub3c4"; }
            if (state.EndsWith("long")) { now.Title = "An Extremely Long Live Recording Title That Never Seems To End (Remastered Anniversary Edition) [Official Video]"; now.Artist = "The Glass Meridian Orchestra with Somebody and Somebody Else and Everybody"; now.Album = "Low Orbit Sessions, Volume Twelve, Complete and Unabridged"; now.Len = 7384; now.Pos = 5230; }
            if (state.EndsWith("nocover")) { now.Cover = null; now.CoverId = 0; now.CanPrev = false; now.CanSeek = false; now.Album = ""; now.App = "Chrome"; now.Len = 0; }
            if (state.EndsWith("paused")) now.Playing = false;
            if (state == "nodevice") earState = "none";
            if (state.EndsWith("paused") || state.EndsWith("none") || state == "nodevice" || state == "old") return;
            Pretend(3.02);
        }
        void Pretend(double seconds)
        {
            const int rate = 48000; Spectrum s = new Spectrum(rate); Random dice = new Random(7); double hiss = 0; int hop = rate / 60;
            double[] chord = { 110, 164.8, 220, 277.2, 329.6, 440, 659.3, 880, 1318.5, 2637 };
            for (int i = 0; i < seconds * rate; i++)
            {
                double t = i / (double)rate, beat = t % 0.5, off = (t + 0.25) % 0.5, l = 0, r = 0, kick = Math.Sin(2 * Math.PI * (48 * beat + 7 * (1 - Math.Exp(-beat * 28)))) * Math.Exp(-beat * 9) * 0.6;
                for (int k = 0; k < chord.Length; k++) { double a = 0.10 / (1 + k * 0.45) * (0.55 + 0.45 * Math.Sin(t * (1.1 + k * 0.37) + k)); double v = a * Math.Sin(2 * Math.PI * chord[k] * t); l += v * (0.5 + 0.5 * Math.Sin(k * 2.1)); r += v * (0.5 + 0.5 * Math.Cos(k * 1.7)); }
                double noise = dice.NextDouble() * 2 - 1, hat = (noise - hiss) * Math.Exp(-off * 26) * 0.09; hiss = noise; double clap = noise * Math.Exp(-((t + 0.5) % 1) * 15) * 0.09;
                s.Feed((float)(l + kick + hat * 0.6 + clap), (float)(r + kick + hat + clap * 0.8)); if (i % hop == hop - 1) Hear(s.Read(), 1 / 60.0);
            }
        }
        static Bitmap Art()
        {
            Bitmap b = new Bitmap(264, 264); using (Graphics g = Graphics.FromImage(b)) using (LinearGradientBrush sky = new LinearGradientBrush(new Rectangle(0, 0, 264, 264), Px.C(0x1B1440), Px.C(0xE0556B), 90f))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.FillRectangle(sky, 0, 0, 264, 264); using (SolidBrush s = new SolidBrush(Px.C(0xFFD9A0))) g.FillEllipse(s, 82, 76, 100, 100);
                using (SolidBrush s = new SolidBrush(Px.C(0x140F2B))) { g.FillPolygon(s, new[] { new Point(0, 264), new Point(0, 186), new Point(70, 140), new Point(128, 190), new Point(190, 150), new Point(264, 200), new Point(264, 264) }); }
                using (Pen p = new Pen(Color.FromArgb(120, 255, 255, 255), 2)) for (int i = 0; i < 5; i++) g.DrawLine(p, 0, 206 + i * 12, 264, 206 + i * 12);
            }
            return b;
        }

        public static void Tests(Action<string, bool> Is)
        {
            Func<double, double, double, Sound> tone = (f, l, r) => { Spectrum s = new Spectrum(48000); for (int i = 0; i < 9000; i++) { double v = Math.Sin(2 * Math.PI * f * i / 48000); s.Feed((float)(v * l), (float)(v * r)); } return s.Read(); };
            Func<float[], int, int> loudest = (d, from) => { int b = 0; for (int i = 0; i < B; i++) if (d[from + i] > d[from + b]) b = i; return b; };
            bool right = true; foreach (double f in new[] { 60.0, 110, 440, 900, 3000, 12000 }) { Sound s = tone(f, 0.5, 0.5); int want = (int)(Math.Log(f / 40) / Math.Log(400) * B); if (Math.Abs(loudest(s.Db, 0) - want) > 1 || Math.Abs(s.Hz - f) > Math.Max(3, f * 0.01)) right = false; }
            Is("music: a tone lands in its own band", right);
            Sound one = tone(440, 0.5, 0); int at = loudest(one.Db, 0); Is("music: left and right stay apart", one.Db[at] > -8 && one.Db[at] < -5 && one.Db[B + at] < -80 && one.L > -10 && one.R < -90);
            Sound hush = new Spectrum(48000).Read(); Is("music: silence is empty", hush.Db.All(d => d < -100) && hush.Hz == 0);
            Is("music: other sample rates", Math.Abs(ToneAt(44100) - 440) < 4 && Math.Abs(ToneAt(192000) - 440) < 4);
            Is("music: scale", Spectrum.Scale(-20, -20) == 1 && Spectrum.Scale(-200, -20) == 0 && Spectrum.Scale(-40, -20) < Spectrum.Scale(-30, -20));
            float[] o = new float[4]; Ear.Decode(new byte[] { 0, 64, 0, 192, 0, 0, 0, 0 }, 2, 2, 16, false, o); bool ok = o[0] == 0.5f && o[1] == -0.5f && o[2] == 0;
            Ear.Decode(new byte[] { 0, 0, 64, 0, 0, 192 }, 1, 2, 24, false, o); ok &= o[0] == 0.5f && o[1] == -0.5f; Ear.Decode(BitConverter.GetBytes(0.25f), 1, 1, 32, true, o); ok &= o[0] == 0.25f && o[1] == 0.25f;
            Ear.Decode(BitConverter.GetBytes(float.NaN), 1, 1, 32, true, o); Is("music: sample formats", ok && o[0] == 0);
            Is("music: app names", Media.App("Chrome") == "Chrome" && Media.App("Chrome._crx_cinhimbnkkaeohfgghhklpknlkffjgod") == "YouTube Music" && Media.App("Spotify.exe") == "Spotify" && Media.App("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify") == "Spotify" && Media.App("MSEdge") == "Edge" && Media.App("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic") == "Media Player" && Media.App("C:\\x\\foobar2000.exe") == "foobar2000" && Media.App("308046B0AF4A39CB") == "Firefox" && Media.App("") == "Unknown app");
            Is("music: the playing session wins", Media.Choose(new[] { false, true }, 0) == 1 && Media.Choose(new[] { true, true }, 1) == 1 && Media.Choose(new[] { false, false }, 1) == 1 && Media.Choose(new[] { false, false }, -1) == 0 && Media.Choose(new bool[0], 0) == -1);
            Track t = new Track { Pos = 10, Len = 30, Rate = 1, Playing = true, Stamp = 100 }; Is("music: position runs on and stops at the end", t.At(105) == 15 && t.At(500) == 30); t.Playing = false; Is("music: a paused song stands still", t.At(105) == 10);
            Is("music: times", Time(0) == "0:00" && Time(254.9) == "4:14" && Time(7384) == "2:03:04" && Time(-3) == "0:00");
            Is("music: fonts by script", Text.Own(Text.Pick("Caf\u00e9 \u2014 it\u2019s", 0)) && Text.Pick("\u30ac\u30e9\u30b9", 0).Name.StartsWith("Yu Gothic") && Text.Pick("\ubc24", 1).Name.StartsWith("Malgun") && !Text.Own(Text.Pick("\u041d\u043e\u0447\u044c", 0)));
            string cut = Text.Cut(new string('x', 5000), He.Title, 200); Is("music: long titles are cut", cut.EndsWith("...") && He.Width(cut, He.Title) <= 200); string em = Text.Cut(string.Concat(Enumerable.Repeat("\U0001F3B5", 60)), Text.Pick("\U0001F3B5", 0), 100); Is("music: emoji are not cut in half", !char.IsHighSurrogate(em[em.Length - 4]));
            Is("music: control characters are removed", Text.Clean("a\u202Eb\nc\0") == "ab c");
            using (Lounge h = new Lounge(true))
            {
                Music m = (Music)h.Modes.First(x => x is Music); List<Hit> hits = new List<Hit>(); m.Enter(); Is("music: a picture never listens", m.ear == null && m.media == null);
                m.Step(0.02); m.age = 9; Is("music: still at rest", !m.Live); m.Lay(hits); Is("music: buttons are off without a song", m.prev.Off && m.play.Off && m.next.Off && m.bar == null);
                m.Pretend(0.6); Is("music: moves with sound", m.Live && m.level.Max() > 0.5f); for (int i = 0; i < 400; i++) m.Hear(null, 0.016); Is("music: silence settles to rest", !m.Live && m.level.All(v => v == 0) && m.past.All(p => p.All(v => v == 0)));
                m.Demo("nocover"); hits.Clear(); m.Lay(hits); Is("music: buttons follow what the app allows", m.prev.Off && !m.next.Off && m.bar == null); m.Hold(50, 1.5); m.guess = false; m.guessFor = 1; bool stay = Math.Abs(m.Where - 50) < 0.01; Track late = new Track { Key = "demo", Pos = 3, Len = 254, Updated = 0 }; m.Take(late); stay &= m.soughtFor > 0; m.Take(new Track { Key = "demo", Pos = 51, Len = 254, Updated = 9 }); Is("music: a seek holds until the app reports it", stay && Math.Abs(m.Where - 51) < 0.01); m.Shut();
            }
        }
        static double ToneAt(int rate) { Spectrum s = new Spectrum(rate); for (int i = 0; i < rate / 2; i++) { float v = (float)Math.Sin(2 * Math.PI * 440 * i / rate); s.Feed(v, v); } return s.Read().Hz; }

        /* ---- words in any script ---- */
        static class Text
        {
            static readonly Dictionary<string, Font> made = new Dictionary<string, Font>();
            static readonly float[] Px_ = { 18, 13, 12 };
            public static string Clean(string s)
            {
                StringBuilder b = new StringBuilder(); foreach (char c in s ?? "") { UnicodeCategory k = char.GetUnicodeCategory(c); if (c == '\n' || c == '\t' || c == '\r') b.Append(' '); else if (k != UnicodeCategory.Control && (k != UnicodeCategory.Format || c == '\u200D' || c == '\u200C')) b.Append(c); }
                return b.ToString().Trim();
            }
            static bool Has(char c) { return c >= ' ' && c < 0x7F || c >= 0xA0 && c <= 0x17F || c >= 0x1EA0 && c <= 0x1EF9 || c == 0x2013 || c == 0x2014 || c >= 0x2018 && c <= 0x201A || c >= 0x201C && c <= 0x201E || c >= 0x2020 && c <= 0x2022 || c == 0x2026 || c == 0x20AC || c == 0x2122; }
            public static bool Own(Font f) { return f == He.Title || f == He.Prose || f == He.Small; }
            public static Font Pick(string s, int size)
            {
                if (s.All(Has)) return size == 0 ? He.Title : size == 1 ? He.Prose : He.Small;
                string f = s.Any(c => c >= 0x3040 && c <= 0x30FF) ? "Yu Gothic UI" : s.Any(c => c >= 0xAC00 && c <= 0xD7A3 || c >= 0x1100 && c <= 0x11FF) ? "Malgun Gothic" : s.Any(c => c >= 0x3400 && c <= 0x9FFF) ? "Microsoft YaHei UI" : s.Any(c => c >= 0x0E00 && c <= 0x0EFF) ? "Leelawadee UI" : s.Any(c => c >= 0x0900 && c <= 0x0DFF) ? "Nirmala UI" : "Segoe UI";
                Font r; if (!made.TryGetValue(f + size, out r)) made[f + size] = r = new Font(f, Px_[size], size == 0 ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); return r; // Windows picks a stand-in when the font is not installed
            }
            public static string Cut(string s, Font f, float w)
            {
                if (s.Length > 400) s = s.Substring(0, char.IsHighSurrogate(s[399]) ? 399 : 400); if (He.Width(s, f) <= w) return s;
                int[] at = StringInfo.ParseCombiningCharacters(s); int lo = 0, hi = at.Length - 1; while (lo < hi) { int m = (lo + hi + 1) / 2; if (He.Width(s.Substring(0, at[m]) + "...", f) <= w) lo = m; else hi = m - 1; }
                return s.Substring(0, at[lo]).TrimEnd() + "...";
            }
        }
    }

    // A small canvas for thousands of soft dots and lines a frame; GDI+ is too slow for that.
    class Glass : IDisposable
    {
        public readonly int W, H; readonly int[] px, blank; Color blankOf; readonly Bitmap map;
        public Glass(int w, int h) { W = w; H = h; px = new int[w * h]; blank = new int[w * h]; map = new Bitmap(w, h, PixelFormat.Format32bppPArgb); }
        public void Dispose() { map.Dispose(); }
        public void Clear(Color c) { if (c != blankOf) { blankOf = c; int v = c.ToArgb(); for (int i = 0; i < blank.Length; i++) blank[i] = v; } Buffer.BlockCopy(blank, 0, px, 0, px.Length * 4); }
        void Add(int x, int y, Color c, double a) { Add(x, y, c.ToArgb(), a); }
        void Add(int x, int y, int c, double a)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return; int k = (int)(a * 256); if (k <= 0) return; if (k > 256) k = 256; int i = y * W + x, o = px[i], r = o >> 16 & 255, g = o >> 8 & 255, b = o & 255;
            r += ((c >> 16 & 255) - r) * k >> 8; g += ((c >> 8 & 255) - g) * k >> 8; b += ((c & 255) - b) * k >> 8; px[i] = -16777216 | r << 16 | g << 8 | b;
        }
        public void Dot(float x, float y, Color c, double a) { int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y); double u = x - ix, v = y - iy; Add(ix, iy, c, a * (1 - u) * (1 - v)); if (u > 0) Add(ix + 1, iy, c, a * u * (1 - v)); if (v > 0) Add(ix, iy + 1, c, a * (1 - u) * v); if (u > 0 && v > 0) Add(ix + 1, iy + 1, c, a * u * v); }
        public void Cross(int x, int y, Color c, double a) { for (int i = -2; i <= 2; i++) { Add(x + i, y, c, a); if (i != 0) Add(x, y + i, c, a); } }
        public void Line(float x0, float y0, float x1, float y1, Color tint, double a)
        {
            int c = tint.ToArgb(); float dx = x1 - x0, dy = y1 - y0; bool flat = Math.Abs(dx) >= Math.Abs(dy); int n = Math.Max(1, (int)Math.Round(flat ? Math.Abs(dx) : Math.Abs(dy)));
            for (int i = 0; i < n; i++)
            {
                float u = (i + 0.5f) / n, x = x0 + dx * u, y = y0 + dy * u;
                if (flat) { int iy = (int)Math.Floor(y); double v = y - iy; Add((int)x, iy, c, a * (1 - v)); Add((int)x, iy + 1, c, a * v); } else { int ix = (int)Math.Floor(x); double v = x - ix; Add(ix, (int)y, c, a * (1 - v)); Add(ix + 1, (int)y, c, a * v); }
            }
        }
        // One column of a curve, drawn only above the nearer ground.
        public void Post(int x, float hi, float lo, int end, int c, double a)
        {
            int y0 = Math.Max(0, (int)hi), y1 = (int)lo + 1;
            for (int y = y0; y <= y1 && y < end; y++) { double cover = Math.Min(1, Math.Min(y + 1 - hi, lo + 1 - y)); if (cover > 0) Add(x, y, c, a * cover); }
        }
        public void Hidden(double x0, double y0, double x1, double y1, int[] roof, Color tint, double a)
        {
            int c = tint.ToArgb(), n = Math.Max(1, (int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0))); for (int i = 0; i < n; i++) { double u = (i + 0.5) / n; int x = (int)(x0 + (x1 - x0) * u), y = (int)(y0 + (y1 - y0) * u); if (x >= 0 && x < W && y < roof[x]) Add(x, y, c, a); }
        }
        public void Show(Graphics g, int x, int y)
        {
            BitmapData d = map.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb); Marshal.Copy(px, 0, d.Scan0, px.Length); map.UnlockBits(d);
            CompositingMode was = g.CompositingMode; g.CompositingMode = CompositingMode.SourceCopy; g.DrawImage(map, new Rectangle(x, y, W, H), 0, 0, W, H, GraphicsUnit.Pixel); g.CompositingMode = was;
        }
    }

    // One moment of sound: decibels per band (left, then right), loudness of each side, strongest pitch.
    class Sound { public float[] Db; public double L = -99, R = -99, Hz, At; }

    // The last samples of both channels, and their spectrum in bands that are evenly spaced to the ear.
    class Spectrum
    {
        public const int Bands = 40; const double Low = 40, Span = 400; // 40 Hz to 16 kHz
        readonly int rate, big; readonly float[] l, r; int at; readonly Fft fine, fast;
        public Spectrum(int rate) { this.rate = rate; big = 4096; while (rate / (double)big > 14) big *= 2; l = new float[big]; r = new float[big]; fine = new Fft(big); fast = new Fft(big / 2); }
        public void Feed(float a, float b) { l[at] = a; r[at] = b; at = (at + 1) & (big - 1); }
        public void Clear() { Array.Clear(l, 0, big); Array.Clear(r, 0, big); }
        public static double Mid(int band) { return Low * Math.Pow(Span, (band + 0.5) / Bands); }
        static readonly double[] tilt = Enumerable.Range(0, Bands).Select(b => Math.Log(Mid(b) / 1000, 2) * 3.5).ToArray();
        public static double Tilt(int band) { return tilt[band]; }  // music is weaker the higher it gets; this evens it out
        public static double Scale(double db, double top) { return He.Clamp((db - top + 48) / 48); }
        public Sound Read()
        {
            Sound s = new Sound { Db = new float[2 * Bands] }; fine.Run(l, r, at); fast.Run(l, r, at);
            for (int b = 0; b < Bands; b++)
            {
                double f0 = Low * Math.Pow(Span, b / (double)Bands), f1 = Low * Math.Pow(Span, (b + 1.0) / Bands); Fft f = f0 < 500 ? fine : fast; double k0 = f0 * f.N / rate, k1 = f1 * f.N / rate;
                for (int side = 0; side < 2; side++) { double[] m = side == 0 ? f.L : f.R; s.Db[side * Bands + b] = (float)Db(Peak(m, k0, k1)); }
            }
            double el = 0, er = 0; int n = big / 2; for (int i = 1; i <= n; i++) { float a = l[(at - i) & (big - 1)], b = r[(at - i) & (big - 1)]; el += a * a; er += b * b; } s.L = Math.Max(-99, Db(Math.Sqrt(el / n))); s.R = Math.Max(-99, Db(Math.Sqrt(er / n)));
            int best = 0; double top = 1e-5; for (int k = 2; k < big / 2 - 1 && k * (double)rate / big < 16000; k++) { double v = fine.L[k] + fine.R[k]; if (v > top) { top = v; best = k; } }
            if (best > 0) { double a = Math.Log(fine.L[best - 1] + fine.R[best - 1] + 1e-12), b = Math.Log(top), c = Math.Log(fine.L[best + 1] + fine.R[best + 1] + 1e-12), d = a - 2 * b + c; s.Hz = (best + (Math.Abs(d) < 1e-9 ? 0 : 0.5 * (a - c) / d)) * rate / big; }
            return s;
        }
        static double Peak(double[] m, double k0, double k1)
        {
            double v = Math.Max(Mix(m, k0), Mix(m, (k0 + k1) / 2)); for (int k = (int)Math.Ceiling(k0); k < k1 && k < m.Length; k++) v = Math.Max(v, m[k]); return v;
        }
        static double Mix(double[] m, double k) { int i = (int)k; if (i >= m.Length - 1) return 0; return m[i] + (m[i + 1] - m[i]) * (k - i); }
        static double Db(double v) { return v < 1e-7 ? -140 : 20 * Math.Log10(v); }
    }

    // Both real channels in one complex transform; magnitudes are scaled so that a full tone reads 1.
    class Fft
    {
        public readonly int N; public readonly double[] L, R; readonly double[] re, im, win, cos, sin; readonly int[] rev; readonly double scale;
        public Fft(int n)
        {
            N = n; L = new double[n / 2]; R = new double[n / 2]; re = new double[n]; im = new double[n]; win = new double[n]; cos = new double[n / 2]; sin = new double[n / 2]; rev = new int[n]; double sum = 0;
            for (int i = 0; i < n; i++) { win[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n); sum += win[i]; } for (int i = 0; i < n / 2; i++) { cos[i] = Math.Cos(2 * Math.PI * i / n); sin[i] = -Math.Sin(2 * Math.PI * i / n); }
            for (int i = 1; i < n; i++) rev[i] = rev[i >> 1] >> 1 | ((i & 1) == 1 ? n >> 1 : 0); scale = 2 / sum;
        }
        public void Run(float[] a, float[] b, int end) // a ring: the newest sample is just before end
        {
            int mask = a.Length - 1; for (int i = 0; i < N; i++) { int k = (end - N + i) & mask, j = rev[i]; re[j] = a[k] * win[i]; im[j] = b[k] * win[i]; }
            for (int len = 2; len <= N; len <<= 1)
            {
                int half = len / 2, step = N / len;
                for (int s = 0; s < N; s += len) for (int i = 0; i < half; i++) { int p = s + i, q = p + half; double c = cos[i * step], d = sin[i * step], x = re[q] * c - im[q] * d, y = re[q] * d + im[q] * c; re[q] = re[p] - x; im[q] = im[p] - y; re[p] += x; im[p] += y; }
            }
            L[0] = R[0] = 0; for (int k = 1; k < N / 2; k++) { double a0 = re[k], b0 = im[k], a1 = re[N - k], b1 = im[N - k]; L[k] = Math.Sqrt((a0 + a1) * (a0 + a1) + (b0 - b1) * (b0 - b1)) / 2 * scale; R[k] = Math.Sqrt((b0 + b1) * (b0 + b1) + (a1 - a0) * (a1 - a0)) / 2 * scale; }
        }
    }

    // Listens to what the default speakers play. Samples are turned into numbers for the picture and overwritten.
    class Ear
    {
        public volatile Sound Now; public volatile string State = ""; public readonly Stopwatch Clock = Stopwatch.StartNew(); volatile bool stop; readonly Thread thread;
        public Ear() { thread = new Thread(Run) { IsBackground = true, Name = "Vizor ear", Priority = ThreadPriority.AboveNormal }; thread.SetApartmentState(ApartmentState.MTA); thread.Start(); }
        public void Stop() { stop = true; }
        public bool Ended { get { return !thread.IsAlive; } }
        void Run()
        {
            string said = "";
            while (!stop)
            {
                try { Listen(); }
                catch (Exception e) { State = "none"; string s = "music sound: " + e.GetType().Name + " " + Marshal.GetHRForException(e).ToString("X8"); if (s != said) Log.Write(said = s); }
                Now = null; for (int i = 0; i < 10 && !stop; i++) Thread.Sleep(100);
            }
        }
        static void Ok(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr, new IntPtr(-1)); }
        static void Free(object o) { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }
        static string Default(IMMDeviceEnumerator all, out IMMDevice d) { Ok(all.GetDefaultAudioEndpoint(0, 1, out d)); string id; Ok(d.GetId(out id)); return id; }
        void Listen()
        {
            IMMDeviceEnumerator all = null; IMMDevice dev = null; object client = null, service = null; IntPtr fmt = IntPtr.Zero; bool on = false;
            try
            {
                all = (IMMDeviceEnumerator)new MMDeviceEnumerator(); string id = Default(all, out dev);
                Guid g = typeof(IAudioClient).GUID; Ok(dev.Activate(ref g, 23, IntPtr.Zero, out client)); IAudioClient c = (IAudioClient)client; Ok(c.GetMixFormat(out fmt));
                int tag = (ushort)Marshal.ReadInt16(fmt, 0), ch = Marshal.ReadInt16(fmt, 2), rate = Marshal.ReadInt32(fmt, 4), bits = Marshal.ReadInt16(fmt, 14); if (tag == 0xFFFE) tag = Marshal.ReadInt32(fmt, 24); bool real = tag == 3; int size = ch * bits / 8;
                Ok(c.Initialize(0, 0x20000, 2000000, 0, fmt, IntPtr.Zero)); g = typeof(IAudioCaptureClient).GUID; Ok(c.GetService(ref g, out service)); IAudioCaptureClient cap = (IAudioCaptureClient)service; Ok(c.Start()); on = true; State = "on";
                Spectrum s = new Spectrum(rate); byte[] raw = new byte[0]; float[] two = new float[0]; int fresh = 0; double heard = -1, checkedAt = Clock.Elapsed.TotalSeconds; bool empty = true;
                while (!stop)
                {
                    Thread.Sleep(8); uint n; Ok(cap.GetNextPacketSize(out n)); double t = Clock.Elapsed.TotalSeconds;
                    while (n > 0 && !stop)
                    {
                        IntPtr data; uint frames, flags; long a, b; Ok(cap.GetBuffer(out data, out frames, out flags, out a, out b)); int f = (int)frames;
                        if (two.Length < 2 * f) two = new float[2 * f]; if (raw.Length < f * size) raw = new byte[f * size];
                        if ((flags & 2) != 0) Array.Clear(two, 0, 2 * f); else { Marshal.Copy(data, raw, 0, f * size); Decode(raw, f, ch, bits, real, two); }
                        Ok(cap.ReleaseBuffer(frames)); for (int i = 0; i < f; i++) s.Feed(two[2 * i], two[2 * i + 1]); fresh += f; heard = t; empty = false; Ok(cap.GetNextPacketSize(out n));
                    }
                    if (fresh >= rate / 90) { fresh = 0; Sound x = s.Read(); x.At = t; Now = x; }
                    else if (!empty && t - heard > 0.08) { empty = true; s.Clear(); Now = null; fresh = 0; } // nothing plays: Windows sends no packets at all
                    if (t - checkedAt > 1) { checkedAt = t; IMMDevice other; string to = Default(all, out other); Free(other); if (to != id) return; }
                }
            }
            finally { if (on) try { ((IAudioClient)client).Stop(); } catch { } if (fmt != IntPtr.Zero) Marshal.FreeCoTaskMem(fmt); Free(service); Free(client); Free(dev); Free(all); }
        }
        // Any mix format to left and right; one channel goes to both sides.
        public static void Decode(byte[] raw, int frames, int ch, int bits, bool real, float[] two)
        {
            int w = bits / 8; for (int i = 0; i < frames; i++) for (int side = 0; side < 2; side++)
            {
                int o = (i * ch + (ch > 1 ? side : 0)) * w; double v = real ? w == 8 ? BitConverter.ToDouble(raw, o) : BitConverter.ToSingle(raw, o) : w == 2 ? BitConverter.ToInt16(raw, o) / 32768.0 : w == 3 ? (raw[o] << 8 | raw[o + 1] << 16 | raw[o + 2] << 24) / 2147483648.0 : w == 4 ? BitConverter.ToInt32(raw, o) / 2147483648.0 : 0;
                two[2 * i + side] = double.IsNaN(v) || double.IsInfinity(v) ? 0 : (float)v;
            }
        }
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr all); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int mode, out IntPtr store); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            [PreserveSig] int Initialize(int mode, int flags, long buffer, long period, IntPtr fmt, IntPtr session); [PreserveSig] int GetBufferSize(out uint n); [PreserveSig] int GetStreamLatency(out long t); [PreserveSig] int GetCurrentPadding(out uint n);
            [PreserveSig] int IsFormatSupported(int mode, IntPtr fmt, out IntPtr near); [PreserveSig] int GetMixFormat(out IntPtr fmt); [PreserveSig] int GetDevicePeriod(out long usual, out long least); [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr h); [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }
        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient { [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out long at, out long qpc); [PreserveSig] int ReleaseBuffer(uint frames); [PreserveSig] int GetNextPacketSize(out uint frames); }
    }

    // What one app plays. Never changed after it is handed over, except by Demo.
    class Track
    {
        public string Title = "", Artist = "", Album = "", App = "", Key = ""; public bool None, Missing, Playing, CanPrev, CanNext, CanToggle, CanSeek; public double Pos, Len, Rate = 1, Stamp; public Bitmap Cover; public int CoverId; public long Updated;
        static readonly Stopwatch run = Stopwatch.StartNew(); public static double Tick() { return run.Elapsed.TotalSeconds; }
        public double At(double tick) { double p = Pos + (Playing ? (tick - Stamp) * Rate : 0); return Math.Max(0, Len > 0 ? Math.Min(Len, p) : p); }
    }

    // Windows' list of media sessions, reached by name at run time: it needs no SDK, and Vizor still starts where it is missing.
    class Media
    {
        public volatile Track Now; volatile bool stop; readonly AutoResetEvent wake = new AutoResetEvent(false); readonly Queue<KeyValuePair<string, double>> asked = new Queue<KeyValuePair<string, double>>();
        MethodInfo asTask, asStream; object manager, session; string art = "", chosen = ""; double artAt; int tries, covers; ulong artSum; Bitmap cover;
        public Media() { Thread t = new Thread(Run) { IsBackground = true, Name = "Vizor media" }; t.SetApartmentState(ApartmentState.MTA); t.Start(); }
        public void Stop() { stop = true; wake.Set(); }
        public void Send(string what, double value) { lock (asked) asked.Enqueue(new KeyValuePair<string, double>(what, value)); wake.Set(); }
        void Run()
        {
            string said = ""; int bad = 0;
            while (!stop)
            {
                bool acted = false;
                try { if (manager == null) Open(); acted = Act(); Track t = Poll(); if (!stop) Now = t; bad = 0; }
                catch (Exception e)
                {
                    Exception x = e; while (x.InnerException != null && (x is TargetInvocationException || x is AggregateException)) x = x.InnerException;
                    string s = "music session: " + x.GetType().Name; if (s != said) Log.Write(said = s); if (x is NoApi) { Now = new Track { None = true, Missing = true }; return; }
                    if (++bad > 2) { manager = null; Now = new Track { None = true }; } // apps that are just starting or closing throw all kinds of errors: try again
                }
                wake.WaitOne(acted ? 120 : bad > 2 ? 3000 : 400);
            }
            manager = session = null;
        }
        class NoApi : Exception { }
        static Type Win(string name) { Type t = Type.GetType(name + ", " + name.Substring(0, name.LastIndexOf('.')) + ", ContentType=WindowsRuntime", false); if (t == null) throw new NoApi(); return t; }
        void Open()
        {
            Type t = Win("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager"); Assembly bridge = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
            asTask = bridge.GetType("System.WindowsRuntimeSystemExtensions", true).GetMethods().First(m => m.Name == "AsTask" && m.GetParameters().Length == 1 && m.GetGenericArguments().Length == 1 && m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1");
            asStream = bridge.GetType("System.IO.WindowsRuntimeStreamExtensions", true).GetMethods().First(m => m.Name == "AsStreamForRead" && m.GetParameters().Length == 1);
            manager = Wait(t.GetMethod("RequestAsync"), null);
        }
        object Wait(MethodInfo m, object on, params object[] args)
        {
            object op = m.Invoke(on, args); if (op == null) return null; Task t = (Task)asTask.MakeGenericMethod(m.ReturnType.GetGenericArguments()[0]).Invoke(null, new[] { op });
            if (!t.Wait(4000)) throw new TimeoutException(); return t.GetType().GetProperty("Result").GetValue(t, null);
        }
        object Call(object on, string name, params object[] args) { return Wait(on.GetType().GetMethod(name), on, args); }
        static object Get(object o, string name) { return o == null ? null : o.GetType().GetProperty(name).GetValue(o, null); }
        static bool Yes(object o, string name) { object v = Get(o, name); return v is bool && (bool)v; }
        static bool Plays(object s) { object i = s.GetType().GetMethod("GetPlaybackInfo").Invoke(s, null); return i != null && Convert.ToInt32(Get(i, "PlaybackStatus")) == 4; }
        // The one that plays; if several do, stay with the one already shown; if none does, the one Windows calls current.
        public static int Choose(bool[] playing, int mine) { if (playing.Length == 0) return -1; if (mine >= playing.Length) mine = -1; if (mine >= 0 && playing[mine]) return mine; int i = Array.IndexOf(playing, true); return i >= 0 ? i : Math.Max(0, mine); }
        bool Act()
        {
            bool any = false;
            while (true)
            {
                KeyValuePair<string, double> a; lock (asked) { if (asked.Count == 0) return any; a = asked.Dequeue(); } if (session == null) continue; any = true;
                if (a.Key == "next") Call(session, "TrySkipNextAsync"); else if (a.Key == "prev") Call(session, "TrySkipPreviousAsync"); else if (a.Key == "seek") Call(session, "TryChangePlaybackPositionAsync", (long)(a.Value * 1e7) + start);
                else { object c = Get(session.GetType().GetMethod("GetPlaybackInfo").Invoke(session, null), "Controls"); bool p = Plays(session); Call(session, p && Yes(c, "IsPauseEnabled") ? "TryPauseAsync" : !p && Yes(c, "IsPlayEnabled") ? "TryPlayAsync" : "TryTogglePlayPauseAsync"); }
            }
        }
        long start;
        Track Poll()
        {
            List<object> all = new List<object>(); foreach (object s in (System.Collections.IEnumerable)manager.GetType().GetMethod("GetSessions").Invoke(manager, null)) all.Add(s);
            string[] ids = all.Select(s => Convert.ToString(Get(s, "SourceAppUserModelId"))).ToArray(); int mine = Array.IndexOf(ids, chosen);
            if (mine < 0) { object c = manager.GetType().GetMethod("GetCurrentSession").Invoke(manager, null); if (c != null) mine = Array.IndexOf(ids, Convert.ToString(Get(c, "SourceAppUserModelId"))); }
            int at = Choose(all.Select(s => Plays(s)).ToArray(), mine); if (at < 0) { session = null; chosen = art = ""; cover = null; return new Track { None = true }; }
            session = all[at]; chosen = ids[at]; object info = session.GetType().GetMethod("GetPlaybackInfo").Invoke(session, null), can = Get(info, "Controls"), line = session.GetType().GetMethod("GetTimelineProperties").Invoke(session, null), p = Call(session, "TryGetMediaPropertiesAsync");
            Track t = new Track { App = App(chosen), Title = Convert.ToString(Get(p, "Title")), Artist = Convert.ToString(Get(p, "Artist")), Album = Convert.ToString(Get(p, "AlbumTitle")), Playing = Convert.ToInt32(Get(info, "PlaybackStatus")) == 4, Stamp = Track.Tick() };
            if (t.Artist == "") t.Artist = Convert.ToString(Get(p, "AlbumArtist")); t.Key = chosen + "\n" + t.Title + "\n" + t.Artist + "\n" + t.Album;
            t.CanNext = Yes(can, "IsNextEnabled"); t.CanPrev = Yes(can, "IsPreviousEnabled"); t.CanToggle = Yes(can, "IsPlayPauseToggleEnabled") || Yes(can, t.Playing ? "IsPauseEnabled" : "IsPlayEnabled"); t.CanSeek = Yes(can, "IsPlaybackPositionEnabled");
            if (line != null)
            {
                TimeSpan from = (TimeSpan)Get(line, "StartTime"); start = from.Ticks; t.Len = ((TimeSpan)Get(line, "EndTime") - from).TotalSeconds; t.Pos = ((TimeSpan)Get(line, "Position") - from).TotalSeconds; object rate = Get(info, "PlaybackRate"); if (rate != null && Convert.ToDouble(rate) > 0) t.Rate = Convert.ToDouble(rate);
                DateTimeOffset told = (DateTimeOffset)Get(line, "LastUpdatedTime"); t.Updated = told.Ticks; double old = (DateTimeOffset.UtcNow - told).TotalSeconds; if (t.Playing && old > 0 && old < 86400) t.Pos += old * t.Rate; if (t.Len > 0) t.Pos = Math.Min(t.Pos, t.Len);
            }
            // Browsers often send the picture a moment after the title, so look again twice.
            if (t.Key != art) { art = t.Key; artAt = t.Stamp; tries = 0; }
            double[] when = { 0, 1.2, 4 }; if (tries < 3 && t.Stamp - artAt >= when[tries]) { tries++; Picture(Get(p, "Thumbnail"), tries == 3); }
            t.Cover = cover; t.CoverId = cover == null ? 0 : covers; return t;
        }
        void Picture(object from, bool last)
        {
            if (from == null) { if (last || tries == 1) { cover = null; artSum = 0; } return; }
            try
            {
                Type sr = Win("Windows.Storage.Streams.IRandomAccessStreamReference"); object s = Wait(sr.GetMethod("OpenReadAsync"), from); MemoryStream m = new MemoryStream();
                using (Stream i = (Stream)asStream.Invoke(null, new[] { s })) { byte[] b = new byte[65536]; int n; while ((n = i.Read(b, 0, b.Length)) > 0 && m.Length < 16000000) m.Write(b, 0, n); }
                IDisposable d = s as IDisposable; if (d != null) d.Dispose(); ulong sum = 14695981039346656037; foreach (byte b in m.ToArray()) sum = (sum ^ b) * 1099511628211; if (sum == artSum && cover != null) return;
                m.Position = 0; using (Image i = Image.FromStream(m)) cover = Square(i, 264); artSum = sum; covers = Interlocked.Increment(ref number);
            }
            catch (Exception e) { if (tries == 1) { cover = null; artSum = 0; } Log.Write("music cover: " + e.GetType().Name); }
        }
        static int number; // never reused, so a page that comes back cannot mix up two covers
        public static Bitmap Square(Image i, int size)
        {
            int w, h, s; lock (i) { w = i.Width; h = i.Height; s = Math.Min(w, h); } Bitmap b = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b)) using (ImageAttributes a = new ImageAttributes()) { a.SetWrapMode(WrapMode.TileFlipXY); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.DrawImage(i, new Rectangle(0, 0, size, size), (w - s) / 2, (h - s) / 2, s, s, GraphicsUnit.Pixel, a); }
            return b;
        }
        public static string App(string id)
        {
            id = (id ?? "").Trim(); if (id == "") return "Unknown app"; string low = id.ToLowerInvariant();
            if (low.Contains("cinhimbnkk")) return "YouTube Music"; if (low.Contains("spotify")) return "Spotify"; if (low.Contains("msedge") || low.Contains("microsoftedge")) return "Edge"; if (low.Contains("chrome")) return "Chrome"; if (low.Contains("firefox") || id == "308046B0AF4A39CB") return "Firefox"; if (low.Contains("brave")) return "Brave"; if (low.Contains("zunemusic")) return "Media Player"; if (low.Contains("applemusic")) return "Apple Music"; if (low.Contains("vlc")) return "VLC";
            int cut = id.LastIndexOfAny(new[] { '\\', '/' }); if (cut >= 0) id = id.Substring(cut + 1); if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return id.Substring(0, id.Length - 4);
            cut = id.IndexOf('!'); if (cut > 0) id = id.Substring(0, cut); cut = id.IndexOf('_'); if (cut > 0) id = id.Substring(0, cut); cut = id.LastIndexOf('.'); return cut >= 0 && cut < id.Length - 1 ? id.Substring(cut + 1) : id;
        }
    }
}
