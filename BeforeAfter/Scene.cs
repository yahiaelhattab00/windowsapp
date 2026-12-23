using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace ElhattabBeforeAfter
{
    /// <summary>Draws the Gold Line design: the preview, the saved picture and every video frame all come from here, so they always match.
    /// Places are in a 1920 x 1080 page. Slow parts (shadows, text, photos) are drawn once into layers and reused for every frame.</summary>
    public class Scene
    {
        public const double W = 1920, H = 1080, Q = 780, Top = 32, LeftB = 94, LeftA = 1046, Round = 18, LogoX = 742, LogoY = 846, LogoK = .30;
        const double JoinX = LogoX + 746 * LogoK, JoinY = LogoY + 66 * LogoK;     // where the gold line becomes the tall stem of the H

        class Layer { public ImageSource Img; public Rect Box; }
        readonly double _s;
        string _dKey; Layer _bg, _line, _logo, _name, _lb, _la, _shadeB, _shadeA; Geometry _nameGeo; double _labelAW;
        readonly Dictionary<string, Layer> _titles = new Dictionary<string, Layer>();
        readonly Dictionary<string, BitmapSource> _photos = new Dictionary<string, BitmapSource>(); readonly List<string> _photoOrder = new List<string>();

        /// <param name="scale">1 = 1920x1080, 2 = 3840x2160</param>
        public Scene(double scale) { _s = scale; }
        public int PixelW { get { return (int)(W * _s); } }
        public int PixelH { get { return (int)(H * _s); } }

        public static Rect PanelRect(bool after) { return new Rect(after ? LeftA : LeftB, Top, Q, Q); }

        // ---------------- colours, fonts, shapes ----------------
        static Color Hex(string h) { return (Color)ColorConverter.ConvertFromString(h); }
        static SolidColorBrush Br(string h) { var b = new SolidColorBrush(Hex(h)); b.Freeze(); return b; }
        static LinearGradientBrush Lin(Point a, Point b, params object[] stops)
        {
            var g = new LinearGradientBrush { StartPoint = a, EndPoint = b, MappingMode = BrushMappingMode.Absolute };
            for (int i = 0; i < stops.Length; i += 2) g.GradientStops.Add(new GradientStop(Hex((string)stops[i]), Convert.ToDouble(stops[i + 1])));
            g.Freeze(); return g;
        }

        static readonly Dictionary<string, Typeface> _faces = new Dictionary<string, Typeface>();
        static Typeface Face(string name)
        {
            lock (_faces)
            {
                Typeface t; if (_faces.TryGetValue(name, out t)) return t;
                var dir = new Uri(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fonts") + Path.DirectorySeparatorChar);
                t = new Typeface(new FontFamily(dir, "./#EHBA " + name), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                GlyphTypeface g; if (!t.TryGetGlyphTypeface(out g) || !g.FamilyNames.Values.Any(v => v.Contains("EHBA"))) throw new InvalidOperationException("The app's font \"" + name + "\" is missing. Please install the app again.");
                return _faces[name] = t;
            }
        }
        static bool IsArabic(string s) { return s.Any(c => c >= 0x0590 && c <= 0x08FF || c >= 0xFB1D && c <= 0xFEFF); }

        /// <summary>Text as a shape: its ink starts (or ends) at x and it stands on the line y; it shrinks if wider than max.</summary>
        static Geometry Text(string s, string face, double size, double x, double y, bool right, double max)
        {
            s = (s ?? "").Trim(); if (s.Length == 0) return Geometry.Empty;
            var ft = new FormattedText(s, CultureInfo.GetCultureInfo(IsArabic(s) ? "ar-EG" : "en-US"), IsArabic(s) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, Face(face), size, Brushes.White, 1.0);
            var g = ft.BuildGeometry(new Point(0, 0)); var b = g.Bounds; if (b.IsEmpty) return Geometry.Empty;
            double k = Math.Min(1, max / b.Width), base0 = ft.Baseline;
            var m = Matrix.Identity; m.Translate(right ? -b.Right : -b.Left, -base0); m.Scale(k, k); m.Translate(x, y);
            var t = g.Clone(); t.Transform = new MatrixTransform(m); var flat = t.GetFlattenedPathGeometry(.05, ToleranceType.Absolute); flat.FillRule = FillRule.Nonzero; flat.Freeze(); return flat;
        }

        static string Res(string n) { using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(n))) return r.ReadToEnd(); }
        static readonly Lazy<Geometry> Mark = new Lazy<Geometry>(() => LogoPart("mark.txt")), Word = new Lazy<Geometry>(() => LogoPart("word.txt"));
        static Geometry LogoPart(string n)
        {
            var g = Geometry.Parse(Res(n)).Clone(); g.Transform = new MatrixTransform(LogoK, 0, 0, LogoK, LogoX - 70 * LogoK, LogoY - 84 * LogoK); g.Freeze(); return g;
        }

        static readonly Lazy<Geometry[]> Pen = new Lazy<Geometry[]>(MakePen);
        static Geometry[] MakePen()
        {
            // two curves, thick in the belly and thin at the ends, like the logo's own pen stroke
            var c = new List<Point>();
            Action<Point, Point, Point, Point, int, bool> bez = (a, b, d, e, n, skip) =>
            {
                for (int i = skip ? 1 : 0; i < n; i++) { double t = i / (double)(n - 1), u = 1 - t; c.Add(new Point(u * u * u * a.X + 3 * u * u * t * b.X + 3 * u * t * t * d.X + t * t * t * e.X, u * u * u * a.Y + 3 * u * u * t * b.Y + 3 * u * t * t * d.Y + t * t * t * e.Y)); }
            };
            bez(new Point(938, -14), new Point(893, 130), new Point(886, 285), new Point(934, 436), 46, false);
            bez(new Point(934, 436), new Point(976, 566), new Point(JoinX + 66.5, JoinY - 190), new Point(JoinX, JoinY), 52, true);
            int m = c.Count; var len = new double[m]; for (int i = 1; i < m; i++) len[i] = len[i - 1] + (c[i] - c[i - 1]).Length;
            double[] ks = { 0, .22, .5, .72, .9, 1 }, vs = { 7, 15, 24, 19, 9.5, 7.7 }; var raw = new double[m];
            for (int i = 0; i < m; i++) { double s = len[i] / len[m - 1]; int k = 0; while (k < 4 && s > ks[k + 1]) k++; raw[i] = vs[k] + (vs[k + 1] - vs[k]) * (s - ks[k]) / (ks[k + 1] - ks[k]); }
            var wd = new double[m]; for (int i = 0; i < m; i++) { double sum = 0; for (int j = -6; j <= 6; j++) sum += raw[Math.Max(0, Math.Min(m - 1, i + j))]; wd[i] = sum / 13; }
            Func<double, double, Geometry> ribbon = (p, q) =>
            {
                var a = new List<Point>(); var b = new List<Point>();
                for (int i = 0; i < m; i++) { var d = c[Math.Min(m - 1, i + 1)] - c[Math.Max(0, i - 1)]; d.Normalize(); var n = new Vector(-d.Y, d.X); a.Add(c[i] + n * wd[i] * p); b.Add(c[i] + n * wd[i] * q); }
                b.Reverse(); a.AddRange(b); var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(a[0], true, true); x.PolyLineTo(a.Skip(1).ToList(), true, true); }
                g.Freeze(); return g;
            };
            return new[] { ribbon(.5, -.5), ribbon(.30, .12) };
        }

        // ---------------- layers ----------------
        Layer Bake(Rect box, Action<DrawingContext> draw, Effect fx = null)
        {
            // whole pixels, so layers land exactly where they were drawn
            double x = Math.Floor(box.X), y = Math.Floor(box.Y), w = Math.Ceiling(box.Right) - x, h = Math.Ceiling(box.Bottom) - y;
            var v = new DrawingVisual(); if (fx != null) v.Effect = fx; using (var dc = v.RenderOpen()) draw(dc);
            var root = new ContainerVisual { Transform = new MatrixTransform(_s, 0, 0, _s, -x * _s, -y * _s) }; root.Children.Add(v);
            var rt = new RenderTargetBitmap((int)Math.Round(w * _s), (int)Math.Round(h * _s), 96, 96, PixelFormats.Pbgra32); rt.Render(root); rt.Freeze();
            return new Layer { Img = rt, Box = new Rect(x, y, w, h) };
        }
        static Effect Shadow(double depth, double blur, double op) { var e = new DropShadowEffect { Color = Colors.Black, Direction = 270, ShadowDepth = depth, BlurRadius = blur, Opacity = op, RenderingBias = RenderingBias.Quality }; e.Freeze(); return e; }
        static Rect Grow(Rect r, double d) { if (r.IsEmpty) return new Rect(0, 0, 1, 1); r.Inflate(d, d); return r; }

        static readonly string[][] Backs = { new[] { "#3A5A47", "#263D30", "#131F18" }, new[] { "#2B2B2D", "#19191B", "#08080A" }, new[] { "#2C4468", "#1B2C47", "#0C1526" } };

        void Prepare(Design d)
        {
            string key = d.Key(); if (key == _dKey) return;
            var cols = Backs[Math.Max(0, Math.Min(2, d.Background))];
            _bg = Bake(new Rect(0, 0, W, H), dc =>
            {
                var r = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = new Point(960, H * 1.04), GradientOrigin = new Point(960, H * 1.04), RadiusX = 1500, RadiusY = 900 };
                r.GradientStops.Add(new GradientStop(Hex(cols[0]), 0)); r.GradientStops.Add(new GradientStop(Hex(cols[1]), .45)); r.GradientStops.Add(new GradientStop(Hex(cols[2]), 1));
                dc.DrawRectangle(r, null, new Rect(0, 0, W, H));
                double max = d.ShowQr ? 390 : 600;
                dc.DrawGeometry(Brushes.White, null, Text(d.Follow, "Medium", 34, 98, 984.3, false, max));
                dc.DrawGeometry(Br("#E8D193"), null, Text(d.Handle, "Text", 36, 98, 1030.5, false, max));
                if (d.ShowQr && !string.IsNullOrWhiteSpace(d.QrLink))
                {
                    dc.DrawRoundedRectangle(Brushes.White, null, new Rect(512, 842, 180, 180), 14, 14);
                    bool[,] q; try { q = QrCode.Make(d.QrLink.Trim()); } catch { q = null; }
                    if (q != null)
                    {
                        int n = q.GetLength(0); double u = 148.0 / n; var g = new StreamGeometry { FillRule = FillRule.Nonzero };
                        using (var x = g.Open()) for (int r0 = 0; r0 < n; r0++) for (int c0 = 0; c0 < n; c0++) if (q[r0, c0])
                                    {
                                        int e = c0; while (e + 1 < n && q[r0, e + 1]) e++;       // one bar per run, so no hairlines between squares
                                        x.BeginFigure(new Point(528 + c0 * u, 858 + r0 * u), true, true);
                                        x.PolyLineTo(new[] { new Point(528 + (e + 1) * u, 858 + r0 * u), new Point(528 + (e + 1) * u, 858 + (r0 + 1) * u + .06), new Point(528 + c0 * u, 858 + (r0 + 1) * u + .06) }, false, false); c0 = e;
                                    }
                        dc.DrawGeometry(Br("#16241C"), null, g);
                    }
                }
            });
            var gold = Lin(new Point(0, 0), new Point(0, JoinY), "#8E7434", 0, "#CBAE5C", .2, "#E9D391", .42, "#BE9F48", .66, "#D2B460", 1);
            _line = Bake(new Rect(850, -4, 200, 900), dc => { dc.DrawGeometry(gold, null, Pen.Value[0]); dc.DrawGeometry(Br("#8CFFF3CB"), null, Pen.Value[1]); }, Shadow(5, 20, .45));
            _logo = Bake(new Rect(736, 838, 450, 212), dc => { dc.DrawGeometry(Br("#D2B460"), null, Mark.Value); dc.DrawGeometry(Brushes.White, null, Word.Value); });

            double k = Math.Max(40, Math.Min(130, d.NameSize)) / 100;
            _nameGeo = d.NameStyle == 0 ? Text(d.Name, "Signature", 74 * k, 1822, 1036, true, 628) : Text(d.Name, "Medium", 56 * k, 1822, 1030, true, 628);
            var b = Grow(_nameGeo.Bounds, 0);
            Brush ink = d.NameStyle == 2 ? (Brush)Brushes.White : d.NameStyle == 1 ? Lin(new Point(0, b.Top), new Point(0, b.Bottom), "#F8EDC8", 0, "#E6CB7E", 1) : Lin(new Point(0, b.Top), new Point(0, b.Bottom), "#F6E7B4", .05, "#E3C878", .42, "#B8954A", .64, "#EBD48F", .9);
            _name = Bake(Grow(b, 24), dc => dc.DrawGeometry(ink, null, _nameGeo), Shadow(3, 9, .5));

            var lb = Text(d.LabelBefore, "Light", 92, 98, 912.5, false, 380); var la = Text(d.LabelAfter, "Bold", 92, 1822, 912.5, true, 330);
            _labelAW = la.IsEmpty() ? 0 : la.Bounds.Width;
            _lb = Bake(Grow(lb.Bounds, 4), dc => dc.DrawGeometry(Br("#E6ECE7"), null, lb)); _la = Bake(Grow(la.Bounds, 4), dc => dc.DrawGeometry(Brushes.White, null, la));
            if (_shadeB == null)
            {
                Func<bool, Layer> shade = a =>
                {
                    var r = PanelRect(a);
                    return Bake(new Rect(r.X - 80, -30, Q + 160, 970), dc => dc.DrawRoundedRectangle(Br("#0B120E"), null, Grow(r, 2), Round + 2, Round + 2), Shadow(26, 60, .5));
                };
                _shadeB = shade(false); _shadeA = shade(true);
            }
            _titles.Clear(); _dKey = key;
        }

        Layer TitleLayer(string title)
        {
            Layer l; if (_titles.TryGetValue(title ?? "", out l)) return l;
            double right = 1822 - (_labelAW > 0 ? _labelAW + 36 : 0);
            double room = right - 1196; var g = Text(title, "Medium", 52, right, 900.4, true, room);
            int cut = Halfway(title); // a long name goes on two lines instead of getting too small to read
            if (cut > 0 && !g.IsEmpty() && Text(title, "Medium", 52, right, 900.4, true, 9999).Bounds.Width > room * 1.5)
            {
                var two = new GeometryGroup { FillRule = FillRule.Nonzero }; two.Children.Add(Text(title.Substring(0, cut), "Medium", 38, right, 874, true, room)); two.Children.Add(Text(title.Substring(cut), "Medium", 38, right, 922, true, room)); two.Freeze(); g = two;
            }
            l = Bake(Grow(g.Bounds, 4), dc => dc.DrawGeometry(Brushes.White, null, g)); _titles[title ?? ""] = l; return l;
        }

        static int Halfway(string s)
        {
            int best = 0; if (s != null) for (int i = 1; i < s.Length - 1; i++) if (s[i] == ' ' && (best == 0 || Math.Abs(i - s.Length / 2) < Math.Abs(best - s.Length / 2))) best = i;
            return best;
        }

        BitmapSource PhotoLayer(Photo p)
        {
            string k = p.Key(); BitmapSource b; if (_photos.TryGetValue(k, out b)) return b;
            b = PhotoStore.Square(p, (int)Math.Round(Q * _s)); _photos[k] = b; _photoOrder.Add(k);
            while (_photoOrder.Count > 6) { _photos.Remove(_photoOrder[0]); _photoOrder.RemoveAt(0); }
            return b;
        }

        // ---------------- one moment ----------------
        static void Put(DrawingContext dc, Layer l, double op) { if (op <= 0) return; if (op < 1) dc.PushOpacity(op); dc.DrawImage(l.Img, l.Box); if (op < 1) dc.Pop(); }

        /// <summary>Draws one moment. The caller scales: units are the 1920 x 1080 page.</summary>
        public void Draw(DrawingContext dc, Doc doc, Moment m, bool editing = false)
        {
            Prepare(doc.Design);
            var cs = doc.Cases.Count > 0 ? doc.Cases[Math.Max(0, Math.Min(doc.Cases.Count - 1, m.Case))] : null;
            Put(dc, _bg, 1);
            for (int i = 0; i < 2; i++)
            {
                bool a = i == 1; double op = a ? m.After : m.Before; if (op <= 0 || cs == null) continue;
                var p = cs.Side(a); var r = PanelRect(a); if (!p.Has && !editing) continue;
                bool wipe = a && m.AfterOpen < 1; if (wipe && m.AfterOpen <= 0) continue;
                if (op < 1) dc.PushOpacity(op);
                if (wipe) { double x = 860 + 1210 * m.AfterOpen; dc.PushOpacityMask(Lin(new Point(x - 150, 0), new Point(x, 0), "#FF000000", 0, "#00000000", 1)); dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, W, H)); }
                Put(dc, a ? _shadeA : _shadeB, 1);
                if (p.Has)
                {
                    double z = a ? m.AfterZoom : m.BeforeZoom; var inside = r; inside.Inflate(r.Width * (z - 1) / 2, r.Height * (z - 1) / 2);
                    dc.PushClip(new RectangleGeometry(r, Round, Round)); dc.DrawImage(PhotoLayer(p), inside); dc.Pop();
                }
                dc.DrawRoundedRectangle(null, new Pen(Br("#BFD2B460"), 2), Grow(r, 1), Round + 1, Round + 1);
                if (wipe) dc.Pop();
                if (op < 1) dc.Pop();
            }
            if (m.Line > 0)
            {
                bool part = m.Line < 1; if (part) dc.PushClip(new RectangleGeometry(new Rect(800, -20, 300, 900 * m.Line)));
                Put(dc, _line, 1);
                if (m.Gleam >= 0) { double y = -220 + 1320 * m.Gleam; dc.DrawGeometry(Lin(new Point(0, y), new Point(0, y + 220), "#00FFFFFF", 0, "#F2FFFBE8", .5, "#00FFFFFF", 1), null, Pen.Value[0]); }
                if (part) dc.Pop();
            }
            if (m.Logo > 0)
            {
                // the logo opens to both sides of the stem that the line has just drawn
                double x0 = (JoinX - 14) - (JoinX - 14 - 736) * m.Logo, x1 = (JoinX - 6) + (1186 - JoinX + 6) * m.Logo;
                if (m.Logo < 1) dc.PushClip(new RectangleGeometry(new Rect(x0, 838, x1 - x0, 212)));
                Put(dc, _logo, 1); if (m.Logo < 1) dc.Pop();
            }
            Put(dc, _name, 1);
            if (m.Sweep >= 0 && !_nameGeo.IsEmpty())
            {
                var b = _nameGeo.Bounds; double x = b.Right + 80 - (b.Width + 300) * m.Sweep;   // right to left, the way the name is read
                dc.DrawGeometry(Lin(new Point(x - 90, b.Top), new Point(x + 90, b.Top + 60), "#00FFFFFF", 0, "#F5FFFDF2", .5, "#00FFFFFF", 1), null, _nameGeo);
            }
            Put(dc, _lb, m.LabelBefore); Put(dc, _la, m.LabelAfter);
            if (cs != null && !string.IsNullOrWhiteSpace(cs.Title)) Put(dc, TitleLayer(cs.Title), m.Title);
        }

        public RenderTargetBitmap NewTarget() { return new RenderTargetBitmap(PixelW, PixelH, 96, 96, PixelFormats.Pbgra32); }
        public void Render(RenderTargetBitmap rt, Doc doc, Moment m)
        {
            var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.Linear);   // layers are already at this size
            using (var dc = v.RenderOpen()) { dc.PushTransform(new ScaleTransform(_s, _s)); Draw(dc, doc, m); }
            rt.Render(v);
        }
    }
}
