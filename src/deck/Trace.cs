using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Vizor.Deck
{
    // One change of one file. Lines start with '+', '-', ' ' or '@' (a place in the file).
    class Edit
    {
        public DateTime At = DateTime.Now; public string Tool = ""; public readonly List<string> Lines = new List<string>(); public int Added, Removed;   // of the whole change, also when Lines is cut
        public bool Cut, Secret, Unknown, Short;                          // Cut: more lines than are kept. Secret: a file with keys, its text is never kept. Unknown: Hermes did not say what changed
    }
    // One thing that happened in the turn, in order. Kind: c a tool call, f a file changed, t a test run ended.
    class Beat { public DateTime At = DateTime.Now; public char Kind; public string Key = "", Stop = ""; public bool Bad; public int No; }   // Key: path or test run, "" when the call names none. Stop: the kind of tool

    // What the city in ORBIT shows inside its buildings. Lives in memory for the turn: never written to disk, never in the log or the diary.
    class Trace
    {
        public const int MaxLines = 400, MaxEdits = 40, MaxAll = 20000, MaxBeats = 4000;
        public readonly Dictionary<string, List<Edit>> Edits = new Dictionary<string, List<Edit>>(StringComparer.OrdinalIgnoreCase); public readonly Dictionary<string, int> Count = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   // Count goes on when old edits are dropped
        public readonly List<Beat> Beats = new List<Beat>(); public int Calls; int kept, no;
        public void Clear() { Edits.Clear(); Count.Clear(); Beats.Clear(); Calls = kept = no = 0; }

        static readonly Regex Private = new Regex(@"(^|\\)(\.env[^\\]*|[^\\]*\.(pem|key|pfx|p12|kdbx|keystore)|id_(rsa|dsa|ecdsa|ed25519)[^\\]*|\.netrc|\.npmrc|\.pypirc|\.git-credentials|auth\.json|[^\\]*(secret|credential|passw)[^\\]*|[^\\]*\.(env|tfvars|ppk|jks|htpasswd)|[^\\]*\.(pem|key)\.[^\\]*|(access_?|api_?|auth_?)?(keys?|tokens?)\.(json|txt|ya?ml)|service-?account[^\\]*\.json|kubeconfig)$|(^|\\)(\.ssh|\.aws|\.gnupg|\.kube|\.docker|secrets?)\\", RegexOptions.IgnoreCase);
        public static bool Secret(string path) { return Private.IsMatch(Folders.Clean(path)); }
        void Add(Beat b) { b.No = ++no; Beats.Add(b); if (Beats.Count > MaxBeats) Beats.RemoveRange(0, MaxBeats / 8); }

        static string PathOf(object args) { foreach (string k in new[] { "path", "file_path", "file" }) { string s = J.Str(args, k); if (s != "") return Folders.Clean(s); } return ""; }
        public void Call(string stop, object p) { Calls++; Add(new Beat { Kind = 'c', Key = PathOf(J.Get(p, "args")), Stop = stop }); }
        public void Ran(string key, bool bad) { Add(new Beat { Kind = 't', Key = key, Stop = "terminal", Bad = bad }); }
        public void Changed(string path, string tool, object p, bool only)
        {
            path = Folders.Clean(path); if (path == "") return; Edit e = Secret(path) || Clean(only ? J.Str(p, "inline_diff") : Part(J.Str(p, "inline_diff"), path)).Any(x => Head(x) && Sides(x).Any(Secret)) ? new Edit { Secret = true } : Read(only ? J.Str(p, "inline_diff") : Part(J.Str(p, "inline_diff"), path), J.Get(p, "args"), only); e.Tool = tool;
            List<Edit> l; if (!Edits.TryGetValue(path, out l)) Edits[path] = l = new List<Edit>(); int n; Count.TryGetValue(path, out n); Count[path] = n + 1; l.Add(e); kept += e.Lines.Count; if (l.Count > MaxEdits) Drop(l);
            while (kept > MaxAll) { List<Edit> old = Edits.Values.Where(x => x.Any(q => q.Lines.Count > 0)).OrderBy(x => x.First(q => q.Lines.Count > 0).At).FirstOrDefault(); if (old == null) break; Edit first = old.First(q => q.Lines.Count > 0); kept -= first.Lines.Count; first.Lines.Clear(); first.Cut = true; }
            Add(new Beat { Kind = 'f', Key = path, Stop = "edit" });
        }
        void Drop(List<Edit> l) { kept -= l[0].Lines.Count; l.RemoveAt(0); }

        // A change over several files: only the part of this one.
        public static string Part(string diff, string path)
        {
            List<string> all = new List<string>(); bool on = false;
            foreach (string raw in Clean(diff)) { if (Head(raw)) on = Sides(raw).Any(x => ("\\" + path).EndsWith("\\" + x, StringComparison.OrdinalIgnoreCase)) || raw.StartsWith("+++") && on; if (on) all.Add(raw); } return string.Join("\n", all.ToArray());
        }
        // The names in a heading, without the a/ and b/ in front.
        static IEnumerable<string> Sides(string l) { return Regex.Replace(l, @"^(---|\+\+\+|diff --git) ", "").Split('\u2192').Select(x => Regex.Replace(x.Trim(), @"^[ab][/\\]", "")).Select(x => Folders.Clean(x).TrimStart('.', '\\') == "" ? x : Folders.Clean(x)).Where(x => x != ""); }
        public static string Short(string s) { return string.Join("\n", Clean(s).Select(x => x.TrimEnd()).Where(x => x != "").Select(x => x.Length > 400 ? x.Substring(0, 400) : x).ToArray()); }
        static bool Head(string l) { return l.StartsWith("--- ") || l.StartsWith("+++ ") || l.StartsWith("diff ") || !l.StartsWith("+") && !l.StartsWith("-") && !l.StartsWith(" ") && !l.StartsWith("@") && l.Contains(" \u2192 "); }
        static IEnumerable<string> Clean(string s) { return Regex.Replace(s ?? "", @"\x1b\[[0-9;]*[A-Za-z]", "").Replace("\r", "").Split('\n'); }
        public static Edit Read(string diff, object args, bool only)
        {
            Edit e = new Edit(); foreach (string l in Clean(diff)) { if (Head(l) || l == "" || l.StartsWith("index ") || l.StartsWith("\\")) continue; if (l[0] == '+') Put(e, '+', l.Substring(1)); else if (l[0] == '-') Put(e, '-', l.Substring(1)); else if (l[0] == '@') Put(e, '@', l); else if (l[0] == ' ') Put(e, ' ', l.Substring(1)); else if (l[0] == '\u2026') e.Cut = e.Short = true; }
            // No diff came along: the arguments of a plain replacement say the same.
            if (e.Added + e.Removed == 0 && only && J.Str(args, "old_string") + J.Str(args, "new_string") != "") { e.Lines.Clear(); foreach (string l in Clean(J.Str(args, "old_string"))) Put(e, '-', l); foreach (string l in Clean(J.Str(args, "new_string"))) Put(e, '+', l); }
            e.Unknown = e.Added + e.Removed == 0; return e;
        }
        static void Put(Edit e, char kind, string text)
        {
            if (kind == '+') e.Added++; else if (kind == '-') e.Removed++; if (e.Lines.Count >= MaxLines) { e.Cut = true; return; } text = text.Replace("\t", "    "); e.Lines.Add(kind + (text.Length > 300 ? text.Substring(0, 300) : text));
        }

        // Names of the tests that failed, as far as the output says them.
        static readonly Regex[] Names = new[] { @"^FAILED\s+(\S+?::[^\r\n]+?)(?:\s+-\s.*)?$", @"^(?:FAIL|ERROR):\s+(\w[\w.]*)\s*\(", @"^\s*--- FAIL:\s+(\S+)", @"^test\s+(\S+)\s+\.\.\.\s+FAILED", @"^\s*[\u2715\u00D7\u2717]\s+(.+?)(?:\s+\(?\d+\s*ms\)?)?$", @"^\s*\u25CF\s+(?!Console$|Validation Warning|Deprecation Warning)(.+\S)\s*$", @"^FAIL\s+([^:\s].*\S)\s*$", @"^not ok \d+\s*-?\s*(.+\S)\s*$" }.Select(x => new Regex(x, RegexOptions.Multiline)).ToArray();
        public static List<string> Failed(string output)
        {
            List<string> l = new List<string>(); string t = Short(output); foreach (Regex r in Names) { foreach (Match m in r.Matches(t)) { string n = m.Groups[1].Value.Trim(); if (n.Length > 160) n = n.Substring(0, 160); if (!l.Contains(n)) l.Add(n); if (l.Count >= 40) return l; } if (l.Count > 0) return l; } return l;
        }

        public static void Tests(Action<string, bool> Is)
        {
            Func<string, object> obj = s => J.Obj(s.Replace('\'', '"')); string diff = "a/src/x.cs \u2192 b/src/x.cs\n@@ -1,3 +1,3 @@\n keep\n-old line\n+\u001b[32mnew line\u001b[0m\n+++ not a head"; Edit e = Read(diff, null, true);
            Is("trace: a diff keeps what came and went", e.Added == 1 && e.Removed == 1 && e.Lines.SequenceEqual(new[] { "@@@ -1,3 +1,3 @@", " keep", "-old line", "+new line" })); Edit r = Read("", obj("{'old_string':'a\\nb','new_string':'c'}"), true); Is("trace: a replacement without a diff", r.Removed == 2 && r.Added == 1 && !r.Unknown); Is("trace: nothing known is said so", Read(null, null, true).Unknown);
            Is("trace: several files are kept apart", Part("a/one.cs \u2192 b/one.cs\n+1\na/two.cs \u2192 b/two.cs\n+2", "C:\\two.cs").EndsWith("+2") && !Part("a/one.cs \u2192 b/one.cs\n+1\na/two.cs \u2192 b/two.cs\n+2", "C:\\two.cs").Contains("+1"));
            Trace t = new Trace(); t.Changed("C:/p/.env.local", "patch", obj("{'inline_diff':'+KEY=hush'}"), true); Is("trace: a file with keys is never kept", t.Edits["C:\\p\\.env.local"][0].Secret && t.Edits["C:\\p\\.env.local"][0].Lines.Count == 0 && Secret("C:\\a\\id_rsa") && Secret("auth.json") && !Secret("C:\\a\\keyboard.cs"));
            for (int i = 0; i < 60; i++) t.Changed("C:/p/a.cs", "patch", obj("{'inline_diff':'+" + i + "'}"), true); Is("trace: old edits go, the count stays", t.Edits["C:\\p\\a.cs"].Count == MaxEdits && t.Count["c:\\p\\A.cs"] == 60); string big = string.Join("\\n", Enumerable.Repeat("+x", 900).ToArray()); for (int i = 0; i < 80; i++) t.Changed("C:/p/" + i + ".cs", "patch", obj("{'inline_diff':'" + big + "'}"), true);
            Is("trace: memory has an end", t.Edits.Values.Sum(l => l.Sum(x => x.Lines.Count)) <= MaxAll && t.Edits["C:\\p\\79.cs"][0].Added == 900 && t.Edits["C:\\p\\79.cs"][0].Cut); t.Call("read", obj("{'args':{'path':'C:/p/a.cs'}}")); Is("trace: a call knows its file", t.Beats.Last().Key == "C:\\p\\a.cs" && t.Beats.Last().Kind == 'c');
            string two = "a/keys.py \u2192 b/keys.py\n+open\na/secret_keys.py \u2192 b/secret_keys.py\n+hush"; Is("trace: a file does not get the lines of one with a longer name", Part(two, "C:\\p\\keys.py").Contains("+open") && !Part(two, "C:\\p\\keys.py").Contains("hush"));
            Trace mv = new Trace(); mv.Changed("C:/p/settings.txt", "patch", obj("{'inline_diff':'a/.env \u2192 b/settings.txt\\n+KEY=hush'}"), true); Is("trace: a renamed file with keys stays secret", mv.Edits["C:\\p\\settings.txt"][0].Secret && mv.Edits["C:\\p\\settings.txt"][0].Lines.Count == 0);
            Is("trace: more names of files with keys", new[] { "C:\\a\\prod.env", "C:\\a\\secrets\\prod.yaml", "C:\\u\\.ssh\\config", "C:\\u\\.aws\\config", "C:\\a\\token.json", "C:\\a\\x.tfvars", "C:\\a\\api_key.txt", "C:\\a\\server.key.bak", "C:\\a\\service-account.json" }.All(Secret) && !new[] { "C:\\a\\Trace.cs", "C:\\a\\keys.py", "C:\\a\\README.md", "C:\\a\\environment.ts" }.Any(Secret));
            Edit part = Read("@@ -1 +1 @@\n+a\n\u2026 420 more lines", null, true); Is("trace: a part from Hermes is not called the whole", part.Short && part.Cut && part.Added == 1);
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); string blank = "x\n" + new string('\n', 6000) + "2 failed, 1 passed"; Facts.Run slow = Facts.Read(Short(blank), 1, true); Failed(blank); He.Wrap(new string('A', 6000), He.Mono, 400); Is("trace: huge output and one endless word are quick, " + w.ElapsedMilliseconds + " ms", slow.Bad && w.ElapsedMilliseconds < 600);
            Is("trace: a console heading is no test", Failed("\u25CF Console\n\u25CF cart > adds").SequenceEqual(new[] { "cart > adds" }));
            Is("trace: failed tests by name", Failed("FAILED tests/test_a.py::test_one - AssertionError\nFAILED tests/test_a.py::test_two").SequenceEqual(new[] { "tests/test_a.py::test_one", "tests/test_a.py::test_two" }) && Failed("PASS a\r\nFAIL pet: he waves\r\n")[0] == "pet: he waves" && Failed("--- FAIL: TestX (0.0s)")[0] == "TestX" && Failed("3 passed").Count == 0);
        }
    }
}
