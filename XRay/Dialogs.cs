using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    public static class Theme
    {
        public static readonly Color Back = Color.FromArgb(30, 31, 34);
        public static readonly Color Panel = Color.FromArgb(43, 45, 49);
        public static readonly Color Field = Color.FromArgb(56, 58, 64);
        public static readonly Color Text = Color.FromArgb(235, 236, 240);
        public static readonly Color Dim = Color.FromArgb(160, 164, 172);
        public static readonly Color Accent = Color.FromArgb(38, 166, 154);
        public static readonly Color Orange = Color.FromArgb(245, 158, 11);
        public static readonly Color Green = Color.FromArgb(34, 197, 94);
        public static readonly Color Red = Color.FromArgb(239, 68, 68);
        public static readonly Color Grey = Color.FromArgb(120, 124, 132);

        public static Font UiFont = new Font("Segoe UI", 10f);
        public static Font Big = new Font("Segoe UI Semibold", 15f);
        public static Font Small = new Font("Segoe UI", 8.5f);

        public static void Apply(Control c)
        {
            if (c is TextBox || c is ComboBox || c is NumericUpDown || c is ListBox) c.BackColor = Field;
            else if (c is Form || c.BackColor == SystemColors.Control || c.BackColor == SystemColors.Window) c.BackColor = Back;
            if (c.ForeColor == SystemColors.ControlText || c.ForeColor == SystemColors.WindowText || c is TextBox || c is ComboBox) c.ForeColor = Text;
            if (c is Button)
            {
                var b = (Button)c;
                b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Field; b.BackColor = Panel; b.UseVisualStyleBackColor = false;
                b.Cursor = Cursors.Hand;
            }
            foreach (Control k in c.Controls) Apply(k);
        }

        public static Button Btn(string text, EventHandler click, int w = 0)
        {
            var b = new Button { Text = text, AutoSize = w == 0, Height = 32, Margin = new Padding(3), Padding = new Padding(6, 0, 6, 0) };
            if (w > 0) b.Width = w;
            if (click != null) b.Click += click;
            return b;
        }
    }

    /// <summary>Add / edit a patient.</summary>
    public class PatientForm : Form
    {
        public Patient P;
        readonly TextBox tCode = new TextBox(), tName = new TextBox(), tPhone1 = new TextBox(), tPhone2 = new TextBox(),
                         tAddress = new TextBox(), tEmail = new TextBox(), tNotes = new TextBox(), tMed = new TextBox();
        readonly CheckBox cBirth = new CheckBox { Text = "Birth date", AutoSize = true };
        readonly DateTimePicker dBirth = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Width = 140 };
        readonly NumericUpDown nAge = new NumericUpDown { Minimum = 0, Maximum = 120, Width = 70 };
        readonly ComboBox cGender = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };

        public PatientForm(Patient p)
        {
            bool isNew = p == null;
            P = p ?? new Patient { Code = Store.NewCode() };
            Text = isNew ? "New patient" : "Edit patient";
            Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(560, 640);

            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(14), AutoScroll = true };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Row(t, "Code", tCode);
            Row(t, "Name", tName);
            var ageRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            ageRow.Controls.Add(cBirth); ageRow.Controls.Add(dBirth);
            ageRow.Controls.Add(new Label { Text = "or age", AutoSize = true, Margin = new Padding(10, 6, 4, 0) });
            ageRow.Controls.Add(nAge);
            Row(t, "Born / age", ageRow);
            cGender.Items.AddRange(new object[] { "", "Male", "Female" });
            Row(t, "Gender", cGender);
            Row(t, "Phone 1", tPhone1);
            Row(t, "Phone 2", tPhone2);
            Row(t, "Address", tAddress);
            Row(t, "Email", tEmail);
            tMed.Multiline = true; tMed.Height = 60; tMed.ScrollBars = ScrollBars.Vertical;
            Row(t, "Medical history", tMed);
            tNotes.Multiline = true; tNotes.Height = 80; tNotes.ScrollBars = ScrollBars.Vertical;
            Row(t, "Notes", tNotes);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 50, Padding = new Padding(10, 6, 10, 6) };
            var ok = Theme.Btn("Save", (s, e) => SaveClose(), 100);
            var cancel = Theme.Btn("Cancel", (s, e) => { DialogResult = DialogResult.Cancel; }, 100);
            bar.Controls.Add(ok); bar.Controls.Add(cancel);
            Controls.Add(t); Controls.Add(bar);
            AcceptButton = ok; CancelButton = cancel;

            tCode.Text = P.Code; tName.Text = P.Name; tPhone1.Text = P.Phone1; tPhone2.Text = P.Phone2;
            tAddress.Text = P.Address; tEmail.Text = P.Email; tNotes.Text = P.Notes; tMed.Text = P.MedicalHistory;
            if (Store.Lib.IsKp)
            {
                tCode.ReadOnly = true; tCode.TabStop = false;
                if (isNew) tCode.Text = "given by KP Dental when saved";
            }
            cGender.SelectedItem = P.Gender ?? "";
            DateTime b;
            cBirth.Checked = Store.TryDate(P.BirthDate, out b);
            dBirth.Value = cBirth.Checked ? b : DateTime.Today.AddYears(-30);
            dBirth.Enabled = cBirth.Checked;
            int age; nAge.Value = int.TryParse(P.AgeText, out age) ? Math.Min(120, age) : 0;
            nAge.Enabled = !cBirth.Checked;
            cBirth.CheckedChanged += (s, e) => { dBirth.Enabled = cBirth.Checked; nAge.Enabled = !cBirth.Checked; };
            Theme.Apply(this);
            Shown += (s, e) => tName.Focus();
        }

        static void Row(TableLayoutPanel t, string label, Control c)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 9, 6, 0) });
            if (c is TextBox) c.Dock = DockStyle.Fill;
            c.Margin = new Padding(0, 4, 0, 4);
            t.Controls.Add(c);
        }

        void SaveClose()
        {
            string name = tName.Text.Trim(), code = tCode.Text.Trim();
            if (name == "") { MessageBox.Show(this, "Type the patient's name.", Text); tName.Focus(); return; }
            if (Store.Lib.IsKp) code = P.Code;
            else
            {
                if (code == "") code = Store.NewCode();
                if (Store.Patients.Any(x => x.Id != P.Id && string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase)))
                { MessageBox.Show(this, "Another patient already has code " + code + ".", Text); tCode.Focus(); return; }
            }
            P.Code = code; P.Name = name; P.Phone1 = tPhone1.Text.Trim(); P.Phone2 = tPhone2.Text.Trim();
            P.Address = tAddress.Text.Trim(); P.Email = tEmail.Text.Trim(); P.Notes = tNotes.Text.Trim(); P.MedicalHistory = tMed.Text.Trim();
            P.Gender = (cGender.SelectedItem as string) ?? "";
            if (cBirth.Checked) { P.BirthDate = dBirth.Value.ToString("yyyy-MM-dd"); P.AgeYears = 0; P.AgeOn = ""; }
            else { P.BirthDate = ""; P.AgeYears = (int)nAge.Value; P.AgeOn = DateTime.Today.ToString("yyyy-MM-dd"); }
            try { Store.SavePatient(P); }
            catch (Exception ex) { Log.Write("Patient not saved", ex); MessageBox.Show(this, "The patient could not be saved: " + ex.Message, Text); return; }
            DialogResult = DialogResult.OK;
        }
    }

    /// <summary>Tooth chart (FDI). Patient's right is on the left, as when facing the patient.</summary>
    public class ToothPicker : Form
    {
        public string Teeth = "";
        readonly List<CheckBox> boxes = new List<CheckBox>();
        readonly Panel adult = new Panel(), child = new Panel();

        public ToothPicker(string current, string title)
        {
            Text = title; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(790, 250);
            var sel = Teeth_.Parse(current);

            Build(adult, new[] { 18, 17, 16, 15, 14, 13, 12, 11, 21, 22, 23, 24, 25, 26, 27, 28 },
                         new[] { 48, 47, 46, 45, 44, 43, 42, 41, 31, 32, 33, 34, 35, 36, 37, 38 }, sel);
            Build(child, new[] { 55, 54, 53, 52, 51, 61, 62, 63, 64, 65 },
                         new[] { 85, 84, 83, 82, 81, 71, 72, 73, 74, 75 }, sel);
            adult.SetBounds(10, 40, 770, 120); child.SetBounds(10, 40, 770, 120);
            bool kid = sel.Count > 0 && sel.All(n => n / 10 >= 5);
            adult.Visible = !kid; child.Visible = kid;

            var tabs = new FlowLayoutPanel { Location = new Point(10, 4), AutoSize = true };
            var rA = new RadioButton { Text = "Permanent", AutoSize = true, Checked = !kid };
            var rC = new RadioButton { Text = "Primary", AutoSize = true, Checked = kid };
            rA.CheckedChanged += (s, e) => { adult.Visible = rA.Checked; child.Visible = !rA.Checked; };
            tabs.Controls.Add(rA); tabs.Controls.Add(rC);
            tabs.Controls.Add(new Label { Text = "    Right ←  → Left  (as seen facing the patient)", AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(10, 5, 0, 0) });

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 52, Padding = new Padding(10, 6, 10, 6) };
            var ok = Theme.Btn("OK", (s, e) => { Teeth = string.Join(" ", boxes.Where(b => b.Checked).Select(b => b.Text)); DialogResult = DialogResult.OK; }, 100);
            bar.Controls.Add(ok);
            bar.Controls.Add(Theme.Btn("Cancel", (s, e) => DialogResult = DialogResult.Cancel, 100));
            bar.Controls.Add(Theme.Btn("No tooth", (s, e) => { Teeth = ""; DialogResult = DialogResult.OK; }, 100));
            Controls.Add(adult); Controls.Add(child); Controls.Add(tabs); Controls.Add(bar);
            AcceptButton = ok;
            Theme.Apply(this);
            foreach (var b in boxes) Tint(b);
        }

        void Build(Panel p, int[] upper, int[] lower, List<int> sel)
        {
            int w = 46, h = 50, gap = 2;
            int total = upper.Length * (w + gap) + 14;
            int x0 = (770 - total) / 2;
            for (int r = 0; r < 2; r++)
            {
                var row = r == 0 ? upper : lower;
                for (int i = 0; i < row.Length; i++)
                {
                    int x = x0 + i * (w + gap) + (i >= row.Length / 2 ? 14 : 0);
                    var b = new CheckBox { Appearance = Appearance.Button, Text = row[i].ToString(), TextAlign = ContentAlignment.MiddleCenter, FlatStyle = FlatStyle.Flat };
                    b.SetBounds(x, 4 + r * (h + 8), w, h);
                    b.Checked = sel.Contains(row[i]);
                    b.CheckedChanged += (s, e) => Tint((CheckBox)s);
                    p.Controls.Add(b); boxes.Add(b);
                }
            }
        }

        static void Tint(CheckBox b)
        {
            b.BackColor = b.Checked ? Theme.Accent : Theme.Panel;
            b.ForeColor = Theme.Text;
            b.FlatAppearance.BorderColor = Theme.Field;
        }
    }

    // ToothPicker uses this name to avoid a clash with its own Teeth field
    static class Teeth_ { public static List<int> Parse(string s) { return ElhattabXRay.Teeth.Parse(s); } }

    /// <summary>Choose a patient (for filing Inbox X-rays or moving an X-ray).</summary>
    public class PatientPicker : Form
    {
        public Patient Chosen;
        readonly TextBox q = new TextBox { Dock = DockStyle.Top };
        readonly ListBox list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };

        public PatientPicker(string title)
        {
            Text = title; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(420, 480);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 50, Padding = new Padding(8) };
            var ok = Theme.Btn("Choose", (s, e) => Pick(), 100);
            bar.Controls.Add(ok);
            bar.Controls.Add(Theme.Btn("Cancel", (s, e) => DialogResult = DialogResult.Cancel, 100));
            bar.Controls.Add(Theme.Btn("New patient", (s, e) =>
            {
                using (var f = new PatientForm(null)) if (f.ShowDialog(this) == DialogResult.OK) { Chosen = f.P; DialogResult = DialogResult.OK; }
            }, 120));
            Controls.Add(list); Controls.Add(q); Controls.Add(bar);
            q.TextChanged += (s, e) => Fill();
            list.DoubleClick += (s, e) => Pick();
            list.Format += (s, e) => { var p = e.ListItem as Patient; if (p != null) e.Value = p.Name + "   #" + p.Code + (p.Phone1 != "" ? "   " + p.Phone1 : ""); };
            AcceptButton = ok;
            Theme.Apply(this);
            Fill();
        }

        void Fill() { list.DataSource = Store.Search(q.Text); }
        void Pick() { Chosen = list.SelectedItem as Patient; if (Chosen != null) DialogResult = DialogResult.OK; }
    }

    /// <summary>Settings window.</summary>
    public class SettingsForm : Form
    {
        readonly Settings S;
        readonly TextBox tData = new TextBox(), tKp = new TextBox(), tKpData = new TextBox();
        readonly ComboBox rU = Rot(), rL = Rot(), rB = Rot();
        readonly CheckBox cMirror = Chk("Mirror X-rays of the patient's left side"),
                          cAuto = Chk("File new X-rays into the open patient automatically"),
                          cBig = Chk("Open each new X-ray in the viewer"),
                          cFront = Chk("Come to the front when an X-ray arrives"),
                          cStart = Chk("Start KP Dental if it is closed"),
                          cRotate = Chk("Turn new X-rays by where the tooth is (upper / lower / bitewing)"),
                          cKpMirror = Chk("KP's tooth chart runs the other way (tick if teeth show on the wrong side)");
        public bool RecoverRequested;
        readonly NumericUpDown nMm = new NumericUpDown { DecimalPlaces = 4, Minimum = 0, Maximum = 1, Increment = 0.001m, Width = 110 };

        static ComboBox Rot()
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
            c.Items.AddRange(new object[] { "No turn", "90° right", "180°", "90° left" });
            return c;
        }
        static CheckBox Chk(string t) { return new CheckBox { Text = t, AutoSize = true }; }
        static int Deg(ComboBox c) { return c.SelectedIndex * 90; }

        public SettingsForm(Settings s)
        {
            S = s;
            Text = "Settings"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(680, 720);

            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(14), AutoScroll = true };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Add(t, "KP Dental data folder", tKpData, Theme.Btn("…", (a, b) => Browse(tKpData), 40));
            Note(t, "The folder that holds KP's sqlite and patients folders (for example Y:\\KP DATA e). When set, this app shows KP's patients and X-rays and saves patients, teeth and notes into KP too, so both programs show the same. Leave empty to keep this app's own list.");
            Wide(t, cKpMirror);
            var rec = Theme.Btn("Recover old KP patients from KP's backup…", (a, b) => { RecoverRequested = true; SaveClose(); });
            Wide(t, rec);
            Add(t, "This app's folder", tData, Theme.Btn("…", (a, b) => Browse(tData), 40));
            Note(t, "Inbox, display settings, measurements and series are kept here (and all X-rays when no KP data folder is set).");
            Add(t, "KP Dental folder", tKp, Theme.Btn("…", (a, b) => Browse(tKp), 40));
            Note(t, "New X-rays saved anywhere inside the KP Dental folder are picked up. KP Dental's own files are never changed.");
            Add(t, "Turn upper teeth", rU, null);
            Add(t, "Turn lower teeth", rL, null);
            Add(t, "Turn bitewings", rB, null);
            Wide(t, cMirror); Wide(t, cRotate);
            Note(t, "Tip: in the viewer, turn an X-ray the right way and press \"Use for all upper/lower\" to set these for you.");
            Wide(t, cAuto); Wide(t, cBig); Wide(t, cFront); Wide(t, cStart);
            Add(t, "mm per pixel", nMm, null);
            Note(t, "0 = not calibrated. Use Calibrate in the viewer on something of known length (e.g. a file's working length).");

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 50, Padding = new Padding(10, 6, 10, 6) };
            var ok = Theme.Btn("Save", (a, b) => SaveClose(), 100);
            bar.Controls.Add(ok);
            bar.Controls.Add(Theme.Btn("Cancel", (a, b) => DialogResult = DialogResult.Cancel, 100));
            bar.Controls.Add(Theme.Btn("Open log", (a, b) => { try { System.Diagnostics.Process.Start("notepad.exe", "\"" + Log.FilePath + "\""); } catch { } }, 100));
            Controls.Add(t); Controls.Add(bar);
            AcceptButton = ok;

            tData.Text = s.DataDir; tKp.Text = s.KpFolder; tKpData.Text = s.KpDataDir ?? "";
            cRotate.Checked = s.AutoRotate; cKpMirror.Checked = s.KpMirrorTeeth;
            rU.SelectedIndex = Settings.Norm(s.RotateUpper) / 90; rL.SelectedIndex = Settings.Norm(s.RotateLower) / 90; rB.SelectedIndex = Settings.Norm(s.RotateBitewing) / 90;
            cMirror.Checked = s.MirrorLeft; cAuto.Checked = s.AutoFile; cBig.Checked = s.ShowNewBig; cFront.Checked = s.BringToFront; cStart.Checked = s.StartKpIfClosed;
            nMm.Value = (decimal)Math.Min(1, Math.Max(0, s.MmPerPixel));
            Theme.Apply(this);
        }

        static void Add(TableLayoutPanel t, string label, Control c, Control extra)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 9, 6, 0) });
            if (c is TextBox) c.Dock = DockStyle.Fill;
            c.Margin = new Padding(0, 4, 0, 4);
            t.Controls.Add(c);
            if (extra != null) t.Controls.Add(extra); else t.Controls.Add(new Label { AutoSize = true });
        }
        static void Wide(TableLayoutPanel t, Control c) { c.Margin = new Padding(0, 6, 0, 2); t.Controls.Add(c); t.SetColumnSpan(c, 3); }
        static void Note(TableLayoutPanel t, string text)
        {
            var l = new Label { Text = text, AutoSize = true, MaximumSize = new Size(590, 0), ForeColor = Theme.Dim, Font = Theme.Small, Margin = new Padding(0, 0, 0, 8) };
            t.Controls.Add(l); t.SetColumnSpan(l, 3);
        }

        void Browse(TextBox t)
        {
            using (var d = new FolderBrowserDialog { SelectedPath = t.Text })
                if (d.ShowDialog(this) == DialogResult.OK) t.Text = d.SelectedPath;
        }

        void SaveClose()
        {
            string data = tData.Text.Trim(), kp = tKp.Text.Trim(), kpData = tKpData.Text.Trim().TrimEnd('\\');
            if (kpData != "" && !File.Exists(Path.Combine(kpData, "sqlite", "ypb.db")))
            { MessageBox.Show(this, "That folder isn't KP Dental's data folder: it has no sqlite\\ypb.db inside.", Text); RecoverRequested = false; return; }
            if (RecoverRequested && kpData == "") { MessageBox.Show(this, "Choose KP Dental's data folder first.", Text); RecoverRequested = false; return; }
            if (data == "") { MessageBox.Show(this, "Choose a data folder.", Text); return; }
            if ((kp != "" && data.StartsWith(kp, StringComparison.OrdinalIgnoreCase)) || (kpData != "" && data.StartsWith(kpData, StringComparison.OrdinalIgnoreCase)))
            { MessageBox.Show(this, "The data folder can't be inside KP Dental's folder.", Text); return; }
            try { Directory.CreateDirectory(data); } catch (Exception ex) { MessageBox.Show(this, "Can't use that data folder: " + ex.Message, Text); return; }
            S.DataDir = data; S.KpFolder = kp; S.KpDataDir = kpData; S.AutoRotate = cRotate.Checked; S.KpMirrorTeeth = cKpMirror.Checked;
            S.RotateUpper = Deg(rU); S.RotateLower = Deg(rL); S.RotateBitewing = Deg(rB);
            S.MirrorLeft = cMirror.Checked; S.AutoFile = cAuto.Checked; S.ShowNewBig = cBig.Checked; S.BringToFront = cFront.Checked; S.StartKpIfClosed = cStart.Checked;
            S.MmPerPixel = (double)nMm.Value;
            S.Save();
            DialogResult = DialogResult.OK;
        }
    }

    public static class Ask
    {
        /// <summary>Simple one-line text question. Returns null if cancelled.</summary>
        public static string Text(IWin32Window owner, string title, string question, string value)
        {
            using (var f = new Form { Text = title, Font = Theme.UiFont, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, ClientSize = new Size(420, 140), AutoScaleMode = AutoScaleMode.Dpi })
            {
                var l = new Label { Text = question, AutoSize = true, Location = new Point(12, 12), MaximumSize = new Size(396, 0) };
                var t = new TextBox { Text = value ?? "", Location = new Point(12, 48), Width = 396 };
                var ok = Theme.Btn("OK", (s, e) => f.DialogResult = DialogResult.OK, 90); ok.Location = new Point(222, 92);
                var c = Theme.Btn("Cancel", (s, e) => f.DialogResult = DialogResult.Cancel, 90); c.Location = new Point(318, 92);
                f.Controls.AddRange(new Control[] { l, t, ok, c });
                f.AcceptButton = ok; f.CancelButton = c;
                Theme.Apply(f);
                return f.ShowDialog(owner) == DialogResult.OK ? t.Text : null;
            }
        }
    }
}
