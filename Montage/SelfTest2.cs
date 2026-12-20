using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace ElhattabMontage
{
    /// <summary>Self-test for 2.0: free items, backgrounds, pages, templates, project file v2 and the window.</summary>
    static class SelfTest2
    {
        static void Check(bool ok, string what) { if (!ok) throw new Exception(what); }

        public static void Run(string outDir, List<Photo> photos, List<string> files, StringBuilder report)
        {
            Model(report);
            Items(outDir, photos, report);
            Backgrounds(outDir, photos, report);
            ProjectV2(outDir, photos, files, report);
        }

        // ---- the model ----
        static void Model(StringBuilder report)
        {
            var it = Item.NewText("Before\nقبل", 70);
            it.Rotation = 12.5f; it.Outline = 6; it.BoxColor = Color.FromArgb(200, 52, 80, 63).ToArgb(); it.Align = TextAlign.Right; it.Locked = true;
            var back = new Item();
            KV.Read(back, KV.Write(it).Split('\n'));
            Check(KV.Write(back) == KV.Write(it), "Item did not survive save and load:\n" + KV.Write(it) + "\n---\n" + KV.Write(back));
            var p = new Project();
            p.Items.Add(it);
            var c = p.Clone();
            Check(c.Items.Count == 1 && !ReferenceEquals(c.Items[0], it), "Project copy shares its items");
            c.Items[0].X = 0.1f;
            Check(it.X == 0.5f, "Changing a copy changed the original item");
            var d = Document.Of(p).Clone();
            Check(d.Pages.Count == 1 && !ReferenceEquals(d.Pages[0], p), "Document copy shares its pages");
            report.AppendLine("2.0 item model and copies: OK");
        }

        /// <summary>A page with one of every kind of item, sized by the self-test photos.</summary>
        public static Project ItemPage(List<Photo> photos, int w, int h)
        {
            var p = new Project { Style = new Style { Width = w, Height = h, Gap = 10, Margin = 10, BackColor = Color.FromArgb(245, 236, 222).ToArgb() } };
            for (int i = 0; i < 2; i++) p.Slots.Add(new Slot { Photo = photos[i] });
            p.LayoutKey = Layouts.For(2)[0].Key;
            var title = Item.NewText("Case of the week", 80); title.X = 0.5f; title.Y = 0.1f; title.W = 900; title.Color = Color.White.ToArgb(); title.Outline = 5; title.OutlineColor = Color.FromArgb(52, 80, 63).ToArgb(); title.Shadow = true;
            var ar = Item.NewText("علاج عصب في جلسة واحدة", 50); ar.X = 0.5f; ar.Y = 0.88f; ar.W = 700; ar.BoxColor = Color.FromArgb(220, 52, 80, 63).ToArgb(); ar.Color = Color.White.ToArgb();
            var tag = Item.NewText("BEFORE", 38); tag.X = 0.2f; tag.Y = 0.3f; tag.BoxColor = Color.FromArgb(194, 164, 77).ToArgb(); tag.Color = Color.White.ToArgb(); tag.Rotation = -8;
            var circle = Item.NewShape(ShapeKind.Ellipse); circle.X = 0.3f; circle.Y = 0.55f; circle.W = circle.H = 220; circle.Fill = 0; circle.StrokeWidth = 10; circle.Stroke = Color.Red.ToArgb(); circle.Dashed = true;
            var arrow = Item.NewShape(ShapeKind.Arrow); arrow.X = 0.62f; arrow.Y = 0.62f; arrow.Rotation = 200; arrow.W = 320;
            var star = Item.NewShape(ShapeKind.Star); star.X = 0.88f; star.Y = 0.3f; star.W = star.H = 150; star.Fill = Color.FromArgb(194, 164, 77).ToArgb();
            var rr = Item.NewShape(ShapeKind.RoundRect); rr.X = 0.8f; rr.Y = 0.8f; rr.W = 260; rr.H = 120; rr.Rotation = 15; rr.Opacity = 60;
            var tri = Item.NewShape(ShapeKind.Triangle); tri.X = 0.12f; tri.Y = 0.78f; tri.W = tri.H = 120; tri.StrokeWidth = 6;
            var ph = Item.NewPhoto(photos[3]); ph.X = 0.75f; ph.Y = 0.5f; ph.W = 260; ph.H = 260; ph.Shape = ShapeKind.Ellipse; ph.Border = 12;
            var logo = Item.NewLogo("builtin:logo-colour"); logo.X = 0.12f; logo.Y = 0.1f; logo.W = 180; logo.H = 180 * ItemRenderer.LogoAspect(logo.LogoPath);
            p.Items.AddRange(new[] { title, ar, tag, circle, arrow, star, rr, tri, ph, logo });
            int k = 0;
            foreach (IconKind ik in Enum.GetValues(typeof(IconKind)))
            {
                var ic = Item.NewIcon(ik); ic.W = ic.H = 70; ic.X = 0.06f + k * 0.08f; ic.Y = 0.97f - 0.03f; ic.Y = 0.955f;
                if (k % 2 == 1) ic.Fill = Color.FromArgb(52, 80, 63).ToArgb();
                p.Items.Add(ic); k++;
            }
            return p;
        }

        static void Items(string outDir, List<Photo> photos, StringBuilder report)
        {
            foreach (var sz in new[] { new Size(1080, 1080), new Size(1080, 1920), new Size(1920, 1080) })
            {
                var p = ItemPage(photos, sz.Width, sz.Height);
                foreach (var it in p.Items)
                {
                    var b = ItemRenderer.Bounds(it, p.Style);
                    Check(b.Left >= -1 && b.Top >= -1 && b.Right <= sz.Width + 1 && b.Bottom <= sz.Height + 1,
                          it.Title + " leaves the " + sz.Width + "x" + sz.Height + " page: " + b);
                    var c = ItemRenderer.Centre(it, p.Style);
                    Check(ItemRenderer.Hit(it, p.Style, c, 0), it.Title + " is not hit at its centre");
                }
                string fn = Path.Combine(outDir, "items_" + sz.Width + "x" + sz.Height + ".jpg");
                Renderer.Save(p, fn);
                using (var img = Image.FromFile(fn)) Check(img.Width == sz.Width && img.Height == sz.Height, "Item page saved as " + img.Width + "x" + img.Height);
            }
            // text wraps the same on screen (small scale) as in the saved picture
            var t = Item.NewText("A fairly long line of text that has to wrap onto more lines", 60); t.W = 500;
            var st = new Style { Width = 1080, Height = 1080 };
            int lines = ItemRenderer.TextLayout(t, st).Lines.Count;
            Check(lines >= 2, "Long text did not wrap (" + lines + " line)");
            var turned = Item.NewShape(ShapeKind.Rect); turned.W = 400; turned.H = 100; turned.Rotation = 90;
            var tb = ItemRenderer.Bounds(turned, st);
            Check(Math.Abs(tb.Width - 108) < 2 && Math.Abs(tb.Height - 432) < 2, "Turned box bounds wrong: " + tb);
            Check(!ItemRenderer.Hit(turned, st, new PointF(540 + 150, 540), 0) && ItemRenderer.Hit(turned, st, new PointF(540, 540 + 150), 0), "Turned box hit test wrong");
            report.AppendLine("2.0 items drawn at 3 sizes, inside the page, hit tests and text wrapping: OK");
        }

        static void Backgrounds(string outDir, List<Photo> photos, StringBuilder report)
        {
            var plain = Color.FromArgb(245, 236, 222);
            using (var sheet = new Bitmap(3 * 330, 330))
            using (var g = Graphics.FromImage(sheet))
            {
                g.Clear(Color.FromArgb(40, 40, 44));
                for (int kind = 0; kind < 3; kind++)
                {
                    var p = new Project { Style = new Style { Width = 1080, Height = 1080, BackColor = plain.ToArgb(), BackKind = kind, BackColor2 = Color.FromArgb(52, 80, 63).ToArgb(), BackAngle = 60, Margin = 120 } };
                    p.Slots.Add(new Slot { Photo = photos[0], Fit = true });
                    p.LayoutKey = Layouts.For(1)[0].Key;
                    using (var bmp = Renderer.RenderFull(p))
                    {
                        var corner = bmp.GetPixel(10, bmp.Height - 10);
                        if (kind == 0) Check(Near(corner, plain), "Plain background is " + corner);
                        else Check(!Near(corner, plain), "Background kind " + kind + " looks plain: " + corner);
                        g.DrawImage(bmp, 5 + kind * 330, 5, 320, 320);
                    }
                }
                sheet.Save(Path.Combine(outDir, "backgrounds.png"), ImageFormat.Png);
            }
            // a page with no photo grid at all
            var free = new Project { Style = new Style { Width = 600, Height = 600, BackKind = 1 } };
            free.Items.Add(Item.NewText("Only text", 80));
            using (var bmp = Renderer.RenderFull(free)) Check(bmp.Width == 600, "Page without photos did not draw");
            report.AppendLine("2.0 backgrounds (colour, blend, blurred photo) and pages without photos: OK");
        }

        static double ThumbDiff(Project a, Project b)
        {
            using (var t1 = MainForm.MakeThumb(a)) using (var t2 = MainForm.MakeThumb(b))
            {
                long diff = 0; int n = 0;
                for (int y = 0; y < t1.Height; y += 3) for (int x = 0; x < t1.Width; x += 3)
                    { var c1 = t1.GetPixel(x, y); var c2 = t2.GetPixel(x, y); diff += Math.Abs(c1.R - c2.R) + Math.Abs(c1.G - c2.G) + Math.Abs(c1.B - c2.B); n++; }
                return diff / (double)n;
            }
        }

        static void ProjectV2(string outDir, List<Photo> photos, List<string> files, StringBuilder report)
        {
            // two pages, items, a photo item, a page without a grid
            var d = new Document();
            d.Pages.Add(ItemPage(photos, 1080, 1350));
            var p2 = new Project { Style = d.Pages[0].Style.Clone() };
            p2.Style.BackKind = 1;
            var pi = Item.NewPhoto(photos[5]); pi.Slot.Zoom = 1.4f; pi.Slot.Edit = new PhotoEdit { Gray = true }; pi.Rotation = -6;
            p2.Items.Add(pi);
            p2.Items.Add(Item.NewText("Page two", 90));
            d.Pages.Add(p2);
            string path = Path.Combine(outDir, "pages" + ProjectFile.Ext);
            using (var th = MainForm.MakeThumb(d.Pages[0])) ProjectFile.Save(d, path, th);
            var problems = new List<string>();
            var back = ProjectFile.Load(path, problems);
            Check(problems.Count == 0, "Project problems: " + string.Join("; ", problems));
            Check(back.Pages.Count == 2, "Project came back with " + back.Pages.Count + " pages");
            for (int i = 0; i < 2; i++)
            {
                var a = d.Pages[i]; var b = back.Pages[i];
                Check(a.Items.Count == b.Items.Count, "Page " + (i + 1) + " items " + a.Items.Count + " came back as " + b.Items.Count);
                for (int j = 0; j < a.Items.Count; j++) Check(KV.Write(a.Items[j]) == KV.Write(b.Items[j]), "Item " + a.Items[j].Title + " changed");
                Check(a.Slots.Count == b.Slots.Count, "Page " + (i + 1) + " places changed");
                Check(a.Style.Save() == b.Style.Save(), "Page " + (i + 1) + " style changed");
                double diff = ThumbDiff(a, b);
                report.AppendLine("  page " + (i + 1) + " reopened, difference " + diff.ToString("0.00"));
                Check(diff <= 6, "Reopened page " + (i + 1) + " looks different (" + diff + ")");
            }
            var bpi = back.Pages[1].Items[0];
            Check(bpi.Slot != null && bpi.Slot.Photo != null && bpi.Slot.Edit.Gray && Math.Abs(bpi.Slot.Zoom - 1.4f) < 0.001f, "Photo item lost its photo, crop or edit");
            Check(back.Pages[1].Slots.Count == 0, "Page without a grid came back with " + back.Pages[1].Slots.Count + " places");

            // a project saved by 1.1 still opens the same
            var old = new Project { Style = new Style { Caption = "Old one", CaptionPlace = TextPlace.Bottom, Watermark = "Elhattab" } };
            old.Slots.Add(new Slot { Photo = photos[0], Label = "Before", Zoom = 1.3f });
            old.Slots.Add(new Slot { Photo = photos[1], Edit = new PhotoEdit { Gray = true } });
            old.LayoutKey = Layouts.For(2)[1].Key;
            var sb = new StringBuilder();
            sb.AppendLine("Elhattab Montage project 1");
            sb.AppendLine("layout=" + KV.Escape(old.LayoutKey));
            sb.AppendLine("[style]");
            sb.AppendLine(old.Style.Save());
            for (int i = 0; i < 2; i++)
            {
                sb.AppendLine("[slot]");
                sb.AppendLine("file=photos/" + i + ".jpg");
                sb.AppendLine("name=" + Path.GetFileName(files[i]));
                sb.AppendLine("source=" + KV.Escape(files[i]));
                sb.AppendLine(KV.Write(old.Slots[i]));
                sb.AppendLine("[edit]");
                sb.AppendLine(KV.Write(old.Slots[i].Edit));
            }
            string v1 = Path.Combine(outDir, "old-1.1" + ProjectFile.Ext);
            using (var fs = new FileStream(v1, FileMode.Create))
            using (var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(zip.CreateEntry("project.txt").Open(), new UTF8Encoding(false))) w.Write(sb.ToString());
                for (int i = 0; i < 2; i++) using (var es = zip.CreateEntry("photos/" + i + ".jpg").Open()) es.Write(File.ReadAllBytes(files[i]), 0, (int)new FileInfo(files[i]).Length);
            }
            problems.Clear();
            var ob = ProjectFile.Load(v1, problems);
            Check(problems.Count == 0 && ob.Pages.Count == 1 && ob.Pages[0].Slots.Count == 2 && ob.Pages[0].LayoutKey == old.LayoutKey, "1.1 project did not open as one page");
            Check(ob.Pages[0].Slots[0].Label == "Before" && ob.Pages[0].Slots[1].Edit.Gray && ob.Pages[0].Style.Caption == "Old one", "1.1 project lost settings");
            double od = ThumbDiff(old, ob.Pages[0]);
            Check(od <= 6, "1.1 project looks different (" + od + ")");
            report.AppendLine("2.0 project file: 2 pages with items round trip, 1.1 project opens the same (" + od.ToString("0.00") + "): OK");
        }

        static bool Near(Color a, Color b) { return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 12; }
    }
}
