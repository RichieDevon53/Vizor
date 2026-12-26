using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    static class Tests
    {
        static List<object> Rows(string json) { return J.List(J.Get(J.Obj("{\"s\":" + json + "}"), "s")); }
        static object Ev(string events, string more) { return J.Obj("{\"replay_epoch\":\"e\",\"last_sequence\":5,\"snapshot_required\":false,\"events\":" + events + more + "}"); }

        public static void Run(Action<bool, string> check)
        {
            Action<string, bool> Is = (name, ok) => check(ok, name);
            Voice.Tests(Is); Orbit.Tests(Is); Board.Tests(Is); Chart.Tests(Is); PixelForm.TestPaint(Is); Finder.Tests(Is); Sketch.Tests(Is); Music.Tests(Is); Tv.Tests(Is); Station.Tests(Is); Mini.Tests(Is); Ascii.Tests(Is); Focus.Tests(Is); Disk.Tests(Is); Trace.Tests(Is); Stack.Tests(Is); Pet.Tests(Is); Inky.Tests(Is); Perch.Tests(Is); Paper.Tests(Is); Diary.Tests(Is); Blocks.Tests(Is); Chess.Tests(Is); Mines.Tests(Is); Tiles.Tests(Is); Games.Tests(Is);
            Tracker t = new Tracker(); List<string> log = new List<string>();
            t.Finished = s => log.Add("done " + s.Id + " " + s.Outcome); t.Opened = p => log.Add("open " + p.Id); t.Settled = p => log.Add("closed " + p.Id);
            Action<string> poll = json => { List<Sess> r = t.Rows(Rows(json)); t.EndOfPoll(r); };
            poll("[{\"id\":\"a\",\"title\":\"A\",\"status\":\"idle\",\"started_at\":1}]");
            Is("idle session at startup is silent", log.Count == 0 && t.All.Count == 1);
            poll("[{\"id\":\"a\",\"status\":\"idle\"},{\"id\":\"b\",\"title\":\"\",\"status\":\"idle\"}]");
            Is("new session joins by itself", t.All.ContainsKey("b") && Tracker.Name(t.All["b"]) == "New session");
            List<Sess> read = t.Rows(Rows("[{\"id\":\"a\",\"status\":\"working\"},{\"id\":\"b\",\"status\":\"idle\"}]"));
            Is("only the active session is read", read.Count == 1 && read[0].Id == "a");
            t.Events(read[0], Ev("[{\"type\":\"tool.start\",\"payload\":{\"name\":\"terminal\",\"context\":\"ls\\n-la\"}}]", ""));
            Is("activity line", t.All["a"].Activity == "$ ls -la");
            t.Events(t.All["a"], Ev("[{\"type\":\"tool.complete\",\"payload\":{}}]", ""));
            Is("a quick tool stays on show", t.All["a"].Act == "think" && t.All["a"].Doing == "terminal" && t.All["a"].DoingText == "$ ls -la");
            t.All["a"].ToolAt = DateTime.Now.AddSeconds(-3); Is("then it gives way", t.All["a"].Doing == "think" && t.All["a"].DoingText == "thinking");
            Is("tools sort into scenes", Tracker.Sort("mcp__hermes__browser_exec") == "web" && Tracker.Sort("read_file") == "read" && Tracker.Sort("patch") == "edit" && Tracker.Sort("web_search") == "search" && Tracker.Sort("delegate_task") == "delegate" && Tracker.Sort("") == "other");
            string ask = "{\"type\":\"approval.request\",\"payload\":{\"kind\":\"approval\",\"prompt_id\":\"p1\",\"execution_generation\":3,\"command\":\"rm x\",\"description\":\"why\",\"choices\":[\"once\",\"deny\"]}}";
            t.Events(t.All["a"], Ev("[" + ask + "," + ask + "]", ""));
            Prompt q = t.All["a"].Prompts.Single();
            Is("approval opens once", log.Count(x => x == "open p1") == 1 && q.Gen == 3 && q.Choices.Count == 2 && q.Text == "rm x");
            t.Events(t.All["a"], Ev("[{\"type\":\"approval.settled\",\"payload\":{\"prompt_id\":\"p1\"}}]", ""));
            Is("answer elsewhere closes it", log.Last() == "closed p1" && t.All["a"].Prompts.Count == 0);
            t.Events(t.All["a"], Ev("[]", ",\"open_requests\":[{\"id\":\"srq-1\",\"method\":\"sudo\"}]"));
            Is("sudo is display only", t.All["a"].Prompts.Single().Kind == "other");
            t.Events(t.All["a"], Ev("[]", ",\"open_requests\":[]"));
            Is("sudo card closes", t.All["a"].Prompts.Count == 0);
            read = t.Rows(Rows("[{\"id\":\"a\",\"status\":\"idle\"},{\"id\":\"b\",\"status\":\"idle\"}]"));
            t.Events(t.All["a"], Ev("[{\"type\":\"message.complete\",\"payload\":{\"text\":\"ok\",\"outcome\":\"completed\"}}]", "")); t.EndOfPoll(read);
            Is("finished turn notifies once", log.Count(x => x == "done a completed") == 1 && t.All["a"].Unseen && t.All["a"].LastReply == "ok");
            poll("[{\"id\":\"a\",\"status\":\"idle\"}]");
            Is("closed session leaves, no repeat", !t.All.ContainsKey("b") && log.Count(x => x.StartsWith("done")) == 1);
            poll("[{\"id\":\"a\",\"status\":\"working\"}]"); t.Open(t.All["a"], new Prompt { Id = "z", Kind = "approval" }); poll("[]");
            Is("vanished session takes its prompt along", log.Last() == "closed z" && t.All.Count == 0);
            t.All["old"] = new Sess { Id = "old", LastActive = 10 };
            Is("sleepers over 12h are hidden", t.Visible(10 + 13 * 3600).Count == 0 && t.Visible(10 + 3600).Count == 1);
            Is("lookalike letters are flagged", Px.Clean("r\u043C -rf") == "r? -rf");
            List<string> w = He.Wrap("satu dua tiga " + new string('x', 90), He.Prose, 120);
            Is("prose wrap keeps every character", string.Concat(w).Replace(" ", "") == "satuduatiga" + new string('x', 90) && w.All(l => He.Width(l, He.Prose) <= 120));
            string start = He.Key; HashSet<string> seen = new HashSet<string>(); for (int i = 0; i < 3; i++) { seen.Add(He.Key); He.Use(He.Next()); }
            Is("widget themes cycle through all three", seen.Count == 3 && He.Key == start && Theme.Skins.All(s => He.All.Any(k => k.Key == s.Key && k.Accent == s.Accent && k.Bg == s.Canvas)));
            HeliosList f = new HeliosList(); List<Sess> five = Enumerable.Range(0, 5).Select(i => new Sess { Id = "f" + i }).ToList(); bool steady = true;
            f.Step(five, PointF.Empty, false, 10);
            Rectangle[] orig = five.Select(s => f.Bounds(s.Id, 348)).ToArray();
            for (int y = HeliosList.Top + 2; y < HeliosList.Top + 326; y += 3)
            {
                for (int k = 0; k < 5; k++) f.Step(five, new PointF(100, y), true, 0.016);
                for (int i = 0; i < five.Count; i++) if (f.Bounds(five[i].Id, 348) != orig[i]) steady = false;
                if (five.Sum(s => f.Bounds(s.Id, 348).Height) + f.PreviewBounds(five.Count, 348).Height != 5 * HeliosList.Base + HeliosList.Budget) steady = false;
            }
            Is("session rows stay stable on hover and keep total height", steady);

            // The agent's plan and the length of a turn.
            Tracker w2 = new Tracker(); Sess j = w2.Rows(Rows("[{\"id\":\"j\",\"status\":\"working\"}]"))[0];
            string todo = "{\"type\":\"todo.updated\",\"payload\":{\"revision\":1,\"todos\":[{\"id\":\"1\",\"content\":\"head\",\"status\":\"pending\"},{\"id\":\"2\",\"parent\":\"1\",\"content\":\"a\",\"status\":\"completed\"},{\"id\":\"3\",\"parent\":\"1\",\"content\":\"b\",\"status\":\"in_progress\"},{\"id\":\"4\",\"content\":\"c\",\"status\":\"pending\"},{\"id\":\"5\",\"content\":\"d\",\"status\":\"cancelled\"}]}}";
            w2.Events(j, Ev("[" + todo + "]", ""));
            Is("steps skip headings and cancelled items", j.Done == 1 && j.Steps.Count == 3 && j.Now.Text == "b" && j.Next.Text == "c");
            w2.Events(j, Ev("[{\"type\":\"message.start\",\"payload\":{}}]", "")); Is("a new turn drops the old plan", j.Steps.Count == 0 && j.Now == null);
            double began = Tracker.Unix(DateTime.UtcNow) - 600; string snapAt = began.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Func<string, string> snap = more => "{\"todo_state\":{\"todos\":[{\"id\":\"1\",\"content\":\"a\",\"status\":\"completed\"}]},\"messages\":[{\"role\":\"tool\",\"name\":\"todo_list\"},{\"role\":\"user\",\"timestamp\":" + snapAt + "}" + more + ",{\"role\":\"user\",\"display_kind\":\"steer\",\"timestamp\":" + snapAt + "1}]}";
            Tracker.CatchUp(j, J.Obj(snap(""))); Is("a running turn gets its real start, not an old plan", Math.Abs((DateTime.Now - j.Since).TotalSeconds - 600) < 5 && j.Steps.Count == 0);
            Tracker.CatchUp(j, J.Obj(snap(",{\"role\":\"tool\",\"name\":\"todo_list\"}"))); Is("a plan written this turn is picked up", j.Done == 1);
            w2.Rows(Rows("[{\"id\":\"j\",\"status\":\"idle\"}]")); Is("a finished turn keeps its length and plan", Math.Abs(j.Took - 600) < 5 && j.Steps.Count == 1);

            // Silence, pace, tasks and forecasts.
            Tracker h1 = new Tracker(); int hush = 0, back = 0; h1.Silent = s => hush++; h1.Heard = s => back++;
            Action tick = () => h1.EndOfPoll(h1.Rows(Rows("[{\"id\":\"h\",\"status\":\"working\"}]"))); tick(); Sess q1 = h1.All["h"];
            q1.HeardAt = DateTime.Now.AddMinutes(-4); tick(); Is("four quiet minutes are fine", hush == 0);
            q1.HeardAt = DateTime.Now.AddMinutes(-6); tick(); tick(); Is("a silent agent is reported once", hush == 1 && q1.Quiet > 0);
            h1.Events(q1, Ev("[{\"type\":\"tool.start\",\"payload\":{\"tool_id\":\"t\",\"name\":\"terminal\"}}]", "")); Is("news takes the warning back", back == 1 && q1.Quiet == 0);
            q1.HeardAt = DateTime.Now.AddMinutes(-6); tick(); Is("a long command may take its time", hush == 1);
            q1.HeardAt = DateTime.Now.AddMinutes(-13); tick(); Is("but not forever", hush == 2);
            h1.Rows(Rows("[{\"id\":\"h\",\"status\":\"waiting\"}]")); q1.HeardAt = DateTime.Now.AddHours(-1); Is("waiting for a person is not silence", q1.Quiet == 0);
            q1.AskedAt = DateTime.Now.AddSeconds(-100); q1.Since = DateTime.Now.AddSeconds(-300); Is("waiting is not work", Math.Abs(q1.Worked - 200) < 2);
            h1.EndOfPoll(h1.Rows(Rows("[{\"id\":\"h\",\"status\":\"idle\"}]"))); Is("a turn teaches the pace, without the wait", h1.Pace.Turns.Count == 1 && Math.Abs(h1.Pace.Turns[0] - 200) < 2);

            h1.Rows(Rows("[{\"id\":\"h\",\"status\":\"working\"}]")); hush = 0; q1.HeardAt = DateTime.Now.AddHours(-1); q1.Since = DateTime.Now.AddHours(-1); h1.polled = DateTime.Now.AddMinutes(-59); tick();
            Is("sleep is neither silence nor work", hush == 0 && q1.Worked < 90);
            h1.Events(q1, Ev("[{\"type\":\"message.start\",\"execution_generation\":7,\"payload\":{}}]", "")); Is("a stop knows which turn it is for", q1.Gen == 7);

            Pace pc = new Pace(); Sess ps = new Sess { Status = "working" }; Is("no history, no estimate", pc.Left(ps, 60) < 0);
            for (int i = 1; i <= 40; i++) pc.Turns.Add(i * 10); Is("three out of four longer turns", Math.Abs(pc.Left(ps, 100) - 220) < 11 && pc.Left(ps, 390) < 0);
            for (int i = 0; i < 20; i++) pc.Ratios.Add(1); ps.Steps = Tracker.Plan(J.List(J.Get(J.Obj("{\"t\":[{\"status\":\"completed\"},{\"status\":\"in_progress\"},{\"status\":\"pending\"}]}"), "t"))); ps.Marks.Add(new[] { 100.0, 1, 3 });
            Is("a plan gives a closer estimate", Math.Abs(pc.Left(ps, 150) - 150) < 1);

            Tasks tk = new Tasks { Me = { "Fern" } }; Meeting mt = new Meeting { Id = "1", Title = "M" };
            Is("only my name counts", tk.Mine("fern & Basil") && !tk.Mine("Fernando") && !tk.Mine(""));
            tk.Sync("d", mt, new List<string> { "a", "b" }); tk.Tick(tk.All[0]); tk.Sync("d", mt, new List<string> { "a", "c" });
            Is("ticked tasks stay ticked, open ones follow the minutes", tk.All.Count == 2 && tk.Open.Single().Text == "c" && tk.Shown.Count == 2);
            tk.All[0].Done = "2020-01-01"; Is("yesterday's ticks leave", tk.Shown.Count == 1); tk.Sync("d", mt, new List<string> { "a", "c" }); Is("and do not come back", tk.Open.Count() == 1);

            List<double[]> use = new List<double[]>(); double u0 = Tracker.Unix(DateTime.UtcNow); Quota.Note(use, u0 - 3600, 0.4); Quota.Note(use, u0, 0.7);
            DateTime dry = Quota.Forecast(use, "5 hours", DateTime.Now.AddHours(4)); Is("the pace says when it runs out", Math.Abs((dry - DateTime.Now).TotalMinutes - 60) < 1);
            Is("no warning when the reset comes first", Quota.Forecast(use, "5 hours", DateTime.Now.AddMinutes(30)) == DateTime.MinValue);
            Quota.Note(use, u0 + 60, 0.0); Is("a reset starts the readings over", use.Count == 1 && Quota.Forecast(use, "5 hours", DateTime.Now.AddHours(4)) == DateTime.MinValue);

            // What a turn did, from its tool results.
            Func<string, string, string> done = (tool, more) => "{\"type\":\"tool.complete\",\"payload\":{\"name\":\"" + tool + "\"," + more + "}}";
            Func<string, string, int, string> shell = (cmd, output, code) => done("terminal", "\"args\":{\"command\":" + J.Text(cmd) + "},\"result\":" + J.Text("{\"output\":" + J.Text(output) + ",\"exit_code\":" + code + ",\"error\":null}"));
            Func<string, string, int, Facts.Run> run = (cmd, output, code) => { Facts f2 = new Facts(); f2.Note(J.Get(J.Obj(shell(cmd, output, code)), "payload")); return f2.Tests.SingleOrDefault(); };
            Is("test commands are recognised", new[] { "cd /c/x && python -m pytest -q", "npx vitest run a.test.js 2>&1 | tail -3", "for f in a b; do timeout 200 npx vitest run $f; done", "CI=1 npm test", "npm run test:unit", "go test ./...", "'C:/Py/python.exe' -m unittest".Replace('\'', '"'), "node --test tests", "./Vizor.exe --selftest", "uv run pytest" }.All(c => Facts.Runner(c) != ""));
            Is("talking about tests is not running them", new[] { "grep -rn pytest .", "pip install pytest", "cat test.log", "git commit -m \"npm test\"", "echo vitest", "ls tests" }.All(c => Facts.Runner(c) == ""));
            Is("vitest is read", run("npx vitest run 2>&1 | tail", " Test Files  2 passed (2)\n      Tests  9 passed (9)", 0).Say == "9 passed");
            Is("pytest failure is read through a pipe", run("pytest | tail -1", "3 failed, 5 passed in 1.2s", 0).Bad && run("pytest | tail -1", "3 failed, 5 passed in 1.2s", 0).Say == "3 failed, 5 passed");
            Is("node, jest and unittest are read", run("node --test | tail", "\u2139 fail 0\n\u2139 pass 1766\n\u2139 tests 1766", 0).Say == "1766 passed" && run("npx jest", "Tests:       1 failed, 5 passed, 6 total", 1).Say == "1 failed, 5 passed" && run("python -m unittest", "Ran 49 tests in 9s\n\nFAILED (failures=2)", 1).Say == "2 failed, 47 passed" && run("python -m unittest", "Ran 49 tests in 9s\n\nOK", 0).Ok);
            Is("a hidden result is not called a pass", !run("npm test > log.txt 2>&1; echo \"exit $?\"", "exit 1", 0).Ok && !run("pytest | tail -1", "", 0).Ok);
            Is("the exit code counts when the test ran last", run("cd x && go test ./...", "FAIL", 1).Bad && run("cd x && go test ./...", "ok pkg", 0).Ok);
            Tracker w3 = new Tracker(); Sess fx = w3.Rows(Rows("[{\"id\":\"f\",\"status\":\"working\",\"source\":\"whatsapp\"}]"))[0];
            w3.Events(fx, Ev("[" + done("mcp__hermes__patch", "\"args\":{\"path\":\"C:/w/a.cs\"},\"result\":\"{\\\"files_modified\\\":[\\\"C:\\\\\\\\w\\\\\\\\a.cs\\\"]}\"") + "," + done("write_file", "\"args\":{\"path\":\"/c/w/A.cs\"},\"result\":\"{}\"") + "," + done("write_file", "\"is_error\":true,\"args\":{\"path\":\"c:/w/b.cs\"},\"result\":\"{}\"") + "]", ""));
            Is("each edited file counts once, a failed edit not at all", fx.Did.Files.Single() == "C:\\w\\a.cs" && fx.Did.Say(fx.Steps).Any(x => x[1] == "No tests run" && x[0] == "!"));
            w3.Events(fx, Ev("[" + shell("pytest a", "1 failed", 1) + "," + shell("pytest a", "4 passed", 0) + "]", "")); Is("a rerun replaces the failed run", fx.Did.Tests.Single().Say == "4 passed");
            w3.Events(fx, Ev("[" + shell("pytest b", "1 failed", 1) + "," + shell("pytest a", "4 passed", 0) + "]", "")); Is("another failure stays visible", fx.Did.Say(fx.Steps).Any(x => x[0] == "!" && x[1].Contains("1 other run failed")));
            w3.Events(fx, Ev("[{\"type\":\"message.start\",\"payload\":{}}]", "")); Is("a new turn starts with clean facts", fx.Did.Files.Count + fx.Did.Tests.Count == 0 && fx.From == "WA");

            { Tracker need_nw = new Tracker(); foreach (string id in new[] { "a", "b", "c", "d" }) need_nw.All[id] = new Sess { Id = id, Cwd = "C:\\w\\" + id, Status = id == "c" ? "waiting" : id == "d" ? "idle" : "working" }; Sess need_na = need_nw.All["a"], need_nb = need_nw.All["b"], need_nd = need_nw.All["d"]; need_nd.Unseen = true; need_nd.Outcome = "failed"; need_na.Did.Files.Add("C:\\x\\Pet.cs"); need_nb.Did.Files.Add("c:/x/pet.cs"); Is("two sessions that change one file clash, in whatever folder", need_nw.Clash(need_na) == need_nb && Folders.Shared(need_na, need_nb) == "both changed Pet.cs");
              need_nb.Did.Files.Clear(); need_nb.Did.Files.Add("Pet.cs"); Is("the same name in another folder is another file", need_nw.Clash(need_na) == null && Folders.Shared(need_na, need_nb) == ""); need_nb.Cwd = need_na.Cwd; Is("one folder, different files: only the folder is named", need_nw.Clash(need_na) == need_nb && Folders.Shared(need_na, need_nb) == ""); List<Sess> need_need = need_nw.Needs(); Is("questions come first, then failures", need_need.Count == 2 && need_need[0].Id == "c" && need_need[1] == need_nd); need_nd.Unseen = false; Is("a failure that was seen is done with", need_nw.Needs().Count == 1); }
            // Folders.
            Func<string, string, string, Sess> at_ = (id, dir, st) => new Sess { Id = id, Cwd = dir, Status = st }; string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Is("two busy sessions in one folder clash", Folders.Clash(at_("1", "C:\\w\\app", "working"), at_("2", "c:/W/app/", "waiting")));
            Is("an idle one, home and a drive root do not", !Folders.Clash(at_("1", "C:\\w", "working"), at_("2", "C:\\w", "idle")) && !Folders.Clash(at_("1", home, "working"), at_("2", home, "working")) && !Folders.Clash(at_("1", "C:\\", "working"), at_("2", "C:\\", "working")) && !Folders.Clash(at_("1", "", "working"), at_("2", "", "working")));
            Sess ra = at_("1", "C:\\w\\api", "working"), rb = at_("2", "C:\\w\\web", "working"); ra.Repo = rb.Repo = "C:\\w"; Is("one repository counts as one folder", Folders.Clash(ra, rb));
            Is("folder names", Folders.Short("C:\\w\\aip-v4\\") == "aip-v4" && Folders.Short("") == "unknown" && Folders.Short("C:\\") == "C:\\" && He.Width(Folders.Tail("C:\\" + new string('x', 200) + "\\end", He.Small, 120), He.Small) <= 120 && Folders.Tail("C:\\" + new string('x', 200) + "\\end", He.Small, 120).EndsWith("\\end"));

            // A session started here, and the queue.
            Tracker w4 = new Tracker(); int fin4 = 0; w4.Finished = s => fin4++; w4.Await("n", "C:\\w", "Fix it\nplease"); List<Sess> r4 = w4.Rows(Rows("[]"));
            Is("a new session survives a list that is older than it", w4.All.ContainsKey("n") && Tracker.Name(w4.All["n"]) == "Fix it");
            r4 = w4.Rows(Rows("[{\"id\":\"n\",\"status\":\"idle\"}]")); w4.EndOfPoll(r4); Is("not begun is not finished", r4.Count == 1 && fin4 == 0);
            r4 = w4.Rows(Rows("[{\"id\":\"n\",\"status\":\"idle\"}]")); w4.Events(r4[0], Ev("[{\"type\":\"message.complete\",\"payload\":{\"text\":\"ok\",\"outcome\":\"completed\"}}]", "")); w4.EndOfPoll(r4); w4.EndOfPoll(w4.Rows(Rows("[{\"id\":\"n\",\"status\":\"idle\"}]")));
            Is("a turn quicker than the poll still counts, once", fin4 == 1);
            Func<Queue> make = () => { Queue x = new Queue(""); x.Launch = c => { c.Sid = "s" + c.Text; return Task.FromResult(""); }; return x; }; Func<string, string, Sess> end = (id, how) => new Sess { Id = id, Outcome = how };
            Queue qu = make(); string halted = ""; qu.Halted = x => halted = x; foreach (string x in new[] { "1", "2", "3" }) qu.Add(x, "C:\\w", x);
            Is("one task at a time", qu.Now.Text == "1" && qu.Waiting.Count == 2); qu.Ended(end("other", "failed")); qu.Ended(end("s1", "completed")); Is("the next follows a clean finish only", qu.Now.Text == "2" && qu.Waiting.Count == 1);
            qu.Ended(end("s2", "failed")); Is("a failure stops the line", qu.Paused && qu.Now == null && qu.Waiting.Count == 1 && halted.Contains("failed")); qu.Resume(); Is("and a person can go on", qu.Now.Text == "3");
            foreach (string how in new[] { "interrupted", "", "unknown" }) { qu = make(); qu.Add("1", "", "1"); qu.Add("2", "", "2"); qu.Ended(end("s1", how)); if (!qu.Paused) halted = "BAD"; } Is("stopped or unclear also stops it", halted != "BAD");
            qu = make(); qu.Gate = () => Task.FromResult("Plan is at 93%"); qu.Add("1", "", "1"); Is("a low quota keeps the task waiting", qu.Paused && qu.Now == null && qu.Waiting.Count == 1 && qu.Why.Contains("93%"));
            qu = make(); qu.Paused = true; string full = ""; for (int i = 0; i < 11; i++) full = qu.Add("t" + i, "", "t" + i); Is("the queue has a limit", qu.Waiting.Count == Queue.Max && full != ""); qu.Add("t1", "", "t1"); Is("the same task is not queued twice", qu.Waiting.Count == Queue.Max);
            qu = make(); qu.Launch = c => Task.FromResult("Not confirmed"); qu.Add("1", "", "id1"); Is("a start that failed keeps its id for the retry", qu.Paused && qu.Waiting.Single().Id == "id1");
            string qf = System.IO.Path.GetTempFileName(); System.IO.File.Delete(qf); qu = new Queue(qf) { Paused = true }; qu.Add("later", "C:\\w", "k"); Queue again = new Queue(qf); Is("after a restart the queue waits for a person", again.Paused && again.Waiting.Single().Text == "later" && again.Now == null); System.IO.File.Delete(qf);

            // One question to Hermes.
            Func<string, object> pl = j2 => J.Obj(j2); Reply rp = new Reply(); rp.Feed("message.delta", pl("{\"segment\":0,\"text\":\"Let me \"}")); rp.Feed("message.delta", pl("{\"segment\":0,\"text\":\"look.\"}")); bool first = rp.Text == "Let me look.";
            rp.Feed("tool.start", pl("{\"name\":\"mcp__hermes__web_search\"}")); rp.Feed("message.delta", pl("{\"segment\":1,\"text\":\"Rain\"}")); Is("words before a search give way to the answer", first && rp.Text == "Rain" && rp.Doing == "Searching the web" && !rp.Done);
            rp.Feed("message.complete", pl("{\"text\":\"Rain, 27 degrees.\",\"outcome\":\"completed\"}")); Is("the final text wins", rp.Done && rp.Text == "Rain, 27 degrees." && rp.Outcome == "completed" && !rp.Asks);
            rp.Feed("approval.request", pl("{}")); Is("a request for approval is noticed", rp.Asks);

            // Away and calls.
            DateTime t0 = new DateTime(2026, 1, 1, 9, 0, 0); Away aw = new Away(DateTime.MinValue); bool early = aw.Tick(t0, 5) != DateTime.MinValue || aw.Tick(t0.AddMinutes(20), 1200) != DateTime.MinValue; // 20 minutes of idling, seen by one late tick
            aw.Tick(t0.AddMinutes(31), 1860); Is("back after half an hour, said once", !early && aw.Tick(t0.AddMinutes(32), 1) == t0 && aw.Tick(t0.AddMinutes(32.1), 1) == DateTime.MinValue);
            Is("a night asleep or switched off counts", new Away(t0).Tick(t0.AddHours(9), 0) == t0 && new Away(t0).Tick(t0.AddMinutes(5), 0) == DateTime.MinValue);
            Is("call apps are known, the recorder is not", Presence.App("MSTeams_8wekyb3d8bbwe") == "teams" && Presence.App("C:#Program Files#Google#Chrome#Application#chrome.exe") == "chrome" && Presence.App("C:#Py#pythonw.exe") == "" && Presence.App("C:#search#notes.exe") == "");

            // Network.
            Func<bool, bool, bool, Check> ck = (up, dns, ai) => new Check { Router = 2, Ping = up ? 20 : -1, Reached = up, Dns = dns, Ai = ai }; DateTime n0 = DateTime.Now; Net nw = new Net("");
            nw.Note(ck(true, true, true), n0); nw.Note(new Check { Router = 2, Ping = -1, Tcp = 30, Reached = true }, n0.AddSeconds(20)); Is("one lost ping is no alarm", nw.Bad == "" && nw.Samples.Count(x => x < 0) == 1);
            nw.Note(ck(false, false, false), n0.AddSeconds(40)); Is("one bad check is no alarm", nw.Bad == ""); nw.Note(ck(false, false, false), n0.AddSeconds(45)); Is("two are, from the first one on", nw.Bad == "internet" && nw.Outages.Single().From == n0.AddSeconds(40));
            nw.Note(ck(true, true, true), n0.AddSeconds(65)); Is("back again, with its length", nw.Bad == "" && (nw.Outages[0].To - nw.Outages[0].From).TotalSeconds == 25);
            for (int i = 0; i < 2; i++) nw.Note(ck(true, true, false), n0.AddSeconds(70 + i)); Is("a dead AI server is not a dead internet", nw.Bad == "ai" && nw.Word == "AI DOWN" && !nw.Line.Contains("the internet does not"));
            for (int i = 0; i < 2; i++) nw.Note(new Check { Link = false, Dns = false, Ai = false }, n0.AddSeconds(80 + i)); Is("Wi-Fi off reads as no network", nw.Bad == "link");
            nw.Note(ck(false, false, false), n0.AddHours(8)); Is("sleep is not an outage", nw.Bad == "" && nw.Outages.All(o => (o.To - o.From).TotalMinutes < 5));
            nw = new Net(""); for (int i = 0; i < 20; i++) nw.Note(new Check { Ping = -1, Tcp = 40, Reached = true }, n0.AddSeconds(i * 20)); Is("blocked pings are not packet loss", nw.Loss == 0 && nw.Ms == 40 && !nw.Slow && nw.Bad == "");

            // Looking back, with made-up notes.
            Is("questions about the past", new[] { "kapan gw bahas redis?", "kapan terakhir kita ngomongin soal redis ya?", "cari di catatan redis", "when did I last talk about redis?", "search my notes for redis" }.All(x => { Recall.Ask k = Recall.Read(x); return k != null && k.Terms.Single() == "redis"; }));
            Is("other questions still go to the model", new[] { "kapan indonesia merdeka?", "cari resep nasi goreng", "when did rome fall?", "apa itu redis" }.All(x => Recall.Read(x) == null));
            string box = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vizor-test-" + Guid.NewGuid().ToString("N")); System.IO.Directory.CreateDirectory(box + "\\logs"); System.IO.Directory.CreateDirectory(box + "\\data\\digest");
            Func<string, string, string, string> note = (hm, kind, text) => "{\"captured_start\":\"2026-02-03T" + hm + ":00\",\"captured_end\":\"2026-02-03T" + hm + ":50\",\"activity_type\":\"" + kind + "\",\"summary\":\"" + text + "\"}";
            System.IO.File.WriteAllText(box + "\\logs\\recap_2026-02-03.json", "[" + string.Join(",", new[] { note("09:00", "coding", "Fixed the redis timeout."), note("09:05", "coding", "More redis work."), note("11:00", "meeting", "Redis SECRETONE plan."), note("13:00", "meeting", "Gaji dan redis SECRETTWO."), note("15:00", "coding", "Predisposed to nothing.") }) + "]");
            System.IO.File.WriteAllText(box + "\\data\\digest\\2026-02-03.json", "{\"meetings\":[{\"title\":\"Redis SECRETTHREE\",\"start\":\"10:55\",\"end\":\"11:20\",\"private\":true,\"points\":[\"redis\"]}]}");
            string say = Recall.Search(box, Recall.Read("when did I discuss redis")), none = Recall.Search(box, Recall.Read("kapan gw bahas kafka")); System.IO.Directory.Delete(box, true);
            Is("records are cut at the right braces", Recall.Records("[{\"a\":\"}\\\"{\",\"b\":{\"c\":1}}, {\"d\":2}]").SequenceEqual(new[] { "{\"a\":\"}\\\"{\",\"b\":{\"c\":1}}", "{\"d\":2}" }));
            Is("nearby minutes are one moment", say.Contains("09:00-09:05") && say.Contains("February 3") && !say.Contains("15:00")); Is("private meetings never show", !say.Contains("SECRET") && say.Contains("private notes were left out")); Is("nothing found is said plainly", none.StartsWith("Tidak ada catatan"));

            // The recorder's files, as the widget reads them.
            Iris ir = new Iris(); int news = 0; ir.NewMom = m => news++; double at = Tracker.Unix(DateTime.UtcNow);
            Func<string, object> live = s => J.Obj("{\"pid\":1,\"state\":\"" + s + "\",\"updated\":" + at.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"started\":1,\"waiting\":2,\"mic\":3,\"mics\":[{\"id\":3,\"name\":\"Mic\"}]}");
            object day = J.Obj("{\"day\":\"d\",\"activities\":[{\"start\":\"09:00\",\"text\":\"a\"},{\"start\":\"10:00\",\"text\":\"b\"}],\"meetings\":[{\"id\":\"1\",\"title\":\"M\",\"points\":[\"p\"],\"actions\":[{\"task\":\"t\",\"owner\":\"Fern\",\"due\":\"\"}]}],\"failed\":[{}],\"errors\":[]}");
            ir.Apply(live("recording"), day, null, true);
            Is("recording, two queued, chosen mic", ir.State == "recording" && ir.Waiting == 2 && ir.Devices["mic"].Count == 2 && ir.Devices["mic"][1].On && !ir.Devices["mic"][0].On);
            Is("today is newest first", ir.Today[0].Text == "b" && ir.Moms[0].Actions[0] == "t, Fern");
            Is("a MoM already there is not news", news == 0);
            ir.Apply(live("recording"), J.Obj("{\"day\":\"d\",\"meetings\":[{\"id\":\"1\"},{\"id\":\"2\"}]}"), null, true); Is("a new MoM is news once", news == 1);
            ir.Apply(live("recording"), day, null, false); Is("a dead recorder is reported", ir.State == "off" && ir.Problem != "" && ir.Alarm);
            ir.Apply(live("recording"), day, null, true); ir.Apply(live("stopped"), day, null, false); Is("a normal stop is not an alarm", ir.State == "off" && ir.Problem == "");
            ir.Build(J.Obj("{\"jobs\":[{\"name\":\"x\",\"enabled\":true,\"last_status\":\"error\",\"last_error\":\"boom\"},{\"name\":\"y\",\"enabled\":false,\"last_status\":\"error\"}]}"), null);
            Is("a failed cron job is an alarm, a paused one is not", ir.Jobs[0].Name == "x" && ir.Jobs[0].State == "fail" && ir.Jobs.Single(z => z.Name == "y").State == "idle");
            List<Window> go = Quota.Parse("opencode-go", "note\n{\"windows\":[{\"label\":\"Rolling window\",\"used_percent\":0.0,\"resets_at\":\"2026-12-23T18:34:06+00:00\"},{\"label\":\"Monthly\",\"used_percent\":26.0,\"resets_at\":null}]}");
            Is("percent used is read", go.Count == 2 && go[0].Label == "5 hours" && go[0].Reset.ToUniversalTime().Hour == 18 && go[1].Label == "Month" && go[1].Used == 0.26 && go[1].Reset == DateTime.MinValue);
            List<Window> gem = Quota.Parse("agy", "{\"command\":{\"data\":{\"groups\":[{\"name\":\"Gemini Models\",\"buckets\":[{\"name\":\"Weekly Limit Remaining\",\"remaining_fraction\":0.75},{\"name\":\"Five Hour Limit Remaining\",\"remaining_fraction\":1}]},{\"name\":\"Claude and GPT models\",\"buckets\":[{\"name\":\"x\",\"remaining_fraction\":0}]}]}}}");
            Is("fraction remaining becomes share used", gem.Count == 2 && gem[0].Label == "5 hours" && gem[0].Used == 0 && gem[1].Label == "Week" && gem[1].Used == 0.25);
            Is("an error text is no report", Quota.Parse("anthropic", "No account usage available").Count == 0);
            Is("process names never show arguments", Iris.Command("cd C:/x && KEY=abc node local/backend.cjs --token s3cret") == "node backend.cjs" && Iris.Command("curl --header=secret") == "curl");
        }
    }
}
