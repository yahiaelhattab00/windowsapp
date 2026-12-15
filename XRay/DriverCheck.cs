using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;

namespace ElhattabXRay
{
    /// <summary>
    /// Looks at the sensor's driver the way Windows sees it: KP's FpdSys.dll (version, date), the sensor on USB
    /// (Device Manager status and the Windows driver it uses), the sensor service, and the backups of the driver.
    /// Only reads; never changes a driver.
    /// </summary>
    public static class DriverCheck
    {
        public class Device
        {
            public string Name, Id, Status, Problem, Version, Provider, Inf;
            public DateTime Date;
            public bool Ok;
        }

        public class Report
        {
            public bool KpDriver, ServiceRunning, Plugged, DeviceOk;
            public string KpLine = "", ServiceLine = "", BackupLine = "";
            public List<Device> Devices = new List<Device>();
            public string Short = "";
            public string Text = "";
        }

        static readonly string[] Words = { "iray", "fpd", "detector", "k-sensor", "ksensor", "x-ray", "xray", "woodpecker", "intraoral", "dental", "cypress", "fx3" };

        public static Report Run(Settings s)
        {
            var r = new Report();
            var sb = new StringBuilder();

            // KP's driver file
            string dir = s.KpClientDir ?? "";
            string dll = Path.Combine(dir, "FpdSys.dll");
            string bak = DriverBackup.Find(s);
            try
            {
                if (File.Exists(dll))
                {
                    var v = FileVersionInfo.GetVersionInfo(dll);
                    r.KpDriver = true;
                    r.KpLine = "KP's sensor driver: FpdSys.dll " + (v.FileVersion ?? "").Trim() + ", " + File.GetLastWriteTime(dll).ToString("d MMM yyyy") + ", in " + dir;
                }
                else r.KpLine = "KP's sensor driver: missing in " + dir + (bak != null ? " (the sensor uses the backup in " + bak + ")" : " and no backup to use");
            }
            catch (Exception ex) { r.KpLine = "KP's sensor driver: couldn't be read (" + ex.Message + ")"; }
            sb.AppendLine(r.KpLine);

            // the sensor service
            try
            {
                r.ServiceRunning = Process.GetProcessesByName("ElhattabSensor").Length > 0;
                r.ServiceLine = s.DirectSensor ? "Sensor service: " + (r.ServiceRunning ? "running" : "not running") : "Sensor service: off (KP Dental drives the sensor)";
                string state = Path.Combine(SensorHost.CaptureDir, "state.txt");
                if (s.DirectSensor && File.Exists(state))
                {
                    var parts = File.ReadAllText(state).Split('|');
                    if (parts.Length >= 2) r.ServiceLine += ", says \"" + parts[1] + "\"";
                }
            }
            catch (Exception ex) { r.ServiceLine = "Sensor service: couldn't be checked (" + ex.Message + ")"; }
            sb.AppendLine(r.ServiceLine);

            // the sensor on USB, as Device Manager shows it
            try { r.Devices = Devices(dir); }
            catch (Exception ex) { Log.Write("Driver check: Windows devices", ex); sb.AppendLine("Sensor on USB: Windows' device list couldn't be read (" + ex.Message + ")"); }
            r.Plugged = r.Devices.Count > 0;
            r.DeviceOk = r.Devices.Any(d => d.Ok);
            if (r.Devices.Count == 0) sb.AppendLine("Sensor on USB: not found. Is the sensor plugged in? (If it is, Windows may list it under another name.)");
            foreach (var d in r.Devices)
            {
                sb.Append("Sensor on USB: ").Append(d.Name).Append(" – ").Append(d.Ok ? "working" : d.Problem).AppendLine();
                if (!string.IsNullOrEmpty(d.Version) || !string.IsNullOrEmpty(d.Inf))
                    sb.Append("   Windows driver ").Append(d.Version ?? "").Append(d.Date > DateTime.MinValue ? ", " + d.Date.ToString("d MMM yyyy") : "")
                      .Append(string.IsNullOrEmpty(d.Provider) ? "" : ", " + d.Provider).Append(string.IsNullOrEmpty(d.Inf) ? "" : " (" + d.Inf + ")").AppendLine();
            }

            // the backups
            r.BackupLine = DriverBackup.Describe(s);
            sb.AppendLine(r.BackupLine);

            r.Text = sb.ToString().TrimEnd();
            var shortParts = new List<string>();
            shortParts.Add(r.KpDriver ? "Driver OK" : bak != null ? "KP's driver missing, backup in use" : "Driver missing");
            shortParts.Add(!r.Plugged ? "sensor not found on USB" : r.DeviceOk ? "sensor connected" : "sensor has a problem: " + r.Devices[0].Problem);
            if (s.DirectSensor) shortParts.Add(r.ServiceRunning ? "service running" : "service not running");
            r.Short = string.Join(" · ", shortParts);
            Log.Write("Driver check:\r\n" + r.Text);
            return r;
        }

        /// <summary>The USB devices that look like the sensor: the hardware ids in KP's driver files first, then by name.</summary>
        public static List<Device> Devices(string kpDir)
        {
            var ids = HardwareIds(kpDir);
            var list = new List<Device>();
            var drivers = new Dictionary<string, ManagementBaseObject>(StringComparer.OrdinalIgnoreCase);
            using (var q = new ManagementObjectSearcher("SELECT DeviceID, DriverVersion, DriverDate, InfName, DriverProviderName FROM Win32_PnPSignedDriver WHERE DeviceID LIKE 'USB%'"))
                foreach (var o in q.Get()) { string id = o["DeviceID"] as string; if (id != null) drivers[id] = o; }
            using (var q = new ManagementObjectSearcher("SELECT Name, DeviceID, Manufacturer, Status, ConfigManagerErrorCode, HardwareID FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB%'"))
                foreach (var o in q.Get())
                {
                    string id = (o["DeviceID"] as string) ?? "";
                    string name = (o["Name"] as string) ?? "";
                    string maker = (o["Manufacturer"] as string) ?? "";
                    var hw = (o["HardwareID"] as string[]) ?? new string[0];
                    bool byId = ids.Count > 0 && hw.Any(h => ids.Any(i => h.StartsWith(i, StringComparison.OrdinalIgnoreCase)));
                    string text = (name + " " + maker).ToLowerInvariant();
                    bool byName = Words.Any(w => text.Contains(w)) && !text.Contains("hub") && !text.Contains("composite");
                    if (!byId && !byName) continue;
                    int code = 0; try { code = Convert.ToInt32(o["ConfigManagerErrorCode"]); } catch { }
                    var d = new Device { Name = name, Id = id, Status = (o["Status"] as string) ?? "", Ok = code == 0, Problem = Problem(code) };
                    ManagementBaseObject drv;
                    if (drivers.TryGetValue(id, out drv))
                    {
                        d.Version = drv["DriverVersion"] as string;
                        d.Provider = drv["DriverProviderName"] as string;
                        d.Inf = drv["InfName"] as string;
                        try { var ds = drv["DriverDate"] as string; if (!string.IsNullOrEmpty(ds)) d.Date = ManagementDateTimeConverter.ToDateTime(ds); } catch { }
                    }
                    list.Add(d);
                }
            return list.OrderBy(d => d.Ok ? 1 : 0).ThenBy(d => d.Name).ToList();
        }

        /// <summary>USB\VID_xxxx&PID_xxxx ids named in the .inf files kept in KP's folder (its driver installer).</summary>
        static List<string> HardwareIds(string kpDir)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!Directory.Exists(kpDir)) return ids.ToList();
                foreach (var inf in Directory.EnumerateFiles(kpDir, "*.inf", SearchOption.AllDirectories).Take(30))
                    foreach (Match m in Regex.Matches(File.ReadAllText(inf), @"USB\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}", RegexOptions.IgnoreCase))
                        ids.Add(m.Value);
            }
            catch (Exception ex) { Log.Write("Driver check: KP's .inf files", ex); }
            return ids.ToList();
        }

        static string Problem(int code)
        {
            switch (code)
            {
                case 0: return "working";
                case 1: case 18: return "its driver needs to be installed again";
                case 3: return "its driver may be damaged";
                case 10: return "it can't start (unplug it and plug it in again)";
                case 22: return "it is turned off in Device Manager";
                case 28: return "its driver is not installed";
                case 31: case 39: return "Windows can't load its driver";
                case 43: return "Windows stopped it after a problem (unplug it and plug it in again)";
                case 45: return "not plugged in now";
                case 52: return "Windows can't check its driver's signature";
                default: return "Windows reports problem code " + code;
            }
        }

        /// <summary>The Windows driver package folder in the DriverStore that a published oemNN.inf came from.</summary>
        public static string StoreFolder(string publishedInf)
        {
            if (string.IsNullOrEmpty(publishedInf)) return null;
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string pub = Path.Combine(win, "INF", publishedInf);
            if (!File.Exists(pub)) return null;
            byte[] want = File.ReadAllBytes(pub);
            string repo = Path.Combine(win, "System32", "DriverStore", "FileRepository");
            if (!Directory.Exists(repo)) return null;
            foreach (var d in Directory.EnumerateDirectories(repo))
                try
                {
                    foreach (var inf in Directory.GetFiles(d, "*.inf"))
                    {
                        var fi = new FileInfo(inf);
                        if (fi.Length != want.Length) continue;
                        if (File.ReadAllBytes(inf).SequenceEqual(want)) return d;
                    }
                }
                catch { }
            return null;
        }
    }
}
