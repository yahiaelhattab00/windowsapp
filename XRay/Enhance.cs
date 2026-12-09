using System;
using System.Collections.Generic;

namespace ElhattabXRay
{
    /// <summary>Makes sensor X-rays clear and sharp, the way KP Dental shows them:
    /// mid-tone curve and two-scale edge sharpening (tuned against Victor Ray). Display only: files are never changed.
    /// Styles: 0 Original (as taken), 1 Natural, 2 Crisp.</summary>
    public static class Enhance
    {
        /// <summary>Extra sharpening 0–5 from Settings (on top of the style).</summary>
        public static int Extra;
        public static readonly string[] StyleNames = { "Original", "Natural", "Crisp" };

        // Tuned against Victor Ray's picture of the same KP X-ray (tone and detail matched band by band):
        // a darker mid-tone curve, then a wide and a fine unsharp mask, then the levels stretched again.
        static readonly double[] Gam = { 1.4, 1.6, 1.8 };
        static readonly int[] WideR = { 0, 12, 12 }, FineR = { 0, 3, 3 };
        static readonly float[] WideK = { 0f, 1.5f, 2.5f }, FineK = { 0f, 0.5f, 1.2f };

        /// <param name="scale">size of this image compared with the full X-ray (previews are smaller)</param>
        public static GrayImage Apply(GrayImage g, int style, double scale = 1.0)
        {
            style = Math.Max(0, Math.Min(2, style));
            int w = g.W, h = g.H, n = w * h;
            var f = new float[n];
            var lut = new float[256];
            for (int i = 0; i < 256; i++) lut[i] = (float)Math.Pow(i / 255.0, Gam[style]);
            for (int i = 0; i < n; i++) f[i] = lut[g.Px[i]];

            // fill the masked corners with the middle grey so they don't disturb the sharpening around them
            if (g.Mask != null)
            {
                var vals = new List<float>();
                for (int i = 0; i < n; i += 7) if (!g.Mask[i]) vals.Add(f[i]);
                vals.Sort();
                float mid = vals.Count > 0 ? vals[vals.Count / 2] : 0.5f;
                for (int i = 0; i < n; i++) if (g.Mask[i]) f[i] = mid;
            }

            foreach (var pass in new[] { new { r = WideR[style], k = WideK[style] }, new { r = 3, k = FineK[style] + 0.3f * Math.Max(0, Math.Min(5, Extra)) } })
            {
                if (pass.k <= 0) continue;
                int r = Math.Max(1, (int)Math.Round(pass.r * scale));
                var b = Blur(f, w, h, r);
                for (int i = 0; i < n; i++) f[i] += pass.k * (f[i] - b[i]);
            }

            // stretch between the 0.5% and 99.8% levels of the picture
            var sample = new List<float>();
            for (int i = 0; i < n; i += 5) if (g.Mask == null || !g.Mask[i]) sample.Add(f[i]);
            sample.Sort();
            float lo = sample.Count > 0 ? sample[(int)(sample.Count * 0.005)] : 0, hi = sample.Count > 0 ? sample[Math.Min(sample.Count - 1, (int)(sample.Count * 0.998))] : 1;
            if (hi <= lo) hi = lo + 1e-3f;
            float k2 = 255f / (hi - lo);
            var o = new GrayImage(w, h) { Mask = g.Mask };
            for (int i = 0; i < n; i++)
            {
                int x = (int)((f[i] - lo) * k2 + 0.5f);
                o.Px[i] = (byte)(x < 0 ? 0 : x > 255 ? 255 : x);
            }
            if (g.Mask != null) for (int i = 0; i < n; i++) if (g.Mask[i]) o.Px[i] = 0;
            return o;
        }

        static byte[] ToBytes(float[] f)
        {
            var b = new byte[f.Length];
            for (int i = 0; i < f.Length; i++) { int x = (int)(f[i] * 255 + 0.5f); b[i] = (byte)(x < 0 ? 0 : x > 255 ? 255 : x); }
            return b;
        }

        /// <summary>Gaussian-like blur: three box blurs of radius r, edges clamped.</summary>
        public static float[] Blur(float[] src, int w, int h, int r)
        {
            var a = (float[])src.Clone();
            var t = new float[a.Length];
            for (int pass = 0; pass < 3; pass++) { BoxH(a, t, w, h, r); BoxV(t, a, w, h, r); }
            return a;
        }

        static void BoxH(float[] s, float[] d, int w, int h, int r)
        {
            float inv = 1f / (2 * r + 1);
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                float sum = 0;
                for (int i = -r; i <= r; i++) sum += s[row + Clamp(i, w)];
                for (int x = 0; x < w; x++)
                {
                    d[row + x] = sum * inv;
                    sum += s[row + Clamp(x + r + 1, w)] - s[row + Clamp(x - r, w)];
                }
            }
        }

        static void BoxV(float[] s, float[] d, int w, int h, int r)
        {
            float inv = 1f / (2 * r + 1);
            for (int x = 0; x < w; x++)
            {
                float sum = 0;
                for (int i = -r; i <= r; i++) sum += s[Clamp(i, h) * w + x];
                for (int y = 0; y < h; y++)
                {
                    d[y * w + x] = sum * inv;
                    sum += s[Clamp(y + r + 1, h) * w + x] - s[Clamp(y - r, h) * w + x];
                }
            }
        }

        static int Clamp(int i, int n) { return i < 0 ? 0 : i >= n ? n - 1 : i; }

        /// <summary>Contrast-limited adaptive histogram equalisation (tiles x tiles grid, clip limit as in OpenCV).</summary>
        public static byte[] Clahe(byte[] src, int w, int h, int tiles, double clip)
        {
            int tw = (w + tiles - 1) / tiles, th = (h + tiles - 1) / tiles;
            var maps = new byte[tiles, tiles][];
            for (int ty = 0; ty < tiles; ty++)
                for (int tx = 0; tx < tiles; tx++)
                {
                    int x0 = tx * tw, y0 = ty * th, x1 = Math.Min(w, x0 + tw), y1 = Math.Min(h, y0 + th);
                    var hist = new int[256];
                    int count = 0;
                    for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) { hist[src[y * w + x]]++; count++; }
                    var map = new byte[256];
                    if (count == 0) { for (int i = 0; i < 256; i++) map[i] = (byte)i; maps[ty, tx] = map; continue; }
                    int limit = Math.Max(1, (int)(clip * count / 256));
                    int excess = 0;
                    for (int i = 0; i < 256; i++) if (hist[i] > limit) { excess += hist[i] - limit; hist[i] = limit; }
                    int add = excess / 256, rest = excess % 256;
                    for (int i = 0; i < 256; i++) hist[i] += add;
                    if (rest > 0) { int step = Math.Max(1, 256 / rest); for (int i = 0; i < 256 && rest > 0; i += step, rest--) hist[i]++; }
                    float sc = 255f / count; int cum = 0;
                    for (int i = 0; i < 256; i++) { cum += hist[i]; int v = (int)(cum * sc + 0.5f); map[i] = (byte)(v > 255 ? 255 : v); }
                    maps[ty, tx] = map;
                }
            var dst = new byte[w * h];
            for (int y = 0; y < h; y++)
            {
                float gy = (y + 0.5f) / th - 0.5f;
                int ty0 = (int)Math.Floor(gy); float fy = gy - ty0; int ty1 = ty0 + 1;
                if (ty0 < 0) { ty0 = 0; fy = 0; } if (ty1 >= tiles) ty1 = tiles - 1; if (ty0 >= tiles) ty0 = tiles - 1;
                for (int x = 0; x < w; x++)
                {
                    float gx = (x + 0.5f) / tw - 0.5f;
                    int tx0 = (int)Math.Floor(gx); float fx = gx - tx0; int tx1 = tx0 + 1;
                    if (tx0 < 0) { tx0 = 0; fx = 0; } if (tx1 >= tiles) tx1 = tiles - 1; if (tx0 >= tiles) tx0 = tiles - 1;
                    byte v = src[y * w + x];
                    float a = maps[ty0, tx0][v] * (1 - fx) + maps[ty0, tx1][v] * fx;
                    float b = maps[ty1, tx0][v] * (1 - fx) + maps[ty1, tx1][v] * fx;
                    dst[y * w + x] = (byte)(a * (1 - fy) + b * fy + 0.5f);
                }
            }
            return dst;
        }
    }
}
