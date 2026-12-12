using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Removed patients and X-rays stay here for 30 days and can be put back. After that they leave the bin
    /// and the lists; their files are never erased (a USB backup or the cloud copy still has them).</summary>
    public static class RecycleBin
    {
        public const int Days = 30;

        class Data
        {
            public Dictionary<string, string> Since { get; set; }    // id -> when it was removed
            public List<string> Gone { get; set; }                   // older than 30 days: no longer shown
            public Data() { Since = new Dictionary<string, string>(); Gone = new List<string>(); }
        }

        static readonly object L = new object();
        static Data data;
        static HashSet<string> gone;
        static bool dirty;
        static string FilePath { get { return Path.Combine(Settings.Dir, "recycle-bin.json"); } }

        static Data D()
        {
            if (data != null) return data;
            try { if (File.Exists(FilePath)) data = new JavaScriptSerializer().Deserialize<Data>(File.ReadAllText(FilePath)); } catch (Exception ex) { Log.Write("Recycle bin list unreadable", ex); }
            if (data == null) data = new Data();
            if (data.Since == null) data.Since = new Dictionary<string, string>();
            if (data.Gone == null) data.Gone = new List<string>();
            gone = new HashSet<string>(data.Gone);
            return data;
        }

        static void Save()
        {
            try { Directory.CreateDirectory(Settings.Dir); Store.WriteAtomic(FilePath, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(data)); }
            catch (Exception ex) { Log.Write("Recycle bin list not saved", ex); }
        }

        /// <summary>Something was just removed: its 30 days start now (unless they already started).</summary>
        public static void Note(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (L) { var d = D(); if (d.Since.ContainsKey(id) && !gone.Contains(id)) return; d.Since[id] = Store.Now(); d.Gone.Remove(id); gone.Remove(id); Save(); }
        }

        /// <summary>Put back: no longer in the bin.</summary>
        public static void Forget(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (L) { var d = D(); bool a = d.Since.Remove(id), b = d.Gone.Remove(id); gone.Remove(id); if (a || b) Save(); }
        }

        public static bool IsGone(string id) { lock (L) { D(); return gone.Contains(id); } }

        /// <summary>When it was removed. Things removed before the bin existed count from the first time the bin saw them.</summary>
        public static DateTime RemovedOn(string id)
        {
            lock (L)
            {
                var d = D(); string t; DateTime at;
                if (d.Since.TryGetValue(id, out t) && Store.TryDateTime(t, out at)) return at;
                d.Since[id] = Store.Now(); dirty = true;
                return DateTime.Now;
            }
        }

        public static int DaysLeft(string id) { return Math.Max(0, Days - (int)(DateTime.Now - RemovedOn(id)).TotalDays); }

        public class Entry
        {
            public bool IsPatient;
            public Patient P;
            public XImage X;
            public string Name, Detail;
            public DateTime On;
            public int Left;
        }

        /// <summary>Everything in the bin, newest first. Older than 30 days is moved out first.</summary>
        public static List<Entry> Entries()
        {
            var list = new List<Entry>();
            var removed = new List<Patient>();
            try { removed = Store.RemovedPatients(); } catch (Exception ex) { Log.Write("Removed patients unreadable", ex); }
            var removedIds = new HashSet<string>(removed.Select(p => p.Id));
            foreach (var p in removed)
            {
                if (IsGone(p.Id) || Merges.MergedAway(p.Id)) continue;
                var on = RemovedOn(p.Id);
                if ((DateTime.Now - on).TotalDays >= Days) { MarkGone(p.Id); continue; }
                int n = 0; try { n = Store.ImagesOf(p.Id, false).Count; } catch { }
                list.Add(new Entry { IsPatient = true, P = p, Name = p.Name, Detail = "Patient" + (string.IsNullOrEmpty(p.Code) ? "" : " #" + p.Code) + " · " + n + (n == 1 ? " X-ray" : " X-rays"), On = on, Left = DaysLeft(p.Id) });
            }
            var names = new Dictionary<string, string>();
            foreach (var p in Store.Patients) names[p.Id] = p.Name;
            List<XImage> all = new List<XImage>();
            try { all = Store.AllImagesFull(); } catch (Exception ex) { Log.Write("X-rays unreadable for the recycle bin", ex); }
            foreach (var x in all)
            {
                if (!x.Hidden || x.PatientId == "filed-to-kp" || removedIds.Contains(x.PatientId) || IsGone(x.Id)) continue;
                var on = RemovedOn(x.Id);
                if ((DateTime.Now - on).TotalDays >= Days) { MarkGone(x.Id); continue; }
                string who; if (!names.TryGetValue(x.PatientId ?? "", out who)) who = x.PatientId == "" ? "Inbox" : "Patient";
                string d = Teeth.Describe(x.Teeth); if (d == "") d = "X-ray"; else d = "X-ray · " + d;
                if (x.TakenAt != DateTime.MinValue) d += " · taken " + x.TakenAt.ToString("dd/MM/yyyy");
                list.Add(new Entry { X = x, Name = who, Detail = d, On = on, Left = DaysLeft(x.Id) });
            }
            lock (L) if (dirty) { dirty = false; Save(); }
            return list.OrderByDescending(e => e.On).ToList();
        }

        static void MarkGone(string id)
        {
            lock (L) { var d = D(); if (!gone.Contains(id)) { d.Gone.Add(id); gone.Add(id); Save(); Log.Write("Recycle bin: " + id + " was there " + Days + " days and left the bin (files kept)"); } }
        }

        /// <summary>Moves out what has been in the bin for 30 days (at start and once a day).</summary>
        public static void Sweep()
        {
            try { Entries(); } catch (Exception ex) { Log.Write("Recycle bin sweep failed", ex); }
        }

        public static void PutBack(Entry e)
        {
            if (e.IsPatient) Store.SetPatientRemoved(e.P.Id, false);
            else { var x = Store.GetImage(e.X.Id) ?? e.X; x.Hidden = false; Store.Update(x); }
        }
    }

    /// <summary>The recycle bin window: what was removed, when, how many days are left; put back one, several or all.</summary>
    public class RecycleBinForm : Form
    {
        readonly ListView lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true, BorderStyle = BorderStyle.None };
        readonly Label note = new Label { Dock = DockStyle.Top, Height = 54, Padding = new Padding(2, 4, 2, 0) };
        public bool ChangedSomething;

        public RecycleBinForm()
        {
            Text = "Recycle bin"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(780, 520); MinimumSize = new Size(560, 380); Padding = new Padding(14);
            note.Text = "Removed patients and X-rays stay here " + RecycleBin.Days + " days, and you can put them back. After that they leave the bin. Their files are never erased, so a USB backup can still bring them back.";
            note.ForeColor = Theme.Dim;
            lv.Columns.Add("Name", 220); lv.Columns.Add("What", 290); lv.Columns.Add("Removed", 120); lv.Columns.Add("Days left", 80);
            lv.DoubleClick += (s, e) => PutBack(false);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
            bar.Controls.Add(Theme.Btn("Close", (s, e) => Close(), 100));
            bar.Controls.Add(Theme.Btn("Put back all", (s, e) => PutBack(true), 140));
            var back = Theme.Btn("Put back", (s, e) => PutBack(false), 130, true); back.Glyph = ""; back.AutoWidth();
            bar.Controls.Add(back);
            Controls.Add(lv); Controls.Add(note); Controls.Add(bar);
            Theme.Apply(this);
            lv.BackColor = Theme.Field; lv.ForeColor = Theme.Text;
            KeyPreview = true; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Shown += (s, e) => Fill();
        }

        void Fill()
        {
            Cursor = Cursors.WaitCursor;
            lv.BeginUpdate(); lv.Items.Clear();
            List<RecycleBin.Entry> list;
            try { list = RecycleBin.Entries(); } catch (Exception ex) { Log.Write("Recycle bin failed", ex); list = new List<RecycleBin.Entry>(); }
            foreach (var e in list)
            {
                var it = new ListViewItem(new[] { e.Name, e.Detail, e.On.ToString("dd/MM/yyyy"), e.Left.ToString() }) { Tag = e };
                if (e.Left <= 3) it.ForeColor = Theme.Orange;
                lv.Items.Add(it);
            }
            if (list.Count == 0) lv.Items.Add(new ListViewItem(new[] { "The recycle bin is empty.", "", "", "" }) { ForeColor = Theme.Dim });
            lv.EndUpdate();
            Cursor = Cursors.Default;
        }

        void PutBack(bool all)
        {
            var items = (all ? lv.Items.Cast<ListViewItem>() : lv.SelectedItems.Cast<ListViewItem>()).Select(i => i.Tag as RecycleBin.Entry).Where(e => e != null).ToList();
            if (items.Count == 0) return;
            if (all && MessageBox.Show(this, "Put back all " + items.Count + " items?", "Recycle bin", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            Cursor = Cursors.WaitCursor;
            int ok = 0;
            foreach (var e in items)
                try { RecycleBin.PutBack(e); ok++; } catch (Exception ex) { Log.Write("Put back failed", ex); }
            Cursor = Cursors.Default;
            ChangedSomething = true;
            Fill();
        }
    }
}
