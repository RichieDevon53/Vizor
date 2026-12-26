using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading;

namespace Vizor.Deck
{
    // Invented data, no network: `Vizor.exe --deck out.png [theme]`
    static class Demo
    {
        public static void Shot(string file, string theme)
        {
            He.Use(theme); PixelForm.Motion = false; PixelForm.Hidden = false;
            Gateway gw = new Gateway(); gw.State = "online"; double now = Tracker.Unix(DateTime.UtcNow);
            Action<string, string, string, string, bool, int> add = (id, title, st, act, unseen, ago) =>
                gw.T.All[id] = new Sess { Id = id, Title = title, Status = st, Activity = act, Unseen = unseen, LastActive = now - ago, Since = DateTime.Now.AddSeconds(-ago), Cwd = "C:\\work\\garden", LastReply = "Done. 14 tests pass and the build is clean. One note in the README is worth reading before the merge." };
            add("a1", "Garden planner API", "waiting", "", false, 42); add("b2", "Fix the photo sorter", "working", "$ npm run test", false, 190); add("c3", "Club newsletter", "idle", "", true, 20); add("d4", "Compare bike lights", "idle", "", false, 7300);
            gw.T.All["a1"].Source = "local"; gw.T.All["b2"].Source = "tui"; gw.T.All["b2"].Cwd = "C:\\Users\\Fern\\projects\\photos\\tools\\photo-sorter"; gw.T.All["c3"].Source = "whatsapp"; gw.T.All["c3"].Cwd = ""; gw.T.All["d4"].Source = "cron"; add("e5", "Seed list import", "working", "editing seeds.csv", false, 75); gw.T.All["e5"].Source = "local";
            string[] plan = { "Reproduce the wrong order", "Find where dates are read", "Fix the time zone", "Run the tests", "Update the notes" };
            gw.T.All["b2"].Steps = plan.Select((p, i) => new Step { Text = p, Done = i < 3, Now = i == 3 }).ToList(); gw.T.All["c3"].Steps = plan.Select(p => new Step { Text = p, Done = true }).ToList(); gw.T.All["c3"].Took = 760;
            Prompt ap = new Prompt { Id = "1", Sid = "a1", Kind = "approval", Title = "Garden planner API", Text = "git push --force origin feature/seed-list", Why = "force push rewrites remote history" }; ap.Choices.AddRange(new[] { "once", "deny" }); gw.T.All["a1"].Prompts.Add(ap);
            Net net = new Net(""); Queue line = new Queue("") { Paused = true }; line.Waiting.Add(new Chore { Text = "x" }); line.Waiting.Add(new Chore { Text = "y" }); DateTime tick = DateTime.Now.AddSeconds(-1200);
            for (int i = 0; i < 58; i++) { bool cut = i > 30 && i < 35; net.Note(new Check { Router = 3, Ping = cut || i == 12 ? -1 : 18 + i * 37 % 23, Tcp = cut ? -1 : 20, Reached = !cut, Dns = !cut, Ai = !cut, AiMs = 140 }, tick = tick.AddSeconds(20)); }
            Net cutoff = new Net(""); for (int i = 0; i < 12; i++) cutoff.Note(new Check { Router = 3, Ping = i > 8 ? -1 : 20, Reached = i <= 8, Dns = i <= 8, Ai = i <= 8, AiMs = -1 }, tick = tick.AddSeconds(20));
            int seed = 3; foreach (Sess s in gw.T.All.Values) for (int i = 0; i < 8; i++) s.Pulse[i] = (seed = seed * 37 % 101) % 50;

            Pace pace = gw.T.Pace; for (int i = 1; i <= 40; i++) { pace.Turns.Add(i * 40); pace.Ratios.Add(0.4 + i * 0.03); } gw.T.All["b2"].Marks.Add(new[] { 150.0, 3, 5 });
            Iris ir = new Iris { Root = "demo" }; ir.Tasks.All.Add(new Todo { Meeting = "a", Title = "Garden club", Day = "2026-12-22", Text = "Measure the tomato beds and send the numbers to the group, Friday" }); ir.Tasks.All.Add(new Todo { Meeting = "p", Title = "x", Day = DateTime.Now.ToString("yyyy-MM-dd"), Text = "x", Private = true }); ir.Tasks.All.Add(new Todo { Meeting = "a", Title = "Garden club", Day = "2026-12-22", Text = "Bring the seed list", Done = DateTime.Now.ToString("yyyy-MM-dd") }); ir.Demo = true; ir.State = "recording"; ir.Since = DateTime.Now.AddSeconds(-2530); ir.Waiting = 2; ir.Failed = 9; ir.Last = "14:20"; ir.Cost = 4.18; ir.Spend = 61.4; ir.Budget = 100; ir.SpendReset = DateTime.Now.AddDays(8);
            string[] did = { "Repotted the basil and labelled the seed trays", "Compared three bike lights for the night ride", "Drafted the club newsletter", "Fixed the squeaky gate in the 3D garden model", "Sorted the photo archive by year", "Planned the route for the spring picnic", "Tuned the telescope mount", "Read two chapters on bread baking" };
            for (int i = 0; i < did.Length; i++) ir.Today.Add(new Bullet { Start = (16 - i).ToString("00") + ":10", Text = did[i] });
            ir.Moms.Add(new Meeting { Id = "2", Title = "Garden club", Start = "15:02", End = "15:22", Missing = 2, Points = { "The tomato beds move to the sunny side first.", "The new hose reaches both greenhouses, so one tap is enough." }, Decisions = { "Buy seeds together, not one by one." }, Actions = { "Measure the beds, Fern", "Bring the seed list, Basil, Friday" } });
            ir.Moms.Add(new Meeting { Id = "1", Title = "x", Start = "11:00", End = "11:20", Private = true }); ir.Moms.Add(new Meeting { Id = "0", Title = "Book circle", Start = "10:08", End = "10:12", Points = { "Next pick is a mystery, three chapters a week." } });
            ir.Build(J.Obj("{\"jobs\":[{\"name\":\"Morning tasks\",\"enabled\":true,\"last_status\":\"error\",\"last_error\":\"HTTP 429 rate limit\",\"next_run_at\":\"2026-12-24T09:00:00+07:00\"},{\"name\":\"Weekly digest\",\"enabled\":false}]}"), null);

            List<PixelForm> forms = new List<PixelForm>();
            Quota quota = new Quota(J.Obj("{\"OpenCode Go\":\"opencode-go\",\"Gemini\":\"agy\",\"Claude\":\"anthropic\"}")); double[] used = { 0.02, 0.31, 0.26, 0, 0.23, 0.94, 0.12 }; int u = 0;
            foreach (Plan p in quota.Plans) { p.Windows.Clear(); foreach (string w in p.Source == "opencode-go" ? new[] { "5 hours", "Week", "Month" } : new[] { "5 hours", "Week" }) p.Windows.Add(new Window { Label = w, Used = used[u++], Reset = DateTime.Now.AddHours(w == "5 hours" ? 1 : w == "Week" ? 60 : 400) }); }
            quota.Plans[2].Windows[0].Used = 0.62; quota.Plans[2].Windows[0].Out = DateTime.Now.AddMinutes(40);
            for (int i = 0; i < Hud.Tabs.Length; i++) { Hud h = new Hud(gw, ir) { Tab = i, Quota = quota, Net = net, Line = line }; h.Build(); if (i == 0) h.Settle(210, 210, true); forms.Add(h); }
            Hud busy = new Hud(gw, ir) { Quota = quota, Calm = true, Held = 2 }; busy.Build(); busy.Settle(210, 250, true); forms.Add(busy);
            Hud end = new Hud(gw, ir) { Tab = 3, Net = net }; end.Build(); end.ScrollTo(9999); forms.Add(end);
            Iris off = new Iris { Root = "demo", Demo = true, Last = "14:20" }; off.Errors.Add("gateway answered 403"); off.Build(null, null); Hud quiet = new Hud(new Gateway(), off) { Tab = 3, Net = cutoff }; quiet.Build(); forms.Add(quiet);
            Card a = new Card(ap, null, false); forms.Add(a); forms.Add(new Card(null, new Sess { Head = "MOM READY", Title = "Garden club", LastReply = string.Join("\n", ir.Moms[0].Points.ToArray()) }, false));
            Sess stuck = new Sess { Id = "q", Title = "Trail map import", Status = "working", Activity = "$ convert track 23 of 40", HeardAt = DateTime.Now.AddMinutes(-7), Cwd = "C:\\work\\trails", LastReply = "Half of the tracks are in. The rest needs a different parser." };
            forms.Add(new Card(null, stuck, true, true)); Sess fin = gw.T.All["c3"]; fin.Seen = true; fin.Steps[4].Done = false; fin.Did.Files.AddRange(new[] { "C:\\w\\a.css", "C:\\w\\letter.md", "C:\\w\\index.html", "C:\\w\\build.py" }); fin.Did.Tests.Add(new Facts.Run { Bad = true, Say = "2 failed, 31 passed" }); forms.Add(new Card(null, fin, false)); forms.Add(new Card(null, new Sess { Id = "z", Title = "Quick question", Cwd = "C:\\work\\garden", LastReply = "Water them in the morning.", Seen = true }, false));
            forms.Add(new Card(null, new Sess { Id = "back", Head = "WHERE YOU LEFT OFF", Title = "Away for 2h", LastReply = "Waiting for you: Garden planner API\nDone: Club newsletter\nLast work seen: 14:20, Repotted the basil and labelled the seed trays" }, true));
            forms.Add(new Compose(new Sess { Title = "New task", Cwd = "C:\\work\\garden", Draft = "x" }, true)); forms.Add(new Compose(gw.T.All["b2"]) { }); Gateway other = new Gateway { State = "online" }; stuck.LastActive = now; other.T.All["q"] = stuck; Hud hush = new Hud(other, ir) { Quota = quota }; hush.Build(); hush.Settle(0, 0, false); forms.Add(hush);
            Hud none = new Hud(new Gateway { State = "online" }, ir) { Quota = quota }; none.Time.Start("focus", 25, DateTime.Now.AddMinutes(-9)); none.Held = 2; none.Build(); forms.Add(none);
            Quota dry = new Quota(J.Obj("{\"Claude\":\"anthropic\"}")); dry.Plans[0].Windows.Clear(); dry.Plans[0].Windows.Add(new Window { Label = "5 hours", Used = 1, Reset = DateTime.Now.AddHours(2) }); Hud empty = new Hud(other, new Iris()) { Tab = 4, Quota = dry }; empty.Build(); forms.Add(empty);
            Net noai = new Net(""); for (int i = 0; i < 12; i++) noai.Note(new Check { Router = 3, Ping = 20, Reached = true, Dns = true, Ai = i < 5, AiMs = 90 }, tick = tick.AddSeconds(20)); Hud down = new Hud(other, new Iris()) { Tab = 3, Net = noai }; down.Build(); forms.Add(down); Hud gone = new Hud(new Gateway { State = "offline" }, ir); gone.Build(); forms.Add(gone);
            forms.Add(new Card(null, new Sess { Id = "queue", Head = "QUEUE DONE", Title = "Everything in the queue is finished", Art = "done", Hint = "4 of 4 tasks finished", LastReply = "Each task has its own session in the list." }, true)); forms.Add(new Card(null, new Sess { Id = "focus", Head = "FOCUS OVER", Title = "Time for a break", LastReply = "25 minutes of focus. 3 session turns finished.", Offer = "5 MIN IN THE LOUNGE" }, true));
            Hud low = new Hud(other, ir) { Tab = 4, Quota = quota }; low.Build(); low.ScrollTo(9999); forms.Add(low);
            Hud small = new Hud(gw, ir) { Collapsed = true }; small.Build(); forms.Add(small); Thread.Sleep(650); foreach (Card k in forms.OfType<Card>()) k.Build();
            using (Bitmap b = new Bitmap(5 * (Hud.Wide + 14) + 14, 3000)) using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.FromArgb(120, 126, 134)); int x = 14, y = 14, row = 0;
                foreach (PixelForm f in forms)
                {
                    if (x + f.W > b.Width) { x = 14; y += row + 14; row = 0; }
                    System.Drawing.Drawing2D.GraphicsState st = g.Save(); g.TranslateTransform(x, y); g.SetClip(new Rectangle(0, 0, f.W, f.H)); Px.Prep(g); f.Draw(g); g.Restore(st); x += f.W + 14; row = Math.Max(row, f.H);
                }
                b.Save(file, ImageFormat.Png);
            }
        }
    }
}
