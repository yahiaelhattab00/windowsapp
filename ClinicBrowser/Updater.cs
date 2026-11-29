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

namespace ElhattabPortals
{
    /// <summary>Checks GitHub Releases, downloads + verifies the zip, and swaps the files when the app restarts.</summary>
    public static class Updater
    {
        const string Repo = "yahiaelhattab00/windowsapp";
        static readonly HttpClient Http = MakeHttp();
        static HttpClient MakeHttp()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("ElhattabPortals-Updater/1.0");
            h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return h;
        }

        static string Root { get { return Path.Combine(AppConfig.Dir, "update"); } }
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
            Version v;
            return Version.TryParse((tag ?? "").Trim().TrimStart('v', 'V'), out v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : null;
        }

        /// <summary>Version waiting to be installed (downloaded earlier), or null.</summary>
        public static string PendingVersion()
        {
            try
            {
                if (!File.Exists(Marker) || !Directory.Exists(NewDir)) return null;
                var v = Parse(File.ReadAllText(Marker).Trim());
                return (v != null && v > Current) ? "v" + v : null;
            }
            catch { return null; }
        }

        public class Result { public string State; public string Version; public string Msg; }   // State: none | ready | error

        /// <summary>Looks for a newer release, downloads and verifies it. Never throws.</summary>
        public static async Task<Result> CheckAndDownload()
        {
            try
            {
                var pending = PendingVersion();
                if (pending != null) return new Result { State = "ready", Version = pending };

                string json = await Http.GetStringAsync("https://api.github.com/repos/" + Repo + "/releases/latest").ConfigureAwait(false);
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var rel = ser.Deserialize<Dictionary<string, object>>(json);
                string tag = Convert.ToString(rel["tag_name"]);
                var v = Parse(tag);
                if (v == null || v <= Current) return new Result { State = "none", Msg = "You have the latest version (" + CurrentText + ")." };

                string zipUrl = null, shaUrl = null;
                foreach (var a in (System.Collections.IEnumerable)rel["assets"])
                {
                    var d = (Dictionary<string, object>)a;
                    string name = Convert.ToString(d["name"]), url = Convert.ToString(d["browser_download_url"]);
                    if (name == "ElhattabPortals.zip") zipUrl = url;
                    else if (name == "ElhattabPortals.zip.sha256") shaUrl = url;
                }
                if (zipUrl == null || shaUrl == null) return new Result { State = "error", Msg = "Release " + tag + " has no update file yet." };

                if (Directory.Exists(Root)) Directory.Delete(Root, true);
                Directory.CreateDirectory(Root);
                string zip = Path.Combine(Root, "update.zip");
                byte[] data = await Http.GetByteArrayAsync(zipUrl).ConfigureAwait(false);
                string expected = (await Http.GetStringAsync(shaUrl).ConfigureAwait(false)).Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
                string actual;
                using (var sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
                if (actual != expected) { Directory.Delete(Root, true); return new Result { State = "error", Msg = "The downloaded update was damaged and was ignored." }; }

                File.WriteAllBytes(zip, data);
                ZipFile.ExtractToDirectory(zip, NewDir);
                File.Delete(zip);
                if (!File.Exists(Path.Combine(NewDir, "ElhattabPortals.exe"))) { Directory.Delete(Root, true); return new Result { State = "error", Msg = "The update file was incomplete and was ignored." }; }
                File.WriteAllText(Marker, v.ToString());
                return new Result { State = "ready", Version = "v" + v };
            }
            catch (Exception ex)
            {
                return new Result { State = "error", Msg = "Could not check for updates: " + ex.Message };
            }
        }

        /// <summary>Starts the file swap and restart. The caller must exit the app right after returning true.</summary>
        public static bool ApplyPending()
        {
            try
            {
                if (PendingVersion() == null) return false;
                string bat = Path.Combine(Root, "apply.cmd");
                string exe = Path.Combine(AppDir, "ElhattabPortals.exe");
                string script =
                    "@echo off\r\n" +
                    "set tries=0\r\n" +
                    ":wait\r\n" +
                    "ping 127.0.0.1 -n 2 >nul\r\n" +
                    "set /a tries+=1\r\n" +
                    "xcopy \"" + NewDir + "\\*\" \"" + AppDir + "\\\" /E /Y /I /Q >nul 2>&1\r\n" +
                    "if errorlevel 1 if %tries% LSS 15 goto wait\r\n" +
                    "rd /s /q \"" + Root + "\\new\" >nul 2>&1\r\n" +
                    "del \"" + Marker + "\" >nul 2>&1\r\n" +
                    "start \"\" \"" + exe + "\"\r\n";
                File.WriteAllText(bat, script);
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                return true;
            }
            catch { return false; }
        }
    }
}
