using System;
using System.Diagnostics;
using System.IO;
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

        public static void Shortcuts(string exe)
        {
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                dynamic sh = Activator.CreateInstance(t);
                foreach (var d in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
                {
                    dynamic s = sh.CreateShortcut(Path.Combine(d, "Elhattab X-Ray.lnk"));
                    s.TargetPath = exe; s.WorkingDirectory = Path.GetDirectoryName(exe); s.Save();
                }
            }
            catch (Exception ex) { Log.Write("Could not make shortcuts", ex); }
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
                File.WriteAllText(bat, "@echo off\r\nping 127.0.0.1 -n 6 >nul\r\nrd /s /q \"" + from + "\" >nul 2>&1\r\ndel \"%~f0\"\r\n");
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                Log.Write("Moved; the app now runs without admin rights from " + to);
                return true;
            }
            catch (Exception ex) { Log.Write("Could not move the app to the user folder", ex); return false; }
        }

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
