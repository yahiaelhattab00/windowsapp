using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Short how-to guides, plus "Report a problem", which saves a report file (the log with patient names
    /// taken out) on the Desktop for the doctor to send to whoever he chooses. Nothing is sent from here.</summary>
    public class HelpForm : Form
    {
        /// <summary>Short lessons, a few steps each, read one step at a time. All in the app, nothing online.</summary>
        public static readonly string[][] Lessons =
        {
            new[] { "first", "Your first X-ray",
                "Search for the patient on the patients page by name, phone or code, and click the patient to open the page.",
                "In the Take an X-ray card, press Choose next to Tooth and pick the tooth. This is optional, but then the X-ray is named and turned the right way by itself.",
                "Take the X-ray with the sensor as usual. It lands on this patient's page in a few seconds.",
                "Double-click the X-ray to open it big. Esc closes it." },
            new[] { "series", "A full-mouth or bitewing series",
                "Open the patient. In the Take an X-ray card, switch Single to Series and pick Bitewings · 2, Bitewings · 4 or Full mouth · 18.",
                "The guide above the boxes shows the next shot: its name and teeth, the teeth lit on a small mouth, and how to hold the sensor.",
                "Take that shot. It fills its box and the guide moves to the next one by itself.",
                "Back and Skip change the order. To retake one, click its box and take it again; the old X-ray stays on the patient's page.",
                "When every box is filled the guide turns green. Press Print the series for a page of the whole set." },
            new[] { "viewer", "Reading an X-ray in the viewer",
                "Scroll to zoom and drag to move. ← and → go to the patient's other X-rays.",
                "The side panel has brightness, contrast, sharpness and filters. Your changes are saved with the X-ray; Reset brings back the original.",
                "Save a look you like under Presets, then use it on any X-ray with one click.",
                "For millimetres, choose the ruler and click two points. Calibrate once on something of known length, like a file.",
                "Press B to put up to 6 X-rays side by side, and ? for every shortcut." },
            new[] { "find", "Finding patients fast",
                "Type in the search box on the patients page: part of a name, a phone number or a code.",
                "Switch Cards to List for a table. Sort by Recent, A–Z, Code or Most X-rays.",
                "Filter shows only patients X-rayed in the last day, week, month or year, or only pinned ones.",
                "Tick Hide patients with no X-rays to keep the page short. Search still finds them.",
                "Right-click a patient and choose Pin to the top for the ones you see often." },
            new[] { "mistakes", "Fixing a mistake",
                "An X-ray on the wrong patient: right-click it and choose Move to another patient….",
                "Changed your mind? Press Undo on the bar that appears, or Ctrl+Z.",
                "Removed patients and X-rays stay in the Recycle bin for 30 days (patients page, top right). Press Put back.",
                "The same patient twice? Find duplicates, next to Recycle bin, merges them, and Undo these merges takes it back." },
            new[] { "print", "Printing and sharing",
                "In the viewer, Ctrl+P prints. Choose 1 to 6 X-rays on a page, portrait or landscape.",
                "For several X-rays, press Select on the patient's page, tick them, then Print… or Export….",
                "Ctrl+S saves as JPEG, PNG, TIFF, DICOM (for other dental programs) or PDF.",
                "Share shows a QR code. A phone on the clinic Wi-Fi scans it to see or save the X-ray." },
            new[] { "backup", "Keeping a backup",
                "Open Settings → Backup. Choose up to three places: a USB drive, a shared folder on the clinic network, and Google Drive.",
                "Pick Every day or Every week. The backup runs by itself when a place can be reached.",
                "Once a week the app checks that each backup opens. A problem shows in red there.",
                "To bring things back, press Restore…, choose the backup, then one patient or the whole clinic. Nothing is overwritten." },
            new[] { "hataba", "Teaching Hataba",
                "Hataba learns from the X-rays you name and the ones you turn by hand. The more you name, the better his suggestions.",
                "When he suggests a turn, press Right or Wrong on the bar above the X-ray.",
                "In the viewer, press G and draw around a finding, then pick what it is. Those outlines are his lessons.",
                "Settings → Hataba → Prepare his study session, then run it in Google Colab. He comes back able to box findings for you to check." },
        };

        public static int LessonsDoneCount(Settings s)
        {
            var done = new HashSet<string>((s == null ? "" : s.LessonsDone ?? "").Split(','));
            return Lessons.Count(l => done.Contains(l[0]));
        }

        static readonly string[][] Topics =
        {
            new[] { "Taking X-rays",
                "Open the patient (search by name, phone or code), then take the X-ray with the sensor as usual. It lands on the patient's page by itself.",
                "Choose the tooth first (Which tooth) and the X-ray is named and turned the right way. For a full set, pick Series in the Take an X-ray card: the guide above the boxes shows the next shot, its teeth on a small mouth and how to hold the sensor; each X-ray fills its box and the guide moves on. Back and Skip change the order, and a click on a box retakes that one.",
                "With no patient open, or Automatic off, new X-rays go to the Inbox." },
            new[] { "The Inbox",
                "X-rays that aren't filed to a patient wait in the Inbox (second button on the left).",
                "Right-click an X-ray and choose File to a patient, or press File all to a patient to file them all at once." },
            new[] { "The viewer",
                "Double-click an X-ray to open it. Scroll to zoom, drag to move, ← → for the patient's other X-rays.",
                "The side panel has brightness, contrast, sharpness, styles and filters. Changes are saved by themselves; Reset brings back the original.",
                "Press ? in the viewer for its keyboard shortcuts." },
            new[] { "Comparing X-rays",
                "Press B in the viewer, or drag thumbnails together, to put up to 6 X-rays side by side, for example before and after a root canal." },
            new[] { "Measuring",
                "In the viewer choose the ruler and click two points. For exact millimetres, measure something of known length once (Calibrate), like a file or the sensor's width." },
            new[] { "Export and print",
                "Ctrl+S in the viewer saves the X-ray as JPEG, PNG, 16-bit TIFF (full quality), DICOM (for other dental programs) or PDF.",
                "Ctrl+P prints. Choose 1 to 6 X-rays on a page, portrait or landscape; the clinic name, address and logo go at the top (set them in Settings).",
                "To print or export several, press Select on the patient's page, tick them, then Print… or Export…." },
            new[] { "Autoclave records",
                "Plug the autoclave's USB flash into this PC, open Autoclave on the left and press Choose folder. Every cycle in the folder is read and saved on this PC, so the whole history stays here without the flash. Each reading adds only the new cycles. Nothing on the flash is changed.",
                "Overview counts the cycles that passed, failed or need a check, and says why. Passed, check means the autoclave wrote Passed but its values are not right, for example no vacuum. Click a number, a column of the chart, a program or a line under What to check to see those cycles.",
                "On Cycles, search by number (1240), by range (1200-1250), by error (E9) or by temperature. Click a cycle for its temperatures, pressures and the record as the autoclave wrote it. PDF and CSV save the cycles on the screen. The saved cycles are in the backup too: on a new PC, choose the folder \"autoclave\" inside the backup to bring them back.",
                "It helps you notice problems. It does not replace the B&D or Helix test, the indicators in the packs or the autoclave's service." },
            new[] { "Recycle bin",
                "Removed patients and X-rays go to the recycle bin for 30 days. Open it from the patients page (Recycle bin, top right) and press Put back.",
                "After 30 days they leave the bin, but their files are never erased, so a USB backup can still bring them back." },
            new[] { "Backup and restore",
                "Settings → Backup: choose up to three places (USB drive, a shared folder on the clinic network, Google Drive) and Every day or Every week. When it's time and a place can be reached, the backup runs by itself. If it can't be reached, a reminder shows once a day. Once a week the app checks that the backups open (Weekly check). Back up now asks whether to update the old backup or make a new save beside it; both copy only what is new.",
                "To bring things back: Settings → Backup → Restore…, choose the backup, then Bring back this patient or Bring back the whole clinic. Only what's missing is added; nothing is overwritten. On a new PC, install Elhattab X-Ray first, then restore the whole clinic.",
                "Keep the backups private and the USB drive away from the clinic PC: they hold patient records." },
            new[] { "Photos and panoramas",
                "At the bottom of a patient's page, under Photos and panoramas, press Add… or drag pictures in from your PC: a panorama from a centre, mouth photos, a referral letter as PDF.",
                "Double-click to view big. Right-click to add a note, change the kind, or remove it from the patient." },
            new[] { "Full-mouth chart",
                "On a patient's page press Chart. Drag an X-ray from the bottom strip onto a tooth and it's named with that tooth. Hold Ctrl while dropping to add a tooth to the ones it already has.",
                "Each tooth shows how many X-rays show it. Click a tooth to see only its X-rays; double-click one to open it. Switch to Baby teeth for children." },
            new[] { "Phone and sharing",
                "In the viewer, Share shows a QR code: scan it with a phone on the clinic Wi-Fi to see or save the X-ray.",
                "Send on WhatsApp (Shift+P) copies the X-ray and opens the patient's chat: press Ctrl+V there, then Send." },
            new[] { "Hataba",
                "Hataba (حطبة) is the assistant. He suggests which teeth an X-ray shows and turns X-rays the right way. Turn him on or off with the button on the left or Ctrl+J.",
                "He learns from the X-rays you name yourself. His settings are in Settings → Hataba.",
                "He stays quiet unless something needs you. Click him for his card: what he kept for you (a gold dot on him means a note), today's X-rays and retakes, how often he's right, Quiz me and Do Not Disturb. 👍 / 👎 on a note teaches him what to show. Drag him onto a spot on the X-ray to measure from there, see earlier X-rays of that tooth, or hear what he marked there. He naps while an X-ray is being taken.",
                "He has an X-ray book (right-click him → My X-ray book). Draw around findings with the teach pen (G), then Settings → Hataba → Prepare his study session and run it in Google Colab: he comes back with a trained eye that boxes findings for you to confirm with ✓ or ✗." },
            new[] { "Keyboard shortcuts",
                "Press F1 (or ?) anywhere for the full list of shortcuts. Ctrl+F1 opens this help." },
        };

        readonly ListBox list = new ListBox { Dock = DockStyle.Left, Width = 250, IntegralHeight = false, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 34 };
        readonly Label title = new Label { Dock = DockStyle.Top, Height = 44, Font = Theme.Big };
        readonly Label body = new Label { Dock = DockStyle.Fill, Padding = new Padding(2, 6, 10, 0) };
        readonly Label stepCap = new Label { Dock = DockStyle.Top, Height = 24, Font = Theme.Caps };
        readonly Panel lessonBar = new Panel { Dock = DockStyle.Bottom, Height = 52, Visible = false };
        readonly Pill backBtn, nextBtn;
        readonly Settings S;
        int lesson = -1, step;
        // list rows: -1 "LESSONS" heading, -2 "HOW-TO" heading, 0.. lessons, 1000.. topics
        readonly List<int> rows = new List<int>();

        HashSet<string> Done { get { return new HashSet<string>((S == null ? "" : S.LessonsDone ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)); } }

        public HelpForm() : this(null, false) { }

        /// <summary>startWithLessons opens on the first lesson not done yet.</summary>
        public HelpForm(Settings s, bool startWithLessons = false)
        {
            S = s;
            Text = "Help · Elhattab X-Ray " + Updater.CurrentText; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(860, 560); MinimumSize = new Size(640, 420); Padding = new Padding(14);
            rows.Add(-1); for (int i = 0; i < Lessons.Length; i++) rows.Add(i);
            rows.Add(-2); for (int i = 0; i < Topics.Length; i++) rows.Add(1000 + i);
            foreach (int r in rows) list.Items.Add(r == -1 ? "LESSONS" : r == -2 ? "HOW-TO" : r < 1000 ? Lessons[r][1] : Topics[r - 1000][0]);
            list.DrawItem += (o, e) =>
            {
                if (e.Index < 0) return;
                int r = rows[e.Index];
                var g = e.Graphics;
                if (r < 0)
                {
                    using (var b = new SolidBrush(Theme.Field)) g.FillRectangle(b, e.Bounds);
                    TextRenderer.DrawText(g, list.Items[e.Index].ToString(), Theme.Caps, new Rectangle(e.Bounds.X + 10, e.Bounds.Y + 8, e.Bounds.Width - 12, e.Bounds.Height - 8), Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                    return;
                }
                bool sel = (e.State & DrawItemState.Selected) != 0;
                using (var b = new SolidBrush(Theme.Field)) g.FillRectangle(b, e.Bounds);
                WinLook.Row(g, e.Bounds, sel, false, Theme.Field);
                int x = e.Bounds.X + 10;
                if (r < 1000)
                {
                    bool done = Done.Contains(Lessons[r][0]);
                    var c = new Rectangle(x, e.Bounds.Y + 8, 18, 18);
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    if (done) using (var b = new SolidBrush(Theme.Green)) g.FillEllipse(b, c);
                    else using (var p = new Pen(sel ? Theme.Text : Theme.Dim, 1.5f)) g.DrawEllipse(p, c);
                    TextRenderer.DrawText(g, done ? "✓" : (r + 1).ToString(), Theme.Small, c, done ? Color.White : sel ? Theme.Text : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    x += 26;
                }
                TextRenderer.DrawText(g, list.Items[e.Index].ToString(), sel ? Theme.Bold : Theme.UiFont, new Rectangle(x, e.Bounds.Y, e.Bounds.Right - x - 2, e.Bounds.Height), sel ? Theme.Text : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            };
            int lastSel = 0;
            list.SelectedIndexChanged += (o, e) =>
            {
                int i = list.SelectedIndex; if (i < 0) return;
                if (rows[i] < 0) { int j = i + (i >= lastSel ? 1 : -1); if (j < 0 || j >= rows.Count || rows[j] < 0) j = i + 1; list.SelectedIndex = Math.Min(rows.Count - 1, j); return; }
                lastSel = i;
                int r = rows[i];
                if (r < 1000) ShowLesson(r, 0); else Show_(r - 1000);
            };
            backBtn = Theme.Btn("‹  Back", (o, e) => ShowLesson(lesson, step - 1), 110);
            nextBtn = Theme.Btn("Next  ›", (o, e) => NextStep(), 150, true);
            lessonBar.Controls.Add(backBtn); lessonBar.Controls.Add(nextBtn);
            lessonBar.Resize += (o, e) => { nextBtn.Location = new Point(0, 8); backBtn.Location = new Point(nextBtn.Right + 8, 8); };
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(22, 0, 0, 0) };
            right.Controls.Add(body); right.Controls.Add(lessonBar); right.Controls.Add(stepCap); right.Controls.Add(title);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
            bar.Controls.Add(Theme.Btn("Close", (o, e) => Close(), 100));
            var rep = Theme.Btn("Report a problem…", (o, e) => ProblemReport.Ask(this)); rep.Glyph = ""; rep.AutoWidth();
            bar.Controls.Add(rep);
            bar.Controls.Add(Theme.Btn("Keyboard shortcuts", (o, e) => Shortcuts.Show(this)));
            Controls.Add(right); Controls.Add(list); Controls.Add(bar);
            Theme.Apply(this);
            list.BackColor = Theme.Field; body.ForeColor = Theme.Text; title.ForeColor = Theme.Text; stepCap.ForeColor = Theme.Orange;
            KeyPreview = true;
            KeyDown += (o, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
                else if (lesson >= 0 && !list.Focused && e.KeyCode == Keys.Right) { NextStep(); e.Handled = true; }
                else if (lesson >= 0 && !list.Focused && e.KeyCode == Keys.Left) { ShowLesson(lesson, step - 1); e.Handled = true; }
            };
            int first = 0;
            if (startWithLessons) { var d = Done; first = Array.FindIndex(Lessons, l => !d.Contains(l[0])); if (first < 0) first = 0; }
            list.SelectedIndex = rows.IndexOf(startWithLessons ? first : 1000);
        }

        void Show_(int i)
        {
            if (i < 0) return;
            lesson = -1; lessonBar.Visible = false; stepCap.Visible = false; body.Font = Theme.UiFont;
            title.Text = Topics[i][0];
            body.Text = string.Join("\n\n", Topics[i].Skip(1));
        }

        void ShowLesson(int l, int st)
        {
            if (l < 0 || l >= Lessons.Length) return;
            int n = Lessons[l].Length - 2;
            lesson = l; step = Math.Max(0, Math.Min(n - 1, st));
            title.Text = Lessons[l][1];
            stepCap.Visible = true; lessonBar.Visible = true; stepCap.ForeColor = Theme.Orange; nextBtn.Enabled = true;
            stepCap.Text = "LESSON " + (l + 1) + " OF " + Lessons.Length + "   ·   STEP " + (step + 1) + " OF " + n + "   " + new string('●', step + 1) + new string('○', n - step - 1);
            body.Font = Theme.F("Segoe UI", 13f);
            body.Text = Lessons[l][step + 2];
            backBtn.Enabled = step > 0;
            bool last = step == n - 1;
            nextBtn.Text = last ? (l < Lessons.Length - 1 ? "Done  ·  next lesson" : "Done  ✓") : "Next  ›";
            nextBtn.AutoWidth(); if (nextBtn.Width < 150) nextBtn.Width = 150;
            nextBtn.Location = new Point(0, 8); backBtn.Location = new Point(nextBtn.Right + 8, 8);
            backBtn.Invalidate(); nextBtn.Invalidate();
        }

        void NextStep()
        {
            if (lesson < 0) return;
            int n = Lessons[lesson].Length - 2;
            if (step < n - 1) { ShowLesson(lesson, step + 1); return; }
            if (S != null)
            {
                var d = Done; d.Add(Lessons[lesson][0]);
                S.LessonsDone = string.Join(",", d); S.Save();
            }
            list.Invalidate();
            if (lesson < Lessons.Length - 1) list.SelectedIndex = rows.IndexOf(lesson + 1);
            else { stepCap.Text = "ALL " + Lessons.Length + " LESSONS DONE"; stepCap.ForeColor = Theme.Green; nextBtn.Enabled = false; }
        }
    }

    /// <summary>Makes a problem report zip on the Desktop: what happened, the version, Windows, and the log with
    /// patient names, long numbers and e-mail addresses taken out. Nothing is uploaded or e-mailed.</summary>
    public static class ProblemReport
    {
        public static void Ask(IWin32Window owner)
        {
            string what;
            using (var f = new Form { Text = "Report a problem", Font = Theme.UiFont, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, ClientSize = new Size(520, 330), AutoScaleMode = AutoScaleMode.Dpi })
            {
                var q = new Label { Text = "What happened? What were you doing just before?", Location = new Point(14, 14), AutoSize = true };
                var box = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Location = new Point(14, 40), Size = new Size(492, 170) };
                var note = new Label { Text = "A report file is saved on your Desktop with this text, the app's version and its log. Patient names, phone numbers and e-mail addresses are taken out. Nothing is sent: you choose who to give the file to.", Location = new Point(14, 218), Size = new Size(492, 56), Font = Theme.Small };
                var ok = Theme.Btn("Save the report", null, 160, true); ok.Location = new Point(240, 280); ok.DialogResult = DialogResult.OK;
                var cancel = Theme.Btn("Cancel", null, 100); cancel.Location = new Point(406, 280); cancel.DialogResult = DialogResult.Cancel;
                f.Controls.AddRange(new Control[] { q, box, note, ok, cancel });
                f.AcceptButton = null; f.CancelButton = cancel;
                Theme.Apply(f); note.ForeColor = Theme.Dim;
                if (f.ShowDialog(owner) != DialogResult.OK) return;
                what = box.Text.Trim();
            }
            try
            {
                var path = Make(what);
                Log.Write("Problem report saved: " + Path.GetFileName(path));
                MessageBox.Show(owner, "The report is saved on your Desktop:\n" + Path.GetFileName(path) + "\n\nNothing was sent. You can attach it to a message to whoever helps you with the app.", "Report a problem");
                try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
            }
            catch (Exception ex) { Log.Write("Problem report failed", ex); MessageBox.Show(owner, "The report couldn't be saved: " + ex.Message, "Report a problem"); }
        }

        public static string Make(string what)
        {
            var scrub = Scrubber();
            var sb = new StringBuilder();
            sb.AppendLine("Elhattab X-Ray problem report");
            sb.AppendLine("Made: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Version: " + Updater.CurrentText);
            sb.AppendLine("Windows: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? " 64-bit" : ""));
            sb.AppendLine("Patients kept in: " + (Store.Lib != null && Store.Lib.IsKp ? "KP Dental" : "Elhattab X-Ray"));
            sb.AppendLine("Screens: " + Screen.AllScreens.Length + ", main " + Screen.PrimaryScreen.Bounds.Width + "x" + Screen.PrimaryScreen.Bounds.Height);
            sb.AppendLine();
            sb.AppendLine("What happened:");
            sb.AppendLine(string.IsNullOrWhiteSpace(what) ? "(not written)" : scrub(what));
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desk) || !Directory.Exists(desk)) desk = Settings.Dir;
            string path = Path.Combine(desk, "Elhattab X-Ray problem report " + DateTime.Now.ToString("yyyy-MM-dd HHmm") + ".zip");
            if (File.Exists(path)) File.Delete(path);
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                Put(zip, "report.txt", sb.ToString());
                foreach (var f in new[] { Log.FilePath + ".old", Log.FilePath, SafeStart.CrashLog })
                {
                    if (!File.Exists(f)) continue;
                    string text;
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var r = new StreamReader(fs, Encoding.UTF8)) text = r.ReadToEnd();
                    Put(zip, Path.GetFileName(f), scrub(text));
                }
                // the sensor: this app's sensor service log, and the end of KP Dental's own sensor log, so the two can be compared
                foreach (var f in new[] { Path.Combine(SensorHost.CaptureDir, "sensor-log.txt.old"), Path.Combine(SensorHost.CaptureDir, "sensor-log.txt") })
                    try { if (File.Exists(f)) Put(zip, Path.GetFileName(f), scrub(Tail(f, 600000))); } catch { }
                try
                {
                    var logs = new List<FileInfo>();
                    var roots = new List<string> { Settings.Current != null ? Settings.Current.KpClientDir : null };
                    if (Settings.Current != null) roots.AddRange(DriverBackup.Folders(Settings.Current));
                    foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r)))
                    {
                        string dir = Path.Combine(root, "sensorConfig", "Sensor");
                        if (Directory.Exists(dir)) foreach (var d in Directory.GetDirectories(dir)) { var fi = new FileInfo(Path.Combine(d, "Detector.log")); if (fi.Exists) logs.Add(fi); }
                    }
                    int i = 0;
                    foreach (var fi in logs.OrderByDescending(x => x.LastWriteTimeUtc).Take(3))
                        Put(zip, "kp-detector-" + (++i) + " " + Path.GetFileName(fi.DirectoryName) + ".log", scrub(Tail(fi.FullName, 400000)));
                }
                catch { }
            }
            return path;
        }

        /// <summary>The last bytes of a log that may be large or still being written.</summary>
        static string Tail(string f, long bytes)
        {
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long keep = Math.Min(fs.Length, bytes);
                fs.Seek(fs.Length - keep, SeekOrigin.Begin);
                var buf = new byte[keep]; int got = 0, n;
                while (got < keep && (n = fs.Read(buf, got, (int)keep - got)) > 0) got += n;
                return Encoding.Default.GetString(buf, 0, got);
            }
        }

        static void Put(ZipArchive zip, string name, string text)
        {
            var e = zip.CreateEntry(name);
            using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(text);
        }

        /// <summary>Takes out every patient's name (also with the spaces or letters written differently), long numbers
        /// (phones, IDs), e-mail addresses and the Windows user name.</summary>
        static Func<string, string> Scrubber()
        {
            var names = new List<string>();
            try
            {
                var all = Store.Patients.ToList();
                try { all.AddRange(Store.RemovedPatients()); } catch { }
                foreach (var p in all)
                {
                    var n = (p.Name ?? "").Trim();
                    if (n.Length < 2) continue;
                    names.Add(n);
                    foreach (var part in n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) if (part.Length >= 3) names.Add(part);
                }
            }
            catch (Exception ex) { Log.Write("Report: patient list unreadable", ex); }
            // common words that are also parts of names stay readable (the full names still go)
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "the", "and", "for", "new", "old", "patient", "patients", "x-ray", "x-rays", "kp", "dental" };
            var parts = names.Where(n => !keep.Contains(n)).Distinct().OrderByDescending(n => n.Length).ToList();
            var regs = new List<Regex>();
            for (int i = 0; i < parts.Count; i += 200)
            {
                var chunk = parts.Skip(i).Take(200).Select(n => Regex.Escape(n).Replace("\\ ", "\\s*"));
                regs.Add(new Regex("(?<![\\p{L}\\p{N}])(" + string.Join("|", chunk) + ")(?![\\p{L}\\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
            }
            var email = new Regex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+");
            var number = new Regex(@"(?<!\d)[\d٠-٩][\d٠-٩ \-]{5,}[\d٠-٩](?!\d)");
            string user = Environment.UserName ?? "";
            return text =>
            {
                if (string.IsNullOrEmpty(text)) return text;
                // keep timestamps (2026-12-12 22:47:00) and versions readable, take out long digit runs
                foreach (var r in regs) text = r.Replace(text, "[patient]");
                text = email.Replace(text, "[email]");
                text = number.Replace(text, m => Regex.IsMatch(m.Value, @"^\d{4}-\d{2}-\d{2}( \d{2})?$") ? m.Value : "[number]");
                if (user.Length >= 3) text = Regex.Replace(text, Regex.Escape(user), "[user]", RegexOptions.IgnoreCase);
                return text;
            };
        }
    }
}
