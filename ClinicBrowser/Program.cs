using System;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace ElhattabPortals
{
    /// <summary>Opening the app a second time shows the window that is already open.</summary>
    static class SingleInstance
    {
        const string Name = "ElhattabPortals.ShowWindow";
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        static EventWaitHandle ev;

        public static void ShowOther()
        {
            try { AllowSetForegroundWindow(-1); EventWaitHandle h; if (EventWaitHandle.TryOpenExisting(Name, out h)) using (h) h.Set(); } catch { }
        }

        public static void Listen(Action show)
        {
            try
            {
                ev = new EventWaitHandle(false, EventResetMode.AutoReset, Name);
                ThreadPool.RegisterWaitForSingleObject(ev, (s, timedOut) => { try { show(); } catch { } }, null, Timeout.Infinite, false);
            }
            catch (Exception ex) { Log.Write("Show-window signal", ex); }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => { Log.Write("Unexpected error", e.Exception); Activity.Crash("ui", e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log.Write("Fatal error", e.ExceptionObject as Exception); Activity.Crash("fatal", e.ExceptionObject as Exception); };

            if (args.Length > 1 && args[0] == "--selftest") { Environment.Exit(SelfTest.Run(args[1])); return; }

            bool created;
            using (var mutex = new Mutex(true, "ElhattabPortals.SingleInstance", out created))
            {
                if (!created)
                {
                    // already open: bring that window to the front (it may be minimised or hidden by the clock)
                    if (Array.IndexOf(args, "--restart") < 0) { SingleInstance.ShowOther(); return; }
                    try { if (!mutex.WaitOne(15000)) return; } catch (AbandonedMutexException) { }     // restarting: wait for the old one to finish closing
                }
                if (Updater.Guard()) return;                                     // restores the old version if the new one keeps failing
                RunApp();
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void RunApp()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
