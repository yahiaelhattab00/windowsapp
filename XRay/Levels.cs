using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ElhattabXRay
{
    /// <summary>The sensor sends its raw 16-bit levels, squeezed into the light end of the range (inverted 14-bit counts,
    /// about 49,000 to 65,535). Saved as they came, those files look almost white in Windows Explorer, KP Dental and every
    /// other program; only this app stretched them on screen. Here the levels are spread over the whole range, as KP's own
    /// files are, so the file itself looks like the X-ray. The order of the levels is kept, and this app shows the X-ray
    /// exactly as before (it stretches between the same 0.5% and 99.8% levels).</summary>
    public static class Levels
    {
        public const string BackupFolderName = "Original faint X-rays";
        public static string BackupDir { get { return Path.Combine(Settings.Dir, BackupFolderName); } }
        static string ListFile { get { return Path.Combine(BackupDir, "list.txt"); } }

        // the darkest 0.5% go to 0..Bottom, the picture itself to Bottom..Top, the brightest 0.2% to Top..65534.
        // 65535 is left for KP's cut corners only.
        const int Bottom = 512, Top = 64512, Max = 65534;

        /// <summary>Lowest, 0.5%, 99.8% and highest level, cut corners left out (the same levels ImageLoader stretches between).</summary>
        public static void Window(ushort[] raw, bool[] mask, out int min, out int lo, out int hi, out int max)
        {
            var hist = new int[65536]; long n = 0;
            for (int i = 0; i < raw.Length; i++) if (mask == null || !mask[i]) { hist[raw[i]]++; n++; }
            min = 0; max = 65535; lo = 0; hi = 65535;
            if (n == 0) return;
            while (min < 65535 && hist[min] == 0) min++;
            while (max > 0 && hist[max] == 0) max--;
            long acc = 0;
            for (int i = 0; i < 65536; i++) { acc += hist[i]; if (acc >= n * 0.005) { lo = i; break; } }
            acc = 0;
            for (int i = 65535; i >= 0; i--) { acc += hist[i]; if (acc >= n * 0.002) { hi = i; break; } }
        }

        /// <summary>True when the picture uses only part of the 16-bit range, so a normal viewer shows it washed out
        /// (or too dark). Files spread here, and KP's own, use nearly all of it.</summary>
        public static bool IsFaint(ushort[] raw, int w, int h)
        {
            if (raw == null || raw.Length == 0 || raw.Length != w * h) return false;
            int min, lo, hi, max;
            Window(raw, ImageLoader.CornerMask(raw, w, h), out min, out lo, out hi, out max);
            return Faint(lo, hi);
        }

        static bool Faint(int lo, int hi)
        {
            if (hi - lo < 16) return false;                                   // flat (blank) picture: nothing to spread
            return lo > 65535 * 0.15 || hi < 65535 * 0.85 || hi - lo < 65535 * 0.7;
        }

        /// <summary>The same picture with its levels spread over the whole range. Nothing inside the picture is merged;
        /// the darkest 0.5% and brightest 0.2% are kept too, only closer together.</summary>
        public static ushort[] Spread(ushort[] raw, int w, int h)
        {
            var mask = ImageLoader.CornerMask(raw, w, h);
            int min, lo, hi, max; Window(raw, mask, out min, out lo, out hi, out max);
            if (hi <= lo) hi = lo + 1;
            double kLow = lo > min ? (double)Bottom / (lo - min) : 0;
            double kMid = (double)(Top - Bottom) / (hi - lo);
            double kHigh = max > hi ? (double)(Max - Top) / (max - hi) : 0;
            var o = new ushort[raw.Length];
            for (int i = 0; i < raw.Length; i++)
            {
                if (mask != null && mask[i]) { o[i] = 65535; continue; }
                int v = raw[i]; double r;
                if (v < lo) r = (v - min) * kLow;
                else if (v <= hi) r = Bottom + (v - lo) * kMid;
                else r = Top + (v - hi) * kHigh;
                int q = (int)Math.Round(r);
                o[i] = (ushort)(q < 0 ? 0 : q > Max ? Max : q);
            }
            return o;
        }

        /// <summary>Quick look at the PNG header: 16-bit greyscale?</summary>
        public static bool IsGray16Png(string path)
        {
            try
            {
                var b = new byte[26];
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    if (fs.Read(b, 0, 26) < 26) return false;
                return b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G' && b[24] == 16 && b[25] == 0;
            }
            catch { return false; }
        }

        /// <summary>The pixels of a 16-bit grey PNG, or null for any other file.</summary>
        public static ushort[] ReadGray16(string path, out int w, out int h, out double dpiX, out double dpiY)
        {
            w = h = 0; dpiX = dpiY = 96;
            if (!IsGray16Png(path)) return null;
            byte[] data;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            { data = new byte[fs.Length]; int got = 0; while (got < data.Length) { int r = fs.Read(data, got, data.Length - got); if (r <= 0) break; got += r; } }
            using (var ms = new MemoryStream(data))
            {
                var f = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
                if (f.Format != PixelFormats.Gray16) return null;
                w = f.PixelWidth; h = f.PixelHeight;
                dpiX = f.DpiX > 1 ? f.DpiX : 96; dpiY = f.DpiY > 1 ? f.DpiY : 96;
                var px = new ushort[w * h];
                f.CopyPixels(px, w * 2, 0);
                return px;
            }
        }

        /// <summary>Writes a 16-bit grey PNG through a .part file, so nobody sees half a file.</summary>
        public static void WriteGray16(string path, ushort[] px, int w, int h, double dpiX, double dpiY, bool overwrite)
        {
            if (!overwrite && File.Exists(path)) throw new IOException("The file '" + path + "' already exists.");
            var src = BitmapSource.Create(w, h, dpiX, dpiY, PixelFormats.Gray16, null, px, w * 2);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(src));
            string tmp = path + ".part";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write)) { enc.Save(fs); fs.Flush(true); }
            if (File.Exists(path)) { if (!overwrite) { File.Delete(tmp); throw new IOException("The file '" + path + "' already exists."); } File.Delete(path); }
            File.Move(tmp, path);
        }

        /// <summary>For a new X-ray: when the source is a faint 16-bit PNG, writes it spread to dest and returns true.
        /// Otherwise writes nothing and returns false (copy the file as it is). The source itself is never changed.</summary>
        public static bool WriteClear(string source, string dest)
        {
            try
            {
                int w, h; double dx, dy;
                var raw = ReadGray16(source, out w, out h, out dx, out dy);
                if (raw == null || !IsFaint(raw, w, h)) return false;
                WriteGray16(dest, Spread(raw, w, h), w, h, dx, dy, false);
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("Could not spread the levels of " + source + "; saving it as it came", ex);
                try { if (File.Exists(dest + ".part")) File.Delete(dest + ".part"); } catch { }
                return false;
            }
        }

        // ------------------------------------------------------------------ X-rays saved faint by earlier versions
        static int running;
        public static bool Running { get { return running != 0; } }

        /// <summary>Spreads every faint 16-bit X-ray already saved (KP's patient folders and this app's own), keeping a copy
        /// of each old file in BackupDir first. Dates of the files are kept. Returns how many were fixed.</summary>
        public static int FixOld(Action<string> progress, out int failed, out int looked)
        {
            failed = 0; looked = 0;
            if (Interlocked.Exchange(ref running, 1) != 0) return 0;
            int done = 0;
            try
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                List<XImage> all;
                try { all = Store.AllImagesFull(); } catch (Exception ex) { Log.Write("Faint X-rays: could not list X-rays", ex); failed++; return 0; }
                Directory.CreateDirectory(BackupDir);
                int i = 0;
                foreach (var x in all)
                {
                    i++;
                    string path;
                    try { path = x.FullPath; } catch { continue; }
                    if (string.IsNullOrEmpty(path) || !seen.Add(path)) continue;
                    if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        if (!File.Exists(path) || !IsGray16Png(path)) continue;
                        looked++;
                        int w, h; double dx, dy;
                        var raw = ReadGray16(path, out w, out h, out dx, out dy);
                        if (raw == null || !IsFaint(raw, w, h)) continue;
                        string folder = string.IsNullOrEmpty(x.PatientId) ? "Inbox" : Safe(x.PatientId);
                        string backup = Path.Combine(BackupDir, folder, Path.GetFileName(path));
                        Directory.CreateDirectory(Path.GetDirectoryName(backup));
                        if (!File.Exists(backup)) File.Copy(path, backup, false);
                        if (new FileInfo(backup).Length != new FileInfo(path).Length) throw new IOException("The copy of the old file is not complete.");
                        var created = File.GetCreationTimeUtc(path); var written = File.GetLastWriteTimeUtc(path);
                        KpLibrary.MarkMine(path); KpLibrary.MarkMine(path + ".part");
                        WriteGray16(path, Spread(raw, w, h), w, h, dx, dy, true);
                        try { File.SetCreationTimeUtc(path, created); File.SetLastWriteTimeUtc(path, written); } catch { }
                        lock (typeof(Levels)) File.AppendAllText(ListFile, path + "\t" + backup + "\r\n", Encoding.UTF8);
                        done++;
                        if (progress != null && done % 10 == 1) progress("Making faint X-rays clear… " + done + " so far");
                    }
                    catch (Exception ex) { failed++; Log.Write("Faint X-rays: could not fix " + path, ex); }
                    Thread.Sleep(20);    // stay gentle with the clinic PC and the network drive
                }
                Log.Write("Faint X-rays: looked at " + looked + " 16-bit X-rays, fixed " + done + ", failed " + failed);
                return done;
            }
            finally { Interlocked.Exchange(ref running, 0); }
        }

        /// <summary>Puts every old file back from BackupDir (undoes FixOld). Returns how many.</summary>
        public static int RestoreOld(out int failed)
        {
            failed = 0; int done = 0;
            if (!File.Exists(ListFile)) return 0;
            var lines = File.ReadAllLines(ListFile, Encoding.UTF8).Where(l => l.Contains('\t')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var l in lines)
            {
                var p = l.Split('\t'); string path = p[0], backup = p[1];
                try
                {
                    if (!File.Exists(backup)) continue;
                    var created = File.Exists(path) ? File.GetCreationTimeUtc(path) : File.GetCreationTimeUtc(backup);
                    var written = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : File.GetLastWriteTimeUtc(backup);
                    KpLibrary.MarkMine(path); KpLibrary.MarkMine(path + ".part");
                    File.Copy(backup, path + ".part", true);
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(path + ".part", path);
                    try { File.SetCreationTimeUtc(path, created); File.SetLastWriteTimeUtc(path, written); } catch { }
                    done++;
                }
                catch (Exception ex) { failed++; Log.Write("Faint X-rays: could not put back " + path, ex); }
            }
            if (failed == 0) try { File.Move(ListFile, ListFile + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".restored"); } catch { }
            return done;
        }

        static string Safe(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        // ------------------------------------------------------------------ self-test (run by the build: ElhattabXRay.exe --selftest-levels <folder>)
        /// <summary>Checks the spreading on made-up 16-bit X-rays. Returns 0 when everything passes.</summary>
        public static int SelfTest(string dir)
        {
            var report = new StringBuilder(); int bad = 0;
            Action<bool, string> check = (ok, what) => { report.AppendLine((ok ? "PASS " : "FAIL ") + what); if (!ok) bad++; };
            try
            {
                Directory.CreateDirectory(dir);
                const int w = 300, h = 200;
                var rnd = new Random(7);
                // a raw sensor X-ray as the sensor service saves it: inverted 14-bit counts, so 49,152..65,535
                var raw = new ushort[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        double tooth = Math.Exp(-((x - 150) * (x - 150) / 1800.0 + (y - 100) * (y - 100) / 3000.0));
                        int counts = (int)(14000 - tooth * 11000 + rnd.Next(-200, 200));   // more counts = less tissue = darker
                        if (x > 200 && x < 215 && y > 60 && y < 120) counts = 300;          // a filling: almost no counts
                        counts = Math.Max(0, Math.Min(16383, counts));
                        raw[y * w + x] = (ushort)(65535 - counts);
                    }
                check(IsFaint(raw, w, h), "raw sensor X-ray counts as faint");
                string src = Path.Combine(dir, "raw.png"), dest = Path.Combine(dir, "saved.png");
                if (File.Exists(dest)) File.Delete(dest);
                WriteGray16(src, raw, w, h, 96, 96, true);
                check(IsGray16Png(src), "header check sees a 16-bit grey PNG");
                check(WriteClear(src, dest), "a new faint X-ray is saved spread");
                int w2, h2; double dx, dy;
                var o = ReadGray16(dest, out w2, out h2, out dx, out dy);
                check(o != null && w2 == w && h2 == h, "saved file is still 16-bit grey, same size");
                if (o != null)
                {
                    int min, lo, hi, max; Window(o, null, out min, out lo, out hi, out max);
                    report.AppendLine("  saved levels: min " + min + " lo " + lo + " hi " + hi + " max " + max);
                    check(lo <= 1024 && hi >= 64000, "saved file uses the whole range (dark is dark, white is white)");
                    check(!IsFaint(o, w, h), "saved file no longer counts as faint");
                    bool order = true;
                    for (int i = 0; i < raw.Length && order; i++)
                        for (int j = i + 1; j < Math.Min(raw.Length, i + 40); j++)
                            if ((raw[i] < raw[j] && o[i] > o[j]) || (raw[i] > raw[j] && o[i] < o[j])) { order = false; break; }
                    check(order, "order of the levels is kept");
                    check(ImageLoader.CornerMask(o, w, h) == null, "no cut corners made up");
                    // the app shows it exactly as before
                    var a = ImageLoader.Load(src); var b = ImageLoader.Load(dest);
                    int diff = 0; for (int i = 0; i < a.Px.Length; i++) diff = Math.Max(diff, Math.Abs(a.Px[i] - b.Px[i]));
                    report.AppendLine("  biggest difference on screen: " + diff + " of 255");
                    check(diff <= 2, "the app shows the X-ray the same as before");
                    // Explorer shows the top 8 bits: middle of the tooth must be clearly darker than the filling, and dark grey, not white
                    int tooth8 = o[100 * w + 150] >> 8, air8 = o[5 * w + 5] >> 8, fill8 = o[90 * w + 207] >> 8;
                    report.AppendLine("  as Explorer sees it: air " + air8 + ", tooth " + tooth8 + ", filling " + fill8);
                    check(air8 < 40 && fill8 > 230 && tooth8 > air8 + 60, "Explorer sees dark air, grey tooth, white filling");
                    int raw8 = raw[5 * w + 5] >> 8;
                    check(raw8 > 180, "the old way really was almost white (air at " + raw8 + ")");
                }
                // an X-ray that already uses the whole range is left as it is
                var good = new ushort[w * h]; for (int i = 0; i < good.Length; i++) good[i] = (ushort)(i * 65535L / good.Length);
                check(!IsFaint(good, w, h), "a full-range X-ray is not touched");
                string goodSrc = Path.Combine(dir, "good.png"), goodDest = Path.Combine(dir, "good-saved.png");
                if (File.Exists(goodDest)) File.Delete(goodDest);
                WriteGray16(goodSrc, good, w, h, 96, 96, true);
                check(!WriteClear(goodSrc, goodDest) && !File.Exists(goodDest), "a full-range X-ray is copied as it came");
                // KP's cut corners stay at the top value
                var corners = (ushort[])raw.Clone();
                for (int y = 0; y < 10; y++) for (int x = 0; x < 10 - y; x++) corners[y * w + x] = 65535;
                var sc = Spread(corners, w, h);
                check(sc[0] == 65535 && sc[9] == 65535, "KP's cut corners keep the top value");
                check(ImageLoader.CornerMask(sc, w, h) != null, "cut corners are still found after spreading");
                // a flat picture is never 'fixed'
                var flat = new ushort[w * h]; for (int i = 0; i < flat.Length; i++) flat[i] = 60000;
                check(!IsFaint(flat, w, h), "a blank picture is not touched");
            }
            catch (Exception ex) { report.AppendLine("FAIL crashed: " + ex); bad++; }
            report.AppendLine(bad == 0 ? "ALL PASSED" : bad + " FAILED");
            try { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "report.txt"), report.ToString()); } catch { }
            return bad == 0 ? 0 : 1;
        }
    }
}
