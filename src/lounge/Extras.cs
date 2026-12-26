using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // A part of the screen, chosen by hand. The picture is taken first, so what is cut is what was seen.
    class Snip : Form
    {
        readonly Bitmap full; Point a, b; bool down; public Rectangle Cut; readonly Bitmap dim;
        public Snip(Bitmap full, Rectangle at)
        {
            this.full = full; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false; TopMost = true; DoubleBuffered = true; KeyPreview = true; Bounds = at; Cursor = Cursors.Cross; Text = "Choose a part of the screen";
            dim = new Bitmap(full.Width, full.Height, PixelFormat.Format32bppPArgb); using (Graphics g = Graphics.FromImage(dim)) using (SolidBrush s = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) { g.DrawImage(full, 0, 0, full.Width, full.Height); g.FillRectangle(s, 0, 0, full.Width, full.Height); }
        }
        public static Rectangle Span(Point a, Point b, Size most) { return Rectangle.Intersect(new Rectangle(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)), new Rectangle(Point.Empty, most)); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button != MouseButtons.Left) { Close(); return; } down = true; a = b = e.Location; Invalidate(); }
        protected override void OnMouseMove(MouseEventArgs e) { if (!down) return; b = e.Location; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { if (!down) return; down = false; b = e.Location; Rectangle r = Span(a, b, full.Size); if (r.Width > 4 && r.Height > 4) Cut = r; Close(); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (!down && Visible) Close(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.CompositingMode = CompositingMode.SourceCopy; g.InterpolationMode = InterpolationMode.NearestNeighbor; g.DrawImage(dim, 0, 0, dim.Width, dim.Height); Rectangle r = down ? Span(a, b, full.Size) : Rectangle.Empty; if (r.Width > 0 && r.Height > 0) g.DrawImage(full, r, r, GraphicsUnit.Pixel); g.CompositingMode = CompositingMode.SourceOver; int k = PixelForm.K;
            if (down) { using (Pen p = new Pen(He.T.Accent, k)) g.DrawRectangle(p, r); } else { string s = "Drag over a part of the screen. Esc cancels."; GraphicsState st = g.Save(); g.ScaleTransform(k, k); float w = He.Width(s, He.Prose) + 28, x = (Width / k - w) / 2; He.Box(g, new Rectangle((int)x, 40, (int)w, 32), He.T.Bg, He.T.Accent); He.Text(g, s, He.Prose, He.T.Fg, x + 14, 47); g.Restore(st); }
        }
        protected override void Dispose(bool all) { if (all) dim.Dispose(); base.Dispose(all); }
    }

    // The rest of the DRAW page: a part of the screen, a spoken note, the laser, the show, and where erased ink goes.
    partial class Sketch
    {
        bool Busy_ { get { return mic != null || beam.Count > 0 || drops.Count > 0 || show >= 0 && Lounge.Moves && Far(spot, aim) > 1; } }
        void MoreMenu()
        {
            Commit(); ContextMenuStrip m = new ContextMenuStrip(); Action<string, string, bool, Action> add = (s, key, on, go) => m.Items.Add(new ToolStripMenuItem(s, null, delegate { go(); }) { ShortcutKeyDisplayString = key, Enabled = on });
            add("Part of the screen", "S", true, Snip_); add(mic == null ? "Spoken note" : "Write down what I said", "M", busy == "", Speak); m.Items.Add(new ToolStripSeparator()); add("Laser", "K", true, delegate { Pick("laser"); }); add("Present", "F5", b.Items.Count > 0, Present); m.Show(Cursor.Position);
        }

        /* ---- a part of the screen ---- */
        async void Snip_()
        {
            Commit(); Screen on = Screen.FromControl(Host); Rectangle at = on.Bounds; Host.Away(); await Task.Delay(260); Bitmap part = null;
            try { using (Bitmap full = new Bitmap(at.Width, at.Height, PixelFormat.Format24bppRgb)) { using (Graphics g = Graphics.FromImage(full)) g.CopyFromScreen(at.Location, Point.Empty, at.Size); using (Snip s = new Snip(full, at)) { s.ShowDialog(); if (s.Cut.Width > 0) part = full.Clone(s.Cut, PixelFormat.Format24bppRgb); } } }
            catch (Exception e) { Log.Write("draw snip: " + e.GetType().Name); Say("The screen could not be copied."); }
            if (Host.IsDisposed) { if (part != null) part.Dispose(); return; } Host.Open(); Host.Go(Name); if (part == null) return; using (part) AddPic(part, new PointF((float)(cx + R.Width / z / 2), (float)(cy + R.Height / z / 2))); Say("Only on this board. It leaves the computer when you press ASK, DUET or TASK.");
        }

        /* ---- a spoken note ---- */
        Mic mic;
        async void Speak()
        {
            if (mic == null) { if (busy != "" || Host.Fake) return; mic = new Mic(); string bad = mic.Start(); if (bad != "") { mic = null; Say(bad); } Redraw(); return; }
            Mic m = mic; mic = null; byte[] wav = m.Stop(); if (m.Seconds < 0.4 || m.Peak < 0.12) { Say("I heard nothing. Is the right microphone on?"); return; } Board on = b; busy = "Writing it down"; started = clock; Redraw(); string text = "", wrong = "";
            try { text = await Voice.Hear(wav); } catch (InvalidOperationException e) { wrong = e.Message; } catch (Exception e) { Log.Write("draw voice: " + e.GetType().Name); wrong = "The words could not be written down."; } if (busy == "Writing it down") busy = ""; Redraw(); if (wrong != "") { Say(wrong); return; } if (on == b) Noted(text);
        }
        void Noted(string text)
        {
            Item n = new Item { Kind = "note", W = 240, H = 80, Size = 16, Ink = ink, Text = text }; Board.Grow(n); n.X = cx + R.Width / z / 2 - n.W / 2; n.Y = cy + R.Height / z / 2 - n.H / 2; for (int i = 0; i < 40 && b.Items.Any(q => q.Shape && q.Box.IntersectsWith(n.Box)); i++) n.Y = b.Items.Where(q => q.Shape && q.Box.IntersectsWith(n.Box)).Max(q => q.Y + q.H) + 14; b.Mark(); b.Items.Add(n); sel.Clear(); sel.Add(n.Id); tool = "select"; if (!View.Contains(n.Box)) Show(n.Box, z); Redraw();
        }
        void Mute() { if (mic != null) { mic.Dispose(); mic = null; } }
        void DrawMic(Graphics g)
        {
            if (mic == null) return; Skin t = He.T; Rectangle r = new Rectangle(R.X + R.Width / 2 - 150, R.Y + 50, 240, 24); He.Box(g, r, t.Surface, t.Tension); He.Fill(g, t.Tension, r.X + 10, r.Y + 9, 6, 6); He.Text(g, (int)mic.Seconds + " s", He.Small, t.Fg, r.X + 24, r.Y + 5); List<double> l = mic.Levels; for (int i = 0; i < 40; i++) { int n = l.Count - 40 + i; double v = n < 0 ? 0 : l[n]; int h = Math.Max(1, (int)(v * 16)); He.Fill(g, v > 0.12 ? t.Accent : t.Strong, r.X + 64 + i * 4, r.Y + 12 - h / 2, 2, h); }
        }

        /* ---- laser ---- */
        struct Spark { public PointF P; public double At; public bool First; } readonly List<Spark> beam = new List<Spark>(); const double Glow = 1.1;
        void DrawBeam(Graphics g)
        {
            for (int i = 1; i < beam.Count; i++) { if (beam[i].First) continue; double k = 1 - (clock - beam[i].At) / Glow; if (k <= 0) continue; using (Pen p = Nib(He.A(He.T.Tension, 0.25 * k), (3 + 9 * k) / z)) g.DrawLine(p, beam[i - 1].P, beam[i].P); using (Pen p = Nib(He.A(He.Mix(He.T.Tension, Color.White, 0.45 * k), k), (1 + 2 * k) / z)) g.DrawLine(p, beam[i - 1].P, beam[i].P); }
            if (beam.Count > 0 && act == "laser") { PointF e = beam[beam.Count - 1].P; float s = (float)(4 / z); using (SolidBrush q = new SolidBrush(Color.White)) g.FillEllipse(q, e.X - s / 2, e.Y - s / 2, s, s); }
        }

        /* ---- erased ink goes back to Inky ---- */
        class Drop { public PointF P; public double Late; public Color C; } readonly List<Drop> drops = new List<Drop>(); double wiped = -9;
        void Wipe(IEnumerable<Item> l)
        {
            if (!Lounge.Moves) return; drops.Clear(); wiped = clock; List<Item> all = l.ToList(); int each = Math.Max(4, 180 / Math.Max(1, all.Count)), n = 0; foreach (Item i in all.Take(45))
            {
                PointF[] p; if (i.Drawn) p = i.Linear ? b.Ends(i) : i.Pts; else { RectangleF r = i.Box; p = new[] { r.Location, new PointF(r.Right, r.Y), new PointF(r.Right, r.Bottom), new PointF(r.X, r.Bottom), r.Location }; } double len = 0; for (int k = 1; k < p.Length; k++) len += Board.Dist(p[k - 1], p[k]);
                int many = (int)Math.Max(2, Math.Min(Math.Min(each, 40), len * z / 9)); for (int k = 0; k < many; k++, n++) drops.Add(new Drop { P = Part(new Stroke { Pts = p }, len * k / many).Last(), C = Tone(i.Ink), Late = n * 37 % 100 / 100.0 * 0.22 });
            }
        }
        void DrawDrops(Graphics g)
        {
            Hit h = Host.Find("INKY"); PointF to = h == null ? new PointF(R.Right - 180, R.Bottom - 20) : new PointF(h.R.X + h.R.Width / 2f, h.R.Y + 4); foreach (Drop d in drops) { double u = (clock - wiped - d.Late) / 0.42; if (u >= 1) continue; u = Math.Max(0, u); double e = u * u, a = Math.Sin(u * Math.PI) * -46; PointF p = Page(d.P); float x = (float)(p.X + (to.X - p.X) * e), y = (float)(p.Y + (to.Y - p.Y) * e * e + a), s = (float)(4.5 - 2.5 * u); using (SolidBrush q = new SolidBrush(d.C)) g.FillEllipse(q, x - s / 2, y - s / 2, s, s); }
        }

        /* ---- the show ---- */
        // Frames first: an empty box with things in it is one picture. Without frames every shape is one, in the order of the arrows.
        int show = -1; List<RectangleF> scenes = new List<RectangleF>(); RectangleF spot, aim; double bx, by, bz; string back = "select";
        public static List<RectangleF> Scenes(Board b)
        {
            List<Item> frames = b.Items.Where(f => f.Kind == "box" && f.Text == "" && b.Items.Any(i => i != f && f.Box.Contains(b.Bounds(i)))).ToList(); if (frames.Count > 0) return Rows(frames.Select(f => f.Box).ToList()); List<Item> l = b.Items.Where(i => i.Shape).ToList(); if (l.Count > 0) { List<Item> o = Walk(b, l); List<RectangleF> s = o.Select(i => i.Box).ToList(); s.AddRange(Rows(l.Except(o).Select(i => i.Box).ToList())); return s; }
            return b.Items.Count == 0 ? new List<RectangleF>() : new List<RectangleF> { Board.Around(b.Items.Select(i => b.Bounds(i))) };
        }
        // From each beginning along its arrows, one branch after the other; a way back is not walked twice.
        static List<Item> Walk(Board b, List<Item> l)
        {
            List<Item> arrows = b.Items.Where(a => a.Kind == "arrow" && a.From != a.To && l.Any(i => i.Id == a.From) && l.Any(i => i.Id == a.To)).ToList(), o = new List<Item>(); HashSet<string> seen = new HashSet<string>(); List<Item> linked = l.Where(i => arrows.Any(a => a.From == i.Id || a.To == i.Id)).ToList();
            Action<Item> from = start => { Stack<Item> todo = new Stack<Item>(); todo.Push(start); while (todo.Count > 0) { Item i = todo.Pop(); if (!seen.Add(i.Id)) continue; o.Add(i); foreach (Item a in arrows.Where(a => a.From == i.Id).Reverse()) todo.Push(l.First(q => q.Id == a.To)); } };
            foreach (Item i in linked.Where(i => !arrows.Any(a => a.To == i.Id)).OrderBy(i => i.Y).ThenBy(i => i.X)) from(i); foreach (Item i in linked) from(i); return o;
        }
        // As one reads: what overlaps in height by half is one row.
        static List<RectangleF> Rows(List<RectangleF> l) { List<RectangleF> o = new List<RectangleF>(); l = l.OrderBy(r => r.Y).ToList(); while (l.Count > 0) { RectangleF top = l[0]; List<RectangleF> row = l.Where(r => Math.Min(r.Bottom, top.Bottom) - Math.Max(r.Y, top.Y) > 0.5 * Math.Min(r.Height, top.Height)).OrderBy(r => r.X).ToList(); o.AddRange(row); l = l.Except(row).ToList(); if (row.Count == 0) { o.Add(top); l.Remove(top); } } return o; }
        void Present() { Commit(); CloseAsk(); scenes = Scenes(b); if (scenes.Count == 0) { Say("There is nothing to show yet."); return; } bx = cx; by = cy; bz = z; back = tool == "laser" ? "select" : tool; sel.Clear(); show = 0; spot = View; Scene(); }
        void Scene() { aim = scenes[show]; aim.Inflate(18, 18); if (!Lounge.Moves || Host.Fake) spot = aim; Show(aim, 1.8); Redraw(); }
        void Turn(int d) { if (show < 0) return; int n = show + d; if (n < 0) return; if (n >= scenes.Count) { Final(); return; } show = n; Scene(); }
        void Final() { if (show < 0) return; show = -1; act = ""; beam.Clear(); tool = back; tx = bx; ty = by; tz = bz; fly = true; if (!Lounge.Moves || Host.Fake) { cx = tx; cy = ty; z = tz; fly = false; } Redraw(); }
        void LayShow(List<Hit> hits) { int y = R.Bottom - 34; hits.Add(new Hit { R = new Rectangle(R.Right - 52, y, 42, 24), Label = "END", Name = "End the show (Esc)", Do = Final }); hits.Add(new Hit { R = new Rectangle(R.Right - 104, y, 48, 24), Label = "NEXT", Name = "Next (click, Space, right)", Do = delegate { Turn(1); } }); hits.Add(new Hit { R = new Rectangle(R.Right - 160, y, 52, 24), Label = "BACK", Name = "Back (left)", Off = show == 0, Do = delegate { Turn(-1); } }); }
        void DrawShow(Graphics g)
        {
            Skin t = He.T; RectangleF r = Page(spot); using (SolidBrush s = new SolidBrush(He.A(t.Bg, 0.66))) { float l = Math.Max(R.X, r.X), u = Math.Max(R.Y, r.Y), e = Math.Min(R.Right, r.Right), d = Math.Min(R.Bottom, r.Bottom); if (e <= l || d <= u) g.FillRectangle(s, R); else { g.FillRectangle(s, R.X, R.Y, R.Width, u - R.Y); g.FillRectangle(s, R.X, d, R.Width, R.Bottom - d); g.FillRectangle(s, R.X, u, l - R.X, d - u); g.FillRectangle(s, e, u, R.Right - e, d - u); } }
            GraphicsState st = g.Save(); Smooth(g); g.SetClip(R, CombineMode.Intersect); g.TranslateTransform(R.X, R.Y); g.ScaleTransform((float)z, (float)z); g.TranslateTransform((float)-cx, (float)-cy); DrawBeam(g); g.Restore(st);
            string n = show + 1 + " / " + scenes.Count; He.Fill(g, He.A(t.Strong, 0.6), R.X, R.Bottom - 2, R.Width, 2); He.Fill(g, t.Accent, R.X, R.Bottom - 2, R.Width * (show + 1) / (float)scenes.Count, 2); He.Text(g, n, He.SmallB, t.Fg2, R.Right - 172 - He.Width(n, He.SmallB), R.Bottom - 29); foreach (string b_ in new[] { "BACK", "NEXT", "END" }) { Hit h = Host.Find(b_); if (h != null) Host.Btn(g, h); }
        }
        static double Far(RectangleF a, RectangleF c) { return Math.Abs(a.X - c.X) + Math.Abs(a.Y - c.Y) + Math.Abs(a.Right - c.Right) + Math.Abs(a.Bottom - c.Bottom); }

        /* ---- shared ---- */
        bool KeyMore(Keys k)
        {
            if (show >= 0) { if (k == Keys.Escape || k == Keys.F5) Final(); else if (k == Keys.Right || k == Keys.Down || k == Keys.Space || k == Keys.PageDown || k == Keys.Enter) { if (!Host.Repeat) Turn(1); } else if (k == Keys.Left || k == Keys.Up || k == Keys.PageUp || k == Keys.Back) { if (!Host.Repeat) Turn(-1); } else return false; return true; }
            if (act != "" || Host.Repeat) return false; if (k == Keys.Escape && mic != null) { Mute(); Say("Nothing was kept."); return true; } if (k == Keys.F5) { Present(); return true; } if (k == Keys.S) { Snip_(); return true; } if (k == Keys.M) { Speak(); return true; } if (k == Keys.K) { Pick("laser"); return true; } return false;
        }
        void StepMore(double dt)
        {
            if (mic != null) { mic.Pump(); if (mic.Seconds >= Mic.Limit) Speak(); } beam.RemoveAll(s => clock - s.At > Glow); if (drops.Count > 0 && clock - wiped > 0.66) drops.Clear();
            if (show >= 0) { Func<float, float, float> to = (a, c) => (float)He.Ease(a, c, 9, dt); spot = RectangleF.FromLTRB(to(spot.X, aim.X), to(spot.Y, aim.Y), to(spot.Right, aim.Right), to(spot.Bottom, aim.Bottom)); if (Far(spot, aim) <= 1) spot = aim; }
        }
        static void TestMore(Sketch s, Action<string, bool> Is)
        {
            TestShelf(s, Is); Is("snip: the part chosen, whichever way it was dragged", Snip.Span(new Point(90, 80), new Point(10, 20), new Size(70, 100)) == new Rectangle(10, 20, 60, 60));
            s.Take(new Board(), ""); s.Place("A -> B -> C"); List<RectangleF> l = Scenes(s.b); Func<string, RectangleF> at = n => s.b.Items.First(i => i.Text == n).Box; Is("show: along the arrows", l.Count == 3 && l[0] == at("A") && l[2] == at("C")); RectangleF a = at("B"); a.Inflate(12, 12); s.b.Items.Add(new Item { Kind = "box", X = a.X, Y = a.Y, W = a.Width, H = a.Height }); Is("show: a frame around things is one picture", Scenes(s.b).Count == 1 && Scenes(s.b)[0].Contains(at("B"))); s.b.Items.RemoveAt(s.b.Items.Count - 1);
            { Board loop = new Board(); string bad; loop.Items = Board.Diagram("A -> B -> C? -> D: yes -> E\nC? -> F: no -> B", out bad); List<RectangleF> w = Scenes(loop); Is("show: a way back does not mix up the order", string.Concat(w.Select(r => loop.Items.First(i => i.Shape && i.Box == r).Text[0].ToString()).ToArray()) == "ABCDEF"); }
            double x = s.cx, y = s.cy, z0 = s.z; s.Key(Keys.F5); bool on = s.show == 0; s.Key(Keys.Space); s.Press(new Point(s.R.X + 200, s.R.Y + 200), MouseButtons.Left); s.Release(new Point(s.R.X + 200, s.R.Y + 200), MouseButtons.Left); bool third = s.show == 2; s.Key(Keys.Left); bool second = s.show == 1; s.Key(Keys.Right); s.Key(Keys.Right); Is("show: forward, back, and at the end the old view", on && third && second && s.show < 0 && s.cx == x && s.cy == y && s.z == z0);
            int n0 = s.b.Items.Count, v0 = s.b.Version; s.Key(Keys.K); s.Press(new Point(s.R.X + 200, s.R.Y + 200), MouseButtons.Left); for (int i = 0; i < 20; i++) s.Drag(new Point(s.R.X + 200 + i * 6, s.R.Y + 200)); s.Release(new Point(s.R.X + 320, s.R.Y + 200), MouseButtons.Left); bool lit = s.beam.Count > 5; for (int i = 0; i < 60; i++) s.Step(0.03); Is("laser: it glows, fades, and leaves nothing on the board", lit && s.beam.Count == 0 && s.b.Items.Count == n0 && s.b.Version == v0); s.Key(Keys.Escape); Is("laser: Esc puts it away", s.tool == "select");
            s.Noted("one two three"); s.Noted("four"); List<Item> notes = s.b.Items.Where(i => i.Kind == "note").ToList(); Is("voice: notes do not lie on anything", notes.Count == 2 && !s.b.Items.Any(i => i.Shape && i != notes[1] && i.Box.IntersectsWith(notes[1].Box)));
            bool m = PixelForm.Motion; PixelForm.Motion = true; s.sel.Clear(); s.sel.Add(notes[0].Id); s.Key(Keys.Delete); bool flew = s.drops.Count > 0; for (int i = 0; i < 30; i++) s.Step(0.03); PixelForm.Motion = false; s.sel.Add(notes[1].Id); s.Key(Keys.Delete); Is("wipe: erased ink flies and is gone, without motion at once", flew && s.drops.Count == 0 && s.b.Items.Count == n0); PixelForm.Motion = m;
        }
    }
}
