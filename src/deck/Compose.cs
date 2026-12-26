using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // The one window of the widget that takes the keyboard: an instruction for a session.
    class Compose : PixelForm
    {
        const int Wide = 420; int Tall { get { return fresh ? 240 : 214; } }
        readonly bool fresh;   // a task for a session that does not exist yet
        public Func<Sess, string, string, Task<string>> Later; public Action<Compose> Folder = delegate { };
        readonly Sess s; readonly TextBox box = new TextBox(); readonly Timer clock = new Timer();
        public Func<Sess, string, string, Task<string>> Send;
        string error = ""; bool busy, sentOk, wasOn, reading; Mic mic; readonly Timer ear = new Timer(); // ear runs while the microphone does
        protected override bool Typed { get { return true; } }

        public Compose(Sess s, bool fresh = false)
        {
            this.s = s; this.fresh = fresh; wasOn = s.Active; Text = fresh ? "New task, Vizor" : "Reply, Vizor";
            box.Multiline = true; box.BorderStyle = BorderStyle.None; box.Font = Theme.Font(10f * K, FontStyle.Regular); box.MaxLength = 20000; box.Text = s.Draft; box.AccessibleName = fresh ? "New task" : "Reply to " + Tracker.Name(s);
            box.BackColor = He.T.Surface; box.ForeColor = He.T.Fg; box.Bounds = new Rectangle(27 * K, 84 * K, (Wide - 54 - 62) * K, 62 * K);
            box.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Close(); }
                else if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; if (mic != null) Talk(); else Go(Send); }
                else if (e.Control && e.KeyCode == Keys.M) { e.SuppressKeyPress = true; Talk(); }
                else if (e.Control && e.KeyCode == Keys.A) { e.SuppressKeyPress = true; box.SelectAll(); }
            };
            box.TextChanged += delegate { error = ""; Build(); };
            Controls.Add(box); Build();
            ear.Interval = 50; ear.Tick += delegate { mic.Pump(); if (mic.Seconds >= Mic.Limit) Talk(); else Invalidate(); };
            clock.Interval = 500; clock.Tick += delegate { if (reading) Invalidate(); if (s.Active != wasOn) { wasOn = s.Active; Invalidate(); } }; clock.Start();
        }
        public void Ready() { Activate(); box.Focus(); box.SelectionStart = box.TextLength; }
        public void Place(Rectangle by, bool up)
        {
            Rectangle a = by.IsEmpty ? Screen.PrimaryScreen.WorkingArea : Screen.FromRectangle(by).WorkingArea;
            int x = (by.IsEmpty ? a.Right - 14 : by.Right) - Width, y = by.IsEmpty ? a.Bottom - 14 - Height : up ? by.Top - 8 - Height : by.Bottom + 8;
            if (y < a.Y || y + Height > a.Bottom) y = Math.Max(a.Y, Math.Min(by.Top, a.Bottom - Height)); // no room outside the widget: cover it
            Location = new Point(Math.Max(a.X, Math.Min(x, a.Right - Width)), y);
        }
        public Sess Task_ { get { return s; } }
        public void In(string folder) { s.Cwd = folder; error = ""; Build(); }
        // Press once to speak, again to stop. The words land in the box to be checked; nothing is sent by itself.
        async void Talk()
        {
            if (busy || reading) return; error = "";
            if (mic == null) { mic = new Mic(); error = mic.Start(); if (error != "") mic = null; else ear.Start(); Build(); box.Focus(); return; }
            ear.Stop(); Mic m = mic; mic = null; byte[] wav = m.Stop(); if (m.Seconds < 0.4 || m.Peak < 0.12) { error = "I heard nothing. Is the right microphone on?"; Build(); return; }
            reading = true; Build(); string text = "", bad = ""; try { text = await Voice.Hear(wav); } catch (InvalidOperationException e) { bad = e.Message; } catch (Exception e) { Log.Write("voice: " + e.GetType().Name); bad = "Transcribing failed. Try again, or type."; }
            if (IsDisposed) return; reading = false; if (text != "") { int at = box.SelectionStart; box.SelectedText = (at > 0 && !char.IsWhiteSpace(box.Text[at - 1]) ? " " : "") + text; }
            error = bad; Build(); box.Focus();
        }
        void Build()
        {
            Fresh(delegate
            {
                Hits.Add(new Hit { R = new Rectangle(Wide - 16 - 62, 80, 56, 26), Label = mic != null ? "STOP" : reading ? "..." : "VOICE", Style = mic != null ? 1 : 0, Off = busy || reading, Do = Talk });
                if (fresh)
                {
                    bool no = busy || mic != null || reading || box.Text.Trim() == "" || s.Cwd == "";
                    Hits.Add(new Hit { R = new Rectangle(16, 40, Wide - 32, 26), Label = "folder", Off = busy, Do = delegate { Folder(this); } });
                    Hits.Add(new Hit { R = new Rectangle(Wide - 16 - 104, Tall - 44, 104, 32), Label = busy ? "STARTING" : "RUN NOW", Style = 1, Off = no, Do = delegate { Go(Send); } });
                    Hits.Add(new Hit { R = new Rectangle(Wide - 16 - 104 - 10 - 124, Tall - 44, 124, 32), Label = "ADD TO QUEUE", Off = no, Do = delegate { Go(Later); } });
                    Hits.Add(new Hit { R = new Rectangle(16, Tall - 44, 88, 32), Label = "CANCEL", Off = busy, Do = Close }); return;
                }
                Hits.Add(new Hit { R = new Rectangle(Wide - 16 - 96, Tall - 44, 96, 32), Label = busy ? "SENDING" : "SEND", Style = 1, Off = busy || mic != null || reading || box.Text.Trim() == "", Do = delegate { Go(Send); } });
                Hits.Add(new Hit { R = new Rectangle(Wide - 16 - 96 - 10 - 88, Tall - 44, 88, 32), Label = "CANCEL", Off = busy, Do = Close });
            });
            SetSize(Wide, Tall); Invalidate();
        }
        async void Go(Func<Sess, string, string, Task<string>> how)
        {
            string text = box.Text.Trim(), key = fresh ? s.Cwd + "\n" + text : text; if (busy || mic != null || reading || text == "") return;
            if (fresh && s.Cwd == "") { error = "Choose a folder first."; Build(); return; }
            if (key != s.SentText) { s.SentText = key; s.SentId = Guid.NewGuid().ToString("N"); } // the same text again is a retry, and must not run twice
            busy = true; error = ""; box.ReadOnly = true; box.BackColor = He.T.Surface; Build();
            string bad = await how(s, text, s.SentId);
            if (bad == "") { sentOk = true; s.Draft = s.SentText = ""; if (!IsDisposed) Close(); return; }
            s.Draft = text; if (IsDisposed) return;
            busy = false; box.ReadOnly = false; error = bad; Build(); box.Focus();
        }
        public override void Draw(Graphics g)
        {
            Skin t = He.T; g.Clear(t.Bg); He.Fill(g, t.Muted, 0, 0, W, 34); He.Fill(g, t.Border, 0, 33, W, 1);
            He.Glyph(g, "wait", t.Accent, 16, 11, 0); He.Track(g, fresh ? "NEW TASK" : "REPLY", He.MonoB, t.Accent, 36, 9, 1.2f);
            if (!fresh) He.Text(g, He.Fit(Tracker.Name(s), He.Title, W - 32), He.Title, t.Fg, 16, 43);
            else
            {
                Hit f = Hits.First(h => h.Label == "folder"); bool hot = Over == f; He.Box(g, f.R, t.Surface, hot ? t.Accent : t.Strong); He.Text(g, "IN", He.SmallB, t.Accent, 26, 46);
                He.Text(g, s.Cwd == "" ? "Choose a folder" : Folders.Tail(s.Cwd, He.Small, W - 32 - 60), He.Small, s.Cwd == "" ? t.Fg2 : t.Fg, 48, 46); for (int i = 0; i < 4; i++) { He.Fill(g, t.Fg3, W - 34 + i, 51 + i, 1, 1); He.Fill(g, t.Fg3, W - 28 - i, 51 + i, 1, 1); }
            }
            He.Box(g, new Rectangle(16, 74, W - 32, 82), t.Surface, t.Accent);
            if (mic != null)
            {
                // The last two seconds of real loudness, newest right.
                int n = Math.Min(18, mic.Levels.Count); for (int i = 0; i < n; i++) { int v = Math.Max(1, (int)(20 * mic.Levels[mic.Levels.Count - n + i])); He.Fill(g, i == n - 1 ? t.Fg : t.Accent, W - 24 - (n - i) * 3, 128 - v / 2, 2, v); }
                string at = ((int)mic.Seconds / 60) + ":" + ((int)mic.Seconds % 60).ToString("00"); He.Text(g, at, He.Small, t.Fg3, W - 50 - He.Width(at, He.Small) / 2, 140);
            }
            else if (reading) He.Act(g, "think", t.Accent, W - 61, 116, PixelForm.Motion ? (DateTime.Now - DateTime.Today).TotalMilliseconds : 700);
            string say = error != "" ? error : mic != null ? "Listening. Enter or STOP ends it." : reading ? "Turning speech into text." : fresh ? "Enter runs it now. The queue runs one task at a time." : s.Active ? "Runs after this turn." : "Enter sends.";
            He.Text(g, He.Fit(say, He.Prose, fresh ? W - 32 : W - 32 - 204), He.Prose, error != "" ? t.Tension : t.Fg3, 16, fresh ? 166 : H - 37);
            foreach (Hit h in Hits) if (h.Label != "folder") Button(g, h);
            Hud.Edge(g, W, H, t.Accent);
        }
        protected override void OnFormClosed(FormClosedEventArgs e) { if (!sentOk) s.Draft = box.Text; clock.Dispose(); ear.Dispose(); if (mic != null) mic.Dispose(); base.OnFormClosed(e); }
    }
}
