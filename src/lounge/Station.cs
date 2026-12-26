using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Vizor.Deck
{
    // One own television channel: a YouTube channel (whatever it streams now), one video, or a playlist.
    class Station
    {
        public string Name = "", Kind = "", Id = "", Owner = "";   // Kind: channel | video | list. Owner: the channel behind a livestream, for when that stream ends
        public class Found { public string Video = "", List = "", Say = ""; }

        public static Station From(object o) { Station s = new Station { Name = J.Str(o, "name"), Kind = J.Str(o, "kind"), Id = J.Str(o, "id"), Owner = J.Str(o, "owner") }; return s.Id == "" ? null : s; }
        public Dictionary<string, object> Save() { Dictionary<string, object> d = new Dictionary<string, object>(); d["name"] = Name; d["kind"] = Kind; d["id"] = Id; d["owner"] = Owner; return d; }

        // What was pasted, without asking anybody. Null when it is no YouTube link.
        public static Station Parse(string text)
        {
            text = text.Trim(); if (Regex.IsMatch(text, @"^@[\w.\-·]{2,60}$")) return new Station { Kind = "channel", Id = text };
            Uri u; if (!Uri.TryCreate(text.Contains("://") ? text : "https://" + text, UriKind.Absolute, out u) || u.Scheme != "https" && u.Scheme != "http") return null;
            string host = Regex.Replace(u.Host.ToLowerInvariant(), @"^(www|m|music)\.", ""), path = Uri.UnescapeDataString(u.AbsolutePath); Match m;
            if (host == "youtu.be") { m = Regex.Match(path, @"^/([\w-]{11})(/|$)"); return m.Success ? new Station { Kind = "video", Id = m.Groups[1].Value } : null; }
            if (host != "youtube.com") return null;
            m = Regex.Match(u.Query, @"[?&]v=([\w-]{11})(&|$)"); if (path == "/watch" && m.Success) return new Station { Kind = "video", Id = m.Groups[1].Value };
            m = Regex.Match(path, @"^/(live|embed|shorts)/([\w-]{11})(/|$)"); if (m.Success) return new Station { Kind = "video", Id = m.Groups[2].Value };
            m = Regex.Match(u.Query, @"[?&]list=([\w-]{12,60})(&|$)"); if (m.Success) return new Station { Kind = "list", Id = m.Groups[1].Value };
            m = Regex.Match(path, @"^/(@[\w.\-·]{2,60}|channel/UC[\w-]{22}|c/[^/]+|user/[^/]+)(/|$)"); return m.Success ? new Station { Kind = "channel", Id = m.Groups[1].Value } : null;
        }

        /* ---- questions to YouTube's public pages; always from a background thread ---- */
        static string Get(string url)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url); r.Timeout = r.ReadWriteTimeout = 20000; r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            r.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36"; r.Headers["Accept-Language"] = "en"; r.Headers["Cookie"] = "SOCS=CAI"; // the cookie skips the consent page
            try { using (HttpWebResponse a = (HttpWebResponse)r.GetResponse()) using (StreamReader s = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) return s.ReadToEnd(); }
            catch (WebException e) { HttpWebResponse a = e.Response as HttpWebResponse; if (a == null) throw new InvalidOperationException("YouTube does not answer. Check your connection."); int code = (int)a.StatusCode; a.Close(); if (code == 404 || code == 400 || code == 401 || code == 403) return ""; throw new InvalidOperationException("YouTube answered " + code + ". Try again later."); }
        }
        static string One(string pattern, string text) { Match m = Regex.Match(text, pattern, RegexOptions.Singleline); return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : ""; }
        // YouTube leaves "isLiveNow" out of some pages; "isLive" is in every page of a running stream, and not in an announced one.
        static bool Live(string page) { return Regex.IsMatch(page, "\"videoDetails\":\\{\"videoId\".{0,9000}?\"isLive\":true", RegexOptions.Singleline); }
        // The livestream on a channel's /live page, or "" when it only announces one or shows the channel instead.
        public static string LiveOn(string page) { return Live(page) ? One("<link rel=\"canonical\" href=\"https://www\\.youtube\\.com/watch\\?v=([\\w-]{11})\"", page) : ""; }
        public static string OwnerOn(string page) { string a = One("\"videoDetails\":\\{\"videoId\".{0,6000}?\"channelId\":\"(UC[\\w-]{22})\"", page); return a != "" ? a : One("<link rel=\"canonical\" href=\"https://www\\.youtube\\.com/channel/(UC[\\w-]{22})\"", page); }

        // Checks a pasted link and gives it a name. The message of an exception can be shown.
        public static Station Read(string text)
        {
            Station s = Parse(text); if (s == null) throw new InvalidOperationException("That is no YouTube link. Paste a channel, a livestream, a video or a playlist.");
            if (s.Kind == "channel")
            {
                string page = Get("https://www.youtube.com/" + s.Id + "/live"); if (page == "") throw new InvalidOperationException("YouTube knows no such channel.");
                s.Owner = OwnerOn(page); string live = LiveOn(page); if (live != "") s.Name = Author("https://www.youtube.com/watch?v=" + live); if (s.Name == "") s.Name = One("<meta property=\"og:title\" content=\"([^\"]*)\"", page);
            }
            else if (s.Kind == "list") { string o = Get("https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString("https://www.youtube.com/playlist?list=" + s.Id)); if (o == "") throw new InvalidOperationException("This playlist is private or gone."); s.Name = J.Str(J.Obj(o), "title"); }
            else
            {
                string page = Get("https://www.youtube.com/watch?v=" + s.Id), o = Get("https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString("https://www.youtube.com/watch?v=" + s.Id)); if (o == "") throw new InvalidOperationException("This video is private, gone, or not allowed outside YouTube.");
                bool live = Live(page); if (live) s.Owner = OwnerOn(page); s.Name = J.Str(J.Obj(o), live ? "author_name" : "title");
            }
            if (s.Name.Trim() == "") s.Name = s.Id.Replace("channel/", ""); s.Name = s.Name.Trim(); if (s.Name.Length > 80) s.Name = s.Name.Substring(0, 80); return s;
        }
        static string Author(string video) { string o = Get("https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString(video)); return o == "" ? "" : J.Str(J.Obj(o), "author_name"); }

        // What to play now. "again": the stored livestream is over, look for the channel's next one.
        public Found Now(bool again)
        {
            if (Kind == "list") return new Found { List = Id }; if (Kind == "video" && !(again && Owner != "")) return new Found { Video = Id };
            string page = Get("https://www.youtube.com/" + (Kind == "video" ? "channel/" + Owner : Id) + "/live"), live = LiveOn(page); if (page == "") return new Found { Say = "This channel is gone." };
            return live != "" ? new Found { Video = live } : new Found { Say = Name + " is not live right now." };
        }
        public string Url { get { return "https://www.youtube.com/" + (Kind == "video" ? "watch?v=" + Id : Kind == "list" ? "playlist?list=" + Id : Id); } }
        // YouTube keeps every upload of a channel in a playlist of its own.
        public string Uploads { get { return Owner.StartsWith("UC") ? "UU" + Owner.Substring(2) : ""; } }

        public static void Tests(Action<string, bool> Is)
        {
            Func<string, string> p = t => { Station s = Parse(t); return s == null ? "" : s.Kind + ":" + s.Id; };
            Is("tv: channel links", p("https://www.youtube.com/@KOMPASTV/live") == "channel:@KOMPASTV" && p("@LofiGirl") == "channel:@LofiGirl" && p("youtube.com/channel/UCSJ4gkVC6NrvII8umztf0Ow") == "channel:channel/UCSJ4gkVC6NrvII8umztf0Ow");
            Is("tv: video and playlist links", p("https://youtu.be/4t4AQ15yj1M?si=x") == "video:4t4AQ15yj1M" && p("https://m.youtube.com/watch?app=desktop&v=4t4AQ15yj1M&list=PL1234567890ab") == "video:4t4AQ15yj1M" && p("https://www.youtube.com/live/4t4AQ15yj1M") == "video:4t4AQ15yj1M" && p("https://www.youtube.com/playlist?list=PL1234567890ab") == "list:PL1234567890ab");
            Is("tv: anything else is refused", p("https://example.com/watch?v=4t4AQ15yj1M") == "" && p("https://youtube.com.evil.com/@x1") == "" && p("hello") == "" && p("javascript:alert(1)") == "" && p("") == "");
            string on = "<link rel=\"canonical\" href=\"https://www.youtube.com/watch?v=4t4AQ15yj1M\"> \"videoDetails\":{\"videoId\":\"4t4AQ15yj1M\",\"channelId\":\"UCSJ4gkVC6NrvII8umztf0Ow\",\"isLive\":true}"; Is("tv: only a running stream counts as live", LiveOn(on) == "4t4AQ15yj1M" && LiveOn(on.Replace(":true", ":false")) == "" && OwnerOn(on) == "UCSJ4gkVC6NrvII8umztf0Ow");
            Station k = From(J.Obj(J.Text(new Station { Name = "a", Kind = "list", Id = "x", Owner = "y" }.Save()))); Is("tv: a channel survives saving", k.Name == "a" && k.Kind == "list" && k.Id == "x" && k.Owner == "y");
        }
    }
}
