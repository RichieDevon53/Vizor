using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Vizor.Deck
{
    // Two televisions in Microsoft's browser control: ytch.tv as it is, with nothing of the site copied or changed,
    // and the user's own YouTube channels in YouTube's own player.
    class Tv : Mode
    {
        const string Home = "https://ytch.tv/", Desk = "https://io.github.richiedevon53.vizor/";   // Desk is never looked up: Vizor answers it itself, YouTube only needs a name to see
        const int Bar = 32, Side = 210, Row = 34;
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
        static Tv() { Web.Ready(); }
        Control box, fresh; string state = "", note = "", offer = ""; Task making; bool on, own, list, busy; double time, noteLeft; int visit, ch, scroll;   // state: "" | opening | ready | empty | anything else is an error to show
        List<Station> mine; Station gone; int goneAt;

        /* ---- the small window in the corner ---- */
        Mini mini; bool Up { get { return on || mini != null; } }   // somebody can see or hear it
        void Paint_() { Host.Invalidate(); if (mini != null) mini.Build(); }
        string Label { get { return own && mine != null && mine.Count > 0 ? (ch + 1).ToString("00") + "  " + mine[ch].Name : "ytch.tv"; } }
        void Shrink()
        {
            if (mini != null || box == null || state != "ready") return;
            mini = new Mini((int)Host.Num("mini.w", 480)) { Title = () => Label, Trouble = () => state == "ready" ? "" : state == "opening" ? "Tuning in" : state == "empty" ? "No channel left" : state, Step = d => Tune(ch + d), Back = Home_, Off = delegate { Grow(); if (!on) { visit++; Dark(); } } };
            mini.Moved = delegate { Host.Keep("mini.x", mini.Left); Host.Keep("mini.y", mini.Top); Host.Keep("mini.w", mini.W); }; mini.Fitted = Fitted;
            Rectangle a = Screen.FromControl(Host).WorkingArea; Point at = new Point((int)Host.Num("mini.x", int.MinValue), (int)Host.Num("mini.y", int.MinValue)); bool seen = Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Rectangle(at, new Size(mini.Width, Mini.Bar)))); mini.Location = seen ? at : new Point(a.X + 14, a.Bottom - 14 - mini.Height);
            Release(); box.Parent = mini; mini.Steps = own && mine.Count > 1; mini.Show(); Fitted(); Paint_();
        }
        // Back into the page.
        void Grow() { if (mini == null) return; Mini m = mini; mini = null; if (box != null) { box.Parent = Host; Fitted(); } m.Dispose(); Paint_(); }
        void Home_() { Host.Open(); Host.Go("TV"); Grow(); /* the page is entered while the player is still outside, so it does not start again */ if (box != null && state == "ready") { box.Visible = true; box.Focus(); } }

        public override string Name { get { return "TV"; } }
        public override string Foot { get { return own ? "Up and Down change the channel   1-9 choose   L list   Ctrl+V add a YouTube link" : state == "ready" ? "ytch.tv, played by YouTube. It stops when you leave this tab, unless it plays in the corner." : "Television from ytch.tv"; } }
        public override bool Live { get { return state == "opening"; } }
        public override Space Fill { get { return Space.Whole; } }
        public override void Step(double dt) { time += dt; if (noteLeft > 0 && (noteLeft -= dt) <= 0) { note = ""; gone = null; } }
        public override void Fitted() { if (box != null) box.Bounds = Screen_(); }
        public override void Enter() { on = true; Load(); if (mini == null) Open(false, false); }
        public override void Leave() { on = false; if (mini != null) return; visit++; Dark(); }
        public override void Shut() { Grow(); if (box != null) { box.Dispose(); box = null; } }
        // The browser would keep the keyboard of the window it leaves.
        void Release() { Form a = Form.ActiveForm; if (a != null && a != Host) return; Host.ActiveControl = null; SetFocus(Host.Handle); }
        // No picture and no sound.
        void Dark() { if (box != null) { bool held = box.ContainsFocus; if (mini == null && (held || !on)) { box.Visible = false; Release(); } else box.Visible = false; try { Blank(box); } catch (Exception e) { Log.Write("tv: " + e.GetType().Name); } } }

        /* ---- the own channels ---- */
        void Load()
        {
            if (mine != null) return; mine = J.List(Host.Get("tv.channels")).Select(Station.From).Where(s => s != null).ToList();
            if (Host.Get("tv.channels") == null) mine.Add(new Station { Name = "The World Right Now", Kind = "video", Id = "A85530vqkdc", Owner = "UCRy8oMZ4rp6ihJxkl9_5vDg" });
            own = Host.Num("tv.own", 1) > 0; list = Host.Num("tv.list", 0) > 0; ch = Math.Max(0, Math.Min(mine.Count - 1, (int)Host.Num("tv.ch", 0)));
        }
        void Save() { Host.Keep("tv.channels", mine.Select(s => (object)s.Save()).ToList()); Host.Keep("tv.ch", ch); }
        void Say(string s, double seconds) { note = s; noteLeft = seconds; Host.Invalidate(); }
        void Pick(bool mineOnes) { if (own == mineOnes && state == "ready") return; own = mineOnes; Host.Keep("tv.own", own ? 1 : 0); Open(false, false); }
        void Tune(int n) { if (mine.Count == 0) return; ch = (n % mine.Count + mine.Count) % mine.Count; own = true; Host.Keep("tv.own", 1); Host.Keep("tv.ch", ch); if (ch * Row < scroll) scroll = ch * Row; if ((ch + 1) * Row > scroll + Rows) scroll = (ch + 1) * Row - Rows; Open(false, false); }
        void List() { list = !list; Host.Keep("tv.list", list ? 1 : 0); Fitted(); Host.Invalidate(); }
        async void Add()
        {
            if (busy) return; string s = ""; try { s = Clipboard.GetText(); } catch (Exception e) { Log.Write("tv paste: " + e.GetType().Name); }
            if (Station.Parse(s) == null) { Say("Copy a YouTube link first, then press ADD LINK.", 8); return; } if (mine.Count >= 99) { Say("99 channels is the most.", 8); return; }
            busy = true; Say("Checking the link", 60);
            try
            {
                Station n = await Task.Run(() => Station.Read(s)); int i = mine.FindIndex(x => x.Kind == n.Kind && x.Id == n.Id);
                if (i < 0) { mine.Add(n); i = mine.Count - 1; Save(); Say("Added " + n.Name, 5); } else Say("Already channel " + (i + 1), 5);
                if (on) Tune(i);
            }
            catch (InvalidOperationException e) { Say(e.Message, 10); }
            catch (Exception e) { Log.Write("tv add: " + e.GetType().Name + " " + e.Message); Say("The link could not be read.", 10); }
            finally { busy = false; }
        }
        void Remove() { if (mine.Count == 0) return; gone = mine[ch]; goneAt = ch; mine.RemoveAt(ch); ch = Math.Max(0, Math.Min(ch, mine.Count - 1)); scroll = Math.Min(scroll, Most); Save(); Station g = gone; Open(false, false); gone = g; Say("Removed " + g.Name, 10); }
        void Undo() { if (gone == null) return; mine.Insert(Math.Min(goneAt, mine.Count), gone); int i = mine.IndexOf(gone); gone = null; note = ""; noteLeft = 0; Save(); Tune(i); }

        public override bool Key(Keys k)
        {
            if (k == (Keys.Control | Keys.V)) { if (!Host.Repeat) Add(); return true; } if (!own) return false;
            if (k == Keys.Up || k == Keys.PageUp) { Tune(ch + 1); return true; } if (k == Keys.Down || k == Keys.PageDown) { Tune(ch - 1); return true; } if (k == Keys.L) { if (!Host.Repeat) List(); return true; }
            int d = k >= Keys.D1 && k <= Keys.D9 ? k - Keys.D1 : k >= Keys.NumPad1 && k <= Keys.NumPad9 ? k - Keys.NumPad1 : -1; if (d < 0) return false; if (d < mine.Count) Tune(d); return true;
        }
        // Keys pressed while the player has the keyboard, and what the player reports.
        void Heard(string m)
        {
            if (!Up || !own || state != "ready") return;
            if (m == "up") Tune(ch + 1); else if (m == "down") Tune(ch - 1); else if (m == "list") List(); else if (m == "add") Add(); else if (m == "leave") { if (mini == null) Host.Away(); } else if (m == "tab") { if (mini == null) Host.Next(); }
            else if (m.Length == 2 && m[0] == 'n' && char.IsDigit(m[1])) { if (m[1] - '1' < mine.Count) Tune(m[1] - '1'); }
            else if (m == "ended") { if (!again && mine[ch].Owner != "") Open(true, false); else Fail("This stream has ended."); }
            else if (m.StartsWith("error")) { Log.Write("tv player " + m); if ((m == "error100" || m == "error101" || m == "error150") && !again && mine[ch].Kind == "video" && mine[ch].Owner != "") { Open(true, false); return; } /* a stream that is gone also reports 150 */ Fail(m == "error101" || m == "error150" ? "The owner allows this only on YouTube itself." : m == "error100" ? "This video is gone or private." : "YouTube's player reports " + m.Replace("error", "error ") + "."); offer = "OPEN ON YOUTUBE"; }
        }
        void Fail(string s) { visit++; state = s; offer = ""; Dark(); Paint_(); }
        bool again;

        // "next": the stored livestream is over. "uploads": the channel is not live, play its videos.
        async void Open(bool next, bool uploads)
        {
            int turn = ++visit; state = "opening"; offer = ""; again = next; if (!uploads) gone = null; Dark(); Station s = own && mine.Count > 0 ? mine[ch] : null; if (own && s == null) { state = "empty"; Paint_(); return; } if (mini != null) { mini.Steps = own && mine.Count > 1; Paint_(); }
            try
            {
                string url = Home;
                if (s != null) { Station.Found f = uploads ? new Station.Found { List = s.Uploads } : await Task.Run(() => s.Now(next)); if (turn != visit || !Up) return; if (f.Say != "") { state = f.Say; offer = s.Uploads == "" ? "" : "PLAY ITS VIDEOS"; Paint_(); return; } url = Desk + (f.List != "" ? "?list=" + f.List : "?v=" + f.Video); }
                if (box == null) { if (making == null || making.IsCompleted) making = Make(); await making; } if (turn != visit || !Up) return;
                box.Bounds = Screen_(); Go(box, url); state = "ready"; box.Visible = true; if (mini == null && Form.ActiveForm == Host) box.Focus();
            }
            catch (InvalidOperationException e) { if (turn != visit) return; if (s != null && box != null) { state = e.Message; Host.Invalidate(); return; } Broken(e); }
            catch (Exception e) { Broken(e); }
            Paint_();
        }
        void Broken(Exception e)
        {
            Log.Write("tv: " + e.GetType().Name + " " + e.Message); if (fresh != null) fresh.Dispose(); box = fresh = null; Grow(); Web.Forget();
            state = e.GetType().Name == "WebView2RuntimeNotFoundException" ? "Microsoft's WebView2 runtime is missing on this computer." : e is InvalidOperationException && e.Message.StartsWith("YouTube") ? e.Message : "The television did not start.";
        }
        // The picture reaches the border of the window; the strip above it holds the buttons.
        Rectangle Screen_() { if (mini != null) return mini.Picture; int k = PixelForm.K, x = Shown ? Side : 0; return new Rectangle((R.X + x) * k + 1, (R.Y + Bar) * k, Math.Max(1, (R.Width - x) * k - 2), Math.Max(1, (R.Height - Bar) * k)); }
        bool Shown { get { return own && list; } }
        int Rows { get { return R.Height - Bar - 8; } }
        int Most { get { return Math.Max(0, (mine == null ? 0 : mine.Count) * Row - Rows); } }
        public override void Wheel(int d) { if (Shown) { scroll = Math.Max(0, Math.Min(Most, scroll - Math.Sign(d) * Row)); Host.Invalidate(); } }

        // The whole page around YouTube's player. It reports keys, the end and errors, nothing else.
        const string Page = @"<!doctype html><meta charset=utf-8><meta name=referrer content=strict-origin-when-cross-origin><title>Vizor</title><style>html,body{margin:0;height:100%;background:#000;overflow:hidden}iframe,#p{position:fixed;inset:0;width:100%;height:100%;border:0}</style><div id=p></div><script>
const q=new URLSearchParams(location.search),say=m=>chrome.webview.postMessage(m),v=q.get('v')||'',l=q.get('list')||'';let pl;
function onYouTubeIframeAPIReady(){const o={autoplay:1,playsinline:1,rel:0,origin:location.origin};if(l){o.listType='playlist';o.list=l;o.loop=1}
const c={width:'100%',height:'100%',playerVars:o,events:{onReady:e=>{e.target.playVideo()},onStateChange:e=>{if(e.data===0&&!l)say('ended')},onError:e=>{if(l&&e.data!==2&&e.data!==5)pl.nextVideo();else say('error'+e.data)}}};if(v)c.videoId=v;pl=new YT.Player('p',c)}
addEventListener('keydown',e=>{const k=e.key;let m=k==='ArrowUp'||k==='PageUp'?'up':k==='ArrowDown'||k==='PageDown'?'down':k==='Escape'?'leave':e.ctrlKey&&k==='Tab'?'tab':e.repeat?'':e.ctrlKey&&(k==='v'||k==='V')?'add':k==='l'||k==='L'?'list':/^[1-9]$/.test(k)?'n'+k:'';if(m){e.preventDefault();say(m)}});
</script><script src=https://www.youtube.com/iframe_api onerror=""say('error0')""></script>";
        // Browser types stay inside these methods, so the rest works without them.
        [MethodImpl(MethodImplOptions.NoInlining)]
        async Task Make()
        {
            CoreWebView2Environment env = await Web.Env(); WebView2 v = new WebView2 { Visible = false, DefaultBackgroundColor = He.T.Bg }; fresh = v; Host.Controls.Add(v);
            await v.EnsureCoreWebView2Async(env); CoreWebView2 c = v.CoreWebView2; c.Settings.AreDevToolsEnabled = false; c.Settings.IsStatusBarEnabled = false; c.Settings.IsPasswordAutosaveEnabled = false; c.Settings.AreHostObjectsAllowed = false; c.IsMuted = Host.Fake;
            c.AddWebResourceRequestedFilter(Desk + "*", CoreWebView2WebResourceContext.Document);
            c.WebResourceRequested += delegate(object o, CoreWebView2WebResourceRequestedEventArgs e) { e.Response = env.CreateWebResourceResponse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Page)), 200, "OK", "Content-Type: text/html; charset=utf-8\r\nReferrer-Policy: strict-origin-when-cross-origin"); };
            c.WebMessageReceived += delegate(object o, CoreWebView2WebMessageReceivedEventArgs e) { if (!e.Source.StartsWith(Desk)) return; string m; try { m = e.TryGetWebMessageAsString(); } catch (ArgumentException) { return; } Host.BeginInvoke((Action)delegate { Heard(m); }); };
            c.NewWindowRequested += delegate(object o, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; if (e.IsUserInitiated) Outside(e.Uri); };
            c.NavigationStarting += delegate(object o, CoreWebView2NavigationStartingEventArgs e) { if (!Ours(e.Uri)) { e.Cancel = true; if (e.IsUserInitiated) Outside(e.Uri); } };
            c.PermissionRequested += delegate(object o, CoreWebView2PermissionRequestedEventArgs e) { e.State = CoreWebView2PermissionState.Deny; };
            c.DownloadStarting += delegate(object o, CoreWebView2DownloadStartingEventArgs e) { e.Cancel = true; };
            c.ProcessFailed += delegate(object o, CoreWebView2ProcessFailedEventArgs e) { Log.Write("tv: " + e.ProcessFailedKind); if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) Host.BeginInvoke((Action)delegate { if (Up && state == "ready") Fail("The television stopped."); }); if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) Host.BeginInvoke((Action)delegate { if (box != null) box.Dispose(); box = null; Grow(); Web.Forget(); state = "The television stopped."; Paint_(); }); };
            v.NavigationCompleted += delegate(object o, CoreWebView2NavigationCompletedEventArgs e) { if (Up && !e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && e.WebErrorStatus != CoreWebView2WebErrorStatus.ConnectionAborted) { v.Visible = false; state = own ? "The player did not load." : "ytch.tv does not answer. Check your connection."; Paint_(); } };
            box = v;
        }
        [MethodImpl(MethodImplOptions.NoInlining)] static void Go(Control v, string url) { ((WebView2)v).CoreWebView2.Navigate(url); }
        [MethodImpl(MethodImplOptions.NoInlining)] static void Blank(Control v) { CoreWebView2 c = ((WebView2)v).CoreWebView2; if (c != null) c.Navigate("about:blank"); }
        public static bool Ours(string url) { Uri u; if (url == "about:blank") return true; return Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == "https" && (u.Host == "ytch.tv" || u.Host == "www.ytch.tv" || url.StartsWith(Desk)); }
        static void Outside(string url) { Uri u; if (Uri.TryCreate(url, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http")) try { Process.Start(u.AbsoluteUri); } catch (Exception e) { Log.Write("tv link: " + e.GetType().Name); } }

        /* ---- the strip, the list, and what is shown while there is no picture ---- */
        Rectangle Free { get { int x = Shown ? Side : 0; return new Rectangle(R.X + x, R.Y + Bar, R.Width - x, R.Height - Bar); } }
        bool Bad { get { return state != "" && state != "opening" && state != "ready" && state != "empty"; } }
        void Put(List<Hit> hits, string label, int x, int y, int w, int h, int style, Action go) { hits.Add(new Hit { R = new Rectangle(x, y, w, h), Label = label, Style = style, Do = go }); }
        public override void Lay(List<Hit> hits)
        {
            if (mine == null) return; int y = R.Y + 4, r = R.X + R.Width - 8, cx = Free.X + Free.Width / 2, cy = Free.Y + Free.Height / 2 + 62; Put(hits, "YTCH", R.X + 8, y, 58, 24, 0, () => Pick(false)); Put(hits, "MY CHANNELS", R.X + 72, y, 104, 24, 0, () => Pick(true));
            if (mini != null) { Put(hits, "BRING IT BACK", cx - 70, cy, 140, 32, 1, Home_); } else if (state == "ready") Put(hits, "MINI", r -= 50, y, 48, 24, 0, Shrink);
            if (own)
            {
                Put(hits, "ADD LINK", r -= 82, y, 82, 24, 0, Add); if (gone != null) Put(hits, "UNDO", r -= 62, y, 56, 24, 1, Undo); else if (mine.Count > 0) Put(hits, "REMOVE", r -= 72, y, 66, 24, 0, Remove);
                if (mine.Count > 0) { Put(hits, "LIST", R.X + 188, y, 48, 24, 0, List); Put(hits, "next", R.X + 268, y, 24, 24, 0, () => Tune(ch + 1)); Put(hits, "last", R.X + 242, y, 24, 24, 0, () => Tune(ch - 1)); }
                if (Shown) for (int i = 0; i < mine.Count; i++) { int n = i, top = R.Y + Bar + 4 + i * Row - scroll; if (top >= R.Y + Bar && top + Row <= R.Y + R.Height) Put(hits, "ch" + i, R.X + 4, top, Side - 8, Row - 2, 0, () => Tune(n)); }
            }
            if (mini != null) return; if (state == "empty") Put(hits, "PASTE LINK", cx - 60, cy, 120, 32, 1, Add); if (!Bad) return;
            if (offer == "") Put(hits, "TRY AGAIN", cx - 60, cy, 120, 32, 1, () => Open(again, false)); else { Put(hits, "TRY AGAIN", cx - 128, cy, 120, 32, 0, () => Open(again, false)); Put(hits, offer, cx + 4, cy, 150, 32, 1, () => { if (offer == "PLAY ITS VIDEOS") Open(false, true); else Outside(mine[ch].Url); }); }
        }
        void Step_(Graphics g, string label, bool up) { Hit h = Host.Find(label); if (h == null) return; Color c = Host.Hot(h) ? He.T.Accent : He.T.Fg2; int x = h.R.X + 8, y = h.R.Y + 10; for (int i = 0; i < 5; i++) He.Fill(g, c, x + 4 - (up ? i : 4 - i), y + i, 1 + 2 * (up ? i : 4 - i), 1); }
        public override void Draw(Graphics g)
        {
            if (mine == null) return; Skin t = He.T; He.Fill(g, t.Muted, R.X, R.Y, R.Width, Bar); Rectangle f = Free;
            foreach (string s in new[] { "YTCH", "MY CHANNELS", "LIST", "ADD LINK", "REMOVE", "UNDO", "MINI" })
            {
                Hit h = Host.Find(s); if (h == null) continue; if (h.Style == 1) { Host.Btn(g, h); continue; } bool lit = s == "YTCH" ? !own : s == "MY CHANNELS" ? own : s == "LIST" && list;
                Ink.Text(g, s, He.SmallB, Host.Hot(h) ? t.Accent : lit ? t.Fg : t.Fg2, h.R.X + (h.R.Width - He.Width(s, He.SmallB)) / 2, h.R.Y + 5); if (lit) He.Fill(g, t.Accent, h.R.X + 6, R.Y + Bar - 2, h.R.Width - 12, 2);
            }
            Step_(g, "last", false); Step_(g, "next", true); Hit last = Host.Find("UNDO") ?? Host.Find("REMOVE") ?? Host.Find("ADD LINK") ?? Host.Find("MINI"); float x = R.X + (own ? mine.Count > 0 ? 302 : 190 : 190), room = (last == null ? R.X + R.Width : last.R.X) - x - 10;
            if (note != "") Ink.Text(g, He.Fit(note, He.Small, room), He.Small, t.Fg, x, R.Y + 9); else if (own && mine.Count > 0) { string n = (ch + 1).ToString("00"); Ink.Text(g, n, He.SmallB, t.Accent, x, R.Y + 9); Ink.Text(g, He.Fit(mine[ch].Name, He.Small, room - 24), He.Small, t.Fg, x + 24, R.Y + 9); }
            if (Shown)
            {
                He.Fill(g, t.Surface, R.X, R.Y + Bar, Side, R.Height - Bar); He.Fill(g, t.Border, R.X + Side - 1, R.Y + Bar, 1, R.Height - Bar);
                for (int i = 0; i < mine.Count; i++) { Hit h = Host.Find("ch" + i); if (h == null) continue; bool lit = i == ch; if (lit || Host.Hot(h)) He.Fill(g, t.Muted, h.R.X, h.R.Y, h.R.Width, h.R.Height); if (lit) He.Fill(g, t.Accent, h.R.X, h.R.Y, 2, h.R.Height); Ink.Text(g, (i + 1).ToString("00"), He.SmallB, lit ? t.Accent : t.Fg3, h.R.X + 10, h.R.Y + 9); Ink.Text(g, He.Fit(mine[i].Name, He.Small, h.R.Width - 44), He.Small, lit || Host.Hot(h) ? t.Fg : t.Fg2, h.R.X + 36, h.R.Y + 9); }
            }
            if (state == "ready" && mini == null) return; bool bad = Bad && mini == null; Rectangle set = new Rectangle(f.X + f.Width / 2 - 130, f.Y + f.Height / 2 - 130, 260, 146);
            He.Box(g, set, t.Surface, t.Strong); Rectangle b = set; b.Inflate(6, 6); He.Brackets(g, b, bad ? t.Tension : t.Accent, 16);
            // A picture tube warming up: one line that opens to scan lines.
            double u = mini != null ? 1 : state != "opening" ? 0 : He.Quart(time / 1.4 % 1); int half = (int)(u * (set.Height / 2 - 8)); for (int y = -half; y <= half; y += 4) He.Fill(g, He.A(bad ? t.Tension : t.Accent, 0.5 - 0.4 * Math.Abs(y) / (half + 1.0)), set.X + 10, set.Y + set.Height / 2 + y, set.Width - 20, 1);
            string say = He.Fit(mini != null ? "Playing in the corner" : bad ? state : state == "empty" ? "Copy a YouTube livestream link" : own && mine.Count > 0 ? "Tuning in to " + mine[ch].Name : "Tuning in", He.Name, f.Width - 24); Ink.Text(g, say, He.Name, bad ? t.Fg : t.Fg2, f.X + (f.Width - He.Width(say, He.Name)) / 2, set.Bottom + 18);
            foreach (string s in new[] { "PASTE LINK", "TRY AGAIN", "PLAY ITS VIDEOS", "OPEN ON YOUTUBE", "BRING IT BACK" }) { Hit h = Host.Find(s); if (h != null) Host.Btn(g, h); }
        }
        public override void Demo(string s)
        {
            time = 0.5; own = s != "error" && s != "opening"; list = s.StartsWith("list"); mine = new List<Station>(); if (s != "empty") foreach (string n in new[] { "The World Right Now", "Claude", "Harbour Camera", "Cozy Fireplace", "A channel with quite a long name here" }) mine.Add(new Station { Name = n, Kind = "video", Id = "4t4AQ15yj1M", Owner = "UCSJ4gkVC6NrvII8umztf0Ow" });
            state = s == "error" ? "ytch.tv does not answer. Check your connection." : s == "empty" ? "empty" : s == "off" ? "Harbour Camera is not live right now." : "opening"; if (s == "off") { ch = 2; offer = "PLAY ITS VIDEOS"; }
        }
        public static void Tests(Action<string, bool> Is) { Is("tv: the own player page opens inside", Ours(Desk + "?v=x") && !Ours("https://io.github.richiedevon53.vizor.evil.com/")); Is("tv: only ytch.tv opens inside", Ours("https://ytch.tv/x") && !Ours("http://ytch.tv/") && !Ours("https://ytch.tv.evil.com/") && !Ours("https://www.youtube.com/watch") && !Ours("file:///c:/x")); }
    }
}
