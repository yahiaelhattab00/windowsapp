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

namespace ElhattabXRay
{
    /// <summary>Updates from this repository's GitHub Releases tagged "xr-v1.2.3"
    /// (Elhattab Portals releases are tagged "v1.2.3" and are ignored).</summary>
    public static class Updater
    {
        const string Repo = "yahiaelhattab00/windowsapp";
        const string TagPrefix = "xr-v";
        const string ZipName = "ElhattabXRay.zip";
        public const string TaskName = "Elhattab X-Ray";

        static readonly HttpClient Http = MakeHttp();
        static HttpClient MakeHttp()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("ElhattabXRay-Updater/1.0");
            h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return h;
        }

        static string Root { get { return Path.Combine(Settings.Dir, "update"); } }
        static string NewDir { get { return Path.Combine(Root, "new"); } }
        static string Marker { get { return Path.Combine(Root, "ready.txt"); } }
        static string RB { get { return Path.Combine(Settings.Dir, "rollback"); } }
        static string RBPending { get { return Path.Combine(RB, "pending.txt"); } }
        static string RBTries { get { return Path.Combine(RB, "tries.txt"); } }
        static string RBBlocked { get { return Path.Combine(RB, "blocked.txt"); } }
        static string RBBackup { get { return Path.Combine(RB, "backup"); } }

        static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }

        static Version ReadVer(string file)
        {
            try { Version v; return File.Exists(file) && Version.TryParse(File.ReadAllText(file).Trim(), out v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : null; }
            catch { return null; }
        }

        /// <summary>Called first thing at start (like Elhattab Portals). After an update, counts starts that never became healthy;
        /// on the 3rd one it puts the previous version back and never downloads that version again. True = exit now.</summary>
        public static bool Guard()
        {
            try
            {
                var pv = ReadVer(RBPending);
                if (pv == null) return false;
                if (pv != Current) { File.Delete(RBPending); if (File.Exists(RBTries)) File.Delete(RBTries); return false; }
                int tries = 0;
                try { if (File.Exists(RBTries)) int.TryParse(File.ReadAllText(RBTries).Trim(), out tries); } catch { }
                tries++;
                File.WriteAllText(RBTries, tries.ToString());
                if (tries < 3) return false;
                if (!File.Exists(Path.Combine(RBBackup, "ElhattabXRay.exe"))) { File.Delete(RBPending); return false; }
                File.WriteAllText(RBBlocked, pv.ToString());
                File.Delete(RBPending); File.Delete(RBTries);
                try { if (Directory.Exists(Root)) Directory.Delete(Root, true); } catch { }
                Log.Write("Version " + pv + " kept failing to start: going back to the previous version");
                string bat = Path.Combine(RB, "rollback.cmd");
                string exe = Path.Combine(AppDir, "ElhattabXRay.exe");
                File.WriteAllText(bat,
                    "@echo off\r\nset tries=0\r\n:wait\r\nping 127.0.0.1 -n 2 >nul\r\nset /a tries+=1\r\n" +
                    "xcopy \"" + RBBackup + "\\*\" \"" + AppDir + "\\\" /E /Y /I /Q >nul 2>&1\r\n" +
                    "if errorlevel 1 if %tries% LSS 15 goto wait\r\n" +
                    "start \"\" \"" + exe + "\"\r\n");
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                return true;
            }
            catch { return false; }
        }

        /// <summary>The new version started fine: stop counting.</summary>
        public static void MarkHealthy()
        {
            try { if (File.Exists(RBPending)) File.Delete(RBPending); if (File.Exists(RBTries)) File.Delete(RBTries); } catch { }
        }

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

        // GitHub only counts a check against its hourly limit when something changed (the "ETag" answer), so checking often is fine
        static string etag, lastJson;
        static async Task<string> Releases()
        {
            var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, "https://api.github.com/repos/" + Repo + "/releases?per_page=30");
            if (etag != null && lastJson != null) req.Headers.TryAddWithoutValidation("If-None-Match", etag);
            using (var resp = await Http.SendAsync(req).ConfigureAwait(false))
            {
                if (resp.StatusCode == System.Net.HttpStatusCode.NotModified && lastJson != null) return lastJson;
                resp.EnsureSuccessStatusCode();
                lastJson = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                etag = resp.Headers.ETag != null ? resp.Headers.ETag.ToString() : null;
                return lastJson;
            }
        }

        public class Result { public string State; public string Version; public string Msg; }   // none | ready | error

        public static async Task<Result> CheckAndDownload()
        {
            try
            {
                var pending = PendingVersion();
                string json = await Releases().ConfigureAwait(false);
                var list = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Dictionary<string, object>>>(json);
                Dictionary<string, object> best = null; Version bestV = null;
                foreach (var rel in list)
                {
                    if (rel.ContainsKey("draft") && Convert.ToBoolean(rel["draft"])) continue;
                    if (rel.ContainsKey("prerelease") && Convert.ToBoolean(rel["prerelease"])) continue;
                    var v = Parse(Convert.ToString(rel["tag_name"]));
                    if (v != null && (bestV == null || v > bestV)) { bestV = v; best = rel; }
                }
                if (pending != null && (best == null || bestV <= Version.Parse(pending))) return new Result { State = "ready", Version = pending };   // already downloaded, nothing newer
                if (best == null || bestV <= Current) return new Result { State = "none", Msg = "You have the latest version (" + CurrentText + ")." };
                var blocked = ReadVer(RBBlocked);
                if (blocked != null && bestV <= blocked) return new Result { State = "none", Msg = "Version " + bestV + " failed to start on this PC and was skipped." };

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
                if (!File.Exists(Path.Combine(NewDir, "ElhattabXRay.exe"))) { Directory.Delete(Root, true); return new Result { State = "error", Msg = "The update file was incomplete and was ignored." }; }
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
                try
                {
                    if (Directory.Exists(RB)) Directory.Delete(RB, true);       // keep a copy of the working version for rollback
                    CopyDir(AppDir, RBBackup);
                    File.WriteAllText(RBPending, File.ReadAllText(Marker).Trim());
                    File.WriteAllText(RBTries, "0");
                }
                catch (Exception ex) { Log.Write("No rollback copy made", ex); }
                Log.Write("Installing update " + PendingVersion());
                string bat = Path.Combine(Root, "apply.cmd");
                string exe = Path.Combine(AppDir, "ElhattabXRay.exe");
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
}
