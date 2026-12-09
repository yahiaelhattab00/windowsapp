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
    public enum Tool { Pan, Line, Poly, Angle, Arrow, Text, Calibrate }

    /// <summary>Zoom / pan / measure / mark surface for one X-ray. Marks are kept in the original file's pixels,
    /// so they stay on the right spot when the X-ray is turned or mirrored.</summary>
    public class ImageCanvas : Control
    {
        Bitmap bmp;
        float zoom = 1; PointF origin;
        bool fitMode = true;
        Point dragFrom; PointF originFrom; bool dragging, adjusting;
        Point adjustFrom;
        public Tool Mode = Tool.Pan;
        public double MmPerPixel;
        public bool ShowMarks = true, Loupe;
        public List<Mark> Marks = new List<Mark>();
        List<PointF> drawing;                       // points of the mark being drawn, in shown-image pixels
        Point mouse;
        // original <-> shown (turned / mirrored) pixel mapping
        public int SrcW, SrcH, Rotation; public bool Flip;

        public event Action<double> CalibrationLine;          // length in original pixels
        public event Action ZoomChanged, MarksChanged;
        public event Action<int, int> Adjust;                 // right-drag: dx (contrast), dy (brightness)
        public event Func<string> AskText;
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
            drawing = null;
            if (!keepView || sizeChanged) Fit();
            Invalidate();
        }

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

        // screen <-> shown image <-> original file
        PointF ToShown(Point p) { return new PointF((p.X - origin.X) / zoom, (p.Y - origin.Y) / zoom); }
        PointF ToScreen(PointF p) { return new PointF(origin.X + p.X * zoom, origin.Y + p.Y * zoom); }

        PointF ShownFromSrc(double x, double y)
        {
            double w = SrcW, h = SrcH, nx, ny, nw;
            switch (Settings.Norm(Rotation))
            {
                case 90: nx = h - y; ny = x; nw = h; break;
                case 180: nx = w - x; ny = h - y; nw = w; break;
                case 270: nx = y; ny = w - x; nw = h; break;
                default: nx = x; ny = y; nw = w; break;
            }
            if (Flip) nx = nw - nx;
            return new PointF((float)nx, (float)ny);
        }

        void SrcFromShown(PointF p, out double x, out double y)
        {
            double w = SrcW, h = SrcH;
            int r = Settings.Norm(Rotation);
            double nw = r == 90 || r == 270 ? h : w;
            double nx = Flip ? nw - p.X : p.X, ny = p.Y;
            switch (r)
            {
                case 90: x = ny; y = h - nx; break;
                case 180: x = w - nx; y = h - ny; break;
                case 270: x = w - ny; y = nx; break;
                default: x = nx; y = ny; break;
            }
        }

        Mark ToMark(string type, List<PointF> shown, string text)
        {
            var m = new Mark { Type = type, Text = text ?? "" };
            foreach (var p in shown) { double x, y; SrcFromShown(p, out x, out y); m.P.Add(Math.Round(x, 1)); m.P.Add(Math.Round(y, 1)); }
            return m;
        }

        List<PointF> Shown(Mark m)
        {
            var l = new List<PointF>();
            if (m.P == null) return l;
            for (int i = 0; i + 1 < m.P.Count; i += 2) l.Add(ShownFromSrc(m.P[i], m.P[i + 1]));
            return l;
        }

        static double Dist(PointF a, PointF b) { double dx = a.X - b.X, dy = a.Y - b.Y; return Math.Sqrt(dx * dx + dy * dy); }
        static double PathLen(List<PointF> l) { double s = 0; for (int i = 1; i < l.Count; i++) s += Dist(l[i - 1], l[i]); return s; }

        // turning and mirroring keep distances, so lengths in shown pixels equal lengths in the original file
        string Len(double px) { return MmPerPixel > 0 ? (px * MmPerPixel).ToString("0.0") + " mm" : ((int)px) + " px (calibrate)"; }

        static double AngleAt(PointF a, PointF v, PointF b)
        {
            double a1 = Math.Atan2(a.Y - v.Y, a.X - v.X), a2 = Math.Atan2(b.Y - v.Y, b.X - v.X);
            double d = Math.Abs(a1 - a2) * 180 / Math.PI;
            return d > 180 ? 360 - d : d;
        }

        public void UndoMark() { if (Marks.Count > 0) { Marks.RemoveAt(Marks.Count - 1); Changed(); } }
        public void ClearMarks() { if (Marks.Count > 0) { Marks.Clear(); Changed(); } }
        void Changed() { Invalidate(); var h = MarksChanged; if (h != null) h(); }

        public void FinishPoly()
        {
            if (drawing != null && Mode == Tool.Poly && drawing.Count >= 2) { Marks.Add(ToMark("poly", drawing, "")); drawing = null; Changed(); }
            else { drawing = null; Invalidate(); }
        }

        protected override void OnMouseWheel(MouseEventArgs e) { ZoomAt(e.Delta > 0 ? 1.2f : 1 / 1.2f, e.Location); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (bmp == null) return;
            if (e.Button == MouseButtons.Right)
            {
                if (Mode == Tool.Poly && drawing != null) { FinishPoly(); return; }
                adjusting = true; adjustFrom = e.Location; Cursor = Cursors.SizeAll; return;
            }
            var p = ToShown(e.Location);
            if (e.Button == MouseButtons.Left)
            {
                switch (Mode)
                {
                    case Tool.Line: case Tool.Arrow: case Tool.Calibrate:
                        drawing = new List<PointF> { p, p }; return;
                    case Tool.Poly:
                        if (drawing == null) drawing = new List<PointF> { p, p }; else drawing.Add(p);
                        if (e.Clicks >= 2) { drawing.RemoveAt(drawing.Count - 1); FinishPoly(); }
                        Invalidate(); return;
                    case Tool.Angle:
                        if (drawing == null) drawing = new List<PointF> { p, p };
                        else if (drawing.Count == 2) drawing.Add(p);
                        Invalidate(); return;
                    case Tool.Text:
                        var ask = AskText; string t = ask != null ? ask() : null;
                        if (!string.IsNullOrWhiteSpace(t)) { Marks.Add(ToMark("text", new List<PointF> { p }, t.Trim())); Changed(); }
                        return;
                }
            }
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle) { dragging = true; dragFrom = e.Location; originFrom = origin; Cursor = Cursors.SizeAll; }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            if (adjusting)
            {
                int dx = e.X - adjustFrom.X, dy = e.Y - adjustFrom.Y;
                if (Math.Abs(dx) + Math.Abs(dy) >= 3) { adjustFrom = e.Location; var a = Adjust; if (a != null) a(dx, dy); }
                return;
            }
            if (drawing != null)
            {
                drawing[drawing.Count - 1] = ToShown(e.Location);
                Invalidate(); return;
            }
            if (dragging) { fitMode = false; origin = new PointF(originFrom.X + e.X - dragFrom.X, originFrom.Y + e.Y - dragFrom.Y); Invalidate(); return; }
            if (Loupe) Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (adjusting) { adjusting = false; Cursor = Mode == Tool.Pan ? Cursors.Default : Cursors.Cross; return; }
            if (drawing != null && (Mode == Tool.Line || Mode == Tool.Arrow || Mode == Tool.Calibrate))
            {
                var l = drawing; drawing = null;
                if (Dist(l[0], l[1]) * zoom >= 3)
                {
                    if (Mode == Tool.Calibrate)
                    {
                        double x0, y0, x1, y1; SrcFromShown(l[0], out x0, out y0); SrcFromShown(l[1], out x1, out y1);
                        var c = CalibrationLine; if (c != null) c(Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)));
                    }
                    else { Marks.Add(ToMark(Mode == Tool.Arrow ? "arrow" : "line", l, "")); Changed(); }
                }
                Invalidate(); return;
            }
            if (drawing != null && Mode == Tool.Angle && drawing.Count == 3)
            {
                Marks.Add(ToMark("angle", drawing, "")); drawing = null; Changed(); return;
            }
            dragging = false; Cursor = Mode == Tool.Pan ? Cursors.Default : Cursors.Cross;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e) { if (Mode == Tool.Pan && e.Button == MouseButtons.Left) Fit(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (Loupe) Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (bmp == null) return;
            g.InterpolationMode = zoom < 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(bmp, new RectangleF(origin.X, origin.Y, bmp.Width * zoom, bmp.Height * zoom));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var font = new Font("Segoe UI Semibold", 11f))
            {
                if (ShowMarks) foreach (var m in Marks) DrawMark(g, font, m.Type, Shown(m), m.Text);
                if (drawing != null)
                {
                    string type = Mode == Tool.Arrow ? "arrow" : Mode == Tool.Poly ? "poly" : Mode == Tool.Angle ? "angle" : Mode == Tool.Calibrate ? "cal" : "line";
                    DrawMark(g, font, type, drawing, "");
                }
            }
            if (Loupe && ClientRectangle.Contains(mouse) && !dragging) DrawLoupe(g);
        }

        /// <summary>Draws the marks onto a full-size picture of the shown X-ray (for copy, save and print).</summary>
        public void PaintMarksOnto(Graphics g)
        {
            zoom = 1; origin = PointF.Empty;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var font = new Font("Segoe UI Semibold", 11f * Math.Max(1f, Math.Max(SrcW, SrcH) / 900f)))
                foreach (var m in Marks) DrawMark(g, font, m.Type, Shown(m), m.Text);
        }

        void DrawMark(Graphics g, Font font, string type, List<PointF> shown, string text)
        {
            if (shown.Count == 0) return;
            var pts = shown.Select(ToScreen).ToArray();
            Color col = type == "cal" ? Color.DeepSkyBlue : type == "arrow" || type == "text" ? Color.OrangeRed : Color.Gold;
            using (var pen = new Pen(col, 2f))
            using (var br = new SolidBrush(col))
            {
                string label = null; PointF at = pts[pts.Length - 1];
                switch (type)
                {
                    case "line": case "cal":
                        if (pts.Length < 2) return;
                        g.DrawLine(pen, pts[0], pts[1]);
                        label = type == "cal" ? "calibrate" : Len(Dist(shown[0], shown[1]));
                        at = new PointF((pts[0].X + pts[1].X) / 2, (pts[0].Y + pts[1].Y) / 2);
                        break;
                    case "poly":
                        if (pts.Length >= 2) g.DrawLines(pen, pts);
                        label = Len(PathLen(shown));
                        break;
                    case "angle":
                        if (pts.Length < 2) return;
                        g.DrawLine(pen, pts[0], pts[1]);
                        if (pts.Length >= 3) { g.DrawLine(pen, pts[1], pts[2]); label = AngleAt(shown[0], shown[1], shown[2]).ToString("0.0") + "°"; at = pts[1]; }
                        break;
                    case "arrow":
                        if (pts.Length < 2) return;
                        using (var ap = new Pen(col, 3f) { CustomEndCap = new AdjustableArrowCap(5, 6) }) g.DrawLine(ap, pts[0], pts[1]);
                        break;
                    case "text":
                        label = text; at = pts[0];
                        break;
                }
                if (type != "text" && type != "arrow") foreach (var p in pts) g.FillEllipse(br, p.X - 3, p.Y - 3, 6, 6);
                if (!string.IsNullOrEmpty(label))
                {
                    var sz = g.MeasureString(label, font);
                    var m = type == "text" ? at : new PointF(at.X + 8, at.Y - 10);
                    using (var bg = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(bg, m.X - 2, m.Y - 1, sz.Width + 4, sz.Height + 2);
                    g.DrawString(label, font, br, m);
                }
            }
        }

        void DrawLoupe(Graphics g)
        {
            const int R = 110; const float K = 2.5f;
            var src = ToShown(mouse);
            var state = g.Save();
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(mouse.X - R, mouse.Y - R, 2 * R, 2 * R);
                g.SetClip(path);
                g.Clear(Color.Black);
                float z = zoom * K;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(bmp, new RectangleF(mouse.X - src.X * z, mouse.Y - src.Y * z, bmp.Width * z, bmp.Height * z));
                g.Restore(state);
                using (var pen = new Pen(Color.FromArgb(200, 38, 166, 154), 2)) g.DrawEllipse(pen, mouse.X - R, mouse.Y - R, 2 * R, 2 * R);
            }
        }

        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || k == Keys.Enter || base.IsInputKey(k); }
    }

    /// <summary>Big X-ray viewer: adjustments, styles, measuring, marks, loupe, thumbnail strip, export.
    /// Changes are saved with the X-ray (the X-ray file itself is never altered).</summary>
    public class ViewerForm : Form
    {
        readonly Settings S;
        List<XImage> list; int index;
        XImage img; GrayImage src;
        readonly ImageCanvas canvas = new ImageCanvas { Dock = DockStyle.Fill };
        readonly ToolStrip bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 4, 6, 4) };
        readonly ToolStrip bar2 = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2) };
        readonly Label info = new Label { Dock = DockStyle.Bottom, Height = 30, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0) };
        readonly FlowLayoutPanel strip = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 168, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(6) };
        readonly TrackBar tbBright = Slider(-100, 100), tbContrast = Slider(-100, 100), tbGamma = Slider(20, 300);
        readonly Dictionary<Tool, ToolStripButton> toolButtons = new Dictionary<Tool, ToolStripButton>();
        ToolStripButton bInvert, bSharpen, bShowMarks, bLoupe;
        readonly Timer renderTimer = new Timer { Interval = 60 }, saveTimer = new Timer { Interval = 800 };
        bool loading;
        FormWindowState prevState; bool full;

        static TrackBar Slider(int min, int max) { return new TrackBar { Minimum = min, Maximum = max, TickStyle = TickStyle.None, Width = 110, AutoSize = false, Height = 28 }; }

        public ViewerForm(Settings s)
        {
            S = s;
            Text = "X-ray"; Font = Theme.UiFont; BackColor = Color.Black; KeyPreview = true; AutoScaleMode = AutoScaleMode.Dpi;
            Icon = MainForm.AppIcon; StartPosition = FormStartPosition.Manual; WindowState = FormWindowState.Maximized; Size = new Size(1200, 800);
            foreach (var b in new[] { bar, bar2 }) { b.BackColor = Theme.Panel; b.ForeColor = Theme.Text; b.RenderMode = ToolStripRenderMode.System; }
            info.BackColor = Theme.Panel; info.ForeColor = Theme.Dim;
            strip.BackColor = Theme.Back;

            // row 1: navigate, view, image
            Add(bar, "◀", "Previous X-ray (Left arrow)", (a, b) => Step(-1));
            Add(bar, "▶", "Next X-ray (Right arrow)", (a, b) => Step(1));
            Sep(bar);
            Add(bar, "Fit", "Fit to window (0)", (a, b) => canvas.Fit());
            Add(bar, "1:1", "Actual size", (a, b) => canvas.Actual());
            bLoupe = Add(bar, "Loupe", "Magnifying glass under the mouse (L)", (a, b) => ToggleLoupe());
            Sep(bar);
            Add(bar, "⟲", "Turn left", (a, b) => Turn(-90));
            Add(bar, "⟳", "Turn right (R)", (a, b) => Turn(90));
            Add(bar, "⇋", "Mirror", (a, b) => { if (img == null) return; img.FlipH = !img.FlipH; Changed(true); });
            bInvert = Add(bar, "Invert", "Black / white swap (I)", (a, b) => { if (img == null) return; img.Invert = !img.Invert; Changed(true); });
            Sep(bar);
            Add(bar, "Original", "The X-ray as taken", (a, b) => Style(0, 0, 100, 0, false));
            Add(bar, "Natural", "Softer, even contrast", (a, b) => Style(0, 12, 85, 1, false));
            Add(bar, "Crisp", "Strong contrast and sharp edges", (a, b) => Style(0, 30, 100, 2, false));
            bSharpen = Add(bar, "Sharpen", "Sharpen: off, 1, 2, 3 (S)", (a, b) => { if (img == null) return; img.Sharpen = (img.Sharpen + 1) % 4; Changed(true); });
            Host(bar, "Bright", tbBright); Host(bar, "Contrast", tbContrast); Host(bar, "Gamma", tbGamma);
            Add(bar, "Reset", "Undo all adjustments", (a, b) => Style(0, 0, 100, 0, true));
            Add(bar, "Full screen", "F11", (a, b) => ToggleFull()).Alignment = ToolStripItemAlignment.Right;

            // row 2: measure, mark, label, export
            bar2.Items.Add(new ToolStripLabel("Measure:") { ForeColor = Theme.Dim });
            ToolBtn("Length", Tool.Line, "Straight length in mm (M)");
            ToolBtn("Canal length", Tool.Poly, "Click along the canal; double-click, right-click or Enter to finish");
            ToolBtn("Angle", Tool.Angle, "Click one end, click the corner, click the other end");
            ToolBtn("Calibrate", Tool.Calibrate, "Draw over something of known length, then type its length");
            Sep(bar2);
            bar2.Items.Add(new ToolStripLabel("Mark:") { ForeColor = Theme.Dim });
            ToolBtn("Arrow", Tool.Arrow, "Drag to draw an arrow");
            ToolBtn("Text", Tool.Text, "Click where the text goes");
            bShowMarks = Add(bar2, "Show marks", "Show or hide measurements and marks", (a, b) => { canvas.ShowMarks = !canvas.ShowMarks; bShowMarks.Checked = canvas.ShowMarks; canvas.Invalidate(); });
            bShowMarks.Checked = true;
            Add(bar2, "Undo mark", "Remove the last measurement or mark (Ctrl+Z)", (a, b) => canvas.UndoMark());
            Add(bar2, "Clear marks", "Remove all measurements and marks", (a, b) =>
            { if (MessageBox.Show(this, "Remove all measurements and marks from this X-ray?", "Clear marks", MessageBoxButtons.OKCancel) == DialogResult.OK) canvas.ClearMarks(); });
            Sep(bar2);
            Add(bar2, "Tooth", "Label which teeth this X-ray shows (T)", (a, b) => LabelTooth());
            Add(bar2, "Note", "Write a note on this X-ray (N)", (a, b) => EditNote());
            Sep(bar2);
            Add(bar2, "Copy", "Copy the picture (Ctrl+C)", (a, b) => CopyPic());
            Add(bar2, "Save as…", "Save the picture as JPEG or PNG (Ctrl+S)", (a, b) => SaveAs());
            Add(bar2, "Print…", "Print (Ctrl+P)", (a, b) => PrintIt());
            var more = new ToolStripDropDownButton("More") { ForeColor = Theme.Text };
            more.DropDownItems.Add("Use this turn for all X-rays of this arch", null, (a, b) => UseForArch());
            more.DropDownItems.Add("Show original file in folder", null, (a, b) => { if (img != null) try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + img.FullPath + "\""); } catch { } });
            bar2.Items.Add(more);

            Controls.Add(canvas); Controls.Add(strip); Controls.Add(info); Controls.Add(bar2); Controls.Add(bar);

            foreach (var tb in new[] { tbBright, tbContrast, tbGamma })
                tb.ValueChanged += (a, b) => { if (loading || img == null) return; img.Brightness = tbBright.Value; img.Contrast = tbContrast.Value; img.Gamma = tbGamma.Value; Changed(false); };
            tbGamma.MouseDoubleClick += (a, b) => tbGamma.Value = 100;
            tbBright.MouseDoubleClick += (a, b) => tbBright.Value = 0;
            tbContrast.MouseDoubleClick += (a, b) => tbContrast.Value = 0;
            renderTimer.Tick += (a, b) => { renderTimer.Stop(); Render(true); };
            saveTimer.Tick += (a, b) => { saveTimer.Stop(); SaveNow(); };
            canvas.CalibrationLine += Calibrated;
            canvas.ZoomChanged += UpdateInfo;
            canvas.MarksChanged += () => { if (img == null) return; img.Marks = canvas.Marks.ToList(); saveTimer.Stop(); saveTimer.Start(); };
            canvas.Adjust += (dx, dy) =>
            {
                if (img == null) return;
                loading = true;
                tbContrast.Value = Clamp(tbContrast.Value + dx / 2, -100, 100);
                tbBright.Value = Clamp(tbBright.Value - dy / 2, -100, 100);
                loading = false;
                img.Brightness = tbBright.Value; img.Contrast = tbContrast.Value;
                Changed(false);
            };
            canvas.AskText += () => Ask.Text(this, "Text", "Text to put on the X-ray:", "");
            FormClosing += (a, b) => { if (saveTimer.Enabled) { saveTimer.Stop(); SaveNow(); } };
        }

        void SaveNow()
        {
            if (img == null) return;
            try { Store.Update(img); }
            catch (Exception ex) { Log.Write("Could not save X-ray changes", ex); info.Text = "Could not save: " + ex.Message; }
        }

        ToolStripButton Add(ToolStrip t, string text, string tip, EventHandler click)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, ForeColor = Theme.Text, Margin = new Padding(2, 1, 2, 1) };
            b.Click += click; t.Items.Add(b); return b;
        }
        void ToolBtn(string text, Tool tool, string tip)
        {
            var b = Add(bar2, text, tip, (a, e) => SetTool(canvas.Mode == tool ? Tool.Pan : tool));
            toolButtons[tool] = b;
        }
        static void Sep(ToolStrip t) { t.Items.Add(new ToolStripSeparator()); }
        void Host(ToolStrip t, string label, TrackBar tb)
        {
            t.Items.Add(new ToolStripLabel(label) { ForeColor = Theme.Dim });
            tb.BackColor = Theme.Panel;
            t.Items.Add(new ToolStripControlHost(tb) { AutoSize = false, Width = 110, ToolTipText = "Double-click to reset. Or right-drag on the X-ray." });
        }

        public string ShownId { get { return img == null ? null : img.Id; } }

        public void Show(List<XImage> images, int at)
        {
            list = images; index = Math.Max(0, Math.Min(at, images.Count - 1));
            FillStrip();
            LoadImage();
        }

        /// <summary>Called when the list changes (new X-ray, label…): keeps showing the same image if it's still there.</summary>
        public void Refresh(List<XImage> images)
        {
            if (saveTimer.Enabled || renderTimer.Enabled) return;     // our own change is about to be saved; don't reload over it
            string id = ShownId;
            bool sameList = list != null && list.Count == images.Count && list.Select(x => x.Id).SequenceEqual(images.Select(x => x.Id));
            list = images;
            int i = id == null ? -1 : list.FindIndex(x => x.Id == id);
            if (i >= 0)
            {
                index = i;
                var fresh = list[i];
                bool turned = img == null || fresh.Rotation != img.Rotation || fresh.FlipH != img.FlipH;
                img = fresh;
                canvas.Marks = (img.Marks ?? new List<Mark>()).ToList();
                if (turned) Render(true); else { UpdateInfo(); canvas.Invalidate(); }
            }
            if (!sameList) FillStrip(); else foreach (ThumbCtl t in strip.Controls.OfType<ThumbCtl>()) { var f = list.FirstOrDefault(x => x.Id == t.Img.Id); if (f != null) { t.Img = f; t.Invalidate(); } }
        }

        void FillStrip()
        {
            strip.SuspendLayout();
            foreach (Control c in strip.Controls.Cast<Control>().ToList()) c.Dispose();
            strip.Controls.Clear();
            if (list != null)
                for (int i = 0; i < list.Count; i++)
                {
                    var t = new ThumbCtl(list[i]) { Size = new Size(140, 170), Margin = new Padding(2, 2, 2, 6), Newest = i == index };
                    t.Click += (a, b) =>
                    {
                        var id = ((ThumbCtl)a).Img.Id;
                        int k = list.FindIndex(x => x.Id == id);
                        if (k < 0 || k == index) return;
                        index = k; LoadImage();
                    };
                    strip.Controls.Add(t);
                }
            strip.ResumeLayout();
            MarkStrip();
        }

        void MarkStrip()
        {
            foreach (ThumbCtl t in strip.Controls.OfType<ThumbCtl>())
            {
                bool on = img != null && t.Img.Id == img.Id;
                if (t.Newest != on) { t.Newest = on; t.Invalidate(); }
                if (on) strip.ScrollControlIntoView(t);
            }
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
            if (saveTimer.Enabled) { saveTimer.Stop(); SaveNow(); }
            if (canvas.Mode == Tool.Poly) canvas.FinishPoly();
            img = list[index];
            canvas.Marks = (img.Marks ?? new List<Mark>()).ToList();
            try { src = ImageLoader.Load(img.FullPath); }
            catch (Exception ex)
            {
                src = null; canvas.SetImage(null, false);
                info.Text = "Can't open this X-ray: " + ex.Message;
                Log.Write("Can't open " + img.FullPath, ex);
                MarkStrip();
                return;
            }
            LoadSliders();
            Render(false);
            MarkStrip();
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
            canvas.SrcW = src.W; canvas.SrcH = src.H; canvas.Rotation = img.Rotation; canvas.Flip = img.FlipH;
            canvas.MmPerPixel = S.MmPerPixel > 0 ? S.MmPerPixel : img.MmPerPixel;
            canvas.SetImage(ImageOps.ToBitmap(ImageOps.Render(src, img)), keepView);
            bInvert.Checked = img.Invert;
            bSharpen.Text = img.Sharpen == 0 ? "Sharpen" : "Sharpen " + img.Sharpen;
            bSharpen.Checked = img.Sharpen > 0;
            UpdateInfo();
        }

        void UpdateInfo()
        {
            if (img == null || list == null) return;
            var p = Store.GetPatient(img.PatientId);
            string who = p != null ? p.Name + "  #" + p.Code : "Inbox (not filed)";
            info.Text = who + "    •    " + Teeth.Describe(img.Teeth) + "    •    " + img.TakenAt.ToString("dd/MM/yyyy  h:mm tt") +
                        "    •    " + (index + 1) + " of " + list.Count + "    •    zoom " + Math.Round(canvas.Zoom * 100) + "%" +
                        (canvas.MmPerPixel > 0 ? "" : "    •    not calibrated") +
                        (img.Note != "" ? "    •    ✎ " + img.Note : "");
            Text = who + " — " + Teeth.Describe(img.Teeth);
        }

        void Changed(bool now)
        {
            if (img == null) return;
            if (now) Render(true); else { renderTimer.Stop(); renderTimer.Start(); }
            saveTimer.Stop(); saveTimer.Start();
        }

        void Style(int b, int c, int g, int sharpen, bool resetAll)
        {
            if (img == null) return;
            img.Brightness = b; img.Contrast = c; img.Gamma = g; img.Sharpen = sharpen;
            if (resetAll) img.Invert = false;
            LoadSliders(); Changed(true);
        }

        void Turn(int deg) { if (img == null) return; img.Rotation = Settings.Norm(img.Rotation + deg); Changed(true); }

        void ToggleLoupe() { canvas.Loupe = !canvas.Loupe; bLoupe.Checked = canvas.Loupe; canvas.Invalidate(); }

        void SetTool(Tool t)
        {
            if (canvas.Mode == Tool.Poly && t != Tool.Poly) canvas.FinishPoly();
            canvas.Mode = t;
            foreach (var kv in toolButtons) kv.Value.Checked = kv.Key == t;
            canvas.Cursor = t == Tool.Pan ? Cursors.Default : Cursors.Cross;
        }

        void Calibrated(double px)
        {
            string a = Ask.Text(this, "Calibrate", "How long is the line you drew, in mm? (e.g. 21 for a 21 mm file)", "");
            double mm;
            if (a != null && double.TryParse(a.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out mm) && mm > 0)
            {
                S.MmPerPixel = mm / px; S.Save();
                canvas.MmPerPixel = S.MmPerPixel;
                MessageBox.Show(this, "Calibrated: " + S.MmPerPixel.ToString("0.0000") + " mm per pixel. Measurements now use this.", "Calibrate");
            }
            SetTool(Tool.Line);
            canvas.Invalidate(); UpdateInfo();
        }

        void LabelTooth()
        {
            if (img == null) return;
            using (var f = new ToothPicker(img.Teeth, "Which teeth does this X-ray show?"))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                bool untouched = img.Rotation == 0 && !img.FlipH;
                img.Teeth = f.Teeth;
                if (untouched && S.AutoRotate) { int r; bool fl; Teeth.Orientation(img.Teeth, false, S, out r, out fl); img.Rotation = r; img.FlipH = fl; }
                SaveNow();
                Render(true);
            }
        }

        void EditNote()
        {
            if (img == null) return;
            string n = Ask.Text(this, "Note", "Note for this X-ray:", img.Note);
            if (n == null) return;
            img.Note = n.Trim(); SaveNow(); UpdateInfo();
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

        /// <summary>The X-ray as shown, with its marks drawn in, for copying, saving and printing.</summary>
        Bitmap Picture()
        {
            if (src == null || img == null) return null;
            var b = ImageOps.ToRgb(ImageOps.Render(src, img));
            if (canvas.ShowMarks && canvas.Marks.Count > 0)
                using (var g = Graphics.FromImage(b))
                using (var tmp = new ImageCanvas { SrcW = src.W, SrcH = src.H, Rotation = img.Rotation, Flip = img.FlipH, MmPerPixel = canvas.MmPerPixel, Marks = canvas.Marks })
                    tmp.PaintMarksOnto(g);
            return b;
        }

        void CopyPic() { using (var b = Picture()) if (b != null) Clipboard.SetImage(b); }

        void SaveAs()
        {
            if (img == null) return;
            var p = Store.GetPatient(img.PatientId);
            string name = (p != null ? p.Name : "xray") + " " + (img.Teeth != "" ? img.Teeth.Replace(" ", "-") + " " : "") + img.TakenAt.ToString("yyyy-MM-dd HHmm");
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            using (var d = new SaveFileDialog { Filter = "JPEG picture|*.jpg|PNG picture|*.png", FileName = name })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                using (var b = Picture())
                {
                    if (b == null) return;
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
            string caption = (p != null ? p.Name + "   #" + p.Code + "   " : "") + Teeth.Describe(img.Teeth) + "   " + img.TakenAt.ToString("dd/MM/yyyy") + (img.Note != "" ? "\n" + img.Note : "");
            using (var doc = new PrintDocument { DocumentName = "X-ray" })
            using (var dlg = new PrintDialog { Document = doc, UseEXDialog = true })
            {
                doc.PrintPage += (a, e) =>
                {
                    var m = e.MarginBounds;
                    using (var f = new Font("Segoe UI", 11f)) e.Graphics.DrawString(caption, f, Brushes.Black, new RectangleF(m.Left, m.Top, m.Width, 50));
                    var area = new RectangleF(m.Left, m.Top + 52, m.Width, m.Height - 52);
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
                case Keys.Enter: canvas.FinishPoly(); return true;
                case Keys.Escape:
                    if (canvas.Mode != Tool.Pan) SetTool(Tool.Pan);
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
                case Keys.M: SetTool(canvas.Mode == Tool.Line ? Tool.Pan : Tool.Line); return true;
                case Keys.L: ToggleLoupe(); return true;
                case Keys.T: LabelTooth(); return true;
                case Keys.N: EditNote(); return true;
                case Keys.Control | Keys.Z: canvas.UndoMark(); return true;
                case Keys.Control | Keys.C: CopyPic(); return true;
                case Keys.Control | Keys.S: SaveAs(); return true;
                case Keys.Control | Keys.P: PrintIt(); return true;
            }
            return base.ProcessCmdKey(ref msg, k);
        }
    }
}
