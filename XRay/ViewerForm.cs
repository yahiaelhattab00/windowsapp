using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Zoom / pan / measure surface for one X-ray.</summary>
    public class ImageCanvas : Control
    {
        public enum Tool { Pan, Measure, Calibrate }
        Bitmap bmp;
        float zoom = 1; PointF origin;            // origin = where the image's top-left is on screen
        bool fitMode = true;
        Point dragFrom; PointF originFrom; bool dragging;
        public Tool Mode = Tool.Pan;
        public double MmPerPixel;
        readonly List<PointF[]> lines = new List<PointF[]>();
        PointF[] drawing;
        public event Action<double> CalibrationLine;     // length in pixels
        public event Action ZoomChanged;
        public float Zoom { get { return zoom; } }

        public ImageCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
        }

        public void SetImage(Bitmap b, bool keepView)
        {
            var old = bmp;
            bool sizeChanged = old == null || b == null || old.Width != b.Width || old.Height != b.Height;
            bmp = b;
            if (old != null && old != b) old.Dispose();
            if (!keepView || sizeChanged) { lines.Clear(); Fit(); }
            Invalidate();
        }

        public void ClearLines() { lines.Clear(); Invalidate(); }

        public void Fit()
        {
            fitMode = true;
            if (bmp == null || Width < 10 || Height < 10) return;
            zoom = Math.Min((Width - 20f) / bmp.Width, (Height - 20f) / bmp.Height);
            origin = new PointF((Width - bmp.Width * zoom) / 2, (Height - bmp.Height * zoom) / 2);
            Invalidate(); var z = ZoomChanged; if (z != null) z();
        }

        public void ZoomAt(float factor, PointF at)
        {
            if (bmp == null) return;
            fitMode = false;
            float nz = Math.Max(0.05f, Math.Min(16f, zoom * factor));
            origin = new PointF(at.X - (at.X - origin.X) * nz / zoom, at.Y - (at.Y - origin.Y) * nz / zoom);
            zoom = nz;
            Invalidate(); var z = ZoomChanged; if (z != null) z();
        }

        public void Actual() { ZoomAt(1f / zoom, new PointF(Width / 2f, Height / 2f)); }

        protected override void OnResize(EventArgs e) { base.OnResize(e); if (fitMode) Fit(); }

        PointF ToImage(Point p) { return new PointF((p.X - origin.X) / zoom, (p.Y - origin.Y) / zoom); }
        PointF ToScreen(PointF p) { return new PointF(origin.X + p.X * zoom, origin.Y + p.Y * zoom); }

        protected override void OnMouseWheel(MouseEventArgs e) { ZoomAt(e.Delta > 0 ? 1.2f : 1 / 1.2f, e.Location); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Left && Mode != Tool.Pan && bmp != null) { var p = ToImage(e.Location); drawing = new[] { p, p }; return; }
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle) { dragging = true; dragFrom = e.Location; originFrom = origin; Cursor = Cursors.SizeAll; }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (drawing != null) { drawing[1] = ToImage(e.Location); Invalidate(); return; }
            if (dragging) { fitMode = false; origin = new PointF(originFrom.X + e.X - dragFrom.X, originFrom.Y + e.Y - dragFrom.Y); Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (drawing != null)
            {
                var l = drawing; drawing = null;
                double px = Len(l);
                if (px >= 3)
                {
                    if (Mode == Tool.Calibrate) { var c = CalibrationLine; if (c != null) c(px); }
                    else lines.Add(l);
                }
                Invalidate(); return;
            }
            dragging = false; Cursor = Mode == Tool.Pan ? Cursors.Default : Cursors.Cross;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e) { if (Mode == Tool.Pan) Fit(); }

        static double Len(PointF[] l) { double dx = l[1].X - l[0].X, dy = l[1].Y - l[0].Y; return Math.Sqrt(dx * dx + dy * dy); }

        string LenText(PointF[] l)
        {
            double px = Len(l);
            return MmPerPixel > 0 ? (px * MmPerPixel).ToString("0.0") + " mm" : ((int)px) + " px (calibrate for mm)";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (bmp == null) return;
            g.InterpolationMode = zoom < 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(bmp, new RectangleF(origin.X, origin.Y, bmp.Width * zoom, bmp.Height * zoom));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Color.Gold, 2f))
            using (var font = new Font("Segoe UI Semibold", 11f))
            {
                foreach (var l in lines.Concat(drawing != null ? new[] { drawing } : new PointF[0][]))
                {
                    var a = ToScreen(l[0]); var b = ToScreen(l[1]);
                    pen.Color = Mode == Tool.Calibrate && l == drawing ? Color.DeepSkyBlue : Color.Gold;
                    g.DrawLine(pen, a, b);
                    g.FillEllipse(Brushes.Gold, a.X - 3, a.Y - 3, 6, 6); g.FillEllipse(Brushes.Gold, b.X - 3, b.Y - 3, 6, 6);
                    string t = LenText(l);
                    var m = new PointF((a.X + b.X) / 2 + 8, (a.Y + b.Y) / 2 - 10);
                    var sz = g.MeasureString(t, font);
                    using (var bg = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(bg, m.X - 2, m.Y - 1, sz.Width + 4, sz.Height + 2);
                    g.DrawString(t, font, Brushes.Gold, m);
                }
            }
        }

        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
    }

    /// <summary>Big X-ray viewer with adjustments, measuring and export. Changes are saved with the X-ray (display only; the file is never altered).</summary>
    public class ViewerForm : Form
    {
        readonly Settings S;
        List<XImage> list; int index;
        XImage img; GrayImage src;
        readonly ImageCanvas canvas = new ImageCanvas { Dock = DockStyle.Fill };
        readonly ToolStrip bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 4, 6, 4), ImageScalingSize = new Size(20, 20) };
        readonly Label info = new Label { Dock = DockStyle.Bottom, Height = 30, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0) };
        readonly TrackBar tbBright = Slider(-100, 100), tbContrast = Slider(-100, 100), tbGamma = Slider(20, 300);
        ToolStripButton bMeasure, bCalibrate, bInvert, bSharpen;
        readonly Timer renderTimer = new Timer { Interval = 60 }, saveTimer = new Timer { Interval = 800 };
        bool loading;
        FormWindowState prevState; bool full;

        static TrackBar Slider(int min, int max) { return new TrackBar { Minimum = min, Maximum = max, TickStyle = TickStyle.None, Width = 110, AutoSize = false, Height = 28 }; }

        public ViewerForm(Settings s)
        {
            S = s;
            Text = "X-ray"; Font = Theme.UiFont; BackColor = Color.Black; KeyPreview = true; AutoScaleMode = AutoScaleMode.Dpi;
            Icon = MainForm.AppIcon; StartPosition = FormStartPosition.Manual; WindowState = FormWindowState.Maximized; Size = new Size(1200, 800);
            bar.BackColor = Theme.Panel; bar.ForeColor = Theme.Text; bar.RenderMode = ToolStripRenderMode.System;
            info.BackColor = Theme.Panel; info.ForeColor = Theme.Dim;

            Add("◀", "Previous X-ray (Left arrow)", (a, b) => Step(-1));
            Add("▶", "Next X-ray (Right arrow)", (a, b) => Step(1));
            Sep();
            Add("Fit", "Fit to window (0)", (a, b) => canvas.Fit());
            Add("1:1", "Actual size", (a, b) => canvas.Actual());
            Sep();
            Add("⟲", "Turn left", (a, b) => Turn(-90));
            Add("⟳", "Turn right (R)", (a, b) => Turn(90));
            Add("⇋", "Mirror", (a, b) => { img.FlipH = !img.FlipH; Changed(true); });
            Sep();
            bInvert = Add("Invert", "Black / white swap (I)", (a, b) => { img.Invert = !img.Invert; Changed(true); });
            bSharpen = Add("Sharpen", "Sharpen: off, 1, 2, 3 (S)", (a, b) => { img.Sharpen = (img.Sharpen + 1) % 4; Changed(true); });
            Host("Bright", tbBright); Host("Contrast", tbContrast); Host("Gamma", tbGamma);
            Add("Reset", "Undo all adjustments", (a, b) => { img.Brightness = 0; img.Contrast = 0; img.Gamma = 100; img.Invert = false; img.Sharpen = 0; LoadSliders(); Changed(true); });
            Sep();
            bMeasure = Add("Measure", "Draw lines to measure (M). Esc to stop", (a, b) => SetTool(canvas.Mode == ImageCanvas.Tool.Measure ? ImageCanvas.Tool.Pan : ImageCanvas.Tool.Measure));
            bCalibrate = Add("Calibrate", "Draw over something of known length, then type its length", (a, b) => SetTool(canvas.Mode == ImageCanvas.Tool.Calibrate ? ImageCanvas.Tool.Pan : ImageCanvas.Tool.Calibrate));
            Add("Clear lines", "Remove measuring lines", (a, b) => canvas.ClearLines());
            Sep();
            Add("Tooth", "Label which teeth this X-ray shows (T)", (a, b) => LabelTooth());
            Add("Note", "Write a note on this X-ray", (a, b) => EditNote());
            var more = new ToolStripDropDownButton("More") { ForeColor = Theme.Text };
            more.DropDownItems.Add("Use this turn for all X-rays of this arch", null, (a, b) => UseForArch());
            more.DropDownItems.Add("Copy picture (Ctrl+C)", null, (a, b) => CopyPic());
            more.DropDownItems.Add("Save picture as…  (Ctrl+S)", null, (a, b) => SaveAs());
            more.DropDownItems.Add("Print…  (Ctrl+P)", null, (a, b) => PrintIt());
            more.DropDownItems.Add("Show original file in folder", null, (a, b) => { try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + img.FullPath + "\""); } catch { } });
            bar.Items.Add(more);
            Add("Full screen", "F11", (a, b) => ToggleFull()).Alignment = ToolStripItemAlignment.Right;

            Controls.Add(canvas); Controls.Add(info); Controls.Add(bar);

            foreach (var tb in new[] { tbBright, tbContrast, tbGamma })
                tb.ValueChanged += (a, b) => { if (loading || img == null) return; img.Brightness = tbBright.Value; img.Contrast = tbContrast.Value; img.Gamma = tbGamma.Value; Changed(false); };
            tbGamma.MouseDoubleClick += (a, b) => tbGamma.Value = 100;
            tbBright.MouseDoubleClick += (a, b) => tbBright.Value = 0;
            tbContrast.MouseDoubleClick += (a, b) => tbContrast.Value = 0;
            renderTimer.Tick += (a, b) => { renderTimer.Stop(); Render(true); };
            saveTimer.Tick += (a, b) => { saveTimer.Stop(); if (img != null) Store.Update(img); };
            canvas.CalibrationLine += Calibrated;
            canvas.ZoomChanged += UpdateInfo;
            canvas.MmPerPixel = S.MmPerPixel;
            FormClosing += (a, b) => { if (saveTimer.Enabled) { saveTimer.Stop(); if (img != null) Store.Update(img); } };
        }

        ToolStripButton Add(string text, string tip, EventHandler click)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, ForeColor = Theme.Text, Margin = new Padding(2, 1, 2, 1) };
            b.Click += click; bar.Items.Add(b); return b;
        }
        void Sep() { bar.Items.Add(new ToolStripSeparator()); }
        void Host(string label, TrackBar tb)
        {
            bar.Items.Add(new ToolStripLabel(label) { ForeColor = Theme.Dim });
            tb.BackColor = Theme.Panel;
            bar.Items.Add(new ToolStripControlHost(tb) { AutoSize = false, Width = 110, ToolTipText = "Double-click to reset" });
        }

        public string ShownId { get { return img == null ? null : img.Id; } }

        public void Show(List<XImage> images, int at)
        {
            list = images; index = Math.Max(0, Math.Min(at, images.Count - 1));
            LoadImage();
        }

        /// <summary>Called when the list changes (new X-ray, label…): keeps showing the same image if it's still there.</summary>
        public void Refresh(List<XImage> images)
        {
            string id = ShownId;
            list = images;
            int i = id == null ? -1 : list.FindIndex(x => x.Id == id);
            if (i >= 0) { index = i; img = list[i]; UpdateInfo(); }
        }

        void Step(int d)
        {
            if (list == null || list.Count == 0) return;
            int n = index + d;
            if (n < 0 || n >= list.Count) return;
            index = n; LoadImage();
        }

        void LoadImage()
        {
            if (list == null || list.Count == 0) return;
            if (saveTimer.Enabled) { saveTimer.Stop(); if (img != null) Store.Update(img); }
            img = list[index];
            try { src = ImageLoader.Load(img.FullPath); }
            catch (Exception ex)
            {
                src = null; canvas.SetImage(null, false);
                info.Text = "Can't open this X-ray: " + ex.Message;
                Log.Write("Can't open " + img.FullPath, ex);
                return;
            }
            LoadSliders();
            Render(false);
        }

        void LoadSliders()
        {
            loading = true;
            tbBright.Value = Clamp(img.Brightness, -100, 100);
            tbContrast.Value = Clamp(img.Contrast, -100, 100);
            tbGamma.Value = Clamp(img.Gamma == 0 ? 100 : img.Gamma, 20, 300);
            loading = false;
        }
        static int Clamp(int v, int a, int b) { return v < a ? a : v > b ? b : v; }

        void Render(bool keepView)
        {
            if (src == null || img == null) return;
            canvas.SetImage(ImageOps.ToBitmap(ImageOps.Render(src, img)), keepView);
            bInvert.Checked = img.Invert;
            bSharpen.Text = img.Sharpen == 0 ? "Sharpen" : "Sharpen " + img.Sharpen;
            bSharpen.Checked = img.Sharpen > 0;
            UpdateInfo();
        }

        void UpdateInfo()
        {
            if (img == null) return;
            var p = Store.GetPatient(img.PatientId);
            string who = p != null ? p.Name + "  #" + p.Code : "Inbox (not filed)";
            info.Text = who + "    •    " + Teeth.Describe(img.Teeth) + "    •    " + img.TakenAt.ToString("dd/MM/yyyy  h:mm tt") +
                        "    •    " + (index + 1) + " of " + list.Count + "    •    zoom " + Math.Round(canvas.Zoom * 100) + "%" +
                        (img.Note != "" ? "    •    " + img.Note : "");
            Text = who + " — " + Teeth.Describe(img.Teeth);
        }

        void Changed(bool now)
        {
            if (img == null) return;
            if (now) Render(true); else { renderTimer.Stop(); renderTimer.Start(); }
            saveTimer.Stop(); saveTimer.Start();
        }

        void Turn(int deg) { if (img == null) return; img.Rotation = Settings.Norm(img.Rotation + deg); Changed(true); }

        void SetTool(ImageCanvas.Tool t)
        {
            canvas.Mode = t;
            bMeasure.Checked = t == ImageCanvas.Tool.Measure;
            bCalibrate.Checked = t == ImageCanvas.Tool.Calibrate;
            canvas.Cursor = t == ImageCanvas.Tool.Pan ? Cursors.Default : Cursors.Cross;
        }

        void Calibrated(double px)
        {
            string a = Ask.Text(this, "Calibrate", "How long is the line you drew, in mm? (e.g. 21 for a 21 mm file)", "");
            double mm;
            if (a != null && double.TryParse(a.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out mm) && mm > 0)
            {
                S.MmPerPixel = mm / px; S.Save();
                canvas.MmPerPixel = S.MmPerPixel;
                MessageBox.Show(this, "Calibrated: " + S.MmPerPixel.ToString("0.0000") + " mm per pixel. Measurements now show in mm.", "Calibrate");
            }
            SetTool(ImageCanvas.Tool.Measure);
        }

        void LabelTooth()
        {
            if (img == null) return;
            using (var f = new ToothPicker(img.Teeth, "Which teeth does this X-ray show?"))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                bool untouched = img.Rotation == 0 && !img.FlipH;
                img.Teeth = f.Teeth;
                if (untouched) { int r; bool fl; Teeth.Orientation(img.Teeth, false, S, out r, out fl); img.Rotation = r; img.FlipH = fl; }
                Store.Update(img);
                Render(true);
            }
        }

        void EditNote()
        {
            if (img == null) return;
            string n = Ask.Text(this, "Note", "Note for this X-ray:", img.Note);
            if (n == null) return;
            img.Note = n.Trim(); Store.Update(img); UpdateInfo();
        }

        void UseForArch()
        {
            if (img == null) return;
            var t = Teeth.Parse(img.Teeth);
            if (t.Count == 0) { MessageBox.Show(this, "Label the tooth first (Tooth button), so the app knows if it's upper, lower or a bitewing.", "Turn"); return; }
            bool up = t.Any(Teeth.IsUpper), low = t.Any(n => !Teeth.IsUpper(n));
            string what;
            if (up && low) { S.RotateBitewing = img.Rotation; what = "bitewings"; }
            else if (up) { S.RotateUpper = img.Rotation; what = "upper teeth"; }
            else { S.RotateLower = img.Rotation; what = "lower teeth"; }
            S.Save();
            MessageBox.Show(this, "New X-rays of " + what + " will be turned like this one.", "Turn");
        }

        Bitmap Picture() { return src == null ? null : ImageOps.ToRgb(ImageOps.Render(src, img)); }

        void CopyPic() { using (var b = Picture()) if (b != null) Clipboard.SetImage(b); }

        void SaveAs()
        {
            var p = Store.GetPatient(img.PatientId);
            string name = (p != null ? p.Name : "xray") + " " + (img.Teeth != "" ? img.Teeth.Replace(" ", "-") + " " : "") + img.TakenAt.ToString("yyyy-MM-dd HHmm");
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            using (var d = new SaveFileDialog { Filter = "JPEG picture|*.jpg|PNG picture|*.png", FileName = name })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                using (var b = Picture())
                {
                    if (d.FilterIndex == 1)
                    {
                        var enc = ImageCodecInfo.GetImageEncoders().First(x => x.FormatID == ImageFormat.Jpeg.Guid);
                        var ps = new EncoderParameters(1); ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 95L);
                        b.Save(d.FileName, enc, ps);
                    }
                    else b.Save(d.FileName, ImageFormat.Png);
                }
            }
        }

        void PrintIt()
        {
            var pic = Picture(); if (pic == null) return;
            var p = Store.GetPatient(img.PatientId);
            string caption = (p != null ? p.Name + "   #" + p.Code + "   " : "") + Teeth.Describe(img.Teeth) + "   " + img.TakenAt.ToString("dd/MM/yyyy");
            using (var doc = new PrintDocument { DocumentName = "X-ray" })
            using (var dlg = new PrintDialog { Document = doc, UseEXDialog = true })
            {
                doc.PrintPage += (a, e) =>
                {
                    var m = e.MarginBounds;
                    using (var f = new Font("Segoe UI", 11f)) e.Graphics.DrawString(caption, f, Brushes.Black, m.Left, m.Top);
                    var area = new RectangleF(m.Left, m.Top + 30, m.Width, m.Height - 30);
                    float k = Math.Min(area.Width / pic.Width, area.Height / pic.Height);
                    e.Graphics.DrawImage(pic, area.Left, area.Top, pic.Width * k, pic.Height * k);
                };
                if (dlg.ShowDialog(this) == DialogResult.OK) doc.Print();
            }
            pic.Dispose();
        }

        void ToggleFull()
        {
            if (!full) { prevState = WindowState; FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Normal; WindowState = FormWindowState.Maximized; full = true; }
            else { FormBorderStyle = FormBorderStyle.Sizable; WindowState = prevState; full = false; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (ActiveControl is TrackBar && (k == Keys.Left || k == Keys.Right)) return base.ProcessCmdKey(ref msg, k);
            if (img == null && k != Keys.Escape && k != Keys.F11) return base.ProcessCmdKey(ref msg, k);
            switch (k)
            {
                case Keys.Left: Step(-1); return true;
                case Keys.Right: Step(1); return true;
                case Keys.Escape:
                    if (canvas.Mode != ImageCanvas.Tool.Pan) SetTool(ImageCanvas.Tool.Pan);
                    else if (full) ToggleFull();
                    else Close();
                    return true;
                case Keys.F11: ToggleFull(); return true;
                case Keys.D0: case Keys.NumPad0: canvas.Fit(); return true;
                case Keys.Oemplus: case Keys.Add: canvas.ZoomAt(1.25f, new PointF(canvas.Width / 2f, canvas.Height / 2f)); return true;
                case Keys.OemMinus: case Keys.Subtract: canvas.ZoomAt(0.8f, new PointF(canvas.Width / 2f, canvas.Height / 2f)); return true;
                case Keys.R: Turn(90); return true;
                case Keys.I: img.Invert = !img.Invert; Changed(true); return true;
                case Keys.S: img.Sharpen = (img.Sharpen + 1) % 4; Changed(true); return true;
                case Keys.M: SetTool(canvas.Mode == ImageCanvas.Tool.Measure ? ImageCanvas.Tool.Pan : ImageCanvas.Tool.Measure); return true;
                case Keys.T: LabelTooth(); return true;
                case Keys.Control | Keys.C: CopyPic(); return true;
                case Keys.Control | Keys.S: SaveAs(); return true;
                case Keys.Control | Keys.P: PrintIt(); return true;
            }
            return base.ProcessCmdKey(ref msg, k);
        }
    }
}
