using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    class Window { public string Label = ""; public double Used; public DateTime Reset, Out; }   // Out: when it runs dry at the present pace, if that comes before the reset
    class Plan { public string Name = "", Source = "", Problem = ""; public DateTime At; public List<Window> Windows = new List<Window>(); }

    // V039 usage attribution: an account quota is not the same thing as what the projects used.
    class UsageSample
    {
        public string Project = "", SessionId = "", WindowLabel = "", Unit = "tokens";
        public double Amount = 0;
    }
    class UsageBucket
    {
        public string Key = "", Label = "";
        public double Amount;
        public int Sessions;
        public bool IsUnknown;
    }
    class UsageReport
    {
        public string AccountScope = "", WindowLabel = "", Unit = "tokens", Summary = "";
        public bool HasTelemetry, HasAccountTotal, OverAttributed;
        public double AccountTotal = -1;    // -1 when the account report is unavailable, never rendered as 0
        public double AttributedTotal;
        public double UnknownAmount = -1;   // -1 when the account total is unavailable, >= 0 once it is known
        public List<UsageBucket> Buckets = new List<UsageBucket>();
    }

    // What is left of each subscription. The tools that own the logins are asked for their usage report;
    // no token is read here and no model is called.
    class Quota
    {
        const int Minutes = 30;
        static readonly string File_ = Path.Combine(ConfigStore.DataDir, "quota.json");
        public List<Plan> Plans = new List<Plan>(); public bool Busy; public Action Changed = delegate { };
        public bool Alarm { get { return Plans.Any(p => p.Windows.Any(w => w.Used >= 0.9 && w.Reset > DateTime.Now)); } }
        DateTime asked = DateTime.MinValue;
        static readonly string Past = Path.Combine(ConfigStore.DataDir, "quota-history.json");
        readonly Dictionary<string, List<double[]>> seen = new Dictionary<string, List<double[]>>();   // { unix time, share used }

        // A straight line through the recent readings. Reports come in whole percents, so small moves say nothing.
        public static DateTime Forecast(List<double[]> past, string label, DateTime reset)
        {
            if (past.Count < 2) return DateTime.MinValue;
            double[] now = past[past.Count - 1]; double back = label == "5 hours" ? 2 * 3600 : label == "Week" ? 48 * 3600 : 7 * 86400;
            double[] from = past.First(p => now[0] - p[0] <= back); double dt = now[0] - from[0], rise = now[1] - from[1];
            if (dt < back / 6 || rise < 0.03 || now[1] >= 1) return DateTime.MinValue;
            DateTime at = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(now[0] + (1 - now[1]) * dt / rise).ToLocalTime();
            return at < reset ? at : DateTime.MinValue;
        }
        public static void Note(List<double[]> past, double unix, double used)
        {
            if (past.Count > 0 && used < past[past.Count - 1][1] - 0.02) past.Clear();   // the window started over
            past.Add(new[] { unix, used }); past.RemoveAll(p => unix - p[0] > 8 * 86400);
        }
        void Judge(Plan p, bool note)
        {
            foreach (Window w in p.Windows)
            {
                string key = p.Name + "/" + w.Label; List<double[]> l; if (!seen.TryGetValue(key, out l)) seen[key] = l = new List<double[]>();
                if (note) Note(l, Tracker.Unix(DateTime.UtcNow), w.Used);
                w.Out = Forecast(l, w.Label, w.Reset);
            }
        }

        // name -> Hermes provider, or "agy" for the Antigravity CLI
        public Quota(object sources)
        {
            Dictionary<string, object> d = sources as Dictionary<string, object>; if (d == null) return;
            foreach (KeyValuePair<string, object> s in d) Plans.Add(new Plan { Name = s.Key, Source = Convert.ToString(s.Value) });
            try { if (File.Exists(Past)) foreach (KeyValuePair<string, object> k in J.Obj(File.ReadAllText(Past))) seen[k.Key] = J.List(k.Value).Select(x => J.List(x).Select(n => Convert.ToDouble(n)).ToArray()).ToList(); }
            catch (Exception e) { Log.Write("quota history: " + e.GetType().Name); }
            try
            {
                if (!File.Exists(File_)) return; object old = J.Obj(File.ReadAllText(File_, Encoding.UTF8));
                foreach (Plan p in Plans)
                {
                    object o = J.Get(old, p.Name); if (o == null || J.Str(o, "source") != p.Source) continue;
                    p.At = new DateTime((long)J.Num(o, "at")); p.Windows = Parse(p.Source, J.Str(o, "report")); Judge(p, false);
                }
            }
            catch (Exception e) { Log.Write("quota cache: " + e.GetType().Name); }
        }

        static string Short(string l)
        {
            string s = l.ToLowerInvariant();
            return s.Contains("rolling") || s.Contains("session") || s.Contains("five hour") ? "5 hours" : s == "weekly" || s == "current week" || s.StartsWith("weekly limit") ? "Week" : s == "monthly" ? "Month" : l;
        }
        // V039: a project key is a slash path with no trailing slash; anything else is not a project.
        public static string NormalizeProjectKey(string raw)
        {
            return Folders.Clean(raw).Replace('\\', '/').TrimEnd('/');
        }
        static string Fmt(double v) { return v > 0 && v < 0.005 ? "<0.01" : v.ToString("0.##", CultureInfo.InvariantCulture); }
        class Tally { public string Key = "", Label = ""; public double Amount; public HashSet<string> Sessions = new HashSet<string>(StringComparer.Ordinal); }

        // Separates the account quota (a total, or -1 when the provider gave no report) from what each
        // project used, and keeps the remainder visible as an explicit Unknown bucket instead of guessing.
        public static UsageReport Attribute(string accountScope, string windowLabel, double? accountTotal, IEnumerable<UsageSample> samples, string unit)
        {
            string u = string.IsNullOrWhiteSpace(unit) ? "tokens" : unit.Trim();
            string scope = string.IsNullOrWhiteSpace(accountScope) ? "Account" : accountScope.Trim();
            string win = (windowLabel ?? "").Trim();
            List<Tally> known = new List<Tally>();
            Dictionary<string, Tally> byKey = new Dictionary<string, Tally>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> unknownSessions = new HashSet<string>(StringComparer.Ordinal);
            double knownSum = 0, unattributedSum = 0;
            int knownCount = 0, unattributedCount = 0;
            if (samples != null)
            {
                foreach (UsageSample s in samples)
                {
                    if (s == null) continue;
                    double amount = s.Amount;
                    if (double.IsNaN(amount) || double.IsInfinity(amount) || amount < 0) continue;
                    // Windows overlap (5 hours is part of the week) and tokens are not dollars: neither may be added up.
                    if (!string.Equals((s.WindowLabel ?? "").Trim(), win, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.Equals(string.IsNullOrWhiteSpace(s.Unit) ? "tokens" : s.Unit.Trim(), u, StringComparison.OrdinalIgnoreCase)) continue;
                    string key = NormalizeProjectKey(s.Project);
                    string sid = (s.SessionId ?? "").Trim();
                    if (key == "")
                    {
                        unattributedSum += amount; unattributedCount++;
                        if (sid != "") unknownSessions.Add(sid);
                        continue;
                    }
                    Tally t;
                    if (!byKey.TryGetValue(key, out t))
                    {
                        t = new Tally { Key = key, Label = Folders.Short(key) };
                        if (t.Label == "") t.Label = key;
                        byKey[key] = t; known.Add(t);
                    }
                    t.Amount += amount; knownSum += amount; knownCount++;
                    if (sid != "") t.Sessions.Add(sid);
                }
            }
            List<UsageBucket> buckets = new List<UsageBucket>();
            foreach (Tally t in known)
                buckets.Add(new UsageBucket { Key = t.Key, Label = t.Label, Amount = t.Amount, Sessions = t.Sessions.Count, IsUnknown = false });
            buckets.Sort(delegate(UsageBucket a, UsageBucket b)
            {
                int c = b.Amount.CompareTo(a.Amount);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Label, b.Label);
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });

            bool hasTotal = accountTotal.HasValue && !double.IsNaN(accountTotal.Value) && !double.IsInfinity(accountTotal.Value) && accountTotal.Value >= 0;
            UsageReport r = new UsageReport();
            r.AccountScope = scope; r.WindowLabel = win; r.Unit = u;
            if (!hasTotal)
            {
                if (knownCount == 0 && unattributedCount == 0)
                {
                    r.HasTelemetry = false; r.HasAccountTotal = false; r.AccountTotal = -1; r.AttributedTotal = 0; r.UnknownAmount = -1;
                    r.Summary = scope + " usage unavailable (no telemetry)";
                    return r;
                }
                r.HasTelemetry = true; r.HasAccountTotal = false; r.AccountTotal = -1; r.UnknownAmount = unattributedSum;
                r.AttributedTotal = knownSum; r.OverAttributed = false;
                r.Buckets = buckets;
                if (unattributedSum > 0 || unattributedCount > 0)
                    r.Buckets.Add(new UsageBucket { Key = "unknown", Label = "Unknown", Amount = unattributedSum, Sessions = unknownSessions.Count, IsUnknown = true });
                r.Summary = scope + (win != "" ? " " + win : "") + " total unknown; attributed " + Fmt(knownSum) + " " + u;
                return r;
            }
            r.HasTelemetry = true; r.HasAccountTotal = true; r.AccountTotal = accountTotal.Value; r.AttributedTotal = knownSum;
            double noise = 1e-9 * Math.Max(1, accountTotal.Value);   // 0.1 + 0.2 is a little more than 0.3
            if (knownSum <= accountTotal.Value + noise) { r.UnknownAmount = accountTotal.Value - knownSum > noise ? accountTotal.Value - knownSum : 0; r.OverAttributed = false; }
            else { r.UnknownAmount = 0; r.OverAttributed = true; }
            r.Buckets = buckets;
            if (r.UnknownAmount > 0)
                r.Buckets.Add(new UsageBucket { Key = "unknown", Label = "Unknown", Amount = r.UnknownAmount, Sessions = unknownSessions.Count, IsUnknown = true });
            r.Summary = scope + (win != "" ? " " + win : "") + " total " + Fmt(accountTotal.Value) + " " + u
                + "; attributed " + Fmt(knownSum) + " " + u + "; unknown " + Fmt(r.UnknownAmount) + " " + u
                + (r.OverAttributed ? " (over-attributed)" : "");
            return r;
        }

        static DateTime When(string s) { DateTime t; return DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out t) ? t : DateTime.MinValue; }

        // Both reports as "share used": Hermes says percent used, Antigravity says fraction remaining.
        public static List<Window> Parse(string source, string text)
        {
            List<Window> l = new List<Window>(); int at = text.IndexOf('{'); if (at < 0) return l;
            object o = J.Obj(text.Substring(at));
            if (source != "agy")
            {
                foreach (object w in J.List(J.Get(o, "windows"))) if (J.Get(w, "used_percent") != null) l.Add(new Window { Label = Short(J.Str(w, "label")), Used = J.Dbl(w, "used_percent") / 100, Reset = When(J.Str(w, "resets_at")) });
                return l;
            }
            foreach (object g in J.List(J.Get(J.Get(J.Get(o, "command"), "data"), "groups")))
            {
                if (!J.Str(g, "name").StartsWith("Gemini")) continue;
                foreach (object b in J.List(J.Get(g, "buckets"))) if (J.Get(b, "remaining_fraction") != null) l.Add(new Window { Label = Short(J.Str(b, "name")), Used = 1 - J.Dbl(b, "remaining_fraction"), Reset = When(J.Str(b, "reset_time")) });
            }
            return l.OrderBy(w => w.Label == "5 hours" ? 0 : 1).ToList();
        }

        static string Agy()
        {
            string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"agy\bin\agy.exe"); return File.Exists(p) ? p : "agy";
        }
        static string Ask(string source)
        {
            bool agy = source == "agy";
            ProcessStartInfo i = new ProcessStartInfo(agy ? Agy() : Gateway.Exe(), agy ? "-p /usage --output-format json --print-timeout 45s" : "usage --json --provider " + source)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = ConfigStore.DataDir };
            foreach (string k in new[] { "PYTHONPATH", "PYTHONHOME", "VIRTUAL_ENV" }) i.EnvironmentVariables.Remove(k);
            using (Process p = Process.Start(i))
            {
                p.StandardInput.Close(); Task<string> all = p.StandardOutput.ReadToEndAsync();
                if (!all.Wait(150000)) { try { p.Kill(); } catch { } throw new TimeoutException(); }
                return all.Result;
            }
        }

        public async void Refresh()
        {
            if (Busy || Plans.Count == 0) return;
            Busy = true; asked = DateTime.Now; Changed();
            Dictionary<string, object> keep = new Dictionary<string, object>();
            try { if (File.Exists(File_)) keep = J.Obj(File.ReadAllText(File_, Encoding.UTF8)); } catch { }
            foreach (Plan p in Plans)
            {
                Plan q = p;
                try
                {
                    string text = await Task.Run(() => Ask(q.Source)); List<Window> w = Parse(q.Source, text);
                    if (w.Count == 0) { q.Problem = "no usage report"; Log.Write("quota " + q.Name + ": no usage report"); }
                    else
                    {
                        q.Windows = w; q.At = DateTime.Now; q.Problem = ""; Judge(q, true);
                        Dictionary<string, object> k = new Dictionary<string, object>(); k["source"] = q.Source; k["at"] = q.At.Ticks; k["report"] = text; keep[q.Name] = k;
                    }
                }
                catch (Exception e) { Exception r = e is AggregateException ? e.InnerException : e; q.Problem = r is TimeoutException ? "timed out" : "could not check"; Log.Write("quota " + q.Name + ": " + r.GetType().Name); }
                Changed();
            }
            try { File.WriteAllText(File_, J.Text(keep), new UTF8Encoding(false)); File.WriteAllText(Past, J.Text(seen), new UTF8Encoding(false)); } catch (Exception e) { Log.Write("quota save: " + e.GetType().Name); }
            Busy = false; Changed();
        }
        public async void Run() { while (Plans.Count > 0) { if ((DateTime.Now - asked).TotalMinutes >= Minutes) Refresh(); await Task.Delay(30000); } }
    }
}
