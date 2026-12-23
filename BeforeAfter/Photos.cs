using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ElhattabBeforeAfter
{
    /// <summary>Keeps an untouched copy of every photo that was added (so moving the original can't break a project), opens them the right way up,
    /// and cuts out the square that shows in the design.</summary>
    public static class PhotoStore
    {
        public static string Folder = Path.Combine(AppData.Dir, "photos");
        public static readonly string[] Types = { ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".heic", ".webp", ".cr2", ".cr3", ".nef", ".arw", ".dng" };
        public static bool IsPhoto(string f) { return Types.Contains(Path.GetExtension(f).ToLowerInvariant()); }
        static readonly Dictionary<string, BitmapSource> _cache = new Dictionary<string, BitmapSource>();
        static readonly List<string> _order = new List<string>();
        static readonly Dictionary<string, Size> _sizes = new Dictionary<string, Size>();
        static readonly object _lock = new object();

        public static string PathOf(string id) { return Path.Combine(Folder, id); }

        /// <summary>Copies the photo in and returns its id. Throws if Windows can't open it as a picture.</summary>
        public static string Import(string file)
        {
            var data = File.ReadAllBytes(file);
            string id; using (var sha = SHA1.Create()) id = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant() + Path.GetExtension(file).ToLowerInvariant();
            Directory.CreateDirectory(Folder);
            string to = PathOf(id); bool had = File.Exists(to);
            if (!had) File.WriteAllBytes(to, data);
            try { Load(id, 400); } catch { if (!had) try { File.Delete(to); } catch { } throw; }
            return id;
        }

        public static void Add(string id, Stream s)
        {
            Directory.CreateDirectory(Folder); string to = PathOf(id);
            if (File.Exists(to)) return;
            using (var f = File.Create(to + ".tmp")) s.CopyTo(f);
            File.Move(to + ".tmp", to);
        }

        /// <summary>Size of the photo the right way up.</summary>
        public static Size SizeOf(string id)
        {
            lock (_lock) { Size s; if (_sizes.TryGetValue(id, out s)) return s; }
            Load(id, 400);
            lock (_lock) return _sizes[id];
        }

        /// <summary>The photo, the right way up, with its longer side no more than about max.</summary>
        public static BitmapSource Load(string id, int max)
        {
            string key = id + "@" + max;
            lock (_lock) { BitmapSource b; if (_cache.TryGetValue(key, out b)) { _order.Remove(key); _order.Add(key); return b; } }
            int w, h, orient = 1;
            using (var fs = File.OpenRead(PathOf(id)))
            {
                var f = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                w = f.PixelWidth; h = f.PixelHeight;
                try
                {
                    var md = f.Metadata as BitmapMetadata;
                    if (md != null && md.ContainsQuery("System.Photo.Orientation")) orient = Convert.ToInt32(md.GetQuery("System.Photo.Orientation"));
                }
                catch { }
            }
            BitmapSource src;
            using (var fs = File.OpenRead(PathOf(id)))
            {
                var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; bi.StreamSource = fs;
                if (Math.Max(w, h) > max) { if (w >= h) bi.DecodePixelWidth = max; else bi.DecodePixelHeight = max; }
                bi.EndInit(); src = bi;
            }
            if (orient > 1 && orient <= 8)
            {
                var g = new TransformGroup();
                if (orient == 2 || orient == 4 || orient == 5 || orient == 7) g.Children.Add(new ScaleTransform(orient == 4 ? 1 : -1, orient == 4 ? -1 : 1));
                if (orient == 3) g.Children.Add(new RotateTransform(180));
                if (orient == 6 || orient == 7) g.Children.Add(new RotateTransform(90));
                if (orient == 8 || orient == 5) g.Children.Add(new RotateTransform(270));
                src = new TransformedBitmap(src, g);
            }
            src = new FormatConvertedBitmap(src, PixelFormats.Pbgra32, null, 0);
            src = new CachedBitmap(src, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);   // same thread-free copy at 96 dpi
            int stride = src.PixelWidth * 4; var px = new byte[stride * src.PixelHeight]; src.CopyPixels(px, stride, 0);
            var done = BitmapSource.Create(src.PixelWidth, src.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, px, stride); done.Freeze();
            lock (_lock)
            {
                _sizes[id] = orient >= 5 ? new Size(h, w) : new Size(w, h);
                _cache[key] = done; _order.Remove(key); _order.Add(key);
                while (_order.Count > 12) { _cache.Remove(_order[0]); _order.RemoveAt(0); }
            }
            return done;
        }

        /// <summary>Smallest zoom: the whole photo fits in the square.</summary>
        public static double WholeZoom(Photo p) { var s = SizeOf(p.Id); return Math.Min(s.Width, s.Height) / Math.Max(s.Width, s.Height); }

        /// <summary>Keeps the zoom and position sensible: no empty edges unless the photo is zoomed out past the square.</summary>
        public static void Tidy(Photo p)
        {
            if (!p.Has) return;
            var s = SizeOf(p.Id); double min = Math.Min(s.Width, s.Height);
            p.Zoom = Math.Max(WholeZoom(p) * .9, Math.Min(12, p.Zoom));
            double a = p.Angle * Math.PI / 180, r = min / p.Zoom / 2 * (Math.Abs(Math.Cos(a)) + Math.Abs(Math.Sin(a)));
            p.Cx = 2 * r >= s.Width ? .5 : Math.Max(r / s.Width, Math.Min(1 - r / s.Width, p.Cx));
            p.Cy = 2 * r >= s.Height ? .5 : Math.Max(r / s.Height, Math.Min(1 - r / s.Height, p.Cy));
        }

        /// <summary>Moves the photo by a distance on the square (side = 1).</summary>
        public static void Move(Photo p, double dx, double dy)
        {
            var s = SizeOf(p.Id); double min = Math.Min(s.Width, s.Height), a = -(p.Turns * 90 + p.Angle) * Math.PI / 180;
            double x = dx * Math.Cos(a) - dy * Math.Sin(a), y = dx * Math.Sin(a) + dy * Math.Cos(a);
            if (p.FlipH) x = -x; if (p.FlipV) y = -y;
            p.Cx -= x * min / p.Zoom / s.Width; p.Cy -= y * min / p.Zoom / s.Height;
            Tidy(p);
        }

        /// <summary>The square that shows in the design, px by px.</summary>
        public static BitmapSource Square(Photo p, int px)
        {
            var s = SizeOf(p.Id); double min = Math.Min(s.Width, s.Height), k = px / min * p.Zoom;
            int want = (int)Math.Min(8000, Math.Max(400, Math.Max(s.Width, s.Height) * k * 1.05));
            want = want <= 1200 ? 1200 : want <= 2400 ? 2400 : want <= 4200 ? 4200 : 8000;     // few sizes, so the cache helps
            var img = Load(p.Id, want);
            var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
            using (var dc = v.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(11, 18, 14)), null, new Rect(0, 0, px, px));
                dc.PushTransform(new TranslateTransform(px / 2.0, px / 2.0));
                dc.PushTransform(new RotateTransform(p.Turns * 90 + p.Angle));
                dc.PushTransform(new ScaleTransform(p.FlipH ? -k : k, p.FlipV ? -k : k));
                dc.DrawImage(img, new Rect(-p.Cx * s.Width, -p.Cy * s.Height, s.Width, s.Height));
            }
            var rt = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32); rt.Render(v);
            if (p.Bright == 0 && p.Contrast == 0 && p.Warm == 0) { rt.Freeze(); return rt; }
            var d = new byte[px * px * 4]; rt.CopyPixels(d, px * 4, 0); Light(d, px * 4, p);
            var o = BitmapSource.Create(px, px, 96, 96, PixelFormats.Pbgra32, null, d, px * 4); o.Freeze(); return o;
        }

        /// <summary>Brightness, contrast and warmth of the whole square.</summary>
        static void Light(byte[] d, int stride, Photo p)
        {
            var lut = new byte[3][]; double g = Math.Pow(2, -p.Bright / 100.0), c = 1 + p.Contrast / 100.0 * .8;
            for (int ch = 0; ch < 3; ch++)
            {
                lut[ch] = new byte[256]; double w = ch == 0 ? 1 - p.Warm / 100 * .18 : ch == 2 ? 1 + p.Warm / 100 * .14 : 1;
                for (int i = 0; i < 256; i++) { double v = Math.Pow(i / 255.0, g) * w; v = (v - .5) * c + .5; lut[ch][i] = (byte)Math.Max(0, Math.Min(255, Math.Round(v * 255))); }
            }
            Parallel.For(0, d.Length / stride, y => { for (int i = y * stride, e = i + stride; i < e; i += 4) { d[i] = lut[0][d[i]]; d[i + 1] = lut[1][d[i + 1]]; d[i + 2] = lut[2][d[i + 2]]; } });
        }

        /// <summary>Removes stored photos that no project draft uses and that are over 60 days old.</summary>
        public static void Clean(Doc keep)
        {
            try
            {
                var used = new HashSet<string>(keep.Cases.SelectMany(c => new[] { c.Before.Id, c.After.Id }));
                foreach (var f in Directory.GetFiles(Folder)) if (!used.Contains(Path.GetFileName(f)) && File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-60)) File.Delete(f);
            }
            catch { }
        }
    }
}
