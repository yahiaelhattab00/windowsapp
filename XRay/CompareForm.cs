using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Before / after: two X-rays of the same patient side by side; zoom and pan move both together.
    /// Wheel = zoom, drag = move, double-click = fit, ← → = pick another "before", Esc = close.</summary>
    public class CompareForm : Form
    {
        internal class Pane : Control
        {
            public Bitmap Pic; public string Title = "", Sub = "";
            public CompareForm Owner_;
            public Pane() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); BackColor = Color.Black; }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(Color.Black);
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
                TextRenderer.DrawText(g, Title, Theme.Bold, new Rectangle(14, 2, Width - 28, 20), Theme.VText, TextFormatFlags.Left);
                TextRenderer.DrawText(g, Sub, Theme.Small, new Rectangle(14, 20, Width - 28, 18), Theme.VDim, TextFormatFlags.Left);
            }
            protected override void OnMouseWheel(MouseEventArgs e) { Owner_.ZoomAt(this, e.Location, e.Delta > 0 ? 1.2f : 1 / 1.2f); }
            Point down; PointF panAt; bool drag;
            protected override void OnMouseDown(MouseEventArgs e) { Focus(); drag = true; down = e.Location; panAt = Owner_.pan; }
            protected override void OnMouseMove(MouseEventArgs e) { if (drag) { Owner_.pan = new PointF(panAt.X + (e.X - down.X) / (float)Width, panAt.Y + (e.Y - down.Y) / (float)Height); Owner_.Redraw(); } }
            protected override void OnMouseUp(MouseEventArgs e) { drag = false; }
            protected override void OnDoubleClick(EventArgs e) { Owner_.zoom = 1; Owner_.pan = PointF.Empty; Owner_.Redraw(); }
        }

        readonly Pane left = new Pane(), right = new Pane();
        internal float zoom = 1; internal PointF pan;
        readonly List<XImage> others;
        int at;
        readonly XImage now;

        public CompareForm(XImage current, GrayImage currentGray)
        {
            now = current;
            Text = "Before / after"; BackColor = Theme.VBack; KeyPreview = true; WindowState = FormWindowState.Maximized; Icon = MainForm.AppIcon;
            left.Owner_ = this; right.Owner_ = this;
            var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.VBack, Padding = new Padding(6) };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            left.Dock = DockStyle.Fill; right.Dock = DockStyle.Fill; left.Margin = right.Margin = new Padding(4);
            split.Controls.Add(left, 0, 0); split.Controls.Add(right, 1, 0);
            var bar = new Label { Dock = DockStyle.Bottom, Height = 30, ForeColor = Theme.VDim, BackColor = Theme.VBack, TextAlign = ContentAlignment.MiddleCenter, Font = Theme.Small,
                Text = "Wheel: zoom both · drag: move both · double-click: fit · ← →: another earlier X-ray · Esc: close" };
            Controls.Add(split); Controls.Add(bar);

            right.Pic = Bmp(current, currentGray); right.Title = "NOW · " + When(current); right.Sub = Teeth(current);
            // earlier X-rays of this patient: same teeth first, then by date
            var all = Store.ImagesOf(current.PatientId).Where(x => x.Id != current.Id).ToList();
            var mine = new HashSet<int>(ElhattabXRay.Teeth.Parse(current.Teeth));
            others = all.OrderByDescending(x => ElhattabXRay.Teeth.Parse(x.Teeth).Any(mine.Contains) ? 1 : 0)
                        .ThenByDescending(x => string.CompareOrdinal(x.Taken ?? "", current.Taken ?? "") < 0 ? 1 : 0)
                        .ThenByDescending(x => x.Taken).ToList();
            ShowBefore(0);
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
                else if (e.KeyCode == Keys.Right) ShowBefore(at + 1);
                else if (e.KeyCode == Keys.Left) ShowBefore(at - 1);
                else if (e.KeyCode == Keys.Oemplus || e.KeyCode == Keys.Add) ZoomAt(right, new Point(right.Width / 2, right.Height / 2), 1.2f);
                else if (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract) ZoomAt(right, new Point(right.Width / 2, right.Height / 2), 1 / 1.2f);
            };
        }

        void ShowBefore(int i)
        {
            if (others.Count == 0) { left.Title = "No other X-ray of this patient yet"; left.Sub = ""; left.Invalidate(); return; }
            at = (i % others.Count + others.Count) % others.Count;
            var x = others[at];
            try
            {
                var g = ImageLoader.Load(x.FullPath);
                var old = left.Pic; left.Pic = Bmp(x, g); if (old != null) old.Dispose();
                left.Title = "BEFORE · " + When(x) + "   (" + (at + 1) + " of " + others.Count + ")"; left.Sub = Teeth(x) + Ago(x);
            }
            catch (Exception ex) { Log.Write("Compare could not open " + x.Id, ex); left.Title = "Couldn't open that X-ray"; }
            left.Invalidate();
        }

        static Bitmap Bmp(XImage x, GrayImage g) { return ImageOps.ToBitmap(ImageOps.Render(g, x), x.Filter); }
        static string When(XImage x) { DateTime d; return DateTime.TryParse(x.Taken, out d) ? d.ToString("d MMM yyyy · " + Settings.TimeFormat) : (x.Taken ?? ""); }
        static string Teeth(XImage x) { return string.IsNullOrEmpty(x.Teeth) ? "Teeth not labelled" : "Teeth " + x.Teeth; }
        string Ago(XImage x)
        {
            DateTime a, b; if (!DateTime.TryParse(x.Taken, out a) || !DateTime.TryParse(now.Taken, out b)) return "";
            var d = (b - a).TotalDays; if (d < 1) return "";
            return d < 60 ? "  ·  " + Math.Round(d) + " days before" : "  ·  " + Math.Round(d / 30.4) + " months before";
        }

        internal void ZoomAt(Pane p, Point at_, float k)
        {
            float nz = Math.Max(0.5f, Math.Min(12f, zoom * k)); k = nz / zoom;
            float cx = at_.X / (float)p.Width - 0.5f, cy = at_.Y / (float)p.Height - 0.5f;
            pan = new PointF(cx - (cx - pan.X) * k, cy - (cy - pan.Y) * k);
            zoom = nz; Redraw();
        }
        internal void Redraw() { left.Invalidate(); right.Invalidate(); }

        protected override void OnFormClosed(FormClosedEventArgs e) { if (left.Pic != null) left.Pic.Dispose(); if (right.Pic != null) right.Pic.Dispose(); base.OnFormClosed(e); }
    }
}
