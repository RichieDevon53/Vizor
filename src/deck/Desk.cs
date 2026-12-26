using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // The desktop half of Vizor: the widget, its cards, and what they remember.
    class Desk
    {
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        static readonly string Conf = Path.Combine(ConfigStore.DataDir, "deck.json");
        readonly Gateway gw = new Gateway(); readonly Iris iris = new Iris(); readonly Hud hud;
        readonly List<Card> cards = new List<Card>(), queue = new List<Card>(), held = new List<Card>();
        IEnumerable<Card> Every { get { return cards.Concat(queue).Concat(held); } }
        readonly HeldInbox inbox; readonly NotificationRules rules = new NotificationRules(); readonly ServiceMonitor services = new ServiceMonitor();
        readonly string inboxFile, rulesFile, servicesFile, configFile;
        DateTime focusSaved = DateTime.MinValue, configSeen = DateTime.MinValue;
        readonly Net net = new Net(Path.Combine(ConfigStore.DataDir, "network.json")); readonly Queue line = new Queue(Path.Combine(ConfigStore.DataDir, "queue.json"));
        static readonly string Alive = Path.Combine(ConfigStore.DataDir, "alive"); readonly Away away; readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer();
        public Action Ask = delegate { }, Settings = delegate { }, NextTheme = delegate { };
        public Func<ContextMenuStrip> NewMenu = () => new ContextMenuStrip();

        bool blind;   // the settings could not be read, so nothing is saved until the next start
        public Desk(string theme, bool motion)
        {
            Dictionary<string, object> c = Disk.Read(Conf, out blind);
            inboxFile = Path.Combine(ConfigStore.DataDir, "held-inbox.json");
            rulesFile = Path.Combine(ConfigStore.DataDir, "notify-rules.json");
            servicesFile = Path.Combine(ConfigStore.DataDir, "services.json");
            configFile = Path.Combine(ConfigStore.DataDir, "config.json");
            inbox = new HeldInbox(inboxFile);
            bool configRead = RefreshModelServer();
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) PixelForm.K = g.DpiX >= 168 ? 2 : 1;
            He.Use(theme); PixelForm.Motion = motion; iris.Root = J.Str(c, "iris"); iris.Python = J.Str(c, "python"); iris.Store = J.Str(c, "data");
            iris.Tasks.Me = J.List(J.Get(c, "me")).Select(x => Convert.ToString(x)).ToList(); iris.Tasks.Load(Path.Combine(ConfigStore.DataDir, "tasks.json")); gw.T.Pace.Load(Path.Combine(ConfigStore.DataDir, "pace.json"));
            if (c.ContainsKey("sound")) Px.Sound = J.Yes(c, "sound"); if (c.ContainsKey("private")) PixelForm.Hidden = J.Yes(c, "private");
            shown = !c.ContainsKey("shown") || J.Yes(c, "shown");
            sources = J.Get(c, "quota"); quota = new Quota(sources); hud = new Hud(gw, iris) { Quota = quota, Net = net, Line = line }; quota.Changed = hud.Build; hud.Collapsed = J.Yes(c, "collapsed"); hud.Tab = Math.Max(0, Math.Min(Hud.Tabs.Length - 1, (int)J.Num(c, "tab")));
            if (c.ContainsKey("x")) { hud.AnchorX = (int)J.Num(c, "x"); hud.AnchorY = (int)J.Num(c, "y"); hud.FromBottom = J.Yes(c, "bottom");
                // The widget was 348 px wide once. On the right half of a screen its right edge stays where it was.
                int before = c.ContainsKey("w") ? (int)J.Num(c, "w") : 348; Rectangle a = Screen.FromPoint(new Point(hud.AnchorX + before * PixelForm.K / 2, hud.AnchorY)).WorkingArea; if (hud.AnchorX + before * PixelForm.K / 2 > a.X + a.Width / 2) hud.AnchorX -= (Hud.Wide - before) * PixelForm.K; }
            rules.Load(rulesFile);
            hud.Inbox = inbox; hud.Rules = rules; hud.LoadRuleProjects(rulesFile);
            hud.OpenHeld = OpenHeld; hud.RulesChanged = SaveRules;
            hud.HeldChanged = delegate { if (inbox.SaveFailed) Log.Write("held inbox: save failed"); hud.Build(); };
            inbox.Changed = delegate { if (hud.IsHandleCreated && hud.InvokeRequired) { try { hud.BeginInvoke(hud.HeldChanged); } catch { } } else hud.HeldChanged(); };
            foreach (ServiceTarget target in ServiceTargetStore.Load(servicesFile)) { string badTarget = services.AddTarget(target); if (badTarget != "") Log.Write("service target: " + badTarget); }
            hud.Services = services;
            hud.ServicesChanged = SaveServices;
            inbox.ExpireStale(DateTime.UtcNow);
            if (configRead) try { configSeen = File.Exists(configFile) ? File.GetLastWriteTimeUtc(configFile) : DateTime.MinValue; } catch { }
            hud.Relayout = Stack; hud.Moved = Save; hud.Picked = Pick; hud.Needs = Needs; hud.Ask = () => Ask(); hud.Settings = () => Settings(); hud.NextTheme = () => NextTheme(); hud.ToggleSound = Mute; hud.Open = OpenFile; hud.PickDevice = Devices; hud.NewTask = NewTask; hud.Lounge = Relax; hud.LineMenu = LineMenu; hud.Time = time; hud.FocusMenu = FocusMenu; time.Load(J.Get(c, "focus")); time.Ended = Over;
            if (c.ContainsKey("pet")) Pet_ = J.Yes(c, "pet"); if (c.ContainsKey("quietCalls")) QuietCalls = J.Yes(c, "quietCalls"); folder = J.Str(c, "folder"); net.Changed = hud.Build;
            line.Launch = k => gw.Begin(k.Text, k.Folder, k.Id, sid => k.Sid = sid); line.Gate = Room; line.Changed = hud.Build; gw.T.Left = line.Left; WireQueueNotices();
            away = new Away(File.Exists(Alive) ? File.GetLastWriteTime(Alive) : DateTime.MinValue); watch.Interval = 2000; watch.Tick += delegate { Watch(); }; watch.Start();

            gw.Changed = delegate { iris.Gate = gw.State; hud.Build(); foreach (Card k in cards.ToList()) if (k.Q != null) k.Build(); };
            gw.T.Opened = p => { string project = ProjectOf(p.Sid); if (p.Kind == "approval") Notify(new Card(p, null, false), project, "approval", "ask", true); else Notify(new Card(p, null, false), project, "question", "ask", p.Urgent); };
            gw.T.Settled = p => { foreach (Card k in Every.Where(x => x.Q == p).ToList()) Remove(k); PromptOver(p); };
            gw.T.Finished = s => { foreach (Card k in Every.Where(x => x.S == s).ToList()) Remove(k); ended[s.Id] = DateTime.Now; bool failed = Tracker.Failed(s); Notify(new Card(null, s, false), s.Cwd, failed ? "failed" : "done", failed ? "fail" : "done", false); if (time.On) { if (failed) time.Failed++; else if (!Tracker.Stopped(s)) time.Done++; Save(); } line.Ended(s); };
            gw.T.Silent = s => { foreach (Card k in Every.Where(x => x.S == s).ToList()) Remove(k); Notify(new Card(null, s, true, true), s.Cwd, "info", "ask", false); };
            gw.T.Heard = s => { foreach (Card k in Every.Where(x => x.S == s && x.Notice).ToList()) Remove(k); };
            iris.Changed = hud.Build;
            iris.NewMom = MomReady;
            hud.Build(); hud.Place(); Log.Write("widget hidden from capture: " + (PixelForm.Hidden && hud.Shield()));
            if (shown) hud.Show();
            life.Gone = Idle; life.Watch(gw); diary.Watch(gw); news.Quiet = () => calm || time.On; news.Changed = () => life.Bring(news.Waiting.Count > 0); news.Changed(); news.Watch(); perch = new Perch(life) { Clicked = () => Relax("PET") }; Sit();
            Voice.Sweep(); gw.Run(); iris.Run(); quota.Run(); net.Run();
        }

        // Queue notices are like any other card: they wait during a call or a focus block unless the user asked for them.
        internal void WireQueueNotices()
        {
            line.Cleared = n => { if (n > 1) Notify(new Card(null, new Sess { Id = "queue", Head = "QUEUE DONE", Title = "Everything in the queue is finished", Art = "done", Hint = n + " of " + n + " tasks finished", LastReply = "Each task has its own session in the list." }, true), "", "done", "done", false); };
            line.Halted = why => { Notify(new Card(null, new Sess { Id = "queue", Head = "QUEUE PAUSED", Title = line.Waiting.Count + (line.Waiting.Count == 1 ? " task" : " tasks") + " waiting", LastReply = "Stopped because " + why + ". Click QUEUE in the widget to go on." }, true), "", "failed", "ask", false); };
        }

        /* ---- calls: everything but approvals waits until the call is over ---- */
        public bool QuietCalls = true; bool calm; DateTime freeAt = DateTime.MinValue, looked = DateTime.MinValue, touched = DateTime.MinValue; readonly Dictionary<string, DateTime> ended = new Dictionary<string, DateTime>();
        public void HushCalls() { QuietCalls = !QuietCalls; looked = DateTime.MinValue; freeAt = DateTime.MinValue; Watch(); Save(); }
        bool Wait { get { return calm || time.On; } }
        void Px_(string blip) { if (!Wait) Px.Blip(blip); }

        /* ---- focus: the same silence, for as long as the user asked for ---- */
        readonly Focus time = new Focus();
        GoalPrompt goalPrompt; QueueEditBox queueEdit; string lastRemovedName = "";
        void FocusMenu()
        {
            ContextMenuStrip m = BuildFocusMenu();
            SetForegroundWindow(hud.Handle); m.Show(Cursor.Position);
        }
        internal ContextMenuStrip BuildFocusMenu()
        {
            ContextMenuStrip m = NewMenu();
            Action<string, int> go = (what, min) => m.Items.Add((what == "focus" ? "Focus for " : "Break for ") + min + " minutes", null, delegate { if (what == "focus") AskFocusGoal(min); else StartBreak(min); });
            if (time.State != "")
            {
                m.Items.Add("10 more minutes", null, delegate { time.More(10); if (hud != null) hud.Build(); Save(); });
                m.Items.Add(time.On ? "End focus now" : "End the break", null, delegate { time.Stop(); });
                m.Items.Add(new ToolStripMenuItem("Goal: " + ((time.Goal ?? "").Trim() == "" ? "none" : time.Goal.Trim())) { Enabled = false });
                m.Items.Add(new ToolStripSeparator());
            }
            foreach (int n in new[] { 25, 50, 90 }) go("focus", n); m.Items.Add(new ToolStripSeparator()); foreach (int n in new[] { 5, 15 }) go("break", n);
            m.Items.Add(new ToolStripSeparator()); m.Items.Add(new ToolStripMenuItem("Cards wait during focus, approvals do not") { Enabled = false });
            return m;
        }
        void StartBreak(int min)
        {
            time.Start("break", min, DateTime.Now); if (!calm) Release(); if (hud != null) hud.Build(); Save();
        }
        void AskFocusGoal(int minutes)
        {
            if (goalPrompt != null && !goalPrompt.IsDisposed) { try { goalPrompt.Cancel(); } catch { } }
            GoalPrompt p = new GoalPrompt(); goalPrompt = p;
            p.Done = delegate(string goal) { StartFocus(minutes, goal); };
            p.FormClosed += delegate { if (goalPrompt == p) goalPrompt = null; };
            if (hud != null) p.Place(hud.Visible ? hud.Bounds : Rectangle.Empty);
            p.Show(); p.Activate(); p.FocusInput();
        }
        internal void StartFocus(int minutes, string goal)
        {
            time.Start("focus", minutes, DateTime.Now, goal, null);
            if (hud != null) hud.Build(); Save();
        }
        internal string FocusEndSummary(DateTime now)
        {
            try
            {
                FocusSummary summary = time.BuildSummary(now, gw != null && gw.T != null ? new List<Sess>(gw.T.All.Values) : null);
                return summary != null ? summary.Format() : time.Say(now);
            }
            catch { return time.Say(now); }
        }
        void Over(string what)
        {
            Save(); if (hud != null) hud.Build(); if (what == "late") { if (!calm) Release(); return; }
            Sess s;
            if (what == "break") s = new Sess { Id = "focus", Head = "BREAK OVER", Title = "Ready for more?", LastReply = "Start the next stretch with FOCUS in the widget." };
            else
            {
                string say = FocusEndSummary(DateTime.Now);
                s = new Sess { Id = "focus", Head = "FOCUS OVER", Title = "Time for a break", LastReply = say, Offer = "5 MIN IN THE LOUNGE", Take = delegate { time.Start("break", 5, DateTime.Now); if (!calm) Release(); if (hud != null) hud.Build(); Save(); Relax(); } };
            }
            foreach (Card k in Every.Where(x => x.S != null && x.S.Id == "focus").ToList()) Remove(k); if (!calm) Release(); Notify(new Card(null, s, what == "focus"), "", "done", "done", false);
        }
        void Watch()
        {
            DateTime now = DateTime.Now;
            if ((now - looked).TotalSeconds >= 4)
            {
                looked = now; bool call = QuietCalls && Presence.InCall(); if (call) freeAt = now;
                bool was = calm; calm = QuietCalls && (call || (now - freeAt).TotalSeconds < 20);   // muting for a moment is not the end of a call
                if (was != calm) { Log.Write(calm ? "call: cards wait" : "call over: " + held.Count + " cards"); if (!Wait) Release(); hud.Calm = calm; hud.Build(); }
            }
            if (configFile != null)
            {
                try
                {
                    DateTime mt = File.Exists(configFile) ? File.GetLastWriteTimeUtc(configFile) : DateTime.MinValue;
                    if (mt != configSeen && RefreshModelServer()) configSeen = mt;
                }
                catch { }
            }
            time.Tick(now);
            if (time.State != "" && (now - focusSaved).TotalSeconds >= 60) { focusSaved = now; SaveFocus(time, Conf); }
            if (inbox.ExpireStale(DateTime.UtcNow) > 0) hud.Build();
            DateTime left = away.Tick(now, Idle()); if (left != DateTime.MinValue) Welcome(left);
            if ((now - touched).TotalSeconds >= 60) { touched = now; try { File.WriteAllText(Alive, ""); } catch { } }
        }
        void Release()
        {
            List<Card> l = held.ToList(); held.Clear(); hud.Held = 0; foreach (Card k in l.Where(x => x.S != null && !x.Notice && x.S.Head == "" && x.S.Active).ToList()) { l.Remove(k); k.Dispose(); } /* working again, so not done */ if (l.Count == 0) return;
            foreach (Card k in l.Where(x => x.Q != null)) Put(k);
            // Three cards fit on screen. More than that would trickle in one by one, so they come as one list.
            List<Card> rest = l.Where(x => x.Q == null).ToList();
            if (rest.Count > 3) { string text = string.Join("\n", rest.Select(x => Verdict(x.S)).ToArray()); foreach (Card k in rest) k.Dispose(); Put(new Card(null, new Sess { Id = "call", Head = "WHILE YOU WERE BUSY", Title = rest.Count + " updates", LastReply = text }, true)); }
            else foreach (Card k in rest) Put(k);
            Px.Blip("done");
        }
        static string Verdict(Sess s) { return (s.Head != "" ? s.Head : s.Quiet > 0 ? "May be stuck" : Tracker.Failed(s) ? "Failed" : Tracker.Stopped(s) ? "Stopped" : "Done") + ": " + Tracker.Name(s); }

        internal static Func<double> Idle = Presence.Idle;
        void MomReady(Meeting m)
        {
            // The recorder does not mark every personal meeting, so the timeline's own words count here too.
            bool secret = Recall.IsPersonal(m); string text = m.Private ? "Saved to your private file." : secret ? "It looks personal, so its points are only in the MOM tab." : string.Join("\n", m.Points.ToArray());
            // Meeting ids start again every day; the time keeps their notices apart.
            Notify(new Card(null, new Sess { Id = "mom" + m.Id, Head = "MOM READY", Title = secret ? "Private meeting" : m.Title, LastReply = text, LastActive = Tracker.Unix(DateTime.UtcNow) }, false), "", "done", "done", false);
        }
        // Answered here: done with. Over in another way: an approval can no longer be given, a question stays to be read.
        void PromptOver(Prompt p)
        {
            HeldNotice n = inbox.Items.FirstOrDefault(x => x.EventId == "prompt:" + p.Id); if (n == null || n.Dismissed) return;
            if (p.Sending) inbox.Dismiss(n.EventId); else if (n.Approval && !n.Expired) { n.Expired = true; inbox.Save(); }
            hud.Build();
        }

        /* ---- V032/V033: notices held by focus/meeting/away go to a durable inbox; project rules decide card and sound ---- */
        void Notify(Card k, string project, string kind, string blip, bool urgentSound, bool asked = false)
        {
            NotificationDecision d = rules.Evaluate(project, kind, DateTimeOffset.Now);
            d.AutoApprove = false;   // approvals are never answered on the user's behalf
            if (!d.ShowCard && !Must(k))   // a rule never hides what Hermes gives up on soon
            {
                if (d.HoldForLater) RecordHeld(k, kind, project);
                k.Dispose();
                hud.Build();
                return;
            }
            bool kept = Add(k, asked, kind, project);
            if (!kept && Idle() >= Away.Enough) RecordHeld(k, kind, project);   // a card that waits is already noted
            if (d.PlaySound && blip != "") { if (urgentSound) Px.Blip(blip); else Px_(blip); }
        }
        string ProjectOf(string sid) { if (string.IsNullOrEmpty(sid)) return ""; Sess s; return gw.T.All.TryGetValue(sid, out s) && s != null ? (s.Cwd ?? "") : ""; }
        static string EventIdOf(Card k, string kind)
        {
            if (k == null) return "";
            if (k.Q != null) return "prompt:" + (k.Q.Id ?? "");
            if (k.S != null)
            {
                string id = k.S.Id ?? "";
                bool synth = id == "queue" || id == "focus" || id == "back" || id == "call";
                if (synth) return "notice:" + kind + ":" + id + ":" + (k.S.Head ?? "") + ":" + DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string head = string.IsNullOrEmpty(k.S.Head) ? "" : ":" + k.S.Head;
                return "session:" + kind + ":" + id + head + ":" + ((long)k.S.LastActive).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            return "";
        }
        void RecordHeld(Card k, string kind, string project)
        {
            if (k == null) return;
            HeldNotice n = new HeldNotice();
            n.EventId = EventIdOf(k, kind); if (n.EventId == "") return;
            n.SessionId = k.S != null ? (k.S.Id ?? "") : (k.Q != null ? (k.Q.Sid ?? "") : "");
            n.Kind = kind; n.Project = project ?? "";
            n.Title = k.S != null && !string.IsNullOrEmpty(k.S.Title) ? k.S.Title : k.Q != null && !string.IsNullOrEmpty(k.Q.Title) ? k.Q.Title : k.S != null && !string.IsNullOrEmpty(k.S.Head) ? k.S.Head : kind;
            // A command can hold keys, so an approval's stays off the disk. A start of a long reply is enough: the session has the rest.
            string say = k.S != null ? k.S.LastReply ?? "" : k.Q.Kind == "approval" ? "" : string.IsNullOrEmpty(k.Q.Text) ? k.Q.Why ?? "" : k.Q.Text;
            n.Summary = say.Length > 2000 ? say.Substring(0, 2000) + "…" : say;
            if (k.Q != null && k.Q.Kind == "approval" && k.Q.Timeout > 0) n.ExpiresAt = DateTime.UtcNow.AddSeconds(k.Q.Timeout);
            inbox.Add(n, DateTime.UtcNow);
        }
        void OpenHeld(HeldNotice n)
        {
            if (n == null || !n.CanActAt(DateTime.UtcNow)) return;
            Sess s;
            if (!string.IsNullOrEmpty(n.SessionId) && gw.T.All.TryGetValue(n.SessionId, out s) && s != null) { Pick(s); return; }
            // Minutes, the queue, and sessions that are gone have no row to open: show what was noted.
            foreach (Card k in Every.Where(x => x.S != null && x.S.Id == "held").ToList()) Remove(k);
            Add(new Card(null, new Sess { Id = "held", Head = "HELD NOTICE", Title = n.Title, LastReply = n.Summary }, true), true);
        }
        void SaveRules()
        {
            try { Directory.CreateDirectory(ConfigStore.DataDir); rules.Save(rulesFile); }
            catch (Exception e) { Log.Write("rules save: " + e.Message); }
        }
        void SaveServices()
        {
            try { Directory.CreateDirectory(ConfigStore.DataDir); ServiceTargetStore.Save(servicesFile, services.Targets); }
            catch (Exception e) { Log.Write("service targets save: " + e.Message); }
        }
        // False: the file is in use, ask again later. A damaged one is left alone; the palette has already set a copy aside.
        public static bool RefreshModelServer()
        {
            string file = Path.Combine(ConfigStore.DataDir, "config.json");
            try { if (File.Exists(file) && J.Obj(File.ReadAllText(file, Encoding.UTF8)) == null) return true; }
            catch (Exception e) { return !(e is IOException || e is UnauthorizedAccessException); }
            try { AppConfig cfg = ConfigStore.LoadConfig(); ServiceMonitor.ModelServer = cfg == null ? "" : (cfg.baseUrl ?? ""); }
            catch (Exception e) { Log.Write("model server: " + e.GetType().Name); }
            return true;
        }
        public static void SaveFocus(Focus time, string file)
        {
            if (string.IsNullOrEmpty(file)) return;
            try
            {
                bool blind; Dictionary<string, object> c = Disk.Read(file, out blind);
                if (blind) return;
                if (time != null && time.State != "") c["focus"] = time.Save(); else c.Remove("focus");
                Disk.Write(file, J.Text(c));
            }
            catch (Exception e) { Log.Write("focus save: " + e.Message); }
        }

        /* ---- back at the computer: where was I? ---- */
        async void Welcome(DateTime left)
        {
            // After a sleep or a start the gateway has to be found again first.
            await Task.Delay(3000); for (int i = 0; i < 40 && gw.State != "online"; i++) await Task.Delay(1000); await Task.Delay(3000);
            List<string> l = new List<string>(); List<Sess> all = gw.T.All.Values.ToList(); DateTime at;
            foreach (Sess s in all.Where(x => x.Status == "waiting")) l.Add("Waiting for you: " + Tracker.Name(s));
            List<Sess> over = all.Where(x => !x.Active && ended.TryGetValue(x.Id, out at) && at >= left).ToList();
            foreach (Sess s in over.Take(5)) l.Add(Verdict(s)); if (over.Count > 5) l.Add("and " + (over.Count - 5) + " more finished");
            foreach (Sess s in all.Where(x => x.Status == "working").Take(3)) l.Add("Still working: " + Tracker.Name(s));
            if (l.Count == 0) { Sess s = all.Where(x => x.LastActive > 0).OrderByDescending(x => x.LastActive).FirstOrDefault(); if (s != null) l.Add("Last session: " + Tracker.Name(s) + ", " + Hud.Ago(Tracker.Unix(DateTime.UtcNow) - s.LastActive) + " ago"); }
            if (iris.Known) { string root = iris.Folder, work = Recall.Newest(iris.Today, iris.Moms); if (work == "") work = await Task.Run(() => Recall.Latest(root)); if (work != "") l.Add("Last work seen: " + work); }
            if (l.Count == 0) return;
            foreach (Card k in Every.Where(x => x.S != null && (x.S.Head == "WHERE YOU LEFT OFF" || over.Contains(x.S))).ToList()) Remove(k);
            Notify(new Card(null, new Sess { Id = "back", Head = "WHERE YOU LEFT OFF", Title = "Away for " + Hud.Ago((DateTime.Now - left).TotalSeconds), LastReply = string.Join("\n", l.ToArray()) }, true), "", "info", "", false);
        }

        /* ---- new sessions and the queue ---- */
        Sess blank; string folder = "";
        void NewTask() { NewTask(""); }
        // With words of its own, from a drawing, it leaves the task begun before alone.
        async void NewTask(string draft)
        {
            if (blank == null && draft == "") blank = new Sess { Title = "New task", Cwd = Directory.Exists(folder) ? folder : "" };
            Sess mine = draft == "" ? blank : new Sess { Title = "New task", Cwd = Directory.Exists(folder) ? folder : "", Draft = draft }; Compose b = Ask_(new Compose(mine, true));
            b.Send = async (s, text, id) => { string bad = await gw.Begin(text, s.Cwd, id, sid => { }); if (bad == "") Used(s); return bad; };
            b.Later = (s, text, id) => { string bad = Directory.Exists(s.Cwd) ? line.Add(text, s.Cwd, id) : "That folder does not exist."; if (bad == "") Used(s); return Task.FromResult(bad); };
            b.Folder = PickFolder;
            if (mine.Cwd == "") { List<string> l = await gw.Recent(); if (l.Count > 0 && mine.Cwd == "" && !b.IsDisposed) b.In(l[0]); }
        }
        void Used(Sess s) { folder = s.Cwd; if (blank == s) blank = null; Save(); }
        async void PickFolder(Compose b)
        {
            Point at = Cursor.Position; List<string> l = await gw.Recent(); if (b.IsDisposed) return; ContextMenuStrip m = NewMenu();
            foreach (string f in l) { string pick = f; m.Items.Add(new ToolStripMenuItem(f.Replace("&", "&&"), null, delegate { b.In(pick); }) { Checked = string.Equals(f, b.Task_.Cwd, StringComparison.OrdinalIgnoreCase) }); }
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Another folder…", null, delegate { using (FolderBrowserDialog d = new FolderBrowserDialog { Description = "Folder for the new session", SelectedPath = b.Task_.Cwd, ShowNewFolderButton = false }) if (d.ShowDialog(b) == DialogResult.OK) b.In(Folders.Clean(d.SelectedPath)); });
            m.Show(at);
        }
        void LineMenu()
        {
            ContextMenuStrip m = BuildLineMenu();
            SetForegroundWindow(hud.Handle); m.Show(Cursor.Position);
        }
        static string ShortQueueText(string s)
        {
            s = (s ?? "").Replace("\r", "").Replace("\n", " ").Trim();
            return s.Length > 32 ? s.Substring(0, 32) + "…" : s;
        }
        string QueueDepName(string id)
        {
            if (line == null || string.IsNullOrEmpty(id)) return "";
            if (line.Now != null && line.Now.Id == id) return ShortQueueText(line.Now.Text);
            foreach (Chore c in line.Waiting) if (c != null && c.Id == id) return ShortQueueText(c.Text);
            return id;
        }
        Func<Chore, string> QueueMenuLabel()
        {
            return c =>
            {
                string t = (c.Text ?? "").Replace("\r", "").Replace("\n", " ").Replace("&", "&&");
                string line_ = (t.Length > 50 ? t.Substring(0, 50) + "…" : t) + "   " + Folders.Short(c.Folder).Replace("&", "&&");
                if (!string.IsNullOrEmpty((c.AfterId ?? "").Trim())) line_ += "   [after " + QueueDepName(c.AfterId).Replace("&", "&&") + "]";
                return line_;
            };
        }
        void QueueError(string msg)
        {
            Log.Write("queue ui: " + msg);
            try { MessageBox.Show(hud, msg, "Queue", MessageBoxButtons.OK, MessageBoxIcon.Information); } catch { }
        }
        void EditQueueTask(Chore c)
        {
            if (c == null) return;
            if (queueEdit != null && !queueEdit.IsDisposed) { try { queueEdit.Cancel(); } catch { } }
            QueueEditBox box = new QueueEditBox(); queueEdit = box;
            string id = c.Id;
            box.SaveCallback = delegate(string text, string folder)
            {
                string err = line.Edit(id, text, folder);
                if (err == "") { if (hud != null) hud.Build(); lastRemovedName = ""; }
                return err;
            };
            box.SetValues(c.Text, c.Folder);
            if (hud != null) box.Place(hud.Visible ? hud.Bounds : Rectangle.Empty);
            box.FormClosed += delegate { if (queueEdit == box) queueEdit = null; };
            box.Show(); box.Activate(); box.FocusPrompt();
        }
        internal ContextMenuStrip BuildLineMenu()
        {
            ContextMenuStrip m = NewMenu();
            Func<Chore, string> say = QueueMenuLabel();
            if (line.Paused) m.Items.Add(new ToolStripMenuItem("Paused: " + (line.Why ?? "").Replace("&", "&&")) { Enabled = false });
            if (line.Now != null) m.Items.Add(new ToolStripMenuItem("Running (read-only): " + say(line.Now)) { Enabled = false });
            List<Chore> waiting = line.Waiting.ToList();
            for (int idx = 0; idx < waiting.Count; idx++)
            {
                Chore c = waiting[idx]; Chore k = c; int at = idx;
                ToolStripMenuItem i = new ToolStripMenuItem(say(c));
                string prevId = at > 0 ? waiting[at - 1].Id : (line.Now != null ? line.Now.Id : "");
                if (!string.IsNullOrEmpty((c.AfterId ?? "").Trim()))
                {
                    string reason = line.BlockedReason(c);
                    string dep = "After: " + QueueDepName(c.AfterId).Replace("&", "&&");
                    if (reason != "" && !reason.StartsWith("Waiting for ", StringComparison.Ordinal)) dep += " \u00B7 " + reason.Replace("&", "&&");
                    i.DropDownItems.Add(new ToolStripMenuItem(dep) { Enabled = false });
                    i.DropDownItems.Add(new ToolStripSeparator());
                }
                ToolStripMenuItem edit = new ToolStripMenuItem("Edit...");
                edit.Click += delegate { EditQueueTask(k); };
                i.DropDownItems.Add(edit);
                ToolStripMenuItem up = new ToolStripMenuItem("Move up"); up.Enabled = at > 0;
                up.Click += delegate { line.MoveBy(k.Id, -1); if (hud != null) hud.Build(); };
                i.DropDownItems.Add(up);
                ToolStripMenuItem down = new ToolStripMenuItem("Move down"); down.Enabled = at < waiting.Count - 1;
                down.Click += delegate { line.MoveBy(k.Id, 1); if (hud != null) hud.Build(); };
                i.DropDownItems.Add(down);
                ToolStripMenuItem after = new ToolStripMenuItem("After previous");
                after.Enabled = prevId != "";
                after.Checked = prevId != "" && string.Equals((k.AfterId ?? "").Trim(), prevId, StringComparison.Ordinal);
                after.Click += delegate
                {
                    string err = line.SetDependency(k.Id, after.Checked ? "" : prevId);
                    if (err != "") QueueError(err);
                    if (hud != null) hud.Build();
                };
                i.DropDownItems.Add(after);
                i.DropDownItems.Add(new ToolStripSeparator());
                ToolStripMenuItem rm = new ToolStripMenuItem("Remove");
                rm.Click += delegate { line.Remove(k); lastRemovedName = ShortQueueText(k.Text); if (hud != null) hud.Build(); };
                i.DropDownItems.Add(rm);
                m.Items.Add(i);
            }
            if (line.CanUndo)
            {
                ToolStripMenuItem undo = new ToolStripMenuItem("Undo remove" + (lastRemovedName == "" ? "" : ": " + lastRemovedName.Replace("&", "&&")));
                undo.Click += delegate
                {
                    Chore back = line.UndoRemove();
                    if (back == null) QueueError("Cannot restore the removed task now.");
                    else lastRemovedName = "";
                    if (hud != null) hud.Build();
                };
                m.Items.Add(undo);
            }
            m.Items.Add(new ToolStripSeparator());
            if (line.Paused) m.Items.Add("Go on", null, delegate { line.Resume(); }); else m.Items.Add("Pause after this task", null, delegate { line.Pause(); });
            if (line.Waiting.Count > 0) m.Items.Add("Remove all waiting tasks", null, delegate { line.Clear(); });
            return m;
        }
        // Before each queued task: is there enough left of the subscription it will use?
        async Task<string> Room()
        {
            string provider = ""; try { System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(Gateway.Home(), "config.yaml")), @"^model:\s*\r?\n(?:[ \t]+.*\r?\n)*?[ \t]+provider:\s*[""']?([^\s""'#]+)", System.Text.RegularExpressions.RegexOptions.Multiline); provider = m.Groups[1].Value; } catch { }
            List<Plan> plans = quota.Plans.Where(p => p.Source == provider).ToList(); if (plans.Count == 0) plans = quota.Plans;
            if (plans.Any(p => (DateTime.Now - p.At).TotalMinutes > 10)) { quota.Refresh(); for (int i = 0; i < 400 && quota.Busy; i++) await Task.Delay(500); }
            Plan old = plans.FirstOrDefault(p => p.Windows.Count == 0 || (DateTime.Now - p.At).TotalHours > 2); if (old != null) Log.Write("queue: quota of " + old.Name + " is unknown");
            foreach (Plan p in plans) foreach (Window w in p.Windows) if (w.Used >= 0.9 && w.Reset > DateTime.Now) return p.Name + " is at " + Math.Round(w.Used * 100) + "% of its " + w.Label.ToLowerInvariant() + " limit";
            return "";
        }
        public Task<string> Once(string question, Action<Reply> news, System.Threading.CancellationToken stop) { return gw.Once(question, news, stop); }
        // Answers about the past come from the recorder's files and stay on this computer. Null: not such a question.
        public Func<string> Remember(string question) { Recall.Ask q = iris.Known ? Recall.Read(question) : null; string root = iris.Folder; return q == null ? null : (Func<string>)(() => Recall.Search(root, q)); }
        bool shown; readonly Quota quota; readonly object sources;

        public bool Shown { get { return hud.Visible; } }
        public bool Recording { get { return iris.Live && iris.State != "finishing"; } }
        // The room answers must leave free: the widget and the wider cards that can join it at any moment.
        public Rectangle Bounds
        {
            get
            {
                if (!hud.Visible && cards.Count == 0) return Rectangle.Empty;
                Rectangle a = Screen.FromRectangle(hud.Bounds).WorkingArea; int w = Card.Wide * PixelForm.K;
                return new Rectangle(Math.Max(a.X, hud.Right - w), hud.Top, w, hud.Height);
            }
        }
        readonly Inky life = new Inky(Path.Combine(ConfigStore.DataDir, "inky.json")); readonly Diary diary = new Diary(Path.Combine(ConfigStore.DataDir, "diary")); Perch perch; public bool Pet_ = true;
        readonly Paper news = new Paper(Path.Combine(ConfigStore.DataDir, "news.json")); public bool News { get { return news.On; } } public void NewsSwitch() { news.Switch(); }
        void Sit() { if (perch != null) perch.Sit(hud.Bounds, !hud.FromBottom, hud.Visible && Pet_); }
        public void PetSwitch() { Pet_ = !Pet_; Sit(); Save(); }
        void Relax(string page) { Relax(); lounge.Go(page); }
        Lounge lounge; public void Relax() { if (lounge == null || lounge.IsDisposed) { lounge = new Lounge(false); Orbit o = lounge.Modes.OfType<Orbit>().First(); o.Watch(gw); o.Days = diary; o.Fuel = quota; o.Air = net; o.Jobs = line; o.NewTask = NewTask; o.Picked = Pick; Pet p = lounge.Modes.OfType<Pet>().First(); p.Life = life; p.Paper = news; p.Gw = gw; p.Picked = Pick; Sketch k = lounge.Modes.OfType<Sketch>().First(); k.Jobs = line; k.Where = () => folder; k.Task_ = NewTask; } lounge.Open(); }
        public void Toggle() { if (hud.Visible) hud.Hide(); else { hud.Show(); hud.Place(); } shown = hud.Visible; Sit(); Save(); }
        public void Reveal() { if (!hud.Visible) Toggle(); if (hud.Collapsed) { hud.Collapsed = false; hud.Build(); Save(); } }
        public void Mute() { Px.Sound = !Px.Sound; Save(); if (Px.Sound) Px.Blip("done"); hud.Invalidate(); }
        public void Veil() { PixelForm.Hidden = !PixelForm.Hidden; hud.Shield(); foreach (Card k in cards) k.Shield(); if (lounge != null && !lounge.IsDisposed) lounge.Shield(); foreach (Mini m in Application.OpenForms.OfType<Mini>().ToList()) m.Shield(); if (perch != null) perch.Shield(); Save(); }
        public void Look(string theme, bool motion)
        {
            PixelForm.Motion = motion; RefreshModelServer(); if (theme == He.Key) return;
            He.Use(theme); hud.Build(); hud.Place(); foreach (Card k in Every) k.Restyle(); Stack(); if (lounge != null) lounge.Look(); if (perch != null) perch.Look();
        }
        // Capture ends with the app. Iris finishes what it already saved, then leaves by itself.
        public void Close() { if (inbox != null) { try { inbox.Flush(); } catch { } } if (time.State != "") SaveFocus(time, Conf); if (iris.Live) iris.Send("stop", null); if (lounge != null) lounge.Shut(); news.Shut(); life.Shut(); diary.Shut(); if (perch != null) perch.Dispose(); hud.Hide(); foreach (Card k in cards.ToList()) k.Hide(); }

        void Save()
        {
            if (blind) return; try
            {
                Directory.CreateDirectory(ConfigStore.DataDir); Dictionary<string, object> c = new Dictionary<string, object>();
                c["iris"] = iris.Root; c["python"] = iris.Python; c["data"] = iris.Store; if (sources != null) c["quota"] = sources; if (iris.Tasks.Me.Count > 0) c["me"] = iris.Tasks.Me; c["collapsed"] = hud.Collapsed; c["tab"] = hud.Tab; c["sound"] = Px.Sound; c["private"] = PixelForm.Hidden; c["shown"] = shown; c["quietCalls"] = QuietCalls; c["pet"] = Pet_; if (time.State != "") c["focus"] = time.Save(); if (folder != "") c["folder"] = folder;
                if (hud.AnchorX != int.MinValue) { c["x"] = hud.AnchorX; c["y"] = hud.AnchorY; c["bottom"] = hud.FromBottom; c["w"] = Hud.Wide; }
                Disk.Write(Conf, J.Text(c));
            }
            catch (Exception e) { Log.Write("save: " + e.Message); }
        }
        void OpenFile(string file) { try { if (File.Exists(file)) Process.Start(file); } catch (Exception e) { Log.Write("open: " + e.Message); } }

        void Devices()
        {
            ContextMenuStrip m = NewMenu();
            foreach (string[] k in new[] { new[] { "mic", "Microphone" }, new[] { "loopback", "Speaker" }, new[] { "monitor", "Screen" } })
            {
                ToolStripMenuItem top = new ToolStripMenuItem(k[1]); string cmd = k[0];
                foreach (Choice c in iris.Devices[cmd]) { Choice pick = c; ToolStripMenuItem i = new ToolStripMenuItem(c.Name.Replace("&", "&&")) { Checked = c.On }; i.Click += delegate { iris.Pick(cmd, pick.Id); }; top.DropDownItems.Add(i); }
                m.Items.Add(top);
            }
            m.Items.Add("Look for devices again", null, delegate { iris.Look(); });
            SetForegroundWindow(hud.Handle); m.Show(Cursor.Position); // in front, so a click elsewhere closes the menu
        }

        // A row click brings back its open questions, or shows the last reply.
        // One thing opens at once, more of them are listed. Nothing is answered from the list.
        void Needs()
        {
            List<Sess> l = gw.T.Needs(); if (l.Count == 0) return; if (l.Count == 1) { Pick(l[0]); return; } ContextMenuStrip m = NewMenu();
            foreach (Sess s in l) { Sess k = s; bool ask = s.Status == "waiting"; Prompt p = s.Prompts.FirstOrDefault(); string what = !ask ? "failed" : p == null || p.Kind == "other" ? "waits for you" : p.Kind == "approval" ? "needs your OK" : "has a question", since = ask ? Hud.Ago((DateTime.Now - s.AskedAt).TotalSeconds) : Hud.Ago(Tracker.Unix(DateTime.UtcNow) - s.LastActive), name = Tracker.Name(s); if (name.Length > 46) name = name.Substring(0, 45) + "..."; m.Items.Add((PixelForm.Hidden ? "Session" : name.Replace("&", "&&")) + "  " + what + ", " + since, null, delegate { if (gw.T.Needs().Contains(k)) Pick(k); }); }
            m.Show(Cursor.Position);
        }
        void Pick(Sess s)
        {
            s.Unseen = false;
            List<Card> own = Every.Where(k => k.S == s || (k.Q != null && k.Q.Sid == s.Id)).ToList();
            if (s.Prompts.Count > 0) { foreach (Prompt p in s.Prompts) { foreach (Card k in own.Where(x => x.Q == p && held.Contains(x)).ToList()) { held.Remove(k); k.Dispose(); own.Remove(k); } if (!own.Any(k => k.Q == p)) Add(new Card(p, null, false), true); } }
            else if (own.Any(k => !held.Contains(k))) foreach (Card k in own) Remove(k);
            else { foreach (Card k in own) Remove(k); Add(new Card(null, s, true), true); }
            hud.Build();
        }
        bool Add(Card k, bool asked = false, string kind = "info", string project = "")
        {
            if (Wait && !asked && !Must(k)) { held.Add(k); hud.Held = held.Count; RecordHeld(k, kind, project); hud.Build(); return true; }
            Put(k); return false;
        }
        static bool Must(Card k) { return k.Q != null && (k.Q.Kind == "approval" || k.Q.Urgent); }   // Hermes is stopped until this is answered
        void Put(Card k)
        {
            k.Answer = gw.Answer; k.Gone = Forget; k.Halt = gw.Stop; k.Reply = s => { foreach (Card x in Every.Where(x => x.S == s).ToList()) Remove(x); Write(s); };
            if (k.Q != null) queue.Insert(queue.Count(x => x.Q != null && (!Must(k) || Must(x))), k); else queue.Add(k);
            Fill();
        }
        Compose box;
        void Write(Sess s) { s.Unseen = false; Ask_(new Compose(s) { Send = gw.Tell }); }
        Compose Ask_(Compose b)
        {
            if (box != null) box.Close();
            box = b; box.FormClosed += delegate(object o, FormClosedEventArgs e) { if (box == o) box = null; };
            box.Place(hud.Visible ? hud.Bounds : Rectangle.Empty, hud.FromBottom); box.Show(); SetForegroundWindow(box.Handle); box.Ready(); hud.Build(); return b;
        }
        void Remove(Card k) { if (held.Remove(k)) { hud.Held = held.Count; k.Dispose(); } else if (queue.Remove(k)) k.Dispose(); else k.Exit(); }
        void Forget(Card k) { cards.Remove(k); Fill(); }
        void Fill()
        {
            // A question never waits behind finished-turn cards.
            while (queue.Count > 0 && (cards.Count < 3 || Must(queue[0]) || (queue[0].Q != null && cards.Any(x => x.Q == null))))
            {
                if (cards.Count >= 3 && cards.Any(x => x.Q == null)) { Card out_ = cards.First(x => x.Q == null); cards.Remove(out_); out_.Gone = delegate { }; out_.Exit(); }
                Card k = queue[0]; queue.RemoveAt(0); cards.Add(k); Stack(); k.Go();
            }
            Stack();
        }
        void Stack()
        {
            Sit();
            Rectangle a = Screen.FromRectangle(hud.Bounds).WorkingArea; const int gap = 8;
            bool up = hud.FromBottom; int y = !hud.Visible ? (up ? a.Bottom - 14 : a.Y + 14) : up ? hud.Top - gap : (hud.Top + hud.Height) + gap;
            foreach (Card k in cards)
            {
                int x = Math.Max(a.X, Math.Min(hud.Right - k.Width, a.Right - k.Width));
                k.Goal = new Point(x, Math.Max(a.Y, up ? y - k.Height : Math.Min(y, a.Bottom - k.Height)));
                y = up ? y - k.Height - gap : y + k.Height + gap;
            }
        }
    }
}
