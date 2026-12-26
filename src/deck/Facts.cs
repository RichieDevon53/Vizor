using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Vizor.Deck
{
    // What a turn really did, read from its tool results and never from what the agent says about itself.
    class Facts
    {
        public class Run { public string Key = "", Say = ""; public bool Ok, Bad; public List<string> Fails = new List<string>(); }   // neither: the output does not tell
        public readonly List<string> Files = new List<string>(); public readonly List<Run> Tests = new List<Run>();
        public readonly Trace Trace = new Trace(); public bool Partial;      // the turn was already running when it was first seen
        public void Clear() { Trace.Clear(); Files.Clear(); Tests.Clear(); Partial = false; }

        static string Bare(string tool) { int i = tool.LastIndexOf("__"); return i < 0 ? tool : tool.Substring(i + 2); }

        public void Note(object p)
        {
            string tool = Bare(J.Str(p, "name")); object args = J.Get(p, "args"), result = J.Get(p, "result");
            string text = result as string; if (text != null && text.StartsWith("{")) try { result = J.Obj(text); } catch { }
            if (tool == "patch" || tool == "write_file")
            {
                if (J.Yes(p, "is_error") || J.Str(result, "error") != "") return;
                List<string> l = J.List(J.Get(result, "files_modified")).Select(x => Convert.ToString(x)).ToList(); if (l.Count == 0) l.Add(J.Str(args, "path"));
                foreach (string f in l) { string n = Folders.Clean(f); if (n != "" && !Files.Contains(n, StringComparer.OrdinalIgnoreCase)) Files.Add(n); Trace.Changed(n, tool, p, l.Count == 1); }
                return;
            }
            if (tool != "terminal") return;
            string cmd = J.Str(args, "command"), key = Runner(cmd); if (key == "") return;
            Run r = J.Get(result, "exit_code") == null ? new Run { Say = "tests ran, result unclear" } : Read(Trace.Short(J.Str(result, "output")), (int)J.Num(result, "exit_code"), Plain(cmd));
            r.Key = key; if (r.Bad) r.Fails = Trace.Failed(J.Str(result, "output")); Trace.Ran(key, r.Bad); Tests.RemoveAll(x => x.Key == key); Tests.Add(r);   // a rerun replaces the run before it
        }

        static readonly Regex Cut = new Regex(@"&&|\|\||[;|\n]");
        static readonly Regex Test = new Regex(@"^(?:(?:do|then|else|time|env)\s+)*(?:\w+=\S*\s+)*(?:timeout\s+\S+\s+)?(?:(?:npx|bunx|uvx|uv\s+run|poetry\s+run|pnpm\s+exec|yarn\s+exec)\s+(?:--?\S+\s+)*)?(?:""?\S*?python[\d.]*(?:\.exe)?""?\s+(?:-\w+\s+)*?-m\s+)?"
            + @"(?:pytest|py\.test|unittest|vitest|jest|mocha|ava|rspec|phpunit|ctest|(?:npm|pnpm|yarn|bun)\s+(?:--?\S+\s+)*(?:run\s+)?test\S*|playwright\s+test|(?:go|cargo|dotnet|deno|mvn|make)\s+test|\S*gradlew?\S*\s+test|node\s+(?:\S+\s+)*?--test|\S+\s+--selftest)(?=\s|$)", RegexOptions.IgnoreCase);
        // The part of a command line that runs tests, "" when none does. `grep pytest` is not a test run.
        public static string Runner(string cmd) { return Cut.Split(cmd).Select(x => x.Trim().TrimStart('(', '{', ' ')).FirstOrDefault(x => Test.IsMatch(x)) ?? ""; }
        // Only when the test run is the last thing that happened does the exit code belong to it.
        static bool Plain(string cmd)
        {
            string last = Cut.Split(cmd).Select(x => x.Trim()).LastOrDefault(x => x != "") ?? "";
            return Test.IsMatch(last) && !Regex.IsMatch(cmd, @"(?<!\|)\|(?!\|)");
        }

        static int Sum(string text, string pattern)
        {
            MatchCollection m = Regex.Matches(text, pattern, RegexOptions.IgnoreCase | RegexOptions.Multiline); if (m.Count == 0) return -1;
            int n = 0; foreach (Match x in m) { int v; if (int.TryParse(x.Groups[1].Value, out v)) n += v; } return n;
        }
        public static Run Read(string output, int exit, bool plain)
        {
            string t = Regex.Replace(output, @"\x1b\[[0-9;]*m", "");
            t = Regex.Replace(t, @"^\s*(?:Test Files|Test Suites|Snapshots)\b.*$", "", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            int ok = Sum(t, @"\b(\d+) pass(?:ed|ing)\b"), bad = Sum(t, @"\b(\d+) fail(?:ed|ing|ures?)\b");
            if (ok < 0) ok = Sum(t, @"^\S?\W*pass(?:ed)?:? +(\d+)\b"); if (bad < 0) bad = Sum(t, @"^\S?\W*fail(?:ed)?:? +(\d+)\b");
            if (ok < 0) ok = Sum(t, @"\bPassed: +(\d+)"); if (bad < 0) bad = Sum(t, @"\bFailed: +(\d+)");
            int errors = Sum(t, @"\b(\d+) errors?\b(?= in |, )"); if (errors > 0) bad = Math.Max(0, bad) + errors;
            int ran = Sum(t, @"^Ran (\d+) tests?\b");
            if (ran >= 0 && bad < 0) { int f = Sum(t, @"\b(?:failures|errors)=(\d+)"); if (f > 0) { bad = f; ok = ran - f; } else if (Regex.IsMatch(t, @"^OK\b", RegexOptions.Multiline)) ok = ran; }
            if (bad > 0) return new Run { Bad = true, Say = bad + " failed" + (ok > 0 ? ", " + ok + " passed" : "") };
            if (plain && exit != 0) return new Run { Bad = true, Say = "tests failed" };
            if (ok > 0) return new Run { Ok = true, Say = ok + " passed" };
            if (plain) return ran == 0 || ok == 0 ? new Run { Say = "no tests were found" } : new Run { Ok = true, Say = "tests passed" };
            return new Run { Say = "tests ran, result unclear" };
        }

        // Lines for the card. Tone: "a" fine, "!" needs a look, "3" plain.
        public List<string[]> Say(List<Step> steps)
        {
            List<string[]> l = new List<string[]>(); string from = Partial ? " since Vizor saw it" : "";
            if (Files.Count == 0 && Tests.Count == 0) l.Add(new[] { "3", "No file edits seen, no tests run" + from });
            else
            {
                l.Add(Files.Count == 0 ? new[] { "3", "No file edits seen" + from } : new[] { "a", Files.Count + (Files.Count == 1 ? " file" : " files") + " edited" + from + ": " + string.Join(", ", Files.AsEnumerable().Reverse().Take(3).Select(f => f.Substring(f.LastIndexOf('\\') + 1)).ToArray()) + (Files.Count > 3 ? " +" + (Files.Count - 3) : "") });
                Run last = Tests.LastOrDefault(); int other = Tests.Take(Math.Max(0, Tests.Count - 1)).Count(x => x.Bad);
                if (last == null) l.Add(new[] { Files.Count > 0 ? "!" : "3", "No tests run" + from });
                else l.Add(new[] { last.Bad || other > 0 ? "!" : last.Ok ? "a" : "3", "Tests: " + last.Say + (other > 0 ? "; " + other + " other " + (other == 1 ? "run" : "runs") + " failed" : "") });
            }
            List<Step> rest = steps.Where(s => !s.Done).ToList();
            if (rest.Count > 0) l.Add(new[] { "!", rest.Count + (rest.Count == 1 ? " step" : " steps") + " left: " + rest[0].Text });
            return l;
        }
    }

    static class Folders
    {
        public static string Clean(string p)
        {
            p = (p ?? "").Trim().Replace('/', '\\'); if (Regex.IsMatch(p, @"^\\[a-zA-Z](\\|$)")) p = p.Substring(1, 1) + ":" + p.Substring(2);
            p = p.TrimEnd('\\'); if (p.Length > 1 && p[1] == ':') p = char.ToUpperInvariant(p[0]) + p.Substring(1);
            return p.EndsWith(":") ? p + "\\" : p;
        }
        public static string Short(string p) { p = Clean(p); return p == "" ? "unknown" : p.EndsWith("\\") ? p : p.Substring(p.LastIndexOf('\\') + 1); }
        // The end of a path says more than its start.
        public static string Tail(string p, System.Drawing.Font f, float w)
        {
            p = Clean(p); if (p == "") return "unknown"; if (He.Width(p, f) <= w) return p;
            int i = 1; while (i < p.Length - 1 && He.Width("..." + p.Substring(i), f) > w) i++; return "..." + p.Substring(i);
        }
        // Folders many sessions start in without working there.
        public static bool Common(string p)
        {
            p = Clean(p); if (p == "" || p.EndsWith("\\")) return true;
            string home = Clean(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), temp = Clean(Path.GetTempPath()), win = Clean(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            return Same(p, home) || Same(p, Path.GetDirectoryName(home)) || Same(p, home + "\\Desktop") || Same(p, home + "\\Documents") || Same(p, home + "\\Downloads")
                || (p + "\\").StartsWith(temp + "\\", StringComparison.OrdinalIgnoreCase) || (p + "\\").StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase) || (p + "\\").StartsWith(Clean(Gateway.Home()) + "\\cache\\", StringComparison.OrdinalIgnoreCase);
        }
        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        // Files that both sessions changed in the turn they are in now. Only what a tool reported, so an empty list does not prove that they stay apart.
        public static List<string> Both(Sess a, Sess b) { HashSet<string> l = new HashSet<string>(b.Did.Files.Select(f => Full(b, f)), StringComparer.OrdinalIgnoreCase); return a.Did.Files.Select(f => Full(a, f)).Where(l.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
        static string Full(Sess s, string f) { f = Clean(f); return f.Contains(":") || f.StartsWith("\\\\") || s.Cwd == "" ? f : Clean(s.Cwd + "\\" + f); }
        // What the clash is about, in a few words.
        public static string Shared(Sess a, Sess b) { List<string> l = Both(a, b); return l.Count == 0 ? "" : "both changed " + Short(l[0]) + (l.Count > 1 ? " and " + (l.Count - 1) + " more" : ""); }
        public static bool Clash(Sess a, Sess b)
        {
            if (a == b || !a.Active || !b.Active) return false;
            string x = Clean(a.Repo == "" ? a.Cwd : a.Repo), y = Clean(b.Repo == "" ? b.Cwd : b.Repo); return Same(x, y) && !Common(x);
        }
    }
}
