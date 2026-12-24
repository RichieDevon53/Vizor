using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace Vizor.Deck
{
    static class Tests
    {
        static List<object> Rows(string json) { return J.List(J.Get(J.Obj("{\"s\":" + json + "}"), "s")); }
        static object Ev(string events, string more) { return J.Obj("{\"replay_epoch\":\"e\",\"last_sequence\":5,\"snapshot_required\":false,\"events\":" + events + more + "}"); }

        public static void Run(Action<bool, string> check)
        {
            Action<string, bool> Is = (name, ok) => check(ok, name);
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
            for (int y = HeliosList.Top + 2; y < HeliosList.Top + 326; y += 3)
            {
                string hit = null; for (int k = 0; k < 40; k++) { f.Step(five, new PointF(100, y), true, 0.016); if (hit != null && f.Focus != hit) steady = false; if (k > 0) hit = f.Focus; }
                if (five.Sum(s => f.Bounds(s.Id, 348).Height) != 5 * HeliosList.Base + HeliosList.Budget) steady = false;
            }
            Is("fisheye never flickers and keeps its height", steady);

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
