using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;

namespace Vizor.Deck
{
    // A session that ended while you were away.
    class Letter { public Sess S; public string Sid = "", Title = "", Text = ""; public DateTime At; public bool Bad; }

    // What comes and goes around Inky: a young one for every subagent, a bottle for every letter, and the name of what failed, written in ink.
    class Guests
    {
        public const int First = 40, Most = 12, Bottle = 60, Bottles = 8, Word = 70; const double Low = 19;      // tags in the picture
        class Young { public string Id; public Sess S; public Moon M; public int Seat; public double X, Y, Z = Low, Face, Age, Gone = -1, Way; public string Tool = ""; }
        readonly List<Young> crew = new List<Young>(); readonly Dictionary<Letter, double> came = new Dictionary<Letter, double>(); double time, written = 99; string word = "", bits = ""; readonly List<PointF> dots = new List<PointF>(); DateTime wrote = DateTime.MinValue;
        public int Count { get { return crew.Count(c => c.Gone < 0); } }
        public bool Writes { get { return word != "" && written < 11; } }
        public Sess Of(int tag) { int i = tag - First; return i >= 0 && i < crew.Count ? crew[i].S : null; }

        // Where a tool is used: files at the dome, commands and edits at the console, the web and searches at the landing pad.
        static PointF Place(string tool) { string t = (tool ?? "").ToLowerInvariant(); return t == "" ? PointF.Empty : t.Contains("read") || t.Contains("skill") || t.Contains("session") ? new PointF(395, 397) : t.Contains("web") || t.Contains("search") || t.Contains("browser") ? new PointF(482, 396) : new PointF(459, 426); }
        static double Wave(double v) { return Math.Sin(v); }

        public void Step(double dt, Inky l, double ix, double iy)
        {
            bool go = Lounge.Moves; time += dt; written += dt; foreach (Sess s in l.Arm.Where(s => s != null)) foreach (Moon m in s.Moons.Where(m => !m.Over)) { if (crew.Count(c => c.Gone < 0) >= Most) break; if (crew.Any(c => c.Id == m.Id && c.S == s)) continue; int seat = Enumerable.Range(0, Most * 2).First(n => !crew.Any(c => c.Seat == n)); crew.Add(new Young { Id = m.Id, S = s, M = m, Seat = seat, X = ix, Y = iy, Age = go ? 0 : 9 }); }
            foreach (Young c in crew)
            {
                if (c.Gone < 0 && (c.M.Over || Array.IndexOf(l.Arm, c.S) < 0)) c.Gone = 0; if (c.Gone >= 0) c.Gone += dt; c.Age += dt; string tool = c.Gone < 0 ? c.M.Tool ?? "" : ""; if (tool != c.Tool) c.Tool = tool;
                double a = c.Seat * 2.399 + 0.4, r = 40 + c.Seat % 3 * 9; PointF home = new PointF((float)(ix + Math.Cos(a) * r), (float)(iy + Math.Sin(a) * r)), at = Place(tool), aim = home;
                // To the place and back again, as long as it has a tool in hand.
                if (c.Gone >= 0) aim = new PointF((float)ix, (float)iy); else if (go && !at.IsEmpty) { c.Way = (c.Way + dt / (7 + c.Seat % 4)) % 1; if (c.Way < 0.55) aim = new PointF((float)(at.X + Math.Cos(a) * 15), (float)(at.Y + Math.Sin(a) * 15)); } else c.Way = 0;
                double x = aim.X - 439.5, y = aim.Y - 439.5, d = Math.Sqrt(x * x + y * y); if (d > 92) aim = new PointF((float)(439.5 + x / d * 92), (float)(439.5 + y / d * 92)); if (!go) { c.X = home.X; c.Y = home.Y; c.Face = a; continue; }
                double dx = aim.X - c.X, dy = aim.Y - c.Y, far = Math.Sqrt(dx * dx + dy * dy), v = Math.Min(far, 40 * dt); if (far > 0.5) { c.X += dx / far * v; c.Y += dy / far * v; c.Face += Math.Max(-5 * dt, Math.Min(5 * dt, Math.IEEERemainder(Math.Atan2(dy, dx) - c.Face, 2 * Math.PI))); }
            }
            crew.RemoveAll(c => c.Gone > (go ? 2.4 : 0)); foreach (Letter m in l.Mail) if (!came.ContainsKey(m)) came[m] = time; foreach (Letter m in came.Keys.Where(m => !l.Mail.Contains(m)).ToList()) came.Remove(m);
            if (l.Blot != "" && l.BlotAt != wrote) { wrote = l.BlotAt; word = Shorten(l.Blot); written = go ? 0 : 3; Spell(); }
        }
        // The end of a test's name tells it apart.
        public static string Shorten(string s) { s = (s ?? "").Trim(); int i = Math.Max(s.LastIndexOf("::", StringComparison.Ordinal) + 1, Math.Max(s.LastIndexOf('/'), s.LastIndexOf('\\'))); if (i > 0 && i < s.Length - 1) s = s.Substring(i + 1); return s.Length > 24 ? s.Substring(0, 23) + "." : s; }
        void Spell()
        {
            if (bits == word) return; bits = word; dots.Clear(); if (word == "") return; int w = Math.Max(1, (int)He.Width(word, He.SmallB) + 4), h = 18; using (Bitmap b = new Bitmap(w, h)) { using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.Black); g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit; g.DrawString(word, He.SmallB, Brushes.White, 0, 1, StringFormat.GenericTypographic); } for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (b.GetPixel(x, y).R > 100) dots.Add(new PointF(x - w / 2f, h / 2f - y)); }
        }

        public void Paint(Stage q, Inky l, double ix, double iy, double iz, double size)
        {
            for (int i = 0; i < crew.Count && i < Most * 2 && i < Bottle - First; i++) Child(q, crew[i], First + i); int n = 0; foreach (Letter m in l.Mail.Take(Bottles)) { Float(q, m, n); n++; } if (Writes) Write(q, ix, iy, iz, size);
        }
        void Child(Stage q, Young c, int tag)
        {
            double k = 1.5 * Math.Min(1, c.Age / 0.7) * (c.Gone >= 0 && Lounge.Moves ? Math.Max(0, 1 - Math.Max(0, c.Gone - 1.2)) : 1); if (k < 0.1) return; double cf = Math.Cos(c.Face), sf = Math.Sin(c.Face), t = Lounge.Moves ? time * 5 + c.Seat * 1.7 : 0, hop = Math.Abs(Wave(t)) * 1.6; Stage.Coat skin = new Stage.Coat { Mat = Mat.Coral2, Tag = tag, Extra = 0.3 }, eye = new Stage.Coat { Mat = c.S.Status == "waiting" ? Mat.Alert : Mat.White, Tag = tag, Extra = 1.2 };
            Action<double, double, double, double, Stage.Coat> put = (front, side, up, r, w) => q.Ball(c.X + (cf * front - sf * side) * k, c.Y + (sf * front + cf * side) * k, c.Z + (up + hop) * k, r * k, w);
            for (int a = 0; a < 6; a++) { double an = a * Math.PI / 3 + 0.5, sway = 0.25 * Wave(t + a * 2); for (int j = 1; j < 6; j++) put(Math.Cos(an + sway * j / 5) * (2.5 + j * 1.5), Math.Sin(an + sway * j / 5) * (2.5 + j * 1.5), 5.2 - j * 0.9 - hop, 2.1 - j * 0.22, skin); } put(0, 0, 8, 4.8, skin); put(-0.8, 0, 12, 5.2, skin); put(-3.2, 0, 16, 3.8, skin); put(-5.6, 0, 18.6, 2.2, skin); for (int e = -2; e <= 2; e++) put(4.6 - Math.Abs(e) * 0.7, e * 1.5, 11, 1.1, eye);
            if (c.Way < 0.55 || c.Tool == "") return; string s = c.Tool.ToLowerInvariant();   // on the way back it carries what the tool gave
            if (s.Contains("read") || s.Contains("web") || s.Contains("session") || s.Contains("skill")) { Stage.Coat p = new Stage.Coat { Mat = Mat.Rim, Tag = tag, Extra = 0.8 }; for (int u = -1; u <= 1; u++) for (int v = 0; v < 4; v++) put(8, u * 1.9, 5 + v * 1.8, 1.2, p); } else if (s.Contains("search")) put(8.5, 0, 8, 2.6, new Stage.Coat { Mat = Mat.Lamp, Tag = tag, Extra = 1 }); else { Stage.Coat p = new Stage.Coat { Mat = Mat.Screen, Tag = tag, Extra = 0.9 }; for (int u = -2; u <= 2; u++) for (int v = 0; v < 3; v++) put(8, u * 1.7, 6 + v * 1.7, 1.1, p); }
        }
        // Bottles drift in from the open sea and wait in front of the station.
        void Float(Stage q, Letter m, int n)
        {
            double a = 0.96 + (n % 2 == 0 ? 1 : -1) * ((n + 1) / 2) * 0.27, u = 1; double at; if (Lounge.Moves && came.TryGetValue(m, out at)) u = He.Quart((time - at) / 5); double r = 116 + (1 - u) * 210, x = 439.5 + Math.Cos(a) * r, y = 439.5 + Math.Sin(a) * r, t = Lounge.Moves ? time * 0.9 + n * 1.3 : 0, z = 40 + 3 * Wave(t), lean = 0.55 + 0.12 * Wave(t * 0.7), way = a + 1.4, cx = Math.Cos(way), cy = Math.Sin(way); int tag = Bottle + n;
            Stage.Coat glass = new Stage.Coat { Mat = Mat.Glass, Tag = tag, Extra = 0.25 }, paper = new Stage.Coat { Mat = m.Bad ? Mat.Alert : Mat.Rim, Tag = tag, Extra = 1.1 }, cork = new Stage.Coat { Mat = Mat.Wood, Tag = tag, Extra = 0.6 }, ring = new Stage.Coat { Mat = Mat.Lamp, Tag = tag, Extra = 1 };
            Action<double, double, Stage.Coat> put = (d, rad, w) => q.Ball(x + cx * d * Math.Cos(lean), y + cy * d * Math.Cos(lean), z + d * Math.Sin(lean), rad, w); for (int i = -8; i <= 6; i++) { double d = i * 1.2; put(d, i < -5 ? 5 : 5.4, i > -6 && i < 4 && (i & 1) == 0 ? paper : glass); } for (int i = 0; i < 6; i++) put(8.4 + i * 1.3, i < 2 ? 3.6 - i * 0.6 : 2.2, glass); put(16.4, 2.5, ring); put(18.4, 2.1, cork); put(19.8, 2.1, cork);
        }
        const double Front = 260;
        // The ink rises from him, stands as the word, and thins away.
        void Write(Stage q, double ix, double iy, double iz, double size)
        {
            double c = Math.Cos(q.Turn), s = Math.Sin(q.Turn), d = 1.75, top = iz + 74 * size + 34; Stage.Coat ink = new Stage.Coat { Mat = Mat.Alert, Tag = Word, Extra = 1.2 }; for (int i = 0; i < dots.Count; i++)
            {
                PointF p = dots[i]; double late = (i * 37 % 100) / 100.0 * 0.7, u = !Lounge.Moves ? 1 : He.Clamp((written - 0.2 - late) / 1.0), off = !Lounge.Moves ? 0 : He.Clamp((written - 9 - late) / 1.2); if (u <= 0 || off >= 1) continue; u = 1 - (1 - u) * (1 - u) * (1 - u); double a = i * 2.399, curl = (1 - u) * 16 + off * 22, x = p.X * d * u + Math.Cos(a) * curl, up = (top - iz - 20) * u + 20 + p.Y * d / q.Rise * u + Math.Sin(a) * curl + off * 14;
                q.Ball(ix + c * x + s * q.Rise * Front, iy - s * x + c * q.Rise * Front, iz + up + q.Flat * Front, 1.05 * (1 - off), ink);   // the same place in the picture, but before everything else
            }
        }
    }
}
