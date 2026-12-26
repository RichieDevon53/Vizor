using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    // What one turn has said so far, from its events. No network.
    class Reply
    {
        public string Text = "", Doing = "", Outcome = ""; public bool Done, Asks; long part = -1;
        public void Feed(string type, object p)
        {
            if (type == "message.delta")
            {
                if (J.Num(p, "segment") != part) { part = J.Num(p, "segment"); Text = ""; }   // words between two tools are not the answer
                Text += J.Str(p, "text");
            }
            else if (type == "tool.start") { string s = Tracker.Sort(J.Str(p, "name")); Doing = s == "web" || s == "search" ? "Searching the web" : "Working"; }
            else if (type == "approval.request" || type == "clarify.request") Asks = true;
            else if (type == "message.complete")
            {
                Done = true; Outcome = J.Str(p, "outcome"); if (Outcome == "") Outcome = J.Str(p, "status");
                if (J.Str(p, "text").Trim() != "") Text = J.Str(p, "text");
            }
        }
    }

    // One question to Hermes in a session of its own that is deleted afterwards.
    partial class Gateway
    {
        const string Rules = "This is one question from a small pop-up window, and your reply is the whole conversation. Give the answer itself first, in at most 120 words, without a preamble, a recap or a question back. "
            + "Look things up on the web when the answer depends on recent facts. Only answer: do not change, send or save anything. Reply in the language of the question. Light markdown is fine.\n\nQuestion: ";
        static string Left_ { get { return Path.Combine(ConfigStore.DataDir, "once.json"); } }
        HashSet<string> owed;   // sessions that still have to be deleted, kept on disk in case Vizor quits first
        HashSet<string> Owed
        {
            get
            {
                if (owed == null) { owed = new HashSet<string>(); try { if (File.Exists(Left_)) foreach (object o in J.List(J.Get(J.Obj(File.ReadAllText(Left_)), "sessions"))) owed.Add(Convert.ToString(o)); } catch (Exception e) { Log.Write("once: " + e.GetType().Name); } }
                return owed;
            }
        }
        void Owe(string sid, bool yes)
        {
            if (yes) Owed.Add(sid); else Owed.Remove(sid);
            try { Dictionary<string, object> d = new Dictionary<string, object>(); d["sessions"] = Owed.ToList(); File.WriteAllText(Left_, J.Text(d), new UTF8Encoding(false)); } catch (Exception e) { Log.Write("once save: " + e.GetType().Name); }
        }

        // Answers with the final text. A failure is an exception whose message can be shown.
        public async Task<string> Once(string question, Action<Reply> news, CancellationToken stop)
        {
            if (State != "online") throw new InvalidOperationException("Hermes is not connected. Start its gateway, then try again.");
            string sid = "";
            try
            {
                // The "oneshot" label keeps it out of every session list while it exists.
                object snap = await Call("session.create", P("request_id", Guid.NewGuid().ToString("N"), "source", "oneshot", "hidden", true, "cwd", ConfigStore.DataDir, "cwd_explicit", true, "toolsets", new[] { "web" }, "reasoning", "low"));
                sid = J.Str(snap, "session_id"); Owe(sid, true); string epoch = J.Str(snap, "replay_epoch"); long at = J.Num(snap, "last_sequence");
                stop.ThrowIfCancellationRequested();
                await Call("prompt.submit", P("session_id", sid, "submission_id", sid + "-1", "text", Rules + question)); await Detach(sid, snap);
                Reply r = new Reply(); DateTime heard = DateTime.Now;
                while (true)
                {
                    stop.ThrowIfCancellationRequested();
                    object got = await Call("session.events.since", P("session_id", sid, "replay_epoch", epoch, "last_sequence", at)); at = J.Num(got, "last_sequence");
                    List<object> l = J.List(J.Get(got, "events")); foreach (object e in l) r.Feed(J.Str(e, "type"), J.Get(e, "payload"));
                    if (l.Count > 0) heard = DateTime.Now; else if ((DateTime.Now - heard).TotalSeconds > 150) throw new TimeoutException("Hermes went quiet. Try again.");
                    stop.ThrowIfCancellationRequested();
                    if (r.Asks || J.List(J.Get(got, "open_requests")).Count > 0) throw new InvalidOperationException("Hermes needs your approval or an answer for this. Ask it in a normal session.");
                    if (r.Done && r.Outcome != "completed") throw new InvalidOperationException("Hermes could not finish this answer. Try again.");
                    if (r.Done) { if (r.Text.Trim() == "") throw new InvalidOperationException("Hermes sent no answer. Try again."); return r.Text.Trim(); }
                    if (l.Count > 0) news(r);
                    await Task.Delay(250, stop);
                }
            }
            catch (Refused e) { Log.Write("once refused: " + e.Message); throw new InvalidOperationException("Hermes refused it: " + e.Message); }
            catch (IOException) { throw new InvalidOperationException("The connection to Hermes was lost. Try again."); }
            finally { if (sid != "") Erase(sid); }
        }

        readonly HashSet<string> erasing = new HashSet<string>();
        // The turn is stopped first if it still runs. What cannot be deleted now is deleted at the next connection.
        async void Erase(string sid)
        {
            if (!erasing.Add(sid)) return;
            try
            {
                for (int i = 0; i < 12 && State == "online"; i++)
                {
                    object snap = null;
                    try
                    {
                        snap = await Call("session.resume", P("session_id", sid, "omit_messages", true));
                        if (J.Yes(snap, "running")) { await Call("session.interrupt", P("session_id", sid, "execution_generation", J.Num(snap, "execution_generation"))); await Task.Delay(700); await Detach(sid, snap); continue; }
                        await Call("session.mutate", P("session_id", sid, "request_id", Guid.NewGuid().ToString("N"), "operation", "delete", "payload", new Dictionary<string, object>(), "expected_revision", J.Num(snap, "revision"), "expected_generation", J.Num(snap, "execution_generation")));
                        Owe(sid, false); Log.Write("once: session deleted"); return;
                    }
                    catch (Refused e)
                    {
                        if (e.Message == "not_found") { Owe(sid, false); return; }
                        if (i == 11) Log.Write("once: not deleted yet, " + e.Message);
                    }
                    if (snap != null) await Detach(sid, snap);
                    await Task.Delay(1000);
                }
            }
            catch (Exception e) { Log.Write("once: not deleted yet, " + e.GetType().Name); }
            finally { erasing.Remove(sid); }
        }
        void Sweep() { foreach (string sid in Owed.ToList()) Erase(sid); }
    }
}
