using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace ElhattabXRay
{
    /// <summary>Hataba learns KP Dental's picture processing from the X-rays KP already processed: for every X-ray KP keeps
    /// a small processed copy ("-zoom.png") next to the raw file, exactly lined up. Each pair adds to a running
    /// least-squares sum (kept in his memory, shared by all PCs); the "Natural" look then uses the learned weights.</summary>
    public static class KpTeacher
    {
        const int NF = 8;   // bands 2..7, base, constant (the finest band can't be seen in KP's small copies)

        public static string ZoomOf(XImage x)
        {
            if (x == null || string.IsNullOrEmpty(x.FullPath)) return null;
            string z = Path.Combine(Path.GetDirectoryName(x.FullPath), Path.GetFileNameWithoutExtension(x.FullPath) + "-zoom.png");
            try { return File.Exists(z) && new FileInfo(z).Length > 200000 ? z : null; } catch { return null; }   // KP's colour copies are ~0.5 MB; Victor's grey ones are small
        }

        /// <summary>Learn from up to max new pairs. Returns how many were added.</summary>
        public static int Study(IEnumerable<XImage> images, int max)
        {
            int added = 0;
            var m = Assistant.Mem;
            foreach (var x in images)
            {
                if (added >= max) break;
                lock (m) if (m.KpUsed.Contains(x.Id)) continue;
                string z = ZoomOf(x); if (z == null) continue;
                try
                {
                    var g = ImageLoader.Load(x.FullPath); if (g == null || g.F == null) continue;
                    float[] kp; int kw, kh;
                    using (var bmp = new Bitmap(z)) { kw = bmp.Width; kh = bmp.Height; kp = Gray(bmp); }
                    if (Math.Abs(g.W / (double)g.H - kw / (double)kh) > 0.03) continue;      // not the same picture shape
                    var feats = Features(g, kw, kh);
                    var xtx = new double[NF * NF]; var xty = new double[NF]; double yy = 0; long cnt = 0;
                    var mk = Small(g.Mask, g.W, g.H, kw, kh);
                    var row = new double[NF];
                    for (int i = 0; i < kw * kh; i += 2)
                    {
                        int px = i % kw, py = i / kw;
                        if (px < 3 || py < 3 || px >= kw - 3 || py >= kh - 3 || mk[i] > 0.01f) continue;
                        double y = kp[i]; if (y < 0.03 || y > 0.97) continue;
                        double t = Enhance.ToneInverse(y);
                        for (int f = 0; f < NF; f++) row[f] = f < NF - 1 ? feats[f][i] : 1.0;
                        for (int a = 0; a < NF; a++) { xty[a] += row[a] * t; for (int b = 0; b < NF; b++) xtx[a * NF + b] += row[a] * row[b]; }
                        yy += t * t; cnt++;
                    }
                    if (cnt < 2000) continue;
                    lock (m)
                    {
                        for (int a = 0; a < NF * NF; a++) m.KpXtX[a] += xtx[a];
                        for (int a = 0; a < NF; a++) m.KpXty[a] += xty[a];
                        m.KpYY += yy; m.KpPx += cnt; m.KpUsed.Add(x.Id);
                    }
                    added++;
                }
                catch (Exception ex) { Log.Write("Hataba could not learn KP's picture for " + x.Id, ex); }
            }
            if (added > 0) { Assistant.Save(true); Apply(); }
            return added;
        }

        /// <summary>Solve the sums and switch "Natural" to the learned weights if they fit KP better than the built-in ones.</summary>
        public static void Apply()
        {
            var m = Assistant.Mem;
            double[] A, bvec; double yy; long px; int pairs;
            lock (m) { if (m.KpXtX == null || m.KpPx < 20000) return; A = (double[])m.KpXtX.Clone(); bvec = (double[])m.KpXty.Clone(); yy = m.KpYY; px = m.KpPx; pairs = m.KpUsed.Count; }
            if (pairs < 5) return;
            double tr = 0; for (int i = 0; i < NF; i++) tr += A[i * NF + i];
            var R = (double[])A.Clone(); for (int i = 0; i < NF; i++) R[i * NF + i] += 1e-6 * tr / NF;
            var w = Solve(R, bvec, NF); if (w == null) return;
            var cur = Enhance.CurrentWeightsForKp();
            double sseNew = Sse(A, bvec, yy, w), sseCur = Sse(A, bvec, yy, cur);
            Enhance.SetKpModel(w, pairs, Math.Sqrt(Math.Max(0, sseNew / px)), Math.Sqrt(Math.Max(0, sseCur / px)), sseNew < sseCur);
        }

        static double Sse(double[] A, double[] b, double yy, double[] w)
        {
            double s = yy;
            for (int i = 0; i < NF; i++) { s -= 2 * w[i] * b[i]; for (int j = 0; j < NF; j++) s += w[i] * A[i * NF + j] * w[j]; }
            return s;
        }

        static double[] Solve(double[] A, double[] b, int n)
        {
            var M = new double[n, n + 1];
            for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) M[i, j] = A[i * n + j]; M[i, n] = b[i]; }
            for (int c = 0; c < n; c++)
            {
                int p = c; for (int r = c + 1; r < n; r++) if (Math.Abs(M[r, c]) > Math.Abs(M[p, c])) p = r;
                if (Math.Abs(M[p, c]) < 1e-12) return null;
                for (int j = 0; j <= n; j++) { var t = M[c, j]; M[c, j] = M[p, j]; M[p, j] = t; }
                for (int r = 0; r < n; r++)
                {
                    if (r == c) continue;
                    double f = M[r, c] / M[c, c];
                    for (int j = c; j <= n; j++) M[r, j] -= f * M[c, j];
                }
            }
            var x = new double[n]; for (int i = 0; i < n; i++) x[i] = M[i, n] / M[i, i];
            return x;
        }

        static float[] Gray(Bitmap b)
        {
            var o = new float[b.Width * b.Height];
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var buf = new byte[d.Stride * b.Height];
                System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, buf.Length);
                for (int y = 0; y < b.Height; y++)
                    for (int x = 0; x < b.Width; x++)
                    {
                        int i = y * d.Stride + x * 4;
                        o[y * b.Width + x] = (0.114f * buf[i] + 0.587f * buf[i + 1] + 0.299f * buf[i + 2]) / 255f;
                    }
            }
            finally { b.UnlockBits(d); }
            return o;
        }

        static float[] Small(bool[] mask, int W, int H, int w, int h)
        {
            var o = new float[w * h]; if (mask == null) return o;
            var f = new float[W * H]; for (int i = 0; i < f.Length; i++) f[i] = mask[i] ? 1 : 0;
            return Box(f, W, H, w, h);
        }

        static float[] Box(float[] a, int W, int H, int w, int h)
        {
            var o = new float[w * h];
            for (int y = 0; y < h; y++)
            {
                int y0 = y * H / h, y1 = Math.Max(y0 + 1, (y + 1) * H / h);
                for (int x = 0; x < w; x++)
                {
                    int x0 = x * W / w, x1 = Math.Max(x0 + 1, (x + 1) * W / w);
                    double s = 0; int c = 0;
                    for (int yy = y0; yy < y1; yy++) for (int xx = x0; xx < x1; xx++) { s += a[yy * W + xx]; c++; }
                    o[y * w + x] = (float)(s / c);
                }
            }
            return o;
        }

        /// <summary>Bands 2..7 and the base of the raw X-ray (same maths as the viewer), shrunk to KP's copy size.</summary>
        static float[][] Features(GrayImage g, int w, int h)
        {
            var full = Enhance.BandsForLearning(g);
            var o = new float[full.Length - 1][];
            for (int i = 1; i < full.Length; i++) o[i - 1] = Box(full[i], g.W, g.H, w, h);
            return o;
        }
    }
}
