using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    class Bullet { public string Start = "", Text = ""; }
    class Meeting
    {
        public string Id = "", Title = "", Start = "", End = ""; public bool Private; public int Missing;
        public List<string> Points = new List<string>(), Decisions = new List<string>(), Actions = new List<string>();
        public List<ActionAnchor> AnchoredActions = new List<ActionAnchor>();
    }
    // One MoM action, with its source meeting and real clock anchor when known. Never invents a time or path.
    class ActionAnchor
    {
        public string Task = "", Owner = "", Due = "", MeetingId = "", MeetingTitle = "", Day = "", Timestamp = "", SourcePath = "", SourceReason = "";
        public string MeetingStart = "", MeetingEnd = "";   // when the meeting was. The recorder gives an action no time of its own, so Timestamp is usually empty.
        public bool OwnerCertain, SourceAvailable, Private;
        public string DisplayOwner { get { return OwnerCertain ? Owner : "Unassigned"; } }
        public string SourceChip
        {
            get
            {
                string chip = Private ? "Private meeting" : MeetingTitle != "" ? MeetingTitle : (MeetingId != "" ? MeetingId : "Meeting");
                if (Timestamp != "") chip += " · " + Timestamp;
                if (!SourceAvailable) chip += " (source unavailable)";
                return chip;
            }
        }
    }
    // State: ok | run | idle | fail. Do is the one thing a click can fix.
    class Job { public string Name = "", Line = "", Right = "", State = "idle", Act = ""; public Action Do; }
    class Choice { public object Id; public string Name; public bool On; }

    // The local recorder, seen from outside: it writes status files, we write commands.
    // Recording only ever starts from Start(), which only a click calls.
    class Iris
    {
        public string Root = "", Python = "", Store = "";   // engine, its interpreter, and where recordings live
        string Data { get { return Path.Combine(Store == "" ? Root : Store, "data"); } }
        public string Folder { get { return Store == "" ? Root : Store; } }
        public bool Demo;
        public bool Known { get { return Demo || Root != "" && File.Exists(Path.Combine(Root, "app.py")); } }
        public string State = "off";             // off | starting | recording | paused | finishing | unsaved
        public string Problem = "", Last = "", MomFile = "", PrivateFile = "";
        public DateTime Since; public int Waiting, Failed; public double Cost;
        public double Spend = -1, Budget = -1; public string SpendError = ""; public DateTime SpendAt, SpendReset;
        public List<Bullet> Today = new List<Bullet>(); public List<Meeting> Moms = new List<Meeting>();
        public List<string> Pending = new List<string>(), Errors = new List<string>();
        public Dictionary<string, List<Choice>> Devices = new Dictionary<string, List<Choice>>();
        public List<Job> Jobs = new List<Job>();
        public readonly Tasks Tasks = new Tasks();
        public Action Changed = delegate { }; public Action<Meeting> NewMom = delegate { };
        public bool Live { get { return State != "off"; } }
        public bool Alarm { get { return Problem != "" || Jobs.Any(j => j.State == "fail"); } }

        DateTime launched = DateTime.MinValue, digestAt = DateTime.MinValue, activeAt = DateTime.MinValue; bool digesting, first = true; string seenDay = "", sign = "";
        readonly HashSet<string> seen = new HashSet<string>();
        readonly Dictionary<string, KeyValuePair<DateTime, object>> cache = new Dictionary<string, KeyValuePair<DateTime, object>>();

        static DateTime Local(double unix) { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(unix).ToLocalTime(); }
        static bool Alive(int pid) { try { using (Process p = Process.GetProcessById(pid)) return !p.HasExited; } catch { return false; } }

        // Parsed again only when the file changed; a half-written file keeps the last good reading.
        object Json(string file)
        {
            KeyValuePair<DateTime, object> was; bool had = cache.TryGetValue(file, out was);
            try
            {
                if (!File.Exists(file)) { cache.Remove(file); return null; }
                DateTime at = File.GetLastWriteTimeUtc(file); if (had && was.Key == at) return was.Value;
                object o = J.Get(J.Obj("{\"v\":" + File.ReadAllText(file, Encoding.UTF8) + "}"), "v");
                cache[file] = new KeyValuePair<DateTime, object>(at, o); return o;
            }
            catch { return had ? was.Value : null; }
        }

        Process Launch(string args)
        {
            ProcessStartInfo i = new ProcessStartInfo(Python, args) { WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true };
            // Another tool's Python settings must not reach this one.
            foreach (string k in new[] { "PYTHONPATH", "PYTHONHOME", "VIRTUAL_ENV" }) i.EnvironmentVariables.Remove(k);
            return Process.Start(i);
        }

        public void Start()
        {
            if (Live || !Known) return;
            try
            {
                using (Process p = Launch("app.py --enable-monitoring --embedded --parent " + Process.GetCurrentProcess().Id)) { }
                Problem = ""; State = "starting"; Since = launched = DateTime.Now;
            }
            catch (Exception e) { Problem = "Iris could not start: " + e.Message; Log.Write("iris start: " + e.Message); }
            Changed();
        }

        public void Send(string cmd, object value)
        {
            try
            {
                Dictionary<string, object> c = new Dictionary<string, object>(); c["cmd"] = cmd; c["value"] = value;
                string file = Path.Combine(Data, "command.json"), tmp = file + ".tmp";
                File.WriteAllText(tmp, J.Text(c), new UTF8Encoding(false)); if (File.Exists(file)) File.Delete(file); File.Move(tmp, file);
            }
            catch (Exception e) { Log.Write("iris command: " + e.Message); }
        }

        // While Iris runs it switches devices itself; while it is off a short helper stores the choice.
        public void Pick(string kind, object id)
        {
            if (Live) { Send(kind, id); return; }
// Windows only treats backslashes as special right before a quote.
            Helper("devices.py --set " + kind + " \"" + System.Text.RegularExpressions.Regex.Replace(J.Text(id), "(\\\\*)\"", "$1$1\\\"") + "\"");
        }
        public void Look() { if (Live) Send("refresh", null); else Helper("devices.py"); }
        void Helper(string args) { try { using (Process p = Launch(args)) { } } catch (Exception e) { Log.Write("devices: " + e.Message); } }

        public void Retry() { Digest("--retry-failed"); }

        // Writes the bullets and the MoM, then exits. Running it with nothing new costs nothing.
        async void Digest(string args)
        {
            if (digesting || !Known) return;
            digesting = true; digestAt = DateTime.Now; string trouble = "";
            try
            {
                using (Process p = Launch("digest.py " + args))
                    if (!await Task.Run(() => p.WaitForExit(600000))) { p.Kill(); trouble = "timed out"; }
                    else if (p.ExitCode != 0) trouble = "stopped with an error, see data\\digest\\error.txt";
            }
            catch (Exception e) { trouble = e.Message; }
            if (trouble != "") Log.Write("digest: " + trouble);
            digestTrouble = trouble; digesting = false;
        }
        string digestTrouble = "";

        public async void Run()
        {
            while (true)
            {
                try
                {
                    await Task.Run((Action)Read);
                    Settle();
                    bool recent = (DateTime.Now - activeAt).TotalMinutes < 20, owed = Errors.Count > 0 || Pending.Count > 0 || SpendError != ""; // owed work is retried even with Iris off
                    if (Known && (first || recent || owed) && (DateTime.Now - digestAt).TotalMinutes >= (recent ? 3 : 10)) Digest("");
                    if (first && Known && !Live) Look();
                    first = false;
                }
                catch (Exception e) { Log.Write("iris: " + e.GetType().Name + " " + e.Message); }
                await Task.Delay(1500);
            }
        }

        object status, devices, digest, spend, cron, procs;
        void Read()
        {
            if (Known)
            {
                string data = Data;
                status = Json(Path.Combine(data, "status.json"));
                digest = Json(Path.Combine(data, "digest", DateTime.Now.ToString("yyyy-MM-dd") + ".json"));
                devices = Json(Path.Combine(data, "devices.json"));
                spend = Json(Path.Combine(data, "spend.json"));
            }
            cron = Json(Path.Combine(Gateway.Home(), "cron", "jobs.json"));
            procs = Json(Path.Combine(Gateway.Home(), "processes.json"));
        }

        void Settle()
        {
            Apply(status, digest, spend, Alive((int)J.Num(status, "pid"))); if (!Live) List(devices);
            Build(cron, procs);
            string now = State + Waiting + Problem + string.Join("|", Jobs.Select(j => j.Name + j.Line + j.Right + j.State)) + string.Join("|", Today.Select(b => b.Text)) + string.Join("|", Moms.Select(m => m.Id + m.Title + m.Points.Count + m.Private + string.Join("|", m.AnchoredActions.Select(a => a.Task + a.Owner + a.SourceAvailable)))) + string.Join("|", Pending) + string.Join("|", Tasks.All.Select(t => t.Text + t.Done)) + Spend;
            if (now != sign) { sign = now; Changed(); }
        }

        void List(object st)
        {
            foreach (string k in new[] { "mic", "loopback", "monitor" })
            {
                object now = J.Get(st, k);
                Devices[k] = J.List(J.Get(st, k + "s")).Select(d => new Choice { Id = J.Get(d, "id"), Name = J.Str(d, "name"), On = now != null && Equals(J.Get(d, "id"), now) }).ToList();
                Devices[k].Insert(0, new Choice { Id = null, Name = "Windows default", On = now == null });
            }
        }

        static string Task_(object a, bool owner) { return J.Str(a, "task") + (!owner || J.Str(a, "owner") == "" ? "" : ", " + J.Str(a, "owner")) + (J.Str(a, "due") == "" ? "" : ", " + J.Str(a, "due")); }
        static List<string> Texts(object o, string key) { return J.List(J.Get(o, key)).Select(x => Convert.ToString(x)).ToList(); }

        // --- V034: MoM source anchors. Pure reads and checks; never starts Iris or records anything. ---
        public static bool IsCertainOwner(string raw)
        {
            string s = (raw ?? "").Trim();
            if (s == "" || s.EndsWith("?")) return false;
            string low = s.ToLowerInvariant();
            if (low.Contains("belum jelas") || low.Contains("tidak jelas") || low.Contains("tidak disebut") || low.Contains("tidak diketahui") || System.Text.RegularExpressions.Regex.IsMatch(low, @"^(speaker|remote|pembicara)[ _]?\d*$")) return false;   // the recorder's own words for "nobody known"
            string[] unknown = new string[] { "?", "-", "tbd", "unknown", "unassigned", "n/a", "na", "none", "someone", "anyone", "unclear", "pending" };
            for (int i = 0; i < unknown.Length; i++) if (low == unknown[i]) return false;
            return true;
        }

        static string NormalizeClock(string s)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(s, @"^(\d{1,2}):(\d{2})(?::(\d{2}))?$");
            if (!m.Success) return "";
            int h = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            int mi = int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            int sec = -1;
            if (m.Groups[3].Success) sec = int.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (h > 23 || mi > 59 || sec > 59) return "";
            string r = h.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ":" + mi.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
            if (sec >= 0) r += ":" + sec.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
            return r;
        }

        public static string NormalizeTimestamp(string raw)
        {
            string s = (raw ?? "").Trim();
            if (s == "") return "";
            int t = s.IndexOf('T');
            if (t > 0)
            {
                DateTime d;
                if (!DateTime.TryParseExact(s.Substring(0, t), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)) return "";
                System.Text.RegularExpressions.Match im = System.Text.RegularExpressions.Regex.Match(s.Substring(t + 1), @"^(\d{1,2}:\d{2}(?::\d{2})?)(?:\.\d+)?(?:[Zz]|[+-]\d{2}:?\d{2}|[+-]\d{2})?$");
                return im.Success ? NormalizeClock(im.Groups[1].Value) : "";
            }
            return NormalizeClock(s);
        }

        // What a click may hand to Windows: a text file on this computer. Never a program, a page, or a network path (asking for one already sends the sign-in).
        static readonly string[] Readable = { ".md", ".markdown", ".txt", ".json", ".srt", ".vtt" };
        public static bool IsSafeLocalSource(string path)
        {
            string s = (path ?? "").Trim();
            if (s == "") return false;
            for (int i = 0; i < s.Length; i++) if (char.IsControl(s[i])) return false;
            System.Text.RegularExpressions.Match scheme = System.Text.RegularExpressions.Regex.Match(s, @"^([A-Za-z][A-Za-z0-9+.\-]*):");
            if (scheme.Success)
            {
                string name = scheme.Groups[1].Value;
                bool drive = name.Length == 1 && s.Length > 2 && (s[2] == '\\' || s[2] == '/');
                if (!drive) return false;
            }
            if (s.IndexOf(':', scheme.Success ? 2 : 0) >= 0 || s.IndexOfAny(new char[] { '"', '<', '>', '|', '*', '?' }) >= 0) return false;   // a hidden stream, or no file name at all
            if (s.Length > 1 && (s[0] == '/' || s[0] == '\\') && (s[1] == '/' || s[1] == '\\')) return false;   // \\server, \\?\ and \\.\
            if (!Readable.Contains(Path.GetExtension(s).ToLowerInvariant())) return false;
            string[] parts = s.Split(new char[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++) if (parts[i] == "..") return false;
            return true;
        }

        public static ActionAnchor ParseActionAnchor(object actionObj, string day, Meeting meeting, string defaultSourceFile, Func<string, bool> fileExists)
        {
            ActionAnchor a = new ActionAnchor();
            a.Task = J.Str(actionObj, "task").Trim();
            string rawOwner = J.Str(actionObj, "owner").Trim();
            a.Due = J.Str(actionObj, "due").Trim();
            a.OwnerCertain = IsCertainOwner(rawOwner);
            a.Owner = a.OwnerCertain ? rawOwner : "";
            a.MeetingId = meeting == null ? "" : meeting.Id;
            a.MeetingTitle = meeting == null ? "" : meeting.Title;
            if (meeting != null) { a.MeetingStart = meeting.Start; a.MeetingEnd = meeting.End; a.Private = meeting.Private; }
            a.Day = (day ?? "").Trim();
            string[] timeKeys = new string[] { "timestamp", "time", "at" };
            for (int i = 0; i < timeKeys.Length && a.Timestamp == ""; i++) a.Timestamp = NormalizeTimestamp(J.Str(actionObj, timeKeys[i]));
            string src = J.Str(actionObj, "source").Trim();
            if (src == "") src = J.Str(actionObj, "transcript").Trim();
            if (src == "") src = J.Str(actionObj, "file").Trim();
            if (src == "") src = (defaultSourceFile ?? "").Trim();
            if (src == "")
            {
                a.SourcePath = ""; a.SourceAvailable = false; a.SourceReason = "No source recorded";
            }
            else if (!IsSafeLocalSource(src))
            {
                a.SourcePath = ""; a.SourceAvailable = false; a.SourceReason = "Unsafe source path rejected";
            }
            else
            {
                bool exists = fileExists != null ? fileExists(src) : File.Exists(src);
                if (!exists) { a.SourcePath = src; a.SourceAvailable = false; a.SourceReason = "Source file unavailable"; }
                else { a.SourcePath = src; a.SourceAvailable = true; a.SourceReason = a.Timestamp == "" ? "Timestamp unavailable" : ""; }
            }
            return a;
        }

        public static string ResolveSourceTarget(ActionAnchor anchor, Func<string, bool> fileExists)
        {
            if (anchor == null) return "";
            string src = anchor.SourcePath;
            if (!IsSafeLocalSource(src)) return "";
            bool exists = fileExists != null ? fileExists(src) : File.Exists(src);
            if (!exists) return "";
            return src + (anchor.Timestamp != "" ? "#" + anchor.Timestamp : "");
        }

        public void Apply(object st, object dg, object sp, bool alive)
        {
            string said = J.Str(st, "state"); bool fresh = alive && said != "" && said != "stopped" && (DateTime.Now - Local(J.Dbl(st, "updated"))).TotalSeconds < 30;
            if (fresh) { State = said; Since = Local(J.Dbl(st, "started")); launched = DateTime.MinValue; Problem = said == "unsaved" ? "A batch could not be saved. Check the disk, do not quit yet." : ""; activeAt = DateTime.Now; }
            else if (State == "starting" && launched != DateTime.MinValue && (DateTime.Now - launched).TotalSeconds < 120) { }
            else
            {
                if (State == "starting") Problem = "Iris did not start.";
                else if (State == "recording" || State == "paused") { if (said != "stopped") Problem = "Iris stopped by itself."; }
                State = "off";
            }
            Waiting = (int)J.Num(fresh ? st : dg, "waiting");
            List(st);

            Failed = J.List(J.Get(dg, "failed")).Count; Last = J.Str(dg, "last"); Cost = J.Dbl(dg, "cost");
            MomFile = J.Str(dg, "file"); PrivateFile = J.Str(dg, "private_file"); Pending = Texts(dg, "pending"); Errors = Texts(dg, "errors").Distinct().ToList();
            Today = J.List(J.Get(dg, "activities")).Select(a => new Bullet { Start = J.Str(a, "start"), Text = J.Str(a, "text") }).Reverse().ToList();
            string day = J.Str(dg, "day");
            Moms = J.List(J.Get(dg, "meetings")).Select(m =>
            {
                Meeting of = new Meeting
                {
                    Id = J.Str(m, "id"), Title = J.Str(m, "title"), Start = J.Str(m, "start"), End = J.Str(m, "end"), Private = J.Yes(m, "private"), Missing = (int)J.Num(m, "missing"),
                    Points = Texts(m, "points"), Decisions = Texts(m, "decisions"),
                    Actions = J.List(J.Get(m, "actions")).Select(a => Task_(a, true)).ToList()
                };
                of.AnchoredActions = J.List(J.Get(m, "actions")).Select(a => ParseActionAnchor(a, day, of, of.Private ? PrivateFile : MomFile, File.Exists)).ToList();
                return of;
            }).Reverse().ToList();
            foreach (object m in J.List(J.Get(dg, "meetings")))
            {
                Meeting of = Moms.First(x => x.Id == J.Str(m, "id"));
                Tasks.Sync(day, of, J.List(J.Get(m, "actions")).Where(a => Tasks.Mine(J.Str(a, "owner"))).Select(a => Task_(a, false)).ToList());
            }
            // Only a meeting that turns up while we watch is news.
            foreach (Meeting m in Moms) if (seen.Add(day + m.Id) && seenDay == day) NewMom(m);
            if (dg != null) seenDay = day;

            Spend = J.Get(sp, "spend") == null ? -1 : J.Dbl(sp, "spend"); Budget = J.Get(sp, "max") == null ? -1 : J.Dbl(sp, "max");
            SpendError = J.Str(sp, "error"); SpendAt = Local(J.Dbl(sp, "at")); DateTime reset; SpendReset = DateTime.TryParse(J.Str(sp, "reset"), out reset) ? reset : DateTime.MinValue;
        }

        public string Gate = "online";
        public void Build(object cronFile, object procFile)
        {
            List<Job> l = new List<Job>();
            if (Known)
            {
                l.Add(new Job { Name = "Iris recorder", State = Problem != "" ? "fail" : State == "recording" ? "ok" : Live ? "run" : "idle", Line = Problem != "" ? Problem : State == "off" ? "off" : State });
                l.Add(new Job { Name = "Recap queue", State = Failed > 0 ? "fail" : Waiting > 0 && Live ? "run" : Waiting > 0 ? "idle" : "ok", Line = Failed > 0 ? Failed + " recordings failed today" : Waiting > 0 ? Waiting + (Live ? " waiting" : " waiting for Iris to run") : "empty",
                    Act = Failed > 0 && !digesting ? "RETRY" : "", Do = Retry });
                string bad = digestTrouble != "" ? digestTrouble : Errors.Count > 0 ? string.Join(", ", Errors) + ", will retry" : "";
                l.Add(new Job { Name = "MoM and summary", State = bad != "" ? "fail" : digesting ? "run" : "ok", Line = bad != "" ? bad : digesting ? "checking for new meetings" : Last != "" ? "covers up to " + Last : "nothing recorded today" });
            }
            l.Add(new Job { Name = "Hermes gateway", State = Gate == "online" ? "ok" : Gate == "connecting" ? "run" : "fail", Line = Gate });
            foreach (object j in J.List(J.Get(cronFile, "jobs")))
            {
                bool on = J.Yes(j, "enabled"), bad = J.Str(j, "last_status") != "ok" && J.Str(j, "last_status") != ""; DateTime next;
                l.Add(new Job { Name = J.Str(j, "name"), State = !on ? "idle" : bad ? "fail" : "ok", Line = !on ? "paused" : bad ? "last run failed: " + J.Str(j, "last_error") : "last run ok", Right = on && DateTime.TryParse(J.Str(j, "next_run_at"), out next) ? next.ToString("HH:mm") : "" });
            }
            foreach (object p in J.List(procFile))
            {
                if (!Alive((int)J.Num(p, "pid"))) continue;
                l.Add(new Job { Name = Command(J.Str(p, "command")), State = "run", Line = "background process", Right = Hud.Ago((DateTime.Now - Local(J.Dbl(p, "started_at"))).TotalSeconds) });
            }
            Jobs = l.OrderBy(j => j.State == "fail" ? 0 : 1).ToList();
        }

        // Program and script only: arguments can hold keys.
        public static string Command(string c)
        {
            string last = c.Split(new[] { "&&", ";", "\n" }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).LastOrDefault(x => x != "" && !x.StartsWith("cd ")) ?? "process";
            string[] parts = last.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).SkipWhile(x => x.Contains("=")).ToArray();
            Func<string, string> tail = x => x.Trim('"', '\'').Split('/', '\\').Last();
            if (parts.Length == 0) return "process";
            return tail(parts[0]) + (parts.Length > 1 && !parts[1].StartsWith("-") && !parts[1].Contains("=") && parts[1].Length < 60 ? " " + tail(parts[1]) : "");
        }
    }
}
