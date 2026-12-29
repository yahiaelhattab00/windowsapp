using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace ElhattabRepair
{
    /// <summary>What the repair helper and the apps share: the list of program files with their checksums (files.sha256, made by the build),
    /// checking a program folder against it, copies that are really on the disk before they count (a sudden power cut can leave
    /// freshly copied files blank), and the clean copy kept outside the program folder. Compiled into X-Ray, Portals and ElhattabRepair.exe.</summary>
    public static class RepairKit
    {
        public const string ListName = "files.sha256", ToolName = "ElhattabRepair.exe";
        const string RegRoot = @"Software\Elhattab Repair";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string Home { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Elhattab Repair"); } }
        public static string ToolExe { get { return Path.Combine(Home, ToolName); } }
        public static string AppHome(string id) { return Path.Combine(Home, id); }

        // ------------------------------------------------------------------ the list of program files
        public static string HashFile(string file)
        {
            using (var sha = SHA256.Create())
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return Hex(sha.ComputeHash(f));
        }
        static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
        static string HashText(string s) { using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(s))); }

        /// <summary>Writes files.sha256 for a finished program folder (the build does this).</summary>
        public static void WriteList(string dir)
        {
            dir = Path.GetFullPath(dir).TrimEnd('\\');
            var sb = new StringBuilder();
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                string rel = f.Substring(dir.Length + 1), name = Path.GetFileName(f);
                if (rel == ListName || (name.StartsWith("logo-") && name.EndsWith(".ico")) || name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                sb.Append(HashFile(f)).Append("  ").Append(rel).Append('\n');
            }
            string body = sb.ToString();
            File.WriteAllText(Path.Combine(dir, ListName), body + "end " + HashText(body) + "\n", new UTF8Encoding(false));
        }

        /// <summary>The program files and their checksums, or null when the list is missing or damaged itself.</summary>
        public static Dictionary<string, string> ReadList(string dir)
        {
            try
            {
                string text = File.ReadAllText(Path.Combine(dir, ListName), Encoding.UTF8).Replace("\r\n", "\n");
                int end = text.LastIndexOf("end ", StringComparison.Ordinal);
                if (end <= 0) return null;
                string body = text.Substring(0, end);
                if (text.Substring(end + 4).Trim() != HashText(body)) return null;
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l in body.Split('\n'))
                    if (l.Length > 66) d[l.Substring(66)] = l.Substring(0, 64);
                return d.Count > 0 ? d : null;
            }
            catch { return null; }
        }

        /// <summary>A file that is only in use for a moment (an update, a virus check) says nothing about damage.</summary>
        public static bool InUse(Exception ex) { int c = ex.HResult & 0xFFFF; return ex is IOException && (c == 32 || c == 33); }

        /// <summary>The program files that are missing, blank, changed or can't be read. Null = the list itself is missing or damaged.</summary>
        public static List<string> Damaged(string dir)
        {
            var list = ReadList(dir);
            if (list == null) return null;
            var bad = new List<string>();
            foreach (var kv in list)
            {
                try { if (HashFile(Path.Combine(dir, kv.Key)) != kv.Value) bad.Add(kv.Key); }
                catch (Exception ex) { if (InUse(ex)) throw; bad.Add(kv.Key); }
            }
            return bad;
        }

        public static bool Whole(string dir)
        {
            try { var bad = Damaged(dir); return bad != null && bad.Count == 0; } catch { return false; }
        }

        /// <summary>May this folder be copied over the program? A version from before the list only has its exe looked at (not blank).</summary>
        public static bool Usable(string dir, string exe)
        {
            if (File.Exists(Path.Combine(dir, ListName))) return Whole(dir);
            try { using (var f = File.OpenRead(Path.Combine(dir, exe))) return f.ReadByte() == 'M' && f.ReadByte() == 'Z'; } catch { return false; }
        }

        // ------------------------------------------------------------------ writing that survives a power cut
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileEx(string from, string to, int flags);

        /// <summary>Copies one file: written next to the target, forced onto the disk, then swapped in. The old file stays until then.</summary>
        public static void CopyFile(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            string tmp = to + ".repair";
            using (var r = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var w = new FileStream(tmp, FileMode.Create, FileAccess.Write)) { r.CopyTo(w); w.Flush(true); }
            const int replace = 1, writeThrough = 8;
            if (MoveFileEx(tmp, to, replace | writeThrough)) return;
            // a damaged or running file that can't be written over: move it aside
            string old = to + ".damaged-" + DateTime.Now.Ticks;
            if (MoveFileEx(to, old, writeThrough) && MoveFileEx(tmp, to, writeThrough)) { try { File.Delete(old); } catch { } return; }
            int err = Marshal.GetLastWin32Error();
            try { File.Delete(tmp); } catch { }
            throw new IOException("Could not replace " + Path.GetFileName(to) + " (Windows error " + err + ")");
        }

        /// <summary>Forces every file of a folder onto the disk.</summary>
        public static void Flush(string dir)
        {
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                for (int i = 0; i < 3; i++)
                    try { using (var s = new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete)) s.Flush(true); break; }
                    catch (IOException) { System.Threading.Thread.Sleep(200); }
                    catch { break; }
        }

        public static void Remove(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

        // ------------------------------------------------------------------ what the helper knows about each app (registry)
        public static string Get(string id, string name)
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(RegRoot + "\\" + id)) return k == null ? null : k.GetValue(name) as string; } catch { return null; }
        }
        public static void Set(string id, string name, string value)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RegRoot + "\\" + id))
                    if (value == null) k.DeleteValue(name, false); else k.SetValue(name, value);
            }
            catch { }
        }

        /// <summary>An update is about to copy files in: the helper keeps its hands off for the next 5 minutes.</summary>
        public static void Busy(string id) { Set(id, "Busy", DateTime.UtcNow.ToString("o")); }
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        public static bool IsBusy(string id)
        {
            DateTime t;
            if (!DateTime.TryParse(Get(id, "Busy"), null, System.Globalization.DateTimeStyles.RoundtripKind, out t)) return false;
            var now = DateTime.UtcNow;
            return t <= now && (now - t).TotalMinutes < 5 && t > now.AddMilliseconds(-(double)GetTickCount64());   // the PC went off since: that update is over
        }

        /// <summary>The clean copy of an app, or null when there is none that is whole.</summary>
        public static string Good(string id)
        {
            foreach (var n in new[] { "good", "good.new", "good.old" }) { string d = Path.Combine(AppHome(id), n); if (Whole(d)) return d; }
            return null;
        }

        /// <summary>The lines for an update script: puts the copied files onto the disk and checks them; copies again if they came out wrong.</summary>
        public static string SettleLines(string appDir, string retry, int most)
        {
            return "if exist \"" + ToolExe + "\" \"" + ToolExe + "\" --settle \"" + appDir + "\"\r\n" +
                   "if errorlevel 3 if not errorlevel 4 if %tries% LSS " + most + " goto " + retry + "\r\n";
        }

        // ------------------------------------------------------------------ called by each app once it runs well
        /// <summary>Keeps the helper installed and one clean copy of this version outside the program folder.
        /// Runs on a quiet background thread; a folder that isn't whole is never copied.</summary>
        public static void Care(string id, string appDir, string version, Action<string> log)
        {
            var t = new System.Threading.Thread(() => { try { CareNow(id, appDir, version, log); } catch (Exception ex) { log("Self-repair could not be set up: " + ex.Message); } })
            { IsBackground = true, Priority = System.Threading.ThreadPriority.Lowest, Name = "Self-repair" };
            t.Start();
        }

        static void CareNow(string id, string appDir, string version, Action<string> log)
        {
            if (!File.Exists(Path.Combine(appDir, ListName)) && !string.Equals(Get(id, "Dir"), appDir, StringComparison.OrdinalIgnoreCase)) return;       // a build without the list (a developer's own)
            Set(id, "Busy", null);
            InstallTool(appDir, log);
            Set(id, "Dir", appDir); Set(id, "Version", version);

            var bad = Damaged(appDir);
            if (bad == null || bad.Count > 0)
            {
                log("Program files are damaged (" + (bad == null ? "the list of files" : string.Join(", ", bad.Take(5))) + "): they are repaired once the app is closed");
                return;
            }
            string home = AppHome(id), good = Path.Combine(home, "good"), fresh = good + ".new", old = good + ".old";
            if (Whole(good) && File.ReadAllText(Path.Combine(good, ListName)) == File.ReadAllText(Path.Combine(appDir, ListName))) { Remove(fresh); Remove(old); return; }

            var list = ReadList(appDir);
            long need = list.Keys.Sum(f => new FileInfo(Path.Combine(appDir, f)).Length);
            if (new DriveInfo(Path.GetPathRoot(home)).AvailableFreeSpace < need + (500L << 20)) { log("Self-repair: not enough room for a clean copy of the program"); return; }
            Remove(fresh);
            foreach (var f in list.Keys) CopyFile(Path.Combine(appDir, f), Path.Combine(fresh, f));
            CopyFile(Path.Combine(appDir, ListName), Path.Combine(fresh, ListName));
            if (!Whole(fresh)) { Remove(fresh); log("Self-repair: the clean copy came out wrong and was thrown away"); return; }
            Remove(old);
            if (Directory.Exists(good)) Directory.Move(good, old);
            Directory.Move(fresh, good);
            Remove(old);
            log("Self-repair: a clean copy of version " + version + " is kept");
        }

        static Version FileVer(string exe)
        {
            try { Version v; return Version.TryParse(FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "", out v) ? v : null; } catch { return null; }
        }

        static void InstallTool(string appDir, Action<string> log)
        {
            string mine = Path.Combine(appDir, ToolName);
            if (File.Exists(mine))
            {
                Version have = FileVer(ToolExe), ship = FileVer(mine);
                var list = ReadList(appDir); string sum;
                bool mineOk = list != null && list.TryGetValue(ToolName, out sum) && HashFile(mine) == sum;
                if (mineOk && ship != null && (have == null || have < ship || (have == ship && HashFile(ToolExe) != HashFile(mine)))) CopyFile(mine, ToolExe);
            }
            if (!File.Exists(ToolExe)) return;
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue("Elhattab Repair", "\"" + ToolExe + "\" --login");
            // every 2 minutes; no admin rights needed. The name holds the Windows user, so two users on one PC don't share it.
            string task = "Elhattab Repair " + new string(Environment.UserName.Where(char.IsLetterOrDigit).ToArray());
            if (Schtasks("/query /tn \"" + task + "\"") != 0
                && Schtasks("/create /f /sc minute /mo 2 /tn \"" + task + "\" /tr \"\\\"" + ToolExe + "\\\"\"") != 0)
                log("Self-repair: Windows refused the timer; damage is checked at sign-in only");
        }

        static int Schtasks(string args)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo("schtasks.exe", args) { CreateNoWindow = true, UseShellExecute = false }))
                    return p.WaitForExit(20000) ? p.ExitCode : -1;
            }
            catch { return -1; }
        }

        /// <summary>What the helper repaired since the app last asked, once.</summary>
        public static string TakeRepaired(string id)
        {
            string r = Get(id, "Repaired");
            if (r != null) Set(id, "Repaired", null);
            return r;
        }
    }
}
