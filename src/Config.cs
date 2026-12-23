using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Inky
{
    public class AppConfig
    {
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
        public string motion { get; set; }         // normal | fast | off

        public AppConfig()
        {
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
            motion = "normal";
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
    }

    public static class ConfigStore
    {
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        public static string DataDir;

        static ConfigStore()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            DataDir = Path.Combine(root, "inky");
            // Inky used to be called Jev Palette: bring settings and history along, leave the originals.
            string before = Path.Combine(root, "jev-palette");
            try
            {
                if (!Directory.Exists(DataDir) && Directory.Exists(before))
                {
                    Directory.CreateDirectory(DataDir);
                    foreach (string name in new string[] { "config.json", "history.json", "models.json" })
                        if (File.Exists(Path.Combine(before, name))) File.Copy(Path.Combine(before, name), Path.Combine(DataDir, name));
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
                        if (!string.IsNullOrEmpty(loaded.shortcut)) cfg.shortcut = loaded.shortcut;
                        if (!string.IsNullOrEmpty(loaded.screenShortcut)) cfg.screenShortcut = loaded.screenShortcut;
                        if (!string.IsNullOrEmpty(loaded.model)) cfg.model = loaded.model;
                        if (!string.IsNullOrEmpty(loaded.screenModel)) cfg.screenModel = loaded.screenModel == "muse-ember-1.1-free" ? "muse-ember-1.1" : loaded.screenModel; // retired id
                        if (!string.IsNullOrEmpty(loaded.jevModel)) cfg.jevModel = loaded.jevModel;
                        if (!string.IsNullOrEmpty(loaded.baseUrl)) cfg.baseUrl = loaded.baseUrl;
                        cfg.jevFocus = loaded.jevFocus;
                        cfg.pointing = loaded.pointing;
                        cfg.startAtLogin = loaded.startAtLogin;
                        cfg.apiKey = loaded.apiKey ?? "";
                        cfg.language = loaded.language == "id" ? "id" : "en";
                        cfg.answerSeconds = Math.Max(-1, loaded.answerSeconds);
                        cfg.answerSide = loaded.answerSide == "left" ? "left" : "right";
                        cfg.textSize = loaded.textSize ?? "normal";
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
                File.WriteAllText(tmp, Json.Serialize(cfg), new UTF8Encoding(false));
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
            catch { }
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
            if (!IsOpenCode(cfg.baseUrl)) return;
            // Prefer the key used by the OpenCode CLI login; a stale shell env var must not shadow it.
            try
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string file = Path.Combine(home, ".local", "share", "opencode", "auth.json");
                if (File.Exists(file))
                {
                    Dictionary<string, object> auth = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(file, Encoding.UTF8));
                    if (auth != null && auth.ContainsKey("opencode-go"))
                    {
                        Dictionary<string, object> entry = auth["opencode-go"] as Dictionary<string, object>;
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

        public static List<ModelInfo> LoadModelCache()
        {
            try
            {
                string file = Path.Combine(DataDir, "models.json");
                if (File.Exists(file))
                {
                    List<ModelInfo> list = Json.Deserialize<List<ModelInfo>>(File.ReadAllText(file, Encoding.UTF8));
                    if (list != null && list.Count > 0) return list;
                }
            }
            catch { }
            return FallbackModels();
        }

        public static void SaveModelCache(List<ModelInfo> models)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllText(Path.Combine(DataDir, "models.json"), Json.Serialize(models), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
