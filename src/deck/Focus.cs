using System;
using System.Collections.Generic;

namespace Vizor.Deck
{
    // What a focus block set out to do, what was seen, and what is still unclear. Facts only.
    class FocusSummary
    {
        public int Minutes;
        public string Intended = "";
        public List<string> Observed = new List<string>();
        public List<string> Unverified = new List<string>();
        public string Format()
        {
            List<string> l = new List<string>();
            l.Add("Focus: " + Minutes + (Minutes == 1 ? " minute" : " minutes"));
            l.Add("Intended: " + Intended);
            l.Add("Observed: " + Observed.Count);
            if (Observed.Count == 0) l.Add("- none"); else foreach (string x in Observed) l.Add("- " + x);
            l.Add("Unverified: " + Unverified.Count);
            if (Unverified.Count == 0) l.Add("- none"); else foreach (string x in Unverified) l.Add("- " + x);
            return string.Join("\n", l.ToArray());
        }
    }

    // A stretch of undisturbed work, then a break. Cards wait meanwhile, except approvals.
    class Focus
    {
        public DateTime From, Until; public string State = "";     // "" | focus | break
        public int Done, Failed; public bool On { get { return State == "focus"; } }
        public Action<string> Ended = delegate { };                // the state that is over
        DateTime seen; TimeSpan gone;                              // the last look at the clock, and the time the computer slept
        public string Goal = "";                                   // what this block set out to do
        public List<string> SessionIds = new List<string>();       // sessions this block is bound to
        public bool Paused;
        public List<string> Observed = new List<string>();         // verified facts recorded during this block
        public List<string> Unverified = new List<string>();       // unclear items recorded during this block
        DateTime pausedAt = DateTime.MinValue; TimeSpan pausedTotal = TimeSpan.Zero;
        readonly HashSet<string> verifiedBy = new HashSet<string>();   // bound sessions with a verified fact
        bool endedOnce;                                            // a block ends once, however it is asked to
        public void Start(string state, int minutes, DateTime now)
        {
            Goal = ""; SessionIds.Clear(); Paused = false; pausedAt = DateTime.MinValue; pausedTotal = TimeSpan.Zero;
            Observed.Clear(); Unverified.Clear(); verifiedBy.Clear(); endedOnce = false;
            seen = now; gone = TimeSpan.Zero; State = state; From = now; Until = now.AddMinutes(minutes); if (state == "focus") Done = Failed = 0;
        }
        public void Start(string state, int minutes, DateTime now, string goal, IEnumerable<string> sessionIds)
        {
            Start(state, minutes, now);
            Goal = goal == null ? "" : goal.Trim();
            if (sessionIds != null) foreach (string raw in sessionIds)
            {
                if (raw == null) continue; string id = raw.Trim();
                if (id != "" && !SessionIds.Contains(id)) SessionIds.Add(id);
            }
        }
        public void More(int minutes) { if (State != "") Until = Until.AddMinutes(minutes); }
        public void Pause(DateTime now) { if (State == "" || Paused) return; Paused = true; pausedAt = now; }
        public void Resume(DateTime now)
        {
            if (State == "" || !Paused) return;
            TimeSpan span = now > pausedAt ? now - pausedAt : TimeSpan.Zero;
            pausedTotal = pausedTotal + span; Until = Until.Add(span); seen = now; Paused = false; pausedAt = DateTime.MinValue;
        }
        public void Stop()
        {
            if (State == "" || endedOnce) return;
            endedOnce = true; Paused = false; string was = State; State = ""; Ended(was);
        }
        public void Tick(DateTime now)
        {
            if (Paused) { seen = now; return; }
            DateTime end = now < Until ? now : Until; if (seen != DateTime.MinValue && end - seen > TimeSpan.FromMinutes(2)) gone += end - seen; seen = now;
            if (State != "" && now >= Until)
            {
                if (now - Until > TimeSpan.FromHours(1)) { if (!endedOnce) { endedOnce = true; Paused = false; string was = State; State = ""; Ended("late"); } }
                else Stop();
            }
        }
        public string Left(DateTime now)
        {
            TimeSpan s = Paused ? Until - pausedAt : Until - now;
            if (s < TimeSpan.Zero) s = TimeSpan.Zero;
            return (s.TotalHours >= 1 ? (int)s.TotalHours + ":" + s.Minutes.ToString("00") : s.Minutes.ToString()) + ":" + s.Seconds.ToString("00");
        }
        // Record a fact seen during the block. Only bound sessions count, and only while focusing.
        public bool Observe(string sessionId, string fact, bool verified)
        {
            if (State != "focus" || string.IsNullOrWhiteSpace(fact)) return false;
            string sid = sessionId == null ? "" : sessionId.Trim();
            if (SessionIds.Count > 0 && !SessionIds.Contains(sid)) return false;
            string f = fact.Trim(); List<string> l = verified ? Observed : Unverified;
            if (!l.Contains(f)) l.Add(f);
            if (verified && sid != "" && SessionIds.Count > 0) verifiedBy.Add(sid);
            return true;
        }
        int ActiveMinutes(DateTime now)
        {
            DateTime at = Until < now ? Until : now; TimeSpan pausedNow = TimeSpan.Zero;   // a block that ended in a pause keeps pausedAt
            if (pausedAt != DateTime.MinValue && at > pausedAt) pausedNow = at - pausedAt;
            TimeSpan worked = at - From - gone - pausedTotal - pausedNow;
            if (worked < TimeSpan.Zero) worked = TimeSpan.Zero;
            return (int)Math.Round(worked.TotalMinutes);
        }
        public FocusSummary BuildSummary(DateTime now, IEnumerable<Sess> sessions = null)
        {
            FocusSummary sum = new FocusSummary(); sum.Minutes = ActiveMinutes(now);
            string intended = Goal == "" ? "No goal set" : Goal;
            if (SessionIds.Count > 0) intended += " (" + SessionIds.Count + (SessionIds.Count == 1 ? " session bound" : " sessions bound") + ")";
            sum.Intended = intended;
            foreach (string x in Observed) sum.Observed.Add(x);
            if (sum.Observed.Count == 0)
            {
                string any = SessionIds.Count > 0 ? ", in any session" : "";   // the count is not only of the bound ones
                if (Done > 0) sum.Observed.Add(Done + (Done == 1 ? " session turn finished" : " session turns finished") + (Failed > 0 ? ", " + Failed + " failed" : "") + any);
                else if (Failed > 0) sum.Observed.Add(Failed + (Failed == 1 ? " session turn failed" : " session turns failed") + any);
            }
            foreach (string x in Unverified) sum.Unverified.Add(x);
            if (sessions != null && SessionIds.Count > 0)
            {
                List<Sess> known = new List<Sess>();
                foreach (Sess x in sessions) if (x != null) known.Add(x);
                foreach (string id in SessionIds)
                {
                    if (verifiedBy.Contains(id)) continue;
                    string name = id;
                    foreach (Sess x in known) if (x.Id == id) { if (x.Title != null && x.Title.Trim() != "") name = x.Title.Trim(); break; }
                    string line = "No verified outcome observed for session " + name;
                    sum.Unverified.Add(sum.Unverified.Contains(line) ? line + " (" + id + ")" : line);
                }
            }
            return sum;
        }
        // Only what was seen: how long, and what the agents finished meanwhile.
        public string Say(DateTime now)
        {
            int m = ActiveMinutes(now); List<string> l = new List<string> { m + (m == 1 ? " minute" : " minutes") + " of focus." };
            if (Done > 0) l.Add(Done + (Done == 1 ? " session turn finished" : " session turns finished") + (Failed > 0 ? ", " + Failed + " failed" : "") + "."); else if (Failed > 0) l.Add(Failed + (Failed == 1 ? " session turn failed." : " session turns failed.")); return string.Join(" ", l.ToArray());
        }
        public Dictionary<string, object> Save()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["state"] = State; d["from"] = From.ToString("o"); d["until"] = Until.ToString("o"); d["done"] = Done; d["failed"] = Failed;
            d["goal"] = Goal; d["sessions"] = new List<string>(SessionIds); d["paused"] = Paused;
            d["paused_at"] = pausedAt == DateTime.MinValue ? "" : pausedAt.ToString("o"); d["paused_sec"] = pausedTotal.TotalSeconds; d["gone_sec"] = gone.TotalSeconds;
            d["observed"] = new List<string>(Observed); d["unverified"] = new List<string>(Unverified); d["verified"] = new List<string>(verifiedBy);
            return d;
        }
        static TimeSpan Span(object o, string key) { double sec = J.Dbl(o, key); return sec > 0 && sec < 1e9 ? TimeSpan.FromSeconds(sec) : TimeSpan.Zero; }
        public void Load(object o)
        {
            DateTime a, b; string s = J.Str(o, "state"); if (s != "focus" && s != "break" || !DateTime.TryParse(J.Str(o, "from"), out a) || !DateTime.TryParse(J.Str(o, "until"), out b)) return;
            TimeSpan rest = Span(o, "paused_sec"); if (b - a - rest > TimeSpan.FromHours(12)) return;   // a night in pause makes a block long, not wrong
            State = s; From = a; Until = b; Done = (int)J.Num(o, "done"); Failed = (int)J.Num(o, "failed");
            Goal = (J.Str(o, "goal") ?? "").Trim();
            SessionIds.Clear(); foreach (object x in J.List(J.Get(o, "sessions"))) { string id = x as string; if (id == null) continue; id = id.Trim(); if (id != "" && !SessionIds.Contains(id)) SessionIds.Add(id); }
            Paused = J.Yes(o, "paused"); pausedAt = DateTime.MinValue; string pa = J.Str(o, "paused_at"); DateTime at;
            if (pa != "" && DateTime.TryParse(pa, out at)) pausedAt = at;
            pausedTotal = rest; gone = Span(o, "gone_sec"); seen = DateTime.MinValue;
            if (Paused && pausedAt == DateTime.MinValue) Paused = false; if (!Paused) pausedAt = DateTime.MinValue;
            Observed.Clear(); foreach (object x in J.List(J.Get(o, "observed"))) { string v = x as string; if (v == null) continue; v = v.Trim(); if (v != "" && !Observed.Contains(v)) Observed.Add(v); }
            Unverified.Clear(); foreach (object x in J.List(J.Get(o, "unverified"))) { string v = x as string; if (v == null) continue; v = v.Trim(); if (v != "" && !Unverified.Contains(v)) Unverified.Add(v); }
            verifiedBy.Clear(); foreach (object x in J.List(J.Get(o, "verified"))) { string v = x as string; if (v == null) continue; v = v.Trim(); if (v != "" && SessionIds.Contains(v)) verifiedBy.Add(v); }
            endedOnce = false;
        }
        public static void Tests(Action<string, bool> Is)
        {
            DateTime t = new DateTime(2026, 12, 25, 14, 0, 0); Focus f = new Focus(); string over = ""; f.Ended = s => over = s; f.Start("focus", 25, t); for (int i = 1; i <= 24; i++) f.Tick(t.AddMinutes(i)); Is("focus: runs until its time", f.On && over == "" && f.Left(t.AddMinutes(1)) == "24:00");
            f.Done = 2; f.Failed = 1; Focus g = new Focus(); g.Load(J.Obj(J.Text(f.Save()))); Is("focus: survives a restart", g.On && g.Until == f.Until && g.Done == 2);
            f.More(10); for (int i = 25; i <= 34; i++) f.Tick(t.AddMinutes(i)); Is("focus: can be made longer", f.On); f.Tick(t.AddMinutes(35)); Is("focus: ends once, with what was seen", !f.On && over == "focus" && f.Say(t.AddMinutes(35)) == "35 minutes of focus. 2 session turns finished, 1 failed.");
            g.Tick(t.AddHours(9)); Is("focus: an old one ends without a word", !g.On); g.Load(J.Obj("{\"state\":\"x\"}")); Is("focus: nonsense is ignored", g.State == ""); f.Start("focus", 90, t); Is("focus: hours are shown", f.Left(t) == "1:30:00");
            f.Start("focus", 25, t); f.Tick(t.AddMinutes(2)); f.Tick(t.AddMinutes(70)); Is("focus: time asleep is not focus", !f.On && f.Say(t.AddMinutes(70)) == "2 minutes of focus.");
        }
    }
}
