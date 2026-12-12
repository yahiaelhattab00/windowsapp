using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Scheduled copies to a USB drive (or any folder) that can be brought back: one patient or the whole clinic.
    /// The drive gets a folder "Elhattab X-Ray USB backup" with every X-ray file (copied once, never deleted),
    /// the photos, and a dated list of patients and X-rays for each backup (the newest 60 are kept).</summary>
    public static class UsbBackup
    {
        public const string FolderName = "Elhattab X-Ray USB backup";
        const int KeepSnapshots = 60;
        static int running;
        static System.Threading.Timer timer;
        static DateTime remindedOn = DateTime.MinValue;
        public static string Status = "";
        public static event Action Changed;
        /// <summary>Raised on a background thread with a short message for a tray balloon.</summary>
        public static event Action<string> Notice;
        public static bool Running { get { return running == 1; } }

        public class SnapImage { public XImage X { get; set; } public string File { get; set; } }
        public class Snapshot
        {
            public string Made { get; set; }
            public string Version { get; set; }
            public string Pc { get; set; }
            public string Library { get; set; }
            public List<Patient> Patients { get; set; }
            public List<SnapImage> Images { get; set; }
            public Dictionary<string, List<Photo>> Photos { get; set; }
            public Snapshot() { Patients = new List<Patient>(); Images = new List<SnapImage>(); Photos = new Dictionary<string, List<Photo>>(); }
        }

        public static string Root(string dir) { return string.IsNullOrEmpty(dir) ? "" : Path.Combine(dir, FolderName); }
        static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        static void Say(string s) { Status = s; var c = Changed; if (c != null) try { c(); } catch { } }

        public static bool DriveThere(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try { var r = Path.GetPathRoot(dir); return Directory.Exists(r) && (Directory.Exists(dir) || Directory.Exists(Path.GetDirectoryName(dir.TrimEnd('\\')) ?? r)); } catch { return false; }
        }

        public static bool Due(Settings S)
        {
            if (S == null || S.BackupEvery <= 0 || string.IsNullOrEmpty(S.BackupDir)) return false;
            DateTime last;
            return !Store.TryDateTime(S.BackupLast, out last) || (DateTime.Now - last).TotalHours >= S.BackupEvery * 24 - 1;
        }

        /// <summary>Checks every 10 minutes: backs up when it's time and the drive is plugged in, reminds once a day when it isn't.</summary>
        public static void Start()
        {
            if (timer != null) return;
            timer = new System.Threading.Timer(_ =>
            {
                try
                {
                    var S = Settings.Current;
                    if (!Due(S)) return;
                    if (DriveThere(S.BackupDir)) { RunNow(); return; }
                    if (remindedOn.Date == DateTime.Today) return;
                    remindedOn = DateTime.Today;
                    var n = Notice; if (n != null) n("The USB backup is due. Plug in the backup drive (" + S.BackupDir + ") and it starts by itself.");
                }
                catch (Exception ex) { Log.Write("USB backup check failed", ex); }
            }, null, TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(10));
        }

        public static Task<string> RunNow()
        {
            if (Interlocked.Exchange(ref running, 1) == 1) return Task.FromResult("A backup is already running.");
            Say("Backing up…");
            return Task.Run(() =>
            {
                try { return Run(); }
                catch (Exception ex)
                {
                    Log.Write("USB backup failed", ex);
                    var S = Settings.Current; if (S != null) { S.BackupNote = "Failed " + Store.Now() + ": " + ex.Message; S.Save(); }
                    Say("Failed: " + ex.Message);
                    return "The backup failed: " + ex.Message;
                }
                finally { Interlocked.Exchange(ref running, 0); var c = Changed; if (c != null) try { c(); } catch { } }
            });
        }

        static string Run()
        {
            var S = Settings.Current;
            if (S == null || string.IsNullOrEmpty(S.BackupDir)) return "Choose the backup drive or folder first.";
            if (!DriveThere(S.BackupDir)) { Say("The backup drive isn't plugged in."); return "The backup drive (" + S.BackupDir + ") isn't plugged in."; }
            string root = Root(S.BackupDir);
            Directory.CreateDirectory(Path.Combine(root, "files")); Directory.CreateDirectory(Path.Combine(root, "snapshots"));

            var snap = new Snapshot { Made = Store.Now(), Version = Updater.Current.ToString(), Pc = Environment.MachineName, Library = Store.Lib != null && Store.Lib.IsKp ? "KP Dental" : "Elhattab X-Ray" };
            var live = Store.Patients; foreach (var p in live) p.Removed = false;
            var gone = new List<Patient>(); try { gone = Store.RemovedPatients(); foreach (var p in gone) p.Removed = true; } catch { }
            snap.Patients = live.Concat(gone).ToList();
            int copied = 0, failed = 0; long bytes = 0; string firstError = null;
            var ids = snap.Patients.Select(p => p.Id).Concat(new[] { "" }).Distinct().ToList();
            int done = 0;
            foreach (var pid in ids)
            {
                done++;
                if (done % 50 == 0) Say("Backing up… " + done + " of " + ids.Count + " patients");
                List<XImage> list;
                try { list = Store.ImagesOf(pid, true); } catch (Exception ex) { Log.Write("USB backup: X-rays of " + pid + " unreadable", ex); continue; }
                foreach (var x in list)
                {
                    if (x.PatientId == "filed-to-kp") continue;
                    string rel = Path.Combine("files", Safe(pid == "" ? "inbox" : pid), x.Id + Path.GetExtension(x.File ?? "").ToLowerInvariant());
                    try
                    {
                        var src = new FileInfo(x.FullPath);
                        if (!src.Exists) continue;
                        var to = new FileInfo(Path.Combine(root, rel));
                        if (!to.Exists || to.Length != src.Length)
                        {
                            Directory.CreateDirectory(to.DirectoryName);
                            File.Copy(src.FullName, to.FullName + ".part", true);
                            if (to.Exists) to.Delete();
                            File.Move(to.FullName + ".part", to.FullName);
                            copied++; bytes += src.Length;
                        }
                        snap.Images.Add(new SnapImage { X = x, File = rel });
                    }
                    catch (Exception ex) { failed++; if (firstError == null) { firstError = ex.Message; Log.Write("USB backup: " + rel, ex); } }
                }
                // photos and panoramas
                if (pid == "") continue;
                var photos = Photos.Of(pid);
                if (photos.Count == 0) continue;
                snap.Photos[pid] = photos;
                foreach (var ph in photos)
                    try
                    {
                        var src = new FileInfo(Photos.FullPath(pid, ph));
                        var to = new FileInfo(Path.Combine(root, "photos", Safe(pid), ph.File));
                        if (to.Exists && to.Length == src.Length) continue;
                        Directory.CreateDirectory(to.DirectoryName);
                        File.Copy(src.FullName, to.FullName, true); copied++; bytes += src.Length;
                    }
                    catch (Exception ex) { failed++; if (firstError == null) { firstError = ex.Message; Log.Write("USB backup photo", ex); } }
            }

            string name = "backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json";
            string path = Path.Combine(root, "snapshots", name);
            File.WriteAllText(path + ".part", Js().Serialize(snap));
            File.Move(path + ".part", path);
            var olds = Directory.GetFiles(Path.Combine(root, "snapshots"), "backup-*.json").OrderByDescending(f => f).Skip(KeepSnapshots).ToList();
            foreach (var o in olds) try { File.Delete(o); } catch { }
            try { File.WriteAllText(Path.Combine(root, "READ ME.txt"), "Backup made by Elhattab X-Ray. To bring patients back: Elhattab X-Ray > Settings > USB backup > Restore…\r\nfiles = the X-rays, photos = photos and panoramas, snapshots = the list of patients and X-rays at each backup.\r\nKeep this drive private: it holds patient records.\r\n"); } catch { }

            string note = snap.Patients.Count + " patients, " + snap.Images.Count + " X-rays (" + copied + " new files, " + (bytes / 1048576.0).ToString("0.#") + " MB)";
            if (failed > 0) note += ". " + failed + " couldn't be copied: " + firstError;
            S.BackupLast = Store.Now(); S.BackupNote = note; S.Save();
            Say("Done: " + note);
            Log.Write("USB backup to " + root + ": " + note);
            return failed == 0 ? "Backed up: " + note + "." : "Backed up with problems: " + note;
        }

        static string Safe(string s) { foreach (var c in Path.GetInvalidFileNameChars()) s = (s ?? "").Replace(c, '_'); return s; }

        public static List<string> Snapshots(string dir)
        {
            var d = Path.Combine(Root(dir), "snapshots");
            try { return Directory.Exists(d) ? Directory.GetFiles(d, "backup-*.json").OrderByDescending(f => f).ToList() : new List<string>(); } catch { return new List<string>(); }
        }

        public static Snapshot Read(string file) { return Js().Deserialize<Snapshot>(File.ReadAllText(file)); }

        /// <summary>The backup folder that holds this snapshot file (…\Elhattab X-Ray USB backup).</summary>
        public static string RootOf(string snapshotFile) { return Path.GetDirectoryName(Path.GetDirectoryName(snapshotFile)); }

        /// <summary>Brings one patient back from a backup: finds them here (same record, or same name and phone),
        /// puts them back if removed, adds them if missing, then adds the X-rays and photos this PC doesn't have.
        /// Nothing here is overwritten or deleted.</summary>
        public static string RestorePatient(Snapshot snap, string root, Patient bp, Func<List<Patient>> here)
        {
            var all = here();
            Patient p = all.FirstOrDefault(x => x.Id == bp.Id && Same(x, bp, true));
            if (p == null) p = all.FirstOrDefault(x => Same(x, bp, false));
            bool made = false, back = false;
            if (p == null)
            {
                p = bp.Copy(); p.Removed = false;
                if (!(Store.Lib != null && Store.Lib.IsKp)) { if (all.Any(x => x.Code == p.Code) || string.IsNullOrEmpty(p.Code)) p.Code = Store.NewCode(); }
                else p.Code = "";
                p.Id = Store.Lib != null && Store.Lib.IsKp ? null : p.Id;
                if (all.Any(x => x.Id == p.Id)) p.Id = Guid.NewGuid().ToString("N");
                Store.Lib.SavePatient(p);
                made = true;
            }
            else if (p.Removed) { Store.Lib.SetPatientRemoved(p.Id, false); RecycleBin.Forget(p.Id); back = true; }

            var have = Store.ImagesOf(p.Id, true);
            int added = 0, missing = 0;
            foreach (var si in snap.Images.Where(i => i.X != null && i.X.PatientId == bp.Id))
            {
                var x = si.X;
                if (have.Any(h => h.Id == x.Id || (h.Taken == x.Taken && (h.Teeth ?? "") == (x.Teeth ?? "")))) continue;
                var src = Path.Combine(root, si.File ?? "");
                if (!File.Exists(src)) { missing++; continue; }
                DateTime taken; if (!Store.TryDateTime(x.Taken, out taken)) taken = DateTime.Now;
                Store.Lib.AddImage(src, p.Id, taken, n =>
                {
                    n.Teeth = x.Teeth; n.Rotation = x.Rotation; n.FlipH = x.FlipH; n.Brightness = x.Brightness; n.Contrast = x.Contrast;
                    n.Gamma = x.Gamma; n.Invert = x.Invert; n.Sharpen = x.Sharpen; n.Note = x.Note; n.Hidden = x.Hidden; n.MmPerPixel = x.MmPerPixel;
                    n.Style = x.Style; n.Filter = x.Filter; n.Marks = (x.Marks ?? new List<Mark>()).ToList();
                });
                added++;
            }
            int ph = 0;
            List<Photo> photos;
            if (snap.Photos != null && snap.Photos.TryGetValue(bp.Id, out photos)) ph = Photos.Restore(p.Id, Path.Combine(root, "photos", Safe(bp.Id)), photos);
            string r = bp.Name + ": " + (made ? "added back" : back ? "taken out of the recycle bin" : "already here") + ", " + added + " X-rays brought back" + (ph > 0 ? ", " + ph + " photos" : "");
            if (missing > 0) r += " (" + missing + " X-ray files missing on the drive)";
            return r;
        }

        static bool Same(Patient a, Patient b, bool byId)
        {
            if (byId) return Store.Norm(a.Name).Replace(" ", "") == Store.Norm(b.Name).Replace(" ", "") || (a.Code == b.Code && !string.IsNullOrEmpty(a.Code));
            if (Store.Norm(a.Name).Replace(" ", "") != Store.Norm(b.Name).Replace(" ", "")) return false;
            var pa = new[] { a.Phone1, a.Phone2 }.Select(Store.Digits).Where(d => d.Length >= 7);
            var pb = new[] { b.Phone1, b.Phone2 }.Select(Store.Digits).Where(d => d.Length >= 7).ToList();
            return !pa.Any() || !pb.Any() || pa.Any(pb.Contains);
        }

        /// <summary>X-rays that were in the Inbox at the backup and aren't here any more.</summary>
        public static int RestoreInbox(Snapshot snap, string root)
        {
            var have = Store.ImagesOf("", true);
            int n = 0;
            foreach (var si in snap.Images.Where(i => i.X != null && i.X.PatientId == ""))
            {
                var x = si.X;
                if (have.Any(h => h.Id == x.Id || h.Taken == x.Taken) || Store.GetImage(x.Id) != null) continue;
                var src = Path.Combine(root, si.File ?? ""); if (!File.Exists(src)) continue;
                DateTime taken; if (!Store.TryDateTime(x.Taken, out taken)) taken = DateTime.Now;
                Store.Lib.AddImage(src, "", taken, k => { k.Teeth = x.Teeth; k.Rotation = x.Rotation; k.FlipH = x.FlipH; k.Note = x.Note; });
                n++;
            }
            return n;
        }
    }

    /// <summary>Restore from a USB backup: pick a backup, then one patient or the whole clinic.</summary>
    public class RestoreForm : Form
    {
        readonly ComboBox which = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
        readonly TextBox search = new TextBox { Width = 300 };
        readonly ListView lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true, BorderStyle = BorderStyle.None };
        readonly Label info = new Label { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(0, 6, 0, 0) };
        UsbBackup.Snapshot snap; string root;
        readonly List<string> files;

        public RestoreForm(string dir)
        {
            Text = "Restore from the USB backup"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(820, 600); MinimumSize = new Size(640, 440); Padding = new Padding(14);
            files = UsbBackup.Snapshots(dir);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 84, WrapContents = true };
            top.Controls.Add(new Label { Text = "Backup", AutoSize = true, Margin = new Padding(0, 8, 8, 0) });
            foreach (var f in files) which.Items.Add(Nice(f));
            which.SelectedIndexChanged += (s, e) => Load_(files[which.SelectedIndex]);
            top.Controls.Add(which);
            top.Controls.Add(Theme.Btn("Other backup file…", (s, e) => Browse()));
            top.SetFlowBreak(top.Controls[top.Controls.Count - 1], true);
            top.Controls.Add(new Label { Text = "Find", AutoSize = true, Margin = new Padding(0, 8, 22, 0) });
            search.TextChanged += (s, e) => Fill();
            top.Controls.Add(search);
            lv.Columns.Add("Patient", 260); lv.Columns.Add("Phone", 140); lv.Columns.Add("X-rays", 70); lv.Columns.Add("In the backup as", 200);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
            bar.Controls.Add(Theme.Btn("Close", (s, e) => Close(), 100));
            bar.Controls.Add(Theme.Btn("Bring back the whole clinic", (s, e) => Restore(true)));
            bar.Controls.Add(Theme.Btn("Bring back this patient", (s, e) => Restore(false), 0, true));
            Controls.Add(lv); Controls.Add(info); Controls.Add(top); Controls.Add(bar);
            Theme.Apply(this);
            lv.BackColor = Theme.Field; lv.ForeColor = Theme.Text; info.ForeColor = Theme.Dim;
            info.Text = "Nothing here is overwritten or deleted: a restore only adds back patients and X-rays this PC doesn't have, and takes patients out of the recycle bin.";
            KeyPreview = true; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Shown += (s, e) => { if (files.Count > 0) which.SelectedIndex = 0; else { info.Text = "No backup found on " + dir + ". Choose \"Other backup file…\" to pick one."; } };
        }

        static string Nice(string f)
        {
            var n = Path.GetFileNameWithoutExtension(f).Replace("backup-", "");
            DateTime d;
            return DateTime.TryParseExact(n, "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) ? d.ToString("dddd d MMMM yyyy, HH:mm") : n;
        }

        void Browse()
        {
            using (var d = new OpenFileDialog { Title = "Choose a backup list (in the \"snapshots\" folder of the backup)", Filter = "Elhattab X-Ray backup|backup-*.json|All files|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) Load_(d.FileName);
        }

        void Load_(string file)
        {
            try { Cursor = Cursors.WaitCursor; snap = UsbBackup.Read(file); root = UsbBackup.RootOf(file); Fill(); info.Text = "Backup from " + Nice(file) + " on " + (snap.Pc ?? "a PC") + ": " + snap.Patients.Count + " patients, " + snap.Images.Count + " X-rays."; }
            catch (Exception ex) { Log.Write("Backup unreadable", ex); MessageBox.Show(this, "This backup can't be read: " + ex.Message, "Restore"); }
            finally { Cursor = Cursors.Default; }
        }

        void Fill()
        {
            lv.BeginUpdate(); lv.Items.Clear();
            if (snap != null)
            {
                var q = Store.Norm(search.Text ?? "").Trim(); var qd = Store.Digits(search.Text);
                var counts = snap.Images.Where(i => i.X != null).GroupBy(i => i.X.PatientId).ToDictionary(g => g.Key ?? "", g => g.Count());
                foreach (var p in snap.Patients.OrderBy(p => p.Name))
                {
                    if (q != "" && !Store.Norm(p.Name).Contains(q) && !(qd.Length >= 3 && (Store.Digits(p.Phone1).Contains(qd) || Store.Digits(p.Phone2).Contains(qd)))) continue;
                    int c; counts.TryGetValue(p.Id, out c);
                    lv.Items.Add(new ListViewItem(new[] { p.Name, p.Phone1 ?? "", c.ToString(), p.Removed ? "Removed at the time" : "In the list" }) { Tag = p });
                    if (lv.Items.Count >= 2000) break;
                }
            }
            lv.EndUpdate();
        }

        void Restore(bool all)
        {
            if (snap == null) return;
            var list = all ? snap.Patients.Where(p => !p.Removed).ToList() : lv.SelectedItems.Cast<ListViewItem>().Select(i => (Patient)i.Tag).ToList();
            if (list.Count == 0) { MessageBox.Show(this, "Choose a patient in the list first.", "Restore"); return; }
            if (all && MessageBox.Show(this, "Bring back the whole clinic from this backup?\n\n" + list.Count + " patients are checked. Only what this PC is missing is added: nothing is overwritten or deleted.", "Restore", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            Cursor = Cursors.WaitCursor; Enabled = false;
            var lines = new List<string>(); int fails = 0;
            List<Patient> here = null;
            Func<List<Patient>> herePatients = () =>
            {
                if (here == null) { here = Store.Patients; try { foreach (var r in Store.RemovedPatients()) { r.Removed = true; here.Add(r); } } catch { } }
                return here;
            };
            foreach (var p in list)
            {
                try { lines.Add(UsbBackup.RestorePatient(snap, root, p, herePatients)); here = null; }
                catch (Exception ex) { fails++; Log.Write("Restore of " + p.Id + " failed", ex); lines.Add(p.Name + ": couldn't be brought back (" + ex.Message + ")"); }
                Application.DoEvents();
            }
            int inbox = 0;
            if (all) try { inbox = UsbBackup.RestoreInbox(snap, root); } catch (Exception ex) { Log.Write("Restore of the Inbox failed", ex); }
            Store.RaiseChanged();
            Enabled = true; Cursor = Cursors.Default;
            Log.Write("Restore from " + root + ": " + string.Join(" | ", lines.Take(50)));
            string msg = all ? list.Count + " patients checked" + (fails > 0 ? ", " + fails + " with problems" : "") + (inbox > 0 ? ", " + inbox + " Inbox X-rays brought back" : "") + ".\n\n" + string.Join("\n", lines.Where(l => !l.Contains("already here, 0 X-rays")).Take(15))
                             : string.Join("\n", lines);
            MessageBox.Show(this, msg.Trim(), "Restore");
        }
    }
}
