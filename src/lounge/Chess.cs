using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // Play Stockfish and learn after each own move. The rules, the engine link, the download and the page, in that order.
    class Chess : Mode
    {
        /* ==== rules ==== */
        public struct Mv
        {
            public int F, T, P; // from, to (a1 = 0, h8 = 63), promotion piece 2..5 or 0
            public Mv(int f, int t, int p = 0) { F = f; T = t; P = p; }
            public string Uci { get { return Sq(F) + Sq(T) + (P > 0 ? " pnbrqk"[P].ToString() : ""); } }
            public bool Is(Mv o) { return F == o.F && T == o.T && P == o.P; }
        }
        public static string Sq(int s) { return (char)('a' + (s & 7)) + ((s >> 3) + 1).ToString(); }

        public class Pos
        {
            public const string First = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
            public sbyte[] B = new sbyte[64]; // white 1..6 = pawn knight bishop rook queen king, black negative
            public bool White = true; public int Castle, Ep = -1, Half, Full = 1;
            static readonly int[][][] Ray = new int[64][][]; static readonly int[][] Jump = new int[64][], Near = new int[64][]; static readonly int[] Keep = new int[64];
            static Pos()
            {
                int[] dx = { 1, -1, 0, 0, 1, 1, -1, -1 }, dy = { 0, 0, 1, -1, 1, -1, 1, -1 }; // straight ones first
                for (int s = 0; s < 64; s++)
                {
                    int x = s & 7, y = s >> 3; Ray[s] = new int[8][]; List<int> near = new List<int>(), jump = new List<int>();
                    for (int d = 0; d < 8; d++) { List<int> r = new List<int>(); for (int a = x + dx[d], b = y + dy[d]; a >= 0 && a < 8 && b >= 0 && b < 8; a += dx[d], b += dy[d]) r.Add(b * 8 + a); Ray[s][d] = r.ToArray(); if (r.Count > 0) near.Add(r[0]); }
                    for (int a = -2; a <= 2; a++) for (int b = -2; b <= 2; b++) if (a * a + b * b == 5 && x + a >= 0 && x + a < 8 && y + b >= 0 && y + b < 8) jump.Add((y + b) * 8 + x + a);
                    Near[s] = near.ToArray(); Jump[s] = jump.ToArray(); Keep[s] = 15;
                }
                Keep[0] = 13; Keep[4] = 12; Keep[7] = 14; Keep[56] = 7; Keep[60] = 3; Keep[63] = 11;
            }
            public static Pos Fen(string fen)
            {
                string[] p = fen.Split(' '); Pos r = new Pos(); int x = 0, y = 7;
                foreach (char c in p[0]) { if (c == '/') { x = 0; y--; } else if (char.IsDigit(c)) x += c - '0'; else { int k = " pnbrqk".IndexOf(char.ToLowerInvariant(c)); r.B[y * 8 + x++] = (sbyte)(char.IsUpper(c) ? k : -k); } }
                r.White = p[1] == "w"; for (int i = 0; i < 4; i++) if (p[2].IndexOf("KQkq"[i]) >= 0) r.Castle |= 1 << i;
                if (p[3] != "-") r.Ep = p[3][0] - 'a' + (p[3][1] - '1') * 8;
                if (p.Length > 5) { r.Half = int.Parse(p[4]); r.Full = int.Parse(p[5]); }
                return r;
            }
            public bool Hit(int s, bool byWhite)
            {
                int k = byWhite ? 1 : -1, x = s & 7, y = (s >> 3) - k;
                if (y >= 0 && y < 8) { if (x > 0 && B[y * 8 + x - 1] == k) return true; if (x < 7 && B[y * 8 + x + 1] == k) return true; }
                foreach (int t in Jump[s]) if (B[t] == 2 * k) return true;
                foreach (int t in Near[s]) if (B[t] == 6 * k) return true;
                for (int d = 0; d < 8; d++) foreach (int t in Ray[s][d]) { int q = B[t] * k; if (q == 0) continue; if (q == 5 || q == (d < 4 ? 4 : 3)) return true; break; }
                return false;
            }
            public int King(bool w) { int k = w ? 6 : -6; for (int i = 0; i < 64; i++) if (B[i] == k) return i; return -1; }
            public bool Check { get { return Hit(King(White), !White); } }
            void Pawn(List<Mv> l, int f, int t) { if (t < 8 || t > 55) for (int p = 5; p > 1; p--) l.Add(new Mv(f, t, p)); else l.Add(new Mv(f, t)); }
            public List<Mv> Moves()
            {
                List<Mv> l = new List<Mv>(48); int k = White ? 1 : -1;
                for (int s = 0; s < 64; s++)
                {
                    int p = B[s] * k; if (p <= 0) continue;
                    if (p == 1)
                    {
                        int t = s + 8 * k, x = s & 7; if (t < 0 || t > 63) continue;
                        if (B[t] == 0) { Pawn(l, s, t); if (s >> 3 == (White ? 1 : 6) && B[t + 8 * k] == 0) l.Add(new Mv(s, t + 8 * k)); }
                        if (x > 0 && (B[t - 1] * k < 0 || t - 1 == Ep)) Pawn(l, s, t - 1);
                        if (x < 7 && (B[t + 1] * k < 0 || t + 1 == Ep)) Pawn(l, s, t + 1);
                    }
                    else if (p == 2 || p == 6) { foreach (int t in p == 2 ? Jump[s] : Near[s]) if (B[t] * k <= 0) l.Add(new Mv(s, t)); }
                    else for (int d = p == 3 ? 4 : 0; d < (p == 4 ? 4 : 8); d++) foreach (int t in Ray[s][d]) { if (B[t] * k > 0) break; l.Add(new Mv(s, t)); if (B[t] != 0) break; }
                }
                int e = White ? 4 : 60, c = White ? Castle : Castle >> 2;
                if ((c & 3) != 0 && B[e] == 6 * k && !Hit(e, !White))
                {
                    if ((c & 1) != 0 && B[e + 3] == 4 * k && B[e + 1] == 0 && B[e + 2] == 0 && !Hit(e + 1, !White)) l.Add(new Mv(e, e + 2));
                    if ((c & 2) != 0 && B[e - 4] == 4 * k && B[e - 1] == 0 && B[e - 2] == 0 && B[e - 3] == 0 && !Hit(e - 1, !White)) l.Add(new Mv(e, e - 2));
                }
                int n = 0; for (int i = 0; i < l.Count; i++) { Pos q = Do(l[i]); if (!q.Hit(q.King(White), !White)) l[n++] = l[i]; }
                l.RemoveRange(n, l.Count - n); return l;
            }
            public Pos Do(Mv m)
            {
                Pos q = new Pos(); Buffer.BlockCopy(B, 0, q.B, 0, 64); int p = B[m.F], k = White ? 1 : -1; bool pawn = p == k;
                q.White = !White; q.Castle = Castle & Keep[m.F] & Keep[m.T]; q.Full = Full + (White ? 0 : 1); q.Half = pawn || B[m.T] != 0 ? 0 : Half + 1;
                q.B[m.F] = 0; q.B[m.T] = (sbyte)(m.P > 0 ? m.P * k : p);
                if (pawn && m.T == Ep) q.B[m.T - 8 * k] = 0;
                if (pawn && Math.Abs(m.T - m.F) == 16) q.Ep = (m.F + m.T) / 2;
                if (p == 6 * k && Math.Abs(m.T - m.F) == 2) { bool near = m.T > m.F; q.B[near ? m.T + 1 : m.T - 2] = 0; q.B[near ? m.T - 1 : m.T + 1] = (sbyte)(4 * k); }
                return q;
            }
            // Where the captured piece stands, or -1.
            public int Prey(Mv m) { return B[m.T] != 0 ? m.T : Math.Abs((int)B[m.F]) == 1 && m.T == Ep ? m.T + (White ? -8 : 8) : -1; }
            // Same position for the repetition rule: en passant counts only when it can really be played.
            public string Key()
            {
                StringBuilder b = new StringBuilder(70); foreach (sbyte s in B) b.Append((char)('g' + s)); b.Append(White ? 'w' : 'b').Append(Castle);
                if (Passing) b.Append(Sq(Ep)); return b.ToString();
            }
            public bool Bare
            {
                get
                {
                    int minor = 0, knights = 0; bool light = false, dark = false;
                    for (int i = 0; i < 64; i++) { int p = Math.Abs((int)B[i]); if (p == 0 || p == 6) continue; if (p != 2 && p != 3) return false; minor++; if (p == 2) knights++; else if (((i & 7) + (i >> 3)) % 2 == 0) dark = true; else light = true; }
                    return minor <= 1 || knights == 0 && !(light && dark);
                }
            }
            public string San(Mv m)
            {
                int p = Math.Abs((int)B[m.F]); string s;
                if (p == 6 && Math.Abs(m.T - m.F) == 2) s = m.T > m.F ? "O-O" : "O-O-O";
                else
                {
                    bool x = Prey(m) >= 0; s = p == 1 ? (x ? ((char)('a' + (m.F & 7))).ToString() : "") : " PNBRQK"[p].ToString();
                    if (p > 1 && p < 6)
                    {
                        List<Mv> twins = Moves().Where(o => o.T == m.T && o.F != m.F && B[o.F] == B[m.F]).ToList();
                        if (twins.Count > 0) s += twins.All(o => (o.F & 7) != (m.F & 7)) ? ((char)('a' + (m.F & 7))).ToString() : twins.All(o => o.F >> 3 != m.F >> 3) ? ((m.F >> 3) + 1).ToString() : Sq(m.F);
                    }
                    s += (x ? "x" : "") + Sq(m.T) + (m.P > 0 ? "=" + " PNBRQK"[m.P] : "");
                }
                Pos q = Do(m); return s + (!q.Check ? "" : q.Moves().Count == 0 ? "#" : "+");
            }
            // The position as text, for the engine and the trainer. En passant follows the same rule as Key.
            public string Text()
            {
                StringBuilder b = new StringBuilder(80);
                for (int y = 7; y >= 0; y--) { int gap = 0; for (int x = 0; x < 8; x++) { int p = B[y * 8 + x]; if (p == 0) { gap++; continue; } if (gap > 0) b.Append(gap); gap = 0; b.Append((p > 0 ? " PNBRQK" : " pnbrqk")[Math.Abs(p)]); } if (gap > 0) b.Append(gap); if (y > 0) b.Append('/'); }
                b.Append(White ? " w " : " b "); for (int i = 0; i < 4; i++) if ((Castle >> i & 1) != 0) b.Append("KQkq"[i]); if (Castle == 0) b.Append('-');
                return b.Append(' ').Append(Passing ? Sq(Ep) : "-").Append(' ').Append(Half).Append(' ').Append(Full).ToString();
            }
            bool Passing { get { return Ep >= 0 && Moves().Any(m => m.T == Ep && Math.Abs((int)B[m.F]) == 1); } }
            public Mv? Read(string uci) { foreach (Mv m in Moves()) if (m.Uci == uci) return m; return null; }
            public long Perft(int depth) { List<Mv> l = Moves(); if (depth == 1) return l.Count; long n = 0; foreach (Mv m in l) n += Do(m).Perft(depth - 1); return n; }
        }

        // A position in the game, how it came about, and what the engine thinks is best in it.
        class Node { public Pos P; public Mv M; public string San = "", Key; public List<Mv> Legal; public Search Best; public int Mark = -1, Loss; public Score Eval; }
        static Node Root(string fen) { Pos p = Pos.Fen(fen); return new Node { P = p, Key = p.Key(), Legal = p.Moves() }; }
        static Node After(Node n, Mv m) { Pos p = n.P.Do(m); return new Node { P = p, M = m, San = n.P.San(m), Key = p.Key(), Legal = p.Moves() }; }
        static string Ended(List<Node> l)
        {
            Node n = l[l.Count - 1]; if (n.Legal.Count == 0) return n.P.Check ? "mate" : "stalemate";
            return n.P.Bare ? "material" : l.Count(x => x.Key == n.Key) >= 3 ? "repetition" : n.P.Half >= 100 ? "fifty" : "";
        }

        /* ==== scores and marks ==== */
        public class Score
        {
            public bool Mate; public int V;
            public int Cp { get { return !Mate ? Math.Max(-1900, Math.Min(1900, V)) : V > 0 ? 4000 - 20 * Math.Min(V, 50) : -4000 + 20 * Math.Min(-V, 50); } }
            public Score For(bool same) { return same ? this : new Score { Mate = Mate, V = -V }; }
            public string Text { get { return Mate ? (V < 0 ? "-M" : "M") + Math.Abs(V) : (V > 0 ? "+" : "") + (V / 100.0).ToString("0.00", CultureInfo.InvariantCulture); } }
            public double Share { get { return Mate ? (V > 0 ? 1 : 0) : 1 / (1 + Math.Exp(-V * 0.00368)); } }
        }
        static readonly string[] Words = { "BEST MOVE", "GOOD", "INACCURACY", "MISTAKE", "BLUNDER" }, Signs = { "!", "", "?!", "?", "??" };
        // 0 best .. 4 blunder, from the loss in centipawns. A missed mate in a won game is only a detour.
        public static int Mark(Score best, Score mine, out int loss)
        {
            loss = Math.Max(0, best.Cp - mine.Cp); int m = loss <= 10 ? 0 : loss < 50 ? 1 : loss < 100 ? 2 : loss < 300 ? 3 : 4;
            return best.Mate && best.V > 0 && mine.Cp >= 500 ? Math.Min(m, mine.Mate ? 1 : 2) : m;
        }

        class Level
        {
            public string Name; public int Elo, Skill = 20, Depth; public double Slip;
            public string Say { get { return Elo > 0 ? Name + " Elo" : Name; } }
        }
        static readonly Level[] Levels = {
            new Level { Name = "Novice", Skill = 0, Depth = 1, Slip = 0.3 }, new Level { Name = "Learner", Skill = 0, Depth = 2, Slip = 0.12 }, new Level { Name = "1320", Elo = 1320 }, new Level { Name = "1500", Elo = 1500 }, new Level { Name = "1700", Elo = 1700 }, new Level { Name = "1900", Elo = 1900 },
            new Level { Name = "2100", Elo = 2100 }, new Level { Name = "2300", Elo = 2300 }, new Level { Name = "2600", Elo = 2600 }, new Level { Name = "2900", Elo = 2900 }, new Level { Name = "Full strength" } };
        static readonly Level Full = Levels[Levels.Length - 1];
        public static string Strength(int level) { return Levels[Math.Max(0, Math.Min(Levels.Length - 1, level))].Say; }

        /* ==== the engine: its own process, spoken to over UCI ==== */
        public class Info { public Score S; public int Depth; public string[] Pv; }
        public class Search
        {
            public string Setup, Go; public int Elo, Skill = 20, Limit; public bool Fresh; // Fresh: a new game starts
            public DateTime Sent; public volatile Info Last; public volatile bool Done, Dropped; public string Best = "";
        }
        public static Info Parse(string line)
        {
            string[] w = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); Info r = new Info(); int v;
            for (int i = 1; i < w.Length; i++)
            {
                if (w[i] == "string" || w[i] == "lowerbound" || w[i] == "upperbound") return null;
                if (w[i] == "multipv" && i + 1 < w.Length && w[i + 1] != "1") return null;
                if (w[i] == "depth" && i + 1 < w.Length) int.TryParse(w[++i], out r.Depth);
                else if (w[i] == "score" && i + 2 < w.Length) { if (!int.TryParse(w[i + 2], out v)) return null; r.S = new Score { Mate = w[i + 1] == "mate", V = v }; i += 2; }
                else if (w[i] == "pv") { r.Pv = w.Skip(i + 1).ToArray(); break; }
            }
            return r.S == null || r.Pv == null || r.Pv.Length == 0 ? null : r;
        }

        public class Engine
        {
            public int Cores = 2;
            [StructLayout(LayoutKind.Sequential)] struct Basic { public long A, B; public uint Flags; public UIntPtr Min, Max; public uint Active; public UIntPtr Aff; public uint Pri, Sched; }
            [StructLayout(LayoutKind.Sequential)] struct Limits { public Basic B; public ulong R, W, O, Rb, Wb, Ob; public UIntPtr P, J, Pp, Pj; }
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
            [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr j, int c, ref Limits l, int n);
            [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
            static readonly IntPtr Job = MakeJob(); // Windows ends everything in it together with this app, however it dies
            static IntPtr MakeJob() { IntPtr j = CreateJobObject(IntPtr.Zero, null); Limits l = new Limits(); l.B.Flags = 0x2000; SetInformationJobObject(j, 9, ref l, Marshal.SizeOf(typeof(Limits))); return j; }

            readonly object gate = new object(); readonly BlockingCollection<string> lines = new BlockingCollection<string>(); readonly Queue<Search> wait = new Queue<Search>();
            readonly string file; readonly DateTime born = DateTime.UtcNow; Process p; Search now; string options = ""; bool ended; int eloMin = 1320, eloMax = 3190;
            public volatile string State = "start", Name = "Stockfish"; // start, ready, dead
            public int Pid { get { try { return p == null ? 0 : p.Id; } catch { return 0; } } }

            public Engine(string file, int cores = 2) { Cores = cores; this.file = file; Thread t = new Thread(Run); t.IsBackground = true; t.Name = "chess engine"; t.Start(); }
            // Starting and writing happen here, so a slow disk or a stuck pipe never holds up the window.
            void Run()
            {
                try
                {
                    Process q = new Process(); q.StartInfo = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(file) };
                    q.Start(); AssignProcessToJobObject(Job, q.Handle); bool late; lock (gate) { p = q; late = ended; }
                    if (late) { Kill(); return; }
                    try { q.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                    Thread r = new Thread(Listen); r.IsBackground = true; r.Start(); Send("uci");
                    foreach (string s in lines.GetConsumingEnumerable()) { q.StandardInput.Write(s + "\n"); q.StandardInput.Flush(); }
                }
                catch (Exception e) { if (!ended) Log.Write("chess engine: " + e.GetType().Name); Die(); }
            }
            void Listen()
            {
                try { string s; while ((s = p.StandardOutput.ReadLine()) != null) lock (gate) Hear(s); } catch { }
                Die();
            }
            void Hear(string s)
            {
                if (s.StartsWith("info ")) { if (now != null && !now.Dropped) { Info i = Parse(s); if (i != null) now.Last = i; } }
                else if (s.StartsWith("bestmove")) { Search d = now; now = null; if (d != null && !d.Dropped) { string[] w = s.Split(' '); d.Best = w.Length > 1 ? w[1] : ""; d.Done = true; } Pump(); }
                else if (s.StartsWith("id name ")) Name = s.Substring(8).Trim();
                else if (s.StartsWith("option name UCI_Elo ")) { string[] w = s.Split(' '); for (int i = 0; i + 1 < w.Length; i++) { if (w[i] == "min") int.TryParse(w[i + 1], out eloMin); if (w[i] == "max") int.TryParse(w[i + 1], out eloMax); } }
                else if (s.StartsWith("uciok")) { Send("setoption name Threads value " + Math.Min(Cores, Environment.ProcessorCount)); Send("setoption name Hash value 64"); Send("isready"); }
                else if (s.StartsWith("readyok")) { State = "ready"; Pump(); }
            }
            void Send(string s) { try { if (!lines.IsAddingCompleted) lines.Add(s); } catch (InvalidOperationException) { } }
            // One search at a time: the next is sent only after the answer to the last one, so answers cannot be mixed up.
            void Pump()
            {
                if (State != "ready" || now != null || wait.Count == 0) return;
                now = wait.Dequeue(); if (now.Fresh) Send("ucinewgame");
                string o = now.Elo + "/" + now.Skill;
                if (o != options)
                {
                    options = o; Send("setoption name Skill Level value " + now.Skill);
                    if (now.Elo > 0) Send("setoption name UCI_Elo value " + Math.Max(eloMin, Math.Min(eloMax, now.Elo)));
                    Send("setoption name UCI_LimitStrength value " + (now.Elo > 0 ? "true" : "false"));
                }
                Send(now.Setup); Send("go " + now.Go); now.Sent = DateTime.UtcNow;
            }
            public Search Ask(Search s) { lock (gate) { if (ended || State == "dead") s.Dropped = true; else { wait.Enqueue(s); Pump(); } } return s; }
            public void Cancel() { lock (gate) { foreach (Search s in wait) s.Dropped = true; wait.Clear(); if (now != null && !now.Dropped) { now.Dropped = true; Send("stop"); } } }
            public bool Stuck { get { lock (gate) return State == "start" ? (DateTime.UtcNow - born).TotalSeconds > 120 : now != null && (DateTime.UtcNow - now.Sent).TotalMilliseconds > now.Limit + 12000; } }
            void Die() { lock (gate) { State = "dead"; Drop(); } }
            void Drop() { foreach (Search s in wait) s.Dropped = true; wait.Clear(); if (now != null) now.Dropped = true; now = null; lines.CompleteAdding(); }
            void Kill() { try { p.Kill(); } catch { } }
            public void Stop() { lock (gate) { ended = true; State = "dead"; Drop(); if (p != null) Kill(); } }
        }

        /* ==== getting the engine: official build, over HTTPS, only when asked ==== */
        public static string Folder { get { return Path.Combine(ConfigStore.DataDir, "engines"); } }
        public static string FindEngine()
        {
            try { return !Directory.Exists(Folder) ? "" : Directory.GetFiles(Folder, "stockfish*.exe", SearchOption.AllDirectories).OrderByDescending(f => File.GetLastWriteTimeUtc(f)).FirstOrDefault() ?? ""; } catch { return ""; }
        }
        public class Loader
        {
            [DllImport("kernel32.dll")] static extern bool IsProcessorFeaturePresent(uint f);
            const string Api = "https://api.github.com/repos/official-stockfish/Stockfish/releases/latest", Plain = "https://github.com/official-stockfish/Stockfish/releases/latest/download/stockfish-windows-x86-64-universal.zip";
            public volatile string Stage = "Looking for the latest version", Error = "", Version = ""; public volatile bool Done, Stopped; public double Part; public long Got, Size;
            volatile HttpWebRequest open;
            class Trouble : Exception { public Trouble(string s) : base(s) { } }

            public Loader() { Thread t = new Thread(Run); t.IsBackground = true; t.Name = "chess download"; t.Start(); }
            Loader(bool idle) { }
            public static Loader Fake(string stage, long got, long size, string error) { return new Loader(true) { Stage = stage, Got = got, Size = size, Part = size > 0 ? got / (double)size : 0, Error = error, Done = error != "" }; }
            public void Stop() { Stopped = true; HttpWebRequest r = open; if (r != null) try { r.Abort(); } catch { } }

            // The universal build picks the right code for the processor itself. Older releases need the choice made here.
            public static string Pick(IEnumerable<string> names, bool avx2, bool sse)
            {
                List<string> l = names.Where(n => n.IndexOf("windows", StringComparison.OrdinalIgnoreCase) >= 0 && n.Contains("x86-64") && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (string end in new[] { "x86-64-universal.zip", avx2 ? "x86-64-avx2.zip" : "\n", sse ? "x86-64-sse41-popcnt.zip" : "\n", "x86-64.zip" }) { string f = l.FirstOrDefault(n => n.EndsWith(end)); if (f != null) return f; }
                return "";
            }
            HttpWebResponse Ask(string url)
            {
                HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url); r.UserAgent = "Vizor"; r.Timeout = 20000; r.ReadWriteTimeout = 20000; open = r; if (Stopped) throw new OperationCanceledException();
                HttpWebResponse a = (HttpWebResponse)r.GetResponse(); if (a.ResponseUri.Scheme != "https") { a.Close(); throw new Trouble("The download left the secure connection, so it was stopped."); }
                return a;
            }
            void Run()
            {
                string zip = Path.Combine(Folder, "download.part"), exe = Path.Combine(Folder, "check-new.exe");
                try
                {
                    if (!Environment.Is64BitOperatingSystem) throw new Trouble("Stockfish needs a 64-bit Windows.");
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; Directory.CreateDirectory(Folder);
                    string disk = Path.GetPathRoot(Path.GetFullPath(Folder)); if (!disk.StartsWith("\\\\") && new DriveInfo(disk).AvailableFreeSpace < 300L << 20) throw new Trouble("Not enough room on the disk. It needs about 300 MB for a moment.");
                    string url = "", sum = "", name = "";
                    try
                    {
                        using (HttpWebResponse a = Ask(Api)) using (StreamReader r = new StreamReader(a.GetResponseStream()))
                        {
                            Dictionary<string, object> o = J.Obj(r.ReadToEnd()); List<object> files = J.List(J.Get(o, "assets")); Version = J.Str(o, "tag_name").Replace("sf_", "Stockfish ");
                            name = Pick(files.Select(f => J.Str(f, "name")), IsProcessorFeaturePresent(40), IsProcessorFeaturePresent(38)); if (name == "") throw new Trouble("The latest Stockfish release has no build for this computer.");
                            object hit = files.First(f => J.Str(f, "name") == name); url = J.Str(hit, "browser_download_url"); Size = J.Num(hit, "size"); sum = J.Str(hit, "digest");
                        }
                    }
                    catch (WebException e) { if (Stopped || !(e.Response is HttpWebResponse)) throw; throw new Trouble("GitHub does not answer the question for the checksum right now. Please try again in an hour."); }
                    if (!sum.StartsWith("sha256:")) throw new Trouble("GitHub gave no checksum for this file, so nothing was downloaded.");
                    if (!url.StartsWith("https://github.com/official-stockfish/Stockfish/releases/")) throw new Trouble("The release points to an unexpected address, so nothing was downloaded.");

                    Stage = "Downloading"; byte[] buf = new byte[1 << 16]; string got;
                    using (HttpWebResponse a = Ask(url)) using (Stream s = a.GetResponseStream()) using (FileStream f = File.Create(zip)) using (SHA256 h = SHA256.Create())
                    {
                        if (a.ContentLength > 0) Size = a.ContentLength; int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0) { if (Stopped) throw new OperationCanceledException(); f.Write(buf, 0, n); h.TransformBlock(buf, 0, n, null, 0); Got += n; if (Got > 600L << 20) throw new Trouble("The file is far bigger than expected, so it was stopped."); Part = Size > 0 ? Got / (double)Size : 0; }
                        h.TransformFinalBlock(buf, 0, 0); got = "sha256:" + BitConverter.ToString(h.Hash).Replace("-", "").ToLowerInvariant();
                    }
                    if (Size > 0 && Got != Size) throw new Trouble("The download was cut short. Please try again.");
                    if (!string.Equals(sum, got, StringComparison.OrdinalIgnoreCase)) throw new Trouble("The file does not match the checksum on GitHub, so it was deleted.");

                    Stage = "Unpacking"; Part = 0;
                    if (!Unzip(zip, n => { string b = n.Substring(n.LastIndexOf('/') + 1); return b.StartsWith("stockfish", StringComparison.OrdinalIgnoreCase) && b.EndsWith(".exe", StringComparison.OrdinalIgnoreCase); }, exe)) throw new Trouble("The download has no engine in it.");
                    Unzip(zip, n => n.EndsWith("/Copying.txt"), Path.Combine(Folder, "stockfish-licence.txt"));

                    Stage = "Checking"; Part = 1; if (!Is64(exe)) throw new Trouble("The file is not a Windows program, so it was deleted.");
                    Engine e2 = new Engine(exe); DateTime t = DateTime.UtcNow; string title;
                    try { while (e2.State == "start" && !Stopped && (DateTime.UtcNow - t).TotalSeconds < 180) Thread.Sleep(30); Log.Write("chess engine check: " + e2.State + " after " + (DateTime.UtcNow - t).TotalSeconds.ToString("0") + " s"); if (Stopped) throw new OperationCanceledException(); if (e2.State != "ready") throw new Trouble("The engine does not start on this computer. A virus scanner may be holding it back."); title = e2.Name; }
                    finally { e2.Stop(); }
                    string safe = new string(title.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '-').ToArray()); if (!safe.StartsWith("stockfish")) throw new Trouble("The program is not Stockfish, so it was deleted.");
                    string home = Path.Combine(Folder, safe + ".exe");
                    for (int i = 0; ; i++) try { if (File.Exists(home)) File.Delete(home); File.Move(exe, home); break; } catch (Exception) { if (i > 40) throw; Thread.Sleep(100); } // the checked process lets go of the file a moment later
                }
                catch (Trouble e) { Error = e.Message; }
                catch (OperationCanceledException) { }
                catch (WebException e) { HttpWebResponse r = e.Response as HttpWebResponse; if (!Stopped) Error = r != null ? "GitHub answered with error " + (int)r.StatusCode + ". Please try again later." : "GitHub cannot be reached. Check the internet connection and try again."; }
                catch (UnauthorizedAccessException) { Error = "Windows does not allow writing to the engines folder."; }
                catch (IOException) { if (!Stopped) Error = "The download broke off, or the file could not be written. Please try again."; }
                catch (Exception e) { if (!Stopped) { Error = "The download did not work. Please try again."; Log.Write("chess download: " + e.GetType().Name); } }
                for (int i = 0; i < 60; i++) try { File.Delete(zip); File.Delete(exe); break; } catch { Thread.Sleep(100); }
                Done = true;
            }
            static bool Is64(string f)
            {
                using (BinaryReader r = new BinaryReader(File.OpenRead(f))) { if (r.BaseStream.Length < 1024 || r.ReadUInt16() != 0x5A4D) return false; r.BaseStream.Position = 60; uint at = r.ReadUInt32(); if (at > r.BaseStream.Length - 6) return false; r.BaseStream.Position = at; return r.ReadUInt32() == 0x4550 && r.ReadUInt16() == 0x8664; }
            }
            // Takes one wanted file out of a zip and writes it to a name of our own choice.
            bool Unzip(string zip, Func<string, bool> want, string target)
            {
                using (FileStream f = File.OpenRead(zip)) using (BinaryReader r = new BinaryReader(f))
                {
                    int tail = (int)Math.Min(f.Length, 65557); f.Position = f.Length - tail; byte[] b = r.ReadBytes(tail); int e = tail - 22; while (e >= 0 && BitConverter.ToUInt32(b, e) != 0x06054b50) e--; if (e < 0) throw new Trouble("The download is damaged. Please try again.");
                    int count = BitConverter.ToUInt16(b, e + 10); f.Position = BitConverter.ToUInt32(b, e + 16);
                    for (int i = 0; i < count; i++)
                    {
                        byte[] h = r.ReadBytes(46); if (h.Length < 46 || BitConverter.ToUInt32(h, 0) != 0x02014b50) throw new Trouble("The download is damaged. Please try again.");
                        string name = Encoding.UTF8.GetString(r.ReadBytes(BitConverter.ToUInt16(h, 28))); long next = f.Position + BitConverter.ToUInt16(h, 30) + BitConverter.ToUInt16(h, 32), size = BitConverter.ToUInt32(h, 24); int how = BitConverter.ToUInt16(h, 10);
                        if (!want(name)) { f.Position = next; continue; }
                        f.Position = BitConverter.ToUInt32(h, 42) + 26L; int skip = r.ReadUInt16(); skip += r.ReadUInt16(); f.Position += skip; long done = 0; byte[] buf = new byte[1 << 16]; int n;
                        if (how != 0 && how != 8) throw new Trouble("The download uses an unknown packing.");
                        using (FileStream o = File.Create(target)) using (Stream s = how == 8 ? new DeflateStream(f, CompressionMode.Decompress, true) : (Stream)f)
                            while (done < size && (n = s.Read(buf, 0, (int)Math.Min(buf.Length, size - done))) > 0) { if (Stopped) throw new OperationCanceledException(); o.Write(buf, 0, n); done += n; Part = done / (double)size; }
                        if (done != size) throw new Trouble("The download is damaged. Please try again."); return true;
                    }
                }
                return false;
            }
        }

        /* ==== the page: what it knows ==== */
        // One lesson: the own move at ply At, the engine's choice in the same position, and what both are worth.
        class Learn
        { public Search Top;
            public int At; public Node From, To; public Search Mine; public bool Ready, Free, Only, Failed; public double Since; public Mv Best; public Score BestS, MineS; public int Mark, Loss, Streak; public string BestSan = "", Then = ""; public List<Mv> Line = new List<Mv>();
            public Drill Old; public bool Same, Kept; public string Word = ""; public double Wait; // in training: the old mistake, made again, when it comes back, the pause before the target lock
        }
        class Glide { public int Piece, F, T, Prey, Gone; public double At, Long; public bool Hop; }

        static readonly string[] Paces = { "SLOW", "NORMAL", "FAST" }; static readonly double[] Waits = { 2.4, 1.2, 0.35 }; static readonly int[] Thinks = { 700, 400, 120 };
        List<Node> game = new List<Node>(); bool playing, setup, watch, white = true, flip, lesson = true, paused, demo, prefs; string over = ""; double overAt; bool banner, told;
        bool setWatch; int setSide, level = 3, levelW = 6, levelB = 6, speed = 1;
        Engine eng; string file = "", trouble = ""; Loader loader; Search reply; Learn learn; int streak, falls; double now = 10, retryAt, movedAt, cheer = -1; bool fresh, cheered, thinkingSlip; readonly Random dice = new Random();
        readonly List<Glide> glides = new List<Glide>(); int sel = -1, hover = -1, scroll; bool held, again, drag, peek; Point grab, mouse; Mv? promo;
        List<Node> line; int lineAt; double lineNext;
        Trainer book = new Trainer(); bool read; Chess train, home; Drill ex; List<Drill> queue; readonly HashSet<Drill> seen = new HashSet<Drill>(); bool twice, broke = true, stale; double calm; // just back: a double click or a held key must not reach the game
        int tried, right; // train: the second board; home: the page it came from

        public override string Name { get { return "CHESS"; } }
        public override string Foot
        {
            get
            {
                if (train != null) return train.Foot; if (home != null) return !playing ? "ENTER leave" : (learn != null && learn.Ready ? "SPACE next   " : "") + "F turn the board   ESC leave";
                if (file == "") return "Stockfish is a separate program and is only downloaded when you ask for it";
                if (!playing || setup) return "Pick a game and press START   T train";
                return watch ? "SPACE pause   N new game   F turn the board   T train" : "SPACE continue   U take back   L lesson   N new game   F turn the board   T train";
            }
        }
        Node Cur { get { return game[game.Count - 1]; } }
        bool Mine { get { return playing && !watch && over == "" && Cur.P.White == white; } }
        bool Held { get { return learn != null && !learn.Free; } }
        bool CanMove { get { return Mine && !setup && file != "" && !Held && line == null && !peek; } }
        bool Thinks_ { get { return playing && !setup && file != "" && trouble == "" && !paused && (learn != null && !learn.Ready || over == "" && !Mine && !Held); } }
        public override bool Live { get { return train != null ? train.Live : glides.Count > 0 || line != null || Thinks_ && !Quarter || cheer >= 0 || loader != null && !loader.Done || learn != null && learn.Ready && (!learn.Free && Auto(learn) > 0 || now - learn.Since < 1.6) || over != "" && now - overAt < 1.5; } }

        public override void Enter()
        {
            if (Bot) { prefs = read = true; lesson = false; speed = 1; }
            if (!prefs && Host != null) { prefs = true; level = Lim(Host.Num("chess.level", 3)); levelW = Lim(Host.Num("chess.white", 6)); levelB = Lim(Host.Num("chess.black", 6)); speed = Math.Max(0, Math.Min(2, (int)Host.Num("chess.speed", 1))); setSide = Math.Max(0, Math.Min(2, (int)Host.Num("chess.side", 0))); lesson = Host.Num("chess.lesson", 1) > 0; }
            if (!read && train == null) Remember(); if (train != null) { train.Enter(); return; }
            if (!demo) file = FindEngine(); if (game.Count == 0) game.Add(Root(Pos.First)); if (trouble != "") { trouble = ""; falls = 0; } retryAt = 0;
        }
        static int Lim(double v) { return Math.Max(0, Math.Min(Levels.Length - 1, (int)v)); }
        // Hidden: the game stays, the process goes. Whatever was being searched is asked again on the way back.
        public override void Leave() { if (train != null) { train.Leave(); return; } if (eng != null) eng.Stop(); eng = null; held = drag = peek = false; sel = hover = -1; promo = null; line = null; Land(); }
        public override void Shut() { Leave(); if (home == null) book.Flush(); if (train != null) train = null; if (loader != null) loader.Stop(); }

        /* ==== the page: running a game ==== */
        void Start()
        {
            Quiet(); watch = setWatch; white = watch || setSide == 0 || setSide == 2 && dice.Next(2) == 0; game = new List<Node> { Root(Pos.First) }; playing = fresh = true; setup = paused = flip = false; over = ""; banner = told = false; learn = null; streak = 0; scroll = 0; movedAt = now; trouble = ""; falls = 0;
            if (watch) foreach (string u in Openings[dice.Next(Openings.Length)].Split(' ')) game.Add(After(Cur, Cur.P.Read(u).Value)); // so that two equal engines do not repeat themselves
            Keep("side", setSide); Keep("level", level); Keep("white", levelW); Keep("black", levelB); if (!Moves()) return; Host.Fx.Sweep(Board, He.T.Accent, 0.6);
        }
        static readonly string[] Openings = { "e2e4 e7e5 g1f3", "e2e4 c7c5", "e2e4 e7e6 d2d4", "e2e4 c7c6", "d2d4 d7d5 c2c4", "d2d4 g8f6 c2c4 g7g6", "d2d4 f7f5", "c2c4 e7e5", "g1f3 d7d5 g2g3", "e2e4 e7e5 f2f4", "e2e4 d7d5", "b2b3 e7e5" };
        void Keep(string k, object v) { if (Host != null && !Bot) Host.Keep("chess." + k, v); }
        static bool Moves() { return Lounge.Moves; }
        // Drops every running search; late answers belong to dropped searches and are never looked at.
        void Quiet() { if (eng != null) eng.Cancel(); reply = null; line = null; sel = -1; promo = null; held = drag = false; cheer = -1; glides.Clear(); }

        public override void Step(double dt)
        {
            if (train != null) { train.Step(dt); if (train.file == "") train.Return(); return; } // the game's own clock stands still meanwhile
            if (Bot) Round(); now += dt; for (int i = glides.Count - 1; i >= 0; i--) { Glide a = glides[i]; if (!Moves() || now >= a.At + a.Long) { glides.RemoveAt(i); Arrive(a); } }
            if (cheer >= 0 && now - cheer > 1.9) cheer = -1; else if (cheer >= 0 && !broke && now >= cheer) Break(); else if (cheer >= 0 && !cheered && now - cheer >= 0.3) Bang();
            if (line != null && now >= lineNext) { if (lineAt + 1 < line.Count) { Slide(line[lineAt].P, line[lineAt + 1].M); lineAt++; lineNext = now + (lineAt + 1 == line.Count ? 1.7 : 0.95); } else StopLine(); }
            if (demo) return; if (peek && !Host.Bounds.Contains(Cursor.Position)) peek = false;
            if (loader != null && loader.Done && loader.Error == "") { loader = null; file = FindEngine(); }
            if (!playing || setup || file == "" || trouble != "") return;
            if (over == "" ? watch && paused && reply == null : learn == null || learn.Ready) { if (over != "" && eng != null) { eng.Stop(); eng = null; } if (over != "" && !told && !Held && line == null && glides.Count == 0) Banner(); Release(); return; }
            if (eng == null) { if (now < retryAt) return; if (!File.Exists(file)) { file = FindEngine(); return; } eng = new Engine(file, Bot ? 1 : 2); }
            if (eng.State == "dead" || eng.Stuck) { eng.Stop(); eng = null; retryAt = now + 0.8; if (++falls >= 3) trouble = "The engine stopped three times in a row. Your game is kept."; return; }

            if (learn != null && !learn.Ready) { Study(learn); if (!learn.Ready) return; }
            Release(); if (over != "") return;
            if (Mine) { if (lesson && !Held && Gone(Cur.Best)) Cur.Best = Deep(game.Count - 1, "movetime 1500", 1500); return; } // read ahead while the user thinks; nothing of it is shown
            if (home != null) return; // an exercise is one move
            if (Gone(reply)) reply = Answer(); if (!reply.Done) return;
            Mv? m = Cur.P.Read(reply.Best); if (m == null) { reply = null; eng.Stop(); return; } // no legal answer: treat it like a crash
            falls = 0; if (paused || Held || line != null || glides.Count > 0 || drag || now - movedAt < (Bot ? Pause_() : watch ? Waits[speed] : 0.7)) return;
            if (watch && reply.Last != null) Cur.Eval = reply.Last.S.For(Cur.P.White); if (thinkingSlip) m = Cur.Legal[dice.Next(Cur.Legal.Count)];
            reply = null; Play(m.Value, true);
        }
        /* ---- played by the AI on the page with all games ---- */
        int pauseAt = -1; double pause, brokeAt = -1;
        // Openings and forced moves come quickly, a full board with many choices takes longer.
        double Pause_() { if (pauseAt == game.Count) return pause; pauseAt = game.Count; int n = Cur.Legal.Count; return pause = Games.Human(dice, n < 2 ? 0.7 : game.Count < 9 ? 0.9 : Cur.P.Check ? 1.3 : n > 30 ? 2.4 : 1.7); }
        void Round()
        {
            if (trouble != "") { if (brokeAt < 0) brokeAt = now; else if (now - brokeAt > 20) { brokeAt = -1; trouble = ""; falls = 0; retryAt = 0; } return; }
            if (file != "" && (!playing || over != "" && now - overAt > 6)) { setWatch = true; levelW = 2 + dice.Next(6); levelB = Math.Max(2, Math.Min(7, levelW + dice.Next(3) - 1)); pauseAt = -1; Start(); }
        }
        public override void Auto() { paused = false; }
        public override Rectangle Crop { get { return new Rectangle(R.X + 6, R.Y, 456, 480); } }
        public override string Brief { get { return file == "" ? "needs Stockfish" : train != null ? "training" : !playing || setup ? "" : over != "" ? Verdict.ToLowerInvariant() : trouble != "" ? "the engine stopped" : "move " + Cur.P.Full + (Mine ? "   your turn" : watch ? "" : "   thinking"); } }
        public override Hit Next
        {
            get
            {
                if (Bot) return null; Action<string> go = n => Host.Go(n); if (file == "") return new Hit { Label = "GET STOCKFISH", Do = delegate { go("CHESS"); } }; if (train != null) return new Hit { Label = "GO ON", Do = delegate { go("CHESS"); } };
                if (trouble != "") return new Hit { Label = "TRY AGAIN", Do = delegate { trouble = ""; falls = 0; retryAt = 0; } }; if (!playing || setup || over != "" && !Held) return new Hit { Label = over != "" ? "PLAY AGAIN" : "PLAY", Do = delegate { setWatch = false; Start(); } };
                if (learn != null && learn.Ready && !learn.Free) return new Hit { Label = "CONTINUE", Do = Continue }; return watch && paused ? new Hit { Label = "RESUME", Do = delegate { paused = false; } } : null;
            }
        }
        static bool Gone(Search s) { return s == null || s.Dropped; }
        Search Send(int at, Level l, string go, int ms) { StringBuilder b = new StringBuilder(home != null ? "position fen " + ex.Fen : "position startpos"); if (at > 0) b.Append(" moves"); for (int i = 1; i <= at; i++) b.Append(' ').Append(game[i].M.Uci); Search s = new Search { Setup = b.ToString(), Go = go, Elo = l.Elo, Skill = l.Skill, Limit = ms, Fresh = fresh }; fresh = false; return eng.Ask(s); }
        Search Deep(int at, string go, int ms) { return Send(at, Full, go, ms); }
        Search Answer()
        {
            Level l = Levels[!watch ? level : Cur.P.White ? levelW : levelB]; int ms = watch ? Thinks[speed] : l == Full ? 1000 : 450; thinkingSlip = l.Slip > 0 && dice.NextDouble() < l.Slip;
            return Send(game.Count - 1, l, (l.Depth > 0 ? "depth " + l.Depth + " " : "") + "movetime " + ms, ms);
        }
        // Both moves are read at full strength, from the same position and to the same depth, so their scores can be compared.
        void Study(Learn l)
        {
            Node n = l.From; Mv m = l.To.M; if (n.Legal.Count == 1) { l.Only = true; Tell(l); return; }
            if (Gone(n.Best)) n.Best = Deep(l.At, "movetime 1500", 1500); if (!n.Best.Done) return;
            Mv? best = n.P.Read(n.Best.Best); if (best == null || n.Best.Last == null) { l.Failed = true; Tell(l); return; }
            Info top = n.Best.Last;
            if (top.Pv[0] != n.Best.Best)   // the engine changed its mind in its last breath
            {
                if (Gone(l.Top)) l.Top = Deep(l.At, "depth " + Math.Max(8, top.Depth) + " movetime 1500 searchmoves " + n.Best.Best, 1500); if (!l.Top.Done) return;
                if (l.Top.Last == null) { l.Failed = true; Tell(l); return; } top = l.Top.Last;
            }
            if (!best.Value.Is(m))
            {
                if (Gone(l.Mine)) l.Mine = Deep(l.At, "depth " + Math.Max(8, n.Best.Last.Depth) + " movetime 1500 searchmoves " + m.Uci, 1500); if (!l.Mine.Done) return;
                if (l.Mine.Last == null) { l.Failed = true; Tell(l); return; }
            }
            falls = 0; Judge(l, best.Value, top, best.Value.Is(m) ? top : l.Mine.Last); Tell(l);
        }
        static void Judge(Learn l, Mv best, Info b, Info m)
        {
            l.Best = best; l.BestS = b.S; l.MineS = m.S; l.Mark = Mark(b.S, m.S, out l.Loss); l.BestSan = l.From.P.San(best); bool mine = l.Mark == 0; Node n = l.From; StringBuilder t = new StringBuilder(); int k = 0;
            foreach (string u in (mine ? m : b).Pv) { Mv? q = n.P.Read(u); if (q == null || k == (mine ? 2 : 7)) break; /* never the user's next move */ l.Line.Add(q.Value); if (k > 0) t.Append(t.Length == 0 && !n.P.White ? n.P.Full + "..." : n.P.White ? n.P.Full + "." : "").Append(n.P.San(q.Value)).Append(' '); n = After(n, q.Value); k++; }
            l.Then = t.ToString().Trim();
        }
        void Tell(Learn l)
        {
            l.Ready = true; l.Since = now; if (l.Only || l.Failed) return; l.To.Mark = l.Mark; l.To.Loss = l.Loss; if (l.Old != null) { Rate(l); return; } Note(l);
            if (l.Mark == 0) { l.Streak = ++streak; cheer = now; cheered = false; } else streak = 0;
        }
        // Seconds after which the game goes on by itself; 0 means only when the user says so.
        static double Auto(Learn l) { return l.Old != null ? 0 : l.Only || l.Failed ? 1.6 : l.Mark == 0 ? 2.6 : l.Mark == 1 ? 7 : 0; }
        void Release() { if (learn != null && learn.Ready && !learn.Free && line == null) { double a = Auto(learn); if (a > 0 && now - learn.Since >= a) learn.Free = true; } }
        void Continue() { if (home != null) { if (learn != null && learn.Ready) Serve(); return; } if (line != null) StopLine(); if (learn != null && learn.Ready) { learn.Free = true; cheer = -1; } }
        void Banner() { banner = told = true; overAt = now; if (!Moves() || Host == null) return; Host.Fx.Sweep(new Rectangle(Board.X, Board.Y + 158, 416, 100), He.T.Accent, 0.6); if (over == "mate") { Rectangle k = At(Cur.P.King(Cur.P.White)); Host.Fx.Lock(k, He.T.Accent, 1); Host.Fx.Ring(k.X + 26, k.Y + 26, He.T.Accent, 90, 0.9); } }

        void Commit(Mv m, bool glide)
        {
            if (!Cur.Legal.Any(x => x.Is(m))) { promo = null; return; }
            sel = -1; promo = null; learn = null; cheer = -1; int at = game.Count - 1; Node from = Cur; Play(m, glide);
            if (lesson) learn = new Learn { At = at, From = from, To = Cur, Old = ex }; else if (eng != null) eng.Cancel();
        }
        void Play(Mv m, bool glide)
        {
            Node n = After(Cur, m); Pos was = Cur.P; if (glide) Slide(was, m); else { int prey = was.Prey(m); if (prey >= 0) Shatter(prey, was.B[prey]); Rook(was, m); }
            game.Add(n); movedAt = now; scroll = 0; over = home != null ? "" : Ended(game); if (over != "") overAt = now; reply = null;
        }
        void Back()
        {
            if (watch || !playing || setup) return; int k = game.Count - 2; while (k >= 0 && game[k].P.White != white) k--; if (k < 0) return;
            Quiet(); game.RemoveRange(k + 1, game.Count - k - 1); if (Gone(Cur.Best)) Cur.Best = null; else if (!Cur.Best.Done) Cur.Best = null; learn = null; over = ""; banner = told = false; streak = 0; peek = false; movedAt = now; if (Host != null) Host.Fx.Clear();
        }
        bool CanBack { get { if (watch) return false; for (int k = game.Count - 2; k >= 0; k--) if (game[k].P.White == white) return true; return false; } }
        void Teach() { lesson = !lesson; Keep("lesson", lesson ? 1 : 0); if (!lesson) { if (learn != null && !learn.Ready) { learn = null; if (eng != null) eng.Cancel(); } else if (learn != null) learn = null; if (Mine) { if (eng != null) eng.Cancel(); if (Cur.Best != null && !Cur.Best.Done) Cur.Best = null; } StopLine(); cheer = -1; } }
        void ShowLine() { if (line != null) { StopLine(); return; } if (learn == null || learn.Line.Count == 0) return; cheer = -1; Land(); line = new List<Node> { learn.From }; foreach (Mv m in learn.Line) line.Add(After(line[line.Count - 1], m)); lineAt = 0; lineNext = now + 0.5; }
        void StopLine() { if (line == null) return; line = null; glides.Clear(); if (learn != null && !learn.Free) learn.Since = now; }

        /* ==== the trainer: a second board of the same kind, so the running game is never touched ==== */
        static DateTime Today { get { return Trainer.Clock().Date; } }
        void Remember()
        {
            if (home != null || Host == null || Host.Fake) return; Trainer n = Trainer.Load(Trainer.Home, Sound, Log.Write); read = !n.Shy; n.Later = true;
            foreach (Drill d in book.All) { n.All.RemoveAll(o => o.Key == d.Key); n.All.Add(d); } foreach (KeyValuePair<DateTime, int[]> d in book.Days) if (!n.Days.ContainsKey(d.Key)) n.Days[d.Key] = d.Value; book = n;   // from a time when the file could not be read
        }
        // The file can be edited by hand, and a broken position would stop the board.
        static bool Sound(Drill d)
        {
            try { Pos p = Pos.Fen(d.Fen); return p.B.Count(b => b == 6) == 1 && p.B.Count(b => b == -6) == 1 && p.Text() == d.Fen && !p.Hit(p.King(!p.White), p.White) && p.Moves().Count > 1 && p.Read(d.Move) != null && p.Read(d.Best) != null && (d.Before == "" || System.Text.RegularExpressions.Regex.IsMatch(d.Before, "^([a-h][1-8]){2}[nbrq]?$")); }
            catch (Exception) { return false; }
        }
        // After the lesson has judged a move of a game: keep the position if there is something to learn from it.
        void Note(Learn l)
        {
            if (watch || home != null || !book.Wants(l.Mark, l.Loss, l.BestS.Cp, l.BestS.Mate || l.MineS.Mate)) return; l.Kept = true;
            book.Add(new Drill { Fen = l.From.P.Text(), Before = l.At > 0 ? l.From.M.Uci : "", BeforeSan = l.From.San, Move = l.To.M.Uci, San = l.To.San, MoveMate = l.MineS.Mate, MoveV = l.MineS.V, Best = l.Best.Uci, BestSan = l.BestSan, BestMate = l.BestS.Mate, BestV = l.BestS.V, Mark = l.Mark, Loss = l.Loss }, Today); book.Save();
        }
        void Train()
        {
            if (home != null || train != null || file == "") return; if (eng != null) eng.Stop(); eng = null; held = drag = peek = false; hover = -1; if (Host != null) Host.Fx.Clear();
            train = new Chess { Host = Host, R = R, home = this, book = book, demo = demo, file = file, prefs = true, now = 100, queue = book.Due(Today) }; train.Serve();
        }
        void Return() { Shut(); if (Host != null) Host.Fx.Clear(); home.file = file; home.train = null; home.calm = home.now + 0.4; home.stale = true; }
        // The next position, or the end of the session.
        void Serve()
        {
            Quiet(); learn = null; flip = false; if (Host != null) Host.Fx.Clear();
            if (queue.Count == 0) { ex = null; playing = false; white = true; game = new List<Node> { Root(Pos.First) }; if (eng != null) eng.Stop(); eng = null; return; }
            ex = queue[0]; queue.RemoveAt(0); twice = !seen.Add(ex); game = new List<Node> { Root(ex.Fen) }; white = Cur.P.White; playing = fresh = true; movedAt = now; if (Host != null && Moves() && !demo) Host.Fx.Sweep(Board, He.T.Accent, 0.6);
        }
        void Rate(Learn l)
        {
            Drill d = l.Old; bool ok = l.Mark == 0; l.Same = l.To.M.Uci == d.Move; book.Rate(d, ok, twice, Today); book.Save(); if (!twice) { tried++; if (ok) right++; }
            bool more = !ok && !twice; if (more) queue.Add(d); l.Word = more ? "again in this session" : d.Learned ? "" : "back " + Trainer.Back(d.Due, Today);
            if (!ok) return; l.Streak = Math.Max(1, d.Learned ? 5 : d.Step); broke = l.Same || !Moves(); l.Wait = broke ? 0 : 0.45; cheer = now + l.Wait; cheered = false;
        }
        // The old mistake was drawn once more; now it falls to pieces and makes room for the target lock.
        void Break()
        {
            broke = true; Mv? m = learn == null ? null : learn.From.P.Read(learn.Old.Move); if (m == null || Host == null) return; Rectangle a = At(m.Value.F), b = At(m.Value.T);
            for (int i = 0; i <= 12; i++) { double u = i / 12.0; Host.Fx.Burst(a.X + 26 + (b.X - a.X) * u, a.Y + 26 + (b.Y - a.Y) * u, i % 3 == 0 ? He.T.Fg2 : He.T.Tension, 5, 130); }
        }
        static string Recall(Learn l)
        {
            Drill d = l.Old; string day = Trainer.On(d.Made, Today); if (l.Failed) return "The engine gave no reading for this move, so it does not count.";
            if (l.Mark == 0) return l.Same ? "The engine now finds your move from " + day + " as good as its own." : "Better than " + d.San + ", your move on " + day + "." + (l.Best.Is(l.To.M) ? "" : " The engine plays " + l.BestSan + ".");
            return (l.Same ? "Same move as on " + day + ". " : "") + (l.Mark == 1 ? "The best move is " + Pawns(l.Loss) + " pawns better." : l.MineS.Mate && l.MineS.V < 0 && l.BestS.Mate && l.BestS.V < 0 ? "Mate comes sooner this way." : Plain(l));
        }

        /* ==== the page: pieces on the move ==== */
        void Land() { glides.Clear(); }
        void Slide(Pos was, Mv m)
        {
            int prey = was.Prey(m); if (!Moves()) { return; }
            double far = Math.Max(Math.Abs((m.F & 7) - (m.T & 7)), Math.Abs((m.F >> 3) - (m.T >> 3)));
            glides.Add(new Glide { Piece = was.B[m.F], F = m.F, T = m.T, Prey = prey, Gone = prey >= 0 ? was.B[prey] : 0, At = now, Long = 0.2 + far * 0.028, Hop = Math.Abs((int)was.B[m.F]) == 2 }); Rook(was, m);
        }
        void Rook(Pos was, Mv m) { if (!Moves() || Math.Abs((int)was.B[m.F]) != 6 || Math.Abs(m.T - m.F) != 2) return; bool near = m.T > m.F; glides.Add(new Glide { Piece = was.White ? 4 : -4, F = near ? m.T + 1 : m.T - 2, T = near ? m.T - 1 : m.T + 1, Prey = -1, At = now + 0.08, Long = 0.3 }); }
        void Arrive(Glide a) { if (a.Prey >= 0) Shatter(a.Prey, a.Gone); }
        void Shatter(int s, int piece) { if (!Moves() || Host == null) return; Rectangle r = At(s); Color c = piece > 0 ? He.T.Fg : He.T.Fg2; Host.Fx.Burst(r.X + 26, r.Y + 26, c, 26, 190); Host.Fx.Burst(r.X + 26, r.Y + 30, He.T.Accent, 10, 120); }
        // The own move was the best one: the shards leave the square the crosshair has just found.
        void Bang()
        {
            cheered = true; if (Host == null || learn == null) return; Host.Sfx("done"); Rectangle r = At(learn.To.M.T); double x = r.X + 26, y = r.Y + 26; Color a = He.T.Accent; int n = Math.Min(learn.Streak, 5);
            Host.Fx.Lock(r, a, 1.1); Host.Fx.Ring(x, y, a, 74, 0.7); for (int i = 1; i < n; i++) Host.Fx.Ring(x, y, i % 2 == 1 ? He.T.Fg : a, 74 + i * 34, 0.75, i * 0.09);
            Host.Fx.Burst(x, y, a, 46 + 14 * n, 330); Host.Fx.Burst(x, y, He.T.Fg, 18, 210); Rectangle f = At(learn.To.M.F); Host.Fx.Burst(f.X + 26, f.Y + 26, a, 10, 90); Host.Fx.Sweep(Card, a, 0.55, 0.12);
            if (learn.Old != null && learn.Old.Learned) { Host.Fx.Lock(Board, a, 1.2, 0.1); Host.Fx.Sweep(Board, a, 0.7, 0.1); }   // learned for good: the whole board answers
        }

        /* ==== the page: mouse and keys ==== */
        Rectangle Board { get { return new Rectangle(R.X + 34, R.Y + 32, 416, 416); } }
        Rectangle Card { get { return new Rectangle(R.X + 468, R.Y + 34, 278, 232); } }
        bool Down { get { return (watch || white) ^ flip; } } // white at the bottom
        Rectangle At(int s) { int x = s & 7, y = s >> 3; return new Rectangle(Board.X + 52 * (Down ? x : 7 - x), Board.Y + 52 * (Down ? 7 - y : y), 52, 52); }
        int Find(Point p) { if (!Board.Contains(p)) return -1; int x = (p.X - Board.X) / 52, y = (p.Y - Board.Y) / 52; return Down ? (7 - y) * 8 + x : y * 8 + 7 - x; }
        bool Can(int f, int t) { return f >= 0 && t >= 0 && Cur.Legal.Any(m => m.F == f && m.T == t); }
        void Try(int f, int t, bool glide) { List<Mv> l = Cur.Legal.Where(m => m.F == f && m.T == t).ToList(); if (l.Count > 1) { promo = new Mv(f, t); held = drag = false; } else Commit(l[0], glide); }
        public override void Press(Point p, MouseButtons b)
        {
            if (train != null) { train.Press(p, b); return; } mouse = p; if (b != MouseButtons.Left) { sel = -1; promo = null; held = drag = false; return; }
            if (!Board.Contains(p)) return; if (line != null) { StopLine(); return; } if (banner) { banner = false; return; }
            if (promo != null) { promo = null; sel = -1; return; } if (!CanMove) return;
            int s = Find(p); if (Can(sel, s)) { Try(sel, s, true); return; }
            if (Cur.P.B[s] * (white ? 1 : -1) > 0) { again = sel == s; sel = s; held = true; grab = p; } else sel = -1;
        }
        public override void Drag(Point p)
        {
            if (train != null) { train.Drag(p); return; } mouse = p; int h = Find(p); bool look = learn != null && learn.Free && learn.Ready && !learn.Only && !learn.Failed && line == null && !held && new Rectangle(Card.X, Card.Y, Card.Width, 180).Contains(p);
            if (held && !drag && Math.Abs(p.X - grab.X) + Math.Abs(p.Y - grab.Y) > 5) drag = true;
            if (h != hover || drag || look != peek) { hover = h; if (look != peek) { peek = look; if (peek) Land(); } if (Host != null) Host.Invalidate(); }
        }
        public override void Release(Point p, MouseButtons b)
        {
            if (train != null) { train.Release(p, b); return; } if (b != MouseButtons.Left || !held) return; held = false; int s = Find(p); if (drag) { drag = false; if (Can(sel, s)) Try(sel, s, false); else if (s != sel) sel = -1; } else if (again) sel = -1;
        }
        public override void Wheel(int delta) { if (train != null) return; scroll = Math.Max(0, Math.Min(Math.Max(0, game.Count / 2 - 6), scroll + (delta > 0 ? 1 : -1))); }
        public override bool Key(Keys k)
        {
            if (train != null) return train.Key(k); if (home != null) return Drills(k); if (stale && Host != null && Host.Repeat) return true; stale = false;
            if (k == Keys.Escape) { if (promo != null || sel >= 0) { promo = null; sel = -1; held = drag = false; return true; } if (line != null) { StopLine(); return true; } if (setup && playing) { Undo(); return true; } return false; }
            if (file == "") return false; if (k == Keys.T) { Train(); return true; } if (!playing || setup) { if (k == Keys.Enter) { Start(); return true; } return false; }
            if (k == Keys.Space || k == Keys.Enter) { if (watch) paused = !paused; else if (Held && learn.Ready) Continue(); return true; }
            if (k == Keys.U || k == Keys.Back || k == (Keys.Control | Keys.Z)) { Back(); return true; }
            if (k == Keys.N) { Again(); return true; } if (k == Keys.F) { flip = !flip; return true; } if (k == Keys.L && !watch) { Teach(); return true; }
            return false;
        }
        bool Drills(Keys k)
        {
            bool go = k == Keys.Space || k == Keys.Enter, held_ = Host != null && Host.Repeat; if (k == Keys.Escape && (promo != null || sel >= 0 || line != null)) { promo = null; sel = -1; held = drag = false; StopLine(); return true; }
            if (k == Keys.Escape || k == Keys.T || go && !playing) { if (!held_) Return(); return true; } if (go || k == Keys.N) { if (!held_) Continue(); return true; } if (k == Keys.F) { flip = !flip; return true; } return false;
        }
        int[] was = new int[3]; void Undo() { setup = false; level = was[0]; levelW = was[1]; levelB = was[2]; }
        void Again() { if (!setup) was = new[] { level, levelW, levelB }; setWatch = watch; setup = true; sel = -1; promo = null; held = drag = false; StopLine(); }

        /* ==== the page: buttons ==== */
        readonly List<Hit> plain = new List<Hit>(), picks = new List<Hit>(); readonly HashSet<Hit> lit = new HashSet<Hit>(); List<Hit> bars = new List<Hit>();
        int PX { get { return R.X + 468; } }
        Hit Add(List<Hit> all, List<Hit> kind, int x, int y, int w, int h, string label, Action act, bool on = false) { Hit b = new Hit { R = new Rectangle(x, y, w, h), Label = label, Do = delegate { if (now >= calm) act(); } }; all.Add(b); kind.Add(b); if (on) lit.Add(b); return b; }
        void Trio(List<Hit> all, int y, string[] names, int chosen, Action<int> set) { int w = (278 - 6 * (names.Length - 1)) / names.Length; for (int i = 0; i < names.Length; i++) { int n = i; Add(all, picks, PX + i * (w + 6), y, w, 28, names[i], delegate { set(n); }, i == chosen); } }
        void Strength(List<Hit> all, int y, string id, int chosen, Action<int> set) { for (int i = 0; i < Levels.Length; i++) { int n = i; Add(all, bars, PX + i * 25 + 1, y, 25, 30, id + i, delegate { set(n); }, i <= chosen); } }
        public override void Lay(List<Hit> hits)
        {
            if (train != null) { if (!Quarter) train.Lay(hits); return; } plain.Clear(); picks.Clear(); bars.Clear(); lit.Clear(); int y = R.Y;
            if (promo != null)
            {
                Rectangle t = At(promo.Value.T); bool up = t.Y < Board.Y + 200;
                for (int i = 0; i < 4; i++) { int p = 5 - i; Mv m = new Mv(promo.Value.F, promo.Value.T, p); hits.Add(new Hit { R = new Rectangle(t.X, up ? t.Y + i * 52 : t.Y - i * 52, 52, 52), Label = "promo" + p, Do = delegate { Commit(m, true); } }); }
            }
            if (Quarter) return;
            if (file == "")
            {
                bool busy = loader != null && !loader.Done; Hit b = Add(hits, plain, PX, y + 330, 278, 32, busy ? "CANCEL" : loader != null ? "TRY AGAIN" : "GET STOCKFISH", delegate { if (demo) return; if (busy) { loader.Stop(); loader = null; } else loader = new Loader(); }); b.Style = busy ? 0 : 1;
                Add(hits, plain, PX, y + 370, 136, 28, "OPEN FOLDER", delegate { if (demo) return; try { Directory.CreateDirectory(Folder); Process.Start("explorer.exe", "\"" + Folder + "\""); } catch { } });
                Add(hits, plain, PX + 142, y + 370, 136, 28, "LOOK AGAIN", delegate { if (!demo) file = FindEngine(); }); return;
            }
            if (home == null && (!playing || setup))
            {
                Add(hits, plain, PX + 178, y + 20, 100, 28, TrainWord, Train);
                Trio(hits, y + 66, new[] { "PLAY", "WATCH" }, setWatch ? 1 : 0, i => setWatch = i == 1);
                if (!setWatch)
                {
                    Trio(hits, y + 136, new[] { "WHITE", "BLACK", "RANDOM" }, setSide, i => setSide = i); Strength(hits, y + 212, "play", level, i => level = i);
                    Add(hits, picks, PX, y + 292, 278, 28, lesson ? "LESSON ON" : "LESSON OFF", Teach, lesson);
                }
                else { Strength(hits, y + 142, "white", levelW, i => levelW = i); Strength(hits, y + 222, "black", levelB, i => levelB = i); Trio(hits, y + 292, Paces, speed, Pace); }
                if (playing) { Add(hits, plain, PX, y + 446, 88, 28, "BACK", Undo); Add(hits, plain, PX + 94, y + 446, 184, 28, "START", Start).Style = 1; } else Add(hits, plain, PX, y + 442, 278, 32, "START", Start).Style = 1;
                return;
            }
            if (trouble != "") Add(hits, plain, Card.X + 12, Card.Y + 188, 254, 28, "TRY AGAIN", delegate { trouble = ""; falls = 0; retryAt = 0; }).Style = 1;
            else if (learn != null && learn.Ready && !watch)
            {
                if (!learn.Free) Add(hits, plain, Card.X + 12, Card.Y + 194, learn.Line.Count > 1 ? 130 : 254, 28, home == null ? "CONTINUE" : queue.Count > 0 ? "NEXT" : "FINISH", Continue).Style = 1;
                if (learn.Line.Count > 1) Add(hits, plain, Card.X + (learn.Free ? 12 : 148), Card.Y + 194, learn.Free ? 254 : 118, 28, line != null ? "STOP LINE" : "SHOW LINE", ShowLine);
            }
            if (home != null) { Add(hits, plain, PX, y + 446, 278, 28, home.playing && !home.setup ? "BACK TO THE GAME" : "BACK", Return).Style = playing ? 0 : 1; return; }
            if (watch)
            {
                Trio(hits, y + 412, Paces, speed, Pace); Hit p = Add(hits, plain, PX, y + 446, 136, 28, paused ? "RESUME" : "PAUSE", delegate { paused = !paused; }); p.Style = paused ? 1 : 0; p.Off = over != "";
                Add(hits, plain, PX + 142, y + 446, 136, 28, "NEW GAME", Again); return;
            }
            Add(hits, plain, PX, y + 412, 88, 28, TrainWord, Train);
            Add(hits, plain, PX, y + 446, 88, 28, "TAKE BACK", Back).Off = !CanBack; Add(hits, plain, PX + 95, y + 446, 88, 28, "NEW GAME", Again); Add(hits, picks, PX + 190, y + 446, 88, 28, lesson ? "LESSON ON" : "LESSON OFF", Teach, lesson);
        }
        string TrainWord { get { int n = book.Due(Today).Count; return n > 0 ? "TRAIN " + n : "TRAIN"; } }
        void Pace(int i) { speed = i; Keep("speed", i); }

        /* ==== the page: drawing ==== */
        // Own set, on a 64 grid: white is solid with cut lines, black is an open outline.
        static GraphicsPath Body(int p)
        {
            GraphicsPath g = new GraphicsPath(FillMode.Winding); Action<float[]> poly = a => { PointF[] q = new PointF[a.Length / 2]; for (int i = 0; i < q.Length; i++) q[i] = new PointF(a[2 * i], a[2 * i + 1]); g.AddPolygon(q); };
            if (p == 1) { g.AddEllipse(24, 14, 16, 16); poly(new float[] { 26, 31, 38, 31, 39, 37, 43, 46, 21, 46, 25, 37 }); }
            else if (p == 2)
            {
                g.AddLines(new[] { new PointF(20, 46), new PointF(23, 38), new PointF(31, 31), new PointF(31, 28), new PointF(24, 30), new PointF(18, 35), new PointF(12, 31), new PointF(14, 25), new PointF(21, 16), new PointF(23, 7), new PointF(29, 12) });
                g.AddBezier(29, 12, 41, 11, 48, 24, 45, 46); g.CloseFigure();
            }
            else if (p == 3) { g.AddEllipse(28.7f, 6, 6.6f, 6.6f); g.StartFigure(); g.AddBezier(32, 13, 40, 18, 46, 28, 38, 36); g.AddLine(38, 36, 42, 46); g.AddLine(42, 46, 22, 46); g.AddLine(22, 46, 26, 36); g.AddBezier(26, 36, 18, 28, 24, 18, 32, 13); g.CloseFigure(); }
            else if (p == 4) poly(new float[] { 17, 12, 24, 12, 24, 17, 28.5f, 17, 28.5f, 12, 35.5f, 12, 35.5f, 17, 40, 17, 40, 12, 47, 12, 47, 23, 41, 27, 43, 46, 21, 46, 23, 27, 17, 23 });
            else if (p == 5) { poly(new float[] { 11, 20, 20, 31, 21.5f, 14, 28, 29, 32, 11, 36, 29, 42.5f, 14, 44, 31, 53, 20, 46, 46, 18, 46 }); foreach (float[] c in new[] { new[] { 11f, 18 }, new[] { 21.5f, 11 }, new[] { 32f, 8 }, new[] { 42.5f, 11 }, new[] { 53f, 18 } }) g.AddEllipse(c[0] - 2.6f, c[1] - 2.6f, 5.2f, 5.2f); }
            else { poly(new float[] { 30, 4, 34, 4, 34, 8, 38, 8, 38, 12, 34, 12, 34, 20, 30, 20, 30, 12, 26, 12, 26, 8, 30, 8 }); g.StartFigure(); g.AddBezier(32, 25, 38, 15, 55, 19, 49, 33); g.AddLine(49, 33, 44, 46); g.AddLine(44, 46, 20, 46); g.AddLine(20, 46, 15, 33); g.AddBezier(15, 33, 9, 19, 26, 15, 32, 25); g.CloseFigure(); }
            float o = p == 1 ? 18 : 15; poly(new float[] { o + 1, 48, 63 - o, 48, 64 - o + 1, 55, o - 1, 55 }); return g;
        }
        static readonly float[][][] Cuts = { null, new[] { new float[] { 27, 36, 37, 36 } }, new[] { new float[] { 22, 21, 25, 20 }, new float[] { 34, 17, 39, 24, 39, 41 } }, new[] { new float[] { 32, 19, 32, 29 }, new float[] { 27.5f, 24, 36.5f, 24 }, new float[] { 27, 40, 37, 40 } }, new[] { new float[] { 25, 27, 39, 27 }, new float[] { 25, 41, 39, 41 } }, new[] { new float[] { 21, 36, 43, 36 }, new float[] { 22, 41, 42, 41 } }, new[] { new float[] { 32, 27, 32, 36 }, new float[] { 21, 40, 43, 40 } } };
        static readonly Dictionary<int, Bitmap> art = new Dictionary<int, Bitmap>(); static Bitmap field; static string artKey = "", fieldKey = "";
        static Bitmap Art(int piece, int size)
        {
            string key = He.Key + PixelForm.K; if (key != artKey) { foreach (Bitmap b in art.Values) b.Dispose(); art.Clear(); artKey = key; }
            Bitmap r; int id = (piece + 6) * 1000 + size; if (art.TryGetValue(id, out r)) return r;
            int px = size * PixelForm.K; r = new Bitmap(px, px, PixelFormat.Format32bppPArgb); Skin t = He.T; int p = Math.Abs(piece);
            using (Graphics g = Graphics.FromImage(r)) using (GraphicsPath b = Body(p))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half; g.ScaleTransform(px / 64f, px / 64f); g.TranslateTransform(0, 1.5f); bool small = size < 30; Color ink = piece > 0 ? t.Fg : t.Invert, cut = piece > 0 ? t.Invert : t.Fg2;
                if (!small) using (Pen rim = new Pen(He.A(t.Invert, 0.75), 6)) { rim.LineJoin = LineJoin.Round; g.DrawPath(rim, b); }
                using (Pen q = new Pen(piece > 0 ? t.Fg : He.Mix(t.Fg2, t.Fg, 0.3), small ? 5 : 3.4f)) { q.LineJoin = LineJoin.Round; if (piece < 0 || !small) g.DrawPath(q, b); }
                using (SolidBrush s = new SolidBrush(ink)) g.FillPath(s, b);
                if (!small) using (Pen q = new Pen(cut, 2)) foreach (float[] c in Cuts[p]) { PointF[] l = new PointF[c.Length / 2]; for (int i = 0; i < l.Length; i++) l[i] = new PointF(c[2 * i], c[2 * i + 1]); g.DrawLines(q, l); }
            }
            return art[id] = r;
        }
        static void Piece(Graphics g, int piece, double x, double y, int size = 52, double alpha = 1)
        {
            Bitmap b = Art(piece, size); int k = PixelForm.K; float fx = (float)Math.Round(x * k) / k, fy = (float)Math.Round(y * k) / k;
            if (alpha >= 1) { g.DrawImage(b, new RectangleF(fx, fy, size, size), new RectangleF(0, 0, b.Width, b.Height), GraphicsUnit.Pixel); return; }
            using (ImageAttributes a = new ImageAttributes()) { ColorMatrix m = new ColorMatrix(); m.Matrix33 = (float)alpha; a.SetColorMatrix(m); g.DrawImage(b, new Rectangle((int)fx, (int)fy, size, size), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, a); }
        }
        void Squares(Graphics g)
        {
            Skin t = He.T; string key = t.Key; if (key != fieldKey)
            {
                if (field != null) field.Dispose(); field = new Bitmap(416, 416, PixelFormat.Format32bppPArgb); fieldKey = key; Color dark = He.Mix(t.Surface, t.Strong, 0.12), light = He.Mix(t.Surface, t.Strong, 0.78);
                using (Graphics f = Graphics.FromImage(field)) for (int i = 0; i < 64; i++) { int x = i % 8 * 52, y = i / 8 * 52; He.Fill(f, t.Bg, x, y, 52, 52); He.Fill(f, (i % 8 + i / 8) % 2 == 0 ? light : dark, x, y, 51, 51); }
            }
            g.DrawImage(field, new Rectangle(Board.X, Board.Y, 416, 416), 0, 0, 416, 416, GraphicsUnit.Pixel); Rectangle r = Board; r.Inflate(1, 1); He.Fill(g, t.Strong, r.X, r.Y, r.Width, 1); He.Fill(g, t.Strong, r.X, r.Bottom - 1, r.Width, 1); He.Fill(g, t.Strong, r.X, r.Y, 1, r.Height); He.Fill(g, t.Strong, r.Right - 1, r.Y, 1, r.Height);
            for (int i = 0; i < 8; i++) { Rectangle a = At(Down ? i * 8 : i * 8 + 7), b = At(Down ? i : 56 + i); He.Text(g, (i + 1).ToString(), He.Small, t.Fg3, a.X + 3, a.Y + 1); string c = ((char)('a' + i)).ToString(); He.Text(g, c, He.Small, t.Fg3, b.Right - 2 - He.Width(c, He.Small), b.Bottom - 15); }
        }
        // An arrow that grows from square to square, with a dark rim so that it reads on top of pieces.
        void Arrow(Graphics g, Mv m, Color c, double grow, bool dashed)
        {
            if (grow <= 0) return; Rectangle a = At(m.F), b = At(m.T); double x = a.X + 26, y = a.Y + 26, dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy); dx /= len; dy /= len; double end = 14 + (len - 28) * He.Quart(grow);
            SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; Func<double, double, PointF> P = (u, v) => new PointF((float)(x + dx * u - dy * v), (float)(y + dy * u + dx * v)); PointF[] head = { P(end, 0), P(end - 15, 9), P(end - 11, 0), P(end - 15, -9) };
            if (end - 12 > 14) { using (Pen p = new Pen(He.A(He.T.Bg, 0.85), 8)) g.DrawLine(p, P(12, 0), P(end - 11, 0)); using (Pen p = new Pen(c, 4)) { if (dashed) p.DashPattern = new[] { 2.2f, 1f }; g.DrawLine(p, P(14, 0), P(end - 11, 0)); } }
            using (Pen p = new Pen(He.A(He.T.Bg, 0.85), 4)) { p.LineJoin = LineJoin.Round; g.DrawPolygon(p, head); } using (SolidBrush s = new SolidBrush(c)) g.FillPolygon(s, head); g.SmoothingMode = old;
        }
        static Color Hue(int mark) { return mark == 0 ? He.T.Accent : mark >= 3 ? He.T.Tension : mark == 2 ? He.T.Fg : He.T.Fg2; }

        public override void Draw(Graphics g)
        {
            if (train != null) { train.R = R; train.Draw(g); return; }
            if (game.Count == 0) game.Add(Root(Pos.First)); Skin t = He.T; bool idle = !playing || file == ""; Node n = Cur; int from = -1, to = -1; bool show = false; if (game.Count > 1) { from = n.M.F; to = n.M.T; } else if (ex != null && ex.Before != "") { from = Pos64(ex.Before); to = Pos64(ex.Before.Substring(2)); }
            if (line != null) { n = line[lineAt]; from = lineAt > 0 ? n.M.F : -1; to = lineAt > 0 ? n.M.T : -1; } else if (peek && learn != null) { n = learn.To; from = n.M.F; to = n.M.T; show = true; } else show = learn != null && learn.Ready && !learn.Free && !learn.Only && !learn.Failed && glides.Count == 0;
            Squares(g); Pos p = n.P; double lt = learn == null ? 9 : peek || !Moves() ? 9 : now - learn.Since - learn.Wait;
            foreach (int s in new[] { from, to }) if (s >= 0) { Rectangle r = At(s); He.Fill(g, He.A(t.Accent, 0.13), r.X, r.Y, 51, 51); He.Brackets(g, new Rectangle(r.X + 2, r.Y + 2, 47, 47), He.A(t.Accent, 0.5), 6); }
            if (cheer >= 0 && Moves()) Ripple(g, now - cheer);
            if (p.Check && glides.Count == 0) { Rectangle r = At(p.King(p.White)); He.Fill(g, He.A(t.Tension, 0.2), r.X, r.Y, 51, 51); He.Brackets(g, new Rectangle(r.X, r.Y, 51, 51), t.Tension, 12); }
            if (sel >= 0 && line == null && !peek) Targets(g);
            for (int s = 0; s < 64; s++)
            {
                int k = p.B[s]; if (k == 0 || glides.Any(a => a.T == s) || drag && s == sel) continue;
                if (promo != null && s == promo.Value.F) continue; Rectangle r = At(s); Piece(g, k, r.X, r.Y);
            }
            foreach (Glide a in glides) { if (a.Prey >= 0) { Rectangle r = At(a.Prey); Piece(g, a.Gone, r.X, r.Y); } }
            foreach (Glide a in glides) Moving(g, a);
            if (idle || setup) He.Fill(g, He.A(t.Bg, 0.42), Board.X, Board.Y, 416, 416);
            if (show) Compare(g, lt); if (drag && sel >= 0) { Rectangle r = At(Math.Max(0, sel)); Piece(g, p.B[sel], r.X, r.Y, 52, 0.25); Piece(g, p.B[sel], mouse.X - 26, mouse.Y - 28); }
            if (cheer >= 0 && Moves()) Cross(g, now - cheer); if (cheer >= 0 && !broke && learn != null && Moves()) { Mv? m = learn.From.P.Read(learn.Old.Move); if (m != null) Arrow(g, m.Value, t.Tension, (now - learn.Since) / 0.2, true); } if (promo != null) Choose(g);
            if (line != null) { string s = lineAt == 0 ? "THE BETTER LINE" : "THE BETTER LINE  " + lineAt + "/" + (line.Count - 1); if (learn != null && learn.Mark == 0) s = s.Replace("BETTER", "BEST"); Tag(g, s, Board.X + 208, Board.Y + 4, true); }
            if (banner && over != "") Finish(g); if (file == "" && loader != null && !loader.Done) Beam(g);
            Trays(g, p, idle); if (!idle && (watch || lesson)) Gauge(g);
            if (Quarter) return;
            if (file == "") Install(g); else if (home == null && (idle || setup)) Choices(g); else Side(g); foreach (Hit h in picks) Toggle(g, h); foreach (Hit h in bars) Notch(g, h); foreach (Hit h in plain) Host.Btn(g, h);
        }
        void Targets(Graphics g)
        {
            Skin t = He.T; Rectangle q = At(sel); He.Fill(g, He.A(t.Accent, 0.2), q.X, q.Y, 51, 51); He.Brackets(g, new Rectangle(q.X, q.Y, 51, 51), t.Accent, 12);
            foreach (int s in Cur.Legal.Where(m => m.F == sel).Select(m => m.T).Distinct())
            {
                Rectangle r = At(s); bool take = Cur.P.B[s] != 0 || s == Cur.P.Ep && Math.Abs((int)Cur.P.B[sel]) == 1; if (s == hover) He.Fill(g, He.A(t.Accent, 0.24), r.X, r.Y, 51, 51);
                if (take) { He.Brackets(g, new Rectangle(r.X + 1, r.Y + 1, 49, 49), t.Accent, 15); He.Brackets(g, new Rectangle(r.X + 2, r.Y + 2, 47, 47), t.Accent, 14); }
                else { He.Fill(g, t.Bg, r.X + 20, r.Y + 20, 11, 11); He.Fill(g, t.Accent, r.X + 22, r.Y + 22, 7, 7); }
            }
        }
        PointF Way(Glide a, double u)
        {
            Rectangle f = At(a.F), t = At(a.T); if (!a.Hop) return new PointF((float)(f.X + (t.X - f.X) * u), (float)(f.Y + (t.Y - f.Y) * u));
            bool wide = Math.Abs(t.X - f.X) > Math.Abs(t.Y - f.Y); double one = He.Clamp(u / 0.64), two = He.Clamp((u - 0.64) / 0.36); // a knight goes two and then one
            return wide ? new PointF((float)(f.X + (t.X - f.X) * one), (float)(f.Y + (t.Y - f.Y) * two)) : new PointF((float)(f.X + (t.X - f.X) * two), (float)(f.Y + (t.Y - f.Y) * one));
        }
        void Moving(Graphics g, Glide a)
        {
            double u = He.Quad((now - a.At) / a.Long); PointF p = Way(a, u);
            for (int i = 7; i > 0; i--) { double v = u - i * 0.055; if (v < 0) continue; PointF q = Way(a, v); He.Fill(g, He.A(He.T.Accent, 0.34 * (1 - i / 8.0)), q.X + 24, q.Y + 24, 4, 4); }
            Piece(g, a.Piece, p.X, p.Y);
        }
        void Compare(Graphics g, double at)
        {
            Learn l = learn; Skin t = He.T; if (l.Mark == 0) { Arrow(g, l.To.M, t.Accent, Moves() ? at / 0.35 : 1, false); if (cheer < 0 || !Moves() || at > 0.45) Lock(g, l); return; }
            double b = (at - 0.35) / 0.45; Arrow(g, l.To.M, Hue(l.Mark), at / 0.35, true); int piece = l.From.P.B[l.Best.F]; Rectangle r = At(l.Best.T);
            if (b > 0.8 && l.To.P.B[l.Best.T] == 0) Piece(g, l.Best.P > 0 ? l.Best.P * Math.Sign(piece) : piece, r.X, r.Y, 52, 0.45);
            Arrow(g, l.Best, t.Accent, b, false); if (b > 0.8) { He.Brackets(g, new Rectangle(r.X, r.Y, 51, 51), t.Accent, 14); He.Brackets(g, new Rectangle(r.X + 1, r.Y + 1, 49, 49), t.Accent, 13); }
        }
        // The square is locked: brackets, a short line and a tag, like Vizor's target lock on the screen.
        void Lock(Graphics g, Learn l)
        {
            Skin t = He.T; Rectangle r = At(l.To.M.T); He.Brackets(g, new Rectangle(r.X, r.Y, 51, 51), t.Accent, 14); He.Brackets(g, new Rectangle(r.X + 1, r.Y + 1, 49, 49), t.Accent, 13);
            string s = "LOCKED  " + l.To.San + "  " + l.MineS.Text; int w = (int)He.Width(s, He.MonoB) + 18; bool right = r.Right + 12 + w < Board.Right, below = r.Y < Board.Y + 40; int x = right ? r.Right + 12 : r.X - 12 - w, y = below ? r.Bottom - 12 : r.Y - 10;
            He.Fill(g, t.Accent, right ? r.Right - 2 : r.X - 12, y + 10, 14, 1); He.Box(g, new Rectangle(x, y, w, 22), t.Bg, t.Accent); double ms = cheer < 0 || !Moves() ? 9999 : (now - cheer) * 1000; He.Print(g, s, He.MonoB, t.Fg, t.Accent, x + 9, y + 3, ms, 450, 260);
        }
        // Light runs outwards through the squares of the board from the one that was hit.
        void Ripple(Graphics g, double u)
        {
            if (learn == null) return; Rectangle c = At(learn.To.M.T); Color a = He.T.Accent;
            for (int s = 0; s < 64; s++) { Rectangle r = At(s); double dx = (r.X - c.X) / 52.0, dy = (r.Y - c.Y) / 52.0, d = Math.Sqrt(dx * dx + dy * dy), v = (u - 0.3 - d * 0.075) / 0.42; if (v <= 0 || v >= 1) continue; double k = Math.Sin(v * Math.PI); int e = (int)(9 * (1 - k)); He.Fill(g, He.A(a, k * (0.5 - d * 0.028)), r.X + e, r.Y + e, 51 - 2 * e, 51 - 2 * e); }
        }
        // Four sight lines run in from the edges and meet at the square.
        void Cross(Graphics g, double u)
        {
            if (learn == null || u < 0 || u > 0.75) return; Rectangle r = At(learn.To.M.T), b = Board; double k = He.Quart(u / 0.3), fade = u < 0.4 ? 1 : 1 - (u - 0.4) / 0.35; Color c = He.A(He.T.Accent, fade); float x = r.X + 25, y = r.Y + 25, off = (float)(200 * (1 - k));
            float l = (float)((r.X - b.X) * k), rr = (float)((b.Right - r.Right) * k), up = (float)((r.Y - b.Y) * k), d = (float)((b.Bottom - r.Bottom) * k);
            He.Fill(g, c, b.X, y, l, 1); He.Fill(g, c, b.Right - rr, y, rr, 1); He.Fill(g, c, x, b.Y, 1, up); He.Fill(g, c, x, b.Bottom - d, 1, d);
            for (int i = 1; i < 32; i++) { float p = i * 13; if (p < l || p > 416 - rr) He.Fill(g, c, b.X + p, y - 2, 1, 5); if (p < up || p > 416 - d) He.Fill(g, c, x - 2, b.Y + p, 5, 1); }
            if (off > 2) He.Brackets(g, Rectangle.Intersect(Rectangle.Inflate(r, (int)off, (int)off), b), c, 18);
        }
        void Choose(Graphics g)
        {
            Skin t = He.T; He.Fill(g, He.A(t.Bg, 0.5), Board.X, Board.Y, 416, 416);
            for (int p = 5; p > 1; p--) { Hit h = Host.Find("promo" + p); if (h == null) continue; bool hot = Host.Hot(h); He.Box(g, h.R, hot ? t.Focus : t.Surface, hot ? t.Accent : t.Strong); Piece(g, p * (Cur.P.White ? 1 : -1), h.R.X, h.R.Y); if (hot) He.Brackets(g, h.R, t.Accent, 12); }
        }
        void Tag(Graphics g, string s, int mid, int y, bool lit) { int w = (int)He.Width(s, He.MonoB) + 20; He.Box(g, new Rectangle(mid - w / 2, y, w, 22), He.T.Bg, lit ? He.T.Accent : He.T.Strong); He.Text(g, s, He.MonoB, He.T.Fg, mid - w / 2 + 10, y + 3); }
        void Beam(Graphics g) { double u = Moves() ? (1 - Math.Cos(now * 1.6)) / 2 : 0.5; float y = Board.Y + (float)(414 * u); He.Fill(g, He.A(He.T.Accent, 0.12), Board.X, y - 10, 416, 21); He.Fill(g, He.T.Accent, Board.X, y, 416, 1); }
        string Verdict { get { string o = over; return o != "mate" ? "DRAW" : watch ? (Cur.P.White ? "BLACK WINS" : "WHITE WINS") : Cur.P.White == white ? "STOCKFISH WINS" : "YOU WIN"; } }
        string Reason { get { string o = over; return o == "mate" ? "Checkmate in " + (game.Count) / 2 + " moves" : o == "stalemate" ? "Stalemate: no legal move and no check" : o == "material" ? "Not enough pieces left to give mate" : o == "repetition" ? "The same position came up three times" : "Fifty moves without a capture or a pawn move"; } }
        void Finish(Graphics g)
        {
            Skin t = He.T; double ms = Moves() ? (now - overAt) * 1000 : 9999; int h = (int)(118 * He.Quart(ms / 260)), y = Board.Y + 208 - h / 2; He.Fill(g, He.A(t.Bg, 0.93), Board.X, y, 416, h); He.Fill(g, t.Accent, Board.X, y, 416, 1); He.Fill(g, t.Accent, Board.X, y + h - 1, 416, 1); if (h < 110) return;
            string v = Verdict; float w = 0; foreach (char c in v) w += He.Width(c.ToString(), He.Title) + 3; He.Track(g, v, He.Title, t.Fg, Board.X + 208 - w / 2, y + 14, 3); string s = Reason; He.Print(g, s, He.Prose, t.Fg2, t.Accent, Board.X + 208 - He.Width(s, He.Prose) / 2, y + 45, ms, 160, 260);
            List<Node> l = game.Where(n => n.Mark >= 0).ToList(); string sum = l.Count == 0 ? "" : l.Count(n => n.Mark == 0) + " best, " + l.Count(n => n.Mark == 1) + " good, " + l.Count(n => n.Mark == 2) + " inaccurate, " + l.Count(n => n.Mark == 3) + " mistakes, " + l.Count(n => n.Mark == 4) + " blunders";
            He.Text(g, sum, He.Small, t.Fg2, Board.X + 208 - He.Width(sum, He.Small) / 2, y + 68); s = "Click to look at the final position"; He.Text(g, s, He.Small, t.Fg3, Board.X + 208 - He.Width(s, He.Small) / 2, y + 90); Rectangle b = new Rectangle(Board.X + 6, y + 6, 404, h - 12); He.Brackets(g, b, t.Accent, 12);
        }

        /* ---- around the board ---- */
        static readonly int[] Worth = { 0, 1, 3, 3, 5, 9, 0 }, Set = { 0, 8, 2, 2, 2, 1, 1 };
        void Trays(Graphics g, Pos p, bool idle)
        {
            Skin t = He.T; string sf = eng != null && eng.State == "ready" ? eng.Name : "Stockfish";
            for (int side = 0; side < 2; side++)
            {
                bool w = side == 0 ? Down : !Down, me = !watch && w == white; int y = side == 0 ? Board.Bottom + 8 : R.Y + 9; float x = Board.X; bool turn = !idle && over == "" && p.White == w && line == null;
                He.Fill(g, w ? t.Fg : t.Bg, x, y + 3, 9, 9); He.Fill(g, w ? t.Fg : t.Fg2, x, y + 3, 9, 1); He.Fill(g, w ? t.Fg : t.Fg2, x, y + 11, 9, 1); He.Fill(g, w ? t.Fg : t.Fg2, x, y + 3, 1, 9); He.Fill(g, w ? t.Fg : t.Fg2, x + 8, y + 3, 1, 9);
                string who = idle ? (w ? "White" : "Black") : me ? "You" : home != null ? "Opponent" : sf + ", " + Levels[!watch ? level : w ? levelW : levelB].Say.Replace("Full", "full").Replace("Novice", "novice").Replace("Learner", "learner"); He.Text(g, who, He.Small, turn ? t.Fg : t.Fg3, x + 16, y); x += 16 + He.Width(who, He.Small);
                if (turn) { He.Fill(g, t.Accent, x + 7, y + 5, 5, 5); } int diff = 0; float right = Board.Right; List<int> got = new List<int>();
                for (int k = 1; k < 6; k++) { int mine = p.B.Count(b => b == (w ? k : -k)), his = p.B.Count(b => b == (w ? -k : k)); diff += (mine - his) * Worth[k]; for (int i = his; i < Set[k]; i++) got.Add(w ? -k : k); }
                if (diff > 0) { string d = "+" + diff; right -= He.Width(d, He.SmallB); He.Text(g, d, He.SmallB, t.Fg2, right, y); right -= 6; }
                int kind = 0; for (int i = got.Count - 1; i >= 0; i--) { right -= kind == 0 || kind == got[i] ? 10 : 15; kind = got[i]; Piece(g, got[i], right - 8, y - 2, 18); }
            }
        }
        Score Seen { get { if (watch) { for (int i = game.Count - 1; i >= 0; i--) if (game[i].Eval != null) return game[i].Eval; return null; } return learn != null && learn.Ready && learn.MineS != null ? learn.MineS.For(white) : null; } }
        double needle = 0.5;
        // White's share of the game after the last reading. In a game it moves only with a lesson, so it gives nothing away.
        void Gauge(Graphics g)
        {
            Skin t = He.T; Score s = Seen; Rectangle r = new Rectangle(R.X + 13, Board.Y - 1, 10, 418); He.Box(g, r, t.Muted, t.Border); if (s == null) return; needle = Moves() && !demo ? He.Ease(needle, s.Share, 7, 0.016) : s.Share; int h = (int)Math.Round(needle * 412);
            if (Down) He.Fill(g, t.Fg2, r.X + 3, r.Bottom - 3 - h, 4, h); else He.Fill(g, t.Fg2, r.X + 3, r.Y + 3, 4, h); He.Fill(g, t.Accent, r.X - 2, Down ? r.Bottom - 4 - h : r.Y + 3 + h, 14, 2); He.Fill(g, t.Strong, r.X - 3, r.Y + 208, 3, 1);
        }

        /* ---- the panel ---- */
        void Head(Graphics g, string act, string title, string right, bool hot)
        {
            Skin t = He.T; double ms = Moves() ? now * 1000 : 700; float x = PX; if (act == "wait" || act == "done" || act == "idle") He.Glyph(g, act, hot ? t.Accent : t.Fg3, x + 1, R.Y + 11, 0); else He.Act(g, act, t.Accent, x - 3, R.Y + 6, ms);
            He.Text(g, title, He.MonoB, t.Fg, x + 24, R.Y + 9); He.Text(g, right, He.Small, t.Fg3, PX + 278 - He.Width(right, He.Small), R.Y + 10);
        }
        void Side(Graphics g)
        {
            Skin t = He.T; Learn l = learn; bool study = l != null && !l.Ready; int depth = 0; if (study) { Search s = l.Mine ?? l.From.Best; if (s != null && s.Last != null) depth = s.Last.Depth; }
            if (home != null && trouble == "" && !study) { bool hit = l != null && l.Mark == 0 && !l.Failed; Head(g, ex == null || hit ? "done" : "wait", ex == null ? "TRAINING" : l == null ? Cur.P.Check ? "CHECK, YOUR MOVE" : "YOUR MOVE" : hit ? "LOCKED ON" : "TAKE YOUR TIME", ex == null ? "" : l == null ? twice ? "once more" : queue.Count + 1 + " to go" : l.Word, true); }
            else if (trouble != "") Head(g, "idle", "ENGINE STOPPED", "", false); else if (study) Head(g, "read", "READING YOUR MOVE", depth > 0 ? "depth " + depth : eng == null || eng.State == "start" ? "starting engine" : "", true); else if (over != "") Head(g, "done", Verdict, "", true);
            else if (watch) Head(g, paused ? "idle" : "search", paused ? "PAUSED" : (Cur.P.White ? "WHITE" : "BLACK") + " THINKS", "", !paused); else if (Mine) Head(g, "wait", Cur.P.Check ? "CHECK, YOUR MOVE" : "YOUR MOVE", "", true); else if (Held) Head(g, "wait", l.Mark == 0 ? "LOCKED ON" : "TAKE YOUR TIME", "", true); else Head(g, "search", "ENGINE THINKS", "", true);
            Rectangle c = Card; Color edge = l != null && l.Ready && !l.Free ? l.Mark >= 3 ? He.Mix(t.Strong, t.Tension, 0.6) : l.Mark == 0 && !l.Only && !l.Failed ? t.Accent : t.Strong : t.Border; He.Box(g, c, t.Surface, edge);
            if (trouble != "") { He.Text(g, "Engine trouble", He.Title, t.Tension, c.X + 12, c.Y + 12); Lines(g, trouble + " Try again, or open this page anew.", c.X + 12, c.Y + 44, 254, 5, t.Fg2); }
            else if (watch) Curve(g, c); else if (l == null && home != null) Ask(g, c); else if (l == null) Empty(g, c); else if (!l.Ready) Reading(g, c); else Lesson(g, c, l);
            if (home != null) { Progress(g, c.Bottom + 10); return; } MovesList(g, c.Bottom + 10, R.Y + 404); if (watch) return;
            int n = book.Due(Today).Count; He.Text(g, l != null && l.Kept ? "kept for tomorrow" : n == 1 ? "position due today" : n > 0 ? "positions due today" : book.All.Count > 0 ? "nothing due today" : "no positions kept yet", He.Small, t.Fg3, PX + 98, R.Y + 418);
        }
        // What an exercise says before the move. It must not tell how bad the old move was, or which one.
        static string[] Question(Drill d) { return new[] { "You played this position on " + Trainer.On(d.Made, Today) + ". Find a better move.", d.BeforeSan == "" ? "" : "The last move was " + d.BeforeSan + ".", d.Step + " of " + Trainer.Reviews + " reviews solved" }; }
        void Ask(Graphics g, Rectangle c)
        {
            Skin t = He.T; float mid = c.X + 139; int y = c.Y + 122; Action<string, Font, Color, int> put = (s, f, k, step) => { foreach (string w in He.Wrap(s, f, f == He.Name ? 254 : 236)) { He.Text(g, w, f, k, mid - He.Width(w, f) / 2, y); y += step; } }; Aim(g, mid, c.Y + 66, 32, ex != null ? t.Strong : t.Border);
            if (ex != null) { string[] q = Question(ex); string on = Trainer.On(ex.Made, Today); foreach (string w in q[0].Replace(on, on.Replace(' ', '\u00a0')).Replace(". F", ".\nF").Split('\n')) put(w, He.Name, t.Fg, 20); y += 4; if (q[1] != "") put(q[1], He.Prose, t.Fg3, 18); Pips(g, c.X + 12, c.Bottom - 19, ex.Step, 9999); He.Text(g, q[2], He.Small, t.Fg3, c.Right - 12 - He.Width(q[2], He.Small), c.Bottom - 24); return; }
            DateTime? next = book.Next(Today); string back = next == null ? "" : "The next one comes back on " + Trainer.On(next.Value, Today) + ".";
            put(tried > 0 ? "Done for today" : book.All.Count == 0 ? "No positions yet" : "Nothing due today", He.Title, t.Fg, 30);
            put(tried > 0 ? right + " of " + tried + " solved at the first try. " + back : book.All.Count == 0 ? "When a lesson finds a mistake in your game, the position is kept and comes back here from the next day on." : back != "" ? back : "Every position is learned.", He.Prose, t.Fg2, 18);
        }
        // One mark per review; the newest one lights up last.
        void Pips(Graphics g, float x, float y, int n, double ms) { for (int i = 0; i < Trainer.Reviews; i++) { He.Fill(g, He.T.Strong, x + i * 14, y, 11, 4); if (i < n) He.Fill(g, He.T.Accent, x + i * 14, y, (float)(11 * (i == n - 1 ? He.Quart((ms - 700) / 400) : 1)), 4); } }
        void Progress(Graphics g, int y)
        {
            Skin t = He.T; DateTime day = Today; int due = book.Due(day).Count, done = book.All.Count(d => d.Learned); He.Text(g, "PROGRESS", He.SmallB, t.Fg3, PX, y); He.Fill(g, t.Border, PX + 64, y + 8, 214, 1); int[] n = { due, book.All.Count - due - done, done }; string[] w = { "due today", "learning", "learned" };
            for (int i = 0; i < 3; i++) { He.Text(g, n[i].ToString(), He.Title, t.Fg, PX + i * 98, y + 18); He.Text(g, w[i], He.Small, t.Fg3, PX + i * 98, y + 41); }
            y += 66; He.Text(g, "LAST 14 DAYS", He.SmallB, t.Fg3, PX, y); string[] key = { "solved", "not yet" }; Color[] hue = { t.Accent, t.Fg3 }; float x = PX + 278; for (int i = 1; i >= 0; i--) { x -= He.Width(key[i], He.Small); He.Text(g, key[i], He.Small, t.Fg3, x, y); x -= 11; He.Fill(g, hue[i], x, y + 5, 7, 7); x -= 12; }
            int most = 6; for (int i = 0; i < 14; i++) most = Math.Max(most, book.Day(day.AddDays(-i)).Sum()); y += 62;
            for (int i = 0; i < 14; i++) { int[] v = book.Day(day.AddDays(i - 13)); float h = 40f * v[0] / most, m = 40f * v[1] / most, a = PX + i * 20; He.Fill(g, t.Strong, a, y, 18, 1); if (h > 0) He.Fill(g, t.Accent, a, y - h, 18, h); if (m > 0) He.Fill(g, t.Fg3, a, y - h - m - (h > 0 ? 1 : 0), 18, m); }
            He.Text(g, Trainer.On(day.AddDays(-13), day), He.Small, t.Fg3, PX, y + 4); He.Text(g, "today", He.Small, t.Fg3, PX + 278 - He.Width("today", He.Small), y + 4);
        }
        int Lines(Graphics g, string s, float x, float y, float w, int max, Color c) { List<string> l = He.Wrap(s, He.Prose, w); for (int i = 0; i < l.Count && i < max; i++) He.Text(g, l[i], He.Prose, c, x, y + i * 18); return Math.Min(max, l.Count); }
        void Empty(Graphics g, Rectangle c)
        {
            Skin t = He.T; Aim(g, c.X + 139, c.Y + 84, 34, lesson ? t.Strong : t.Border); string a = lesson ? "Your move comes first." : "The lesson is off.", b = lesson ? "After it you see what the engine would have played, and why it matters." : "Turn it on below to compare each of your moves with the engine's.";
            He.Text(g, a, He.Name, t.Fg, c.X + 139 - He.Width(a, He.Name) / 2, c.Y + 146); int i = 0; foreach (string s in He.Wrap(b, He.Prose, 240).Take(3)) He.Text(g, s, He.Prose, t.Fg3, c.X + 139 - He.Width(s, He.Prose) / 2, c.Y + 170 + 18 * i++);
        }
        static void Aim(Graphics g, float x, float y, float r, Color c)
        {
            SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; using (Pen p = new Pen(c, 1.4f)) { g.DrawEllipse(p, x - r, y - r, 2 * r, 2 * r); g.DrawEllipse(p, x - r * 0.45f, y - r * 0.45f, r * 0.9f, r * 0.9f); for (int i = 0; i < 24; i++) { double a = i * Math.PI / 12, o = r + (i % 6 == 0 ? 11 : 4); g.DrawLine(p, (float)(x + Math.Cos(a) * r), (float)(y + Math.Sin(a) * r), (float)(x + Math.Cos(a) * o), (float)(y + Math.Sin(a) * o)); } } g.SmoothingMode = old;
        }
        void Reading(Graphics g, Rectangle c)
        {
            Skin t = He.T; float x = c.X + 139, y = c.Y + 84; Aim(g, x, y, 34, t.Strong); SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; float d = Moves() ? (float)(now * 260 % 360) : 40;
            using (Pen p = new Pen(t.Accent, 2)) { g.DrawArc(p, x - 34, y - 34, 68, 68, d, 74); g.DrawArc(p, x - 15.3f, y - 15.3f, 30.6f, 30.6f, -d * 1.6f, 110); } g.SmoothingMode = old;
            string s = learn.To.San; He.Text(g, s, He.Title, t.Fg, x - He.Width(s, He.Title) / 2, c.Y + 144); s = "Comparing it with the best move here"; He.Text(g, s, He.Prose, t.Fg3, x - He.Width(s, He.Prose) / 2, c.Y + 174);
        }
        static string Pawns(int cp) { return (cp / 100.0).ToString(cp < 95 ? "0.0#" : "0.0", CultureInfo.InvariantCulture); }
        static string Explain(Learn l) { return l.Old != null ? Recall(l) : Plain(l); }
        static string Plain(Learn l)
        {
            if (l.Only) return "It was the only legal move, so there is nothing to compare."; if (l.Failed) return "The engine gave no reading for this move. The game goes on.";
            Score b = l.BestS, m = l.MineS; if (l.Mark == 0) return l.Best.Is(l.To.M) ? (l.Streak > 1 ? l.Streak + " best moves in a row. Exactly what the engine would play." : "Exactly what the engine would play.") : "As strong as the engine's own choice, " + l.BestSan + ".";
            if (m.Mate && m.V < 0 && !(b.Mate && b.V < 0)) return "This allows a forced mate in " + -m.V + "."; if (b.Mate && b.V > 0) return m.Mate && m.V > 0 ? "Mate in " + b.V + " was there. Yours takes " + m.V + "." : "There was a forced mate in " + b.V + ".";
            if (m.Mate) return "Mate cannot be stopped, but it could take longer."; string p = Pawns(l.Loss); return l.Mark == 1 ? "A sound move. The best one is " + p + " pawns better." : l.Mark == 2 ? "A small slip. It gives away " + p + " pawns." : l.Mark == 3 ? "This gives away " + p + " pawns." : "This throws away " + p + " pawns.";
        }
        void Lesson(Graphics g, Rectangle c, Learn l)
        {
            Skin t = He.T; double ms = l.Free || !Moves() ? 9999 : (now - l.Since) * 1000; float x = c.X + 12, w = 254; Color hue = l.Only || l.Failed ? t.Fg : Hue(l.Mark); Drill old = l.Old; string title = l.Only ? "ONLY MOVE" : l.Failed ? "NO READING" : old != null && l.Mark == 0 ? old.Learned ? "LEARNED" : "SOLVED" : old != null && l.Mark == 1 ? "CLOSE" : l.Mark == 0 && l.Best.Is(l.To.M) ? "BEST MOVE" : l.Mark == 0 ? "JUST AS GOOD" : Words[l.Mark];
            He.Fill(g, hue, c.X, c.Y, c.Width, 2); He.Print(g, title, He.Title, hue, t.Fg, x, c.Y + 10, ms, 0, 220); if (l.Only || l.Failed) { Lines(g, Explain(l), x, c.Y + 44, w, 3, t.Fg2); return; }
            if (old != null && l.Mark == 0) Pips(g, x + w - Trainer.Reviews * 14 + 3, c.Y + 20, old.Learned ? Trainer.Reviews : old.Step, ms); string cost = l.Mark == 0 ? old != null ? "" : (l.Streak > 1 ? "x" + l.Streak : "") : l.BestS.Mate || l.MineS.Mate ? "" : "-" + l.Loss + " cp"; He.Text(g, cost, He.MonoB, hue, x + w - He.Width(cost, He.MonoB), c.Y + 15);
            Lines(g, Explain(l), x, c.Y + 38, w, 2, t.Fg2); bool one = l.Mark == 0, then = one && old != null && !l.Same; if (then) { Row(g, x, c.Y + 111, "OLD", old.San, new Score { Mate = old.MoveMate, V = old.MoveV }, t.Tension, ms - 420, true); one = false; } Row(g, x, c.Y + (one ? 84 : 80), then ? "NOW" : "YOU", l.To.San, l.MineS, hue, ms - 120, !one && !then); if (!one && !then) Row(g, x, c.Y + 111, "BEST", l.BestSan, l.BestS, t.Accent, ms - 420, false);
            float y = one ? c.Y + 118 : c.Y + 143; if (l.Then != "") { He.Text(g, "THEN", He.SmallB, t.Fg3, x, y); int i = 0; foreach (string s in He.Wrap(l.Then, He.Mono, w - 42).Take(3)) He.Print(g, s, He.Mono, t.Fg, t.Accent, x + 42, y - 1 + 16 * i, ms, 600 + 140 * i++, 260); }
            
            double a = Auto(l); if (!l.Free && a > 0 && line == null) He.Fill(g, t.Accent, x, c.Bottom - 5, (float)(w * (1 - He.Clamp((now - l.Since) / a))), 1);
            if (l.Free && peek) He.Text(g, "SHOWN ON THE BOARD", He.Small, t.Accent, x + w - He.Width("SHOWN ON THE BOARD", He.Small), c.Bottom + 0 - 50 + 1);
        }
        // Name, move and worth, with a bar from the middle: right is good for you.
        void Row(Graphics g, float x, float y, string who, string san, Score s, Color c, double ms, bool dashed)
        {
            Skin t = He.T; for (int i = 0; i < 3; i++) if (!dashed || i != 1) He.Fill(g, c, x + i * 5, y + 6, dashed ? 4 : 5, 3); He.Text(g, who, He.Small, t.Fg3, x + 22, y); He.Text(g, san, He.MonoB, t.Fg, x + 58, y - 1); string v = s.Text; He.Text(g, v, He.MonoB, c, x + 254 - He.Width(v, He.MonoB), y - 1);
            float mid = x + 127; double k = (s.Share - 0.5) * 2 * He.Quart(ms / 500); He.Fill(g, t.Border, x, y + 19, 254, 3); float w = (float)(127 * Math.Abs(k)); He.Fill(g, c, k < 0 ? mid - w : mid, y + 19, w, 3); He.Fill(g, t.Fg2, mid, y + 17, 1, 7);
        }
        // Engine against engine: who was ahead at every move.
        void Curve(Graphics g, Rectangle c)
        {
            Skin t = He.T; Score s = Seen; string v = s == null ? "" : s.Text; He.Text(g, "WHO IS AHEAD", He.SmallB, t.Fg3, c.X + 12, c.Y + 11); He.Text(g, v, He.Title, t.Fg, c.Right - 12 - He.Width(v, He.Title), c.Y + 7); Rectangle r = new Rectangle(c.X + 12, c.Y + 40, 254, 152); He.Fill(g, t.Muted, r.X, r.Y, r.Width, r.Height);
            for (int i = 0; i < 5; i++) He.Fill(g, i == 2 ? t.Strong : t.Border, r.X, r.Y + i * 38 - (i == 4 ? 1 : 0), 254, 1); List<Node> l = game.Where(n => n.Eval != null).ToList(); float w = Math.Max(1, Math.Min(6, 254f / Math.Max(1, l.Count)));
            for (int i = 0; i < l.Count; i++) { float h = (float)((l[i].Eval.Share - 0.5) * 148), x = r.X + i * 254f / Math.Max(42, l.Count); bool end = i == l.Count - 1; He.Fill(g, end ? t.Accent : h > 0 ? He.A(t.Fg, 0.75) : He.A(t.Fg3, 0.8), x, h > 0 ? r.Y + 76 - h : r.Y + 77, Math.Max(1, Math.Min(5, 254f / Math.Max(42, l.Count) - 1)), Math.Max(1, Math.Abs(h))); }
            He.Text(g, "White", He.Small, t.Fg3, r.X + 4, r.Y + 3); He.Text(g, "Black", He.Small, t.Fg3, r.X + 4, r.Bottom - 17); He.Text(g, l.Count == 0 ? "The curve starts with the first move" : "Up is good for White, one bar per move", He.Small, t.Fg3, c.X + 12, c.Bottom - 26);
        }
        void MovesList(Graphics g, int y, int end)
        {
            Skin t = He.T; He.Text(g, "MOVES", He.SmallB, t.Fg3, PX, y); He.Fill(g, t.Border, PX + 44, y + 8, 234, 1); y += 19; int rows = (end - y) / 18, all = game.Count / 2, first = Math.Max(0, all - rows - scroll); if (game.Count == 1) He.Text(g, "No move played yet", He.Prose, t.Fg3, PX, y + 2);
            for (int i = 0; i < rows && first + i < all; i++)
            {
                int k = 1 + 2 * (first + i); He.Text(g, (first + i + 1).ToString(), He.Mono, t.Fg3, PX, y + i * 18);
                for (int j = 0; j < 2 && k + j < game.Count; j++) { Node n = game[k + j]; float x = PX + 40 + j * 118; bool last = k + j == game.Count - 1; He.Text(g, n.San, last ? He.MonoB : He.Mono, last ? t.Fg : t.Fg2, x, y + i * 18); if (n.Mark >= 0) He.Text(g, Signs[n.Mark], He.MonoB, Hue(n.Mark), x + He.Width(n.San, He.Mono) + 5, y + i * 18); }
            }
        }
        void Toggle(Graphics g, Hit h)
        {
            Skin t = He.T; bool on = lit.Contains(h), hot = Host.Hot(h); He.Box(g, h.R, on ? t.Focus : t.Surface, hot ? t.Accent : on ? He.Mix(t.Strong, t.Accent, 0.55) : t.Border); if (on) He.Fill(g, t.Accent, h.R.X, h.R.Bottom - 2, h.R.Width, 2);
            He.Text(g, h.Label, He.MonoB, on || hot ? t.Fg : t.Fg3, h.R.X + (int)((h.R.Width - He.Width(h.Label, He.MonoB)) / 2), h.R.Y + (h.R.Height - 16) / 2);
        }
        void Notch(Graphics g, Hit h) { Skin t = He.T; int i = (h.R.X - PX) / 25, tall = 7 + i * 2; bool on = lit.Contains(h), hot = Host.Hot(h); He.Fill(g, hot ? t.Fg : on ? t.Accent : t.Strong, h.R.X - 1, h.R.Bottom - tall, 22, tall); }
        void Label(Graphics g, string s, string right, int y) { He.Text(g, s, He.SmallB, He.T.Fg3, PX, R.Y + y); He.Text(g, right, He.SmallB, He.T.Fg, PX + 278 - He.Width(right, He.SmallB), R.Y + y); }
        void Choices(Graphics g)
        {
            Skin t = He.T; He.Text(g, "New game", He.Title, t.Fg, PX, R.Y + 26); if (!setWatch)
            {
                Label(g, "YOUR SIDE", "", 114); Label(g, "ENGINE STRENGTH", Levels[level].Say, 188); Label(g, "AFTER EACH MOVE", "", 270); Lines(g, lesson ? "First you move. Then you see what the engine would have played. Hit the best move and the board locks on." : "You play without comments.", PX, R.Y + 328, 278, 4, t.Fg3);
                if (Levels[level].Slip > 0) Lines(g, "Plays a random move now and then.", PX, R.Y + 392, 278, 1, t.Fg3);
            }
            else { Label(g, "WHITE", Levels[levelW].Say, 118); Label(g, "BLACK", Levels[levelB].Say, 198); Label(g, "SPEED", "", 270); Lines(g, "Stockfish plays against itself. You can pause at any time.", PX, R.Y + 328, 278, 3, t.Fg3); }
        }
        void Install(Graphics g)
        {
            Skin t = He.T; bool busy = loader != null && !loader.Done, bad = loader != null && loader.Done && loader.Error != ""; Aim(g, PX + 139, R.Y + 74, 38, busy ? t.Strong : t.Strong); int y = R.Y + 142;
            if (busy) { SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; using (Pen p = new Pen(t.Accent, 3)) g.DrawArc(p, PX + 101, R.Y + 36, 76, 76, -90, Math.Max(1, (float)(360 * loader.Part))); g.SmoothingMode = old; string s = Math.Round(loader.Part * 100) + "%"; He.Text(g, s, He.MonoB, t.Fg, PX + 139 - He.Width(s, He.MonoB) / 2, R.Y + 66); }
            else { Piece(g, 2, PX + 113, R.Y + 47); }
            He.Text(g, busy ? loader.Stage : bad ? "That did not work" : "Get the chess engine", He.Title, bad ? t.Tension : t.Fg, PX, y);
            if (busy) { string mb = loader.Stage == "Downloading" ? (loader.Got >> 20) + " of " + (loader.Size > 0 ? (loader.Size >> 20).ToString() : "?") + " MB" : ""; Lines(g, loader.Stage == "Checking" ? "Starting it once to see that it works. The first start can take a minute while Windows scans it." : "You can use the other pages meanwhile. The file is checked before it is used.", PX, y + 32, 278, 3, t.Fg2); He.Text(g, mb, He.Mono, t.Fg2, PX, y + 100); string v = loader.Version; He.Text(g, v, He.Mono, t.Fg3, PX + 278 - He.Width(v, He.Mono), y + 100); He.Meter(g, new Rectangle(PX, y + 124, 278, 14), loader.Part, t.Accent); }
            else if (bad) Lines(g, loader.Error, PX, y + 32, 278, 5, t.Fg2);
            else Lines(g, "You play against Stockfish, a free program under the GPL-3 licence. It is not part of Vizor. The button gets the official Windows build from Stockfish's page on GitHub: about 80 MB to download, 100 MB on disk.", PX, y + 32, 278, 7, t.Fg2);
            Lines(g, "Already have it? Put stockfish.exe into the engines folder and look again.", PX, R.Y + 410, 278, 3, t.Fg3);
        }

        /* ==== pictures and tests ==== */
        void Moves_(string ucis) { foreach (string u in ucis.Split(' ')) if (u != "") game.Add(After(Cur, Cur.P.Read(u).Value)); }
        static Info Say(int cp, string pv, bool mate = false) { return new Info { S = new Score { V = cp, Mate = mate }, Depth = 21, Pv = pv.Split(' ') }; }
        void Teach_(string move, Info best, Info mine, int run, double age)
        {
            Node f = Cur; Moves_(move); learn = new Learn { At = game.Count - 2, From = f, To = Cur, Old = ex }; streak = run; Judge(learn, f.P.Read(best.Pv[0]).Value, best, mine); Tell(learn); learn.Since = now - age; if (cheer >= 0) cheer = learn.Since + learn.Wait; if (now >= cheer) broke = true;
        }
        // Invented positions and days, for pictures of the trainer.
        void Rehearse(string s)
        {
            DateTime day = new DateTime(2026, 12, 28); Trainer.Clock = () => day; if (s == "none") { Train(); return; }
            for (int i = 0; i < 21; i++) book.All.Add(new Drill { Fen = "demo" + i + " w - -", Made = day.AddDays(-9 - i), Due = i < 2 && s != "empty" ? day : day.AddDays(2 + i), Learned = i > 15 });
            if (s != "empty") book.All.Add(new Drill { Fen = Cur.P.Text(), Before = Cur.M.Uci, BeforeSan = Cur.San, Move = "f3g5", San = "Nxg5", MoveV = -274, Best = "h4g3", BestSan = "Bg3", BestV = 41, Mark = 4, Loss = 315, Step = s == "learned" ? 5 : 2, Made = new DateTime(2026, 12, 25), Due = day.AddDays(-1) });
            int[] a = { 3, 1, 0, 0, 5, 2, 2, 0, 4, 1, 0, 0, 3, 0, 1, 1, 0, 0, 6, 2, 2, 0, 0, 0, 4, 1, 2, 0 }; for (int i = 0; i < 14; i++) if (a[2 * i] + a[2 * i + 1] > 0) book.Days[day.AddDays(i - 13)] = new[] { a[2 * i], a[2 * i + 1] };
            if (s == "game") return; if (s == "setup") { playing = false; return; } Train(); Chess c = train; Info best = Say(41, "h4g3 c8g4 h2h3 g4h5 b2b4 c5a7 a2a4"), bad = Say(-274, "f3g5 h6g5 h4g5"); if (s == "empty") return;
            if (s == "done") { c.queue.Clear(); foreach (Drill d in book.Due(day)) d.Due = day.AddDays(3); c.tried = 4; c.right = 3; c.Serve(); }
            else if (s == "sel") { c.sel = Pos64("f3"); c.hover = Pos64("g5"); }
            else if (s == "read") { Node f = c.Cur; c.Moves_("h4g3"); c.learn = new Learn { From = f, To = c.Cur, Old = c.ex }; f.Best = new Search { Last = best }; }
            else if (s == "same") c.Teach_("f3g5", best, bad, 0, 9);
            else if (s == "wrong") c.Teach_("b1d2", best, Say(-385, "b1d2 g5h4 f3h4"), 0, 9);
            else if (s == "close") c.Teach_("b2b4", best, Say(18, "b2b4 c5b6 h4g3"), 0, 9);
            else if (s == "right" || s == "learned" || s == "break" || s == "bang") { c.Teach_("h4g3", best, best, 0, s == "break" ? 0.3 : s == "bang" ? 1.07 : 9); if (s == "bang") { c.Break(); Host.Fx.Step(0.3); c.Bang(); Host.Fx.Step(0.2); } else if (s != "break") c.cheer = -1; }
        }
        public override void Demo(string s)
        {
            demo = true; now = 100; file = "x"; game = new List<Node> { Root(Pos.First) }; playing = true; level = 3; const string open = "e2e4 e7e5 g1f3 b8c6 f1c4 g8f6 d2d3 f8c5 c2c3 d7d6 e1g1 a7a6 c1g5 h7h6 g5h4 g7g5";
            if (s == "setup" || s == "watchsetup") { playing = false; setWatch = s == "watchsetup"; levelB = 9; }
            else if (s == "install" || s == "download" || s == "failed") { playing = false; file = ""; loader = s == "install" ? null : Loader.Fake("Downloading", 34L << 20, 77L << 20, s == "failed" ? "GitHub cannot be reached. Check the internet connection and try again." : ""); if (loader != null) loader.Version = "Stockfish 19"; }
            else if (s == "turn") { Moves_(open); sel = Pos64("f3"); hover = Pos64("g5"); int[] m = { 0, 1, 0, 0, 1, 0, 2, 3 }; for (int i = 0; i < 8; i++) game[1 + 2 * i].Mark = m[i]; }
            else if (s == "fresh") { }
            else if (s.StartsWith("train")) { Moves_(open); Rehearse(s.Substring(5)); }
            else if (s == "black") { white = false; Moves_("e2e4 c7c5 g1f3 d7d6 d2d4 c5d4 f3d4"); sel = Pos64("g8"); hover = Pos64("f6"); }
            else if (s == "reading") { Moves_(open); Node f = Cur; Moves_("f3g5"); learn = new Learn { At = game.Count - 2, From = f, To = Cur }; f.Best = new Search { Last = Say(41, "h4g3") }; }
            else if (s == "blunder") { Moves_(open); Teach_("f3g5", Say(41, "h4g3 g5g4 f3h4 h6h5 b1d2 c6e7 d3d4"), Say(-274, "f3g5 h6g5 h4g5"), 0, 9); }
            else if (s == "good") { Moves_(open); Teach_("h4g3", Say(41, "b2b4 c5a7 h4g3 c8g4 h2h3 g4h5"), Say(12, "h4g3 c8g4"), 0, 3); }
            else if (s == "best" || s == "locked") { Moves_(open); double age = s == "best" ? 0.62 : 1.9; Teach_("h4g3", Say(41, "h4g3 c8g4 h2h3 g4h5 b2b4 c5a7 a2a4"), Say(41, "h4g3 c8g4 h2h3 g4h5 b2b4 c5a7 a2a4"), 2, age); if (s == "best") { Bang(); Host.Fx.Step(0.2); } else cheer = -1; }
            else if (s == "after") { Moves_(open); Teach_("f3g5", Say(41, "h4g3 g5g4 f3h4 h6h5 b1d2 c6e7 d3d4"), Say(-274, "f3g5 h6g5 h4g5"), 0, 9); learn.Free = true; Moves_("h6g5"); }
            else if (s == "line") { Moves_(open); Teach_("f3g5", Say(41, "h4g3 g5g4 f3h4 h6h5 b1d2 c6e7 d3d4"), Say(-274, "f3g5 h6g5 h4g5"), 0, 9); ShowLine(); lineAt = 2; Slide(line[1].P, line[2].M); foreach (Glide a in glides) a.At = now - a.Long * 0.4; }
            else if (s == "over") { Moves_("e2e4 e7e5 f1c4 b8c6 d1h5 g8f6 h5f7"); told = true; game[1].Mark = 0; game[3].Mark = 1; game[5].Mark = 2; game[7].Mark = 0; over = Ended(game); banner = true; overAt = now - 9; }
            else if (s == "promo") { game = new List<Node> { Root("3r2k1/4P1pp/8/8/8/5N2/5PPP/6K1 w - - 0 1") }; sel = Pos64("e7"); promo = new Mv(sel, Pos64("e8")); }
            else if (s == "watch") { watch = true; levelW = 8; levelB = 6; Moves_(open + " h4g3 c8g4 h2h3 g4h5"); double v = 20; int i = 0; foreach (Node n in game) { v += Math.Sin(i * 1.7) * 55 + 9; n.Eval = new Score { V = (int)v }; i++; } }
            else if (s == "trouble") { Moves_(open); trouble = "The engine stopped three times in a row. Your game is kept."; }
        }
        static int Pos64(string s) { return s[0] - 'a' + (s[1] - '1') * 8; }

        public static void Tests(Action<string, bool> Is)
        {
            Node first = Root(Pos.First); Mv e4 = first.P.Read("e2e4").Value; Learn seen = new Learn { From = first, To = After(first, e4) }; Info good = new Info { S = new Score { V = 20 }, Depth = 9, Pv = "e2e4 e7e5 g1f3 b8c6".Split(' ') };
            Judge(seen, e4, good, good); Is("chess: a good move never shows the next one", seen.Mark == 0 && seen.Line.Count == 2 && !seen.Then.Contains("Nf3"));
            Stopwatch w = Stopwatch.StartNew(); const string kiwi = "r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1";
            Pos a = Pos.Fen(Pos.First), k = Pos.Fen(kiwi); Is("chess: perft from the start", a.Perft(1) == 20 && a.Perft(2) == 400 && a.Perft(3) == 8902 && a.Perft(4) == 197281); Is("chess: perft Kiwipete", k.Perft(1) == 48 && k.Perft(2) == 2039 && k.Perft(3) == 97862);
            Is("chess: perft of an endgame with en passant pins", Pos.Fen("8/2p5/3p4/KP5r/1R3p1k/8/4P1P1/8 w - - 0 1").Perft(4) == 43238); Is("chess: perft with promotions", Pos.Fen("r3k2r/Pppp1ppp/1b3nbN/nP6/BBP1P3/q4N2/Pp1P2PP/R2Q1RK1 w kq - 0 1").Perft(3) == 9467); Is("chess: perft with a promotion capture", Pos.Fen("rnbq1k1r/pp1Pbppp/2p5/8/2B5/8/PPP1NnPP/RNBQK2R w KQ - 1 8").Perft(3) == 62379);
            Is("chess: perft is quick", w.ElapsedMilliseconds < 5000);
            Func<string, string, string> play = (fen, ms) => { List<Node> l = new List<Node> { Root(fen) }; foreach (string u in ms.Split(' ')) if (u != "") l.Add(After(l[l.Count - 1], l[l.Count - 1].P.Read(u).Value)); return Ended(l); };
            Is("chess: mate", play(Pos.First, "f2f3 e7e5 g2g4 d8h4") == "mate"); Is("chess: stalemate", play("7k/5Q2/8/8/8/8/8/K7 w - - 0 1", "f7f1 h8h7 f1f6 h7g8 f6e7 g8h8 e7f7") == "stalemate"); Is("chess: third repetition, not second", play(Pos.First, "g1f3 g8f6 f3g1 f6g8") == "" && play(Pos.First, "g1f3 g8f6 f3g1 f6g8 g1f3 g8f6 f3g1 f6g8") == "repetition");
            Is("chess: fifty moves, but mate counts first", play("7k/8/8/8/8/8/R7/K7 w - - 99 80", "a2b2") == "fifty" && play("7k/R7/8/8/8/8/1R6/K7 w - - 99 80", "b2b8") == "mate");
            Is("chess: too little to mate", play("7k/8/8/8/8/8/8/KN6 w - - 0 1", "") == "material" && play("5b1k/8/8/8/8/8/8/K1B5 w - - 0 1", "") == "material" && play("2b4k/8/8/8/8/8/8/K1B5 w - - 0 1", "") == "" && play("7k/8/8/8/8/8/8/KNN5 w - - 0 1", "") == "" && play("7k/8/8/8/8/8/7P/K7 w - - 0 1", "") == "");
            Func<string, string, string> san = (fen, u) => { Pos p = Pos.Fen(fen); Mv? m = p.Read(u); return m == null ? "none" : p.San(m.Value); };
            Is("chess: move names", san(kiwi, "e1g1") == "O-O" && san(kiwi, "e1c1") == "O-O-O" && san(kiwi, "e5f7") == "Nxf7" && san("7k/P7/8/8/8/8/8/K7 w - - 0 1", "a7a8q") == "a8=Q+" && san("k7/8/8/8/8/8/8/R3K2R w - - 0 1", "a1d1") == "Rd1" && san("4k3/8/8/R6R/8/8/8/4K3 w - - 0 1", "a5d5") == "Rad5" && san("rnbqkbnr/ppp1p1pp/8/3pPp2/8/8/PPPP1PPP/RNBQKBNR w KQkq f6 0 3", "e5f6") == "exf6");
            Is("chess: no castling through check", san("4k3/8/8/8/8/5r2/8/4K2R w K - 0 1", "e1g1") == "none" && san("4k3/8/8/8/8/7r/8/4K2R w K - 0 1", "e1g1") == "O-O"); int loss; Func<int, bool, int, bool, int> mark = (b, bm, m, mm) => Mark(new Score { V = b, Mate = bm }, new Score { V = m, Mate = mm }, out loss);
            Is("chess: marks follow the loss", mark(30, false, 20, false) == 0 && mark(30, false, 45, false) == 0 && mark(30, false, 19, false) == 1 && mark(30, false, -20, false) == 2 && mark(30, false, -70, false) == 3 && mark(30, false, -270, false) == 4); Is("chess: marks around mate", mark(3, true, 3, true) == 0 && mark(3, true, 5, true) == 1 && mark(3, true, 900, false) == 2 && mark(3, true, 100, false) == 4 && mark(50, false, -4, true) == 4);
            Info i = Parse("info depth 12 seldepth 18 multipv 1 score cp -34 nodes 5 nps 9 pv e2e4 e7e5"); Is("chess: engine lines are read", i.Depth == 12 && i.S.V == -34 && i.Pv.Length == 2 && Parse("info depth 9 score mate -3 pv a1a2").S.Mate && Parse("info depth 9 score cp 3 lowerbound pv a1a2") == null && Parse("info depth 9 multipv 2 score cp 3 pv a1a2") == null && Parse("info string hi") == null);
            string[] names = { "stockfish-windows-arm64-universal.zip", "stockfish-windows-x86-64.zip", "stockfish-windows-x86-64-avx2.zip", "stockfish-windows-x86-64-avx512.zip", "stockfish-windows-x86-64-sse41-popcnt.zip", "stockfish-ubuntu-x86-64-avx2.tar" };
            Is("chess: the build fits the processor", Loader.Pick(names, true, true).EndsWith("avx2.zip") && Loader.Pick(names, false, true).EndsWith("popcnt.zip") && Loader.Pick(names, false, false) == names[1] && Loader.Pick(names.Concat(new[] { "stockfish-windows-x86-64-universal.zip" }), false, false).EndsWith("universal.zip") && Loader.Pick(new[] { names[0] }, true, true) == "");
            Trainer.Tests(Is); Drilled(Is, open_);
        }
        const string open_ = "e2e4 e7e5 g1f3 b8c6 f1c4 g8f6 d2d3 f8c5 c2c3 d7d6 e1g1 a7a6 c1g5 h7h6 g5h4 g7g5";
        static void Drilled(Action<string, bool> Is, string open)
        {
            string[] fens = { Pos.First, "r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1", "r3k2r/8/8/8/8/8/8/R3K2R b Kq - 7 31", "rnbqkbnr/ppp1p1pp/8/3pPp2/8/8/PPPP1PPP/RNBQKBNR w KQkq f6 0 3", "rnbqkbnr/pppp1ppp/8/8/3Pp3/8/PPP1PPPP/RNBQKBNR b KQkq d3 0 3", "8/8/8/8/8/8/8/K6k w - - 99 120" };
            Is("chess: positions survive as text, with castling and en passant", fens.All(f => Pos.Fen(f).Text() == f && Pos.Fen(Pos.Fen(f).Text()).Key() == Pos.Fen(f).Key())); Is("chess: en passant that nobody can play is left out", Root(Pos.First).P.Do(new Mv(12, 28)).Text() == "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1");
            Is("chess: castling and en passant still work after the text", Pos.Fen(Pos.Fen(fens[1]).Text()).Read("e1c1") != null && Pos.Fen(Pos.Fen(fens[3]).Text()).Read("e5f6") != null);
            Func<Drill> fresh_ = () => new Drill { Fen = "r1bqk2r/1pp2p2/p1np1n1p/2b1p1p1/2B1P2B/2PP1N2/PP3PPP/RN1Q1RK1 w kq - 0 9", Before = "g7g5", BeforeSan = "g5", Move = "f3g5", San = "Nxg5", MoveV = -274, Best = "h4g3", BestSan = "Bg3", BestV = 41, Mark = 4, Loss = 315, Made = new DateTime(2026, 12, 25), Due = new DateTime(2026, 12, 26) };
            Drill bad = fresh_(); Is("chess: a sound position is accepted", Sound(bad)); foreach (Action<Drill> spoil in new Action<Drill>[] { d => d.Fen = "", d => d.Fen = "x" + d.Fen, d => d.Fen = d.Fen.Replace("qk2r", "q3r"), d => d.Move = "a1a8", d => d.Best = "", d => d.Before = "zz", d => d.Before = "z9z9", d => d.Fen = "7k/8/6QK/8/8/8/8/8 b - - 0 1" }) { bad = fresh_(); spoil(bad); Is("chess: a spoiled position is refused", !Sound(bad)); }

            Func<DateTime> clock = Trainer.Clock; Trainer.Clock = () => new DateTime(2026, 12, 28, 9, 0, 0);
            try
            {
                Func<Lounge, Drill, Chess> make = (l, d) => { Chess c = l.Modes.OfType<Chess>().First(); c.demo = true; c.file = "x"; c.now = 100; c.playing = true; c.game = new List<Node> { Root(Pos.First) }; c.Moves_("e2e4"); c.book.All.Add(d); c.Train(); return c; };
                // Everything the page shows, as one string: pixels, buttons, the line at the bottom.
                Func<Drill, Action<Chess>, string> look = (d, more) =>
                {
                    using (Lounge l = new Lounge(true)) using (Bitmap b = new Bitmap(760, 580, PixelFormat.Format32bppPArgb)) using (Graphics g = Graphics.FromImage(b)) using (MemoryStream m = new MemoryStream()) using (SHA256 h = SHA256.Create())
                    { Chess c = make(l, d); more(c.train); List<Hit> hits = new List<Hit>(); c.Lay(hits); c.Draw(g); b.Save(m, ImageFormat.Bmp); return Convert.ToBase64String(h.ComputeHash(m.ToArray())) + c.Foot + string.Join("|", hits.Select(x => x.Label + x.R)); }
                };
                Info best = Say(41, "h4g3 c8g4 h2h3 g4h5"), poor = Say(-274, "f3g5 h6g5 h4g5"); Action<Chess> none = c => { }; string plain_ = look(fresh_(), none); Drill other = fresh_(); other.Move = "b1d2"; other.San = "Nbd2"; other.MoveV = -3; other.MoveMate = true; other.Best = "b2b4"; other.BestSan = "b4"; other.BestV = 900; other.Mark = 2; other.Loss = 71;
                Is("chess: an exercise looks the same whatever was wrong and whatever is best", plain_ == look(other, none)); Is("chess: and the same while the engine knows the answer", plain_ == look(fresh_(), c => c.Cur.Best = new Search { Done = true, Best = "h4g3", Last = best }));
                other = fresh_(); other.Made = new DateTime(2026, 12, 24); Is("chess: the comparison sees small changes", plain_ != look(other, none)); Is("chess: the answer comes after the move", plain_ != look(fresh_(), c => c.Teach_("f3g5", best, poor, 0, 9)));
                string[] ask = Question(fresh_()); Is("chess: the words of an exercise", ask[0] == "You played this position on 25 Dec. Find a better move." && !string.Join(" ", ask).Contains("Nxg5") && !string.Join(" ", ask).Contains("Bg3"));

                using (Lounge l = new Lounge(true))
                {
                    Drill d = fresh_(); Chess c = make(l, d), t = c.train; Node was = c.Cur; double at = c.now; t.Teach_("f3g5", best, poor, 0, 9); Is("chess: a wrong try comes back once in the session, then tomorrow", t.learn.Same && t.queue.Count == 1 && d.Step == 0 && d.Due == new DateTime(2026, 12, 29) && t.cheer < 0 && Explain(t.learn).StartsWith("Same move as on 25 Dec."));
                    t.Continue(); Is("chess: the second time it is announced as such", t.twice && t.ex == d && t.learn == null); t.Teach_("h4g3", best, best, 0, 0); Is("chess: solving it then is celebrated, but the date stays", t.cheer >= 0 && t.queue.Count == 0 && d.Due == new DateTime(2026, 12, 29) && t.learn.Line.Count <= 2 && !t.learn.Then.Contains("h3"));
                    t.Continue(); Is("chess: the session ends", !t.playing && t.tried == 1 && t.right == 0); c.Step(0.05); t.Drills(Keys.Escape); Is("chess: the game is as it was", c.train == null && c.Cur == was && c.game.Count == 2 && c.now == at && c.playing && c.learn == null);
                    d.Due = new DateTime(2026, 12, 28); c.Train(); c.train.Teach_("b2b4", best, Say(33, "b2b4 c5b6"), 0, 0); Is("chess: another move that is as strong solves it too", d.Step == 1 && d.Due == new DateTime(2026, 12, 29) && Explain(c.train.learn) == "Better than Nxg5, your move on 25 Dec. The engine plays Bg3."); c.train.Return();
                    d.Due = new DateTime(2026, 12, 28); c.Train(); c.train.Teach_("b2b4", best, Say(20, "b2b4 c5b6"), 0, 0); Is("chess: a move just outside the limit does not", d.Step == 0 && c.train.queue.Count == 1);
                }
                Drill far = fresh_(); far.Made = new DateTime(2025, 12, 28); far.San = "Nbxd7+"; Func<int, bool, Score> sc = (v, m) => new Score { V = v, Mate = m }; int loss; bool fits = true; Node f0 = Root(far.Fen);
                foreach (Score[] p in new[] { new[] { sc(41, false), sc(41, false) }, new[] { sc(41, false), sc(5, false) }, new[] { sc(141, false), sc(46, false) }, new[] { sc(1900, false), sc(1750, false) }, new[] { sc(1900, false), sc(-1900, false) }, new[] { sc(41, false), sc(-12, true) }, new[] { sc(12, true), sc(25, true) }, new[] { sc(12, true), sc(300, false) }, new[] { sc(-15, true), sc(-12, true) }, new[] { sc(-25, true), sc(-12, true) } })
                    foreach (bool same in new[] { false, true }) foreach (string mv in new[] { "h4g3", "f3g5" }) { Learn q = new Learn { Old = far, Same = same, From = f0, To = After(f0, f0.P.Read(mv).Value), Best = f0.P.Read("h4g3").Value, BestSan = "Qh8xg7+".Substring(0, 6), BestS = p[0], MineS = p[1] }; q.Mark = Mark(p[0], p[1], out loss); q.Loss = loss; if (He.Wrap(Explain(q), He.Prose, 254).Count > 2) { fits = false; Is("chess: too long: " + Explain(q), false); } }
                Is("chess: every explanation of the trainer fits its two lines", fits);
            }
            finally { Trainer.Clock = clock; }
        }

    }

    /* ==== the trainer: what is kept and when it comes back ==== */
    // One position the user got wrong in a game of his own. Scores are from his side, in centipawns or moves to mate.
    class Drill
    {
        public string Fen = "", Move = "", San = "", Best = "", BestSan = "", Before = "", BeforeSan = ""; // his move, the engine's, and the one the opponent had just played
        public int MoveV, BestV, Mark, Loss, Step; public bool MoveMate, BestMate, Learned; public DateTime Made, Due; // Step: solved reviews in a row
        public string Key { get { return Trainer.Same(Fen); } }
    }

    // What is kept, when it comes back, and the file it lives in. Knows nothing of the rules of chess.
    class Trainer
    {
        public const int Most = 300, Few = 10; public static readonly int[] Gaps = { 1, 3, 7, 16, 35 }; public static int Reviews { get { return Gaps.Length + 1; } }
        public static Func<DateTime> Clock = () => DateTime.Now;
        public static string Home { get { return Path.Combine(ConfigStore.DataDir, "chess-trainer.json"); } }
        public readonly List<Drill> All = new List<Drill>(); public readonly Dictionary<DateTime, int[]> Days = new Dictionary<DateTime, int[]>(); // per day: solved, not solved
        public bool Shy; // the file is there but cannot be read now, so it must not be overwritten
        string file; Action<string> log = delegate { }; public bool Later; int asked, written; readonly object gate = new object(); // Later: a virus scanner can hold a file for a while, so the window does not wait for it

        // The same position whatever the move counters say.
        public static string Same(string fen) { return string.Join(" ", fen.Split(' ').Take(4)); }

        /* ---- what is kept ---- */
        // Mistakes and blunders always. Clear slips in an open position only while there is little else to train.
        public bool Wants(int mark, int loss, int best, bool mate) { return mark >= 3 || mark == 2 && !mate && loss >= 70 && Math.Abs(best) < 300 && All.Count(d => !d.Learned) < Few; }
        // The answer has just been on the screen, so a position comes back tomorrow at the earliest.
        public void Add(Drill d, DateTime today)
        {
            string k = d.Key; All.RemoveAll(o => o.Key == k); d.Made = today.Date; d.Due = today.Date.AddDays(1); d.Step = 0; d.Learned = false; All.Add(d);
            while (All.Count > Most) All.Remove(All.Where(o => o != d).OrderBy(o => o.Learned ? 0 : 1).ThenByDescending(o => o.Step).ThenBy(o => o.Made).First());
        }

        /* ---- when it comes back ---- */
        public bool IsDue(Drill d, DateTime today) { return !d.Learned && d.Due <= today.Date; }
        public List<Drill> Due(DateTime today) { return All.Where(d => IsDue(d, today)).OrderBy(d => d.Due).ThenBy(d => d.Made).ToList(); }
        public DateTime? Next(DateTime today) { List<Drill> l = All.Where(d => !d.Learned && !IsDue(d, today)).ToList(); return l.Count == 0 ? (DateTime?)null : l.Min(d => d.Due); }
        // Again: the second try in one session. It is counted, but the position still comes back tomorrow.
        public void Rate(Drill d, bool solved, bool again, DateTime today)
        {
            today = today.Date; int[] n; if (!Days.TryGetValue(today, out n)) Days[today] = n = new int[2]; n[solved ? 0 : 1]++; if (again) return;
            if (!solved) { d.Step = 0; d.Learned = false; d.Due = today.AddDays(1); } else if (d.Step >= Gaps.Length) { d.Learned = true; d.Due = today; } else d.Due = today.AddDays(Gaps[d.Step++]);
        }
        public int[] Day(DateTime day) { int[] n; return Days.TryGetValue(day.Date, out n) ? n : new int[2]; }

        /* ---- dates in words ---- */
        public static string On(DateTime d, DateTime today) { return d.ToString(d.Year == today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture); }
        public static string Back(DateTime due, DateTime today) { int n = (due.Date - today.Date).Days; return n <= 0 ? "today" : n == 1 ? "tomorrow" : "in " + n + " days"; }

        /* ---- the file ---- */
        static string Iso(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        static DateTime Date(string s) { return DateTime.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture); }
        static object[] Worth(bool mate, int v) { return new object[] { mate ? "mate" : "cp", v }; }
        public string Text()
        {
            Dictionary<string, object> root = new Dictionary<string, object>(), days = new Dictionary<string, object>(); foreach (DateTime k in Days.Keys.OrderByDescending(k => k).Take(60)) days[Iso(k)] = Days[k];
            root["version"] = 1; root["days"] = days; root["positions"] = All.Select(d => new Dictionary<string, object> { { "fen", d.Fen }, { "date", Iso(d.Made) }, { "due", Iso(d.Due) }, { "step", d.Step }, { "learned", d.Learned }, { "mark", d.Mark }, { "loss", d.Loss }, { "before", d.Before }, { "beforeSan", d.BeforeSan },
                { "move", d.Move }, { "moveSan", d.San }, { "moveScore", Worth(d.MoveMate, d.MoveV) }, { "best", d.Best }, { "bestSan", d.BestSan }, { "bestScore", Worth(d.BestMate, d.BestV) } }).ToArray(); return J.Text(root);
        }
        // False when anything had to be left out.
        public bool Read(string text, Func<Drill, bool> good)
        {
            Dictionary<string, object> root = J.Obj(text); if (root == null || !root.ContainsKey("positions")) return false; bool whole = true; HashSet<string> seen = new HashSet<string>();
            foreach (object o in J.List(root["positions"])) try
                {
                    List<object> m = J.List(J.Get(o, "moveScore")), b = J.List(J.Get(o, "bestScore"));
                    Drill d = new Drill { Fen = J.Str(o, "fen"), Made = Date(J.Str(o, "date")), Due = Date(J.Str(o, "due")), Step = Math.Max(0, Math.Min(Gaps.Length, (int)J.Num(o, "step"))), Learned = J.Yes(o, "learned"), Mark = Math.Max(2, Math.Min(4, (int)J.Num(o, "mark"))), Loss = (int)J.Num(o, "loss"), Before = J.Str(o, "before"), BeforeSan = J.Str(o, "beforeSan"),
                        Move = J.Str(o, "move"), San = J.Str(o, "moveSan"), Best = J.Str(o, "best"), BestSan = J.Str(o, "bestSan"), MoveMate = (string)m[0] == "mate", MoveV = (int)m[1], BestMate = (string)b[0] == "mate", BestV = (int)b[1] };
                    if (good(d) && seen.Add(d.Key)) All.Add(d); else whole = false;
                }
                catch (Exception) { whole = false; }
            Dictionary<string, object> days = J.Get(root, "days") as Dictionary<string, object>; if (days != null) foreach (KeyValuePair<string, object> p in days) try { List<object> n = J.List(p.Value); Days[Date(p.Key)] = new[] { (int)n[0], (int)n[1] }; } catch (Exception) { whole = false; }
            return whole;
        }
        public static Trainer Load(string file, Func<Drill, bool> good, Action<string> log)
        {
            Trainer t = new Trainer { file = file, log = log }; string text; if (!File.Exists(file)) return t;
            try { text = File.ReadAllText(file); } catch (Exception e) { log("chess trainer read: " + e.GetType().Name); t.Shy = true; return t; }
            bool whole; try { whole = t.Read(text, good); } catch (Exception) { whole = false; } if (whole) return t;
            // Keep what was there before anything is written over it. Without a copy nothing is written at all.
            try { File.Copy(file, Path.Combine(Path.GetDirectoryName(file), "chess-trainer-broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".json")); log("chess trainer: damaged file, a copy was kept"); t.Save(); } catch (Exception e) { log("chess trainer copy: " + e.GetType().Name); t.Shy = true; }
            return t;
        }
        // Written beside the old file and then swapped, so a crash leaves one of the two whole.
        public void Save()
        {
            if (file == null || Shy) return; string text = Text(); int n = ++asked; if (Later) ThreadPool.QueueUserWorkItem(o => Write(text, n)); else Write(text, n);
        }
        // Before the app ends: what is still waiting is written now.
        public void Flush() { if (file != null && !Shy && asked > 0) Write(Text(), ++asked); }
        void Write(string text, int n)
        {
            lock (gate) try { if (n < written) return; written = n; Directory.CreateDirectory(Path.GetDirectoryName(file)); string tmp = file + ".tmp"; File.WriteAllText(tmp, text, new UTF8Encoding(false)); if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file); }
            catch (Exception e) { log("chess trainer save: " + e.GetType().Name); }
        }

        public static void Tests(Action<string, bool> Is)
        {
            DateTime d0 = new DateTime(2026, 12, 25); Func<string, Drill> make = f => new Drill { Fen = f, Move = "a1a2", Best = "a1b1", Mark = 4, Loss = 315, MoveV = -274, BestV = 41 };
            Trainer t = new Trainer(); Drill d = make("8/8/8/8/8/8/8/K6k w - - 0 1"); t.Add(d, d0.AddHours(23.9)); Is("trainer: new ones come back tomorrow", t.Due(d0).Count == 0 && t.Due(d0.AddDays(1)).Count == 1 && t.Next(d0) == new DateTime(2026, 12, 26));
            List<string> due = new List<string>(); DateTime now = d.Due; while (!d.Learned) { t.Rate(d, true, false, now.AddHours(13)); if (!d.Learned) { due.Add(Iso(d.Due)); now = d.Due; } }
            Is("trainer: 1, 3, 7, 16, 35 days, over the end of the year, then learned", string.Join(" ", due) == "2026-12-27 2026-12-30 2027-01-06 2027-01-22 2027-02-26" && t.Due(now.AddYears(5)).Count == 0);
            d = make("8/8/8/8/8/8/8/K5k1 w - - 0 1"); t.Add(d, new DateTime(2028, 2, 27)); t.Rate(d, true, false, new DateTime(2028, 2, 28)); Is("trainer: the end of February in a leap year", d.Due == new DateTime(2028, 2, 29)); t.Rate(d, true, false, d.Due); Is("trainer: and over it", d.Due == new DateTime(2028, 3, 3));
            t.Rate(d, false, false, new DateTime(2028, 3, 31, 23, 59, 0)); Is("trainer: wrong starts over tomorrow", d.Step == 0 && d.Due == new DateTime(2028, 4, 1)); t.Rate(d, true, true, new DateTime(2028, 3, 31)); Is("trainer: the second try counts but does not move the date", d.Step == 0 && d.Due == new DateTime(2028, 4, 1) && t.Day(new DateTime(2028, 3, 31)).SequenceEqual(new[] { 1, 1 }));
            t.Rate(d, true, false, new DateTime(2028, 5, 9)); Is("trainer: a late review counts from the day it was done", d.Due == new DateTime(2028, 5, 10));
            t = new Trainer(); d = make("8/8/8/8/8/8/8/K6k w - - 3 40"); t.Add(d, d0); t.Rate(d, true, false, d0.AddDays(1)); Drill two = make("8/8/8/8/8/8/8/K6k w - - 9 77"); two.Move = "a1b2"; t.Add(two, d0.AddDays(9)); Is("trainer: the same position is updated, not added", t.All.Count == 1 && t.All[0].Move == "a1b2" && t.All[0].Step == 0 && t.All[0].Made == d0.AddDays(9)); t.Add(make("8/8/8/8/8/8/8/K6k b - - 3 40"), d0); Is("trainer: the other side to move is another position", t.All.Count == 2);
            t = new Trainer(); for (int i = 0; i < Most; i++) { d = make("p" + i + " w - -"); t.Add(d, d0.AddDays(i)); } t.All[200].Learned = true; t.All[250].Learned = true; d = make("new w - -"); t.Add(d, d0); Is("trainer: never more than the limit, learned ones go first", t.All.Count == Most && t.All.Count(o => o.Learned) == 1 && t.All.Contains(d)); t.Add(make("new2 w - -"), d0); Drill oldest = t.All[0]; Is("trainer: both learned ones are gone, nothing else", t.All.Count == Most && !t.All.Any(o => o.Learned) && oldest.Fen == "p0 w - -"); t.Add(make("new3 w - -"), d0); Is("trainer: then the oldest", !t.All.Contains(oldest) && t.All.Contains(d));
            t = new Trainer(); Is("trainer: mistakes always, small slips never", t.Wants(3, 100, 900, false) && t.Wants(4, 900, 0, true) && !t.Wants(1, 40, 0, false) && !t.Wants(2, 60, 0, false)); Is("trainer: clear slips while there is little to do", t.Wants(2, 80, 20, false) && !t.Wants(2, 80, 700, false)); for (int i = 0; i < Few; i++) t.Add(make("p" + i + " w - -"), d0); Is("trainer: and not any more later", !t.Wants(2, 80, 20, false) && t.Wants(3, 120, 20, false));
            Is("trainer: dates in words", On(d0, d0) == "25 Dec" && On(d0, new DateTime(2027, 1, 1)) == "25 Dec 2026" && Back(d0.AddDays(1), d0) == "tomorrow" && Back(new DateTime(2027, 1, 1), d0) == "in 7 days");

            string dir = Path.Combine(Path.GetTempPath(), "vizor-trainer-" + Guid.NewGuid().ToString("N")), f1 = Path.Combine(dir, "chess-trainer.json"); Func<Drill, bool> all = x => x.Fen != "bad"; Action<string> mute = delegate { };
            try
            {
                t = Load(f1, all, mute); d = make("8/8/8/8/8/8/8/K6k w - - 0 1"); d.Before = "h2h1"; d.BeforeSan = "Kh1"; d.BestMate = true; d.BestV = 3; d.San = "Ka2"; d.BestSan = "Kb1"; t.Add(d, d0); t.Rate(d, true, false, d0); t.Save(); string first = File.ReadAllText(f1); t.Save();
                Trainer u = Load(f1, all, mute); Is("trainer: the file brings everything back", u.Text() == first && u.All.Count == 1 && u.All[0].BestMate && u.All[0].BestV == 3 && u.All[0].MoveV == -274 && u.All[0].Due == d0.AddDays(1) && u.All[0].BeforeSan == "Kh1" && u.Day(d0)[0] == 1 && Directory.GetFiles(dir).Length == 1);
                foreach (string junk in new[] { "", "null", "{\"positions\":[", "[1]", "{}", first.Substring(0, first.Length / 2) }) { foreach (string x in Directory.GetFiles(dir)) File.Delete(x); File.WriteAllText(f1, junk); u = Load(f1, all, mute); string[] copy = Directory.GetFiles(dir, "chess-trainer-broken-*"); u.Add(make("8/8/8/8/8/8/8/K6k w - - 0 1"), d0); u.Save(); Is("trainer: broken file (" + junk.Length + " letters) is copied, then empty and usable", copy.Length == 1 && File.ReadAllText(copy[0]) == junk && Load(f1, all, mute).All.Count == 1); }
                foreach (string x in Directory.GetFiles(dir)) File.Delete(x); t.All.Add(make("bad")); t.Save(); u = Load(f1, all, mute); Is("trainer: one bad entry does not take the rest along", u.All.Count == 1 && Directory.GetFiles(dir, "chess-trainer-broken-*").Length == 1 && Load(f1, all, mute).All.Count == 1 && Directory.GetFiles(dir, "chess-trainer-broken-*").Length == 1);
                string was = File.ReadAllText(f1); using (new FileStream(f1, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) u = Load(f1, all, mute); u.Add(d, d0); u.Save(); Is("trainer: a file that cannot be read now is left alone", u.Shy && File.ReadAllText(f1) == was);
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            new Trainer().Save();
        }
    }
}
