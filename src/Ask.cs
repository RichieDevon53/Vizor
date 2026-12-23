using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Inky
{
    /* From question to written answer. The palette only takes the question; everything
       after submit happens on the ink window in the corner. */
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
            public CancellationTokenSource Cts = new CancellationTokenSource();
        }

        Ask current;
        ScreenShot shot;                     // attached to the next question
        readonly InkWindow ink = new InkWindow();
        readonly PointWindow pointer = new PointWindow();

        /* --------------------------- asking --------------------------- */

        void SubmitQuery(string raw)
        {
            string query = (raw ?? "").Trim();
            if (query.Length == 0) return;
            StartAsk(query, shot);
        }

        void StartAsk(string query, ScreenShot withShot) { StartAsk(query, withShot, cfg); }

        void StartAsk(string query, ScreenShot withShot, AppConfig with)
        {
            CancelAsk();
            Ask a = new Ask { Query = query, Cfg = with.Clone(), Shot = withShot, Area = Screen.FromPoint(Visible ? new Point(Left + Width / 2, Top + 8) : Cursor.Position).WorkingArea };
            a.Status = withShot != null ? Lang.T("Looking at your screen") : Lang.T("Thinking");
            current = a;
            Point from = Visible ? PointToScreen(new Point((int)(MarkRect().X + MarkRect().Width / 2), (int)(MarkRect().Y + MarkRect().Height / 2))) : InkWindow.Landing(a.Area);
            input.Text = "";
            shot = null;
            bool fly = Visible;
            if (Visible) HidePalette(false);
            ink.Dismiss(true);
            pointer.Dismiss(true);
            // The request leaves now; the drop only covers time we would be waiting anyway.
            Run(a);
            Action land = delegate { if (current != a) return; a.Landed = true; ink.Begin(a.Area, a.Status); Sync(a); };
            if (fly) DropFlight.Launch(from, InkWindow.Landing(a.Area), land); else land();
        }

        void CancelAsk()
        {
            if (current == null) return;
            Ask a = current;
            current = null;
            try { a.Cts.Cancel(); } catch { }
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
                    msgs = ApiClient.BuildImageAnswerMessages(a.Query, a.Shot.Base64, detail, a.Shot.Turns);
                }
                else msgs = ApiClient.BuildAnswerMessages(a.Query, recent);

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
                    if (a.Landed && current == a) ink.SetStatus(a.Status);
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
                if (ct.IsCancellationRequested || current != a || !ink.Active) return;

                Size size = a.Shot.Size;
                Rectangle inShot = Rectangle.Round(new RectangleF(p.Box.X * size.Width, p.Box.Y * size.Height, p.Box.Width * size.Width, p.Box.Height * size.Height));
                Rectangle target = inShot;
                target.Offset(a.Shot.Screen.Location);
                Rectangle clear = Rectangle.Inflate(target, Theme.P(30), Theme.P(30)), avoid = ink.Reach;
                if (avoid.IntersectsWith(clear))
                {
                    avoid = ink.ReachOnOtherSide(a.Area);
                    if (avoid.IntersectsWith(clear)) { Log("point skipped: under the answer"); return; }
                    ink.MoveTo(avoid.X);
                    await Task.Delay(340); // glide, then let the compositor uncover the target
                    if (ct.IsCancellationRequested || current != a || !ink.Active) return;
                }
                if (!Demo && !a.Shot.StillShows(inShot)) { Log("point skipped: screen changed"); return; }
                pointer.Point(target, p.Label, a.Shot.Screen, avoid, a.Shot.At, delegate { return ink.Active && (Demo || a.Shot.StillShows(inShot)); }, (Action)CloseInk);
            }
            catch (Exception ex) { if (!ct.IsCancellationRequested) Log("point failed: " + ex.GetType().Name); }
        }

        void Complete(Ask a, string meta, long ms, string model)
        {
            string text = a.Text.ToString();
            a.Done = true;
            a.Meta = meta;
            if (a.Shot != null) AddTurn(a.Shot.Turns, a.Query, text);
            AddTurn(recent, a.Shot != null ? a.Query + " [about a screenshot]" : a.Query, text);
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
                ink.SetText(a.Text.ToString());
                if (ink.Active && !stopShown) { stopShown = true; ink.SetActions(Lang.T("Stop"), (Action)StopAsk); }
                return;
            }
            stopShown = false;
            if (a.Error != null)
            {
                // Never switches by itself: the user decides where a question or screen goes.
                AppConfig go = a.Cfg.For(Providers.Go);
                bool goReady = a.Cfg.provider != Providers.Go && ConfigStore.HasKey(go);
                string got = a.Text.Length > 0 ? a.Text + "\n\n" : "";
                ink.Finish(got + Lang.T("**Could not answer**\n") + a.Error, "");
                ink.SetActions(Lang.T("Try again"), (Action)delegate { StartAsk(a.Query, a.Shot, a.Cfg); },
                    goReady ? Lang.T("Use OpenCode Go") : Lang.T("Settings"), (Action)delegate { if (goReady) StartAsk(a.Query, a.Shot, go); else { ShowPalette(); OpenSettings(); } },
                    Lang.T("Close"), (Action)CloseInk);
                return;
            }
            ShowDone(a.Text.ToString(), a.Meta, a.Shot);
        }

        bool stopShown;

        void ShowDone(string text, string meta, ScreenShot withShot)
        {
            ink.Finish(text, meta);
            ink.SetActions(Lang.T("Copy"), (Action)delegate { CopyAnswer(text); },
                Lang.T("Follow up"), (Action)delegate { AttachShot(withShot); ShowPalette(); },
                Lang.T("Close"), (Action)CloseInk);
            ink.LeaveAfter(cfg.answerSeconds);
        }

        void StopAsk()
        {
            Ask a = current;
            stopShown = false;
            CancelAsk();
            if (a == null || a.Text.Length == 0) { ink.Dismiss(false); return; }
            ShowDone(a.Text.ToString(), Lang.T("stopped"), a.Shot);
        }

        void CloseInk()
        {
            stopShown = false;
            CancelAsk();
            ink.Dismiss(false);
            pointer.Dismiss(false);
        }

        void CopyAnswer(string text)
        {
            bool ok = true;
            try { Clipboard.SetText(text); } catch { ok = false; }
            ink.Relabel(0, ok ? Lang.T("Copied") : Lang.T("Copy failed"));
            Timer t = new Timer();
            t.Interval = 1300;
            t.Tick += delegate { t.Stop(); t.Dispose(); if (!ink.IsDisposed) ink.Relabel(0, Lang.T("Copy")); };
            t.Start();
        }

        void ShowSaved(HistoryEntry h)
        {
            CancelAsk();
            pointer.Dismiss(true);
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            HidePalette(false);
            ink.Begin(wa, "");
            ShowDone(h.answer ?? "", RelativeTime(h.ts), null);
        }

        /* --------------------------- screen --------------------------- */

        void AttachShot(ScreenShot s)
        {
            shot = s;
            thumb.Image = s == null ? null : s.Thumb;
            thumb.Visible = s != null;
            hasShot = s != null;
            SetCue();
        }

        /* Captures first, then waits for a question. Nothing is sent until Enter. */
        async void AskAboutScreen()
        {
            bool wasUp = Visible || ink.Visible || pointer.Visible;
            CancelAsk();
            stopShown = false;
            ink.Dismiss(true);
            pointer.Dismiss(true);
            if (Visible) HidePalette(true);
            settingsOpen = false;
            if (wasUp) await Task.Delay(180); // let the compositor drop our own windows first
            try { AttachShot(ScreenShot.Take(Screen.FromPoint(Cursor.Position))); }
            catch (Exception ex)
            {
                Log("capture failed: " + ex.GetType().Name);
                ink.Begin(Screen.FromPoint(Cursor.Position).WorkingArea, "");
                ink.Finish(Lang.T("**Could not capture the screen**\nTry again. Protected apps sometimes block screenshots."), "");
                ink.SetActions(Lang.T("Try again"), (Action)AskAboutScreen, Lang.T("Close"), (Action)CloseInk);
                return;
            }
            ShowPalette();
        }
    }
}
