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
    public partial class PaletteForm : Form
    {
        const int HOTKEY_ID = 0x4A01;
        const int HOTKEY_SCREEN_ID = 0x4A02;
        const int HOTKEY_HERMES_ID = 0x4A03;
        const int WM_HOTKEY = 0x0312;

        /* A second launch asks the running copy to show itself. */
        static EventWaitHandle RevealSignal() { return new EventWaitHandle(false, EventResetMode.AutoReset, "Vizor_Reveal_v1"); }
        public static void RevealRunning() { using (EventWaitHandle s = RevealSignal()) s.Set(); }
        EventWaitHandle reveal;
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
        string apiKey = "", apiKeySource = "none";
        bool settingsOpen, exiting, allowVisible, hasShot;
        bool toHermes;                        // the next question goes to Hermes, once
        DateTime lastHiddenAt = DateTime.MinValue;
        int baseWidth = 744;

        // header
        DoubleBufferedPanel header;
        TextBox input;
        IconButton btnClear, btnGear;
        ThumbControl thumb;
        KeyHintControl keyHint;
        Panel divider;

        // home view
        DoubleBufferedPanel panelHome;
        Label lblRecent, homeEmpty;
        SoftButton btnClearHistory;
        List<HistoryItem> historyItems = new List<HistoryItem>();

        // settings view
        DoubleBufferedPanel panelSettings;
        Label lblSetTitle, lblShortcut, lblScreenShortcut, lblHermesShortcut, lblModel, lblScreenModel, lblApi, lblBaseUrl;
        TextBox txtShortcut, txtScreenShortcut, txtHermesShortcut, txtApiKey, txtBaseUrl;
        ModelField cmbModel, cmbScreenModel;
        ModelPicker pickProvider, pickLeave, pickSide, pickSize, pickMotion;
        Label lblLeave, lblSide, lblSize, lblMotion, lblLang;
        ModelPicker pickLang, pickTheme;
        Label lblTheme;
        UsageControl usage;
        Label lblProvider, lblNote;
        AppConfig draft;                      // provider fields being edited; nothing counts until Save
        List<ModelInfo> draftModels;
        Dictionary<TextBox, FieldBox> fieldHosts = new Dictionary<TextBox, FieldBox>();
        ToggleControl togPoint, togJev, togLogin;
        SoftButton btnCloseSettings, btnSave, btnTest, btnRefreshModels, btnClearKey;
        Label statusLbl;

        NotifyIcon tray;
        Deck.Desk desk;                       // the widget: sessions, today, MoM, jobs
        ContextMenuStrip trayMenu;
        string shortcutError = "";
        string screenShortcutError = "", hermesShortcutError = "";

        // motion
        Tween heightTween, fadeTween;
        int heightTarget = -1;
        bool settingHeight, hiding;

        // dev-only: --demo <state> [--shot <png>] renders a seeded state without network or tray
        public static string DemoState, DemoShot;
        static bool Demo { get { return DemoState != null; } }

        public PaletteForm()
        {
            cfg = ConfigStore.LoadConfig();
            history = ConfigStore.LoadHistory();
            models = ConfigStore.LoadModelCache(cfg.provider);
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
            Text = "Vizor";
            Font = Theme.Font(9f, FontStyle.Regular);
            Width = baseWidth;
            Height = Theme.P(120);
            AutoScaleMode = AutoScaleMode.None;

            ApplyLook();
            answer.Hold = delegate { return Visible && !hiding; };
            BuildHeader();
            BuildHome();
            BuildSettings();

            if (!Demo) { BuildTray(); MigrateAutoStart(); BuildDesk(); After(1500, AnswerWindow.Warm); }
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

        void SetCue()
        {
            if (input.IsHandleCreated) try { SendMessage(input.Handle, 0x1501, (IntPtr)1, toHermes ? Lang.T("Ask Hermes once") : hasShot ? Lang.T("Ask about this screen") : Lang.T("Ask anything")); } catch { }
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
            input.AutoSize = false; // the font is taller than the box would make itself
            input.TextChanged += InputTextChanged;
            input.KeyDown += InputKeyDown;
            input.HandleCreated += delegate
            {
                SetCue();
            };
            input.AccessibleName = Lang.T("Question");
            header.Controls.Add(input);

            thumb = new ThumbControl();
            thumb.Visible = false;
            header.Controls.Add(thumb);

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

            destBar = new DoubleBufferedPanel();
            destBar.BackColor = Theme.Bg;
            destBar.Paint += DestinationPaint;
            destBar.MouseDown += DestinationClick;
            destBar.MouseMove += delegate(object s, MouseEventArgs e) { destBar.Cursor = destination != null && !destination.CanSend && destFix.Contains(e.Location) ? Cursors.Hand : Cursors.Default; };
            destBar.AccessibleName = Lang.T("Destination");
            destBar.Visible = false;
            Controls.Add(destBar);
        }

        void BuildHome()
        {
            panelHome = new DoubleBufferedPanel();
            panelHome.BackColor = Theme.Bg;
            panelHome.Paint += delegate(object s, PaintEventArgs e)
            {
                Theme.Field(e.Graphics, panelHome.ClientRectangle, HistoryItem.LensAt, HistoryItem.LensOn);
                Theme.Lens(e.Graphics, HistoryItem.LensAt, HistoryItem.LensOn);
            };
            Controls.Add(panelHome);

            BuildSnippets();

            lblRecent = new Label();
            lblRecent.AutoSize = false;
            lblRecent.BackColor = Theme.Bg;
            lblRecent.ForeColor = Theme.Dim;
            lblRecent.Font = Theme.Font(8.25f, FontStyle.Regular);
            lblRecent.TextAlign = ContentAlignment.MiddleLeft;
            lblRecent.Text = Lang.T("Recent");
            lblRecent.UseMnemonic = false;
            panelHome.Controls.Add(lblRecent);

            btnClearHistory = FlatButton(Lang.T("Clear"), delegate { if (hasShot) { AttachShot(null); RenderHome(); LayoutHeader(); LayoutActive(); input.Focus(); } else ClearHistory(); });
            btnClearHistory.Quiet = true;
            btnClearHistory.Font = Theme.Font(8f, FontStyle.Regular);
            panelHome.Controls.Add(btnClearHistory);

            homeEmpty = new Label();
            homeEmpty.AutoSize = false;
            homeEmpty.BackColor = Theme.Bg;
            homeEmpty.ForeColor = Theme.Dim;
            homeEmpty.Font = Theme.Font(8.5f, FontStyle.Regular);
            homeEmpty.UseMnemonic = false;
            homeEmpty.Text = Lang.T("Nothing here yet. Answers are written in the corner of your screen.");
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
            lblSetTitle.Text = Lang.T("Settings");
            lblSetTitle.TextAlign = ContentAlignment.MiddleLeft;
            panelSettings.Controls.Add(lblSetTitle);

            btnCloseSettings = FlatButton(Lang.T("Close"), delegate { CloseSettings(); });
            btnCloseSettings.Quiet = true;
            btnCloseSettings.Font = Theme.Font(8f, FontStyle.Regular);
            panelSettings.Controls.Add(btnCloseSettings);

            lblShortcut = MakeFieldLabel(Lang.T("Ask shortcut"));
            panelSettings.Controls.Add(lblShortcut);
            txtShortcut = MakeTextBox();
            panelSettings.Controls.Add(fieldHosts[txtShortcut]);

            lblScreenShortcut = MakeFieldLabel(Lang.T("Ask about screen shortcut"));
            panelSettings.Controls.Add(lblScreenShortcut);
            txtScreenShortcut = MakeTextBox();
            panelSettings.Controls.Add(fieldHosts[txtScreenShortcut]);

            lblHermesShortcut = MakeFieldLabel(Lang.T("Ask Hermes once shortcut"));
            panelSettings.Controls.Add(lblHermesShortcut);
            txtHermesShortcut = MakeTextBox();
            panelSettings.Controls.Add(fieldHosts[txtHermesShortcut]);

            lblModel = MakeFieldLabel(Lang.T("Answer model"));
            panelSettings.Controls.Add(lblModel);
            cmbModel = new ModelField(MakeInner());
            panelSettings.Controls.Add(cmbModel);

            lblScreenModel = MakeFieldLabel(Lang.T("Screen model (must read images)"));
            panelSettings.Controls.Add(lblScreenModel);
            cmbScreenModel = new ModelField(MakeInner());
            panelSettings.Controls.Add(cmbScreenModel);

            lblProvider = MakeFieldLabel(Lang.T("Provider")); pickProvider = new ModelPicker();
            pickProvider.Changed = delegate { CollectProvider(); draft.Use(pickProvider.SelectedId); PopulateProvider(); LayoutActive(); };
            lblNote = MakeFieldLabel("");
            lblNote.TextAlign = ContentAlignment.MiddleLeft;
            lblNote.AutoEllipsis = true;
            lblNote.Click += delegate { string url = draft.Info().KeyUrl; if (url.Length > 0) try { System.Diagnostics.Process.Start(url); } catch { } };
            panelSettings.Controls.AddRange(new Control[] { lblProvider, pickProvider, lblNote });

            lblLeave = MakeFieldLabel(Lang.T("Answers fade after")); pickLeave = new ModelPicker();
            lblSide = MakeFieldLabel(Lang.T("Answer position")); pickSide = new ModelPicker();
            lblSize = MakeFieldLabel(Lang.T("Answer text size")); pickSize = new ModelPicker();
            lblMotion = MakeFieldLabel(Lang.T("Animation")); pickMotion = new ModelPicker();
            lblLang = MakeFieldLabel(Lang.T("Language")); pickLang = new ModelPicker();
            lblTheme = MakeFieldLabel(Lang.T("Theme")); pickTheme = new ModelPicker();
            usage = new UsageControl { Visible = false };
            panelSettings.Controls.AddRange(new Control[] { lblTheme, pickTheme, usage });
            panelSettings.Controls.AddRange(new Control[] { lblLang, pickLang, lblLeave, pickLeave, lblSide, pickSide, lblSize, pickSize, lblMotion, pickMotion });

            togPoint = new ToggleControl(); togPoint.Caption = Lang.T("Mark it on screen when I ask where"); panelSettings.Controls.Add(togPoint);
            togJev = new ToggleControl(); togJev.Caption = Lang.T("Zoom in on the part you ask about (Jev)"); panelSettings.Controls.Add(togJev);
            togLogin = new ToggleControl(); togLogin.Caption = Lang.T("Start at login"); panelSettings.Controls.Add(togLogin);

            lblBaseUrl = MakeFieldLabel(Lang.T("API address (OpenAI-compatible)"));
            panelSettings.Controls.Add(lblBaseUrl);
            txtBaseUrl = MakeTextBox();
            panelSettings.Controls.Add(fieldHosts[txtBaseUrl]);

            lblApi = MakeFieldLabel("API key");
            panelSettings.Controls.Add(lblApi);
            txtApiKey = MakeTextBox();
            txtApiKey.PasswordChar = '•';
            txtApiKey.TextChanged += delegate { }; 
            panelSettings.Controls.Add(fieldHosts[txtApiKey]);

            btnSave = FlatButton(Lang.T("Save"), delegate { SaveSettings(); });
            btnSave.Primary = true;
            panelSettings.Controls.Add(btnSave);

            btnTest = FlatButton(Lang.T("Test"), async delegate { await TestProvider(); });
            panelSettings.Controls.Add(btnTest);

            btnRefreshModels = FlatButton(Lang.T("Reload models"), async delegate { await RefreshModels(); });
            panelSettings.Controls.Add(btnRefreshModels);

            btnClearKey = FlatButton(Lang.T("Remove saved key"), delegate { ClearStoredKey(); });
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

        TextBox MakeInner()
        {
            TextBox t = new TextBox();
            t.ForeColor = Theme.TextBody;
            t.Font = Theme.Font(9f, FontStyle.Regular);
            return t;
        }

        TextBox MakeTextBox()
        {
            TextBox t = MakeInner();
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
            Invalidate(); // the outline moves with the edge
            if (settingHeight) return; // animated height step: content is already laid out for the target
            LayoutHeader();
            LayoutActive();
        }

        void UpdateRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using (GraphicsPath p = Theme.RoundRect(new RectangleF(0, 0, Width, Height), Theme.P(4)))
            {
                Region old = Region;
                Region = new Region(p);
                if (old != null) old.Dispose();
            }
        }

        void LayoutHeader()
        {
            if (header == null) return;
            header.SetBounds(Edge, Edge, Width - 2 * Edge, HeadH - Edge);
            divider.SetBounds(Edge, HeadH, Width - 2 * Edge, 1);
            int drop = StripH - Edge - Theme.P(2);
            int gearX = Width - Theme.P(14) - Theme.P(28);
            btnGear.SetBounds(gearX, drop + Theme.P(18), Theme.P(28), Theme.P(28));
            keyHint.Caption = PrettyShortcut(toHermes ? cfg.hermesShortcut : hasShot ? cfg.screenShortcut : cfg.shortcut);
            int khW = keyHint.MeasureWidth();
            keyHint.SetBounds(gearX - Theme.P(8) - khW, drop + Theme.P(21), khW, Theme.P(22));
            btnClear.SetBounds(keyHint.Left - Theme.P(2) - Theme.P(24), drop + Theme.P(18), Theme.P(24), Theme.P(28));
            int inputX = Theme.P(56);
            if (hasShot && thumb.Image != null)
            {
                thumb.SetBounds(inputX, drop + (Theme.P(64) - thumb.Image.Height) / 2, thumb.Image.Width, thumb.Image.Height);
                inputX = thumb.Right + Theme.P(12);
            }
            int inputRight = btnClear.Visible ? btnClear.Left - Theme.P(6) : keyHint.Left - Theme.P(8);
            input.SetBounds(inputX, drop + Theme.P(19), Math.Max(Theme.P(140), inputRight - inputX), Theme.P(30));
        }

        void LayoutActive()
        {
            if (panelHome == null || panelSettings == null) return;
            UpdatePanelVisibility();
            int contentH = settingsOpen ? LayoutSettings() : LayoutHome();
            int top = HeadH + 1;
            int barH = DestinationHeight();
            if (destBar != null)
            {
                destBar.Visible = barH > 0;
                destBar.SetBounds(Edge, top, Width - 2 * Edge, barH);
                destBar.Invalidate();
                top += barH;
            }
            panelHome.SetBounds(Edge, top, Width - 2 * Edge, contentH);
            panelSettings.SetBounds(Edge, top, Width - 2 * Edge, contentH);
            AnimateHeight(top + contentH + Edge);
        }

        /* Height glides to each new state instead of snapping. */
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

        int LayoutHome()
        {
            int padX = Theme.P(18);
            int W = Width - padX * 2;
            int snippetH = LayoutSnippets();
            int y = snippetH + Theme.P(11);
            lblRecent.SetBounds(padX - Theme.P(2), y, Theme.P(240), Theme.P(22));
            lblRecent.Text = toHermes ? Lang.T("One question, one answer. The session is deleted afterwards.") : hasShot ? Lang.T("Only sent when you press Enter, to ") + cfg.Info().Name : Lang.T("Recent");
            lblRecent.Width = TextRenderer.MeasureText(lblRecent.Text, lblRecent.Font).Width + Theme.P(8);
            btnClearHistory.Text = hasShot ? Lang.T("Remove screen") : Lang.T("Clear");
            btnClearHistory.Visible = !toHermes && (hasShot || history.Count > 0);
            int chw = btnClearHistory.MeasureWidth(Theme.P(10));
            btnClearHistory.SetBounds(Width - padX - chw + Theme.P(6), y, chw, Theme.P(24));
            y += Theme.P(24) + Theme.P(4);
            int visibleCount = toHermes || hasShot ? 0 : historyItems.Count;
            if (!toHermes && !hasShot && visibleCount > 0)
            {
                // Keep the whole palette inside the working area: at 150/200% DPI six rows plus a
                // snippet card can be taller than the screen, clipping the oldest rows.
                int room = Screen.FromPoint(Cursor.Position).WorkingArea.Height - (HeadH + 1) - DestinationHeight() - Edge - y;
                while (visibleCount > 0 && visibleCount * (HistoryItem.Base + ItemGap) + HistoryItem.Spare > room) visibleCount--;
            }
            for (int k = 0; k < historyItems.Count; k++) historyItems[k].Visible = !toHermes && !hasShot && k < visibleCount;
            if (hasShot || toHermes) { homeEmpty.Visible = false; return y + Theme.P(7); }

            homeTop = y;
            PlaceItems();
            if (visibleCount > 0) y += visibleCount * (HistoryItem.Base + ItemGap) + HistoryItem.Spare;
            if (visibleCount == 0)
            {
                if (historyItems.Count > 0) { homeEmpty.Visible = false; y += Theme.P(7); return y; }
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

        /* The scope follows the mouse a little behind it. Nothing is repainted while it rests. */
        double lensMs;
        Point? lensPinned; // dev: --demo lens

        void GlideLens()
        {
            if (!Visible || hiding) { HistoryItem.LensOn = 0; Motion.RemoveLoop(GlideLens); return; }
            double now = Motion.NowMs, dt = Math.Min(100, now - lensMs) / 1000;
            lensMs = now;
            Point at = lensPinned ?? panelHome.PointToClient(Cursor.Position);
            bool on = !settingsOpen && !Motion.Reduced && panelHome.ClientRectangle.Contains(at);
            PointF was = HistoryItem.LensAt;
            double wasOn = HistoryItem.LensOn, k = 1 - Math.Exp(-24 * dt);
            if (on) HistoryItem.LensAt = wasOn <= 0 ? (PointF)at : new PointF((float)(was.X + (at.X - was.X) * k), (float)(was.Y + (at.Y - was.Y) * k));
            double to = on ? 1 : 0, next = wasOn + (to - wasOn) * (1 - Math.Exp(-16 * dt));
            HistoryItem.LensOn = Math.Abs(to - next) < 0.01 ? to : next;
            if (HistoryItem.LensOn == wasOn && (wasOn == 0 || Math.Abs(was.X - HistoryItem.LensAt.X) + Math.Abs(was.Y - HistoryItem.LensAt.Y) < 0.05)) return;
            panelHome.Invalidate(false);
            int reach = Theme.P(60);
            foreach (HistoryItem i in historyItems) if (i.Bottom > HistoryItem.LensAt.Y - reach - Theme.P(20) && i.Top < HistoryItem.LensAt.Y + reach + Theme.P(20)) i.Invalidate();
        }

        /* The list keeps one fixed height: the row under the mouse takes the spare room, so
           nothing slides out from under the cursor. */
        static int ItemGap { get { return Theme.P(5); } }
        int homeTop;
        HistoryItem focusItem;
        double homeMs;

        void PlaceItems()
        {
            double y = homeTop;
            foreach (HistoryItem i in historyItems)
            {
                int top = (int)Math.Round(y);
                i.SetBounds(Theme.P(14), top, Width - 2 * Edge - Theme.P(28), (int)Math.Round(y + i.H) - top);
                y += i.H + ItemGap;
            }
        }

        void FocusItem(HistoryItem item)
        {
            if (focusItem == item) return;
            focusItem = item;
            homeMs = Motion.NowMs;
            Motion.AddLoop(GlideHome);
        }

        void GlideHome()
        {
            double now = Motion.NowMs, k = Motion.Reduced ? 1 : 1 - Math.Exp(-14 * Math.Min(100, now - homeMs) / 1000), rest = 0;
            homeMs = now;
            bool moving = false;
            foreach (HistoryItem i in historyItems)
            {
                if (i == focusItem) continue;
                i.H += (HistoryItem.Base - i.H) * k;
                i.Att += (0 - i.Att) * k;
                if (i.H - HistoryItem.Base < 0.4) { i.H = HistoryItem.Base; i.Att = 0; } else moving = true;
                rest += i.H;
            }
            if (focusItem != null && historyItems.Contains(focusItem))
            {
                focusItem.H = historyItems.Count * HistoryItem.Base + HistoryItem.Spare - rest;
                focusItem.Att = moving ? focusItem.Att + (1 - focusItem.Att) * k : 1;
            }
            PlaceItems();
            foreach (HistoryItem i in historyItems) i.Invalidate();
            if (!moving) Motion.RemoveLoop(GlideHome);
        }

        /* Two label-over-field pairs side by side; returns the y of the next row. */
        int FieldRow(int y, Label la, Control a, Label lb, Control b)
        {
            int padX = Theme.P(18), gap = Theme.P(14), w = (Width - padX * 2 - gap) / 2;
            la.SetBounds(padX, y, w, Theme.P(15));
            a.SetBounds(padX, y + Theme.P(18), w, Theme.P(28));
            if (b != null)
            {
                lb.SetBounds(padX + w + gap, y, w, Theme.P(15));
                b.SetBounds(padX + w + gap, y + Theme.P(18), w, Theme.P(28));
            }
            return y + Theme.P(18 + 28 + 11);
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

            y = FieldRow(y, lblShortcut, fieldHosts[txtShortcut], lblScreenShortcut, fieldHosts[txtScreenShortcut]);
            y = FieldRow(y, lblHermesShortcut, fieldHosts[txtHermesShortcut], null, null);
            y = FieldRow(y, lblProvider, pickProvider, lblApi, fieldHosts[txtApiKey]);
            y = FieldRow(y, lblModel, cmbModel, lblScreenModel, cmbScreenModel);
            lblNote.SetBounds(padX, y - Theme.P(6), W, Theme.P(18));
            usage.SetBounds(padX, y - Theme.P(6), W, Theme.P(18));
            y += Theme.P(18);
            y = FieldRow(y, lblLeave, pickLeave, lblSide, pickSide);
            y = FieldRow(y, lblSize, pickSize, lblMotion, pickMotion);
            y = FieldRow(y, lblTheme, pickTheme, lblLang, pickLang);
            if (draft != null && draft.provider == Providers.Custom) y = FieldRow(y, lblBaseUrl, fieldHosts[txtBaseUrl], null, null);

            int tx = padX;
            y += Theme.P(2);
            togPoint.SetBounds(tx, y, togPoint.MeasureWidth(), Theme.P(22)); tx += togPoint.Width + Theme.P(14);
            togJev.SetBounds(tx, y, togJev.MeasureWidth(), Theme.P(22));
            y += Theme.P(22) + Theme.P(8);
            togLogin.SetBounds(padX, y, togLogin.MeasureWidth(), Theme.P(22));
            y += Theme.P(22) + Theme.P(14);

            // Buttons
            btnSave.SetBounds(padX, y, Math.Max(Theme.P(84), btnSave.MeasureWidth(Theme.P(18))), Theme.P(29));
            btnTest.SetBounds(btnSave.Right + Theme.P(7), y, btnTest.MeasureWidth(Theme.P(14)), Theme.P(29));
            btnRefreshModels.SetBounds(btnTest.Right + Theme.P(7), y, btnRefreshModels.MeasureWidth(Theme.P(14)), Theme.P(29));
            btnClearKey.SetBounds(btnRefreshModels.Right + Theme.P(7), y, btnClearKey.MeasureWidth(Theme.P(14)), Theme.P(29));
            statusLbl.SetBounds(padX, y + Theme.P(33), W, Theme.P(18));
            y += Theme.P(33) + Theme.P(18) + Theme.P(10);
            return y;
        }

        /* ----------------------------- header paint ----------------------------- */

        static int Edge { get { return Theme.P(2); } }      // room for the outline and its corner brackets
        static int StripH { get { return Theme.P(30); } }
        static int HeadH { get { return StripH + Theme.P(60); } }
        RectangleF MarkRect() { return new RectangleF(Theme.P(17), StripH + Theme.P(16), Theme.P(26), Theme.P(26)); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle r = ClientRectangle;
            Theme.Outline(e.Graphics, Theme.T.Strong, r, Theme.Px);
            Theme.Brackets(e.Graphics, Theme.T.Accent, r, Theme.P(14), Edge);
        }

        void HeaderPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Skin s = Theme.T;
            int h = StripH - Edge;
            Theme.Fill(g, s.Muted, 0, 0, header.Width, h);
            Theme.Fill(g, s.Border, 0, h, header.Width, Theme.Px);
            Theme.Fill(g, s.Accent, Theme.P(16), (h - Theme.P(6)) / 2, Theme.P(6), Theme.P(6));
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            float y = (h - Theme.Label.GetHeight(g)) / 2f;
            Theme.Track(g, "Vizor", Theme.LabelBold, s.Fg, Theme.P(30), y);
            // Where the next question goes, always in sight.
            string to = DestinationShown ? "" : toHermes ? "Hermes / " + Lang.T("one question") : DestinationName() + " / " + (hasShot && cfg.screenModel.Length > 0 ? cfg.screenModel : cfg.model);
            using (SolidBrush b = new SolidBrush(s.Fg3)) g.DrawString(to, Theme.Label, b, header.Width - Theme.P(16) - AnswerLayout.Measure(to, Theme.Label), y, AnswerLayout.Format);
            Theme.DrawMark(g, MarkRect());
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
                int pref = 1; // square corners: the palette draws its own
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
            UnregisterHotKey(Handle, HOTKEY_SCREEN_ID);
            UnregisterHotKey(Handle, HOTKEY_HERMES_ID);
            answer.Dispose();
            pointer.Dispose();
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
                    AskAboutScreen();
                    return;
                }
                if (id == HOTKEY_HERMES_ID)
                {
                    Log("WM_HOTKEY hermes");
                    AskHermes();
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
                error = Lang.T("Shortcut not recognised: ") + accel;
                return false;
            }
            bool ok = RegisterHotKey(Handle, id, mods, vk);
            if (!ok) error = "Shortcut " + PrettyShortcut(accel) + Lang.T(" could not be registered. Another app may be using it.");
            Log("hotkey " + id + " register " + accel + " mods=" + mods + " vk=" + vk + " ok=" + ok + " err=" + error);
            return ok;
        }

        bool RegisterHotkeysFromConfig()
        {
            if (!IsHandleCreated) return false;
            bool a = RegisterOne(HOTKEY_ID, cfg.shortcut, out shortcutError);
            bool b = RegisterOne(HOTKEY_SCREEN_ID, cfg.screenShortcut, out screenShortcutError);
            bool c = RegisterOne(HOTKEY_HERMES_ID, cfg.hermesShortcut, out hermesShortcutError);
            return a && b && c;
        }

        /* ----------------------------- show / hide ----------------------------- */

        void PositionWindow()
        {
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int h = heightTarget > 0 ? heightTarget : Height;
            int x = wa.X + (wa.Width - Width) / 2;
            int y = wa.Y + (int)(wa.Height * 0.34);
            if (y + h > wa.Bottom) y = wa.Bottom - h; // a tall palette (high DPI, snippets, history) must stay on screen
            if (y < wa.Y) y = wa.Y;
            if (x < wa.X) x = wa.X;
            if (x + Width > wa.Right) x = Math.Max(wa.X, wa.Right - Width);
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
            RefreshDestination();
            RenderHome();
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
            lensMs = Motion.NowMs;
            Motion.AddLoop(GlideLens);
            TopMost = true;
            BringToFront();
            Activate();
            SetForegroundWindow(Handle);
            input.Focus();
            input.SelectionStart = input.TextLength; // caret at end: keeps the palette free of system-blue selection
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
            if (Visible && !hiding && !toHermes) { HidePalette(); return; }
            AttachShot(null); // the plain shortcut always means a plain question
            settingsOpen = false;
            ShowPalette();
        }

        void AskHermes()
        {
            if (Visible && !hiding && toHermes) { HidePalette(); return; }
            AttachShot(null);
            ResetSnippetAfterAsk(); // the snippet strip is hidden for Hermes, so no template may stay attached
            settingsOpen = false;
            toHermes = true;
            SetCue();
            ShowPalette();
            header.Invalidate();
        }

        /* ----------------------------- tray ----------------------------- */

        void BuildTray()
        {
            tray = new NotifyIcon();
            try { tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { tray.Icon = SystemIcons.Application; }
            tray.Text = "Vizor";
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

        void AddSwitch(string text, bool on, Action flip)
        {
            ToolStripMenuItem i = new ToolStripMenuItem(Lang.T(text)) { Checked = on };
            i.Click += delegate { flip(); RebuildTrayMenu(); };
            trayMenu.Items.Add(i);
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
            ToolStripMenuItem title = new ToolStripMenuItem("Vizor");
            title.Enabled = false;
            trayMenu.Items.Add(title);
            ToolStripMenuItem open = new ToolStripMenuItem(Lang.T("Ask   ") + PrettyShortcut(cfg.shortcut));
            open.Click += delegate { AttachShot(null); ShowPalette(); };
            trayMenu.Items.Add(open);
            ToolStripMenuItem monitor = new ToolStripMenuItem(Lang.T("Ask about screen   ") + PrettyShortcut(cfg.screenShortcut));
            monitor.Click += delegate { AskAboutScreen(); };
            trayMenu.Items.Add(monitor);
            ToolStripMenuItem once = new ToolStripMenuItem(Lang.T("Ask Hermes once   ") + PrettyShortcut(cfg.hermesShortcut));
            once.Click += delegate { AskHermes(); };
            trayMenu.Items.Add(once);
            ToolStripMenuItem settings = new ToolStripMenuItem(Lang.T("Settings…"));
            settings.Click += delegate { ShowPalette(); OpenSettings(); };
            trayMenu.Items.Add(settings);
            trayMenu.Items.Add(new ToolStripSeparator());
            if (desk != null)
            {
                ToolStripMenuItem relax = new ToolStripMenuItem("Lounge");
                relax.Click += delegate { desk.Relax(); };
                trayMenu.Items.Add(relax);
                AddSwitch("Show widget", desk.Shown, desk.Toggle);
                AddSwitch("Hide widget from screen sharing", Deck.PixelForm.Hidden, desk.Veil);
                AddSwitch("Widget sounds", Deck.Px.Sound, desk.Mute);
                AddSwitch("Inky on the widget", desk.Pet_, desk.PetSwitch);
                AddSwitch("Inky brings news", desk.News, desk.NewsSwitch);
                AddSwitch("Hold cards during calls", desk.QuietCalls, desk.HushCalls);
                trayMenu.Items.Add(new ToolStripSeparator());
            }

            ToolStripMenuItem modelMenu = new ToolStripMenuItem(Lang.T("Answer model"));
            if (models.Count == 0)
            {
                ToolStripMenuItem none = new ToolStripMenuItem(Lang.T("No models yet")); none.Enabled = false; modelMenu.DropDownItems.Add(none);
            }
            else
            {
                foreach (ModelInfo m in ModelInfo.Shortlist(models, ""))
                {
                    ModelInfo captured = m;
                    ToolStripMenuItem mi = new ToolStripMenuItem(m.Title().Replace("&", "&&"));
                    mi.Checked = m.id == cfg.model;
                    mi.Click += delegate
                    {
                        cfg.model = captured.id;
                        RefreshDestination();
                        ConfigStore.SaveConfig(cfg);
                        RebuildTrayMenu();
                        PopulateSettings();
                    };
                    modelMenu.DropDownItems.Add(mi);
                }
            }
            trayMenu.Items.Add(modelMenu);

            ToolStripMenuItem jevItem = new ToolStripMenuItem(Lang.T("Zoom in on screen details (Jev)"));
            jevItem.Checked = cfg.jevFocus;
            jevItem.Click += delegate(object s, EventArgs e)
            {
                cfg.jevFocus = !cfg.jevFocus;
                ConfigStore.SaveConfig(cfg);
                RebuildTrayMenu();
                PopulateSettings();
            };
            trayMenu.Items.Add(jevItem);

            ToolStripMenuItem loginItem = new ToolStripMenuItem(Lang.T("Start at login"));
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
            ToolStripMenuItem quit = new ToolStripMenuItem(Lang.T("Quit"));
            quit.Click += delegate { ExitApp(); };
            trayMenu.Items.Add(quit);
            tray.Text = "Vizor  " + PrettyShortcut(cfg.shortcut) + Lang.T("  screen ") + PrettyShortcut(cfg.screenShortcut);
            tray.ContextMenuStrip = trayMenu;
        }

        void BuildDesk()
        {
            desk = new Deck.Desk(cfg.theme, !Motion.Reduced);
            desk.Ask = delegate { if ((DateTime.Now - lastHiddenAt).TotalMilliseconds > 260) TogglePalette(); };
            desk.Settings = delegate { if (Visible && settingsOpen) return; ShowPalette(); OpenSettings(); };
            desk.NextTheme = delegate
            {
                cfg.theme = Deck.He.Next();
                ConfigStore.SaveConfig(cfg);
                ApplyLook();
                RebuildTrayMenu();
                PopulateSettings();
            };
            desk.NewMenu = delegate { return new ContextMenuStrip { Renderer = new MonoMenuRenderer(), Font = Theme.Font(9f, FontStyle.Regular), ForeColor = Theme.TextBody, BackColor = Theme.BgSoft }; };
            IntPtr ready = Handle; // the signal comes in on another thread and needs a window to hop to
            reveal = RevealSignal();
            ThreadPool.RegisterWaitForSingleObject(reveal, delegate { try { BeginInvoke((MethodInvoker)delegate { Log("reveal"); desk.Reveal(); }); } catch { } }, null, -1, false);
            AnswerWindow.Widget = delegate { return desk.Bounds; };
            RebuildTrayMenu();
        }

        /* An entry from one of the old names would launch a second app fighting for the same shortcuts. */
        void MigrateAutoStart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", true))
                {
                    if (key == null) return;
                    // Moving the folder leaves the entry pointing at an exe that is gone.
                    string entry = key.GetValue("Vizor") as string;
                    bool moved = entry != null && !File.Exists(entry.Replace("\"", "").Replace(" --hidden", ""));
                    if (!moved && key.GetValue("Inky") == null && key.GetValue("JevPalette") == null && key.GetValue("HermesPixel") == null) return;
                    key.DeleteValue("HermesPixel", false); // the widget lives in here now
                    key.DeleteValue("Inky", false);
                    key.DeleteValue("JevPalette", false);
                }
                SetAutoStart(cfg.startAtLogin);
            }
            catch { }
        }

        static void SetAutoStart(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", true))
                {
                    if (key == null) return;
                    if (enabled) key.SetValue("Vizor", "\"" + Application.ExecutablePath + "\" --hidden");
                    else key.DeleteValue("Vizor", false);
                }
            }
            catch { }
        }

        void ExitApp()
        {
            exiting = true;
            if (desk != null) desk.Close();
            Hide();
            Close();
            Application.ExitThread();
        }

        /* ----------------------------- input / home ----------------------------- */

        void InputTextChanged(object sender, EventArgs e)
        {
            btnClear.Visible = input.TextLength > 0;
            LayoutHeader();
            if (!fillingSnippet && activeSnippetId.Length > 0) DetachSnippetOnEdit();
            if (input.TextLength == 0 && !settingsOpen)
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
            RenderHome();
            LayoutActive();
            input.Focus();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (settingsOpen) { CloseSettings(); return; }
                if (snippetEditing) { CancelSnippetEditor(); return; }
                if (answer.Active) CloseInk();
                HidePalette();
                return;
            }
            base.OnKeyDown(e);
        }

        void RenderHome()
        {
            foreach (HistoryItem item in historyItems) { panelHome.Controls.Remove(item); item.Dispose(); }
            historyItems.Clear();
            focusItem = null;
            Motion.RemoveLoop(GlideHome);
            int count = Math.Min(6, history.Count);
            for (int i = 0; i < count; i++)
            {
                HistoryEntry h = history[i];
                HistoryItem item = new HistoryItem();
                item.Title = h.query ?? "";
                string m = h.routeMode == "screen" ? Lang.T("Screen  ") + h.model : (h.model == "local" ? Lang.T("Local") : (h.model ?? ""));
                item.Meta = m + (h.ms > 0 ? "  " + Seconds(h.ms) : "") + "  " + RelativeTime(h.ts);
                item.Preview = Markdown.Plain((h.answer ?? "").Length > 400 ? h.answer.Substring(0, 400) : h.answer, false).Replace('\n', ' ');
                item.H = HistoryItem.Base + (i == 0 ? HistoryItem.Spare : 0);
                item.Att = i == 0 ? 1 : 0;
                if (i == 0) focusItem = item;
                HistoryItem self = item;
                item.MouseEnter += delegate { FocusItem(self); };
                item.Click += delegate { ShowSaved(h); };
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
            header.Invalidate(); // the destination bar goes away, so the header names the place again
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
            RefreshDestination();
            LayoutActive();
            input.Focus();
        }

        void UpdatePanelVisibility()
        {
            if (panelHome == null || panelSettings == null) return;
            panelSettings.Visible = settingsOpen;
            panelHome.Visible = !settingsOpen;
        }

        void PopulateSettings()
        {
            if (txtShortcut == null) return;
            txtShortcut.Text = cfg.shortcut;
            txtScreenShortcut.Text = cfg.screenShortcut;
            txtHermesShortcut.Text = cfg.hermesShortcut;
            draft = cfg.Clone();
            pickProvider.SetChoices(cfg.provider, ProviderChoices());
            PopulateProvider();
            pickLang.SetChoices(cfg.language, "en", "English", "id", "Bahasa Indonesia");
            pickLeave.SetChoices(cfg.answerSeconds.ToString(), "-1", Lang.T("Automatic, by answer length"), "10", Lang.T("10 seconds"), "20", Lang.T("20 seconds"), "40", Lang.T("40 seconds"), "60", Lang.T("1 minute"), "120", Lang.T("2 minutes"), "0", Lang.T("Never, keep until closed"));
            pickSide.SetChoices(cfg.answerSide, "right", Lang.T("Bottom right"), "left", Lang.T("Bottom left"));
            pickSize.SetChoices(cfg.textSize, "small", Lang.T("Small"), "normal", "Normal", "large", Lang.T("Large"));
            List<string> looks = new List<string>();
            foreach (Skin k in Theme.Skins) { looks.Add(k.Key); looks.Add(k.Name); }
            pickTheme.SetChoices(cfg.theme, looks.ToArray());
            pickMotion.SetChoices(cfg.motion, "normal", "Normal", "fast", Lang.T("Fast"), "off", Lang.T("Off"));
            togPoint.Checked = cfg.pointing;
            togJev.Checked = cfg.jevFocus;
            togLogin.Checked = cfg.startAtLogin;
            txtShortcut.Text = cfg.shortcut;
            if (shortcutError.Length > 0) statusLbl.Text = shortcutError;
            else if (screenShortcutError.Length > 0) statusLbl.Text = screenShortcutError;
            else if (hermesShortcutError.Length > 0) statusLbl.Text = hermesShortcutError;
            RebuildStatusColor();
        }

        static string[] ProviderChoices()
        {
            List<string> list = new List<string>();
            foreach (Provider p in Providers.All) { list.Add(p.Id); list.Add(p.Id == Providers.Custom ? Lang.T(p.Name) : p.Name); }
            return list.ToArray();
        }

        /* Everything that differs per provider, filled from the draft. */
        void PopulateProvider()
        {
            Provider p = draft.Info();
            draftModels = draft.provider == cfg.provider ? models : ConfigStore.LoadModelCache(draft.provider);
            cmbModel.SetItems(draftModels, false, draft.model);
            cmbScreenModel.SetItems(draftModels, true, draft.screenModel);
            txtApiKey.Text = "";
            txtBaseUrl.Text = draft.baseUrl;
            lblBaseUrl.Visible = fieldHosts[txtBaseUrl].Visible = draft.provider == Providers.Custom;
            lblNote.Text = Lang.T(p.Note);
            usage.Visible = false; lblNote.Visible = true;
            lblNote.Cursor = p.KeyUrl.Length > 0 ? Cursors.Hand : Cursors.Default;
            statusLbl.Text = "";
            ShowKeySource();
            if (Demo) return;
            if (draft.provider == Providers.Go) ShowGoUsage();
            if (draft.provider != cfg.provider && (draft.provider == Providers.OpenRouter || ConfigStore.HasKey(draft))) { Task quiet = ListDraftModels(false); }
        }

        /* Reads the fields back into the draft. */
        void CollectProvider()
        {
            draft.model = cmbModel.Value;
            draft.screenModel = cmbScreenModel.Value;
            string typedKey = txtApiKey.Text.Trim(), url = txtBaseUrl.Text.Trim().TrimEnd('/');
            if (draft.provider == Providers.Custom && url.Length > 0)
            {
                if (!ConfigStore.SameHost(url, draft.baseUrl)) draft.apiKey = "";
                draft.baseUrl = url;
            }
            if (typedKey.Length > 0) draft.apiKey = typedKey;
        }

        async void ShowGoUsage()
        {
            AppConfig d = draft;
            if (!ConfigStore.HasKey(d)) { lblNote.Text = Lang.T("Sign in with `opencode auth login`, or paste an API key."); return; }
            try
            {
                using (CancellationTokenSource limit = new CancellationTokenSource(10000))
                {
                    int[] u = await ApiClient.GoUsageAsync(d, limit.Token);
                    if (draft == d && d.provider == Providers.Go) ShowUsage(u);
                }
            }
            catch (Exception ex) { Log("usage failed: " + ex.GetType().Name); }
        }

        void ShowUsage(int[] percent)
        {
            usage.Names = new string[] { Lang.T("5 h used"), Lang.T("Week"), Lang.T("Month") };
            usage.Percent = percent;
            usage.Visible = true; lblNote.Visible = false;
            usage.Invalidate();
        }

        /* Tries the settings on screen, saved or not. */
        async Task TestProvider()
        {
            CollectProvider();
            AppConfig d = draft.Clone();
            string text, screen;
            if (d.Info().NeedsKey && !ConfigStore.HasKey(d)) { SetStatus(d.Info().Name + Lang.T(" needs an API key. Add one in Settings.")); return; }
            if (d.model.Length == 0) { SetStatus(Lang.T("No model chosen yet. Type its name in Settings.")); return; }
            btnTest.Enabled = false;
            SetStatus(Lang.T("Testing…"));
            try
            {
                using (CancellationTokenSource limit = new CancellationTokenSource(45000))
                {
                    ChatResult r = await ApiClient.StreamChatAsync(d, d.model, ApiClient.BuildAnswerMessages("Reply with OK.", new List<Turn>()), null, limit.Token);
                    text = r.Text.Trim().Length > 0 ? Lang.T("Answers work, ") + Seconds(r.Ms) : Lang.T("The answer model replied with nothing");
                }
            }
            catch (Exception ex) { btnTest.Enabled = true; SetStatus(Lang.T("Answer model failed: ") + Reason(ex)); return; }
            SetStatus(text + ".  " + Lang.T("Testing…"));
            try
            {
                using (CancellationTokenSource limit = new CancellationTokenSource(45000))
                    screen = await ApiClient.CanSeeAsync(d, limit.Token) ? Lang.T("Screen model reads images") : Lang.T("Screen model did not read the test image");
            }
            catch (Exception ex) { screen = Lang.T("Screen model failed: ") + Reason(ex); }
            btnTest.Enabled = true;
            SetStatus(text + ".  " + screen + ".");
        }

        static string Reason(Exception ex)
        {
            if (ex is OperationCanceledException || ex is TimeoutException) return Lang.T("no reply in time");
            return ex is System.Net.Http.HttpRequestException ? Lang.T("could not reach the server") : ex.Message.Replace("\n", " ");
        }

        void SetStatus(string text) { statusLbl.Text = text; statusLbl.ForeColor = Theme.TextCol; }

        void ShowKeySource()
        {
            string key, source;
            ConfigStore.ResolveApiKey(draft, out key, out source);
            string src = source == "config" ? Lang.T("saved here") : source == "opencode-auth" ? Lang.T("from OpenCode login") : source == "env" ? Lang.T("from OPENCODE_API_KEY") : Lang.T("not set");
            lblApi.Text = "API key (" + src + ")";
            btnClearKey.Visible = !string.IsNullOrEmpty(draft.apiKey);
        }

        void RebuildStatusColor()
        {
            if (statusLbl.Text.Length > 0) statusLbl.ForeColor = Theme.TextCol;
            else statusLbl.ForeColor = Theme.Dim;
        }

        /* Re-labels controls that already exist after the language changes. */
        void ApplyTexts()
        {
            if (statusLbl == null) return; // still being built; controls read Lang themselves
            lblSetTitle.Text = Lang.T("Settings");
            btnCloseSettings.Text = Lang.T("Close");
            lblShortcut.Text = Lang.T("Ask shortcut");
            lblScreenShortcut.Text = Lang.T("Ask about screen shortcut");
            lblHermesShortcut.Text = Lang.T("Ask Hermes once shortcut");
            lblModel.Text = Lang.T("Answer model");
            lblScreenModel.Text = Lang.T("Screen model (must read images)");
            lblLeave.Text = Lang.T("Answers fade after");
            lblSide.Text = Lang.T("Answer position");
            lblSize.Text = Lang.T("Answer text size");
            lblMotion.Text = Lang.T("Animation");
            lblTheme.Text = Lang.T("Theme");
            lblLang.Text = Lang.T("Language");
            lblBaseUrl.Text = Lang.T("API address (OpenAI-compatible)");
            btnSave.Text = Lang.T("Save");
            btnTest.Text = Lang.T("Test");
            lblProvider.Text = Lang.T("Provider");
            btnRefreshModels.Text = Lang.T("Reload models");
            btnClearKey.Text = Lang.T("Remove saved key");
            homeEmpty.Text = Lang.T("Nothing here yet. Answers are written in the corner of your screen.");
            togPoint.Caption = Lang.T("Mark it on screen when I ask where");
            togJev.Caption = Lang.T("Zoom in on the part you ask about (Jev)");
            togLogin.Caption = Lang.T("Start at login");
            togPoint.Invalidate(); togJev.Invalidate(); togLogin.Invalidate();
            input.AccessibleName = Lang.T("Question");
            thumb.AccessibleName = Lang.T("Attached screenshot");
            SetCue();
            SnippetApplyTexts();
        }

        /* Controls copied their colours when they were built: swap each for its counterpart. */
        static void Repaint(Control c, Skin old)
        {
            Skin t = Theme.T;
            Color[] was = { old.Canvas, old.Surface, old.Focus, old.Border, old.Strong, old.Fg3, old.Fg2, old.Fg, Theme.Mix(old.Fg2, old.Fg, 0.6) };
            Color[] now = { t.Canvas, t.Surface, t.Focus, t.Border, t.Strong, t.Fg3, t.Fg2, t.Fg, Theme.TextBody };
            int back = Array.IndexOf(was, c.BackColor), fore = Array.IndexOf(was, c.ForeColor);
            if (back >= 0) c.BackColor = now[back];
            if (fore >= 0) c.ForeColor = now[fore];
            foreach (Control k in c.Controls) Repaint(k, old);
        }

        void ApplyLook()
        {
            Lang.Indonesian = cfg.language == "id";
            ApplyTexts();
            Skin before = Theme.T;
            if (Theme.Use(cfg.theme) && statusLbl != null) { Repaint(this, before); UpdateRegion(); Invalidate(true); }
            Motion.Off = cfg.motion == "off";
            Motion.Pace = cfg.motion == "fast" ? 1.8 : 1;
            if (desk != null) desk.Look(cfg.theme, !Motion.Reduced);
            AnswerWindow.OnLeft = cfg.answerSide == "left";
            AnswerLayout.Scale = cfg.textSize == "small" ? 0.9f : cfg.textSize == "large" ? 1.2f : 1f;
        }

        void SaveSettings()
        {
            int leave;
            string newShortcut = txtShortcut.Text.Trim();
            if (newShortcut.Length == 0) newShortcut = cfg.shortcut;
            string newScreenShortcut = txtScreenShortcut.Text.Trim();
            if (newScreenShortcut.Length == 0) newScreenShortcut = cfg.screenShortcut;
            string newHermesShortcut = txtHermesShortcut.Text.Trim();
            if (newHermesShortcut.Length == 0) newHermesShortcut = cfg.hermesShortcut;
            if (newShortcut != cfg.shortcut || newScreenShortcut != cfg.screenShortcut || newHermesShortcut != cfg.hermesShortcut)
            {
                string prevShortcut = cfg.shortcut;
                string prevScreen = cfg.screenShortcut, prevHermes = cfg.hermesShortcut;
                cfg.shortcut = newShortcut;
                cfg.screenShortcut = newScreenShortcut;
                cfg.hermesShortcut = newHermesShortcut;
                if (!RegisterHotkeysFromConfig())
                {
                    string failure = shortcutError.Length > 0 ? shortcutError : screenShortcutError.Length > 0 ? screenShortcutError : hermesShortcutError;
                    cfg.shortcut = prevShortcut;
                    cfg.screenShortcut = prevScreen;
                    cfg.hermesShortcut = prevHermes;
                    RegisterHotkeysFromConfig();
                    statusLbl.Text = failure;
                    statusLbl.ForeColor = Theme.TextCol;
                    txtShortcut.Text = prevShortcut;
                    txtScreenShortcut.Text = prevScreen;
                    txtHermesShortcut.Text = prevHermes;
                    return;
                }
            }
            CollectProvider();
            if (cfg.provider != draft.provider) recent.Clear(); // earlier questions stay with the provider they were sent to
            cfg.TakeProvider(draft);
            models = draftModels;
            int.TryParse(pickLeave.SelectedId, out leave);
            cfg.answerSeconds = leave;
            cfg.language = pickLang.SelectedId;
            cfg.answerSide = pickSide.SelectedId;
            cfg.textSize = pickSize.SelectedId;
            cfg.motion = pickMotion.SelectedId;
            cfg.theme = pickTheme.SelectedId;
            ApplyLook();
            cfg.pointing = togPoint.Checked;
            cfg.jevFocus = togJev.Checked;
            bool loginChanged = cfg.startAtLogin != togLogin.Checked;
            cfg.startAtLogin = togLogin.Checked;
            ConfigStore.SaveConfig(cfg);
            if (loginChanged) SetAutoStart(cfg.startAtLogin);
            ConfigStore.ResolveApiKey(cfg, out apiKey, out apiKeySource);
            RefreshDestination(); // provider/model may have moved: the header and the bar must both follow
            LayoutHeader();
            RebuildTrayMenu();
            PopulateSettings();
            statusLbl.Text = Lang.T("Saved");
            statusLbl.ForeColor = Theme.TextCol;
            LayoutActive();
        }

        void ClearStoredKey()
        {
            draft.apiKey = "";
            if (cfg.provider == draft.provider) cfg.apiKey = "";
            else if (cfg.others.ContainsKey(draft.provider)) cfg.others[draft.provider].apiKey = "";
            ConfigStore.SaveConfig(cfg);
            ConfigStore.ResolveApiKey(cfg, out apiKey, out apiKeySource);
            RefreshDestination();
            txtApiKey.Text = "";
            ShowKeySource();
            statusLbl.Text = Lang.T("Saved API key removed");
            statusLbl.ForeColor = Theme.TextCol;
            LayoutActive();
        }

        async Task RefreshModels()
        {
            CollectProvider();
            await ListDraftModels(true);
        }

        async Task ListDraftModels(bool report)
        {
            AppConfig d = draft;
            string from = d.provider;
            if (report) { statusLbl.Text = Lang.T("Loading models…"); statusLbl.ForeColor = Theme.Dim; }
            try
            {
                List<ModelInfo> list = await ApiClient.ListModelsAsync(d.Clone(), CancellationToken.None);
                if (list.Count > 0) ConfigStore.SaveModelCache(from, list);
                if (draft != d || d.provider != from) return; // moved on to another provider meanwhile
                if (list.Count > 0)
                {
                    draftModels = list;
                    if (cfg.provider == from) { models = list; RebuildTrayMenu(); }
                    cmbModel.SetItems(list, false, cmbModel.Value);
                    cmbScreenModel.SetItems(list, true, cmbScreenModel.Value);
                    if (!report) return;
                    statusLbl.Text = list.Count + Lang.T(" models loaded");
                    statusLbl.ForeColor = Theme.TextCol;
                }
                else if (report)
                {
                    statusLbl.Text = Lang.T("Could not load models");
                    statusLbl.ForeColor = Theme.TextCol;
                }
            }
            catch (Exception ex)
            {
                if (!report) { Log("model list failed: " + ex.GetType().Name); return; }
                statusLbl.Text = Reason(ex);
                statusLbl.ForeColor = Theme.TextCol;
            }
            LayoutActive();
        }

        void RefreshModelsQuiet()
        {
            string from = cfg.provider;
            ApiClient.ListModelsAsync(cfg, CancellationToken.None).ContinueWith(delegate(Task<List<ModelInfo>> t)
            {
                if (t.IsCompleted && !t.IsFaulted && !t.IsCanceled && t.Result.Count > 0)
                {
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (IsDisposed) return;
                            ConfigStore.SaveModelCache(from, t.Result);
                            if (cfg.provider != from) return;
                            models = t.Result;
                            RebuildTrayMenu();
                            RefreshDestination(); // image support / pricing in the bar can change once the catalog loads
                            LayoutActive();
                        });
                    }
                    catch { }
                }
            });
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
            if (diff.TotalSeconds < 60) return Lang.T("just now");
            if (diff.TotalMinutes < 60) return ((int)diff.TotalMinutes) + Lang.T(" min ago");
            if (diff.TotalHours < 24) return ((int)diff.TotalHours) + Lang.T(" h ago");
            return t.ToString("d MMM", new System.Globalization.CultureInfo(Lang.Indonesian ? "id-ID" : "en-GB"));
        }

        void SaveHistoryEntry(string query, string routeMode, string model, string answerStr, long ms)
        {
            if (Demo) return;
            HistoryEntry h = new HistoryEntry();
            h.id = Guid.NewGuid().ToString();
            h.ts = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            h.query = query;
            h.mode = model == "local" ? "direct" : "model";
            h.routeMode = routeMode;
            h.label = model;
            h.model = model;
            h.answer = answerStr;
            h.ms = ms;
            history.Insert(0, h);
            if (history.Count > cfg.maxHistory) history.RemoveRange(cfg.maxHistory, history.Count - cfg.maxHistory);
            ConfigStore.SaveHistory(history, cfg.maxHistory);
        }

    }
}
