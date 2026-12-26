using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    // The default microphone as 16 kHz mono. Polled from a window timer, so there is no callback thread.
    class Mic : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Format { public short Tag, Channels; public int Rate, Bytes; public short Block, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)] struct Head { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }
        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, int device, ref Format f, IntPtr call, IntPtr user, int flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr head, int size);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr head, int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr head, int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);
        public const int Rate = 16000, Limit = 180; const int Part = Rate / 10 * 2, Parts = 20;   // 100 ms each, 2 s in reserve
        static readonly int Size = Marshal.SizeOf(typeof(Head));
        IntPtr dev; readonly List<IntPtr> heads = new List<IntPtr>(); int at; readonly MemoryStream pcm = new MemoryStream();
        public readonly List<double> Levels = new List<double>(); public double Peak;
        public double Seconds { get { return pcm.Length / (2.0 * Rate); } }

        // Empty when it runs, otherwise a sentence for the user.
        public string Start()
        {
            Format f = new Format { Tag = 1, Channels = 1, Rate = Rate, Bytes = Rate * 2, Block = 2, Bits = 16 };
            int bad = waveInOpen(out dev, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0);
            if (bad != 0) { dev = IntPtr.Zero; Log.Write("mic: " + bad); return bad == 2 || bad == 6 ? "No microphone found." : "The microphone did not open. Check the Windows privacy settings."; }
            for (int i = 0; i < Parts; i++)
            {
                Head h = new Head { Data = Marshal.AllocHGlobal(Part), Length = Part }; IntPtr p = Marshal.AllocHGlobal(Size); Marshal.StructureToPtr(h, p, false); heads.Add(p);
                waveInPrepareHeader(dev, p, Size); waveInAddBuffer(dev, p, Size);
            }
            bad = waveInStart(dev); if (bad != 0) { Log.Write("mic start: " + bad); Dispose(); return "The microphone did not start."; } return "";
        }
        public void Pump() { if (dev != IntPtr.Zero) Take(true); }
        void Take(bool again)
        {
            for (int n = 0; n < Parts; n++)
            {
                IntPtr p = heads[at]; Head h = (Head)Marshal.PtrToStructure(p, typeof(Head)); if ((h.Flags & 1) == 0) return;
                if (h.Recorded > 0) { byte[] b = new byte[h.Recorded]; Marshal.Copy(h.Data, b, 0, b.Length); pcm.Write(b, 0, b.Length); double l = Loud(b); Levels.Add(l); Peak = Math.Max(Peak, l); }
                at = (at + 1) % Parts; if (!again) { h.Flags &= ~1; Marshal.StructureToPtr(h, p, false); continue; }
                h.Recorded = 0; h.Flags &= ~1; Marshal.StructureToPtr(h, p, false); waveInAddBuffer(dev, p, Size);
            }
        }
        // 0 at silence, 1 at full scale, on a scale that suits speech.
        public static double Loud(byte[] b) { double sum = 0; for (int i = 0; i + 1 < b.Length; i += 2) { double v = BitConverter.ToInt16(b, i) / 32768.0; sum += v * v; } double rms = Math.Sqrt(sum / Math.Max(1, b.Length / 2)); return rms <= 0 ? 0 : Math.Max(0, Math.Min(1, (20 * Math.Log10(rms) + 60) / 50)); }
        public byte[] Stop() { if (dev != IntPtr.Zero) { waveInReset(dev); Take(false); } Dispose(); return Wav(pcm.ToArray()); }
        public static byte[] Wav(byte[] data)
        {
            MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m); w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + data.Length); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(data.Length); w.Write(data); return m.ToArray();
        }
        public void Dispose()
        {
            if (dev == IntPtr.Zero) return; waveInReset(dev);
            foreach (IntPtr p in heads) { waveInUnprepareHeader(dev, p, Size); Head h = (Head)Marshal.PtrToStructure(p, typeof(Head)); Marshal.FreeHGlobal(h.Data); Marshal.FreeHGlobal(p); }
            heads.Clear(); waveInClose(dev); dev = IntPtr.Zero;
        }
    }

    // Speech to text exactly as Hermes does it: the command in the `stt` part of its config.yaml.
    static class Voice
    {
        public class Way { public string Name = "", Command = "", Model = ""; public int Timeout = 120; }

        // Only the few lines needed here; null when Hermes uses something that is not a command.
        public static Way Read(string yaml)
        {
            List<string> l = yaml.Replace("\r", "").Split('\n').ToList(); int at = l.FindIndex(x => Regex.IsMatch(x, @"^stt:\s*(#.*)?$")); if (at < 0) return null;
            l = l.Skip(at + 1).TakeWhile(x => x.Trim() == "" || x[0] == ' ' || x[0] == '#').ToList();
            string name = l.Select(x => Regex.Match(x, @"^  provider:\s*(\S+)")).Where(m => m.Success).Select(m => Bare(m.Groups[1].Value)).FirstOrDefault(); if (name == null) return null;
            int own = l.FindIndex(x => x.TrimEnd() == "    " + name + ":"); if (own < 0) return null; Way w = new Way { Name = name };
            foreach (string x in l.Skip(own + 1).TakeWhile(x => x.Trim() == "" || x.StartsWith("      ")))
            {
                Match m = Regex.Match(x, @"^      (\w+):\s*(.*?)\s*$"); if (!m.Success) continue; string v = Bare(m.Groups[2].Value); int n;
                if (m.Groups[1].Value == "command") w.Command = v; else if (m.Groups[1].Value == "model") w.Model = v; else if (m.Groups[1].Value == "timeout" && int.TryParse(v, out n)) w.Timeout = n;
            }
            return w.Command == "" ? null : w;
        }
        static string Bare(string v) { return v.Length > 1 && (v[0] == '"' || v[0] == '\'') && v[v.Length - 1] == v[0] ? v.Substring(1, v.Length - 2) : v; }
        public static string Fill(Way w, string input, string output) { return w.Command.Replace("{input_path}", "\"" + input + "\"").Replace("{output_path}", "\"" + output + "\"").Replace("{model}", "\"" + w.Model + "\"").Replace("{language}", "\"\"").Replace("{format}", "txt"); }
        // The script marks its text for the agent; in a text box the mark is only noise.
        public static string Tidy(string text) { return Regex.Replace(text.Trim(), @"^\[STT\]\s*", ""); }

        // A recording can only be left when Vizor ended in the middle of it.
        public static void Sweep() { try { foreach (string f in Directory.GetFiles(ConfigStore.DataDir, "voice-*")) File.Delete(f); } catch (Exception e) { Log.Write("voice sweep: " + e.GetType().Name); } }
        // The words, or an exception whose message can be shown.
        public static Task<string> Hear(byte[] wav) { return Task.Run(() => Run(wav, null)); }
        public static string Run(byte[] wav, Way w)
        {
            if (w == null) try { w = Read(File.ReadAllText(Path.Combine(Gateway.Home(), "config.yaml"))); } catch (IOException) { }
            if (w == null) throw new InvalidOperationException("Hermes has no speech command set up.");
            string key = Path.Combine(ConfigStore.DataDir, "voice-" + Guid.NewGuid().ToString("N")), input = key + ".wav", output = key + ".txt"; DateTime began = DateTime.Now;
            try
            {
                Directory.CreateDirectory(ConfigStore.DataDir); File.WriteAllBytes(input, wav);
                ProcessStartInfo i = new ProcessStartInfo("cmd.exe", "/d /s /c \"" + Fill(w, input, output) + "\"") { UseShellExecute = false, CreateNoWindow = true };
                using (Process p = Process.Start(i)) if (!p.WaitForExit(w.Timeout * 1000)) { try { Process.Start(new ProcessStartInfo("taskkill", "/F /T /PID " + p.Id) { UseShellExecute = false, CreateNoWindow = true }).WaitForExit(5000); } catch { } throw new InvalidOperationException("Transcribing took too long. Try again."); } else if (p.ExitCode != 0) throw new InvalidOperationException(Why(w, began));
                string text = File.Exists(output) ? Tidy(File.ReadAllText(output, Encoding.UTF8)) : ""; if (text == "") throw new InvalidOperationException("No speech was understood."); return text;
            }
            finally { foreach (string f in new[] { input, output, Path.Combine(Gateway.Home(), "cache", "stt_samples", Path.GetFileName(input)) })   /* Hermes' script keeps a copy */
                 try { File.Delete(f); } catch { } }
        }
        // Hermes' script writes its reason to its own log.
        static string Why(Way w, DateTime began)
        {
            try
            {
                string f = Path.Combine(Gateway.Home(), "logs", "stt_" + w.Name + ".log"); if (File.Exists(f) && File.GetLastWriteTime(f) >= began.AddSeconds(-2)) { string t = File.ReadAllText(f); int cut = t.LastIndexOf("FAIL "); Match m = Regex.Match(cut < 0 ? "" : t.Substring(cut), @"HTTP (\d{3})"); if (m.Success) return m.Groups[1].Value == "403" ? "The speech gateway refuses this network (403)." : "The speech gateway answered " + m.Groups[1].Value + "."; }
            }
            catch { }
            return "Transcribing failed. Try again, or type.";
        }

        public static void Tests(Action<string, bool> Is)
        {
            Way w = Read("model:\n  provider: x\nstt:\n  enabled: true\n  local:\n    model: base\n  providers:\n    other:\n      command: no\n    mine:\n      type: command\n      command: C:/a b/run.cmd {input_path} {output_path} {model}\n      model: 'vertex/g'\n      timeout: 90\n  provider: mine\ntts:\n  provider: z\n");
            Is("voice: Hermes' own speech command is found", w != null && w.Name == "mine" && w.Model == "vertex/g" && w.Timeout == 90 && Fill(w, "i.wav", "o.txt") == "C:/a b/run.cmd \"i.wav\" \"o.txt\" \"vertex/g\"");
            Is("voice: a built-in provider is not a command", Read("stt:\n  provider: local\n  local:\n    model: base\n") == null && Read("a: 1\n") == null);
            Is("voice: the mark is removed", Tidy("[STT] cek lagi testnya\n") == "cek lagi testnya"); byte[] v = Mic.Wav(new byte[3200]); Is("voice: wav header", v.Length == 3244 && BitConverter.ToInt32(v, 24) == 16000 && BitConverter.ToInt32(v, 40) == 3200);
            byte[] loud = new byte[200]; for (int i = 0; i < 200; i += 4) { loud[i + 1] = 0x40; loud[i + 3] = 0xC0; } Is("voice: level follows the sound", Mic.Loud(new byte[200]) == 0 && Mic.Loud(loud) > 0.9);
        }
    }
}
