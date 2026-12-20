using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace ElhattabMontage
{
    /// <summary>Ready-made page designs in the clinic's green and gold, and the user's own saved designs.
    /// A template is built for the current picture size, so it fits a square post, a portrait post or a story.</summary>
    public static class Templates
    {
        public static readonly Color Green = Color.FromArgb(52, 80, 63);
        public static readonly Color DarkGreen = Color.FromArgb(28, 46, 36);
        public static readonly Color Gold = Color.FromArgb(194, 164, 77);
        public static readonly Color Cream = Color.FromArgb(245, 236, 222);

        public sealed class Template
        {
            public string Name;
            public Func<Style, Project> Make;     // builds the page at the given size
            public string File;                   // own templates: where it is saved
        }

        public static List<Template> BuiltIn()
        {
            return new List<Template>
            {
                new Template { Name = "Before / After", Make = BeforeAfter },
                new Template { Name = "Case of the week", Make = CaseOfTheWeek },
                new Template { Name = "Treatment steps 1-2-3", Make = Steps },
                new Template { Name = "Clinic announcement", Make = Announcement },
                new Template { Name = "Before / After, one above the other", Make = BeforeAfterStacked },
            };
        }

        // ---------- helpers ----------

        static Project Page(Style size, Color back)
        {
            var st = new Style
            {
                Width = size.Width, Height = size.Height, SizeName = size.SizeName, JpegQuality = size.JpegQuality,
                BackColor = back.ToArgb(), Gap = 20, Margin = 40, Rounding = 26, FitNewPhotos = false
            };
            return new Project { Style = st };
        }

        static void Grid(Project p, int n, string layoutName = null)
        {
            p.Slots.Clear();
            for (int i = 0; i < n; i++) p.Slots.Add(new Slot());
            var all = Layouts.For(Math.Max(1, n));
            var l = layoutName != null ? all.FirstOrDefault(x => x.Name == layoutName) : null;
            p.LayoutKey = (l ?? all[0]).Key;
        }

        /// <summary>A text item placed by its centre in picture pixels, width in ‰.</summary>
        static Item Text(Project p, string text, float size, Color color, float cx, float cy, float w, bool bold = true)
        {
            var it = Item.NewText(text, size, bold);
            it.Color = color.ToArgb();
            it.W = w;
            it.X = cx / p.Style.Width; it.Y = cy / p.Style.Height;
            p.Items.Add(it);
            return it;
        }

        static Item Tag(Project p, string text, Color box, float cx, float cy, float size = 34)
        {
            var it = Text(p, text, size, Color.White, cx, cy, size * text.Length * 0.78f + size * 1.6f);
            it.BoxColor = Color.FromArgb(235, box).ToArgb();
            it.BoxRound = size * 0.9f;
            return it;
        }

        static void At(Project p, Item it, float cx, float cy) { it.X = cx / p.Style.Width; it.Y = cy / p.Style.Height; p.Items.Add(it); }

        /// <summary>The saved watermark's name and handle (or the starter ones).</summary>
        public static void NameAndHandle(out string name, out string handle)
        {
            var st = new Style();
            MainForm.UseMyWatermark(st);
            var lines = (st.Watermark ?? "").Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            name = lines.Count > 0 ? lines[0] : "Dr. Yahia Elhattab";
            handle = lines.Count > 1 ? lines[1] : "@yahiaelhattab";
        }

        /// <summary>Name and handle on one line at the bottom, with the clinic mark.</summary>
        static void Footer(Project p, Color text, string logo, float cy)
        {
            string name, handle;
            NameAndHandle(out name, out handle);
            float u = p.Style.Unit, w = p.Style.Width;
            var t = Text(p, name + "  ·  " + handle, 30, text, w / 2, cy, 900, false);
            t.Name = "Name and handle";
            if (logo != null)
            {
                var lg = Item.NewLogo(logo);
                lg.W = 70; lg.H = 70 * ItemRenderer.LogoAspect(logo);
                At(p, lg, w - (p.Style.Margin + 55) * u, cy);
            }
        }

        // ---------- the designs ----------

        static Project BeforeAfter(Style size)
        {
            var p = Page(size, Cream);
            var st = p.Style;
            bool tall = st.Height > st.Width * 1.15f;
            st.PadTop = tall ? 250 : 190; st.PadBottom = tall ? 150 : 110;
            Grid(p, 2, tall ? "2 × 1" : null);
            if (tall) { var l = Layouts.For(2).FirstOrDefault(x => x.Root is LSplit && !((LSplit)x.Root).Across); if (l != null) p.LayoutKey = l.Key; }
            else { var l = Layouts.For(2).FirstOrDefault(x => x.Root is LSplit && ((LSplit)x.Root).Across); if (l != null) p.LayoutKey = l.Key; }
            float u = st.Unit, w = st.Width;
            float headY = (st.Margin + st.PadTop / 2f) * u;
            var title = Text(p, "Before & After", 92, Green, w / 2, headY - 14 * u, 900);
            title.Font = "Georgia";
            var sub = Text(p, "Composite restoration", 36, Gold, w / 2, headY + 62 * u, 800, false);
            var cells = Renderer.Cells(p);
            string[] tags = { "BEFORE", "AFTER" };
            for (int i = 0; i < cells.Length && i < 2; i++)
                Tag(p, tags[i], i == 0 ? Green : Gold, cells[i].Left + cells[i].Width / 2, cells[i].Bottom - 44 * u);
            Footer(p, Green, "builtin:logo-colour", st.Height - (st.Margin + st.PadBottom / 2f) * u);
            return p;
        }

        static Project BeforeAfterStacked(Style size)
        {
            var p = Page(size, Color.White);
            var st = p.Style;
            st.PadTop = 170; st.PadBottom = 110; st.Gap = 14; st.Rounding = 18;
            Grid(p, 2);
            var l = Layouts.For(2).FirstOrDefault(x => x.Root is LSplit && !((LSplit)x.Root).Across);
            if (l != null) p.LayoutKey = l.Key;
            float u = st.Unit, w = st.Width;
            var title = Text(p, "Smile makeover", 80, DarkGreen, w / 2, (st.Margin + st.PadTop / 2f) * u, 900);
            var cells = Renderer.Cells(p);
            string[] tags = { "BEFORE", "AFTER" };
            for (int i = 0; i < cells.Length && i < 2; i++)
                Tag(p, tags[i], i == 0 ? DarkGreen : Gold, cells[i].Left + 110 * u, cells[i].Top + 50 * u, 30);
            Footer(p, DarkGreen, "builtin:logo-colour", st.Height - (st.Margin + st.PadBottom / 2f) * u);
            return p;
        }

        static Project CaseOfTheWeek(Style size)
        {
            var p = Page(size, Green);
            var st = p.Style;
            st.PadTop = 240; st.PadBottom = 150; st.Margin = 55; st.Rounding = 36;
            Grid(p, 1);
            float u = st.Unit, w = st.Width;
            float top = st.Margin * u;
            var small = Text(p, "CASE OF THE WEEK", 34, Gold, w / 2, top + 50 * u, 800);
            var big = Text(p, "Root canal in one visit", 76, Color.White, w / 2, top + 140 * u, 900);
            var sp = Item.NewIcon(IconKind.Sparkle); sp.W = sp.H = 60; sp.Fill = Gold.ToArgb();
            At(p, sp, w / 2 - 260 * u, top + 50 * u);
            var sp2 = sp.Clone(); At(p, sp2, w / 2 + 260 * u, top + 50 * u);
            Footer(p, Color.White, "builtin:mark-white", st.Height - (st.Margin + st.PadBottom / 2f) * u);
            return p;
        }

        static Project Steps(Style size)
        {
            var p = Page(size, Cream);
            var st = p.Style;
            bool tall = st.Height > st.Width * 1.15f;
            st.PadTop = 200; st.PadBottom = tall ? 140 : 230; st.Gap = 22;
            Grid(p, 3);
            var across = Layouts.For(3).FirstOrDefault(x => x.Root is LSplit && ((LSplit)x.Root).Across && ((LSplit)x.Root).Kids.All(k => k is LLeaf));
            var down = Layouts.For(3).FirstOrDefault(x => x.Root is LSplit && !((LSplit)x.Root).Across && ((LSplit)x.Root).Kids.All(k => k is LLeaf));
            var pick = tall ? down : across;
            if (pick != null) p.LayoutKey = pick.Key;
            float u = st.Unit, w = st.Width;
            Text(p, "Treatment in 3 steps", 80, Green, w / 2, (st.Margin + st.PadTop / 2f) * u, 900);
            var cells = Renderer.Cells(p);
            string[] words = { "Before", "Treatment", "Result" };
            for (int i = 0; i < cells.Length; i++)
            {
                var c = cells[i];
                float cx = tall ? c.Left + 70 * u : c.Left + c.Width / 2;
                float cy = tall ? c.Top + 70 * u : c.Bottom + 70 * u;
                var dot = Item.NewShape(ShapeKind.Ellipse); dot.W = dot.H = 84; dot.Fill = Gold.ToArgb(); dot.StrokeWidth = 6; dot.Stroke = Color.White.ToArgb();
                At(p, dot, cx, cy);
                var n = Text(p, (i + 1).ToString(), 46, Color.White, cx, cy, 84);
                if (tall) Tag(p, words[i], Green, c.Right - 120 * u, c.Bottom - 44 * u, 30);
                else Text(p, words[i], 36, Green, c.Left + c.Width / 2, c.Bottom + 140 * u, 320);
            }
            Footer(p, Green, "builtin:logo-colour", st.Height - (st.Margin + 45) * u);
            return p;
        }

        static Project Announcement(Style size)
        {
            var p = Page(size, Green);
            var st = p.Style;
            st.BackKind = 1; st.BackColor2 = DarkGreen.ToArgb(); st.BackAngle = 90;
            p.Slots.Clear();
            p.LayoutKey = Layouts.For(1)[0].Key;
            float u = st.Unit, w = st.Width, h = st.Height;
            var logo = Item.NewLogo("builtin:logo-white"); logo.W = 320; logo.H = 320 * ItemRenderer.LogoAspect(logo.LogoPath);
            At(p, logo, w / 2, h * 0.2f);
            var cal = Item.NewIcon(IconKind.Calendar); cal.W = cal.H = 120; cal.Fill = Gold.ToArgb();
            At(p, cal, w / 2, h * 0.4f);
            Text(p, "We are open on Friday", 86, Color.White, w / 2, h * 0.53f, 880);
            Text(p, "From 4 pm to 10 pm. Book your visit now.", 38, Color.FromArgb(230, 230, 220), w / 2, h * 0.65f, 760, false);
            var line = Item.NewShape(ShapeKind.Line); line.W = 260; line.StrokeWidth = 6; line.Stroke = Gold.ToArgb();
            At(p, line, w / 2, h * 0.72f);
            var ph = Item.NewIcon(IconKind.Phone); ph.W = ph.H = 56; ph.Fill = Gold.ToArgb();
            At(p, ph, w / 2 - 220 * u, h * 0.8f);
            var num = Text(p, "01X XXXX XXXX", 46, Color.White, w / 2 + 30 * u, h * 0.8f, 440);
            num.Name = "Phone number";
            Footer(p, Color.FromArgb(220, 220, 210), null, h - (st.Margin + 40) * u);
            return p;
        }

        // ---------- using a template ----------

        /// <summary>A copy of the template at the size of <paramref name="current"/>, with the current page's photos put in.</summary>
        public static Project Apply(Template t, Project current)
        {
            var p = t.Make(current.Style);
            var st = p.Style;
            st.Width = current.Style.Width; st.Height = current.Style.Height; st.SizeName = current.Style.SizeName; st.JpegQuality = current.Style.JpegQuality;
            var photos = current.Slots.Where(s => s.Photo != null).ToList();
            for (int i = 0; i < p.Slots.Count && i < photos.Count; i++)
            {
                var keep = photos[i].Clone();
                keep.PanX = keep.PanY = 0;
                keep.Label = "";
                p.Slots[i] = keep;
            }
            return p;
        }

        // ---------- the user's own ----------

        public static string Dir { get { var d = Path.Combine(AppData.Dir, "templates"); Directory.CreateDirectory(d); return d; } }

        public static List<Template> Own()
        {
            var list = new List<Template>();
            try
            {
                foreach (var f in new DirectoryInfo(Dir).GetFiles("*" + ProjectFile.Ext).OrderBy(x => x.Name))
                {
                    string file = f.FullName;
                    list.Add(new Template { Name = Path.GetFileNameWithoutExtension(file), File = file, Make = size => LoadOwn(file, size) });
                }
            }
            catch (Exception ex) { Log.Write("Could not list templates", ex); }
            return list;
        }

        static Project LoadOwn(string file, Style size)
        {
            var d = ProjectFile.Load(file, new List<string>());
            var p = d.Pages[0];
            return p;
        }

        /// <summary>Saves the page as a template: its design and items, without the grid photos.</summary>
        public static string SaveOwn(Project page, string name)
        {
            var p = page.Clone();
            foreach (var s in p.Slots) { s.Photo = null; s.Edit = new PhotoEdit(); s.Label = ""; s.ResetCrop(); }
            string safe = new string((name ?? "").Where(ch => !Path.GetInvalidFileNameChars().Contains(ch)).ToArray()).Trim();
            if (safe.Length == 0) safe = "My template";
            string path = Path.Combine(Dir, safe + ProjectFile.Ext);
            using (var th = Thumb(p, 240)) ProjectFile.Save(Document.Of(p), path, th);
            return path;
        }

        /// <summary>A small picture of a page, with empty places shown.</summary>
        public static Bitmap Thumb(Project p, int size)
        {
            float k = size / (float)Math.Max(p.Style.Width, p.Style.Height);
            int w = Math.Max(1, (int)(p.Style.Width * k)), h = Math.Max(1, (int)(p.Style.Height * k));
            var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                Renderer.Draw(g, p, new Renderer.Options { Scale = k, Placeholders = true });
            }
            return bmp;
        }
    }
}
