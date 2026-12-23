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
