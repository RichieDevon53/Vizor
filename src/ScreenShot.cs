using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace Inky
{
    public class ScreenFocus
    {
        public RectangleF Box;      // fractions of the image
        public double Visible, Confidence;
        public long Ms;
    }

    /* One captured monitor plus the conversation about it. Kept in memory only. */
    public class ScreenShot
    {
        const int SendWidth = 1280, CropMax = 1568;

        public Bitmap Full, Thumb;
        public string Base64;
        public Rectangle Screen;             // where it was taken, in desktop pixels
        public List<Turn> Turns = new List<Turn>();
        public Size Size { get { return Full.Size; } }
        public bool Downscaled { get { return Full.Width > SendWidth; } }

        public static ScreenShot Take(Screen screen)
        {
            Rectangle b = screen.Bounds;
            Bitmap full = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(full)) g.CopyFromScreen(b.Location, Point.Empty, b.Size);
            ScreenShot s = From(full);
            s.Screen = b;
            return s;
        }

        public static ScreenShot From(Bitmap full)
        {
            ScreenShot s = new ScreenShot();
            s.Full = full;
            s.Screen = new Rectangle(Point.Empty, full.Size);
            s.Base64 = Encode(full, new Rectangle(Point.Empty, full.Size), SendWidth);
            int h = Theme.P(40);
            s.Thumb = Scale(full, new Rectangle(Point.Empty, full.Size), Math.Max(1, full.Width * h / full.Height), h);
            return s;
        }

        /* Empty when a close-up would not help: target absent, or most of the screen anyway. */
        public static Rectangle CropFor(ScreenFocus f, Size size)
        {
            if (f == null || f.Visible < 0.5 || f.Box.Width <= 0 || f.Box.Height <= 0) return Rectangle.Empty;
            float padX = Math.Max(0.03f, f.Box.Width * 0.12f), padY = Math.Max(0.04f, f.Box.Height * 0.25f);
            RectangleF r = RectangleF.Intersect(new RectangleF(0, 0, 1, 1), RectangleF.Inflate(f.Box, padX, padY));
            if (r.Width * r.Height > 0.55f) return Rectangle.Empty;
            return Rectangle.Intersect(new Rectangle(Point.Empty, size),
                Rectangle.Round(new RectangleF(r.X * size.Width, r.Y * size.Height, r.Width * size.Width, r.Height * size.Height)));
        }

        public string Crop(Rectangle r) { return Encode(Full, r, CropMax); }

        /* Colour at a desktop position, as captured. */
        public Color At(Point desktop)
        {
            return Full.GetPixel(Math.Max(0, Math.Min(Full.Width - 1, desktop.X - Screen.X)), Math.Max(0, Math.Min(Full.Height - 1, desktop.Y - Screen.Y)));
        }

        /* Does this part of the screen still look the way it did in the capture? Notices scrolling,
           switching windows and closing tabs alike, without caring which one happened. */
        public bool StillShows(Rectangle part)
        {
            part = Rectangle.Intersect(part, new Rectangle(Point.Empty, Size));
            int w = Math.Min(part.Width, 400), h = Math.Min(part.Height, 300);
            part = new Rectangle(part.X + (part.Width - w) / 2, part.Y + (part.Height - h) / 2, w, h);
            if (w < 1 || h < 1) return false;
            try
            {
                using (Bitmap now = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(now)) g.CopyFromScreen(Screen.X + part.X, Screen.Y + part.Y, 0, 0, part.Size);
                    return Similar(Full, part, now);
                }
            }
            catch { return true; } // e.g. the lock screen: no evidence either way
        }

        /* Flat background says nothing, so only pixels that stand out in either picture count.
           A hover tint stays under the tolerance; moved text does not. */
        public static bool Similar(Bitmap before, Rectangle part, Bitmap now)
        {
            byte[] a = Pixels(before, part), b = Pixels(now, new Rectangle(Point.Empty, now.Size));
            int[] seen = new int[32];
            for (int i = 0; i < a.Length; i++) seen[a[i] >> 3]++;
            int ground = 0, marks = 0, moved = 0;
            for (int i = 1; i < 32; i++) if (seen[i] > seen[ground]) ground = i;
            ground = ground * 8 + 4;
            for (int i = 0; i < a.Length; i++)
            {
                if (Math.Abs(a[i] - ground) <= 40 && Math.Abs(b[i] - ground) <= 40) continue;
                marks++;
                if (Math.Abs(a[i] - b[i]) > 40) moved++;
            }
            return marks < 12 || moved < marks * 0.45;
        }

        static byte[] Pixels(Bitmap src, Rectangle part)
        {
            BitmapData d = src.LockBits(part, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                byte[] row = new byte[part.Width * 3], grey = new byte[part.Width * part.Height];
                for (int y = 0; y < part.Height; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), row, 0, row.Length);
                    for (int x = 0; x < part.Width; x++) grey[y * part.Width + x] = (byte)((row[x * 3] + row[x * 3 + 1] * 2 + row[x * 3 + 2]) / 4);
                }
                return grey;
            }
            finally { src.UnlockBits(d); }
        }

        static Bitmap Scale(Bitmap src, Rectangle part, int w, int h)
        {
            Bitmap dst = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(dst))
            using (ImageAttributes ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, w, h), part.X, part.Y, part.Width, part.Height, GraphicsUnit.Pixel, ia);
            }
            return dst;
        }

        static string Encode(Bitmap src, Rectangle part, int maxW)
        {
            double k = Math.Min(1.0, (double)maxW / part.Width);
            using (Bitmap small = Scale(src, part, Math.Max(1, (int)Math.Round(part.Width * k)), Math.Max(1, (int)Math.Round(part.Height * k))))
            using (MemoryStream ms = new MemoryStream())
            using (EncoderParameters ep = new EncoderParameters(1))
            {
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 82L);
                foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                    if (c.MimeType == "image/jpeg") { small.Save(ms, c, ep); break; }
                return Convert.ToBase64String(ms.ToArray());
            }
        }
    }

    /* The captured screen, shown next to the input so it is obvious what will be sent. */
    public class ThumbControl : Control
    {
        public Bitmap Image;

        public ThumbControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            AccessibleName = Lang.T("Attached screenshot");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Bg);
            if (Image == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Theme.P(6)))
            using (TextureBrush b = new TextureBrush(Image))
            using (Pen pen = new Pen(Theme.LineStrong, 1f))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }
        }
    }
}
