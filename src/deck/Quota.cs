using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    class Window { public string Label = ""; public double Used; public DateTime Reset; }
    class Plan { public string Name = "", Source = "", Problem = ""; public DateTime At; public List<Window> Windows = new List<Window>(); }

    // What is left of each subscription. The tools that own the logins are asked for their usage report;
    // no token is read here and no model is called.
    class Quota
    {
        const int Minutes = 30;
        static readonly string File_ = Path.Combine(ConfigStore.DataDir, "quota.json");
        public List<Plan> Plans = new List<Plan>(); public bool Busy; public Action Changed = delegate { };
        public bool Alarm { get { return Plans.Any(p => p.Windows.Any(w => w.Used >= 0.9 && w.Reset > DateTime.Now)); } }
        DateTime asked = DateTime.MinValue;

        // name -> Hermes provider, or "agy" for the Antigravity CLI
        public Quota(object sources)
        {
            Dictionary<string, object> d = sources as Dictionary<string, object>; if (d == null) return;
            foreach (KeyValuePair<string, object> s in d) Plans.Add(new Plan { Name = s.Key, Source = Convert.ToString(s.Value) });
            try
            {
                if (!File.Exists(File_)) return; object old = J.Obj(File.ReadAllText(File_, Encoding.UTF8));
                foreach (Plan p in Plans)
                {
                    object o = J.Get(old, p.Name); if (o == null || J.Str(o, "source") != p.Source) continue;
                    p.At = new DateTime((long)J.Num(o, "at")); p.Windows = Parse(p.Source, J.Str(o, "report"));
                }
            }
            catch (Exception e) { Log.Write("quota cache: " + e.GetType().Name); }
        }

        static string Short(string l)
        {
            string s = l.ToLowerInvariant();
            return s.Contains("rolling") || s.Contains("session") || s.Contains("five hour") ? "5 hours" : s == "weekly" || s == "current week" || s.StartsWith("weekly limit") ? "Week" : s == "monthly" ? "Month" : l;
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
                        q.Windows = w; q.At = DateTime.Now; q.Problem = "";
                        Dictionary<string, object> k = new Dictionary<string, object>(); k["source"] = q.Source; k["at"] = q.At.Ticks; k["report"] = text; keep[q.Name] = k;
                    }
                }
                catch (Exception e) { Exception r = e is AggregateException ? e.InnerException : e; q.Problem = r is TimeoutException ? "timed out" : "could not check"; Log.Write("quota " + q.Name + ": " + r.GetType().Name); }
                Changed();
            }
            try { File.WriteAllText(File_, J.Text(keep), new UTF8Encoding(false)); } catch (Exception e) { Log.Write("quota save: " + e.GetType().Name); }
            Busy = false; Changed();
        }
        public async void Run() { while (Plans.Count > 0) { if ((DateTime.Now - asked).TotalMinutes >= Minutes) Refresh(); await Task.Delay(30000); } }
    }
}
