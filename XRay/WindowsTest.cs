using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Self-test of the small windows and lists (duplicates, recycle bin, restore, chooser, questions, messages): opens each one in
    /// the light and the dark theme with made-up patients, checks that the buttons can be seen and that ticks, choices and keys work, and saves a picture.</summary>
    static class WindowsTest
    {
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint f, uint x, uint y, uint d, int e);
        static string dir, now = ""; static int bad; static readonly StringBuilder log = new StringBuilder();
        static void Check(bool ok, string what) { log.AppendLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) bad++; }
        static void Wait(int ms) { var end = DateTime.Now.AddMilliseconds(ms); do { Application.DoEvents(); Thread.Sleep(10); } while (DateTime.Now < end); }
        static void Click(Point p) { SetCursorPos(p.X, p.Y); Wait(80); mouse_event(2, 0, 0, 0, 0); mouse_event(4, 0, 0, 0, 0); Wait(150); }
        static void Shot(Form f, string name)
        {
            var r = f.Bounds; r.Inflate(12, 12);
            using (var b = new Bitmap(r.Width, r.Height)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size); b.Save(Path.Combine(dir, name + ".png")); }
        }
        static T Get<T>(object o, string field) where T : class { return o.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public).GetValue(o) as T; }
        static IEnumerable<Control> All(Control c) { foreach (Control k in c.Controls) { yield return k; foreach (var x in All(k)) yield return x; } }

        static void Open(string name, Func<Form> make, Action<Form> then = null)
        {
            now = name;
            using (var f = make())
            {
                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(60, 40); f.ShowInTaskbar = false; f.TopMost = true;
                f.Show(); f.Activate(); Wait(500);
                if (then != null) then(f);
                Wait(150);
                Shot(f, name);
                foreach (var b in All(f).OfType<Button>().Where(b => b.Visible))
                    Check(f.ClientRectangle.Contains(f.RectangleToClient(b.RectangleToScreen(b.ClientRectangle))), name + ": the button \"" + b.Text + "\" is inside the window");
                f.Close();
            }
        }

        static void Asked(string name, Func<DialogResult> ask, string keys, DialogResult want)
        {
            now = name;
            var t = new System.Windows.Forms.Timer { Interval = 700 };
            t.Tick += (s, e) =>
            {
                t.Stop();
                var a = Screen.PrimaryScreen.Bounds;
                using (var b = new Bitmap(760, 420)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(a.Width / 2 - 380, a.Height / 2 - 210, 0, 0, b.Size); b.Save(Path.Combine(dir, name + ".png")); }
                SendKeys.Send(keys);
            };
            t.Start();
            var r = ask();
            Check(r == want, name + ": " + keys + " answers " + want + " (got " + r + ")");
        }

        static void Rows(ListView lv, params string[][] rows)
        {
            lv.Items.Clear();
            foreach (var r in rows) lv.Items.Add(new ListViewItem(r) { Tag = r });
        }

        public static int SelfTest(string folder)
        {
            dir = folder; Directory.CreateDirectory(dir);
            // a window that never closes must fail the test, not hold up the build
            new Thread(() => { Thread.Sleep(150000); lock (log) File.WriteAllText(Path.Combine(dir, "report.txt"), log + "FAIL  stuck at " + now); Environment.Exit(1); }) { IsBackground = true }.Start();
            try
            {
                Application.EnableVisualStyles(); MessageBox.Always = true;
                ToolStripManager.Renderer = new MenuLook();
                string data = Path.Combine(dir, "data"); Directory.CreateDirectory(data);
                var s = new Settings { DataDir = data, KpDataDir = "" };
                Settings.Current = s; Chairside.S = s; Store.Open(data, s);
                string[] fn = { "Mona Adel", "Ahmed Samir", "Sara Fathy", "Omar Nabil", "Laila Kamal", "Youssef Rashad", "Nour Zaki", "محمد علي" };
                for (int i = 0; i < 24; i++)
                    Store.SavePatient(new Patient { Id = "t" + i, Code = (i + 1).ToString(), Name = fn[i % 8] + (i % 8 == 7 ? " تجربة" : " Demo") + (i < 8 ? "" : " " + (char)('A' + i)), Phone1 = "010000000" + (10 + i), Gender = i % 2 == 0 ? "Female" : "Male", BirthDate = "1990-05-1" + i % 10 });
                for (int i = 0; i < 4; i++) Store.SavePatient(new Patient { Id = "d" + i, Code = (90 + i).ToString(), Name = fn[i] + " Demo", Phone1 = i == 2 ? "01200000000" : "010000000" + (10 + i), Gender = i % 2 == 0 ? "Female" : "Male", BirthDate = i == 1 ? "1988-02-02" : "" });
                for (int i = 20; i < 24; i++) Store.SetPatientRemoved("t" + i, true);

                using (var back = new Form { FormBorderStyle = FormBorderStyle.None, WindowState = FormWindowState.Maximized, BackColor = Color.FromArgb(120, 130, 125), ShowInTaskbar = false })
                {
                    back.Show(); Wait(300);
                    foreach (bool dark in new[] { false, true })
                    {
                        Theme.Use(dark); Theme.SetZoom(100);
                        string d = dark ? "dark-" : "light-";
                        Open(d + "01-duplicates", () => new DuplicatesForm(), f =>
                        {
                            var lv = Get<ListView>(f, "lv");
                            Check(lv.Items.Count >= 3, d + "duplicates: found " + lv.Items.Count);
                            var r = lv.Items[0].Bounds; bool was = lv.Items[0].Checked;
                            Click(lv.PointToScreen(new Point(r.X + lv.Items[0].GetBounds(ItemBoundsPortion.Icon).X - r.X - 9 < 6 ? 12 : lv.Items[0].GetBounds(ItemBoundsPortion.Icon).X - 9, r.Y + r.Height / 2)));
                            Check(lv.Items[0].Checked != was, d + "duplicates: a click on the box ticks it");
                            Click(lv.PointToScreen(new Point(r.X + 200, r.Y + r.Height / 2)));
                            Check(lv.Items[0].Selected && lv.Items[0].Checked != was, d + "duplicates: a click on the name chooses the row and leaves the tick");
                            r = lv.Items[1].Bounds; SetCursorPos(lv.PointToScreen(new Point(r.X + 300, r.Y + r.Height / 2)).X, lv.PointToScreen(new Point(0, r.Y + r.Height / 2)).Y); Wait(200);
                        });
                        Open(d + "02-recycle-bin", () => new RecycleBinForm(), f => { var lv = Get<ListView>(f, "lv"); Check(lv.Items.Count == 4, d + "recycle bin: 4 patients (" + lv.Items.Count + ")"); lv.Items[1].Selected = true; });
                        Open(d + "03-restore", () => new RestoreForm(Path.Combine(dir, "none")), f => Rows(Get<ListView>(f, "lv"), Enumerable.Range(0, 40).Select(i => new[] { fn[i % 8] + " Demo", "010000000" + (10 + i), (i % 7).ToString(), i % 9 == 0 ? "Removed at the time" : "In the list" }).ToArray()));
                        Open(d + "04-other-clinics", () => new PutBackForm("DEMO"), f =>
                        {
                            var lv = Get<ListView>(f, "list"); var pics = Get<ImageList>(f, "pics");
                            using (var b = new Bitmap(56, 56)) { using (var g = Graphics.FromImage(b)) { g.Clear(Color.FromArgb(30, 30, 30)); g.FillEllipse(Brushes.Silver, 14, 6, 28, 44); } pics.Images.Add("x", (Bitmap)b.Clone()); }
                            lv.Items.Clear();
                            for (int i = 0; i < 5; i++) { var it = new ListViewItem(new[] { "Mon 2" + i + " Dec  14:0" + i, "ROOM 2", fn[i], i == 3 ? "— choose —" : fn[i + 1], i % 2 == 0 ? "This app's own record" : "Taken by another login" }) { ImageKey = i < 4 ? "x" : "", Tag = new PutBack.Row { BackPid = "t1", NowPid = "t2", ImageId = "no" }, Checked = i % 2 == 0 }; lv.Items.Add(it); }
                        });
                        Open(d + "05-sensor-shots", () => new SensorShotsForm(() => null, (a, b) => { }), f => Rows(Get<ListView>(f, "list"), Enumerable.Range(0, 5).Select(i => new[] { "Mon 2" + i + " Dec  14:0" + i, i == 1 ? "Not in a patient" : fn[i], "shot-000" + i + ".png" }).ToArray()));
                        Open(d + "06-choose-patient", () => new PatientPicker("Put this X-ray back to…"), f =>
                        {
                            var q = Get<TextBox>(f, "q"); q.Focus(); SendKeys.SendWait("demo"); Wait(200);
                            Check(q.Text == "demo", d + "chooser: typing works (" + q.Text + ")");
                            var l = Get<ListBox>(f, "list"); Click(l.PointToScreen(new Point(60, l.GetItemRectangle(2).Y + 8))); Check(l.SelectedIndex == 2, d + "chooser: a click chooses the third patient");
                        });
                        Open(d + "07-edit-patient", () => new PatientCardForm(new Patient { Id = "zz", Name = "Test Patient", Phone1 = "01000000000", Address = "Test street", Notes = "Test note", BirthDate = "1996-12-29", Gender = "Male" }));
                        Open(d + "08-new-patient", () => new PatientCardForm(null, "Mona Adel"));
                        // the booking part shows only on a PC linked to the clinic app: a made-up link, only while the window is built
                        s.ClinicToken = Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes("made-up"), Encoding.UTF8.GetBytes("ElhattabXRay|clinic"), System.Security.Cryptography.DataProtectionScope.LocalMachine));
                        Open(d + "22-booking", () => { try { return new PatientCardForm(Store.GetPatient("t1"), null, null, true); } finally { s.ClinicToken = ""; } }, f =>
                        {
                            Check(Get<NumericUpDown>(f, "bPaid").Height >= 32 && Get<DateTimePicker>(f, "bDate").Height >= 32, d + "booking: the date and number boxes are as tall as the others");
                            var n = Get<NumericUpDown>(f, "bPaid"); n.Focus(); SendKeys.SendWait("{UP}{UP}"); Wait(100); Check(n.Value == 2, d + "booking: the arrow keys count up (" + n.Value + ")");
                            Click(n.PointToScreen(new Point(n.Width - 14, n.Height - 9))); Check(n.Value == 1, d + "booking: the down arrow counts down (" + n.Value + ")");
                        });
                        Open(d + "09-find-patient", () => new FindPatientForm(), f => { Get<Field>(f, "box").Box.Text = "Sara"; Wait(500); });
                        var qs = Merges.Differences(new[] { new Patient { Id = "a", Name = "Mona Adel", Phone1 = "01000000010", BirthDate = "1990-05-10", Gender = "Female", Address = "Damietta" }, new Patient { Id = "b", Name = "Mona Adel Demo", Phone1 = "01200000000", BirthDate = "1991-05-10", Gender = "Female", Address = "New Damietta, a very long street name that goes on, building 12, third floor, beside the pharmacy" } });
                        Open(d + "10-merge", () => new MergeAsk(new Patient { Name = "Mona Adel" }, qs, true), f =>
                        {
                            var rb = All(f).OfType<RadioButton>().ToList();
                            Check(rb.Count >= 4 && rb.All(x => !x.Checked), d + "merge: nothing chosen in advance (" + rb.Count + " choices)");
                            Click(rb[1].PointToScreen(new Point(12, rb[1].Height / 2)));
                            Check(rb[1].Checked && rb.Count(x => x.Checked) == 1, d + "merge: a click chooses one");
                            var ok = Get<Pill>(f, "ok"); Check(!ok.Enabled, d + "merge: Merge waits for every question");
                        });
                        Open(d + "11-teeth", () => new ToothPicker("16 26", "Tooth you're working on"));
                        Open(d + "12-help", () => new HelpForm());
                        Open(d + "13-passcode", () => new PasscodeForm("Settings", "Type the passcode"), f => SendKeys.SendWait("12"));
                        Asked(d + "14-text", () => Ask.Text(back, "Rename", "What should it be called?", "Upper right") == null ? DialogResult.Cancel : DialogResult.OK, "{ENTER}", DialogResult.OK);
                        Asked(d + "15-date", () => Ask.Taken(back, new XImage { Id = "q", Taken = "2026-12-01 10:30:00" }) == null ? DialogResult.Cancel : DialogResult.OK, "{ESC}", DialogResult.Cancel);
                        Asked(d + "16-case", () => Ask.Case(back, new CaseRecord { PatientName = "Mona Adel", Start = "2026-12-01 10:30:00", End = "2026-12-01 11:10:00" }) ? DialogResult.OK : DialogResult.Cancel, "{ESC}", DialogResult.Cancel);
                        Asked(d + "17-choice", () => Ask.Choice(back, "Backup", "There is a backup already. What should happen?", new[] { "Update the old one", "Make a new save" }) == null ? DialogResult.Cancel : DialogResult.OK, "{ESC}", DialogResult.Cancel);
                        Asked(d + "18-message", () => MessageBox.Show(back, "Delete this X-ray?\n\nIt goes to the recycle bin and can be put back for 30 days.", "Delete X-ray", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning), "{ESC}", DialogResult.Cancel);
                        Asked(d + "19-message-yes-no", () => MessageBox.Show(back, "Mona Adel Demo is already here.\n\nYes – open that patient\nNo – add a new patient anyway", "Same patient?", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question), "n", DialogResult.No);
                        Asked(d + "20-message-info", () => MessageBox.Show(back, "The report is saved on your Desktop.", "Report a problem"), "{ESC}", DialogResult.OK);
                        Asked(d + "21-message-second", () => MessageBox.Show(back, "Add a new patient anyway?", "New patient", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2), "{ENTER}", DialogResult.No);
                    }
                }
            }
            catch (Exception ex) { Check(false, ex.ToString()); }
            log.AppendLine(bad == 0 ? "ALL OK" : bad + " FAILED");
            File.WriteAllText(Path.Combine(dir, "report.txt"), log.ToString(), Encoding.UTF8);
            return bad == 0 ? 0 : 1;
        }
    }
}
