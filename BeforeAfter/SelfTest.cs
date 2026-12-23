using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ElhattabBeforeAfter
{
    /// <summary>Run by the build on GitHub, with made-up photos: cropping, projects, undo, the still picture, the film (no jump when it repeats, name always there), updating and going back, and the window.</summary>
    static class SelfTest
    {
        static StringBuilder _r = new StringBuilder(); static string _out;
        static void Ok(string s) { _r.AppendLine("OK   " + s); }
        static void Must(bool b, string s) { if (!b) throw new Exception(s); }

        public static int Run(string dir)
        {
            _out = Path.GetFullPath(dir); Directory.CreateDirectory(_out); int code = 1;
            try
            {
                PhotoStore.Folder = Path.Combine(_out, "store"); var app = Program.MakeApp();
                string a = Sample("a.jpg", 3000, 2000, "#D9A7A0", "#6B4A3A", 1), b = Sample("b.jpg", 1600, 1600, "#E8A0AC", "#F5EFE6", 1), c = Sample("c.jpg", 2400, 1600, "#C98C96", "#4A3B34", 6), e = Sample("e.png", 1200, 2000, "#EBA9B4", "#FFFFFF", 1);
                var d = new Doc(); d.Cases.Add(new Case { Title = "حشو تجميلي", Before = new Photo { Id = PhotoStore.Import(a) }, After = new Photo { Id = PhotoStore.Import(b) } }); d.Cases.Add(new Case { Title = "أوفرلاي إيماكس", Before = new Photo { Id = PhotoStore.Import(c) }, After = new Photo { Id = PhotoStore.Import(e) } });

                Must(PhotoStore.SizeOf(d.Cases[1].Before.Id) == new Size(1600, 2400), "A photo taken sideways did not open upright"); Ok("camera turn is respected");
                Crop(d.Cases[0].Before); Crop(d.Cases[1].Before);
                Projects(d, a);
                Times();
                Stills(d);
                Films(d);
                Updates();
                Window(d, new[] { a, b, c, e });
                _r.AppendLine("ALL OK"); code = 0;
            }
            catch (Exception ex) { _r.AppendLine("FAILED: " + ex); }
            File.WriteAllText(Path.Combine(_out, "report.txt"), _r.ToString(), Encoding.UTF8);
            return code;
        }

        // a made-up mouth photo with a coloured mark in every corner, to see what a crop loses
        static string Sample(string name, int w, int h, string gum, string tooth, int turn)
        {
            var v = new DrawingVisual(); Func<string, Brush> br = x => new SolidColorBrush((Color)ColorConverter.ConvertFromString(x));
            using (var dc = v.RenderOpen())
            {
                dc.DrawRectangle(br(gum), null, new Rect(0, 0, w, h)); double m = Math.Min(w, h); var c = new Point(w / 2.0, h / 2.0);
                foreach (var k in new[] { -.62, .62 }) dc.DrawRoundedRectangle(br("#F1E9DC"), null, new Rect(c.X + k * m - m * .26, c.Y - m * .24, m * .52, m * .48), m * .16, m * .16);
                dc.DrawRoundedRectangle(br("#F1E9DC"), new Pen(br("#C9B9A5"), m * .008), new Rect(c.X - m * .32, c.Y - m * .3, m * .64, m * .6), m * .2, m * .2); dc.DrawEllipse(br(tooth), null, c, m * .16, m * .13);
                var cols = new[] { "#FF0000", "#00FF00", "#0000FF", "#FFFF00" }; double s = m * .05; for (int i = 0; i < 4; i++) dc.DrawRectangle(br(cols[i]), null, new Rect(i % 2 == 0 ? 0 : w - s, i < 2 ? 0 : h - s, s, s));
            }
            var rt = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); rt.Render(v); string f = Path.Combine(_out, name); BitmapEncoder enc; BitmapMetadata md = null;
            if (name.EndsWith(".png")) enc = new PngBitmapEncoder(); else { enc = new JpegBitmapEncoder { QualityLevel = 92 }; if (turn != 1) { md = new BitmapMetadata("jpg"); md.SetQuery("/app1/ifd/{ushort=274}", (ushort)turn); } }
            enc.Frames.Add(BitmapFrame.Create(rt, null, md, null)); using (var s = File.Create(f)) enc.Save(s); return f;
        }

        static byte[] Px(BitmapSource b) { var d = new byte[b.PixelWidth * b.PixelHeight * 4]; new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0).CopyPixels(d, b.PixelWidth * 4, 0); return d; }

        static void Crop(Photo p0)
        {
            var rnd = new Random(5); var p = new Photo { Id = p0.Id };
            Func<byte[], int, int, bool> dark = (d, n, i) => d[i] < 40 && d[i + 1] < 40 && d[i + 2] < 40;
            for (int k = 0; k < 40; k++)
            {
                p.Angle = rnd.Next(-30, 31); p.Turns = rnd.Next(4); p.FlipH = rnd.Next(2) == 1; p.FlipV = rnd.Next(2) == 1; p.Zoom = 1.5 + rnd.NextDouble() * 3; p.Cx = rnd.NextDouble(); p.Cy = rnd.NextDouble(); PhotoStore.Tidy(p); PhotoStore.Move(p, rnd.NextDouble() * 4 - 2, rnd.NextDouble() * 4 - 2);
                var d = Px(PhotoStore.Square(p, 200)); foreach (var i in new[] { 2 * 200 + 2, 2 * 200 + 197, 197 * 200 + 2, 197 * 200 + 197 }) Must(!dark(d, 200, i * 4), "Empty corner after moving a photo: " + p.Key());
            }
            p.Reset(); p.Zoom = PhotoStore.WholeZoom(p); PhotoStore.Tidy(p); var q = Px(PhotoStore.Square(p, 400)); int red = 0, green = 0, blue = 0, yellow = 0;
            for (int i = 0; i < q.Length; i += 4) { bool B = q[i] > 150, G = q[i + 1] > 150, R = q[i + 2] > 150; if (R && !G && !B) red++; if (G && !R && !B) green++; if (B && !R && !G) blue++; if (R && G && !B) yellow++; }
            Must(red > 20 && green > 20 && blue > 20 && yellow > 20, "“Whole photo” cuts the photo: " + red + "/" + green + "/" + blue + "/" + yellow);
            // dragging right moves the picture right, however it is turned
            p.Reset(); p.Zoom = 3; p.Turns = 1; p.FlipH = true; double before = Dark(PhotoStore.Square(p, 200)); PhotoStore.Move(p, .1, 0); double after = Dark(PhotoStore.Square(p, 200)); Must(after - before > 10 && after - before < 30, "Dragging moved the photo by " + (after - before) + " of 200, wanted 20");
            Ok("cropping, turning, dragging and whole photo");
        }
        static double Dark(BitmapSource b) { var d = Px(b); double s = 0, n = 0; for (int i = 0; i < d.Length; i += 4) if (d[i] + d[i + 1] + d[i + 2] < 330) { s += i / 4 % b.PixelWidth; n++; } return n == 0 ? -1 : s / n; }

        static void Projects(Doc d, string original)
        {
            string js = d.ToJson(); Must(Doc.FromJson(js).ToJson() == js, "The project changes when it is read back"); var old = Doc.FromJson("{\"Version\":1,\"Design\":{\"Name\":\"x\",\"NameStyle\":0},\"Video\":{\"Seconds\":12,\"Shine\":true}}"); Must(old.Design.NameStyle == 1 && !old.Video.Shine && old.Design.Name == "x" && old.Video.Seconds == 12, "An older project did not get the clear name"); old.Design.NameStyle = 0; Must(old.Clone().Design.NameStyle == 0, "The signature can no longer be chosen"); string f = Path.Combine(_out, "test.ecases"); ProjectFile.Save(d, f); ProjectFile.Save(d, f);
            string keep = PhotoStore.Folder; PhotoStore.Folder = Path.Combine(_out, "store2"); var r = ProjectFile.Load(f); Must(r.ToJson() == js, "A saved project opens differently"); Must(File.ReadAllBytes(PhotoStore.PathOf(r.Cases[0].Before.Id)).SequenceEqual(File.ReadAllBytes(original)), "The photo in the project is not the original"); PhotoStore.Folder = keep; Ok("project save and open, photos untouched");
        }

        static void Times()
        {
            foreach (int line in new[] { 0, 1 }) foreach (int rev in new[] { 0, 1, 2 })
                {
                    var t = new Timeline(new VideoOptions { Line = line, Reveal = rev }, 3); var a = t.At(0); var z = t.At(t.Total); a.Case = z.Case = 0; a.BeforeZoom = z.BeforeZoom = a.AfterZoom = z.AfterZoom = 1; a.Gleam = z.Gleam = -1; a.AfterOpen = z.AfterOpen = 0;
                    Must(a.Key() == z.Key(), "The loop jumps where it repeats: " + a.Key() + " / " + z.Key()); var mid = t.At(t.Total / 2 + 3); Must(mid.After > .99 && mid.Title > .99, "The after photo never settles");
                }
            Ok("video timing, loop meets itself");
        }

        static void Stills(Doc d)
        {
            string f = Path.Combine(_out, "still_1.png"); Exporter.Run(() => Exporter.Picture(d, 0, f, true)).Wait(); using (var s = File.OpenRead(f)) { var b = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); Must(b.PixelWidth == 3840 && b.PixelHeight == 2160, "The picture is " + b.PixelWidth + "x" + b.PixelHeight); }
            var m = d.Clone(); m.Design.NameStyle = 1; m.Design.Background = 1; m.Design.LabelBefore = "Before"; m.Design.LabelAfter = "After"; m.Cases[1].Title = "E.max overlay, a very long treatment name"; m.Cases[1].Before.Zoom = .5; PhotoStore.Tidy(m.Cases[1].Before); m.Cases[1].After.Warm = 60; m.Cases[1].After.Bright = 30;
            Exporter.Run(() => Exporter.Picture(m, 1, Path.Combine(_out, "still_2.jpg"), false)).Wait(); m.Design.NameStyle = 2; m.Design.Background = 2; m.Design.ShowQr = false; Exporter.Run(() => Exporter.Picture(m, 0, Path.Combine(_out, "still_3.jpg"), false)).Wait(); Ok("still pictures");
        }

        static void Films(Doc d)
        {
            var q = d.Clone(); q.Video.Seconds = 6; q.Video.Hold = 2; string f = Path.Combine(_out, "loop.mp4"); var clock = System.Diagnostics.Stopwatch.StartNew(); double last = 0; Exporter.Run(() => Exporter.Film(q, f, p => last = p, CancellationToken.None)).Wait();
            Must(new FileInfo(f).Length > 200000, "The video is empty"); Must(last > .95, "Progress stopped at " + last); Ok("video made: " + new Timeline(q.Video, 2).Frames + " frames in " + clock.Elapsed.TotalSeconds.ToString("0.0") + " s on " + Environment.ProcessorCount + " cores");
            // a photo that can't be read stops the film with a clear error, not a hang
            var broken = q.Clone(); broken.Cases[1].After.Id = "missing.jpg"; string bf = Path.Combine(_out, "broken.mp4"); bool told = false; try { Exporter.Run(() => Exporter.Film(broken, bf, null, CancellationToken.None)).Wait(60000); } catch (AggregateException x) { told = !(x.InnerException is OperationCanceledException); } Must(told && !File.Exists(bf), "A film with a missing photo did not report it"); Ok("a missing photo is reported");
            // the name is on screen in every part of the film, and the first and last pictures are the same
            Exporter.Run(() =>
            {
                var sc = new Scene(1); var rt = sc.NewTarget(); var t = new Timeline(q.Video, 2); byte[] first = null; Func<double, byte[]> at = s => { rt.Clear(); sc.Render(rt, q, t.At(s)); return Px(rt); };
                for (double s = 0; s <= t.Total; s += .37) { var x = at(s); int gold = 0; for (int y = 950; y < 1060; y++) for (int c = 1350; c < 1825; c++) { int i = (y * 1920 + c) * 4; if (x[i + 2] > 150 && x[i + 1] > 120) gold++; } Must(gold > 3000, "The name is missing at " + s + " s (" + gold + ")"); if (first == null) first = x; }
                var z = at(t.Total); long diff = 0; for (int i = 0; i < z.Length; i++) diff += Math.Abs(z[i] - first[i]); Must(diff / (double)z.Length < .2, "The film jumps when it repeats: " + diff / (double)z.Length);
            }).Wait(); Ok("name always on screen, no jump at the end");
            q.Video.Line = 1; q.Video.Reveal = 2; var cts = new CancellationTokenSource(); string g = Path.Combine(_out, "stopped.mp4"); bool stopped = false; try { Exporter.Run(() => Exporter.Film(q, g, p => { if (p > .1) cts.Cancel(); }, cts.Token)).Wait(); } catch (AggregateException) { stopped = true; }
            Must(stopped && !File.Exists(g) && Directory.GetFiles(_out, "*.part*").Length == 0, "A stopped video left a file behind"); Ok("stopping a video leaves nothing behind");
            q.Cases.RemoveAt(1); q.Video.Video4K = true; Exporter.Run(() => Exporter.Film(q, Path.Combine(_out, "one_4k.mp4"), null, CancellationToken.None)).Wait(); Ok("4K video");
        }

        /// <summary>The whole way, in a folder with an Arabic name: find and download the real published app, swap it in, open it, keep the download when a file is locked, and go back when the new version won't start.</summary>
        static void Updates()
        {
            string root = Path.Combine(_out, "عيادة الحطاب"), app = Path.Combine(root, "app"), exe = Path.Combine(app, "ElhattabBeforeAfter.exe"), opened = Path.Combine(app, "opened.txt"); var was = Updater.Current; string home = Updater.Home, dir = Updater.AppDir;
            if (Directory.Exists(root)) Directory.Delete(root, true); Directory.CreateDirectory(app); File.WriteAllText(exe, "old"); Updater.Home = Path.Combine(root, "home"); Directory.CreateDirectory(Updater.Home); Updater.AppDir = app; Updater.Opens = "open.cmd"; Updater.Current = new Version(0, 9, 0); Updater.Token = Environment.GetEnvironmentVariable("GH_TOKEN");
            Action<string> until = what => { for (int i = 0; i < 80 && !File.Exists(opened); i++) Thread.Sleep(500); Must(File.Exists(opened), what + ": the app was not opened again"); Thread.Sleep(500); File.Delete(opened); };
            Action<string> script = where => File.WriteAllText(Path.Combine(where, "open.cmd"), "@echo ok> \"%~dp0opened.txt\"\r\n@exit\r\n");
            try
            {
                var list = Updater.Newer("[{\"ref\":\"refs/tags/ba-v0.8.0\"},{\"ref\":\"refs/tags/ba-v1.2.0\"},{\"ref\":\"refs/tags/ba-v1.10.0\"},{\"ref\":\"refs/tags/ba-v0.9.0\"},{\"ref\":\"refs/tags/ba-vnext\"}]"); Must(string.Join(" ", list) == "1.10.0 1.2.0", "Newer versions found: " + string.Join(" ", list)); Ok("newest version is found, older ones are ignored");
                var r = Updater.CheckAndDownload().Result; Must(r.Ready && Updater.PendingVersion() == r.Version, "The published app could not be downloaded: " + r.Msg); Ok("downloaded the published version " + r.Version + " and its checksum is right");

                script(app); script(Updater.NewDir);
                using (File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.Read)) { Must(Updater.ApplyPending(), "The update did not start"); until("Locked file"); } Must(File.ReadAllText(exe) == "old" && Directory.Exists(Updater.NewDir) && Updater.PendingVersion() == null, "A copy that failed was not put aside"); Ok("a locked file: the app opens again and the download is kept for later");
                File.SetLastWriteTime(Path.Combine(Updater.Home, "update", "failed.txt"), DateTime.Now.AddHours(-7)); Must(Updater.PendingVersion() == r.Version, "The update was not tried again");
                Must(Updater.ApplyPending(), "The update did not start again"); until("Update"); var got = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion ?? ""; Must(got.StartsWith(r.Version), "After the update the program is version " + got); Must(!Directory.Exists(Updater.NewDir), "The download was left behind"); Ok("installed " + r.Version + " in a folder with an Arabic name and opened it");

                Updater.Current = Version.Parse(r.Version); for (int i = 0; i < 3; i++) Must(!Updater.Guard(), "Went back too early"); Must(Updater.Guard(), "A version that never starts was kept"); until("Going back"); Must(File.ReadAllText(exe) == "old", "The previous version was not put back");
                Updater.Current = new Version(0, 9, 0); Must(!Updater.Guard() && Updater.WentBackFrom() == r.Version && Updater.WentBackFrom() == null, "Going back was not reported once"); r = Updater.CheckAndDownload().Result; Must(!r.Ready, "A version that did not start was downloaded again"); Ok("a version that won't start 3 times is taken out and skipped");
            }
            finally { Updater.Current = was; Updater.Home = home; Updater.AppDir = dir; Updater.Opens = "ElhattabBeforeAfter.exe"; }
        }

        static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
        static void Shot(Window w, string name)
        {
            Pump(400); var c = (FrameworkElement)w.Content; var rt = new RenderTargetBitmap((int)Math.Ceiling(c.ActualWidth), (int)Math.Ceiling(c.ActualHeight), 96, 96, PixelFormats.Pbgra32); var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { var r = new Rect(0, 0, c.ActualWidth, c.ActualHeight); dc.DrawRectangle(w.Background, null, r); dc.DrawRectangle(new VisualBrush(c), null, r); }
            rt.Render(v); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(rt)); using (var s = File.Create(Path.Combine(_out, name))) e.Save(s);
        }
        static void Window(Doc d, string[] files)
        {
            var w = new MainWindow(null) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Width = 1380, Height = 830 }; w.TestUse(new Doc { Cases = { new Case() } }); w.Show(); Shot(w, "window_empty.png");
            w.Many(files); Must(w.TestDoc.Cases.Count == 2 && w.TestDoc.Cases.All(c => c.Ready), "Adding four photos made " + w.TestDoc.Cases.Count + " cases"); w.TestUndo(); Must(!w.TestDoc.Cases[0].Ready, "Undo did not take the photos out"); w.TestUse(d.Clone()); w.TestSelect(1, true); Shot(w, "window_photos.png"); w.Tab(1); Shot(w, "window_design.png"); w.Tab(2); Shot(w, "window_video.png");
            var film = d.Clone(); w.TestView.Play(film); Pump(700); w.TestView.Seek(1.6 + 3.4 + .7); Shot(w, "window_playing.png"); w.TestView.Stop(); w.Tab(0); w.Width = 1120; w.Height = 680; Shot(w, "window_small.png"); w.Close(); Ok("window");
        }
    }
}
