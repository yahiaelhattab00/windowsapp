using System;
using System.Threading.Tasks;

namespace ElhattabXRay
{
    /// <summary>2D FFT (radix 2) and the Wiener deconvolution that undoes the sensor's blur.</summary>
    public static class Fft
    {
        /// <summary>Undoes a Gaussian blur of the given sigma. K keeps noise down (bigger = softer).</summary>
        public static float[] Wiener(float[] src, int w, int h, double sigma, double K)
        {
            int pad = (int)Math.Ceiling(4 * sigma) + 8;
            int W = Pow2(w + 2 * pad), H = Pow2(h + 2 * pad);
            var re = new float[W * H]; var im = new float[W * H];
            // mirrored edges all around, so the picture's borders don't ring
            Parallel.For(0, H, y =>
            {
                int sy = Mirror(y - pad, h);
                int row = y * W, srow = sy * w;
                for (int x = 0; x < W; x++) re[row + x] = src[srow + Mirror(x - pad, w)];
            });
            Transform2D(re, im, W, H, false);
            double c = -2 * Math.PI * Math.PI * sigma * sigma;
            var gx = new double[W]; var gy = new double[H];
            for (int x = 0; x < W; x++) { double f = (x < W / 2 ? x : x - W) / (double)W; gx[x] = f * f; }
            for (int y = 0; y < H; y++) { double f = (y < H / 2 ? y : y - H) / (double)H; gy[y] = f * f; }
            Parallel.For(0, H, y =>
            {
                int row = y * W;
                for (int x = 0; x < W; x++)
                {
                    double hh = Math.Exp(c * (gx[x] + gy[y]));
                    float k = (float)(hh / (hh * hh + K));
                    re[row + x] *= k; im[row + x] *= k;
                }
            });
            Transform2D(re, im, W, H, true);
            var o = new float[w * h];
            float inv = 1f / (W * H);
            Parallel.For(0, h, y =>
            {
                int row = (y + pad) * W + pad, orow = y * w;
                for (int x = 0; x < w; x++) o[orow + x] = re[row + x] * inv;
            });
            return o;
        }

        static int Mirror(int i, int n)
        {
            int p = 2 * n;
            i %= p; if (i < 0) i += p;
            return i < n ? i : p - 1 - i;
        }

        static int Pow2(int n) { int p = 1; while (p < n) p <<= 1; return p; }

        static void Transform2D(float[] re, float[] im, int W, int H, bool inverse)
        {
            var twW = Twiddles(W); var twH = Twiddles(H);
            Parallel.For(0, H, () => new float[2 * W], (y, st, buf) =>
            {
                int row = y * W;
                for (int x = 0; x < W; x++) { buf[2 * x] = re[row + x]; buf[2 * x + 1] = im[row + x]; }
                Transform(buf, W, twW, inverse);
                for (int x = 0; x < W; x++) { re[row + x] = buf[2 * x]; im[row + x] = buf[2 * x + 1]; }
                return buf;
            }, buf => { });
            Parallel.For(0, W, () => new float[2 * H], (x, st, buf) =>
            {
                for (int y = 0; y < H; y++) { buf[2 * y] = re[y * W + x]; buf[2 * y + 1] = im[y * W + x]; }
                Transform(buf, H, twH, inverse);
                for (int y = 0; y < H; y++) { re[y * W + x] = buf[2 * y]; im[y * W + x] = buf[2 * y + 1]; }
                return buf;
            }, buf => { });
        }

        static float[] Twiddles(int n)
        {
            var t = new float[n];          // cos, sin for k < n/2
            for (int k = 0; k < n / 2; k++) { double a = -2 * Math.PI * k / n; t[2 * k] = (float)Math.Cos(a); t[2 * k + 1] = (float)Math.Sin(a); }
            return t;
        }

        /// <summary>In-place FFT of interleaved complex data (re, im, re, im…).</summary>
        static void Transform(float[] d, int n, float[] tw, bool inverse)
        {
            // bit reversal
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    float t = d[2 * i]; d[2 * i] = d[2 * j]; d[2 * j] = t;
                    t = d[2 * i + 1]; d[2 * i + 1] = d[2 * j + 1]; d[2 * j + 1] = t;
                }
            }
            float sgn = inverse ? -1f : 1f;
            for (int len = 2; len <= n; len <<= 1)
            {
                int half = len >> 1, step = n / len;
                for (int i = 0; i < n; i += len)
                {
                    for (int k = 0; k < half; k++)
                    {
                        float wr = tw[2 * k * step], wi = sgn * tw[2 * k * step + 1];
                        int a = 2 * (i + k), b = 2 * (i + k + half);
                        float xr = d[b] * wr - d[b + 1] * wi, xi = d[b] * wi + d[b + 1] * wr;
                        d[b] = d[a] - xr; d[b + 1] = d[a + 1] - xi;
                        d[a] += xr; d[a + 1] += xi;
                    }
                }
            }
        }
    }
}
