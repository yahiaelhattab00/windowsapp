using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Full-mouth chart for the open patient: drag an X-ray from the strip onto a tooth and the X-ray is named
    /// with that tooth (hold Ctrl to add the tooth to the ones it already has). Each tooth shows how many X-rays show it;
    /// click a tooth to see only its X-rays, double-click an X-ray to open it.</summary>
    public class ToothChartForm : Form
    {
        static readonly int[] UpperP = { 18, 17, 16, 15, 14, 13, 12, 11, 21, 22, 23, 24, 25, 26, 27, 28 };
        static readonly int[] LowerP = { 48, 47, 46, 45, 44, 43, 42, 41, 31, 32, 33, 34, 35, 36, 37, 38 };
        static readonly int[] UpperD = { 55, 54, 53, 52, 51, 61, 62, 63, 64, 65 };
        static readonly int[] LowerD = { 85, 84, 83, 82, 81, 71, 72, 73, 74, 75 };

        Patient patient;
        readonly Action<XImage, string> setTeeth;
        readonly Action<string> open;
        readonly ChartBox chart = new ChartBox();
        readonly FlowLayoutPanel strip = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
        readonly Label stripTitle = new Label { Dock = DockStyle.Top, Height = 30, Font = Theme.Bold, TextAlign = ContentAlignment.MiddleLeft };
        readonly Segmented kind = new Segmented("Adult teeth", "Baby teeth");
        readonly Label help = new Label { AutoSize = true, Font = Theme.Small };
        List<XImage> images = new List<XImage>();
        int filter;     // 0 = all X-rays, else the tooth clicked
        readonly Action onChanged;

        public ToothChartForm(Patient p, Action<XImage, string> setTeeth, Action<string> open)
        {
            patient = p; this.setTeeth = setTeeth; this.open = open;
            Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(1060, 640); MinimumSize = new Size(760, 520); Padding = new Padding(14);
            var top = new Panel { Dock = DockStyle.Top, Height = 44 };
            kind.Width = kind.NeededWidth(); kind.Location = new Point(0, 4);
            kind.Changed += () => { chart.Primary = kind.Index == 1; filter = 0; Fill(); };
            help.Text = "Drag an X-ray from the bottom onto a tooth to name it (hold Ctrl to add a tooth). Click a tooth to see its X-rays.";
            help.Location = new Point(kind.Width + 18, 14);
            top.Controls.Add(kind); top.Controls.Add(help);
            chart.Dock = DockStyle.Fill;
            chart.ToothDropped += (id, tooth, add) => Drop(id, tooth, add);
            chart.ToothClicked += t => { filter = filter == t ? 0 : t; chart.Chosen = filter; Fill(); };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 196, Padding = new Padding(0, 6, 0, 0) };
            bottom.Controls.Add(strip); bottom.Controls.Add(stripTitle);
            Controls.Add(chart); Controls.Add(bottom); Controls.Add(top);
            Theme.Apply(this);
            BackColor = top.BackColor = bottom.BackColor = strip.BackColor = Theme.Back;
            help.ForeColor = Theme.Dim; stripTitle.ForeColor = Theme.Text;
            KeyPreview = true; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            onChanged = () => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)Fill); } catch { } };
            Store.Changed += onChanged;
            FormClosed += (s, e) => Store.Changed -= onChanged;
            ShowFor(p);
        }

        public void ShowFor(Patient p)
        {
            if (patient != null && p != null && patient.Id != p.Id) filter = 0;
            patient = p;
            Text = "Full-mouth chart · " + (p != null ? p.Name : "");
            // a child's X-rays are mostly of baby teeth
            if (p != null && images.Count == 0)
            {
                int age = Age(p);
                if (age > 0 && age < 9) { kind.SetQuiet(1); chart.Primary = true; }
            }
            Fill();
        }

        static int Age(Patient p)
        {
            DateTime b;
            if (Store.TryDate(p.BirthDate, out b)) return (int)((DateTime.Now - b).TotalDays / 365.25);
            return p.AgeYears;
        }

        void Fill()
        {
            if (patient == null) return;
            try { images = Store.ImagesOf(patient.Id); } catch (Exception ex) { Log.Write("Chart: X-rays unreadable", ex); images = new List<XImage>(); }
            var counts = new Dictionary<int, int>();
            foreach (var x in images) foreach (var t in Teeth.Parse(x.Teeth)) { int c; counts.TryGetValue(t, out c); counts[t] = c + 1; }
            chart.Counts = counts; chart.Chosen = filter; chart.Invalidate();

            var show = filter == 0 ? images.OrderBy(x => string.IsNullOrWhiteSpace(x.Teeth) ? 0 : 1).ThenByDescending(x => x.Taken).ToList()
                                   : images.Where(x => Teeth.Parse(x.Teeth).Contains(filter)).OrderByDescending(x => x.Taken).ToList();
            int unnamed = images.Count(x => string.IsNullOrWhiteSpace(x.Teeth));
            stripTitle.Text = filter == 0
                ? images.Count + " X-rays" + (unnamed > 0 ? " · " + unnamed + " not named yet (shown first)" : " · all named")
                : "Tooth " + filter + ": " + show.Count + (show.Count == 1 ? " X-ray" : " X-rays") + "   (click the tooth again to see all)";
            strip.SuspendLayout();
            foreach (Control c in strip.Controls.Cast<Control>().ToList()) { strip.Controls.Remove(c); c.Dispose(); }
            foreach (var x in show)
            {
                var t = new ThumbCtl(x) { Size = new Size(118, 150), Margin = new Padding(0, 0, 10, 0), Draggable = true, ShowDate = true };
                var id = x.Id;
                t.DoubleClick += (s, e) => open(id);
                new ToolTip().SetToolTip(t, (string.IsNullOrWhiteSpace(x.Teeth) ? "Not named yet" : Teeth.Describe(x.Teeth)) + "\nDrag onto a tooth to name it. Double-click to open.");
                strip.Controls.Add(t);
            }
            if (show.Count == 0) strip.Controls.Add(new Label { AutoSize = true, ForeColor = Theme.Dim, Text = "No X-rays here yet.", Margin = new Padding(2, 10, 0, 0) });
            strip.ResumeLayout();
        }

        void Drop(string id, int tooth, bool add)
        {
            var x = images.FirstOrDefault(i => i.Id == id) ?? Store.GetImage(id);
            if (x == null) return;
            if (patient != null && x.PatientId != patient.Id) { MessageBox.Show(this, "That X-ray belongs to another patient.", "Chart"); return; }
            var list = add ? Teeth.Parse(x.Teeth) : new List<int>();
            if (!list.Contains(tooth)) list.Add(tooth);
            string teeth = string.Join(" ", list);
            if (teeth == (x.Teeth ?? "").Trim()) return;
            try { setTeeth(x, teeth); }
            catch (Exception ex) { Log.Write("Chart: naming failed", ex); MessageBox.Show(this, "Couldn't name the X-ray: " + ex.Message, "Chart"); }
        }

        /// <summary>The drawn chart. Patient's right on the left, as seen from the front.</summary>
        class ChartBox : Control
        {
            public bool Primary;
            public Dictionary<int, int> Counts = new Dictionary<int, int>();
            public int Chosen;
            public event Action<string, int, bool> ToothDropped;
            public event Action<int> ToothClicked;
            int hot, dropOn;
            readonly Dictionary<int, RectangleF> boxes = new Dictionary<int, RectangleF>();

            public ChartBox()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                AllowDrop = true; Cursor = Cursors.Hand;
            }

            int At(Point p) { foreach (var kv in boxes) if (kv.Value.Contains(p)) return kv.Key; return 0; }

            protected override void OnMouseMove(MouseEventArgs e) { int t = At(e.Location); if (t != hot) { hot = t; Invalidate(); } base.OnMouseMove(e); }
            protected override void OnMouseLeave(EventArgs e) { hot = 0; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseClick(MouseEventArgs e) { int t = At(e.Location); if (t != 0 && ToothClicked != null) ToothClicked(t); base.OnMouseClick(e); }

            protected override void OnDragOver(DragEventArgs e)
            {
                base.OnDragOver(e);
                if (ThumbCtl.DraggedId(e.Data) == "") { e.Effect = DragDropEffects.None; return; }
                int t = At(PointToClient(new Point(e.X, e.Y)));
                e.Effect = t != 0 ? DragDropEffects.Copy : DragDropEffects.None;
                if (t != dropOn) { dropOn = t; Invalidate(); }
            }
            protected override void OnDragLeave(EventArgs e) { dropOn = 0; Invalidate(); base.OnDragLeave(e); }
            protected override void OnDragDrop(DragEventArgs e)
            {
                base.OnDragDrop(e);
                int t = At(PointToClient(new Point(e.X, e.Y)));
                string id = ThumbCtl.DraggedId(e.Data);
                bool add = (e.KeyState & 8) != 0 || (ModifierKeys & Keys.Control) != 0;
                dropOn = 0; Invalidate();
                if (t != 0 && id != "" && ToothDropped != null) ToothDropped(id, t, add);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Back);
                boxes.Clear();
                var up = Primary ? UpperD : UpperP; var lo = Primary ? LowerD : LowerP;
                int n = up.Length;
                float pad = 20, w = Width - pad * 2, h = Height - 30;
                float tw = Math.Min(w / n - 6, 70), th = Math.Min(h / 2 - 40, tw * 1.7f);
                float x0 = pad + (w - n * (tw + 6) + 6) / 2;
                float yUp = 26, yLo = yUp + th + 46;
                TextRenderer.DrawText(g, "Patient's right", Theme.Small, new Rectangle((int)x0, (int)(yLo + th + 6), 200, 20), Theme.Dim, TextFormatFlags.Left);
                TextRenderer.DrawText(g, "Patient's left", Theme.Small, new Rectangle((int)(x0 + n * (tw + 6) - 206), (int)(yLo + th + 6), 200, 20), Theme.Dim, TextFormatFlags.Right);
                using (var mid = new Pen(Theme.Border, 1) { DashStyle = DashStyle.Dash })
                {
                    float mx = x0 + n / 2 * (tw + 6) - 3;
                    g.DrawLine(mid, mx, yUp - 4, mx, yLo + th + 4);
                    g.DrawLine(mid, x0, yUp + th + 23, x0 + n * (tw + 6) - 6, yUp + th + 23);
                }
                for (int i = 0; i < n; i++)
                {
                    float x = x0 + i * (tw + 6);
                    Tooth(g, up[i], new RectangleF(x, yUp, tw, th), true);
                    Tooth(g, lo[i], new RectangleF(x, yLo, tw, th), false);
                }
            }

            void Tooth(Graphics g, int t, RectangleF r, bool upper)
            {
                boxes[t] = r;
                int c; Counts.TryGetValue(t, out c);
                bool molar = t % 10 >= (Primary ? 4 : 6), front = t % 10 <= 3;
                Color fill = c == 0 ? Theme.Field : Theme.Mix(Theme.Field, Theme.Accent, Math.Min(0.85, 0.35 + 0.15 * c));
                if (t == dropOn) fill = Theme.Accent;
                // crown at the bite, root away from it
                float crownH = r.Height * 0.42f, rootW = r.Width * (molar ? 0.7f : 0.36f);
                var crown = upper ? new RectangleF(r.X, r.Bottom - crownH, r.Width, crownH) : new RectangleF(r.X, r.Y, r.Width, crownH);
                var root = upper ? new RectangleF(r.X + (r.Width - rootW) / 2, r.Y + 4, rootW, r.Height - crownH - 2) : new RectangleF(r.X + (r.Width - rootW) / 2, r.Y + crownH - 2, rootW, r.Height - crownH - 2);
                using (var b = new SolidBrush(Theme.Mix(fill, Theme.Back, 0.25))) using (var p = Theme.Round(root, front ? rootW / 2 : 6)) g.FillPath(b, p);
                using (var b = new SolidBrush(fill)) using (var p = Theme.Round(crown, front ? 8 : 10)) g.FillPath(b, p);
                var outline = t == Chosen ? Theme.Gold : t == hot ? Theme.Accent : Theme.Border;
                using (var pen = new Pen(outline, t == Chosen || t == dropOn ? 3f : 1.4f)) using (var p = Theme.Round(crown, front ? 8 : 10)) g.DrawPath(pen, p);
                var fore = t == dropOn || c > 0 ? Color.White : Theme.Text;
                TextRenderer.DrawText(g, t.ToString(), Theme.Bold, Rectangle.Round(crown), fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                var countR = upper ? new RectangleF(r.X, r.Bottom + 2, r.Width, 18) : new RectangleF(r.X, r.Y - 20, r.Width, 18);
                TextRenderer.DrawText(g, c == 0 ? "–" : c.ToString(), Theme.Small, Rectangle.Round(countR), c == 0 ? Theme.Dim : Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }
}
