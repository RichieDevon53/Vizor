using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // The desktop half of Vizor: the widget, its cards, and what they remember.
    class Desk
    {
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        static readonly string Conf = Path.Combine(ConfigStore.DataDir, "deck.json");
        readonly Gateway gw = new Gateway(); readonly Iris iris = new Iris(); readonly Hud hud;
        readonly List<Card> cards = new List<Card>(), queue = new List<Card>();
        public Action Ask = delegate { }, Settings = delegate { }, NextTheme = delegate { };
        public Func<ContextMenuStrip> NewMenu = () => new ContextMenuStrip();

        public Desk(string theme, bool motion)
        {
            Dictionary<string, object> c = new Dictionary<string, object>();
            try { if (File.Exists(Conf)) c = J.Obj(File.ReadAllText(Conf)); } catch { }
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) PixelForm.K = g.DpiX >= 168 ? 2 : 1;
            He.Use(theme); PixelForm.Motion = motion; iris.Root = J.Str(c, "iris"); iris.Python = J.Str(c, "python"); iris.Store = J.Str(c, "data");
            iris.Tasks.Me = J.List(J.Get(c, "me")).Select(x => Convert.ToString(x)).ToList(); iris.Tasks.Load(Path.Combine(ConfigStore.DataDir, "tasks.json")); gw.T.Pace.Load(Path.Combine(ConfigStore.DataDir, "pace.json"));
            if (c.ContainsKey("sound")) Px.Sound = J.Yes(c, "sound"); if (c.ContainsKey("private")) PixelForm.Hidden = J.Yes(c, "private");
            shown = !c.ContainsKey("shown") || J.Yes(c, "shown");
            sources = J.Get(c, "quota"); quota = new Quota(sources); hud = new Hud(gw, iris) { Quota = quota }; quota.Changed = hud.Build; hud.Collapsed = J.Yes(c, "collapsed"); hud.Tab = Math.Max(0, Math.Min(Hud.Tabs.Length - 1, (int)J.Num(c, "tab")));
            if (c.ContainsKey("x")) { hud.AnchorX = (int)J.Num(c, "x"); hud.AnchorY = (int)J.Num(c, "y"); hud.FromBottom = J.Yes(c, "bottom"); }
            hud.Relayout = Stack; hud.Moved = Save; hud.Picked = Pick; hud.Ask = () => Ask(); hud.Settings = () => Settings(); hud.NextTheme = () => NextTheme(); hud.ToggleSound = Mute; hud.Open = OpenFile; hud.PickDevice = Devices;

            gw.Changed = delegate { iris.Gate = gw.State; hud.Build(); foreach (Card k in cards.ToList()) if (k.Q != null) k.Build(); };
            gw.T.Opened = p => { Add(new Card(p, null, false)); Px.Blip("ask"); };
            gw.T.Settled = p => { foreach (Card k in cards.Concat(queue).Where(x => x.Q == p).ToList()) Remove(k); };
            gw.T.Finished = s => { foreach (Card k in cards.Concat(queue).Where(x => x.S == s).ToList()) Remove(k); Add(new Card(null, s, false)); Px.Blip(Tracker.Failed(s) ? "fail" : "done"); };
            gw.T.Silent = s => { foreach (Card k in cards.Concat(queue).Where(x => x.S == s).ToList()) Remove(k); Add(new Card(null, s, true, true)); Px.Blip("ask"); };
            gw.T.Heard = s => { foreach (Card k in cards.Concat(queue).Where(x => x.S == s && x.Notice).ToList()) Remove(k); };
            iris.Changed = hud.Build;
            iris.NewMom = m =>
            {
                string text = m.Private ? "Saved to your private file." : string.Join("\n", m.Points.ToArray());
                Add(new Card(null, new Sess { Id = "mom" + m.Id, Head = "MOM READY", Title = m.Private ? "Private meeting" : m.Title, LastReply = text }, false)); Px.Blip("done");
            };
            hud.Build(); hud.Place(); Log.Write("widget hidden from capture: " + (PixelForm.Hidden && hud.Shield()));
            if (shown) hud.Show();
            gw.Run(); iris.Run(); quota.Run();
        }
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
        public void Toggle() { if (hud.Visible) hud.Hide(); else { hud.Show(); hud.Place(); } shown = hud.Visible; Save(); }
        public void Reveal() { if (!hud.Visible) Toggle(); if (hud.Collapsed) { hud.Collapsed = false; hud.Build(); Save(); } }
        public void Mute() { Px.Sound = !Px.Sound; Save(); if (Px.Sound) Px.Blip("done"); hud.Invalidate(); }
        public void Veil() { PixelForm.Hidden = !PixelForm.Hidden; hud.Shield(); foreach (Card k in cards) k.Shield(); Save(); }
        public void Look(string theme, bool motion)
        {
            PixelForm.Motion = motion; if (theme == He.Key) return;
            He.Use(theme); hud.Build(); hud.Place(); foreach (Card k in cards.Concat(queue)) k.Restyle(); Stack();
        }
        // Capture ends with the app. Iris finishes what it already saved, then leaves by itself.
        public void Close() { if (iris.Live) iris.Send("stop", null); hud.Hide(); foreach (Card k in cards.ToList()) k.Hide(); }

        void Save()
        {
            try
            {
                Directory.CreateDirectory(ConfigStore.DataDir); Dictionary<string, object> c = new Dictionary<string, object>();
                c["iris"] = iris.Root; c["python"] = iris.Python; c["data"] = iris.Store; if (sources != null) c["quota"] = sources; if (iris.Tasks.Me.Count > 0) c["me"] = iris.Tasks.Me; c["collapsed"] = hud.Collapsed; c["tab"] = hud.Tab; c["sound"] = Px.Sound; c["private"] = PixelForm.Hidden; c["shown"] = shown;
                if (hud.AnchorX != int.MinValue) { c["x"] = hud.AnchorX; c["y"] = hud.AnchorY; c["bottom"] = hud.FromBottom; }
                File.WriteAllText(Conf, J.Text(c), new UTF8Encoding(false));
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
        void Pick(Sess s)
        {
            s.Unseen = false;
            List<Card> own = cards.Concat(queue).Where(k => k.S == s || (k.Q != null && k.Q.Sid == s.Id)).ToList();
            if (s.Prompts.Count > 0) { foreach (Prompt p in s.Prompts) if (!own.Any(k => k.Q == p)) Add(new Card(p, null, false)); }
            else if (own.Count > 0) foreach (Card k in own) Remove(k);
            else Add(new Card(null, s, true));
            hud.Build();
        }
        void Add(Card k)
        {
            k.Answer = gw.Answer; k.Gone = Forget; k.Halt = gw.Stop; k.Reply = s => { foreach (Card x in cards.Concat(queue).Where(x => x.S == s).ToList()) Remove(x); Write(s); };
            if (k.Q != null) queue.Insert(queue.Count(x => x.Q != null), k); else queue.Add(k);
            Fill();
        }
        Compose box;
        void Write(Sess s)
        {
            if (box != null) box.Close();
            s.Unseen = false; box = new Compose(s) { Send = gw.Tell }; box.FormClosed += delegate(object o, FormClosedEventArgs e) { if (box == o) box = null; };
            box.Place(hud.Visible ? hud.Bounds : Rectangle.Empty, hud.FromBottom); box.Show(); SetForegroundWindow(box.Handle); box.Ready(); hud.Build();
        }
        void Remove(Card k) { if (queue.Remove(k)) k.Dispose(); else k.Exit(); }
        void Forget(Card k) { cards.Remove(k); Fill(); }
        void Fill()
        {
            // A question never waits behind finished-turn cards.
            while (queue.Count > 0 && (cards.Count < 3 || (queue[0].Q != null && cards.Any(x => x.Q == null))))
            {
                if (cards.Count >= 3) { Card out_ = cards.First(x => x.Q == null); cards.Remove(out_); out_.Gone = delegate { }; out_.Exit(); }
                Card k = queue[0]; queue.RemoveAt(0); cards.Add(k); Stack(); k.Go();
            }
            Stack();
        }
        void Stack()
        {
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
