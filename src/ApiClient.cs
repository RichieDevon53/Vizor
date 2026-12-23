using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace JevPalette
{
    public class ChatResult
    {
        public string Text = "";
        public long Ms;
        public string Model = "";
        public Dictionary<string, object> Usage;
    }

    public static class ApiClient
    {
        static readonly HttpClient Http;
        static readonly string SessionId = Guid.NewGuid().ToString();

        static ApiClient()
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }
            ServicePointManager.DefaultConnectionLimit = 8;
            Http = new HttpClient();
            Http.Timeout = TimeSpan.FromSeconds(180);
        }

        public static string NormalizeBase(string baseUrl)
        {
            return (baseUrl ?? "https://opencode.ai/zen/go/v1").Trim().TrimEnd('/');
        }

        public static List<object> AsList(object o)
        {
            List<object> list = new List<object>();
            if (o == null) return list;
            IEnumerable en = o as IEnumerable;
            if (en == null || o is string) return list;
            foreach (object item in en) list.Add(item);
            return list;
        }

        static Exception ErrorFromBody(HttpStatusCode code, string body)
        {
            string detail = "";
            try
            {
                Dictionary<string, object> data = ConfigStore.Json.Deserialize<Dictionary<string, object>>(body);
                if (data != null)
                {
                    object err, det, msg;
                    if (data.TryGetValue("error", out err) && err is Dictionary<string, object>)
                    {
                        Dictionary<string, object> ed = (Dictionary<string, object>)err;
                        if (ed.TryGetValue("message", out msg) && msg != null) detail = msg.ToString();
                    }
                    else if (data.TryGetValue("detail", out det) && det is Dictionary<string, object>)
                    {
                        Dictionary<string, object> dd = (Dictionary<string, object>)det;
                        object inner;
                        if (dd.TryGetValue("error", out inner) && inner is Dictionary<string, object>)
                        {
                            Dictionary<string, object> id = (Dictionary<string, object>)inner;
                            if (id.TryGetValue("message", out msg) && msg != null) detail = msg.ToString();
                        }
                        if (detail.Length == 0 && dd.TryGetValue("message", out msg) && msg != null) detail = msg.ToString();
                    }
                    else if (data.TryGetValue("message", out msg) && msg != null)
                    {
                        detail = msg.ToString();
                    }
                }
                if (detail.Length == 0) detail = (body ?? "").Trim();
            }
            catch { detail = (body ?? "").Trim(); }
            if (detail.Length > 300) detail = detail.Substring(0, 300);
            return new Exception("HTTP " + (int)code + (detail.Length > 0 ? " — " + detail : ""));
        }

        static HttpRequestMessage NewRequest(HttpMethod method, string url, string apiKey)
        {
            HttpRequestMessage req = new HttpRequestMessage(method, url);
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            try { req.Headers.ExpectContinue = false; } catch { }
            return req;
        }

        static async Task<string> ReadAllAsync(HttpResponseMessage res, CancellationToken ct)
        {
            if (!res.IsSuccessStatusCode)
            {
                string body = await res.Content.ReadAsStringAsync();
                throw ErrorFromBody(res.StatusCode, body);
            }
            return await res.Content.ReadAsStringAsync();
        }

        public static async Task<List<ModelInfo>> ListModelsAsync(AppConfig cfg, CancellationToken ct)
        {
            string key, source;
            ConfigStore.ResolveApiKey(cfg, out key, out source);
            HttpRequestMessage req = NewRequest(HttpMethod.Get, NormalizeBase(cfg.baseUrl) + "/models", key);
            HttpResponseMessage res = await Http.SendAsync(req, ct);
            string body = await ReadAllAsync(res, ct);
            Dictionary<string, object> data = ConfigStore.Json.Deserialize<Dictionary<string, object>>(body);
            List<ModelInfo> list = new List<ModelInfo>();
            object arrObj;
            if (data != null && data.TryGetValue("data", out arrObj))
            {
                foreach (object item in AsList(arrObj))
                {
                    Dictionary<string, object> m = item as Dictionary<string, object>;
                    if (m == null) continue;
                    object typeObj, idObj, nameObj, descObj;
                    string type = m.TryGetValue("type", out typeObj) && typeObj != null ? typeObj.ToString() : "";
                    if (type != "chat") continue;
                    ModelInfo info = new ModelInfo();
                    info.id = m.TryGetValue("id", out idObj) && idObj != null ? idObj.ToString() : "";
                    info.name = m.TryGetValue("name", out nameObj) && nameObj != null ? nameObj.ToString() : info.id;
                    info.description = m.TryGetValue("description", out descObj) && descObj != null ? descObj.ToString() : "";
                    if (info.id.Length > 0) list.Add(info);
                }
            }
            return list;
        }

        public class RawSystemOne
        {
            public string Mode = "model";
            public double? Confidence;
            public Dictionary<string, double> Probabilities = new Dictionary<string, double>();
            public string Intent = "none";
            public double? IntentConfidence;
            public string JevModel = "";
            public long Ms;
            public bool Degraded;
        }

        public static Dictionary<string, object> BuildRoutePayload(string query, List<Turn> recent, DateTime utcNow)
        {
            Dictionary<string, object> state = new Dictionary<string, object>();
            state["query"] = query;
            state["now"] = new Dictionary<string, object>
            {
                {"iso", utcNow.ToString("o")},
                {"local_jakarta", QuickAnswers.FormatDate(utcNow) + " " + QuickAnswers.FormatTime(utcNow)},
                {"timezone", "Asia/Jakarta"}
            };
            List<object> recentList = new List<object>();
            int start = Math.Max(0, recent.Count - 4);
            for (int i = start; i < recent.Count; i++)
            {
                string content = recent[i].Content ?? "";
                if (content.Length > 400) content = content.Substring(0, 400);
                recentList.Add(new Dictionary<string, object> { { "role", recent[i].Role }, { "content", content } });
            }
            state["recent"] = recentList;
            state["palette_direct_skills"] = new object[]
            {
                "greeting/thanks", "current time", "today date",
                "basic arithmetic and percent of a number",
                "simple unit conversion (length, weight, temperature)"
            };

            Dictionary<string, object> modeCriteria = new Dictionary<string, object>
            {
                {"direct", "Bisa dijawab penuh oleh skill lokal palette tanpa model AI: sapaan/terima kasih, jam sekarang, tanggal hari ini, aritmetika dasar, atau konversi satuan."},
                {"clarify", "Terlalu ambigu atau kurang konteks; ada beberapa kemungkinan maksud yang jawabannya berbeda jauh, jadi tawarkan pilihan klarifikasi dulu."},
                {"model", "Butuh model AI umum: fakta, pengetahuan, penjelasan, coding, analisis, rekomendasi, atau pertanyaan terbuka lainnya."}
            };
            Dictionary<string, object> intentCriteria = new Dictionary<string, object>
            {
                {"none", "Mode bukan direct, atau tidak ada skill lokal yang cocok."},
                {"greeting", "Sapaan, terima kasih, atau basa-basi singkat."},
                {"time", "Menanyakan jam atau pukul berapa sekarang."},
                {"date", "Menanyakan hari ini hari apa atau tanggal berapa."},
                {"math", "Aritmetika dasar atau menghitung persentase dari suatu angka."},
                {"unit", "Konversi satuan panjang, berat, atau suhu."}
            };

            Dictionary<string, object> questions = new Dictionary<string, object>
            {
                {"mode", new Dictionary<string, object> {
                    {"type", "choice"},
                    {"instructions", "Pilih cara paling murah dan benar untuk menjawab pertanyaan pengguna ini. Pilih 'direct' HANYA jika pertanyaan bisa dijawab penuh oleh skill deterministik palette: sapaan/terima kasih, jam sekarang, tanggal hari ini, aritmetika dasar, atau konversi satuan sederhana. Pilih 'clarify' HANYA jika pertanyaan benar-benar ambigu (punya beberapa maksud yang jawabannya sangat berbeda), sehingga lebih baik menampilkan pilihan klarifikasi singkat daripada menebak. Pilih 'model' untuk pertanyaan lain: fakta umum, pengetahuan, penjelasan, coding, analisis, rekomendasi, opini, atau apa pun yang butuh model AI."},
                    {"criteria", modeCriteria}
                }},
                {"local_intent", new Dictionary<string, object> {
                    {"type", "choice"},
                    {"instructions", "Jika mode='direct', pilih skill lokal yang dipakai. Untuk mode lain pilih 'none'."},
                    {"criteria", intentCriteria}
                }}
            };
            return new Dictionary<string, object> { { "state", state }, { "questions", questions } };
        }

        public static async Task<RawSystemOne> SystemOneAsync(AppConfig cfg, string query, List<Turn> recent, CancellationToken ct)
        {
            Stopwatch sw = Stopwatch.StartNew();
            string key, source;
            ConfigStore.ResolveApiKey(cfg, out key, out source);
            Dictionary<string, object> payload = BuildRoutePayload(query, recent, DateTime.UtcNow);
            payload["model"] = cfg.jevModel;

            HttpRequestMessage req = NewRequest(HttpMethod.Post, NormalizeBase(cfg.baseUrl) + "/systemone", key);
            req.Content = new StringContent(ConfigStore.Json.Serialize(payload), Encoding.UTF8, "application/json");
            HttpResponseMessage res = await Http.SendAsync(req, ct);
            string body = await ReadAllAsync(res, ct);
            Dictionary<string, object> data = ConfigStore.Json.Deserialize<Dictionary<string, object>>(body);

            RawSystemOne raw = new RawSystemOne();
            raw.Ms = sw.ElapsedMilliseconds;
            if (data != null)
            {
                object modelObj;
                if (data.TryGetValue("model", out modelObj) && modelObj != null) raw.JevModel = modelObj.ToString();
                object answersObj;
                if (data.TryGetValue("answers", out answersObj) && answersObj is Dictionary<string, object>)
                {
                    Dictionary<string, object> answers = (Dictionary<string, object>)answersObj;
                    object modeObj;
                    if (answers.TryGetValue("mode", out modeObj) && modeObj is Dictionary<string, object>)
                    {
                        Dictionary<string, object> m = (Dictionary<string, object>)modeObj;
                        object choiceObj;
                        if (m.TryGetValue("choice", out choiceObj) && choiceObj != null)
                        {
                            string c = choiceObj.ToString();
                            if (c == "direct" || c == "clarify" || c == "model") raw.Mode = c;
                        }
                        object probsObj;
                        if (m.TryGetValue("probabilities", out probsObj) && probsObj is Dictionary<string, object>)
                        {
                            foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)probsObj)
                            {
                                double d;
                                if (kv.Value != null && double.TryParse(kv.Value.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
                                    raw.Probabilities[kv.Key] = d;
                            }
                            double p;
                            if (raw.Probabilities.TryGetValue(raw.Mode, out p)) raw.Confidence = p;
                        }
                    }
                    object intentObj;
                    if (answers.TryGetValue("local_intent", out intentObj) && intentObj is Dictionary<string, object>)
                    {
                        Dictionary<string, object> it = (Dictionary<string, object>)intentObj;
                        object choiceObj;
                        if (it.TryGetValue("choice", out choiceObj) && choiceObj != null) raw.Intent = choiceObj.ToString();
                    }
                }
            }
            return raw;
        }

        public static List<Dictionary<string, object>> BuildAnswerMessages(string query, List<Turn> recent, string choice)
        {
            List<Dictionary<string, object>> msgs = new List<Dictionary<string, object>>();
            msgs.Add(new Dictionary<string, object>
            {
                {"role", "system"},
                {"content", "Kamu adalah Jev Palette, asisten jawab-cepat di desktop. Jawab langsung dan akurat dalam bahasa yang dipakai pengguna (default Bahasa Indonesia). Default-nya padat: maksimal sekitar 120 kata, tanpa basa-basi dan tanpa mengulang pertanyaan. Gunakan markdown ringan (poin, bold, blok kode) hanya jika membantu keterbacaan."}
            });
            int start = Math.Max(0, recent.Count - 4);
            for (int i = start; i < recent.Count; i++)
            {
                string content = recent[i].Content ?? "";
                if (content.Length > 800) content = content.Substring(0, 800);
                msgs.Add(new Dictionary<string, object>
                {
                    {"role", recent[i].Role == "assistant" ? "assistant" : "user"},
                    {"content", content}
                });
            }
            string userText = query;
            if (!string.IsNullOrEmpty(choice)) userText = query + "\n\n[Klarifikasi: pengguna memilih \"" + choice + "\"]";
            msgs.Add(new Dictionary<string, object> { { "role", "user" }, { "content", userText } });
            return msgs;
        }

        public static List<Dictionary<string, object>> BuildImageAnswerMessages(string query, string base64Jpeg)
        {
            List<Dictionary<string, object>> msgs = new List<Dictionary<string, object>>();
            msgs.Add(new Dictionary<string, object>
            {
                {"role", "system"},
                {"content", "Kamu adalah Jev Palette, asisten jawab-cepat di desktop. Pengguna melampirkan screenshot monitor mereka saat ini. Analisis gambarnya dengan cermat, jawab langsung dan praktis dalam bahasa Indonesia, ringkas (poin-poin bila membantu). Sebutkan hal spesifik yang benar-benar terlihat di gambar; jangan mengarang."}
            });
            List<object> parts = new List<object>();
            parts.Add(new Dictionary<string, object> { { "type", "text" }, { "text", query } });
            Dictionary<string, object> imgUrl = new Dictionary<string, object> { { "url", "data:image/jpeg;base64," + base64Jpeg } };
            parts.Add(new Dictionary<string, object> { { "type", "image_url" }, { "image_url", imgUrl } });
            msgs.Add(new Dictionary<string, object> { { "role", "user" }, { "content", parts } });
            return msgs;
        }

        public static async Task<ChatResult> StreamChatAsync(AppConfig cfg, string model, List<Dictionary<string, object>> messages, Action<string> onDelta, CancellationToken ct, string reasoningEffort = null)
        {
            Stopwatch sw = Stopwatch.StartNew();
            string key, source;
            ConfigStore.ResolveApiKey(cfg, out key, out source);

            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                {"model", model},
                {"messages", messages},
                {"stream", true}
            };
            if (!string.IsNullOrEmpty(reasoningEffort)) payload["reasoning_effort"] = reasoningEffort;
            HttpRequestMessage req = NewRequest(HttpMethod.Post, NormalizeBase(cfg.baseUrl) + "/chat/completions", key);
            req.Headers.TryAddWithoutValidation("x-opencode-session", SessionId);
            req.Content = new StringContent(ConfigStore.Json.Serialize(payload), Encoding.UTF8, "application/json");

            HttpResponseMessage res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!res.IsSuccessStatusCode)
            {
                string errBody = await res.Content.ReadAsStringAsync();
                throw ErrorFromBody(res.StatusCode, errBody);
            }

            ChatResult result = new ChatResult();
            result.Model = model;
            StringBuilder text = new StringBuilder();

            using (Stream stream = await res.Content.ReadAsStreamAsync())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
            {
                string line;
                while ((line = await reader.ReadLineAsync()) != null)
                {
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    if (line.Length == 0 || !line.StartsWith("data:")) continue;
                    string payloadStr = line.Substring(5).Trim();
                    if (payloadStr.Length == 0 || payloadStr == "[DONE]") continue;
                    Dictionary<string, object> chunk;
                    try { chunk = ConfigStore.Json.Deserialize<Dictionary<string, object>>(payloadStr); }
                    catch { continue; }
                    if (chunk == null) continue;
                    object usageObj;
                    if (chunk.TryGetValue("usage", out usageObj) && usageObj is Dictionary<string, object>)
                        result.Usage = (Dictionary<string, object>)usageObj;
                    object choicesObj;
                    if (!chunk.TryGetValue("choices", out choicesObj)) continue;
                    List<object> choices = AsList(choicesObj);
                    if (choices.Count == 0) continue;
                    Dictionary<string, object> choice = choices[0] as Dictionary<string, object>;
                    if (choice == null) continue;
                    object deltaObj;
                    if (choice.TryGetValue("delta", out deltaObj) && deltaObj is Dictionary<string, object>)
                    {
                        Dictionary<string, object> delta = (Dictionary<string, object>)deltaObj;
                        object contentObj;
                        if (delta.TryGetValue("content", out contentObj) && contentObj is string)
                        {
                            string piece = (string)contentObj;
                            if (piece.Length > 0)
                            {
                                text.Append(piece);
                                if (onDelta != null) onDelta(piece);
                            }
                        }
                    }
                }
            }
            result.Text = text.ToString();
            result.Ms = sw.ElapsedMilliseconds;
            return result;
        }

        public static async Task<string> CompleteChatAsync(AppConfig cfg, string model, List<Dictionary<string, object>> messages, CancellationToken ct)
        {
            string key, source;
            ConfigStore.ResolveApiKey(cfg, out key, out source);
            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                {"model", model},
                {"messages", messages},
                {"stream", false}
            };
            HttpRequestMessage req = NewRequest(HttpMethod.Post, NormalizeBase(cfg.baseUrl) + "/chat/completions", key);
            req.Headers.TryAddWithoutValidation("x-opencode-session", SessionId);
            req.Content = new StringContent(ConfigStore.Json.Serialize(payload), Encoding.UTF8, "application/json");
            HttpResponseMessage res = await Http.SendAsync(req, ct);
            string body = await ReadAllAsync(res, ct);
            Dictionary<string, object> data = ConfigStore.Json.Deserialize<Dictionary<string, object>>(body);
            if (data == null) return "";
            object choicesObj;
            if (!data.TryGetValue("choices", out choicesObj)) return "";
            List<object> choices = AsList(choicesObj);
            if (choices.Count == 0) return "";
            Dictionary<string, object> choice = choices[0] as Dictionary<string, object>;
            if (choice == null) return "";
            object msgObj;
            if (!choice.TryGetValue("message", out msgObj) || !(msgObj is Dictionary<string, object>)) return "";
            object contentObj;
            if (((Dictionary<string, object>)msgObj).TryGetValue("content", out contentObj) && contentObj is string) return (string)contentObj;
            return "";
        }
    }

    public class Turn
    {
        public string Role;
        public string Content;
        public Turn(string role, string content) { Role = role; Content = content; }
    }
}
