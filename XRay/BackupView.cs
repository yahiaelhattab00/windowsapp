using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>One patient's X-rays straight from a backup (iCloud, USB…), to look only: nothing in the backup or in this PC's own
    /// library is changed. A file that iCloud keeps online is fetched when its X-ray is chosen.
    /// Wheel = zoom, drag = move, double-click = fit, ↑ ↓ = another X-ray, Esc = close.</summary>
    public class BackupView : Form
    {
        class Canvas : Control
        {
            public Canvas() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        }

        readonly ListBox list = new ListBox { Dock = DockStyle.Left, Width = Theme.Z(230), IntegralHeight = false, BorderStyle = BorderStyle.None };
        readonly Canvas view = new Canvas { Dock = DockStyle.Fill, BackColor = Color.Black };
        readonly Label note = new Label { Dock = DockStyle.Bottom, Height = Theme.Z(44), Padding = new Padding(10, 6, 10, 0) };
        readonly List<UsbBackup.SnapImage> images; readonly string root;
        Bitmap pic; string say = ""; int turn; float zoom = 1; PointF pan; Point from; PointF panFrom;

        public int Count { get { return images.Count; } }

        public BackupView(UsbBackup.Snapshot snap, string root, Patient p)
        {
            this.root = root;
            images = snap.Images.Where(i => i.X != null && i.X.PatientId == p.Id && !i.X.Hidden).OrderByDescending(i => i.X.Taken, StringComparer.Ordinal).ToList();
            Text = p.Name + " (read only)"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(1000, 700); MinimumSize = new Size(640, 440);
            foreach (var i in images) list.Items.Add((i.X.TakenAt == DateTime.MinValue ? "No date" : i.X.TakenAt.ToString("d MMM yyyy, HH:mm")) + (string.IsNullOrEmpty(i.X.Teeth) ? "" : "  ·  " + i.X.Teeth));
            Controls.Add(view); Controls.Add(note); Controls.Add(list);
            Theme.Apply(this);
            view.BackColor = Color.Black; list.BackColor = Theme.Field; list.ForeColor = Theme.Text; note.ForeColor = Theme.Dim;
            list.SelectedIndexChanged += (s, e) => Open(list.SelectedIndex);
            view.Paint += (s, e) => Draw(e.Graphics);
            view.MouseDown += (s, e) => { from = e.Location; panFrom = pan; };
            view.MouseMove += (s, e) => { if (e.Button == MouseButtons.Left && pic != null) { pan = new PointF(panFrom.X + e.X - from.X, panFrom.Y + e.Y - from.Y); view.Invalidate(); } };
            view.DoubleClick += (s, e) => { zoom = 1; pan = PointF.Empty; view.Invalidate(); };
            MouseWheel += (s, e) => Wheel(e);
            view.MouseWheel += (s, e) => Wheel(e);
            view.MouseEnter += (s, e) => view.Focus();
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
                else if (!list.Focused && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up) && list.Items.Count > 0) { list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1))); e.Handled = true; }
            };
            Shown += (s, e) => { if (images.Count > 0) list.SelectedIndex = 0; else { say = "No X-rays of this patient in the backup"; view.Invalidate(); } };
        }

        protected override void Dispose(bool disposing) { if (disposing) { turn++; if (pic != null) { pic.Dispose(); pic = null; } } base.Dispose(disposing); }

        void Wheel(MouseEventArgs e)
        {
            if (pic == null) return;
            float was = zoom; zoom = Math.Max(1, Math.Min(12, zoom * (e.Delta > 0 ? 1.2f : 1 / 1.2f)));
            pan = zoom == 1 ? PointF.Empty : new PointF(pan.X * zoom / was, pan.Y * zoom / was);
            view.Invalidate();
        }

        void Open(int i)
        {
            if (i < 0) return;
            int mine = ++turn; var it = images[i];
            if (pic != null) { pic.Dispose(); pic = null; }
            zoom = 1; pan = PointF.Empty; say = "Opening… an X-ray kept online is fetched from iCloud first";
            note.Text = string.IsNullOrWhiteSpace(it.X.Note) ? "" : it.X.Note;
            view.Invalidate();
            Task.Run(() =>
            {
                Bitmap b = null; string err = null;
                if (mine != turn) return;                  // another X-ray was chosen meanwhile
                try { b = Picture(it, root); } catch (Exception ex) { err = ex.Message; Log.Write("X-ray from the backup: " + it.File, ex); }
                Action show = () =>
                {
                    if (mine != turn || IsDisposed) { if (b != null) b.Dispose(); return; }
                    pic = b; say = b == null ? "This X-ray can't be opened: " + (err ?? "the file is missing") : ""; view.Invalidate();
                };
                try { BeginInvoke(show); } catch { if (b != null) b.Dispose(); }      // the window was closed
            });
        }

        /// <summary>The X-ray as it looked in the app at the time of the backup. Reads the backup's file and writes nothing there.</summary>
        internal static Bitmap Picture(UsbBackup.SnapImage it, string root)
        {
            var x = it.X.Copy();
            x.File = Path.GetFullPath(Path.Combine(root, it.File ?? ""));
            x.Id = "backup:" + x.Id;                      // never mistaken for this PC's own X-ray with the same number
            var src = ImageLoader.Load(x.File);
            if (src == null) return null;
            bool was = ImageOps.Background; ImageOps.Background = true;
            try { return ImageOps.ToRgb(ImageOps.Render(src, x), x.Filter); }
            finally { ImageOps.Background = was; }
        }

        void Draw(Graphics g)
        {
            g.Clear(Color.Black);
            if (pic == null) { TextRenderer.DrawText(g, say, Theme.UiFont, view.ClientRectangle, Color.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak); return; }
            float z = Math.Min(view.Width / (float)pic.Width, view.Height / (float)pic.Height) * zoom, w = pic.Width * z, h = pic.Height * z;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(pic, (view.Width - w) / 2 + pan.X, (view.Height - h) / 2 + pan.Y, w, h);
        }
    }
}
