using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Inky
{
    /* Borderless top-level window with per-pixel alpha that never takes focus.
       Fully transparent pixels let clicks through to whatever is underneath. */
    public class LayeredForm : Form
    {
        [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)]
        struct BMI { public int Size, W, H; public short Planes, Bits; public int Comp, ImgSize, Xp, Yp, Used, Imp; }

        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pos, ref PT size, IntPtr src, ref PT srcPos, int key, ref BLEND blend, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BMI bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        IntPtr memDc, dib, oldObj;
        Bitmap surface;
        Size surfaceSize;

        public LayeredForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80000 | 0x80 | 0x8000000 | 0x8; // LAYERED, TOOLWINDOW, NOACTIVATE, TOPMOST
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE -> MA_NOACTIVATE
            base.WndProc(ref m);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        /* The surface shares memory with the DIB handed to the compositor, so a frame is
           drawn once and never copied. */
        void EnsureSurface(Size size)
        {
            if (surface != null && surfaceSize == size) return;
            FreeSurface();
            BMI bmi = new BMI();
            bmi.Size = Marshal.SizeOf(typeof(BMI)); bmi.W = size.Width; bmi.H = -size.Height; bmi.Planes = 1; bmi.Bits = 32;
            IntPtr screen = GetDC(IntPtr.Zero), bits;
            memDc = CreateCompatibleDC(screen);
            dib = CreateDIBSection(screen, ref bmi, 0, out bits, IntPtr.Zero, 0);
            ReleaseDC(IntPtr.Zero, screen);
            if (dib == IntPtr.Zero) throw new InvalidOperationException("CreateDIBSection failed");
            oldObj = SelectObject(memDc, dib);
            surface = new Bitmap(size.Width, size.Height, size.Width * 4, PixelFormat.Format32bppPArgb, bits);
            surfaceSize = size;
        }

        void FreeSurface()
        {
            if (surface != null) { surface.Dispose(); surface = null; }
            if (memDc != IntPtr.Zero) { SelectObject(memDc, oldObj); DeleteObject(dib); DeleteDC(memDc); memDc = IntPtr.Zero; dib = IntPtr.Zero; }
        }

        protected void Present(Rectangle bounds, double opacity, Action<Graphics> draw)
        {
            if (!IsHandleCreated || IsDisposed) return;
            EnsureSurface(bounds.Size);
            using (Graphics g = Graphics.FromImage(surface))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                draw(g);
                g.Flush(FlushIntention.Sync);
            }
            PT pos = new PT { X = bounds.X, Y = bounds.Y }, size = new PT { X = bounds.Width, Y = bounds.Height }, zero = new PT();
            BLEND blend = new BLEND { Alpha = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, opacity))), Format = 1 };
            UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, memDc, ref zero, 0, ref blend, 2);
        }

        public Bitmap Snapshot() { return surface == null ? null : new Bitmap(surface); }

        protected override void Dispose(bool disposing)
        {
            FreeSurface();
            base.Dispose(disposing);
        }
    }

    /* The palette lets go of a single drop that falls to the corner where the answer is written. */
    public class DropFlight : LayeredForm
    {
        public static void Launch(Point from, Point to, Action landed)
        {
            if (Motion.Reduced) { landed(); return; }
            DropFlight f = new DropFlight();
            int size = Theme.P(76);
            Rectangle b = new Rectangle(from.X - size / 2, from.Y - size / 2, size, size);
            f.Bounds = b;
            f.Show();
            Motion.Run(0, 1, 360 / Motion.Pace, delegate(double t) { return t; }, delegate(double t)
            {
                // Sideways glide eases out while gravity eases in: an arc, not a straight tween.
                double ex = 1 - Math.Pow(1 - t, 2.2), ey = Math.Pow(t, 2.1);
                double dx = (to.X - from.X) * 2.2 * Math.Pow(1 - t, 1.2), dy = (to.Y - from.Y) * 2.1 * Math.Pow(t, 1.1);
                float angle = (float)(Math.Atan2(dy, dx) * 180 / Math.PI) - 90f;
                b.X = (int)Math.Round(from.X + (to.X - from.X) * ex) - size / 2;
                b.Y = (int)Math.Round(from.Y + (to.Y - from.Y) * ey) - size / 2;
                f.Present(b, Math.Min(1, t * 8), delegate(Graphics g)
                {
                    g.TranslateTransform(size / 2f, size / 2f);
                    g.RotateTransform(angle);
                    float r = Theme.P(9), s = 1f + 0.55f * (float)Math.Sin(Math.PI * Math.Min(1, t * 1.1));
                    g.ScaleTransform(1f / (float)Math.Sqrt(s), s);
                    using (GraphicsPath p = Theme.DropPath(new RectangleF(-r, -r * 1.35f, r * 2, r * 2.5f)))
                    using (SolidBrush ink = new SolidBrush(Theme.Bg))
                    using (Pen rim = new Pen(Theme.Paper, Theme.P(2)))
                    {
                        g.DrawPath(rim, p);
                        g.FillPath(ink, p);
                    }
                });
            }, delegate { f.Close(); f.Dispose(); landed(); });
        }
    }
}
