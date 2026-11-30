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

namespace KPSensorHelper
{
    /// <summary>Updates from this repository's GitHub Releases tagged "kp-v1.2.3"
    /// (Elhattab Portals releases are tagged "v1.2.3" and are ignored).</summary>
    public static class Updater
    {
        const string Repo = "yahiaelhattab00/windowsapp";
        const string TagPrefix = "kp-v";
        const string ZipName = "KPSensorHelper.zip";
        public const string TaskName = "KP Sensor Helper";

        static readonly HttpClient Http = MakeHttp();
        static HttpClient MakeHttp()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("KPSensorHelper-Updater/1.0");
            h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return h;
        }

        static string Root { get { return Path.Combine(Settings.Dir, "update"); } }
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

        public class Result { public string State; public string Version; public string Msg; }   // none | ready | error

        public static async Task<Result> CheckAndDownload()
        {
            try
            {
                var pending = PendingVersion();
                if (pending != null) return new Result { State = "ready", Version = pending };

                string json = await Http.GetStringAsync("https://api.github.com/repos/" + Repo + "/releases?per_page=30").ConfigureAwait(false);
                var list = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Dictionary<string, object>>>(json);
                Dictionary<string, object> best = null; Version bestV = null;
                foreach (var rel in list)
                {
                    if (rel.ContainsKey("draft") && Convert.ToBoolean(rel["draft"])) continue;
                    if (rel.ContainsKey("prerelease") && Convert.ToBoolean(rel["prerelease"])) continue;
                    var v = Parse(Convert.ToString(rel["tag_name"]));
                    if (v != null && (bestV == null || v > bestV)) { bestV = v; best = rel; }
                }
                if (best == null || bestV <= Current) return new Result { State = "none", Msg = "You have the latest version (" + CurrentText + ")." };

                string zipUrl = null, shaUrl = null;
                foreach (var a in (System.Collections.IEnumerable)best["assets"])
                {
                    var d = (Dictionary<string, object>)a;
                    string name = Convert.ToString(d["name"]), url = Convert.ToString(d["browser_download_url"]);
                    if (name == ZipName) zipUrl = url;
                    else if (name == ZipName + ".sha256") shaUrl = url;
                }
                if (zipUrl == null || shaUrl == null) return new Result { State = "error", Msg = "Version " + bestV + " has no update file yet." };

                if (Directory.Exists(Root)) Directory.Delete(Root, true);
                Directory.CreateDirectory(Root);
                byte[] data = await Http.GetByteArrayAsync(zipUrl).ConfigureAwait(false);
                string expected = (await Http.GetStringAsync(shaUrl).ConfigureAwait(false)).Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
                string actual;
                using (var sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
                if (actual != expected) { Directory.Delete(Root, true); return new Result { State = "error", Msg = "The downloaded update was damaged and was ignored." }; }

                string zip = Path.Combine(Root, "update.zip");
                File.WriteAllBytes(zip, data);
                ZipFile.ExtractToDirectory(zip, NewDir);
                File.Delete(zip);
                if (!File.Exists(Path.Combine(NewDir, "KPSensorHelper.exe"))) { Directory.Delete(Root, true); return new Result { State = "error", Msg = "The update file was incomplete and was ignored." }; }
                File.WriteAllText(Marker, bestV.ToString());
                return new Result { State = "ready", Version = bestV.ToString() };
            }
            catch (Exception ex)
            {
                return new Result { State = "error", Msg = "Could not check for updates: " + ex.Message };
            }
        }

        /// <summary>Swaps in the downloaded files and restarts through the scheduled task (stays admin, no prompt).
        /// The caller must exit right after this returns true.</summary>
        public static bool ApplyPending()
        {
            try
            {
                if (PendingVersion() == null) return false;
                string bat = Path.Combine(Root, "apply.cmd");
                string exe = Path.Combine(AppDir, "KPSensorHelper.exe");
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
                    "schtasks /run /tn \"" + TaskName + "\" >nul 2>&1 || start \"\" \"" + exe + "\"\r\n";
                File.WriteAllText(bat, script);
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                return true;
            }
            catch (Exception ex) { Log.Write("Could not apply update", ex); return false; }
        }
    }
}
