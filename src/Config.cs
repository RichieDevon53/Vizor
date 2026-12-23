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

        public AppConfig()
        {
            provider = Providers.Go;
            others = new Dictionary<string, ProviderSettings>();
            shortcut = "CommandOrControl+Alt+Space";
            screenShortcut = "CommandOrControl+Alt+M";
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
            try
            {
                string file = Path.Combine(DataDir, "config.json");
                if (File.Exists(file))
                {
                    string raw = File.ReadAllText(file, Encoding.UTF8);
                    AppConfig loaded = Json.Deserialize<AppConfig>(raw);
                    if (loaded != null)
                    {
                        // Before providers existed there was only an address.
                        cfg.provider = raw.Contains("\"provider\"") ? Providers.Get(loaded.provider).Id
                            : NormalAddress(loaded.baseUrl) == Providers.Get(Providers.Go).BaseUrl ? Providers.Go : Providers.Custom;
                        if (loaded.others != null)
                            foreach (KeyValuePair<string, ProviderSettings> o in loaded.others)
                                if (o.Value != null) { o.Value.apiKey = Vault.Open(o.Value.apiKey); cfg.others[o.Key] = o.Value; }
                        if (!string.IsNullOrEmpty(loaded.shortcut)) cfg.shortcut = loaded.shortcut;
                        if (!string.IsNullOrEmpty(loaded.screenShortcut)) cfg.screenShortcut = loaded.screenShortcut;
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
                        if (loaded.maxHistory > 0) cfg.maxHistory = loaded.maxHistory;
                    }
                }
            }
            catch { }
            return cfg;
        }

        public static void SaveConfig(AppConfig cfg)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                string file = Path.Combine(DataDir, "config.json");
                string tmp = file + ".tmp";
                AppConfig sealedCfg = cfg.Clone();
                sealedCfg.apiKey = Vault.Seal(sealedCfg.apiKey);
                foreach (ProviderSettings o in sealedCfg.others.Values) o.apiKey = Vault.Seal(o.apiKey);
                File.WriteAllText(tmp, Json.Serialize(sealedCfg), new UTF8Encoding(false));
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
            catch { }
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
            try
            {
                string file = Path.Combine(DataDir, "history.json");
                if (!File.Exists(file)) return new List<HistoryEntry>();
                List<HistoryEntry> list = Json.Deserialize<List<HistoryEntry>>(File.ReadAllText(file, Encoding.UTF8));
                return list ?? new List<HistoryEntry>();
            }
            catch { return new List<HistoryEntry>(); }
        }

        public static void SaveHistory(List<HistoryEntry> list, int max)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                if (list.Count > max) list.RemoveRange(max, list.Count - max);
                string file = Path.Combine(DataDir, "history.json");
                string tmp = file + ".tmp";
                File.WriteAllText(tmp, Json.Serialize(list), new UTF8Encoding(false));
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
            catch { }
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
    }
}
