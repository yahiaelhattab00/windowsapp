using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Add / edit a patient.</summary>
    public class PatientForm : Form
    {
        public Patient P;
        public Patient Existing;     // set when the user chose the patient who was already here
        readonly TextBox tCode = new TextBox(), tName = new TextBox(), tPhone1 = new TextBox(), tPhone2 = new TextBox(),
                         tAddress = new TextBox(), tEmail = new TextBox(), tNotes = new TextBox(), tMed = new TextBox();
        readonly CheckBox cBirth = new CheckBox { Text = "Birth date", AutoSize = true };
        readonly DateTimePicker dBirth = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Width = 140 };
        readonly NumericUpDown nAge = new NumericUpDown { Minimum = 0, Maximum = 120, Width = 70 };
        readonly ComboBox cGender = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };

        public PatientForm(Patient p, string presetName = null, string presetPhone = null)
        {
            bool isNew = p == null;
            P = p ?? new Patient { Code = Settings.Current == null || Settings.Current.SuggestCode ? Store.NewCode() : "" };
            Text = isNew ? "New patient" : "Edit patient";
            Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(560, 640);

            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(14), AutoScroll = true };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            // the patient code is kept behind the scenes (KP gives it), not shown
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

            if (isNew && !string.IsNullOrEmpty(presetName)) P.Name = presetName;
            if (isNew && !string.IsNullOrEmpty(presetPhone)) P.Phone1 = presetPhone;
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
            // one last check for the same patient (same name, or same phone number)
            if (Store.GetPatient(P.Id) == null)
            {
                string nn = Store.Norm(name), ph = Store.PhoneDigits(tPhone1.Text), ph2 = Store.PhoneDigits(tPhone2.Text);
                Func<string, string, bool> samePhone = (a, b) => a.Length >= 7 && b.Length >= 7 && a.Substring(a.Length - 7) == b.Substring(b.Length - 7);
                var twin = Store.Patients.FirstOrDefault(x => Store.Norm(x.Name) == nn ||
                    new[] { ph, ph2 }.Any(a => samePhone(a, Store.PhoneDigits(x.Phone1)) || samePhone(a, Store.PhoneDigits(x.Phone2))));
                if (twin != null && MessageBox.Show(this, "This looks like a patient who is already here:\n\n" + twin.Name + (twin.Phone1 != "" ? "   " + twin.Phone1 : "") +
                        "\n\nAdd a new patient anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                { Existing = twin; DialogResult = DialogResult.Abort; return; }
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

    /// <summary>New patient, step 1: look for the patient first so nobody is added twice (like the Elhattab One app).</summary>
    public class FindPatientForm : Form
    {
        public Patient Chosen;          // an existing patient was picked
        public bool AddNew;             // add a new one with NewName / NewPhone
        public string NewName = "", NewPhone = "";
        readonly Field box = new Field("", false) { Placeholder = "Type the patient's name or phone number" };
        readonly FlowLayoutPanel list = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        readonly Label head = new Label { AutoSize = false, Height = 26 };
        readonly Pill add;
        readonly Timer wait = new Timer { Interval = 200 };

        public FindPatientForm()
        {
            Text = "New patient"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(640, 620);
            BackColor = Theme.Back;

            var title = new Label { Text = "Is the patient already here?", Font = new Font("Segoe UI Semibold", 15f), ForeColor = Theme.Text, AutoSize = true, Location = new Point(22, 18) };
            var sub = new Label { Text = "Search first. Pick the patient if they are in the list, or add them as new.", Font = Theme.Small, ForeColor = Theme.Dim, AutoSize = true, Location = new Point(24, 52) };
            box.SetBounds(22, 82, 596, 46); box.Box.Font = new Font("Segoe UI", 12f); box.BackColor = Theme.Back;
            head.SetBounds(24, 140, 590, 24); head.Font = Theme.Caps; head.ForeColor = Theme.Dim;
            list.SetBounds(16, 166, 610, 360); list.BackColor = Theme.Back;
            add = Theme.Btn("Add as a new patient", (s, e) => DoAdd(), 0, true);
            add.Glyph = "\uE8FA"; add.Height = 46; add.Font = new Font("Segoe UI Semibold", 11f); add.AutoWidth(); add.Location = new Point(22, 548);
            var cancel = Theme.Btn("Cancel", (s, e) => DialogResult = DialogResult.Cancel, 100); cancel.Height = 46; cancel.Location = new Point(518, 548);
            Controls.AddRange(new Control[] { title, sub, box, head, list, add, cancel });
            CancelButton = cancel;
            wait.Tick += (s, e) => { wait.Stop(); Fill(); };
            box.Box.TextChanged += (s, e) => { wait.Stop(); wait.Start(); };
            box.Box.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; var first = list.Controls.OfType<MatchRow>().FirstOrDefault(); if (first != null && first.Strong) Pick(first.P); else DoAdd(); }
                if (e.KeyCode == Keys.Down) { var first = list.Controls.OfType<MatchRow>().FirstOrDefault(); if (first != null) first.Focus(); e.SuppressKeyPress = true; }
            };
            Shown += (s, e) => box.Box.Focus();
            Fill();
            WinLook.Dress(this);
        }

        void Fill()
        {
            string q = box.Box.Text.Trim();
            list.SuspendLayout();
            foreach (Control c in list.Controls.Cast<Control>().ToList()) c.Dispose();
            list.Controls.Clear();
            var found = Store.Similar(q);
            var counts = Store.Counts();
            foreach (var p in found)
            {
                int n; counts.TryGetValue(p.Id, out n);
                var r = new MatchRow(p, n, Store.Norm(p.Name) == Store.Norm(q) || (Store.PhoneDigits(q).Length >= 7 && (Store.PhoneDigits(p.Phone1).EndsWith(Store.PhoneDigits(q)) || Store.PhoneDigits(p.Phone2).EndsWith(Store.PhoneDigits(q))))) { Width = list.Width - 26 };
                r.Click += (s, e) => Pick(((MatchRow)s).P);
                list.Controls.Add(r);
            }
            list.ResumeLayout();
            head.Text = q.Length < 2 ? "TYPE AT LEAST TWO LETTERS OR DIGITS" : found.Count == 0 ? "NO PATIENT LIKE THIS YET — ADD THEM AS NEW" : found.Count + " PATIENT(S) THAT MAY BE THE SAME — CLICK ONE TO OPEN IT";
            head.ForeColor = found.Count > 0 ? Theme.Orange : Theme.Dim;
            add.Text = q.Length >= 2 ? "Add \"" + (q.Length > 28 ? q.Substring(0, 28) + "…" : q) + "\" as a new patient" : "Add as a new patient";
            add.AutoWidth();
        }

        void Pick(Patient p) { Chosen = p; DialogResult = DialogResult.OK; }

        void DoAdd()
        {
            string q = box.Box.Text.Trim();
            string d = Store.PhoneDigits(q);
            if (d.Length >= 6 && d.Length * 2 >= q.Replace(" ", "").Length) NewPhone = q; else NewName = q;
            AddNew = true; DialogResult = DialogResult.OK;
        }

        protected override void Dispose(bool disposing) { if (disposing) wait.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>One patient in the "already here?" list.</summary>
    public class MatchRow : Control
    {
        public readonly Patient P; readonly int count; public readonly bool Strong; bool hover;
        public bool Compact;          // narrow list beside the new-patient card: no Open button
        public MatchRow(Patient p, int n, bool strong)
        {
            P = p; count = n; Strong = strong;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            Height = 64; Margin = new Padding(6, 0, 0, 8); Cursor = Cursors.Hand; TabStop = true;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) OnClick(EventArgs.Empty);
            if (e.KeyCode == Keys.Down && Parent != null) { int i = Parent.Controls.IndexOf(this); if (i + 1 < Parent.Controls.Count) Parent.Controls[i + 1].Focus(); }
            if (e.KeyCode == Keys.Up && Parent != null) { int i = Parent.Controls.IndexOf(this); if (i > 0) Parent.Controls[i - 1].Focus(); }
        }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            bool on = hover || Focused;
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 8))
            {
                using (var b = new SolidBrush(on ? Theme.Mix(Theme.Panel, Theme.Accent, 0.08) : Theme.Panel)) g.FillPath(b, p);
                using (var pen = new Pen(Strong ? Theme.Orange : on ? Theme.Accent : Theme.Border, Strong ? 1.6f : 1f)) g.DrawPath(pen, p);
            }
            int ax = 12, tx = 64;
            Avatar.Draw(g, new RectangleF(ax, (Height - 42) / 2f, 42, 42), P);
            int right = Compact ? 70 : 180;
            TextRenderer.DrawText(g, P.Name, new Font("Segoe UI Semibold", Compact ? 10.5f : 11.5f), new Rectangle(tx, 8, Width - right - tx + 16, 26), Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            var bits = new List<string>();
            if (P.AgeText != "") bits.Add(P.AgeText + " y");
            if (P.Phone1 != "") bits.Add(P.Phone1);
            if (P.Phone2 != "") bits.Add(P.Phone2);
            TextRenderer.DrawText(g, string.Join("   ·   ", bits), Theme.Small, new Rectangle(tx, 36, Width - right - tx + 16, 20), Theme.Dim, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            if (Compact)
            {
                TextRenderer.DrawText(g, count + "\nX-rays", Theme.Small, new Rectangle(Width - 66, 6, 56, Height - 12), Strong ? Theme.Orange : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            TextRenderer.DrawText(g, count + " X-rays", Theme.Small, new Rectangle(Width - 170, 8, 80, 48), Theme.Dim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            var btn = new Rectangle(Width - 80, 16, 66, 32);
            using (var p = Theme.Round(btn, 6)) using (var b = new SolidBrush(Theme.Primary)) g.FillPath(b, p);
            TextRenderer.DrawText(g, "Open", Theme.Bold, btn, Theme.PrimaryText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (Strong) TextRenderer.DrawText(g, "SAME?", Theme.Caps, new Rectangle(Width - 170, 4, 80, 16), Theme.Orange, TextFormatFlags.Right);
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
            adult.SetBounds(2, 40, 786, 120); child.SetBounds(2, 40, 786, 120);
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
            int x0 = (786 - total) / 2;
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
            b.Invalidate();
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
            MinimizeBox = false; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(440, 540); Padding = new Padding(12, 6, 12, 4);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 50, Padding = new Padding(8) };
            var ok = Theme.Btn("Choose", (s, e) => Pick(), 100);
            bar.Controls.Add(ok);
            bar.Controls.Add(Theme.Btn("Cancel", (s, e) => DialogResult = DialogResult.Cancel, 100));
            bar.Controls.Add(Theme.Btn("New patient", (s, e) =>
            {
                using (var f = new PatientCardForm(null, q.Text)) if (f.ShowDialog(this) == DialogResult.OK) { Chosen = f.Chosen ?? f.P; DialogResult = DialogResult.OK; }
            }, 120));
            Controls.Add(list); Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 }); Controls.Add(q); Controls.Add(bar);
            q.TextChanged += (s, e) => Fill();
            list.DoubleClick += (s, e) => Pick();
            list.Format += (s, e) => { var p = e.ListItem as Patient; if (p != null) e.Value = p.Name + (p.Phone1 != "" ? "   " + p.Phone1 : ""); };
            AcceptButton = ok;
            Theme.Apply(this);
            Fill();
        }

        void Fill() { list.DataSource = Store.Search(q.Text); }
        void Pick() { Chosen = list.SelectedItem as Patient; if (Chosen != null) DialogResult = DialogResult.OK; }
    }

    public static class Ask
    {
        /// <summary>Pick one of a few answers (buttons). Returns the chosen text, or null if cancelled.</summary>
        public static string Choice(IWin32Window owner, string title, string question, string[] options)
        {
            int rows = (options.Length + 1) / 2;
            using (var f = new Form { Text = title, Font = Theme.UiFont, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, ClientSize = new Size(420, 60 + rows * 44 + 52), AutoScaleMode = AutoScaleMode.Dpi })
            {
                string picked = null;
                var l = new Label { Text = question, AutoSize = true, Location = new Point(12, 12), MaximumSize = new Size(396, 0) };
                f.Controls.Add(l);
                for (int i = 0; i < options.Length; i++)
                {
                    string o = options[i];
                    var b = Theme.Btn(o, (s, e) => { picked = o; f.DialogResult = DialogResult.OK; }, 192);
                    b.Location = new Point(12 + (i % 2) * 204, 48 + (i / 2) * 44);
                    f.Controls.Add(b);
                }
                var c = Theme.Btn("Cancel", (s, e) => f.DialogResult = DialogResult.Cancel, 90); c.Location = new Point(318, 48 + rows * 44 + 8);
                f.Controls.Add(c); f.CancelButton = c;
                Theme.Apply(f);
                return f.ShowDialog(owner) == DialogResult.OK ? picked : null;
            }
        }

        static DateTimePicker WhenBox(DateTime v, bool time, int x, int y)
        {
            return new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = time ? (Settings.Clock24Now ? "HH:mm:ss" : "hh:mm:ss tt") : "dd/MM/yyyy", ShowUpDown = time, Value = v, Location = new Point(x, y), Width = 150 };
        }

        /// <summary>The date and time an X-ray was taken. Returns null if cancelled or not changed.</summary>
        public static DateTime? Taken(IWin32Window owner, XImage x)
        {
            var now = DateTime.Now; var v = x.TakenAt == DateTime.MinValue ? now : x.TakenAt;
            using (var f = new Form { Text = "Date taken", Font = Theme.UiFont, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, ClientSize = new Size(420, 176), AutoScaleMode = AutoScaleMode.Dpi })
            {
                DateTime was; string first = Store.TryDateTime(x.TakenWas, out was) ? "The first date was " + was.ToString("d MMM yyyy  " + Settings.TimeFormat) + "." : "The first date is kept too.";
                var l = new Label { Text = "When was this X-ray taken?", AutoSize = true, Location = new Point(12, 12), MaximumSize = new Size(396, 0) };
                var d = WhenBox(v, false, 12, 48); var t = WhenBox(v, true, 174, 48);
                var n = new Label { Text = first, AutoSize = true, ForeColor = Theme.Dim, Location = new Point(12, 88), MaximumSize = new Size(396, 0) };
                var ok = Theme.Btn("Save", (s, e) =>
                {
                    if (d.Value.Date + t.Value.TimeOfDay > DateTime.Now) { n.Text = "This time is still to come."; n.ForeColor = Theme.Orange; return; }
                    f.DialogResult = DialogResult.OK;
                }, 90); ok.Location = new Point(222, 128);
                var c = Theme.Btn("Cancel", (s, e) => f.DialogResult = DialogResult.Cancel, 90); c.Location = new Point(318, 128);
                f.Controls.AddRange(new Control[] { l, d, t, n, ok, c });
                f.AcceptButton = ok; f.CancelButton = c;
                Theme.Apply(f); n.ForeColor = Theme.Dim;
                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                var r = d.Value.Date + new TimeSpan(t.Value.Hour, t.Value.Minute, t.Value.Second);
                return r == x.TakenAt ? (DateTime?)null : r;
            }
        }

        /// <summary>Corrects a timed case (its start and how long it took), or deletes it. True when something was changed.</summary>
        public static bool Case(IWin32Window owner, CaseRecord a)
        {
            using (var f = new Form { Text = a.PatientName, Font = Theme.UiFont, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, ClientSize = new Size(420, 226), AutoScaleMode = AutoScaleMode.Dpi })
            {
                bool changed = false;
                var l = new Label { Text = "Started", AutoSize = true, Location = new Point(12, 12) };
                var d = WhenBox(a.StartAt == DateTime.MinValue ? DateTime.Now : a.StartAt, false, 12, 38); var t = WhenBox(a.StartAt == DateTime.MinValue ? DateTime.Now : a.StartAt, true, 174, 38);
                var l2 = new Label { Text = a.Running ? "Minutes (end the case first)" : "Minutes", AutoSize = true, Location = new Point(12, 80) };
                var m = new NumericUpDown { Minimum = 0, Maximum = 1440, Value = (decimal)Math.Min(1440, Math.Round(a.Length.TotalMinutes)), Location = new Point(12, 106), Width = 150, Enabled = !a.Running };
                decimal m0 = m.Value;
                var n = new Label { Text = "", AutoSize = true, Location = new Point(174, 110) };
                var ok = Theme.Btn("Save", (s, e) =>
                {
                    var st = d.Value.Date + new TimeSpan(t.Value.Hour, t.Value.Minute, t.Value.Second);
                    if (st > DateTime.Now) { n.Text = "This time is still to come."; n.ForeColor = Theme.Orange; return; }
                    if (st != a.StartAt || m.Value != m0) { Cases.Edit(a, st, m.Value == m0 ? (double?)null : (double)m.Value); changed = true; }
                    f.DialogResult = DialogResult.OK;
                }, 90); ok.Location = new Point(222, 178);
                var c = Theme.Btn("Cancel", (s, e) => f.DialogResult = DialogResult.Cancel, 90); c.Location = new Point(318, 178);
                var x = Theme.Btn("Delete…", (s, e) =>
                {
                    if (MessageBox.Show(f, "Delete this timed case? The patient and the X-rays stay as they are.", "Delete", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                    Cases.Delete(a); changed = true; f.DialogResult = DialogResult.OK;
                }, 90); x.Location = new Point(12, 178);
                f.Controls.AddRange(new Control[] { l, d, t, l2, m, n, x, ok, c });
                f.AcceptButton = ok; f.CancelButton = c;
                Theme.Apply(f);
                f.ShowDialog(owner);
                return changed;
            }
        }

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
