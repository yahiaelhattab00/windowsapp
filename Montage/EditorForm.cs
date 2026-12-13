using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabMontage
{
    /// <summary>The photo editor: look at a photo (histogram, camera details, colour under the mouse),
    /// fix its light and colour, straighten, turn and crop it, then put it back in the montage or save it as JPG or PNG.</summary>
    public sealed class EditorForm : Form
    {
        readonly Photo _photo;
        public PhotoEdit Edit;
        public bool PutInMontage;           // standalone: the person asked to put the photo in the montage
        readonly bool _standalone;
        readonly int _jpegQuality;

        readonly EditorView _view = new EditorView();
        readonly HistogramView _hist = new HistogramView();
        readonly Label _info = new Label(), _under = new Label();
        readonly List<Action> _syncs = new List<Action>();
        readonly List<PhotoEdit> _undo = new List<PhotoEdit>();
        string _lastKey; DateTime _lastAt;
        bool _syncing, _before;
        Bitmap _shown;
        readonly Timer _redraw = new Timer { Interval = 30 };
        Button _cropBtn;
        ComboBox _aspect;

        static readonly Color PanelBack = Color.FromArgb(246, 247, 249);
        static readonly Color HeadColor = Color.FromArgb(90, 96, 110);
        const int RowW = 284;

        public EditorForm(Photo photo, PhotoEdit edit, bool standalone, int jpegQuality)
        {
            _photo = photo;
            Edit = (edit ?? new PhotoEdit()).Clone();
            _standalone = standalone;
            _jpegQuality = jpegQuality;

            Text = "Edit photo: " + photo.Name;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1400, 900);
            MinimumSize = new Size(1000, 660);
            KeyPreview = true;
            ShowInTaskbar = standalone;
            try { using (var s = typeof(EditorForm).Assembly.GetManifestResourceStream("app.ico")) if (s != null) Icon = new Icon(s); } catch { }

            // ---- right panel ----
            var right = new Panel { Dock = DockStyle.Right, Width = 330, BackColor = PanelBack, AutoScroll = true };
            var f = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 10, 12, 20), Location = new Point(0, 0) };
            right.Controls.Add(f);

            Head(f, "Look at the photo");
            _hist.Size = new Size(RowW, 120); _hist.Margin = new Padding(0, 2, 0, 4);
            f.Controls.Add(_hist);
            _info.Width = RowW; _info.AutoSize = false; _info.Height = 74; _info.ForeColor = Color.FromArgb(60, 64, 72); _info.Margin = new Padding(0, 0, 0, 2);
            f.Controls.Add(_info);
            _under.Width = RowW; _under.Height = 20; _under.ForeColor = Color.Gray; _under.Text = "Point at the photo to see its colour.";
            f.Controls.Add(_under);

            Head(f, "Light");
            Buttons(f, B("Auto light", () => Change("auto", e => ImageOps.AutoLight(_photo.Preview, e))),
                       B("Reset light and colour", () => Change("resetc", e => e.ResetColor())));
            Slider(f, "Exposure", -100, 100, () => Edit.Exposure, v => Edit.Exposure = v, v => (v >= 0 ? "+" : "") + (v / 50.0).ToString("0.00", CultureInfo.InvariantCulture) + " EV");
            Slider(f, "Brightness", -100, 100, () => Edit.Brightness, v => Edit.Brightness = v);
            Slider(f, "Contrast", -100, 100, () => Edit.Contrast, v => Edit.Contrast = v);
            Slider(f, "Highlights (bright parts)", -100, 100, () => Edit.Highlights, v => Edit.Highlights = v);
            Slider(f, "Shadows (dark parts)", -100, 100, () => Edit.Shadows, v => Edit.Shadows = v);
            Slider(f, "Black point", 0, 120, () => Edit.LevelLow, v => Edit.LevelLow = v);
            Slider(f, "White point", 135, 255, () => Edit.LevelHigh, v => Edit.LevelHigh = v);

            Head(f, "Colour");
            Buttons(f, B("Auto white balance", () => Change("awb", e => ImageOps.AutoWhite(_photo.Preview, e))));
            Slider(f, "Warmth (blue to yellow)", -100, 100, () => Edit.Warmth, v => Edit.Warmth = v);
            Slider(f, "Tint (green to pink)", -100, 100, () => Edit.Tint, v => Edit.Tint = v);
            Slider(f, "Saturation", -100, 100, () => Edit.Saturation, v => Edit.Saturation = v);
            Check(f, "Black and white", () => Edit.Gray, v => Edit.Gray = v);

            Head(f, "Detail");
            Slider(f, "Sharpness", 0, 100, () => Edit.Sharpness, v => Edit.Sharpness = v);
            Slider(f, "Vignette (dark or light corners)", -100, 100, () => Edit.Vignette, v => Edit.Vignette = v);

            Head(f, "Turn, straighten and crop");
            Buttons(f, B("Turn left", () => Change("turn", e => { e.Turns = (e.Turns + 3) % 4; e.ResetCrop(); })),
                       B("Turn right", () => Change("turn", e => { e.Turns = (e.Turns + 1) % 4; e.ResetCrop(); })),
                       B("Mirror", () => Change("flip", e => e.Flip = !e.Flip)));
            Slider(f, "Straighten", -200, 200, () => (int)Math.Round(Edit.Angle * 10), v => Edit.Angle = v / 10f, v => (v / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + "°");
            f.Controls.Add(new Label { Text = "Crop shape", Width = RowW, Height = 18, Margin = new Padding(0, 6, 0, 0) });
            _aspect = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = RowW, Margin = new Padding(0, 2, 0, 2) };
            _aspect.Items.AddRange(Aspects.Select(a => a.Item1).ToArray());
            _aspect.SelectedIndex = 0;
            _aspect.SelectedIndexChanged += (s, e) => { _view.Aspect = AspectValue(); if (!_cropBtn.Text.StartsWith("Done")) ToggleCrop(); else FitCropToAspect(); };
            f.Controls.Add(_aspect);
            _cropBtn = new Button { Text = "Crop…", Width = RowW, Height = 32, Margin = new Padding(0, 4, 0, 2), Cursor = Cursors.Hand };
            _cropBtn.Click += (s, e) => ToggleCrop();
            f.Controls.Add(_cropBtn);
            Buttons(f, B("Remove crop", () => Change("uncrop", e => e.ResetCrop())), B("Reset everything", () => Change("reset", e => { var d = new PhotoEdit(); KV.Read(e, d.Key.Split('\n')); })));

            Head(f, "Finish");
            var saveBtn = new Button { Text = "Save as JPG or PNG…", Width = RowW, Height = 34, Margin = new Padding(0, 4, 0, 4), Cursor = Cursors.Hand };
            saveBtn.Click += (s, e) => SaveAs();
            var done = new Button { Text = standalone ? "Put this photo in the montage" : "Done", Width = RowW, Height = 40, Margin = new Padding(0, 4, 0, 4), BackColor = Renderer.Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 10.5f), Cursor = Cursors.Hand };
            done.FlatAppearance.BorderSize = 0;
            done.Click += (s, e) => { EndCrop(); PutInMontage = standalone; DialogResult = DialogResult.OK; Close(); };
            var cancel = new Button { Text = standalone ? "Close" : "Cancel", Width = RowW, Height = 30, Margin = new Padding(0, 2, 0, 4), Cursor = Cursors.Hand };
            cancel.Click += (s, e) => { DialogResult = standalone ? DialogResult.OK : DialogResult.Cancel; Close(); };
            if (standalone) { f.Controls.Add(saveBtn); f.Controls.Add(done); f.Controls.Add(cancel); }
            else { f.Controls.Add(done); f.Controls.Add(saveBtn); f.Controls.Add(cancel); }
            AcceptButton = null; CancelButton = cancel;

            // ---- toolbar over the photo ----
            var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 3, 8, 3), RenderMode = ToolStripRenderMode.System };
            bar.Items.Add(TB("Undo", "Undo (Ctrl+Z)", (s, e) => UndoEdit()));
            bar.Items.Add(new ToolStripSeparator());
            bar.Items.Add(TB("Fit", "See the whole photo", (s, e) => _view.SetZoom(0)));
            bar.Items.Add(TB("100%", "Real pixels (of the screen copy)", (s, e) => _view.SetZoom(1)));
            bar.Items.Add(TB("Zoom +", "Zoom in (or use the mouse wheel)", (s, e) => _view.ZoomBy(1.25f)));
            bar.Items.Add(TB("Zoom −", "Zoom out", (s, e) => _view.ZoomBy(0.8f)));
            bar.Items.Add(new ToolStripSeparator());
            var beforeBtn = new ToolStripButton("Hold to see before") { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "Press and hold to see the photo without your changes" };
            beforeBtn.MouseDown += (s, e) => { _before = true; ShowPicture(); };
            beforeBtn.MouseUp += (s, e) => { _before = false; ShowPicture(); };
            bar.Items.Add(beforeBtn);
            if (!string.IsNullOrEmpty(photo.How))
                bar.Items.Add(new ToolStripLabel("RAW: " + photo.How) { Alignment = ToolStripItemAlignment.Right, ForeColor = Color.FromArgb(0, 110, 60) });

            _view.Dock = DockStyle.Fill;
            _view.CropChanged += () => { BeginEdit("cropdrag"); var r = _view.Crop; Edit.CropX = r.X; Edit.CropY = r.Y; Edit.CropW = r.Width; Edit.CropH = r.Height; };
            _view.PixelHover += c => _under.Text = c.HasValue ? "Under the mouse: R " + c.Value.R + "  G " + c.Value.G + "  B " + c.Value.B + "   (" + Math.Round((0.2126 * c.Value.R + 0.7152 * c.Value.G + 0.0722 * c.Value.B) / 2.55) + "% light)" : "Point at the photo to see its colour.";

            Controls.Add(_view);
            Controls.Add(bar);
            Controls.Add(right);

            _redraw.Tick += (s, e) => { _redraw.Stop(); ShowPicture(); };
            Sync();
            ShowPicture();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _redraw.Stop();
            if (_shown != null) { _view.Picture = null; _shown.Dispose(); _shown = null; }
        }

        // ---------- builders ----------

        static ToolStripButton TB(string t, string tip, EventHandler click)
        {
            var b = new ToolStripButton(t) { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = tip, Padding = new Padding(4, 1, 4, 1) };
            b.Click += click; return b;
        }

        static void Head(FlowLayoutPanel f, string text)
        {
            f.Controls.Add(new Label { Text = text.ToUpperInvariant(), Width = RowW, Height = 30, ForeColor = HeadColor, Font = new Font("Segoe UI Semibold", 8.5f), TextAlign = ContentAlignment.BottomLeft, Margin = new Padding(0, 6, 0, 2) });
        }

        static Tuple<string, Action> B(string t, Action a) { return Tuple.Create(t, a); }

        void Buttons(FlowLayoutPanel f, params Tuple<string, Action>[] items)
        {
            var row = new FlowLayoutPanel { Width = RowW, MaximumSize = new Size(RowW, 0), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 2, 0, 2), WrapContents = true };
            foreach (var it in items)
            {
                var act = it.Item2;
                var b = new Button { Text = it.Item1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(0, 28), Padding = new Padding(4, 0, 4, 0), Margin = new Padding(0, 0, 5, 5), Cursor = Cursors.Hand };
                b.Click += (s, e) => act();
                row.Controls.Add(b);
            }
            f.Controls.Add(row);
        }

        void Slider(FlowLayoutPanel f, string text, int min, int max, Func<int> get, Action<int> set, Func<int, string> show = null)
        {
            var label = new Label { Width = RowW, Height = 18, Margin = new Padding(0, 4, 0, 0), Cursor = Cursors.Hand };
            new ToolTip().SetToolTip(label, "Double-click to put it back to normal");
            var bar = new TrackBar { Minimum = min, Maximum = max, TickStyle = TickStyle.None, Width = RowW, Height = 30, Margin = new Padding(0), SmallChange = 1, LargeChange = Math.Max(1, (max - min) / 20), AutoSize = false };
            Func<int, string> fmt = show ?? (v => (v > 0 ? "+" : "") + v);
            bar.ValueChanged += (s, e) =>
            {
                label.Text = text + ": " + fmt(bar.Value);
                if (_syncing) return;
                BeginEdit("slider:" + text);
                set(bar.Value);
                Changed();
            };
            int normal = text.StartsWith("White point") ? 255 : 0;
            label.DoubleClick += (s, e) => { BeginEdit("reset:" + text + DateTime.Now.Ticks); set(Math.Max(min, Math.Min(max, normal))); Changed(); Sync(); };
            _syncs.Add(() => { bar.Value = Math.Max(min, Math.Min(max, get())); label.Text = text + ": " + fmt(bar.Value); });
            f.Controls.Add(label); f.Controls.Add(bar);
        }

        void Check(FlowLayoutPanel f, string text, Func<bool> get, Action<bool> set)
        {
            var c = new CheckBox { Text = text, Width = RowW, Height = 24, Margin = new Padding(0, 4, 0, 0) };
            c.CheckedChanged += (s, e) => { if (_syncing) return; BeginEdit("check" + DateTime.Now.Ticks); set(c.Checked); Changed(); };
            _syncs.Add(() => c.Checked = get());
            f.Controls.Add(c);
        }

        // ---------- changes ----------

        void BeginEdit(string key)
        {
            var now = DateTime.Now;
            if (key != _lastKey || (now - _lastAt).TotalSeconds > 1.5)
            {
                _undo.Add(Edit.Clone());
                if (_undo.Count > 100) _undo.RemoveAt(0);
            }
            _lastKey = key; _lastAt = now;
        }

        void Change(string key, Action<PhotoEdit> a)
        {
            BeginEdit(key + DateTime.Now.Ticks);
            a(Edit);
            if (_view.CropMode) _view.Crop = new RectangleF(Edit.CropX, Edit.CropY, Edit.CropW, Edit.CropH);
            Changed();
            Sync();
        }

        void Changed() { _redraw.Stop(); _redraw.Start(); }

        void UndoEdit()
        {
            if (_undo.Count == 0) return;
            Edit = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            _lastKey = null;
            if (_view.CropMode) _view.Crop = new RectangleF(Edit.CropX, Edit.CropY, Edit.CropW, Edit.CropH);
            Sync();
            ShowPicture();
        }

        void Sync()
        {
            _syncing = true;
            try { foreach (var s in _syncs) { try { s(); } catch { } } }
            finally { _syncing = false; }
        }

        void ShowPicture()
        {
            Bitmap b;
            if (_before) b = ImageOps.Geometry(_photo.Preview, Edit, !_view.CropMode);      // same framing, no light or colour changes
            else if (_view.CropMode)
            {
                b = ImageOps.Geometry(_photo.Preview, Edit, false);
                if (Edit.HasColor) ImageOps.ApplyColor(b, Edit);
            }
            else b = ImageOps.Apply(_photo.Preview, Edit);
            var old = _shown;
            _shown = b;
            _view.Picture = b;
            if (old != null) old.Dispose();
            _hist.Data = ImageOps.Measure(b);
            _hist.Invalidate();
            var size = _photo.EditedSize(Edit);
            var lines = new List<string> { _photo.Name, size.Width + " × " + size.Height + " px" + (Edit.HasCrop || Edit.Turns % 2 == 1 ? "   (photo: " + _photo.Width + " × " + _photo.Height + ")" : "") };
            lines.AddRange(_photo.Details);
            var h = _hist.Data;
            if (h.Total > 0)
            {
                double dark = 100.0 * h.ClippedDark / h.Total, bright = 100.0 * h.ClippedBright / h.Total;
                if (bright >= 0.5) lines.Add("Pure white (lost detail): " + bright.ToString("0.#") + "% of the photo");
                if (dark >= 0.5) lines.Add("Pure black (lost detail): " + dark.ToString("0.#") + "% of the photo");
            }
            _info.Text = string.Join("\n", lines.Take(5));
        }

        // ---------- crop ----------

        static readonly Tuple<string, float>[] Aspects =
        {
            Tuple.Create("Free", 0f),
            Tuple.Create("Same shape as the photo", -1f),
            Tuple.Create("Square 1:1 (Instagram)", 1f),
            Tuple.Create("Portrait 4:5 (Instagram post)", 4f / 5f),
            Tuple.Create("Story 9:16 (Instagram, WhatsApp)", 9f / 16f),
            Tuple.Create("Wide 16:9 (YouTube, screens)", 16f / 9f),
            Tuple.Create("Facebook link 1.91:1", 1.91f),
            Tuple.Create("Camera 3:2", 3f / 2f),
            Tuple.Create("Camera upright 2:3", 2f / 3f),
            Tuple.Create("4:3", 4f / 3f),
            Tuple.Create("Upright 3:4", 3f / 4f),
        };

        float AspectValue()
        {
            float a = Aspects[Math.Max(0, _aspect.SelectedIndex)].Item2;
            if (a < 0)
            {
                var t = Edit.Turns % 2 == 0 ? new SizeF(_photo.Width, _photo.Height) : new SizeF(_photo.Height, _photo.Width);
                a = t.Width / t.Height;
            }
            return a;
        }

        void ToggleCrop()
        {
            if (_view.CropMode) { EndCrop(); return; }
            BeginEdit("crop" + DateTime.Now.Ticks);
            _view.Aspect = AspectValue();
            _view.Crop = new RectangleF(Edit.CropX, Edit.CropY, Edit.CropW, Edit.CropH);
            _view.CropMode = true;
            FitCropToAspect();
            _cropBtn.Text = "Done cropping";
            _cropBtn.BackColor = Color.FromArgb(225, 238, 252);
            ShowPicture();
            _view.SetZoom(0);
        }

        void EndCrop()
        {
            if (!_view.CropMode) return;
            _view.CropMode = false;
            _cropBtn.Text = "Crop…";
            _cropBtn.BackColor = SystemColors.Control;
            ShowPicture();
            _view.SetZoom(0);
        }

        /// <summary>The biggest box of the chosen shape that fits in the current crop, kept in its middle.</summary>
        void FitCropToAspect()
        {
            if (!_view.CropMode || _view.Aspect <= 0) return;
            var t = _photo.EditedSize(new PhotoEdit { Turns = Edit.Turns });
            FitWith(t.Width, t.Height);
        }

        void FitWith(float iw, float ih)
        {
            var r = _view.Crop;
            float a = _view.Aspect;
            float pw = r.Width * iw, ph = r.Height * ih;
            if (pw / ph > a) pw = ph * a; else ph = pw / a;
            float nw = pw / iw, nh = ph / ih;
            var nr = new RectangleF(r.X + (r.Width - nw) / 2, r.Y + (r.Height - nh) / 2, nw, nh);
            _view.Crop = nr;
            Edit.CropX = nr.X; Edit.CropY = nr.Y; Edit.CropW = nr.Width; Edit.CropH = nr.Height;
            _view.Invalidate();
        }

        // ---------- saving ----------

        void SaveAs()
        {
            string dir = AppData.Get("saveDir");
            if (!Directory.Exists(dir)) dir = Path.GetDirectoryName(_photo.Source ?? "") ?? "";
            if (!Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            using (var d = new SaveFileDialog
            {
                Title = "Save the edited photo",
                Filter = "JPG picture (smaller, for sharing)|*.jpg|PNG picture (no quality loss)|*.png",
                FilterIndex = AppData.Get("saveExt", ".jpg") == ".png" ? 2 : 1,
                InitialDirectory = dir,
                FileName = Path.GetFileNameWithoutExtension(_photo.Name) + " edited",
                AddExtension = true, OverwritePrompt = true
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string path = d.FileName;
                if (string.IsNullOrEmpty(Path.GetExtension(path))) path += d.FilterIndex == 2 ? ".png" : ".jpg";
                Cursor = Cursors.WaitCursor;
                try
                {
                    EndCrop();
                    using (var full = _photo.FullEdited(Edit))
                    using (var flat = Flatten(full))
                        Renderer.SaveBitmap(flat, path, _jpegQuality);
                    AppData.Set("saveDir", Path.GetDirectoryName(path));
                    AppData.Set("saveExt", Path.GetExtension(path).ToLowerInvariant());
                    MessageBox.Show(this, "Saved:\n" + path, "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    Log.Write("Saving the edited photo failed", ex);
                    MessageBox.Show(this, "The photo could not be saved:\n" + ex.Message, "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally { Cursor = Cursors.Default; }
            }
        }

        public static Bitmap Flatten(Bitmap b)
        {
            var o = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb);
            o.SetResolution(300, 300);
            using (var g = Graphics.FromImage(o)) { g.Clear(Color.White); g.DrawImage(b, 0, 0, b.Width, b.Height); }
            return o;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Z)) { UndoEdit(); return true; }
            if (keyData == (Keys.Control | Keys.S)) { SaveAs(); return true; }
            if (keyData == Keys.Enter && _view.CropMode) { EndCrop(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // used by the self-test
        public Bitmap Shown { get { return _shown; } }
    }

    /// <summary>Shows the edited photo, with zoom, and the crop box while cropping.</summary>
    sealed class EditorView : Control
    {
        Bitmap _pic;
        public Bitmap Picture { get { return _pic; } set { _pic = value; Invalidate(); } }
        public bool CropMode;
        public RectangleF Crop = new RectangleF(0, 0, 1, 1);
        public float Aspect;            // width / height in pixels, 0 = any shape
        public event Action CropChanged;
        public event Action<Color?> PixelHover;

        float _zoom;                    // 0 = fit the window; otherwise screen pixels per picture pixel
        PointF _pan;
        Point _down; PointF _panAtDown; RectangleF _cropAtDown; int _grab = -1; bool _dragging;

        public EditorView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(38, 40, 44);
        }

        public void SetZoom(float z) { _zoom = z; _pan = PointF.Empty; Invalidate(); }

        public void ZoomBy(float k)
        {
            if (_pic == null) return;
            float cur = ViewScale();
            _zoom = Math.Max(0.05f, Math.Min(16f, cur * k));
            Invalidate();
        }

        float FitScale()
        {
            if (_pic == null) return 1;
            return Math.Min((Width - 40f) / _pic.Width, (Height - 40f) / _pic.Height);
        }

        float ViewScale() { return _zoom <= 0 ? FitScale() : _zoom; }

        RectangleF ImageRect()
        {
            if (_pic == null) return RectangleF.Empty;
            float s = ViewScale();
            float w = _pic.Width * s, h = _pic.Height * s;
            return new RectangleF((Width - w) / 2 + _pan.X, (Height - h) / 2 + _pan.Y, w, h);
        }

        RectangleF CropRect()
        {
            var ir = ImageRect();
            return new RectangleF(ir.X + Crop.X * ir.Width, ir.Y + Crop.Y * ir.Height, Crop.Width * ir.Width, Crop.Height * ir.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (_pic == null) return;
            var ir = ImageRect();
            float s = ViewScale();
            g.InterpolationMode = s >= 2 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(_pic, ir);
            if (!CropMode) return;

            var cr = CropRect();
            using (var dim = new Region(ir))
            {
                dim.Exclude(cr);
                using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillRegion(b, dim);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var thin = new Pen(Color.FromArgb(120, 255, 255, 255), 1f))
            {
                for (int i = 1; i <= 2; i++)
                {
                    g.DrawLine(thin, cr.X + cr.Width * i / 3, cr.Y, cr.X + cr.Width * i / 3, cr.Bottom);
                    g.DrawLine(thin, cr.X, cr.Y + cr.Height * i / 3, cr.Right, cr.Y + cr.Height * i / 3);
                }
            }
            using (var pen = new Pen(Color.White, 2f)) g.DrawRectangle(pen, cr.X, cr.Y, cr.Width, cr.Height);
            using (var hb = new SolidBrush(Color.White))
                foreach (var p in Handles(cr)) g.FillRectangle(hb, p.X - 6, p.Y - 6, 12, 12);
            using (var f = new Font("Segoe UI", 9f))
            using (var tb = new SolidBrush(Color.White))
                g.DrawString("Drag the corners or the middle. Enter or \"Done cropping\" when it looks right.", f, tb, 10, 8);
        }

        static PointF[] Handles(RectangleF r)
        {
            return new[]
            {
                new PointF(r.X, r.Y), new PointF(r.Right, r.Y), new PointF(r.Right, r.Bottom), new PointF(r.X, r.Bottom),   // corners 0..3
                new PointF(r.X + r.Width / 2, r.Y), new PointF(r.Right, r.Y + r.Height / 2), new PointF(r.X + r.Width / 2, r.Bottom), new PointF(r.X, r.Y + r.Height / 2) // edges 4..7
            };
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left || _pic == null) return;
            _down = e.Location; _panAtDown = _pan; _cropAtDown = Crop; _dragging = true;
            _grab = -1;
            if (CropMode)
            {
                var hs = Handles(CropRect());
                for (int i = 0; i < hs.Length; i++)
                {
                    if (i >= 4 && Aspect > 0) break;
                    if (Math.Abs(hs[i].X - e.X) <= 10 && Math.Abs(hs[i].Y - e.Y) <= 10) { _grab = i; break; }
                }
                if (_grab < 0) _grab = CropRect().Contains(e.Location) ? 8 : 9;   // 8 move, 9 draw a new box
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_pic == null) return;
            var ir = ImageRect();
            float nx = (e.X - ir.X) / ir.Width, ny = (e.Y - ir.Y) / ir.Height;
            if (PixelHover != null)
            {
                if (nx >= 0 && ny >= 0 && nx < 1 && ny < 1)
                {
                    try { PixelHover(_pic.GetPixel((int)(nx * _pic.Width), (int)(ny * _pic.Height))); } catch { PixelHover(null); }
                }
                else PixelHover(null);
            }

            if (CropMode)
            {
                if (!_dragging)
                {
                    var hs = Handles(CropRect());
                    int over = -1;
                    for (int i = 0; i < hs.Length; i++) { if (i >= 4 && Aspect > 0) break; if (Math.Abs(hs[i].X - e.X) <= 10 && Math.Abs(hs[i].Y - e.Y) <= 10) { over = i; break; } }
                    Cursor = over == 0 || over == 2 ? Cursors.SizeNWSE : over == 1 || over == 3 ? Cursors.SizeNESW : over == 4 || over == 6 ? Cursors.SizeNS : over == 5 || over == 7 ? Cursors.SizeWE
                           : CropRect().Contains(e.Location) ? Cursors.SizeAll : Cursors.Cross;
                    return;
                }
                nx = Math.Max(0, Math.Min(1, nx)); ny = Math.Max(0, Math.Min(1, ny));
                var r = _cropAtDown;
                if (_grab == 8)
                {
                    float dx = (e.X - _down.X) / ir.Width, dy = (e.Y - _down.Y) / ir.Height;
                    r.X = Math.Max(0, Math.Min(1 - r.Width, r.X + dx));
                    r.Y = Math.Max(0, Math.Min(1 - r.Height, r.Y + dy));
                }
                else if (_grab >= 4 && _grab <= 7)
                {
                    float l = r.X, t = r.Y, rr = r.Right, b = r.Bottom;
                    if (_grab == 4) t = Math.Min(ny, b - 0.02f);
                    if (_grab == 6) b = Math.Max(ny, t + 0.02f);
                    if (_grab == 7) l = Math.Min(nx, rr - 0.02f);
                    if (_grab == 5) rr = Math.Max(nx, l + 0.02f);
                    r = RectangleF.FromLTRB(l, t, rr, b);
                }
                else
                {
                    // corner or new box: from the fixed point to the mouse
                    PointF anchor;
                    if (_grab == 9) anchor = new PointF(Math.Max(0, Math.Min(1, (_down.X - ir.X) / ir.Width)), Math.Max(0, Math.Min(1, (_down.Y - ir.Y) / ir.Height)));
                    else
                    {
                        var c = new[] { new PointF(r.Right, r.Bottom), new PointF(r.X, r.Bottom), new PointF(r.X, r.Y), new PointF(r.Right, r.Y) };
                        anchor = c[_grab];
                    }
                    float w = Math.Abs(nx - anchor.X), h = Math.Abs(ny - anchor.Y);
                    if (Aspect > 0)
                    {
                        // keep the shape: in pixels w*pw / (h*ph) = Aspect
                        float pw = w * _pic.Width, ph = h * _pic.Height;
                        if (pw / Math.Max(1e-6f, ph) > Aspect) ph = pw / Aspect; else pw = ph * Aspect;
                        w = pw / _pic.Width; h = ph / _pic.Height;
                        float maxW = nx >= anchor.X ? 1 - anchor.X : anchor.X, maxH = ny >= anchor.Y ? 1 - anchor.Y : anchor.Y;
                        float k = Math.Min(1, Math.Min(maxW / Math.Max(1e-6f, w), maxH / Math.Max(1e-6f, h)));
                        w *= k; h *= k;
                    }
                    float x0 = nx >= anchor.X ? anchor.X : anchor.X - w, y0 = ny >= anchor.Y ? anchor.Y : anchor.Y - h;
                    if (w < 0.02f || h < 0.02f) return;
                    r = new RectangleF(x0, y0, w, h);
                }
                Crop = r;
                if (CropChanged != null) CropChanged();
                Invalidate();
                return;
            }

            if (_dragging && _zoom > 0)
            {
                _pan = new PointF(_panAtDown.X + e.X - _down.X, _panAtDown.Y + e.Y - _down.Y);
                Invalidate();
            }
            Cursor = _zoom > 0 && ViewScale() > FitScale() ? Cursors.SizeAll : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _dragging = false; _grab = -1; }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_pic == null) return;
            var before = ImageRect();
            float s0 = ViewScale();
            float s1 = Math.Max(0.05f, Math.Min(16f, s0 * (e.Delta > 0 ? 1.15f : 1 / 1.15f)));
            // keep the point under the mouse in place
            float fx = (e.X - before.X) / before.Width, fy = (e.Y - before.Y) / before.Height;
            _zoom = s1;
            float w = _pic.Width * s1, h = _pic.Height * s1;
            float baseX = (Width - w) / 2, baseY = (Height - h) / 2;
            _pan = new PointF(e.X - fx * w - baseX, e.Y - fy * h - baseY);
            Invalidate();
        }
    }

    /// <summary>Red, green, blue and light, from dark (left) to bright (right).</summary>
    sealed class HistogramView : Control
    {
        public Histogram Data;

        public HistogramView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.FromArgb(32, 34, 38));
            if (Data == null || Data.Total == 0) return;
            int max = 1;
            for (int i = 2; i < 254; i++) max = Math.Max(max, Math.Max(Data.L[i], Math.Max(Data.R[i], Math.Max(Data.G[i], Data.B[i]))));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = Width - 2, h = Height - 4;
            Action<int[], Color> draw = (arr, col) =>
            {
                using (var path = new GraphicsPath())
                {
                    var pts = new List<PointF> { new PointF(1, h + 2) };
                    for (int i = 0; i < 256; i++)
                    {
                        float v = Math.Min(1f, (float)Math.Sqrt(arr[i] / (double)max) * 0.95f);
                        pts.Add(new PointF(1 + i * w / 255f, h + 2 - v * h));
                    }
                    pts.Add(new PointF(1 + w, h + 2));
                    path.AddPolygon(pts.ToArray());
                    using (var b = new SolidBrush(col)) g.FillPath(b, path);
                }
            };
            draw(Data.L, Color.FromArgb(90, 220, 220, 220));
            draw(Data.R, Color.FromArgb(80, 255, 60, 60));
            draw(Data.G, Color.FromArgb(80, 60, 220, 80));
            draw(Data.B, Color.FromArgb(80, 70, 120, 255));
            using (var p = new Pen(Color.FromArgb(70, 255, 255, 255)))
                for (int i = 1; i < 4; i++) g.DrawLine(p, 1 + w * i / 4, 0, 1 + w * i / 4, Height);
        }
    }
}
