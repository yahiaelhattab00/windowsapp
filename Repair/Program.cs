using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ElhattabRepair
{
    /// <summary>ElhattabRepair.exe: puts damaged program files of Elhattab X-Ray and Elhattab Portals back by itself, also when the app can't
    /// start any more (for example after a power cut during an update). It lives outside the program folders, runs at sign-in and every
    /// 2 minutes for a moment, and only ever touches the files named in the app's files.sha256: never X-rays, patients or settings.</summary>
    static class Program
    {
        class App { public string Id, Title, Exe, Zip, Tag; }
        static readonly App[] Apps =
        {
            new App { Id = "xray", Title = "Elhattab X-Ray", Exe = "ElhattabXRay.exe", Zip = "ElhattabXRay.zip", Tag = "xr-v" },
            new App { Id = "portals", Title = "Elhattab Portals", Exe = "ElhattabPortals.exe", Zip = "ElhattabPortals.zip", Tag = "v" },
        };
        const string Releases = "https://github.com/yahiaelhattab00/windowsapp/releases/download/";

        static readonly List<string> notes = new List<string>();

        [STAThread]
        static int Main(string[] args)
        {
            // the build: writes / checks the list of program files
            if (args.Length == 2 && args[0] == "--list") { RepairKit.WriteList(args[1]); return 0; }
            if (args.Length == 2 && args[0] == "--check") return RepairKit.Whole(args[1]) ? 0 : 3;
            // an update script: the files it just copied go onto the disk and are checked (3 = copy them again)
            if (args.Length == 2 && args[0] == "--settle")
            {
                try { RepairKit.Flush(args[1]); return !File.Exists(Path.Combine(args[1], RepairKit.ListName)) || RepairKit.Whole(args[1]) ? 0 : 3; }
                catch { return 0; }
            }

            bool login = args.Contains("--login"), mine;
            using (new Mutex(true, @"Local\ElhattabRepair", out mine))
            {
                if (!mine) return 0;
                foreach (var a in Apps)
                    try { Look(a, login); } catch (Exception ex) { if (!RepairKit.InUse(ex)) Log(a.Title + ": " + ex.Message); }
            }
            if (notes.Count > 0) Balloon(string.Join("\n", notes));
            return 0;
        }

        static void Look(App a, bool login)
        {
            string dir = RepairKit.Get(a.Id, "Dir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;             // never set up, or the program was removed
            if (RepairKit.IsBusy(a.Id)) return;                                          // an update is copying files in
            string stamp = Stamp(dir);
            if (!login && stamp != null && stamp == RepairKit.Get(a.Id, "Stamp")) return;  // nothing changed since it was last found whole
            if (RepairKit.Whole(dir)) { RepairKit.Set(a.Id, "Stamp", stamp); return; }

            // look twice: someone may be installing by hand right now
            Thread.Sleep(10000);
            if (RepairKit.IsBusy(a.Id) || !Directory.Exists(dir)) return;
            var bad = RepairKit.Damaged(dir);
            if (bad != null && bad.Count == 0) return;
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (Running(a, dir))
            {
                if (RepairKit.Get(a.Id, "Told") == today) return;
                RepairKit.Set(a.Id, "Told", today);
                notes.Add(a.Title + " needs a small repair. Close it when you can: it is repaired and opened again by itself.");
                return;
            }

            // something damages it again and again: stop after 3 repairs a day
            var count = (RepairKit.Get(a.Id, "Count") ?? "").Split('|'); int n = 0;
            if (count.Length == 2 && count[0] == today) int.TryParse(count[1], out n);
            if (n >= 3) { TellOnce(a, today, a.Title + " keeps getting damaged on this PC. Please tell the doctor."); return; }

            Log(a.Title + ": damaged files: " + (bad == null ? "the list of files" : bad.Count + " (" + string.Join(", ", bad.Take(8)) + ")"));
            string from = RepairKit.Good(a.Id), how = "the clean copy on this PC", dl = Path.Combine(RepairKit.AppHome(a.Id), "download");
            if (from == null)
            {
                try { from = Download(a, dl); how = "a new download"; }
                catch (Exception ex)
                {
                    Log(a.Title + ": no clean copy, and the download failed: " + ex.GetBaseException().Message);
                    TellOnce(a, today, a.Title + " is damaged. It is repaired by itself as soon as this PC is online.");
                    return;
                }
            }
            if (RepairKit.IsBusy(a.Id) || Running(a, dir)) return;
            RepairKit.Set(a.Id, "Count", today + "|" + (n + 1));
            StopHelpers(dir);
            var list = RepairKit.ReadList(from);
            int done = 0;
            foreach (var kv in list)
            {
                string to = Path.Combine(dir, kv.Key);
                try { if (RepairKit.HashFile(to) == kv.Value) continue; } catch { }
                RepairKit.CopyFile(Path.Combine(from, kv.Key), to); done++;
            }
            RepairKit.CopyFile(Path.Combine(from, RepairKit.ListName), Path.Combine(dir, RepairKit.ListName));
            RepairKit.Remove(dl);
            if (!RepairKit.Whole(dir)) { Log(a.Title + ": still damaged after the repair"); return; }
            RepairKit.Set(a.Id, "Stamp", Stamp(dir));
            RepairKit.Set(a.Id, "Repaired", done + " program files put back from " + how);
            Log(a.Title + ": repaired, " + done + " files put back from " + how);
            notes.Add(a.Title + " was damaged and has been repaired. Only program files were replaced.");
            Process.Start(new ProcessStartInfo(Path.Combine(dir, a.Exe)) { UseShellExecute = false, WorkingDirectory = dir });
        }

        static void TellOnce(App a, string today, string text)
        {
            if (RepairKit.Get(a.Id, "Told") == today) return;
            RepairKit.Set(a.Id, "Told", today); notes.Add(text);
        }

        /// <summary>Size and time of every program file: when it is the same as at the last full check, that check still counts until the next sign-in.</summary>
        static string Stamp(string dir)
        {
            var list = RepairKit.ReadList(dir);
            if (list == null) return null;
            long h = 17;
            foreach (var f in list.Keys)
            {
                var i = new FileInfo(Path.Combine(dir, f));
                if (!i.Exists) return null;
                unchecked { h = h * 31 + i.Length; h = h * 31 + i.LastWriteTimeUtc.Ticks; }
            }
            return list.Count + "|" + h;
        }

        static bool Running(App a, string dir)
        {
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(a.Exe)))
                using (p)
                {
                    try { if (string.Equals(Path.GetDirectoryName(p.MainModule.FileName), dir, StringComparison.OrdinalIgnoreCase)) return true; }
                    catch { try { if (!p.HasExited) return true; } catch { return true; } }
                }
            return false;
        }

        /// <summary>X-Ray's sensor service runs from the program folder: stop it so its file can be replaced (the app starts it again).</summary>
        static void StopHelpers(string dir)
        {
            foreach (var p in Process.GetProcessesByName("ElhattabSensor"))
                using (p) try { if (string.Equals(Path.GetDirectoryName(p.MainModule.FileName), dir, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } } catch { }
        }

        /// <summary>The same version again from the clinic's own releases, checked against its checksum like every update.</summary>
        static string Download(App a, string dl)
        {
            Version v;
            if (!Version.TryParse(RepairKit.Get(a.Id, "Version") ?? "", out v)) throw new Exception("the version is not known");
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            string url = Releases + a.Tag + v + "/" + a.Zip;
            RepairKit.Remove(dl); Directory.CreateDirectory(dl);
            string zip = Path.Combine(dl, a.Zip), dir = Path.Combine(dl, "files");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("ElhattabRepair/1.0");
                string want = http.GetStringAsync(url + ".sha256").Result.Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
                File.WriteAllBytes(zip, http.GetByteArrayAsync(url).Result);
                if (RepairKit.HashFile(zip) != want) throw new Exception("the download was damaged");
            }
            ZipFile.ExtractToDirectory(zip, dir);
            File.Delete(zip);
            if (!File.Exists(Path.Combine(dir, RepairKit.ListName))) RepairKit.WriteList(dir);       // a release from before the list: the zip itself was checked
            if (!RepairKit.Whole(dir) || !File.Exists(Path.Combine(dir, a.Exe))) throw new Exception("the download is incomplete");
            return dir;
        }

        static void Balloon(string text)
        {
            try
            {
                using (var icon = new NotifyIcon { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath), Text = "Elhattab Repair", Visible = true })
                using (var t = new System.Windows.Forms.Timer { Interval = 12000 })
                {
                    t.Tick += (s, e) => Application.ExitThread();
                    t.Start();
                    icon.ShowBalloonTip(10000, "Elhattab Repair", text, ToolTipIcon.Info);
                    Application.Run();
                }
            }
            catch { }
        }

        static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(RepairKit.Home);
                string f = Path.Combine(RepairKit.Home, "log.txt");
                if (File.Exists(f) && new FileInfo(f).Length > 200000) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + msg + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }
}
