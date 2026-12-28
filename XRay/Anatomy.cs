using System;
using System.Collections.Generic;
using System.Linq;

namespace ElhattabXRay
{
    /// <summary>How Hataba places an X-ray in the mouth, the way Dr. Yahia does:
    /// 1. Turned the right way (as the X-ray is shown): crowns pointing down = upper jaw, crowns up = lower jaw.
    /// 2. The main tooth is in the middle. Its distal neighbour (bigger, towards the molars) tells the side:
    ///    distal on the viewer's left = the patient's right side (labial view, as KP and Victor Ray show it).
    /// 3. What the main tooth is (molar, premolar, canine, incisor) — learned from the teeth labels.
    /// Steps 2 and 3 are learned from every X-ray the doctor labels; each one also counts mirrored
    /// (a mirrored right-side X-ray looks like a left-side one), so he learns twice as fast.</summary>
    public static class Anatomy
    {
        const int T = 24;   // small picture size

        public class Guess
        {
            public string Jaw = "", Side = "", Type = "";
            public double JawSure, SideSure, TypeSure;
            public List<string> Why = new List<string>();
            public string Teeth()
            {
                if (Jaw == "" || Side == "") return "";
                int q = Jaw == "Upper" ? (Side == "Right" ? 1 : 2) : (Side == "Left" ? 3 : 4);
                string n = Type == "Molar" ? "6 or 7" : Type == "Premolar" ? "4 or 5" : Type == "Canine" ? "3" : Type == "Incisor" ? "1 or 2" : "";
                return n == "" ? "" : string.Join(" / ", n.Split(new[] { " or " }, StringSplitOptions.None).Select(d => q + d));
            }
        }

        /// <summary>The X-ray as shown (turned and mirrored like on screen), made small, crowns always up.
        /// crownsDown: the crowns pointed down as shown (upper jaw); sure: how clear that was.</summary>
        public static byte[] Thumb(GrayImage g, int rotation, bool flip, out bool crownsDown, out double sure)
        {
            crownsDown = false; sure = 0;
            var o = ImageOps.Orient(g, rotation, flip);
            int W = o.W, H = o.H;
            // where the air (dark gaps around the crowns) is: top or bottom quarter
            var vals = new List<byte>(); for (int i = 0; i < o.Px.Length; i += 13) if (o.Mask == null || !o.Mask[i]) vals.Add(o.Px[i]);
            vals.Sort(); byte dark = vals.Count > 0 ? vals[vals.Count / 20] : (byte)20;
            double top = 0, bot = 0; int n = 0;
            for (int y = 0; y < H; y += 3)
                for (int x = 0; x < W; x += 3)
                {
                    int i = y * W + x; if (o.Mask != null && o.Mask[i]) continue;
                    if (o.Px[i] <= dark) { if (y < H / 3) top++; else if (y > 2 * H / 3) bot++; }
                    n++;
                }
            crownsDown = bot > top;
            sure = (top + bot) < 20 ? 0 : Math.Abs(top - bot) / (top + bot);
            var t = new byte[T * T];
            for (int y = 0; y < T; y++)
                for (int x = 0; x < T; x++)
                {
                    int x0 = x * W / T, x1 = Math.Max(x0 + 1, (x + 1) * W / T), yy0 = (crownsDown ? T - 1 - y : y);
                    int y0 = yy0 * H / T, y1 = Math.Max(y0 + 1, (yy0 + 1) * H / T);
                    double s = 0; int c = 0;
                    for (int yy = y0; yy < y1; yy += 2) for (int xx = x0; xx < x1; xx += 2) { s += o.Px[yy * W + xx]; c++; }
                    t[y * T + x] = (byte)(s / Math.Max(1, c));
                }
            return t;
        }

        static byte[] Mirror(byte[] t) { var m = new byte[t.Length]; for (int y = 0; y < T; y++) for (int x = 0; x < T; x++) m[y * T + x] = t[y * T + T - 1 - x]; return m; }

        static float[] Feat(byte[] t)
        {
            var f = new List<float>();
            for (int gy = 0; gy < 6; gy++) for (int gx = 0; gx < 6; gx++)
                {
                    double s = 0; for (int y = gy * 4; y < gy * 4 + 4; y++) for (int x = gx * 4; x < gx * 4 + 4; x++) s += t[y * T + x];
                    f.Add((float)(s / 16));
                }
            Norm(f, 0, f.Count);
            var hog = new float[3 * 3 * 8];
            for (int y = 1; y < T - 1; y++)
                for (int x = 1; x < T - 1; x++)
                {
                    float gx = t[y * T + x + 1] - t[y * T + x - 1], gy = t[(y + 1) * T + x] - t[(y - 1) * T + x];
                    double mag = Math.Sqrt(gx * gx + gy * gy); if (mag < 1) continue;
                    double a = Math.Atan2(gy, gx); if (a < 0) a += Math.PI;
                    int b = Math.Min(7, (int)(a / Math.PI * 8)), cx = Math.Min(2, x * 3 / T), cy = Math.Min(2, y * 3 / T);
                    hog[(cy * 3 + cx) * 8 + b] += (float)mag;
                }
            var hl = hog.ToList(); Norm(hl, 0, hl.Count);
            f.AddRange(hl.Select(v => v * 1.3f));
            return f.ToArray();
        }

        static void Norm(List<float> v, int a, int b)
        {
            double m = 0, q = 0; int n = b - a; for (int i = a; i < b; i++) m += v[i]; m /= n;
            for (int i = a; i < b; i++) q += (v[i] - m) * (v[i] - m);
            double sd = Math.Sqrt(q / n) + 1e-6; for (int i = a; i < b; i++) v[i] = (float)((v[i] - m) / sd / Math.Sqrt(n));
        }

        public static string TypeOf(int fdi)
        {
            int d = fdi % 10; return d >= 6 ? "Molar" : d >= 4 ? "Premolar" : d == 3 ? "Canine" : d >= 1 ? "Incisor" : "";
        }

        /// <summary>The main tooth of a label: the middle one of the teeth listed.</summary>
        public static int MainTooth(string teeth)
        {
            var t = ElhattabXRay.Teeth.Parse(teeth).Where(n => n % 10 >= 1 && n % 10 <= 8).OrderBy(n => n).ToList();
            return t.Count == 0 ? 0 : t[t.Count / 2];
        }

        // ---------------------------------------------------------------- learned models (with mirrored copies)
        class Model { public List<float[]> F = new List<float[]>(); public List<string> Y = new List<string>(); public List<int> G = new List<int>(); public double Acc; public int N; }
        static Model side, type; static int builtFrom = -1;
        static readonly object buildGate = new object();        // Settings and the viewer may both ask, on different threads

        static void Build() { lock (buildGate) BuildNow(); }
        static void BuildNow()
        {
            var ex = Assistant.ThumbExamples();
            if (builtFrom == ex.Count && Anatomy.side != null) return;
            Model side = new Model(), type = new Model();       // shown to the others only when ready
            int gid = 0;
            foreach (var e in ex)
            {
                byte[] t; try { t = Convert.FromBase64String(e.Thumb); } catch { continue; }
                if (t.Length != T * T) continue;
                var f = Feat(t); var fm = Feat(Mirror(t));
                if (e.Side == "Right" || e.Side == "Left")
                {
                    side.F.Add(f); side.Y.Add(e.Side); side.G.Add(gid);
                    side.F.Add(fm); side.Y.Add(e.Side == "Right" ? "Left" : "Right"); side.G.Add(gid);    // mirrored: the other side
                    side.N++;
                }
                string ty = TypeOf(e.Tooth);
                if (ty != "") { type.F.Add(f); type.Y.Add(ty); type.G.Add(gid); type.F.Add(fm); type.Y.Add(ty); type.G.Add(gid); type.N++; }
                gid++;
            }
            side.Acc = Loo(side); type.Acc = Loo(type);
            Anatomy.side = side; Anatomy.type = type; builtFrom = ex.Count;
        }

        static double Loo(Model m)
        {
            int ok = 0, n = 0;
            for (int i = 0; i < m.F.Count; i += 2) { double s; if (Vote(m, m.F[i], m.G[i], out s) == m.Y[i]) ok++; n++; }
            return n == 0 ? 0 : ok / (double)n;
        }

        static string Vote(Model m, float[] f, int skipGroup, out double sure)
        {
            sure = 0;
            var d = new List<KeyValuePair<double, string>>();
            for (int i = 0; i < m.F.Count; i++)
            {
                if (m.G[i] == skipGroup) continue;
                var a = m.F[i]; double s = 0; for (int k = 0; k < Math.Min(a.Length, f.Length); k++) { double q = a[k] - f[k]; s += q * q; }
                d.Add(new KeyValuePair<double, string>(s, m.Y[i]));
            }
            if (d.Count == 0) return "";
            d.Sort((p, q) => p.Key.CompareTo(q.Key));
            var votes = new Dictionary<string, double>();
            for (int i = 0; i < Math.Min(9, d.Count); i++) { double w = 1.0 / (0.05 + Math.Sqrt(d[i].Key)); double c; votes.TryGetValue(d[i].Value, out c); votes[d[i].Value] = c + w; }
            var best = votes.OrderByDescending(v => v.Value).First();
            sure = best.Value / votes.Values.Sum();
            return best.Key;
        }

        public static string Report()
        {
            Build();
            Func<Model, string> l = m => m.N < 8 ? m.N + " learned (starts at 8)" : m.N + " learned · right " + Math.Round(100 * m.Acc) + "%";
            return "Right / left from the distal side: " + l(side) + "\nWhich tooth (molar, premolar…): " + l(type);
        }

        /// <summary>Where this X-ray is in the mouth, with his reasons. The X-ray must be turned the right way.</summary>
        public static Guess Read(GrayImage g, XImage x)
        {
            var r = new Guess();
            if (g == null || x == null) return r;
            bool down; double sure;
            var t = Thumb(g, x.Rotation, x.FlipH, out down, out sure);
            if (sure >= 0.35)
            {
                r.Jaw = down ? "Upper" : "Lower"; r.JawSure = Math.Min(0.95, 0.6 + sure * 0.4);
                r.Why.Add(down ? "the crowns point down, so it's the upper jaw" : "the crowns point up, so it's the lower jaw");
            }
            Build();
            var f = Feat(t);
            double s;
            if (side.N >= 8 && side.Acc >= 0.65)
            {
                string sd = Vote(side, f, -1, out s);
                if (s >= 0.65) { r.Side = sd; r.SideSure = s; r.Why.Add(sd == "Right" ? "the distal (molar) side is on the left, so it's the patient's right" : "the distal (molar) side is on the right, so it's the patient's left"); }
            }
            if (type.N >= 8 && type.Acc >= 0.55)
            {
                string ty = Vote(type, f, -1, out s);
                if (s >= 0.6) { r.Type = ty; r.TypeSure = s; r.Why.Add("the main tooth in the middle looks like a " + ty.ToLower()); }
            }
            return r;
        }
    }
}
