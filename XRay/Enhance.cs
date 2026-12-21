using System.Linq;
using System;
using System.Collections.Generic;

namespace ElhattabXRay
{
    /// <summary>Makes sensor X-rays clear and sharp. Display only: files are never changed.
    /// The sensor's picture is optically soft (about 6 pixels of blur), so the blur is undone first (a Wiener
    /// deconvolution done with an FFT), with a little noise smoothing before it. Then a mid-tone curve, local
    /// contrast that lifts flat areas (bone) more than busy ones, a level stretch and a gentle S-curve.
    /// Tuned on the clinic's own X-rays against KP Dental's and Victor Ray's processed pictures of the same shots.
    /// Styles: 0 Original (like KP / Victor Ray), 1 Natural (softer), 2 Crisp (strongest detail).
    /// Filter 1 Endo: extra local contrast at a small scale, for canals, files and apices.</summary>
    public static class Enhance
    {
        /// <summary>Extra sharpening 0–5 from Settings (on top of the style).</summary>
        public static int Extra;
        public static readonly string[] StyleNames = { "Soft", "Natural", "Crisp", "Original", "HD" };

        class P { public double Sig, K, Gam, Lc, Ls, S, Den, Lo, Hi; }
        static readonly P[] Styles =
        {
            new P { Sig = 6.0, K = 0.006, Gam = 2.1, Lc = 0.6, Ls = 40, S = 4.0, Den = 0.8, Lo = 0.8, Hi = 99.6 },   // Original
            new P { Sig = 5.0, K = 0.012, Gam = 1.8, Lc = 0.35, Ls = 40, S = 2.5, Den = 0.9, Lo = 0.5, Hi = 99.7 },  // Natural
            new P { Sig = 6.5, K = 0.0035, Gam = 2.2, Lc = 1.0, Ls = 40, S = 4.5, Den = 0.8, Lo = 1.0, Hi = 99.5 },  // Crisp
        };
        static readonly P Endo = new P { Sig = 6.0, K = 0.005, Gam = 1.6, Lc = 1.6, Ls = 15, S = 3.0, Den = 0.8, Lo = 0.5, Hi = 99.7 };

        /// <param name="scale">size of this image compared with the full X-ray (previews are smaller)</param>
        // Learned from Victor Ray's pictures of the clinic's own X-rays (two shots, matched pixel for pixel at screen size):
        // the picture is split into detail bands (finest first), each band gets its own strength, then a smooth S-shaped tone curve.
        static readonly double[] BandSigma = { 1.05, 2.09, 4.19, 8.37, 16.7, 33.5, 67.0 };          // full-resolution pixels
        // 2.14: after a non-local-means clean-up (grain removed, trabeculae and edges kept) the middle bands —
        // trabecular bone, PDL, canal walls — are lifted and the finest band is kept low, so there is no grain.
        // Chosen side by side with Victor Ray on the clinic's own X-rays.
        // 2.21: fitted pixel-for-pixel to KP Dental's own processed previews of the same X-rays (exactly aligned,
        // so the fit isn't watered down like the screenshot fits were): brighter, natural, KP-like contrast.
        static readonly double[] BandW = { 1.4, 3.4, 2.80, 2.80, 2.291, -0.391, 1.637 };   // checked on 13 KP pairs; finest band a bit higher for KP-like crispness
        const double BaseW = 0.641, ConstW = 0.108;
        const double ToneK = 3.315, ToneX0 = -0.035, ToneA = 2.243, ToneC = -1.216, ToneLo = -0.3, ToneHi = 1.4;
        static readonly double[][] StyleGain =
        {
            new[] { 0.5, 0.7, 0.8, 0.85, 0.9, 1.0, 1.0 },         // Original: soft, close to the raw picture
            new[] { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0 },          // Natural: clean and clear (default)
            new[] { 1.6, 1.35, 1.12, 1.05, 1.0, 1.0, 1.0 },       // Crisp: sharper edges
        };
        /// <summary>Grain removal strength (× the grain measured in each picture). The AI assistant may change it per X-ray.</summary>
        public static double CleanStrength = 2.0;
        [ThreadStatic] public static double LastNoise;

        /// <summary>Original: the X-ray as saved, with no processing. A 16-bit sensor file is only spread over the full
        /// black-to-white range (its darkest 0.5% black, brightest 0.2% white), the same as the picture KP and this app
        /// save next to it; an 8-bit file is shown exactly as it is.</summary>
        public static GrayImage Raw(GrayImage g)
        {
            // the file as Windows opens it: the same pixels, no stretch and no black corners
            if (g.Plain != null && g.Plain.Length == g.W * g.H)
            {
                var pl = new GrayImage(g.W, g.H) { Mask = g.Mask };
                Buffer.BlockCopy(g.Plain, 0, pl.Px, 0, g.Plain.Length);
                return pl;
            }
            int n = g.W * g.H; var o = new GrayImage(g.W, g.H) { Mask = g.Mask };
            for (int i = 0; i < n; i++)
            {
                float v = g.F != null ? g.F[i] : g.Px[i] / 255f;
                o.Px[i] = (byte)Math.Max(0, Math.Min(255, Math.Round(v * 255)));
            }
            if (g.Mask != null) for (int i = 0; i < n; i++) if (g.Mask[i]) o.Px[i] = 0;
            return o;
        }

        static double Tone(double x) { return ToneC + ToneA / (1 + Math.Exp(-ToneK * (x - ToneX0))); }

        // ---------------------------------------------------------- 2.80: the clear look, matched to Victor Ray
        // The sensor's files are soft (its optics blur about 5 pixels). Victor Ray, measured on the clinic's own X-ray:
        // it undoes part of that blur, then lifts each size of detail (canal walls and PDL 2–8 px, trabeculae 4–16 px,
        // root outlines 16–32 px) 2 to 3.5 times, then a darkening tone curve. The old looks were fitted to KP's small
        // 300-pixel previews, which hide fine detail, so they came out soft at full size.
        // Fine sizes are lifted only where there is real structure: anything at the level of the sensor's grain is left
        // as it is (noise-aware "coring"), so the grain does not grow into worms when you zoom in.
        public class Look { public double Den, K, Core, Gam, S, Lo = 0.5, Hi = 99.8; public double[] Gain; }   // Lo/Hi: % of the X-ray put to pure black / white
        static readonly double[] LookSigma = { 1, 2, 4, 8, 16, 32, 64 };                 // full-resolution pixels
        public static readonly Look[] Looks =
        {
            new Look { Den = 1.3, K = 0.02, Core = 1.6, Gam = 2.3, S = 0, Gain = new[] { 1.0, 1.8, 3.0, 2.8, 2.4, 1.0, 1.0 } },          // Soft: grain smoothed (like Victor's Natural)
            new Look { Den = 0.9, K = 0.02, Core = 1.2, Gam = 2.21, S = 0, Gain = new[] { 1.5, 3.2, 4.2, 2.5, 1.8, 1.0, 1.0 } },           // Natural: fitted to Victor's Original
            new Look { Den = 0.6, K = 0.012, Core = 1.0, Gam = 2.25, S = 0, Gain = new[] { 2.2, 3.8, 4.6, 2.6, 1.9, 1.0, 1.0 } },          // Crisp: sharpest edges
        };
        // KP Dental with HD on, checked on the same X-ray on screen: correlation 0.987, the same levels, the same detail
        public static Look KpLook = new Look { Den = 0.9, K = 0.012, Core = 1.2, Gam = 2.3, S = 0, Gain = new[] { 1.5, 2.8, 4.2, 2.3, 2.1, 1.0, 1.0 } };
        public static Look EndoLook = new Look { Den = 0.4, K = 0.012, Core = 0.9, Gam = 2.0, S = 0, Lo = 3, Hi = 97, Gain = new[] { 2.4, 4.2, 6.0, 4.8, 3.4, 1.6, 1.0 } };   // canals, files, apices

        /// <param name="scale">size of this image compared with the full X-ray (previews are smaller)</param>
        public static GrayImage Apply(GrayImage g, int style, double scale = 1.0, int filter = 0, int sharpen = 0)
        {
            if (style == 3) return Raw(g);
            if (style == 4) return Clear(g, filter == 1 ? EndoLook : KpLook, scale, sharpen);   // KP Dental's look with HD on, at full detail
            style = Math.Max(0, Math.Min(2, style));
            return Clear(g, filter == 1 ? EndoLook : Looks[style], scale, sharpen);
        }

        /// <summary>The clear look: grain clean-up, part of the sensor's blur undone, each size of detail lifted
        /// (fine ones only above the grain), then the tone curve.</summary>
        public static GrayImage Clear(GrayImage g, Look p, double scale, int sharpen)
        {
            int w = g.W, h = g.H, n = w * h;
            var f = new float[n];
            if (g.F != null) Array.Copy(g.F, f, n); else for (int i = 0; i < n; i++) f[i] = g.Px[i] / 255f;
            if (g.Mask != null)
            {
                var vals = new List<float>();
                for (int i = 0; i < n; i += 7) if (!g.Mask[i]) vals.Add(f[i]);
                vals.Sort();
                float mid = vals.Count > 0 ? vals[vals.Count / 2] : 0.5f;
                for (int i = 0; i < n; i++) if (g.Mask[i]) f[i] = mid;
            }
            double sc = Math.Max(0.05, scale);
            // 1. the sensor's grain, cleaned without blurring edges (Hataba can make it stronger or lighter per X-ray)
            if (sc >= 0.4 && p.Den > 0)
            {
                double noise = Noise(f, g.Mask, w, h);
                LastNoise = noise;
                f = NonLocalMeans(f, w, h, (float)(p.Den * noise * Assistant.CleanFor(noise) / 2.0), 3, 2);
            }
            for (int i = 0; i < n; i++) { float v = f[i]; f[i] = v < -0.1f ? -0.1f : v > 1.2f ? 1.2f : v; }
            // 2. part of the sensor's blur undone
            if (p.K > 0 && 5.5 * sc >= 0.8) f = Fft.Wiener(f, w, h, 5.5 * sc, p.K);
            // 3. each size of detail lifted; Sharpen (Off/1/2/3) and Settings' extra sharpening add to the fine sizes
            var gain = (double[])p.Gain.Clone();
            int sh = Math.Max(0, Math.Min(3, sharpen)); int ex = Math.Max(0, Math.Min(5, Extra));
            gain[0] += 0.9 * sh + 0.25 * ex; gain[1] += 0.7 * sh + 0.2 * ex; gain[2] += 0.35 * sh + 0.1 * ex;
            var acc = new float[n];
            float[] prev = f; double applied = 0;
            for (int b = 0; b < LookSigma.Length; b++)
            {
                double s = LookSigma[b] * sc;
                if (s < 0.45) continue;                                   // too fine for this preview size
                var cur = Gauss(prev, w, h, Math.Sqrt(Math.Max(0.01, s * s - applied * applied))); applied = s;
                var d = new float[n];
                for (int i = 0; i < n; i++) d[i] = prev[i] - cur[i];
                if (b < 4 && p.Core > 0)
                {
                    // the grain's own size in this band (robust: middle of the absolute values)
                    var abs = new List<float>(n / 7 + 1);
                    for (int i = 0; i < n; i += 7) if (g.Mask == null || !g.Mask[i]) abs.Add(Math.Abs(d[i]));
                    abs.Sort();
                    float t = abs.Count > 0 ? (float)(p.Core * 1.4826 * abs[abs.Count / 2]) : 0f, t2 = t * t;
                    if (t2 > 0) System.Threading.Tasks.Parallel.For(0, h, y => { int r = y * w; for (int x = 0; x < w; x++) { float v = d[r + x], v2 = v * v; d[r + x] = v * (float)Math.Sqrt(v2 / (v2 + t2)); } });
                }
                float gb = (float)gain[b];
                for (int i = 0; i < n; i++) acc[i] += gb * d[i];
                prev = cur;
            }
            for (int i = 0; i < n; i++) acc[i] += prev[i];
            // 4. tone: the X-ray's own levels (darkest 0.5%, brightest 0.2%) to black and white, then the curve
            var sample = new List<float>(n / 3 + 1);
            for (int i = 0; i < n; i += 3) if (g.Mask == null || !g.Mask[i]) sample.Add(acc[i]);
            sample.Sort();
            float lo = sample.Count > 0 ? sample[(int)(sample.Count * p.Lo / 100)] : 0, hi = sample.Count > 0 ? sample[Math.Min(sample.Count - 1, (int)(sample.Count * p.Hi / 100))] : 1;
            if (hi <= lo) hi = lo + 1e-3f;
            var lut = new byte[4096];
            double s0 = Sig(0, p.S), s1 = Sig(1, p.S);
            for (int i = 0; i < 4096; i++)
            {
                double y = Math.Pow(i / 4095.0, p.Gam);
                if (p.S > 0.5) y = (Sig(y, p.S) - s0) / (s1 - s0);
                lut[i] = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, y)));
            }
            var o = new GrayImage(w, h) { Mask = g.Mask };
            float kk = 4095f / (hi - lo);
            for (int i = 0; i < n; i++) { int x = (int)((acc[i] - lo) * kk); o.Px[i] = lut[x < 0 ? 0 : x > 4095 ? 4095 : x]; }
            if (g.Mask != null) for (int i = 0; i < n; i++) if (g.Mask[i]) o.Px[i] = 0;
            return o;
        }

        /// <summary>The old looks (2.9–2.79), kept for reference.</summary>
        static GrayImage OldStyles(GrayImage g, int style, double scale, int filter, int sharpen)
        {
            style = Math.Max(0, Math.Min(2, style));
            var p = filter == 1 ? Endo : Styles[style];
            int w = g.W, h = g.H, n = w * h;
            var f = new float[n];
            if (g.F != null) Array.Copy(g.F, f, n); else for (int i = 0; i < n; i++) f[i] = g.Px[i] / 255f;

            // the cut corners: middle grey so they don't disturb anything around them
            if (g.Mask != null)
            {
                var vals = new List<float>();
                for (int i = 0; i < n; i += 7) if (!g.Mask[i]) vals.Add(f[i]);
                vals.Sort();
                float mid = vals.Count > 0 ? vals[vals.Count / 2] : 0.5f;
                for (int i = 0; i < n; i++) if (g.Mask[i]) f[i] = mid;
            }

            double sc = Math.Max(0.05, scale);
            if (p.Den * sc >= 0.35) f = Gauss(f, w, h, p.Den * sc);
            if (p.Sig * sc >= 0.6) f = Fft.Wiener(f, w, h, p.Sig * sc, p.K);

            // mid-tone curve
            for (int i = 0; i < n; i++) { float v = f[i]; if (v < 0) v = 0; else if (v > 1.2f) v = 1.2f; f[i] = (float)Math.Pow(v, p.Gam); }

            // extra sharpening: Settings (0–5) plus this X-ray's Sharpen (Off/1/2/3), at two scales so it shows at any zoom
            float kFine = 0.25f * Math.Min(5, Extra) + 0.9f * Math.Max(0, Math.Min(3, sharpen)), kMid = 0.45f * Math.Max(0, Math.Min(3, sharpen));
            if (kFine > 0 || kMid > 0)
            {
                var bl = Gauss(f, w, h, Math.Max(0.5, 1.3 * sc));
                var bm = kMid > 0 ? Gauss(f, w, h, Math.Max(0.8, 4 * sc)) : null;
                for (int i = 0; i < n; i++)
                {
                    float d = kFine * (f[i] - bl[i]);
                    if (bm != null) d += kMid * (bl[i] - bm[i]);
                    f[i] += d;
                }
            }

            // local contrast: flat areas get more
            {
                double ls = Math.Max(2, p.Ls * sc);
                var b = Gauss(f, w, h, ls);
                var d2 = new float[n];
                for (int i = 0; i < n; i++) { float d = f[i] - b[i]; d2[i] = d * d; }
                d2 = Gauss(d2, w, h, ls);
                for (int i = 0; i < n; i++)
                {
                    float d = f[i] - b[i];
                    float sd = (float)Math.Sqrt(Math.Max(0, d2[i])) + 0.03f;
                    float gain = 0.10f / sd; if (gain > 2.5f) gain = 2.5f;
                    f[i] = b[i] + d * (1 + (float)p.Lc * gain);
                }
            }

            // level stretch (ignoring the cut corners), then a gentle S-curve
            var sample = new List<float>(n / 3 + 1);
            for (int i = 0; i < n; i += 3) if (g.Mask == null || !g.Mask[i]) sample.Add(f[i]);
            sample.Sort();
            float lo = sample.Count > 0 ? sample[(int)(sample.Count * p.Lo / 100)] : 0;
            float hi = sample.Count > 0 ? sample[Math.Min(sample.Count - 1, (int)(sample.Count * p.Hi / 100))] : 1;
            if (hi <= lo) hi = lo + 1e-3f;
            double s = p.S, s0 = Sig(0, s), s1 = Sig(1, s);
            var lut = new byte[4096];
            for (int i = 0; i < 4096; i++) { double x = i / 4095.0; lut[i] = (byte)Math.Round(255 * (Sig(x, s) - s0) / (s1 - s0)); }
            var o = new GrayImage(w, h) { Mask = g.Mask };
            float kk = 4095f / (hi - lo);
            for (int i = 0; i < n; i++)
            {
                int x = (int)((f[i] - lo) * kk);
                o.Px[i] = lut[x < 0 ? 0 : x > 4095 ? 4095 : x];
            }
            if (g.Mask != null) for (int i = 0; i < n; i++) if (g.Mask[i]) o.Px[i] = 0;
            return o;
        }

        // ---------------------------------------------------------- learned from KP Dental's own processed copies
        static double[] kpW;            // bands 2..7, base, constant (in the tone's input units)
        public static int ModelVersion; public static string KpInfo = "";
        public static double ToneInverse(double y)
        {
            double z = (y - ToneC) / ToneA; z = Math.Max(1e-4, Math.Min(1 - 1e-4, z));
            return ToneX0 - Math.Log(1 / z - 1) / ToneK;
        }
        public static double[] CurrentWeightsForKp() { return new[] { BandW[1], BandW[2], BandW[3], BandW[4], BandW[5], BandW[6], BaseW, ConstW }; }
        public static void SetKpModel(double[] w, int pairs, double rmseNew, double rmseOld, bool better)
        {
            KpInfo = "Learned from " + pairs + " KP pictures · fit " + rmseNew.ToString("0.000") + " (built-in " + rmseOld.ToString("0.000") + ")" + (better ? " — in use" : " — built-in is still better");
            var nw = better ? w : null;
            if ((nw == null) != (kpW == null) || (nw != null && kpW != null && nw.Where((v, i) => Math.Abs(v - kpW[i]) > 1e-4).Any())) { kpW = nw; ModelVersion++; }
            Log.Write("Hataba/KP: " + KpInfo);
        }

        /// <summary>The raw picture's bands as the viewer computes them (no grain clean-up), for KP learning.</summary>
        public static float[][] BandsForLearning(GrayImage g)
        {
            int w = g.W, h = g.H, n = w * h;
            var f = new float[n];
            Array.Copy(g.F, f, n);
            if (g.Mask != null)
            {
                var vals = new List<float>(); for (int i = 0; i < n; i += 7) if (!g.Mask[i]) vals.Add(f[i]); vals.Sort();
                float mid = vals.Count > 0 ? vals[vals.Count / 2] : 0.5f; for (int i = 0; i < n; i++) if (g.Mask[i]) f[i] = mid;
            }
            for (int i = 0; i < n; i++) { float v = f[i]; if (v < 0) v = 0; else if (v > 1.2f) v = 1.2f; f[i] = v * v; }
            var o = new float[BandSigma.Length + 1][];
            float[] prev = f; double applied = 0;
            for (int b = 0; b < BandSigma.Length; b++)
            {
                double s = BandSigma[b];
                var cur = Gauss(prev, w, h, Math.Sqrt(Math.Max(0.01, s * s - applied * applied))); applied = s;
                var d = new float[n]; for (int i = 0; i < n; i++) d[i] = prev[i] - cur[i];
                o[b] = d; prev = cur;
            }
            o[BandSigma.Length] = prev;
            return o;
        }

        static GrayImage Learned(GrayImage g, int style, double scale, int sharpen)
        {
            int w = g.W, h = g.H, n = w * h;
            var f = new float[n];
            if (g.F != null) Array.Copy(g.F, f, n); else for (int i = 0; i < n; i++) f[i] = g.Px[i] / 255f;
            if (g.Mask != null)
            {
                var vals = new List<float>();
                for (int i = 0; i < n; i += 7) if (!g.Mask[i]) vals.Add(f[i]);
                vals.Sort();
                float mid = vals.Count > 0 ? vals[vals.Count / 2] : 0.5f;
                for (int i = 0; i < n; i++) if (g.Mask[i]) f[i] = mid;
            }
            double sc = Math.Max(0.05, scale);

            // 1. smooth the sensor's grain but keep edges (guided filter, strength from the grain measured in this picture)
            // 2. undo the sensor's blur (Wiener deconvolution)  — together these give Victor Ray's crisp edges without blotchy grain
            if (sc >= 0.4)
            {
                double noise = Noise(f, g.Mask, w, h);
                LastNoise = noise;
                f = NonLocalMeans(f, w, h, (float)(0.4 * Assistant.CleanFor(noise) * noise), 3, 2);   // light: KP keeps a fine natural grain
            }
            for (int i = 0; i < n; i++) { float v = f[i]; if (v < 0) v = 0; else if (v > 1.2f) v = 1.2f; f[i] = v * v; }

            var gain = StyleGain[style];
            var wts = new double[BandW.Length];
            var kw = kpW;
            double baseW = BaseW, constW = ConstW;
            if (kw != null)
            {
                // KP-learned: bands 2..7, base, constant; the finest band keeps the same ratio to band 2 as built-in
                double[] bw = { BandW[0] * (kw[0] / BandW[1]), kw[0], kw[1], kw[2], kw[3], kw[4], kw[5] };
                for (int b = 0; b < wts.Length; b++) wts[b] = bw[b] * gain[b];
                baseW = kw[6]; constW = kw[7];
            }
            else for (int b = 0; b < wts.Length; b++) wts[b] = BandW[b] * gain[b];
            int sh = Math.Max(0, Math.Min(3, sharpen));
            wts[0] += 0.7 * sh + 0.3 * Math.Min(5, Extra); wts[1] += 0.6 * sh + 0.25 * Math.Min(5, Extra); wts[2] += 0.3 * sh;

            var acc = new float[n];
            float[] prev = f;
            double applied = 0;     // blur already in prev
            for (int b = 0; b < BandSigma.Length; b++)
            {
                double s = BandSigma[b] * sc;
                float[] cur;
                if (s < 0.45) cur = prev;
                else { cur = Gauss(prev, w, h, Math.Sqrt(Math.Max(0.01, s * s - applied * applied))); applied = s; }
                float wb = (float)wts[b];
                if (wb != 0) for (int i = 0; i < n; i++) acc[i] += wb * (prev[i] - cur[i]);
                prev = cur;
            }
            for (int i = 0; i < n; i++) acc[i] += (float)(baseW * prev[i] + constW);

            // smooth S-shaped tone curve as a table
            var lut = new byte[4096];
            for (int i = 0; i < 4096; i++)
            {
                double x = ToneLo + (ToneHi - ToneLo) * i / 4095.0;
                double y = Tone(x);
                lut[i] = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, y)));
            }
            var o = new GrayImage(w, h) { Mask = g.Mask };
            float k = (float)(4095 / (ToneHi - ToneLo));
            for (int i = 0; i < n; i++)
            {
                int x = (int)((acc[i] - ToneLo) * k);
                o.Px[i] = lut[x < 0 ? 0 : x > 4095 ? 4095 : x];
            }
            if (g.Mask != null) for (int i = 0; i < n; i++) if (g.Mask[i]) o.Px[i] = 0;
            return o;
        }

        static readonly float[] expLut = MakeExp();
        static float[] MakeExp() { var t = new float[2049]; for (int i = 0; i <= 2048; i++) t[i] = (float)Math.Exp(-i / 256.0); return t; }

        /// <summary>Non-local means: each pixel becomes the average of nearby pixels whose small patch looks the same
        /// (search ±R, patch ±P). Removes the sensor's grain without blurring edges or bone pattern.</summary>
        public static float[] NonLocalMeans(float[] f, int w, int h, float hNoise, int R, int P)
        {
            if (hNoise <= 1e-6f) return f;
            int n = w * h;
            var acc = new float[n]; var wsum = new float[n];
            var d2 = new float[n]; var hb = new float[n];
            float inv = 256f / (hNoise * hNoise * (2 * P + 1) * (2 * P + 1));
            var opt = new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount };
            for (int dy = -R; dy <= R; dy++)
                for (int dx = -R; dx <= R; dx++)
                {
                    int ddy = dy, ddx = dx;
                    // squared difference to the shifted picture
                    System.Threading.Tasks.Parallel.For(0, h, opt, y =>
                    {
                        int yy = y + ddy; if (yy < 0) yy = 0; else if (yy >= h) yy = h - 1;
                        int row = y * w, row2 = yy * w;
                        for (int x = 0; x < w; x++)
                        {
                            int xx = x + ddx; if (xx < 0) xx = 0; else if (xx >= w) xx = w - 1;
                            float d = f[row + x] - f[row2 + xx]; d2[row + x] = d * d;
                        }
                    });
                    // patch sums: across, then down
                    System.Threading.Tasks.Parallel.For(0, h, opt, y =>
                    {
                        int row = y * w; float s = 0;
                        for (int x = -P; x <= P; x++) s += d2[row + Math.Max(0, Math.Min(w - 1, x))];
                        for (int x = 0; x < w; x++)
                        {
                            hb[row + x] = s;
                            s += d2[row + Math.Min(w - 1, x + P + 1)] - d2[row + Math.Max(0, x - P)];
                        }
                    });
                    System.Threading.Tasks.Parallel.For(0, h, opt, y =>
                    {
                        int row = y * w;
                        int yy = y + ddy; if (yy < 0) yy = 0; else if (yy >= h) yy = h - 1;
                        int row2 = yy * w;
                        for (int x = 0; x < w; x++)
                        {
                            float s = 0;
                            for (int k = -P; k <= P; k++) { int r = y + k; if (r < 0) r = 0; else if (r >= h) r = h - 1; s += hb[r * w + x]; }
                            float t = s * inv;
                            float wt = t >= 2048 ? 0 : expLut[t > 0 ? (int)t : 0];     // rounding can leave a flat area just below zero
                            int xx = x + ddx; if (xx < 0) xx = 0; else if (xx >= w) xx = w - 1;
                            acc[row + x] += wt * f[row2 + xx]; wsum[row + x] += wt;
                        }
                    });
                }
            var o = new float[n];
            for (int i = 0; i < n; i++) o[i] = wsum[i] > 0 ? acc[i] / wsum[i] : f[i];
            return o;
        }

        static double Sig(double x, double s) { return s <= 0 ? x : 1 / (1 + Math.Exp(-s * (x - 0.5))); }

        /// <summary>Gaussian blur of the given sigma (three box blurs).</summary>
        public static float[] Gauss(float[] src, int w, int h, double sigma)
        {
            if (sigma < 3) return GaussExact(src, w, h, sigma);
            // box radius for 3 passes: w = sqrt(12 s^2 / 3 + 1)
            int r = (int)Math.Round((Math.Sqrt(4 * sigma * sigma + 1) - 1) / 2);
            if (r < 1) r = 1;
            return Blur(src, w, h, r);
        }

        /// <summary>Grain level: median absolute difference from a light blur (robust to edges).</summary>
        public static double Noise(float[] f, bool[] mask, int w, int h)
        {
            var b = Gauss(f, w, h, 1.0);
            var d = new List<float>(f.Length / 7 + 1);
            for (int i = 0; i < f.Length; i += 7) if (mask == null || !mask[i]) d.Add(Math.Abs(f[i] - b[i]));
            if (d.Count == 0) return 0.005;
            d.Sort();
            return Math.Max(0.001, 1.4826 * d[d.Count / 2]);
        }

        /// <summary>Edge-preserving smoothing (He's guided filter, the picture guiding itself).</summary>
        static float[] Guided(float[] I, int w, int h, int r, float eps)
        {
            int n = I.Length;
            var ii = new float[n]; for (int i = 0; i < n; i++) ii[i] = I[i] * I[i];
            var mI = Mean(I, w, h, r); var mII = Mean(ii, w, h, r);
            var a = new float[n]; var b = new float[n];
            for (int i = 0; i < n; i++) { float v = mII[i] - mI[i] * mI[i]; if (v < 0) v = 0; a[i] = v / (v + eps); b[i] = mI[i] - a[i] * mI[i]; }
            var ma = Mean(a, w, h, r); var mb = Mean(b, w, h, r);
            var o = new float[n]; for (int i = 0; i < n; i++) o[i] = ma[i] * I[i] + mb[i];
            return o;
        }

        static float[] Mean(float[] s, int w, int h, int r)
        {
            var t = new float[s.Length]; var o = new float[s.Length];
            BoxH(s, t, w, h, r); BoxV(t, o, w, h, r);
            return o;
        }

        /// <summary>True Gaussian (separable kernel) for small blurs, where box blurs are too coarse.</summary>
        static float[] GaussExact(float[] src, int w, int h, double sigma)
        {
            int r = Math.Max(1, (int)Math.Ceiling(3 * sigma));
            var k = new float[2 * r + 1]; double sum = 0;
            for (int i = -r; i <= r; i++) { double v = Math.Exp(-i * i / (2 * sigma * sigma)); k[i + r] = (float)v; sum += v; }
            for (int i = 0; i < k.Length; i++) k[i] /= (float)sum;
            var t = new float[src.Length]; var o = new float[src.Length];
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float a = 0;
                    for (int j = -r; j <= r; j++) { int xx = x + j; xx = xx < 0 ? 0 : xx >= w ? w - 1 : xx; a += k[j + r] * src[row + xx]; }
                    t[row + x] = a;
                }
            });
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    float a = 0;
                    for (int j = -r; j <= r; j++) { int yy = y + j; yy = yy < 0 ? 0 : yy >= h ? h - 1 : yy; a += k[j + r] * t[yy * w + x]; }
                    o[y * w + x] = a;
                }
            });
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
