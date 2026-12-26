using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Vizor
{
    /* From question to written answer. The palette only takes the question; everything
       after submit happens in the answer window in the corner. */
    public partial class PaletteForm
    {
        class Ask
        {
            public string Query;
            public AppConfig Cfg;            // where this one question goes
            public ScreenShot Shot;          // null for a plain question
            public Rectangle Area;
            public StringBuilder Text = new StringBuilder();
            public string Status = "", Meta = "", Error;
            public bool Landed, Done;
            public bool Hermes;              // one question to Hermes; nothing of it is kept
            public bool Promoted;            // V027: the user explicitly started a saved session from this answer
            public string PromotedSid = "";  // the saved session's id, when Hermes returned one
            public readonly string PromoteId = Guid.NewGuid().ToString("N"); // kept when the dialog is reopened, so a start whose reply was lost is found again
            public CancellationTokenSource Cts = new CancellationTokenSource();
        }

        Ask current;
        ScreenShot shot;                     // attached to the next question
        readonly AnswerWindow answer = new AnswerWindow();
        readonly PointWindow pointer = new PointWindow();

        /* ------------------------- destination ------------------------ */

        DoubleBufferedPanel destBar;
        DestinationInfo destination;

        /* Recomputed when the palette opens or the choice changes, never per keystroke: finding a key reads files. */
        void RefreshDestination()
        {
            bool hasAuth = !cfg.Info().NeedsKey || ConfigStore.HasKey(cfg);
            destination = Providers.DescribeDestination(cfg, shot != null, models, hasAuth);
            if (destBar != null) destBar.Invalidate();
            if (header != null) header.Invalidate();
        }

        // A question for Hermes has its own destination, already named in the strip.
        bool DestinationShown { get { return !settingsOpen && !toHermes && destination != null; } }

        bool DestinationNeedsLine { get { return destination.HasDataWarning || !destination.CanSend; } }

        int DestinationHeight()
        {
            if (!DestinationShown) return 0;
            return Theme.P(DestinationNeedsLine ? 42 : 24);
        }

        /* "Custom" alone says nothing about where a question goes, so its host is written out. */
        string DestinationName()
        {
            Uri to;
            string name = Lang.T(cfg.Info().Name);
            return cfg.provider == Providers.Custom && Uri.TryCreate(ApiClient.NormalizeBase(cfg.baseUrl), UriKind.Absolute, out to) && to.Authority.Length > 0 ? name + " (" + to.Authority + ")" : name;
        }

        void DestinationPaint(object sender, PaintEventArgs e)
        {
            if (!DestinationShown) return;
            Graphics g = e.Graphics;
            Skin s = Theme.T;
            DestinationInfo d = destination;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            int w = destBar.Width, pad = Theme.P(16);
            Theme.Fill(g, s.Surface, 0, 0, w, destBar.Height);
            Theme.Fill(g, s.Border, 0, destBar.Height - Theme.Px, w, Theme.Px);

            string vision = d.VisionSupport == "supported" ? Lang.T("reads images") : d.VisionSupport == "unsupported" ? Lang.T("no images") : Lang.T("image support unknown");
            string price = d.Pricing == "Unknown" ? Lang.T("price unknown") : Lang.T(d.Pricing);
            string right = vision + "  \u00b7  " + price;
            float rightW = AnswerLayout.Measure(right, Theme.Label);
            float y = (Theme.P(24) - Theme.Label.GetHeight(g)) / 2f;
            using (StringFormat one = new StringFormat(AnswerLayout.Format))
            using (SolidBrush main = new SolidBrush(s.Fg))
            using (SolidBrush side = new SolidBrush(s.Fg2))
            using (SolidBrush warn = new SolidBrush(s.Tension))
            {
                one.FormatFlags |= StringFormatFlags.NoWrap;
                one.Trimming = StringTrimming.EllipsisCharacter;
                string left = Lang.T("To") + "  " + DestinationName() + " / " + (d.Model.Length > 0 ? d.Model : Lang.T("no model"));
                g.DrawString(left, Theme.Label, main, new RectangleF(pad, y, Math.Max(0, w - 3 * pad - rightW), Theme.Label.GetHeight(g) + 2), one);
                g.DrawString(right, Theme.Label, side, w - pad - rightW, y, AnswerLayout.Format);
                if (!DestinationNeedsLine) return;
                // Blocked beats the data note: it is the thing to fix before anything can leave.
                string line = d.CanSend ? Lang.T(d.DataPolicy) : Lang.T("Cannot send") + ": " + Lang.T(d.BlockReason);
                string fix = DestinationFixLabel;
                float fixW = fix.Length > 0 ? AnswerLayout.Measure(fix, Theme.Label) + Theme.P(12) : 0;
                destFix = fix.Length > 0 ? new Rectangle(w - pad - (int)Math.Ceiling(fixW), Theme.P(22), (int)Math.Ceiling(fixW), Theme.P(18)) : Rectangle.Empty;
                Theme.Fill(g, s.Tension, pad, Theme.P(27), Theme.P(3), Theme.P(10));
                g.DrawString(line, Theme.Label, warn, new RectangleF(pad + Theme.P(9), Theme.P(24), Math.Max(0, w - 2 * pad - Theme.P(9) - fixW), Theme.Label.GetHeight(g) + 2), one);
                if (fix.Length > 0)
                {
                    Theme.Outline(g, s.Strong, destFix, Theme.Px);
                    g.DrawString(fix, Theme.Label, main, destFix.X + Theme.P(6), Theme.P(24), AnswerLayout.Format);
                }
            }
        }

        Rectangle destFix;

        string DestinationFixLabel
        {
            get
            {
                if (destination == null || destination.CanSend) return "";
                return shot != null && destination.VisionSupport == "unsupported" ? Lang.T("Remove screen") : Lang.T("Open settings");
            }
        }

        void DestinationClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !DestinationShown || !destFix.Contains(e.Location) || DestinationFixLabel.Length == 0) return;
            if (shot != null && destination.VisionSupport == "unsupported")
            {
                AttachShot(null); RenderHome(); LayoutHeader(); LayoutActive(); input.Focus();
            }
            else OpenSettings();
        }

        /* A screenshot must never go to a model known not to read it. */
        bool ImageBlocked()
        {
            if (shot == null || toHermes) return false;
            RefreshDestination();
            return destination.VisionSupport == "unsupported";
        }

        /* Earlier turns go along with the next question, but only to the server that already has them. */
        string recentAt = "", shotAt = "";
        static List<Turn> TurnsFor(AppConfig to, List<Turn> turns, ref string at)
        {
            string here = to.provider + " " + ApiClient.NormalizeBase(to.baseUrl);
            if (at != here) { turns.Clear(); at = here; }
            return turns;
        }

        /* --------------------------- asking --------------------------- */

        void SubmitQuery(string raw)
        {
            string query = (raw ?? "").Trim();
            if (query.Length == 0) return;
            if (SnippetBlocksSend()) { SnippetBlockedFeedback(); return; } // unfilled placeholders never leave
            if (ImageBlocked()) { LayoutActive(); return; } // the question stays in the box; the bar says why
            bool once = toHermes;
            toHermes = false;
            StartAsk(query, shot, cfg, once);
        }

        void StartAsk(string query, ScreenShot withShot) { StartAsk(query, withShot, cfg); }

        void StartAsk(string query, ScreenShot withShot, AppConfig with) { StartAsk(query, withShot, with, false); }

        void StartAsk(string query, ScreenShot withShot, AppConfig with, bool hermes)
        {
            CancelAsk();
            onceShown = null;
            Ask a = new Ask { Query = query, Hermes = hermes, Cfg = with.Clone(), Shot = withShot, Area = Screen.FromPoint(Visible ? new Point(Left + Width / 2, Top + 8) : Cursor.Position).WorkingArea };
            a.Status = withShot != null ? Lang.T("Looking at your screen") : Lang.T("Thinking");
            current = a;
            Rectangle from = Bounds;
            ResetSnippetAfterAsk();
            fillingSnippet = true;
            try { input.Text = ""; } finally { fillingSnippet = false; }
            bool fly = Visible;
            if (Visible) HidePalette(true);
            AttachShot(null); // the picture and the Hermes hint belong to this question, not to the next one
            answer.Dismiss(true);
            pointer.Dismiss(true);
            // The request leaves now; the flight only covers time we would be waiting anyway.
            if (hermes) RunHermes(a); else Run(a);
            Action land = delegate { if (current != a) return; a.Landed = true; answer.Begin(a.Area, a.Status); Sync(a); };
            if (fly) PanelFlight.Launch(from, AnswerWindow.Landing(a.Area), land); else land();
        }

        void CancelAsk()
        {
            if (current == null) return;
            Ask a = current;
            current = null;
            try { a.Cts.Cancel(); } catch { }
        }

        /* Neither Recent nor the follow-up turns get this one: it exists only in the answer window. */
        async void RunHermes(Ask a)
        {
            CancellationToken ct = a.Cts.Token;
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (desk == null) throw new InvalidOperationException("Hermes is not connected.");
                string text = await desk.Once(a.Query, delegate(Deck.Reply r)
                {
                    if (current != a) return;
                    a.Text.Clear().Append(r.Text.TrimStart());
                    if (a.Text.Length == 0 && r.Doing.Length > 0) { a.Status = Lang.T(r.Doing); if (a.Landed) answer.SetStatus(a.Status); }
                    Sync(a);
                }, ct);
                if (current != a) return;
                a.Text.Clear().Append(text);
                a.Done = true;
                a.Meta = "Hermes  " + Seconds(w.ElapsedMilliseconds);
                Sync(a);
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return;
                Log("hermes once failed: " + ex.GetType().Name);
                Fail(a, ex is InvalidOperationException || ex is TimeoutException ? Lang.T(ex.Message) : Lang.T("Could not reach Hermes. Try again."));
            }
        }

        async void Run(Ask a)
        {
            CancellationToken ct = a.Cts.Token;
            try
            {
                QuickResult local = a.Shot == null ? QuickAnswers.AnswerInstant(a.Query, DateTime.UtcNow) : null;
                if (local != null)
                {
                    a.Text.Append(local.Text);
                    Complete(a, Lang.T("local"), 0, "local");
                    return;
                }
                // Questions about the past are looked up here. The answer joins neither the history nor the
                // follow-up turns, because those are sent to the model with the next question.
                Func<string> past = a.Shot == null && desk != null ? desk.Remember(a.Query) : null;
                if (past != null)
                {
                    a.Status = Lang.T("Searching your notes"); if (a.Landed) answer.SetStatus(a.Status);
                    string found = await Task.Run(past); if (ct.IsCancellationRequested) return;
                    a.Text.Append(found); a.Done = true; a.Meta = Lang.T("from your own notes, nothing was sent"); Sync(a); return;
                }
                AppConfig cfg = a.Cfg;
                if (cfg.Info().NeedsKey && !ConfigStore.HasKey(cfg))
                {
                    Fail(a, cfg.provider != Providers.Go ? cfg.Info().Name + Lang.T(" needs an API key. Add one in Settings.") : Lang.T("No OpenCode API key found. Add one in Settings, or sign in with `opencode auth login`."));
                    return;
                }
                if (cfg.model.Length == 0) { Fail(a, Lang.T("No model chosen yet. Type its name in Settings.")); return; }
                string model = cfg.model;
                List<Dictionary<string, object>> msgs;
                if (a.Shot != null)
                {
                    model = string.IsNullOrEmpty(cfg.screenModel) ? cfg.model : cfg.screenModel;
                    if (cfg.pointing && ScreenPoint.Tested(model)) PointAt(a, model);
                    string detail = await FocusCrop(a, ct);
                    msgs = ApiClient.BuildImageAnswerMessages(a.Query, a.Shot.Base64, detail, TurnsFor(cfg, a.Shot.Turns, ref shotAt));
                }
                else msgs = ApiClient.BuildAnswerMessages(a.Query, TurnsFor(cfg, recent, ref recentAt));

                ChatResult res = await ApiClient.StreamChatAsync(cfg, model, msgs, delegate(string piece)
                {
                    if (current != a) return;
                    a.Text.Append(piece);
                    Sync(a);
                }, ct, a.Shot != null ? "low" : null);
                if (ct.IsCancellationRequested) return;
                if (a.Text.ToString().Trim().Length == 0) { Fail(a, Lang.T("The model sent no answer. Try again, or pick another model in Settings.")); return; }
                Complete(a, res.Model + "  " + Seconds(res.Ms), res.Ms, res.Model);
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return;
                Log("ask failed: " + ex.GetType().Name);
                ApiException api = ex as ApiException;
                if (api != null && api.OutOfQuota) Fail(a, a.Cfg.Info().Name + Lang.T(" says the limit is reached. Wait a while, or use another provider.") + "\n\n" + ex.Message);
                else if (ex is HttpRequestException) Fail(a, Lang.T("Could not reach the model server. Check your connection or the API address, then try again."));
                else if (ex is TimeoutException && a.Text.Length > 0) Fail(a, Lang.T("The model stopped partway through. Try again, or pick another model in Settings."));
                else if (ex is TimeoutException || ex is OperationCanceledException) Fail(a, Lang.T("The model took too long to respond. Try again, or pick another model in Settings."));
                else Fail(a, ex.Message);
            }
        }

        /* Jev points at the part of the screen the question is about, so small text there can be
           sent at full resolution. Purely an extra: any failure falls back to the whole screen. */
        async Task<string> FocusCrop(Ask a, CancellationToken ct)
        {
            AppConfig cfg = a.Cfg;
            if (!cfg.jevFocus || !a.Shot.Downscaled || !ConfigStore.IsOpenCode(cfg.baseUrl)) return null;
            try
            {
                using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    limit.CancelAfter(4000);
                    ScreenFocus f = await ApiClient.LocateAsync(cfg, a.Shot.Base64, a.Query, limit.Token);
                    Rectangle r = ScreenShot.CropFor(f, a.Shot.Size);
                    Log("jev focus visible=" + f.Visible.ToString("0.00") + " conf=" + f.Confidence.ToString("0.00") + " ms=" + f.Ms + " crop=" + (r.IsEmpty ? "none" : r.Width + "x" + r.Height));
                    if (r.IsEmpty || ct.IsCancellationRequested) return null;
                    a.Status = Lang.T("Reading the details");
                    if (a.Landed && current == a) answer.SetStatus(a.Status);
                    return a.Shot.Crop(r);
                }
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) throw;
                Log("jev focus skipped: " + ex.GetType().Name);
                return null;
            }
        }

        /* Runs beside the answer and never holds it up. Any failure simply means no circle. */
        async void PointAt(Ask a, string model)
        {
            CancellationToken ct = a.Cts.Token;
            try
            {
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                ScreenPoint p;
                using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    limit.CancelAfter(20000);
                    p = await ApiClient.PointAsync(a.Cfg, model, a.Shot.Base64, a.Query, limit.Token);
                }
                Log("point found=" + p.Found + " sure=" + p.Sure + " usable=" + p.Usable + " ms=" + sw.ElapsedMilliseconds);
                if (!p.Usable) return;
                while (!a.Landed && !ct.IsCancellationRequested) await Task.Delay(40);
                if (ct.IsCancellationRequested || current != a || !answer.Active) return;

                Size size = a.Shot.Size;
                Rectangle inShot = Rectangle.Round(new RectangleF(p.Box.X * size.Width, p.Box.Y * size.Height, p.Box.Width * size.Width, p.Box.Height * size.Height));
                Rectangle target = inShot;
                target.Offset(a.Shot.Screen.Location);
                Rectangle clear = Rectangle.Inflate(target, Theme.P(30), Theme.P(30)), avoid = answer.Reach;
                if (avoid.IntersectsWith(clear))
                {
                    avoid = answer.ReachOnOtherSide(a.Area);
                    if (avoid.IntersectsWith(clear)) { Log("point skipped: under the answer"); return; }
                    answer.MoveTo(avoid.X);
                    await Task.Delay(340); // glide, then let the compositor uncover the target
                    if (ct.IsCancellationRequested || current != a || !answer.Active) return;
                }
                if (!Demo && !a.Shot.StillShows(inShot)) { Log("point skipped: screen changed"); return; }
                pointer.Point(target, p.Label, p.Sure, a.Shot.Screen, avoid, delegate { return answer.Active && (Demo || a.Shot.StillShows(inShot)); }, (Action)CloseInk);
            }
            catch (Exception ex) { if (!ct.IsCancellationRequested) Log("point failed: " + ex.GetType().Name); }
        }

        void Complete(Ask a, string meta, long ms, string model)
        {
            string text = a.Text.ToString();
            a.Done = true;
            a.Meta = meta;
            if (a.Shot != null) AddTurn(TurnsFor(a.Cfg, a.Shot.Turns, ref shotAt), a.Query, text);
            AddTurn(TurnsFor(a.Cfg, recent, ref recentAt), a.Shot != null ? a.Query + " [about a screenshot]" : a.Query, text);
            SaveHistoryEntry(a.Query, a.Shot != null ? "screen" : (model == "local" ? "local" : "model"), model, text, ms);
            Sync(a);
        }

        void Fail(Ask a, string message)
        {
            if (current != a) return;
            a.Error = message;
            a.Done = true;
            Sync(a);
        }

        static void AddTurn(List<Turn> turns, string user, string assistant)
        {
            turns.Add(new Turn("user", user));
            turns.Add(new Turn("assistant", assistant.Length > 1200 ? assistant.Substring(0, 1200) : assistant));
            if (turns.Count > 6) turns.RemoveRange(0, turns.Count - 6);
        }

        /* Pushes whatever the request has so far onto the paper, once the drop has landed. */
        void Sync(Ask a)
        {
            if (current != a || !a.Landed) return;
            if (!a.Done)
            {
                answer.SetText(a.Text.ToString());
                if (answer.Active && !stopShown) { stopShown = true; answer.SetActions(Lang.T("Stop"), (Action)StopAsk); }
                return;
            }
            stopShown = false;
            if (a.Error != null && a.Hermes)
            {
                answer.Finish((a.Text.Length > 0 ? a.Text + "\n\n" : "") + Lang.T("**Could not answer**\n") + a.Error, "", true);
                answer.SetActions(Lang.T("Try again"), (Action)delegate { StartAsk(a.Query, null, a.Cfg, true); }, Lang.T("Close"), (Action)CloseInk);
                return;
            }
            if (a.Hermes) { ShowOnce(a, a.Text.ToString(), a.Meta); return; }
            if (a.Error != null)
            {
                // Never switches by itself: the user decides where a question or screen goes.
                AppConfig go = a.Cfg.For(Providers.Go);
                bool goReady = a.Cfg.provider != Providers.Go && ConfigStore.HasKey(go);
                string got = a.Text.Length > 0 ? a.Text + "\n\n" : "";
                answer.Finish(got + Lang.T("**Could not answer**\n") + a.Error, "", true);
                answer.SetActions(Lang.T("Try again"), (Action)delegate { StartAsk(a.Query, a.Shot, a.Cfg); },
                    goReady ? Lang.T("Use OpenCode Go") : Lang.T("Settings"), (Action)delegate { if (goReady) StartAsk(a.Query, a.Shot, go); else { ShowPalette(); OpenSettings(); } },
                    Lang.T("Close"), (Action)CloseInk);
                return;
            }
            ShowDone(a.Text.ToString(), a.Meta, a.Shot);
        }

        bool stopShown;

        // Stays until closed, because there is no other copy. No follow-up: the session is gone.
        // V027: Start session is an explicit, secondary way to keep this answer in a new saved session.
        void ShowOnce(Ask a, string text, string meta)
        {
            onceShown = a;
            answer.Finish(text, meta);
            answer.SetActions(Lang.T("Copy"), (Action)delegate { CopyAnswer(text); },
                Lang.T("Start session"), (Action)delegate { OpenPromote(a, text); },
                Lang.T("Close"), (Action)CloseInk);
            answer.LeaveAfter(0);
        }

        /* ------------------- promote one-shot to session (V027) ------------------- */

        // Set to false by isolated harnesses so opening the dialog does not block on ShowDialog.
        internal bool PromoteModal = true;
        // Harnesses replace this to observe the session start without a gateway.
        internal Func<string, string, string, Action<string>, Task<string>> SessionStarter = null;
        OnceSessionDialog promoteDialog;
        Ask onceShown; // the answer currently offered Start session, so a late confirm never relabels a newer answer

        /* Desk keeps its gateway private; this reuses that connection and the same New task path
           (session.create + prompt.submit) instead of opening a second gateway attachment. */
        Deck.Gateway DeskGateway()
        {
            if (desk == null) return null;
            try
            {
                FieldInfo f = typeof(Deck.Desk).GetField("gw", BindingFlags.Instance | BindingFlags.NonPublic);
                return f == null ? null : f.GetValue(desk) as Deck.Gateway;
            }
            catch { return null; }
        }

        async Task<string> StartSessionForOnce(string text, string folder, string requestId, Action<string> made)
        {
            if (SessionStarter != null) return await SessionStarter(text, folder, requestId, made);
            Deck.Gateway gw = DeskGateway();
            if (gw == null || gw.State != "online") return Lang.T("Hermes is not connected. Start its gateway, then try again.");
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return Lang.T("That folder does not exist.");
            return await gw.Begin(text, folder, requestId, made);
        }

        string DefaultSessionFolder()
        {
            if (!string.IsNullOrEmpty(cfg.sessionFolder) && Directory.Exists(cfg.sessionFolder)) return cfg.sessionFolder;
            try
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(docs) && Directory.Exists(docs)) return docs;
            }
            catch { }
            return ConfigStore.DataDir ?? "";
        }

        OnceSessionDialog BuildPromoteDialog(Ask a, string answerText)
        {
            string seed = OncePromote.Seed(a == null ? "" : a.Query, answerText ?? "");
            OnceSessionDialog d = new OnceSessionDialog(seed, DefaultSessionFolder(), StartSessionForOnce, ConfigStore.PendingOnceCleanupCount(), a == null ? null : a.PromoteId);
            d.Started = delegate(string chosen, string sid)
            {
                if (a != null) { a.Promoted = true; a.PromotedSid = sid ?? ""; }
                if (!string.IsNullOrEmpty(chosen))
                {
                    cfg.sessionFolder = chosen;
                    ConfigStore.SaveConfig(cfg);
                }
                if (onceShown == a) answer.Relabel(1, Lang.T("Session started"));
            };
            return d;
        }

        void OpenPromote(Ask a, string answerText)
        {
            if (a == null || a.Promoted) return;
            if (promoteDialog != null && !promoteDialog.IsDisposed) promoteDialog.Close();
            promoteDialog = BuildPromoteDialog(a, answerText);
            if (PromoteModal) promoteDialog.ShowDialog();
        }

        void ShowDone(string text, string meta, ScreenShot withShot)
        {
            onceShown = null;
            answer.Finish(text, meta);
            answer.SetActions(Lang.T("Copy"), (Action)delegate { CopyAnswer(text); },
                Lang.T("Follow up"), (Action)delegate { AttachShot(withShot); ShowPalette(); },
                Lang.T("Close"), (Action)CloseInk);
            answer.LeaveAfter(cfg.answerSeconds);
        }

        void StopAsk()
        {
            Ask a = current;
            stopShown = false;
            CancelAsk();
            if (a == null || a.Text.Length == 0) { answer.Dismiss(false); return; }
            if (a.Hermes) ShowOnce(a, a.Text.ToString(), Lang.T("stopped")); else ShowDone(a.Text.ToString(), Lang.T("stopped"), a.Shot);
        }

        void CloseInk()
        {
            stopShown = false;
            CancelAsk();
            answer.Dismiss(false);
            pointer.Dismiss(false);
        }

        void CopyAnswer(string text)
        {
            bool ok = true;
            try { Clipboard.SetText(text); } catch { ok = false; }
            string said = ok ? Lang.T("Copied") : Lang.T("Copy failed");
            answer.Relabel(0, said);
            Timer t = new Timer();
            t.Interval = 1300;
            t.Tick += delegate { t.Stop(); t.Dispose(); if (!answer.IsDisposed && answer.LabelAt(0) == said) answer.Relabel(0, Lang.T("Copy")); };
            t.Start();
        }

        void ShowSaved(HistoryEntry h)
        {
            CancelAsk();
            pointer.Dismiss(true);
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            HidePalette(false);
            answer.Begin(wa, "");
            ShowDone(h.answer ?? "", RelativeTime(h.ts), null);
        }

        /* --------------------------- screen --------------------------- */

        void AttachShot(ScreenShot s)
        {
            shot = s;
            toHermes = false;
            header.Invalidate(); // it names where the question goes
            RefreshDestination();
            thumb.Image = s == null ? null : s.Thumb;
            thumb.Visible = s != null;
            hasShot = s != null;
            SetCue();
        }

        /* Captures first, then waits for a question. Nothing is sent until Enter. */
        async void AskAboutScreen()
        {
            bool wasUp = Visible || answer.Visible || pointer.Visible;
            CancelAsk();
            stopShown = false;
            onceShown = null;
            answer.Dismiss(true);
            pointer.Dismiss(true);
            if (Visible) HidePalette(true);
            settingsOpen = false;
            if (wasUp) await Task.Delay(180); // let the compositor drop our own windows first
            try { AttachShot(ScreenShot.Take(Screen.FromPoint(Cursor.Position))); }
            catch (Exception ex)
            {
                Log("capture failed: " + ex.GetType().Name);
                answer.Begin(Screen.FromPoint(Cursor.Position).WorkingArea, "");
                answer.Finish(Lang.T("**Could not capture the screen**\nTry again. Protected apps sometimes block screenshots."), "", true);
                answer.SetActions(Lang.T("Try again"), (Action)AskAboutScreen, Lang.T("Close"), (Action)CloseInk);
                return;
            }
            ShowPalette();
        }

        /* ------------------------- prompt snippets (V026) ------------------------- */

        DoubleBufferedPanel snippetPanel;
        Label lblSnippetTitle;
        SoftButton btnSnippetSave, btnSnippetEdit, btnSnippetRemove, btnSnippetMore, btnSnippetEditorSave, btnSnippetEditorCancel;
        FieldBox snippetNameHost, snippetPatternHost;
        TextBox txtSnippetName, txtSnippetPattern;
        List<SoftButton> snippetChips = new List<SoftButton>();
        List<PromptSnippet> snippets = new List<PromptSnippet>();
        Dictionary<string, Label> snippetFieldLabels = new Dictionary<string, Label>();
        Dictionary<string, TextBox> snippetFieldBoxes = new Dictionary<string, TextBox>();
        Dictionary<string, FieldBox> snippetFieldHosts = new Dictionary<string, FieldBox>();
        Dictionary<string, string> snippetValues = new Dictionary<string, string>();
        ContextMenuStrip snippetMenu;
        string activeSnippetId = "", snippetEditingId = "";
        bool snippetEditing, fillingSnippet, snippetSyncing, snippetDetaching;
        string snippetNotice = "";
        bool snippetNoticeError;
        Rectangle snippetEmptyRect, snippetPreviewLabelRect, snippetPreviewTextRect, snippetStatusRect, snippetEditorHintRect, snippetNoticeRect;

        void BuildSnippets()
        {
            if (snippetPanel != null) return;
            snippets = ConfigStore.LoadSnippets();
            RefreshSnippetNotice();

            snippetPanel = new DoubleBufferedPanel();
            snippetPanel.BackColor = Theme.Bg;
            snippetPanel.Paint += SnippetPanelPaint;
            snippetPanel.Visible = false;
            panelHome.Controls.Add(snippetPanel);

            lblSnippetTitle = new Label();
            lblSnippetTitle.AutoSize = false;
            lblSnippetTitle.BackColor = Theme.Bg;
            lblSnippetTitle.ForeColor = Theme.Dim;
            lblSnippetTitle.Font = Theme.Label;
            lblSnippetTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblSnippetTitle.UseMnemonic = false;
            lblSnippetTitle.Text = Lang.T("Snippets");
            snippetPanel.Controls.Add(lblSnippetTitle);

            btnSnippetSave = MakeSnippetButton(Lang.T("Save"), delegate { OpenSnippetEditor(""); });
            btnSnippetEdit = MakeSnippetButton(Lang.T("Edit"), delegate { if (activeSnippetId.Length > 0) OpenSnippetEditor(activeSnippetId); });
            btnSnippetRemove = MakeSnippetButton(Lang.T("Remove"), delegate { if (activeSnippetId.Length > 0) RemoveSnippet(activeSnippetId); });
            btnSnippetMore = MakeSnippetButton(Lang.T("More"), delegate { ShowSnippetMenu(); });
            snippetPanel.Controls.Add(btnSnippetSave);
            snippetPanel.Controls.Add(btnSnippetEdit);
            snippetPanel.Controls.Add(btnSnippetRemove);
            snippetPanel.Controls.Add(btnSnippetMore);

            btnSnippetEditorSave = MakeSnippetButton(Lang.T("Save"), delegate { SaveSnippetEditor(); });
            btnSnippetEditorSave.Primary = true;
            btnSnippetEditorCancel = MakeSnippetButton(Lang.T("Cancel"), delegate { CancelSnippetEditor(); });
            snippetPanel.Controls.Add(btnSnippetEditorSave);
            snippetPanel.Controls.Add(btnSnippetEditorCancel);

            txtSnippetName = MakeSnippetTextBox(80);
            snippetNameHost = new FieldBox(txtSnippetName);
            txtSnippetName.BackColor = Theme.BgSoft;
            txtSnippetName.ForeColor = Theme.TextBody;
            snippetPanel.Controls.Add(snippetNameHost);

            txtSnippetPattern = MakeSnippetTextBox(4000);
            snippetPatternHost = new FieldBox(txtSnippetPattern);
            txtSnippetPattern.BackColor = Theme.BgSoft;
            txtSnippetPattern.ForeColor = Theme.TextBody;
            snippetPanel.Controls.Add(snippetPatternHost);
            txtSnippetName.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; e.SuppressKeyPress = true; txtSnippetPattern.Focus(); }
            };
            txtSnippetPattern.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; e.SuppressKeyPress = true; SaveSnippetEditor(); }
            };

            SetSnippetCue(txtSnippetName, Lang.T("Name"));
            SetSnippetCue(txtSnippetPattern, Lang.T("Pattern, e.g. Review {file} for {focus}"));

            snippetNameHost.Visible = false;
            snippetPatternHost.Visible = false;
            btnSnippetEditorSave.Visible = false;
            btnSnippetEditorCancel.Visible = false;
            btnSnippetEdit.Visible = false;
            btnSnippetRemove.Visible = false;
            btnSnippetMore.Visible = false;
            RebuildSnippetChips();
        }

        TextBox MakeSnippetTextBox(int maxLength)
        {
            TextBox t = new TextBox();
            t.BorderStyle = BorderStyle.None;
            t.Font = Theme.Font(9f, FontStyle.Regular);
            t.MaxLength = maxLength;
            t.HandleCreated += delegate { SetSnippetCue(t, t == txtSnippetName ? Lang.T("Name") : Lang.T("Pattern, e.g. Review {file} for {focus}")); };
            return t;
        }

        SoftButton MakeSnippetButton(string text, EventHandler onClick)
        {
            SoftButton b = new SoftButton();
            b.Text = text;
            b.Font = Theme.Font(8.25f, FontStyle.Regular);
            b.Height = Theme.P(24);
            b.BackColor = Theme.Bg;
            b.AccessibleName = text;
            if (onClick != null) b.Click += onClick;
            return b;
        }

        void SetSnippetCue(TextBox t, string cue)
        {
            if (t == null || !t.IsHandleCreated) return;
            try { SendMessage(t.Handle, 0x1501, (IntPtr)1, cue); } catch { }
        }

        void RefreshSnippetNotice()
        {
            if (ConfigStore.LastSnippetBackup.Length > 0)
            {
                snippetNotice = Lang.T("Snippets file was damaged. Backup kept: ") + Path.GetFileName(ConfigStore.LastSnippetBackup);
                snippetNoticeError = true;
            }
            else if (ConfigStore.LastSnippetError.Length > 0)
            {
                snippetNotice = Lang.T("Snippets error: ") + ConfigStore.LastSnippetError;
                snippetNoticeError = true;
            }
            else
            {
                snippetNotice = "";
                snippetNoticeError = false;
            }
        }

        void RebuildSnippetChips()
        {
            if (snippetPanel == null) return;
            foreach (SoftButton chip in snippetChips) { snippetPanel.Controls.Remove(chip); chip.Dispose(); }
            snippetChips.Clear();
            foreach (PromptSnippet s in snippets)
            {
                PromptSnippet item = s;
                SoftButton chip = new SoftButton();
                chip.Text = item.name ?? "";
                chip.Font = Theme.Font(8.25f, FontStyle.Regular);
                chip.Height = Theme.P(24);
                chip.Quiet = true;
                chip.BackColor = Theme.Bg;
                chip.AccessibleName = Lang.T("Snippet ") + (item.name ?? "");
                chip.Click += delegate
                {
                    if (activeSnippetId == item.id) ClearSnippetSelection(true);
                    else ChooseSnippet(item.id);
                };
                snippetPanel.Controls.Add(chip);
                snippetChips.Add(chip);
            }
            StyleSnippetChips();
        }

        void StyleSnippetChips()
        {
            foreach (SoftButton chip in snippetChips)
            {
                bool on = false;
                for (int i = 0; i < snippets.Count && i < snippetChips.Count; i++)
                    if (snippetChips[i] == chip) { on = snippets[i].id == activeSnippetId; break; }
                chip.Primary = on;
                chip.Quiet = !on;
            }
        }

        void ShowSnippetMenu()
        {
            if (snippetMenu != null) snippetMenu.Dispose();
            snippetMenu = new ContextMenuStrip();
            snippetMenu.Renderer = new MonoMenuRenderer();
            snippetMenu.Font = Theme.Font(9f, FontStyle.Regular);
            snippetMenu.BackColor = Theme.BgSoft;
            foreach (PromptSnippet s in snippets)
            {
                string id = s.id;
                ToolStripMenuItem mi = new ToolStripMenuItem((s.name ?? "").Replace("&", "&&"));
                mi.Checked = id == activeSnippetId;
                mi.Click += delegate { ChooseSnippet(id); };
                snippetMenu.Items.Add(mi);
            }
            if (snippets.Count == 0)
            {
                ToolStripMenuItem none = new ToolStripMenuItem(Lang.T("No snippets yet")); none.Enabled = false; snippetMenu.Items.Add(none);
            }
            snippetMenu.Show(btnSnippetMore, new Point(0, btnSnippetMore.Height + Theme.P(4)));
        }

        PromptSnippet ActiveSnippet()
        {
            if (activeSnippetId.Length == 0) return null;
            foreach (PromptSnippet s in snippets) if (s.id == activeSnippetId) return s;
            return null;
        }

        PromptSnippet FindSnippet(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (PromptSnippet s in snippets) if (s.id == id) return s;
            return null;
        }

        string SnippetPreview()
        {
            PromptSnippet s = ActiveSnippet();
            if (s == null) return "";
            return Snippets.Render(s.pattern, snippetValues);
        }

        List<string> SnippetMissing()
        {
            PromptSnippet s = ActiveSnippet();
            if (s == null) return new List<string>();
            List<string> missing;
            Snippets.Render(s.pattern, snippetValues, out missing);
            return missing;
        }

        bool SnippetBlocksSend()
        {
            if (toHermes) return false; // the snippet strip is hidden for Hermes: an unseen placeholder must not block it
            return ActiveSnippet() != null && SnippetMissing().Count > 0;
        }

        void SnippetBlockedFeedback()
        {
            List<string> missing = SnippetMissing();
            if (missing.Count > 0)
            {
                TextBox tb;
                if (snippetFieldBoxes.TryGetValue(missing[0], out tb) && tb.Visible && Visible) tb.Focus();
            }
            if (snippetPanel != null) snippetPanel.Invalidate();
        }

        bool ChooseSnippet(string id)
        {
            PromptSnippet s = FindSnippet(id);
            if (s == null) return false;
            snippetEditing = false;
            snippetEditingId = "";
            activeSnippetId = s.id;
            snippetValues.Clear();
            StyleSnippetChips();
            SyncSnippetFieldControls();
            ApplySnippetValues();
            if (snippetPanel != null) LayoutActive();
            TextBox first;
            if (snippetFieldBoxes.Count > 0)
            {
                List<string> ph = Snippets.Placeholders(s.pattern);
                if (ph.Count > 0 && snippetFieldBoxes.TryGetValue(ph[0], out first) && first.Visible && Visible) first.Focus();
            }
            return true;
        }

        bool SetSnippetValue(string placeholder, string value)
        {
            PromptSnippet s = ActiveSnippet();
            if (s == null) return false;
            string name = (placeholder ?? "").Trim();
            List<string> ph = Snippets.Placeholders(s.pattern);
            if (!ph.Contains(name)) return false;
            snippetValues[name] = value ?? "";
            TextBox tb;
            if (snippetFieldBoxes.TryGetValue(name, out tb) && tb.Text != (value ?? ""))
            {
                snippetSyncing = true;
                try { tb.Text = value ?? ""; } finally { snippetSyncing = false; }
            }
            ApplySnippetValues();
            return true;
        }

        void ApplySnippetValues()
        {
            PromptSnippet s = ActiveSnippet();
            if (s == null) return;
            List<string> missing;
            string preview = Snippets.Render(s.pattern, snippetValues, out missing);
            fillingSnippet = true;
            try
            {
                input.Text = preview;
                input.SelectionStart = input.TextLength;
            }
            finally { fillingSnippet = false; }
            btnClear.Visible = input.TextLength > 0;
            LayoutHeader();
            if (snippetPanel != null) snippetPanel.Invalidate();
        }

        void ClearSnippetSelection(bool layout)
        {
            if (activeSnippetId.Length == 0) return;
            activeSnippetId = "";
            snippetValues.Clear();
            snippetSyncing = true;
            SyncSnippetFieldControls();
            snippetSyncing = false;
            StyleSnippetChips();
            if (layout && snippetPanel != null) LayoutActive();
            else if (snippetPanel != null) snippetPanel.Invalidate();
        }

        void DetachSnippetOnEdit()
        {
            if (snippetDetaching || activeSnippetId.Length == 0) return;
            snippetDetaching = true;
            try
            {
                activeSnippetId = "";
                snippetValues.Clear();
                SyncSnippetFieldControls();
                StyleSnippetChips();
                if (snippetPanel != null) LayoutActive();
            }
            finally { snippetDetaching = false; }
        }

        void ResetSnippetAfterAsk()
        {
            snippetEditing = false;
            snippetEditingId = "";
            activeSnippetId = "";
            snippetValues.Clear();
            if (snippetPanel != null)
            {
                SyncSnippetFieldControls();
                StyleSnippetChips();
            }
        }

        string CleanSnippetName(string name, string pattern)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0)
            {
                string p = (pattern ?? "").Trim().Replace("\r", " ").Replace("\n", " ");
                int space = p.IndexOf(' ');
                n = space > 0 ? p.Substring(0, space) : p;
                if (n.Length == 0) n = "Snippet";
                if (n.Length > 32) n = n.Substring(0, 32).Trim();
            }
            if (n.Length > 80) n = n.Substring(0, 80);
            return n;
        }

        static long SnippetNowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
        }

        PromptSnippet SaveSnippet(string name, string pattern)
        {
            PromptSnippet s = new PromptSnippet();
            s.id = Guid.NewGuid().ToString("N");
            s.name = CleanSnippetName(name, pattern);
            s.pattern = pattern ?? "";
            s.updated = SnippetNowMs();
            snippets.Add(s);
            ConfigStore.SaveSnippets(snippets);
            RefreshSnippetNotice();
            RebuildSnippetChips();
            if (snippetPanel != null) LayoutActive();
            return s;
        }

        bool UpdateSnippet(string id, string name, string pattern)
        {
            PromptSnippet s = FindSnippet(id);
            if (s == null) return false;
            s.name = CleanSnippetName(name, pattern);
            s.pattern = pattern ?? "";
            s.updated = SnippetNowMs();
            ConfigStore.SaveSnippets(snippets);
            RefreshSnippetNotice();
            RebuildSnippetChips();
            if (activeSnippetId == s.id)
            {
                List<string> ph = Snippets.Placeholders(s.pattern);
                List<string> stale = new List<string>();
                foreach (string k in snippetValues.Keys) if (!ph.Contains(k)) stale.Add(k);
                foreach (string k in stale) snippetValues.Remove(k);
                SyncSnippetFieldControls();
                ApplySnippetValues();
            }
            if (snippetPanel != null) LayoutActive();
            return true;
        }

        bool RemoveSnippet(string id)
        {
            int at = -1;
            for (int i = 0; i < snippets.Count; i++) if (snippets[i].id == id) { at = i; break; }
            if (at < 0) return false;
            snippets.RemoveAt(at);
            ConfigStore.SaveSnippets(snippets);
            RefreshSnippetNotice();
            if (activeSnippetId == id)
            {
                activeSnippetId = "";
                snippetValues.Clear();
            }
            if (snippetEditingId == id)
            {
                snippetEditing = false;
                snippetEditingId = "";
            }
            SyncSnippetFieldControls();
            RebuildSnippetChips();
            if (snippetPanel != null) LayoutActive();
            if (Visible && snippetPanel != null && snippetPanel.ContainsFocus) { input.Focus(); input.SelectionStart = input.TextLength; }
            return true;
        }

        void OpenSnippetEditor(string id)
        {
            if (snippetPanel == null) return;
            snippetEditing = true;
            snippetEditingId = id ?? "";
            PromptSnippet s = FindSnippet(id);
            if (s != null)
            {
                txtSnippetName.Text = s.name ?? "";
                txtSnippetPattern.Text = s.pattern ?? "";
            }
            else
            {
                snippetEditingId = "";
                txtSnippetName.Text = "";
                txtSnippetPattern.Text = input.Text.Trim();
            }
            SyncSnippetFieldControls();
            LayoutActive();
            if (Visible)
            {
                if (txtSnippetName.Text.Length == 0) txtSnippetName.Focus();
                else txtSnippetPattern.Focus();
            }
        }

        void SaveSnippetEditor()
        {
            if (!snippetEditing) return;
            string pattern = txtSnippetPattern.Text;
            if (pattern.Trim().Length == 0) { txtSnippetPattern.Focus(); return; }
            string name = CleanSnippetName(txtSnippetName.Text, pattern);
            string id = snippetEditingId;
            snippetEditing = false;
            snippetEditingId = "";
            if (id.Length > 0 && FindSnippet(id) != null) UpdateSnippet(id, name, pattern);
            else
            {
                SaveSnippet(name, pattern);
                SyncSnippetFieldControls();
            }
            if (snippetPanel != null) LayoutActive();
            if (Visible) { input.Focus(); input.SelectionStart = input.TextLength; } // the editor controls are hidden now; keep typing going to the composer
        }

        void CancelSnippetEditor()
        {
            if (!snippetEditing) return;
            snippetEditing = false;
            snippetEditingId = "";
            SyncSnippetFieldControls();
            if (snippetPanel != null) LayoutActive();
            if (Visible) input.Focus();
        }

        void SyncSnippetFieldControls()
        {
            if (snippetPanel == null) return;
            PromptSnippet s = snippetEditing ? null : ActiveSnippet();
            List<string> ph = s == null ? new List<string>() : Snippets.Placeholders(s.pattern);
            foreach (string k in new List<string>(snippetFieldLabels.Keys))
                if (!ph.Contains(k)) RemoveSnippetField(k);
            foreach (string name in ph)
            {
                if (snippetFieldLabels.ContainsKey(name)) continue;
                string pname = name;
                Label lab = new Label();
                lab.AutoSize = false;
                lab.BackColor = Theme.Bg;
                lab.ForeColor = Theme.TextSoft;
                lab.Font = Theme.Label;
                lab.TextAlign = ContentAlignment.MiddleLeft;
                lab.UseMnemonic = false;
                lab.Text = "{" + name + "}";
                snippetPanel.Controls.Add(lab);
                snippetFieldLabels[name] = lab;

                TextBox tb = new TextBox();
                tb.BorderStyle = BorderStyle.None;
                tb.Font = Theme.Font(9f, FontStyle.Regular);
                tb.BackColor = Theme.BgSoft;
                tb.ForeColor = Theme.TextBody;
                tb.AccessibleName = Lang.T("Placeholder ") + name;
                tb.TextChanged += delegate
                {
                    if (snippetSyncing) return;
                    snippetValues[pname] = tb.Text;
                    ApplySnippetValues();
                };
                tb.HandleCreated += delegate { SetSnippetCue(tb, "{" + pname + "}"); };
                FieldBox host = new FieldBox(tb);
                tb.BackColor = Theme.BgSoft;
                tb.ForeColor = Theme.TextBody;
                snippetPanel.Controls.Add(host);
                snippetFieldHosts[name] = host;
                snippetFieldBoxes[name] = tb;

                string existing;
                if (!snippetValues.TryGetValue(name, out existing)) { existing = ""; snippetValues[name] = ""; }
                snippetSyncing = true;
                tb.Text = existing;
                snippetSyncing = false;
                SetSnippetCue(tb, "{" + pname + "}");
            }
        }

        void RemoveSnippetField(string name)
        {
            Label lab;
            if (snippetFieldLabels.TryGetValue(name, out lab)) { snippetPanel.Controls.Remove(lab); lab.Dispose(); snippetFieldLabels.Remove(name); }
            FieldBox host;
            if (snippetFieldHosts.TryGetValue(name, out host)) { snippetPanel.Controls.Remove(host); host.Dispose(); snippetFieldHosts.Remove(name); }
            snippetFieldBoxes.Remove(name);
        }

        int LayoutSnippets()
        {
            if (snippetPanel == null) return 0;
            bool shown = !toHermes;
            snippetPanel.Visible = shown;
            if (!shown)
            {
                snippetEmptyRect = snippetPreviewLabelRect = snippetPreviewTextRect = snippetStatusRect = snippetEditorHintRect = snippetNoticeRect = Rectangle.Empty;
                return 0;
            }
            int fullW = Math.Max(Theme.P(360), Width - 2 * Edge);
            int padX = Theme.P(16);
            int rowH = Theme.P(32);
            int y = 0;

            btnSnippetEditorSave.Visible = snippetEditing;
            btnSnippetEditorCancel.Visible = snippetEditing;
            btnSnippetSave.Visible = !snippetEditing;
            btnSnippetEdit.Visible = !snippetEditing && ActiveSnippet() != null;
            btnSnippetRemove.Visible = !snippetEditing && ActiveSnippet() != null;
            btnSnippetMore.Visible = false;

            string title = Lang.T("Snippets");
            lblSnippetTitle.Text = title;
            int titleW = TextRenderer.MeasureText(title, Theme.Label).Width + Theme.P(4);
            lblSnippetTitle.SetBounds(padX, y + (rowH - Theme.P(18)) / 2, titleW, Theme.P(18));

            int actionsLeft = fullW - padX;
            if (!snippetEditing)
            {
                SoftButton[] acts = new SoftButton[] { btnSnippetRemove, btnSnippetEdit, btnSnippetSave };
                for (int i = 0; i < acts.Length; i++)
                {
                    SoftButton b = acts[i];
                    if (!b.Visible) continue;
                    int bw = Math.Max(Theme.P(54), b.MeasureWidth(Theme.P(12)));
                    b.SetBounds(actionsLeft - bw, y + (rowH - Theme.P(24)) / 2, bw, Theme.P(24));
                    actionsLeft -= bw + Theme.P(6);
                }
            }

            int chipsX = padX + titleW + Theme.P(10);
            int chipsRight = actionsLeft - Theme.P(10);
            snippetEmptyRect = Rectangle.Empty;
            if (!snippetEditing)
            {
                int gap = Theme.P(6), totalRoom = Math.Max(0, chipsRight - chipsX);
                int n = snippetChips.Count;
                int[] widths = new int[n];
                for (int i = 0; i < n; i++)
                {
                    snippetChips[i].Visible = false;
                    widths[i] = Math.Max(Theme.P(40), Math.Min(Theme.P(170), snippetChips[i].MeasureWidth(Theme.P(14))));
                }
                int all = 0;
                for (int i = 0; i < n; i++) all += widths[i] + (i > 0 ? gap : 0);
                int chipTop = y + (rowH - Theme.P(24)) / 2;
                if (n > 0 && all <= totalRoom)
                {
                    int used = 0;
                    for (int i = 0; i < n; i++)
                    {
                        snippetChips[i].SetBounds(chipsX + used, chipTop, widths[i], Theme.P(24));
                        snippetChips[i].Visible = true;
                        used += widths[i] + gap;
                    }
                }
                else if (n > 0 && totalRoom > 0)
                {
                    // Reserve the end of the strip for More: at high DPI the old pass could fill the
                    // row and then drop the More button, leaving the remaining snippets unreachable.
                    int mw = Math.Max(Theme.P(44), btnSnippetMore.MeasureWidth(Theme.P(12)));
                    if (mw > totalRoom) mw = totalRoom;
                    int budgetEnd = Math.Max(0, totalRoom - mw - gap); // right edge available to chips
                    int used = 0, placed = 0;
                    for (int i = 0; i < n; i++)
                    {
                        int cw = widths[i];
                        int x = used + (placed > 0 ? gap : 0);
                        if (placed == 0 && cw > budgetEnd) cw = budgetEnd;
                        if (cw < Theme.P(24) || x + cw > budgetEnd) break;
                        snippetChips[i].SetBounds(chipsX + x, chipTop, cw, Theme.P(24));
                        snippetChips[i].Visible = true;
                        used = x + cw;
                        placed++;
                    }
                    int moreX = placed > 0 ? used + gap : 0;
                    if (moreX + mw > totalRoom) moreX = Math.Max(0, totalRoom - mw);
                    if (mw > 0)
                    {
                        btnSnippetMore.SetBounds(chipsX + moreX, chipTop, mw, Theme.P(24));
                        btnSnippetMore.Visible = true;
                    }
                }
                if (snippets.Count == 0)
                    snippetEmptyRect = new Rectangle(chipsX, y, Math.Max(Theme.P(20), chipsRight - chipsX), rowH);
            }
            else
            {
                foreach (SoftButton chip in snippetChips) chip.Visible = false;
            }
            y += rowH;

            snippetPreviewLabelRect = snippetPreviewTextRect = snippetStatusRect = snippetEditorHintRect = snippetNoticeRect = Rectangle.Empty;

            if (snippetEditing)
            {
                int rowY = y + Theme.P(4);
                int btnH = Theme.P(28);
                int wCancel = Math.Max(Theme.P(58), btnSnippetEditorCancel.MeasureWidth(Theme.P(12)));
                int wSave = Math.Max(Theme.P(58), btnSnippetEditorSave.MeasureWidth(Theme.P(12)));
                int cancelX = fullW - padX - wCancel;
                int saveX = cancelX - Theme.P(6) - wSave;
                int nameW = Theme.P(170);
                int patternX = padX + nameW + Theme.P(8);
                snippetNameHost.Visible = true;
                snippetPatternHost.Visible = true;
                snippetNameHost.SetBounds(padX, rowY, nameW, btnH);
                snippetPatternHost.SetBounds(patternX, rowY, Math.Max(Theme.P(100), saveX - Theme.P(8) - patternX), btnH);
                btnSnippetEditorSave.SetBounds(saveX, rowY, wSave, btnH);
                btnSnippetEditorCancel.SetBounds(cancelX, rowY, wCancel, btnH);
                snippetNameHost.PerformLayout();
                snippetPatternHost.PerformLayout();
                int hintY = rowY + btnH + Theme.P(4);
                snippetEditorHintRect = new Rectangle(padX, hintY, fullW - 2 * padX, Theme.P(16));
                y = hintY + Theme.P(18);
            }
            else
            {
                snippetNameHost.Visible = false;
                snippetPatternHost.Visible = false;
                PromptSnippet s = ActiveSnippet();
                if (s != null)
                {
                    SyncSnippetFieldControls();
                    List<string> ph = Snippets.Placeholders(s.pattern);
                    int n = ph.Count;
                    if (n > 0)
                    {
                        int availW = fullW - 2 * padX;
                        int gap = Theme.P(10);
                        int maxCols = Math.Max(1, (availW + gap) / (Theme.P(150) + gap));
                        int cols = Math.Min(n, Math.Min(3, maxCols));
                        if (cols < 1) cols = 1;
                        int cellW = (availW - gap * (cols - 1)) / cols;
                        for (int i = 0; i < n; i++)
                        {
                            string name = ph[i];
                            int row = i / cols, col = i % cols;
                            int cy = y + Theme.P(2) + row * Theme.P(36);
                            int cx = padX + col * (cellW + gap);
                            Label lab = snippetFieldLabels[name];
                            FieldBox host = snippetFieldHosts[name];
                            string token = "{" + name + "}";
                            int lw = TextRenderer.MeasureText(token, Theme.Label).Width + Theme.P(6);
                            int labelW = Math.Min(lw, Math.Max(Theme.P(40), cellW / 2)); // long names must not run into the next cell
                            lab.AutoEllipsis = true;
                            lab.Visible = true;
                            lab.SetBounds(cx, cy, labelW, Theme.P(28));
                            host.Visible = true;
                            host.SetBounds(cx + labelW, cy, Math.Max(Theme.P(50), cellW - labelW), Theme.P(28));
                        }
                        int rows = (n + cols - 1) / cols;
                        y += Theme.P(2) + rows * Theme.P(36) + Theme.P(2);
                    }
                    int previewLabelW = TextRenderer.MeasureText(Lang.T("Preview"), Theme.Label).Width + Theme.P(4);
                    int previewH = Theme.P(34);
                    snippetPreviewLabelRect = new Rectangle(padX, y + Theme.P(2), previewLabelW, Theme.P(18));
                    int previewX = padX + previewLabelW + Theme.P(10);
                    snippetPreviewTextRect = new Rectangle(previewX, y, Math.Max(Theme.P(60), fullW - padX - previewX), previewH);
                    y += previewH;
                    if (n > 0)
                    {
                        snippetStatusRect = new Rectangle(previewX, y, Math.Max(Theme.P(60), fullW - padX - previewX), Theme.P(16));
                        y += Theme.P(18);
                    }
                }
            }

            if (snippetNotice.Length > 0)
            {
                snippetNoticeRect = new Rectangle(padX, y + Theme.P(2), fullW - 2 * padX, Theme.P(18));
                y += Theme.P(22);
            }
            int h = y + Theme.P(8);
            snippetPanel.SetBounds(0, 0, fullW, h);
            snippetPanel.Invalidate();
            return h;
        }

        static string EllipsizePreview(string text, Font font, int width, int height)
        {
            text = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
            if (text.Length == 0) return "";
            if (width <= 0 || height <= 0) return "";
            Size full = TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            if (full.Height <= height) return text;
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                string trial = text.Substring(0, mid).TrimEnd() + "...";
                Size sz = TextRenderer.MeasureText(trial, font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                if (sz.Height <= height) lo = mid; else hi = mid - 1;
            }
            return text.Substring(0, lo).TrimEnd() + "...";
        }

        void SnippetPanelPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Skin s = Theme.T;
            int w = snippetPanel.Width, h = snippetPanel.Height;
            Theme.Fill(g, s.Border, 0, h - Theme.Px, w, Theme.Px);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

            if (snippetEmptyRect.Width > 0)
                TextRenderer.DrawText(g, Lang.T("No snippets yet. Type a prompt with {name} and Save."), Theme.FootFont, snippetEmptyRect, s.Fg3,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (snippetEditorHintRect.Width > 0)
                TextRenderer.DrawText(g, Lang.T("Placeholders use {name}; write {{ and }} for literal braces."), Theme.Label, snippetEditorHintRect, s.Fg3,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (snippetPreviewLabelRect.Width > 0)
            {
                TextRenderer.DrawText(g, Lang.T("Preview"), Theme.Label, snippetPreviewLabelRect, s.Fg3,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                PromptSnippet sp = ActiveSnippet();
                List<string> missing = new List<string>();
                string preview = "";
                if (sp != null) preview = Snippets.Render(sp.pattern, snippetValues, out missing);
                string shown = EllipsizePreview(preview, Theme.FootFont, snippetPreviewTextRect.Width, snippetPreviewTextRect.Height);
                TextRenderer.DrawText(g, shown, Theme.FootFont, snippetPreviewTextRect, missing.Count > 0 ? s.Fg2 : Theme.TextCol,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                if (snippetStatusRect.Width > 0)
                {
                    string status;
                    Color color;
                    if (missing.Count > 0)
                    {
                        status = Lang.T("Fill: ") + string.Join(", ", missing.ToArray()) + Lang.T(" (send blocked)");
                        color = s.Tension;
                    }
                    else
                    {
                        status = Lang.T("All placeholders filled");
                        color = s.Fg3;
                    }
                    TextRenderer.DrawText(g, status, Theme.Label, snippetStatusRect, color,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }

            if (snippetNoticeRect.Width > 0)
                TextRenderer.DrawText(g, snippetNotice, Theme.Label, snippetNoticeRect, snippetNoticeError ? s.Tension : s.Fg2,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        void SnippetApplyTexts()
        {
            if (snippetPanel == null) return;
            lblSnippetTitle.Text = Lang.T("Snippets");
            btnSnippetSave.Text = Lang.T("Save");
            btnSnippetEdit.Text = Lang.T("Edit");
            btnSnippetRemove.Text = Lang.T("Remove");
            btnSnippetMore.Text = Lang.T("More");
            btnSnippetEditorSave.Text = Lang.T("Save");
            btnSnippetEditorCancel.Text = Lang.T("Cancel");
            btnSnippetSave.AccessibleName = btnSnippetSave.Text;
            btnSnippetEdit.AccessibleName = btnSnippetEdit.Text;
            btnSnippetRemove.AccessibleName = btnSnippetRemove.Text;
            btnSnippetMore.AccessibleName = btnSnippetMore.Text;
            btnSnippetEditorSave.AccessibleName = btnSnippetEditorSave.Text;
            btnSnippetEditorCancel.AccessibleName = btnSnippetEditorCancel.Text;
            SetSnippetCue(txtSnippetName, Lang.T("Name"));
            SetSnippetCue(txtSnippetPattern, Lang.T("Pattern, e.g. Review {file} for {focus}"));
            if (snippetPanel.Visible) LayoutActive();
        }
    }

    /* V027: confirms a one-shot answer becoming a saved session. The destination folder and an
       excerpt of the seeded text are visible before anything leaves; the temporary one-shot
       session is still cleaned up, and a pending cleanup is reported here. */
    public class OnceSessionDialog : Form
    {
        readonly string seed;
        readonly Func<string, string, string, Action<string>, Task<string>> starter;
        readonly string baseId;
        readonly TextBox folderBox = new TextBox();
        readonly FieldBox folderHost;
        readonly TextBox excerptBox = new TextBox();
        readonly DoubleBufferedPanel excerptHost = new DoubleBufferedPanel();
        readonly Label lblTitle = new Label(), lblNote = new Label(), lblDest = new Label(), lblFolder = new Label();
        readonly Label lblExcerpt = new Label(), lblCleanup = new Label(), lblError = new Label();
        readonly SoftButton btnStart = new SoftButton(), btnCancel = new SoftButton(), btnBrowse = new SoftButton();
        string error = "", madeSid = "", startedFolder = "", startedSid = "";
        bool busy, confirmed, cancelled, hasCleanup, hasError;
        const int Wide = 520;

        public OnceSessionDialog(string seed, string folder, Func<string, string, string, Action<string>, Task<string>> starter, int cleanupPending, string baseId = null)
        {
            this.seed = seed ?? "";
            this.starter = starter;
            this.baseId = baseId ?? Guid.NewGuid().ToString("N");

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.TextBody;
            Font = Theme.Font(9f, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.None;
            Text = Lang.T("Start session");

            SetupLabel(lblTitle, Theme.Font(11f, FontStyle.Bold), Theme.TextCol);
            lblTitle.Text = Lang.T("Start a session from this answer");
            SetupLabel(lblNote, Theme.Font(9f, FontStyle.Regular), Theme.TextBody);
            lblNote.Text = Lang.T("This starts a new saved Hermes session with the question\nand answer below as its first message. The temporary\none-shot session is still deleted. Screenshots are not included.");
            SetupLabel(lblDest, Theme.Label, Theme.TextSoft);
            lblDest.Text = Lang.T("Destination") + ": Hermes gateway  \u00b7  " + Lang.T("new saved session");
            SetupLabel(lblFolder, Theme.Label, Theme.TextSoft);
            lblFolder.Text = Lang.T("Folder (cwd)");
            SetupLabel(lblExcerpt, Theme.Label, Theme.TextSoft);
            lblExcerpt.Text = Lang.T("Excerpt of what will be sent");
            SetupLabel(lblCleanup, Theme.Font(8.75f, FontStyle.Regular), Theme.T.Fg3);
            lblCleanup.Text = "Cleanup pending: the temporary session has not been deleted yet.\nSafe to continue, Vizor retries automatically.";
            hasCleanup = cleanupPending > 0;
            lblCleanup.Visible = hasCleanup;
            SetupLabel(lblError, Theme.Font(8.75f, FontStyle.Regular), Theme.T.Tension);
            hasError = false;
            lblError.Visible = false;

            folderBox.BorderStyle = BorderStyle.None;
            folderBox.Font = Theme.Font(9f, FontStyle.Regular);
            folderBox.BackColor = Theme.BgSoft;
            folderBox.ForeColor = Theme.TextBody;
            folderBox.MaxLength = 1000;
            folderBox.Text = folder ?? "";
            folderBox.AccessibleName = Lang.T("Folder (cwd)");
            folderBox.TabIndex = 0;
            folderBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; e.SuppressKeyPress = true; Confirm(); }
            };
            folderHost = new FieldBox(folderBox);
            folderHost.TabIndex = 0;

            excerptBox.Multiline = true;
            excerptBox.ReadOnly = true;
            excerptBox.BorderStyle = BorderStyle.None;
            excerptBox.ScrollBars = ScrollBars.Vertical;
            excerptBox.BackColor = Theme.BgSoft;
            excerptBox.ForeColor = Theme.TextBody;
            excerptBox.Font = Theme.Font(9f, FontStyle.Regular);
            excerptBox.Text = OncePromote.Excerpt(this.seed, OncePromote.ExcerptLength).Replace("\r\n", "\n").Replace("\n", "\r\n");
            excerptBox.AccessibleName = Lang.T("Excerpt of what will be sent");
            excerptBox.TabIndex = 2;
            excerptHost.BackColor = Theme.Bg;
            excerptHost.TabIndex = 2;
            excerptHost.Controls.Add(excerptBox);
            excerptHost.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Theme.Line)) e.Graphics.DrawRectangle(p, 0, 0, excerptHost.Width - 1, excerptHost.Height - 1);
            };
            excerptHost.Resize += delegate { ArrangeExcerpt(); };

            btnBrowse.Text = Lang.T("Change folder...");
            btnBrowse.Font = Theme.Font(8.5f, FontStyle.Regular);
            btnBrowse.TabIndex = 1;
            btnBrowse.TabStop = true;
            btnBrowse.AccessibleName = btnBrowse.Text;
            btnBrowse.Click += delegate { Browse(); };

            btnStart.Text = Lang.T("Start session");
            btnStart.Primary = true;
            btnStart.Font = Theme.Font(9f, FontStyle.Bold);
            btnStart.TabIndex = 3;
            btnStart.TabStop = true;
            btnStart.AccessibleName = btnStart.Text;
            btnStart.Click += delegate { Confirm(); };

            btnCancel.Text = Lang.T("Cancel");
            btnCancel.Font = Theme.Font(9f, FontStyle.Regular);
            btnCancel.TabIndex = 4;
            btnCancel.TabStop = true;
            btnCancel.AccessibleName = btnCancel.Text;
            btnCancel.Click += delegate { Cancel(); };

            Controls.AddRange(new Control[] { lblTitle, lblNote, lblDest, lblFolder, folderHost, btnBrowse, lblExcerpt, excerptHost, lblCleanup, lblError, btnCancel, btnStart });
            Relayout();
        }

        static void SetupLabel(Label l, Font font, Color color)
        {
            l.AutoSize = false;
            l.BackColor = Theme.Bg;
            l.ForeColor = color;
            l.Font = font;
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.UseMnemonic = false;
        }

        public Action<string, string> Started; // folder, session id (may be empty)
        public bool Confirmed { get { return confirmed; } }
        public bool Cancelled { get { return cancelled; } }
        public bool Busy { get { return busy; } }
        public string ErrorText { get { return error; } }
        public string RequestId { get { return RequestFor(Folder); } }
        public string ShownSeed { get { return seed; } }
        public string ShownExcerpt { get { return excerptBox.Text; } }
        public string ShownFolder { get { return Folder; } }
        public string CleanupNotice { get { return hasCleanup ? lblCleanup.Text : ""; } }
        public string NoteText { get { return lblNote.Text; } }
        public string StartedFolder { get { return startedFolder; } }
        public string StartedSessionId { get { return startedSid; } }
        public SoftButton StartButton { get { return btnStart; } }
        public TextBox ExcerptBox { get { return excerptBox; } }

        public string Folder
        {
            get { return (folderBox.Text ?? "").Trim(); }
            set { folderBox.Text = value ?? ""; }
        }

        /* The same id finds the session an earlier try made. Hermes refuses it for another folder, so each folder has its own. */
        string RequestFor(string folder)
        {
            using (System.Security.Cryptography.SHA256 h = System.Security.Cryptography.SHA256.Create())
                return baseId + "-" + BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(folder)), 0, 6).Replace("-", "").ToLowerInvariant();
        }

        // "." or "C:" would mean one folder here and another in the gateway.
        static bool WholePath(string f) { return f.StartsWith("\\\\") || (f.Length > 2 && f[1] == ':' && (f[2] == '\\' || f[2] == '/')); }

        public void Relayout()
        {
            int pad = Theme.P(20), w = Theme.P(Wide) - 2 * pad, y = Theme.P(16);
            int titleH = Theme.P(26);
            lblTitle.SetBounds(pad, y, w, titleH); y += titleH + Theme.P(4);
            int noteH = Theme.P(54);
            lblNote.SetBounds(pad, y, w, noteH); y += noteH + Theme.P(10);
            lblDest.SetBounds(pad, y, w, Theme.P(18)); y += Theme.P(20) + Theme.P(6);
            lblFolder.SetBounds(pad, y, w, Theme.P(18)); y += Theme.P(20);
            int browseW = Math.Max(Theme.P(110), btnBrowse.MeasureWidth(Theme.P(16)));
            int rowH = Theme.P(32);
            int folderW = Math.Max(Theme.P(120), w - browseW - Theme.P(8));
            folderHost.SetBounds(pad, y, folderW, rowH);
            folderHost.PerformLayout();
            int browseH = Theme.P(28);
            btnBrowse.SetBounds(pad + folderW + Theme.P(8), y + (rowH - browseH) / 2, browseW, browseH);
            y += rowH + Theme.P(12);
            lblExcerpt.SetBounds(pad, y, w, Theme.P(18)); y += Theme.P(20);
            int excerptH = Theme.P(168);
            excerptHost.SetBounds(pad, y, w, excerptH);
            ArrangeExcerpt();
            y += excerptH + Theme.P(8);
            if (hasCleanup) { lblCleanup.SetBounds(pad, y, w, Theme.P(36)); y += Theme.P(40); }
            if (hasError) { lblError.SetBounds(pad, y, w, Theme.P(34)); y += Theme.P(38); }
            int btnH = Theme.P(30);
            int startW = Math.Max(Theme.P(120), btnStart.MeasureWidth(Theme.P(18)));
            int cancelW = Math.Max(Theme.P(76), btnCancel.MeasureWidth(Theme.P(16)));
            btnStart.SetBounds(pad + w - startW, y, startW, btnH);
            btnCancel.SetBounds(pad + w - startW - Theme.P(8) - cancelW, y, cancelW, btnH);
            y += btnH + Theme.P(16);
            ClientSize = new Size(Theme.P(Wide), y);
            Invalidate(true);
        }

        void ArrangeExcerpt()
        {
            int pad = Theme.P(8);
            excerptBox.SetBounds(pad, pad, Math.Max(10, excerptHost.Width - 2 * pad - SystemInformation.VerticalScrollBarWidth), Math.Max(10, excerptHost.Height - 2 * pad));
        }

        void SetError(string message)
        {
            error = message ?? "";
            lblError.Text = error;
            hasError = error.Length > 0;
            lblError.Visible = hasError;
            busy = false;
            RefreshLabels();
            Relayout();
        }

        void RefreshLabels()
        {
            btnStart.Text = busy ? Lang.T("Starting...") : Lang.T("Start session");
            btnStart.AccessibleName = btnStart.Text;
            btnStart.Enabled = !busy && !confirmed;
            btnCancel.Enabled = !busy;
            btnBrowse.Enabled = !busy;
            folderBox.ReadOnly = busy;
        }

        void Browse()
        {
            if (busy) return;
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = Lang.T("Folder for the new session");
                dlg.SelectedPath = Directory.Exists(Folder) ? Folder : "";
                dlg.ShowNewFolderButton = false;
                if (dlg.ShowDialog(this) == DialogResult.OK) Folder = dlg.SelectedPath;
            }
        }

        public async void Confirm()
        {
            if (busy || confirmed) return;
            string folder = Folder;
            if (!WholePath(folder)) { SetError(Lang.T("Choose a folder first.")); return; }
            if (!Directory.Exists(folder)) { SetError(Lang.T("That folder does not exist.")); return; }
            if (starter == null) { SetError(Lang.T("Could not start the session.")); return; }
            busy = true; error = ""; hasError = false; lblError.Visible = false; madeSid = "";
            RefreshLabels(); Relayout();
            string bad;
            try
            {
                Action<string> made = delegate(string sid) { if (!string.IsNullOrEmpty(sid)) madeSid = sid; };
                Task<string> t = starter(seed, folder, RequestFor(folder), made);
                bad = t == null ? Lang.T("Could not start the session.") : await t;
            }
            catch (Exception ex)
            {
                PaletteForm.Log("promote failed: " + ex.GetType().Name);
                bad = Lang.T("Could not start the session. Try again.");
            }
            if (IsDisposed) return;
            if (bad == null) bad = "";
            if (bad.Length > 0) { SetError(bad); return; }
            busy = false; confirmed = true;
            startedFolder = folder; startedSid = madeSid ?? "";
            error = ""; hasError = false; lblError.Visible = false;
            RefreshLabels();
            if (Started != null) Started(startedFolder, startedSid);
            DialogResult = DialogResult.OK;
            if (IsHandleCreated) Close();
        }

        public void Cancel()
        {
            if (busy) return;
            cancelled = true;
            DialogResult = DialogResult.Cancel;
            if (IsHandleCreated) Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; e.SuppressKeyPress = true; Cancel(); return; }
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true; e.SuppressKeyPress = true;
                if (ActiveControl == btnCancel) Cancel();
                else if (ActiveControl == btnBrowse) Browse();
                else if (ActiveControl != excerptBox) Confirm();
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; }
            base.OnFormClosing(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen p = new Pen(Theme.LineStrong)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }
}
