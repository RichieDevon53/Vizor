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

        public static int Run()
        {
            DateTime fixedUtc = new DateTime(2026, 12, 15, 12, 40, 5, DateTimeKind.Utc); // 19:40:05 WIB

            QuickResult r = QuickAnswers.AnswerLocal("halo", fixedUtc);
            Check(r != null && r.Intent == "greeting" && r.Text.Contains("Selamat malam"), "greeting");

            r = QuickAnswers.AnswerLocal("terima kasih!", fixedUtc);
            Check(r != null && r.Intent == "greeting", "thanks");

            r = QuickAnswers.AnswerLocal("sekarang jam berapa?", fixedUtc);
            Check(r != null && r.Text.Contains("19:40:05 WIB"), "time WIB");

            r = QuickAnswers.AnswerLocal("hari ini tanggal berapa?", fixedUtc);
            Check(r != null && r.Text.Contains("Selasa, 15 Desember 2026"), "date Indonesia");

            r = QuickAnswers.AnswerLocal("12 * 8 berapa?", fixedUtc);
            Check(r != null && r.Text == "12 * 8 = 96.", "arithmetic");

            r = QuickAnswers.AnswerLocal("berapa 15% dari 200000", fixedUtc);
            Check(r != null && r.Text == "15% dari 200.000 = 30.000.", "percent");

            double? v = QuickAnswers.EvalArithmetic("2 + 3 * 4");
            Check(v.HasValue && Math.Abs(v.Value - 14) < 1e-9, "eval precedence");
            Check(QuickAnswers.EvalArithmetic("process.exit()") == null, "eval rejects code");

            r = QuickAnswers.AnswerLocal("10 km ke m", fixedUtc);
            Check(r != null && r.Text.Contains("10.000 m"), "unit km->m");

            r = QuickAnswers.AnswerLocal("5 kg berapa gram", fixedUtc);
            Check(r != null && r.Text.Contains("5.000 g"), "unit kg->g");

            r = QuickAnswers.AnswerLocal("100 f ke c", fixedUtc);
            Check(r != null && r.Text.Contains("37,777778"), "unit F->C");

            Check(QuickAnswers.AnswerLocal("apa ibu kota indonesia?", fixedUtc) == null, "non-local returns null");
            Check(QuickAnswers.AnswerLocal("besok", fixedUtc) == null, "besok returns null");

            uint mods, vk;
            Check(PaletteForm.ParseShortcut("CommandOrControl+Alt+Space", out mods, out vk) && mods == 3 && vk == 0x20, "shortcut parse");
            Check(!PaletteForm.ParseShortcut("Bogus+Key", out mods, out vk), "shortcut reject invalid");
            Check(PaletteForm.PrettyShortcut("CommandOrControl+Alt+Space") == "Ctrl+Alt+Space", "pretty shortcut");

            Check(QuickAnswers.AnswerInstant("jam berapa?", fixedUtc) != null, "instant time");
            Check(QuickAnswers.AnswerInstant("jam berapa toko di bandung buka?", fixedUtc) == null, "time inside a real question goes to model");
            Check(QuickAnswers.AnswerInstant("tes koneksi redis gimana", fixedUtc) == null, "greeting-like question goes to model");
            Check(QuickAnswers.AnswerInstant("berapa 15% dari 200000", fixedUtc) != null, "instant percent");
            Check(QuickAnswers.AnswerInstant("12 * 8", fixedUtc) != null, "instant arithmetic");
            Check(QuickAnswers.AnswerInstant("10 km ke m", fixedUtc) != null, "instant unit");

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

            Check(ConfigStore.IsOpenCode("https://opencode.ai/zen/go/v1") && !ConfigStore.IsOpenCode("https://opencode.ai.evil.com/v1") && !ConfigStore.IsOpenCode("http://localhost:11434/v1"), "OpenCode login stays with OpenCode");

            Console.WriteLine("RESULT pass=" + pass + " fail=" + fail);
            return fail == 0 ? 0 : 1;
        }
    }
}
