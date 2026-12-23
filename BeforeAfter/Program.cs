using System;
using System.IO;
using System.Net;
using System.Windows;

namespace ElhattabBeforeAfter
{
    /// <summary>Starts the app, puts in a downloaded update, or runs the build's self-test (--selftest folder).</summary>
    static class Program
    {
        public static bool Testing;

        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            if (args.Length >= 2 && args[0] == "--selftest") { Testing = true; return SelfTest.Run(args[1]); }

            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log.Write("Fatal error", e.ExceptionObject as Exception); Activity.Crash("fatal", e.ExceptionObject as Exception); };
            if (Updater.Guard()) return 0;
            if (args.Length == 0 && Updater.PendingVersion() != null && !Updater.OpenTwice() && Updater.ApplyPending()) return 0;
            var app = MakeApp();
            app.DispatcherUnhandledException += (s, e) => { Log.Write("Unexpected error", e.Exception); Activity.Crash("ui", e.Exception); MessageBox.Show("Something went wrong: " + e.Exception.Message, "Elhattab Before After", MessageBoxButton.OK, MessageBoxImage.Warning); e.Handled = true; };
            Activity.Start();
            app.Run(new MainWindow(args.Length > 0 && File.Exists(args[0]) ? args[0] : null));
            Activity.Save();
            return 0;
        }
        public static Application MakeApp() { var a = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }; a.Resources = Ui.Theme(); return a; }
    }
}
