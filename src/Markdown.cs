using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Vizor
{
    [Flags]
    public enum RunStyle { Normal = 0, Bold = 1, Italic = 2, Code = 4, Head = 8, Soft = 16 }

    public class MdRun
    {
        public string Text;
        public RunStyle Style;
        public string Url = "";
        public MdRun(string text, RunStyle style) { Text = text; Style = style; }
        public MdRun(string text, RunStyle style, string url) { Text = text; Style = style; Url = url ?? ""; }
    }

    public class MdBlock
    {
        public List<MdRun> Runs = new List<MdRun>();
        public string Marker = "";   // bullet or number, drawn in the indent
        public int Indent;           // nesting level; 1 = first list level
        public bool Code, Rule, Gap; // Gap = breathing room before this block
        public bool Table, TableHeader;
        public int TableCols;
        public List<List<MdRun>> Cells; // null for non-table blocks
    }

    /* Markdown for text that is still arriving. Unclosed syntax is rendered as if it
       were already closed, so markers never flash on screen and nothing waits for the end. */
    public static class Markdown
    {
        static readonly Regex ItemRe = new Regex(@"^(\s*)([-*+]|\d{1,3}[.)])\s+(.*)$");
        static readonly Regex RuleRe = new Regex(@"^\s*([-*_])(\s*\1){2,}\s*$");
        static readonly Regex PendingRe = new Regex(@"^\s*(#{1,6}|[-*+]|\d{1,3}[.)]?|`{1,2})\s*$");

        public static List<MdBlock> Parse(string source, bool streaming)
        {
            List<MdBlock> blocks = new List<MdBlock>();
            string[] lines = (source ?? "").Replace("\r\n", "\n").Split('\n');
            bool inCode = false, gap = false, headed = false, piped = false; // headed: the table has its separator; piped: the last line was a row
            int fence = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                bool last = i == lines.Length - 1, open = last && streaming;
                string trimmed = line.Trim();
                int ticks = 0;
                while (ticks < trimmed.Length && trimmed[ticks] == '`') ticks++;
                // An opening fence has no more backticks on its line; a closing one is at least as long and bare.
                if (inCode ? ticks >= fence && ticks == trimmed.Length : ticks >= 3 && trimmed.IndexOf('`', ticks) < 0)
                {
                    inCode = !inCode; fence = ticks; gap = true; piped = headed = false;
                    continue;
                }
                if (inCode)
                {
                    if (last && line.Length == 0) continue;
                    // A closing fence arrives one backtick at a time.
                    if (open && ticks > 0 && ticks == trimmed.Length) continue;
                    MdBlock code = new MdBlock { Code = true, Gap = gap && blocks.Count > 0 };
                    code.Runs.Add(new MdRun(line.Replace("\t", "    "), RunStyle.Code));
                    blocks.Add(code);
                    gap = false;
                    continue;
                }
                if (trimmed.Length == 0) { gap = true; piped = headed = false; continue; }
                // "-", "##" or "1." alone could still become anything: hold it for one more token.
                if (open && PendingRe.IsMatch(line)) continue;
                // So could the first half of a separator row.
                if (open && (piped || trimmed[0] == '|') && Dashes(trimmed)) continue;
                if (IsSeparator(trimmed) && (!piped || !headed || trimmed.Contains("--"))) { headed = piped; continue; }

                bool wasPiped = piped;
                piped = false;

                MdBlock b = new MdBlock { Gap = gap && blocks.Count > 0 };
                gap = false;
                Match m;
                string head;
                if (RuleRe.IsMatch(line)) b.Rule = true;
                else if ((head = Heading(line)) != null)
                {
                    b.Gap = blocks.Count > 0;
                    Inline(b.Runs, head, RunStyle.Bold | RunStyle.Head, open);
                }
                else if ((m = ItemRe.Match(line)).Success)
                {
                    string mark = m.Groups[2].Value;
                    b.Marker = char.IsDigit(mark[0]) ? mark : "\u2022";
                    b.Indent = 1 + Math.Min(3, m.Groups[1].Value.Replace("\t", "  ").Length / 2);
                    Inline(b.Runs, m.Groups[3].Value, RunStyle.Normal, open);
                }
                else if (line.TrimStart().StartsWith(">"))
                {
                    b.Indent = 1;
                    Inline(b.Runs, line.TrimStart().TrimStart('>', ' '), RunStyle.Italic, open);
                }
                else if (trimmed[0] == '|' || (wasPiped && headed && trimmed.IndexOf('|') >= 0) || HeadsTable(trimmed, i + 1 < lines.Length ? lines[i + 1] : ""))
                {
                    piped = true;
                    if (!wasPiped) headed = false;
                    bool header = !wasPiped && i + 1 < lines.Length && IsSeparator(lines[i + 1]);
                    string[] cells = SplitTableCells(line);
                    b.Table = true;
                    b.TableHeader = header;
                    b.Cells = new List<List<MdRun>>();
                    for (int c = 0; c < cells.Length; c++)
                    {
                        if (c > 0) b.Runs.Add(new MdRun("  /  ", RunStyle.Soft));
                        List<MdRun> cellRuns = new List<MdRun>();
                        Inline(cellRuns, cells[c], header ? RunStyle.Bold : RunStyle.Normal, open);
                        b.Cells.Add(cellRuns);
                        for (int r = 0; r < cellRuns.Count; r++) b.Runs.Add(cellRuns[r]);
                    }
                }
                else Inline(b.Runs, trimmed, RunStyle.Normal, open);
                if (!piped) headed = false;
                blocks.Add(b);
            }
            AlignTables(blocks);
            return blocks;
        }

        /* "## C#" keeps its last character: closing hashes need a space before them. */
        static string Heading(string line)
        {
            int i = 0, level = 0;
            while (i < line.Length && line[i] == ' ') i++;
            if (i > 3) return null;
            while (i < line.Length && line[i] == '#') { i++; level++; }
            if (level < 1 || level > 6 || i >= line.Length || !char.IsWhiteSpace(line[i])) return null;
            string s = line.Substring(i).Trim(), cut = s.TrimEnd('#');
            return cut.Length == 0 || char.IsWhiteSpace(cut[cut.Length - 1]) ? cut.TrimEnd() : s;
        }

        static bool Dashes(string s)
        {
            foreach (char c in s) if (c != '|' && c != '-' && c != ':' && !char.IsWhiteSpace(c)) return false;
            return true;
        }

        static bool IsSeparator(string s) { return s.IndexOf('-') >= 0 && s.IndexOf('|') >= 0 && Dashes(s); }

        /* A table may leave out its outer pipes; then only the separator below gives it away. */
        static bool HeadsTable(string line, string next)
        {
            return line.IndexOf('|') >= 0 && IsSeparator(next) && SplitTableCells(line).Length == SplitTableCells(next).Length;
        }

        const int PadCols = 64; // wider rows are never drawn as a grid, so they need no padding

        static void AlignTables(List<MdBlock> blocks)
        {
            int t = 0;
            while (t < blocks.Count)
            {
                if (!blocks[t].Table) { t++; continue; }
                int end = t, maxCols = 0;
                while (end < blocks.Count && blocks[end].Table && (end == t || !blocks[end].Gap))
                {
                    int n = blocks[end].Cells == null ? 0 : blocks[end].Cells.Count;
                    if (n > maxCols) maxCols = n;
                    end++;
                }
                for (int k = t; k < end; k++)
                {
                    MdBlock tb = blocks[k];
                    tb.TableCols = maxCols;
                    if (tb.Cells == null) tb.Cells = new List<List<MdRun>>();
                    while (maxCols <= PadCols && tb.Cells.Count < maxCols) tb.Cells.Add(new List<MdRun>());
                }
                t = end;
            }
        }

        /* Only http, https and mailto survive, and only when the text cannot mislead about its target:
           no user@host, no backslashes in the host, no invisible characters. The rest is plain text. */
        public static string SafeUrl(string raw)
        {
            if (raw == null) return "";
            string s = raw.Trim();
            if (s.Length == 0) return "";
            foreach (char c in s) if (char.IsControl(c) || char.IsWhiteSpace(c) || Invisible(c) || c == '\u200C' || c == '\u200D') return "";
            Uri uri;
            if (!Uri.TryCreate(s, UriKind.Absolute, out uri)) return "";
            string scheme = (uri.Scheme ?? "").ToLowerInvariant();
            if (scheme == "http" || scheme == "https")
            {
                int from = scheme.Length + 3;
                if (s.Length <= from || s.Substring(scheme.Length, 3) != "://") return "";
                int end = s.IndexOfAny(new char[] { '/', '?', '#' }, from);
                string authority = end < 0 ? s.Substring(from) : s.Substring(from, end - from);
                if (authority.IndexOfAny(new char[] { '@', '\\', '"' }) >= 0 || uri.UserInfo.Length > 0 || Ascii(uri.Host).Length == 0) return "";
            }
            else if (scheme == "mailto")
            {
                string to = Address(s);
                if (to.IndexOf('@') < 1 || to.IndexOfAny(new char[] { '"', '\\', '%', '<', '>', '|' }) >= 0) return "";
                int query = s.IndexOf('?');
                if (query >= 0)
                    foreach (string part in s.Substring(query + 1).Split('&', ';', '?'))
                        if (Uri.UnescapeDataString(part).TrimStart().StartsWith("attach", StringComparison.OrdinalIgnoreCase)) return ""; // some mail programs attach local files
            }
            else return "";
            return s.Replace("\"", "%22").Replace("\\", "%5C"); // the address ends up on a command line
        }

        /* Where a safe link really goes: the host in plain letters, or the mail address. */
        public static string Destination(string url)
        {
            Uri uri;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out uri)) return "";
            return url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? Address(url) : Ascii(uri.Host);
        }

        static string Address(string mailto)
        {
            int query = mailto.IndexOf('?');
            return query < 0 ? mailto.Substring(7) : mailto.Substring(7, query - 7);
        }

        /* Lookalike letters from other alphabets become visible as "xn--". */
        static string Ascii(string host)
        {
            bool plain = true;
            foreach (char c in host) if (c > 126) plain = false;
            if (plain) return host.ToLowerInvariant();
            try { return new IdnMapping().GetAscii(host).ToLowerInvariant(); }
            catch (ArgumentException) { return ""; }
        }

        /* Formatting characters that hide or reorder text. The two joiners are kept: emoji and some scripts need them. */
        static bool Invisible(char c)
        {
            return c != '\u200C' && c != '\u200D' && char.GetUnicodeCategory(c) == UnicodeCategory.Format;
        }

        static string Visible(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            foreach (char c in s) if (!Invisible(c)) sb.Append(c);
            return sb.ToString();
        }

        /* The real destination, when the label names a different one or the host uses foreign letters. */
        static string Mismatch(string label, string url)
        {
            string real = Destination(url);
            if (real.Length == 0) return "";
            string host = real.Substring(real.LastIndexOf('@') + 1).ToLowerInvariant();
            if (host.Contains("xn--")) return real;
            string s = label.Replace("\u200C", "").Replace("\u200D", "").Replace('\u3002', '.');
            try { s = s.Normalize(NormalizationForm.FormKC); } catch (ArgumentException) { }
            foreach (string chunk in s.Split(null as char[], StringSplitOptions.RemoveEmptyEntries))
            {
                bool address = chunk.Contains("://");
                for (int i = address ? chunk.IndexOf("://") + 3 : 0; i < chunk.Length; i++)
                {
                    int from = i;
                    while (i < chunk.Length && (char.IsLetterOrDigit(chunk[i]) || ".-_@".IndexOf(chunk[i]) >= 0)) i++;
                    string word = chunk.Substring(from, i - from).Trim('.', '-', '_');
                    int sign = word.LastIndexOf('@');
                    string named = word.Substring(sign + 1);
                    if (!LooksLikeHost(named, address || sign >= 0)) continue;
                    if (sign > 0 && real.IndexOf('@') >= 0 && !string.Equals(word, real, StringComparison.OrdinalIgnoreCase)) return real;
                    named = Ascii(named);
                    if (named.StartsWith("www.")) named = named.Substring(4);
                    if (named.Length == 0 || (host != named && !host.EndsWith("." + named))) return real;
                    break; // the rest of this word is a path on the right site
                }
            }
            return "";
        }

        const string Sites = " com net org io co id ai dev app info biz gov edu ";
        const string Files = " cs js ts jsx tsx mjs vue css html htm xml json yml yaml toml ini cfg conf md txt log csv pdf doc docx xls xlsx ppt pptx png jpg jpeg gif svg py rb rs go java kt c h cpp hpp php sql sh bat ps exe dll lock ";

        static bool LooksLikeHost(string s, bool certain)
        {
            int dot = s.LastIndexOf('.');
            if (dot < 1 || dot > s.Length - 3 || s.IndexOf('_') >= 0) return false;
            string end = s.Substring(dot + 1), key = " " + end.ToLowerInvariant() + " ";
            foreach (char c in end) if (!char.IsLetter(c)) return certain;
            if (certain || Sites.Contains(key)) return true;
            if (end != end.ToLowerInvariant() && s != s.ToUpperInvariant()) return false; // Console.WriteLine
            return s.IndexOf('.') != dot || !Files.Contains(key);                          // Program.cs
        }

        public static string[] SplitTableCells(string line)
        {
            if (line == null) return new string[0];
            string s = line.Trim();
            if (s.StartsWith("|")) s = s.Substring(1);
            if (s.EndsWith("|") && !s.EndsWith("\\|")) s = s.Substring(0, s.Length - 1);
            List<string> cells = new List<string>();
            StringBuilder cur = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length && s[i + 1] == '|') { cur.Append('|'); i++; continue; }
                if (c == '|') { cells.Add(cur.ToString().Trim()); cur.Length = 0; continue; }
                cur.Append(c);
            }
            cells.Add(cur.ToString().Trim());
            return cells.ToArray();
        }

        /* For each "[" the position of its "]", found in one pass so that no input can make this slow. */
        static int[] Brackets(string s)
        {
            int[] close = new int[s.Length];
            Stack<int> open = new Stack<int>();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\') i++;
                else if (s[i] == '`') { int end = s.IndexOf('`', i + 1); if (end < 0) break; i = end; }
                else if (s[i] == '[') open.Push(i);
                else if (s[i] == ']' && open.Count > 0) close[open.Pop()] = i;
            }
            return close;
        }

        const int Reach = 2000; // how far a closing > or quote is looked for, so many unclosed ones stay fast

        /* [label](target "title"), also with <target>. An unfinished one is its label without a target. */
        static bool Link(string s, int at, int[] close, bool open, out string label, out string url, out int end)
        {
            label = ""; url = ""; end = s.Length;
            int p = close[at];
            if (p <= at + 1 || p + 1 >= s.Length || s[p + 1] != '(') return false;
            label = s.Substring(at + 1, p - at - 1);
            p = Skip(s, p + 2);
            StringBuilder target = new StringBuilder();
            if (p < s.Length && s[p] == '<')
            {
                int q = s.IndexOf('>', p, Math.Min(Reach, s.Length - p));
                if (q < 0) return open;
                target.Append(s, p + 1, q - p - 1);
                p = q + 1;
            }
            else
            {
                int depth = 0;
                for (; p < s.Length && !char.IsWhiteSpace(s[p]); p++)
                {
                    if (s[p] == '\\' && p + 1 < s.Length && (char.IsPunctuation(s[p + 1]) || char.IsSymbol(s[p + 1]))) p++;
                    else if (s[p] == '(') depth++;
                    else if (s[p] == ')' && --depth < 0) break;
                    target.Append(s[p]);
                }
                if (p >= s.Length) return true;
                if (depth > 0) return false;
            }
            int gap = p;
            p = Skip(s, p);
            if (p < s.Length && p > gap && (s[p] == '"' || s[p] == '\'' || s[p] == '('))
            {
                int q = s.IndexOf(s[p] == '(' ? ')' : s[p], p + 1, Math.Min(Reach, s.Length - p - 1));
                if (q < 0) return open;
                p = Skip(s, q + 1);
            }
            if (p >= s.Length) return open;
            if (s[p] != ')') return false;
            url = SafeUrl(target.ToString());
            end = p + 1;
            return true;
        }

        static int Skip(string s, int p) { while (p < s.Length && char.IsWhiteSpace(s[p])) p++; return p; }

        static void Inline(List<MdRun> runs, string s, RunStyle baseStyle, bool open) { Inline(runs, s, baseStyle, open, false); }

        static void Inline(List<MdRun> runs, string s, RunStyle baseStyle, bool open, bool inLabel)
        {
            int[] close = s.IndexOf('[') >= 0 ? Brackets(s) : null;
            StringBuilder buf = new StringBuilder();
            bool bold = false, italic = false;
            int i = 0;
            Action flush = delegate
            {
                if (buf.Length == 0) return;
                runs.Add(new MdRun(buf.ToString(), baseStyle | (bold ? RunStyle.Bold : 0) | (italic ? RunStyle.Italic : 0)));
                buf.Length = 0;
            };
            while (i < s.Length)
            {
                char c = s[i];
                char prev = i > 0 ? s[i - 1] : ' ';
                char next = i + 1 < s.Length ? s[i + 1] : '\0';
                if (c == '\\' && next != '\0' && "\\`*_[]()#+-.!|>".IndexOf(next) >= 0) { buf.Append(next); i += 2; continue; }
                if (c == '`')
                {
                    flush();
                    int end = s.IndexOf('`', i + 1);
                    string code = end < 0 ? s.Substring(i + 1) : s.Substring(i + 1, end - i - 1);
                    if (code.Length > 0) runs.Add(new MdRun(code, (baseStyle & RunStyle.Head) | RunStyle.Code));
                    i = end < 0 ? s.Length : end + 1;
                    continue;
                }
                if (c == '*' && next == '*')
                {
                    char after = i + 2 < s.Length ? s[i + 2] : '\0';
                    if (bold || after != ' ') { flush(); bold = !bold; i += 2; continue; }
                }
                else if (c == '*')
                {
                    bool closes = italic && prev != ' ';
                    bool opens = !italic && next != ' ' && !char.IsLetterOrDigit(prev);
                    // A lone trailing "*" is half of a closing "**".
                    if (closes || opens || (bold && next == '\0')) { flush(); if (closes || opens) italic = !italic; i++; continue; }
                }
                int bang = c == '!' && next == '[' ? 1 : 0; // an image is shown as a link to it
                if (c == '[' || bang == 1)
                {
                    string label, url;
                    int end;
                    if (Link(s, i + bang, close, open, out label, out url, out end))
                    {
                        i = end;
                        if (inLabel) { buf.Append(label); continue; } // no links inside links, so no recursion either
                        flush();
                        RunStyle style = baseStyle | (bold ? RunStyle.Bold : 0) | (italic ? RunStyle.Italic : 0);
                        int first = runs.Count;
                        Inline(runs, Visible(label), style, open, true);
                        StringBuilder shown = new StringBuilder();
                        for (int r = first; r < runs.Count; r++) { runs[r].Url = url; shown.Append(runs[r].Text); }
                        string real = Mismatch(shown.ToString(), url);
                        if (real.Length > 0) runs.Add(new MdRun(" (" + real + ")", style | RunStyle.Soft));
                        continue;
                    }
                }
                buf.Append(c);
                i++;
            }
            flush();
        }

        public static string Plain(string source, bool streaming)
        {
            StringBuilder sb = new StringBuilder();
            foreach (MdBlock b in Parse(source, streaming))
            {
                if (sb.Length > 0) sb.Append('\n');
                if (b.Marker.Length > 0) sb.Append(b.Marker).Append(' ');
                foreach (MdRun r in b.Runs) sb.Append(r.Text);
            }
            return sb.ToString();
        }
    }
}
