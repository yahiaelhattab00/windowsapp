using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Finds patients entered more than once (same name written a bit differently, or the same phone with the
    /// same first name) so they can be merged in one click, with the merge from Merges (which can be undone).</summary>
    public static class Duplicates
    {
        public class Group
        {
            public Patient Keep;
            public List<Patient> Others = new List<Patient>();
            public bool Sure;            // ticked for "Merge ticked" when nothing in the details disagrees
            public string Why = "";
            public string Warning = "";  // what disagrees, when something does
            public List<Patient> All { get { var l = new List<Patient> { Keep }; l.AddRange(Others); return l; } }
        }

        // ---------- pairs the doctor said are two different people ----------
        static readonly object L = new object();
        static HashSet<string> notSame;
        static string FilePath { get { return Path.Combine(Settings.Dir, "not-duplicates.json"); } }
        static string PairKey(string a, string b) { return string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a; }
        static HashSet<string> NotSame()
        {
            lock (L)
            {
                if (notSame != null) return notSame;
                try { if (File.Exists(FilePath)) notSame = new HashSet<string>(new JavaScriptSerializer().Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? new List<string>()); }
                catch (Exception ex) { Log.Write("Not-duplicates list unreadable", ex); }
                if (notSame == null) notSame = new HashSet<string>();
                return notSame;
            }
        }
        public static void MarkDifferent(IEnumerable<Patient> people)
        {
            var ids = people.Select(p => p.Id).ToList();
            lock (L)
            {
                var s = NotSame();
                for (int i = 0; i < ids.Count; i++) for (int j = i + 1; j < ids.Count; j++) s.Add(PairKey(ids[i], ids[j]));
                try { Directory.CreateDirectory(Settings.Dir); Store.WriteAtomic(FilePath, new JavaScriptSerializer().Serialize(s.ToList())); }
                catch (Exception ex) { Log.Write("Not-duplicates list not saved", ex); }
            }
        }

        // ---------- matching ----------
        /// <summary>Name with Arabic letter forms joined and all spaces taken out: "عبد الرحمن" = "عبدالرحمن", "أحمد" = "احمد".</summary>
        public static string NameKey(string name) { return Store.Norm(name).Replace(" ", ""); }
        static string[] Words(string name) { return Store.Norm(name).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); }

        /// <summary>Phone made comparable: last 10 digits, so 01012345678, +201012345678 and 00201012345678 are one number.</summary>
        public static string PhoneKey(string s)
        {
            string d = Store.Digits(s);
            if (d.Length < 8) return "";
            return d.Length > 10 ? d.Substring(d.Length - 10) : d.TrimStart('0');
        }
        static HashSet<string> Phones(Patient p)
        {
            var h = new HashSet<string>();
            foreach (var ph in new[] { p.Phone1, p.Phone2 }) { var k = PhoneKey(ph); if (k != "") h.Add(k); }
            return h;
        }

        /// <summary>One name is the other with more words at the end ("احمد محمد علي" and "احمد محمد علي حسن").</summary>
        static bool Prefix(string[] a, string[] b)
        {
            var s = a.Length <= b.Length ? a : b; var l = a.Length <= b.Length ? b : a;
            if (s.Length < 3 || s.Length == l.Length) return false;
            for (int i = 0; i < s.Length; i++) if (s[i] != l[i]) return false;
            return true;
        }

        static string Conflict(Patient a, Patient b)
        {
            var pa = Phones(a); var pb = Phones(b);
            if (pa.Count > 0 && pb.Count > 0 && !pa.Overlaps(pb)) return "different phones";
            DateTime da, db;
            if (Store.TryDate(a.BirthDate, out da) && Store.TryDate(b.BirthDate, out db) && da.Date != db.Date) return "different birth dates";
            if (!string.IsNullOrEmpty(a.Gender) && !string.IsNullOrEmpty(b.Gender) && a.Gender != b.Gender) return "different genders";
            if (a.AgeYears > 0 && b.AgeYears > 0 && !Store.TryDate(a.BirthDate, out da) && !Store.TryDate(b.BirthDate, out db) && Math.Abs(a.AgeYears - b.AgeYears) > 3) return "different ages";
            return "";
        }

        static int Filled(Patient p)
        {
            return new[] { p.Phone1, p.Phone2, p.BirthDate, p.Gender, p.Address, p.Email, p.MedicalHistory, p.Notes }.Count(s => !string.IsNullOrWhiteSpace(s));
        }

        /// <summary>Likely duplicates on the patient list, the surest first. The patient kept is the one with the most X-rays,
        /// then the one entered first.</summary>
        public static List<Group> Find()
        {
            var people = Store.Patients.Where(p => p != null && !string.IsNullOrEmpty(p.Id) && !string.IsNullOrWhiteSpace(p.Name) && !Merges.MergedAway(p.Id))
                .GroupBy(p => p.Id).Select(g => g.First()).ToList();
            var ns = NotSame();
            int n = people.Count;
            var parent = Enumerable.Range(0, n).ToArray();
            Func<int, int> root = null; root = i => parent[i] == i ? i : (parent[i] = root(parent[i]));
            var how = new Dictionary<string, string>();                 // pair → why they look the same
            Action<int, int, string> link = (i, j, why) =>
            {
                if (i == j || ns.Contains(PairKey(people[i].Id, people[j].Id))) return;
                string k = PairKey(people[i].Id, people[j].Id);
                if (!how.ContainsKey(k)) how[k] = why;
                parent[root(i)] = root(j);
            };

            var keys = people.Select(p => NameKey(p.Name)).ToArray();
            var words = people.Select(p => Words(p.Name)).ToArray();
            var phones = people.Select(Phones).ToArray();

            // same name, however it was spaced or spelled with أ/ا, ة/ه, ى/ي
            foreach (var g in Enumerable.Range(0, n).Where(i => keys[i].Length >= 2).GroupBy(i => keys[i]).Where(g => g.Count() > 1))
            { var l = g.ToList(); for (int a = 0; a < l.Count; a++) for (int b = a + 1; b < l.Count; b++) link(l[a], l[b], "same name"); }

            // same phone and same first name (a family often shares one phone, so the first name has to match too)
            var byPhone = new Dictionary<string, List<int>>();
            for (int i = 0; i < n; i++) foreach (var ph in phones[i]) { List<int> l; if (!byPhone.TryGetValue(ph, out l)) byPhone[ph] = l = new List<int>(); l.Add(i); }
            foreach (var l in byPhone.Values.Where(v => v.Count > 1))
                for (int a = 0; a < l.Count; a++) for (int b = a + 1; b < l.Count; b++)
                {
                    int i = l[a], j = l[b];
                    if (keys[i] == keys[j]) { link(i, j, "same name and phone"); continue; }
                    bool first = words[i].Length > 0 && words[j].Length > 0 && words[i][0] == words[j][0];
                    bool inside = keys[i].Length >= 3 && keys[j].Length >= 3 && (keys[i].StartsWith(keys[j]) || keys[j].StartsWith(keys[i]));
                    if (first || inside) link(i, j, "same phone, similar name");
                }

            // the same name with more words added ("احمد محمد علي" / "احمد محمد علي حسن"): only suggested, not ticked
            var byFirstTwo = new Dictionary<string, List<int>>();
            for (int i = 0; i < n; i++) if (words[i].Length >= 3) { string k = words[i][0] + " " + words[i][1]; List<int> l; if (!byFirstTwo.TryGetValue(k, out l)) byFirstTwo[k] = l = new List<int>(); l.Add(i); }
            foreach (var l in byFirstTwo.Values.Where(v => v.Count > 1 && v.Count < 60))
                for (int a = 0; a < l.Count; a++) for (int b = a + 1; b < l.Count; b++)
                    if (Prefix(words[l[a]], words[l[b]])) link(l[a], l[b], "longer name");

            Dictionary<string, int> counts = null;
            try { counts = Store.Counts(); } catch (Exception ex) { Log.Write("Duplicates: X-ray counts not read", ex); }
            Func<Patient, int> xrays = p => { int c = 0; if (counts != null) counts.TryGetValue(p.Id, out c); return c; };

            var groups = new List<Group>();
            foreach (var g in Enumerable.Range(0, n).GroupBy(root).Where(g => g.Count() > 1))
            {
                var members = g.Select(i => people[i])
                    .OrderByDescending(xrays).ThenBy(p => string.IsNullOrEmpty(p.Created) ? "9" : p.Created, StringComparer.Ordinal).ThenByDescending(Filled).ToList();
                var grp = new Group { Keep = members[0], Others = members.Skip(1).ToList() };
                Describe(grp, how);
                groups.Add(grp);
            }
            return groups.OrderByDescending(x => x.Sure).ThenBy(x => x.Keep.Name, StringComparer.CurrentCulture).ToList();
        }

        static void Describe(Group g, Dictionary<string, string> how)
        {
            var all = g.All;
            var whys = new List<string>(); var warn = new List<string>();
            for (int a = 0; a < all.Count; a++)
                for (int b = a + 1; b < all.Count; b++)
                {
                    string w; if (how.TryGetValue(PairKey(all[a].Id, all[b].Id), out w) && !whys.Contains(w)) whys.Add(w);
                    string c = Conflict(all[a], all[b]); if (c != "" && !warn.Contains(c)) warn.Add(c);
                }
            g.Why = whys.Count == 0 ? "similar" : string.Join(", ", whys);
            // a two-word name like "محمد احمد" can belong to two people: without a shared phone it's only suggested
            bool phone = whys.Any(w => w.Contains("phone"));
            if (!phone && warn.Count == 0 && all.Min(p => Words(p.Name).Length) < 3) warn.Add("short name, no phone match");
            g.Warning = string.Join(", ", warn);
            g.Sure = warn.Count == 0 && !whys.Contains("longer name");
        }

        /// <summary>Puts a different patient of the group first, to be kept.</summary>
        public static void KeepInstead(Group g, Patient p)
        {
            if (p == null || p.Id == g.Keep.Id) return;
            var all = g.All; all.RemoveAll(x => x.Id == p.Id);
            g.Keep = p; g.Others = all;
        }
    }

    /// <summary>The list of likely duplicate patients: the surest are ticked, and one click merges them all.</summary>
    public class DuplicatesForm : Form
    {
        readonly ListView lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true, BorderStyle = BorderStyle.None, CheckBoxes = true };
        readonly Label note = new Label { Dock = DockStyle.Top, Height = 58, Padding = new Padding(2, 4, 2, 0) };
        readonly Pill mergeBtn, undoBtn;
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly List<Merges.Rec> done = new List<Merges.Rec>();
        public bool ChangedSomething;
        /// <summary>Set by the main window: the patient open there was merged into this one.</summary>
        public Action<string, string> Merged;

        public DuplicatesForm()
        {
            Text = "Duplicate patients"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(940, 560); MinimumSize = new Size(640, 380); Padding = new Padding(14);
            note.ForeColor = Theme.Dim;
            lv.Columns.Add("Keep", 250); lv.Columns.Add("Merge into it", 330); lv.Columns.Add("Why", 170); lv.Columns.Add("Check", 150);
            lv.DoubleClick += (s, e) => MergeRows(lv.SelectedItems.Cast<ListViewItem>().ToList(), false);
            lv.ItemChecked += (s, e) => UpdateButton();
            lv.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) { var it = lv.GetItemAt(e.X, e.Y); if (it != null && it.Tag is Duplicates.Group) ShowMenu(it, e.Location); } };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
            bar.Controls.Add(Theme.Btn("Close", (s, e) => Close(), 100));
            mergeBtn = Theme.Btn("Merge ticked", (s, e) => MergeRows(lv.CheckedItems.Cast<ListViewItem>().ToList(), true), 0, true); mergeBtn.Glyph = "";
            undoBtn = Theme.Btn("Undo these merges", (s, e) => UndoAll(), 0); undoBtn.Visible = false;
            bar.Controls.Add(mergeBtn); bar.Controls.Add(undoBtn);
            Controls.Add(lv); Controls.Add(note); Controls.Add(bar);
            Theme.Apply(this);
            lv.BackColor = Theme.Field; lv.ForeColor = Theme.Text;
            KeyPreview = true; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Shown += (s, e) => Fill();
        }

        static string Who(Patient p, Dictionary<string, int> counts)
        {
            int c = 0; if (counts != null) counts.TryGetValue(p.Id, out c);
            string code = string.IsNullOrWhiteSpace(p.Code) ? "" : " #" + p.Code.Trim();
            return p.Name.Trim() + code + " (" + c + " X-ray" + (c == 1 ? "" : "s") + ")";
        }

        void Fill()
        {
            Cursor = Cursors.WaitCursor;
            lv.BeginUpdate(); lv.Items.Clear();
            List<Duplicates.Group> groups; Dictionary<string, int> counts = null;
            try { groups = Duplicates.Find(); counts = Store.Counts(); }
            catch (Exception ex) { Log.Write("Finding duplicates failed", ex); groups = new List<Duplicates.Group>(); }
            foreach (var g in groups)
            {
                var it = new ListViewItem(new[] { Who(g.Keep, counts), string.Join("  ·  ", g.Others.Select(p => Who(p, counts))), g.Why, g.Warning == "" ? "" : g.Warning }) { Tag = g, Checked = g.Sure };
                if (g.Warning != "") it.ForeColor = Theme.Orange; else if (!g.Sure) it.ForeColor = Theme.Dim;
                lv.Items.Add(it);
            }
            if (groups.Count == 0) lv.Items.Add(new ListViewItem(new[] { "No duplicate patients found.", "", "", "" }) { ForeColor = Theme.Dim });
            int sure = groups.Count(g => g.Sure);
            note.Text = groups.Count == 0 ? "Every patient on the list is there once." :
                groups.Count + " patient(s) look entered more than once. " + (sure > 0 ? "The " + sure + " ticked ones match with nothing disagreeing. " : "") +
                "Orange rows have something to check (a different phone or birth date, or a short name) before you tick them. Where the copies differ, you choose what to keep. " +
                "Merge moves the X-rays to the patient kept, loses no detail, and puts the copy in the recycle bin. Right-click a row to keep the other one or to say they're different people.";
            lv.EndUpdate();
            Cursor = Cursors.Default;
            UpdateButton();
        }

        void UpdateButton()
        {
            int n = lv.CheckedItems.Cast<ListViewItem>().Count(i => i.Tag is Duplicates.Group);
            mergeBtn.Text = n == 0 ? "Merge ticked" : "Merge " + n + " ticked";
            mergeBtn.Enabled = n > 0; mergeBtn.AutoWidth(); mergeBtn.Invalidate();
        }

        void ShowMenu(ListViewItem it, Point at)
        {
            var g = (Duplicates.Group)it.Tag;
            menu.Items.Clear();
            menu.Items.Add("Merge now", null, (s, e) => MergeRows(new List<ListViewItem> { it }, false));
            foreach (var p in g.Others)
            {
                var pp = p;
                menu.Items.Add("Keep " + pp.Name.Trim() + " instead", null, (s, e) =>
                {
                    Duplicates.KeepInstead(g, pp);
                    Dictionary<string, int> c = null; try { c = Store.Counts(); } catch { }
                    it.SubItems[0].Text = Who(g.Keep, c); it.SubItems[1].Text = string.Join("  ·  ", g.Others.Select(x => Who(x, c)));
                });
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("They're different people", null, (s, e) => { Duplicates.MarkDifferent(g.All); lv.Items.Remove(it); UpdateButton(); });
            menu.Show(lv, at);
        }

        void MergeRows(List<ListViewItem> rows, bool ask)
        {
            var groups = rows.Select(r => r.Tag as Duplicates.Group).Where(g => g != null).ToList();
            if (groups.Count == 0) return;
            int people = groups.Sum(g => g.Others.Count);
            if (ask && groups.Count > 1 && MessageBox.Show(this, "Merge " + people + " duplicate patient(s) into the " + groups.Count + " patients kept?\n\nYou can undo it here, or later with right-click on a patient → Undo merge.",
                "Merge duplicates", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            // the choices first, so stopping halfway merges nothing
            var picks = new Dictionary<Duplicates.Group, Dictionary<string, string>>();
            foreach (var g in groups)
            {
                Dictionary<string, string> c;
                var a = MergeAsk.For(this, g.Keep, g.Others, groups.Count > 1, out c);
                if (a == DialogResult.Cancel) return;
                if (a == DialogResult.OK) picks[g] = c;                 // otherwise skipped: it stays on the list
            }
            groups.RemoveAll(g => !picks.ContainsKey(g));
            if (groups.Count == 0) return;
            Cursor = Cursors.WaitCursor;
            int ok = 0, stuck = 0; var errors = new List<string>();
            foreach (var g in groups)
                foreach (var p in g.Others)
                {
                    try
                    {
                        Merges.Rec rec; int left = Merges.Merge(p.Id, g.Keep.Id, out rec, picks[g]);
                        if (rec != null) done.Add(rec);
                        if (left > 0) stuck++; else ok++;
                        if (Merged != null) Merged(p.Id, g.Keep.Id);
                    }
                    catch (Exception ex) { Log.Write("Merging duplicate " + p.Name + " failed", ex); errors.Add(p.Name + ": " + ex.Message); }
                }
            Cursor = Cursors.Default;
            ChangedSomething = true;
            Fill();
            undoBtn.Visible = done.Count > 0;
            string msg = ok + " duplicate(s) merged." + (stuck > 0 ? "\n" + stuck + " kept on the list because some of their X-rays are loose files in KP Dental's folder." : "")
                + (errors.Count > 0 ? "\n\nNot merged:\n" + string.Join("\n", errors.Take(8)) : "");
            if (stuck > 0 || errors.Count > 0) MessageBox.Show(this, msg, "Merge duplicates");
            else Text = "Duplicate patients  ·  " + msg;
        }

        void UndoAll()
        {
            if (done.Count == 0) return;
            if (MessageBox.Show(this, "Put the " + done.Count + " merged patient(s) back as separate patients with their X-rays?", "Undo merges", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            Cursor = Cursors.WaitCursor;
            foreach (var r in Enumerable.Reverse(done).ToList())
                try { Merges.Undo(r); } catch (Exception ex) { Log.Write("Undo merge failed", ex); }
            done.Clear(); undoBtn.Visible = false; Text = "Duplicate patients";
            Cursor = Cursors.Default;
            ChangedSomething = true;
            Fill();
        }
    }
}
