using System;

namespace ElhattabXRay
{
    /// <summary>Which way the crowns point on a new X-ray, as the sensor gives it.
    /// On this clinic's sensor the crowns are always on the right (teeth lying across the picture)
    /// or at the bottom (teeth standing up). Teeth make long edges along their length, so the
    /// direction of the strongest edges tells the two apart. When it isn't clear it says so,
    /// and the X-ray is left as taken (like Victor Ray). Tested on the clinic's own KP X-rays.</summary>
    public static class CrownFinder
    {
        /// <summary>'R' crowns on the right, 'B' crowns at the bottom, '?' not sure.</summary>
        public static char Find(GrayImage g, out double ratio)
        {
            ratio = 1;
            if (g == null || g.W < 64 || g.H < 64) return '?';
            const int k = 4;
            int w = g.W / k, h = g.H / k, n = g.W * g.H;
            // middle grey for the cut corners
            var hist = new int[256]; int cnt = 0;
            for (int i = 0; i < n; i += 3) if (g.Mask == null || !g.Mask[i]) { hist[g.Px[i]]++; cnt++; }
            int mid = 0; for (int a = 0, acc = 0; a < 256; a++) { acc += hist[a]; if (acc * 2 >= cnt) { mid = a; break; } }
            var s = new float[w * h];
            double sum = 0, sq = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int t = 0;
                    for (int dy = 0; dy < k; dy++)
                    {
                        int row = (y * k + dy) * g.W + x * k;
                        for (int dx = 0; dx < k; dx++) { int i = row + dx; t += (g.Mask != null && g.Mask[i]) ? mid : g.Px[i]; }
                    }
                    float v = t / (float)(k * k * 255);
                    s[y * w + x] = v; sum += v; sq += v * v;
                }
            double mean = sum / (w * h), sd = Math.Sqrt(Math.Max(0, sq / (w * h) - mean * mean));
            if (sd < 0.03) return '?';                                  // blank / not exposed
            for (int p = 0; p < 3; p++) s = Box(s, w, h, 2);            // ≈ gaussian, sigma 2
            double ex = 0, ey = 0;
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    double gx = (s[i - w + 1] + 2 * s[i + 1] + s[i + w + 1]) - (s[i - w - 1] + 2 * s[i - 1] + s[i + w - 1]);
                    double gy = (s[i + w - 1] + 2 * s[i + w] + s[i + w + 1]) - (s[i - w - 1] + 2 * s[i - w] + s[i - w + 1]);
                    ex += gx * gx; ey += gy * gy;
                }
            if (ex <= 0 || ey <= 0) return '?';
            ratio = ey / ex;
            return ratio > 1.5 ? 'R' : ratio < 0.7 ? 'B' : '?';
        }

        static float[] Box(float[] a, int w, int h, int r)
        {
            var t = new float[a.Length]; var o = new float[a.Length];
            for (int y = 0; y < h; y++)
            {
                float acc = 0; int row = y * w;
                for (int x = -r; x <= r; x++) acc += a[row + Math.Max(0, Math.Min(w - 1, x))];
                for (int x = 0; x < w; x++)
                {
                    t[row + x] = acc / (2 * r + 1);
                    acc += a[row + Math.Min(w - 1, x + r + 1)] - a[row + Math.Max(0, x - r)];
                }
            }
            for (int x = 0; x < w; x++)
            {
                float acc = 0;
                for (int y = -r; y <= r; y++) acc += t[Math.Max(0, Math.Min(h - 1, y)) * w + x];
                for (int y = 0; y < h; y++)
                {
                    o[y * w + x] = acc / (2 * r + 1);
                    acc += t[Math.Min(h - 1, y + r + 1) * w + x] - t[Math.Max(0, y - r) * w + x];
                }
            }
            return o;
        }

        /// <summary>Turn (clockwise) that puts upper crowns down and lower crowns up. False when the jaw isn't known
        /// (no tooth chosen, or upper and lower together) or the crowns weren't found.</summary>
        public static bool Rotation(string teeth, char crowns, out int rotation)
        {
            rotation = 0;
            if (crowns != 'R' && crowns != 'B') return false;
            var t = Teeth.Parse(teeth);
            if (t.Count == 0) return false;
            bool up = t.All_(n => n / 10 % 5 == 1 || n / 10 % 5 == 2), low = t.All_(n => n / 10 % 5 == 3 || n / 10 % 5 == 4);
            if (up == low) return false;
            return Rotation(up, crowns, out rotation);
        }

        /// <summary>The same, when only the jaw is known (upper: crowns down, lower: crowns up).</summary>
        public static bool Rotation(bool upper, char crowns, out int rotation)
        {
            rotation = 0;
            if (crowns != 'R' && crowns != 'B') return false;
            rotation = upper ? (crowns == 'R' ? 90 : 0) : (crowns == 'R' ? 270 : 180);
            return true;
        }

        static bool All_(this System.Collections.Generic.List<int> l, Func<int, bool> f) { foreach (var x in l) if (!f(x)) return false; return true; }
    }
}
