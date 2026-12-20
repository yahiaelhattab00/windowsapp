using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;

namespace ElhattabMontage
{
    /// <summary>Draws a montage. Everything is laid out in picture pixels and multiplied by a scale,
    /// so the screen preview and the saved picture are drawn by the same code.</summary>
    public static class Renderer
    {
        public static readonly Color Accent = Color.FromArgb(0, 120, 215);

        public sealed class Options
        {
            public float Scale = 1f;
            public bool Full;               // read the full photos (saving) instead of the small copies (screen)
            public int Selected = -1;       // screen only
            public int Target = -1;         // screen only: where a dragged photo would go
            public bool Placeholders;       // screen only: show empty cells
        }

        /// <summary>Draws the montage at (0,0) and returns where each cell landed, in drawing pixels.</summary>
        public static Rectangle[] Draw(Graphics g, Project p, Options o)
        {
            var st = p.Style;
            float s = o.Scale, u = st.Unit;
            int cw = Math.Max(1, (int)Math.Round(st.Width * s)), ch = Math.Max(1, (int)Math.Round(st.Height * s));
            var back = Color.FromArgb(st.BackColor);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            ItemRenderer.Background(g, p, s, cw, ch);

            RectangleF band; float top, bottom;
            var area = Area(p, out band, out top, out bottom);
            bool caption = band != RectangleF.Empty;
            float gap = st.Gap * u;

            var lay = p.Layout;
            var cellsF = p.Slots.Count == 0 ? new RectangleF[0] : lay.Place(area, gap);
            var cells = new Rectangle[cellsF.Length];
            for (int i = 0; i < cellsF.Length; i++)
            {
                var r = cellsF[i];
                int x0 = (int)Math.Round(r.X * s), y0 = (int)Math.Round(r.Y * s);
                int x1 = (int)Math.Round(r.Right * s), y1 = (int)Math.Round(r.Bottom * s);
                cells[i] = new Rectangle(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0));
            }

            float radius = st.Rounding * u * s;
            for (int i = 0; i < cells.Length; i++)
            {
                var cr = cells[i];
                var slot = i < p.Slots.Count ? p.Slots[i] : null;
                float rr = Math.Min(radius, Math.Min(cr.Width, cr.Height) / 2f);
                if (slot == null || slot.Photo == null)
                {
                    if (o.Placeholders) DrawPlaceholder(g, cr, rr, back, s, u);
                    continue;
                }
                using (var cell = new Bitmap(cr.Width, cr.Height, PixelFormat.Format32bppPArgb))
                {
                    using (var gc = Graphics.FromImage(cell))
                    {
                        gc.Clear(back);
                        Bitmap full = null;
                        if (o.Full) { try { full = slot.Photo.FullEdited(slot.Edit); } catch (Exception ex) { Log.Write("Could not read " + slot.Photo.Path, ex); full = null; } }
                        try { DrawPhoto(gc, full ?? slot.Picture, slot, cr.Width, cr.Height, o.Full); }
                        finally { if (full != null) full.Dispose(); }
                        gc.SmoothingMode = SmoothingMode.AntiAlias;
                        gc.TextRenderingHint = TextRenderingHint.AntiAlias;
                        if (!string.IsNullOrWhiteSpace(slot.Label)) DrawLabel(gc, slot.Label.Trim(), cr.Width, cr.Height, st.LabelSize * u * s, rr);
                        if (st.Numbers) DrawNumber(gc, i + 1, st.LabelSize * u * s, rr);
                    }
                    if (rr < 0.5f)
                    {
                        var oldI = g.InterpolationMode; var oldP = g.PixelOffsetMode;
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(cell, new Rectangle(cr.X, cr.Y, cr.Width, cr.Height), 0, 0, cr.Width, cr.Height, GraphicsUnit.Pixel);
                        g.InterpolationMode = oldI; g.PixelOffsetMode = oldP;
                    }
                    else
                    {
                        using (var tb = new TextureBrush(cell, WrapMode.Clamp))
                        using (var path = Rounded(cr, rr))
                        {
                            tb.TranslateTransform(cr.X, cr.Y);
                            g.FillPath(tb, path);
                        }
                    }
                }
            }

            if (caption) DrawCaption(g, st, band, s);
            // name and logo sit on the photos' part of the picture, not on the title
            var photoPart = new RectangleF(0, top * s, cw, (bottom - top) * s);
            if (!string.IsNullOrWhiteSpace(st.LogoPath)) DrawLogo(g, st, s, photoPart);
            float labelBand = p.Slots.Any(x => x.Photo != null && !string.IsNullOrWhiteSpace(x.Label)) ? Math.Max(6f, st.LabelSize * u * s) * 1.75f : 0;
            if (!string.IsNullOrWhiteSpace(st.Watermark)) DrawWatermark(g, st, s, photoPart, labelBand);

            // free items, bottom first
            foreach (var it in p.Items) ItemRenderer.Draw(g, it, st, s, o.Full);

            // screen-only marks
            if (o.Target >= 0 && o.Target < cells.Length)
            {
                var cr = cells[o.Target];
                using (var b = new SolidBrush(Color.FromArgb(70, Accent))) g.FillRectangle(b, cr);
                using (var pen = new Pen(Accent, 4)) g.DrawRectangle(pen, cr.X + 2, cr.Y + 2, cr.Width - 4, cr.Height - 4);
            }
            else if (o.Selected >= 0 && o.Selected < cells.Length)
            {
                var cr = cells[o.Selected];
                using (var pen = new Pen(Accent, 3)) g.DrawRectangle(pen, cr.X + 1.5f, cr.Y + 1.5f, cr.Width - 3, cr.Height - 3);
            }
            return cells;
        }

        /// <summary>Where the photos go (picture pixels), the title band (empty when no title), and the top and bottom of the photos' part.</summary>
        public static RectangleF Area(Project p, out RectangleF band, out float top, out float bottom)
        {
            var st = p.Style;
            float u = st.Unit;
            top = 0; bottom = st.Height;
            band = RectangleF.Empty;
            bool caption = st.CaptionPlace != TextPlace.None && !string.IsNullOrWhiteSpace(st.Caption);
            if (caption)
            {
                float fpx = st.CaptionSize * u;
                int lines = st.Caption.Trim().Split('\n').Length;
                float bh = fpx * (1.35f * lines + 1.0f);
                if (st.CaptionPlace == TextPlace.Top) { band = new RectangleF(0, 0, st.Width, bh); top = bh; }
                else { band = new RectangleF(0, st.Height - bh, st.Width, bh); bottom = st.Height - bh; }
            }
            float m = st.Margin * u;
            float areaTop = (caption && st.CaptionPlace == TextPlace.Top ? top : top + m) + st.PadTop * u;
            float areaBottom = (caption && st.CaptionPlace == TextPlace.Bottom ? bottom : bottom - m) - st.PadBottom * u;
            var area = new RectangleF(m, areaTop, st.Width - 2 * m, areaBottom - areaTop);
            if (area.Width < 10) area.Width = 10;
            if (area.Height < 10) area.Height = 10;
            return area;
        }

        /// <summary>Where each grid place is, in picture pixels.</summary>
        public static RectangleF[] Cells(Project p)
        {
            RectangleF band; float top, bottom;
            var area = Area(p, out band, out top, out bottom);
            return p.Slots.Count == 0 ? new RectangleF[0] : p.Layout.Place(area, p.Style.Gap * p.Style.Unit);
        }

        /// <summary>Size of the photo when it sits in a w×h cell, and how far it sticks out each side.</summary>
        public static void Measure(Slot slot, int w, int h, out float drawnW, out float drawnH, out float overX, out float overY)
        {
            var size = slot.Size;
            float pw = size.Width, ph = size.Height;
            float rw = slot.Turns % 2 == 0 ? pw : ph, rh = slot.Turns % 2 == 0 ? ph : pw;
            float baseScale = slot.Fit ? Math.Min(w / rw, h / rh) : Math.Max(w / rw, h / rh);
            float sc = baseScale * slot.Zoom;
            drawnW = rw * sc; drawnH = rh * sc;
            overX = Math.Max(0, drawnW - w) / 2f;
            overY = Math.Max(0, drawnH - h) / 2f;
        }

        public static void DrawPhoto(Graphics gc, Bitmap src, Slot slot, int w, int h, bool best)
        {
            float dw, dh, ox, oy;
            Measure(slot, w, h, out dw, out dh, out ox, out oy);
            float cx = w / 2f + slot.PanX * ox, cy = h / 2f + slot.PanY * oy;
            // size of the unturned photo on the cell
            float uw = slot.Turns % 2 == 0 ? dw : dh, uh = slot.Turns % 2 == 0 ? dh : dw;

            gc.InterpolationMode = best ? InterpolationMode.HighQualityBicubic : InterpolationMode.HighQualityBilinear;
            gc.PixelOffsetMode = PixelOffsetMode.HighQuality;
            gc.SmoothingMode = SmoothingMode.HighQuality;
            var state = gc.Save();
            gc.TranslateTransform(cx, cy);
            if (slot.Turns != 0) gc.RotateTransform(90 * slot.Turns);
            if (slot.Flip) gc.ScaleTransform(-1, 1);
            var pts = new[] { new PointF(-uw / 2, -uh / 2), new PointF(uw / 2, -uh / 2), new PointF(-uw / 2, uh / 2) };
            using (var ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                gc.DrawImage(src, pts, new RectangleF(0, 0, src.Width, src.Height), GraphicsUnit.Pixel, ia);
            }
            gc.Restore(state);
        }

        static void DrawPlaceholder(Graphics g, Rectangle cr, float rr, Color back, float s, float u)
        {
            bool dark = back.GetBrightness() < 0.5f;
            var fill = dark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(22, 0, 0, 0);
            var line = dark ? Color.FromArgb(120, 255, 255, 255) : Color.FromArgb(110, 0, 0, 0);
            using (var path = Rounded(cr, Math.Max(rr, 0)))
            using (var b = new SolidBrush(fill))
            using (var pen = new Pen(line, 1.5f) { DashStyle = DashStyle.Dash })
            {
                g.FillPath(b, path);
                var inner = Rectangle.Inflate(cr, -2, -2);
                using (var p2 = Rounded(inner, Math.Max(rr - 2, 0))) g.DrawPath(pen, p2);
            }
            float fpx = Math.Max(9f, Math.Min(cr.Width, cr.Height) / 9f);
            fpx = Math.Min(fpx, 22f);
            using (var f = new Font("Segoe UI", fpx, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var b = new SolidBrush(line))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("+\nAdd photo", f, b, cr, sf);
        }

        static bool IsRtl(string t)
        {
            foreach (char c in t) if ((c >= 0x0590 && c <= 0x08FF) || (c >= 0xFB1D && c <= 0xFEFC)) return true;
            return false;
        }

        static StringFormat Centered(string text)
        {
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
            if (IsRtl(text)) sf.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
            return sf;
        }

        static void DrawLabel(Graphics gc, string text, int w, int h, float fpx, float rr)
        {
            fpx = Math.Max(6f, fpx);
            float bh = Math.Min(h, fpx * 1.75f);
            var band = new RectangleF(0, h - bh, w, bh);
            using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) gc.FillRectangle(b, band);
            using (var f = new Font("Segoe UI Semibold", fpx, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var tb = new SolidBrush(Color.White))
            using (var sf = Centered(text))
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                var tr = new RectangleF(rr * 0.4f + fpx * 0.3f, band.Y, w - 2 * (rr * 0.4f + fpx * 0.3f), bh);
                gc.DrawString(text, f, tb, tr, sf);
            }
        }

        static void DrawNumber(Graphics gc, int n, float fpx, float rr)
        {
            fpx = Math.Max(6f, fpx);
            float d = fpx * 1.6f, inset = fpx * 0.45f + rr * 0.3f;
            var r = new RectangleF(inset, inset, d, d);
            using (var b = new SolidBrush(Color.FromArgb(200, 20, 20, 20))) gc.FillEllipse(b, r);
            using (var pen = new Pen(Color.FromArgb(230, 255, 255, 255), Math.Max(1f, fpx * 0.08f))) gc.DrawEllipse(pen, r);
            using (var f = new Font("Segoe UI Semibold", fpx * 0.95f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var tb = new SolidBrush(Color.White))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                gc.DrawString(n.ToString(), f, tb, new RectangleF(r.X, r.Y + fpx * 0.03f, r.Width, r.Height), sf);
        }

        static void DrawCaption(Graphics g, Style st, RectangleF band, float s)
        {
            float fpx = Math.Max(6f, st.CaptionSize * st.Unit * s);
            var r = new RectangleF(band.X * s + fpx, band.Y * s, band.Width * s - 2 * fpx, band.Height * s);
            using (var f = new Font("Segoe UI", fpx, st.CaptionBold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var b = new SolidBrush(Color.FromArgb(st.CaptionColor)))
            using (var sf = Centered(st.Caption))
                g.DrawString(st.Caption.Trim(), f, b, r, sf);
        }

        static PointF Place(Corner c, SizeF item, float inset, RectangleF b)
        {
            switch (c)
            {
                case Corner.TopLeft: return new PointF(b.X + inset, b.Y + inset);
                case Corner.TopRight: return new PointF(b.Right - inset - item.Width, b.Y + inset);
                case Corner.BottomLeft: return new PointF(b.X + inset, b.Bottom - inset - item.Height);
                case Corner.Center: return new PointF(b.X + (b.Width - item.Width) / 2, b.Y + (b.Height - item.Height) / 2);
                default: return new PointF(b.Right - inset - item.Width, b.Bottom - inset - item.Height);
            }
        }

        static void DrawWatermark(Graphics g, Style st, float s, RectangleF part, float labelBand)
        {
            string text = st.Watermark.Trim().Replace("\r", "");
            float fpx = Math.Max(6f, st.WatermarkSize * st.Unit * s);
            int alpha = Math.Max(5, Math.Min(255, st.WatermarkOpacity * 255 / 100));
            var color = Color.FromArgb(st.WatermarkColor);
            using (var ff = new FontFamily("Segoe UI"))
            using (var path = new GraphicsPath())
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                if (IsRtl(text)) sf.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
                sf.Alignment = st.WatermarkCorner == Corner.Center ? StringAlignment.Center
                             : st.WatermarkCorner == Corner.BottomRight || st.WatermarkCorner == Corner.TopRight ? StringAlignment.Far : StringAlignment.Near;
                // each line on its own, so lines line up on the side they sit on
                var lines = text.Split('\n');
                float y = 0, widest = 0;
                var sizes = new List<SizeF>();
                using (var probe = new GraphicsPath())
                    foreach (var ln in lines)
                    {
                        probe.Reset();
                        probe.AddString(ln.Length == 0 ? " " : ln, ff, (int)FontStyle.Bold, fpx, new PointF(0, 0), StringFormat.GenericTypographic);
                        var bb = probe.GetBounds();
                        sizes.Add(new SizeF(bb.Width, bb.Height));
                        widest = Math.Max(widest, bb.Width);
                    }
                for (int i = 0; i < lines.Length; i++)
                {
                    float lineFpx = i == 0 ? fpx : fpx * 0.8f;
                    float x = sf.Alignment == StringAlignment.Far ? widest : sf.Alignment == StringAlignment.Center ? widest / 2 : 0;
                    using (var one = new StringFormat(sf)) path.AddString(lines[i], ff, i == 0 ? (int)FontStyle.Bold : (int)FontStyle.Regular, lineFpx, new PointF(x, y), one);
                    y += lineFpx * 1.25f;
                }
                var bounds = path.GetBounds();
                if (bounds.Width <= 0) return;
                float inset = Math.Max(st.Margin * st.Unit * s, 0) + fpx * 0.7f;
                var at = Place(st.WatermarkCorner, bounds.Size, inset, part);
                // keep clear of the labels along the bottom of the photos
                if (labelBand > 0 && (st.WatermarkCorner == Corner.BottomLeft || st.WatermarkCorner == Corner.BottomRight)) at.Y -= labelBand;
                using (var mtx = new Matrix())
                {
                    mtx.Translate(at.X - bounds.X, at.Y - bounds.Y);
                    path.Transform(mtx);
                }
                if (st.WatermarkShadow)
                {
                    bool lightText = color.GetBrightness() > 0.5f;
                    var shade = lightText ? Color.FromArgb(alpha * 2 / 3, 0, 0, 0) : Color.FromArgb(alpha * 2 / 3, 255, 255, 255);
                    // a soft shadow around the letters, kept off the letters themselves so see-through text stays clean
                    var clip = g.Clip;
                    g.SetClip(path, CombineMode.Exclude);
                    float r = Math.Max(1f, fpx * 0.05f);
                    using (var b = new SolidBrush(Color.FromArgb(Math.Max(8, shade.A / 4), shade)))
                        for (int k = 0; k < 8; k++)
                        {
                            double ang = k * Math.PI / 4;
                            using (var m2 = new Matrix())
                            using (var copy = (GraphicsPath)path.Clone())
                            {
                                m2.Translate((float)(Math.Cos(ang) * r) + r * 0.6f, (float)(Math.Sin(ang) * r) + r * 0.8f);
                                copy.Transform(m2);
                                g.FillPath(b, copy);
                            }
                        }
                    g.Clip = clip;
                }
                using (var b = new SolidBrush(Color.FromArgb(alpha, color))) g.FillPath(b, path);
            }
        }

        public static readonly Tuple<string, string>[] BuiltInLogos =
        {
            Tuple.Create("builtin:logo-white", "Clinic logo, white"),
            Tuple.Create("builtin:mark-white", "Clinic tooth mark, white"),
            Tuple.Create("builtin:logo-colour", "Clinic logo, green and gold"),
        };

        public static Bitmap BuiltIn(string key)
        {
            string name = key.Substring("builtin:".Length) + ".png";
            using (var st = typeof(Renderer).Assembly.GetManifestResourceStream(name))
            {
                if (st == null) return null;
                using (var img = Image.FromStream(st))
                {
                    var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppPArgb);
                    using (var g = Graphics.FromImage(bmp)) g.DrawImage(img, 0, 0, img.Width, img.Height);
                    return bmp;
                }
            }
        }

        static string _logoPath; static Bitmap _logo;
        static Bitmap Logo(string path)
        {
            if (_logoPath == path && _logo != null) return _logo;
            if (_logo != null) { _logo.Dispose(); _logo = null; }
            _logoPath = path;
            try
            {
                if (path.StartsWith("builtin:")) _logo = BuiltIn(path);
                else if (File.Exists(path)) _logo = Photo.LoadFull(path);
            }
            catch { _logo = null; }
            return _logo;
        }

        static void DrawLogo(Graphics g, Style st, float s, RectangleF part)
        {
            var logo = Logo(st.LogoPath);
            if (logo == null) return;
            float w = st.LogoSize / 1000f * st.Width * s;
            float h = w * logo.Height / logo.Width;
            float inset = Math.Max(st.Margin * st.Unit * s, 0) + 20 * st.Unit * s;
            var at = Place(st.LogoCorner, new SizeF(w, h), inset, part);
            var cm = new ColorMatrix { Matrix33 = Math.Max(0.05f, Math.Min(1f, st.LogoOpacity / 100f)) };
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(cm);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(logo, new[] { at, new PointF(at.X + w, at.Y), new PointF(at.X, at.Y + h) },
                            new RectangleF(0, 0, logo.Width, logo.Height), GraphicsUnit.Pixel, ia);
            }
        }

        public static GraphicsPath Rounded(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            if (rad < 0.5f) { p.AddRectangle(r); return p; }
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Makes the full-size picture.</summary>
        public static Bitmap RenderFull(Project p)
        {
            var bmp = new Bitmap(p.Style.Width, p.Style.Height, PixelFormat.Format24bppRgb);
            bmp.SetResolution(300, 300);
            using (var g = Graphics.FromImage(bmp))
                Draw(g, p, new Options { Scale = 1f, Full = true });
            return bmp;
        }

        public static void Save(Project p, string path)
        {
            using (var bmp = RenderFull(p))
                SaveBitmap(bmp, path, p.Style.JpegQuality);
        }

        public static void SaveBitmap(Bitmap bmp, string path, int quality)
        {
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            string tmp = path + ".saving";
            if (ext == ".png") bmp.Save(tmp, ImageFormat.Png);
            else if (ext == ".bmp") bmp.Save(tmp, ImageFormat.Bmp);
            else
            {
                var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using (var ep = new EncoderParameters(1))
                {
                    ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)Math.Max(50, Math.Min(100, quality)));
                    bmp.Save(tmp, codec, ep);
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }
    }
}
