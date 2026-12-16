using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace ElhattabXRay
{
    /// <summary>Hands the sensor between KP Dental and Elhattab X-Ray. Only one program can hold the sensor: while KP Dental
    /// is open it has it. "Use the sensor here" closes KP Dental (and KP Sensor Helper, which would open it again);
    /// "Give it back" makes the sensor service let go and opens KP Dental. KP Dental's server is never touched.</summary>
    public static class SensorSwitch
    {
        static readonly string[] KpNames = { "KP Dental", "KPDental" };
        const string Helper = "KPSensorHelper";

        public static bool KpRunning() { return KpNames.Any(Running); }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        /// <summary>When Windows started.</summary>
        public static DateTime BootTime { get { return DateTime.Now - TimeSpan.FromMilliseconds(GetTickCount64()); } }

        /// <summary>When the KP Dental program that is open now was started (works although KP Dental runs as administrator), or null.</summary>
        public static DateTime? KpStartedAt()
        {
            DateTime? first = null;
            foreach (var n in KpNames)
                foreach (var p in Procs(n))
                {
                    IntPtr h = OpenProcess(0x1000, false, p.Id);       // PROCESS_QUERY_LIMITED_INFORMATION
                    if (h == IntPtr.Zero) continue;
                    try
                    {
                        long c, e, k, u;
                        if (GetProcessTimes(h, out c, out e, out k, out u)) { var t = DateTime.FromFileTime(c); if (first == null || t < first) first = t; }
                    }
                    catch { }
                    finally { CloseHandle(h); }
                }
            return first;
        }

        /// <summary>KP Dental opened by itself with Windows (its own start-up or KP Sensor Helper), not by the doctor later in the day.</summary>
        public static bool KpOpenedWithWindows()
        {
            try { var t = KpStartedAt(); return t != null && (t.Value - BootTime).TotalMinutes <= 10; } catch { return false; }
        }

        static bool Running(string name) { try { return Process.GetProcessesByName(name).Length > 0; } catch { return false; } }

        /// <summary>Closes KP Dental (and KP Sensor Helper). Asks it nicely first, then ends it; KP Dental runs as administrator,
        /// so ending it may need Windows' permission (one question). Returns null when it is closed, else why not.</summary>
        public static string CloseKp()
        {
            Kill(Helper);                                         // it reopens KP Dental by itself
            foreach (var n in KpNames)
                foreach (var p in Procs(n))
                    try { if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow(); } catch { }
            if (WaitGone(8000) && !Running(Helper)) { Log.Write("KP Dental closed to hand the sensor to Elhattab X-Ray"); return null; }
            foreach (var n in KpNames) Kill(n);
            if (WaitGone(4000) && !Running(Helper)) { Log.Write("KP Dental ended to hand the sensor to Elhattab X-Ray"); return null; }

            // still there: it runs as administrator, so end it with Windows' permission
            try
            {
                string args = "/f /t" + string.Concat(KpNames.Select(n => " /im \"" + n + ".exe\"")) + " /im \"" + Helper + ".exe\"";
                var p = Process.Start(new ProcessStartInfo("taskkill.exe", args) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                if (p != null) p.WaitForExit(20000);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return "Windows asked for permission and it wasn't given, so KP Dental is still open and keeps the sensor.";
            }
            catch (Exception ex) { Log.Write("Could not end KP Dental as administrator", ex); }
            if (WaitGone(5000)) { Log.Write("KP Dental ended (as administrator) to hand the sensor to Elhattab X-Ray"); return null; }
            return "KP Dental didn't close, so it keeps the sensor. Close KP Dental yourself, then press the button again.";
        }

        /// <summary>Opens KP Dental (its server first if it isn't running). Returns null when started, else why not.</summary>
        public static string StartKp(Settings s)
        {
            if (KpRunning()) return null;
            string exe = s.KpExe;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                string alt = Path.Combine(s.KpClientDir ?? "", "KP Dental.exe");
                if (File.Exists(alt)) exe = alt;
            }
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return "KP Dental wasn't found on this PC, so open it yourself.";
            try
            {
                if (!string.IsNullOrEmpty(s.KpServerExe) && File.Exists(s.KpServerExe) && !Running(s.KpServerProcess))
                {
                    Process.Start(new ProcessStartInfo(s.KpServerExe) { WorkingDirectory = Path.GetDirectoryName(s.KpServerExe) });
                    Thread.Sleep(3000);
                }
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe) });
                Log.Write("Opened KP Dental to give it the sensor");
                return null;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return "Windows asked for permission to open KP Dental and it wasn't given. Open KP Dental yourself."; }
            catch (Exception ex) { Log.Write("Could not open KP Dental", ex); return "KP Dental couldn't be opened (" + ex.Message + "). Open it yourself."; }
        }

        static Process[] Procs(string n) { try { return Process.GetProcessesByName(n); } catch { return new Process[0]; } }

        static void Kill(string name)
        {
            foreach (var p in Procs(name))
                try { p.Kill(); } catch { }                        // access denied when it runs as administrator: handled after
        }

        static bool WaitGone(int ms)
        {
            for (int t = 0; t < ms; t += 250) { if (!KpRunning()) return true; Thread.Sleep(250); }
            return !KpRunning();
        }
    }
}
