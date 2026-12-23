using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Media;
using System.Text;

namespace Vizor.Deck
{
    static class Px
    {
        public static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        public static void Prep(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.None; g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        // Characters outside plain Latin text become a visible '?', so a disguised command never looks clean.
        public static string Clean(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char ch in s.Replace("\r\n", "\n").Replace("\t", "  "))
            {
                if (ch == '\n' || (ch >= ' ' && ch < 0x7F) || (ch >= 0xA1 && ch <= 0xFF && ch != 0xAD)) b.Append(ch);
                else if (ch == '\u2018' || ch == '\u2019') b.Append('\'');
                else if (ch == '\u201C' || ch == '\u201D') b.Append('"');
                else if (ch == '\u2013' || ch == '\u2014') b.Append('-');
                else if (ch == '\u2026') b.Append("...");
                else if (ch == '\u00A0') b.Append(' ');
                else if (!char.IsLowSurrogate(ch)) b.Append('?');
            }
            return b.ToString();
        }
        public static string Prose(string s)
        {
            string t = Clean(new string(s.Where(ch => ch < 0x2190 || (ch > 0x2BFF && ch < 0xD800)).ToArray()));
            return t.Replace("**", "").Replace("`", "").Trim();
        }

        public static bool Sound = true;
        static readonly Dictionary<string, SoundPlayer> players = new Dictionary<string, SoundPlayer>();
        public static void Blip(string name)
        {
            if (!Sound) return;
            try
            {
                SoundPlayer s; if (!players.TryGetValue(name, out s)) players[name] = s = new SoundPlayer(new MemoryStream(He.Wave(name)));
                s.Stream.Position = 0; s.Play();
            }
            catch { }
        }
    }
}
