using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ElhattabXRay
{
    /// <summary>Runs ElhattabSensor.exe (32-bit), which keeps the sensor connected through KP's driver files
    /// without KP Dental being open, and turns its saved exposures into new X-rays.</summary>
    public class SensorHost
    {
        readonly Settings S;
        public event Action<string> NewXray;              // full path of a captured PNG (background thread)
        public event Action<SensorState, string> StateChanged;
        public static string CaptureDir { get { return Path.Combine(Settings.Dir, "capture"); } }
        string StateFile { get { return Path.Combine(CaptureDir, "state.txt"); } }
        Process proc;
        FileSystemWatcher watcher;
        volatile bool stop;
        string lastStateText = "";
        public SensorState State { get; private set; }
        public string Message { get; private set; }
        DateTime lastStart = DateTime.MinValue;

        public SensorHost(Settings s) { S = s; State = SensorState.Unknown; Message = "Starting the sensor"; }

        /// <summary>True when KP's sensor driver (FpdSys.dll) is found. If it isn't where the setting says, looks where KP Dental
        /// really is (its running program, its saved program path, the usual folders on every drive) and remembers the answer.</summary>
        public static bool Available(Settings s)
        {
            if (File.Exists(Path.Combine(s.KpClientDir ?? "", "FpdSys.dll"))) { MaybeBackup(s); return true; }
            lock (scanLock)
            {
                if ((DateTime.Now - lastScan).TotalSeconds < 60) return false;       // looked a moment ago; don't scan on every tick
                lastScan = DateTime.Now;
            }
            string found = FindClientDir(s);
            if (found == null)
            {
                // KP's driver is gone: run from our own copy so the sensor keeps working without KP Dental
                string bk = DriverBackup.Find(s);
                if (bk != null) { Log.Write("KP's driver is missing: using the backup in " + bk); s.KpClientDir = bk; try { s.Save(); } catch { } return true; }
            }
            if (found == null) { Log.Write("KP's sensor driver (FpdSys.dll) was not found; saved folder: " + s.KpClientDir); return false; }
            Log.Write("KP's sensor driver found in " + found + " (the saved folder was " + s.KpClientDir + ")");
            s.KpClientDir = found; try { s.Save(); } catch { }
            return true;
        }

        static bool backupAsked;
        static void MaybeBackup(Settings s)
        {
            if (backupAsked) return;
            backupAsked = true;
            // a minute after start, when the app is quiet; copies only what changed
            var t = new System.Threading.Timer(_ => { try { DriverBackup.BackupAsync(s, false, null); } catch { } }, null, 180000, System.Threading.Timeout.Infinite);
            keep = t;
        }
        static object keep;

        static readonly object scanLock = new object();
        static DateTime lastScan = DateTime.MinValue;

        public const string DriverMissing = "Sensor driver not found: open KP Dental once, or install it again";

        static string FindClientDir(Settings s)
        {
            foreach (var d in Candidates(s))
            {
                try { if (!string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "FpdSys.dll"))) return d.TrimEnd('\\'); } catch { }
            }
            return null;
        }

        static System.Collections.Generic.IEnumerable<string> Candidates(Settings s)
        {
            yield return s.KpClientDir;
            if (!string.IsNullOrEmpty(s.KpExe)) { string d = null; try { d = Path.GetDirectoryName(s.KpExe); } catch { } yield return d; }
            foreach (var d in RunningKpDirs()) yield return d;
            var drives = new System.Collections.Generic.List<string>();
            try { foreach (var dr in DriveInfo.GetDrives()) if (dr.DriveType == DriveType.Fixed && dr.IsReady) drives.Add(dr.Name); } catch { }
            foreach (var root in drives)
            {
                yield return Path.Combine(root, "KP Dental", "KP Dental-Client");
                yield return Path.Combine(root, "KP Dental", "KP Dental-Client", "bin");
                yield return Path.Combine(root, "KP Dental-Client");
                yield return Path.Combine(root, "Program Files", "KP Dental", "KP Dental-Client");
                yield return Path.Combine(root, "Program Files (x86)", "KP Dental", "KP Dental-Client");
            }
            // KP's folder one or two levels down from each drive root
            foreach (var root in drives)
            {
                string[] top; try { top = Directory.GetDirectories(root); } catch { continue; }
                foreach (var t in top)
                {
                    string n = Path.GetFileName(t);
                    if (n.IndexOf("kp", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    yield return t;
                    string[] sub; try { sub = Directory.GetDirectories(t); } catch { continue; }
                    foreach (var u in sub) yield return u;
                }
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        /// <summary>The folder of every running KP Dental program (works even though KP runs as administrator).</summary>
        static System.Collections.Generic.IEnumerable<string> RunningKpDirs()
        {
            var list = new System.Collections.Generic.List<string>();
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    string n = p.ProcessName;
                    if (n.IndexOf("KP", StringComparison.OrdinalIgnoreCase) < 0 || n.IndexOf("Dental", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    IntPtr h = OpenProcess(0x1000, false, p.Id);       // PROCESS_QUERY_LIMITED_INFORMATION
                    if (h == IntPtr.Zero) continue;
                    try { var sb = new StringBuilder(1024); int size = sb.Capacity; if (QueryFullProcessImageName(h, 0, sb, ref size)) list.Add(Path.GetDirectoryName(sb.ToString())); }
                    finally { CloseHandle(h); }
                }
            }
            catch { }
            return list;
        }

        public void Start()
        {
            relaunchGap = 5;
            stop = false;                         // Reconnect calls Stop() then Start(): without this the loop never ran again
            lastStart = DateTime.MinValue;
            lastStateText = "";
            Directory.CreateDirectory(CaptureDir);
            watcher = new FileSystemWatcher(CaptureDir, "*.png") { NotifyFilter = NotifyFilters.FileName };
            watcher.Renamed += (s, e) => Arrived(e.FullPath);
            watcher.Created += (s, e) => Arrived(e.FullPath);
            watcher.EnableRaisingEvents = true;
            new Thread(Loop) { IsBackground = true, Name = "Sensor host" }.Start();
        }

        public void Stop()
        {
            stop = true;
            try { if (watcher != null) watcher.Dispose(); } catch { }
            try { if (proc != null && !proc.HasExited) { proc.Kill(); proc.WaitForExit(3000); } } catch { }
            try { foreach (var p in Process.GetProcessesByName("ElhattabSensor")) { try { p.Kill(); p.WaitForExit(3000); } catch { } } } catch { }
            proc = null;
        }

        readonly System.Collections.Generic.HashSet<string> seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Arrived(string path)
        {
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return;
            lock (seen) { if (!seen.Add(path)) return; }
            Thread.Sleep(300);
            Log.Write("Sensor captured " + path);
            var h = NewXray; if (h != null) h(path);
        }

        void Loop()
        {
            while (!stop)
            {
                try
                {
                    if ((proc == null || proc.HasExited) && (DateTime.Now - lastStart).TotalSeconds > relaunchGap) Launch();
                    ReadState();
                }
                catch (Exception ex) { Log.Write("Sensor host", ex); }
                Thread.Sleep(700);
            }
        }

        // the service exits when there's no sensor or KP holds it; starting it again every few seconds made the PC slow, so wait longer each time
        double relaunchGap = 5;
        void Launch()
        {
            if ((DateTime.Now - lastStart).TotalSeconds < 60) relaunchGap = Math.Min(120, relaunchGap * 2); else relaunchGap = 5;
            lastStart = DateTime.Now;
            string exe = Path.Combine(Updater.AppDir, "ElhattabSensor.exe");
            if (!File.Exists(exe)) { Set(SensorState.Unknown, "Sensor service missing"); return; }
            if (Process.GetProcessesByName("ElhattabSensor").Length > 0) return;      // still running from before
            string args = Q(S.KpClientDir) + " " + Q(string.IsNullOrEmpty(S.SensorWorkDir) ? "auto" : S.SensorWorkDir) + " " + Q(CaptureDir) + " " +
                          Process.GetCurrentProcess().Id + " " + (S.SensorInvert ? "1" : "0");
            proc = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Updater.AppDir });
            Log.Write("Started sensor service");
        }

        static string Q(string s) { return "\"" + (s ?? "").TrimEnd('\\') + "\""; }

        void ReadState()
        {
            string t;
            try { if (!File.Exists(StateFile)) return; t = File.ReadAllText(StateFile); } catch { return; }
            if (t == lastStateText) return;
            lastStateText = t;
            var parts = t.Split('|');
            string st = parts[0].Trim(), msg = parts.Length > 1 ? parts[1] : "";
            switch (st)
            {
                case "ready": Set(SensorState.Ready, "Sensor ready"); break;
                case "busy": Set(SensorState.Preparing, "Receiving X-ray…"); break;
                case "captured": Set(SensorState.Captured, "X-ray received"); break;
                case "connecting": Set(SensorState.Preparing, "Connecting to the sensor"); break;
                case "inuse": Set(SensorState.KpClosed, "KP Dental is using the sensor"); break;
                case "nosensor": Set(SensorState.Unknown, "Plug in the sensor"); break;
                default: Set(SensorState.Unknown, msg == "" ? "Sensor problem" : msg); break;
            }
        }

        void Set(SensorState s, string msg)
        {
            if (s == State && msg == Message) return;
            State = s; Message = msg;
            var h = StateChanged; if (h != null) h(s, msg);
        }
    }
}
