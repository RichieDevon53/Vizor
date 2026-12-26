using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace Vizor.Deck
{
    /* ==== the rules ==== */

    // What a player can see, and nothing else. This is the only thing the solver ever gets.
    sealed class MineView
    {
        public readonly int W, H, Mines; readonly sbyte[] num; readonly bool[] flag;
        public MineView(int w, int h, int mines, sbyte[] num, bool[] flag) { W = w; H = h; Mines = mines; this.num = (sbyte[])num.Clone(); this.flag = (bool[])flag.Clone(); }
        public int Num(int i) { return num[i]; }                  // -1 while closed
        public bool Flag(int i) { return flag[i]; }
    }

    sealed class MineField
    {
        public const int Fresh = 0, Running = 1, Won = 2, Lost = 3;
        public readonly int W, H, Mines; public readonly sbyte[] Num; public readonly bool[] Flag; public readonly int[] Dist;
        public int State, Hit = -1, Flags, Opened; readonly bool[] mine; bool laid; readonly Random dice; readonly int[][] near;
        public int Safe { get { return W * H - Mines; } }

        public MineField(int w, int h, int mines, int seed)
        {
            W = w; H = h; Mines = mines; Num = new sbyte[w * h]; Flag = new bool[w * h]; Dist = new int[w * h]; mine = new bool[w * h]; dice = new Random(seed); near = Around(w, h);
            for (int i = 0; i < w * h; i++) Num[i] = -1;
        }
        // A fixed board for tests: '*' is a mine.
        public MineField(params string[] rows) : this(rows[0].Length, rows.Length, rows.Sum(r => r.Count(c => c == '*')), 0)
        {
            for (int i = 0; i < W * H; i++) mine[i] = rows[i / W][i % W] == '*'; laid = true;
        }
        static readonly Dictionary<int, int[][]> maps = new Dictionary<int, int[][]>();
        public static int[][] Around(int w, int h)
        {
            lock (maps)
            {
                int[][] m; if (maps.TryGetValue(w * 1000 + h, out m)) return m;
                m = new int[w * h][];
                for (int i = 0; i < w * h; i++)
                {
                    List<int> l = new List<int>();
                    for (int y = Math.Max(0, i / w - 1); y <= Math.Min(h - 1, i / w + 1); y++) for (int x = Math.Max(0, i % w - 1); x <= Math.Min(w - 1, i % w + 1); x++) if (y * w + x != i) l.Add(y * w + x);
                    m[i] = l.ToArray();
                }
                return maps[w * 1000 + h] = m;
            }
        }
        public int[] Near(int i) { return near[i]; }
        public MineView View() { return new MineView(W, H, Mines, Num, Flag); }
        // The positions stay secret until the game is over, for the page as well.
        public bool MineAt(int i) { if (State < Won) throw new InvalidOperationException("the board is still in play"); return mine[i]; }

        // The first opened cell and its neighbours stay free, so the first click always uncovers an area.
        void Lay(int first)
        {
            laid = true; List<int> free = Enumerable.Range(0, W * H).Where(i => i != first && !near[first].Contains(i)).ToList();
            for (int k = 0; k < Mines; k++) { int j = k + dice.Next(free.Count - k), t = free[j]; free[j] = free[k]; free[k] = t; mine[t] = true; }
        }
        public List<int> Open(int i)
        {
            List<int> done = new List<int>(); if (State >= Won || Flag[i] || Num[i] >= 0) return done;
            if (!laid) Lay(i); State = Running; Flood(new[] { i }, 0, done); return done;
        }
        public int FlagsNear(int i) { int n = 0; foreach (int k in near[i]) if (Flag[k]) n++; return n; }
        public bool CanChord(int i) { return State == Running && Num[i] > 0 && FlagsNear(i) == Num[i] && near[i].Any(k => Num[k] < 0 && !Flag[k]); }
        public List<int> Chord(int i)
        {
            List<int> done = new List<int>(); if (CanChord(i)) Flood(near[i].Where(k => Num[k] < 0 && !Flag[k]).ToArray(), 1, done); return done;
        }
        public bool Mark(int i) { if (State >= Won || Num[i] >= 0) return false; Flag[i] = !Flag[i]; Flags += Flag[i] ? 1 : -1; return true; }

        // Breadth first with a queue, so every cell knows how many steps it is away: that drives the scan.
        void Flood(int[] from, int dist, List<int> done)
        {
            foreach (int i in from) if (mine[i]) { Hit = i; State = Lost; break; }
            int head = done.Count; foreach (int i in from) if (!mine[i]) Show(i, dist, done);
            while (head < done.Count) { int i = done[head++]; if (Num[i] == 0) foreach (int k in near[i]) if (Num[k] < 0 && !Flag[k]) Show(k, Dist[i] + 1, done); }
            if (State == Running && Opened == Safe) State = Won;
        }
        void Show(int i, int dist, List<int> done) { int n = 0; foreach (int k in near[i]) if (mine[k]) n++; Num[i] = (sbyte)n; Dist[i] = dist; Opened++; done.Add(i); }
    }

    /* ==== the solver ==== */

    sealed class MineStep
    {
        public string Rule = "", Say = "";                        // first, one, two, group, count, guess
        public List<int> Safe = new List<int>(), Mines = new List<int>(), Why = new List<int>(); // Why: the numbers that prove it
        public double[] Risk; public int Pick = -1; public double Chance; public bool Rough;     // only for a guess
    }

    // Proves what can be proved and guesses only when nothing can. It remembers mines it proved itself; it never takes a flag as evidence.
    sealed class Sweeper
    {
        public volatile bool Stop; public int Budget = 60000; public bool Explain = true; public int Near = -1, Peak, Roughs;
        bool[] known;

        sealed class Rule { public int At, Need; public List<int> Cells; }
        struct Move { public int From, To, C; }
        // All layouts of one group, counted by how many mines they use. Cells with the same numbers around them are one box.
        sealed class Table
        {
            public List<int[]> Boxes = new List<int[]>(); public List<List<double[]>> Ways = new List<List<double[]>>(); public List<List<Move>> Moves = new List<List<Move>>();
            public double[] Total; public bool Over; public List<Rule> Rules;
        }

        static string S(int n, string one) { return n + " " + one + (n == 1 ? "" : "s"); }

        public MineStep Think(MineView v)
        {
            int n = v.W * v.H; if (known == null || known.Length != n) known = new bool[n]; int[][] near = MineField.Around(v.W, v.H);
            if (!Enumerable.Range(0, n).Any(i => v.Num(i) >= 0)) { int c = v.H / 2 * v.W + v.W / 2; return new MineStep { Rule = "first", Pick = c, Safe = { c }, Say = "The first cell is always safe and opens an area" }; }
            int[] order = Enumerable.Range(0, n).ToArray(); if (Near >= 0 && Explain) order = order.OrderBy(i => Far(i, Near, v.W)).ToArray(); // work close to the last move, so it can be followed
            while (true)
            {
                List<Rule> rules = new List<Rule>(); Rule[] at = new Rule[n];
                foreach (int i in order)
                {
                    if (v.Num(i) < 0) continue;
                    Rule r = new Rule { At = i, Need = v.Num(i), Cells = new List<int>(8) };
                    foreach (int k in near[i]) if (known[k]) r.Need--; else if (v.Num(k) < 0) r.Cells.Add(k);
                    if (r.Cells.Count > 0) { rules.Add(r); at[i] = r; }
                }
                MineStep s = One(v, rules) ?? Two(v, rules, at);
                if (s == null) return Group(v, rules, near);
                if (s.Safe.Count > 0 || s.Mines.Any(k => !v.Flag(k))) return s; // otherwise it only confirmed flags that are there already
            }
        }
        static int Far(int a, int b, int w) { return Math.Max(Math.Abs(a % w - b % w), Math.Abs(a / w - b / w)); }

        MineStep One(MineView v, List<Rule> rules)
        {
            foreach (Rule r in rules)
            {
                int num = v.Num(r.At);
                if (r.Need == 0) return new MineStep { Rule = "one", Safe = r.Cells, Why = { r.At }, Say = num == 0 ? "A blank cell touches no mine: open around it" : "This " + num + " already has " + (num == 1 ? "its mine: " : "all its mines: ") + S(r.Cells.Count, "cell") + " safe" };
                if (r.Need == r.Cells.Count) { foreach (int k in r.Cells) known[k] = true; return new MineStep { Rule = "one", Mines = r.Cells, Why = { r.At }, Say = "This " + num + " needs " + S(r.Need, (r.Need < num ? "more " : "") + "mine") + " and has " + S(r.Cells.Count, "cell") + " left" }; }
            }
            return null;
        }
        // Two numbers that share cells: if one needs d mines more than the other and has only d cells of its own, those are mines and the other's own cells are safe.
        MineStep Two(MineView v, List<Rule> rules, Rule[] at)
        {
            foreach (Rule a in rules)
                for (int y = Math.Max(0, a.At / v.W - 2); y <= Math.Min(v.H - 1, a.At / v.W + 2); y++) for (int x = Math.Max(0, a.At % v.W - 2); x <= Math.Min(v.W - 1, a.At % v.W + 2); x++)
                {
                    Rule b = at[y * v.W + x]; if (b == null || b == a) continue;
                    int both = 0; foreach (int k in a.Cells) if (b.Cells.Contains(k)) both++;
                    int own = a.Cells.Count - both, other = b.Cells.Count - both, d = a.Need - b.Need;
                    if (both == 0 || d != own || own + other == 0) continue;
                    List<int> mines = a.Cells.Where(k => !b.Cells.Contains(k)).ToList(), safe = b.Cells.Where(k => !a.Cells.Contains(k)).ToList(); foreach (int k in mines) known[k] = true;
                    int na = v.Num(a.At), nb = v.Num(b.At);
                    string say = own == 0 ? "All this " + nb + " needs is beside the " + na + ": " + S(other, "cell") + " safe" : "The " + na + " needs " + d + " more than the " + nb + ": " + S(own, "mine") + (other > 0 ? ", " + other + " safe" : "");
                    return new MineStep { Rule = "two", Mines = mines, Safe = safe, Why = { a.At, b.At }, Say = say };
                }
            return null;
        }

        /* ---- exact counting ---- */
        MineStep Group(MineView v, List<Rule> rules, int[][] near)
        {
            int n = v.W * v.H, left = v.Mines; List<int> shut = new List<int>(); for (int i = 0; i < n; i++) if (known[i]) left--; else if (v.Num(i) < 0) shut.Add(i);
            double[] risk = new double[n]; for (int i = 0; i < n; i++) risk[i] = known[i] ? 1 : -1;
            List<Table> tables = Split(rules, n).Select(q => Count(q)).ToList(); bool rough = false;
            foreach (Table t in tables) if (t.Over)
            {
                // Over the limit: each cell gets the average of what its numbers say, and the step is marked as an estimate.
                rough = true; double sum = 0;
                foreach (IGrouping<int, double> c in t.Rules.SelectMany(r => r.Cells.Select(k => new KeyValuePair<int, double>(k, r.Need / (double)r.Cells.Count))).GroupBy(p => p.Key, p => p.Value)) sum += risk[c.Key] = c.Average();
                t.Total = new double[(int)Math.Round(sum) + 1]; t.Total[t.Total.Length - 1] = 1;
            }
            HashSet<int> edge = new HashSet<int>(rules.SelectMany(r => r.Cells)); List<int> rest = shut.Where(i => !edge.Contains(i)).ToList();

            // Every way to share the remaining mines between the groups and the cells no number touches.
            double[] pick = Choose(rest.Count); int m = tables.Count; double[][] pre = new double[m + 1][], suf = new double[m + 1][]; pre[0] = suf[m] = new double[] { 1 };
            for (int i = 0; i < m; i++) pre[i + 1] = Times(pre[i], tables[i].Total); for (int i = m - 1; i >= 0; i--) suf[i] = Times(suf[i + 1], tables[i].Total);
            List<int> safe = new List<int>(), mines = new List<int>();
            for (int i = 0; i < m; i++)
            {
                Table t = tables[i]; if (t.Over) continue;
                double[] rem = Times(pre[i], suf[i + 1]), w = new double[t.Total.Length]; double top = 0;
                for (int k = 0; k < w.Length; k++) { for (int j = 0; j < rem.Length; j++) { int r = left - k - j; if (r >= 0 && r < pick.Length) w[k] += rem[j] * pick[r]; } top = Math.Max(top, w[k]); }
                if (top <= 0) top = 1; for (int k = 0; k < w.Length; k++) w[k] = rough ? Math.Max(w[k] / top, 1e-9) : w[k] / top; // an estimate elsewhere must not become a certainty here
                double[] hit, miss; Back(t, w, out hit, out miss);
                for (int b = 0; b < t.Boxes.Count; b++) foreach (int c in t.Boxes[b]) { risk[c] = hit[b] / (hit[b] + miss[b]); if (hit[b] == 0) safe.Add(c); else if (miss[b] == 0) mines.Add(c); }
            }
            if (rest.Count > 0)
            {
                double all = 0, some = 0; bool none = true, full = true;
                for (int j = 0; j < pre[m].Length; j++) { int r = left - j; if (r < 0 || r >= pick.Length || pre[m][j] == 0) continue; double p = pre[m][j] * pick[r]; all += p; some += p * r / rest.Count; if (r > 0) none = false; if (r < rest.Count) full = false; }
                double even = all > 0 ? some / all : He.Clamp(left / (double)shut.Count); foreach (int c in rest) risk[c] = even;
                if (all > 0 && !rough) { if (none) safe.AddRange(rest); else if (full) mines.AddRange(rest); }
            }
            if (rough) Roughs++;
            foreach (int c in mines) known[c] = true;
            if (safe.Count > 0 || mines.Any(c => !v.Flag(c))) return Explain ? Prove(v, tables, safe, mines, left) : new MineStep { Rule = "group", Safe = safe, Mines = mines };

            // Nothing is certain: the lowest risk, and among equals the cell most likely to be blank.
            List<int> open = shut.Where(i => !known[i]).ToList(); MineStep s = new MineStep { Rule = "guess", Risk = risk, Rough = rough }; double low = open.Min(i => risk[i]), best = -1;
            foreach (int i in open) if (risk[i] <= low + 1e-9) { double blank = 1; foreach (int k in near[i]) if (v.Num(k) < 0) blank *= 1 - risk[k]; double score = blank + (edge.Contains(i) ? 0.0001 : 0); if (score > best) { best = score; s.Pick = i; } }
            s.Chance = low; s.Safe.Add(s.Pick); s.Say = rough ? "Too many layouts to count. Lowest estimate: " + Pct(low) : "Nothing is certain. Lowest risk of " + S(open.Count, "cell") + ": " + Pct(low);
            return s;
        }
        public static string Pct(double p) { return p >= 1 ? "100%" : p > 0 && p < 0.01 ? "<1%" : Math.Min(99, Math.Round(p * 100)) + "%"; }

        // Looks for a minimal set of numbers that forces the nearest certain cell. Without one, the number of mines left is the proof.
        MineStep Prove(MineView v, List<Table> tables, List<int> safe, List<int> mines, int left)
        {
            foreach (int c in mines) known[c] = false; // only what this step says counts as known afterwards
            List<int> all = safe.Concat(mines.Where(c => !v.Flag(c))).ToList(); int goal = Near < 0 ? all[0] : all.OrderBy(c => Far(c, Near, v.W)).First(); bool mine = mines.Contains(goal);
            Table t = tables.FirstOrDefault(x => x.Rules.Any(r => r.Cells.Contains(goal)));
            if (t != null && !t.Over && Forced(t.Rules, goal, mine))
            {
                List<Rule> use = new List<Rule>(); foreach (Rule r in t.Rules.OrderBy(r => Far(r.At, goal, v.W))) { use.Add(r); if (Forced(use, goal, mine)) break; }
                for (int i = use.Count - 1; i >= 0 && use.Count > 1; i--) { Rule r = use[i]; use.RemoveAt(i); if (!Forced(use, goal, mine)) use.Insert(i, r); }
                HashSet<int> touch = new HashSet<int>(use.SelectMany(r => r.Cells)); MineStep s = new MineStep { Rule = "group", Why = use.Select(r => r.At).ToList() };
                foreach (int c in safe) if (touch.Contains(c) && Forced(use, c, false)) s.Safe.Add(c);
                foreach (int c in mines) if (touch.Contains(c) && Forced(use, c, true)) { s.Mines.Add(c); known[c] = true; }
                string these = "These " + S(use.Count, "number"); s.Say = s.Mines.Count == 0 ? these + " rule out a mine here" : s.Safe.Count == 0 ? these + " force a mine here" : these + " settle it: " + s.Safe.Count + " safe, " + S(s.Mines.Count, "mine");
                return s;
            }
            foreach (int c in mines) known[c] = true;
            return new MineStep { Rule = "count", Safe = safe, Mines = mines, Say = left == 0 ? "No mines left: every closed cell is safe" : "With " + S(left, "mine") + " left, " + S(safe.Count + mines.Count, "cell") + " can only be one way" };
        }
        // True when assuming the opposite leaves no layout at all.
        bool Forced(List<Rule> rules, int cell, bool mine) { Table t = Count(rules.Concat(new[] { new Rule { At = -1, Need = mine ? 0 : 1, Cells = new List<int> { cell } } }).ToList()); return !t.Over && t.Total == null; }

        // Groups: numbers that share closed cells, directly or through others.
        static List<List<Rule>> Split(List<Rule> rules, int n)
        {
            List<Rule>[] on = new List<Rule>[n]; foreach (Rule r in rules) foreach (int c in r.Cells) { if (on[c] == null) on[c] = new List<Rule>(); on[c].Add(r); }
            List<List<Rule>> all = new List<List<Rule>>(); HashSet<Rule> seen = new HashSet<Rule>();
            foreach (Rule r in rules) if (seen.Add(r)) { List<Rule> g = new List<Rule> { r }; for (int i = 0; i < g.Count; i++) foreach (int c in g[i].Cells) foreach (Rule q in on[c]) if (seen.Add(q)) g.Add(q); all.Add(g); }
            return all;
        }
        // Goes through the boxes one by one. The state is what the numbers in progress still need; equal states are merged, so nothing is walked twice.
        Table Count(List<Rule> rules)
        {
            Table t = new Table { Rules = rules }; Dictionary<int, List<int>> on = new Dictionary<int, List<int>>();
            for (int r = 0; r < rules.Count; r++) foreach (int c in rules[r].Cells) { List<int> l; if (!on.TryGetValue(c, out l)) on[c] = l = new List<int>(); l.Add(r); }
            List<List<int>> touch = new List<List<int>>(), cells = new List<List<int>>(); Dictionary<string, int> box = new Dictionary<string, int>();
            foreach (KeyValuePair<int, List<int>> p in on) { string key = string.Join(",", p.Value); int b; if (!box.TryGetValue(key, out b)) { box[key] = b = cells.Count; cells.Add(new List<int>()); touch.Add(p.Value); } cells[b].Add(p.Key); }
            int nr = rules.Count, nb = cells.Count, used = 0, states = 0; int[] slot = new int[nr], room = new int[nr], todo = new int[nr]; bool[] done = new bool[nb];
            for (int r = 0; r < nr; r++) { slot[r] = -1; room[r] = rules[r].Cells.Count; } for (int b = 0; b < nb; b++) foreach (int r in touch[b]) todo[r]++;
            Stack<int> free = new Stack<int>(Enumerable.Range(0, 16)); // 16 numbers of 4 bits in one key
            List<ulong> keys = new List<ulong> { 0 }; List<double[]> ways = new List<double[]> { new double[] { 1 } };
            for (int step = 0; step < nb; step++)
            {
                int b = -1, cost = int.MaxValue; // next: the box that starts the fewest numbers and finishes the most
                for (int k = 0; k < nb; k++) if (!done[k]) { int c = 0; foreach (int r in touch[k]) c += (slot[r] < 0 ? 4 : -1) - (todo[r] == 1 ? 4 : 0); if (c < cost) { cost = c; b = k; } }
                done[b] = true; int size = cells[b].Count; ulong add = 0, unit = 0; List<int> mine = touch[b];
                foreach (int r in mine) { if (slot[r] < 0) { if (free.Count == 0) { t.Over = true; return t; } slot[r] = free.Pop(); add |= (ulong)rules[r].Need << (4 * slot[r]); } unit |= 1UL << (4 * slot[r]); todo[r]--; room[r] -= size; }
                Dictionary<ulong, int> id = new Dictionary<ulong, int>(); List<ulong> keys2 = new List<ulong>(); List<double[]> ways2 = new List<double[]>(); List<Move> moves = new List<Move>();
                for (int i = 0; i < keys.Count; i++)
                {
                    ulong key = keys[i] | add; int lo = 0, hi = size; foreach (int r in mine) { int need = (int)(key >> (4 * slot[r]) & 15); hi = Math.Min(hi, need); lo = Math.Max(lo, need - room[r]); }
                    for (int c = lo; c <= hi; c++)
                    {
                        ulong to = key - unit * (ulong)c; int j; if (!id.TryGetValue(to, out j)) { id[to] = j = keys2.Count; keys2.Add(to); ways2.Add(new double[used + size + 1]); }
                        double f = Small[size, c]; double[] src = ways[i], dst = ways2[j]; for (int k = 0; k < src.Length; k++) dst[k + c] += src[k] * f; moves.Add(new Move { From = i, To = j, C = c });
                    }
                }
                states += keys2.Count; Peak = Math.Max(Peak, states); if (states > Budget || Stop) { t.Over = true; return t; }
                foreach (int r in mine) if (todo[r] == 0) free.Push(slot[r]);
                t.Boxes.Add(cells[b].ToArray()); t.Ways.Add(ways); t.Moves.Add(moves); keys = keys2; ways = ways2; used += size; if (keys.Count == 0) return t; // no layout fits
            }
            t.Total = ways[0]; return t;
        }
        // Back through the boxes with the weight of everything outside the group: how much of all layouts has a mine in each box.
        static void Back(Table t, double[] weight, out double[] hit, out double[] miss)
        {
            int nb = t.Boxes.Count; hit = new double[nb]; miss = new double[nb]; List<double[]> after = new List<double[]> { weight };
            for (int b = nb - 1; b >= 0; b--)
            {
                List<double[]> now = t.Ways[b].Select(w => new double[w.Length]).ToList(); int size = t.Boxes[b].Length;
                foreach (Move m in t.Moves[b])
                {
                    double f = Small[size, m.C], sum = 0; double[] ways = t.Ways[b][m.From], to = after[m.To], me = now[m.From];
                    for (int k = 0; k < ways.Length; k++) { double x = f * to[k + m.C]; me[k] += x; sum += ways[k] * x; }
                    hit[b] += sum * m.C / size; miss[b] += sum * (size - m.C) / size;
                }
                after = now;
            }
        }
        static readonly double[,] Small = Pascal();
        static double[,] Pascal() { double[,] p = new double[9, 9]; for (int n = 0; n < 9; n++) { p[n, 0] = 1; for (int k = 1; k <= n; k++) p[n, k] = p[n - 1, k - 1] + (k < n ? p[n - 1, k] : 0); } return p; }
        static double[] Choose(int n) { double[] r = new double[n + 1]; r[0] = 1; for (int k = 1; k <= n; k++) r[k] = r[k - 1] * (n - k + 1) / k; return r; }
        static double[] Times(double[] a, double[] b) { double[] r = new double[a.Length + b.Length - 1]; for (int i = 0; i < a.Length; i++) if (a[i] != 0) for (int j = 0; j < b.Length; j++) r[i + j] += a[i] * b[j]; return r; }

        // Carries out a step on the board. The page, the tests and the simulation all use this one.
        public static List<int> Act(MineField f, MineStep s)
        {
            List<int> all = new List<int>(); foreach (int i in s.Mines) if (!f.Flag[i]) f.Mark(i);
            foreach (int i in s.Safe) { if (f.Flag[i]) f.Mark(i); all.AddRange(f.Open(i)); }
            return all;
        }
    }

    /* ==== the page ==== */

    class Mines : Mode
    {
        static readonly string[] Levels = { "BEGINNER", "INTERMEDIATE", "EXPERT" }; static readonly int[][] Sizes = { new[] { 9, 9, 10, 42 }, new[] { 16, 16, 40, 24 }, new[] { 30, 16, 99, 24 } }; // width, height, mines, pixels per cell
        static readonly double[] Speeds = { 1, 2, 5, 12 }; static readonly string[] Rules = { "one", "two", "group", "guess" }, RuleNames = { "ONE NUMBER", "TWO NUMBERS", "GROUP", "GUESS" };

        // Each size keeps its own board, so changing size in mid-game loses nothing.
        sealed class Game
        {
            public MineField F; public int Cursor, From; public bool Auto, Paused, Helped, Whole = true, Told, Record; // Helped: the solver had a hand in it. Whole: only the solver did.
            public Sweeper Brain; public MineStep Step; public double Phase, Base, Odds = 1, LastRisk = -1, Next, Slow = 1, End = 1e18, Start, Beat, Wave = -1, SayAt; public double[] At; public bool[] Popped;
            public readonly Stopwatch Clock = new Stopwatch(); public readonly int[] By = new int[4]; public string Tag = "", Say = "";
            public double Time { get { return Base + Clock.Elapsed.TotalSeconds; } }
            public bool Over { get { return F.State >= MineField.Won; } }
        }
        sealed class Job { public Sweeper Brain; public volatile MineStep Step; public volatile bool Done; }

        readonly Game[] games = new Game[3]; readonly int[] won = new int[3], played = new int[3]; readonly Random dice = new Random();
        int level, speed, hover = -1, held = -1; bool keys, away, loaded, fresh; double now = 10, busy; Job job;
        Game G { get { return games[level] ?? (games[level] = Make(level, dice.Next())); } }

        public override string Name { get { return "MINES"; } }
        public override string Foot { get { return G.Auto ? "Space pause   S speed   W or click the board to take over   N new board   1-3 size" : "Left open   Right flag   Click a number to clear around it   Arrows, Enter, F   N new   W watch   1-3 size"; } }
        public override bool Live { get { return !away && (now < busy || job != null || G.Auto && !G.Paused && !(Quarter && (G.Over && now > G.End + 2.2 || G.Step != null && G.Phase > 2))); } }

        Game Make(int lv, int seed) { int[] z = Sizes[lv]; return Wrap(new MineField(z[0], z[1], z[2], seed)); }
        Game Wrap(MineField f) { return new Game { F = f, At = new double[f.W * f.H], Popped = new bool[f.W * f.H], Cursor = f.H / 2 * f.W + f.W / 2, Say = "The first click is always safe and opens an area", SayAt = now }; }

        /* ---- life ---- */
        public override void Enter()
        {
            away = false; hover = held = -1; if (Bot && !loaded) { loaded = true; level = 1; speed = 0; }
            if (!loaded) { loaded = true; level = Math.Max(0, Math.Min(2, (int)Host.Num("mines.level", 0))); speed = Math.Max(0, Math.Min(3, (int)Host.Num("mines.speed", 0))); }
            Tick();
        }
        public override void Leave() { away = true; hover = held = -1; Drop(); Tick(); }
        public override void Shut() { away = true; Drop(); Tick(); if (still != null) { still.Dispose(); still = null; } if (side != null) { side.Dispose(); side = null; } }
        void Drop() { if (job == null) return; job.Brain.Stop = true; if (G.Brain == job.Brain) G.Brain = null; job = null; } // a stopped solver is not used again: it may still be running
        void Tick() { foreach (Game g in games) if (g != null) { if (g == G && !away && g.F.State == MineField.Running && !(g.Auto && g.Paused)) g.Clock.Start(); else g.Clock.Stop(); } }
        void Awake(double until) { if (now >= busy) fresh = true; busy = Math.Max(busy, until); }
        void Tell(string tag, string say) { G.Tag = tag; G.Say = say; G.SayAt = now; Awake(now + 0.4); }

        void New(bool auto) { Drop(); Host.Fx.Clear(); games[level] = Make(level, dice.Next()); held = -1; if (auto) Watch(); Tick(); Awake(now + 0.1); }
        void Level(int lv)
        {
            if (lv == level) return; bool auto = G.Auto; Drop(); Host.Fx.Clear(); level = lv; hover = held = -1; Host.Keep("mines.level", lv);
            if (auto && !G.Auto && G.F.State == MineField.Fresh && G.F.Flags == 0) Watch(); Tick(); Awake(now + 0.1); // never touches a board a person has started
        }
        void Watch()
        {
            if (G.Over) { New(true); return; }
            G.Auto = G.Helped = true; G.Paused = false; if (G.F.State != MineField.Fresh || G.F.Flags > 0) G.Whole = false; G.Brain = null; G.Step = null; held = hover = -1; Tell("SOLVER", "Reading the board"); Tick();
        }
        void Take() { Drop(); G.Auto = G.Paused = G.Whole = false; G.Step = null; if (!G.Over) Tell("YOURS", "The solver helped, so this board sets no best time"); Tick(); }
        void Pause() { G.Paused = !G.Paused; Tick(); Awake(now + 0.1); }
        void Speed() { speed = (speed + 1) % Speeds.Length; Host.Keep("mines.speed", speed); }

        /* ---- moves by a person ---- */
        void OpenAt(int i)
        {
            if (G.Over) return; MineField f = G.F; if (f.Num[i] < 0) { if (!f.Flag[i]) Scan(f.Open(i), i, 1); } else Scan(f.Chord(i), i, 1); Judge();
        }
        void FlagAt(int i) { if (!G.F.Mark(i)) return; Awake(now + 0.1); if (G.F.Flag[i]) Host.Fx.Lock(Inner(i), He.T.Accent, 0.28); }

        // The area uncovers distance by distance from the opened cell.
        void Scan(List<int> cells, int from, double fast)
        {
            if (cells.Count == 0) return; Game g = G; int far = cells.Max(k => g.F.Dist[k]); g.Beat = Math.Min(0.05, 0.6 / Math.Max(1, far)) / fast; g.From = from; g.Start = now; bool go = Lounge.Moves;
            foreach (int k in cells) g.At[k] = go ? now + g.F.Dist[k] * g.Beat : now - 9;
            if (go) { g.Wave = now + far * g.Beat; Awake(g.Wave + 0.5); } else Awake(now + 0.05);
        }
        void Judge()
        {
            Tick(); Game g = G; if (!g.Over || g.Told) return; bool go = Lounge.Moves, win = g.F.State == MineField.Won;
            g.Told = true; g.Step = null; g.Next = 5; g.End = go ? Math.Max(now, g.Wave) + (win ? 0.25 : 0.05) : now - 9; Awake(go ? g.End + 2.2 : now + 0.1); if (g.Whole && g.Auto) { played[level]++; if (win) won[level]++; }
            if (win)
            {
                double t = Math.Max(0.1, Math.Round(g.Time, 1)), best = Host.Num("mines.best." + level, 0); g.Record = !g.Helped && (best <= 0 || t < best); if (g.Record) Host.Keep("mines.best." + level, t);
                Tell("CLEAR", "All " + g.F.Mines + " mines found in " + Clock(t, true) + (g.Record ? ", your best time" : "")); if (!g.Auto) Host.Sfx("done"); return;
            }
            int wrong = 0; for (int i = 0; i < g.F.Num.Length; i++) if (g.F.Flag[i] && !g.F.MineAt(i)) wrong++;
            Tell("MINE", (g.Auto && g.LastRisk >= 0 ? "The " + Sweeper.Pct(g.LastRisk) + " risk hit" : "Hit") + " with " + g.F.Opened + " of " + g.F.Safe + " cells clear" + (wrong > 0 ? ", " + wrong + (wrong == 1 ? " flag was" : " flags were") + " wrong" : "")); if (!g.Auto) Host.Sfx("fail");
        }
        static string Clock(double t, bool fine) { int d = (int)Math.Round(t * 10), s = fine ? d / 10 : (int)t; return s / 60 + ":" + (s % 60).ToString("00") + (fine ? "." + d % 10 : ""); }

        /* ---- frames ---- */
        public override void Step(double dt)
        {
            if (away) return; if (fresh) { dt = Math.Min(dt, 0.016); fresh = false; } now += dt; Game g = G; // the first frame after a rest is long: do not skip the start of an effect
            if (hover >= 0 && !Host.Fake && CellAt(Host.Mouse) != hover) { hover = -1; Host.Invalidate(); }
            if (g.Over && now >= g.End && now < g.End + 2) Pop(g);
            if (!g.Auto || g.Paused) return;
            if (g.Over) { g.Next -= dt * Math.Min(2, Speeds[speed]); if (g.Next <= 0) New(true); return; }
            if (g.Step != null) { g.Phase += dt * Speeds[speed]; if (g.Phase >= Hold(g.Step) * g.Slow) Do(g); return; }
            if (job == null) { Ask(g); return; }
            if (!job.Done || now < g.Wave) return;
            MineStep s = job.Step; job = null; if (s == null) { Take(); Tell("SOLVER", "The solver stopped. The board is yours"); return; }
            Show(g, s);
        }
        static double Hold(MineStep s) { return s.Rule == "guess" ? 2.6 : s.Rule == "group" || s.Rule == "count" ? 1.5 : s.Rule == "first" ? 0.8 : 0.95; }
        void Ask(Game g)
        {
            if (g.Brain == null) g.Brain = new Sweeper { Near = g.Cursor }; Job j = job = new Job { Brain = g.Brain }; MineView v = g.F.View();
            ThreadPool.QueueUserWorkItem(delegate { try { j.Step = j.Brain.Think(v); } catch (Exception e) { Log.Write("mines: " + e.GetType().Name); } j.Done = true; });
        }
        static int Kind(MineStep s) { return s.Rule == "count" ? 2 : Array.IndexOf(Rules, s.Rule); }
        void Show(Game g, MineStep s)
        {
            g.Step = s; g.Phase = 0; g.Slow = Bot ? Math.Max(0.75, Games.Human(dice, 1)) : 1; g.LastRisk = s.Rule == "guess" ? s.Chance : -1; int k = Kind(s); if (k >= 0) g.By[k]++;
            Tell(k < 0 ? "START" : s.Rule == "count" ? "MINES LEFT" : RuleNames[k], s.Say);
        }
        void Do(Game g)
        {
            MineStep s = g.Step; g.Step = null; int at = s.Safe.Count > 0 ? s.Safe[0] : s.Mines[0]; if (g.Brain != null) g.Brain.Near = at; g.Cursor = at; if (s.Rule == "guess") g.Odds *= 1 - s.Chance;
            Scan(Sweeper.Act(g.F, s), at, Math.Max(1, Speeds[speed] / 2)); Judge();
        }

        /* ---- effects at the end ---- */
        bool Shock(Game g, int i) { int w = g.F.W, dx = i % w - g.F.Hit % w, dy = i / w - g.F.Hit / w; return now >= g.End + Math.Sqrt(dx * dx + dy * dy) * 0.03; }
        // The all-clear: a radar arm turns once around the board and closes each mine it passes.
        double Arm(Game g) { return He.Clamp((now - g.End) / 1.5) * 360; }
        bool Beam(Game g, int i) { double a = Math.Atan2(i / g.F.W - (g.F.H - 1) / 2.0, i % g.F.W - (g.F.W - 1) / 2.0) * 180 / Math.PI + 90; return now >= g.End && Arm(g) >= (a + 360) % 360; }
        void Pop(Game g)
        {
            bool win = g.F.State == MineField.Won;
            for (int i = 0; i < g.Popped.Length; i++)
            {
                if (g.Popped[i] || !g.F.MineAt(i) || !(win ? Beam(g, i) : Shock(g, i))) continue; g.Popped[i] = true; Rectangle r = Cell(i); double x = r.X + r.Width / 2.0, y = r.Y + r.Height / 2.0;
                if (win) Host.Fx.Lock(Inner(i), He.T.Accent, 0.6);
                else if (i != g.F.Hit) Host.Fx.Burst(x, y, g.F.Flag[i] ? He.T.Accent : He.T.Tension, 5, 110);
                else { Host.Fx.Burst(x, y, He.T.Tension, 90, 420); Host.Fx.Burst(x, y, He.T.Fg, 30, 260); }
            }
        }

        /* ---- input ---- */
        int Px1 { get { return Sizes[level][3]; } }
        Rectangle Board { get { MineField f = G.F; int c = Px1, w = f.W * c, h = f.H * c; return new Rectangle(R.X + 20 + (level == 2 ? 0 : (384 - w) / 2), R.Y + 46 + (384 - h) / 2, w, h); } }
        Rectangle Cell(int i) { Rectangle b = Board; int c = Px1; return new Rectangle(b.X + i % G.F.W * c, b.Y + i / G.F.W * c, c, c); }
        Rectangle Inner(int i) { Rectangle r = Cell(i); r.Inflate(-2, -2); return r; }
        int CellAt(Point p) { Rectangle b = Board; return b.Contains(p) ? (p.Y - b.Y) / Px1 * G.F.W + (p.X - b.X) / Px1 : -1; }

        public override void Press(Point p, MouseButtons b)
        {
            int i = CellAt(p); if (i < 0) return; keys = false; hover = i; if (G.Auto) { if (!G.Over) Take(); return; }
            G.Cursor = i; if (b == MouseButtons.Left) held = i; else if (b == MouseButtons.Right) FlagAt(i); else if (b == MouseButtons.Middle && G.F.Num[i] > 0) OpenAt(i);
        }
        public override void Drag(Point p) { int i = G.Auto ? -1 : CellAt(p); if (i != hover) { hover = i; keys = false; Host.Invalidate(); } }
        public override void Release(Point p, MouseButtons b) { if (b != MouseButtons.Left) return; int i = held; held = -1; if (i >= 0 && !G.Auto && CellAt(p) == i) OpenAt(i); }
        public override bool Key(Keys k)
        {
            if (k >= Keys.D1 && k <= Keys.D3) { Level(k - Keys.D1); return true; }
            if (k >= Keys.NumPad1 && k <= Keys.NumPad3) { Level(k - Keys.NumPad1); return true; }
            if (Host.Repeat && (k == Keys.Enter || k == Keys.Space || k == Keys.F || k == Keys.N || k == Keys.W || k == Keys.P || k == Keys.S)) return true;   // only the arrows may repeat
            if (k == Keys.N) { New(G.Auto); return true; }
            if (k == Keys.W) { if (G.Auto) Take(); else Watch(); return true; }
            if (G.Auto) { if (k == Keys.Space || k == Keys.P) { Pause(); return true; } if (k == Keys.S) { Speed(); return true; } }
            bool arrow = k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down, act = k == Keys.Enter || k == Keys.Space || k == Keys.F; if (!arrow && !act) return false;
            if (G.Auto) { if (!G.Over) Take(); keys = true; return true; }
            if (act && !keys && hover >= 0) G.Cursor = hover; keys = true; hover = -1; int w = G.F.W, h = G.F.H, x = G.Cursor % w, y = G.Cursor / w;
            if (k == Keys.Left) x = Math.Max(0, x - 1); else if (k == Keys.Right) x = Math.Min(w - 1, x + 1); else if (k == Keys.Up) y = Math.Max(0, y - 1); else if (k == Keys.Down) y = Math.Min(h - 1, y + 1);
            G.Cursor = y * w + x; if (k == Keys.F) FlagAt(G.Cursor); else if (act) OpenAt(G.Cursor); return true;
        }

        Rectangle LevelAt(int i) { int[] x = { 0, 78, 188 }, w = { 74, 106, 62 }; return new Rectangle(R.X + 16 + x[i], R.Y + 8, w[i], 28); }
        List<Hit> Buttons()
        {
            int y = R.Y + 443, r = R.X + 740; List<Hit> l = new List<Hit> { new Hit { R = new Rectangle(r - 88, R.Y + 9, 88, 26), Label = "NEW BOARD", Style = G.Over && !G.Auto ? 1 : 0, Do = delegate { New(G.Auto); } } };
            l.Add(new Hit { R = new Rectangle(r - 108, y, 108, 26), Label = G.Auto ? "TAKE OVER" : "WATCH SOLVER", Do = delegate { if (G.Auto) Take(); else Watch(); } });
            if (G.Auto) { l.Add(new Hit { R = new Rectangle(r - 182, y, 68, 26), Label = G.Paused ? "RESUME" : "PAUSE", Style = G.Paused ? 1 : 0, Do = Pause }); l.Add(new Hit { R = new Rectangle(r - 272, y, 84, 26), Label = "SPEED " + Speeds[speed] + "X", Do = Speed }); }
            return l;
        }
        public override void Auto() { if (!G.Auto) Watch(); else if (G.Paused) Pause(); }
        public override Rectangle Crop { get { return Rectangle.Inflate(Board, 10, 10); } }
        public override string Brief { get { return G.F.State == MineField.Won ? "Cleared in " + Clock(G.Time, true) : G.F.State == MineField.Lost ? "Hit a mine" : (G.F.Mines - G.F.Flags) + " mines left   " + Clock(G.Time, false); } }
        public override Hit Next { get { return G.Over && !G.Auto ? new Hit { Label = "NEW BOARD", Do = delegate { New(false); } } : G.Auto ? new Hit { Label = "TAKE OVER", Do = Take } : null; } }
        public override void Lay(List<Hit> hits) { if (Quarter) return; hits.AddRange(Buttons()); for (int i = 0; i < 3; i++) { int n = i; hits.Add(new Hit { R = LevelAt(i), Label = "mines" + i, Do = delegate { Level(n); } }); } }

        /* ---- drawing ---- */
        public override void Draw(Graphics g)
        {
            Skin t = He.T; Game m = G; Rectangle b = Board; bool lost = m.F.State == MineField.Lost && now >= m.End, clear = m.F.State == MineField.Won;
            if (Quarter) { He.Fill(g, t.Bg, R.X, R.Y, R.Width, R.Height); He.Box(g, Rectangle.Inflate(b, 1, 1), t.Bg, t.Border); Tiles(g, m, b); Above(g, m, b); He.Brackets(g, Rectangle.Inflate(b, 5, 5), lost ? t.Tension : clear || m.Auto ? t.Accent : t.Strong, 14); return; }
            for (int i = 0; i < 3; i++)
            {
                Rectangle r = LevelAt(i); bool on = i == level; He.Text(g, Levels[i], He.MonoB, on ? t.Fg : Host.Hot(Host.Find("mines" + i)) ? t.Accent : t.Fg3, r.X + (int)((r.Width - He.Width(Levels[i], He.MonoB)) / 2), r.Y + 6);
                He.Fill(g, on ? t.Accent : t.Border, r.X + 4, r.Bottom - 4, r.Width - 8, on ? 2 : 1);
            }
            int left = clear ? 0 : m.F.Mines - m.F.Flags; Read(g, "MINES", left.ToString(), left < 0 ? t.Tension : m.Step != null && m.Step.Rule == "count" ? t.Accent : t.Fg, 296); Read(g, "TIME", Clock(m.Time, false), t.Fg, 384);
            double best = Host.Num("mines.best." + level, 0); if (m.Auto) Read(g, "ODDS SO FAR", Sweeper.Pct(m.Odds), t.Fg, 474); else Read(g, "BEST", best > 0 ? Clock(best, true) : "none", m.Record ? t.Accent : best > 0 ? t.Fg : t.Fg3, 474);

            He.Box(g, Rectangle.Inflate(b, 1, 1), t.Bg, t.Border); Tiles(g, m, b); Above(g, m, b);
            He.Brackets(g, Rectangle.Inflate(b, 5, 5), lost ? t.Tension : clear || m.Auto ? t.Accent : t.Strong, 14); 
            if (level < 2)
            {
                Rectangle r = new Rectangle(R.X + 432, R.Y + 45, 308, 386); int k = PixelForm.K;
                string key = string.Join(" ", He.Key, k, r.X, r.Y, level, m.F.State, lost, m.F.Opened, m.F.Flags, m.Helped, m.Record, m.Step == null ? -1 : Kind(m.Step), string.Join(",", m.By), played[level], won[level], Host.Num("mines.best.0", 0), Host.Num("mines.best.1", 0), Host.Num("mines.best.2", 0));
                if (side == null || side.Width != r.Width * k) { if (side != null) side.Dispose(); side = new Bitmap(r.Width * k, r.Height * k, PixelFormat.Format32bppPArgb); sideKey = ""; }
                if (key != sideKey) { sideKey = key; using (Graphics x = Graphics.FromImage(side)) { x.Clear(t.Bg); x.ScaleTransform(k, k); x.TranslateTransform(-r.X, -r.Y); Px.Prep(x); Panel(x, m, r); } }
                Blit(g, side, r.X, r.Y, 0, side.Height);
            }

            foreach (Hit h in Buttons()) { Hit real = Host.Find(h.Label); Host.Btn(g, real != null && real.R == h.R && real.Style == h.Style ? real : h); }
            float cx = R.X + 20, room = m.Auto ? 436 : 598; double ms = Lounge.Moves ? (now - m.SayAt) * 1000 : 1e9;
            if (m.Tag != "") { He.Text(g, m.Tag, He.SmallB, m.F.State == MineField.Lost ? t.Tension : t.Accent, cx, R.Y + 449); float tw = He.Width(m.Tag, He.SmallB) + 10; cx += tw; room -= tw; }
            string say = m.Say + (m.Auto && m.Over ? ". Next in " + Math.Max(1, (int)Math.Ceiling(m.Next / Math.Min(2, Speeds[speed]))) : ""); He.Print(g, He.Fit(say, He.Prose, room), He.Prose, t.Fg2, t.Accent, cx, R.Y + 447, ms, 0, 200);
        }
        void Read(Graphics g, string label, string value, Color c, int x) { He.Text(g, label, He.Small, He.T.Fg3, R.X + x, R.Y + 15); He.Text(g, value, He.MonoB, c, R.X + x + He.Width(label, He.Small) + 7, R.Y + 14); }

        // Every tile lives in one picture and is painted again only when it looks different, so a huge area costs no more than a small one.
        Bitmap still, side; string sideKey = ""; int[] seen; string skin = ""; Font digits, risks; readonly Dictionary<string, PointF> middle = new Dictionary<string, PointF>();
        // Copies ready pixels one to one; letting GDI+ scale and blend them costs several times more.
        static void Blit(Graphics g, Bitmap b, int x, int y, int from, int rows)
        {
            int k = PixelForm.K; if (Math.Abs(Ink.Scale(g) - k) > 0.001) { g.DrawImage(b, new RectangleF(x, y, b.Width / (float)k, rows / (float)k), new RectangleF(0, from, b.Width, rows), GraphicsUnit.Pixel); return; }   // between two whole steps it has to be scaled
            GraphicsState st = g.Save(); using (Matrix m = g.Transform) { g.ResetTransform(); g.CompositingMode = CompositingMode.SourceCopy; g.DrawImage(b, new Rectangle((int)m.OffsetX + x * k, (int)m.OffsetY + y * k, b.Width, rows), 0, from, b.Width, rows, GraphicsUnit.Pixel); } g.Restore(st);
        }
        void Tiles(Graphics g, Game m, Rectangle b)
        {
            int c = Px1, k = PixelForm.K, n = m.F.Num.Length; string key = He.Key + level + "x" + k;
            if (still == null || key != skin)
            {
                if (still != null) still.Dispose(); still = new Bitmap(b.Width * k, b.Height * k, PixelFormat.Format32bppPArgb); seen = new int[n]; for (int i = 0; i < n; i++) seen[i] = -1; skin = key; middle.Clear();
                if (digits != null) { digits.Dispose(); risks.Dispose(); } digits = new Font(He.MonoB.FontFamily, c > 30 ? 22 : 14, He.MonoB.Style, GraphicsUnit.Pixel); risks = new Font(He.Mono.FontFamily, c > 30 ? 14 : 11, He.Mono.Style, GraphicsUnit.Pixel);
            }
            Graphics s = null;
            for (int i = 0; i < n; i++)
            {
                int look = Look(m, i); if (look == seen[i]) continue; seen[i] = look; if (s == null) { s = Graphics.FromImage(still); if (k != 1) s.ScaleTransform(k, k); Px.Prep(s); }
                Paint(s, look, new Rectangle(i % m.F.W * c, i / m.F.W * c, c, c));
            }
            if (s != null) s.Dispose();
            double torn = m.F.State == MineField.Lost ? (now - m.End) / 0.5 : 1;
            if (torn < 0 || torn >= 1) { Blit(g, still, b.X, b.Y, 0, still.Height); return; }
            // The hit tears the picture into lines, strongest beside the mine, and it finds itself again.
            GraphicsState st = g.Save(); g.SetClip(b, CombineMode.Intersect); int hy = m.F.Hit / m.F.W * c + c / 2;
            for (int y = 0, h; y < b.Height; y += h)
            {
                int dx = Torn(torn, y, hy); h = 6; while (y + h < b.Height && Torn(torn, y + h, hy) == dx) h += 6; h = Math.Min(h, b.Height - y); Blit(g, still, b.X + dx, b.Y + y, y * k, h * k);
            }
            g.Restore(st);
        }
        int Torn(double u, int y, int hy) { return (int)((1 - u) * (1 - u) * 34 * Math.Exp(-Math.Abs(y - hy) / 90.0) * Math.Sin(y * 12.9898 + Math.Floor(now * 30) * 4.1)); }
        // One number says how a tile looks: a state, or 10 + the number + 100 per flag around it, + 1000 when dimmed; a risk is 100000 + percent, + 1000 for the lowest.
        const int Closed = 0, Flagged = 1, Bomb = 2, HitBomb = 3, Wrong = 4, Found = 5, Clear = 6, Dark = 7, Number = 10, Dim = 1000, Risky = 100000;
        int Look(Game m, int i)
        {
            MineField f = m.F; int n = f.Num[i]; bool open = n >= 0 && now >= m.At[i]; int num = open ? Number + n + 100 * (n > 0 ? f.FlagsNear(i) : 0) : 0;
            if (f.State == MineField.Lost && now >= m.End && Shock(m, i)) return f.MineAt(i) ? i == f.Hit ? HitBomb : f.Flag[i] ? Found : Bomb : f.Flag[i] ? Wrong : open ? num + Dim : Dark;
            if (f.State == MineField.Won && Beam(m, i)) return f.MineAt(i) ? Clear : num + Dim;
            if (open) return num; MineStep s = m.Step;
            if (s != null && s.Risk != null && s.Risk[i] >= 0 && s.Risk[i] < 1)
            {
                double d = Math.Max(Math.Abs(i % f.W - s.Pick % f.W), Math.Abs(i / f.W - s.Pick / f.W)), risk = s.Risk[i];
                if (!Lounge.Moves || m.Phase >= 0.1 + d * 0.03) return Risky + (risk <= s.Chance + 1e-9 ? 1000 : 0) + (risk < 0.01 ? 0 : Math.Min(99, (int)Math.Round(risk * 100)));
            }
            return f.Flag[i] ? Flagged : Closed;
        }
        void Paint(Graphics g, int look, Rectangle r)
        {
            Skin t = He.T; float u = r.Width / 24f; He.Fill(g, t.Bg, r.X, r.Y, r.Width, r.Height);
            if (look >= Number && look < Risky)
            {
                bool dim = look >= Dim; look %= Dim; int n = look % 100 - Number, flags = look / 100; He.Fill(g, t.Border, r.Right - 1, r.Y, 1, r.Height); He.Fill(g, t.Border, r.X, r.Bottom - 1, r.Width, 1); if (n <= 0) return;
                Color c = flags > n ? t.Tension : dim ? He.Mix(t.Bg, Shade(n), 0.45) : flags == n ? He.Mix(t.Bg, Shade(n), 0.6) : Shade(n);
                bool roomy = r.Width > 30; Middle(g, n.ToString(), digits, c, r, roomy ? -2 : 0); if (!roomy) return;
                for (int i = 0; i < n; i++) He.Fill(g, i < flags && !dim ? t.Accent : t.Strong, r.X + (r.Width - n * 4 + 2) / 2 + i * 4, r.Bottom - 8, 2, 2); // one mark per mine, lit when it is flagged
                return;
            }
            Rectangle q = new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2); bool hit = look == HitBomb, dark = look == Dark || look == Bomb || look == Wrong || look == Found;
            if (look >= Risky) { int p = look % 1000; bool low = look % 10000 >= 1000; He.Box(g, q, low ? He.Mix(t.Surface, t.Accent, 0.22) : He.Mix(t.Surface, t.Strong, 0.25 + p / 130.0), low ? t.Accent : t.Border); Middle(g, p == 0 ? "<1" : p.ToString(), risks, low ? t.Fg : t.Fg2, r, 0); return; }
            Color face = hit ? t.Tension : dark ? t.Surface : look == Clear ? He.Mix(t.Surface, t.Accent, 0.16) : He.Mix(t.Focus, t.Strong, 0.5), rim = hit ? t.Tension : dark ? t.Border : look == Clear ? He.Mix(t.Surface, t.Accent, 0.6) : He.Mix(t.Strong, t.Fg3, 0.35);
            He.Box(g, q, face, rim); if (look == Closed || look == Flagged) He.Fill(g, He.Mix(rim, t.Fg2, 0.35), q.X + 2, q.Y, q.Width - 4, 1);
            if (look == Flagged || look == Clear) Pennant(g, r, t.Accent, t.Fg2, u);
            if (look == Bomb) Ball(g, r, t.Fg2, t.Surface, u); if (look == HitBomb) Ball(g, r, t.Invert, t.Tension, u);
            if (look == Found) { Ball(g, r, t.Fg3, t.Surface, u); He.Brackets(g, Rectangle.Inflate(q, -1, -1), t.Accent, (int)(5 * u)); }
            if (look == Wrong) { Pennant(g, r, t.Fg3, t.Fg3, u); g.SmoothingMode = SmoothingMode.AntiAlias; using (Pen p = new Pen(t.Tension, 1.8f * u)) { float a = 5 * u; g.DrawLine(p, r.X + a, r.Y + a, r.Right - a, r.Bottom - a); g.DrawLine(p, r.Right - a, r.Y + a, r.X + a, r.Bottom - a); } g.SmoothingMode = SmoothingMode.None; }
        }
        static Color Shade(int n) { Skin t = He.T; return n == 1 ? He.Mix(t.Fg3, t.Fg2, 0.4) : n == 2 ? t.Fg : n == 3 ? t.Accent : n == 4 ? t.Inflow : He.Mix(t.Accent, t.Fg, 0.5); }
        void Middle(Graphics g, string s, Font f, Color c, Rectangle r, float dy)
        {
            string key = s + f.Size; PointF o;
            if (!middle.TryGetValue(key, out o)) using (Bitmap b = new Bitmap(64, 64)) using (Graphics x = Graphics.FromImage(b)) // the font's own box is off centre, so look at the drawn pixels
            {
                Px.Prep(x); x.Clear(Color.Black); He.Text(x, s, f, Color.White, 16, 16); int l = 64, t = 64, e = 0, u = 0;
                for (int i = 0; i < 64; i++) for (int k = 0; k < 64; k++) if (b.GetPixel(i, k).R > 90) { l = Math.Min(l, i); e = Math.Max(e, i + 1); t = Math.Min(t, k); u = Math.Max(u, k + 1); }
                middle[key] = o = new PointF((l + e) / 2f - 16, (t + u) / 2f - 16);
            }
            He.Text(g, s, f, c, (float)Math.Round(r.X + r.Width / 2f - o.X), (float)Math.Round(r.Y + r.Height / 2f - o.Y + dy));
        }
        static void Pennant(Graphics g, Rectangle r, Color c, Color pole, float u)
        {
            float x = r.X + r.Width / 2 - 4 * u, y = r.Y + r.Height / 2 - 7 * u, thin = Math.Max(1, (int)(1.5f * u)); He.Fill(g, pole, x, y, thin, 14 * u); He.Fill(g, pole, x - 2 * u, y + 13 * u, 6 * u, thin);
            g.SmoothingMode = SmoothingMode.AntiAlias; using (SolidBrush b = new SolidBrush(c)) g.FillPolygon(b, new[] { new PointF(x + 1.5f * u, y), new PointF(x + 10.5f * u, y + 4 * u), new PointF(x + 1.5f * u, y + 8 * u) }); g.SmoothingMode = SmoothingMode.None;
        }
        static void Ball(Graphics g, Rectangle r, Color c, Color eye, float u)
        {
            float x = r.X + r.Width / 2f, y = r.Y + r.Height / 2f; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen p = new Pen(c, 1.4f * u)) for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; float o = (i % 2 == 0 ? 7.5f : 6.5f) * u; g.DrawLine(p, x, y, x + (float)Math.Cos(a) * o, y + (float)Math.Sin(a) * o); }
            using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, x - 4.6f * u, y - 4.6f * u, 9.2f * u, 9.2f * u); using (SolidBrush b = new SolidBrush(eye)) g.FillEllipse(b, x - 1.6f * u, y - 1.6f * u, 3.2f * u, 3.2f * u); g.SmoothingMode = SmoothingMode.None;
        }

        // What moves above the tiles: the scan, the pointer, the proof and the radar arm.
        void Above(Graphics g, Game m, Rectangle b)
        {
            Skin t = He.T; int c = Px1; GraphicsState st = g.Save(); g.SetClip(b, CombineMode.Intersect);
            if (now < m.Wave + 0.5)
            {
                SolidBrush[] glow = new SolidBrush[10]; for (int i = 0; i < 10; i++) glow[i] = new SolidBrush(He.A(t.Accent, 0.62 * (i + 1) * (i + 1) / 100.0));
                for (int i = 0; i < m.At.Length; i++) { double age = now - m.At[i]; if (m.F.Num[i] < 0 || age < 0 || age >= 0.4) continue; g.FillRectangle(glow[Math.Min(9, (int)((1 - age / 0.4) * 10))], b.X + i % m.F.W * c, b.Y + i / m.F.W * c, c - 1, c - 1); }
                foreach (SolidBrush s in glow) s.Dispose();
                double ring = (now - m.Start) / m.Beat, far = (m.Wave - m.Start) / m.Beat; // the frame is exactly as many cells out as the scan has reached
                if (far > 2 && ring >= 0 && ring < far + 3) { Rectangle r = Cell(m.From); int d = (int)(ring * c); r.Inflate(d, d); He.Brackets(g, r, He.A(t.Accent, 0.9 * He.Clamp((far + 3 - ring) / 3)), Math.Max(8, r.Width / 5)); }
            }
            if (!m.Over && !m.Auto)
            {
                int at = keys ? m.Cursor : hover;
                if (held >= 0 && held == hover) foreach (int k in m.F.Num[held] < 0 ? new[] { held } : m.F.Near(held)) if (m.F.Num[k] < 0 && !m.F.Flag[k]) { Rectangle r = Cell(k); He.Fill(g, He.A(t.Bg, 0.6), r.X + 1, r.Y + 1, c - 2, c - 2); }
                if (at >= 0) { Rectangle r = Cell(at); if (m.F.Num[at] < 0) He.Fill(g, He.A(t.Accent, 0.12), r.X + 1, r.Y + 1, c - 2, c - 2); if (keys || m.F.Num[at] < 0 || m.F.CanChord(at)) He.Brackets(g, r, t.Accent, Math.Max(6, c / 4)); }
            }
            if (m.Step != null) Proof(g, m, m.Step, c);
            if (m.F.State == MineField.Lost && now >= m.End && now < m.End + 1.2)
            {
                // The outer ring is the front that lays the mines bare, the inner one follows it.
                Rectangle h = Cell(m.F.Hit); float cx = h.X + c / 2f, cy = h.Y + c / 2f; double gone = now - m.End; g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < 2; i++) { float r = (float)((gone - i * 0.12) / 0.03 * c); if (r <= 1) continue; using (Pen p = new Pen(He.A(i == 0 ? t.Tension : t.Fg2, 1 - gone / 1.2), i == 0 ? 2.4f : 1.2f)) g.DrawEllipse(p, cx - r, cy - r, 2 * r, 2 * r); }
                g.SmoothingMode = SmoothingMode.None;
            }
            if (m.F.State == MineField.Won && now >= m.End && now < m.End + 1.75)
            {
                float a = (float)Arm(m) - 90, cx = b.X + b.Width / 2f, cy = b.Y + b.Height / 2f, r = (float)Math.Sqrt(b.Width * b.Width + b.Height * b.Height) / 2; double fade = He.Clamp((m.End + 1.75 - now) / 0.25);
                for (int i = 0; i < 6; i++) { float to = a - i * 9, len = Math.Min(9, to + 90); if (len > 0) using (SolidBrush s = new SolidBrush(He.A(t.Accent, (0.36 - i * 0.06) * fade))) g.FillPie(s, cx - r, cy - r, 2 * r, 2 * r, to - len, len); }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (Pen p = new Pen(He.A(t.Accent, fade), 1.6f)) g.DrawLine(p, cx, cy, cx + (float)Math.Cos(a * Math.PI / 180) * r, cy + (float)Math.Sin(a * Math.PI / 180) * r); g.SmoothingMode = SmoothingMode.None;
            }
            g.Restore(st);
        }
        // First the numbers light up, then lines run to the cells they decide, then the cells lock.
        void Proof(Graphics g, Game m, MineStep s, int c)
        {
            Skin t = He.T; double p = Lounge.Moves ? m.Phase : 9, late = s.Rule == "guess" ? 1.3 : s.Rule == "group" ? 0.7 : 0.45;
            foreach (int i in s.Why) { Rectangle r = Cell(i); double u = He.Clamp(p / 0.25); He.Fill(g, He.Mix(t.Bg, t.Accent, 0.24 * u), r.X, r.Y, c - 1, c - 1); if (m.F.Num[i] > 0) Middle(g, m.F.Num[i].ToString(), digits, t.Fg, r, c > 30 ? -2 : 0); Close(g, r, He.A(t.Accent, u), p / 0.35); }
            if (s.Why.Count > 0 && p > 0.2)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; float u = 0.4f + 0.4f * (float)He.Quart((p - 0.2) / (late - 0.1));
                using (Pen w = new Pen(He.A(t.Accent, 0.75), Math.Max(1.2f, c / 20f))) foreach (int i in s.Why) foreach (int k in m.F.Near(i)) if (s.Safe.Contains(k) || s.Mines.Contains(k)) { Rectangle a = Cell(i), z = Cell(k); float dx = z.X - a.X, dy = z.Y - a.Y, x = a.X + c / 2f, y = a.Y + c / 2f; g.DrawLine(w, x + dx * 0.4f, y + dy * 0.4f, x + dx * u, y + dy * u); }
                g.SmoothingMode = SmoothingMode.None;
            }
            if (p < late) return; double q = He.Clamp((p - late) / 0.2);
            foreach (int i in s.Safe) { Rectangle r = Cell(i); He.Fill(g, He.A(t.Accent, (s.Risk == null ? 0.42 : 0.2) * q), r.X + 1, r.Y + 1, c - 2, c - 2); Close(g, r, t.Accent, (p - late) / 0.3); }
            foreach (int i in s.Mines) { if (m.F.Flag[i]) continue; Rectangle r = Cell(i); Pennant(g, r, He.A(t.Fg, q), He.A(t.Fg, q), c / 24f); Close(g, r, t.Fg, (p - late) / 0.3); }
        }
        static void Close(Graphics g, Rectangle r, Color c, double u) { int d = (int)Math.Round(9 * (1 - He.Quart(u))); r = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1); r.Inflate(d, d); He.Brackets(g, r, c, Math.Max(6, r.Width / 4)); }

        // Beside the two smaller boards: how far it is, and either the best times or how the solver got here.
        void Panel(Graphics g, Game m, Rectangle r)
        {
            Skin t = He.T; He.Box(g, r, t.Surface, t.Border); float cx = r.X + r.Width / 2f, cy = r.Y + 104; int marks = m.F.State == MineField.Won ? m.F.Mines : m.F.Flags; double done = m.F.Opened / (double)m.F.Safe, flags = He.Clamp(marks / (double)m.F.Mines);
            Color hot = m.F.State == MineField.Lost && now >= m.End ? t.Tension : t.Accent; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen dim = new Pen(t.Strong, 1)) using (Pen lit = new Pen(hot, 1.6f)) for (int i = 0; i < 72; i++) { double a = (i * 5 - 90) * Math.PI / 180; float x = (float)Math.Cos(a), y = (float)Math.Sin(a), n = i % 18 == 0 ? 68 : 73; g.DrawLine(i < Math.Round(done * 72) ? lit : dim, cx + x * n, cy + y * n, cx + x * 82, cy + y * 82); }
            using (Pen p = new Pen(t.Border, 3)) g.DrawEllipse(p, cx - 58, cy - 58, 116, 116); if (flags > 0) using (Pen p = new Pen(t.Fg2, 3)) g.DrawArc(p, cx - 58, cy - 58, 116, 116, -90, (float)(flags * 360));
            g.SmoothingMode = SmoothingMode.None; string pct = (int)(done * 100) + "%"; He.Text(g, pct, He.Title, t.Fg, cx - He.Width(pct, He.Title) / 2, cy - 20); He.Text(g, "CLEARED", He.Small, t.Fg3, cx - He.Width("CLEARED", He.Small) / 2, cy + 4);
            Pair(g, r, 198, "Safe cells opened", m.F.Opened + " / " + m.F.Safe, t.Fg); Pair(g, r, 218, "Flags set", marks + " / " + m.F.Mines, marks > m.F.Mines ? t.Tension : t.Fg); He.Fill(g, t.Border, r.X + 14, r.Y + 244, r.Width - 28, 1);
            if (!m.Helped)
            {
                He.Text(g, "BEST TIMES", He.SmallB, t.Accent, r.X + 14, r.Y + 255);
                for (int i = 0; i < 3; i++) { double best = Host.Num("mines.best." + i, 0); Pair(g, r, 278 + i * 20, Levels[i].Substring(0, 1) + Levels[i].Substring(1).ToLowerInvariant(), best > 0 ? Clock(best, true) : "none", i == level && m.Record ? t.Accent : best > 0 ? t.Fg : t.Fg3); }
                He.Text(g, "Only boards cleared without the solver", He.Small, t.Fg3, r.X + 14, r.Y + 352); return;
            }
            He.Text(g, "DECIDED BY", He.SmallB, t.Accent, r.X + 14, r.Y + 255); int top = Math.Max(1, m.By.Max()), at = m.Step == null ? -1 : Kind(m.Step);
            for (int i = 0; i < 4; i++)
            {
                int y = r.Y + 278 + i * 18; string v = m.By[i].ToString(); bool on = i == at; He.Text(g, RuleNames[i], He.Small, on ? t.Fg : t.Fg3, r.X + 14, y);
                for (int k = 0; k * 3 < 140.0 * m.By[i] / top; k++) He.Fill(g, on ? t.Accent : t.Fg3, r.X + 108 + k * 3, y + 4, 1, 7); He.Text(g, v, He.Small, on ? t.Fg : t.Fg2, r.Right - 14 - He.Width(v, He.Small), y);
            }
            Pair(g, r, 357, "Boards the solver won", played[level] == 0 ? "none finished" : won[level] + " / " + played[level], played[level] == 0 ? t.Fg3 : t.Fg);
        }
        static void Pair(Graphics g, Rectangle r, int y, string label, string value, Color c) { He.Text(g, label, He.Prose, He.T.Fg2, r.X + 14, r.Y + y); He.Text(g, value, He.Mono, c, r.Right - 14 - He.Width(value, He.Mono), r.Y + y + 1); }

        /* ---- pictures: fresh play over scan one two group guess expert loss tear win beam watchloss, "9" or "30" in front for the other sizes ---- */
        // Only the best times are invented. Every board is a real one that the solver played up to that point.
        public override void Demo(string state)
        {
            now = 100; loaded = true; level = 1; if (state.StartsWith("30")) { level = 2; state = state.Substring(2); } else if (state.StartsWith("9")) { level = 0; state = state.Substring(1); } else if (state == "fresh") level = 0;
            Host.Keep("mines.best.0", 41.3); Host.Keep("mines.best.1", 188.6); if (state == "fresh") { hover = 40; return; }
            bool scan = state == "scan", win = state == "win" || state == "beam", loss = state == "loss" || state == "tear", watch = state == "watchloss", rule = Rules.Contains(state);
            for (int seed = 1; ; seed++)
            {
                Game g = games[level] = Make(level, seed); Sweeper brain = new Sweeper(); MineStep s = null; bool stop = false; int n = 0, half = g.F.Safe / 2;
                while (!g.Over)
                {
                    s = brain.Think(g.F.View());
                    stop = scan || rule && s.Rule == state && g.F.Opened > half * 0.8 && (state != "two" || s.Safe.Count > 0 && s.Mines.Count > 0) || win && s.Rule != "guess" && g.F.Opened + s.Safe.Count >= g.F.Safe || (state == "play" || state == "over") && g.F.Opened > half * 1.1; if (stop) break;
                    int k = Kind(s); if (k >= 0) g.By[k]++; if (k == 3) { g.Odds *= 1 - s.Chance; g.LastRisk = s.Chance; } brain.Near = s.Safe.Count > 0 ? s.Safe[0] : s.Mines[0]; Sweeper.Act(g.F, s); n++;
                }
                g.Base = 3 + n * 0.9; if (loss || watch ? g.F.State != MineField.Lost || g.F.Opened < half || g.F.Opened > half * 1.7 : !stop) continue;
                if (scan) { List<int> cells = g.F.Open(s.Pick); if (cells.Count < g.F.Safe / 4) continue; Scan(cells, s.Pick, 1); Run((g.Wave - now) * 0.62); return; }
                if (rule) { g.Auto = g.Helped = g.Paused = true; played[level] = 7; won[level] = 5; Show(g, s); g.Phase = 2.2; now += 1; return; }
                if (watch) { g.Auto = g.Helped = true; Judge(); Run(3); return; }
                if (loss) { int w = 0; for (int i = 0; i < g.F.Num.Length && w < 2; i++) if (g.F.Num[i] < 0 && !g.F.Flag[i] && !g.F.MineAt(i)) { g.F.Flag[i] = true; g.F.Flags++; w++; } Judge(); Run(state == "tear" ? 0.24 : 3); return; }
                if (win) { Host.Keep("mines.best." + level, 0); Scan(Sweeper.Act(g.F, s), s.Safe[0], 1); Judge(); Run(state == "beam" ? 1.3 : 3); return; }
                g.Tag = ""; g.Say = "Click a number to clear around it once its mines are flagged"; if (state == "over") for (int i = 0; g.F.Flags < g.F.Mines + 3; i++) if (g.F.Num[i] < 0 && !g.F.Flag[i]) g.F.Mark(i);
                hover = Enumerable.Range(0, g.F.Num.Length).FirstOrDefault(i => g.F.CanChord(i)); if (!g.F.CanChord(hover)) hover = Array.FindIndex(g.F.Num, x => x < 0); return;
            }
        }
        void Run(double seconds) { for (double t = 0; t < seconds; t += 0.015) { Step(0.015); Host.Fx.Step(0.015); } }

        /* ---- tests ---- */
        public static void Tests(Action<string, bool> Is)
        {
            // rules
            bool area = true, right = true;
            for (int seed = 0; seed < 300; seed++)
            {
                int[] z = Sizes[seed % 3]; MineField f = new MineField(z[0], z[1], z[2], seed); int at = seed * 7919 % (z[0] * z[1]); f.Open(at); if (f.Num[at] != 0 || f.Opened < 4 || f.State == MineField.Lost) area = false;
                f.State = MineField.Lost; if (Enumerable.Range(0, z[0] * z[1]).Count(i => f.MineAt(i)) != z[2]) right = false;
            }
            Is("mines: the first click is safe and opens an area", area); Is("mines: every board has the right number of mines", right);
            MineField a = new MineField("*...", "....", "...*"); a.Open(5); Is("mines: numbers", a.Num[5] == 1 && a.Opened == 1); Is("mines: a number without its flags opens nothing", a.Chord(5).Count == 0 && a.Opened == 1);
            a.Mark(0); a.Chord(5); Is("mines: a satisfied number opens its neighbours", a.Num[1] == 1 && a.Num[2] == 0 && a.State == MineField.Won);
            a = new MineField("*...", "....", "...*"); a.Open(5); a.Mark(1); a.Chord(5); Is("mines: clearing around a wrong flag loses", a.State == MineField.Lost && a.Hit == 0);
            a = new MineField("*...", "....", "...."); a.Mark(0); a.Open(0); Is("mines: a flag protects its cell", a.State == MineField.Fresh); a.Mark(1); a.Mark(2); Is("mines: more flags than mines", a.Flags == 3 && a.Mines - a.Flags == -2);
            a = new MineField(Enumerable.Range(0, 16).Select(y => (y == 0 ? "*" : ".") + new string('.', 29)).ToArray()); Stopwatch watch = Stopwatch.StartNew(); a.Open(479); Is("mines: a board-wide area opens at once", a.State == MineField.Won && a.Opened == 479 && watch.ElapsedMilliseconds < 50);
            bool secret = false; try { new MineField(9, 9, 10, 1).MineAt(3); } catch (InvalidOperationException) { secret = true; } Is("mines: positions stay secret during play", secret);

            // the solver gets the view and nothing else
            BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            Is("mines: the view holds only numbers, flags and sizes", typeof(MineView).GetFields(any).Select(x => x.Name).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(new[] { "H", "Mines", "W", "flag", "num" }));
            Is("mines: the solver takes a view and keeps no board", !typeof(Sweeper).GetFields(any).Any(x => x.FieldType == typeof(MineField)) && typeof(Sweeper).GetMethod("Think").GetParameters().Single().ParameterType == typeof(MineView));

            // deductions
            MineStep s = new Sweeper().Think(Seen(1, "1?", "11")); Is("mines: one number", s.Rule == "one" && s.Mines.SequenceEqual(new[] { 1 }) && s.Why.SequenceEqual(new[] { 0 }));
            s = new Sweeper().Think(Seen(2, "???", "121", "000")); Is("mines: two numbers find the mine of 1-2-1", s.Rule == "two" && s.Mines.Count == 1 && s.Mines[0] != 1 && s.Why.Count == 2);
            s = new Sweeper().Think(Seen(1, "???", "11?")); Is("mines: two numbers clear what they do not share", s.Rule == "two" && s.Safe.SequenceEqual(new[] { 2, 5 }));
            s = new Sweeper().Think(Seen(2, "1???", "????")); Is("mines: the mines left weigh in on a guess", s.Rule == "guess" && Math.Abs(s.Risk[1] - 1 / 3.0) < 1e-9 && Math.Abs(s.Risk[2] - 0.25) < 1e-9 && s.Chance == s.Risk[s.Pick]);
            s = new Sweeper().Think(Seen(1, "1???", "????")); Is("mines: with all mines placed the rest is safe", s.Rule == "count" && s.Safe.OrderBy(i => i).SequenceEqual(new[] { 2, 3, 6, 7 }));
            a = new MineField("*...", "....", "...."); a.Mark(1); a.Mark(6); Sweeper brain = new Sweeper(); for (int i = 0; i < 40 && a.State < MineField.Won; i++) Sweeper.Act(a, brain.Think(a.View())); Is("mines: wrong flags do not mislead the solver", a.State == MineField.Won);

            // against brute force
            bool exact = true, sure = true; int guesses = 0, groups = 0, compared = 0;
            for (int seed = 0; seed < 250; seed++)
            {
                MineField f = new MineField(5, 5, 5 + seed % 4, seed); brain = new Sweeper();
                while (f.State < MineField.Won)
                {
                    MineView v = f.View(); s = brain.Think(v); double[] real = s.Rule == "first" ? null : Brute(v);
                    if (real != null)
                    {
                        compared++; if (s.Rule == "group" || s.Rule == "count") groups++; if (s.Rule == "guess") { guesses++; for (int i = 0; i < 25; i++) if (v.Num(i) < 0 && Math.Abs(real[i] - s.Risk[i]) > 1e-9) exact = false; if (real.Where((x, i) => v.Num(i) < 0).Min() < s.Chance - 1e-9 || s.Chance <= 0) exact = false; }
                        else if (s.Safe.Any(i => real[i] > 0) || s.Mines.Any(i => real[i] < 1)) sure = false;
                    }
                    Sweeper.Act(f, s);
                }
            }
            Is("mines: risks equal brute force on " + guesses + " guesses, and none was needless", exact && guesses > 20); Is("mines: " + compared + " steps checked by brute force, " + groups + " by group: every certainty is true", sure && groups > 5);
            bool honest = true; int wins = 0;
            for (int seed = 0; seed < 60; seed++) { MineField f = new MineField(16, 16, 40, 5000 + seed); brain = new Sweeper(); while (f.State < MineField.Won) { s = brain.Think(f.View()); Sweeper.Act(f, s); } if (f.State == MineField.Won) wins++; else if (s.Rule != "guess") honest = false; }
            Is("mines: it loses only on guesses, " + wins + " of 60 intermediate boards won", honest && wins > 36);
            bool alive = true; int roughs = 0;
            for (int seed = 0; seed < 8; seed++) { MineField f = new MineField(16, 16, 40, seed); brain = new Sweeper { Budget = 3 }; while (f.State < MineField.Won && alive) { s = brain.Think(f.View()); if (s.Rough) roughs++; int before = f.Opened + f.Flags; Sweeper.Act(f, s); if (f.State == MineField.Lost ? s.Rule != "guess" : f.Opened + f.Flags == before) alive = false; } }
            Is("mines: over the counting limit it plays on and says it estimates", alive && roughs > 0);
            PageTests(Is);
        }
        static MineView Seen(int mines, params string[] rows) { sbyte[] n = string.Concat(rows).Select(ch => ch == '?' ? (sbyte)-1 : (sbyte)(ch - '0')).ToArray(); return new MineView(rows[0].Length, rows.Length, mines, n, new bool[n.Length]); }
        static double[] Brute(MineView v)
        {
            int n = v.W * v.H; int[][] near = MineField.Around(v.W, v.H); List<int> shut = Enumerable.Range(0, n).Where(i => v.Num(i) < 0).ToList(), nums = Enumerable.Range(0, n).Where(i => v.Num(i) >= 0).ToList(); if (shut.Count > 16) return null;
            double[] hit = new double[n]; double all = 0; int[] mask = nums.Select(i => near[i].Sum(k => v.Num(k) < 0 ? 1 << shut.IndexOf(k) : 0)).ToArray();
            for (int m = 0; m < 1 << shut.Count; m++) { if (Bits(m) != v.Mines) continue; bool ok = true; for (int j = 0; j < mask.Length && ok; j++) ok = Bits(m & mask[j]) == v.Num(nums[j]); if (!ok) continue; all++; for (int j = 0; j < shut.Count; j++) if ((m >> j & 1) != 0) hit[shut[j]]++; }
            return hit.Select(h => h / all).ToArray();
        }
        static int Bits(int m) { int n = 0; while (m != 0) { m &= m - 1; n++; } return n; }

        static void PageTests(Action<string, bool> Is)
        {
            using (Lounge l = new Lounge(true))
            {
                Mines m = (Mines)l.Modes.First(x => x is Mines); m.Enter(); string blank = new string('.', 9); Func<Game> two = () => m.Wrap(new MineField("*........", blank, blank, blank, blank, blank, blank, blank, "........*")); m.level = 0; m.games[0] = two();
                Action<int, MouseButtons> click = (i, b) => { Rectangle r = m.Cell(i); Point p = new Point(r.X + 5, r.Y + 5); m.Press(p, b); m.Release(p, b); }; Stopwatch w = new Stopwatch();
                Action<Func<bool>> until = done => { w.Restart(); while (!done() && w.ElapsedMilliseconds < 5000) { m.Step(0.05); Thread.Sleep(1); } };
                click(10, MouseButtons.Left); Is("mines: a click opens and starts the time", m.G.F.Num[10] == 1 && m.G.Clock.IsRunning); click(0, MouseButtons.Right); Is("mines: a right click flags", m.G.F.Flag[0]);
                Game g = m.G; m.Leave(); double t = g.Time; Thread.Sleep(30); m.Step(0.1); Is("mines: another tab stops the time and keeps the board", g.Time == t && m.G == g && g.F.Num[10] == 1); m.Enter(); Is("mines: coming back goes on", g.Clock.IsRunning);
                m.Key(Keys.D3); Is("mines: a change of size parks the board", m.level == 2 && !g.Clock.IsRunning); m.Key(Keys.D1); Is("mines: and brings it back", m.G == g && g.Clock.IsRunning);
                click(10, MouseButtons.Left); Is("mines: a win alone sets the best time and stops the time", g.F.State == MineField.Won && g.Record && l.Num("mines.best.0", 0) > 0 && !g.Clock.IsRunning);
                l.Keep("mines.best.0", 0); m.games[0] = two(); m.G.Cursor = 20; m.Key(Keys.Up); m.Key(Keys.Left); Is("mines: arrows move", m.G.Cursor == 10); m.Key(Keys.Enter); m.Key(Keys.Up); m.Key(Keys.Left); m.Key(Keys.F); Is("mines: keys open and flag", m.G.F.Num[10] == 1 && m.G.F.Flag[0]);
                m.Key(Keys.W); m.Key(Keys.Space); Is("mines: pause stops the time", m.G.Auto && m.G.Paused && !m.G.Clock.IsRunning); int open = m.G.F.Opened; for (int i = 0; i < 40; i++) m.Step(0.1); Is("mines: nothing moves while paused", m.G.F.Opened == open && m.job == null); m.Key(Keys.Space);
                m.speed = 3; until(() => m.G.Over); Is("mines: a win with help earns no best time", m.G.F.State == MineField.Won && l.Num("mines.best.0", 0) == 0 && m.played[0] == 0);
                m.New(true); until(() => m.G.F.Opened > 0); if (!m.G.Over) { click(3, MouseButtons.Left); Is("mines: a click takes over", !m.G.Auto && m.G.Helped && !m.G.Whole); }
                m.New(true); until(() => m.job != null); m.Leave(); Is("mines: leaving drops the solver's work", m.job == null); m.Enter(); until(() => m.G.F.Opened > 0); Is("mines: and it starts again", m.G.F.Opened > 0);
                m.Key(Keys.W); m.New(false); Is("mines: a new board is free of the solver", !m.G.Auto && !m.G.Helped); click(40, MouseButtons.Right); m.Key(Keys.D2); if (!m.G.Auto) m.Key(Keys.W); m.Key(Keys.D1); Is("mines: the solver never touches a started board by itself", !m.G.Auto && m.G.F.Flags == 1);
                Is("mines: every size fits the page", Enumerable.Range(0, 3).All(i => { m.level = i; return new Rectangle(m.R.X, m.R.Y + 38, m.R.Width, 402).Contains(Rectangle.Inflate(m.Board, 6, 6)); })); m.Shut();
            }
        }
    }
}
