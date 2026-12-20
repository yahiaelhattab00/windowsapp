using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ElhattabXRay
{
    /// <summary>The maths of the low-dose clean-up and the exposure reading (2.91). Pure: pixels in, pixels out.
    ///
    /// A shorter exposure gives the sensor fewer X-ray photons, and the picture gets grainier (quantum mottle): the grain
    /// grows with 1/√dose. KP's HD (a CLAHE contrast boost) and the app's own looks lift that grain with the detail, so a
    /// low-dose X-ray looks "sandy". The clean-up removes the grain before any look is made, so the look sharpens the
    /// anatomy, not the noise:
    ///   1. The sensor's noise is measured at every grey level (its noise curve: variance = a·level + b, the photon noise
    ///      plus the electronics' own), from the X-ray itself, so it fits each sensor, timer and "Fix faint" stretch.
    ///   2. The picture is turned into one where the grain is the same at every level (a generalised Anscombe transform),
    ///      so dark enamel and bright soft tissue are cleaned equally.
    ///   3. Each size of detail is kept where it stands out above the grain around it, and turned down where it is only
    ///      grain, so edges, canals, files and trabeculae stay while the grain drops. Part of the grain is kept on purpose,
    ///      so the X-ray still looks like an X-ray and not plastic.
    ///   4. The transform is undone, so levels are exactly where they were.
    /// The exposure reading is the X-ray's contrast-to-noise ratio (CNR). For the same sensor, CNR grows with √dose, so
    /// (CNR / target CNR)² says how much more (or less) dose this shot had than the quality you asked for.</summary>
    public static class LowDoseCore
    {
        /// <summary>The sensor's noise curve: variance = A·level + B (levels as given). Ok = false when it couldn't be fitted.</summary>
        public struct NoiseCurve
        {
            public double A, B; public bool Ok;
            public double Sigma(double x) { double v = A * x + B; return v > 1e-12 ? Math.Sqrt(v) : 1e-6; }
        }

        /// <summary>Measures the noise at each grey level: 24 groups of pixels of about the same level, the grain of each
        /// (median of the difference to a light blur, so edges hardly count), then a straight-line fit of variance to level.</summary>
        public static NoiseCurve Measure(float[] f, bool[] mask, int w, int h)
        {
            var nc = new NoiseCurve();
            var m = Enhance.Gauss(f, w, h, 2.0);
            var b = Enhance.Gauss(f, w, h, 1.0);
            var idx = new List<int>(f.Length / 3 + 1);
            for (int y = 3; y < h - 3; y += 2)
                for (int x = 3 + (y & 2); x < w - 3; x += 3)
                {
                    int i = y * w + x;
                    if (mask != null && (mask[i] || mask[i - 3] || mask[i + 3] || mask[i - 3 * w] || mask[i + 3 * w])) continue;
                    idx.Add(i);
                }
            if (idx.Count < 2000) return nc;
            idx.Sort((p, q) => m[p].CompareTo(m[q]));
            const int bins = 24;
            var xs = new List<double>(); var vs = new List<double>();
            var tmp = new List<float>();
            for (int k = 0; k < bins; k++)
            {
                int s = idx.Count * k / bins, e = idx.Count * (k + 1) / bins;
                if (k == 0 || k == bins - 1) continue;                  // the very darkest and brightest: clipped or burned
                tmp.Clear();
                for (int j = s; j < e; j++) tmp.Add(Math.Abs(f[idx[j]] - b[idx[j]]));
                tmp.Sort();
                double sg = 1.4826 * tmp[tmp.Count / 2];
                xs.Add(m[idx[(s + e) / 2]]); vs.Add(sg * sg);
            }
            // least squares, then once more without the groups that sit far off (edges, burned spots)
            for (int pass = 0; pass < 2; pass++)
            {
                double sx = 0, sy = 0, sxx = 0, sxy = 0; int c = 0;
                for (int k = 0; k < xs.Count; k++)
                {
                    if (pass == 1 && nc.Ok)
                    {
                        double fit = nc.A * xs[k] + nc.B;
                        if (fit > 0 && (vs[k] > fit * 1.8 || vs[k] < fit / 1.8)) continue;
                    }
                    sx += xs[k]; sy += vs[k]; sxx += xs[k] * xs[k]; sxy += xs[k] * vs[k]; c++;
                }
                if (c < 6) break;
                double den = c * sxx - sx * sx;
                if (Math.Abs(den) < 1e-30) break;
                nc.A = (c * sxy - sx * sy) / den; nc.B = (sy - nc.A * sx) / c; nc.Ok = true;
            }
            if (!nc.Ok) return nc;
            // the line must give a positive variance across the picture's levels; otherwise treat the noise as flat
            double lo = xs[0], hi = xs[xs.Count - 1];
            if (nc.A * lo + nc.B <= 0 || nc.A * hi + nc.B <= 0)
            {
                double mean = 0; foreach (var v in vs) mean += v; mean /= vs.Count;
                nc.A = 0; nc.B = mean;
            }
            return nc;
        }

        /// <summary>Generalised Anscombe transform for this noise curve: afterwards the grain is about 1 at every level.</summary>
        static float Forward(double x, NoiseCurve c)
        {
            if (Math.Abs(c.A) < 1e-12) return (float)(x / Math.Sqrt(Math.Max(1e-12, c.B)));
            double v = c.A * x + c.B; if (v < 0) v = 0;
            return (float)(2.0 / Math.Abs(c.A) * Math.Sqrt(v) * Math.Sign(c.A));
        }
        static float Inverse(double t, NoiseCurve c)
        {
            if (Math.Abs(c.A) < 1e-12) return (float)(t * Math.Sqrt(Math.Max(1e-12, c.B)));
            double r = t * Math.Abs(c.A) / 2.0 * Math.Sign(c.A);
            return (float)((r * r - c.B) / c.A);
        }

        /// <summary>Light, Normal, Strong: how much of the grain is taken out (t × the grain's own level per detail size) and
        /// how much is kept so the picture stays natural instead of plastic.</summary>
        public static readonly double[] Thresh = { 0.8, 1.0, 1.4 }, Keep = { 0.5, 0.4, 0.35 };
        static readonly double[] BandSig = { 0.7, 1.4, 2.8, 5.6 };

        /// <summary>The clean-up, level 0 Light, 1 Normal, 2 Strong. Pixels under the mask (KP's cut corners) are kept as they are.
        /// In the transformed picture, each detail size (4 bands, 1–11 px) is kept where it is stronger than the grain around it
        /// and turned down where it is only grain (a local Wiener gain, smooth across the picture, so it leaves no speckles or
        /// blotches the way patch averaging did on this sensor's soft, clumpy grain).</summary>
        public static float[] Clean(float[] f, bool[] mask, int w, int h, int level, out NoiseCurve curve)
        {
            int n = w * h;
            curve = Measure(f, mask, w, h);
            if (!curve.Ok || level < 0) return f;
            level = Math.Min(2, level);
            double t = Thresh[level], keep = Keep[level];
            var g = new float[n];
            float fill = 0; { var vals = new List<float>(); for (int i = 0; i < n; i += 11) if (mask == null || !mask[i]) vals.Add(f[i]); vals.Sort(); if (vals.Count > 0) fill = vals[vals.Count / 2]; }
            for (int i = 0; i < n; i++) g[i] = Forward(mask != null && mask[i] ? fill : f[i], curve);
            var prev = g;
            var o = new float[n];
            var bands = new List<float[]>();
            foreach (var s in BandSig)
            {
                var cur = Enhance.Gauss(g, w, h, s);
                var b = new float[n]; for (int i = 0; i < n; i++) b[i] = prev[i] - cur[i];
                bands.Add(b); prev = cur;
            }
            Array.Copy(prev, o, n);
            for (int k = 0; k < bands.Count; k++)
            {
                var b = bands[k];
                // the grain's level in this band: median size of the band (grain is everywhere, real detail only in places)
                var smp = new List<float>(n / 13 + 1);
                for (int i = 0; i < n; i += 13) if (mask == null || !mask[i]) smp.Add(Math.Abs(b[i]));
                smp.Sort();
                double sd = smp.Count > 0 ? 1.4826 * smp[smp.Count / 2] : 0;
                float nv = (float)(sd * sd * t);
                var e2 = new float[n]; for (int i = 0; i < n; i++) e2[i] = b[i] * b[i];
                var E = Enhance.Gauss(e2, w, h, 2.0 * (1 + 0.5 * k));
                float kp = (float)keep;
                for (int i = 0; i < n; i++)
                {
                    float e = E[i], gain = e > 1e-20f ? (e - nv) / e : 0;
                    if (gain < 0) gain = 0; else if (gain > 1) gain = 1;
                    o[i] += (kp + (1 - kp) * gain) * b[i];
                }
            }
            for (int i = 0; i < n; i++) o[i] = mask != null && mask[i] ? f[i] : Inverse(o[i], curve);
            return o;
        }

        /// <summary>Exposure reading. Cnr: the X-ray's contrast (its 0.5%–99.5% range) over its grain at the middle level.
        /// (Burned-out spots aren't judged: where the beam misses the teeth the sensor is full at any useful dose.)</summary>
        public struct Reading { public double Cnr, Noise, Range; public bool Ok; }

        public static Reading Read(ushort[] raw, bool[] mask, int w, int h)
        {
            var r = new Reading();
            int n = w * h; if (raw == null || raw.Length < n) return r;
            var f = new float[n];
            for (int i = 0; i < n; i++) f[i] = raw[i];
            var hist = new int[65536]; long cnt = 0;
            for (int i = 0; i < n; i++) if (mask == null || !mask[i]) { hist[raw[i]]++; cnt++; }
            if (cnt < 5000) return r;
            int lo = 0, hi = 65535, med = 0; long acc = 0;
            for (int v = 0; v < 65536; v++)
            {
                if (hist[v] == 0) continue;
                long before = acc; acc += hist[v];
                if (before < cnt * 0.005 && acc >= cnt * 0.005) lo = v;
                if (before < cnt / 2 && acc >= cnt / 2) med = v;
                if (before < cnt * 0.995 && acc >= cnt * 0.995) hi = v;
            }
            var c = Measure(f, mask, w, h);
            if (!c.Ok) return r;
            r.Range = hi - lo;
            r.Noise = c.Sigma(med);
            r.Cnr = r.Noise > 0 ? r.Range / r.Noise : 0;
            r.Ok = r.Cnr > 0;
            return r;
        }

        /// <summary>How much dose this shot had compared with the target quality: (CNR / target)². 1 = just right.</summary>
        public static double DoseRatio(double cnr, double target) { return target > 0 && cnr > 0 ? (cnr / target) * (cnr / target) : 0; }

        /// <summary>An 8-bit picture spread to 16 bits has only multiples of 257: no sensor grain to read.</summary>
        public static bool Is16(ushort[] raw)
        {
            int odd = 0;
            for (int i = 0; i < raw.Length; i += 97) if (raw[i] % 257 != 0) { if (++odd > 20) return true; }
            return false;
        }

        // ------------------------------------------------------------------ build check
        /// <summary>ElhattabXRay.exe --selftest-lowdose (LowDose) &lt;folder&gt;: a made-up X-ray at full, half, quarter and eighth dose.
        /// Passes when the reading falls about √2 per halving, a cleaned half-dose shot is at least as close to the true
        /// picture as an uncleaned full-dose one, a fine file stays sharp down to a quarter of the dose, and the levels don't move.</summary>
        public static int SelfTest(string dir)
        {
            var rep = new System.Text.StringBuilder(); bool ok = true;
            Action<bool, string> check = (c, t) => { rep.AppendLine((c ? "PASS " : "FAIL ") + t); if (!c) ok = false; };
            try
            {
                Directory.CreateDirectory(dir);
                int w = 700, h = 900; var rnd = new Random(7);
                var truth = Phantom(w, h);
                double[] doses = { 4000, 2000, 1000, 500 };
                var cnr = new double[4]; var errRaw = new double[4]; var errClean = new double[4]; var edgeClean = new double[4]; var bias = new double[4];
                double edgeTrue = Edge(truth, w, h);
                for (int k = 0; k < 4; k++)
                {
                    var raw = Expose(truth, w, h, doses[k], rnd);
                    var r = LowDoseCore.Read(raw, null, w, h);
                    cnr[k] = r.Cnr;
                    var f = new float[raw.Length]; for (int i = 0; i < f.Length; i++) f[i] = raw[i];
                    LowDoseCore.NoiseCurve c;
                    var o = LowDoseCore.Clean(f, null, w, h, 1, out c);
                    var back = new float[o.Length]; var rawBack = new float[o.Length];
                    for (int i = 0; i < o.Length; i++) { back[i] = (float)((o[i] - 2000) / 8 / doses[k]); rawBack[i] = (float)((raw[i] - 2000) / 8.0 / doses[k]); }
                    errRaw[k] = Rmse(rawBack, truth); errClean[k] = Rmse(back, truth);
                    edgeClean[k] = Edge(back, w, h) / (0.85 * edgeTrue);
                    double sb = 0; for (int i = 0; i < o.Length; i++) sb += back[i] - (0.15 + 0.85 * truth[i]); bias[k] = sb / o.Length;
                    rep.AppendLine(string.Format(CultureInfo.InvariantCulture, "dose {0}: CNR {1:0.0}  error raw {2:0.0000} cleaned {3:0.0000}  edge kept {4:0.00}  level shift {5:0.0000}  curve a={6:0.00} b={7:0.0}",
                        doses[k], cnr[k], errRaw[k], errClean[k], edgeClean[k], bias[k], c.A, c.B));
                }
                for (int k = 0; k < 3; k++) { double q = cnr[k] / cnr[k + 1]; check(q > 1.2 && q < 1.65, "reading falls about √2 when the dose halves (" + q.ToString("0.00") + ")"); }
                check(Math.Abs(LowDoseCore.DoseRatio(cnr[1], cnr[0]) - 0.5) < 0.15, "dose ratio of a half-dose shot reads about 0.5");
                check(errClean[1] <= errRaw[0], "half dose cleaned is as close to the true picture as full dose uncleaned");
                for (int k = 0; k < 4; k++) check(errClean[k] < errRaw[k] * 0.8, "clean-up lowers the error at dose " + doses[k]);
                for (int k = 0; k < 3; k++) check(edgeClean[k] > 0.85, "a fine file stays sharp at dose " + doses[k]);
                rep.AppendLine("note: at an eighth of the dose the fine file keeps " + edgeClean[3].ToString("0.00", CultureInfo.InvariantCulture) + " of its contrast, so a quarter is the floor");
                for (int k = 0; k < 4; k++) check(Math.Abs(bias[k]) < 0.01, "levels don't move at dose " + doses[k]);
                // a picture with a masked corner keeps the corner exactly
                var raw2 = Expose(truth, w, h, 1000, rnd); var m2 = new bool[w * h];
                for (int y = 0; y < 60; y++) for (int x = 0; x < 60 - y; x++) { m2[y * w + x] = true; raw2[y * w + x] = 65535; }
                var f2 = new float[raw2.Length]; for (int i = 0; i < f2.Length; i++) f2[i] = raw2[i];
                LowDoseCore.NoiseCurve c2; var o2 = LowDoseCore.Clean(f2, m2, w, h, 1, out c2);
                bool kept = true; for (int i = 0; i < o2.Length; i++) if (m2[i] && o2[i] != 65535) kept = false;
                check(c2.Ok && kept, "cut corners are left as they are");
                // an 8-bit picture spread to 16 bits is not read as a sensor X-ray
                var b8 = new ushort[w * h]; for (int i = 0; i < b8.Length; i++) b8[i] = (ushort)(rnd.Next(256) * 257);
                check(!Is16(b8), "8-bit pictures are left alone");
            }
            catch (Exception ex) { check(false, "crashed: " + ex); }
            try { File.WriteAllText(Path.Combine(dir, "report.txt"), rep.ToString()); } catch { }
            return ok ? 0 : 1;
        }

        /// <summary>A made-up tooth: root outlines, a canal, a file, trabecular texture, softened like the sensor (0..1).</summary>
        static float[] Phantom(int w, int h)
        {
            var t = new float[w * h]; var rnd = new Random(3);
            var tex = new float[w * h]; for (int i = 0; i < tex.Length; i++) tex[i] = (float)rnd.NextDouble();
            tex = Enhance.Gauss(tex, w, h, 3.0);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double v = 0.35 + 0.25 * (y / (double)h) + 0.6 * (tex[y * w + x] - 0.5);          // bone with trabeculae
                    double dx = (x - w * 0.5) / (w * 0.16), dy = (y - h * 0.45) / (h * 0.42);
                    if (dx * dx + dy * dy < 1) v += 0.3;                                                  // root
                    if (Math.Abs(x - w * 0.5) < 6 && dx * dx + dy * dy < 0.9) v -= 0.2;                 // canal
                    if (Math.Abs(x - w * 0.5 - 1) < 1.5 && y > h * 0.1 && y < h * 0.7) v += 0.35;        // a fine file
                    if (x > w * 0.75 && y < h * 0.2) v = 0.95;                                            // crown / metal
                    t[y * w + x] = (float)Math.Max(0, Math.Min(1, v));
                }
            return Enhance.Gauss(t, w, h, 1.5);
        }

        /// <summary>The phantom taken at a dose (photons per pixel at full white): photon noise spread a little like the
        /// sensor does, the electronics' own noise, then the sensor's gain and offset.</summary>
        static ushort[] Expose(float[] t, int w, int h, double dose, Random rnd)
        {
            int n = w * h; var noise = new float[n]; var mean = new double[n];
            for (int i = 0; i < n; i++)
            {
                mean[i] = dose * (0.15 + 0.85 * t[i]);
                noise[i] = (float)(Math.Sqrt(mean[i]) * Gauss(rnd));
            }
            noise = Enhance.Gauss(noise, w, h, 0.7);
            var o = new ushort[n];
            for (int i = 0; i < n; i++)
            {
                double v = (mean[i] + noise[i] * 1.9 + 3 * Gauss(rnd)) * 8 + 2000;
                o[i] = (ushort)Math.Max(0, Math.Min(65535, Math.Round(v)));
            }
            return o;
        }

        static double Gauss(Random r) { double u = 1 - r.NextDouble(), v = r.NextDouble(); return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v); }

        static double Rmse(float[] a, float[] t)
        {
            double s = 0; for (int i = 0; i < a.Length; i++) { double d = a[i] - (0.15 + 0.85 * t[i]); s += d * d; }
            return Math.Sqrt(s / a.Length);
        }

        /// <summary>Contrast across the fine file and the canal wall, measured on rows averaged together (so grain cancels).</summary>
        static double Edge(float[] f, int w, int h)
        {
            int cx = w / 2 + 1; double inside = 0, outside = 0; int c = 0;
            for (int y = (int)(h * 0.3); y < (int)(h * 0.6); y++) { inside += f[y * w + cx]; outside += f[y * w + cx + 4]; c++; }
            return Math.Abs(inside - outside) / c;
        }
    }
}
