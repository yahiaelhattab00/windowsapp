using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace ElhattabXRay
{
    static class Program
    {
        public static string ShowFile { get { return Path.Combine(Settings.Dir, "show.txt"); } }

        [STAThread]
        static void Main(string[] args)
        {
            // build check: ElhattabXRay.exe --selftest-levels <folder>  (writes report.txt there, exit code 0 = passed)
            if (args.Length >= 2 && args[0] == "--selftest-levels") { Environment.Exit(Levels.SelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-compare <folder>  (Compare: Link, fit, dates, take off)
            if (args.Length >= 2 && args[0] == "--selftest-compare") { Environment.Exit(CompareForm.SelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-capture <folder>  (sensor shots: raw copies, ledger, listing)
            if (args.Length >= 2 && args[0] == "--selftest-capture") { Environment.Exit(CaptureLog.SelfTest(args[1])); return; }
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => { Log.Write("Unexpected error", e.Exception); MessageBox.Show("Something went wrong: " + e.Exception.Message + "\n\nYour X-rays are safe. Details are in " + Log.FilePath, "Elhattab X-Ray"); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Fatal error", e.ExceptionObject as Exception);

            // already open: ask it to come to the front
            if (OtherInstance())
            {
                try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(ShowFile, DateTime.Now.ToString("o")); } catch { }
                return;
            }

            // Older versions were installed for all users in Program Files and ran as administrator.
            // Move to the user's own folder and run as a normal program (updates then need no admin rights).
            if (Install.InProgramFiles)
            {
                if (IsAdmin() && Install.MoveToUserFolder()) return;
                if (!IsAdmin()) { RunTask(); return; }          // the old start-up task still points here: let it run as before once more
            }

            bool created;
            using (var mutex = new Mutex(true, @"Local\ElhattabXRay", out created))
            {
                if (!created) return;
                if (Updater.Guard()) return;                                    // puts the old version back if the new one keeps failing
                if (Updater.PendingVersion() != null && Updater.ApplyPending()) return;   // install a downloaded update first, like Elhattab Portals
                Install.EnsureStartup();
                var ti = new Thread(Install.RefreshIcon) { IsBackground = true }; ti.SetApartmentState(ApartmentState.STA); ti.Start();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }

        /// <summary>True when the app is already open (its mutex exists, even if this copy isn't allowed to open it).</summary>
        static bool OtherInstance()
        {
            try { using (Mutex.OpenExisting(@"Local\ElhattabXRay")) return true; }
            catch (WaitHandleCannotBeOpenedException) { }
            catch (UnauthorizedAccessException) { return true; }
            catch { }
            try { using (Mutex.OpenExisting(@"Global\ElhattabXRay")) return true; }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch (UnauthorizedAccessException) { return true; }
            catch { return false; }
        }

        static bool IsAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }

        /// <summary>Start through the scheduled task made by Install.cmd: runs as admin without a prompt.</summary>
        static bool RunTask()
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo("schtasks.exe", "/run /tn \"" + Updater.TaskName + "\"")
                { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                p.WaitForExit(10000);
                return p.ExitCode == 0;
            }
            catch { return false; }
        }

        static void RunElevated()
        {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true, Verb = "runas" }); }
            catch { }
        }
    }
}
