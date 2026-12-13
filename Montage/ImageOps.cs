using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace ElhattabMontage
{
    /// <summary>Changes made to one photo in the photo editor. Nothing is written into the photo file:
    /// the changes are kept here and applied when the photo is shown or saved.</summary>
    public sealed class PhotoEdit
    {
        public int Turns;                 // quarter turns to the right
        public bool Flip;
        public float Angle;               // straighten, degrees, -20..20
        public float CropX, CropY, CropW = 1f, CropH = 1f;   // share of the turned and straightened photo
        public int LevelLow = 0, LevelHigh = 255;
        public int Exposure, Brightness, Contrast, Highlights, Shadows;   // -100..100
        public int Warmth, Tint, Saturation;                              // -100..100
        public int Sharpness;                                             // 0..100
        public int Vignette;                                              // -100..100
        public bool Gray;

        public PhotoEdit Clone() { return (PhotoEdit)MemberwiseClone(); }

        public string Key { get { return KV.Write(this); } }
        static readonly string EmptyKey = new PhotoEdit().Key;
        public bool IsEmpty { get { return Key == EmptyKey; } }

        public bool HasCrop { get { return CropX > 0.0005f || CropY > 0.0005f || CropW < 0.9995f || CropH < 0.9995f; } }
        public bool HasGeometry { get { return Turns % 4 != 0 || Flip || Math.Abs(Angle) > 0.001f || HasCrop; } }
        public bool HasColor
        {
            get
            {
                return LevelLow != 0 || LevelHigh != 255 || Exposure != 0 || Brightness != 0 || Contrast != 0 || Highlights != 0 || Shadows != 0 ||
                       Warmth != 0 || Tint != 0 || Saturation != 0 || Sharpness != 0 || Vignette != 0 || Gray;
            }
        }

        public void ResetColor()
        {
            var d = new PhotoEdit();
            LevelLow = d.LevelLow; LevelHigh = d.LevelHigh;
            Exposure = Brightness = Contrast = Highlights = Shadows = Warmth = Tint = Saturation = Sharpness = Vignette = 0;
            Gray = false;
        }

        public void ResetCrop() { CropX = CropY = 0; CropW = CropH = 1; }
    }

    /// <summary>Saves the plain fields of an object as key=value lines, and reads them back.</summary>
    public static class KV
    {
        static IEnumerable<FieldInfo> Fields(Type t)
        {
            return t.GetFields(BindingFlags.Public | BindingFlags.Instance)
                    .Where(f => !f.IsInitOnly && (f.FieldType.IsPrimitive || f.FieldType.IsEnum || f.FieldType == typeof(string)));
        }

        public static string Escape(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n"); }

        public static string Unescape(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length) { i++; sb.Append(s[i] == 'n' ? '\n' : s[i]); }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }

        public static string Write(object o)
        {
            var lines = new List<string>();
            foreach (var f in Fields(o.GetType()))
            {
                object v = f.GetValue(o);
                string s = v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
                lines.Add(f.Name + "=" + Escape(s));
            }
            return string.Join("\r\n", lines);
        }

        public static void Set(object o, string name, string value)
        {
            var f = Fields(o.GetType()).FirstOrDefault(x => x.Name == name);
            if (f == null) return;
            try
            {
                object v;
                if (f.FieldType == typeof(string)) v = value;
                else if (f.FieldType.IsEnum) v = Enum.Parse(f.FieldType, value);
                else v = Convert.ChangeType(value, f.FieldType, CultureInfo.InvariantCulture);
                f.SetValue(o, v);
            }
            catch { }
        }

        public static void Read(object o, IEnumerable<string> lines)
        {
            foreach (var raw in lines)
            {
                var line = raw.TrimEnd('\r');
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                Set(o, line.Substring(0, eq), Unescape(line.Substring(eq + 1)));
            }
        }
    }

    public sealed class Histogram
    {
        public readonly int[] R = new int[256], G = new int[256], B = new int[256], L = new int[256];
        public int Total;
        public int ClippedDark, ClippedBright;     // pixels at pure black / pure white in all channels

        public int Percentile(int[] h, double p)
        {
            long target = (long)(Total * p), acc = 0;
            for (int i = 0; i < 256; i++) { acc += h[i]; if (acc >= target) return i; }
            return 255;
        }

        public double Mean(int[] h)
        {
            double s = 0; long n = 0;
            for (int i = 0; i < 256; i++) { s += (double)h[i] * i; n += h[i]; }
            return n == 0 ? 0 : s / n;
        }
    }

    /// <summary>The photo editor's work: turning, straightening, cropping, light and colour, sharpening.</summary>
    public static class ImageOps
    {
        // ---------- shape ----------

        static Size Turned(int w, int h, PhotoEdit e) { return e.Turns % 2 == 0 ? new Size(w, h) : new Size(h, w); }

        /// <summary>Size of the photo after the editor's changes.</summary>
        public static Size OutputSize(int w, int h, PhotoEdit e)
        {
            if (e == null) return new Size(w, h);
            var t = Turned(w, h, e);
            return new Size(Math.Max(1, (int)Math.Round(t.Width * e.CropW)), Math.Max(1, (int)Math.Round(t.Height * e.CropH)));
        }

        /// <summary>How much a straightened photo is enlarged so that no empty corners show.</summary>
        public static float CoverScale(float w, float h, float angleDeg)
        {
            double a = Math.Abs(angleDeg) * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
            return (float)Math.Max((w * c + h * s) / w, (w * s + h * c) / h);
        }

        /// <summary>Turns, mirrors, straightens and (when <paramref name="crop"/>) crops. Always returns a new picture.</summary>
        public static Bitmap Geometry(Bitmap src, PhotoEdit e, bool crop = true)
        {
            var t = Turned(src.Width, src.Height, e);
            float cx = crop ? e.CropX : 0, cy = crop ? e.CropY : 0, cw = crop ? e.CropW : 1, ch = crop ? e.CropH : 1;
            int ow = Math.Max(1, (int)Math.Round(t.Width * cw)), oh = Math.Max(1, (int)Math.Round(t.Height * ch));
            var dst = new Bitmap(ow, oh, PixelFormat.Format32bppPArgb);
            dst.SetResolution(96, 96);
            using (var g = Graphics.FromImage(dst))
            {
                g.Clear(Color.Black);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.TranslateTransform(-cx * t.Width, -cy * t.Height);
                g.TranslateTransform(t.Width / 2f, t.Height / 2f);
                if (Math.Abs(e.Angle) > 0.001f)
                {
                    g.RotateTransform(e.Angle);
                    float k = CoverScale(t.Width, t.Height, e.Angle);
                    g.ScaleTransform(k, k);
                }
                if (e.Flip) g.ScaleTransform(-1, 1);
                if (e.Turns % 4 != 0) g.RotateTransform(90 * (e.Turns % 4));
                var pts = new[] { new PointF(-src.Width / 2f, -src.Height / 2f), new PointF(src.Width / 2f, -src.Height / 2f), new PointF(-src.Width / 2f, src.Height / 2f) };
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(src, pts, new RectangleF(0, 0, src.Width, src.Height), GraphicsUnit.Pixel, ia);
                }
            }
            return dst;
        }

        /// <summary>All the editor's changes. Returns a new picture; the source is left as it is.</summary>
        public static Bitmap Apply(Bitmap src, PhotoEdit e)
        {
            Bitmap b = e != null && e.HasGeometry ? Geometry(src, e) : Copy(src);
            if (e != null && e.HasColor) ApplyColor(b, e);
            return b;
        }

        public static Bitmap Copy(Bitmap src)
        {
            var b = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
            b.SetResolution(96, 96);
            using (var g = Graphics.FromImage(b)) { g.CompositingMode = CompositingMode.SourceCopy; g.DrawImage(src, 0, 0, src.Width, src.Height); }
            return b;
        }

        // ---------- light and colour ----------

        static double Smooth(double a, double b, double x)
        {
            double t = Math.Max(0, Math.Min(1, (x - a) / (b - a)));
            return t * t * (3 - 2 * t);
        }

        static void Gains(PhotoEdit e, out double r, out double g, out double b)
        {
            r = 1 + e.Warmth * 0.004; b = 1 - e.Warmth * 0.004;
            g = 1 - e.Tint * 0.003;            // positive tint = more magenta
        }

        /// <summary>The tone curve for one colour channel, as a table from 0..255 to 0..255.</summary>
        public static byte[] ToneTable(PhotoEdit e, double gain)
        {
            var lut = new byte[256];
            double lo = Math.Max(0, Math.Min(250, e.LevelLow)), hi = Math.Max(lo + 5, Math.Min(255, e.LevelHigh));
            double expo = Math.Pow(2, e.Exposure / 50.0);
            double gamma = Math.Pow(2, -e.Brightness / 100.0);
            double k = e.Contrast >= 0 ? 1 + e.Contrast / 100.0 * 1.2 : 1 + e.Contrast / 100.0 * 0.8;
            for (int i = 0; i < 256; i++)
            {
                double v = (i - lo) / (hi - lo);
                v = Math.Max(0, v) * gain * expo;
                // highlights: bring down (or lift) the bright part only, softly rolling off values over white
                if (e.Highlights != 0)
                {
                    double w = Smooth(0.45, 1.0, Math.Min(v, 1.0));
                    if (e.Highlights < 0)
                    {
                        double amt = -e.Highlights / 100.0;
                        if (v > 1) v = 1 + (v - 1) / (1 + amt * 4);       // pull back blown parts
                        v -= amt * 0.28 * w * v;
                    }
                    else v += e.Highlights / 100.0 * 0.25 * w * (1.05 - Math.Min(v, 1));
                }
                if (e.Shadows != 0)
                {
                    double w = 1 - Smooth(0.0, 0.55, Math.Min(v, 1.0));
                    v += e.Shadows / 100.0 * 0.3 * w * (e.Shadows > 0 ? 1 - v * 0.5 : v + 0.05);
                }
                v = Math.Max(0, Math.Min(1, v));
                if (e.Brightness != 0) v = Math.Pow(v, gamma);
                if (e.Contrast != 0)
                {
                    // S-curve around the middle, so blacks and whites do not clip as hard as a straight line
                    double x = v - 0.5;
                    double s = x * k;
                    if (e.Contrast > 0) s = s / (1 + Math.Abs(s) * (k - 1) * 0.6);
                    v = 0.5 + s;
                }
                lut[i] = (byte)Math.Max(0, Math.Min(255, Math.Round(v * 255)));
            }
            return lut;
        }

        public static void ApplyColor(Bitmap bmp, PhotoEdit e)
        {
            double gr, gg, gb;
            Gains(e, out gr, out gg, out gb);
            byte[] lr = ToneTable(e, gr), lg = ToneTable(e, gg), lb = ToneTable(e, gb);
            int w = bmp.Width, h = bmp.Height;
            var rect = new Rectangle(0, 0, w, h);
            var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                var buf = new byte[stride * h];
                Marshal.Copy(data.Scan0, buf, 0, buf.Length);

                double sat = 1 + e.Saturation / 100.0;
                double vig = e.Vignette / 100.0;
                double hx = w / 2.0, hy = h / 2.0, maxd2 = hx * hx + hy * hy;
                Parallel.For(0, h, y =>
                {
                    int row = y * stride;
                    double dy2 = (y - hy) * (y - hy);
                    for (int x = 0; x < w; x++)
                    {
                        int i = row + x * 4;
                        double b = lb[buf[i]], g = lg[buf[i + 1]], r = lr[buf[i + 2]];
                        if (e.Gray || e.Saturation != 0)
                        {
                            double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                            double s = e.Gray ? 0 : sat;
                            r = l + (r - l) * s; g = l + (g - l) * s; b = l + (b - l) * s;
                        }
                        if (e.Vignette != 0)
                        {
                            double d = ((x - hx) * (x - hx) + dy2) / maxd2;
                            double f = 1 + vig * 0.75 * d * d * (vig < 0 ? 1.4 : 1);
                            r *= f; g *= f; b *= f;
                        }
                        buf[i] = Clamp(b); buf[i + 1] = Clamp(g); buf[i + 2] = Clamp(r);
                    }
                });

                if (e.Sharpness > 0) Sharpen(buf, w, h, stride, e.Sharpness / 100.0 * 1.6, Math.Max(1, (int)Math.Round(Math.Min(w, h) / 1400.0)));
                Marshal.Copy(buf, 0, data.Scan0, buf.Length);
            }
            finally { bmp.UnlockBits(data); }
        }

        static byte Clamp(double v) { return v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)(v + 0.5); }

        /// <summary>Unsharp mask: adds back the difference from a blurred copy.</summary>
        static void Sharpen(byte[] buf, int w, int h, int stride, double amount, int radius)
        {
            var blur = (byte[])buf.Clone();
            var tmp = new byte[buf.Length];
            BoxBlur(blur, tmp, w, h, stride, radius);
            BoxBlur(blur, tmp, w, h, stride, radius);
            Parallel.For(0, h, y =>
            {
                int row = y * stride;
                for (int x = 0; x < w; x++)
                {
                    int i = row + x * 4;
                    for (int c = 0; c < 3; c++)
                    {
                        double v = buf[i + c] + amount * (buf[i + c] - blur[i + c]);
                        buf[i + c] = Clamp(v);
                    }
                }
            });
        }

        static void BoxBlur(byte[] a, byte[] tmp, int w, int h, int stride, int r)
        {
            int n = 2 * r + 1;
            // across
            Parallel.For(0, h, y =>
            {
                int row = y * stride;
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int k = -r; k <= r; k++) sum += a[row + Math.Max(0, Math.Min(w - 1, k)) * 4 + c];
                    for (int x = 0; x < w; x++)
                    {
                        tmp[row + x * 4 + c] = (byte)(sum / n);
                        int add = Math.Min(w - 1, x + r + 1), sub = Math.Max(0, x - r);
                        sum += a[row + add * 4 + c] - a[row + sub * 4 + c];
                    }
                }
            });
            // down
            Parallel.For(0, w, x =>
            {
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int k = -r; k <= r; k++) sum += tmp[Math.Max(0, Math.Min(h - 1, k)) * stride + x * 4 + c];
                    for (int y = 0; y < h; y++)
                    {
                        a[y * stride + x * 4 + c] = (byte)(sum / n);
                        int add = Math.Min(h - 1, y + r + 1), sub = Math.Max(0, y - r);
                        sum += tmp[add * stride + x * 4 + c] - tmp[sub * stride + x * 4 + c];
                    }
                }
            });
        }

        // ---------- looking at a photo ----------

        public static Histogram Measure(Bitmap bmp)
        {
            var hst = new Histogram();
            int w = bmp.Width, h = bmp.Height;
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                var buf = new byte[stride * h];
                Marshal.Copy(data.Scan0, buf, 0, buf.Length);
                int step = Math.Max(1, (int)Math.Sqrt((double)w * h / 600000));
                for (int y = 0; y < h; y += step)
                    for (int x = 0; x < w; x += step)
                    {
                        int i = y * stride + x * 4;
                        int b = buf[i], g = buf[i + 1], r = buf[i + 2];
                        hst.R[r]++; hst.G[g]++; hst.B[b]++;
                        int l = (int)(0.2126 * r + 0.7152 * g + 0.0722 * b + 0.5);
                        hst.L[Math.Min(255, l)]++;
                        if (r <= 1 && g <= 1 && b <= 1) hst.ClippedDark++;
                        if (r >= 254 && g >= 254 && b >= 254) hst.ClippedBright++;
                        hst.Total++;
                    }
            }
            finally { bmp.UnlockBits(data); }
            return hst;
        }

        /// <summary>Stretches the light so the darkest and brightest parts reach black and white.</summary>
        public static void AutoLight(Bitmap preview, PhotoEdit e)
        {
            var probe = e.Clone(); probe.ResetColor(); probe.Warmth = e.Warmth; probe.Tint = e.Tint;
            using (var b = Copy(preview))
            {
                ApplyColor(b, probe);
                var h = Measure(b);
                int lo = h.Percentile(h.L, 0.004), hi = h.Percentile(h.L, 0.996);
                if (hi - lo < 40) { lo = Math.Max(0, lo - 20); hi = Math.Min(255, hi + 20); }
                e.LevelLow = Math.Max(0, Math.Min(80, lo));
                e.LevelHigh = Math.Min(255, Math.Max(170, hi));
                double mid = h.Mean(h.L);
                double stretched = (mid - e.LevelLow) / Math.Max(1, e.LevelHigh - e.LevelLow) * 255;
                // a gentle lift for dark photos, a gentle pull for bright ones
                e.Brightness = (int)Math.Max(-40, Math.Min(40, (118 - stretched) * 0.5));
                if (e.Contrast == 0) e.Contrast = 8;
            }
        }

        /// <summary>Makes the average colour neutral grey (good for photos taken under yellow or blue light).</summary>
        public static void AutoWhite(Bitmap preview, PhotoEdit e)
        {
            var h = Measure(preview);
            double r = h.Mean(h.R), g = h.Mean(h.G), b = h.Mean(h.B);
            if (r < 1 || b < 1 || g < 1) return;
            double a = (b - r) / (r + b);                 // r*(1+a) = b*(1-a)
            e.Warmth = (int)Math.Max(-100, Math.Min(100, Math.Round(a / 0.004)));
            double rb = r * (1 + e.Warmth * 0.004);
            double t = (1 - rb / g) / 0.003;
            e.Tint = (int)Math.Max(-100, Math.Min(100, Math.Round(t)));
        }

        // ---------- photo details ----------

        public static List<string> Details(System.Drawing.Image img)
        {
            var list = new List<string>();
            Func<int, string> str = id =>
            {
                try { var p = img.GetPropertyItem(id); return Encoding.ASCII.GetString(p.Value).TrimEnd('\0', ' '); } catch { return null; }
            };
            Func<int, double?> rat = id =>
            {
                try
                {
                    var p = img.GetPropertyItem(id);
                    uint n = BitConverter.ToUInt32(p.Value, 0), d = BitConverter.ToUInt32(p.Value, 4);
                    return d == 0 ? (double?)null : (double)n / d;
                }
                catch { return null; }
            };
            Func<int, int?> shrt = id =>
            {
                try { var p = img.GetPropertyItem(id); return p.Value.Length >= 2 ? BitConverter.ToUInt16(p.Value, 0) : (int?)null; } catch { return null; }
            };
            var ids = img.PropertyIdList;
            string make = ids.Contains(0x010F) ? str(0x010F) : null, model = ids.Contains(0x0110) ? str(0x0110) : null;
            if (!string.IsNullOrEmpty(model)) list.Add("Camera: " + (make != null && !model.StartsWith(make.Split(' ')[0], StringComparison.OrdinalIgnoreCase) ? make + " " : "") + model);
            var bits = new List<string>();
            if (ids.Contains(0x829A)) { var t = rat(0x829A); if (t.HasValue && t > 0) bits.Add(t >= 0.5 ? t.Value.ToString("0.#") + " s" : "1/" + Math.Round(1 / t.Value) + " s"); }
            if (ids.Contains(0x829D)) { var f = rat(0x829D); if (f.HasValue) bits.Add("f/" + f.Value.ToString("0.#", CultureInfo.InvariantCulture)); }
            if (ids.Contains(0x8827)) { var iso = shrt(0x8827); if (iso.HasValue) bits.Add("ISO " + iso.Value); }
            if (ids.Contains(0x920A)) { var fl = rat(0x920A); if (fl.HasValue) bits.Add(fl.Value.ToString("0", CultureInfo.InvariantCulture) + " mm"); }
            if (bits.Count > 0) list.Add(string.Join("   ", bits));
            if (ids.Contains(0x9003)) { var dt = str(0x9003); if (!string.IsNullOrEmpty(dt)) list.Add("Taken: " + dt.Replace(':', '-').Substring(0, Math.Min(10, dt.Length)) + (dt.Length > 11 ? " " + dt.Substring(11).Replace('-', ':') : "")); }
            return list;
        }
    }
}
