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
    /// State is written to &lt;capture folder&gt;\state.txt: state|message|time|file   (state: connecting, ready, busy, saving, captured, noimage, savefailed, nosensor, inuse, error)
    /// Every exposure is first written as raw pixels (&lt;name&gt;.raw16) straight from the driver's callback, then turned into the PNG
    /// on a writer thread; if the PNG can't be written the .raw16 stays and Elhattab X-Ray turns it into an X-ray itself, so no shot is lost.
    /// While &lt;capture folder&gt;\kp-turn.flag exists (Elhattab X-Ray's "Give the sensor back to KP Dental"), the service lets go of
    /// the sensor and waits, exactly as it does while KP Dental is open.
    /// ElhattabSensor.exe --selftest &lt;folder&gt; runs the save path on a made-up image (no sensor needed).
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
            if (args.Length >= 2 && args[0] == "--selftest") return SelfTest(args[1]);
            if (args.Length >= 1 && args[0] == "--kphd") return KpHd.Run(args);      // KP Dental's own HD look for one X-ray, then exit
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
                finally
                {
                    for (int i = 0; i < 50; i++) { lock (queue) if (queue.Count == 0) break; Thread.Sleep(100); }    // pictures still being written
                    try { if (detId >= 0) { Fpd.Invoke(detId, Cmd.Disconnect, IntPtr.Zero, 0); Thread.Sleep(500); Fpd.Destroy(detId); } } catch { }
                }
            }
            return 0;
        }

        static void Run()
        {
            if (!File.Exists(Path.Combine(kpDir, "FpdSys.dll"))) { State("error", "KP Dental's sensor driver (FpdSys.dll) was not found in " + kpDir); WaitParent(); return; }
            // above the other programs, so the driver gets the picture off the sensor at once even on a slow, busy PC
            try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
            Native.SetDllDirectory(kpDir);
            Directory.SetCurrentDirectory(kpDir);
            Log("Sensor service started (driver folder " + kpDir + ")");
            callbackKeepAlive = OnEvent;

            // Stays running all day, as the early versions did: after a failed connect or a dropped sensor it tries again in a few
            // seconds inside this same process, instead of exiting and waiting for Elhattab X-Ray to start a fresh copy (that wait
            // grew to 45 s and every fresh copy loaded the driver from scratch, so X-rays in the gap were slow or missed).
            // KP Dental and this service can't share the sensor: while KP Dental is open it gets the sensor and this service
            // doesn't touch it (trying to connect while KP holds it knocked the sensor off for both).
            int fails = 0;
            bool wasConnected = false;
            while (!wantStop && ParentAlive())
            {
                if (Yield())
                {
                    if (connected) Log(KpTurn() ? "Asked to give the sensor back to KP Dental: letting go of it" : "KP Dental opened: handing the sensor to it");
                    Release();
                    WaitWhileKp();
                    wasConnected = false; fails = 0;
                    continue;                     // KP Dental closed: take the sensor again at once
                }
                if (connected) { wasConnected = true; fails = 0; CheckBusy(); Sleep(1000); continue; }
                if (wasConnected)
                {
                    // the sensor dropped (unplugged, cable, USB power saving): let go of the old connection, then reconnect
                    wasConnected = false;
                    Log("Sensor lost: reconnecting");
                    if (!DestroyQuietly()) { Log("The driver didn't let go of the lost sensor: starting a fresh service"); return; }
                    Sleep(1500);
                }
                bool any = false;
                foreach (var dir in WorkDirs())
                {
                    any = true;
                    if (Yield() || wantStop || !ParentAlive()) break;
                    if (TryConnect(dir)) break;
                }
                if (connected) { Log("Sensor connected" + (fails > 0 ? " after " + fails + " failed tries" : "")); continue; }
                if (Yield()) continue;
                fails++;
                State("nosensor", any ? "Sensor not found: check the cable. Trying again by itself" : "No sensor settings found in KP Dental's folder");
                // a failed connect can now and then leave the driver stuck inside this process: after a few tries in a row, a
                // fresh copy of the service (started again by Elhattab X-Ray within seconds) loads the driver anew
                if (fails >= 6) { Log("6 connect tries failed: starting a fresh service"); return; }
                Sleep(fails <= 2 ? 2000 : 4000);
            }
        }

        /// <summary>Destroys the detector of a lost sensor; false when the driver hangs (then the process exits and a fresh one starts).</summary>
        static bool DestroyQuietly()
        {
            int id = detId; detId = -1;
            if (id < 0) return true;
            var t = new Thread(() => { try { Fpd.Destroy(id); } catch { } }) { IsBackground = true };
            t.Start();
            return t.Join(8000);
        }

        static void Release()
        {
            connected = false;
            try { if (detId >= 0) { Fpd.Invoke(detId, Cmd.Disconnect, IntPtr.Zero, 0); Thread.Sleep(800); } } catch { }
            DestroyQuietly();
        }

        static void WaitWhileKp()
        {
            State("inuse", KpHoldsSensor() ? "KP Dental is using the sensor" : "The sensor is with KP Dental");
            bool wasKp = KpHoldsSensor();
            while (!wantStop && ParentAlive() && Yield())
            {
                bool k = KpHoldsSensor();
                if (k != wasKp) { wasKp = k; State("inuse", k ? "KP Dental is using the sensor" : "The sensor is with KP Dental"); }
                Thread.Sleep(1500);
            }
            Thread.Sleep(3000);                   // let KP Dental let go of the sensor
        }

        /// <summary>Elhattab X-Ray asked to leave the sensor to KP Dental (Give the sensor back).</summary>
        static bool KpTurn() { try { return File.Exists(Path.Combine(outDir, "kp-turn.flag")); } catch { return false; } }
        static bool Yield() { return KpTurn() || KpHoldsSensor(); }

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
                if (connected && (evt == Evt.AutoTaskStarted || (level != 2 && m.IndexOf("expos", StringComparison.OrdinalIgnoreCase) >= 0 && m.IndexOf("start", StringComparison.OrdinalIgnoreCase) >= 0)))
                    Busy(evt == Evt.AutoTaskStarted ? "auto task started" : m);
                if (level == 2 && connected && (m.IndexOf("break", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("disconnect", StringComparison.OrdinalIgnoreCase) >= 0 || evt == Evt.CommFailure))
                {
                    Log("Sensor lost: the service reconnects");
                    connected = false;             // Run() lets go of the old connection and connects again in a few seconds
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
            Received(px, w, h);
            return true;
        }

        /// <summary>The driver's thread only copies the pixels and writes them raw (a few milliseconds), so it is free for the next
        /// exposure at once; the PNG is made on the writer thread.</summary>
        static void Received(short[] px, int w, int h)
        {
            var now = DateTime.Now;
            lock (L)
            {
                if (now <= lastImage) now = lastImage.AddMilliseconds(1);    // two shots in the same millisecond keep both
                lastImage = now;
            }
            busySince = DateTime.MinValue;
            string name = now.ToString("yyyyMMdd-HHmmss-fff");
            string raw = Path.Combine(outDir, name + ".raw16");
            try { WriteRaw(raw, px, w, h); }
            catch (Exception ex) { Log("Raw copy failed (" + ex.Message + "); the PNG is still made"); raw = null; }
            State("saving", "Saving X-ray…", name + ".png");
            lock (queue) { queue.Enqueue(new Shot { Name = name, Px = px, W = w, H = h, Raw = raw }); Monitor.Pulse(queue); }
            EnsureWriter();
        }

        class Shot { public string Name, Raw; public short[] Px; public int W, H; }
        static readonly Queue<Shot> queue = new Queue<Shot>();
        static Thread writer;
        static void EnsureWriter()
        {
            lock (queue)
            {
                if (writer != null) return;
                writer = new Thread(WriterLoop) { IsBackground = true, Name = "X-ray writer" };
                writer.Start();
            }
        }

        static void WriterLoop()
        {
            while (true)
            {
                Shot s;
                lock (queue) { while (queue.Count == 0) Monitor.Wait(queue); s = queue.Peek(); }
                Save(s);
                lock (queue) queue.Dequeue();
            }
        }

        /// <summary>Writes the PNG (three tries); then the raw copy is no longer needed. If all tries fail the raw copy stays.</summary>
        static void Save(Shot s)
        {
            string final = Path.Combine(outDir, s.Name + ".png"), tmp = final + ".part";
            Exception last = null;
            for (int t = 0; t < 3; t++)
            {
                try
                {
                    WritePng(tmp, s.Px, s.W, s.H, invert);
                    if (File.Exists(final)) File.Delete(final);
                    File.Move(tmp, final);
                    if (s.Raw != null) try { File.Delete(s.Raw); } catch { }
                    Log("Saved " + final);
                    State("captured", "X-ray received", s.Name + ".png");
                    ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(2500); if (connected && (DateTime.Now - lastImage).TotalSeconds >= 2.4) State("ready", "Sensor ready"); });
                    return;
                }
                catch (Exception ex) { last = ex; Log("PNG save try " + (t + 1) + " failed: " + ex.Message); try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } Thread.Sleep(400); }
            }
            State("savefailed", s.Raw != null ? "X-ray kept as a raw file; Elhattab X-Ray adds it" : "The X-ray could not be saved: " + (last != null ? last.Message : "unknown"), s.Raw != null ? Path.GetFileName(s.Raw) : "");
        }

        public static void WritePng(string path, short[] px, int w, int h, bool inv)
        {
            var u = new ushort[px.Length];
            for (int i = 0; i < u.Length; i++) { ushort v = unchecked((ushort)px[i]); u[i] = inv ? (ushort)(65535 - v) : v; }
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray16, null, u, w * 2);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)) { enc.Save(fs); fs.Flush(true); }   // on the disk before the raw copy goes
        }

        /// <summary>Raw pixels as the driver gave them: "EXR16" + width + height + invert flag, then width*height 16-bit values.</summary>
        static void WriteRaw(string path, short[] px, int w, int h)
        {
            string tmp = path + ".part";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("EXR16")); bw.Write(w); bw.Write(h); bw.Write(invert ? 1 : 0);
                var b = new byte[px.Length * 2]; Buffer.BlockCopy(px, 0, b, 0, b.Length); bw.Write(b);
                bw.Flush(); fs.Flush(true);     // a power cut right after a shot still leaves the whole picture
            }
            File.Move(tmp, path);
        }

        // after "receiving" with no picture for this long, say so instead of waiting forever
        static DateTime busySince = DateTime.MinValue;
        const int BusySeconds = 10;           // a picture normally comes about a second after the shot; one that comes later is still kept
        static void Busy(string why)
        {
            if ((DateTime.Now - lastImage).TotalSeconds < 3) return;      // the driver's own messages right after a picture
            if (busySince == DateTime.MinValue) busySince = DateTime.Now;
            State("busy", "Receiving X-ray…");
            Log("Receiving (" + why + ")");
        }
        static void CheckBusy()
        {
            if (busySince == DateTime.MinValue || (DateTime.Now - busySince).TotalSeconds < BusySeconds) return;
            busySince = DateTime.MinValue;
            Log("No picture came " + BusySeconds + " s after the sensor started receiving");
            State("noimage", "No picture came from the sensor");
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(4000); if (connected && busySince == DateTime.MinValue) State("ready", "Sensor ready"); });
        }

        /// <summary>The state file, read again when the service is writing it at that moment (the build check failed by chance).</summary>
        static string StateText()
        {
            for (int t = 0; ; t++) try { return File.ReadAllText(stateFile); } catch (IOException) { if (t >= 20) throw; Thread.Sleep(50); }
        }

        /// <summary>Saves a made-up image the way a real exposure is saved and checks the files and states.</summary>
        static int SelfTest(string dir)
        {
            try
            {
                outDir = dir; Directory.CreateDirectory(dir);
                foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
                stateFile = Path.Combine(dir, "state.txt"); logFile = Path.Combine(dir, "sensor-log.txt");
                int w = 300, h = 220; var px = new short[w * h];
                for (int i = 0; i < px.Length; i++) px[i] = unchecked((short)(50000 + (i % w) * 40));
                connected = true;
                // an exposure starts: "busy" at once, and "no picture" when none came in time (another clinic's X-ray)
                Busy("test"); bool taking = StateText().StartsWith("busy|");
                CheckBusy(); taking &= StateText().StartsWith("busy|");
                busySince = DateTime.Now.AddSeconds(-BusySeconds - 1); CheckBusy();
                taking &= StateText().StartsWith("noimage|") && busySince == DateTime.MinValue;
                Received(px, w, h); Received(px, w, h);           // two at once: both must be kept
                for (int i = 0; i < 100 && (Directory.GetFiles(dir, "*.png").Length < 2 || Directory.GetFiles(dir, "*.raw16").Length > 0); i++) Thread.Sleep(100);
                var pngs = Directory.GetFiles(dir, "*.png"); var raws = Directory.GetFiles(dir, "*.raw16");
                var st = StateText();
                var report = new StringBuilder();
                report.AppendLine("pngs " + pngs.Length + ", raws left " + raws.Length + ", state " + st);
                bool ok = pngs.Length == 2 && raws.Length == 0 && st.StartsWith("captured|") && taking;
                report.AppendLine("taking sign " + taking);
                if (ok)
                {
                    using (var fs = File.OpenRead(pngs[0]))
                    {
                        var fr = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                        ok = fr.Format == PixelFormats.Gray16 && fr.PixelWidth == w && fr.PixelHeight == h;
                        report.AppendLine("png " + fr.PixelWidth + "x" + fr.PixelHeight + " " + fr.Format);
                    }
                }
                // a raw copy written as the driver would leave it when the PNG fails
                short[] small = new short[w * h]; WriteRaw(Path.Combine(dir, "raw-test.raw16"), small, w, h);
                ok &= new FileInfo(Path.Combine(dir, "raw-test.raw16")).Length == 17 + w * h * 2;
                // "Give the sensor back to KP Dental": the flag makes the service step aside, and only while it is there
                File.WriteAllText(Path.Combine(dir, "kp-turn.flag"), "test");
                bool turnOn = KpTurn() && Yield();
                File.Delete(Path.Combine(dir, "kp-turn.flag"));
                bool turnOff = !KpTurn();
                report.AppendLine("kp turn: on " + turnOn + ", off " + turnOff);
                ok &= turnOn && turnOff;
                report.AppendLine(ok ? "PASS" : "FAIL");
                File.WriteAllText(Path.Combine(dir, "report.txt"), report.ToString());
                return ok ? 0 : 1;
            }
            catch (Exception ex) { try { File.WriteAllText(Path.Combine(dir, "report.txt"), "FAIL " + ex); } catch { } return 1; }
        }

        // ------------------------------------------------------------------ state + log
        static readonly object stateLock = new object();
        static void State(string state, string msg, string file = "")
        {
            lock (stateLock)
                for (int t = 0; t < 5; t++)
                {
                    try
                    {
                        string text = state + "|" + msg + "|" + DateTime.Now.ToString("o") + "|" + file;
                        File.WriteAllText(stateFile + ".tmp", text, Encoding.UTF8);
                        if (File.Exists(stateFile)) File.Replace(stateFile + ".tmp", stateFile, null);     // never a moment with no state file
                        else File.Move(stateFile + ".tmp", stateFile);
                        return;
                    }
                    catch { Thread.Sleep(30); }       // the app was reading it
                }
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
