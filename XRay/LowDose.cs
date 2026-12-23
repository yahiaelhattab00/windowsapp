using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ElhattabXRay
{
    /// <summary>Low-dose HD (2.91): the clean-up that lets a shorter exposure look as clean as a full one, and the exposure
    /// reading that tells you how short the timer can go. The maths is in LowDoseCore.
    ///
    /// The app can't change the dose itself: the X-ray unit's timer (and kV/mA) sets it, and the sensor only receives it.
    /// What the app does: (1) removes the extra grain of a short exposure before HD or any look is made, so the picture
    /// stays clean and sharp, and (2) reads every X-ray's exposure (contrast against grain) and compares it with the
    /// quality you said is enough, so you know when to shorten the timer and when you've gone too far.
    ///
    /// Per X-ray: XImage.LowDose 0 = follow Settings, 1 = on, 2 = off. Settings.LowDoseMode: 0 Auto (only X-rays below
    /// your target or usual quality), 1 every X-ray, 2 never. Display only: the X-ray file is never changed.</summary>
    public static class LowDose
    {
        public const int FollowSettings = 0, On = 1, Off = 2;
        public const int ModeAuto = 0, ModeAlways = 1, ModeNever = 2;

        static readonly object L = new object();
        static readonly Dictionary<string, LowDoseCore.Reading> readings = new Dictionary<string, LowDoseCore.Reading>();
        static readonly Dictionary<string, GrayImage> cleaned = new Dictionary<string, GrayImage>();
        static readonly List<string> cleanedOrder = new List<string>();
        static List<double> history;                                          // CNR of the X-rays seen on this PC, newest last

        static Settings S { get { return Settings.Current; } }
        /// <summary>0 Light, 1 Normal, 2 Strong (Settings).</summary>
        public static int Strength { get { int i = S != null ? S.LowDoseStrength : 1; return Math.Max(0, Math.Min(2, i)); } }
        static string HistoryFile { get { return Path.Combine(Settings.Dir, "exposure.txt"); } }

        /// <summary>Identifies this X-ray's file as it is now (a changed file is read again).</summary>
        public static string KeyOf(XImage a)
        {
            try { var fi = new FileInfo(a.FullPath); return fi.Exists ? Path.GetFileNameWithoutExtension(fi.Name) + "-" + fi.Length + "-" + fi.LastWriteTimeUtc.Ticks : null; }
            catch { return null; }
        }

        /// <summary>The X-ray's exposure reading (once per file, then remembered). Ok = false for 8-bit pictures and photos.</summary>
        public static LowDoseCore.Reading ReadingOf(XImage a)
        {
            var none = new LowDoseCore.Reading();
            if (a == null) return none;
            string key = KeyOf(a); if (key == null) return none;
            lock (L) { LowDoseCore.Reading r0; if (readings.TryGetValue(key, out r0)) return r0; }
            LowDoseCore.Reading r = none;
            try
            {
                string path = a.FullPath;
                if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tif", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tiff", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".dcm", StringComparison.OrdinalIgnoreCase))
                {
                    int w, h; bool inv;
                    var raw = ImageLoader.LoadRaw(path, out w, out h, out inv);
                    if (LowDoseCore.Is16(raw)) r = LowDoseCore.Read(raw, ImageLoader.CornerMask(raw, w, h), w, h);
                }
            }
            catch (Exception ex) { Log.Write("Exposure reading failed for " + a.File, ex); }
            if (ImageOps.Background) return r;       // old X-rays being copied online don't count in this PC's usual quality
            lock (L)
            {
                readings[key] = r;
                if (r.Ok) Remember(r.Cnr);
            }
            return r;
        }

        static void Remember(double cnr)
        {
            LoadHistory();
            history.Add(cnr);
            if (history.Count > 200) history.RemoveRange(0, history.Count - 200);
            try { File.WriteAllLines(HistoryFile, history.Select(v => v.ToString("0.0", CultureInfo.InvariantCulture))); } catch { }
        }

        static void LoadHistory()
        {
            if (history != null) return;
            history = new List<double>();
            try
            {
                if (File.Exists(HistoryFile))
                    foreach (var l in File.ReadAllLines(HistoryFile)) { double v; if (double.TryParse(l.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0) history.Add(v); }
            }
            catch { }
        }

        /// <summary>This PC's usual quality: the median of the last 60 X-rays read (0 until 5 have been read).</summary>
        public static double Usual()
        {
            lock (L)
            {
                LoadHistory();
                var last = history.Skip(Math.Max(0, history.Count - 60)).OrderBy(v => v).ToList();
                return last.Count >= 5 ? last[last.Count / 2] : 0;
            }
        }

        /// <summary>The quality the clean-up and the exposure advice aim at: your target if set, otherwise the usual.</summary>
        public static double Reference() { return S != null && S.LowDoseTarget > 0 ? S.LowDoseTarget : Usual(); }

        /// <summary>Whether this X-ray is shown cleaned.</summary>
        public static bool Use(XImage a)
        {
            if (a == null) return false;
            if (a.LowDose == On) return true;
            if (a.LowDose == Off) return false;
            int mode = S != null ? S.LowDoseMode : ModeAuto;
            if (mode == ModeNever) return false;
            var r = ReadingOf(a);
            if (!r.Ok) return false;
            if (mode == ModeAlways) return true;
            double rf = Reference();
            return rf > 0 && r.Cnr < rf * 0.9;                     // Auto: only X-rays that came out grainier than the aim
        }

        /// <summary>The picture with the grain cleaned (full precision). null when it can't be cleaned (8-bit picture).</summary>
        public static GrayImage CleanImage(XImage a, GrayImage src)
        {
            if (a == null || src == null || src.F == null) return null;
            string key = KeyOf(a); if (key == null) return null;
            key += "|" + Strength + "|" + src.W + "x" + src.H;
            lock (L) { GrayImage g0; if (cleaned.TryGetValue(key, out g0)) return g0; }
            try
            {
                LowDoseCore.NoiseCurve c;
                var f = LowDoseCore.Clean(src.F, src.Mask, src.W, src.H, Strength, out c);
                if (!c.Ok) return null;
                var g = new GrayImage(src.W, src.H) { F = f, Mask = src.Mask };
                for (int i = 0; i < f.Length; i++)
                {
                    int v = (int)(f[i] * 255 + 0.5f);
                    g.Px[i] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
                    if (src.Mask != null && src.Mask[i]) g.Px[i] = 0;
                }
                if (!ImageOps.Background) lock (L)
                {
                    cleaned[key] = g; cleanedOrder.Add(key);
                    while (cleanedOrder.Count > 3) { cleaned.Remove(cleanedOrder[0]); cleanedOrder.RemoveAt(0); }
                }
                return g;
            }
            catch (Exception ex) { Log.Write("Low-dose clean-up failed for " + a.File, ex); return null; }
        }

        /// <summary>Writes the cleaned X-ray as a 16-bit PNG (the file's own levels), for KP's HD library. False if it can't.</summary>
        public static bool WriteClean16(string srcPath, string dst)
        {
            try
            {
                int w, h; bool inv;
                var raw = ImageLoader.LoadRaw(srcPath, out w, out h, out inv);
                if (!LowDoseCore.Is16(raw)) return false;
                var mask = ImageLoader.CornerMask(raw, w, h);
                var f = new float[raw.Length];
                for (int i = 0; i < f.Length; i++) f[i] = raw[i];
                LowDoseCore.NoiseCurve c;
                var o = LowDoseCore.Clean(f, mask, w, h, Strength, out c);
                if (!c.Ok) return false;
                var px = new ushort[raw.Length];
                for (int i = 0; i < px.Length; i++) { double v = Math.Round(o[i]); px[i] = (ushort)(v < 0 ? 0 : v > 65535 ? 65535 : v); }
                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray16, null, px, w * 2);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                using (var fs = File.Create(dst)) enc.Save(fs);
                return true;
            }
            catch (Exception ex) { Log.Write("Low-dose 16-bit copy failed for " + Path.GetFileName(srcPath), ex); return false; }
        }

        /// <summary>"This quality is enough": this X-ray's reading becomes the target.</summary>
        public static bool SetTarget(XImage a)
        {
            var r = ReadingOf(a);
            if (!r.Ok || S == null) return false;
            S.LowDoseTarget = Math.Round(r.Cnr, 1); S.Save();
            return true;
        }

        /// <summary>One line on this X-ray's exposure, for the viewer. "" when it can't be read.</summary>
        public static string Words(XImage a)
        {
            var r = ReadingOf(a);
            if (!r.Ok) return "";
            bool target = S != null && S.LowDoseTarget > 0;
            double rf = Reference();
            if (rf <= 0) return "Exposure " + r.Cnr.ToString("0") + " (still learning this PC's usual)";
            double d = LowDoseCore.DoseRatio(r.Cnr, rf);
            string aim = target ? "your target" : "your usual";
            if (d >= 1.3)
            {
                int cut = (int)Math.Round((1 - 1 / d) * 10) * 10;          // nearest 10%
                return "Exposure " + d.ToString("0.0") + "× " + aim + ": a timer about " + Math.Max(10, Math.Min(70, cut)) + "% shorter would do";
            }
            if (d >= 0.8) return "Exposure right on " + aim;
            if (d < 0.25) return "Exposure " + d.ToString("0.00") + "× " + aim + ": too low, fine files can blur even cleaned. Lengthen the timer a step";
            return "Exposure " + d.ToString("0.0") + "× " + aim + (Use(a) ? ": grain cleaned (low dose)" : ": grainy, press O to clean");
        }
    }
}
