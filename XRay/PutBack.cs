using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>2.99.5: before 2.88, an X-ray another clinic took with KP Dental (saved into the shared KP folder) was moved into
    /// the patient open on this PC. This finds those X-rays so they can go back to the patient they were taken for:
    /// from this app's own log, which names the first patient ("KP saved X-ray … to patient …; moving it …"), and from KP's
    /// records (another clinic's KP login, changed by this app within minutes of being saved, on one of this PC's patients),
    /// where the first patient can only be guessed.</summary>
    public static class PutBack
    {
        public class Row
        {
            public string ImageId = "", NowPid = "", BackPid = "", TakenBy = "", Taken = "", Why = "";
            public bool Sure;          // the first patient comes from the log, not a guess
        }

        static readonly Regex AutoMove = new Regex(@"KP saved X-ray (kp\d+) to patient ([^;\s]+); moving it to the patient open here \(([^)]+)\)", RegexOptions.Compiled);

        /// <summary>The automatic moves the log recorded: the first patient each X-ray was saved to, and where it went last.</summary>
        public static Dictionary<string, Row> FromLog(IEnumerable<string> lines)
        {
            var rows = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines)
            {
                var m = AutoMove.Match(line ?? "");
                if (!m.Success) continue;
                string id = m.Groups[1].Value, from = m.Groups[2].Value, to = m.Groups[3].Value;
                if (from == to) continue;
                string when = line.Length >= 16 ? line.Substring(0, 16) : "";
                Row r;
                if (rows.TryGetValue(id, out r)) { r.NowPid = to; continue; }        // keeps the first patient, follows the latest move
                rows[id] = new Row { ImageId = id, BackPid = from, NowPid = to, Sure = true, Why = "Moved here by this app" + (when != "" ? " on " + when : "") + ", from the patient KP Dental saved it to" };
            }
            return rows;
        }

        static IEnumerable<string> LogLines()
        {
            foreach (var f in new[] { Log.FilePath + ".old", Log.FilePath })
            {
                string[] lines = null;
                try
                {
                    if (!File.Exists(f)) continue;
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var sr = new StreamReader(fs)) lines = sr.ReadToEnd().Split('\n');
                }
                catch (Exception ex) { Log.Write("Put back: could not read " + f, ex); }
                if (lines != null) foreach (var l in lines) yield return l.TrimEnd('\r');
            }
        }

        /// <summary>Every X-ray to offer, those from the log first. Runs on a background thread.</summary>
        public static List<Row> Find(string hereLogin)
        {
            var list = new List<Row>();
            var kp = Store.Lib as KpLibrary;
            if (kp == null) return list;
            hereLogin = (hereLogin ?? "").Trim();
            foreach (var r in FromLog(LogLines()).Values)
            {
                XImage x = null;
                try { x = kp.GetImage(r.ImageId); } catch { }
                if (x == null || x.Hidden || x.PatientId != r.NowPid) continue;       // gone, removed, or moved again since: left alone
                r.TakenBy = x.TakenBy ?? ""; r.Taken = x.Taken ?? "";
                if (hereLogin != "" && string.Equals(r.TakenBy, hereLogin, StringComparison.OrdinalIgnoreCase))
                {
                    r.Sure = false;          // taken with this PC's own login: it may well belong to the patient open here
                    r.Why = "Taken with this PC's KP login, so it may belong here. Moved by this app from the patient KP Dental saved it to";
                }
                list.Add(r);
            }
            try
            {
                foreach (var g in kp.TouchedFromOtherLogins(hereLogin))
                {
                    if (list.Any(r => string.Equals(r.ImageId, g.ImageId, StringComparison.OrdinalIgnoreCase))) continue;
                    XImage x = null;
                    try { x = kp.GetImage(g.ImageId); } catch { }
                    if (x == null || x.Hidden) continue;
                    if (g.Taken == "") g.Taken = x.Taken ?? "";
                    list.Add(g);
                }
            }
            catch (Exception ex) { Log.Write("Put back: KP's records could not be read", ex); }
            return list.OrderByDescending(r => r.Sure).ThenByDescending(r => r.Taken).ToList();
        }

        /// <summary>Moves one X-ray back. False (and why) when it was moved again since the list was made.</summary>
        public static bool Move(Row r, out string why)
        {
            why = "";
            var x = Store.GetImage(r.ImageId);
            if (x == null) { why = "it is gone"; return false; }
            if (x.PatientId != r.NowPid) { why = "it was moved again since"; return false; }
            if (string.IsNullOrEmpty(r.BackPid) || Store.GetPatient(r.BackPid) == null) { why = "no patient chosen for it"; return false; }
            x.PatientId = r.BackPid;
            Store.Update(x);
            Log.Write("Put back: X-ray " + r.ImageId + " moved from patient " + r.NowPid + " back to " + r.BackPid + (r.Sure ? " (from the log)" : " (chosen in the list)"));
            return true;
        }

        /// <summary>Self-test of the log reading (the KP part is in SafetyTest).</summary>
        public static bool LogTest(out string fail)
        {
            fail = "";
            var rows = FromLog(new[] {
                "2026-12-18 10:01:02 [v2.80.0] KP saved X-ray kp12 to patient 45; moving it to the patient open here (67)",
                "2026-12-18 10:01:02 [v2.80.0] Moved KP image 12 from patient 45 to 67",
                "2026-12-18 11:00:00 [v2.80.0] KP saved X-ray kp13 to patient 5; moving it to the patient open here (67)",
                "2026-12-18 11:05:00 [v2.80.0] KP saved X-ray kp13 to patient 67; moving it to the patient open here (70)",
                "2026-12-18 12:00:00 [v2.80.0] something else" });
            Row a, b;
            if (rows.Count != 2 || !rows.TryGetValue("kp12", out a) || !rows.TryGetValue("kp13", out b)) { fail = "found " + rows.Count + " moves"; return false; }
            if (a.BackPid != "45" || a.NowPid != "67" || !a.Sure) { fail = "kp12: back " + a.BackPid + " now " + a.NowPid; return false; }
            if (b.BackPid != "5" || b.NowPid != "70") { fail = "kp13: back " + b.BackPid + " now " + b.NowPid; return false; }
            return true;
        }
    }

    /// <summary>The list: each X-ray with where it is now and where it goes back to. Ticked rows move with one press.</summary>
    public class PutBackForm : Form
    {
        readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = true, HideSelection = false, MultiSelect = false };
        readonly ImageList pics = new ImageList { ImageSize = new Size(56, 56), ColorDepth = ColorDepth.Depth24Bit };
        readonly Label note = new Label { Dock = DockStyle.Top, Height = 64, Padding = new Padding(10, 8, 10, 0) };
        readonly string hereLogin;
        List<PutBack.Row> rows = new List<PutBack.Row>();
        readonly Dictionary<string, string> names = new Dictionary<string, string>();

        public PutBackForm(string thisPcLogin)
        {
            hereLogin = (thisPcLogin ?? "").Trim();
            Text = "X-rays from other clinics on your patients"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            ClientSize = new Size(980, 560); AutoScaleMode = AutoScaleMode.Dpi; MinimizeBox = false; Padding = new Padding(10, 0, 10, 4);
            list.SmallImageList = pics;
            list.Columns.Add("Taken", 170); list.Columns.Add("KP login", 120); list.Columns.Add("Now on", 180); list.Columns.Add("Goes back to", 180); list.Columns.Add("Why", 300);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 54, Padding = new Padding(8) };
            bar.Controls.Add(Theme.Btn("Close", (s, e) => Close(), 100));
            bar.Controls.Add(Theme.Btn("Put back ticked", (s, e) => MoveTicked(), 170, true));
            bar.Controls.Add(Theme.Btn("Choose the patient…", (s, e) => ChooseFor(Selected()), 190));
            bar.Controls.Add(Theme.Btn("Open the X-ray", (s, e) => Open(Selected()), 150));
            note.Text = "Looking for X-rays another clinic took that were put into your patients…";
            list.DoubleClick += (s, e) => ChooseFor(Selected());
            list.ItemCheck += (s, e) =>
            {
                var r = list.Items[e.Index].Tag as PutBack.Row;
                if (e.NewValue == CheckState.Checked && r != null && r.BackPid == "") { e.NewValue = CheckState.Unchecked; BeginInvoke((Action)(() => ChooseFor(list.Items[e.Index]))); }
            };
            Controls.Add(list); Controls.Add(note); Controls.Add(bar);
            Theme.Apply(this);
            Shown += (s, e) => Load_();
        }

        string Name_(string pid)
        {
            if (string.IsNullOrEmpty(pid)) return "— choose —";
            string n; if (names.TryGetValue(pid, out n)) return n;
            var p = Store.GetPatient(pid); n = p != null ? p.Name : "patient " + pid; names[pid] = n; return n;
        }

        void Load_()
        {
            UseWaitCursor = true;
            Task.Run(() =>
            {
                List<PutBack.Row> found; string err = null;
                try { found = PutBack.Find(hereLogin); } catch (Exception ex) { found = new List<PutBack.Row>(); err = ex.Message; Log.Write("Put back list", ex); }
                try { BeginInvoke((Action)(() => { if (!IsDisposed) Fill(found, err); })); } catch { }
            });
        }

        void Fill(List<PutBack.Row> found, string err)
        {
            UseWaitCursor = false;
            rows = found;
            list.BeginUpdate(); list.Items.Clear(); pics.Images.Clear();
            foreach (var r in rows) list.Items.Add(Item(r));
            list.EndUpdate();
            int sure = rows.Count(r => r.Sure);
            note.Text = err != null ? "The list couldn't be made: " + err
                : !(Store.Lib is KpLibrary) ? "This PC keeps its own list of X-rays, not KP Dental's, so nothing was moved here from other clinics."
                : rows.Count == 0 ? "No X-rays from other clinics were found on your patients." + (hereLogin == "" ? " To look in KP Dental's records too, set Settings → Sensor → Taken by on this PC to your KP login." : "")
                : rows.Count + " X-ray" + (rows.Count == 1 ? "" : "s") + " found. Ticked ones go back to the patient KP Dental saved them to (" + sure + " from this app's own record). The others are guesses: check each one, choose the patient, then tick it."
                  + (hereLogin == "" ? " Set Settings → Sensor → Taken by on this PC to your KP login to find more." : "");
            var todo = list.Items.Cast<ListViewItem>().Take(120).ToList();
            Task.Run(() =>
            {
                foreach (var it in todo)
                {
                    Bitmap b = null; string key = null;
                    try { var r = (PutBack.Row)it.Tag; var x = Store.GetImage(r.ImageId); if (x == null) continue; key = r.ImageId; b = CaptureLog.Preview(x.FullPath, 56); } catch { }
                    if (b == null) continue;
                    try { BeginInvoke((Action)(() => { if (IsDisposed) { b.Dispose(); return; } pics.Images.Add(key, b); it.ImageKey = key; })); } catch { return; }
                }
            });
        }

        ListViewItem Item(PutBack.Row r)
        {
            DateTime t; string when = Store.TryDateTime(r.Taken, out t) ? t.ToString("ddd d MMM  " + Settings.TimeFormat) : r.Taken;
            var it = new ListViewItem(new[] { when, r.TakenBy == "" ? "—" : r.TakenBy, Name_(r.NowPid), Name_(r.BackPid), r.Why }) { Tag = r, Checked = r.Sure && r.BackPid != "" };
            if (!r.Sure) it.ForeColor = Theme.Dim;
            return it;
        }

        ListViewItem Selected() { return list.SelectedItems.Count > 0 ? list.SelectedItems[0] : null; }

        void ChooseFor(ListViewItem it)
        {
            if (it == null) { MessageBox.Show(this, "Choose an X-ray in the list first.", Text); return; }
            var r = (PutBack.Row)it.Tag;
            using (var f = new PatientPicker("Put this X-ray back to…"))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Chosen == null) return;
                if (f.Chosen.Id == r.NowPid) { MessageBox.Show(this, "That is the patient it is on now.", Text); return; }
                r.BackPid = f.Chosen.Id; names[f.Chosen.Id] = f.Chosen.Name;
                it.SubItems[3].Text = f.Chosen.Name; it.Checked = true;
            }
        }

        void Open(ListViewItem it)
        {
            if (it == null) { MessageBox.Show(this, "Choose an X-ray in the list first.", Text); return; }
            try { var x = Store.GetImage(((PutBack.Row)it.Tag).ImageId); if (x != null && File.Exists(x.FullPath)) System.Diagnostics.Process.Start(x.FullPath); } catch { }
        }

        void MoveTicked()
        {
            var ticked = list.CheckedItems.Cast<ListViewItem>().Select(i => (PutBack.Row)i.Tag).Where(r => r.BackPid != "").ToList();
            if (ticked.Count == 0) { MessageBox.Show(this, "Tick the X-rays to put back first.", Text); return; }
            if (MessageBox.Show(this, "Move " + ticked.Count + " X-ray" + (ticked.Count == 1 ? "" : "s") + " back to the patient" + (ticked.Count == 1 ? "" : "s") + " shown in \"Goes back to\"? They move in KP Dental too.",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            int done = 0; var skipped = new List<string>();
            UseWaitCursor = true;
            foreach (var r in ticked)
            {
                string why;
                try { if (PutBack.Move(r, out why)) done++; else skipped.Add(Name_(r.NowPid) + ": " + why); }
                catch (Exception ex) { Log.Write("Put back " + r.ImageId, ex); skipped.Add(Name_(r.NowPid) + ": " + ex.Message); }
            }
            UseWaitCursor = false;
            MessageBox.Show(this, done + " X-ray" + (done == 1 ? "" : "s") + " put back." + (skipped.Count > 0 ? "\n\nLeft where they are:\n" + string.Join("\n", skipped.Take(10)) : ""), Text);
            Load_();
        }
    }
}
