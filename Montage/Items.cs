using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ElhattabMontage
{
    public enum ItemKind { Text, Shape, Icon, Photo, Logo }
    public enum ShapeKind { Rect, RoundRect, Ellipse, Triangle, Star, Line, Arrow, DoubleArrow }
    public enum IconKind { Tooth, Check, Cross, Star, Heart, Sparkle, Phone, Location, Clock, Calendar, At, Arrow }
    public enum TextAlign { Left, Center, Right }

    /// <summary>Something placed freely on the page, over the photos: text, a shape, an icon, a photo or a logo.
    /// Its centre is kept as a share (0..1) of the page's width and height; its size, font size and line widths
    /// in thousandths of the page's short side, so it keeps its look at any picture size.</summary>
    public sealed class Item
    {
        public ItemKind Kind;
        public float X = 0.5f, Y = 0.5f;      // centre, share of page width / height
        public float W = 400, H = 200;        // ‰ of short side (text: H follows the text)
        public float Rotation;                // degrees, clockwise
        public int Opacity = 100;             // %
        public bool Locked, Hidden;
        public string Name = "";

        // text
        public string Text = "";
        public string Font = "Segoe UI";
        public float FontSize = 60;           // ‰
        public bool Bold = true, Italic;
        public TextAlign Align = TextAlign.Center;
        public int LineSpacing = 115;         // %
        public int Color = System.Drawing.Color.FromArgb(30, 30, 30).ToArgb();
        public int OutlineColor = System.Drawing.Color.White.ToArgb();
        public float Outline;                 // ‰ (0 = none)
        public bool Shadow;
        public int BoxColor;                  // ARGB, 0 = no box behind the text
        public float BoxRound = 20;           // ‰

        // shape
        public ShapeKind Shape = ShapeKind.Rect;
        public int Fill = System.Drawing.Color.FromArgb(52, 80, 63).ToArgb();
        public int Stroke = System.Drawing.Color.FromArgb(194, 164, 77).ToArgb();
        public float StrokeWidth;             // ‰
        public bool Dashed;
        public float Round = 40;              // ‰, rounded rectangle corners

        // icon
        public IconKind Icon = IconKind.Tooth;

        // logo
        public string LogoPath = "builtin:mark-white";

        // photo (and photo border, also used by logos)
        public Slot Slot;                     // the photo, its crop and its edits (photo items only)
        public float Border;                  // ‰
        public int BorderColor = System.Drawing.Color.White.ToArgb();

        public bool IsLine { get { return Kind == ItemKind.Shape && (Shape == ShapeKind.Line || Shape == ShapeKind.Arrow || Shape == ShapeKind.DoubleArrow); } }

        public Item Clone()
        {
            var c = (Item)MemberwiseClone();
            c.Slot = Slot != null ? Slot.Clone() : null;
            return c;
        }

        public string Title
        {
            get
            {
                if (!string.IsNullOrEmpty(Name)) return Name;
                switch (Kind)
                {
                    case ItemKind.Text:
                        var t = (Text ?? "").Replace("\r", "").Replace("\n", " ").Trim();
                        return "Text: " + (t.Length > 22 ? t.Substring(0, 22) + "…" : t.Length == 0 ? "(empty)" : t);
                    case ItemKind.Shape: return Shape == ShapeKind.RoundRect ? "Rounded box" : Shape == ShapeKind.Rect ? "Box" : Shape == ShapeKind.DoubleArrow ? "Double arrow" : Shape.ToString();
                    case ItemKind.Icon: return "Icon: " + Icon;
                    case ItemKind.Photo: return "Photo" + (Slot != null && Slot.Photo != null ? ": " + Slot.Photo.Name : "");
                    default: return "Logo";
                }
            }
        }

        // ---- ready-made items ----

        public static Item NewText(string text, float size = 60, bool bold = true)
        {
            return new Item { Kind = ItemKind.Text, Text = text, FontSize = size, Bold = bold, W = Math.Max(200, Math.Min(900, size * Math.Max(4, Longest(text)) * 0.62f)) };
        }

        static int Longest(string t) { return (t ?? "").Replace("\r", "").Split('\n').Max(x => x.Length); }

        public static Item NewShape(ShapeKind k)
        {
            var it = new Item { Kind = ItemKind.Shape, Shape = k };
            switch (k)
            {
                case ShapeKind.Ellipse: case ShapeKind.Star: case ShapeKind.Triangle: it.W = it.H = 260; break;
                case ShapeKind.Line: case ShapeKind.Arrow: case ShapeKind.DoubleArrow:
                    it.W = 400; it.H = 60; it.StrokeWidth = 14; it.Stroke = System.Drawing.Color.FromArgb(194, 164, 77).ToArgb(); it.Fill = 0; break;
                default: it.W = 420; it.H = 240; break;
            }
            return it;
        }

        public static Item NewIcon(IconKind k)
        {
            return new Item { Kind = ItemKind.Icon, Icon = k, W = 160, H = 160, Fill = System.Drawing.Color.FromArgb(194, 164, 77).ToArgb() };
        }

        public static Item NewLogo(string path) { return new Item { Kind = ItemKind.Logo, LogoPath = path, W = 260, H = 260, X = 0.85f, Y = 0.12f }; }

        public static Item NewPhoto(Photo ph)
        {
            var it = new Item { Kind = ItemKind.Photo, Slot = new Slot { Photo = ph } };
            float r = ph.Height / (float)Math.Max(1, ph.Width);
            it.W = r <= 1 ? 460 : 460 / r;
            it.H = it.W * r;
            return it;
        }
    }

    /// <summary>A montage with one or more pages (an Instagram carousel). Every page has the same picture size.</summary>
    public sealed class Document
    {
        public List<Project> Pages = new List<Project>();

        public Document Clone() { return new Document { Pages = Pages.Select(p => p.Clone()).ToList() }; }

        public static Document Of(Project p) { var d = new Document(); d.Pages.Add(p); return d; }

        public IEnumerable<Photo> AllPhotos
        {
            get
            {
                foreach (var p in Pages)
                {
                    foreach (var s in p.Slots) if (s.Photo != null) yield return s.Photo;
                    foreach (var it in p.Items) if (it.Slot != null && it.Slot.Photo != null) yield return it.Slot.Photo;
                }
            }
        }
    }
}
