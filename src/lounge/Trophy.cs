using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // One item on show: a personal honor from trophies.json, or a badge earned inside Vizor.
    class Award
    {
        public string Id = "", Shape = "cup", Tier = "bronze", Title = "", When = "", Line = "", Source = "";
        public bool Centerpiece, Locked, Builtin;
        public int Progress, Target = 1, Slot = -1;   // Slot: -2 centerpiece, -1 off the shelf, >= 0 shelf or badge cell
        public DateTime UnlockedAt = DateTime.MinValue;
    }

    // What the app really persists, read once when the room is entered.
    class TrophySnapshot
    {
        public int InkyTurns, InkyDays, MinesCleared, QueueClean, DrillsLearned;
        public double BlocksBest;
        public bool FocusOn;
    }

    // The achievements hall: shelves of line-drawn trophies, one large lit plinth, a detail strip and a set of badges
    // that only unlock from files the app really writes. Nothing here is invented for display.
    class Trophy : Mode
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        class Def
        {
            public string Id = "", Name = "", Line = "", Shape = "star", Tier = "bronze", Source = "";
            public int Target = 1;
            public Func<TrophySnapshot, DateTime, int> Have;
        }

        static readonly Def[] Defs = {
            new Def { Id = "night-owl", Name = "Night Owl", Line = "Visit the hall between 00:00 and 04:00.", Shape = "ribbon", Tier = "bronze", Source = "visit time", Target = 1, Have = delegate(TrophySnapshot s, DateTime now) { return now.Hour < 4 ? 1 : 0; } },
            new Def { Id = "in-the-zone", Name = "In The Zone", Line = "Visit while a focus block is running.", Shape = "shield", Tier = "silver", Source = "deck.json", Target = 1, Have = delegate(TrophySnapshot s, DateTime now) { return s.FocusOn ? 1 : 0; } },
            new Def { Id = "turned-fifty", Name = "Turned Fifty", Line = "Fifty turns finished, counted by Inky.", Shape = "cup", Tier = "silver", Source = "inky.json", Target = 50, Have = delegate(TrophySnapshot s, DateTime now) { return s.InkyTurns; } },
            new Def { Id = "seven-day-itch", Name = "Seven-Day Itch", Line = "Seven days with a finished turn.", Shape = "star", Tier = "gold", Source = "inky.json", Target = 7, Have = delegate(TrophySnapshot s, DateTime now) { return s.InkyDays; } },
            new Def { Id = "block-party", Name = "Block Party", Line = "Best Blocks score of 10,000.", Shape = "shield", Tier = "gold", Source = "lounge.json", Target = 10000, Have = delegate(TrophySnapshot s, DateTime now) { return (int)Math.Min(2000000000.0, Math.Floor(s.BlocksBest)); } },
            new Def { Id = "mine-over-matter", Name = "Mine Over Matter", Line = "Clear all three Mines sizes without the solver.", Shape = "medal", Tier = "silver", Source = "lounge.json", Target = 3, Have = delegate(TrophySnapshot s, DateTime now) { return s.MinesCleared; } },
            new Def { Id = "queued-and-true", Name = "Queued & True", Line = "Three queue tasks finished clean.", Shape = "medal", Tier = "bronze", Source = "queue.json", Target = 3, Have = delegate(TrophySnapshot s, DateTime now) { return s.QueueClean; } },
            new Def { Id = "drill-bit", Name = "Drill Bit", Line = "Five chess drills learned for good.", Shape = "star", Tier = "bronze", Source = "chess-trainer.json", Target = 5, Have = delegate(TrophySnapshot s, DateTime now) { return s.DrillsLearned; } }
        };

        public readonly List<Award> Items = new List<Award>();
        public readonly List<Award> Honors = new List<Award>();
        public int Selected = -1, Hover = -1;
        public double T;                                              // only moves while visible and motion is on
        public Func<DateTime> Clock = delegate { return DateTime.Now; };
        public bool Away_ { get { return away; } }
        public int CenterIndex { get { return center; } }
        public int HiddenHonors { get { return hidden; } }
        public bool Dry { get { return dry; } }

        Dictionary<string, DateTime> unlocked = new Dictionary<string, DateTime>();
        bool away = true, loaded, dry, blindAch;
        int center = -1, hidden, unlockedBadges;

        /* ==== reading: never throws, never writes the sources ==== */

        static string Plain(string s, int max)
        {
            string x = Px.Prose(s ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
            while (x.IndexOf("  ") >= 0) x = x.Replace("  ", " ");
            if (x.Length > max) x = x.Substring(0, max).TrimEnd();
            return x;
        }
        internal static string NormShape(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "cup": case "medal": case "star": case "shield": case "ribbon": return s.Trim().ToLowerInvariant();
                default: return "star";
            }
        }
        internal static string NormTier(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "legend": case "gold": case "silver": case "bronze": return s.Trim().ToLowerInvariant();
                default: return "bronze";
            }
        }

        // Personal honors from <DataDir>/trophies.json. Missing or damaged gives an empty shelf; the file is read only.
        public static List<Award> ReadHonors(string file)
        {
            List<Award> list = new List<Award>();
            try
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) return list;
                string text; try { text = File.ReadAllText(file, Encoding.UTF8); } catch { return list; }
                if (text == null || text.Trim().Length == 0) return list;
                Dictionary<string, object> root = J.Obj(text);
                if (root == null) return list;
                foreach (object o in J.List(J.Get(root, "honors")))
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    string title = Plain(J.Str(d, "title"), 90);
                    if (title == "") continue;
                    Award a = new Award();
                    a.Id = Plain(J.Str(d, "id"), 48);
                    a.Shape = NormShape(J.Str(d, "shape"));
                    a.Tier = NormTier(J.Str(d, "tier"));
                    a.Title = title;
                    a.When = Plain(J.Str(d, "when"), 32);
                    a.Line = Plain(J.Str(d, "line"), 200);
                    a.Centerpiece = J.Yes(d, "centerpiece");
                    a.Source = "trophies.json";
                    a.Target = 1; a.Progress = 1; a.Locked = false;
                    list.Add(a);
                }
            }
            catch { return new List<Award>(); }
            return list;
        }

        static Dictionary<string, object> ReadObj(string file)
        {
            try
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
                string text = File.ReadAllText(file, Encoding.UTF8);
                if (text == null || text.Trim().Length == 0) return null;
                return J.Obj(text);
            }
            catch { return null; }
        }
        static int Count(long n) { return n <= 0 ? 0 : (int)Math.Min(int.MaxValue, n); }

        public static TrophySnapshot ReadSources(string dir, DateTime now)
        {
            TrophySnapshot s = new TrophySnapshot();
            if (string.IsNullOrEmpty(dir)) return s;
            try
            {
                Dictionary<string, object> inky = ReadObj(Path.Combine(dir, "inky.json"));
                if (inky != null) { s.InkyTurns = Count(J.Num(inky, "turns")); s.InkyDays = Count(J.Num(inky, "days")); }

                Dictionary<string, object> lounge = ReadObj(Path.Combine(dir, "lounge.json"));
                if (lounge != null)
                {
                    double best = J.Dbl(lounge, "blocks.best");
                    if (!double.IsNaN(best) && !double.IsInfinity(best) && best > 0) s.BlocksBest = Math.Min(best, 1e12);
                    for (int i = 0; i < 3; i++) { double t = J.Dbl(lounge, "mines.best." + i); if (t > 0 && !double.IsNaN(t) && !double.IsInfinity(t)) s.MinesCleared++; }
                }

                Dictionary<string, object> line = ReadObj(Path.Combine(dir, "queue.json"));
                if (line != null)
                {
                    HashSet<string> ids = new HashSet<string>();
                    foreach (object o in J.List(J.Get(line, "clean_done")))
                    {
                        string id = o as string;
                        if (id == null && o != null) id = Convert.ToString(o, Inv);
                        if (!string.IsNullOrEmpty(id)) ids.Add(id);
                    }
                    s.QueueClean = ids.Count;
                }

                Dictionary<string, object> deck = ReadObj(Path.Combine(dir, "deck.json"));
                if (deck != null) { Dictionary<string, object> f = J.Get(deck, "focus") as Dictionary<string, object>; s.FocusOn = f != null && J.Str(f, "state") == "focus"; }

                Dictionary<string, object> trainer = ReadObj(Path.Combine(dir, "chess-trainer.json"));
                if (trainer != null)
                {
                    int n = 0;
                    foreach (object o in J.List(J.Get(trainer, "positions"))) if (J.Yes(o, "learned")) n++;
                    s.DrillsLearned = n;
                }
            }
            catch { }
            return s;
        }

        public static Dictionary<string, DateTime> ReadUnlocked(string file, out bool blind)
        {
            Dictionary<string, DateTime> map = new Dictionary<string, DateTime>();
            blind = false;
            if (string.IsNullOrEmpty(file)) return map;
            foreach (string f in new[] { file, file + ".bak" })
            {
                if (!File.Exists(f)) continue;
                string text;
                try { text = File.ReadAllText(f, Encoding.UTF8); }
                catch (Exception e) { if (e is IOException || e is UnauthorizedAccessException) { blind = true; return map; } continue; }
                try
                {
                    if (text == null || text.Trim().Length == 0) continue;
                    Dictionary<string, object> root = J.Obj(text);
                    if (root == null) continue;
                    foreach (KeyValuePair<string, object> p in root)
                    {
                        if (string.IsNullOrEmpty(p.Key)) continue;
                        DateTime at; string v = p.Value == null ? "" : Convert.ToString(p.Value, Inv);
                        if (v != "" && DateTime.TryParse(v, Inv, DateTimeStyles.RoundtripKind, out at)) map[p.Key] = at;
                        else if (!map.ContainsKey(p.Key)) map[p.Key] = DateTime.MinValue;
                    }
                    break;   // the first whole file wins
                }
                catch { continue; }   // damaged: try the copy before it
            }
            return map;
        }

        public static void WriteUnlocked(string file, Dictionary<string, DateTime> map)
        {
            if (string.IsNullOrEmpty(file)) return;
            Dictionary<string, object> d = new Dictionary<string, object>();
            foreach (KeyValuePair<string, DateTime> p in map) d[p.Key] = p.Value == DateTime.MinValue ? "" : p.Value.ToString("o", Inv);
            Disk.Write(file, J.Text(d));
        }

        public static string AchFile { get { return Path.Combine(ConfigStore.DataDir ?? "", "achievements.json"); } }
        public static string HonorsFile { get { return Path.Combine(ConfigStore.DataDir ?? "", "trophies.json"); } }

        /* ==== loading the room ==== */

        public void Reload()
        {
            loaded = true; Selected = -1; Hover = -1; Drop();
            Items.Clear(); Honors.Clear(); unlocked.Clear();
            center = -1; hidden = 0; unlockedBadges = 0; blindAch = false;

            Honors.AddRange(ReadHonors(HonorsFile));

            // The first honor marked centerpiece stands on the plinth; the rest take the eight shelf places.
            for (int i = 0; i < Honors.Count; i++) if (Honors[i].Centerpiece) { center = i; break; }
            int slot = 0;
            for (int i = 0; i < Honors.Count; i++)
            {
                if (i == center) Honors[i].Slot = -2;
                else if (slot < 8) Honors[i].Slot = slot++;
                else { Honors[i].Slot = -1; hidden++; }
            }
            Items.AddRange(Honors);

            unlocked = ReadUnlocked(AchFile, out blindAch);
            DateTime now = Clock();
            TrophySnapshot snap = ReadSources(ConfigStore.DataDir, now);
            bool changed = false;
            for (int k = 0; k < Defs.Length; k++)
            {
                Def def = Defs[k];
                Award a = new Award();
                a.Id = def.Id; a.Title = def.Name; a.Line = def.Line; a.Shape = def.Shape; a.Tier = def.Tier;
                a.Source = def.Source; a.Target = def.Target; a.Builtin = true; a.Slot = k;
                int have = 0; try { have = def.Have(snap, now); } catch { have = 0; }
                if (have < 0) have = 0;
                DateTime at;
                if (unlocked.TryGetValue(def.Id, out at))
                {
                    // Once earned it stays earned, whatever the files say later.
                    a.Locked = false; a.Progress = def.Target; a.UnlockedAt = at;
                    a.When = at == DateTime.MinValue ? "Unlocked" : at.ToString("d MMM yyyy", Inv);
                }
                else if (have >= def.Target)
                {
                    unlocked[def.Id] = now; a.Locked = false; a.Progress = def.Target; a.UnlockedAt = now;
                    a.When = now.ToString("d MMM yyyy", Inv);
                    changed = true;
                }
                else
                {
                    a.Locked = true; a.Progress = Math.Min(def.Target, have); a.When = "Not yet";
                }
                if (!a.Locked) unlockedBadges++;
                Items.Add(a);
            }
            if (changed && !dry && !blindAch) { try { WriteUnlocked(AchFile, unlocked); } catch (Exception e) { Log.Write("trophy save: " + e.GetType().Name); } }

            Selected = center >= 0 ? center : 0;
            if (Selected >= Items.Count) Selected = Items.Count - 1;
        }

        public Award Shown(out bool preview)
        {
            preview = false;
            if (Items.Count == 0) return null;
            int i = Hover >= 0 && Hover < Items.Count ? Hover : Selected;
            preview = i != Selected;
            if (i < 0 || i >= Items.Count) return null;
            return Items[i];
        }

        /* ==== life ==== */

        public override string Name { get { return "TROPHIES"; } }
        public override string Foot { get { return "Hover previews   Click or arrows select   Esc closes"; } }
        // The highlight crosses for a short part of its round. In between the page rests, so the widget on the same thread stays quick.
        public override bool Live { get { return !away && Lounge.Moves && center >= 0 && T % Round <= Sweep; } }
        const double Round = 6.5, Sweep = 1.7;

        public override void Enter()
        {
            away = false; Reload();
        }
        public override void Leave() { away = true; Hover = -1; Drop(); }
        public override void Shut() { away = true; Hover = -1; Drop(); }

        public override void Step(double dt)
        {
            if (away || !Lounge.Moves) return;
            if (center < 0) return;
            T += dt; if (T > 1000000) T = 0;
        }

        /* ==== input ==== */

        void Select_(int i)
        {
            if (Items.Count == 0) return;
            if (i < 0) i = 0; if (i >= Items.Count) i = Items.Count - 1;
            Selected = i;
            if (Host != null && Host.Fake) { } // pictures and tests: nothing else to do
            if (Host != null) Host.Invalidate();
        }
        void Move(int d)
        {
            if (Items.Count == 0) return;
            int i = Selected < 0 ? 0 : (Selected + d) % Items.Count;
            if (i < 0) i += Items.Count;
            Hover = -1; Select_(i);
        }
        public override bool Key(Keys k)
        {
            if ((k & (Keys.Control | Keys.Alt)) != 0) return false;
            Keys key = k & Keys.KeyCode;
            if (key == Keys.Left || key == Keys.Up) { Move(-1); return true; }
            if (key == Keys.Right || key == Keys.Down) { Move(1); return true; }
            if (key == Keys.Home) { Hover = -1; Select_(0); return true; }
            if (key == Keys.End) { Hover = -1; Select_(Items.Count - 1); return true; }
            return false;   // Escape and everything else stays with the Lounge, as in the other rooms
        }

        public override void Press(Point p, MouseButtons b)
        {
            if (b != MouseButtons.Left) return;
            int i = IndexAt(p); if (i < 0) return;
            Hover = i; Select_(i);
        }
        public override void Drag(Point p)
        {
            int i = IndexAt(p);
            if (i != Hover) { Hover = i; if (Host != null) Host.Invalidate(); }
        }
        public override void Release(Point p, MouseButtons b) { }

        /* ==== geometry ==== */

        Rectangle Box(int x, int y, int w, int h) { return new Rectangle(R.X + x, R.Y + y, w, h); }
        Rectangle CenterRect { get { return Box(16, 42, 248, 220); } }
        Rectangle HonorSlot(int k) { return Box(272 + (k % 4) * 120, 42 + (k / 4) * 114, 112, 106); }
        Rectangle BuiltinSlot(int k) { return Box(16 + (k % 4) * 184, 288 + (k / 4) * 66, 176, 58); }
        Rectangle DetailRect { get { return Box(12, 418, 736, 60); } }

        public Rectangle SlotRect(int index)
        {
            if (index < 0 || index >= Items.Count) return Rectangle.Empty;
            Award a = Items[index];
            if (a.Builtin) return a.Slot >= 0 && a.Slot < Defs.Length ? BuiltinSlot(a.Slot) : Rectangle.Empty;
            if (a.Slot == -2) return CenterRect;
            if (a.Slot >= 0) return HonorSlot(a.Slot);
            return Rectangle.Empty;
        }
        public int IndexAt(Point p)
        {
            for (int i = 0; i < Items.Count; i++) { Rectangle r = SlotRect(i); if (!r.IsEmpty && r.Contains(p)) return i; }
            return -1;
        }
        Point CenterOf(Rectangle r) { return new Point(r.X + r.Width / 2, r.Y + r.Height / 2); }

        public override void Lay(List<Hit> hits)
        {
            if (!loaded) Reload();   // not from Draw: loading reads the sources and may write achievements.json
            for (int i = 0; i < Items.Count; i++)
            {
                Rectangle r = SlotRect(i);
                if (r.IsEmpty) continue;
                int n = i;
                hits.Add(new Hit { R = r, Label = "trophy" + i, Do = delegate { Select_(n); } });
            }
        }

        /* ==== pictures ==== */

        public override void Demo(string state)
        {
            dry = true;
            DateTime fixedNow = new DateTime(2026, 12, 26, 14, 0, 0);
            Clock = delegate { return fixedNow; };
            T = 1.15;   // a glint caught mid-sweep, when motion is on
            Reload();
            if (state == "first") Select_(0);
            else if (state == "locked")
            {
                int pick = -1;
                for (int i = 0; i < Items.Count; i++) if (Items[i].Builtin && Items[i].Locked && Items[i].Progress > 0) { pick = i; break; }
                if (pick < 0) for (int i = 0; i < Items.Count; i++) if (Items[i].Builtin && Items[i].Locked) { pick = i; break; }
                if (pick >= 0) Select_(pick);
            }
            else if (state.StartsWith("preview:"))
            {
                int n; if (int.TryParse(state.Substring(8), out n) && n >= 0 && n < Items.Count) Hover = n;
            }
            else if (center >= 0) Select_(center);
            else Select_(0);
        }

        /* ---- drawing ---- */

        static void Right(Graphics g, string s, Font f, Color c, float right, float y) { He.Text(g, s, f, c, right - He.Width(s, f), y); }

        // Only the highlight moves, so the rest is kept as a picture until something on it changes.
        Bitmap pic; string picKey = "";
        void Drop() { if (pic != null) pic.Dispose(); pic = null; }
        public override void Draw(Graphics g)
        {
            int z = PixelForm.K; string key = He.Key + "|" + z + "|" + Selected + "|" + Hover + "|" + R;
            if (pic == null || key != picKey)
            {
                Drop(); pic = new Bitmap(Math.Max(1, R.Width * z), Math.Max(1, R.Height * z), System.Drawing.Imaging.PixelFormat.Format32bppPArgb); picKey = key;
                using (Graphics p = Graphics.FromImage(pic)) { if (z != 1) p.ScaleTransform(z, z); p.TranslateTransform(-R.X, -R.Y); Px.Prep(p); Page(p); }
            }
            Ink.Blit(g, pic, R.X, R.Y);
            if (center >= 0 && Lounge.Moves) Glint(g, PieceBox);
        }
        RectangleF PieceBox { get { Rectangle a = CenterRect; return new RectangleF(a.X + a.Width / 2 - 63, a.Y + 6, 126, 126); } }

        void Page(Graphics g)
        {
            Skin k = He.T;
            He.Fill(g, k.Bg, R.X, R.Y, R.Width, R.Height);
            DrawHall(g, k);
            DrawCenter(g, k);
            DrawShelf(g, k);
            DrawBadges(g, k);
            DrawDetail(g, k);
        }

        void DrawHall(Graphics g, Skin k)
        {
            He.Text(g, "TROPHY ROOM", He.SmallB, k.Fg, R.X + 16, R.Y + 12);
            string sub = "HALL OF HONORS";
            He.Text(g, sub, He.Small, k.Fg3, R.X + 16 + He.Width("TROPHY ROOM", He.SmallB) + 10, R.Y + 12);
            string count = Honors.Count + (Honors.Count == 1 ? " HONOR" : " HONORS");
            if (HiddenHonors > 0) count += " (+" + HiddenHonors + " MORE)";
            Right(g, count, He.Small, k.Fg3, R.X + 744, R.Y + 12);
            He.Fill(g, k.Border, R.X + 16, R.Y + 34, 728, 1);
        }

        static void Glow(Graphics g, float cx, float cy, float rx, float ry, double strength)
        {
            if (strength <= 0) return;
            SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 5; i >= 1; i--)
            {
                double u = i / 5.0;
                using (SolidBrush b = new SolidBrush(He.A(He.T.Accent, 0.038 * strength * (1.35 - u))))
                    g.FillEllipse(b, cx - rx * (float)u, cy - ry * (float)u, 2 * rx * (float)u, 2 * ry * (float)u);
            }
            g.SmoothingMode = old;
        }

        void DrawCenter(Graphics g, Skin k)
        {
            Rectangle a = CenterRect; int cx = a.X + a.Width / 2;
            He.Box(g, a, He.Mix(k.Bg, k.Surface, 0.6), k.Border);

            // The cone of light from above and the pool on the plinth.
            using (GraphicsPath cone = new GraphicsPath())
            {
                cone.AddPolygon(new[] { new PointF(a.X + 78, a.Y + 2), new PointF(a.X + 170, a.Y + 2), new PointF(a.X + 206, a.Y + 146), new PointF(a.X + 42, a.Y + 146) });
                using (SolidBrush b = new SolidBrush(He.A(k.Accent, 0.035))) g.FillPath(b, cone);
            }

            Award piece = center >= 0 && center < Items.Count ? Items[center] : null;
            double glow = piece == null ? 0.12 : piece.Tier == "legend" ? 1.0 : piece.Tier == "gold" ? 0.55 : piece.Tier == "silver" ? 0.38 : 0.26;
            Glow(g, cx, a.Y + 62, 104, 74, glow);
            Glow(g, cx, a.Y + 146, 86, 16, glow * 0.8);

            // Plinth: top slab, body, base. Lit from the pool above.
            Rectangle top = new Rectangle(cx - 76, a.Y + 142, 152, 8), body = new Rectangle(cx - 58, a.Y + 150, 116, 20), foot = new Rectangle(cx - 70, a.Y + 170, 140, 7);
            He.Box(g, top, He.Mix(k.Focus, k.Accent, 0.10 * glow), k.Strong);
            He.Box(g, body, k.Surface, k.Border);
            He.Box(g, foot, k.Focus, k.Strong);
            He.Fill(g, He.Mix(k.Border, k.Strong, 0.5), cx - 21, a.Y + 157, 42, 7);
            He.Fill(g, He.Mix(k.Strong, k.Fg3, 0.4), cx - 16, a.Y + 160, 32, 1);

            if (piece == null)
            {
                // A friendly empty plinth: no honors file, or nothing in it yet.
                RectangleF ghost = new RectangleF(cx - 44, a.Y + 36, 88, 88);
                Shape(g, ghost, "cup", "bronze", true, true);
                string h1 = "The plinth is waiting", h2 = "Your honors will stand here";
                He.Text(g, h1, He.Name, k.Fg2, cx - He.Width(h1, He.Name) / 2, a.Y + 180);
                He.Text(g, h2, He.Small, k.Fg3, cx - He.Width(h2, He.Small) / 2, a.Y + 199);
            }
            else
            {
                Shape(g, PieceBox, piece.Shape, piece.Tier, false, true);
                string title = He.Fit(piece.Title, He.Name, 232);
                He.Text(g, title, He.Name, k.Fg, cx - He.Width(title, He.Name) / 2, a.Y + 180);
                if (piece.When != "") { string whenc = He.Fit(piece.When, He.Small, 232); He.Text(g, whenc, He.Small, k.Fg3, cx - He.Width(whenc, He.Small) / 2, a.Y + 199); }
            }

            if (center >= 0 && Selected == center) He.Brackets(g, Rectangle.Inflate(a, -3, -3), k.Accent, 12);
            else if (center >= 0 && Hover == center) He.Brackets(g, Rectangle.Inflate(a, -3, -3), He.A(k.Accent, 0.5), 10);
        }

        void DrawShelf(Graphics g, Skin k)
        {
            int shown = 0;
            for (int i = 0; i < Honors.Count; i++)
            {
                Award h = Honors[i]; if (h.Slot < 0) continue;
                Rectangle c = HonorSlot(h.Slot); shown++;
                bool sel = Selected == i, hov = Hover == i;
                He.Fill(g, hov ? k.Focus : He.Mix(k.Bg, k.Surface, 0.45), c.X, c.Y, c.Width, 58);
                He.Fill(g, sel ? He.A(k.Accent, 0.5) : k.Border, c.X, c.Y + 58, c.Width, 1);
                He.Fill(g, k.Strong, c.X + 6, c.Y + 59, 2, 3); He.Fill(g, k.Strong, c.Right - 8, c.Y + 59, 2, 3);
                RectangleF box = new RectangleF(c.X + 33, c.Y + 5, 46, 46);
                Shape(g, box, h.Shape, h.Tier, false, false);
                List<string> lines = He.Wrap(h.Title, He.Small, c.Width - 8);
                if (lines.Count > 2) { string rest = string.Join(" ", lines.Skip(1).ToArray()); lines = new List<string> { lines[0], He.Fit(rest, He.Small, c.Width - 8) }; }
                int ty = lines.Count == 1 ? c.Y + 66 : c.Y + 63;
                for (int q = 0; q < lines.Count; q++)
                {
                    string l = lines[q];
                    He.Text(g, l, He.Small, sel ? k.Fg : k.Fg2, c.X + (c.Width - He.Width(l, He.Small)) / 2, ty + q * 12);
                }
                string tier = h.Tier.ToUpperInvariant();
                He.Text(g, tier, He.Small, k.Fg3, c.X + (c.Width - He.Width(tier, He.Small)) / 2, lines.Count == 1 ? c.Y + 82 : c.Y + 89);
                if (sel) He.Brackets(g, Rectangle.Inflate(c, 0, -4), k.Accent, 10);
                else if (hov) He.Brackets(g, Rectangle.Inflate(c, 0, -4), He.A(k.Accent, 0.5), 9);
            }
            if (shown < 8)
            {
                // Unused shelf places keep a faint corner mark, so an uneven count reads as room left, not a hole.
                for (int i = shown; i < 8; i++)
                {
                    Rectangle c = HonorSlot(i);
                    He.Fill(g, He.Mix(k.Bg, k.Surface, 0.35), c.X, c.Y, c.Width, 58);
                    He.Fill(g, k.Border, c.X, c.Y + 58, c.Width, 1);
                    He.Brackets(g, Rectangle.Inflate(c, -10, -12), He.A(k.Strong, 0.55), 6);
                }
            }
        }

        static string Num(int v) { return v.ToString("N0", Inv); }

        void DrawBadges(Graphics g, Skin k)
        {
            He.Fill(g, k.Border, R.X + 16, R.Y + 266, 728, 1);
            He.Text(g, "EARNED IN VIZOR", He.SmallB, k.Fg, R.X + 16, R.Y + 272);
            Right(g, unlockedBadges + " / " + Defs.Length + " UNLOCKED", He.Small, k.Fg3, R.X + 744, R.Y + 272);

            for (int j = 0; j < Defs.Length; j++)
            {
                int i = Honors.Count + j; if (i >= Items.Count) break;
                Award a = Items[i]; Rectangle r = BuiltinSlot(j);
                bool sel = Selected == i, hov = Hover == i;
                Color bg = sel ? He.Mix(k.Surface, k.Focus, 0.6) : hov ? k.Focus : He.Mix(k.Bg, k.Surface, 0.55);
                Color edge = a.Locked ? k.Border : He.Mix(k.Border, k.Strong, 0.6);
                He.Box(g, r, bg, edge);
                RectangleF box = new RectangleF(r.X + 8, r.Y + 10, 38, 38);
                Shape(g, box, a.Shape, a.Tier, a.Locked, false);
                string name = He.Fit(a.Title, He.SmallB, r.Width - 54 - 8);
                He.Text(g, name, He.SmallB, a.Locked ? k.Fg2 : k.Fg, r.X + 54, r.Y + 6);
                string prog = a.Locked ? Num(a.Progress) + " / " + Num(a.Target) : "UNLOCKED";
                He.Text(g, prog, He.Small, a.Locked ? k.Fg2 : k.Fg, r.X + 54, r.Y + 21);
                He.Text(g, a.Tier.ToUpperInvariant(), He.Small, k.Fg3, r.X + 54, r.Y + 36);
                if (sel) He.Brackets(g, Rectangle.Inflate(r, -1, -1), k.Accent, 10);
                else if (hov) He.Brackets(g, Rectangle.Inflate(r, -1, -1), He.A(k.Accent, 0.5), 9);
            }
        }

        void DrawDetail(Graphics g, Skin k)
        {
            Rectangle r = DetailRect;
            He.Box(g, r, k.Surface, k.Border);
            bool preview;
            Award a = Shown(out preview);
            if (a == null)
            {
                string msg = "Honors live in trophies.json";
                He.Text(g, msg, He.Prose, k.Fg2, r.X + 68, r.Y + 20);
                return;
            }
            RectangleF box = new RectangleF(r.X + 14, r.Y + 13, 34, 34);
            Shape(g, box, a.Shape, a.Tier, a.Locked, false);

            float tx = r.X + 60, right = r.Right - 14;
            string when = a.When;
            if (when == "") when = a.Locked ? "Not yet" : "";
            float ww = He.Width(when, He.SmallB);
            string title = He.Fit(a.Title, He.Title, Math.Max(40, right - tx - ww - 16));
            He.Text(g, title, He.Title, a.Locked ? k.Fg2 : k.Fg, tx, r.Y + 3);
            if (when != "") Right(g, when, He.SmallB, k.Fg2, right, r.Y + 7);

            string line = a.Line == "" ? "No note." : a.Line;
            He.Text(g, He.Fit(line, He.Prose, right - tx), He.Prose, k.Fg2, tx, r.Y + 25);

            string left = a.Tier.ToUpperInvariant() + " \u00b7 " + a.Source.ToUpperInvariant();
            He.Text(g, He.Fit(left, He.Small, 420), He.Small, k.Fg3, tx, r.Y + 43);
            string status = a.Builtin ? (a.Locked ? "LOCKED " + Num(a.Progress) + " / " + Num(a.Target) : "UNLOCKED") : "HONOR";
            status += preview ? " \u00b7 PREVIEW" : " \u00b7 SELECTED";
            Right(g, status, He.Small, k.Fg2, right, r.Y + 43);
        }

        // Slow highlight crossing the centerpiece. Only drawn when motion is on.
        void Glint(Graphics g, RectangleF box)
        {
            double cycle = T % Round; if (cycle > Sweep) return;
            double u = cycle / Sweep, fade = Math.Sin(u * Math.PI); if (fade <= 0.01) return;
            GraphicsState st = g.Save();
            g.SetClip(new Rectangle((int)box.X, (int)box.Y, (int)box.Width, (int)box.Height), CombineMode.Intersect);
            SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = (float)(box.X - 26 + (box.Width + 52) * u);
            using (GraphicsPath band = new GraphicsPath())
            using (SolidBrush b = new SolidBrush(He.A(He.T.Accent, 0.07 * fade)))
            {
                band.AddPolygon(new[] { new PointF(x, box.Y), new PointF(x + 16, box.Y), new PointF(x - 8, box.Bottom), new PointF(x - 24, box.Bottom) });
                g.FillPath(b, band);

            }
            g.SmoothingMode = old;
            g.Restore(st);
        }

        /* ---- shapes: line art on a 100 x 100 box, tiers told apart by detail ---- */

        static PointF Pt(RectangleF b, double x, double y) { return new PointF((float)(b.X + x * b.Width / 100.0), (float)(b.Y + y * b.Height / 100.0)); }
        static RectangleF RectU(RectangleF b, double x, double y, double w, double h) { return new RectangleF((float)(b.X + x * b.Width / 100.0), (float)(b.Y + y * b.Height / 100.0), (float)(w * b.Width / 100.0), (float)(h * b.Height / 100.0)); }
        static PointF[] Poly(RectangleF b, params double[] xy)
        {
            PointF[] q = new PointF[xy.Length / 2];
            for (int i = 0; i < q.Length; i++) q[i] = Pt(b, xy[i * 2], xy[i * 2 + 1]);
            return q;
        }
        static void DrawPath(Graphics g, RectangleF b, Pen p, params double[] xy) { g.DrawPolygon(p, Poly(b, xy)); }

        static void Shape(Graphics g, RectangleF b, string shape, string tier, bool locked, bool big)
        {
            Skin k = He.T;
            SmoothingMode old = g.SmoothingMode; PixelOffsetMode oldPx = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Color inkC = locked ? He.A(k.Fg3, 0.55) : big ? k.Fg : He.Mix(k.Fg2, k.Fg, 0.45);
            Color detC = locked ? He.A(k.Fg3, 0.38) : He.Mix(k.Fg2, k.Fg, 0.2);
            float lw = big ? 1.7f : b.Width >= 40 ? 1.25f : 1.05f;
            using (Pen p = new Pen(inkC, lw))
            using (Pen d = new Pen(detC, Math.Max(1f, lw * 0.85f)))
            using (SolidBrush fill = new SolidBrush(He.A(k.Fg3, 0.13)))
            {
                p.LineJoin = LineJoin.Round; d.LineJoin = LineJoin.Round;
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; d.StartCap = LineCap.Round; d.EndCap = LineCap.Round;
                switch (shape)
                {
                    case "cup": Cup(g, b, tier, locked, p, d, fill); break;
                    case "medal": Medal(g, b, tier, locked, p, d, fill); break;
                    case "shield": Shield(g, b, tier, locked, p, d, fill); break;
                    case "ribbon": Ribbon(g, b, tier, locked, p, d, fill); break;
                    default: Star(g, b, tier, locked, p, d, fill); break;
                }
            }
            g.SmoothingMode = old; g.PixelOffsetMode = oldPx;
        }

        static void Cup(Graphics g, RectangleF b, string tier, bool locked, Pen p, Pen d, SolidBrush fill)
        {
            PointF[] bowl = Poly(b, 26, 20, 74, 20, 68, 38, 58, 53, 50, 58, 42, 53, 32, 38);
            using (GraphicsPath bp = new GraphicsPath()) { bp.AddPolygon(bowl); if (locked) g.FillPath(fill, bp); g.DrawPolygon(p, bowl); }
            using (GraphicsPath h = new GraphicsPath())
            {
                h.AddBezier(Pt(b, 27, 25), Pt(b, 13, 25), Pt(b, 13, 44), Pt(b, 32, 47));
                h.AddBezier(Pt(b, 73, 25), Pt(b, 87, 25), Pt(b, 87, 44), Pt(b, 68, 47));
                g.DrawPath(p, h);
            }
            g.DrawLine(p, Pt(b, 50, 58), Pt(b, 50, 76));
            g.DrawLine(p, Pt(b, 37, 77), Pt(b, 63, 77));
            using (GraphicsPath baseP = new GraphicsPath())
            {
                baseP.AddRectangle(RectU(b, 30, 82, 40, 6)); if (locked) g.FillPath(fill, baseP); g.DrawPath(p, baseP);
            }
            if (locked) return;
            if (tier == "silver" || tier == "gold" || tier == "legend") g.DrawLine(d, Pt(b, 34, 31), Pt(b, 66, 31));
            if (tier == "gold" || tier == "legend") g.DrawLine(d, Pt(b, 39, 41), Pt(b, 61, 41));
            if (tier == "gold") { g.DrawLine(d, Pt(b, 46, 68), Pt(b, 54, 68)); }
            if (tier == "legend")
            {
                // A crown of rays above the rim, and a second rim line inside the bowl.
                for (int i = 0; i < 5; i++) { double x = 34 + i * 8; g.DrawLine(d, Pt(b, x, 15), Pt(b, x + (i == 2 ? 0 : (i < 2 ? 1.5 : -1.5)), 6 + Math.Abs(2 - i) * 1.5)); }
                PointF[] inner = Poly(b, 34, 23, 38, 38, 44, 48, 50, 52, 56, 48, 62, 38, 66, 23);
                g.DrawLines(d, inner);
            }
        }

        static void Medal(Graphics g, RectangleF b, string tier, bool locked, Pen p, Pen d, SolidBrush fill)
        {
            PointF[] l = Poly(b, 33, 4, 45, 4, 50, 34, 41, 34), r = Poly(b, 67, 4, 55, 4, 50, 34, 59, 34);
            using (GraphicsPath rp = new GraphicsPath())
            {
                rp.AddPolygon(l); rp.AddPolygon(r);
                if (locked) g.FillPath(fill, rp);
                g.DrawPolygon(p, l); g.DrawPolygon(p, r);
            }
            RectangleF circle = RectU(b, 27, 35, 46, 46), inner = RectU(b, 35, 43, 30, 30);
            if (locked) g.FillEllipse(fill, circle);
            g.DrawEllipse(p, circle);
            if (locked) return;
            if (tier == "silver" || tier == "gold" || tier == "legend") g.DrawEllipse(d, inner);
            if (tier == "gold" || tier == "legend")
            {
                g.DrawPolygon(d, Poly(b, 50, 49, 57, 58, 50, 67, 43, 58));
            }
            if (tier == "legend")
            {
                g.DrawEllipse(d, RectU(b, 21, 29, 58, 58));
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4, cx = 50, cy = 58;
                    g.DrawLine(d, Pt(b, cx + Math.Cos(a) * 30, cy + Math.Sin(a) * 30), Pt(b, cx + Math.Cos(a) * 36, cy + Math.Sin(a) * 36));
                }
            }
        }

        static void Star(Graphics g, RectangleF b, string tier, bool locked, Pen p, Pen d, SolidBrush fill)
        {
            PointF[] outer = StarPts(b, 50, 51, 38, 16.5);
            using (GraphicsPath sp = new GraphicsPath()) { sp.AddPolygon(outer); if (locked) g.FillPath(fill, sp); g.DrawPolygon(p, outer); }
            if (locked) return;
            if (tier == "silver" || tier == "gold" || tier == "legend")
            {
                PointF[] mid = StarPts(b, 50, 51, 24, 10.5);
                g.DrawPolygon(d, mid);
            }
            if (tier == "gold" || tier == "legend")
            {
                g.DrawEllipse(d, RectU(b, 46, 47, 8, 8));
            }
            if (tier == "legend")
            {
                for (int i = 0; i < 5; i++)
                {
                    double a = (-90 + i * 72) * Math.PI / 180;
                    g.DrawLine(d, Pt(b, 50 + Math.Cos(a) * 41, 51 + Math.Sin(a) * 41), Pt(b, 50 + Math.Cos(a) * 46, 51 + Math.Sin(a) * 46));
                }
            }
        }
        static PointF[] StarPts(RectangleF b, double cx, double cy, double ro, double ri)
        {
            PointF[] q = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double a = (-90 + i * 36) * Math.PI / 180, r = i % 2 == 0 ? ro : ri;
                q[i] = Pt(b, cx + Math.Cos(a) * r, cy + Math.Sin(a) * r);
            }
            return q;
        }

        static void Shield(Graphics g, RectangleF b, string tier, bool locked, Pen p, Pen d, SolidBrush fill)
        {
            using (GraphicsPath outer = new GraphicsPath())
            {
                outer.AddLine(Pt(b, 24, 12), Pt(b, 76, 12)); outer.AddLine(Pt(b, 76, 12), Pt(b, 76, 45));
                outer.AddBezier(Pt(b, 76, 45), Pt(b, 76, 62), Pt(b, 63, 79), Pt(b, 50, 89));
                outer.AddBezier(Pt(b, 50, 89), Pt(b, 37, 79), Pt(b, 24, 62), Pt(b, 24, 45));
                outer.CloseFigure();
                if (locked) g.FillPath(fill, outer);
                g.DrawPath(p, outer);
            }
            if (locked) return;
            if (tier == "silver" || tier == "gold" || tier == "legend")
            {
                g.DrawLines(d, Poly(b, 32, 20, 68, 20, 68, 45, 62, 61, 50, 76, 38, 61, 32, 45, 32, 20));
            }
            if (tier == "gold" || tier == "legend")
            {
                g.DrawLines(d, Poly(b, 37, 40, 50, 54, 63, 40));
            }
            if (tier == "legend")
            {
                for (int i = 0; i < 3; i++) { double x = 42 + i * 8; g.DrawLine(d, Pt(b, x, 8), Pt(b, x, 2)); }
                g.DrawLine(d, Pt(b, 50, 22), Pt(b, 50, 74));
            }
        }

        static void Ribbon(Graphics g, RectangleF b, string tier, bool locked, Pen p, Pen d, SolidBrush fill)
        {
            PointF[] tails = Poly(b, 35, 40, 65, 40, 65, 90, 50, 78, 35, 90);
            using (GraphicsPath tp = new GraphicsPath()) { tp.AddPolygon(tails); if (locked) g.FillPath(fill, tp); g.DrawPolygon(p, tails); }
            RectangleF rosette = RectU(b, 36, 11, 28, 28), inner = RectU(b, 43, 18, 14, 14), halo = RectU(b, 31, 6, 38, 38);
            if (locked) g.FillEllipse(fill, rosette);
            g.DrawEllipse(p, rosette);
            if (locked) return;
            if (tier == "silver" || tier == "gold" || tier == "legend") g.DrawEllipse(d, inner);
            if (tier == "gold" || tier == "legend") g.DrawPolygon(d, Poly(b, 50, 20, 54, 25, 50, 30, 46, 25));
            if (tier == "legend")
            {
                g.DrawEllipse(d, halo);
                for (int i = 0; i < 3; i++) { double x = 44 + i * 6; g.DrawLine(d, Pt(b, x, 4), Pt(b, x, 0.5)); }
                g.DrawLine(d, Pt(b, 41, 54), Pt(b, 59, 54));
            }
            else if (tier == "silver") g.DrawLine(d, Pt(b, 40, 54), Pt(b, 60, 54));
        }

        /* ==== headless checks, in the same shape as the other rooms ==== */

        public static void Tests(Action<string, bool> Is)
        {
            string dir = Path.Combine(Path.GetTempPath(), "vizor-trophy-" + Guid.NewGuid().ToString("N"));
            string save = ConfigStore.DataDir; bool motion = PixelForm.Motion;
            try
            {
                Directory.CreateDirectory(dir); ConfigStore.DataDir = dir;
                // Honors loading and damage
                string tf = Path.Combine(dir, "trophies.json");
                Is("trophy: no honors file gives an empty shelf", ReadHonors(tf).Count == 0);
                File.WriteAllText(tf, "{not json", Encoding.UTF8);
                Is("trophy: a broken honors file gives an empty shelf", ReadHonors(tf).Count == 0 && File.ReadAllText(tf) == "{not json");
                File.WriteAllText(tf, "{\"honors\":[{\"id\":\"a\",\"shape\":\"cup\",\"tier\":\"gold\",\"title\":\"A\",\"when\":\"2026\",\"line\":\"line\",\"centerpiece\":true},{\"shape\":\"bogus\",\"tier\":\"bogus\",\"title\":\"B\"},{\"title\":\"\"}]}", Encoding.UTF8);
                List<Award> hs = ReadHonors(tf);
                Is("trophy: honors parse shape, tier, line and centerpiece", hs.Count == 2 && hs[0].Shape == "cup" && hs[0].Tier == "gold" && hs[0].Centerpiece && hs[0].When == "2026" && hs[1].Shape == "star" && hs[1].Tier == "bronze");
                Is("trophy: titles without words are dropped", hs.All(x => x.Title != ""));

                // Built-ins read only real files and never invent progress
                File.Delete(tf);
                Trophy m = new Trophy { Host = new Lounge(true), R = new Rectangle(0, 62, 760, 480) };
                m.Clock = delegate { return new DateTime(2026, 12, 26, 14, 0, 0); };
                m.Enter();
                Award[] b = m.Items.ToArray();
                Is("trophy: eight badges are built in", b.Length == 8 && Defs.Length == 8 && b.All(x => x.Builtin && x.Locked && x.Progress == 0));
                Is("trophy: empty room keeps the plinth empty and selects first badge", m.CenterIndex < 0 && m.Honors.Count == 0 && m.Selected == 0);
                Is("trophy: no achievements file is made when nothing is earned", !File.Exists(AchFile));
                m.Leave();

                // Fixture sources for every badge
                File.WriteAllText(Path.Combine(dir, "inky.json"), "{\"turns\":50,\"good\":3,\"days\":7,\"failed\":1}", Encoding.UTF8);
                File.WriteAllText(Path.Combine(dir, "lounge.json"), "{\"blocks.best\":2500,\"mines.best.0\":41.3,\"mines.best.2\":188.6}", Encoding.UTF8);
                File.WriteAllText(Path.Combine(dir, "queue.json"), "{\"waiting\":[],\"clean_done\":[\"a\",\"b\",\"c\"]}", Encoding.UTF8);
                File.WriteAllText(Path.Combine(dir, "deck.json"), "{\"focus\":{\"state\":\"focus\",\"until\":\"2026-12-26T15:00:00+07:00\"}}", Encoding.UTF8);
                File.WriteAllText(Path.Combine(dir, "chess-trainer.json"), "{\"positions\":[{\"learned\":true},{\"learned\":true},{\"learned\":true},{\"learned\":true},{\"learned\":true},{\"learned\":false}]}", Encoding.UTF8);
                DateTime day = new DateTime(2026, 12, 26, 14, 0, 0);
                m.Clock = delegate { return day; };
                m.Enter();
                Func<string, Award> find = id => m.Items.First(x => x.Id == id);
                Is("trophy: real inky turns unlock Turned Fifty", !find("turned-fifty").Locked && find("turned-fifty").When == "26 Dec 2026");
                Is("trophy: real inky days unlock Seven-Day Itch", !find("seven-day-itch").Locked);
                Is("trophy: blocks best below the mark shows real progress", find("block-party").Locked && find("block-party").Progress == 2500 && find("block-party").Target == 10000);
                Is("trophy: two mines boards show 2 / 3", find("mine-over-matter").Locked && find("mine-over-matter").Progress == 2 && find("mine-over-matter").Target == 3);
                Is("trophy: three clean queue tasks unlock Queued & True", !find("queued-and-true").Locked);
                Is("trophy: a running focus block unlocks In The Zone", !find("in-the-zone").Locked);
                Is("trophy: five learned drills unlock Drill Bit", !find("drill-bit").Locked);
                Is("trophy: daytime leaves Night Owl locked at 0 / 1", find("night-owl").Locked && find("night-owl").Progress == 0 && find("night-owl").Target == 1);
                Is("trophy: unlock times are written to achievements.json", File.Exists(AchFile) && J.Obj(File.ReadAllText(AchFile)).ContainsKey("turned-fifty"));
                bool blind; Dictionary<string, DateTime> stored = ReadUnlocked(AchFile, out blind);
                Is("trophy: achievements file is whole JSON and leaves no .new", !blind && stored["turned-fifty"] == day && !File.Exists(AchFile + ".new"));

                // An unlocked badge never re-locks, even when the source is gone or broken
                File.Delete(Path.Combine(dir, "inky.json")); File.Delete(Path.Combine(dir, "queue.json"));
                File.WriteAllText(Path.Combine(dir, "chess-trainer.json"), "]] broken", Encoding.UTF8);
                File.Delete(Path.Combine(dir, "lounge.json"));
                Trophy again = new Trophy { Host = new Lounge(true), R = new Rectangle(0, 62, 760, 480) };
                again.Clock = delegate { return new DateTime(2026, 12, 27, 2, 30, 0); };
                again.Enter();
                Is("trophy: unlocked badges stay unlocked after their sources vanish", !again.Items.First(x => x.Id == "turned-fifty").Locked && again.Items.First(x => x.Id == "turned-fifty").When == "26 Dec 2026");
                Is("trophy: Night Owl unlocks after midnight and records its own time", !again.Items.First(x => x.Id == "night-owl").Locked && again.Items.First(x => x.Id == "night-owl").UnlockedAt == new DateTime(2026, 12, 27, 2, 30, 0));
                Is("trophy: vanished sources show zero, not made-up progress", again.Items.First(x => x.Id == "mine-over-matter").Locked && again.Items.First(x => x.Id == "mine-over-matter").Progress == 0 && again.Items.First(x => x.Id == "block-party").Progress == 0);

                // A locked achievements file is not written over
                string before = File.ReadAllText(AchFile);
                bool blockedShot = false;
                using (new FileStream(AchFile, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    File.WriteAllText(Path.Combine(dir, "inky.json"), "{\"turns\":999,\"days\":99}", Encoding.UTF8);
                    Trophy blocked = new Trophy { Host = new Lounge(true), R = new Rectangle(0, 62, 760, 480) };
                    blocked.Clock = delegate { return day; }; blocked.Enter();
                    blockedShot = blocked.Dry == false;
                    blocked.Leave();
                }
                Is("trophy: a file in use is read blind and left alone", File.ReadAllText(AchFile) == before && blockedShot && !File.Exists(AchFile + ".new"));
                Trophy clean = new Trophy { Host = new Lounge(true), R = new Rectangle(0, 62, 760, 480) };
                clean.Clock = delegate { return day; }; clean.Enter();
                Is("trophy: new unlocks merge with old ones", !clean.Items.First(x => x.Id == "turned-fifty").Locked && !clean.Items.First(x => x.Id == "seven-day-itch").Locked);
                clean.Leave();

                // Corrupt achievements file falls back or starts empty without a crash
                File.WriteAllText(AchFile, "{oops", Encoding.UTF8);
                File.Delete(AchFile + ".bak");
                Trophy corrupt = new Trophy { Host = new Lounge(true), R = new Rectangle(0, 62, 760, 480) };
                corrupt.Clock = delegate { return day; }; corrupt.Enter();
                Is("trophy: a damaged achievements file is no crash", corrupt.Items.Count == 8);
                corrupt.Leave();

                // Interaction: hover previews, click selects, arrows move, Escape is left to the Lounge
                string save2 = ConfigStore.DataDir;
                Directory.CreateDirectory(Path.Combine(dir, "hall"));
                string hallDir = Path.Combine(dir, "hall"); ConfigStore.DataDir = hallDir;
                File.WriteAllText(Path.Combine(hallDir, "trophies.json"), "{\"honors\":[{\"id\":\"one\",\"shape\":\"cup\",\"tier\":\"legend\",\"title\":\"First Honor\",\"when\":\"2026\",\"line\":\"A line\",\"centerpiece\":true},{\"id\":\"two\",\"shape\":\"medal\",\"tier\":\"silver\",\"title\":\"Second Honor\",\"when\":\"2025\",\"line\":\"Another line\"},{\"id\":\"three\",\"shape\":\"star\",\"tier\":\"gold\",\"title\":\"Third Honor\",\"when\":\"2024\",\"line\":\"Third line\"}]}", Encoding.UTF8);
                File.WriteAllText(Path.Combine(hallDir, "lounge.json"), "{\"mines.best.0\":42.1}", Encoding.UTF8);
                Trophy hall = new Trophy { Host = new Lounge(true), R = new Rectangle(0, 62, 760, 480) };
                hall.Clock = delegate { return day; }; hall.Enter();
                Is("trophy: centerpiece is selected first", hall.CenterIndex == 0 && hall.Selected == 0 && hall.Items.Count == 11);
                bool preview;
                Award shown = hall.Shown(out preview);
                Is("trophy: selected item owns the detail strip", shown != null && shown.Title == "First Honor" && !preview);
                Rectangle slot2 = hall.SlotRect(2);
                hall.Drag(new Point(slot2.X + 10, slot2.Y + 10));
                shown = hall.Shown(out preview);
                Is("trophy: hover previews another item without selecting it", hall.Hover == 2 && hall.Selected == 0 && shown != null && shown.Title == "Third Honor" && preview);
                hall.Drag(new Point(0, 62));   // outside every slot
                Award after = hall.Shown(out preview);
                Is("trophy: leaving a slot ends the preview", hall.Hover == -1 && after != null && after.Title == "First Honor" && !preview);
                hall.Key(Keys.Right);
                Is("trophy: right arrow selects next and clears preview", hall.Selected == 1 && hall.Hover == -1);
                hall.Key(Keys.Left); hall.Key(Keys.Left);
                Is("trophy: left arrow wraps around", hall.Selected == hall.Items.Count - 1);
                hall.Key(Keys.Up);
                Is("trophy: up arrow steps back", hall.Selected == hall.Items.Count - 2);
                Is("trophy: Escape stays with the Lounge", !hall.Key(Keys.Escape) && !hall.Key(Keys.Control | Keys.Right));
                List<Hit> hits = new List<Hit>(); hall.Lay(hits);
                Hit h = hits.FirstOrDefault(x => x.Label == "trophy3");
                Is("trophy: every visible award has a hit", hits.Count == 3 + 8 && h != null);
                if (h != null) h.Do();
                Is("trophy: click selects that award", hall.Selected == 3);
                Rectangle bs = hall.SlotRect(hall.Honors.Count + 2);
                hall.Press(new Point(bs.X + 5, bs.Y + 5), MouseButtons.Left);
                Is("trophy: press on a badge selects it too", hall.Selected == hall.Honors.Count + 2);
                Is("trophy: no two hit rectangles overlap", !AnyOverlap(hits));

                // Motion and leaving
                PixelForm.Motion = true; hall.Leave();
                Is("trophy: leaving stops the glint clock", !hall.Live);
                double t0 = hall.T; hall.Step(0.1);
                Is("trophy: nothing moves after leaving", hall.T == t0 && hall.Hover == -1);
                hall.Enter(); double t1 = hall.T; hall.Step(0.05);
                Is("trophy: the glint runs while the room is open", hall.Live && hall.T > t1);
                PixelForm.Motion = false;
                Is("trophy: reduced motion stops the glint", !hall.Live);
                double t2 = hall.T; hall.Step(0.05);
                Is("trophy: reduced motion holds still", hall.T == t2);

                // Drawing holds for every state without throwing or writing honors
                string honorsBefore = File.ReadAllText(Path.Combine(hallDir, "trophies.json"));
                PixelForm.Motion = false;
                Bitmap pic = new Bitmap(760, 570);
                using (Graphics g = Graphics.FromImage(pic)) { Px.Prep(g); hall.Draw(g); }
                pic.Dispose();
                Is("trophy: drawing leaves trophies.json untouched", File.ReadAllText(Path.Combine(hallDir, "trophies.json")) == honorsBefore);
                File.WriteAllText(Path.Combine(hallDir, "trophies.json"), "{not json", Encoding.UTF8);
                hall.Enter();
                using (Graphics g = Graphics.FromImage(new Bitmap(10, 10))) hall.Draw(g);
                Is("trophy: a damaged honors file still draws", hall.Honors.Count == 0 && hall.CenterIndex == -1 && hall.Selected == 0);
                hall.Shut();
                ConfigStore.DataDir = save2;
            }
            catch (Exception e)
            {
                Is("trophy: unexpected " + e.GetType().Name + ": " + e.Message, false);
            }
            finally
            {
                ConfigStore.DataDir = save; PixelForm.Motion = motion;
                try { Directory.Delete(dir, true); } catch { }
            }
        }
        static bool AnyOverlap(List<Hit> hits)
        {
            for (int i = 0; i < hits.Count; i++) for (int j = i + 1; j < hits.Count; j++) if (Rectangle.Intersect(hits[i].R, hits[j].R).Width > 0 && Rectangle.Intersect(hits[i].R, hits[j].R).Height > 0) return true;
            return false;
        }
    }
}
