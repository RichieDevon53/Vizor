using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Inky
{
    public class QuickResult
    {
        public string Intent;
        public string Text;
    }

    // Deterministic, zero-latency answers. Anything not handled returns null and goes to the chat model.
    public static class QuickAnswers
    {
        static readonly TimeZoneInfo JakartaTz = ResolveJakarta();
        static readonly CultureInfo Id = new CultureInfo("id-ID");

        static TimeZoneInfo ResolveJakarta()
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time"); }
            catch
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Jakarta"); }
                catch { return TimeZoneInfo.Local; }
            }
        }

        static readonly Dictionary<string, double> Length = new Dictionary<string, double>
        {
            {"mm",0.001},{"milimeter",0.001},{"cm",0.01},{"sentimeter",0.01},{"centimeter",0.01},
            {"m",1.0},{"meter",1.0},{"km",1000.0},{"kilometer",1000.0},
            {"in",0.0254},{"inch",0.0254},{"inci",0.0254},{"ft",0.3048},{"kaki",0.3048},{"feet",0.3048},
            {"mi",1609.344},{"mile",1609.344},{"mil",1609.344}
        };

        static readonly Dictionary<string, double> Weight = new Dictionary<string, double>
        {
            {"mg",0.000001},{"miligram",0.000001},{"g",0.001},{"gram",0.001},{"ons",0.1},
            {"kg",1.0},{"kilogram",1.0},{"ton",1000.0},{"lb",0.45359237},{"pon",0.45359237},
            {"oz",0.028349523},{"ounce",0.028349523}
        };

        static readonly Dictionary<string, string> Temp = new Dictionary<string, string>
        {
            {"c","c"},{"celsius","c"},{"celcius","c"},{"f","f"},{"fahrenheit","f"},
            {"k","k"},{"kelvin","k"},{"reamur","r"},{"r","r"}
        };

        static readonly Regex GreetingRe = new Regex(@"^(halo+|hal+o|hai+|hi+|hello+|hey+|pagi+|siang+|sore+|malam+|selamat\s+(pagi|siang|sore|malam)|tes|test|p(?:ing)?)(?:[\s!,.]+.*)?$", RegexOptions.IgnoreCase);
        static readonly Regex ThanksRe = new Regex(@"^(makasih+|terima\s*kasih|thanks?(?:\s+ya)?|thank\s+you|tq|thx)(?:[\s!,.]+.*)?$", RegexOptions.IgnoreCase);

        static readonly string[] Hari = { "Minggu", "Senin", "Selasa", "Rabu", "Kamis", "Jumat", "Sabtu" };
        static readonly string[] Bulan = { "Januari", "Februari", "Maret", "April", "Mei", "Juni", "Juli", "Agustus", "September", "Oktober", "November", "Desember" };

        static DateTime JakartaNow(DateTime utc)
        {
            DateTime u = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            return TimeZoneInfo.ConvertTimeFromUtc(u, JakartaTz);
        }

        public static string FormatTime(DateTime utc)
        {
            DateTime j = JakartaNow(utc);
            return string.Format("{0:00}:{1:00}:{2:00} WIB", j.Hour, j.Minute, j.Second);
        }

        public static string FormatDate(DateTime utc)
        {
            DateTime j = JakartaNow(utc);
            return Hari[(int)j.DayOfWeek] + ", " + j.Day + " " + Bulan[j.Month - 1] + " " + j.Year;
        }

        static string FormatNumber(double n)
        {
            if (double.IsNaN(n) || double.IsInfinity(n)) return n.ToString(Id);
            double rounded = Math.Abs(n) >= 100 ? Math.Round(n * 1000.0) / 1000.0 : Math.Round(n * 1000000.0) / 1000000.0;
            return rounded.ToString("N0", Id).TrimEnd('0').TrimEnd(','); // replaced below by general formatter
        }

        static string Num(double n)
        {
            if (double.IsNaN(n) || double.IsInfinity(n)) return n.ToString(Id);
            double rounded = Math.Abs(n) >= 100 ? Math.Round(n * 1000.0) / 1000.0 : Math.Round(n * 1000000.0) / 1000000.0;
            if (Math.Abs(rounded - Math.Round(rounded)) < 1e-9)
                return Math.Round(rounded).ToString("N0", Id);
            return rounded.ToString("0.######", Id);
        }

        static double ParseNumber(string raw)
        {
            string s = Regex.Replace(raw, @"\.(?=\d{3}\b)", "").Replace(',', '.');
            double v;
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            return v;
        }

        static double? ConvertTemperature(double v, string from, string to)
        {
            if (from == to) return v;
            double c;
            if (from == "c") c = v;
            else if (from == "f") c = (v - 32.0) * 5.0 / 9.0;
            else if (from == "k") c = v - 273.15;
            else if (from == "r") c = v * 5.0 / 4.0;
            else return null;
            if (to == "c") return c;
            if (to == "f") return c * 9.0 / 5.0 + 32.0;
            if (to == "k") return c + 273.15;
            if (to == "r") return c * 4.0 / 5.0;
            return null;
        }

        static readonly Regex InstantRe = new Regex(
            @"^(?:(?:sekarang\s+)?(?:jam|pukul)\s+berapa(?:\s+sekarang)?|(?:hari ini\s+)?(?:hari apa|tanggal berapa)(?:\s+(?:sekarang|hari ini))?" +
            @"|(?:berapa\s+|hitung\s+)?-?[\d.,]+\s*%\s*(?:dari|of)\s*-?[\d.,]+" +
            @"|(?:berapa\s+)?-?\d+(?:[.,]\d+)?\s*°?[a-z]+\s+(?:ke|to|berapa|jadi)\s+°?[a-z]+" +
            @"|(?:berapa\s+|hitung\s+)?[\d\s+\-*/^%().,x×÷]+(?:berapa)?)\s*(?:ya|dong|sih)?\s*[?=]*$", RegexOptions.IgnoreCase);

        /* Only when the whole question is one of these; "jam berapa toko buka?" belongs to the model. */
        public static QuickResult AnswerInstant(string query, DateTime utcNow)
        {
            string q = (query ?? "").Trim();
            return InstantRe.IsMatch(q) ? AnswerLocal(q, utcNow) : null;
        }

        public static QuickResult AnswerLocal(string query, DateTime utcNow)
        {
            string text = (query ?? "").Trim();
            if (text.Length == 0) return null;
            string lower = text.ToLowerInvariant();

            if (ThanksRe.IsMatch(lower))
                return new QuickResult { Intent = "greeting", Text = "Sama-sama! Panggil lagi kalau ada yang mau ditanyakan." };

            if (GreetingRe.IsMatch(lower))
            {
                DateTime j = JakartaNow(utcNow);
                string salam = j.Hour < 11 ? "Selamat pagi" : j.Hour < 15 ? "Selamat siang" : j.Hour < 18 ? "Selamat sore" : "Selamat malam";
                return new QuickResult { Intent = "greeting", Text = salam + "! Ada yang bisa dibantu?" };
            }

            if (Regex.IsMatch(lower, @"\b(jam berapa|pukul berapa|sekarang jam|what time|current time|time now)\b"))
                return new QuickResult { Intent = "time", Text = "Sekarang " + FormatTime(utcNow) + " (" + FormatDate(utcNow) + ")." };

            if (Regex.IsMatch(lower, @"\b(hari apa|tanggal berapa|tanggal hari ini|hari ini tanggal|today'?s date|what(?:'s| is) the date|what day is it)\b"))
                return new QuickResult { Intent = "date", Text = "Hari ini " + FormatDate(utcNow) + "." };

            Match pct = Regex.Match(lower, @"(-?[\d.,]+)\s*%\s*(?:dari|of)\s*(-?[\d.,]+)");
            if (pct.Success)
            {
                double p = ParseNumber(pct.Groups[1].Value);
                double b = ParseNumber(pct.Groups[2].Value);
                return new QuickResult { Intent = "math", Text = Num(p) + "% dari " + Num(b) + " = " + Num((p / 100.0) * b) + "." };
            }

            Match um = Regex.Match(text, @"(-?\d+(?:[.,]\d+)?)\s*(°?[a-zA-Z]+)\s*(?:ke|to|berapa|jadi|=)\s*(°?[a-zA-Z]+)", RegexOptions.IgnoreCase);
            if (um.Success)
            {
                double value = ParseNumber(um.Groups[1].Value);
                string fromRaw = um.Groups[2].Value.ToLowerInvariant().TrimStart('°');
                string toRaw = um.Groups[3].Value.ToLowerInvariant().TrimStart('°');
                string fromTemp = Temp.ContainsKey(fromRaw) ? Temp[fromRaw] : fromRaw;
                string toTemp = Temp.ContainsKey(toRaw) ? Temp[toRaw] : toRaw;
                if (Temp.ContainsKey(fromRaw) && Temp.ContainsKey(toRaw))
                {
                    double? r = ConvertTemperature(value, fromTemp, toTemp);
                    if (r.HasValue)
                        return new QuickResult { Intent = "unit", Text = Num(value) + "°" + fromTemp.ToUpperInvariant() + " = " + Num(r.Value) + "°" + toTemp.ToUpperInvariant() + "." };
                }
                double f, t;
                if (Length.TryGetValue(fromRaw, out f) && Length.TryGetValue(toRaw, out t))
                    return new QuickResult { Intent = "unit", Text = Num(value) + " " + fromRaw + " = " + Num(value * f / t) + " " + toRaw + "." };
                if (Weight.TryGetValue(fromRaw, out f) && Weight.TryGetValue(toRaw, out t))
                    return new QuickResult { Intent = "unit", Text = Num(value) + " " + fromRaw + " = " + Num(value * f / t) + " " + toRaw + "." };
            }

            string mathCandidate = lower;
            mathCandidate = Regex.Replace(mathCandidate, @"^(tolong\s+)?(berapa|hitung(?:kan)?|hasil(?:nya)?|what\s+is|calculate)\s+", "");
            mathCandidate = Regex.Replace(mathCandidate, @"[\s?=]+$", "");
            mathCandidate = Regex.Replace(mathCandidate, @"(?:\s+(?:ya|dong|kak|sih|berapa|deh))+$", "");
            mathCandidate = mathCandidate.Trim();
            if (Regex.IsMatch(mathCandidate, @"[0-9]") && Regex.IsMatch(mathCandidate, @"[+\-*/^%]") && Regex.IsMatch(mathCandidate, @"^[\d\s+\-*/^%().,x×÷]+$"))
            {
                double? value = EvalArithmetic(mathCandidate);
                if (value.HasValue)
                    return new QuickResult { Intent = "math", Text = mathCandidate.Replace("  ", " ") + " = " + Num(value.Value) + "." };
            }

            return null;
        }

        // Safe recursive-descent arithmetic evaluator (no eval).
        public static double? EvalArithmetic(string expr)
        {
            string s = Regex.Replace(expr, @"[x×]", "*", RegexOptions.IgnoreCase).Replace('÷', '/').Replace('^', 'p').Replace(',', '.');
            Parser p = new Parser(s);
            try
            {
                double v = p.ParseExpr();
                p.SkipWs();
                if (!p.AtEnd) return null;
                if (double.IsNaN(v) || double.IsInfinity(v)) return null;
                return v;
            }
            catch { return null; }
        }

        class Parser
        {
            readonly string s;
            int i;
            public bool AtEnd { get { return i >= s.Length; } }
            public Parser(string input) { s = input; i = 0; }
            public void SkipWs() { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
            char Peek() { SkipWs(); return i < s.Length ? s[i] : '\0'; }
            public double ParseExpr()
            {
                double v = ParseTerm();
                while (true)
                {
                    char c = Peek();
                    if (c == '+') { i++; v += ParseTerm(); }
                    else if (c == '-') { i++; v -= ParseTerm(); }
                    else break;
                }
                return v;
            }
            double ParseTerm()
            {
                double v = ParseFactor();
                while (true)
                {
                    char c = Peek();
                    if (c == '*') { i++; v *= ParseFactor(); }
                    else if (c == '/') { i++; v /= ParseFactor(); }
                    else if (c == '%') { i++; v %= ParseFactor(); }
                    else break;
                }
                return v;
            }
            double ParseFactor()
            {
                char c = Peek();
                if (c == '+') { i++; return ParseFactor(); }
                if (c == '-') { i++; return -ParseFactor(); }
                if (c == '(')
                {
                    i++;
                    double innerV = ParseExpr();
                    if (Peek() != ')') throw new FormatException();
                    i++;
                    return innerV;
                }
                int start = i;
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                if (start == i) throw new FormatException();
                double v;
                if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                    throw new FormatException();
                // exponent marker 'p' (from ^) -> power
                if (Peek() == 'p')
                {
                    i++;
                    double e = ParseFactor();
                    v = Math.Pow(v, e);
                }
                return v;
            }
        }
    }
}
