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
        public event Action<string, bool> NewXray;        // full path of a captured PNG, true when it is an older shot found later (background thread)
        public event Action<SensorState, string> StateChanged;
        /// <summary>Each step of a shot as the sensor service reports it: busy, saving, captured, noimage, savefailed (background thread).</summary>
        public event Action<string, string> Progress;
        /// <summary>Raised once, after the first start of this version, with how many older shots never reached a patient.</summary>
        public event Action<int> OldUnfiled;
        public static string CaptureDir { get { return Path.Combine(Settings.Dir, "capture"); } }
        string StateFile { get { return Path.Combine(CaptureDir, "state.txt"); } }
        /// <summary>While this file exists the sensor service leaves the sensor to KP Dental ("Give the sensor back to KP Dental").</summary>
        public static string KpTurnFile { get { return Path.Combine(CaptureDir, "kp-turn.flag"); } }
        public static void SetKpTurn(bool on)
        {
            try
            {
                Directory.CreateDirectory(CaptureDir);
                if (on) File.WriteAllText(KpTurnFile, DateTime.Now.ToString("o"));
                else if (File.Exists(KpTurnFile)) File.Delete(KpTurnFile);
            }
            catch (Exception ex) { Log.Write("Could not " + (on ? "set" : "clear") + " the KP Dental turn", ex); }
        }
        /// <summary>The service's own word for its state: connecting, ready, busy, saving, captured, noimage, savefailed, nosensor, inuse, error.</summary>
        public string Raw { get; private set; }
        public bool Running { get { try { return Process.GetProcessesByName("ElhattabSensor").Length > 0; } catch { return false; } } }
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
            if (backupAsked || SafeStart.On) return;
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
            relaunchGap = 3;
            stop = false;                         // Reconnect calls Stop() then Start(): without this the loop never ran again
            lastStart = DateTime.MinValue;
            lastStateText = "";
            Directory.CreateDirectory(CaptureDir);
            SetKpTurn(S.SensorToKp);
            CaptureLog.Dir = CaptureDir;
            if (!CaptureLog.Exists && firstRunBefore == DateTime.MinValue) firstRunBefore = DateTime.Now;     // shots from before this version
            StartWatcher();
            int mine = ++loopGen;                 // an older loop (from before a Reconnect) sees the new number and ends
            new Thread(() => Loop(mine)) { IsBackground = true, Name = "Sensor host" }.Start();
        }
        volatile int loopGen;

        void StartWatcher()
        {
            try { if (watcher != null) watcher.Dispose(); } catch { }
            try
            {
                watcher = new FileSystemWatcher(CaptureDir, "*.png") { NotifyFilter = NotifyFilters.FileName, InternalBufferSize = 65536 };
                watcher.Renamed += (s, e) => Arrived(e.FullPath, false);
                watcher.Created += (s, e) => Arrived(e.FullPath, false);
                watcher.Error += (s, e) => { Log.Write("Capture folder watch error; the sweep picks up anything missed", e.GetException()); restartWatcher = true; };
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) { Log.Write("Cannot watch the capture folder; the sweep picks up new X-rays instead", ex); }
        }
        volatile bool restartWatcher;

        public void Stop()
        {
            stop = true;
            try { if (watcher != null) watcher.Dispose(); } catch { }
            try { if (proc != null && !proc.HasExited) { proc.Kill(); proc.WaitForExit(3000); } } catch { }
            try { foreach (var p in Process.GetProcessesByName("ElhattabSensor")) { try { p.Kill(); p.WaitForExit(3000); } catch { } } } catch { }
            proc = null;
        }

        // shots handed to the app and not yet confirmed, and how often each one failed
        readonly System.Collections.Generic.HashSet<string> inFlight = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly System.Collections.Generic.Dictionary<string, int> fails = new System.Collections.Generic.Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly System.Collections.Generic.Dictionary<string, DateTime> retryAt = new System.Collections.Generic.Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        public const int MaxTries = 3;

        void Arrived(string path, bool older)
        {
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return;
            if (!string.Equals(Path.GetDirectoryName(path).TrimEnd('\\'), CaptureDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            if (CaptureLog.Known(path)) return;
            lock (inFlight)
            {
                if (inFlight.Contains(path)) return;
                int n; if (fails.TryGetValue(path, out n) && n >= MaxTries) return;
                DateTime at; if (retryAt.TryGetValue(path, out at) && DateTime.Now < at) return;
                inFlight.Add(path);
            }
            Log.Write((older ? "Sensor shot found that hadn't arrived: " : "Sensor captured ") + path);
            var h = NewXray;
            if (h != null) h(path, older);
            else lock (inFlight) inFlight.Remove(path);
        }

        /// <summary>The app tells the host how the shot went. A failed one is tried again (after 10 s, then 1 minute),
        /// then left in the capture folder for the Sensor shots window. Returns how many tries failed so far.</summary>
        public int Done(string path, bool ok)
        {
            lock (inFlight)
            {
                inFlight.Remove(path);
                if (ok) { fails.Remove(path); retryAt.Remove(path); return 0; }
                int n; fails.TryGetValue(path, out n); n++; fails[path] = n;
                retryAt[path] = DateTime.Now.AddSeconds(n == 1 ? 10 : 60);
                return n;
            }
        }

        /// <summary>Anything in the capture folder that isn't in a patient's file yet: a shot the folder watch missed, one that
        /// failed and waits for another try, one saved while this app was closed, or a raw copy the service couldn't finish.</summary>
        void Sweep()
        {
            if (restartWatcher) { restartWatcher = false; StartWatcher(); }
            foreach (var f in CaptureLog.Files(2))
            {
                if (stop) return;
                if (CaptureLog.Known(f)) continue;
                var age = DateTime.Now - CaptureLog.TimeOf(f);
                string path = f;
                if (f.EndsWith(".raw16", StringComparison.OrdinalIgnoreCase))
                {
                    if (age.TotalSeconds < 15) continue;            // the service may still be writing its PNG
                    try { path = CaptureLog.RawToPng(f); }
                    catch (Exception ex) { Log.Write("A raw sensor shot could not be read: " + f, ex); CaptureLog.Mark(f, "old-unfiled", ""); continue; }
                }
                else if (age.TotalSeconds < 3) continue;           // the folder watch hands it over
                Arrived(path, age.TotalSeconds > 90);
            }
        }

        DateTime firstRunBefore = DateTime.MinValue;
        bool firstRunDone;
        void FirstRun()
        {
            if (firstRunDone) return;
            firstRunDone = true;
            if (firstRunBefore == DateTime.MinValue) return;
            int n = 0;
            try { n = CaptureLog.FirstRun(firstRunBefore); } catch (Exception ex) { Log.Write("Sensor shots: first look failed", ex); }
            var h = OldUnfiled; if (n > 0 && h != null) h(n);
        }

        void Loop(int mine)
        {
            DateTime started = DateTime.Now, lastSweep = DateTime.MinValue;
            while (!stop && mine == loopGen)
            {
                try
                {
                    if ((proc == null || proc.HasExited) && (DateTime.Now - lastStart).TotalSeconds > relaunchGap) Launch();
                    ReadState();
                    if (!firstRunDone && (firstRunBefore == DateTime.MinValue || (DateTime.Now - started).TotalSeconds > 20)) FirstRun();
                    if (firstRunDone && (DateTime.Now - lastSweep).TotalSeconds >= 5) { lastSweep = DateTime.Now; Sweep(); }
                }
                catch (Exception ex) { Log.Write("Sensor host", ex); }
                Thread.Sleep(300);          // short, so "X-ray being taken" shows at once
            }
        }

        // the service exits when there's no sensor or KP holds it; starting it again every few seconds made the PC slow, so wait longer each time
        double relaunchGap = 3;
        void Launch()
        {
            // the service now reconnects by itself and only exits after several failed tries in a row, so start it again soon:
            // at most 10 s apart (was 45 s)
            if ((DateTime.Now - lastStart).TotalSeconds < 60) relaunchGap = Math.Min(10, relaunchGap * 2); else relaunchGap = 3;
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
            Raw = st;
            if (st == "busy" || st == "saving" || st == "captured" || st == "noimage" || st == "savefailed")
            {
                var pr = Progress; if (pr != null) try { pr(st, msg); } catch { }
            }
            switch (st)
            {
                case "ready": Set(SensorState.Ready, "Sensor ready"); break;
                case "busy": break;          // also comes when another room takes an X-ray: nothing changes until a picture comes ("saving")
                case "saving": Set(SensorState.Captured, "Saving X-ray…"); break;
                case "captured": Set(SensorState.Captured, "X-ray received"); break;
                case "noimage": Set(SensorState.Ready, "Sensor ready"); break;
                case "savefailed": Set(SensorState.Captured, msg); break;
                case "connecting": Set(SensorState.Preparing, "Connecting to the sensor"); break;
                case "inuse": Set(SensorState.KpClosed, msg == "" ? "KP Dental is using the sensor" : msg); break;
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
