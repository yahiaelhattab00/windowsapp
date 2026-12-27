using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Statistics: patients, X-rays, busy times, teeth, sensor use and case times.</summary>
    public class StatsPage : Panel
    {
        readonly Settings S;
        readonly Panel body;
        readonly Label note;
        readonly List<Control> tiles = new List<Control>();
        readonly List<Card> cards = new List<Card>();
        bool busy;
        public Action<Patient> OpenPatient;

        public StatsPage(Settings s)
        {
            S = s;
            Dock = DockStyle.Fill; BackColor = Theme.Back; Visible = false;
            var header = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Theme.Back };
            header.Controls.Add(new Label { Text = "Your clinic in numbers", AutoSize = true, Font = Theme.Small, ForeColor = Theme.Dim, Location = new Point(2, 4), BackColor = Theme.Back });
            header.Controls.Add(new Label { Text = "Statistics", AutoSize = true, Font = Theme.Big, ForeColor = Theme.Text, Location = new Point(0, 22), BackColor = Theme.Back });
            var refresh = Theme.Btn("Refresh", (a, b) => Reload()); refresh.Glyph = ""; refresh.AutoWidth(); refresh.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(refresh);
            header.Resize += (a, b) => refresh.Location = new Point(header.Width - refresh.Width, 24);
            note = new Label { AutoSize = true, Font = Theme.UiFont, ForeColor = Theme.Dim, Location = new Point(4, 4), Text = "Counting…", BackColor = Theme.Back };
            body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Back }; Theme.DarkBars(body);
            body.Controls.Add(note);
            body.Resize += (a, b) => Arrange();
            Controls.Add(body); Controls.Add(header);
        }

        class Data
        {
            public int Patients, Xrays, Today, Week, Month, NewPatientsMonth, Inbox, Removed;
            public string[] MonthLabels; public double[] MonthXrays, MonthPatients;
            public double[] Weekday = new double[7], Hours = new double[24];
            public Dictionary<int, int> Teeth = new Dictionary<int, int>();
            public List<KeyValuePair<Patient, int>> Top = new List<KeyValuePair<Patient, int>>();
            public int Labelled; public int Upper, Lower;
            public List<CaseRecord> Cases = new List<CaseRecord>();
            public string Busiest = "";
        }

        public void Reload()
        {
            if (busy) return;
            busy = true;
            note.Text = "Counting…"; note.Visible = true;
            Task.Run(() => { try { return Compute(); } catch (Exception ex) { Log.Write("Statistics failed", ex); return null; } })
                .ContinueWith(t =>
                {
                    busy = false;
                    if (IsDisposed) return;
                    if (t.Result == null) { note.Text = "The statistics couldn't be worked out. Details are in the log."; return; }
                    Show_(t.Result);
                }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        static Data Compute()
        {
            var d = new Data();
            var patients = Store.Patients;
            var imgs = Store.AllImages();
            var now = DateTime.Now; var today = now.Date;
            var weekStart = today.AddDays(-(((int)today.DayOfWeek + 1) % 7));       // weeks start on Saturday
            var monthStart = new DateTime(now.Year, now.Month, 1);
            d.Patients = patients.Count;
            d.Removed = Store.RemovedPatients().Count;
            var filed = imgs.Where(x => x.PatientId != "").ToList();
            d.Inbox = imgs.Count - filed.Count;
            d.Xrays = filed.Count;
            foreach (var x in imgs)
            {
                var t = x.TakenAt; if (t == DateTime.MinValue) continue;
                if (t.Date == today) d.Today++;
                if (t >= weekStart) d.Week++;
                if (t >= monthStart) d.Month++;
                d.Weekday[(int)t.DayOfWeek]++;
                d.Hours[t.Hour]++;
                foreach (var n in Teeth.Parse(x.Teeth)) { int c; d.Teeth.TryGetValue(n, out c); d.Teeth[n] = c + 1; }
                if (x.Teeth != "") { d.Labelled++; var q = Teeth.Parse(x.Teeth).Select(n => n / 10 % 5).ToList(); if (q.Any(k => k == 1 || k == 2)) d.Upper++; if (q.Any(k => k == 3 || k == 4)) d.Lower++; }
            }
            // last 12 months
            d.MonthLabels = new string[12]; d.MonthXrays = new double[12]; d.MonthPatients = new double[12];
            for (int i = 0; i < 12; i++)
            {
                var m = monthStart.AddMonths(i - 11);
                d.MonthLabels[i] = m.ToString("MMM", CultureInfo.CurrentCulture) + (m.Month == 1 || i == 0 ? "\n" + m.Year : "");
                d.MonthXrays[i] = imgs.Count(x => x.TakenAt >= m && x.TakenAt < m.AddMonths(1));
                d.MonthPatients[i] = patients.Count(p => { DateTime c; return Store.TryDateTime(p.Created, out c) && c >= m && c < m.AddMonths(1); });
            }
            d.NewPatientsMonth = (int)d.MonthPatients[11];
            var byPatient = filed.GroupBy(x => x.PatientId).Select(g => new { g.Key, N = g.Count() }).OrderByDescending(g => g.N).Take(10).ToList();
            var map = patients.ToDictionary(p => p.Id);
            foreach (var g in byPatient) { Patient p; if (map.TryGetValue(g.Key, out p)) d.Top.Add(new KeyValuePair<Patient, int>(p, g.N)); }
            d.Cases = ElhattabXRay.Cases.All();
            int bd = Array.IndexOf(d.Weekday, d.Weekday.Max()), bh = Array.IndexOf(d.Hours, d.Hours.Max());
            if (imgs.Count > 0) d.Busiest = CultureInfo.CurrentCulture.DateTimeFormat.GetDayName((DayOfWeek)bd) + "s, around " + new DateTime(2000, 1, 1, bh, 0, 0).ToString(Settings.Clock24Now ? "HH:00" : "h tt");
            return d;
        }

        void Show_(Data d)
        {
            body.SuspendLayout();
            foreach (var c in tiles.Concat(cards.Cast<Control>()).ToList()) { body.Controls.Remove(c); c.Dispose(); }
            tiles.Clear(); cards.Clear();
            note.Visible = false;

            var done = d.Cases.Where(c => !c.Running && c.Length.TotalMinutes >= 1).ToList();
            var avg = done.Count > 0 ? TimeSpan.FromSeconds(done.Average(c => c.Length.TotalSeconds)) : TimeSpan.Zero;
            int life = Math.Max(1, S.SensorLife);
            Tile("Patients", d.Patients.ToString("N0"), d.NewPatientsMonth + " new this month");
            Tile("X-rays", d.Xrays.ToString("N0"), d.Patients > 0 ? (d.Xrays / (double)Math.Max(1, d.Patients)).ToString("0.0") + " per patient" : "");
            Tile("Today", d.Today.ToString(), d.Week + " this week");
            Tile("This month", d.Month.ToString(), DateTime.Now.ToString("MMMM"));
            Tile("Average case", done.Count > 0 ? ElhattabXRay.Cases.Words(avg) : "–", done.Count + " cases timed");
            Tile("Sensor used", S.SensorShots.ToString("N0"), Math.Min(100, S.SensorShots * 100 / life) + "% of " + life.ToString("N0"));
            Tile("Inbox", d.Inbox.ToString(), d.Inbox > 0 ? "not filed yet" : "all filed");
            Tile("Busiest", d.Busiest == "" ? "–" : d.Busiest.Split(',')[0], d.Busiest.Contains(",") ? d.Busiest.Split(',')[1].Trim() : "");

            AddCard("X-rays per month", 300, new BarChart(d.MonthLabels, d.MonthXrays) { Highlight = 11 });
            AddCard("New patients per month", 300, new BarChart(d.MonthLabels, d.MonthPatients) { Highlight = 11, Gold = true });
            var days = Enumerable.Range(0, 7).Select(i => (i + 6) % 7).ToArray();         // Saturday first
            AddCard("X-rays by day of the week", 260, new BarChart(days.Select(i => CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)i)).ToArray(), days.Select(i => d.Weekday[i]).ToArray()));
            var hrs = Enumerable.Range(7, 17).ToArray();
            AddCard("X-rays by hour", 260, new BarChart(hrs.Select(h => new DateTime(2000, 1, 1, h, 0, 0).ToString(Settings.Clock24Now ? "HH" : "htt").ToLowerInvariant()).ToArray(), hrs.Select(h => d.Hours[h]).ToArray()) { Gold = true });
            AddCard("Teeth X-rayed most", 270, new ToothHeat(d.Teeth, d.Labelled == 0 ? "No X-rays have teeth labelled yet." : d.Labelled + " labelled X-rays · " + d.Upper + " upper, " + d.Lower + " lower"));
            AddCard("Patients with the most X-rays", 270, TopList(d.Top));
            AddCard("Recent cases (click one to correct it)", 270, CaseList(d.Cases));
            AddCard("Chair time per day (last 14 days)", 270, ChairChart(d.Cases));
            foreach (var t in tiles) body.Controls.Add(t);
            foreach (var c in cards) body.Controls.Add(c);
            body.ResumeLayout();
            Arrange();
        }

        void Tile(string label, string value, string sub)
        {
            var t = new StatCard(label) { Value = value, Sub = sub, Size = new Size(220, 104) };
            tiles.Add(t);
        }

        void AddCard(string title, int h, Control inner)
        {
            var c = new Card { Height = h, Padding = new Padding(20, 52, 20, 16), Radius = 22 };
            c.Paint += (a, e) => TextRenderer.DrawText(e.Graphics, title, Theme.F("Segoe UI Semibold", 12.5f), new Point(20, 16), Theme.Text);
            inner.Dock = DockStyle.Fill;
            c.Controls.Add(inner);
            cards.Add(c);
        }

        Control TopList(List<KeyValuePair<Patient, int>> top)
        {
            var f = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            if (top.Count == 0) f.Controls.Add(new Label { Text = "No X-rays yet.", AutoSize = true, ForeColor = Theme.Dim });
            int max = top.Count > 0 ? top[0].Value : 1, i = 0;
            foreach (var kv in top)
            {
                i++;
                var p = kv.Key; int n = kv.Value; int rank = i;
                var row = new Control { Height = 24, Width = 440, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 0, 2) };
                row.Paint += (a, e) =>
                {
                    var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(row.Parent != null ? row.Parent.BackColor : Theme.Panel);
                    int w = row.Width;
                    TextRenderer.DrawText(g, rank + ".", Theme.Small, new Rectangle(0, 0, 24, 24), Theme.Dim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                    TextRenderer.DrawText(g, p.Name, Theme.UiFont, new Rectangle(30, 0, w / 2 - 30, 24), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    float bw = (w / 2f - 50) * n / Math.Max(1, max);
                    using (var path = Theme.Round(new RectangleF(w / 2f, 6, Math.Max(6, bw), 12), 6)) using (var b = new SolidBrush(Theme.Brand)) g.FillPath(b, path);
                    TextRenderer.DrawText(g, n.ToString(), Theme.Small, new Point((int)(w / 2f + bw + 6), 4), Theme.Dim);
                };
                row.Click += (a, e) => { var o = OpenPatient; if (o != null) o(p); };
                f.Controls.Add(row);
            }
            f.Resize += (a, e) => { foreach (Control c in f.Controls) c.Width = f.ClientSize.Width - 6; };
            return f;
        }

        Control CaseList(List<CaseRecord> all)
        {
            var f = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            var list = all.OrderByDescending(c => c.StartAt).Take(100).ToList();
            if (list.Count == 0) f.Controls.Add(new Label { Text = "No cases timed yet. The timer is on each patient's page.", AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = Theme.Dim });
            foreach (var c in list)
            {
                var cc = c;
                var row = new Control { Height = 24, Width = 440, Margin = new Padding(0, 0, 0, 2), Cursor = Cursors.Hand };
                row.Click += (a, e) => { if (Ask.Case(this, cc)) Reload(); };             // correct or delete it
                row.Paint += (a, e) =>
                {
                    var g = e.Graphics; g.Clear(row.Parent != null ? row.Parent.BackColor : Theme.Panel);
                    int w = row.Width;
                    TextRenderer.DrawText(g, cc.StartAt.ToString("ddd d MMM  " + Settings.TimeFormat), Theme.Small, new Rectangle(0, 0, 150, 24), Theme.Dim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                    TextRenderer.DrawText(g, cc.PatientName, Theme.UiFont, new Rectangle(150, 0, w - 270, 24), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, (cc.Running ? "running " : "") + ElhattabXRay.Cases.Words(cc.Length) + (cc.Xrays > 0 ? " · " + cc.Xrays + " X" : ""), Theme.Bold, new Rectangle(w - 120, 0, 120, 24), cc.Running ? Theme.Orange : Theme.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                };
                f.Controls.Add(row);
            }
            f.Resize += (a, e) => { foreach (Control c in f.Controls) c.Width = f.ClientSize.Width - 6; };
            return f;
        }

        Control ChairChart(List<CaseRecord> all)
        {
            var labels = new string[14]; var mins = new double[14];
            for (int i = 0; i < 14; i++)
            {
                var day = DateTime.Today.AddDays(i - 13);
                labels[i] = day.ToString("d") == DateTime.Today.ToString("d") ? "today" : day.ToString("ddd").Substring(0, Math.Min(2, day.ToString("ddd").Length)) + "\n" + day.Day;
                mins[i] = Math.Round(all.Where(c => c.StartAt.Date == day).Sum(c => c.Length.TotalMinutes));
            }
            return new BarChart(labels, mins) { Highlight = 13, Unit = " min" };
        }

        void Arrange()
        {
            if (body.Width < 100) return;
            const int gap = 16;
            int avail = body.ClientSize.Width - 4;
            int sx = body.AutoScrollPosition.X, sy = body.AutoScrollPosition.Y;
            // tiles: as many per row as fit
            int tw = 220, per = Math.Max(1, (avail + gap) / (tw + gap));
            // even rows (8 tiles on one line, or 4 and 4), never one alone on a line of its own
            if (tiles.Count > 0) per = tiles.Count * (190 + gap) <= avail + gap ? tiles.Count : Enumerable.Range(1, Math.Min(per, tiles.Count)).Last(k => tiles.Count % k == 0);
            tw = (avail - gap * (per - 1)) / per;
            int y = 0;
            for (int i = 0; i < tiles.Count; i++)
            {
                int col = i % per, row = i / per;
                tiles[i].SetBounds(sx + col * (tw + gap), sy + row * (104 + gap), tw, 104);
                y = row * (104 + gap) + 104 + gap;
            }
            int n = avail >= 900 ? 2 : 1, cw = (avail - gap * (n - 1)) / n;
            var hs = new int[n];
            for (int k = 0; k < n; k++) hs[k] = y;
            foreach (var c in cards)
            {
                int k = Array.IndexOf(hs, hs.Min());
                c.SetBounds(sx + k * (cw + gap), sy + hs[k], cw, c.Height);
                hs[k] += c.Height + gap;
            }
        }
    }

    /// <summary>Simple bar chart with value labels.</summary>
    public class BarChart : Control
    {
        readonly string[] labels; readonly double[] values;
        public int Highlight = -1; public bool Gold; public string Unit = "";
        public BarChart(string[] l, double[] v)
        {
            labels = l; values = v;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);
            int n = values.Length; if (n == 0) return;
            double max = Math.Max(1, values.Max());
            int labelH = labels.Any(s => s.Contains("\n")) ? 34 : 20, topPad = 18;
            float h = Height - labelH - topPad, slot = Width / (float)n, bw = Math.Min(42, slot * 0.62f);
            using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, topPad + h, Width, topPad + h);
            if (values.All(v => v == 0)) { TextRenderer.DrawText(g, "Nothing yet", Theme.UiFont, new Rectangle(0, 0, Width, Height - labelH), Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); }
            for (int i = 0; i < n; i++)
            {
                float bh = (float)(values[i] / max * (h - 4));
                float x = i * slot + (slot - bw) / 2;
                Color c = Gold ? Theme.Gold : Theme.Brand;
                if (Theme.Dark && !Gold) c = Theme.Mix(Theme.Brand, Color.White, 0.25);
                if (Highlight >= 0 && i != Highlight) c = Theme.Mix(c, Theme.Panel, 0.35);
                if (bh > 0) using (var p = Theme.Round(new RectangleF(x, topPad + h - bh, bw, bh + 6), Math.Min(8, bw / 2))) using (var b = new SolidBrush(c)) { g.SetClip(new RectangleF(0, 0, Width, topPad + h)); g.FillPath(b, p); g.ResetClip(); }
                if (values[i] > 0) TextRenderer.DrawText(g, values[i].ToString("0") + (i == Highlight ? Unit : ""), Theme.Small, new Rectangle((int)(i * slot) - 10, (int)(topPad + h - bh - 18), (int)slot + 20, 16), Theme.Dim, TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, labels[i], Theme.Small, new Rectangle((int)(i * slot) - 6, (int)(topPad + h + 3), (int)slot + 12, labelH), i == Highlight ? Theme.Text : Theme.Dim, TextFormatFlags.HorizontalCenter);
            }
        }
    }

    /// <summary>FDI tooth chart coloured by how often each tooth was X-rayed.</summary>
    public class ToothHeat : Control
    {
        readonly Dictionary<int, int> counts; readonly string caption;
        static readonly int[] Up = { 18, 17, 16, 15, 14, 13, 12, 11, 21, 22, 23, 24, 25, 26, 27, 28 }, Low = { 48, 47, 46, 45, 44, 43, 42, 41, 31, 32, 33, 34, 35, 36, 37, 38 };
        public ToothHeat(Dictionary<int, int> c, string cap)
        {
            counts = c; caption = cap;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        int N(int t) { int v; counts.TryGetValue(t, out v); return v; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);
            int max = Math.Max(1, counts.Count > 0 ? counts.Values.Max() : 1);
            float cw = (Width - 10) / 16f, ch = Math.Min(64, (Height - 50) / 2f);
            for (int row = 0; row < 2; row++)
            {
                var teeth = row == 0 ? Up : Low;
                for (int i = 0; i < 16; i++)
                {
                    int t = teeth[i], n = N(t);
                    var r = new RectangleF(i * cw + (i >= 8 ? 10 : 0), row * (ch + 8), cw - 4, ch);
                    Color fill = n == 0 ? Theme.Field : Theme.Mix(Theme.Mix(Theme.Gold, Theme.Panel, 0.75), Theme.Brand, Math.Min(1, n / (double)max));
                    using (var p = Theme.Round(r, 8)) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                    bool darkCell = n > max * 0.45;
                    TextRenderer.DrawText(g, t.ToString(), Theme.Bold, new Rectangle((int)r.X, (int)r.Y + 4, (int)r.Width, (int)(r.Height / 2)), darkCell ? Theme.Cream : Theme.Text, TextFormatFlags.HorizontalCenter);
                    if (n > 0) TextRenderer.DrawText(g, n.ToString(), Theme.Small, new Rectangle((int)r.X, (int)(r.Y + r.Height / 2), (int)r.Width, (int)(r.Height / 2) - 2), darkCell ? Theme.Gold : Theme.Dim, TextFormatFlags.HorizontalCenter);
                }
            }
            TextRenderer.DrawText(g, caption, Theme.Small, new Rectangle(0, (int)(2 * ch + 18), Width, 20), Theme.Dim, TextFormatFlags.Left);
        }
    }
}
