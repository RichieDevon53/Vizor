using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Vizor
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            bool showOnStart = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (a == "--selftest" || a == "--deck" || a == "--lounge") ConfigStore.DataDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vizor-selftest");
                    if (a == "--selftest") return SelfTest.Run();
                    if (a == "--deck" && i + 1 < args.Length) { Deck.Demo.Shot(args[i + 1], i + 2 < args.Length ? args[i + 2] : ""); return 0; }
                    if (a == "--lounge" && i + 4 < args.Length) { Deck.Lounge.Shot(args[i + 1], args[i + 2], args[i + 3], args[i + 4]); return 0; }
                    if (a == "--show") showOnStart = true;
                    if (a == "--demo" && i + 1 < args.Length) PaletteForm.DemoState = args[++i];
                    if (a == "--shot" && i + 1 < args.Length) PaletteForm.DemoShot = args[++i];
                    if (a == "--ask" && i + 1 < args.Length) PaletteForm.DemoAsk = args[++i];
                    if (a == "--lang" && i + 1 < args.Length) PaletteForm.DemoLang = args[++i];
                    if (a == "--theme" && i + 1 < args.Length) PaletteForm.DemoTheme = args[++i];
                    if (a == "--image" && i + 1 < args.Length) PaletteForm.DemoImage = args[++i];
                }
            }
            try { SetProcessDPIAware(); } catch { }
            if (PaletteForm.DemoState != null)
            {
                // Dev-only preview: no mutex, tray, hotkeys or network; renders one seeded state.
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                PaletteForm demo = new PaletteForm();
                System.Windows.Forms.Timer dt = new System.Windows.Forms.Timer();
                dt.Interval = 300;
                dt.Tick += delegate { dt.Stop(); demo.RunDemo(); };
                dt.Start();
                Application.Run(demo);
                return 0;
            }
            bool created;
            using (Mutex mutex = new Mutex(true, "Vizor_SingleInstance_v1", out created))
            {
                if (!created) { PaletteForm.RevealRunning(); return 0; }
                // Without this an error in a timer opens a dialog that takes the keyboard. Names of methods only, and each error once in a row.
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); string last = "";
                Application.ThreadException += delegate(object o, ThreadExceptionEventArgs e) { string s = e.Exception.GetType().Name + " " + (e.Exception.StackTrace ?? "").Split('\n')[0].Trim(); if (s != last) Deck.Log.Write("error: " + (last = s)); };
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                PaletteForm form = new PaletteForm();
                if (showOnStart)
                {
                    System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                    t.Interval = 500;
                    t.Tick += delegate { t.Stop(); form.ShowNow(); };
                    t.Start();
                }
                Application.Run(form);
            }
            return 0;
        }
    }
}
