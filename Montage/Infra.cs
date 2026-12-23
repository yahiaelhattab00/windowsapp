using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ElhattabMontage
{
    /// <summary>Settings and log for this Windows user: %LOCALAPPDATA%\ElhattabMontage.</summary>
    public static class AppData
    {
        public static string Dir
        {
            get
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ElhattabMontage");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        static string StyleFile { get { return Path.Combine(Dir, "style.txt"); } }
        static string PrefsFile { get { return Path.Combine(Dir, "prefs.txt"); } }

        public static Style LoadStyle()
        {
            try { return File.Exists(StyleFile) ? Style.Load(File.ReadAllText(StyleFile)) : new Style(); }
            catch { return new Style(); }
        }

        public static void SaveStyle(Style st)
        {
            try { File.WriteAllText(StyleFile, st.Save()); } catch (Exception ex) { Log.Write("Could not save style", ex); }
        }

        static Dictionary<string, string> _prefs;
        static Dictionary<string, string> Prefs
        {
            get
            {
                if (_prefs != null) return _prefs;
                _prefs = new Dictionary<string, string>();
                try
                {
                    if (File.Exists(PrefsFile))
                        foreach (var line in File.ReadAllLines(PrefsFile))
                        {
                            int eq = line.IndexOf('=');
                            if (eq > 0) _prefs[line.Substring(0, eq)] = line.Substring(eq + 1);
                        }
                }
                catch { }
                return _prefs;
            }
        }

        public static string Get(string key, string def = "")
        {
            string v; return Prefs.TryGetValue(key, out v) ? v : def;
        }

        public static void Set(string key, string value)
        {
            Prefs[key] = (value ?? "").Replace("\r", "").Replace("\n", " ");
            try
            {
                var lines = new List<string>();
                foreach (var kv in Prefs) lines.Add(kv.Key + "=" + kv.Value);
                File.WriteAllLines(PrefsFile, lines);
            }
            catch { }
        }
    }

    public static class Log
    {
        public static void Write(string msg, Exception ex = null)
        {
            try
            {
                string f = Path.Combine(AppData.Dir, "log.txt");
                if (File.Exists(f) && new FileInfo(f).Length > 512 * 1024) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + (ex != null ? ": " + ex : "") + Environment.NewLine);
            }
            catch { }
            if (ex != null) Activity.Error(msg, ex);
        }
    }

    /// <summary>Updates from this repository's GitHub Releases tagged "mt-v1.2.3".</summary>
    public static class Updater
    {
        const string Repo = "yahiaelhattab00/windowsapp";
        const string TagPrefix = "mt-v";
        const string ZipName = "ElhattabMontage.zip";
        const string ExeName = "ElhattabMontage.exe";

        static readonly HttpClient Http = MakeHttp();
        static HttpClient MakeHttp()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("ElhattabMontage-Updater/1.0");
            h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return h;
        }

        static string Root { get { return Path.Combine(AppData.Dir, "update"); } }
        static string NewDir { get { return Path.Combine(Root, "new"); } }
        static string Marker { get { return Path.Combine(Root, "ready.txt"); } }
        public static string AppDir { get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); } }

        public static Version Current
        {
            get { var v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0)); }
        }
        public static string CurrentText { get { return Current.ToString(); } }

        static Version Parse(string tag)
        {
            tag = (tag ?? "").Trim();
            if (!tag.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase)) return null;
            Version v;
            return Version.TryParse(tag.Substring(TagPrefix.Length), out v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : null;
        }

        public static string PendingVersion()
        {
            try
            {
                if (!File.Exists(Marker) || !Directory.Exists(NewDir)) return null;
                Version v; if (!Version.TryParse(File.ReadAllText(Marker).Trim(), out v)) return null;
                return v > Current ? v.ToString() : null;
            }
            catch { return null; }
        }

        /// <summary>Returns the new version's number once it is downloaded and ready, or null.</summary>
        public static async Task<string> CheckAndDownload()
        {
            try
            {
                var pending = PendingVersion();
                if (pending != null) return pending;

                string json = await Http.GetStringAsync("https://api.github.com/repos/" + Repo + "/releases?per_page=40").ConfigureAwait(false);
                var list = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Dictionary<string, object>>>(json);
                Dictionary<string, object> best = null; Version bestV = null;
                foreach (var rel in list)
                {
                    if (rel.ContainsKey("draft") && Convert.ToBoolean(rel["draft"])) continue;
                    if (rel.ContainsKey("prerelease") && Convert.ToBoolean(rel["prerelease"])) continue;
                    var v = Parse(Convert.ToString(rel["tag_name"]));
                    if (v != null && (bestV == null || v > bestV)) { bestV = v; best = rel; }
                }
                if (best == null || bestV <= Current) return null;

                string zipUrl = null, shaUrl = null;
                foreach (var a in (System.Collections.IEnumerable)best["assets"])
                {
                    var d = (Dictionary<string, object>)a;
                    string name = Convert.ToString(d["name"]), url = Convert.ToString(d["browser_download_url"]);
                    if (name == ZipName) zipUrl = url;
                    else if (name == ZipName + ".sha256") shaUrl = url;
                }
                if (zipUrl == null || shaUrl == null) return null;

                if (Directory.Exists(Root)) Directory.Delete(Root, true);
                Directory.CreateDirectory(Root);
                byte[] data = await Http.GetByteArrayAsync(zipUrl).ConfigureAwait(false);
                string expected = (await Http.GetStringAsync(shaUrl).ConfigureAwait(false)).Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
                string actual;
                using (var sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
                if (actual != expected) { Directory.Delete(Root, true); Log.Write("Update " + bestV + " was damaged; ignored"); return null; }

                string zip = Path.Combine(Root, "update.zip");
                File.WriteAllBytes(zip, data);
                ZipFile.ExtractToDirectory(zip, NewDir);
                File.Delete(zip);
                if (!File.Exists(Path.Combine(NewDir, ExeName))) { Directory.Delete(Root, true); return null; }
                File.WriteAllText(Marker, bestV.ToString());
                return bestV.ToString();
            }
            catch (Exception ex)
            {
                Log.Write("Update check failed", ex);
                return null;
            }
        }

        /// <summary>Copies the downloaded version over this one and opens it again. The caller must exit right after true.</summary>
        public static bool ApplyPending()
        {
            try
            {
                if (PendingVersion() == null) return false;
                string bat = Path.Combine(Root, "apply.cmd");
                string exe = Path.Combine(AppDir, ExeName);
                string script =
                    "@echo off\r\n" +
                    "set tries=0\r\n" +
                    ":wait\r\n" +
                    "ping 127.0.0.1 -n 2 >nul\r\n" +
                    "set /a tries+=1\r\n" +
                    "xcopy \"" + NewDir + "\\*\" \"" + AppDir + "\\\" /E /Y /I /Q >nul 2>&1\r\n" +
                    "if errorlevel 1 if %tries% LSS 15 goto wait\r\n" +
                    "rd /s /q \"" + NewDir + "\" >nul 2>&1\r\n" +
                    "del \"" + Marker + "\" >nul 2>&1\r\n" +
                    "start \"\" \"" + exe + "\"\r\n";
                File.WriteAllText(bat, script);
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                return true;
            }
            catch (Exception ex) { Log.Write("Could not apply update", ex); return false; }
        }
    }

    /// <summary>Lets a double-click on a .emontage file open it in the app (for this Windows user only).</summary>
    public static class FileTypes
    {
        public static void Register()
        {
            try
            {
                string exe = System.Windows.Forms.Application.ExecutablePath;
                using (var ext = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProjectFile.Ext))
                    ext.SetValue("", "ElhattabMontage.Project");
                using (var type = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\ElhattabMontage.Project"))
                {
                    type.SetValue("", "Elhattab Montage project");
                    using (var icon = type.CreateSubKey("DefaultIcon")) icon.SetValue("", "\"" + exe + "\",0");
                    using (var cmd = type.CreateSubKey(@"shell\open\command"))
                    {
                        string want = "\"" + exe + "\" \"%1\"";
                        if ((cmd.GetValue("") as string) == want) return;
                        cmd.SetValue("", want);
                    }
                }
                SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex) { Log.Write("Could not register .emontage", ex); }
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll")]
        static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
    }
}
