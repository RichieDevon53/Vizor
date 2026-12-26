using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // Across all boards and back in time: finding words, and looking at how a board was.
    partial class Sketch
    {
        /* ---- find ---- */
        List<Finder.Find> finds = new List<Finder.Find>(); string looked = ""; int looks; const int Rows_ = 7;
        async void Look()
        {
            string q = Typed.Trim(); if (q == looked) return; looked = q; int mine = ++looks; string dir = Dir; List<Finder.Find> l = await Task.Run(() => Finder.Search(dir, q, 40)); if (mine != looks || ask != "find") return; finds = l; Redraw();
        }
        void Seek() { Store(); finds.Clear(); looked = ""; Ask("find"); }
        Rectangle FindAt(int i) { Rectangle a = AskBox; return new Rectangle(a.X + 8, a.Y + 66 + i * 24, a.Width - 16, 24); }
        void Reach(Finder.Find f)
        {
            CloseAsk(); if (!string.Equals(f.File, file, StringComparison.OrdinalIgnoreCase)) Open(f.File); Item i = b.Find(f.Id); sel.Clear(); if (i == null) { Show(Everything, 1); return; } sel.Add(i.Id); tool = "select"; RectangleF r = b.Bounds(i); r.Inflate(160, 90); Show(r, 1.3); Redraw();
        }
        void DrawFinds(Graphics g)
        {
            Skin t = He.T; for (int i = 0; i < Math.Min(Rows_, finds.Count); i++) { Finder.Find f = finds[i]; Rectangle r = FindAt(i); bool hot = Host.Hot(Host.Find("find" + i)); if (hot || i == 0) He.Fill(g, hot ? t.Focus : He.Mix(t.Surface, t.Accent, 0.10), r.X, r.Y, r.Width, r.Height); string n = He.Fit(f.Board, He.Small, 130); He.Text(g, n, He.Small, t.Fg3, r.Right - 8 - He.Width(n, He.Small), r.Y + 5); He.Text(g, He.Fit(f.Id == "" ? "Board: " + f.Text : f.Text, He.Prose, r.Width - 160), He.Prose, hot ? t.Fg : t.Fg2, r.X + 8, r.Y + 3); }
            Rectangle a = AskBox; string s = finds.Count > Rows_ ? finds.Count + (finds.Count == 40 ? " or more" : "") + " found, the best " + Rows_ + " here" : looked.Length < 2 ? "Type two letters or more." : finds.Count == 0 ? "Nothing found on any board." : "Enter opens the first."; He.Text(g, s, He.Small, t.Fg3, a.X + 14, a.Bottom - 30);
        }

        /* ---- the time machine ---- */
        List<Finder.Past> past = new List<Finder.Past>(); int then = -1; Board today; double hx, hy, hz;      // past: oldest first; then: which one is on show, -1 for none
        bool Back_ { get { return then >= 0; } }
        void Kept()
        {
            string f = file; Task.Run(() => { try { List<string> l = new List<string>(); string d = Path.Combine(Path.GetDirectoryName(f), ".history", Path.GetFileNameWithoutExtension(f)); if (new FileInfo(f).Length > 3 << 20 && Directory.Exists(d) && Directory.GetFiles(d, "*.excalidraw").Any(x => (DateTime.Now - File.GetCreationTime(x)).TotalMinutes < 30)) return; if (Finder.Keep(f, DateTime.Now)) Finder.Thin(f, DateTime.Now); } catch (Exception e) { Log.Write("draw history: " + e.GetType().Name); } });   // a heavy board is kept less often
        }
        async void Rewind()
        {
            Commit(); Halt(); Store(); if (file == "") { Say("This board has no earlier versions yet."); return; } string f = file; Board on = b; busy = "Looking back"; started = clock; Redraw(); List<Finder.Past> l = await Task.Run(() => Finder.Versions(f)); if (busy == "Looking back") busy = ""; if (on != b || f != file) return; Rewind(l);
        }
        void Rewind(List<Finder.Past> l) { l = l.OrderBy(p => p.At).ToList(); if (l.Count == 0) { Say("This board has no earlier versions yet. One is kept every five minutes while you draw."); return; } past = l; today = b; hx = cx; hy = cy; hz = z; sel.Clear(); tool = "hand"; Travel(past.Count - 1); if (b.Items.Count > 0) Show(Everything, 1); }
        void Travel(int n)
        {
            if (today == null || n < 0 || n >= past.Count) return; try { b = Board.Load(File.ReadAllText(past[n].File)); then = n; } catch (Exception e) { Log.Write("draw past: " + e.GetType().Name); past.RemoveAt(n); if (past.Count == 0) { Today(); Say("Those versions could not be read."); return; } Travel(Math.Min(n, past.Count - 1)); return; } Clean(); Redraw();
        }
        void Clean() { layerKey = ""; foreach (Bitmap m in pics.Values) m.Dispose(); pics.Clear(); }
        void Today() { if (today == null) return; b = today; today = null; then = -1; past.Clear(); cx = hx; cy = hy; z = hz; fly = false; tool = "select"; Clean(); Redraw(); }
        // The old version becomes the next step of the board, so one undo brings today back.
        void Restore() { if (!Back_) return; Board old = b; DateTime at = past[then].At; Today(); b.Mark(); b.Items = old.Items.Select(i => i.Copy()).ToList(); foreach (KeyValuePair<string, byte[]> p in old.Pics) b.Pics[p.Key] = p.Value; b.Version++; Say("The board of " + Stamp(at) + " is back. Ctrl+Z returns to the newer one."); Redraw(); }
        static string Stamp(DateTime d) { return d.Date == DateTime.Today ? d.ToString("HH:mm") : d.ToString("d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture); }
        Rectangle Track { get { return new Rectangle(R.X + 24, R.Bottom - 62, R.Width - 48, 18); } }
        void LayPast(List<Hit> hits)
        {
            int y = R.Bottom - 34, n = past.Count; hits.Add(new Hit { R = new Rectangle(R.Right - 66, y, 56, 24), Label = "CLOSE", Name = "Back to today (Esc)", Do = Today }); hits.Add(new Hit { R = new Rectangle(R.Right - 164, y, 92, 24), Label = "TAKE THIS", Style = 1, Name = "Bring this version back. Undo returns to the newer one", Do = Restore }); Rectangle k = Track; int each = Math.Max(1, n / 200 + 1); for (int i = 0; i < n; i += each) { int at = i, x0 = k.X + (int)((long)k.Width * i / n), x1 = k.X + (int)((long)k.Width * Math.Min(n, i + each) / n); hits.Add(new Hit { R = new Rectangle(x0, k.Y, Math.Max(2, x1 - x0), k.Height), Label = "past" + i, Name = Stamp(past[i].At) + ", " + past[i].Items + " things", Do = delegate { Travel(at); } }); }
        }
        void DrawPast(Graphics g)
        {
            Skin t = He.T; He.Fill(g, He.A(t.Bg, 0.92), R.X, R.Bottom - 74, R.Width, 74); He.Fill(g, t.Border, R.X, R.Bottom - 74, R.Width, 1); Rectangle k = Track; int n = past.Count, most = Math.Max(1, past.Max(p => p.Items)); for (int i = 0; i < n; i++) { float x = k.X + k.Width * (i + 0.5f) / n; int h = 3 + 13 * past[i].Items / most; bool on = i == then, hot = Host.Hot(Host.Find("past" + i)); He.Fill(g, on ? t.Accent : hot ? t.Fg : t.Strong, x - (on ? 2 : 1), k.Bottom - h, on ? 4 : 2, h); }
            He.Text(g, Stamp(past[then].At), He.MonoB, t.Fg, k.X, R.Bottom - 30); He.Text(g, past[then].Items + " things, version " + (then + 1) + " of " + n, He.Small, t.Fg3, k.X + 116, R.Bottom - 29); foreach (string b_ in new[] { "CLOSE", "TAKE THIS" }) { Hit h = Host.Find(b_); if (h != null) Host.Btn(g, h); }
        }
        bool KeyShelf(Keys k)
        {
            if (Back_) { if (k == Keys.Escape) Today(); else if (k == Keys.Left) Travel(then - 1); else if (k == Keys.Right) Travel(then + 1); else if (k == Keys.Home) Travel(0); else if (k == Keys.End) Travel(past.Count - 1); else if (k == Keys.Enter) Restore(); else return k != (Keys.Control | Keys.D0) && (k & Keys.KeyCode) != Keys.Tab; return true; }
            if (k == (Keys.Control | Keys.F)) { Seek(); return true; } return false;
        }
        // The versions follow a board that gets another name.
        static void Follow(string from, string to) { try { string a = Path.Combine(Path.GetDirectoryName(from), ".history", Path.GetFileNameWithoutExtension(from)), c = Path.Combine(Path.GetDirectoryName(to), ".history", Path.GetFileNameWithoutExtension(to)); if (Directory.Exists(a) && !Directory.Exists(c)) Directory.Move(a, c); } catch (Exception e) { Log.Write("draw history name: " + e.GetType().Name); } }

        static void TestShelf(Sketch s, Action<string, bool> Is)
        {
            string d = Path.Combine(Path.GetTempPath(), "vizor-shelf-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); try
            {
                string f = Path.Combine(d, "Plan.excalidraw"); s.Take(new Board(), ""); s.Place("One"); File.WriteAllText(f, s.b.Save()); DateTime t0 = DateTime.Now.AddHours(-2); bool a = Finder.Keep(f, t0); s.Place("Averyveryverylongwordthatdoesnotfitinabox"); File.WriteAllText(f, s.b.Save()); bool c = Finder.Keep(f, t0.AddMinutes(10)); Is("find: a word broken over two lines is found", Finder.Search(d, "longwordthatdoesnotfit", 9).Count == 1);
                s.Place("Three"); int n = s.b.Items.Count; Board now = s.b; s.Rewind(Finder.Versions(f)); Is("past: the newest version comes first on show", a && c && s.Back_ && s.then == 1 && s.b.Items.Count == 2); s.Key(Keys.Left); bool one = s.b.Items.Count == 1; s.Key(Keys.Delete); s.Press(new Point(s.R.X + 200, s.R.Y + 200), MouseButtons.Left); s.Drag(new Point(s.R.X + 260, s.R.Y + 200)); s.Release(new Point(s.R.X + 260, s.R.Y + 200), MouseButtons.Left); Is("past: it can be looked at, not changed", one && s.b.Items.Count == 1); s.Key(Keys.Escape); Is("past: Esc comes back to today", s.b == now && s.b.Items.Count == n);
                s.Rewind(Finder.Versions(f)); s.Key(Keys.Home); s.Key(Keys.Enter); bool old = s.b == now && s.b.Items.Count == 1; s.Key(Keys.Control | Keys.Z); Is("past: taken back, and undone", old && s.b.Items.Count == n); string g = Path.Combine(d, "New name.excalidraw"); File.Move(f, g); Follow(f, g); Is("past: the versions keep up with a new name", Finder.Versions(g).Count == 2);
            }
            finally { try { Directory.Delete(d, true); } catch (IOException) { } }
        }
    }
}
