using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Vizor.Deck
{
    // Settings files. The old file stays whole until the new one is complete, and the one before it is kept as .bak.
    static class Disk
    {
        // blind: a file is there but cannot be read now, so writing would lose what is in it.
        public static Dictionary<string, object> Read(string file, out bool blind)
        {
            blind = false;
            foreach (string f in new[] { file, file + ".bak" })
                try { Dictionary<string, object> o = File.Exists(f) ? J.Obj(File.ReadAllText(f)) : null; if (o != null && o.Count > 0) { blind = false; return o; } }
                catch (Exception e) { if (e is IOException || e is UnauthorizedAccessException) blind = true; Log.Write("settings: " + Path.GetFileName(f) + " " + e.GetType().Name); }
            return new Dictionary<string, object>();
        }
        public static void Write(string file, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file + ".new", text, new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(file + ".new", file, file + ".bak"); else File.Move(file + ".new", file);
        }
        public static void Tests(Action<string, bool> Is)
        {
            string dir = Path.Combine(Path.GetTempPath(), "vizor-disk-" + Guid.NewGuid().ToString("N")), f = Path.Combine(dir, "a.json"); bool blind;
            try
            {
                Is("settings: a first start is empty and may save", Read(f, out blind).Count == 0 && !blind); Write(f, "{\"n\":1}"); Write(f, "{\"n\":2}"); Is("settings: read back", J.Num(Read(f, out blind), "n") == 2 && !blind);
                File.WriteAllText(f, ""); Is("settings: an empty file falls back to the one before", J.Num(Read(f, out blind), "n") == 1 && !blind); File.WriteAllText(f, "{\"n\":"); Is("settings: so does half a file", J.Num(Read(f, out blind), "n") == 1);
                File.Delete(f + ".bak"); File.WriteAllText(f, "{\"n\":3}"); using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None)) Is("settings: a locked file is never written over", Read(f, out blind).Count == 0 && blind);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }
}
