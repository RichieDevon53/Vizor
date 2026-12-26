using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    enum Mood { Idle, Busy, Waiting, Happy, Ink, Sleep }

    // A piece of armour, earned once and kept for good.
    class Prize
    {
        public string Name, What; public int Need, Slot; public Func<Inky, int> Have;   // Slot: 0 back, 1 visor colour, 2 shoulders, 3 visor shape, 4 arms
        public bool Won(Inky i) { return Have(i) >= Need; }
        public double Part(Inky i) { return He.Clamp(Have(i) / (double)Need); }
    }

    // The pet's life. It exists as long as Vizor runs, also when no page shows it.
    // Everything he does comes from a session. He grows with finished turns and can lose nothing.
    class Inky
    {
        public const int Arms = 8, SleepAfter = 600;
        public static readonly Prize[] Prizes = {
            new Prize { Name = "Shoulder plates", What = "turns finished", Need = 10, Slot = 2, Have = i => i.Turns },
            new Prize { Name = "Pearl visor", What = "days with a finished turn", Need = 7, Slot = 1, Have = i => i.Days },
            new Prize { Name = "Twin visor", What = "turns with passing tests", Need = 25, Slot = 3, Have = i => i.Good },
            new Prize { Name = "Steel ridge", What = "turns finished", Need = 100, Slot = 0, Have = i => i.Turns },
            new Prize { Name = "Running lights", What = "turns finished between 22:00 and 5:00", Need = 40, Slot = 4, Have = i => i.Night },
            new Prize { Name = "Light crest", What = "turns finished", Need = 1000, Slot = 0, Have = i => i.Turns } };

        public Action Changed = delegate { };
        public int Turns, Good, Failed, Days, Night, Wear; public DateTime Born = DateTime.Today, LastDay = DateTime.MinValue;
        public readonly Sess[] Arm = new Sess[Arms];              // who holds which arm
        public Mood Mood = Mood.Idle; public bool Music, News; public void Bring(bool news) { if (news == News) return; News = news; Changed(); }   // News: he holds a paper
        public readonly List<Letter> Mail = new List<Letter>(); public Func<double> Gone = () => 0; public const double Long = 300;   // turns that ended while nobody was at the computer for five minutes; kept until read or until Vizor ends
        public string Blot = ""; public DateTime BlotAt = DateTime.MinValue;   // the test that failed last, or the session
        public Func<DateTime> Clock = () => DateTime.Now;         // tests move the time
        public int Eyes; bool Watched { get { return Eyes > 0; } }   // how many windows show him: only then music is asked for

        // One session as Inky follows it. First: the cursor of the first lot of events, which is history.
        class Trail { public Sess S; public long First, At, Gen; public string Epoch = ""; public bool Fresh = true, Run, Up, Tail; public readonly HashSet<long> Counted = new HashSet<long>(); }
        readonly Dictionary<string, Trail> trails = new Dictionary<string, Trail>(); readonly string file; Gateway gw; System.Windows.Forms.Timer clock; readonly Tune tune = new Tune();
        DateTime started, busyAt, happyTo, inkTo, dirtyAt = DateTime.MaxValue, tuneAt = DateTime.MinValue;

        public Inky(string file) { this.file = file; started = busyAt = Clock(); Load(); }
        public void Watch(Gateway g)
        {
            gw = g; started = busyAt = Clock(); g.T.Raw += Hear;
            clock = new System.Windows.Forms.Timer { Interval = 1000 }; clock.Tick += delegate { try { Tick(); } catch (Exception e) { Log.Write("inky: " + e.GetType().Name); } }; clock.Start(); Tick();
        }
        public void Shut() { if (clock != null) { clock.Stop(); clock.Dispose(); clock = null; } if (gw != null) gw.T.Raw -= Hear; if (dirtyAt != DateTime.MaxValue) Save(); tune.Stop(); }

        /* ---- growing ---- */
        // 0 for a newborn, 1 when grown up at 1500 turns. The first turns show most.
        public double Growth { get { return Math.Min(1, Math.Log(1 + Turns / 6.0) / Math.Log(1 + 1500 / 6.0)); } }
        public Prize Next { get { return Prizes.Where(p => !p.Won(this)).OrderByDescending(p => p.Part(this)).FirstOrDefault(); } }
        public bool Wears(int i) { return (Wear >> i & 1) == 1 && Prizes[i].Won(this); }
        // One thing per place.
        public void Dress(int i)
        {
            if (!Prizes[i].Won(this)) return; bool on = Wears(i); for (int k = 0; k < Prizes.Length; k++) if (Prizes[k].Slot == Prizes[i].Slot) Wear &= ~(1 << k); if (!on) Wear |= 1 << i; Dirty(); Changed();
        }
        // Somebody played with him.
        public void Touch() { busyAt = Clock(); Feel(); }

        /* ---- what the sessions do ---- */
        static bool Inside(string type) { return type == "message.start" || type == "message.delta" || type == "reasoning.delta" || type.StartsWith("tool."); }
        void Hear(Sess s, string type, object p) { try { Note(s, type, p); } catch (Exception e) { Log.Write("inky: " + e.GetType().Name); } }
        void Note(Sess s, string type, object p)
        {
            if (type.StartsWith("subagent.")) return; Trail t = Of(s); if (t.Fresh) { t.Fresh = false; t.First = t.At = s.Cursor; t.Epoch = s.Epoch ?? ""; } if (s.Active) t.Up = true;
            // The first lot replays what was before Vizor looked. A later lot that does not move on is a replay too.
            bool past = s.Cursor <= t.First && (s.Epoch ?? "") == t.Epoch && t.At == t.First; if (!past && (s.Epoch ?? "") == t.Epoch && s.Cursor < t.At) return;
            if (!past && (s.Epoch ?? "") != t.Epoch) { t.Epoch = s.Epoch ?? ""; t.First = -1; } t.At = s.Cursor;
            if (type == "message.complete")
            {
                bool ran = t.Run; long gen = ran ? t.Gen : s.Gen; t.Run = false; t.Tail = past;
                if (!past && (ran || gen > 0 && !t.Counted.Contains(gen))) Finish(t, gen, J.Str(p, "outcome") != "" ? J.Str(p, "outcome") : J.Str(p, "status"));
            }
            else if (Inside(type) && !t.Run && (s.Gen == 0 && type == "message.start" || s.Gen > 0 && !t.Counted.Contains(s.Gen) || past)) { t.Run = true; t.Tail = false; t.Gen = s.Gen; }
        }
        Trail Of(Sess s)
        {
            Trail t; if (!trails.TryGetValue(s.Id, out t)) trails[s.Id] = t = new Trail { S = s };
            else if (t.S != s) { t.S = s; t.Fresh = true; t.Run = t.Up = t.Tail = false; }   // it left the list and came back: its log is read again from before
            return t;
        }
        void Finish(Trail t, long gen, string outcome)
        {
            if (gen > 0 && !t.Counted.Add(gen)) return; DateTime now = Clock(); busyAt = now;
            if (outcome == "interrupted" || outcome == "cancelled") return;                       // you stopped it: nothing finished, nothing went wrong
            bool bad = outcome == "failed" || outcome == "error"; string fail = t.S.Did.Tests.Where(x => x.Bad).SelectMany(x => x.Fails).FirstOrDefault() ?? ""; if (fail != "" || bad) { Blot = fail != "" ? fail : Tracker.Name(t.S); BlotAt = now; }
            if (Gone() >= Long) { Mail.RemoveAll(m => m.Sid == t.S.Id); Mail.Add(new Letter { S = t.S, Sid = t.S.Id, Title = Tracker.Name(t.S), At = now, Bad = bad }); if (Mail.Count > 20) Mail.RemoveAt(0); }
            if (outcome == "failed" || outcome == "error") { Failed++; inkTo = now.AddSeconds(5); happyTo = DateTime.MinValue; }
            else
            {
                List<Facts.Run> l = t.S.Did.Tests; bool good = l.Any(x => x.Ok) && !l.Any(x => x.Bad); bool[] had = Prizes.Select(x => x.Won(this)).ToArray();
                Turns++; if (good) { Good++; happyTo = now.AddSeconds(6); } if (now.Hour >= 22 || now.Hour < 5) Night++; if (now.Date > LastDay) { LastDay = now.Date; Days++; }
                // A new thing is put on when its place is free.
                for (int i = 0; i < Prizes.Length; i++) if (!had[i] && Prizes[i].Won(this) && !Enumerable.Range(0, Prizes.Length).Any(k => Wears(k) && Prizes[k].Slot == Prizes[i].Slot)) Wear |= 1 << i;
            }
            Dirty(); Feel(); Changed();
        }

        public void Tick()
        {
            DateTime now = Clock(); List<Sess> all = gw == null ? new List<Sess>() : gw.T.All.Values.ToList();
            foreach (Sess s in all)
            {
                Trail t; if (s.Active) Of(s).Up = true; else if (trails.TryGetValue(s.Id, out t) && t.S == s && t.Up)
                {
                    // It went quiet and its last event never came, or it was over before the first look. Right after a start that could be a turn counted before.
                    t.Up = false; if (s.Expect) continue; bool lost = t.Run, quick = t.Tail && (now - started).TotalSeconds > 60; t.Run = t.Tail = false; if (lost || quick) Finish(t, lost ? t.Gen : s.Gen, lost ? "" : s.Outcome);   // after a lost end, Outcome still tells about the turn before
                }
            }
            if (trails.Count > 300) foreach (string k in trails.Keys.Where(k => !all.Any(s => s.Id == k)).ToList()) trails.Remove(k);
            foreach (Letter m in Mail) if (m.Text == "" && !m.S.Active) m.Text = m.S.LastReply;   // what it said then, not what a later turn says
            bool moved = Hold(all); if (all.Any(s => s.Active)) busyAt = now;
            bool was = Music; if (Watched && (now - tuneAt).TotalSeconds >= 5) { tuneAt = now; tune.Ask(); } Music = Watched && tune.Plays; Feel(); if (moved || was != Music) Changed();
            if (now >= dirtyAt) Save();
        }
        static readonly int[] order = { 0, 7, 1, 6, 2, 5, 3, 4 };   // the arms in front are taken first
        // A session keeps its arm for as long as it works.
        bool Hold(List<Sess> all)
        {
            bool moved = false; for (int i = 0; i < Arms; i++) if (Arm[i] != null && (!Arm[i].Active || !all.Contains(Arm[i]))) { Arm[i] = null; moved = true; }
            foreach (Sess s in all.Where(x => x.Active && Array.IndexOf(Arm, x) < 0).OrderBy(x => x.Status == "waiting" ? 0 : 1).ThenBy(x => x.Since)) { int free = Array.FindIndex(order, i => Arm[i] == null); if (free < 0) break; Arm[order[free]] = s; moved = true; }
            return moved;
        }
        public static Mood Judge(DateTime now, bool waits, bool works, DateTime happyTo, DateTime inkTo, double quiet) { return now < inkTo ? Mood.Ink : now < happyTo ? Mood.Happy : waits ? Mood.Waiting : works ? Mood.Busy : quiet >= SleepAfter ? Mood.Sleep : Mood.Idle; }
        void Feel()
        {
            DateTime now = Clock(); IEnumerable<Sess> all = gw == null ? Arm.Where(s => s != null) : gw.T.All.Values;
            Mood m = Judge(now, all.Any(s => s.Status == "waiting"), all.Any(s => s.Active), happyTo, inkTo, (now - busyAt).TotalSeconds); if (m == Mood) return; Mood = m; Changed();
        }

        /* ---- what is kept: counts and dates ---- */
        void Dirty() { if (dirtyAt == DateTime.MaxValue) dirtyAt = Clock().AddSeconds(20); }
        static string Day(DateTime d) { return d == DateTime.MinValue ? "" : d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture); }
        static DateTime Day(string s) { DateTime d; return DateTime.TryParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) ? d : DateTime.MinValue; }
        public void Save()
        {
            dirtyAt = DateTime.MaxValue; if (file == "") return;
            if (shy) { int t = Turns, g = Good, x = Failed, n = Night, m = Days; DateTime day = LastDay; shy = false; Load(); if (shy) return; Turns += t; Good += g; Failed += x; Night += n; if (day > LastDay) { Days += m; LastDay = day; } }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)); Dictionary<string, object> d = new Dictionary<string, object>();
                d["turns"] = Turns; d["good"] = Good; d["failed"] = Failed; d["days"] = Days; d["night"] = Night; d["wear"] = Wear; d["born"] = Day(Born); d["last"] = Day(LastDay);
                File.WriteAllText(file + ".new", J.Text(d), new UTF8Encoding(false)); if (File.Exists(file)) File.Replace(file + ".new", file, file + ".bak"); else File.Move(file + ".new", file);
            }
            catch (Exception e) { dirtyAt = Clock().AddSeconds(60); Log.Write("inky save: " + e.GetType().Name); }
        }
        bool shy;   // the file is there but cannot be read now: it is read again before anything is written
        void Load()
        {
            if (file == "") return; bool any = false;
            foreach (string f in new[] { file, file + ".bak" })
                try
                {
                    if (!File.Exists(f)) continue; any = true; Dictionary<string, object> d = J.Obj(File.ReadAllText(f)); if (d == null || !d.ContainsKey("turns")) throw new FormatException(); Func<string, int> n = k => (int)Math.Max(0, Math.Min(int.MaxValue, J.Num(d, k)));
                    Turns = n("turns"); Good = Math.Min(Turns, n("good")); Failed = n("failed"); Days = n("days"); Night = n("night"); Wear = n("wear"); LastDay = Day(J.Str(d, "last")); DateTime b = Day(J.Str(d, "born")); if (b != DateTime.MinValue) Born = b; return;
                }
                // A broken file is put aside, never written over: the copy before it is a few turns old at most.
                catch (Exception e) { Log.Write("inky load: " + e.GetType().Name); if (f == file && (e is IOException || e is UnauthorizedAccessException)) { shy = true; Dirty(); return; } try { if (f == file) { File.Copy(f, file + ".broken", true); File.Delete(f); } } catch { } }
            if (!any) Dirty();
        }

        // Invented, for pictures.
        public static Inky Demo(int turns, Mood mood, params string[] acts)
        {
            Inky i = new Inky("") { Turns = turns, Good = turns / 5, Failed = turns / 30, Days = Math.Min(turns, 3 + turns / 40), Night = turns / 9, Mood = mood, Born = DateTime.Today.AddDays(-turns / 20) };
            string[] names = { "Garden planner API", "Fix the photo sorter", "Seed list import", "Trail map", "Club newsletter", "Bike light table", "Bread timer", "Star chart" };
            for (int k = 0; k < acts.Length && k < Arms; k++) { bool wait = acts[k] == "wait"; i.Arm[order[k]] = new Sess { Id = "d" + k, Title = names[k], Status = wait ? "waiting" : "working", Act = wait ? "think" : acts[k], Activity = wait ? "asking you" : Say(acts[k]), Since = DateTime.Now.AddSeconds(-70 * (k + 1)) }; }
            return i;
        }
        static string Say(string act) { return act == "terminal" ? "$ npm run test" : act == "edit" ? "editing seeds.csv" : act == "read" ? "reading notes.md" : act == "search" ? "searching route" : act == "web" ? "browser open" : act == "delegate" ? "delegating the tests" : act == "write" ? "writing the reply" : "thinking"; }

        public static void Tests(Action<string, bool> Is)
        {
            DateTime now = new DateTime(2026, 3, 2, 12, 0, 0); Func<string, Inky> make = f => { Inky x = new Inky(f) { Clock = () => now }; x.started = x.busyAt = now; return x; };
            Func<long, string, object> lot = (seq, ev) => J.Obj("{\"replay_epoch\":\"e\",\"last_sequence\":" + seq + ",\"events\":[" + ev + "]}");
            Func<string, int, string, string> one = (type, gen, pay) => "{\"type\":\"" + type + "\",\"execution_generation\":" + gen + ",\"payload\":{" + pay + "}}"; Func<int, string> start = n => one("message.start", n, "");
            Func<int, string, string> end = (n, how) => one("message.complete", n, "\"outcome\":\"" + how + "\""); string pass = "\"name\":\"terminal\",\"args\":{\"command\":\"npm test\"},\"result\":{\"exit_code\":0,\"output\":\"5 passed\"}", fail = pass.Replace("5 passed", "2 failed");
            Action<Inky, Gateway> join = (x, g) => { x.gw = g; g.T.Raw += x.Hear; }; Action<Gateway, string, string> row = (g, id, st) => g.T.Rows(st == "" ? new List<object>() : new List<object> { J.Obj("{\"id\":\"" + id + "\",\"status\":\"" + st + "\"}") });

            Inky i = make(""); Gateway w = new Gateway(); join(i, w); row(w, "a", "working"); Sess s = w.T.All["a"]; i.Tick(); Is("inky: busy while a session works", i.Mood == Mood.Busy && i.Arm[0] == s);
            w.T.Events(s, lot(10, start(1) + "," + end(1, "completed") + "," + start(2))); Is("inky: history does not count", i.Turns == 0);
            w.T.Events(s, lot(12, one("tool.complete", 2, pass) + "," + end(2, "completed"))); i.Tick(); Is("inky: a turn counts, passing tests make him happy", i.Turns == 1 && i.Good == 1 && i.Mood == Mood.Happy);
            { Inky y = make(""); Gateway far = new Gateway(); join(y, far); row(far, "z", "working"); Sess z = far.T.All["z"]; y.Tick(); far.T.Events(z, lot(1, start(1))); far.T.Events(z, lot(3, end(1, "completed"))); Is("inky: no letter while you are there", y.Turns == 1 && y.Mail.Count == 0); y.Gone = () => 900; far.T.Events(z, lot(5, start(2) + "," + end(2, "completed"))); far.T.Events(z, lot(7, start(3) + "," + end(3, "failed"))); z.LastReply = "said"; row(far, "z", "idle"); y.Tick(); Is("inky: one letter per session when you are away, and the failure has a name", y.Mail.Count == 1 && y.Mail[0].Bad && y.Mail[0].Text == z.LastReply && y.Blot != ""); }
            row(w, "a", "idle"); i.Tick(); i.Tick(); Is("inky: going idle does not count it again", i.Turns == 1 && i.Arm[0] == null);
            w.T.Events(s, lot(12, one("tool.complete", 2, pass) + "," + end(2, "completed"))); w.T.Events(s, lot(14, start(2) + "," + end(2, "completed"))); Is("inky: replayed events do not count again", i.Turns == 1);
            now = now.AddSeconds(7); row(w, "a", "working"); w.T.Events(s, lot(20, start(3))); i.Tick(); Is("inky: happiness passes", i.Mood == Mood.Busy);
            w.T.Events(s, lot(22, end(3, "completed") + "," + start(4))); w.T.Events(s, lot(24, end(4, "completed"))); Is("inky: two turns close together are two", i.Turns == 3 && i.Good == 1);
            w.T.Events(s, lot(26, start(5) + "," + one("tool.complete", 5, fail) + "," + end(5, "completed"))); Is("inky: red tests count as a turn but not as good", i.Turns == 4 && i.Good == 1 && i.Mood != Mood.Happy);
            w.T.Events(s, lot(28, start(6) + "," + end(6, "failed"))); Is("inky: a failed turn makes ink and costs nothing", i.Turns == 4 && i.Failed == 1 && i.Mood == Mood.Ink); now = now.AddSeconds(6);
            w.T.Events(s, lot(30, start(7) + "," + end(7, "interrupted"))); Is("inky: a stopped turn is neither", i.Turns == 4 && i.Failed == 1);
            row(w, "a", "waiting"); i.Tick(); Is("inky: waits with you", i.Mood == Mood.Waiting && i.Arm.Contains(s)); w.T.Events(s, lot(32, start(8))); row(w, "a", "idle"); i.Tick(); Is("inky: a turn whose end was missed still counts", i.Turns == 5);
            now = now.AddSeconds(SleepAfter - 1); i.Tick(); bool awake = i.Mood == Mood.Idle; now = now.AddSeconds(2); i.Tick(); Is("inky: sleeps after ten quiet minutes", awake && i.Mood == Mood.Sleep); i.Touch(); Is("inky: wakes when touched", i.Mood == Mood.Idle);
            row(w, "a", ""); row(w, "a", "working"); w.T.Events(w.T.All["a"], lot(32, start(7) + "," + end(7, "completed") + "," + start(8) + "," + end(8, "completed"))); row(w, "a", "idle"); i.Tick(); Is("inky: a session that left and came back is not counted twice", i.Turns == 5);
            row(w, "b", "working"); w.T.Events(w.T.All["b"], lot(5, start(1) + "," + end(1, "completed"))); row(w, "b", "idle"); i.Tick(); Is("inky: a new session that was over at the first look counts once", i.Turns == 6);
            Inky j = make(""); Gateway v = new Gateway(); join(j, v); row(v, "a", "idle"); j.Tick(); v.T.Events(v.T.All["a"], lot(9, start(1) + "," + end(1, "completed"))); j.Tick(); row(v, "b", "working"); j.Tick(); v.T.Events(v.T.All["b"], lot(9, start(1) + "," + end(1, "completed"))); row(v, "b", "idle"); j.Tick(); Is("inky: finished before the start does not count", j.Turns == 0);
            v.T.Rows(Enumerable.Range(0, 10).Select(k => (object)J.Obj("{\"id\":\"s" + k + "\",\"status\":\"working\"}")).ToList()); j.Tick(); Sess third = j.Arm[1]; v.T.All["s0"].Status = "idle"; j.Tick(); Is("inky: eight arms, and a session keeps its own", j.Arm.All(x => x != null) && j.Arm.Distinct().Count() == 8 && j.Arm[1] == third);

            Inky k0 = new Inky(""); double g0 = k0.Growth; k0.Turns = 100; double g1 = k0.Growth; k0.Turns = 99999; Is("inky: grows, fast at first, and stops", g0 == 0 && g1 > 0.45 && g1 < 0.8 && k0.Growth == 1);
            k0.Turns = 9; Is("inky: the next thing is the nearest one", k0.Next.Name == "Shoulder plates" && !k0.Wears(0)); k0.Dress(0); Is("inky: what is not earned cannot be worn", !k0.Wears(0)); k0.Turns = 100; k0.Days = 7; k0.Turns = 1000; k0.Dress(3); k0.Dress(0); k0.Dress(5); Is("inky: one piece per place", k0.Wears(5) && !k0.Wears(3) && k0.Wears(0)); k0.Dress(5); Is("inky: and it comes off again", !k0.Wears(5));
            Inky e = make(""); e.Turns = 9; Gateway u = new Gateway(); join(e, u); row(u, "a", "working"); u.T.Events(u.T.All["a"], lot(1, start(1))); u.T.Events(u.T.All["a"], lot(2, end(1, "completed"))); Is("inky: the tenth turn earns the first plates and puts them on", e.Turns == 10 && e.Wears(0) && e.Days == 1);

            string dir = Path.Combine(Path.GetTempPath(), "vizor-inky-" + Guid.NewGuid().ToString("N")), at = Path.Combine(dir, "inky.json");
            try
            {
                Inky a = make(at); a.Turns = 41; a.Good = 7; a.Wear = 1; a.LastDay = new DateTime(2026, 3, 1); a.Save(); a.Turns = 42; a.Save(); Inky b = make(at); Is("inky: his life is kept", b.Turns == 42 && b.Good == 7 && b.Wears(0) && b.LastDay == a.LastDay && !File.Exists(at + ".new"));
                Is("inky: only counts and dates are kept", J.Obj(File.ReadAllText(at)).All(x => x.Value is int || Day((string)x.Value) != DateTime.MinValue));
                File.WriteAllText(at, "{\"turns\": 4"); b = make(at); Is("inky: a broken file falls back to the copy", b.Turns == 41 && File.Exists(at + ".broken")); b.Save(); Is("inky: and is written well again", make(at).Turns == 41);
                File.WriteAllText(at, "\0\0\0"); File.WriteAllText(at + ".bak", "[]"); b = make(at); b.Turns = 1; b.Save(); Is("inky: both files broken is a new start, not a crash", make(at).Turns == 1);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }

    // Does music play? One question to Windows every few seconds, no thread, no pictures, no titles.
    class Tune
    {
        public volatile bool Plays; object manager; volatile bool stop; int busy, bad;
        public void Stop() { stop = true; }
        public void Ask() { if (stop || Interlocked.Exchange(ref busy, 1) == 1) return; ThreadPool.QueueUserWorkItem(delegate { try { Plays = Look(); bad = 0; } catch (Exception e) { Plays = false; manager = null; if (++bad == 5) { stop = true; Log.Write("inky music: " + e.GetType().Name); } } finally { busy = 0; } }); }
        bool Look()
        {
            if (manager == null)
            {
                Type t = Type.GetType("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType=WindowsRuntime", false); if (t == null) { stop = true; return false; }
                MethodInfo m = t.GetMethod("RequestAsync"), wait = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089").GetType("System.WindowsRuntimeSystemExtensions", true).GetMethods().First(x => x.Name == "AsTask" && x.GetParameters().Length == 1 && x.GetGenericArguments().Length == 1 && x.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1");
                Task k = (Task)wait.MakeGenericMethod(m.ReturnType.GetGenericArguments()[0]).Invoke(null, new[] { m.Invoke(null, null) }); if (!k.Wait(4000)) throw new TimeoutException(); manager = k.GetType().GetProperty("Result").GetValue(k, null);
            }
            foreach (object s in (System.Collections.IEnumerable)manager.GetType().GetMethod("GetSessions").Invoke(manager, null))
            {
                object i = s.GetType().GetMethod("GetPlaybackInfo").Invoke(s, null); if (i == null) continue; object kind = i.GetType().GetProperty("PlaybackType").GetValue(i, null);
                if (Convert.ToInt32(i.GetType().GetProperty("PlaybackStatus").GetValue(i, null)) == 4 && (kind == null || Convert.ToInt32(kind) != 2)) return true;   // 4 plays, 2 is a film
            }
            return false;
        }
    }
}
