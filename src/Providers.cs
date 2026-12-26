using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Vizor
{
    /* What is remembered per provider, so switching back needs no retyping. */
    public class ProviderSettings
    {
        public string baseUrl { get; set; }
        public string apiKey { get; set; }
        public string model { get; set; }
        public string screenModel { get; set; }
    }

    public class Provider
    {
        public string Id, Name, BaseUrl, Model, ScreenModel, Note = "", KeyUrl = "";
        public bool NeedsKey = true;
    }

    /* Pre-send destination summary: what exactly will receive the request and on what terms. */
    public class DestinationInfo
    {
        public string ProviderId = "", ProviderName = "", BaseUrl = "", Model = "";
        public string VisionSupport = "unknown"; // supported | unsupported | unknown
        public string DataPolicy = "Unknown data policy";
        public string Pricing = "Unknown";
        public bool HasDataWarning;
        public bool CanSend = true;
        public string BlockReason = "";

        public string CompactSummary
        {
            get
            {
                string provider = string.IsNullOrEmpty(ProviderName) ? ProviderId : ProviderName;
                if (string.IsNullOrEmpty(provider)) provider = "(no provider)";
                string model = string.IsNullOrEmpty(Model) ? "(no model)" : Model;
                string vision = VisionSupport == "supported" ? "vision: yes" : (VisionSupport == "unsupported" ? "vision: no" : "vision: unknown");
                string pricing = string.IsNullOrEmpty(Pricing) ? "Unknown" : Pricing;
                string s = provider + " / " + model + " / " + vision + " / " + pricing;
                if (HasDataWarning) s += " / warning: " + (DataPolicy ?? "Unknown data policy");
                if (!CanSend && !string.IsNullOrEmpty(BlockReason)) s += " / blocked: " + BlockReason;
                return s.Replace("\r", " ").Replace("\n", " ");
            }
        }
    }

    public static class Providers
    {
        public const string Go = "go", Zen = "zen", Gemini = "gemini", OpenRouter = "openrouter", Custom = "custom";

        public static readonly Provider[] All =
        {
            new Provider { Id = Go, Name = "OpenCode Go", BaseUrl = "https://opencode.ai/zen/go/v1", Model = "deepseek-v4.1-flash", ScreenModel = "muse-ember-1.1", KeyUrl = "https://opencode.ai/console" },
            new Provider { Id = Gemini, Name = "Gemini", BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai", Model = "gemini-3.5-flash-lite", ScreenModel = "gemini-3.5-flash-lite",
                Note = "Free quota: Google may read and use what you send. No private or work screens. Click to get a key.", KeyUrl = "https://aistudio.google.com/apikey" },
            new Provider { Id = OpenRouter, Name = "OpenRouter", BaseUrl = "https://openrouter.ai/api/v1", Model = "google/gemma-4-31b-it:free", ScreenModel = "google/gemma-4-31b-it:free",
                Note = "Models ending in :free cost nothing, but their hosts may keep what you send. Click to get a key.", KeyUrl = "https://openrouter.ai/settings/keys" },
            new Provider { Id = Zen, Name = "OpenCode Zen", BaseUrl = "https://opencode.ai/zen/v1", Model = "deepseek-v4.1-flash", ScreenModel = "muse-ember-1.1",
                Note = "Paid per request from your OpenCode balance. Zen's free models only work inside OpenCode.", KeyUrl = "https://opencode.ai/console" },
            new Provider { Id = Custom, Name = "Custom", BaseUrl = "http://localhost:11434/v1", Model = "", ScreenModel = "", NeedsKey = false,
                Note = "Any OpenAI-compatible server, such as Ollama. Type the model names it uses." }
        };

        public static Provider Get(string id)
        {
            foreach (Provider p in All) if (p.Id == id) return p;
            return All[0];
        }

        public static bool IsLoopbackUrl(string raw)
        {
            Uri u;
            if (string.IsNullOrWhiteSpace(raw) || !Uri.TryCreate(raw, UriKind.Absolute, out u)) return false;
            if (!string.Equals(u.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && !string.Equals(u.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            return u.IsLoopback;
        }

        // HttpClient only takes http and https; "localhost:11434" parses, but as a scheme called localhost.
        static bool CanReach(string url)
        {
            Uri u;
            return Uri.TryCreate(url + "/chat/completions", UriKind.Absolute, out u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
        }

        public static DestinationInfo DescribeDestination(AppConfig cfg, bool hasImage, List<ModelInfo> catalog = null)
        {
            return DescribeDestination(cfg, hasImage, catalog, true);
        }

        public static DestinationInfo DescribeDestination(AppConfig cfg, bool hasImage, List<ModelInfo> catalog, bool hasAuth)
        {
            DestinationInfo d = new DestinationInfo();
            if (cfg == null)
            {
                d.CanSend = false;
                d.BlockReason = "No configuration available.";
                d.VisionSupport = "unknown";
                d.Pricing = "Unknown";
                return d;
            }

            Provider p = Providers.Get(cfg.provider);
            // Exactly what ApiClient and Ask.Run use, so the promise and the request cannot drift apart.
            string url = ApiClient.NormalizeBase(cfg.baseUrl);
            string model = (hasImage && !string.IsNullOrEmpty(cfg.screenModel) ? cfg.screenModel : cfg.model ?? "").Trim();
            bool local = IsLoopbackUrl(url), usual = p.Id != Custom && ConfigStore.SameHost(url, p.BaseUrl);

            d.ProviderId = p.Id;
            d.ProviderName = p.Name;
            d.BaseUrl = url;
            d.Model = model;

            ModelInfo info = null;
            if (catalog != null && !string.IsNullOrEmpty(model))
            {
                foreach (ModelInfo m in catalog)
                {
                    if (m != null && string.Equals(m.id, model, StringComparison.OrdinalIgnoreCase)) { info = m; break; }
                }
            }

            if (info != null && info.images.HasValue) d.VisionSupport = info.images.Value ? "supported" : "unsupported";
            else if (!string.IsNullOrEmpty(p.ScreenModel) && string.Equals(model, p.ScreenModel, StringComparison.OrdinalIgnoreCase)) d.VisionSupport = "supported";
            else d.VisionSupport = "unknown";

            bool openRouterFree = p.Id == OpenRouter && (model.EndsWith(":free", StringComparison.OrdinalIgnoreCase) || (info != null && info.free));
            if (local)
            {
                // Gateways listen here too and pass everything on, so "stays on this machine" is not ours to say.
                d.DataPolicy = "Local server; it may forward what you send.";
                d.HasDataWarning = false;
            }
            else if (!usual)
            {
                Uri to;
                d.DataPolicy = p.Id == Custom ? "Custom external endpoint; data policy unknown." : "Goes to " + (Uri.TryCreate(url, UriKind.Absolute, out to) ? to.Host : url) + ", not " + p.Name + "; data policy unknown.";
                d.HasDataWarning = true;
            }
            else if (p.Id == Gemini)
            {
                d.DataPolicy = "Free quota: Google may read/use inputs; avoid private or work data.";
                d.HasDataWarning = true;
            }
            else if (openRouterFree)
            {
                d.DataPolicy = "Free host may retain what you send.";
                d.HasDataWarning = true;
            }
            else if (p.Id == OpenRouter)
            {
                d.DataPolicy = "Routed via OpenRouter third-party hosts; verify host retention policy.";
                d.HasDataWarning = false;
            }
            else
            {
                d.DataPolicy = "OpenCode hosted API endpoint.";
                d.HasDataWarning = false;
            }

            if (local) d.Pricing = "Local (price unknown)";
            else if (!usual) d.Pricing = "Unknown";
            else if (p.Id == Gemini) d.Pricing = "Free quota (data policy applies)";
            else if (openRouterFree) d.Pricing = "Free tier (data policy applies)";
            else d.Pricing = "Unknown";

            if (model.Length == 0 || string.IsNullOrEmpty(cfg.model)) // Ask wants a text model even for a picture
            {
                d.CanSend = false;
                d.BlockReason = "No model configured.";
            }
            else if (hasImage && d.VisionSupport == "unsupported")
            {
                d.CanSend = false;
                d.BlockReason = "Selected model does not support images.";
            }
            else if (!hasAuth && p.NeedsKey)
            {
                d.CanSend = false;
                d.BlockReason = p.Name + " needs an API key.";
            }
            else if (!CanReach(url))
            {
                d.CanSend = false;
                d.BlockReason = "Invalid custom server URL.";
            }
            return d;
        }
    }

    /* Keys are sealed for the current Windows user before they touch the disk. */
    public static class Vault
    {
        const string Mark = "dpapi:";

        public static string Seal(string s)
        {
            if (string.IsNullOrEmpty(s) || s.StartsWith(Mark)) return s ?? "";
            return Mark + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser));
        }

        public static string Open(string s)
        {
            if (string.IsNullOrEmpty(s) || !s.StartsWith(Mark)) return s ?? ""; // saved by an older version
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s.Substring(Mark.Length)), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; } // copied from another account or PC
        }
    }

    public class ApiException : Exception
    {
        public readonly int Status;
        public ApiException(int status, string message) : base(message) { Status = status; }
        public bool OutOfQuota { get { return Status == 429 || Status == 402; } }
    }
}
