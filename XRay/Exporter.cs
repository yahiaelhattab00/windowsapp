using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ElhattabXRay
{
    /// <summary>Saving X-rays at full quality: 16-bit TIFF, DICOM (intra-oral X-ray) and PDF.
    /// The X-ray file itself is never changed; only the turn and mirror are applied.</summary>
    public static class Exporter
    {
        public const string TiffFilter = "TIFF 16-bit, full quality|*.tif";
        public const string DicomFilter = "DICOM|*.dcm";
        public const string PdfFilter = "PDF|*.pdf";

        // ------------------------------------------------------------------ pixels
        /// <summary>The file's own 16-bit pixels, white = high (MONOCHROME2), turned and mirrored like on screen.</summary>
        public static ushort[] Pixels(XImage x, out int w, out int h)
        {
            int fw, fh; bool inv;
            var raw = ImageLoader.LoadRaw(x.FullPath, out fw, out fh, out inv);
            if (inv) for (int i = 0; i < raw.Length; i++) raw[i] = (ushort)(65535 - raw[i]);
            return Orient(raw, fw, fh, x.Rotation, x.FlipH, out w, out h);
        }

        /// <summary>Same turn as ImageOps.Orient: clockwise by 0/90/180/270, then mirrored left-right.</summary>
        public static ushort[] Orient(ushort[] s, int w, int h, int rotation, bool flip, out int nw, out int nh)
        {
            rotation = Settings.Norm(rotation);
            bool swap = rotation == 90 || rotation == 270;
            nw = swap ? h : w; nh = swap ? w : h;
            if (rotation == 0 && !flip) return s;
            var o = new ushort[s.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int ox, oy;
                    switch (rotation)
                    {
                        case 90: ox = h - 1 - y; oy = x; break;
                        case 180: ox = w - 1 - x; oy = h - 1 - y; break;
                        case 270: ox = y; oy = w - 1 - x; break;
                        default: ox = x; oy = y; break;
                    }
                    if (flip) ox = nw - 1 - ox;
                    o[oy * nw + ox] = s[y * w + x];
                }
            return o;
        }

        /// <summary>Darkest and brightest real pixel (KP's cut corners, a block of the top value at the corners, are left out).</summary>
        static void Range(ushort[] p, int w, int h, out int lo, out int hi)
        {
            ushort top = 0; foreach (var v in p) if (v > top) top = v;
            bool cornersTop = p.Length > 0 && (p[0] == top || p[w - 1] == top || p[(h - 1) * w] == top || p[p.Length - 1] == top);
            lo = 65535; hi = 0;
            foreach (var v in p)
            {
                if (cornersTop && v == top) continue;
                if (v < lo) lo = v; if (v > hi) hi = v;
            }
            if (hi <= lo) { lo = 0; hi = top > 0 ? top : 65535; }
        }

        /// <summary>Levels for a viewer's window: 0.5% to 99.8% of the picture.</summary>
        static void Window(ushort[] p, out int lo, out int hi)
        {
            var hist = new int[65536]; foreach (var v in p) hist[v]++;
            long n = p.Length, acc = 0; lo = 0; hi = 65535;
            for (int i = 0; i < 65536; i++) { acc += hist[i]; if (acc >= n * 0.005) { lo = i; break; } }
            acc = 0;
            for (int i = 65535; i >= 0; i--) { acc += hist[i]; if (acc >= n * 0.002) { hi = i; break; } }
            if (hi <= lo) hi = lo + 1;
        }

        static double MmPerPixel(XImage x)
        {
            if (x.MmPerPixel > 0) return x.MmPerPixel;
            var s = Settings.Current; return s != null && s.MmPerPixel > 0 ? s.MmPerPixel : 0;
        }

        // ------------------------------------------------------------------ TIFF
        /// <summary>16-bit grey TIFF with every level of the sensor kept. The levels are spread from the darkest to the
        /// brightest pixel (a straight line, nothing merged), so it opens right in any program, not almost white.</summary>
        public static void SaveTiff16(XImage x, string path)
        {
            int w, h; var p = Pixels(x, out w, out h);
            int lo, hi; Range(p, w, h, out lo, out hi);
            double k = 65535.0 / (hi - lo);
            var o = new ushort[p.Length];
            for (int i = 0; i < p.Length; i++) { double v = (p[i] - lo) * k; o[i] = (ushort)(v < 0 ? 0 : v > 65535 ? 65535 : v + 0.5); }
            double mm = MmPerPixel(x), dpi = mm > 0 ? 25.4 / mm : 96;
            var src = BitmapSource.Create(w, h, dpi, dpi, PixelFormats.Gray16, null, o, w * 2);
            var enc = new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw };
            enc.Frames.Add(BitmapFrame.Create(src));
            WriteVia(path, fs => enc.Save(fs));
        }

        internal static void WriteVia(string path, Action<Stream> write)
        {
            string tmp = path + ".part";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write)) write(fs);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        // ------------------------------------------------------------------ DICOM
        const string IntraOralForPresentation = "1.2.840.10008.5.1.4.1.1.1.3";
        const string ExplicitLittle = "1.2.840.10008.1.2.1";
        const string ImplClass = "2.25.302518766457820395106937127381926114523";

        /// <summary>A UID under 2.25 (made from a new random GUID, written as one big decimal number).</summary>
        public static string NewUid()
        {
            var b = Guid.NewGuid().ToByteArray();
            var digits = new List<int> { 0 };
            foreach (byte x in b)
            {
                int carry = x;
                for (int i = 0; i < digits.Count; i++) { int v = digits[i] * 256 + carry; digits[i] = v % 10; carry = v / 10; }
                while (carry > 0) { digits.Add(carry % 10); carry /= 10; }
            }
            var sb = new StringBuilder("2.25.");
            for (int i = digits.Count - 1; i >= 0; i--) sb.Append((char)('0' + digits[i]));
            return sb.ToString();
        }

        class Dcm
        {
            readonly MemoryStream ms = new MemoryStream();
            public byte[] Bytes { get { return ms.ToArray(); } }
            public void Tag(int group, int elem, string vr, byte[] value)
            {
                var w = new BinaryWriter(ms);
                w.Write((ushort)group); w.Write((ushort)elem); w.Write(Encoding.ASCII.GetBytes(vr));
                bool longForm = vr == "OB" || vr == "OW" || vr == "SQ" || vr == "UN" || vr == "UT";
                if (longForm) { w.Write((ushort)0); w.Write((uint)value.Length); }
                else w.Write((ushort)value.Length);
                w.Write(value); w.Flush();
            }
            public void Str(int g, int e, string vr, string v, bool utf8 = false)
            {
                var b = (utf8 ? Encoding.UTF8 : Encoding.ASCII).GetBytes(v ?? "");
                if (b.Length % 2 == 1) { Array.Resize(ref b, b.Length + 1); b[b.Length - 1] = vr == "UI" ? (byte)0 : (byte)' '; }
                Tag(g, e, vr, b);
            }
            public void US(int g, int e, int v) { Tag(g, e, "US", BitConverter.GetBytes((ushort)v)); }
            public void UL(int g, int e, uint v) { Tag(g, e, "UL", BitConverter.GetBytes(v)); }
        }

        static string Ds(double v) { string s = v.ToString("0.######", CultureInfo.InvariantCulture); return s.Length > 16 ? s.Substring(0, 16) : s; }

        /// <summary>DICOM intra-oral X-ray (for presentation), 16 bits, uncompressed, with the patient's name, number,
        /// birth date and sex, the date taken, the tooth and the clinic. Dental viewers and other X-ray programs open it.</summary>
        public static void SaveDicom(XImage x, Patient p, string path)
        {
            int w, h; var px = Pixels(x, out w, out h);
            if (w > 65535 || h > 65535) throw new InvalidDataException("This X-ray is too big for DICOM.");
            int lo, hi; Window(px, out lo, out hi);
            var st = Settings.Current ?? new Settings();
            DateTime taken = x.TakenAt == DateTime.MinValue ? DateTime.Now : x.TakenAt;
            string sop = NewUid();
            DateTime b; string birth = p != null && Store.TryDate(p.BirthDate, out b) ? b.ToString("yyyyMMdd") : "";
            string sex = p == null ? "" : p.Gender == "Male" ? "M" : p.Gender == "Female" ? "F" : "";
            string name = p == null ? "" : (p.Name ?? "").Trim().Replace("\\", " ");
            if (name.Length > 60) name = name.Substring(0, 60);

            var d = new Dcm();
            d.Str(0x0008, 0x0005, "CS", "ISO_IR 192");                       // names in UTF-8 (Arabic)
            d.Str(0x0008, 0x0008, "CS", "ORIGINAL\\PRIMARY");
            d.Str(0x0008, 0x0016, "UI", IntraOralForPresentation);
            d.Str(0x0008, 0x0018, "UI", sop);
            d.Str(0x0008, 0x0020, "DA", taken.ToString("yyyyMMdd"));
            d.Str(0x0008, 0x0023, "DA", taken.ToString("yyyyMMdd"));
            d.Str(0x0008, 0x0030, "TM", taken.ToString("HHmmss"));
            d.Str(0x0008, 0x0033, "TM", taken.ToString("HHmmss"));
            d.Str(0x0008, 0x0050, "SH", "");
            d.Str(0x0008, 0x0060, "CS", "IO");
            d.Str(0x0008, 0x0068, "CS", "FOR PRESENTATION");
            d.Str(0x0008, 0x0070, "LO", "Elhattab X-Ray");
            d.Str(0x0008, 0x0080, "LO", Trim64(st.ClinicName), true);
            d.Str(0x0008, 0x0090, "PN", "");
            d.Str(0x0010, 0x0010, "PN", name, true);
            d.Str(0x0010, 0x0020, "LO", p == null ? "" : Trim64(p.Code), true);
            d.Str(0x0010, 0x0030, "DA", birth);
            d.Str(0x0010, 0x0040, "CS", sex);
            if (MmPerPixel(x) > 0) d.Str(0x0018, 0x1164, "DS", Ds(MmPerPixel(x)) + "\\" + Ds(MmPerPixel(x)));
            d.Str(0x0020, 0x000D, "UI", NewUid());
            d.Str(0x0020, 0x000E, "UI", NewUid());
            d.Str(0x0020, 0x0010, "SH", "");
            d.Str(0x0020, 0x0011, "IS", "1");
            d.Str(0x0020, 0x0013, "IS", "1");
            d.Str(0x0020, 0x0020, "CS", "");
            d.Str(0x0020, 0x4000, "LT", Trim64((Teeth.Describe(x.Teeth) + (string.IsNullOrEmpty(x.Note) ? "" : " · " + x.Note)).Trim()), true);
            d.US(0x0028, 0x0002, 1);
            d.Str(0x0028, 0x0004, "CS", "MONOCHROME2");
            d.US(0x0028, 0x0010, h);
            d.US(0x0028, 0x0011, w);
            if (MmPerPixel(x) > 0) d.Str(0x0028, 0x0030, "DS", Ds(MmPerPixel(x)) + "\\" + Ds(MmPerPixel(x)));
            d.US(0x0028, 0x0100, 16);
            d.US(0x0028, 0x0101, 16);
            d.US(0x0028, 0x0102, 15);
            d.US(0x0028, 0x0103, 0);
            d.Str(0x0028, 0x0301, "CS", "NO");
            d.Str(0x0028, 0x1050, "DS", Ds((lo + hi) / 2.0));
            d.Str(0x0028, 0x1051, "DS", Ds(Math.Max(1, hi - lo)));
            d.Str(0x0028, 0x1052, "DS", "0");
            d.Str(0x0028, 0x1053, "DS", "1");
            d.Str(0x0028, 0x1054, "LO", "US");
            d.Str(0x0028, 0x2110, "CS", "00");
            var pix = new byte[px.Length * 2];
            Buffer.BlockCopy(px, 0, pix, 0, pix.Length);
            d.Tag(0x7FE0, 0x0010, "OW", pix);

            var meta = new Dcm();
            meta.Tag(0x0002, 0x0001, "OB", new byte[] { 0, 1 });
            meta.Str(0x0002, 0x0002, "UI", IntraOralForPresentation);
            meta.Str(0x0002, 0x0003, "UI", sop);
            meta.Str(0x0002, 0x0010, "UI", ExplicitLittle);
            meta.Str(0x0002, 0x0012, "UI", ImplClass);
            meta.Str(0x0002, 0x0013, "SH", "ELHATTAB_XRAY");
            var mb = meta.Bytes;
            var len = new Dcm(); len.UL(0x0002, 0x0000, (uint)mb.Length);

            WriteVia(path, fs =>
            {
                fs.Write(new byte[128], 0, 128);
                fs.Write(Encoding.ASCII.GetBytes("DICM"), 0, 4);
                var lb = len.Bytes; fs.Write(lb, 0, lb.Length);
                fs.Write(mb, 0, mb.Length);
                var db = d.Bytes; fs.Write(db, 0, db.Length);
            });
        }

        static string Trim64(string s) { s = (s ?? "").Trim(); return s.Length > 60 ? s.Substring(0, 60) : s; }

        // ------------------------------------------------------------------ PDF
        /// <summary>A PDF with one picture per page (each page drawn already, at print quality, so Arabic names and the logo look right).
        /// Page sizes are in points (1/72 inch).</summary>
        public static void SavePdf(string path, IList<Bitmap> pages, IList<SizeF> pageSizes)
        {
            var jpgs = pages.Select(Jpeg).ToList();
            WriteVia(path, fs =>
            {
                var offs = new List<long>();
                Action<string> W = t => { var bt = Encoding.ASCII.GetBytes(t); fs.Write(bt, 0, bt.Length); };
                W("%PDF-1.4\n"); fs.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }, 0, 6);
                int n = pages.Count;
                // objects: 1 catalog, 2 pages, then per page: page, content, image
                Func<int, int> pageObj = i => 3 + i * 3;
                offs.Add(fs.Position); W("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
                offs.Add(fs.Position);
                W("2 0 obj\n<< /Type /Pages /Count " + n + " /Kids [" + string.Join(" ", Enumerable.Range(0, n).Select(i => pageObj(i) + " 0 R")) + "] >>\nendobj\n");
                for (int i = 0; i < n; i++)
                {
                    float pw = pageSizes[i].Width, ph = pageSizes[i].Height;
                    string P(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
                    int po = pageObj(i), co = po + 1, io = po + 2;
                    offs.Add(fs.Position);
                    W(po + " 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + P(pw) + " " + P(ph) + "] /Resources << /XObject << /Im0 " + io + " 0 R >> >> /Contents " + co + " 0 R >>\nendobj\n");
                    string content = "q " + P(pw) + " 0 0 " + P(ph) + " 0 0 cm /Im0 Do Q\n";
                    offs.Add(fs.Position);
                    W(co + " 0 obj\n<< /Length " + content.Length + " >>\nstream\n" + content + "endstream\nendobj\n");
                    offs.Add(fs.Position);
                    W(io + " 0 obj\n<< /Type /XObject /Subtype /Image /Width " + pages[i].Width + " /Height " + pages[i].Height +
                      " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " + jpgs[i].Length + " >>\nstream\n");
                    fs.Write(jpgs[i], 0, jpgs[i].Length);
                    W("\nendstream\nendobj\n");
                }
                long xref = fs.Position;
                W("xref\n0 " + (offs.Count + 1) + "\n0000000000 65535 f \n");
                foreach (var o in offs) W(o.ToString("0000000000") + " 00000 n \n");
                W("trailer\n<< /Size " + (offs.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
            });
        }

        internal static byte[] Jpeg(Bitmap b)
        {
            using (var ms = new MemoryStream())
            {
                var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                var ps = new EncoderParameters(1); ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
                using (var rgb = new Bitmap(b.Width, b.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(rgb)) { g.Clear(System.Drawing.Color.White); g.DrawImage(b, 0, 0, b.Width, b.Height); }
                    rgb.Save(ms, enc, ps);
                }
                return ms.ToArray();
            }
        }

        /// <summary>Picture of an X-ray as it looks in the app (its look, turn and adjustments), ready to print or put in a PDF.</summary>
        public static Bitmap Rendered(XImage x)
        {
            return ImageOps.ToRgb(ImageOps.Render(ImageLoader.Load(x.FullPath), x), x.Filter);
        }

        /// <summary>A file name that isn't taken yet in the folder.</summary>
        public static string FreeName(string dir, string name, string ext)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            string path = Path.Combine(dir, name + ext);
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, name + " -" + i + ext);
            return path;
        }
    }
}
