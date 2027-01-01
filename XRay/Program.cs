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

        static Stopwatch opened;
        /// <summary>How long opening has taken so far, since the app itself began (the time before that is Windows loading it).</summary>
        public static long OpenedMs { get { return opened == null ? 0 : opened.ElapsedMilliseconds; } }
        /// <summary>How long each step of opening took (ms), sent with the activity log as ms.open.… to find the slow one.</summary>
        public static readonly System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, long>> Steps = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, long>>();
        static long stepAt; static bool stepsDone;
        public static void Step(string name)
        {
            if (stepsDone || opened == null) return;
            long now = OpenedMs; Steps.Add(new System.Collections.Generic.KeyValuePair<string, long>(name, now - stepAt)); stepAt = now;
        }
        public static void StepsDone() { stepsDone = true; }

        [STAThread]
        static void Main(string[] args)
        {
            // build check: ElhattabXRay.exe --selftest-levels <folder>  (writes report.txt there, exit code 0 = passed)
            if (args.Length >= 2 && args[0] == "--selftest-levels") { Environment.Exit(Levels.SelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-clinicweb <folder>  (the clinic app page: files both ways, links, redraw, no internet; on a made-up page)
            if (args.Length >= 2 && args[0] == "--selftest-clinicweb") { Environment.Exit(ClinicWebTest.Run(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-compare <folder>  (Compare: Link, fit, dates, take off)
            if (args.Length >= 2 && args[0] == "--selftest-compare") { Environment.Exit(CompareForm.SelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-preview <folder>  (patients page: the preview under the mouse)
            if (args.Length >= 2 && args[0] == "--selftest-preview") { Environment.Exit(HoverPreview.SelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-patientcard <folder>  (New / Edit patient: Save always there, every field reached)
            if (args.Length >= 2 && args[0] == "--selftest-patientcard") { Environment.Exit(PatientCardForm.SelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-windows <folder>  (the small windows and lists, light and dark: buttons, ticks, keys, pictures)
            if (args.Length >= 2 && args[0] == "--selftest-windows") { Environment.Exit(WindowsTest.SelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-settings <folder>  (Settings: every card in a topic, the scroll bar comes and goes)
            if (args.Length >= 2 && args[0] == "--selftest-settings") { Environment.Exit(SettingsPage.SelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-xo <folder>  (X O: Hataba on Hard never loses)
            // build check: ElhattabXRay.exe --selftest-quiet <folder>  (Hataba: quiet rules, Do Not Disturb, retakes)
            if (args.Length >= 2 && args[0] == "--selftest-quiet") { Environment.Exit(Hataba.QuietSelfTest(args[1])); return; }
            if (args.Length >= 2 && args[0] == "--selftest-xo") { Environment.Exit(HatabaGames.XoSelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-autoclave <folder>  (autoclave records: reading, what to check, search, CSV and PDF)
            if (args.Length >= 2 && args[0] == "--selftest-autoclave") { Environment.Exit(Autoclave.SelfTest(args[1], AutoclavePage.OnePdf)); return; }
            // build check: ElhattabXRay.exe --selftest-keyboard <folder>  (names typed with the wrong keyboard layout are found)
            // build check: ElhattabXRay.exe --selftest-lowdose <folder>  (low-dose clean-up and exposure reading on a made-up X-ray)
            if (args.Length >= 2 && args[0] == "--selftest-lowdose") { Environment.Exit(LowDoseCore.SelfTest(args[1])); return; }
            if (args.Length >= 2 && args[0] == "--selftest-keyboard") { Environment.Exit(KeyboardSwap.SelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-safety <folder>  (folder move, data file copies, clinic sync never wipes)
            if (args.Length >= 2 && args[0] == "--selftest-safety") { Environment.Exit(SafetyTest.Run(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-owed <folder>  (a clinic change KP's database refuses is kept and tried again)
            if (args.Length >= 2 && args[0] == "--selftest-owed") { Environment.Exit(ClinicSync.OwedSelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-capture <folder>  (sensor shots: raw copies, ledger, listing)
            // build check: ElhattabXRay.exe --selftest-activity <folder>  (activity log: counting, masking, day file)
            if (args.Length >= 2 && args[0] == "--selftest-activity") { Environment.Exit(Activity.SelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-live <folder>  (a change in the clinic app starts a sync at once)
            if (args.Length >= 2 && args[0] == "--selftest-live") { Environment.Exit(ClinicLive.SelfTest(args[1])); return; }
            // build check: ElhattabXRay.exe --selftest-home <folder>  (a drive-relative home folder is put right)
            if (args.Length >= 2 && args[0] == "--selftest-home") { Environment.Exit(HomeFix.SelfTest(args[1])); return; }
            if (args.Length >= 2 && args[0] == "--selftest-capture") { Environment.Exit(CaptureLog.SelfTest(args[1])); return; }
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => UiError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                if (e.IsTerminating) Fatal("Fatal error", e.ExceptionObject as Exception);
                else { Log.Write("Error on a helper thread (the app went on)", e.ExceptionObject as Exception); SafeStart.Crashed("Error on a helper thread (the app went on)", e.ExceptionObject as Exception, false); }
            };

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
                opened = Stopwatch.StartNew();
                HomeFix.Run(); Step("home");                                    // a home folder saved as "D:Folder" (no \) is put right, before the settings are read
                if (Updater.Guard()) return;                                    // puts the old version back if the new one keeps failing
                if (Updater.PendingVersion() != null && Updater.ApplyPending()) return;   // install a downloaded update first, like Elhattab Portals
                // Windows remembers which parts the last start needed and gets them ready on another processor core
                Step("update");
                try { System.Runtime.ProfileOptimization.SetProfileRoot(Settings.Dir); System.Runtime.ProfileOptimization.StartProfile("start.profile"); } catch { }
                SafeStart.Begin();                                              // two crashes in a row: open with the extras paused
                Updater.CheckEarly();                                           // look for a fixed version even if the window never opens
                try { Install.EnsureStartup(); } catch (Exception ex) { Log.Write("Start-up entry", ex); }
                try { var ti = new Thread(Install.RefreshIcon) { IsBackground = true }; ti.SetApartmentState(ApartmentState.STA); ti.Start(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                ToolStripManager.Renderer = new MenuLook();                      // every menu in the app's own colours
                Step("startup");
                try
                {
                    Application.Run(new MainForm());
                }
                catch (Exception ex)
                {
                    // the window itself failed to open: note it, install a downloaded fix if there is one, else open again (safer)
                    Fatal("The window could not open", ex);
                    if (Updater.PendingVersion() == null && SafeStart.Level < 2)
                    {
                        Log.Write("Opening again" + (SafeStart.Level == 0 ? "" : " in safe mode") + " in a moment");
                        try { Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 4 >nul & start \"\" \"" + Application.ExecutablePath + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden }); } catch { }
                    }
                    else if (Updater.PendingVersion() == null)
                        MessageBox.Show("Elhattab X-Ray could not open: " + ex.Message + "\n\nYour X-rays are safe. Details are in " + SafeStart.CrashLog, "Elhattab X-Ray");
                }
            }
        }

        static bool fatalDone;
        /// <summary>Something the app can't go on from: write it all down, and if a newer version is already downloaded, install it.</summary>
        static void Fatal(string what, Exception ex)
        {
            Log.Write(what, ex);
            SafeStart.Crashed(what, ex);
            if (fatalDone) return;
            fatalDone = true;
            try { if (Updater.PendingVersion() != null) Updater.ApplyPending(); } catch { }
        }

        static string lastUiError; static DateTime lastUiShown = DateTime.MinValue; static int uiErrors;
        /// <summary>An error on the window's thread: the app goes on. Shown once (not again for 10 minutes), every one is logged in full.</summary>
        static void UiError(Exception ex)
        {
            Log.Write("Unexpected error", ex);
            uiErrors++;
            if (uiErrors <= 20) SafeStart.Crashed("Unexpected error (the app went on)", ex, false);
            string msg = ex != null ? ex.Message : "";
            if (msg == lastUiError && (DateTime.Now - lastUiShown).TotalMinutes < 10) return;
            if ((DateTime.Now - lastUiShown).TotalSeconds < 20) return;
            lastUiError = msg; lastUiShown = DateTime.Now;
            try { MessageBox.Show("Something went wrong: " + msg + "\n\nYour X-rays are safe and the app keeps running. Details are in " + SafeStart.CrashLog, "Elhattab X-Ray"); } catch { }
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
