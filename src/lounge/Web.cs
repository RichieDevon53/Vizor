using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace Vizor.Deck
{
    // Microsoft's browser control travels inside the exe. All pages that show a site share one browser and one profile.
    // Call Web.Ready() before the first method that names a browser type, and keep those types out of fields and signatures.
    static class Web
    {
        static bool told, hooked; static object shared;
        public static void Ready() { if (hooked) return; hooked = true; AppDomain.CurrentDomain.AssemblyResolve += Find; }
        static Assembly Find(object o, ResolveEventArgs e)
        {
            string n = new AssemblyName(e.Name).Name; if (!n.StartsWith("Microsoft.Web.WebView2.")) return null;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(n + ".dll")) { if (s == null) return null; byte[] b = new byte[s.Length]; s.Read(b, 0, b.Length); return Assembly.Load(b); }
        }
        static string Loader()
        {
            string arch = Environment.Is64BitProcess ? "x64" : "x86", dir = Path.Combine(ConfigStore.DataDir, "webview2", arch), f = Path.Combine(dir, "WebView2Loader.dll"); Directory.CreateDirectory(dir);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("WebView2Loader." + arch + ".dll")) if (s != null && (!File.Exists(f) || new FileInfo(f).Length != s.Length)) using (FileStream o = File.Create(f)) s.CopyTo(o);
            return dir;
        }
        // The loader folder can be told only once per process, so a second try must not tell it again.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static async Task<CoreWebView2Environment> Env()
        {
            if (shared != null) return (CoreWebView2Environment)shared; if (!told) { CoreWebView2Environment.SetLoaderDllFolderPath(Loader()); told = true; }
            CoreWebView2Environment e = await CoreWebView2Environment.CreateAsync(null, Path.Combine(ConfigStore.DataDir, "webview2", "profile"), new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
            shared = e; return e;
        }
        public static void Forget() { shared = null; }   // after the browser itself has crashed
    }
}
