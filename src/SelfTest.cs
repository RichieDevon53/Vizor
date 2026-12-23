using System;
using System.Collections.Generic;

namespace JevPalette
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

            List<string> opts = PaletteForm.ParseOptions("```json\n{\"question\":\"Maksudnya?\",\"options\":[\"A\",\"B\",\"C\"]}\n```");
            Check(opts != null && opts.Count == 3 && opts[0] == "A", "clarify json parser");
            Check(PaletteForm.ParseOptions("not json") == null, "clarify parser rejects junk");
            Check(PaletteForm.ParseOptions("{\"options\":[\"only one\"]}") == null, "clarify parser requires 2+");

            uint mods, vk;
            Check(PaletteForm.ParseShortcut("CommandOrControl+Alt+Space", out mods, out vk) && mods == 3 && vk == 0x20, "shortcut parse");
            Check(!PaletteForm.ParseShortcut("Bogus+Key", out mods, out vk), "shortcut reject invalid");
            Check(PaletteForm.PrettyShortcut("CommandOrControl+Alt+Space") == "Ctrl+Alt+Space", "pretty shortcut");

            // Build answer messages: system + recent + user with clarification
            List<Turn> turns = new List<Turn>();
            turns.Add(new Turn("user", "halo"));
            turns.Add(new Turn("assistant", "hai"));
            List<Dictionary<string, object>> msgs = ApiClient.BuildAnswerMessages("yang tadi", turns, "A");
            Check(msgs.Count == 4 && (string)msgs[0]["role"] == "system" && msgs[3]["content"].ToString().Contains("Klarifikasi: pengguna memilih \"A\""), "answer messages");

            Dictionary<string, object> payload = ApiClient.BuildRoutePayload("jam berapa?", turns, fixedUtc);
            Dictionary<string, object> qs = (Dictionary<string, object>)payload["questions"];
            Check(qs.ContainsKey("mode") && qs.ContainsKey("local_intent"), "route payload questions");

            Console.WriteLine("RESULT pass=" + pass + " fail=" + fail);
            return fail == 0 ? 0 : 1;
        }
    }
}
