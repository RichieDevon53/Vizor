using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Vizor.Deck
{
    // One look at the way out: cable or Wi-Fi, router, internet, names, AI server. Times in ms, -1 = no answer.
    class Check { public bool Link = true, Reached, Dns = true, Ai = true; public double Router = -1, Ping = -1, Tcp = -1, AiMs = -1; }
    class Outage { public DateTime From, To; public string Where = ""; }

    // Small checks on a timer, so a stuck agent can be told apart from a broken connection.
    class Net
    {
        [DllImport("dnsapi.dll", CharSet = CharSet.Unicode)] static extern int DnsQuery_W(string name, ushort type, uint options, IntPtr extra, out IntPtr records, IntPtr reserved);
        [DllImport("dnsapi.dll")] static extern void DnsFree(IntPtr p, int type);
        const string AiHost = "https://api.anthropic.com/";
        public string Bad = "";                            // "" | link | router | internet | dns | ai
        public Check Last; public bool Slow;
        public readonly List<double> Samples = new List<double>();   // one per check, -1 = lost
        public readonly List<Outage> Outages = new List<Outage>(); public Action Changed = delegate { };
        readonly string file; int fails; DateTime first, at = DateTime.MinValue; bool routerTalks; int unanswered; Outage open;

        public Net(string file)
        {
            this.file = file;
            try { if (file != "" && File.Exists(file)) foreach (object o in J.List(J.Get(J.Obj(File.ReadAllText(file)), "outages"))) Outages.Add(new Outage { From = new DateTime(J.Num(o, "from")), To = new DateTime(J.Num(o, "to")), Where = J.Str(o, "where") }); }
            catch (Exception e) { Log.Write("net history: " + e.GetType().Name); }
        }
        void Save()
        {
            if (Outages.Count > 50) Outages.RemoveRange(0, Outages.Count - 50); if (file == "") return;
            try
            {
                List<object> l = new List<object>(); foreach (Outage o in Outages.Where(x => x != open)) { Dictionary<string, object> d = new Dictionary<string, object>(); d["from"] = o.From.Ticks; d["to"] = o.To.Ticks; d["where"] = o.Where; l.Add(d); }
                Dictionary<string, object> all = new Dictionary<string, object>(); all["outages"] = l; File.WriteAllText(file, J.Text(all), new UTF8Encoding(false));
            }
            catch (Exception e) { Log.Write("net save: " + e.GetType().Name); }
        }

        public double Loss { get { return Samples.Count < 10 ? 0 : Samples.Count(x => x < 0) / (double)Samples.Count; } }
        public double Ms { get { List<double> l = Samples.Skip(Math.Max(0, Samples.Count - 5)).Where(x => x >= 0).OrderBy(x => x).ToList(); return l.Count == 0 ? -1 : l[l.Count / 2]; } }
        public string Word { get { return Bad == "link" ? "NO NETWORK" : Bad == "router" ? "ROUTER DOWN" : Bad == "internet" ? "NO INTERNET" : Bad == "dns" ? "DNS DOWN" : Bad == "ai" ? "AI DOWN" : ""; } }
        public static string Name(string where) { return where == "link" ? "no network" : where == "router" ? "router" : where == "internet" ? "internet" : where == "dns" ? "DNS" : "AI server"; }
        public string Line
        {
            get
            {
                if (Last == null) return "checking";
                if (Bad == "link") return "Wi-Fi or cable is not connected"; if (Bad == "router") return "the router does not answer"; if (Bad == "internet") return "the router answers, the internet does not";
                if (Bad == "dns") return "internet works, names like google.com do not"; if (Bad == "ai") return "internet works, api.anthropic.com does not";
                return (Slow ? "slow" : "ok") + (Loss > 0 ? ", " + Math.Round(Loss * 100) + "% lost" : "");
            }
        }

        string Where(Check c)
        {
            if (!c.Link) return "link";
            if (!c.Reached) return c.Router < 0 && routerTalks ? "router" : "internet";   // many routers never answer pings
            return !c.Dns ? "dns" : !c.Ai ? "ai" : "";
        }
        // One bad check is only a reason to look again.
        public void Note(Check c, DateTime now)
        {
            if (at != DateTime.MinValue && (now - at).TotalSeconds > 150) { fails = 0; Close(at); Bad = ""; }   // the computer slept
            at = now; Last = c; if (c.Router >= 0) routerTalks = true;
            // Offices often block pings. After a few that never came back while the internet works, connections are timed instead.
            unanswered = c.Ping >= 0 ? 0 : c.Tcp >= 0 ? unanswered + 1 : unanswered; if (unanswered == 5) Samples.Clear();
            Samples.Add(c.Ping >= 0 ? c.Ping : unanswered >= 5 ? c.Tcp : -1); if (Samples.Count > 60) Samples.RemoveAt(0);
            Slow = Ms > 250 || Loss > 0.1;
            string w = Where(c);
            if (w == "") { fails = 0; Bad = ""; Close(now); return; }
            if (fails++ == 0) first = now; if (fails < 2) return;
            Bad = w; if (open == null) { open = new Outage { From = first, Where = w }; Outages.Add(open); if (file != "") Log.Write("network: " + w); } else if (w != "ai") open.Where = w;
        }
        void Close(DateTime when) { if (open == null) return; open.To = when; open = null; if (file != "") Log.Write("network: back"); Save(); }
        public bool Open(Outage o) { return o == open; }

        /* ---- asking, never on the UI thread ---- */
        static IPAddress Router()
        {
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (GatewayIPAddressInformation g in n.GetIPProperties().GatewayAddresses) if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) return g.Address;
            }
            return null;
        }
        static double Ping_(IPAddress a) { try { using (Ping p = new Ping()) { PingReply r = p.Send(a, 1500); return r.Status == IPStatus.Success ? r.RoundtripTime : -1; } } catch { return -1; } }
        static double Connect(string ip)
        {
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            using (Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                try { IAsyncResult r = s.BeginConnect(IPAddress.Parse(ip), 443, null, null); if (!r.AsyncWaitHandle.WaitOne(2500)) return -1; s.EndConnect(r); return w.Elapsed.TotalMilliseconds; } catch { return -1; }
        }
        // Past the Windows cache, which would keep answering for minutes after the server is gone.
        static bool Names() { IntPtr r; int e = DnsQuery_W("google.com", 1, 8, IntPtr.Zero, out r, IntPtr.Zero); if (r != IntPtr.Zero) DnsFree(r, 1); return e == 0; }
        // Any answer below 500 means the server is there. No key is sent and no model runs.
        static double Web(string url)
        {
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url); q.Method = "HEAD"; q.Timeout = 8000; q.AllowAutoRedirect = false; q.UserAgent = "Vizor";
            try { using (q.GetResponse()) return w.Elapsed.TotalMilliseconds; }
            catch (WebException e) { HttpWebResponse r = e.Response as HttpWebResponse; if (r == null) return -1; using (r) return (int)r.StatusCode < 500 ? w.Elapsed.TotalMilliseconds : -1; }
            catch { return -1; }
        }
        public static Check Look(bool ai)
        {
            IPAddress gate = Router(); if (gate == null) return new Check { Link = false, Dns = false, Ai = false };
            Check c = new Check(); Task<double> router = Task.Run(() => Ping_(gate)), wan = Task.Run(() => Ping_(IPAddress.Parse("1.1.1.1"))); Task<bool> dns = Task.Run((Func<bool>)Names);
            c.Router = router.Result; c.Ping = wan.Result; if (c.Ping < 0) { c.Tcp = Connect("1.1.1.1"); if (c.Tcp < 0) c.Tcp = Connect("8.8.8.8"); }
            c.Reached = c.Ping >= 0 || c.Tcp >= 0;
            if (ai || !c.Reached) { c.AiMs = Web(AiHost); c.Ai = c.AiMs >= 0; if (c.Ai) c.Reached = true; }
            c.Dns = dns.Result; return c;
        }
        public async void Run()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; DateTime aiAt = DateTime.MinValue; double aiMs = -1;
            while (true)
            {
                try
                {
                    bool ask = fails > 0 || (DateTime.Now - aiAt).TotalSeconds >= 60; Check c = await Task.Run(() => Look(ask));
                    if (ask) { aiAt = DateTime.Now; aiMs = c.AiMs; } else c.AiMs = aiMs;
                    Note(c, DateTime.Now); Changed();
                }
                catch (Exception e) { Log.Write("network check: " + e.GetType().Name); }
                await Task.Delay(fails > 0 ? 5000 : 20000);
            }
        }
    }

    // V038: custom service health checks. Read-only probes, explicit endpoint allowlist, bounded retries.
    // Never restarts Docker, never shells out, and never runs recovery commands.
    class ServiceTarget
    {
        public string Id = "", Label = "", Kind = "localhost", Endpoint = "";
        public int TimeoutMs = 3000, MaxRetries = 2;
    }

    class ServiceProbeResult
    {
        public string State = "failed";        // "healthy" | "timeout" | "failed" | "unknown" (cannot be asked)
        public double LatencyMs = -1;
        public string Error = "";
    }

    class ServiceHealth
    {
        public string TargetId = "", Label = "", Kind = "", Endpoint = "";
        public string State = "unknown";       // "healthy" | "timeout" | "failed" | "rejected" | "unknown"
        public double LatencyMs = -1;
        public int Attempts;
        public DateTime CheckedAt = DateTime.MinValue;
        public string Error = "", Summary = "";
    }

    class ServiceMonitor
    {
        public const int HardMaxRetries = 3;
        public const int MinTimeoutMs = 200, MaxTimeoutMs = 15000;

        // Recovery via restart is deliberately out of scope for this monitor.
        public bool AutoRestartSupported { get { return false; } }

        public readonly List<ServiceTarget> Targets = new List<ServiceTarget>();
        public readonly Dictionary<string, ServiceHealth> Results = new Dictionary<string, ServiceHealth>();
        public Func<ServiceTarget, int, ServiceProbeResult> Probe;

        static readonly Regex SafeContainerName = new Regex(@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z", RegexOptions.CultureInvariant);

        // The model address in use (cfg.baseUrl). Besides this PC, the built-in providers and Anthropic, nothing else may be asked.
        public static volatile string ModelServer = "";

        public ServiceMonitor() { Probe = DefaultProbe; }

        static bool HasUnsafeChars(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ';' || c == '&' || c == '|' || c == '`' || c == '$' || c == '<' || c == '>' || c == '\n' || c == '\r') return true;
                if (char.IsControl(c)) return true;
            }
            return false;
        }

        static bool HasWhitespace(string s)
        {
            for (int i = 0; i < s.Length; i++) if (char.IsWhiteSpace(s[i])) return true;
            return false;
        }

        static bool IsLoopbackHost(Uri u)
        {
            if (u == null) return false;
            IPAddress a;
            return u.Host == "localhost" || u.Host == "127.0.0.1" || IPAddress.TryParse(u.Host, out a) && a.Equals(IPAddress.IPv6Loopback);
        }

        static bool IsModelServer(Uri u)
        {
            if (IsLoopbackHost(u) || ConfigStore.SameHost(u.AbsoluteUri, "https://api.anthropic.com") || ConfigStore.SameHost(u.AbsoluteUri, ModelServer)) return true;
            return Providers.All.Any(p => p.Id != Providers.Custom && ConfigStore.SameHost(u.AbsoluteUri, p.BaseUrl));
        }

        public static bool IsAllowedEndpoint(string kind, string endpoint, out string reason)
        {
            reason = "";
            string k = (kind ?? "").Trim().ToLowerInvariant();
            string ep = (endpoint ?? "").Trim();
            if (ep.Length == 0) { reason = "Endpoint is empty"; return false; }
            if (HasUnsafeChars(ep)) { reason = "Endpoint contains unsafe characters"; return false; }
            if (HasWhitespace(ep)) { reason = "Endpoint contains whitespace"; return false; }

            if (k == "localhost" || k == "gateway")
            {
                Uri u;
                if (!Uri.TryCreate(ep, UriKind.Absolute, out u)) { reason = "Endpoint must be an absolute URI"; return false; }
                string scheme = (u.Scheme ?? "").ToLowerInvariant();
                if (scheme != "http" && scheme != "https" && scheme != "tcp") { reason = "Scheme not allowed for " + k; return false; }
                if (!IsLoopbackHost(u)) { reason = "Host must be loopback for " + k; return false; }
                if (scheme == "tcp" && u.Port <= 0) { reason = "tcp endpoint needs a port"; return false; }
                return true;
            }

            if (k == "model")
            {
                Uri u;
                if (!Uri.TryCreate(ep, UriKind.Absolute, out u)) { reason = "Endpoint must be an absolute URI"; return false; }
                string scheme = (u.Scheme ?? "").ToLowerInvariant();
                if (scheme != "http" && scheme != "https") { reason = "Scheme not allowed for model"; return false; }
                if (string.IsNullOrEmpty(u.Host)) { reason = "Model endpoint needs a host"; return false; }
                if (!IsModelServer(u)) { reason = "Host is not a known model server"; return false; }
                return true;
            }

            if (k == "docker")
            {
                if (SafeContainerName.IsMatch(ep)) return true;
                if (ep == "npipe://./pipe/docker_engine") return true;
                Uri u;
                if (Uri.TryCreate(ep, UriKind.Absolute, out u))
                {
                    string scheme = (u.Scheme ?? "").ToLowerInvariant();
                    if ((scheme == "http" || scheme == "https") && IsLoopbackHost(u)) return true;
                }
                reason = "Docker endpoint must be a container name or loopback endpoint";
                return false;
            }

            reason = "Unknown service kind";
            return false;
        }

        public string AddTarget(ServiceTarget target)
        {
            if (target == null) return "Target is null";
            string id = (target.Id ?? "").Trim();
            if (id.Length == 0) return "Target id is required";
            if ((target.Label ?? "").Trim().Length == 0) return "Target label is required";
            for (int i = 0; i < Targets.Count; i++)
            {
                if (Targets[i] != null && (Targets[i].Id ?? "").Trim() == id) return "Duplicate target id: " + id;
            }
            string reason;
            if (!IsAllowedEndpoint(target.Kind, target.Endpoint, out reason)) return reason;
            target.Id = id;
            Targets.Add(target);
            return "";
        }

        ServiceTarget Find(string targetId)
        {
            return targetId == null ? null : Targets.FirstOrDefault(x => x != null && x.Id == targetId.Trim());
        }

        static ServiceHealth Missing(string targetId) { return new ServiceHealth { TargetId = targetId ?? "", Error = "Target not found" }; }

        // Waits for the answer, up to a minute for a dead service. From a window, use CheckOneAsync.
        public ServiceHealth CheckOne(string targetId, DateTime nowUtc)
        {
            ServiceTarget t = Find(targetId); if (t == null) return Missing(targetId);
            ServiceHealth h = Examine(t, Probe, nowUtc);
            lock (Results) Results[h.TargetId] = h;
            return h;
        }

        readonly Dictionary<string, Task<ServiceHealth>> running = new Dictionary<string, Task<ServiceHealth>>();

        // Call from the window's thread: asking happens on a worker, Results changes back on this thread.
        // A second click on Retry joins the check that is already running.
        public Task<ServiceHealth> CheckOneAsync(string targetId, DateTime nowUtc)
        {
            ServiceTarget t = Find(targetId); if (t == null) return Task.FromResult(Missing(targetId));
            Task<ServiceHealth> r; if (running.TryGetValue(t.Id, out r) && !r.IsCompleted) return r;
            return running[t.Id] = Ask(t, nowUtc);
        }
        async Task<ServiceHealth> Ask(ServiceTarget t, DateTime nowUtc)
        {
            ServiceTarget copy = new ServiceTarget { Id = t.Id, Label = t.Label, Kind = t.Kind, Endpoint = t.Endpoint, TimeoutMs = t.TimeoutMs, MaxRetries = t.MaxRetries };
            Func<ServiceTarget, int, ServiceProbeResult> probe = Probe;
            ServiceHealth h = await Task.Run(() => Examine(copy, probe, nowUtc));
            if (Targets.Contains(t)) lock (Results) Results[h.TargetId] = h;
            return h;
        }
        public Task<ServiceHealth[]> CheckAllAsync(DateTime nowUtc)
        {
            return Task.WhenAll(Targets.Select(x => CheckOneAsync(x == null ? null : x.Id, nowUtc)).ToArray());
        }

        static ServiceHealth Examine(ServiceTarget t, Func<ServiceTarget, int, ServiceProbeResult> probe, DateTime nowUtc)
        {
            ServiceHealth h = new ServiceHealth();
            h.TargetId = t.Id ?? "";
            h.Label = t.Label ?? "";
            h.Kind = t.Kind ?? "";
            h.Endpoint = t.Endpoint ?? "";
            h.CheckedAt = nowUtc;

            string reason;
            if (!IsAllowedEndpoint(t.Kind, t.Endpoint, out reason))
            {
                h.State = "rejected";
                h.Attempts = 0;
                h.LatencyMs = -1;
                h.Error = reason;
                h.Summary = "Rejected: " + reason;
                return h;
            }

            int retries = Math.Max(0, Math.Min(HardMaxRetries, t.MaxRetries));
            int timeout = Math.Max(MinTimeoutMs, Math.Min(MaxTimeoutMs, t.TimeoutMs));
            int maxAttempts = 1 + retries;
            int attempts = 0;
            string state = "failed";
            ServiceProbeResult last = null;
            if (probe == null) probe = DefaultProbe;

            for (int a = 0; a < maxAttempts; a++)
            {
                attempts++;
                ServiceProbeResult res;
                try
                {
                    res = probe(t, timeout);
                }
                catch (Exception e)
                {
                    res = new ServiceProbeResult();
                    res.State = "failed";
                    res.LatencyMs = -1;
                    res.Error = e.GetType().Name + ": " + e.Message;
                }
                if (res == null)
                {
                    res = new ServiceProbeResult();
                    res.State = "failed";
                    res.LatencyMs = -1;
                    res.Error = "Probe returned no result";
                }
                last = res;
                string s = (res.State ?? "").Trim().ToLowerInvariant();
                if (s == "healthy" || s == "unknown") { state = s; break; }
                if (s == "timeout") state = "timeout"; else state = "failed";
            }

            h.State = state;
            h.Attempts = attempts;
            if (state == "healthy")
            {
                h.LatencyMs = (last != null && last.LatencyMs >= 0) ? last.LatencyMs : 0;
                h.Error = "";
                h.Summary = "Healthy \u00B7 " + Math.Round(h.LatencyMs) + "ms";
            }
            else if (state == "unknown")
            {
                h.Error = last.Error ?? "";
                h.Summary = "Unknown: " + h.Error;
            }
            else if (state == "timeout")
            {
                h.LatencyMs = -1;
                h.Error = last != null ? (last.Error ?? "") : "";
                h.Summary = "Timeout (" + attempts + (attempts == 1 ? " attempt" : " attempts") + ")";
            }
            else
            {
                h.LatencyMs = -1;
                h.Error = last != null ? (last.Error ?? "") : "";
                h.Summary = "Failed (" + attempts + (attempts == 1 ? " attempt" : " attempts") + ")";
                if (h.Error != "") h.Summary += ": " + h.Error;
            }
            return h;
        }

        public List<ServiceHealth> CheckAll(DateTime nowUtc)
        {
            List<ServiceHealth> list = new List<ServiceHealth>();
            for (int i = 0; i < Targets.Count; i++)
            {
                string id = Targets[i] == null ? null : Targets[i].Id;
                list.Add(CheckOne(id, nowUtc));
            }
            return list;
        }

        // Read-only probe: HTTP HEAD for http/https, TCP connect for tcp://.
        // Docker container names are never queried through the Docker CLI and services are never restarted.
        public static ServiceProbeResult DefaultProbe(ServiceTarget target, int timeoutMs)
        {
            ServiceProbeResult r = new ServiceProbeResult();
            r.State = "failed";
            r.LatencyMs = -1;
            if (target == null) { r.Error = "Target is null"; return r; }

            string reason;
            if (!IsAllowedEndpoint(target.Kind, target.Endpoint, out reason)) { r.Error = reason; return r; }

            int ms = Math.Max(MinTimeoutMs, Math.Min(MaxTimeoutMs, timeoutMs));
            string k = (target.Kind ?? "").Trim().ToLowerInvariant();
            string ep = (target.Endpoint ?? "").Trim();

            if (k == "docker")
            {
                bool http = ep.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || ep.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                if (!http) { r.State = "unknown"; r.Error = "Container probe unavailable (read-only)"; return r; }
            }

            Uri u;
            if (!Uri.TryCreate(ep, UriKind.Absolute, out u)) { r.Error = "Endpoint is not a valid URI"; return r; }
            string scheme = (u.Scheme ?? "").ToLowerInvariant();
            if (scheme == "http" || scheme == "https") return HttpProbe(u, ms);
            if (scheme == "tcp") return TcpProbe(u, ms);
            r.Error = "Unsupported probe scheme";
            return r;
        }

        // 501 is a live server that does not know HEAD, such as a small Python one.
        static ServiceProbeResult HttpProbe(Uri u, int timeoutMs)
        {
            ServiceProbeResult r = new ServiceProbeResult();
            r.State = "failed";
            r.LatencyMs = -1;
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;   // off by default here; most servers refuse less
                HttpWebRequest q = (HttpWebRequest)WebRequest.Create(u);
                q.Method = "HEAD";
                q.Timeout = timeoutMs;
                q.ReadWriteTimeout = timeoutMs;
                q.AllowAutoRedirect = false;
                q.UserAgent = "Vizor";
                using (WebResponse resp = q.GetResponse())
                {
                    HttpWebResponse hr = resp as HttpWebResponse;
                    int code = hr == null ? 200 : (int)hr.StatusCode;
                    if (code < 500 || code == 501) { r.State = "healthy"; r.LatencyMs = w.Elapsed.TotalMilliseconds; r.Error = ""; return r; }
                    r.State = "failed"; r.Error = "HTTP " + code;
                    return r;
                }
            }
            catch (WebException e)
            {
                HttpWebResponse hr = e.Response as HttpWebResponse;
                if (hr != null)
                {
                    int code = (int)hr.StatusCode;
                    hr.Close();
                    if (code < 500 || code == 501) { r.State = "healthy"; r.LatencyMs = w.Elapsed.TotalMilliseconds; r.Error = ""; return r; }
                    r.State = "failed"; r.Error = "HTTP " + code;
                    return r;
                }
                if (e.Status == WebExceptionStatus.Timeout) { r.State = "timeout"; r.LatencyMs = -1; r.Error = "Timed out"; return r; }
                r.State = "failed"; r.LatencyMs = -1; r.Error = e.Status.ToString();
                return r;
            }
            catch (Exception e)
            {
                r.State = "failed"; r.LatencyMs = -1; r.Error = e.GetType().Name;
                return r;
            }
        }

        static ServiceProbeResult TcpProbe(Uri u, int timeoutMs)
        {
            ServiceProbeResult r = new ServiceProbeResult();
            r.State = "failed";
            r.LatencyMs = -1;
            int port = u.Port;
            if (port <= 0 || port > 65535) { r.Error = "Missing port"; return r; }
            if (u.Host != "localhost") return TcpProbe(IPAddress.Parse(u.Host), port, timeoutMs);
            // A server on localhost may listen on either address; asking both keeps the wait to one timeout.
            Task<ServiceProbeResult>[] both = new[] { IPAddress.Loopback, IPAddress.IPv6Loopback }.Select(x => Task.Run(() => TcpProbe(x, port, timeoutMs))).ToArray();
            ServiceProbeResult first = both[Task.WaitAny(both)].Result;
            if (first.State == "healthy") return first;
            return both[1].Result.State == "healthy" ? both[1].Result : both[0].Result;
        }

        static ServiceProbeResult TcpProbe(IPAddress addr, int port, int timeoutMs)
        {
            ServiceProbeResult r = new ServiceProbeResult();
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using (Socket s = new Socket(addr.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
                {
                    IAsyncResult ar = s.BeginConnect(addr, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) { r.State = "timeout"; r.LatencyMs = -1; r.Error = "Timed out"; return r; }
                    s.EndConnect(ar);
                    r.State = "healthy";
                    r.LatencyMs = w.Elapsed.TotalMilliseconds;
                    r.Error = "";
                    return r;
                }
            }
            catch (SocketException e)
            {
                r.State = "failed"; r.LatencyMs = -1; r.Error = e.SocketErrorCode.ToString();
                return r;
            }
            catch (Exception e)
            {
                r.State = "failed"; r.LatencyMs = -1; r.Error = e.GetType().Name;
                return r;
            }
        }
    }
}
