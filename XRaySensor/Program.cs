using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ElhattabSensor
{
    /// <summary>
    /// Keeps the iRay / Woodpecker intraoral sensor (KP K-Sensor) connected and ready all the time, through the
    /// iDetector SDK that KP Dental installs (FpdSys.dll, 32-bit). Every exposure is saved as a 16-bit PNG into the
    /// capture folder; Elhattab X-Ray picks it up from there. KP Dental doesn't need to be open.
    ///
    /// Usage: ElhattabSensor.exe "&lt;KP client folder&gt;" "&lt;sensor work folder or 'auto'&gt;" "&lt;capture folder&gt;" &lt;parent pid&gt; &lt;invert 0|1&gt;
    /// State is written to &lt;capture folder&gt;\state.txt: state|message|time   (state: connecting, ready, busy, captured, nosensor, inuse, error)
    /// </summary>
    static class Program
    {
        static string kpDir, workArg, outDir, stateFile, logFile;
        static int parentPid; static bool invert = true;
        static int detId = -1;
        static volatile bool connected, wantStop;
        static Fpd.FnCallback callbackKeepAlive;
        static DateTime lastImage = DateTime.MinValue;
        static readonly object L = new object();

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length < 4) return 2;
            kpDir = args[0].TrimEnd('\\'); workArg = args[1]; outDir = args[2]; int.TryParse(args[3], out parentPid);
            if (args.Length > 4) invert = args[4] != "0";
            Directory.CreateDirectory(outDir);
            stateFile = Path.Combine(outDir, "state.txt"); logFile = Path.Combine(outDir, "sensor-log.txt");
            bool created;
            using (var m = new Mutex(true, @"Global\ElhattabSensor", out created))
            {
                if (!created) { Log("Another sensor service is already running"); return 3; }
                try { Run(); }
                catch (Exception ex) { Log("Fatal: " + ex); State("error", ex.Message); }
                finally { try { if (detId >= 0) { Fpd.Invoke(detId, Cmd.Disconnect, IntPtr.Zero, 0); Thread.Sleep(500); Fpd.Destroy(detId); } } catch { } }
            }
            return 0;
        }

        static void Run()
        {
            if (!File.Exists(Path.Combine(kpDir, "FpdSys.dll"))) { State("error", "KP Dental's sensor driver (FpdSys.dll) was not found in " + kpDir); WaitParent(); return; }
            Native.SetDllDirectory(kpDir);
            Directory.SetCurrentDirectory(kpDir);
            Log("Sensor service started (driver folder " + kpDir + ")");
            callbackKeepAlive = OnEvent;

            // KP Dental and this service can't share the sensor: while KP Dental is open it gets the sensor and this
            // service doesn't touch it (trying to connect while KP holds it knocked the sensor off for both).
            if (KpHoldsSensor()) { WaitWhileKp(); return; }

            bool any = false;
            foreach (var dir in WorkDirs())
            {
                any = true;
                if (KpHoldsSensor()) { WaitWhileKp(); return; }
                if (TryConnect(dir)) break;
                if (wantStop || !ParentAlive()) return;
            }
            if (!connected)
            {
                // a failed connect can leave the driver stuck inside this process: report, then exit so a fresh copy tries again
                State("nosensor", any ? "Sensor not found: check the cable, then press Reconnect" : "No sensor settings found in KP Dental's folder");
                Sleep(6000);
                return;
            }
            while (!wantStop && ParentAlive() && connected)
            {
                if (KpHoldsSensor())
                {
                    Log("KP Dental opened: handing the sensor to it");
                    Release();
                    WaitWhileKp();
                    return;                       // exit; Elhattab X-Ray starts a fresh service once KP Dental closes
                }
                Sleep(1000);
            }
            if (!connected) Log("Sensor lost: restarting the service");
        }

        static void Release()
        {
            connected = false;
            try { if (detId >= 0) { Fpd.Invoke(detId, Cmd.Disconnect, IntPtr.Zero, 0); Thread.Sleep(800); Fpd.Destroy(detId); } } catch { }
            detId = -1;
        }

        static void WaitWhileKp()
        {
            State("inuse", "KP Dental is using the sensor");
            while (!wantStop && ParentAlive() && KpHoldsSensor()) Thread.Sleep(1500);
            Thread.Sleep(3000);                   // let KP Dental let go of the sensor
        }

        static bool ParentAlive()
        {
            if (parentPid <= 0) return true;
            try { var p = Process.GetProcessById(parentPid); return !p.HasExited; } catch { return false; }
        }

        static void WaitParent() { while (ParentAlive()) Thread.Sleep(2000); }
        static void Sleep(int ms) { for (int t = 0; t < ms && !wantStop && ParentAlive(); t += 250) Thread.Sleep(250); }

        static bool KpHoldsSensor()
        {
            try { return Process.GetProcessesByName("KP Dental").Length > 0 || Process.GetProcessesByName("KPDental").Length > 0; } catch { return false; }
        }

        /// <summary>The sensor's work folder (config.ini, calibration files) inside KP's sensorConfig\Sensor. Newest first.</summary>
        static IEnumerable<string> WorkDirs()
        {
            if (!string.IsNullOrEmpty(workArg) && workArg != "auto" && Directory.Exists(workArg)) { yield return workArg; yield break; }
            string root = Path.Combine(kpDir, "sensorConfig", "Sensor");
            if (!Directory.Exists(root)) yield break;
            // a folder whose log shows received images is the real sensor; then the newest log
            var dirs = Directory.GetDirectories(root).Where(d => File.Exists(Path.Combine(d, "config.ini"))).Select(d => new
            {
                d,
                real = SafeContains(Path.Combine(d, "Detector.log"), "Image received"),
                when = SafeTime(Path.Combine(d, "Detector.log"))
            }).OrderByDescending(x => x.real).ThenByDescending(x => x.when).Select(x => x.d).ToList();
            foreach (var d in dirs) yield return d;
        }

        // Detector.log grows for months: look only at its last 400 KB instead of reading all of it on every start
        static bool SafeContains(string f, string text)
        {
            try
            {
                if (!File.Exists(f)) return false;
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long keep = Math.Min(fs.Length, 400000);
                    fs.Seek(fs.Length - keep, SeekOrigin.Begin);
                    var buf = new byte[keep]; int got = 0, n;
                    while (got < keep && (n = fs.Read(buf, got, (int)keep - got)) > 0) got += n;
                    return Encoding.Default.GetString(buf, 0, got).Contains(text);
                }
            }
            catch { return false; }
        }
        static DateTime SafeTime(string f) { try { return File.Exists(f) ? File.GetLastWriteTime(f) : DateTime.MinValue; } catch { return DateTime.MinValue; } }

        // ------------------------------------------------------------------ connect
        static readonly ManualResetEvent taskDone = new ManualResetEvent(false);
        static int taskCmd, taskResult;
        static volatile bool errorDuringTask;

        static bool TryConnect(string workDir)
        {
            State("connecting", "Connecting to the sensor");
            string wd = workDir.TrimEnd('\\') + "\\";
            int id;
            int r = Fpd.Create(wd, callbackKeepAlive, out id);
            Log("Create(" + wd + ") = " + r + ", id " + id);
            if (r != 0 || id < 0) { return false; }
            detId = id;
            if (!RunCmd(Cmd.Connect, null, 20000))
            {
                Log("Connect failed in " + wd);
                try { Fpd.Destroy(detId); } catch { }
                detId = -1;
                return false;
            }
            // the same corrections KP uses: software post-offset + gain + defect (0x160000)
            RunCmd(Cmd.SetCorrectOption, 0x160000, 10000);
            connected = true;
            Log("Sensor ready (" + Path.GetFileName(workDir.TrimEnd('\\')) + ")");
            State("ready", "Sensor ready");
            return true;
        }

        /// <summary>Starts a command and waits for its result event. Returns true on success.</summary>
        static bool RunCmd(int cmd, int? intParam, int timeoutMs)
        {
            taskDone.Reset(); taskCmd = cmd; taskResult = -1; errorDuringTask = false;
            int r;
            if (intParam == null) r = Fpd.Invoke(detId, cmd, IntPtr.Zero, 0);
            else
            {
                var buf = Marshal.AllocHGlobal(Fpd.CmdParamSize);
                try
                {
                    var zero = new byte[Fpd.CmdParamSize];
                    Marshal.Copy(zero, 0, buf, zero.Length);
                    Marshal.WriteInt32(buf, 0, 0);            // pt = IPT_VARIANT
                    Marshal.WriteInt32(buf, 4, 0);            // var.vt = IVT_INT
                    Marshal.WriteInt32(buf, 8, intParam.Value); // var.val.nVal
                    r = Fpd.Invoke(detId, cmd, buf, 1);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            Log("Invoke(" + cmd + ") = " + r);
            if (r == 0) { taskDone.WaitOne(1500); return true; }    // finished at once
            if (!taskDone.WaitOne(timeoutMs))
            {
                // event ids differ between SDK builds: without a result event, an error event means it failed
                Log("No result event for command " + cmd + " (return code " + r + "), errors seen: " + errorDuringTask);
                return !errorDuringTask;
            }
            return taskResult == 0;
        }

        // ------------------------------------------------------------------ events from the SDK
        static void OnEvent(int det, int evt, int level, IntPtr msg, int p1, int p2, int ptrLen, IntPtr pParam)
        {
            string m = "";
            try { m = msg == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(msg); } catch { }
            try
            {
                if (pParam != IntPtr.Zero && ptrLen >= 16 && TryImage(pParam, evt)) return;
                if (level == 2) errorDuringTask = true;
                Log("Event " + evt + " level " + level + " p1 " + p1 + " p2 " + p2 + (m != "" ? " : " + m : ""));
                if (evt == Evt.TaskSucceed && p1 == taskCmd) { taskResult = 0; taskDone.Set(); }
                else if (evt == Evt.TaskFailed && p1 == taskCmd) { taskResult = p2 == 0 ? 1 : p2; taskDone.Set(); }
                else if (evt == Evt.TaskCanceled && p1 == taskCmd) { taskResult = 2; taskDone.Set(); }
                if (evt == Evt.AutoTaskStarted || (evt == Evt.TaskSucceed && p1 == 1004)) { }
                if (evt == Evt.AutoTaskStarted) State("busy", "Receiving X-ray…");
                if (level == 2 && connected && (m.IndexOf("break", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("disconnect", StringComparison.OrdinalIgnoreCase) >= 0 || evt == Evt.CommFailure))
                {
                    Log("Sensor lost: the service restarts");
                    connected = false;             // Run() returns and the process exits; Elhattab X-Ray starts a fresh one
                    State("nosensor", "Sensor unplugged");
                }
            }
            catch (Exception ex) { Log("Event handling error: " + ex.Message); }
        }

        /// <summary>An IRayImage: width, height, bytes per pixel, pointer to 16-bit pixels.</summary>
        static bool TryImage(IntPtr p, int evt)
        {
            int w = Marshal.ReadInt32(p, 0), h = Marshal.ReadInt32(p, 4), bpp = Marshal.ReadInt32(p, 8);
            IntPtr data = Marshal.ReadIntPtr(p, 12);
            if (w < 200 || h < 200 || w > 6000 || h > 6000 || bpp != 2 || data == IntPtr.Zero) return false;
            var px = new short[w * h];
            Marshal.Copy(data, px, 0, px.Length);
            Log("Image event " + evt + ": " + w + "x" + h);
            lock (L)
            {
                var now = DateTime.Now;
                string name = now.ToString("yyyyMMdd-HHmmss-fff") + ".png";
                string tmp = Path.Combine(outDir, name + ".part"), final = Path.Combine(outDir, name);
                var u = new ushort[px.Length];
                for (int i = 0; i < u.Length; i++) { ushort v = unchecked((ushort)px[i]); u[i] = invert ? (ushort)(65535 - v) : v; }
                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray16, null, u, w * 2);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                using (var fs = File.Create(tmp)) enc.Save(fs);
                File.Move(tmp, final);
                lastImage = now;
                Log("Saved " + final);
            }
            State("captured", "X-ray received");
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(2500); if (connected) State("ready", "Sensor ready"); });
            return true;
        }

        // ------------------------------------------------------------------ state + log
        static void State(string state, string msg)
        {
            try
            {
                string t = state + "|" + msg + "|" + DateTime.Now.ToString("o");
                File.WriteAllText(stateFile + ".tmp", t, Encoding.UTF8);
                if (File.Exists(stateFile)) File.Delete(stateFile);
                File.Move(stateFile + ".tmp", stateFile);
            }
            catch { }
        }

        static void Log(string s)
        {
            try
            {
                lock (L)
                {
                    if (File.Exists(logFile) && new FileInfo(logFile).Length > 500000) { string o = logFile + ".old"; if (File.Exists(o)) File.Delete(o); File.Move(logFile, o); }
                    File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + s + "\r\n");
                }
            }
            catch { }
        }
    }

    static class Cmd
    {
        public const int Connect = 2, Disconnect = 3, SetCorrectOption = 6;     // as in KP's Detector.log
    }

    static class Evt
    {
        // iRay iDetector SDK event ids
        public const int GeneralInfo = 1, GeneralWarn = 2, GeneralError = 3, TaskSucceed = 4, TaskFailed = 5, TaskCanceled = 6,
                         AutoTaskStarted = 7, CommFailure = 1005;
    }

    static class Fpd
    {
        public const int MaxStr = 512;
        public const int CmdParamSize = 4 + (4 + 4 + 4 + MaxStr) + (4 + 4);   // IRayCmdParam, 1-byte packed, 32-bit

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void FnCallback(int nDetectorID, int nEventID, int nEventLevel, IntPtr pszMsg, int nParam1, int nParam2, int nPtrParamLen, IntPtr pParam);

        [DllImport("FpdSys.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        public static extern int Create(string pszWorkDir, FnCallback fpCallback, out int pDetectorID);
        [DllImport("FpdSys.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int Destroy(int nDetectorID);
        [DllImport("FpdSys.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int Invoke(int nDetectorID, int nCommandID, IntPtr pars, int nParCount);
        [DllImport("FpdSys.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int Abort(int nDetectorID);
    }

    static class Native
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetDllDirectory(string lpPathName);
    }
}
