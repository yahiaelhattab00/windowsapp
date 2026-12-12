using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ElhattabMontage
{
    /// <summary>One photo file. Only a smaller copy is kept in memory; the full photo is read again when saving.</summary>
    public sealed class Photo : IDisposable
    {
        public const int PreviewMax = 1800;
        public readonly string Path;
        public readonly Bitmap Preview;
        public readonly int Width, Height;          // full size, after the camera's turn is applied

        Photo(string path, Bitmap preview, int w, int h) { Path = path; Preview = preview; Width = w; Height = h; }

        public static readonly string[] Extensions = { ".jpg", ".jpeg", ".jpe", ".png", ".bmp", ".gif", ".tif", ".tiff" };

        public static bool IsPhotoFile(string path)
        {
            var ext = (System.IO.Path.GetExtension(path) ?? "").ToLowerInvariant();
            return Extensions.Contains(ext);
        }

        public static Photo Load(string path)
        {
            using (var full = LoadFull(path))
            {
                int w = full.Width, h = full.Height;
                double s = Math.Min(1.0, PreviewMax / (double)Math.Max(w, h));
                var pv = new Bitmap(Math.Max(1, (int)Math.Round(w * s)), Math.Max(1, (int)Math.Round(h * s)), PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(pv))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingMode = CompositingMode.SourceCopy;
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(full, new Rectangle(0, 0, pv.Width, pv.Height), 0, 0, w, h, GraphicsUnit.Pixel, ia);
                    }
                }
                return new Photo(path, pv, w, h);
            }
        }

        /// <summary>Reads the whole photo (no file lock) and turns it the way the camera says it was held.</summary>
        public static Bitmap LoadFull(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            using (var ms = new MemoryStream(data))
            using (var img = Image.FromStream(ms, true, false))
            {
                var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppPArgb);
                bmp.SetResolution(96, 96);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(img, 0, 0, img.Width, img.Height);
                }
                try
                {
                    if (img.PropertyIdList.Contains(0x0112))
                    {
                        int o = img.GetPropertyItem(0x0112).Value[0];
                        RotateFlipType t;
                        switch (o)
                        {
                            case 2: t = RotateFlipType.RotateNoneFlipX; break;
                            case 3: t = RotateFlipType.Rotate180FlipNone; break;
                            case 4: t = RotateFlipType.Rotate180FlipX; break;
                            case 5: t = RotateFlipType.Rotate90FlipX; break;
                            case 6: t = RotateFlipType.Rotate90FlipNone; break;
                            case 7: t = RotateFlipType.Rotate270FlipX; break;
                            case 8: t = RotateFlipType.Rotate270FlipNone; break;
                            default: t = RotateFlipType.RotateNoneFlipNone; break;
                        }
                        if (t != RotateFlipType.RotateNoneFlipNone) bmp.RotateFlip(t);
                    }
                }
                catch { }
                return bmp;
            }
        }

        public void Dispose() { Preview.Dispose(); }
    }

    /// <summary>A place in the montage and how its photo sits there.</summary>
    public sealed class Slot
    {
        public Photo Photo;
        public float Zoom = 1f;         // 1 = just fills the cell (or just fits, when Fit)
        public float PanX, PanY;        // -1..1, share of the part that sticks out
        public int Turns;               // quarter turns to the right, 0..3
        public bool Flip;
        public bool Fit;                // show the whole photo instead of filling the cell
        public string Label = "";

        public Slot Clone() { return (Slot)MemberwiseClone(); }
        public void ResetCrop() { Zoom = 1f; PanX = PanY = 0; }
    }

    public enum TextPlace { None, Top, Bottom }
    public enum Corner { BottomRight, BottomLeft, TopRight, TopLeft, Center }

    /// <summary>How the montage looks. Sizes of gaps and text are kept as thousandths of the picture's short side,
    /// so they look the same at any picture size. Saved between sessions.</summary>
    public sealed class Style
    {
        public string SizeName = "Square 2048";
        public int Width = 2048, Height = 2048;
        public int Gap = 12, Margin = 12, Rounding = 0;      // ‰ of short side
        public int BackColor = Color.White.ToArgb();
        public bool FitNewPhotos = false;
        public bool Numbers = false;
        public int LabelSize = 34;                            // ‰
        public string Caption = "";
        public TextPlace CaptionPlace = TextPlace.None;
        public int CaptionSize = 45;                          // ‰
        public int CaptionColor = Color.FromArgb(30, 30, 30).ToArgb();
        public bool CaptionBold = true;
        public string Watermark = "";
        public Corner WatermarkCorner = Corner.BottomRight;
        public int WatermarkSize = 28;                        // ‰
        public int WatermarkOpacity = 70;                     // %
        public string LogoPath = "";
        public Corner LogoCorner = Corner.TopRight;
        public int LogoSize = 160;                            // ‰ of picture width
        public int JpegQuality = 95;

        public Style Clone() { return (Style)MemberwiseClone(); }

        public float Unit { get { return Math.Min(Width, Height) / 1000f; } }

        static readonly FieldInfo[] Fields = typeof(Style).GetFields(BindingFlags.Public | BindingFlags.Instance);

        public string Save()
        {
            var lines = new List<string>();
            foreach (var f in Fields)
            {
                object v = f.GetValue(this);
                string s = v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
                lines.Add(f.Name + "=" + (s ?? "").Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n"));
            }
            return string.Join("\r\n", lines);
        }

        static string Unescape(string s)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length) { i++; sb.Append(s[i] == 'n' ? '\n' : s[i]); }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }

        public static Style Load(string text)
        {
            var st = new Style();
            if (string.IsNullOrEmpty(text)) return st;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var f = Fields.FirstOrDefault(x => x.Name == line.Substring(0, eq));
                if (f == null) continue;
                string val = Unescape(line.Substring(eq + 1));
                try
                {
                    object o;
                    if (f.FieldType == typeof(string)) o = val;
                    else if (f.FieldType.IsEnum) o = Enum.Parse(f.FieldType, val);
                    else o = Convert.ChangeType(val, f.FieldType, CultureInfo.InvariantCulture);
                    f.SetValue(st, o);
                }
                catch { }
            }
            st.Width = Math.Max(200, Math.Min(12000, st.Width));
            st.Height = Math.Max(200, Math.Min(12000, st.Height));
            return st;
        }
    }

    public sealed class Project
    {
        public List<Slot> Slots = new List<Slot>();
        public string LayoutKey;
        public Style Style = new Style();

        public int Count { get { return Slots.Count; } }

        public Layout Layout
        {
            get
            {
                var all = Layouts.For(Math.Max(1, Count));
                return all.FirstOrDefault(l => l.Key == LayoutKey) ?? all[0];
            }
        }

        public Project Clone()
        {
            return new Project { Slots = Slots.Select(s => s.Clone()).ToList(), LayoutKey = LayoutKey, Style = Style.Clone() };
        }
    }
}
