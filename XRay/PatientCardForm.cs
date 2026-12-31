using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Add or edit a patient on one clean card: name (matches show while typing, so nobody is added twice),
    /// male/female, age, phone; more details fold out. Save opens the patient, ready for the X-ray.</summary>
    public class PatientCardForm : Form
    {
        public Patient P;              // saved patient (new or edited)
        public Patient Chosen;         // an existing patient picked from the matches
        readonly bool isNew;
        readonly Patient preview = new Patient();
        readonly Avatar.Box face = new Avatar.Box { Size = new Size(86, 86), OnDark = true };
        readonly Field fName = new Field("", false) { Placeholder = "Full name" };
        readonly Field fAge = new Field("", false) { Placeholder = "Age" };
        readonly Field fPhone = new Field("", false) { Placeholder = "Phone number" };
        readonly Field fPhone2 = new Field("", false) { Placeholder = "Second phone" };
        readonly Field fAddress = new Field("", false) { Placeholder = "Address" };
        readonly Field fEmail = new Field("", false) { Placeholder = "Email" };
        readonly Field fMed = new Field("", true) { Placeholder = "Medical history: allergies, diabetes, blood thinners…" };
        readonly Field fNotes = new Field("", true) { Placeholder = "Notes" };
        readonly Segmented sex = new Segmented("♂  Male", "♀  Female");
        readonly Label sexHint = new Label { AutoSize = true };
        readonly CheckBox cBirth = new CheckBox { Text = "Birth date", AutoSize = true };
        readonly DateTimePicker dBirth = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Width = 130 };
        readonly Label title = new Label { AutoSize = true }, sub = new Label { AutoSize = true }, matchHead = new Label { AutoSize = false };
        readonly FlowLayoutPanel matches = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        readonly Panel more = new Panel();
        /// <summary>The buttons' strip. It stays at the bottom of the card, also while the fields scroll on a small screen.</summary>
        readonly Panel foot = new Panel();
        bool moreOn;   // more.Visible is false until the card itself is on screen, so it can't tell while the card is being built
        internal static Rectangle TestArea;   // self-test: a pretend screen
        readonly LinkLabel moreLink = new LinkLabel { AutoSize = true, Text = "More details  ▾" };
        readonly Pill save, cancel;
        Pill toothBtn;
        /// <summary>New patients: the tooth the doctor is working on (FDI numbers, "" = none). It labels the first X-rays and goes with the booking.</summary>
        public string Teeth = "";
        readonly Timer wait = new Timer { Interval = 180 };
        bool sexTouched;
        const int W = 820, H0 = 560, MoreH = 250, BookH = 334, FootH = 74;
        // booking in the clinic schedule (new patients, or bookOnly for one who is already here; PC linked to the clinic app; Arabic for the assistants)
        public bool Booked;
        readonly bool canBook, bookOnly;
        readonly CheckBox cBook = new CheckBox { Text = "إضافة إلى جدول العيادة", AutoSize = true, RightToLeft = RightToLeft.Yes };
        readonly Panel book = new Panel();
        readonly DateTimePicker bDate = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy" };
        readonly DateTimePicker bTime = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "hh:mm tt", ShowUpDown = true };
        readonly ComboBox bStatus = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, RightToLeft = RightToLeft.Yes };
        readonly FlowLayoutPanel bOps = new FlowLayoutPanel { WrapContents = true, AutoScroll = true, RightToLeft = RightToLeft.Yes };
        readonly Field bDet = new Field("", false) { Placeholder = "تفاصيل الإجراء" };
        readonly Field bNotes = new Field("", false) { Placeholder = "ملاحظات" };
        readonly NumericUpDown bVisit = new NumericUpDown { Minimum = 1, Maximum = 30, Value = 1, TextAlign = HorizontalAlignment.Center };
        readonly NumericUpDown bOf = new NumericUpDown { Minimum = 1, Maximum = 30, Value = 1, TextAlign = HorizontalAlignment.Center };
        readonly NumericUpDown bPaid = new NumericUpDown { Minimum = 0, Maximum = 10000000, ThousandsSeparator = true, TextAlign = HorizontalAlignment.Center };
        readonly NumericUpDown bLeft = new NumericUpDown { Minimum = 0, Maximum = 10000000, ThousandsSeparator = true, TextAlign = HorizontalAlignment.Center };
        internal static readonly string[] StatusEn = { "Scheduled", "Done", "Cancelled", "No show", "Postponed" };
        static readonly string[] StatusAr = { "محجوز", "تم", "ملغى", "لم يحضر", "مؤجل" };
        static readonly Dictionary<string, string> OpAr = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "endo", "علاج عصب" }, { "root canal", "علاج عصب" }, { "composite", "حشو تجميلي" }, { "filling", "حشو" },
            { "cleaning / scaling", "تنظيف وإزالة جير" }, { "scaling", "إزالة جير" }, { "check-up", "كشف" }, { "whitening", "تبييض" },
            { "implant", "زراعة" }, { "bridge", "كوبري" }, { "crown", "طربوش (تاج)" }, { "extraction", "خلع" },
            { "overlay / onlay", "أونلاي / أوفرلاي" }, { "dentures", "طقم أسنان" }, { "veneers", "فينير" }, { "braces / ortho", "تقويم" },
            { "not specified", "غير محدد" } };
        Point drag;

        public PatientCardForm(Patient p = null, string presetName = null, string presetPhone = null, bool bookOnly = false)
        {
            isNew = p == null; this.bookOnly = bookOnly && !isNew;
            P = p ?? new Patient { Code = Settings.Current == null || Settings.Current.SuggestCode ? Store.NewCode() : "" };
            preview.Id = "";
            Text = isNew ? "New patient" : "Edit patient";
            Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.Dpi; KeyPreview = true;
            ClientSize = new Size(W, H0); BackColor = Theme.Panel; DoubleBuffered = true;

            // header (drawn in OnPaint): avatar, title
            face.Location = new Point(28, 18);
            title.Text = isNew ? "New patient" : "Edit patient"; title.Font = new Font("Segoe UI Semibold", 18f); title.ForeColor = Color.White; title.BackColor = Color.Transparent; title.Location = new Point(130, 30);
            sub.Text = isNew ? "Type the name — patients who are already here show on the right." : "Change anything, then Save.";
            sub.Font = Theme.UiFont; sub.ForeColor = Color.FromArgb(220, 255, 255, 255); sub.BackColor = Color.Transparent; sub.Location = new Point(132, 70);
            var close = new Label { Text = "", Font = new Font("Segoe MDL2 Assets", 11f), ForeColor = Color.White, BackColor = Color.Transparent, AutoSize = false, Size = new Size(40, 40), Location = new Point(W - 52, 12), TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand };
            close.Click += (s, e) => DialogResult = DialogResult.Cancel;

            int x = 32, y = 146, lw = 440;
            Controls.Add(Cap("NAME", x, y)); fName.SetBounds(x, y + 22, lw, 46); fName.Box.Font = new Font("Segoe UI", 13f);
            y += 84;
            Controls.Add(Cap("PATIENT IS", x, y)); sex.Location = new Point(x - 4, y + 20); sex.Height = 42; sex.Width = 260; sex.SetQuiet(-1);
            sexHint.Location = new Point(x + 266, y + 33); sexHint.Font = Theme.Small; sexHint.ForeColor = Theme.Dim;
            y += 80;
            Controls.Add(Cap("AGE", x, y)); fAge.SetBounds(x, y + 22, 110, 42);
            cBirth.Location = new Point(x + 126, y + 30); dBirth.Tall = 42; dBirth.SetBounds(x + 248, y + 22, 150, 42); dBirth.Enabled = false;
            Controls.Add(Cap("PHONE", x + 0, y + 76)); fPhone.SetBounds(x, y + 98, lw, 42);
            y += 156;
            moreLink.Location = new Point(x + 2, y); moreLink.LinkColor = Theme.Primary == Color.White ? Theme.Accent : Theme.Primary; moreLink.ActiveLinkColor = Theme.Accent; moreLink.LinkBehavior = LinkBehavior.HoverUnderline; moreLink.Font = Theme.Bold;
            moreLink.Click += (s, e) => ShowMore(!moreOn);
            canBook = (isNew || this.bookOnly) && ClinicSync.Linked;
            cBook.Location = new Point(x + 200, y - 3); cBook.Font = Theme.Bold; cBook.Visible = canBook;
            cBook.CheckedChanged += (s, e) => Relayout();
            BuildBook();

            // more details
            more.SetBounds(0, H0 - 74, W, MoreH); more.Visible = false; more.BackColor = Theme.Panel;
            int mx = 32, mw = (W - 64 - 20) / 2;
            more.Controls.Add(Cap("SECOND PHONE", mx, 0)); fPhone2.SetBounds(mx, 20, mw, 40); more.Controls.Add(fPhone2);
            more.Controls.Add(Cap("EMAIL", mx + mw + 20, 0)); fEmail.SetBounds(mx + mw + 20, 20, mw, 40); more.Controls.Add(fEmail);
            more.Controls.Add(Cap("ADDRESS", mx, 70)); fAddress.SetBounds(mx, 90, W - 64, 40); more.Controls.Add(fAddress);
            more.Controls.Add(Cap("MEDICAL HISTORY", mx, 140)); fMed.SetBounds(mx, 160, mw, 78); more.Controls.Add(fMed);
            more.Controls.Add(Cap("NOTES", mx + mw + 20, 140)); fNotes.SetBounds(mx + mw + 20, 160, mw, 78); more.Controls.Add(fNotes);

            // matches (right)
            int rx = 500, rw = W - rx - 24;
            matchHead.SetBounds(rx, 146, rw, 20); matchHead.Font = Theme.Caps; matchHead.ForeColor = Theme.Dim;
            matches.SetBounds(rx - 6, 170, rw + 10, 290); matches.BackColor = Theme.Panel;

            save = Theme.Btn(isNew ? "Save — ready for X-ray" : "Save", (s, e) => SaveClose(), 0, true);
            save.Glyph = ""; save.Height = 46; save.Font = new Font("Segoe UI Semibold", 11f); save.AutoWidth();
            cancel = Theme.Btn("Cancel", (s, e) => DialogResult = DialogResult.Cancel, 110); cancel.Height = 46;
            toothBtn = Theme.Btn("Tooth: choose", (s, e) => PickTooth()); toothBtn.Glyph = "\uE8EC"; toothBtn.Height = 46; toothBtn.AutoWidth(); toothBtn.Visible = isNew;
            PlaceButtons();

            Controls.AddRange(new Control[] { face, title, sub, close, fName, sex, sexHint, fAge, cBirth, dBirth, fPhone, moreLink, cBook, matchHead, matches, more, book, foot });
            foot.Controls.AddRange(new Control[] { save, cancel, toothBtn }); foot.BringToFront();
            foot.LocationChanged += (s, e) => PinFoot();
            CancelButton = cancel;

            // values
            if (isNew && !string.IsNullOrEmpty(presetName))
            {
                string d = Store.PhoneDigits(presetName);
                if (d.Length >= 6 && d.Length * 2 >= presetName.Replace(" ", "").Length) P.Phone1 = presetName; else P.Name = presetName;
            }
            if (isNew && !string.IsNullOrEmpty(presetPhone) && string.IsNullOrEmpty(P.Phone1)) P.Phone1 = presetPhone;   // a booking from the clinic schedule
            fName.Box.Text = P.Name; fPhone.Box.Text = P.Phone1; fPhone2.Box.Text = P.Phone2; fAddress.Box.Text = P.Address;
            fEmail.Box.Text = P.Email; fMed.Box.Text = P.MedicalHistory; fNotes.Box.Text = P.Notes;
            DateTime b;
            cBirth.Checked = Store.TryDate(P.BirthDate, out b);
            dBirth.Value = cBirth.Checked ? b : DateTime.Today.AddYears(-30);
            dBirth.Enabled = cBirth.Checked; fAge.Enabled = !cBirth.Checked;
            fAge.Box.Text = cBirth.Checked ? "" : P.AgeText;
            cBirth.CheckedChanged += (s, e) => { dBirth.Enabled = cBirth.Checked; fAge.Enabled = !cBirth.Checked; if (cBirth.Checked) fAge.Box.Text = ((int)((DateTime.Today - dBirth.Value).TotalDays / 365.25)).ToString(); };
            dBirth.ValueChanged += (s, e) => { if (cBirth.Checked) fAge.Box.Text = Math.Max(0, (int)((DateTime.Today - dBirth.Value).TotalDays / 365.25)).ToString(); };
            fAge.Box.KeyPress += (s, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
            fAge.Box.MaxLength = 3;
            string g0 = isNew ? "" : (Genders.IsConfirmed(P) || P.Gender == "Female" ? Genders.Of(P) : "");
            if (g0 != "") { sex.SetQuiet(g0 == "Female" ? 1 : 0); sexTouched = true; }
            sex.Changed += () => { sexTouched = true; sexHint.Text = ""; UpdateFace(); };
            if (!string.IsNullOrEmpty(P.MedicalHistory) || !string.IsNullOrEmpty(P.Notes) || !string.IsNullOrEmpty(P.Phone2) || !string.IsNullOrEmpty(P.Address) || !string.IsNullOrEmpty(P.Email)) ShowMore(true);

            wait.Tick += (s, e) => { wait.Stop(); FillMatches(); };
            fName.Box.TextChanged += (s, e) => { GuessSex(); UpdateFace(); wait.Stop(); wait.Start(); };
            fPhone.Box.TextChanged += (s, e) => { wait.Stop(); wait.Start(); };
            fName.Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Down) { var r = matches.Controls.OfType<MatchRow>().FirstOrDefault(); if (r != null) { r.Focus(); e.SuppressKeyPress = true; } } };
            foreach (var f in new[] { fName, fAge, fPhone, fPhone2, fAddress, fEmail })
                f.Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveClose(); } };
            GuessSex(); UpdateFace(); FillMatches();
            Theme.Apply(this);
            foreach (var f in new[] { fName, fAge, fPhone, fPhone2, fAddress, fEmail, fMed, fNotes, bDet, bNotes }) { f.BackColor = Theme.Panel; f.Box.BackColor = Theme.Field; f.Box.BorderStyle = BorderStyle.None; }
            BackColor = Theme.Panel; cBirth.BackColor = Theme.Panel; cBook.BackColor = Theme.Panel; book.BackColor = Theme.Panel; foot.BackColor = Theme.Panel; moreLink.BackColor = Theme.Panel; sexHint.BackColor = Theme.Panel;
            face.BackColor = Theme.Mix(Theme.Brand, Color.White, 0.05); title.ForeColor = Color.White;
            if (this.bookOnly) ShowBookOnly();
            Shown += (s, e) => { if (fName.Box.Text == "") fName.Box.Focus(); else { fName.Box.Focus(); fName.Box.SelectionStart = fName.Box.Text.Length; } };
            Load += (s, e) => Relayout();   // again at the monitor's own scaling
            Load += (s, e) => Region = Region.FromHrgn(CreateRoundRectRgn(0, 0, Width + 1, Height + 1, 20, 20));
            Resize += (s, e) => PinFoot();
            Resize += (s, e) => Region = Region.FromHrgn(CreateRoundRectRgn(0, 0, Width + 1, Height + 1, 20, 20));
            // drag by the header
            MouseDown += (s, e) => { if (e.Button == MouseButtons.Left && e.Y < 120) drag = e.Location; };
            MouseMove += (s, e) => { if (e.Button == MouseButtons.Left && drag != Point.Empty) Location = new Point(Location.X + e.X - drag.X, Location.Y + e.Y - drag.Y); };
            MouseUp += (s, e) => drag = Point.Empty;
        }

        protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (AutoScroll) Invalidate(); }

        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);

        Label Cap(string t, int x, int y) { return new Label { Text = t, Font = Theme.Caps, ForeColor = Theme.Dim, AutoSize = true, Location = new Point(x + 2, y), BackColor = Color.Transparent }; }

        void PlaceButtons()
        {
            foot.SetBounds(1, ClientSize.Height - FootH, W - 2, FootH);   // inside the card's border line
            const int by = FootH - 66;
            int sw = save.Width;
            save.Location = new Point(W - 28 - sw, by);
            cancel.Location = new Point(save.Left - 12 - cancel.Width, by);
            if (toothBtn != null) toothBtn.Location = new Point(28, by);
        }

        /// <summary>The tooth the doctor is working on, for a new patient's first X-rays (and the booking, if any).</summary>
        void PickTooth()
        {
            using (var f = new ToothPicker(Teeth, "Tooth you're working on"))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                Teeth = (f.Teeth ?? "").Trim();
                toothBtn.Text = Teeth == "" ? "Tooth: choose" : "Tooth: " + Teeth; toothBtn.Selected = Teeth != ""; toothBtn.AutoWidth(); toothBtn.Invalidate();
            }
        }

        /// <summary>FDI teeth as the clinic app's codes (16 -> UR6, 36 -> LL6). Baby teeth have no code there: they go back in <paramref name="baby"/>.</summary>
        internal static List<string> ClinicTeeth(string teeth, out string baby)
        {
            var codes = new List<string>(); var kids = new List<string>();
            foreach (int n in ElhattabXRay.Teeth.Parse(teeth))
            {
                int q = n / 10, t = n % 10;
                string qc = q == 1 ? "UR" : q == 2 ? "UL" : q == 3 ? "LL" : q == 4 ? "LR" : null;
                if (qc != null && t >= 1 && t <= 8) codes.Add(qc + t); else kids.Add(n.ToString());
            }
            baby = string.Join(" ", kids);
            return codes;
        }

        /// <summary>Screen scale (1 before Windows scales the form for the monitor's DPI).</summary>
        float K { get { return fName.Width / 440f; } }

        void ShowMore(bool on)
        {
            moreOn = on; more.Visible = on;
            moreLink.Text = on ? "Fewer details  ▴" : "More details  ▾";
            Relayout();
        }

        /// <summary>A patient who is already here: only the booking section. Saving books and changes nothing in the patient's details.</summary>
        void ShowBookOnly()
        {
            moreOn = false;
            foreach (Control c in Controls) if (c != face && c != title && c != sub && c != book && c != foot && c.Top >= 122) c.Visible = false;
            Text = "Add to schedule"; title.Text = P.Name;
            string had = ClinicSync.AlreadyBooked(P);
            sub.Text = had != "" ? had + " This adds one more appointment." : "Choose the day and time, then Add to schedule.";
            save.Text = "Add to schedule"; save.AutoWidth(); toothBtn.Visible = true;
            cBook.Checked = true; Relayout(); PlaceButtons();
        }

        /// <summary>Stacks the open fold-outs (more details, then the booking) under the main fields and sizes the card.</summary>
        void Relayout()
        {
            float k = K;
            bool booking = canBook && cBook.Checked; book.Visible = booking;
            AutoScrollPosition = new Point(0, 0);
            int y = bookOnly ? 134 : H0 - 80;
            if (moreOn) { more.Top = (int)Math.Round((y + 12) * k); y += MoreH; }
            if (booking) { book.Top = (int)Math.Round(y * k); y += BookH; }
            int h = (int)Math.Round((y + 80) * k), w = (int)Math.Round(W * k);
            var wa = !TestArea.IsEmpty ? TestArea : Visible ? Screen.FromControl(this).WorkingArea : Screen.FromPoint(Cursor.Position).WorkingArea;
            int max = wa.Height - 10;
            // a small screen (1366×768): the card scrolls instead of running off the bottom
            bool scroll = h > max;
            AutoScroll = scroll;
            ClientSize = new Size(scroll ? w + SystemInformation.VerticalScrollBarWidth : w, scroll ? max : h);
            if (Visible) Top = Math.Max(wa.Top, Math.Min(Top, wa.Bottom - Height));
            if (scroll) AutoScrollMinSize = new Size(0, h); else AutoScrollMinSize = Size.Empty;
            PinFoot();
            Invalidate();
        }

        void PinFoot()
        {
            int top = ClientSize.Height - foot.Height - 1;   // 1: the card's border line
            if (foot.Top != top) foot.Top = top;
        }

        /// <summary>A field reached with Tab scrolls clear of the buttons' strip, not behind it.</summary>
        protected override Point ScrollToControl(Control c)
        {
            if (!AutoScroll || foot.Contains(c)) return DisplayRectangle.Location;
            var p = base.ScrollToControl(c);
            int bottom = PointToClient(c.PointToScreen(new Point(0, c.Height))).Y + p.Y - DisplayRectangle.Y;
            if (bottom > foot.Top) p.Y -= bottom - foot.Top;
            return p;
        }

        /// <summary>The Arabic booking section: date and time (now), status, operations from the clinic app, details,
        /// visit of, paid, left, notes. Laid out right to left.</summary>
        void BuildBook()
        {
            book.SetBounds(0, H0 - 74, W, BookH); book.Visible = false;
            int R = W - 32;
            var head = new Label { Text = "موعد في جدول العيادة — بنفس بيانات المريض", Font = Theme.Bold, ForeColor = Theme.Text, AutoSize = false, RightToLeft = RightToLeft.Yes, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent };
            head.SetBounds(32, 2, W - 64, 26); book.Controls.Add(head);
            var now = DateTime.Now;
            bDate.Value = now.Date; bTime.Value = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
            foreach (var t in StatusAr) bStatus.Items.Add(t);
            bStatus.SelectedIndex = 0;
            int r = R, y = 30;
            r = Put(bDate, "التاريخ", r, y, 150, 34);
            r = Put(bTime, "الوقت", r, y, 130, 34);
            r = Put(bStatus, "الحالة", r, y, 150, 34);
            y = 94;
            var opCap = RCap("الإجراء (تم أو مخطط)", R, y, 300); book.Controls.Add(opCap);
            bOps.SetBounds(32, y + 22, W - 64, 72); book.Controls.Add(bOps);
            var ops = ClinicSync.Ops;
            if (ops.Count == 0)
            {
                var none = new Label { Text = "تظهر قائمة الإجراءات بعد أول مزامنة مع العيادة. اكتب الإجراء في التفاصيل الآن.", Font = Theme.Small, ForeColor = Theme.Dim, AutoSize = true, RightToLeft = RightToLeft.Yes, Margin = new Padding(0, 8, 0, 0) };
                bOps.Controls.Add(none);
            }
            foreach (var o in ops)
            {
                string ar; if (!OpAr.TryGetValue(o.Trim(), out ar)) ar = o;
                bOps.Controls.Add(new Chip(ar) { Tag = o, RightToLeft = RightToLeft.No });
            }
            y = 194; r = R;
            r = Put(bDet, "تفاصيل", r, y, 268, 40);
            r = Put(bVisit, "رقم الزيارة", r, y, 80, 34);
            r = Put(bOf, "من أصل", r, y, 80, 34);
            r = Put(bPaid, "المدفوع", r, y, 120, 34);
            r = Put(bLeft, "المتبقي", r, y, 120, 34);
            y = 262;
            Put(bNotes, "ملاحظات", R, y, W - 64, 40);
            foreach (var f in new[] { bDet, bNotes }) { f.Box.RightToLeft = RightToLeft.Yes; f.Box.Font = Theme.UiFont; }
            foreach (var n in new[] { bVisit, bOf, bPaid, bLeft }) n.Font = new Font("Segoe UI", 11f);
            bDate.Font = bTime.Font = bStatus.Font = new Font("Segoe UI", 11f);
            bVisit.ValueChanged += (s, e) => { if (bOf.Value < bVisit.Value) bOf.Value = bVisit.Value; };
        }

        Label RCap(string t, int right, int y, int w)
        {
            var l = new Label { Text = t, Font = Theme.Bold, ForeColor = Theme.Dim, AutoSize = false, RightToLeft = RightToLeft.Yes, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent };
            l.SetBounds(right - w, y, w, 20); return l;
        }

        /// <summary>Puts a control with its Arabic caption above it, its right edge at <paramref name="right"/>; returns the next right edge.</summary>
        int Put(Control c, string cap, int right, int y, int w, int h)
        {
            book.Controls.Add(RCap(cap, right, y, w));
            c.SetBounds(right - w, y + 22, w, h);
            book.Controls.Add(c);
            return right - w - 16;
        }

        /// <summary>The checked operations, in the clinic app's own (English) names, then " – details" like the clinic app writes it.</summary>
        string BookOp()
        {
            var ops = bOps.Controls.OfType<Chip>().Where(c => c.Checked).Select(c => Convert.ToString(c.Tag)).ToList();
            string det = bDet.Box.Text.Trim(), op = string.Join(", ", ops);
            if (det != "") op = op == "" ? det : op + " – " + det;
            return op;
        }

        string BookError()
        {
            if (!canBook || !cBook.Checked) return null;
            if (bPaid.Value < 0 || bLeft.Value < 0) return "المدفوع والمتبقي لا يكونان بالسالب.";
            if (bVisit.Value > bOf.Value) return "رقم الزيارة أكبر من عدد الزيارات.";
            if (bDate.Value.Date < DateTime.Today.AddYears(-1) || bDate.Value.Date > DateTime.Today.AddYears(2)) return "تاريخ الموعد غير صحيح.";
            return null;
        }

        /// <summary>Queues the booking for <paramref name="p"/>; it goes to the clinic schedule with the patient on the next sync.</summary>
        void DoBook(Patient p)
        {
            if (!canBook || !cBook.Checked || p == null) return;
            try
            {
                var a = new Dictionary<string, object>
                {
                    { "date", bDate.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) },
                    { "time", bTime.Value.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) },
                    { "op", BookOp() },
                    { "visit", (int)bVisit.Value }, { "total", (int)bOf.Value },
                    { "paid", (double)bPaid.Value }, { "left", (double)bLeft.Value },
                    { "status", StatusEn[Math.Max(0, bStatus.SelectedIndex)] },
                    { "notes", bNotes.Box.Text.Trim() }
                };
                if (Teeth != "")
                {
                    string baby; a["teeth"] = ClinicTeeth(Teeth, out baby);
                    if (baby != "") a["notes"] = (("السن " + baby) + " " + Convert.ToString(a["notes"])).Trim();
                }
                ClinicSync.Book(p, a);
                Booked = true;
            }
            catch (Exception ex) { Log.Write("Booking not queued", ex); }
        }

        void GuessSex()
        {
            if (sexTouched) return;
            string g = Genders.Guess(fName.Box.Text);
            sex.SetQuiet(g == "Female" ? 1 : g == "Male" ? 0 : -1);
            sexHint.Text = g == "" ? "" : "guessed from the name";
        }

        string ChosenSex() { return sex.Index == 0 ? "Male" : sex.Index == 1 ? "Female" : ""; }

        void UpdateFace()
        {
            preview.Name = fName.Box.Text.Trim();
            preview.Gender = ChosenSex();
            face.Patient = preview; face.Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = K; int hh = (int)Math.Round(122 * k);
            g.TranslateTransform(0, AutoScrollPosition.Y);
            using (var b = new LinearGradientBrush(new Rectangle(0, 0, Width, hh), Theme.Mix(Theme.Brand, Color.White, 0.06), Theme.Mix(Theme.Brand, Color.Black, 0.25), 0f)) g.FillRectangle(b, 0, 0, Width, hh);
            using (var b = new SolidBrush(Color.FromArgb(40, Theme.Gold))) g.FillEllipse(b, Width - 220 * k, -90 * k, 260 * k, 200 * k);
            using (var pen = new Pen(Theme.Gold, 3)) g.DrawLine(pen, 0, hh, Width, hh);
            g.ResetTransform();
            using (var pen = new Pen(Theme.Border)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            base.OnPaint(e);
        }

        void FillMatches()
        {
            string q = fName.Box.Text.Trim(), ph = fPhone.Box.Text.Trim();
            var found = new List<Patient>();
            if (q.Length >= 2) found.AddRange(Store.Similar(q, 12));
            if (Store.PhoneDigits(ph).Length >= 6) foreach (var x in Store.Similar(ph, 6)) if (!found.Any(f => f.Id == x.Id)) found.Insert(0, x);
            found = found.Where(x => x.Id != P.Id).Take(12).ToList();
            matches.SuspendLayout();
            foreach (Control c in matches.Controls.Cast<Control>().ToList()) c.Dispose();
            matches.Controls.Clear();
            var counts = Store.Counts();
            string nq = Store.Norm(q), dq = Store.PhoneDigits(ph);
            foreach (var p in found)
            {
                int n; counts.TryGetValue(p.Id, out n);
                bool strong = (nq != "" && Store.Norm(p.Name) == nq) ||
                    (dq.Length >= 7 && (Store.PhoneDigits(p.Phone1).EndsWith(dq.Substring(dq.Length - 7)) || Store.PhoneDigits(p.Phone2).EndsWith(dq.Substring(dq.Length - 7))));
                var r = new MatchRow(p, n, strong) { Width = matches.ClientSize.Width - 22, Compact = true };
                r.Click += (s, e) => { if (!isNew) return; string be = BookError(); if (be != null) { sub.Text = be; return; } Chosen = ((MatchRow)s).P; DoBook(Chosen); DialogResult = DialogResult.OK; };
                matches.Controls.Add(r);
            }
            matches.ResumeLayout();
            if (!isNew) matchHead.Text = found.Count == 0 ? "NO LOOK-ALIKE PATIENTS" : "LOOK-ALIKE PATIENTS";
            else matchHead.Text = q.Length < 2 && dq.Length < 6 ? "ALREADY HERE?  START TYPING" : found.Count == 0 ? "✓  NEW — NOBODY LIKE THIS YET" : "ALREADY HERE?  CLICK TO OPEN";
            matchHead.ForeColor = found.Any() ? Theme.Orange : found.Count == 0 && q.Length >= 2 ? Theme.Green : Theme.Dim;
        }

        void SaveClose()
        {
            if (bookOnly)
            {
                string err = BookError();
                if (err != null) { sub.Text = err; return; }
                DoBook(P);
                if (Booked) DialogResult = DialogResult.OK; else sub.Text = "The appointment could not be saved. Try again.";
                return;
            }
            string name = fName.Box.Text.Trim();
            if (name == "") { fName.Box.Focus(); sub.Text = "Type the patient's name first."; return; }
            string bookErr = BookError();
            if (bookErr != null) { sub.Text = bookErr; return; }
            int age; int.TryParse(fAge.Box.Text.Trim(), out age);
            if (isNew)
            {
                string nn = Store.Norm(name), ph = Store.PhoneDigits(fPhone.Box.Text), ph2 = Store.PhoneDigits(fPhone2.Box.Text);
                Func<string, string, bool> samePhone = (a, b) => a.Length >= 7 && b.Length >= 7 && a.Substring(a.Length - 7) == b.Substring(b.Length - 7);
                var twin = Store.Patients.FirstOrDefault(x => Store.Norm(x.Name) == nn ||
                    new[] { ph, ph2 }.Any(a => samePhone(a, Store.PhoneDigits(x.Phone1)) || samePhone(a, Store.PhoneDigits(x.Phone2))));
                if (twin != null)
                {
                    var r = MessageBox.Show(this, twin.Name + (twin.Phone1 != "" ? "   " + twin.Phone1 : "") + " is already here.\n\nYes – open that patient\nNo – add a new patient anyway",
                        "Same patient?", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    if (r == DialogResult.Cancel) return;
                    if (r == DialogResult.Yes) { Chosen = twin; DoBook(twin); DialogResult = DialogResult.OK; return; }
                }
            }
            if (!Store.Lib.IsKp && string.IsNullOrEmpty(P.Code)) P.Code = Store.NewCode();
            P.Name = name; P.Phone1 = fPhone.Box.Text.Trim(); P.Phone2 = fPhone2.Box.Text.Trim();
            P.Address = fAddress.Box.Text.Trim(); P.Email = fEmail.Box.Text.Trim(); P.Notes = fNotes.Box.Text.Trim(); P.MedicalHistory = fMed.Box.Text.Trim();
            string gsex = ChosenSex();
            if (gsex != "") P.Gender = gsex;
            if (cBirth.Checked) { P.BirthDate = dBirth.Value.ToString("yyyy-MM-dd"); P.AgeYears = 0; P.AgeOn = ""; }
            else { P.BirthDate = ""; P.AgeYears = Math.Max(0, Math.Min(120, age)); P.AgeOn = DateTime.Today.ToString("yyyy-MM-dd"); }
            try { Store.SavePatient(P); }
            catch (Exception ex) { Log.Write("Patient not saved", ex); MessageBox.Show(this, "The patient could not be saved: " + ex.Message, Text); return; }
            if (gsex != "") Genders.Confirm(P.Id, gsex);
            DoBook(P);
            DialogResult = DialogResult.OK;
        }

        /// <summary>Self-test: on several screens and scalings, with the details closed or open, Save is really on the card and every field can be scrolled to.
        /// Made-up patients only; nothing is saved.</summary>
        public static int SelfTest(string dir)
        {
            System.IO.Directory.CreateDirectory(dir);
            var log = new System.Text.StringBuilder(); int bad = 0, n = 0;
            Action<bool, string> check = (ok, what) => { log.AppendLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) bad++; };
            try
            {
                string data = System.IO.Path.Combine(dir, "data"); System.IO.Directory.CreateDirectory(data);
                var s = new Settings { DataDir = data, KpDataDir = "" };
                Settings.Current = s; Chairside.S = s; Store.Open(data, s);
                Theme.Use(false); Theme.SetZoom(100);
                log.AppendLine("real screen: " + Screen.PrimaryScreen.Bounds.Size);   // Windows keeps a window about as small as the real screen
                foreach (var screen in new[] { new Size(1920, 1040), new Size(1366, 728), new Size(1280, 680) })
                foreach (float scale in new[] { 1f, 1.25f, 1.5f })
                foreach (string kind in new[] { "edit, details filled", "edit, no details", "new" })
                {
                    if (scale > 1f && screen.Width < 1900) continue;   // nobody scales these up
                    TestArea = new Rectangle(0, 0, screen.Width, screen.Height);
                    var p = kind == "new" ? null : new Patient { Name = "Test Patient", Phone1 = "01000000000" };
                    if (kind == "edit, details filled") { p.Address = "Test street"; p.Notes = "Test note"; }
                    using (var f = new PatientCardForm(p))
                    {
                        f.TopMost = true; f.StartPosition = FormStartPosition.Manual; f.Location = new Point(0, 0);
                        if (scale != 1f) f.Scale(new SizeF(scale, scale));
                        f.Show(); Application.DoEvents();
                        for (int step = 0; step < 3; step++)   // as opened, then the details link pressed twice
                        {
                            if (step > 0) { f.ShowMore(!f.moreOn); Application.DoEvents(); }
                            string at = screen.Width + "x" + screen.Height + " at " + (int)(scale * 100) + "%, " + kind + ", details " + (f.moreOn ? "open" : "closed") + (step == 0 ? " (as opened)" : "");
                            if (step == 0) check(f.moreOn == (kind == "edit, details filled"), at + ": the details open only when there are some");
                            check(f.Top >= 0 && f.Bottom <= screen.Height, at + ": the card is inside the screen");
                            using (var bmp = new Bitmap(f.Width, f.Height)) { f.Refresh(); Application.DoEvents(); using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(f.Location, Point.Empty, f.Size); bmp.Save(System.IO.Path.Combine(dir, (++n).ToString("00") + ".png")); }
                            log.AppendLine("      picture " + n.ToString("00"));
                            check(f.OnTop(f.save) && f.OnTop(f.cancel), at + ": Save and Cancel can be seen and clicked");
                            var fields = new List<Field> { f.fName, f.fAge, f.fPhone };
                            if (f.moreOn) fields.AddRange(new[] { f.fPhone2, f.fEmail, f.fAddress, f.fMed, f.fNotes });
                            foreach (var x in fields)
                            {
                                f.ScrollControlIntoView(x.Box); Application.DoEvents();
                                check(f.OnTop(x.Box) && f.OnTop(f.save), at + ": " + x.Placeholder.Split(':')[0] + " reached, Save still there");
                            }
                            f.AutoScrollPosition = new Point(0, 0); Application.DoEvents();
                            check(f.OnTop(f.save), at + ": Save still there after scrolling back");
                        }
                    }
                }
            }
            catch (Exception ex) { check(false, ex.ToString()); }
            finally { TestArea = Rectangle.Empty; }
            log.AppendLine(bad == 0 ? "ALL OK" : bad + " FAILED");
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "report.txt"), log.ToString(), System.Text.Encoding.UTF8);
            return bad == 0 ? 0 : 1;
        }

        /// <summary>Self-test: all of the control is inside the card, with nothing over its corners or middle.</summary>
        bool OnTop(Control c)
        {
            foreach (var q in new[] { new Point(3, 3), new Point(c.Width - 4, c.Height - 4), new Point(c.Width / 2, c.Height / 2) })
            {
                var pt = PointToClient(c.PointToScreen(q));
                if (!ClientRectangle.Contains(pt)) return false;
                Control at = this;
                while (at != c)
                {
                    var next = at.GetChildAtPoint(at.PointToClient(PointToScreen(pt)), GetChildAtPointSkip.Invisible);
                    if (next == null) return false;
                    at = next;
                }
            }
            return true;
        }

        protected override void OnFormClosed(FormClosedEventArgs e) { wait.Dispose(); base.OnFormClosed(e); }
    }
}
