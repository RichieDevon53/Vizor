using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Vizor.Deck
{
    // One thing on a board. Kinds: pen, line, arrow, box, oval, diamond, note, text, image. Points are never changed in place, so copies may share them.
    class Item
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 16), Kind = "box", Text = "", From = "", To = "", Group = "", Pic = "", Chore = "";
        public double X, Y, W, H, Size = 20, Born = -9; public PointF[] Pts; public int Ink, Fill, Thick = 2; public bool Mono, Inky;
        public Item Copy() { return (Item)MemberwiseClone(); }
        public Item Twin() { Item i = Copy(); i.Id = Guid.NewGuid().ToString("N").Substring(0, 16); return i; }
        public bool Shape { get { return Kind == "box" || Kind == "oval" || Kind == "diamond" || Kind == "note"; } }
        public bool Linear { get { return Kind == "line" || Kind == "arrow"; } }
        public bool Drawn { get { return Pts != null; } }
        public RectangleF Box { get { return new RectangleF((float)X, (float)Y, (float)W, (float)H); } }
        public PointF Mid { get { return new PointF((float)(X + W / 2), (float)(Y + H / 2)); } }
        public Item Fit() { if (Pts != null && Pts.Length > 0) { X = Pts.Min(p => p.X); Y = Pts.Min(p => p.Y); W = Pts.Max(p => p.X) - X; H = Pts.Max(p => p.Y) - Y; } return this; }
        public void Move(double dx, double dy) { X += dx; Y += dy; if (Pts != null) Pts = Pts.Select(p => new PointF((float)(p.X + dx), (float)(p.Y + dy))).ToArray(); }
        // From one frame into another: resizing, and strokes that come from a model.
        public void Into(RectangleF a, RectangleF b)
        {
            double sx = a.Width < 0.01 ? 1 : b.Width / a.Width, sy = a.Height < 0.01 ? 1 : b.Height / a.Height; if (Pts != null) { Pts = Pts.Select(p => new PointF((float)(b.X + (p.X - a.X) * sx), (float)(b.Y + (p.Y - a.Y) * sy))).ToArray(); Fit(); return; }
            X = b.X + (X - a.X) * sx; Y = b.Y + (Y - a.Y) * sy; if (Kind == "text") { Size = Math.Max(6, Math.Min(400, Size * sy)); Board.Measure(this); } else { W = Math.Max(8, W * sx); H = Math.Max(8, H * sy); }
        }
    }

    // A drawing: its things from back to front, the steps back, and its file. The file is Excalidraw's own format, so both programs can open it.
    class Board
    {
        public List<Item> Items = new List<Item>(); public readonly Dictionary<string, byte[]> Pics = new Dictionary<string, byte[]>(); public int Version, Left;   // Left: things of a file that cannot be shown here
        readonly List<List<Item>> back = new List<List<Item>>(), ahead = new List<List<Item>>(); const int Steps = 120, Most = 20000;
        static List<Item> Clone(List<Item> l) { return l.Select(i => i.Copy()).ToList(); }
        public bool CanUndo { get { return back.Count > 0; } } public bool CanRedo { get { return ahead.Count > 0; } }
        // Before a change.
        public void Mark() { back.Add(Clone(Items)); if (back.Count > Steps) back.RemoveAt(0); ahead.Clear(); Version++; }
        public void Unmark() { if (back.Count > 0) back.RemoveAt(back.Count - 1); }   // nothing was changed after all
        public bool Undo() { return Swap(back, ahead); } public bool Redo() { return Swap(ahead, back); }
        bool Swap(List<List<Item>> a, List<List<Item>> b) { if (a.Count == 0) return false; b.Add(Items); Items = a[a.Count - 1]; a.RemoveAt(a.Count - 1); Version++; return true; }
        public Item Find(string id) { return id == "" ? null : Items.FirstOrDefault(i => i.Id == id); }
        public void Remove(HashSet<string> ids)
        {
            Dictionary<Item, PointF[]> loose = Items.Where(a => a.Linear && !ids.Contains(a.Id) && (ids.Contains(a.From) || ids.Contains(a.To))).ToDictionary(a => a, a => Ends(a));   // read while the box is still there
            Items.RemoveAll(i => ids.Contains(i.Id)); foreach (KeyValuePair<Item, PointF[]> k in loose) { Item a = k.Key; if (ids.Contains(a.From)) a.From = ""; if (ids.Contains(a.To)) a.To = ""; a.Pts = k.Value; a.Fit(); } Version++;
        }
        public static RectangleF Around(IEnumerable<RectangleF> l) { RectangleF r = RectangleF.Empty; bool any = false; foreach (RectangleF b in l) { r = any ? RectangleF.Union(r, b) : b; any = true; } return r; }
        public RectangleF Bounds(Item i) { if (i.Linear && (i.From != "" || i.To != "")) { PointF[] e = Ends(i); return RectangleF.FromLTRB(e.Min(p => p.X), e.Min(p => p.Y), e.Max(p => p.X), e.Max(p => p.Y)); } return i.Box; }

        /* ---- arrows hold on to what they point at ---- */
        // Where a line from the middle of a shape leaves it.
        public static PointF Edge(Item s, PointF to, double gap)
        {
            PointF m = s.Mid; double dx = to.X - m.X, dy = to.Y - m.Y, d = Math.Sqrt(dx * dx + dy * dy); if (d < 0.01) return m; double hw = Math.Max(1, s.W / 2), hh = Math.Max(1, s.H / 2), ax = Math.Abs(dx), ay = Math.Abs(dy), t = s.Kind == "oval" ? 1 / Math.Sqrt(dx * dx / hw / hw + dy * dy / hh / hh) : s.Kind == "diamond" ? 1 / (ax / hw + ay / hh) : Math.Min(ax < 0.01 ? 1e9 : hw / ax, ay < 0.01 ? 1e9 : hh / ay); t = Math.Min(1, t + gap / d); return new PointF((float)(m.X + dx * t), (float)(m.Y + dy * t));
        }
        public PointF[] Ends(Item a)
        {
            Item f = Find(a.From), t = Find(a.To); if (f == null && t == null) return a.Pts; PointF p = a.Pts[0], q = a.Pts[a.Pts.Length - 1], pm = f == null ? p : f.Mid, qm = t == null ? q : t.Mid; double ox = 0, oy = 0;
            if (f != null && t != null && Items.Any(o => o.Linear && o.From == a.To && o.To == a.From)) { double dx = qm.X - pm.X, dy = qm.Y - pm.Y, d = Math.Max(1, Math.Sqrt(dx * dx + dy * dy)); ox = -dy / d * 9; oy = dx / d * 9; }   // there and back: side by side
            RectangleF fb = f == null ? RectangleF.Empty : f.Box, tb = t == null ? RectangleF.Empty : t.Box; Way w; if (ways.TryGetValue(a.Id, out w) && w.Version == Version && w.F == fb && w.T == tb && w.P == p && w.Q == q && w.Ox == ox && w.Oy == oy) return w.Pts;
            w = new Way { Version = Version, F = fb, T = tb, P = p, Q = q, Ox = ox, Oy = oy }; w.Pts = Bend(f, t, p, q, pm, qm, ox, oy); if (ways.Count > 4000) ways.Clear(); ways[a.Id] = w; return w.Pts;
        }
        class Way { public int Version; public RectangleF F, T; public PointF P, Q; public double Ox, Oy; public PointF[] Pts; } readonly Dictionary<string, Way> ways = new Dictionary<string, Way>();
        // Straight when nothing is in between, else the flattest bow that touches no other shape.
        PointF[] Bend(Item f, Item t, PointF p, PointF q, PointF pm, PointF qm, double ox, double oy)
        {
            Func<PointF, PointF, PointF[]> line = (a, b) => new[] { new PointF((float)(a.X + ox), (float)(a.Y + oy)), new PointF((float)(b.X + ox), (float)(b.Y + oy)) }; PointF[] straight = line(f == null ? p : Edge(f, qm, 5), t == null ? q : Edge(t, pm, 5)); double dx = qm.X - pm.X, dy = qm.Y - pm.Y, d = Math.Sqrt(dx * dx + dy * dy); if (d < 30) return straight;
            float far = (float)Math.Min(700, 120 + d * 0.7); RectangleF near = RectangleF.FromLTRB(Math.Min(pm.X, qm.X) - far, Math.Min(pm.Y, qm.Y) - far, Math.Max(pm.X, qm.X) + far, Math.Max(pm.Y, qm.Y) + far); List<RectangleF> walls = Items.Where(i => i != f && i != t && (i.Shape || i.Kind == "text" || i.Kind == "image") && i.Box.IntersectsWith(near) && !(f != null && i.Box.Contains(f.Box)) && !(t != null && i.Box.Contains(t.Box))).Select(i => RectangleF.Inflate(i.Box, 8, 8)).ToList(); if (!Blocked(straight, walls)) return straight;
            for (double h = 40; h <= far * 1.6; h += 24) foreach (int side in new[] { 1, -1 })
            {
                PointF c = new PointF((float)((pm.X + qm.X) / 2 - dy / d * h * side), (float)((pm.Y + qm.Y) / 2 + dx / d * h * side)), a = f == null ? p : Edge(f, c, 5), b = t == null ? q : Edge(t, c, 5); PointF[] l = new PointF[25]; for (int i = 0; i < l.Length; i++) { float u = i / 24f, v = 1 - u; l[i] = new PointF(v * v * a.X + 2 * u * v * c.X + u * u * b.X, v * v * a.Y + 2 * u * v * c.Y + u * u * b.Y); } if (!Blocked(l, walls)) return l;
            }
            return straight;
        }
        static bool Blocked(PointF[] l, List<RectangleF> walls) { foreach (RectangleF r in walls) for (int i = 1; i < l.Length; i++) if (Cuts(l[i - 1], l[i], r)) return true; return false; }
        static bool Cuts(PointF a, PointF b, RectangleF r) { double t0 = 0, t1 = 1, dx = b.X - a.X, dy = b.Y - a.Y; foreach (double[] e in new[] { new[] { -dx, a.X - r.Left }, new[] { dx, r.Right - a.X }, new[] { -dy, a.Y - r.Top }, new[] { dy, r.Bottom - a.Y } }) { if (Math.Abs(e[0]) < 1e-9) { if (e[1] < 0) return false; continue; } double t = e[1] / e[0]; if (e[0] < 0) t0 = Math.Max(t0, t); else t1 = Math.Min(t1, t); if (t0 > t1) return false; } return true; }
        // Half way along a line, where its words stand.
        public static PointF Half(PointF[] l) { double all = 0; for (int i = 1; i < l.Length; i++) all += Dist(l[i - 1], l[i]); all /= 2; for (int i = 1; i < l.Length; i++) { double d = Dist(l[i - 1], l[i]); if (d >= all && d > 0) { float f = (float)(all / d); return new PointF(l[i - 1].X + (l[i].X - l[i - 1].X) * f, l[i - 1].Y + (l[i].Y - l[i - 1].Y) * f); } all -= d; } return l[0]; }
        static double Far(PointF p, PointF a, PointF b) { double dx = b.X - a.X, dy = b.Y - a.Y, l = dx * dx + dy * dy, t = l < 0.0001 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l)), x = a.X + dx * t - p.X, y = a.Y + dy * t - p.Y; return Math.Sqrt(x * x + y * y); }
        public bool Touches(Item i, PointF p, double near)
        {
            if (i.Drawn) { PointF[] e = i.Linear ? Ends(i) : i.Pts; RectangleF b = Bounds(i); b.Inflate((float)near + 6, (float)near + 6); if (!b.Contains(p)) return false; if (e.Length == 1) return Far(p, e[0], e[0]) <= near + i.Thick; for (int k = 1; k < e.Length; k++) if (Far(p, e[k - 1], e[k]) <= near + i.Thick) return true; return false; }
            RectangleF r = i.Box; r.Inflate((float)near, (float)near); if (!r.Contains(p)) return false; if (i.Kind == "text" || i.Kind == "image" || i.Kind == "note" || i.Fill > 0 || i.Text != "") return true; r = i.Box; r.Inflate(-(float)(near + 5), -(float)(near + 5)); return r.Width <= 0 || r.Height <= 0 || !r.Contains(p) || i.Kind != "box" && Math.Abs(Rim(i, p)) < 0.35;   // an empty frame is taken by its line
        }
        static double Rim(Item i, PointF p) { double x = Math.Abs(p.X - i.Mid.X) / Math.Max(1, i.W / 2), y = Math.Abs(p.Y - i.Mid.Y) / Math.Max(1, i.H / 2); return i.Kind == "oval" ? Math.Sqrt(x * x + y * y) - 1 : i.Kind == "diamond" ? x + y - 1 : Math.Max(x, y) - 1; }
        public Item Hit(PointF p, double near) { for (int i = Items.Count - 1; i >= 0; i--) if (Touches(Items[i], p, near)) return Items[i]; return null; }
        // The shape an arrow would hold on to here.
        public Item Hold(PointF p, double near) { for (int i = Items.Count - 1; i >= 0; i--) if (Items[i].Shape) { RectangleF r = Items[i].Box; r.Inflate((float)near, (float)near); if (r.Contains(p)) return Items[i]; } return null; }

        /* ---- words ---- */
        public static readonly StringFormat Flat = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormat.GenericTypographic.FormatFlags | StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap };
        static readonly Bitmap one = new Bitmap(1, 1); static readonly Graphics ruler = Ruler(); static Graphics Ruler() { Graphics g = Graphics.FromImage(one); g.TextRenderingHint = TextRenderingHint.AntiAlias; return g; }
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        public static Font Face(bool mono, double px) { px = Math.Max(1, Math.Min(900, Math.Round(px * 4) / 4)); string k = mono + "|" + px; Font f; if (!fonts.TryGetValue(k, out f)) { if (fonts.Count > 160) fonts.Clear(); fonts[k] = f = new Font((mono ? He.Mono : He.Name).FontFamily, (float)px, (mono ? He.Mono : He.Name).Style, GraphicsUnit.Pixel); } return f; }
        public static float Wide(string s, bool mono, double size) { return s == "" ? 0 : ruler.MeasureString(s, Face(mono, 40), PointF.Empty, Flat).Width * (float)(size / 40); }
        public const double Lead = 1.28;
        // The lines of a text as start and length, so that the caret knows where it is.
        public static List<Point> Lines(string t, bool mono, double size, double room)
        {
            List<Point> l = new List<Point>(); int at = 0; foreach (string para in t.Split('\n'))
            {
                int from = 0; while (true)
                {
                    int n = para.Length - from; if (n > 0 && Wide(para.Substring(from), mono, size) > room) { int lo = 1, hi = n; while (lo < hi) { int m = (lo + hi + 1) / 2; if (Wide(para.Substring(from, m), mono, size) <= room) lo = m; else hi = m - 1; } n = lo; int sp = para.LastIndexOf(' ', from + n - 1, n); if (from + n < para.Length && para[from + n] != ' ' && sp > from) n = sp - from + 1; else while (from + n < para.Length && para[from + n] == ' ') n++; }
                    l.Add(new Point(at + from, n)); from += n; if (from >= para.Length) break;
                }
                at += para.Length + 1;
            }
            return l;
        }
        public static double Room(Item i) { return i.Kind == "text" ? 1e7 : Math.Max(20, i.Kind == "diamond" ? i.W * 0.62 : i.Kind == "oval" ? i.W * 0.76 : i.W - 20); }
        public static void Measure(Item i) { if (i.Kind != "text") return; List<Point> l = Lines(i.Text, i.Mono, i.Size, 1e7); i.W = Math.Max(8, l.Max(p => Wide(i.Text.Substring(p.X, p.Y), i.Mono, i.Size))); i.H = l.Count * i.Size * Lead; }
        // A shape grows with its words, it never cuts them off.
        public static void Grow(Item i) { if (i.Kind == "text") { Measure(i); return; } if (!i.Shape || i.Text == "") return; double k = i.Kind == "diamond" ? 1.9 : i.Kind == "oval" ? 1.4 : 1, need = (Lines(i.Text, i.Mono, i.Size, Room(i)).Count * i.Size * Lead + 16) * k; if (need > i.H) i.H = need; }

        /* ---- a rough stroke becomes what was meant ---- */
        public static Item Tidy(Item pen)
        {
            PointF[] p = Calm(pen.Pts); if (p == null || p.Length < 5) return null; double len = 0; for (int i = 1; i < p.Length; i++) len += Dist(p[i - 1], p[i]); double gap = Dist(p[0], p[p.Length - 1]); Item b = pen.Copy().Fit(); if (len < 24) return null;
            if (gap / len > 0.94) { PointF a = p[0], z = p[p.Length - 1]; double an = Math.Atan2(z.Y - a.Y, z.X - a.X), snap = Math.Round(an / (Math.PI / 4)) * Math.PI / 4; if (Math.Abs(an - snap) < 0.12) z = new PointF((float)(a.X + Math.Cos(snap) * gap), (float)(a.Y + Math.Sin(snap) * gap)); b.Kind = "line"; b.Pts = new[] { a, z }; return b.Fit(); }
            if (gap > 0.2 * len || b.W < 14 || b.H < 14) return null; string best = ""; double least = 0.135; foreach (string k in new[] { "box", "oval", "diamond" }) { b.Kind = k; double off = 0, sum = 0; for (int i = 1; i < p.Length; i++) { double d = Dist(p[i - 1], p[i]); off += Math.Abs(Rim(b, p[i])) * d; sum += d; } off /= sum; if (off < least) { least = off; best = k; } }
            if (best == "") return null; b.Kind = best; b.Pts = null; if (Math.Abs(b.W - b.H) < 0.14 * Math.Max(b.W, b.H)) { double m = (b.W + b.H) / 2; b.X += (b.W - m) / 2; b.Y += (b.H - m) / 2; b.W = b.H = m; } return b;
        }
        // Without the trembling of the hand: only steps of some size count.
        static PointF[] Calm(PointF[] p)
        {
            if (p == null || p.Length < 5) return null; double step = Math.Max(3, Math.Max(p.Max(q => q.X) - p.Min(q => q.X), p.Max(q => q.Y) - p.Min(q => q.Y)) / 24); List<PointF> o = new List<PointF> { p[0] }; foreach (PointF q in p) if (Dist(q, o[o.Count - 1]) >= step) o.Add(q); if (o.Count > 1) o[o.Count - 1] = p[p.Length - 1]; return o.ToArray();
        }
        public static double Dist(PointF a, PointF b) { double x = a.X - b.X, y = a.Y - b.Y; return Math.Sqrt(x * x + y * y); }

        /* ---- a diagram from words ---- */
        // "Register -> Pay -> Done", one or more lines. "?" at the end makes a decision, "(...)" a round one, ": words" after a box that follows a decision names the arrow to it.
        public static bool Reads(string t) { return Regex.IsMatch(t, @"(->|=>|→)"); }
        public static List<Item> Diagram(string text, out string error)
        {
            error = ""; List<Item> nodes = new List<Item>(), arrows = new List<Item>(); Dictionary<string, Item> byName = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in text.Replace("\r", "").Split('\n', ';'))
            {
                string line = Regex.Replace(raw, @"^\s*([-*•]|\d+[.)])\s+", "").Trim(); if (line == "" || line.StartsWith("```")) continue; string[] part = Regex.Split(line, @"\s*(?:-+>|=+>|→)\s*").Where(x => x.Trim() != "").ToArray(); Item was = null;
                for (int i = 0; i < part.Length; i++)
                {
                    string n = part[i].Trim(), kind = "box", label = ""; if (was != null && was.Kind == "diamond") { Match m = Regex.Match(n, @"^(.+?):\s+(.+)$"); if (m.Success) { n = m.Groups[1].Value.Trim(); label = m.Groups[2].Value.Trim(); } } if (n.Length > 2 && n[0] == '(' && n[n.Length - 1] == ')') { kind = "oval"; n = n.Substring(1, n.Length - 2).Trim(); } else if (n.Length > 2 && (n[0] == '[' && n[n.Length - 1] == ']' || n[0] == '{' && n[n.Length - 1] == '}')) { kind = n[0] == '{' ? "diamond" : "box"; n = n.Substring(1, n.Length - 2).Trim(); } if (n.EndsWith("?")) kind = "diamond"; if (n.Length > 160) n = n.Substring(0, 157) + "..."; if (n == "") continue;
                    Item it; if (!byName.TryGetValue(n, out it)) { if (nodes.Count >= 60) { error = "A diagram holds 60 boxes at most."; return new List<Item>(); } it = new Item { Kind = kind, Text = n, Size = 17, Ink = kind == "diamond" ? 1 : 0, Fill = 1 }; byName[n] = it; nodes.Add(it); } else if (kind != "box") it.Kind = kind;
                    if (was != null && was != it && !arrows.Any(a => a.From == was.Id && a.To == it.Id)) arrows.Add(new Item { Kind = "arrow", From = was.Id, To = it.Id, Pts = new[] { PointF.Empty, new PointF(1, 1) }, Ink = 4, Size = 14, Text = label }); was = it;
                }
            }
            if (nodes.Count == 0) { error = "There is nothing to draw yet."; return nodes; } Arrange(nodes, arrows); nodes.AddRange(arrows); foreach (Item a in arrows) { a.Pts = new[] { byId(nodes, a.From).Mid, byId(nodes, a.To).Mid }; a.Fit(); } return nodes;
        }
        static Item byId(List<Item> l, string id) { return l.First(i => i.Id == id); }
        // In columns from left to right by how far each box is from a beginning, with few crossings.
        public static void Arrange(List<Item> nodes, List<Item> arrows)
        {
            Dictionary<string, int> rank = nodes.ToDictionary(n => n.Id, n => 0), state = nodes.ToDictionary(n => n.Id, n => 0); HashSet<Item> loop = new HashSet<Item>(); Action<string> go = null; go = id => { state[id] = 1; foreach (Item a in arrows.Where(a => a.From == id)) if (state[a.To] == 1) loop.Add(a); else if (state[a.To] == 0) go(a.To); state[id] = 2; }; foreach (Item n in nodes) if (state[n.Id] == 0) go(n.Id);
            for (int i = 0; i < nodes.Count; i++) { bool moved = false; foreach (Item a in arrows) if (!loop.Contains(a) && rank[a.To] < rank[a.From] + 1) { rank[a.To] = rank[a.From] + 1; moved = true; } if (!moved) break; }
            foreach (Item n in nodes) { double w = Math.Max(92, Math.Min(190, Wide(n.Text, false, n.Size) + 34)); n.W = n.Kind == "diamond" ? w * 1.35 : n.Kind == "oval" ? w * 1.15 : w; n.H = 46; Grow(n); if (n.Kind == "diamond") n.H = Math.Max(n.H, 74); }
            List<List<Item>> col = nodes.GroupBy(n => rank[n.Id]).OrderBy(g => g.Key).Select(g => g.ToList()).ToList(); Dictionary<string, double> y = new Dictionary<string, double>(); foreach (List<Item> c in col) Stack(c, y);
            for (int sweep = 0; sweep < 8; sweep++) { bool down = sweep % 2 == 0; foreach (List<Item> c in down ? col : Enumerable.Reverse(col)) { Dictionary<string, double> want = c.ToDictionary(n => n.Id, n => { List<double> l = arrows.Where(a => down ? a.To == n.Id : a.From == n.Id).Select(a => y[down ? a.From : a.To]).ToList(); return l.Count == 0 ? y[n.Id] : l.Average(); }); List<Item> s = c.OrderBy(n => want[n.Id]).ToList(); c.Clear(); c.AddRange(s); Stack(c, y, want); } }
            double x = 0; foreach (List<Item> c in col) { double w = c.Max(n => n.W); foreach (Item n in c) { n.X = x + (w - n.W) / 2; n.Y = y[n.Id] - n.H / 2; } double words = arrows.Where(a => a.Text != "" && c.Any(n => n.Id == a.From)).Select(a => (double)Wide(a.Text, false, a.Size)).DefaultIfEmpty(0).Max(); x += w + Math.Max(74, words + 44); }
        }
        // Each as near to where it wants to be as its neighbours allow.
        static void Stack(List<Item> c, Dictionary<string, double> y, Dictionary<string, double> want = null)
        {
            const double Gap = 34; double at = 0; if (want == null) { foreach (Item n in c) { y[n.Id] = at + n.H / 2; at += n.H + Gap; } foreach (Item n in c) y[n.Id] -= (at - Gap) / 2; return; }
            double low = -1e9; foreach (Item n in c) { double v = Math.Max(want[n.Id], low + n.H / 2); y[n.Id] = v; low = v + n.H / 2 + Gap; } double shift = c.Average(n => want[n.Id] - y[n.Id]); foreach (Item n in c) y[n.Id] += shift;
        }

        /* ---- a diagram as work: each box after everything that points at it ---- */
        public List<Item> Order(IEnumerable<Item> of, out string error)
        {
            error = ""; List<Item> l = of.Where(i => i.Shape && i.Text.Trim() != "").ToList(), done = new List<Item>(); if (l.Count == 0) { error = "Draw boxes with a task in each."; return done; } HashSet<string> ids = new HashSet<string>(l.Select(i => i.Id)); List<Item> a = Items.Where(i => i.Kind == "arrow" && ids.Contains(i.From) && ids.Contains(i.To)).ToList();
            if (a.Count > 0) { l = l.Where(i => a.Any(k => k.From == i.Id || k.To == i.Id)).ToList(); } l = l.OrderBy(i => i.X).ThenBy(i => i.Y).ToList();
            while (l.Count > 0) { Item n = l.FirstOrDefault(i => !a.Any(k => k.To == i.Id && l.Any(o => o.Id == k.From))); if (n == null) { error = "The arrows go in a circle, so nothing can start."; return new List<Item>(); } done.Add(n); l.Remove(n); }
            if (done.Any(i => i.Kind == "diamond")) { error = "A decision cannot be queued. Select only the boxes to run."; return new List<Item>(); } if (done.Count > Queue.Max) { error = "The queue holds " + Queue.Max + " tasks at most. Select fewer boxes."; return new List<Item>(); } return done;
        }
        static string One(string t) { return Regex.Replace(t, @"\s+", " ").Trim(); }
        // What is on the board, in words, for an agent that also gets the picture.
        public string Describe(List<Item> of)
        {
            StringBuilder b = new StringBuilder(); HashSet<string> ids = new HashSet<string>(of.Select(i => i.Id)); foreach (Item i in of.Where(i => !i.Linear && i.Text.Trim() != "")) b.Append("- ").Append(i.Kind == "text" ? "text" : i.Kind == "note" ? "note" : i.Kind).Append(" \"").Append(One(i.Text)).Append("\"\n");
            foreach (Item a in of.Where(i => i.Linear)) { Item f = Find(a.From), t = Find(a.To); if (f != null && t != null && f.Text != "" && t.Text != "") b.Append("- arrow from \"").Append(One(f.Text)).Append("\" to \"").Append(One(t.Text)).Append("\"").Append(a.Text != "" ? ", named \"" + One(a.Text) + "\"" : "").Append('\n'); }
            return b.Length > 6000 ? b.ToString(0, 6000) + "...\n" : b.ToString();
        }

        /* ---- strokes from a model: only numbers are taken, and only sane ones ---- */
        public static List<PointF[]> Strokes(string answer)
        {
            List<PointF[]> l = new List<PointF[]>(); int a = answer.IndexOf('{'), z = answer.LastIndexOf('}'); if (a < 0 || z <= a) return l; object root; try { root = J.Obj(answer.Substring(a, z - a + 1)); } catch { return l; }
            foreach (object s in J.List(J.Get(root, "strokes")).Take(90)) { List<PointF> p = new List<PointF>(); foreach (object q in J.List(s).Take(200)) { List<object> xy = J.List(q); double x, y; if (xy.Count == 2 && Num(xy[0], out x) && Num(xy[1], out y)) p.Add(new PointF((float)Math.Max(-200, Math.Min(1200, x)), (float)Math.Max(-200, Math.Min(900, y)))); } if (p.Count > 1) l.Add(Smooth(p)); } return l;
        }
        static bool Num(object o, out double v) { v = 0; if (!(o is int || o is long || o is decimal || o is double)) return false; v = Convert.ToDouble(o); return !double.IsNaN(v) && !double.IsInfinity(v); }
        // Few points become a flowing line, but a sharp corner stays one.
        public static PointF[] Smooth(List<PointF> p)
        {
            if (p.Count < 3) return p.ToArray(); bool ring = Dist(p[0], p[p.Count - 1]) < 2; int n = p.Count; Func<int, PointF> at = i => ring ? p[((i % (n - 1)) + n - 1) % (n - 1)] : p[Math.Max(0, Math.Min(n - 1, i))]; Func<int, bool> sharp = i => { PointF a = at(i - 1), b = at(i), c = at(i + 1); double u = Math.Atan2(b.Y - a.Y, b.X - a.X), v = Math.Atan2(c.Y - b.Y, c.X - b.X); return Dist(a, b) > 0.1 && Dist(b, c) > 0.1 && Math.Abs(Math.IEEERemainder(v - u, 2 * Math.PI)) > 1.15; }; List<PointF> o = new List<PointF> { p[0] };
            for (int i = 0; i < n - 1; i++) { PointF b = at(i), c = at(i + 1), a = sharp(i) ? b : at(i - 1), d = sharp(i + 1) ? c : at(i + 2); int k = (int)Math.Max(1, Math.Min(14, Dist(b, c) / 7)); for (int j = 1; j <= k; j++) { float t = j / (float)k, t2 = t * t, t3 = t2 * t; o.Add(new PointF(0.5f * (2 * b.X + (c.X - a.X) * t + (2 * a.X - 5 * b.X + 4 * c.X - d.X) * t2 + (3 * b.X - a.X - 3 * c.X + d.X) * t3), 0.5f * (2 * b.Y + (c.Y - a.Y) * t + (2 * a.Y - 5 * b.Y + 4 * c.Y - d.Y) * t2 + (3 * b.Y - a.Y - 3 * c.Y + d.Y) * t3))); } } return o.ToArray();
        }

        /* ---- the file ---- */
        static readonly string[] hex = { "#1e1e1e", "#1971c2", "#e03131", "#2f9e44", "#868e96" }, wash = { "#e9ecef", "#a5d8ff", "#ffc9c9", "#b2f2bb", "#dee2e6" };
        static int Ink(string c) { Match m = Regex.Match(c ?? "", "^#([0-9a-fA-F]{6})"); if (!m.Success) return 0; int v = Convert.ToInt32(m.Groups[1].Value, 16), best = 0; double least = 1e9; if (v == 0xFFFFFF) return 0; for (int i = 0; i < hex.Length; i++) { int h = Convert.ToInt32(hex[i].Substring(1), 16); double d = Math.Pow((v >> 16) - (h >> 16), 2) + Math.Pow((v >> 8 & 255) - (h >> 8 & 255), 2) + Math.Pow((v & 255) - (h & 255), 2); if (d < least) { least = d; best = i; } } return best; }
        public string Save() { return Save(Items); }
        public string Save(List<Item> of)
        {
            List<object> all = new List<object>(); Dictionary<string, object> files = new Dictionary<string, object>(); long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds; int seed = 1;
            Func<string, string, double, double, double, double, Item, Dictionary<string, object>> make = (id, type, x, y, w, h, i) => new Dictionary<string, object> { { "id", id }, { "type", type }, { "x", x }, { "y", y }, { "width", w }, { "height", h }, { "angle", 0 }, { "strokeColor", hex[i.Ink] }, { "backgroundColor", i.Fill == 0 || type == "text" ? "transparent" : wash[i.Ink] }, { "fillStyle", i.Fill == 2 ? "hachure" : "solid" }, { "strokeWidth", i.Thick }, { "strokeStyle", "solid" }, { "roughness", 1 }, { "opacity", 100 }, { "groupIds", i.Group == "" ? new string[0] : new[] { i.Group } }, { "frameId", null }, { "roundness", null }, { "seed", seed++ }, { "version", 1 }, { "versionNonce", seed }, { "isDeleted", false }, { "boundElements", new object[0] }, { "updated", now }, { "link", null }, { "locked", false }, { "customData", new Dictionary<string, object> { { "vizor", new Dictionary<string, object> { { "kind", i.Kind }, { "chore", i.Chore }, { "inky", i.Inky }, { "size", i.Size } } } } } };
            Func<string, Item, string, double, double, double, double, Dictionary<string, object>> words = (id, i, box, x, y, w, h) => { Dictionary<string, object> t = make(id, "text", x, y, w, h, i); t["originalText"] = i.Text; t["text"] = box == null ? i.Text : string.Join("\n", Lines(i.Text, i.Mono, i.Size, i.Linear ? 1e7 : Room(i)).Select(k => i.Text.Substring(k.X, k.Y).TrimEnd()).ToArray()); t["fontSize"] = i.Size; t["fontFamily"] = i.Mono ? 3 : 2; t["textAlign"] = box == null ? "left" : "center"; t["verticalAlign"] = box == null ? "top" : "middle"; t["containerId"] = box; t["lineHeight"] = Lead; t["autoResize"] = true; return t; };
            foreach (Item i in of)
            {
                if (i.Kind == "text") { all.Add(words(i.Id, i, null, i.X, i.Y, i.W, i.H)); continue; } string type = i.Kind == "pen" ? "freedraw" : i.Kind == "oval" ? "ellipse" : i.Linear || i.Kind == "diamond" || i.Kind == "image" ? i.Kind : "rectangle"; RectangleF b = Bounds(i); Dictionary<string, object> e = make(i.Id, type, b.X, b.Y, b.Width, b.Height, i);
                if (i.Drawn) { PointF[] p = i.Linear ? Ends(i) : i.Pts; PointF o = p[0]; e["x"] = o.X; e["y"] = o.Y; e["points"] = p.Select(q => new[] { Math.Round(q.X - o.X, 2), Math.Round(q.Y - o.Y, 2) }).ToArray(); if (i.Kind == "pen") { e["pressures"] = new object[0]; e["simulatePressure"] = true; e["lastCommittedPoint"] = null; } else { e["startBinding"] = Bind(Find(i.From)); e["endBinding"] = Bind(Find(i.To)); e["startArrowhead"] = null; e["endArrowhead"] = i.Kind == "arrow" ? "arrow" : null; } }
                if (i.Kind == "image") { byte[] d; if (!Pics.TryGetValue(i.Pic, out d)) continue; e["fileId"] = i.Pic; e["status"] = "saved"; e["scale"] = new[] { 1, 1 }; string mime = d.Length > 1 && d[0] == 0xFF ? "image/jpeg" : "image/png"; files[i.Pic] = new Dictionary<string, object> { { "mimeType", mime }, { "id", i.Pic }, { "dataURL", "data:" + mime + ";base64," + Convert.ToBase64String(d) }, { "created", now } }; }
                List<object> bound = of.Where(a => a.Linear && (a.From == i.Id || a.To == i.Id)).Select(a => (object)new Dictionary<string, object> { { "id", a.Id }, { "type", "arrow" } }).ToList(); if (i.Text != "") { bound.Add(new Dictionary<string, object> { { "id", i.Id + "-t" }, { "type", "text" } }); } e["boundElements"] = bound; all.Add(e);
                if (i.Text != "") { List<Point> rows = Lines(i.Text, i.Mono, i.Size, i.Linear ? 1e7 : Room(i)); double h = rows.Count * i.Size * Lead, w = rows.Max(k => Wide(i.Text.Substring(k.X, k.Y).TrimEnd(), i.Mono, i.Size)); all.Add(words(i.Id + "-t", i, i.Id, b.X + (b.Width - w) / 2, b.Y + (b.Height - h) / 2, w, h)); }
            }
            return J.Text(new Dictionary<string, object> { { "type", "excalidraw" }, { "version", 2 }, { "source", "https://github.com/RichieDevon53/Vizor" }, { "elements", all }, { "appState", new Dictionary<string, object> { { "viewBackgroundColor", "#ffffff" }, { "gridSize", null } } }, { "files", files } });
        }
        static object Bind(Item i) { return i == null ? null : new Dictionary<string, object> { { "elementId", i.Id }, { "focus", 0 }, { "gap", 5 } }; }
        static double D(object o, string k, double other, double lo, double hi) { object v = J.Get(o, k); double d; return v != null && Num(v, out d) ? Math.Max(lo, Math.Min(hi, d)) : other; }
        // Throws when it is no drawing at all. What cannot be shown is counted in Left.
        public static Board Load(string text)
        {
            object root = J.Obj(text); if (root == null || !(J.Get(root, "elements") is System.Collections.IEnumerable)) throw new InvalidDataException("no drawing"); Board b = new Board(); Dictionary<string, object> files = J.Get(root, "files") as Dictionary<string, object> ?? new Dictionary<string, object>(); List<object> all = J.List(J.Get(root, "elements")); Dictionary<string, object> inside = new Dictionary<string, object>(); const double Far_ = 1e6; long room = 60L << 20;
            foreach (object e in all) if (J.Str(e, "type") == "text" && J.Str(e, "containerId") != "" && !J.Yes(e, "isDeleted")) inside[J.Str(e, "containerId")] = e; HashSet<string> ids = new HashSet<string>(all.Where(e => J.Str(e, "type") != "text").Select(e => J.Str(e, "id")));
            foreach (object e in all)
            {
                if (J.Yes(e, "isDeleted")) continue; string type = J.Str(e, "type"), id = J.Str(e, "id"); if (type == "text" && ids.Contains(J.Str(e, "containerId"))) continue; if (b.Items.Count >= Most || id == "" || b.Find_(id)) { b.Left++; continue; } object own = J.Get(J.Get(e, "customData"), "vizor"); string kind = J.Str(own, "kind"), bg = J.Str(e, "backgroundColor");
                Item i = new Item { Id = id, X = D(e, "x", 0, -Far_, Far_), Y = D(e, "y", 0, -Far_, Far_), W = D(e, "width", 10, -Far_, Far_), H = D(e, "height", 10, -Far_, Far_), Ink = Ink(J.Str(e, "strokeColor")), Thick = (int)D(e, "strokeWidth", 2, 1, 8), Fill = bg == "" || bg == "transparent" ? 0 : J.Str(e, "fillStyle") == "hachure" || J.Str(e, "fillStyle") == "cross-hatch" ? 2 : 1, Group = J.List(J.Get(e, "groupIds")).Select(o => Convert.ToString(o)).LastOrDefault() ?? "", Chore = J.Str(own, "chore"), Inky = J.Yes(own, "inky"), Size = D(own, "size", 20, 6, 400) }; if (i.W < 0) { i.X += i.W; i.W = -i.W; } if (i.H < 0) { i.Y += i.H; i.H = -i.H; }
                i.Kind = type == "freedraw" ? "pen" : type == "ellipse" ? "oval" : type == "rectangle" ? kind == "note" ? "note" : "box" : type; object w = type == "text" ? e : null; if (w == null) inside.TryGetValue(id, out w); if (w != null) { string t = J.Str(w, "originalText") != "" ? J.Str(w, "originalText") : J.Str(w, "text"); t = t.Replace("\r", ""); i.Text = t.Length > 20000 ? t.Substring(0, 20000) : t; i.Size = D(w, "fontSize", 20, 6, 400); i.Mono = D(w, "fontFamily", 2, 0, 99) == 3; }
                if (i.Kind == "pen" || i.Linear) { List<PointF> p = new List<PointF>(); double x0 = D(e, "x", 0, -Far_, Far_), y0 = D(e, "y", 0, -Far_, Far_), x, y; foreach (object q in J.List(J.Get(e, "points")).Take(Most)) { List<object> xy = J.List(q); if (xy.Count >= 2 && Num(xy[0], out x) && Num(xy[1], out y)) p.Add(new PointF((float)(x0 + Math.Max(-Far_, Math.Min(Far_, x))), (float)(y0 + Math.Max(-Far_, Math.Min(Far_, y))))); } if (p.Count < (i.Linear ? 2 : 1)) { b.Left++; continue; } i.Pts = p.ToArray(); i.From = J.Str(J.Get(e, "startBinding"), "elementId"); i.To = J.Str(J.Get(e, "endBinding"), "elementId"); i.Fit(); }
                else if (i.Kind == "text") { if (i.Text.Trim() == "") continue; Measure(i); }
                else if (i.Kind == "image") { string f = J.Str(e, "fileId"), url = files.ContainsKey(f) ? J.Str(files[f], "dataURL") : ""; Match m = Regex.Match(url, @"^data:image/(png|jpeg);base64,"); byte[] d = null; if (m.Success && url.Length < room) try { d = Convert.FromBase64String(url.Substring(m.Length)); } catch (FormatException) { } if (d == null) { b.Left++; continue; } if (!b.Pics.ContainsKey(f)) { room -= d.Length; b.Pics[f] = d; } i.Pic = f; }
                else if (!i.Shape) { b.Left++; continue; } i.W = Math.Max(1, i.W); i.H = Math.Max(1, i.H); b.Items.Add(i); b.known.Add(id);
            }
            foreach (Item a in b.Items) { Item f = b.Find(a.From), t = b.Find(a.To); if (f == null || !f.Shape) a.From = ""; if (t == null || !t.Shape) a.To = ""; } return b;
        }
        readonly HashSet<string> known = new HashSet<string>(); bool Find_(string id) { return known.Contains(id); }

        public static void Tests(Action<string, bool> Is)
        {
            Board b = new Board(); Item p = new Item { Kind = "box", X = 0, Y = 0, W = 100, H = 60, Text = "One" }, q = new Item { Kind = "oval", X = 300, Y = 0, W = 100, H = 60, Text = "Two words", Ink = 2, Fill = 2 }, a = new Item { Kind = "arrow", From = p.Id, To = q.Id, Text = "then", Pts = new[] { PointF.Empty, new PointF(9, 9) } }; b.Mark(); b.Items.AddRange(new[] { p, q, a }); PointF[] e = b.Ends(a); Is("board: an arrow ends at the edge of what it points at", Math.Abs(e[0].X - 105) < 0.5 && Math.Abs(e[1].X - 295) < 0.5 && Math.Abs(e[0].Y - 30) < 0.5); q.Move(0, 300); e = b.Ends(a); Is("board: and follows it", e[1].Y > 200); q.Move(0, -300);
            b.Items.Add(new Item { Kind = "pen", Pts = new[] { new PointF(5, 6), new PointF(7, 9), new PointF(20, 30) }, Ink = 1 }.Fit()); Item t = new Item { Kind = "text", X = 10, Y = 200, Text = "a \"b\"\nc", Mono = true }; Measure(t); b.Items.Add(t); b.Pics["f1"] = new byte[] { 1, 2, 3 }; b.Items.Add(new Item { Kind = "image", X = 1, Y = 2, W = 30, H = 40, Pic = "f1" }); b.Items.Add(new Item { Kind = "note", X = 1, Y = 2, W = 30, H = 40, Text = "n", Chore = "c9" });
            string s = b.Save(); Board c = Load(s); Func<Item, string> sum = i => i.Id + i.Kind + i.Text + i.Ink + i.Fill + i.Thick + i.From + i.To + i.Mono + i.Chore + Math.Round(i.X) + "," + Math.Round(i.Y) + "," + (i.Pts == null ? 0 : i.Pts.Length) + Math.Round(i.Size); Is("board: saved and read back it is the same", c.Items.Where(i => i.Kind != "arrow").Select(sum).SequenceEqual(b.Items.Where(i => i.Kind != "arrow").Select(sum)) && c.Items[2].From == p.Id && c.Items[2].Text == "then" && c.Pics["f1"].Length == 3 && c.Left == 0);
            Board x = Load("{\"type\":\"excalidraw\",\"elements\":[{\"id\":\"1\",\"type\":\"rectangle\",\"x\":1,\"y\":1,\"width\":-50,\"height\":20,\"strokeColor\":\"#c92a2a\",\"backgroundColor\":\"transparent\"},{\"id\":\"2\",\"type\":\"frame\",\"x\":1,\"y\":1},{\"id\":\"3\",\"type\":\"line\",\"points\":[[0,0]]},{\"id\":\"4\",\"type\":\"image\",\"fileId\":\"z\"},{\"id\":\"5\",\"type\":\"ellipse\",\"isDeleted\":true},{\"id\":\"1\",\"type\":\"ellipse\"}]}"); Is("board: a foreign file, what cannot be shown is counted", x.Items.Count == 1 && x.Items[0].Ink == 2 && x.Items[0].X == -49 && x.Left == 4); bool no = false; try { Load("{\"a\":1}"); } catch (InvalidDataException) { no = true; } Is("board: something else is no drawing", no);
            int n = b.Items.Count; b.Mark(); b.Remove(new HashSet<string> { q.Id }); Is("board: an arrow stays when its box goes", b.Items.Count == n - 1 && b.Find(a.Id).To == "" && b.Find(a.Id).From == p.Id && b.Find(a.Id).Pts[1].X > 290); b.Undo(); Is("board: undo and redo", b.Items.Count == n && b.Find(a.Id).To == q.Id && b.Redo() && b.Items.Count == n - 1 && b.Undo());
            Func<Func<double, PointF>, Item> pen = f => new Item { Kind = "pen", Pts = Enumerable.Range(0, 80).Select(i => f(i / 79.0)).ToArray() }.Fit(); Random r = new Random(4); Func<double> j = () => r.NextDouble() * 5 - 2.5; Func<double, PointF> sq = u => { double k = u * 4; int g = Math.Min(3, (int)k); k -= g; PointF[] l = { new PointF(0, 0), new PointF(160, 0), new PointF(160, 90), new PointF(0, 90), new PointF(0, 0) }; return new PointF((float)(l[g].X + (l[g + 1].X - l[g].X) * k + j()), (float)(l[g].Y + (l[g + 1].Y - l[g].Y) * k + j())); };
            Item o1 = Tidy(pen(u => new PointF((float)(80 * Math.Cos(u * 6.2) + j()), (float)(76 * Math.Sin(u * 6.2) + j())))), o2 = Tidy(pen(sq)), o3 = Tidy(pen(u => new PointF((float)(u * 200), (float)(j() + u * 9)))), o4 = Tidy(pen(u => new PointF((float)(u * 200), (float)(40 * Math.Sin(u * 12))))); Is("board: a rough circle, frame and line are understood, a wave is left alone", o1 != null && o1.Kind == "oval" && o1.W == o1.H && o2 != null && o2.Kind == "box" && o3 != null && o3.Kind == "line" && Math.Abs(o3.Pts[0].Y - o3.Pts[1].Y) < 0.01 && o4 == null);
            Board w0 = new Board(); foreach (int left in new[] { 0, 200, 400 }) w0.Items.Add(new Item { Kind = "box", X = left, Y = 0, W = 100, H = 50 }); Item over = new Item { Kind = "arrow", From = w0.Items[0].Id, To = w0.Items[2].Id, Pts = new[] { PointF.Empty, new PointF(1, 1) } }; w0.Items.Add(over); PointF[] bow = w0.Ends(over); Is("board: an arrow goes around the box in its way", bow.Length > 2 && !bow.Any(k => w0.Items[1].Box.Contains(k)) && bow[0].X < 130 && bow[bow.Length - 1].X > 370); w0.Items[1].Y = 300; w0.Version++; Is("board: and is straight again when the way is free", w0.Ends(over).Length == 2);
            string bad; List<Item> d = Diagram("Register -> Pay? -> (Done)\n- Pay? -> Refused: no money\nRefused -> Register", out bad); Func<string, Item> by = k => d.First(i => i.Text == k); Is("diagram: boxes, a decision, a round one, a named arrow and a way back", bad == "" && d.Count(i => i.Shape) == 4 && d.Count(i => i.Kind == "arrow") == 4 && by("Pay?").Kind == "diamond" && by("Done").Kind == "oval" && d.Any(i => i.Kind == "arrow" && i.Text == "no money") && by("Register").X < by("Pay?").X && by("Pay?").X < by("Done").X);
            List<Item> big = Diagram(string.Join("\n", Enumerable.Range(0, 14).Select(i => "Start -> Step " + i + " with a longer name -> Step " + (i + 14) % 20 + " -> End").ToArray()), out bad); List<Item> bs = big.Where(i => i.Shape).ToList(); Is("diagram: no two boxes on each other", !bs.Any(u => bs.Any(v => u != v && u.Box.IntersectsWith(v.Box))));
            Board w = new Board(); w.Items = Diagram("A -> B -> D\nA -> C -> D", out bad); List<Item> run = w.Order(w.Items, out bad); Is("diagram: work starts where nothing is waited for", bad == "" && run.Count == 4 && run[0].Text == "A" && run[3].Text == "D"); w.Items = Diagram("A -> B\nB -> A", out bad); w.Order(w.Items, out bad); Is("diagram: a circle never starts", bad.Contains("circle"));
            List<PointF[]> k0 = Strokes("Sure! {\"strokes\":[[[0,0],[100,0],[100,100]],[[5]],[[\"x\",1],[2,2]],[[1,1],[99999,2]]]} ok"); Is("strokes: only numbers in range are taken", k0.Count == 2 && k0[1][k0[1].Length - 1].X == 1200 && Strokes("no").Count == 0 && Strokes("{\"strokes\":7}").Count == 0);
            string lng = "a few words that need more than one line, and averyveryverylongwordwithoutanyspace"; List<Point> ln = Lines(lng + "\n\nx", false, 20, 120); Is("words: lines cover the whole text and fit", string.Concat(ln.Select(m => (lng + "\n\nx").Substring(m.X, m.Y)).ToArray()) == lng + "x" && ln.All(m => Wide((lng + "\n\nx").Substring(m.X, m.Y).TrimEnd(), false, 20) <= 121));
        }
    }
}
