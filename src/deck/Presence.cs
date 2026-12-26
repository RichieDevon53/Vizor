using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Vizor.Deck
{
    // Is the user in a call, and are they at the computer? Windows is asked; nothing is recorded.
    static class Presence
    {
        [StructLayout(LayoutKind.Sequential)] struct Last { public uint Size, Tick; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref Last l);
        public static double Idle() { Last l = new Last { Size = 8 }; return GetLastInputInfo(ref l) ? unchecked((uint)Environment.TickCount - l.Tick) / 1000.0 : 0; }

        static readonly string[] Apps = { "teams", "zoom", "webex", "slack", "discord", "whatsapp", "skype", "chrome", "msedge", "firefox", "brave", "opera", "arc", "vivaldi", "gotomeeting" };
        // The entry Windows keeps per app: a package name, or a path with # for \.
        public static string App(string entry)
        {
            string exe = Path.GetFileNameWithoutExtension(entry.Split('#').Last()).ToLowerInvariant(), all = entry.Contains("#") ? exe : entry.ToLowerInvariant();
            return Apps.FirstOrDefault(a => a == "arc" ? all == a : all.Contains(a)) ?? "";
        }
        // Windows notes when each app opened and released the microphone. Released = 0 while it is held.
        // An app that crashed never releases, so it also has to be running. The recorder is not on the list.
        public static bool InCall()
        {
            try
            {
                using (RegistryKey mic = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone"))
                {
                    if (mic == null) return false;
                    if (Held(mic)) return true;
                    using (RegistryKey classic = mic.OpenSubKey("NonPackaged")) return classic != null && Held(classic);
                }
            }
            catch { return false; }
        }
        static bool Held(RegistryKey under)
        {
            foreach (string n in under.GetSubKeyNames())
            {
                string app = App(n); if (app == "") continue;
                using (RegistryKey k = under.OpenSubKey(n))
                {
                    object a = k.GetValue("LastUsedTimeStart"), b = k.GetValue("LastUsedTimeStop");
                    if (a == null || b == null || Convert.ToInt64(a) == 0 || Convert.ToInt64(b) != 0) continue;
                    if (Process.GetProcesses().Any(p => { using (p) return p.ProcessName.ToLowerInvariant().Contains(app); })) return true;
                }
            }
            return false;
        }
    }

    // Time away from the computer. Says so once, when the user is back.
    class Away
    {
        public const int Enough = 30 * 60;
        DateTime last = DateTime.MinValue, since = DateTime.MinValue;
        public Away(DateTime alive) { last = alive; }   // when Vizor was last running, so a shutdown counts too
        // Answers with the moment the user left, or MinValue.
        public DateTime Tick(DateTime now, double idle)
        {
            if (last != DateTime.MinValue && (now - last).TotalSeconds >= Enough && since == DateTime.MinValue) since = last;   // asleep or off
            if (idle >= Enough && since == DateTime.MinValue) since = now.AddSeconds(-idle);
            last = now; if (since == DateTime.MinValue || idle > 10) return DateTime.MinValue;
            DateTime left = since; since = DateTime.MinValue; return left;
        }
    }

    // V032: A notification the user can come back to. Restored approvals stay read-only; nothing is auto-approved.
    class HeldNotice
    {
        public string EventId = "", SessionId = "", Kind = "info", Title = "", Summary = "", Project = "";
        public DateTime CreatedAt = DateTime.MinValue;   // UTC
        public DateTime ExpiresAt = DateTime.MinValue;   // UTC, optional
        public bool Expired, RestoredFromDisk, Dismissed;

        internal static string Clean(string kind) { string k = (kind ?? "").Trim().ToLowerInvariant(); return k == "" ? "info" : k; }
        internal bool Approval { get { return Clean(Kind) == "approval"; } }
        // Prompts carry local times. Comparing those with UTC as they are would keep an approval alive for the whole offset.
        static DateTime Utc(DateTime t) { return t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : t; }
        internal bool Over(DateTime now) { return ExpiresAt != DateTime.MinValue && Utc(now) >= Utc(ExpiresAt); }

        public bool CanActAt(DateTime nowUtc)
        {
            if (Dismissed || Expired) return false;
            return !Approval || !RestoredFromDisk && !Over(nowUtc);
        }

        public string StatusLabel(DateTime nowUtc)
        {
            if (Dismissed) return "DISMISSED";
            if (Approval)
            {
                if (!CanActAt(nowUtc)) return "EXPIRED (read-only)";
                return "ACTIONABLE";
            }
            return "HELD";
        }
    }

    // V032: Durable held-notification inbox. Atomic saves; corrupt files are backed up, never deleted.
    class HeldInbox
    {
        public readonly List<HeldNotice> Items = new List<HeldNotice>();
        public bool CorruptRecovered;
        public string CorruptBackupPath = "";
        public volatile bool SaveFailed;   // the last save did not reach the disk; the cards are still in Items and the next save tries again
        public Action Changed;             // called after a background save finishes or fails, so the UI can refresh
        readonly string file;
        bool blind;               // the file holds something that was not read or kept yet, so it must not be written over

        const int SaveDelayMs = 250, LargeCount = 40, LargeChars = 8000;
        readonly object saveLock = new object(), writeLock = new object();
        Timer saveTimer;
        List<HeldNotice> pendingItems;
        int saveSeq, pendingSeq, writtenSeq;
        bool writing, dirty;
        long lastSyncTicks;

        public HeldInbox(string file)
        {
            this.file = file ?? "";
            if (this.file != "" && File.Exists(this.file)) blind = !Take();
        }

        // Reads the file into Items. False: it could not be read, or was corrupt and could not be set aside.
        bool Take()
        {
            List<HeldNotice> loaded = new List<HeldNotice>();
            try
            {
                Dictionary<string, object> root = J.Obj(File.ReadAllText(this.file, Encoding.UTF8));
                object rawItems = root == null ? null : J.Get(root, "items");
                if (root == null || rawItems == null || rawItems is string || rawItems is Dictionary<string, object> || !(rawItems is System.Collections.IEnumerable))
                    throw new FormatException("held inbox has no items list");
                foreach (object o in J.List(rawItems))
                {
                    if (!(o is Dictionary<string, object>)) continue;
                    HeldNotice n = new HeldNotice();
                    n.EventId = J.Str(o, "event_id");
                    if (string.IsNullOrWhiteSpace(n.EventId)) n.EventId = "restored-" + Guid.NewGuid().ToString("N");   // or it could never be dismissed
                    n.SessionId = J.Str(o, "session_id");
                    n.Kind = HeldNotice.Clean(J.Str(o, "kind"));
                    n.Title = J.Str(o, "title");
                    n.Summary = J.Str(o, "summary");
                    n.Project = J.Str(o, "project");
                    n.CreatedAt = ParseIso(J.Str(o, "created_at"));
                    n.ExpiresAt = ParseIso(J.Str(o, "expires_at"));
                    n.Expired = J.Yes(o, "expired");
                    n.RestoredFromDisk = J.Yes(o, "restored_from_disk");
                    n.Dismissed = J.Yes(o, "dismissed");
                    if (n.Kind == "approval") { n.RestoredFromDisk = true; n.Expired = true; }   // old approvals never revive
                    if (!loaded.Any(x => x.EventId == n.EventId)) loaded.Add(n);
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (Exception)
            {
                CorruptRecovered = true;
                try { CorruptBackupPath = Backup(file); return true; }
                catch { CorruptBackupPath = ""; return false; }
            }
            // Cards that came in while the file was locked stay behind the older ones; a dismissal on disk still counts.
            foreach (HeldNotice n in Items) { HeldNotice old = loaded.FirstOrDefault(x => x.EventId == n.EventId); if (old == null) continue; if (old.Dismissed) n.Dismissed = true; loaded.Remove(old); }
            Items.InsertRange(0, loaded);
            return true;
        }

        // Keeps every corrupt copy; the newest one lives at file + ".corrupt".
        internal static string Backup(string path)
        {
            string backup = path + ".corrupt";
            int n = 2;
            while (File.Exists(backup) || Directory.Exists(backup))
            {
                if (File.Exists(backup) && File.ReadAllBytes(backup).SequenceEqual(File.ReadAllBytes(path))) return backup;   // the same damage, seen again at the next start
                backup = path + ".corrupt." + n; n++; }
            File.Copy(path, backup, true);
            return backup;
        }

        static string Iso(DateTime t)
        {
            return t == DateTime.MinValue ? "" : t.ToString("o", CultureInfo.InvariantCulture);
        }

        static DateTime ParseIso(string s)
        {
            if (string.IsNullOrEmpty(s)) return DateTime.MinValue;
            DateTime t;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return t;
            return DateTime.MinValue;
        }

        static HeldNotice Copy(HeldNotice n)
        {
            return new HeldNotice
            {
                EventId = n.EventId, SessionId = n.SessionId, Kind = n.Kind,
                Title = n.Title, Summary = n.Summary, Project = n.Project,
                CreatedAt = n.CreatedAt, ExpiresAt = n.ExpiresAt,
                Expired = n.Expired, RestoredFromDisk = n.RestoredFromDisk, Dismissed = n.Dismissed
            };
        }
        List<HeldNotice> Snapshot()
        {
            List<HeldNotice> list = new List<HeldNotice>(Items.Count);
            foreach (HeldNotice n in Items) if (n != null) list.Add(Copy(n));
            return list;
        }
        // A locked or corrupt file is merged here, on the calling thread, before a background write would copy it.
        bool PrepareSave()
        {
            if (file == "") return false;
            if (!blind) return true;
            if (File.Exists(file) && !Take()) { SaveFailed = true; return false; }
            blind = false;
            return true;
        }
        bool Large()
        {
            if (Items.Count >= LargeCount) return true;
            int chars = 0;
            foreach (HeldNotice n in Items)
            {
                if (n == null) continue;
                chars += (n.EventId ?? "").Length + (n.SessionId ?? "").Length + (n.Kind ?? "").Length
                    + (n.Title ?? "").Length + (n.Summary ?? "").Length + (n.Project ?? "").Length;
                if (chars > LargeChars) return true;
            }
            return false;
        }
        void WriteSnapshot(List<HeldNotice> snap, int seq)
        {
            bool ok = false; Exception fail = null;
            lock (writeLock)
            {
                if (seq < writtenSeq) return;   // a newer snapshot already reached the disk
                try
                {
                    List<object> list = new List<object>();
                    foreach (HeldNotice n in snap)
                    {
                        Dictionary<string, object> d = new Dictionary<string, object>();
                        d["event_id"] = n.EventId; d["session_id"] = n.SessionId; d["kind"] = n.Kind;
                        d["title"] = n.Title; d["summary"] = n.Summary; d["project"] = n.Project;
                        d["created_at"] = Iso(n.CreatedAt); d["expires_at"] = Iso(n.ExpiresAt);
                        d["expired"] = n.Expired; d["restored_from_disk"] = n.RestoredFromDisk; d["dismissed"] = n.Dismissed;
                        list.Add(d);
                    }
                    Dictionary<string, object> root = new Dictionary<string, object>();
                    root["items"] = list;
                    Disk.Write(Path.GetFullPath(file), J.Text(root));
                    writtenSeq = seq;
                    ok = true;
                }
                catch (Exception e) { fail = e; }
            }
            bool before;
            lock (saveLock)
            {
                before = SaveFailed;
                SaveFailed = !ok;
                if (ok && seq == saveSeq) dirty = false;
            }
            if (fail != null) Log.Write("held inbox: " + fail.GetType().Name);
            if (!ok || before)
            {
                Action c = Changed;
                if (c != null) try { c(); } catch { }
            }
        }
        void QueueSavePrepared()
        {
            List<HeldNotice> snap = Snapshot();
            lock (saveLock)
            {
                pendingSeq = ++saveSeq;
                pendingItems = snap;
                dirty = true;
                if (saveTimer == null) saveTimer = new Timer(OnSaveTimer, null, SaveDelayMs, Timeout.Infinite);
                else saveTimer.Change(SaveDelayMs, Timeout.Infinite);
            }
        }
        void SaveNowPrepared()
        {
            List<HeldNotice> snap = Snapshot();
            int seq;
            lock (saveLock)
            {
                seq = ++saveSeq;
                pendingItems = null; pendingSeq = 0;
                dirty = true;
                if (saveTimer != null) saveTimer.Change(Timeout.Infinite, Timeout.Infinite);
            }
            WriteSnapshot(snap, seq);
            lock (saveLock) lastSyncTicks = Environment.TickCount;
        }
        void OnSaveTimer(object state)
        {
            lock (saveLock)
            {
                if (writing) return;   // the active writer will pick up anything queued meanwhile
                writing = true;
            }
            while (true)
            {
                List<HeldNotice> snap; int seq;
                lock (saveLock)
                {
                    if (pendingItems == null)
                    {
                        writing = false; Monitor.PulseAll(saveLock);
                        return;
                    }
                    snap = pendingItems; pendingItems = null;
                    seq = pendingSeq; pendingSeq = 0;
                }
                WriteSnapshot(snap, seq);
            }
        }
        void SaveBySize()
        {
            if (file == "") return;
            if (!PrepareSave()) return;
            if (Large()) QueueSavePrepared(); else SaveNowPrepared();
        }
        void SaveAfterAdd()
        {
            if (file == "") return;
            if (!PrepareSave()) return;
            if (Large()) QueueSavePrepared(); else SaveNowPrepared();
        }

        public void Save()
        {
            if (file == "") return;
            if (!PrepareSave()) return;
            SaveNowPrepared();
        }
        // Writes anything still waiting (on exit), waiting for an in-flight background write first.
        public void Flush()
        {
            if (file == "") return;
            bool need;
            lock (saveLock)
            {
                if (saveTimer != null) saveTimer.Change(Timeout.Infinite, Timeout.Infinite);
                need = dirty || pendingItems != null || writing || SaveFailed;
            }
            if (!need) return;
            if (!PrepareSave()) return;
            List<HeldNotice> snap = Snapshot();
            int seq;
            lock (saveLock)
            {
                while (writing) Monitor.Wait(saveLock);
                seq = ++saveSeq;
                pendingItems = null; pendingSeq = 0;
                dirty = true;
            }
            WriteSnapshot(snap, seq);
            lock (saveLock) lastSyncTicks = Environment.TickCount;
        }

        public bool Add(HeldNotice notice, DateTime nowUtc)
        {
            if (notice == null || string.IsNullOrWhiteSpace(notice.EventId)) return false;
            notice.Kind = HeldNotice.Clean(notice.Kind);
            HeldNotice had = Items.FirstOrDefault(n => n.EventId == notice.EventId);
            if (had != null)
            {
                // After a restart the gateway sends an approval it still waits for again, under the same id. That one is live; the copy from disk is not.
                bool sentAgain = had.Kind == "approval" && (had.RestoredFromDisk || had.Expired) && !had.Dismissed && notice.Kind == "approval" && notice.CanActAt(nowUtc);
                if (!sentAgain) return false;
                Items.Remove(had);
            }
            if (notice.CreatedAt == DateTime.MinValue) notice.CreatedAt = nowUtc;
            if (notice.Kind == "approval" && notice.Over(nowUtc)) notice.Expired = true;
            Items.Add(notice);
            SaveAfterAdd();
            return true;
        }

        public int ExpireStale(DateTime nowUtc)
        {
            int changed = 0;
            foreach (HeldNotice n in Items)
            {
                if (!n.Approval || n.Expired) continue;
                if (n.Over(nowUtc)) { n.Expired = true; changed++; }
            }
            // A dismissed notice is only kept so the same event cannot come back; after a month none does.
            int old = Items.RemoveAll(n => n.Dismissed && n.CreatedAt < nowUtc.AddDays(-30));
            if (changed + old > 0) SaveBySize();
            return changed;
        }

        public bool Dismiss(string eventId)
        {
            if (string.IsNullOrEmpty(eventId)) return false;
            foreach (HeldNotice n in Items)
            {
                if (n.EventId != eventId) continue;
                if (!n.Dismissed) { n.Dismissed = true; n.Summary = ""; SaveBySize(); }
                return true;
            }
            return false;
        }

        public List<HeldNotice> Active(DateTime nowUtc)
        {
            List<HeldNotice> r = new List<HeldNotice>();
            foreach (HeldNotice n in Items)
            {
                if (n.Dismissed) continue;
                if (n.Approval && !n.CanActAt(nowUtc)) continue;
                r.Add(n);
            }
            return r;
        }

        public List<HeldNotice> ExpiredApprovals(DateTime nowUtc)
        {
            List<HeldNotice> r = new List<HeldNotice>();
            foreach (HeldNotice n in Items)
            {
                if (n.Dismissed || !n.Approval || n.CanActAt(nowUtc)) continue;
                r.Add(n);
            }
            return r;
        }
    }

    // V033: Per-project notification toggles and quiet hours. Approvals are always shown and never auto-approved.
    class ProjectRule
    {
        public string Project = "";
        public bool ShowDone = true, ShowFailed = true, ShowQuestion = true, Sound = true, QuietEnabled = false;
        public int QuietStartMinute = 22 * 60, QuietEndMinute = 8 * 60, UtcOffsetMinutes = 0;
    }

    class NotificationDecision
    {
        public bool ShowCard, PlaySound, HoldForLater, AutoApprove;
        public string Reason = "";
    }

    class NotificationRules
    {
        readonly Dictionary<string, ProjectRule> rules = new Dictionary<string, ProjectRule>();

        public static string NormalizeProject(string path)
        {
            if (path == null) return "";
            string p = path.Trim().Replace('\\', '/').TrimEnd('/');
            return p.ToLowerInvariant();
        }

        static ProjectRule Copy(ProjectRule r)
        {
            ProjectRule c = new ProjectRule();
            c.Project = r.Project; c.ShowDone = r.ShowDone; c.ShowFailed = r.ShowFailed; c.ShowQuestion = r.ShowQuestion;
            c.Sound = r.Sound; c.QuietEnabled = r.QuietEnabled;
            c.QuietStartMinute = r.QuietStartMinute; c.QuietEndMinute = r.QuietEndMinute; c.UtcOffsetMinutes = r.UtcOffsetMinutes;
            return c;
        }

        public void SetRule(ProjectRule rule)
        {
            if (rule == null) return;
            string key = NormalizeProject(rule.Project);
            ProjectRule c = Copy(rule);
            c.Project = key;
            rules[key] = c;
        }

        public ProjectRule GetRule(string project)
        {
            string key = NormalizeProject(project);
            ProjectRule r;
            if (rules.TryGetValue(key, out r)) return Copy(r);
            return new ProjectRule { Project = key };
        }

        public static bool IsQuietTime(ProjectRule rule, DateTimeOffset now)
        {
            if (rule == null || !rule.QuietEnabled || rule.QuietStartMinute == rule.QuietEndMinute) return false;
            DateTimeOffset local = Math.Abs((long)rule.UtcOffsetMinutes) > 14 * 60 ? now.ToLocalTime() : now.ToOffset(TimeSpan.FromMinutes(rule.UtcOffsetMinutes));   // no such zone: go by this computer
            int min = local.Hour * 60 + local.Minute;
            int start = rule.QuietStartMinute, end = rule.QuietEndMinute;
            if (start < end) return min >= start && min < end;
            return min >= start || min < end;
        }

        public NotificationDecision Evaluate(string project, string kind, DateTimeOffset now)
        {
            ProjectRule rule = GetRule(project);
            kind = HeldNotice.Clean(kind); if (kind == "clarify" || kind == "other") kind = "question";   // how Hermes names them, see Prompt.Kind
            bool quiet = IsQuietTime(rule, now);
            NotificationDecision d = new NotificationDecision();
            d.AutoApprove = false;
            if (kind == "approval")
            {
                // Approvals are never hidden and never approved on the user's behalf.
                d.ShowCard = true; d.HoldForLater = false; d.AutoApprove = false;
                d.PlaySound = rule.Sound && !quiet;
                d.Reason = quiet ? "Approval always visible during quiet hours" : "Approval always visible";
                return d;
            }
            if (kind == "failed")
            {
                if (!rule.ShowFailed) { d.ShowCard = false; d.HoldForLater = true; d.PlaySound = false; d.Reason = "Failure held by project rule"; }
                else if (quiet) { d.ShowCard = false; d.HoldForLater = true; d.PlaySound = false; d.Reason = "Held during quiet hours"; }
                else { d.ShowCard = true; d.HoldForLater = false; d.PlaySound = rule.Sound; d.Reason = "Shown"; }
                return d;
            }
            if (kind == "done")
            {
                if (!rule.ShowDone) { d.ShowCard = false; d.HoldForLater = false; d.PlaySound = false; d.Reason = "Done hidden by project rule"; }
                else if (quiet) { d.ShowCard = false; d.HoldForLater = true; d.PlaySound = false; d.Reason = "Held during quiet hours"; }
                else { d.ShowCard = true; d.HoldForLater = false; d.PlaySound = rule.Sound; d.Reason = "Shown"; }
                return d;
            }
            if (kind == "question")
            {
                if (!rule.ShowQuestion) { d.ShowCard = false; d.HoldForLater = true; d.PlaySound = false; d.Reason = "Question held by project rule"; }
                else if (quiet) { d.ShowCard = false; d.HoldForLater = true; d.PlaySound = false; d.Reason = "Held during quiet hours"; }
                else { d.ShowCard = true; d.HoldForLater = false; d.PlaySound = rule.Sound; d.Reason = "Shown"; }
                return d;
            }
            d.ShowCard = !quiet; d.HoldForLater = quiet; d.PlaySound = rule.Sound && !quiet;
            d.Reason = quiet ? "Held during quiet hours" : "Shown";
            return d;
        }

        static bool Bool(object o, string key, bool fallback)
        {
            object v = J.Get(o, key);
            return v is bool ? (bool)v : fallback;
        }

        static int Int(object o, string key, int fallback)
        {
            object v = J.Get(o, key);
            if (!(v is int || v is long || v is double || v is decimal)) return fallback;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        public bool Save(string file)
        {
            if (string.IsNullOrEmpty(file)) return false;
            try
            {
                if (blind == file && File.Exists(file))
                {
                    // It was locked when it was loaded: keep the rules in it that were not changed since.
                    Dictionary<string, ProjectRule> had = null; try { had = Read(file); } catch (IOException) { throw; } catch (UnauthorizedAccessException) { throw; } catch { HeldInbox.Backup(file); }
                    if (had != null) foreach (KeyValuePair<string, ProjectRule> kv in had) if (!rules.ContainsKey(kv.Key)) rules[kv.Key] = kv.Value;
                }
                blind = "";
                List<object> list = new List<object>();
                foreach (KeyValuePair<string, ProjectRule> kv in rules)
                {
                    ProjectRule r = kv.Value;
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["project"] = kv.Key;
                    d["show_done"] = r.ShowDone; d["show_failed"] = r.ShowFailed; d["show_question"] = r.ShowQuestion;
                    d["sound"] = r.Sound; d["quiet_enabled"] = r.QuietEnabled;
                    d["quiet_start_minute"] = r.QuietStartMinute; d["quiet_end_minute"] = r.QuietEndMinute;
                    d["utc_offset_minutes"] = r.UtcOffsetMinutes;
                    list.Add(d);
                }
                Dictionary<string, object> root = new Dictionary<string, object>();
                root["rules"] = list;
                Disk.Write(Path.GetFullPath(file), J.Text(root));
                return true;
            }
            catch (Exception e) { Log.Write("notification rules: " + e.GetType().Name); return false; }
        }

        string blind = "";   // a rules file that is there but could not be read or set aside
        static Dictionary<string, ProjectRule> Read(string file)
        {
            Dictionary<string, object> root = J.Obj(File.ReadAllText(file, Encoding.UTF8));
            object rawRules = root == null ? null : J.Get(root, "rules");
            if (root == null || rawRules == null || rawRules is string || rawRules is Dictionary<string, object> || !(rawRules is System.Collections.IEnumerable))
                throw new FormatException("notification rules list missing");
            Dictionary<string, ProjectRule> loaded = new Dictionary<string, ProjectRule>();
            foreach (object o in J.List(rawRules))
            {
                if (!(o is Dictionary<string, object>)) continue;
                ProjectRule r = new ProjectRule();
                r.Project = NormalizeProject(J.Str(o, "project"));
                r.ShowDone = Bool(o, "show_done", true);
                r.ShowFailed = Bool(o, "show_failed", true);
                r.ShowQuestion = Bool(o, "show_question", true);
                r.Sound = Bool(o, "sound", true);
                r.QuietEnabled = Bool(o, "quiet_enabled", false);
                r.QuietStartMinute = Int(o, "quiet_start_minute", 22 * 60);
                r.QuietEndMinute = Int(o, "quiet_end_minute", 8 * 60);
                r.UtcOffsetMinutes = Int(o, "utc_offset_minutes", 0);
                loaded[r.Project] = r;
            }
            return loaded;
        }

        public bool Load(string file)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return false;
            try
            {
                Dictionary<string, ProjectRule> loaded = Read(file);
                rules.Clear();
                foreach (KeyValuePair<string, ProjectRule> kv in loaded) rules[kv.Key] = kv.Value;
                blind = "";
                return true;
            }
            catch (Exception e)
            {
                blind = file;
                if (!(e is IOException || e is UnauthorizedAccessException)) try { HeldInbox.Backup(file); blind = ""; } catch { }
                return false;
            }
        }
    }
}
