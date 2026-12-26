using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Patients page: resting the mouse on a patient for 2 seconds shows who it is and the newest X-rays, without opening the file.
    /// It only shows: it never takes the keyboard or a click, and it goes away when the mouse leaves the patient.</summary>
    public class HoverPreview : Form
    {
        public const int Wait = 2000, Most = 6, Across = 3;
        readonly Timer timer = new Timer();
        readonly ToolTip tips;
        Control over; Func<Patient> who; bool asked; int turn;
        Patient p; List<XImage> shown = new List<XImage>(); int total; bool failed;

        public HoverPreview(ToolTip tips)
        {
            this.tips = tips;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            timer.Tick += (s, e) => Tick();
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; } }     // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; }     // WM_NCHITTEST -> HTTRANSPARENT: the mouse goes to what is underneath
            base.WndProc(ref m);
        }
        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }

        /// <summary>Shows the preview when the mouse rests on this control.</summary>
        public void Watch(Control c, Func<Patient> patient)
        {
            c.MouseEnter += (s, e) => { Stop(); over = c; who = patient; timer.Interval = Wait; timer.Start(); };
            c.MouseLeave += (s, e) => { if (over == c) Stop(); };
            c.MouseDown += (s, e) => Stop();
            c.Disposed += (s, e) => { if (over == c) Stop(); };
        }

        public void Stop()
        {
            timer.Stop(); turn++; over = null; who = null; asked = false;
            if (Visible) { Hide(); if (tips != null) tips.Active = true; }
        }

        /// <summary>The mouse is still on the patient, and this program is the one in front.</summary>
        bool StillThere()
        {
            if (over == null || over.IsDisposed || !over.Visible || !over.IsHandleCreated) return false;
            var f = over.FindForm();
            return f != null && Form.ActiveForm == f && over.ClientRectangle.Contains(over.PointToClient(Cursor.Position));
        }

        void Tick()
        {
            if (!StillThere()) { Stop(); return; }
            if (asked) return;
            var patient = who();
            if (patient == null) { Stop(); return; }
            asked = true; timer.Interval = 150;     // from here on it watches for a scroll or another window in front
            int mine = turn; var c = over;
            Task.Run(() =>      // KP Dental's list can be on a sleeping network drive: never on the window's own thread
            {
                List<XImage> list = null;
                try { list = Store.ImagesOf(patient.Id); } catch (Exception ex) { Log.Write("Hover preview", ex); }
                try { c.BeginInvoke((Action)(() => { if (mine == turn && StillThere()) Open(patient, list, c); })); } catch { }
            });
        }

        void Fill(Patient patient, List<XImage> list)
        {
            p = patient; failed = list == null; total = failed ? 0 : list.Count;
            shown = failed ? new List<XImage>() : list.Take(Most).ToList();
            BackColor = Theme.Panel;
            int n = shown.Count, cols = Math.Max(2, Math.Min(Across, n)), rows = (n + Across - 1) / Across;
            Size = new Size(Pad * 2 + cols * Tile.Width + (cols - 1) * Gap, Head + (n == 0 ? Theme.Z(44) : rows * (Tile.Height + Gap) - Gap + Pad) + (total > n ? Theme.Z(24) : 0));
            var old = Region;
            using (var path = Theme.Round(new RectangleF(0, 0, Width, Height), 16)) Region = new Region(path);
            if (old != null) old.Dispose();
        }

        void Open(Patient patient, List<XImage> list, Control c)
        {
            Fill(patient, list);
            Location = Place(c.RectangleToScreen(c.ClientRectangle), Size, Screen.FromControl(c).WorkingArea, Cursor.Position.X);
            if (tips != null) tips.Active = false;     // the small hint of the same patient would cover the preview (Hide() doesn't close such a hint)
            Activity.Use("patient.preview");
            Show(c.FindForm());
            Invalidate();
        }

        /// <summary>Beside the patient's card; below or above it when it is a line of the list, or when the sides have no room.</summary>
        public static Point Place(Rectangle at, Size size, Rectangle screen, int mouseX)
        {
            int gap = 8, x = at.Width > size.Width ? mouseX : at.Left;
            Func<int, int, int, int> keep = (v, lo, hi) => Math.Max(lo, Math.Min(v, hi));
            x = keep(x, screen.Left, screen.Right - size.Width);
            int y = keep(at.Top, screen.Top, screen.Bottom - size.Height);
            bool line = at.Height < Theme.Z(100);
            if (!line && at.Right + gap + size.Width <= screen.Right) return new Point(at.Right + gap, y);
            if (!line && at.Left - gap - size.Width >= screen.Left) return new Point(at.Left - gap - size.Width, y);
            if (at.Bottom + gap + size.Height <= screen.Bottom) return new Point(x, at.Bottom + gap);
            if (at.Top - gap - size.Height >= screen.Top) return new Point(x, at.Top - gap - size.Height);
            return new Point(x, y);
        }

        static int Pad { get { return Theme.Z(14); } }
        static int Gap { get { return Theme.Z(8); } }
        static int Head { get { return Theme.Z(72); } }
        static Size Tile { get { return new Size(Theme.Z(150), Theme.Z(186)); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Panel);
            if (p == null) return;
            var line = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            Avatar.Draw(g, new RectangleF(Pad, Theme.Z(14), Theme.Z(44), Theme.Z(44)), p);
            int x = Pad + Theme.Z(54), w = Width - x - Pad;
            TextRenderer.DrawText(g, p.Name, Theme.Bold, new Rectangle(x, Theme.Z(13), w, Theme.Z(24)), Theme.Text, line);
            string phone = !string.IsNullOrWhiteSpace(p.Phone1) ? p.Phone1 : p.Phone2;
            var facts = new[] { string.IsNullOrEmpty(p.Code) ? "" : "#" + p.Code, p.AgeText == "" ? "" : p.AgeText + " years", phone, failed ? "" : total + (total == 1 ? " X-ray" : " X-rays") };
            TextRenderer.DrawText(g, string.Join("  ·  ", facts.Where(f => !string.IsNullOrWhiteSpace(f))), Theme.Small, new Rectangle(x, Theme.Z(37), w, Theme.Z(20)), Theme.Dim, line);
            if (shown.Count == 0)
                TextRenderer.DrawText(g, failed ? "The X-rays can't be read right now" : "No X-rays yet", Theme.UiFont, new Rectangle(Pad, Head, Width - Pad * 2, Theme.Z(30)), Theme.Dim, line);
            for (int i = 0; i < shown.Count; i++)
            {
                var img = shown[i];
                var box = new Rectangle(Pad + i % Across * (Tile.Width + Gap), Head + i / Across * (Tile.Height + Gap), Tile.Width, Tile.Height);
                using (var path = Theme.Round(box, 10))
                {
                    g.FillPath(Brushes.Black, path);
                    var inner = new Rectangle(box.X + 4, box.Y + 4, box.Width - 8, box.Height - Theme.Z(26));
                    var pic = ThumbCache.Get(img, this, Invalidate);
                    if (pic != null) ThumbCache.Draw(g, pic, inner);
                    else TextRenderer.DrawText(g, ThumbCache.Failed(img) ? "Can't open" : "Loading…", Theme.Small, inner, Color.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                string date = img.TakenAt == DateTime.MinValue ? "" : img.TakenAt.ToString("d MMM yy");
                TextRenderer.DrawText(g, date + (string.IsNullOrEmpty(img.Teeth) ? "" : "  ·  " + img.Teeth), Theme.Small, new Rectangle(box.X + 6, box.Bottom - Theme.Z(22), box.Width - 12, Theme.Z(20)), Color.White, line);
            }
            if (total > shown.Count)
                TextRenderer.DrawText(g, "+ " + (total - shown.Count) + " older", Theme.Small, new Rectangle(Pad, Height - Theme.Z(30), Width - Pad * 2, Theme.Z(22)), Theme.Dim, line);
            using (var path = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 16)) using (var pen = new Pen(Theme.Accent)) g.DrawPath(pen, path);
        }

        /// <summary>Build check: what the preview shows, and that it always fits on the screen. Pictures are saved in the folder.</summary>
        public static int SelfTest(string folder)
        {
            var log = new List<string>(); int fails = 0;
            Action<bool, string> ok = (c, what) => { log.Add((c ? "ok   " : "FAIL ") + what); if (!c) fails++; };
            Directory.CreateDirectory(folder);
            try
            {
                string data = Path.Combine(folder, "data"); Directory.CreateDirectory(data);
                var s = new Settings { DataDir = data, KpDataDir = "" };
                Settings.Current = s; Chairside.S = s; Store.Open(data, s);
                Theme.Use(false); Theme.SetZoom(100);
                var list = new List<XImage>();
                for (int i = 0; i < 8; i++)
                {
                    string file = Path.Combine(folder, "x" + i + ".png");
                    using (var b = new Bitmap(300, 400)) { using (var g = Graphics.FromImage(b)) { g.Clear(Color.FromArgb(30, 30, 30)); g.FillEllipse(Brushes.Silver, 40 + i * 10, 60, 160, 260); } b.Save(file, ImageFormat.Png); }
                    list.Add(new XImage { File = file, Teeth = i % 2 == 0 ? "16" : "", Taken = DateTime.Now.AddDays(-i).ToString("yyyy-MM-dd HH:mm:ss") });
                }
                var who = new Patient { Name = "Mona Demo", Code = "12", AgeYears = 30, Phone1 = "01000000000" };
                using (var h = new HoverPreview(null) { Location = new Point(0, 0) })
                {
                    foreach (int n in new[] { 8, 2, 0, -1 })
                    {
                        h.Fill(who, n < 0 ? null : list.Take(n).ToList());
                        ok(h.shown.Count == Math.Min(Math.Max(n, 0), Most) && h.failed == n < 0, n + " X-rays: " + h.shown.Count + " shown, window " + h.Width + " x " + h.Height);
                        h.Show(); h.Refresh();
                        var end = DateTime.Now.AddSeconds(20);
                        while (DateTime.Now < end && h.shown.Any(x => ThumbCache.Get(x, h, h.Invalidate) == null)) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        ok(h.shown.All(x => ThumbCache.Get(x, h, h.Invalidate) != null), n + " X-rays: every picture is ready");
                        using (var b = new Bitmap(h.Width, h.Height)) { h.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); b.Save(Path.Combine(folder, "preview" + n + ".png"), ImageFormat.Png); }
                        h.Hide();
                    }
                    h.Fill(who, list);
                    foreach (var scr in new[] { new Rectangle(0, 0, 1366, 728), new Rectangle(0, 0, 1920, 1040), new Rectangle(-1920, 0, 1920, 1040) })
                        foreach (var card in new[] { new Size(232, 150), new Size(1200, 56), new Size(180, 46) })
                            for (int x = scr.Left; x + card.Width <= scr.Right; x += 130)
                                for (int y = scr.Top; y + card.Height <= scr.Bottom; y += 70)
                                {
                                    var r = new Rectangle(Place(new Rectangle(x, y, card.Width, card.Height), h.Size, scr, x + card.Width / 2), h.Size);
                                    if (!scr.Contains(r)) { ok(false, "off the screen: card " + x + "," + y + " " + card + " on " + scr + " -> " + r); y = scr.Bottom; }
                                }
                    ok(true, "places checked");
                }
            }
            catch (Exception ex) { ok(false, ex.ToString()); }
            File.WriteAllLines(Path.Combine(folder, "report.txt"), log);
            return fails == 0 ? 0 : 1;
        }
    }
}
