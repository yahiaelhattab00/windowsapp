using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace ElhattabXRay
{
    /// <summary>
    /// "Move the program" to a drive's root (for example D:) used to save the new home as "D:Elhattab X-Ray\Home", with no "\" after
    /// the drive. Windows reads such a path from whatever folder is current on D:, which depends on how the app was started, so the app
    /// sometimes used D:\Elhattab X-Ray\Home and sometimes a stray copy inside its own program folder; an update's safety copy of the
    /// program then copied that stray folder into itself over and over. This puts the pointers right (D:\Elhattab X-Ray\Home), brings what
    /// the stray folder holds into the real one (the real one's settings win), and removes the stray folder in the background.
    /// </summary>
    public static class HomeFix
    {
        const string PointerKey = @"Software\Elhattab X-Ray";

        /// <summary>"D:Folder" (drive with no "\" after it) is read as "D:\Folder"; anything else is left as it is.</summary>
        public static string Rooted(string p)
        {
            if (string.IsNullOrEmpty(p)) return p;
            p = p.Trim();
            if (p.Length >= 2 && p[1] == ':' && char.IsLetter(p[0]) && (p.Length == 2 || (p[2] != '\\' && p[2] != '/')))
                return p.Substring(0, 2) + "\\" + p.Substring(2);
            return p;
        }

        static string Read(string name)
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(PointerKey)) return k == null ? null : k.GetValue(name) as string; }
            catch { return null; }
        }

        static void Write(string name, string value)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(PointerKey)) k.SetValue(name, value); } catch { }
        }

        static readonly List<string> notes = new List<string>();
        static string strayToRemove;

        /// <summary>Called first thing at start, before the settings are read. Never throws.</summary>
        public static void Run()
        {
            try
            {
                string appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                // Hataba's trainer: fix the pointer; a stray trainer is moved to the right place if that place is empty
                string tRaw = Read("TrainerDir"), t = Rooted(tRaw);
                if (!string.IsNullOrEmpty(tRaw) && t != tRaw)
                {
                    Write("TrainerDir", t);
                    notes.Add("Trainer folder pointer \"" + tRaw + "\" corrected to \"" + t + "\"");
                    string strayT = Stray(appDir, t);
                    if (strayT != null && !Directory.Exists(t))
                    {
                        try { Directory.CreateDirectory(Path.GetDirectoryName(t)); Directory.Move(strayT, t); notes.Add("Trainer moved from " + strayT); }
                        catch (Exception ex) { notes.Add("Trainer could not be moved from " + strayT + ": " + ex.Message); }
                    }
                }

                string raw = Read("HomeDir"), home = Rooted(raw);
                if (string.IsNullOrEmpty(raw)) return;
                if (home != raw)
                {
                    Write("HomeDir", home);
                    notes.Add("Home folder pointer \"" + raw + "\" corrected to \"" + home + "\"");
                }
                string stray = Stray(appDir, home);
                if (stray == null) return;
                Directory.CreateDirectory(home);
                notes.AddRange(Merge(stray, home));
                strayToRemove = stray;
            }
            catch (Exception ex) { notes.Add("Home folder check failed: " + ex.Message); }
        }

        /// <summary>The copy of a rooted folder that a drive-relative path made inside the program folder, if it is there.</summary>
        static string Stray(string appDir, string rooted)
        {
            if (string.IsNullOrEmpty(rooted) || rooted.Length <= 3 || rooted[1] != ':') return null;
            string s = Path.Combine(appDir, rooted.Substring(3));
            if (string.Equals(s.TrimEnd('\\'), rooted.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return null;
            if (rooted.StartsWith(appDir + "\\", StringComparison.OrdinalIgnoreCase)) return null;
            return Directory.Exists(s) ? s : null;
        }

        static readonly string[] SettingsFiles = { "settings.json", "settings.json.bak", "settings.json.tmp" };

        /// <summary>Copies what the stray folder holds into the real one: files missing there come over, a newer copy replaces an older one,
        /// but the real folder's settings always stay (the stray settings are kept beside them as settings-from-program-folder.json).
        /// The stray folder's rollback (copies of the program) and update (an old download) folders are skipped.</summary>
        public static List<string> Merge(string stray, string home)
        {
            var log = new List<string>();
            int copied = 0, kept = 0, failed = 0;
            foreach (var f in Directory.EnumerateFiles(stray, "*", SearchOption.TopDirectoryOnly))
                MergeFile(f, Path.Combine(home, Path.GetFileName(f)), true, ref copied, ref kept, ref failed, log);
            foreach (var d in Directory.EnumerateDirectories(stray))
            {
                string name = Path.GetFileName(d);
                if (name.Equals("rollback", StringComparison.OrdinalIgnoreCase) || name.Equals("update", StringComparison.OrdinalIgnoreCase)) continue;
                MergeDir(d, Path.Combine(home, name), ref copied, ref kept, ref failed, log);
            }
            log.Add("Stray home folder " + stray + ": " + copied + " files brought into " + home + ", " + kept + " kept as they were" + (failed > 0 ? ", " + failed + " could not be copied" : ""));
            return log;
        }

        static void MergeDir(string from, string to, ref int copied, ref int kept, ref int failed, List<string> log)
        {
            try
            {
                Directory.CreateDirectory(to);
                foreach (var f in Directory.EnumerateFiles(from)) MergeFile(f, Path.Combine(to, Path.GetFileName(f)), false, ref copied, ref kept, ref failed, log);
                foreach (var d in Directory.EnumerateDirectories(from)) MergeDir(d, Path.Combine(to, Path.GetFileName(d)), ref copied, ref kept, ref failed, log);
            }
            catch (Exception ex) { failed++; log.Add("Could not copy " + from + ": " + ex.Message); }
        }

        static void MergeFile(string src, string dst, bool top, ref int copied, ref int kept, ref int failed, List<string> log)
        {
            try
            {
                string name = Path.GetFileName(src);
                bool isSettings = top && SettingsFiles.Any(s => s.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (File.Exists(dst))
                {
                    if (isSettings)
                    {
                        if (name.Equals("settings.json", StringComparison.OrdinalIgnoreCase))
                            File.Copy(src, Path.Combine(Path.GetDirectoryName(dst), "settings-from-program-folder.json"), true);
                        kept++; return;
                    }
                    if (File.GetLastWriteTimeUtc(src) <= File.GetLastWriteTimeUtc(dst)) { kept++; return; }
                }
                File.Copy(src, dst, true);
                copied++;
            }
            catch (Exception ex) { failed++; log.Add("Could not copy " + src + ": " + ex.Message); }
        }

        /// <summary>After the app has opened: writes what was done in the log and removes the stray folder (in the background, lowest priority).</summary>
        public static void Report()
        {
            foreach (var n in notes) Log.Write(n);
            notes.Clear();
            string stray = strayToRemove; strayToRemove = null;
            if (stray == null) return;
            var th = new System.Threading.Thread(() =>
            {
                try
                {
                    RemoveTree(stray);
                    string top = Path.GetDirectoryName(stray);
                    string appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                    // remove the empty folders above it, up to the program folder
                    while (top != null && top.StartsWith(appDir + "\\", StringComparison.OrdinalIgnoreCase) && Directory.Exists(top) && !Directory.EnumerateFileSystemEntries(top).Any())
                    { Directory.Delete(top); top = Path.GetDirectoryName(top); }
                    Log.Write(Directory.Exists(stray) ? "The stray home folder " + stray + " could not be removed completely" : "Removed the stray home folder " + stray);
                }
                catch (Exception ex) { Log.Write("Removing the stray home folder", ex); }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.Lowest, Name = "Stray home clean-up" };
            th.Start();
        }

        /// <summary>Deletes a folder even when copies nested inside it have paths too long for normal deleting (robocopy mirrors an empty folder over it).</summary>
        public static void RemoveTree(string dir)
        {
            if (!Directory.Exists(dir)) return;
            try { Directory.Delete(dir, true); return; } catch { }
            string empty = Path.Combine(Path.GetTempPath(), "elhattab-empty-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(empty);
                var p = Process.Start(new ProcessStartInfo("robocopy.exe", "\"" + empty + "\" \"" + dir + "\" /MIR /R:1 /W:1 /NP /NFL /NDL /NJH /NJS")
                { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                p.WaitForExit(10 * 60 * 1000);
                Directory.Delete(dir, true);
            }
            catch { }
            finally { try { Directory.Delete(empty, true); } catch { } }
        }

        /// <summary>Build check: ElhattabXRay.exe --selftest-home &lt;folder&gt;. Exit code 0 = passed; report.txt in the folder.</summary>
        public static int SelfTest(string root)
        {
            var r = new List<string>(); bool ok = true;
            Action<bool, string> check = (c, what) => { r.Add((c ? "ok   " : "FAIL ") + what); if (!c) ok = false; };
            try
            {
                check(Rooted("D:Elhattab X-Ray\\Home") == "D:\\Elhattab X-Ray\\Home", "drive-relative path gets its \\");
                check(Rooted("D:") == "D:\\", "bare drive");
                check(Rooted("D:\\Elhattab X-Ray\\Home") == "D:\\Elhattab X-Ray\\Home", "full path unchanged");
                check(Rooted("\\\\server\\share\\x") == "\\\\server\\share\\x", "network path unchanged");

                string prog = Path.Combine(root, "Program"), home = Path.Combine(root, "Home");
                if (Directory.Exists(root)) Directory.Delete(root, true);
                string stray = Path.Combine(prog, "Elhattab X-Ray", "Home");
                Directory.CreateDirectory(Path.Combine(stray, "capture"));
                Directory.CreateDirectory(home);
                File.WriteAllText(Path.Combine(home, "settings.json"), "REAL");
                File.WriteAllText(Path.Combine(stray, "settings.json"), "STRAY");
                File.WriteAllText(Path.Combine(stray, "capture", "shot1.raw"), "picture");
                File.WriteAllText(Path.Combine(home, "log.txt"), "old log"); File.SetLastWriteTimeUtc(Path.Combine(home, "log.txt"), DateTime.UtcNow.AddHours(-2));
                File.WriteAllText(Path.Combine(stray, "log.txt"), "new log");
                // a runaway nest like the one on the clinic PC
                string nest = Path.Combine(stray, "rollback", "backup");
                for (int i = 0; i < 6; i++) nest = Path.Combine(nest, "Elhattab X-Ray", "Home", "rollback", "backup");
                try { Directory.CreateDirectory(@"\\?\" + nest); File.WriteAllText(@"\\?\" + Path.Combine(nest, "ElhattabXRay.exe"), "x"); } catch (Exception ex) { r.Add("note: deep nest not made: " + ex.Message); }
                Directory.CreateDirectory(Path.Combine(stray, "update", "new"));

                var log = Merge(stray, home);
                r.AddRange(log.Select(l => "     " + l));
                check(File.ReadAllText(Path.Combine(home, "settings.json")) == "REAL", "real settings kept");
                check(File.Exists(Path.Combine(home, "settings-from-program-folder.json")), "stray settings kept beside them");
                check(File.Exists(Path.Combine(home, "capture", "shot1.raw")), "sensor shot brought over");
                check(File.ReadAllText(Path.Combine(home, "log.txt")) == "new log", "newer file replaces older");
                check(!Directory.Exists(Path.Combine(home, "rollback")), "program copies not brought over");
                check(!Directory.Exists(Path.Combine(home, "update")), "old download not brought over");
                RemoveTree(stray);
                check(!Directory.Exists(stray), "stray folder removed, deep nest included");
            }
            catch (Exception ex) { check(false, "exception: " + ex); }
            try { Directory.CreateDirectory(root); File.WriteAllLines(Path.Combine(root, "report.txt"), r); } catch { }
            return ok ? 0 : 1;
        }
    }
}
