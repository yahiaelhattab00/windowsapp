using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// Every picture the sensor service saves into the capture folder is written down here once it is in a patient's file
    /// (or the Inbox). Anything in the capture folder that isn't written down has not arrived yet: SensorHost hands it to the app
    /// again, so a shot can't be lost between the sensor and the patient.
    /// imported.txt lines: file name, where (patient id, "inbox", "old-filed", "old-unfiled"), X-ray id, when.
    /// </summary>
    public static class CaptureLog
    {
        public class Entry { public string Name, Where, ImageId, When; }
        static readonly object L = new object();
        static Dictionary<string, Entry> entries;
        static string dir;

        public static string Dir { get { return dir ?? SensorHost.CaptureDir; } set { lock (L) { dir = value; entries = null; } } }
        static string LedgerPath { get { return Path.Combine(Dir, "imported.txt"); } }
        public static bool Exists { get { return File.Exists(LedgerPath); } }

        static Dictionary<string, Entry> All()
        {
            lock (L)
            {
                if (entries != null) return entries;
                entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (File.Exists(LedgerPath))
                        foreach (var line in File.ReadAllLines(LedgerPath, Encoding.UTF8))
                        {
                            var p = line.Split('\t'); if (p.Length < 2 || p[0] == "") continue;
                            entries[p[0]] = new Entry { Name = p[0], Where = p[1], ImageId = p.Length > 2 ? p[2] : "", When = p.Length > 3 ? p[3] : "" };
                        }
                }
                catch (Exception ex) { Log.Write("Could not read the list of sensor shots", ex); }
                return entries;
            }
        }

        public static string Key(string path) { return Path.GetFileNameWithoutExtension(path ?? ""); }
        public static bool Known(string path) { lock (L) return All().ContainsKey(Key(path)); }
        public static Entry Get(string path) { lock (L) { Entry e; return All().TryGetValue(Key(path), out e) ? e : null; } }

        public static void Mark(string path, string where, string imageId)
        {
            var e = new Entry { Name = Key(path), Where = string.IsNullOrEmpty(where) ? "inbox" : where, ImageId = imageId ?? "", When = Store.Now() };
            lock (L)
            {
                All()[e.Name] = e;
                try
                {
                    Directory.CreateDirectory(Dir);
                    File.AppendAllText(LedgerPath, e.Name + "\t" + e.Where + "\t" + e.ImageId + "\t" + e.When + "\r\n", Encoding.UTF8);
                }
                catch (Exception ex) { Log.Write("Could not note sensor shot " + e.Name, ex); }
            }
        }

        /// <summary>The time in a capture file's name (yyyyMMdd-HHmmss-fff), or its file time.</summary>
        public static DateTime TimeOf(string path)
        {
            DateTime t;
            if (DateTime.TryParseExact(Key(path), "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return t;
            try { return File.GetLastWriteTime(path); } catch { return DateTime.MinValue; }
        }

        /// <summary>The pictures in the capture folder: finished PNGs, and raw copies the sensor service couldn't turn into a PNG.</summary>
        public static List<string> Files(int days = 60)
        {
            var list = new List<string>();
            try
            {
                if (!Directory.Exists(Dir)) return list;
                var from = DateTime.Now.AddDays(-days);
                var pngs = Directory.GetFiles(Dir, "*.png");
                list.AddRange(pngs);
                foreach (var r in Directory.GetFiles(Dir, "*.raw16"))
                    if (!pngs.Any(p => Key(p).Equals(Key(r), StringComparison.OrdinalIgnoreCase))) list.Add(r);
                return list.Where(f => TimeOf(f) >= from).OrderBy(TimeOf).ToList();
            }
            catch (Exception ex) { Log.Write("Could not list the capture folder", ex); return list; }
        }

        /// <summary>First run of this version: the capture folder already holds shots from before, with nothing written down.
        /// Each one that has an X-ray saved within two minutes after it (one to one) counts as filed; the rest from the last 60 days
        /// are written down as "not filed", so the Sensor shots window offers them and nothing is put into a patient by itself.
        /// Returns how many were not filed. Only shots taken before <paramref name="before"/> (this version's first start) are looked at.</summary>
        public static int FirstRun(DateTime before)
        {
            var files = Files(3650).Where(f => TimeOf(f) < before && !Known(f)).ToList();
            var taken = new List<DateTime>();
            try { foreach (var x in Store.AllImagesFull()) { DateTime t; if (Store.TryDateTime(x.Taken, out t)) taken.Add(t); } }
            catch (Exception ex) { Log.Write("Sensor shots: could not list X-rays", ex); }
            taken.Sort();
            var used = new bool[taken.Count];
            int unfiled = 0;
            var lines = new StringBuilder();
            foreach (var f in files)
            {
                var t = TimeOf(f);
                int hit = -1;
                for (int i = 0; i < taken.Count; i++)
                {
                    if (used[i]) continue;
                    double d = (taken[i] - t).TotalSeconds;
                    if (d >= -2 && d <= 120) { hit = i; break; }
                    if (d > 120) break;
                }
                string where;
                if (hit >= 0) { used[hit] = true; where = "old-filed"; }
                else if ((DateTime.Now - t).TotalDays <= 60) { where = "old-unfiled"; unfiled++; }
                else where = "old-filed";
                lines.Append(Key(f) + "\t" + where + "\t\t" + Store.Now() + "\r\n");
            }
            lock (L)
            {
                Directory.CreateDirectory(Dir);
                File.AppendAllText(LedgerPath, lines.ToString(), Encoding.UTF8);
                entries = null;
            }
            Log.Write("Sensor shots: " + files.Count + " from before this version, " + unfiled + " of the last 60 days have no X-ray saved with them");
            return unfiled;
        }

        /// <summary>Turns a raw copy (.raw16, written by the sensor service when it couldn't make the PNG) into the 16-bit PNG
        /// the rest of the app expects. Returns the PNG's path.</summary>
        public static string RawToPng(string raw)
        {
            string png = Path.Combine(Path.GetDirectoryName(raw), Key(raw) + ".png");
            if (File.Exists(png)) return png;
            using (var fs = new FileStream(raw, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var br = new BinaryReader(fs))
            {
                var magic = Encoding.ASCII.GetString(br.ReadBytes(5));
                if (magic != "EXR16") throw new InvalidDataException("Not a raw sensor file");
                int w = br.ReadInt32(), h = br.ReadInt32(); bool inv = br.ReadInt32() != 0;
                if (w < 50 || h < 50 || w > 8000 || h > 8000) throw new InvalidDataException("Bad size " + w + "x" + h);
                var b = br.ReadBytes(w * h * 2);
                if (b.Length < w * h * 2) throw new InvalidDataException("The raw file is cut short");
                var u = new ushort[w * h];
                Buffer.BlockCopy(b, 0, u, 0, b.Length);
                if (inv) for (int i = 0; i < u.Length; i++) u[i] = (ushort)(65535 - u[i]);
                Levels.WriteGray16(png, u, w, h, 96, 96, true);       // writes png.part first, then renames it
            }
            Log.Write("Sensor shot made from its raw copy: " + png);
            return png;
        }

        public static Bitmap Preview(string path, int size)
        {
            try
            {
                var g = ImageLoader.Load(path);
                if (g == null) return null;
                return ImageOps.ToBitmap(ImageOps.Downscale(g, size), 0);
            }
            catch { return null; }
        }

        /// <summary>--selftest-capture &lt;folder&gt;: raw copies turn into PNGs, the list survives a restart, and old shots are sorted
        /// into filed / not filed without being put anywhere.</summary>
        public static int SelfTest(string folder)
        {
            var report = new StringBuilder(); bool ok = true;
            Action<bool, string> check = (c, what) => { report.AppendLine((c ? "ok   " : "FAIL ") + what); if (!c) ok = false; };
            try
            {
                Directory.CreateDirectory(folder);
                foreach (var f in Directory.GetFiles(folder)) File.Delete(f);
                Dir = folder;
                // a raw copy as ElhattabSensor writes it
                int w = 320, h = 240;
                string raw = Path.Combine(folder, "20261215-101010-123.raw16");
                using (var bw = new BinaryWriter(File.Create(raw)))
                {
                    bw.Write(Encoding.ASCII.GetBytes("EXR16")); bw.Write(w); bw.Write(h); bw.Write(1);
                    for (int i = 0; i < w * h; i++) bw.Write((short)(i % 4000));
                }
                check(Files(36500).Count == 1, "a raw copy with no PNG is listed");
                string png = RawToPng(raw);
                check(File.Exists(png) && Levels.IsGray16Png(png), "raw copy becomes a 16-bit PNG");
                int pw, ph; double dx, dy;
                var px = Levels.ReadGray16(png, out pw, out ph, out dx, out dy);
                check(pw == w && ph == h && px != null && px[5] == 65535 - 5, "same size, levels inverted as the sensor asked");
                check(Files(36500).Count == 1, "PNG and its raw copy count once");
                check(!Known(png), "not written down before it is filed");
                Mark(png, "p42", "x1");
                Dir = folder;                                  // as after a restart
                var e = Get(png);
                check(e != null && e.Where == "p42" && e.ImageId == "x1", "written down and read back after a restart");
                check(TimeOf(png) == new DateTime(2026, 12, 15, 10, 10, 10, 123), "time read from the file name");
            }
            catch (Exception ex) { check(false, "crashed: " + ex); }
            report.AppendLine(ok ? "PASS" : "FAIL");
            try { File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString()); } catch { }
            return ok ? 0 : 1;
        }
    }

    /// <summary>A small window at the bottom of the working screen that follows each X-ray from the sensor: receiving, saving,
    /// putting it in the patient's file, done (with a picture of it) or what went wrong. Never takes the keyboard.</summary>
    public class CaptureToast : Form
    {
        public enum Step { Receiving, Saving, Filing, Done, Failed, NoImage }
        Step step; string title = "", detail = ""; Bitmap thumb;
        readonly Timer hide = new Timer(), spin = new Timer { Interval = 60 };
        int phase;
        bool big;
        readonly Pill action, close;
        public Action OnAction;

        public CaptureToast()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            Size = new Size(Theme.Z(470), Theme.Z(112)); BackColor = Color.FromArgb(24, 28, 30);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            hide.Tick += (s, e) => { hide.Stop(); Hide(); };
            spin.Tick += (s, e) => { phase++; if (big) Invalidate(); else Invalidate(new Rectangle(0, Height - 8, Width, 8)); };
            action = Theme.Btn("Sensor shots…", (s, e) => { var a = OnAction; if (a != null) a(); }, Theme.Z(130));
            close = Theme.Btn("✕", (s, e) => Hide(), Theme.Z(40));
            Controls.Add(action); Controls.Add(close);
            Layout += (s, e) =>
            {
                close.Location = new Point(Width - close.Width - 8, 8);
                action.Location = big ? new Point(12, 12) : new Point(Width - action.Width - 12, Height - action.Height - 14);
            };
        }

        /// <summary>On screen with an X-ray being saved, or with a failure: a new exposure's strip must not cover it.</summary>
        public bool Holding { get { return Visible && (step == Step.Saving || step == Step.Filing || step == Step.Failed); } }
        /// <summary>Closes the "X-ray being taken" strip when no picture followed; any other step stays.</summary>
        public void HideTaking() { if (Visible && step == Step.Receiving) { hide.Stop(); spin.Stop(); Hide(); } }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; }     // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
        }

        /// <summary>Big: a large loading card in the middle of the screen, so it is plain that the X-ray is being taken.</summary>
        public void Set(Step s, string t, string d, Bitmap picture, Form near, bool large = false)
        {
            step = s; title = t ?? ""; detail = d ?? "";
            if (large != big) { big = large; Size = big ? new Size(Theme.Z(580), Theme.Z(340)) : new Size(Theme.Z(470), Theme.Z(112)); }
            spin.Interval = big && Light.On ? 120 : 60;
            // a new shot starting clears the old picture; later steps keep the picture already shown when they bring none
            if (picture != null || s == Step.Receiving || s == Step.Saving || s == Step.NoImage) { var old = thumb; thumb = picture; if (old != null && old != picture) old.Dispose(); }
            action.Visible = s == Step.Failed;
            bool busy = s == Step.Receiving || s == Step.Saving || s == Step.Filing;
            if (busy) spin.Start(); else spin.Stop();
            hide.Stop();
            if (s == Step.Done) { hide.Interval = big ? 2000 : 4500; hide.Start(); }
            else if (s == Step.NoImage) { hide.Interval = 9000; hide.Start(); }
            else if (busy) { hide.Interval = 60000; hide.Start(); }        // never stuck on the screen
            try
            {
                var scr = near != null && near.IsHandleCreated ? Screen.FromControl(near) : Screen.PrimaryScreen;
                var wa = scr.WorkingArea;
                Location = big ? new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2)
                               : new Point(wa.Left + (wa.Width - Width) / 2, wa.Bottom - Height - Theme.Z(24));
            }
            catch { }
            if (!Visible) Show();
            PerformLayout();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Color accent = step == Step.Done ? Theme.Green : step == Step.Failed ? Theme.Red : Theme.Orange;
            g.Clear(BackColor);
            if (big) { PaintBig(g, accent); return; }
            using (var p = new Pen(accent, 3)) g.DrawRectangle(p, 1, 1, Width - 3, Height - 3);
            int x = 14;
            if (thumb != null)
            {
                var r = new Rectangle(12, 12, Height - 24, Height - 24);
                float sc = Math.Min((float)r.Width / thumb.Width, (float)r.Height / thumb.Height);
                int tw = (int)(thumb.Width * sc), th = (int)(thumb.Height * sc);
                g.DrawImage(thumb, r.X + (r.Width - tw) / 2, r.Y + (r.Height - th) / 2, tw, th);
                x = r.Right + 12;
            }
            // the four steps
            string[] names = { "Receiving", "Saving", "Into the file", "Done" };
            int at = step == Step.Receiving ? 0 : step == Step.Saving ? 1 : step == Step.Filing ? 2 : step == Step.Done ? 3 : -1;
            int sx = x;
            for (int i = 0; i < names.Length; i++)
            {
                Color c = at < 0 ? Theme.Grey : i < at || step == Step.Done ? Theme.Green : i == at ? accent : Color.FromArgb(90, 96, 100);
                using (var b = new SolidBrush(c)) g.FillEllipse(b, sx, 14, 9, 9);
                var sz = TextRenderer.MeasureText(names[i], Theme.Small);
                TextRenderer.DrawText(g, names[i], Theme.Small, new Point(sx + 12, 10), c);
                sx += 12 + sz.Width + 6;
            }
            TextRenderer.DrawText(g, title, Theme.Bold, new Rectangle(x, 32, Width - x - 52, 26), Color.White, TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            int detailW = Width - x - (action.Visible ? action.Width + 24 : 14);
            TextRenderer.DrawText(g, detail, Theme.UiFont, new Rectangle(x, 58, detailW, Height - 64), Color.FromArgb(200, 206, 210), TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
            if (spin.Enabled)
            {
                int bw = Width / 4, pos = (phase * 14) % (Width + bw) - bw;
                using (var b = new SolidBrush(accent)) g.FillRectangle(b, Math.Max(3, pos), Height - 7, Math.Min(bw, Width - 3 - Math.Max(3, pos)), 4);
            }
        }

        void PaintBig(Graphics g, Color accent)
        {
            using (var p = new Pen(accent, 4)) g.DrawRectangle(p, 2, 2, Width - 5, Height - 5);
            int pad = Theme.Z(24), top = Theme.Z(26), area = Theme.Z(150);
            var box = new Rectangle((Width - area) / 2, top, area, area);
            bool busy = spin.Enabled;
            if (thumb != null)
            {
                float sc = Math.Min((float)box.Width / thumb.Width, (float)box.Height / thumb.Height);
                int tw = (int)(thumb.Width * sc), th = (int)(thumb.Height * sc);
                g.DrawImage(thumb, box.X + (box.Width - tw) / 2, box.Y + (box.Height - th) / 2, tw, th);
            }
            else
            {
                var ring = Rectangle.Inflate(box, -Theme.Z(22), -Theme.Z(22));
                int w = Math.Max(6, Theme.Z(10));
                using (var p = new Pen(Color.FromArgb(60, 66, 70), w)) g.DrawEllipse(p, ring);
                using (var p = new Pen(accent, w) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                {
                    if (busy) g.DrawArc(p, ring, (phase * (spin.Interval > 60 ? 24 : 12)) % 360, 100);
                    else g.DrawEllipse(p, ring);
                }
                string mark = step == Step.Done ? "✓" : step == Step.Failed || step == Step.NoImage ? "!" : "";
                if (mark != "") TextRenderer.DrawText(g, mark, Theme.Huge, ring, accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            int y = box.Bottom + Theme.Z(12);
            TextRenderer.DrawText(g, title, Theme.Big, new Rectangle(pad, y, Width - 2 * pad, Theme.Z(40)), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            y += Theme.Z(40);
            int detailH = Height - y - Theme.Z(50);
            int detailW = Width - 2 * pad;
            TextRenderer.DrawText(g, detail, Theme.UiFont, new Rectangle(pad, y, detailW, Math.Max(10, detailH)), Color.FromArgb(200, 206, 210), TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
            // the four steps along the bottom
            string[] names = { "Receiving", "Saving", "Into the file", "Done" };
            int at = step == Step.Receiving ? 0 : step == Step.Saving ? 1 : step == Step.Filing ? 2 : step == Step.Done ? 3 : -1;
            int total = 0; var sizes = new Size[names.Length];
            for (int i = 0; i < names.Length; i++) { sizes[i] = TextRenderer.MeasureText(names[i], Theme.UiFont); total += 16 + sizes[i].Width + 14; }
            int sx = Math.Max(pad, (Width - total) / 2), sy = Height - Theme.Z(36);
            for (int i = 0; i < names.Length; i++)
            {
                Color c = at < 0 ? Theme.Grey : i < at || step == Step.Done ? Theme.Green : i == at ? accent : Color.FromArgb(90, 96, 100);
                using (var b = new SolidBrush(c)) g.FillEllipse(b, sx, sy + sizes[i].Height / 2 - 5, 11, 11);
                TextRenderer.DrawText(g, names[i], Theme.UiFont, new Point(sx + 16, sy), c);
                sx += 16 + sizes[i].Width + 14;
            }
            if (busy)
            {
                int bw = Width / 4, pos = (phase * 14) % (Width + bw) - bw;
                using (var b = new SolidBrush(accent)) g.FillRectangle(b, Math.Max(4, pos), Height - 9, Math.Min(bw, Width - 4 - Math.Max(4, pos)), 5);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { hide.Dispose(); spin.Dispose(); if (thumb != null) thumb.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>Every picture the sensor took in the last 60 days, newest first, with where it went. One that never reached a
    /// patient can be put into the open patient or the Inbox from here.</summary>
    public class SensorShotsForm : Form
    {
        readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true, HideSelection = false };
        readonly ImageList pics = new ImageList { ImageSize = new Size(64, 64), ColorDepth = ColorDepth.Depth24Bit };
        readonly Func<Patient> current;
        readonly Action<string, Patient> attach;
        readonly CheckBox onlyLost = new CheckBox { Text = "Only shots that are not in a patient", AutoSize = true, Checked = true, Margin = new Padding(10, 12, 10, 4) };

        public SensorShotsForm(Func<Patient> currentPatient, Action<string, Patient> attachShot)
        {
            current = currentPatient; attach = attachShot;
            Text = "Sensor shots"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            ClientSize = new Size(760, 520); AutoScaleMode = AutoScaleMode.Dpi; MinimizeBox = false;
            list.SmallImageList = pics;
            list.Columns.Add("Taken", 190); list.Columns.Add("Where it is", 330); list.Columns.Add("File", 200);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44 };
            top.Controls.Add(onlyLost);
            onlyLost.CheckedChanged += (s, e) => Fill();
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 54, Padding = new Padding(8) };
            bar.Controls.Add(Theme.Btn("Close", (s, e) => Close(), 100));
            bar.Controls.Add(Theme.Btn("Open the folder", (s, e) => { try { System.Diagnostics.Process.Start("explorer.exe", "\"" + CaptureLog.Dir + "\""); } catch { } }, 150));
            bar.Controls.Add(Theme.Btn("Put in the Inbox", (s, e) => Attach(false), 150));
            bar.Controls.Add(Theme.Btn("Put in the open patient", (s, e) => Attach(true), 200, true));
            var note = new Label { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(10, 4, 10, 0), Text = "Each picture from the sensor stays here even after it is in a patient's file, so a shot is never lost. Shots marked \"not in a patient\" never reached a file." };
            Controls.Add(list); Controls.Add(top); Controls.Add(note); Controls.Add(bar);
            Theme.Apply(this);
            Shown += (s, e) => Fill();
        }

        void Fill()
        {
            list.BeginUpdate(); list.Items.Clear(); pics.Images.Clear();
            var files = CaptureLog.Files().AsEnumerable().Reverse().ToList();
            var names = new Dictionary<string, string>();
            foreach (var f in files)
            {
                var e = CaptureLog.Get(f);
                string where;
                bool lost = e == null || e.Where == "old-unfiled";
                if (e == null) where = (DateTime.Now - CaptureLog.TimeOf(f)).TotalMinutes < 2 ? "Arriving…" : "Not in a patient";
                else if (e.Where == "old-unfiled") where = "Not in a patient (no X-ray was saved with it)";
                else if (e.Where == "old-filed") where = "In a patient (from before this version)";
                else if (e.Where == "inbox") where = "Inbox";
                else
                {
                    string n; if (!names.TryGetValue(e.Where, out n)) { var p = Store.GetPatient(e.Where); n = p != null ? p.Name : "patient " + e.Where; names[e.Where] = n; }
                    where = n;
                }
                if (onlyLost.Checked && !lost) continue;
                var it = new ListViewItem(new[] { CaptureLog.TimeOf(f).ToString("ddd d MMM  " + Settings.TimeFormat), where, Path.GetFileName(f) }) { Tag = f };
                if (lost) it.ForeColor = Theme.Red;
                list.Items.Add(it);
            }
            list.EndUpdate();
            // pictures in the background
            var todo = list.Items.Cast<ListViewItem>().Take(80).Select(i => new { i, f = (string)i.Tag }).ToList();
            Task.Run(() =>
            {
                foreach (var t in todo)
                {
                    string path = t.f;
                    try { if (path.EndsWith(".raw16", StringComparison.OrdinalIgnoreCase)) path = CaptureLog.RawToPng(path); } catch { continue; }
                    var b = CaptureLog.Preview(path, 64);
                    if (b == null) continue;
                    try { BeginInvoke((Action)(() => { if (IsDisposed) return; pics.Images.Add(t.f, b); t.i.ImageKey = t.f; })); } catch { return; }
                }
            });
        }

        void Attach(bool toPatient)
        {
            if (list.SelectedItems.Count == 0) { MessageBox.Show(this, "Choose a shot in the list first.", Text); return; }
            Patient p = null;
            if (toPatient)
            {
                p = current();
                if (p == null) { MessageBox.Show(this, "Open the patient's file first (the main window), then try again.", Text); return; }
            }
            var chosen = list.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList();
            int already = chosen.Count(f => { var e = CaptureLog.Get(f); return e != null && e.Where != "old-unfiled"; });
            string q = "Put " + chosen.Count + " shot" + (chosen.Count == 1 ? "" : "s") + " into " + (p != null ? p.Name + "'s file" : "the Inbox") + "?"
                     + (already > 0 ? "\n\n" + already + " of them already went into a file, so they will be there twice." : "");
            if (MessageBox.Show(this, q, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            foreach (var f in chosen)
            {
                string path = f;
                try { if (path.EndsWith(".raw16", StringComparison.OrdinalIgnoreCase)) path = CaptureLog.RawToPng(path); }
                catch (Exception ex) { MessageBox.Show(this, "This shot can't be read: " + ex.Message, Text); continue; }
                attach(path, p);
            }
            Fill();
        }
    }
}
