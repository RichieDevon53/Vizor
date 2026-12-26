using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;

namespace Vizor.Deck
{
    class Story { public string Title = "", Url = "", From = ""; public DateTime At = DateTime.MinValue; public bool Ai; }

    // The news Inky brings: real headlines with their source and link, as published. Nothing is rewritten and no model is asked.
    class Paper
    {
        public class Feed { public string Name, Url; public bool Ai = true; public Feed(string n, string u, bool ai = true) { Name = n; Url = u; Ai = ai; } }
        public static readonly Feed[] Feeds = {
            new Feed("Hacker News", "https://hn.algolia.com/api/v1/search?tags=front_page&hitsPerPage=40", false), new Feed("OpenAI", "https://openai.com/news/rss.xml"), new Feed("Google DeepMind", "https://deepmind.google/blog/rss.xml"),
            new Feed("Hugging Face", "https://huggingface.co/blog/feed.xml"), new Feed("arXiv cs.AI", "https://rss.arxiv.org/rss/cs.AI"), new Feed("The Verge", "https://www.theverge.com/rss/ai-artificial-intelligence/index.xml"), new Feed("Google AI", "https://blog.google/technology/ai/rss/") };
        public const int PerIssue = 3, PerDay = 3; const int Remember = 600, Biggest = 4 << 20; static readonly TimeSpan Apart = TimeSpan.FromHours(4), Old = TimeSpan.FromDays(7);

        public bool On = true, Busy; public string Error = ""; public readonly List<Story> Waiting = new List<Story>(); public Action Changed = delegate { };
        public Func<bool> Quiet = () => false; public Func<DateTime> Clock = () => DateTime.Now; public Func<Feed, Task<string>> Get = Load; public Action<string> Open = Browse;
        readonly string file; bool blind; readonly List<string> seen = new List<string>(); readonly Dictionary<string, double> taste = new Dictionary<string, double>(); DateTime last = DateTime.MinValue, tried = DateTime.MinValue; int today; readonly Random dice = new Random(); System.Windows.Forms.Timer clock;

        public Paper(string file) { this.file = file; if (file != "") Read(); }
        public void Watch() { clock = new System.Windows.Forms.Timer { Interval = 60000 }; clock.Tick += async delegate { if (Due) await Fetch(false); }; clock.Start(); }
        public void Shut() { if (clock != null) { clock.Stop(); clock.Dispose(); clock = null; } }
        // By himself only by day, a few times, when the last issue is read and nobody is in a call or in focus.
        public bool Due { get { DateTime n = Clock(); return On && !Busy && Waiting.Count == 0 && !Quiet() && n.Hour >= 8 && n.Hour < 22 && n - last >= Apart && n - tried >= TimeSpan.FromMinutes(30) && (last.Date != n.Date || today < PerDay); } }

        public async Task Fetch(bool asked)
        {
            if (Busy || !On) return; Busy = true; Error = ""; tried = Clock(); if (asked) Changed();
            try
            {
                List<Story> all = new List<Story>(); int bad = 0; Task<List<Story>>[] jobs = Feeds.Select(f => One(f)).ToArray();
                foreach (Task<List<Story>> j in jobs) { List<Story> l = await j; if (l == null) bad++; else all.AddRange(l); }
                DateTime n = Clock(); List<Story> pick = Pick(all, n); if (pick.Count > 0) { if (last.Date != n.Date) today = 0; if (!asked) today++; last = n; Waiting.AddRange(pick); foreach (Story s in pick) Mark(s); Save(); }
                else if (asked) Error = bad == Feeds.Length ? "No news source answered. Check the internet." : "Nothing new since the last time.";
            }
            catch (Exception e) { Log.Write("news: " + e.GetType().Name); if (asked) Error = "The news could not be read."; }
            finally { Busy = false; Changed(); }
        }
        async Task<List<Story>> One(Feed f) { try { string t = await Get(f); return await Task.Run(() => Parse(f, t)); } catch (Exception e) { Log.Write("news: " + f.Name + " " + e.GetType().Name); return null; } }

        /* ---- choosing ---- */
        double Taste(string from) { double v; return taste.TryGetValue(from, out v) ? v : 1; }
        // Two about AI and one about anything else, drawn by lot. What you ask more of comes more often.
        public List<Story> Pick(List<Story> all, DateTime now)
        {
            List<Story> pool = all.Where(s => now - s.At < Old && s.At - now < TimeSpan.FromDays(1) && !seen.Contains(Key(s))).GroupBy(s => Key(s)).Select(g => g.First()).ToList(), l = new List<Story>();
            for (int i = 0; i < PerIssue; i++)
            {
                List<Story> from = pool.Where(s => s.Ai == (i < 2)).ToList(); if (from.Count == 0) from = pool; if (from.Count == 0) break; List<IGrouping<string, Story>> src = from.GroupBy(s => s.From).ToList(); List<IGrouping<string, Story>> other = src.Where(g => !l.Any(s => s.From == g.Key)).ToList(); if (other.Count > 0) src = other;
                double at = dice.NextDouble() * src.Sum(g => Taste(g.Key)); IGrouping<string, Story> won = src[src.Count - 1]; foreach (IGrouping<string, Story> g in src) { at -= Taste(g.Key); if (at <= 0) { won = g; break; } }
                List<Story> best = won.OrderByDescending(s => s.At).Take(12).ToList(); Story take = best[dice.Next(best.Count)]; l.Add(take); pool.Remove(take);
            }
            return l;
        }
        static string Key(Story s) { return s.Url.ToLowerInvariant(); }
        void Mark(Story s) { seen.Remove(Key(s)); seen.Add(Key(s)); if (seen.Count > Remember) seen.RemoveRange(0, seen.Count - Remember); }

        /* ---- the buttons ---- */
        public void Read_() { if (Waiting.Count == 0) return; string u = Waiting[0].Url; Drop(); Open(u); }
        public void Skip() { if (Waiting.Count == 0) return; string f = Waiting[0].From; taste[f] = Math.Max(0.3, Taste(f) * 0.85); Drop(); }
        public void More() { if (Waiting.Count == 0) return; string f = Waiting[0].From; taste[f] = Math.Min(4, Taste(f) * 1.5); Waiting.Add(Waiting[0]); Drop(); }
        void Drop() { Waiting.RemoveAt(0); Save(); Changed(); }
        public void Switch() { On = !On; if (!On) Waiting.Clear(); Error = ""; Save(); Changed(); }
        static void Browse(string url) { if (Safe(url) == "") return; try { Process.Start(url); } catch (Exception e) { Log.Write("news open: " + e.GetType().Name); } }

        /* ---- reading what comes from outside ---- */
        static readonly HttpClient http = Client();
        static HttpClient Client() { HttpClient c = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = Biggest }; c.DefaultRequestHeaders.Add("User-Agent", "Vizor/1.0"); return c; }
        static async Task<string> Load(Feed f) { using (HttpResponseMessage r = await http.GetAsync(f.Url)) { r.EnsureSuccessStatusCode(); return Encoding.UTF8.GetString(await r.Content.ReadAsByteArrayAsync()); } }
        // Only plain https links are ever handed to the browser.
        public static string Safe(string url) { Uri u; return Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out u) && u.Scheme == "https" && u.UserInfo == "" && u.AbsoluteUri.Length < 1000 ? u.AbsoluteUri : ""; }
        public static string Plain(string t)
        {
            t = Regex.Replace(System.Net.WebUtility.HtmlDecode(t ?? ""), @"</?[a-zA-Z][^<>]{0,200}>", ""); StringBuilder b = new StringBuilder(); foreach (char c in t) { UnicodeCategory k = char.GetUnicodeCategory(c); if (k == UnicodeCategory.Format || k == UnicodeCategory.PrivateUse || k == UnicodeCategory.OtherNotAssigned) continue; b.Append(char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c); }
            t = Regex.Replace(b.ToString(), " {2,}", " ").Trim(); return t.Length > 180 ? t.Substring(0, 177).TrimEnd() + "..." : t;
        }
        static DateTime When(string t) { DateTimeOffset d; return DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out d) ? d.LocalDateTime : DateTime.MinValue; }
        public static List<Story> Parse(Feed f, string text)
        {
            List<Story> l = new List<Story>(); Action<string, string, string> add = (title, url, at) => { Story s = new Story { Title = Plain(title), Url = Safe(url), At = When(at), From = f.Name, Ai = f.Ai }; if (s.Title != "" && s.Url != "" && s.At != DateTime.MinValue) l.Add(s); }; text = text.TrimStart('\uFEFF', ' ', '\r', '\n');
            if (text.StartsWith("{")) { foreach (object h in J.List(J.Get(J.Obj(text), "hits"))) if (J.Num(h, "points") >= 60) { string u = J.Str(h, "url"); add(J.Str(h, "title"), Safe(u) != "" ? u : "https://news.ycombinator.com/item?id=" + J.Num(h, "objectID"), J.Str(h, "created_at")); } return l; }
            XmlDocument d = new XmlDocument { XmlResolver = null }; using (XmlReader r = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = Biggest })) d.Load(r);
            foreach (XmlNode n in d.SelectNodes("//*[local-name()='item' or local-name()='entry']"))
            {
                Func<string, XmlNode> child = k => n.ChildNodes.Cast<XmlNode>().FirstOrDefault(c => c.LocalName == k && (c.Prefix == "" || c.Prefix == "dc")); Func<string, string> words = k => { XmlNode c = child(k); return c == null ? "" : c.InnerText; };
                XmlNode link = n.ChildNodes.Cast<XmlNode>().FirstOrDefault(c => c.LocalName == "link" && c.Attributes != null && c.Attributes["href"] != null && (c.Attributes["rel"] == null || c.Attributes["rel"].Value == "alternate")); add(words("title"), link != null ? link.Attributes["href"].Value : words("link"), words("pubDate") != "" ? words("pubDate") : words("published") != "" ? words("published") : words("updated")); if (l.Count >= 60) break;
            }
            return l;
        }

        /* ---- kept between runs ---- */
        void Read()
        {
            Dictionary<string, object> d = Disk.Read(file, out blind); if (d.ContainsKey("on")) On = J.Yes(d, "on"); last = When(J.Str(d, "last")); today = (int)J.Num(d, "today"); foreach (object o in J.List(J.Get(d, "seen"))) seen.Add(Convert.ToString(o)); Dictionary<string, object> t = J.Get(d, "taste") as Dictionary<string, object>; if (t != null) foreach (string k in t.Keys) taste[k] = Math.Max(0.3, Math.Min(4, J.Dbl(t, k)));
            foreach (object o in J.List(J.Get(d, "waiting"))) { Story s = new Story { Title = Plain(J.Str(o, "title")), Url = Safe(J.Str(o, "url")), From = Plain(J.Str(o, "from")), At = When(J.Str(o, "at")), Ai = J.Yes(o, "ai") }; if (s.Url != "" && s.Title != "") Waiting.Add(s); }
        }
        void Save()
        {
            if (file == "" || blind) return; Func<DateTime, string> day = x => x == DateTime.MinValue ? "" : x.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture); Dictionary<string, object> d = new Dictionary<string, object>(); d["on"] = On; d["last"] = day(last); d["today"] = today; d["seen"] = seen; d["taste"] = taste; d["waiting"] = Waiting.Select(s => new Dictionary<string, object> { { "title", s.Title }, { "url", s.Url }, { "from", s.From }, { "at", day(s.At) }, { "ai", s.Ai } }).ToList();
            try { Disk.Write(file, J.Text(d)); } catch (Exception e) { Log.Write("news save: " + e.GetType().Name); }
        }
        public static Paper Demo(DateTime now)
        {
            Paper p = new Paper(""); p.Waiting.Add(new Story { Title = "A small model learns to repair its own tests, and tells you when it cannot", Url = "https://example.com/a", From = "Hugging Face", At = now.AddHours(-3), Ai = true }); p.Waiting.Add(new Story { Title = "Second", Url = "https://example.com/b", From = "The Verge", At = now.AddHours(-9), Ai = true }); p.Waiting.Add(new Story { Title = "Third", Url = "https://example.com/c", From = "Hacker News", At = now.AddDays(-1) }); return p;
        }

        public static void Tests(Action<string, bool> Is)
        {
            Feed rss = new Feed("R", ""), hn = Feeds[0]; string item = "<item><title><![CDATA[One &amp; <b>two</b>\u202E three]]></title><link>https://a.example/1</link><pubDate>Wed, 23 Dec 2026 00:00:00 GMT</pubDate></item>";
            List<Story> a = Parse(rss, "<?xml version=\"1.0\"?><rss xmlns:media=\"http://m\"><channel><title>Feed</title>" + item + "<item><title>Bad</title><link>javascript:alert(1)</link><pubDate>Wed, 23 Dec 2026 00:00:00 GMT</pubDate></item><item><title>File</title><link>file:///C:/x.exe</link><pubDate>Wed, 23 Dec 2026 00:00:00 GMT</pubDate></item></channel></rss>"); Is("news: a headline is kept as published, without markup", a.Count == 1 && a[0].Title == "One & two three" && a[0].Url == "https://a.example/1");
            List<Story> b = Parse(rss, "<feed xmlns=\"http://www.w3.org/2005/Atom\"><entry><title type=\"html\">Atom</title><link rel=\"replies\" href=\"https://a.example/no\"/><link rel=\"alternate\" href=\"https://a.example/2\"/><published>2026-12-25T07:00:00-05:00</published></entry></feed>"); Is("news: Atom too", b.Count == 1 && b[0].Url == "https://a.example/2" && b[0].At.ToUniversalTime() == new DateTime(2026, 12, 25, 12, 0, 0));
            bool stopped = false; try { Parse(rss, "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///C:/Windows/win.ini\">]><rss><item><title>&e;</title></item></rss>"); } catch (XmlException) { stopped = true; } Is("news: a page that wants to read files is refused", stopped);
            List<Story> c = Parse(hn, "{\"hits\":[{\"title\":\"Big\",\"url\":\"https://b.example/\",\"points\":300,\"created_at\":\"2026-12-25T01:00:00Z\",\"objectID\":\"5\"},{\"title\":\"Ask\",\"url\":null,\"points\":90,\"created_at\":\"2026-12-25T01:00:00Z\",\"objectID\":\"7\"},{\"title\":\"Small\",\"url\":\"https://c.example/\",\"points\":3,\"created_at\":\"2026-12-25T01:00:00Z\",\"objectID\":\"6\"}]}"); Is("news: what few people read is left out", c.Count == 2 && c[1].Url == "https://news.ycombinator.com/item?id=7");
            string dir = Path.Combine(Path.GetTempPath(), "vizor-news-" + Guid.NewGuid().ToString("N")), at = Path.Combine(dir, "news.json"); try
            {
                DateTime now = new DateTime(2026, 12, 25, 9, 0, 0); Func<Paper> make = () => { Paper q = new Paper(at) { Clock = () => now }; q.Get = f => { if (f.Name == "OpenAI") throw new HttpRequestException(); StringBuilder t = new StringBuilder("<rss>"); for (int i = 0; i < 9; i++) t.Append("<item><title>" + f.Name + " " + i + "</title><link>https://" + f.Name.Replace(" ", "").ToLowerInvariant() + ".example/" + i + "</link><pubDate>Thu, 24 Dec 2026 0" + i + ":00:00 GMT</pubDate></item>"); return Task.FromResult(t + "</rss>"); }; return q; };
                Paper p = make(); int told = 0; string opened = ""; p.Changed = () => told++; p.Open = u => opened = u; Is("news: by day, when it is quiet", p.Due); p.Quiet = () => true; bool hush = p.Due; p.Quiet = () => false; now = now.AddHours(-3); bool early = p.Due; now = now.AddHours(3); Is("news: not in a call or in focus, not at night", !hush && !early);
                Task.Run(() => p.Fetch(false)).Wait(); Is("news: two about AI, one about something else, although a source is down", p.Waiting.Count == 3 && p.Waiting.Count(s => s.Ai) == 2 && p.Waiting.Select(s => s.From).Distinct().Count() == 3 && told > 0 && !p.Due); List<string> first = p.Waiting.Select(s => s.Url).ToList(); p.Read_(); Is("news: OPEN hands over the link once", opened == first[0] && p.Waiting.Count == 2);
                string from = p.Waiting[0].From; p.More(); Is("news: MORE LIKE THIS keeps the story and likes the source", p.Waiting.Count == 2 && p.Waiting[1].From == from && p.Taste(from) == 1.5); p.Skip(); p.Skip(); now = now.AddHours(2); bool soon = p.Due; now = now.AddHours(3); Is("news: hours apart", !soon && p.Due);
                Paper q0 = make(); Task.Run(() => q0.Fetch(false)).Wait(); Is("news: never the same story twice, also after a restart", q0.Waiting.Count == 3 && !q0.Waiting.Any(s => first.Contains(s.Url)) && q0.Taste(from) != 1); Paper q1 = make(); Is("news: what is not read yet waits", q1.Waiting.Count == 3); while (q1.Waiting.Count > 0) q1.Skip(); now = now.AddHours(4); q1 = make(); Task.Run(() => q1.Fetch(false)).Wait(); while (q1.Waiting.Count > 0) q1.Skip(); now = now.AddHours(4); Is("news: three issues a day are enough", !q1.Due); now = now.AddHours(16); Is("news: the next day starts again", q1.Due);
                q1.Get = f => { throw new HttpRequestException(); }; Task.Run(() => q1.Fetch(true)).Wait(); Is("news: without internet it says so when asked", q1.Error.Contains("internet") && !q1.Busy); q1.Switch(); Is("news: off is off", !q1.Due && !make().On);
            }
            catch (Exception e) { Is("news: " + e, false); } finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }
}
