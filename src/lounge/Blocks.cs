using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // The board as bit rows (bit x = column x, row 0 at the top) and the seven pieces. The game and the AI share these rules.
    static class BlockPit
    {
        public const int Wide = 10, Tall = 24, Hide = 4, Full = 1023; // the top four rows are above the visible board
        public const string Names = "IOTSZJL";
        public static readonly int[][][] Mask = new int[7][][];       // kind, turn, four box rows
        public static readonly int[][][] Low = new int[7][][];        // kind, turn, box column: lowest cell, or -1
        public static readonly int[] Turns = { 2, 1, 4, 2, 2, 4, 4 }; // turns that really look different
        static readonly int[][] Side = { new int[10], new[] { 0, 0, 1, 0, 1, -1, 0, 2, 1, 2 }, new int[10], new[] { 0, 0, -1, 0, -1, -1, 0, 2, -1, 2 } };
        static readonly int[] A = { 0, 0, -2, 0, 1, 0, -2, -1, 1, 2 }, B = { 0, 0, 2, 0, -1, 0, 2, 1, -1, -2 }, C = { 0, 0, -1, 0, 2, 0, -1, 2, 2, -1 }, D = { 0, 0, 1, 0, -2, 0, 1, -2, -2, 1 };
        static readonly int[][] Long = { A, C, C, B, B, D, D, A };    // the long piece: from * 2 + (backwards ? 1 : 0)

        static BlockPit()
        {
            string[] first = { "", "1020112100", "1001112100", "1020011100", "0010112100", "0001112100", "2001112100" };
            for (int k = 0; k < 7; k++)
            {
                int box = k == 0 ? 4 : 3; int[][] c = new int[4][]; Mask[k] = new int[4][]; Low[k] = new int[4][];
                for (int i = 0; i < 4; i++) c[i] = k == 0 ? new[] { i, 1 } : new[] { first[k][i * 2] - '0', first[k][i * 2 + 1] - '0' };
                for (int r = 0; r < 4; r++)
                {
                    Mask[k][r] = new int[4]; Low[k][r] = new[] { -1, -1, -1, -1 };
                    foreach (int[] p in c) { Mask[k][r][p[1]] |= 1 << p[0]; Low[k][r][p[0]] = Math.Max(Low[k][r][p[0]], p[1]); }
                    if (k != 1) foreach (int[] p in c) { int x = p[0]; p[0] = box - 1 - p[1]; p[1] = x; }
                }
            }
        }
        public static int Bits(int m, int x) { return x < 0 ? m >> -x : m << x; }
        public static bool Fits(int[] rows, int kind, int turn, int x, int y)
        {
            int[] m = Mask[kind][turn];
            for (int i = 0; i < 4; i++)
            {
                if (m[i] == 0) continue; int at = y + i; if (at < 0 || at >= Tall) return false;
                if (x < 0 && (m[i] & ((1 << -x) - 1)) != 0) return false;
                int s = Bits(m[i], x); if (s > Full || (rows[at] & s) != 0) return false;
            }
            return true;
        }
        // Standard rotation: five tries, each shifting the piece a little.
        public static bool Turn(int[] rows, int kind, ref int turn, ref int x, ref int y, int dir)
        {
            if (kind == 1) return false;
            int to = (turn + dir) & 3; int[] kick = kind == 0 ? Long[turn * 2 + (dir < 0 ? 1 : 0)] : null;
            for (int i = 0; i < 10; i += 2)
            {
                int dx = kick != null ? kick[i] : Side[turn][i] - Side[to][i], dy = kick != null ? kick[i + 1] : Side[turn][i + 1] - Side[to][i + 1];
                if (Fits(rows, kind, to, x + dx, y - dy)) { turn = to; x += dx; y -= dy; return true; }
            }
            return false;
        }
        public static int Land(int[] rows, int kind, int turn, int x, int y) { while (Fits(rows, kind, turn, x, y + 1)) y++; return y; }
        public static bool Start(int[] rows, int kind, out int y) { y = 2; if (!Fits(rows, kind, 0, 3, y)) return false; if (Fits(rows, kind, 0, 3, y + 1)) y++; return true; }
        // The same cells give the same number, whichever way the piece was turned to get there.
        public static long Key(int kind, int turn, int x, int y)
        {
            long k = 0; bool top = true; int[] m = Mask[kind][turn];
            for (int i = 0; i < 4; i++) if (m[i] != 0) { if (top) { k = y + i + 1; top = false; } k = k * 1024 + Bits(m[i], x); }
            return k;
        }
        public static int[] Cells(int kind, int turn, int x, int y) // x0, y0, x1, y1 ...
        {
            int[] r = new int[8]; int n = 0;
            for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) if ((Mask[kind][turn][i] >> j & 1) != 0) { r[n++] = x + j; r[n++] = y + i; }
            return r;
        }
        public static bool Above(int kind, int turn, int y) { for (int i = 0; i < 4; i++) if (Mask[kind][turn][i] != 0 && y + i >= Hide) return false; return true; }
        // Puts a piece down, takes full rows out and says how many there were.
        public static int Put(int[] rows, int kind, int turn, int x, int y)
        {
            int n = 0; int[] m = Mask[kind][turn];
            for (int i = 0; i < 4; i++) if (m[i] != 0 && (rows[y + i] |= Bits(m[i], x)) == Full) n++;
            if (n == 0) return 0;
            int to = Tall - 1; for (int from = Tall - 1; from >= 0; from--) if (rows[from] != Full) rows[to--] = rows[from];
            while (to >= 0) rows[to--] = 0;
            return n;
        }
    }

    // One game, without window or clock: whoever plays calls the same five moves.
    class BlockGame
    {
        public const double LockAfter = 0.5; public const int MaxResets = 15, TopSpeed = 12, Seen = 4;
        public static readonly int[] Points = { 0, 100, 300, 500, 800 };
        public readonly int[] Rows = new int[BlockPit.Tall]; public readonly byte[,] Cells = new byte[BlockPit.Tall, BlockPit.Wide]; // 0 = empty, else kind + 1
        public readonly List<int> Next = new List<int>(); public readonly int[] Clears = new int[5]; public readonly List<int> Full = new List<int>();
        public int Kind, Turned, X, Y, Hold = -1, Lines, Combo = -1, Placed, Spawned, Version; public long Score, Gain; public bool Swapped, Active, Over;
        public double ClearTime, ClearLeft;
        public Action Locked = delegate { }; public Action<int> Dropped = delegate { }, Cleared = delegate { };
        readonly Random dice; double fall, rest; int resets, low;

        public BlockGame(int seed) { dice = new Random(seed); Spawn(-1); }
        public int Level { get { return 1 + Lines / 10; } }
        // Seconds per row. It stops getting faster at level 12, where a quick hand can still steer.
        public double Pace { get { int l = Math.Min(Level, TopSpeed) - 1; return Math.Pow(0.8 - l * 0.007, l); } }
        public int Floor { get { return BlockPit.Land(Rows, Kind, Turned, X, Y); } }
        int Draw()
        {
            while (Next.Count < Seen + 1) Next.AddRange(Enumerable.Range(0, 7).OrderBy(k => dice.Next()).ToList());
            int n = Next[0]; Next.RemoveAt(0); return n;
        }
        void Spawn(int kind)
        {
            Kind = kind < 0 ? Draw() : kind; Turned = 0; X = 3; fall = rest = 0; resets = 0; Spawned++;
            Active = BlockPit.Start(Rows, Kind, out Y); Over = !Active; low = Y;
        }
        void Moved() { if (rest > 0 && resets < MaxResets) { rest = 0; resets++; } Sink(); }
        void Sink() { if (Y > low) { low = Y; rest = 0; resets = 0; } }
        public bool Move(int dx) { if (!Active || !BlockPit.Fits(Rows, Kind, Turned, X + dx, Y)) return false; X += dx; Moved(); return true; }
        public bool Turn(int dir) { if (!Active || !BlockPit.Turn(Rows, Kind, ref Turned, ref X, ref Y, dir)) return false; Moved(); return true; }
        public bool Down() { if (!Active || !BlockPit.Fits(Rows, Kind, Turned, X, Y + 1)) return false; Y++; Score++; fall = 0; Sink(); return true; }
        public bool Swap() { if (!Active || Swapped) return false; int k = Hold; Hold = Kind; Spawn(k); Swapped = true; return true; }
        public bool Drop() { if (!Active) return false; int d = Floor - Y; Y += d; Score += 2 * d; Dropped(d); Lock(); return true; }
        public void Step(double dt, bool soft)
        {
            if (Over) return;
            if (!Active) { ClearLeft -= dt; if (ClearLeft <= 0) Remove(); return; }
            fall += dt / (soft ? Math.Min(Pace, 0.035) : Pace);
            while (fall >= 1 && BlockPit.Fits(Rows, Kind, Turned, X, Y + 1)) { Y++; fall--; if (soft) Score++; Sink(); }
            if (BlockPit.Fits(Rows, Kind, Turned, X, Y + 1)) return;
            fall = 0; rest += dt; if (rest >= LockAfter) Lock();
        }
        void Lock()
        {
            int[] c = BlockPit.Cells(Kind, Turned, X, Y); Full.Clear();
            for (int i = 0; i < 8; i += 2) { Rows[c[i + 1]] |= 1 << c[i]; Cells[c[i + 1], c[i]] = (byte)(Kind + 1); }
            for (int y = 0; y < BlockPit.Tall; y++) if (Rows[y] == BlockPit.Full) Full.Add(y);
            Active = false; Swapped = false; Placed++; Version++; Locked();
            int n = Full.Count; Combo = n > 0 ? Combo + 1 : -1;
            if (n == 0) { if (BlockPit.Above(Kind, Turned, Y)) Over = true; else Spawn(-1); return; }
            Gain = (long)(Points[n] + 50 * Combo) * Level; Score += Gain; Lines += n; Clears[n]++; Cleared(n);
            ClearLeft = ClearTime; if (ClearLeft <= 0) Remove();
        }
        void Remove()
        {
            int to = BlockPit.Tall - 1;
            for (int y = BlockPit.Tall - 1; y >= 0; y--) if (Rows[y] != BlockPit.Full) Copy(y, to--);
            for (; to >= 0; to--) { Rows[to] = 0; for (int x = 0; x < BlockPit.Wide; x++) Cells[to, x] = 0; }
            Full.Clear(); Version++; Spawn(-1);
        }
        void Copy(int from, int to) { if (from == to) return; Rows[to] = Rows[from]; for (int x = 0; x < BlockPit.Wide; x++) Cells[to, x] = Cells[from, x]; }
        // For tests and pictures: rows written as text, bottom row last.
        public void Set(params string[] rows)
        {
            for (int i = 0; i < rows.Length; i++) for (int x = 0; x < BlockPit.Wide; x++)
            {
                int y = BlockPit.Tall - rows.Length + i, k = BlockPit.Names.IndexOf(rows[i][x]); Cells[y, x] = (byte)(k + 1); if (k >= 0) Rows[y] |= 1 << x; else Rows[y] &= ~(1 << x);
            }
            Version++;
        }
        public void Give(int kind) { Spawn(kind); }
    }

    // All the AI is told: the board, the piece, the hold and the first two of the queue. What comes later is not in here.
    class BlockSight
    {
        public int[] Rows; public int Kind, Turned, X, Y, Hold, N0, N1; public bool CanHold;
        public static BlockSight Of(BlockGame g) { return new BlockSight { Rows = (int[])g.Rows.Clone(), Kind = g.Kind, Turned = g.Turned, X = g.X, Y = g.Y, Hold = g.Hold, CanHold = !g.Swapped, N0 = g.Next[0], N1 = g.Next[1] }; }
        public string Key { get { return string.Join(",", Rows) + "|" + Kind + "," + Turned + "," + X + "," + Y + "," + Hold + "," + N0 + "," + N1 + "," + CanHold; } }
    }

    class BlockSpot { public int Kind, Turned, X, Y; public bool Hold; public long Key; public double Value, RowValue; public int[] F; }
    class BlockPlan { public List<BlockSpot> Spots; public BlockSpot Best; public int Judged; public double Ms; }

    // Tries every reachable landing of this piece (and of the held one), then every landing of the piece after it.
    class BlockJudge
    {
        // Tuned with .local/blocks_sim.cs: height, holes, bumps, wells, each cleared row, four rows at once.
        public static readonly double[] Tuned = { -0.5, -4, -0.6, -0.5, -1, 12 };
        public static readonly string[] Words = { "HEIGHT", "HOLES", "BUMPS", "WELLS", "ROWS" };
        public const double Dead = -9999;
        readonly double[] w; readonly int[] one = new int[BlockPit.Tall], two = new int[BlockPit.Tall], h = new int[BlockPit.Wide], top = new int[BlockPit.Wide];
        int height, holes, bumps, wells, judged;
        const int SX = 14, SY = 28, States = 4 * SX * SY; readonly bool[] seen = new bool[States]; readonly int[] line = new int[States]; readonly byte[] first = new byte[States];

        public BlockJudge(double[] weights) { w = weights; }
        public BlockJudge() : this(Tuned) { }
        double RowValue(int n) { return n == 4 ? w[5] : w[4] * n; }

        // The four readings of a board. One column may stay open for the long piece: it does not count as a bump or a well.
        void Read(int[] rows)
        {
            int cover = 0; holes = height = bumps = wells = 0; Array.Clear(h, 0, h.Length);
            for (int y = 0; y < BlockPit.Tall; y++)
            {
                int r = rows[y]; if (r == 0 && cover == 0) continue;
                int gap = cover & ~r; while (gap != 0) { gap &= gap - 1; holes++; }
                int fresh = r & ~cover; if (fresh != 0) for (int x = 0; x < BlockPit.Wide; x++) if ((fresh >> x & 1) != 0) h[x] = BlockPit.Tall - y;
                cover |= r;
            }
            int deep = 0, open = -1;
            for (int x = 0; x < BlockPit.Wide; x++)
            {
                height += h[x]; int d = Math.Min(x == 0 ? 99 : h[x - 1], x == BlockPit.Wide - 1 ? 99 : h[x + 1]) - h[x]; if (d <= 0) continue;
                wells += d * (d + 1) / 2; if (d > deep) { deep = d; open = x; }
            }
            wells -= deep * (deep + 1) / 2;
            for (int x = 0, last = -1; x < BlockPit.Wide; x++) { if (x == open) continue; if (last >= 0) bumps += Math.Abs(h[x] - h[last]); last = x; }
        }
        public static int[] Reading(int[] rows) { BlockJudge j = new BlockJudge(); j.Read(rows); return new[] { j.height, j.holes, j.bumps, j.wells }; }

        // Breadth first over single key presses, so the first way found to a landing is the shortest. want = 0 collects all landings;
        // otherwise the answer is the next key towards that landing: 1 left, 2 right, 3 turn, 4 turn back, 5 down, 6 drop, 0 cannot be reached.
        public int Reach(int[] rows, int kind, int turn, int x, int y, long want, List<BlockSpot> found)
        {
            Array.Clear(seen, 0, States); int head = 0, tail = 0, s = (turn * SY + y + 3) * SX + x + 3; HashSet<long> keys = found != null ? new HashSet<long>() : null;
            if (!BlockPit.Fits(rows, kind, turn, x, y)) return 0;
            seen[s] = true; first[s] = 0; line[tail++] = s;
            while (head < tail)
            {
                s = line[head++]; int cx = s % SX - 3, cy = s / SX % SY - 3, ct = s / SX / SY; byte f = first[s];
                int ly = BlockPit.Land(rows, kind, ct, cx, cy); long key = BlockPit.Key(kind, ct, cx, ly);
                if (want != 0 && key == want) return f == 0 ? 6 : f;
                if (keys != null && keys.Add(key) && !BlockPit.Above(kind, ct, ly)) found.Add(new BlockSpot { Kind = kind, Turned = ct, X = cx, Y = ly, Key = key });
                for (byte m = 1; m <= 5; m++)
                {
                    int nx = cx, ny = cy, nt = ct;
                    if (m == 3 || m == 4) { if (!BlockPit.Turn(rows, kind, ref nt, ref nx, ref ny, m == 3 ? 1 : -1)) continue; }
                    else { if (m == 1) nx--; else if (m == 2) nx++; else ny++; if (!BlockPit.Fits(rows, kind, nt, nx, ny)) continue; }
                    int n = (nt * SY + ny + 3) * SX + nx + 3; if (seen[n]) continue;
                    seen[n] = true; first[n] = f == 0 ? m : f; line[tail++] = n;
                }
            }
            return 0;
        }
        public BlockPlan Think(BlockSight v)
        {
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); judged = 0; List<BlockSpot> all = new List<BlockSpot>();
            Reach(v.Rows, v.Kind, v.Turned, v.X, v.Y, 0, all);
            int other = v.Hold < 0 ? v.N0 : v.Hold, y;
            if (v.CanHold && other != v.Kind && BlockPit.Start(v.Rows, other, out y)) { int n = all.Count; Reach(v.Rows, other, 0, 3, y, 0, all); for (int i = n; i < all.Count; i++) all[i].Hold = true; }
            foreach (BlockSpot s in all)
            {
                Buffer.BlockCopy(v.Rows, 0, one, 0, sizeof(int) * BlockPit.Tall); int rows = BlockPit.Put(one, s.Kind, s.Turned, s.X, s.Y);
                s.Value = double.MinValue; int next = s.Hold && v.Hold < 0 ? v.N1 : v.N0, spare = s.Hold ? v.Kind : v.Hold < 0 ? v.N1 : v.Hold;
                Then(s, next, rows); if (spare != next) Then(s, spare, rows);
                if (s.F == null) { Read(one); s.F = new[] { height, holes, bumps, wells, rows }; s.RowValue = RowValue(rows); s.Value = Dead; }
            }
            all.Sort((a, b) => b.Value.CompareTo(a.Value));
            return new BlockPlan { Spots = all, Best = all.FirstOrDefault(), Judged = judged, Ms = sw.Elapsed.TotalMilliseconds };
        }
        // Second piece: straight drops only. Slides under an edge are looked at once that piece is the current one.
        void Then(BlockSpot s, int kind, int before)
        {
            int start; if (!BlockPit.Start(one, kind, out start)) return;
            for (int x = 0; x < BlockPit.Wide; x++) { int y = 0; while (y < BlockPit.Tall && (one[y] >> x & 1) == 0) y++; top[x] = y; }
            for (int t = 0; t < BlockPit.Turns[kind]; t++)
            {
                int[] low = BlockPit.Low[kind][t]; int a = 0, b = 3; while (low[a] < 0) a++; while (low[b] < 0) b--;
                for (int x = -a; x + b < BlockPit.Wide; x++)
                {
                    int y = 99; for (int c = a; c <= b; c++) y = Math.Min(y, top[x + c] - 1 - low[c]);
                    if (y < 0 || BlockPit.Above(kind, t, y)) continue;
                    Buffer.BlockCopy(one, 0, two, 0, sizeof(int) * BlockPit.Tall); int n = BlockPit.Put(two, kind, t, x, y); Read(two); judged++;
                    double r = RowValue(before) + RowValue(n), v = w[0] * height + w[1] * holes + w[2] * bumps + w[3] * wells + r;
                    if (v <= s.Value) continue;
                    s.Value = v; s.RowValue = r; if (s.F == null) s.F = new int[5]; s.F[0] = height; s.F[1] = holes; s.F[2] = bumps; s.F[3] = wells; s.F[4] = before + n;
                }
            }
        }
    }

    // Plays a plan with key presses. The search runs on another thread, and starts on the next piece while this one still falls.
    class BlockPilot
    {
        public BlockPlan Plan; public bool Inline; public int Keys, Rethinks; public Random Human;
        readonly double[] w; readonly BlockJudge legs = new BlockJudge(); readonly Dictionary<string, Task<BlockPlan>> work = new Dictionary<string, Task<BlockPlan>>(); int piece = -1; double wait;
        public BlockPilot(double[] weights) { w = weights; }
        public BlockPilot() : this(BlockJudge.Tuned) { }
        public void Forget() { Plan = null; piece = -1; }
        BlockPlan Ask(BlockSight v)
        {
            if (Inline) return new BlockJudge(w).Think(v);
            string key = v.Key; Task<BlockPlan> t; if (!work.TryGetValue(key, out t)) { Begin(v, key); return null; }
            if (!t.IsCompleted) return null;
            work.Clear(); return t.Result;
        }
        void Begin(BlockSight v, string key) { if (work.Count > 3) work.Clear(); work[key] = Task.Run(() => new BlockJudge(w).Think(v)); }
        void Ahead(BlockGame g)
        {
            BlockSpot b = Plan.Best; if (Inline || b == null) return;
            int skip = b.Hold && g.Hold < 0 ? 1 : 0; BlockSight v = new BlockSight { Rows = (int[])g.Rows.Clone(), Kind = g.Next[skip], X = 3, Hold = b.Hold ? g.Kind : g.Hold, CanHold = true, N0 = g.Next[skip + 1], N1 = g.Next[skip + 2] };
            BlockPit.Put(v.Rows, b.Kind, b.Turned, b.X, b.Y); if (!BlockPit.Start(v.Rows, v.Kind, out v.Y)) return;
            string key = v.Key; if (!work.ContainsKey(key)) Begin(v, key);
        }
        // False: still thinking. The caller holds the game clock then, so a slow computer does not play worse.
        public bool Drive(BlockGame g, double dt)
        {
            if (!g.Active) return true;
            if (Plan == null || piece != g.Placed)
            {
                bool fresh = piece != g.Placed; BlockPlan p = Ask(BlockSight.Of(g)); if (p == null) return false;
                Plan = p; piece = g.Placed; if (fresh) wait = Human != null ? Math.Min(Games.Human(Human, 0.42), g.Pace * 3) : Math.Min(0.28, g.Pace * 1.5); Ahead(g);
            }
            wait -= dt; if (wait > 0) return true;
            BlockSpot b = Plan.Best; if (b == null) { g.Drop(); return true; }
            double key = Math.Min(0.085, Math.Max(0.033, g.Pace)); if (Human != null) key *= 0.8 + 0.9 * Human.NextDouble(); wait = key;
            if (b.Hold && !g.Swapped) { g.Swap(); Keys++; return true; }
            int m = b.Kind != g.Kind ? 0 : legs.Reach(g.Rows, g.Kind, g.Turned, g.X, g.Y, b.Key, null);
            if (m == 0) { Plan = null; wait = 0; Rethinks++; return true; } // gravity carried it past the way in: judge again from here
            Keys++;
            if (m <= 2) g.Move(m == 1 ? -1 : 1); else if (m <= 4) g.Turn(m == 3 ? 1 : -1); else if (m == 5) { g.Down(); wait = key / 4; } else g.Drop();
            return true;
        }
    }

    class Blocks : Mode
    {
        enum St { Ready, Run, Pause, Over }
        const int C = 22, BX = 186, BY = 20, BW = C * BlockPit.Wide, BH = C * 20, PX = 534, PW = 210; const double Das = 0.15, Arr = 0.033, Slice = 1 / 120.0;
        static readonly int[] Speeds = { 1, 4, 16 };
        St state = St.Ready; bool ai, byHand, byAi, wired, banked; BlockGame game; BlockPilot pilot = new BlockPilot(); int speed = 1;
        readonly HashSet<Keys> held = new HashSet<Keys>(); int dir; double das, grace; Keys early;
        // Only for the eye: none of this changes the game.
        class Trail { public int[] Cells; public int Rows; public double Age; }
        double t, vx, vy, flash = 9, overAt, planAt, said = 9, startAt; int seenSpawn, sayRows, sayCombo; long sayGain; BlockPlan seenPlan; bool record; int[] flashCells; readonly List<Trail> trails = new List<Trail>(); readonly Queue<double> placed = new Queue<double>();

        public Blocks() { New(Environment.TickCount); }
        public override string Name { get { return "BLOCKS"; } }
        public override bool Live { get { return state == St.Run || state == St.Over && t - overAt < 1.2 || said < 1.7 || trails.Count > 0; } }
        public override string Foot
        {
            get
            {
                if (state == St.Ready) return "Enter play   A watch the AI";
                if (state == St.Over) return "Enter play again   A watch the AI";
                if (state == St.Pause) return "P resume   A " + (ai ? "take over" : "let the AI play");
                return ai ? "Any game key takes over   1 2 3 speed   P pause" : "Arrows move   Up X turn   Z turn back   Space drop   C hold   P pause   A let the AI play";
            }
        }

        /* ---- game flow ---- */
        void New(int seed)
        {
            game = new BlockGame(seed); game.Locked = OnLock; game.Dropped = OnDrop; game.Cleared = OnClear;
            pilot.Forget(); byHand = byAi = banked = record = false; seenPlan = null; trails.Clear(); placed.Clear(); flashCells = null; said = 9; seenSpawn = 0;
        }
        void Begin(bool watch) { Bank(); New(Environment.TickCount); ai = watch; startAt = t; state = St.Run; grace = watch ? 0 : 0.6; LetGo(); }
        void LetGo() { held.Clear(); dir = 0; das = 0; early = Keys.None; }
        void Pause() { if (state == St.Run) { state = St.Pause; LetGo(); Bank(); } }
        void Resume() { if (state == St.Pause) { state = St.Run; grace = ai ? 0 : 0.9; } }
        void Give(bool toAi) { if (state == St.Ready || state == St.Over) { Begin(toAi); return; } Bank(); ai = toAi; LetGo(); pilot.Forget(); seenPlan = null; state = St.Run; grace = ai ? 0 : 0.9; }
        void Fast(int n) { speed = n; Host.Keep("blocks.speed", n); }
        // A score counts for whoever played all of the game so far. A shared game adds to nobody's best.
        void Bank()
        {
            if (banked || byHand == byAi) return; string key = byHand ? "blocks.best" : "blocks.aibest";
            if (game.Score > Host.Num(key, 0)) { Host.Keep(key, game.Score); record = true; }
            if (game.Over) banked = true;
        }
        void Ended() { state = St.Over; overAt = t; LetGo(); Bank(); trails.Clear(); if (!ai || speed == 1) Host.Sfx("fail"); }
        public override void Enter()
        {
            speed = (int)Host.Num("blocks.speed", 1); if (!Speeds.Contains(speed)) speed = 1; if (Bot) speed = 1;
            if (!wired) { wired = true; Host.Deactivate += delegate { LetGo(); if (!ai) Pause(); }; } // a key let go in another window is never reported here
        }
        public override void Leave() { LetGo(); Pause(); Bank(); }
        public override void Shut() { Bank(); foreach (Bitmap b in tiles.Values) b.Dispose(); tiles.Clear(); if (stack != null) { stack.Dispose(); stack = null; } if (back != null) { back.Dispose(); back = null; } }

        public override void Step(double dt)
        {
            t += dt; flash += dt; said += dt; foreach (Trail k in trails) k.Age += dt * (ai ? Math.Min(speed, 4) : 1); trails.RemoveAll(k => k.Age > 0.3);
            if (state == St.Run) { if (grace > 0) grace -= dt; else Advance(dt * (ai ? speed : 1)); }
            Follow(dt); if (Bot && state == St.Over && t - overAt > 4.5) Begin(true);
        }
        public override void Auto() { pilot.Human = pilot.Human ?? new Random(Guid.NewGuid().GetHashCode()); if (state == St.Pause) Resume(); else if (state != St.Run) Begin(true); }
        public override Rectangle Crop { get { return new Rectangle(R.X + BX - 12, R.Y + 8, 350, 464); } }
        public override string Brief { get { return N(game.Score) + "   level " + game.Level + (state == St.Pause ? "   paused" : ""); } }
        public override Hit Next { get { return state == St.Run ? null : new Hit { Label = state == St.Ready ? "PLAY" : state == St.Over ? "PLAY AGAIN" : "RESUME", Do = delegate { if (state == St.Pause) Resume(); else if (state != St.Run) Begin(false); } }; } }
        void Advance(double left)
        {
            while (left > 0 && !game.Over)
            {
                double s = Math.Min(left, Slice); left -= s; bool soft = false;
                if (ai) { byAi = true; if (!pilot.Drive(game, s)) return; }
                else { byHand = true; Repeat(s); soft = held.Contains(Keys.Down); if (game.Active && early != Keys.None) { Keys k = early; early = Keys.None; Act(k); } }
                game.Step(s, soft);
            }
            if (game.Over) Ended();
        }
        void Repeat(double s) { if (dir == 0) return; das += s; while (das >= Das + Arr) { das -= Arr; if (!game.Move(dir)) { das = Das; break; } } }
        void Follow(double dt)
        {
            if (seenSpawn != game.Spawned || !Lounge.Moves || ai && speed > 4) { seenSpawn = game.Spawned; vx = game.X; vy = game.Y; }
            else { vx = He.Ease(vx, game.X, 38, dt); vy = He.Ease(vy, game.Y, 38, dt); }
            if (pilot.Plan != seenPlan) { seenPlan = pilot.Plan; planAt = t; }
        }

        /* ---- what the game reports ---- */
        void OnDrop(int d)
        {
            if (!Lounge.Moves || d < 2) return; trails.Add(new Trail { Cells = BlockPit.Cells(game.Kind, game.Turned, game.X, game.Y), Rows = d }); if (trails.Count > 6) trails.RemoveAt(0);
        }
        void OnLock() { flash = 0; flashCells = BlockPit.Cells(game.Kind, game.Turned, game.X, game.Y); placed.Enqueue(t); while (t - placed.Peek() > 3) placed.Dequeue(); }
        void OnClear(int n)
        {
            sayRows = n; sayGain = game.Gain; sayCombo = game.Combo; said = 0; flashCells = null; game.ClearTime = Lounge.Moves ? n == 4 ? 0.5 : 0.34 : 0;
            if (n == 4 && !(ai && speed > 1)) Host.Sfx("done");
            Skin k = He.T; int few = ai && speed > 4 ? 3 : 1, top = RowY(game.Full[0]), bottom = RowY(game.Full[n - 1]) + C; double mid = (top + bottom) / 2.0;
            Rectangle all = new Rectangle(R.X + BX, top, BW, bottom - top);
            if (n == 1) Host.Fx.Burst(all.Right, mid, k.Accent, 14 / few, 190);
            else if (n == 2) { Host.Fx.Burst(all.X, mid, k.Accent, 16 / few, 230); Host.Fx.Burst(all.Right, mid, k.Accent, 16 / few, 230); }
            else if (n == 3) { Host.Fx.Lock(all, k.Accent, 0.6); for (int i = 0; i < n; i++) Host.Fx.Burst(i % 2 == 0 ? all.Right : all.X, RowY(game.Full[i]) + C / 2, k.Fg, 14 / few, 260); }
            else
            {
                Host.Fx.Lock(all, k.Fg, 0.8); Host.Fx.Ring(all.X + BW / 2, mid, k.Accent, 150, 0.8); if (few == 1) Host.Fx.Ring(all.X + BW / 2, mid, k.Fg, 90, 0.6, 0.12);
                for (int x = 0; x < BlockPit.Wide; x += few) Host.Fx.Burst(all.X + x * C + C / 2, mid, x % 2 == 0 ? k.Accent : k.Fg, 9, 330);
            }
        }

        /* ---- keyboard ---- */
        static bool Plays(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Down || k == Keys.Up || k == Keys.X || k == Keys.Z || k == Keys.C || k == Keys.Space; }
        public override bool Key(Keys all)
        {
            Keys k = all & Keys.KeyCode; if ((all & (Keys.Control | Keys.Alt)) != 0) return false;
            bool plays = Plays(k); if (!plays && k != Keys.P && k != Keys.A && k != Keys.Enter && (k < Keys.D1 || k > Keys.D3)) return false;
            if (!held.Add(k)) return true; // Windows repeats a held key; this page has its own repeat
            if (k == Keys.P) { if (state == St.Run) Pause(); else Resume(); }
            else if (k == Keys.A) Give(state == St.Ready || state == St.Over || !ai);
            else if (k == Keys.Enter) { if (state == St.Ready || state == St.Over) Begin(false); else Resume(); }
            else if (!plays) Fast(Speeds[k - Keys.D1]);
            else if (state == St.Run)
            {
                if (ai) Give(false); else if (k == Keys.Left || k == Keys.Right) { dir = k == Keys.Left ? -1 : 1; das = 0; if (grace <= 0) game.Move(dir); }
                else if (k != Keys.Down && grace <= 0) { if (game.Active) Act(k); else early = k; }
            }
            held.Add(k); return true; // again, because starting and pausing let go of every key
        }
        void Act(Keys k) { if (k == Keys.Up || k == Keys.X) game.Turn(1); else if (k == Keys.Z) game.Turn(-1); else if (k == Keys.C) game.Swap(); else if (k == Keys.Space) game.Drop(); }
        public override void KeyUp(Keys k)
        {
            held.Remove(k); if (dir == 0 || k != Keys.Left && k != Keys.Right) return;
            int was = dir; dir = held.Contains(Keys.Left) ? -1 : held.Contains(Keys.Right) ? 1 : 0; if (dir != was) das = 0;
        }

        /* ---- buttons ---- */
        public override void Lay(List<Hit> hits)
        {
            if (Quarter) return; int x = R.X + PX, y = R.Y + 356; bool going = state == St.Run || state == St.Pause;
            Action<int, int, int, int, string, int, Action> Add = (bx, by, w, h, s, style, act) => hits.Add(new Hit { R = new Rectangle(bx, by, w, h), Label = s, Style = style, Do = act });
            if (!going || ai) for (int i = 0; i < 3; i++) { int n = Speeds[i]; Add(x + i * 72, y, 66, 24, n + "x", 0, delegate { Fast(n); }); }
            if (!going) { Add(x, y + 34, PW, 30, state == St.Over ? "PLAY AGAIN" : "PLAY", 1, delegate { Begin(false); }); Add(x, y + 74, PW, 30, "WATCH AI", 0, delegate { Begin(true); }); return; }
            Add(x, y + 34, PW, 30, ai ? "TAKE OVER" : "LET AI PLAY", ai ? 1 : 0, delegate { Give(!ai); });
            Add(x, y + 74, 102, 30, state == St.Pause ? "RESUME" : "PAUSE", !ai && state == St.Pause ? 1 : 0, delegate { if (state == St.Pause) Resume(); else Pause(); });
            Add(x + 108, y + 74, 102, 30, "RESTART", 0, delegate { Begin(ai); });
        }

        /* ---- drawing ---- */
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string N(double v) { return v.ToString("N0", Inv); }
        int RowY(int row) { return R.Y + BY + (row - BlockPit.Hide) * C; }
        static void Right(Graphics g, string s, Font f, Color c, float right, float y) { He.Text(g, s, f, c, right - He.Width(s, f), y); }

        // Seven pieces from the roles of the skin: told apart by fill, line work and shade.
        readonly Dictionary<string, Bitmap> tiles = new Dictionary<string, Bitmap>();
        Bitmap Tile(int kind, int s)
        {
            string key = He.T.Key + kind + "/" + s; Bitmap b; if (tiles.TryGetValue(key, out b)) return b;
            Skin k = He.T; int m = s - 2; b = new Bitmap(s, s, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                Px.Prep(g); Action<Color, Color> Frame = (fill, edge) => { He.Fill(g, edge, 1, 1, m, m); He.Fill(g, fill, 2, 2, m - 2, m - 2); };
                Color ink = kind == 0 || kind == 2 || kind == 6 ? k.Accent : kind == 3 ? k.Inflow : kind == 1 ? k.Fg : k.Fg2;
                if (kind == 0) { Frame(k.Accent, He.Mix(k.Accent, k.Fg, 0.55)); He.Fill(g, He.Mix(k.Accent, k.Bg, 0.35), 4, s / 2 - 1, s - 8, 2); }
                else if (kind == 1) { Frame(He.Mix(k.Bg, ink, 0.12), ink); int d = s / 4 + 1; He.Fill(g, ink, d, d, s - 2 * d, s - 2 * d); }
                else if (kind == 2) { Frame(He.Mix(k.Bg, ink, 0.2), ink); int d = s / 2 - 2; He.Fill(g, ink, d, d, 4, 4); }
                else if (kind == 3)
                {
                    Frame(He.Mix(k.Bg, ink, 0.14), He.Mix(k.Bg, ink, 0.85)); Color l = He.Mix(k.Bg, ink, 0.62);
                    for (int x = 3; x < s - 3; x++) for (int y = 3; y < s - 3; y++) if ((x + y) % 5 < 2) b.SetPixel(x, y, l);
                }
                else if (kind == 4) { Frame(He.Mix(k.Bg, ink, 0.1), He.Mix(k.Bg, ink, 0.7)); int d = s / 4 + 1; He.Fill(g, He.Mix(k.Bg, ink, 0.8), d, d, s - 2 * d, s - 2 * d); He.Fill(g, He.Mix(k.Bg, ink, 0.1), d + 2, d + 2, s - 2 * d - 4, s - 2 * d - 4); }
                else if (kind == 5) { Frame(He.Mix(k.Bg, ink, 0.55), He.Mix(k.Bg, ink, 0.8)); for (int y = 4; y < s - 4; y += 4) He.Fill(g, He.Mix(k.Bg, ink, 0.2), 4, y, s - 8, 2); }
                else { Frame(He.Mix(k.Bg, ink, 0.1), He.Mix(k.Bg, ink, 0.6)); for (int x = 4; x < s - 4; x += 4) He.Fill(g, He.Mix(k.Bg, ink, 0.55), x, 4, 2, s - 8); }
            }
            return tiles[key] = b;
        }
        static void Pic(Graphics g, Bitmap b, float x, float y) { g.DrawImage(b, new RectangleF(x, y, b.Width, b.Height), new RectangleF(0, 0, b.Width, b.Height), GraphicsUnit.Pixel); }
        void Mini(Graphics g, int kind, Rectangle box, int s, bool dim)
        {
            int[] c = BlockPit.Cells(kind, 0, 0, 0); int w = kind == 0 ? 4 : kind == 1 ? 2 : 3, left = kind == 1 ? 1 : 0, h = kind == 0 ? 1 : 2, top = kind == 0 ? 1 : 0; Bitmap b = Tile(kind, s);
            float x = box.X + (box.Width - w * s) / 2 - left * s, y = box.Y + (box.Height - h * s) / 2 - top * s;
            for (int i = 0; i < 8; i += 2) Pic(g, b, x + c[i] * s, y + c[i + 1] * s); if (dim) He.Fill(g, He.A(He.T.Surface, 0.62), box.X + 2, box.Y + 2, box.Width - 4, box.Height - 4);
        }
        // One line around the shape, not around each cell.
        void Outline(Graphics g, int[] c, Color k, int inset)
        {
            using (SolidBrush b = new SolidBrush(k)) for (int i = 0; i < 8; i += 2)
            {
                int x = R.X + BX + c[i] * C, y = RowY(c[i + 1]); bool l = Has(c, c[i] - 1, c[i + 1]), r = Has(c, c[i] + 1, c[i + 1]), u = Has(c, c[i], c[i + 1] - 1), d = Has(c, c[i], c[i + 1] + 1); int a = l ? 0 : inset, z = r ? 0 : inset, o = u ? 0 : inset, e = d ? 0 : inset;
                if (!u) g.FillRectangle(b, x + a, y + inset, C - a - z, 1); if (!d) g.FillRectangle(b, x + a, y + C - 1 - inset, C - a - z, 1);
                if (!l) g.FillRectangle(b, x + inset, y + o, 1, C - o - e); if (!r) g.FillRectangle(b, x + C - 1 - inset, y + o, 1, C - o - e);
            }
        }
        static bool Has(int[] c, int x, int y) { for (int i = 0; i < 8; i += 2) if (c[i] == x && c[i + 1] == y) return true; return false; }
        Rectangle Around(int[] c)
        {
            int l = 99, u = 99, r = -1, d = -1; for (int i = 0; i < 8; i += 2) { l = Math.Min(l, c[i]); r = Math.Max(r, c[i]); u = Math.Min(u, c[i + 1]); d = Math.Max(d, c[i + 1]); }
            return new Rectangle(R.X + BX + l * C, RowY(u), (r - l + 1) * C, (d - u + 1) * C);
        }

        // The stack changes a few times a second, frames come 60 times: keep it as one picture.
        Bitmap stack, back; string stackKey = "", backKey = ""; BlockGame stackOf;
        void Stack()
        {
            string key = He.T.Key + game.Version; if (key == stackKey && stackOf == game && stack != null) return;
            if (stack == null) stack = new Bitmap(BW, BH, PixelFormat.Format32bppPArgb); stackKey = key; stackOf = game;
            using (Graphics g = Graphics.FromImage(stack)) { Px.Prep(g); g.Clear(Color.Transparent); for (int y = BlockPit.Hide; y < BlockPit.Tall; y++) for (int x = 0; x < BlockPit.Wide; x++) if (game.Cells[y, x] > 0) Pic(g, Tile(game.Cells[y, x] - 1, C), x * C, (y - BlockPit.Hide) * C); }
        }
        void Back(Graphics g)
        {
            if (backKey != He.T.Key || back == null)
            {
                if (back == null) back = new Bitmap(BW, BH, PixelFormat.Format32bppPArgb); backKey = He.T.Key;
                using (Graphics b = Graphics.FromImage(back)) { Px.Prep(b); b.Clear(He.T.Muted); for (int x = 1; x < BlockPit.Wide; x++) for (int y = 1; y < 20; y++) He.Fill(b, He.A(He.T.Grid, y % 5 == 0 ? 0.3 : 0.15), x * C, y * C, 1, 1); }
            }
            Pic(g, back, R.X + BX, R.Y + BY);
        }
        void Part(Graphics g, int row, float dx, float dy, float from, float to)
        {
            if (to <= from) return; g.DrawImage(stack, new RectangleF(R.X + BX + from + dx, RowY(row) + dy, to - from, C), new RectangleF(from, (row - BlockPit.Hide) * C, to - from, C), GraphicsUnit.Pixel);
        }

        static readonly string[] Labels = { "1x", "4x", "16x", "PLAY", "PLAY AGAIN", "WATCH AI", "TAKE OVER", "LET AI PLAY", "PAUSE", "RESUME", "RESTART" };
        public override void Draw(Graphics g)
        {
            Skin k = He.T; He.Fill(g, k.Bg, R.X, R.Y, R.Width, R.Height); Stack();
            Rectangle board = new Rectangle(R.X + BX, R.Y + BY, BW, BH), edge = Rectangle.Inflate(board, 1, 1); He.Fill(g, k.Strong, edge.X, edge.Y, edge.Width, edge.Height);
            GraphicsState st = g.Save(); g.SetClip(board, CombineMode.Intersect); Back(g); Field(g, board); g.Restore(st);
            He.Brackets(g, Rectangle.Inflate(edge, 4, 4), state == St.Over ? k.Tension : state == St.Run ? k.Accent : k.Fg3, 14);
            Coming(g); if (Quarter) return; Numbers(g); Panel(g); foreach (string s in Labels) { Hit h = Host.Find(s); if (h != null) Host.Btn(g, h); }
            Hit fast = Host.Find(speed + "x"); if (fast != null) He.Text(g, "AI SPEED", He.SmallB, k.Fg3, R.X + PX, R.Y + 337); if (fast != null) He.Fill(g, k.Accent, fast.R.X, fast.R.Bottom - 2, fast.R.Width, 2);
        }

        void Field(Graphics g, Rectangle b)
        {
            Skin k = He.T;
            foreach (Trail q in trails)
            {
                double u = q.Age / 0.3, fade = 1 - u, run = He.Quart(u); for (int i = 0; i < 8; i += 2)
                {
                    if (Has(q.Cells, q.Cells[i], q.Cells[i + 1] - 1)) continue; int len = q.Rows * C, y = RowY(q.Cells[i + 1]) - len, x = b.X + q.Cells[i] * C;
                    for (int s = 0; s < 4; s++) He.Fill(g, He.A(k.Accent, 0.05 * (s + 1) * fade), x + 1, y + len * s / 4f, C - 2, len / 4f);
                    He.Fill(g, He.A(k.Accent, 0.5 * fade), x + C / 2, y + (float)(len * run), 1, (float)(len * (1 - run)));
                }
            }
            if (game.Full.Count > 0 && game.ClearLeft > 0) Clearing(g, b, 1 - game.ClearLeft / game.ClearTime);
            else Pic(g, stack, b.X, b.Y);
            if (flashCells != null && flash < 0.18 && Lounge.Moves) for (int i = 0; i < 8; i += 2) He.Fill(g, He.A(k.Fg, 0.55 * (1 - flash / 0.18)), b.X + flashCells[i] * C + 1, RowY(flashCells[i + 1]) + 1, C - 2, C - 2);
            if (state == St.Over) { Dark(g, b); return; }
            if (state == St.Ready) { Note(g, b, "READY", "Enter to play", 1, k.Accent); return; }
            if (game.Active)
            {
                if (ai && pilot.Plan != null && pilot.Plan.Best != null) Weighed(g);
                int floor = game.Floor; if (floor != game.Y) { int[] c = BlockPit.Cells(game.Kind, game.Turned, game.X, floor); if (!ai) for (int i = 0; i < 8; i += 2) He.Fill(g, He.A(k.Fg, 0.07), b.X + c[i] * C, RowY(c[i + 1]), C, C); Outline(g, c, He.A(k.Fg2, ai ? 0.3 : 0.7), 1); }
                int[] m = BlockPit.Cells(game.Kind, game.Turned, 0, 0); Bitmap tile = Tile(game.Kind, C); float px = (float)Math.Round(vx * C), py = (float)Math.Round((vy - BlockPit.Hide) * C);
                for (int i = 0; i < 8; i += 2) Pic(g, tile, b.X + px + m[i] * C, b.Y + py + m[i + 1] * C);
            }
            if (state == St.Pause) { He.Fill(g, He.A(k.Bg, 0.6), b.X, b.Y, b.Width, b.Height); Note(g, b, "PAUSED", ai ? "P lets the AI go on" : "P to go on", 1, k.Accent); }
            else if (grace > 0) Note(g, b, "YOU PLAY", "Get ready", grace / 0.9, k.Accent);
        }
        // Each count leaves in its own way: a scan, a split, shutters, and for four the rows close to lines.
        void Clearing(Graphics g, Rectangle b, double u)
        {
            Skin k = He.T; int n = game.Full.Count; double a = He.Clamp(u / 0.62), fall = He.Quart((u - 0.62) / 0.38); int below = 0;
            for (int row = BlockPit.Tall - 1; row >= BlockPit.Hide; row--)
            {
                int i = game.Full.IndexOf(row); if (i < 0) { Part(g, row, 0, (float)Math.Round(below * C * fall), 0, BW); continue; }
                below++; if (a >= 1) continue; int y = RowY(row); float x;
                if (n == 1) { x = (float)(BW * He.Quad(a)); Part(g, row, 0, 0, x, BW); He.Fill(g, He.A(k.Accent, 0.3 * (1 - a)), b.X, y, x, C); He.Fill(g, k.Fg, b.X + x - 2, y - 3, 2, C + 6); }
                else if (n == 2) { x = (float)(BW / 2 * He.Quad(a)); Part(g, row, 0, 0, 0, BW / 2 - x); Part(g, row, 0, 0, BW / 2 + x, BW); He.Fill(g, He.A(k.Accent, 0.34 * (1 - a)), b.X + BW / 2 - x, y, 2 * x, C); He.Fill(g, k.Fg, b.X + BW / 2 - x, y, 2, C); He.Fill(g, k.Fg, b.X + BW / 2 + x - 2, y, 2, C); }
                else if (n == 3) { x = (float)(BW * a * a) * (i % 2 == 0 ? 1 : -1); Part(g, row, x, 0, 0, BW); He.Fill(g, He.A(k.Accent, 0.4 * (1 - a)), b.X + (x < 0 ? BW + x : 0), y + 1, Math.Abs(x), C - 2); }
                else { float h = (float)(C * (1 - He.Quart(a))); He.Fill(g, He.A(He.Mix(k.Accent, k.Fg, 1 - a), 1 - a * 0.5), b.X, y + (C - h) / 2, BW, Math.Max(1, h)); }
            }
        }
        // Real candidates of the search, best ones brighter; brackets hold the one it steers to.
        void Weighed(Graphics g)
        {
            Skin k = He.T; BlockPlan p = pilot.Plan; double age = !Lounge.Moves ? 9 : (t - planAt) * speed; int show = Math.Min(7, p.Spots.Count);
            for (int i = show - 1; i > 0; i--) { double on = He.Clamp((age - (show - 1 - i) * 0.03) / 0.06); BlockSpot s = p.Spots[i]; if (on > 0) Outline(g, BlockPit.Cells(s.Kind, s.Turned, s.X, s.Y), He.A(k.Fg2, on * (0.5 - i * 0.05)), 3); }
            int[] c = BlockPit.Cells(p.Best.Kind, p.Best.Turned, p.Best.X, p.Best.Y); double lit = He.Clamp((age - 0.12) / 0.1); if (lit <= 0) return;
            for (int i = 0; i < 8; i += 2) He.Fill(g, He.A(k.Accent, 0.16 * lit), R.X + BX + c[i] * C, RowY(c[i + 1]), C, C);
            Outline(g, c, He.A(k.Accent, 0.6 * lit), 0); Rectangle r = Around(c); int d = 3 + (int)(14 * (1 - He.Quart((age - 0.12) / 0.2))); r.Inflate(d, d); He.Brackets(g, r, He.A(k.Accent, lit), 8);
        }
        void Note(Graphics g, Rectangle b, string head, string line, double left, Color c)
        {
            Skin k = He.T; Rectangle r = new Rectangle(b.X + 24, b.Y + 170, b.Width - 48, 68); He.Box(g, r, k.Surface, k.Strong); He.Brackets(g, Rectangle.Inflate(r, 4, 4), c, 8);
            He.Text(g, head, He.Title, k.Fg, r.X + (int)(r.Width - He.Width(head, He.Title)) / 2, r.Y + 11); He.Text(g, line, He.Small, k.Fg2, r.X + (int)(r.Width - He.Width(line, He.Small)) / 2, r.Y + 40);
            if (left < 1) He.Fill(g, c, r.X + 1, r.Bottom - 2, (float)((r.Width - 2) * left), 2);
        }
        void Dark(Graphics g, Rectangle b)
        {
            Skin k = He.T; double u = !Lounge.Moves ? 1 : He.Clamp((t - overAt) / 0.7); int h = (int)(BH * He.Quad(u)); // the stack goes dark from the floor up
            He.Fill(g, He.A(k.Bg, 0.66), b.X, b.Bottom - h, b.Width, h); if (u < 1) He.Fill(g, k.Tension, b.X, b.Bottom - h, b.Width, 1);
            if (u >= 0.6) Note(g, b, "GAME OVER", byHand && byAi ? "Shared game, no record" : record ? (byAi ? "New AI best" : "New best score") : N(game.Score) + " points", 1, k.Tension);
        }

        /* ---- left: the numbers ---- */
        void Numbers(Graphics g)
        {
            Skin k = He.T; int x = R.X + 20, y = R.Y + 16, w = 146; He.Text(g, "HOLD", He.SmallB, k.Fg3, x, y);
            Rectangle box = new Rectangle(x, y + 18, w, 66); He.Box(g, box, k.Surface, k.Border); if (game.Hold >= 0) Mini(g, game.Hold, box, 18, game.Swapped); else He.Text(g, "Empty", He.Small, k.Fg3, x + (int)(w - He.Width("Empty", He.Small)) / 2, y + 43);
            y += 100; He.Text(g, "SCORE", He.SmallB, k.Fg3, x, y); He.Text(g, N(game.Score), He.Title, k.Fg, x, y + 14);
            y += 48; He.Text(g, "LEVEL", He.SmallB, k.Fg3, x, y); He.Text(g, game.Level.ToString(), He.Title, k.Fg, x, y + 14); He.Text(g, "LINES", He.SmallB, k.Fg3, x + 76, y); He.Text(g, N(game.Lines), He.Title, k.Fg, x + 76, y + 14);
            for (int i = 0; i < 10; i++) He.Fill(g, i < game.Lines % 10 ? k.Accent : k.Strong, x + i * 15, y + 42, 11, 3);
            y += 60; He.Text(g, "YOUR BEST", He.SmallB, k.Fg3, x, y); Right(g, N(Host.Num("blocks.best", 0)), He.Small, k.Fg, x + w, y);
            y += 20; He.Text(g, "AI BEST", He.SmallB, k.Fg3, x, y); Right(g, N(Host.Num("blocks.aibest", 0)), He.Small, k.Fg, x + w, y);
            y += 34; He.Fill(g, k.Border, x, y - 8, w, 1); He.Text(g, "CLEARS", He.SmallB, k.Fg3, x, y); int most = Math.Max(1, game.Clears.Max());
            for (int i = 1; i <= 4; i++)
            {
                int ry = y + i * 19; He.Text(g, i + (i == 1 ? " row" : " rows"), He.Small, k.Fg2, x, ry); Right(g, N(game.Clears[i]), He.Small, k.Fg, x + w, ry);
                He.Fill(g, k.Strong, x + 50, ry + 7, 56, 2); He.Fill(g, i == 4 ? k.Accent : k.Fg2, x + 50, ry + 7, 56f * game.Clears[i] / most, 2);
            }
            y += 108; He.Fill(g, k.Border, x, y - 6, w, 1); He.Text(g, "PIECES", He.SmallB, k.Fg3, x, y + 2); Right(g, N(game.Placed), He.Small, k.Fg, x + w, y + 2);
            double span = Math.Min(3, Math.Max(0.5, t - startAt)); int recent = placed.Count(q => t - q <= 3); He.Text(g, "PER SECOND", He.SmallB, k.Fg3, x, y + 20); Right(g, state == St.Run && recent > 0 ? (recent / span).ToString("0.0", Inv) : "-", He.Small, k.Fg, x + w, y + 20);
        }
        void Coming(Graphics g)
        {
            Skin k = He.T; int x = R.X + 424, y = R.Y + 16, w = 92; He.Text(g, "NEXT", He.SmallB, k.Fg3, x, y); Rectangle box = new Rectangle(x, y + 18, w, 66); He.Box(g, box, k.Surface, k.Strong);
            Mini(g, game.Next[0], box, 18, false); Rectangle rest = new Rectangle(x, y + 90, w, 144); He.Box(g, rest, k.Muted, k.Border); for (int i = 1; i < BlockGame.Seen; i++) Mini(g, game.Next[i], new Rectangle(x, y + 94 + (i - 1) * 46, w, 46), 14, false);
            if (said > 1.6 || state == St.Ready) return; double ms = Lounge.Moves ? said * 1000 : 9999, fade = 1 - He.Clamp((said - 1.2) / 0.4); Color c = He.A(sayRows == 4 ? k.Accent : k.Fg, fade);
            He.Print(g, sayRows + (sayRows == 1 ? " ROW" : " ROWS"), He.Title, c, He.A(k.Accent, fade), x, y + 250, ms, 0, 160); He.Print(g, "+" + N(sayGain), He.Mono, He.A(k.Fg2, fade), He.A(k.Accent, fade), x, y + 276, ms, 60, 160);
            if (sayCombo > 0) He.Print(g, "x" + (sayCombo + 1) + " in a row", He.Small, He.A(k.Fg3, fade), He.A(k.Accent, fade), x, y + 296, ms, 120, 160);
        }

        /* ---- right: what the AI judged, or the player's own board ---- */
        void Panel(Graphics g)
        {
            Skin k = He.T; int x = R.X + PX, y = R.Y + 16, right = x + PW; BlockPlan p = ai && state != St.Ready ? pilot.Plan : null; BlockSpot b = p != null ? p.Best : null; bool how = ai || state == St.Ready;
            int[] f = b != null ? b.F : BlockJudge.Reading(game.Rows); double[] w = BlockJudge.Tuned;
            He.Text(g, b != null ? "AI, TWO PIECES AHEAD" : how ? "HOW THE AI JUDGES" : "YOUR BOARD", He.SmallB, k.Fg3, x, y);
            Right(g, "count", He.Small, k.Fg3, x + 94, y + 20); if (how) Right(g, "weight", He.Small, k.Fg3, x + 152, y + 20); if (b != null) Right(g, "value", He.Small, k.Fg3, right, y + 20);
            for (int i = 0; i < (b != null ? 5 : 4); i++)
            {
                int ry = y + 38 + i * 19; He.Text(g, BlockJudge.Words[i], He.Small, k.Fg2, x, ry); Right(g, f[i].ToString(), He.Small, k.Fg, x + 94, ry);
                if (i < 4 && how) Right(g, w[i].ToString("0.00", Inv), He.Small, k.Fg3, x + 152, ry); if (b != null) Right(g, (i == 4 ? b.RowValue : w[i] * f[i]).ToString("0.0", Inv), He.Small, k.Fg, right, ry);
            }
            y += 38 + 5 * 19;
            if (b == null) { Help(g, x, y + 14); return; }
            He.Fill(g, k.Border, x, y + 2, PW, 1); He.Text(g, "TOTAL", He.SmallB, k.Fg2, x, y + 7); Right(g, Value(b.Value), He.SmallB, k.Accent, right, y + 7);
            y += 38; He.Text(g, "BEST LANDINGS", He.SmallB, k.Fg3, x, y); Right(g, "of " + p.Spots.Count, He.Small, k.Fg3, right, y);
            int show = Math.Min(5, p.Spots.Count); double hi = b.Value, lo = Math.Max(p.Spots.Last().Value, hi - 40);
            for (int i = 0; i < show; i++)
            {
                BlockSpot s = p.Spots[i]; int ry = y + 19 + i * 18, col = BlockPit.Cells(s.Kind, s.Turned, s.X, s.Y).Where((c, j) => j % 2 == 0).Min() + 1; Color ink = i == 0 ? k.Accent : k.Fg2;
                He.Text(g, BlockPit.Names[s.Kind] + " col " + col, He.Small, i == 0 ? k.Fg : k.Fg2, x, ry); if (s.Hold) He.Text(g, "hold", He.Small, k.Fg3, x + 62, ry);
                He.Fill(g, k.Strong, x + 92, ry + 7, 66, 2); He.Fill(g, ink, x + 92, ry + 7, (float)(66 * (hi > lo ? He.Clamp((s.Value - lo) / (hi - lo)) : 1)), 2); Right(g, Value(s.Value), He.Small, ink, right, ry);
            }
            He.Text(g, N(p.Judged) + " boards in " + p.Ms.ToString("0.0", Inv) + " ms", He.Small, k.Fg3, x, y + 19 + 5 * 18 + 5);
        }
        static string Value(double v) { return v <= BlockJudge.Dead ? "lost" : v.ToString("0.0", Inv); }
        static readonly string[] Table = { "Left Right", "move", "Down", "faster", "Space", "drop", "Up or X", "turn", "Z", "turn back", "C", "hold", "P", "pause", "A", "AI on or off" };
        void Help(Graphics g, int x, int y) { Skin k = He.T; He.Fill(g, k.Border, x, y - 10, PW, 1); He.Text(g, "KEYS", He.SmallB, k.Fg3, x, y); for (int i = 0; i < Table.Length; i += 2) { He.Text(g, Table[i], He.Small, k.Fg, x, y + 19 + i * 9); He.Text(g, Table[i + 1], He.Small, k.Fg2, x + 94, y + 19 + i * 9); } }

        /* ---- pictures: a real game of the AI with a fixed seed, stopped at a chosen moment ---- */
        public override void Demo(string s)
        {
            New(7); pilot = new BlockPilot { Inline = true }; ai = s.StartsWith("ai"); if (s == "ready") return;
            state = St.Run; Host.Keep("blocks.best", 48200); Host.Keep("blocks.aibest", 1264300); int want = s.StartsWith("clear") ? s[5] - '0' : 0;
            for (int i = 0; i < 400000 && !game.Over; i++)
            {
                if (want > 0 ? game.Full.Count == want && game.Placed > 20 : game.Placed >= 47 && game.Active && pilot.Plan != null && game.Y >= 4 && (s != "aihold" || pilot.Plan.Best.Hold)) break;
                pilot.Drive(game, Slice); game.Step(Slice, false); t += Slice; Follow(Slice); trails.Clear();
            }
            Host.Fx.Clear(); if (want > 0) { ai = true; OnClear(want); game.ClearLeft = game.ClearTime; for (int i = 0; i < 6; i++) { Host.Fx.Step(0.02); game.Step(0.02, false); said += 0.02; } }
            if (s == "play") { pilot.Forget(); byHand = true; } if (s == "pause") state = St.Pause; if (s == "takeover") grace = 0.55;
            if (s == "over" || s == "aiover") { while (!game.Over) game.Drop(); byAi = s == "aiover"; byHand = !byAi; state = St.Over; overAt = t - 2; said = 9; trails.Clear(); }
            Follow(1);
        }

        /* ---- tests ---- */
        public static void Tests(Action<string, bool> Is)
        {
            BlockGame g = new BlockGame(1); List<int> bag = new List<int> { g.Kind }; for (int i = 0; i < 13; i++) { g.Give(-1); bag.Add(g.Kind); }
            Is("blocks: every seven pieces are a full bag", bag.Take(7).Distinct().Count() == 7 && bag.Skip(7).Distinct().Count() == 7);
            Is("blocks: every piece has four cells in every turn", Enumerable.Range(0, 28).All(i => BlockPit.Mask[i / 4][i % 4].Sum(m => Convert.ToString(m, 2).Count(c => c == '1')) == 4));
            int[] none = new int[BlockPit.Tall]; bool back = true; for (int k = 0; k < 7; k++) { int r = 0, x = 3, y = 10; for (int i = 0; i < 4; i++) BlockPit.Turn(none, k, ref r, ref x, ref y, 1); back &= r == 0 && x == 3 && y == 10; }
            Is("blocks: four turns end where they began", back);
            int kr = 1, kx = -1, ky = 10; bool kicked = BlockPit.Turn(none, 2, ref kr, ref kx, ref ky, 1); Is("blocks: a turn at the wall kicks off it", kicked && kr == 2 && kx == 0 && ky == 10);
            kr = 1; kx = -2; ky = 10; Is("blocks: the long piece kicks off the wall", BlockPit.Turn(none, 0, ref kr, ref kx, ref ky, 1) && kx == 0 && ky == 10);

            for (int n = 1; n <= 4; n++)
            {
                g = new BlockGame(3); g.Set(Enumerable.Range(0, 4).Select(i => i >= 4 - n ? "OOOOOOOOO." : "OOOOOOOO..").ToArray()); g.Give(0); g.Turn(1); while (g.Move(1)) { } long before = g.Score; int d = g.Floor - g.Y; g.Drop();
                Is("blocks: " + n + " rows clear and score", g.Lines == n && g.Clears[n] == 1 && g.Score - before == BlockGame.Points[n] + 2 * d && g.Rows[23] == (n == 4 ? 0 : 0x2FF) && g.Cells[23, 0] == (n == 4 ? 0 : 2) && g.Active);
            }
            g = new BlockGame(3); int kind = g.Kind, next = g.Next[0]; bool a = g.Swap(), b2 = g.Swap(); Is("blocks: hold works once per piece", a && !b2 && g.Hold == kind && g.Kind == next); g.Drop(); Is("blocks: hold is free again after landing", g.Swap() && g.Kind == kind);
            g = new BlockGame(3); g.Give(2); while (g.Down()) { } for (int i = 0; i < 4; i++) g.Step(0.1, false); bool waits = g.Placed == 0; g.Move(1); for (int i = 0; i < 4; i++) g.Step(0.1, false); waits &= g.Placed == 0; g.Step(0.11, false); Is("blocks: a move on the floor renews the lock delay", waits && g.Placed == 1);
            g = new BlockGame(3); g.Give(2); while (g.Down()) { } int tries = 0; while (g.Placed == 0 && tries < 200) { g.Move(tries++ % 2 == 0 ? 1 : -1); g.Step(0.1, false); } Is("blocks: the lock delay cannot be renewed for ever", tries < 30);
            g = new BlockGame(3); for (int i = 0; i < 30 && !g.Over; i++) g.Drop(); int at = g.Placed; Is("blocks: a full board ends the game", g.Over && !g.Drop() && !g.Move(1) && !g.Swap() && g.Placed == at);

            Is("blocks: the AI reads a board", BlockJudge.Reading(Board("O.........", ".O........", "OO........")).SequenceEqual(new[] { 5, 1, 3, 0 }));
            g = new BlockGame(5); BlockSight s = BlockSight.Of(g); BlockPlan p = new BlockJudge().Think(s); BlockSpot best = p.Best; double sum = best.RowValue; for (int i = 0; i < 4; i++) sum += best.F[i] * BlockJudge.Tuned[i];
            Is("blocks: the shown values add up to the judged total", Math.Abs(sum - best.Value) < 1e-9 && p.Spots.All(q => q.Value <= best.Value));
            for (int i = 2; i < g.Next.Count; i++) g.Next[i] = (g.Next[i] + 3) % 7; Is("blocks: the AI knows nothing beyond what it is shown", BlockSight.Of(g).Key == s.Key && new BlockJudge().Think(BlockSight.Of(g)).Best.Key == best.Key);
            List<BlockSpot> spots = new List<BlockSpot>(); new BlockJudge().Reach(none, 2, 0, 3, 2, 0, spots); Is("blocks: 34 landings on an empty board", spots.Count == 34);
            spots.Clear(); new BlockJudge().Reach(Board("OOOOOOO...", "OOOOO.....", "OOOOO.OOOO"), 2, 0, 3, 2, 0, spots); Is("blocks: the AI finds a slide under an edge", spots.Any(q => Has(BlockPit.Cells(q.Kind, q.Turned, q.X, q.Y), 6, 22)));
            g = new BlockGame(11); BlockPilot auto = new BlockPilot { Inline = true }; bool exact = true; int goal = 0; g.Locked = delegate { exact &= auto.Plan != null && BlockPit.Key(g.Kind, g.Turned, g.X, g.Y) == auto.Plan.Best.Key; goal++; };
            for (int i = 0; i < 200000 && g.Placed < 500 && !g.Over; i++) { auto.Drive(g, Slice); g.Step(Slice, false); }
            Is("blocks: the AI steers 500 pieces to the spots it chose", exact && goal == 500 && !g.Over); Is("blocks: the AI clears rows, " + g.Lines + " in 500 pieces", g.Lines > 180);

            using (Lounge host = new Lounge(true))
            {
                Blocks m = new Blocks { Host = host, R = new Rectangle(0, 62, 760, 480) }; m.Enter(); m.Key(Keys.Enter); for (int i = 0; i < 10; i++) m.Step(0.1); int x = m.game.X;
                m.Key(Keys.Left); m.Key(Keys.Left); m.Key(Keys.Left); Is("blocks: Windows key repeat is ignored", m.game.X == x - 1); m.Step(0.1); bool still = m.game.X == x - 1; m.Step(0.1); m.Step(0.1); Is("blocks: a held key repeats by itself", still && m.game.X < x - 1);
                m.Leave(); long score = m.game.Score; int px = m.game.X, py = m.game.Y; m.Step(0.1); m.Enter(); Is("blocks: another tab pauses and keeps the board", m.state == St.Pause && m.game.X == px && m.game.Y == py && m.game.Score == score && m.held.Count == 0);
                m.Key(Keys.P); m.KeyUp(Keys.P); for (int i = 0; i < 24; i++) m.Step(0.05); Is("blocks: a key held while leaving does not stick", m.state == St.Run && m.dir == 0 && m.game.X == px);
                m.grace = 0; for (int i = 0; i < 40 && m.state == St.Run; i++) { m.Key(Keys.Space); m.KeyUp(Keys.Space); for (int j = 0; j < 6; j++) m.Step(0.1); } double mine = host.Num("blocks.best", 0);
                Is("blocks: the player's best is kept", m.state == St.Over && mine == m.game.Score && mine > 0 && host.Num("blocks.aibest", 0) == 0);
                m.pilot = new BlockPilot { Inline = true }; m.Key(Keys.A); m.KeyUp(Keys.A); m.Fast(16); for (int i = 0; i < 300; i++) m.Step(0.1); long far = m.game.Score; m.Key(Keys.Space); m.KeyUp(Keys.Space); Is("blocks: an AI score is never the player's best", far > mine && host.Num("blocks.best", 0) == mine && host.Num("blocks.aibest", 0) == far);
                int put = m.game.Placed; Is("blocks: a game key takes over without moving", !m.ai && m.state == St.Run && m.grace > 0); m.Step(0.1); Is("blocks: the board waits a moment after taking over", m.game.Placed == put);
                m.grace = 0; for (int i = 0; i < 60 && m.state == St.Run; i++) { m.Key(Keys.Space); m.KeyUp(Keys.Space); for (int j = 0; j < 6; j++) m.Step(0.1); } Is("blocks: a shared game sets no record", m.state == St.Over && m.game.Score > far && host.Num("blocks.best", 0) == mine && host.Num("blocks.aibest", 0) == far);
                m.Key(Keys.A); m.KeyUp(Keys.A); while (!m.game.Over) m.game.Drop(); m.Step(0.02); Is("blocks: the AI's game can end too", m.state == St.Over); m.Key(Keys.A); m.KeyUp(Keys.A); Is("blocks: a new AI game starts after the end", m.state == St.Run && m.ai && m.game.Placed == 0);
                m.pilot = new BlockPilot(); for (int i = 0; i < 2000 && m.game.Placed < 5; i++) { m.Step(0.05); System.Threading.Thread.Sleep(1); } Is("blocks: the AI thinks on another thread", m.game.Placed >= 5);
                m.Key(Keys.A); m.KeyUp(Keys.A); m.Key(Keys.A); m.KeyUp(Keys.A); Is("blocks: control can go back to the AI", m.ai && m.state == St.Run); m.Shut();
            }
        }
        static int[] Board(params string[] rows) { BlockGame g = new BlockGame(1); g.Set(rows); return g.Rows; }
    }
}
