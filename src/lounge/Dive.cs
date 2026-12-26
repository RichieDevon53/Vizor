using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    struct V3
    {
        public double X, Y, Z; public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V3 operator +(V3 a, V3 b) { return new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); } public static V3 operator -(V3 a, V3 b) { return new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); } public static V3 operator *(V3 a, double k) { return new V3(a.X * k, a.Y * k, a.Z * k); }
        public double Dot(V3 b) { return X * b.X + Y * b.Y + Z * b.Z; } public double Len { get { return Math.Sqrt(Dot(this)); } } public V3 Unit { get { return this * (1 / Math.Max(1e-9, Len)); } } public V3 Cross(V3 b) { return new V3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X); }
    }

    // A picture made of light: lines add up, bright spots bleed. GDI+ can do neither, and is ten times slower.
    class Light : IDisposable
    {
        public readonly int W, H; public readonly int[] P; public readonly Bitmap B; GCHandle pin; readonly int lw, lh, D; readonly float[] a, b;   // D: the glow is worked out on a picture this many times smaller, so it is as wide as the window is large
        public Light(int w, int h) { W = w; H = h; P = new int[w * h]; pin = GCHandle.Alloc(P, GCHandleType.Pinned); B = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, pin.AddrOfPinnedObject()); D = w * h > 900000 ? 8 : 4; lw = w / D + 1; lh = h / D + 1; a = new float[lw * lh * 3]; b = new float[lw * lh * 3]; }
        public void Dispose() { B.Dispose(); if (pin.IsAllocated) pin.Free(); }
        void Add(int i, int r, int g, int bl, int k)   // k: 0..256
        {
            int p = P[i], x = (p >> 16 & 255) + (r * k >> 8), y = (p >> 8 & 255) + (g * k >> 8), z = (p & 255) + (bl * k >> 8); P[i] = -16777216 | (x > 255 ? 255 : x) << 16 | (y > 255 ? 255 : y) << 8 | (z > 255 ? 255 : z);
        }
        // Strokes are collected and then drawn in strips, one per core, each in the order it was asked for. So the result is the same as one after the other.
        struct Stroke { public char K; public int Y0, Y1, X0, X1, N, S, E; public bool Flat; public double A, B, C, D, F, G; public Color C0, C1; public PointF[] P; }   // K: d dot, l line, f face
        Stroke[] todo = new Stroke[256]; int many; public bool Late;   // only when Late is set; otherwise each stroke is drawn at once, also from several threads
        void Put(Stroke s) { if (s.Y1 < 0 || s.Y0 >= H) return; if (!Late) { if (s.K == 'l') Line(s, 0, H - 1); else if (s.K == 'd') Dot(s, 0, H - 1); else Face(s, 0, H - 1); return; } if (many == todo.Length) Array.Resize(ref todo, many * 2); todo[many++] = s; }
        public void Flush()
        {
            if (many == 0) return; int n = many, strips = Math.Max(1, Math.Min(H / 8, Environment.ProcessorCount * 3)); many = 0;
            Parallel.For(0, strips, i => { int lo = H * i / strips, hi = H * (i + 1) / strips - 1; for (int k = 0; k < n; k++) if (todo[k].Y1 >= lo && todo[k].Y0 <= hi) { if (todo[k].K == 'l') Line(todo[k], lo, hi); else if (todo[k].K == 'd') Dot(todo[k], lo, hi); else Face(todo[k], lo, hi); } }); Array.Clear(todo, 0, n);
        }
        public void Dot(double x, double y, Color c, double k, double size)
        {
            if (!(Math.Abs(x) < 1e6 && Math.Abs(y) < 1e6)) return; int x0 = (int)Math.Floor(x - size / 2), y0 = (int)Math.Floor(y - size / 2), n = Math.Max(1, (int)Math.Round(size)), q = (int)(256 * Math.Min(1, k)); if (q < 3) return; Put(new Stroke { K = 'd', Y0 = y0, Y1 = y0 + n - 1, X0 = x0, X1 = x0 + n - 1, N = q, C0 = c });
        }
        void Dot(Stroke s, int lo, int hi) { int r = s.C0.R, g = s.C0.G, b = s.C0.B; for (int j = Math.Max(lo, s.Y0); j <= Math.Min(hi, s.Y1); j++) for (int i = Math.Max(0, s.X0); i <= Math.Min(W - 1, s.X1); i++) Add(j * W + i, r, g, b, s.N); }
        // Darkens a rectangle, so that text on it can be read.
        public void Shade(int x0, int y0, int x1, int y1, Color c, double k)
        {
            Flush(); x0 = Math.Max(0, x0); x1 = Math.Min(W, x1); y0 = Math.Max(0, y0); y1 = Math.Min(H, y1); if (x1 <= x0 || y1 <= y0) return; int q = (int)(256 * Math.Min(1, k)), rest = 256 - q, r = c.R * q, g = c.G * q, b = c.B * q;
            Parallel.For(y0, y1, y => { int[] pp = P; for (int i = y * W + x0, e = y * W + x1; i < e; i++) { int o = pp[i]; pp[i] = -16777216 | (r + (o >> 16 & 255) * rest >> 8) << 16 | (g + (o >> 8 & 255) * rest >> 8) << 8 | b + (o & 255) * rest >> 8; } });
        }
        // Soft on both sides, with its own strength at each end.
        public void Line(double x0, double y0, double x1, double y1, Color c, double k0, double k1, double w)
        {
            if (k0 < 0.008 && k1 < 0.008) return; double t0 = 0, t1 = 1, dx = x1 - x0, dy = y1 - y0; if (!Cut(-dx, x0 + 3, ref t0, ref t1) || !Cut(dx, W + 2 - x0, ref t0, ref t1) || !Cut(-dy, y0 + 3, ref t0, ref t1) || !Cut(dy, H + 2 - y0, ref t0, ref t1)) return;
            double kk = k1 - k0; x1 = x0 + dx * t1; y1 = y0 + dy * t1; k1 = k0 + kk * t1; x0 += dx * t0; y0 += dy * t0; k0 += kk * t0; dx = x1 - x0; dy = y1 - y0; bool flat = Math.Abs(dx) >= Math.Abs(dy); if (flat ? dx < 0 : dy < 0) { double q = x0; x0 = x1; x1 = q; q = y0; y0 = y1; y1 = q; q = k0; k0 = k1; k1 = q; dx = -dx; dy = -dy; }
            double len = Math.Max(0.5, flat ? dx : dy), m = (flat ? dy : dx) / len, from = flat ? x0 : y0, half = w / 2 * Math.Sqrt(1 + m * m) + 0.5; int s = (int)Math.Round(from), e = Math.Max(s, (int)Math.Round(from + len) - 1); Put(new Stroke { K = 'l', Flat = flat, S = s, E = e, Y0 = flat ? (int)(Math.Min(y0, y1) - half) - 1 : s, Y1 = flat ? (int)(Math.Max(y0, y1) + half) + 1 : e, A = flat ? y0 : x0, B = m, C = from, D = half, F = k0, G = (k1 - k0) / len, X0 = 0, C0 = c });
        }
        void Line(Stroke s, int top, int low)
        {
            bool flat = s.Flat; int a = Math.Max(flat ? 0 : top, s.S), e = Math.Min(flat ? W - 1 : low, s.E), jl = flat ? top : 0, jh = flat ? low : W - 1, r = s.C0.R, g = s.C0.G, b = s.C0.B; double len = s.E - s.S + 1, half = s.D;
            // Only the piece of a flat line that crosses this strip.
            if (flat && Math.Abs(s.B) > 1e-6) { double u0 = (top - half - s.A) / s.B, u1 = (low + half - s.A) / s.B; a = (int)Math.Max(a, s.C + Math.Min(u0, u1) - 1); e = (int)Math.Min(e, s.C + Math.Max(u0, u1) + 1); }
            for (int i = a; i <= e; i++)
            {
                double u = i - s.C, mid = s.A + s.B * u, k = (s.F + s.G * Math.Max(0, Math.Min(len, u))) * 256; int lo = Math.Max(jl, (int)Math.Ceiling(mid - half)), hi = Math.Min(jh, (int)Math.Floor(mid + half));
                for (int j = lo; j <= hi; j++) { double cov = half - Math.Abs(j - mid); int q = (int)(cov < 1 ? k * cov : k); if (q > 1) Add(flat ? j * W + i : i * W + j, r, g, b, q > 256 ? 256 : q); }
            }
        }
        static bool Cut(double p, double q, ref double t0, ref double t1) { if (p == 0) return q >= 0; double r = q / p; if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; } else { if (r < t0) return false; if (r < t1) t1 = r; } return true; }
        // A convex face that covers what is behind it; its colour runs from the top of the picture to the bottom.
        public void Face(PointF[] p, Color top, Color low, double k)
        {
            if (k < 0.01) return; float y0 = p[0].Y, y1 = y0; foreach (PointF q in p) { if (!(Math.Abs(q.X) < 1e6f && Math.Abs(q.Y) < 1e6f)) return; y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y); } Put(new Stroke { K = 'f', Y0 = (int)Math.Ceiling(y0), Y1 = (int)Math.Floor(y1), A = y0, B = Math.Max(1, y1 - y0), N = (int)(256 * Math.Min(1, k)), C0 = top, C1 = low, P = p });
        }
        void Face(Stroke s, int top, int bottom)
        {
            PointF[] p = s.P; int n = p.Length, kk = s.N, rest = 256 - kk; int[] pp = P;
            for (int y = Math.Max(top, s.Y0), to = Math.Min(bottom, s.Y1); y <= to; y++)
            {
                double l = 1e9, r = -1e9; for (int i = 0; i < n; i++) { PointF u = p[i], v = p[i + 1 == n ? 0 : i + 1]; if (u.Y == v.Y || y < u.Y && y < v.Y || y > u.Y && y > v.Y) continue; double x = u.X + (double)(v.X - u.X) * (y - u.Y) / (v.Y - u.Y); if (x < l) l = x; if (x > r) r = x; } if (r < l) continue;
                double g = (y - s.A) / s.B; int cr = (int)(s.C0.R + (s.C1.R - s.C0.R) * g) * kk, cg = (int)(s.C0.G + (s.C1.G - s.C0.G) * g) * kk, cb = (int)(s.C0.B + (s.C1.B - s.C0.B) * g) * kk, from = Math.Max(0, (int)Math.Ceiling(l)), e = Math.Min(W - 1, (int)Math.Floor(r));
                for (int i = y * W + from, z = y * W + e; i <= z; i++) { int o = pp[i]; pp[i] = -16777216 | (cr + (o >> 16 & 255) * rest >> 8) << 16 | (cg + (o >> 8 & 255) * rest >> 8) << 8 | cb + (o & 255) * rest >> 8; }
            }
        }
        public void Bloom(float k)
        {
            Flush();
            Parallel.For(0, lh, y =>
            {
                for (int x = 0; x < lw; x++)
                {
                    int r = 0, g = 0, l = 0, n = 0; for (int j = y * D, je = Math.Min(H, j + D); j < je; j += 2) for (int i = x * D, ie = Math.Min(W, i + D); i < ie; i += D / 4) { int p = P[j * W + i]; r += p >> 16 & 255; g += p >> 8 & 255; l += p & 255; n++; }
                    int o = (y * lw + x) * 3; if (n == 0) { a[o] = a[o + 1] = a[o + 2] = 0; continue; } a[o] = Math.Max(0, r / (float)n - 34); a[o + 1] = Math.Max(0, g / (float)n - 34); a[o + 2] = Math.Max(0, l / (float)n - 34);
                }
            });
            for (int pass = 0; pass < 2; pass++) { Blur(a, b, 3, lw, lh, lw * 3); Blur(b, a, lw * 3, lh, lw, 3); }
            Parallel.For(0, H, () => new float[lw * 3], (y, state, ln) =>
            {
                float half = (D - 1) / 2f, part = 1f / D, v = Math.Max(0, Math.Min(lh - 1.001f, (y - half) * part)); int y0 = (int)v; float fy = v - y0; int s = y0 * lw * 3; for (int i = 0; i < ln.Length; i++) ln[i] = (a[s + i] * (1 - fy) + a[s + ln.Length + i] * fy) * k; int[] pp = P; int n = y * W;
                for (int x = 0; x < W; x++, n++)
                {
                    float u = x < half ? 0 : (x - half) * part; if (u > lw - 1.001f) u = lw - 1.001f; int x0 = (int)u, o = x0 * 3; float fx = u - x0, f0 = 1 - fx;
                    int p = pp[n], r = (p >> 16 & 255) + (int)(ln[o] * f0 + ln[o + 3] * fx), g = (p >> 8 & 255) + (int)(ln[o + 1] * f0 + ln[o + 4] * fx), l = (p & 255) + (int)(ln[o + 2] * f0 + ln[o + 5] * fx); pp[n] = -16777216 | (r > 255 ? 255 : r) << 16 | (g > 255 ? 255 : g) << 8 | (l > 255 ? 255 : l);
                }
                return ln;
            }, ln => { });
        }
        // A running mean of seven along one direction.
        static void Blur(float[] f, float[] t, int step, int n, int rows, int row)
        {
            Parallel.For(0, rows, y => { for (int c = 0; c < 3; c++) { int o = y * row + c; float sum = 0; for (int i = -3; i <= 3; i++) sum += f[o + Math.Max(0, Math.Min(n - 1, i)) * step]; for (int i = 0; i < n; i++) { t[o + i * step] = sum / 7; sum += f[o + Math.Min(n - 1, i + 4) * step] - f[o + Math.Max(0, i - 3) * step]; } } });
        }
    }

    // Into a planet of ORBIT and out again: one camera from the planet's place on the map down to the city of its session.
    // Every building, tower, pad and light stands for something the session did. What is not known is said in words.
    class Dive
    {
        public const double Globe = 4000, Near = 172;   // the planet's radius and the camera's place over the city, in metres of this world
        public class Thing { public string Key, Name, Note; public char Kind; public double X, Z, Size, High, Born, Gone; public int Seed, Way; public char How; public RectangleF Box; public bool New; public int Floors = 1; public char Shape = 'o'; }   // Kind: f file, t test, p pad. Floors: how often a file was edited
        class Star { public double A, P, W; public V3 D; }
        public Sess S; public bool Taped; public Gateway Gw; public Func<Prompt, string, Task> Answer; public Action<Sess> Card = delegate { }; public Action<int> Side = delegate { }; public Action Closed = delegate { }; public Func<bool> Here = () => true;
        public Action<Graphics, double, double, int, int> Ship = delegate { }; public Func<string> Clock = () => ""; public Func<double> Now;
        readonly Lounge host; Rectangle R; public readonly List<Thing> Things = new List<Thing>(); readonly List<Hit> mine = new List<Hit>(); readonly List<Star> stars = new List<Star>();
        char mode = 'm'; double t, from = 1, time, up, turnBy, tiltBy, gate, speed, lastLog, sky, storm, bolt = 9, lift; int dir; bool grab; Point mouse, held; Sess next; Light pic; float[] low; bool[] land; string whyKey = ""; List<string> whyText = new List<string>(); int[] map; int mapW, mapH; PointF mapAt; double mapR = 9; bool fresh; Prompt asked; double askedAt; string sent = ""; int scroll; List<string> lines = new List<string>(); string linesKey = ""; Thing over;
        public Dive(Lounge l) { host = l; System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); Now = () => w.Elapsed.TotalSeconds; Answer = (p, v) => Gw.Answer(p, v); Random r = new Random(11); for (int i = 0; i < 150; i++) { double z = r.NextDouble() * 2 - 1, a = r.NextDouble() * Math.PI * 2, q = Math.Sqrt(1 - z * z); stars.Add(new Star { A = r.NextDouble() * Math.PI * 2, P = r.NextDouble(), W = 0.35 + 0.65 * r.NextDouble(), D = new V3(q * Math.Cos(a), z, q * Math.Sin(a)) }); } }
        public bool On { get { return mode != 'm'; } }
        public bool Flying { get { return mode == 'i' || mode == 'o' || mode == 's'; } }
        public bool City { get { return mode == 'c'; } }
        public bool Leaving { get { return mode == 'o'; } }

        /* ---- in, out and aside ---- */
        public void Open(Sess s, double radius, Rectangle r = default(Rectangle)) { if (r.Width > 0) R = r; S = s; mapR = Math.Max(4, radius); Fresh(); mode = 'i'; t = 0; from = 1; turnBy = tiltBy = 0; up = 1; fresh = true; Build(1.0); lastLog = 0; if (!Lounge.Moves) Skip(); }
        void Fresh() { Things.Clear(); asked = null; askedAt = Now(); sent = ""; scroll = 0; linesKey = ""; gate = 0; over = null; grab = false; storm = Bad ? 1 : 0; sky = Waits ? 1 : 0; lift = 0; bolt = 9; hub = null; inside = film = run = glue = false; into = at = 0; page = null; shown.Clear(); cars.Clear(); lastNo = firstNo = upto = 0; cum.Clear(); later.Clear(); ran.Clear(); List<Beat> b = Beats; seen = b.Count == 0 ? 0 : b[b.Count - 1].No; }
        public void Skip()
        {
            if (mode == 's' && next != null) { S = next; next = null; Fresh(); Build(0); }
            if (mode == 'o') { mode = 'm'; Things.Clear(); Closed(); return; } if (mode != 'i' && mode != 's') return; mode = 'c'; t = 0; up = 1; foreach (Thing x in Things) x.Born = time - 9;
        }
        // One level: out of a building, out of the replay of the turn, out of the city.
        public void Back() { if (mode == 'c' && inside) { inside = false; return; } if (mode == 'c' && film) { Live(); return; } if (mode == 's') Skip(); if (mode != 'i' && mode != 'c') return; from = U; mode = 'o'; t = 0; fresh = true; grab = false; if (!Lounge.Moves) Skip(); }
        public void Go(Sess s, int d) { if (s == null || s == S || mode == 'o') return; if (Flying) Skip(); next = s; dir = d; mode = 's'; t = 0; if (!Lounge.Moves) Skip(); }
        public void Drop() { mode = 'm'; Things.Clear(); }
        public void Shut() { Drop(); if (pic != null) pic.Dispose(); pic = null; map = null; }
        static double E(double x) { x = He.Clamp(x); return x * x * x * (x * (6 * x - 15) + 10); }
        static double Mix(double a, double b, double k) { return a + (b - a) * k; }
        const double InSecs = 1.3, OutSecs = 0.85, SideSecs = 1.0;
        // How far the camera is: 0 at the map, 1 over the city.
        double U { get { return mode == 'i' ? E((t - 0.14) / 1.12) : mode == 'o' ? from * (1 - E(t / OutSecs)) : 1; } }
        public bool Wants { get { bool w = fresh; if (mode == 'o' && !late && U < 0.2) { late = true; w = true; } return w; } } bool late;   // a new picture of the map is needed
        public void Map(Bitmap b, PointF at)
        {
            fresh = false; if (mode != 'o') late = false; mapW = b.Width; mapH = b.Height; mapAt = at; if (map == null || map.Length != mapW * mapH) map = new int[mapW * mapH];
            BitmapData d = b.LockBits(new Rectangle(0, 0, mapW, mapH), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb); try { for (int y = 0; y < mapH; y++) Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), map, y * mapW, mapW); } finally { b.UnlockBits(d); }
        }

        /* ---- the city is what the session did ---- */
        bool Bad { get { return S != null && (Tracker.Failed(S) && !S.Active); } }
        bool Waits { get { return S != null && S.Status == "waiting"; } }
        static int Hash(string s) { uint h = 2166136261; foreach (char c in s.ToLowerInvariant()) h = (h ^ c) * 16777619; h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; return (int)(h & 0x7fffffff); }
        public const int MostTests = 8, MostPads = 10;
        // Districts: every folder gets a lot of four files, and another one next to it when it is full. The last lot is shared by the folders that come too late.
        // A place depends only on the files that came before, so nothing ever moves while files are added.
        static readonly int[][] Lots = { new[] { 38, 0 }, new[] { -38, 0 }, new[] { 0, 1 }, new[] { 38, 1 }, new[] { -38, 1 }, new[] { 76, 0 }, new[] { -76, 0 }, new[] { 76, 1 }, new[] { -76, 1 }, new[] { 0, 2 }, new[] { 38, 2 }, new[] { -38, 2 }, new[] { 76, 2 }, new[] { -76, 2 }, new[] { 114, 1 }, new[] { -114, 1 } };
        const string Rest = "*"; static string DirOf(string f) { int i = f.LastIndexOf('\\'); return i < 0 ? "" : f.Substring(0, i); }
        public static int[] Plots(IList<string> files, out string[] owner)
        {
            owner = new string[Lots.Length]; int[] r = new int[files.Count], used = new int[Lots.Length]; int end = Lots.Length - 1;
            for (int i = 0; i < r.Length; i++)
            {
                string dir = DirOf(files[i]); int lot = -1, home = -1; double near = 1e9; for (int k = 0; k < end; k++) if (string.Equals(owner[k], dir, StringComparison.OrdinalIgnoreCase)) { if (home < 0) home = k; if (used[k] < 4 && lot < 0) lot = k; }
                if (lot < 0) { for (int k = 0; k < end; k++) if (owner[k] == null) { double d = home < 0 ? k : Math.Abs(Lots[k][0] - Lots[home][0]) + 41 * Math.Abs(Lots[k][1] - Lots[home][1]); if (d < near) { near = d; lot = k; } } if (lot >= 0) owner[lot] = dir; }
                if (lot < 0 && used[end] < 4) { lot = end; owner[lot] = Rest; } r[i] = lot < 0 ? -1 : lot * 4 + used[lot]++;
            }
            return r;
        }
        static double SlotX(int s) { return Lots[s / 4][0] + (s % 2 == 0 ? -7.2 : 7.2); }
        static double SlotZ(int s) { return 33 + 40 * Lots[s / 4][1] + (s % 4 < 2 ? -7.2 : 7.2); }
        static readonly string[] Style = "css scss sass less styl xaml".Split(' '), Paper = "md mdx txt rst adoc pdf doc docx html htm tex".Split(' '), Data = "json jsonl yaml yml toml xml csv tsv sql ini cfg conf env lock db sqlite".Split(' '), Picture = "png jpg jpeg gif svg webp ico bmp mp4 webm psd ase".Split(' '), Code = "cs py js jsx ts tsx mjs cjs vue svelte go rs java kt c h cpp hpp cc rb php swift sh bash ps1 bat lua dart scala r ex exs zig".Split(' ');
        public static char ShapeOf(string name) { string x = name.Substring(name.LastIndexOf('.') + 1).ToLowerInvariant(); return Style.Contains(x) ? 's' : Paper.Contains(x) ? 'd' : Data.Contains(x) ? 'j' : Picture.Contains(x) ? 'p' : Code.Contains(x) ? 'c' : 'o'; }
        static string Sort(char shape) { return shape == 's' ? "Style" : shape == 'd' ? "Document" : shape == 'j' ? "Data" : shape == 'p' ? "Picture" : shape == 'c' ? "Code" : "Other file"; }
        // One floor per edit. A very high building gets lower floors, never fewer.
        static double HighOf(int floors) { return 3 + Math.Min(42, floors * 3.5); }
        int[] slots = new int[0]; string[] owners = new string[0], keys = new string[0]; string plotted = "";
        void Survey() { List<string> f = S.Did.Files; string k = S.Id + "|" + string.Join("|", f.ToArray()); if (k == plotted) return; slots = Plots(f, out owners); keys = f.Select(x => "f" + x.ToLowerInvariant()).ToArray(); plotted = k; }
        void Build(double wait)
        {
            if (S == null) return; HashSet<string> keep = new HashSet<string>(); if (!Taped)
            {
                Survey(); List<string> files = S.Did.Files; Beat last = Beats.FindLast(b => b.Kind == 'f'); string fresh = last != null ? last.Key : files.Count > 0 ? files[files.Count - 1] : "";
                for (int i = 0; i < files.Count; i++)
                {
                    string f = files[i], key = keys[i]; int slot = slots[i], floors = FloorsOf(f); if (slot < 0 || floors < 1) continue; keep.Add(key); Thing old = Things.FirstOrDefault(x => x.Key == key && x.Gone == 0); bool now = string.Equals(f, fresh, StringComparison.OrdinalIgnoreCase); if (old != null) { old.New = now; old.Floors = floors; continue; }
                    double px = SlotX(slot), pz = SlotZ(slot); string name = f.Substring(f.LastIndexOf('\\') + 1); Things.Add(new Thing { Key = key, Kind = 'f', Name = name, Note = f, X = px, Z = pz, Way = slot, Seed = Hash(f), Size = 5.4, Floors = floors, Shape = ShapeOf(name), High = HighOf(floors), Born = time + wait + (wait > 0 ? (Math.Abs(px) + pz) * 0.0021 : 0), New = now });
                }
                int n = 0; foreach (Facts.Run r in S.Did.Tests.AsEnumerable().Reverse().Take(MostTests).Reverse())
                {
                    char past; if (Past && ran.TryGetValue(r.Key, out past)) { if (past == '-') { n++; continue; } } else past = 'L';
                    string key = "t" + r.Key; keep.Add(key); Thing x = Things.FirstOrDefault(q => q.Key == key && q.Gone == 0); char how = past != 'L' ? past : r.Bad ? 'f' : r.Ok ? 'k' : '?'; if (x == null) { while (Things.Any(q => q.Kind == 't' && q.Gone == 0 && q.Way == n)) n++; Things.Add(x = new Thing { Key = key, Kind = 't', X = 52 + n % 4 * 14, Z = -34 - n / 4 * 13, Way = n, Seed = Hash(key), Size = 3.6, High = 27, Born = time + wait + 0.15 + n * 0.06, How = how }); }
                    if (x.How != how) { x.How = how; x.Born = time; } x.Name = past == 'L' ? r.Say : past == 'f' ? "an earlier run failed" : "an earlier run, result not kept"; x.Note = r.Key;
                }
            }
            if (!Past) foreach (Moon m in S.Moons.Where(m => !m.Over).Take(MostPads))
            {
                string key = "p" + m.Id; keep.Add(key); Thing x = Things.FirstOrDefault(q => q.Key == key && q.Gone == 0); if (x == null) { int n = 0; while (Things.Any(q => q.Kind == 'p' && q.Way == n)) n++; Things.Add(x = new Thing { Key = key, Kind = 'p', X = -22 - n % 5 * 13, Z = -23 - n / 5 * 16, Way = n, Seed = Hash(key), Size = 5.2, Born = time + wait + 0.1 + n * 0.05 }); } x.Name = "Subagent"; x.Note = m.Tool == "" ? (Taped ? "its tools are counted, not kept" : "no tool seen yet") : "last tool: " + m.Tool.Substring(m.Tool.LastIndexOf("__") + (m.Tool.Contains("__") ? 2 : 1));
            }
            foreach (Thing x in Things) if (!keep.Contains(x.Key) && x.Gone == 0) x.Gone = time; Things.RemoveAll(x => x.Gone > 0 && time - x.Gone > (x.Kind == 'p' ? 1.6 : 0.7));
        }
        // Where the running tool strikes: the file or test it names, the pads for delegating, the sky for the web, else the core.
        public Thing Struck()
        {
            if (S == null || Taped) return null; string text = S.DoingText, act = S.Doing;
            if (act == "terminal") { string run = Facts.Runner(text.TrimStart('$', ' ')); return run == "" ? null : Things.FirstOrDefault(x => x.Kind == 't' && x.Note == run); }
            if (act == "edit" || act == "read" || act == "search") return Things.Where(x => x.Kind == 'f' && x.Gone == 0 && Names(text, x.Name)).OrderByDescending(x => x.Name.Length).FirstOrDefault();
            return act == "delegate" ? Things.LastOrDefault(x => x.Kind == 'p' && x.Gone == 0) : null;
        }
        static bool Names(string text, string file) { int i = text.IndexOf(file, StringComparison.OrdinalIgnoreCase); return i >= 0 && (i == 0 || !char.IsLetterOrDigit(text[i - 1])) && (i + file.Length == text.Length || !char.IsLetterOrDigit(text[i + file.Length])); }
        bool Working { get { return S.Status == "working" && S.Doing != "think" && S.Doing != "write"; } }

        /* ---- the gate ---- */
        public Prompt Open_ { get { return Taped || S == null || !Here() ? null : S.Prompts.FirstOrDefault(); } }
        string laid = ""; int nudge;
        public bool Young { get { return Now() - askedAt < 0.6; } }   // as on a card: a click that was meant for something else must not answer
        public void Choose(Prompt p, string value)
        {
            if (p == null || p != Open_ || p != asked || p.Kind != "approval" || p.Sending || Young || mode == 'o' || !p.Choices.Contains(value)) return; sent = p.Id;
            Answer(p, value).ContinueWith(x => Log.Write("dive answer: " + x.Exception.InnerException.GetType().Name), TaskContinuationOptions.OnlyOnFaulted);
        }
        public static string Label(string c) { return c == "once" ? "ALLOW ONCE" : c == "session" ? "ALLOW THIS SESSION" : c == "always" ? "ALWAYS ALLOW" : c == "deny" ? "DENY" : c.ToUpperInvariant(); }
        bool Gated { get { return !Taped && Waits && Here() && mode != 'o'; } }
        class Plan { public Rectangle Box, Text; public int Rows, WhyY, More, ButtonY, ErrorY; public List<string> Why = new List<string>(), Error = new List<string>(); }
        Plan Set()
        {
            Prompt p = Open_; Plan k = new Plan(); int w = Math.Max(300, Math.Min(620, R.Width - 24)), y = 32; bool ap = p != null && p.Kind == "approval"; string body = p == null ? sent != "" ? "Answer sent. Waiting for Hermes to go on." : "Asking Hermes for the question." : ap ? Px.Clean(p.Text) : Px.Prose(p.Text); string key = w + body; if (key != linesKey) { linesKey = key; lines = He.Wrap(body, ap ? He.Mono : He.Prose, w - 44); scroll = 0; }
            int most = Math.Max(3, (int)(R.Height * 0.4 - 130) / 18); k.Rows = Math.Min(most, lines.Count); k.Text = new Rectangle(14, y, w - 28, k.Rows * 18 + 12); y += k.Text.Height + 4; k.More = lines.Count > k.Rows ? y : 0; if (k.More > 0) y += 18; scroll = Math.Max(0, Math.Min(lines.Count - k.Rows, scroll));
            if (p != null && p.Why != "") { if (whyKey != w + p.Why) { whyKey = w + p.Why; whyText = He.Wrap(Px.Prose(p.Why), He.Small, w - 32); if (whyText.Count > 2) whyText = new List<string> { whyText[0], He.Fit(string.Join(" ", whyText.Skip(1).ToArray()), He.Small, w - 32) }; } k.Why = whyText; } k.WhyY = y + 1; y += k.Why.Count * 15 + 5; k.ButtonY = y; int n = ap ? p.Choices.Count : 0; if (p != null) y += (n > 4 ? 2 : 1) * 36; if (p != null && p.Error != "") { k.Error = He.Wrap(p.Error, He.Small, w - 32).Take(3).ToList(); k.ErrorY = y; y += k.Error.Count * 15 + 4; }
            k.Box = new Rectangle(R.X + (R.Width - w) / 2, R.Bottom - 10 - y, w, y); return k;
        }

        /* ---- input ---- */
        public bool Key(Keys k)
        {
            if (!On) return false; if (k == Keys.Escape) { if (Flying) Skip(); else Back(); return true; }
            if (inside && (k == Keys.Left || k == Keys.Right)) { Leaf(k == Keys.Left ? -1 : 1); return true; } if (k == Keys.Left || k == Keys.Right) { Side(k == Keys.Left ? -1 : 1); return true; }
            if (Gated && (k == Keys.Up || k == Keys.Down)) { scroll += k == Keys.Up ? -1 : 1; return true; }
            if (inside) { int d = k == Keys.Up ? -1 : k == Keys.Down ? 1 : k == Keys.PageUp ? -12 : k == Keys.PageDown ? 12 : k == Keys.Home ? -99999 : k == Keys.End ? 99999 : 0; if (d != 0) { roll += d; return true; } }
            if (film && k == Keys.Space) { if (!host.Repeat && !inside) Toggle(); return true; } return k == Keys.Enter || !Taped && k == Keys.Space;
        }
        public void Press(Point p, MouseButtons b)
        {
            if (b != MouseButtons.Left) return; mouse = p; if (Flying) { Skip(); return; } if (Gated && Set().Box.Contains(p)) return;
            if (film && !inside && Reel.Contains(p)) { if (p.X >= Line.X - 6 && p.X <= Line.Right + 6) { seek = true; run = false; Seek(p); } return; } if (inside && Frame().Box.Contains(p)) return; grab = true; held = down = p; moved = false;
        }
        // A click, not a drag: on a building or a test tower it goes inside, next to an open one it goes out.
        void Click() { if (mode != 'c') return; if (inside) { inside = false; return; } Thing b = Pick(down); if (b != null && b.Kind != 'p') Look(b); }
        Thing Pick(Point m)
        {
            PointF at = new PointF((float)((m.X - R.X) * scale), (float)((m.Y - R.Y) * scale)); if (Gated && Set().Box.Contains(m) || film && Reel.Contains(m)) return null;
            return Things.Where(b => b.Gone == 0 && b.Box.Contains(at)).OrderBy(b => (new V3(b.X, 0, b.Z) - eye).Len).FirstOrDefault();
        }
        public void Drag(Point p) { mouse = p; if (seek) { Seek(p); return; } if (!grab) return; if (!moved && Math.Abs(p.X - down.X) + Math.Abs(p.Y - down.Y) < 6) return; moved = true; turnBy -= (p.X - held.X) * 0.006; tiltBy = Math.Max(-0.22, Math.Min(0.6, tiltBy + (p.Y - held.Y) * 0.004)); held = p; }
        public void Release() { bool click = grab && !moved; grab = seek = false; if (click) Click(); }
        public void Wheel(int delta) { if (Gated && (!inside || Set().Box.Contains(mouse))) scroll += delta > 0 ? -2 : 2; else if (inside) roll += delta > 0 ? -3 : 3; }
        public void Lay(List<Hit> hits, Rectangle r)
        {
            R = r; mine.Clear(); doors.Clear(); extra.Clear(); List<Hit> to = mine; Action<Rectangle, string, int, bool, Action> add = (q, l, st, off, go) => { Hit h = new Hit { R = q, Label = l, Style = st, Off = off, Do = go }; to.Add(h); hits.Add(h); }; if (mode == 'o') return;
            int y = R.Y + 15, x = R.Right - 14; add(new Rectangle(x - 56, y, 56, 26), "BACK", 0, false, Back); x -= 62; if (!Taped) { add(new Rectangle(x - 92, y, 92, 26), "OPEN CARD", 0, !Here(), delegate { Card(S); }); x -= 98; } if (!inside) { add(new Rectangle(x - 24, y, 24, 26), ">", 0, false, delegate { Side(1); }); add(new Rectangle(x - 52, y, 24, 26), "<", 0, false, delegate { Side(-1); }); }
            to = extra; if (!Here()) { } else if (mode == 'c' && inside && into >= 0.95)
            {
                Holo w0 = Frame(); List<Edit> l = Pages(); if (hub.Kind == 'f' && l.Count > 1) { int i = l.IndexOf(page), b = w0.Box.Right - 12; add(new Rectangle(b - 62, w0.Box.Y + 9, 62, 24), "OLDER", 0, i <= 0, delegate { Leaf(1); }); add(new Rectangle(b - 130, w0.Box.Y + 9, 62, 24), "NEWER", 0, i >= l.Count - 1, delegate { Leaf(-1); }); }
                if (rows.Count > w0.Rows) add(new Rectangle(w0.Box.X + 14, w0.Box.Bottom - 21, w0.Box.Width - 28, 18), "more", 0, false, delegate { roll = roll + w0.Rows >= rows.Count ? 0 : roll + Math.Max(1, w0.Rows - 1); });
            }
            else if (mode == 'c' && !inside && film) { Rectangle b = Reel; add(new Rectangle(b.X + 8, b.Y + 9, 58, 26), run ? "PAUSE" : "PLAY", run ? 0 : 1, false, Toggle); add(new Rectangle(b.Right - 56, b.Y + 9, 48, 26), "LIVE", 0, false, Live); }
            else if (mode == 'c' && !inside && Beats.Count > 0 && !Gated) add(new Rectangle(R.Right - 14 - 136, R.Bottom - 38, 136, 26), "REPLAY THIS TURN", 0, false, Film);
            to = doors; if (!Gated) return; Plan k = Set(); Prompt p = Open_; if (k.More > 0) add(new Rectangle(k.Box.X + 14, k.Box.Y + k.More, k.Box.Width - 28, 18), "scroll", 0, false, delegate { scroll = scroll + k.Rows >= lines.Count ? 0 : scroll + k.Rows - 1; }); if (p == null) return;
            if (p.Kind != "approval" || p.Choices.Count == 0) { add(new Rectangle(k.Box.X + 14, k.Box.Y + k.ButtonY, 180, 30), "ANSWER ON THE CARD", 1, Young, delegate { Card(S); }); return; }
            // What allows once comes first and what refuses second, so neither moves when Hermes sends more.
            List<string> c = p.Choices.OrderBy(v => v == "once" ? 0 : v == "deny" ? 1 : 2).ToList(); int per = c.Count > 4 ? (c.Count + 1) / 2 : c.Count, w = (k.Box.Width - 28 - (per - 1) * 8) / per;
            // The window keeps a held button by its place and label. A pixel less makes it another one, as on the bridge.
            string held_ = p.Id + (Young ? " held" : ""); if (held_ != laid) { laid = held_; nudge = (nudge + 1) % 3; }
            for (int i = 0; i < c.Count; i++) { string v = c[i]; add(new Rectangle(k.Box.X + 14 + i % per * (w + 8), k.Box.Y + k.ButtonY + i / per * 36, w - nudge, 30), p.Sending ? i == 0 ? "SENDING" : "..." : He.Fit(Label(v), He.MonoB, w - 10), v == "once" ? 1 : 0, p.Sending || p != asked || Young, delegate { Choose(p, v); }); }
        }

        /* ---- frames ---- */
        public void Step(double dt)
        {
            if (!On) return; time += dt; t += dt; if (mode == 'i' && t >= InSecs) { mode = 'c'; t = 0; } if (mode == 'o' && t >= OutSecs) { Skip(); return; }
            if (mode == 's') { if (next != null && t >= SideSecs / 2) { S = next; next = null; Fresh(); Build(0.12); } if (t >= SideSecs) { mode = 'c'; t = 0; } } up = mode == 'o' ? Math.Max(0, 1 - t / 0.3) : 1;
            if (S != null) { Recount(); Play(dt); Build(0); Enter_(dt); } Prompt p = Gated ? Open_ : null; if (asked != null && asked.Error != "") sent = ""; if (p != asked) { asked = p; askedAt = Now(); if (p != null) { run = false; scroll = 0; if (p.Id != sent) sent = ""; } } if (!Waits) sent = "";
            bool m = Lounge.Moves; double k = m ? dt : 9; gate = He.Ease(gate, Gated ? 1 : 0, 5, k); lift = He.Ease(lift, Gated ? Math.Min(0.24, Set().Box.Height / (double)Math.Max(200, R.Height) * 0.42) : 0, 4, k); storm = He.Ease(storm, Bad ? 1 : 0, 2.5, k); sky = He.Ease(sky, Waits ? 1 : 0, 2.5, k); bolt += dt; if (Working && bolt > 1.7) bolt = 0;
        }

        /* ---- the camera ---- */
        V3 eye, right, upv, look; double f, px, py, log;
        void Aim(int w, int h, double k)
        {
            f = 1.08 * Math.Min(h, w * 0.66); double u = U, r0 = mapR * k, far = f * Globe / r0, d = Math.Exp(log = Mix(Math.Log(far), Math.Log(Near * Math.Max(1, 1.12 - 0.12 * w / (double)h)), u)), aside = 0; if (mode == 's') { double x = t / SideSecs, b = Math.Sin(Math.PI * He.Clamp(x)); d = Math.Exp(log = Mix(log, Math.Log(Globe * 3.2), Math.Pow(b, 0.8))); aside = (x < 0.5 ? -Math.Pow(2 * x, 2.6) : Math.Pow(2 * (1 - x), 2.6)) * dir * (w * 0.5 + f * 0.62); }
            double high = He.Clamp((Math.Log(d) - Math.Log(Globe * 0.9)) / 2.2), land = 1 - He.Clamp((Math.Log(d) - Math.Log(Near)) / (Math.Log(Globe * 5) - Math.Log(Near))); land = land * land * (3 - 2 * land);
            double el = Mix(1.38, 0.46 + tiltBy, land), yaw = Mix(-1.5, 0, land) + (turnBy + (Lounge.Moves ? 0.16 * Math.Sin(time * 0.09) : 0)) * land; V3 to = new V3(0, Mix(9, -Globe, high * high * (3 - 2 * high)), Mix(16, 0, high)); double near = hub == null || mode != 'c' ? 0 : E(into); bool shaft = hub != null && hub.Kind == 't';
            if (near > 0) { to = to + (At(hub.X, shaft ? 14 : 1, hub.Z) - to) * near; d = Math.Exp(Mix(Math.Log(d), Math.Log(shaft ? 52 : 56), near)); el = Mix(el, (shaft ? 0.2 : 0.4) + tiltBy * 0.5, near); }
            eye = to + new V3(Math.Cos(el) * Math.Sin(yaw), Math.Sin(el), -Math.Cos(el) * Math.Cos(yaw)) * d; look = (to - eye).Unit; right = new V3(0, 1, 0).Cross(look).Unit; upv = look.Cross(right);
            double c = E(He.Clamp(u * 1.5)); px = Mix(mapAt.X * k, w / 2.0, c) + aside; py = Mix(mapAt.Y * k, h * (0.53 - lift), c); if (near > 0) { if (shaft) px = Mix(px, w * 0.19, near); else py = Mix(py, h * 0.9, near); }
        }
        bool See(V3 p, out double x, out double y, out double z) { V3 d = p - eye; z = d.Dot(look); if (z < 1) { x = y = 0; return false; } x = px + d.Dot(right) * f / z; y = py - d.Dot(upv) * f / z; return true; }
        void Ray(V3 a, V3 b, Color c, double k0, double k1, double w) { double x0, y0, x1, y1, z; if (See(a, out x0, out y0, out z) && See(b, out x1, out y1, out z)) pic.Line(x0, y0, x1, y1, c, k0, k1, w); }
        // The ground is a ball: s metres from the city, in direction a.
        static V3 Land(double s, double a) { double q = s / Globe; return new V3(Globe * Math.Sin(q) * Math.Cos(a), Globe * Math.Cos(q) - Globe, Globe * Math.Sin(q) * Math.Sin(a)); }
        static V3 At(double x, double y, double z) { return new V3(x, y - (x * x + z * z) / (2 * Globe), z); }

        /* ---- drawing ---- */
        public void Draw(Graphics g, Rectangle r)
        {
            R = r; int real = Math.Max(1, (int)Math.Round(Ink.Scale(g))), w = R.Width * real, h = R.Height * real; if (pic == null || pic.W != w || pic.H != h) { if (pic != null) pic.Dispose(); pic = new Light(w, h) { Late = true }; } Skin s = He.T; double k = scale = real, big = Math.Max(1, h / 700.0); Aim(w, h, k);
            double rate = mode == 'i' || mode == 'o' || mode == 's' ? Math.Abs(log - lastLog) / Math.Max(0.005, Math.Min(0.1, time - drawn)) : 0; if (lastLog == 0) rate = 0; speed = He.Ease(speed, rate, 30, 0.03); lastLog = log; drawn = time; if (mode == 'c') { speed = 0; lastLog = 0; }
            double alt = (eye - new V3(0, -Globe, 0)).Len - Globe, flash = Flying && mode != 's' ? Math.Exp(-Math.Pow((Math.Log(Math.Max(1, alt)) - 7.4) / 0.62, 2)) * Math.Min(1, speed / 5) : 0;
            Sky(w, h, k, alt, flash); Stars(w, h, alt, big, flash); Ground(alt, big); if (alt < Globe * 2) Town(big); if (hub != null && mode == 'c') Beam(k, big); pic.Bloom((float)(0.85 - 0.25 * flash)); if (hub != null && mode == 'c') Glass(k); pic.Flush(); g.CompositingMode = CompositingMode.SourceCopy; Ink.Blit(g, pic.B, R.X, R.Y); g.CompositingMode = CompositingMode.SourceOver;
            if (mode == 'i' || mode == 'o') Lock(g, k); if (alt < Globe) Ships(g, k); Words(g, k);
        }
        double drawn;
        // Space, planet and air in one go: a ray for every few pixels, with the light in between spread out and roughened, so dark colours have no steps.
        void Sky(int w, int h, double k, double alt, double flash)
        {
            int q = w * h > 900000 ? 7 : 3, cw = w / q + 2, ch = h / q + 2; if (low == null || low.Length != cw * ch * 4) low = new float[cw * ch * 4]; Skin s = He.T; V3 o = eye - new V3(0, -Globe, 0), l = look, rt = right, u0 = upv; double c0 = o.Dot(o) - Globe * Globe, ol = o.Len, ff = f, cx = px, cy = py, now = time;
            Color hue = He.Mix(He.Mix(Tone, s.Tension, storm), s.Tension, sky * (0.75 + 0.12 * Math.Sin(time * 2.2))); double calm = 1 - Math.Max(storm, sky * 0.5), dim = mode == 'i' ? He.Clamp(t / 0.14) : mode == 'o' ? He.Clamp((OutSecs - t) / 0.14) : 1; V3 sun = new V3(-0.55, 0.32, 0.77).Unit; double flick = storm > 0.05 && Lounge.Moves ? storm * Math.Pow(Math.Max(0, Math.Sin(time * 0.9) * Math.Sin(time * 2.3)), 6) * 0.5 : 0, inside = Math.Exp(-Math.Max(0, alt) / 900);
            // One ray through a pixel; true when it meets the ground.
            Func<double, double, float[], int, bool> ray = (sx, sy, to, i) =>
            {
                {
                    V3 d = (l * ff + rt * (sx - cx) + u0 * (cy - sy)).Unit; double b = o.Dot(d), disc = b * b - c0, glow, body = 0, cover = 0, white = 0;
                    if (disc > 0 && b < 0)
                    {
                        V3 n = (o + d * (-b - Math.Sqrt(disc))) * (1 / Globe); double rim = 1 + n.Dot(d); rim = rim < 0 ? 0 : rim; double lit = Math.Max(0, n.Dot(sun)); glow = (0.5 - 0.3 * inside) * rim * rim * rim + (0.10 - 0.065 * inside) * lit + 0.015; double near = (n - new V3(0, 1, 0)).Len * Globe; glow += 0.13 * Math.Exp(-near * near / 12000) * inside; body = 1; cover = 1;
                    }
                    else
                    {
                        double m = b < 0 ? Math.Sqrt(Math.Max(0, ol * ol - b * b)) : ol, up1 = b > 0 ? b / ol : 0, a = (m - Globe) / Globe; glow = (0.62 - 0.36 * inside) * Math.Exp(-a * 9) * Math.Exp(-up1 * (6.5 + 3 * inside));
                        if (inside > 0.02 && up1 >= 0) { double az = Math.Atan2(d.X, d.Z), v = Math.Sin(az * 5 + now * 0.11 + 1.7 * Math.Sin(az * 2.3 - now * 0.07)), band = Math.Exp(-Math.Pow((up1 - 0.2 - 0.05 * v) / 0.05, 2)); glow += inside * calm * 0.10 * band * (0.6 + 0.4 * Math.Sin(az * 31 + now * 0.6)); double cl = 0.5 + 0.5 * Math.Sin(az * 7 + up1 * 19 + now * 0.2 + 2 * Math.Sin(az * 3 - up1 * 9)); glow += inside * storm * cl * (0.14 + flick) * Math.Exp(-up1 * 2.5); white = flick * 0.12 * cl * inside; }
                        cover = Math.Min(1, glow * 1.4);
                    }
                    glow = glow * dim * (1 - 0.6 * flash) + flash * 0.34; white = white * dim + flash * flash * 0.07; double bg = 1 - 0.45 * body * dim; to[i] = (float)(s.Bg.R * bg + hue.R * glow + s.Fg.R * white); to[i + 1] = (float)(s.Bg.G * bg + hue.G * glow + s.Fg.G * white); to[i + 2] = (float)(s.Bg.B * bg + hue.B * glow + s.Fg.B * white); to[i + 3] = (float)(cover * dim); return body > 0;
                }
            };
            if (land == null || land.Length != cw * ch) land = new bool[cw * ch]; Parallel.For(0, ch, y => { for (int x = 0; x < cw; x++) land[y * cw + x] = ray(x * q, y * q, low, (y * cw + x) * 4); });
            // The map lies in the plane of the planet: the same camera comes closer to both.
            double grow = f * Globe / Math.Max(1, ol) / (mapR * k), seen = map == null || mode == 'c' || mode == 's' ? 0 : Math.Max(0, 1 - Math.Log(Math.Max(1, grow)) / Math.Log(16)) * (1 - 0.45 * dim); int[] pp = pic.P, mp = map; int mw = mapW, mh = mapH; double ms = mapW / (double)R.Width; float br = s.Bg.R, bg2 = s.Bg.G, bb = s.Bg.B, part = 1f / q;
            Parallel.For(0, h, () => new float[cw * 4 + 4], (y, state, ln) =>
            {
                float v = y / (float)q; int y0 = (int)v; float fy = v - y0; int row = y0 * cw * 4, n = y * w; double my = (y / k - cy / k) / grow * ms + mapAt.Y * ms; int iy = (int)Math.Floor(my); double gy = my - iy; bool use = seen > 0.01 && iy >= 0 && iy < mh - 1, edge = false; int wide = cw * 4; for (int i = 0; i < wide; i++) ln[i] = low[row + i] * (1 - fy) + low[row + wide + i] * fy;
                for (int x = 0; x < w; x++)
                {
                    int cxx = x / q, i = cxx * 4; float fx = (x - cxx * q) * part, f0 = 1 - fx, rr = ln[i] * f0 + ln[i + 4] * fx, gg = ln[i + 1] * f0 + ln[i + 5] * fx, ll = ln[i + 2] * f0 + ln[i + 6] * fx, cov = use ? ln[i + 3] * f0 + ln[i + 7] * fx : 0;
                    // Where sky and ground meet in one cell every pixel gets its own ray, so the horizon has no steps.
                    if (cxx * q == x) { int c = y0 * cw + cxx; edge = land[c] != land[c + 1] || land[c] != land[c + cw] || land[c] != land[c + cw + 1]; } if (edge) { ray(x, y, ln, wide); rr = ln[wide]; gg = ln[wide + 1]; ll = ln[wide + 2]; cov = ln[wide + 3]; }
                    if (use && cov < 0.99f)
                    {
                        double mx = (x / k - cx / k) / grow * ms + mapAt.X * ms; int ix = (int)Math.Floor(mx); if (ix >= 0 && ix < mw - 1)
                        {
                            float gx = (float)(mx - ix), hy = (float)gy, e0 = (1 - gx) * (1 - hy), e1 = gx * (1 - hy), e2 = (1 - gx) * hy, e3 = gx * hy, a = (float)seen * (1 - cov); int at = iy * mw + ix, p0 = mp[at], p1 = mp[at + 1], p2 = mp[at + mw], p3 = mp[at + mw + 1];
                            rr += ((p0 >> 16 & 255) * e0 + (p1 >> 16 & 255) * e1 + (p2 >> 16 & 255) * e2 + (p3 >> 16 & 255) * e3 - br) * a; gg += ((p0 >> 8 & 255) * e0 + (p1 >> 8 & 255) * e1 + (p2 >> 8 & 255) * e2 + (p3 >> 8 & 255) * e3 - bg2) * a; ll += ((p0 & 255) * e0 + (p1 & 255) * e1 + (p2 & 255) * e2 + (p3 & 255) * e3 - bb) * a;
                        }
                    }
                    float dither = Rough[(y & 3) << 2 | x & 3]; int r1 = (int)(rr + dither), g1 = (int)(gg + dither), b1 = (int)(ll + dither); pp[n + x] = -16777216 | (r1 < 0 ? 0 : r1 > 255 ? 255 : r1) << 16 | (g1 < 0 ? 0 : g1 > 255 ? 255 : g1) << 8 | (b1 < 0 ? 0 : b1 > 255 ? 255 : b1);
                }
                return ln;
            }, ln => { });
        }
        static readonly float[] Rough = new[] { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 }.Select(x => (x + 0.5f) / 16).ToArray();
        Color Tone { get { Skin s = He.T; return S == null || S.Active || S.Unseen ? s.Accent : He.Mix(s.Fg3, s.Accent, 0.45); } }
        void Stars(int w, int h, double alt, double big, double flash)
        {
            Skin s = He.T; double air = Math.Exp(-Math.Max(0, alt) / 2500), run = mode == 's' ? Math.Sin(Math.PI * He.Clamp(t / SideSecs)) : Math.Min(1, speed / 6); V3 o = eye - new V3(0, -Globe, 0); double c0 = o.Dot(o) - Globe * Globe;
            if (mode != 'i' || t > 0.05) foreach (Star q in stars.Take(110)) { double z = q.D.Dot(look); if (z < 0.05) continue; double x = px + q.D.Dot(right) * f / z, y = py - q.D.Dot(upv) * f / z, b = o.Dot(q.D); if (b < 0 && b * b > c0) continue; double kk = (1 - run) * q.W * (1 - air * 0.6 * (1 - Math.Min(1, Math.Max(0, b / o.Len) * 3))) * (mode == 'i' || mode == 'o' ? He.Clamp(U * 4) : 1); pic.Dot(x, y, s.Fg, kk * 0.7, big * (q.W > 0.85 ? 2 : 1)); }
            if (run < 0.03) return;
            if (mode == 's') { double x01 = t / SideSecs; foreach (Star q in stars) { double depth = 0.4 + q.W, x = Mod(q.P - dir * x01 * 2.4 * depth, 1) * (w + 400) - 200, y = Mod(q.A * 0.7, 1) * h, l = run * 190 * depth * Math.Sin(Math.PI * x01) * big; pic.Line(x, y, x + dir * l, y, He.Mix(s.Fg, s.Accent, q.P), 0.75 * run * q.W, 0, 1.2 * big); } return; }
            // Dust close to the camera flies outwards from the point it heads for. Its place depends on the way alone, so it runs back on the way out.
            double way = -log * 0.42, tail = Math.Min(0.34, speed * 0.026), size = Math.Sqrt(w * w + h * h) * 0.62; foreach (Star q in stars) { double p = Mod(q.P + way * (0.6 + 0.4 * q.W), 1), p0 = Math.Max(0, p - tail), a = size * Math.Pow(p, 2.4) + 7, b = size * Math.Pow(p0, 2.4) + 5, cx = Math.Cos(q.A), sy = Math.Sin(q.A); pic.Line(px + cx * a, py + sy * a, px + cx * b, py + sy * b, He.Mix(s.Fg, s.Accent, q.W * 0.8), run * Math.Min(1, p * 3) * q.W, 0, big * (0.8 + 1.7 * p)); }
        }
        static double Mod(double a, double n) { return a - Math.Floor(a / n) * n; }
        // Rings and spokes around the city, each ring wider than the last: from any height some are the right size, so the speed can be seen.
        void Ground(double alt, double big)
        {
            Skin s = He.T; Color c = He.Mix(He.Mix(Tone, s.Tension, Math.Max(storm, sky) * 0.7), s.Fg3, 0.25); double dim = mode == 'i' ? He.Clamp(t / 0.2) : mode == 'o' ? He.Clamp((OutSecs - t) / 0.2) : 1; V3 mid = new V3(0, -Globe, 0); double[] xs = new double[61], ys = new double[61]; bool[] ok = new bool[61]; double z, dist = (eye - new V3(0, 0, 0)).Len;
            for (int i = 0; i < 20; i++)
            {
                double r = 26 * Math.Pow(2, i * 0.5); if (r > Globe * 3.05) break; double size = r * f / Math.Max(dist, r * 0.5); if (size < 7) continue; double k = dim * Math.Min(1, (size - 7) / 30) * (i % 2 == 0 ? 0.34 : 0.17) * (r < 150 ? 0.6 : 1); int n = r < 100 ? 40 : 60;
                for (int j = 0; j <= n; j++) { V3 p = Land(r, j * Math.PI * 2 / n); ok[j] = (p - mid).Dot(eye - p) > 0 && See(p, out xs[j], out ys[j], out z); } for (int j = 0; j < n; j++) if (ok[j] && ok[j + 1]) pic.Line(xs[j], ys[j], xs[j + 1], ys[j + 1], c, k, k, big);
            }
            for (int a = 0; a < 24; a++) { bool had = false; double x0 = 0, y0 = 0; for (int j = 0; j <= 20; j++) { double r = 110 * Math.Pow(Globe * 3.05 / 110, j / 20.0); V3 p = Land(r, a * Math.PI / 12); double x, y; bool v = (p - mid).Dot(eye - p) > 0 && See(p, out x, out y, out z); if (!v) { had = false; continue; } See(p, out x, out y, out z); double k = dim * (a % 6 == 0 ? 0.30 : 0.14) * Math.Min(1, r * f / Math.Max(dist, r * 0.5) / 40); if (had) pic.Line(x0, y0, x, y, c, k, k, big); x0 = x; y0 = y; had = true; } }
        }

        // One block with faces and lit edges, grown to a part of its height.
        void Block(double x, double z, double wx, double wz, double y0, double y1, Color edge, Color face, double solid, double line, double big, double skew = 0)
        {
            V3[] v = new V3[8]; for (int i = 0; i < 8; i++) { bool top = i > 3; int c = i % 4; v[i] = At(x + (c == 1 || c == 2 ? wx : -wx) + (top ? skew : 0), top ? y1 : y0, z + (c > 1 ? wz : -wz)); } PointF[] p = new PointF[8]; double a, b, q; for (int i = 0; i < 8; i++) { if (!See(v[i], out a, out b, out q)) return; p[i] = new PointF((float)a, (float)b); }
            Skin s = He.T; int[][] sides = { new[] { 0, 1 }, new[] { 1, 2 }, new[] { 2, 3 }, new[] { 3, 0 } }; double[] nx = { 0, 1, 0, -1 }, nz = { -1, 0, 1, 0 };
            for (int i = 0; i < 4; i++) { bool front = nx[i] * (eye.X - x - nx[i] * wx) + nz[i] * (eye.Z - z - nz[i] * wz) > 0; if (!front) continue; int c = sides[i][0], d = sides[i][1]; double shade = i % 2 == 0 ? 1 : 0.55; pic.Face(new[] { p[c], p[d], p[d + 4], p[c + 4] }, He.Mix(s.Bg, face, 0.42 * shade), He.Mix(s.Bg, face, 0.08 * shade), solid); pic.Line(p[c].X, p[c].Y, p[d].X, p[d].Y, edge, line * 0.6, line * 0.6, big); pic.Line(p[c].X, p[c].Y, p[c + 4].X, p[c + 4].Y, edge, line * 0.45, line, big * 1.2); pic.Line(p[d].X, p[d].Y, p[d + 4].X, p[d + 4].Y, edge, line * 0.45, line, big * 1.2); }
            pic.Face(new[] { p[4], p[5], p[6], p[7] }, He.Mix(s.Bg, face, 0.5), He.Mix(s.Bg, face, 0.3), solid); for (int i = 0; i < 4; i++) pic.Line(p[4 + i].X, p[4 + i].Y, p[4 + (i + 1) % 4].X, p[4 + (i + 1) % 4].Y, edge, line, line, big * 1.2);
        }
        // Like a block, but with N corners and a top that may be narrower.
        void Prism(double x, double z, double r0, double r1, double y0, double y1, int n, double turn, Color edge, Color face, double solid, double line, double big)
        {
            PointF[] lo = new PointF[n], hi = new PointF[n]; double a, b, q; for (int i = 0; i < n; i++) { double u = turn + i * Math.PI * 2 / n, c = Math.Cos(u), d = Math.Sin(u); if (!See(At(x + c * r0, y0, z + d * r0), out a, out b, out q)) return; lo[i] = new PointF((float)a, (float)b); if (!See(At(x + c * r1, y1, z + d * r1), out a, out b, out q)) return; hi[i] = new PointF((float)a, (float)b); }
            Skin s = He.T; for (int i = 0; i < n; i++) { int j = (i + 1) % n; double u = turn + (i + 0.5) * Math.PI * 2 / n, nx = Math.Cos(u), nz = Math.Sin(u), m = r0 * Math.Cos(Math.PI / n); if (nx * (eye.X - x - nx * m) + nz * (eye.Z - z - nz * m) <= 0) continue; double shade = 0.5 + 0.5 * Math.Max(0, -nz); pic.Face(new[] { lo[i], lo[j], hi[j], hi[i] }, He.Mix(s.Bg, face, 0.42 * shade), He.Mix(s.Bg, face, 0.08 * shade), solid); pic.Line(lo[i].X, lo[i].Y, lo[j].X, lo[j].Y, edge, line * 0.6, line * 0.6, big); pic.Line(lo[i].X, lo[i].Y, hi[i].X, hi[i].Y, edge, line * 0.4, line * 0.8, big); pic.Line(lo[j].X, lo[j].Y, hi[j].X, hi[j].Y, edge, line * 0.4, line * 0.8, big); }
            pic.Face(hi, He.Mix(s.Bg, face, 0.5), He.Mix(s.Bg, face, 0.3), solid); for (int i = 0; i < n; i++) pic.Line(hi[i].X, hi[i].Y, hi[(i + 1) % n].X, hi[(i + 1) % n].Y, edge, line, line, big * 1.2);
        }
        // A line around the sides that can be seen: the edge between two floors.
        void Band(double x, double z, double wx, double wz, double y, Color c, double k, double big)
        {
            double fz = eye.Z < z - wz ? -wz : eye.Z > z + wz ? wz : 0, fx = eye.X < x - wx ? -wx : eye.X > x + wx ? wx : 0; if (fz != 0) Ray(At(x - wx, y, z + fz), At(x + wx, y, z + fz), c, k, k, big); if (fx != 0) Ray(At(x + fx, y, z - wz), At(x + fx, y, z + wz), c, k * 0.6, k * 0.6, big);
        }
        void Quad(V3 a, V3 b, V3 c, V3 d, Color edge, Color face, double solid, double line, double big)
        {
            V3[] v = { a, b, c, d }; PointF[] p = new PointF[4]; double x, y, z; for (int i = 0; i < 4; i++) { if (!See(v[i], out x, out y, out z)) return; p[i] = new PointF((float)x, (float)y); } Skin s = He.T; pic.Face(p, He.Mix(s.Bg, face, 0.4), He.Mix(s.Bg, face, 0.12), solid); for (int i = 0; i < 4; i++) pic.Line(p[i].X, p[i].Y, p[(i + 1) % 4].X, p[(i + 1) % 4].Y, edge, line, line, big * 1.2);
        }
        void Dash(V3 a, V3 b, Color c, double k, double big) { int n = Math.Max(1, (int)((b - a).Len / 1.7)); for (int i = 0; i < n; i++) Ray(a + (b - a) * ((i + 0.2) / n), a + (b - a) * ((i + 0.75) / n), c, k, k, big); }
        void Plan3(double x, double z, double w, double h, Color c, double k, double big) { for (int i = 0; i < 4; i++) { double ax = i == 0 || i == 3 ? -w : w, az = i < 2 ? -w : w, bx = i < 2 ? w : -w, bz = i == 1 || i == 2 ? w : -w; Dash(At(x + ax, 0.2, z + az), At(x + bx, 0.2, z + bz), c, k, big); Dash(At(x + ax, h, z + az), At(x + bx, h, z + bz), c, k, big); Dash(At(x + ax, 0.2, z + az), At(x + ax, h, z + az), c, k, big); } }
        double Grown(Thing b) { double p = Lounge.Moves ? He.Clamp((time - b.Born) / 0.62) : 1; if (b.Gone > 0) p *= Lounge.Moves ? He.Clamp(1 - (time - b.Gone) / 0.6) : 0; return p * up; }
        double Drawn { get { return Lounge.Moves ? up * (mode == 'i' ? He.Clamp((t - 0.95) / 0.3) : mode == 's' ? next != null ? 1 : He.Clamp((t / SideSecs - 0.6) / 0.3) : 1) : 1; } }
        void Town(double big)
        {
            Skin s = He.T; double sure = Drawn; if (sure > 0.01) { Road(big, sure); } List<KeyValuePair<double, Action>> l = new List<KeyValuePair<double, Action>>(); Action<double, double, Action> add = (x, z, a) => l.Add(new KeyValuePair<double, Action>((new V3(x, 0, z) - eye).Len, a));
            // What stands between the camera and the open building sinks away while it comes closer.
            double near = hub == null || mode != 'c' ? 0 : E(into), stand = hub == null ? 0 : (new V3(hub.X, 0, hub.Z) - eye).Len; Func<double, double, double> clear = (x, z) => near > 0 && (new V3(x, 0, z) - eye).Len < stand + 9 ? 1 - near : 1;
            if (sure > 0.01) { Districts(sure * (1 - near * 0.7), big); foreach (Car c in cars) { Car q = c; V3 a = Along(c, c.Way0); add(a.X, a.Z, () => Drive(q, big)); } if (up == 1) Crane(add, big, 1 - near); }
            foreach (Thing b in Things) { Thing q = b; double p = b.Kind == 'p' ? Lounge.Moves ? He.Clamp((time - b.Born) / 0.4) * up * (b.Gone > 0 ? He.Clamp(1.6 - (time - b.Gone)) : 1) : 1 : Grown(b); b.Box = RectangleF.Empty; if (b != hub) p *= clear(b.X, b.Z); if (p <= 0.01) continue; add(b.X, b.Z, () => { if (q.Kind == 'f') House(q, p, big); else if (q.Kind == 't') Tower(q, p, big); else Pad(q, p, big); }); }
            double free = clear(0, 24), open = clear(0, -14); add(0, 24, () => Core(sure * free, big)); if (gate * open > 0.02) add(0, -14, () => Gate(gate * sure * open, big)); foreach (KeyValuePair<double, Action> x in l.OrderByDescending(x => x.Key)) x.Value(); if (S != null && Working && up == 1 && !Past && near < 0.2 && (mode == 'c' || t > 1.1 && mode == 'i')) Strike(big); if (storm > 0.05) Rain(big);
        }
        void Mark(Thing b, double w, double h) { double x0, y0, x1, y1, z; if (See(At(b.X, 0, b.Z), out x0, out y0, out z) && See(At(b.X, h, b.Z), out x1, out y1, out z)) { double half = w * f / z * 1.25; b.Box = RectangleF.FromLTRB((float)(x0 - half), (float)(y1 - half * 0.4), (float)(x0 + half), (float)(y0 + half * 0.4)); } }
        void House(Thing b, double p, double big)
        {
            Skin s = He.T; bool hot = b == over; Color edge = hot ? s.Fg : b.New ? s.Accent : He.Mix(s.Inflow, s.Accent, 0.45), face = He.Mix(s.Inflow, s.Accent, 0.6); double rise = He.Quart(p / 0.55), solid = He.Clamp((p - 0.4) / 0.4) * 0.93, line = 0.35 + 0.45 * p + (hot ? 0.3 : 0), h = b.High * rise, w = b.Size; int n = b.Floors, skip = 1; double tall = h / Math.Max(1, n); Mark(b, w, b.High); if (b == hub && into > 0.4 && mode == 'c') { Unfold(b, E((into - 0.4) / 0.6), h, big); return; }
            double x0, y0, z0; if (See(At(b.X, 0, b.Z), out x0, out y0, out z0)) while (tall * skip * f / z0 < 3.2 && skip < n) skip++;
            for (int i = 0; i < 4; i++) { double q = w + 2; Ray(At(b.X + (i == 0 || i == 3 ? -q : q), 0, b.Z + (i < 2 ? -q : q)), At(b.X + (i < 2 ? q : -q), 0, b.Z + (i == 0 ? -q : i == 1 ? q : i == 2 ? q : -q)), edge, 0.22 * p, 0.22 * p, big); }
            Color lamp = He.Mix(face, s.Fg, 0.45); double glow = solid * 0.9, u0, v0; char k = b.Shape;
            if (k == 's') { Prism(b.X, b.Z, w * 1.12, w * 1.12, 0, h, 6, 0.3, edge, face, solid, line, big); for (int i = skip; i < n; i += skip) Hoop6(b.X, i * tall, b.Z, w * 1.14, 6, 0.3, edge, glow * 0.6, big); }
            else if (k == 'j') { Prism(b.X, b.Z, w, w, 0, h, 12, 0, edge, face, solid, line * 0.8, big); for (int i = skip; i < n; i += skip) { Hoop6(b.X, i * tall, b.Z, w * 1.05, 12, 0, lamp, glow * 0.8, big * 1.4); } }
            else if (k == 'o') { Prism(b.X, b.Z, w * 1.2, w * 0.75, 0, h, 4, 0, edge, face, solid, line, big); for (int i = skip; i < n; i += skip) Hoop6(b.X, i * tall, b.Z, w * (1.22 - 0.45 * i / n), 4, 0, edge, glow * 0.6, big); }
            else
            {
                double wx = k == 'c' ? w : w * 1.15, wz = k == 'c' ? w : w * (k == 'd' ? 0.5 : 0.3), side = eye.Z < b.Z ? -1 : 1, front = b.Z + side * (wz + 0.05); Block(b.X, b.Z, wx, wz, 0, h, edge, face, solid, line, big); for (int i = skip; i < n; i += skip) Band(b.X, b.Z, wx, wz, i * tall, edge, glow * 0.55, big);
                if (k == 'c') { double end = eye.X > b.X ? w : -w; bool two = Math.Abs(eye.X - b.X) > w; for (int i = 0; i < n; i += skip) for (int q = 0; q < 8; q++) { if (q > 3 && !two || (b.Seed >> (i * 3 + q * 5) % 29 & 3) == 0) continue; double u = -w + w * 2 * (q % 4 + 0.5) / 4, y = (i + 0.5) * tall; if (See(q < 4 ? At(b.X + u, y, front) : At(b.X + end, y, b.Z + u), out u0, out v0, out z0)) pic.Dot(u0, v0, lamp, glow * (q < 4 ? 0.8 : 0.4), Math.Max(1, Math.Round(f / z0 * 0.75))); } }
                else if (k == 'd') for (int i = 0; i < n; i += skip) for (int q = 0; q < 2; q++) { double y = (i + 0.35 + q * 0.32) * tall, len = 0.9 + 0.8 * ((b.Seed >> (i * 2 + q * 3) % 27 & 7) / 7.0); Ray(At(b.X - wx * 0.85, y, front), At(b.X - wx * 0.85 + wx * len, y, front), lamp, glow * 0.6, glow * 0.6, big); }
                else { double lo = h * 0.14, hi = h * 0.86, l = b.X - wx * 0.82, r = b.X + wx * 0.82, mid = lo + (hi - lo) * 0.62; Ray(At(l, lo, front), At(r, lo, front), lamp, glow, glow, big); Ray(At(l, hi, front), At(r, hi, front), lamp, glow, glow, big); Ray(At(l, lo, front), At(l, hi, front), lamp, glow, glow, big); Ray(At(r, lo, front), At(r, hi, front), lamp, glow, glow, big); Ray(At(l, lo, front), At(b.X - wx * 0.2, mid, front), lamp, glow, glow, big); Ray(At(b.X - wx * 0.2, mid, front), At(b.X + wx * 0.3, lo, front), lamp, glow, glow, big); if (See(At(b.X + wx * 0.45, lo + (hi - lo) * 0.72, front), out u0, out v0, out z0)) pic.Dot(u0, v0, s.Fg, glow, 3 * big); }
            }
            if (p < 0.85) { double y = b.High * rise; Block(b.X, b.Z, w + 0.7, w + 0.7, y, y + 0.1, s.Fg, s.Accent, 0, 0.9 * (1 - p), big); } if (b.New) { double x, y, z; if (See(At(b.X, h + 1, b.Z), out x, out y, out z)) pic.Dot(x, y, s.Fg, (0.6 + 0.4 * Math.Sin(time * 4)) * p, 3 * big); }
        }
        void Tower(Thing b, double p, double big)
        {
            Skin s = He.T; bool bad = b.How == 'f', ok = b.How == 'k', hot = b == over; Color c = hot ? s.Fg : bad ? s.Tension : ok ? s.Accent : s.Fg3; double rise = He.Quart(p / 0.6), solid = He.Clamp((p - 0.35) / 0.4) * 0.95, h = b.High * rise, w = b.Size, line = ok ? 0.85 : bad ? 0.8 : 0.3; Mark(b, w, b.High); double x, y, z;
            if (!bad) { Block(b.X, b.Z, w, w, 0, h * 0.7, c, ok ? s.Accent : s.Strong, solid, line, big); Block(b.X, b.Z, w * 0.6, w * 0.6, h * 0.7, h, c, ok ? s.Accent : s.Strong, solid, line, big); }
            else
            {
                // Broken in two: the upper part has slipped, the crack burns.
                Block(b.X, b.Z, w, w, 0, h * 0.5, c, He.Mix(s.Bg, s.Tension, 0.6), solid, line, big); Block(b.X + 2.6, b.Z, w * 0.94, w * 0.94, h * 0.57, h * 0.93, c, He.Mix(s.Bg, s.Tension, 0.5), solid, line, big, 3.4); Random r = new Random(b.Seed); V3 a = At(b.X - w, h * 0.53, b.Z - w); for (int i = 1; i <= 7; i++) { V3 n = At(b.X - w + i * w * 2 / 7, h * (0.53 + (r.NextDouble() - 0.5) * 0.12), b.Z - w - 0.2); Ray(a, n, s.Tension, p, p, big * 2.4); a = n; } a = At(b.X + 0.6, h * 0.52, b.Z - w - 0.2); for (int i = 1; i <= 5; i++) { V3 n = At(b.X + (r.NextDouble() - 0.5) * w * 1.3, h * (0.52 - i * 0.085), b.Z - w - 0.2); Ray(a, n, s.Tension, p, p * 0.6, big * 1.8); a = n; }
                if (Lounge.Moves) for (int i = 0; i < 5; i++) { double q = Mod(time * 0.55 + i * 0.2, 1); if (See(At(b.X + Math.Sin(i * 2.4 + b.Seed) * (w + q * 5), h * 0.55 + q * 15, b.Z - w), out x, out y, out z)) pic.Dot(x, y, s.Tension, (1 - q) * p, 2 * big); } return;
            }
            if (!ok) return; for (int i = 0; i < 3; i++) Hoop(b.X, h * (0.25 + i * 0.22), b.Z, w * 1.75, s.Accent, 0.55 * p, big, time * (0.6 + i * 0.25), 0.72); if (See(At(b.X, h + 1, b.Z), out x, out y, out z)) { pic.Dot(x, y, s.Fg, p, 3 * big); } Ray(At(b.X, h, b.Z), At(b.X, h + 60, b.Z), s.Accent, 0.4 * p, 0, big * 2.5);
        }
        void Hoop(double x, double y, double z, double r, Color c, double k, double big, double turn, double part) { int N = r > 25 ? 48 : 18; V3 a = At(x + Math.Cos(turn) * r, y, z + Math.Sin(turn) * r); for (int i = 1; i <= N * part; i++) { double q = turn + i * Math.PI * 2 / N; V3 b = At(x + Math.Cos(q) * r, y, z + Math.Sin(q) * r); Ray(a, b, c, k, k, big); a = b; } }
        void Pad(Thing b, double p, double big)
        {
            Skin s = He.T; Color c = b == over ? s.Fg : s.Inflow; Mark(b, b.Size, 9); for (int ring = 0; ring < 2; ring++) for (int i = 0; i < 6; i++) { double r = (b.Size - ring * 2.4) * He.Quart(p), a = i * Math.PI / 3, d = a + Math.PI / 3; Ray(At(b.X + Math.Cos(a) * r, 0.4, b.Z + Math.Sin(a) * r), At(b.X + Math.Cos(d) * r, 0.4, b.Z + Math.Sin(d) * r), c, (ring == 0 ? 0.8 : 0.35) * p, (ring == 0 ? 0.8 : 0.35) * p, big * 1.2); }
            for (int i = 0; i < 3; i++) { double a = i * Math.PI * 2 / 3 + 0.5, x, y, z; if (See(At(b.X + Math.Cos(a) * b.Size, 0.8, b.Z + Math.Sin(a) * b.Size), out x, out y, out z)) pic.Dot(x, y, s.Fg, p * (0.5 + 0.5 * Math.Sin(time * 3 - i * 2)), 2 * big); }
        }
        // The session itself: it stands in every city, also in an empty one.
        void Core(double p, double big)
        {
            if (p < 0.01) return; Skin s = He.T; Color c = He.Mix(Tone, s.Tension, Math.Max(sky, storm)); double h = 54 * He.Quart(p); Block(0, 24, 6.5, 6.5, 0, 3, c, c, 0.9 * p, 0.6 * p, big); V3 tip = At(0, h, 24); for (int i = 0; i < 4; i++) { double a = i * Math.PI / 2 + Math.PI / 4, b = a + Math.PI / 2; Ray(At(Math.Cos(a) * 5, 3, 24 + Math.Sin(a) * 5), tip, c, 0.6 * p, 0.95 * p, big * 1.3); for (int j = 1; j < 4; j++) { double q = 1 - j / 4.5, y = 3 + (h - 3) * j / 4.5; Ray(At(Math.Cos(a) * 5 * q, y, 24 + Math.Sin(a) * 5 * q), At(Math.Cos(b) * 5 * q, y, 24 + Math.Sin(b) * 5 * q), c, 0.3 * p, 0.3 * p, big); } }
            for (int i = 0; i < 2; i++) Hoop(0, h * (0.45 + i * 0.28), 24, 9 - i * 2.6, c, 0.6 * p, big * 1.2, time * (i == 0 ? 0.5 : -0.8), 0.8); double x, y1, z; if (See(tip, out x, out y1, out z)) { pic.Dot(x, y1, s.Fg, p, 5 * big); pic.Dot(x, y1, c, p * 0.7, 9 * big); } bool act = S != null && S.Active; Ray(tip, At(0, 330, 24), c, (act ? 0.5 : 0.22) * p, 0, big * 3); Ray(tip, At(0, 330, 24), s.Fg, (act ? 0.5 : 0.15) * p, 0, big);
            if (act && Lounge.Moves) for (int i = 0; i < 2; i++) { double q = Mod(time * 0.45 + i * 0.5, 1); Hoop(0, 0.3, 24, 8 + q * 95, c, 0.4 * (1 - q) * p, big, 0, 1.01); }   // a pulse runs over the ground while it works
        }
        static double Bend(double x) { return 3 + 6 * Math.Sin(x * 0.032); }
        List<Step> Path { get { return S == null || Taped || Past ? new List<Step>() : S.Steps; } }
        static double Spot(int i, int n) { return n == 1 ? 0 : -96 + 192.0 * i / (n - 1); }
        void Road(double big, double p)
        {
            List<Step> l = Path; int n = l.Count; if (n == 0) return; Skin s = He.T; int now = S.Now == null ? n : l.IndexOf(S.Now); double lit = now >= n ? 104 : now == 0 ? Spot(0, n) : Spot(now, n), end = -104 + 208 * p; const int N = 44;
            for (int i = 0; i < N; i++)
            {
                double x0 = -104 + 208.0 * i / N, x1 = x0 + 208.0 / N; if (x0 > end) break; bool on = x1 <= lit + 1; foreach (double o in new[] { -2.6, 2.6 }) Ray(At(x0, 0.2, Bend(x0) + o), At(x1, 0.2, Bend(x1) + o), on ? s.Accent : s.Fg3, on ? 0.85 : 0.28, on ? 0.85 : 0.28, big * (on ? 1.6 : 1));
                if (on) { double flow = Lounge.Moves ? 0.35 + 0.4 * Math.Max(0, Math.Sin(x0 * 0.12 - time * 3)) : 0.5; Ray(At(x0, 0.2, Bend(x0)), At(x1, 0.2, Bend(x1)), s.Accent, flow, flow, big * 4); }
            }
            for (int i = 0; i < n && n <= 60; i++) { double x = Spot(i, n); if (x > end) break; bool done = l[i].Done, here = i == now; Color c = done || here ? s.Accent : s.Fg3; double q = here ? 3.4 : 2.2; for (int j = 0; j < 4; j++) { double a = j * Math.PI / 2, b = a + Math.PI / 2; Ray(At(x + Math.Cos(a) * q, 0.5, Bend(x) + Math.Sin(a) * q), At(x + Math.Cos(b) * q, 0.5, Bend(x) + Math.Sin(b) * q), here ? s.Fg : c, done || here ? 1 : 0.4, done || here ? 1 : 0.4, big * 1.3); } if (here) { Ray(At(x, 0, Bend(x)), At(x, 24, Bend(x)), s.Accent, 0.9, 0.2, big * 2.4); }
                // Done steps are houses, open ones are drawings of one, the current one is half built.
                double w = Math.Min(2.8, 192.0 / n * 0.3), hz = Bend(x) - 7.5, tall = w * 2.6; if (w < 0.8) continue; if (done) Block(x, hz, w, w, 0, tall, s.Accent, s.Accent, 0.8, 0.55, big); else { Plan3(x, hz, w, tall, here ? s.Accent : s.Fg3, here ? 0.8 : 0.55, big); if (here) { double y = tall * (0.45 + (Lounge.Moves ? 0.1 * Math.Sin(time * 1.6) : 0)); Block(x, hz, w, w, 0, tall * 0.45, s.Accent, s.Accent, 0.8, 0.8, big); Band(x, hz, w + 0.5, w + 0.5, y, s.Fg, 0.9, big); } } }
        }
        void Gate(double p, double big)
        {
            Skin s = He.T; const double Z = -14; foreach (int side in new[] { -1, 1 }) { Block(side * 25, Z, 2.6, 2.6, 0, 34 * He.Quart(p), s.Tension, s.Tension, 0.9 * p, 0.9 * p, big); } Block(0, Z, 27.6, 2, 34 * p, 38 * p, s.Tension, s.Tension, 0.9 * He.Clamp(p * 2 - 1), 0.9 * He.Clamp(p * 2 - 1), big);
            for (int i = 0; i < 6; i++) { double y = 4 + i * 5, k = (0.45 + 0.35 * Math.Sin(time * 3 - i * 0.8)) * p; Ray(At(-22, y, Z), At(22, y, Z), s.Tension, k, k, big * 1.8); }
        }
        void Strike(double big)
        {
            Skin s = He.T; string act = S.Doing; double k = Lounge.Moves ? Math.Exp(-bolt * 3.2) : 0.6, soft = 0.22 + 0.06 * Math.Sin(time * 5); Thing b = Struck(); double x, y, z; V3 foot = b == null ? At(0, 54, 24) : At(b.X, b.Kind == 'p' ? 1 : b.High, b.Z), top = At(foot.X + 26, 190, foot.Z + 40); if (act == "web") { V3 q = top; top = At(-70, 260, 260); } Color c = act == "read" || act == "search" ? s.Inflow : s.Accent;
            Ray(top, foot, c, 0, soft, big * 5); if (act == "read" || act == "search") { if (b != null) { double h = b.High * (0.5 + 0.5 * Math.Sin(time * 2.4)); Block(b.X, b.Z, b.Size + 1, b.Size + 1, h, h + 0.1, c, c, 0, 0.95, big * 1.5); } else Hoop(0, 54 * (0.5 + 0.5 * Math.Sin(time * 2)), 24, 11, c, 0.9, big * 1.5, 0, 1.01); return; }
            // One stroke with branches, new each time, gone in half a second. It never flickers.
            if (k > 0.03) { Random r = new Random((int)(time - bolt) * 31 + (int)((time - bolt) * 977)); V3 a = top; const int N = 13; for (int i = 1; i <= N; i++) { double u = i / (double)N, w = 13 * Math.Sin(Math.PI * u); V3 n = i == N ? foot : top + (foot - top) * u + new V3((r.NextDouble() - 0.5) * w, (r.NextDouble() - 0.5) * 5, (r.NextDouble() - 0.5) * w); Ray(a, n, c, k * 0.55, k * 0.55, big * 6); Ray(a, n, s.Fg, k, k, big * 1.8); if (r.Next(3) == 0 && i < N - 1) { V3 e = n; for (int j = 0; j < 3; j++) { V3 m = e + new V3((r.NextDouble() - 0.5) * 20, -6 - r.NextDouble() * 6, (r.NextDouble() - 0.5) * 14); Ray(e, m, c, k * (0.7 - j * 0.2), k * (0.5 - j * 0.2), big); e = m; } } a = n; } }
            if (See(foot, out x, out y, out z)) { pic.Dot(x, y, s.Fg, 0.35 + k, (3 + 4 * k) * big); double q = Math.Min(1, bolt / 0.8); Hoop(foot.X, foot.Y, foot.Z, 2 + 16 * He.Quart(q), c, 0.8 * (1 - q), big * 1.4, 0, 1.01); }
        }
        void Rain(double big) { if (!Lounge.Moves) return; Skin s = He.T; foreach (Star q in stars.Take(70)) { double y = Mod(q.P + time * (0.9 + q.W * 0.7), 1) * pic.H * 1.1, x = Mod(q.A * 0.31 - time * 0.02, 1) * pic.W; pic.Line(x, y, x - 3 * big, y + (16 + 14 * q.W) * big, s.Inflow, 0, 0.16 * storm * q.W * Drawn, big); } }
        void Lock(Graphics g, double k)
        {
            double near = f * Globe / Math.Max(1, (eye - new V3(0, -Globe, 0)).Len) / k, fade = 1 - He.Clamp((near / mapR - 1.5) / 14); if (fade <= 0.02) return; double shut = mode == 'i' ? He.Quart(t / 0.24) : 1; int q = (int)(near * 1.45 + 8 + 46 * (1 - shut)), x = R.X + (int)(px / k), y = R.Y + (int)(py / k); Rectangle b = new Rectangle(x - q, y - q, 2 * q, 2 * q); Color c = He.A(S != null && Waits ? He.T.Tension : He.T.Accent, fade * shut);
            He.Brackets(g, b, c, Math.Max(7, q / 3)); b.Inflate(-1, -1); He.Brackets(g, b, c, Math.Max(6, q / 3 - 1));
        }
        void Ships(Graphics g, double k)
        {
            if (into > 0.3) return;
            foreach (Thing b in Things.Where(x => x.Kind == 'p').OrderByDescending(x => x.Z))
            {
                double a = Lounge.Moves ? He.Clamp((time - b.Born - 0.15) / 1.1) : 1, away = b.Gone > 0 ? He.Clamp((time - b.Gone) / 1.5) : 0, x, y, z; if (a <= 0 || away >= 1 || up < 1) continue; double q = b.Gone > 0 ? away * away * away : 1 - He.Quart(a); V3 p = At(b.X + (b.Gone > 0 ? -90 : 70) * q, 5 + 85 * q, b.Z + 60 * q); if (!See(p, out x, out y, out z) || z > Near * 2.5) continue;
                double dx = b.Gone > 0 ? -1 : -q, dy = b.Gone > 0 ? -0.5 : q * 0.8; int way = q < 0.02 ? 4 + b.Seed % 5 : (int)Math.Round(Math.Atan2(-dx, dy) / (Math.PI * 2) * 32); Ship(g, R.X + x / k, R.Y + y / k, way, Math.Max(1, (int)Math.Round(f / k / Near * 0.36)));   // whole steps of pixel art: all ships in one size
            }
        }

        /* ---- words ---- */
        readonly List<RectangleF> taken = new List<RectangleF>();
        void Tag(Graphics g, double x, double y, string a, string b, Color c, bool must)
        {
            float w = Math.Max(He.Width(a, He.SmallB), b == "" ? 0 : He.Width(b, He.Small)) + 14, h = b == "" ? 19 : 34; float left = (float)Math.Max(R.X + 6, Math.Min(R.Right - 6 - w, x - w / 2)), top = (float)Math.Max(R.Y + 62, y - h); RectangleF q = new RectangleF((int)left, (int)top, (int)w, h); for (int i = 0; i < 4 && taken.Any(z => z.IntersectsWith(q)); i++) q.Y = (float)Math.Max(R.Y + 62, taken.Where(z => z.IntersectsWith(q)).Min(z => z.Y) - h - 2); if (!must && taken.Any(z => z.IntersectsWith(q))) return; taken.Add(q);
            He.Fill(g, He.A(He.T.Bg, 0.86), q.X, q.Y, q.Width, q.Height); He.Fill(g, c, q.X, q.Y, 2, q.Height); Ink.Text(g, a, He.SmallB, He.T.Fg, q.X + 8, q.Y + 2); if (b != "") Ink.Text(g, b, He.Small, He.T.Fg2, q.X + 8, q.Y + 17);
        }
        public string Status { get { return S == null ? "" : !Here() ? "This session is gone" : Taped ? Waits ? "waited for an answer" : S.Active ? "at work" : Bad ? "its last turn failed" : "idle" : Gw != null && Gw.State != "online" ? "the gateway is away, this is the last that was seen" : Waits ? "waiting for you" : S.Quiet > 0 ? "quiet for " + Hud.Ago(S.Quiet) : S.Status == "working" ? "working" : S.Active ? S.Status : Bad ? "failed" : Tracker.Stopped(S) ? "stopped" : S.Seen || S.Unseen ? "done" : "idle"; } }
        public string Worked { get { return S == null || Taped || !Here() ? "" : S.Active ? "worked " + Hud.Ago(S.Worked) : S.Took >= 1 ? "worked " + Hud.Ago(S.Took) : ""; } }
        static string Many(int n, string one, string more) { return n + " " + (n == 1 ? one : more); }
        // What stands here, in words, and what cannot be known.
        public List<string> Tell()
        {
            List<string> l = new List<string>(); int moons = S.Moons.Count(m => !m.Over); if (Taped) { l.Add(moons > 0 ? Many(moons, "subagent", "subagents") + " at work" : "No subagent at work"); l.Add("Files, their contents, tests, the to-do list and commands are not recorded."); return l; }
            if (Past) { l.Add(Things.Count(x => x.Kind == 'f' && x.Gone == 0) + " of " + Many(S.Did.Files.Count, "file", "files") + " built, " + Things.Count(x => x.Kind == 't' && x.Gone == 0) + " of " + Many(S.Did.Tests.Count, "test run", "test runs")); l.Add("The to-do list and subagents carry no times. They come back at the end."); return l; } int calls = S.Did.Trace.Calls;
            Facts d = S.Did; string from = d.Partial ? " since Vizor saw this turn" : " this turn"; List<string> a = new List<string>(); if (d.Files.Count > 0) a.Add(Many(d.Files.Count, "file", "files") + " changed"); if (d.Tests.Count > 0) a.Add(Many(d.Tests.Count, "test run", "test runs")); if (S.Steps.Count > 0) a.Add(S.Done + " of " + S.Steps.Count + " steps done"); if (moons > 0) a.Add(Many(moons, "subagent", "subagents"));
            if (calls > 0 && a.Count > 0) a.Add(N(calls) + (calls == 1 ? " tool call" : " tool calls")); l.Add(a.Count == 0 ? calls > 0 ? N(calls) + (calls == 1 ? " tool call" : " tool calls") + ", nothing stands here yet." : "Nothing stands here yet." : string.Join(", ", a.ToArray()) + (d.Files.Count + d.Tests.Count > 0 ? from : "")); if (a.Count == 0) l.Add("No changed files, tests, to-do list or subagents were seen" + from + "."); else if (S.Status == "working") l.Add(S.DoingText == "" ? "working" : Px.Prose(S.DoingText)); else if (d.Files.Count > 0) l.Add("Each building is a changed file, each floor one edit. Click one to look inside.");
            int more = slots.Count(x => x < 0); if (more > 0 && mode == 'c') l[0] += ", " + more + " without room"; return l;
        }
        void Words(Graphics g, double k)
        {
            Skin s = He.T; taken.Clear(); double shown = mode == 'i' ? He.Clamp((t - 1.12) / 0.1) : mode == 'o' ? 0 : 1; g.SmoothingMode = SmoothingMode.None; if (S == null) return; bool here = Here(); float room = 300;
            if (mode != 'o') { room = mine.Count > 0 ? mine.Min(m => m.R.Y == R.Y + 15 ? m.R.X : int.MaxValue) - R.X - 44 : 300; He.Fill(g, He.A(s.Bg, 0.8), R.X + 8, R.Y + 8, R.Width - 16, 40); He.Fill(g, He.A(s.Strong, 0.8), R.X + 8, R.Y + 47, R.Width - 16, 1); bool warn = Waits || Bad || !here || S.Quiet > 0; He.Fill(g, warn ? s.Tension : Tone, R.X + 8, R.Y + 8, 3, 40); Ink.Text(g, He.Fit(Tracker.Name(S), He.Name, room), He.Name, s.Fg, R.X + 20, R.Y + 10); string w = Worked, line = (Taped ? "REPLAY " + Clock() + ", " : film ? "REPLAY OF THIS TURN, now " : "") + Status + (w != "" ? ", " + w : ""); Ink.Text(g, He.Fit(line, He.Small, room), He.Small, warn ? s.Tension : s.Fg2, R.X + 20, R.Y + 28); foreach (Hit h in mine.Where(m => m.R.Y == R.Y + 15)) host.Btn(g, h); }
            if (shown <= 0 || mode == 's') { if (Gated) Panel(g); return; } if (!here) { string a = "This session has ended or was deleted.", b = "What you see is the last that was known."; Rectangle q = new Rectangle(R.X + R.Width / 2 - 170, R.Y + R.Height / 2 - 34, 340, 62); He.Box(g, q, s.Surface, s.Tension); Ink.Text(g, a, He.Name, s.Fg, q.X + 170 - He.Width(a, He.Name) / 2, q.Y + 10); Ink.Text(g, b, He.Small, s.Fg2, q.X + 170 - He.Width(b, He.Small) / 2, q.Y + 34); return; }
            if (hub != null && mode == 'c') { over = null; if (into >= 0.95) Pages(g); if (Gated) Panel(g); return; }
            Plan plan = Gated ? Set() : null; if (plan != null) taken.Add(plan.Box); if (film) { Strip(g); taken.Add(Reel); } int wide = R.Width - 60 - (extra.Count > 0 && !film ? 140 : 0); foreach (Hit h in extra) { taken.Add(h.R); if (!film) host.Btn(g, h); }
            List<string> tell = Tell(); if (plan == null) { if (He.Width(tell[0], He.Small) > wide) { string all = tell[0]; int cut = all.Length; do cut = all.LastIndexOf(", ", cut - 1); while (cut > 0 && He.Width(all.Substring(0, cut + 1), He.Small) > wide); if (cut > 0) { tell[0] = all.Substring(0, cut + 1); tell.Insert(1, all.Substring(cut + 2)); } } float w = tell.Max(u => He.Width(He.Fit(u, He.Small, wide), He.Small)) + 20; RectangleF q = new RectangleF(R.X + 8, Taped ? R.Y + 56 : (film ? Reel.Y + 2 : R.Bottom - 8) - 10 - tell.Count * 16, w, tell.Count * 16 + 8); taken.Add(q); He.Fill(g, He.A(s.Bg, 0.8), q.X, q.Y, q.Width, q.Height); He.Fill(g, s.Strong, q.X, q.Y, 2, q.Height); for (int i = 0; i < tell.Count; i++) Ink.Text(g, He.Fit(tell[i], He.Small, wide), He.Small, i == 0 ? s.Fg : s.Fg2, q.X + 10, q.Y + 4 + i * 16); }
            over = null; double x, y, z; PointF at = new PointF((float)((mouse.X - R.X) * k), (float)((mouse.Y - R.Y) * k)); if (!grab && !Flying) over = Pick(mouse);
            if (over != null) Tag(g, R.X + (over.Box.X + over.Box.Width / 2) / k, R.Y + over.Box.Y / k - 4, He.Fit(over.Kind == 't' ? "Tests: " + over.Name : over.Name, He.SmallB, 300), over.Kind == 'f' ? Sort(over.Shape) + ", " + Many(over.Floors, "floor", "floors") + ", one for each edit. " + Folders.Tail(DirOf(over.Note), He.Small, 130) : He.Fit(Px.Prose(over.Note), He.Small, 300), over.How == 'f' ? s.Tension : s.Accent, true);
            List<Step> l = Path; int now = S.Now == null ? -1 : l.IndexOf(S.Now); if (now >= 0) { double sx = Spot(now, l.Count); if (See(At(sx, 0, Bend(sx) - 11), out x, out y, out z)) Tag(g, R.X + x / k, R.Y + y / k + 40, "STEP " + (now + 1) + " OF " + l.Count, He.Fit(Px.Prose(l[now].Text), He.Small, 240), s.Accent, true); }
            if (over == null && !Flying) for (int i = 0; i < l.Count && l.Count <= 60; i++) { double sx = Spot(i, l.Count); if (i == now || !See(At(sx, 0, Bend(sx)), out x, out y, out z) || Math.Abs(x - at.X) > 7 * k || Math.Abs(y - at.Y) > 7 * k) continue; Tag(g, R.X + x / k, R.Y + y / k - 8, "STEP " + (i + 1) + (l[i].Done ? ", DONE" : ", OPEN"), He.Fit(Px.Prose(l[i].Text), He.Small, 240), s.Fg2, true); break; }
            foreach (Thing b in Things.Where(b => b.Kind == 't' && b != over && b.Gone == 0 && b.Box.Width > 0).OrderBy(b => b.How == 'f' ? 0 : 1).Take(4)) Tag(g, R.X + (b.Box.X + b.Box.Width / 2) / k, R.Y + b.Box.Y / k - 2, He.Fit(b.Name, He.SmallB, 200), "", b.How == 'f' ? s.Tension : b.How == 'k' ? s.Accent : s.Fg3, false); Signs(g, k); if (plan != null) Panel(g);
        }
        void Panel(Graphics g)
        {
            Skin s = He.T; Plan k = Set(); Prompt p = Open_; Rectangle b = k.Box; He.Fill(g, He.A(s.Bg, 0.93), b.X, b.Y, b.Width, b.Height); Rectangle o = b; He.Brackets(g, o, s.Tension, 16); He.Fill(g, s.Tension, b.X, b.Y, b.Width, 2); bool ap = p != null && p.Kind == "approval"; string head = p == null ? "THE GATE IS CLOSED" : ap ? "HERMES ASKS FOR YOUR OK" : p.Kind == "clarify" ? "HERMES HAS A QUESTION" : "HERMES NEEDS YOU"; if (S.Prompts.Count > 1) head += ", 1 OF " + S.Prompts.Count; Ink.Text(g, head, He.SmallB, s.Tension, b.X + 14, b.Y + 11);
            if (p != null && p.Timeout > 0) { double left = Math.Max(0, p.Timeout - (DateTime.Now - p.Seen).TotalSeconds); string c = (int)left / 60 + ":" + ((int)left % 60).ToString("00") + " LEFT"; Ink.Text(g, c, He.Small, s.Fg2, b.Right - 14 - He.Width(c, He.Small), b.Y + 11); }
            Rectangle q = k.Text; q.Offset(b.X, b.Y); if (ap) He.Box(g, q, s.Muted, s.Border); for (int i = 0; i < k.Rows; i++) Ink.Text(g, lines[scroll + i], ap ? He.Mono : He.Prose, s.Fg, q.X + 8, q.Y + 6 + i * 18); if (k.More > 0) { int rest = lines.Count - scroll - k.Rows; Ink.Text(g, rest > 0 ? "+" + rest + " LINES, CLICK OR SCROLL" : "END, CLICK FOR THE TOP", He.SmallB, s.Accent, b.X + 15, b.Y + k.More); }
            for (int i = 0; i < k.Why.Count; i++) Ink.Text(g, k.Why[i], He.Small, s.Fg2, b.X + 15, b.Y + k.WhyY + i * 15); foreach (Hit h in doors.Where(m => m.Label != "scroll")) host.Btn(g, h); for (int i = 0; i < k.Error.Count; i++) Ink.Text(g, k.Error[i], He.Small, s.Tension, b.X + 15, b.Y + k.ErrorY + i * 15);
        }

        /* ---- the turn again, from the empty plain ---- */
        List<Beat> Beats { get { return S == null || Taped ? new List<Beat>() : S.Did.Trace.Beats; } }
        readonly List<double> cum = new List<double>(); bool[] loose = new bool[0]; readonly Dictionary<string, int> later = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); readonly Dictionary<string, char> ran = new Dictionary<string, char>();
        bool film, run, seek, glue, shorter; double at; int lastNo, firstNo, seen, upto; const double Even = 0.3, Longest = 8;
        double Total_ { get { return cum.Count == 0 ? 0 : cum[cum.Count - 1] + Even; } }
        public bool Past { get { return film && !glue; } }
        // Each event gets a place on the line: its true distance to the one before, long pauses cut, or an even step when only the order is known.
        // The times are untrue for what happened before Vizor looked: marked by Partial, or seen as a crowd of events that all came in one moment.
        void Recount()
        {
            List<Beat> b = Beats; int last = b.Count == 0 ? 0 : b[b.Count - 1].No, first = b.Count == 0 ? 0 : b[0].No; if (last < lastNo) { film = run = glue = false; inside = false; cars.Clear(); seen = 0; at = 0; lastNo = firstNo = 0; cum.Clear(); } if (last == lastNo && first == firstNo) return;
            if (firstNo > 0 && first > firstNo && cum.Count > 0) at = Math.Max(0, at - cum[Math.Min(first - firstNo, cum.Count - 1)] + Even); lastNo = last; firstNo = first; cum.Clear(); loose = new bool[b.Count]; shorter = false;
            for (int i = 0; i < b.Count; ) { int j = i + 1; while (j < b.Count && (b[j].At - b[j - 1].At).TotalSeconds < 0.3) j++; bool all = j - i > 8 || i == 0 && (S.Did.Partial || j > 1 && (b[0].At - S.Since).TotalSeconds > 2.5); for (; i < j; i++) loose[i] = all; }
            double t0 = 0; for (int i = 0; i < b.Count; i++) { double gap = i == 0 || loose[i] ? Even : Math.Max(0, (b[i].At - b[i - 1].At).TotalSeconds) + 0.1; if (gap > Longest) { gap = Longest; shorter = true; } cum.Add(t0 += gap); } Spool();
        }
        // What stands at this place: the live city without everything that came later. So the end is the live city, always.
        void Spool()
        {
            if (glue) at = Total_; at = Math.Max(0, Math.Min(Total_, at)); int i = cum.BinarySearch(at); if (i < 0) i = ~i; else while (i < cum.Count && cum[i] <= at) i++; upto = i; later.Clear(); ran.Clear(); if (!film || glue) return;
            List<Beat> b = Beats; for (int j = b.Count - 1; j >= upto; j--) { if (b[j].Kind == 'f') { int n; later.TryGetValue(b[j].Key, out n); later[b[j].Key] = n + 1; } else if (b[j].Kind == 't') ran[b[j].Key] = '-'; }
            for (int j = 0; j < upto; j++) if (b[j].Kind == 't' && ran.ContainsKey(b[j].Key)) ran[b[j].Key] = b[j].Bad ? 'f' : '?';
        }
        int FloorsOf(string f) { int n, m = 0; if (!S.Did.Trace.Count.TryGetValue(f, out n)) n = 1; if (Past) later.TryGetValue(f, out m); return n - m; }
        public void Film() { if (Beats.Count == 0) return; Recount(); film = true; glue = false; at = 0; run = !Gated; cars.Clear(); Spool(); }
        public void Live() { film = run = glue = seek = false; at = 0; cars.Clear(); Spool(); }
        void Toggle() { if (glue) { glue = false; at = 0; Spool(); run = true; } else run = !run; }
        // k: 0 is the empty plain, 1 the live city.
        public void To(double k) { glue = k >= 1; at = k * Total_; cars.Clear(); Spool(); }
        void Seek(Point p) { To(He.Clamp((p.X - Line.X) / (double)Math.Max(1, Line.Width - 1))); }
        void Play(double dt)
        {
            foreach (Car c in cars) { c.Wait -= dt; if (c.Wait <= 0) c.Way0 += dt * 95; } cars.RemoveAll(c => c.Way0 > c.Long + 22); List<Beat> b = Beats; int last = b.Count == 0 ? 0 : b[b.Count - 1].No;
            if (!film) { if (last > seen && b.Count > 0) { double wait = 0; for (int i = Math.Max(0, seen + 1 - b[0].No); i < b.Count; i++) if (b[i].Kind == 'c') { Send(b[i], wait); wait += 0.1; } } seen = last; return; } seen = last; if (!run || inside || seek) return;
            int was = upto; at += Lounge.Moves ? dt * Total_ / Math.Max(6, Math.Min(30, 5 + b.Count * 0.02)) : Total_; if (at >= Total_) { glue = true; run = false; } Spool(); for (int i = was; i < upto; i++) if (b[i].Kind == 'c') Send(b[i], (i - was) * 0.03);
        }
        Rectangle Reel { get { return new Rectangle(R.X + 8, (Gated ? Set().Box.Y - 6 : R.Bottom - 6) - 44, R.Width - 16, 44); } }
        Rectangle Line { get { Rectangle b = Reel; return Rectangle.FromLTRB(b.X + 78, b.Y + 6, b.Right - 68, b.Y + 22); } }
        static string N(int n) { return n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture); }
        public string Tape_ { get { List<Beat> b = Beats; if (glue) return "The city as it is now, " + N(b.Count) + (b.Count == 1 ? " event" : " events"); string n = N(upto) + " of " + N(b.Count) + (firstNo > 1 ? " kept events" : " events"); return upto == 0 ? "Before the first event, " + n : loose[upto - 1] ? "Order only, times not known, " + n : b[upto - 1].At.ToString("HH:mm:ss") + ", " + n; } }
        void Strip(Graphics g)
        {
            Skin s = He.T; Rectangle b = Reel, r = Line; He.Box(g, b, s.Surface, s.Strong); foreach (Hit h in extra) host.Btn(g, h); double all = Math.Max(0.001, Total_), head = glue ? 1 : at / all; List<Beat> l = Beats; int n = r.Width / 3; int[] c = new int[n], f = new int[n]; bool[] bad = new bool[n]; if (n < 2) return;
            for (int i = 0; i < l.Count && i < cum.Count; i++) { int q = Math.Min(n - 1, (int)(cum[i] / all * n)); c[q]++; if (l[i].Kind == 'f') f[q]++; else if (l[i].Kind == 't' && l[i].Bad) bad[q] = true; } double top = Math.Sqrt(Math.Max(1, c.Max())); He.Fill(g, s.Border, r.X, r.Bottom, r.Width, 1);
            List<RectangleF>[] bars = { new List<RectangleF>(), new List<RectangleF>(), new List<RectangleF>() }; for (int i = 0; i < n; i++) if (c[i] > 0) { float h = (float)Math.Max(2, Math.Round(r.Height * Math.Sqrt(c[i]) / top)); bars[bad[i] ? 2 : (i + 0.5) / n <= head ? 1 : 0].Add(new RectangleF(r.X + i * 3, r.Bottom - h, 2, h)); }
            for (int i = 0; i < 3; i++) if (bars[i].Count > 0) using (SolidBrush k = new SolidBrush(i == 2 ? s.Tension : i == 1 ? s.Accent : s.Fg3)) g.FillRectangles(k, bars[i].ToArray()); He.Fill(g, s.Fg, r.X + (float)(head * (r.Width - 1)) - 1, r.Y - 3, 2, r.Height + 5);
            string say = Tape_, note = firstNo > 1 ? "older events are no longer kept" : shorter ? "long pauses are cut" : ""; He.Text(g, say, He.Small, s.Fg2, r.X, r.Bottom + 4); if (note != "" && He.Width(say, He.Small) + He.Width(note, He.Small) + 20 < r.Width) Ink.Text(g, note, He.Small, s.Fg3, r.Right - He.Width(note, He.Small), r.Bottom + 4);
        }

        /* ---- traffic, crane and streets ---- */
        class Car { public V3[] Way; public double Long, Way0, Wait; public string Stop; }
        const int MostCars = 24; readonly List<Car> cars = new List<Car>();
        Thing Find(string path) { if (path == "") return null; string k = "f" + path.ToLowerInvariant(), end = "\\" + path.ToLowerInvariant(); return Things.FirstOrDefault(x => x.Kind == 'f' && x.Gone == 0 && x.Key == k) ?? (path.Contains(":") ? null : Things.FirstOrDefault(x => x.Kind == 'f' && x.Gone == 0 && x.Key.EndsWith(end))); }
        // One tool call, one vehicle, from the edge of the city to what the call names. What names nothing goes to the plaza. More than fit are not drawn, but counted.
        void Send(Beat b, double wait)
        {
            if (!Lounge.Moves || cars.Count >= MostCars) return; double x = 0, z = 0; Thing to = Find(b.Key); if (to != null) { x = to.X; z = to.Z; } bool lot = to != null || b.Stop == "edit" && Site(b.Key, out x, out z); List<V3> w = new List<V3> { new V3(0, 0, -66) }; Thing hit = Past || b.Stop != "terminal" ? null : Struck();
            if (lot) { int row = (int)((z - 13) / 40), mid = (int)Math.Round(x / 38) * 38, side = mid > 0 ? mid - 19 : mid < 0 ? mid + 19 : x > 0 ? 19 : -19; w.Add(new V3(0, 0, 13)); if (row > 0) { w.Add(new V3(side, 0, 13)); w.Add(new V3(side, 0, 13 + 40 * row)); } w.Add(new V3(x, 0, 13 + 40 * row)); }
            else if (hit != null) { w.Add(new V3(0, 0, -20)); w.Add(new V3(hit.X, 0, -20)); } else if (b.Stop == "delegate") { w.Add(new V3(0, 0, -12)); w.Add(new V3(-34, 0, -12)); } else w.Add(new V3(0, 0, 13));
            Car c = new Car { Way = w.ToArray(), Wait = wait, Stop = b.Stop }; for (int i = 1; i < c.Way.Length; i++) c.Long += (c.Way[i] - c.Way[i - 1]).Len; cars.Add(c);
        }
        static V3 Along(Car c, double d) { d = Math.Max(0, d); for (int i = 1; i < c.Way.Length; i++) { double l = (c.Way[i] - c.Way[i - 1]).Len; if (d <= l) return c.Way[i - 1] + (c.Way[i] - c.Way[i - 1]) * (d / Math.Max(1e-6, l)); d -= l; } return c.Way[c.Way.Length - 1]; }
        void Drive(Car c, double big)
        {
            if (c.Wait > 0) return; Skin s = He.T; Color k = c.Stop == "edit" ? s.Accent : c.Stop == "read" || c.Stop == "search" || c.Stop == "web" ? s.Inflow : He.Mix(s.Fg2, s.Fg, 0.5); double at = Math.Min(c.Way0, c.Long), stay = Math.Max(0, c.Way0 - c.Long) / 22, a = 1 - stay, x, y, z; V3 p = Along(c, at), q = Along(c, at - 3);
            for (int i = 0; i < 3; i++) { V3 u = Along(c, at - i * 4), v = Along(c, at - i * 4 - 4); Ray(At(v.X, 0.6, v.Z), At(u.X, 0.6, u.Z), k, a * (0.5 - i * 0.18), a * (0.7 - i * 0.2), big * 2.6); } bool side = Math.Abs(p.X - q.X) > Math.Abs(p.Z - q.Z); Block(p.X, p.Z, side ? 1.9 : 1, side ? 1 : 1.9, 0.3, 1.9, k, k, a, a, big); if (See(At(p.X, 1.2, p.Z), out x, out y, out z)) pic.Dot(x, y, s.Fg, a, 2 * big); if (stay > 0) Hoop(p.X, 0.4, p.Z, 1 + 7 * stay, k, 0.8 * a, big, 0, 1.01);
        }
        // The file that is being edited at this moment, "" when none is named.
        public string Editing()
        {
            List<Beat> b = Beats; if (Past) return upto > 0 && b[upto - 1].Kind == 'c' && b[upto - 1].Stop == "edit" ? b[upto - 1].Key : ""; if (S == null || Taped || S.Status != "working" || S.Doing != "edit") return "";
            for (int i = b.Count - 1; i >= Math.Max(0, b.Count - 40); i--) { if (b[i].Kind == 'f') break; if (b[i].Kind == 'c' && b[i].Stop == "edit" && b[i].Key != "") return b[i].Key; } Thing t = Struck(); return t == null ? "" : t.Note;
        }
        // Where a file will stand that is written for the first time: the place it gets as soon as it is there.
        string siteKey = ""; int site = -1;
        bool Site(string path, out double x, out double z)
        {
            x = z = 0; if (path == "") return false; if (!path.Contains(":") && S.Cwd != "") path = Folders.Clean(S.Cwd + "\\" + path); int have = S.Did.Files.FindIndex(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase)); if (have >= 0 && have < slots.Length) site = slots[have];
            else if (siteKey != plotted + path) { string[] o; site = Plots(S.Did.Files.Concat(new[] { path }).ToList(), out o).Last(); } siteKey = have >= 0 ? "" : plotted + path; if (site < 0) return false; x = SlotX(site); z = SlotZ(site); return true;
        }
        void Crane(Action<double, double, Action> add, double big, double k)
        {
            string path = Editing(); if (path == "" || k < 0.05 || mode != 'c') return; Thing b = Find(path); double x, z, h = 6.5; if (b != null) { x = b.X; z = b.Z; h = b.High; } else if (!Site(path, out x, out z)) return; Skin s = He.T; double w = 5.4;
            if (b == null) add(x, z, () => Plan3(x, z, w, h, s.Accent, 0.8 * k, big));
            add(x, z - 0.5, () =>
            {
                double mx = x + w + 1.6, mz = z - w - 0.6, top = h + 15, a = 2.5 + (Lounge.Moves ? 0.55 * Math.Sin(time * 0.8) : 0), dx = Math.Cos(a), dz = Math.Sin(a); Color c = He.Mix(s.Fg, s.Accent, 0.35);
                foreach (double o in new[] { -0.6, 0.6 }) Ray(At(mx + o, 0, mz), At(mx + o, top, mz), c, 0.9 * k, 0.9 * k, big * 1.2); for (int i = 0; i < 9; i++) Ray(At(mx + (i % 2 == 0 ? -0.6 : 0.6), top * i / 9, mz), At(mx + (i % 2 == 0 ? 0.6 : -0.6), top * (i + 1) / 9, mz), c, 0.6 * k, 0.6 * k, big);
                V3 tip = At(mx + dx * 14, top, mz + dz * 14), tail = At(mx - dx * 5, top, mz - dz * 5), peak = At(mx, top + 4, mz); Ray(tail, tip, c, k, k, big * 1.6); Ray(peak, tip, c, 0.6 * k, 0.6 * k, big); Ray(peak, tail, c, 0.6 * k, 0.6 * k, big); Block(mx - dx * 5, mz - dz * 5, 1, 1, top - 1.6, top, c, c, 0.9 * k, 0.8 * k, big);
                double run0 = 7.5 + (Lounge.Moves ? 3 * Math.Sin(time * 0.6) : 0), drop = h + 3 + (Lounge.Moves ? 2.5 * Math.Sin(time * 1.1) : 0); V3 q = At(mx + dx * run0, top, mz + dz * run0), load = At(mx + dx * run0, drop, mz + dz * run0); Ray(q, load, c, 0.8 * k, 0.8 * k, big); Block(load.X, load.Z, 1.5, 1.5, drop - 1.4, drop, s.Accent, s.Accent, 0.95 * k, k, big); double u, v, d; if (See(peak, out u, out v, out d)) pic.Dot(u, v, s.Tension, k * (Lounge.Moves ? 0.6 + 0.4 * Math.Sin(time * 4) : 1), 3 * big);
            });
        }
        bool Built(int lot) { for (int i = 0; i < slots.Length; i++) if (slots[i] / 4 == lot && slots[i] >= 0 && (!Past || FloorsOf(S.Did.Files[i]) > 0)) return true; return false; }
        void Districts(double k, double big)
        {
            if (S == null || Taped || owners.Length == 0) return; Skin s = He.T; int far = -1, wide = 0; for (int l = 0; l < owners.Length; l++)
            {
                if (owners[l] == null || !Built(l)) continue; double x = Lots[l][0], z = 33 + 40 * Lots[l][1], w = 15.5; far = Math.Max(far, Lots[l][1]); wide = Math.Max(wide, Math.Abs(Lots[l][0])); PointF[] p = new PointF[4]; bool ok = true; double u, v, d; for (int i = 0; i < 4; i++) { ok &= See(At(x + (i == 0 || i == 3 ? -w : w), 0.1, z + (i < 2 ? -w : w)), out u, out v, out d); p[i] = new PointF((float)u, (float)v); }
                if (!ok) continue; pic.Face(p, He.Mix(s.Bg, s.Inflow, 0.2), He.Mix(s.Bg, s.Inflow, 0.1), 0.5 * k); for (int i = 0; i < 4; i++) pic.Line(p[i].X, p[i].Y, p[(i + 1) % 4].X, p[(i + 1) % 4].Y, s.Inflow, 0.5 * k, 0.5 * k, big);
            }
            if (far < 0) return; Color c = He.Mix(s.Fg3, s.Inflow, 0.4); for (int r = 0; r <= far; r++) Dash(At(-wide - 19, 0.1, 13 + 40 * r), At(wide + 19, 0.1, 13 + 40 * r), c, 0.35 * k, big); if (far > 0) for (int x = -wide + 19; x <= wide - 19; x += 38) Dash(At(x, 0.1, 13), At(x, 0.1, 13 + 40 * far), c, 0.3 * k, big); Dash(At(0, 0.1, -66), At(0, 0.1, 13), c, 0.4 * k, big);
        }
        public string Folder(string dir)
        {
            if (dir == Rest) return "more folders"; string top = Folders.Clean(S.Repo != "" ? S.Repo : S.Cwd); if (top != "" && string.Equals(dir, top, StringComparison.OrdinalIgnoreCase)) return Folders.Short(dir); if (top != "" && dir.StartsWith(top + "\\", StringComparison.OrdinalIgnoreCase)) return dir.Substring(top.Length + 1).Replace('\\', '/'); return Folders.Short(dir);
        }
        void Signs(Graphics g, double k)
        {
            if (Taped || owners.Length == 0 || mode != 'c') return; double x, y, z; foreach (int l in Enumerable.Range(0, owners.Length).Where(i => owners[i] != null && Built(i)).OrderBy(i => Lots[i][1]).ThenBy(i => Math.Abs(Lots[i][0])))
            {
                if (!See(At(Lots[l][0], 0, 33 + 40 * Lots[l][1] - 16), out x, out y, out z)) continue; float room = (float)Math.Max(46, 33 * f / z / k); string n = Folder(owners[l]); if (He.Width(n, He.Small) > room) { int i = n.LastIndexOf('/'); if (i >= 0) n = ".." + n.Substring(i); n = He.Fit(n, He.Small, room); }
                float w = He.Width(n, He.Small) + 6; RectangleF q = new RectangleF((int)(R.X + x / k - w / 2), (int)(R.Y + y / k) - 5, w, 15); if (q.X < R.X + 4 || q.Right > R.Right - 4 || q.Bottom > R.Bottom - 6 || taken.Any(t0 => t0.IntersectsWith(q))) continue; taken.Add(q); He.Fill(g, He.A(He.T.Bg, 0.78), q.X, q.Y, q.Width, q.Height); Ink.Text(g, n, He.Small, He.T.Fg2, q.X + 3, q.Y);
            }
        }
        void Hoop6(double x, double y, double z, double r, int n, double turn, Color c, double k, double big) { for (int i = 0; i < n; i++) { double u = turn + i * Math.PI * 2 / n, v = u + Math.PI * 2 / n, m = (u + v) / 2, nx = Math.Cos(m), nz = Math.Sin(m); if (nx * (eye.X - x - nx * r) + nz * (eye.Z - z - nz * r) > 0) Ray(At(x + Math.Cos(u) * r, y, z + Math.Sin(u) * r), At(x + Math.Cos(v) * r, y, z + Math.Sin(v) * r), c, k, k, big); } }

        /* ---- inside a building or a test tower ---- */
        class Row { public char K; public string T; public bool First = true; }   // K: + - blank, @ a place in the file, x a failed test, w words
        class Holo { public Rectangle Box; public int Rows, Head; }
        Thing hub; bool inside, moved; double into, pageAt, scale = 1; Point down; int roll; Edit page; readonly HashSet<Edit> shown = new HashSet<Edit>(); readonly List<Hit> doors = new List<Hit>(), extra = new List<Hit>();
        List<Row> rows = new List<Row>(); List<string> notes = new List<string>(), heads = new List<string>(); string composed = ""; Edit composedFor; bool splinter;
        public bool Moving { get { return Flying || hub != null && into > 0 && into < 1; } }   // worth a faster clock
        public string Foot { get { return inside && hub != null ? hub.Kind == 'f' ? "Left and Right turn to newer and older edits, the wheel scrolls, Escape goes back to the city." : "The wheel scrolls, Escape goes back to the city." : Taped ? "Left and Right fly to the next planet, Escape goes back." : film ? "This turn, built again. Space plays and pauses, drag the line, Escape or LIVE goes back." : "Left and Right fly to the next planet, Escape goes back. Click a building to look inside."; } }
        public void Look(Thing b) { if (mode != 'c' || b == null || b.Kind == 'p' || b.Gone > 0) return; hub = b; inside = true; run = false; into = Lounge.Moves ? into : 1; page = null; roll = 0; composed = ""; pageAt = time; }
        void Enter_(double dt)
        {
            foreach (Thing b in Things) if (b.Kind == 'f') b.High = Lounge.Moves ? He.Ease(b.High, HighOf(b.Floors), 6, dt) : HighOf(b.Floors); if (hub == null) return; if (hub.Gone > 0) inside = false; double was = into;
            into = !Lounge.Moves ? inside ? 1 : 0 : inside ? Math.Min(1, into + dt / 0.6) : Math.Max(0, into - dt / 0.45); if (was < 1 && into >= 1) pageAt = time; if (!inside && into <= 0) { hub = null; page = null; }
        }
        // The edits of this file that are still kept, oldest first; in the replay only those that had happened.
        List<Edit> Pages() { List<Edit> l; if (hub == null || hub.Kind != 'f' || Taped || !S.Did.Trace.Edits.TryGetValue(hub.Note, out l)) return new List<Edit>(); int m = 0; if (Past) later.TryGetValue(hub.Note, out m); return m == 0 ? l : l.Take(Math.Max(0, l.Count - m)).ToList(); }
        void Leaf(int older) { List<Edit> l = Pages(); int i = l.IndexOf(page) - older; if (hub == null || hub.Kind != 'f' || i < 0 || i >= l.Count) return; page = l[i]; roll = 0; pageAt = time; }
        static List<string> Chop(string s, Font f, float w)
        {
            List<string> r = new List<string>(); s = new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).TrimEnd(); bool plain = s.All(c => c < 127); int n = Math.Max(8, (int)(w / He.Width("0", f))); while (s.Length > n || !plain && s.Length > 0 && He.Width(s, f) > w) { int m = Math.Min(n, s.Length); if (!plain) while (m > 1 && He.Width(s.Substring(0, m), f) > w) m--; if (m < s.Length && char.IsHighSurrogate(s[m - 1]) && m > 1) m--; r.Add(s.Substring(0, m)); s = s.Substring(m); } r.Add(s); return r;
        }
        void Compose(int w, bool tight)
        {
            List<Edit> l = Pages(); if (hub.Kind == 'f' && (page == null || !l.Contains(page))) { page = l.LastOrDefault(); roll = 0; } int at0 = page == null ? 0 : l.Count - l.IndexOf(page); string key = hub.Key + hub.How + hub.Name + w + tight + at0 + "/" + l.Count + "/" + hub.Floors; if (key == composed && composedFor == page) return; composed = key; if (composedFor != page || hub.Kind == 't') { composedFor = page; splinter = page != null && shown.Add(page); }
            rows = new List<Row>(); notes = new List<string>(); heads = new List<string>(); Action<char, string, Font> add = (c, s, f0) => { bool first = true; foreach (string x in Chop(s, f0, w - 58)) { rows.Add(new Row { K = c, T = x, First = first }); first = false; } };
            if (hub.Kind == 't')
            {
                Facts.Run r = S.Did.Tests.FirstOrDefault(x => x.Key == hub.Note); bool past = hub.Name.StartsWith("an earlier run"); List<string> cmd = Chop(hub.Note, He.Mono, w - 28); heads.AddRange(cmd.Take(tight ? 1 : 3)); if (cmd.Count > heads.Count) notes.Add("The command is longer, OPEN CARD shows the turn."); if (r == null) return;
                if (past) notes.Add("A later run took its place. Only its result is kept."); else if (r.Bad && r.Fails.Count == 0) add('w', "Names not told: the output does not say which tests failed.", He.Mono); else if (r.Bad) { foreach (string x in r.Fails) add('x', x, He.Mono); if (r.Fails.Count >= 40) notes.Add("Only the first 40 names are kept."); } else add('w', r.Ok ? "No test failed." : "The output does not tell the result.", He.Mono); return;
            }
            if (page == null) { add('w', "The text of this change is not known.", He.Mono); return; } bool dated = Dated(page); heads.Add(Folders.Tail(DirOf(hub.Note), He.Small, w - 28)); heads.Add("Edit " + at0 + " of " + l.Count + (at0 == 1 ? ", the newest" : ", newest first") + (dated ? ", " + page.At.ToString("HH:mm") : ", time not known") + (hub.Floors > l.Count ? ". " + (hub.Floors - l.Count) + " older no longer kept" : "")); if (tight) heads.RemoveAt(0);
            if (page.Secret) { add('w', "This file holds keys, so its text is not kept.", He.Mono); return; } if (page.Unknown) { add('w', "Hermes did not say what changed.", He.Mono); return; } if (page.Lines.Count == 0) { add('w', "The text of this older change is no longer kept.", He.Mono); return; }
            foreach (string x in page.Lines) { if (x[0] != '@') { add(x[0], x.Substring(1), He.Mono); continue; } System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(x, @"\+(\d+)"); rows.Add(new Row { K = '@', T = m.Success ? "LINE " + m.Groups[1].Value : "FURTHER DOWN" }); }
            if (page.Cut) notes.Add("Only the first " + page.Lines.Count + " lines are kept." + (page.Short ? " Hermes sent only a part, so there is more than the counts say." : " The counts are of the whole change.")); if (page.Lines.Any(x => x.Length > 300)) notes.Add("Very long lines end after 300 characters.");
        }
        // An edit has a true time when the event it came with has one.
        bool Dated(Edit e) { List<Beat> b = Beats; for (int i = b.Count - 1; i >= 0 && i < loose.Length; i--) if (b[i].Kind == 'f' && Math.Abs((b[i].At - e.At).TotalSeconds) < 1 && string.Equals(b[i].Key, hub.Note, StringComparison.OrdinalIgnoreCase)) return !loose[i]; return false; }
        Holo Frame()
        {
            bool file = hub.Kind == 'f'; int top = R.Y + 56, bottom = Gated ? Set().Box.Y - 8 : R.Bottom - (file ? 74 : 14), w = file ? Math.Min(980, R.Width - 24) : Math.Min(760, (int)(R.Width * 0.6)), x = file ? R.X + (R.Width - w) / 2 : R.Right - 12 - w, room = Math.Max(90, bottom - top); Compose(w, room < 230); Holo h = new Holo { Head = 36 + 16 * heads.Count };
            int foot = 24 + 16 * notes.Count; h.Rows = Math.Max(1, Math.Min(rows.Count, (room - h.Head - foot) / 17)); int high = Math.Min(room, h.Head + h.Rows * 17 + foot); h.Box = new Rectangle(x, top + (int)((room - high) * (file ? 0.3 : 0.4)), w, high); roll = Math.Max(0, Math.Min(rows.Count - h.Rows, roll)); return h;
        }
        // The walls fold outwards on their lower edges and let the light out.
        void Unfold(Thing b, double o, double h, double big)
        {
            Skin s = He.T; double w = b.Size, a = o * 1.32, lean = Math.Sin(a) * h, y = Math.Cos(a) * h; Color edge = s.Accent, face = He.Mix(s.Inflow, s.Accent, 0.6); int[] order = eye.Z < b.Z ? new[] { 2, 1, 3, 0 } : new[] { 0, 1, 3, 2 }; Block(b.X, b.Z, w, w, 0, 0.7, edge, s.Accent, 0.95, 0.9, big);
            foreach (int i in order) { double nx = i == 1 ? 1 : i == 3 ? -1 : 0, nz = i == 0 ? -1 : i == 2 ? 1 : 0; V3 p = new V3(b.X + nx * w, 0, b.Z + nz * w), side = new V3(-nz * w, 0, nx * w); Quad(At(p.X - side.X, 0.7, p.Z - side.Z), At(p.X + side.X, 0.7, p.Z + side.Z), At(p.X + side.X + nx * lean, 0.7 + y, p.Z + side.Z + nz * lean), At(p.X - side.X + nx * lean, 0.7 + y, p.Z - side.Z + nz * lean), edge, face, 0.75 - 0.25 * o, 0.85, big); }
            int n = Math.Min(12, b.Floors); for (int i = 1; i <= n; i++) Hoop6(b.X, 1 + h * i / n * (0.4 + 0.6 * o), b.Z, w * (0.9 - 0.4 * i / n), 4, Math.PI / 4 + (Lounge.Moves ? time * 0.2 : 0), s.Fg, 0.5 * o * (1 - i / (n + 2.0)), big);
        }
        void Beam(double k, double big)
        {
            if (into < 0.6 || !Here()) return; Holo h = Frame(); double a = E((into - 0.6) / 0.4), x, y, z; Skin s = He.T; double l = (h.Box.X - R.X) * k, r = (h.Box.Right - R.X) * k, low0 = (h.Box.Bottom - R.Y) * k, top = (h.Box.Y - R.Y) * k;
            if (hub.Kind == 'f') { if (!Gated && See(At(hub.X, 1, hub.Z), out x, out y, out z) && y > low0) for (int i = 0; i <= 16; i++) pic.Line(x + (i - 8) * 3 * big, y, l + (r - l) * i / 16, low0, s.Accent, 0.5 * a, 0.12 * a, big * (i == 0 || i == 16 ? 2 : 4)); return; }
            // Each name hangs on a crack of the tower.
            if (hub.How != 'f') return; Random d = new Random(hub.Seed); for (int i = 0; i < h.Rows && roll + i < rows.Count; i++) { Row q = rows[roll + i]; double u = 0.52 - 0.42 * ((roll + i) % 9 + 0.5) / 9, v = (((roll + i) * 7 + hub.Seed % 5) % 9 / 9.0 - 0.4) * hub.Size; if (q.K != 'x' || !q.First || !See(At(hub.X + v, hub.High * u, hub.Z - hub.Size - 0.3), out x, out y, out z)) continue; double ty = (h.Box.Y - R.Y + h.Head + i * 17 + 8) * k, mx = Mix(x, l, 0.6); pic.Dot(x, y, s.Tension, a, 4 * big); pic.Line(x, y, mx, ty, s.Tension, 0.9 * a, 0.5 * a, big * 1.2); pic.Line(mx, ty, l, ty, s.Tension, 0.5 * a, 0.9 * a, big * 1.2); }
        }
        void Glass(double k)
        {
            if (into < 0.6 || !Here()) return; double a = E((into - 0.6) / 0.35); Rectangle b = Frame().Box; double mx = b.X - R.X + b.Width / 2.0, my = b.Y - R.Y + b.Height / 2.0, w = b.Width / 2.0 * a, h = b.Height / 2.0 * Math.Max(0.03, a * a); Skin s = He.T; int x0 = (int)((mx - w) * k), x1 = (int)((mx + w) * k), y0 = (int)((my - h) * k), y1 = (int)((my + h) * k);
            pic.Shade(x0, y0, x1, y1, He.Mix(s.Bg, s.Accent, 0.03), 0.94); Color c = hub.How == 'f' ? s.Tension : s.Accent; pic.Line(x0, y0, x1, y0, c, 0.9, 0.9, 2 * k); pic.Line(x0, y1, x1, y1, c, 0.5, 0.5, k);
        }
        // The text itself is flat, sharp and in full size.
        void Pages(Graphics g)
        {
            if (hub == null) return; Skin s = He.T; Holo h = Frame(); Rectangle b = h.Box; bool file = hub.Kind == 'f', two = file && page != null && !page.Secret && !page.Unknown; Color tone = hub.How == 'f' ? s.Tension : s.Accent; He.Brackets(g, b, tone, 14); int right = b.Right - 14 - (extra.Any(q => q.Label == "OLDER") ? 128 : 0);
            if (two) { string plus = "+" + N(page.Added), minus = "-" + N(page.Removed); float wm = He.Width(minus, He.MonoB), wp = He.Width(plus, He.MonoB); Ink.Text(g, minus, He.MonoB, page.Removed > 0 ? s.Tension : s.Fg3, right - 10 - wm, b.Y + 12); Ink.Text(g, plus, He.MonoB, page.Added > 0 ? s.Accent : s.Fg3, right - 20 - wm - wp, b.Y + 12); right -= (int)(wm + wp) + 34; }
            Ink.Text(g, He.Fit(file ? hub.Name : "Tests: " + hub.Name, He.Name, right - b.X - 14), He.Name, file ? s.Fg : hub.How == 'f' ? s.Tension : s.Fg, b.X + 14, b.Y + 9); for (int i = 0; i < heads.Count; i++) Ink.Text(g, heads[i], file ? He.Small : He.Mono, i == heads.Count - 1 && file ? s.Fg2 : s.Fg3, b.X + 14, b.Y + 32 + i * 16);
            double age = Lounge.Moves ? time - pageAt : 99; int y = b.Y + h.Head; Color gone = He.Mix(s.Fg3, s.Tension, 0.55); using (SolidBrush add = new SolidBrush(He.A(s.Accent, 0.13))) using (SolidBrush cut = new SolidBrush(He.A(s.Tension, 0.1))) for (int i = 0; i < h.Rows && roll + i < rows.Count; i++, y += 17)
            {
                Row q = rows[roll + i]; int x = b.X + 8, w = b.Width - 24; if (q.K == '+') { double u = He.Clamp((age - i * 0.025) / 0.35), fade = He.Clamp(1 - (age - i * 0.025 - 0.2) / 0.9); g.FillRectangle(add, x, y, (float)(w * u), 17); if (fade > 0.02 && u > 0) He.Fill(g, He.A(s.Accent, 0.4 * fade), x, y, (float)(w * u), 17); }
                else if (q.K == '-') { g.FillRectangle(cut, x, y, w, 17); }
                if (q.K == '@') { He.Fill(g, s.Border, x + 24, y + 8, w - 24, 1); He.Fill(g, s.Bg, x + 24, y, He.Width(q.T, He.Small) + 10, 17); Ink.Text(g, q.T, He.Small, s.Inflow, x + 26, y + 1); continue; }
                if (q.First && (q.K == '+' || q.K == '-')) Ink.Text(g, q.K.ToString(), He.MonoB, q.K == '+' ? s.Accent : s.Tension, x + 6, y); if (q.K == 'x' && q.First) He.Fill(g, s.Tension, x + 7, y + 6, 5, 5); if (q.T != "") Ink.Text(g, q.T, He.Mono, q.K == '-' ? gone : q.K == '+' || q.K == 'x' || q.K == 'w' ? s.Fg : s.Fg2, x + 24, y);
            }
            if (splinter && age < 1.3) { int left = 140; using (SolidBrush k = new SolidBrush(s.Tension)) for (int i = 0; i < h.Rows && roll + i < rows.Count && left > 0; i++) if (rows[roll + i].K == '-') { Random d = new Random(roll + i + 77); float len = He.Width(rows[roll + i].T, He.Mono); int n = Math.Min(left, Math.Min(16, 3 + (int)len / 22)); left -= n; for (int j = 0; j < n; j++) { double px0 = d.NextDouble() * len, vx = (d.NextDouble() - 0.5) * 150, vy = -20 - d.NextDouble() * 70, a = He.Clamp((age - 0.12 - d.NextDouble() * 0.2) / 0.85); int size = 2 + d.Next(3); if (a <= 0 || a >= 1) continue; float u = (float)(b.X + 32 + px0 + vx * a), v = (float)(b.Y + h.Head + i * 17 + 8 + vy * a + 150 * a * a); if (u < b.X + 4 || u > b.Right - 8 || v < b.Y + 4 || v > b.Bottom - 6) continue; k.Color = He.A(s.Tension, 1 - a); g.FillRectangle(k, u, v, size + 2, size); } } }
            if (rows.Count > h.Rows) { int hi = h.Rows * 17, bar = Math.Max(12, hi * h.Rows / rows.Count); He.Fill(g, s.Border, b.Right - 9, b.Y + h.Head, 3, hi); He.Fill(g, tone, b.Right - 9, b.Y + h.Head + (hi - bar) * roll / (float)(rows.Count - h.Rows), 3, bar); int rest = rows.Count - roll - h.Rows; Ink.Text(g, rest > 0 ? "+" + rest + " LINES, CLICK OR SCROLL" : "END, CLICK FOR THE TOP", He.SmallB, s.Accent, b.X + 14, b.Bottom - 20); }
            for (int i = 0; i < notes.Count; i++) Ink.Text(g, He.Fit(notes[i], He.Small, b.Width - 28), He.Small, s.Tension, b.X + 14, b.Y + h.Head + h.Rows * 17 + 3 + i * 16); foreach (Hit q in extra.Where(q => q.Label != "more")) host.Btn(g, q);
        }

        /* ---- tests ---- */
        static void Cities(Action<string, bool> Is, Lounge l)
        {
            double now = 50; int answers = 0; Dive d = new Dive(l) { Now = () => now }; d.Answer = (p, v) => { answers++; return Task.FromResult(0); }; Rectangle r = new Rectangle(0, 0, 760, 480); List<Hit> hits = new List<Hit>(); Func<string, Hit> find = x => hits.FirstOrDefault(h => h.Label == x);
            using (Bitmap pad = new Bitmap(760, 480)) using (Graphics g = Graphics.FromImage(pad))
            {
                Px.Prep(g); Action<double> go = x => { for (double a = 0; a < x - 0.001; a += 0.05) { d.Step(0.05); now += 0.05; } hits.Clear(); d.Lay(hits, r); d.Draw(g, r); }; Func<string, object> obj = x => J.Obj(x.Replace('\'', '"')); Sess s = new Sess { Id = "t", Title = "T", Status = "idle", Cwd = @"C:\p", Since = new DateTime(2026, 3, 5, 9, 59, 59) }; Trace t = s.Did.Trace; DateTime clock = new DateTime(2026, 3, 5, 10, 0, 0);
                Action<string, string> edit = (f, diff) => { string p = @"C:\p\" + f; t.Call("edit", obj("{'args':{'path':'C:/p/" + f.Replace('\\', '/') + "'}}")); t.Beats.Last().At = clock = clock.AddSeconds(2); if (!s.Did.Files.Contains(p)) s.Did.Files.Add(p); t.Changed(p, "patch", obj("{'inline_diff':'" + diff + "'}"), true); t.Beats.Last().At = t.Edits[p].Last().At = clock = clock.AddSeconds(1); };
                edit(@"src\a.cs", "+one"); edit(@"src\b.css", "+two"); edit(@"docs\c.md", "-old\\n+new"); d.Open(s, 9, r); d.Skip(); go(0.2); Func<string, Thing> at = x => d.Things.First(q => q.Name == x && q.Gone == 0); double ax = at("a.cs").X, cz = at("c.md").Z, cx = at("c.md").X; Random dice = new Random(3); for (int i = 0; i < 37; i++) edit((i % 4 == 0 ? @"src\" : i % 4 == 1 ? @"docs\" : i % 4 == 2 ? @"tests\unit\" : @"src\parts\") + "f" + i + ".py", "+x"); for (int i = 0; i < 6; i++) edit(@"src\a.cs", "-" + i + "\\n+" + (i + 1)); go(0.2);
                Is("city: places stay while files are added", at("a.cs").X == ax && at("c.md").X == cx && at("c.md").Z == cz && d.Things.Count(x => x.Kind == 'f') == 40 && d.Things.Where(x => x.Kind == 'f').Select(x => x.Way).Distinct().Count() == 40); Is("city: a lot holds one folder", d.Things.Where(x => x.Kind == 'f').GroupBy(x => x.Way / 4).All(q => q.Select(x => DirOf(x.Note)).Distinct().Count() == 1));
                Is("city: one floor per edit", at("a.cs").Floors == 7 && at("b.css").Floors == 1 && d.Things.Where(x => x.Kind == 'f').All(x => x.Floors == t.Count[x.Note]) && HighOf(7) > HighOf(1)); Is("city: the kind of file is its shape", ShapeOf("a.cs") == 'c' && ShapeOf("b.css") == 's' && ShapeOf("c.md") == 'd' && ShapeOf("x.json") == 'j' && ShapeOf("x.png") == 'p' && ShapeOf("LICENSE") == 'o'); Is("city: folders by name", d.Folder(@"C:\p\src\parts") == "src/parts" && d.Folder(@"C:\p") == "p");
                string[] own; List<string> many = Enumerable.Range(0, 30).Select(i => @"C:\q\d" + i + @"\x.cs").ToList(); int[] put = Plots(many, out own); Is("city: more folders than room are said, not hidden", put.Count(x => x >= 0) == 19 && own[15] == Rest);
                // The replay of the turn.
                s.Did.Tests.Add(new Facts.Run { Key = "pytest", Say = "3 passed", Ok = true }); t.Ran("pytest", true); t.Beats.Last().At = clock = clock.AddSeconds(1); t.Ran("pytest", false); t.Beats.Last().At = clock = clock.AddSeconds(90); s.Moons.Add(new Moon { Id = "m" }); go(1); Func<string> plan = () => string.Join("|", d.Things.Where(x => x.Gone == 0).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + x.X + "," + x.Z + "," + x.Floors + x.How + x.Name).ToArray()); string live = plan();
                d.Film(); d.run = false; go(2); Is("turn replay: it begins with an empty plain", d.Things.Count == 0 && d.Tape_.StartsWith("Before")); d.To(0.5); go(1); int half = d.Things.Count(x => x.Kind == 'f'), fs = t.Beats.Take(d.upto).Count(x => x.Kind == 'f'); Is("turn replay: half way stands what had happened", half > 3 && half < 40 && d.Things.Where(x => x.Kind == 'f').Sum(x => x.Floors) == fs && d.Things.All(x => x.Kind == 'f') && d.Tape_.StartsWith("10:"));
                d.To((d.cum[t.Beats.Count - 2] + 0.05) / d.Total_); go(1); Is("turn replay: an earlier test run keeps its own result", d.Things.First(x => x.Kind == 't').How == 'f' && d.Things.First(x => x.Kind == 't').Name.Contains("earlier")); d.To(1); go(1); Is("turn replay: the end is the live city", plan() == live && d.shorter); d.To(0.2); d.Live(); go(1); Is("turn replay: LIVE as well", plan() == live && !d.film);
                d.Film(); go(1); bool plays = d.run && d.upto > 0 && d.cars.Count > 0; d.Key(Keys.Space); int stop = d.upto; go(0.3); bool holds = !d.run && d.upto == stop; d.Key(Keys.Space); go(8); Is("turn replay: it plays, holds and ends", plays && holds && d.glue && plan() == live); edit(@"src\late.cs", "+z"); go(1); Is("turn replay: at the end new work goes on", d.Things.Any(x => x.Name == "late.cs")); d.Key(Keys.Escape); Is("turn replay: Escape closes it, not the city", !d.film && d.City);
                s.Did.Partial = true; d.lastNo = 0; t.Beats[1].At = t.Beats[0].At; d.Recount(); Is("turn replay: no invented times", d.loose[0] && d.loose[1] && !d.loose[3]); s.Did.Partial = false; for (int i = 0; i < 12; i++) t.Call("read", obj("{'args':{}}")); foreach (Beat b in t.Beats.Skip(t.Beats.Count - 12)) b.At = clock.AddSeconds(50); d.Recount(); Is("turn replay: a crowd in one moment has only an order", d.loose[t.Beats.Count - 1] && !d.loose[t.Beats.Count - 13]);
                go(0.05); for (int i = 0; i < 300; i++) t.Call("read", obj("{'args':{'path':'C:/p/src/a.cs'}}")); int calls = t.Calls; go(0.05); Is("traffic: few are drawn, all are counted", d.cars.Count == MostCars && d.Tell()[0].Contains(N(calls) + " tool calls") && Math.Abs(d.cars.Last().Way.Last().X - ax) < 0.01); go(8); Is("traffic: they arrive and are gone", d.cars.Count == 0);
                s.Status = "working"; s.Act = "edit"; s.Activity = "editing"; t.Call("edit", obj("{'args':{'path':'C:/p/src/brand-new.cs'}}")); double sx, sz; bool lot = d.Site(d.Editing(), out sx, out sz); edit(@"src\brand-new.cs", "+n"); go(0.1); Is("crane: on the place where the file will stand", lot && at("brand-new.cs").X == sx && at("brand-new.cs").Z == sz); s.Status = "idle"; s.Act = "think"; Is("crane: only while something is edited", d.Editing() == "");
                // Inside.
                string big = string.Join("\\n", Enumerable.Range(0, 200).Select(i => (i % 3 == 0 ? "-" : "+") + "line " + i + new string('y', i)).ToArray()) + "\\n+the very last line"; edit(@"src\a.cs", big); d.turnBy = 0; go(0.1); Thing a0 = at("a.cs"); Point mid = Point.Round(new PointF(a0.Box.X + a0.Box.Width / 2, a0.Box.Y + a0.Box.Height * 0.4f)); foreach (Thing x in d.Things) if (x != a0) x.Box = RectangleF.Empty; d.Press(mid, MouseButtons.Left); d.Drag(new Point(mid.X + 1, mid.Y)); d.Release(); go(1.2);
                Is("inside: a click opens the building", d.inside && d.hub.Name == "a.cs" && d.into == 1 && d.rows.Any(x => x.K == '-' && x.T.StartsWith("line 0")) && find("OLDER") != null && !find("OLDER").Off && find("NEWER").Off); HashSet<int> read = new HashSet<int>(); for (int i = 0; i < 300; i++) { Holo h = d.Frame(); for (int j = 0; j < h.Rows; j++) read.Add(d.roll + j); d.Wheel(-120); } d.Frame(); Is("inside: a long change can be read to its last line", read.Count == d.rows.Count && d.rows[d.roll + d.Frame().Rows - 1].T == "the very last line" && string.Join("", d.rows.Select(x => x.T).ToArray()).Contains("line 199" + new string('y', 199)));
                d.Key(Keys.Right); go(0.1); Is("inside: older edits", d.rows.Count == 2 && d.heads.Last().StartsWith("Edit 2 of 8")); edit(@"src\a.cs", "+newest"); go(0.1); Is("inside: a new edit does not turn the page", d.rows[0].T == "5" && d.heads.Last().StartsWith("Edit 3 of 9")); d.Key(Keys.Escape); go(1); bool back = d.City && d.hub == null && !d.Leaving; d.Key(Keys.Escape); Is("inside: Escape goes back one level at a time", back && d.Leaving); d.Skip(); d.Open(s, 9, r); d.Skip(); go(0.1);
                edit(@"src\.env", "+KEY=HUSHHUSH"); edit(@"src\odd.cs", ""); go(0.1); d.Look(at(".env")); go(1.2); Is("inside: a file with keys shows none", d.rows.Count == 1 && d.rows[0].T.Contains("holds keys") && !d.rows.Any(x => x.T.Contains("HUSH"))); d.Look(at("odd.cs")); go(0.2); Is("inside: an unknown change says so", d.rows[0].T.Contains("did not say")); Point off = new Point(d.Frame().Box.X - 4, d.Frame().Box.Y + 5); d.Press(off, MouseButtons.Left); d.Release(); Is("inside: a click outside goes back", !d.inside); go(1);
                Facts.Run bad = new Facts.Run { Key = "npm test", Say = "2 failed", Bad = true }; s.Did.Tests.Add(bad); t.Ran("npm test", true); go(0.1); d.Look(d.Things.First(x => x.Note == "npm test")); go(1.2); bool told = d.rows[0].T.StartsWith("Names not told"); d.Back(); go(1); bad.Fails.AddRange(new[] { "sorts by day", "keeps names" }); d.Look(d.Things.First(x => x.Note == "npm test")); go(1.2); Is("tower: names of failed tests, or that they are not told", told && d.rows.Select(x => x.T).SequenceEqual(new[] { "sorts by day", "keeps names" }));
                d.Back(); go(1); d.Look(at("a.cs")); go(1.2); Prompt q0 = new Prompt { Id = "1", Kind = "approval", Text = "git push", Choices = new List<string> { "once", "deny" } }; s.Status = "waiting"; s.Prompts.Add(q0); go(0.7); Hit allow = find("ALLOW ONCE"); Rectangle gate = d.Set().Box; Is("inside: a question stands on top, uncovered and usable", d.inside && allow != null && !allow.Off && gate.Contains(allow.R) && !d.Frame().Box.IntersectsWith(gate) && d.extra.All(h => !h.R.IntersectsWith(gate))); allow.Do(); d.Key(Keys.Escape); Is("inside: it is answered there", answers == 1 && !d.inside && d.City); go(1);
                d.Film(); go(0.5); Is("turn replay: a question stops it and stays free", !d.run && !d.Reel.IntersectsWith(d.Set().Box) && find("ALLOW ONCE") != null); d.run = true; s.Prompts.Clear(); s.Prompts.Add(new Prompt { Id = "2", Kind = "approval", Text = "again", Choices = new List<string> { "once", "deny" } }); go(0.05); Is("turn replay: and so does the next one", !d.run); s.Prompts.Clear(); s.Status = "working"; go(0.1); s.Begin(); go(1); Is("turn replay: a new turn ends it", !d.film && d.Things.Count(x => x.Kind == 'f') == 0);
                d.Taped = true; edit(@"src\a.cs", "+x"); go(0.2); Is("day replay: contents are not recorded", d.Things.Count(x => x.Kind == 'f') == 0 && find("REPLAY THIS TURN") == null && d.Tell().Any(x => x.Contains("contents")));
            }
            d.Shut();
        }
        public static void Tests(Action<string, bool> Is)
        {
            bool motion = PixelForm.Motion; PixelForm.Motion = true; try
            {
                using (Lounge l = new Lounge(true))
                {
                    double now = 100; int answers = 0, closed = 0; bool there = true; string said = ""; Dive d = new Dive(l) { Now = () => now, Here = () => there, Closed = () => closed++ }; d.Answer = (p, v) => { answers++; said = v; p.Sending = true; return Task.FromResult(0); }; Rectangle r = new Rectangle(0, 62, 760, 480); List<Hit> hits = new List<Hit>(); Action lay = () => { hits.Clear(); d.Lay(hits, r); }; Action<double> run = x => { for (double a = 0; a < x - 0.001; a += 0.03) { d.Step(0.03); now += 0.03; } lay(); }; Func<string, Hit> find = x => hits.FirstOrDefault(h => h.Label == x);
                    Sess s = new Sess { Id = "a", Title = "A", Status = "idle" }; d.Open(s, 9); lay(); run(0.3); bool fly = d.Flying; run(1.2); Is("dive: a flight ends in the city", fly && d.City); Is("dive: an empty session has no buildings", d.Things.Count == 0 && d.Tell()[0].StartsWith("Nothing stands") && d.Path.Count == 0); d.Back(); bool away = d.Leaving; run(1); Is("dive: back to the map", away && !d.On && closed == 1);
                    d.Open(s, 9); d.Press(new Point(5, 5), MouseButtons.Left); Is("dive: a click skips the flight", d.City); d.Back(); d.Key(Keys.Escape); Is("dive: Escape skips the way back", !d.On); d.Open(s, 9); d.Key(Keys.Escape); bool skipped = d.City; d.Key(Keys.Escape); Is("dive: Escape skips, then leaves", skipped && d.Leaving); d.Skip(); PixelForm.Motion = false; d.Open(s, 9); bool still = d.City; d.Back(); Is("dive: without motion it is there at once", still && !d.On); PixelForm.Motion = true;
                    s.Did.Files.Add(@"C:\x\one.cs"); s.Did.Files.Add(@"C:\x\two.cs"); s.Did.Tests.Add(new Facts.Run { Key = "npm test", Say = "3 failed", Bad = true }); s.Did.Tests.Add(new Facts.Run { Key = "pytest", Say = "tests ran, result unclear" }); s.Moons.Add(new Moon { Id = "m" }); d.Open(s, 9); d.Skip(); run(0.1); Thing one = d.Things.First(x => x.Name == "one.cs"); double x1 = one.X, z1 = one.Z, h1 = one.High; for (int i = 0; i < 60; i++) s.Did.Files.Add(@"C:\x\f" + i + ".cs"); run(0.1);
                    Is("city: one building per file, one tower per test, one pad per subagent", d.Things.Count(x => x.Kind == 'f') == 62 && d.Things.Count(x => x.Kind == 't') == 2 && d.Things.Count(x => x.Kind == 'p') == 1 && d.Tell()[0].Contains("62 files")); Is("city: a building stays where it is", one.X == x1 && one.Z == z1 && one.High == h1 && d.Things.Contains(one) && d.Things.Where(x => x.Kind == 'f').Select(x => x.Way).Distinct().Count() == 62); Is("city: a failed and an unclear test look different", d.Things.First(x => x.Note == "npm test").How == 'f' && d.Things.First(x => x.Note == "pytest").How == '?');
                    s.Status = "working"; s.Act = "terminal"; s.Activity = "$ npm test"; bool test = d.Struck() != null && d.Struck().Note == "npm test"; s.Activity = "$ git status"; bool none = d.Struck() == null; s.Act = "edit"; s.Activity = "editing src/two.cs"; Is("city: the tool strikes what it names", test && none && d.Struck().Name == "two.cs"); s.Activity = "editing src/untwo.cs"; Is("city: and nothing that only looks like it", d.Struck() == null); s.Begin(); s.Moons.Clear(); run(2); Is("city: a new turn begins with an empty plain", d.Things.Count == 0);
                    d.Taped = true; s.Did.Files.Add("x"); run(0.1); Is("city: a replay says what is not recorded", d.Things.Count == 0 && d.Tell().Any(x => x.Contains("not recorded")) && find("OPEN CARD") == null); d.Taped = false; Sess other = new Sess { Id = "b", Title = "B", Status = "idle" }; d.Go(other, 1); run(0.3); bool old = d.S == s; run(1); Is("dive: to the neighbour", old && d.S == other && d.City);
                    string cmd = string.Join("\n", Enumerable.Range(0, 90).Select(i => "echo line-" + i + " " + new string('x', i)).ToArray()) + "\nrm -rf the-last-word"; Prompt p1 = new Prompt { Id = "1", Kind = "approval", Text = cmd, Choices = new List<string> { "once", "deny" } }; s.Status = "waiting"; s.Prompts.Add(p1); d.Skip(); d.Drop(); d.Open(s, 9); d.Step(0.01); lay(); Hit allow = find("ALLOW ONCE"); Is("gate: on the first frame, but not for a double click", allow != null && allow.Off && d.Flying && find("DENY") != null && hits.All(h => h.Label != "ALWAYS ALLOW")); allow.Do(); Is("gate: a click too early answers nothing", answers == 0);
                    HashSet<string> read = new HashSet<string>(); for (int i = 0; i < 400; i++) { Plan k = d.Set(); for (int j = 0; j < k.Rows; j++) read.Add(d.scroll + j + ""); d.Wheel(-120); } d.Set(); Is("gate: the whole command can be read", read.Count == d.lines.Count && string.Join("", d.lines.ToArray()).Replace(" ", "") == cmd.Replace("\n", "").Replace(" ", "") && d.lines[d.scroll + d.Set().Rows - 1].Contains("the-last-word"));
                    run(0.63); bool inFlight = d.Flying; allow = find("ALLOW ONCE"); bool ready = !allow.Off; allow.Do(); allow.Do(); lay(); Is("gate: it can be answered during the flight, a double click answers once", inFlight && ready && answers == 1 && said == "once" && find("SENDING") != null && find("SENDING").Off); p1.Sending = false; p1.Error = "Not sent (x)."; lay(); Is("gate: an error is shown and it can be tried again", d.Set().Error.Count > 0 && !find("ALLOW ONCE").Off);
                    d.Choose(p1, "always"); Is("gate: a choice Hermes did not send is no choice", answers == 1); d.Key(Keys.Enter); d.Key(Keys.Space); d.Key(Keys.Escape); if (d.City) d.Key(Keys.Escape); Is("gate: no key answers", answers == 1); d.Choose(p1, "once"); bool shut = d.Leaving && answers == 1; d.Skip(); d.Drop(); d.Open(s, 9); d.Skip(); run(0.7); Is("gate: nothing is answered on the way out", shut);
                    s.Prompts.Clear(); Prompt p2 = new Prompt { Id = "2", Kind = "approval", Text = "second", Choices = new List<string> { "once", "session", "always", "deny" } }; s.Prompts.Add(p2); d.Step(0.01); lay(); Is("gate: the next question waits for a moment again", find("ALLOW ONCE").Off && find("ALLOW THIS SESSION") != null && find("ALWAYS ALLOW") != null);
                    Func<string, Prompt> same = id => new Prompt { Id = id, Kind = "approval", Text = "same text", Choices = new List<string> { "once", "deny" } }; s.Prompts.Clear(); s.Prompts.Add(same("s1")); run(0.7); Hit b1 = find("ALLOW ONCE"); bool open1 = !b1.Off; s.Prompts.Clear(); s.Prompts.Add(same("s2")); d.Step(0.01); lay(); Hit b2 = find("ALLOW ONCE"); bool shut2 = b2.Off; run(0.7); Hit b3 = find("ALLOW ONCE");
                    Is("gate: a button held on one question is another button on the next", open1 && shut2 && !b3.Off && b1.R != b2.R && b2.R != b3.R && b1.R != b3.R); s.Prompts.Clear();
                    s.Status = "working"; run(0.1); s.Prompts.Add(same("s3")); run(1.2); s.Status = "waiting"; d.Step(0.01); lay(); Hit late = find("ALLOW ONCE"); bool shut3 = late != null && late.Off; run(0.7); Is("gate: a panel that shows late is guarded from the moment it shows", shut3 && !find("ALLOW ONCE").Off); s.Prompts.Clear(); s.Prompts.Add(new Prompt { Id = "3", Kind = "clarify", Text = "Which one?", Choices = new List<string> { "red", "blue" } }); run(0.7); Is("gate: a question leads to the card", find("ANSWER ON THE CARD") != null && find("RED") == null); int cards = 0; d.Card = x => cards++; find("ANSWER ON THE CARD").Do(); Is("gate: which opens", cards == 1);
                    Dive early = new Dive(l); Sess asks = new Sess { Id = "w", Title = "W", Status = "waiting" }; asks.Prompts.Add(new Prompt { Id = "9", Kind = "approval", Text = "echo one two three", Choices = new List<string> { "once", "deny" } }); early.Open(asks, 9); early.Step(0.03); Is("gate: a frame before the page is laid out is fine", early.lines.Count == 1);
                    there = false; run(0.1); Is("dive: a session that is gone says so and offers BACK", d.Status.Contains("gone") && find("BACK") != null && find("OPEN CARD").Off && find("ANSWER ON THE CARD") == null); d.Drop();
                }
            }
            catch (Exception e) { Is("dive: " + e, false); } try { using (Lounge l = new Lounge(true)) Cities(Is, l); } catch (Exception e) { Is("city: " + e, false); } finally { PixelForm.Motion = motion; }
        }
    }
}
