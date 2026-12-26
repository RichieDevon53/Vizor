using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    // What things in Inky's world are made of. The first 17 are the ones in tank.bin.
    static class Mat
    {
        public const int Water = 0, Sand = 1, Rock = 2, Steel = 3, Dark = 4, Brass = 5, Coral = 6, Kelp = 7, Glass = 8, Screen = 9, Lamp = 10, Armor = 11, Visor = 12, Line = 13, Coral2 = 14, Deck = 15, Rim = 16, Alert = 17, White = 18, Bone = 19, Wood = 20, Count = 21;
        static string key = ""; static readonly int[] ink = new int[Count * 256]; public static readonly byte[] Glow = new byte[Count];
        static Mat() { Glow[Screen] = 5; Glow[Lamp] = 13; Glow[Visor] = 12; Glow[Line] = 5; Glow[Alert] = 12; Glow[White] = 12; }
        static double Lin(int c) { return Math.Pow(c / 255.0, 2.2); }
        // Light is counted in 32 steps per doubling, 160 is the plain colour. Colours come from the palette.
        public static int[] Inks()
        {
            if (key == He.Key) return ink; key = He.Key; Skin s = He.T; Func<Color, Color, double, Color> mix = He.Mix;
            Color[] c = { s.Bg, mix(s.Strong, s.Fg3, 0.12), mix(s.Surface, s.Strong, 0.85), mix(s.Strong, s.Fg3, 0.7), mix(s.Bg, s.Strong, 0.28), mix(s.Fg3, s.Fg2, 0.6), mix(s.Fg3, s.Inflow, 0.45), mix(s.Strong, s.Accent, 0.38), s.Fg3, mix(s.Strong, s.Accent, 0.85), mix(s.Accent, s.Fg, 0.8), mix(s.Strong, s.Accent, 0.10), mix(s.Accent, s.Fg, 0.25), mix(s.Strong, s.Accent, 0.9), mix(s.Strong, s.Accent, 0.62), mix(s.Surface, s.Strong, 0.55), mix(s.Strong, s.Fg3, 0.9), s.Tension, s.Fg, mix(s.Fg3, s.Fg2, 0.85), mix(s.Surface, s.Fg3, 0.5) };
            Func<Color, double[]> hue = v => { double r = Lin(v.R) + 0.02, g_ = Lin(v.G) + 0.02, b = Lin(v.B) + 0.02, y = 0.3 * r + 0.55 * g_ + 0.15 * b; return new[] { Math.Min(1.8, r / y), Math.Min(1.8, g_ / y), Math.Min(1.8, b / y) }; }; double[] cold = hue(mix(s.Strong, s.Accent, 0.25)), warm = hue(mix(s.Fg, s.Accent, 0.12));
            for (int m = 0; m < Count; m++) for (int l = 0; l < 256; l++) { double k = Math.Pow(2, (l - 160) / 32.0) * 1.75; double u = Math.Max(-1, Math.Min(1, (l - 158) / 60.0)), a = Math.Abs(u) * (Glow[m] > 0 ? 0 : u < 0 ? 0.55 : 0.40); double[] w = u < 0 ? cold : warm; Func<int, int, int> to = (v, n) => (int)Math.Round(Math.Pow(1 - Math.Exp(-Lin(v) * k * (1 + (w[n] - 1) * a)), 1 / 2.2) * 255); ink[m * 256 + l] = 255 << 24 | to(c[m].R, 0) << 16 | to(c[m].G, 1) << 8 | to(c[m].B, 2); } return ink;
        }
        // From brightness to steps, in the few tones a drawn sprite has.
        static readonly byte[] steps = Enumerable.Range(0, 1025).Select(i => (byte)Math.Max(1, Math.Min(255, 160 + 32 / 7.0 * Math.Round(7 * Math.Log(Math.Max(0.004, i / 256.0), 2))))).ToArray();
        public static int Step(double e) { return steps[(int)Math.Max(0, Math.Min(1024, e * 256))]; }
    }

    // The picture under construction: per pixel a material with its light, how near it is, and whose it is.
    class Stage : IDisposable
    {
        public readonly int W, H, K; public readonly ushort[] Hit; public readonly float[] Near; public readonly byte[] Tag; public readonly int[] P; public readonly Bitmap B; GCHandle pin;
        public double CX, CY, Turn, PX, PY, Zoom = 1, Dim = 1; public double Flat = Tank.Pitch, Rise = Tank.Rise; double c = 1, s; int block = 1;   // the view, as Tank.Shoot takes it. Dim: how bright the day is
        public const double Kx = -0.600, Ky = -0.120, Kz = 0.791, Hx = -0.317, Hy = -0.063, Hz = 0.946;   // where the light comes from
        public Stage(int w, int h) { W = w; H = h; K = w * h; Hit = new ushort[K]; Near = new float[K]; Tag = new byte[K]; P = new int[K]; pin = GCHandle.Alloc(P, GCHandleType.Pinned); B = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, pin.AddrOfPinnedObject()); }
        public const int Wide = 1100, Edge = 60; public byte[] Shade; int sx0 = int.MaxValue, sy0 = int.MaxValue, sx1 = -1, sy1 = -1; public bool Shaded { get { return sx1 >= 0; } }
        public void Unshade() { if (Shade == null) Shade = new byte[Wide * Wide]; for (int y = sy0; y <= sy1; y++) Array.Clear(Shade, y * Wide + sx0, sx1 - sx0 + 1); sx0 = sy0 = int.MaxValue; sx1 = sy1 = -1; }
        void Cast(double x, double y, double z, double r, int tag)
        {
            if (Shade == null || tag == 30 || tag == 33 || tag == Guests.Word || r < 0.8) return; double u = x - z * Kx / Kz + Edge, v = y - z * Ky / Kz + Edge; int x0 = Math.Max(0, (int)Math.Ceiling(u - r)), x1 = Math.Min(Wide - 1, (int)Math.Floor(u + r)), y0 = Math.Max(0, (int)Math.Ceiling(v - r)), y1 = Math.Min(Wide - 1, (int)Math.Floor(v + r)); if (x1 < x0 || y1 < y0) return; byte h = (byte)Math.Max(1, Math.Min(255, z)); double rr = r * r;
            for (int b = y0; b <= y1; b++) for (int a = x0; a <= x1; a++) { double dx = a - u, dy = b - v; if (dx * dx + dy * dy > rr) continue; int i = b * Wide + a; if (Shade[i] < h) Shade[i] = h; } if (x0 < sx0) sx0 = x0; if (x1 > sx1) sx1 = x1; if (y0 < sy0) sy0 = y0; if (y1 > sy1) sy1 = y1;
        }
        public void Dispose() { Free(); B.Dispose(); if (pin.IsAllocated) pin.Free(); }
        public void View(double cx, double cy, double turn, double px, double py, double zoom) { CX = cx; CY = cy; Turn = turn; PX = px; PY = py; Zoom = zoom; c = Math.Cos(turn); s = Math.Sin(turn); block = Math.Max(1, (int)Math.Floor(zoom + 0.01)); }
        // A lower eye, for a figure that stands alone.
        public void Eye(double flat) { Flat = flat; Rise = Math.Sqrt(1 - flat * flat); }
        public void Clear() { Array.Clear(Hit, 0, K); Array.Clear(Tag, 0, K); for (int i = 0; i < K; i++) Near[i] = -1e9f; }
        public PointF At(double x, double y, double z) { double n; return At(x, y, z, out n); }
        public PointF At(double x, double y, double z, out double near) { double rx = x - PX, ry = y - PY, gx = c * rx - s * ry, gy = s * rx + c * ry; near = gy * Rise + z * Flat; return new PointF((float)(CX + Zoom * gx), (float)(CY + Zoom * (Flat * gy - Rise * z))); }

        // How a ball is painted. Plain; an arm with a line of light on its back; or the body with plates and visor.
        public class Coat { public int Mat, Top = -1, Tag; public double DirX, DirY, Wide = 1, Extra; public Visor Body; }
        static double Gloss(double nx, double ny, double nz, double front) { double g = Math.Max(0, nx * Hx + ny * Hy + nz * Hz), a = 1 - front; g *= g; g *= g; g *= g; g *= g; return 0.75 * g * g + 0.30 * a * a * a; }
        // The body has many balls over each other and an expensive skin: Lump only notes which ball is in front, Dress colours what is left to see.
        double[] lumps = new double[4 * 64]; int lumpN, lx0, lx1, ly0, ly1;
        public void Lump(double x, double y, double z, double r, Coat k)
        {
            if (lumpN == 0) { lx0 = ly0 = int.MaxValue; lx1 = ly1 = -1; } if (lumpN >= 64) return; Cast(x, y, z, r, k.Tag); int id = lumpN++; lumps[id * 4] = x; lumps[id * 4 + 1] = y; lumps[id * 4 + 2] = z; lumps[id * 4 + 3] = r;
            double n0; PointF o = At(x, y, z, out n0); double rr = r * r, R = r * Zoom, iz = 1 / Zoom; int x0 = Math.Max(0, (int)Math.Floor((o.X - R) / block)), x1 = Math.Min((W - 1) / block, (int)Math.Floor((o.X + R) / block)), y0 = Math.Max(0, (int)Math.Floor((o.Y - R) / block)), y1 = Math.Min((H - 1) / block, (int)Math.Floor((o.Y + R) / block)); lx0 = Math.Min(lx0, x0); lx1 = Math.Max(lx1, x1); ly0 = Math.Min(ly0, y0); ly1 = Math.Max(ly1, y1);
            for (int by = y0; by <= y1; by++) { double b = ((by + 0.5) * block - o.Y) * iz, left = rr - b * b; if (left < 0) continue; int row = by * block * W; for (int bx = x0; bx <= x1; bx++) { double a = ((bx + 0.5) * block - o.X) * iz, q = left - a * a; if (q < 0) continue; int i = row + bx * block; float near = (float)(n0 + Math.Sqrt(q)); if (near < Near[i]) continue; Near[i] = near; Hit[i] = (ushort)(0x8000 | id); Tag[i] = (byte)k.Tag; } }
        }
        public void Dress(Coat k)
        {
            for (int by = ly0; by <= ly1; by++) for (int bx = lx0; bx <= lx1; bx++)
            {
                int i = by * block * W + bx * block; if (Hit[i] < 0x8000 || Tag[i] != k.Tag) continue; int id = Hit[i] & 63; double x = lumps[id * 4], y = lumps[id * 4 + 1], z = lumps[id * 4 + 2], r = lumps[id * 4 + 3]; PointF o = At(x, y, z); double a = ((bx + 0.5) * block - o.X) / Zoom, b = ((by + 0.5) * block - o.Y) / Zoom, h = Math.Sqrt(Math.Max(0, r * r - a * a - b * b)), gy = Flat * b + Rise * h, nz = (-Rise * b + Flat * h) / r, nx = (a * c + gy * s) / r, ny = (-a * s + gy * c) / r;
                double e = 0.17 + 0.80 * Dim * Math.Max(0, nx * Kx + ny * Ky + nz * Kz) + k.Extra; e *= 0.62 + 0.38 * Math.Max(0, Math.Min(1, 0.6 + nz)); e += Gloss(nx, ny, nz, h / r); int m = k.Body.Skin(x + nx * r, y + ny * r, z + nz * r, nz, ref e); ushort v = (ushort)(m << 8 | Mat.Step(e)); float near = Near[i]; int xe = Math.Min(W, (bx + 1) * block), ye = Math.Min(H, (by + 1) * block);
                for (int py = by * block; py < ye; py++) for (int px = bx * block; px < xe; px++) { int j = py * W + px; Hit[j] = v; Near[j] = near; Tag[j] = (byte)k.Tag; }
            }
            lumpN = 0;
        }
        public void Ball(double x, double y, double z, double r, Coat k)
        {
            Cast(x, y, z, r, k.Tag); double n0; PointF o = At(x, y, z, out n0); double rr = r * r, R = r * Zoom; int x0 = (int)Math.Floor((o.X - R) / block), x1 = (int)Math.Floor((o.X + R) / block), y0 = (int)Math.Floor((o.Y - R) / block), y1 = (int)Math.Floor((o.Y + R) / block); if (x1 < 0 || y1 < 0 || x0 * block >= W || y0 * block >= H) return;
            for (int by = Math.Max(0, y0); by <= y1 && by * block < H; by++) for (int bx = Math.Max(0, x0); bx <= x1 && bx * block < W; bx++)
            {
                double a = ((bx + 0.5) * block - o.X) / Zoom, b = ((by + 0.5) * block - o.Y) / Zoom, q = rr - a * a - b * b; if (q < 0) { if (R > block || bx != (int)(o.X / block) || by != (int)(o.Y / block)) continue; q = 0; } double h = Math.Sqrt(q); float near = (float)(n0 + h); int i = by * block * W + bx * block; if (near < Near[i]) continue;
                double gy = Flat * b + Rise * h, nz = (-Rise * b + Flat * h) / r, nx = (a * c + gy * s) / r, ny = (-a * s + gy * c) / r; int m = k.Mat; double e = 0.17 + 0.80 * Dim * Math.Max(0, nx * Kx + ny * Ky + nz * Kz) + k.Extra; e *= 0.62 + 0.38 * Math.Max(0, Math.Min(1, 0.6 + nz)); if (m == Mat.Armor || m == Mat.Glass) e += Gloss(nx, ny, nz, h / r);
                if (k.Top >= 0 && nz > 0.25 && Math.Abs(nx * k.DirY - ny * k.DirX) * r < k.Wide) { m = k.Top; if (Mat.Glow[m] > 0) e = 1.25; }
                ushort v = (ushort)(m << 8 | Mat.Step(e)); int xe = Math.Min(W, (bx + 1) * block), ye = Math.Min(H, (by + 1) * block); for (int py = by * block; py < ye; py++) for (int px = bx * block; px < xe; px++) { int j = py * W + px; Hit[j] = v; Near[j] = near; Tag[j] = (byte)k.Tag; }
            }
        }

        // For the widget: he stands alone, with a dark rim so that he reads on any wallpaper.
        public void Finish()
        {
            int[] ink = Mat.Inks(); int edge = He.Mix(He.T.Bg, Color.Black, 0.35).ToArgb();
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
            {
                int i = y * W + x; bool l = x > 0, r = x < W - 1, u = y > 0, d = y < H - 1; if (Hit[i] == 0) { P[i] = l && Hit[i - 1] != 0 || r && Hit[i + 1] != 0 || u && Hit[i - W] != 0 || d && Hit[i + W] != 0 ? edge : 0; continue; }
                P[i] = ink[Seam(i, l, r, u, d)];
            }
        }
        // Darker where another part passes in front.
        public int Seam(int i, bool l, bool r, bool u, bool d) { int q = Hit[i] & 0x7FFF; if (Mat.Glow[q >> 8] > 0) return q; float n = Near[i] + 5; int t = Tag[i]; if (l && Near[i - 1] > n && Tag[i - 1] != t || r && Near[i + 1] > n && Tag[i + 1] != t || u && Near[i - W] > n && Tag[i - W] != t || d && Near[i + W] > n && Tag[i + W] != t) return q & 0x7F00 | Math.Max(1, (q & 255) - 44); return q; }
        public bool Solid(int x, int y) { return x >= 0 && y >= 0 && x < W && y < H && Hit[y * W + x] != 0; }
        public int Lowest() { for (int i = K - 1; i >= 0; i--) if (P[i] != 0) return i / W; return 0; }
        public int Highest() { for (int i = 0; i < K; i++) if (P[i] != 0) return i / W; return 0; }
        public long Sum() { long h = 1469598103934665603; foreach (int p in P) h = (h ^ p) * 1099511628211; return h; }
        // Enlarged by hand and copied one to one: GDI+ needs many times as long for the same squares.
        int[] big = new int[0]; GCHandle bigPin; Bitmap bigB; int bigK; void Free() { if (bigB != null) bigB.Dispose(); bigB = null; bigK = 0; if (bigPin.IsAllocated) bigPin.Free(); }
        public void Lay(Graphics g, float x, float y, int zoom)
        {
            float real = Ink.Scale(g) * zoom; int k = (int)Math.Round(real); if (k < 2 || Math.Abs(real - k) > 0.01) { if (k == 1 && Math.Abs(real - 1) < 0.01) { GraphicsState st = g.Save(); g.CompositingMode = CompositingMode.SourceCopy; Ink.Blit(g, B, x, y); g.Restore(st); } else Show(g, x, y, zoom); return; }
            if (k != bigK) { Free(); bigK = k; big = new int[K * k * k]; bigPin = GCHandle.Alloc(big, GCHandleType.Pinned); bigB = new Bitmap(W * k, H * k, W * k * 4, PixelFormat.Format32bppPArgb, bigPin.AddrOfPinnedObject()); }
            int wk = W * k; int[] from = P, to = big; System.Threading.Tasks.Parallel.For(0, H, j => { int row = j * k * wk, i = j * W; for (int u = 0, at = row; u < W; u++, i++) { int p = from[i]; for (int n = 0; n < k; n++) to[at++] = p; } for (int n = 1; n < k; n++) Buffer.BlockCopy(to, row * 4, to, (row + n * wk) * 4, wk * 4); });
            GraphicsState s0 = g.Save(); g.CompositingMode = CompositingMode.SourceCopy; Ink.Blit(g, bigB, x, y); g.Restore(s0);
        }
        public void Show(Graphics g, float x, float y, int zoom) { GraphicsState st = g.Save(); g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; g.SmoothingMode = SmoothingMode.None; g.DrawImage(B, new Rectangle((int)Math.Round(x), (int)Math.Round(y), W * zoom, H * zoom), 0, 0, W, H, GraphicsUnit.Pixel); g.Restore(st); }
    }

    // Inky: dark armour, one slit of light, and light that runs along the arms at work. The page and the widget each have one body; both follow the same life.
    class Visor
    {
        public const int Head = 9, Loose = 20;                    // tags; 1 to 8 are the arms
        const int Nodes = 40; static readonly double[] root = { 22, 64, 108, 152, -152, -108, -64, -22 }, reach = { 66, 74, 68, 58, 58, 68, 74, 66 }, curl = { 0.5, -0.7, 0.8, -0.5, 0.6, -0.8, 0.7, -0.5 };
        static readonly double[,] knots = { { 0, 13, 12 }, { -3, 22, 16 }, { -3, 32, 18 }, { 6, 43, 18.5 }, { 20, 53, 17 }, { 36, 61, 13 }, { 51, 66, 7 }, { 63, 69, 1 } };
        public double X, Y, Z, Face = Math.PI / 2, Time, Size = 1, Extra; public PointF Look; public int Picked = -1; public bool Hang, Calm, Glad, Moving; public bool Still = true;   // Calm: as little movement as still tells something
        public readonly PointF[] Tip = new PointF[Inky.Arms]; readonly double[][] pose = new double[Inky.Arms][]; double gaze, bob, since, walk, open = 1; Mood was = Mood.Idle; Inky life; double cf, sf; int slit; bool pearl, split, ridge, crest, plates, lights;

        // What an arm does for each kind of work.
        public static string Act(Sess s) { string d = s.Doing; return d == "terminal" || d == "edit" ? "type" : d == "write" ? "write" : d == "read" ? "read" : d == "search" || d == "web" ? "look" : d == "delegate" ? "give" : "think"; }
        static double Wave(double t) { return Math.Sin(t); }
        // How far an arm reaches, how it curls, how high its middle and its tip are, and how it swings.
        double[] Pose(int i, double t)
        {
            Sess s = life.Arm[i]; Mood m = life.Mood; double p = i * 1.7, sd = i < 4 ? 1 : -1, calm = Calm ? 0.35 : 1; if (Hang) return new[] { 0.55, 0.25 * sd, 0, s != null ? 40 + 3 * Wave(t * 1.6 + p) : 34, 0.05 * Wave(t * 0.7 + p) };
            if (m == Mood.Ink) return new[] { 0.72, 1.1 * sd, 0, 0, 0 }; if (s != null && s.Status == "waiting") return new[] { 0.86, 0.12 * sd, 10, 46 + 5 * calm * Wave(t * 3.2), 0.16 * calm * Wave(t * 3.2 + 0.8) };
            if (s != null && m != Mood.Happy)
            {
                double go = s.Quiet > 0 ? 0 : t; string a = Act(s);   // a silent session holds its arm still
                if (a == "type") return new[] { 0.92, curl[i] * 0.4, 6, 12 + 7 * Math.Max(0, Wave(go * 11 + p)), 0.06 * Wave(go * 2.6 + p) }; if (a == "write") return new[] { 0.9, curl[i] * 0.5, 6, 13 + 2 * Wave(go * 6 + p), 0.14 * Wave(go * 1.7 + p) };
                if (a == "read") return new[] { 0.95, curl[i] * 0.4, 5, 16, 0.24 * Wave(go * 1.1 + p) }; if (a == "look") return new[] { 1.0, curl[i] * 0.3, 10, 34 + 4 * Wave(go * 0.9 + p), 0.30 * Wave(go * 0.8 + p) }; if (a == "give") return new[] { 0.8 + 0.25 * (0.5 + 0.5 * Wave(go * 1.5 + p)), curl[i] * 0.2, 4, 20, 0 };
                return new[] { 0.88, curl[i] * 1.5, 7, 28 + 3 * Wave(go * 0.9 + p), 0.10 * Wave(go * 0.7 + p) };
            }
            if (m == Mood.Happy) return new[] { 0.95, curl[i] * 0.7, 6, 22 + 8 * calm * Wave(t * 3 + p), 0.10 * calm * Wave(t * 3 + p) }; if (m == Mood.Sleep) return new[] { 0.62, 1.5 * sd, 0, 0, 0 }; return new[] { 1.0, curl[i], 1.5, 2, 0.07 * calm * Wave(t * 0.6 + p) };
        }
        public bool Blinks { get { double t = Time % 11.3; return Lounge.Moves && (t > 4.1 && t < 4.24 || t > 9.4 && t < 9.52); } }
        // Where he would look on his own: at the first arm that works.
        public PointF Mind(Inky l) { if (l.Mood != Mood.Waiting) for (int k = 0; k < Inky.Arms; k++) { int i = k % 2 == 0 ? k / 2 : 7 - k / 2; if (l.Arm[i] != null) return new PointF((float)Math.Max(-1, Math.Min(1, root[i] / 80)), 0); } return PointF.Empty; }

        public void Step(double dt, Inky l)
        {
            life = l; bool move = Lounge.Moves; if (move) Time += dt; since += dt; Mood m = l.Mood; if (m != was) { was = m; since = 0; } Still = true; double rate = move ? 6 : 1e6; if (Moving && move) walk += dt * 7;
            for (int i = 0; i < Inky.Arms; i++) { double[] to = Pose(i, move ? Time : 1 + i * 0.3); if (pose[i] == null) { pose[i] = to; continue; } for (int k = 0; k < to.Length; k++) { if (Math.Abs(to[k] - pose[i][k]) > (k == 3 ? 0.8 : k == 2 ? 0.5 : 0.03)) Still = false; pose[i][k] = He.Ease(pose[i][k], to[k], l.Arm[i] != null ? rate * 2 : rate, dt); } }
            double low = m == Mood.Sleep ? -5 : m == Mood.Ink ? -3 : m == Mood.Waiting ? 2 : 0; low += move && !Calm && m != Mood.Sleep ? 0.8 * Wave(Time * 1.4) : 0; if (l.Music && move) low += 1.6 * Wave(Time * 6.2) * (Calm ? 0.5 : 1); if (Math.Abs(low - bob) > 0.8 || Math.Abs(Look.X - gaze) > 0.1) Still = false; bob = He.Ease(bob, low, rate, dt); gaze = He.Ease(gaze, Look.X, rate * 1.4, dt);
            double lid = m == Mood.Sleep ? 0.12 : Blinks ? 0.1 : m == Mood.Waiting || Glad || m == Mood.Happy ? 1.25 : 1; if (Math.Abs(lid - open) > 0.1) Still = false; open = He.Ease(open, lid, move ? 26 : 1e6, dt);
        }

        // Plates and visor belong to the skin: which material is at this point of the body.
        public int Skin(double x, double y, double z, double nz, ref double e)
        {
            double dx = (x - X) / Size, dy = (y - Y) / Size, h = (z - Z) / Size - bob, front = dx * cf + dy * sf, side = -dx * sf + dy * cf, az = Math.Atan2(side, front + 4), aa = Math.Abs(az), up = Math.Abs(h - 31 - 3.2 * aa);
            if (aa < 0.98 && up < (3.4 - 1.9 * aa) * open && !(split && aa < 0.10)) { double at = az + gaze * 0.62; e = 1.5 + (Math.Abs(at) < 0.13 ? 1.6 : 0); return Math.Abs(at) < 0.10 ? Mat.White : slit; }
            if (aa < 1.12 && up < 6.6 - 2.4 * aa) { e *= 0.8; return Mat.Dark; } double s_ = Math.Abs(side);
            if (h > 42 && Math.Abs(s_ - 7.5) < 0.9) { e = 1.1; return slit == Mat.Alert ? Mat.Alert : Mat.Line; } if (ridge && h > 44 && s_ < 2.2 && nz > 0) return Mat.Steel; if (crest && h > 38 && s_ < 1.3 && nz > 0) { e = 1.5; return Mat.White; }
            if (plates && h > 14 && h < 27 && s_ > 9.5) return h > 25.6 ? Mat.Dark : Mat.Brass; double band = (h + front * 0.55) % 13; if (band < 0) band += 13; if (h > 40 && s_ >= 8.5 && Math.Abs(band - 6.5) < 0.7) { e *= 0.7; return Mat.Dark; } return Mat.Armor;
        }

        public void Paint(Stage g, Inky l)
        {
            life = l; Mood m = l.Mood; pearl = l.Wears(1); split = l.Wears(2); plates = l.Wears(0); ridge = l.Wears(3); lights = l.Wears(4); crest = l.Wears(5); slit = m == Mood.Waiting || m == Mood.Ink ? Mat.Alert : pearl ? Mat.White : Mat.Visor; cf = Math.Cos(Face); sf = Math.Sin(Face);
            for (int i = 0; i < Inky.Arms; i++) if (pose[i] != null) Limb(g, i); Stage.Coat k = new Stage.Coat { Body = this, Tag = Head, Extra = Extra }; double S = Size; int parts = 34;
            for (int n = 0; n <= parts; n++) { double v = n * 7.0 / parts; int j = Math.Min(6, (int)v); v -= j; double b = knots[j, 0] + (knots[j + 1, 0] - knots[j, 0]) * v, h = knots[j, 1] + (knots[j + 1, 1] - knots[j, 1]) * v, r = knots[j, 2] + (knots[j + 1, 2] - knots[j, 2]) * v; g.Lump(X - cf * b * S, Y - sf * b * S, Z + (h + bob) * S, Math.Max(0.6, r * S), k); } g.Dress(k);
            if (l.News && m != Mood.Ink && m != Mood.Sleep) Sheet(g);
            if (m == Mood.Ink && (since < 4.6 || !Lounge.Moves)) Cloud(g);
        }
        void Limb(Stage g, int i)
        {
            double[] q = pose[i]; double S = Size, a = Face + root[i] * Math.PI / 180, x = X + Math.Cos(a) * 9 * S, y = Y + Math.Sin(a) * 9 * S, step = reach[i] * q[0] * S / Nodes; Sess s = life.Arm[i]; bool waits = s != null && s.Status == "waiting", on = s != null && s.Quiet == 0, glow = life.Mood == Mood.Happy, up = i % 2 == 0;
            double lift = Moving ? 7 * Math.Max(0, Wave(walk + (up ? 0 : Math.PI))) : 0, swing = Moving ? 0.16 * Wave(walk + (up ? 0 : Math.PI) - 1.2) : 0; Stage.Coat k = new Stage.Coat { Mat = Mat.Armor, Tag = i + 1, Extra = Extra + (Picked == i ? 0.45 : 0) }; double px = x, py = y, h = 0, r = 1;
            for (int n = 0; n <= Nodes; n++)
            {
                double u = n / (double)Nodes, an = a + q[1] * 2.1 * u * u + (q[4] + swing) * u * 2; x += Math.Cos(an) * step; y += Math.Sin(an) * step; r = (6.6 * Math.Pow(1 - u, 0.8) + 0.9) * S; double foot = Math.Exp(-Math.Pow((u - 0.02) / 0.22, 2)); h = Z + r * 0.8 + S * (Hang ? 14 + q[3] * u : (20 + bob) * foot + q[2] * Wave(u * Math.PI) + q[3] * u * u * u + lift * Wave(u * Math.PI));
                double run = (u * 5 - Time * (glow ? 3 : 1.6)) % 1; if (run < 0) run += 1; k.DirX = Math.Cos(an); k.DirY = Math.Sin(an); k.Wide = Math.Max(0.7, 1.1 * S); k.Top = u < 0.1 || u > 0.97 ? -1 : waits ? Mat.Alert : on && (!Lounge.Moves || run < 0.55) || glow && run < 0.5 ? Mat.Line : lights && n % 5 == 2 ? Mat.Line : n / 2 % 3 == 0 ? Mat.Steel : -1; g.Ball(x, y, h, r, k); px = x; py = y;
            }
            Tip[i] = g.At(x, y, h); if (s == null || life.Mood == Mood.Ink) return; g.Ball(px, py, h + r * 0.4, 2.1 * S, new Stage.Coat { Mat = waits ? Mat.Alert : on ? slit == Mat.Alert ? Mat.Line : slit : Mat.Steel, Tag = i + 1, Extra = 1.1 });
        }
        public const int News = 21;
        // A folded paper held up beside him, with lines of print on it.
        void Sheet(Stage g)
        {
            double S = Size, a = Face - 0.62, cx = X + Math.Cos(a) * 40 * S, cy = Y + Math.Sin(a) * 40 * S, ux = -Math.Sin(Face), uy = Math.Cos(Face), tilt = Lounge.Moves && !Calm ? 0.8 * Wave(Time * 1.1) : 0; Stage.Coat page = new Stage.Coat { Mat = Mat.Rim, Tag = News, Extra = 0.75 }, ink = new Stage.Coat { Mat = Mat.Dark, Tag = News };
            for (int v = 0; v <= 15; v++) for (int u = -7; u <= 7; u++) { bool print = u > -6 && u < 6 && (v == 12 || v == 13 && u < 3 || v < 10 && v > 1 && v % 3 == 0 && u != 0); g.Ball(cx + ux * u * 1.5 * S - Math.Cos(Face) * v * 0.5 * S, cy + uy * u * 1.5 * S - Math.Sin(Face) * v * 0.5 * S, Z + (6 + v * 1.5 + tilt) * S, 1.25 * S, print ? ink : page); }
        }
        // Ink rolls out from under him and thins away.
        void Cloud(Stage g)
        {
            double t = Lounge.Moves ? since : 1.2, S = Size; Stage.Coat k = new Stage.Coat { Mat = Mat.Dark, Tag = Loose };
            for (int i = 0; i < 40; i++) { double a = i * 2.399 + 0.6, u = t - i % 5 * 0.09; if (u <= 0) continue; double go = 1 - Math.Exp(-2.2 * u), d = (14 + i * 7 % 13 * 3.4 * go) * S, r = (3 + i % 5 * 1.5) * S * Math.Min(1, u * 5) * He.Clamp((4.6 - t) / 2.4); if (r > 0.6) g.Ball(X + Math.Cos(a) * d, Y + Math.Sin(a) * d, Z + (5 + i * 5 % 9 * 3.5 * go + u * 3) * S, r, k); }
        }
        public static double Grown(double growth) { return 0.74 + 0.26 * growth; }
    }
}
