using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;

namespace ElhattabXRay
{
    public enum SensorState { KpClosed, Unknown, Preparing, Ready, Captured }

    /// <summary>The link to KP Dental, which keeps driving the sensor in the background:
    /// notices each new X-ray file it saves and reads the sensor's state from its Open/Close button.
    /// Only reads KP Dental; never clicks it and never changes or deletes its files.</summary>
    public class KpLink
    {
        readonly Settings S;
        public event Action<string> NewXray;              // full path of the new file (background thread)
        public event Action<XImage> NewKpXray;            // an X-ray KP Dental saved into its own data folder (background thread)
        public event Action<string> Problem;              // message for the user
        public event Action<SensorState> StateChanged;

        public SensorState State { get; private set; }
        FileSystemWatcher watcher;
        readonly object gate = new object();
        readonly List<string> pending = new List<string>();
        DateTime lastEvent = DateTime.MinValue, capturedAt = DateTime.MinValue, lastStart = DateTime.MinValue;
        volatile bool stop;
        DateTime lastWatchTry = DateTime.Now;
        AutomationElement btn; DateTime lastScan = DateTime.MinValue;
        bool warnedUnsupported;

        public KpLink(Settings s) { S = s; State = SensorState.Unknown; }

        public void Start()
        {
            StartWatcher();
            new Thread(FileLoop) { IsBackground = true, Name = "KP files" }.Start();
            var t = new Thread(SensorLoop) { IsBackground = true, Name = "KP sensor" };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        public void Stop() { stop = true; try { if (watcher != null) watcher.Dispose(); } catch { } }

        public void Restart() { try { if (watcher != null) watcher.Dispose(); } catch { } StartWatcher(); }

        public bool Watching { get { return watcher != null && watcher.EnableRaisingEvents; } }

        string WatchRoot()
        {
            var kp = Store.Lib as KpLibrary;
            return kp != null ? kp.PatientsDir : S.KpFolder;
        }

        void StartWatcher()
        {
            watcher = null;
            string dir = WatchRoot();
            try
            {
                if (!Directory.Exists(dir)) { Say("KP Dental's folder was not found: " + dir + ". Set it in Settings."); return; }
                var w = new FileSystemWatcher(dir) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size, InternalBufferSize = 65536 };
                w.Created += (s, e) => Seen(e.FullPath);
                w.Renamed += (s, e) => Seen(e.FullPath);
                w.Error += (s, e) => { Log.Write("Folder watch error, restarting", e.GetException()); Thread.Sleep(2000); Restart(); };
                w.EnableRaisingEvents = true;
                watcher = w;
                Log.Write("Watching " + dir);
            }
            catch (Exception ex) { Log.Write("Cannot watch " + dir, ex); Say("Can't watch KP Dental's folder: " + ex.Message); }
        }

        void Seen(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (!ImageLoader.Supported(path) && ext != ".raw") return;
            if (path.IndexOf("thumb", StringComparison.OrdinalIgnoreCase) >= 0) return;
            string lower = path.ToLowerInvariant();
            if (lower.EndsWith("-zoom.png") || lower.EndsWith("-small.png")) return;
            if (KpLibrary.IsMine(path)) return;
            if (!string.IsNullOrEmpty(Store.DataDir) && path.StartsWith(Store.DataDir, StringComparison.OrdinalIgnoreCase)) return;
            lock (gate) { if (!pending.Contains(path)) pending.Add(path); lastEvent = DateTime.Now; }
        }

        /// <summary>One X-ray can be saved as several files: wait until KP Dental has finished, then take the best one.</summary>
        void FileLoop()
        {
            while (!stop)
            {
                Thread.Sleep(200);
                // the clinic server was off or restarted: look for its folder again every 30 seconds, so KP Dental's new X-rays keep arriving
                if (!Watching && (DateTime.Now - lastWatchTry).TotalSeconds >= 30)
                {
                    lastWatchTry = DateTime.Now;
                    try { if (Directory.Exists(WatchRoot())) StartWatcher(); } catch (Exception ex) { Log.Write("Folder watch retry", ex); }
                }
                List<string> batch = null;
                lock (gate)
                {
                    if (pending.Count > 0 && (DateTime.Now - lastEvent).TotalSeconds >= 1.0) { batch = pending.ToList(); pending.Clear(); }
                }
                if (batch == null) continue;
                try { Pick(batch); } catch (Exception ex) { Log.Write("Could not take the new X-ray", ex); }
            }
        }

        static int Rank(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".tif": case ".tiff": case ".png": return 0;    // usually full quality
                case ".dcm": return 1;
                case ".bmp": return 2;
                default: return 3;                                   // jpg
            }
        }

        void Pick(List<string> batch)
        {
            var files = new List<FileInfo>();
            foreach (var p in batch)
            {
                var fi = new FileInfo(p);
                if (!WaitReady(fi)) continue;
                if (!(Store.Lib is KpLibrary) && (DateTime.Now - fi.LastWriteTime).TotalMinutes > 2) continue;    // an old X-ray copied or opened, not a new one
                if (Store.HasSource(p)) continue;
                files.Add(fi);
            }
            var all = files.Where(f => ImageLoader.Supported(f.FullName)).ToList();
            if (all.Count == 0)
            {
                if (files.Count > 0 && !warnedUnsupported)
                {
                    warnedUnsupported = true;
                    Say("KP Dental saved an X-ray as " + Path.GetExtension(files[0].FullName) + ", which this app can't open yet. Send me that file so support can be added.");
                    Log.Write("Unsupported X-ray file: " + files[0].FullName);
                }
                return;
            }
            // Two X-rays taken quickly land in one batch: each keeps its own name, while the copies of one X-ray
            // (tif + jpg + bmp…) share it. Before, only one file of the whole batch was taken and the other X-ray was lost.
            foreach (var g in all.GroupBy(f => (f.DirectoryName + "\\" + Path.GetFileNameWithoutExtension(f.Name)).ToLowerInvariant()).OrderBy(g => g.Min(f => f.LastWriteTime)))
            {
                var ok = g.OrderBy(f => Rank(f.FullName)).ThenByDescending(f => f.Length).ToList();
                try { Take(ok); } catch (Exception ex) { Log.Write("Could not take the new X-ray " + ok[0].FullName, ex); }
            }
        }

        void Take(List<FileInfo> ok)
        {
            var best = ok[0];
            Log.Write("New X-ray: " + best.FullName + (ok.Count > 1 ? " (" + ok.Count + " files saved together)" : ""));
            // no "X-ray received" here yet: the X-ray may be another clinic's (KP's folder is shared). MainForm calls
            // MarkCaptured() once it knows this PC took it.
            var kp = Store.Lib as KpLibrary;
            if (kp != null && best.FullName.StartsWith(kp.PatientsDir, StringComparison.OrdinalIgnoreCase))
            {
                // KP writes the file first and its database record a moment later
                XImage x = null;
                for (int i = 0; i < 75 && x == null; i++)
                {
                    try { x = kp.FindByFile(best.FullName); } catch (Exception ex) { Log.Write("KP record lookup failed", ex); }
                    if (x == null) Thread.Sleep(200);
                }
                if (x == null)
                {
                    string pid = Path.GetFileName(Path.GetDirectoryName(best.FullName));
                    x = kp.GetImage("kpf:" + pid + "/" + best.Name);
                    Log.Write("KP has no record for " + best.Name + " yet; showing the file");
                }
                var hk = NewKpXray; if (hk != null && x != null) hk(x);
                return;
            }
            var h = NewXray; if (h != null) h(best.FullName);
        }

        static bool WaitReady(FileInfo fi)
        {
            long last = -1;
            for (int i = 0; i < 40; i++)
            {
                try
                {
                    fi.Refresh();
                    if (!fi.Exists) return false;
                    if (fi.Length > 0 && fi.Length == last)
                        using (fi.Open(FileMode.Open, FileAccess.Read, FileShare.Read)) return true;
                    last = fi.Length;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { return false; }
                Thread.Sleep(250);
            }
            return false;
        }

        // ------------------------------------------------------------------ sensor state
        Process[] Kp() { try { return Process.GetProcessesByName(S.KpProcess); } catch { return new Process[0]; } }

        void SensorLoop()
        {
            while (!stop)
            {
                Thread.Sleep(1500);
                try { ReadSensor(); } catch (Exception ex) { btn = null; Log.Write("Sensor read failed", ex); }
            }
        }

        void ReadSensor()
        {
            // With direct capture this app's sensor service reports the state, but KP Dental's button is still read here:
            // it tells whether KP Dental on THIS PC is on its Acquisition page, so an X-ray from another clinic's KP Dental
            // (saved into the same shared KP folder) is not taken for one of ours.
            bool direct = S.DirectSensor && SensorHost.Available(S);
            if (!direct && (DateTime.Now - capturedAt).TotalSeconds < 4) return;           // keep showing red briefly
            var procs = Kp();
            if (procs.Length == 0)
            {
                btn = null;
                if (direct) return;
                SetState(SensorState.KpClosed);
                StartKp();
                return;
            }
            if (btn == null && (DateTime.Now - lastScan).TotalSeconds >= 15)
            {
                lastScan = DateTime.Now;
                foreach (var p in procs)
                {
                    var win = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, p.Id));
                    if (win == null) continue;
                    btn = win.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, S.SensorButtonId));
                    if (btn != null) break;
                }
            }
            if (btn == null) { if (!direct) SetState(SensorState.Unknown); return; }
            string name;
            try { name = btn.Current.Name ?? ""; if (btn.Current.IsOffscreen) { if (!direct) SetState(SensorState.Unknown); return; } }
            catch { btn = null; if (!direct) SetState(SensorState.Unknown); return; }
            bool closed = string.Equals(name, S.SensorClosedName, StringComparison.OrdinalIgnoreCase), open = string.Equals(name, S.SensorOpenName, StringComparison.OrdinalIgnoreCase);
            if (closed || open) acquisitionSeen = DateTime.Now;
            if (direct) return;
            if (closed) SetState(SensorState.Ready);
            else if (open) SetState(SensorState.Preparing);
            else SetState(SensorState.Unknown);
        }

        /// <summary>Shows "X-ray received" for a moment: only for an X-ray this PC took.</summary>
        public void MarkCaptured() { capturedAt = DateTime.Now; SetState(SensorState.Captured); }

        DateTime acquisitionSeen = DateTime.MinValue;
        /// <summary>KP Dental on this PC showed its Acquisition page (the sensor's Open/Close button) within this time.</summary>
        public bool AcquisitionSeenWithin(TimeSpan t) { return (DateTime.Now - acquisitionSeen) <= t; }
        /// <summary>KP Dental's own program is running on this PC (not just its server).</summary>
        public bool KpOpenHere { get { return Kp().Length > 0 || SensorSwitch.KpRunning(); } }

        void StartKp()
        {
            if (S.DirectSensor || !S.StartKpIfClosed || (DateTime.Now - lastStart).TotalSeconds < 60) return;    // this app drives the sensor itself: never open KP Dental for it
            // KP Sensor Helper starts KP Dental itself; don't race it
            try { if (Process.GetProcessesByName("KPSensorHelper").Length > 0) return; } catch { }
            lastStart = DateTime.Now;
            try
            {
                if (File.Exists(S.KpServerExe) && Process.GetProcessesByName(S.KpServerProcess).Length == 0)
                    Process.Start(new ProcessStartInfo(S.KpServerExe) { WorkingDirectory = Path.GetDirectoryName(S.KpServerExe) });
                if (File.Exists(S.KpExe))
                {
                    Thread.Sleep(3000);
                    Process.Start(new ProcessStartInfo(S.KpExe) { WorkingDirectory = Path.GetDirectoryName(S.KpExe) });
                    Log.Write("Started KP Dental");
                }
            }
            catch (Exception ex) { Log.Write("Could not start KP Dental", ex); }
        }

        void SetState(SensorState s)
        {
            if (s == State) return;
            State = s;
            var h = StateChanged; if (h != null) h(s);
        }

        void Say(string msg) { var h = Problem; if (h != null) h(msg); }
    }
}
