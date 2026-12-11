using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Compare: up to six X-rays side by side (oldest on the left); zoom and pan move them all together.
    /// Drag X-rays in from the strip on the left (or from the viewer's thumbnails) to add them; ✕ takes one off.
    /// Wheel = zoom, drag = move, double-click = fit, ← → = another earlier X-ray (with two shown), Esc = close.</summary>
    public class CompareForm : Form
    {
        public const int Most = 6;

        internal class Pane : Control
        {
            public Bitmap Pic; public string Title = "", Sub = "";
            public XImage Img; public bool IsNow;
            public CompareForm Owner_;
            public Pane()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                BackColor = Color.Black; AllowDrop = true;
            }
            Rectangle CloseBox { get { return new Rectangle(Width - 34, 6, 28, 28); } }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(BackColor);
                if (Pic != null)
                {
                    float fit = Math.Min(Width / (float)Pic.Width, (Height - 40) / (float)Pic.Height);
                    float z = fit * Owner_.zoom;
                    float w = Pic.Width * z, h = Pic.Height * z;
                    float x = (Width - w) / 2 + Owner_.pan.X * Width, y = 40 + (Height - 40 - h) / 2 + Owner_.pan.Y * Height;
                    g.InterpolationMode = Owner_.zoom > 2 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(Pic, x, y, w, h);
                }
                using (var b = new SolidBrush(Color.FromArgb(200, Theme.VPanel))) g.FillRectangle(b, 0, 0, Width, 40);
                bool canClose = Owner_.panes.Count > 1;
                int room = Width - 28 - (canClose ? 36 : 0);
                TextRenderer.DrawText(g, Title, Theme.Bold, new Rectangle(14, 2, room, 20), IsNow ? Theme.Gold : Theme.VText, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, Sub, Theme.Small, new Rectangle(14, 20, room, 18), Theme.VDim, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                if (canClose) TextRenderer.DrawText(g, "✕", Theme.Bold, CloseBox, hoverClose ? Theme.Gold : Theme.VDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                if (dropHere) using (var p = new Pen(Theme.Gold, 3)) g.DrawRectangle(p, 1, 1, Width - 3, Height - 3);
            }
            bool hoverClose, dropHere;
            protected override void OnMouseWheel(MouseEventArgs e) { Owner_.ZoomAt(this, e.Location, e.Delta > 0 ? 1.2f : 1 / 1.2f); }
            Point down; PointF panAt; bool drag;
            protected override void OnMouseDown(MouseEventArgs e)
            {
                Focus();
                if (e.Button == MouseButtons.Left && Owner_.panes.Count > 1 && CloseBox.Contains(e.Location)) { Owner_.RemovePane(this); return; }
                drag = true; down = e.Location; panAt = Owner_.pan;
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                bool hc = CloseBox.Contains(e.Location); if (hc != hoverClose) { hoverClose = hc; Invalidate(); }
                if (drag) { Owner_.pan = new PointF(panAt.X + (e.X - down.X) / (float)Width, panAt.Y + (e.Y - down.Y) / (float)Height); Owner_.Redraw(); }
            }
            protected override void OnMouseLeave(EventArgs e) { if (hoverClose) { hoverClose = false; Invalidate(); } base.OnMouseLeave(e); }
            protected override void OnMouseUp(MouseEventArgs e) { drag = false; }
            protected override void OnDoubleClick(EventArgs e) { Owner_.zoom = 1; Owner_.pan = PointF.Empty; Owner_.Redraw(); }
            protected override void OnDragEnter(DragEventArgs e) { e.Effect = Owner_.CanTake(e.Data) ? DragDropEffects.Copy : DragDropEffects.None; if (e.Effect != DragDropEffects.None) { dropHere = true; Invalidate(); } }
            protected override void OnDragLeave(EventArgs e) { dropHere = false; Invalidate(); }
            protected override void OnDragDrop(DragEventArgs e) { dropHere = false; Invalidate(); Owner_.Take(e.Data, this); }
        }

        internal readonly List<Pane> panes = new List<Pane>();
        internal float zoom = 1; internal PointF pan;
        readonly TableLayoutPanel grid;
        readonly FlowLayoutPanel strip;
        readonly Label bar;
        readonly List<XImage> others;
        int at;
        readonly XImage now;

        /// <summary>Opens with the X-ray in the viewer and, unless others are given, the best earlier one beside it.</summary>
        public CompareForm(XImage current, GrayImage currentGray, IEnumerable<string> withIds = null)
        {
            now = current;
            Text = "Compare X-rays"; BackColor = Theme.VBack; KeyPreview = true; WindowState = FormWindowState.Maximized; Icon = MainForm.AppIcon;

            grid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.VBack, Padding = new Padding(6), AllowDrop = true };
            grid.DragEnter += (s, e) => e.Effect = CanTake(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
            grid.DragDrop += (s, e) => Take(e.Data, null);

            // this patient's other X-rays: drag one onto the pictures to add it (double-click works too)
            var side = new Panel { Dock = DockStyle.Left, Width = 132, BackColor = Theme.VPanel };
            var sideTitle = new Label { Dock = DockStyle.Top, Height = 44, Text = "DRAG IN TO\nCOMPARE", ForeColor = Theme.VDim, Font = Theme.Caps, TextAlign = ContentAlignment.MiddleCenter };
            strip = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.VPanel, Padding = new Padding(10, 4, 0, 10) };
            side.Controls.Add(strip); side.Controls.Add(sideTitle);

            bar = new Label { Dock = DockStyle.Bottom, Height = 30, ForeColor = Theme.VDim, BackColor = Theme.VBack, TextAlign = ContentAlignment.MiddleCenter, Font = Theme.Small };
            Controls.Add(grid); Controls.Add(side); Controls.Add(bar);

            var all = string.IsNullOrEmpty(current.PatientId) ? new List<XImage>() : Store.ImagesOf(current.PatientId).Where(x => x.Id != current.Id).ToList();
            // earlier X-rays of this patient: same teeth first, then by date
            var mine = new HashSet<int>(ElhattabXRay.Teeth.Parse(current.Teeth));
            others = all.OrderByDescending(x => ElhattabXRay.Teeth.Parse(x.Teeth).Any(mine.Contains) ? 1 : 0)
                        .ThenByDescending(x => string.CompareOrdinal(x.Taken ?? "", current.Taken ?? "") < 0 ? 1 : 0)
                        .ThenByDescending(x => x.Taken).ToList();
            if (all.Count == 0) side.Visible = false;
            foreach (var x in all.OrderByDescending(q => q.Taken))
            {
                var t = new ThumbCtl(x) { Size = new Size(104, 128), Margin = new Padding(0, 0, 0, 10), Dark = true, ShowDate = true, Draggable = true };
                t.DoubleClick += (s, e) => Add(((ThumbCtl)s).Img, null);
                strip.Controls.Add(t);
            }

            AddPane(current, currentGray, true);
            var ids = withIds == null ? new List<string>() : withIds.Where(i => !string.IsNullOrEmpty(i) && i != current.Id).Distinct().ToList();
            if (ids.Count == 0) ShowBefore(0);
            else foreach (var id in ids) Add(Store.GetImage(id), null);

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
                else if (e.KeyCode == Keys.Right) ShowBefore(at + 1);
                else if (e.KeyCode == Keys.Left) ShowBefore(at - 1);
                else if (e.KeyCode == Keys.Oemplus || e.KeyCode == Keys.Add) ZoomAt(panes[0], new Point(panes[0].Width / 2, panes[0].Height / 2), 1.2f);
                else if (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract) ZoomAt(panes[0], new Point(panes[0].Width / 2, panes[0].Height / 2), 1 / 1.2f);
            };
        }

        // ---------------------------------------------------------- the panes
        void AddPane(XImage x, GrayImage g, bool isNow)
        {
            var p = new Pane { Owner_ = this, Img = x, IsNow = isNow, Dock = DockStyle.Fill, Margin = new Padding(4) };
            if (!Fill(p, x, g)) { p.Dispose(); return; }
            panes.Add(p);
            Arrange();
        }

        bool Fill(Pane p, XImage x, GrayImage g)
        {
            try
            {
                if (g == null) g = ImageLoader.Load(x.FullPath);
                var bmp = Bmp(x, g);
                var old = p.Pic; p.Pic = bmp; if (old != null) old.Dispose();
                p.Img = x;
                p.Title = (p.IsNow ? "NOW · " : "") + When(x);
                p.Sub = Teeth(x) + (p.IsNow ? "" : Ago(x));
                p.Invalidate();
                return true;
            }
            catch (Exception ex) { Log.Write("Compare could not open " + x.Id, ex); bar.Text = "Couldn't open that X-ray."; return false; }
        }

        /// <summary>Adds an X-ray beside the others. Dropped on a pane when all six are full, it takes that pane's place.</summary>
        void Add(XImage x, Pane onto)
        {
            if (x == null) return;
            var have = panes.FirstOrDefault(p => p.Img != null && p.Img.Id == x.Id);
            if (have != null) { bar.Text = "That X-ray is already here."; Flash(have); return; }
            if (panes.Count >= Most)
            {
                if (onto == null || onto.IsNow) { bar.Text = Most + " X-rays at most: drop it on one of the others to swap it, or take one off with ✕."; return; }
                if (Fill(onto, x, null)) Arrange();
                return;
            }
            AddPane(x, null, false);
        }

        internal void RemovePane(Pane p)
        {
            if (panes.Count <= 1) return;
            panes.Remove(p);
            grid.Controls.Remove(p);
            if (p.Pic != null) p.Pic.Dispose();
            p.Dispose();
            Arrange();
        }

        /// <summary>Oldest on the left, newest on the right; one row up to three, two rows after that.</summary>
        void Arrange()
        {
            var order = panes.OrderBy(p => p.Img != null ? p.Img.Taken ?? "" : "", StringComparer.Ordinal).ThenBy(p => p.IsNow ? 1 : 0).ToList();
            panes.Clear(); panes.AddRange(order);
            int n = Math.Max(1, panes.Count), cols = n <= 3 ? n : (n + 1) / 2, rows = n <= 3 ? 1 : 2;
            grid.SuspendLayout();
            grid.Controls.Clear();
            grid.ColumnStyles.Clear(); grid.RowStyles.Clear();
            grid.ColumnCount = cols; grid.RowCount = rows;
            for (int c = 0; c < cols; c++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cols));
            for (int r = 0; r < rows; r++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));
            for (int i = 0; i < panes.Count; i++) grid.Controls.Add(panes[i], i % cols, i / cols);
            grid.ResumeLayout();
            bar.Text = panes.Count + (panes.Count == 1 ? " X-ray" : " X-rays") + " · drag more in from the left (up to " + Most + ") · ✕ takes one off · wheel: zoom all · drag: move all · double-click: fit"
                + (panes.Count == 2 && others.Count > 1 ? " · ← →: another earlier X-ray" : "") + " · Esc: close";
            Redraw();
        }

        void ShowBefore(int i)
        {
            if (others.Count == 0) { bar.Text = "No other X-ray of this patient yet."; return; }
            if (panes.Count > 2) return;   // ← → swap the one earlier X-ray when two are shown
            at = (i % others.Count + others.Count) % others.Count;
            var x = others[at];
            if (panes.Any(p => p.Img != null && p.Img.Id == x.Id)) return;
            var before = panes.FirstOrDefault(p => !p.IsNow);
            if (before == null) { AddPane(x, null, false); return; }
            if (Fill(before, x, null)) { before.Title = When(x) + "   (" + (at + 1) + " of " + others.Count + ")"; Arrange(); }
        }

        async void Flash(Pane p)
        {
            for (int k = 0; k < 2; k++) { p.BackColor = Theme.Gold; p.Invalidate(); await System.Threading.Tasks.Task.Delay(120); p.BackColor = Color.Black; p.Invalidate(); await System.Threading.Tasks.Task.Delay(120); }
        }

        // ---------------------------------------------------------- dragging X-rays in
        internal bool CanTake(IDataObject d) { return ThumbCtl.DraggedId(d) != ""; }
        internal void Take(IDataObject d, Pane onto) { var id = ThumbCtl.DraggedId(d); if (id != "") Add(Store.GetImage(id), onto); }

        /// <summary>From the viewer: add another X-ray to this compare window.</summary>
        public void AddById(string id) { Add(Store.GetImage(id), null); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Maximized; Activate(); }

        static Bitmap Bmp(XImage x, GrayImage g) { return ImageOps.ToBitmap(ImageOps.Render(g, x), x.Filter); }
        static string When(XImage x) { DateTime d; return DateTime.TryParse(x.Taken, out d) ? d.ToString("d MMM yyyy · " + Settings.TimeFormat) : (x.Taken ?? ""); }
        static string Teeth(XImage x) { return string.IsNullOrEmpty(x.Teeth) ? "Teeth not labelled" : "Teeth " + x.Teeth; }
        string Ago(XImage x)
        {
            DateTime a, b; if (!DateTime.TryParse(x.Taken, out a) || !DateTime.TryParse(now.Taken, out b)) return "";
            var d = (b - a).TotalDays;
            if (Math.Abs(d) < 1) return "";
            string when = Math.Abs(d) < 60 ? Math.Round(Math.Abs(d)) + " days" : Math.Round(Math.Abs(d) / 30.4) + " months";
            return "  ·  " + when + (d > 0 ? " before" : " after");
        }

        internal void ZoomAt(Pane p, Point at_, float k)
        {
            float nz = Math.Max(0.5f, Math.Min(12f, zoom * k)); k = nz / zoom;
            float cx = at_.X / (float)p.Width - 0.5f, cy = at_.Y / (float)p.Height - 0.5f;
            pan = new PointF(cx - (cx - pan.X) * k, cy - (cy - pan.Y) * k);
            zoom = nz; Redraw();
        }
        internal void Redraw() { foreach (var p in panes) p.Invalidate(); }

        protected override void OnFormClosed(FormClosedEventArgs e) { foreach (var p in panes) if (p.Pic != null) p.Pic.Dispose(); base.OnFormClosed(e); }
    }
}
