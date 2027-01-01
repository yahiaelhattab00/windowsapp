using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Settings as a page of cards, laid out like Victor Ray's. Every change is saved straight away.</summary>
    public class SettingsPage : Panel
    {
        readonly Settings S;
        readonly Panel body;
        readonly List<SetCard> cards = new List<SetCard>();
        readonly StatusPill status = new StatusPill { Width = 300 };
        int[][] threeCols;

        // what the main window does when something here changes
        public Action ScreenChanged, ScreenOpen;
        public Action<string> MoveProgram;
        public Action TakeSensor, GiveSensor;
        Label lOwner;
        /// <summary>Who has the sensor now, under Settings → Sensor → Who uses the sensor.</summary>
        public void SetOwner(string t) { if (lOwner != null && lOwner.Text != t) lOwner.Text = t; }
        public Action StyleChanged, ThemeChanged, AutoChanged, ClinicPageChanged, Reconnect, OpenShots, OpenPutBack, CheckUpdates, LookChanged, StudyNow, TeachNow, TurnNow;
        public Action<string, string, string, bool, bool> FoldersChanged;   // old data, old KP folder, old KP data, old mirror, recover

        Label lKpData, lData, lKpFolder, lUsed, lExample, lKpInstall, lCalib;
        Toggle tAuto;

        public SettingsPage(Settings s)
        {
            S = s;
            Dock = DockStyle.Fill; BackColor = Theme.Back; Visible = false;

            var header = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Theme.Back };
            var ver = new Label { Text = "Elhattab X-Ray v" + Updater.CurrentText, AutoSize = true, Font = Theme.Small, ForeColor = Theme.Dim, Location = new Point(2, 4), BackColor = Theme.Back };
            var title = new Label { Text = "Settings", AutoSize = true, Font = Theme.Big, ForeColor = Theme.Text, Location = new Point(0, 22), BackColor = Theme.Back };
            header.Controls.Add(ver); header.Controls.Add(title); header.Controls.Add(status);
            header.Resize += (a, b) => status.Location = new Point(header.Width - status.Width, 8);

            body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Back }; Theme.DarkBars(body);
            body.Resize += (a, b) => Arrange();
            BuildNav();
            Controls.Add(body); Controls.Add(nav); Controls.Add(header);

            try { Build(); }
            catch (Exception ex)
            {
                Log.Write("Settings page could not be built", ex); failed = ex;
                cards.Clear(); body.Controls.Clear(); threeCols = null;
                body.Controls.Add(new Label { Text = "Settings couldn't open. Details are in the log: " + Log.FilePath, AutoSize = true, ForeColor = Theme.Dim, Location = new Point(4, 4) });
            }
            Arrange();
        }

        public void SetStatus(Color c, string t) { status.Set(c, t); }

        SetCard hatabaCard; Exception failed;
        /// <summary>Opens Hataba's settings (from his right-click menu).</summary>
        public void ShowHataba() { ShowTopic("Hataba"); if (hatabaCard != null) hatabaCard.Focus(); }

        // ------------------------------------------------------------------ topics on the left, and a search through every setting
        class Topic { public string Name, Glyph; public string[] Cards; }
        // each topic shows the cards whose titles start with these words; the first one shows everything, as the page always did
        static readonly Topic[] Topics =
        {
            new Topic { Name = "All settings", Glyph = "\uE80A", Cards = new string[0] },
            new Topic { Name = "Patients & X-rays", Glyph = "\uE716", Cards = new[] { "Patients", "Turning", "Case timer" } },
            new Topic { Name = "Sensor", Glyph = "\uE722", Cards = new[] { "Sensor" } },
            new Topic { Name = "Images", Glyph = "\u25D0", Cards = new[] { "Images", "Exported file names" } },
            new Topic { Name = "Appearance", Glyph = "\uE706", Cards = new[] { "Appearance" } },
            new Topic { Name = "Chairside screen", Glyph = "\uE7F4", Cards = new[] { "Chairside" } },
            new Topic { Name = "Hataba", Glyph = "\u2622", Cards = new[] { "Hataba" } },
            new Topic { Name = "Clinic app", Glyph = "\uE71B", Cards = new[] { "Clinic app" } },
            new Topic { Name = "Backup & cloud", Glyph = "\uE753", Cards = new[] { "Backup", "Clinic server" } },
            new Topic { Name = "Reports", Glyph = "\uEA90", Cards = new[] { "Reports" } },
            new Topic { Name = "KP Dental", Glyph = "\uE8AB", Cards = new[] { "Old software" } },
            new Topic { Name = "About", Glyph = "\uE736", Cards = new[] { "About" } },
        };
        Panel nav; Field find; Label nothing; readonly List<NavItem> navItems = new List<NavItem>();
        readonly Timer findTimer = new Timer { Interval = 150 };
        static string topic = "All settings";                   // the topic stays while the app runs (the page is built again when the look changes)

        void BuildNav()
        {
            nav = new Panel { Dock = DockStyle.Left, Width = 236, BackColor = Theme.Back, Padding = new Padding(0, 0, 18, 14) };
            var card = new Card { Dock = DockStyle.Fill, Radius = 22, Padding = new Padding(0) };
            find = new Field("", false) { Placeholder = "Find a setting…" };
            find.Box.AccessibleName = "Find a setting";
            findTimer.Tick += (a, b) => { findTimer.Stop(); Filter(); };
            find.Box.TextChanged += (a, b) => { findTimer.Stop(); findTimer.Start(); };
            find.Box.KeyDown += (a, b) => { if (b.KeyCode == Keys.Escape && find.Box.Text != "") { find.Box.Text = ""; b.SuppressKeyPress = b.Handled = true; } };
            card.Controls.Add(find);
            foreach (var t in Topics)
            {
                var name = t.Name;
                var it = new NavItem(t.Name, t.Glyph) { Chosen = name == topic };
                it.Click += (a, b) => ShowTopic(name);
                navItems.Add(it); card.Controls.Add(it);
            }
            card.Resize += (a, b) =>
            {
                find.SetBounds(12, 14, card.Width - 24, find.Height);
                int y = find.Bottom + 10, h = Math.Max(26, Math.Min(Theme.Z(38), (card.Height - y - 10) / navItems.Count));
                foreach (var it in navItems) { it.SetBounds(8, y, card.Width - 16, h); y += h; }
            };
            nav.Controls.Add(card);
            nothing = new Label { AutoSize = true, Font = Theme.UiFont, ForeColor = Theme.Dim, BackColor = Theme.Back, Location = new Point(6, 10), Visible = false };
            body.Controls.Add(nothing);
            Disposed += (a, b) => findTimer.Dispose();
        }

        /// <summary>Shows one topic of the settings ("Backup & cloud"), or all of them.</summary>
        public void ShowTopic(string name)
        {
            topic = name;
            findTimer.Stop(); if (find.Box.Text != "") { find.Box.Text = ""; findTimer.Stop(); }
            Filter();
        }

        void Filter()
        {
            var words = find.Box.Text.Trim().ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var it in navItems) { it.Chosen = words.Length == 0 && it.Text == topic; it.Invalidate(); }
            foreach (var c in cards) c.Find(words);
            nothing.Text = "No setting matches \u201c" + find.Box.Text.Trim() + "\u201d.";
            try { body.AutoScrollPosition = Point.Empty; } catch { }
            Arrange();
        }

        /// <summary>The cards on show: every card, a topic's cards, or those with something the search found.</summary>
        List<int> Shown()
        {
            var all = Enumerable.Range(0, cards.Count);
            if (find != null && find.Box.Text.Trim() != "") return all.Where(i => cards[i].Found).ToList();
            var t = Topics.FirstOrDefault(x => x.Name == topic);
            if (t == null || t.Cards.Length == 0) return all.ToList();
            return t.Cards.Select(n => cards.FindIndex(c => c.Title.StartsWith(n))).Where(i => i >= 0).ToList();
        }

        /// <summary>Rows whose text takes long to work out (Hataba's report card tests him on every X-ray he learned; lessons and labels
        /// read the whole X-ray list). Built on the window's thread they held up opening the app by 14 to 44 seconds,
        /// so they are worked out in the background when Settings is opened.</summary>
        class SlowText { public Label L; public string Name; public Func<string> Text; }
        readonly List<SlowText> slow = new List<SlowText>();
        Action myDriveFound; static string myDrive;
        int slowBusy; const string Waiting = "Working it out…";
        void Slow(SetCard.Item row, string name, Func<string> text) { row.Desc.Text = Waiting; slow.Add(new SlowText { L = row.Desc, Name = name, Text = text }); }
        void FillSlow()
        {
            if (System.Threading.Interlocked.Exchange(ref slowBusy, 1) == 1) return;
            var th = new System.Threading.Thread(() =>
            {
                try
                {
                    try { myDrive = Brain.MyDrive(); } catch { }
                    BeginInvoke((Action)(() => { if (!IsDisposed && myDriveFound != null) myDriveFound(); }));
                    foreach (var s in slow)
                    {
                        var w = Stopwatch.StartNew(); string t;
                        try { t = s.Text(); } catch (Exception ex) { Log.Write("Settings: " + s.Name + " could not be read", ex); t = "Couldn't be read just now."; }
                        Activity.Max("ms.settings." + s.Name, w.ElapsedMilliseconds);
                        var l = s.L; BeginInvoke((Action)(() => { if (!l.IsDisposed) l.Text = t; }));
                    }
                }
                catch { }                      // the page was closed meanwhile
                finally { System.Threading.Interlocked.Exchange(ref slowBusy, 0); }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "Settings texts" };
            th.Start();
        }

        /// <summary>Called when the page is shown: refreshes things that change elsewhere.</summary>
        public void Refresh_()
        {
            FillSlow();
            if (tAuto != null && tAuto.Checked != S.AutoFile) tAuto.Checked = S.AutoFile;
            UpdateUsed(); UpdateCalib();
            Arrange();
        }

        // ------------------------------------------------------------------ cards
        void Build()
        {
            // ---------- Patients & X-rays
            var folder = Add("Patients & X-rays");
            lKpData = folder.Row("KP Dental's data folder", PathText(S.KpDataDir, "Not used – this app keeps its own list"),
                null, Buttons(Btn("Change…", ChangeKpData), Btn("Open", () => OpenFolder(S.KpDataDir)), Btn("Don't use KP", StopKp))).Desc;
            folder.Items.Last().Note = "Patients, teeth, notes and X-rays are KP's own, so both programs show the same.";
            folder.Row("Recover old KP patients", "Bring back patients KP lost, from KP's own backups. A backup is made first.", null,
                Buttons(Btn("Recover…", () => { if (string.IsNullOrEmpty(S.KpDataDir)) { MessageBox.Show(this, "Choose KP Dental's data folder first.", "Settings"); return; } Folders(true); })));
            folder.Row("KP's tooth chart runs the other way", "Turn on if teeth show on the wrong side in one of the two programs.", Tg(S.KpMirrorTeeth, v => { bool old = S.KpMirrorTeeth; S.KpMirrorTeeth = v; S.Save(); var f = FoldersChanged; if (f != null) f(S.DataDir, S.KpFolder, S.KpDataDir, old, false); }, false));
            lData = folder.Row("This app's folder", PathText(S.DataDir, ""), null, Buttons(Btn("Move…", ChangeData), Btn("Open", () => OpenFolder(S.DataDir)))).Desc;
            folder.Items.Last().Note = "Inbox, measurements, series and display settings (and all X-rays when KP isn't used).";
            folder.Row("The program", PathText(Updater.AppDir, ""), null, Buttons(Btn("Move…", MoveProgramTo)));
            folder.Items.Last().Note = "Moves the program, its settings and Hataba's trainer to another drive. The app closes for a minute and opens again from there.";

            // ---------- Clinic server and cloud copy
            var cs = Add("Clinic server & cloud copy");
            cs.Intro = "One PC keeps the X-rays and shares them with the clinic's other PCs. That same PC sends a private copy to the cloud, so a fire, theft or a dead disk never takes them.";
            cs.Row("Where the X-rays are", "Kept " + ClinicServer.Where(S) + ": " + PathText(ClinicServer.XrayRoot(S), "no folder chosen"));
            cs.Row("Make this PC the clinic server", "Shares this PC's X-ray folder on the clinic network (Windows asks for permission). Then on each other PC choose " + ClinicServer.SharedPath + " as KP Dental's data folder above.", null,
                Buttons(Btn("Share this PC's X-rays…", ShareHere, ""), Btn("Copy the path", () => { try { Clipboard.SetText(ClinicServer.SharedPath); } catch { } }, "")));
            var lCopy = cs.Row("Cloud copy from this PC", CopyText(), Tg(S.CopyOn, v =>
            {
                S.CopyOn = v;
                if (v && S.CopyKind == 0 && string.IsNullOrWhiteSpace(S.CopyDir)) S.CopyDir = Brain.MyDrive() ?? "";
                if (v && S.CopyKind == 0 && string.IsNullOrWhiteSpace(S.CopyDir)) ChooseCopyDir();
                if (v) CloudCopy.RunNow();
                if (lCopyDir != null) lCopyDir.Text = PathText(S.CopyDir, "Not chosen");
            })).Desc;
            cs.Items.Last().Note = "Turn on only on the clinic server, so one PC sends the copy. New and changed X-rays go every 15 minutes; nothing is ever deleted in the cloud. Keys and the clinic secret stay here.";
            CloudCopy.Changed += () => { try { if (IsHandleCreated) BeginInvoke((Action)(() => lCopy.Text = CopyText())); } catch { } };
            var kind = new Segmented("Google Drive or a folder", "Cloudflare R2"); kind.SetQuiet(S.CopyKind == 1 ? 1 : 0); kind.Width = kind.NeededWidth();
            kind.Changed += () => { S.CopyKind = kind.Index; S.Save(); };
            cs.Row("Where the copy goes", "Google Drive: free 15 GB with your Gmail, and you can look at the X-rays at drive.google.com or in the Drive phone app. Cloudflare R2: 10 GB free, private storage only.", null, kind);
            Func<string> copyDirText = () => PathText(S.CopyDir, myDrive != null ? "My Drive (" + myDrive + ") is used when you turn the copy on" : "Install Google Drive for desktop, or choose any folder (OneDrive, a USB disk)");
            lCopyDir = cs.Row("Google Drive folder", copyDirText(), null,
                Buttons(Btn("Choose…", () => ChooseCopyDir(), ""), Btn("Open", () => OpenFolder(string.IsNullOrEmpty(S.CopyDir) ? "" : Path.Combine(S.CopyDir, CloudCopy.FolderName)), ""))).Desc;
            cs.Items.Last().Note = "The copy goes in a folder named \"" + CloudCopy.FolderName + "\". Keep it private: don't share it or make a link to it.";
            Func<string, string, Func<string>, Action<string>, bool, Field> r2Field = (title, hint, get, set, secret) =>
            {
                var f = new Field(get(), false) { Placeholder = hint, Tag = "wide" };
                if (secret) { f.Box.UseSystemPasswordChar = true; f.Box.Enter += (a, b) => { if (f.Box.Text.Contains("•")) f.Box.Text = ""; }; }
                f.Box.Leave += (a, b) =>
                {
                    var t = f.Box.Text.Trim();
                    if (secret) { if (t != "" && !t.Contains("•")) { CloudCopy.SetSecret(t); f.Box.Text = CloudCopy.SecretHint; } }
                    else { set(t); S.Save(); }
                };
                cs.Row(title, null, null, f);
                return f;
            };
            r2Field("R2 account ID", "Cloudflare dashboard → R2 → Account ID (32 letters and numbers)", () => S.R2Account ?? "", v => S.R2Account = v, false);
            r2Field("R2 bucket", "The bucket's name, e.g. elhattab-xrays (keep it private)", () => S.R2Bucket ?? "", v => S.R2Bucket = v, false);
            r2Field("R2 access key ID", "R2 → Manage API tokens → Create token (Object Read & Write, this bucket only)", () => S.R2KeyId ?? "", v => S.R2KeyId = v, false);
            r2Field("R2 secret access key", "Shown once when you create the token; kept encrypted on this PC", () => CloudCopy.SecretHint, v => { }, true);
            cs.Row("", null, null, Buttons(
                Btn("Test the cloud copy", () =>
                {
                    Cursor = Cursors.WaitCursor;
                    System.Threading.Tasks.Task.Run(() => CloudCopy.Test()).ContinueWith(r => BeginInvoke((Action)(() =>
                    {
                        Cursor = Cursors.Default;
                        MessageBox.Show(this, r.Result == null ? "It works: Elhattab X-Ray can write to the cloud copy." : "It doesn't work yet: " + r.Result, "Cloud copy");
                    })));
                }, ""),
                Btn("Copy now", () =>
                {
                    if (!S.CopyOn) { MessageBox.Show(this, "Turn on \"Cloud copy from this PC\" first.", "Cloud copy"); return; }
                    CloudCopy.RunNow(); lCopy.Text = CopyText();
                }, "")));

            // ---------- Backup to up to three places (copies you can bring back)
            var ub = Add("Backup");
            ub.Intro = "Copies every patient, X-ray and photo to up to three places on a schedule: a USB drive, a folder on the clinic network, and Google Drive. You can bring back one patient or the whole clinic from any of them, also onto a new PC. Once a week the app checks that the copies open.";
            Label lUsb = null, lCheck = null;
            var lPlace = new Label[3];
            Func<int, string> placeText = i =>
            {
                string dir = UsbBackup.DirOf(S, i), last = UsbBackup.LastOf(S, i), note = UsbBackup.NoteOf(S, i);
                if (dir == "") return i == 0 ? "Not chosen. Plug in a USB drive and choose it." : i == 1 ? "Not chosen. Choose a shared folder on another PC (\\\\PC\\folder)." : (myDrive != null ? "Not chosen. \"Use My Drive\" puts it in " + myDrive + "." : "Not chosen. Install Google Drive for desktop, then choose My Drive.");
                bool same = UsbBackup.SameDrive(dir, string.IsNullOrWhiteSpace(S.KpDataDir) ? S.DataDir : S.KpDataDir);
                return (same ? "On the same drive as the X-rays, so it is lost too if that drive breaks. Choose another drive.  ·  " : "") + dir + (last == "" ? (note != "" ? "  ·  " + note : "  ·  not backed up yet") : "  ·  last " + last + (note.StartsWith("Failed") || note.StartsWith("Couldn't") ? "  ·  " + note : "")) + (UsbBackup.InICloud(dir) && S.BackupEvery > 0 ? "  ·  each new X-ray is copied about a minute after it is added" : "");
            };
            Func<string> usbText = () =>
            {
                if (UsbBackup.Running) return "Working… " + UsbBackup.Status;
                if (UsbBackup.Places(S).Count == 0) return "Off. Choose at least one place above.";
                if (S.BackupEvery <= 0) return "Off (How often). Back up now still works.";
                var lasts = UsbBackup.Places(S).Select(i => UsbBackup.LastOf(S, i)).Where(t => t != "").ToList();
                return lasts.Count == 0 ? "On. The first backup starts within a few minutes where the place can be reached." : "On. Newest backup " + lasts.Max() + ".";
            };
            Func<string> checkText = () =>
                string.IsNullOrEmpty(S.BackupCheckLast) ? "Not checked yet. It runs once a week after a backup, or press Check now." :
                (S.BackupCheckBad ? "Problem found " : "Checked ") + S.BackupCheckLast + ". " + (S.BackupCheckNote ?? "");
            Action refreshBackup = () =>
            {
                for (int i = 0; i < 3; i++) if (lPlace[i] != null) lPlace[i].Text = placeText(i);
                if (lUsb != null) lUsb.Text = usbText();
                if (lCheck != null) { lCheck.Text = checkText(); lCheck.ForeColor = S.BackupCheckBad ? Theme.Red : Theme.Dim; }
            };
            Action<int, string> setPlace = (i, dir) =>
            {
                if (dir != "" && Path.GetFileName(dir.TrimEnd('\\')) == UsbBackup.FolderName) dir = Path.GetDirectoryName(dir.TrimEnd('\\'));
                for (int k = 0; k < 3; k++)
                    if (k != i && dir != "" && string.Equals(UsbBackup.DirOf(S, k).TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    { MessageBox.Show(this, "That folder is already the " + UsbBackup.PlaceNames[k] + " place. Choose a different one, so the copies are in different places.", "Backup"); return; }
                UsbBackup.SetDir(S, i, dir); if (dir != "" && S.BackupEvery <= 0) S.BackupEvery = 1; S.Save();
                refreshBackup();
            };
            Action<int> choose = i =>
            {
                string[] what = { "Choose the USB drive (or a folder on it).", "Choose a shared folder on another clinic PC (Network → the PC → the folder). Use a PC other than this one.", "Choose your Google Drive folder (usually My Drive, from Google Drive for desktop)." };
                using (var f = new FolderBrowserDialog { Description = what[i] + " A folder named \"" + UsbBackup.FolderName + "\" is made inside it.", SelectedPath = UsbBackup.DirOf(S, i) == "" && i == 2 ? (Brain.MyDrive() ?? "") : UsbBackup.DirOf(S, i) })
                    if (f.ShowDialog(FindForm()) == DialogResult.OK) setPlace(i, f.SelectedPath);
            };
            for (int n = 0; n < 3; n++)
            {
                int i = n;
                var btns = new List<Control> { Btn("Choose…", () => choose(i), "") };
                if (i == 2) btns.Insert(0, Btn("Use My Drive", () =>
                {
                    var md = Brain.MyDrive();
                    if (md == null) { MessageBox.Show(this, "Google Drive for desktop isn't on this PC (no \"My Drive\" folder found). Install it and sign in, or choose a folder.", "Backup"); return; }
                    setPlace(i, md);
                }, ""));
                btns.Add(Btn("Open", () => { var d = UsbBackup.DirOf(S, i); OpenFolder(d == "" ? "" : UsbBackup.Root(d)); }, ""));
                btns.Add(Btn("Stop using", () => { if (UsbBackup.DirOf(S, i) != "" && MessageBox.Show(this, "Stop backing up to " + UsbBackup.DirOf(S, i) + "?\n\nThe copies already there stay.", "Backup", MessageBoxButtons.OKCancel) == DialogResult.OK) setPlace(i, ""); }, ""));
                lPlace[i] = ub.Row(UsbBackup.PlaceNames[i], placeText(i), null, Buttons(btns.ToArray())).Desc;
            }
            myDriveFound = () => { refreshBackup(); if (string.IsNullOrEmpty(S.CopyDir)) lCopyDir.Text = copyDirText(); };
            var every = new Segmented("Off", "Every day", "Every week");
            every.SetQuiet(S.BackupEvery >= 7 ? 2 : S.BackupEvery >= 1 ? 1 : 0); every.Width = every.NeededWidth();
            every.Changed += () => { S.BackupEvery = every.Index == 2 ? 7 : every.Index; S.Save(); refreshBackup(); };
            ub.Row("How often", "When a place can't be reached (drive unplugged, other PC off), a reminder shows once a day.", null, every);
            lUsb = ub.Row("Backups", usbText(), null, Buttons(
                Btn("Back up now", () =>
                {
                    if (UsbBackup.Places(S).Count == 0) choose(0);
                    if (UsbBackup.Places(S).Count == 0) return;
                    // looked up in the background: a network place that is off can take a while to answer
                    System.Threading.Tasks.Task.Run(() => UsbBackup.Running ? null : UsbBackup.Newest(S)).ContinueWith(n => { try { BeginInvoke((Action)(() =>
                    {
                        bool update = false;
                        if (n.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && n.Result != null)
                        {
                            const string upd = "Update the old one", fresh = "Make a new save";
                            string pick = Ask.Choice(FindForm(), "Backup", "There is already a backup from " + n.Result.Value.ToString("d MMM yyyy, " + Settings.TimeFormat) + ".", new[] { upd, fresh });
                            if (pick == null) return;
                            update = pick == upd;
                        }
                        var t = UsbBackup.RunNow(null, update); refreshBackup();
                        t.ContinueWith(r => { try { BeginInvoke((Action)(() => { refreshBackup(); MessageBox.Show(this, r.Result, "Backup"); })); } catch { } });
                    })); } catch { } });
                }, ""),
                Btn("Restore…", () => RestoreFrom(), ""))).Desc;
            Func<string> getText = () => UsbBackup.Places(S).Any(i => UsbBackup.InICloud(UsbBackup.DirOf(S, i))) ? "Not needed here: this PC sends the X-rays to iCloud." : S.ICloudGetOff ? "Off on this PC." : ICloudGet.Status == "" ? "On. Looks every 5 minutes for the clinic's backup in this PC's iCloud Drive." : ICloudGet.Status;
            Label lGet = null;
            lGet = ub.Row("The clinic's X-rays from iCloud", getText(), Tg(!S.ICloudGetOff, v => { S.ICloudGetOff = !v; ICloudGet.RunNow(); if (lGet != null) lGet.Text = getText(); }), Buttons(
                Btn("Open…", () =>
                {
                    string at = UsbBackup.ICloudBackup();
                    if (at == null || UsbBackup.Snapshots(at).Count == 0) { MessageBox.Show(this, "No finished backup was found in iCloud Drive on this PC. Check that iCloud for Windows is signed in with iCloud Drive on, and that the clinic PC backs up to iCloud.", "iCloud"); return; }
                    using (var rf = new RestoreForm(at, true)) rf.ShowDialog(FindForm());
                }, ""))).Desc;
            ub.Items.Last().Note = "For a PC outside the clinic that is signed in to the same iCloud: new X-rays come down by themselves while Elhattab X-Ray is open. Nothing in iCloud changes. When this PC is linked to the clinic app, a turn, brightness, teeth, note or drawing you change here on an X-ray the clinic has is sent to the clinic PC.";
            ICloudGet.Changed += () => { try { if (IsHandleCreated) BeginInvoke((Action)(() => lGet.Text = getText())); } catch { } };
            lCheck = ub.Row("Weekly check", checkText(), null, Buttons(
                Btn("Check now", () =>
                {
                    if (UsbBackup.Places(S).Count == 0) { MessageBox.Show(this, "Choose a backup place first.", "Backup"); return; }
                    var t = UsbBackup.CheckNow(); refreshBackup();
                    t.ContinueWith(r => { try { BeginInvoke((Action)(() => { refreshBackup(); MessageBox.Show(this, r.Result, "Backup check"); })); } catch { } });
                }, ""))).Desc;
            lCheck.ForeColor = S.BackupCheckBad ? Theme.Red : Theme.Dim;
            ub.Items.Last().Note = "Only new or changed files are copied, so later backups are quick. Back up now asks whether to update the old backup or make a new save beside it. Nothing is deleted from the backups. They hold patient records, so keep them private. On a new PC: install Elhattab X-Ray, then Settings → Backup → Restore… → Bring back the whole clinic.";
            UsbBackup.Changed += () => { try { if (IsHandleCreated) BeginInvoke(refreshBackup); } catch { } };

            // ---------- Clinic app (patients in step with app.elhattab.online)
            var ca = Add("Clinic app");
            ca.Intro = "Patients are kept in step with the clinic app: the same patient is matched by name and phone, details follow the newest edit, and a tick shows on each patient that is in both. Link one PC only, the one that keeps KP Dental's data.";
            var lClinic = ca.Row("Patients with the clinic app", ClinicText()).Desc;
            ClinicSync.Changed += () => { try { if (IsHandleCreated) BeginInvoke((Action)(() => lClinic.Text = ClinicText())); } catch { } };
            ca.Row("Clinic app inside this window", "A Clinic app button on the left opens the whole clinic website here: schedule, patients, money, stock, messages and reports. Everyone signs in with their own name, as on the website. Off takes the button away and nothing of it runs.", Tg(S.ClinicPage, v => { S.ClinicPage = v; var a = ClinicPageChanged; if (a != null) a(); }));
            var codeBox = new Field("", false) { Placeholder = "6-digit code from the clinic app (Elhattab X-Ray screen)", Tag = "wide" };
            ca.Row("Link this PC", "In the clinic app, open Elhattab X-Ray and press \"Make a link code\". Type the code here. No password is kept on this PC.", null, codeBox);
            ca.Row("", null, null, Buttons(
                Btn("Link", () =>
                {
                    string code = codeBox.Box.Text; Cursor = Cursors.WaitCursor;
                    System.Threading.Tasks.Task.Run(() => { try { return ClinicSync.Link(code); } catch (Exception ex) { return "The clinic app can't be reached: " + ex.Message; } }).ContinueWith(r => BeginInvoke((Action)(() =>
                    {
                        Cursor = Cursors.Default; lClinic.Text = ClinicText();
                        if (r.Result == null) { codeBox.Box.Text = ""; MessageBox.Show(this, "Linked. Patients start syncing now; the first sync can take a few minutes.", "Clinic app"); }
                        else MessageBox.Show(this, r.Result, "Clinic app");
                    })));
                }, ""),
                Btn("Sync now", () =>
                {
                    if (!ClinicSync.Linked) { MessageBox.Show(this, "Link this PC with a code from the clinic app first.", "Clinic app"); return; }
                    ClinicSync.RunNow(); lClinic.Text = ClinicText();
                }, ""),
                Btn("Unlink", () =>
                {
                    if (!ClinicSync.Linked) return;
                    if (MessageBox.Show(this, "Stop keeping patients in step with the clinic app on this PC? Nothing is removed from either app.", "Clinic app", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                    ClinicSync.Unlink(); lClinic.Text = ClinicText();
                }, "")));
            ca.Items.Last().Note = "Removing a patient here removes it in the clinic app too, and putting it back here puts it back there. Private notes stay in each app.";
            var pc = new Segmented("Last 3 months", "Last 12 months", "All", "Off");
            pc.SetQuiet(S.PhoneCopies == 1 ? 0 : S.PhoneCopies == 2 ? 2 : S.PhoneCopies == 3 ? 3 : 1); pc.Width = pc.NeededWidth();
            var lPhone = ca.Row("Online copies", PhoneCopy.Text(), null, pc).Desc;
            pc.Changed += () => { S.PhoneCopies = pc.Index == 0 ? 1 : pc.Index == 2 ? 2 : pc.Index == 3 ? 3 : 0; S.Save(); lPhone.Text = PhoneCopy.Text(); if (ClinicSync.Linked) PhoneCopy.RunNow(); };
            PhoneCopy.Changed += () => { try { if (IsHandleCreated) BeginInvoke((Action)(() => lPhone.Text = PhoneCopy.Text())); } catch { } };
            ca.Items.Last().Note = "Full-size, high-quality copies of the X-rays go to the clinic app's private storage, so staff can sign in on a phone or another PC, look at them (read only) and send the patient a private WhatsApp link. The first time takes a few days; the newest go first. The originals stay on this PC. Removed X-rays and X-rays outside the range are taken off the clinic app too.";
            var lHw = ca.Row("This PC in the clinic app", "Reading this PC's network cards and serial…").Desc;
            System.Threading.Tasks.Task.Run(() => ClinicSync.HwText()).ContinueWith(r => { try { if (IsHandleCreated) BeginInvoke((Action)(() => lHw.Text = r.Result)); } catch { } });

            Program.Step("set.places");
            // ---------- Orientation
            var ori = Add("Turning new X-rays");
            ori.Row("Auto-rotate new X-rays", "Turn each new X-ray by where the tooth is: upper, lower or bitewing.", Tg(S.AutoRotate, v => S.AutoRotate = v));
            ori.Row("Upper teeth", null, null, Rot(S.RotateUpper, v => S.RotateUpper = v));
            ori.Row("Lower teeth", null, null, Rot(S.RotateLower, v => S.RotateLower = v));
            ori.Row("Bitewings", null, null, Rot(S.RotateBitewing, v => S.RotateBitewing = v));
            ori.Row("Mirror the patient's left side", "Flip X-rays of teeth on the patient's left.", Tg(S.MirrorLeft, v => S.MirrorLeft = v));
            lCalib = ori.Row("Measuring", "", null, Buttons(Btn("Reset calibration", () => { S.MmPerPixel = 0; S.Save(); UpdateCalib(); Arrange(); }))).Desc;
            UpdateCalib();

            // ---------- Sensor
            var sen = Add("Sensor");
            var tDirect = Tg(S.DirectSensor, v => S.DirectSensor = v, false);
            tDirect.Changed += () => { S.Save(); MessageBox.Show(this, "Close and open Elhattab X-Ray for this to take effect.", "Sensor"); };
            lDriver = sen.Row("Sensor driver", "Checking…", null, Buttons(Btn("Check now", () => CheckDriver(true), ""), Btn("Back up now", BackupDriver, ""), Btn("Restore…", RestoreDriver, ""))).Desc;
            CheckDriver(false);
            sen.Row("Show capture progress", "With a patient open, a small window says when an X-ray is being taken, then a loading screen shows it until it is in the patient's file, or tells you if it failed.", Tg(S.CaptureProgress, v => S.CaptureProgress = v));
            sen.Row("Big loading screen", "On: a large card in the middle of the screen once the picture arrives. Off: a small strip at the bottom.", Tg(!S.CaptureSmall, v => S.CaptureSmall = !v));
            sen.Row("Sensor shots", "Every picture the sensor sent in the last 60 days, kept even if it never reached a patient. Put any of them into the open patient or the Inbox.", null, Buttons(Btn("Open…", () => { var o = OpenShots; if (o != null) o(); }, "")));
            sen.Row("X-rays from other clinics", "Before version 2.88, an X-ray another clinic took with KP Dental could land in the patient open on this PC. This lists them so they can go back to the patient they were taken for.", null, Buttons(Btn("Open the list…", () => { var o = OpenPutBack; if (o != null) o(); }, "")));
            sen.Row("Your sensor", "KP K-Sensor (iRay), through KP's driver files", null, Buttons(Btn("Reconnect", () => { var r = Reconnect; if (r != null) r(); }, "")));
            lOwner = sen.Row("Who uses the sensor", "Checking…", null, Buttons(
                Btn("Use it here", () => { var a = TakeSensor; if (a != null) a(); }, ""),
                Btn("Give it back to KP Dental", () => { var a = GiveSensor; if (a != null) a(); }, ""))).Desc;
            sen.Row("Use the sensor directly", "Always ready: KP Dental doesn't need to be open. Uses KP's driver files, so keep KP installed.", tDirect);
            tAuto = Tg(S.AutoFile, v => { S.AutoFile = v; var a = AutoChanged; if (a != null) a(); });
            sen.Row("Automatic mode", "While a patient's file is open, each new X-ray goes straight into that patient. When off it goes to the Inbox.", tAuto);
            // 2.89: who took each X-ray, like KP Dental's logins
            Program.Step("set.logins");
            var fBy = new Field(S.TakenBy ?? "", false) { Placeholder = "Automatic: " + Store.TakenByAuto(), Tag = "wide" };
            fBy.Box.TextChanged += (a, b) => { S.TakenBy = fBy.Box.Text.Trim(); S.SaveSoon(); };
            const string takenBy = "Each X-ray shows who took it. KP Dental's X-rays show the KP login that took them. X-rays this app takes on this PC show this name. Leave it empty to use the KP login last seen taking X-rays on this PC.";
            var picks = Buttons(Btn("Automatic", () => fBy.Box.Text = "", "\uE895"));
            // KP's logins are read from its whole X-ray list, which took 3 to 5 seconds of opening the app
            Slow(sen.Row("Taken by on this PC", "", null, fBy), "logins", () =>
            {
                var kpl = Store.Lib as KpLibrary; var logins = kpl != null ? kpl.KnownLogins() : new List<string>();
                if (logins.Count == 0) return takenBy;
                BeginInvoke((Action)(() =>
                {
                    if (picks.IsDisposed || picks.Controls.Count > 1) return;
                    int at = 0;
                    foreach (var n in logins.Take(4)) { var name = n; var b = Btn(name, () => fBy.Box.Text = name, "\uE77B"); picks.Controls.Add(b); picks.Controls.SetChildIndex(b, at++); }
                }));
                return takenBy + " KP Dental's logins: " + string.Join(", ", logins) + ".";
            });
            sen.Row("", null, null, picks);
            sen.Row("Negative X-rays", "Turn on if X-rays from the sensor come out as negatives.", Tg(!S.SensorInvert, v => S.SensorInvert = !v));
            sen.Row("Come to the front", "Bring this window forward when an X-ray arrives.", Tg(S.BringToFront, v => S.BringToFront = v));
            var life = new Field(S.SensorLife.ToString(), false) { Width = 110 };
            life.Box.TextAlign = HorizontalAlignment.Right;
            life.Box.Leave += (a, b) => { int n; if (int.TryParse(life.Box.Text.Replace(",", "").Trim(), out n) && n > 0) { S.SensorLife = n; S.Save(); } life.Box.Text = S.SensorLife.ToString(); UpdateUsed(); };
            lUsed = sen.Row("Sensor life", "", life).Desc;
            UpdateUsed();

            // ---------- Images
            var im = Add("Images");
            var sharp = new Segmented("0", "1", "2", "3", "4", "5");
            sharp.SetQuiet(Math.Max(0, Math.Min(5, S.Sharpen)));
            sharp.Changed += () => { S.Sharpen = sharp.Index; Enhance.Extra = S.Sharpen; S.Save(); var c = StyleChanged; if (c != null) c(); };
            im.Row("Sharpening", "Extra sharpening on every X-ray, on top of the style. Display only: the X-ray file is never changed.", null, sharp);
            var ldMode = new Segmented("Auto", "Every X-ray", "Off");
            ldMode.SetQuiet(Math.Max(0, Math.Min(2, S.LowDoseMode)));
            ldMode.Changed += () => { S.LowDoseMode = ldMode.Index; S.Save(); var c = StyleChanged; if (c != null) c(); };
            im.Row("Low dose", "Lets you use a shorter timer: the extra grain of a short exposure is cleaned before HD or any look is made, so edges, canals and files stay sharp. Auto cleans only X-rays that came out grainier than your target. O in the viewer turns it on or off for one X-ray. The dose itself is set on the X-ray unit's timer. Display only: the file is never changed.", null, ldMode);
            var ldStr = new Segmented("Light", "Normal", "Strong");
            ldStr.SetQuiet(Math.Max(0, Math.Min(2, S.LowDoseStrength)));
            ldStr.Changed += () => { S.LowDoseStrength = ldStr.Index; S.Save(); var c = StyleChanged; if (c != null) c(); };
            im.Row("Low dose strength", "Normal: a half-dose X-ray comes out as clean as a full one. Strong for a quarter dose; below a quarter, fine files start to blur.", null, ldStr);
            Label lTarget = null;
            Func<string> targetText = () => S.LowDoseTarget > 0
                ? "Your target is " + S.LowDoseTarget.ToString("0") + ". Every X-ray shows its exposure against it, and how much shorter the timer could be."
                : "Not set: X-rays are compared with this PC's usual" + (LowDose.Usual() > 0 ? " (" + LowDose.Usual().ToString("0") + ")" : "") + ". In the viewer, right-click an X-ray whose quality is just enough → Low dose → make it my target.";
            lTarget = im.Row("Exposure target", targetText(), null, Buttons(Btn("Forget my target", () => { S.LowDoseTarget = 0; S.Save(); if (lTarget != null) lTarget.Text = targetText(); var c = StyleChanged; if (c != null) c(); }))).Desc;
            var style = new Segmented("Soft", "Natural", "Crisp", "Original", "HD");
            style.SetQuiet(Math.Max(0, Math.Min(4, S.DefaultStyle)));
            style.Changed += () => { S.DefaultStyle = style.Index; Settings.DefaultStyleNow = S.DefaultStyle; S.Save(); var c = StyleChanged; if (c != null) c(); };
            im.Row("Default style for X-rays", "HD (the default) is exactly KP Dental's HD view, made by KP's own picture library. Natural is matched to Victor Ray: the sensor's blur partly undone and each size of detail lifted. Soft is smoother, Crisp sharper. Original is the file with no processing. Display only: the file is never changed.", null, style);
            Label lFaint = null;
            lFaint = im.Row("Faint X-rays", "X-rays saved before version 2.53.0 looked almost white in Windows and KP Dental (this app stretched them only on screen). They are made clear automatically; each old file is kept first.", null,
                Buttons(Btn("Fix now", () => FaintRun(lFaint, false), ""), Btn("Put old files back", () => FaintRun(lFaint, true), ""), Btn("Open old files", () => { System.IO.Directory.CreateDirectory(Levels.BackupDir); OpenFolder(Levels.BackupDir); }, ""))).Desc;
            var zs = new Segmented(ZoomFeel.Names);
            zs.SetQuiet(Math.Max(0, Math.Min(2, S.ZoomSpeed)));
            zs.Changed += () => { S.ZoomSpeed = zs.Index; S.Save(); };
            im.Row("Zoom speed", "How far the mouse wheel, a trackpad and the + / − keys zoom an X-ray each time. Gentle is the default; Fast is how it zoomed before 2.66.0.", null, zs);
            im.Row("Open new X-rays right away", "Show each X-ray in the viewer as soon as it is saved.", Tg(S.ShowNewBig, v => S.ShowNewBig = v));
            im.Row("Several in a row by default", "When you open a patient, keep the tooth for each X-ray until you change it.", Tg(S.SeveralByDefault, v => S.SeveralByDefault = v));
            im.Row("Sounds", "A tone when the sensor is ready and when an X-ray is saved.", Tg(S.Sounds, v => S.Sounds = v));

            // ---------- file names
            var fn = Add("Exported file names");
            var chips = new FlowLayoutPanel { AutoSize = false, WrapContents = true, BackColor = Theme.Panel, Margin = new Padding(0) };
            var parts = S.NameParts.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().ToLowerInvariant()).ToList();
            foreach (var p in new[] { "Name", "Date", "Time", "Teeth" })
            {
                var c = new Chip(p) { Checked = parts.Contains(p.ToLowerInvariant()) };
                c.Changed += () =>
                {
                    S.NameParts = string.Join(",", chips.Controls.OfType<Chip>().Where(k => k.Checked).Select(k => k.Text.ToLowerInvariant()));
                    S.Save(); lExample.Text = "Example:  " + Settings.FileName(S, "125", "Sample Patient", DateTime.Now, "16 17") + ".jpg";
                };
                chips.Controls.Add(c);
            }
            fn.Row("Parts of the name", "Used when you export or save an X-ray as a picture.", null, chips);
            lExample = fn.Row("", "Example:  " + Settings.FileName(S, "125", "Sample Patient", DateTime.Now, "16 17") + ".jpg").Desc;
            lExample.Font = Theme.F("Consolas", 9f);

            // ---------- Old software
            var old = Add("Old software (KP Dental)");
            lKpInstall = old.Row("Installation", File.Exists(S.KpExe) ? S.KpExe : "Not found").Desc;
            lKpInstall.Font = Theme.F("Consolas", 9f);
            old.Row("Start KP Dental if it is closed", "Only used when the sensor isn't driven directly by this app.", Tg(S.StartKpIfClosed, v => S.StartKpIfClosed = v));
            lKpFolder = old.Row("KP Dental folder", PathText(S.KpFolder, "Not watched"), null, Buttons(Btn("Change…", ChangeKpFolder))).Desc;
            old.Items.Last().Note = "New X-rays KP saves anywhere in here are picked up too. KP's own files are never changed.";

            // ---------- Reports
            var rep = Add("Reports");
            rep.Intro = "The top of printed X-rays.";
            var fClinic = new Field(S.ClinicName, false) { Placeholder = "For example: Elhattab Dental Clinic", Tag = "wide" };
            fClinic.Box.TextChanged += (a, b) => { S.ClinicName = fClinic.Box.Text; S.SaveSoon(); };
            rep.Row("Clinic name", null, null, fClinic);
            var fDoc = new Field(S.Dentist, false) { Placeholder = "For example: Dr. Yahia Elhattab", Tag = "wide" };
            fDoc.Box.TextChanged += (a, b) => { S.Dentist = fDoc.Box.Text; S.SaveSoon(); };
            rep.Row("Dentist", null, null, fDoc);
            var fAddr = new Field(S.ClinicAddress, true) { Placeholder = "One item per line", Tag = "wide" };
            fAddr.Box.TextChanged += (a, b) => { S.ClinicAddress = fAddr.Box.Text; S.SaveSoon(); };
            rep.Row("Address, phone…", null, null, fAddr);
            var logo = new PictureBox { Size = new Size(84, 84), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Field, Margin = new Padding(0, 0, 12, 0) };
            ShowLogo(logo);
            rep.Row("Logo", null, null, Buttons(logo, Btn("Choose…", () => ChooseLogo(logo), ""), Btn("Remove", () => { S.Logo = ""; S.Save(); ShowLogo(logo); }, "")));

            // ---------- Appearance
            var ap = Add("Appearance");
            var theme = new Segmented("Dark", "Light", "System");
            theme.SetQuiet(S.ThemeMode == 1 ? 0 : S.ThemeMode == 2 ? 2 : 1);
            theme.Changed += () => { S.ThemeMode = theme.Index == 0 ? 1 : theme.Index == 2 ? 2 : 0; S.Save(); var t = ThemeChanged; if (t != null) BeginInvoke(t); };
            ap.Row("Theme", null, theme);
            ap.Row("Hints", "Shows each button's name under its icon. Point at any button for a longer explanation.", Tg(S.ShowHints, v => { S.ShowHints = v; var t = ThemeChanged; if (t != null) BeginInvoke(t); }));
            var sws = new ThemeSwatch[Theme.PaletteNames.Length];
            for (int i = 0; i < sws.Length; i++)
            {
                var sw = sws[i] = new ThemeSwatch(i) { Chosen = S.Palette == i };
                sw.Click += (a, b) =>
                {
                    if (S.Palette == sw.Palette) return;
                    S.Palette = sw.Palette; S.Save();
                    foreach (var o in sws) { o.Chosen = o == sw; o.Invalidate(); }
                    var t = ThemeChanged; if (t != null) BeginInvoke(t);
                };
            }
            ap.Row("Colours", "Elhattab is your clinic's green and gold. Indigo and Clinic blue are new looks; each works in light and dark.", null, Buttons(sws));
            var size = new Segmented(Theme.ZoomNames);
            size.SetQuiet(Math.Max(0, Array.IndexOf(Theme.ZoomSteps, S.UiZoom == 0 ? 100 : S.UiZoom)));
            size.Changed += () => { S.UiZoom = Theme.ZoomSteps[size.Index]; S.Save(); var t = ThemeChanged; if (t != null) BeginInvoke(t); };
            ap.Row("UI size", "Makes the text and the boxes of this window bigger or smaller. Prints and the patient screen stay the same.", size);
            var light = new Segmented("Auto", "On", "Off");
            light.SetQuiet(Math.Max(0, Math.Min(2, S.LightMode)));
            light.Changed += () => { S.LightMode = light.Index; S.Save(); };
            ap.Row("Light mode for slower PCs", "Hataba moves and redraws less and thinks on the processor, his study runs slowly and later, fire and screen cleaning stay off, and the clinic sync, cloud copy and backups start a minute after the window. X-rays and the sensor work the same. Auto turns it on by itself on a slower PC. " + Light.PcLine + (Light.On ? " It is on now." : " It is off now.") + " Changes take full effect at the next start.", null, light);
            var clock = new Segmented("12-hour (AM/PM)", "24-hour");
            clock.SetQuiet(S.Clock24 ? 1 : 0);
            var lNow = ap.Row("Time", "It's " + DateTime.Now.ToString(Settings.TimeFormat) + " now", clock).Desc;
            clock.Changed += () => { S.Clock24 = clock.Index == 1; Settings.Clock24Now = S.Clock24; S.Save(); lNow.Text = "It's " + DateTime.Now.ToString(Settings.TimeFormat) + " now"; var l = LookChanged; if (l != null) l(); };
            // keep the time live (it used to show the time the page was opened)
            var tNow = new Timer { Interval = 5000 };
            tNow.Tick += (a, b) => { string t = "It's " + DateTime.Now.ToString(Settings.TimeFormat) + " now"; if (lNow.Text != t) lNow.Text = t; };
            tNow.Start();
            Disposed += (a, b) => tNow.Dispose();

            // ---------- About
            var ab = Add("About");
            ab.Row("Version", "Elhattab X-Ray v" + Updater.CurrentText + " · updates install by themselves when the PC is free, or at the next start");
            ab.Row("Settings and logs", Settings.Dir);
            ab.Row("Activity log", "Counts what is used on this PC and what goes wrong (no patient names, phones or X-rays) and sends it to the clinic app about once an hour, so Claude can suggest fixes and updates." + (Activity.Status != "" ? " Last: " + Activity.Status + "." : ""), Tg(!S.ActivityOff, v => S.ActivityOff = !v));
            ab.Row("Passcode for Settings", "Settings open only with your passcode (they stay open 10 minutes after). Each PC keeps its own passcode.", Tg(!S.SettingsUnlocked, v => S.SettingsUnlocked = !v));
            ab.Row("", null, null, Buttons(Btn("Change passcode", () => Passcode.Change(FindForm()), "\uE72E")));
            ab.Row("", null, null, Buttons(Btn("Check for updates", () => { var c = CheckUpdates; if (c != null) c(); }, ""),
                                          Btn("Open logs", () => { try { Process.Start("notepad.exe", "\"" + Log.FilePath + "\""); } catch { } }, ""),
                                          Btn("Open data folder", () => OpenFolder(Store.Lib != null && Store.Lib.IsKp ? S.KpDataDir : S.DataDir), "")));

            // ---------- Case timer
            var ct = Add("Case timer");
            ct.Intro = "How long you work on a patient. The timer is at the top of the patient's page.";
            ct.Row("Start with the first X-ray", "The case starts when the first X-ray of the visit is taken; each X-ray moves the end. Off: start it by hand.", Tg(S.CaseAutoStart, v => S.CaseAutoStart = v));
            ct.Row("Stop", "Click the timer, or start a case for another patient. A case left running ends at its last X-ray after 4 hours.");

            // ---------- Patient screen
            var ps = Add("Chairside screen (the dental unit's monitor)");
            ps.Intro = "Your welcome on the unit's monitor: logo, your name and details, the clock. It greets the patient by first name and shows X-rays big. F9 shows it, Shift+F9 closes it, U in the viewer sends the X-ray to it.";
            ps.Row("Open it with the app", "Or press F9, or use the Chairside button. It never takes your mouse or keyboard.", Tg(S.ScreenOn, v => { S.ScreenOn = v; var c = ScreenChanged; if (c != null) c(); }), null);
            var mons = new System.Collections.Generic.List<string> { "Auto" };
            for (int i = 0; i < Screen.AllScreens.Length; i++) mons.Add("Screen " + (i + 1) + (Screen.AllScreens[i].Primary ? " (main)" : ""));
            var mon = new Segmented(mons.ToArray());
            mon.SetQuiet(S.ScreenMonitor < 0 || S.ScreenMonitor >= Screen.AllScreens.Length ? 0 : S.ScreenMonitor + 1);
            mon.Changed += () => { S.ScreenMonitor = mon.Index - 1; S.Save(); var c = ScreenChanged; if (c != null) c(); };
            ps.Row("Which monitor", "Auto uses the screen that isn't the main one.", null, mon);
            var fW = new Field(S.ScreenWelcome, false) { Placeholder = "Welcome to Elhattab Dental Clinic", Tag = "wide" };
            fW.Box.TextChanged += (a, b) => { S.ScreenWelcome = fW.Box.Text; S.SaveSoon(); var c = ScreenChanged; if (c != null) c(); };
            ps.Row("Welcome line", null, null, fW);
            ps.Row("Your name", "From Reports → Dentist: " + S.DoctorName);
            var fL = new Field(S.ScreenLines, true) { Placeholder = "Degrees, specialties, phone… one per line", Tag = "wide", Height = 110 };
            fL.Box.TextChanged += (a, b) => { S.ScreenLines = fL.Box.Text; S.SaveSoon(); var c = ScreenChanged; if (c != null) c(); };
            ps.Row("Details under your name", "Up to 6 lines.", null, fL);
            ps.Row("Show new X-rays", "Each new X-ray appears big on the screen, then the welcome comes back.", Tg(S.ScreenShowXrays, v => S.ScreenShowXrays = v));
            ps.Row("Show the patient's first name", "\"Welcome, Ahmed\" when you open the patient, and \"Your X-ray, Ahmed\".", Tg(S.ScreenShowName, v => S.ScreenShowName = v));
            var mins = new Segmented("1 min", "3 min", "5 min", "10 min");
            int[] mv = { 1, 3, 5, 10 };
            mins.SetQuiet(Math.Max(0, Array.IndexOf(mv, S.ScreenXrayMinutes)));
            mins.Changed += () => { S.ScreenXrayMinutes = mv[mins.Index]; S.Save(); };
            ps.Row("Keep the X-ray on screen for", null, null, mins);
            ps.Row("", null, null, Buttons(Btn("Show the Chairside screen now", () => { var o = ScreenOpen; if (o != null) o(); }, "\uE7F4")));

            Program.Step("set.middle");
            // ---------- AI assistant
            var ai = hatabaCard = Add("Hataba · حطبة — your AI assistant");
            ai.Intro = "The little retro tooth in the corner. He works offline on this PC — nothing is sent anywhere — and gives hints; you decide. He stays quiet: click him for his card (what he kept for you, today's X-rays, Quiz me). A small gold dot on him means he has a note. Drag him onto an X-ray to ask about that spot. Ctrl+J (or J in the viewer) hides him.";
            ai.Row("Hataba", "On: he stands in the main window and the viewer and reads every X-ray you open.", Tg(S.AssistantOn, v => Hataba.Set(v)));
            ai.Row("Talks by himself", "Off (new in 2.76): he only speaks when you click or ask him, or when something needs you (an X-ray went to the Inbox, he turned one, the sensor isn't connected). Everything else waits as a gold dot. On: greetings, comments and chit-chat like before.",
                Tg(S.HatabaTalks, v => Hataba.SetTalks(v)));
            ai.Row("Nap while an X-ray is being taken", "He sleeps from the moment the picture arrives until you close the new X-ray (at most 15 minutes), then wakes up. Right-click him → Do Not Disturb to make him nap for an hour or until you wake him.",
                Tg(S.HatabaAutoNap, v => { S.HatabaAutoNap = v; S.Save(); }));
            {
                var votes = S.HatabaVotes ?? new Dictionary<string, int>();
                var liked = votes.Where(kv => kv.Value > 0).Select(kv => Hataba.KindName(kv.Key)).ToList();
                var hid = votes.Where(kv => kv.Value < 0).Select(kv => Hataba.KindName(kv.Key)).ToList();
                string what = liked.Count + hid.Count == 0 ? "Press 👍 or 👎 on one of his notes and he'll show that kind more, or never again."
                    : (liked.Count > 0 ? "👍 always shows: " + string.Join(", ", liked) + ". " : "") + (hid.Count > 0 ? "👎 hidden: " + string.Join(", ", hid) + "." : "");
                ai.Row("Notes you liked or hid", what, null, Buttons(Btn("Reset 👍 / 👎", () => { S.HatabaVotes = new Dictionary<string, int>(); S.Save(); Refresh_(); }, "")));
            }
            ai.Row("Fix turned and mirrored X-rays", "Hataba turns new X-rays so the crowns face the bite, and mirrors them back when the tooth you chose is on the other side from what the picture shows. Ctrl+Z in the viewer undoes a fix. Off: X-rays keep only the turn from \"Turning new X-rays\"."
                + (S.HatabaFixUndos > 0 ? " You've undone " + S.HatabaFixUndos + " of his fixes on this PC." : ""), Tg(S.HatabaFixesXrays, v => OrientFix.Set(v)));
            ai.Row("Ask me before turning", "On: Hataba shows the turn he suggests above the X-ray, with a small picture, and turns it only when you press Right. Wrong leaves it as it is. Off: he turns it himself and Ctrl+Z undoes it."
                + (S.HatabaTurnsRight + S.HatabaTurnsWrong > 0 ? " On this PC you've called " + S.HatabaTurnsRight + " of his turns right and " + S.HatabaTurnsWrong + " wrong." : ""), Tg(S.HatabaAsksFirst, v => { S.HatabaAsksFirst = v; S.Save(); }));
            ai.Row("Fire when you keep clicking him", "His eyes follow your mouse. Click him a lot and he gets angry: pixel flames rise up the window for a few seconds. Clicks go through the flames, they never show on the patient's screen, and they end by themselves.", Tg(S.HatabaFire, v => S.HatabaFire = v));
            ai.Row("Screen cleaning", "Now and then on the main window, or when you right-click him → Clean the screen or tell him \"clean\": smudges appear, he wipes them off with a cloth and the screen sparkles. About 4 seconds. Never over an X-ray, never on the patient's screen, and clicks go through.", Tg(S.HatabaWipe, v => { S.HatabaWipe = v; S.Save(); }));
            ai.Row("Tune each picture", "Cleans grainy X-rays harder and keeps more detail on clean ones; learns which style you pick for which kind of picture.", Tg(S.AssistantTune, v => S.AssistantTune = v));
            ai.Row("Upper / lower, right / left", "Learns from X-rays you label with teeth. It starts suggesting after 12 labelled X-rays, and only when it's sure.", Tg(S.AssistantOrient, v => S.AssistantOrient = v));
            ai.Row("Root filling length", "Finds root fillings and estimates how far each ends from the radiographic apex (good 0–2 mm, short, or reaching the apex).", Tg(S.AssistantEndo, v => S.AssistantEndo = v));
            ai.Row("Voids in root fillings", "Looks for a dark gap inside a root filling.", Tg(S.AssistantVoids, v => S.AssistantVoids = v));
            ai.Row("Overhangs", "Looks for a thin spur of restoration sticking out at a margin (still learning — ✓/✗ teaches him).", Tg(S.AssistantOverhang, v => S.AssistantOverhang = v));
            var skin = new Segmented(HatabaArt.SkinNames) { };
            skin.SetQuiet(HatabaArt.Skin); skin.Width = skin.NeededWidth();
            skin.Changed += () => { S.HatabaSkin = skin.Index; S.Save(); Hataba.Restyle(); };
            ai.Row("His style", "Classic to Ice are the pixel Hataba in different colours. Smooth is the soft 3D one.", skin);
            var snd = new Segmented(HatabaSound.Levels);
            snd.SetQuiet(Math.Max(0, Math.Min(2, S.HatabaSoundLevel))); snd.Width = snd.NeededWidth();
            snd.Changed += () => { S.HatabaSoundLevel = snd.Index; S.Save(); HatabaSound.Mood(HatabaMood.Happy); };
            ai.Row("His sounds", "Little 8-bit chirps when he talks, reacts or does a move you ask for. Soft is quieter for when a patient is in the chair. This PC only.", snd);
            ai.Row("Dark areas at root tips", "Circles a dark area just past a root filling's tip that may be a lesion or cyst.", Tg(S.AssistantLesion, v => S.AssistantLesion = v));
            Slow(ai.Row("His trained eye 📖", "", Tg(S.AssistantModel, v => S.AssistantModel = v)), "eye", () => Findings.Summary + " Each box is checked against his X-ray book (is it where that finding belongs, what normal anatomy looks like it there) and shown as a hint for you to confirm. ✓ makes the box one of your lessons; ✗ makes him stricter.");
            Slow(ai.Row("Study session (Google Colab)", "", null,
                Buttons(Btn("Prepare his study session", () => PrepareStudy(), "\uE82D"), Btn("Open his X-ray book", () => HatabaBook.Open(null, FindForm()), "\uE736"))),
                "study", () => "He studies your teach-pen outlines (" + Lessons.Count() + " so far; a few hundred make him useful) and the DENTEX X-rays dentists outlined (non-commercial licence; on by default, you can switch it off in the notebook). Puts Hataba_Study in your Hataba folder in Google Drive; you press Run all; his trained eye comes back by itself.");
            Slow(ai.Row("What it has learned", "", null,
                Buttons(Btn("Forget what it learned", () => { if (MessageBox.Show(this, "The assistant forgets everything it learned from your X-rays and answers. Continue?", "AI assistant", MessageBoxButtons.OKCancel) == DialogResult.OK) Assistant.Forget(); }, ""))),
                "learned", () => Assistant.LearnedCount + " labelled X-rays · " + (Assistant.Mem.Right + Assistant.Mem.Wrong) + " of your ✓/✗ answers");
            ai.Items.Last().Note = "Hints only — not a diagnosis. Always check the X-ray yourself.";
            Slow(ai.Row("Report card", "", null,
                Buttons(Btn("Study all my X-rays now", () => { Assistant.StudyFast = true; StudyNow?.Invoke(); MessageBox.Show(this, "Hataba is studying every labelled or turned X-ray in the background. It takes a few minutes; keep working.", "Hataba"); }, ""))),
                "report", () => Assistant.ReportCard().Replace("\n", "  ·  "));
            ai.Row("Learning KP's picture", Enhance.KpInfo == "" ? "He studies the pictures KP Dental already processed (40 a day in the background) so the Natural look matches KP." : Enhance.KpInfo, null);
            // online brain
            ai.Row("Online brain ☁", "Off by default. When on, Hataba can send one X-ray picture (no name, no patient details) and your question to an online AI for a written second opinion. Gemini is free (Google may use what you send to improve its products); Claude is paid and doesn't. If the one you choose is busy, he asks the next one that has a key.",
                Tg(S.OnlineOn, v => { S.OnlineOn = v; OnlineBrain.Changed(); }));
            var prov = new Segmented(OnlineBrain.Providers); prov.SetQuiet(Math.Max(0, Math.Min(2, S.OnlineProvider))); prov.Width = prov.NeededWidth();
            prov.Changed += () => { S.OnlineProvider = prov.Index; OnlineBrain.Changed(); };
            ai.Row("Ask first", null, prov);
            Func<int, string, string, Field> keyField = (p, title, hint) =>
            {
                var fk = new Field(OnlineBrain.KeyHint(p), false) { Placeholder = hint, Tag = "wide" };
                fk.Box.UseSystemPasswordChar = true;
                fk.Box.Enter += (a, b) => { if (fk.Box.Text.Contains("…")) fk.Box.Text = ""; };
                fk.Box.Leave += (a, b) => { var k = fk.Box.Text.Trim(); if (k != "" && !k.Contains("…")) { OnlineBrain.SetKey(p, k); fk.Box.Text = OnlineBrain.KeyHint(p); } };
                ai.Row(title, null, null, fk);
                return fk;
            };
            var kGem = keyField(1, "Gemini key (free)", "Free key from aistudio.google.com → Get API key");
            var kGroq = keyField(2, "Groq key (free backup)", "Free key from console.groq.com → API keys");
            var kCl = keyField(0, "Claude key (paid)", "Key from console.anthropic.com (sk-ant-…)");
            var model = new Segmented(OnlineBrain.ModelNames); model.SetQuiet(Math.Max(0, Math.Min(2, S.OnlineModel))); model.Width = model.NeededWidth();
            model.Changed += () => { S.OnlineModel = model.Index; OnlineBrain.Changed(); };
            ai.Row("Which Claude", "Only used for Claude: Opus reads best, Sonnet is balanced, Haiku is fastest.", model);
            ai.Row("Check X-ray location online", "For every X-ray without a teeth label, Hataba asks the online brain where it is (jaw, side, main tooth, and whether it needs turning). One question per X-ray; ✓ labels it and teaches him.", Tg(S.OnlineLocate, v => S.OnlineLocate = v));
            ai.Row("Same keys on every PC", "Enter them once: they're shared, encrypted, with the clinic's other PCs through the KP folder (like Hataba's memory). Turn off to keep them on this PC only.", Tg(S.ShareKeys, v => { S.ShareKeys = v; if (v) OnlineBrain.Changed(); }));
            ai.Row("Test it", "Keys are kept encrypted.", null, Buttons(Btn("Test the online brain", () =>
            {
                foreach (var kv in new[] { Tuple.Create(1, kGem), Tuple.Create(2, kGroq), Tuple.Create(0, kCl) })
                { var k = kv.Item2.Box.Text.Trim(); if (k != "" && !k.Contains("…")) { OnlineBrain.SetKey(kv.Item1, k); kv.Item2.Box.Text = OnlineBrain.KeyHint(kv.Item1); } }
                Cursor = Cursors.WaitCursor;
                System.Threading.Tasks.Task.Run(() => OnlineBrain.Ask("Say hello to Dr. Yahia in one short, cheerful sentence as Hataba the tooth.", null))
                    .ContinueWith(r => BeginInvoke((Action)(() => { Cursor = Cursors.Default; MessageBox.Show(this, r.Result, "Hataba's online brain"); })));
            }, "")));
            Slow(ai.Row("His own brain 🧠", "", null,
                Buttons(Btn("Teaching mode", () => { var t = TeachNow; if (t != null) t(); }, "\uE7BE"), Btn("Turning lessons", () => { var t = TurnNow; if (t != null) t(); }, "\uE7AD"))),
                "brain", () => Brain.Summary + " Labelled X-rays: " + Brain.LabelledCount + ", plus " + Math.Max(0, Brain.TrainingCount - Brain.LabelledCount) + " you turned by hand that teach him turning (he needs 60 to start; 500+ makes him good).");
            Slow(ai.Row("Use the graphics card", "",
                Tg(!S.HatabaCpuOnly, v => { S.HatabaCpuOnly = !v; System.Threading.Tasks.Task.Run(() => Brain.Reload()).ContinueWith(_ => { try { BeginInvoke((Action)(() => Hataba.Say(Brain.DeviceLine, HatabaMood.Think, 8))); } catch { } }); })),
                "card", () => "Hataba's brain thinks on the graphics card when this PC has one that can (DirectX 12), and on the processor when it can't. His big brain needs it to stay quick. " + Brain.DeviceLine);
            ai.Row("Train on Google Colab", "Free and fast (Google's GPU), and it makes his big brain. Puts the labelled X-rays (pictures only, no names) and the trainer in a \"Hataba\" folder in your Google Drive; you press Run all in Colab; the new brain comes back through Drive by itself."
                + (string.IsNullOrEmpty(S.ColabDir) ? "" : " Folder: " + S.ColabDir), null,
                Buttons(Btn("Prepare for Colab", () => PrepareColab(), "\uE753")));
            ai.Row("Train on this PC", Brain.TrainerReady
                    ? "Ready. Trains on the processor (10–30 minutes, low priority). Only replaces his brain when the new one tests better." + (Brain.Training ? " Training now…" : string.IsNullOrEmpty(S.LastTrain) ? "" : " Last: " + S.LastTrain.Replace("T", " "))
                    : "One-time setup downloads a private Python + PyTorch (about 400 MB). Nothing leaves the clinic.", null,
                Buttons(Brain.TrainerReady
                    ? Btn("Train now", () => { if (Brain.TrainHere((m, ok) => { try { BeginInvoke((Action)(() => { Hataba.Say(m, ok ? HatabaMood.Party : HatabaMood.Think, 12); Refresh_(); })); } catch { } })) MessageBox.Show(this, "Hataba is training in the background (10–30 minutes). Keep working — he'll tell you when he's done.", "Hataba"); }, "\uE768")
                    : Btn("Set up training", () => { Brain.SetUpTrainer(); MessageBox.Show(this, "A setup window opened. When it says Done, come back here and press Train now.", "Hataba"); }, "\uE896")));
            ai.Row("Train at night", "This PC trains him between 1 and 6 AM when there are 25+ new labelled X-rays (leave the PC and the app on). Turn it on for one PC only.", Tg(S.TrainAtNight, v => S.TrainAtNight = v));
            ai.Row("Shared memory", (Assistant.SyncState == "" ? "Everything he learns on any PC is shared through the clinic's KP folder, so every PC gets just as smart." : Assistant.SyncState), null,
                Buttons(Btn("Sync now", () => { System.Threading.Tasks.Task.Run(() => Assistant.Sync()); MessageBox.Show(this, "Hataba is sharing what he learned with the other PCs.", "Hataba"); }, "")));

            // three columns on a wide screen: folders and turning | Hataba, sensor, images | the rest.
            // Cards are found by their titles, so a card added later can't push Hataba's out of place.
            Func<string[], int[]> col = names => names.Select(n => cards.FindIndex(c => c.Title.StartsWith(n))).Where(i => i >= 0).ToArray();
            threeCols = new[]
            {
                col(new[] { "Patients", "Turning", "Clinic server", "Backup", "Clinic app", "Case timer" }),
                col(new[] { "Hataba", "Sensor", "Images" }),
                col(new[] { "Chairside", "Exported file names", "Old software", "Reports", "Appearance", "About" }),
            };
            // a card added later and not listed above still shows (at the bottom of the first column)
            var listed = new HashSet<int>(threeCols.SelectMany(c => c));
            var missing = Enumerable.Range(0, cards.Count).Where(i => !listed.Contains(i)).ToArray();
            if (missing.Length > 0) threeCols[0] = threeCols[0].Concat(missing).ToArray();
            foreach (var c in cards) body.Controls.Add(c);
            foreach (var c in cards) c.Relayout += Arrange;
        }

        void PrepareColab()
        {
            string dir = Brain.MyDrive();
            string target = !string.IsNullOrEmpty(S.ColabDir) && Directory.Exists(Path.GetDirectoryName(S.ColabDir)) ? S.ColabDir : dir != null ? Path.Combine(dir, "Hataba") : null;
            if (target == null)
            {
                using (var f = new FolderBrowserDialog { Description = "Google Drive for desktop isn't on this PC. Choose a folder: I'll make a \"Hataba\" folder in it; upload that folder to My Drive yourself, then open the notebook in Colab." })
                {
                    if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
                    target = Path.Combine(f.SelectedPath, "Hataba");
                }
            }
            Cursor = Cursors.WaitCursor;
            var t = target;
            System.Threading.Tasks.Task.Run(() => { try { Brain.PrepareColab(t, null); return (string)null; } catch (Exception ex) { return ex.Message; } })
                .ContinueWith(r => BeginInvoke((Action)(() =>
                {
                    Cursor = Cursors.Default;
                    if (r.Result != null) { MessageBox.Show(this, "Couldn't prepare: " + r.Result, "Hataba"); return; }
                    MessageBox.Show(this, "Ready in " + t + " (" + Brain.Labelled().Count + " labelled X-rays).\n\nNow in Colab (it opens next):\n1. File → Open notebook → Google Drive → Hataba → Hataba_Colab.ipynb\n2. Runtime → Change runtime type → T4 GPU\n3. Runtime → Run all, allow Google Drive\n\nWhen it says NEW BRAIN SAVED, Hataba takes it by himself within 10 minutes (on every PC).", "Train Hataba on Google Colab");
                    try { Process.Start("https://colab.research.google.com/"); } catch { }
                    Refresh_();
                })));
        }

        void PrepareStudy()
        {
            string dir = Brain.MyDrive();
            string target = !string.IsNullOrEmpty(S.ColabDir) && Directory.Exists(Path.GetDirectoryName(S.ColabDir)) ? S.ColabDir : dir != null ? Path.Combine(dir, "Hataba") : null;
            if (target == null)
            {
                using (var f = new FolderBrowserDialog { Description = "Google Drive for desktop isn't on this PC. Choose a folder: I'll make a \"Hataba\" folder in it; upload that folder to My Drive yourself, then open the notebook in Colab." })
                {
                    if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
                    target = Path.Combine(f.SelectedPath, "Hataba");
                }
            }
            Cursor = Cursors.WaitCursor;
            var t = target;
            System.Threading.Tasks.Task.Run(() =>
            {
                try { Directory.CreateDirectory(t); int n = Lessons.Export(Path.Combine(t, "lessons")); Findings.PutNotebook(t); if (string.IsNullOrEmpty(S.ColabDir)) { S.ColabDir = t; S.Save(); } return n.ToString(); }
                catch (Exception ex) { return "!" + ex.Message; }
            }).ContinueWith(r => BeginInvoke((Action)(() =>
            {
                Cursor = Cursors.Default;
                if (r.Result.StartsWith("!")) { MessageBox.Show(this, "Couldn't prepare: " + r.Result.Substring(1), "Hataba"); return; }
                MessageBox.Show(this, "Ready in " + t + " (" + r.Result + " X-rays with your outlines).\n\nIn Colab (it opens next):\n1. File → Open notebook → Google Drive → Hataba → Hataba_Study.ipynb\n2. Runtime → Change runtime type → T4 GPU\n3. Runtime → Run all, allow Google Drive\n\nWhen it says NEW TRAINED EYE SAVED, Hataba takes it by himself within 10 minutes (on every PC). With DENTEX he can start now; your own outlines teach him your sensor.", "Hataba's study session");
                try { Process.Start("https://colab.research.google.com/"); } catch { }
                Refresh_();
            })));
        }

        SetCard Add(string title) { var c = new SetCard(title); cards.Add(c); return c; }

        // ------------------------------------------------------------------ layout
        bool arranging;
        void Arrange()
        {
            if (arranging || body.Width < 100 || cards.Count == 0) return;
            arranging = true;
            try
            {
                const int gap = 18;
                var shown = Shown(); bool everything = shown.Count == cards.Count;
                int n = 1, w = 0; List<int>[] cols = null;
                // first without a scroll bar, then with room for one when the cards don't fit (all of them never do).
                // Worked out here and not read from the bar on the page, which still belongs to the cards shown before.
                for (int bar = everything ? 1 : 0; bar < 2; bar++)
                {
                    int avail = body.Width - 4 - bar * SystemInformation.VerticalScrollBarWidth;
                    n = avail >= 1150 ? 3 : avail >= 760 ? 2 : 1;
                    if (n == 3 && threeCols == null) n = 2;
                    if (!everything) n = Math.Max(1, Math.Min(n, shown.Count));
                    w = (avail - gap * (n - 1)) / n;
                    if (n == 1) w = Math.Min(w, Theme.Z(860));             // one card across a wide screen: its switches would be too far from their names
                    var heights = new int[n];
                    cols = new List<int>[n];
                    for (int i = 0; i < n; i++) cols[i] = new List<int>();
                    if (n == 3 && everything) { for (int i = 0; i < 3; i++) cols[i].AddRange(threeCols[i]); break; }
                    // one or two columns: Hataba's card first, so it's never at the far bottom
                    int hi = hatabaCard != null ? cards.IndexOf(hatabaCard) : -1;
                    var order = shown.ToList();
                    if (everything && hi > 0) { order.Remove(hi); order.Insert(0, hi); }
                    foreach (var i in order)
                    {
                        int h = cards[i].Measure(w);
                        int k = Array.IndexOf(heights, heights.Min());
                        cols[k].Add(i); heights[k] += h + gap;
                    }
                    if (heights.Max() - gap <= body.Height) break;
                }
                int sx = body.AutoScrollPosition.X, sy = body.AutoScrollPosition.Y;
                body.SuspendLayout();
                foreach (var c in cards) { bool on = shown.Contains(cards.IndexOf(c)); if (c.Showing != on) { c.Showing = on; c.Visible = on; } }
                nothing.Visible = shown.Count == 0;
                for (int k = 0; k < n; k++)
                {
                    int y = 0;
                    foreach (var i in cols[k])
                    {
                        var c = cards[i];
                        int h = c.Measure(w);
                        c.SetBounds(k * (w + gap) + sx, y + sy, w, h);
                        c.Place();
                        y += h + gap;
                    }
                }
                body.ResumeLayout();
                SyncBars();
            }
            finally { arranging = false; }
        }

        bool syncing;
        /// <summary>The cards are often placed while the page itself is being laid out (a scroll bar came or went), and Windows Forms
        /// forgets a layout asked for then: the scroll bar stayed as it was for the cards shown before. So it is asked again right after.</summary>
        void SyncBars()
        {
            if (syncing || !body.IsHandleCreated) return;
            syncing = true;
            body.BeginInvoke((Action)(() => { syncing = false; if (!body.IsDisposed) body.PerformLayout(); }));
        }

        // ------------------------------------------------------------------ build check
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int what);
        /// <summary>Build check: ElhattabXRay.exe --selftest-settings &lt;folder&gt;. Every card is in a topic; every topic and the search, on a big and a small
        /// screen, scroll when their cards don't fit and only then, and never sideways. Writes report.txt, exit code 0 = passed.</summary>
        public static int SelfTest(string folder)
        {
            var log = new List<string>(); int fails = 0;
            Action<bool, string> ok = (c, what) => { log.Add((c ? "ok   " : "FAIL ") + what); if (!c) fails++; };
            try
            {
                Directory.CreateDirectory(folder);
                string data = Path.Combine(folder, "data"); Directory.CreateDirectory(data);
                var s = new Settings { DataDir = data, KpDataDir = "" };
                Settings.Current = s; Chairside.S = s; Store.Open(data, s);
                Theme.Use(false); Theme.SetZoom(100);
                using (var f = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0), ClientSize = new Size(900, 600), ShowInTaskbar = false })
                {
                    var p = new SettingsPage(s) { Dock = DockStyle.None };
                    ok(p.cards.Count > 10, "the page is built" + (p.failed != null ? ": " + p.failed : ""));
                    p.SetBounds(0, 0, 1790, 980);
                    ok(p.slow.Count > 0 && p.slow.All(x => x.L.Text == Waiting), "building the page (at every opening of the app) leaves the slow texts for later");
                    f.Controls.Add(p); f.Show();
                    Action wait = () => { for (int i = 0; i < 6; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(5); } };
                    wait(); p.Visible = true; p.BringToFront(); p.Refresh_(); wait();
                    for (int i = 0; i < 400 && p.slow.Any(x => x.L.Text == Waiting); i++) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
                    ok(p.slow.All(x => x.L.Text != Waiting && !x.L.Text.StartsWith("Couldn't be read")), "opening it fills them in: " + string.Join(" | ", p.slow.Select(x => x.Name + " = " + x.L.Text)));
                    Action<string> check = what =>
                    {
                        wait();
                        var on = p.cards.Where(c => c.Visible).ToList();
                        int style = GetWindowLong(p.body.Handle, -16), top = p.body.AutoScrollPosition.Y;
                        int bottom = on.Count == 0 ? 0 : on.Max(c => c.Bottom) - top, right = on.Count == 0 ? 0 : on.Max(c => c.Right);
                        bool bar = (style & 0x200000) != 0, side = (style & 0x100000) != 0, need = bottom > p.body.Height;
                        ok(bar == need && !side && right <= p.body.ClientSize.Width, what + ": " + on.Count + " cards, " + bottom + " of " + p.body.Height + " high, " + right + " of " + p.body.ClientSize.Width + " wide, scroll bar " + (bar ? "yes" : "no") + (side ? ", SIDEWAYS too" : ""));
                    };
                    check("opened");
                    var seen = new HashSet<SetCard>();
                    foreach (var size in new[] { new Size(1790, 980), new Size(1240, 660), new Size(1790, 980) })
                    {
                        p.Size = size;
                        foreach (var t in Topics)
                        {
                            p.ShowTopic(t.Name); check(size.Width + " " + t.Name);
                            var on = p.cards.Where(c => c.Visible).ToList();
                            if (t.Cards.Length > 0) { ok(on.Count == t.Cards.Length, t.Name + ": all its cards show"); foreach (var c in on) seen.Add(c); }
                        }
                        p.find.Box.Text = "backup"; p.Filter(); check(size.Width + " search backup"); ok(p.cards.Any(c => c.Visible), "the search finds something");
                        p.find.Box.Text = "zzzz"; p.Filter(); check(size.Width + " search nothing"); ok(p.nothing.Visible, "nothing found: says so");
                        p.ShowTopic("All settings"); check(size.Width + " all again"); ok(p.cards.All(c => c.Visible), "every card is back");
                    }
                    ok(p.cards.All(c => seen.Contains(c)), "every card is in a topic: " + string.Join(", ", p.cards.Where(c => !seen.Contains(c)).Select(c => c.Title)));
                }
            }
            catch (Exception ex) { ok(false, ex.ToString()); }
            try { File.WriteAllLines(Path.Combine(folder, "report.txt"), log.Concat(new[] { fails == 0 ? "PASSED" : fails + " FAILED" })); } catch { return 2; }
            return fails == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ helpers
        Toggle Tg(bool on, Action<bool> set, bool save = true)
        {
            var t = new Toggle { Checked = on };
            t.Changed += () => { set(t.Checked); if (save) S.Save(); };
            return t;
        }

        Segmented Rot(int deg, Action<int> set)
        {
            var s = new Segmented("As taken", "90° right", "180°", "90° left");
            s.SetQuiet(Settings.Norm(deg) / 90);
            s.Changed += () => { set(s.Index * 90); S.Save(); };
            return s;
        }

        static Pill Btn(string text, Action click, string glyph = null)
        {
            var b = Theme.Btn(text, (a, e) => click());
            if (glyph != null && glyph != "") b.Glyph = glyph;
            b.AutoWidth(); b.Margin = new Padding(0, 0, 8, 6);
            return b;
        }

        static FlowLayoutPanel Buttons(params Control[] cs)
        {
            var f = new FlowLayoutPanel { WrapContents = true, BackColor = Theme.Panel, Margin = new Padding(0) };
            f.Controls.AddRange(cs);
            return f;
        }

        /// <summary>Restore: from one of the backup places, or another drive or folder.</summary>
        void RestoreFrom()
        {
            var places = UsbBackup.Places(S).Where(i => UsbBackup.Snapshots(UsbBackup.DirOf(S, i)).Count > 0).ToList();
            Action<string> open = dir => { using (var rf = new RestoreForm(dir)) rf.ShowDialog(FindForm()); };
            Action other = () =>
            {
                using (var f = new FolderBrowserDialog { Description = "Choose the drive or folder that has the backup (the one holding \"" + UsbBackup.FolderName + "\")" })
                {
                    if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
                    string dir = f.SelectedPath;
                    if (Path.GetFileName(dir.TrimEnd('\\')) == UsbBackup.FolderName) dir = Path.GetDirectoryName(dir.TrimEnd('\\'));
                    open(dir);
                }
            };
            if (places.Count == 0) { other(); return; }
            if (places.Count == 1) { open(UsbBackup.DirOf(S, places[0])); return; }
            var m = new ContextMenuStrip();
            foreach (var i in places) { int k = i; m.Items.Add("From " + UsbBackup.PlaceNames[k] + "  (" + UsbBackup.DirOf(S, k) + ")", null, (a, b) => open(UsbBackup.DirOf(S, k))); }
            m.Items.Add("From another drive or folder…", null, (a, b) => other());
            m.Show(Cursor.Position);
        }

        static string PathText(string p, string empty) { return string.IsNullOrEmpty(p) ? empty : p; }

        Label lCopyDir;
        string ClinicText()
        {
            if (!ClinicSync.Linked) return "Not linked on this PC.";
            if (ClinicSync.Running) return "Linked. Syncing…";
            if (string.IsNullOrEmpty(S.ClinicLast)) return "Linked. The first sync starts within a minute.";
            return "Linked. Last sync " + S.ClinicLast + ". " + (S.ClinicNote ?? "");
        }
        string CopyText()
        {
            if (!S.CopyOn) return "Off on this PC.";
            if (CloudCopy.Running) return "On. " + (string.IsNullOrEmpty(CloudCopy.Status) ? "Copying…" : CloudCopy.Status);
            if (string.IsNullOrEmpty(S.CopyLast)) return "On. The first copy starts within a few minutes.";
            return "On. Last checked " + S.CopyLast + ". " + S.CopyNote;
        }

        void ChooseCopyDir()
        {
            using (var f = new FolderBrowserDialog { Description = "Choose where the cloud copy goes: Google Drive's \"My Drive\" (Google Drive for desktop), OneDrive, or any folder. A folder named \"" + CloudCopy.FolderName + "\" is made inside it.", SelectedPath = !string.IsNullOrEmpty(S.CopyDir) ? S.CopyDir : (Brain.MyDrive() ?? "") })
            {
                if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
                S.CopyDir = f.SelectedPath; S.Save();
                if (lCopyDir != null) lCopyDir.Text = S.CopyDir;
            }
        }

        void ShareHere()
        {
            string folder = ClinicServer.XrayRoot(S);
            if (string.IsNullOrEmpty(folder) || folder.StartsWith(@"\\") || !Directory.Exists(folder)) { MessageBox.Show(this, "The X-ray folder must be on this PC to share it from here. It's now: " + PathText(folder, "not chosen"), "Clinic server"); return; }
            if (MessageBox.Show(this, "Share " + folder + " on the clinic network as " + ClinicServer.SharedPath + "?\n\nWindows asks for permission next. Only people signed in to a PC on the clinic network can open it. Keep this PC on during clinic hours.", "Make this PC the clinic server", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            string err;
            if (ClinicServer.Share(folder, out err))
            {
                try { Clipboard.SetText(ClinicServer.SharedPath); } catch { }
                MessageBox.Show(this, "Shared. On each other clinic PC open Settings → Patients & X-rays → KP Dental's data folder → Change… and enter:\n\n" + ClinicServer.SharedPath + "\n\n(The path is copied, ready to paste.)", "Clinic server");
            }
            else MessageBox.Show(this, "Not shared: " + err, "Clinic server");
        }

        /// <summary>Fixes the faint X-rays now, or puts the old files back, in the background.</summary>
        void FaintRun(Label desc, bool putBack)
        {
            if (Levels.Running) { MessageBox.Show(this, "Faint X-rays are being fixed right now. Try again in a few minutes.", "Faint X-rays"); return; }
            if (putBack && MessageBox.Show(this, "Put back the old faint files of the X-rays that were made clear? They will look almost white in Windows and KP Dental again.", "Faint X-rays", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            if (desc != null) desc.Text = putBack ? "Putting the old files back…" : "Looking for faint X-rays… this can take a few minutes.";
            System.Threading.Tasks.Task.Run(() =>
            {
                int failed, looked = 0, n;
                if (putBack) n = Levels.RestoreOld(out failed); else n = Levels.FixOld(null, out failed, out looked);
                return putBack ? (n + " old file" + (n == 1 ? "" : "s") + " put back.") :
                    n == 0 ? "No faint X-rays found (" + looked + " 16-bit X-ray" + (looked == 1 ? "" : "s") + " checked)." :
                    n + " faint X-ray" + (n == 1 ? " is" : "s are") + " now clear. The old files are kept in \"" + Levels.BackupFolderName + "\".";
            }).ContinueWith(r => { try { if (IsHandleCreated) BeginInvoke((Action)(() =>
            {
                string msg = r.IsFaulted ? "Something went wrong: " + r.Exception.GetBaseException().Message : r.Result;
                if (desc != null) desc.Text = msg;
                if (!r.IsFaulted) { S.FaintFix = 100; S.Save(); }
                Store.RaiseChanged();
                MessageBox.Show(this, msg + (r.IsFaulted ? "" : "\n\nAny that couldn't be done are listed in the log."), "Faint X-rays");
            })); } catch { } });
        }

        void OpenFolder(string p)
        {
            if (string.IsNullOrEmpty(p) || !Directory.Exists(p)) { MessageBox.Show(this, "That folder isn't there.", "Settings"); return; }
            try { Process.Start("explorer.exe", "\"" + p + "\""); } catch { }
        }

        string Browse(string start, string what)
        {
            using (var d = new FolderBrowserDialog { SelectedPath = start ?? "", Description = what })
                return d.ShowDialog(this) == DialogResult.OK ? HomeFix.Rooted(d.SelectedPath.Length > 3 ? d.SelectedPath.TrimEnd('\\') : d.SelectedPath) : null;   // a drive stays D:\ (D: alone means "the current folder on D:")
        }

        void ChangeKpData()
        {
            string p = Browse(S.KpDataDir, "Choose KP Dental's data folder (the one with the sqlite and patients folders inside).");
            if (p == null) return;
            p = KpLibrary.FindRoot(p) ?? p;
            string backup = File.Exists(Path.Combine(p, "sqlite", "ypb.db")) ? null : UsbBackup.FindDir(p);
            if (backup != null)
            {
                // the app's own backup (iCloud, a USB drive…) is opened as a backup: it never becomes the live folder, or new X-rays would go into it
                if (MessageBox.Show(this, "This folder is a backup made by Elhattab X-Ray, not KP Dental's data folder.\n\n" + (UsbBackup.Snapshots(backup).Count > 0
                        ? "Open it now, to look only? Your KP folder stays as it is. (To bring patients back: Settings → Backup → Restore…)"
                        : "It isn't finished yet: it has no list of patients. Let the backup finish on the PC that makes it (Settings → Backup), then try again."),
                    "Settings", UsbBackup.Snapshots(backup).Count > 0 ? MessageBoxButtons.OKCancel : MessageBoxButtons.OK) == DialogResult.OK && UsbBackup.Snapshots(backup).Count > 0)
                    using (var rf = new RestoreForm(backup, true)) rf.ShowDialog(FindForm());
                return;
            }
            if (!File.Exists(Path.Combine(p, "sqlite", "ypb.db"))) { MessageBox.Show(this, "That folder isn't KP Dental's data folder: it has no sqlite\\ypb.db inside.", "Settings"); return; }
            if (S.DataDir.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { MessageBox.Show(this, "This app's folder can't be inside KP's folder.", "Settings"); return; }
            SetFolders(S.DataDir, S.KpFolder, p, false);
        }

        void StopKp()
        {
            if (string.IsNullOrEmpty(S.KpDataDir)) return;
            if (MessageBox.Show(this, "Stop showing KP Dental's patients here? Nothing is deleted; you can choose the folder again any time.", "Settings", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            SetFolders(S.DataDir, S.KpFolder, "", false);
        }

        void ChangeData()
        {
            string old = S.DataDir;
            long size = Directory.Exists(old) ? DataMove.Size(old) : 0;
            string p = Browse(size > 0 ? "" : S.DataDir, size > 0
                ? "Choose where to move this app's folder (" + DataMove.Gb(size) + "), for example a folder on drive D:. Everything in it moves there."
                : "Choose this app's folder.");
            if (p == null) return;
            if ((S.KpFolder != "" && p.StartsWith(S.KpFolder, StringComparison.OrdinalIgnoreCase)) || (!string.IsNullOrEmpty(S.KpDataDir) && p.StartsWith(S.KpDataDir, StringComparison.OrdinalIgnoreCase)))
            { MessageBox.Show(this, "This app's folder can't be inside KP Dental's folder.", "Settings"); return; }
            // a whole drive (D:\) gets its own folder on it (worked out first, so the same-folder checks below see the real target)
            if (p.Length <= 3) p = Path.Combine(p, "Elhattab X-Ray Data");
            if (DataMove.SameOrInside(p, old)) return;
            if (size > 0 && DataMove.SameOrInside(old, p))
            { MessageBox.Show(this, "Choose a folder outside the current one.", "Settings"); return; }
            try { Directory.CreateDirectory(p); } catch (Exception ex) { MessageBox.Show(this, "Can't use that folder: " + ex.Message, "Settings"); return; }
            if (size > 0)
            {
                if (MessageBox.Show(this, "Move everything (" + DataMove.Gb(size) + ") from\n" + old + "\nto\n" + p + " ?\n\nEvery file is copied and checked first; the old copies are removed only after that.",
                        "Move this app's folder", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                string err = DataMove.Copy(this, old, p);
                if (err != null) { MessageBox.Show(this, "Nothing was moved: " + err, "Move this app's folder", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                S.DataDirMovedFrom = old;
                SetFolders(p, S.KpFolder, S.KpDataDir, false);       // the app now works from the new folder
                DataMove.Copy(this, old, p);                         // anything written during the move
                int kept = DataMove.FreeOld(old, p);
                Log.Write("Moved the app's folder from " + old + " to " + p + (kept > 0 ? " (" + kept + " old files still in use)" : ""));
                MessageBox.Show(this, "Done: this app's folder is now\n" + p + (kept > 0 ? "\n\n" + kept + " old files were in use and stay in " + old + " until the next restart." : ""), "Move this app's folder");
                return;
            }
            SetFolders(p, S.KpFolder, S.KpDataDir, false);
        }

        Label lDriver;
        void BackupDriver()
        {
            lDriver.Text = "Backing up the driver…";
            DriverBackup.BackupAsync(S, true, msg => { try { BeginInvoke((Action)(() => { MessageBox.Show(FindForm(), msg + "\n\n" + DriverBackup.Describe(S), "Sensor driver backup"); CheckDriver(false); })); } catch { } });
        }

        void CheckDriver(bool show)
        {
            System.Threading.Tasks.Task.Run(() => DriverCheck.Run(S)).ContinueWith(t =>
            {
                try
                {
                    if (!IsHandleCreated) return;
                    BeginInvoke((Action)(() =>
                    {
                        if (t.IsFaulted) { lDriver.Text = "The check failed: " + t.Exception.GetBaseException().Message; return; }
                        lDriver.Text = t.Result.Short + "\n" + t.Result.BackupLine;
                        if (show) MessageBox.Show(FindForm(), t.Result.Text, "Sensor driver");
                    }));
                }
                catch { }
            });
        }

        void RestoreDriver()
        {
            var all = DriverBackup.All(S);
            if (all.Count == 0) { MessageBox.Show(FindForm(), "There is no driver backup yet. Press Back up now while the sensor works.", "Restore the sensor driver"); return; }
            string from = all[0];
            var t = DriverBackup.MadeAt(from);
            if (MessageBox.Show(FindForm(), "Put the sensor driver back from the backup made " + (t > DateTime.MinValue ? t.ToString("d MMM yyyy") : "") + " in\n" + from + " ?\n\n"
                    + "KP's driver files that are missing are copied back (files that are there are left as they are), and the Windows USB driver in the backup is installed again.\n\n"
                    + "Windows asks for permission first. Use this only when the sensor stopped working.", "Restore the sensor driver", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try { string err = DriverBackup.Restore(S, from); if (err != null) MessageBox.Show(FindForm(), err, "Restore the sensor driver"); }
            catch (System.ComponentModel.Win32Exception) { MessageBox.Show(FindForm(), "Nothing was changed: Windows' permission was not given.", "Restore the sensor driver"); }
            catch (Exception ex) { MessageBox.Show(FindForm(), "The restore couldn't start: " + ex.Message, "Restore the sensor driver"); }
        }

        void MoveProgramTo()
        {
            string p = Browse("", "Choose a drive or folder to move the program to, for example D:.");
            if (p == null) return;
            if (p.Length <= 3) p = Path.Combine(p, "Elhattab X-Ray");
            if (p.StartsWith(Updater.AppDir, StringComparison.OrdinalIgnoreCase) || p.StartsWith(Settings.Dir, StringComparison.OrdinalIgnoreCase))
            { MessageBox.Show(this, "Choose a folder outside the program's own folders.", "Settings"); return; }
            if (MessageBox.Show(this, "Move the program to\n" + p + " ?\n\nElhattab X-Ray closes, moves itself (program, settings, updates, Hataba's trainer) and opens again from there in about a minute. Shortcuts and start with Windows follow it. X-rays and patients are not touched.",
                    "Move the program", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            var m = MoveProgram; if (m != null) m(p);
        }

        void ChangeKpFolder()
        {
            string p = Browse(S.KpFolder, "Choose the KP Dental folder to watch for new X-rays.");
            if (p == null) return;
            SetFolders(S.DataDir, p, S.KpDataDir, false);
        }

        void Folders(bool recover) { SetFolders(S.DataDir, S.KpFolder, S.KpDataDir, recover); }

        void SetFolders(string data, string kpFolder, string kpData, bool recover)
        {
            string oData = S.DataDir, oKp = S.KpFolder, oKpData = S.KpDataDir;
            S.DataDir = data; S.KpFolder = kpFolder; S.KpDataDir = kpData; S.Save();
            lKpData.Text = PathText(S.KpDataDir, "Not used – this app keeps its own list");
            lData.Text = PathText(S.DataDir, ""); lKpFolder.Text = PathText(S.KpFolder, "Not watched");
            Arrange();
            var f = FoldersChanged; if (f != null) f(oData, oKp, oKpData, S.KpMirrorTeeth, recover);
        }

        void UpdateUsed()
        {
            if (lUsed == null) return;
            int life = Math.Max(1, S.SensorLife);
            lUsed.Text = "Used " + S.SensorShots.ToString("N0") + " of " + life.ToString("N0") + " X-rays (" + Math.Min(100, S.SensorShots * 100 / life) + "%) the maker says it can take.";
        }

        void UpdateCalib()
        {
            if (lCalib != null) lCalib.Text = S.MmPerPixel > 0 ? "Calibrated: " + S.MmPerPixel.ToString("0.0000") + " mm per pixel. Use Calibrate in the viewer to change it."
                                                               : "Not calibrated. Use Calibrate in the viewer on something of known length (e.g. a file's working length).";
        }

        void ChooseLogo(PictureBox pb)
        {
            using (var d = new OpenFileDialog { Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Directory.CreateDirectory(Settings.Dir);
                    string dest = Path.Combine(Settings.Dir, "logo" + Path.GetExtension(d.FileName).ToLowerInvariant());
                    if (pb.Image != null) { var i = pb.Image; pb.Image = null; i.Dispose(); }
                    File.Copy(d.FileName, dest, true);
                    S.Logo = dest; S.Save(); ShowLogo(pb);
                }
                catch (Exception ex) { MessageBox.Show(this, "Couldn't use that picture: " + ex.Message, "Settings"); }
            }
        }

        void ShowLogo(PictureBox pb)
        {
            if (pb.Image != null) { var i = pb.Image; pb.Image = null; i.Dispose(); }
            pb.Image = Settings.LoadLogo(S);
        }
    }

    /// <summary>A card with a title and rows: title, grey description, a control on the right and/or one underneath.</summary>
    public class SetCard : Card
    {
        public class Item { public string Title; public Label T, Desc, NoteL; public Control Right, Below; public bool Hide, HasNote; public string Note { set { NoteL.Text = value; NoteL.Visible = HasNote = true; } } }
        readonly string title;
        public string Title { get { return title ?? ""; } }
        public string Intro;
        public readonly List<Item> Items = new List<Item>();
        readonly List<int> lines = new List<int>();
        public event Action Relayout;
        const int Pad = 22;
        static Font titleFont; static float titleZoom;
        static Font TitleFont { get { if (titleFont == null || titleZoom != Theme.Zoom) { titleFont = Theme.F("Segoe UI Semibold", 13f); titleZoom = Theme.Zoom; } return titleFont; } }

        public SetCard(string t) { title = t; Radius = 22; Padding = new Padding(0); }

        /// <summary>On the page now (the topic chosen or the search shows it).</summary>
        public bool Showing = true;
        /// <summary>Something here matches the search.</summary>
        public bool Found { get; private set; }
        /// <summary>Search: keeps only the rows with every word (all rows when the card's own title has them). No words: everything.</summary>
        public void Find(string[] words)
        {
            Func<string, bool> has = s => { s = s.ToLowerInvariant(); return words.All(w => s.Contains(w)); };
            bool whole = words.Length == 0 || has(Title);
            foreach (var it in Items) it.Hide = !whole && !has(Title + " " + it.Title + " " + it.Desc.Text + " " + it.NoteL.Text + " " + WordsOf(it.Right) + " " + WordsOf(it.Below));
            Found = Items.Any(it => !it.Hide);
        }
        static string WordsOf(Control c)
        {
            if (c == null || c is Field || c is TextBoxBase) return "";
            var g = c as Segmented;
            return c.Text + " " + (g != null ? g.Words : "") + " " + string.Join(" ", c.Controls.Cast<Control>().Select(WordsOf));
        }

        public Item Row(string t, string desc, Control right = null, Control below = null)
        {
            var it = new Item { Title = t, Right = right, Below = below };
            it.T = new Label { Text = t, Font = Theme.Bold, ForeColor = Theme.Text, AutoSize = false, Visible = t != "" };
            it.Desc = new Label { Text = desc ?? "", Font = Theme.Small, ForeColor = Theme.Dim, AutoSize = false };
            it.NoteL = new Label { Font = Theme.Small, ForeColor = Theme.Dim, AutoSize = false, Visible = false };
            it.Desc.TextChanged += (a, b) => { var r = Relayout; if (r != null) r(); };
            Controls.Add(it.T); Controls.Add(it.Desc); Controls.Add(it.NoteL);
            if (right != null) Controls.Add(right);
            if (below != null) Controls.Add(below);
            Items.Add(it);
            return it;
        }

        static int TextH(string s, Font f, int w)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            return TextRenderer.MeasureText(s, f, new Size(Math.Max(10, w), 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
        }

        int measuredW = -1, measuredH;
        /// <summary>Height at this width (also works out where everything goes).</summary>
        public int Measure(int w)
        {
            if (w == measuredW) { measuredH = Layout_(w, false); return measuredH; }
            measuredW = w; measuredH = Layout_(w, false); return measuredH;
        }
        public void Place() { Layout_(Width, true); Invalidate(); }

        int Layout_(int w, bool place)
        {
            int inner = w - Pad * 2, y = 58;
            if (place) lines.Clear();
            if (!string.IsNullOrEmpty(Intro)) y += TextH(Intro, Theme.Small, inner) + 8;
            bool first = true;
            for (int i = 0; i < Items.Count; i++)
            {
                var it = Items[i];
                if (it.Hide)          // not in the search: out of sight (what is on or off in the row stays as it is)
                {
                    if (place) foreach (var c in new[] { it.T, it.Desc, it.NoteL, it.Right, it.Below }) if (c != null) c.Location = new Point(-9000, 0);
                    continue;
                }
                if (!first) { if (place) lines.Add(y + 9); y += 18; }
                first = false;
                if (it.Right is Segmented) it.Right.Width = Math.Min(inner * 2 / 3, ((Segmented)it.Right).NeededWidth());
                int tw = inner - (it.Right != null ? it.Right.Width + 16 : 0);
                int th = it.Title != "" ? TextH(it.Title, Theme.Bold, tw) : 0;
                int dh = TextH(it.Desc.Text, it.Desc.Font, tw);
                int textH = th + (dh > 0 ? (th > 0 ? 2 : 0) + dh : 0);
                if (place)
                {
                    it.T.SetBounds(Pad, y, tw, th);
                    it.Desc.SetBounds(Pad, y + th + (th > 0 ? 2 : 0), tw, dh);
                    if (it.Right != null) it.Right.Location = new Point(w - Pad - it.Right.Width, y + Math.Max(0, (textH - it.Right.Height) / 2));
                }
                y += Math.Max(textH, it.Right != null ? it.Right.Height : 0);
                if (it.Below != null)
                {
                    if (textH > 0) y += 10;
                    var b = it.Below;
                    int bh;
                    if (b is FlowLayoutPanel) bh = b.GetPreferredSize(new Size(inner, 0)).Height;
                    else bh = b.Height;
                    if (place)
                    {
                        if (b is FlowLayoutPanel || (b.Tag as string) == "wide") b.SetBounds(Pad, y, inner, bh);
                        else if (b is Segmented) b.SetBounds(Pad, y, Math.Min(inner, ((Segmented)b).NeededWidth()), b.Height);
                        else b.Location = new Point(Pad, y);
                    }
                    y += bh;
                }
                if (it.HasNote)
                {
                    int nh = TextH(it.NoteL.Text, it.NoteL.Font, inner);
                    if (place) it.NoteL.SetBounds(Pad, y + 4, inner, nh);
                    y += nh + 4;
                }
            }
            return y + 22;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            TextRenderer.DrawText(g, title, TitleFont, new Point(Pad - 2, 18), Theme.Text, TextFormatFlags.NoPrefix);
            if (!string.IsNullOrEmpty(Intro))
                TextRenderer.DrawText(g, Intro, Theme.Small, new Rectangle(Pad, 52, Width - Pad * 2, TextH(Intro, Theme.Small, Width - Pad * 2) + 4), Theme.Dim, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            using (var p = new Pen(Theme.Border)) foreach (var y in lines) g.DrawLine(p, Pad, y, Width - Pad, y);
        }
    }

    /// <summary>One topic in the list at the left of the settings.</summary>
    public class NavItem : Control
    {
        public bool Chosen; bool hover; readonly string glyph;
        public NavItem(string name, string glyph_)
        {
            glyph = glyph_; Text = name; AccessibleName = name; AccessibleRole = AccessibleRole.PageTab;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true; Cursor = Cursors.Hand; Font = Theme.Bold;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; } base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);
            var r = new RectangleF(0.5f, 1.5f, Width - 1.5f, Height - 3.5f);
            using (var p = Theme.Round(r, Math.Min(Theme.Z(12), r.Height / 2)))
            {
                if (Chosen || hover) using (var b = new SolidBrush(Chosen ? Theme.Primary : Theme.Hover)) g.FillPath(b, p);
                if (Focused && ShowFocusCues) using (var pen = new Pen(Theme.Accent, 1.6f)) g.DrawPath(pen, p);
            }
            Color ink = Chosen ? Theme.PrimaryText : Theme.Text;
            Icons.Letter(g, glyph, 11.5f * Theme.Zoom, new Rectangle(Theme.Z(10), 0, Theme.Z(22), Height), Chosen ? Theme.PrimaryText : Theme.Dim);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(Theme.Z(42), 0, Width - Theme.Z(48), Height), ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Rounded text field (single line or several).</summary>
    public class Field : Panel
    {
        public readonly HintBox Box;
        public int Corner = -1;        // set in the small windows: framed like Windows' own boxes (WinLook)
        public string Placeholder { get { return Box.Hint; } set { Box.Hint = value; } }
        public Field(string text, bool multi)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Box = new HintBox { Text = text ?? "", BorderStyle = BorderStyle.None, Multiline = multi, BackColor = Theme.Field, ForeColor = Theme.Text, Font = Theme.UiFont };
            Height = multi ? 78 : 40; Width = 200;
            if (multi) Box.ScrollBars = ScrollBars.None;
            Controls.Add(Box);
            Box.TextChanged += (a, b) => Invalidate();
            Box.GotFocus += (a, b) => Invalidate(); Box.LostFocus += (a, b) => Invalidate();
            Click += (a, b) => Box.Focus();
        }
        public override Color BackColor { get { return base.BackColor; } set { base.BackColor = value; } }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Box == null) return;
            if (Box.Multiline) Box.SetBounds(14, 10, Width - 28, Height - 20);
            else Box.SetBounds(16, (Height - Box.PreferredHeight) / 2, Width - 32, Box.PreferredHeight);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);
            if (Box == null) return;
            if (Corner >= 0) { WinLook.Box(g, ClientRectangle, Theme.Field, Box.Focused, Enabled, Corner); return; }
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Box.Multiline ? 14 : (Height - 1) / 2f))
            {
                using (var b = new SolidBrush(Theme.Field)) g.FillPath(b, p);
                if (Box.Focused) using (var pen = new Pen(Theme.Accent, 1.5f)) g.DrawPath(pen, p);
            }
        }
    }

    /// <summary>A tick-on/tick-off pill (Victor Ray's file-name parts).</summary>
    public class Chip : Control
    {
        bool on;
        public event Action Changed;
        public Chip(string text)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Text = text; Font = Theme.Bold; Cursor = Cursors.Hand; Height = 34; Margin = new Padding(0, 0, 8, 6);
            Width = Theme.Measured(TextRenderer.MeasureText("✓  " + text, Font).Width + 26);
        }
        public bool Checked { get { return on; } set { if (on == value) return; on = value; Invalidate(); } }
        protected override void OnClick(EventArgs e) { on = !on; Invalidate(); var c = Changed; if (c != null) c(); base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), (Height - 1) / 2f))
            using (var b = new SolidBrush(on ? Theme.Primary : Theme.Field)) g.FillPath(b, p);
            TextRenderer.DrawText(g, (on ? "✓  " : "") + Text, Font, ClientRectangle, on ? Theme.PrimaryText : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
