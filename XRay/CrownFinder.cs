using System;
using System.Collections.Generic;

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
            // clockwise turns: the right side goes to the bottom, the top to the right, and so on
            if (upper) { if (crowns == 'B') rotation = 0; else if (crowns == 'R') rotation = 90; else if (crowns == 'T') rotation = 180; else if (crowns == 'L') rotation = 270; else return false; }
            else { if (crowns == 'T') rotation = 0; else if (crowns == 'L') rotation = 90; else if (crowns == 'B') rotation = 180; else if (crowns == 'R') rotation = 270; else return false; }
            return true;
        }

        /// <summary>Where the crowns are after turning (clockwise) and mirroring, as the X-ray is shown.</summary>
        public static char After(char side, int rotation, bool flip)
        {
            if (side == '?') return '?';
            const string ring = "TRBL";   // a clockwise quarter turn moves each side one step along
            int i = ring.IndexOf(side); if (i < 0) return '?';
            char c = ring[(i + Settings.Norm(rotation) / 90) % 4];
            if (flip) c = c == 'L' ? 'R' : c == 'R' ? 'L' : c;
            return c;
        }

        /// <summary>
        /// Which side of the picture the crowns are on: 'R', 'L', 'T', 'B', or '?' when not clear.
        /// As in any periapical: the teeth run from crown to root, so the strongest edges run along them, and the crowns
        /// end next to air (the darkest part of the picture, between and beyond the crowns) while the roots end in bone.
        /// When the edges and the air disagree about which way the teeth lie, it says '?'. When the air doesn't show
        /// which end the crowns are, it goes by this clinic's sensor (crowns on the right or at the bottom).
        /// </summary>
        public static char FindSide(GrayImage g, out string how)
        {
            how = "";
            double ratio; char c = Find(g, out ratio);
            char axis = c == 'R' ? 'H' : c == 'B' ? 'V' : '?';   // H: teeth lying across the picture
            double t, b, l, r;
            if (!Air(g, out t, out b, out l, out r)) { how = "no air found"; return axis == 'H' ? 'R' : axis == 'V' ? 'B' : '?'; }
            var sides = new[] { new KeyValuePair<char, double>('T', t), new KeyValuePair<char, double>('B', b), new KeyValuePair<char, double>('L', l), new KeyValuePair<char, double>('R', r) };
            Array.Sort(sides, (p, q) => q.Value.CompareTo(p.Value));
            char air = sides[0].Value >= 1.8 * sides[1].Value ? sides[0].Key : '?';
            char airAxis = air == '?' ? '?' : (air == 'L' || air == 'R') ? 'H' : 'V';
            how = "edges " + ratio.ToString("0.00") + ", air T" + Math.Round(t) + " B" + Math.Round(b) + " L" + Math.Round(l) + " R" + Math.Round(r);
            // the crowns hold the brightest things on the picture (enamel, fillings, crowns), the roots end in grey bone
            double bt, bb, bl, br;
            if (Bright(g, out bt, out bb, out bl, out br))
            {
                double hA = bl + br > 0 ? Math.Abs(bl - br) / (bl + br) : 0, vA = bt + bb > 0 ? Math.Abs(bt - bb) / (bt + bb) : 0;
                char bright = hA >= 0.5 && hA >= 1.6 * vA ? (bl > br ? 'L' : 'R') : vA >= 0.5 && vA >= 1.6 * hA ? (bt > bb ? 'T' : 'B') : '?';
                how += ", bright T" + Math.Round(bt) + " B" + Math.Round(bb) + " L" + Math.Round(bl) + " R" + Math.Round(br);
                bool brightH = bright == 'L' || bright == 'R';
                bool edgesAgainst = bright != '?' && ((brightH && ratio < 0.5) || (!brightH && ratio > 2.0));   // the edges clearly say the teeth lie the other way
                if (bright != '?' && !edgesAgainst) { how += " → by brightness"; return bright; }
            }
            if (axis != '?' && airAxis != '?' && axis != airAxis) { how += " (disagree)"; return '?'; }
            if (axis == 'H') return (l + r) > 0 && Math.Abs(l - r) / (l + r) >= 0.5 && l > r ? 'L' : 'R';
            if (axis == 'V') return (t + b) > 0 && Math.Abs(t - b) / (t + b) >= 0.5 && t > b ? 'T' : 'B';
            return air;
        }

        /// <summary>How much of the brightest 5% of the picture (enamel, fillings, crowns) lies in the top, bottom, left and right thirds.</summary>
        static bool Bright(GrayImage g, out double top, out double bottom, out double left, out double right)
        {
            top = bottom = left = right = 0;
            if (g == null || g.W < 64 || g.H < 64) return false;
            const int k = 4;
            var hist = new int[256]; int cnt = 0;
            for (int y = 0; y < g.H; y += k) for (int x = 0; x < g.W; x += k) { int i = y * g.W + x; if (g.Mask != null && g.Mask[i]) continue; hist[g.Px[i]]++; cnt++; }
            if (cnt < 100) return false;
            int lit = 255; for (int a = 255, acc = 0; a >= 0; a--) { acc += hist[a]; if (acc * 20 >= cnt) { lit = a; break; } }
            int n = 0;
            for (int y = 0; y < g.H; y += k)
                for (int x = 0; x < g.W; x += k)
                {
                    int i = y * g.W + x; if (g.Mask != null && g.Mask[i]) continue;
                    if (g.Px[i] < lit) continue;
                    n++;
                    if (y < g.H / 3) top++; else if (y >= 2 * g.H / 3) bottom++;
                    if (x < g.W / 3) left++; else if (x >= 2 * g.W / 3) right++;
                }
            return n >= 30;
        }

        /// <summary>How much air (the darkest 4% of the picture) lies in the top, bottom, left and right thirds.</summary>
        static bool Air(GrayImage g, out double top, out double bottom, out double left, out double right)
        {
            top = bottom = left = right = 0;
            if (g == null || g.W < 64 || g.H < 64) return false;
            const int k = 4;
            var hist = new int[256]; int cnt = 0;
            for (int y = 0; y < g.H; y += k) for (int x = 0; x < g.W; x += k) { int i = y * g.W + x; if (g.Mask != null && g.Mask[i]) continue; hist[g.Px[i]]++; cnt++; }
            if (cnt < 100) return false;
            int dark = 0; for (int a = 0, acc = 0; a < 256; a++) { acc += hist[a]; if (acc * 25 >= cnt) { dark = a; break; } }
            int n = 0;
            for (int y = 0; y < g.H; y += k)
                for (int x = 0; x < g.W; x += k)
                {
                    int i = y * g.W + x; if (g.Mask != null && g.Mask[i]) continue;
                    if (g.Px[i] > dark) continue;
                    n++;
                    if (y < g.H / 3) top++; else if (y >= 2 * g.H / 3) bottom++;
                    if (x < g.W / 3) left++; else if (x >= 2 * g.W / 3) right++;
                }
            return n >= 30;
        }

        static bool All_(this System.Collections.Generic.List<int> l, Func<int, bool> f) { foreach (var x in l) if (!f(x)) return false; return true; }
    }
}
