using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    // Local client of the Hermes gateway (`hermes gateway attach`, protocol hermes-gateway-v1).
    // Reads never attach to a session. Answering attaches for one call, then detaches.
    // Every Tracker access happens on the UI thread (the captured SynchronizationContext).
    partial class Gateway
    {
        public readonly Tracker T = new Tracker();
        public Action Changed = delegate { };
        public string State = "connecting";       // connecting | online | offline
        ClientWebSocket ws; int ids;
        readonly ConcurrentDictionary<string, TaskCompletionSource<Dictionary<string, object>>> calls = new ConcurrentDictionary<string, TaskCompletionSource<Dictionary<string, object>>>();
        readonly SemaphoreSlim sending = new SemaphoreSlim(1);

        public static string Exe() { string exe = Path.Combine(Home(), @"hermes-agent\.hermes\bin\hermes.exe"); return File.Exists(exe) ? exe : "hermes"; }
        public static string Home()
        {
            string h = Environment.GetEnvironmentVariable("HERMES_HOME");
            return string.IsNullOrEmpty(h) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "hermes") : h;
        }

        // Cheap check before `gateway attach` starts a Python process.
        static bool Alive()
        {
            try
            {
                Dictionary<string, object> s = J.Obj(File.ReadAllText(Path.Combine(Home(), "gateway_state.json")));
                if (J.Str(s, "gateway_state") != "running") return false;
                using (Process p = Process.GetProcessById((int)J.Num(s, "pid"))) return !p.HasExited;
            }
            catch { return false; }
        }

        static string Attach()
        {
            ProcessStartInfo i = new ProcessStartInfo(Exe(), "gateway attach --json");
            i.UseShellExecute = false; i.CreateNoWindow = true; i.RedirectStandardOutput = true; i.RedirectStandardError = true;
            i.StandardOutputEncoding = Encoding.UTF8;
            using (Process p = Process.Start(i))
            {
                p.ErrorDataReceived += delegate { }; p.BeginErrorReadLine();
                Task<string> read = p.StandardOutput.ReadToEndAsync();
                if (!read.Wait(60000)) { try { p.Kill(); } catch { } throw new TimeoutException("attach timed out"); }
                p.WaitForExit(5000);
                return read.Result;
            }
        }

        public async void Run()
        {
            int wait = 3;
            while (true)
            {
                bool was = false;
                try
                {
                    if (!Alive()) throw new InvalidOperationException("gateway is not running");
                    await Connect();
                    State = "online"; was = true; wait = 3; Log.Write("online"); Sweep();
                    while (ws.State == WebSocketState.Open) { await Poll(); Changed(); await Task.Delay(1200); }
                }
                catch (Exception e) { Log.Write("connection: " + e.GetType().Name + " " + e.Message); }
                State = "offline"; Drop(); Changed();
                await Task.Delay(wait * 1000);
                if (!was) wait = Math.Min(30, wait * 2);
            }
        }

        async Task Connect()
        {
            Dictionary<string, object> a = J.Obj(await Task.Run((Func<string>)Attach));
            string url = J.Str(a, "url"); if (url == "") throw new InvalidOperationException("attach: " + J.Str(a, "state"));
            if (!new Uri(url).IsLoopback) throw new InvalidOperationException("attach: gateway is not local");
            ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            foreach (object p in J.List(J.Get(a, "protocols"))) ws.Options.AddSubProtocol(Convert.ToString(p));
            using (CancellationTokenSource c = new CancellationTokenSource(15000)) await ws.ConnectAsync(new Uri(url), c.Token);
            Task ignored = Task.Run(() => Receive(ws));
        }

        void Drop()
        {
            ClientWebSocket w = ws; ws = null; if (w != null) w.Dispose();
            foreach (string k in calls.Keys.ToList()) { TaskCompletionSource<Dictionary<string, object>> t; if (calls.TryRemove(k, out t)) t.TrySetException(new IOException("disconnected")); }
        }

        async Task Receive(ClientWebSocket w)
        {
            byte[] buf = new byte[65536];
            try
            {
                while (w.State == WebSocketState.Open)
                {
                    using (MemoryStream m = new MemoryStream())
                    {
                        WebSocketReceiveResult r;
                        do
                        {
                            r = await w.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None).ConfigureAwait(false);
                            if (r.MessageType == WebSocketMessageType.Close) { w.Abort(); return; }
                            m.Write(buf, 0, r.Count);
                        } while (!r.EndOfMessage);
                        Dictionary<string, object> msg = J.Obj(Encoding.UTF8.GetString(m.GetBuffer(), 0, (int)m.Length));
                        TaskCompletionSource<Dictionary<string, object>> t;
                        if (calls.TryRemove(J.Str(msg, "id"), out t)) t.TrySetResult(msg);
                    }
                }
            }
            catch (Exception e) { Log.Write("receive: " + e.Message); try { w.Abort(); } catch { } }
        }

        async Task<object> Call(string method, Dictionary<string, object> args)
        {
            ClientWebSocket w = ws; if (w == null) throw new IOException("offline");
            string id = "px" + Interlocked.Increment(ref ids);
            TaskCompletionSource<Dictionary<string, object>> t = new TaskCompletionSource<Dictionary<string, object>>();
            calls[id] = t;
            Dictionary<string, object> f = new Dictionary<string, object>();
            f["jsonrpc"] = "2.0"; f["id"] = id; f["method"] = method; f["params"] = args;
            byte[] b = Encoding.UTF8.GetBytes(J.Text(f));
            await sending.WaitAsync();
            try { await w.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Text, true, CancellationToken.None); }
            finally { sending.Release(); }
            if (await Task.WhenAny(t.Task, Task.Delay(90000)) != t.Task)   // the gateway can stand still for half a minute while it builds an agent
            {
                TaskCompletionSource<Dictionary<string, object>> x; calls.TryRemove(id, out x);
                w.Abort(); throw new TimeoutException(method + " timed out");
            }
            Dictionary<string, object> r = await t.Task;
            object err = J.Get(r, "error");
            if (err != null)
            {
                string why = J.Str(J.Get(err, "data"), "reason");
                throw new Refused(why == "" ? J.Str(err, "message") : why);
            }
            return J.Get(r, "result");
        }
        class Refused : Exception { public Refused(string m) : base(m) { } }

        static Dictionary<string, object> P(params object[] kv)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        DateTime detailsAt = DateTime.MinValue;
        readonly HashSet<string> asked = new HashSet<string>();
        async Task Poll()
        {
            int known = T.All.Count;
            List<Sess> read = T.Rows(J.List(J.Get(await Call("session.active_list", P()), "sessions")));
            foreach (Sess s in read)
            {
                try
                {
                    bool first = s.Epoch == null;
                    if (first)
                    {
                        // First sight: learn the epoch, then replay a little history for the current activity and open prompts.
                        object head = await Call("session.events.since", P("session_id", s.Id));
                        s.Epoch = J.Str(head, "replay_epoch"); s.Cursor = Math.Max(0, J.Num(head, "last_sequence") - 400);
                    }
                    if (first && s.Active) s.Did.Partial = true;   // a message.start in the replay takes this back
                    bool ok = T.Events(s, await Call("session.events.since", P("session_id", s.Id, "replay_epoch", s.Epoch, "last_sequence", s.Cursor)));
                    if (first && s.Active) await Began(s);
                    if (s.Status != "waiting") asked.Remove(s.Id);
                    else if ((!ok || s.Prompts.Count == 0) && asked.Add(s.Id)) await Snapshot(s);
                }
                catch (Refused e) { Log.Write("events refused: " + e.Message); }
            }
            foreach (Sess s in T.All.Values.Where(x => !x.Active && x.Epoch != null && !read.Contains(x) && x.Moons.Any(m => !m.Over)).ToList())
                try { object e = await Call("session.events.since", P("session_id", s.Id, "replay_epoch", s.Epoch, "last_sequence", s.Cursor)); if (!Tracker.Begun(e)) { T.Events(s, e); if (J.List(J.Get(e, "events")).Any(x => J.Str(x, "type") == "message.complete")) read.Add(s); } }   // a whole turn between two polls still gets its card
                catch (Refused e) { Log.Write("moons refused: " + e.Message); }
            if (T.All.Count != known || read.Any(s => !s.Active) || (DateTime.Now - detailsAt).TotalSeconds > 15) await Details();
            T.EndOfPoll(read);
        }

        async Task Details()
        {
            detailsAt = DateTime.Now;
            foreach (object row in J.List(J.Get(await Call("session.list", P("scope", "live", "picker", true)), "sessions")))
            {
                Sess s; if (!T.All.TryGetValue(J.Str(row, "id"), out s)) continue;
                if (J.Str(row, "cwd") != "") s.Cwd = J.Str(row, "cwd"); s.Repo = J.Str(row, "workspace");   // the folder it started in
                if (s.LastReply == "") s.LastReply = J.Str(row, "last_reply");
                double at = J.Dbl(row, "last_active_at"); if (at > 0) s.LastActive = at;
            }
        }

        // Attach, do one thing, detach. One at a time: a late detach would end the attachment of the next visit.
        readonly SemaphoreSlim visit = new SemaphoreSlim(1);
        async Task<object> Visit(string sid, bool messages, Func<object, Task<object>> go)
        {
            await visit.WaitAsync();
            try
            {
                object snap = await Call("session.resume", messages ? P("session_id", sid) : P("session_id", sid, "omit_messages", true)), r = snap; Exception bad = null;
                try { if (go != null) r = await go(snap); } catch (Exception e) { bad = e; }
                await Detach(sid, snap);
                if (bad != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(bad).Throw();
                return r;
            }
            finally { visit.Release(); }
        }
        async Task Detach(string sid, object snap)
        {
            try { await Call("session.detach", P("session_id", sid, "subscription_id", J.Str(snap, "subscription_id"))); }
            catch (Exception e) { Log.Write("detach: " + e.Message); }
        }

        async Task Began(Sess s)
        {
            Tracker.CatchUp(s, await Visit(s.Id, true, null));
        }

        // A session that was already waiting before its request was in our reach: ask for the open prompts once.
        async Task Snapshot(Sess s)
        {
            foreach (object p in J.List(J.Get(await Visit(s.Id, false, null), "prompts"))) T.Open(s, Tracker.Read(p));
        }

        // A new instruction. While a turn runs it waits its turn. The same id sent twice is taken once.
        public async Task<string> Tell(Sess s, string text, string id)
        {
            return await Act(s, "reply", snap => Call("prompt.submit", P("session_id", s.Id, "submission_id", id, "text", text)));
        }
        // A new session with its first task. The same id again finds the same session and the same task.
        public async Task<string> Begin(string text, string folder, string id, Action<string> made)
        {
            if (!Directory.Exists(folder)) return "That folder does not exist.";
            await visit.WaitAsync();
            try
            {
                object snap = await Call("session.create", P("request_id", id, "source", "cli", "cwd", folder, "cwd_explicit", true)); string sid = J.Str(snap, "session_id");
                Exception bad = null; T.Await(sid, folder, text); made(sid);
                try { await Call("prompt.submit", P("session_id", sid, "submission_id", id + "-1", "text", text)); } catch (Exception e) { bad = e; T.All[sid].Expect = false; }
                await Detach(sid, snap);
                if (bad != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(bad).Throw();
                Log.Write("session started"); Changed(); return "";
            }
            catch (Exception e) { Log.Write("start failed: " + e.Message); return e is Refused ? "Hermes refused it: " + e.Message : "Not confirmed, try again."; }
            finally { visit.Release(); }
        }
        // Folders of earlier sessions, newest first.
        public async Task<List<string>> Recent()
        {
            List<string> l = T.All.Values.OrderByDescending(s => s.LastActive).Select(s => s.Cwd).ToList();
            try { l.AddRange(J.List(J.Get(await Call("session.list", P("scope", "stored", "limit", 200, "picker", true)), "sessions")).Select(r => J.Str(r, "cwd"))); } catch (Exception e) { Log.Write("folders: " + e.Message); }
            return l.Select(Folders.Clean).Where(f => !Folders.Common(f)).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).Take(12).ToList();
        }
        // Stops the turn that is running now; what is queued stays queued until the next instruction.
        public async Task<string> Stop(Sess s)
        {
            long gen = s.Gen;   // taken at the click: Hermes refuses it when another turn has begun since
            return await Act(s, "stop", snap => Call("session.interrupt", P("session_id", s.Id, "execution_generation", gen > 0 ? gen : J.Num(snap, "execution_generation"), "hold_queue", true)));
        }
        async Task<string> Act(Sess s, string what, Func<object, Task<object>> go)
        {
            try
            {
                await Visit(s.Id, false, go);
                Log.Write(what + " sent"); return "";
            }
            catch (Exception e) { Log.Write(what + " failed: " + e.Message); return e.Message == "stale_generation" ? "That turn is already over." : e is Refused ? "Hermes refused it: " + e.Message : "Not confirmed, try again."; }
        }

        // The gateway matches the exact prompt id and generation, so a late click can never answer a newer prompt.
        public async Task Answer(Prompt p, string value)
        {
            if (p.Sending) return;
            p.Sending = true; p.Error = ""; Changed();
            try
            {
                string status = J.Str(await Visit(p.Sid, false, snap => Call(p.Kind == "clarify" ? "clarify.respond" : "approval.respond",
                    P("session_id", p.Sid, "execution_generation", p.Gen, "prompt_id", p.Id, p.Kind == "clarify" ? "answer" : "choice", value))), "status");
                Log.Write("answer " + p.Kind + " -> " + status);
                Sess s; if (T.All.TryGetValue(p.Sid, out s)) T.Close(s, p);
            }
            catch (Exception e)
            {
                Log.Write("answer failed: " + e.Message);
                p.Error = "Not sent (" + e.Message + "). Try again or answer in Hermes.";
            }
            p.Sending = false; Changed();
        }
    }

    static class Log
    {
        static readonly object gate = new object();
        public static readonly string Dir = ConfigStore.DataDir;
        // Connection and outcome lines only: never commands, questions or tickets.
        public static void Write(string line)
        {
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(Dir); string f = Path.Combine(Dir, "deck.log");
                    if (File.Exists(f) && new FileInfo(f).Length > 262144) File.Delete(f);
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }
}
