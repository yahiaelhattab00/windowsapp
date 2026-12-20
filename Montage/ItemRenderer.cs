using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace ElhattabMontage
{
    /// <summary>Draws free items (text, shapes, icons, photos, logos) and answers where they are.
    /// Layout is worked out in picture pixels and then multiplied by the scale, like the rest of the montage,
    /// so text wraps the same on screen and in the saved picture.</summary>
    public static class ItemRenderer
    {
        static readonly Bitmap _probeBmp = new Bitmap(1, 1);
        static readonly Graphics _probe = Graphics.FromImage(_probeBmp);

        public static readonly string[] Fonts =
        {
            "Segoe UI", "Segoe UI Black", "Segoe UI Light", "Bahnschrift", "Arial", "Arial Black", "Calibri", "Tahoma", "Verdana",
            "Georgia", "Times New Roman", "Cambria", "Impact", "Segoe Script", "Segoe Print", "Comic Sans MS", "Consolas",
            "Sakkal Majalla", "Traditional Arabic", "Arabic Typesetting", "Simplified Arabic"
        };

        // ---------- where an item is ----------

        public static PointF Centre(Item it, Style st) { return new PointF(it.X * st.Width, it.Y * st.Height); }

        /// <summary>The item's size in picture pixels. Text height follows its lines.</summary>
        public static SizeF Size(Item it, Style st)
        {
            float u = st.Unit;
            float w = Math.Max(4, it.W * u);
            if (it.Kind == ItemKind.Text) return new SizeF(w, TextLayout(it, st).Height);
            if (it.IsLine) return new SizeF(w, Math.Max(it.StrokeWidth * u * 5f, 24 * u));
            return new SizeF(w, Math.Max(4, it.H * u));
        }

        /// <summary>The item's box before turning, in picture pixels.</summary>
        public static RectangleF Box(Item it, Style st)
        {
            var c = Centre(it, st); var s = Size(it, st);
            return new RectangleF(c.X - s.Width / 2, c.Y - s.Height / 2, s.Width, s.Height);
        }

        /// <summary>The four corners after turning: top-left, top-right, bottom-right, bottom-left.</summary>
        public static PointF[] Corners(Item it, Style st)
        {
            var b = Box(it, st); var c = Centre(it, st);
            var pts = new[] { new PointF(b.Left, b.Top), new PointF(b.Right, b.Top), new PointF(b.Right, b.Bottom), new PointF(b.Left, b.Bottom) };
            using (var m = new Matrix()) { m.RotateAt(it.Rotation, c); m.TransformPoints(pts); }
            return pts;
        }

        /// <summary>The box around the turned item.</summary>
        public static RectangleF Bounds(Item it, Style st)
        {
            var p = Corners(it, st);
            float x0 = p.Min(q => q.X), x1 = p.Max(q => q.X), y0 = p.Min(q => q.Y), y1 = p.Max(q => q.Y);
            return RectangleF.FromLTRB(x0, y0, x1, y1);
        }

        /// <summary>A picture point in the item's own unturned frame, with the centre at (0,0).</summary>
        public static PointF ToLocal(Item it, Style st, PointF page)
        {
            var c = Centre(it, st);
            var pts = new[] { page };
            using (var m = new Matrix()) { m.RotateAt(-it.Rotation, c); m.TransformPoints(pts); }
            return new PointF(pts[0].X - c.X, pts[0].Y - c.Y);
        }

        public static bool Hit(Item it, Style st, PointF page, float slack)
        {
            var s = Size(it, st);
            var l = ToLocal(it, st, page);
            return Math.Abs(l.X) <= s.Width / 2 + slack && Math.Abs(l.Y) <= s.Height / 2 + slack;
        }

        // ---------- text layout ----------

        public sealed class Laid
        {
            public List<string> Lines = new List<string>();
            public float FontPx, LineH, Pad, Height;
            public FontFamily Family;
            public FontStyle Style;
        }

        static readonly Dictionary<string, FontFamily> _families = new Dictionary<string, FontFamily>();

        public static FontFamily Family(string name)
        {
            name = string.IsNullOrEmpty(name) ? "Segoe UI" : name;
            FontFamily f;
            if (_families.TryGetValue(name, out f)) return f;
            try { f = new FontFamily(name); }
            catch { try { f = new FontFamily("Segoe UI"); } catch { f = FontFamily.GenericSansSerif; } }
            _families[name] = f;
            return f;
        }

        public static bool IsRtl(string t)
        {
            foreach (char c in t ?? "") if ((c >= 0x0590 && c <= 0x08FF) || (c >= 0xFB1D && c <= 0xFEFC)) return true;
            return false;
        }

        static FontStyle StyleFor(FontFamily ff, bool bold, bool italic)
        {
            var want = (bold ? FontStyle.Bold : 0) | (italic ? FontStyle.Italic : 0);
            if (ff.IsStyleAvailable(want)) return want;
            if (ff.IsStyleAvailable(FontStyle.Bold) && bold) return FontStyle.Bold;
            if (ff.IsStyleAvailable(FontStyle.Regular)) return FontStyle.Regular;
            return ff.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Italic;
        }

        /// <summary>Breaks the text into lines that fit the box (in picture pixels).</summary>
        public static Laid TextLayout(Item it, Style st)
        {
            float u = st.Unit;
            var L = new Laid();
            L.Family = Family(it.Font);
            L.Style = StyleFor(L.Family, it.Bold, it.Italic);
            L.FontPx = Math.Max(4, it.FontSize * u);
            L.LineH = L.FontPx * Math.Max(60, it.LineSpacing) / 100f * 1.1f;
            L.Pad = HasBox(it) ? L.FontPx * 0.4f : L.FontPx * 0.08f;
            float maxW = Math.Max(L.FontPx, it.W * u - 2 * L.Pad);
            using (var font = new Font(L.Family, L.FontPx, L.Style, GraphicsUnit.Pixel))
            using (var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces })
            {
                foreach (var para in (it.Text ?? "").Replace("\r", "").Split('\n'))
                {
                    var words = para.Split(' ');
                    string line = "";
                    foreach (var w in words)
                    {
                        string tryLine = line.Length == 0 ? w : line + " " + w;
                        if (line.Length > 0 && _probe.MeasureString(tryLine, font, PointF.Empty, sf).Width > maxW)
                        {
                            L.Lines.Add(line);
                            line = w;
                        }
                        else line = tryLine;
                        // a single word wider than the box is broken by letters
                        while (line.Length > 1 && _probe.MeasureString(line, font, PointF.Empty, sf).Width > maxW)
                        {
                            int n = line.Length - 1;
                            while (n > 1 && _probe.MeasureString(line.Substring(0, n), font, PointF.Empty, sf).Width > maxW) n--;
                            L.Lines.Add(line.Substring(0, n));
                            line = line.Substring(n);
                        }
                    }
                    L.Lines.Add(line);
                }
            }
            if (L.Lines.Count == 0) L.Lines.Add("");
            L.Height = L.Lines.Count * L.LineH + 2 * L.Pad + L.FontPx * 0.12f;
            return L;
        }

        /// <summary>The text's letters as a shape, in picture pixels, centred on (0,0).</summary>
        static GraphicsPath TextPath(Item it, Style st, Laid L, float w, float h)
        {
            var path = new GraphicsPath(FillMode.Winding);
            float y = -h / 2 + L.Pad + (L.LineH - L.FontPx * 1.0f) / 2;
            foreach (var line in L.Lines)
            {
                if (line.Length > 0)
                    using (var sf = new StringFormat(StringFormat.GenericTypographic))
                    {
                        bool rtl = IsRtl(line);
                        float x;
                        StringAlignment a;
                        switch (it.Align)
                        {
                            case TextAlign.Left: x = -w / 2 + L.Pad; a = rtl ? StringAlignment.Far : StringAlignment.Near; break;
                            case TextAlign.Right: x = w / 2 - L.Pad; a = rtl ? StringAlignment.Near : StringAlignment.Far; break;
                            default: x = 0; a = StringAlignment.Center; break;
                        }
                        if (rtl) sf.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
                        sf.Alignment = a;
                        path.AddString(line, L.Family, (int)L.Style, L.FontPx, new PointF(x, y), sf);
                    }
                y += L.LineH;
            }
            return path;
        }

        public static bool HasBox(Item it) { return Color.FromArgb(it.BoxColor).A > 0; }

        // ---------- drawing ----------

        static Color A(int argb, int opacity)
        {
            var c = Color.FromArgb(argb);
            return Color.FromArgb(Math.Max(0, Math.Min(255, c.A * opacity / 100)), c);
        }

        /// <summary>Draws one item. <paramref name="s"/> is the drawing scale; <paramref name="full"/> reads full photos.</summary>
        public static void Draw(Graphics g, Item it, Style st, float s, bool full)
        {
            if (it.Hidden) return;
            var c = Centre(it, st);
            var size = Size(it, st);
            float w = size.Width, h = size.Height, u = st.Unit;
            var state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TranslateTransform(c.X * s, c.Y * s);
                if (it.Rotation != 0) g.RotateTransform(it.Rotation);
                g.ScaleTransform(s, s);
                var box = new RectangleF(-w / 2, -h / 2, w, h);
                switch (it.Kind)
                {
                    case ItemKind.Text: DrawText(g, it, st, w, h); break;
                    case ItemKind.Shape: DrawShape(g, it, box, u); break;
                    case ItemKind.Icon: DrawIcon(g, it, box); break;
                    case ItemKind.Photo: DrawPhotoItem(g, it, box, u, s, full); break;
                    case ItemKind.Logo: DrawLogoItem(g, it, box); break;
                }
            }
            catch (Exception ex) { Log.Write("Could not draw " + it.Title, ex); }
            finally { g.Restore(state); }
        }

        static void DrawText(Graphics g, Item it, Style st, float w, float h)
        {
            var L = TextLayout(it, st);
            float u = st.Unit;
            if (HasBox(it))
                using (var b = new SolidBrush(A(it.BoxColor, it.Opacity)))
                using (var p = Renderer.Rounded(new RectangleF(-w / 2, -h / 2, w, h), Math.Min(it.BoxRound * u, Math.Min(w, h) / 2)))
                    g.FillPath(b, p);
            using (var path = TextPath(it, st, L, w, h))
            {
                if (it.Shadow)
                {
                    float r = Math.Max(1f, L.FontPx * 0.06f);
                    using (var b = new SolidBrush(Color.FromArgb(Math.Max(6, 40 * it.Opacity / 100), 0, 0, 0)))
                        for (int k = 0; k < 8; k++)
                        {
                            double ang = k * Math.PI / 4;
                            var st2 = g.Save();
                            g.TranslateTransform((float)(Math.Cos(ang) * r) + r * 0.8f, (float)(Math.Sin(ang) * r) + r * 1.1f);
                            g.FillPath(b, path);
                            if (it.Outline > 0) using (var pen = new Pen(b.Color, it.Outline * u * 2) { LineJoin = LineJoin.Round }) g.DrawPath(pen, path);
                            g.Restore(st2);
                        }
                }
                if (it.Outline > 0)
                    using (var pen = new Pen(A(it.OutlineColor, it.Opacity), it.Outline * u * 2) { LineJoin = LineJoin.Round })
                        g.DrawPath(pen, path);
                using (var b = new SolidBrush(A(it.Color, it.Opacity))) g.FillPath(b, path);
            }
        }

        public static GraphicsPath ShapePath(ShapeKind k, RectangleF r, float round)
        {
            var p = new GraphicsPath();
            switch (k)
            {
                case ShapeKind.RoundRect: return Renderer.Rounded(r, Math.Min(round, Math.Min(r.Width, r.Height) / 2));
                case ShapeKind.Ellipse: p.AddEllipse(r); break;
                case ShapeKind.Triangle: p.AddPolygon(new[] { new PointF(r.X + r.Width / 2, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom) }); break;
                case ShapeKind.Star: p.AddPolygon(StarPoints(r, 5, 0.45f)); break;
                default: p.AddRectangle(r); break;
            }
            return p;
        }

        static PointF[] StarPoints(RectangleF r, int n, float inner)
        {
            var pts = new PointF[n * 2];
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            for (int i = 0; i < n * 2; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / n;
                float k = i % 2 == 0 ? 1f : inner;
                pts[i] = new PointF(cx + (float)Math.Cos(a) * r.Width / 2 * k, cy + (float)Math.Sin(a) * r.Height / 2 * k * 1.05f + r.Height * 0.03f);
            }
            return pts;
        }

        static void DrawShape(Graphics g, Item it, RectangleF box, float u)
        {
            float sw = it.StrokeWidth * u;
            if (it.IsLine)
            {
                using (var pen = new Pen(A(it.Stroke, it.Opacity), Math.Max(1f, sw)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    if (it.Dashed) pen.DashStyle = DashStyle.Dash;
                    float x0 = box.Left + sw * 0.5f, x1 = box.Right - sw * 0.5f;
                    if (it.Shape != ShapeKind.Line)
                    {
                        var cap = new AdjustableArrowCap(3.2f, 3.4f, true);
                        pen.CustomEndCap = cap;
                        if (it.Shape == ShapeKind.DoubleArrow) pen.CustomStartCap = cap;
                        x1 = box.Right - sw * 1.2f;
                        if (it.Shape == ShapeKind.DoubleArrow) x0 = box.Left + sw * 1.2f;
                    }
                    g.DrawLine(pen, x0, 0, x1, 0);
                }
                return;
            }
            var inset = RectangleF.Inflate(box, -sw / 2, -sw / 2);
            using (var path = ShapePath(it.Shape, inset, it.Round * u))
            {
                if (Color.FromArgb(it.Fill).A > 0) using (var b = new SolidBrush(A(it.Fill, it.Opacity))) g.FillPath(b, path);
                if (sw > 0)
                    using (var pen = new Pen(A(it.Stroke, it.Opacity), sw) { LineJoin = LineJoin.Round })
                    {
                        if (it.Dashed) pen.DashStyle = DashStyle.Dash;
                        g.DrawPath(pen, path);
                    }
            }
        }

        static void DrawIcon(Graphics g, Item it, RectangleF box)
        {
            using (var path = IconPath(it.Icon))
            {
                var b0 = path.GetBounds();
                float k = Math.Min(box.Width / b0.Width, box.Height / b0.Height);
                using (var m = new Matrix())
                {
                    m.Translate(-b0.X - b0.Width / 2, -b0.Y - b0.Height / 2, MatrixOrder.Append);
                    m.Scale(k, k, MatrixOrder.Append);
                    path.Transform(m);
                }
                using (var b = new SolidBrush(A(it.Fill, it.Opacity))) g.FillPath(b, path);
            }
        }

        /// <summary>A photo item: the photo filling its box (like a grid place), in a box, rounded box or circle.</summary>
        static void DrawPhotoItem(Graphics g, Item it, RectangleF box, float u, float s, bool full)
        {
            var slot = it.Slot;
            if (slot == null || slot.Photo == null) return;
            // drawn at the size it shows, then laid on
            int pw = Math.Max(1, (int)Math.Ceiling(box.Width * s)), ph = Math.Max(1, (int)Math.Ceiling(box.Height * s));
            float round = it.Shape == ShapeKind.Ellipse ? 0 : it.Shape == ShapeKind.RoundRect ? Math.Min(it.Round * u, Math.Min(box.Width, box.Height) / 2) : 0;
            using (var cell = new Bitmap(pw, ph, PixelFormat.Format32bppPArgb))
            {
                using (var gc = Graphics.FromImage(cell))
                {
                    Bitmap big = null;
                    if (full) { try { big = slot.Photo.FullEdited(slot.Edit); } catch (Exception ex) { Log.Write("Could not read " + slot.Photo.Path, ex); } }
                    try { Renderer.DrawPhoto(gc, big ?? slot.Picture, slot, pw, ph, full); }
                    finally { if (big != null) big.Dispose(); }
                }
                using (var path = it.Shape == ShapeKind.Ellipse ? Ellipse(box) : Renderer.Rounded(box, round))
                {
                    var cm = new ColorMatrix { Matrix33 = Math.Max(0f, Math.Min(1f, it.Opacity / 100f)) };
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetColorMatrix(cm);
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        var clip = g.Clip;
                        g.SetClip(path, CombineMode.Intersect);
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.DrawImage(cell, new[] { new PointF(box.Left, box.Top), new PointF(box.Right, box.Top), new PointF(box.Left, box.Bottom) },
                                    new RectangleF(0, 0, pw, ph), GraphicsUnit.Pixel, ia);
                        g.Clip = clip;
                    }
                    if (it.Border > 0)
                        using (var pen = new Pen(A(it.BorderColor, it.Opacity), it.Border * u) { Alignment = PenAlignment.Inset })
                            g.DrawPath(pen, path);
                }
            }
        }

        static GraphicsPath Ellipse(RectangleF r) { var p = new GraphicsPath(); p.AddEllipse(r); return p; }

        static readonly Dictionary<string, Bitmap> _logos = new Dictionary<string, Bitmap>();

        public static Bitmap LogoImage(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            Bitmap b;
            if (_logos.TryGetValue(path, out b)) return b;
            try
            {
                if (path.StartsWith("builtin:")) b = Renderer.BuiltIn(path);
                else if (File.Exists(path)) b = Photo.LoadFull(path);
            }
            catch { b = null; }
            if (_logos.Count > 12) { foreach (var x in _logos.Values) if (x != null) x.Dispose(); _logos.Clear(); }
            _logos[path] = b;
            return b;
        }

        /// <summary>The logo's height for a width, so a new logo item keeps the picture's shape.</summary>
        public static float LogoAspect(string path) { var b = LogoImage(path); return b == null ? 1f : b.Height / (float)Math.Max(1, b.Width); }

        static void DrawLogoItem(Graphics g, Item it, RectangleF box)
        {
            var logo = LogoImage(it.LogoPath);
            if (logo == null) return;
            float k = Math.Min(box.Width / logo.Width, box.Height / logo.Height);
            float w = logo.Width * k, h = logo.Height * k;
            var at = new PointF(-w / 2, -h / 2);
            var cm = new ColorMatrix { Matrix33 = Math.Max(0f, Math.Min(1f, it.Opacity / 100f)) };
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(cm);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(logo, new[] { at, new PointF(at.X + w, at.Y), new PointF(at.X, at.Y + h) }, new RectangleF(0, 0, logo.Width, logo.Height), GraphicsUnit.Pixel, ia);
            }
        }

        // ---------- icons, drawn by code in a 100×100 box ----------

        public static GraphicsPath IconPath(IconKind k)
        {
            var p = new GraphicsPath(FillMode.Alternate);
            switch (k)
            {
                case IconKind.Tooth:
                    p.StartFigure();
                    p.AddBezier(50, 14, 38, 4, 14, 4, 12, 26);
                    p.AddBezier(12, 26, 10, 44, 18, 54, 22, 66);
                    p.AddBezier(22, 66, 26, 80, 26, 94, 34, 96);
                    p.AddBezier(34, 96, 42, 98, 42, 74, 50, 72);
                    p.AddBezier(50, 72, 58, 74, 58, 98, 66, 96);
                    p.AddBezier(66, 96, 74, 94, 74, 80, 78, 66);
                    p.AddBezier(78, 66, 82, 54, 90, 44, 88, 26);
                    p.AddBezier(88, 26, 86, 4, 62, 4, 50, 14);
                    p.CloseFigure();
                    break;
                case IconKind.Check:
                    p.AddPolygon(new[] { new PointF(8, 52), new PointF(22, 38), new PointF(40, 56), new PointF(80, 14), new PointF(94, 28), new PointF(40, 84) });
                    break;
                case IconKind.Cross:
                    p.AddPolygon(new[] { new PointF(20, 8), new PointF(50, 38), new PointF(80, 8), new PointF(92, 20), new PointF(62, 50), new PointF(92, 80),
                                         new PointF(80, 92), new PointF(50, 62), new PointF(20, 92), new PointF(8, 80), new PointF(38, 50), new PointF(8, 20) });
                    break;
                case IconKind.Star:
                    p.AddPolygon(StarPoints(new RectangleF(2, 2, 96, 96), 5, 0.45f));
                    break;
                case IconKind.Heart:
                    p.StartFigure();
                    p.AddBezier(50, 92, 20, 70, 4, 52, 4, 32);
                    p.AddBezier(4, 32, 4, 6, 40, 0, 50, 24);
                    p.AddBezier(50, 24, 60, 0, 96, 6, 96, 32);
                    p.AddBezier(96, 32, 96, 52, 80, 70, 50, 92);
                    p.CloseFigure();
                    break;
                case IconKind.Sparkle:
                    p.StartFigure();
                    p.AddBezier(50, 0, 54, 36, 64, 46, 100, 50);
                    p.AddBezier(100, 50, 64, 54, 54, 64, 50, 100);
                    p.AddBezier(50, 100, 46, 64, 36, 54, 0, 50);
                    p.AddBezier(0, 50, 36, 46, 46, 36, 50, 0);
                    p.CloseFigure();
                    break;
                case IconKind.Phone:
                    using (var o = Renderer.Rounded(new RectangleF(24, 2, 52, 96), 10)) p.AddPath(o, false);
                    p.AddRectangle(new RectangleF(30, 14, 40, 66));
                    p.AddEllipse(45, 84, 10, 10);
                    break;
                case IconKind.Location:
                    p.StartFigure();
                    p.AddArc(14, 4, 72, 72, 140, 260);
                    p.AddLine(77.6f, 63.1f, 50, 98);
                    p.AddLine(50, 98, 22.4f, 63.1f);
                    p.CloseFigure();
                    p.AddEllipse(36, 26, 28, 28);
                    break;
                case IconKind.Clock:
                    p.AddEllipse(2, 2, 96, 96);
                    p.AddEllipse(12, 12, 76, 76);
                    p.AddRectangle(new RectangleF(46, 22, 8, 32));
                    p.AddPolygon(new[] { new PointF(46, 50), new PointF(70, 64), new PointF(66, 71), new PointF(44, 57) });
                    break;
                case IconKind.Calendar:
                    using (var o = Renderer.Rounded(new RectangleF(4, 12, 92, 84), 10)) p.AddPath(o, false);
                    p.AddRectangle(new RectangleF(12, 34, 76, 54));
                    for (int r = 0; r < 3; r++) for (int c2 = 0; c2 < 4; c2++) p.AddRectangle(new RectangleF(18 + c2 * 18, 40 + r * 16, 10, 9));
                    p.AddRectangle(new RectangleF(24, 2, 10, 20));
                    p.AddRectangle(new RectangleF(66, 2, 10, 20));
                    break;
                case IconKind.At:
                    using (var sf = new StringFormat(StringFormat.GenericTypographic))
                        p.AddString("@", Family("Segoe UI"), (int)FontStyle.Bold, 100, new PointF(0, 0), sf);
                    break;
                default: // arrow
                    p.AddPolygon(new[] { new PointF(4, 38), new PointF(56, 38), new PointF(56, 14), new PointF(96, 50), new PointF(56, 86), new PointF(56, 62), new PointF(4, 62) });
                    break;
            }
            return p;
        }

        // ---------- backgrounds ----------

        /// <summary>Fills the page: one colour, a two-colour blend, or one of the photos blurred.</summary>
        public static void Background(Graphics g, Project p, float s, int cw, int ch)
        {
            var st = p.Style;
            var back = Color.FromArgb(st.BackColor);
            using (var b = new SolidBrush(back)) g.FillRectangle(b, 0, 0, cw, ch);
            if (st.BackKind == 1)
            {
                var r = new Rectangle(0, 0, cw, ch);
                using (var lg = new LinearGradientBrush(new Rectangle(-1, -1, cw + 2, ch + 2), back, Color.FromArgb(st.BackColor2), st.BackAngle, true))
                    g.FillRectangle(lg, r);
            }
            else if (st.BackKind == 2)
            {
                var src = BlurSource(p);
                if (src == null) return;
                // small copy covering the page, then stretched up: a soft blur
                float k = Math.Max(cw / (float)src.Width, ch / (float)src.Height);
                float sw = cw / k, sh = ch / k;
                int tw = Math.Max(2, cw / 28), th = Math.Max(2, ch / 28);
                using (var small = new Bitmap(tw, th, PixelFormat.Format32bppPArgb))
                {
                    using (var gs = Graphics.FromImage(small))
                    {
                        gs.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        gs.DrawImage(src, new Rectangle(0, 0, tw, th), (src.Width - sw) / 2, (src.Height - sh) / 2, sw, sh, GraphicsUnit.Pixel);
                    }
                    var oldI = g.InterpolationMode; var oldP = g.PixelOffsetMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(small, new Rectangle(0, 0, cw, ch), 0, 0, tw, th, GraphicsUnit.Pixel, ia);
                    }
                    g.InterpolationMode = oldI; g.PixelOffsetMode = oldP;
                    // a light veil so text and photos stand out
                    using (var veil = new SolidBrush(Color.FromArgb(40, back))) g.FillRectangle(veil, 0, 0, cw, ch);
                }
            }
        }

        static Bitmap BlurSource(Project p)
        {
            int i = p.Style.BlurPhoto;
            if (i >= 0 && i < p.Slots.Count && p.Slots[i].Photo != null) return p.Slots[i].Picture;
            var any = p.Slots.FirstOrDefault(x => x.Photo != null);
            if (any != null) return any.Picture;
            var pi = p.Items.FirstOrDefault(x => x.Slot != null && x.Slot.Photo != null);
            return pi != null ? pi.Slot.Picture : null;
        }
    }
}
