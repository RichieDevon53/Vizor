using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Vizor.Deck
{
    // One question a person has to answer. Kind: approval | clarify | other (answer it in Hermes itself).
    class Prompt
    {
        public string Id, Sid, Kind, Title = "", Text = "", Why = "", Error = "";
        public long Gen;
        public bool Multi, Sending, Urgent;   // Urgent: Hermes gives up on it soon, so it never waits
        public int Timeout; public DateTime Seen = DateTime.Now;   // seconds Hermes waits, 0 = not told
        public List<string> Choices = new List<string>();
    }

    class Step { public string Text = ""; public bool Done, Now; }

    // A subagent of a session, from the subagent.* events.
    class Moon
    {
        public string Id = "", Tool = ""; public bool Done; public DateTime At = DateTime.Now;
        public bool Over { get { return Done || (DateTime.Now - At).TotalMinutes > 20; } }   // its end can be missed while the gateway is away
        public static string Key(object p) { string id = J.Str(p, "subagent_id"); return id != "" ? id : J.Str(p, "delegation_id") + "#" + J.Str(p, "task_index"); }
    }

    class Sess
    {
        public readonly List<Moon> Moons = new List<Moon>();
        public string Head = "";            // card heading, when it is not a session reply
        public string Art = "", Offer = ""; public Action Take;   // a picture above the text and one button, only on such cards
        public string Id, Title = "", Status = "idle", Cwd = "", LastReply = "", Activity = "", Outcome = "";
        public double LastActive;
        public string Source = "", Repo = "", Hint = "";   // where it was opened, its git root, and the task it was started with
        public bool Expect, Seen;           // a turn was just asked for and not seen yet; a whole turn was seen
        public readonly Facts Did = new Facts();
        // Only the labels Hermes really uses are translated.
        public string From { get { return Source == "" ? "" : Source == "whatsapp" ? "WA" : Source == "local" || Source == "tui" || Source == "cli" || Source == "gui" || Source == "desktop" ? "PC" : Source.ToUpperInvariant(); } }
        public DateTime Since = DateTime.Now;
        public string Draft = "", SentText = "", SentId = "";   // a reply that was typed but not sent, and the last one tried
        public long Gen;                    // the turn on show; a stop is only meant for this one
        public DateTime HeardAt = DateTime.Now; public bool Nudged; public readonly HashSet<string> Tools = new HashSet<string>();   // tools running now
        // Long commands are normal, long silence between them is not.
        public double Quiet { get { double q = (DateTime.Now - HeardAt).TotalSeconds; return Status == "working" && q >= (Tools.Count > 0 ? 12 : 5) * 60 ? q : 0; } }
        public DateTime AskedAt = DateTime.MinValue; public double Paused;   // seconds this turn waited for a person
        public double Worked { get { return (DateTime.Now - Since).TotalSeconds - Paused - (Status == "waiting" ? (DateTime.Now - AskedAt).TotalSeconds : 0); } }
        public readonly List<double[]> Marks = new List<double[]>();       // see Pace
        public void Begin() { Steps.Clear(); Did.Clear(); Seen = false; Marks.Clear(); Tools.Clear(); Paused = 0; Took = 0; Nudged = false; Since = HeardAt = AskedAt = DateTime.Now; }
        public double Took;                 // seconds the last turn ran, 0 = not seen from here
        public List<Step> Steps = new List<Step>();   // the agent's own to-do list, only when it was written this turn
        public int Done { get { return Steps.Count(x => x.Done); } }
        public Step Now { get { return Steps.FirstOrDefault(x => x.Now) ?? Steps.FirstOrDefault(x => !x.Done); } }
        public Step Next { get { Step n = Now; return Steps.FirstOrDefault(x => !x.Done && x != n); } }
        public readonly int[] Pulse = new int[8];   // events per poll, newest last
        public bool Unseen;                 // finished and not looked at yet
        public string Epoch = null;
        public long Cursor;
        public List<Prompt> Prompts = new List<Prompt>();
        // What it is doing. A tool stays on show for a moment, because most finish between two polls.
        public string Act = "think", Tool = "", ToolText = ""; public DateTime ToolAt = DateTime.MinValue;
        bool Held { get { return Act == "think" && Tool != "" && (DateTime.Now - ToolAt).TotalSeconds < 2.5; } }
        public string Doing { get { return Held ? Tool : Act; } }
        public string DoingText { get { return Held ? ToolText : Activity; } }
        public bool Active { get { return Status != "idle"; } }
    }

    static class J
    {
        static JavaScriptSerializer Make() { JavaScriptSerializer s = new JavaScriptSerializer(); s.MaxJsonLength = int.MaxValue; s.RecursionLimit = 200; return s; }
        public static Dictionary<string, object> Obj(string text) { return Make().Deserialize<Dictionary<string, object>>(text); }
        public static string Text(object o) { return Make().Serialize(o); }
        public static object Get(object o, string key)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>; object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }
        public static string Str(object o, string key) { object v = Get(o, key); return v == null ? "" : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture); }
        public static long Num(object o, string key) { object v = Get(o, key); try { return v == null ? 0 : Convert.ToInt64(v); } catch { return 0; } }
        public static double Dbl(object o, string key) { object v = Get(o, key); try { return v == null ? 0 : Convert.ToDouble(v); } catch { return 0; } }
        public static bool Yes(object o, string key) { object v = Get(o, key); return v is bool && (bool)v; }
        public static List<object> List(object o)
        {
            List<object> r = new List<object>(); IEnumerable e = o as IEnumerable;
            if (e != null && !(o is string)) foreach (object x in e) r.Add(x);
            return r;
        }
    }

    // Pure session state: gateway answers go in, notifications come out. No network, no UI.
    class Tracker
    {
        public readonly Dictionary<string, Sess> All = new Dictionary<string, Sess>();
        public Action<Sess> Finished = delegate { };
        public Action<Sess> Silent = delegate { }, Heard = delegate { };
        public readonly Pace Pace = new Pace();
        public Action<Prompt> Opened = delegate { };
        public Action<Prompt> Settled = delegate { };
        public Action<Sess> Left = delegate { };
        public Action<Sess, string, object> Raw = delegate { };   // every event as it came, for ORBIT
        // Subagents in the background talk while their session is idle. A turn that just began is left for the next poll.
        public static bool Begun(object result) { List<string> k = J.List(J.Get(result, "events")).Select(e => J.Str(e, "type")).ToList(); return k.LastIndexOf("message.start") > k.LastIndexOf("message.complete"); }

        // A session this app just made: it is watched even if its turn is over before the next poll.
        public void Await(string id, string folder, string text)
        {
            Sess s; if (!All.TryGetValue(id, out s)) All[id] = s = new Sess { Id = id };
            s.Begin(); s.Outcome = ""; s.Unseen = false; s.Cwd = folder; s.Hint = text.Replace("\r", "").Split('\n')[0]; s.Expect = true; s.LastActive = Unix(DateTime.UtcNow);
        }
        // The one that changed the same file comes before one that is only in the same folder.
        public Sess Clash(Sess s) { return All.Values.Where(o => o != s && s.Active && o.Active && (Folders.Clash(s, o) || Folders.Both(s, o).Count > 0)).OrderByDescending(o => Folders.Both(s, o).Count).FirstOrDefault(); }
        // What waits for a person: questions first, the oldest at the top, then turns that failed and were not looked at.
        public List<Sess> Needs() { return All.Values.Where(s => s.Status == "waiting").OrderBy(s => s.AskedAt).Concat(All.Values.Where(s => !s.Active && s.Unseen && Failed(s)).OrderByDescending(s => s.LastActive)).ToList(); }

        // Rows of session.active_list. Returns the sessions whose event log should be read now.
        public List<Sess> Rows(List<object> rows)
        {
            HashSet<string> live = new HashSet<string>();
            List<Sess> read = new List<Sess>();
            foreach (object row in rows)
            {
                string id = J.Str(row, "id"); if (id == "") continue;
                live.Add(id);
                Sess s; bool fresh = !All.TryGetValue(id, out s);
                if (fresh) { s = new Sess(); s.Id = id; All[id] = s; }
                s.Title = J.Str(row, "title"); s.Source = J.Str(row, "source");
                if (s.LastActive == 0) s.LastActive = J.Dbl(row, "started_at");
                string before = s.Status, now = J.Str(row, "status"); if (now == "") now = "idle";
                bool wasActive = s.Active;
                if (now != before)
                {
                    if (before == "waiting") s.Paused += (DateTime.Now - s.AskedAt).TotalSeconds;
                    if (now == "waiting") s.AskedAt = DateTime.Now; else s.HeardAt = DateTime.Now;
                    if (wasActive && now == "idle") s.Took = (DateTime.Now - s.Since).TotalSeconds;
                    if (now == "idle") s.Since = DateTime.Now;
                    if (!wasActive) { s.Begin(); s.Unseen = false; s.Outcome = ""; s.Activity = "thinking"; s.Act = "think"; s.Tool = ""; }
                    s.Status = now;
                }
                if (s.Active) s.Expect = false;
                if (s.Active || wasActive || s.Expect) read.Add(s);
            }
            foreach (string gone in All.Keys.Where(k => !live.Contains(k) && !(All[k].Expect && (DateTime.Now - All[k].Since).TotalSeconds < 120)).ToList())
            {
                Sess out_ = All[gone];
                foreach (Prompt p in All[gone].Prompts.ToList()) Close(All[gone], p);
                All.Remove(gone); Left(out_);
            }
            return read;
        }

        // One session.events.since answer. False: the log could not be replayed from our cursor.
        public bool Events(Sess s, object result)
        {
            s.Epoch = J.Str(result, "replay_epoch");
            s.Cursor = J.Num(result, "last_sequence");
            List<object> events = J.List(J.Get(result, "events"));
            Array.Copy(s.Pulse, 1, s.Pulse, 0, 7); s.Pulse[7] = events.Count;
            if (events.Count > 0) { s.HeardAt = DateTime.Now; if (s.Nudged) { s.Nudged = false; Heard(s); } }
            foreach (object ev in events) s.Gen = Math.Max(s.Gen, J.Num(ev, "execution_generation"));
            foreach (object ev in events) Event(s, J.Str(ev, "type"), J.Get(ev, "payload"));
            HashSet<string> open = new HashSet<string>();
            foreach (object q in J.List(J.Get(result, "open_requests")))
            {
                string id = J.Str(q, "id"); if (id == "") id = J.Str(q, "request_id"); if (id == "") continue;
                open.Add(id);
                string m = J.Str(q, "method");
                Prompt p = new Prompt(); p.Id = id; p.Kind = "other"; p.Urgent = m != "clarify";
                p.Text = m == "clarify" ? "Hermes has a question for you." : m == "sudo" ? "Hermes needs a sudo password."
                       : "Hermes needs your input (" + (m == "" ? "prompt" : m) + ").";
                Open(s, p);
            }
            foreach (Prompt p in s.Prompts.Where(x => x.Kind == "other" && !open.Contains(x.Id)).ToList()) Close(s, p);
            bool whole = !J.Yes(result, "snapshot_required"); if (!whole && s.Status != "waiting") foreach (Prompt p in s.Prompts.ToList()) Close(s, p); return whole;
        }

        // Cancelled items and headings over subtasks are not work of their own.
        public static List<Step> Plan(object todos)
        {
            List<object> l = J.List(todos); HashSet<string> heads = new HashSet<string>(l.Select(x => J.Str(x, "parent")));
            return l.Where(x => J.Str(x, "status") != "cancelled" && !(J.Str(x, "id") != "" && heads.Contains(J.Str(x, "id"))))
                .Select(x => new Step { Text = J.Str(x, "content"), Done = J.Str(x, "status") == "completed", Now = J.Str(x, "status") == "in_progress" }).ToList();
        }

        // A turn that was already running when it was first seen: its real start, and the plan it wrote since.
        public static void CatchUp(Sess s, object snap)
        {
            List<object> m = J.List(J.Get(snap, "messages"));
            int at = m.FindLastIndex(x => J.Str(x, "role") == "user" && J.Str(x, "display_kind") == "");   // display_kind marks a message added mid-turn
            if (at < 0) return;
            double t = J.Dbl(m[at], "timestamp");
            if (t > 0) s.Since = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(t).ToLocalTime(); s.Marks.Clear();   // replayed events carry no time, so their marks are worthless
            if (s.Steps.Count == 0 && m.Skip(at).Any(x => J.Str(x, "role") == "tool" && (J.Str(x, "name") + J.Str(x, "tool_name")).Contains("todo")))
                s.Steps = Plan(J.Get(J.Get(snap, "todo_state"), "todos"));
        }

        void Event(Sess s, string type, object p)
        {
            Raw(s, type, p);
            if (type.StartsWith("subagent."))
            {
                string key = Moon.Key(p); Moon m = s.Moons.FirstOrDefault(x => x.Id == key); s.Moons.RemoveAll(x => x.Over && x != m);
                if (m == null && type != "subagent.complete") s.Moons.Add(m = new Moon { Id = key }); if (m == null) return;
                m.At = DateTime.Now; if (J.Str(p, "tool_name") != "") m.Tool = J.Str(p, "tool_name"); if (type == "subagent.complete") m.Done = true; return;
            }
            if (type == "todo.updated")
            {
                s.Steps = Plan(J.Get(p, "todos")); double[] m = s.Marks.LastOrDefault();
                if (s.Done > 0 && s.Done < s.Steps.Count && (m == null || m[1] != s.Done || m[2] != s.Steps.Count)) s.Marks.Add(new[] { Math.Max(1, s.Worked), s.Done, s.Steps.Count });
                return;
            }
            if (type == "message.start") s.Begin();
            if (type == "tool.complete") try { s.Did.Note(p); } catch (Exception e) { Log.Write("facts: " + e.GetType().Name); }
            if (type == "tool.start") { s.Tools.Add(J.Str(p, "tool_id")); s.Did.Trace.Call(Sort(J.Str(p, "name")), p); } else if (type == "tool.complete") s.Tools.Remove(J.Str(p, "tool_id")); else if (type == "message.complete") s.Tools.Clear();
            if (type == "tool.start") { s.Activity = s.ToolText = Describe(J.Str(p, "name"), J.Str(p, "context")); s.Act = s.Tool = Sort(J.Str(p, "name")); s.ToolAt = DateTime.Now; }
            else if (type == "tool.complete" || type == "reasoning.delta" || type == "message.start") { s.Activity = "thinking"; s.Act = "think"; }
            else if (type == "message.delta") { s.Activity = "writing the reply"; s.Act = "write"; }
            else if (type == "message.complete")
            {
                s.Outcome = J.Str(p, "outcome"); if (s.Outcome == "") s.Outcome = J.Str(p, "status");
                string t = J.Str(p, "text"); if (t.Trim() != "") s.LastReply = t;
            }
            else if (type == "approval.request" || type == "clarify.request") Open(s, Read(p));
            else if (type == "approval.settled" || type == "clarify.settled")
            {
                Prompt hit = s.Prompts.FirstOrDefault(x => x.Id == J.Str(p, "prompt_id"));
                if (hit != null) Close(s, hit);
            }
        }

        public static Prompt Read(object o)
        {
            Prompt p = new Prompt();
            p.Id = J.Str(o, "prompt_id"); p.Kind = J.Str(o, "kind"); p.Gen = J.Num(o, "execution_generation");
            p.Text = p.Kind == "clarify" ? J.Str(o, "question") : J.Str(o, "command");
            p.Timeout = (int)J.Num(o, "timeout_s"); p.Why = J.Str(o, "description"); p.Multi = J.Yes(o, "multi_select");
            foreach (object c in J.List(J.Get(o, "choices"))) p.Choices.Add(Convert.ToString(c));
            return p;
        }

        public void Open(Sess s, Prompt p)
        {
            if (p.Id == "" || s.Prompts.Any(x => x.Id == p.Id)) return;
            p.Sid = s.Id; p.Title = Name(s); s.Prompts.Add(p); Opened(p);
        }
        public void Close(Sess s, Prompt p) { if (s.Prompts.Remove(p)) Settled(p); }

        public DateTime polled = DateTime.Now;
        // After the events of a poll are in: a turn that ended is a notification.
        public void EndOfPoll(List<Sess> read)
        {
            // The computer slept or the gateway was away: nobody could have been heard, and nobody worked.
            double away = (DateTime.Now - polled).TotalSeconds; polled = DateTime.Now;
            if (away > 120) foreach (Sess s in All.Values) { s.HeardAt = DateTime.Now; if (s.Status == "working") s.Paused += away; }
            foreach (Sess s in read)
            {
                if (s.Active) { if (s.Quiet > 0 && !s.Nudged) { s.Nudged = true; Silent(s); } continue; }
                if (s.Expect) { if (s.Outcome == "") continue; s.Expect = false; s.Took = (DateTime.Now - s.Since).TotalSeconds; }
                s.Seen = true;
                Pace.Learn(s);
                foreach (Prompt p in s.Prompts.ToList()) Close(s, p);
                s.LastActive = Unix(DateTime.UtcNow);
                s.Unseen = true; Finished(s);
            }
        }

        // Longest wait first inside each group, sleeping sessions by recency; old sleepers stay off the HUD.
        public List<Sess> Visible(double now)
        {
            return All.Values.Where(s => s.Active || s.Unseen || now - s.LastActive < 12 * 3600)
                .OrderBy(s => s.Status == "waiting" ? 0 : s.Active ? 1 : s.Unseen ? 2 : 3)
                .ThenByDescending(s => s.Active ? 0 : s.LastActive).ThenBy(s => s.Since).ToList();
        }

        public static double Unix(DateTime utc) { return (utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds; }
        public static bool Failed(Sess s) { return s.Outcome == "failed" || s.Outcome == "error"; }
        public static bool Stopped(Sess s) { return s.Outcome == "interrupted" || s.Outcome == "cancelled"; }
        public static string Name(Sess s) { return s.Title.Trim() != "" ? s.Title.Trim() : s.Hint != "" ? s.Hint : "New session"; }

        public static readonly string[] Acts = { "think", "write", "terminal", "read", "edit", "search", "web", "delegate", "other" };
        public static string Sort(string tool)
        {
            string n = tool.Substring(tool.LastIndexOf("__") + (tool.Contains("__") ? 2 : 1)).ToLowerInvariant();
            if (n == "terminal" || n == "execute_code" || n.StartsWith("process")) return "terminal";
            if (n.Contains("delegate") || n.Contains("subagent")) return "delegate";
            if (n == "web_extract" || n.Contains("browser") || n.Contains("connection")) return "web";
            if (n.Contains("search")) return "search";
            if (n == "patch" || n.Contains("write") || n == "skill_manage" || n == "memory") return "edit";
            if (n.Contains("read") || n.Contains("view") || n.Contains("vision") || n.Contains("list")) return "read";
            return "other";
        }

        static string Describe(string tool, string context)
        {
            string c = context.Replace("\r", " ").Replace("\n", " ").Trim();
            if (tool == "terminal") return c == "" ? "running a command" : "$ " + c;
            string verb = tool == "read_file" ? "reading" : tool == "write_file" ? "writing" : tool == "patch" ? "editing"
                : tool == "search_files" || tool == "web_search" ? "searching" : tool == "delegate_task" ? "delegating"
                : tool == "clarify" ? "asking you" : tool.Replace("mcp__", "").Replace('_', ' ');
            return c == "" ? verb : verb + " " + c;
        }
    }
}
