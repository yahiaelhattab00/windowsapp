using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;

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
                        if (!force && File.Exists(stamp) && Has(dst) && File.ReadAllText(stamp).StartsWith(want))
                        {
                            if (!Directory.Exists(Path.Combine(dst, WinFolder))) try { WindowsPackage(dst); } catch (Exception ex) { Log.Write("Driver backup: Windows driver package", ex); }
                            last = dst; continue;
                        }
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
                        try { WindowsPackage(dst); } catch (Exception ex) { Log.Write("Driver backup: Windows driver package", ex); }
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
            // folders in KP's client folder that hold a driver installer (.inf), e.g. a USB driver folder
            foreach (var d in root.GetDirectories())
            {
                if (d.Name.Equals("sensorConfig", StringComparison.OrdinalIgnoreCase)) continue;
                bool inf = false; try { inf = d.EnumerateFiles("*.inf", SearchOption.AllDirectories).Any(); } catch { }
                if (!inf) continue;
                foreach (var f in d.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    string e = f.Extension.ToLowerInvariant();
                    if (e == ".log" || e == ".tmp" || f.Length > MaxFile) continue;
                    yield return f;
                }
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

        public const string WinFolder = "windows-driver";

        /// <summary>Copies the Windows driver package(s) the sensor uses (from Windows' DriverStore) into dst\windows-driver,
        /// so the USB driver can be installed again with pnputil on a repaired or new PC.</summary>
        static void WindowsPackage(string dst)
        {
            var devs = DriverCheck.Devices(Settings.Current != null ? Settings.Current.KpClientDir : "");
            foreach (var inf in devs.Select(d => d.Inf).Where(i => !string.IsNullOrEmpty(i)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string from = DriverCheck.StoreFolder(inf);
                if (from == null) { Log.Write("Driver backup: no DriverStore folder for " + inf); continue; }
                string to = Path.Combine(dst, WinFolder, Path.GetFileName(from));
                long size = 0;
                foreach (var f in new DirectoryInfo(from).EnumerateFiles("*", SearchOption.AllDirectories)) size += f.Length;
                if (size > MaxTotal) { Log.Write("Driver backup: " + from + " is too large (" + (size >> 20) + " MB)"); continue; }
                foreach (var f in new DirectoryInfo(from).EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    string target = Path.Combine(to, f.FullName.Substring(from.Length).TrimStart('\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    if (File.Exists(target) && new FileInfo(target).Length == f.Length) continue;
                    File.Copy(f.FullName, target, true);
                }
                File.WriteAllText(Path.Combine(dst, WinFolder, "drivers.txt"), string.Join("\r\n", devs.Select(d => d.Name + " | " + d.Version + " | " + d.Provider + " | " + d.Inf + " | " + d.Id)));
                Log.Write("Driver backup: Windows driver package " + inf + " copied from " + from);
            }
        }

        /// <summary>When the newest backup in a folder was made, from its backup.txt.</summary>
        public static DateTime MadeAt(string dir)
        {
            try
            {
                var p = File.ReadAllText(Path.Combine(dir, "backup.txt")).Split('|');
                DateTime t; if (p.Length >= 3 && DateTime.TryParse(p[2], null, System.Globalization.DateTimeStyles.RoundtripKind, out t)) return t;
                return File.GetLastWriteTime(Path.Combine(dir, "backup.txt"));
            }
            catch { return DateTime.MinValue; }
        }

        /// <summary>Every reachable driver backup: this PC's two, and the one inside each backup place (USB, network, Google Drive).</summary>
        public static List<string> All(Settings s)
        {
            var list = Folders(s).Where(Has).ToList();
            foreach (int i in UsbBackup.Places(s))
                try
                {
                    string d = Path.Combine(UsbBackup.Root(UsbBackup.DirOf(s, i)), "sensor driver");
                    if (Has(d)) list.Add(d);
                }
                catch { }
            return list.OrderByDescending(MadeAt).ToList();
        }

        public static string Describe(Settings s)
        {
            var all = All(s);
            if (all.Count == 0) return "Driver backup: none yet";
            var t = MadeAt(all[0]);
            bool win = all.Any(d => Directory.Exists(Path.Combine(d, WinFolder)));
            return "Driver backup: " + all.Count + (all.Count == 1 ? " copy" : " copies") + ", newest " + (t > DateTime.MinValue ? t.ToString("d MMM yyyy") : "?") + " in " + all[0]
                 + (win ? " (with the Windows USB driver)" : " (KP's files only; the Windows USB driver wasn't found to copy)");
        }

        /// <summary>Copies this PC's driver backup into a backup place when it changed. Returns the folder, or null when nothing to copy.</summary>
        public static string CopyTo(string to)
        {
            string from = Primary;
            if (!Has(from)) return null;
            if (Has(to) && File.Exists(Path.Combine(to, "backup.txt")) && File.ReadAllText(Path.Combine(to, "backup.txt")) == File.ReadAllText(Path.Combine(from, "backup.txt"))
                && Directory.Exists(Path.Combine(to, WinFolder)) == Directory.Exists(Path.Combine(from, WinFolder))) return to;
            foreach (var f in new DirectoryInfo(from).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(to, f.FullName.Substring(from.Length).TrimStart('\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (File.Exists(target) && new FileInfo(target).Length == f.Length && new FileInfo(target).LastWriteTimeUtc == f.LastWriteTimeUtc) continue;
                File.Copy(f.FullName, target, true);
            }
            return to;
        }

        /// <summary>
        /// Puts the driver back from a backup: KP's files that are missing in KP's folder are copied back (files that are there are left alone),
        /// and the Windows USB driver from the backup is installed with pnputil. Runs as administrator (Windows asks first).
        /// </summary>
        public static string Restore(Settings s, string from)
        {
            if (!Has(from)) return "That backup has no driver in it.";
            string kp = s.KpClientDir ?? "";
            string cmd = Path.Combine(Path.GetTempPath(), "elhattab-restore-sensor-driver.cmd");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 65001 >nul");
            sb.AppendLine("echo Elhattab X-Ray: putting the sensor driver back");
            sb.AppendLine("echo From: " + from);
            sb.AppendLine("echo.");
            if (kp != "")
            {
                sb.AppendLine("echo Copying KP's driver files that are missing into " + kp + " ...");
                sb.AppendLine("robocopy \"" + from.TrimEnd('\\') + "\" \"" + kp.TrimEnd('\\') + "\" /E /XC /XN /XO /XF backup.txt /XD \"" + Path.Combine(from, WinFolder) + "\" /NJH /NJS /NDL");
            }
            string win = Path.Combine(from, WinFolder);
            if (Directory.Exists(win))
            {
                sb.AppendLine("echo.");
                sb.AppendLine("echo Installing the Windows USB driver ...");
                sb.AppendLine("for /r \"" + win + "\" %%f in (*.inf) do pnputil /add-driver \"%%f\" /install");
            }
            else sb.AppendLine("echo This backup has no Windows USB driver; only KP's files were put back.");
            sb.AppendLine("echo.");
            sb.AppendLine("echo Done. Unplug the sensor, plug it in again, then press Reconnect in Elhattab X-Ray (Settings, Sensor).");
            sb.AppendLine("pause");
            File.WriteAllText(cmd, sb.ToString(), new System.Text.UTF8Encoding(false));
            Log.Write("Sensor driver restore started from " + from);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(cmd) { Verb = "runas", UseShellExecute = true });
            return null;
        }

        /// <summary>The first backup folder that holds a working driver, or null.</summary>
        public static string Find(Settings s) { return Folders(s).FirstOrDefault(Has); }
    }
}
