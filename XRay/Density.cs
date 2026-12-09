using System;
using System.Collections.Generic;
using System.Drawing;

namespace ElhattabXRay
{
    /// <summary>Bone density read from the X-ray, with an ESTIMATED Misch class (D1–D5).
    /// A periapical X-ray has no Hounsfield units, so the grey value is measured against references in the same picture
    /// (air = the darkest 2%, enamel/metal = the brightest 0.5%) and put on an HU-like scale (air −1000, top +2000).
    /// Misch: D1 &gt; 1250, D2 850–1250, D3 350–850, D4 150–350, D5 &lt; 150. Only a guide; CBCT gives real HU.</summary>
    public static class Density
    {
        public static readonly string[] Names = { "D1", "D2", "D3", "D4", "D5" };
        public static readonly string[] Words = { "dense cortical", "thick cortical, coarse trabecular", "thin cortical, fine trabecular", "fine trabecular", "very soft, poorly mineralised" };
        public static readonly Color[] Colors = { Color.FromArgb(198, 40, 40), Color.FromArgb(239, 131, 58), Color.FromArgb(232, 197, 71), Color.FromArgb(93, 181, 107), Color.FromArgb(74, 144, 217) };

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GrayImage, float[]> refs = new System.Runtime.CompilerServices.ConditionalWeakTable<GrayImage, float[]>();

        static float[] Refs(GrayImage g)
        {
            float[] r;
            if (refs.TryGetValue(g, out r)) return r;
            var s = new List<float>(g.W * g.H / 4 + 1);
            for (int i = 0; i < g.W * g.H; i += 4) if (g.Mask == null || !g.Mask[i]) s.Add(Raw(g, i));
            s.Sort();
            float lo = s.Count > 0 ? s[(int)(s.Count * 0.02)] : 0, hi = s.Count > 0 ? s[Math.Min(s.Count - 1, (int)(s.Count * 0.995))] : 1;
            if (hi <= lo) hi = lo + 1e-3f;
            r = new[] { lo, hi };
            try { refs.Add(g, r); } catch { }
            return r;
        }

        static float Raw(GrayImage g, int i) { return g.F != null ? g.F[i] : g.Px[i] / 255f; }

        /// <summary>0 = air … 1 = enamel/metal.</summary>
        public static double Rel(GrayImage g, int i) { var r = Refs(g); return Math.Max(0, Math.Min(1.1, (Raw(g, i) - r[0]) / (r[1] - r[0]))); }
        public static double Hu(double rel) { return -1000 + 3000 * rel; }

        /// <summary>0..4 for D1..D5, or -1 for soft tissue / air.</summary>
        public static int Class(double hu)
        {
            if (hu > 1250) return 0;
            if (hu > 850) return 1;
            if (hu > 350) return 2;
            if (hu > 150) return 3;
            if (hu > -300) return 4;
            return -1;
        }

        public static string Describe(double rel)
        {
            double hu = Hu(rel); int c = Class(hu);
            return "Density " + Math.Round(Math.Min(1, rel) * 100) + "%  ·  ≈ " + Math.Round(hu / 10) * 10 + " HU-eq  ·  " + (c < 0 ? "soft tissue / air" : Names[c] + " (estimate)");
        }

        /// <summary>Mean density in a box of the original file: "D2 · 63% ± 4 · ≈ 880 HU-eq".</summary>
        public static string Box(GrayImage g, double x0, double y0, double x1, double y1, out int cls)
        {
            cls = -1;
            int ax = (int)Math.Max(0, Math.Min(x0, x1)), bx = (int)Math.Min(g.W - 1, Math.Max(x0, x1));
            int ay = (int)Math.Max(0, Math.Min(y0, y1)), by = (int)Math.Min(g.H - 1, Math.Max(y0, y1));
            double sum = 0, sq = 0; int n = 0;
            for (int y = ay; y <= by; y++)
                for (int x = ax; x <= bx; x++)
                {
                    int i = y * g.W + x;
                    if (g.Mask != null && g.Mask[i]) continue;
                    double v = Rel(g, i); sum += v; sq += v * v; n++;
                }
            if (n == 0) return "";
            double mean = sum / n, sd = Math.Sqrt(Math.Max(0, sq / n - mean * mean));
            double hu = Hu(mean); cls = Class(hu);
            return (cls < 0 ? "soft tissue" : Names[cls]) + " · " + Math.Round(mean * 100) + "% ± " + Math.Round(sd * 100) + " · ≈ " + Math.Round(hu / 10) * 10 + " HU-eq";
        }

        /// <summary>The density map: grey = density (smoothed), coloured later by class (palette).</summary>
        public static GrayImage Map(GrayImage g)
        {
            int n = g.W * g.H;
            var f = new float[n];
            for (int i = 0; i < n; i++) f[i] = (float)Rel(g, i);
            f = Enhance.Gauss(f, g.W, g.H, 2.5);
            var o = new GrayImage(g.W, g.H) { Mask = g.Mask };
            for (int i = 0; i < n; i++) { int v = (int)(f[i] * 255 + 0.5f); o.Px[i] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v); }
            if (g.Mask != null) for (int i = 0; i < n; i++) if (g.Mask[i]) o.Px[i] = 0;
            return o;
        }

        /// <summary>Palette colour for a map grey level: class colour over the grey.</summary>
        public static Color MapColor(int i)
        {
            if (i == 0) return Color.Black;
            int c = Class(Hu(i / 255.0));
            int gr = Math.Min(255, (int)(i * 0.9));
            if (c < 0) return Color.FromArgb(gr / 2, gr / 2, gr / 2);
            var k = Colors[c];
            Func<int, int, int> mix = (a, b) => (int)(a * 0.65 + b * 0.35);
            return Color.FromArgb(mix(k.R, gr), mix(k.G, gr), mix(k.B, gr));
        }
    }
}

namespace ElhattabXRay
{
    using System.Drawing.Drawing2D;
    using System.Windows.Forms;

    /// <summary>D1 … D5 colour key for the density map.</summary>
    public class DensityLegend : Control
    {
        public DensityLegend() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            float w = (Width - 4) / 5f;
            for (int i = 0; i < 5; i++)
            {
                var r = new RectangleF(i * w + 2, 2, w - 4, 18);
                using (var p = Theme.Round(r, 6)) using (var b = new SolidBrush(Density.Colors[i])) g.FillPath(b, p);
                TextRenderer.DrawText(g, Density.Names[i], Theme.Caps, Rectangle.Round(r), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            TextRenderer.DrawText(g, "Estimate from the X-ray, not CBCT HU", Theme.Small, new Rectangle(0, 22, Width, 18), Theme.VDim, TextFormatFlags.Left);
        }
    }
}
