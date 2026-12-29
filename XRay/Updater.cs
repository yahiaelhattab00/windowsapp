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
            string toFull = Path.GetFullPath(to).TrimEnd('\\'), dataFull = Path.GetFullPath(Settings.Dir).TrimEnd('\\');
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(from))
            {
                string full = Path.GetFullPath(d).TrimEnd('\\');
                // never copy a folder into itself (the safety copy or the settings folder inside the program folder)
                if (full.Equals(toFull, StringComparison.OrdinalIgnoreCase) || toFull.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase)
                    || full.Equals(dataFull, StringComparison.OrdinalIgnoreCase) || dataFull.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
            }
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
                if (tries < 4) return false;          // 2 normal starts, then a safe start (extras paused), then go back
                // a power cut can leave this copy blank: then the clean copy kept for self-repair (the last version that ran well) is used
                string back = ElhattabRepair.RepairKit.Usable(RBBackup, "ElhattabXRay.exe") ? RBBackup : ElhattabRepair.RepairKit.Good("xray");
                if (back == null) { File.Delete(RBPending); return false; }
                File.WriteAllText(RBBlocked, pv.ToString());
                File.Delete(RBPending); File.Delete(RBTries);
                try { if (Directory.Exists(Root)) Directory.Delete(Root, true); } catch { }
                Log.Write("Version " + pv + " kept failing to start: going back to the previous version");
                try { File.WriteAllText(Path.Combine(RB, "went-back.txt"), pv.ToString()); } catch { }
                string bat = Path.Combine(RB, "rollback.cmd");
                string exe = Path.Combine(AppDir, "ElhattabXRay.exe");
                ElhattabRepair.RepairKit.Busy("xray");
                File.WriteAllText(bat,
                    "@echo off\r\nchcp 65001 >nul\r\ntaskkill /IM ElhattabSensor.exe /F >nul 2>&1\r\nset tries=0\r\n:wait\r\nping 127.0.0.1 -n 2 >nul\r\nset /a tries+=1\r\ndel \"" + ListFile + "\" >nul 2>&1\r\n" +
                    "xcopy \"" + back + "\\*\" \"" + AppDir + "\\\" /E /Y /I /Q >nul 2>&1\r\n" +
                    "if errorlevel 1 if %tries% LSS 15 goto wait\r\n" +
                    ElhattabRepair.RepairKit.SettleLines(AppDir, "wait", 15) +
                    "start \"\" \"" + exe + "\"\r\n");
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                return true;
            }
            catch { return false; }
        }

        /// <summary>The version that was put back after a newer one kept failing to start, once (then forgotten).</summary>
        public static string WentBackFrom()
        {
            try
            {
                string f = Path.Combine(RB, "went-back.txt");
                if (!File.Exists(f)) return null;
                string v = File.ReadAllText(f).Trim(); File.Delete(f);
                return v;
            }
            catch { return null; }
        }

        static string ListFile { get { return Path.Combine(AppDir, ElhattabRepair.RepairKit.ListName); } }

        /// <summary>The new version started fine: stop counting.</summary>
        public static void MarkHealthy()
        {
            try { if (File.Exists(RBPending)) File.Delete(RBPending); if (File.Exists(RBTries)) File.Delete(RBTries); } catch { }
        }

        /// <summary>Keeps the repair helper and a clean copy of this version ready, and notes a repair it made (Repair/).</summary>
        public static void SelfRepair()
        {
            string fixedNow = ElhattabRepair.RepairKit.TakeRepaired("xray");
            if (fixedNow != null) { Log.Write("The app was damaged and repaired itself: " + fixedNow); Activity.Error("self-repair", fixedNow); }
            ElhattabRepair.RepairKit.Care("xray", AppDir, CurrentText, s => Log.Write(s));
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

        static string FailedFile { get { return Path.Combine(Root, "failed.txt"); } }
        /// <summary>How often copying the downloaded update in failed, and when last.</summary>
        static int Failures(out DateTime last)
        {
            last = DateTime.MinValue;
            try
            {
                if (!File.Exists(FailedFile)) return 0;
                last = File.GetLastWriteTime(FailedFile);
                return File.ReadAllLines(FailedFile).Length;
            }
            catch { return 0; }
        }

        static string AutoFile { get { return Path.Combine(Settings.Dir, "update-auto.txt"); } }
        /// <summary>Installing by itself (not at a start, not on a click) at most once every 6 hours.</summary>
        public static bool AutoInstallAllowed()
        {
            try { return !File.Exists(AutoFile) || (DateTime.Now - File.GetLastWriteTime(AutoFile)).TotalHours >= 6; }
            catch { return true; }
        }
        public static void NoteAutoInstall()
        {
            try { File.WriteAllText(AutoFile, DateTime.Now.ToString("o")); } catch { }
        }

        public static string PendingVersion()
        {
            try
            {
                if (!File.Exists(Marker) || !Directory.Exists(NewDir)) return null;
                DateTime last; int failed = Failures(out last);
                if (failed >= 3 && (DateTime.Now - last).TotalHours < 6) return null;     // copying failed 3 times: rest a while, don't restart over and over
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

        /// <summary>Runs work on its own thread at the lowest priority.</summary>
        static Task<T> Low<T>(Func<T> work)
        {
            var tcs = new TaskCompletionSource<T>();
            var t = new System.Threading.Thread(() =>
            {
                try { tcs.SetResult(work()); } catch (Exception ex) { tcs.SetException(ex); }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.Lowest, Name = "Update unpack" };
            t.Start();
            return tcs.Task;
        }

        public class Result { public string State; public string Version; public string Msg; }   // none | ready | error

        static readonly System.Threading.SemaphoreSlim gate = new System.Threading.SemaphoreSlim(1, 1);

        /// <summary>Right at start, before the window: looks for a newer version in the background, so a version that
        /// crashes still downloads its fix (it is installed at the next start, or straight away if this one crashes).</summary>
        public static void CheckEarly()
        {
            Task.Run(async () =>
            {
                try
                {
                    var r = await CheckAndDownload().ConfigureAwait(false);
                    if (r.State == "ready") Log.Write("Update " + r.Version + " downloaded at start");
                    else if (r.State == "error") Log.Write(r.Msg);
                }
                catch (Exception ex) { Log.Write("Early update check", ex); }
            });
        }

        public static async Task<Result> CheckAndDownload()
        {
            if (!await gate.WaitAsync(TimeSpan.FromMinutes(6)).ConfigureAwait(false)) return new Result { State = "none", Msg = "An update check is already running." };
            try { return await CheckAndDownloadNow().ConfigureAwait(false); }
            finally { gate.Release(); }
        }

        static async Task<Result> CheckAndDownloadNow()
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
                DateTime lastFail;
                if (pending == null && Failures(out lastFail) >= 3 && (DateTime.Now - lastFail).TotalHours < 6 && File.Exists(Marker) && bestV != null && bestV.ToString() == File.ReadAllText(Marker).Trim())
                    return new Result { State = "error", Msg = "Update " + bestV + " is downloaded but its files couldn't be copied in. It is tried again later." };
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
                // checking and unpacking run at the lowest priority, so a slower PC doesn't lag while an update arrives
                bool good = await Low(() =>
                {
                    string actual;
                    using (var sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
                    if (actual != expected) return false;
                    string zip = Path.Combine(Root, "update.zip");
                    File.WriteAllBytes(zip, data);
                    ZipFile.ExtractToDirectory(zip, NewDir);
                    ElhattabRepair.RepairKit.Flush(NewDir);          // really on the disk before it counts as downloaded
                    File.Delete(zip);
                    return true;
                }).ConfigureAwait(false);
                data = null;
                if (!good) { Directory.Delete(Root, true); return new Result { State = "error", Msg = "The downloaded update was damaged and was ignored." }; }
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
                if (!ElhattabRepair.RepairKit.Usable(NewDir, "ElhattabXRay.exe"))
                {
                    Log.Write("The downloaded update is damaged (a power cut?): it is downloaded again");
                    Directory.Delete(Root, true);
                    return false;
                }
                try
                {
                    // keep a copy of the working version for rollback (a second try of the same update keeps the first, clean copy)
                    string want = File.ReadAllText(Marker).Trim();
                    bool again = File.Exists(FailedFile) && File.Exists(Path.Combine(RBBackup, "ElhattabXRay.exe"));
                    if (!again)
                    {
                        if (Directory.Exists(RB)) Directory.Delete(RB, true);
                        CopyDir(AppDir, RBBackup);
                    }
                    File.WriteAllText(RBPending, want);
                    File.WriteAllText(RBTries, "0");
                }
                catch (Exception ex) { Log.Write("No rollback copy made", ex); }
                Log.Write("Installing update " + PendingVersion());
                string bat = Path.Combine(Root, "apply.cmd");
                string exe = Path.Combine(AppDir, "ElhattabXRay.exe");
                // the sensor service runs from the app's folder: stop it so its file can be replaced. If the files still
                // can't be copied in, the download is kept (failed.txt) and tried again later, instead of being thrown away.
                string script =
                    "@echo off\r\nchcp 65001 >nul\r\n" +
                    "taskkill /IM ElhattabSensor.exe /F >nul 2>&1\r\n" +
                    "set tries=0\r\n" +
                    ":wait\r\n" +
                    "ping 127.0.0.1 -n 2 >nul\r\n" +
                    "set /a tries+=1\r\n" +
                    "del \"" + ListFile + "\" >nul 2>&1\r\n" +          // half-copied files are never taken for a whole program
                    "xcopy \"" + NewDir + "\\*\" \"" + AppDir + "\\\" /E /Y /I /Q >nul 2>&1\r\n" +
                    "if not errorlevel 1 goto copied\r\n" +
                    "if %tries% LSS 30 goto wait\r\n" +
                    "echo %date% %time% >> \"" + FailedFile + "\"\r\n" +
                    "goto open\r\n" +
                    ":copied\r\n" +
                    ElhattabRepair.RepairKit.SettleLines(AppDir, "wait", 30) +
                    "rd /s /q \"" + NewDir + "\" >nul 2>&1\r\n" +
                    "del \"" + Marker + "\" >nul 2>&1\r\n" +
                    "del \"" + FailedFile + "\" >nul 2>&1\r\n" +
                    ":open\r\n" +
                    "start \"\" \"" + exe + "\"\r\n";
                ElhattabRepair.RepairKit.Busy("xray");
                File.WriteAllText(bat, script);
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                return true;
            }
            catch (Exception ex) { Log.Write("Could not apply update", ex); return false; }
        }
    }
}
