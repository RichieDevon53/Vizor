using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    // What the agents did, event by event, one small file per day, so ORBIT can play a day again.
    // A line is "<seconds since midnight> <type> <session> ...". Kept: times, numbers, station names and session titles. Never commands, arguments or replies.
    //   V 1                 Vizor started, everything before is over    n 3 1a2b3c4d Title    session 3; the hash finds it again after a restart
    //   s 3 / r 3           turn started / was already running          e 3 k                 turn ended: k fine, f failed, x stopped or not known
    //   t 3 terminal        tool started                                d 3 read / f 3 read   tool ended fine / failed
    //   b 3 2 / c 3 2       subagent 2 started / was already running    u 3 2 edit / g 3 2 k  its tool / its end, as for a turn
    //   w 3 / a 3           waits for an answer / was answered
    class Diary
    {
        public const int KeepDays = 14, Most = 100000;   // days on disk; lines held while the disk takes none
        public class Ev { public double T; public char K, R = 'k'; public int S, M, Stop; }
        public class Sum { public int Sessions, Good, Bad, Stopped, Tools, Subs, Hour = -1; public int[] Calls = new int[Orbit.Stops.Length]; }
        public class Day { public DateTime Date; public readonly List<Ev> All = new List<Ev>(); public readonly Dictionary<int, string> Titles = new Dictionary<int, string>(); public int Broken; }
        class Sub { public int No, Odd; }
        // What was written about one session, to notice what a poll missed and what comes twice.
        class Book
        {
            public string Id, Epoch = ""; public int No, SubNo, Odd, Left; public bool Titled, Turn, Wait, Idle; public long High, Next, Cursor = -1, Gen; public char How;
            public readonly Dictionary<string, Sub> Subs = new Dictionary<string, Sub>(); public readonly HashSet<string> Gone = new HashSet<string>(), Ids = new HashSet<string>();
            public readonly List<KeyValuePair<string, object>> Lot = new List<KeyValuePair<string, object>>();
        }
        struct Line { public DateTime Date; public string Text; }

        readonly string dir; readonly object gate = new object(), disk = new object(); List<Line> held = new List<Line>(); Gateway gw; System.Windows.Forms.Timer clock;
        readonly Dictionary<string, Book> books = new Dictionary<string, Book>(); Dictionary<string, bool> titled = new Dictionary<string, bool>(); Dictionary<string, int> numbers = new Dictionary<string, int>(); int next = 1;
        DateTime day = DateTime.MinValue, today = DateTime.MinValue, cleaned = DateTime.MinValue, polled; double pollAt, dayAt, savedAt; bool settled, fresh = true, told; int busy;
        // Tests bring their own time and log.
        public Func<DateTime> Now = () => DateTime.Now; static readonly Stopwatch run = Stopwatch.StartNew(); public Func<double> Mono = () => run.Elapsed.TotalSeconds; static Action<string> say = Log.Write;

        public Diary(string folder) { dir = folder; }                           // "" keeps nothing
        public bool On { get { return dir != ""; } }
        public void Watch(Gateway g)
        {
            if (!On) return; gw = g; polled = g.T.polled; pollAt = savedAt = Mono(); g.T.Raw += Hear;
            clock = new System.Windows.Forms.Timer { Interval = 1000 }; clock.Tick += delegate { Tick(); }; clock.Start(); DateTime d = Now().Date; ahead = d; early = Task.Run(() => { Hash(""); return Names(d); });
        }
        public void Shut() { if (clock != null) { clock.Dispose(); clock = null; } if (gw != null) { gw.T.Raw -= Hear; gw = null; } if (On) Save(); }

        /* ---- what happens ---- */
        void Hear(Sess s, string type, object p) { try { Take(s, type, p); } catch (Exception e) { say("diary: " + e.GetType().Name); } }
        Book Of(Sess s) { Book b; if (!books.TryGetValue(s.Id, out b)) books[s.Id] = b = new Book { Id = s.Id, Idle = settled }; return b; }
        void Take(Sess s, string type, object p)
        {
            Book b = Of(s); string epoch = s.Epoch ?? "";
            if (b.Left <= 0 || b.Cursor != s.Cursor || b.Epoch != epoch)
            {
                // The tracker passes no event numbers, but a lot always ends at its cursor and has no holes.
                int n = s.Pulse[s.Pulse.Length - 1]; b.Lot.Clear(); b.Left = n; b.Cursor = s.Cursor; b.Next = s.Cursor - n + 1; bool numbered = epoch != "" && s.Cursor >= n, same = numbered && epoch == b.Epoch;
                // o: too old to know its times, so nothing is written. s: only what is after the last number. k: no usable numbers, known ids decide.
                // d: another log of a session we know, its turn number tells what is new. n: a session that began to work before our eyes, only its last turn is new.
                b.How = Mono() - pollAt > 120 ? 'o' : same ? 's' : !numbered ? 'k' : b.Epoch != "" ? 'd' : b.Idle ? 'n' : 'o'; if (!same) b.High = 0; b.Epoch = epoch;
            }
            long at = b.Next++; b.Left--; bool old = b.How == 's' && at <= b.High; b.High = Math.Max(b.High, at);
            if (b.How == 'k' || b.How == 's' && !old) Note(b, s, type, p, b.How == 'k'); else if (b.How == 'n' || b.How == 'd') b.Lot.Add(new KeyValuePair<string, object>(type, p));
            if (b.Left > 0) return;
            if (b.How == 'd' && s.Gen <= b.Gen) { foreach (KeyValuePair<string, object> x in b.Lot) if (x.Key != "message.start" && x.Key != "subagent.tool") Note(b, s, x.Key, x.Value, true); }
            else if (b.Lot.Count > 0)
            {
                int from = b.Lot.FindLastIndex(x => x.Key == "message.start"); if (from >= 0 && b.Turn) End(b, 'x');
                if (from >= 0 || b.Turn) foreach (KeyValuePair<string, object> x in b.Lot.Skip(Math.Max(0, from))) Note(b, s, x.Key, x.Value, true);
            }
            b.Lot.Clear(); b.Gen = Math.Max(b.Gen, s.Gen); if (b.How == 'o' && !b.Turn) Resume(b, s);
        }
        void Resume(Book b, Sess s) { if (s.Status != "working" && s.Status != "waiting") return; Put(b, s, "r"); b.Turn = true; }
        // The one place that looks into a payload. It takes a tool's name, ids, and results as fine or failed.
        void Note(Book b, Sess s, string type, object p, bool doubt)
        {
            if (type == "message.start") { if (!b.Turn) { Put(b, s, "s"); b.Turn = true; b.Odd = 0; } return; }
            if (type == "message.complete") { if (b.Turn) { string o = J.Str(p, "outcome"); End(b, Result(o != "" ? o : J.Str(p, "status"), 'k')); } return; }
            if (type == "tool.start" || type == "tool.complete")
            {
                string id = J.Str(p, "tool_id"); bool start = type == "tool.start"; if (b.Ids.Count > 4000) b.Ids.Clear();
                if (id != "" && !b.Ids.Add((start ? "+" : "-") + id) && doubt) return;   // some models number their calls from zero every turn, so an id alone proves nothing
                Put(b, s, start ? "t" : J.Yes(p, "is_error") ? "f" : "d", Station(J.Str(p, "name"))); return;
            }
            if (!type.StartsWith("subagent.")) return;
            string key = Moon.Key(p), tool = type == "subagent.tool" ? J.Str(p, "tool_name") : ""; bool begin = type == "subagent.start" || type == "subagent.spawn_requested"; Sub m;
            if (!b.Subs.TryGetValue(key, out m)) { if (!begin && tool == "" || b.Gone.Contains(key) && (doubt || !begin)) return; m = Hail(b, s, key, begin ? "b" : "c"); }
            m.Odd = 0; if (tool != "") Put(b, s, "u", m.No + " " + Station(tool));
            if (type == "subagent.complete") Bye(b, s, key, Result(J.Str(p, "status"), 'f'));
        }
        static string Station(string tool) { return Orbit.Stops[Orbit.StopOf(Tracker.Sort(tool))]; }
        public static char Result(string o, char other) { return o == "failed" || o == "error" ? 'f' : o == "interrupted" || o == "cancelled" ? 'x' : o == "" || o == "completed" ? 'k' : other; }
        void End(Book b, char how) { Put(b, null, "e", how.ToString()); b.Turn = b.Wait = false; b.Odd = 0; }
        Sub Hail(Book b, Sess s, string key, string kind) { Sub m = new Sub { No = ++b.SubNo }; Put(b, s, kind, m.No.ToString()); return b.Subs[key] = m; }
        void Bye(Book b, Sess s, string key, char how) { Put(b, s, "g", b.Subs[key].No + " " + how); b.Subs.Remove(key); if (b.Gone.Count > 4000) b.Gone.Clear(); b.Gone.Add(key); }

        // Once a second: what the events did not tell. A difference must stay for a moment, because a poll fills the tracker in steps.
        public void Tick() { try { Compare(); } catch (Exception e) { say("diary: " + e.GetType().Name); } }
        void Compare()
        {
            double t = Mono(); DateTime now = Now(); if (gw == null) return; if (gw.T.polled != polled) { polled = gw.T.polled; pollAt = t; settled = true; }
            if (settled && gw.State == "online" && t - pollAt < 5)
            {
                foreach (Sess s in gw.T.All.Values.ToList())
                {
                    Book b = Of(s); if (!s.Active) b.Idle = true; bool wait = s.Status == "waiting"; b.Odd = b.Turn != s.Active && s.Status != "starting" ? b.Odd + 1 : 0;
                    if (b.Odd >= 3) { b.Odd = 0; if (b.Turn) End(b, s.Outcome == "" ? 'x' : Result(s.Outcome, 'k')); else Resume(b, s); }
                    if (wait && !b.Wait) { if (!b.Turn) Resume(b, s); Put(b, s, "w"); b.Wait = true; } else if (!wait && b.Wait) { Put(b, s, "a"); b.Wait = false; }
                    foreach (Moon m in s.Moons.Where(x => !x.Over && !b.Subs.ContainsKey(x.Id) && !b.Gone.Contains(x.Id)).ToList()) Hail(b, s, m.Id, "c");
                    foreach (string k in b.Subs.Keys.ToList()) { b.Subs[k].Odd = s.Moons.Any(x => x.Id == k && !x.Over) ? 0 : b.Subs[k].Odd + 1; if (b.Subs[k].Odd >= 3) Bye(b, s, k, 'x'); }
                    if (b.No > 0 && !b.Titled) Entitle(b, s);
                }
                foreach (Book b in books.Values.Where(x => !gw.T.All.ContainsKey(x.Id)).ToList()) { foreach (string k in b.Subs.Keys.ToList()) Bye(b, null, k, 'x'); if (b.Turn) End(b, 'x'); }
            }
            if (day != DateTime.MinValue && now.Date != day && books.Values.Any(b => b.Turn || b.Subs.Count > 0)) Begin(now);
            if (now.Date != today) { today = now.Date; dayAt = t; }
            if (today != cleaned && t - dayAt > 600) { cleaned = today; DateTime d = today; Task.Run(() => Clean(d)); }   // a wrong clock is mostly put right within minutes, and must not cost the past
            if (t - savedAt < 10) return; savedAt = t; bool any; lock (gate) any = held.Count > 0;
            if (any && Interlocked.Exchange(ref busy, 1) == 0) Task.Run(() => { try { Save(); } finally { busy = 0; } });
        }

        /* ---- lines ---- */
        static string Hash(string id) { using (SHA256 h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(id)), 0, 4).Replace("-", "").ToLowerInvariant(); }
        void Put(Book b, Sess s, string kind, string more = "")
        {
            DateTime t = Now(); if (t.Date != day) Begin(t); if (b.No == 0) Number(b, t); if (s != null && !b.Titled) Entitle(b, s);
            Add(t, kind + " " + b.No + (more == "" ? "" : " " + more));
        }
        void Add(DateTime t, string text)
        {
            string at = (Math.Floor(t.TimeOfDay.TotalSeconds * 10) / 10).ToString("0.0", CultureInfo.InvariantCulture);
            lock (gate) { held.Add(new Line { Date = t.Date, Text = at + " " + text }); if (held.Count > Most) held.RemoveRange(0, held.Count - Most); }
        }
        // The title only: Tracker.Name falls back to the text a task was started with, and that is private.
        void Entitle(Book b, Sess s) { string n = Plain(s.Title), h = Hash(b.Id); if (n == "") return; b.Titled = titled[h] = true; Add(Now(), "n " + b.No + " " + h + " " + n); }
        static string Plain(string s) { string n = new string((s ?? "").Select(c => char.IsControl(c) || c == '\u2028' || c == '\u2029' ? ' ' : c).ToArray()).Trim(); return n.Length <= 80 ? n : n.Substring(0, char.IsHighSurrogate(n[79]) ? 79 : 80).Trim(); }
        void Number(Book b, DateTime t)
        {
            string h = Hash(b.Id); int n; if (numbers.TryGetValue(h, out n)) { b.No = n; b.Titled = titled[h]; return; }
            b.No = numbers[h] = next++; b.Titled = titled[h] = false; Add(t, "n " + b.No + " " + h);
        }
        // Another day, or the first line since the start. Numbers begin anew, or go on when the day has a file already.
        void Begin(DateTime t)
        {
            bool start = fresh; fresh = false; day = t.Date; numbers = new Dictionary<string, int>(); titled = new Dictionary<string, bool>(); next = 1; List<string> known; lock (gate) known = held.Where(l => l.Date == day).Select(l => l.Text).ToList();
            known.AddRange(start && early != null && ahead == day && early.Wait(500) ? early.Result : Names(day));
            foreach (string l in known)
            {
                string[] a = l.Split(new[] { ' ' }, 5); int n; if (a.Length < 4 || a[1] != "n" || !int.TryParse(a[2], out n) || n < 1 || n > 99999) continue;
                bool had; titled.TryGetValue(a[3], out had); numbers[a[3]] = n; titled[a[3]] = had || a.Length > 4; next = Math.Max(next, n + 1);
            }
            Add(t, "V 1"); foreach (Book b in books.Values) { b.No = 0; b.Titled = false; } if (start) return;
            if (gw != null) foreach (string k in books.Where(x => !x.Value.Turn && x.Value.Subs.Count == 0 && !gw.T.All.ContainsKey(x.Key)).Select(x => x.Key).ToList()) books.Remove(k);   // over and gone
            // What still runs at midnight goes on in the new file.
            foreach (Book b in books.Values.Where(x => x.Turn || x.Subs.Count > 0).ToList()) { Sess s = null; if (gw != null) gw.T.All.TryGetValue(b.Id, out s); if (b.Turn) Put(b, s, "r"); if (b.Wait) Put(b, s, "w"); foreach (Sub m in b.Subs.Values) Put(b, s, "c", m.No.ToString()); }
        }

        /* ---- files ---- */
        Task<List<string>> early; DateTime ahead;   // the first line of a start needs the names of today, so they are fetched before
        List<string> Names(DateTime d) { try { return Lines(PathOf(d)).Where(l => l.Contains(" n ")).ToList(); } catch (Exception e) { say("diary: " + e.GetType().Name); return new List<string>(); } }
        string PathOf(DateTime d) { return Path.Combine(dir, d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt"); }
        static IEnumerable<string> Lines(string file)
        {
            if (!File.Exists(file)) yield break;
            using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (StreamReader r = new StreamReader(f, Encoding.UTF8)) { string l; while ((l = r.ReadLine()) != null) yield return l; }
        }
        // True when nothing is left to write. What the disk does not take is tried again later.
        public bool Save()
        {
            if (!On || !Monitor.TryEnter(disk, 2000)) return false;
            try
            {
                List<Line> l; int done = 0; lock (gate) { l = held; held = new List<Line>(); }
                try { while (done < l.Count) { int to = done; StringBuilder b = new StringBuilder(); while (to < l.Count && l[to].Date == l[done].Date) b.Append(l[to++].Text).Append('\n'); Append(PathOf(l[done].Date), b.ToString()); done = to; } told = false; return true; }
                catch (Exception e) { if (!told) say("diary: " + e.GetType().Name + ", kept for later"); told = true; lock (gate) { l.RemoveRange(0, done); l.AddRange(held); held = l; if (held.Count > Most) held.RemoveRange(0, held.Count - Most); } return false; }
            }
            finally { Monitor.Exit(disk); }
        }
        void Append(string file, string text)
        {
            Directory.CreateDirectory(dir); byte[] b = new UTF8Encoding(false).GetBytes(text);
            using (FileStream f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            {
                long was = f.Length;
                try { if (was > 0) { f.Position = was - 1; if (f.ReadByte() != '\n') f.WriteByte((byte)'\n'); } f.Position = f.Length; f.Write(b, 0, b.Length); f.Flush(true); }   // a line torn by a crash must not swallow the next one
                catch { try { f.SetLength(was); } catch { } throw; }   // a full disk may have taken half of it
            }
        }
        static bool DateOf(string file, out DateTime d) { return DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d); }
        void Clean(DateTime now)
        {
            try { DateTime d; if (Directory.Exists(dir)) foreach (string f in Directory.GetFiles(dir, "*.txt")) if (DateOf(f, out d) && d <= now.AddDays(-KeepDays)) File.Delete(f); }
            catch (Exception e) { say("diary clean: " + e.GetType().Name); }
        }

        /* ---- reading, for a background thread ---- */
        public List<DateTime> Days()
        {
            List<DateTime> l = new List<DateTime>(); if (!On) return l; Save();
            try { DateTime d; if (Directory.Exists(dir)) foreach (string f in Directory.GetFiles(dir, "*.txt")) if (DateOf(f, out d) && new FileInfo(f).Length > 0) l.Add(d); } catch (Exception e) { say("diary: " + e.GetType().Name); }
            l.Sort(); return l;
        }
        public Day Read(DateTime date) { Save(); try { return Parse(date, Lines(PathOf(date))); } catch (Exception e) { say("diary: " + e.GetType().Name); return new Day { Date = date }; } }
        public static Day Parse(DateTime date, IEnumerable<string> lines)
        {
            Day d = new Day { Date = date };
            foreach (string l in lines)
            {
                if (l.Trim() == "") continue; string[] a = l.Split(new[] { ' ' }, 5); double t = 0; int s = 0, m = 0, stop = 0; char k = a.Length > 2 && a[1].Length == 1 ? a[1][0] : '?', r = 'k';
                bool ok = "Vnsretdfbcugwa".IndexOf(k) >= 0 && double.TryParse(a[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out t) && t < 86400 && int.TryParse(a[2], NumberStyles.None, CultureInfo.InvariantCulture, out s) && s > 0 && s < 100000;
                if (ok && k == 'n') { if (a.Length > 4) d.Titles[s] = a[4]; else if (a.Length < 4) d.Broken++; continue; }
                if (ok && "bcug".IndexOf(k) >= 0) ok = a.Length > 3 && int.TryParse(a[3], NumberStyles.None, CultureInfo.InvariantCulture, out m);
                string last = a[a.Length - 1]; bool sub = k == 'u' || k == 'g'; if (ok && "tdfueg".IndexOf(k) >= 0) ok = a.Length == (sub ? 5 : 4);
                if (ok && "tdfu".IndexOf(k) >= 0) ok = (stop = Array.IndexOf(Orbit.Stops, last)) >= 0;
                if (ok && "eg".IndexOf(k) >= 0) { ok = last.Length == 1 && "kfx".IndexOf(last[0]) >= 0; if (ok) r = last[0]; }
                if (ok) d.All.Add(new Ev { T = t, K = k, S = s, M = m, Stop = stop, R = r }); else d.Broken++;
            }
            return d;
        }
        public static Sum Total(Day d)
        {
            Sum r = new Sum(); HashSet<int> who = new HashSet<int>(); int[] hour = new int[24];
            foreach (Ev e in d.All)
            {
                if (e.K == 'V') continue; who.Add(e.S); hour[(int)(e.T / 3600)]++;
                if (e.K == 't' || e.K == 'u') { r.Tools++; r.Calls[e.Stop]++; } else if (e.K == 'b') r.Subs++; else if (e.K == 'e') { if (e.R == 'k') r.Good++; else if (e.R == 'f') r.Bad++; else r.Stopped++; }
            }
            r.Sessions = who.Count; if (who.Count > 0) r.Hour = Array.IndexOf(hour, hour.Max()); return r;
        }

        /* ---- tests ---- */
        public static void Tests(Action<string, bool> Is)
        {
            string root = Path.Combine(Path.GetTempPath(), "vizor-diary-" + Guid.NewGuid().ToString("N")); DateTime now = new DateTime(2026, 3, 4, 10, 0, 0), d4 = now.Date; double mono = 1000; Action<string> log = say; say = delegate { };
            try
            {
                Func<Gateway, string, Diary> open = (g, f) => { Diary d = new Diary(Path.Combine(root, f)) { Now = () => now, Mono = () => mono }; d.Watch(g); return d; }; Func<Gateway> gate = () => new Gateway { State = "online" };
                Action<Gateway, string> rows = (g, status) => g.T.Rows(J.List(J.Get(J.Obj("{\"r\":[{\"id\":\"sid-1\",\"title\":\"Garden\",\"status\":\"" + status + "\"}]}"), "r")));
                Action<Gateway, Diary> poll = (g, d) => { g.T.polled = g.T.polled.AddSeconds(1); d.Tick(); now = now.AddSeconds(1); mono++; };
                Action<Gateway, string, string, long, string> events = (g, id, epoch, last, j) => g.T.Events(g.T.All[id], J.Obj("{\"replay_epoch\":\"" + epoch + "\",\"last_sequence\":" + last + ",\"events\":[" + j + "]}"));
                Func<string, string, string> ev = (type, p) => "{\"type\":\"" + type + "\",\"payload\":{" + p + "}}"; Func<string, string> text = f => string.Join("\n", Lines(Path.Combine(root, f, "2026-03-04.txt")).ToArray()); Func<Day, string> kinds = d => new string(d.All.Select(e => e.K).ToArray());
                string start = ev("message.start", ""), end = ev("message.complete", "\"text\":\"SECRET-7\",\"status\":\"completed\"");
                string turn = string.Join(",", new[] { start, ev("tool.start", "\"tool_id\":\"1\",\"name\":\"terminal\",\"context\":\"SECRET-1\",\"args\":{\"command\":\"echo SECRET-2\"}"), ev("tool.complete", "\"tool_id\":\"1\",\"name\":\"terminal\",\"is_error\":true,\"result\":\"SECRET-3\""),
                    ev("subagent.spawn_requested", "\"subagent_id\":\"x\",\"goal\":\"SECRET-4\""), ev("subagent.start", "\"subagent_id\":\"x\",\"goal\":\"SECRET-4\""), ev("subagent.tool", "\"subagent_id\":\"x\",\"tool_name\":\"patch\",\"preview\":\"SECRET-5\""), ev("subagent.complete", "\"subagent_id\":\"x\",\"status\":\"timeout\",\"summary\":\"SECRET-6\"") });

                Gateway a = gate(); Diary q = open(a, "a"); rows(a, "idle"); poll(a, q); rows(a, "working"); events(a, "sid-1", "e1", 57, turn); poll(a, q); rows(a, "waiting"); poll(a, q); rows(a, "working"); poll(a, q); events(a, "sid-1", "e1", 58, end);
                Day day = q.Read(d4); Is("diary: writes and reads a turn", kinds(day) == "Vstfbugwae" && day.Broken == 0 && day.Titles[1] == "Garden" && day.All[2].Stop == 1 && day.All[5].Stop == 3 && day.All[6].R == 'f' && day.All[9].R == 'k');
                Is("diary: nothing private reaches the file", !text("a").Contains("SECRET") && !text("a").Contains("sid-1") && !text("a").Contains("echo") && text("a").Length > 50);
                Gateway hint = gate(); Diary hq = open(hint, "hint"); hint.T.Await("h", "C:\\", "SECRET task"); poll(hint, hq); events(hint, "h", "e", 1, start); hq.Shut(); Is("diary: the text of a task is not a title", text("hint").Contains(" s 1") && !text("hint").Contains("SECRET"));

                int count = day.All.Count; events(a, "sid-1", "e1", 58, turn + "," + end); poll(a, q); Is("diary: the same events again are no doubles", q.Read(d4).All.Count == count);
                a.T.All.Clear(); rows(a, "idle"); events(a, "sid-1", "e2", 408, turn + "," + end); poll(a, q); Is("diary: a new connection that sends the past again adds nothing", q.Read(d4).All.Count == count);
                rows(a, "working"); events(a, "sid-1", "e2", 410, start + "," + ev("tool.start", "\"tool_id\":\"1\",\"name\":\"read_file\"")); poll(a, q); Is("diary: the next turn counts, even with a used call number", q.Read(d4).All.Count == count + 2); q.Shut();

                Gateway b = gate(); q = open(b, "a"); rows(b, "working"); events(b, "sid-1", "e2", 411, start + "," + ev("tool.start", "\"tool_id\":\"1\",\"name\":\"read_file\"") + "," + ev("tool.start", "\"tool_id\":\"2\",\"name\":\"read_file\"")); poll(b, q);
                day = q.Read(d4); Is("diary: a second start goes on without the past", kinds(day).EndsWith("stVr") && day.All.Last().S == 1 && text("a").Split('\n').Count(l => l.Contains("Garden")) == 1);
                events(b, "sid-1", "e2", 412, ev("tool.start", "\"tool_id\":\"3\",\"name\":\"web_extract\"")); now = new DateTime(2026, 3, 5, 0, 0, 1); poll(b, q); events(b, "sid-1", "e2", 413, ev("message.complete", "\"status\":\"error\"")); Day old = q.Read(d4); day = q.Read(now.Date);
                Is("diary: midnight starts a file and carries on what runs", kinds(old).EndsWith("Vrt") && kinds(day) == "Vre" && day.Titles[1] == "Garden" && day.All[2].R == 'f' && q.Days().Count == 2);
                now = d4.AddHours(23); rows(b, "idle"); rows(b, "working"); events(b, "sid-1", "e2", 414, start); Is("diary: a clock set back finds the old day again", kinds(q.Read(d4)).EndsWith("Vs") && q.Days().Count == 2 && text("a").Split('\n').Count(l => l.Contains("Garden")) == 1);
                rows(b, "idle"); for (int i = 0; i < 4; i++) poll(b, q); day = q.Read(d4); Is("diary: an end the events missed is noticed", day.All.Last().K == 'e' && day.All.Last().R == 'x');

                string file = Path.Combine(root, "a", "2026-03-04.txt"); int whole = day.All.Count; File.AppendAllText(file, "garbage\n99999999 t 1 terminal\n50 t 1 nowhere\n-5 s 1\n60.0 g 1\n70.0 t 1 term");
                rows(b, "working"); events(b, "sid-1", "e2", 415, start); day = q.Read(d4); Is("diary: broken and torn lines are skipped, the next one is whole", day.All.Count == whole + 1 && day.Broken == 6 && day.All.Last().K == 's');
                using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { events(b, "sid-1", "e2", 416, ev("tool.start", "\"tool_id\":\"9\",\"name\":\"patch\"")); Is("diary: a file that takes nothing is no end", !q.Save()); }
                Is("diary: what was held is written later", q.Save() && q.Read(d4).All.Count == whole + 2); q.Shut();

                string dir = Path.Combine(root, "old"); Directory.CreateDirectory(dir); for (int i = 0; i < 20; i++) File.WriteAllText(Path.Combine(dir, "2026-03-" + (i + 1).ToString("00") + ".txt"), "1.0 s 1\n"); File.WriteAllText(Path.Combine(dir, "notes.txt"), "mine");
                Diary o = new Diary(dir); o.Clean(new DateTime(2026, 3, 20)); Is("diary: keeps 14 days and foreign files", o.Days().Count == 14 && o.Days()[0] == new DateTime(2026, 3, 7) && File.Exists(Path.Combine(dir, "notes.txt")));
                Diary none = new Diary(""); none.Watch(gate()); none.Shut(); Is("diary: no folder keeps nothing", none.Days().Count == 0);
                Sum sum = Total(Parse(now, new[] { "3600.0 s 1", "3601.0 t 1 read", "3602.0 b 1 1", "3603.0 u 1 1 edit", "7300.0 e 1 k", "7301.0 r 2", "7302.0 c 2 1", "7303.0 e 2 f", "7304.0 s 1", "7305.0 e 1 x" }));
                Is("diary: the summary counts", sum.Sessions == 2 && sum.Good == 1 && sum.Bad == 1 && sum.Stopped == 1 && sum.Tools == 2 && sum.Subs == 1 && sum.Hour == 2 && sum.Calls[3] == 1);
            }
            catch (Exception e) { Is("diary: " + e, false); }
            finally { say = log; try { Directory.Delete(root, true); } catch { } }
        }
    }
}
