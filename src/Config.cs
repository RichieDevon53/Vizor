using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Vizor
{
    public class AppConfig
    {
        public string provider { get; set; }        // see Providers; the four fields below belong to it
        public Dictionary<string, ProviderSettings> others { get; set; } // providers not in use right now
        public string shortcut { get; set; }
        public string screenShortcut { get; set; }
        public string hermesShortcut { get; set; }
        public string model { get; set; }
        public string screenModel { get; set; }
        public string jevModel { get; set; }
        public bool jevFocus { get; set; }
        public bool pointing { get; set; }         // circle things on screen
        public string baseUrl { get; set; }
        public string apiKey { get; set; }
        public bool startAtLogin { get; set; }
        public int maxHistory { get; set; }
        public string language { get; set; }       // en | id
        public int answerSeconds { get; set; }     // -1 = by length, 0 = stay until closed
        public string answerSide { get; set; }     // right | left
        public string textSize { get; set; }       // small | normal | large
        public string theme { get; set; }          // see Theme.Skins
        public string motion { get; set; }         // normal | fast | off
        public string sessionFolder { get; set; }  // last folder a one-shot answer was promoted into (V027)

        public AppConfig()
        {
            provider = Providers.Go;
            others = new Dictionary<string, ProviderSettings>();
            shortcut = "CommandOrControl+Alt+Space";
            screenShortcut = "CommandOrControl+Alt+M";
            hermesShortcut = "CommandOrControl+Alt+H";
            model = "deepseek-v4.1-flash";
            screenModel = "muse-ember-1.1";
            jevModel = "jev-1.14";
            jevFocus = true;
            pointing = true;
            baseUrl = "https://opencode.ai/zen/go/v1";
            apiKey = "";
            startAtLogin = false;
            maxHistory = 60;
            language = "en";
            answerSeconds = -1;
            answerSide = "right";
            textSize = "normal";
            theme = "oblivion";
            motion = "normal";
            sessionFolder = "";
        }

        public Provider Info() { return Providers.Get(provider); }

        public AppConfig Clone() { return ConfigStore.Json.Deserialize<AppConfig>(ConfigStore.Json.Serialize(this)); }

        /* Puts the current provider's settings aside and brings back the other one's. */
        public void Use(string id)
        {
            if (id == provider) return;
            others[provider] = new ProviderSettings { baseUrl = baseUrl, apiKey = apiKey, model = model, screenModel = screenModel };
            Provider p = Providers.Get(id);
            ProviderSettings s;
            if (!others.TryGetValue(p.Id, out s) || s == null) s = new ProviderSettings();
            others.Remove(p.Id);
            provider = p.Id;
            baseUrl = p.Id == Providers.Custom && !string.IsNullOrEmpty(s.baseUrl) ? s.baseUrl : p.BaseUrl;
            apiKey = s.apiKey ?? "";
            model = string.IsNullOrEmpty(s.model) ? p.Model : s.model;
            screenModel = string.IsNullOrEmpty(s.screenModel) ? p.ScreenModel : s.screenModel;
        }

        public AppConfig For(string id) { AppConfig c = Clone(); c.Use(id); return c; }

        public void TakeProvider(AppConfig from)
        {
            AppConfig c = from.Clone();
            provider = c.provider; others = c.others; baseUrl = c.baseUrl; apiKey = c.apiKey; model = c.model; screenModel = c.screenModel;
        }
    }

    public class HistoryEntry
    {
        public string id { get; set; }
        public long ts { get; set; }
        public string query { get; set; }
        public string choice { get; set; }
        public string mode { get; set; }
        public string routeMode { get; set; }
        public string label { get; set; }
        public string model { get; set; }
        public string answer { get; set; }
        public long ms { get; set; }
    }

    /* V026: one reusable question pattern. Placeholders are written {name}. */
    public class PromptSnippet
    {
        public string id { get; set; }
        public string name { get; set; }
        public string pattern { get; set; }
        public long updated { get; set; }
    }

    /* Placeholder parsing and rendering. Values are inserted verbatim and never re-scanned,
       so quotes, braces, backslashes, dollars and markup stay literal. {{ and }} are literal braces. */
    public static class Snippets
    {
        public static List<string> Placeholders(string pattern)
        {
            List<string> names = new List<string>();
            if (string.IsNullOrEmpty(pattern)) return names;
            int i = 0;
            while (i < pattern.Length)
            {
                char c = pattern[i];
                if (c == '{')
                {
                    if (i + 1 < pattern.Length && pattern[i + 1] == '{') { i += 2; continue; }
                    int close = pattern.IndexOf('}', i + 1);
                    if (close > i + 1)
                    {
                        string name = pattern.Substring(i + 1, close - i - 1).Trim();
                        if (IsPlaceholderName(name))
                        {
                            if (!names.Contains(name)) names.Add(name);
                            i = close + 1;
                            continue;
                        }
                    }
                }
                i++;
            }
            return names;
        }

        static bool IsPlaceholderName(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 40) return false;
            if (s[0] == ' ' || s[s.Length - 1] == ' ') return false;
            foreach (char c in s)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == ' ';
                if (!ok) return false;
            }
            return true;
        }

        public static string Render(string pattern, Dictionary<string, string> values)
        {
            List<string> missing;
            return Render(pattern, values, out missing);
        }

        public static string Render(string pattern, Dictionary<string, string> values, out List<string> missing)
        {
            missing = new List<string>();
            if (string.IsNullOrEmpty(pattern)) return "";
            StringBuilder sb = new StringBuilder();
            int i = 0;
            while (i < pattern.Length)
            {
                char c = pattern[i];
                if (c == '{')
                {
                    if (i + 1 < pattern.Length && pattern[i + 1] == '{') { sb.Append('{'); i += 2; continue; }
                    int close = pattern.IndexOf('}', i + 1);
                    if (close > i + 1)
                    {
                        string name = pattern.Substring(i + 1, close - i - 1).Trim();
                        if (IsPlaceholderName(name))
                        {
                            string v = null;
                            if (values != null) values.TryGetValue(name, out v);
                            if (v != null && v.Trim().Length > 0) sb.Append(v);
                            else
                            {
                                if (!missing.Contains(name)) missing.Add(name);
                                sb.Append('{').Append(name).Append('}');
                            }
                            i = close + 1;
                            continue;
                        }
                    }
                    sb.Append('{');
                    i++;
                    continue;
                }
                if (c == '}' && i + 1 < pattern.Length && pattern[i + 1] == '}')
                {
                    sb.Append('}');
                    i += 2;
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }
    }

    public class ModelInfo
    {
        public string id { get; set; }
        public string name { get; set; }
        public string description { get; set; }
        public bool free { get; set; }
        public bool? images { get; set; } // null when the server does not say

        const int Many = 40;

        /* Some servers list hundreds of models: show the free ones until something is typed. */
        public static List<ModelInfo> Shortlist(List<ModelInfo> all, string typed)
        {
            List<ModelInfo> list = new List<ModelInfo>();
            foreach (ModelInfo m in all)
                if (typed.Length > 0 ? (m.id + " " + m.name).IndexOf(typed, StringComparison.OrdinalIgnoreCase) >= 0 : all.Count <= Many || m.free) list.Add(m);
            if (list.Count > Many) list.RemoveRange(Many, list.Count - Many);
            return list;
        }

        public string Title()
        {
            return (name != null && name != id ? name + "  \u00b7  " + id : id) + (free && (name ?? "").IndexOf("free", StringComparison.OrdinalIgnoreCase) < 0 ? "  \u00b7  " + Lang.T("Free") : "");
        }
    }

    public static class ConfigStore
    {
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        public static string DataDir;
        public static string LastConfigBackup = "", LastConfigError = "";
        public static string LastHistoryBackup = "", LastHistoryError = "";

        /* Keeps the exact bytes of a damaged file next to it before anything can overwrite it. */
        static string BackupCorruptFile(string file)
        {
            try
            {
                if (!File.Exists(file)) return "";
                Directory.CreateDirectory(DataDir);
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture);
                string backup = file + ".corrupt-" + stamp + ".bak";
                int n = 1;
                while (File.Exists(backup))
                {
                    backup = file + ".corrupt-" + stamp + "-" + n + ".bak";
                    n++;
                }
                File.Copy(file, backup, false);
                return backup;
            }
            catch { return ""; }
        }

        static void ReplaceStoreFile(string tmp, string file)
        {
            try { File.Replace(tmp, file, null); }
            catch
            {
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
        }

        /* A file that is there but could not be read (a scanner or backup holds it): what is in memory is then not
           what is on disk, so its bytes are copied aside before anything is written over them. */
        static readonly HashSet<string> unread = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static string ReadStore(string file)
        {
            for (int i = 0; ; i++)
                try { return File.ReadAllText(file, Encoding.UTF8); }
                catch (Exception e)
                {
                    if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                    if (i == 4) { unread.Add(file); throw; }
                    System.Threading.Thread.Sleep(40);
                }
        }

        static void KeepUnread(string file)
        {
            if (!unread.Contains(file)) return;
            if (File.Exists(file) && BackupCorruptFile(file).Length == 0) throw new IOException("The earlier file is still in use.");
            unread.Remove(file);
        }

        static ConfigStore()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            DataDir = Path.Combine(root, "vizor");
            // Vizor used to be Inky, and Jev Palette before that: bring settings and history along, leave the originals.
            try
            {
                foreach (string name in new string[] { "inky", "jev-palette" })
                {
                    string before = Path.Combine(root, name);
                    if (Directory.Exists(DataDir) || !Directory.Exists(before)) continue;
                    Directory.CreateDirectory(DataDir);
                    foreach (string file in Directory.GetFiles(before, "*.json")) File.Copy(file, Path.Combine(DataDir, Path.GetFileName(file)));
                }
            }
            catch { }
        }

        public static List<ModelInfo> FallbackModels()
        {
            List<ModelInfo> list = new List<ModelInfo>();
            list.Add(new ModelInfo { id = "deepseek-v4.1-flash", name = "DeepSeek V4.1 Flash 1214", description = "Fast default" });
            list.Add(new ModelInfo { id = "muse-ember-1.1", name = "Muse Ember 1.1", description = "Fast vision model" });
            list.Add(new ModelInfo { id = "deepseek-v4-pro", name = "DeepSeek V4 Pro", description = "Flagship DeepSeek" });
            list.Add(new ModelInfo { id = "qwen3.8-flash", name = "Qwen 3.8 Flash", description = "Fast general model" });
            list.Add(new ModelInfo { id = "glm-5.3-flash", name = "GLM 5.3 Flash", description = "Fast general model" });
            list.Add(new ModelInfo { id = "gpt-6-luna", name = "GPT-6 Luna", description = "Fast reasoning model" });
            return list;
        }

        public static AppConfig LoadConfig()
        {
            AppConfig cfg = new AppConfig();
            LastConfigBackup = "";
            LastConfigError = "";
            string file = Path.Combine(DataDir, "config.json");
            try
            {
                if (File.Exists(file))
                {
                    string raw = ReadStore(file);
                    AppConfig loaded = null;
                    try { loaded = Json.Deserialize<AppConfig>(raw); }
                    catch (Exception ex) { LastConfigError = ex.Message; }
                    if (loaded == null)
                    {
                        LastConfigBackup = BackupCorruptFile(file);
                        return cfg;
                    }
                    // Before providers existed there was only an address.
                    cfg.provider = raw.Contains("\"provider\"") ? Providers.Get(loaded.provider).Id
                        : NormalAddress(loaded.baseUrl) == Providers.Get(Providers.Go).BaseUrl ? Providers.Go : Providers.Custom;
                    if (loaded.others != null)
                        foreach (KeyValuePair<string, ProviderSettings> o in loaded.others)
                            if (o.Value != null) { o.Value.apiKey = Vault.Open(o.Value.apiKey); cfg.others[o.Key] = o.Value; }
                    if (!string.IsNullOrEmpty(loaded.shortcut)) cfg.shortcut = loaded.shortcut;
                    if (!string.IsNullOrEmpty(loaded.screenShortcut)) cfg.screenShortcut = loaded.screenShortcut;
                    if (!string.IsNullOrEmpty(loaded.hermesShortcut)) cfg.hermesShortcut = loaded.hermesShortcut;
                    cfg.model = string.IsNullOrEmpty(loaded.model) ? cfg.Info().Model : loaded.model;
                    cfg.screenModel = string.IsNullOrEmpty(loaded.screenModel) ? cfg.Info().ScreenModel : loaded.screenModel == "muse-ember-1.1-free" ? "muse-ember-1.1" : loaded.screenModel; // retired id
                    if (!string.IsNullOrEmpty(loaded.jevModel)) cfg.jevModel = loaded.jevModel;
                    cfg.baseUrl = cfg.provider == Providers.Custom && !string.IsNullOrEmpty(loaded.baseUrl) ? loaded.baseUrl : cfg.Info().BaseUrl;
                    cfg.jevFocus = loaded.jevFocus;
                    cfg.pointing = loaded.pointing;
                    cfg.startAtLogin = loaded.startAtLogin;
                    cfg.apiKey = Vault.Open(loaded.apiKey);
                    cfg.language = loaded.language == "id" ? "id" : "en";
                    cfg.answerSeconds = Math.Max(-1, loaded.answerSeconds);
                    cfg.answerSide = loaded.answerSide == "left" ? "left" : "right";
                    cfg.textSize = loaded.textSize ?? "normal";
                    cfg.theme = loaded.theme ?? "oblivion";
                    cfg.motion = loaded.motion ?? "normal";
                    if (!string.IsNullOrEmpty(loaded.sessionFolder)) cfg.sessionFolder = loaded.sessionFolder;
                    if (loaded.maxHistory > 0) cfg.maxHistory = loaded.maxHistory;
                }
            }
            catch (Exception ex) { LastConfigError = ex.Message; }
            return cfg;
        }

        static bool ConfigJsonValid(string file)
        {
            try { return Json.Deserialize<AppConfig>(File.ReadAllText(file, Encoding.UTF8)) != null; }
            catch { return false; }
        }

        public static void SaveConfig(AppConfig cfg)
        {
            string file = Path.Combine(DataDir, "config.json");
            string tmp = file + ".tmp";
            try
            {
                Directory.CreateDirectory(DataDir);
                KeepUnread(file);
                AppConfig sealedCfg = cfg.Clone();
                sealedCfg.apiKey = Vault.Seal(sealedCfg.apiKey);
                foreach (ProviderSettings o in sealedCfg.others.Values) o.apiKey = Vault.Seal(o.apiKey);
                File.WriteAllText(tmp, Json.Serialize(sealedCfg), new UTF8Encoding(false));
                if (File.Exists(file))
                {
                    if (!ConfigJsonValid(file)) LastConfigBackup = BackupCorruptFile(file);
                    ReplaceStoreFile(tmp, file);
                }
                else File.Move(tmp, file);
                LastConfigError = "";
            }
            catch (Exception ex)
            {
                LastConfigError = ex.Message;
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        static string NormalAddress(string url) { return string.IsNullOrEmpty(url) ? Providers.Get(Providers.Go).BaseUrl : url.Trim().TrimEnd('/'); }

        /* A key typed for one server must not follow the address to another one. */
        public static bool SameHost(string a, string b)
        {
            Uri x, y;
            return Uri.TryCreate(a ?? "", UriKind.Absolute, out x) && Uri.TryCreate(b ?? "", UriKind.Absolute, out y) && x.Scheme == y.Scheme && x.Authority == y.Authority;
        }

        public static bool HasKey(AppConfig cfg)
        {
            string key, source;
            ResolveApiKey(cfg, out key, out source);
            return key.Length > 0;
        }

        public static bool IsOpenCode(string baseUrl)
        {
            Uri u;
            return Uri.TryCreate(baseUrl ?? "", UriKind.Absolute, out u) && u.Scheme == "https" && (u.Host == "opencode.ai" || u.Host.EndsWith(".opencode.ai"));
        }

        public static void ResolveApiKey(AppConfig cfg, out string key, out string source)
        {
            key = "";
            source = "none";
            if (!string.IsNullOrEmpty(cfg.apiKey) && cfg.apiKey.Trim().Length > 0)
            {
                key = cfg.apiKey.Trim();
                source = "config";
                return;
            }
            // The OpenCode login must never be sent to another provider.
            if (!IsOpenCode(cfg.baseUrl) || (cfg.provider != Providers.Go && cfg.provider != Providers.Zen)) return;
            string login = cfg.provider == Providers.Go ? "opencode-go" : "opencode";
            // Prefer the key used by the OpenCode CLI login; a stale shell env var must not shadow it.
            try
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string file = Path.Combine(home, ".local", "share", "opencode", "auth.json");
                if (File.Exists(file))
                {
                    Dictionary<string, object> auth = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(file, Encoding.UTF8));
                    if (auth != null && auth.ContainsKey(login))
                    {
                        Dictionary<string, object> entry = auth[login] as Dictionary<string, object>;
                        if (entry != null && entry.ContainsKey("key") && entry["key"] is string)
                        {
                            string k = ((string)entry["key"]).Trim();
                            if (k.Length > 0) { key = k; source = "opencode-auth"; return; }
                        }
                    }
                }
            }
            catch { }
            string env = Environment.GetEnvironmentVariable("OPENCODE_API_KEY");
            if (!string.IsNullOrEmpty(env) && env.Trim().Length > 0)
            {
                key = env.Trim();
                source = "env";
            }
        }

        public static List<HistoryEntry> LoadHistory()
        {
            LastHistoryBackup = "";
            LastHistoryError = "";
            string file = Path.Combine(DataDir, "history.json");
            try
            {
                if (!File.Exists(file)) return new List<HistoryEntry>();
                string raw = ReadStore(file);
                List<HistoryEntry> list = null;
                try { list = Json.Deserialize<List<HistoryEntry>>(raw); }
                catch (Exception ex) { LastHistoryError = ex.Message; }
                if (list == null)
                {
                    if (raw.Trim().Length > 0) LastHistoryBackup = BackupCorruptFile(file);
                    return new List<HistoryEntry>();
                }
                list.RemoveAll(delegate(HistoryEntry h) { return h == null; }); // a hand-damaged row must not crash the palette
                return list;
            }
            catch (Exception ex) { LastHistoryError = ex.Message; return new List<HistoryEntry>(); }
        }

        static bool HistoryJsonValid(string file)
        {
            try { return Json.Deserialize<List<HistoryEntry>>(File.ReadAllText(file, Encoding.UTF8)) != null; }
            catch { return false; }
        }

        public static void SaveHistory(List<HistoryEntry> list, int max)
        {
            string file = Path.Combine(DataDir, "history.json");
            string tmp = file + ".tmp";
            try
            {
                Directory.CreateDirectory(DataDir);
                KeepUnread(file);
                if (list.Count > max) list.RemoveRange(max, list.Count - max);
                File.WriteAllText(tmp, Json.Serialize(list), new UTF8Encoding(false));
                if (File.Exists(file))
                {
                    if (!HistoryJsonValid(file)) LastHistoryBackup = BackupCorruptFile(file);
                    ReplaceStoreFile(tmp, file);
                }
                else File.Move(tmp, file);
                LastHistoryError = "";
            }
            catch (Exception ex)
            {
                LastHistoryError = ex.Message;
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        static string ModelFile(string provider) { return Path.Combine(DataDir, provider == Providers.Go ? "models.json" : "models-" + provider + ".json"); }

        public static List<ModelInfo> LoadModelCache(string provider)
        {
            try
            {
                string file = ModelFile(provider);
                if (File.Exists(file))
                {
                    List<ModelInfo> list = Json.Deserialize<List<ModelInfo>>(File.ReadAllText(file, Encoding.UTF8));
                    if (list != null && list.Count > 0) return list;
                }
            }
            catch { }
            if (provider == Providers.Go) return FallbackModels();
            List<ModelInfo> start = new List<ModelInfo>();
            Provider p = Providers.Get(provider);
            if (p.Model.Length > 0) start.Add(new ModelInfo { id = p.Model, name = p.Model, free = p.Model.EndsWith(":free") });
            if (p.ScreenModel != p.Model) start.Add(new ModelInfo { id = p.ScreenModel, name = p.ScreenModel });
            return start;
        }

        public static void SaveModelCache(string provider, List<ModelInfo> models)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllText(ModelFile(provider), Json.Serialize(models), new UTF8Encoding(false));
            }
            catch { }
        }

        /* ------------------------- snippet store (V026) ------------------------- */

        public static string LastSnippetBackup = "";
        public static string LastSnippetError = "";
        static string lastCorruptSnippetRaw = "";

        static string SnippetFile() { return Path.Combine(DataDir, "snippets.json"); }

        static bool SnippetJsonValid(string raw)
        {
            try { return Json.Deserialize<List<PromptSnippet>>(raw) != null; }
            catch { return false; }
        }

        static void BackupCorruptSnippets(string file, string raw)
        {
            try
            {
                if (LastSnippetBackup.Length > 0 && lastCorruptSnippetRaw == raw && File.Exists(LastSnippetBackup)) return;
                Directory.CreateDirectory(DataDir);
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture);
                string backup = Path.Combine(DataDir, "snippets.json.corrupt-" + stamp + ".bak");
                int n = 1;
                while (File.Exists(backup))
                {
                    backup = Path.Combine(DataDir, "snippets.json.corrupt-" + stamp + "-" + n + ".bak");
                    n++;
                }
                File.Copy(file, backup, false);
                LastSnippetBackup = backup;
                lastCorruptSnippetRaw = raw ?? "";
            }
            catch { }
        }

        public static List<PromptSnippet> LoadSnippets()
        {
            LastSnippetBackup = "";
            LastSnippetError = "";
            lastCorruptSnippetRaw = "";
            List<PromptSnippet> result = new List<PromptSnippet>();
            string file = SnippetFile();
            if (!File.Exists(file)) return result;
            try
            {
                string raw = ReadStore(file);
                List<PromptSnippet> list = Json.Deserialize<List<PromptSnippet>>(raw);
                if (list == null) throw new FormatException("snippets.json is not a list");
                foreach (PromptSnippet s in list)
                {
                    if (s == null || s.pattern == null) continue;
                    if (s.name == null) s.name = "";
                    if (string.IsNullOrEmpty(s.id)) s.id = Guid.NewGuid().ToString("N");
                    result.Add(s);
                }
            }
            catch (Exception ex)
            {
                LastSnippetError = ex.Message;
                try
                {
                    if (File.Exists(file)) BackupCorruptSnippets(file, File.ReadAllText(file, Encoding.UTF8));
                }
                catch { }
                result.Clear();
            }
            return result;
        }

        public static void SaveSnippets(List<PromptSnippet> list)
        {
            LastSnippetError = "";
            string file = SnippetFile();
            string tmp = file + ".tmp";
            try
            {
                Directory.CreateDirectory(DataDir);
                KeepUnread(file);
                if (File.Exists(file))
                {
                    string oldRaw = File.ReadAllText(file, Encoding.UTF8);
                    if (!SnippetJsonValid(oldRaw)) BackupCorruptSnippets(file, oldRaw);
                }
                List<PromptSnippet> copy = new List<PromptSnippet>();
                if (list != null) foreach (PromptSnippet s in list) if (s != null) copy.Add(s);
                File.WriteAllText(tmp, Json.Serialize(copy), new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(tmp, file, null);
                else File.Move(tmp, file);
                LastSnippetBackup = "";
                lastCorruptSnippetRaw = "";
            }
            catch (Exception ex)
            {
                LastSnippetError = ex.Message;
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }
        /* ------------------------- one-shot promotion (V027) ------------------------- */

        class OnceOwed { public List<string> sessions { get; set; } }

        /* Sessions the one-shot cleanup still has to delete. A failure is kept on disk by Once and retried. */
        public static int PendingOnceCleanupCount()
        {
            try
            {
                string file = Path.Combine(DataDir, "once.json");
                if (!File.Exists(file)) return 0;
                OnceOwed owed = Json.Deserialize<OnceOwed>(File.ReadAllText(file, Encoding.UTF8));
                if (owed == null || owed.sessions == null) return 0;
                int n = 0;
                foreach (string sid in owed.sessions) if (!string.IsNullOrEmpty(sid)) n++;
                return n;
            }
            catch { return 0; }
        }
    }

    /* V027: what a one-shot answer becomes when the user explicitly promotes it into a saved session.
       Only the question and answer travel: screenshots and other attachments are never seeded. */
    public static class OncePromote
    {
        public const int ExcerptLength = 420;

        public static string Seed(string query, string answer)
        {
            string q = (query ?? "").Trim();
            string a = (answer ?? "").Trim();
            return "This session continues a one-shot answer from Vizor.\n\nQuestion:\n" + q + "\n\nAnswer:\n" + a + "\n\nContinue from this answer.";
        }

        public static string Excerpt(string text, int max)
        {
            string s = (text ?? "").Trim();
            if (max < 1) max = 1;
            if (s.Length <= max) return s;
            return s.Substring(0, max).TrimEnd() + "...";
        }
    }
}
