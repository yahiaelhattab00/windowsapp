using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ElhattabXRay
{
    /// <summary>KP Dental's HD look made by KP's own library, so it is identical to KP's viewer. KP's library is 32-bit, so
    /// ElhattabSensor.exe (32-bit) runs it: ElhattabSensor.exe --kphd. Each result is kept in &lt;Settings.Dir&gt;\kphd, so an
    /// X-ray is processed once. null when KP's library isn't on this PC or the X-ray isn't a 16-bit sensor file; the KP
    /// style then falls back to the look matched to KP (Enhance.KpLook).</summary>
    public static class KpHd
    {
        // online copies have a lock of their own: making one takes a second or more, and a click on the open X-ray waited for it
        static readonly object L = new object(), copyLock = new object();
        static readonly Dictionary<string, GrayImage> mem = new Dictionary<string, GrayImage>();
        static readonly List<string> memOrder = new List<string>();
        static int failures; static bool told;

        public static string CacheDir { get { return Path.Combine(Settings.Dir, "kphd"); } }

        /// <summary>KP's client folder with its picture library, or null.</summary>
        public static string KpDir()
        {
            var c = new List<string>();
            try { var s = Settings.Current; if (s != null && !string.IsNullOrEmpty(s.KpClientDir)) c.Add(s.KpClientDir); } catch { }
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).Select(d => d.RootDirectory.FullName))
            {
                c.Add(Path.Combine(d, "KP Dental", "KP Dental-Client"));
                c.Add(Path.Combine(d, "Program Files (x86)", "KP Dental", "KP Dental-Client"));
                c.Add(Path.Combine(d, "Program Files", "KP Dental", "KP Dental-Client"));
            }
            foreach (var d in c)
                try { if (File.Exists(Path.Combine(d, "woodImage.dll")) && File.Exists(Path.Combine(d, "opencv_world440.dll"))) return d.TrimEnd('\\'); } catch { }
            return null;
        }
        static string kpDir; static bool kpLooked;

        /// <summary>The X-ray as KP Dental shows it (HD), 8-bit, in the file's own orientation; null if it can't be made.</summary>
        /// <param name="lowDose">2.91: the X-ray's grain is cleaned first (LowDose), then KP's HD is made from the cleaned copy.</param>
        public static GrayImage For(XImage a, GrayImage src, bool lowDose = false)
        {
            if (a == null || src == null || src.F == null || failures >= 3) return null;
            string path;
            try { path = a.FullPath; if (!File.Exists(path) || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return null; } catch { return null; }
            bool bg = ImageOps.Background;
            lock (bg ? copyLock : L)
            {
                if (TestMake == null && !kpLooked) { kpDir = KpDir(); kpLooked = true; if (kpDir == null) Log.Write("KP HD look: KP Dental's picture library (woodImage.dll) was not found; KP style uses the matched look"); }
                if (TestMake == null && kpDir == null) return null;
                int[] v = null;
                try { var k = Store.Lib as KpLibrary; if (k != null) v = k.ViewOf(a); } catch { }
                if (v == null) v = new[] { 1, 1, 1, 254 };             // KP's defaults for a sensor X-ray
                string key;
                try
                {
                    var fi = new FileInfo(path);
                    key = Path.GetFileNameWithoutExtension(path) + "-" + fi.Length + "-" + fi.LastWriteTimeUtc.Ticks + "-" + v[0] + v[1] + "-" + v[2] + "-" + v[3]
                        + (lowDose ? "-ld" + LowDose.Strength : "");
                }
                catch { return null; }
                GrayImage g;
                if (!bg && mem.TryGetValue(key, out g)) return g.W == src.W && g.H == src.H ? g : null;
                string file = Path.Combine(CacheDir, key + ".png");
                bool have = File.Exists(file);
                if (bg && !have) { key += "-copy"; file = Path.Combine(CacheDir, key + ".png"); }     // not kept: it would push out the X-rays used here
                if (!have)
                {
                    if (!lowDose) { if (!Make(path, file, v)) return null; }
                    else
                    {
                        // KP's library reads a file, so the cleaned X-ray is written as a 16-bit copy first (removed after)
                        string tmp = Path.Combine(CacheDir, key + ".src.png");
                        try
                        {
                            if (!LowDose.WriteClean16(path, tmp)) return null;
                            if (!Make(tmp, file, v)) return null;
                        }
                        finally { try { File.Delete(tmp); } catch { } }
                    }
                }
                g = Read(file);
                if (bg && !have) try { File.Delete(file); } catch { }
                if (g == null || g.W != src.W || g.H != src.H) { try { File.Delete(file); } catch { } return null; }
                g.Mask = src.Mask;
                if (bg) return g;
                mem[key] = g; memOrder.Add(key);
                while (memOrder.Count > 4) { mem.Remove(memOrder[0]); memOrder.RemoveAt(0); }
                return g;
            }
        }

        /// <summary>Build check only: stands in for KP's library, which isn't on the build PC.</summary>
        internal static Func<string, string, bool> TestMake;

        static bool Make(string src, string dst, int[] v)
        {
            if (TestMake != null) { Directory.CreateDirectory(CacheDir); return TestMake(src, dst); }
            string exe = Path.Combine(Updater.AppDir, "ElhattabSensor.exe");
            if (!File.Exists(exe)) { failures = 3; Log.Write("KP HD look: ElhattabSensor.exe is missing"); return false; }
            try
            {
                Directory.CreateDirectory(CacheDir);
                Tidy();
                var psi = new ProcessStartInfo(exe, "--kphd " + Q(kpDir) + " " + Q(src) + " " + Q(dst) + " " + v[0] + " " + v[1] + " " + v[2] + " " + v[3])
                { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = kpDir };
                var sw = Stopwatch.StartNew();
                using (var p = Process.Start(psi))
                {
                    if (ImageOps.Background) try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                    if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } throw new TimeoutException("took over 30 s"); }
                    if (p.ExitCode == 0 && File.Exists(dst)) { failures = 0; if (!told) { told = true; Log.Write("KP HD look made with KP's own library in " + sw.ElapsedMilliseconds + " ms"); } return true; }
                    string why = ""; try { why = File.ReadAllText(dst + ".log"); } catch { }
                    throw new Exception("exit " + p.ExitCode + " " + why);
                }
            }
            catch (Exception ex) { failures++; Log.Write("KP HD look could not be made for " + Path.GetFileName(src), ex); return false; }
        }

        static GrayImage Read(string file)
        {
            try
            {
                using (var fs = File.OpenRead(file))
                {
                    var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                    BitmapSource f = dec.Frames[0];
                    if (f.Format != PixelFormats.Gray8) f = new FormatConvertedBitmap(f, PixelFormats.Gray8, null, 0);
                    var g = new GrayImage(f.PixelWidth, f.PixelHeight);
                    f.CopyPixels(g.Px, g.W, 0);
                    return g;
                }
            }
            catch (Exception ex) { Log.Write("KP HD look file can't be read: " + file, ex); return null; }
        }

        /// <summary>Keeps the newest 200 (about 1 MB each).</summary>
        static void Tidy()
        {
            try
            {
                var fs = new DirectoryInfo(CacheDir).GetFiles("*.png").OrderByDescending(f => f.LastWriteTimeUtc).Skip(200).ToList();
                foreach (var f in fs) try { f.Delete(); } catch { }
                foreach (var f in new DirectoryInfo(CacheDir).GetFiles("*.tmp")) try { if (f.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1)) f.Delete(); } catch { }
            }
            catch { }
        }

        static string Q(string s) { return "\"" + s.TrimEnd('\\') + "\""; }
    }
}
