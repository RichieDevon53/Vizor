using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Vizor.Deck
{
    // One notification. Prompts stay until answered; finished turns leave by themselves.
    class Card : PixelForm
    {
        public const int Wide = 420; const int MaxLines = 9;
        public readonly Prompt Q; public readonly Sess S; readonly bool sticky; public readonly bool Notice;
        public Action<Sess> Reply = delegate { }; public Func<Sess, System.Threading.Tasks.Task<string>> Halt; string note = ""; bool halting;
        // Only a real session can be answered; the minutes of a meeting cannot.
        bool Talk { get { return S != null && S.Id != null && S.Head == ""; } }
        public Action<Card> Gone = delegate { }; public Func<Prompt, string, System.Threading.Tasks.Task> Answer;
        readonly Timer clock = new Timer(); readonly DateTime born = DateTime.Now; DateTime hideAt;
        List<string> lines; string why, head, title; int scroll, bodyY, factsY; Color accent; List<string[]> facts = new List<string[]>();
        public Point Goal; double slide = 60; public bool Leaving; DateTime last = DateTime.Now;

        public Card(Prompt q, Sess s, bool sticky, bool notice = false)
        {
            Q = q; S = s; this.sticky = sticky || notice; Notice = notice; Restyle();
                    hideAt = DateTime.Now.AddSeconds(9);
            clock.Interval = 40; clock.Tick += Tick;
        }
        // Everything that depends on the theme; called again when the theme changes.
        public void Restyle() { why = ""; scroll = 0; Measure(); Build(); }
        // A finished turn is not proof that its work passed; evidence stays scoped to tests.
        static string ResultHead(Sess s)
        {
            if (s.Active) return "LAST REPLY";
            if (Tracker.Failed(s)) return "FAILED";
            if (Tracker.Stopped(s)) return "STOPPED";
            if (s.Did.Tests.Any(r => r.Bad)) return "TESTS FAILED";
            if (s.Steps.Any(step => !step.Done)) return "WORK REMAINS";
            if (!s.Seen || s.Did.Partial || s.Outcome != "completed" || s.Did.Tests.Any(r => !r.Ok)) return "RESULT UNCLEAR";
            if (s.Did.Tests.Count > 0 && s.Did.Tests.All(r => r.Ok)) return "TESTS PASSED";
            return "TURN FINISHED";
        }
        void Measure()
        {
            Skin t = He.T; bool ap = Q != null && Q.Kind == "approval"; title = He.Fit(Q != null ? Q.Title : Tracker.Name(S), He.Title, Wide - 32);
            if (Q != null)
            {
                head = ap ? "APPROVAL" : Q.Kind == "clarify" ? "QUESTION" : "NEEDS YOU"; accent = ap || Q.Kind == "other" ? t.Tension : t.Accent;
                lines = ap ? He.Wrap(Px.Clean(Q.Text), He.Mono, Wide - 54) : He.Wrap(Px.Prose(Q.Text), He.Prose, Wide - 32);
                if (ap) why = He.Fit(Q.Why, He.Small, Wide - 34);
            }
            else if (Notice)
            {
                head = "MAY BE STUCK"; accent = t.Tension; lines = He.Wrap("Nothing new for " + Hud.Ago(S.Quiet) + ". Last seen: " + Px.Prose(S.DoingText), He.Prose, Wide - 32);
            }
            else
            {
                head = S.Head != "" ? S.Head : ResultHead(S); bool bad = head == "FAILED" || head == "STOPPED" || head == "TESTS FAILED" || head == "WORK REMAINS";
                accent = bad ? t.Tension : head == "TESTS PASSED" ? He.Good : S.Head != "" ? t.Accent : t.Fg2;
                facts = Talk && S.Seen && !S.Active ? S.Did.Say(S.Steps) : new List<string[]>();
                string r = Px.Prose(S.LastReply); lines = He.Wrap(r == "" ? "No reply text." : r, He.Prose, Wide - 32);
                if (!sticky && lines.Count > 3) { lines = lines.Take(3).ToList(); lines[2] = He.Fit(lines[2] + " ........", He.Prose, Wide - 32); }
            }
        }
        int Rows { get { return Math.Min(MaxLines, lines.Count); } }

        public void Build()
        {
            int h = 0; Fresh(delegate { h = Lay(); });
            SetSize(Wide, h); Invalidate();
        }
        Ascii Art { get { return S == null || S.Art == "" ? null : Ascii.Get(S.Art); } }
        bool Young { get { return (DateTime.Now - born).TotalMilliseconds < 600; } }
        bool Guard { get { return Q.Sending || Young; } }
        async void Halt_()
        {
            halting = true; note = ""; Build(); string bad = await Halt(S); if (Leaving || IsDisposed) return;
            halting = false; note = bad == "" ? "" : bad; if (bad == "") Exit(); else Build();
        }
        int Lay()
        {
            Hits.Add(new Hit { R = new Rectangle(Wide - 34, 7, 24, 22), Label = "x", Do = Exit });
            bool ap = Q != null && Q.Kind == "approval"; int lh = 18; bodyY = 74 + (Art != null ? Art.High + 14 : 0); int y = bodyY + Rows * lh + (ap ? 22 : 10);
            if (why != "") y += 20;
            if (lines.Count > MaxLines) { Hits.Add(new Hit { R = new Rectangle(16, y - 4, Wide - 32, 20), Label = "scroll", Do = delegate { ScrollBy(scroll + MaxLines >= lines.Count ? -lines.Count : MaxLines - 1); } }); y += 22; }
            if (Q == null)
            {
                if (!Talk && S.Offer != "") { Hits.Add(new Hit { R = new Rectangle(16, y, (int)He.Width(S.Offer, He.MonoB) + 28, 32), Label = S.Offer, Style = 1, Off = Young, Do = delegate { Action a = S.Take; Exit(); if (a != null) a(); } }); return y + 46; }
                if (!Talk) return y + 8;
                factsY = y; if (facts.Count > 0) y += facts.Count * 18 + 10;
                bool run = S.Active; int bw = run ? (Wide - 42) / 2 : 120;
                Hits.Add(new Hit { R = new Rectangle(16, y, bw, 32), Label = "REPLY", Off = Young, Do = delegate { Reply(S); } });
                if (run) Hits.Add(new Hit { R = new Rectangle(26 + bw, y, bw, 32), Label = halting ? "STOPPING" : "STOP", Style = 2, Off = Young || halting, Do = Halt_ });
                y += 42; if (note != "") y += 20; return y + 4;
            }
            if (ap)
            {
                int w = (Wide - 42) / 2;
                Hits.Add(new Hit { R = new Rectangle(16, y, w, 32), Label = Q.Sending ? "SENDING" : "ALLOW ONCE", Style = 1, Off = Guard || !Q.Choices.Contains("once"), Do = delegate { Answer(Q, "once"); } });
                Hits.Add(new Hit { R = new Rectangle(26 + w, y, w, 32), Label = "DENY", Style = 2, Off = Guard, Do = delegate { Answer(Q, "deny"); } });
                y += 42;
            }
            else if (Q.Kind == "clarify" && !Q.Multi && Q.Choices.Count > 0)
            {
                int n = 0;
                foreach (string choice in Q.Choices)
                {
                    string c = choice; List<string> l = He.Wrap(Px.Prose(c), He.Prose, Wide - 32 - 50);
                    Hits.Add(new Hit { R = new Rectangle(16, y, Wide - 32, l.Count * 17 + 14), Lines = l, Style = ++n, Off = Guard, Do = delegate { Answer(Q, c); } }); y += l.Count * 17 + 19;
                }
                y += 5;
            }
            else y += 26;
            if (Q.Error != "") y += 18 * He.Wrap(Q.Error, He.Prose, Wide - 32).Count + 4;
            return y + (Q.Timeout > 0 ? 24 : 6);
        }
        string StatusGlyph
        {
            get
            {
                if (Q != null) return "wait";
                if (Notice || head == "FAILED" || head == "STOPPED" || head == "TESTS FAILED") return "fail";
                if (head == "RESULT UNCLEAR" || head == "WORK REMAINS") return "unclear";
                if (S != null && S.Active && S.Head == "") return "run";
                if ((S != null && S.Head != "") || head == "TESTS PASSED") return "done";
                return "open";
            }
        }
        public override void Draw(Graphics g)
        {
            Skin t = He.T; double age = Motion ? (DateTime.Now - born).TotalMilliseconds : 1e9; bool ap = Q != null && Q.Kind == "approval"; g.Clear(t.Bg);
            He.Fill(g, t.Muted, 0, 0, W, 34); He.Fill(g, t.Border, 0, 33, W, 1);
            string glyph = StatusGlyph;
            He.Glyph(g, glyph, accent, 16, 11, age);
            float x = He.Track(g, head, He.MonoB, accent, 36, 9, 1.2f) + 8; 
            if (Talk) He.Print(g, Folders.Tail(S.Cwd, He.Small, W - 50 - x), He.Small, t.Fg2, accent, x, 10, age, 20, 220);
            Hit c = Hits[0]; Color cc = Over == c ? accent : t.Fg3; for (int i = 0; i < 9; i++) { He.Fill(g, cc, c.R.X + 8 + i, c.R.Y + 6 + i, 1, 1); He.Fill(g, cc, c.R.X + 16 - i, c.R.Y + 6 + i, 1, 1); }
            He.Print(g, title, He.Title, t.Fg, accent, 16, 43, age, 0, 170);
            if (Art != null) { Art.Draw(g, (W - Art.Wide) / 2, 74, Motion ? (int)Math.Min(age / 100, Art.Frames - 1) : 20, accent); string all = S.Hint; He.Text(g, all, He.Name, t.Fg, (W - He.Width(all, He.Name)) / 2, 74 + Art.High / 2 - 8); }
            if (ap) He.Box(g, new Rectangle(16, bodyY, W - 32, Rows * 18 + 14), t.Muted, t.Border);
            for (int i = 0; i < Rows; i++) He.Print(g, lines[scroll + i], ap ? He.Mono : He.Prose, t.Fg, accent, ap ? 26 : 16, bodyY + (ap ? 7 : 0) + i * 18, age, i * 40, 260);
            for (int i = 0; Q == null && !Notice && i < facts.Count; i++)
            {
                Color f = facts[i][0] == "!" ? t.Tension : facts[i][0] == "a" ? t.Accent : t.Fg2; He.Fill(g, f, 17, factsY + i * 18 + 7, 4, 4);
                He.Print(g, He.Fit(facts[i][1], He.Small, W - 46), He.Small, facts[i][0] == "3" ? t.Fg2 : t.Fg, accent, 29, factsY + i * 18 + 2, age, 120 + i * 40, 220);
            }
            if (why != "") He.Print(g, why, He.Small, t.Fg2, accent, 17, bodyY + Rows * 18 + 20, age, 55, 165);
            foreach (Hit h in Hits.Skip(1))
                if (h.Label == "scroll") { int rest = lines.Count - scroll - MaxLines; He.Text(g, rest > 0 ? "+" + rest + " LINES, CLICK OR SCROLL" : "END, CLICK FOR THE TOP", He.SmallB, t.Accent, 17, h.R.Y + 1); }
                else Button(g, h);
            if (note != "") He.Text(g, He.Fit(note, He.Prose, W - 32), He.Prose, t.Tension, 16, H - 24);
            if (Q != null)
            {
                if (Q.Kind == "other" || (Q.Kind == "clarify" && (Q.Multi || Q.Choices.Count == 0))) He.Text(g, "Answer this one in Hermes.", He.Prose, t.Fg2, 16, bodyY + Rows * 18 + 10);
                int foot = Q.Timeout > 0 ? 24 : 6;
                if (Q.Error != "") { List<string> e = He.Wrap(Q.Error, He.Prose, Wide - 32); for (int i = 0; i < e.Count; i++) He.Text(g, e[i], He.Prose, t.Tension, 16, H - foot - (e.Count - i) * 18); }
                if (Q.Timeout > 0)
                {
                    double left = Math.Max(0, Q.Timeout - (DateTime.Now - Q.Seen).TotalSeconds); string s2 = (int)left / 60 + ":" + ((int)left % 60).ToString("00") + " LEFT"; float w = He.Width(s2, He.Small);
                    He.Meter(g, new Rectangle(16, H - 24, (int)(W - 44 - w), 13), left / Q.Timeout * He.Quart((age - 100) / 330), accent); He.Text(g, s2, He.Small, t.Fg2, W - 16 - w, H - 26);
                }
            }
            double life = Q != null || sticky ? 1 : He.Clamp((hideAt - DateTime.Now).TotalSeconds / 9), surge = Math.Exp(-5.5 * age / 1000);
            Hud.Edge(g, W, H, accent);
            if (glyph == "unclear") He.DashLine(g, accent, 0, 0, (float)(W * life), 2, 6, 4);
            else He.Fill(g, accent, 0, 0, (float)(W * life), 2);
            if (surge > 0.02) { He.Brackets(g, new Rectangle(0, 0, W, H), He.A(accent, surge), Math.Max(W, H)); He.Brackets(g, new Rectangle(1, 1, W - 2, H - 2), He.A(accent, surge), Math.Max(W, H)); }
        }

        void RefreshPinned()
        {
            string oldHead = head, oldTitle = title; Color oldAccent = accent;
            List<string> oldLines = lines; List<string[]> oldFacts = facts;
            Measure();
            bool sameFacts = oldFacts.Count == facts.Count && oldFacts.Zip(facts, (a, b) => a.SequenceEqual(b)).All(same => same);
            if (oldHead == head && oldTitle == title && oldAccent == accent && oldLines.SequenceEqual(lines) && sameFacts) return;
            scroll = Math.Max(0, Math.Min(scroll, Math.Max(0, lines.Count - MaxLines)));
            Build();
        }
        void ScrollBy(int by) { scroll = Math.Max(0, Math.Min(lines.Count - MaxLines, scroll + by)); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { if (lines.Count > MaxLines) ScrollBy(e.Delta > 0 ? -2 : 2); base.OnMouseWheel(e); }
        public void Go() { hideAt = DateTime.Now.AddSeconds(9); /* it may have waited */ if (!Motion) slide = 0; Spot(); Show(); clock.Start(); }
        Point Where { get { return new Point(Goal.X + (int)slide * K, Goal.Y); } }
        void Spot() { Location = Where; }
        bool armed;
        void Tick(object o, EventArgs e)
        {
            Frame++;
            DateTime now = DateTime.Now; double dt = Math.Min(0.1, (now - last).TotalSeconds); last = now;
            slide = slide < 0.5 ? 0 : He.Ease(slide, 0, 17, dt); clock.Interval = (now - born).TotalMilliseconds < 1000 ? 15 : Q == null && !sticky ? 33 : 200; Invalidate();
            if (Location != Where) Spot();
            if (!armed && (DateTime.Now - born).TotalMilliseconds > 620) { armed = true; if (Q != null || Talk || S.Offer != "") Build(); }
            if (Q == null && sticky && Talk && !Notice && Frame % 5 == 0) RefreshPinned();
            if (Q == null && !sticky)
            {
                if (Bounds.Contains(Cursor.Position)) hideAt = DateTime.Now.AddSeconds(3);
                else if (DateTime.Now > hideAt) { Exit(); return; }
            }
        }
        public void Exit() { if (Leaving) return; Leaving = true; clock.Stop(); Gone(this); Hide(); BeginInvoke((Action)Dispose); }
        protected override void Dispose(bool d) { if (d) clock.Dispose(); base.Dispose(d); }
    }
}
