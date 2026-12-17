using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ElhattabXRay
{
    /// <summary>A grey X-ray image, 8 bits per pixel, row by row.</summary>
    public class GrayImage
    {
        public int W, H;
        public byte[] Px;
        public bool[] Mask;          // pixels outside the sensor's picture (KP's cut corners), shown black
        public byte[] Plain;         // the picture exactly as Windows shows the file (its own conversion to 8 bits, no stretching); null for DICOM
        public float[] F;            // full-precision picture (0..1) when the file is 16-bit; used for the enhancement
        public GrayImage(int w, int h) { W = w; H = h; Px = new byte[w * h]; }
    }

    /// <summary>Opens PNG, JPEG, BMP, TIFF (8 or 16 bit) and uncompressed DICOM X-rays.</summary>
    public static class ImageLoader
    {
        public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".dcm" };

        public static bool Supported(string path)
        {
            return Array.IndexOf(Extensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;
        }

        public static GrayImage Load(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            if (IsDicom(data)) return Dicom(data);
            return Wpf(data);
        }

        static GrayImage Wpf(byte[] data)
        {
            using (var ms = new MemoryStream(data))
            {
                var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                BitmapSource f = dec.Frames[0];
                int w = f.PixelWidth, h = f.PixelHeight;
                var fmt = f.Format;
                if (fmt == PixelFormats.Gray16 || fmt == PixelFormats.Rgb48 || fmt == PixelFormats.Rgba64 || fmt == PixelFormats.Prgba64)
                {
                    if (fmt != PixelFormats.Gray16) f = new FormatConvertedBitmap(f, PixelFormats.Gray16, null, 0);
                    var raw = new ushort[w * h];
                    f.CopyPixels(raw, w * 2, 0);
                    var g16 = From16(raw, w, h, false);
                    // What Windows Photos shows for this file: its levels as they are, top 8 bits (the file is marked sRGB).
                    // (2.77 used WPF's Gray16->Gray8 conversion, which treats Gray16 as linear light and brightens every
                    // level: the X-rays came out almost white.) A faint file, not spread yet by "Fix faint X-rays", would
                    // look almost white in Windows too, so it is shown spread, the way the file will look once fixed.
                    try
                    {
                        if (!Levels.IsFaint(raw, w, h))
                        {
                            var plain = new byte[w * h];
                            for (int i = 0; i < plain.Length; i++) plain[i] = (byte)(raw[i] >> 8);
                            if (g16.Mask != null) for (int i = 0; i < plain.Length; i++) if (g16.Mask[i]) plain[i] = 0;
                            g16.Plain = plain;
                        }
                    }
                    catch { }
                    return g16;
                }
                if (fmt != PixelFormats.Gray8) f = new FormatConvertedBitmap(f, PixelFormats.Gray8, null, 0);
                var g = new GrayImage(w, h);
                f.CopyPixels(g.Px, w, 0);
                g.Plain = g.Px;                                  // an 8-bit file is already what Windows shows
                return g;
            }
        }

        /// <summary>Pixels at the top value that touch a corner: the cut corners of KP's X-rays.</summary>
        internal static bool[] CornerMask(ushort[] raw, int w, int h)
        {
            ushort mx = 0; foreach (var v in raw) if (v > mx) mx = v;
            var mask = new bool[raw.Length];
            var q = new Stack<int>();
            foreach (int c in new[] { 0, w - 1, (h - 1) * w, h * w - 1 })
                if (raw[c] == mx && !mask[c]) { mask[c] = true; q.Push(c); }
            int count = 0;
            while (q.Count > 0)
            {
                int i = q.Pop(); count++;
                int x = i % w, y = i / w;
                if (x > 0 && !mask[i - 1] && raw[i - 1] == mx) { mask[i - 1] = true; q.Push(i - 1); }
                if (x < w - 1 && !mask[i + 1] && raw[i + 1] == mx) { mask[i + 1] = true; q.Push(i + 1); }
                if (y > 0 && !mask[i - w] && raw[i - w] == mx) { mask[i - w] = true; q.Push(i - w); }
                if (y < h - 1 && !mask[i + w] && raw[i + w] == mx) { mask[i + w] = true; q.Push(i + w); }
            }
            return count > 0 && count < raw.Length / 3 ? mask : null;
        }

        /// <summary>16-bit to 8-bit: stretches between the 0.5% and 99.8% levels of the picture, so the sensor's full range is used.</summary>
        static GrayImage From16(ushort[] raw, int w, int h, bool invert)
        {
            var mask = CornerMask(raw, w, h);
            var hist = new int[65536];
            long n = 0;
            for (int i = 0; i < raw.Length; i++) if (mask == null || !mask[i]) { hist[raw[i]]++; n++; }
            long acc = 0; int lo = 0, hi = 65535;
            for (int i = 0; i < 65536; i++) { acc += hist[i]; if (acc >= n * 0.005) { lo = i; break; } }
            acc = 0;
            for (int i = 65535; i >= 0; i--) { acc += hist[i]; if (acc >= n * 0.002) { hi = i; break; } }
            if (hi <= lo) { hi = lo + 1; }
            var g = new GrayImage(w, h);
            double k = 255.0 / (hi - lo);
            g.F = new float[raw.Length];
            float kf = 1f / (hi - lo);
            for (int i = 0; i < raw.Length; i++)
            {
                float fv = (raw[i] - lo) * kf; if (invert) fv = 1 - fv;
                g.F[i] = fv < -0.1f ? -0.1f : fv > 1.2f ? 1.2f : fv;
                int v = (int)((raw[i] - lo) * k);
                if (v < 0) v = 0; else if (v > 255) v = 255;
                g.Px[i] = (byte)(invert ? 255 - v : v);
                if (mask != null && mask[i]) g.Px[i] = 0;
            }
            g.Mask = mask;
            return g;
        }

        // ------------------------------------------------------------------ DICOM (uncompressed, monochrome)
        static bool IsDicom(byte[] d)
        {
            return d.Length > 132 && d[128] == 'D' && d[129] == 'I' && d[130] == 'C' && d[131] == 'M';
        }

        static GrayImage Dicom(byte[] d)
        {
            int cols, rows; bool invert;
            var raw = DicomRaw(d, out cols, out rows, out invert);
            return From16(raw, cols, rows, invert);
        }

        /// <summary>The file's own pixels at full depth (16-bit; 8-bit files are spread to 16), for exporting
        /// without losing anything. invert = the file stores white as 0 (DICOM MONOCHROME1).</summary>
        public static ushort[] LoadRaw(string path, out int w, out int h, out bool invert)
        {
            byte[] data = File.ReadAllBytes(path);
            invert = false;
            if (IsDicom(data)) return DicomRaw(data, out w, out h, out invert);
            using (var ms = new MemoryStream(data))
            {
                var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                BitmapSource f = dec.Frames[0];
                w = f.PixelWidth; h = f.PixelHeight;
                var fmt = f.Format;
                var raw = new ushort[w * h];
                if (fmt == PixelFormats.Gray16 || fmt == PixelFormats.Rgb48 || fmt == PixelFormats.Rgba64 || fmt == PixelFormats.Prgba64)
                {
                    if (fmt != PixelFormats.Gray16) f = new FormatConvertedBitmap(f, PixelFormats.Gray16, null, 0);
                    f.CopyPixels(raw, w * 2, 0);
                    return raw;
                }
                if (fmt != PixelFormats.Gray8) f = new FormatConvertedBitmap(f, PixelFormats.Gray8, null, 0);
                var px = new byte[w * h];
                f.CopyPixels(px, w, 0);
                for (int i = 0; i < px.Length; i++) raw[i] = (ushort)(px[i] * 257);
                return raw;
            }
        }

        static ushort[] DicomRaw(byte[] d, out int outCols, out int outRows, out bool outInvert)
        {
            int pos = 132;
            bool explicitVr = true, metaDone = false;
            int rows = 0, cols = 0, bits = 16, signedPx = 0, frames = 1;
            string photometric = "MONOCHROME2", syntax = "";
            double slope = 1, intercept = 0;
            while (pos + 8 <= d.Length)
            {
                ushort group = BitConverter.ToUInt16(d, pos), elem = BitConverter.ToUInt16(d, pos + 2);
                if (!metaDone && group != 0x0002)
                {
                    metaDone = true;
                    explicitVr = syntax != "1.2.840.10008.1.2";
                    if (syntax != "" && syntax != "1.2.840.10008.1.2" && syntax != "1.2.840.10008.1.2.1")
                        throw new NotSupportedException("This DICOM file is compressed (" + syntax + ") and can't be opened yet.");
                }
                bool expl = group == 0x0002 || explicitVr;
                string vr = "";
                int hdr; long len;
                if (expl && group != 0xFFFE)
                {
                    vr = Encoding.ASCII.GetString(d, pos + 4, 2);
                    if (vr == "OB" || vr == "OW" || vr == "OF" || vr == "SQ" || vr == "UT" || vr == "UN" || vr == "OD" || vr == "OL" || vr == "UC" || vr == "UR")
                    { len = BitConverter.ToUInt32(d, pos + 8); hdr = 12; }
                    else { len = BitConverter.ToUInt16(d, pos + 6); hdr = 8; }
                }
                else { len = BitConverter.ToUInt32(d, pos + 4); hdr = 8; }
                int start = pos + hdr;

                if (group == 0x7FE0 && elem == 0x0010)
                {
                    if (len == 0xFFFFFFFF) throw new NotSupportedException("This DICOM file is compressed and can't be opened yet.");
                    if (rows <= 0 || cols <= 0) throw new InvalidDataException("DICOM file without image size.");
                    var raw = new ushort[rows * cols];
                    if (bits == 8) for (int i = 0; i < raw.Length && start + i < d.Length; i++) raw[i] = d[start + i];
                    else
                        for (int i = 0; i < raw.Length && start + i * 2 + 1 < d.Length; i++)
                        {
                            int v = signedPx == 1 ? BitConverter.ToInt16(d, start + i * 2) : BitConverter.ToUInt16(d, start + i * 2);
                            v = (int)(v * slope + intercept) + (signedPx == 1 ? 32768 : 0);
                            raw[i] = (ushort)Math.Max(0, Math.Min(65535, v));
                        }
                    outCols = cols; outRows = rows; outInvert = photometric.Trim() == "MONOCHROME1";
                    return raw;
                }

                if (len == 0xFFFFFFFF)
                {
                    // sequence of unknown length: jump past its end marker (FFFE,E0DD)
                    int p = start; bool found = false;
                    while (p + 8 <= d.Length)
                    {
                        if (BitConverter.ToUInt16(d, p) == 0xFFFE && BitConverter.ToUInt16(d, p + 2) == 0xE0DD) { pos = p + 8; found = true; break; }
                        p += 2;
                    }
                    if (!found) break;
                    continue;
                }
                if (start + len > d.Length) break;
                int l = (int)len;
                if (group == 0x0002 && elem == 0x0010) syntax = Str(d, start, l);
                else if (group == 0x0028)
                {
                    if (elem == 0x0010) rows = BitConverter.ToUInt16(d, start);
                    else if (elem == 0x0011) cols = BitConverter.ToUInt16(d, start);
                    else if (elem == 0x0100) bits = BitConverter.ToUInt16(d, start);
                    else if (elem == 0x0103) signedPx = BitConverter.ToUInt16(d, start);
                    else if (elem == 0x0004) photometric = Str(d, start, l);
                    else if (elem == 0x0008) int.TryParse(Str(d, start, l), out frames);
                    else if (elem == 0x1053) double.TryParse(Str(d, start, l), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out slope);
                    else if (elem == 0x1052) double.TryParse(Str(d, start, l), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out intercept);
                }
                pos = start + l;
            }
            throw new InvalidDataException("No image found in this DICOM file.");
        }

        static string Str(byte[] d, int start, int len) { return Encoding.ASCII.GetString(d, start, len).Trim('\0', ' '); }
    }
}
