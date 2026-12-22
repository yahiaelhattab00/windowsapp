using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ElhattabXRay
{
    /// <summary>Where the app lives: the user's own folder (no admin rights needed to run or update),
    /// started with Windows from the user's Run key.</summary>
    public static class Install
    {
        public static string UserDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Elhattab X-Ray"); }
        }
        public static string UserExe { get { return Path.Combine(UserDir, "ElhattabXRay.exe"); } }

        public static bool InProgramFiles
        {
            get
            {
                string dir = Updater.AppDir;
                foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
                    if (!string.IsNullOrEmpty(pf) && dir.StartsWith(pf, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        /// <summary>Starts with Windows for this user, from wherever the app is now.</summary>
        public static void EnsureStartup()
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    string want = "\"" + Path.Combine(Updater.AppDir, "ElhattabXRay.exe") + "\"";
                    if (!string.Equals(k.GetValue("Elhattab X-Ray") as string, want, StringComparison.OrdinalIgnoreCase)) k.SetValue("Elhattab X-Ray", want);
                }
            }
            catch (Exception ex) { Log.Write("Could not set start with Windows", ex); }
        }

        public static void Shortcuts(string exe, bool newDesktop = true)
        {
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                dynamic sh = Activator.CreateInstance(t);
                foreach (var d in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
                {
                    string file = Path.Combine(d, "Elhattab X-Ray.lnk");
                    if (!newDesktop && d == Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) && !File.Exists(file)) continue;   // the doctor removed it: don't bring it back
                    dynamic s = sh.CreateShortcut(file);
                    s.TargetPath = exe; s.WorkingDirectory = Path.GetDirectoryName(exe);
                    string ico = IconFile();
                    if (ico != null) s.IconLocation = ico + ",0";
                    s.Save();
                }
            }
            catch (Exception ex) { Log.Write("Could not make shortcuts", ex); }
        }

        static string iconFile;
        /// <summary>The logo saved next to the app under a name that changes with every version,
        /// so Windows can't keep showing an old cached icon for the shortcuts.</summary>
        static string IconFile()
        {
            if (iconFile != null) return iconFile;
            try
            {
                string dir = Updater.AppDir, name = "logo-" + Updater.CurrentText + ".ico", path = Path.Combine(dir, name);
                foreach (var old in Directory.GetFiles(dir, "logo-*.ico"))
                    if (!string.Equals(Path.GetFileName(old), name, StringComparison.OrdinalIgnoreCase)) try { File.Delete(old); } catch { }
                if (!File.Exists(path))
                    using (var r = typeof(Install).Assembly.GetManifestResourceStream("app.ico"))
                    using (var w = File.Create(path)) r.CopyTo(w);
                return iconFile = path;
            }
            catch (Exception ex) { Log.Write("Could not save the logo", ex); return null; }
        }

        [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, int flags, IntPtr a, IntPtr b);

        /// <summary>Once per version: point the Start menu, desktop and taskbar shortcuts at the current logo
        /// and tell Windows to redraw icons (no admin rights needed).</summary>
        public static void RefreshIcon()
        {
            try
            {
                string mark = Path.Combine(Settings.Dir, "icon.ver");
                string have = File.Exists(mark) ? File.ReadAllText(mark).Trim() : "";
                if (have == Updater.CurrentText) return;
                string exe = Path.Combine(Updater.AppDir, "ElhattabXRay.exe");
                Shortcuts(exe, false);
                // shortcuts pinned to the taskbar or Start
                string pins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned");
                if (Directory.Exists(pins))
                {
                    var t = Type.GetTypeFromProgID("WScript.Shell");
                    dynamic sh = Activator.CreateInstance(t);
                    foreach (var lnk in Directory.GetFiles(pins, "*.lnk", SearchOption.AllDirectories))
                    {
                        try
                        {
                            dynamic s = sh.CreateShortcut(lnk);
                            string target = s.TargetPath as string;
                            if (target == null || !Path.GetFileName(target).Equals("ElhattabXRay.exe", StringComparison.OrdinalIgnoreCase)) continue;
                            s.TargetPath = exe; s.WorkingDirectory = Path.GetDirectoryName(exe);
                            if (IconFile() != null) s.IconLocation = IconFile() + ",0";
                            s.Save();
                        }
                        catch { }
                    }
                }
                SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);          // SHCNE_ASSOCCHANGED: redraw icons
                Run(Path.Combine(Environment.SystemDirectory, "ie4uinit.exe"), "-show");   // refresh this user's icon cache
                Directory.CreateDirectory(Settings.Dir);
                File.WriteAllText(mark, Updater.CurrentText);
                Log.Write("Logo refreshed for " + Updater.CurrentText);
            }
            catch (Exception ex) { Log.Write("Could not refresh the logo", ex); }
        }

        /// <summary>One-time move from Program Files (admin) to the user's folder. Runs in the old, elevated copy.
        /// Returns true when the new copy was started and this one must exit.</summary>
        public static bool MoveToUserFolder()
        {
            try
            {
                string from = Updater.AppDir, to = UserDir;
                Log.Write("Moving the app from " + from + " to " + to);
                CopyDir(from, to);
                if (!File.Exists(UserExe)) return false;
                try { using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue("Elhattab X-Ray", "\"" + UserExe + "\""); } catch { }
                Shortcuts(UserExe);
                // the old admin start-up task is no longer needed
                Run("schtasks.exe", "/delete /tn \"Elhattab X-Ray\" /f");
                // start the new copy as a normal program (explorer starts it without admin rights)
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + UserExe + "\"") { UseShellExecute = false });
                // remove the old folder once this copy has exited (we are still admin here)
                string bat = Path.Combine(Path.GetTempPath(), "elhattab-xray-move.cmd");
                File.WriteAllText(bat, "@echo off\r\nchcp 65001 >nul\r\nping 127.0.0.1 -n 6 >nul\r\nrd /s /q \"" + from + "\" >nul 2>&1\r\ndel \"%~f0\"\r\n");
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                Log.Write("Moved; the app now runs without admin rights from " + to);
                return true;
            }
            catch (Exception ex) { Log.Write("Could not move the app to the user folder", ex); return false; }
        }

        // ------------------------------------------------------------------ move the program to another drive
        const string PointerKey = @"Software\Elhattab X-Ray";

        /// <summary>Where "Move the program" put a part of the app ("HomeDir", "TrainerDir"), or null.</summary>
        public static string Pointer(string name)
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(PointerKey)) return k == null ? null : HomeFix.Rooted(k.GetValue(name) as string); }
            catch { return null; }
        }

        /// <summary>Moves the program, its settings/updates folder and Hataba's trainer under one folder on another drive.
        /// The files are moved by a small script once this copy has closed (robocopy /MOVE removes each old file only
        /// after it was copied), then the moved copy starts. Returns false (nothing changed) if it can't start.</summary>
        public static bool MoveProgram(string root, out string error)
        {
            error = null;
            try
            {
                root = Path.GetFullPath(HomeFix.Rooted(root));             // never "D:Elhattab X-Ray" (read from whatever folder is current on D:)
                string prog = Path.Combine(root, "Program"), home = Path.Combine(root, "Home"), trainer = Path.Combine(root, "Trainer");
                string oldProg = Updater.AppDir, oldHome = Settings.Dir, oldTrainer = Brain.TrainerDir;
                Directory.CreateDirectory(prog); Directory.CreateDirectory(home);
                long need = DirSize(oldProg) + DirSize(oldHome) + DirSize(oldTrainer);
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root)));
                if (drive.IsReady && drive.AvailableFreeSpace < need + (300L << 20))
                { error = "There isn't enough room on " + drive.Name + " (" + DataMove.Gb(drive.AvailableFreeSpace) + " free, " + DataMove.Gb(need) + " needed)."; return false; }

                try { File.Delete(Path.Combine(oldHome, "icon.ver")); } catch { }           // the moved copy points the shortcuts at itself
                string newExe = Path.Combine(prog, "ElhattabXRay.exe"), oldExe = Path.Combine(oldProg, "ElhattabXRay.exe");
                int pid = Process.GetCurrentProcess().Id;
                // COPY first and check every step (robocopy exit codes 8 and up are failures); the old copies go only at the very end.
                const string rc = " /E /R:5 /W:3 /NP /NFL /NDL /NJH /NJS";
                bool hasTrainer = Directory.Exists(oldTrainer);
                var b = new System.Text.StringBuilder();
                b.Append("@echo off\r\nchcp 65001 >nul\r\n");
                b.Append(":wait\r\ntasklist /FI \"PID eq " + pid + "\" | find \"" + pid + "\" >nul && (ping 127.0.0.1 -n 2 >nul & goto wait)\r\n");
                b.Append("taskkill /IM ElhattabSensor.exe /F >nul 2>&1\r\nping 127.0.0.1 -n 3 >nul\r\n");
                b.Append("robocopy \"" + oldProg + "\" \"" + prog + "\"" + rc + " >nul\r\nif errorlevel 8 goto fail\r\n");
                b.Append("if not exist \"" + newExe + "\" goto fail\r\n");
                b.Append("robocopy \"" + oldHome + "\" \"" + home + "\"" + rc + " >nul\r\nif errorlevel 8 goto fail\r\n");
                if (hasTrainer) b.Append("robocopy \"" + oldTrainer + "\" \"" + trainer + "\"" + rc + " >nul\r\nif errorlevel 8 goto fail\r\n");
                b.Append("reg add \"HKCU\\" + PointerKey + "\" /v HomeDir /t REG_SZ /d \"" + home + "\" /f >nul\r\n");
                if (hasTrainer) b.Append("reg add \"HKCU\\" + PointerKey + "\" /v TrainerDir /t REG_SZ /d \"" + trainer + "\" /f >nul\r\n");
                b.Append("reg add \"HKCU\\" + RunKey + "\" /v \"Elhattab X-Ray\" /t REG_SZ /d \"\\\"" + newExe + "\\\"\" /f >nul\r\n");
                b.Append("start \"\" \"" + newExe + "\"\r\n");
                b.Append("ping 127.0.0.1 -n 8 >nul\r\n");
                b.Append("rd /s /q \"" + oldProg + "\" >nul 2>&1\r\nrd /s /q \"" + oldHome + "\" >nul 2>&1\r\n");
                if (hasTrainer) b.Append("rd /s /q \"" + oldTrainer + "\" >nul 2>&1\r\n");
                b.Append("goto end\r\n");
                b.Append(":fail\r\nstart \"\" \"" + oldExe + "\"\r\n");        // nothing was switched: the old copy opens again
                b.Append(":end\r\ndel \"%~f0\"\r\n");
                string bat = Path.Combine(Path.GetTempPath(), "elhattab-xray-move-program.cmd");
                File.WriteAllText(bat, b.ToString());
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                Log.Write("Moving the program to " + root + " once the app closes");
                return true;
            }
            catch (Exception ex) { error = ex.Message; Log.Write("Could not move the program", ex); return false; }
        }

        static long DirSize(string d) { return Directory.Exists(d) ? DataMove.Size(d) : 0; }

        static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }

        static void Run(string exe, string args)
        {
            try { var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false }); p.WaitForExit(10000); } catch { }
        }
    }
}
