using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ElhattabXRay
{
    /// <summary>Display adjustments. They never change the saved X-ray file; they are stored with the image and applied when shown.</summary>
    public static class ImageOps
    {
        static GrayImage lastSrc, lastOut; static int lastStyle = -99, lastExtra = -1, lastFilter = -1, lastSharp = -1; static double lastScale;
        static readonly object cacheLock = new object();
        static int lastVer = -1;

        /// <summary>The X-ray with its style (Original / Natural / Crisp) applied. The last result is kept, so moving a slider is quick.</summary>
        public static GrayImage Styled(GrayImage src, int style, double scale = 1.0, int filter = 0, int sharpen = 0)
        {
            if (scale != 1.0) return Enhance.Apply(src, style, scale, filter, sharpen);     // previews: not cached here
            lock (cacheLock)
                if (ReferenceEquals(src, lastSrc) && style == lastStyle && scale == lastScale && lastExtra == Enhance.Extra && lastFilter == filter && lastSharp == sharpen && lastVer == Enhance.ModelVersion) return lastOut;
            var o = Enhance.Apply(src, style, scale, filter, sharpen);
            lock (cacheLock) { lastSrc = src; lastStyle = style; lastExtra = Enhance.Extra; lastFilter = filter; lastSharp = sharpen; lastScale = scale; lastOut = o; lastVer = Enhance.ModelVersion; }
            return o;
        }

        public static int StyleOf(XImage a)
        {
            if (a.Style >= 0) return a.Style;                                     // the look chosen for this X-ray
            if (Settings.DefaultStyleNow == Settings.OriginalStyle || Settings.DefaultStyleNow == Settings.KpStyle) return Settings.DefaultStyleNow;   // his chosen look for every X-ray (KP by default), unless he picks another for one
            int s = Assistant.StyleFor(a); return s >= 0 ? s : Settings.DefaultStyleNow;
        }

        public static GrayImage Render(GrayImage src, XImage a, double scale = 1.0)
        {
            if (a.Filter == 3) return Orient(ElhattabXRay.Density.Map(src), a.Rotation, a.FlipH);      // D1–D5 map: true densities, no adjustments
            int st = StyleOf(a);
            GrayImage styled;
            // KP: KP Dental's look learned from KP's own pictures, at full detail. (Its saved "-zoom" copy is only
            // 300 pixels wide, so blown up to the X-ray's size it was blurry; it is no longer used for viewing.)
            // 2.81: at full size the KP style is made by KP Dental's own library (identical to KP's HD view) when it is on this PC.
            styled = st == Settings.KpStyle && scale == 1.0 && a.Filter != 1 ? KpHd.For(a, src) : null;
            if (styled != null && a.Sharpen > 0) { var m = styled.Mask; styled = Sharpen(styled, a.Sharpen); styled.Mask = m; }
            if (styled == null) styled = Styled(src, st, scale, a.Filter == 1 ? 1 : 0, a.Sharpen);
            var g = Adjust(styled, a.Brightness, a.Contrast, a.Gamma, a.Invert);
            if (styled.Mask != null) for (int i = 0; i < g.Px.Length; i++) if (styled.Mask[i]) g.Px[i] = 0;
            return Orient(g, a.Rotation, a.FlipH);
        }

        static string kpPath; static GrayImage kpFull;
        /// <summary>KP's own processed copy of this X-ray ("-zoom.png"), enlarged to the X-ray's size. null when KP has none.</summary>
        public static bool HasKpCopy(XImage a) { return KpTeacher.ZoomOf(a) != null; }
        static GrayImage KpCopy(XImage a, GrayImage src, double scale)
        {
            string z = KpTeacher.ZoomOf(a); if (z == null) return null;
            int w, h = src.H;
            w = src.W;
            lock (cacheLock) if (kpPath == z + "|" + w + "x" + h && kpFull != null) return kpFull;
            try
            {
                using (var b = new Bitmap(z))
                using (var big = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(big)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality; g.DrawImage(b, new Rectangle(0, 0, w, h)); }
                    var o = new GrayImage(w, h) { Mask = src.Mask };
                    var d = big.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                    try
                    {
                        var buf = new byte[d.Stride * h];
                        System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, buf.Length);
                        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) o.Px[y * w + x] = buf[y * d.Stride + x * 3 + 1];
                    }
                    finally { big.UnlockBits(d); }
                    lock (cacheLock) { kpPath = z + "|" + w + "x" + h; kpFull = o; }
                    return o;
                }
            }
            catch (Exception ex) { Log.Write("KP copy could not be read", ex); return null; }
        }

        public static GrayImage Adjust(GrayImage src, int brightness, int contrast, int gamma, bool invert)
        {
            var lut = new byte[256];
            double cf = contrast >= 0 ? 1 + contrast / 25.0 : 1 + contrast / 100.0;     // up to 5x / down to 0
            double bo = brightness / 200.0;
            double ge = 100.0 / Math.Max(10, gamma);
            for (int i = 0; i < 256; i++)
            {
                double v = i / 255.0;
                v = (v - 0.5) * cf + 0.5 + bo;
                if (v < 0) v = 0; else if (v > 1) v = 1;
                v = Math.Pow(v, ge);
                int o = (int)Math.Round(v * 255);
                lut[i] = (byte)(invert ? 255 - o : o);
            }
            var g = new GrayImage(src.W, src.H);
            for (int i = 0; i < src.Px.Length; i++) g.Px[i] = lut[src.Px[i]];
            return g;
        }

        public static GrayImage Sharpen(GrayImage s, int level)
        {
            double amt = 0.6 * level;
            int w = s.W, h = s.H;
            var g = new GrayImage(w, h);
            Buffer.BlockCopy(s.Px, 0, g.Px, 0, s.Px.Length);
            for (int y = 1; y < h - 1; y++)
            {
                int r = y * w;
                for (int x = 1; x < w - 1; x++)
                {
                    int i = r + x;
                    int sum = s.Px[i - w - 1] + s.Px[i - w] + s.Px[i - w + 1] + s.Px[i - 1] + s.Px[i] + s.Px[i + 1] + s.Px[i + w - 1] + s.Px[i + w] + s.Px[i + w + 1];
                    double v = s.Px[i] + amt * (s.Px[i] - sum / 9.0);
                    g.Px[i] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
                }
            }
            return g;
        }

        /// <summary>Rotates clockwise by 0/90/180/270, then mirrors left-right if asked.</summary>
        public static GrayImage Orient(GrayImage s, int rotation, bool flip)
        {
            rotation = Settings.Norm(rotation);
            if (rotation == 0 && !flip) return s;
            int w = s.W, h = s.H;
            bool swap = rotation == 90 || rotation == 270;
            var g = new GrayImage(swap ? h : w, swap ? w : h);
            int nw = g.W, nh = g.H;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int nx, ny;
                    switch (rotation)
                    {
                        case 90: nx = h - 1 - y; ny = x; break;
                        case 180: nx = w - 1 - x; ny = h - 1 - y; break;
                        case 270: nx = y; ny = w - 1 - x; break;
                        default: nx = x; ny = y; break;
                    }
                    if (flip) nx = nw - 1 - nx;
                    g.Px[ny * nw + nx] = s.Px[y * w + x];
                }
            return g;
        }

        public static GrayImage Downscale(GrayImage s, int maxSide)
        {
            int big = Math.Max(s.W, s.H);
            if (big <= maxSide) return s;
            int f = (int)Math.Ceiling(big / (double)maxSide);
            int w = s.W / f, h = s.H / f;
            if (w < 1) w = 1; if (h < 1) h = 1;
            var g = new GrayImage(w, h);
            if (s.F != null)
            {
                g.F = new float[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        float sum = 0;
                        for (int yy = 0; yy < f; yy++) { int r = (y * f + yy) * s.W + x * f; for (int xx = 0; xx < f; xx++) sum += s.F[r + xx]; }
                        g.F[y * w + x] = sum / (f * f);
                    }
            }
            if (s.Mask != null) { g.Mask = new bool[w * h]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) g.Mask[y * w + x] = s.Mask[(y * f) * s.W + x * f]; }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int sum = 0;
                    for (int yy = 0; yy < f; yy++)
                    {
                        int r = (y * f + yy) * s.W + x * f;
                        for (int xx = 0; xx < f; xx++) sum += s.Px[r + xx];
                    }
                    g.Px[y * w + x] = (byte)(sum / (f * f));
                }
            return g;
        }

        /// <summary>Colour view: densities from dark blue (soft tissue) through green and yellow to red/white (metal, enamel).</summary>
        public static Color Density(int i)
        {
            double t = i / 255.0;
            // "turbo"-style colour scale (Google, Apache 2.0 polynomial approximation)
            double r = 0.13572138 + t * (4.61539260 + t * (-42.66032258 + t * (132.13108234 + t * (-152.94239396 + t * 59.28637943))));
            double gg = 0.09140261 + t * (2.19418839 + t * (4.84296658 + t * (-14.18503333 + t * (4.27729857 + t * 2.82956604))));
            double b = 0.10667330 + t * (12.64194608 + t * (-60.58204836 + t * (110.36276771 + t * (-89.90310912 + t * 27.34824973))));
            Func<double, int> c = v => (int)Math.Max(0, Math.Min(255, v * 255));
            if (i == 0) return Color.Black;
            return Color.FromArgb(c(r), c(gg), c(b));
        }

        public static Bitmap ToBitmap(GrayImage g, bool colour = false) { return ToBitmap(g, colour ? 2 : 0); }

        /// <param name="filter">2 = colour densities, 3 = D1–D5 map, otherwise grey</param>
        public static Bitmap ToBitmap(GrayImage g, int filter)
        {
            var bmp = new Bitmap(g.W, g.H, PixelFormat.Format8bppIndexed);
            var pal = bmp.Palette;
            for (int i = 0; i < 256; i++) pal.Entries[i] = filter == 2 ? Density(i) : filter == 3 ? ElhattabXRay.Density.MapColor(i) : Color.FromArgb(i, i, i);
            bmp.Palette = pal;
            var bd = bmp.LockBits(new Rectangle(0, 0, g.W, g.H), ImageLockMode.WriteOnly, PixelFormat.Format8bppIndexed);
            try
            {
                for (int y = 0; y < g.H; y++) Marshal.Copy(g.Px, y * g.W, bd.Scan0 + y * bd.Stride, g.W);
            }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }

        /// <summary>24-bit copy, for saving as JPEG, the clipboard and printing.</summary>
        public static Bitmap ToRgb(GrayImage g, bool colour = false) { return ToRgb(g, colour ? 2 : 0); }
        public static Bitmap ToRgb(GrayImage g, int filter)
        {
            using (var b8 = ToBitmap(g, filter))
            {
                var rgb = new Bitmap(g.W, g.H, PixelFormat.Format24bppRgb);
                using (var gr = Graphics.FromImage(rgb)) gr.DrawImage(b8, 0, 0, g.W, g.H);
                return rgb;
            }
        }
    }
}
