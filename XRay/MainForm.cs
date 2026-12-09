using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    public class MainForm : Form
    {
        public static readonly Icon AppIcon = LoadIcon();
        static Icon LoadIcon()
        {
            try { using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")) return new Icon(s); }
            catch { return SystemIcons.Application; }
        }

        class InboxItem { }
        static readonly InboxItem Inbox = new InboxItem();

        readonly Settings S = Settings.Load();
        readonly KpLink kp;

        // left
        readonly TextBox search = new TextBox { Dock = DockStyle.Top };
        string sort = "recent";
        readonly FlowLayoutPanel sortRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, WrapContents = false };
        readonly Label lNotes = new Label { AutoSize = false, ForeColor = Theme.Orange, Location = new Point(16, 66), Height = 20, Width = 900, AutoEllipsis = true };
        readonly ListBox patients = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 50, BorderStyle = BorderStyle.None, IntegralHeight = false };
        // header
        readonly Label lName = new Label { AutoSize = true, Font = Theme.Big, Location = new Point(14, 8) };
        readonly Label lInfo = new Label { AutoSize = true, ForeColor = Theme.Dim, Location = new Point(16, 44) };
        readonly FlowLayoutPanel headButtons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 14, 10, 0) };
        // capture bar
        readonly Label dot = new Label { Text = "●", AutoSize = true, Font = new Font("Segoe UI", 18f), Margin = new Padding(6, 2, 0, 0) };
        readonly Label sensorText = new Label { AutoSize = true, Margin = new Padding(0, 12, 14, 0) };
        readonly ComboBox mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(3, 9, 3, 3) };
        Button toothBtn;
        readonly CheckBox autoFile = new CheckBox { Text = "Auto", AutoSize = true, Margin = new Padding(10, 12, 6, 0) };
        readonly LinkLabel updateLink = new LinkLabel { Text = "Update ready – restart", AutoSize = true, Visible = false, LinkColor = Theme.Orange, Margin = new Padding(10, 12, 0, 0) };
        // series mount
        readonly Panel seriesPanel = new Panel { Dock = DockStyle.Top, Height = 360, Visible = false, Padding = new Padding(8) };
        readonly Label seriesTitle = new Label { AutoSize = true, Margin = new Padding(4, 10, 10, 0) };
        readonly TableLayoutPanel mount = new TableLayoutPanel { Dock = DockStyle.Fill };
        // X-ray list
        readonly FlowLayoutPanel thumbs = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(8) };
        readonly ContextMenuStrip thumbMenu = new ContextMenuStrip();

        readonly NotifyIcon tray = new NotifyIcon();

        Patient current;            // null = none (or Inbox when inboxSelected)
        bool inboxSelected, showRemoved;
        string pendingTeeth = "";
        Series activeSeries; int nextSlot;
        ViewerForm viewer;
        DateTime lastXray = DateTime.MinValue;
        bool refreshQueued, reallyExit, updateReady, hintShown;
        readonly Timer kpTimer = new Timer { Interval = 3000 };
        readonly Timer showTimer = new Timer { Interval = 700 }, updTimer = new Timer { Interval = 60 * 60 * 1000 }, applyTimer = new Timer { Interval = 60 * 1000 };

        static string StartHiddenFile { get { return Path.Combine(Settings.Dir, "start-hidden.txt"); } }

        public MainForm()
        {
            Text = "Elhattab X-Ray"; Icon = AppIcon; Font = Theme.UiFont; BackColor = Theme.Back; ForeColor = Theme.Text;
            AutoScaleMode = AutoScaleMode.Dpi; MinimumSize = new Size(1000, 640); Size = new Size(1400, 860); StartPosition = FormStartPosition.CenterScreen;
            WindowState = FormWindowState.Maximized; KeyPreview = true;

            Store.Open(S.DataDir, S);
            UpdateTitle();
            BuildUi();
            Theme.Apply(this);
            dot.ForeColor = Theme.Grey;
            patients.BackColor = Theme.Panel; search.BackColor = Theme.Field;

            kp = new KpLink(S);
            kp.NewXray += path => OnUi(() => OnNewXray(path));
            kp.NewKpXray += x => OnUi(() => OnKpXray(x));
            kp.StateChanged += st => OnUi(() => ShowState(st));
            kp.Problem += msg => OnUi(() => Balloon(msg));
            Store.Changed += () => OnUi(QueueRefresh);

            tray.Icon = AppIcon; tray.Text = "Elhattab X-Ray"; tray.Visible = true;
            var tm = new ContextMenuStrip();
            tm.Items.Add("Open Elhattab X-Ray", null, (s, e) => ShowMe());
            tm.Items.Add("Exit", null, (s, e) => { reallyExit = true; Close(); });
            tray.ContextMenuStrip = tm;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowMe(); };

            Load += (s, e) => Started();
            FormClosing += Closing_;
        }

        void Started()
        {
            kp.Start();
            FillPatients();
            SelectInboxOrNone();
            ShowState(kp.State);
            Log.Write("App started");

            if (File.Exists(StartHiddenFile)) { try { File.Delete(StartHiddenFile); } catch { } BeginInvoke((Action)(() => Hide())); }

            if (S.LastVersion != Updater.CurrentText)
            {
                string note = "";
                try { note = File.ReadAllText(Path.Combine(Updater.AppDir, "whatsnew.txt")).Trim(); } catch { }
                if (S.LastVersion != "") Balloon("Updated to v" + Updater.CurrentText + (note != "" ? ": " + note : ""));
                S.LastVersion = Updater.CurrentText; S.Save();
            }

            showTimer.Tick += (s, e) =>
            {
                try { if (File.Exists(Program.ShowFile)) { File.Delete(Program.ShowFile); ShowMe(); } } catch { }
            };
            showTimer.Start();

            // KP Dental may add patients or X-rays at any time: refresh when its database changes
            kpTimer.Tick += (s, e) =>
            {
                var kl = Store.Lib as KpLibrary;
                if (kl != null && kl.ChangedOnDisk()) QueueRefresh();
            };
            kpTimer.Start();
            if (Store.OpenError != null) { Balloon("KP Dental's data folder can't be used: " + Store.OpenError); Store.OpenError = null; }
            else if (Store.Lib.IsKp && !S.KpRecoveryAsked) BeginInvoke((Action)(() => AskRecovery(false)));

            updTimer.Tick += (s, e) => CheckUpdate(false);
            updTimer.Start();
            var first = new Timer { Interval = 30000 };
            first.Tick += (s, e) => { first.Stop(); first.Dispose(); CheckUpdate(false); };
            first.Start();
            applyTimer.Tick += (s, e) =>
            {
                // install by itself when it won't interrupt anyone: no X-ray for 10 minutes and nobody has
                // touched the mouse or keyboard for 3 minutes (or the window is closed to the tray)
                if (!updateReady || (DateTime.Now - lastXray).TotalMinutes < 10) return;
                if (viewer != null && !viewer.IsDisposed && viewer.Visible && Idle.Seconds() < 180) return;
                if (!Visible || Idle.Seconds() >= 180) InstallUpdate(!Visible);
            };
            applyTimer.Start();
        }

        void OnUi(Action a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { } }

        // ------------------------------------------------------------------ layout
        void BuildUi()
        {
            // left: patients
            var left = new Panel { Dock = DockStyle.Left, Width = 320, BackColor = Theme.Panel, Padding = new Padding(10) };
            var newBtn = Theme.Btn("+  New patient", (s, e) => NewPatient()); newBtn.Dock = DockStyle.Top; newBtn.AutoSize = false; newBtn.Height = 38;
            var hint = new Label { Text = "Search name, code or phone", Dock = DockStyle.Top, Height = 24, ForeColor = Theme.Dim, Font = Theme.Small, Padding = new Padding(0, 6, 0, 0) };
            var gap = new Panel { Dock = DockStyle.Top, Height = 8 };
            var gap2 = new Panel { Dock = DockStyle.Top, Height = 8 };
            foreach (var so in new[] { new[] { "recent", "Recent" }, new[] { "az", "A–Z" }, new[] { "code", "Code" } })
            {
                var key = so[0];
                var b = new RadioButton { Text = so[1], Appearance = Appearance.Button, AutoSize = true, FlatStyle = FlatStyle.Flat, Checked = key == sort, Margin = new Padding(0, 2, 4, 2), Padding = new Padding(6, 0, 6, 0) };
                b.FlatAppearance.BorderColor = Theme.Field; b.FlatAppearance.CheckedBackColor = Theme.Accent;
                b.CheckedChanged += (s2, e2) => { if (((RadioButton)s2).Checked) { sort = key; FillPatients(); } };
                sortRow.Controls.Add(b);
            }
            left.Controls.Add(patients); left.Controls.Add(sortRow); left.Controls.Add(gap2); left.Controls.Add(search); left.Controls.Add(hint); left.Controls.Add(gap); left.Controls.Add(newBtn);
            search.TextChanged += (s, e) => FillPatients();
            search.KeyDown += (s, e) => { if (e.KeyCode == Keys.Down && patients.Items.Count > 0) { patients.Focus(); e.Handled = true; } if (e.KeyCode == Keys.Enter && patients.Items.Count > 1) { patients.SelectedIndex = 1; e.SuppressKeyPress = true; } };
            patients.DrawItem += DrawPatient;
            patients.SelectedIndexChanged += (s, e) => PatientChosen();
            patients.DoubleClick += (s, e) => EditPatient();

            // right
            var right = new Panel { Dock = DockStyle.Fill };
            var header = new Panel { Dock = DockStyle.Top, Height = 74, BackColor = Theme.Back };
            header.Height = 92;
            header.Controls.Add(lName); header.Controls.Add(lInfo); header.Controls.Add(lNotes); header.Controls.Add(headButtons);

            var capture = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 50, BackColor = Theme.Panel, WrapContents = false, Padding = new Padding(6, 0, 6, 0) };
            capture.Controls.Add(dot); capture.Controls.Add(sensorText);
            capture.Controls.Add(new Label { Text = "Take:", AutoSize = true, Margin = new Padding(4, 12, 0, 0), ForeColor = Theme.Dim });
            mode.Items.Add("Single X-ray"); mode.Items.Add("Several in a row");
            foreach (var t in Teeth.Templates) mode.Items.Add(t.Name);
            mode.SelectedIndex = 0;
            mode.SelectedIndexChanged += (s, e) => ModeChanged();
            capture.Controls.Add(mode);
            toothBtn = Theme.Btn("Tooth: not set", (s, e) => PickTooth()); toothBtn.Margin = new Padding(3, 8, 3, 3);
            capture.Controls.Add(toothBtn);
            autoFile.Checked = S.AutoFile;
            autoFile.CheckedChanged += (s, e) => { S.AutoFile = autoFile.Checked; S.Save(); };
            new ToolTip().SetToolTip(autoFile, "When on, every new X-ray from the sensor goes straight into the patient open here.\nWhen off (or no patient is open) it goes to the Inbox.");
            capture.Controls.Add(autoFile);
            var import = Theme.Btn("Import ▾", null); import.Margin = new Padding(12, 8, 3, 3);
            var im = new ContextMenuStrip();
            im.Items.Add("X-ray files…", null, (s, e) => ImportFiles());
            im.Items.Add("KP Dental X-rays from the last day → Inbox", null, (s, e) => ImportRecent(1));
            im.Items.Add("KP Dental X-rays from the last 30 days → Inbox", null, (s, e) => ImportRecent(30));
            im.Items.Add("All KP Dental X-rays (archive) → Inbox", null, (s, e) => ImportRecent(0));
            import.Click += (s, e) =>
            {
                bool kpMode = Store.Lib.IsKp;
                for (int i = 1; i < im.Items.Count; i++) im.Items[i].Visible = !kpMode;   // KP's own files are already in the list
                im.Show(import, 0, import.Height);
            };
            capture.Controls.Add(import);
            var set = Theme.Btn("Settings", (s, e) => OpenSettings()); set.Margin = new Padding(3, 8, 3, 3);
            capture.Controls.Add(set);
            updateLink.LinkClicked += (s, e) => InstallUpdate(false);
            capture.Controls.Add(updateLink);

            var sHead = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, WrapContents = false };
            sHead.Controls.Add(seriesTitle);
            sHead.Controls.Add(Theme.Btn("Start a new series", (s, e) => { activeSeries = null; nextSlot = 0; ShowSeries(); }));
            var earlier = Theme.Btn("Earlier series ▾", null);
            earlier.Click += (s, e) => EarlierSeriesMenu().Show(earlier, 0, earlier.Height);
            sHead.Controls.Add(earlier);
            sHead.Controls.Add(new Label { Text = "Click a box to (re)take that one next. Double-click to view.", AutoSize = true, ForeColor = Theme.Dim, Font = Theme.Small, Margin = new Padding(10, 14, 0, 0) });
            seriesPanel.Controls.Add(mount); seriesPanel.Controls.Add(sHead);

            right.Controls.Add(thumbs); right.Controls.Add(seriesPanel); right.Controls.Add(capture); right.Controls.Add(header);
            Controls.Add(right); Controls.Add(left);

            thumbMenu.Opening += (s, e) => BuildThumbMenu(e);
        }

        // ------------------------------------------------------------------ patients list
        void FillPatients()
        {
            var keep = patients.SelectedItem;
            patients.BeginUpdate();
            patients.Items.Clear();
            patients.Items.Add(Inbox);
            foreach (var p in Store.Search(search.Text, sort)) patients.Items.Add(p);
            patients.EndUpdate();
            if (keep is Patient) { var id = ((Patient)keep).Id; for (int i = 1; i < patients.Items.Count; i++) if (((Patient)patients.Items[i]).Id == id) { patients.SelectedIndex = i; break; } }
            else if (keep == Inbox) patients.SelectedIndex = 0;
        }

        void DrawPatient(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var item = patients.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(sel ? Theme.Accent : Theme.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
            var r1 = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 5, e.Bounds.Width - 16, 22);
            var r2 = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 27, e.Bounds.Width - 16, 18);
            if (item == Inbox)
            {
                int n = Store.ImagesOf("").Count;
                TextRenderer.DrawText(e.Graphics, "Inbox" + (n > 0 ? "  (" + n + ")" : ""), Theme.UiFont, r1, n > 0 ? Theme.Orange : Theme.Text, TextFormatFlags.Left);
                TextRenderer.DrawText(e.Graphics, "X-rays not filed to a patient yet", Theme.Small, r2, sel ? Theme.Text : Theme.Dim, TextFormatFlags.Left);
                return;
            }
            var p = (Patient)item;
            TextRenderer.DrawText(e.Graphics, p.Name, Theme.UiFont, r1, Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            string sub = "#" + p.Code + (p.AgeText != "" ? "   " + p.AgeText + " y" : "") + (p.Phone1 != "" ? "   " + p.Phone1 : "");
            TextRenderer.DrawText(e.Graphics, sub, Theme.Small, r2, sel ? Theme.Text : Theme.Dim, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        void SelectInboxOrNone()
        {
            if (Store.ImagesOf("").Count > 0) patients.SelectedIndex = 0;
            else { current = null; inboxSelected = false; ShowPatient(); }
        }

        void PatientChosen()
        {
            var item = patients.SelectedItem;
            var before = current;
            inboxSelected = item == Inbox;
            current = item as Patient;
            if (before == null || current == null || before.Id != current.Id) { activeSeries = null; nextSlot = 0; pendingTeeth = ""; }
            if (current == null && IsSeriesMode) mode.SelectedIndex = 0;
            ShowPatient();
        }

        void NewPatient()
        {
            using (var f = new PatientForm(null))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                search.Text = "";
                FillPatients();
                SelectPatient(f.P);
            }
        }

        void SelectPatient(Patient p)
        {
            for (int i = 1; i < patients.Items.Count; i++)
                if (((Patient)patients.Items[i]).Id == p.Id) { patients.SelectedIndex = i; return; }
        }

        void EditPatient()
        {
            if (current == null) return;
            using (var f = new PatientForm(Store.GetPatient(current.Id)))
                if (f.ShowDialog(this) == DialogResult.OK) { current = f.P; FillPatients(); ShowPatient(); }
        }

        // ------------------------------------------------------------------ right side
        void ShowPatient()
        {
            headButtons.Controls.Clear();
            if (inboxSelected)
            {
                lName.Text = "Inbox"; lNotes.Text = "";
                lInfo.Text = "New X-rays land here when no patient is open (or Auto is off). Right-click an X-ray to file it.";
                headButtons.Controls.Add(Theme.Btn("File all to a patient…", (s, e) => FileAll()));
            }
            else if (current != null)
            {
                var p = current;
                lName.Text = p.Name;
                var bits = new List<string> { "#" + p.Code };
                if (p.AgeText != "") bits.Add(p.AgeText + " years");
                if (p.Gender != "") bits.Add(p.Gender);
                if (p.Phone1 != "") bits.Add(p.Phone1);
                if (p.Phone2 != "") bits.Add(p.Phone2);
                if (p.Email != "") bits.Add(p.Email);
                if (p.Address != "") bits.Add(p.Address);
                lInfo.Text = string.Join("   •   ", bits);
                string n = (p.Notes ?? "").Replace("\r", " ").Replace("\n", "  ");
                string h = (p.MedicalHistory ?? "").Replace("\r", " ").Replace("\n", "  ");
                lNotes.Text = (h != "" ? "⚕ " + h + "    " : "") + (n != "" ? "✎ " + n : "");
                lNotes.Width = Math.Max(200, Width - 760);
                headButtons.Controls.Add(Theme.Btn("Edit", (s, e) => EditPatient()));
                headButtons.Controls.Add(Theme.Btn("Notes", (s, e) => EditNotes()));
                var rem = Theme.Btn(showRemoved ? "Hide removed" : "Show removed", (s, e) => { showRemoved = !showRemoved; ShowPatient(); });
                headButtons.Controls.Add(rem);
            }
            else
            {
                lName.Text = "No patient open"; lNotes.Text = "";
                lInfo.Text = "Choose or add a patient on the left. X-rays taken now go to the Inbox.";
            }
            Theme.Apply(headButtons);
            ShowSeries();
            ShowThumbs();
            UpdateToothButton();
        }

        List<XImage> CurrentImages()
        {
            if (inboxSelected) return Store.ImagesOf("");
            if (current == null) return new List<XImage>();
            return Store.ImagesOf(current.Id, showRemoved);
        }

        void ShowThumbs()
        {
            thumbs.SuspendLayout();
            foreach (Control c in thumbs.Controls.Cast<Control>().ToList()) c.Dispose();
            thumbs.Controls.Clear();
            var list = CurrentImages();
            if (list.Count == 0)
            {
                thumbs.Controls.Add(new Label
                {
                    AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(10),
                    Text = current != null ? "No X-rays yet. Take one with the sensor: it appears here by itself." : inboxSelected ? "The Inbox is empty." : ""
                });
            }
            string lastDay = null;
            foreach (var x in list)
            {
                string day = x.TakenAt.ToString("dddd dd MMMM yyyy");
                if (day != lastDay)
                {
                    var h = new Label { Text = day, AutoSize = true, ForeColor = Theme.Accent, Font = new Font("Segoe UI Semibold", 10.5f), Margin = new Padding(6, lastDay == null ? 4 : 16, 6, 2) };
                    thumbs.Controls.Add(h);
                    thumbs.SetFlowBreak(h, true);
                    if (thumbs.Controls.Count > 1) thumbs.SetFlowBreak(thumbs.Controls[thumbs.Controls.Count - 2], true);
                    lastDay = day;
                }
                var t = new ThumbCtl(x) { ContextMenuStrip = thumbMenu, Newest = (DateTime.Now - x.TakenAt).TotalMinutes < 2 };
                t.DoubleClick += (s, e) => OpenViewer(((ThumbCtl)s).Img.Id);
                thumbs.Controls.Add(t);
            }
            thumbs.ResumeLayout();
        }

        void QueueRefresh()
        {
            if (refreshQueued) return;
            refreshQueued = true;
            BeginInvoke((Action)(() =>
            {
                refreshQueued = false;
                FillPatients();
                if (current != null) { var fresh = Store.GetPatient(current.Id); if (fresh != null) { current = fresh; } }
                patients.Invalidate();
                ShowThumbs();
                if (seriesPanel.Visible) FillMount();
                if (viewer != null && !viewer.IsDisposed) viewer.Refresh(ViewerList());
            }));
        }

        // ------------------------------------------------------------------ capture modes
        bool IsSeriesMode { get { return mode.SelectedIndex >= 2; } }
        Template CurrentTemplate { get { return IsSeriesMode ? Teeth.Templates[mode.SelectedIndex - 2] : null; } }

        void ModeChanged()
        {
            if (IsSeriesMode && current == null)
            {
                MessageBox.Show(this, "Open a patient first, then choose the series.", "Series");
                mode.SelectedIndex = 0; return;
            }
            if (activeSeries != null && (CurrentTemplate == null || activeSeries.Template != CurrentTemplate.Id)) activeSeries = null;
            nextSlot = activeSeries == null ? 0 : FirstEmpty(0);
            ShowSeries();
            UpdateToothButton();
        }

        void ShowSeries()
        {
            bool on = IsSeriesMode && current != null;
            seriesPanel.Visible = on;
            if (!on) return;
            var tpl = CurrentTemplate;
            seriesPanel.Height = tpl.Rows == 1 ? 300 : 520;
            mount.SuspendLayout();
            foreach (Control c in mount.Controls.Cast<Control>().ToList()) c.Dispose();
            mount.Controls.Clear(); mount.ColumnStyles.Clear(); mount.RowStyles.Clear();
            mount.ColumnCount = tpl.Cols; mount.RowCount = tpl.Rows;
            for (int c = 0; c < tpl.Cols; c++) mount.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / tpl.Cols));
            for (int r = 0; r < tpl.Rows; r++) mount.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / tpl.Rows));
            for (int i = 0; i < tpl.Slots.Count; i++)
            {
                var sl = tpl.Slots[i];
                var ctl = new SlotCtl(i, sl);
                ctl.MouseClick += (s, e) => { nextSlot = ((SlotCtl)s).Index; FillMount(); };
                ctl.DoubleClick += (s, e) => { var im = ((SlotCtl)s).Img; if (im != null) OpenViewer(im.Id); };
                mount.Controls.Add(ctl, sl.Col, sl.Row);
            }
            mount.ResumeLayout();
            FillMount();
        }

        void FillMount()
        {
            var tpl = CurrentTemplate; if (tpl == null) return;
            var imgs = activeSeries == null ? new List<XImage>() : Store.ImagesOfSeries(activeSeries.Id);
            foreach (SlotCtl c in mount.Controls.OfType<SlotCtl>())
            {
                c.Img = imgs.Where(x => x.Slot == c.Index).OrderByDescending(x => x.Taken).FirstOrDefault();
                c.Next = c.Index == nextSlot;
                c.Invalidate();
            }
            int done = imgs.Select(x => x.Slot).Where(s => s >= 0).Distinct().Count();
            seriesTitle.Text = tpl.Name + ":  " + (activeSeries == null ? "new series – starts with the next X-ray" :
                "started " + StartedText(activeSeries) + "   •   " + done + " of " + tpl.Slots.Count + " taken") +
                (nextSlot < 0 ? "   •   complete" : "");
        }

        static string StartedText(Series s) { DateTime d; return Store.TryDateTime(s.Started, out d) ? d.ToString("dd/MM/yyyy h:mm tt") : s.Started; }

        int FirstEmpty(int from)
        {
            var tpl = CurrentTemplate; if (tpl == null) return -1;
            var taken = activeSeries == null ? new HashSet<int>() : new HashSet<int>(Store.ImagesOfSeries(activeSeries.Id).Select(x => x.Slot));
            for (int k = 0; k < tpl.Slots.Count; k++) { int i = (from + k) % tpl.Slots.Count; if (!taken.Contains(i)) return i; }
            return -1;
        }

        ContextMenuStrip EarlierSeriesMenu()
        {
            var m = new ContextMenuStrip();
            if (current == null) return m;
            foreach (var s in Store.SeriesOf(current.Id))
            {
                var tpl = Teeth.Get(s.Template); if (tpl == null) continue;
                var series = s;
                DateTime d; Store.TryDateTime(s.Started, out d);
                m.Items.Add(tpl.Name + "  –  " + d.ToString("dd/MM/yyyy h:mm tt") + "  (" + Store.ImagesOfSeries(s.Id).Count + " X-rays)", null, (a, b) =>
                {
                    activeSeries = series;
                    int idx = Teeth.Templates.IndexOf(tpl) + 2;
                    if (mode.SelectedIndex != idx) { mode.SelectedIndex = idx; activeSeries = series; }
                    nextSlot = FirstEmpty(0);
                    ShowSeries();
                });
            }
            if (m.Items.Count == 0) m.Items.Add("No earlier series for this patient").Enabled = false;
            return m;
        }

        void PickTooth()
        {
            if (IsSeriesMode) { MessageBox.Show(this, "In a series the teeth come from the box marked Next. Click another box to change it.", "Tooth"); return; }
            using (var f = new ToothPicker(pendingTeeth, "Tooth for the next X-ray"))
                if (f.ShowDialog(this) == DialogResult.OK) { pendingTeeth = f.Teeth; UpdateToothButton(); }
        }

        void UpdateToothButton()
        {
            if (IsSeriesMode) { toothBtn.Text = "Tooth: from series"; toothBtn.Enabled = false; return; }
            toothBtn.Enabled = true;
            toothBtn.Text = pendingTeeth == "" ? "Tooth: not set" : "Tooth: " + pendingTeeth;
            toothBtn.ForeColor = pendingTeeth == "" ? Theme.Dim : Theme.Text;
        }

        // ------------------------------------------------------------------ sensor
        void ShowState(SensorState st)
        {
            switch (st)
            {
                case SensorState.Ready: dot.ForeColor = Theme.Green; sensorText.Text = "Sensor ready"; break;
                case SensorState.Preparing: dot.ForeColor = Theme.Orange; sensorText.Text = "Sensor preparing"; break;
                case SensorState.Captured: dot.ForeColor = Theme.Red; sensorText.Text = "X-ray received"; break;
                case SensorState.KpClosed: dot.ForeColor = Theme.Grey; sensorText.Text = "KP Dental is closed"; break;
                default: dot.ForeColor = Theme.Grey; sensorText.Text = kp != null && kp.Watching ? "Waiting for X-rays" : "Not watching KP Dental"; break;
            }
        }

        /// <summary>Works out the teeth and series box for the next X-ray of this patient.</summary>
        void PlanCapture(Patient p, out string teeth, out bool bw, out string seriesId, out int slot)
        {
            teeth = pendingTeeth; seriesId = ""; slot = -1; bw = false;
            var tpl = CurrentTemplate;
            if (p != null && tpl != null && nextSlot >= 0)
            {
                if (activeSeries == null || activeSeries.PatientId != p.Id) activeSeries = Store.NewSeries(p.Id, tpl.Id);
                var sl = tpl.Slots[nextSlot];
                teeth = sl.Teeth; bw = sl.Bitewing; seriesId = activeSeries.Id; slot = nextSlot;
                // a retake: the earlier X-ray of that box stays in the patient's list but leaves the mount
                int s0 = slot;
                foreach (var old in Store.ImagesOfSeries(activeSeries.Id).Where(x => x.Slot == s0).ToList()) { old.Slot = -1; Store.Update(old); }
            }
            else if (tpl != null) teeth = "";
        }

        void OnNewXray(string path)
        {
            lastXray = DateTime.Now;
            Patient p = S.AutoFile && !inboxSelected ? current : null;
            string teeth, seriesId; int slot; bool bw;
            PlanCapture(p, out teeth, out bw, out seriesId, out slot);
            int rot; bool flip;
            Teeth.Orientation(teeth, bw, S, out rot, out flip);
            XImage x;
            try
            {
                x = Store.AddImage(path, p != null ? p.Id : "", DateTime.Now, i => { i.Teeth = teeth; i.SeriesId = seriesId; i.Slot = slot; i.Rotation = rot; i.FlipH = flip; });
            }
            catch (Exception ex)
            {
                Log.Write("Could not save the new X-ray " + path, ex);
                Balloon("A new X-ray could not be saved: " + ex.Message + ". It is still in KP Dental.");
                return;
            }
            if (p == null)
            {
                Balloon(current == null || inboxSelected ? "New X-ray put in the Inbox (no patient open)." : "New X-ray put in the Inbox (Auto is off).");
                patients.Invalidate();
            }
            Arrived(x, p, slot);
        }

        /// <summary>KP Dental saved an X-ray into its own folder (KP keeps driving the sensor).
        /// It goes to the patient open here; if none is open here, the patient KP chose is opened.</summary>
        void OnKpXray(XImage x)
        {
            lastXray = DateTime.Now;
            Patient p = S.AutoFile && !inboxSelected ? current : null;
            if (p == null)
            {
                p = Store.GetPatient(x.PatientId);
                if (p != null) { search.Text = ""; FillPatients(); SelectPatient(p); }
            }
            else if (x.PatientId != p.Id && !x.Id.StartsWith("kpf:"))
            {
                var from = Store.GetPatient(x.PatientId);
                Log.Write("KP saved X-ray " + x.Id + " to patient " + x.PatientId + "; moving it to the patient open here (" + p.Id + ")");
                Balloon("X-ray moved from KP's patient \"" + (from != null ? from.Name : x.PatientId) + "\" to " + p.Name + ".");
                x.PatientId = p.Id;
            }
            string teeth, seriesId; int slot; bool bw;
            PlanCapture(p, out teeth, out bw, out seriesId, out slot);
            if (teeth != "")
            {
                int rot; bool flip;
                Teeth.Orientation(teeth, bw, S, out rot, out flip);
                x.Teeth = teeth;
                if (S.AutoRotate) { x.Rotation = rot; x.FlipH = flip; }
            }
            x.SeriesId = seriesId; x.Slot = slot;
            try { Store.Update(x); }
            catch (Exception ex) { Log.Write("Could not label the new KP X-ray", ex); Balloon("The new X-ray is in KP Dental, but its tooth label couldn't be saved: " + ex.Message); }
            Arrived(x, p, slot);
        }

        void Arrived(XImage x, Patient p, int slot)
        {
            if (slot >= 0) nextSlot = FirstEmpty(slot + 1);
            else if (mode.SelectedIndex == 0) pendingTeeth = "";
            UpdateToothButton();
            if (slot >= 0) FillMount();
            if (slot >= 0 && nextSlot < 0) Balloon("Series complete.");
            QueueRefresh();
            if (S.ShowNewBig) OpenViewer(x.Id);
            if (S.BringToFront)
            {
                if (viewer != null && viewer.Visible) Front(viewer);
                else ShowMe();
            }
            else if (!Visible) Balloon("New X-ray" + (p != null ? " for " + p.Name : ""));
        }

        void UpdateTitle()
        {
            Text = "Elhattab X-Ray" + (Store.Lib != null && Store.Lib.IsKp ? "  —  " + Store.Lib.Title : "");
        }

        void EditNotes()
        {
            if (current == null) return;
            var p = Store.GetPatient(current.Id); if (p == null) return;
            using (var f = new Form { Text = "Notes – " + p.Name, Font = Theme.UiFont, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MinimizeBox = false, ClientSize = new Size(560, 430), AutoScaleMode = AutoScaleMode.Dpi })
            {
                var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(12) };
                t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
                t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
                var med = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = p.MedicalHistory };
                var notes = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = p.Notes };
                t.Controls.Add(new Label { Text = "Medical history (allergies, conditions, medicines)", AutoSize = true });
                t.Controls.Add(med);
                t.Controls.Add(new Label { Text = "Notes", AutoSize = true, Margin = new Padding(0, 8, 0, 0) });
                t.Controls.Add(notes);
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 50, Padding = new Padding(8) };
                var ok = Theme.Btn("Save", (s, e) => f.DialogResult = DialogResult.OK, 100);
                bar.Controls.Add(ok); bar.Controls.Add(Theme.Btn("Cancel", (s, e) => f.DialogResult = DialogResult.Cancel, 100));
                f.Controls.Add(t); f.Controls.Add(bar);
                Theme.Apply(f);
                if (f.ShowDialog(this) != DialogResult.OK) return;
                p.MedicalHistory = med.Text.Trim(); p.Notes = notes.Text.Trim();
                try { Store.SavePatient(p); current = p; ShowPatient(); }
                catch (Exception ex) { Log.Write("Notes not saved", ex); MessageBox.Show(this, "The notes could not be saved: " + ex.Message, "Notes"); }
            }
        }

        /// <summary>Offers to bring back the patients KP Dental lost when it was reinstalled, from KP's own hourly backup.</summary>
        void AskRecovery(bool fromUser)
        {
            var kl = Store.Lib as KpLibrary; if (kl == null) return;
            Cursor = Cursors.WaitCursor;
            Task.Run(() => kl.PlanRecovery()).ContinueWith(t => OnUi(() =>
            {
                Cursor = Cursors.Default;
                S.KpRecoveryAsked = true; S.Save();
                if (t.IsFaulted) { Log.Write("Recovery check failed", t.Exception.GetBaseException()); if (fromUser) MessageBox.Show(this, "Could not read KP's backups: " + t.Exception.GetBaseException().Message, "Recover"); return; }
                var plan = t.Result;
                if (plan == null || plan.Patients == 0)
                {
                    if (fromUser) MessageBox.Show(this, "KP's database already has every patient from its backups. Nothing to recover.", "Recover");
                    return;
                }
                string q = "KP Dental's own backup (" + plan + ") has " + plan.Patients + " patients and " + plan.Images + " X-rays that KP's current database is missing" +
                           (plan.MissingFiles > 0 ? " (" + plan.MissingFiles + " more X-ray records have no file any more)" : "") +
                           ".\n\nAdd them back into KP Dental, with their names, ages, phones, teeth and notes?\n\nNothing in KP's current data is changed or removed, and KP's database is backed up first.";
                if (MessageBox.Show(this, q, "Recover old KP patients", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Cursor = Cursors.WaitCursor;
                Task.Run(() => kl.Recover(plan)).ContinueWith(t2 => OnUi(() =>
                {
                    Cursor = Cursors.Default;
                    if (t2.IsFaulted) { Log.Write("Recovery failed", t2.Exception.GetBaseException()); MessageBox.Show(this, "Recovery failed, nothing was changed: " + t2.Exception.GetBaseException().Message, "Recover"); return; }
                    FillPatients();
                    MessageBox.Show(this, t2.Result + ".", "Recover");
                }));
            }));
        }

        public void RecoverNow() { AskRecovery(true); }

        // ------------------------------------------------------------------ viewer
        List<XImage> ViewerList()
        {
            return CurrentImages();
        }

        void OpenViewer(string imageId)
        {
            var img = Store.GetImage(imageId);
            if (img == null) return;
            List<XImage> list;
            if (img.PatientId == "" ) list = Store.ImagesOf("");
            else list = Store.ImagesOf(img.PatientId, img.Hidden);
            int at = list.FindIndex(i => i.Id == imageId);
            if (at < 0) { list.Insert(0, img); at = 0; }
            if (viewer == null || viewer.IsDisposed)
            {
                viewer = new ViewerForm(S);
                viewer.FormClosed += (s, e) => { viewer = null; };
            }
            viewer.Show(list, at);
            if (!viewer.Visible) viewer.Show(this);
            Front(viewer);
        }

        static void Front(Form f)
        {
            if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Maximized;
            f.Activate(); f.BringToFront();
            f.TopMost = true; f.TopMost = false;
        }

        void ShowMe()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Maximized;
            Front(this);
        }

        // ------------------------------------------------------------------ X-ray menu
        XImage MenuImage()
        {
            var t = thumbMenu.SourceControl as ThumbCtl;
            return t == null ? null : Store.GetImage(t.Img.Id);
        }

        void BuildThumbMenu(System.ComponentModel.CancelEventArgs e)
        {
            thumbMenu.Items.Clear();
            var x = MenuImage();
            if (x == null) { e.Cancel = true; return; }
            thumbMenu.Items.Add("Open", null, (s, a) => OpenViewer(x.Id));
            thumbMenu.Items.Add("Which teeth…", null, (s, a) => LabelImage(x));
            thumbMenu.Items.Add("Note…", null, (s, a) => { string t = Ask.Text(this, "Note", "Note for this X-ray:", x.Note); if (t != null) { x.Note = t.Trim(); Store.Update(x); } });
            thumbMenu.Items.Add("Turn right", null, (s, a) => { x.Rotation = Settings.Norm(x.Rotation + 90); Store.Update(x); });
            thumbMenu.Items.Add("Turn left", null, (s, a) => { x.Rotation = Settings.Norm(x.Rotation - 90); Store.Update(x); });
            thumbMenu.Items.Add(new ToolStripSeparator());
            thumbMenu.Items.Add(x.PatientId == "" ? "File to a patient…" : "Move to another patient…", null, (s, a) => MoveImage(x));
            if (x.Hidden) thumbMenu.Items.Add("Put back in the list", null, (s, a) => { x.Hidden = false; Store.Update(x); });
            else thumbMenu.Items.Add("Remove from the list…", null, (s, a) =>
            {
                if (MessageBox.Show(this, "Remove this X-ray from the list?\n\nThe file is kept in the data folder and can be put back with \"Show removed\".", "Remove", MessageBoxButtons.OKCancel) == DialogResult.OK)
                { x.Hidden = true; Store.Update(x); }
            });
        }

        void LabelImage(XImage x)
        {
            using (var f = new ToothPicker(x.Teeth, "Which teeth does this X-ray show?"))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                bool untouched = x.Rotation == 0 && !x.FlipH;
                x.Teeth = f.Teeth;
                if (untouched) { int r; bool fl; Teeth.Orientation(x.Teeth, false, S, out r, out fl); x.Rotation = r; x.FlipH = fl; }
                Store.Update(x);
            }
        }

        void MoveImage(XImage x)
        {
            using (var f = new PatientPicker(x.PatientId == "" ? "File X-ray to…" : "Move X-ray to…"))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Chosen == null) return;
                x.PatientId = f.Chosen.Id; x.SeriesId = ""; x.Slot = -1;
                Store.Update(x);
                FillPatients();
            }
        }

        void FileAll()
        {
            var list = Store.ImagesOf("");
            if (list.Count == 0) return;
            using (var f = new PatientPicker("File all " + list.Count + " Inbox X-rays to…"))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Chosen == null) return;
                foreach (var x in list) { x.PatientId = f.Chosen.Id; Store.Update(x); }
                FillPatients();
                SelectPatient(f.Chosen);
            }
        }

        // ------------------------------------------------------------------ import
        void ImportFiles()
        {
            using (var d = new OpenFileDialog { Multiselect = true, Title = "Import X-rays", Filter = "X-ray pictures|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.dcm|All files|*.*", InitialDirectory = Directory.Exists(S.KpFolder) ? S.KpFolder : "" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string pid = current != null && !inboxSelected ? current.Id : "";
                int n = 0, bad = 0;
                foreach (var f in d.FileNames)
                {
                    try
                    {
                        if (!ImageLoader.Supported(f)) { bad++; continue; }
                        ImageLoader.Load(f);           // make sure it opens
                        Store.AddImage(f, pid, File.GetLastWriteTime(f), null);
                        n++;
                    }
                    catch (Exception ex) { bad++; Log.Write("Import failed " + f, ex); }
                }
                MessageBox.Show(this, n + " X-ray(s) imported" + (pid == "" ? " into the Inbox" : " for " + current.Name) + "." + (bad > 0 ? "\n" + bad + " file(s) could not be opened." : ""), "Import");
            }
        }

        void ImportRecent(int days)
        {
            if (!Directory.Exists(S.KpFolder)) { MessageBox.Show(this, "KP Dental's folder was not found: " + S.KpFolder, "Import"); return; }
            Cursor = Cursors.WaitCursor;
            string kpDir = S.KpFolder, dataDir = Store.DataDir;
            DateTime since = days > 0 ? DateTime.Now.AddDays(-days) : DateTime.MinValue;
            Task.Run(() =>
            {
                var found = new List<string>();
                foreach (var f in SafeFiles(kpDir))
                {
                    if (!ImageLoader.Supported(f) || f.IndexOf("thumb", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (f.StartsWith(dataDir, StringComparison.OrdinalIgnoreCase)) continue;
                    try { if (File.GetLastWriteTime(f) < since) continue; } catch { continue; }
                    if (!Store.HasSource(f)) found.Add(f);
                }
                return found;
            }).ContinueWith(t => OnUi(() =>
            {
                Cursor = Cursors.Default;
                if (t.IsFaulted) { MessageBox.Show(this, "Could not read KP Dental's folder: " + t.Exception.GetBaseException().Message, "Import"); return; }
                var found = t.Result;
                if (found.Count == 0) { MessageBox.Show(this, "No new X-rays found in KP Dental's folder.", "Import"); return; }
                if (MessageBox.Show(this, found.Count + " X-ray file(s) found that aren't here yet. Put them in the Inbox?\n\nKP Dental's files are copied, not moved.", "Import", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                int n = 0;
                foreach (var f in found)
                {
                    try { Store.AddImage(f, "", File.GetLastWriteTime(f), null); n++; }
                    catch (Exception ex) { Log.Write("Import failed " + f, ex); }
                }
                FillPatients(); patients.SelectedIndex = 0;
                MessageBox.Show(this, n + " X-ray(s) put in the Inbox. Right-click them to file each to a patient.", "Import");
            }));
        }

        static IEnumerable<string> SafeFiles(string root)
        {
            var dirs = new Stack<string>(); dirs.Push(root);
            while (dirs.Count > 0)
            {
                string d = dirs.Pop();
                string[] files = new string[0], subs = new string[0];
                try { files = Directory.GetFiles(d); subs = Directory.GetDirectories(d); } catch { }
                foreach (var f in files) yield return f;
                foreach (var s in subs) dirs.Push(s);
            }
        }

        // ------------------------------------------------------------------ settings, updates, closing
        void OpenSettings()
        {
            string oldData = S.DataDir, oldKp = S.KpFolder, oldKpData = S.KpDataDir; bool oldMirror = S.KpMirrorTeeth;
            using (var f = new SettingsForm(S))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                autoFile.Checked = S.AutoFile;
                bool recover = f.RecoverRequested;
                if (!string.Equals(oldKp, S.KpFolder, StringComparison.OrdinalIgnoreCase)) kp.Restart();
                if (!string.Equals(oldData, S.DataDir, StringComparison.OrdinalIgnoreCase) || !string.Equals(oldKpData ?? "", S.KpDataDir ?? "", StringComparison.OrdinalIgnoreCase) || oldMirror != S.KpMirrorTeeth)
                {
                    Store.Open(S.DataDir, S);
                    UpdateTitle();
                    kp.Restart();
                    if (Store.OpenError != null) { MessageBox.Show(this, "KP Dental's data folder can't be used:\n" + Store.OpenError, "Settings"); Store.OpenError = null; }
                    else if (Store.Lib.IsKp && !recover) AskRecovery(true);
                    current = null; activeSeries = null;
                    FillPatients(); SelectInboxOrNone();
                }
                if (recover && Store.Lib.IsKp) AskRecovery(true);
            }
        }

        async void CheckUpdate(bool fromUser)
        {
            var r = await Updater.CheckAndDownload();
            if (r.State == "ready")
            {
                if (!updateReady) Log.Write("Update " + r.Version + " downloaded; it installs by itself when the PC is idle");
                updateReady = true; updateLink.Text = "Update " + r.Version + " ready – installs when idle (click to install now)"; updateLink.Visible = true;
            }
            else if (fromUser) MessageBox.Show(this, r.Msg, "Updates");
        }

        void InstallUpdate(bool hidden)
        {
            if (hidden) { try { File.WriteAllText(StartHiddenFile, "1"); } catch { } }
            if (Updater.ApplyPending()) { reallyExit = true; Close(); }
        }

        void Closing_(object sender, FormClosingEventArgs e)
        {
            if (!reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                // keep running by the clock so new X-rays are still filed
                e.Cancel = true;
                if (viewer != null && !viewer.IsDisposed) viewer.Close();
                Hide();
                if (!hintShown) { hintShown = true; Balloon("Still running by the clock, so new X-rays keep being saved. Right-click the icon → Exit to close."); }
                return;
            }
            if (!reallyExit && updateReady) Updater.ApplyPending();
            kp.Stop();
            tray.Visible = false;
            Log.Write("App closed");
        }

        static class Idle
        {
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
            struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
            [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
            public static double Seconds()
            {
                var i = new LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(LASTINPUTINFO)) };
                if (!GetLastInputInfo(ref i)) return 0;
                return unchecked((uint)Environment.TickCount - i.dwTime) / 1000.0;
            }
        }

        void Balloon(string msg)
        {
            try { tray.ShowBalloonTip(5000, "Elhattab X-Ray", msg, ToolTipIcon.Info); } catch { }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (k == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
            if (k == (Keys.Control | Keys.N)) { NewPatient(); return true; }
            return base.ProcessCmdKey(ref msg, k);
        }
    }
}
