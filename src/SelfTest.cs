using System;
using System.Collections.Generic;

namespace Inky
{
    static class SelfTest
    {
        static int pass, fail;

        static void Check(bool cond, string name)
        {
            if (cond) { pass++; Console.WriteLine("PASS " + name); }
            else { fail++; Console.WriteLine("FAIL " + name); }
        }

        static System.Drawing.Bitmap TextPage(int offset, int ground)
        {
            System.Drawing.Bitmap b = new System.Drawing.Bitmap(200, 60, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
            using (System.Drawing.Font f = new System.Drawing.Font("Segoe UI", 10f))
            {
                g.Clear(System.Drawing.Color.FromArgb(ground, ground, ground));
                for (int i = 0; i < 4; i++) g.DrawString("line " + i + " of some text", f, System.Drawing.Brushes.Black, 4, i * 22 - offset);
            }
            return b;
        }

        public static int Run()
        {
            DateTime fixedUtc = new DateTime(2026, 12, 15, 12, 40, 5, DateTimeKind.Utc); // 19:40:05 WIB

            QuickAnswers.Zone = TimeZoneInfo.CreateCustomTimeZone("t", TimeSpan.FromHours(7), "t", "t");
            Func<string, string> ask = delegate(string s) { QuickResult r = QuickAnswers.AnswerInstant(s, fixedUtc); return r == null ? null : r.Text; };
            Check(ask("what time is it?") == "It's 19:40:05 (Tuesday, December 15, 2026).", "time, English");
            Check(ask("sekarang jam berapa?") == "Sekarang 19:40:05 (Selasa, 15 Desember 2026).", "time, Indonesian");
            Check(ask("what day is it today?") == "Today is Tuesday, December 15, 2026.", "date, English");
            Check(ask("hari ini tanggal berapa?") == "Hari ini Selasa, 15 Desember 2026.", "date, Indonesian");
            Check(ask("what is 15% of 200,000?") == "15% of 200,000 = 30,000.", "percent, English");
            Check(ask("berapa 15% dari 200.000") == "15% dari 200.000 = 30.000.", "percent, Indonesian");
            Check(ask("10 km to m") == "10 km = 10,000 m.", "unit, English");
            Check(ask("10 km ke m") == "10 km = 10.000 m.", "unit, Indonesian");
            Check(ask("100 f to c") == "100°F = 37.777778°C.", "temperature");
            Check(ask("12 * 8") == "12 * 8 = 96.", "arithmetic");
            Check(ask("1,000 * 2") == "1,000 * 2 = 2,000.", "arithmetic with English thousands");
            Check(QuickAnswers.EvalArithmetic("2 + 3 * 4") == 14, "operator precedence");
            Check(QuickAnswers.EvalArithmetic("process.exit()") == null, "eval rejects code");
            foreach (string real in new string[] { "jam berapa toko di bandung buka?", "what time is it in Tokyo?", "tes koneksi redis gimana", "what is the capital of Indonesia?", "besok" })
                Check(ask(real) == null, "goes to the model: " + real);

            Lang.Indonesian = true;
            Check(Lang.T("Save") == "Simpan" && Lang.T("not translated") == "not translated", "Indonesian with English fallback");
            Lang.Indonesian = false;
            Check(Lang.T("Save") == "Save" && new AppConfig().language == "en", "English by default");

            uint mods, vk;
            Check(PaletteForm.ParseShortcut("CommandOrControl+Alt+Space", out mods, out vk) && mods == 3 && vk == 0x20, "shortcut parse");
            Check(!PaletteForm.ParseShortcut("Bogus+Key", out mods, out vk), "shortcut reject invalid");
            Check(PaletteForm.PrettyShortcut("CommandOrControl+Alt+Space") == "Ctrl+Alt+Space", "pretty shortcut");

            List<Turn> turns = new List<Turn>();
            turns.Add(new Turn("user", "halo"));
            turns.Add(new Turn("assistant", "hai"));
            Check(ApiClient.BuildAnswerMessages("yang tadi", turns).Count == 4, "answer messages");
            List<Dictionary<string, object>> img = ApiClient.BuildImageAnswerMessages("ini apa", "AAA", "BBB", turns);
            Check(img.Count == 4 && ((List<object>)img[3]["content"]).Count == 3, "screen follow-up keeps history, screen, and detail");

            // Markdown while streaming: every prefix must render without leaking markers.
            string md = "## Judul\n\nIni **tebal**, *miring*, dan `kode`.\n- satu\n- dua\n```cs\nvar x = 1;\n```\nlihat [docs](https://a.b/c)";
            bool leak = false;
            for (int i = 1; i <= md.Length; i++)
            {
                string shown = Markdown.Plain(md.Substring(0, i), true);
                if (shown.Contains("*") || shown.Contains("`") || shown.Contains("#")) { leak = true; Console.WriteLine("  leak at " + i + ": " + shown); }
            }
            Check(!leak, "streaming markdown never shows raw markers");
            Check(Markdown.Plain(md, false) == "Judul\nIni tebal, miring, dan kode.\n\u2022 satu\n\u2022 dua\nvar x = 1;\nlihat docs", "markdown final text");
            Check(Markdown.Plain("5 * 3 = 15 dan a*b*c", false) == "5 * 3 = 15 dan a*b*c", "literal asterisks survive");

            ScreenFocus fo = ApiClient.ParseFocus("{\"answers\":{\"target\":{\"type\":\"box\",\"box\":{\"top\":0.73,\"bottom\":0.81,\"left\":0.14,\"right\":0.66},\"confidence\":0.37},\"visible\":{\"type\":\"noul\",\"noul\":1}}}");
            System.Drawing.Rectangle crop = ScreenShot.CropFor(fo, new System.Drawing.Size(1920, 1080));
            Check(crop.Left < 269 && crop.Right > 1267 && crop.Top < 789 && crop.Bottom > 874, "focus crop pads the box");
            fo.Visible = 0.1;
            Check(ScreenShot.CropFor(fo, new System.Drawing.Size(1920, 1080)).IsEmpty, "no crop when target is absent");

            ScreenPoint pt = ApiClient.ParsePoint("```json\n{\"found\":true,\"sure\":95,\"label\":\"Save\",\"box\":[100,200,300,250]}\n```");
            Check(pt.Usable && pt.Label == "Save" && Math.Abs(pt.Box.Right - 0.3f) < 0.001f, "point parse");
            pt.Sure = 75;
            Check(!pt.Usable, "no circle when unsure");
            Check(!ApiClient.ParsePoint("{\"found\":false,\"box\":[0,0,0,0]}").Usable && !ApiClient.ParsePoint("It is on the left").Usable && !ApiClient.ParsePoint("{\"found\":true,\"sure\":99,\"box\":[1,2]}").Usable, "bad point replies draw nothing");
            foreach (System.Drawing.Rectangle box in new System.Drawing.Rectangle[] { new System.Drawing.Rectangle(500, 400, 20, 20), new System.Drawing.Rectangle(300, 300, 900, 40), new System.Drawing.Rectangle(600, 200, 80, 500) })
            {
                bool covered = false;
                foreach (System.Drawing.PointF q in PointWindow.Loop(box, new System.Drawing.Rectangle(0, 0, 1920, 1080)))
                    covered |= System.Drawing.RectangleF.Inflate(box, 3, 3).Contains(q);
                Check(!covered, "circle stays clear of a " + box.Width + "x" + box.Height + " target");
            }
            using (System.Drawing.Bitmap still = TextPage(0, 255), scrolled = TextPage(11, 255), hover = TextPage(0, 225))
            {
                System.Drawing.Rectangle all = new System.Drawing.Rectangle(0, 0, 200, 60);
                Check(ScreenShot.Similar(still, all, still) && ScreenShot.Similar(still, all, hover), "a hover tint keeps the circle");
                Check(!ScreenShot.Similar(still, all, scrolled), "scrolling removes the circle");
            }

            Check(ConfigStore.IsOpenCode("https://opencode.ai/zen/go/v1") && !ConfigStore.IsOpenCode("https://opencode.ai.evil.com/v1") && !ConfigStore.IsOpenCode("http://localhost:11434/v1"), "OpenCode login stays with OpenCode");

            AppConfig pc = new AppConfig();
            pc.apiKey = "go-key"; pc.model = "my-model";
            pc.Use(Providers.Gemini);
            Check(pc.apiKey == "" && pc.baseUrl.Contains("googleapis") && pc.model == "gemini-3.5-flash-lite", "a new provider starts with its own settings and no key");
            pc.apiKey = "gem-key";
            AppConfig back = pc.For(Providers.Go);
            Check(back.apiKey == "go-key" && back.model == "my-model" && pc.provider == Providers.Gemini, "switching back restores key and model");
            string k1, k2;
            pc.Use(Providers.Custom); pc.baseUrl = "https://opencode.ai/zen/go/v1";
            ConfigStore.ResolveApiKey(pc, out k1, out k2);
            Check(k1 == "" && k2 == "none", "a custom server never receives a borrowed login");
            Check(!ConfigStore.SameHost("http://localhost:11434/v1", "http://localhost:1234/v1") && ConfigStore.SameHost("https://a.b/v1", "https://a.b/v2"), "keys stay with their server");
            Check(Vault.Seal("secret").StartsWith("dpapi:") && Vault.Open(Vault.Seal("secret")) == "secret" && Vault.Open("old-plain") == "old-plain" && Vault.Open("dpapi:broken") == "", "keys are sealed on disk");
            List<ModelInfo> many = new List<ModelInfo>();
            for (int i = 0; i < 300; i++) many.Add(new ModelInfo { id = "m" + i, name = "Model " + i, free = i % 100 == 0 });
            Check(ModelInfo.Shortlist(many, "").Count == 3 && ModelInfo.Shortlist(many, "m29").Count == 11 && ModelInfo.Shortlist(many, "model").Count == 40, "long model lists show free ones, then search");

            Console.WriteLine("RESULT pass=" + pass + " fail=" + fail);
            return fail == 0 ? 0 : 1;
        }
    }
}
