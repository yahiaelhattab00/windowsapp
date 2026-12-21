using System;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace ElhattabPortals
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => { Log.Write("Unexpected error", e.Exception); Activity.Use("crash.ui"); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log.Write("Fatal error", e.ExceptionObject as Exception); Activity.Crash("fatal", e.ExceptionObject as Exception); };

            bool created;
            using (var mutex = new Mutex(true, "ElhattabPortals.SingleInstance", out created))
            {
                if (!created) return;                                            // already open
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
