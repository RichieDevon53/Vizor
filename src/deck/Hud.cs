using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Vizor.Deck
{
    class Hit { public Rectangle R; public Action Do; public string Label = "", Name = "", Role = "", State = ""; public int Style; public bool Off, NoFocus; public List<string> Lines; public object Tag; }

    // V005: custom-drawn controls exposed to UI Automation / MSAA with name, role, state and screen bounds.
    class HitAccess : AccessibleObject
    {
        readonly PixelForm owner; readonly Hit hit;
        public HitAccess(PixelForm owner, Hit hit) { this.owner = owner; this.hit = hit; }
        public override string Name { get { return string.IsNullOrEmpty(hit.Name) ? hit.Label : hit.Name; } set { } }
        public override string Description { get { return hit.Label ?? ""; } }
        public override AccessibleRole Role
        {
            get
            {
                string r = (hit.Role ?? "").Trim().ToLowerInvariant();
                if (r == "tab") return AccessibleRole.PageTab;
                if (r == "listitem") return AccessibleRole.ListItem;
                if (r == "checkbox") return AccessibleRole.CheckButton;
                if (r == "text") return AccessibleRole.StaticText;
                if (r == "link") return AccessibleRole.Link;
                if (r == "radiobutton") return AccessibleRole.RadioButton;
                return AccessibleRole.PushButton;
            }
        }
        public override AccessibleStates State
        {
            get
            {
                AccessibleStates s = AccessibleStates.Focusable;
                if (hit.Off) s |= AccessibleStates.Unavailable;
                if (owner.AccessFocus == hit) s |= AccessibleStates.Focused;
                foreach (string part in (hit.State ?? "").Split(','))
                {
                    string k = part.Trim().ToLowerInvariant();
                    if (k == "selected") s |= AccessibleStates.Selected;
                    else if (k == "expanded") s |= AccessibleStates.Expanded;
                    else if (k == "collapsed") s |= AccessibleStates.Collapsed;
                    else if (k == "checked") s |= AccessibleStates.Checked;
                    else if (k == "pressed") s |= AccessibleStates.Pressed;
                    else if (k == "unavailable" || k == "disabled") s |= AccessibleStates.Unavailable;
                }
                return s;
            }
        }
        public override Rectangle Bounds { get { return owner.ScreenRect(hit.R); } }
        public override string DefaultAction { get { return Role == AccessibleRole.CheckButton ? "Toggle" : "Press"; } }
        public override void DoDefaultAction() { owner.ActivateHit(hit); }
    }

    // Borderless, always on top. Unless it has to be typed in, it never takes the keyboard from the app in front.
    abstract class PixelForm : Form
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint how);
        public static int K = 1;                 // whole-number zoom on high-DPI screens
        public static bool Motion = true;
        public static bool Hidden = true;        // left out of screen sharing, recordings and screenshots
        protected readonly List<Hit> Hits = new List<Hit>();
        protected Hit Over, Down;
        protected int Frame;
        public int W, H; string shape = "";

        protected PixelForm()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None; DoubleBuffered = true; BackColor = He.T.Bg; Text = "Vizor";
        }
        public bool Shield() { return SetWindowDisplayAffinity(Handle, Hidden ? 0x11u : 0u); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Shield(); }
        protected virtual bool Typed { get { return false; } }
        protected override bool ShowWithoutActivation { get { return !Typed; } }
        protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle |= (Typed ? 0 : 0x08000000) | 0x80 | 0x8; return c; } }
        protected override AccessibleObject CreateAccessibilityInstance() { return new DeckAccess(this); }
        // WinForms only accepts a ControlAccessibleObject subclass from Control.AccessibilityObject.
        class DeckAccess : Control.ControlAccessibleObject
        {
            readonly PixelForm owner;
            public DeckAccess(PixelForm owner) : base(owner) { this.owner = owner; }
            public override string Name { get { return string.IsNullOrEmpty(owner.Text) ? "Vizor" : owner.Text; } set { } }
            public override AccessibleRole Role { get { return AccessibleRole.Window; } }
            public override Rectangle Bounds { get { return owner.Bounds; } }
            public override int GetChildCount() { return owner.ActionHits.Count; }
            public override AccessibleObject GetChild(int index) { List<Hit> l = owner.ActionHits; return index >= 0 && index < l.Count ? new HitAccess(owner, l[index]) : null; }
        }
        internal List<Hit> ActionHits { get { return Hits.Where(h => h.Do != null).ToList(); } }
        internal virtual Hit AccessFocus { get { return null; } }
        internal void ActivateHit(Hit h) { if (h != null && !h.Off && h.Do != null) h.Do(); }
        internal Rectangle ScreenRect(Rectangle r)
        {
            Rectangle scaled = new Rectangle(r.X * K, r.Y * K, r.Width * K, r.Height * K);
            try { if (IsHandleCreated) return RectangleToScreen(scaled); } catch { }
            return new Rectangle(Left + scaled.X, Top + scaled.Y, scaled.Width, scaled.Height);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21 && !Typed) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE -> MA_NOACTIVATE
            base.WndProc(ref m);
        }
        protected void SetSize(int w, int h)
        {
            string key = w + "x" + h + He.Key; if (key == shape) return;
            shape = key; W = w; H = h; ClientSize = new Size(w * K, h * K); BackColor = He.T.Bg;
            Region old = Region; Region = He.Shape(w, h, K); if (old != null) old.Dispose();
        }
        // A page that draws on several threads waits for them, and Windows uses that wait to deliver a new size and even another paint. Two at once would swap the
        // pictures under the first one, so the second waits its turn. An error must not get out of here: WinForms would show a white window with a red cross for good.
        class Faulty : PixelForm { public int Drawn, Deep; public bool Bad = true; public override void Draw(Graphics g) { Drawn++; if (Bad) throw new InvalidOperationException(); using (Bitmap b = new Bitmap(4, 4)) using (Graphics q = Graphics.FromImage(b)) { int n = Drawn; OnPaint(new PaintEventArgs(q, new Rectangle(0, 0, 4, 4))); Deep = Drawn - n; } } }
        public static void TestPaint(Action<string, bool> Is)
        {
            using (Faulty f = new Faulty()) using (Bitmap b = new Bitmap(40, 40)) using (Graphics g = Graphics.FromImage(b))
            {
                PaintEventArgs e = new PaintEventArgs(g, new Rectangle(0, 0, 40, 40)); bool quiet = true; try { f.OnPaint(e); } catch (Exception) { quiet = false; } Color c = b.GetPixel(20, 20); Is("paint: an error on a page stays inside, no red cross", quiet && f.failed == 1 && c.ToArgb() == He.T.Bg.ToArgb()); f.Bad = false; f.OnPaint(e); Is("paint: the next picture is drawn as usual", f.Drawn == 2 && f.failed == 0); Is("paint: a second paint waits for the first", f.Deep == 0 && !f.painting);
            }
        }
        bool painting, late; int failed; string fault = "";
        protected override void OnPaint(PaintEventArgs e)
        {
            if (painting) { late = true; return; } painting = true; GraphicsState st = e.Graphics.Save();
            try { if (K != 1) e.Graphics.ScaleTransform(K, K); Px.Prep(e.Graphics); Draw(e.Graphics); failed = 0; }
            catch (Exception x)
            {
                failed++; Exception i = x is AggregateException && x.InnerException != null ? x.InnerException : x; string s = i.GetType().Name + " " + string.Join(" < ", (i.StackTrace ?? "").Split('\n').Take(5).Select(l => l.Trim()).ToArray()); if (s != fault) Log.Write("paint " + Text + ": " + (fault = s));
                try { e.Graphics.Restore(st); e.Graphics.ResetClip(); e.Graphics.Clear(He.T.Bg); if (failed > 3) He.Text(e.Graphics, "This page could not be drawn. Try another size or page.", He.Prose, He.T.Fg2, 20, 60); } catch (Exception) { }
            }
            finally { painting = false; }
            if ((late || failed > 0 && failed <= 3) && IsHandleCreated) BeginInvoke((Action)Invalidate); late = false;
        }
        public abstract void Draw(Graphics g);
        // Rebuilding while a button is held must not lose the click: carry hover and press over to the same button.
        protected void Fresh(Action fill)
        {
            Hit o = Over, d = Down; Hits.Clear(); fill();
            Over = Same(o); Down = Same(d);
        }
        // Only the same control carries a hover or a press across a rebuild: the same rectangle and words could now belong to another item.
        Hit Same(Hit h) { return h == null ? null : Hits.FirstOrDefault(x => Equals(x.Tag, h.Tag) && x.R == h.R && x.Label == h.Label && (x.Lines == null) == (h.Lines == null) && (x.Lines == null || x.Lines.SequenceEqual(h.Lines))); }
        protected virtual Hit At(Point p) { p = new Point(p.X / K, p.Y / K); return Hits.LastOrDefault(h => h.R.Contains(p)); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            Hit h = At(e.Location);
            if (h != Over) { Over = h; Cursor = h != null && !h.Off ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { Over = null; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Down = At(e.Location); Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            Hit d = Down; Down = null; Invalidate();
            if (e.Button == MouseButtons.Left && d != null && !d.Off && At(e.Location) == d) d.Do();
            base.OnMouseUp(e);
        }
        protected void Button(Graphics g, Hit h)
        {
            Skin t = He.T; Rectangle r = h.R; bool press = Down == h && Over == h && !h.Off, hot = Over == h && !h.Off;
            if (h.Lines != null)
            {
                He.Box(g, r, hot ? t.Focus : t.Surface, hot ? t.Accent : t.Border); if (hot) He.Fill(g, t.Accent, r.X, r.Y, 2, r.Height);
                He.Text(g, h.Style.ToString("00"), He.SmallB, h.Off ? t.Fg3 : t.Accent, r.X + 11, r.Y + 9);
                for (int i = 0; i < h.Lines.Count; i++) He.Text(g, h.Lines[i], He.Prose, h.Off ? t.Fg3 : hot ? t.Fg : t.Fg2, r.X + 38, r.Y + 7 + i * 17);
                return;
            }
            bool main = h.Style == 1 && !h.Off, warn = h.Style == 2 && !h.Off;
            Color bg = main ? (hot ? He.Mix(t.Accent, Color.White, press ? 0 : 0.25) : t.Accent) : warn ? (press ? t.Bg : t.Muted) : (press ? t.Muted : t.Surface);
            Color edge = main ? t.Accent : warn ? (hot ? t.Tension : He.Mix(t.Border, t.Tension, 0.45)) : hot ? t.Accent : h.Off ? t.Border : t.Strong;
            Color fg = main ? t.Invert : h.Off ? t.Fg3 : warn ? (hot ? t.Tension : t.Fg2) : t.Fg;
            He.Box(g, r, bg, edge);
            He.Text(g, h.Label, He.MonoB, fg, r.X + (int)((r.Width - He.Width(h.Label, He.MonoB)) / 2), r.Y + (r.Height - 16) / 2);
            if (hot && r.Height > 26) { Rectangle b = r; b.Inflate(3, 3); He.Brackets(g, b, He.A(warn ? t.Tension : t.Accent, 0.84), 6); }
        }
    }

    // One line of the scrolling tabs. Colours are picked when drawing, so a theme change needs no rebuild.
    class Row { public string Text = "", Time = "", Right = "", Glyph = "", Tone = "2", Btn = "", Btn2 = ""; public Font F; public int X = 14, H = 18; public bool Dot, Rule, Chip; public string Art = ""; public int Shot = -1; public double Meter = -1; public int MX = 14, MW; public List<double> Bars; public Action Do, Do2; public object Tag; }

    // V038: service targets the user configured. A small json file under ConfigStore.DataDir.
    static class ServiceTargetStore
    {
        public static List<ServiceTarget> Load(string file)
        {
            List<ServiceTarget> list = new List<ServiceTarget>();
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return list;
            try
            {
                Dictionary<string, object> root = J.Obj(File.ReadAllText(file, Encoding.UTF8));
                object raw = root == null ? null : J.Get(root, "targets");
                if (raw == null || raw is string || raw is Dictionary<string, object> || !(raw is System.Collections.IEnumerable)) throw new FormatException("no targets list");
                foreach (object o in J.List(raw))
                {
                    if (!(o is Dictionary<string, object>)) continue;
                    ServiceTarget t = new ServiceTarget();
                    t.Id = J.Str(o, "id"); t.Label = J.Str(o, "label"); t.Kind = J.Str(o, "kind"); t.Endpoint = J.Str(o, "endpoint");
                    if (t.Kind == "") t.Kind = "localhost";
                    int timeout = (int)J.Num(o, "timeout_ms"); t.TimeoutMs = timeout > 0 ? timeout : 3000;
                    t.MaxRetries = J.Get(o, "max_retries") == null ? 2 : (int)J.Num(o, "max_retries");
                    if (t.Id != "") list.Add(t);
                }
            }
            catch (Exception)
            {
                list.Clear();
                try
                {
                    string backup = file + ".corrupt";
                    if (!File.Exists(backup)) File.Copy(file, backup, true);
                }
                catch { }
            }
            return list;
        }

        public static bool Save(string file, IEnumerable<ServiceTarget> targets)
        {
            if (string.IsNullOrEmpty(file)) return false;
            try
            {
                List<object> list = new List<object>();
                if (targets != null) foreach (ServiceTarget t in targets)
                {
                    if (t == null) continue;
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["id"] = t.Id ?? ""; d["label"] = t.Label ?? ""; d["kind"] = t.Kind ?? ""; d["endpoint"] = t.Endpoint ?? "";
                    d["timeout_ms"] = t.TimeoutMs; d["max_retries"] = t.MaxRetries; list.Add(d);
                }
                Dictionary<string, object> root = new Dictionary<string, object>(); root["targets"] = list;
                string tmp = file + ".tmp";
                File.WriteAllText(tmp, J.Text(root), new UTF8Encoding(false));
                File.Copy(tmp, file, true);
                File.Delete(tmp);
                return true;
            }
            catch (Exception e)
            {
                try { if (File.Exists(file + ".tmp")) File.Delete(file + ".tmp"); } catch { }
                Log.Write("service targets: " + e.GetType().Name);
                return false;
            }
        }
    }

    class Hud : PixelForm
    {
        public const int Wide = Card.Wide; const int MaxRows = 7, HeadH = 34, StripH = 42, TabH = 28, Body = HeliosList.Top, MinBody = 300;
        public static readonly string[] Tabs = { "SESSIONS", "TODAY", "MOM", "JOBS", "USAGE" };
        readonly HeliosList field = new HeliosList(); DateTime last = DateTime.Now;
        readonly List<Hit> tabOrder = new List<Hit>(); string focusId = ""; bool focusLost;   // focusLost: the focused control went away, so the next Enter was not meant for anything else
        public Hit KeyboardFocus { get { return focusId == "" ? null : tabOrder.FirstOrDefault(h => HitId(h) == focusId && Hits.Contains(h)); } }
        internal override Hit AccessFocus { get { return KeyboardFocus; } }
        static string HitId(Hit h)
        {
            if (h == null) return "";
            Sess s = h.Tag as Sess; if (s != null) return "s:" + s.Id;
            if (h.Tag == null || h.Tag is Row) return "l:" + h.Label;
            return "t:" + h.Tag + (h.Label.StartsWith("row:") ? "" : "|" + h.Label);   // OPEN and DISMISS share a row; the words of a whole row may change
        }
        public List<HeliosList.Section> Sections { get { return field.Sections; } }
        // V013: canonical repo key. Sessions with no cwd never join a guessed repo.
        public static string ProjectKey(Sess s)
        {
            if (s == null || string.IsNullOrEmpty((s.Cwd ?? "").Trim())) return "";
            string p = !string.IsNullOrEmpty((s.Repo ?? "").Trim()) ? s.Repo : s.Cwd;
            return Folders.Clean(p).ToLowerInvariant();
        }
        public static string ProjectLabel(Sess s)
        {
            if (s == null || string.IsNullOrEmpty((s.Cwd ?? "").Trim())) return "No project";
            string p = !string.IsNullOrEmpty((s.Repo ?? "").Trim()) ? s.Repo : s.Cwd;
            return Folders.Clean(p);
        }
        public Gateway Gw; public Iris Ir; public Quota Quota = new Quota(null); public Net Net = new Net(""); public Queue Line = new Queue(""); public Focus Time = new Focus(); public Action FocusMenu = delegate { }; public bool Calm; public int Held; public Action NewTask = delegate { }, LineMenu = delegate { }; public bool Collapsed; public int Tab;
        public Action NextTheme = delegate { }, ToggleSound = delegate { }, Ask = delegate { }, Settings = delegate { }, Lounge = delegate { }, Moved = delegate { }, Relayout = delegate { }, PickDevice = delegate { };
        public Action Needs = delegate { }; Rectangle pillAt; bool Asked { get { return Gw.T.Needs().Count > 0; } }
        public Action<Sess> Picked = delegate { }; public Action<string> Open = delegate { };
        public HeldInbox Inbox; public NotificationRules Rules = new NotificationRules();
        public ServiceMonitor Services = new ServiceMonitor();
        public List<UsageReport> UsageReports = new List<UsageReport>();
        public List<string> RuleProjects = new List<string>();
        public Action HeldChanged = delegate { }, RulesChanged = delegate { }, ServicesChanged = delegate { };
        public Action<HeldNotice> OpenHeld = delegate { };
        // V034/V035: MoM action source chips and the local timeline search view.
        public static readonly string[] TimelineSources = { "all", "iris", "meetings", "sessions" };
        public const int TimelineTop = 104;
        public TimelineQuery TimelineQuery = new TimelineQuery();
        public TimelineResult TimelineResult;
        public string TimelineState = "idle";   // idle | loading | ready | empty | error
        public string TimelineError = "";
        public bool TimelineOpen;
        public Func<string, List<Sess>, TimelineQuery, TimelineResult> TimelineSearch = (root, sessions, query) => Recall.SearchTimeline(root, sessions, query);
        readonly object timelineLock = new object();
        int timelineGen;
        TextBox timelineBox;
        readonly Dictionary<string, bool> ruleExpanded = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool serviceAddOpen; string serviceLabel = "", serviceKind = "localhost", serviceEndpoint = "", serviceAddError = "", serviceRemoveId = "";
        TextBox svcLabelBox, svcKindBox, svcEndpointBox; int svcFocus = -1;
        DateTime servicesDue = DateTime.MinValue; bool servicesBusy; const int ServiceEverySeconds = 15;
        readonly Timer clock = new Timer(); readonly HashSet<string> shown = new HashSet<string>();
        public int AnchorX = int.MinValue, AnchorY; public bool FromBottom = true;  // AnchorY is the edge that stays put
        Point grab; bool dragging, moved; List<Row> rows = new List<Row>(); double scroll, scrollTo;

        public Hud(Gateway gw, Iris ir) { Gw = gw; Ir = ir; field.Pace = gw.T.Pace; field.Clash = gw.T.Clash; field.Grouped = true; Tallest = ScreenRoom; clock.Interval = 140; clock.Tick += delegate { Frame++; Animate(); }; Build(); }
        protected override bool Typed { get { return TimelineOpen || serviceAddOpen; } }

        // Fast frames only while something moves; sparks need about 30 fps, a sleeping list needs none.
        void Animate()
        {
            DateTime now = DateTime.Now; double dt = Math.Min(0.1, (now - last).TotalSeconds); last = now;
            if (Collapsed) { clock.Interval = 250; Invalidate(); return; }
            if (Tab != 0)
            {
                if (Tab == 3 && Visible && !Collapsed && Services != null && Services.Targets.Count > 0 && !servicesBusy && now >= servicesDue) { servicesDue = now.AddSeconds(ServiceEverySeconds); StartServiceChecks(); }
                double was = scroll; scrollTo = Math.Max(0, Math.Min(scrollTo, Reach)); scroll = Motion ? He.Ease(scroll, scrollTo, 17, dt) : scrollTo; if (Math.Abs(scroll - scrollTo) < 0.5) scroll = scrollTo;
                bool glide = scroll != was; clock.Interval = glide ? 15 : 200; if (glide) Fresh(Lay); bool pic = Motion && rows.Any(r => r.Art != ""); if (pic && !glide) clock.Interval = 100; if (glide || pic || Frame % 5 == 0) Invalidate(); return;
            }
            List<Sess> list = List().Take(MaxRows).ToList(); Point m = PointToClient(Cursor.Position);
            bool inside = !dragging && ClientRectangle.Contains(m) && m.Y > Body * K && m.Y < (H - HeliosList.Foot - HeliosList.Bar) * K;
            field.Step(list, new PointF(m.X / (float)K, m.Y / (float)K), inside, Motion ? dt : 10); Fresh(Lay);
            bool live = Motion && list.Any(s => s.Active), art = list.Count == 0 && Motion; clock.Interval = field.Busy ? 15 : live ? 45 : art ? 100 : 200;
            if (field.Busy || live || art || Frame % 5 == 0) Invalidate();
        }
        public void Settle(float x, float y, bool inside)
        {
            field.Settle(); List<Sess> l = List().Take(MaxRows).ToList(); for (int i = 0; i < 3; i++) field.Step(l, new PointF(x, y), inside, 10); Fresh(Lay);
        }
        public void ScrollTo(double y) { scroll = scrollTo = Math.Max(0, Math.Min(y, Reach)); Fresh(Lay); Invalidate(); }

        int View { get { return H - Body - HeliosList.Foot; } }
        double Reach { get { return Math.Max(0, rows.Sum(r => r.H) + 16 - View); } }
        List<Sess> List() { return Gw.T.Visible(Tracker.Unix(DateTime.UtcNow)); }

        void Lay()
        {
            if (Asked && pillAt.Width > 0) Hits.Add(new Hit { R = pillAt, Label = "needs", Name = "What needs you", Role = "button", Do = delegate { Needs(); } });
            if (Collapsed) { HideServiceFields(); PlaceTimelineBox(); return; }
            if (Tab == 0)
            {
                int by = H - HeliosList.Foot - 34;
                Hits.Add(new Hit { R = new Rectangle(14, by, 100, 26), Label = "NEW TASK", Name = "New task", Role = "button", Do = delegate { NewTask(); } });
                Hits.Add(new Hit { R = new Rectangle(122, by, Time.State == "" ? 72 : 130, 26), Label = "FOCUS", Name = Time.State == "" ? "Focus" : "Focus" + ((Time.Goal ?? "").Trim() == "" ? "" : " " + Time.Goal.Trim()) + " " + Time.State + " " + Time.Left(DateTime.Now), Role = "button", State = Time.State != "" ? "pressed" : "", Do = delegate { FocusMenu(); } });
                int left = Line.Waiting.Count + (Line.Now != null ? 1 : 0); string word = "QUEUE " + left + (Line.Paused ? ", PAUSED" : ""); int qw = (int)He.Width(word, He.MonoB) + 20;
                if (left > 0) Hits.Add(new Hit { R = new Rectangle(W - 14 - qw, by, qw, 26), Label = word, Name = "Queue, " + left + (left == 1 ? " task" : " tasks") + (Line.Paused ? ", paused" : ""), Role = "button", Do = delegate { LineMenu(); } });
            }
            if (Tab == 0)
            {
                if (field.Grouped)
                {
                    foreach (HeliosList.Section sec in field.Sections)
                    {
                        string gkey = sec.Key; bool col = sec.Collapsed;
                        Hits.Add(new Hit
                        {
                            R = sec.HeaderBounds(W), Label = "group:" + sec.Key, Tag = "group:" + sec.Key,
                            Name = "Project " + sec.Label + ", " + sec.Working + " working, " + sec.Waiting + " waiting, " + sec.Failed + " failed",
                            Role = "button", State = col ? "collapsed" : "expanded", Do = delegate { ToggleSection(gkey); }
                        });
                    }
                }
                List<Sess> vis = field.Grouped ? new List<Sess>(field.Shown) : List().Take(MaxRows).ToList();
                foreach (Sess s in vis)
                {
                    Sess k = s;
                    string state = s.Status == "waiting" ? "waiting" : s.Active ? "working" : s.Unseen ? "finished" : "idle";
                    Hits.Add(new Hit
                    {
                        R = field.Bounds(s.Id, W), Label = s.Id, Tag = s,
                        Name = "Session " + Tracker.Name(s) + ", " + state + (string.IsNullOrEmpty(s.Cwd) ? ", no project" : ", " + Folders.Short(s.Cwd)),
                        Role = "listitem", State = field.Selected == s.Id ? "selected" : "",
                        Do = delegate { Choose(k); }
                    });
                }
                if (vis.Count > 0)
                {
                    Rectangle pb = field.PreviewBounds(vis.Count, W);
                    Sess target = vis.FirstOrDefault(x => x.Id == field.Focus) ?? vis[0];
                    if (!pb.IsEmpty) Hits.Add(new Hit { R = pb, Label = "preview", Tag = "preview:" + target.Id, Name = "Session details", Role = "button", NoFocus = true, Do = delegate { Choose(target); } });
                }
            }
            else
            {
                int top = Body + (TimelineOpen ? TimelineTop : 0);
                int y = Body + 8 - (int)scroll; Rectangle view = new Rectangle(0, top, W, Math.Max(0, View - (top - Body)));
                foreach (Row r in rows)
                {
                    int right = W - 16;
                    object tag = r.Tag ?? (object)r;   // who this row is, so a scrolled or reordered list cannot hand the click to another item
                    if (r.Btn != "")
                    {
                        int bw = (int)He.Width(r.Btn, He.MonoB) + 18;
                        Rectangle b = new Rectangle(right - bw, y, bw, 22);
                        Rectangle seen = Rectangle.Intersect(b, view);
                        if (r.Do != null && seen.Height > 8) Hits.Add(new Hit { R = seen, Label = r.Btn, Name = (r.Btn + " " + r.Text).Trim(), Role = "button", Tag = tag, Do = r.Do });
                        right -= bw + 6;
                    }
                    if (r.Btn2 != "")
                    {
                        int bw2 = (int)He.Width(r.Btn2, He.MonoB) + 18;
                        Rectangle b2 = new Rectangle(right - bw2, y, bw2, 22);
                        Rectangle seen2 = Rectangle.Intersect(b2, view);
                        if (r.Do2 != null && seen2.Height > 8) Hits.Add(new Hit { R = seen2, Label = r.Btn2, Name = (r.Btn2 + " " + r.Text).Trim(), Role = "button", Tag = tag, Do = r.Do2 });
                        right -= bw2 + 6;
                    }
                    if (r.Do != null && r.Btn == "" && r.Btn2 == "")
                    {
                        Rectangle b = new Rectangle(8, y, W - 20, r.H);
                        Rectangle seen = Rectangle.Intersect(b, view);
                        if (seen.Height > 8) Hits.Add(new Hit { R = seen, Label = "row:" + r.Btn + r.Text, Name = string.IsNullOrEmpty(r.Text) ? "Open row" : r.Text.Trim(), Role = "button", Tag = tag, Do = r.Do });
                    }
                    y += r.H;
                }
                PlaceServiceFields();
                if (TimelineOpen && (Tab == 1 || Tab == 2)) LayTimelineChrome();
            }
            if (Ir.Known) LayStrip();
            for (int i = 0; i < Tabs.Length; i++) { int n = i; Hits.Add(new Hit { R = TabAt(i), Label = "tab" + i, Name = Tabs[i], Role = "tab", State = i == Tab ? "selected" : "", Do = delegate { Go(n); } }); }
            int w = (int)He.Width(He.T.Label.ToUpperInvariant(), He.Small) + 28, f = H - 25;
            Hits.Add(new Hit { R = new Rectangle(W - 14 - w, f, w, 18), Label = "theme", Name = "Theme " + He.T.Label, Role = "button", Do = delegate { NextTheme(); } });
            Hits.Add(new Hit { R = new Rectangle(W - 20 - w - 46, f, 46, 18), Label = "sound", Name = Px.Sound ? "Sound on" : "Sound off", Role = "checkbox", State = Px.Sound ? "checked" : "", Do = delegate { ToggleSound(); } });
            Hits.Add(new Hit { R = new Rectangle(W - 26 - w - 46 - 38, f, 38, 18), Label = "ask", Name = "Ask", Role = "button", Do = delegate { Ask(); } });
            Hits.Add(new Hit { R = new Rectangle(W - 32 - w - 46 - 38 - 38, f, 38, 18), Label = "set", Name = "Settings", Role = "button", Do = delegate { Settings(); } });
            Hits.Add(new Hit { R = new Rectangle(W - 38 - w - 46 - 38 - 38 - 56, f, 56, 18), Label = "lounge", Name = "Lounge", Role = "button", Do = delegate { Lounge(); } });
            BuildTabOrder();
            PlaceTimelineBox();
        }
        void BuildTabOrder()
        {
            tabOrder.Clear(); HashSet<string> once = new HashSet<string>();   // an item over several lines is one stop
            tabOrder.AddRange(Hits.Where(h => h.Do != null && !h.Off && !h.NoFocus && once.Add(HitId(h))));
            tabOrder.Sort(delegate(Hit a, Hit b) { int c = a.R.Y.CompareTo(b.R.Y); return c != 0 ? c : a.R.X.CompareTo(b.R.X); });
            if (focusId != "" && !once.Contains(focusId)) { focusId = ""; focusLost = true; }
        }
        // The widget has no keyboard most of the time, so the click that locks the details also frees them.
        void Choose(Sess k) { if (field.Selected == k.Id) field.ClearSelection(); else field.Select(k.Id); Picked(k); Invalidate(); }
        void Again() { field.Relay(List().Take(MaxRows).ToList()); Fresh(Lay); Invalidate(); }
        void ToggleSection(string key)
        {
            field.ToggleGroup(key); Build();
        }
        void LayStrip()
        {
            int y = HeadH + 8;
            if (Ir.State == "off") Hits.Add(new Hit { R = new Rectangle(W - 14 - 96, y, 96, 26), Label = "START IRIS", Style = 1, Do = Ir.Start });
            if (Ir.State == "off") Hits.Add(new Hit { R = new Rectangle(8, y, W - 14 - 96 - 16, 26), Label = "devices", Do = delegate { PickDevice(); } });
            if (Ir.State == "recording" || Ir.State == "paused")
            {
                Hits.Add(new Hit { R = new Rectangle(W - 14 - 54, y, 54, 26), Label = "STOP", Do = delegate { Ir.Send("stop", null); } });
                bool p = Ir.State == "paused"; Hits.Add(new Hit { R = new Rectangle(W - 14 - 54 - 72, y, 66, 26), Label = p ? "RESUME" : "PAUSE", Style = p ? 1 : 0, Do = delegate { Ir.Send(p ? "resume" : "pause", null); } });
                Hits.Add(new Hit { R = new Rectangle(8, y, W - 14 - 54 - 72 - 16, 26), Label = "devices", Do = delegate { PickDevice(); } });
            }
        }
        Rectangle TabAt(int i) { int w = (W - 16) / Tabs.Length; return new Rectangle(8 + i * w, HeadH + StripH, w, TabH); }
        public void Go(int tab)
        {
            if (tab == Tab) return;
            bool hadServiceForm = serviceAddOpen;
            if (tab != 3) { serviceRemoveId = ""; if (serviceAddOpen) { serviceAddOpen = false; serviceAddError = ""; HideServiceFields(); } }
            Tab = tab;
            if (((tab != 1 && tab != 2 && TimelineOpen) || (hadServiceForm && tab != 3))) { TimelineOpen = false; HideTimelineBox(); lock (timelineLock) timelineGen++; if (IsHandleCreated) { try { RecreateHandle(); } catch { } } }   // give the keyboard back, as CLOSE does
            scroll = scrollTo = 0; clock.Interval = 15; Build(); Moved();
        }

        /* ---- V035: local timeline search, offline and read-only ---- */
        public static string NormalizeTimelineSource(string source)
        {
            string s = (source ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < TimelineSources.Length; i++) if (TimelineSources[i] == s) return s;
            return "all";
        }
        public string TimelineScopeText
        {
            get
            {
                if (TimelineQuery == null) TimelineQuery = new TimelineQuery();
                string source = NormalizeTimelineSource(TimelineQuery.Source);
                return "Local only \u00b7 " + source + " \u00b7 " + (TimelineQuery.IncludePrivate ? "private included" : "private excluded");
            }
        }
        public static string TimelineDateLabel(TimelineQuery q)
        {
            if (q == null) return "any";
            DateTime today = DateTime.Today;
            if (q.From == DateTime.MinValue && q.To == DateTime.MinValue) return "any";
            if (q.From.Date == today && (q.To == DateTime.MinValue || q.To.Date == today)) return "today";
            if (q.From.Date == today.AddDays(-6) && q.To.Date == today) return "7 days";
            if (q.From.Date == today.AddDays(-29) && q.To.Date == today) return "30 days";
            if (q.From != DateTime.MinValue && q.To != DateTime.MinValue && q.From.Date == q.To.Date)
                return q.From.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
            if (q.From != DateTime.MinValue && q.To != DateTime.MinValue)
                return q.From.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture) + "-" + q.To.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
            return q.From != DateTime.MinValue ? "since " + q.From.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture) : "until " + q.To.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
        }
        public string TimelineProjectLabel()
        {
            if (TimelineQuery == null || string.IsNullOrWhiteSpace(TimelineQuery.Project)) return "any";
            string p = TimelineQuery.Project.Trim();
            string s = Folders.Short(p);
            return s == "" || s == "unknown" ? p : s;
        }
        public List<string> TimelineProjectChoices()
        {
            List<string> list = new List<string>();
            if (Gw != null && Gw.T != null)
                foreach (Sess s in Gw.T.All.Values)
                {
                    if (s == null) continue;
                    string p = !string.IsNullOrEmpty(s.Repo) ? s.Repo : (s.Cwd ?? "");
                    p = Folders.Clean(p);
                    if (p == "" || Folders.Common(p)) continue;
                    if (!list.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase))) list.Add(p);
                }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }
        public void ApplyTimelineDate(string range)
        {
            if (TimelineQuery == null) TimelineQuery = new TimelineQuery();
            string r = (range ?? "").Trim().ToLowerInvariant();
            DateTime today = DateTime.Today;
            if (r == "" || r == "any" || r == "all") { TimelineQuery.From = DateTime.MinValue; TimelineQuery.To = DateTime.MinValue; return; }
            if (r == "today" || r == "1d") { TimelineQuery.From = today; TimelineQuery.To = today; return; }
            if (r == "7d" || r == "7 days" || r == "week") { TimelineQuery.From = today.AddDays(-6); TimelineQuery.To = today; return; }
            if (r == "30d" || r == "30 days" || r == "month") { TimelineQuery.From = today.AddDays(-29); TimelineQuery.To = today; return; }
            DateTime d;
            if (DateTime.TryParse(r, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)) { TimelineQuery.From = d.Date; TimelineQuery.To = d.Date; return; }
            TimelineQuery.From = DateTime.MinValue; TimelineQuery.To = DateTime.MinValue;
        }
        public void CycleTimelineDate()
        {
            if (TimelineQuery == null) TimelineQuery = new TimelineQuery();
            string lab = TimelineDateLabel(TimelineQuery);
            string next = lab == "any" ? "today" : lab == "today" ? "7d" : lab == "7 days" ? "30d" : "any";
            ApplyTimelineDate(next);
        }
        public void CycleTimelineProject()
        {
            if (TimelineQuery == null) TimelineQuery = new TimelineQuery();
            List<string> choices = TimelineProjectChoices();
            string current = TimelineQuery.Project ?? "";
            int idx = choices.FindIndex(x => string.Equals(x, current, StringComparison.OrdinalIgnoreCase));
            TimelineQuery.Project = idx < 0 ? (choices.Count > 0 ? choices[0] : "") : (idx + 1 < choices.Count ? choices[idx + 1] : "");
        }
        public Task SelectTimelineSource(string source)
        {
            if (TimelineQuery == null) TimelineQuery = new TimelineQuery();
            TimelineQuery.Source = NormalizeTimelineSource(source);
            return TimelineOpen ? RunTimelineSearch() : Task.FromResult<object>(null);
        }
        public Task SelectTimelineDate(string range)
        {
            ApplyTimelineDate(range);
            return TimelineOpen ? RunTimelineSearch() : Task.FromResult<object>(null);
        }
        public Task SelectTimelineProject(string project)
        {
            if (TimelineQuery == null) TimelineQuery = new TimelineQuery();
            TimelineQuery.Project = (project ?? "").Trim();
            return TimelineOpen ? RunTimelineSearch() : Task.FromResult<object>(null);
        }
        public Task OpenTimeline()
        {
            if (serviceAddOpen) { serviceAddOpen = false; serviceAddError = ""; HideServiceFields(); }
            if (Tab != 1 && Tab != 2) Tab = 1;
            TimelineOpen = true;
            if (TimelineQuery == null) TimelineQuery = new TimelineQuery();
            EnsureTimelineBox();
            if (timelineBox != null) timelineBox.Text = TimelineQuery.Text ?? "";
            if (IsHandleCreated) { try { RecreateHandle(); } catch { } }
            Build();
            if (IsHandleCreated) { try { Activate(); if (timelineBox != null) timelineBox.Focus(); } catch { } }
            return RunTimelineSearch();
        }
        public void CloseTimeline()
        {
            TimelineOpen = false;
            HideTimelineBox();
            lock (timelineLock) timelineGen++;
            if (IsHandleCreated) { try { RecreateHandle(); } catch { } }
            Build();
        }
        void EnsureTimelineBox()
        {
            if (timelineBox != null || IsDisposed) return;
            timelineBox = new TextBox();
            timelineBox.BorderStyle = BorderStyle.None;
            timelineBox.AutoSize = false;
            timelineBox.Font = new Font("Segoe UI", 14f, FontStyle.Regular, GraphicsUnit.Pixel);
            timelineBox.BackColor = He.T.Surface; timelineBox.ForeColor = He.T.Fg;
            timelineBox.Visible = false;
            timelineBox.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SearchTimelineFromUi(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CloseTimeline(); }
            };
            Controls.Add(timelineBox);
        }
        bool boxShown;   // Visible alone is false under a hidden widget
        void HideTimelineBox() { boxShown = false; if (timelineBox != null) timelineBox.Visible = false; }
        void PlaceTimelineBox()
        {
            if (timelineBox == null) return;
            bool show = TimelineOpen && (Tab == 1 || Tab == 2) && !Collapsed;
            if (boxShown != show || timelineBox.Visible != show) timelineBox.Visible = boxShown = show;
            if (!show) return;
            timelineBox.BackColor = He.T.Surface; timelineBox.ForeColor = He.T.Fg;
            int x = 20, y = Body + 9, w = Math.Max(40, W - 28 - 16 - 76), h = 22;
            timelineBox.Bounds = new Rectangle(x * K, y * K, w * K, h * K);
        }
        void SearchTimelineFromUi()
        {
            if (timelineBox != null && TimelineQuery != null) TimelineQuery.Text = timelineBox.Text ?? "";
            RunTimelineSearch();
        }
        TimelineQuery CopyTimelineQuery()
        {
            if (TimelineQuery == null) TimelineQuery = new TimelineQuery();
            TimelineQuery q = new TimelineQuery();
            q.Text = TimelineQuery.Text ?? "";
            q.Source = NormalizeTimelineSource(TimelineQuery.Source);
            q.From = TimelineQuery.From; q.To = TimelineQuery.To;
            q.Project = TimelineQuery.Project ?? "";
            q.IncludePrivate = TimelineQuery.IncludePrivate;
            q.Limit = TimelineQuery.Limit;
            return q;
        }
        List<Sess> CopySessionsForSearch()
        {
            List<Sess> list = new List<Sess>();
            if (Gw == null || Gw.T == null) return list;
            foreach (Sess s in Gw.T.All.Values)
            {
                if (s == null) continue;
                Sess c = new Sess();
                c.Id = s.Id; c.Title = s.Title; c.Cwd = s.Cwd; c.Repo = s.Repo;
                c.LastReply = s.LastReply; c.Activity = s.Activity; c.Since = s.Since; c.LastActive = s.LastActive;
                if (s.Did != null && s.Did.Files != null) c.Did.Files.AddRange(s.Did.Files);
                list.Add(c);
            }
            return list;
        }
        public Task RunTimelineSearch()
        {
            TimelineQuery q = CopyTimelineQuery();
            int gen;
            lock (timelineLock) { gen = ++timelineGen; }
            TimelineState = "loading"; TimelineError = "";
            TimelineResult = null;
            if (TimelineOpen) { Fill(); Fresh(Lay); Invalidate(); }
            string root = Ir != null && Ir.Known ? (Ir.Folder ?? "") : "";
            List<Sess> sessions = CopySessionsForSearch();
            Func<string, List<Sess>, TimelineQuery, TimelineResult> search = TimelineSearch ?? Recall.SearchTimeline;
            TaskCompletionSource<object> done = new TaskCompletionSource<object>();
            Task.Run(() =>
            {
                TimelineResult result = null; string error = "";
                try
                {
                    result = search(root, sessions, q);
                    if (result == null) error = "no result returned";
                }
                catch (Exception e) { error = e.Message ?? e.GetType().Name; }
                Action apply = delegate
                {
                    bool current;
                    lock (timelineLock) { current = gen == timelineGen; }
                    if (current)
                    {
                        TimelineResult = result;
                        TimelineError = error ?? "";
                        TimelineState = error != "" ? "error" : result == null ? "error" : result.Hits.Count == 0 ? "empty" : "ready";
                        if (TimelineOpen) { try { Build(); } catch { } }
                    }
                    done.TrySetResult(null);
                };
                if (IsHandleCreated && InvokeRequired) { try { BeginInvoke(apply); } catch { apply(); } }
                else apply();
            });
            return done.Task;
        }
        Rectangle TimelineSearchButtonRect() { return new Rectangle(W - 14 - 64, Body + 7, 64, 22); }
        Rectangle TimelineTabRect(int i) { int w = (W - 28 - 9) / TimelineSources.Length; return new Rectangle(14 + i * (w + 3), Body + 36, w, 22); }
        Rectangle TimelineDateRect() { return new Rectangle(14, Body + 62, 124, 20); }
        Rectangle TimelineProjectRect() { return new Rectangle(142, Body + 62, W - 142 - 14, 20); }
        void LayTimelineChrome()
        {
            Hits.Add(new Hit { R = TimelineSearchButtonRect(), Label = "SEARCH", Name = "Search", Role = "button", Style = 1, Do = delegate { SearchTimelineFromUi(); } });
            for (int i = 0; i < TimelineSources.Length; i++)
            {
                string src = TimelineSources[i];
                Hits.Add(new Hit { R = TimelineTabRect(i), Label = "timeline-src-" + src, Name = src == "all" ? "All sources" : src, Role = "tab", State = NormalizeTimelineSource(TimelineQuery == null ? "all" : TimelineQuery.Source) == src ? "selected" : "", Do = delegate { if (timelineBox != null && TimelineQuery != null) TimelineQuery.Text = timelineBox.Text ?? ""; TimelineQuery.Source = src; RunTimelineSearch(); } });
            }
            Hits.Add(new Hit { R = TimelineDateRect(), Label = "timeline-date", Name = "Date " + TimelineDateLabel(TimelineQuery), Role = "button", Do = delegate { if (timelineBox != null && TimelineQuery != null) TimelineQuery.Text = timelineBox.Text ?? ""; CycleTimelineDate(); RunTimelineSearch(); } });
            Hits.Add(new Hit { R = TimelineProjectRect(), Label = "timeline-project", Name = "Project " + TimelineProjectLabel(), Role = "button", Do = delegate { if (timelineBox != null && TimelineQuery != null) TimelineQuery.Text = timelineBox.Text ?? ""; CycleTimelineProject(); RunTimelineSearch(); } });
        }
        void DrawTimelineChip(Graphics g, Rectangle r, string label, bool hot)
        {
            Skin t = He.T;
            He.Box(g, r, hot ? t.Focus : t.Surface, hot ? t.Accent : t.Border);
            He.Text(g, He.Fit(label, He.Small, r.Width - 12), He.Small, hot ? t.Fg : t.Fg2, r.X + 6, r.Y + 4);
        }
        void DrawTimelineChrome(Graphics g)
        {
            Skin t = He.T;
            He.Fill(g, t.Bg, 0, Body, W, TimelineTop);
            He.Box(g, new Rectangle(14, Body + 4, W - 28, 28), t.Surface, t.Strong);
            if (timelineBox == null || !timelineBox.Visible)
            {
                string say = TimelineQuery == null || string.IsNullOrEmpty(TimelineQuery.Text) ? "Search notes, meetings, sessions" : TimelineQuery.Text;
                He.Text(g, He.Fit(say, He.Small, W - 28 - 16 - 76), He.Small, string.IsNullOrEmpty(TimelineQuery == null ? "" : TimelineQuery.Text) ? t.Fg3 : t.Fg, 20, Body + 11);
            }
            Hit find = Hits.FirstOrDefault(h => h.Label == "SEARCH");
            if (find != null) Button(g, find);
            for (int i = 0; i < TimelineSources.Length; i++)
            {
                string src = TimelineSources[i]; Rectangle r = TimelineTabRect(i);
                bool on = NormalizeTimelineSource(TimelineQuery == null ? "all" : TimelineQuery.Source) == src;
                Hit h = Hits.FirstOrDefault(q => q.Label == "timeline-src-" + src); bool hot = h != null && Over == h;
                He.Box(g, r, on ? t.Focus : hot ? t.Surface : t.Muted, on ? t.Accent : hot ? t.Strong : t.Border);
                string label = src.ToUpperInvariant(); float lw = He.Width(label, He.SmallB);
                He.Text(g, label, He.SmallB, on ? t.Accent : hot ? t.Fg : t.Fg2, r.X + (r.Width - lw) / 2, r.Y + 4);
            }
            Hit dh = Hits.FirstOrDefault(q => q.Label == "timeline-date");
            DrawTimelineChip(g, TimelineDateRect(), "DATE " + TimelineDateLabel(TimelineQuery).ToUpperInvariant(), dh != null && Over == dh);
            Hit ph = Hits.FirstOrDefault(q => q.Label == "timeline-project");
            DrawTimelineChip(g, TimelineProjectRect(), "PROJECT " + TimelineProjectLabel().ToUpperInvariant(), ph != null && Over == ph);
            He.Text(g, He.Fit(TimelineScopeText, He.Small, W - 28), He.Small, t.Fg2, 14, Body + 85);
        }

        /* ---- what the text tabs say ---- */
        void Put(string text, Font f, string tone, int x, int h, string time = "", bool dot = false)
        {
            bool one = true;
            foreach (string l in He.Wrap(Px.Prose(text), f, Wide - x - 20)) { rows.Add(new Row { Text = l, F = f, Tone = tone, X = x, H = h, Time = one ? time : "", Dot = one && dot }); one = false; }
        }
        void Space(int h, bool rule = false) { rows.Add(new Row { H = h, Rule = rule }); }
        void Fill()
        {
            rows = new List<Row>();
            if (TimelineOpen && (Tab == 1 || Tab == 2)) FillTimeline();
            else if (Tab == 1) FillToday(); else if (Tab == 2) FillMom(); else if (Tab == 3) FillJobs(); else if (Tab == 4) FillUsage();
        }
        void Trouble() { if (Ir.Errors.Count > 0) { Put("Summary is on hold: " + string.Join(", ", Ir.Errors) + ". It tries again by itself.", He.Prose, "!", 14, 18); Space(10); } }
        void FillToday()
        {
            rows.Add(new Row { Text = "SEARCH LOCAL TIMELINE", F = He.Small, Tone = "a", X = 14, H = 22, Btn = "OPEN", Tag = "open-timeline", Do = delegate { OpenTimeline(); } });
            Space(8, true);
            if (!Ir.Known) { Put("Iris is not set up on this computer.", He.Prose, "2", 14, 18); return; }
            Trouble();
            foreach (Bullet b in Ir.Today) { Put(b.Text, He.Prose, "1", 72, 18, b.Start, true); Space(7); }
            if (Ir.Today.Count == 0 && Ir.Errors.Count == 0) Put(Ir.Last != "" ? "No work found in today's recording yet." : "Nothing recorded today. Start Iris when you are ready.", He.Prose, "2", 14, 18);
        }
        public static string ActionChip(ActionAnchor a)
        {
            if (a == null) return "Meeting (source unavailable)";
            string title = a.Private ? "Private meeting" : !string.IsNullOrEmpty(a.MeetingTitle) ? a.MeetingTitle : (!string.IsNullOrEmpty(a.MeetingId) ? a.MeetingId : "Meeting");
            string chip = title;
            if (!string.IsNullOrEmpty(a.MeetingStart))
            {
                string time = a.MeetingStart + (string.IsNullOrEmpty(a.MeetingEnd) ? "" : "-" + a.MeetingEnd);
                chip += " \u00b7 meeting " + time;
            }
            if (!a.SourceAvailable) chip += " (source unavailable)";
            return chip;
        }
        // V034: only a safe local text file that still exists opens, and never with a '#time' fragment.
        public bool OpenActionSource(ActionAnchor a)
        {
            if (a == null || !a.SourceAvailable) return false;
            string path = (a.SourcePath ?? "").Trim();
            if (!Iris.IsSafeLocalSource(path)) return false;
            try { if (!File.Exists(path)) return false; }
            catch { return false; }
            Open(path);
            return true;
        }
        ActionAnchor AnchorForTodo(Todo k)
        {
            if (k == null || Ir == null || Ir.Moms == null) return null;
            string day = "", id = k.Meeting ?? ""; int slash = id.IndexOf('/');
            if (slash > 0) { day = id.Substring(0, slash); id = id.Substring(slash + 1); }
            foreach (Meeting m in Ir.Moms)
            {
                if (m == null || m.AnchoredActions == null) continue;
                if (id != "" && m.Id != id) continue;
                foreach (ActionAnchor a in m.AnchoredActions)
                {
                    if (a == null || string.IsNullOrEmpty(a.Task)) continue;
                    if (day != "" && a.Day != "" && !string.Equals(a.Day, day, StringComparison.Ordinal)) continue;
                    if (string.Equals(k.Text, a.Task, StringComparison.OrdinalIgnoreCase) || (k.Text ?? "").StartsWith(a.Task + ",", StringComparison.OrdinalIgnoreCase)) return a;
                }
            }
            return null;
        }
        void PutAnchor(ActionAnchor a)
        {
            if (a == null) return;
            string task = (a.Task ?? "").Trim(); if (task == "") task = "Action";
            bool usable = a.SourceAvailable && Iris.IsSafeLocalSource(a.SourcePath);
            bool first = true;
            foreach (string l in He.Wrap(Px.Prose(task), He.Prose, Wide - 38 - 20)) { rows.Add(new Row { Text = l, F = He.Prose, Tone = "1", X = 26, H = 18, Dot = first }); first = false; }
            string meta = a.DisplayOwner;
            if (!string.IsNullOrEmpty(a.Due)) meta += " \u00b7 due " + a.Due;
            rows.Add(new Row { Text = meta, F = He.Small, Tone = "2", X = 26, H = 16 });
            Row cr = new Row { Text = ActionChip(a), F = He.Small, Tone = usable ? "a" : "3", X = 26, H = 19, Chip = true, Tag = "anchor:" + a.MeetingId + ":" + a.Task };
            if (usable) cr.Do = delegate { OpenActionSource(a); };
            rows.Add(cr);
            Space(4);
        }
        // A private meeting is named two ways: a task carries its day and id, the meeting only its id.
        // Both use the task's key, so showing one shows the other and a meeting of another day stays hidden.
        static string MeetKey(Meeting m)
        {
            if (m == null) return "";
            if (m.AnchoredActions != null) foreach (ActionAnchor a in m.AnchoredActions) if (a != null && !string.IsNullOrEmpty(a.Day)) return a.Day + "/" + m.Id;
            return DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "/" + m.Id;
        }
        void FillMom()
        {
            rows.Add(new Row { Text = "SEARCH LOCAL TIMELINE", F = He.Small, Tone = "a", X = 14, H = 22, Btn = "OPEN", Tag = "open-timeline", Do = delegate { OpenTimeline(); } });
            Space(8, true);
            if (!Ir.Known) { Put("Iris is not set up on this computer.", He.Prose, "2", 14, 18); return; }
            Trouble();
            if (Ir.Pending.Count > 0) { Put("Meeting from " + string.Join(", ", Ir.Pending) + ": the MoM follows once it is over and processed.", He.Prose, "2", 14, 18); Space(10); }
            int n = 0; List<Todo> mine = Ir.Tasks.Shown;
            if (mine.Count > 0)
            {
                n++; int open = Ir.Tasks.Open.Count(); Put("MY ACTIONS" + (open > 0 ? "" : ", ALL DONE"), He.SmallB, "a", 14, 20);
                foreach (Todo d in mine)
                {
                    Todo k = d; bool veil = k.Private && !shown.Contains(k.Meeting), done = k.Done != "", one = true; string from = k.Meeting;
                    Action act = delegate { if (veil) shown.Add(from); else Ir.Tasks.Tick(k); Build(); };
                    foreach (string l in He.Wrap(veil ? "Private task, click to show" : Px.Prose(k.Text), He.Prose, Wide - 38 - 20)) { rows.Add(new Row { Text = l, F = He.Prose, Tone = done ? "3" : "1", X = 38, H = 18, Glyph = one ? (done ? "tick" : "open") : "", Tag = "todo:" + k.Meeting + ":" + k.Text, Do = act }); one = false; }
                    DateTime day; string when = DateTime.TryParse(k.Day, out day) && day.Date != DateTime.Today ? ", " + day.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture) : "";
                    rows.Add(new Row { Text = He.Fit((veil ? "Private meeting" : k.Title) + when, He.Small, Wide - 60), F = He.Small, Tone = "3", X = 38, H = 21 });
                    ActionAnchor ta = veil ? null : AnchorForTodo(k);
                    if (ta != null)
                    {
                        Row cr = new Row { Text = ActionChip(ta), F = He.Small, Tone = ta.SourceAvailable && Iris.IsSafeLocalSource(ta.SourcePath) ? "a" : "3", X = 38, H = 19, Chip = true, Tag = "anchor:" + ta.MeetingId + ":" + ta.Task };
                        if (ta.SourceAvailable && Iris.IsSafeLocalSource(ta.SourcePath)) cr.Do = delegate { OpenActionSource(ta); };
                        rows.Add(cr);
                    }
                    Space(4);
                }
            }
            foreach (Meeting m in Ir.Moms)
            {
                if (n++ > 0) Space(13, true);
                string id = MeetKey(m); bool veil = m.Private && !shown.Contains(id);
                Action flip = delegate { if (!shown.Remove(id)) shown.Add(id); Build(); };
                rows.Add(new Row { Text = He.Fit(veil ? "Private meeting" : m.Title, He.Name, Wide - 130), F = He.Name, Tone = "1", Right = m.Start + "-" + m.End, H = 22, Tag = "meet:" + m.Id, Do = m.Private ? flip : null });
                if (veil) { Put("Click to show", He.Small, "a", 14, 18); continue; }
                foreach (string p in m.Points) Put(p, He.Prose, "2", 26, 18, "", true);
                if (m.Decisions.Count > 0) { Space(5); Put("DECIDED", He.SmallB, "a", 14, 18); foreach (string p in m.Decisions) Put(p, He.Prose, "1", 26, 18, "", true); }
                if (m.Actions.Count > 0 || (m.AnchoredActions != null && m.AnchoredActions.Count > 0))
                {
                    Space(5); Put("ACTIONS", He.SmallB, "a", 14, 18);
                    if (m.AnchoredActions != null && m.AnchoredActions.Count > 0) { foreach (ActionAnchor a in m.AnchoredActions) PutAnchor(a); }
                    else foreach (string p in m.Actions) Put(p, He.Prose, "1", 26, 18, "", true);
                }
                if (m.Missing > 0) { Space(4); Put(m.Missing + " min of this meeting failed to process.", He.Small, "!", 14, 18); }
                Space(4); string file = m.Private ? Ir.PrivateFile : Ir.MomFile;
                rows.Add(new Row { Text = "OPEN MARKDOWN", F = He.SmallB, Tone = "a", H = 20, Tag = "momopen:" + m.Id, Do = delegate { Open(file); } });
            }
            if (n == 0 && Ir.Pending.Count == 0 && Ir.Errors.Count == 0) Put("No finished meeting yet today.", He.Prose, "2", 14, 18);
        }
        void AddTimelineCounts(TimelineResult res)
        {
            if (res == null) return;
            if (res.ExcludedPrivate > 0) Put(res.ExcludedPrivate + (res.ExcludedPrivate == 1 ? " private note left out" : " private notes left out"), He.Small, "3", 14, 17);
            if (res.SkippedBroken > 0) Put(res.SkippedBroken + (res.SkippedBroken == 1 ? " unreadable file skipped" : " unreadable files skipped"), He.Small, "!", 14, 17);
        }
        static string TimelineSourceWord(string source)
        {
            if (source == "iris") return "IRIS";
            if (source == "meetings") return "MEETING";
            if (source == "sessions") return "SESSION";
            return (source ?? "").ToUpperInvariant();
        }
        void FillTimeline()
        {
            if (TimelineQuery == null) TimelineQuery = new TimelineQuery();
            Space(TimelineTop);
            rows.Add(new Row { Text = "LOCAL TIMELINE", F = He.SmallB, Tone = "a", H = 20, X = 14, Btn = "CLOSE", Tag = "tl:close", Do = delegate { CloseTimeline(); } });
            Space(4);
            if (TimelineState == "loading")
            {
                Put("Searching local notes and sessions...", He.Prose, "2", 14, 18);
                return;
            }
            if (TimelineState == "error")
            {
                Put("Timeline search failed: " + (string.IsNullOrEmpty(TimelineError) ? "unknown error" : TimelineError), He.Prose, "!", 14, 18);
                Space(6);
                rows.Add(new Row { Text = "Try the search again", F = He.Small, Tone = "a", H = 18, X = 14, Btn = "RETRY", Tag = "tl:retry", Do = delegate { RunTimelineSearch(); } });
                return;
            }
            if (TimelineState == "idle" || TimelineResult == null)
            {
                Put("Type a word and press Enter to search local notes, meetings and sessions.", He.Prose, "2", 14, 18);
                return;
            }
            TimelineResult res = TimelineResult;
            if (TimelineState == "empty" || res.Hits.Count == 0)
            {
                Put("No matches in local notes and sessions.", He.Prose, "2", 14, 18);
                AddTimelineCounts(res);
                return;
            }
            foreach (TimelineHit h in res.Hits)
            {
                if (h == null) continue;
                string when = h.At == DateTime.MinValue ? "" : h.At.Date == DateTime.Today ? h.At.ToString("HH:mm") : h.At.ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                rows.Add(new Row { Text = He.Fit(string.IsNullOrEmpty(h.Title) ? TimelineSourceWord(h.Source) : h.Title, He.SmallB, Wide - 130), F = He.SmallB, Tone = "1", H = 20, X = 14, Right = when });
                string meta = TimelineSourceWord(h.Source);
                if (!string.IsNullOrEmpty(h.Project)) meta += " \u00b7 " + h.Project;
                if (h.ProjectInferred) meta += " \u00b7 mentioned in text";
                if (h.Private) meta += " \u00b7 private";
                rows.Add(new Row { Text = He.Fit(meta, He.Small, Wide - 28), F = He.Small, Tone = "3", H = 16, X = 14 });
                if (!string.IsNullOrEmpty(h.Excerpt)) foreach (string l in He.Wrap(Px.Prose(h.Excerpt), He.Prose, Wide - 28)) rows.Add(new Row { Text = l, F = He.Prose, Tone = "2", H = 18, X = 14 });
                Space(8);
            }
            AddTimelineCounts(res);
        }
        public static string Usd(double v) { return "$" + v.ToString(v < 100 ? "0.00" : "0", System.Globalization.CultureInfo.InvariantCulture); }
        static string Until(DateTime t) { return t.Date == DateTime.Today ? t.ToString("HH:mm") : t.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture); }
        // Money first, then the subscriptions. Bars always show the share used.
        void FillUsage()
        {
            rows.Add(new Row { Text = "ACCOUNT QUOTA", F = He.SmallB, Tone = "a", H = 20 });
            bool any = false;
            if (Ir.Known)
            {
                any = true;
                bool has = Ir.Spend >= 0;
                rows.Add(new Row { Text = "LiteLLM", F = He.Name, Tone = "1", H = 20, Right = has ? Usd(Ir.Spend) + (Ir.Budget > 0 ? " / " + Usd(Ir.Budget) : "") : "unknown" });
                if (has && Ir.Budget > 0) rows.Add(new Row { H = 20, Meter = Ir.Spend / Ir.Budget });
                string note = "Iris today " + Usd(Ir.Cost) + (Ir.SpendReset > DateTime.Now ? ", resets " + Ir.SpendReset.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture) : "");
                Put(note, He.Small, "3", 14, 17);
                if (Ir.SpendError != "") Put(Ir.SpendError + (has ? ", figure from " + Ir.SpendAt.ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture) : ""), He.Small, "!", 14, 17);
                Space(8);
            }
            foreach (Plan p in Quota.Plans)
            {
                any = true;
                rows.Add(new Row { Text = He.Fit(p.Name, He.Small, Wide - 120), F = He.Small, Tone = "1", H = 22, Right = p.Windows.Count > 0 ? "% used, reset time" : Quota.Busy ? "checking" : "" });
                foreach (Window w in p.Windows)
                {
                    bool over = w.Reset != DateTime.MinValue && w.Reset <= DateTime.Now; // the window has turned over since the last look
                    rows.Add(new Row { Text = He.Fit(w.Label, He.Small, 66), F = He.Small, Tone = "2", H = 21, Meter = over ? 0 : w.Used, MX = 84, MW = Wide - 198, Right = over ? "reset" : Math.Round(w.Used * 100) + "%" + (w.Reset == DateTime.MinValue ? "" : ", " + Until(w.Reset)) });
                }
                // A used-up limit: the hourglass runs with the real time until the reset.
                foreach (Window w in p.Windows.Where(x => x.Used >= 0.995 && x.Reset > DateTime.Now))
                {
                    double all = w.Label == "5 hours" || w.Label == "Current session" || w.Label == "Rolling window" ? 5 : w.Label.Contains("onth") ? 24 * 30 : 24 * 7, part = 1 - (w.Reset - DateTime.Now).TotalHours / all;
                    Beside("sand", (int)(He.Clamp(part) * 1000), new[] { "1" + w.Label + " is used up", "2Back at " + Until(w.Reset), "3in " + Ago((w.Reset - DateTime.Now).TotalSeconds) });
                }
                foreach (Window w in p.Windows.Where(x => x.Out > DateTime.Now && x.Out < x.Reset)) Put(w.Label + " runs out around " + (w.Out.Date == DateTime.Today ? w.Out.ToString("HH:mm") : w.Out.ToString("ddd d MMM", System.Globalization.CultureInfo.InvariantCulture)) + " at this pace", He.Small, "!", 14, 17);
                if (p.Problem != "") Put(p.Problem + (p.Windows.Count > 0 ? ", figure from " + Until(p.At) : ""), He.Small, "!", 14, 17);
                Space(8);
            }
            if (Quota.Plans.Count > 0) rows.Add(new Row { Text = Quota.Busy ? "Checking" : "Checked every 30 min", F = He.Small, Tone = "3", H = 22, Btn = Quota.Busy ? "" : "REFRESH", Tag = "quota:refresh", Do = Quota.Busy ? (Action)null : Quota.Refresh });
            if (!any) Put("No account quota source configured.", He.Small, "3", 14, 18);
            Space(13, true);

            rows.Add(new Row { Text = "PROJECT USAGE", F = He.SmallB, Tone = "a", H = 20, Right = "account total is separate" });
            if (UsageReports == null || UsageReports.Count == 0)
            {
                Put("Project usage unavailable (no per-project telemetry source).", He.Small, "3", 14, 18);
                return;
            }
            foreach (UsageReport rep in UsageReports)
            {
                if (rep == null) continue;
                string scope = (string.IsNullOrEmpty(rep.AccountScope) ? "Account" : rep.AccountScope) + (string.IsNullOrEmpty(rep.WindowLabel) ? "" : " \u00B7 " + rep.WindowLabel) + " \u00B7 " + rep.Unit;
                rows.Add(new Row { Text = He.Fit(scope, He.Small, Wide - 150), F = He.Small, Tone = "1", H = 20, Right = rep.HasAccountTotal ? FormatAmount(rep.AccountTotal) + " " + rep.Unit : "unavailable" });
                Put(rep.Summary, He.Small, rep.HasTelemetry ? "2" : "3", 14, 17);
                if (!rep.HasTelemetry) { Space(8); continue; }
                bool hasUnknown = false;
                foreach (UsageBucket b in rep.Buckets)
                {
                    if (b == null) continue;
                    if (b.IsUnknown) hasUnknown = true;
                    string name = b.IsUnknown ? "Unknown" : (string.IsNullOrEmpty(b.Label) ? b.Key : b.Label);
                    string detail = b.IsUnknown ? " (unattributed)" : b.Sessions > 0 ? " \u00B7 " + b.Sessions + (b.Sessions == 1 ? " session" : " sessions") : "";
                    rows.Add(new Row { Text = He.Fit(name + detail, He.Small, Wide - 120), F = He.Small, Tone = b.IsUnknown ? "2" : "1", X = 20, H = 18, Right = FormatAmount(b.Amount) + " " + rep.Unit });
                }
                if (!hasUnknown && rep.HasAccountTotal)
                {
                    double unknown = rep.UnknownAmount >= 0 ? rep.UnknownAmount : 0;
                    rows.Add(new Row { Text = "Unknown (unattributed)", F = He.Small, Tone = "2", X = 20, H = 18, Right = FormatAmount(unknown) + " " + rep.Unit });
                }
                Space(8);
            }
        }
        static string FormatAmount(double v)
        {
            if (v < 0 || double.IsNaN(v) || double.IsInfinity(v)) return "unavailable";
            if (v > 0 && v < 0.01) return "<0.01";
            return v.ToString(v == Math.Floor(v) ? "0" : "0.##", System.Globalization.CultureInfo.InvariantCulture);
        }

        // V032: durable held notices with Open and Dismiss; expired approvals stay visibly read-only.
        void FillHeld()
        {
            DateTime now = DateTime.UtcNow;
            List<HeldNotice> items = new List<HeldNotice>();
            if (Inbox != null) foreach (HeldNotice n in Inbox.Items) if (n != null && !n.Dismissed) items.Add(n);
            rows.Add(new Row { Text = "HELD INBOX", F = He.SmallB, Tone = "a", H = 20, Right = items.Count == 0 ? "empty" : items.Count + (items.Count == 1 ? " item" : " items") });
            if (Inbox != null && Inbox.SaveFailed) Put("Held inbox could not be saved. Cards stay in memory and the next save tries again.", He.Small, "!", 14, 18);
            if (Inbox != null && Inbox.CorruptRecovered) Put("Held inbox file could not be read. The old copy was kept beside it.", He.Small, "!", 14, 18);
            if (items.Count == 0) { Put("No held notices.", He.Small, "3", 14, 18); Space(12, true); return; }
            // Answerable approvals first, expired ones last.
            items = items.OrderBy(x => x.Kind == "approval" ? (x.CanActAt(now) ? 0 : 2) : 1).ToList();
            foreach (HeldNotice n in items)
            {
                HeldNotice item = n; bool can = item.CanActAt(now); string status = item.StatusLabel(now);
                bool attention = item.Kind == "approval" && can;
                if (status == "ACTIONABLE") status = "NEEDS ANSWER";
                string title = string.IsNullOrEmpty(item.Title) ? (string.IsNullOrEmpty(item.Kind) ? "Notice" : item.Kind) : item.Title;
                Row r = new Row { Text = He.Fit(title, He.Small, Wide - 170), F = He.Small, Tone = can ? "1" : "3", H = 22, X = 14, Tag = "held:" + item.EventId };
                r.Btn = "DISMISS"; r.Do = delegate { DismissHeldItem(item.EventId); };
                if (can) { r.Btn2 = "OPEN"; r.Do2 = delegate { OpenHeldItem(item.EventId); }; }
                rows.Add(r);
                string sess = HeldSessionName(item.SessionId);
                string meta = status + " \u00B7 " + item.Kind;
                if (sess != "") meta += " \u00B7 " + sess;
                else if ((Gw == null || Gw.T == null || Gw.T.All.Count == 0) && (item.SessionId != "" || item.EventId != ""))
                    meta += " \u00B7 " + (item.SessionId ?? "") + (item.EventId != "" ? " \u00B7 " + item.EventId : "");
                meta += " \u00B7 " + HeldWhen(item.CreatedAt);
                rows.Add(new Row { Text = He.Fit(meta, He.Small, Wide - 28), F = He.Small, Tone = attention ? "!" : "3", X = 14, H = 16 });
                Space(6);
            }
            Space(12, true);
        }
        string HeldSessionName(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId) || Gw == null || Gw.T == null) return "";
            Sess s;
            if (Gw.T.All.TryGetValue(sessionId, out s) && s != null) return Tracker.Name(s);
            return "";
        }
        static string HeldWhen(DateTime utc)
        {
            if (utc == DateTime.MinValue) return "time unknown";
            DateTime local = utc.Kind == DateTimeKind.Utc ? utc.ToUniversalTime().ToLocalTime() : utc;
            return local.Date == DateTime.Today ? local.ToString("HH:mm") : local.ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        }

        // V033: per-project card/sound matrix and quiet hours. Approvals are never hidden or auto-approved.
        public bool IsRuleExpanded(string project)
        {
            string key = NotificationRules.NormalizeProject(project); if (key == "") return false;
            bool open;
            if (ruleExpanded.TryGetValue(key, out open)) return open;
            return RuleProjects.Count <= 1;
        }
        public bool ToggleRuleExpanded(string project)
        {
            string key = NotificationRules.NormalizeProject(project); if (key == "") return false;
            bool now = !IsRuleExpanded(key);
            ruleExpanded[key] = now;
            Build();
            return now;
        }
        void FillRules()
        {
            if (Rules == null) Rules = new NotificationRules();
            rows.Add(new Row { Text = "NOTIFICATION RULES", F = He.SmallB, Tone = "a", H = 20, Right = "approvals always shown" });
            Put("Approvals are never hidden and never auto-approved. Quiet hours hold cards, not approvals.", He.Small, "3", 14, 17);
            if (RuleProjects.Count == 0) { Put("No project rules yet. A session folder is added when one opens.", He.Small, "3", 14, 18); Space(12, true); return; }
            foreach (string key in RuleProjects.ToList())
            {
                string project = key; ProjectRule r = Rules.GetRule(project); r.Project = project;
                string label = Folders.Short(project); if (label == "") label = project;
                bool open = IsRuleExpanded(project);
                List<string> off = new List<string>();
                if (!r.ShowDone) off.Add("done"); if (!r.ShowFailed) off.Add("failed"); if (!r.ShowQuestion) off.Add("question"); if (!r.Sound) off.Add("sound");
                string summary = open ? "hide" : (off.Count == 0 ? "all on" : off.Count == 4 ? "all off" : string.Join(", ", off.ToArray()) + " off") + (r.QuietEnabled ? " \u00B7 quiet " + Clock(r.QuietStartMinute) + "-" + Clock(r.QuietEndMinute) : "");
                string tap = project;
                rows.Add(new Row { Text = He.Fit((open ? "- " : "+ ") + label, He.Small, Wide - 150), F = He.Small, Tone = "1", H = 20, X = 14, Right = summary, Tag = "ruleproj:" + project, Do = delegate { ToggleRuleExpanded(tap); } });
                if (!open) { Space(4); continue; }
                AddRuleRow(project, "DONE", r.ShowDone, "done");
                AddRuleRow(project, "FAILED", r.ShowFailed, "failed");
                AddRuleRow(project, "QUESTION", r.ShowQuestion, "question");
                AddRuleRow(project, "SOUND", r.Sound, "sound");
                AddRuleRow(project, "QUIET " + Clock(r.QuietStartMinute) + "-" + Clock(r.QuietEndMinute), r.QuietEnabled, "quiet");
                Space(6);
            }
            Space(8, true);
        }
        void AddRuleRow(string project, string label, bool on, string field)
        {
            string key = project, f = field;
            rows.Add(new Row { Text = label, F = He.Small, Tone = on ? "1" : "3", X = 34, H = 19, Glyph = on ? "tick" : "idle", Right = on ? "ON" : "OFF", Tag = "rule:" + key + ":" + f, Do = delegate { ToggleRule(key, f); } });
        }
        static string Clock(int minutes) { int m = ((minutes % 1440) + 1440) % 1440; return (m / 60).ToString("00") + ":" + (m % 60).ToString("00"); }

        // V038: read-only service health rows with add/remove controls. Latency only when healthy; Retry only, never restart.
        void FillServices()
        {
            List<ServiceTarget> targets = new List<ServiceTarget>();
            if (Services != null) foreach (ServiceTarget t in Services.Targets) if (t != null) targets.Add(t);
            rows.Add(new Row { Text = "SERVICE HEALTH", F = He.SmallB, Tone = "a", H = 20, Right = targets.Count == 0 ? "none" : targets.Count + (targets.Count == 1 ? " target" : " targets") });
            if (targets.Count == 0) Put("No service targets configured.", He.Small, "3", 14, 18);
            if (serviceAddOpen) AddServiceFormRows();
            foreach (ServiceTarget target in targets)
            {
                ServiceTarget t = target; ServiceHealth h = null;
                if (Services != null) lock (Services.Results) { Services.Results.TryGetValue(t.Id, out h); }
                if (h != null && h.TargetId != t.Id) h = null;
                string state = h == null || string.IsNullOrEmpty(h.State) ? "unknown" : h.State.ToLowerInvariant();
                bool healthy = state == "healthy", checkedNow = h != null && h.CheckedAt != DateTime.MinValue;
                bool bad = state == "failed" || state == "timeout" || state == "rejected";
                string glyph = healthy ? "ok" : bad ? "fail" : "idle";
                string latency = healthy && h.LatencyMs >= 0 ? Math.Round(h.LatencyMs) + " ms" : "";
                rows.Add(new Row { Text = He.Fit(t.Label, He.Small, Wide - 210), F = He.Small, Tone = bad ? "!" : healthy ? "1" : "2", H = 20, X = 34, Glyph = glyph, Btn = "RETRY", Btn2 = "REMOVE", Tag = "svc:" + t.Id, Do = delegate { RetryService(t.Id); }, Do2 = delegate { AskRemoveServiceTarget(t.Id); } });
                string stateWord = checkedNow ? ServiceStateWord(state) : "Not checked";
                string meta = stateWord;
                if (checkedNow) meta += " \u00B7 last checked " + Ago((DateTime.UtcNow - h.CheckedAt).TotalSeconds) + " ago";
                if (latency != "") meta += " \u00B7 " + latency;
                if (h != null && !healthy && !string.IsNullOrEmpty(h.Error)) meta += " \u00B7 " + h.Error;
                rows.Add(new Row { Text = He.Fit(meta, He.Small, Wide - 34), F = He.Small, Tone = bad ? "!" : "3", X = 34, H = 16 });
                if (serviceRemoveId == t.Id)
                    rows.Add(new Row { Text = He.Fit("Remove " + t.Label + "?", He.Small, Wide - 180), F = He.Small, Tone = "!", H = 22, X = 34, Btn = "CONFIRM", Btn2 = "CANCEL", Tag = "svc-remove:" + t.Id, Do = delegate { ConfirmRemoveServiceTarget(); }, Do2 = delegate { CancelRemoveServiceTarget(); } });
                Space(6);
            }
            if (!serviceAddOpen)
            {
                rows.Add(new Row { Text = "Watch another service", F = He.Small, Tone = "2", H = 22, X = 14, Btn = "ADD TARGET", Tag = "svc:add", Do = delegate { OpenServiceAdd(); } });
                Put("Read-only probes with bounded retry.", He.Small, "3", 14, 16);
            }
            Space(12, true);
        }
        void AddServiceFormRows()
        {
            rows.Add(new Row { Text = "NEW TARGET", F = He.SmallB, Tone = "a", H = 20, X = 14, Tag = "svc-form:title" });
            rows.Add(new Row { Text = "Label", F = He.Small, Tone = "2", H = 24, X = 34, Tag = "svc-field:label" });
            rows.Add(new Row { Text = "Kind", F = He.Small, Tone = "2", H = 24, X = 34, Tag = "svc-field:kind" });
            rows.Add(new Row { Text = "Endpoint", F = He.Small, Tone = "2", H = 24, X = 34, Tag = "svc-field:endpoint" });
            rows.Add(new Row { Text = "Kind: gateway, model, docker, localhost", F = He.Small, Tone = "3", H = 16, X = 34 });
            if (!string.IsNullOrEmpty(serviceAddError))
                foreach (string l in He.Wrap(serviceAddError, He.Small, Wide - 48)) rows.Add(new Row { Text = l, F = He.Small, Tone = "!", H = 16, X = 34, Tag = "svc-form:error" });
            rows.Add(new Row { Text = "", H = 28, X = 14, Btn = "ADD", Btn2 = "CANCEL", Tag = "svc-form:buttons", Do = delegate { SubmitServiceAdd(); }, Do2 = delegate { CancelServiceAdd(); } });
            Space(4);
        }

        /* ---- V038: service targets the user adds or removes here ---- */
        public bool ServiceAddOpen { get { return serviceAddOpen; } }
        public string ServiceAddError { get { return serviceAddError ?? ""; } }
        public string ServiceRemoveId { get { return serviceRemoveId ?? ""; } }
        public string ServiceDefaults { get { return "gateway, model, docker, localhost"; } }
        string ServiceIdFor(string label)
        {
            string s = (label ?? "").Trim().ToLowerInvariant(); StringBuilder b = new StringBuilder(); bool dash = false;
            foreach (char c in s)
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) { b.Append(c); dash = false; }
                else if (!dash && b.Length > 0) { b.Append('-'); dash = true; }
            }
            string id = b.ToString().Trim('-'); if (id == "") id = "target";
            string baseId = id; int n = 2;
            while (Services != null && Services.Targets.Any(x => x != null && string.Equals((x.Id ?? "").Trim(), id, StringComparison.OrdinalIgnoreCase))) id = baseId + "-" + (n++);
            return id;
        }
        public string AddServiceTarget(string label, string kind, string endpoint)
        {
            string lbl = (label ?? "").Trim(), knd = (kind ?? "").Trim().ToLowerInvariant(), ep = (endpoint ?? "").Trim();
            if (knd == "") knd = "localhost";
            serviceAddError = "";
            if (Services == null) { serviceAddError = "Service monitor is not available."; return serviceAddError; }
            ServiceTarget t = new ServiceTarget { Id = ServiceIdFor(lbl), Label = lbl, Kind = knd, Endpoint = ep };
            string err = Services.AddTarget(t);
            if (err != "") { serviceAddError = err; if (Tab == 3) { Build(); if (serviceAddOpen) ScrollRangeIntoView("svc-form:title", "svc-form:buttons"); } return err; }
            serviceAddError = ""; ServicesChanged(); servicesDue = DateTime.MinValue;
            if (Tab == 3) Build();
            return "";
        }
        public bool RemoveServiceTarget(string targetId)
        {
            if (Services == null || string.IsNullOrEmpty(targetId)) return false;
            ServiceTarget found = Services.Targets.FirstOrDefault(x => x != null && x.Id == targetId);
            if (found == null) return false;
            Services.Targets.Remove(found);
            lock (Services.Results) Services.Results.Remove(targetId);
            if (serviceRemoveId == targetId) serviceRemoveId = "";
            ServicesChanged();
            return true;
        }
        internal void OpenServiceAdd()
        {
            serviceRemoveId = ""; serviceLabel = ""; serviceKind = "localhost"; serviceEndpoint = ""; serviceAddError = ""; serviceAddOpen = true; svcFocus = 0;
            EnsureServiceFields(); SyncServiceBoxesText();
            if (IsHandleCreated) { try { RecreateHandle(); } catch { } }
            Build();
            ScrollRangeIntoView("svc-form:title", "svc-form:buttons");
            if (IsHandleCreated) { try { Activate(); if (svcLabelBox != null) { svcLabelBox.Focus(); svcLabelBox.SelectAll(); } } catch { } }
        }
        internal void CancelServiceAdd()
        {
            bool was = serviceAddOpen;
            serviceAddOpen = false; serviceAddError = ""; svcFocus = -1;
            HideServiceFields();
            if (was && IsHandleCreated) { try { RecreateHandle(); } catch { } }
            Build();
        }
        internal void SubmitServiceAdd()
        {
            SyncServiceFields();
            string err = AddServiceTarget(serviceLabel, serviceKind, serviceEndpoint);
            if (err == "") { serviceAddOpen = false; serviceAddError = ""; svcFocus = -1; HideServiceFields(); if (IsHandleCreated) { try { RecreateHandle(); } catch { } } Build(); }
        }
        public void SetServiceDraft(string label, string kind, string endpoint)
        {
            serviceLabel = label ?? ""; serviceKind = kind ?? ""; serviceEndpoint = endpoint ?? "";
            if (svcLabelBox != null) { svcLabelBox.Text = serviceLabel; svcKindBox.Text = serviceKind; svcEndpointBox.Text = serviceEndpoint; }
        }
        void SyncServiceFields()
        {
            if (svcLabelBox != null) { serviceLabel = svcLabelBox.Text ?? ""; serviceKind = svcKindBox.Text ?? ""; serviceEndpoint = svcEndpointBox.Text ?? ""; }
        }
        void EnsureServiceFields()
        {
            if (svcLabelBox != null || IsDisposed) return;
            svcLabelBox = MakeServiceBox("Target label", 200); svcKindBox = MakeServiceBox("Target kind", 40); svcEndpointBox = MakeServiceBox("Target endpoint", 1000);
            svcLabelBox.TextChanged += delegate { serviceLabel = svcLabelBox.Text ?? ""; };
            svcKindBox.TextChanged += delegate { serviceKind = svcKindBox.Text ?? ""; };
            svcEndpointBox.TextChanged += delegate { serviceEndpoint = svcEndpointBox.Text ?? ""; };
            svcLabelBox.GotFocus += delegate { svcFocus = 0; };
            svcKindBox.GotFocus += delegate { svcFocus = 1; };
            svcEndpointBox.GotFocus += delegate { svcFocus = 2; };
            Controls.Add(svcLabelBox); Controls.Add(svcKindBox); Controls.Add(svcEndpointBox);
        }
        TextBox MakeServiceBox(string name, int max)
        {
            TextBox b = new TextBox();
            b.BorderStyle = BorderStyle.FixedSingle; b.AutoSize = false; b.MaxLength = max; b.Visible = false;
            b.Font = He.Prose; b.BackColor = He.T.Surface; b.ForeColor = He.T.Fg; b.AccessibleName = name;
            b.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; e.Handled = true; SubmitServiceAdd(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; e.Handled = true; CancelServiceAdd(); }
            };
            return b;
        }
        void SyncServiceBoxesText()
        {
            if (svcLabelBox == null) return;
            if (svcLabelBox.Text != serviceLabel) svcLabelBox.Text = serviceLabel ?? "";
            if (svcKindBox.Text != serviceKind) svcKindBox.Text = serviceKind ?? "";
            if (svcEndpointBox.Text != serviceEndpoint) svcEndpointBox.Text = serviceEndpoint ?? "";
        }
        void HideServiceFields()
        {
            if (svcLabelBox != null) svcLabelBox.Visible = false;
            if (svcKindBox != null) svcKindBox.Visible = false;
            if (svcEndpointBox != null) svcEndpointBox.Visible = false;
        }
        void PlaceServiceFields()
        {
            if (!serviceAddOpen || Tab != 3 || Collapsed) { HideServiceFields(); return; }
            if (svcLabelBox == null) return;
            SyncServiceBoxesText();
            int y = Body + 8 - (int)scroll, top = Body + (TimelineOpen ? TimelineTop : 0), viewH = Math.Max(0, View - (top - Body));
            Rectangle view = new Rectangle(0, top, W, viewH);
            int yLabel = int.MinValue, yKind = int.MinValue, yEnd = int.MinValue;
            foreach (Row r in rows)
            {
                string tag = r.Tag as string;
                if (tag == "svc-field:label") yLabel = y;
                else if (tag == "svc-field:kind") yKind = y;
                else if (tag == "svc-field:endpoint") yEnd = y;
                y += r.H;
            }
            PlaceServiceBox(svcLabelBox, yLabel, view); PlaceServiceBox(svcKindBox, yKind, view); PlaceServiceBox(svcEndpointBox, yEnd, view);
        }
        void PlaceServiceBox(TextBox box, int y, Rectangle view)
        {
            bool vis = y != int.MinValue && y + 20 > view.Top && y < view.Bottom;
            box.Visible = vis;
            if (vis) box.Bounds = new Rectangle(112 * K, (y + 2) * K, (W - 112 - 14) * K, 20 * K);
        }
        public void AskRemoveServiceTarget(string targetId)
        {
            if (Services == null || string.IsNullOrEmpty(targetId)) return;
            if (!Services.Targets.Any(x => x != null && x.Id == targetId)) return;
            serviceRemoveId = targetId; if (Tab == 3) { Build(); ScrollRowIntoView("svc-remove:" + targetId); }
        }
        void ScrollRowIntoView(string tag) { ScrollRangeIntoView(tag, tag); }
        void ScrollRangeIntoView(string startTag, string endTag)
        {
            int cum = 0, start = -1, end = -1;
            foreach (Row r in rows)
            {
                string t = r.Tag as string;
                if (start < 0 && t == startTag) start = cum;
                if (t == endTag) end = cum + r.H;
                cum += r.H;
            }
            if (start < 0) start = end;
            if (end < 0) end = start;
            if (start < 0) return;
            int viewH = Math.Max(0, View), want = (int)scroll;
            if (8 + end - want > viewH) want = 8 + end - viewH;
            if (8 + start - want < 0) want = 8 + start;
            want = Math.Max(0, Math.Min(want, (int)Reach));
            if (want != (int)scroll || want != (int)scrollTo) { scroll = scrollTo = want; Fresh(Lay); Invalidate(); }
        }
        public void CancelRemoveServiceTarget() { serviceRemoveId = ""; if (Tab == 3) Build(); }
        public bool ConfirmRemoveServiceTarget()
        {
            string id = serviceRemoveId; serviceRemoveId = "";
            bool ok = RemoveServiceTarget(id);
            if (Tab == 3) Build();
            return ok;
        }
        static string ServiceStateWord(string state)
        {
            if (state == "healthy") return "Healthy";
            if (state == "failed") return "Failed";
            if (state == "timeout") return "Timeout";
            if (state == "rejected") return "Rejected";
            if (state == "unknown") return "Unknown";
            return "Not checked";
        }
        // A picture with a few lines on its right.
        void Beside(string art, int shot, string[] say)
        {
            Ascii a = Ascii.Get(art); if (a == null) return; int x = 26 + a.Wide + 16; Space(8); rows.Add(new Row { Art = art, Shot = shot, X = 26, H = 0 }); int left = a.High; foreach (string s in say) foreach (string l in He.Wrap(s.Substring(1), He.Prose, Wide - x - 16)) { rows.Add(new Row { Text = l, F = He.Prose, Tone = s.Substring(0, 1), X = x, H = 19 }); left -= 19; } Space(Math.Max(0, left) + 10);
        }
        void FillNet()
        {
            Check c = Net.Last; bool bad = Net.Bad != ""; Func<double, bool, string> ms = (v, ok) => !ok ? "no answer" : v < 0 ? "ok" : Math.Round(v) + " ms";
            rows.Add(new Row { Text = "Network", F = He.Name, Tone = "1", X = 38, H = 20, Glyph = bad ? "fail" : c == null ? "run" : "ok", Right = c != null && !bad && Net.Ms >= 0 ? Math.Round(Net.Ms) + " ms" : "" });
            Put(Net.Line, He.Small, bad ? "!" : "3", 38, 16);
            Outage cut = bad ? Net.Outages.LastOrDefault(o => Net.Open(o)) : null; if (bad) Beside(Net.Bad == "ai" ? "smoke" : "bars", -1, new[] { "!" + (Net.Bad == "ai" ? "The AI server is down" : "No connection"), "2" + (cut != null ? "for " + Ago((DateTime.Now - cut.From).TotalSeconds) : ""), "3Checked every 20 s" });
            if (Net.Samples.Count > 1) rows.Add(new Row { H = 32, Bars = Net.Samples, X = 38 });
            if (c != null)
            {
                Action<string, string, bool> put = (name, say, fail) => rows.Add(new Row { Text = name, F = He.Small, Tone = fail ? "!" : "2", X = 38, H = 16, Right = say });
                put("Router", !c.Link ? "no answer" : c.Router < 0 ? "does not answer pings" : ms(c.Router, true), Net.Bad == "link" || Net.Bad == "router"); put("Internet", ms(c.Ping >= 0 ? c.Ping : c.Tcp, c.Reached), !c.Reached);
                put("DNS, google.com", c.Dns ? "ok" : "no answer", !c.Dns); put("AI server", ms(c.AiMs, c.Ai), !c.Ai);
            }
            foreach (Outage o in Net.Outages.AsEnumerable().Reverse().Take(3))
            {
                bool now = Net.Open(o); string when = o.From.Date == DateTime.Today ? o.From.ToString("HH:mm") : o.From.ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                rows.Add(new Row { Text = "Down " + when + ", " + Net.Name(o.Where), F = He.Small, Tone = now ? "!" : "3", X = 38, H = 16, Right = Ago(((now ? DateTime.Now : o.To) - o.From).TotalSeconds) });
            }
            Space(17, true);
        }
        void FillJobs()
        {
            FillHeld();
            FillRules();
            FillNet();
            FillServices();
            foreach (Job j in Ir.Jobs)
            {
                bool act = j.Act != "" && j.Do != null;
                rows.Add(new Row { Text = He.Fit(j.Name, He.Name, Wide - 40 - 80), F = He.Name, Tone = j.State == "idle" ? "2" : "1", X = 38, H = 20, Glyph = j.State, Right = act ? "" : j.Right, Btn = act ? j.Act : "", Tag = "job:" + j.Name, Do = act ? j.Do : null });
                List<string> l = He.Wrap(Px.Prose(j.Line), He.Small, Wide - 38 - 20); if (l.Count > 2) { l = l.Take(2).ToList(); l[1] = He.Fit(l[1] + " ......", He.Small, Wide - 60); }
                foreach (string s in l) rows.Add(new Row { Text = s, F = He.Small, Tone = j.State == "fail" ? "!" : "3", X = 38, H = 16 });
                Space(9);
            }
        }

        public List<Row> VisibleRows { get { return new List<Row>(rows); } }
        public bool ServiceChecksEnabled { get { return Visible && !Collapsed && Tab == 3; } }
        public bool TimerRunning { get { return clock.Enabled; } }
        public static int LocalOffsetMinutes { get { return (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalMinutes; } }

        public bool OpenHeldItem(string eventId)
        {
            if (Inbox == null || string.IsNullOrEmpty(eventId)) return false;
            DateTime now = DateTime.UtcNow; HeldNotice found = null;
            foreach (HeldNotice n in Inbox.Items) if (n != null && n.EventId == eventId) { found = n; break; }
            if (found == null || !found.CanActAt(now)) return false;
            OpenHeld(found); return true;
        }
        public bool DismissHeldItem(string eventId)
        {
            if (Inbox == null || !Inbox.Dismiss(eventId)) return false;
            HeldChanged(); Build(); return true;
        }
        public void LoadRuleProjects(string rulesFile)
        {
            if (string.IsNullOrEmpty(rulesFile)) return;
            try
            {
                if (!File.Exists(rulesFile)) return;
                Dictionary<string, object> root = J.Obj(File.ReadAllText(rulesFile, Encoding.UTF8));
                foreach (object o in J.List(J.Get(root, "rules")))
                {
                    string key = NotificationRules.NormalizeProject(J.Str(o, "project"));
                    if (key == "" || RuleProjects.Contains(key)) continue;
                    RuleProjects.Add(key); EnsureLocalOffset(key);
                }
            }
            catch (Exception e) { Log.Write("rule projects: " + e.GetType().Name); }
        }
        public void SyncRuleProjects(IEnumerable<string> projects)
        {
            if (projects == null) return;
            foreach (string raw in projects)
            {
                string key = NotificationRules.NormalizeProject(raw);
                if (key == "" || RuleProjects.Contains(key)) continue;
                RuleProjects.Add(key); EnsureLocalOffset(key);
            }
        }
        void EnsureLocalOffset(string key)
        {
            if (Rules == null) return;
            ProjectRule r = Rules.GetRule(key); int off = LocalOffsetMinutes;
            if (r.UtcOffsetMinutes != off) { r.Project = key; r.UtcOffsetMinutes = off; Rules.SetRule(r); }
        }
        public bool ToggleRule(string project, string field)
        {
            string key = NotificationRules.NormalizeProject(project); if (key == "") return false;
            if (Rules == null) Rules = new NotificationRules();
            ProjectRule r = Rules.GetRule(key); r.Project = key;
            string f = (field ?? "").Trim().ToLowerInvariant();
            if (f == "done") r.ShowDone = !r.ShowDone;
            else if (f == "failed") r.ShowFailed = !r.ShowFailed;
            else if (f == "question") r.ShowQuestion = !r.ShowQuestion;
            else if (f == "sound") r.Sound = !r.Sound;
            else if (f == "quiet") r.QuietEnabled = !r.QuietEnabled;
            else return false;
            r.UtcOffsetMinutes = LocalOffsetMinutes;
            if (!RuleProjects.Contains(key)) RuleProjects.Add(key);
            Rules.SetRule(r); RulesChanged(); Build(); return true;
        }
        public Task RetryService(string targetId)
        {
            if (Services == null || string.IsNullOrEmpty(targetId)) return Task.FromResult(false);
            DateTime utc = DateTime.UtcNow;
            Task<ServiceHealth> work = Services.CheckOneAsync(targetId, utc);
            return work.ContinueWith(delegate
            {
                if (!IsDisposed)
                {
                    if (IsHandleCreated && InvokeRequired) { try { BeginInvoke((Action)Build); } catch { } }
                    else if (Visible && Tab == 3) Build();
                }
            });
        }
        void StartServiceChecks()
        {
            if (servicesBusy || Services == null || Services.Targets.Count == 0) return;
            servicesBusy = true; DateTime utc = DateTime.UtcNow;
            Services.CheckAllAsync(utc).ContinueWith(delegate
            {
                servicesBusy = false;
                if (IsDisposed) return;
                if (IsHandleCreated && InvokeRequired) { try { BeginInvoke((Action)delegate { if (Visible && Tab == 3) Build(); }); } catch { } }
                else if (Visible && Tab == 3) Build();
            });
        }
        public static double FocusProgress(Focus f, DateTime now)
        {
            if (f == null || f.State == "") return 0;
            string[] parts = (f.Left(now) ?? "0:00").Split(':');
            double sec = 0;
            for (int i = 0; i < parts.Length; i++) { int n = 0; int.TryParse(parts[i], out n); sec = sec * 60 + n; }
            double total = (f.Until - f.From).TotalSeconds; if (total <= 0) return 0;
            return He.Clamp(1 - sec / total);
        }

        public void Build()
        {
            if (Gw != null && Gw.T != null) { List<string> cwds = new List<string>(); foreach (Sess s in Gw.T.All.Values) if (s != null && !string.IsNullOrEmpty(s.Cwd)) cwds.Add(s.Cwd); SyncRuleProjects(cwds); }
            List<Sess> scope = List().Take(MaxRows).ToList();
            // Many projects make many headers. Where they do not fit the screen the list goes without them, so the buttons below stay on it.
            field.Grouped = true; if (!Collapsed && field.Measure(scope) > Tallest()) field.Grouped = false;
            if (!Collapsed) field.Relay(scope);
            // Every tab has the same height, so the tabs never move under the cursor.
            int h = Collapsed ? HeadH : Math.Max(field.Measure(scope), Body + MinBody + HeliosList.Foot);
            bool changed = h != H; Fill(); SetSize(Wide, h); scroll = Math.Min(scroll, Reach); scrollTo = Math.Min(scrollTo, Reach); Fresh(Lay);
            if (changed) Place();
            Invalidate();
        }

        internal Func<int> Tallest;
        int ScreenRoom() { Rectangle a = AnchorX == int.MinValue ? Screen.PrimaryScreen.WorkingArea : Screen.FromPoint(new Point(AnchorX + Wide * K / 2, FromBottom ? AnchorY - 10 : AnchorY + 10)).WorkingArea; return a.Height / K; }
        public void Place()
        {
            if (AnchorX == int.MinValue)
            {
                Rectangle p = Screen.PrimaryScreen.WorkingArea; AnchorX = p.Right - Wide * K - 14; AnchorY = p.Bottom - 14; FromBottom = true;
            }
            Rectangle a = Screen.FromPoint(new Point(AnchorX + Wide * K / 2, FromBottom ? AnchorY - 10 : AnchorY + 10)).WorkingArea;
            int x = Math.Max(a.X, Math.Min(AnchorX, a.Right - W * K)), y = FromBottom ? AnchorY - H * K : AnchorY;
            Location = new Point(x, Math.Max(a.Y, Math.Min(y, a.Bottom - H * K)));
            Relayout();
        }

        /* ---- drawing ---- */
        static Color Tone(string k) { Skin t = He.T; return k == "1" ? t.Fg : k == "3" ? t.Fg3 : k == "a" ? t.Accent : k == "!" ? t.Tension : t.Fg2; }
        public override void Draw(Graphics g)
        {
            Skin t = He.T; List<Sess> all = List(), list = all.Take(MaxRows).ToList(); double ms = (DateTime.Now - DateTime.Today).TotalMilliseconds;
            int wait = all.Count(s => s.Status == "waiting"), work = all.Count(s => s.Active) - wait, done = all.Count(s => s.Unseen); bool rec = Ir.State == "recording";
            g.Clear(t.Bg); if (!Collapsed && Tab == 0) He.Field(g, W, H, field.Mouse.X, field.Mouse.Y, field.Lens);
            if (!Collapsed && Tab != 0) DrawRows(g, ms);
            if (!Collapsed && TimelineOpen && (Tab == 1 || Tab == 2)) DrawTimelineChrome(g);
            He.Fill(g, t.Muted, 0, 0, W, HeadH); if (!Collapsed) He.Fill(g, t.Border, 0, HeadH - 1, W, 1);
            Color hot = wait > 0 ? t.Tension : Gw.State != "online" ? t.Fg3 : t.Accent; bool beat = wait > 0 && Motion && ms % 900 < 450;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(He.A(hot, beat ? 0.4 : 1))) g.FillEllipse(b, 14, 14, 6, 6);
            g.SmoothingMode = SmoothingMode.None;
            float x = He.Track(g, "VIZOR", He.MonoB, t.Fg, 30, 9, 1.4f);
            string sum = wait > 0 ? wait + (wait == 1 ? " NEEDS YOU" : " NEED YOU") : Net.Bad != "" ? Net.Word : Time.On && !Calm ? "FOCUS" + (Held > 0 ? ", " + Held + " HELD" : "") : Calm ? "IN A CALL" + (Held > 0 ? ", " + Held + " HELD" : "") : Gw.State == "connecting" ? "CONNECTING" : Gw.State == "offline" ? "HERMES OFF" : work > 0 ? work + " WORKING" : done > 0 ? done + " DONE" : "ALL QUIET";
            int sw = (int)He.Width(sum, He.Small) + 14; Rectangle pill = new Rectangle(W - 34 - sw, 8, sw, 18); Hit pillHit = Hits.FirstOrDefault(h => h.Label == "needs"); bool pillOver = pillHit != null && Over == pillHit; if (pillAt != pill) { pillAt = pill; if (pillHit != null) pillHit.R = pill; else if (Asked) Hits.Add(new Hit { R = pill, Label = "needs", Name = "What needs you", Role = "button", Do = delegate { Needs(); } }); }
            He.Box(g, pill, wait > 0 ? He.Mix(t.Muted, t.Tension, pillOver ? 0.34 : 0.14) : pillOver ? t.Focus : t.Muted, wait > 0 ? t.Tension : t.Strong); He.Text(g, sum, He.Small, wait > 0 ? t.Tension : t.Fg, pill.X + 7, 10);
            if (Time.On && !Calm && !string.IsNullOrEmpty(Time.Goal))
            {
                string focusGoal = Time.Goal.Trim();
                int room = pill.X - 10 - (int)(x + 10);
                if (focusGoal != "" && room > 36) He.Text(g, He.Fit("FOCUS \u00B7 " + focusGoal, He.Small, room), He.Small, t.Accent, x + 10, 10);
            }
            if (Collapsed && Ir.Live) He.Text(g, rec ? "REC " + Span() : "IRIS " + Ir.State.ToUpperInvariant(), He.Small, rec ? t.Accent : t.Fg2, x + 8, 10);
            for (int i = 0; i < 4; i++) { int y = Collapsed ? 19 - i : 15 + i; He.Fill(g, t.Fg3, W - 25 + i, y, 1, 1); He.Fill(g, t.Fg3, W - 19 - i, y, 1, 1); }
            if (!Collapsed)
            {
                DrawStrip(g, ms); DrawTabs(g);
                if (Tab == 0)
                {
                    if (list.Count == 0) { bool on = Gw.State == "online"; Ascii a = Ascii.Get(on ? "folder" : "bars"); if (a != null) a.Draw(g, (W - a.Wide) / 2, Body + 44, a.At(ms), on ? t.Fg3 : Gw.State == "offline" ? t.Tension : t.Accent); }
                    if (list.Count == 0) He.Text(g, Gw.State == "online" ? "No sessions. Open one, it joins here." : Gw.State == "offline" ? "Hermes gateway is off. Retrying." : "Finding your gateway", He.Prose, t.Fg2, 16, Body + 8);
                    field.Draw(g, W, H, list, 1); foreach (Hit h in Hits.ToList())
                        if (h.Label == "NEW TASK" || h.Label.StartsWith("QUEUE ")) Button(g, h);
                        else if (h.Label == "FOCUS") { Hit b = new Hit { R = h.R, Label = Time.State == "" ? "FOCUS" : Time.State.ToUpperInvariant() + " " + Time.Left(DateTime.Now) }; bool over = Over == h; if (over) Over = b; Button(g, b); if (over) Over = h; if (Time.State != "") { double u = FocusProgress(Time, DateTime.Now); He.Fill(g, t.Accent, h.R.X + 1, h.R.Bottom - 2, (float)((h.R.Width - 2) * u), 1); } }
                }
                DrawFoot(g, all.Count);
            }
            Edge(g, W, H, hot);
            DrawFocus(g);
        }
        // V005: 1px Accent ring at a 2px offset around the keyboard-focused control.
        void DrawFocus(Graphics g)
        {
            Hit f = KeyboardFocus; if (f == null || Collapsed) return;
            Rectangle r = f.R; r.Inflate(2, 2); r = Rectangle.Intersect(r, new Rectangle(0, 0, W, H));
            if (r.Width <= 0 || r.Height <= 0) return;
            Color c = He.T.Accent;
            He.Fill(g, c, r.X, r.Y, r.Width, 1); He.Fill(g, c, r.X, r.Bottom - 1, r.Width, 1);
            He.Fill(g, c, r.X, r.Y + 1, 1, r.Height - 2); He.Fill(g, c, r.Right - 1, r.Y + 1, 1, r.Height - 2);
        }
        string Span() { TimeSpan s = DateTime.Now - Ir.Since; return (s.TotalHours >= 1 ? (int)s.TotalHours + ":" : "") + s.Minutes.ToString("00") + ":" + s.Seconds.ToString("00"); }
        void DrawStrip(Graphics g, double ms)
        {
            Skin t = He.T; He.Fill(g, t.Surface, 0, HeadH, W, StripH); string s = Ir.State; bool rec = s == "recording", bad = Ir.Problem != "";
            Color c = bad ? t.Tension : rec ? t.Accent : t.Fg3;
            He.Glyph(g, bad ? "fail" : s == "starting" || s == "finishing" || rec ? "run" : "idle", c, 14, HeadH + 15, Motion ? ms : 0);
            string head = !Ir.Known ? "Iris is not set up" : rec ? "Recording " + Span() : s == "paused" ? "Paused" : s == "starting" ? "Starting" : s == "finishing" ? "Finishing" : s == "unsaved" ? "Not saved" : "Iris is off";
            string line = !Ir.Known ? "" : bad ? Ir.Problem : s == "starting" ? "opening the audio devices" : s == "finishing" ? "processing the last " + Math.Max(1, Ir.Waiting) + " min" : rec || s == "paused" ? (Ir.Waiting > 0 ? Ir.Waiting + " min queued" : "up to date") : Ir.Last != "" ? "last recorded " + Ir.Last : "nothing today";
            float room = W - 36 - (s == "off" ? 120 : rec || s == "paused" ? 146 : 12);
            Hit dev = Hits.FirstOrDefault(h => h.Label == "devices");
            He.Text(g, He.Fit(head, He.Name, room), He.Name, dev != null && Over == dev ? t.Accent : t.Fg, 36, HeadH + 4); He.Text(g, He.Fit(line, He.Small, room), He.Small, bad ? t.Tension : t.Fg3, 36, HeadH + 22);
            foreach (Hit h in Hits) if (h.Label == "START IRIS" || h.Label == "STOP" || h.Label == "PAUSE" || h.Label == "RESUME") Button(g, h);
        }
        void DrawTabs(Graphics g)
        {
            Skin t = He.T; He.Fill(g, t.Muted, 0, HeadH + StripH, W, TabH); He.Fill(g, t.Border, 0, HeadH + StripH, W, 1); He.Fill(g, t.Border, 0, HeadH + StripH + TabH - 1, W, 1);
            for (int i = 0; i < Tabs.Length; i++)
            {
                Rectangle r = TabAt(i); bool on = i == Tab, alarm = i == 3 && (Ir.Alarm || Net.Bad != "") || i == 4 && Quota.Alarm; Hit h = Hits.FirstOrDefault(q => q.Label == "tab" + i);
                int due = Ir.Tasks.Open.Count(), count = due > 0 ? due : Ir.Moms.Count; string n = i == 2 && count > 0 ? " " + count : ""; float tw = He.Width(Tabs[i], He.SmallB) + He.Width(n, He.Small), x = r.X + (r.Width - tw) / 2;
                He.Text(g, Tabs[i], He.SmallB, on ? t.Fg : h != null && Over == h ? t.Accent : t.Fg3, x, r.Y + 7); He.Text(g, n, He.Small, t.Accent, x + He.Width(Tabs[i], He.SmallB), r.Y + 7);
                if (alarm) He.Fill(g, t.Tension, x + tw + 4, r.Y + 12, 4, 4);
                if (on) He.Fill(g, t.Accent, r.X + 6, r.Bottom - 2, r.Width - 12, 2);
            }
        }
        void DrawRows(Graphics g, double ms)
        {
            Skin t = He.T; int y = Body + 8 - (int)scroll; GraphicsState st = g.Save(); g.SetClip(new Rectangle(0, Body - 8, W, View + 8));
            foreach (Row r in rows)
            {
                if (y + Math.Max(r.H, r.Art == "" ? 0 : 160) > Body - 8 && y < Body + View)
                {
                    Hit h = r.Do == null ? null : Hits.FirstOrDefault(q => q.Do == r.Do);
                    if (r.Art != "") { Ascii a = Ascii.Get(r.Art); if (a != null) a.Draw(g, r.X, y, r.Shot >= 0 ? Ascii.Sand(r.Shot / 1000.0, ms) : a.At(ms), r.Art == "sand" ? t.Accent : t.Tension); }
                    if (r.Rule) He.Fill(g, t.Border, 14, y + r.H / 2, W - 28, 1);
                    if (r.Meter >= 0) He.Meter(g, new Rectangle(r.MX, y + 3, r.MW > 0 ? r.MW : W - 28, 13), Math.Min(1, r.Meter), r.Meter > 0.9 ? t.Tension : t.Accent);
                    if (r.Bars != null) DrawBars(g, r.Bars, r.X, y + 24, W - 18 - r.X);
                    if (r.Time != "") He.Text(g, r.Time, He.Small, t.Fg3, 14, y + 1);
                    if (r.Dot) He.Fill(g, t.Accent, r.X - 11, y + 7, 3, 3);
                    if (r.Glyph != "") He.Glyph(g, r.Glyph == "ok" ? "done" : r.Glyph, r.Glyph == "fail" ? t.Tension : r.Glyph == "idle" || r.Glyph == "tick" ? t.Fg3 : t.Accent, 14, y + 4, Motion ? ms : 0);
                    string fieldTag = r.Tag as string;
                    if (fieldTag != null && fieldTag.StartsWith("svc-field:", StringComparison.Ordinal))
                    {
                        string val = fieldTag == "svc-field:label" ? serviceLabel : fieldTag == "svc-field:kind" ? serviceKind : serviceEndpoint;
                        Rectangle fr = new Rectangle(112, y + 2, W - 112 - 14, Math.Max(16, r.H - 4));
                        He.Box(g, fr, t.Surface, t.Strong);
                        He.Text(g, He.Fit(val ?? "", He.Small, fr.Width - 12), He.Small, string.IsNullOrEmpty(val) ? t.Fg3 : t.Fg, fr.X + 6, fr.Y + 4);
                    }
                    if (r.Text != "" && r.Chip)
                    {
                        bool hot = h != null && Over == h && r.Do != null;
                        int cw = (int)He.Width(r.Text, r.F) + 16;
                        cw = Math.Min(cw, W - r.X - 10);
                        Rectangle cr = new Rectangle(r.X - 6, y, Math.Max(30, cw), r.H);
                        He.Box(g, cr, hot ? t.Focus : t.Surface, hot ? t.Accent : r.Do != null ? He.Mix(t.Accent, t.Surface, 0.4) : t.Border);
                        He.Text(g, He.Fit(r.Text, r.F, cr.Width - 12), r.F, hot ? t.Fg : r.Do != null ? t.Accent : t.Fg3, cr.X + 6, y + 2);
                    }
                    else if (r.Text != "") He.Text(g, r.Text, r.F, h != null && Over == h && r.Btn == "" ? t.Accent : Tone(r.Tone), r.X, r.MW > 0 ? y + 3 : y);
                    if (r.Right != "") He.Text(g, r.Right, He.Small, t.Fg3, W - 18 - He.Width(r.Right, He.Small), y + 3);
                    if (r.Btn != "" && h != null) { int bw = (int)He.Width(r.Btn, He.MonoB) + 18; Hit b = new Hit { R = new Rectangle(W - 16 - bw, y, bw, 22), Label = r.Btn }; bool was = Over == h; if (was) Over = b; Button(g, b); if (was) Over = h; }
                    if (r.Btn2 != "")
                    {
                        Hit h2 = r.Do2 == null ? null : Hits.FirstOrDefault(q => q.Do == r.Do2);
                        if (h2 != null)
                        {
                            int bw = (int)He.Width(r.Btn2, He.MonoB) + 18, bw1 = r.Btn == "" ? 0 : (int)He.Width(r.Btn, He.MonoB) + 18 + 6;
                            Hit b2 = new Hit { R = new Rectangle(W - 16 - bw1 - bw, y, bw, 22), Label = r.Btn2 };
                            bool was2 = Over == h2; if (was2) Over = b2; Button(g, b2); if (was2) Over = h2;
                        }
                    }
                }
                y += r.H;
            }
            g.Restore(st);
            if (Reach > 0) { double part = View / (Reach + View); He.Fill(g, t.Strong, W - 7, (float)(Body + (View - 8) * scroll / (Reach + View)), 2, (float)(View * part)); }
        }
        // One bar per check, newest right. A lost one is a full red bar.
        static void DrawBars(Graphics g, List<double> v, int x, int bottom, int w)
        {
            Skin t = He.T; He.Fill(g, t.Border, x, bottom, w, 1); double top = Math.Max(60, v.Max()); int n = Math.Min(v.Count, w / 4);
            for (int i = 0; i < n; i++) { double ms = v[v.Count - n + i]; int h = ms < 0 ? 20 : (int)Math.Max(2, 20 * ms / top); He.Fill(g, ms < 0 ? t.Tension : ms > 250 ? t.Fg : t.Accent, x + w - (n - i) * 4, bottom - h, 3, h); }
        }
        void DrawFoot(Graphics g, int count)
        {
            Skin t = He.T; int y = H - HeliosList.Foot; He.Fill(g, t.Muted, 0, y, W, HeliosList.Foot); He.Fill(g, t.Border, 0, y, W, 1);
            // What the gateway key has used, or what Iris used today while that is unknown.
            string a = Ir.Spend >= 0 ? Usd(Ir.Spend) : Ir.Known && Ir.Cost > 0 ? Usd(Ir.Cost) : count.ToString(), b = Ir.Spend >= 0 ? "LLM" : Ir.Known && Ir.Cost > 0 ? "TODAY" : count == 1 ? "SESSION" : "SESSIONS";
            He.Text(g, a, He.SmallB, t.Accent, 14, H - 23); He.Text(g, b, He.Small, t.Fg3, 14 + He.Width(a + " ", He.SmallB), H - 23);
            foreach (Hit h in Hits.Where(q => q.Label == "theme" || q.Label == "sound" || q.Label == "ask" || q.Label == "set" || q.Label == "lounge"))
            {
                He.Box(g, h.R, t.Surface, Over == h ? t.Accent : t.Strong); Color c = Over == h ? t.Fg : t.Fg2;
                if (h.Label == "ask") He.Text(g, "ASK", He.SmallB, Over == h ? t.Fg : t.Accent, h.R.X + (h.R.Width - He.Width("ASK", He.SmallB)) / 2, h.R.Y + 2);
                else if (h.Label == "lounge") He.Text(g, "LOUNGE", He.Small, c, h.R.X + (h.R.Width - He.Width("LOUNGE", He.Small)) / 2, h.R.Y + 2);
                else if (h.Label == "set") He.Text(g, "SET", He.Small, c, h.R.X + (h.R.Width - He.Width("SET", He.Small)) / 2, h.R.Y + 2);
                else if (h.Label == "theme") { He.Fill(g, t.Accent, h.R.X + 7, h.R.Y + 6, 6, 6); He.Text(g, t.Label.ToUpperInvariant(), He.Small, c, h.R.X + 19, h.R.Y + 2); }
                else
                {
                    int[] vu = { 4, 8, 5, 7 }; for (int i = 0; i < 4; i++) { int v = Px.Sound ? vu[i] : 2; He.Fill(g, Px.Sound ? t.Accent : t.Fg3, h.R.X + 7 + i * 3, h.R.Y + 13 - v, 2, v); }
                    He.Text(g, Px.Sound ? "SFX" : "OFF", He.Small, Px.Sound || Over == h ? c : t.Fg3, h.R.X + 21, h.R.Y + 2);
                }
            }
        }
        public static void Edge(Graphics g, int w, int h, Color hot)
        {
            He.Brackets(g, new Rectangle(0, 0, w, h), He.T.Strong, Math.Max(w, h)); He.Brackets(g, new Rectangle(0, 0, w, h), He.A(hot, 0.9), 12);
        }
        public static string Ago(double s) { return s < 60 ? Math.Max(0, (int)s) + "s" : s < 3600 ? (int)(s / 60) + "m" : s < 86400 ? (int)(s / 3600) + "h" : (int)(s / 86400) + "d"; }

        public string SelectedSessionId { get { return field.Selected; } }
        public bool HandleKey(Keys key) { return HandleKey(key, false); }
        public bool HandleKey(Keys key, bool shift)
        {
            if (Collapsed) return false;
            bool lost = focusLost; focusLost = false; if (lost && key == Keys.Enter) return true;
            if (key == Keys.Tab)
            {
                if (tabOrder.Count == 0) return false;
                int at = tabOrder.FindIndex(h => HitId(h) == focusId);
                int next = at < 0 ? (shift ? tabOrder.Count - 1 : 0) : (at + (shift ? -1 : 1) + tabOrder.Count) % tabOrder.Count;
                focusId = HitId(tabOrder[next]); Invalidate(); return true;
            }
            Hit focused = KeyboardFocus;
            if (key == Keys.Enter && focused != null && focused.Do != null) { focused.Do(); return true; }
            if (key == Keys.Escape && focused != null) { focusId = ""; Invalidate(); return true; }
            if (Tab != 0) return false;
            List<Sess> vis = field.Grouped ? new List<Sess>(field.Shown) : List().Take(MaxRows).ToList();
            if (key == Keys.Escape)
            {
                if (field.Selected == "") return false;
                field.ClearSelection(); Again(); return true;
            }
            if (vis.Count == 0) return false;
            int cur = vis.FindIndex(s => s.Id == field.Selected);
            if (key == Keys.Down)
            {
                int next = cur < 0 ? 0 : Math.Min(vis.Count - 1, cur + 1);
                focusId = ""; field.Select(vis[next].Id); Again(); return true;
            }
            if (key == Keys.Up)
            {
                int prev = cur < 0 ? vis.Count - 1 : Math.Max(0, cur - 1);
                focusId = ""; field.Select(vis[prev].Id); Again(); return true;
            }
            if (key == Keys.Enter)
            {
                if (cur >= 0) { Picked(vis[cur]); return true; }
                Sess target = vis.FirstOrDefault(s => s.Id == field.Focus) ?? vis[0];
                field.Select(target.Id); Again(); return true;
            }
            return false;
        }
        protected override void OnKeyDown(KeyEventArgs e) { if (!e.Control && !e.Alt && HandleKey(e.KeyCode, e.Shift)) { e.Handled = true; e.SuppressKeyPress = true; return; } base.OnKeyDown(e); }

        // Enter held down is one press: repeats would open and close a card, or flip a rule back and forth.
        void AdvanceServiceFocus(bool back)
        {
            int n = 5; svcFocus = svcFocus < 0 ? (back ? n - 1 : 0) : (svcFocus + (back ? -1 : 1) + n) % n;
            if (svcFocus == 0) { focusId = ""; if (svcLabelBox != null) svcLabelBox.Focus(); }
            else if (svcFocus == 1) { focusId = ""; if (svcKindBox != null) svcKindBox.Focus(); }
            else if (svcFocus == 2) { focusId = ""; if (svcEndpointBox != null) svcEndpointBox.Focus(); }
            else
            {
                Hit h = Hits.FirstOrDefault(x => x.Label == (svcFocus == 3 ? "ADD" : "CANCEL") && Equals(x.Tag, "svc-form:buttons"));
                if (h != null) { focusId = HitId(h); try { ActiveControl = null; Focus(); } catch { } Invalidate(); }
            }
        }
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (serviceAddOpen && (k & Keys.KeyCode) == Keys.Tab) { AdvanceServiceFocus((k & Keys.Shift) == Keys.Shift); return true; }
            if (serviceAddOpen && (k & Keys.KeyCode) == Keys.Escape) { CancelServiceAdd(); return true; }
            if (serviceAddOpen && svcFocus >= 3 && ((k & Keys.KeyCode) == Keys.Enter || (k & Keys.KeyCode) == Keys.Space)) { if (svcFocus == 3) SubmitServiceAdd(); else CancelServiceAdd(); return true; }
            if (k == Keys.Enter && (m.LParam.ToInt64() & 0x40000000) != 0) return true; return base.ProcessCmdKey(ref m, k);
        }

        /* ---- mouse ---- */
        protected override void OnVisibleChanged(EventArgs e) { if (Visible) servicesDue = DateTime.MinValue; clock.Enabled = Visible; base.OnVisibleChanged(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { if (Tab != 0 && !Collapsed) { scrollTo = Math.Max(0, Math.Min(Reach, scrollTo - e.Delta * 0.6)); clock.Interval = 15; } base.OnMouseWheel(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            focusId = ""; focusLost = false; base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && e.Y < HeadH * K && Down == null) { dragging = true; moved = false; grab = e.Location; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                if (!moved && Math.Abs(e.X - grab.X) + Math.Abs(e.Y - grab.Y) < 5) return;
                moved = true; Location = new Point(Left + e.X - grab.X, Top + e.Y - grab.Y); Relayout(); return;
            }
            base.OnMouseMove(e);
            if (e.Y < HeadH * K) Cursor = Cursors.Hand;
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging)
            {
                dragging = false;
                if (moved)
                {
                    Rectangle a = Screen.FromRectangle(Bounds).WorkingArea;
                    FromBottom = Top + Height / 2 > a.Y + a.Height / 2; AnchorX = Left; AnchorY = FromBottom ? Top + Height : Top; Place(); Moved();
                }
                else { Collapsed = !Collapsed; Build(); Moved(); }
            }
            base.OnMouseUp(e);
        }
    }

    // V031: a short, skippable goal prompt before a focus block starts.
    class GoalPrompt : Form
    {
        readonly TextBox goal = new TextBox();
        readonly Button start = new Button(), skip = new Button(), cancel = new Button();
        readonly Label title = new Label(), note = new Label();
        public Action<string> Done = delegate { };
        bool closed;
        public GoalPrompt()
        {
            Text = "Focus goal"; FormBorderStyle = FormBorderStyle.FixedToolWindow; StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false; TopMost = true; KeyPreview = true; MinimizeBox = false; MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.None; ClientSize = new Size(380, 138); BackColor = He.T.Bg; ForeColor = He.T.Fg;
            title.Text = "FOCUS GOAL"; title.Font = Theme.Font(8.25f, FontStyle.Bold); title.ForeColor = He.T.Accent; title.AutoSize = true; title.Location = new Point(16, 12);
            note.Text = "Optional. Enter starts. Skip starts without a goal."; note.Font = Theme.Font(8.5f, FontStyle.Regular); note.ForeColor = He.T.Fg3; note.AutoSize = true; note.Location = new Point(16, 32);
            goal.BorderStyle = BorderStyle.FixedSingle; goal.Font = He.Prose; goal.BackColor = He.T.Surface; goal.ForeColor = He.T.Fg; goal.MaxLength = 120; goal.Location = new Point(16, 58); goal.Size = new Size(348, 24); goal.AccessibleName = "Focus goal";
            start.Text = "START"; skip.Text = "SKIP"; cancel.Text = "CANCEL";
            StyleButton(start, true); StyleButton(skip, false); StyleButton(cancel, false);
            start.Location = new Point(160, 98); start.Size = new Size(64, 28);
            skip.Location = new Point(232, 98); skip.Size = new Size(56, 28);
            cancel.Location = new Point(296, 98); cancel.Size = new Size(68, 28);
            goal.TabIndex = 0; start.TabIndex = 1; skip.TabIndex = 2; cancel.TabIndex = 3;
            AcceptButton = start; CancelButton = cancel;
            start.Click += delegate { Submit(); };
            skip.Click += delegate { Skip(); };
            cancel.Click += delegate { Cancel(); };
            goal.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; e.Handled = true; Submit(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; e.Handled = true; Cancel(); }
            };
            Controls.Add(title); Controls.Add(note); Controls.Add(goal); Controls.Add(start); Controls.Add(skip); Controls.Add(cancel);
        }
        static void StyleButton(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat; b.UseVisualStyleBackColor = false; b.Font = Theme.Font(8.25f, FontStyle.Bold);
            b.BackColor = primary ? He.T.Accent : He.T.Surface; b.ForeColor = primary ? He.T.Invert : He.T.Fg2;
            b.FlatAppearance.BorderColor = primary ? He.T.Accent : He.T.Strong;
        }
        public string Goal { get { return (goal.Text ?? "").Trim(); } set { goal.Text = value ?? ""; } }
        public void Place(Rectangle by)
        {
            Rectangle a = by.IsEmpty ? Screen.PrimaryScreen.WorkingArea : Screen.FromRectangle(by).WorkingArea;
            int w = Width > 0 ? Width : 380, h = Height > 0 ? Height : 160;
            int x, y;
            if (by.IsEmpty) { x = a.Right - 14 - w; y = a.Bottom - 14 - h; }
            else
            {
                x = by.Right - w; y = by.Top - 8 - h;
                if (y < a.Y) { y = by.Bottom + 8; if (y + h > a.Bottom) y = Math.Max(a.Y, a.Bottom - h); }
            }
            Location = new Point(Math.Max(a.X, Math.Min(x, a.Right - w)), Math.Max(a.Y, Math.Min(y, a.Bottom - h)));
        }
        public void FocusInput() { goal.Focus(); goal.SelectAll(); }
        public void Submit() { if (closed) return; closed = true; string g = Goal; Done(g); Close(); }
        public void Skip() { if (closed) return; closed = true; Done(""); Close(); }
        public void Cancel() { if (closed) return; closed = true; Close(); }
    }

    // V014: edit a waiting task's prompt and folder; stays open with the error shown inline.
    class QueueEditBox : Form
    {
        readonly TextBox prompt = new TextBox(), folder = new TextBox();
        readonly Label title = new Label(), promptLabel = new Label(), folderLabel = new Label(), error = new Label();
        readonly Button save = new Button(), cancel = new Button(), browse = new Button();
        public Func<string, string, string> SaveCallback = delegate { return ""; };
        bool closed;
        public QueueEditBox()
        {
            Text = "Edit task"; FormBorderStyle = FormBorderStyle.FixedToolWindow; StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false; TopMost = true; KeyPreview = true; MinimizeBox = false; MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.None; ClientSize = new Size(440, 250); BackColor = He.T.Bg; ForeColor = He.T.Fg;
            title.Text = "EDIT TASK"; title.Font = Theme.Font(8.25f, FontStyle.Bold); title.ForeColor = He.T.Accent; title.AutoSize = true; title.Location = new Point(16, 10);
            promptLabel.Text = "PROMPT"; promptLabel.Font = Theme.Font(8f, FontStyle.Regular); promptLabel.ForeColor = He.T.Fg3; promptLabel.AutoSize = true; promptLabel.Location = new Point(16, 34);
            prompt.Multiline = true; prompt.AcceptsReturn = true; prompt.ScrollBars = ScrollBars.Vertical; prompt.WordWrap = true;
            prompt.BorderStyle = BorderStyle.FixedSingle; prompt.Font = He.Prose; prompt.BackColor = He.T.Surface; prompt.ForeColor = He.T.Fg; prompt.MaxLength = 20000;
            prompt.Location = new Point(16, 52); prompt.Size = new Size(408, 70); prompt.AccessibleName = "Task prompt";
            folderLabel.Text = "FOLDER"; folderLabel.Font = Theme.Font(8f, FontStyle.Regular); folderLabel.ForeColor = He.T.Fg3; folderLabel.AutoSize = true; folderLabel.Location = new Point(16, 130);
            folder.BorderStyle = BorderStyle.FixedSingle; folder.Font = He.Prose; folder.BackColor = He.T.Surface; folder.ForeColor = He.T.Fg; folder.MaxLength = 1000;
            folder.Location = new Point(16, 148); folder.Size = new Size(328, 24); folder.AccessibleName = "Task folder";
            browse.Text = "..."; browse.FlatStyle = FlatStyle.Flat; browse.UseVisualStyleBackColor = false; browse.Font = Theme.Font(8f, FontStyle.Bold);
            browse.BackColor = He.T.Surface; browse.ForeColor = He.T.Fg2; browse.FlatAppearance.BorderColor = He.T.Strong; browse.Location = new Point(350, 146); browse.Size = new Size(74, 28); browse.AccessibleName = "Choose folder";
            error.Location = new Point(16, 180); error.Size = new Size(408, 20); error.ForeColor = He.T.Tension; error.Font = Theme.Font(8.5f, FontStyle.Regular); error.Text = "";
            save.Text = "SAVE"; cancel.Text = "CANCEL";
            StyleButton(save, true); StyleButton(cancel, false);
            save.Location = new Point(356, 206); save.Size = new Size(68, 30);
            cancel.Location = new Point(272, 206); cancel.Size = new Size(76, 30);
            prompt.TabIndex = 0; folder.TabIndex = 1; browse.TabIndex = 2; save.TabIndex = 3; cancel.TabIndex = 4;
            AcceptButton = save; CancelButton = cancel;
            save.Click += delegate { TrySave(); };
            cancel.Click += delegate { Cancel(); };
            browse.Click += delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog { Description = "Folder for the task", SelectedPath = folder.Text, ShowNewFolderButton = false })
                    if (d.ShowDialog(this) == DialogResult.OK) folder.Text = Folders.Clean(d.SelectedPath);
            };
            prompt.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.Control && e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; e.Handled = true; TrySave(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; e.Handled = true; Cancel(); }
            };
            folder.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; e.Handled = true; TrySave(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; e.Handled = true; Cancel(); }
            };
            Controls.Add(title); Controls.Add(promptLabel); Controls.Add(prompt); Controls.Add(folderLabel); Controls.Add(folder); Controls.Add(browse); Controls.Add(error); Controls.Add(save); Controls.Add(cancel);
        }
        static void StyleButton(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat; b.UseVisualStyleBackColor = false; b.Font = Theme.Font(8.25f, FontStyle.Bold);
            b.BackColor = primary ? He.T.Accent : He.T.Surface; b.ForeColor = primary ? He.T.Invert : He.T.Fg2;
            b.FlatAppearance.BorderColor = primary ? He.T.Accent : He.T.Strong;
        }
        public string PromptText { get { return prompt.Text ?? ""; } set { prompt.Text = value ?? ""; } }
        public string FolderText { get { return folder.Text ?? ""; } set { folder.Text = value ?? ""; } }
        public string ErrorText { get { return error.Text ?? ""; } }
        public void SetValues(string promptText, string folderText) { PromptText = promptText; FolderText = folderText; }
        public string TrySave()
        {
            if (closed) return "";
            string err = SaveCallback(PromptText, FolderText) ?? "";
            error.Text = err;
            if (err == "") { closed = true; Close(); }
            return err;
        }
        public void Cancel() { if (closed) return; closed = true; Close(); }
        public void Place(Rectangle by)
        {
            Rectangle a = by.IsEmpty ? Screen.PrimaryScreen.WorkingArea : Screen.FromRectangle(by).WorkingArea;
            int w = Width > 0 ? Width : 440, h = Height > 0 ? Height : 272;
            int x, y;
            if (by.IsEmpty) { x = a.Right - 14 - w; y = a.Bottom - 14 - h; }
            else
            {
                x = by.Right - w; y = by.Top - 8 - h;
                if (y < a.Y) { y = by.Bottom + 8; if (y + h > a.Bottom) y = Math.Max(a.Y, a.Bottom - h); }
            }
            Location = new Point(Math.Max(a.X, Math.Min(x, a.Right - w)), Math.Max(a.Y, Math.Min(y, a.Bottom - h)));
        }
        public void FocusPrompt() { prompt.Focus(); prompt.SelectAll(); }
    }
}
