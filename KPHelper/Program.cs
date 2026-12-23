using System;
using System.Diagnostics;
using System.Net;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace KPSensorHelper
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => { Log.Write("Unexpected error", e.Exception); Activity.Crash("ui", e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log.Write("Fatal error", e.ExceptionObject as Exception); Activity.Crash("fatal", e.ExceptionObject as Exception); };

            // KP Dental runs as administrator, so this helper must too (Windows blocks clicks into admin apps otherwise).
            if (!IsAdmin())
            {
                if (!RunTask()) RunElevated();
                return;
            }

            bool created;
            using (var mutex = new Mutex(true, @"Global\KPSensorHelper", out created))
            {
                if (!created) return;                                               // already running
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Activity.Start();
                Application.Run(new TrayApp());
            }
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
