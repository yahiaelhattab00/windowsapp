using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace ElhattabMontage
{
    static class Program
    {
        public static bool Testing;
        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Length >= 2 && args[0] == "--selftest") return SelfTest(args[1], args.Length >= 3 ? args[2] : null);

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) =>
            {
                Log.Write("Unexpected error", e.Exception); Activity.Crash("ui", e.Exception);
                MessageBox.Show("Something went wrong: " + e.Exception.Message, "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log.Write("Fatal error", e.ExceptionObject as Exception); Activity.Crash("fatal", e.ExceptionObject as Exception); };

            // a downloaded update goes in when the app is opened on its own (not with photos from Explorer)
            if (args.Length == 0 && Updater.PendingVersion() != null && Updater.ApplyPending()) return 0;

            Activity.Start();
            Application.Run(new MainForm(args));
            return 0;
        }

        // ================= self-test (run by the build on GitHub) =================

        static int SelfTest(string outDir, string rawSample)
        {
            Testing = true;
            var report = new StringBuilder();
            Photo rawPhoto = null;
            try
            {
                Directory.CreateDirectory(outDir);
                string src = Path.Combine(outDir, "src");
                Directory.CreateDirectory(src);
                var files = MakeSamples(src);
                report.AppendLine("Samples: " + files.Count);

                // style save/load
                var st = new Style { Caption = "Line one\nسطر C:\\new\\path", Watermark = "Elhattab", CaptionPlace = TextPlace.Bottom, Gap = 7, LogoCorner = Corner.Center };
                string a = st.Save(), b = Style.Load(a).Save();
                if (a != b) throw new Exception("Style did not survive save and load:\n" + a + "\n---\n" + b);
                if (Style.Load(a).Caption != st.Caption) throw new Exception("Caption changed on load: " + Style.Load(a).Caption);
                report.AppendLine("Style save/load: OK");

                var photos = files.Select(Photo.Load).ToList();
                foreach (var ph in photos) report.AppendLine("  " + Path.GetFileName(ph.Path) + " " + ph.Width + "x" + ph.Height);

                // ---- 2.0 first, so a failure there shows quickly ----
                SelfTest2.Run(outDir, photos, files, report);
                if (Environment.GetEnvironmentVariable("MT_ONLY2") == "1")
                {
                    report.AppendLine("ALL OK (2.0 part only)");
                    File.WriteAllText(Path.Combine(outDir, "report.txt"), report.ToString(), Encoding.UTF8);
                    return 0;
                }

                // every layout for every count
                for (int n = 1; n <= 12; n++)
                {
                    var lays = Layouts.For(n);
                    foreach (var l in lays)
                    {
                        if (l.Count != n) throw new Exception("Layout " + l.Key + " has " + l.Count + " places, wanted " + n);
                        var cells = l.Place(new RectangleF(0, 0, 1000, 1000), 10);
                        foreach (var c in cells) if (c.Width < 20 || c.Height < 20) throw new Exception("Tiny cell in " + l.Key);
                        // no overlaps
                        for (int i = 0; i < cells.Length; i++)
                            for (int j = i + 1; j < cells.Length; j++)
                            {
                                var x = RectangleF.Intersect(cells[i], cells[j]);
                                if (x.Width > 0.5f && x.Height > 0.5f) throw new Exception("Overlap in " + l.Key);
                            }
                    }
                    report.AppendLine(n + " photos: " + lays.Count + " layouts: " + string.Join(", ", lays.Select(x => x.Name)));
                    ContactSheet(Path.Combine(outDir, "layouts_" + n.ToString("00") + ".png"), lays, photos.Take(n).ToList());
                }

                // a styled before/after like a clinic post, saved by the real save code
                var p = new Project();
                p.Style = new Style { Gap = 10, Margin = 10, Rounding = 18, Numbers = true, Caption = "Class II composite — Dr. Yahia Elhattab", CaptionPlace = TextPlace.Bottom, Watermark = "Elhattab Dental Clinic", LogoPath = files[5], LogoCorner = Corner.TopRight, LogoSize = 120 };
                for (int i = 0; i < 4; i++) p.Slots.Add(new Slot { Photo = photos[i] });
                p.Slots[0].Label = "Before"; p.Slots[1].Label = "قبل"; p.Slots[2].Label = "During"; p.Slots[3].Label = "After";
                p.LayoutKey = Layouts.For(4)[0].Key;
                Renderer.Save(p, Path.Combine(outDir, "styled_4.jpg"));
                using (var img = Image.FromFile(Path.Combine(outDir, "styled_4.jpg")))
                    if (img.Width != 2048 || img.Height != 2048) throw new Exception("Saved size is " + img.Width + "x" + img.Height);
                report.AppendLine("styled_4.jpg saved 2048x2048");

                // zoom, move, turn, mirror, whole photo, dark background, Arabic title on top, PNG, portrait size
                var q = new Project();
                q.Style = new Style { Width = 1638, Height = 2048, Gap = 6, Margin = 0, BackColor = Color.Black.ToArgb(), Caption = "حالة علاج عصب", CaptionPlace = TextPlace.Top, CaptionColor = Color.White.ToArgb(), Watermark = "د. يحيى الحطاب", WatermarkCorner = Corner.BottomLeft };
                for (int i = 0; i < 6; i++) q.Slots.Add(new Slot { Photo = photos[i] });
                q.Slots[0].Zoom = 2f; q.Slots[0].PanX = 1f; q.Slots[0].PanY = -1f;
                q.Slots[1].Turns = 1; q.Slots[2].Flip = true; q.Slots[3].Fit = true; q.Slots[4].Zoom = 0.6f; q.Slots[5] = new Slot();
                q.LayoutKey = Layouts.For(6).First(l => l.Name == "Big left").Key;
                Renderer.Save(q, Path.Combine(outDir, "styled_6.png"));
                report.AppendLine("styled_6.png saved");

                // twelve photos, A4 sideways, numbers
                var r = new Project();
                r.Style = new Style { Width = 3508, Height = 2480, Gap = 8, Margin = 20, Numbers = true, Rounding = 10, BackColor = Color.FromArgb(245, 236, 222).ToArgb() };
                for (int i = 0; i < 12; i++) r.Slots.Add(new Slot { Photo = photos[i] });
                r.LayoutKey = Layouts.For(12)[0].Key;
                Renderer.Save(r, Path.Combine(outDir, "styled_12.jpg"));
                report.AppendLine("styled_12.jpg saved");

                // ---- 1.1: photo edits ----
                var pe = new PhotoEdit { Turns = 1, Flip = true, Angle = -3.5f, CropX = 0.1f, CropY = 0.2f, CropW = 0.5f, CropH = 0.6f, Exposure = 20, Warmth = -15, Gray = false, Sharpness = 30 };
                var pe2 = new PhotoEdit();
                KV.Read(pe2, KV.Write(pe).Split('\n'));
                if (pe2.Key != pe.Key) throw new Exception("Photo edit did not survive save and load:\n" + pe.Key + "\n---\n" + pe2.Key);
                report.AppendLine("Photo edit save/load: OK");

                var basePh = photos[0];
                double baseMean = ImageOps.Measure(basePh.Preview).Mean(ImageOps.Measure(basePh.Preview).L);
                var bright = basePh.Edited(new PhotoEdit { Exposure = 50 });
                var brightH = ImageOps.Measure(bright);
                if (brightH.Mean(brightH.L) <= baseMean + 3) throw new Exception("Exposure did not brighten: " + baseMean + " -> " + brightH.Mean(brightH.L));
                var gray = basePh.Edited(new PhotoEdit { Gray = true });
                var gp = gray.GetPixel(gray.Width / 3, gray.Height / 3);
                if (Math.Abs(gp.R - gp.G) > 2 || Math.Abs(gp.G - gp.B) > 2) throw new Exception("Black and white left colour: " + gp);
                var cropped = basePh.Edited(new PhotoEdit { CropW = 0.5f, CropH = 0.5f, CropX = 0.25f, CropY = 0.25f });
                if (Math.Abs(cropped.Width - basePh.Preview.Width / 2) > 3 || Math.Abs(cropped.Height - basePh.Preview.Height / 2) > 3) throw new Exception("Crop size " + cropped.Width + "x" + cropped.Height);
                var tilted = basePh.Edited(new PhotoEdit { Angle = 12 });
                foreach (var pt in new[] { new Point(1, 1), new Point(tilted.Width - 2, 1), new Point(1, tilted.Height - 2), new Point(tilted.Width - 2, tilted.Height - 2) })
                {
                    var c = tilted.GetPixel(pt.X, pt.Y);
                    if (c.A < 250 || (c.R < 8 && c.G < 8 && c.B < 8)) throw new Exception("Straighten left an empty corner at " + pt + ": " + c);
                }
                var full = basePh.FullEdited(new PhotoEdit { Turns = 1, Saturation = 40, Vignette = 40, Highlights = -30, Shadows = 30 });
                if (full.Width != basePh.Height || full.Height != basePh.Width) throw new Exception("Turned full photo is " + full.Width + "x" + full.Height);
                full.Dispose();
                using (var sheet = new Bitmap(4 * 410, 330))
                using (var g = Graphics.FromImage(sheet))
                {
                    g.Clear(Color.FromArgb(40, 40, 44));
                    var shows = new[] { basePh.Preview, bright, gray, tilted };
                    for (int i = 0; i < shows.Length; i++)
                    {
                        float k = Math.Min(400f / shows[i].Width, 320f / shows[i].Height);
                        g.DrawImage(shows[i], 5 + i * 410, 5, shows[i].Width * k, shows[i].Height * k);
                    }
                    sheet.Save(Path.Combine(outDir, "edits.png"), ImageFormat.Png);
                }
                report.AppendLine("Edits (exposure, black and white, crop, straighten, turn): OK");

                // ---- 1.1: built-in logos and a watermark like an Instagram post ----
                foreach (var bl in Renderer.BuiltInLogos)
                    using (var lb = Renderer.BuiltIn(bl.Item1)) if (lb == null) throw new Exception("Missing built-in logo " + bl.Item1);
                var w = new Project();
                w.Style = new Style { Width = 1080, Height = 1350, SizeName = "Instagram · portrait post 4:5", Gap = 8, Margin = 0 };
                MainForm.UseMyWatermark(w.Style);
                w.Style.LogoPath = "builtin:logo-white";
                for (int i = 0; i < 2; i++) w.Slots.Add(new Slot { Photo = photos[i + 2] });
                w.Slots[0].Label = "Before"; w.Slots[1].Label = "After";
                w.Slots[1].Edit = new PhotoEdit { Exposure = 15, Warmth = 20 };
                w.LayoutKey = Layouts.For(2)[0].Key;
                Renderer.Save(w, Path.Combine(outDir, "watermark.jpg"));
                report.AppendLine("watermark.jpg saved");

                // ---- 1.1: several sizes ----
                foreach (var sz in MainForm.Sizes.Where(x => x.Item2 > 0 && (x.Item1.StartsWith("Instagram") || x.Item1.StartsWith("YouTube"))))
                {
                    string fn = Path.Combine(outDir, "size_" + sz.Item2 + "x" + sz.Item3 + ".jpg");
                    Renderer.Save(MainForm.SizedCopy(w, sz.Item2, sz.Item3), fn);
                    using (var img = Image.FromFile(fn))
                        if (img.Width != sz.Item2 || img.Height != sz.Item3) throw new Exception(sz.Item1 + " saved as " + img.Width + "x" + img.Height);
                }
                report.AppendLine("Several sizes: OK");

                // ---- 1.1: project save and open ----
                p.Slots[1].Edit = new PhotoEdit { Gray = true, Angle = 4 };
                p.Slots[2].Zoom = 1.6f; p.Slots[2].PanX = 0.5f;
                string projPath = Path.Combine(outDir, "test" + ProjectFile.Ext);
                using (var thumb = MainForm.MakeThumb(p)) ProjectFile.Save(p, projPath, thumb);
                var problems = new List<string>();
                var back = ProjectFile.Load(projPath, problems).Pages[0];
                if (problems.Count > 0) throw new Exception("Project problems: " + string.Join("; ", problems));
                if (back.Slots.Count != p.Slots.Count || back.LayoutKey != p.LayoutKey) throw new Exception("Project came back with " + back.Slots.Count + " places, layout " + back.LayoutKey);
                for (int i = 0; i < p.Slots.Count; i++)
                {
                    if (back.Slots[i].Edit.Key != p.Slots[i].Edit.Key) throw new Exception("Edit of photo " + (i + 1) + " changed");
                    if (back.Slots[i].Label != p.Slots[i].Label || Math.Abs(back.Slots[i].Zoom - p.Slots[i].Zoom) > 0.001f) throw new Exception("Photo " + (i + 1) + " place settings changed");
                }
                if (back.Style.Save() != p.Style.Save()) throw new Exception("Project style changed");
                using (var t1 = MainForm.MakeThumb(p)) using (var t2 = MainForm.MakeThumb(back))
                {
                    long diff = 0;
                    for (int y = 0; y < t1.Height; y += 3) for (int x = 0; x < t1.Width; x += 3)
                        { var c1 = t1.GetPixel(x, y); var c2 = t2.GetPixel(x, y); diff += Math.Abs(c1.R - c2.R) + Math.Abs(c1.G - c2.G) + Math.Abs(c1.B - c2.B); }
                    double avg = diff / (double)((t1.Width / 3 + 1) * (t1.Height / 3 + 1));
                    report.AppendLine("Project reopened, picture difference " + avg.ToString("0.00"));
                    if (avg > 6) throw new Exception("Reopened project looks different (" + avg + ")");
                }
                using (var th = ProjectFile.Thumb(projPath)) if (th == null) throw new Exception("Project has no thumbnail");
                if (ProjectFile.PhotoCount(projPath) != 4) throw new Exception("Project photo count " + ProjectFile.PhotoCount(projPath));
                report.AppendLine("Project " + new FileInfo(projPath).Length / 1024 + " KB: OK");

                // ---- 1.1: RAW ----
                report.AppendLine("LibRaw in app folder: " + File.Exists(RawDecoder.DcrawPath));
                if (!string.IsNullOrEmpty(rawSample) && File.Exists(rawSample))
                {
                    RawDecoder.UseCache = false;
                    var ways = new[] { "libraw", "windows", "embedded" };
                    int ok = 0;
                    foreach (var way in ways)
                    {
                        RawDecoder.UseLibRaw = way == "libraw"; RawDecoder.UseWindows = way == "windows"; RawDecoder.UseEmbedded = way == "embedded";
                        try
                        {
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            string how;
                            using (var rb = RawDecoder.Load(rawSample, out how))
                            {
                                report.AppendLine("RAW " + way + ": " + rb.Width + "x" + rb.Height + " (" + how + ") " + sw.ElapsedMilliseconds + " ms");
                                float k = 900f / Math.Max(rb.Width, rb.Height);
                                using (var small = new Bitmap(rb, (int)(rb.Width * k), (int)(rb.Height * k))) small.Save(Path.Combine(outDir, "raw_" + way + ".jpg"), ImageFormat.Jpeg);
                                ok++;
                            }
                        }
                        catch (Exception ex)
                        {
                            report.AppendLine("RAW " + way + ": failed: " + ex.Message);
                            if (way == "libraw" && File.Exists(RawDecoder.DcrawPath)) throw new Exception("LibRaw could not develop the sample RAW", ex);
                        }
                    }
                    RawDecoder.UseLibRaw = RawDecoder.UseWindows = RawDecoder.UseEmbedded = RawDecoder.UseCache = true;
                    if (ok == 0) throw new Exception("No way opened the sample RAW");
                    var rp = Photo.Load(rawSample);
                    report.AppendLine("RAW as photo: " + rp.Width + "x" + rp.Height + ", " + rp.How + "; " + string.Join(" | ", rp.Details));
                    rawPhoto = rp;
                }
                else report.AppendLine("No sample RAW given");

                // ---- 1.1: the editor window ----
                using (var ed = new EditorForm(rawPhoto ?? photos[1], new PhotoEdit { Exposure = 10, Contrast = 15, Warmth = 10, Vignette = 20 }, false, 92))
                {
                    ed.StartPosition = FormStartPosition.Manual;
                    ed.Location = new Point(0, 0);
                    ed.Size = new Size(1400, 900);
                    ed.Show();
                    for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
                    using (var bmp = new Bitmap(ed.Width, ed.Height))
                    {
                        ed.DrawToBitmap(bmp, new Rectangle(0, 0, ed.Width, ed.Height));
                        bmp.Save(Path.Combine(outDir, "editor.png"), ImageFormat.Png);
                    }
                    ed.Close();
                }
                report.AppendLine("editor.png saved");

                // the window itself
                using (var f = new MainForm(new string[0]))
                {
                    f.StartPosition = FormStartPosition.Manual;
                    f.Location = new Point(0, 0);
                    f.Size = new Size(1400, 900);
                    f.Show();
                    Application.DoEvents();
                    f.AddPhotos(files.Take(5).ToArray(), -1);
                    f.CurrentProject.Slots[0].Label = "Before";
                    f.CurrentProject.Slots[4].Label = "After";
                    f.SelectCell(0);
                    for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
                    using (var bmp = new Bitmap(f.Width, f.Height))
                    {
                        f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                        bmp.Save(Path.Combine(outDir, "window.png"), ImageFormat.Png);
                    }
                    report.AppendLine("window.png: " + f.CurrentProject.Slots.Count + " places, layout " + f.CurrentProject.Layout.Name);
                    if (f.CurrentProject.Slots.Count != 5) throw new Exception("Adding 5 photos to 4 places gave " + f.CurrentProject.Slots.Count);
                    if (!f.OpenProject(projPath, true) || f.CurrentProject.Slots.Count != 4) throw new Exception("The window could not open the saved project");
                    for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
                    using (var bmp = new Bitmap(f.Width, f.Height))
                    {
                        f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                        bmp.Save(Path.Combine(outDir, "window_project.png"), ImageFormat.Png);
                    }
                    report.AppendLine("window_project.png: opened " + f.Text);
                    f.Close();
                }

                report.AppendLine("ALL OK");
                File.WriteAllText(Path.Combine(outDir, "report.txt"), report.ToString(), Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                report.AppendLine("FAILED: " + ex);
                try { File.WriteAllText(Path.Combine(outDir, "report.txt"), report.ToString(), Encoding.UTF8); } catch { }
                Console.Error.WriteLine(ex);
                return 1;
            }
        }

        /// <summary>Twelve made-up photos of different shapes, one of them marked by the "camera" as held sideways.</summary>
        static List<string> MakeSamples(string dir)
        {
            var list = new List<string>();
            var colors = new[] { Color.IndianRed, Color.SteelBlue, Color.SeaGreen, Color.Goldenrod, Color.MediumPurple, Color.Teal, Color.Coral, Color.SlateGray, Color.OliveDrab, Color.Crimson, Color.DodgerBlue, Color.Sienna };
            var sizes = new[] { new Size(1600, 1200), new Size(1200, 1600), new Size(1500, 1500), new Size(2000, 1000) };
            for (int i = 0; i < 12; i++)
            {
                var sz = sizes[i % sizes.Length];
                using (var bmp = new Bitmap(sz.Width, sz.Height))
                using (var g = Graphics.FromImage(bmp))
                {
                    using (var lg = new LinearGradientBrush(new Rectangle(0, 0, sz.Width, sz.Height), colors[i], Color.White, 45f)) g.FillRectangle(lg, 0, 0, sz.Width, sz.Height);
                    using (var pen = new Pen(Color.FromArgb(120, 0, 0, 0), 6)) { g.DrawLine(pen, 0, sz.Height / 2, sz.Width, sz.Height / 2); g.DrawLine(pen, sz.Width / 2, 0, sz.Width / 2, sz.Height); }
                    g.FillEllipse(Brushes.White, sz.Width / 2 - 200, sz.Height / 2 - 200, 400, 400);
                    using (var f = new Font("Segoe UI", 220, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString((i + 1).ToString(), f, Brushes.Black, new RectangleF(0, 0, sz.Width, sz.Height), sf);
                    g.DrawString("TOP " + sz.Width + "x" + sz.Height, new Font("Segoe UI", 60, GraphicsUnit.Pixel), Brushes.Black, 30, 20);
                    string path = Path.Combine(dir, "photo" + (i + 1).ToString("00") + ".jpg");
                    bmp.Save(path, ImageFormat.Jpeg);
                    list.Add(path);
                }
            }
            return list;
        }

        static void ContactSheet(string path, List<Layout> lays, List<Photo> photos)
        {
            const int tile = 300, pad = 16, label = 22;
            int cols = Math.Min(4, lays.Count), rows = (lays.Count + cols - 1) / cols;
            using (var sheet = new Bitmap(cols * (tile + pad) + pad, rows * (tile + pad + label) + pad))
            using (var g = Graphics.FromImage(sheet))
            {
                g.Clear(Color.FromArgb(58, 60, 66));
                for (int k = 0; k < lays.Count; k++)
                {
                    var p = new Project { Style = new Style { Width = 600, Height = 600, Gap = 12, Margin = 12, Numbers = true } };
                    foreach (var ph in photos) p.Slots.Add(new Slot { Photo = ph });
                    p.LayoutKey = lays[k].Key;
                    int x = pad + (k % cols) * (tile + pad), y = pad + (k / cols) * (tile + pad + label);
                    var state = g.Save();
                    g.TranslateTransform(x, y + label);
                    Renderer.Draw(g, p, new Renderer.Options { Scale = tile / 600f });
                    g.Restore(state);
                    using (var f = new Font("Segoe UI", 12, GraphicsUnit.Pixel))
                        g.DrawString((k + 1) + ". " + lays[k].Name, f, Brushes.White, x, y + 3);
                }
                sheet.Save(path, ImageFormat.Png);
            }
        }
    }
}
