using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ElhattabXRay
{
    /// <summary>The "Smooth" style of Hataba: a soft 3D tooth instead of pixels. His body, clothes and props are pictures
    /// (assets\hataba, drawn by tools\hataba-smooth); his face is drawn here, so his eyes follow the mouse and his mouth moves.</summary>
    public static class HatabaSmooth
    {
        /// <summary>Its place in HatabaArt.SkinNames.</summary>
        public const int Index = 6;
        public static bool On { get { return HatabaArt.Skin == Index; } }

        static readonly object gate = new object();
        static readonly Dictionary<string, Bitmap> parts = new Dictionary<string, Bitmap>(), scenes = new Dictionary<string, Bitmap>();
        static bool broken;

        /// <summary>One picture at the size asked for (null when there is no such picture).</summary>
        static Bitmap Part(string name, int w, int h)
        {
            string key = name + "|" + w + "x" + h; Bitmap b;
            if (parts.TryGetValue(key, out b)) return b;
            if (parts.Count > 250) { foreach (var v in parts.Values) if (v != null) v.Dispose(); parts.Clear(); }
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("hataba." + name + ".png"))
                if (s != null)
                    using (var full = new Bitmap(s))
                    {
                        b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                        using (var g = Graphics.FromImage(b))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(full, new Rectangle(0, 0, w, h), 0, 0, full.Width, full.Height, GraphicsUnit.Pixel);
                        }
                    }
            parts[key] = b;
            return b;
        }
        public static bool Has(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("hataba." + name + ".png")) return s != null;
        }

        /// <summary>What his arms do for each thing he holds.</summary>
        static readonly Dictionary<string, string> hands = new Dictionary<string, string>
        {
            { "book1", "hold" }, { "book2", "hold" }, { "sandwich", "hold" }, { "kahk", "hold" }, { "cup", "side" }, { "fanoos", "side" }, { "umbrella", "side" },
            { "sip", "mouth" }, { "brush1", "mouth" }, { "brush2", "mouth" }, { "film", "mouth" }, { "dumb1", "lift1" }, { "dumb2", "lift2" }, { "cloth1", "wipe1" }, { "cloth2", "wipe2" },
        };
        internal static readonly string[] Poses = { "rest", "wave", "wave2", "up", "out", "chin", "shy", "hold", "side", "mouth", "lift1", "lift2", "wipe1", "wipe2" };

        static string Pose(string face, bool waving, string[] wear, int hop)
        {
            string p;
            if (wear != null) for (int i = wear.Length - 1; i >= 0; i--) if (hands.TryGetValue(wear[i], out p)) return p;
            if (waving) return hop % 2 == 0 ? "wave" : "wave2";
            switch (face)
            {
                case "party": return "up"; case "think": return "chin"; case "shy": case "love": return "shy";
                case "alert": case "shock": return "out"; default: return "rest";
            }
        }

        /// <summary>Draws him in r. False when the pictures can't be used (the pixel Hataba is drawn then).
        /// frame is HatabaArt's: a face name, then "~talk" and "~eyeX,Y".</summary>
        public static bool Draw(Graphics g, RectangleF r, string frame, bool waving, string[] wear, int hop, bool flip)
        {
            if (broken) return false;
            try
            {
                float k = Math.Min(r.Width / HatabaArt.CW, r.Height / HatabaArt.CH);
                int w = Math.Max(1, (int)Math.Round(HatabaArt.CW * k)), h = Math.Max(1, (int)Math.Round(HatabaArt.CH * k));
                lock (gate)
                {
                    var b = Scene(frame, waving, wear, hop, flip, w, h);
                    if (b == null) { broken = true; return false; }
                    g.DrawImage(b, new Rectangle((int)Math.Round(r.X + (r.Width - w) / 2), (int)Math.Round(r.Y + r.Height - h), w, h), 0, 0, w, h, GraphicsUnit.Pixel);
                }
                return true;
            }
            catch (Exception ex) { broken = true; Log.Write("Hataba's smooth style", ex); return false; }
        }

        static Bitmap Scene(string frame, bool waving, string[] wear, int hop, bool flip, int w, int h)
        {
            var bits = frame.Split('~'); string face = bits[0]; bool talk = bits.Contains("talk"); int ex = 0, ey = 0;
            foreach (var p in bits) if (p.StartsWith("eye")) { var xy = p.Substring(3).Split(','); int.TryParse(xy[0], out ex); int.TryParse(xy[1], out ey); }
            string pose = Pose(face, waving, wear, hop);
            string key = frame + "|" + pose + "|" + string.Join(",", wear ?? new string[0]) + "|" + hop + "|" + flip + "|" + w + "x" + h;
            Bitmap b; if (scenes.TryGetValue(key, out b)) return b;
            var body = Part("body_" + pose, w, h); if (body == null) return null;
            if (scenes.Count > 150) { foreach (var v in scenes.Values) v.Dispose(); scenes.Clear(); }
            b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(b))
            {
                float u = w / (float)HatabaArt.CW; int up = (int)Math.Round(hop * u);
                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                // his shadow stays on the floor and shrinks when he hops
                float sw = 17 - hop, sx = (HatabaArt.CW - sw) / 2f;
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(sx * u, 32.9f * u, sw * u, 2.6f * u);
                    using (var br = new PathGradientBrush(path) { CenterColor = Color.FromArgb(110, 40, 32, 24), SurroundColors = new[] { Color.FromArgb(0, 40, 32, 24) } }) g.FillPath(br, path);
                }
                g.DrawImage(body, new Rectangle(0, -up, w, h), 0, 0, w, h, GraphicsUnit.Pixel);
                var st = g.Save(); g.TranslateTransform(0, -up); g.ScaleTransform(u, u); Face(g, face, talk, ex, ey); g.Restore(st);
                if (wear != null)
                    foreach (var name in wear)
                    {
                        var p = Part(name, w, h);
                        if (p != null) g.DrawImage(p, new Rectangle(0, -up, w, h), 0, 0, w, h, GraphicsUnit.Pixel);
                    }
            }
            if (flip) b.RotateFlip(RotateFlipType.RotateNoneFlipX);
            scenes[key] = b;
            return b;
        }

        // ---------------------------------------------------------------- his face, in canvas units (32 x 36)
        const float EX = 2.79f, EY = 21.35f, MY = 23.4f, Mid = 16f;
        static readonly Color Ink = Color.FromArgb(34, 26, 25), Lip = Color.FromArgb(112, 48, 46), Tongue = Color.FromArgb(222, 74, 78), Skin = Color.FromArgb(247, 232, 214);

        static void Dot(Graphics g, Color c, float x, float y, float rx, float ry) { using (var b = new SolidBrush(c)) g.FillEllipse(b, x - rx, y - ry, 2 * rx, 2 * ry); }
        static void Line(Graphics g, Color c, float width, params PointF[] p)
        {
            using (var pen = new Pen(c, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                if (p.Length > 2) g.DrawCurve(pen, p, 0.6f); else g.DrawLines(pen, p);
        }
        static PointF P(float x, float y) { return new PointF(x, y); }
        /// <summary>A curved line; bend above 0 smiles, below 0 frowns.</summary>
        static void Arc(Graphics g, Color c, float x, float y, float half, float bend, float width = 0.42f) { Line(g, c, width, P(x - half, y - bend / 2), P(x, y + bend / 2), P(x + half, y - bend / 2)); }
        static void Eye(Graphics g, float x, float y, float s, float dx, float dy)
        {
            x += dx * 0.45f; y += dy * 0.4f;
            Dot(g, Ink, x, y, 0.92f * s, 1.16f * s); Dot(g, Color.White, x - 0.28f * s, y - 0.44f * s, 0.29f * s, 0.34f * s); Dot(g, Color.FromArgb(120, 255, 255, 255), x + 0.3f * s, y + 0.5f * s, 0.16f * s, 0.16f * s);
        }
        static void Eyes(Graphics g, float s, float dx, float dy) { Eye(g, Mid - EX, EY, s, dx, dy); Eye(g, Mid + EX, EY, s, dx, dy); }
        /// <summary>Half closed: a lid over the top of each eye.</summary>
        static void Lids(Graphics g, float dx, float dy)
        {
            Eyes(g, 1, dx, dy);
            foreach (var x in new[] { Mid - EX, Mid + EX })
            {
                using (var b = new SolidBrush(Skin)) g.FillRectangle(b, x - 1.6f, EY - 1.9f, 3.2f, 1.75f);
                Line(g, Ink, 0.42f, P(x - 1.15f, EY - 0.12f), P(x + 1.15f, EY - 0.12f));
            }
        }
        static void Closed(Graphics g, float bend) { Arc(g, Ink, Mid - EX, EY, 1.05f, bend, 0.46f); Arc(g, Ink, Mid + EX, EY, 1.05f, bend, 0.46f); }
        /// <summary>Eyebrows; tilt above 0 is angry, below 0 is worried.</summary>
        static void Brows(Graphics g, float tilt, float up = 0)
        {
            float y = EY - 2.0f - up;
            Line(g, Ink, 0.4f, P(Mid - EX - 1, y - tilt), P(Mid - EX + 1, y + tilt)); Line(g, Ink, 0.4f, P(Mid + EX - 1, y + tilt), P(Mid + EX + 1, y - tilt));
        }
        static void Open(Graphics g, float rx, float ry)
        {
            using (var p = new GraphicsPath())
            {
                p.AddEllipse(Mid - rx, MY - ry + 0.2f, 2 * rx, 2 * ry);
                using (var b = new SolidBrush(Lip)) g.FillPath(b, p);
                var st = g.Save(); g.SetClip(p, CombineMode.Intersect); Dot(g, Tongue, Mid, MY + ry * 0.95f, rx * 0.75f, ry * 0.6f); g.Restore(st);
            }
        }
        static void Cheeks(Graphics g, Color c) { Dot(g, c, Mid - 4.85f, 23.26f, 1.45f, 0.95f); Dot(g, c, Mid + 4.85f, 23.26f, 1.45f, 0.95f); }
        static void Drop(Graphics g, float x, float y, float s)
        {
            using (var p = new GraphicsPath())
            {
                p.AddBezier(P(x, y - 1.5f * s), P(x + 0.4f * s, y - 0.6f * s), P(x + 0.8f * s, y - 0.2f * s), P(x + 0.8f * s, y + 0.3f * s));
                p.AddArc(x - 0.8f * s, y - 0.5f * s, 1.6f * s, 1.6f * s, 0, 180);
                p.AddBezier(P(x - 0.8f * s, y + 0.3f * s), P(x - 0.8f * s, y - 0.2f * s), P(x - 0.4f * s, y - 0.6f * s), P(x, y - 1.5f * s));
                using (var b = new SolidBrush(Color.FromArgb(96, 180, 232))) g.FillPath(b, p);
            }
            Dot(g, Color.FromArgb(210, 255, 255, 255), x - 0.25f * s, y + 0.1f * s, 0.16f * s, 0.24f * s);
        }
        static void Heart(Graphics g, float x, float y, float s)
        {
            using (var p = new GraphicsPath())
            {
                p.AddBezier(P(x, y + 1.2f * s), P(x - 2.1f * s, y - 0.2f * s), P(x - 1.1f * s, y - 1.7f * s), P(x, y - 0.6f * s));
                p.AddBezier(P(x, y - 0.6f * s), P(x + 1.1f * s, y - 1.7f * s), P(x + 2.1f * s, y - 0.2f * s), P(x, y + 1.2f * s));
                using (var b = new SolidBrush(Color.FromArgb(222, 52, 74))) g.FillPath(b, p);
            }
            Dot(g, Color.FromArgb(200, 255, 255, 255), x - 0.55f * s, y - 0.45f * s, 0.2f * s, 0.2f * s);
        }

        static void Face(Graphics g, string face, bool talk, float dx, float dy)
        {
            Action mouth = () => Arc(g, Lip, Mid, MY, 1.15f, 0.75f);
            switch (face)
            {
                case "blink": Closed(g, 0.35f); break;
                case "happy": Eyes(g, 1.04f, dx, dy); mouth = () => Open(g, 1.15f, 0.8f); break;
                case "party": Closed(g, -1.15f); mouth = () => Open(g, 1.4f, 1.0f); break;
                case "think": Eyes(g, 1, dx == 0 ? 0.6f : dx, dy == 0 ? -0.9f : dy); Brows(g, 0, 0.25f); mouth = () => Arc(g, Lip, Mid - 0.4f, MY, 0.6f, 0.3f); break;
                case "alert":
                    Eyes(g, 1.18f, dx, dy); Brows(g, -0.12f, 0.45f); mouth = () => Open(g, 0.62f, 0.72f);
                    Line(g, Color.FromArgb(214, 52, 60), 1.35f, P(29, 5.2f), P(28.7f, 8.6f)); Dot(g, Color.FromArgb(214, 52, 60), 28.5f, 11, 0.8f, 0.8f); break;
                case "shock": Eyes(g, 1.25f, dx, dy); Brows(g, -0.2f, 0.6f); mouth = () => Open(g, 0.95f, 1.25f); break;
                case "sleep": Closed(g, 0.85f); mouth = () => Arc(g, Lip, Mid, MY, 0.55f, 0.3f); break;
                case "sleepy": Lids(g, dx, dy); mouth = () => Open(g, 0.5f, 0.45f); break;
                case "bored": Lids(g, dx, dy); mouth = () => Line(g, Lip, 0.42f, P(Mid - 0.9f, MY), P(Mid + 0.9f, MY)); break;
                case "sad": Eyes(g, 1, dx, dy == 0 ? 0.4f : dy); Brows(g, -0.45f); Drop(g, Mid - EX - 0.9f, 23.4f, 0.75f); mouth = () => Arc(g, Lip, Mid, MY + 0.2f, 1.05f, -0.7f); break;
                case "sick":
                    Cheeks(g, Color.FromArgb(120, 126, 190, 110)); Lids(g, 0, 0); Brows(g, -0.35f, 0.4f);
                    mouth = () => Line(g, Lip, 0.42f, P(Mid - 1.2f, MY), P(Mid - 0.6f, MY - 0.35f), P(Mid, MY), P(Mid + 0.6f, MY - 0.35f), P(Mid + 1.2f, MY)); break;
                case "sweat": Eyes(g, 1, dx, dy); Brows(g, -0.35f); Drop(g, 23.2f, 19.6f, 1.1f); mouth = () => Line(g, Lip, 0.42f, P(Mid - 1, MY), P(Mid - 0.35f, MY - 0.3f), P(Mid + 0.35f, MY + 0.2f), P(Mid + 1, MY - 0.1f)); break;
                case "love": Cheeks(g, Color.FromArgb(70, 240, 90, 100)); Heart(g, Mid - EX, EY, 1.05f); Heart(g, Mid + EX, EY, 1.05f); mouth = () => Open(g, 1.0f, 0.7f); break;
                case "angry": Cheeks(g, Color.FromArgb(120, 226, 60, 50)); Eyes(g, 1, dx, dy); Brows(g, 0.55f, -0.35f); mouth = () => Arc(g, Lip, Mid, MY + 0.2f, 1.1f, -0.75f); break;
                case "shy": Cheeks(g, Color.FromArgb(110, 240, 96, 104)); Eyes(g, 0.95f, dx == 0 ? 0.8f : dx, dy == 0 ? 0.6f : dy); mouth = () => Arc(g, Lip, Mid, MY, 0.55f, 0.35f); break;
                default: Eyes(g, 1, dx, dy); break;
            }
            if (talk) Open(g, 1.0f, 0.85f); else mouth();
        }

        /// <summary>Every face, outfit and prop on one picture, on light and dark, to look at (build check).
        /// Returns the names in the pixel Hataba that have no smooth picture.</summary>
        internal static List<string> Sheet(string path, IEnumerable<string> faces, IEnumerable<string> things)
        {
            var missing = things.Where(n => !Has(n)).Concat(Poses.Where(p => !Has("body_" + p))).ToList();
            var all = faces.Select(f => Tuple.Create(f, (string[])null)).Concat(things.Select(n => Tuple.Create("idle", new[] { n }))).Concat(new[] { Tuple.Create("wave", (string[])null), Tuple.Create("idle~talk", (string[])null), Tuple.Create("idle~eye-1,1", (string[])null) }).ToList();
            int cw = 128, ch = 160, cols = 12, rows = (all.Count + cols - 1) / cols;
            using (var bmp = new Bitmap(cw * cols, ch * rows))
            using (var g = Graphics.FromImage(bmp))
            using (var f = new Font("Segoe UI", 8f))
            {
                g.Clear(Color.FromArgb(253, 253, 248));
                for (int i = 0; i < all.Count; i++)
                {
                    int x = i % cols * cw, y = i / cols * ch; bool dark = (i % cols + i / cols) % 4 == 3;
                    if (dark) using (var b = new SolidBrush(Color.FromArgb(20, 24, 22))) g.FillRectangle(b, x, y, cw, ch);
                    string face = all[i].Item1; bool wave = face == "wave";
                    lock (gate) { var s = Scene(wave ? "happy" : face, wave, all[i].Item2, 0, false, cw, 144); if (s == null) missing.Add(face); else g.DrawImage(s, new Rectangle(x, y, cw, 144), 0, 0, cw, 144, GraphicsUnit.Pixel); }
                    using (var b = new SolidBrush(dark ? Color.White : Color.Black)) g.DrawString(all[i].Item2 == null ? face : all[i].Item2[0], f, b, x + 4, y + 143);
                }
                bmp.Save(path, ImageFormat.Png);
            }
            return missing;
        }
    }
}
