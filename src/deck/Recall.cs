using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Vizor.Deck
{
    class TimelineQuery
    {
        public string Text = "";
        public string Source = "all";
        public DateTime From = DateTime.MinValue;
        public DateTime To = DateTime.MinValue;
        public string Project = "";
        public bool IncludePrivate = false;
        public int Limit = 50;
    }

    class TimelineHit
    {
        public string Source = "";
        public DateTime At, End;
        public string Title = "", Project = "", Excerpt = "", RefId = "";
        public bool Private;
        public bool ProjectInferred;   // the recorder stores no project; the text names the one asked for
        internal string ExcerptSource;   // excerpt is only cut for the hits that are shown
        internal List<string> ExcerptTerms;
    }

    class TimelineResult
    {
        public List<TimelineHit> Hits = new List<TimelineHit>();
        public int ExcludedPrivate, SkippedBroken;
        public string ScopeLabel = "";
    }

    // "When did I discuss X?" answered from the recorder's own files. Runs here only: no model sees the notes.
    static class Recall
    {
        const RegexOptions Any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex Id = new Regex(@"^(?:kapan|kpn)\s+(?:terakhir\s+)?(?:kali\s+)?(?:gw|gue|gua|aku|saya|kita|kami)\s+(?:terakhir\s+)?(?:pernah\s+)?(?:bahas|ngebahas|membahas|ngomongin|bicarain|membicarakan|diskusiin|diskusi|meeting|rapat|ngerjain|kerjain|mengerjakan)\s+(.+)$"
            + @"|^cari(?:in|kan)?\s+(?:di\s+)?(?:riwayat|catatan|mom|iris|history)(?:\s+(?:gw|gue|saya|iris))?\s*:?\s+(.+)$", Any);
        static readonly Regex En = new Regex(@"^when\s+did\s+(?:i|we)\s+(?:last\s+)?(?:discuss|talk\s+about|work\s+on|mention|meet\s+about)\s+(.+)$|^(?:search|find\s+in)\s+(?:my\s+)?(?:history|notes|mom|iris)\s+(?:for\s+)?(.+)$", Any);
        static readonly HashSet<string> Small = new HashSet<string>("soal tentang masalah yang di ke dari dan atau itu ini ya sih dong the a an of about and or in on with sama dengan untuk for my".Split(' '));
        // Kept out even when the recorder never marked the meeting: older days carry no mark at all.
        static readonly Regex Personal = new Regex(@"\b(wawancara kerja|job interview|interview kerja|interview kandidat|wawancara kandidat|gaji\w*|salary|salaries|payslips?|slip gaji|kompensasi\w*|performance review|penilaian kinerja|resign\w*|rekam medis pribadi|psikolog\w*|private meeting|rapat pribadi)\b", Any);
        static bool RootAt(string s, int at, string lit)
        {
            if (at + lit.Length > s.Length) return false;
            for (int k = 0; k < lit.Length; k++)
            {
                char c = s[at + k];
                if (c >= 'A' && c <= 'Z') c = (char)(c + 32);
                if (c != lit[k]) return false;
            }
            return true;
        }
        static bool RawMaybePersonal(string raw)
        {
            // One plain ASCII pass: unsafe text (escapes or non-ASCII) goes to the exact regex.
            int n = raw.Length;
            for (int i = 0; i < n; i++)
            {
                char c = raw[i];
                if (c == '\\' || c >= 128) return true;
                char l = c >= 'A' && c <= 'Z' ? (char)(c + 32) : c;
                char nx = i + 1 < n ? raw[i + 1] : '\0';
                if (nx >= 'A' && nx <= 'Z') nx = (char)(nx + 32);
                switch (l)
                {
                    case 'g': if (nx == 'a' && RootAt(raw, i, "gaji")) return true; break;
                    case 's': if (nx == 'a' && RootAt(raw, i, "salar")) return true; break;
                    case 'w': if (nx == 'a' && RootAt(raw, i, "wawancara")) return true; break;
                    case 'i': if (nx == 'n' && RootAt(raw, i, "interview")) return true; break;
                    case 'r':
                        if (nx == 'e' && RootAt(raw, i, "rekam medis")) return true;
                        if (nx == 'a' && RootAt(raw, i, "rapat pribadi")) return true;
                        if (nx == 'e' && RootAt(raw, i, "resign")) return true;
                        break;
                    case 'p':
                        if (nx == 'a' && RootAt(raw, i, "payslip")) return true;
                        if (nx == 's' && RootAt(raw, i, "psikolog")) return true;
                        if (nx == 'r' && RootAt(raw, i, "private meeting")) return true;
                        if (nx == 'e' && (RootAt(raw, i, "performance review") || RootAt(raw, i, "penilaian kinerja"))) return true;
                        break;
                    case 'k': if (nx == 'o' && RootAt(raw, i, "kompensasi")) return true; break;
                }
            }
            return false;
        }
        static bool SafeRaw(string s)
        {
            for (int i = 0; i < s.Length; i++) { char c = s[i]; if (c == '\\' || c >= 128) return false; }
            return true;
        }

        public class Ask { public List<string> Terms; public string Topic; public bool Indo; }
        public static Ask Read(string q)
        {
            q = (q ?? "").Trim().TrimEnd('?', '!', '.', ' '); Match m = Id.Match(q); bool indo = m.Success; if (!indo) m = En.Match(q); if (!m.Success) return null;
            string topic = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim();
            List<string> t = Regex.Split(topic.ToLowerInvariant(), @"\W+").Where(x => x.Length > 1 && !Small.Contains(x)).Distinct().ToList();
            return t.Count == 0 ? null : new Ask { Terms = t, Topic = topic, Indo = indo };
        }

        class Note { public DateTime At, End; public string Kind = "", Text = ""; }
        static bool Has(string text, List<string> terms) { return terms.All(t => Regex.IsMatch(text, @"(?<!\w)" + Regex.Escape(t), Any)); }
        static string Snip(string text, List<string> terms)
        {
            string s = Regex.Split(Regex.Replace(text, @"\s+", " "), @"(?<=[.!?])\s+").OrderByDescending(x => terms.Count(t => x.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)).First().Trim();
            if (s.Length <= 180) return s;
            int hit = terms.Select(t => s.IndexOf(t, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(0).Min(), from = hit < 150 ? 0 : s.LastIndexOf(' ', hit - 40) + 1;
            return (from > 0 ? "…" : "") + (s.Length - from <= 180 ? s.Substring(from) : s.Substring(from, 180).TrimEnd() + "…");
        }
        static DateTime When(string s) { DateTime t; return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out t) ? t : DateTime.MinValue; }

        // What may not be shown, from the recorder's daily digests. In doubt it stays out.
        class Shut
        {
            class Day { public bool Broken; public DateTime Last = DateTime.MaxValue; public List<DateTime> Pending = new List<DateTime>(), Starts = new List<DateTime>(); }
            readonly Dictionary<string, Day> days = new Dictionary<string, Day>(); readonly List<DateTime[]> shut = new List<DateTime[]>(), open = new List<DateTime[]>();
            public int Broken;

            // "HH:MM" on a day. The recorder also lets 24:00 to 29:59 through.
            internal static DateTime Clock(DateTime day, string s)
            {
                Match m = Regex.Match(s, @"^\s*(\d{1,2}):?(\d{2})(?::\d{2})?\s*$"); int h = m.Success ? int.Parse(m.Groups[1].Value) : 99, min = m.Success ? int.Parse(m.Groups[2].Value) : 99;
                return h > 29 || min > 59 ? DateTime.MinValue : day.AddHours(h).AddMinutes(min);
            }
            public static string Points(object m) { return string.Join(" ", J.List(J.Get(m, "points")).Concat(J.List(J.Get(m, "decisions"))).Select(x => Convert.ToString(x)).Concat(J.List(J.Get(m, "actions")).Select(x => J.Str(x, "task"))).ToArray()); }

            // Reads every digest and hands each meeting on: day, meeting, start, end, private.
            public static Shut Read(string root, Func<string, bool> want, Action<string, object, DateTime, DateTime, bool> each)
            {
                Shut r = new Shut(); string digest = Path.Combine(root, "data", "digest"); if (!Directory.Exists(digest)) return r;
                foreach (string f in Directory.GetFiles(digest, "????-??-??.json").OrderBy(x => x, StringComparer.Ordinal))
                {
                    string name = Path.GetFileNameWithoutExtension(f); DateTime day; if (!DateTime.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) || !want(name)) continue;
                    Day d = r.days[name] = new Day();
                    try
                    {
                        object o = J.Obj(File.ReadAllText(f, Encoding.UTF8)); if (o == null) throw new FormatException("empty digest");
                        DateTime last = Clock(day, J.Str(o, "last")); if (last != DateTime.MinValue) d.Last = last;
                        foreach (object p in J.List(J.Get(o, "pending"))) { DateTime at = Clock(day, Convert.ToString(p)); d.Pending.Add(at == DateTime.MinValue ? day : at); }
                        foreach (object m in J.List(J.Get(o, "meetings"))) r.Add(name, day, d, m, each);
                        // A last minute that ends after midnight is written as 00:00, so it says nothing about the evening.
                        if (d.Last < day.AddHours(1) && d.Starts.Any(x => x > d.Last)) d.Last = day.AddDays(1);
                    }
                    catch { d.Broken = true; r.Broken++; }
                }
                return r;
            }
            void Add(string name, DateTime day, Day d, object m, Action<string, object, DateTime, DateTime, bool> each)
            {
                bool secret = J.Yes(m, "private") || Personal.IsMatch(J.Str(m, "title") + " " + Points(m));
                // The id starts with the minute the recording was cut at; the model's own clock can be narrower.
                string[] id = J.Str(m, "id").Split('-'); DateTime cut = id.Length == 2 && id[0].Length == 4 ? Clock(day, id[0]) : DateTime.MinValue, a = Clock(day, J.Str(m, "start")), b = Clock(day, J.Str(m, "end")); bool noStart = a == DateTime.MinValue, noEnd = b == DateTime.MinValue;
                if (noStart) a = cut;
                if (a != DateTime.MinValue && !noEnd && b < a) { if ((b.AddDays(1) - a).TotalHours <= 12) b = b.AddDays(1); else { DateTime x = a; a = b; b = x; } }   // past midnight, or simply swapped
                if (secret)
                {
                    DateTime from = a == DateTime.MinValue ? day : cut != DateTime.MinValue && id[1] == "0" && cut < a ? cut : a;
                    shut.Add(new[] { from.AddMinutes(-1), (noEnd ? day.AddDays(1) : b).AddMinutes(1) });
                }
                if (a == DateTime.MinValue) { if (noEnd) return; a = b; }
                if (noEnd) b = a;
                if (!secret) open.Add(new[] { a.AddMinutes(-1), b.AddMinutes(1) });
                d.Starts.Add(cut == DateTime.MinValue ? a : cut); each(name, m, a, b, secret);
            }

            // speech: somebody talked in that minute, so it can be part of a meeting nobody has judged yet.
            public bool Hides(DateTime a, DateTime b, bool speech)
            {
                if (shut.Any(s => a < s[1] && b > s[0])) return true;
                Day d; if (!speech || open.Any(s => a >= s[0] && b <= s[1])) return false;
                if (shut.Any(s => a < s[1].AddMinutes(5) && b > s[0].AddMinutes(-5))) return true;   // the recorder calls it one meeting up to six minutes of silence
                if (!days.TryGetValue(a.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), out d)) return false;
                return d.Broken || d.Last != DateTime.MaxValue && b >= d.Last.AddMinutes(1) || d.Pending.Any(p => a >= p && !d.Starts.Any(s => s > p && s <= a));
            }
        }
        static bool Speech(object r) { return J.Str(r, "activity_type") == "meeting" || J.List(J.Get(r, "dialogue")).Count > 0 || J.List(J.Get(r, "discussion")).Count > 0; }
        // Everything in a record that can give it away as personal, shown or not.
        static bool Intimate(object r)
        {
            return Personal.IsMatch(string.Join(" ", new[] { "summary", "conversation_summary", "detailed_recap", "window_title" }.Select(k => J.Str(r, k))
                .Concat(J.List(J.Get(r, "discussion")).Concat(J.List(J.Get(r, "dialogue"))).Select(x => x is string ? (string)x : J.Str(x, "text")))
                .Concat(J.List(J.Get(r, "key_topics_or_entities")).Concat(J.List(J.Get(r, "action_items"))).Select(x => Convert.ToString(x))).ToArray()));
        }

        public static string Search(string root, Ask q)
        {
            List<Note> hits = new List<Note>(); object gate = new object(); int hidden = 0, broken = 0; string logs = Path.Combine(root, "logs");
            Shut shut = Shut.Read(root, day => true, (day, m, a, b, secret) =>
            {
                string points = Shut.Points(m); if (!Has(J.Str(m, "title") + " " + points, q.Terms)) return;
                if (secret) hidden++; else hits.Add(new Note { At = a, End = b, Kind = "mom", Text = J.Str(m, "title") + ": " + Snip(points, q.Terms) });
            });
            broken = shut.Broken;
            // Newest days first, a few at a time, until there is enough to show.
            string[] files = Directory.Exists(logs) ? Directory.GetFiles(logs, "recap_*.json").OrderByDescending(x => x).ToArray() : new string[0]; int read = 0;
            for (; read < files.Length && Moments(hits).Count <= Show; read += 3) System.Threading.Tasks.Parallel.ForEach(files.Skip(read).Take(3), new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 3 }, f =>
            {
                try
                {
                    string raw = File.ReadAllText(f, Encoding.UTF8); if (q.Terms.Any(t => raw.IndexOf(t, StringComparison.OrdinalIgnoreCase) < 0)) return;   // most days end here
                    foreach (string one in Records(raw))
                    {
                        if (q.Terms.Any(t => one.IndexOf(t, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                        object r = J.Obj(one); string about = J.Str(r, "summary") + " " + J.Str(r, "conversation_summary") + " " + string.Join(" ", J.List(J.Get(r, "discussion")).Select(x => J.Str(x, "text")).ToArray());
                        string all = about + " " + string.Join(" ", J.List(J.Get(r, "key_topics_or_entities")).Select(x => Convert.ToString(x)).ToArray());
                        if (!Has(all, q.Terms)) continue;
                        DateTime a = When(J.Str(r, "captured_start")), b = When(J.Str(r, "captured_end")); if (a == DateTime.MinValue) a = b = When(J.Str(r, "timestamp")); if (a == DateTime.MinValue) continue; if (b < a) b = a;
                        bool secret = Intimate(r) || shut.Hides(a, b, Speech(r));
                        lock (gate) if (secret) hidden++; else hits.Add(new Note { At = a, End = b, Kind = J.Str(r, "activity_type"), Text = Snip(about, q.Terms) });
                    }
                }
                catch { lock (gate) broken++; }
            });
            return Say(q, hits, hidden, broken, read < files.Length);
        }

        // The objects of a JSON list as text. Parsing whole days took most of the time, and few minutes match.
        public static IEnumerable<string> Records(string raw)
        {
            int depth = 0, from = 0; bool quoted = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (quoted) { if (c == '\\') i++; else if (c == '"') quoted = false; }
                else if (c == '"') quoted = true;
                else if (c == '{') { if (depth++ == 0) from = i; }
                else if (c == '}' && --depth == 0) yield return raw.Substring(from, i - from + 1);
            }
        }

        const int Show = 6;
        // Minutes that belong together are one moment, newest first.
        static List<List<Note>> Moments(List<Note> hits)
        {
            List<List<Note>> groups = new List<List<Note>>();
            foreach (Note n in hits.OrderBy(h => h.At)) { List<Note> g = groups.LastOrDefault(); if (g != null && (n.At - g.Max(x => x.End)).TotalMinutes <= 20 && n.At.Date == g[0].At.Date) g.Add(n); else groups.Add(new List<Note> { n }); }
            groups.Reverse(); return groups;
        }
        static string Say(Ask q, List<Note> hits, int hidden, int broken, bool more)
        {
            CultureInfo c = new CultureInfo(q.Indo ? "id-ID" : "en-US"); StringBuilder s = new StringBuilder();
            List<List<Note>> groups = Moments(hits);
            if (groups.Count == 0) s.Append(q.Indo ? "Tidak ada catatan tentang **" + q.Topic + "**." : "No notes about **" + q.Topic + "**.");
            else
            {
                DateTime last = groups[0][0].At;
                s.Append(q.Indo ? "Terakhir: **" + last.ToString("dddd, d MMMM yyyy", c) + "** jam " + last.ToString("HH:mm") + "." : "Last time: **" + last.ToString("dddd, MMMM d, yyyy", c) + "** at " + last.ToString("HH:mm") + ".").Append("\n\n");
                foreach (List<Note> g in groups.Take(Show))
                {
                    Note n = g.FirstOrDefault(x => x.Kind == "mom") ?? g[g.Count / 2]; string a = g[0].At.ToString("HH:mm"), b = g.Max(x => x.End).ToString("HH:mm"); bool meet = g.Any(x => x.Kind == "mom" || x.Kind == "meeting");
                    s.Append("- **" + g[0].At.ToString(q.Indo ? "d MMM" : "MMM d", c) + ", " + a + (a == b ? "" : "-" + b) + "** " + (meet ? "(meeting) " : "") + n.Text.Replace("*", "").Replace("`", "") + "\n");
                }
                if (groups.Count > Show || more) s.Append("\n" + (q.Indo ? "Hanya " + Show + " yang terbaru ditampilkan." : "Only the " + Show + " newest are shown."));
            }
            if (hidden > 0) s.Append("\n\n" + (q.Indo ? "Ada catatan pribadi yang tidak ditampilkan." : "Some private notes were left out."));
            if (broken > 0) s.Append("\n\n" + (q.Indo ? broken + " file catatan tidak bisa dibaca." : broken + " note files could not be read."));
            return s.ToString();
        }

        static List<string> TimelineTerms(string text)
        {
            List<string> t = Regex.Split((text ?? "").ToLowerInvariant(), @"\W+").Where(x => x.Length >= 2).Distinct().ToList();
            if (t.Count == 0 && !string.IsNullOrWhiteSpace(text)) t.Add(text.Trim().ToLowerInvariant());   // "C#" is a question too, not an empty one
            return t;
        }

        static string Slashed(string p) { return (p ?? "").Trim().Replace('\\', '/').TrimEnd('/'); }

        static bool ProjectMatch(string project, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter)) return true;
            string want = Slashed(filter);
            if (want == "") return true;
            string have = Slashed(project);
            if (have == "") return false;
            return have.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // The recorder writes no project or folder. Then the text has to name the last folder: service-atlas, Service Atlas, serviceatlas.
        static bool Named(string project, string text, string filter, out bool inferred)
        {
            inferred = false; if (ProjectMatch(project, filter)) return true; if (Slashed(project) != "") return false;
            string[] words = Regex.Split(Slashed(filter).Split('/').Last(), @"[\W_]+").Where(x => x != "").Select(Regex.Escape).ToArray();
            return inferred = words.Length > 0 && Regex.IsMatch(text, @"(?<![^\W_])" + string.Join(@"[\W_]*", words) + @"(?![^\W_])", Any);
        }

        static bool InRange(DateTime at, TimelineQuery q)
        {
            if (q.From != DateTime.MinValue && at < q.From) return false;
            if (q.To != DateTime.MinValue)
            {
                DateTime upper = q.To.TimeOfDay == TimeSpan.Zero ? q.To.Date.AddDays(1) : q.To.AddSeconds(1);
                if (at >= upper) return false;
            }
            return true;
        }

        static DateTime UnixToLocal(double seconds)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds).ToLocalTime();
        }

        static void AddIrisHit(string one, string file, TimelineQuery query, List<string> terms, Shut shut, TimelineResult result)
        {
            bool maybePersonal = RawMaybePersonal(one);
            object r = J.Obj(one);
            DateTime a = When(J.Str(r, "captured_start"));
            DateTime b = When(J.Str(r, "captured_end"));
            if (a == DateTime.MinValue) a = b = When(J.Str(r, "timestamp"));
            if (a == DateTime.MinValue) return;
            if (b < a) b = a;
            string summary = J.Str(r, "summary");
            string conv = J.Str(r, "conversation_summary");
            List<string> parts = new List<string>();
            foreach (object d in J.List(J.Get(r, "discussion")))
            {
                string dt = d is string ? (string)d : J.Str(d, "text");
                if (dt != "") parts.Add(dt);
            }
            string discussion = string.Join(" ", parts.ToArray());
            string topics = string.Join(" ", J.List(J.Get(r, "key_topics_or_entities")).Select(x => Convert.ToString(x)).ToArray());
            string detailed = J.Str(r, "detailed_recap");
            string project = J.Str(r, "project");
            if (project == "") project = J.Str(r, "cwd");
            string window = J.Str(r, "window_title");
            string about = (summary + " " + conv + " " + discussion).Trim();
            string text = about + " " + topics + " " + detailed + " " + window + " " + J.Str(r, "project") + " " + J.Str(r, "cwd");
            if (!InRange(a, query)) return;
            bool inferred;
            if (!Named(project, text, query.Project, out inferred)) return;
            if (!Has(text, terms)) return;
            bool secret = (maybePersonal && (Intimate(r) || Personal.IsMatch(text))) || shut.Hides(a, b, Speech(r));
            if (secret && !query.IncludePrivate) { result.ExcludedPrivate++; return; }
            string title = window;
            if (title == "") title = J.Str(r, "activity_type");
            if (title == "") title = "Iris";
            result.Hits.Add(new TimelineHit
            {
                Source = "iris",
                At = a,
                End = b,
                Title = title,
                Project = project,
                ProjectInferred = inferred,
                ExcerptSource = text,
                ExcerptTerms = terms,
                RefId = Path.GetFileName(file) + "@" + a.ToString("HH:mm", CultureInfo.InvariantCulture),
                Private = secret
            });
        }

        // A strict, allocation-free JSON syntax check. Anything it rejects falls back to the exact old path, so behaviour stays identical.
        static bool FastJsonValid(string s)
        {
            if (s == null) return false;
            int i = 0;
            if (!FastJsonValue(s, ref i, 0)) return false;
            while (i < s.Length && IsJsonSpace(s[i])) i++;
            return i == s.Length;
        }
        static bool IsJsonSpace(char c) { return c == ' ' || c == '\t' || c == '\r' || c == '\n'; }
        static bool FastJsonValue(string s, ref int i, int depth)
        {
            if (depth > 100 || i >= s.Length) return false;
            while (i < s.Length && IsJsonSpace(s[i])) i++;
            if (i >= s.Length) return false;
            char c = s[i];
            if (c == '{') return FastJsonObject(s, ref i, depth);
            if (c == '[') return FastJsonArray(s, ref i, depth);
            if (c == '"') return FastJsonString(s, ref i);
            if (c == 't') return FastJsonLit(s, ref i, "true");
            if (c == 'f') return FastJsonLit(s, ref i, "false");
            if (c == 'n') return FastJsonLit(s, ref i, "null");
            if (c == '-' || (c >= '0' && c <= '9')) return FastJsonNumber(s, ref i);
            return false;
        }
        static bool FastJsonObject(string s, ref int i, int depth)
        {
            i++; while (i < s.Length && IsJsonSpace(s[i])) i++;
            if (i < s.Length && s[i] == '}') { i++; return true; }
            while (true)
            {
                if (i >= s.Length || s[i] != '"' || !FastJsonString(s, ref i)) return false;
                while (i < s.Length && IsJsonSpace(s[i])) i++;
                if (i >= s.Length || s[i] != ':') return false;
                i++;
                if (!FastJsonValue(s, ref i, depth + 1)) return false;
                while (i < s.Length && IsJsonSpace(s[i])) i++;
                if (i >= s.Length) return false;
                if (s[i] == '}') { i++; return true; }
                if (s[i] != ',') return false;
                i++; while (i < s.Length && IsJsonSpace(s[i])) i++;
            }
        }
        static bool FastJsonArray(string s, ref int i, int depth)
        {
            i++; while (i < s.Length && IsJsonSpace(s[i])) i++;
            if (i < s.Length && s[i] == ']') { i++; return true; }
            while (true)
            {
                if (!FastJsonValue(s, ref i, depth + 1)) return false;
                while (i < s.Length && IsJsonSpace(s[i])) i++;
                if (i >= s.Length) return false;
                if (s[i] == ']') { i++; return true; }
                if (s[i] != ',') return false;
                i++; while (i < s.Length && IsJsonSpace(s[i])) i++;
            }
        }
        static bool FastJsonString(string s, ref int i)
        {
            i++;
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return true;
                if (c < 0x20) return false;
                if (c != '\\') continue;
                if (i >= s.Length) return false;
                char e = s[i++];
                if (e == '"' || e == '\\' || e == '/' || e == 'b' || e == 'f' || e == 'n' || e == 'r' || e == 't') continue;
                if (e != 'u' || i + 4 > s.Length) return false;
                for (int k = 0; k < 4; k++) { char h = s[i + k]; if (!((h >= '0' && h <= '9') || (h >= 'a' && h <= 'f') || (h >= 'A' && h <= 'F'))) return false; }
                i += 4;
            }
            return false;
        }
        static bool FastJsonLit(string s, ref int i, string lit)
        {
            if (i + lit.Length > s.Length || string.CompareOrdinal(s, i, lit, 0, lit.Length) != 0) return false;
            i += lit.Length; return true;
        }
        static bool FastJsonNumber(string s, ref int i)
        {
            if (i < s.Length && s[i] == '-') i++;
            if (i >= s.Length) return false;
            if (s[i] == '0') i++;
            else if (s[i] >= '1' && s[i] <= '9') { while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++; }
            else return false;
            if (i < s.Length && s[i] == '.')
            {
                i++; if (i >= s.Length || s[i] < '0' || s[i] > '9') return false;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                i++; if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
                if (i >= s.Length || s[i] < '0' || s[i] > '9') return false;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            }
            return true;
        }
        // The day a recap file belongs to, by its name. One day of slack each side covers a note written past midnight.
        static bool RecapDayInRange(string file, TimelineQuery q)
        {
            if (q.From == DateTime.MinValue && q.To == DateTime.MinValue) return true;
            string name = Path.GetFileNameWithoutExtension(file);
            if (!name.StartsWith("recap_", StringComparison.Ordinal)) return true;
            DateTime day;
            if (!DateTime.TryParseExact(name.Substring(6), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) return true;
            if (q.From != DateTime.MinValue && day < q.From.Date.AddDays(-1)) return false;
            if (q.To != DateTime.MinValue && day > q.To.Date.AddDays(1)) return false;
            return true;
        }
        // Plain ASCII without escapes means the raw text is exactly what the JSON values decode to.
        static bool RawTermsMayMatch(string raw, List<string> terms)
        {
            if (terms.Count == 0) return true;
            for (int k = 0; k < terms.Count; k++) if (raw.IndexOf(terms[k], StringComparison.OrdinalIgnoreCase) < 0) return !SafeRaw(raw);
            return true;
        }
        static bool RawRecordMayMatch(string one, List<string> terms)
        {
            if (terms.Count == 0) return true;
            for (int k = 0; k < terms.Count; k++)
                if (one.IndexOf(terms[k], StringComparison.OrdinalIgnoreCase) < 0) return !SafeRaw(one);
            return true;
        }
        // A JSON file whose records could not be checked by the fast path: keep the old byte-for-byte reading rules.
        static void IrisSlow(string file, string raw, TimelineQuery query, List<string> terms, Shut shut, TimelineResult result)
        {
            List<string> recs = new List<string>();
            try { foreach (string one in Records(raw)) recs.Add(one); }
            catch { result.SkippedBroken++; return; }
            if (recs.Count == 0)
            {
                if (raw.Trim().Length > 0)
                {
                    bool ok = false;
                    try { J.Obj("{\"v\":" + raw + "}"); ok = true; }
                    catch { }
                    if (!ok) result.SkippedBroken++;
                }
                return;
            }
            bool fileBroken = false;
            foreach (string one in recs)
                try { AddIrisHit(one, file, query, terms, shut, result); }
                catch { result.SkippedBroken++; fileBroken = true; }
            if (!fileBroken)
            {
                bool ok = false;
                try { J.Obj("{\"v\":" + raw + "}"); ok = true; }
                catch { }
                if (!ok) result.SkippedBroken++;
            }
        }
        static int searchGeneration;
        static bool Superseded(int generation) { return Volatile.Read(ref searchGeneration) != generation; }
        static void FinishExcerpts(List<TimelineHit> hits)
        {
            foreach (TimelineHit h in hits)
            {
                if (h == null || h.ExcerptSource == null) continue;
                h.Excerpt = Snip(h.ExcerptSource, h.ExcerptTerms ?? new List<string>());
                h.ExcerptSource = null; h.ExcerptTerms = null;
            }
        }

        // One offline pass over the local files and live sessions: no model, no network, no writes.
        public static TimelineResult SearchTimeline(string root, IEnumerable<Sess> sessions, TimelineQuery query)
        {
            int generation = Interlocked.Increment(ref searchGeneration);
            if (query == null) query = new TimelineQuery();
            TimelineResult result = new TimelineResult();
            string source = (query.Source ?? "all").Trim().ToLowerInvariant();
            bool wantMeetings = source == "all" || source == "meetings";
            bool wantIris = source == "all" || source == "iris";
            bool wantSessions = source == "all" || source == "sessions";
            List<string> terms = TimelineTerms(query.Text);
            string baseDir = root ?? "";
            bool hasRoot = baseDir.Trim() != "";

            if (hasRoot)
            {
                Shut shut = Shut.Read(baseDir, day => true, (day, m, a, b, secret) =>
                {
                    if (!wantMeetings) return;
                    string title = J.Str(m, "title"), text = title + " " + Shut.Points(m), project = J.Str(m, "project"); bool inferred;
                    if (!InRange(a, query) || !Named(project, text, query.Project, out inferred) || !Has(text, terms)) return;
                    if (secret && !query.IncludePrivate) { result.ExcludedPrivate++; return; }
                    result.Hits.Add(new TimelineHit
                    {
                        Source = "meetings",
                        At = a,
                        End = b,
                        Title = title,
                        Project = project,
                        ProjectInferred = inferred,
                        ExcerptSource = text,
                        ExcerptTerms = terms,
                        RefId = day + "@" + a.ToString("HH:mm", CultureInfo.InvariantCulture),
                        Private = secret
                    });
                });
                result.SkippedBroken += shut.Broken;

                if (wantIris && !Superseded(generation))
                {
                    string logs = Path.Combine(baseDir, "logs");
                    if (Directory.Exists(logs))
                    {
                        string[] files = Directory.GetFiles(logs, "recap_*.json");
                        Array.Sort(files, StringComparer.Ordinal);
                        Array.Reverse(files);
                        foreach (string f in files)
                        {
                            if (Superseded(generation)) break;
                            if (!RecapDayInRange(f, query)) continue;
                            string raw = null;
                            try { raw = File.ReadAllText(f, Encoding.UTF8); }
                            catch { result.SkippedBroken++; continue; }
                            if (!FastJsonValid(raw))
                            {
                                IrisSlow(f, raw, query, terms, shut, result);
                                continue;
                            }
                            if (!RawTermsMayMatch(raw, terms)) continue;
                            foreach (string one in Records(raw))
                            {
                                if (Superseded(generation)) break;
                                if (!RawRecordMayMatch(one, terms)) continue;
                                try { AddIrisHit(one, f, query, terms, shut, result); }
                                catch { result.SkippedBroken++; }
                            }
                        }
                    }
                }
            }

            if (wantSessions && sessions != null && !Superseded(generation))
                foreach (Sess s in sessions)
                {
                    if (Superseded(generation)) break;
                    if (s == null) continue;
                    DateTime at = s.LastActive > 0 ? UnixToLocal(s.LastActive) : (s.Since != DateTime.MinValue ? s.Since : DateTime.Now);
                    string project = !string.IsNullOrEmpty(s.Repo) ? s.Repo : (s.Cwd ?? "");
                    string files = s.Did != null ? string.Join(" ", s.Did.Files.ToArray()) : "";
                    string text = (s.Title ?? "") + " " + (s.Cwd ?? "") + " " + (s.Repo ?? "") + " " + (s.LastReply ?? "") + " " + (s.Activity ?? "") + " " + files;
                    if (!InRange(at, query)) continue;
                    if (!ProjectMatch(project, query.Project)) continue;
                    if (!Has(text, terms)) continue;
                    bool priv = Personal.IsMatch(text);
                    if (priv && !query.IncludePrivate) { result.ExcludedPrivate++; continue; }
                    result.Hits.Add(new TimelineHit
                    {
                        Source = "sessions",
                        At = at,
                        End = at,
                        Title = Tracker.Name(s),
                        Project = project,
                        ExcerptSource = text,
                        ExcerptTerms = terms,
                        RefId = s.Id ?? "",
                        Private = priv
                    });
                }

            result.Hits = result.Hits.OrderByDescending(h => h.At).Take(Math.Max(1, query.Limit)).ToList();
            FinishExcerpts(result.Hits);
            result.ScopeLabel = "Local only \u00b7 " + source + " \u00b7 " + (query.IncludePrivate ? "private included" : "private excluded");
            return result;
        }

        public static bool IsPersonal(string text) { return Personal.IsMatch(text ?? ""); }
        public static bool IsPersonal(Meeting m) { return m.Private || IsPersonal(m.Title + " " + string.Join(" ", m.Points.Concat(m.Decisions).Concat(m.Actions).ToArray())); }

        // The newest of today's lines (newest first) that is neither personal nor from a private meeting. In doubt it stays out.
        public static string Newest(List<Bullet> today, List<Meeting> moms)
        {
            DateTime day = new DateTime(2000, 1, 1); List<DateTime[]> shut = new List<DateTime[]>();
            foreach (Meeting m in moms.Where(IsPersonal))
            {
                DateTime a = Shut.Clock(day, m.Start), b = Shut.Clock(day, m.End); if (a == DateTime.MinValue) return "";
                if (b == DateTime.MinValue || b < a) b = day.AddDays(2); shut.Add(new[] { a.AddMinutes(-1), b.AddMinutes(1) });
            }
            foreach (Bullet x in today)
            {
                DateTime at = Shut.Clock(day, x.Start); if (IsPersonal(x.Text) || shut.Count > 0 && (at == DateTime.MinValue || shut.Any(s => at >= s[0] && at <= s[1]))) continue;
                return x.Start + ", " + x.Text;
            }
            return "";
        }

        // The newest thing worked on, for the card after a break. Meetings stay out: older ones carry no privacy mark.
        public static string Latest(string root)
        {
            try
            {
                string logs = Path.Combine(root, "logs"); if (!Directory.Exists(logs)) return "";
                List<string> newest = Directory.GetFiles(logs, "recap_*.json").OrderByDescending(x => x).Take(3).ToList();
                Shut shut = Shut.Read(root, day => true, (day, m, a, b, secret) => { });
                foreach (string f in newest)
                    foreach (object r in J.List(J.Get(J.Obj("{\"v\":" + File.ReadAllText(f, Encoding.UTF8) + "}"), "v")).AsEnumerable().Reverse())
                    {
                        string kind = J.Str(r, "activity_type"), text = J.Str(r, "summary"); DateTime at = When(J.Str(r, "captured_start")); if (at == DateTime.MinValue) at = When(J.Str(r, "timestamp"));
                        if (kind == "meeting" || kind == "idle" || text == "" || J.List(J.Get(r, "dialogue")).Count > 2 || Intimate(r)) continue;
                        DateTime end = When(J.Str(r, "captured_end")); if (shut.Hides(at, end < at ? at : end, Speech(r))) continue;
                        return at.ToString("d MMM HH:mm", CultureInfo.InvariantCulture) + ", " + Snip(text, new List<string>());
                    }
            }
            catch (Exception e) { Log.Write("latest: " + e.GetType().Name); }
            return "";
        }
    }
}
