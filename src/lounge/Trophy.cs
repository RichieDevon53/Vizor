using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Vizor.Deck
{
    // One item on show: a personal honor from trophies.json, or a badge earned inside Vizor.
    class Award
    {
        public string Id = "", Shape = "cup", Tier = "bronze", Title = "", When = "", Line = "", Source = "";
        public bool Centerpiece, Locked, Builtin;
        public int Progress, Target = 1;
        public DateTime UnlockedAt = DateTime.MinValue;
    }

    // What the app really persists, read once when the room is entered.
    class TrophySnapshot
    {
        public int InkyTurns, InkyDays, MinesCleared, QueueClean, DrillsLearned;
        public double BlocksBest;
        public bool FocusOn;
    }

    // The trophy cabinet: walnut furniture with real 3D trophies, drawn by a page of our own in Microsoft's browser control.
    // This side reads the files, decides what is earned, and lists it all in plain words when the browser is missing.
    class Trophy : Mode
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture; static Trophy() { Web.Ready(); }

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
        public Func<DateTime> Clock = delegate { return DateTime.Now; };
        public int CenterIndex { get { return center; } }
        public bool Dry { get { return dry; } }

        Dictionary<string, DateTime> unlocked = new Dictionary<string, DateTime>();
        bool away = true, loaded, dry, blindAch;
        int center = -1, unlockedBadges;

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
            loaded = true;
            Items.Clear(); Honors.Clear(); unlocked.Clear();
            center = -1; unlockedBadges = 0; blindAch = false;

            Honors.AddRange(ReadHonors(HonorsFile));

            for (int i = 0; i < Honors.Count; i++) if (Honors[i].Centerpiece) { center = i; break; }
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
                a.Source = def.Source; a.Target = def.Target; a.Builtin = true;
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

        }

        /* ==== the page ==== */

        const string Site = "https://trophies.vizor.invalid/";   // never looked up: Vizor answers it itself, from its own exe
        static readonly string[] files = { "page.html", "trophy.js", "SpaceGrotesk-Medium.ttf", "SpaceGrotesk-Bold.ttf", "IBMPlexMono-Regular.ttf", "IBMPlexMono-SemiBold.ttf" };
        static readonly string[] rooms = { "ORBIT", "PET", "MUSIC", "TV", "GAMES" };
        Control box, fresh; Task making; string state = "opening"; int visit, scroll; bool up;      // state: opening, ready, or why there is no cabinet. up: the page can take messages
        public override string Name { get { return "TROPHIES"; } }
        public override Space Fill { get { return Space.Whole; } }
        public override string Foot { get { return state == "ready" ? "Move to tilt   Click takes a trophy out   Wheel, drag or arrows for the next cabinet" : "Wheel scrolls   Esc closes"; } }
        public override bool Live { get { return false; } }

        // What the cabinet holds, as the page takes it.
        public string Contents()
        {
            return J.Text(new Dictionary<string, object> { { "type", "fill" }, { "skin", He.Key }, { "still", !Lounge.Moves },
                { "honors", Honors.Select((a, i) => new Dictionary<string, object> { { "id", "honor" + i }, { "shape", a.Shape }, { "tier", a.Tier }, { "title", a.Title }, { "when", a.When }, { "line", a.Line }, { "centerpiece", i == center } }).ToList() },
                { "earned", Items.Where(a => a.Builtin).Select(a => new Dictionary<string, object> { { "id", a.Id }, { "shape", a.Shape }, { "tier", a.Tier }, { "title", a.Title }, { "when", a.When }, { "line", a.Line }, { "locked", a.Locked }, { "have", a.Progress }, { "need", a.Target } }).ToList() } });
        }
        public override async void Enter()
        {
            away = false; Reload(); if (Host.Fake) return; int turn = ++visit;
            try
            {
                if (box == null) { state = "opening"; if (making == null || making.IsCompleted) making = Make(); await making; if (turn != visit || away) return; }
                else { Wake(box); if (up) Send(box, Contents()); }
                box.Bounds = Screen_(); box.Visible = true; if (Form.ActiveForm == Host) box.Focus();
            }
            catch (Exception e) { Broken(e); }
            Host.Invalidate();
        }
        void Broken(Exception e)
        {
            Log.Write("trophies: " + e.GetType().Name + " " + e.Message); Drop(); Web.Forget();
            state = e.GetType().Name == "WebView2RuntimeNotFoundException" ? "The cabinet needs Microsoft's WebView2 runtime. Here is the list." : "The cabinet did not open. Here is the list.";
        }
        void Drop() { if (fresh != null) fresh.Dispose(); if (box != null) box.Dispose(); box = fresh = null; up = false; }
        public override void Leave() { away = true; visit++; if (box == null) return; box.Visible = false; try { if (up) Send(box, "{\"type\":\"sleep\"}"); Sleep_(box); } catch (Exception e) { Log.Write("trophies rest: " + e.GetType().Name); } }
        public override void Shut() { away = true; visit++; Drop(); state = "opening"; }
        Rectangle Screen_() { int k = PixelForm.K; return new Rectangle(R.X * k + 1, R.Y * k, Math.Max(1, R.Width * k - 2), Math.Max(1, R.Height * k)); }
        public override void Fitted() { if (box != null) box.Bounds = Screen_(); scroll = 0; }
        void Heard(string m)
        {
            if (m == "hello") { up = true; if (box != null || fresh != null) Send(box ?? fresh, Contents()); return; } if (away) return;
            if (m == "ready") { state = "ready"; Host.Invalidate(); } else if (m == "leave") Host.Away(); else if (m == "tab") Host.Next(); else if (m == "lost") { Broken(new InvalidOperationException("the graphics driver stopped")); Host.Invalidate(); }
            else if (m.StartsWith("room:") && rooms.Contains(m.Substring(5))) { Host.Go(m.Substring(5)); Host.Focus(); }
        }
        // Browser types stay inside these methods, so the rest works without them.
        [MethodImpl(MethodImplOptions.NoInlining)]
        async Task Make()
        {
            CoreWebView2Environment env = await Web.Env(); WebView2 v = new WebView2 { Visible = false, DefaultBackgroundColor = He.T.Bg }; fresh = v; up = false; v.Bounds = Screen_(); Host.Controls.Add(v);
            await v.EnsureCoreWebView2Async(env); CoreWebView2 c = v.CoreWebView2; c.Settings.AreDevToolsEnabled = false; c.Settings.AreDefaultContextMenusEnabled = false; c.Settings.IsStatusBarEnabled = false; c.Settings.IsZoomControlEnabled = false; c.Settings.AreHostObjectsAllowed = false;
            c.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            c.WebResourceRequested += delegate(object o, CoreWebView2WebResourceRequestedEventArgs e)
            {
                string n = e.Request.Uri.StartsWith(Site) ? e.Request.Uri.Substring(Site.Length) : "?"; if (n == "") n = files[0]; Stream d = files.Contains(n) ? Assembly.GetExecutingAssembly().GetManifestResourceStream(n.EndsWith(".ttf") ? n : "trophy." + n) : null; if (e.Request.Uri.StartsWith("data:") || e.Request.Uri.StartsWith("blob:")) return;
                e.Response = d == null ? env.CreateWebResourceResponse(null, 404, "Not Found", "") : env.CreateWebResourceResponse(d, 200, "OK", "Content-Type: " + (n.EndsWith(".html") ? "text/html; charset=utf-8" : n.EndsWith(".js") ? "text/javascript; charset=utf-8" : "font/ttf") + "\r\nContent-Security-Policy: default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; font-src 'self'; img-src data: blob:");
            };
            c.WebMessageReceived += delegate(object o, CoreWebView2WebMessageReceivedEventArgs e) { if (!e.Source.StartsWith(Site)) return; string m; try { m = e.TryGetWebMessageAsString(); } catch (ArgumentException) { return; } Host.BeginInvoke((Action)delegate { if (v == box || v == fresh) Heard(m); }); };
            c.NavigationStarting += delegate(object o, CoreWebView2NavigationStartingEventArgs e) { if (e.Uri != Site) e.Cancel = true; }; c.NewWindowRequested += delegate(object o, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
            c.ProcessFailed += delegate(object o, CoreWebView2ProcessFailedEventArgs e) { CoreWebView2ProcessFailedKind k = e.ProcessFailedKind; if (k == CoreWebView2ProcessFailedKind.RenderProcessExited || k == CoreWebView2ProcessFailedKind.BrowserProcessExited) Host.BeginInvoke((Action)delegate { if (v != box && v != fresh) return; Broken(new InvalidOperationException(k.ToString())); Host.Invalidate(); }); };
            c.Navigate(Site); box = v; fresh = null;
        }
        [MethodImpl(MethodImplOptions.NoInlining)] static void Send(Control v, string json) { CoreWebView2 c = ((WebView2)v).CoreWebView2; if (c != null) c.PostWebMessageAsJson(json); }
        [MethodImpl(MethodImplOptions.NoInlining)] static void Wake(Control v) { CoreWebView2 c = ((WebView2)v).CoreWebView2; if (c != null && c.IsSuspended) c.Resume(); }
        [MethodImpl(MethodImplOptions.NoInlining)] static async void Sleep_(Control v) { try { await Task.Delay(300); CoreWebView2 c = v.IsDisposed || v.Visible ? null : ((WebView2)v).CoreWebView2; if (c != null) await c.TrySuspendAsync(); } catch (InvalidOperationException) { }   // opened again before it slept
            catch (Exception e) { Log.Write("trophies sleep: " + e.GetType().Name); } }

        /* ==== the same in words, while there is no cabinet ==== */

        const int Row = 42;
        int Most { get { return Math.Max(0, Items.Count * Row + 44 - R.Height); } }
        public override void Wheel(int d) { scroll = Math.Max(0, Math.Min(Most, scroll - Math.Sign(d) * Row)); Host.Invalidate(); }
        public override bool Key(Keys k) { if (k != Keys.Up && k != Keys.Down && k != Keys.PageUp && k != Keys.PageDown) return false; int d = k == Keys.Up ? Row : k == Keys.Down ? -Row : k == Keys.PageUp ? R.Height / 2 : -R.Height / 2; scroll = Math.Max(0, Math.Min(Most, scroll - d)); Host.Invalidate(); return true; }
        public override void Lay(List<Hit> hits) { if (!loaded) Reload(); }   // not from Draw: loading reads the sources and may write achievements.json
        public override void Draw(Graphics g)
        {
            Skin t = He.T; He.Fill(g, t.Bg, R.X, R.Y, R.Width, R.Height); if (state == "ready" && box != null) return;
            if (state == "opening" && !Host.Fake) { string a = "Lighting the cabinet"; He.Text(g, a, He.Name, t.Fg2, R.X + (R.Width - He.Width(a, He.Name)) / 2, R.Y + R.Height / 2 - 10); return; }
            int y = R.Y + 40 - scroll; for (int i = 0; i < Items.Count; i++, y += Row)
            {
                if (y < R.Y + 34 || y > R.Bottom) continue; Award a = Items[i]; He.Fill(g, t.Border, R.X + 14, y + Row - 4, R.Width - 28, 1); string right = a.Builtin && a.Locked ? a.Progress.ToString("N0", Inv) + " / " + a.Target.ToString("N0", Inv) : a.When; float w = He.Width(right, He.Small);
                He.Fill(g, a.Locked ? t.Strong : t.Accent, R.X + 14, y + 5, 3, 28); He.Text(g, He.Fit(a.Title, He.Name, R.Width - 60 - w), He.Name, a.Locked ? t.Fg2 : t.Fg, R.X + 26, y); He.Text(g, He.Fit(a.Line, He.Small, R.Width - 42), He.Small, t.Fg3, R.X + 26, y + 20); He.Text(g, right, He.Small, t.Fg2, R.Right - 14 - w, y + 3);
            }
            He.Fill(g, t.Bg, R.X, R.Y, R.Width, 34); He.Text(g, He.Fit(state == "opening" ? Honors.Count == 0 ? "Your first honor stands here" : "Trophies" : state, He.Small, R.Width - 140), He.Small, t.Fg, R.X + 14, R.Y + 11); string n = unlockedBadges + " / " + Defs.Length + " EARNED"; He.Text(g, n, He.SmallB, t.Fg3, R.Right - 14 - He.Width(n, He.SmallB), R.Y + 11); He.Fill(g, t.Border, R.X, R.Y + 33, R.Width, 1);
        }
        public override void Demo(string s) { dry = true; DateTime now = new DateTime(2026, 12, 26, 14, 0, 0); Clock = delegate { return now; }; Reload(); if (s == "missing") state = "The cabinet needs Microsoft's WebView2 runtime. Here is the list."; }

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
                Is("trophy: an empty room keeps the plinth empty", m.CenterIndex < 0 && m.Honors.Count == 0);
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
                Is("trophy: the centerpiece is known", hall.CenterIndex == 0 && hall.Items.Count == 11);
                object page = J.Obj(hall.Contents()); List<object> hs_ = J.List(J.Get(page, "honors")), es_ = J.List(J.Get(page, "earned"));
                Is("trophy: the page gets every honor and achievement", hs_.Count == 3 && es_.Count == 8 && J.Yes(hs_[0], "centerpiece") && !J.Yes(hs_[1], "centerpiece") && J.Str(hs_[0], "title") == "First Honor");
                Is("trophy: with the real progress", es_.Any(x => J.Str(x, "id") == "mine-over-matter" && J.Num(x, "have") == 1 && J.Num(x, "need") == 3 && J.Yes(x, "locked")));
                Is("trophy: Escape stays with the Lounge", !hall.Key(Keys.Escape) && !hall.Key(Keys.Control | Keys.Right));
                Is("trophy: all files of the page travel in the exe", files.All(f => { using (Stream d = Assembly.GetExecutingAssembly().GetManifestResourceStream(f.EndsWith(".ttf") ? f : "trophy." + f)) return d != null && d.Length > 1000; }));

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
                Is("trophy: a damaged honors file still draws", hall.Honors.Count == 0 && hall.CenterIndex == -1);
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
    }
}
