using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Vizor.Deck
{
    // How long turns took on this computer. Lengths only, never what they were about.
    class Pace
    {
        const int Keep = 400, Enough = 20;
        public string File_ = "";
        public List<double> Turns = new List<double>();    // seconds of work, without the time spent waiting for a person
        public List<double> Ratios = new List<double>();   // real time left / time left if every step took the same

        public void Load(string file)
        {
            File_ = file;
            try { if (File.Exists(file)) { object o = J.Obj(File.ReadAllText(file)); Turns = Nums(o, "turns"); Ratios = Nums(o, "ratios"); } }
            catch (Exception e) { Log.Write("pace: " + e.GetType().Name); }
        }
        static List<double> Nums(object o, string key) { return J.List(J.Get(o, key)).Select(x => Convert.ToDouble(x)).ToList(); }

        public void Learn(Sess s)
        {
            double total = s.Took - s.Paused; if (total < 1 || Tracker.Failed(s) || Tracker.Stopped(s)) return;
            Turns.Add(total);
            foreach (double[] m in s.Marks) if (m[0] > 30 && total > m[0]) Ratios.Add((total - m[0]) / Naive(m));
            if (Turns.Count > Keep) Turns.RemoveRange(0, Turns.Count - Keep); if (Ratios.Count > Keep) Ratios.RemoveRange(0, Ratios.Count - Keep);
            if (File_ == "") return;
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>(); d["turns"] = Turns.Select(x => Math.Round(x)).ToList(); d["ratios"] = Ratios.Select(x => Math.Round(x, 3)).ToList();
                File.WriteAllText(File_, J.Text(d), new UTF8Encoding(false));
            }
            catch (Exception e) { Log.Write("pace save: " + e.GetType().Name); }
        }
        // A mark is { seconds worked, steps done, steps in all }.
        static double Naive(double[] m) { return m[0] / m[1] * (m[2] - m[1]); }
        static double Upper(IEnumerable<double> v) { List<double> l = v.OrderBy(x => x).ToList(); return l[(int)((l.Count - 1) * 0.75)]; }

        // Seconds within which three out of four comparable turns were done. -1: not enough to say anything.
        public double Left(Sess s, double worked)
        {
            if (worked < 30) return -1;
            double[] m = s.Marks.LastOrDefault();
            if (m != null && s.Done == (int)m[1] && s.Steps.Count == (int)m[2] && Ratios.Count >= Enough)
            {
                double left = m[0] + Naive(m) * Upper(Ratios) - worked; if (left > 0) return left;
            }
            List<double> longer = Turns.Where(x => x > worked).ToList();
            return longer.Count < Enough ? -1 : Upper(longer) - worked;
        }
        public string Say(Sess s)
        {
            double left = Left(s, s.Worked); if (left < 0 || left > 7200) return "";
            int m = Math.Max(1, (int)Math.Ceiling(left / 60)); if (m > 10) m = (m + 4) / 5 * 5; // no false precision
            return "likely under " + (m < 60 ? m + "m" : (m + 59) / 60 + "h") + " more";
        }
    }

    // Tasks from the minutes that carry the user's name. They stay until ticked, whatever day it is.
    class Todo { public string Meeting = "", Title = "", Day = "", Text = "", Done = ""; public bool Private; }
    class Tasks
    {
        public string File_ = ""; public List<string> Me = new List<string>(); public List<Todo> All = new List<Todo>();
        static string Today { get { return DateTime.Now.ToString("yyyy-MM-dd"); } }
        public IEnumerable<Todo> Open { get { return All.Where(t => t.Done == ""); } }
        // Ticked ones stay in sight for the day, so a wrong click can be taken back.
        public List<Todo> Shown { get { return All.Where(t => t.Done == "" || t.Done == Today).OrderBy(t => t.Done == "" ? 0 : 1).ThenByDescending(t => t.Day).ToList(); } }

        public void Load(string file)
        {
            File_ = file;
            try
            {
                if (!File.Exists(file)) return;
                All = J.List(J.Get(J.Obj(File.ReadAllText(file, Encoding.UTF8)), "tasks")).Select(o => new Todo { Meeting = J.Str(o, "meeting"), Title = J.Str(o, "title"), Day = J.Str(o, "day"), Text = J.Str(o, "text"), Done = J.Str(o, "done"), Private = J.Yes(o, "private") }).ToList();
            }
            catch (Exception e) { Log.Write("tasks: " + e.GetType().Name); File_ = ""; } // never write over a file that could not be read
        }
        void Save()
        {
            if (File_ == "") return;
            try
            {
                List<object> l = new List<object>();
                foreach (Todo t in All) { Dictionary<string, object> d = new Dictionary<string, object>(); d["meeting"] = t.Meeting; d["title"] = t.Title; d["day"] = t.Day; d["text"] = t.Text; d["done"] = t.Done; d["private"] = t.Private; l.Add(d); }
                Dictionary<string, object> all = new Dictionary<string, object>(); all["tasks"] = l;
                File.WriteAllText(File_ + ".tmp", J.Text(all), new UTF8Encoding(false)); File.Copy(File_ + ".tmp", File_, true); File.Delete(File_ + ".tmp");
            }
            catch (Exception e) { Log.Write("tasks save: " + e.GetType().Name); }
        }
        public bool Mine(string owner) { return System.Text.RegularExpressions.Regex.Split(owner, @"\W+").Any(w => Me.Any(m => string.Equals(m, w, StringComparison.OrdinalIgnoreCase))); }

        // The minutes of a meeting can be rewritten. Ticked tasks stay, open ones follow the newest text.
        public void Sync(string day, Meeting m, List<string> mine)
        {
            string id = day + "/" + m.Id; List<Todo> had = All.Where(t => t.Meeting == id).ToList(); bool changed = false;
            foreach (Todo t in had) if (t.Done == "" && !mine.Contains(t.Text)) { All.Remove(t); changed = true; }
            foreach (string s in mine.Distinct()) if (!had.Any(t => t.Text == s)) { All.Add(new Todo { Meeting = id, Title = m.Title, Day = day, Text = s, Private = m.Private }); changed = true; }
            if (changed) Save();
        }
        public void Tick(Todo t) { t.Done = t.Done == "" ? Today : ""; Save(); }
    }
}
