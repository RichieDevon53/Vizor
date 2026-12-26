using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Vizor.Deck
{
    // How long turns took on this computer. Lengths only, never what they were about.
    class Pace
    {
        const int Keep = 400, Enough = 20;
        public const int StaleDays = 30;
        public string File_ = "";
        public List<double> Turns = new List<double>();    // seconds of work, without the time spent waiting for a person
        public List<double> Ratios = new List<double>();   // real time left / time left if every step took the same
        public DateTime UpdatedAt = DateTime.MinValue;     // UTC, last turn learned

        public void Load(string file)
        {
            File_ = file;
            try
            {
                bool blind; object o = Disk.Read(file, out blind); if (blind) { File_ = ""; return; }   // in use: learn on, but do not write over it
                Turns = Nums(o, "turns"); Ratios = Nums(o, "ratios");
                UpdatedAt = DateTime.MinValue; DateTime at;
                if (DateTime.TryParse(J.Str(o, "updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out at)) UpdatedAt = at;
            }
            catch (Exception e) { Log.Write("pace: " + e.GetType().Name); }
        }
        static List<double> Nums(object o, string key) { return J.List(J.Get(o, key)).Select(x => Convert.ToDouble(x)).ToList(); }

        public void Learn(Sess s) { Learn(s, DateTime.UtcNow); }
        public void Learn(Sess s, DateTime nowUtc)
        {
            double total = s.Took - s.Paused; if (total < 1 || Tracker.Failed(s) || Tracker.Stopped(s)) return;
            if (UpdatedAt != DateTime.MinValue && (nowUtc - UpdatedAt).TotalDays > StaleDays) { Turns.Clear(); Ratios.Clear(); }   // too old to use, and one new turn does not change that
            Turns.Add(total);
            List<double> r = s.Marks.Where(m => m[0] > 30 && total > m[0]).Select(m => (total - m[0]) / Naive(m)).OrderBy(x => x).ToList();
            if (r.Count > 0) Ratios.Add(Quantile(r, 0.5));   // one turn is one sample, however many steps it had
            if (Turns.Count > Keep) Turns.RemoveRange(0, Turns.Count - Keep); if (Ratios.Count > Keep) Ratios.RemoveRange(0, Ratios.Count - Keep);
            UpdatedAt = nowUtc;
            if (File_ == "") return;
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>(); d["turns"] = Turns.Select(x => Math.Round(x)).ToList(); d["ratios"] = Ratios.Select(x => Math.Round(x, 3)).ToList(); d["updated_at"] = UpdatedAt.ToString("o");
                Disk.Write(File_, J.Text(d));
            }
            catch (Exception e) { Log.Write("pace save: " + e.GetType().Name); }
        }
        // A mark is { seconds worked, steps done, steps in all }.
        static double Naive(double[] m) { return m[0] / m[1] * (m[2] - m[1]); }
        static double Upper(IEnumerable<double> v) { List<double> l = v.OrderBy(x => x).ToList(); return l[(int)((l.Count - 1) * 0.75)]; }
        static double Quantile(List<double> sorted, double q) { return sorted[(int)((sorted.Count - 1) * q)]; }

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

        // A calibrated range, how many turns it rests on, and how fresh they are. Never a promise.
        public PaceEstimate Estimate(Sess s) { return Estimate(s, s.Worked, DateTime.UtcNow); }
        public PaceEstimate Estimate(Sess s, double worked, DateTime nowUtc)
        {
            double age = UpdatedAt == DateTime.MinValue ? 0 : (nowUtc - UpdatedAt).TotalDays;
            if (age > StaleDays || age < -1)   // a date in the future means a clock was wrong
                return new PaceEstimate { Valid = false, Stale = true, Samples = Turns.Count, Confidence = "insufficient", UpdatedAt = UpdatedAt, Summary = "Insufficient data (stale)" };
            if (worked < 30)
                return new PaceEstimate { Valid = false, Samples = Turns.Count, Confidence = "insufficient", UpdatedAt = UpdatedAt, Summary = "Insufficient data" };
            double[] m = s.Marks.LastOrDefault(); int plans = Math.Min(Ratios.Count, Turns.Count);   // older files hold several ratios of one turn
            if (m != null && s.Done == (int)m[1] && s.Steps.Count == (int)m[2] && plans >= Enough)
            {
                List<double> sr = Ratios.OrderBy(x => x).ToList();
                double low = Math.Max(0, m[0] + Naive(m) * Quantile(sr, 0.25) - worked);
                double high = Math.Max(low, m[0] + Naive(m) * Quantile(sr, 0.75) - worked);
                if (high > 0 && high <= 7200) return MakeEstimate(low, high, plans, "plan", nowUtc);
            }
            List<double> longer = Turns.Where(x => x > worked).OrderBy(x => x).ToList();
            if (longer.Count < Enough)
                return new PaceEstimate { Valid = false, Samples = longer.Count, Confidence = "insufficient", UpdatedAt = UpdatedAt, Summary = "Insufficient data (n=" + longer.Count + ")" };
            double lo = Math.Max(0, Quantile(longer, 0.25) - worked);
            double hi = Math.Max(lo, Quantile(longer, 0.75) - worked);
            if (hi > 7200)
                return new PaceEstimate { Valid = false, Samples = longer.Count, Confidence = "insufficient", UpdatedAt = UpdatedAt, Summary = "Insufficient data" };
            return MakeEstimate(lo, hi, longer.Count, "turns", nowUtc);
        }
        PaceEstimate MakeEstimate(double low, double high, int samples, string basis, DateTime nowUtc)
        {
            PaceEstimate e = new PaceEstimate();
            e.Valid = true; e.LowSec = low; e.HighSec = high; e.Samples = samples; e.Basis = basis;
            e.Confidence = Confidence(samples); e.UpdatedAt = UpdatedAt; e.Summary = FormatSummary(e, nowUtc);
            return e;
        }
        static string Confidence(int samples) { return samples < Enough ? "insufficient" : samples < 40 ? "low" : samples < 100 ? "medium" : "high"; }
        static int RoundMin(double sec)
        {
            if (sec < 60) return 1;
            int m = (int)Math.Ceiling(sec / 60);
            return sec <= 600 ? Math.Max(1, m) : (m + 4) / 5 * 5;   // no false precision
        }
        static string Minutes(int m) { return m < 60 ? m + "m" : (m + 59) / 60 + "h"; }
        static string FormatSummary(PaceEstimate e, DateTime nowUtc)
        {
            int from = RoundMin(e.LowSec); string low = from < 60 ? from + "m" : from / 60 + "h", high = Minutes(RoundMin(e.HighSec));
            string s = (low == high ? "~" + high : low + "-" + high) + " (n=" + e.Samples + ")";
            if (e.UpdatedAt != DateTime.MinValue) s += " \u00B7 updated " + UpdatedAgo(nowUtc, e.UpdatedAt);
            return s;
        }
        static string UpdatedAgo(DateTime nowUtc, DateTime at)
        {
            int days = (int)Math.Round((nowUtc.ToLocalTime().Date - at.ToLocalTime().Date).TotalDays);
            return days <= 0 ? "today" : days == 1 ? "1d ago" : days + "d ago";
        }
        public string Say(Sess s)
        {
            PaceEstimate e = Estimate(s);
            if (e.Valid) return e.Summary;
            if (s.Worked >= 30 && (Turns.Count > 0 || e.Stale)) return e.Summary;
            return "";
        }
    }

    // A calibrated ETA range from past turns: bounds, sample count, confidence tier, freshness.
    class PaceEstimate
    {
        public bool Valid;
        public double LowSec, HighSec;
        public int Samples;
        public string Confidence = "insufficient";
        public string Basis = "none";
        public DateTime UpdatedAt = DateTime.MinValue;
        public bool Stale;
        public string Summary = "";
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
                bool blind; Dictionary<string, object> root = Disk.Read(file, out blind);
                if (root.Count == 0) { if (blind || File.Exists(file)) File_ = ""; return; }   // never write over a file that could not be read
                All = J.List(J.Get(root, "tasks")).Select(o => new Todo { Meeting = J.Str(o, "meeting"), Title = J.Str(o, "title"), Day = J.Str(o, "day"), Text = J.Str(o, "text"), Done = J.Str(o, "done"), Private = J.Yes(o, "private") }).ToList();
            }
            catch (Exception e) { Log.Write("tasks: " + e.GetType().Name); File_ = ""; }
        }
        void Save()
        {
            if (File_ == "") return;
            try
            {
                List<object> l = new List<object>();
                foreach (Todo t in All) { Dictionary<string, object> d = new Dictionary<string, object>(); d["meeting"] = t.Meeting; d["title"] = t.Title; d["day"] = t.Day; d["text"] = t.Text; d["done"] = t.Done; d["private"] = t.Private; l.Add(d); }
                Dictionary<string, object> all = new Dictionary<string, object>(); all["tasks"] = l;
                Disk.Write(File_, J.Text(all));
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
