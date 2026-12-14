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
                "Ctrl+P prints. Choose 1, 2, 4 or 6 X-rays on a page; the clinic name, address and logo go at the top (set them in Settings).",
                "To print or export several, press Select on the patient's page, tick them, then Print… or Export…." },
            new[] { "Recycle bin",
                "Removed patients and X-rays go to the recycle bin for 30 days. Open it from the patients page (Recycle bin, top right) and press Put back.",
                "After 30 days they leave the bin, but their files are never erased, so a USB backup can still bring them back." },
            new[] { "Backup and restore",
                "Settings → Backup: choose up to three places (USB drive, a shared folder on the clinic network, Google Drive) and Every day or Every week. When it's time and a place can be reached, the backup runs by itself. If it can't be reached, a reminder shows once a day. Once a week the app checks that the backups open (Weekly check).",
                "To bring things back: Settings → Backup → Restore…, choose the backup, then Bring back this patient or Bring back the whole clinic. Only what's missing is added; nothing is overwritten. On a new PC, install Elhattab X-Ray first, then restore the whole clinic.",
                "Keep the backups private and the USB drive away from the clinic PC: they hold patient records." },
            new[] { "Photos and panoramas",
                "At the bottom of a patient's page, under Photos and panoramas, press Add… or drag pictures in from your PC: a panorama from a centre, mouth photos, a referral letter as PDF.",
                "Double-click to view big. Right-click to add a note, change the kind, or remove it from the patient." },
            new[] { "Full-mouth chart",
                "On a patient's page press Chart. Drag an X-ray from the bottom strip onto a tooth and it's named with that tooth. Hold Ctrl while dropping to add a tooth to the ones it already has.",
                "Each tooth shows how many X-rays show it. Click a tooth to see only its X-rays; double-click one to open it. Switch to Baby teeth for children." },
            new[] { "Phone and sharing",
                "In the viewer, Share shows a QR code: scan it with a phone on the clinic Wi-Fi to see or save the X-ray." },
            new[] { "Hataba",
                "Hataba (حطبة) is the assistant. He suggests which teeth an X-ray shows and turns X-rays the right way. Turn him on or off with the button on the left or Ctrl+J.",
                "He learns from the X-rays you name yourself. His settings are in Settings → Hataba.",
                "He has an X-ray book (right-click him → My X-ray book). Draw around findings with the teach pen (G), then Settings → Hataba → Prepare his study session and run it in Google Colab: he comes back with a trained eye that boxes findings for you to confirm with ✓ or ✗." },
            new[] { "Keyboard shortcuts",
                "Press F1 (or ?) anywhere for the full list of shortcuts. Ctrl+F1 opens this help." },
        };

        readonly ListBox list = new ListBox { Dock = DockStyle.Left, Width = 230, IntegralHeight = false, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 34 };
        readonly Label title = new Label { Dock = DockStyle.Top, Height = 44, Font = Theme.Big };
        readonly Label body = new Label { Dock = DockStyle.Fill, Padding = new Padding(2, 6, 10, 0) };

        public HelpForm()
        {
            Text = "Help · Elhattab X-Ray " + Updater.CurrentText; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(860, 560); MinimumSize = new Size(640, 420); Padding = new Padding(14);
            foreach (var t in Topics) list.Items.Add(t[0]);
            list.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                bool sel = (e.State & DrawItemState.Selected) != 0;
                using (var b = new SolidBrush(sel ? Theme.Accent : Theme.Field)) e.Graphics.FillRectangle(b, e.Bounds);
                TextRenderer.DrawText(e.Graphics, list.Items[e.Index].ToString(), sel ? Theme.Bold : Theme.UiFont, new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height), sel ? Color.White : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };
            list.SelectedIndexChanged += (s, e) => Show_(list.SelectedIndex);
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(22, 0, 0, 0) };
            right.Controls.Add(body); right.Controls.Add(title);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
            bar.Controls.Add(Theme.Btn("Close", (s, e) => Close(), 100));
            var rep = Theme.Btn("Report a problem…", (s, e) => ProblemReport.Ask(this)); rep.Glyph = ""; rep.AutoWidth();
            bar.Controls.Add(rep);
            bar.Controls.Add(Theme.Btn("Keyboard shortcuts", (s, e) => Shortcuts.Show(this)));
            Controls.Add(right); Controls.Add(list); Controls.Add(bar);
            Theme.Apply(this);
            list.BackColor = Theme.Field; body.ForeColor = Theme.Text; title.ForeColor = Theme.Text;
            KeyPreview = true; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            list.SelectedIndex = 0;
        }

        void Show_(int i)
        {
            if (i < 0) return;
            title.Text = Topics[i][0];
            body.Text = string.Join("\n\n", Topics[i].Skip(1));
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
                foreach (var f in new[] { Log.FilePath + ".old", Log.FilePath })
                {
                    if (!File.Exists(f)) continue;
                    string text;
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var r = new StreamReader(fs, Encoding.UTF8)) text = r.ReadToEnd();
                    Put(zip, Path.GetFileName(f), scrub(text));
                }
            }
            return path;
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
