using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Vizor.Deck
{
    // Pixel art that can be turned: flat slices, ground first, each rotated and lifted by one pixel.
    // A strip is a PNG resource "stack.<name>.png" of square slices in one row, ground slice on the left, front pointing down.
    // Its pixels hold no colours but a role and a light, so a sprite follows the palette: red = light 0..255, green = role * 40, alpha 255 or 0.
    // Roles: 0 accent, 1 neutral, 2 tension, 3 inflow, 4 dark material.
    class Stack
    {
        public readonly int Size, Count; public readonly ushort[] Px;   // role << 8 | light, +0x8000 when solid; slice by slice
        public Stack(int size, int count) { Size = size; Count = count; Px = new ushort[size * size * count]; }
        public void Set(int x, int y, int z, int role, int light) { if (x >= 0 && y >= 0 && z >= 0 && x < Size && y < Size && z < Count) Px[(z * Size + y) * Size + x] = (ushort)(0x8000 | role << 8 | Math.Max(0, Math.Min(255, light))); }
        public static Stack Read(Bitmap b)
        {
            int n = b.Height; if (n == 0 || b.Width % n != 0) throw new ArgumentException("a strip needs square slices"); Stack s = new Stack(n, b.Width / n);
            for (int z = 0; z < s.Count; z++) for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { Color c = b.GetPixel(z * n + x, y); if (c.A > 127) s.Set(x, y, z, Math.Min(4, (c.G + 20) / 40), c.R); }
            return s;
        }
        static readonly Dictionary<string, Stack> all = new Dictionary<string, Stack>();
        // Null when the picture is not in the exe.
        public static Stack Get(string name)
        {
            Stack s; if (all.TryGetValue(name, out s)) return s;
            using (Stream f = Assembly.GetExecutingAssembly().GetManifestResourceStream("stack." + name + ".png")) if (f != null) using (Bitmap b = new Bitmap(f)) s = Read(b);
            all[name] = s; return s;
        }

        static string key = ""; static readonly int[] ink = new int[5 * 256];
        public static int[] Inks()
        {
            if (key == He.Key) return ink; key = He.Key; Skin t = He.T; Color[] hue = { t.Accent, He.Mix(t.Fg3, t.Fg2, 0.5), t.Tension, t.Inflow, t.Strong };
            for (int r = 0; r < 5; r++) for (int l = 0; l < 256; l++) ink[r * 256 + l] = (l < 128 ? He.Mix(He.Mix(t.Bg, hue[r], 0.22), hue[r], l / 128.0) : He.Mix(hue[r], t.Fg, (l - 128) / 127.0 * 0.75)).ToArgb();
            return ink;
        }

        public static void Tests(Action<string, bool> Is)
        {
            Stack s = new Stack(8, 3); s.Set(4, 4, 0, 0, 200); s.Set(4, 4, 2, 2, 100); s.Set(9, 9, 9, 0, 0); Is("stack: only what is inside is kept", s.Px.Count(x => x != 0) == 2);
            Rig r = new Rig(24, 24); r.Put(s, 12, 18, 0, 0); r.Render(false); int a = r.Solid; r.Clear(); r.Put(s, 12, 18, 0, Math.PI / 3); r.Render(true); Is("stack: turning keeps it, an outline adds to it", a >= 2 && r.Solid > a); r.Dispose();
        }
    }

    // Several stacks drawn together in art pixels, so an arm can pass behind a head. Drawn small, then shown at a whole-number zoom.
    class Rig : IDisposable
    {
        class Part { public Stack S; public double X, Y, Z, Turn; public Func<int, PointF> Lean; public int Role; public double Light; }
        public readonly int W, H; public readonly Bitmap B; readonly int[] P; GCHandle pin; readonly List<Part> parts = new List<Part>(); public double Squash = 0.75;
        public int Solid { get { return P.Count(x => x != 0); } }
        public Rig(int w, int h) { W = w; H = h; P = new int[w * h]; pin = GCHandle.Alloc(P, GCHandleType.Pinned); B = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, pin.AddrOfPinnedObject()); }
        public void Dispose() { B.Dispose(); if (pin.IsAllocated) pin.Free(); }
        public void Clear() { parts.Clear(); Array.Clear(P, 0, P.Length); }
        // x, y: the ground point in the rig. z: art pixels above the ground. turn: radians. lean: how far slice n is moved. role: -1 keeps the sprite's own. light: 1 is normal.
        public void Put(Stack s, double x, double y, double z, double turn, Func<int, PointF> lean = null, int role = -1, double light = 1) { if (s != null) parts.Add(new Part { S = s, X = x, Y = y, Z = z, Turn = turn, Lean = lean, Role = role, Light = light }); }
        public void Render(bool outline)
        {
            if (parts.Count == 0) return; int[] ink = Stack.Inks(); int from = (int)Math.Floor(parts.Min(p => p.Z)), to = (int)Math.Ceiling(parts.Max(p => p.Z + p.S.Count));
            for (int z = from; z <= to; z++) foreach (Part p in parts.OrderBy(q => q.Y))
            {
                int n = z - (int)Math.Round(p.Z), size = p.S.Size; if (n < 0 || n >= p.S.Count) continue; PointF l = p.Lean == null ? PointF.Empty : p.Lean(n);
                double c = Math.Cos(p.Turn), s = Math.Sin(p.Turn), mid = (size - 1) / 2.0, reach = size * 0.71 + 1, cx = p.X + l.X, cy = p.Y + l.Y * Squash - z;
                int x0 = Math.Max(0, (int)(cx - reach)), x1 = Math.Min(W - 1, (int)(cx + reach)), y0 = Math.Max(0, (int)(cy - reach * Squash)), y1 = Math.Min(H - 1, (int)(cy + reach * Squash)), at = n * size * size;
                for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
                {
                    double dx = x - cx, dy = (y - cy) / Squash; int u = (int)Math.Round(dx * c + dy * s + mid), v = (int)Math.Round(-dx * s + dy * c + mid); if (u < 0 || v < 0 || u >= size || v >= size) continue;
                    int q = p.S.Px[at + v * size + u]; if (q == 0) continue; int light = q & 255; if (p.Light != 1) light = Math.Max(0, Math.Min(255, (int)(light * p.Light))); P[y * W + x] = ink[(p.Role < 0 ? q >> 8 & 7 : p.Role) * 256 + light];
                }
            }
            if (!outline) return; int edge = He.Mix(He.T.Bg, Color.Black, 0.35).ToArgb(); List<int> rim = new List<int>();
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int i = y * W + x; if (P[i] == 0 && (x > 0 && P[i - 1] != 0 || x < W - 1 && P[i + 1] != 0 || y > 0 && P[i - W] != 0 || y < H - 1 && P[i + W] != 0)) rim.Add(i); }
            foreach (int i in rim) P[i] = edge;
        }
        // Crisp at any whole zoom: x, y is the top left corner in drawing units.
        public void Show(Graphics g, float x, float y, int zoom)
        {
            System.Drawing.Drawing2D.GraphicsState st = g.Save(); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            g.DrawImage(B, new Rectangle((int)Math.Round(x), (int)Math.Round(y), W * zoom, H * zoom), 0, 0, W, H, GraphicsUnit.Pixel); g.Restore(st);
        }
    }
}
