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
            Prompt ap = new Prompt { Id = "1", Sid = "a1", Kind = "approval", Title = "Garden planner API", Text = "git push --force origin feature/seed-list", Why = "force push rewrites remote history" }; ap.Choices.AddRange(new[] { "once", "deny" }); gw.T.All["a1"].Prompts.Add(ap);
            int seed = 3; foreach (Sess s in gw.T.All.Values) for (int i = 0; i < 8; i++) s.Pulse[i] = (seed = seed * 37 % 101) % 50;

            Iris ir = new Iris { Root = "demo" }; ir.Demo = true; ir.State = "recording"; ir.Since = DateTime.Now.AddSeconds(-2530); ir.Waiting = 2; ir.Failed = 9; ir.Last = "14:20"; ir.Cost = 4.18; ir.Spend = 61.4; ir.Budget = 100; ir.SpendReset = DateTime.Now.AddDays(8);
            string[] did = { "Repotted the basil and labelled the seed trays", "Compared three bike lights for the night ride", "Drafted the club newsletter", "Fixed the squeaky gate in the 3D garden model", "Sorted the photo archive by year", "Planned the route for the spring picnic", "Tuned the telescope mount", "Read two chapters on bread baking" };
            for (int i = 0; i < did.Length; i++) ir.Today.Add(new Bullet { Start = (16 - i).ToString("00") + ":10", Text = did[i] });
            ir.Moms.Add(new Meeting { Id = "2", Title = "Garden club", Start = "15:02", End = "15:22", Missing = 2, Points = { "The tomato beds move to the sunny side first.", "The new hose reaches both greenhouses, so one tap is enough." }, Decisions = { "Buy seeds together, not one by one." }, Actions = { "Measure the beds, Fern", "Bring the seed list, Basil, Friday" } });
            ir.Moms.Add(new Meeting { Id = "1", Title = "x", Start = "11:00", End = "11:20", Private = true }); ir.Moms.Add(new Meeting { Id = "0", Title = "Book circle", Start = "10:08", End = "10:12", Points = { "Next pick is a mystery, three chapters a week." } });
            ir.Build(J.Obj("{\"jobs\":[{\"name\":\"Morning tasks\",\"enabled\":true,\"last_status\":\"error\",\"last_error\":\"HTTP 429 rate limit\",\"next_run_at\":\"2026-12-24T09:00:00+07:00\"},{\"name\":\"Weekly digest\",\"enabled\":false}]}"), null);

            List<PixelForm> forms = new List<PixelForm>();
            Quota quota = new Quota(J.Obj("{\"OpenCode Go\":\"opencode-go\",\"Gemini\":\"agy\",\"Claude\":\"anthropic\"}")); double[] used = { 0.02, 0.31, 0.26, 0, 0.23, 0.94, 0.12 }; int u = 0;
            foreach (Plan p in quota.Plans) { p.Windows.Clear(); foreach (string w in p.Source == "opencode-go" ? new[] { "5 hours", "Week", "Month" } : new[] { "5 hours", "Week" }) p.Windows.Add(new Window { Label = w, Used = used[u++], Reset = DateTime.Now.AddHours(w == "5 hours" ? 1 : w == "Week" ? 60 : 400) }); }
            for (int i = 0; i < Hud.Tabs.Length; i++) { Hud h = new Hud(gw, ir) { Tab = i, Quota = quota }; h.Build(); if (i == 0) h.Settle(210, 210, true); forms.Add(h); }
            Hud end = new Hud(gw, ir) { Tab = 3 }; end.Build(); end.ScrollTo(9999); forms.Add(end);
            Iris off = new Iris { Root = "demo", Demo = true, Last = "14:20" }; off.Errors.Add("gateway answered 403"); off.Build(null, null); Hud quiet = new Hud(gw, off) { Tab = 1 }; quiet.Build(); forms.Add(quiet);
            Card a = new Card(ap, null, false); forms.Add(a); forms.Add(new Card(null, new Sess { Head = "MOM READY", Title = "Garden club", LastReply = string.Join("\n", ir.Moms[0].Points.ToArray()) }, false));
            Hud small = new Hud(gw, ir) { Collapsed = true }; small.Build(); forms.Add(small); Thread.Sleep(650); a.Build();
            using (Bitmap b = new Bitmap(4 * 362 + 14, 1160)) using (Graphics g = Graphics.FromImage(b))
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
