using System;
using System.Collections.Generic;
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
        public MdRun(string text, RunStyle style) { Text = text; Style = style; }
    }

    public class MdBlock
    {
        public List<MdRun> Runs = new List<MdRun>();
        public string Marker = "";   // bullet or number, drawn in the indent
        public int Indent;           // nesting level; 1 = first list level
        public bool Code, Rule, Gap; // Gap = breathing room before this block
    }

    /* Markdown for text that is still arriving. Unclosed syntax is rendered as if it
       were already closed, so markers never flash on screen and nothing waits for the end. */
    public static class Markdown
    {
        static readonly Regex HeadRe = new Regex(@"^\s{0,3}#{1,6}\s+(.*?)\s*#*$");
        static readonly Regex ItemRe = new Regex(@"^(\s*)([-*+]|\d{1,3}[.)])\s+(.*)$");
        static readonly Regex RuleRe = new Regex(@"^\s*([-*_])(\s*\1){2,}\s*$");
        static readonly Regex TableSepRe = new Regex(@"^\s*\|?[\s:|-]*-[\s:|-]*\|[\s:|-]*$");
        static readonly Regex PendingRe = new Regex(@"^\s*(#{1,6}|[-*+]|\d{1,3}[.)]?|`{1,2})\s*$");
        static readonly Regex LinkRe = new Regex(@"\G\[([^\]]+)\]\(([^)\s]*)(\)|$)");

        public static List<MdBlock> Parse(string source, bool streaming)
        {
            List<MdBlock> blocks = new List<MdBlock>();
            string[] lines = (source ?? "").Replace("\r\n", "\n").Split('\n');
            bool inCode = false, gap = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                bool last = i == lines.Length - 1;
                if (line.TrimStart().StartsWith("```")) { inCode = !inCode; gap = true; continue; }
                if (inCode)
                {
                    if (last && line.Length == 0) continue;
                    // A closing fence arrives one backtick at a time.
                    if (last && streaming && Regex.IsMatch(line, @"^\s*`{1,2}$")) continue;
                    MdBlock code = new MdBlock { Code = true, Gap = gap && blocks.Count > 0 };
                    code.Runs.Add(new MdRun(line.Replace("\t", "    "), RunStyle.Code));
                    blocks.Add(code);
                    gap = false;
                    continue;
                }
                if (line.Trim().Length == 0) { gap = true; continue; }
                // "-", "##" or "1." alone could still become anything: hold it for one more token.
                if (last && streaming && PendingRe.IsMatch(line)) continue;

                MdBlock b = new MdBlock { Gap = gap && blocks.Count > 0 };
                gap = false;
                Match m;
                if (RuleRe.IsMatch(line)) b.Rule = true;
                else if ((m = HeadRe.Match(line)).Success)
                {
                    b.Gap = blocks.Count > 0;
                    Inline(b.Runs, m.Groups[1].Value, RunStyle.Bold | RunStyle.Head);
                }
                else if ((m = ItemRe.Match(line)).Success)
                {
                    string mark = m.Groups[2].Value;
                    b.Marker = char.IsDigit(mark[0]) ? mark : "\u2022";
                    b.Indent = 1 + Math.Min(3, m.Groups[1].Value.Replace("\t", "  ").Length / 2);
                    Inline(b.Runs, m.Groups[3].Value, RunStyle.Normal);
                }
                else if (line.TrimStart().StartsWith(">"))
                {
                    b.Indent = 1;
                    Inline(b.Runs, line.TrimStart().TrimStart('>', ' '), RunStyle.Italic);
                }
                else if (TableSepRe.IsMatch(line)) continue;
                else if (line.TrimStart().StartsWith("|"))
                {
                    bool header = i + 1 < lines.Length && TableSepRe.IsMatch(lines[i + 1]);
                    string[] cells = line.Trim().Trim('|').Split('|');
                    for (int c = 0; c < cells.Length; c++)
                    {
                        if (c > 0) b.Runs.Add(new MdRun("  /  ", RunStyle.Soft));
                        Inline(b.Runs, cells[c].Trim(), header ? RunStyle.Bold : RunStyle.Normal);
                    }
                }
                else Inline(b.Runs, line.Trim(), RunStyle.Normal);
                blocks.Add(b);
            }
            return blocks;
        }

        static void Inline(List<MdRun> runs, string s, RunStyle baseStyle)
        {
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
                if (c == '[')
                {
                    Match m = LinkRe.Match(s, i);
                    if (m.Success) { buf.Append(m.Groups[1].Value); i += m.Length; continue; }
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
