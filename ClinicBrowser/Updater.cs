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
        static string RB { get { return Path.Combine(AppConfig.Dir, "rollback"); } }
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

        static Version ReadVer(string file) { try { return File.Exists(file) ? Parse(File.ReadAllText(file).Trim()) : null; } catch { return null; } }

        /// <summary>Called first thing at start. After an update, counts starts that never became healthy;
        /// on the 3rd start it puts the previous version back. Returns true if the app must exit now.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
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
                // a power cut can leave this copy blank: then the clean copy kept for self-repair (the last version that ran well) is used
                string back = ElhattabRepair.RepairKit.Usable(RBBackup, "ElhattabPortals.exe") ? RBBackup : ElhattabRepair.RepairKit.Good("portals");
                if (back == null) { File.Delete(RBPending); return false; }

                File.WriteAllText(RBBlocked, pv.ToString());                     // do not download this version again
                File.Delete(RBPending); File.Delete(RBTries);
                try { if (Directory.Exists(Root)) Directory.Delete(Root, true); } catch { }
                string bat = Path.Combine(RB, "rollback.cmd");
                string exe = Path.Combine(AppDir, "ElhattabPortals.exe");
                ElhattabRepair.RepairKit.Busy("portals");
                File.WriteAllText(bat, SwapScript(back, AppDir, "", exe));
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                return true;
            }
            catch { return false; }
        }

        /// <summary>The batch file that copies the new files in once the app has closed, then opens it again.
        /// chcp 65001: the file is written as UTF-8, so folders with Arabic letters (the Windows user name) work.</summary>
        public static string SwapScript(string from, string to, string after, string exe)
        {
            return "@echo off\r\nchcp 65001 >nul\r\nset tries=0\r\n:wait\r\nping 127.0.0.1 -n 2 >nul\r\nset /a tries+=1\r\n" +
                "del \"" + Path.Combine(to, ElhattabRepair.RepairKit.ListName) + "\" >nul 2>&1\r\n" +          // half-copied files are never taken for a whole program
                "xcopy \"" + from + "\\*\" \"" + to + "\\\" /E /Y /I /Q >nul 2>&1\r\n" +
                "if errorlevel 1 if %tries% LSS 15 goto wait\r\n" + ElhattabRepair.RepairKit.SettleLines(to, "wait", 15) + after +
                "start \"\" \"" + exe + "\"\r\n";
        }

        /// <summary>The new version started fine: stop counting.</summary>
        public static void MarkHealthy()
        {
            try { if (File.Exists(RBPending)) File.Delete(RBPending); if (File.Exists(RBTries)) File.Delete(RBTries); } catch { }
        }

        /// <summary>Keeps the repair helper and a clean copy of this version ready, and notes a repair it made (Repair/).</summary>
        public static void SelfRepair()
        {
            string fixedNow = ElhattabRepair.RepairKit.TakeRepaired("portals");
            if (fixedNow != null) { Log.Write("The app was damaged and repaired itself: " + fixedNow); Activity.Error("self-repair", fixedNow); }
            ElhattabRepair.RepairKit.Care("portals", AppDir, CurrentText, s => Log.Write(s));
        }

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
        public static Task<Result> CheckAndDownload()
        {
            lock (gate)          // the timer and the button share one check, so two downloads never write the same folder
            {
                if (running == null || running.IsCompleted) running = CheckNow();
                return running;
            }
        }
        static readonly object gate = new object();
        static Task<Result> running;

        static async Task<Result> CheckNow()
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
                var blocked = ReadVer(RBBlocked);
                if (v != null && blocked != null && v <= blocked) return new Result { State = "none", Msg = "Version " + tag + " failed to start on this PC and was skipped." };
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
                ElhattabRepair.RepairKit.Flush(NewDir);          // really on the disk before it counts as downloaded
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
                if (!ElhattabRepair.RepairKit.Usable(NewDir, "ElhattabPortals.exe"))
                {
                    Log.Write("The downloaded update is damaged (a power cut?): it is downloaded again");
                    Directory.Delete(Root, true);
                    return false;
                }
                try
                {
                    if (Directory.Exists(RB)) Directory.Delete(RB, true);       // keep a copy of the working version for rollback
                    CopyDir(AppDir, RBBackup);
                    File.WriteAllText(RBPending, File.ReadAllText(Marker).Trim());
                    File.WriteAllText(RBTries, "0");
                }
                catch { }
                string bat = Path.Combine(Root, "apply.cmd");
                string exe = Path.Combine(AppDir, "ElhattabPortals.exe");
                ElhattabRepair.RepairKit.Busy("portals");
                File.WriteAllText(bat, SwapScript(NewDir, AppDir,
                    "rd /s /q \"" + NewDir + "\" >nul 2>&1\r\n" +
                    "del \"" + Marker + "\" >nul 2>&1\r\n", exe));
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                return true;
            }
            catch { return false; }
        }
    }

    /// <summary>Small error log in %AppData%\ElhattabPortals\log.txt (kept under about 400 KB).</summary>
    public static class Log
    {
        static readonly object L = new object();
        public static string FilePath { get { return Path.Combine(AppConfig.Dir, "log.txt"); } }

        public static void Write(string msg, Exception ex = null)
        {
            try
            {
                lock (L)
                {
                    Directory.CreateDirectory(AppConfig.Dir);
                    string f = FilePath;
                    if (File.Exists(f) && new FileInfo(f).Length > 200000)
                    {
                        string o = f + ".old"; if (File.Exists(o)) File.Delete(o); File.Move(f, o);
                    }
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [v" + Updater.CurrentText + "] " + msg +
                        (ex != null ? " :: " + ex.GetType().Name + ": " + ex.Message : "") + "\r\n");
                }
            }
            catch { }
            if (ex != null) Activity.Error(msg, ex);         // 1.5: every logged error is counted in the activity log
        }
    }
}
