using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    class Chore { public string Id = Guid.NewGuid().ToString("N"), Text = "", Folder = "", Sid = "", AfterId = ""; }

    // Tasks that run one after another, each in its own session. Anything but a clean finish stops the line.
    class Queue
    {
        public const int Max = 10;
        public readonly List<Chore> Waiting = new List<Chore>(); public Chore Now; public bool Paused; public string Why = "";
        public readonly HashSet<string> CleanDone = new HashSet<string>();
        public readonly Dictionary<string, string> Outcomes = new Dictionary<string, string>();
        public Func<Chore, Task<string>> Launch; public Func<Task<string>> Gate = () => Task.FromResult("");   // both answer with a reason, or ""
        public Action Changed = delegate { }; public Action<string> Halted = delegate { }; public Action<int> Cleared = delegate { }; int run;   // how many tasks ended well in a row; all of them, when the line is empty
        readonly string file; bool busy, blind;   // blind: the file is there but could not be read now, so writing would lose what is in it
        public int Settle = 30000; int looks;     // how often a finished turn is looked at again while its subagents still work
        class Removed { public Chore C; public int Idx; public bool Held; public string Why; }
        readonly List<Removed> removed = new List<Removed>();
        public bool CanUndo { get { return removed.Count > 0; } }

        public Queue(string file)
        {
            this.file = file;
            if (file == "") return;
            object root = Read(); if (root == null) return;
            foreach (object o in J.List(J.Get(root, "waiting"))) Waiting.Add(Chore_(o));
            foreach (object o in J.List(J.Get(root, "clean_done")))
            {
                string id = o as string;
                if (id == null && o != null) id = Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(id)) CleanDone.Add(id);
            }
            Dictionary<string, object> outs = J.Get(root, "outcomes") as Dictionary<string, object>;
            if (outs != null) foreach (string id in outs.Keys) Outcomes[id] = J.Str(outs, id);
            object ran = J.Get(root, "running");
            if (ran != null)
            {
                // Without a session its start was never answered: it waits again, under its old id. With one it ran, and how it ended was not seen.
                Chore c = Chore_(ran);
                if (c.Sid != "") Outcomes[c.Id] = "Vizor was closed while it ran"; else if (!Waiting.Any(x => x.Id == c.Id)) Waiting.Insert(0, c);
            }
            if (Waiting.Count > 0) { Paused = true; Why = "Vizor was restarted"; }   // never starts work nobody is waiting for
        }
        static Chore Chore_(object o) { return new Chore { Id = J.Str(o, "id"), Text = J.Str(o, "text"), Folder = J.Str(o, "folder"), Sid = J.Str(o, "sid"), AfterId = J.Str(o, "after_id") }; }
        static Dictionary<string, object> Dict(Chore c)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["id"] = c.Id; d["text"] = c.Text; d["folder"] = c.Folder; d["sid"] = c.Sid ?? ""; d["after_id"] = c.AfterId ?? "";
            return d;
        }
        // Half a file gives way to the one before and is kept aside. A file in use is left alone: the one before may name tasks that ran since.
        object Read()
        {
            foreach (string f in new[] { file, file + ".bak" })
                for (int go = 0; go < 5 && File.Exists(f); go++)
                    try
                    {
                        object root = J.Obj(File.ReadAllText(f, Encoding.UTF8)); if (root != null) return root;
                        break;
                    }
                    catch (Exception e)
                    {
                        Log.Write("queue: " + e.GetType().Name);
                        if (e is IOException || e is UnauthorizedAccessException) { if (go == 4) { blind = true; return null; } System.Threading.Thread.Sleep(60); continue; }
                        try { File.Copy(f, file + ".corrupt", true); } catch (Exception x) { Log.Write("queue aside: " + x.GetType().Name); }
                        break;
                    }
            return null;
        }
        void Save() { Store(); Changed(); }
        void Store()
        {
            if (file == "" || blind) return;
            try
            {
                Dictionary<string, object> outs = new Dictionary<string, object>();
                foreach (KeyValuePair<string, string> kv in Outcomes) outs[kv.Key] = kv.Value ?? "";
                Dictionary<string, object> all = new Dictionary<string, object>();
                all["waiting"] = Waiting.Select(Dict).ToList(); if (Now != null) all["running"] = Dict(Now);
                all["clean_done"] = CleanDone.ToList(); all["outcomes"] = outs;
                Disk.Write(file, J.Text(all));
            }
            catch (Exception e) { Log.Write("queue save: " + e.GetType().Name); }
        }
        public string Add(string text, string folder, string id) { return Add(text, folder, id, ""); }
        public string Add(string text, string folder, string id, string afterId)
        {
            afterId = (afterId ?? "").Trim();
            if (afterId != "")
            {
                if (afterId == id) return "A task cannot depend on itself.";
                if (Cycle(id, afterId)) return "Dependency cycle detected.";
            }
            if (Waiting.Any(c => c.Id == id) || Now != null && Now.Id == id) return "";
            if (Waiting.Count >= Max) return "The queue holds " + Max + " tasks at most.";
            Waiting.Add(new Chore { Id = id, Text = text, Folder = folder, AfterId = afterId }); Save(); Next(); return "";
        }
        public string Edit(string id, string text, string folder)
        {
            if (Now != null && Now.Id == id) return "Running task cannot be edited.";
            Chore c = Waiting.FirstOrDefault(x => x.Id == id);
            if (c == null) return "Task not found.";
            if (string.IsNullOrWhiteSpace(text)) return "Task prompt cannot be empty.";
            if (c.Sid != "" && (text.Trim() != c.Text || (folder ?? "") != c.Folder)) return "This task may have started already. Remove it and add a new one.";   // Hermes takes an id once: the new words would never run
            c.Text = text.Trim(); c.Folder = folder ?? ""; Save(); return "";
        }
        public bool Move(string id, int toIndex)
        {
            int from = Waiting.FindIndex(x => x.Id == id);
            if (from < 0) return false;
            int to = Math.Max(0, Math.Min(toIndex, Waiting.Count - 1));
            if (to == from) return false;
            Chore c = Waiting[from];
            Waiting.RemoveAt(from);
            Waiting.Insert(to, c);
            Save(); return true;
        }
        public bool MoveBy(string id, int delta)
        {
            int from = Waiting.FindIndex(c => c.Id == id);
            if (from < 0) return false;
            return Move(id, from + delta);
        }
        public void Remove(Chore c)
        {
            int idx = c == null ? -1 : Waiting.IndexOf(c);
            if (idx >= 0) { Waiting.RemoveAt(idx); removed.Add(new Removed { C = c, Idx = idx, Held = Paused, Why = Why }); }
            if (Waiting.Count == 0 && Now == null) { run = 0; Paused = false; Why = ""; }
            Save();
        }
        public Chore UndoRemove()
        {
            if (removed.Count == 0) return null;
            Removed item = removed[removed.Count - 1];
            bool twice = FindChore(item.C.Id) != null;
            if (!twice && (Waiting.Count >= Max || Cycle(item.C.Id, item.C.AfterId))) return null;   // no place for it now: it can still be taken back later
            removed.RemoveAt(removed.Count - 1); if (twice) return null;
            if (item.Held && !Paused && Now == null && Waiting.Count == 0) { Paused = true; Why = item.Why; }   // removing the last one had ended the pause
            Waiting.Insert(Math.Min(item.Idx, Waiting.Count), item.C); Save(); Next(); return item.C;
        }
        public string SetDependency(string id, string afterId)
        {
            if (Now != null && Now.Id == id) return "Running task cannot be edited.";
            Chore target = Waiting.FirstOrDefault(c => c.Id == id);
            if (target == null) return "Task not found.";
            afterId = (afterId ?? "").Trim();
            if (afterId == "") { target.AfterId = ""; Save(); return ""; }
            if (afterId == id) return "A task cannot depend on itself.";
            if (Cycle(id, afterId)) return "Dependency cycle detected.";
            target.AfterId = afterId; Save(); return "";
        }
        Chore FindChore(string id)
        {
            if (Now != null && Now.Id == id) return Now;
            foreach (Chore c in Waiting) if (c.Id == id) return c;
            return null;
        }
        bool Cycle(string id, string afterId)
        {
            string cur = afterId;
            HashSet<string> seen = new HashSet<string>();
            while (!string.IsNullOrEmpty(cur))
            {
                if (cur == id) return true;
                if (!seen.Add(cur)) return true;
                Chore dep = FindChore(cur);
                if (dep == null) return false;
                cur = (dep.AfterId ?? "").Trim();
            }
            return false;
        }
        public static bool IsCleanEvidence(Sess s)
        {
            return Settled(s) && !Helped(s);
        }
        static bool Helped(Sess s) { return s.Moons.Any(m => !m.Over); }   // background subagents write on after the turn
        static bool Settled(Sess s)
        {
            return s != null && s.Outcome == "completed" && !Tracker.Failed(s) && !Tracker.Stopped(s)
                && !s.Did.Partial && !s.Did.Tests.Any(r => r.Bad || !r.Ok) && !s.Steps.Any(st => !st.Done);
        }
        public string BlockedReason(Chore c)
        {
            if (c == null || string.IsNullOrEmpty(c.AfterId)) return "";
            if (CleanDone.Contains(c.AfterId)) return "";
            string prev;
            if (Outcomes.TryGetValue(c.AfterId, out prev)) return "Blocked: dependency not clean (" + prev + ")";
            Chore dep = FindChore(c.AfterId);
            if (dep != null) return "Waiting for " + dep.Text.Replace("\r", "").Replace("\n", " ").Trim();
            return "Waiting for dependency " + c.AfterId;
        }
        static string NotCleanReason(Sess s)
        {
            if (Tracker.Failed(s)) return "the task before failed";
            if (Tracker.Stopped(s)) return "the task before was stopped";
            if (s.Did.Tests.Any(r => r.Bad)) return "the task's tests failed";
            if (s.Did.Tests.Any(r => !r.Ok)) return "the task's tests were unclear";
            if (s.Steps.Any(st => !st.Done)) return "work remains on the task";
            if (s.Did.Partial) return "the task was only partly seen";
            if (Settled(s)) return "the task's subagents were still working";
            return "the task before ended without a clear result";
        }
        public void Clear() { Waiting.Clear(); removed.Clear(); if (Now == null) { run = 0; Paused = false; Why = ""; } Save(); }
        public void Pause() { Paused = true; Why = "paused by you"; Changed(); }
        public void Resume() { Paused = false; Why = ""; Changed(); Next(); }
        void Halt(string why)
        {
            run = 0;
            Now = null; if (Waiting.Count == 0) { Paused = false; Why = ""; Save(); return; }
            Paused = true; Why = why; Save(); Halted(why);
        }

        public async void Next()
        {
            if (busy || Paused || Now != null || Waiting.Count == 0) return;
            busy = true; Chore c = null; bool sent = false;
            try
            {
                string no = await Gate();
                if (Paused || Waiting.Count == 0) return;
                if (no != "") { Halt(no); return; }
                int idx = Waiting.FindIndex(x => BlockedReason(x) == "");
                if (idx < 0) { Halt(BlockedReason(Waiting[0])); return; }
                c = Waiting[idx]; Waiting.RemoveAt(idx); Now = c; Save();
                string bad = await Launch(c); sent = bad == "";
                if (Now != c) { }   // over before the call came back, and already counted
                else if (sent) Store();   // now with its session
                else { Waiting.Insert(Math.Min(idx, Waiting.Count), c); Halt(bad); }   // its id stays, so another try cannot run it twice
            }
            catch (Exception e)
            {
                Log.Write("queue: " + e.GetType().Name + " " + e.Message);
                if (c != null && Now == c && !sent) Waiting.Insert(0, c);
                if (!sent) Halt("something went wrong");
            }
            finally { busy = false; }
            if (Now == null) Next();   // it can be over before the launch call returns
        }
        public void Ended(Sess s)
        {
            if (s == null || string.IsNullOrEmpty(s.Id)) return;
            if (Now == null || Now.Sid != s.Id) { Late(s); return; }
            string id = Now.Id;
            if (Settled(s) && Helped(s)) { Look(s, Now); return; }
            if (IsCleanEvidence(s))
            {
                CleanDone.Add(id); Outcomes[id] = "clean";
                Now = null; run++; Save(); if (Waiting.Count == 0) { int n = run; run = 0; Cleared(n); } else Next();
            }
            else
            {
                string reason = NotCleanReason(s);
                Outcomes[id] = reason;
                Halt(reason);
            }
        }
        // Its start was not confirmed, so it went back in line, but it did run. It must not run again.
        void Late(Sess s)
        {
            Chore c = Waiting.FirstOrDefault(x => x.Sid == s.Id); if (c == null) return;
            Waiting.Remove(c); bool clean = IsCleanEvidence(s); if (clean) CleanDone.Add(c.Id);
            Outcomes[c.Id] = clean ? "clean" : NotCleanReason(s);
            if (Waiting.Count == 0 && Now == null) { run = 0; Paused = false; Why = ""; }
            Save();
        }
        // Mostly the subagents wake the session for another turn, and that one ends the task. If not, two quiet looks do.
        async void Look(Sess s, Chore c)
        {
            int mine = ++looks, quiet = 0;
            while (quiet < 2)
            {
                await Task.Delay(Settle);
                if (mine != looks || Now != c || s.Active || !Settled(s)) return;
                quiet = Helped(s) ? 0 : quiet + 1;
            }
            Ended(s);
        }
        public void Left(Sess s) { if (Now == null || s == null || Now.Sid != s.Id) return; Outcomes[Now.Id] = "its session was closed"; Halt("the session of the task before was closed"); }
    }
}
