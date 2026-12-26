using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Vizor
{
    /* Dev-only: --demo <state> --shot <png>. No tray, hotkeys, or history writes. Answer states
       are composited over a half-dark, half-light backdrop, so the real desktop is never captured.
       "live" states make a real request: --ask <question> [--image <screenshot>]. */
    public partial class PaletteForm
    {
        public static string DemoAsk, DemoImage, DemoLang, DemoTheme;

        const string Sample = "There are **two probes** with different jobs:\n\n- **Liveness** checks whether the process is still alive. If it fails, the container is **restarted**.\n- **Readiness** checks whether the app can take traffic. If it fails, the pod is *removed from the service* without a restart.\n\n## Example\n```yaml\nlivenessProbe:\n  httpGet: { path: /healthz, port: 4000 }\n```\n1. Check the database only in `readiness`.\n2. Allow startup time with `initialDelaySeconds`.";

        public void RunDemo()
        {
            string st = DemoState;
            if (DemoLang != null) cfg.language = DemoLang;
            if (DemoTheme != null) cfg.theme = DemoTheme;
            ApplyLook();
            if (st == "point" || st.StartsWith("answer") || st.StartsWith("live")) { DemoInk(st); return; }
            if (st == "screen") using (Bitmap b = Backdrop(1920, 1080)) AttachShot(ScreenShot.From(new Bitmap(b)));
            if (st == "hermes") { toHermes = true; SetCue(); }
            if (st == "lens") lensPinned = new Point(Theme.P(560), Theme.P(150));
            ShowPalette();
            if (st.StartsWith("settings")) OpenSettings();
            if (st.StartsWith("settings-")) { draft.Use(st.Substring(9)); pickProvider.Select(draft.provider); PopulateProvider(); LayoutActive(); if (draft.provider == Providers.Go) ShowUsage(new int[] { 8, 31, 26 }); }
            After(900, delegate
            {
                using (Bitmap bmp = new Bitmap(Width, Height))
                {
                    using (Graphics g = Graphics.FromImage(bmp)) g.CopyFromScreen(Location, Point.Empty, Size);
                    if (DemoShot != null) bmp.Save(DemoShot, ImageFormat.Png);
                }
                Quit();
            });
        }

        void DemoInk(string st)
        {
            AnswerWindow.Warm();
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            if (st.StartsWith("live"))
            {
                StartAsk(DemoAsk ?? "explain TCP vs UDP briefly", DemoImage != null ? ScreenShot.From(new Bitmap(DemoImage)) : null);
                int n = 0;
                Timer w = new Timer();
                w.Interval = 700;
                w.Tick += delegate { Shot(n++); if ((current != null && current.Done) || n > 85) { w.Stop(); After(2500, delegate { Shot(n); if (DemoImage != null && DemoShot != null) using (Bitmap c = new Bitmap(DemoImage)) { StampPointer(c); c.Save(DemoShot, ImageFormat.Png); } Log("demo live " + (current == null ? "?" : current.Error ?? current.Meta)); Quit(); }); } };
                w.Start();
                return;
            }
            if (st == "point")
            {
                Rectangle scr = new Rectangle(0, 0, 1600, 900);
                Rectangle[] boxes = { new Rectangle(300, 200, 34, 34), new Rectangle(1330, 90, 150, 40), new Rectangle(620, 560, 180, 220), new Rectangle(40, 640, 900, 44) };
                string[] names = { "Notifications", "New pipeline", "Jantung", "migrate-db" };
                Bitmap page = Backdrop(scr.Width, scr.Height);
                for (int i = 0; i < boxes.Length; i++)
                {
                    int k = i;
                    After(100 + i * 1500, delegate { pointer.Point(boxes[k], names[k], 95, scr, Rectangle.Empty, null, null); });
                    foreach (int ms in new int[] { 380, 750, 1350 }) { int m = ms; After(100 + i * 1500 + m, delegate { if (m == 1350) StampPointer(page); else using (Bitmap c = new Bitmap(page)) { StampPointer(c); c.Save(DemoShot.Replace(".png", "_" + k + "_" + m + ".png"), ImageFormat.Png); } }); }
                }
                After(boxes.Length * 1500 + 200, delegate { page.Save(DemoShot, ImageFormat.Png); Quit(); });
                return;
            }
            if (st == "answerfade")
            {
                // 2 s linger, fade starts, a hold (same path as hover) brings it back, then it leaves.
                bool hold = false;
                answer.Hold = delegate { return hold; };
                answer.Begin(wa, "");
                cfg.answerSeconds = 2;
                ShowDone("A short answer.", "", null);
                double t0 = Motion.NowMs;
                Timer probe = new Timer();
                probe.Interval = 500;
                probe.Tick += delegate
                {
                    double t = Motion.NowMs - t0;
                    hold = t > 5000 && t < 7000;
                    Log("fade t=" + (t / 1000).ToString("0.0") + " opacity=" + answer.CurrentOpacity.ToString("0.00") + (hold ? " hold" : ""));
                    if (t > 17000) Quit();
                };
                probe.Start();
                return;
            }
            answer.Begin(wa, Lang.T("Thinking"));
            answer.SetActions(Lang.T("Stop"), (Action)delegate { });
            if (st == "answererror") { After(500, delegate { answer.Finish(Lang.T("**Could not answer**\n") + Lang.T("Could not reach the model server. Check your connection or the API address, then try again."), "", true); answer.SetActions(Lang.T("Try again"), (Action)delegate { }, Lang.T("Settings"), (Action)delegate { }, Lang.T("Close"), (Action)delegate { }); }); After(2200, delegate { Shot(0); Quit(); }); return; }
            string text = Sample;
            if (DemoAsk != null) text = DemoAsk;
            if (st == "answerlong") for (int i = 0; i < 4; i++) text += "\n\n" + Sample;
            int pos = 0;
            Timer feed = new Timer();
            feed.Interval = 30;
            feed.Tick += delegate
            {
                pos = Math.Min(text.Length, pos + (st == "answerlong" ? 24 : 9));
                if (pos < text.Length) answer.SetText(text.Substring(0, pos));
                else { feed.Stop(); ShowDone(text, "deepseek-v4.1-flash  2.4s", null); }
            };
            int[] at = { 180, 420, 800, 1150, 1500, 1900, 2600, 6000 };
            for (int i = 0; i < at.Length; i++) { int k = i; After(at[i], delegate { Shot(k); if (k == at.Length - 1) { Log("answer " + answer.FrameStats); Quit(); } }); }
            After(700, delegate { feed.Start(); });
        }

        void StampPointer(Bitmap page)
        {
            using (Bitmap s = pointer.Active ? pointer.Snapshot() : null)
                if (s != null) using (Graphics g = Graphics.FromImage(page)) g.DrawImage(s, new Rectangle(pointer.Area.Location, s.Size));
        }

        static Bitmap Backdrop(int w, int h)
        {
            Bitmap b = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.FromArgb(38, 42, 50));
                g.FillRectangle(Brushes.White, 0, 0, w, h / 2);
                using (Font f = new Font("Segoe UI", 10f)) for (int y = 8; y < h; y += 26) g.DrawString("text from another app behind the answer, line " + y + " lorem ipsum dolor sit amet", f, y < h / 2 ? Brushes.DimGray : Brushes.Silver, 6, y);
            }
            return b;
        }

        void Shot(int k)
        {
            if (DemoShot == null) return;
            using (Bitmap s = answer.Snapshot())
            {
                if (s == null) return;
                using (Bitmap b = Backdrop(s.Width, s.Height))
                {
                    using (Graphics g = Graphics.FromImage(b)) g.DrawImageUnscaled(s, 0, 0);
                    b.Save(Path.Combine(Path.GetDirectoryName(DemoShot), Path.GetFileNameWithoutExtension(DemoShot) + "_" + k + ".png"), ImageFormat.Png);
                }
            }
        }

        static void After(int ms, Action run)
        {
            Timer t = new Timer();
            t.Interval = ms;
            t.Tick += delegate { t.Stop(); t.Dispose(); run(); };
            t.Start();
        }

        void Quit() { exiting = true; Application.ExitThread(); }
    }
}
