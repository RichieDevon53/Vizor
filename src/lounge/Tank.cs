using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    // Inky's tank: a world of voxels seen from above that can be turned, moved and brought nearer.
    // Every pixel sends one ray down through the water and takes the first voxel it meets, so walls have no gaps from any side.
    class Tank
    {
        public const double Pitch = 0.62, Rise = 0.7846;             // how flat the ground looks, how high a voxel stands: sine and cosine of the view
        public int N, T, Count; ushort[] vox; byte[] at_z, top, tall, wide; int[] first; int B, F;     // vox: material << 8 | light, column after column from the ground up; at_z: how high each one is; first: where a column starts. top, tall: the highest voxel of each 8 x 8 field and of each column. wide: fields of 4 x 4, each with its neighbours, and two fields of open water around the tank

        public static Tank Read(Stream f)
        {
            BinaryReader r = new BinaryReader(f); if (new string(r.ReadChars(4)) != "TNK2") throw new InvalidDataException("tank"); Tank t = new Tank { N = r.ReadInt32(), T = r.ReadInt32(), Count = r.ReadInt32() }; int n = t.Count, N = t.N, T = t.T; if (N < 8 || N > 1024 || T < 8 || T > 250 || n < 1 || n > 4000000) throw new InvalidDataException("tank size");
            byte[] raw = new byte[n * 6]; using (DeflateStream d = new DeflateStream(f, CompressionMode.Decompress)) { int at = 0, k; while (at < raw.Length && (k = d.Read(raw, at, raw.Length - at)) > 0) at += k; if (at < raw.Length) throw new InvalidDataException("tank short"); }
            t.vox = new ushort[n]; t.at_z = new byte[n]; t.first = new int[N * N + 1]; t.B = (N + 7) / 8; t.top = new byte[t.B * t.B]; t.tall = new byte[N * N]; int p = 0, open = 0;
            for (int i = 0; i < n; i++)
            {
                int step = raw[i] | raw[n + i] << 8 | raw[2 * n + i] << 16 | raw[3 * n + i] << 24; p += step; if (p < 0 || p >= N * N * T || i > 0 && step <= 0) throw new InvalidDataException("tank order"); int z = p % T, c = p / T, b = c / N / 8 * t.B + c % N / 8; while (open <= c) t.first[open++] = i;
                t.vox[i] = (ushort)(raw[4 * n + i] << 8 | raw[5 * n + i]); t.at_z[i] = (byte)z; if (t.top[b] < z + 1) t.top[b] = (byte)(z + 1); if (t.tall[c] < z + 1) t.tall[c] = (byte)(z + 1);
            }
            while (open <= N * N) t.first[open++] = n;
            t.F = (t.N + 3) / 4 + 4; t.wide = new byte[t.F * t.F]; for (int c = 0; c < t.tall.Length; c++) { byte h = t.tall[c]; int fx = c % t.N / 4 + 2, fy = c / t.N / 4 + 2; for (int y = fy - 1; y <= fy + 1; y++) for (int x = fx - 1; x <= fx + 1; x++) if (t.wide[y * t.F + x] < h) t.wide[y * t.F + x] = h; } return t;
        }

        public int Top(double x, double y) { int u = (int)x, v = (int)y; return u < 0 || v < 0 || u >= N || v >= N ? 0 : tall[v * N + u]; }
        // hit: material << 8 | light, 0 is water. near: how near the camera each hit is, for what is drawn into the world later.
        public void Shoot(ushort[] hit, float[] near, int W, int H, double cx, double cy, double turn, double px, double py, double zoom)
        {
            // Neighbouring pixels go through the same water: one ray finds how deep a whole tile can start.
            int tile = zoom >= 2 ? 8 : 4, wide_ = (W + tile - 1) / tile;
            Parallel.For(0, (H + tile - 1) / tile, j => { float[] deep = new float[wide_]; for (int i = 0; i < wide_; i++) deep[i] = Deep((i + 0.5) * tile - cx, (j + 0.5) * tile - cy, turn, px, py, zoom); for (int y = j * tile; y < Math.Min(H, (j + 1) * tile); y++) Row(y, deep, tile, hit, near, W, cx, cy, turn, px, py, zoom); });
        }
        // No voxel is met above this depth within 4 voxels of the ray, which is more than half a tile.
        float Deep(double X, double Y, double turn, double px, double py, double zoom)
        {
            float s = (float)Math.Sin(turn), c = (float)Math.Cos(turn), L = (float)(Rise / Pitch), du = -s * L, dv = -c * L, gx = (float)(X / zoom), gy = (float)(Y / (Pitch * zoom)) + T * L, u = gx * c + gy * s + (float)px + 8.5f, v = -gx * s + gy * c + (float)py + 8.5f; int f = F, n = f * 4; byte[] m = wide;
            float au = Math.Abs(du) < 1e-6f ? 1e9f : 1 / Math.Abs(du), av = Math.Abs(dv) < 1e-6f ? 1e9f : 1 / Math.Abs(dv), a0 = du > 0 ? -u * au : (u - n) * au, a1 = du > 0 ? (n - u) * au : u * au, b0 = dv > 0 ? -v * av : (v - n) * av, b1 = dv > 0 ? (n - v) * av : v * av, w = Math.Max(0, Math.Max(a0, b0)), end = Math.Min(T, Math.Min(a1, b1)); if (w >= end) return T; w += 1e-3f;
            while (w < end)
            {
                float x = u + du * w, y = v + dv * w, z = T - w; int iu = (int)x >> 2, iv = (int)y >> 2; if (x < 0 || y < 0 || iu >= f || iv >= f) break; int h = m[iv * f + iu]; if (z <= h) return Math.Max(0, w - 0.01f);
                float eu = (du > 0 ? iu * 4 + 4 - x : x - iu * 4) * au, ev = (dv > 0 ? iv * 4 + 4 - y : y - iv * 4) * av, e = Math.Min(z - h, Math.Min(eu, ev)); w += e + 1e-3f;
            }
            return T;
        }
        // One line of the picture. Everything it needs is kept in locals: that alone makes it several times as quick.
        void Row(int Y, float[] deep, int tile, ushort[] hit, float[] near, int W, double cx, double cy, double turn, double px, double py, double zoom)
        {
                float s = (float)Math.Sin(turn), c = (float)Math.Cos(turn), L = (float)(Rise / Pitch); float du = -s * L, dv = -c * L; int n = N, t = T, b = B; ushort[] V = vox; byte[] top_ = top, tall_ = tall, high = at_z; int[] start = first;
                float au = Math.Abs(du) < 1e-6f ? 1e9f : 1 / Math.Abs(du), av = Math.Abs(dv) < 1e-6f ? 1e9f : 1 / Math.Abs(dv); int su = du > 0 ? 1 : -1, sv = dv > 0 ? 1 : -1;
                int at = Y * W; float gy = (float)((Y + 0.5 - cy) / (Pitch * zoom)) + t * L;
                for (int X = 0; X < W; X++, at++)
                {
                    float gx = (float)((X + 0.5 - cx) / zoom), u = gx * c + gy * s + (float)px + 0.5f, v = -gx * s + gy * c + (float)py + 0.5f, w = 0; hit[at] = 0; near[at] = -1e9f;
                    // Where the ray enters and leaves the square of the tank, measured in height below the surface.
                    float a0 = du > 0 ? -u * au : (u - n) * au, a1 = du > 0 ? (n - u) * au : u * au, b0 = dv > 0 ? -v * av : (v - n) * av, b1 = dv > 0 ? (n - v) * av : v * av; if (a0 > w) w = a0; if (b0 > w) w = b0; float d0 = deep[X / tile]; if (d0 > w) w = d0; float end = a1 < b1 ? a1 : b1; if (end > t) end = t; if (w >= end) continue; w += 1e-3f;
                    while (w < end)
                    {
                        float x = u + du * w, y = v + dv * w, z = t - w; int iu = (int)x, iv = (int)y; if (iu < 0 || iv < 0 || iu >= n || iv >= n) break; int h = top_[(iv >> 3) * b + (iu >> 3)];
                        if (z > h)
                        {   // open water over this field: straight on to its edge, or down to its highest voxel
                            float eu = (su > 0 ? ((iu >> 3) + 1) * 8 - x : x - (iu >> 3) * 8) * au, ev = (sv > 0 ? ((iv >> 3) + 1) * 8 - y : y - (iv >> 3) * 8) * av, e = eu < ev ? eu : ev; if (z - h < e) e = z - h; w += e + 1e-3f; continue;
                        }
                        // Column by column: most of them end below the ray, and their heights are small enough to stay close at hand.
                        float tu = (su > 0 ? iu + 1 - x : x - iu) * au, tv = (sv > 0 ? iv + 1 - y : y - iv) * av, go = 0; int bu = iu >> 3, bv = iv >> 3, col = iv * n + iu; bool done = false;
                        while (true)
                        {
                            float next = tu < tv ? tu : tv; int hc = tall_[col];
                            if (z - next < hc)
                            {
                                int from = (int)(z - go), to = (int)(z - next); if (from >= hc) from = hc - 1; if (to < 0) to = 0; int lo = start[col], i = start[col + 1] - 1;
                                if (i - lo > 12) { int a = lo, e = i; while (a < e) { int half = a + e + 1 >> 1; if (high[half] <= from) a = half; else e = half - 1; } i = a; } else while (i > lo && high[i] > from) i--;   // the highest voxel that is not above the ray
                                int k = high[i]; if (k <= from && k >= to) { float at_ = z - k - 1; if (at_ < go) at_ = go; w += at_; hit[at] = V[i]; near[at] = (gy - w * L) * (float)Rise + (t - w) * (float)Pitch; done = true; }
                                if (done || z - next <= 0) { done = true; break; }
                            }
                            go = next; if (tu < tv) { tu += au; iu += su; col += su; if (iu < 0 || iu >= n) { done = true; break; } if (iu >> 3 != bu) break; } else { tv += av; iv += sv; col += sv * n; if (iv < 0 || iv >= n) { done = true; break; } if (iv >> 3 != bv) break; }
                        }
                        if (done) break; w += go + 1e-3f;
                    }
                }
        }
    }
}
