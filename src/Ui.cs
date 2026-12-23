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

namespace Vizor
{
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
        static bool fast;
        public static double FrameMaxMs, FrameSumMs;
        public static int FrameCount;

        public static double NowMs { get { return clock.Elapsed.TotalMilliseconds; } }

        public static bool Off;          // user setting; Windows' own switch is respected too
        public static double Pace = 1;   // 1 = normal

        public static bool Reduced
        {
            get
            {
                if (Off) return true;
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

        /* Runs loops at tween cadence; set only while something is visibly moving. */
        public static bool Fast { get { return fast; } set { if (fast == value) return; fast = value; if (value) Ensure(); else Settle(); } }
        static bool Busy { get { return tweens.Count > 0 || fast; } }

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
            if (Busy && !hiRes) { try { timeBeginPeriod(1); } catch { } hiRes = true; }
            timer.Interval = Busy ? 1 : 16;
            if (!timer.Enabled) { lastFrame = clock.ElapsedTicks; timer.Start(); }
        }

        static void Settle()
        {
            if (!Busy && hiRes) { try { timeEndPeriod(1); } catch { } hiRes = false; }
            if (timer == null) return;
            if (tweens.Count == 0 && loops.Count == 0) timer.Stop();
            else timer.Interval = Busy ? 1 : 16;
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

    /* Outlined button; Primary fills with the accent. Left-aligned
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
                fill = Theme.Mix(Theme.T.Accent, Theme.T.Fg, hoverT * 0.35 + pressT * 0.25);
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

    /* Sliding switch: knob glides with exponential ease-out; track lights up when on. */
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
            Color fill = Theme.Mix(Theme.Mix(Theme.BgSoft, Theme.Hover, hoverT), Theme.T.Accent, onT);
            Color border = Theme.Mix(Theme.Mix(Theme.LineStrong, Theme.Muted, hoverT * 0.5), Theme.T.Accent, onT);
            using (GraphicsPath path = Theme.RoundRect(track, th / 2f))
            using (SolidBrush b = new SolidBrush(fill))
            using (Pen pen = new Pen(border, 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(pen, path);
            }
            float kd = th - Theme.P(6);
            float kx = track.X + Theme.P(3) + (float)((tw - kd - Theme.P(6)) * onT);
            Theme.Fill(g, Theme.Mix(Theme.Muted, Theme.Bg, onT), (int)Math.Round(kx), (int)track.Y + Theme.P(3), kd, kd);
            Rectangle textRect = new Rectangle(Theme.P(28 + 9), 0, Width - Theme.P(28 + 9), Height);
            TextRenderer.DrawText(g, Caption, Font, textRect, Theme.Mix(Theme.TextSoft, Theme.TextCol, hoverT), TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    /* One earlier question. The focused row opens in place to show how its answer began. */
    public class HistoryItem : HoverControl
    {
        public string Title = "", Meta = "", Preview = "";
        public double H, Att;       // eased by the list, see PaletteForm.GlideHome

        public static PointF LensAt; // in the list's coordinates
        public static double LensOn;

        public static int Base { get { return Theme.P(42); } }
        public static int Spare { get { return Theme.P(42); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Skin s = Theme.T;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            using (GraphicsPath p = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Theme.P(4)))
            using (SolidBrush b = new SolidBrush(Theme.Mix(s.Muted, s.Focus, Att)))
            using (Pen edge = new Pen(Theme.Mix(s.Border, s.Accent, Att * 0.75)))
            {
                g.FillPath(b, p);
                g.DrawPath(edge, p);
            }
            Theme.Lens(g, new PointF(LensAt.X - Left, LensAt.Y - Top), LensOn); // over the row, under the words
            Theme.Fill(g, Theme.A(s.Accent, Att), 0, 0, Width, Theme.P(2));
            const TextFormatFlags One = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            int x = Theme.P(12), metaW = TextRenderer.MeasureText(Meta, Theme.Label).Width + Theme.P(4);
            TextRenderer.DrawText(g, Meta, Theme.Label, new Rectangle(Width - x - metaW, Theme.P(2), metaW, Base - Theme.P(2)), s.Fg3, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, Title, TitleFont, new Rectangle(x, Theme.P(2), Width - 2 * x - metaW - Theme.P(8), Base - Theme.P(2)), Theme.Mix(s.Fg2, s.Fg, Att), One);
            if (Height > Base + Theme.P(8))
                TextRenderer.DrawText(g, Preview, Theme.FootFont, new Rectangle(x, Base - Theme.P(4), Width - 2 * x, Spare - Theme.P(6)), Theme.Mix(s.Focus, s.Fg2, (Height - Base) / (double)Spare), TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        static Font titleFont;
        static Font TitleFont { get { return titleFont ?? (titleFont = Theme.Font(9.5f, FontStyle.Regular)); } }
    }

    /* How much of the plan is gone, one meter per limit. */
    public class UsageControl : Control
    {
        public int[] Percent;
        public string[] Names;

        public UsageControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Bg);
            if (Percent == null) return;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            int cell = Width / Percent.Length;
            float y = (Height - Theme.Label.GetHeight(g)) / 2f;
            for (int i = 0; i < Percent.Length; i++)
            {
                float x = Theme.Track(g, Names[i], Theme.Label, Theme.T.Fg3, i * cell, y) + Theme.P(8);
                string v = Percent[i] + "%";
                int w = (int)((i + 1) * cell - Theme.P(20) - AnswerLayout.Measure("100%", Theme.Label) - x);
                Theme.Meter(g, new Rectangle((int)x, Height / 2 - Theme.P(5), w, Theme.P(10)), Percent[i] / 100.0);
                using (SolidBrush b = new SolidBrush(Theme.T.Fg2)) g.DrawString(v, Theme.Label, b, x + w + Theme.P(7), y, AnswerLayout.Format);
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
            using (Pen pen = new Pen(Theme.Mix(Theme.Line, Theme.T.Accent, focusT), 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(pen, path);
            }
        }
    }

    /* Model name: type anything, or pick from what the server lists. Typing narrows the list. */
    public class ModelField : FieldBox
    {
        List<ModelInfo> items = new List<ModelInfo>();
        string settled = "";
        ContextMenuStrip menu;

        public ModelField(TextBox inner) : base(inner)
        {
            inner.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Down) { e.Handled = true; Open(); } };
        }

        public string Value { get { return Inner.Text.Trim(); } }
        int ArrowX { get { return Width - Theme.P(30); } }

        public void SetItems(List<ModelInfo> models, bool needImages, string selected)
        {
            items = new List<ModelInfo>();
            foreach (ModelInfo m in models) if (!needImages || m.images != false) items.Add(m);
            settled = selected ?? "";
            Inner.Text = settled;
        }

        void Open()
        {
            if (menu != null) menu.Dispose();
            menu = new ContextMenuStrip();
            menu.Renderer = new MonoMenuRenderer();
            menu.Font = Theme.Font(9f, FontStyle.Regular);
            menu.BackColor = Theme.BgSoft;
            List<ModelInfo> shown = ModelInfo.Shortlist(items, Value == settled ? "" : Value);
            foreach (ModelInfo m in shown)
            {
                string id = m.id;
                ToolStripMenuItem mi = new ToolStripMenuItem(m.Title().Replace("&", "&&"));
                mi.Checked = id == Value;
                mi.Click += delegate { settled = id; Inner.Text = id; Inner.SelectionStart = id.Length; };
                menu.Items.Add(mi);
            }
            if (shown.Count < items.Count || shown.Count == 0)
            {
                ToolStripMenuItem hint = new ToolStripMenuItem(items.Count == 0 ? Lang.T("Type the model name") : Lang.T("Type part of a name to search all ") + items.Count);
                hint.Enabled = false;
                menu.Items.Add(hint);
            }
            menu.MinimumSize = new Size(Width, 0);
            menu.Show(this, new Point(0, Height + Theme.P(4)));
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Cursor = e.X >= ArrowX ? Cursors.Hand : Cursors.IBeam; }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left && e.X >= ArrowX) Open(); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            Inner.Width = Math.Max(10, ArrowX - Inner.Left);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            float cx = Width - Theme.P(16), cy = Height / 2f, r = 3.2f * Theme.S;
            using (Pen pen = new Pen(Theme.Muted, Math.Max(1.2f, 1.3f * Theme.S)))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                e.Graphics.DrawLines(pen, new PointF[] { new PointF(cx - r, cy - r * 0.5f), new PointF(cx, cy + r * 0.5f), new PointF(cx + r, cy - r * 0.5f) });
            }
        }
    }

    /* Choice selector: a field-shaped button that opens a mono dropdown menu. */
    public class ModelPicker : SoftButton
    {
        public readonly List<string> Ids = new List<string>();
        public readonly List<string> Labels = new List<string>();
        public string SelectedId = "";
        public Action Changed;
        ContextMenuStrip menu;

        public ModelPicker()
        {
            AlignLeft = true;
            PadLeft = Theme.P(7); // TextRenderer adds ~3px; aligns with FieldBox text
            Font = Theme.Font(9f, FontStyle.Regular);
        }

        public void SetChoices(string selected, params string[] idThenLabel)
        {
            Ids.Clear(); Labels.Clear();
            for (int i = 0; i + 1 < idThenLabel.Length; i += 2) { Ids.Add(idThenLabel[i]); Labels.Add(idThenLabel[i + 1]); }
            if (!Ids.Contains(selected)) { Ids.Add(selected); Labels.Add(selected); }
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
                mi.Click += delegate { Select(id); if (Changed != null) Changed(); };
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
}
