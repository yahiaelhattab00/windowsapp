using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace ElhattabXRay
{
    /// <summary>
    /// A copy of KP Dental's sensor driver (FpdSys.dll and its files, plus the sensor's settings and calibration) kept next to this
    /// app's own data, so the sensor still works if KP Dental is removed, moved or damaged. SensorHost uses it automatically when
    /// KP's own folder has no driver.
    /// </summary>
    public static class DriverBackup
    {
        const long MaxFile = 40L << 20, MaxTotal = 400L << 20;
        static readonly object busy = new object();

        public static string Primary { get { return Path.Combine(Settings.Dir, "sensor-driver"); } }
        public static string Mirror(Settings s) { return Path.Combine(s.DataDir ?? Settings.Dir, "Sensor driver backup"); }

        public static bool Has(string dir) { try { return File.Exists(Path.Combine(dir, "FpdSys.dll")); } catch { return false; } }

        public static System.Collections.Generic.IEnumerable<string> Folders(Settings s)
        {
            yield return Primary;
            string m = null; try { m = Mirror(s); } catch { }
            if (m != null) yield return m;
        }

        /// <summary>Copies the driver from KP's folder when the backup is missing or older than KP's driver.</summary>
        public static void BackupAsync(Settings s, bool force, Action<string> done)
        {
            string src = s.KpClientDir;
            var th = new Thread(() =>
            {
                Thread.CurrentThread.Priority = ThreadPriority.Lowest;
                string msg = "";
                try { msg = Backup(s, src, force); } catch (Exception ex) { Log.Write("Driver backup failed", ex); msg = "Backup failed: " + ex.Message; }
                if (done != null) done(msg);
            }) { IsBackground = true, Name = "Driver backup" };
            th.Start();
        }

        static string Backup(Settings s, string src, bool force)
        {
            if (!Has(src)) return "KP's sensor driver isn't there to back up.";
            if (IsBackup(s, src)) return "The sensor is already running from the backup.";
            lock (busy)
            {
                long need = 0;
                foreach (var f in Files(src)) need += f.Length;
                if (need > MaxTotal) return "KP's folder is too large to back up (" + (need >> 20) + " MB).";
                string last = null;
                foreach (var dst in Folders(s))
                {
                    try
                    {
                        string stamp = Path.Combine(dst, "backup.txt");
                        var drv = new FileInfo(Path.Combine(src, "FpdSys.dll"));
                        string want = drv.Length + "|" + drv.LastWriteTimeUtc.Ticks;
                        if (!force && File.Exists(stamp) && Has(dst) && File.ReadAllText(stamp).StartsWith(want)) { last = dst; continue; }
                        Directory.CreateDirectory(dst);
                        foreach (var f in Files(src))
                        {
                            string rel = f.FullName.Substring(src.TrimEnd('\\').Length).TrimStart('\\');
                            string to = Path.Combine(dst, rel);
                            try
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(to));
                                if (File.Exists(to) && new FileInfo(to).Length == f.Length && new FileInfo(to).LastWriteTimeUtc == f.LastWriteTimeUtc) continue;
                                File.Copy(f.FullName, to, true);
                                Thread.Sleep(30);                    // keep the disk free for the app
                            }
                            catch (Exception ex) { Log.Write("Driver backup: could not copy " + rel, ex); }
                        }
                        File.WriteAllText(stamp, want + "|" + DateTime.Now.ToString("o") + "|from " + src);
                        last = dst;
                        Log.Write("Sensor driver backed up to " + dst);
                    }
                    catch (Exception ex) { Log.Write("Driver backup to " + dst + " failed", ex); }
                }
                return last == null ? "Could not write the backup." : "Sensor driver backed up to " + last;
            }
        }

        static bool IsBackup(Settings s, string dir)
        {
            try { return Folders(s).Any(f => string.Equals(f.TrimEnd('\\'), (dir ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)); } catch { return false; }
        }

        /// <summary>The driver files: top-level files of KP's client folder (not programs) plus sensorConfig without logs.</summary>
        static System.Collections.Generic.IEnumerable<FileInfo> Files(string src)
        {
            var root = new DirectoryInfo(src);
            foreach (var f in root.GetFiles())
            {
                string e = f.Extension.ToLowerInvariant();
                if (e == ".exe" || e == ".log" || e == ".tmp" || f.Length > MaxFile) continue;
                yield return f;
            }
            string cfg = Path.Combine(src, "sensorConfig");
            if (!Directory.Exists(cfg)) yield break;
            foreach (var f in new DirectoryInfo(cfg).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                string e = f.Extension.ToLowerInvariant();
                if (e == ".log" || e == ".tmp" || e == ".bak" || f.Length > MaxFile) continue;
                yield return f;
            }
        }

        /// <summary>The first backup folder that holds a working driver, or null.</summary>
        public static string Find(Settings s) { return Folders(s).FirstOrDefault(Has); }
    }
}
