using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ElhattabMontage
{
    /// <summary>Opens camera RAW files. In order: LibRaw (comes with the app, develops the real RAW data),
    /// Windows' own RAW support, and last the full-size JPEG that cameras keep inside the RAW file.</summary>
    public static class RawDecoder
    {
        public static readonly string[] Extensions =
        {
            ".cr2", ".cr3", ".crw", ".nef", ".nrw", ".arw", ".srf", ".sr2", ".dng", ".orf", ".rw2", ".raf",
            ".pef", ".srw", ".x3f", ".3fr", ".erf", ".kdc", ".mrw", ".mos", ".iiq", ".rwl", ".raw"
        };

        public static bool IsRaw(string path)
        {
            var ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            return Extensions.Contains(ext);
        }

        static string Folder { get { return Path.GetDirectoryName(typeof(RawDecoder).Assembly.Location); } }
        public static string DcrawPath { get { return Path.Combine(Folder, "raw", "dcraw_emu.exe"); } }
        public static string IdentifyPath { get { return Path.Combine(Folder, "raw", "raw-identify.exe"); } }
        static string CacheDir { get { var d = Path.Combine(AppData.Dir, "raw"); Directory.CreateDirectory(d); return d; } }

        /// <summary>Set to false by the self-test to try each way on its own.</summary>
        public static bool UseLibRaw = true, UseWindows = true, UseEmbedded = true, UseCache = true;

        static string CacheKey(string path)
        {
            var fi = new FileInfo(path);
            using (var sha = SHA1.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes(fi.FullName.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks));
                return string.Concat(h.Take(10).Select(b => b.ToString("x2")));
            }
        }

        /// <summary>Develops the RAW file. <paramref name="how"/> says which way worked.</summary>
        public static Bitmap Load(string path, out string how)
        {
            string key = CacheKey(path);
            string cached = Directory.GetFiles(CacheDir, key + ".*").FirstOrDefault();
            if (UseCache && cached != null)
            {
                how = Path.GetExtension(cached) == ".tiff" ? "RAW developed" : Path.GetExtension(cached) == ".png" ? "RAW (Windows)" : "camera's JPEG inside the RAW";
                try { File.SetLastWriteTimeUtc(cached, DateTime.UtcNow); return ReadBitmap(File.ReadAllBytes(cached)); } catch { }
            }

            var errors = new List<string>();
            if (UseLibRaw && File.Exists(DcrawPath))
            {
                try
                {
                    var bmp = LibRaw(path, Path.Combine(CacheDir, key + ".tiff"));
                    if (bmp != null) { how = "RAW developed"; Trim(); return bmp; }
                }
                catch (Exception ex) { errors.Add("LibRaw: " + ex.Message); }
            }
            if (UseWindows)
            {
                try
                {
                    var bmp = Windows(path);
                    if (bmp != null)
                    {
                        if (UseCache) try { bmp.Save(Path.Combine(CacheDir, key + ".png"), ImageFormat.Png); Trim(); } catch { }
                        how = "RAW (Windows)"; return bmp;
                    }
                }
                catch (Exception ex) { errors.Add("Windows: " + ex.Message); }
            }
            if (UseEmbedded)
            {
                try
                {
                    byte[] jpg = EmbeddedJpeg(File.ReadAllBytes(path));
                    if (jpg != null)
                    {
                        if (UseCache) try { File.WriteAllBytes(Path.Combine(CacheDir, key + ".jpg"), jpg); Trim(); } catch { }
                        how = "camera's JPEG inside the RAW"; return ReadBitmap(jpg);
                    }
                }
                catch (Exception ex) { errors.Add("Inside JPEG: " + ex.Message); }
            }
            how = null;
            throw new Exception("This RAW file could not be opened. " + string.Join("; ", errors));
        }

        static Bitmap ReadBitmap(byte[] data)
        {
            using (var ms = new MemoryStream(data))
            using (var img = System.Drawing.Image.FromStream(ms, true, false))
            {
                var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppPArgb);
                bmp.SetResolution(96, 96);
                using (var g = Graphics.FromImage(bmp)) { g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy; g.DrawImage(img, 0, 0, img.Width, img.Height); }
                Photo.TurnAsCameraSays(img, bmp);
                return bmp;
            }
        }

        /// <summary>LibRaw's dcraw_emu: camera white balance, sRGB colours, good-quality demosaic, 8-bit TIFF.</summary>
        static Bitmap LibRaw(string path, string cacheFile)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "ElhattabMontage-raw-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            try
            {
                string input = Path.Combine(tmp, "photo" + Path.GetExtension(path).ToLowerInvariant());
                File.Copy(path, input);
                var psi = new ProcessStartInfo(DcrawPath, "-w -o 1 -q 3 -T \"" + input + "\"")
                {
                    WorkingDirectory = tmp, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardError = true, RedirectStandardOutput = true
                };
                using (var p = Process.Start(psi))
                {
                    string err = p.StandardError.ReadToEnd();
                    p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(180000)) { try { p.Kill(); } catch { } throw new Exception("took too long"); }
                    string output = input + ".tiff";
                    if (!File.Exists(output)) throw new Exception(string.IsNullOrWhiteSpace(err) ? "no picture came out (code " + p.ExitCode + ")" : err.Trim());
                    byte[] data = File.ReadAllBytes(output);
                    var bmp = ReadBitmap(data);
                    if (UseCache) try { File.WriteAllBytes(cacheFile, data); } catch { }
                    return bmp;
                }
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        /// <summary>Windows' own picture codecs (WIC). These open RAW files when the Raw Image Extension is installed.</summary>
        static Bitmap Windows(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(fs, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                                                                           System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                var frame = dec.Frames.OrderByDescending(f => (long)f.PixelWidth * f.PixelHeight).First();
                if (frame.PixelWidth < 800 && frame.PixelHeight < 800) return null;      // only a small preview
                System.Windows.Media.Imaging.BitmapSource src = frame;
                // the camera's turn
                try
                {
                    var meta = frame.Metadata as System.Windows.Media.Imaging.BitmapMetadata;
                    object o = meta != null ? meta.GetQuery("System.Photo.Orientation") : null;
                    int orient = o == null ? 1 : Convert.ToInt32(o);
                    double angle = orient == 6 ? 90 : orient == 3 ? 180 : orient == 8 ? 270 : 0;
                    if (angle != 0) src = new System.Windows.Media.Imaging.TransformedBitmap(src, new System.Windows.Media.RotateTransform(angle));
                }
                catch { }
                var conv = new System.Windows.Media.Imaging.FormatConvertedBitmap(src, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight;
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try { conv.CopyPixels(System.Windows.Int32Rect.Empty, data.Scan0, data.Stride * h, data.Stride); }
                finally { bmp.UnlockBits(data); }
                bmp.SetResolution(96, 96);
                var pargb = ImageOps.Copy(bmp);
                bmp.Dispose();
                return pargb;
            }
        }

        /// <summary>Finds the biggest JPEG stored inside the file.</summary>
        public static byte[] EmbeddedJpeg(byte[] raw)
        {
            byte[] best = null; long bestPixels = 0; int tried = 0;
            for (int i = 0; i + 4 < raw.Length && tried < 80; i++)
            {
                if (raw[i] != 0xFF || raw[i + 1] != 0xD8 || raw[i + 2] != 0xFF) continue;
                byte m = raw[i + 3];
                if (!(m == 0xE0 || m == 0xE1 || m == 0xDB || m == 0xC4 || m == 0xC0 || m == 0xDD || m == 0xFE)) continue;
                tried++;
                int end = FindEnd(raw, i);
                if (end <= i) continue;
                var slice = new byte[end - i];
                Buffer.BlockCopy(raw, i, slice, 0, slice.Length);
                try
                {
                    using (var ms = new MemoryStream(slice))
                    using (var img = System.Drawing.Image.FromStream(ms, false, false))
                    {
                        long px = (long)img.Width * img.Height;
                        if (px > bestPixels) { bestPixels = px; best = slice; }
                    }
                    i = end - 1;
                }
                catch { }
            }
            return bestPixels >= 640L * 480 ? best : null;
        }

        /// <summary>Walks the JPEG's parts to find where it ends.</summary>
        static int FindEnd(byte[] b, int start)
        {
            int i = start + 2;
            while (i + 4 < b.Length)
            {
                if (b[i] != 0xFF) return -1;
                byte m = b[i + 1];
                if (m == 0xD9) return i + 2;
                if (m == 0x01 || (m >= 0xD0 && m <= 0xD7)) { i += 2; continue; }
                int len = (b[i + 2] << 8) | b[i + 3];
                if (m == 0xDA)
                {
                    // the picture data: runs until the next marker that is not a restart or a stuffed byte
                    i += 2 + len;
                    while (i + 1 < b.Length)
                    {
                        if (b[i] == 0xFF && b[i + 1] != 0x00 && !(b[i + 1] >= 0xD0 && b[i + 1] <= 0xD7)) break;
                        i++;
                    }
                    continue;
                }
                i += 2 + len;
            }
            return -1;
        }

        /// <summary>Camera, lens settings and so on, read by LibRaw.</summary>
        public static List<string> Details(string path)
        {
            var list = new List<string>();
            try
            {
                if (!File.Exists(IdentifyPath)) return list;
                var psi = new ProcessStartInfo(IdentifyPath, "-v \"" + path + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                using (var p = Process.Start(psi))
                {
                    string all = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(10000);
                    string Get(string name)
                    {
                        var line = all.Split('\n').FirstOrDefault(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase));
                        return line == null ? null : line.Substring(name.Length + 1).Trim();
                    }
                    var cam = Get("Camera");
                    if (!string.IsNullOrEmpty(cam)) list.Add("Camera: " + System.Text.RegularExpressions.Regex.Replace(cam, @"\s*ID:\s*0x0\s*$", ""));
                    var bits = new[] { Get("Shutter"), Get("Aperture"), Get("ISO speed") == null ? null : "ISO " + Get("ISO speed"), Get("Focal length") }.Where(x => !string.IsNullOrEmpty(x));
                    if (bits.Any()) list.Add(string.Join("   ", bits));
                    var ts = Get("Timestamp");
                    if (!string.IsNullOrEmpty(ts)) list.Add("Taken: " + ts);
                }
            }
            catch { }
            return list;
        }

        /// <summary>Keeps the folder of developed RAW photos to the newest 30.</summary>
        static void Trim()
        {
            try
            {
                foreach (var f in new DirectoryInfo(CacheDir).GetFiles().OrderByDescending(x => x.LastWriteTimeUtc).Skip(30)) f.Delete();
            }
            catch { }
        }
    }
}
