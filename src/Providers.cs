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
