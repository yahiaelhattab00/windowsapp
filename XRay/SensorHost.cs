using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

        public static bool Available(Settings s) { return File.Exists(Path.Combine(s.KpClientDir ?? "", "FpdSys.dll")); }

        public void Start()
        {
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
                    if ((proc == null || proc.HasExited) && (DateTime.Now - lastStart).TotalSeconds > 5) Launch();
                    ReadState();
                }
                catch (Exception ex) { Log.Write("Sensor host", ex); }
                Thread.Sleep(700);
            }
        }

        void Launch()
        {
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
