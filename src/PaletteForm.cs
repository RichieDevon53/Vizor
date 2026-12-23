using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace JevPalette
{
    /* Monochrome system: ink, a five-step grey ramp, and paper. No hues anywhere —
       state is carried by shape (filled vs outlined, solid vs breathing) and by words. */
    public static class Theme
    {
        public static float S = 1f;
        public static readonly Color Bg = Color.FromArgb(10, 10, 10);          // ink: window surface
        public static readonly Color BgSoft = Color.FromArgb(20, 20, 20);      // raised: fields, keycaps, options
        public static readonly Color Hover = Color.FromArgb(28, 28, 28);       // hover wash
        public static readonly Color Press = Color.FromArgb(36, 36, 36);       // pressed wash
        public static readonly Color Line = Color.FromArgb(38, 38, 38);        // hairline divider
        public static readonly Color LineStrong = Color.FromArgb(62, 62, 62);  // control outline
        public static readonly Color TextCol = Color.FromArgb(245, 245, 245);  // headline / emphasis
        public static readonly Color TextBody = Color.FromArgb(222, 222, 222); // answer body
        public static readonly Color TextSoft = Color.FromArgb(198, 198, 198); // secondary controls
        public static readonly Color Muted = Color.FromArgb(160, 160, 160);    // labels
        public static readonly Color Dim = Color.FromArgb(138, 138, 138);      // meta (5.7:1 on ink)
        public static readonly Color Paper = Color.FromArgb(245, 245, 245);    // inverted fill: primary, active

        static string ui, display, mono;
        public static string UiFamily { get { if (ui == null) ui = Pick("Segoe UI Variable Text", "Segoe UI"); return ui; } }
        public static string DisplayFamily { get { if (display == null) display = Pick("Segoe UI Variable Display", "Segoe UI"); return display; } }
        public static string MonoFamily { get { if (mono == null) mono = Pick("Cascadia Mono", "Consolas"); return mono; } }

        static string Pick(params string[] names)
        {
            foreach (string n in names)
            {
                try
                {
                    using (Font f = new Font(n, 9f))
                        if (string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase)) return n;
                }
                catch { }
            }
            return "Segoe UI";
        }

        public static int P(float v) { return (int)Math.Round(v * S); }
        public static Font Font(float size, FontStyle style) { return new Font(UiFamily, size, style); }
        public static Font Display(float size, FontStyle style) { return new Font(DisplayFamily, size, style); }
        public static Font Mono(float size) { return new Font(MonoFamily, size, FontStyle.Regular); }

        public static Color Mix(Color a, Color b, double t)
        {
            if (t <= 0) return a;
            if (t >= 1) return b;
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t),
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            GraphicsPath p = new GraphicsPath();
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /* The "J_" mark. Geometry mirrors scripts/generate_icon.py (unit space 0..1). */
        public static void DrawMark(Graphics g, RectangleF r, double caret, bool tile)
        {
            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = r.Width;
            if (tile)
            {
                RectangleF t = new RectangleF(r.X + 0.5f, r.Y + 0.5f, s - 1f, s - 1f);
                using (GraphicsPath path = RoundRect(t, s * 0.26f))
                using (SolidBrush b = new SolidBrush(Bg))
                using (Pen pen = new Pen(LineStrong, 1f))
                {
                    g.FillPath(b, path);
                    g.DrawPath(pen, path);
                }
            }
            float sw = 0.085f;
            using (SolidBrush ink = new SolidBrush(Paper))
            {
                Func<float, float, float, float, RectangleF> R = delegate(float x1, float y1, float x2, float y2)
                {
                    return new RectangleF(r.X + x1 * s, r.Y + y1 * s, (x2 - x1) * s, (y2 - y1) * s);
                };
                g.FillRectangle(ink, R(0.305f, 0.22f, 0.595f, 0.22f + sw));
                g.FillRectangle(ink, R(0.51f, 0.22f, 0.51f + sw, 0.565f));
                g.FillRectangle(ink, R(0.165f, 0.50f, 0.165f + sw, 0.565f));
                float cx = 0.38f, cy = 0.56f, ro = 0.215f, ri = ro - sw;
                using (GraphicsPath hook = new GraphicsPath())
                {
                    hook.AddArc(r.X + (cx - ro) * s, r.Y + (cy - ro) * s, ro * 2 * s, ro * 2 * s, 0, 180);
                    hook.AddArc(r.X + (cx - ri) * s, r.Y + (cy - ri) * s, ri * 2 * s, ri * 2 * s, 180, -180);
                    hook.CloseFigure();
                    g.FillPath(ink, hook);
                }
                int a = (int)Math.Round(255 * Math.Max(0, Math.Min(1, caret)));
                using (SolidBrush cb = new SolidBrush(Color.FromArgb(a, Paper)))
                    g.FillRectangle(cb, R(0.66f, 0.775f - 0.06f, 0.84f, 0.775f));
            }
            g.SmoothingMode = prev;
        }
    }

    /* Time-based motion engine. One UI-thread timer drives every tween and loop;
       values come from a Stopwatch, so a late frame never slows an animation down.
       While tweens run, the system timer resolution is raised to 1 ms (~100 fps). */
    public sealed class Tween
    {
        internal double From, To, Duration;
        internal long Start;
        internal Func<double, double> Ease;
        internal Action<double> Apply;
        internal Action Done;
    }

    public static class Motion
    {
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint p);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint p);
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref bool value, uint winIni);

        static readonly Stopwatch clock = Stopwatch.StartNew();
        static readonly List<Tween> tweens = new List<Tween>();
        static readonly List<Action> loops = new List<Action>();
        static Timer timer;
        static bool hiRes;
        static long lastFrame;
        static bool fresh = true;
        public static double FrameMaxMs, FrameSumMs;
        public static int FrameCount;

        public static double NowMs { get { return clock.Elapsed.TotalMilliseconds; } }

        public static bool Reduced
        {
            get
            {
                bool on = true;
                try { SystemParametersInfo(0x1042, 0, ref on, 0); } catch { }
                return !on;
            }
        }

        public static double OutExpo(double t) { return t >= 1 ? 1 : 1 - Math.Pow(2, -10 * t); }
        public static double OutCubic(double t) { double u = 1 - t; return 1 - u * u * u; }
        public static double InQuad(double t) { return t * t; }

        public static Tween Run(double from, double to, double ms, Func<double, double> ease, Action<double> apply, Action done)
        {
            Tween t = new Tween();
            t.From = from; t.To = to; t.Duration = Math.Max(1, ms); t.Ease = ease; t.Apply = apply; t.Done = done;
            t.Start = -1; // clock starts on the first frame, so layout work done right after Run() can't eat the opening
            if (ms <= 0 || Reduced)
            {
                apply(to);
                if (done != null) done();
                return null;
            }
            tweens.Add(t);
            Ensure();
            return t;
        }

        public static void Stop(Tween t) { if (t != null) tweens.Remove(t); Settle(); }

        public static void AddLoop(Action tick) { if (!loops.Contains(tick)) loops.Add(tick); Ensure(); }
        public static void RemoveLoop(Action tick) { loops.Remove(tick); Settle(); }

        static void Ensure()
        {
            if (timer == null)
            {
                timer = new Timer();
                timer.Interval = 1;
                timer.Tick += Tick;
            }
            if (tweens.Count > 0 && !hiRes) { try { timeBeginPeriod(1); } catch { } hiRes = true; }
            timer.Interval = tweens.Count > 0 ? 1 : 16;
            if (!timer.Enabled) { lastFrame = clock.ElapsedTicks; timer.Start(); }
        }

        static void Settle()
        {
            if (tweens.Count == 0 && hiRes) { try { timeEndPeriod(1); } catch { } hiRes = false; }
            if (timer == null) return;
            if (tweens.Count == 0 && loops.Count == 0) timer.Stop();
            else timer.Interval = tweens.Count > 0 ? 1 : 16;
        }

        static void Tick(object sender, EventArgs e)
        {
            long now = clock.ElapsedTicks;
            if (tweens.Count > 0 && !fresh)
            {
                double dt = (now - lastFrame) * 1000.0 / Stopwatch.Frequency;
                FrameSumMs += dt; FrameCount++;
                if (dt > FrameMaxMs) FrameMaxMs = dt;
            }
            lastFrame = now;
            fresh = tweens.Count == 0;
            Tween[] snapshot = tweens.ToArray();
            foreach (Tween t in snapshot)
            {
                if (!tweens.Contains(t)) continue;
                if (t.Start < 0) t.Start = now;
                double p = (now - t.Start) * 1000.0 / Stopwatch.Frequency / t.Duration;
                if (p >= 1)
                {
                    tweens.Remove(t);
                    t.Apply(t.To);
                    if (t.Done != null) t.Done();
                }
                else
                {
                    t.Apply(t.From + (t.To - t.From) * t.Ease(Math.Max(0, p)));
                }
            }
            foreach (Action a in loops.ToArray()) a();
            Settle();
        }
    }

    public class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
    }

    /* Base for custom-painted controls with a fading hover (and press) wash. */
    public class HoverControl : Control
    {
        protected double hoverT, pressT;
        Tween hoverTween, pressTween;

        public HoverControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        void FadeHover(double to, double ms)
        {
            Motion.Stop(hoverTween);
            hoverTween = Motion.Run(hoverT, to, ms, Motion.OutCubic, delegate(double v) { hoverT = v; Invalidate(); }, delegate { hoverTween = null; });
        }

        void FadePress(double to, double ms)
        {
            Motion.Stop(pressTween);
            pressTween = Motion.Run(pressT, to, ms, Motion.OutCubic, delegate(double v) { pressT = v; Invalidate(); }, delegate { pressTween = null; });
        }

        protected override void OnMouseEnter(EventArgs e) { FadeHover(1, 120); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { FadeHover(0, 220); FadePress(0, 160); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { FadePress(1, 60); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { FadePress(0, 200); base.OnMouseUp(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { Motion.Stop(hoverTween); Motion.Stop(pressTween); }
            base.Dispose(disposing);
        }
    }

    /* Outlined pill button; Primary inverts to paper with ink text. Left-aligned
       variant (with optional index) is used for clarification options. */
    public class SoftButton : HoverControl
    {
        public bool Primary;
        public bool Quiet;          // no outline at rest (text-only actions)
        public string Index = "";   // e.g. "1" for Alt+1 options
        public bool AlignLeft;
        public int PadLeft = -1;    // text inset for AlignLeft; default 12px

        public SoftButton()
        {
            Font = Theme.Font(8.5f, FontStyle.Regular);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Color fill, border, text;
            if (Primary)
            {
                fill = Theme.Mix(Theme.Paper, Color.FromArgb(205, 205, 205), hoverT * 0.6 + pressT * 0.4);
                border = fill;
                text = Theme.Bg;
            }
            else
            {
                Color rest = Quiet ? Theme.Bg : Theme.BgSoft;
                fill = Theme.Mix(Theme.Mix(rest, Theme.Hover, hoverT), Theme.Press, pressT);
                border = Quiet ? Theme.Mix(Theme.Bg, Theme.Line, hoverT) : Theme.Mix(Theme.Line, Theme.LineStrong, hoverT);
                text = Theme.Mix(Quiet ? Theme.Dim : Theme.TextSoft, Theme.TextCol, hoverT);
            }
            using (GraphicsPath path = Theme.RoundRect(rect, Theme.P(AlignLeft ? 8 : 7)))
            using (SolidBrush b = new SolidBrush(fill))
            using (Pen pen = new Pen(border, 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(pen, path);
            }
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (AlignLeft)
            {
                int x = PadLeft >= 0 ? PadLeft : Theme.P(12);
                if (Index.Length > 0)
                {
                    using (Font kf = Theme.Mono(8f))
                    {
                        Rectangle kr = new Rectangle(x, (Height - Theme.P(18)) / 2, Theme.P(18), Theme.P(18));
                        using (GraphicsPath kp = Theme.RoundRect(kr, Theme.P(4)))
                        using (Pen kpen = new Pen(Theme.Mix(Theme.LineStrong, Theme.Muted, hoverT), 1f))
                            g.DrawPath(kpen, kp);
                        TextRenderer.DrawText(g, Index, kf, kr, Theme.Mix(Theme.Dim, Theme.TextCol, hoverT), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                    }
                    x += Theme.P(18 + 12);
                }
                TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x - Theme.P(12), Height), Primary ? text : Theme.Mix(Theme.TextBody, Theme.TextCol, hoverT), flags | TextFormatFlags.Left);
            }
            else
            {
                TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, flags | TextFormatFlags.HorizontalCenter);
            }
        }

        public int MeasureWidth(int padX)
        {
            return TextRenderer.MeasureText(Text, Font).Width + padX * 2;
        }
    }

    /* Square icon button with stroked vector glyphs (no Unicode symbols). */
    public class IconButton : HoverControl
    {
        public string Glyph = "settings"; // "settings" | "clear"

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath path = Theme.RoundRect(rect, Theme.P(8)))
            using (SolidBrush b = new SolidBrush(Theme.Mix(Theme.Mix(Theme.Bg, Theme.Hover, hoverT), Theme.Press, pressT)))
                g.FillPath(b, path);
            Color ink = Theme.Mix(Theme.Dim, Theme.TextCol, hoverT);
            float cx = Width / 2f, cy = Height / 2f, u = Theme.S;
            using (Pen pen = new Pen(ink, Math.Max(1.25f, 1.4f * u)))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                if (Glyph == "clear")
                {
                    float r = 4.5f * u;
                    g.DrawLine(pen, cx - r, cy - r, cx + r, cy + r);
                    g.DrawLine(pen, cx + r, cy - r, cx - r, cy + r);
                }
                else
                {
                    // two-slider "tune" glyph
                    float w = 7f * u, k = 2.4f * u;
                    float y1 = cy - 3.2f * u, y2 = cy + 3.2f * u;
                    float k1 = cx + 2.4f * u, k2 = cx - 2.4f * u;
                    g.DrawLine(pen, cx - w, y1, k1 - k - 1.2f * u, y1);
                    g.DrawLine(pen, k1 + k + 1.2f * u, y1, cx + w, y1);
                    g.DrawEllipse(pen, k1 - k, y1 - k, k * 2, k * 2);
                    g.DrawLine(pen, cx - w, y2, k2 - k - 1.2f * u, y2);
                    g.DrawLine(pen, k2 + k + 1.2f * u, y2, cx + w, y2);
                    g.DrawEllipse(pen, k2 - k, y2 - k, k * 2, k * 2);
                }
            }
        }
    }

    /* Route/state pill. Monochrome: working = outlined + breathing dot;
       done = outlined + solid dot; local/instant = paper dot ring; error = inverted pill. */
    public class BadgeControl : Control
    {
        public string Kind = "idle";
        public string LabelText = "SIAP";
        bool pulsing;
        double phase0;
        readonly Action loop;

        public BadgeControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.Bg;
            Font = Theme.Font(8f, FontStyle.Regular);
            Height = Theme.P(24);
            TabStop = false;
            loop = delegate { if (pulsing && Visible) Invalidate(); };
        }

        public void SetState(string kind, string label, bool pulseOn)
        {
            Kind = kind;
            LabelText = label ?? "";
            if (pulseOn && !pulsing) { phase0 = Motion.NowMs; Motion.AddLoop(loop); }
            if (!pulseOn && pulsing) Motion.RemoveLoop(loop);
            pulsing = pulseOn;
            using (Graphics g = CreateGraphics())
            {
                Size sz = TextRenderer.MeasureText(g, LabelText, Font, new Size(2000, Theme.P(24)), TextFormatFlags.NoPadding);
                Width = Theme.P(10 + 6 + 8) + sz.Width + Theme.P(11);
            }
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Motion.RemoveLoop(loop);
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            bool inverted = Kind == "error";
            Color bg = inverted ? Theme.Paper : Theme.Bg;
            Color border = inverted ? Theme.Paper : Theme.LineStrong;
            Color text = inverted ? Theme.Bg : Theme.TextSoft;
            Color dot = inverted ? Theme.Bg : Theme.Paper;

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath path = Theme.RoundRect(rect, Height / 2f))
            using (SolidBrush b = new SolidBrush(bg))
            using (Pen pen = new Pen(border, 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(pen, path);
            }
            float ds = Theme.P(6);
            RectangleF dr = new RectangleF(Theme.P(10), (Height - ds) / 2f, ds, ds);
            if (Kind == "direct")
            {
                using (Pen ring = new Pen(dot, Math.Max(1.2f, Theme.S * 1.3f))) g.DrawEllipse(ring, dr);
            }
            else
            {
                double a = 1;
                if (pulsing)
                {
                    double t = (Motion.NowMs - phase0) / 1100.0 * Math.PI * 2;
                    a = 0.28 + 0.72 * (0.5 + 0.5 * Math.Cos(t));
                }
                using (SolidBrush db = new SolidBrush(Color.FromArgb((int)(255 * a), dot))) g.FillEllipse(db, dr);
            }
            Rectangle textRect = new Rectangle(Theme.P(10 + 6 + 8), 0, Width - Theme.P(10 + 6 + 8), Height);
            TextRenderer.DrawText(g, LabelText, Font, textRect, text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    public class KeyHintControl : Control
    {
        public string Caption = "Ctrl+Alt+Space";
        public KeyHintControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Theme.Bg;
            Font = Theme.Mono(7.5f);
            TabStop = false;
        }
        public int MeasureWidth()
        {
            Size sz = TextRenderer.MeasureText(Caption, Font);
            return sz.Width + Theme.P(12);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath path = Theme.RoundRect(rect, Theme.P(6)))
            using (Pen pen = new Pen(Theme.Line, 1f))
                g.DrawPath(pen, path);
            TextRenderer.DrawText(g, Caption, Font, ClientRectangle, Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    /* Sliding switch: knob glides with exponential ease-out; track inverts to paper when on. */
    public class ToggleControl : HoverControl
    {
        bool isChecked;
        double onT;
        Tween slide;
        public string Caption = "";
        public event EventHandler CheckedChanged;

        public ToggleControl()
        {
            Font = Theme.Font(8.75f, FontStyle.Regular);
            Height = Theme.P(22);
        }

        public bool Checked
        {
            get { return isChecked; }
            set { isChecked = value; Motion.Stop(slide); slide = null; onT = value ? 1 : 0; Invalidate(); }
        }

        public int MeasureWidth()
        {
            Size sz = TextRenderer.MeasureText(Caption, Font);
            return Theme.P(28 + 9) + sz.Width + Theme.P(4);
        }

        protected override void OnClick(EventArgs e)
        {
            isChecked = !isChecked;
            Motion.Stop(slide);
            slide = Motion.Run(onT, isChecked ? 1 : 0, 220, Motion.OutExpo, delegate(double v) { onT = v; Invalidate(); }, delegate { slide = null; });
            if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            float tw = Theme.P(28), th = Theme.P(16);
            RectangleF track = new RectangleF(0.5f, (Height - th) / 2f, tw, th);
            Color fill = Theme.Mix(Theme.Mix(Theme.BgSoft, Theme.Hover, hoverT), Theme.Paper, onT);
            Color border = Theme.Mix(Theme.Mix(Theme.LineStrong, Theme.Muted, hoverT * 0.5), Theme.Paper, onT);
            using (GraphicsPath path = Theme.RoundRect(track, th / 2f))
            using (SolidBrush b = new SolidBrush(fill))
            using (Pen pen = new Pen(border, 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(pen, path);
            }
            float kd = th - Theme.P(6);
            float kx = track.X + Theme.P(3) + (float)((tw - kd - Theme.P(6)) * onT);
            using (SolidBrush kb = new SolidBrush(Theme.Mix(Theme.Muted, Theme.Bg, onT)))
                g.FillEllipse(kb, kx, track.Y + Theme.P(3), kd, kd);
            Rectangle textRect = new Rectangle(Theme.P(28 + 9), 0, Width - Theme.P(28 + 9), Height);
            TextRenderer.DrawText(g, Caption, Font, textRect, Theme.Mix(Theme.TextSoft, Theme.TextCol, hoverT), TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    public class HistoryItem : HoverControl
    {
        public string Title = "";
        public string Meta = "";

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            if (hoverT > 0.001 || pressT > 0.001)
            {
                using (GraphicsPath p = Theme.RoundRect(new RectangleF(0, 0, Width, Height), Theme.P(9)))
                using (SolidBrush b = new SolidBrush(Theme.Mix(Theme.Mix(Theme.Bg, Theme.Hover, hoverT), Theme.Press, pressT))) g.FillPath(b, p);
            }
            int shift = (int)Math.Round(Theme.P(3) * hoverT);
            Rectangle titleRect = new Rectangle(Theme.P(10) + shift, Theme.P(5), Width - Theme.P(20) - shift, Theme.P(19));
            Rectangle metaRect = new Rectangle(Theme.P(10) + shift, Theme.P(22), Width - Theme.P(20) - shift, Theme.P(15));
            using (Font tf = Theme.Font(9f, FontStyle.Regular))
            using (Font mf = Theme.Font(7.75f, FontStyle.Regular))
            {
                TextRenderer.DrawText(g, Title, tf, titleRect, Theme.Mix(Theme.TextBody, Theme.TextCol, hoverT), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, Meta, mf, metaRect, Theme.Dim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }

    /* Borderless TextBox inside a painted rounded field; outline brightens on focus. */
    public class FieldBox : DoubleBufferedPanel
    {
        public readonly TextBox Inner;
        double focusT;
        Tween focusTween;

        public FieldBox(TextBox inner)
        {
            Inner = inner;
            BackColor = Theme.Bg;
            inner.BorderStyle = BorderStyle.None;
            inner.BackColor = Theme.BgSoft;
            Controls.Add(inner);
            inner.GotFocus += delegate { Fade(1); };
            inner.LostFocus += delegate { Fade(0); };
            Cursor = Cursors.IBeam;
            Click += delegate { Inner.Focus(); };
        }

        void Fade(double to)
        {
            Motion.Stop(focusTween);
            focusTween = Motion.Run(focusT, to, 160, Motion.OutCubic, delegate(double v) { focusT = v; Invalidate(); }, delegate { focusTween = null; });
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int h = Inner.PreferredHeight;
            Inner.SetBounds(Theme.P(10), (Height - h) / 2, Math.Max(10, Width - Theme.P(20)), h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath path = Theme.RoundRect(r, Theme.P(7)))
            using (SolidBrush b = new SolidBrush(Theme.BgSoft))
            using (Pen pen = new Pen(Theme.Mix(Theme.Line, Theme.Muted, focusT), 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(pen, path);
            }
        }
    }

    /* Model selector: a field-shaped button that opens a mono dropdown menu. */
    public class ModelPicker : SoftButton
    {
        public readonly List<string> Ids = new List<string>();
        public readonly List<string> Labels = new List<string>();
        public string SelectedId = "";
        ContextMenuStrip menu;

        public ModelPicker()
        {
            AlignLeft = true;
            PadLeft = Theme.P(7); // TextRenderer adds ~3px; aligns with FieldBox text
            Font = Theme.Font(9f, FontStyle.Regular);
        }

        public void SetItems(List<ModelInfo> models, string selected)
        {
            Ids.Clear(); Labels.Clear();
            bool found = false;
            foreach (ModelInfo m in models)
            {
                Ids.Add(m.id);
                Labels.Add((m.name != null && m.name != m.id) ? m.name + "  ·  " + m.id : m.id);
                if (m.id == selected) found = true;
            }
            if (!found && !string.IsNullOrEmpty(selected)) { Ids.Insert(0, selected); Labels.Insert(0, selected); }
            Select(selected);
        }

        public void Select(string id)
        {
            SelectedId = id ?? "";
            int i = Ids.IndexOf(SelectedId);
            Text = i >= 0 ? Labels[i] : SelectedId;
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (menu != null) menu.Dispose();
            menu = new ContextMenuStrip();
            menu.Renderer = new MonoMenuRenderer();
            menu.Font = Theme.Font(9f, FontStyle.Regular);
            menu.BackColor = Theme.BgSoft;
            menu.ShowImageMargin = true;
            for (int i = 0; i < Ids.Count; i++)
            {
                string id = Ids[i];
                ToolStripMenuItem mi = new ToolStripMenuItem(Labels[i]);
                mi.Checked = id == SelectedId;
                mi.AutoSize = true;
                mi.Click += delegate { Select(id); };
                menu.Items.Add(mi);
            }
            menu.MinimumSize = new Size(Width, 0);
            menu.Show(this, new Point(0, Height + Theme.P(4)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = Width - Theme.P(16), cy = Height / 2f, r = 3.2f * Theme.S;
            using (Pen pen = new Pen(Theme.Mix(Theme.Dim, Theme.TextCol, hoverT), Math.Max(1.2f, 1.3f * Theme.S)))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new PointF[] { new PointF(cx - r, cy - r * 0.5f), new PointF(cx, cy + r * 0.5f), new PointF(cx + r, cy - r * 0.5f) });
            }
        }
    }

    /* Dark, monochrome tray menu. */
    public class MonoColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.BgSoft; } }
        public override Color ImageMarginGradientBegin { get { return Theme.BgSoft; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.BgSoft; } }
        public override Color ImageMarginGradientEnd { get { return Theme.BgSoft; } }
        public override Color MenuBorder { get { return Theme.LineStrong; } }
        public override Color MenuItemBorder { get { return Theme.Hover; } }
        public override Color MenuItemSelected { get { return Theme.Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.Hover; } }
        public override Color MenuItemPressedGradientBegin { get { return Theme.Press; } }
        public override Color MenuItemPressedGradientEnd { get { return Theme.Press; } }
        public override Color SeparatorDark { get { return Theme.Line; } }
        public override Color SeparatorLight { get { return Theme.Line; } }
        public override Color CheckBackground { get { return Theme.BgSoft; } }
        public override Color CheckSelectedBackground { get { return Theme.Hover; } }
        public override Color CheckPressedBackground { get { return Theme.Press; } }
        public override Color ButtonSelectedBorder { get { return Theme.Hover; } }
    }

    public class MonoMenuRenderer : ToolStripProfessionalRenderer
    {
        public MonoMenuRenderer() : base(new MonoColorTable()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? (e.Item.Selected ? Theme.TextCol : Theme.TextBody) : Theme.Dim;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Muted;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = e.ImageRectangle;
            using (Pen p = new Pen(Theme.TextCol, Math.Max(1.4f, Theme.S * 1.5f)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                g.DrawLines(p, new PointF[] {
                    new PointF(r.X + r.Width * 0.22f, r.Y + r.Height * 0.52f),
                    new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.72f),
                    new PointF(r.X + r.Width * 0.80f, r.Y + r.Height * 0.30f)
                });
            }
        }
    }

    public class PaletteForm : Form
    {
        const int HOTKEY_ID = 0x4A01;
        const int HOTKEY_SCREEN_ID = 0x4A02;
        const int WM_HOTKEY = 0x0312;
        const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8;

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        static void DarkScroll(Control c)
        {
            c.HandleCreated += delegate { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
        }

        AppConfig cfg;
        List<HistoryEntry> history;
        List<ModelInfo> models;
        List<Turn> recent = new List<Turn>();
        List<string> pendingOptions;
        string apiKey = "", apiKeySource = "none";
        string currentQuery = "", answerText = "";
        string routeMode = "model";
        bool formattedDone;
        bool busy, settingsOpen, hasPanel, exiting, allowVisible, placeholderActive, answerDirty;
        CancellationTokenSource cts;
        DateTime lastHiddenAt = DateTime.MinValue;
        int baseWidth = 744;

        // header
        DoubleBufferedPanel header;
        TextBox input;
        IconButton btnClear, btnGear;
        KeyHintControl keyHint;
        Panel divider;

        // flow view
        DoubleBufferedPanel panelFlow;
        BadgeControl badge;
        Label metaLbl, noteLbl, clarifyQLbl, errorLbl, hintLbl;
        RichTextBox answer;
        List<SoftButton> optionButtons = new List<SoftButton>();
        SoftButton btnCopy, btnAgain;

        // home view
        DoubleBufferedPanel panelHome;
        Label lblRecent, homeEmpty;
        SoftButton btnClearHistory;
        List<HistoryItem> historyItems = new List<HistoryItem>();

        // settings view
        DoubleBufferedPanel panelSettings;
        Label lblSetTitle, lblShortcut, lblScreenShortcut, lblModel, lblScreenModel, lblApi;
        TextBox txtShortcut, txtScreenShortcut, txtApiKey;
        ModelPicker cmbModel, cmbScreenModel;
        Dictionary<TextBox, FieldBox> fieldHosts = new Dictionary<TextBox, FieldBox>();
        ToggleControl togJev, togClarify, togLogin;
        SoftButton btnCloseSettings, btnSave, btnRefreshModels, btnClearKey;
        Label statusLbl;

        NotifyIcon tray;
        ContextMenuStrip trayMenu;
        Timer layoutTimer;
        string shortcutError = "";
        string screenShortcutError = "";

        // motion
        Tween heightTween, fadeTween;
        int heightTarget = -1;
        bool settingHeight, hiding;
        double caretT = 1, busyPhase0;
        bool caretBreathing;
        Action caretLoop;

        // dev-only: --demo <state> [--shot <png>] renders a seeded state without network or tray
        public static string DemoState, DemoShot;
        static bool Demo { get { return DemoState != null; } }

        public PaletteForm()
        {
            cfg = ConfigStore.LoadConfig();
            history = ConfigStore.LoadHistory();
            models = ConfigStore.LoadModelCache();
            ConfigStore.ResolveApiKey(cfg, out apiKey, out apiKeySource);

            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                Theme.S = g.DpiX / 96f;
                if (Theme.S < 0.75f) Theme.S = 0.75f;
                if (Theme.S > 3f) Theme.S = 3f;
            }
            baseWidth = Theme.P(744);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            KeyPreview = true;
            Text = "Jev Palette";
            Font = Theme.Font(9f, FontStyle.Regular);
            Width = baseWidth;
            Height = Theme.P(120);
            AutoScaleMode = AutoScaleMode.None;

            BuildHeader();
            BuildFlow();
            BuildHome();
            BuildSettings();

            layoutTimer = new Timer();
            layoutTimer.Interval = 80;
            layoutTimer.Tick += delegate { if (answerDirty) { answerDirty = false; LayoutActive(); } };
            layoutTimer.Start();

            if (!Demo) BuildTray();
            caretLoop = CaretTick;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            UpdatePanelVisibility();
        }

        public static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(ConfigStore.DataDir);
                File.AppendAllText(Path.Combine(ConfigStore.DataDir, "debug.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + msg + Environment.NewLine);
            }
            catch { }
        }

        public void ShowNow() { ShowPalette(); }

        /* ----------------------------- build UI ----------------------------- */

        Font InputFont() { return Theme.Display(12.5f, FontStyle.Regular); }
        Font AnswerFont() { return Theme.Font(10f, FontStyle.Regular); }

        SoftButton FlatButton(string text, EventHandler onClick)
        {
            SoftButton b = new SoftButton();
            b.Text = text;
            if (onClick != null) b.Click += onClick;
            return b;
        }

        IconButton MakeIcon(string glyph, EventHandler onClick)
        {
            IconButton b = new IconButton();
            b.Glyph = glyph;
            if (onClick != null) b.Click += onClick;
            return b;
        }

        void BuildHeader()
        {
            header = new DoubleBufferedPanel();
            header.BackColor = Theme.Bg;
            header.Paint += HeaderPaint;
            Controls.Add(header);

            input = new TextBox();
            input.BorderStyle = BorderStyle.None;
            input.BackColor = Theme.Bg;
            input.ForeColor = Theme.TextCol;
            input.Font = InputFont();
            input.MaxLength = 4000;
            input.TextChanged += InputTextChanged;
            input.KeyDown += InputKeyDown;
            input.HandleCreated += delegate
            {
                try { SendMessage(input.Handle, 0x1501, (IntPtr)1, "Tanya apa saja — Jev yang pilih caranya…"); } catch { }
            };
            header.Controls.Add(input);

            btnClear = MakeIcon("clear", delegate { ClearInput(); });
            btnClear.Visible = false;
            header.Controls.Add(btnClear);

            keyHint = new KeyHintControl();
            keyHint.Caption = PrettyShortcut(cfg.shortcut);
            header.Controls.Add(keyHint);

            btnGear = MakeIcon("settings", delegate { if (settingsOpen) CloseSettings(); else OpenSettings(); });
            header.Controls.Add(btnGear);

            divider = new Panel();
            divider.BackColor = Theme.Line;
            Controls.Add(divider);
        }

        void BuildFlow()
        {
            panelFlow = new DoubleBufferedPanel();
            panelFlow.BackColor = Theme.Bg;
            Controls.Add(panelFlow);

            badge = new BadgeControl();
            panelFlow.Controls.Add(badge);

            metaLbl = new Label();
            metaLbl.AutoSize = false;
            metaLbl.BackColor = Theme.Bg;
            metaLbl.ForeColor = Theme.Dim;
            metaLbl.Font = Theme.Font(8f, FontStyle.Regular);
            metaLbl.TextAlign = ContentAlignment.MiddleRight;
            metaLbl.UseMnemonic = false;
            panelFlow.Controls.Add(metaLbl);

            noteLbl = new Label();
            noteLbl.AutoSize = false;
            noteLbl.BackColor = Theme.Bg;
            noteLbl.ForeColor = Theme.Muted;
            noteLbl.Font = Theme.Font(8.25f, FontStyle.Regular);
            noteLbl.UseMnemonic = false;
            noteLbl.Visible = false;
            panelFlow.Controls.Add(noteLbl);

            answer = new RichTextBox();
            answer.BorderStyle = BorderStyle.None;
            answer.ReadOnly = true;
            answer.BackColor = Theme.Bg;
            answer.ForeColor = Theme.TextBody;
            answer.Font = AnswerFont();
            answer.WordWrap = true;
            answer.DetectUrls = false;
            answer.ScrollBars = RichTextBoxScrollBars.None;
            answer.TabStop = false;
            answer.ShortcutsEnabled = true;
            answer.HideSelection = false;
            DarkScroll(answer);
            panelFlow.Controls.Add(answer);

            clarifyQLbl = new Label();
            clarifyQLbl.AutoSize = false;
            clarifyQLbl.BackColor = Theme.Bg;
            clarifyQLbl.ForeColor = Theme.TextSoft;
            clarifyQLbl.Font = Theme.Font(9f, FontStyle.Regular);
            clarifyQLbl.UseMnemonic = false;
            clarifyQLbl.Visible = false;
            panelFlow.Controls.Add(clarifyQLbl);

            errorLbl = new Label();
            errorLbl.AutoSize = false;
            errorLbl.BackColor = Theme.BgSoft;
            errorLbl.ForeColor = Theme.TextCol;
            errorLbl.Paint += delegate(object s2, PaintEventArgs pe)
            {
                using (Pen pen = new Pen(Theme.LineStrong, 1f))
                    pe.Graphics.DrawRectangle(pen, 0, 0, errorLbl.Width - 1, errorLbl.Height - 1);
            };
            errorLbl.Font = Theme.Font(8.75f, FontStyle.Regular);
            errorLbl.UseMnemonic = false;
            errorLbl.Visible = false;
            errorLbl.Padding = new Padding(Theme.P(9), Theme.P(6), Theme.P(9), Theme.P(6));
            panelFlow.Controls.Add(errorLbl);

            btnCopy = FlatButton("Salin", delegate { DoCopy(); });
            btnCopy.Visible = false;
            panelFlow.Controls.Add(btnCopy);

            btnAgain = FlatButton("Ulangi", delegate { if (currentQuery.Length > 0) SubmitQuery(currentQuery); });
            btnAgain.Visible = false;
            panelFlow.Controls.Add(btnAgain);

            hintLbl = new Label();
            hintLbl.AutoSize = false;
            hintLbl.BackColor = Theme.Bg;
            hintLbl.ForeColor = Theme.Dim;
            hintLbl.Font = Theme.Font(7.5f, FontStyle.Regular);
            hintLbl.TextAlign = ContentAlignment.MiddleRight;
            hintLbl.UseMnemonic = false;
            hintLbl.Text = "Enter tanya · Esc tutup";
            panelFlow.Controls.Add(hintLbl);
        }

        void BuildHome()
        {
            panelHome = new DoubleBufferedPanel();
            panelHome.BackColor = Theme.Bg;
            Controls.Add(panelHome);

            lblRecent = new Label();
            lblRecent.AutoSize = false;
            lblRecent.BackColor = Theme.Bg;
            lblRecent.ForeColor = Theme.Dim;
            lblRecent.Font = Theme.Font(8.25f, FontStyle.Regular);
            lblRecent.TextAlign = ContentAlignment.MiddleLeft;
            lblRecent.Text = "Riwayat terakhir";
            lblRecent.UseMnemonic = false;
            panelHome.Controls.Add(lblRecent);

            btnClearHistory = FlatButton("Bersihkan", delegate { ClearHistory(); });
            btnClearHistory.Quiet = true;
            btnClearHistory.Font = Theme.Font(8f, FontStyle.Regular);
            panelHome.Controls.Add(btnClearHistory);

            homeEmpty = new Label();
            homeEmpty.AutoSize = false;
            homeEmpty.BackColor = Theme.Bg;
            homeEmpty.ForeColor = Theme.Dim;
            homeEmpty.Font = Theme.Font(8.5f, FontStyle.Regular);
            homeEmpty.UseMnemonic = false;
            homeEmpty.Text = "Belum ada riwayat. Tanya sesuatu — Jev akan memilih: jawab langsung, tawarkan pilihan, atau lempar ke model.";
            panelHome.Controls.Add(homeEmpty);
        }

        void BuildSettings()
        {
            panelSettings = new DoubleBufferedPanel();
            panelSettings.BackColor = Theme.Bg;
            Controls.Add(panelSettings);

            lblSetTitle = new Label();
            lblSetTitle.AutoSize = false;
            lblSetTitle.BackColor = Theme.Bg;
            lblSetTitle.ForeColor = Theme.TextCol;
            lblSetTitle.Font = Theme.Font(9.25f, FontStyle.Bold);
            lblSetTitle.Text = "Pengaturan";
            lblSetTitle.TextAlign = ContentAlignment.MiddleLeft;
            panelSettings.Controls.Add(lblSetTitle);

            btnCloseSettings = FlatButton("Tutup", delegate { CloseSettings(); });
            btnCloseSettings.Quiet = true;
            btnCloseSettings.Font = Theme.Font(8f, FontStyle.Regular);
            panelSettings.Controls.Add(btnCloseSettings);

            lblShortcut = MakeFieldLabel("Shortcut global");
            panelSettings.Controls.Add(lblShortcut);
            txtShortcut = MakeTextBox();
            panelSettings.Controls.Add(fieldHosts[txtShortcut]);

            lblScreenShortcut = MakeFieldLabel("Shortcut tanya monitor (screenshot)");
            panelSettings.Controls.Add(lblScreenShortcut);
            txtScreenShortcut = MakeTextBox();
            panelSettings.Controls.Add(fieldHosts[txtScreenShortcut]);

            lblModel = MakeFieldLabel("Model jawaban");
            panelSettings.Controls.Add(lblModel);
            cmbModel = new ModelPicker();
            panelSettings.Controls.Add(cmbModel);

            lblScreenModel = MakeFieldLabel("Model tanya monitor (vision)");
            panelSettings.Controls.Add(lblScreenModel);
            cmbScreenModel = new ModelPicker();
            panelSettings.Controls.Add(cmbScreenModel);

            togJev = new ToggleControl(); togJev.Caption = "Router Jev (System One)"; panelSettings.Controls.Add(togJev);
            togClarify = new ToggleControl(); togClarify.Caption = "Multiple-choice saat ambigu"; panelSettings.Controls.Add(togClarify);
            togLogin = new ToggleControl(); togLogin.Caption = "Mulai otomatis saat login"; panelSettings.Controls.Add(togLogin);

            lblApi = MakeFieldLabel("API key OpenCode Go");
            panelSettings.Controls.Add(lblApi);
            txtApiKey = MakeTextBox();
            txtApiKey.PasswordChar = '•';
            txtApiKey.TextChanged += delegate { }; 
            panelSettings.Controls.Add(fieldHosts[txtApiKey]);

            btnSave = FlatButton("Simpan", delegate { SaveSettings(); });
            btnSave.Primary = true;
            panelSettings.Controls.Add(btnSave);

            btnRefreshModels = FlatButton("Muat ulang model", async delegate { await RefreshModels(); });
            panelSettings.Controls.Add(btnRefreshModels);

            btnClearKey = FlatButton("Hapus key tersimpan", delegate { ClearStoredKey(); });
            panelSettings.Controls.Add(btnClearKey);

            statusLbl = new Label();
            statusLbl.AutoSize = false;
            statusLbl.BackColor = Theme.Bg;
            statusLbl.ForeColor = Theme.Dim;
            statusLbl.Font = Theme.Font(8f, FontStyle.Regular);
            statusLbl.TextAlign = ContentAlignment.MiddleLeft;
            panelSettings.Controls.Add(statusLbl);
        }

        Label MakeFieldLabel(string text)
        {
            Label l = new Label();
            l.AutoSize = false;
            l.BackColor = Theme.Bg;
            l.ForeColor = Theme.Muted;
            l.Font = Theme.Font(8f, FontStyle.Regular);
            l.Text = text;
            l.TextAlign = ContentAlignment.BottomLeft;
            return l;
        }

        TextBox MakeTextBox()
        {
            TextBox t = new TextBox();
            t.ForeColor = Theme.TextBody;
            t.Font = Theme.Font(9f, FontStyle.Regular);
            fieldHosts[t] = new FieldBox(t);
            return t;
        }

        void PlaceField(TextBox t, int x, int y, int w, int h)
        {
            FieldBox host = fieldHosts[t];
            host.SetBounds(x, y, w, h);
            host.PerformLayout();
        }

        /* ----------------------------- layout ----------------------------- */

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateRegion();
            if (settingHeight) return; // animated height step: content is already laid out for the target
            LayoutHeader();
            LayoutActive();
        }

        void UpdateRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using (GraphicsPath p = Theme.RoundRect(new RectangleF(0, 0, Width, Height), Theme.P(16)))
            {
                Region old = Region;
                Region = new Region(p);
                if (old != null) old.Dispose();
            }
        }

        void LayoutHeader()
        {
            if (header == null) return;
            header.SetBounds(0, 0, Width, Theme.P(64));
            divider.SetBounds(0, Theme.P(64), Width, 1);
            int gearX = Width - Theme.P(14) - Theme.P(28);
            btnGear.SetBounds(gearX, Theme.P(18), Theme.P(28), Theme.P(28));
            keyHint.Caption = PrettyShortcut(cfg.shortcut);
            int khW = keyHint.MeasureWidth();
            keyHint.SetBounds(gearX - Theme.P(8) - khW, Theme.P(21), khW, Theme.P(22));
            btnClear.SetBounds(keyHint.Left - Theme.P(2) - Theme.P(24), Theme.P(18), Theme.P(24), Theme.P(28));
            int inputX = Theme.P(62);
            int inputRight = btnClear.Visible ? btnClear.Left - Theme.P(6) : keyHint.Left - Theme.P(8);
            input.SetBounds(inputX, Theme.P(19), Math.Max(Theme.P(140), inputRight - inputX), Theme.P(26));
        }

        void LayoutActive()
        {
            if (panelFlow == null) return;
            int contentH;
            if (settingsOpen)
            {
                panelFlow.Visible = false; panelHome.Visible = false; panelSettings.Visible = true;
                contentH = LayoutSettings();
            }
            else if (hasPanel)
            {
                panelFlow.Visible = true; panelHome.Visible = false; panelSettings.Visible = false;
                contentH = LayoutFlow();
            }
            else
            {
                panelFlow.Visible = false; panelHome.Visible = true; panelSettings.Visible = false;
                contentH = LayoutHome();
            }
            int top = Theme.P(64) + 1;
            panelFlow.SetBounds(0, top, Width, contentH);
            panelHome.SetBounds(0, top, Width, contentH);
            panelSettings.SetBounds(0, top, Width, contentH);
            AnimateHeight(top + contentH);
        }

        /* Height glides to each new state (and keeps re-targeting while an answer streams). */
        void AnimateHeight(int target)
        {
            if (heightTween != null && target == heightTarget) return;
            heightTarget = target;
            Motion.Stop(heightTween);
            heightTween = null;
            if (target == Height) return;
            if (!Visible || hiding)
            {
                settingHeight = true; Height = target; settingHeight = false;
                return;
            }
            double from = Height;
            double ms = Math.Min(320, 170 + Math.Abs(target - from) * 0.35);
            heightTween = Motion.Run(from, target, ms, Motion.OutExpo, delegate(double v)
            {
                settingHeight = true;
                Height = (int)Math.Round(v);
                settingHeight = false;
            }, delegate { heightTween = null; });
        }

        int LayoutFlow()
        {
            int padX = Theme.P(18);
            int W = Width - padX * 2;
            int y = Theme.P(13);
            badge.SetBounds(padX, y, badge.Width, Theme.P(24));
            metaLbl.SetBounds(padX + Theme.P(230), y, W - Theme.P(230), Theme.P(24));
            y += Theme.P(24) + Theme.P(9);

            if (noteLbl.Visible)
            {
                Size sz = TextRenderer.MeasureText(noteLbl.Text, noteLbl.Font, new Size(W - Theme.P(16), int.MaxValue), TextFormatFlags.WordBreak);
                int nh = sz.Height + Theme.P(10);
                noteLbl.SetBounds(padX, y, W, nh);
                y += nh + Theme.P(8);
            }

            bool showClarify = pendingOptions != null && pendingOptions.Count > 0 && clarifyQLbl.Visible;
            if (showClarify)
            {
                answer.Visible = false;
                errorLbl.Visible = false;
                Size qsz = TextRenderer.MeasureText(clarifyQLbl.Text, clarifyQLbl.Font, new Size(W, int.MaxValue), TextFormatFlags.WordBreak);
                int qh = Math.Max(Theme.P(18), qsz.Height + Theme.P(2));
                clarifyQLbl.SetBounds(padX, y, W, qh);
                y += qh + Theme.P(6);
                int oh = Theme.P(36);
                foreach (SoftButton ob in optionButtons)
                {
                    ob.SetBounds(padX, y, W, oh);
                    y += oh + Theme.P(7);
                }
                y += Theme.P(2);
            }
            else if (errorLbl.Visible)
            {
                answer.Visible = false;
                Size esz = TextRenderer.MeasureText(errorLbl.Text, errorLbl.Font, new Size(W - Theme.P(18), int.MaxValue), TextFormatFlags.WordBreak);
                int eh = esz.Height + Theme.P(14);
                errorLbl.SetBounds(padX, y, W, eh);
                y += eh + Theme.P(10);
            }
            else
            {
                errorLbl.Visible = false;
                if (answerText.Length > 0 || placeholderActive)
                {
                    answer.Visible = true;
                    int maxH = Theme.P(470);
                    if (answer.Width != W) answer.Width = W;
                    int ah = MeasureAnswerHeight(W);
                    bool needScroll = ah > maxH;
                    answer.ScrollBars = needScroll ? RichTextBoxScrollBars.Vertical : RichTextBoxScrollBars.None;
                    if (needScroll) ah = maxH;
                    answer.SetBounds(padX, y, W, ah);
                    y += ah + Theme.P(11);
                }
                else
                {
                    answer.Visible = false;
                }
            }

            btnCopy.SetBounds(padX, y, Math.Max(Theme.P(64), btnCopy.MeasureWidth(Theme.P(14))), Theme.P(28));
            btnAgain.SetBounds(btnCopy.Right + Theme.P(6), y, Math.Max(Theme.P(64), btnAgain.MeasureWidth(Theme.P(14))), Theme.P(28));
            hintLbl.SetBounds(Width - padX - Theme.P(250), y, Theme.P(250), Theme.P(27));
            y += Theme.P(27) + Theme.P(10);
            return y;
        }

        int MeasureAnswerHeight(int W)
        {
            if (formattedDone && answer.IsHandleCreated && answer.TextLength > 0)
            {
                // Measure what was actually rendered (markdown markers stripped, fonts applied).
                int last = answer.TextLength - 1;
                Point pt = answer.GetPositionFromCharIndex(last);
                int lineH = answer.Font.Height;
                return Math.Max(Theme.P(24), pt.Y + lineH + Theme.P(4));
            }
            string sample = answerText.Length > 0 ? answerText : "Menyusun jawaban…";
            Font f = AnswerFont();
            Size sz = TextRenderer.MeasureText(sample, f, new Size(W - Theme.P(12), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
            return Math.Max(Theme.P(24), sz.Height + Theme.P(8));
        }

        int LayoutHome()
        {
            int padX = Theme.P(18);
            int W = Width - padX * 2;
            int y = Theme.P(11);
            lblRecent.SetBounds(padX - Theme.P(2), y, Theme.P(240), Theme.P(22));
            int chw = btnClearHistory.MeasureWidth(Theme.P(10));
            btnClearHistory.SetBounds(Width - padX - chw + Theme.P(6), y, chw, Theme.P(24));
            y += Theme.P(24) + Theme.P(4);

            int visibleCount = 0;
            foreach (HistoryItem item in historyItems)
            {
                if (item.Visible)
                {
                    item.SetBounds(padX - Theme.P(4), y, W + Theme.P(8), Theme.P(40));
                    y += Theme.P(40) + Theme.P(2);
                    visibleCount++;
                }
            }
            if (visibleCount == 0)
            {
                homeEmpty.Visible = true;
                Size sz = TextRenderer.MeasureText(homeEmpty.Text, homeEmpty.Font, new Size(W - Theme.P(4), int.MaxValue), TextFormatFlags.WordBreak);
                int h = sz.Height + Theme.P(10);
                homeEmpty.SetBounds(padX, y + Theme.P(2), W, h);
                y += h + Theme.P(10);
            }
            else
            {
                homeEmpty.Visible = false;
                y += Theme.P(7);
            }
            return y;
        }

        int LayoutSettings()
        {
            int padX = Theme.P(18);
            int W = Width - padX * 2;
            int y = Theme.P(12);
            lblSetTitle.SetBounds(padX, y, Theme.P(200), Theme.P(22));
            int csw = btnCloseSettings.MeasureWidth(Theme.P(10));
            btnCloseSettings.SetBounds(Width - padX - csw + Theme.P(6), y, csw, Theme.P(24));
            y += Theme.P(24) + Theme.P(6);

            // Shortcut
            lblShortcut.SetBounds(padX, y, W, Theme.P(15));
            y += Theme.P(17);
            PlaceField(txtShortcut, padX, y, W, Theme.P(28));
            y += Theme.P(26) + Theme.P(9);

            // Screen shortcut
            lblScreenShortcut.SetBounds(padX, y, W, Theme.P(15));
            y += Theme.P(17);
            PlaceField(txtScreenShortcut, padX, y, W, Theme.P(28));
            y += Theme.P(26) + Theme.P(10);

            // Model
            lblModel.SetBounds(padX, y, W, Theme.P(15));
            y += Theme.P(17);
            cmbModel.SetBounds(padX, y, W, Theme.P(28));
            y += Theme.P(26) + Theme.P(9);

            lblScreenModel.SetBounds(padX, y, W, Theme.P(15));
            y += Theme.P(17);
            cmbScreenModel.SetBounds(padX, y, W, Theme.P(28));
            y += Theme.P(26) + Theme.P(11);

            // Toggles
            int tx = padX;
            togJev.SetBounds(tx, y, togJev.MeasureWidth(), Theme.P(22)); tx += togJev.Width + Theme.P(14);
            togClarify.SetBounds(tx, y, togClarify.MeasureWidth(), Theme.P(22)); tx += togClarify.Width + Theme.P(14);
            togLogin.SetBounds(tx, y, togLogin.MeasureWidth(), Theme.P(22));
            y += Theme.P(22) + Theme.P(12);

            // API key
            lblApi.SetBounds(padX, y, W, Theme.P(15));
            y += Theme.P(17);
            PlaceField(txtApiKey, padX, y, W, Theme.P(28));
            y += Theme.P(26) + Theme.P(12);

            // Buttons
            btnSave.SetBounds(padX, y, Math.Max(Theme.P(84), btnSave.MeasureWidth(Theme.P(18))), Theme.P(29));
            btnRefreshModels.SetBounds(btnSave.Right + Theme.P(7), y, btnRefreshModels.MeasureWidth(Theme.P(14)), Theme.P(29));
            btnClearKey.SetBounds(btnRefreshModels.Right + Theme.P(7), y, btnClearKey.MeasureWidth(Theme.P(14)), Theme.P(29));
            statusLbl.SetBounds(padX, y + Theme.P(33), W, Theme.P(18));
            y += Theme.P(33) + Theme.P(18) + Theme.P(10);
            return y;
        }

        /* ----------------------------- header paint ----------------------------- */

        RectangleF MarkRect() { return new RectangleF(Theme.P(16), Theme.P(16), Theme.P(32), Theme.P(32)); }

        void HeaderPaint(object sender, PaintEventArgs e)
        {
            Theme.DrawMark(e.Graphics, MarkRect(), caretT, true);
        }

        /* While Jev or a model is working, the mark's caret breathes; at rest it is solid. */
        void CaretTick()
        {
            if (busy && !caretBreathing) { caretBreathing = true; busyPhase0 = Motion.NowMs; }
            double target;
            if (busy)
            {
                double t = (Motion.NowMs - busyPhase0) / 1200.0 * Math.PI * 2;
                target = 0.18 + 0.82 * (0.5 + 0.5 * Math.Cos(t));
            }
            else
            {
                caretBreathing = false;
                target = Math.Min(1, caretT + 0.08); // ease back to solid
            }
            if (Math.Abs(target - caretT) < 0.002) return;
            caretT = target;
            RectangleF r = MarkRect();
            header.Invalidate(Rectangle.Ceiling(r));
        }

        /* ----------------------------- window lifecycle ----------------------------- */

        bool firstShownHandled;

        protected override void SetVisibleCore(bool value)
        {
            if (!allowVisible)
            {
                value = false;
                if (!IsHandleCreated) CreateHandle();
            }
            base.SetVisibleCore(value);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int pref = 2;
                DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));
            }
            catch { }
            if (Demo) return;
            RegisterHotkeysFromConfig();
            if (!firstShownHandled)
            {
                firstShownHandled = true;
                Task.Run(delegate { try { BeginInvoke((MethodInvoker)delegate { RefreshModelsQuiet(); }); } catch { } });
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (Visible && !exiting && !Demo) HidePalette(false);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting)
            {
                e.Cancel = true;
                HidePalette(true);
                return;
            }
            UnregisterHotKey(Handle, HOTKEY_ID);
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_ID)
                {
                    Log("WM_HOTKEY main");
                    TogglePalette();
                    return;
                }
                if (id == HOTKEY_SCREEN_ID)
                {
                    Log("WM_HOTKEY monitor");
                    MonitorAsk();
                    return;
                }
            }
            base.WndProc(ref m);
        }

        /* ----------------------------- hotkey ----------------------------- */

        static bool ParseKeyToken(string t, out uint vk)
        {
            vk = 0;
            if (t.Length == 1)
            {
                char c = t[0];
                if (c >= 'a' && c <= 'z') { vk = (uint)(0x41 + (c - 'a')); return true; }
                if (c >= '0' && c <= '9') { vk = (uint)(0x30 + (c - '0')); return true; }
            }
            switch (t)
            {
                case "space": vk = 0x20; return true;
                case "enter": case "return": vk = 0x0D; return true;
                case "tab": vk = 0x09; return true;
                case "escape": case "esc": vk = 0x1B; return true;
                case "backspace": vk = 0x08; return true;
                case "delete": vk = 0x2E; return true;
                case "insert": vk = 0x2D; return true;
                case "home": vk = 0x24; return true;
                case "end": vk = 0x23; return true;
                case "pageup": vk = 0x21; return true;
                case "pagedown": vk = 0x22; return true;
                case "up": vk = 0x26; return true;
                case "down": vk = 0x28; return true;
                case "left": vk = 0x25; return true;
                case "right": vk = 0x27; return true;
            }
            if (t.StartsWith("f"))
            {
                int n;
                if (int.TryParse(t.Substring(1), out n) && n >= 1 && n <= 24)
                {
                    vk = (uint)(0x70 + n - 1);
                    return true;
                }
            }
            return false;
        }

        public static bool ParseShortcut(string accel, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            string[] parts = (accel ?? "").Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;
            foreach (string raw in parts)
            {
                string t = raw.Trim().ToLowerInvariant();
                if (t.Length == 0) continue;
                if (t == "commandorcontrol" || t == "control" || t == "ctrl") mods |= MOD_CONTROL;
                else if (t == "alt" || t == "option") mods |= MOD_ALT;
                else if (t == "shift") mods |= MOD_SHIFT;
                else if (t == "super" || t == "meta" || t == "win" || t == "command" || t == "cmd") mods |= MOD_WIN;
                else
                {
                    uint k;
                    if (!ParseKeyToken(t, out k)) return false;
                    vk = k;
                }
            }
            return vk != 0;
        }

        public static string PrettyShortcut(string accel)
        {
            return Regex.Replace(accel ?? "", "CommandOrControl|Control", "Ctrl");
        }

        bool RegisterOne(int id, string accel, out string error)
        {
            UnregisterHotKey(Handle, id);
            error = "";
            uint mods, vk;
            if (!ParseShortcut(accel, out mods, out vk))
            {
                error = "Format shortcut tidak dikenali: " + accel;
                return false;
            }
            bool ok = RegisterHotKey(Handle, id, mods, vk);
            if (!ok) error = "Shortcut " + PrettyShortcut(accel) + " gagal didaftarkan (mungkin dipakai aplikasi lain).";
            Log("hotkey " + id + " register " + accel + " mods=" + mods + " vk=" + vk + " ok=" + ok + " err=" + error);
            return ok;
        }

        bool RegisterHotkeysFromConfig()
        {
            if (!IsHandleCreated) return false;
            bool a = RegisterOne(HOTKEY_ID, cfg.shortcut, out shortcutError);
            bool b = RegisterOne(HOTKEY_SCREEN_ID, cfg.screenShortcut, out screenShortcutError);
            return a && b;
        }

        /* ----------------------------- show / hide ----------------------------- */

        void PositionWindow()
        {
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int x = wa.X + (wa.Width - Width) / 2;
            int y = wa.Y + (int)(wa.Height * 0.34);
            Location = new Point(x, y);
        }

        void ShowPalette()
        {
            Log("ShowPalette");
            allowVisible = true;
            bool wasShown = Visible && !hiding;
            hiding = false;
            Motion.Stop(fadeTween);
            fadeTween = null;
            LayoutHeader();
            LayoutActive();
            if (heightTween != null) { Motion.Stop(heightTween); heightTween = null; settingHeight = true; Height = heightTarget; settingHeight = false; }
            PositionWindow();
            Point final = Location;
            double startOpacity = Visible ? Opacity : 0;
            int rise = Theme.P(10);
            if (!wasShown && !Motion.Reduced)
            {
                Opacity = Math.Max(0.01, startOpacity);
                Location = new Point(final.X, final.Y + (int)Math.Round(rise * (1 - startOpacity)));
            }
            Show();
            TopMost = true;
            BringToFront();
            Activate();
            SetForegroundWindow(Handle);
            input.Focus();
            input.SelectionStart = input.TextLength; // caret at end: keeps the palette free of system-blue selection
            if (!hasPanel && !settingsOpen)
            {
                RenderHome();
                LayoutActive();
            }
            Motion.AddLoop(caretLoop);
            if (!wasShown)
            {
                fadeTween = Motion.Run(startOpacity, 1, 240, Motion.OutExpo, delegate(double v)
                {
                    Opacity = Math.Max(0.01, v);
                    Top = final.Y + (int)Math.Round(rise * (1 - v));
                }, delegate { fadeTween = null; Opacity = 1; Top = final.Y; });
            }
        }

        void HidePalette() { HidePalette(false); }

        /* Exit is quicker than entry: a short ease-in fade, no travel. instant=true for screen capture. */
        void HidePalette(bool instant)
        {
            lastHiddenAt = DateTime.Now;
            Motion.Stop(fadeTween);
            fadeTween = null;
            Motion.RemoveLoop(caretLoop);
            if (instant || !Visible || Motion.Reduced)
            {
                hiding = false;
                Hide();
                Opacity = 1;
                return;
            }
            hiding = true;
            fadeTween = Motion.Run(Opacity, 0, 130, Motion.InQuad, delegate(double v) { Opacity = Math.Max(0.01, v); }, delegate
            {
                fadeTween = null;
                hiding = false;
                Hide();
                Opacity = 1;
            });
        }

        void TogglePalette()
        {
            if (Visible && !hiding) HidePalette();
            else ShowPalette();
        }

        /* ----------------------------- monitor ask ----------------------------- */

        static ImageCodecInfo JpegEncoder()
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            foreach (ImageCodecInfo c in codecs) if (c.MimeType == "image/jpeg") return c;
            return null;
        }

        string CaptureScreenJpeg(out int outW, out int outH)
        {
            Rectangle b = Screen.FromPoint(Cursor.Position).Bounds;
            outW = b.Width; outH = b.Height;
            using (Bitmap full = new Bitmap(b.Width, b.Height))
            {
                using (Graphics g = Graphics.FromImage(full))
                {
                    g.CopyFromScreen(b.Location, Point.Empty, b.Size);
                }
                int maxW = Theme.P(1280);
                double ratio = Math.Min(1.0, (double)maxW / b.Width);
                int nw = Math.Max(1, (int)Math.Round(b.Width * ratio));
                int nh = Math.Max(1, (int)Math.Round(b.Height * ratio));
                using (Bitmap small = new Bitmap(nw, nh))
                {
                    using (Graphics g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(full, 0, 0, nw, nh);
                    }
                    ImageCodecInfo jpeg = JpegEncoder();
                    EncoderParameters ep = new EncoderParameters(1);
                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 75L);
                    using (MemoryStream ms = new MemoryStream())
                    {
                        if (jpeg != null) small.Save(ms, jpeg, ep);
                        else small.Save(ms, ImageFormat.Jpeg);
                        outW = b.Width; outH = b.Height;
                        return Convert.ToBase64String(ms.ToArray());
                    }
                }
            }
        }

        async void MonitorAsk()
        {
            if (cts != null) { try { cts.Cancel(); } catch { } }
            busy = false;
            if (Visible) HidePalette(true);
            if (settingsOpen) settingsOpen = false;
            await Task.Delay(240);
            string b64;
            int sw, sh;
            try
            {
                b64 = CaptureScreenJpeg(out sw, out sh);
            }
            catch (Exception ex)
            {
                ShowPalette();
                ShowError("Gagal mengambil screenshot monitor: " + ex.Message);
                return;
            }
            ShowPalette();
            StartScreenQuery(b64, sw, sh);
        }

        async void StartScreenQuery(string imageB64, int sw, int sh)
        {
            if (cts != null) { try { cts.Cancel(); } catch { } }
            cts = new CancellationTokenSource();
            CancellationToken token = cts.Token;
            busy = true;
            settingsOpen = false;
            hasPanel = true;
            currentQuery = "Jelaskan apa yang sedang terlihat di monitor saya saat ini. Sebutkan hal penting yang terlihat dan langkah yang relevan bila perlu.";
            input.Text = "";
            btnClear.Visible = false;
            ResetFlow();
            SetNote("Screenshot monitor terlampir (" + sw + " × " + sh + ")");
            string screenModel = string.IsNullOrEmpty(cfg.screenModel) ? cfg.model : cfg.screenModel;
            badge.SetState("model", "Monitor → " + FriendlyModel(screenModel), true);
            metaLbl.Text = "melihat monitor…";
            hintLbl.Text = "Esc batal";
            ShowPlaceholder("Melihat monitor…");
            UpdatePanelVisibility();
            LayoutHeader();
            LayoutActive();

            ConfigStore.ResolveApiKey(cfg, out apiKey, out apiKeySource);
            if (string.IsNullOrEmpty(apiKey))
            {
                busy = false;
                ShowError("API key OpenCode Go belum ditemukan. Login lewat `opencode auth login` atau isi di Pengaturan.");
                return;
            }
            await Escalate(currentQuery, null, token, imageB64, screenModel);
        }

        /* ----------------------------- tray ----------------------------- */

        void BuildTray()
        {
            tray = new NotifyIcon();
            try { tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { tray.Icon = SystemIcons.Application; }
            tray.Text = "Jev Palette — tanya cepat lewat Jev + OpenCode Go";
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                if ((DateTime.Now - lastHiddenAt).TotalMilliseconds < 260) return;
                TogglePalette();
            };
            tray.DoubleClick += delegate { ShowPalette(); };
            RebuildTrayMenu();
        }

        void RebuildTrayMenu()
        {
            if (tray == null) return;
            if (trayMenu != null) { tray.ContextMenuStrip = null; trayMenu.Dispose(); }
            trayMenu = new ContextMenuStrip();
            trayMenu.Renderer = new MonoMenuRenderer();
            trayMenu.Font = Theme.Font(9f, FontStyle.Regular);
            trayMenu.ForeColor = Theme.TextBody;
            trayMenu.BackColor = Theme.BgSoft;
            ToolStripMenuItem title = new ToolStripMenuItem("Jev Palette");
            title.Enabled = false;
            trayMenu.Items.Add(title);
            ToolStripMenuItem open = new ToolStripMenuItem("Buka Palette   " + PrettyShortcut(cfg.shortcut));
            open.Click += delegate { ShowPalette(); };
            trayMenu.Items.Add(open);
            ToolStripMenuItem monitor = new ToolStripMenuItem("Tanya tentang Monitor   " + PrettyShortcut(cfg.screenShortcut));
            monitor.Click += delegate { MonitorAsk(); };
            trayMenu.Items.Add(monitor);
            ToolStripMenuItem settings = new ToolStripMenuItem("Pengaturan…");
            settings.Click += delegate { ShowPalette(); OpenSettings(); };
            trayMenu.Items.Add(settings);
            trayMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem modelMenu = new ToolStripMenuItem("Model jawaban");
            if (models.Count == 0)
            {
                ToolStripMenuItem none = new ToolStripMenuItem("Belum ada model"); none.Enabled = false; modelMenu.DropDownItems.Add(none);
            }
            else
            {
                foreach (ModelInfo m in models)
                {
                    ModelInfo captured = m;
                    ToolStripMenuItem mi = new ToolStripMenuItem(m.name != null && m.name != m.id ? m.name + "  ·  " + m.id : m.id);
                    mi.Checked = m.id == cfg.model;
                    mi.Click += delegate
                    {
                        cfg.model = captured.id;
                        ConfigStore.SaveConfig(cfg);
                        RebuildTrayMenu();
                        PopulateSettings();
                    };
                    modelMenu.DropDownItems.Add(mi);
                }
            }
            trayMenu.Items.Add(modelMenu);

            ToolStripMenuItem jevItem = new ToolStripMenuItem("Router Jev aktif");
            jevItem.Checked = cfg.jevEnabled;
            jevItem.Click += delegate(object s, EventArgs e)
            {
                cfg.jevEnabled = !cfg.jevEnabled;
                ConfigStore.SaveConfig(cfg);
                RebuildTrayMenu();
                PopulateSettings();
            };
            trayMenu.Items.Add(jevItem);

            ToolStripMenuItem loginItem = new ToolStripMenuItem("Mulai otomatis saat login");
            loginItem.Checked = cfg.startAtLogin;
            loginItem.Click += delegate
            {
                cfg.startAtLogin = !cfg.startAtLogin;
                ConfigStore.SaveConfig(cfg);
                SetAutoStart(cfg.startAtLogin);
                RebuildTrayMenu();
                PopulateSettings();
            };
            trayMenu.Items.Add(loginItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem quit = new ToolStripMenuItem("Keluar");
            quit.Click += delegate { ExitApp(); };
            trayMenu.Items.Add(quit);
            tray.Text = "Jev Palette — " + PrettyShortcut(cfg.shortcut) + " · monitor " + PrettyShortcut(cfg.screenShortcut);
            tray.ContextMenuStrip = trayMenu;
        }

        static void SetAutoStart(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", true))
                {
                    if (key == null) return;
                    if (enabled) key.SetValue("JevPalette", "\"" + Application.ExecutablePath + "\" --hidden");
                    else key.DeleteValue("JevPalette", false);
                }
            }
            catch { }
        }

        void ExitApp()
        {
            exiting = true;
            Hide();
            Close();
            Application.ExitThread();
        }

        /* ----------------------------- input / home ----------------------------- */

        void InputTextChanged(object sender, EventArgs e)
        {
            btnClear.Visible = input.TextLength > 0;
            LayoutHeader();
            if (input.TextLength == 0 && !busy && !settingsOpen && !hasPanel)
            {
                RenderHome();
                LayoutActive();
            }
        }

        void InputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                submitFromInput();
            }
        }

        void submitFromInput()
        {
            string q = input.Text.Trim();
            if (q.Length == 0) return;
            SubmitQuery(q);
        }

        void ClearInput()
        {
            input.Text = "";
            btnClear.Visible = false;
            hasPanel = false;
            ResetFlow();
            RenderHome();
            LayoutActive();
            input.Focus();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (pendingOptions != null && pendingOptions.Count > 0 && (keyData & Keys.Alt) != 0)
            {
                Keys code = keyData & Keys.KeyCode;
                int idx = -1;
                if (code == Keys.D1 || code == Keys.NumPad1) idx = 0;
                else if (code == Keys.D2 || code == Keys.NumPad2) idx = 1;
                else if (code == Keys.D3 || code == Keys.NumPad3) idx = 2;
                else if (code == Keys.D4 || code == Keys.NumPad4) idx = 3;
                if (idx >= 0 && idx < pendingOptions.Count)
                {
                    string opt = pendingOptions[idx];
                    ChooseOption(opt);
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (settingsOpen) { CloseSettings(); return; }
                if (busy) { CancelActive(); return; }
                HidePalette();
                return;
            }
            base.OnKeyDown(e);
        }

        void RenderHome()
        {
            foreach (HistoryItem item in historyItems) { panelHome.Controls.Remove(item); item.Dispose(); }
            historyItems.Clear();
            int count = Math.Min(6, history.Count);
            for (int i = 0; i < count; i++)
            {
                HistoryEntry h = history[i];
                HistoryItem item = new HistoryItem();
                item.Title = h.query ?? "";
                string m = h.mode == "direct" ? "Direct" : (h.routeMode == "screen" ? "Monitor → " + h.model : (h.routeMode == "clarify" ? "Pilihan → " + h.model : (h.model ?? "")));
                item.Meta = m + " · " + Seconds(h.ms) + " · " + RelativeTime(h.ts);
                string q = h.query ?? "";
                item.Click += delegate { input.Text = q; SubmitQuery(q); };
                historyItems.Add(item);
                panelHome.Controls.Add(item);
            }
        }

        void ClearHistory()
        {
            history.Clear();
            ConfigStore.SaveHistory(history, cfg.maxHistory);
            RenderHome();
            LayoutActive();
        }

        /* ----------------------------- settings ----------------------------- */

        void OpenSettings()
        {
            settingsOpen = true;
            hasPanel = false;
            PopulateSettings();
            UpdatePanelVisibility();
            LayoutActive();
            txtShortcut.Focus();
            txtShortcut.SelectionStart = txtShortcut.TextLength;
        }

        void CloseSettings()
        {
            settingsOpen = false;
            UpdatePanelVisibility();
            LayoutActive();
            input.Focus();
        }

        void UpdatePanelVisibility()
        {
            if (panelFlow == null || panelHome == null || panelSettings == null) return;
            panelSettings.Visible = settingsOpen;
            panelFlow.Visible = !settingsOpen && hasPanel;
            panelHome.Visible = !settingsOpen && !hasPanel;
        }

        void PopulateSettings()
        {
            if (txtShortcut == null) return;
            txtShortcut.Text = cfg.shortcut;
            txtScreenShortcut.Text = cfg.screenShortcut;
            cmbModel.SetItems(models, cfg.model);
            cmbScreenModel.SetItems(models, cfg.screenModel);
            togJev.Checked = cfg.jevEnabled;
            togClarify.Checked = cfg.clarifyEnabled;
            togLogin.Checked = cfg.startAtLogin;
            txtApiKey.Text = "";
            string src = apiKeySource == "config" ? "dari pengaturan ini" : apiKeySource == "opencode-auth" ? "dari login OpenCode CLI" : apiKeySource == "env" ? "dari OPENCODE_API_KEY" : "belum ada";
            lblApi.Text = "API key OpenCode Go (" + src + ")";
            btnClearKey.Visible = !string.IsNullOrEmpty(cfg.apiKey);
            txtShortcut.Text = cfg.shortcut;
            if (shortcutError.Length > 0) statusLbl.Text = shortcutError;
            else if (screenShortcutError.Length > 0) statusLbl.Text = screenShortcutError;
            RebuildStatusColor();
        }

        void RebuildStatusColor()
        {
            if (statusLbl.Text == "Tersimpan") statusLbl.ForeColor = Theme.TextCol;
            else if (statusLbl.Text.StartsWith("Gagal") || statusLbl.Text.StartsWith("Shortcut") || statusLbl.Text.StartsWith("Format")) statusLbl.ForeColor = Theme.TextCol;
            else statusLbl.ForeColor = Theme.Dim;
        }

        void SaveSettings()
        {
            string newShortcut = txtShortcut.Text.Trim();
            if (newShortcut.Length == 0) newShortcut = cfg.shortcut;
            string newScreenShortcut = txtScreenShortcut.Text.Trim();
            if (newScreenShortcut.Length == 0) newScreenShortcut = cfg.screenShortcut;
            if (newShortcut != cfg.shortcut || newScreenShortcut != cfg.screenShortcut)
            {
                string prevShortcut = cfg.shortcut;
                string prevScreen = cfg.screenShortcut;
                cfg.shortcut = newShortcut;
                cfg.screenShortcut = newScreenShortcut;
                if (!RegisterHotkeysFromConfig())
                {
                    string failure = shortcutError.Length > 0 ? shortcutError : screenShortcutError;
                    cfg.shortcut = prevShortcut;
                    cfg.screenShortcut = prevScreen;
                    RegisterHotkeysFromConfig();
                    statusLbl.Text = failure;
                    statusLbl.ForeColor = Theme.TextCol;
                    txtShortcut.Text = prevShortcut;
                    txtScreenShortcut.Text = prevScreen;
                    return;
                }
            }
            if (cmbModel.SelectedId.Length > 0) cfg.model = cmbModel.SelectedId;
            if (cmbScreenModel.SelectedId.Length > 0) cfg.screenModel = cmbScreenModel.SelectedId;
            cfg.jevEnabled = togJev.Checked;
            cfg.clarifyEnabled = togClarify.Checked;
            bool loginChanged = cfg.startAtLogin != togLogin.Checked;
            cfg.startAtLogin = togLogin.Checked;
            if (txtApiKey.Text.Trim().Length > 0) cfg.apiKey = txtApiKey.Text.Trim();
            ConfigStore.SaveConfig(cfg);
            if (loginChanged) SetAutoStart(cfg.startAtLogin);
            ConfigStore.ResolveApiKey(cfg, out apiKey, out apiKeySource);
            LayoutHeader();
            RebuildTrayMenu();
            PopulateSettings();
            statusLbl.Text = "Tersimpan";
            statusLbl.ForeColor = Theme.TextCol;
            LayoutActive();
        }

        void ClearStoredKey()
        {
            cfg.apiKey = "";
            ConfigStore.SaveConfig(cfg);
            ConfigStore.ResolveApiKey(cfg, out apiKey, out apiKeySource);
            PopulateSettings();
            statusLbl.Text = "API key tersimpan dihapus";
            statusLbl.ForeColor = Theme.TextCol;
            LayoutActive();
        }

        async Task RefreshModels()
        {
            statusLbl.Text = "Memuat daftar model…";
            statusLbl.ForeColor = Theme.Dim;
            try
            {
                List<ModelInfo> list = await ApiClient.ListModelsAsync(cfg, CancellationToken.None);
                if (list.Count > 0)
                {
                    models = list;
                    ConfigStore.SaveModelCache(models);
                    RebuildTrayMenu();
                    PopulateSettings();
                    statusLbl.Text = models.Count + " model dimuat";
                    statusLbl.ForeColor = Theme.TextCol;
                }
                else
                {
                    statusLbl.Text = "Gagal memuat model";
                    statusLbl.ForeColor = Theme.TextCol;
                }
            }
            catch (Exception ex)
            {
                statusLbl.Text = ex.Message;
                statusLbl.ForeColor = Theme.TextCol;
            }
            LayoutActive();
        }

        void RefreshModelsQuiet()
        {
            ApiClient.ListModelsAsync(cfg, CancellationToken.None).ContinueWith(delegate(Task<List<ModelInfo>> t)
            {
                if (t.IsCompleted && !t.IsFaulted && !t.IsCanceled && t.Result.Count > 0)
                {
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            models = t.Result;
                            ConfigStore.SaveModelCache(models);
                            RebuildTrayMenu();
                            if (settingsOpen) PopulateSettings();
                        });
                    }
                    catch { }
                }
            });
        }

        /* ----------------------------- flow UI helpers ----------------------------- */

        void ResetFlow()
        {
            answerText = "";
            formattedDone = false;
            pendingOptions = null;
            placeholderActive = false;
            metaLbl.Text = "";
            noteLbl.Visible = false;
            clarifyQLbl.Visible = false;
            errorLbl.Visible = false;
            answer.Visible = false;
            answer.Clear();
            btnCopy.Visible = false;
            btnAgain.Visible = false;
            foreach (SoftButton b in optionButtons) panelFlow.Controls.Remove(b);
            optionButtons.Clear();
            input.Focus();
            input.SelectionStart = input.TextLength; // caret at end: keeps the palette free of system-blue selection
        }

        void SetNote(string text)
        {
            if (string.IsNullOrEmpty(text)) { noteLbl.Visible = false; noteLbl.Text = ""; }
            else { noteLbl.Visible = true; noteLbl.Text = text; }
        }

        void ShowPlaceholder(string text)
        {
            formattedDone = false;
            placeholderActive = true;
            answer.ForeColor = Theme.Dim;
            answer.Font = AnswerFont();
            answer.Text = text;
            answer.Visible = true;
        }

        void CancelActive()
        {
            if (cts != null) { try { cts.Cancel(); } catch { } }
            busy = false;
            badge.SetState("idle", "Dibatalkan", false);
            btnAgain.Visible = true;
            btnCopy.Visible = false;
            hintLbl.Text = "Enter tanya · Esc tutup";
            LayoutActive();
        }

        void DoCopy()
        {
            if (answerText.Length == 0) return;
            try { Clipboard.SetText(answerText); } catch { }
            btnCopy.Text = "Tersalin";
            Timer t = new Timer();
            t.Interval = 1300;
            t.Tick += delegate { t.Stop(); t.Dispose(); try { btnCopy.Text = "Salin"; } catch { } };
            t.Start();
        }

        string FriendlyModel(string id)
        {
            return string.IsNullOrEmpty(id) ? "—" : id;
        }

        static string Seconds(long ms)
        {
            if (ms <= 0) return "0.0s";
            if (ms < 1000) return ms + "ms";
            return (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "s";
        }

        static string RelativeTime(long ts)
        {
            DateTime t;
            try { t = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ts).ToLocalTime(); }
            catch { return ""; }
            TimeSpan diff = DateTime.Now - t;
            if (diff.TotalSeconds < 60) return "baru saja";
            if (diff.TotalMinutes < 60) return ((int)diff.TotalMinutes) + " mnt lalu";
            if (diff.TotalHours < 24) return ((int)diff.TotalHours) + " jam lalu";
            return t.ToString("d MMM", new System.Globalization.CultureInfo("id-ID"));
        }

        void SaveHistoryEntry(string query, string choice, string mode, string routeModeVar, string model, string answerStr, long ms)
        {
            HistoryEntry h = new HistoryEntry();
            h.id = Guid.NewGuid().ToString();
            h.ts = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            h.query = query;
            h.choice = choice;
            h.mode = mode;
            h.routeMode = routeModeVar;
            h.label = mode == "direct" ? "Direct" : model;
            h.model = model;
            h.answer = answerStr;
            h.ms = ms;
            history.Insert(0, h);
            if (history.Count > cfg.maxHistory) history.RemoveRange(cfg.maxHistory, history.Count - cfg.maxHistory);
            ConfigStore.SaveHistory(history, cfg.maxHistory);
            if (!hasPanel && !settingsOpen) RenderHome();
        }

        void PushTurns(string userText, string assistantText)
        {
            recent.Add(new Turn("user", userText));
            recent.Add(new Turn("assistant", assistantText.Length > 1200 ? assistantText.Substring(0, 1200) : assistantText));
            if (recent.Count > 6) recent.RemoveRange(0, recent.Count - 6);
        }

        /* ----------------------------- orchestration ----------------------------- */

        async void SubmitQuery(string raw)
        {
            string query = (raw ?? "").Trim();
            if (query.Length == 0) return;
            if (cts != null) { try { cts.Cancel(); } catch { } }
            cts = new CancellationTokenSource();
            CancellationToken ct = cts.Token;
            busy = true;
            settingsOpen = false;
            hasPanel = true;
            currentQuery = query;
            input.Text = query;
            btnClear.Visible = true;
            ResetFlow();
            SetNote(null);
            badge.SetState("idle", "Jev menimbang…", true);
            metaLbl.Text = "";
            hintLbl.Text = "Esc batal";
            btnAgain.Visible = false;
            btnCopy.Visible = false;
            UpdatePanelVisibility();
            LayoutActive();

            ConfigStore.ResolveApiKey(cfg, out apiKey, out apiKeySource);
            if (string.IsNullOrEmpty(apiKey))
            {
                busy = false;
                ShowError("API key OpenCode Go belum ditemukan. Login lewat `opencode auth login` atau isi di Pengaturan.");
                return;
            }

            ApiClient.RawSystemOne route = null;
            string note = null;
            if (cfg.jevEnabled)
            {
                try
                {
                    using (CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        timeoutCts.CancelAfter(15000);
                        route = await ApiClient.SystemOneAsync(cfg, query, recent, timeoutCts.Token);
                    }
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) { busy = false; return; }
                    route = null;
                    note = "Jev timeout — lanjut ke model.";
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) { busy = false; return; }
                    route = null;
                    note = "Jev gagal (" + ex.Message + ") — lanjut ke model.";
                }
            }
            if (ct.IsCancellationRequested) { busy = false; return; }
            if (route == null)
            {
                route = new ApiClient.RawSystemOne { Mode = "model", Ms = 0, Degraded = note != null };
            }
            routeMode = route.Mode;

            if (route.Mode == "direct")
            {
                QuickResult local = QuickAnswers.AnswerLocal(query, DateTime.UtcNow);
                if (local != null)
                {
                    badge.SetState("direct", "Jev → Jawab langsung", false);
                    metaLbl.Text = Seconds(route.Ms) + " · instan";
                    answerText = local.Text;
                    placeholderActive = false;
                    answer.ForeColor = Theme.TextBody;
                    answer.Font = AnswerFont();
                    answer.Text = local.Text;
                    busy = false;
                    btnCopy.Visible = true;
                    btnAgain.Visible = true;
                    hintLbl.Text = "Enter tanya · Esc tutup";
                    PushTurns(query, local.Text);
                    SaveHistoryEntry(query, null, "direct", "direct", "local", local.Text, route.Ms);
                    LayoutActive();
                    return;
                }
                note = "Jev memilih jawaban langsung, tapi tidak ada skill lokal yang cocok — dialihkan ke model.";
                route.Mode = "model";
            }

            if (route.Mode == "clarify" && cfg.clarifyEnabled)
            {
                badge.SetState("clarify", "Jev → Pilihan", false);
                metaLbl.Text = Seconds(route.Ms);
                SetNote(note);
                ShowPlaceholder("Menyusun pilihan…");
                hintLbl.Text = "Esc batal";
                metaLbl.Text = "menyusun opsi…";
                btnCopy.Visible = false;
                btnAgain.Visible = false;
                LayoutActive();
                List<string> options = null;
                try
                {
                    options = await GenerateClarify(query, recent, ct);
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) { busy = false; return; }
                }
                catch { options = null; }
                if (ct.IsCancellationRequested) { busy = false; return; }
                if (options != null && options.Count >= 2)
                {
                    pendingOptions = options;
                    answer.Visible = false;
                    placeholderActive = false;
                    answerText = "";
                    clarifyQLbl.Visible = true;
                    clarifyQLbl.Text = "Maksudnya yang mana?";
                    RenderClarifyOptions(options);
                    busy = false;
                    badge.SetState("clarify", "Jev → Pilihan", false);
                    metaLbl.Text = "pilih salah satu · " + Seconds(route.Ms);
                    hintLbl.Text = "Klik opsi atau Alt+1…4";
                    btnCopy.Visible = false;
                    btnAgain.Visible = false;
                    LayoutActive();
                    return;
                }
                note = "Opsi klarifikasi tidak tersedia — langsung ke model.";
                route.Mode = "model";
            }

            routeMode = "model";
            badge.SetState("model", route.Degraded ? "Langsung ke model" : "Jev → " + FriendlyModel(cfg.model), false);
            if (route.Confidence.HasValue && note == null)
                metaLbl.Text = "Jev " + ((int)Math.Round(route.Confidence.Value * 100)) + "% · " + Seconds(route.Ms);
            else if (route.Ms > 0 && note == null)
                metaLbl.Text = "Jev " + Seconds(route.Ms);
            else
                metaLbl.Text = "";
            string existingNote = note;
            SetNote(existingNote);
            ShowPlaceholder("Menyusun jawaban…");
            await Escalate(query, null, ct);
        }

        void RenderClarifyOptions(List<string> options)
        {
            foreach (SoftButton b in optionButtons) panelFlow.Controls.Remove(b);
            optionButtons.Clear();
            for (int i = 0; i < options.Count && i < 4; i++)
            {
                string opt = options[i];
                SoftButton b = new SoftButton();
                b.Text = opt;
                b.Index = (i + 1).ToString();
                b.AlignLeft = true;
                b.Font = Theme.Font(9f, FontStyle.Regular);
                b.Click += delegate { ChooseOption(opt); };
                optionButtons.Add(b);
                panelFlow.Controls.Add(b);
            }
        }

        public static List<string> ParseOptions(string raw)
        {
            string text = (raw ?? "").Trim();
            if (text.Length == 0) return null;
            text = Regex.Replace(text, "^```(?:json)?", "", RegexOptions.IgnoreCase).Trim();
            text = Regex.Replace(text, "```$", "").Trim();
            int start = text.IndexOf('{');
            int end = text.LastIndexOf('}');
            if (start < 0 || end <= start) return null;
            try
            {
                Dictionary<string, object> data = ConfigStore.Json.Deserialize<Dictionary<string, object>>(text.Substring(start, end - start + 1));
                if (data == null) return null;
                object optObj;
                if (!data.TryGetValue("options", out optObj)) return null;
                List<object> rawOptions = ApiClient.AsList(optObj);
                if (rawOptions.Count == 0) return null;
                List<string> list = new List<string>();
                foreach (object o in rawOptions)
                {
                    string s = o == null ? "" : o.ToString().Trim();
                    if (s.Length > 0) list.Add(s);
                    if (list.Count >= 4) break;
                }
                return list.Count >= 2 ? list : null;
            }
            catch { return null; }
        }

        async Task<List<string>> GenerateClarify(string query, List<Turn> recentTurns, CancellationToken ct)
        {
            List<Dictionary<string, object>> msgs = new List<Dictionary<string, object>>();
            msgs.Add(new Dictionary<string, object>
            {
                {"role", "system"},
                {"content", "Kamu membantu aplikasi quick-ask di desktop. Pertanyaan pengguna terlalu ambigu untuk dijawab langsung. Buat 2-4 opsi klarifikasi yang SANGAT singkat (maksimal 8 kata per opsi) dalam bahasa yang sama dengan pertanyaan, mewakili maksud paling mungkin. JANGAN menjawab pertanyaannya. Jangan menambah opsi \"lainnya\". Balas HANYA JSON valid dengan bentuk: {\"question\":\"pertanyaan klarifikasi singkat\",\"options\":[\"opsi 1\",\"opsi 2\"]}"}
            });
            int start = Math.Max(0, recentTurns.Count - 2);
            for (int i = start; i < recentTurns.Count; i++)
            {
                string c = recentTurns[i].Content ?? "";
                if (c.Length > 300) c = c.Substring(0, 300);
                msgs.Add(new Dictionary<string, object> { { "role", recentTurns[i].Role == "assistant" ? "assistant" : "user" }, { "content", c } });
            }
            msgs.Add(new Dictionary<string, object> { { "role", "user" }, { "content", query } });
            using (CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeoutCts.CancelAfter(30000);
                string content = await ApiClient.CompleteChatAsync(cfg, cfg.model, msgs, timeoutCts.Token);
                return ParseOptions(content);
            }
        }

        async void ChooseOption(string option)
        {
            if (busy) return;
            pendingOptions = null;
            clarifyQLbl.Visible = false;
            foreach (SoftButton b in optionButtons) panelFlow.Controls.Remove(b);
            optionButtons.Clear();
            errorLbl.Visible = false;
            busy = true;
            answerText = "";
            placeholderActive = false;
            btnCopy.Visible = false;
            btnAgain.Visible = false;
            badge.SetState("model", "Jev → " + FriendlyModel(cfg.model), true);
            metaLbl.Text = "menyusun jawaban…";
            hintLbl.Text = "Esc batal";
            ShowPlaceholder("Menyusun jawaban…");
            LayoutActive();
            if (cts != null) { try { cts.Cancel(); } catch { } }
            cts = new CancellationTokenSource();
            await Escalate(currentQuery, option, cts.Token);
        }

        async Task Escalate(string query, string choice, CancellationToken ct, string imageB64 = null, string overrideModel = null)
        {
            CancellationToken token = ct;
            busy = true;
            bool screen = imageB64 != null;
            string useModel = !string.IsNullOrEmpty(overrideModel) ? overrideModel : cfg.model;
            routeMode = screen ? "screen" : (choice != null ? "clarify" : "model");
            badge.SetState("model", screen ? "Monitor → " + FriendlyModel(useModel) : "Jev → " + FriendlyModel(cfg.model), false);
            if (metaLbl.Text.Length == 0) metaLbl.Text = "menyusun jawaban…";
            hintLbl.Text = "Esc batal";
            btnCopy.Visible = false;
            btnAgain.Visible = false;
            bool firstDelta = true;
            answerText = "";
            try
            {
                List<Dictionary<string, object>> msgs = screen
                    ? ApiClient.BuildImageAnswerMessages(query, imageB64)
                    : ApiClient.BuildAnswerMessages(query, recent, choice);
                ChatResult res = await ApiClient.StreamChatAsync(cfg, useModel, msgs, delegate(string piece)
                {
                    if (firstDelta)
                    {
                        firstDelta = false;
                        placeholderActive = false;
                        answer.ForeColor = Theme.TextBody;
                        answer.Font = AnswerFont();
                        answer.Text = "";
                    }
                    formattedDone = false;
                    answerText += piece;
                    answer.AppendText(piece);
                    if (answer.ScrollBars == RichTextBoxScrollBars.Vertical)
                    {
                        answer.SelectionStart = answer.TextLength;
                        answer.ScrollToCaret();
                    }
                    answerDirty = true;
                }, token, screen ? "low" : null);

                if (token.IsCancellationRequested) { busy = false; return; }
                answerText = res.Text;
                placeholderActive = false;
                RenderAnswerFormatted();
                busy = false;
                btnCopy.Visible = true;
                btnAgain.Visible = true;
                btnCopy.Text = "Salin";
                hintLbl.Text = "Enter tanya · Esc tutup";
                badge.SetState("model", screen ? "Monitor → " + FriendlyModel(res.Model) : (routeMode == "clarify" ? "Jev → Pilihan → " + FriendlyModel(res.Model) : "Jev → " + FriendlyModel(res.Model)), false);
                metaLbl.Text = res.Model + " · " + Seconds(res.Ms);
                errorLbl.Visible = false;
                if (!screen) SetNote(null);
                string userTurn = screen ? query + " [screenshot monitor]" : (choice != null ? query + " [pilihan: " + choice + "]" : query);
                PushTurns(userTurn, res.Text);
                SaveHistoryEntry(query, choice, "model", routeMode, res.Model, res.Text, res.Ms);
                LayoutActive();
            }
            catch (OperationCanceledException)
            {
                busy = false;
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) { busy = false; return; }
                busy = false;
                ShowError(ex.Message);
            }
        }

        void ShowError(string message)
        {
            answer.Visible = false;
            clarifyQLbl.Visible = false;
            foreach (SoftButton b in optionButtons) panelFlow.Controls.Remove(b);
            optionButtons.Clear();
            pendingOptions = null;
            errorLbl.Text = message ?? "Terjadi kesalahan.";
            errorLbl.Visible = true;
            badge.SetState("error", "Gagal", false);
            btnCopy.Visible = false;
            btnAgain.Visible = true;
            hintLbl.Text = "Enter coba lagi · Esc tutup";
            LayoutActive();
        }

        /* ----------------------------- demo (dev-only) ----------------------------- */

        public void RunDemo()
        {
            ShowPalette();
            string st = DemoState;
            if (st == "busy")
            {
                hasPanel = true; busy = true; currentQuery = "jelaskan beda liveness dan readiness probe";
                input.Text = currentQuery; ResetFlow();
                badge.SetState("idle", "Jev menimbang", true);
                hintLbl.Text = "Esc batal";
                ShowPlaceholder("Menyusun jawaban…");
            }
            else if (st == "direct")
            {
                hasPanel = true; currentQuery = "berapa 15 persen dari 240";
                input.Text = currentQuery; ResetFlow();
                badge.SetState("direct", "Jev → Jawab langsung", false);
                metaLbl.Text = "0.4s · instan";
                answerText = "15% dari 240 = 36";
                answer.ForeColor = Theme.TextBody; answer.Text = answerText; answer.Visible = true;
                btnCopy.Visible = true; btnAgain.Visible = true;
            }
            else if (st == "answer")
            {
                hasPanel = true; currentQuery = "healthcheck litellm buat BE apa";
                input.Text = currentQuery; ResetFlow();
                badge.SetState("model", "Jev → deepseek-v4.1-flash", false);
                metaLbl.Text = "deepseek-v4.1-flash · 6.7s";
                answerText = "Untuk LiteLLM Proxy, endpoint health-nya:\n\n- **`GET /health/liveliness`** → respons cepat, tanpa cek dependensi. Cocok untuk **liveness probe**.\n- **`GET /health/readiness`** → cek kesiapan termasuk koneksi DB. Cocok untuk **readiness probe**.\n\n## Contoh Kubernetes\n```\nlivenessProbe:\n  httpGet: { path: /health/liveliness, port: 4000 }\n```";
                RenderAnswerFormatted(); answer.Visible = true;
                btnCopy.Visible = true; btnAgain.Visible = true;
            }
            else if (st == "clarify")
            {
                hasPanel = true; currentQuery = "cara deploy";
                input.Text = currentQuery; ResetFlow();
                badge.SetState("clarify", "Jev → Pilihan", false);
                metaLbl.Text = "pilih salah satu · 0.5s";
                pendingOptions = new List<string> { "Deploy ke Kubernetes", "Deploy ke Vercel", "Deploy Docker Compose di VM" };
                clarifyQLbl.Visible = true; clarifyQLbl.Text = "Maksudnya yang mana?";
                RenderClarifyOptions(pendingOptions);
                hintLbl.Text = "Klik opsi atau Alt+1…4";
            }
            else if (st == "error")
            {
                hasPanel = true; currentQuery = "ringkas email ini";
                input.Text = currentQuery; ResetFlow();
                ShowError("API key OpenCode Go belum ditemukan. Login lewat `opencode auth login` atau isi di Pengaturan.");
            }
            else if (st == "settings")
            {
                OpenSettings();
            }
            else if (st == "motion")
            {
                MotionBench();
                return;
            }
            UpdatePanelVisibility();
            LayoutHeader();
            LayoutActive();
            if (!string.IsNullOrEmpty(DemoShot))
            {
                Timer t = new Timer();
                t.Interval = 1100;
                t.Tick += delegate
                {
                    t.Stop();
                    try { CaptureSelf(DemoShot); } catch (Exception ex) { Log("demo shot failed: " + ex.Message); }
                    Log("demo frames n=" + Motion.FrameCount + " avg=" + (Motion.FrameCount > 0 ? (Motion.FrameSumMs / Motion.FrameCount).ToString("0.0") : "-") + "ms max=" + Motion.FrameMaxMs.ToString("0.0") + "ms");
                    exiting = true;
                    Application.ExitThread();
                };
                t.Start();
            }
        }

        /* Replays show/hide and a height change, logging frame pacing per phase. */
        void MotionBench()
        {
            string[] phases = { "warm", "hide", "show", "grow", "shrink", "hide2", "show2" };
            int step = 0;
            Timer t = new Timer();
            t.Interval = 650;
            t.Tick += delegate
            {
                if (step > 0)
                    Log("bench " + phases[step - 1] + " frames=" + Motion.FrameCount + " avg=" + (Motion.FrameCount > 0 ? (Motion.FrameSumMs / Motion.FrameCount).ToString("0.0") : "-") + "ms max=" + Motion.FrameMaxMs.ToString("0.0") + "ms");
                Motion.FrameCount = 0; Motion.FrameSumMs = 0; Motion.FrameMaxMs = 0;
                if (step >= phases.Length) { t.Stop(); exiting = true; Application.ExitThread(); return; }
                string ph = phases[step++];
                if (ph == "hide" || ph == "hide2") HidePalette(false);
                else if (ph == "show" || ph == "show2") ShowPalette();
                else if (ph == "grow") { hasPanel = true; answerText = "Baris satu\nBaris dua\nBaris tiga\nBaris empat\nBaris lima\nBaris enam\nBaris tujuh\nBaris delapan"; RenderAnswerFormatted(); answer.Visible = true; btnCopy.Visible = true; btnAgain.Visible = true; badge.SetState("model", "Jev → model", false); UpdatePanelVisibility(); LayoutActive(); }
                else if (ph == "shrink") { hasPanel = false; ResetFlow(); UpdatePanelVisibility(); LayoutActive(); }
                else { hasPanel = false; UpdatePanelVisibility(); LayoutActive(); }
            };
            t.Start();
        }

        void CaptureSelf(string path)
        {
            int pad = Theme.P(28);
            Rectangle b = Bounds;
            using (Bitmap bmp = new Bitmap(b.Width + pad * 2, b.Height + pad * 2))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                    g.CopyFromScreen(b.X - pad, b.Y - pad, 0, 0, bmp.Size);
                bmp.Save(path, ImageFormat.Png);
            }
        }

        void RenderAnswerFormatted()
        {
            answer.SuspendLayout();
            answer.Clear();
            answer.ForeColor = Theme.TextBody;
            answer.Font = AnswerFont();
            Font normal = AnswerFont();
            Font bold = Theme.Font(10f, FontStyle.Bold);
            Font head = Theme.Display(11f, FontStyle.Bold);
            Font codeFont = Theme.Mono(9f);
            string raw = (answerText ?? "").Replace("\r\n", "\n");
            string[] lines = raw.Split('\n');
            bool inCode = false;
            foreach (string lineRaw in lines)
            {
                string line = lineRaw;
                if (line.TrimStart().StartsWith("```"))
                {
                    inCode = !inCode;
                    continue;
                }
                if (inCode)
                {
                    AppendInline(line, codeFont, Theme.TextSoft, bold, codeFont);
                    answer.AppendText("\n");
                    continue;
                }
                bool isHead = false;
                if (line.StartsWith("### ")) { line = line.Substring(4); isHead = true; }
                else if (line.StartsWith("## ")) { line = line.Substring(3); isHead = true; }
                else if (line.StartsWith("# ")) { line = line.Substring(2); isHead = true; }
                else if (line.StartsWith("- ") || line.StartsWith("* ")) line = "• " + line.Substring(2);
                AppendInline(line, isHead ? head : normal, Theme.TextBody, bold, codeFont);
                answer.AppendText("\n");
            }
            answer.Select(0, 0);
            answer.ResumeLayout();
            formattedDone = true;
        }

        void AppendInline(string line, Font baseFont, Color baseColor, Font boldFont, Font codeFont)
        {
            string[] parts = Regex.Split(line, @"(\*\*[^*]+\*\*|`[^`]+`)");
            foreach (string part in parts)
            {
                if (part.Length == 0) continue;
                if (part.StartsWith("**") && part.EndsWith("**") && part.Length > 4)
                {
                    answer.SelectionFont = boldFont;
                    answer.SelectionColor = Theme.TextCol;
                    answer.AppendText(part.Substring(2, part.Length - 4).Replace("`", ""));
                }
                else if (part.StartsWith("`") && part.EndsWith("`") && part.Length > 2)
                {
                    answer.SelectionFont = codeFont;
                    answer.SelectionColor = Theme.TextCol;
                    answer.AppendText(part.Substring(1, part.Length - 2));
                }
                else
                {
                    answer.SelectionFont = baseFont;
                    answer.SelectionColor = baseColor;
                    answer.AppendText(part);
                }
            }
        }
    }
}
