using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // The DRAW page: a canvas without edges. Nothing leaves the computer before one of the buttons at the bottom right is pressed.
    partial class Sketch : Mode
    {
        public override string Name { get { return "DRAW"; } }
        public override Space Fill { get { return Space.Whole; } }
        public override bool Live { get { return act != "" || pending.Count > 0 || busy != "" || fly || clock - fresh < 0.8 || Busy_; } }
        public override int FrameMs { get { return act != "" || pending.Count > 0 || fly || Busy_ ? 15 : 60; } }
        public Action<string> Task_ = delegate { }; public Func<string> Where = () => ""; public Queue Jobs;      // from the desk

        Board b = new Board(); string file = "", tool = "select", act = "", notice = "", busy = "", ask = "", folder = ""; double cx = -380, cy = -240, z = 1, tx, ty, tz, clock, fresh = -9, told = -99, started; bool fly, tidy = true, space;
        int ink, thick = 2, fill, saved; double dirty = -1; readonly HashSet<string> sel = new HashSet<string>(), gone = new HashSet<string>();
        PointF from, to; Point grab; Item draft; List<PointF> trail = new List<PointF>(); List<Item> orig = new List<Item>(); RectangleF box0; int corner = -1; bool moved; DateTime clicked; Point clickAt;
        TextBox input; string editing = ""; Item born; CancellationTokenSource stop;
        class Stroke { public PointF[] Pts; public string Group; public double Len; } readonly List<Stroke> pending = new List<Stroke>(); double run;
        Bitmap layer; string layerKey = ""; readonly Dictionary<string, Bitmap> pics = new Dictionary<string, Bitmap>();
        static readonly string[] tools = { "select", "hand", "pen", "line", "arrow", "box", "oval", "diamond", "note", "text", "erase" }; const string keys = "VHPLAROFNTE";
        static readonly string[] says = { "Select and move (V)", "Move the canvas (H, right mouse button or space)", "Pen (P)", "Line (L)", "Arrow, it holds on to shapes (A)", "Box (R)", "Oval (O)", "Decision (F)", "Note (N)", "Text (T)", "Eraser (E)" };

        /* ---- the view ---- */
        PointF World(Point p) { return new PointF((float)((p.X - R.X) / z + cx), (float)((p.Y - R.Y) / z + cy)); }
        PointF Page(PointF p) { return new PointF((float)((p.X - cx) * z + R.X), (float)((p.Y - cy) * z + R.Y)); }
        RectangleF Page(RectangleF r) { PointF p = Page(r.Location); return new RectangleF(p.X, p.Y, (float)(r.Width * z), (float)(r.Height * z)); }
        RectangleF View { get { return new RectangleF((float)cx, (float)cy, (float)(R.Width / z), (float)(R.Height / z)); } }
        void Zoom(double f, Point at) { Commit(); PointF w = World(at); fly = false; z = Math.Max(0.08, Math.Min(6, z * f)); cx = w.X - (at.X - R.X) / z; cy = w.Y - (at.Y - R.Y) / z; Redraw(); }
        void Show(RectangleF r, double most) { if (r.Width < 1 && r.Height < 1) return; tz = Math.Max(0.08, Math.Min(most, Math.Min((R.Width - 150) / Math.Max(1.0, r.Width), (R.Height - 150) / Math.Max(1.0, r.Height)))); tx = r.X + r.Width / 2 - R.Width / tz / 2; ty = r.Y + r.Height / 2 - R.Height / tz / 2; fly = true; if (!Lounge.Moves || Host.Fake) { cx = tx; cy = ty; z = tz; fly = false; } }
        RectangleF Everything { get { return Board.Around(b.Items.Select(i => b.Bounds(i))); } }
        void Redraw() { Host.Invalidate(); }
        void Say(string s) { notice = s; told = clock; Redraw(); }

        /* ---- files ---- */
        static string Dir { get { return Path.Combine(ConfigStore.DataDir, "drawings"); } }
        string Title { get { return file == "" ? "Board" : Path.GetFileNameWithoutExtension(file); } }
        static string Free(string name) { name = Regex.Replace(name, "[\\\\/:*?\"<>|\\x00-\\x1f]", " ").Trim().TrimEnd('.'); if (name == "") name = "Board"; if (name.Length > 60) name = name.Substring(0, 60).Trim(); string p = Path.Combine(Dir, name + ".excalidraw"); for (int i = 2; File.Exists(p); i++) p = Path.Combine(Dir, name + " " + i + ".excalidraw"); return p; }
        void Take(Board n, string path) { Commit(); Halt(); b = n; file = path; saved = b.Version; dirty = -1; sel.Clear(); layerKey = ""; foreach (Bitmap m in pics.Values) m.Dispose(); pics.Clear(); if (!Host.Fake) Host.Keep("board", path == "" ? "" : Path.GetFileName(path)); if (b.Items.Count > 0) Show(Everything, 1); if (b.Left > 0) Say(b.Left + (b.Left == 1 ? " thing" : " things") + " in this file cannot be shown here."); }
        void Open(string path) { Store(); try { Take(Board.Load(File.ReadAllText(path)), path); } catch (Exception e) { Log.Write("draw open: " + e.GetType().Name); Say("That file could not be opened."); } }
        void Store()
        {
            if (Host.Fake || Back_ || b.Version == saved) return; try { Directory.CreateDirectory(Dir); if (file == "") { if (b.Items.Count == 0) return; file = Free("Board"); Host.Keep("board", Path.GetFileName(file)); } Disk.Write(file, b.Save()); saved = b.Version; dirty = -1; Kept(); }
            catch (Exception e) { Log.Write("draw save: " + e.GetType().Name); dirty = clock; Say("The board could not be saved. Trying again."); }
        }
        bool opened;
        public override void Enter() { if (!opened && !Host.Fake) { opened = true; string n = Host.Str("board", ""); if (n != "" && n == Path.GetFileName(n) && File.Exists(Path.Combine(Dir, n))) Open(Path.Combine(Dir, n)); } }
        public override void Leave() { Commit(); CloseAsk(); Today(); Mute(); Final(); beam.Clear(); drops.Clear(); act = ""; draft = null; space = false; Store(); }
        public override void Shut() { Commit(); Mute(); Today(); Halt(); Store(); foreach (Bitmap m in pics.Values) m.Dispose(); pics.Clear(); if (layer != null) { layer.Dispose(); layer = null; } layerKey = ""; }
        public override void Fitted() { Commit(); if (ask != "") PlaceAsk(); }
        void BoardMenu()
        {
            Commit(); Store(); ContextMenuStrip m = new ContextMenuStrip(); m.Items.Add("New board", null, delegate { Store(); Take(new Board(), ""); cx = -R.Width / 2; cy = -R.Height / 2; z = 1; }); m.Items.Add("Rename…", null, delegate { Ask("name"); }); m.Items.Add(new ToolStripMenuItem("Find on all boards", null, delegate { Seek(); }) { ShortcutKeyDisplayString = "Ctrl+F" }); m.Items.Add("Earlier versions", null, delegate { Rewind(); }); m.Items.Add(new ToolStripSeparator());
            try { if (Directory.Exists(Dir)) foreach (FileInfo f in new DirectoryInfo(Dir).GetFiles("*.excalidraw").OrderByDescending(f => f.LastWriteTime).Take(12)) { string p = f.FullName; m.Items.Add(new ToolStripMenuItem(Path.GetFileNameWithoutExtension(p).Replace("&", "&&"), null, delegate { if (p != file) Open(p); }) { Checked = p == file }); } } catch (IOException) { }
            m.Items.Add(new ToolStripSeparator()); m.Items.Add("Open a file…", null, delegate { using (OpenFileDialog d = new OpenFileDialog { Filter = "Excalidraw|*.excalidraw;*.json" }) if (d.ShowDialog(Host) == DialogResult.OK) try { Board n = Board.Load(File.ReadAllText(d.FileName)); Store(); Take(n, Free(Path.GetFileNameWithoutExtension(d.FileName))); saved = -1; Store(); } catch (Exception e) { Log.Write("draw import: " + e.GetType().Name); Say("That file is not a drawing."); } });
            bool any = b.Items.Count > 0; m.Items.Add(new ToolStripMenuItem("Save a copy for Excalidraw…", null, delegate { using (SaveFileDialog d = new SaveFileDialog { Filter = "Excalidraw|*.excalidraw", FileName = Title }) if (d.ShowDialog(Host) == DialogResult.OK) try { File.WriteAllText(d.FileName, b.Save()); Say("Saved."); } catch (Exception e) { Log.Write("draw copy: " + e.GetType().Name); Say("The copy could not be saved."); } }) { Enabled = any });
            m.Items.Add(new ToolStripMenuItem("Save as picture…", null, delegate { using (SaveFileDialog d = new SaveFileDialog { Filter = "PNG|*.png", FileName = Title }) if (d.ShowDialog(Host) == DialogResult.OK) try { File.WriteAllBytes(d.FileName, Png(Chosen())); Say("Saved."); } catch (Exception e) { Log.Write("draw png: " + e.GetType().Name); Say("The picture could not be saved."); } }) { Enabled = any }); m.Show(Cursor.Position);
        }

        /* ---- drawing things ---- */
        static Color Tone(int i) { Skin t = He.T; return i == 1 ? t.Accent : i == 2 ? t.Tension : i == 3 ? He.Mix(t.Accent, t.Fg, 0.55) : i == 4 ? t.Fg3 : t.Fg; }
        static void Smooth(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.InterpolationMode = InterpolationMode.HighQualityBicubic; }
        static Pen Nib(Color c, double w) { return new Pen(c, (float)w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }; }
        static GraphicsPath Outline(Item i)
        {
            GraphicsPath p = new GraphicsPath(); RectangleF r = i.Box; if (i.Kind == "oval") p.AddEllipse(r); else if (i.Kind == "diamond") p.AddPolygon(new[] { new PointF(i.Mid.X, r.Y), new PointF(r.Right, i.Mid.Y), new PointF(i.Mid.X, r.Bottom), new PointF(r.X, i.Mid.Y) }); else if (i.Kind == "note") { float c = Math.Min(16, Math.Min(r.Width, r.Height) / 3); p.AddPolygon(new[] { r.Location, new PointF(r.Right, r.Y), new PointF(r.Right, r.Bottom - c), new PointF(r.Right - c, r.Bottom), new PointF(r.X, r.Bottom) }); }
            else { float d = Math.Max(0.5f, Math.Min(14, Math.Min(r.Width, r.Height) / 2)); p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); } return p;
        }
        Bitmap Pic(string id) { Bitmap m; if (pics.TryGetValue(id, out m)) return m; byte[] d; m = null; if (b.Pics.TryGetValue(id, out d)) try { using (MemoryStream s = new MemoryStream(d)) using (Image i = Image.FromStream(s)) m = new Bitmap(i); } catch (ArgumentException) { m = null; } if (m != null) pics[id] = m; return m; }
        // In canvas units; g is already set to them.
        void Paint(Graphics g, Item i, bool words)
        {
            Skin t = He.T; Color c = Tone(i.Ink);
            if (i.Kind == "pen") { using (Pen p = Nib(c, i.Thick * 1.3)) if (i.Pts.Length == 1) g.DrawLine(p, i.Pts[0], new PointF(i.Pts[0].X + 0.1f, i.Pts[0].Y)); else g.DrawLines(p, i.Pts); return; }
            if (i.Linear) { PointF[] e = b.Ends(i); using (Pen p = Nib(c, i.Thick)) { g.DrawLines(p, e); if (i.Kind == "arrow") { PointF a = e[e.Length - 2], q = e[e.Length - 1]; double an = Math.Atan2(q.Y - a.Y, q.X - a.X), l = Math.Min(11 + i.Thick, Board.Dist(a, q) / 2); foreach (double s in new[] { 2.65, -2.65 }) g.DrawLine(p, q, new PointF((float)(q.X + Math.Cos(an + s) * l), (float)(q.Y + Math.Sin(an + s) * l))); } } if (i.Text != "" && words) { PointF m = Board.Half(e); float w = Board.Wide(i.Text, i.Mono, i.Size), h = (float)(i.Size * Board.Lead); using (SolidBrush s = new SolidBrush(t.Bg)) g.FillRectangle(s, m.X - w / 2 - 4, m.Y - h / 2, w + 8, h); using (SolidBrush s = new SolidBrush(c)) g.DrawString(i.Text, Board.Face(i.Mono, i.Size), s, m.X - w / 2, m.Y - h / 2, Board.Flat); } return; }
            if (i.Kind == "image") { Bitmap m = Pic(i.Pic); if (m != null) g.DrawImage(m, i.Box); else using (Pen p = Nib(t.Fg3, 1)) g.DrawRectangle(p, i.Box.X, i.Box.Y, i.Box.Width, i.Box.Height); return; }
            if (i.Shape) using (GraphicsPath o = Outline(i)) { using (SolidBrush s = new SolidBrush(i.Kind == "note" ? He.Mix(t.Surface, c, 0.22) : i.Fill == 1 ? He.Mix(t.Bg, c, 0.16) : t.Bg)) if (i.Kind == "note" || i.Fill > 0) g.FillPath(s, o); if (i.Fill == 2 && i.Kind != "note") using (HatchBrush s = new HatchBrush(HatchStyle.LightUpwardDiagonal, He.Mix(t.Bg, c, 0.45), t.Bg)) g.FillPath(s, o); using (Pen p = Nib(c, i.Kind == "note" ? 1 : i.Thick)) g.DrawPath(p, o); }
            if (i.Text == "" || !words) return; List<Point> rows = Board.Lines(i.Text, i.Mono, i.Size, Board.Room(i)); double lh = i.Size * Board.Lead, y = i.Kind == "text" ? i.Y : i.Y + (i.H - rows.Count * lh) / 2; Font f = Board.Face(i.Mono, i.Size); using (SolidBrush s = new SolidBrush(i.Kind == "text" ? c : t.Fg)) foreach (Point k in rows) { string q = i.Text.Substring(k.X, k.Y).TrimEnd(); if (q != "") g.DrawString(q, f, s, (float)(i.Kind == "text" ? i.X : i.Mid.X - Board.Wide(q, i.Mono, i.Size) / 2), (float)y, Board.Flat); y += lh; }
        }
        List<Item> Chosen() { List<Item> l = b.Items.Where(i => sel.Contains(i.Id)).ToList(); if (l.Count == 0) return b.Items.ToList(); HashSet<string> s = new HashSet<string>(l.Select(i => i.Id)); return b.Items.Where(i => s.Contains(i.Id) || i.Linear && s.Contains(i.From) && s.Contains(i.To)).ToList(); }
        byte[] Png(List<Item> l) { RectangleF r = Board.Around(l.Select(i => b.Bounds(i))); r.Inflate(32, 32); double k = Math.Min(2, 2400 / Math.Max(1.0, Math.Max(r.Width, r.Height))); return Png(l, r, Math.Max(1, (int)(r.Width * k)), Math.Max(1, (int)(r.Height * k))); }
        byte[] Png(List<Item> l, RectangleF r, int w, int h) { using (Bitmap m = new Bitmap(w, h)) using (Graphics g = Graphics.FromImage(m)) using (MemoryStream s = new MemoryStream()) { g.Clear(He.T.Bg); Smooth(g); g.ScaleTransform(w / r.Width, h / r.Height); g.TranslateTransform(-r.X, -r.Y); foreach (Item i in l) Paint(g, i, true); m.Save(s, ImageFormat.Png); return s.ToArray(); } }

        /* ---- the page ---- */
        Rectangle ToolAt(int i) { return new Rectangle(R.X + (R.Width - tools.Length * 32) / 2 + i * 32, R.Y + 10, 30, 30); }
        Rectangle SideAt(int i) { return new Rectangle(R.X + 10, R.Y + 56 + i * 28, 28, 26); }
        Rectangle AskBox { get { int w = Math.Min(560, R.Width - 32), h = ask == "diagram" ? 190 : ask == "find" ? 66 + Rows_ * 24 + 44 : ask == "run" ? 204 : 112; return new Rectangle(R.X + (R.Width - w) / 2, R.Bottom - h - 54, w, h); } }
        public override void Lay(List<Hit> hits)
        {
            if (Host == null) return; Action<Rectangle, string, string, Action> add = (r, l, n, go) => hits.Add(new Hit { R = r, Label = l, Name = n, Do = go }); if (show >= 0) { LayShow(hits); return; } if (Back_) { LayPast(hits); return; }
            add(new Rectangle(R.Right - 64, R.Y + 12, 54, 26), "MORE", "Part of the screen, spoken note, laser, present", MoreMenu); if (mic != null) add(new Rectangle(R.X + R.Width / 2 + 96, R.Y + 50, 66, 24), "WRITE IT", "Stop and write it down (M). Esc throws it away", Speak);
            for (int i = 0; i < tools.Length; i++) { string n = tools[i]; add(ToolAt(i), "t:" + n, says[i], delegate { Pick(n); }); }
            for (int i = 0; i < 5; i++) { int n = i; add(SideAt(i), "ink" + i, "Colour " + (i + 1), delegate { ink = n; Restyle(q => q.Ink = n); }); }
            add(SideAt(5), "fill", "Fill: none, plain, hatched", delegate { fill = (fill + 1) % 3; Restyle(q => { if (q.Shape) q.Fill = fill; }); }); add(SideAt(6), "thick", "Thickness", delegate { thick = thick == 1 ? 2 : thick == 2 ? 4 : 1; Restyle(q => q.Thick = thick); }); add(SideAt(7), "tidy", "Tidy: a rough circle, box or line becomes a clean one. Now " + (tidy ? "on" : "off"), delegate { tidy = !tidy; Redraw(); });
            add(new Rectangle(R.X + 10, R.Y + 12, 66, 26), "BOARDS", "Boards, files and pictures", BoardMenu); int y = R.Bottom - 36; add(new Rectangle(R.X + 10, y, 28, 26), "undo", "Undo (Ctrl+Z)", delegate { Step_(true); }); add(new Rectangle(R.X + 40, y, 28, 26), "redo", "Redo (Ctrl+Y)", delegate { Step_(false); }); add(new Rectangle(R.X + 72, y, 50, 26), "zoom", "Show everything (Ctrl+0)", delegate { Show(Everything, 1); });
            int x = R.Right - 10; foreach (string[] q in new[] { new[] { "RUN", "Run the boxes as tasks, in the order of the arrows" }, new[] { "TASK", "Give the drawing to Hermes as a new task" }, new[] { "DUET", "Inky goes on with what you drew" }, new[] { "INKY", "Ask Inky for a drawing" }, new[] { "ASK", "Ask about what you selected or circled" }, new[] { "DIAGRAM", "Words become boxes and arrows" }, new[] { "MAP", "Draw the parts of a project from its files" } }) { string n = q[0]; int w = n == "DIAGRAM" ? 72 : n == "ASK" || n == "MAP" || n == "RUN" ? 44 : 50; x -= w; hits.Add(new Hit { R = new Rectangle(x, y, w, 26), Label = n, Name = q[1], Off = busy != "" && n != "RUN" && n != "TASK", Do = delegate { Press_(n); } }); x -= 5; }
            if (busy != "" || pending.Count > 0) add(new Rectangle(R.X + R.Width / 2 + 96, R.Y + 50, 50, 24), "STOP", "Stop Inky", Halt);
            if (ask != "") { Rectangle a = AskBox; if (ask == "run") add(new Rectangle(a.X + 12, a.Y + 32, a.Width - 24, 24), "where", "Choose the folder", PickFolder); hits.Add(new Hit { R = new Rectangle(a.Right - 100, a.Bottom - 36, 88, 26), Label = ask == "run" ? "START" : ask == "name" ? "RENAME" : ask == "query" ? "ASK IT" : ask == "find" ? "OPEN IT" : "DRAW IT", Style = 1, Off = ask == "run" && folder == "" || ask == "find" && finds.Count == 0, Do = Go }); if (ask == "find") for (int i = 0; i < Math.Min(Rows_, finds.Count); i++) { Finder.Find f = finds[i]; hits.Add(new Hit { R = FindAt(i), Label = "find" + i, Do = delegate { Reach(f); } }); } add(new Rectangle(a.Right - 184, a.Bottom - 36, 78, 26), "CANCEL", "Cancel", CloseAsk); }
        }
        public override string Foot { get { if (Back_) return "Left and right go through time. Nothing changes until you press TAKE THIS."; if (show >= 0) return "Click or arrows turn the page. Hold and drag for the laser. Esc ends."; if (tool == "laser" && clock - told > 6) return "Laser: hold and drag. It fades by itself. Esc puts it away."; Hit h = Host.Buttons.FirstOrDefault(x => x.Name != "" && Host.Hot(x)); if (h != null) return h.Name; if (clock - told < 6) return notice; return Title + "   " + (b.Items.Count == 0 ? "Draw anywhere. Wheel zooms, right mouse button moves." : sel.Count > 0 ? sel.Count + " selected   Double-click writes, Delete removes, Ctrl+G groups" : "Double-click writes. Wheel zooms, right mouse button moves."); } }
        void Restyle(Action<Item> f) { List<Item> l = b.Items.Where(i => sel.Contains(i.Id)).ToList(); if (l.Count > 0) { b.Mark(); l.ForEach(f); } Redraw(); }
        void Pick(string n) { Commit(); tool = n; if (n != "select") sel.Clear(); Redraw(); }
        void Step_(bool back) { Commit(); Halt(); if (back ? b.Undo() : b.Redo()) sel.RemoveWhere(i => b.Find(i) == null); Redraw(); }

        public override void Draw(Graphics g)
        {
            Skin t = He.T; int k = Math.Max(1, (int)Math.Round(g.Transform.Elements[0])); string moving = act == "move" || act == "size" ? "m" + clock : ""; string key = He.Key + b.Version + "|" + cx + "|" + cy + "|" + z + "|" + R + "|" + k + "|" + editing + gone.Count + moving + b.Items.Count;
            if (key != layerKey || layer == null)
            {
                int w = Math.Max(1, R.Width * k), h = Math.Max(1, R.Height * k); if (layer == null || layer.Width != w || layer.Height != h) { if (layer != null) layer.Dispose(); layer = new Bitmap(w, h, PixelFormat.Format32bppPArgb); } layerKey = key;
                using (Graphics q = Graphics.FromImage(layer))
                {
                    q.Clear(t.Bg); double gap = 24; while (gap * z < 16) gap *= 4; using (SolidBrush s = new SolidBrush(He.Mix(t.Bg, t.Strong, 0.55))) for (double x = Math.Ceiling(cx / gap) * gap; (x - cx) * z < R.Width; x += gap) for (double y = Math.Ceiling(cy / gap) * gap; (y - cy) * z < R.Height; y += gap) q.FillRectangle(s, (int)((x - cx) * z * k), (int)((y - cy) * z * k), k, k);
                    Smooth(q); q.ScaleTransform((float)(k * z), (float)(k * z)); q.TranslateTransform((float)-cx, (float)-cy); RectangleF v = View; v.Inflate((float)(20 / z), (float)(20 / z)); foreach (Item i in b.Items) { RectangleF r = b.Bounds(i); r.Inflate(1, 1); if (i.Linear && i.Text != "") r.Inflate(200, 30); if (r.IntersectsWith(v) && !gone.Contains(i.Id)) Paint(q, i, i.Id != editing); }
                }
            }
            Ink.Blit(g, layer, R.X, R.Y); GraphicsState st = g.Save(); Smooth(g); g.SetClip(R, CombineMode.Intersect);
            GraphicsState wd = g.Save(); g.TranslateTransform(R.X, R.Y); g.ScaleTransform((float)z, (float)z); g.TranslateTransform((float)-cx, (float)-cy); if (draft != null) Paint(g, draft, true); if (trail.Count > 1 && act == "pen") using (Pen p = Nib(Tone(ink), thick * 1.3)) g.DrawLines(p, trail.ToArray());
            // Wet ink: a line just drawn still shines, then it dries.
            if (Lounge.Moves && clock - fresh < 0.8) foreach (Item i in b.Items.Where(i => i.Kind == "pen" && i.Pts.Length > 1 && clock - i.Born < 0.8)) using (Pen p = Nib(He.A(Tone(i.Ink), 0.30 * (1 - (clock - i.Born) / 0.8)), i.Thick * 1.3 + 7 * (1 - (clock - i.Born) / 0.8))) g.DrawLines(p, i.Pts);
            if (pending.Count > 0) { PointF[] part = Part(pending[0], run); if (part.Length > 1) using (Pen p = Nib(t.Accent, 2.6)) g.DrawLines(p, part); PointF e = part[part.Length - 1]; float s = (float)(4 / z); using (SolidBrush q = new SolidBrush(He.A(t.Accent, 0.25))) g.FillEllipse(q, e.X - 3 * s, e.Y - 3 * s, 6 * s, 6 * s); using (SolidBrush q = new SolidBrush(t.Fg)) g.FillEllipse(q, e.X - s, e.Y - s, 2 * s, 2 * s); }
            if (show < 0) DrawBeam(g); g.Restore(wd); if (drops.Count > 0) DrawDrops(g);
            if (Jobs != null || Host.Fake) foreach (Item i in b.Items.Where(i => i.Chore != "")) { string how = How(i.Chore); if (how == "") continue; RectangleF r = Page(i.Box); Color c = how == "RUNNING" ? t.Accent : how == "DONE" ? He.Good : how == "WAITING" ? t.Fg3 : t.Tension; float w = He.Width(how, He.SmallB) + 10; He.Fill(g, t.Bg, r.X + 6, r.Y - 9, w, 17); He.Text(g, how, He.SmallB, c, r.X + 11, r.Y - 8); }
            if (act == "arrow" || act == "line") { Item h = tool == "arrow" ? b.Hold(to, 6 / z) : null; if (h != null) { RectangleF r = Page(h.Box); r.Inflate(5, 5); using (Pen p = new Pen(t.Accent, 1)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height); } }
            g.SmoothingMode = SmoothingMode.None; if (sel.Count > 0 && editing == "") { RectangleF r = Page(SelBox()); r.Inflate(5, 5); using (Pen p = new Pen(t.Accent, 1) { DashStyle = DashStyle.Dash }) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height); for (int i = 0; i < 4; i++) { PointF c = Corner(r, i); He.Fill(g, t.Bg, c.X - 4, c.Y - 4, 8, 8); using (Pen p = new Pen(t.Accent, 1)) g.DrawRectangle(p, c.X - 4, c.Y - 4, 8, 8); } }
            if (act == "frame") { RectangleF r = Page(Span(from, to)); using (SolidBrush s = new SolidBrush(He.A(t.Accent, 0.10))) g.FillRectangle(s, r); using (Pen p = new Pen(t.Accent, 1)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height); }
            g.Restore(st);
            if (b.Items.Count == 0 && draft == null && trail.Count == 0 && pending.Count == 0 && ask == "" && editing == "") { string a = "A board without edges", c = "Pick a tool above, double-click to write, or let Inky start."; He.Text(g, a, He.Title, t.Fg2, R.X + (R.Width - He.Width(a, He.Title)) / 2, R.Y + R.Height / 2 - 22); He.Text(g, c, He.Prose, t.Fg3, R.X + (R.Width - He.Width(c, He.Prose)) / 2, R.Y + R.Height / 2 + 6); }
            if (show >= 0) { DrawShow(g); return; } if (Back_) { DrawPast(g); return; }
            He.Box(g, new Rectangle(ToolAt(0).X - 4, R.Y + 6, tools.Length * 32 + 6, 38), t.Surface, t.Border); for (int i = 0; i < tools.Length; i++) { Rectangle r = ToolAt(i); bool on = tool == tools[i], hot = Host.Hot(Host.Find("t:" + tools[i])); if (on) He.Fill(g, He.Mix(t.Surface, t.Accent, 0.22), r.X, r.Y, r.Width, r.Height); Sign(g, tools[i], on ? t.Accent : hot ? t.Fg : t.Fg2, r.X + 7, r.Y + 7); }
            He.Box(g, new Rectangle(R.X + 6, R.Y + 52, 36, 8 * 28 + 6), t.Surface, t.Border); for (int i = 0; i < 5; i++) { Rectangle r = SideAt(i); He.Fill(g, Tone(i), r.X + 8, r.Y + 7, 12, 12); if (ink == i) He.Brackets(g, new Rectangle(r.X + 4, r.Y + 3, 20, 20), t.Accent, 5); }
            { Rectangle r = SideAt(5); Color c = Host.Hot(Host.Find("fill")) ? t.Accent : t.Fg2; He.Box(g, new Rectangle(r.X + 7, r.Y + 6, 14, 14), fill == 1 ? c : t.Surface, c); if (fill == 2) for (int i = 3; i < 13; i += 3) for (int j = 0; j < i; j++) He.Fill(g, c, r.X + 8 + j, r.Y + 6 + i - j, 1, 1); r = SideAt(6); c = Host.Hot(Host.Find("thick")) ? t.Accent : t.Fg2; He.Fill(g, c, r.X + 6, r.Y + 13 - thick / 2, 16, thick); r = SideAt(7); Sign(g, "tidy", tidy ? t.Accent : t.Fg3, r.X + 6, r.Y + 5); }
            foreach (string n in new[] { "BOARDS", "MAP", "DIAGRAM", "ASK", "INKY", "DUET", "TASK", "RUN", "STOP", "MORE", "WRITE IT" }) { Hit h = Host.Find(n); if (h != null) Host.Btn(g, h); }
            foreach (string n in new[] { "undo", "redo" }) { Hit h = Host.Find(n); if (h == null) continue; bool can = n == "undo" ? b.CanUndo : b.CanRedo; He.Box(g, h.R, t.Surface, t.Border); Sign(g, n, !can ? t.Strong : Host.Hot(h) ? t.Accent : t.Fg2, h.R.X + 6, h.R.Y + 5); } Hit zh = Host.Find("zoom"); if (zh != null) { string s = (int)Math.Round(z * 100) + "%"; He.Box(g, zh.R, t.Surface, t.Border); He.Text(g, s, He.Small, Host.Hot(zh) ? t.Accent : t.Fg2, zh.R.X + (zh.R.Width - He.Width(s, He.Small)) / 2, zh.R.Y + 6); }
            DrawMic(g); if (busy != "" || pending.Count > 0) { string s = busy != "" ? busy + "  " + (int)(clock - started) + " s" : "Inky is drawing"; Rectangle r = new Rectangle(R.X + R.Width / 2 - 150, R.Y + 50, 240, 24); He.Box(g, r, t.Surface, t.Accent); He.Act(g, "think", t.Accent, r.X + 14, r.Y + 12, clock * 1000); He.Text(g, s, He.Small, t.Fg, r.X + 32, r.Y + 5); }
            if (ask != "") { DrawAsk(g); foreach (string n in new[] { "START", "RENAME", "DRAW IT", "ASK IT", "OPEN IT", "CANCEL" }) { Hit h = Host.Find(n); if (h != null) Host.Btn(g, h); } }
        }
        static PointF Corner(RectangleF r, int i) { return new PointF(i == 0 || i == 3 ? r.X : r.Right, i < 2 ? r.Y : r.Bottom); }
        static void Sign(Graphics g, string n, Color c, float x, float y)
        {
            SmoothingMode m = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; using (Pen p = Nib(c, 1.5)) using (SolidBrush s = new SolidBrush(c))
            {
                Func<float, float, PointF> P = (a, b) => new PointF(x + a, y + b);
                if (n == "select") g.FillPolygon(s, new[] { P(3, 1), P(13, 8), P(8, 9), P(6, 14) }); else if (n == "hand") { g.DrawLine(p, P(8, 1), P(8, 15)); g.DrawLine(p, P(1, 8), P(15, 8)); foreach (int d in new[] { 1, 15 }) { int q = d == 1 ? 3 : 13; g.DrawLines(p, new[] { P(6, q), P(8, d), P(10, q) }); g.DrawLines(p, new[] { P(q, 6), P(d, 8), P(q, 10) }); } }
                else if (n == "pen") { g.DrawLines(p, new[] { P(2, 14), P(3, 10), P(11, 2), P(14, 5), P(6, 13), P(2, 14) }); } else if (n == "line") g.DrawLine(p, P(2, 13), P(14, 3)); else if (n == "arrow") { g.DrawLine(p, P(2, 13), P(14, 3)); g.DrawLines(p, new[] { P(8, 3), P(14, 3), P(13, 9) }); }
                else if (n == "box") g.DrawRectangle(p, x + 2, y + 3, 12, 10); else if (n == "oval") g.DrawEllipse(p, x + 2, y + 3, 12, 10); else if (n == "diamond") g.DrawPolygon(p, new[] { P(8, 1), P(15, 8), P(8, 15), P(1, 8) }); else if (n == "note") { g.DrawPolygon(p, new[] { P(2, 2), P(14, 2), P(14, 10), P(10, 14), P(2, 14) }); g.DrawLines(p, new[] { P(14, 10), P(10, 10), P(10, 14) }); }
                else if (n == "text") { g.DrawLine(p, P(3, 3), P(13, 3)); g.DrawLine(p, P(8, 3), P(8, 14)); } else if (n == "erase") { g.DrawPolygon(p, new[] { P(6, 13), P(1, 9), P(8, 2), P(14, 7), P(8, 13) }); g.DrawLine(p, P(5, 5), P(11, 10)); } else if (n == "tidy") { g.DrawArc(p, x + 1, y + 2, 12, 12, 20, 300); g.FillEllipse(s, x + 12, y + 1, 3, 3); } else { bool u = n == "undo"; g.DrawArc(p, x + 2, y + 4, 12, 10, u ? 200 : 180, 160); g.DrawLines(p, u ? new[] { P(2, 3), P(2, 8), P(7, 8) } : new[] { P(14, 3), P(14, 8), P(9, 8) }); }
            }
            g.SmoothingMode = m;
        }

        /* ---- mouse ---- */
        static RectangleF Span(PointF a, PointF c) { return RectangleF.FromLTRB(Math.Min(a.X, c.X), Math.Min(a.Y, c.Y), Math.Max(a.X, c.X), Math.Max(a.Y, c.Y)); }
        RectangleF SelBox() { return Board.Around(b.Items.Where(i => sel.Contains(i.Id)).Select(i => b.Bounds(i))); }
        void Choose(Item i, bool more) { List<string> l = i.Group == "" ? new List<string> { i.Id } : b.Items.Where(x => x.Group == i.Group).Select(x => x.Id).ToList(); if (more && l.All(sel.Contains)) { l.ForEach(x => sel.Remove(x)); return; } if (!more && !sel.Contains(i.Id)) sel.Clear(); l.ForEach(x => sel.Add(x)); }
        public override void Press(Point p, MouseButtons m)
        {
            if (editing != "" || born != null) { Commit(); if (m == MouseButtons.Left && tool == "select") return; } if (ask != "" && AskBox.Contains(p)) return; fly = false; grab = p; from = to = World(p); moved = false; trail.Clear(); draft = null; if (m == MouseButtons.Middle || m == MouseButtons.Right || m == MouseButtons.Left && (tool == "hand" || space || Back_)) { act = "pan"; return; } if (m != MouseButtons.Left) return; if (show >= 0 || tool == "laser") { act = "laser"; beam.Add(new Spark { P = from, At = clock, First = true }); return; }
            bool twice = (DateTime.Now - clicked).TotalMilliseconds < 420 && Math.Abs(p.X - clickAt.X) + Math.Abs(p.Y - clickAt.Y) < 8; clicked = twice ? DateTime.MinValue : DateTime.Now; clickAt = p; double near = 6 / z;
            if (tool == "select")
            {
                Item h = b.Hit(from, near); if (twice) { Item inner = h ?? b.Hold(from, 0); if (inner != null && (inner.Shape || inner.Kind == "text" || inner.Linear)) Edit(inner); else if (inner == null) Write(from); return; }
                if (sel.Count > 0) { RectangleF r = Page(SelBox()); r.Inflate(5, 5); for (int i = 0; i < 4; i++) { PointF c = Corner(r, i); if (Math.Abs(c.X - p.X) < 8 && Math.Abs(c.Y - p.Y) < 8) { corner = i; box0 = SelBox(); act = "size"; Hold_(); return; } } }
                bool more = (Control.ModifierKeys & Keys.Shift) != 0 && !Host.Fake; if (h == null && !(sel.Count > 1 && SelBox().Contains(from))) { if (!more) sel.Clear(); act = "frame"; } else { if (h != null) Choose(h, more); act = "move"; Hold_(); } Redraw(); return;
            }
            if (tool == "text") { Item h = b.Hit(from, near); if (h != null && h.Kind == "text") Edit(h); else Write(from); return; } if (tool == "erase") { act = "erase"; gone.Clear(); Drag(p); return; } act = tool; if (tool == "pen") trail.Add(from);
        }
        void Hold_() { orig = b.Items.Where(i => sel.Contains(i.Id)).Select(i => i.Copy()).ToList(); }
        public override void Drag(Point p)
        {
            if (act == "") return; PointF w = World(p); if (!moved && Math.Abs(p.X - grab.X) + Math.Abs(p.Y - grab.Y) < 4 && act != "pen" && act != "erase") return; bool first = !moved; moved = true;
            if (act == "pan") { cx -= (p.X - grab.X) / z; cy -= (p.Y - grab.Y) / z; grab = p; Redraw(); return; } to = w;
            if (act == "laser") beam.Add(new Spark { P = w, At = clock });
            else if (act == "pen") { if (Board.Dist(trail[trail.Count - 1], w) > 0.8 / z && trail.Count < 8000) trail.Add(w); }
            else if (act == "erase") { foreach (Item i in b.Items) if (b.Touches(i, w, 5 / z)) gone.Add(i.Id); }
            else if (act == "move" || act == "size")
            {
                if (first) { b.Mark(); if (act == "move") foreach (Item i in b.Items.Where(i => sel.Contains(i.Id) && i.Linear)) if (i.From != "" && !sel.Contains(i.From) || i.To != "" && !sel.Contains(i.To)) { i.Pts = b.Ends(i); if (!sel.Contains(i.From)) i.From = ""; if (!sel.Contains(i.To)) i.To = ""; i.Fit(); } Hold_(); }   // an arrow pulled away lets go
                RectangleF n = box0; if (act == "size") { float dx = w.X - from.X, dy = w.Y - from.Y, l = box0.X, t = box0.Y, r = box0.Right, d = box0.Bottom; if (corner == 0 || corner == 3) l = Math.Min(l + dx, r - 8); else r = Math.Max(r + dx, l + 8); if (corner < 2) t = Math.Min(t + dy, d - 8); else d = Math.Max(d + dy, t + 8); n = RectangleF.FromLTRB(l, t, r, d); if (orig.Any(i => i.Kind == "text" || i.Kind == "image")) { float s = box0.Height < 1 ? 1 : n.Height / box0.Height, nw = box0.Width * s; n = corner == 0 || corner == 3 ? RectangleF.FromLTRB(r - nw, t, r, d) : RectangleF.FromLTRB(l, t, l + nw, d); } }
                foreach (Item o in orig) { Item i = b.Find(o.Id); if (i == null) continue; i.X = o.X; i.Y = o.Y; i.W = o.W; i.H = o.H; i.Size = o.Size; i.Pts = o.Pts; if (act == "move") i.Move(w.X - from.X, w.Y - from.Y); else { i.Into(box0, n); if (i.Shape) Board.Grow(i); } } b.Version++;
            }
            else if (act != "frame") draft = Make(act);
            Redraw();
        }
        Item Make(string k) { Item i = new Item { Kind = k, Ink = ink, Thick = thick, Fill = fill, Size = 18 }; if (k == "line" || k == "arrow") { i.Pts = new[] { from, to }; if (k == "arrow") { Item f = b.Hold(from, 6 / z), t = b.Hold(to, 6 / z); i.From = f == null ? "" : f.Id; i.To = t == null || t == f ? "" : t.Id; } return i.Fit(); } RectangleF r = Span(from, to); i.X = r.X; i.Y = r.Y; i.W = Math.Max(1, r.Width); i.H = Math.Max(1, r.Height); return i; }
        public override void Release(Point p, MouseButtons m)
        {
            string a = act; act = ""; if (a == "") return; if (a == "laser") { if (!moved) Turn(1); Redraw(); return; }
            if (a == "pen") { Item i = new Item { Kind = "pen", Pts = trail.ToArray(), Ink = ink, Thick = thick, Born = clock }.Fit(); Item neat = tidy ? Board.Tidy(i) : null; if (neat != null) { neat.Fill = neat.Shape ? fill : 0; neat.Size = 18; } b.Mark(); b.Items.Add(neat ?? i); fresh = clock; trail.Clear(); }
            else if (a == "erase") { if (gone.Count > 0) { Wipe(b.Items.Where(i => gone.Contains(i.Id))); b.Mark(); b.Remove(new HashSet<string>(gone)); sel.ExceptWith(gone); } gone.Clear(); }
            else if (a == "frame") { if (moved) { RectangleF r = Span(from, to); foreach (Item i in b.Items) { RectangleF c = b.Bounds(i); if (r.Contains(c.Location) && r.Contains(new PointF(c.Right, c.Bottom)) && !sel.Contains(i.Id)) Choose(i, true); } } }
            else if (a != "pan" && a != "move" && a != "size")
            {
                bool shape = a != "line" && a != "arrow"; if (!moved) { if (!shape) { Redraw(); return; } to = new PointF(from.X + 150, from.Y + (a == "diamond" ? 96 : a == "note" ? 110 : 70)); } Item i = Make(a); draft = null; if (i.Linear && Board.Dist(from, to) < 6) { Redraw(); return; } b.Mark(); b.Items.Add(i); sel.Clear(); sel.Add(i.Id); tool = "select"; if (!moved && shape) Edit(i);
            }
            Redraw();
        }
        public override void Wheel(int delta) { Zoom(delta > 0 ? 1.15 : 1 / 1.15, Host.Fake ? new Point(R.X + R.Width / 2, R.Y + R.Height / 2) : Host.Mouse); }

        /* ---- words ---- */
        void Need()
        {
            if (input != null || Host.Fake) return; input = new TextBox { Multiline = true, BorderStyle = BorderStyle.None, Visible = false, MaxLength = 20000, AccessibleName = "Text on the board" }; Host.Controls.Add(input);
        }
        void Open_(Rectangle page, Font f, string text) { Need(); if (input == null) return; int k = PixelForm.K; input.Font = f; input.BackColor = He.T.Surface; input.ForeColor = He.T.Fg; input.Bounds = new Rectangle(page.X * k, page.Y * k, page.Width * k, page.Height * k); input.Text = text.Replace("\n", "\r\n"); input.Visible = true; input.BringToFront(); input.Focus(); input.SelectionStart = input.TextLength; }
        string Typed { get { return input == null ? "" : input.Text.Replace("\r", ""); } }
        void Hide() { if (input == null || !input.Visible) return; input.Visible = false; Host.ActiveControl = null; Host.Focus(); }
        void Write(PointF p) { born = new Item { Kind = "text", X = p.X, Y = p.Y, Ink = ink, Size = 20 }; CloseAsk(); Edit_(born); }
        void Edit(Item i) { CloseAsk(); editing = i.Id; Edit_(i); }
        void Edit_(Item i)
        {
            PointF half = i.Linear ? Board.Half(b.Ends(i)) : PointF.Empty; RectangleF r = i.Linear ? new RectangleF(half.X - 70, half.Y - 14, 140, 28) : i.Box; RectangleF p = Page(r); bool free = i.Kind == "text"; int w = (int)Math.Max(free ? 240 : 80, p.Width + (free ? 40 : -12)), h = (int)Math.Max(i.Size * Board.Lead * z * (free ? 2 : 1) + 6, p.Height + (free ? 20 : -12)), x = (int)p.X + (free ? 0 : 6), y = (int)p.Y + (free ? 0 : 6); x = Math.Max(R.X, Math.Min(x, R.Right - 90)); y = Math.Max(R.Y, Math.Min(y, R.Bottom - 40)); Open_(new Rectangle(x, y, Math.Min(w, R.Right - x), Math.Min(h, R.Bottom - y)), Board.Face(i.Mono, Math.Max(9, i.Size * z) * PixelForm.K), i.Text); Redraw();
        }
        void Commit()
        {
            if (editing == "" && born == null) return; string text = Typed.TrimEnd(); Item n = born, i = b.Find(editing); born = null; editing = ""; Hide(); if (Host.Fake) return;
            if (n != null) { if (text.Trim() != "") { n.Text = text; Board.Measure(n); b.Mark(); b.Items.Add(n); sel.Clear(); sel.Add(n.Id); tool = "select"; } } else if (i != null && i.Text != text) { b.Mark(); if (i.Kind == "text" && text.Trim() == "") b.Remove(new HashSet<string> { i.Id }); else { i.Text = text; Board.Grow(i); } } Redraw();
        }

        /* ---- the panel at the bottom ---- */
        void Press_(string n)
        {
            Commit(); if (n == "DIAGRAM") Ask("diagram"); else if (n == "INKY") Ask("inky"); else if (n == "ASK") { about = Meant(); if (about.Count == 0) Say("Draw something first, then ask about it."); else Ask("query"); } else if (n == "MAP") Map_(); else if (n == "DUET") Duet(); else if (n == "TASK") GiveTask(); else { string bad; plan = b.Order(Chosen(), out bad); if (bad != "") { Say(bad); return; } if (Jobs == null) return; if (Jobs.Waiting.Count + plan.Count > Queue.Max) { Say("The queue holds " + Queue.Max + " tasks at most, " + Jobs.Waiting.Count + " are waiting."); return; } if (folder == "") folder = Where(); if (!Directory.Exists(folder)) folder = ""; Ask("run"); }
        }
        List<Item> plan = new List<Item>(); string shown = "";
        void Ask(string what) { Commit(); CloseAsk(); ask = what; if (what != "run") PlaceAsk(); Redraw(); }
        void PlaceAsk() { if (ask == "run" || ask == "") return; Rectangle a = AskBox; string keep = input != null && input.Visible ? Typed : ask == "name" ? Title : ""; Open_(new Rectangle(a.X + 14, a.Y + 36, a.Width - 28, ask == "find" ? 24 : a.Height - 80), Board.Face(ask == "diagram", 14 * PixelForm.K), keep); }
        void CloseAsk() { if (ask == "") return; ask = ""; Hide(); Redraw(); }
        void DrawAsk(Graphics g)
        {
            Skin t = He.T; Rectangle a = AskBox; He.Box(g, a, t.Surface, t.Accent); string head = ask == "diagram" ? "WORDS TO DIAGRAM" : ask == "inky" ? "WHAT SHOULD INKY DRAW?" : ask == "query" ? "ASK ABOUT " + (about.Count == 1 ? "THIS" : "THESE " + about.Count + " THINGS") : ask == "find" ? "FIND ON ALL BOARDS" : ask == "name" ? "NAME OF THIS BOARD" : "RUN " + plan.Count + (plan.Count == 1 ? " TASK" : " TASKS, ONE AFTER ANOTHER"); He.Text(g, head, He.SmallB, t.Accent, a.X + 14, a.Y + 10);
            if (ask == "run") { Hit h = Host.Find("where"); He.Text(g, "IN", He.SmallB, t.Accent, a.X + 14, a.Y + 36); He.Text(g, folder == "" ? "Choose a folder" : Folders.Tail(folder, He.Small, a.Width - 60), He.Small, h != null && Host.Hot(h) ? t.Accent : t.Fg, a.X + 38, a.Y + 36); for (int i = 0; i < Math.Min(5, plan.Count); i++) He.Text(g, He.Fit(i == 4 && plan.Count > 5 ? "and " + (plan.Count - 4) + " more" : (i + 1) + "  " + Regex.Replace(plan[i].Text, @"\s+", " "), He.Prose, a.Width - 28), He.Prose, t.Fg2, a.X + 14, a.Y + 62 + i * 20); }
            else if (Host.Fake) He.Text(g, shown, He.Small, t.Fg, a.X + 14, a.Y + 38); string say = ask == "diagram" ? "Pay? -> Done: yes   Plain words go to the model." : ask == "inky" || ask == "query" ? "Goes to the model. Enter starts." : ask == "run" ? "Approvals ask you as always." : ""; He.Text(g, He.Fit(say, He.Small, a.Width - 210), He.Small, t.Fg3, a.X + 14, a.Bottom - 30); if (ask == "find") DrawFinds(g);
        }
        void PickFolder() { using (FolderBrowserDialog d = new FolderBrowserDialog { Description = "Folder for these tasks", SelectedPath = folder, ShowNewFolderButton = false }) if (d.ShowDialog(Host) == DialogResult.OK) folder = Folders.Clean(d.SelectedPath); Redraw(); }
        void Go() { string what = ask, text = Typed.Trim(); if (what == "run") { CloseAsk(); Start(); return; } if (what == "find") { if (finds.Count > 0) Reach(finds[0]); return; } if (text == "") return; CloseAsk(); if (what == "name") Rename(text); else if (what == "inky") Order_(text); else if (what == "query") Query(text); else Words(text); }
        void Rename(string n) { if (n == Title) return; Store(); string p = Free(n); try { Directory.CreateDirectory(Dir); if (file != "" && File.Exists(file)) { File.Move(file, p); Follow(file, p); } file = p; Host.Keep("board", Path.GetFileName(p)); } catch (Exception e) { Log.Write("draw name: " + e.GetType().Name); Say("The board could not be renamed."); } Redraw(); }

        /* ---- to Hermes ---- */
        void GiveTask()
        {
            List<Item> l = Chosen(); if (l.Count == 0) { Say("Draw something first."); return; } string p = ""; try { Directory.CreateDirectory(Path.Combine(Dir, "tasks")); p = Path.Combine(Dir, "tasks", "sketch-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png"); File.WriteAllBytes(p, Png(l)); } catch (Exception e) { Log.Write("draw task: " + e.GetType().Name); Say("The picture could not be saved."); return; }
            string d = b.Describe(l); Task_("Build what this sketch shows. Look at the picture first: " + p + (d == "" ? "" : "\n\nOn the sketch:\n" + d));
        }
        void Start()
        {
            string before = "", bad = ""; int n = 0; b.Mark(); string all = string.Join(" -> ", plan.Select(i => Regex.Replace(i.Text, @"\s+", " ").Trim()).ToArray()); foreach (Item q in plan) { Item i = b.Find(q.Id); if (i == null) continue; string id = Guid.NewGuid().ToString("N"); bad = Jobs.Add(i.Text.Trim() + (plan.Count == 1 ? "" : "\n\n(Step " + (n + 1) + " of " + plan.Count + " in this plan: " + all + ". Do only this step.)"), folder, id, before); if (bad != "") break; i.Chore = id; before = id; n++; } if (n == 0) b.Unmark(); Say(bad != "" ? n + " of " + plan.Count + " added. " + bad : n + (n == 1 ? " task" : " tasks") + " in the queue.");
        }
        string How(string id) { if (Host.Fake && Jobs == null) return id; if (Jobs.Now != null && Jobs.Now.Id == id) return "RUNNING"; if (Jobs.Waiting.Any(c => c.Id == id)) return "WAITING"; if (Jobs.CleanDone.Contains(id)) return "DONE"; return Jobs.Outcomes.ContainsKey(id) ? "STOPPED" : ""; }

        /* ---- Inky and the model ---- */
        const string Hand = "You are an illustrator who draws with a single ink pen. The paper is 1000 wide and 700 high, x to the right, y down. Answer with JSON only: {\"strokes\":[[[x,y],[x,y],...],...]}. Each stroke is one pen line of 2 to 40 points, in the order a person would draw: big shapes first, details last. Many points on curves, closed shapes end where they began. No text, no explanation. ";
        async Task<string> Model(string doing, string rule, object content)
        {
            CancellationTokenSource s = stop = new CancellationTokenSource(120000); busy = doing; started = clock; Redraw();
            try { AppConfig c = ConfigStore.LoadConfig(); List<Dictionary<string, object>> l = new List<Dictionary<string, object>> { new Dictionary<string, object> { { "role", "system" }, { "content", rule } }, new Dictionary<string, object> { { "role", "user" }, { "content", content } } }; ChatResult r = await ApiClient.StreamChatAsync(c, c.screenModel, l, null, s.Token, "low"); return s.IsCancellationRequested ? null : r.Text ?? ""; }
            catch (OperationCanceledException) { if (stop == s) Say("Inky took too long. Try again."); return null; } catch (Exception e) { Log.Write("draw model: " + e.GetType().Name); if (stop == s) Say("The model did not answer. Check the connection and the key in Settings."); return null; } finally { if (stop == s) { stop = null; busy = ""; } s.Dispose(); Redraw(); }
        }
        void Halt() { CancellationTokenSource s = stop; stop = null; busy = ""; if (s != null) s.Cancel(); pending.Clear(); run = 0; Redraw(); }
        async void Order_(string what) { Board on = b; string a = await Model("Inky is thinking", Hand + "Use 12 to 45 strokes. Fill the paper well, keep 40 from the edges.", "Draw: " + what); if (a == null || on != b) return; RectangleF v = View; float w = (float)Math.Min(v.Width * 0.7, v.Height * 0.7 / 0.7); RectangleF r = new RectangleF(v.X + (v.Width - w) / 2, v.Y + (v.Height - w * 0.7f) / 2, w, w * 0.7f); if (b.Items.Any(i => b.Bounds(i).IntersectsWith(r))) { RectangleF all = Everything; r.X = all.Right + 60; r.Y = all.Y + (all.Height - r.Height) / 2; Show(r, 1.5); } Lines_(a, r); }
        async void Duet()
        {
            List<Item> l = b.Items.Where(i => sel.Contains(i.Id)).ToList(); if (l.Count == 0) l = b.Items.Where(i => !i.Inky && i.Drawn).Reverse().Take(30).ToList(); if (l.Count == 0) { Say("Draw a line first, then Inky goes on."); return; } RectangleF r = Board.Around(l.Select(i => b.Bounds(i))); r.Inflate(Math.Max(60, r.Width * 0.35f), Math.Max(45, r.Height * 0.35f)); if (r.Width * 0.7f > r.Height) { float h = r.Width * 0.7f; r.Y -= (h - r.Height) / 2; r.Height = h; } else { float w = r.Height / 0.7f; r.X -= (w - r.Width) / 2; r.Width = w; }
            Board on = b; string url = "data:image/png;base64," + Convert.ToBase64String(Png(b.Items.Where(i => b.Bounds(i).IntersectsWith(r)).ToList(), r, 1000, 700)); object[] c = { new Dictionary<string, object> { { "type", "text" }, { "text", "This is the paper so far. Guess what it is becoming and add to it. Join your lines to what is there, never draw over it again." } }, new Dictionary<string, object> { { "type", "image_url" }, { "image_url", new Dictionary<string, object> { { "url", url } } } } }; string a = await Model("Inky looks at it", Hand + "You draw together with a person and take turns: add only 3 to 14 new strokes.", c); if (a != null && on == b) Lines_(a, r);
        }
        // What a question is about: the selection, else what the last loop goes around, else all that is in view.
        List<Item> about = new List<Item>();
        List<Item> Meant()
        {
            if (sel.Count > 0) return Chosen(); Item loop = b.Items.LastOrDefault(i => !i.Inky); if (loop != null && (loop.Kind == "oval" && loop.Text == "" && loop.Fill == 0 || loop.Kind == "pen" && loop.Pts.Length > 8 && Board.Dist(loop.Pts[0], loop.Pts[loop.Pts.Length - 1]) < 0.35 * Math.Max(loop.W, loop.H))) { List<Item> l = b.Items.Where(i => { RectangleF c = b.Bounds(i); return i != loop && loop.Box.Contains(new PointF(c.X + c.Width / 2, c.Y + c.Height / 2)); }).ToList(); if (l.Count > 0) { l.Add(loop); return l; } } return b.Items.Where(i => b.Bounds(i).IntersectsWith(View)).ToList();
        }
        async void Query(string question)
        {
            Board on = b; List<Item> l = about.Where(i => b.Find(i.Id) != null).ToList(); if (l.Count == 0) return; RectangleF r = Board.Around(l.Select(i => b.Bounds(i))), w = r; w.Inflate(24, 24); double k = Math.Min(2, 1400 / Math.Max(1.0, Math.Max(w.Width, w.Height))); string url = "data:image/png;base64," + Convert.ToBase64String(Png(b.Items.Where(i => b.Bounds(i).IntersectsWith(w)).ToList(), w, Math.Max(1, (int)(w.Width * k)), Math.Max(1, (int)(w.Height * k)))), words = b.Describe(l);
            object[] c = { new Dictionary<string, object> { { "type", "text" }, { "text", question + (words == "" ? "" : "\n\nThe words on it:\n" + words) } }, new Dictionary<string, object> { { "type", "image_url" }, { "image_url", new Dictionary<string, object> { { "url", url } } } } };
            string a = await Model("Reading the drawing", "You answer a question about a part of a drawing. Your answer becomes a note beside it: plain text, no Markdown, at most 70 words, in the language of the question. Say so when the drawing does not tell.", c); if (a == null || on != b) return; a = Regex.Replace(a.Trim(), @"\*\*|__|`", ""); if (a == "") { Say("There was no answer. Try other words."); return; } if (a.Length > 900) a = a.Substring(0, 897) + "...";
            Item n = new Item { Kind = "note", X = r.Right + 40, Y = r.Y, W = 280, H = 80, Size = 15, Ink = 1, Text = a, Inky = true }; Board.Grow(n); while (b.Items.Any(i => i.Shape && i.Box.IntersectsWith(n.Box))) n.Y = b.Items.Where(i => i.Shape && i.Box.IntersectsWith(n.Box)).Max(i => i.Y + i.H) + 14; b.Mark(); b.Items.Add(n); sel.Clear(); if (!View.Contains(n.Box)) Show(RectangleF.Union(r, n.Box), 1); Redraw();
        }
        async void Map_()
        {
            string root = folder != "" ? folder : Where(); using (FolderBrowserDialog d = new FolderBrowserDialog { Description = "Project to draw", SelectedPath = root, ShowNewFolderButton = false }) { if (d.ShowDialog(Host) != DialogResult.OK) return; root = d.SelectedPath; } await Chart_(root);
        }
        async Task Chart_(string root)
        {
            Board on = b; string bad = ""; List<Item> l = null; busy = "Reading the project"; started = clock; Redraw(); try { l = await Task.Run(() => Chart.Read(root, out bad)); } catch (Exception e) { Log.Write("draw map: " + e.GetType().Name); bad = "The project could not be read."; } busy = ""; Redraw(); if (on != b) return; if (bad != "") { Say(bad); return; } Put(l);
        }
        void Lines_(string answer, RectangleF r)
        {
            List<PointF[]> l = Board.Strokes(answer); if (l.Count == 0) { Say("Inky had no idea this time. Try other words."); return; } b.Mark(); string group = Guid.NewGuid().ToString("N").Substring(0, 12); foreach (PointF[] p in l) { PointF[] q = p.Select(k => new PointF(r.X + k.X / 1000 * r.Width, r.Y + k.Y / 700 * r.Height)).ToArray(); double len = 0; for (int i = 1; i < q.Length; i++) len += Board.Dist(q[i - 1], q[i]); pending.Add(new Stroke { Pts = q, Group = group, Len = len }); } run = 0; if (!Lounge.Moves) while (pending.Count > 0) Land(); Redraw();
        }
        void Land() { Stroke s = pending[0]; pending.RemoveAt(0); run = 0; b.Items.Add(new Item { Kind = "pen", Pts = s.Pts, Ink = 1, Thick = 2, Group = s.Group, Inky = true, Born = clock }.Fit()); b.Version++; fresh = clock; }
        static PointF[] Part(Stroke s, double len) { List<PointF> l = new List<PointF> { s.Pts[0] }; for (int i = 1; i < s.Pts.Length; i++) { double d = Board.Dist(s.Pts[i - 1], s.Pts[i]); if (d > len) { float f = (float)(len / d); l.Add(new PointF(s.Pts[i - 1].X + (s.Pts[i].X - s.Pts[i - 1].X) * f, s.Pts[i - 1].Y + (s.Pts[i].Y - s.Pts[i - 1].Y) * f)); break; } len -= d; l.Add(s.Pts[i]); } return l.ToArray(); }
        async void Words(string text)
        {
            if (!Board.Reads(text)) { Board on = b; string a = await Model("Inky sorts the steps", "Turn the text into a flow diagram. Answer only with lines of the form: First step -> Next step -> Last step. One line per path, at most 24 different boxes, names of at most 6 words, exactly the same name for the same box. End a decision with a question mark and name its branches like this: Paid? -> Send receipt: yes. Use the language of the text.", text); if (a == null || on != b) return; text = a; } Place(text);
        }
        void Place(string text)
        {
            string bad; List<Item> l = Board.Diagram(text, out bad); if (bad != "") { Say(bad); return; } Put(l);
        }
        void Put(List<Item> l)
        {
            RectangleF r = Board.Around(l.Where(i => !i.Linear).Select(i => i.Box)), v = View, all = Everything; double dx = v.X + v.Width / 2 - r.X - r.Width / 2, dy = v.Y + v.Height / 2 - r.Y - r.Height / 2; if (b.Items.Count > 0) { dx = all.X - r.X; dy = all.Bottom + 70 - r.Y; } b.Mark(); foreach (Item i in l.OrderBy(i => i.Linear ? 0 : 1)) { i.Move(dx, dy); b.Items.Add(i); }   // arrows behind, so that none crosses a word
            sel.Clear(); r.Offset((float)dx, (float)dy); Show(r, 1); Redraw();
        }

        /* ---- clipboard and keys ---- */
        void Copy_() { List<Item> l = b.Items.Where(i => sel.Contains(i.Id)).ToList(); if (l.Count == 0) return; try { Clipboard.SetText(b.Save(l)); Say(l.Count + " copied."); } catch (System.Runtime.InteropServices.ExternalException) { Say("The clipboard is in use. Try again."); } }
        void Paste()
        {
            try
            {
                Point at = R.Contains(Host.Mouse) ? Host.Mouse : new Point(R.X + R.Width / 2, R.Y + R.Height / 2); PointF w = World(at); if (Clipboard.ContainsImage()) { using (Image m = Clipboard.GetImage()) if (m != null) AddPic(m, w); return; } if (!Clipboard.ContainsText()) return; string s = Clipboard.GetText().Replace("\r", ""); if (s.Length > 40000000) return;
                if (s.TrimStart().StartsWith("{") && s.Contains("\"excalidraw")) { Board n; try { n = Board.Load(s); } catch (Exception) { Say("That drawing could not be read."); return; } foreach (KeyValuePair<string, byte[]> p in n.Pics) b.Pics[p.Key] = p.Value; RectangleF r = Board.Around(n.Items.Select(i => n.Bounds(i))); b.Mark(); Add(n.Items, w.X - r.X - r.Width / 2, w.Y - r.Y - r.Height / 2); return; }
                if (s.Trim() == "") return; Item t = new Item { Kind = "text", X = w.X, Y = w.Y, Text = s.Length > 20000 ? s.Substring(0, 20000) : s.TrimEnd(), Ink = ink, Size = 18 }; Board.Measure(t); b.Mark(); b.Items.Add(t); sel.Clear(); sel.Add(t.Id); tool = "select"; Redraw();
            }
            catch (System.Runtime.InteropServices.ExternalException) { Say("The clipboard is in use. Try again."); }
        }
        void AddPic(Image m, PointF at) { double k = Math.Min(1, 1600.0 / Math.Max(m.Width, m.Height)); int w = Math.Max(1, (int)(m.Width * k)), h = Math.Max(1, (int)(m.Height * k)); byte[] d; using (Bitmap c = new Bitmap(w, h)) using (MemoryStream s = new MemoryStream()) { using (Graphics g = Graphics.FromImage(c)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(m, 0, 0, w, h); } c.Save(s, ImageFormat.Png); d = s.ToArray(); } string id = Guid.NewGuid().ToString("N"); b.Mark(); b.Pics[id] = d; double q = Math.Min(1, 520.0 / w); Item i = new Item { Kind = "image", Pic = id, W = w * q, H = h * q, X = at.X - w * q / 2, Y = at.Y - h * q / 2 }; b.Items.Add(i); sel.Clear(); sel.Add(i.Id); tool = "select"; Redraw(); }
        // Copies with names of their own; arrows and groups among them stay together.
        void Add(List<Item> l, double dx, double dy) { Dictionary<string, string> id = new Dictionary<string, string>(), gr = new Dictionary<string, string>(); List<Item> n = new List<Item>(); foreach (Item i in l) { Item c = i.Twin(); id[i.Id] = c.Id; c.Chore = ""; if (c.Group != "") { if (!gr.ContainsKey(c.Group)) gr[c.Group] = Guid.NewGuid().ToString("N").Substring(0, 12); c.Group = gr[c.Group]; } n.Add(c); } string v; foreach (Item c in n) { c.From = id.TryGetValue(c.From, out v) ? v : ""; c.To = id.TryGetValue(c.To, out v) ? v : ""; c.Move(dx, dy); } b.Items.AddRange(n); b.Version++; sel.Clear(); n.ForEach(c => sel.Add(c.Id)); tool = "select"; Redraw(); }
        public override bool Key(Keys k)
        {
            if (input != null && input.Visible) { if (k == Keys.Escape) { if (ask != "") CloseAsk(); else Commit(); return true; } if (k == (Keys.Control | Keys.Enter) || k == Keys.Enter && (ask == "inky" || ask == "name" || ask == "query" || ask == "find")) { if (ask != "") Go(); else Commit(); return true; } if (k == (Keys.Control | Keys.A)) { input.SelectAll(); return true; } return false; }
            if (KeyShelf(k)) return true; if (KeyMore(k)) return true;
            if (ask == "run") { if (k == Keys.Escape) { CloseAsk(); return true; } return false; } if (k == Keys.Escape) { if (act != "") { act = ""; draft = null; trail.Clear(); gone.Clear(); } else if (busy != "" || pending.Count > 0) Halt(); else if (sel.Count > 0) sel.Clear(); else if (tool != "select") tool = "select"; else return false; Redraw(); return true; } if (act != "") return k != Keys.Space;
            if (k == Keys.Space) { space = true; return true; } if (k == (Keys.Control | Keys.Z)) { Step_(true); return true; } if (k == (Keys.Control | Keys.Y) || k == (Keys.Control | Keys.Shift | Keys.Z)) { Step_(false); return true; } if (k == (Keys.Control | Keys.V)) { Paste(); return true; } if (k == (Keys.Control | Keys.A)) { b.Items.ForEach(i => sel.Add(i.Id)); tool = "select"; Redraw(); return true; } if (k == (Keys.Control | Keys.D0)) { Show(Everything, 1); return true; }
            if (sel.Count > 0)
            {
                if (k == (Keys.Control | Keys.C)) { Copy_(); return true; } if (k == Keys.Delete || k == Keys.Back || k == (Keys.Control | Keys.X)) { if (k == (Keys.Control | Keys.X)) Copy_(); else Wipe(b.Items.Where(i => sel.Contains(i.Id))); b.Mark(); b.Remove(new HashSet<string>(sel)); sel.Clear(); Redraw(); return true; } if (k == (Keys.Control | Keys.D)) { List<Item> l = b.Items.Where(i => sel.Contains(i.Id)).ToList(); b.Mark(); Add(l, 24, 24); return true; }
                if (k == (Keys.Control | Keys.G)) { List<Item> l = b.Items.Where(i => sel.Contains(i.Id)).ToList(); bool one = l[0].Group != "" && l.All(i => i.Group == l[0].Group); string n = one ? "" : Guid.NewGuid().ToString("N").Substring(0, 12); b.Mark(); l.ForEach(i => i.Group = n); Say(one ? "Group opened." : "Grouped."); return true; }
                int far = (k & Keys.Shift) != 0 ? 20 : 4; Keys c = k & Keys.KeyCode; int dx = c == Keys.Left ? -far : c == Keys.Right ? far : 0, dy = c == Keys.Up ? -far : c == Keys.Down ? far : 0; if (dx != 0 || dy != 0) { if (!Host.Repeat) b.Mark(); foreach (Item i in b.Items) if (sel.Contains(i.Id)) i.Move(dx, dy); b.Version++; Redraw(); return true; }
            }
            if (k >= Keys.A && k <= Keys.Z) { int i = keys.IndexOf((char)('A' + (k - Keys.A))); if (i >= 0) { Pick(tools[i]); return true; } } return false;
        }
        public override void KeyUp(Keys k) { if (k == Keys.Space) space = false; }
        public override void Step(double dt)
        {
            clock += dt; StepMore(dt); if (fly) { z = He.Ease(z, tz, 9, dt); cx = He.Ease(cx, tx, 9, dt); cy = He.Ease(cy, ty, 9, dt); if (Math.Abs(z - tz) < 0.002 && Math.Abs(cx - tx) * z < 0.5 && Math.Abs(cy - ty) * z < 0.5) { z = tz; cx = tx; cy = ty; fly = false; } }
            if (pending.Count > 0) { run += dt * 950 / Math.Max(0.4, Math.Min(2, z)); while (pending.Count > 0 && run >= pending[0].Len) { double over = run - pending[0].Len; Land(); run = Math.Max(0, over - 24); } }
            if (ask == "find" && !Host.Fake) Look(); if (Back_) return; if (b.Version != saved && dirty < 0) dirty = clock; if (dirty >= 0 && clock - dirty > 1.5 && act == "" && pending.Count == 0) { dirty = clock; Store(); if (b.Version == saved) dirty = -1; }
        }

        /* ---- pictures and tests ---- */
        public override void Demo(string s)
        {
            clock = 5; if (s == "empty") return; if (s == "past") { Demo("board"); today = b; hx = cx; hy = cy; hz = z; past = Enumerable.Range(0, 46).Select(i => new Finder.Past { At = DateTime.Today.AddDays(-1).AddHours(9 + i * 0.4), Items = 2 + i / 3 + i % 5 }).ToList(); then = 31; return; } if (s == "find") { Demo("board"); ask = "find"; shown = looked = "refund"; finds = new[] { "Ask the shop how long a refund may take", "Refund twice? Never.", "Refund", "The refund goes to the same card" }.Select((x, i) => new Finder.Find { Board = i < 2 ? "Order flow" : "Payments", Text = x, Id = "x", File = "" }).ToList(); return; } if (s == "show" || s == "laser" || s == "wipe") { Demo("board"); if (s == "show") { Present(); Turn(1); Turn(1); } if (s == "wipe") { bool m = PixelForm.Motion; PixelForm.Motion = true; Wipe(b.Items.Where(i => i.Kind == "oval" || i.Kind == "note")); PixelForm.Motion = m; clock += 0.36; } else for (int i = 0; i < 40; i++) beam.Add(new Spark { P = new PointF((float)(cx + (R.Width * 0.4 + Math.Cos(i * 0.17) * 90) / z), (float)(cy + (R.Height * 0.5 + Math.Sin(i * 0.17) * 60) / z)), At = clock - (40 - i) * 0.024, First = i == 0 }); return; } Place("(Order comes in) -> Check stock -> In stock? -> Pack it: yes -> Send receipt -> (Done)\nIn stock? -> Ask supplier: no -> Check stock"); fill = 0; List<Item> l = b.Items.Where(i => i.Shape).ToList(); l[1].Chore = "DONE"; l[3].Chore = "RUNNING"; l[4].Chore = "WAITING"; RectangleF all = Everything;
            Item n = new Item { Kind = "note", X = all.X + 20, Y = all.Y - 170, W = 190, H = 96, Text = "Ask the shop how long a refund may take", Size = 16, Ink = 2 }; b.Items.Add(n); Item t = new Item { Kind = "text", X = all.X + 260, Y = all.Y - 160, Text = "Order flow, second try", Size = 30 }; Board.Measure(t); b.Items.Add(t); b.Items.Add(new Item { Kind = "pen", Ink = 1, Thick = 2, Pts = Enumerable.Range(0, 60).Select(i => new PointF((float)(all.X + 262 + i * 5), (float)(all.Y - 112 + 5 * Math.Sin(i * 0.5)))).ToArray() }.Fit()); b.Items.Add(new Item { Kind = "oval", X = all.Right - 170, Y = all.Y - 180, W = 120, H = 90, Fill = 2, Ink = 3, Text = "Idea", Size = 18 }); b.Version++; Show(Everything, 1); if (s == "select") { sel.Add(n.Id); sel.Add(t.Id); } if (s == "ask") { ask = "inky"; shown = "a cat astronaut with a small flag"; } if (s == "run") { plan = l.Where(i => i.Kind == "box").ToList(); folder = "C:\\projects\\shop"; ask = "run"; } if (s == "think") { busy = "Inky is thinking"; started = 0; }
        }
        public static void Tests(Action<string, bool> Is)
        {
            using (Lounge h = new Lounge(true))
            {
                Sketch s = h.Modes.OfType<Sketch>().FirstOrDefault(); if (s == null) { Is("draw: the page is there", false); return; } Point o = new Point(s.R.X + 300, s.R.Y + 200); Func<int, int, Point> P = (x, y) => new Point(o.X + x, o.Y + y); s.tidy = false; Action<string, Point, Point> pull = (t, a, c) => { s.Pick(t); s.clicked = DateTime.MinValue; s.Press(a, MouseButtons.Left); for (int i = 1; i <= 10; i++) s.Drag(new Point(a.X + (c.X - a.X) * i / 10, a.Y + (c.Y - a.Y) * i / 10)); s.Release(c, MouseButtons.Left); };
                pull("box", P(0, 0), P(100, 60)); pull("oval", P(220, 0), P(320, 60)); pull("arrow", P(50, 30), P(270, 30)); Is("draw: a box, an oval and an arrow that holds both", s.b.Items.Count == 3 && s.b.Items[0].W == 100 && s.b.Items[2].From == s.b.Items[0].Id && s.b.Items[2].To == s.b.Items[1].Id && s.tool == "select");
                float x0 = s.b.Ends(s.b.Items[2])[1].X; pull("select", P(270, 0), P(310, 100)); Is("draw: a moved oval takes its arrow along", Math.Abs(s.b.Items[1].X - s.World(P(260, 100)).X) < 1 && s.b.Ends(s.b.Items[2])[1].X != x0); s.Step_(true); Is("draw: undo puts it back", Math.Abs(s.b.Ends(s.b.Items[2])[1].X - x0) < 0.01);
                pull("pen", P(0, 150), P(90, 170)); s.tidy = true; pull("pen", P(0, 190), P(190, 194)); Is("draw: tidy makes a line of a stroke, without it the stroke stays", s.b.Items[3].Kind == "pen" && s.b.Items[4].Kind == "line"); pull("erase", P(45, 140), P(45, 200)); Is("draw: the eraser takes what it touches", s.b.Items.Count == 3);
                PointF w = s.World(P(10, 10)); s.Zoom(2, P(10, 10)); PointF w2 = s.World(P(10, 10)); Is("draw: zoom stays under the mouse", Math.Abs(w.X - w2.X) < 0.01 && Math.Abs(w.Y - w2.Y) < 0.01); s.Zoom(0.5, P(10, 10));
                s.sel.Clear(); s.Key(Keys.Control | Keys.A); s.Key(Keys.Control | Keys.D); Item cp = s.b.Items.Last(i => i.Kind == "arrow"); Is("draw: a copy has arrows of its own", s.b.Items.Count == 6 && cp.From == s.b.Items[3].Id && cp.To == s.b.Items[4].Id); s.Key(Keys.Delete); Is("draw: delete", s.b.Items.Count == 3);
                s.Take(new Board(), ""); s.Place("Read the code -> Write the test\nWrite the test -> Fix it"); List<string> ran = new List<string>(), after = new List<string>(); Queue q = new Queue(""); q.Paused = true; s.Jobs = q; s.folder = "C:\\x"; string bad; s.plan = s.b.Order(s.Chosen(), out bad); s.Start(); Is("draw: a diagram becomes tasks in the order of its arrows", bad == "" && q.Waiting.Count == 3 && q.Waiting[0].Text.StartsWith("Read the code") && q.Waiting[2].Text.StartsWith("Fix it") && q.Waiting[1].AfterId == q.Waiting[0].Id && q.Waiting[2].AfterId == q.Waiting[1].Id && s.How(s.b.Items.First(i => i.Shape).Chore) == "WAITING");
                s.Take(new Board(), ""); s.Place("A -> B"); Item far = s.b.Items.First(i => i.Text == "B"), ring = new Item { Kind = "oval", X = far.X - 12, Y = far.Y - 12, W = far.W + 24, H = far.H + 24 }; s.b.Items.Add(ring); List<Item> m0 = s.Meant(); Is("draw: a loop chooses what is inside it", m0.Contains(far) && m0.Contains(ring) && !m0.Any(i => i.Text == "A")); s.sel.Add(s.b.Items.First(i => i.Text == "A").Id); Is("draw: a selection comes first", s.Meant().Count == 1); s.sel.Clear();
                TestMore(s, Is); int n = s.b.Items.Count; s.Lines_("{\"strokes\":[[[0,0],[500,350]],[[10,10],[90,90],[10,90]]]}", new RectangleF(0, 0, 1000, 700)); for (int i = 0; i < 300 && s.pending.Count > 0; i++) s.Step(0.03); Is("draw: Inky's strokes land one after another, one undo takes them all", s.b.Items.Count == n + 2 && s.b.Items[n].Inky && s.b.Undo() && s.b.Items.Count == n);
                using (Bitmap m = new Bitmap(900, 700)) using (Graphics g = Graphics.FromImage(m)) foreach (string d in new[] { "empty", "board", "select", "ask", "run", "think", "show", "laser", "wipe", "find", "past" }) { s.Take(new Board(), ""); s.ask = s.busy = ""; s.show = -1; s.then = -1; s.today = null; s.Jobs = null; s.Demo(d); s.Draw(g); } Is("draw: every state can be drawn", true); s.Shut();
            }
        }
    }
}
