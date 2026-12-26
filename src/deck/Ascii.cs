using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Vizor.Deck
{
    // Small moving pictures made of characters, for moments that really happen. Cut from ascii-magic-art (MIT) by scripts/bake_ascii.mjs.
    // folder: nothing here. sand: a limit is used up. smoke: a server is down. bars: no connection. done: the queue is empty.
    class Ascii
    {
        public const int CW = 6, CH = 11;
        public int Cols, Rows, Frames; char[] table; byte[] data;   // per frame: Cols * Rows characters, then as many brightnesses 1..15
        static Dictionary<string, Ascii> all;
        public static Ascii Get(string name)
        {
            if (all == null)
            {
                all = new Dictionary<string, Ascii>();
                try
                {
                    using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ascii.bin")) if (s != null) using (DeflateStream z = new DeflateStream(s, CompressionMode.Decompress)) using (MemoryStream m = new MemoryStream())
                    {
                        z.CopyTo(m); m.Position = 0; BinaryReader r = new BinaryReader(m); Func<string> str = () => Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
                        for (int n = r.ReadUInt16(); n > 0; n--) { string k = str(); Ascii a = new Ascii { Cols = r.ReadUInt16(), Rows = r.ReadUInt16(), Frames = r.ReadUInt16() }; a.table = str().ToCharArray(); a.data = r.ReadBytes(a.Cols * a.Rows * 2 * a.Frames); all[k] = a; }
                    }
                }
                catch (Exception e) { Log.Write("ascii: " + e.GetType().Name); }
            }
            Ascii x; return all.TryGetValue(name, out x) ? x : null;
        }
        public int Wide { get { return Cols * CW; } }
        public int High { get { return Rows * CH; } }

        static readonly Dictionary<string, Bitmap> kept = new Dictionary<string, Bitmap>(); static string skin = "";
        // Every glyph is drawn once per colour; a frame is then only copying.
        static void Glyph(Graphics g, char c, Color k, int x, int y)
        {
            // Blocks and shades are drawn as shapes, because fonts leave gaps between them.
            if (c == '\u2588') { He.Fill(g, k, x, y, CW, CH); return; } if (c == '\u2584') { He.Fill(g, k, x, y + CH / 2, CW, CH - CH / 2); return; } if (c == '\u2580') { He.Fill(g, k, x, y, CW, CH / 2 + 1); return; } if (c == '\u2590') { He.Fill(g, k, x + CW / 2, y, CW / 2, CH); return; } if (c == '\u258C') { He.Fill(g, k, x, y, CW / 2, CH); return; }
            if (c >= '\u2591' && c <= '\u2593') { He.Fill(g, He.A(k, 0.25 * (c - '\u2590')), x, y, CW, CH); return; }
            string key = c + "|" + k.ToArgb(); Bitmap b; if (skin != He.Key || kept.Count > 600) { foreach (Bitmap o in kept.Values) o.Dispose(); kept.Clear(); skin = He.Key; }
            if (!kept.TryGetValue(key, out b))
            {
                b = new Bitmap(CW + 4, CH + 4); using (Graphics n = Graphics.FromImage(b)) { Px.Prep(n); using (Pen p = new Pen(k, 1)) { n.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; if (c == '\u2571') n.DrawLine(p, 1, 1 + CH, 1 + CW, 1); else if (c == '\u2572') n.DrawLine(p, 1, 1, 1 + CW, 1 + CH); else { n.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None; Line(n, c, k); } } }
                kept[key] = b;
            }
            g.DrawImageUnscaled(b, x - 1, y - 1);
        }
        static void Line(Graphics g, char c, Color k)
        {
            int mx = 1 + CW / 2, my = 1 + CH / 2, r = 1 + CW, d = 1 + CH; Action h = () => He.Fill(g, k, 1, my, CW, 1), v = () => He.Fill(g, k, mx, 1, 1, CH);
            if (c == '\u2500') h(); else if (c == '\u2502') v(); else if (c == '\u2501') He.Fill(g, k, 1, my - 1, CW, 2);
            else if (c == '\u256D') { He.Fill(g, k, mx + 1, my, r - mx - 1, 1); He.Fill(g, k, mx, my + 1, 1, d - my - 1); } else if (c == '\u256E') { He.Fill(g, k, 1, my, mx - 1, 1); He.Fill(g, k, mx, my + 1, 1, d - my - 1); }
            else if (c == '\u2570') { He.Fill(g, k, mx + 1, my, r - mx - 1, 1); He.Fill(g, k, mx, 1, 1, my - 1); } else if (c == '\u256F') { He.Fill(g, k, 1, my, mx - 1, 1); He.Fill(g, k, mx, 1, 1, my - 1); }
            else if (c == '\u00B7') He.Fill(g, k, mx, my, 1, 1); else if (c == '\u2022' || c == '\u25CF') He.Fill(g, k, mx - 1, my - 1, 3, 3); else if (c == '\u25AA') He.Fill(g, k, mx - 1, my - 1, 3, 3);
            else if (c == '\u25AB') { He.Fill(g, k, mx - 1, my - 1, 3, 1); He.Fill(g, k, mx - 1, my + 1, 3, 1); He.Fill(g, k, mx - 1, my, 1, 1); He.Fill(g, k, mx + 1, my, 1, 1); } else if (c == '\u25C6') { He.Fill(g, k, mx, my - 2, 1, 5); He.Fill(g, k, mx - 1, my - 1, 3, 3); He.Fill(g, k, mx - 2, my, 5, 1); }
            else if (c == '\u2261') for (int i = -3; i <= 3; i += 3) He.Fill(g, k, 1, my + i, CW, 1); else He.Text(g, c.ToString(), He.Small, k, 1, -1);
        }
        public void Draw(Graphics g, int x, int y, int frame, Color hue)
        {
            if (Frames == 0) return; int n = Cols * Rows, at = ((frame % Frames + Frames) % Frames) * n * 2; Skin t = He.T; Color[] ramp = new Color[16]; for (int i = 0; i < 16; i++) ramp[i] = i < 9 ? He.Mix(t.Border, hue, i / 8.0) : He.Mix(hue, t.Fg, (i - 8) / 9.0);
            for (int i = 0; i < n; i++) { char c = table[data[at + i]]; if (c != ' ') Glyph(g, c, ramp[data[at + n + i]], x + i % Cols * CW, y + i / Cols * CH); }
        }
        // The frame for a time, about ten a second; still when motion is off.
        public int At(double ms) { return PixelForm.Motion ? (int)(ms / 100 % Frames) : 0; }
        // The hourglass shows how much of the waiting is over: 59 steps of four frames, in which one grain falls.
        public static int Sand(double part, double ms) { return (int)(He.Clamp(part) * 58) * 4 + (PixelForm.Motion ? (int)(ms / 180 % 4) : 0); }

        public static void Tests(Action<string, bool> Is)
        {
            string[] names = { "folder", "sand", "smoke", "bars", "done" }; Is("ascii: all five pictures are in the exe", names.All(k => Get(k) != null && Get(k).data.Length == Get(k).Cols * Get(k).Rows * 2 * Get(k).Frames));
            Is("ascii: no invented words", names.All(k => !Get(k).table.Any(c => c >= '0' && c <= '9' || c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'w')));
            Is("ascii: the sand follows the real time left", Get("sand") != null && Sand(0, 0) == 0 && Sand(1, 0) == 232 && Sand(2, 540) < Get("sand").Frames && Sand(0.5, 0) == 116);
        }
    }
}
