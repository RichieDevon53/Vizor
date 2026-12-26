using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Vizor.Deck
{
    // Finds words on drawing boards and keeps earlier copies of a board.
    static class Finder
    {
        public class Find { public string Board, File, Text, Id; public double X, Y; public DateTime Changed; public int Score; }
        public class Past { public string File; public DateTime At; public int Items; }

        const long MaxBytes = 30L * 1024 * 1024;
        const int ClipLen = 120;

        /* ---- small safe reads of the board format ---- */

        static byte[] ReadBytes(string path)
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists || fi.Length > MaxBytes) return null;
                using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (f.Length > MaxBytes) return null;
                    byte[] b = new byte[(int)f.Length];
                    int off = 0;
                    while (off < b.Length)
                    {
                        int n = f.Read(b, off, b.Length - off);
                        if (n <= 0) break;
                        off += n;
                    }
                    if (off == b.Length) return b;
                    byte[] t = new byte[off];
                    Array.Copy(b, t, off);
                    return t;
                }
            }
            catch { return null; }
        }

        // Elements of one board, or null when the file is missing, locked, huge or not a board.
        static List<Dictionary<string, object>> ReadBoard(string path)
        {
            byte[] raw = ReadBytes(path);
            if (raw == null) return null;
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;
                js.RecursionLimit = 64;
                object root = js.DeserializeObject(Encoding.UTF8.GetString(raw));
                Dictionary<string, object> d = root as Dictionary<string, object>;
                if (d == null) return null;
                object el;
                if (!d.TryGetValue("elements", out el) || el == null || el is string) return null;
                IEnumerable en = el as IEnumerable;
                if (en == null) return null;
                List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
                foreach (object o in en)
                {
                    Dictionary<string, object> e = o as Dictionary<string, object>;
                    if (e != null) list.Add(e);
                }
                return list;
            }
            catch { return null; }
        }

        static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v)) return null;
            return v as string;
        }

        static double Num(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v)) return 0;
            if (v is double) return (double)v;
            if (v is int) return (int)v;
            if (v is long) return (long)v;
            if (v is decimal) return (double)(decimal)v;
            if (v is float) return (float)v;
            return 0;
        }

        static bool Flag(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v)) return false;
            return v is bool && (bool)v;
        }

        /* ---- search ---- */

        static List<string> SplitWords(string words)
        {
            List<string> ws = new List<string>();
            if (words == null) return null;
            string[] raw = words.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (raw.Length == 0) return null;
            foreach (string w in raw)
            {
                if (w.Length < 2) return null;
                ws.Add(w);
            }
            return ws;
        }

        static bool HasAll(string s, List<string> ws)
        {
            if (s == null) return false;
            foreach (string w in ws)
                if (s.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        // One line, whitespace squeezed, at most 120 characters cut around the first match.
        static string Clip(string s, string key)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            bool gap = false;
            foreach (char c in s)
            {
                if (char.IsWhiteSpace(c)) { if (sb.Length > 0) gap = true; continue; }
                if (gap) { sb.Append(' '); gap = false; }
                sb.Append(c);
            }
            string t = sb.ToString();
            if (t.Length <= ClipLen) return t;
            int idx = string.IsNullOrEmpty(key) ? 0 : t.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) idx = 0;
            int start = idx - 24;
            if (start < 0) start = 0;
            if (start + ClipLen > t.Length) start = t.Length - ClipLen;
            char[] cs = t.Substring(start, ClipLen).ToCharArray();
            if (start > 0) { cs[0] = '.'; cs[1] = '.'; cs[2] = '.'; }
            if (start + ClipLen < t.Length) { cs[ClipLen - 3] = '.'; cs[ClipLen - 2] = '.'; cs[ClipLen - 1] = '.'; }
            return new string(cs);
        }

        public static List<Find> Search(string folder, string words, int most)
        {
            List<Find> res = new List<Find>();
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return res;
                if (most <= 0) return res;
                List<string> ws = SplitWords(words);
                if (ws == null) return res;
                string[] files;
                try { files = Directory.GetFiles(folder); } catch { return res; }
                foreach (string file in files)
                {
                    try
                    {
                        string ext = Path.GetExtension(file);
                        if (!string.Equals(ext, ".excalidraw", StringComparison.OrdinalIgnoreCase)) continue;
                        string bn = Path.GetFileNameWithoutExtension(file);
                        if (string.IsNullOrEmpty(bn)) continue;
                        string full = Path.GetFullPath(file);
                        FileInfo fi = new FileInfo(full);
                        if (!fi.Exists || fi.Length > MaxBytes) continue;
                        List<Dictionary<string, object>> els = ReadBoard(full);
                        if (els == null) continue;
                        DateTime changed = fi.LastWriteTime;
                        bool nameHit = HasAll(bn, ws);
                        int count = nameHit ? 1 : 0;
                        List<Find> mine = new List<Find>();
                        if (nameHit)
                        {
                            Find f = new Find();
                            f.Board = bn; f.File = full; f.Id = ""; f.X = 0; f.Y = 0;
                            f.Changed = changed; f.Text = Clip(bn, ws[0]);
                            mine.Add(f);
                        }
                        foreach (Dictionary<string, object> e in els)
                        {
                            if (Flag(e, "isDeleted")) continue;
                            string type = Str(e, "type");
                            if (type == null || !string.Equals(type, "text", StringComparison.OrdinalIgnoreCase)) continue;
                            string tx = Str(e, "originalText");   // "text" is broken into the lines of its box, even inside a long word
                            if (string.IsNullOrEmpty(tx)) tx = Str(e, "text");
                            if (string.IsNullOrEmpty(tx)) continue;
                            if (!HasAll(tx, ws)) continue;
                            string cid = Str(e, "containerId");
                            string id = Str(e, "id");
                            Find f = new Find();
                            f.Board = bn; f.File = full;
                            f.Id = string.IsNullOrEmpty(cid) ? (id ?? "") : cid;
                            f.X = Num(e, "x"); f.Y = Num(e, "y");
                            f.Changed = changed;
                            f.Text = Clip(tx, ws[0]);
                            mine.Add(f);
                            count++;
                        }
                        if (mine.Count == 0) continue;
                        foreach (Find f in mine) { f.Score = count; res.Add(f); }
                    }
                    catch { }
                }
                res.Sort(delegate(Find a, Find b)
                {
                    int c = b.Score.CompareTo(a.Score);
                    if (c != 0) return c;
                    c = b.Changed.CompareTo(a.Changed);
                    if (c != 0) return c;
                    c = string.Compare(a.File, b.File, StringComparison.OrdinalIgnoreCase);
                    if (c != 0) return c;
                    c = string.CompareOrdinal(a.Id, b.Id);
                    if (c != 0) return c;
                    return string.CompareOrdinal(a.Text, b.Text);
                });
                if (res.Count > most) res.RemoveRange(most, res.Count - most);
            }
            catch { }
            return res;
        }

        /* ---- history copies ---- */

        // History folder belongs to the board file, not to another board with a similar name.
        static string HistoryFolder(string boardFile)
        {
            string full = Path.GetFullPath(boardFile);
            string dir = Path.GetDirectoryName(full);
            string name = Path.GetFileNameWithoutExtension(full);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name)) return null;
            return Path.Combine(Path.Combine(dir, ".history"), name);
        }

        // Exact version name: yyyyMMdd-HHmmss.excalidraw and a real date.
        static bool When(string file, out DateTime at)
        {
            at = DateTime.MinValue;
            if (string.IsNullOrEmpty(file)) return false;
            string n = Path.GetFileName(file);
            if (n.Length != 26) return false;
            if (string.CompareOrdinal(n, 15, ".excalidraw", 0, 11) != 0) return false;
            DateTime t;
            if (!DateTime.TryParseExact(n.Substring(0, 15), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return false;
            at = t;
            return true;
        }

        static bool SameBytes(string a, string b)
        {
            byte[] x = ReadBytes(a), y = ReadBytes(b);
            if (x == null || y == null || x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
            return true;
        }

        public static bool Keep(string boardFile, DateTime now)
        {
            string tmp = null;
            bool moved = false;
            try
            {
                if (string.IsNullOrEmpty(boardFile) || !File.Exists(boardFile)) return false;
                byte[] data = ReadBytes(boardFile);
                if (data == null) return false;
                if (ReadBoard(boardFile) == null) return false;
                string hdir = HistoryFolder(boardFile);
                if (hdir == null) return false;
                string newest = null;
                DateTime newestAt = DateTime.MinValue;
                if (Directory.Exists(hdir))
                {
                    foreach (string f in Directory.GetFiles(hdir))
                    {
                        DateTime at;
                        if (!When(f, out at)) continue;
                        if (newest == null || at > newestAt) { newest = f; newestAt = at; }
                    }
                }
                if (newest != null)
                {
                    if (now - newestAt < TimeSpan.FromMinutes(5)) return false;
                    byte[] old = ReadBytes(newest);
                    if (old == null) return false;
                    bool same = old.Length == data.Length;
                    if (same)
                        for (int i = 0; i < data.Length; i++) if (old[i] != data[i]) { same = false; break; }
                    if (same) return false;
                }
                Directory.CreateDirectory(hdir);
                string target = Path.Combine(hdir, now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".excalidraw");
                // Copy into a name that does not fit the version pattern, then rename it into place.
                tmp = Path.Combine(hdir, ".tmp-" + Guid.NewGuid().ToString("N"));
                using (FileStream fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(data, 0, data.Length);
                    fs.Flush(true);
                }
                if (File.Exists(target)) File.Delete(target);
                File.Move(tmp, target);
                moved = true;
                return true;
            }
            catch { return false; }
            finally
            {
                if (!moved && tmp != null)
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
        }

        public static List<Past> Versions(string boardFile)
        {
            List<Past> res = new List<Past>();
            try
            {
                if (string.IsNullOrEmpty(boardFile) || !File.Exists(boardFile)) return res;
                string hdir = HistoryFolder(boardFile);
                if (hdir == null || !Directory.Exists(hdir)) return res;
                foreach (string f in Directory.GetFiles(hdir))
                {
                    DateTime at;
                    if (!When(f, out at)) continue;
                    List<Dictionary<string, object>> els = ReadBoard(f);
                    if (els == null) continue;
                    int items = 0;
                    foreach (Dictionary<string, object> e in els)
                        if (!Flag(e, "isDeleted")) items++;
                    Past p = new Past();
                    p.File = f; p.At = at; p.Items = items;
                    res.Add(p);
                }
                res.Sort(delegate(Past a, Past b)
                {
                    int c = b.At.CompareTo(a.At);
                    if (c != 0) return c;
                    return string.CompareOrdinal(a.File, b.File);
                });
            }
            catch { }
            return res;
        }

        public static void Thin(string boardFile, DateTime now)
        {
            try
            {
                if (string.IsNullOrEmpty(boardFile) || !File.Exists(boardFile)) return;
                string hdir = HistoryFolder(boardFile);
                if (hdir == null || !Directory.Exists(hdir)) return;
                DateTime cutoff24 = now.AddHours(-24);
                DateTime cutoff30 = now.AddDays(-30);
                List<KeyValuePair<string, DateTime>> vs = new List<KeyValuePair<string, DateTime>>();
                foreach (string f in Directory.GetFiles(hdir))
                {
                    DateTime at;
                    if (!When(f, out at)) continue;
                    vs.Add(new KeyValuePair<string, DateTime>(f, at));
                }
                HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, DateTime> v in vs)
                    if (v.Value >= cutoff24) keep.Add(v.Key);
                Dictionary<DateTime, KeyValuePair<string, DateTime>> best = new Dictionary<DateTime, KeyValuePair<string, DateTime>>();
                foreach (KeyValuePair<string, DateTime> v in vs)
                {
                    if (v.Value < cutoff30) continue;
                    DateTime day = v.Value.Date;
                    KeyValuePair<string, DateTime> old;
                    if (!best.TryGetValue(day, out old) || v.Value > old.Value || (v.Value == old.Value && string.CompareOrdinal(v.Key, old.Key) > 0))
                        best[day] = v;
                }
                foreach (KeyValuePair<string, DateTime> b in best.Values) keep.Add(b.Key);
                foreach (KeyValuePair<string, DateTime> v in vs)
                {
                    if (keep.Contains(v.Key)) continue;
                    try { File.Delete(v.Key); } catch { }
                }
            }
            catch { }
        }

        /* ---- tests ---- */

        static string Q(string s)
        {
            StringBuilder sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            sb.Append('"');
            return sb.ToString();
        }

        static string Write(string path, string content)
        {
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }

        static string Doc(params string[] els)
        {
            return "{\"type\":\"excalidraw\",\"version\":2,\"elements\":[" + string.Join(",", els) + "]}";
        }

        static string Shape(string id)
        {
            return "{\"id\":" + Q(id) + ",\"type\":\"rectangle\",\"isDeleted\":false,\"x\":1,\"y\":2,\"width\":100,\"height\":50}";
        }

        static string Txt(string id, string text, double x, double y, bool deleted, string container)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"id\":").Append(Q(id)).Append(",\"type\":\"text\",\"isDeleted\":").Append(deleted ? "true" : "false");
            sb.Append(",\"x\":").Append(x.ToString("R", CultureInfo.InvariantCulture)).Append(",\"y\":").Append(y.ToString("R", CultureInfo.InvariantCulture));
            sb.Append(",\"width\":10,\"height\":10,\"text\":").Append(Q(text)).Append(",\"originalText\":").Append(Q(text));
            sb.Append(",\"containerId\":");
            if (container == null) sb.Append("null"); else sb.Append(Q(container));
            sb.Append("}");
            return sb.ToString();
        }

        public static void Tests(Action<string, bool> Is)
        {
            string root = Path.Combine(Path.GetTempPath(), "vizor-finder-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                /* search: shape, deleted, separate texts, case, short words */
                string s1 = Path.Combine(root, "s1"); Directory.CreateDirectory(s1);
                string f1 = Write(Path.Combine(s1, "Alpha Board.excalidraw"), Doc(
                    Shape("shape1"),
                    Txt("t1", "Hello Finder\nWorld", 10, 20, false, "shape1"),
                    Txt("t2", "Hidden treasure", 0, 0, true, null),
                    Txt("t3", "red apple", 0, 0, false, null),
                    Txt("t4", "green pear", 0, 0, false, null),
                    Txt("t5", "Orphan text here", 5, 6, false, null)));
                List<Find> r = Search(s1, "finder", 50);
                Is("Finder: text in a shape is found under the shape id", r.Count == 1 && r[0].Id == "shape1" && r[0].Board == "Alpha Board");
                Is("Finder: found text is one line", r.Count == 1 && r[0].Text == "Hello Finder World");
                Is("Finder: found element keeps its position", r.Count == 1 && r[0].X == 10 && r[0].Y == 20);
                Is("Finder: found file and change time match the board", r.Count == 1 && r[0].File == Path.GetFullPath(f1) && r[0].Changed == File.GetLastWriteTime(f1));
                Is("Finder: deleted elements are not found", Search(s1, "treasure", 50).Count == 0);
                Is("Finder: words in different texts do not match", Search(s1, "red pear", 50).Count == 0);
                List<Find> rcase = Search(s1, "RED apple", 50);
                Is("Finder: all words in one text match in any case", rcase.Count == 1 && rcase[0].Id == "t3");
                List<Find> rone = Search(s1, "orphan", 50);
                Is("Finder: text without a shape uses its own id", rone.Count == 1 && rone[0].Id == "t5");
                Is("Finder: short words or an empty query give none", Search(s1, "a finder", 50).Count == 0 && Search(s1, "finder x", 50).Count == 0 && Search(s1, "", 50).Count == 0 && Search(s1, "   ", 50).Count == 0);

                /* search: name match */
                string s2 = Path.Combine(root, "s2"); Directory.CreateDirectory(s2);
                Write(Path.Combine(s2, "Tax Report 2026.excalidraw"), Doc(Txt("x1", "tax report body", 0, 0, false, null)));
                Write(Path.Combine(s2, "Only Name Here.excalidraw"), Doc());
                List<Find> rn = Search(s2, "tax report", 50);
                int emptyId = 0;
                foreach (Find f in rn) if (f.Id == "") emptyId++;
                Is("Finder: a name match gives one Find with empty id", rn.Count == 2 && emptyId == 1);
                Is("Finder: a name match keeps the board name as text", rn.Count == 2 && rn[0].Id == "" && rn[0].Board == "Tax Report 2026" && rn[0].Text == "Tax Report 2026");
                List<Find> ronly = Search(s2, "only name", 50);
                Is("Finder: a board with no matching text still matches by name", ronly.Count == 1 && ronly[0].Id == "" && ronly[0].Board == "Only Name Here");

                /* search: order */
                string s3 = Path.Combine(root, "s3"); Directory.CreateDirectory(s3);
                string hb = Path.Combine(s3, "High.excalidraw");
                string n1 = Path.Combine(s3, "NewerOne.excalidraw");
                string n2 = Path.Combine(s3, "NewerTwo.excalidraw");
                Write(hb, Doc(Txt("z1", "zebra one", 0, 0, false, null), Txt("z2", "zebra two", 0, 0, false, null)));
                Write(n1, Doc(Txt("z3", "zebra three", 0, 0, false, null)));
                Write(n2, Doc(Txt("z4", "zebra four", 0, 0, false, null)));
                File.SetLastWriteTime(hb, new DateTime(2026, 1, 1, 10, 0, 0));
                File.SetLastWriteTime(n1, new DateTime(2026, 1, 2, 10, 0, 0));
                File.SetLastWriteTime(n2, new DateTime(2026, 1, 3, 10, 0, 0));
                List<Find> ro = Search(s3, "zebra", 50);
                Is("Finder: results put the best score first then the newest board",
                    ro.Count == 4 && ro[0].Board == "High" && ro[1].Board == "High" && ro[2].Board == "NewerTwo" && ro[3].Board == "NewerOne" && ro[0].Score == 2 && ro[2].Score == 1);

                /* search: broken and odd files */
                string s4 = Path.Combine(root, "s4"); Directory.CreateDirectory(s4);
                Write(Path.Combine(s4, "Broken.excalidraw"), "{\"elements\":[{");
                Write(Path.Combine(s4, "NotArray.excalidraw"), "{\"elements\":42}");
                Write(Path.Combine(s4, "RootArray.excalidraw"), "[1,2,3]");
                Write(Path.Combine(s4, "Good.excalidraw"), Doc(Txt("g1", "quartz stone", 0, 0, false, null)));
                Write(Path.Combine(s4, "Odd.excalidraw"), "{\"elements\":[7,\"str\",{\"id\":5,\"type\":\"text\",\"originalText\":\"loud original\",\"x\":\"12\",\"y\":null,\"isDeleted\":\"yes\"}]}");
                List<Find> rb = Search(s4, "quartz", 50);
                Is("Finder: broken JSON beside a good file is skipped", rb.Count == 1 && rb[0].Board == "Good" && rb[0].Id == "g1");
                List<Find> rodd = Search(s4, "loud", 50);
                Is("Finder: wrong field types and missing fields do not throw", rodd.Count == 1 && rodd[0].Id == "" && rodd[0].X == 0 && rodd[0].Y == 0 && rodd[0].Text == "loud original");
                Is("Finder: files with an unusable elements field give nothing", Search(s4, "str", 50).Count == 0 && Search(s4, "42", 50).Count == 0);

                /* search: locked and huge files */
                string s5 = Path.Combine(root, "s5"); Directory.CreateDirectory(s5);
                Write(Path.Combine(s5, "Visible.excalidraw"), Doc(Txt("v1", "amber light", 0, 0, false, null)));
                string locked = Path.Combine(s5, "Locked.excalidraw");
                Write(locked, Doc(Txt("l1", "amber locked", 0, 0, false, null)));
                string huge = Path.Combine(s5, "Huge.excalidraw");
                string hdoc = Doc(Txt("h1", "amber huge", 0, 0, false, null));
                using (FileStream fs = new FileStream(huge, FileMode.Create, FileAccess.Write))
                {
                    byte[] hbts = Encoding.UTF8.GetBytes(hdoc);
                    fs.Write(hbts, 0, hbts.Length);
                    byte[] sp = Encoding.UTF8.GetBytes(new string(' ', 4096));
                    long left = 31L * 1024 * 1024;
                    while (left > 0) { int n = (int)Math.Min(left, sp.Length); fs.Write(sp, 0, n); left -= n; }
                }
                List<Find> rl;
                bool keepLocked;
                using (FileStream hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    rl = Search(s5, "amber", 50);
                    keepLocked = Keep(locked, new DateTime(2026, 2, 1, 9, 0, 0));
                }
                bool keepHuge = Keep(huge, new DateTime(2026, 2, 1, 9, 0, 0));
                bool keepBroken = Keep(Path.Combine(s4, "Broken.excalidraw"), new DateTime(2026, 2, 1, 9, 0, 0));
                Is("Finder: a locked board is skipped while a good one is found", rl.Count == 1 && rl[0].Board == "Visible");
                Is("Finder: a board over 30 MB is skipped", Search(s5, "huge", 50).Count == 0);
                Is("Finder: Keep skips locked, huge and broken boards", !keepLocked && !keepHuge && !keepBroken && !Directory.Exists(Path.Combine(s5, ".history")));

                /* search: long text clip */
                string s6 = Path.Combine(root, "s6"); Directory.CreateDirectory(s6);
                string longText = new string('a', 150) + "\n" + "middle  TARGET\twords" + "\n" + new string('b', 150);
                Write(Path.Combine(s6, "Long.excalidraw"), Doc(Txt("l1", longText, 0, 0, false, null)));
                List<Find> rg = Search(s6, "target", 50);
                Is("Finder: long text is cut to one line of at most 120 characters around the match",
                    rg.Count == 1 && rg[0].Text.Length <= 120 && rg[0].Text.IndexOf('\n') < 0 && rg[0].Text.IndexOf('\r') < 0 && rg[0].Text.IndexOf("TARGET", StringComparison.OrdinalIgnoreCase) >= 0);

                /* search: most, history, non-English names */
                string s7 = Path.Combine(root, "s7"); Directory.CreateDirectory(s7);
                Write(Path.Combine(s7, "Many.excalidraw"), Doc(
                    Txt("m1", "plum one", 0, 0, false, null), Txt("m2", "plum two", 0, 0, false, null), Txt("m3", "plum three", 0, 0, false, null),
                    Txt("m4", "plum four", 0, 0, false, null), Txt("m5", "plum five", 0, 0, false, null)));
                Is("Finder: most limits the number of results",
                    Search(s7, "plum", 50).Count == 5 && Search(s7, "plum", 2).Count == 2 && Search(s7, "plum", 1).Count == 1 && Search(s7, "plum", 0).Count == 0);
                Directory.CreateDirectory(Path.Combine(s7, ".history", "Many"));
                Write(Path.Combine(s7, ".history", "Many", "20260101-120000.excalidraw"), Doc(Txt("c1", "cellar secret", 0, 0, false, null)));
                Is("Finder: the history folder is not searched", Search(s7, "cellar", 50).Count == 0);
                Write(Path.Combine(s7, "Café Note.v2.excalidraw"), Doc(Txt("n1", "naïve décor", 0, 0, false, null)));
                List<Find> rc = Search(s7, "café note", 50);
                Is("Finder: boards with blanks, dots and non-English letters are named right", rc.Count == 1 && rc[0].Board == "Café Note.v2" && rc[0].Id == "");
                List<Find> rd = Search(s7, "DÉCOR", 50);
                Is("Finder: non-English text matches in any case", rd.Count == 1 && rd[0].Id == "n1");
                Is("Finder: a missing folder gives none", Search(Path.Combine(root, "nope"), "plum", 50).Count == 0 && Search(null, "plum", 50).Count == 0);

                /* Keep and Versions */
                string k1 = Path.Combine(root, "k1"); Directory.CreateDirectory(k1);
                string kb = Path.Combine(k1, "Board 2.excalidraw");
                Write(kb, Doc(Txt("a1", "one", 0, 0, false, null), Txt("a2", "two", 0, 0, false, null), Txt("a3", "gone", 0, 0, true, null)));
                DateTime t0 = new DateTime(2026, 3, 1, 10, 0, 0);
                bool kk = Keep(kb, t0);
                string h1 = Path.Combine(k1, ".history", "Board 2");
                string[] hf = Directory.Exists(h1) ? Directory.GetFiles(h1) : new string[0];
                Is("Finder: Keep makes a history folder and copies the board bytes",
                    kk && hf.Length == 1 && Path.GetFileName(hf[0]) == "20260301-100000.excalidraw" && SameBytes(hf[0], kb));
                Is("Finder: Keep leaves no temporary file behind", hf.Length == 1 && Path.GetFileName(hf[0]).IndexOf(".tmp", StringComparison.Ordinal) != 0);
                bool k4 = Keep(kb, t0.AddMinutes(4));
                Is("Finder: Keep does nothing again within five minutes", !k4 && Directory.GetFiles(h1).Length == 1);
                Write(kb, Doc(Txt("a1", "one", 0, 0, false, null), Txt("a2", "two", 0, 0, false, null), Txt("a4", "four", 0, 0, false, null), Txt("a3", "gone", 0, 0, true, null)));
                bool k5 = Keep(kb, t0.AddMinutes(5));
                List<Past> kv = Versions(kb);
                Is("Finder: Keep copies changed content after five minutes",
                    k5 && kv.Count == 2 && kv[0].At == t0.AddMinutes(5) && kv[1].At == t0 && Path.GetFileName(kv[0].File) == "20260301-100500.excalidraw" && SameBytes(kv[0].File, kb));
                Is("Finder: Past Items counts elements that are not deleted", kv.Count == 2 && kv[0].Items == 3 && kv[1].Items == 2);
                bool k10 = Keep(kb, t0.AddMinutes(10));
                Is("Finder: Keep does nothing for the same content after five minutes", !k10 && Versions(kb).Count == 2);
                Is("Finder: a missing board gives false and an empty list",
                    !Keep(Path.Combine(k1, "No Such.excalidraw"), t0) && Versions(Path.Combine(k1, "No Such.excalidraw")).Count == 0);

                /* Versions naming and counts */
                string v1 = Path.Combine(root, "v1"); Directory.CreateDirectory(v1);
                string vb = Path.Combine(v1, "Past Board.excalidraw");
                Write(vb, Doc(Txt("p1", "now", 0, 0, false, null)));
                string vh = Path.Combine(v1, ".history", "Past Board"); Directory.CreateDirectory(vh);
                Write(Path.Combine(vh, "20260101-120000.excalidraw"), "{\"elements\":[{\"id\":\"a\",\"type\":\"text\",\"isDeleted\":false},{\"id\":\"b\",\"type\":\"rectangle\",\"isDeleted\":false},{\"id\":\"c\",\"type\":\"text\",\"isDeleted\":true}]}");
                Write(Path.Combine(vh, "20260103-090000.excalidraw"), "{\"elements\":[{\"id\":\"d\",\"isDeleted\":true}]}");
                Write(Path.Combine(vh, "20260102-235959.excalidraw"), "{\"elements\":[{\"id\":\"e\"},{\"id\":\"f\",\"isDeleted\":false},7,\"x\"]}");
                Write(Path.Combine(vh, "20260106-000000.excalidraw"), "{bad json");
                Write(Path.Combine(vh, "notes.txt"), "keep me");
                Write(Path.Combine(vh, "20260104-000000.excalidraw.bak"), "keep me");
                Write(Path.Combine(vh, "20260104-000000.excalidrawx"), "keep me");
                Write(Path.Combine(vh, "20261340-000000.excalidraw"), "keep me");
                Write(Path.Combine(vh, "20260104-000000.EXCALIDRAW"), "keep me");
                List<Past> vv = Versions(vb);
                Is("Finder: Versions lists newest first and keeps only matching names",
                    vv.Count == 3 && Path.GetFileName(vv[0].File) == "20260103-090000.excalidraw" && Path.GetFileName(vv[1].File) == "20260102-235959.excalidraw" && Path.GetFileName(vv[2].File) == "20260101-120000.excalidraw");
                Is("Finder: Versions times come from the file name and Items counts live elements",
                    vv.Count == 3 && vv[0].At == new DateTime(2026, 1, 3, 9, 0, 0) && vv[0].Items == 0 && vv[1].Items == 2 && vv[2].Items == 2);

                /* Thin */
                string t1 = Path.Combine(root, "t1"); Directory.CreateDirectory(t1);
                string tb = Path.Combine(t1, "Board A.excalidraw");
                Write(tb, Doc(Txt("q1", "live", 0, 0, false, null)));
                string th = Path.Combine(t1, ".history", "Board A"); Directory.CreateDirectory(th);
                string[] keepNames = new string[] {
                    "20260630-115959.excalidraw", "20260629-130000.excalidraw", "20260629-120000.excalidraw",
                    "20260628-100000.excalidraw", "20260620-090000.excalidraw", "20260610-070000.excalidraw",
                    "20260531-120000.excalidraw" };
                string[] goneNames = new string[] {
                    "20260629-115959.excalidraw", "20260628-090000.excalidraw", "20260620-080000.excalidraw",
                    "20260531-110000.excalidraw", "20260530-230000.excalidraw", "20260501-010000.excalidraw",
                    "20260501-020000.excalidraw" };
                string[] foreign = new string[] { "notes.txt", "20260101-120000.excalidraw.bak", "20260101-120000.excalidrawx", "20261301-120000.excalidraw", "20260101-120000.EXCALIDRAW", ".tmp-abc" };
                foreach (string n in keepNames) Write(Path.Combine(th, n), "{\"elements\":[]}");
                foreach (string n in goneNames) Write(Path.Combine(th, n), "{\"elements\":[]}");
                foreach (string n in foreign) Write(Path.Combine(th, n), "keep me");
                string otherDir = Path.Combine(t1, ".history", "Board B"); Directory.CreateDirectory(otherDir);
                Write(Path.Combine(otherDir, "20260101-120000.excalidraw"), "{\"elements\":[]}");
                Directory.CreateDirectory(Path.Combine(th, "old"));
                Write(Path.Combine(th, "old", "20260101-120000.excalidraw"), "{\"elements\":[]}");
                DateTime tn = new DateTime(2026, 6, 30, 12, 0, 0);
                Thin(tb, tn);
                bool keepOk = true;
                foreach (string n in keepNames) if (!File.Exists(Path.Combine(th, n))) keepOk = false;
                bool goneOk = true;
                foreach (string n in goneNames) if (File.Exists(Path.Combine(th, n))) goneOk = false;
                bool foreignOk = true;
                foreach (string n in foreign) if (!File.Exists(Path.Combine(th, n))) foreignOk = false;
                Is("Finder: Thin keeps all of the last 24 hours and one per day", keepOk);
                Is("Finder: Thin deletes the rest", goneOk);
                Is("Finder: Thin leaves foreign and wrongly named files alone", foreignOk);
                Is("Finder: Thin leaves other boards and nested folders alone",
                    File.Exists(Path.Combine(otherDir, "20260101-120000.excalidraw")) && File.Exists(Path.Combine(th, "old", "20260101-120000.excalidraw")));
                bool thinMissing = true;
                try { Thin(Path.Combine(t1, "Missing.excalidraw"), tn); } catch { thinMissing = false; }
                Is("Finder: Thin does nothing for a missing board", thinMissing && File.Exists(Path.Combine(th, keepNames[0])));

                /* 60 boards of 200 texts */
                string p1 = Path.Combine(root, "p1"); Directory.CreateDirectory(p1);
                for (int b = 0; b < 60; b++)
                {
                    StringBuilder sb = new StringBuilder("{\"type\":\"excalidraw\",\"elements\":[");
                    for (int i = 0; i < 200; i++)
                    {
                        if (i > 0) sb.Append(',');
                        string tx = (b == 59 && i == 199) ? "the needle sits here" : ("board " + b + " line " + i + " common words");
                        sb.Append(Txt("e" + b + "_" + i, tx, i, b, false, null));
                    }
                    sb.Append("]}");
                    File.WriteAllText(Path.Combine(p1, "Perf " + b.ToString("00", CultureInfo.InvariantCulture) + ".excalidraw"), sb.ToString(), new UTF8Encoding(false));
                }
                Stopwatch sw = Stopwatch.StartNew();
                List<Find> rp = Search(p1, "needle", 20);
                sw.Stop();
                Is("Finder: 60 boards of 200 texts are searched in under 3 seconds",
                    rp.Count == 1 && rp[0].Board == "Perf 59" && sw.ElapsedMilliseconds < 3000);
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }
    }
}
