using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Inky
{
    /* Dev-only: --demo <state> --shot <png>. No tray, hotkeys, or history writes. Ink states
       are composited over a half-dark, half-light backdrop, so the real desktop is never captured.
       "live" states make a real request: --ask <question> [--image <screenshot>]. */
    public partial class PaletteForm
    {
        public static string DemoAsk, DemoImage;

        const string Sample = "Ada **dua probe** dengan tugas berbeda:\n\n- **Liveness** mengecek apakah proses masih hidup. Kalau gagal, container **di-restart**.\n- **Readiness** mengecek apakah app siap menerima trafik. Kalau gagal, pod *dikeluarkan dari service* tanpa restart.\n\n## Contoh\n```yaml\nlivenessProbe:\n  httpGet: { path: /healthz, port: 4000 }\n```\n1. Cek database hanya di `readiness`.\n2. Beri jeda awal lewat `initialDelaySeconds`.";

        public void RunDemo()
        {
            string st = DemoState;
            if (st.StartsWith("ink") || st.StartsWith("live")) { DemoInk(st); return; }
            if (st == "screen") using (Bitmap b = Backdrop(1920, 1080)) AttachShot(ScreenShot.From(new Bitmap(b)));
            ShowPalette();
            if (st == "settings") OpenSettings();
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
            InkWindow.Warm();
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            if (st.StartsWith("live"))
            {
                StartAsk(DemoAsk ?? "jelaskan beda TCP dan UDP, singkat", DemoImage != null ? ScreenShot.From(new Bitmap(DemoImage)) : null);
                int n = 0;
                Timer w = new Timer();
                w.Interval = 700;
                w.Tick += delegate { Shot(n++); if ((current != null && current.Done) || n > 85) { w.Stop(); After(1500, delegate { Shot(n); Log("demo live " + (current == null ? "?" : current.Error ?? current.Meta)); Quit(); }); } };
                w.Start();
                return;
            }
            if (st == "inkfade")
            {
                // 2 s linger, fade starts, a hold (same path as hover) brings it back, then it leaves.
                bool hold = false;
                ink.Hold = delegate { return hold; };
                ink.Begin(wa, "");
                cfg.answerSeconds = 2;
                ShowDone("Jawaban singkat.", "", null);
                double t0 = Motion.NowMs;
                Timer probe = new Timer();
                probe.Interval = 500;
                probe.Tick += delegate
                {
                    double t = Motion.NowMs - t0;
                    hold = t > 5000 && t < 7000;
                    Log("fade t=" + (t / 1000).ToString("0.0") + " opacity=" + ink.CurrentOpacity.ToString("0.00") + (hold ? " hold" : ""));
                    if (t > 17000) Quit();
                };
                probe.Start();
                return;
            }
            ink.Begin(wa, "Berpikir");
            ink.SetActions("Berhenti", (Action)delegate { });
            if (st == "inkerror") { After(500, delegate { ink.Finish("**Gagal menjawab**\nTidak bisa terhubung ke server model. Cek internet atau alamat API, lalu coba lagi.", ""); ink.SetActions("Coba lagi", (Action)delegate { }, "Pengaturan", (Action)delegate { }, "Tutup", (Action)delegate { }); }); After(2200, delegate { Shot(0); Quit(); }); return; }
            string text = Sample;
            if (st == "inklong") for (int i = 0; i < 4; i++) text += "\n\n" + Sample;
            int pos = 0;
            Timer feed = new Timer();
            feed.Interval = 30;
            feed.Tick += delegate
            {
                pos = Math.Min(text.Length, pos + (st == "inklong" ? 24 : 9));
                if (pos < text.Length) ink.SetText(text.Substring(0, pos));
                else { feed.Stop(); ShowDone(text, "deepseek-v4.1-flash  2.4s", null); }
            };
            int[] at = { 180, 420, 800, 1150, 1500, 1900, 2600, 6000 };
            for (int i = 0; i < at.Length; i++) { int k = i; After(at[i], delegate { Shot(k); if (k == at.Length - 1) { Log("ink " + ink.FrameStats); Quit(); } }); }
            After(700, delegate { feed.Start(); });
        }

        static Bitmap Backdrop(int w, int h)
        {
            Bitmap b = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.FromArgb(38, 42, 50));
                g.FillRectangle(Brushes.White, 0, 0, w, h / 2);
                using (Font f = new Font("Segoe UI", 10f)) for (int y = 8; y < h; y += 26) g.DrawString("teks aplikasi lain di belakang jawaban, baris " + y + " lorem ipsum dolor sit amet", f, y < h / 2 ? Brushes.DimGray : Brushes.Silver, 6, y);
            }
            return b;
        }

        void Shot(int k)
        {
            if (DemoShot == null) return;
            using (Bitmap s = ink.Snapshot())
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
