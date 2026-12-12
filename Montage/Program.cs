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
        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Length >= 2 && args[0] == "--selftest") return SelfTest(args[1]);

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) =>
            {
                Log.Write("Unexpected error", e.Exception);
                MessageBox.Show("Something went wrong: " + e.Exception.Message, "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Fatal error", e.ExceptionObject as Exception);

            // a downloaded update goes in when the app is opened on its own (not with photos from Explorer)
            if (args.Length == 0 && Updater.PendingVersion() != null && Updater.ApplyPending()) return 0;

            Application.Run(new MainForm(args));
            return 0;
        }

        // ================= self-test (run by the build on GitHub) =================

        static int SelfTest(string outDir)
        {
            var report = new StringBuilder();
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
