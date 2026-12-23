using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ElhattabBeforeAfter
{
    /// <summary>Keeps the app up to date from this repository's GitHub Releases tagged "ba-v1.2.3": downloads in the background, checks the file,
    /// swaps the new version in and opens it again, and puts the previous version back if a new one keeps failing to start.</summary>
    public static class Updater
    {
        const string Repo = "yahiaelhattab00/windowsapp", TagPrefix = "ba-v", ZipName = "ElhattabBeforeAfter.zip", AppExe = "ElhattabBeforeAfter.exe";
        const int RestHours = 6;   // after a copy that failed

        // the self-test points these at its own folders
        public static string Home = AppData.Dir, AppDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), Opens = AppExe, Token;
        public static Version Current = Short(Assembly.GetExecutingAssembly().GetName().Version);
        public static string CurrentText { get { return Current.ToString(); } }

        static string Root { get { return Path.Combine(Home, "update"); } }
        public static string NewDir { get { return Path.Combine(Root, "new"); } }
        static string Marker { get { return Path.Combine(Root, "ready.txt"); } }
        static string Failed { get { return Path.Combine(Root, "failed.txt"); } }
        static string Back { get { return Path.Combine(Home, "rollback"); } }
        static string BackCopy { get { return Path.Combine(Back, "backup"); } }
        static string Trying { get { return Path.Combine(Back, "trying.txt"); } }
        static string Tries { get { return Path.Combine(Back, "tries.txt"); } }
        static string Blocked { get { return Path.Combine(Home, "blocked.txt"); } }
        static string WentBack { get { return Path.Combine(Home, "went-back.txt"); } }

        static Version Short(Version v) { return new Version(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0)); }
        static Version ReadVer(string file) { try { Version v; return File.Exists(file) && Version.TryParse(File.ReadAllText(file).Trim(), out v) ? Short(v) : null; } catch { return null; } }
        static void Drop(string file) { try { if (File.Exists(file)) File.Delete(file); } catch { } }

        // ================= looking and downloading =================
        public class Result { public bool Ready; public string Version, Msg = ""; }
        static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        static readonly HttpClient Http = MakeHttp();
        static HttpClient MakeHttp()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("ElhattabBeforeAfter-Updater/1.1"); h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json"); return h;
        }

        /// <summary>This app's versions in GitHub's answer that are newer than ours, newest first. Asking for "ba-v" tags only means the other apps' many releases can't push ours off the list.</summary>
        public static List<Version> Newer(string json)
        {
            var list = new List<Version>(); const string start = "refs/tags/" + TagPrefix;
            foreach (var t in new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Dictionary<string, object>>>(json))
            {
                string r = Convert.ToString(t["ref"]); Version v;
                if (r.StartsWith(start, StringComparison.Ordinal) && Version.TryParse(r.Substring(start.Length), out v) && v.Build >= 0 && v.Revision < 0 && v > Current) list.Add(v);
            }
            list.Sort(); list.Reverse(); return list;
        }

        /// <summary>The downloaded version waiting to be put in, or null.</summary>
        public static string PendingVersion()
        {
            try
            {
                if (!Directory.Exists(NewDir) || (File.Exists(Failed) && (DateTime.Now - File.GetLastWriteTime(Failed)).TotalHours < RestHours)) return null;
                var v = ReadVer(Marker); return v != null && v > Current ? v.ToString() : null;
            }
            catch { return null; }
        }

        public static async Task<Result> CheckAndDownload()
        {
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                string pending = PendingVersion(); var have = pending == null ? null : Version.Parse(pending); var blocked = ReadVer(Blocked);
                foreach (var v in Newer(await Tags().ConfigureAwait(false)))
                {
                    if (have != null && v <= have) break;
                    if (blocked != null && v <= blocked) return new Result { Msg = "Version " + v + " did not start on this PC, so it was skipped. You have " + CurrentText + "." };
                    if (File.Exists(Failed) && ReadVer(Marker) == v && (DateTime.Now - File.GetLastWriteTime(Failed)).TotalHours < RestHours) return new Result { Msg = "Version " + v + " is downloaded, but its files could not be copied in. It will be tried again later." };
                    if (await Download(v).ConfigureAwait(false)) return new Result { Ready = true, Version = v.ToString() };
                }
                if (have != null) return new Result { Ready = true, Version = pending };
                return new Result { Msg = "You have the latest version, " + CurrentText + "." };
            }
            catch (Exception ex) { Log.Write("Update check failed", ex); return new Result { Msg = "Could not check for updates. Check the internet and try again." }; }
            finally { Gate.Release(); }
        }

        static async Task<string> Tags()
        {
            using (var q = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/" + Repo + "/git/matching-refs/tags/" + TagPrefix))
            {
                if (!string.IsNullOrEmpty(Token)) q.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Token);   // only the build's self-test has one; PCs need none
                using (var r = await Http.SendAsync(q).ConfigureAwait(false)) { r.EnsureSuccessStatusCode(); return await r.Content.ReadAsStringAsync().ConfigureAwait(false); }
            }
        }

        /// <summary>False when that version's release was taken away (or its files are not up yet): the next lower one is tried.</summary>
        static async Task<bool> Download(Version v)
        {
            string url = "https://github.com/" + Repo + "/releases/download/" + TagPrefix + v + "/" + ZipName, expected;
            using (var r = await Http.GetAsync(url + ".sha256").ConfigureAwait(false)) { if (r.StatusCode == HttpStatusCode.NotFound) return false; r.EnsureSuccessStatusCode(); expected = (await r.Content.ReadAsStringAsync().ConfigureAwait(false)).Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant(); }
            byte[] data; using (var r = await Http.GetAsync(url).ConfigureAwait(false)) { if (r.StatusCode == HttpStatusCode.NotFound) return false; r.EnsureSuccessStatusCode(); data = await r.Content.ReadAsByteArrayAsync().ConfigureAwait(false); }
            string actual; using (var sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
            if (actual != expected) throw new InvalidDataException("Version " + v + " arrived damaged and was ignored");
            if (Directory.Exists(Root)) Directory.Delete(Root, true); Directory.CreateDirectory(Root);
            string zip = Path.Combine(Root, "update.zip"); File.WriteAllBytes(zip, data); ZipFile.ExtractToDirectory(zip, NewDir); File.Delete(zip);
            if (!File.Exists(Path.Combine(NewDir, AppExe))) { Directory.Delete(Root, true); throw new InvalidDataException("Version " + v + " has no program in it"); }
            File.WriteAllText(Marker, v.ToString()); Log.Write("Version " + v + " downloaded"); return true;
        }

        // ================= putting it in =================
        /// <summary>Copies the downloaded version over this one and opens the app again. The caller must close the app right after true.</summary>
        public static bool ApplyPending()
        {
            try
            {
                string v = PendingVersion(); if (v == null) return false;
                // a copy of the version that works; after a copy that failed half-way, the first copy is the good one
                if (!File.Exists(Failed) || !Directory.Exists(BackCopy)) { if (Directory.Exists(Back)) Directory.Delete(Back, true); CopyDir(AppDir, BackCopy); }
                File.WriteAllText(Trying, v); File.WriteAllText(Tries, "0"); Drop(Failed); Log.Write("Installing version " + v);
                RunCmd(Path.Combine(Root, "apply.cmd"), Swap(NewDir, "rd /s /q \"" + NewDir + "\" >nul 2>&1\r\ndel \"" + Marker + "\" >nul 2>&1\r\n", "echo failed> \"" + Failed + "\"\r\n")); return true;
            }
            catch (Exception ex) { Log.Write("Could not install the update", ex); return false; }
        }

        /// <summary>Waits for the app to close, copies the files in, opens the app. chcp 65001: the script is UTF-8, so a Windows user name in Arabic works.</summary>
        static string Swap(string from, string done, string failed)
        {
            return "@echo off\r\nchcp 65001 >nul\r\nset tries=0\r\n:wait\r\nping 127.0.0.1 -n 2 >nul\r\nset /a tries+=1\r\n" +
                "xcopy \"" + from + "\\*\" \"" + AppDir + "\\\" /E /Y /I /Q >nul 2>&1\r\nif not errorlevel 1 goto copied\r\nif %tries% LSS 15 goto wait\r\n" + failed + "goto open\r\n" +
                ":copied\r\n" + done + ":open\r\nstart \"\" \"" + Path.Combine(AppDir, Opens) + "\"\r\n";
        }
        static void RunCmd(string bat, string script)
        {
            File.WriteAllText(bat, script); Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
        }
        static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to); foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true); foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }

        // ================= going back =================
        /// <summary>First thing at start: counts starts of a new version that never got going. After 3 it puts the previous version back and never takes that one again. True = close now.</summary>
        public static bool Guard()
        {
            try
            {
                var v = ReadVer(Trying); if (v == null) return false; if (v != Current) { Drop(Trying); Drop(Tries); return false; }
                int n = 0; try { int.TryParse(File.ReadAllText(Tries).Trim(), out n); } catch { } File.WriteAllText(Tries, (++n).ToString()); if (n <= 3) return false;
                Drop(Trying); Drop(Tries); if (!File.Exists(Path.Combine(BackCopy, AppExe))) return false;
                File.WriteAllText(Blocked, v.ToString()); File.WriteAllText(WentBack, v.ToString()); Log.Write("Version " + v + " kept failing to start: going back to the previous version");
                RunCmd(Path.Combine(Back, "back.cmd"), Swap(BackCopy, "", "")); return true;
            }
            catch (Exception ex) { Log.Write("Could not check the last update", ex); return false; }
        }
        /// <summary>The new version runs: stop counting.</summary>
        public static void MarkHealthy() { if (ReadVer(Trying) == Current) { Drop(Trying); Drop(Tries); } }
        /// <summary>The version that was taken out again because it did not start, once.</summary>
        public static string WentBackFrom() { var v = ReadVer(WentBack); Drop(WentBack); return v == null ? null : v.ToString(); }

        // ================= is now a good time? =================
        [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);
        /// <summary>Minutes since anyone touched this PC's mouse or keyboard.</summary>
        public static double IdleMinutes() { var i = new LastInput { Size = 8 }; return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.Time) / 60000.0 : 0; }
        /// <summary>Is the app open a second time? Then its files can't be replaced.</summary>
        public static bool OpenTwice() { try { using (var me = Process.GetCurrentProcess()) return Process.GetProcessesByName(me.ProcessName).Any(p => p.Id != me.Id && p.SessionId == me.SessionId); } catch { return false; } }
    }
}
