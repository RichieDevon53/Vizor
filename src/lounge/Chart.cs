using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Vizor.Deck
{
    // The map of a project, read from its files: which parts it has and which part uses which. Nothing is sent anywhere.
    static class Chart
    {
        const int MostFiles = 6000, MostParts = 14, MostArrows = 26; const long MostBytes = 400 << 10;
        static readonly HashSet<string> skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "node_modules", "bin", "obj", "dist", "build", "out", "target", "venv", "env", "__pycache__", "vendor", "packages", "coverage", "site-packages" };
        static readonly HashSet<string> code = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".cs", ".java", ".kt", ".py", ".js", ".jsx", ".mjs", ".cjs", ".ts", ".tsx", ".vue", ".svelte", ".go" };
        class Src { public string Path, Part, Text; }

        static List<string> Files(string root)
        {
            List<string> l = new List<string>(); Queue<string> q = new Queue<string>(); q.Enqueue(root);
            while (q.Count > 0 && l.Count < MostFiles)
            {
                string d = q.Dequeue(); try { l.AddRange(Directory.GetFiles(d).Where(f => code.Contains(Path.GetExtension(f)) && !f.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)); foreach (string s in Directory.GetDirectories(d).OrderBy(s => s, StringComparer.OrdinalIgnoreCase)) { string n = Path.GetFileName(s); if (!n.StartsWith(".") && !skip.Contains(n) && (File.GetAttributes(s) & FileAttributes.ReparsePoint) == 0) q.Enqueue(s); } }
                catch (UnauthorizedAccessException) { } catch (IOException) { }
            }
            return l.Take(MostFiles).Select(f => f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/')).ToList();
        }
        // Folders, and a folder that holds most of the code is opened up until the parts say something.
        static Dictionary<string, string> Parts(List<string> files)
        {
            Dictionary<string, int> depth = new Dictionary<string, int>(); Func<string, string> part = f => { string[] p = f.Split('/'); string k = ""; for (int i = 0; i < p.Length - 1; i++) { k = k == "" ? p[i] : k + "/" + p[i]; if (!depth.ContainsKey(k)) return k; } return k == "" ? "." : k; };
            for (int go = 0; go < 12; go++)
            {
                var g = files.GroupBy(part).OrderByDescending(x => x.Count()).ToList(); if (g.Count >= MostParts) break; var big = g.FirstOrDefault(x => x.Key != "." && !depth.ContainsKey(x.Key) && x.Any(f => f.Substring(x.Key.Length + 1).Contains('/')) && (g.Count < 5 || x.Count() > files.Count * 0.35)); if (big == null) break; int more = big.Select(f => f.Substring(big.Key.Length + 1)).Select(f => f.Contains('/') ? f.Split('/')[0] : "").Distinct().Count(); if (g.Count > 4 && g.Count - 1 + more > MostParts) break; depth[big.Key] = 1;
            }
            Dictionary<string, string> of = files.ToDictionary(f => f, part); if (of.Values.Distinct().Count() < 3 && files.Count > 2) of = files.ToDictionary(f => f, f => f);   // everything in one folder: the files themselves are the parts
            return of;
        }
        static readonly Regex word = new Regex(@"[A-Za-z_][A-Za-z0-9_]{2,}", RegexOptions.Compiled), type = new Regex(@"\b(?:class|struct|interface|enum|record|object)\s+([A-Z][A-Za-z0-9_]{2,})", RegexOptions.Compiled), note = new Regex(@"/\*[\s\S]*?\*/|//[^\n]*", RegexOptions.Compiled),
            js = new Regex(@"(?:from|import|require\()\s*\(?\s*['""]([^'""]+)['""]", RegexOptions.Compiled), py = new Regex(@"^\s*(?:from\s+([.\w]+)\s+import\s+([^\n#]+)|import\s+([^\n#]+))", RegexOptions.Compiled | RegexOptions.Multiline), go_ = new Regex(@"""([\w.\-]+(?:/[\w.\-]+)+)""", RegexOptions.Compiled);

        public static List<Item> Read(string root, out string error)
        {
            error = ""; List<Item> none = new List<Item>(); root = Path.GetFullPath(root).TrimEnd('\\', '/'); if (!Directory.Exists(root)) { error = "That folder does not exist."; return none; } List<string> files = Files(root); if (files.Count == 0) { error = "There is no code in that folder that can be read."; return none; }
            Dictionary<string, string> of = Parts(files); List<Src> all = new List<Src>(); foreach (string f in files) { string t = ""; try { FileInfo i = new FileInfo(Path.Combine(root, f)); if (i.Length <= MostBytes) t = File.ReadAllText(i.FullName); } catch (IOException) { } catch (UnauthorizedAccessException) { } all.Add(new Src { Path = f, Part = of[f], Text = t }); }
            Dictionary<string, HashSet<string>> uses = new Dictionary<string, HashSet<string>>(); Action<Src, string> use = (s, p) => { if (p == null || p == s.Part) return; string k = s.Part + "\n" + p; if (!uses.ContainsKey(k)) uses[k] = new HashSet<string>(); uses[k].Add(s.Path); };
            // C#, Java, Kotlin: a file uses a part when it names a type that only that part defines.
            Dictionary<string, string> home = new Dictionary<string, string>(); List<Src> typed = all.Where(s => Regex.IsMatch(s.Path, @"\.(cs|java|kt)$", RegexOptions.IgnoreCase)).ToList(); Dictionary<Src, string> bare = typed.ToDictionary(s => s, s => note.Replace(s.Text, " ")); foreach (Src s in typed) foreach (Match m in type.Matches(bare[s])) { string n = m.Groups[1].Value, h; home[n] = home.TryGetValue(n, out h) && h != s.Part ? "" : s.Part; }
            foreach (Src s in typed) foreach (string w in new HashSet<string>(word.Matches(bare[s]).Cast<Match>().Select(m => m.Value))) { string h; if (home.TryGetValue(w, out h) && h != "") use(s, h); }
            // JavaScript and its relatives: the path in the import.
            HashSet<string> known = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase); foreach (Src s in all.Where(s => Regex.IsMatch(s.Path, @"\.(js|jsx|mjs|cjs|ts|tsx|vue|svelte)$", RegexOptions.IgnoreCase))) foreach (Match m in js.Matches(s.Text)) { string p = m.Groups[1].Value, at = p.StartsWith(".") ? Join(Up(s.Path), p) : p.StartsWith("@/") || p.StartsWith("~/") ? Src_(s.Path) + p.Substring(2) : null; if (at == null) continue; string hit = new[] { "", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".vue", ".svelte", "/index.ts", "/index.tsx", "/index.js" }.Select(e => at + e).FirstOrDefault(known.Contains); if (hit != null) use(s, files.First(f => string.Equals(f, hit, StringComparison.OrdinalIgnoreCase)) == null ? null : of[files.First(f => string.Equals(f, hit, StringComparison.OrdinalIgnoreCase))]); }
            // Python: the dotted name, from any folder that holds it.
            Dictionary<string, string> mod = new Dictionary<string, string>(); foreach (string f in files.Where(f => f.EndsWith(".py", StringComparison.OrdinalIgnoreCase))) { string[] p = Regex.Replace(f.Substring(0, f.Length - 3), "/__init__$", "").Split('/'); for (int i = 0; i < p.Length; i++) { string k = string.Join(".", p.Skip(i).ToArray()), h; if (i > 0 && i == p.Length - 1 && p.Length > 1) continue; mod[k] = mod.TryGetValue(k, out h) && h != of[f] ? "" : of[f]; } }
            foreach (Src s in all.Where(s => s.Path.EndsWith(".py", StringComparison.OrdinalIgnoreCase))) foreach (Match m in py.Matches(s.Text)) { List<string> names = new List<string>(); if (m.Groups[1].Success) { string n = m.Groups[1].Value; int dots = n.Length - n.TrimStart('.').Length; if (dots > 0) { string d = Up(s.Path); for (int i = 1; i < dots; i++) d = Up(d); n = (d == "" ? "" : d.Replace('/', '.') + ".") + n.TrimStart('.'); n = n.TrimEnd('.'); } names.AddRange(m.Groups[2].Value.Trim(' ', '(', ')', '\r').Split(',').Select(x => n + "." + x.Trim().Split(' ')[0])); names.Add(n); } else names.AddRange(m.Groups[3].Value.Split(',').Select(x => x.Trim().Split(' ')[0])); foreach (string n in names) { string h; if (mod.TryGetValue(n, out h) && h != "") { use(s, h); break; } } }
            // Go: the folder at the end of the import.
            List<string> dirs = files.Where(f => f.EndsWith(".go", StringComparison.OrdinalIgnoreCase)).Select(Up).Where(d => d != "").Distinct().OrderByDescending(d => d.Length).ToList(); foreach (Src s in all.Where(s => s.Path.EndsWith(".go", StringComparison.OrdinalIgnoreCase))) foreach (Match m in go_.Matches(s.Text)) { string d = dirs.FirstOrDefault(x => ("/" + m.Groups[1].Value).EndsWith("/" + x)); if (d != null) use(s, of[files.First(f => Up(f) == d)]); }

            Dictionary<string, int> size = all.GroupBy(s => s.Part).ToDictionary(g => g.Key, g => g.Count()), lines = all.GroupBy(s => s.Part).ToDictionary(g => g.Key, g => g.Sum(s => s.Text.Count(c => c == '\n'))); List<string> top = lines.OrderByDescending(p => p.Value).Select(p => p.Key).Take(MostParts).ToList(); bool each = size.Values.All(v => v == 1);
            Dictionary<string, Item> node = top.ToDictionary(p => p, p => new Item { Kind = "box", Fill = 1, Ink = 0, Size = 16, Text = Short(p, top) + "\n" + (each ? "" : size[p] + (size[p] == 1 ? " file, " : " files, ")) + lines[p].ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " lines" }); List<Item> nodes = top.Select(p => node[p]).ToList(), arrows = new List<Item>(); Dictionary<string, int> given = new Dictionary<string, int>();
            foreach (var u in uses.Select(k => new { A = k.Key.Split('\n')[0], B = k.Key.Split('\n')[1], N = k.Value.Count }).Where(u => node.ContainsKey(u.A) && node.ContainsKey(u.B)).OrderByDescending(u => u.N).ThenBy(u => u.A)) { int n; given.TryGetValue(u.A, out n); if (n >= 2 || arrows.Count >= MostArrows) continue; given[u.A] = n + 1; arrows.Add(new Item { Kind = "arrow", From = node[u.A].Id, To = node[u.B].Id, Ink = 4, Thick = u.N > 9 ? 3 : u.N > 2 ? 2 : 1, Size = 13, Pts = new[] { PointF.Empty, new PointF(1, 1) } }); }
            // What nothing uses and what uses nothing stands in rows below.
            List<Item> alone = nodes.Where(x => !arrows.Any(a => a.From == x.Id || a.To == x.Id)).ToList(), linked = nodes.Except(alone).ToList(); if (linked.Count > 0) Board.Arrange(linked, arrows); Board.Arrange(alone, new List<Item>()); RectangleF main = Board.Around(linked.Select(x => x.Box)); double rx = main.X, ry = main.Bottom + (linked.Count > 0 ? 70 : 0), room = Math.Max(760, main.Width); foreach (Item x in alone) { if (rx > main.X && rx + x.W > main.X + room) { rx = main.X; ry += 78; } x.X = rx; x.Y = ry; rx += x.W + 26; }
            foreach (Item a in arrows) { a.Pts = new[] { nodes.First(x => x.Id == a.From).Mid, nodes.First(x => x.Id == a.To).Mid }; a.Fit(); } RectangleF r = Board.Around(nodes.Select(x => x.Box)); Item title = new Item { Kind = "text", X = r.X, Y = r.Y - 74, Size = 24, Text = Path.GetFileName(root) + (files.Count >= MostFiles ? ", the first " + MostFiles + " files" : "") + (size.Count > top.Count ? ", " + top.Count + " of " + size.Count + " parts" : "") }; Board.Measure(title); nodes.Add(title); nodes.InsertRange(0, arrows); return nodes;
        }
        static string Up(string p) { int i = p.LastIndexOf('/'); return i < 0 ? "" : p.Substring(0, i); }
        static string Src_(string p) { int i = ("/" + p).IndexOf("/src/"); return i < 0 ? "" : p.Substring(0, i) + "src/"; }
        static string Join(string dir, string rel) { List<string> l = dir == "" ? new List<string>() : dir.Split('/').ToList(); foreach (string s in rel.Split('/')) if (s == ".." && l.Count > 0) l.RemoveAt(l.Count - 1); else if (s != "." && s != "" && s != "..") l.Add(s); return string.Join("/", l.ToArray()); }
        // The last name is enough unless two parts share it.
        static string Short(string p, List<string> all) { if (p == ".") return "top folder"; string n = p.Substring(p.LastIndexOf('/') + 1); return all.Count(x => x.Substring(x.LastIndexOf('/') + 1) == n) > 1 ? p : n; }

        public static void Tests(Action<string, bool> Is)
        {
            string d = Path.Combine(Path.GetTempPath(), "vizor-chart-" + Guid.NewGuid().ToString("N")); Action<string, string> put = (f, t) => { string p = Path.Combine(d, f); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, t); };
            try
            {
                put("web/src/pages/Home.vue", "import a from '../api/client'\nimport x from 'vue'"); put("web/src/api/client.ts", "export {}"); put("web/node_modules/vue/index.js", "import '../../src/api/client'"); put("server/orders/service.py", "from server.store import db\nfrom .rules import check\nimport os"); put("server/orders/rules.py", "x=1"); put("server/store/db.py", "x=1"); put("jobs/Nightly.cs", "class Nightly { Ledger l; } // uses Printer"); put("money/Ledger.cs", "public class Ledger { }"); put("paper/Printer.cs", "class Printer { }");
                string bad; List<Item> l = Read(d, out bad); Func<string, Item> n = t => l.FirstOrDefault(i => i.Shape && i.Text.StartsWith(t + "\n")); Func<string, string, bool> arrow = (a, b) => n(a) != null && n(b) != null && l.Any(i => i.Kind == "arrow" && i.From == n(a).Id && i.To == n(b).Id);
                Is("chart: parts and arrows come from the imports: " + string.Join(",", l.Where(i => i.Shape).Select(i => i.Text.Split('\n')[0]).ToArray()), bad == "" && arrow("jobs", "money") && arrow("orders", "store")); List<Item> all_ = l; l = Read(Path.Combine(d, "web", "src"), out bad); Is("chart: a Vue page and the client it imports", arrow("pages", "api")); l = all_; Is("chart: a word in a comment and a package are no use", !arrow("jobs", "paper") && l.All(i => !i.Text.Contains("node_modules") && !i.Text.StartsWith("vue"))); Is("chart: a folder without code says so", Read(Path.Combine(d, "web", "node_modules"), out bad).Count >= 0 && Read(Directory.CreateDirectory(Path.Combine(d, "empty")).FullName, out bad).Count == 0 && bad != "");
            }
            finally { try { Directory.Delete(d, true); } catch (IOException) { } }
        }
    }
}
