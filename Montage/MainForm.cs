using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabMontage
{
    public sealed partial class MainForm : Form
    {
        public const int MaxPhotos = 12;

        Document _doc = Document.Of(new Project());
        int _page;
        Project _p { get { return _doc.Pages[Math.Max(0, Math.Min(_page, _doc.Pages.Count - 1))]; } }
        readonly MontageView _view = new MontageView();
        sealed class Snapshot { public Document Doc; public int Page; }
        readonly List<Snapshot> _undo = new List<Snapshot>(), _redo = new List<Snapshot>();
        Snapshot Snap() { return new Snapshot { Doc = _doc.Clone(), Page = _page }; }
        string _lastChangeKey; DateTime _lastChangeAt;
        readonly List<Action> _syncs = new List<Action>();
        bool _syncing;
        readonly string[] _startFiles;

        readonly FlowLayoutPanel _layoutsPanel = new FlowLayoutPanel();
        readonly Button[] _countButtons = new Button[MaxPhotos];
        readonly ToolStripButton _undoBtn, _redoBtn, _updateBtn;
        readonly ToolStripStatusLabel _status = new ToolStripStatusLabel(), _sizeInfo = new ToolStripStatusLabel();
        readonly Timer _saveStyleTimer = new Timer { Interval = 1200 };
        Control _selectedBox;
        string _lastSaved;

        // project file, draft and autosave
        string _filePath, _draftPath;
        bool _dirty, _closing;
        DateTime _dirtySince, _changedAt;
        readonly Timer _autoTimer = new Timer { Interval = 1500 };
        System.Threading.Tasks.Task _saveTask;
        DateTime _savedAt;
        ToolStripDropDownButton _openBtn;

        static readonly Color PanelBack = Color.FromArgb(246, 247, 249);
        static readonly Color HeadColor = Color.FromArgb(90, 96, 110);

        public MainForm(string[] files)
        {
            _startFiles = files ?? new string[0];
            Text = "Elhattab Montage";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1400, 900);
            MinimumSize = new Size(1050, 680);
            KeyPreview = true;
            AllowDrop = true;
            try { using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")) if (s != null) Icon = new Icon(s); } catch { }

            _p.Style = AppData.LoadStyle();
            _p.Style.PadTop = _p.Style.PadBottom = 0;
            for (int i = 0; i < 4; i++) _p.Slots.Add(new Slot());
            _p.LayoutKey = Layouts.For(4)[0].Key;

            // ---- toolbar ----
            var tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 4, 8, 4), ImageScalingSize = new Size(20, 20), RenderMode = ToolStripRenderMode.System };
            tools.Items.Add(Btn("New", "Start a new montage (Ctrl+N). The one on screen stays saved.", (s, e) => NewProject()));
            _openBtn = new ToolStripDropDownButton("Open") { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "Open a project, a recent one or a draft", Padding = new Padding(6, 2, 6, 2) };
            _openBtn.DropDownOpening += (s, e) => FillOpenMenu();
            _openBtn.DropDownItems.Add("…");
            tools.Items.Add(_openBtn);
            tools.Items.Add(Btn("Save project", "Save the montage as a project you can open and change later (Ctrl+S)", (s, e) => SaveProject(false)));
            tools.Items.Add(Btn("Save as…", "Save the project under a new name (Ctrl+Shift+S)", (s, e) => SaveProject(true)));
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add(Btn("Add photos", "Choose photos to put in the montage, RAW files too (Ctrl+O)", (s, e) => ChoosePhotos(-1)));
            tools.Items.Add(Btn("Edit photo", "Open the photo editor: light, colour, crop, RAW (E). With no photo picked, choose any photo to edit.", (s, e) => EditPhoto(_view.Selected)));
            tools.Items.Add(Btn("Start again", "Remove all photos", (s, e) => ClearAll()));
            tools.Items.Add(new ToolStripSeparator());
            _undoBtn = Btn("Undo", "Undo (Ctrl+Z)", (s, e) => Undo());
            _redoBtn = Btn("Redo", "Redo (Ctrl+Y)", (s, e) => Redo());
            tools.Items.Add(_undoBtn); tools.Items.Add(_redoBtn);
            tools.Items.Add(new ToolStripSeparator());
            var saveBtn = Btn("Save picture…", "Save the montage as a JPG or PNG picture (Ctrl+E)", (s, e) => SavePicture());
            saveBtn.Font = new Font(Font, FontStyle.Bold);
            tools.Items.Add(saveBtn);
            tools.Items.Add(Btn("Several sizes…", "Save the montage in several social media sizes at once", (s, e) => SaveSeveral()));
            tools.Items.Add(Btn("Copy", "Copy the montage, to paste it in WhatsApp, Word or Facebook (Ctrl+C)", (s, e) => CopyPicture()));
            _updateBtn = Btn("Update ready: restart", "A new version is downloaded. Click to restart into it.", (s, e) => ApplyUpdate());
            _updateBtn.Alignment = ToolStripItemAlignment.Right;
            _updateBtn.ForeColor = Color.FromArgb(0, 120, 60);
            _updateBtn.Font = new Font(Font, FontStyle.Bold);
            _updateBtn.Visible = false;
            tools.Items.Add(_updateBtn);
            tools.Items.Add(new ToolStripLabel("Version " + Updater.CurrentText) { Alignment = ToolStripItemAlignment.Right, ForeColor = Color.Gray });

            // ---- status bar ----
            var statusBar = new StatusStrip { SizingGrip = true };
            _status.Spring = true; _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.IsLink = false;
            _status.Click += (s, e) => { if (_lastSaved != null && File.Exists(_lastSaved)) Process.Start("explorer.exe", "/select,\"" + _lastSaved + "\""); };
            statusBar.Items.Add(_status); statusBar.Items.Add(_sizeInfo);
            Hint();

            // ---- left: tabs (layout, templates, text, elements, layers, background) ----
            var left = BuildLeft();

            // ---- right: settings ----
            var right = new Panel { Dock = DockStyle.Right, Width = 322, BackColor = PanelBack, AutoScroll = true, Padding = new Padding(0, 0, 0, 0) };
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 10, 12, 20), Location = new Point(0, 0) };
            _pageFlow = flow;
            _itemFlow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 10, 12, 20), Location = new Point(0, 0), Visible = false };
            right.Controls.Add(flow);
            right.Controls.Add(_itemFlow);
            _rightPanel = right;
            BuildSettings(flow);
            BuildItemPanel(_itemFlow);

            // ---- middle ----
            _view.Dock = DockStyle.Fill;
            _view.Project = _p;
            _view.EmptyCellClicked += i => ChoosePhotos(i);
            _view.CellDoubleClicked += i => EditPhoto(i);
            _view.SelectionChanged += i => SyncControls();
            _view.BeforeChange += key => BeginChange(key);
            _view.Changed += () => AfterChange(false);
            _view.SwapRequested += (a, b) => Swap(a, b);
            _view.MenuRequested += (i, pt) => ShowCellMenu(i, pt);
            _view.FilesDropped += (i, files) => AddPhotos(files, i);
            _view.ItemSelectionChanged += () => SyncControls();
            _view.ItemMenuRequested += (i, pt) => ShowItemMenu(i, pt);
            _view.PageMenuRequested += pt => ShowPageMenu(pt);
            _view.ItemDoubleClicked += i => ItemDoubleClick(i);

            Controls.Add(_view);
            Controls.Add(BuildPagesBar());
            Controls.Add(right);
            Controls.Add(left);
            Controls.Add(tools);
            Controls.Add(statusBar);

            DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) => { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null) AddPhotos(f, -1); };

            _saveStyleTimer.Tick += (s, e) => { _saveStyleTimer.Stop(); AppData.SaveStyle(_p.Style); };
            _autoTimer.Tick += (s, e) => AutoSaveTick();
            if (MyWatermarkOnNew) UseMyWatermark(_p.Style);
            RebuildLayouts();
            SyncControls();
            UpdateTitle();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var project = _startFiles.FirstOrDefault(x => string.Equals(Path.GetExtension(x), ProjectFile.Ext, StringComparison.OrdinalIgnoreCase) && File.Exists(x));
            var photos = _startFiles.Where(x => !string.Equals(Path.GetExtension(x), ProjectFile.Ext, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (project != null) OpenProject(project);
            else if (photos.Length > 0) AddPhotos(photos, -1);
            else if (!Program.Testing)
            {
                // carry on with the montage that was open last time
                var last = AppData.Get("lastOpen");
                if (!string.IsNullOrEmpty(last) && File.Exists(last)) OpenProject(last, true);
            }
            if (!Program.Testing)
            {
                _autoTimer.Start();
                System.Threading.Tasks.Task.Run(() => Drafts.TidyPhotoCache());
                FileTypes.Register();
            }
            CheckUpdateLater();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _closing = true;
            _autoTimer.Stop();
            _saveStyleTimer.Stop();
            AppData.SaveStyle(_p.Style);
            FlushSave();
            AppData.Set("lastOpen", HasPhotos ? (_filePath ?? _draftPath ?? "") : "");
            base.OnFormClosing(e);
        }

        // ================= small builders =================

        static ToolStripButton Btn(string text, string tip, EventHandler click)
        {
            var b = new ToolStripButton(text) { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = tip, Padding = new Padding(6, 2, 6, 2) };
            b.Click += click;
            return b;
        }

        Label Head(string text)
        {
            return new Label { Text = text.ToUpperInvariant(), Dock = DockStyle.Top, Height = 26, ForeColor = HeadColor, Font = new Font("Segoe UI Semibold", 8.5f), TextAlign = ContentAlignment.BottomLeft };
        }

        const int RowW = 274;

        Label SectionHead(FlowLayoutPanel f, string text)
        {
            var l = new Label { Text = text.ToUpperInvariant(), Width = RowW, Height = 30, ForeColor = HeadColor, Font = new Font("Segoe UI Semibold", 8.5f), TextAlign = ContentAlignment.BottomLeft, Margin = new Padding(0, 6, 0, 2) };
            f.Controls.Add(l);
            return l;
        }

        void Slider(FlowLayoutPanel f, string text, int min, int max, Func<int> get, Action<int> set, Func<int, string> show = null)
        {
            var label = new Label { Width = RowW, Height = 18, Margin = new Padding(0, 4, 0, 0) };
            var bar = new TrackBar { Minimum = min, Maximum = max, TickStyle = TickStyle.None, Width = RowW, Height = 30, Margin = new Padding(0), SmallChange = 1, LargeChange = Math.Max(1, (max - min) / 10), AutoSize = false };
            Func<int, string> fmt = show ?? (v => v.ToString());
            bar.ValueChanged += (s, e) =>
            {
                label.Text = text + ": " + fmt(bar.Value);
                if (_syncing) return;
                BeginChange("slider:" + text);
                set(bar.Value);
                AfterChange(true);
            };
            _syncs.Add(() => { bar.Value = Math.Max(min, Math.Min(max, get())); label.Text = text + ": " + fmt(bar.Value); });
            f.Controls.Add(label); f.Controls.Add(bar);
        }

        CheckBox Check(FlowLayoutPanel f, string text, Func<bool> get, Action<bool> set)
        {
            var c = new CheckBox { Text = text, Width = RowW, Height = 24, Margin = new Padding(0, 2, 0, 0) };
            c.CheckedChanged += (s, e) => { if (_syncing) return; BeginChange("check:" + text + DateTime.Now.Ticks); set(c.Checked); AfterChange(true); };
            _syncs.Add(() => c.Checked = get());
            f.Controls.Add(c);
            return c;
        }

        ComboBox Combo(FlowLayoutPanel f, string text, string[] items, Func<int> get, Action<int> set)
        {
            if (text != null) f.Controls.Add(new Label { Text = text, Width = RowW, Height = 18, Margin = new Padding(0, 4, 0, 0) });
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = RowW, Margin = new Padding(0, 2, 0, 2) };
            c.Items.AddRange(items);
            c.SelectedIndexChanged += (s, e) => { if (_syncing || c.SelectedIndex < 0) return; BeginChange("combo:" + text + DateTime.Now.Ticks); set(c.SelectedIndex); AfterChange(true); };
            _syncs.Add(() => { int i = get(); c.SelectedIndex = i >= 0 && i < c.Items.Count ? i : -1; });
            f.Controls.Add(c);
            return c;
        }

        TextBox TextRow(FlowLayoutPanel f, string text, bool multi, Func<string> get, Action<string> set)
        {
            if (text != null) f.Controls.Add(new Label { Text = text, Width = RowW, Height = 18, Margin = new Padding(0, 4, 0, 0) });
            var t = new TextBox { Width = RowW, Multiline = multi, Height = multi ? 46 : 24, Margin = new Padding(0, 2, 0, 2), AcceptsReturn = multi, ScrollBars = multi ? ScrollBars.Vertical : ScrollBars.None };
            t.TextChanged += (s, e) => { if (_syncing) return; BeginChange("text:" + text); set(t.Text); AfterChange(true); };
            _syncs.Add(() => { if (t.Text != get()) t.Text = get(); });
            f.Controls.Add(t);
            return t;
        }

        void ColorRow(FlowLayoutPanel f, string text, Func<int> get, Action<int> set, Color[] swatches)
        {
            f.Controls.Add(new Label { Text = text, Width = RowW, Height = 18, Margin = new Padding(0, 4, 0, 0) });
            var row = new FlowLayoutPanel { Width = RowW, Height = 32, Margin = new Padding(0, 2, 0, 2), WrapContents = false };
            var pick = new Button { Width = 40, Height = 26, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 1, 8, 0), Cursor = Cursors.Hand };
            new ToolTip().SetToolTip(pick, "Choose any colour");
            pick.Click += (s, e) =>
            {
                using (var d = new ColorDialog { Color = Color.FromArgb(get()), FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK) { BeginChange("color:" + text + DateTime.Now.Ticks); set(d.Color.ToArgb()); AfterChange(true); }
            };
            row.Controls.Add(pick);
            foreach (var c in swatches)
            {
                var cc = c;
                var sw = new Button { Width = 24, Height = 24, FlatStyle = FlatStyle.Flat, BackColor = c, Margin = new Padding(2, 2, 2, 0), Cursor = Cursors.Hand };
                sw.FlatAppearance.BorderColor = Color.FromArgb(170, 170, 170);
                sw.Click += (s, e) => { BeginChange("color:" + text + DateTime.Now.Ticks); set(cc.ToArgb()); AfterChange(true); };
                row.Controls.Add(sw);
            }
            _syncs.Add(() => pick.BackColor = Color.FromArgb(get()));
            f.Controls.Add(row);
        }

        FlowLayoutPanel ButtonRow(FlowLayoutPanel f, params Tuple<string, Action>[] buttons)
        {
            var row = new FlowLayoutPanel { Width = RowW, MaximumSize = new Size(RowW, 0), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 2, 0, 2), WrapContents = true };
            foreach (var b in buttons)
            {
                var act = b.Item2;
                var btn = new Button { Text = b.Item1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(0, 28), Padding = new Padding(4, 0, 4, 0), Margin = new Padding(0, 0, 5, 5), Cursor = Cursors.Hand };
                btn.Click += (s, e) => act();
                row.Controls.Add(btn);
            }
            f.Controls.Add(row);
            return row;
        }

        static Tuple<string, Action> B(string t, Action a) { return Tuple.Create(t, a); }

        // ================= settings panel =================

        public static readonly Tuple<string, int, int>[] Sizes =
        {
            Tuple.Create("Instagram · square post", 1080, 1080),
            Tuple.Create("Instagram · portrait post 4:5", 1080, 1350),
            Tuple.Create("Instagram · story or reel 9:16", 1080, 1920),
            Tuple.Create("Instagram · landscape post", 1080, 566),
            Tuple.Create("Facebook · square post", 1200, 1200),
            Tuple.Create("Facebook · portrait post 4:5", 1080, 1350),
            Tuple.Create("Facebook · wide post / link", 1200, 630),
            Tuple.Create("Facebook · story 9:16", 1080, 1920),
            Tuple.Create("Facebook · cover photo", 1640, 624),
            Tuple.Create("WhatsApp · status 9:16", 1080, 1920),
            Tuple.Create("YouTube · thumbnail 16:9", 1280, 720),
            Tuple.Create("X (Twitter) · post 16:9", 1600, 900),
            Tuple.Create("LinkedIn · post", 1200, 627),
            Tuple.Create("High quality · square 2048", 2048, 2048),
            Tuple.Create("High quality · portrait 4:5", 1638, 2048),
            Tuple.Create("High quality · story 9:16", 1152, 2048),
            Tuple.Create("High quality · wide 16:9", 2560, 1440),
            Tuple.Create("High quality · 4:3", 2400, 1800),
            Tuple.Create("High quality · 3:2 (camera shape)", 2400, 1600),
            Tuple.Create("Print · A4 upright, 300 dpi", 2480, 3508),
            Tuple.Create("Print · A4 sideways, 300 dpi", 3508, 2480),
            Tuple.Create("Own size", 0, 0),
        };

        NumericUpDown _wBox, _hBox;
        ComboBox _sizeCombo;

        void BuildSettings(FlowLayoutPanel f)
        {
            Style S() { return _p.Style; }

            // selected photo
            SectionHead(f, "Selected photo");
            var selBox = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
            _selectedBox = selBox;
            var none = new Label { Text = "Click a photo in the picture to change it here.", Width = RowW, Height = 34, ForeColor = Color.Gray, Margin = new Padding(0, 2, 0, 2), Name = "none" };
            selBox.Controls.Add(none);
            var editBtn = new Button { Text = "Edit photo: light, colour, crop…", Width = RowW, Height = 34, Margin = new Padding(0, 2, 0, 4), Font = new Font("Segoe UI Semibold", 9.5f), Cursor = Cursors.Hand };
            editBtn.Click += (s, e) => EditPhoto(_view.Selected);
            selBox.Controls.Add(editBtn);
            var editedNote = new Label { Width = RowW, Height = 18, ForeColor = Color.FromArgb(0, 110, 60), Margin = new Padding(0, 0, 0, 2) };
            _syncs.Add(() => editedNote.Text = Sel() != null && !Sel().Edit.IsEmpty ? "This photo has edits (they never change the original file)." : "");
            selBox.Controls.Add(editedNote);
            TextRow(selBox, "Label on the photo", false, () => Sel() != null ? Sel().Label : "", v => { if (Sel() != null) Sel().Label = v; });
            ButtonRow(selBox, B("Before", () => SetLabel("Before")), B("During", () => SetLabel("During")), B("After", () => SetLabel("After")), B("قبل", () => SetLabel("قبل")), B("بعد", () => SetLabel("بعد")));
            ButtonRow(selBox, B("Turn ⟳", () => SelAct(s => s.Turns = (s.Turns + 1) % 4, true)), B("Mirror", () => SelAct(s => s.Flip = !s.Flip, false)),
                              B("Zoom +", () => SelAct(s => s.Zoom = Math.Min(8f, s.Zoom * 1.25f), false)), B("Zoom −", () => SelAct(s => s.Zoom = Math.Max(0.3f, s.Zoom / 1.25f), false)));
            ButtonRow(selBox, B("Reset", () => SelAct(s => { s.ResetCrop(); s.Turns = 0; s.Flip = false; }, false)), B("Change photo…", () => { if (_view.Selected >= 0) ChoosePhotos(_view.Selected, true); }), B("Remove", () => RemoveSelected()));
            Check(selBox, "Show the whole photo (no cropping)", () => Sel() != null && Sel().Fit, v => { if (Sel() != null) { Sel().Fit = v; Sel().ResetCrop(); } });
            f.Controls.Add(selBox);

            // size
            SectionHead(f, "Picture size");
            f.Controls.Add(new Label { Text = "Each photo keeps its place when you change the size; drag or zoom a photo to fix its crop.", Width = RowW, Height = 34, ForeColor = Color.Gray, Margin = new Padding(0, 0, 0, 2) });
            _sizeCombo = Combo(f, null, Sizes.Select(x => x.Item1 + (x.Item2 > 0 ? "  (" + x.Item2 + " × " + x.Item3 + ")" : "")).ToArray(), () =>
            {
                int i = Array.FindIndex(Sizes, x => x.Item1 == S().SizeName && x.Item2 == S().Width && x.Item3 == S().Height);
                if (i < 0) i = Array.FindIndex(Sizes, x => x.Item2 == S().Width && x.Item3 == S().Height);
                return i >= 0 ? i : Sizes.Length - 1;
            }, i =>
            {
                if (Sizes[i].Item2 > 0) { S().Width = Sizes[i].Item2; S().Height = Sizes[i].Item3; }
                S().SizeName = Sizes[i].Item1;
            });
            var whRow = new FlowLayoutPanel { Width = RowW, Height = 32, Margin = new Padding(0, 2, 0, 2), WrapContents = false };
            _wBox = new NumericUpDown { Minimum = 200, Maximum = 12000, Width = 74, Increment = 10 };
            _hBox = new NumericUpDown { Minimum = 200, Maximum = 12000, Width = 74, Increment = 10 };
            var swapWh = new Button { Text = "⟲", Width = 34, Height = 26, Cursor = Cursors.Hand };
            new ToolTip().SetToolTip(swapWh, "Turn the picture: swap width and height");
            whRow.Controls.Add(new Label { Text = "W", Width = 18, Height = 26, TextAlign = ContentAlignment.MiddleLeft });
            whRow.Controls.Add(_wBox);
            whRow.Controls.Add(new Label { Text = "H", Width = 20, Height = 26, TextAlign = ContentAlignment.MiddleRight });
            whRow.Controls.Add(_hBox);
            whRow.Controls.Add(swapWh);
            _wBox.ValueChanged += (s, e) => { if (_syncing) return; BeginChange("w"); S().Width = (int)_wBox.Value; AfterChange(true, true); };
            _hBox.ValueChanged += (s, e) => { if (_syncing) return; BeginChange("h"); S().Height = (int)_hBox.Value; AfterChange(true, true); };
            swapWh.Click += (s, e) => { BeginChange("turn" + DateTime.Now.Ticks); int t = S().Width; S().Width = S().Height; S().Height = t; AfterChange(true, true); };
            _syncs.Add(() => { _wBox.Value = S().Width; _hBox.Value = S().Height; });
            f.Controls.Add(whRow);

            // spacing
            SectionHead(f, "Spacing and colour");
            Slider(f, "Space between photos", 0, 60, () => S().Gap, v => S().Gap = v);
            Slider(f, "Outer border", 0, 80, () => S().Margin, v => S().Margin = v);
            Slider(f, "Rounded corners", 0, 80, () => S().Rounding, v => S().Rounding = v);
            Slider(f, "Space above photos (room for text)", 0, 500, () => S().PadTop, v => S().PadTop = v);
            Slider(f, "Space below photos", 0, 500, () => S().PadBottom, v => S().PadBottom = v);
            ColorRow(f, "Background (more in the Background tab)", () => S().BackColor, v => S().BackColor = v,
                new[] { Color.White, Color.Black, Color.FromArgb(235, 235, 235), Color.FromArgb(24, 44, 74), Color.FromArgb(52, 80, 63), Color.FromArgb(245, 236, 222) });

            // photos
            SectionHead(f, "Photos");
            Check(f, "Number the photos (1, 2, 3…)", () => S().Numbers, v => S().Numbers = v);
            Check(f, "Show whole photos when adding (no cropping)", () => S().FitNewPhotos, v => S().FitNewPhotos = v);
            Slider(f, "Label and number size", 15, 80, () => S().LabelSize, v => S().LabelSize = v);

            // caption
            SectionHead(f, "Title text");
            TextRow(f, null, true, () => S().Caption, v => S().Caption = v);
            Combo(f, "Where", new[] { "No title", "Above the photos", "Under the photos" }, () => (int)S().CaptionPlace, i => S().CaptionPlace = (TextPlace)i);
            Slider(f, "Title size", 20, 110, () => S().CaptionSize, v => S().CaptionSize = v);
            ColorRow(f, "Title colour", () => S().CaptionColor, v => S().CaptionColor = v,
                new[] { Color.FromArgb(30, 30, 30), Color.White, Color.FromArgb(24, 44, 74), Color.FromArgb(0, 128, 128), Color.FromArgb(190, 30, 45) });
            Check(f, "Bold", () => S().CaptionBold, v => S().CaptionBold = v);
            ButtonRow(f, B("Make the title movable", MakeTitleMovable), B("Add a text box", () => AddItem(Item.NewText("Your text", 60))));

            // watermark
            SectionHead(f, "Your watermark");
            TextRow(f, "Name, second line for your handle (for example @name)", true, () => S().Watermark, v => S().Watermark = v);
            var corners = new[] { "Bottom right", "Bottom left", "Top right", "Top left", "Middle" };
            Combo(f, "Name place", corners, () => (int)S().WatermarkCorner, i => S().WatermarkCorner = (Corner)i);
            Slider(f, "Name size", 12, 80, () => S().WatermarkSize, v => S().WatermarkSize = v);
            Slider(f, "Name strength", 10, 100, () => S().WatermarkOpacity, v => S().WatermarkOpacity = v, v => v + "%");
            ColorRow(f, "Name colour", () => S().WatermarkColor, v => S().WatermarkColor = v,
                new[] { Color.White, Color.Black, Color.FromArgb(194, 164, 77), Color.FromArgb(52, 80, 63), Color.FromArgb(24, 44, 74) });
            Check(f, "Thin outline so it shows on any photo", () => S().WatermarkShadow, v => S().WatermarkShadow = v);
            var logoChoices = new[] { "No logo" }.Concat(Renderer.BuiltInLogos.Select(x => x.Item2)).Concat(new[] { "My own picture…" }).ToArray();
            ComboBox logoCombo = null;
            logoCombo = Combo(f, "Logo", logoChoices, () =>
            {
                if (string.IsNullOrEmpty(S().LogoPath)) return 0;
                int i = Array.FindIndex(Renderer.BuiltInLogos, x => x.Item1 == S().LogoPath);
                return i >= 0 ? i + 1 : logoChoices.Length - 1;
            }, i =>
            {
                if (i == 0) S().LogoPath = "";
                else if (i <= Renderer.BuiltInLogos.Length) S().LogoPath = Renderer.BuiltInLogos[i - 1].Item1;
                else BeginInvoke(new Action(ChooseLogo));
            });
            var logoName = new Label { Width = RowW, Height = 18, ForeColor = Color.Gray, Margin = new Padding(0, 2, 0, 0), AutoEllipsis = true };
            f.Controls.Add(logoName);
            _syncs.Add(() => logoName.Text = !string.IsNullOrEmpty(S().LogoPath) && !S().LogoPath.StartsWith("builtin:") ? "Picture: " + Path.GetFileName(S().LogoPath) : "");
            Combo(f, "Logo place", corners, () => (int)S().LogoCorner, i => S().LogoCorner = (Corner)i);
            Slider(f, "Logo size", 40, 400, () => S().LogoSize, v => S().LogoSize = v, v => (v / 10) + "% of width");
            Slider(f, "Logo strength", 10, 100, () => S().LogoOpacity, v => S().LogoOpacity = v, v => v + "%");
            ButtonRow(f, B("Save as my watermark", SaveMyWatermark), B("Put my watermark on", () => { BeginChange("wm" + DateTime.Now.Ticks); if (!UseMyWatermark(S())) Status("No watermark saved yet: set one up here, then press Save as my watermark."); AfterChange(true); }),
                         B("No watermark", () => { BeginChange("wm" + DateTime.Now.Ticks); S().Watermark = ""; S().LogoPath = ""; AfterChange(true); }));
            ButtonRow(f, B("Make name and logo movable", MakeWatermarkMovable), B("Add my watermark as movable items", AddMyWatermarkItems));
            var autoWm = new CheckBox { Text = "Put my watermark on every new montage", Width = RowW, Height = 24, Margin = new Padding(0, 2, 0, 0) };
            autoWm.Checked = MyWatermarkOnNew;
            autoWm.CheckedChanged += (s, e) => AppData.Set("wmOnNew", autoWm.Checked ? "1" : "0");
            f.Controls.Add(autoWm);

            // save
            SectionHead(f, "Saving");
            Slider(f, "JPG quality", 70, 100, () => S().JpegQuality, v => S().JpegQuality = v);
            var save = new Button { Text = "Save picture…", Width = RowW, Height = 40, Margin = new Padding(0, 8, 0, 4), BackColor = Renderer.Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 10.5f), Cursor = Cursors.Hand };
            save.FlatAppearance.BorderSize = 0;
            save.Click += (s, e) => SavePicture();
            f.Controls.Add(save);
            var copy = new Button { Text = "Copy picture (to paste)", Width = RowW, Height = 32, Margin = new Padding(0, 2, 0, 4), Cursor = Cursors.Hand };
            copy.Click += (s, e) => CopyPicture();
            f.Controls.Add(copy);
            var several = new Button { Text = "Save in several sizes…", Width = RowW, Height = 32, Margin = new Padding(0, 2, 0, 4), Cursor = Cursors.Hand };
            several.Click += (s, e) => SaveSeveral();
            f.Controls.Add(several);
        }

        Slot Sel() { int i = _view.Selected; return i >= 0 && i < _p.Slots.Count && _p.Slots[i].Photo != null ? _p.Slots[i] : null; }

        void SelAct(Action<Slot> a, bool resetCrop)
        {
            var s = Sel(); if (s == null) return;
            BeginChange("sel" + DateTime.Now.Ticks);
            a(s);
            if (resetCrop) { s.PanX = s.PanY = 0; }
            AfterChange(false);
        }

        void SetLabel(string text)
        {
            var s = Sel(); if (s == null) return;
            BeginChange("label" + DateTime.Now.Ticks);
            s.Label = s.Label == text ? "" : text;
            AfterChange(false);
        }

        // ================= change tracking =================

        void BeginChange(string key)
        {
            var now = DateTime.Now;
            if (key != _lastChangeKey || (now - _lastChangeAt).TotalSeconds > 1.5)
            {
                _undo.Add(Snap());
                if (_undo.Count > 80) _undo.RemoveAt(0);
                _redo.Clear();
            }
            _lastChangeKey = key; _lastChangeAt = now;
        }

        void AfterChange(bool styleChanged, bool sizeChanged = false)
        {
            if (sizeChanged || styleChanged) SameSizeAllPages();
            MarkDirty();
            _view.Redraw();
            PagesChanged();
            if (styleChanged) { _saveStyleTimer.Stop(); _saveStyleTimer.Start(); }
            SyncControls();
        }

        public void Undo()
        {
            _view.EndTextEdit();
            if (_undo.Count == 0) return;
            _redo.Add(Snap());
            Restore(_undo[_undo.Count - 1]);
            _undo.RemoveAt(_undo.Count - 1);
        }

        public void Redo()
        {
            _view.EndTextEdit();
            if (_redo.Count == 0) return;
            _undo.Add(Snap());
            Restore(_redo[_redo.Count - 1]);
            _redo.RemoveAt(_redo.Count - 1);
        }

        void Restore(Snapshot snap)
        {
            _lastChangeKey = null;
            _doc = snap.Doc.Clone();
            _page = Math.Max(0, Math.Min(snap.Page, _doc.Pages.Count - 1));
            _view.Project = _p;
            if (_view.Selected >= _p.Slots.Count) _view.Selected = -1;
            if (_view.SelectedItem >= _p.Items.Count) _view.SelectedItem = -1;
            RebuildLayouts();
            RebuildPages();
            _view.Redraw();
            _saveStyleTimer.Stop(); _saveStyleTimer.Start();
            MarkDirty();
            SyncControls();
        }

        void SyncControls()
        {
            _syncing = true;
            try
            {
                foreach (var s in _syncs) { try { s(); } catch { } }
                for (int n = 1; n <= MaxPhotos; n++)
                {
                    var b = _countButtons[n - 1];
                    bool on = n == _p.Slots.Count;
                    b.BackColor = on ? Renderer.Accent : Color.White;
                    b.ForeColor = on ? Color.White : Color.FromArgb(40, 40, 40);
                }
                var lk = _p.Layout.Key;
                foreach (Control c in _layoutsPanel.Controls)
                {
                    var lb = c as LayoutButton;
                    if (lb != null) { bool on = lb.Layout.Key == lk; if (lb.On != on) { lb.On = on; lb.Invalidate(); } }
                }
                SyncItemPanel();
                bool has = Sel() != null;
                foreach (Control c in _selectedBox.Controls)
                {
                    if (c.Name == "none") c.Visible = !has;
                    else c.Enabled = has;
                }
                _undoBtn.Enabled = _undo.Count > 0;
                _redoBtn.Enabled = _redo.Count > 0;
                _sizeInfo.Text = _p.Style.Width + " × " + _p.Style.Height + " px";
            }
            finally { _syncing = false; }
        }

        void Hint()
        {
            _lastSaved = null;
            _status.IsLink = false;
            _status.Text = "Drag photos to swap or move them  •  wheel to zoom  •  add text, shapes and templates from the tabs on the left  •  drag items, pull their handles, double-click text to type  •  right-click for more";
        }

        // ================= layouts =================

        void RebuildLayouts()
        {
            _layoutsPanel.SuspendLayout();
            foreach (Control c in _layoutsPanel.Controls.Cast<Control>().ToList()) { _layoutsPanel.Controls.Remove(c); c.Dispose(); }
            if (_p.Slots.Count == 0)
                _layoutsPanel.Controls.Add(new Label { Text = "This page has no photo grid. Pick a number above to bring the grid back.", Width = 250, Height = 50, ForeColor = Color.Gray });
            else foreach (var lay in Layouts.For(Math.Max(1, _p.Slots.Count)))
            {
                var l = lay;
                var b = new LayoutButton(l) { Margin = new Padding(3) };
                b.Click += (s, e) => { if (_p.Layout.Key == l.Key) return; BeginChange("layout" + DateTime.Now.Ticks); _p.LayoutKey = l.Key; AfterChange(false); };
                _layoutsPanel.Controls.Add(b);
            }
            _layoutsPanel.ResumeLayout();
        }

        /// <summary>Picks a layout for the new count, keeping the same kind when there is one.</summary>
        void FitLayoutToCount(string oldName)
        {
            var list = Layouts.For(Math.Max(1, _p.Slots.Count));
            var same = list.FirstOrDefault(l => l.Name == oldName);
            _p.LayoutKey = (same ?? list[0]).Key;
            RebuildLayouts();
        }

        void SetCount(int n)
        {
            if (n == _p.Slots.Count) return;
            BeginChange("count" + DateTime.Now.Ticks);
            string oldName = _p.Layout.Name;
            while (_p.Slots.Count < n) _p.Slots.Add(new Slot());
            // fewer: drop empty places first, then the last photos (Undo brings them back)
            for (int i = _p.Slots.Count - 1; i >= 0 && _p.Slots.Count > n; i--)
                if (_p.Slots[i].Photo == null) _p.Slots.RemoveAt(i);
            while (_p.Slots.Count > n) _p.Slots.RemoveAt(_p.Slots.Count - 1);
            if (_view.Selected >= _p.Slots.Count) _view.Selected = -1;
            FitLayoutToCount(oldName);
            AfterChange(false);
        }

        // ================= photos =================

        string LastOpenDir
        {
            get { var d = AppData.Get("openDir"); return Directory.Exists(d) ? d : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures); }
            set { AppData.Set("openDir", value); }
        }

        void ChoosePhotos(int cell, bool single = false)
        {
            using (var d = new OpenFileDialog
            {
                Title = single || cell >= 0 ? "Choose a photo" : "Choose photos (up to 12)",
                Multiselect = !single,
                InitialDirectory = LastOpenDir,
                Filter = "Photos|" + string.Join(";", Photo.Extensions.Select(x => "*" + x)) + "|All files|*.*"
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                LastOpenDir = Path.GetDirectoryName(d.FileNames[0]);
                AddPhotos(d.FileNames, cell);
            }
        }

        /// <summary>Puts photos in: the first into <paramref name="cell"/> when given, then into empty places, then new places up to 12.</summary>
        public void AddPhotos(string[] paths, int cell)
        {
            var files = new List<string>();
            foreach (var p in paths)
            {
                if (Directory.Exists(p)) files.AddRange(Directory.GetFiles(p).Where(Photo.IsPhotoFile).OrderBy(x => x));
                else if (File.Exists(p)) files.Add(p);
            }
            if (files.Count == 0) return;

            var loaded = new List<Photo>();
            var failed = new List<string>();
            Cursor = Cursors.WaitCursor;
            try
            {
                foreach (var f in files)
                {
                    if (loaded.Count >= MaxPhotos) break;
                    try { loaded.Add(Photo.Load(f)); }
                    catch (Exception ex) { failed.Add(Path.GetFileName(f)); Log.Write("Could not open " + f, ex); }
                }
            }
            finally { Cursor = Cursors.Default; }

            if (loaded.Count > 0)
            {
                BeginChange("add" + DateTime.Now.Ticks);
                string oldName = _p.Layout.Name;
                int oldCount = _p.Slots.Count;
                int left = 0;
                var queue = new Queue<Photo>(loaded);
                if (cell >= 0 && cell < _p.Slots.Count) Put(cell, queue.Dequeue());
                for (int i = 0; i < _p.Slots.Count && queue.Count > 0; i++)
                    if (_p.Slots[i].Photo == null) Put(i, queue.Dequeue());
                while (queue.Count > 0 && _p.Slots.Count < MaxPhotos) { _p.Slots.Add(new Slot()); Put(_p.Slots.Count - 1, queue.Dequeue()); }
                while (queue.Count > 0) { queue.Dequeue().Dispose(); left++; }
                left += Math.Max(0, files.Count - loaded.Count - failed.Count);
                if (_p.Slots.Count != oldCount) FitLayoutToCount(oldName);
                if (_view.Selected < 0) _view.Selected = cell >= 0 ? cell : -1;
                AfterChange(false);
                if (left > 0) Status("Only 12 photos fit in one montage; " + left + " were left out.");
            }
            if (failed.Count > 0)
                MessageBox.Show(this, "These files could not be opened as photos:\n\n" + string.Join("\n", failed.Take(10)) +
                    "\n\nPhotos from an iPhone in HEIC format need to be saved as JPG first.", "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void Put(int i, Photo ph)
        {
            var s = _p.Slots[i];
            s.Photo = ph;
            s.ResetCrop(); s.Turns = 0; s.Flip = false;
            s.Edit = new PhotoEdit();
            s.Fit = _p.Style.FitNewPhotos;
        }

        void Swap(int a, int b)
        {
            if (a < 0 || b < 0 || a >= _p.Slots.Count || b >= _p.Slots.Count || a == b) return;
            BeginChange("swap" + DateTime.Now.Ticks);
            var t = _p.Slots[a]; _p.Slots[a] = _p.Slots[b]; _p.Slots[b] = t;
            // a photo keeps its zoom, but sits centred in its new place
            _p.Slots[a].PanX = _p.Slots[a].PanY = 0;
            _p.Slots[b].PanX = _p.Slots[b].PanY = 0;
            _view.Selected = b;
            AfterChange(false);
        }

        void RemoveSelected()
        {
            if (_view.SelectedItem >= 0) { DeleteItem(); return; }
            int i = _view.Selected;
            if (i < 0 || i >= _p.Slots.Count || _p.Slots[i].Photo == null) return;
            BeginChange("remove" + DateTime.Now.Ticks);
            _p.Slots[i] = new Slot();
            AfterChange(false);
        }

        void ClearAll()
        {
            if (_p.Slots.All(s => s.Photo == null)) return;
            BeginChange("clear" + DateTime.Now.Ticks);
            int n = _p.Slots.Count;
            _p.Slots = Enumerable.Range(0, n).Select(x => new Slot()).ToList();
            _view.Selected = -1;
            AfterChange(false);
            Status("All photos removed. Undo brings them back.");
        }

        void ChooseLogo()
        {
            using (var d = new OpenFileDialog { Title = "Choose your logo (a PNG with a clear background looks best)", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif", InitialDirectory = LastOpenDir })
            {
                if (d.ShowDialog(this) != DialogResult.OK) { SyncControls(); return; }
                BeginChange("logo" + DateTime.Now.Ticks);
                _p.Style.LogoPath = d.FileName;
                AfterChange(true);
            }
        }

        void ShowCellMenu(int i, Point screen)
        {
            var slot = i < _p.Slots.Count ? _p.Slots[i] : null;
            var m = new ContextMenuStrip();
            bool has = slot != null && slot.Photo != null;
            if (has) m.Items.Add(new ToolStripMenuItem("Edit photo: light, colour, crop…\tE", null, (s, e) => EditPhoto(i)) { Font = new Font(m.Font, FontStyle.Bold) });
            m.Items.Add(has ? "Change photo…" : "Add photo…", null, (s, e) => ChoosePhotos(i, true));
            if (has)
            {
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("Turn right\tR", null, (s, e) => SelAct(x => x.Turns = (x.Turns + 1) % 4, true));
                m.Items.Add("Turn left", null, (s, e) => SelAct(x => x.Turns = (x.Turns + 3) % 4, true));
                m.Items.Add("Mirror\tF", null, (s, e) => SelAct(x => x.Flip = !x.Flip, false));
                var fit = new ToolStripMenuItem("Show the whole photo", null, (s, e) => SelAct(x => { x.Fit = !x.Fit; x.ResetCrop(); }, false)) { Checked = slot.Fit };
                m.Items.Add(fit);
                m.Items.Add("Zoom in\t+", null, (s, e) => SelAct(x => x.Zoom = Math.Min(8f, x.Zoom * 1.25f), false));
                m.Items.Add("Zoom out\t−", null, (s, e) => SelAct(x => x.Zoom = Math.Max(0.3f, x.Zoom / 1.25f), false));
                m.Items.Add("Reset position\t0", null, (s, e) => SelAct(x => x.ResetCrop(), false));
                m.Items.Add(new ToolStripSeparator());
                var lab = new ToolStripMenuItem("Label");
                foreach (var t in new[] { "Before", "During", "After", "قبل", "بعد" })
                {
                    var tt = t;
                    lab.DropDownItems.Add(new ToolStripMenuItem(t, null, (s, e) => SetLabel(tt)) { Checked = slot.Label == t });
                }
                lab.DropDownItems.Add(new ToolStripSeparator());
                lab.DropDownItems.Add("Type a label…", null, (s, e) =>
                {
                    var v = Ask("Label on the photo", slot.Label);
                    if (v != null) { BeginChange("label" + DateTime.Now.Ticks); slot.Label = v; AfterChange(false); }
                });
                lab.DropDownItems.Add("No label", null, (s, e) => { BeginChange("label" + DateTime.Now.Ticks); slot.Label = ""; AfterChange(false); });
                m.Items.Add(lab);
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("Remove photo\tDel", null, (s, e) => RemoveSelected());
            }
            m.Closed += (s, e) => BeginInvoke(new Action(() => m.Dispose()));
            m.Show(screen);
        }

        string Ask(string title, string value)
        {
            using (var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(360, 96), MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Font = Font })
            {
                var t = new TextBox { Text = value ?? "", Location = new Point(12, 14), Width = 336 };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(192, 54), Width = 75 };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(273, 54), Width = 75 };
                f.Controls.AddRange(new Control[] { t, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                return f.ShowDialog(this) == DialogResult.OK ? t.Text : null;
            }
        }

        // ================= saving =================

        void Status(string text) { _lastSaved = null; _status.IsLink = false; _status.Text = text; }

        bool ReadyToSave() { return ReadyToSave(new[] { _p }); }

        bool ReadyToSave(IList<Project> pages)
        {
            if (pages.All(pg => pg.Slots.All(s => s.Photo == null) && pg.Items.Count(i => !i.Hidden) == 0)) { MessageBox.Show(this, "Add some photos or text first.", "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Information); return false; }
            int empty = pages.Sum(pg => pg.Slots.Count(s => s.Photo == null));
            if (empty > 0)
                return MessageBox.Show(this, empty + (empty == 1 ? " place has" : " places have") + " no photo and will show the background. Save anyway?",
                    "Elhattab Montage", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            return true;
        }

        void SavePicture()
        {
            Activity.Use("picture.save");
            if (_doc.Pages.Count > 1)
            {
                var ans = MessageBox.Show(this, "This montage has " + _doc.Pages.Count + " pages.\n\nYes: save all pages (numbered 1, 2, 3…)\nNo: save only this page", "Elhattab Montage", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (ans == DialogResult.Cancel) return;
                if (ans == DialogResult.Yes) { SaveAllPagesDialog(); return; }
            }
            if (!ReadyToSave()) return;
            string dir = AppData.Get("saveDir");
            if (!Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            string ext = AppData.Get("saveExt", ".jpg") == ".png" ? ".png" : ".jpg";
            using (var d = new SaveFileDialog
            {
                Title = "Save the montage",
                Filter = "JPG picture (smaller, for sharing)|*.jpg|PNG picture (no quality loss)|*.png",
                FilterIndex = ext == ".png" ? 2 : 1,
                InitialDirectory = dir,
                FileName = "Montage " + DateTime.Now.ToString("yyyy-MM-dd HH-mm"),
                AddExtension = true,
                OverwritePrompt = true
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string path = d.FileName;
                if (string.IsNullOrEmpty(Path.GetExtension(path))) path += d.FilterIndex == 2 ? ".png" : ".jpg";
                Cursor = Cursors.WaitCursor;
                try
                {
                    Status("Saving…"); Refresh();
                    Renderer.Save(_p, path);
                    AppData.Set("saveDir", Path.GetDirectoryName(path));
                    AppData.Set("saveExt", Path.GetExtension(path).ToLowerInvariant());
                    _lastSaved = path;
                    _status.IsLink = true;
                    _status.Text = "Saved: " + path + "   (click to show it in its folder)";
                }
                catch (Exception ex)
                {
                    Log.Write("Save failed", ex);
                    Status("Could not save.");
                    MessageBox.Show(this, "The picture could not be saved:\n" + ex.Message, "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally { Cursor = Cursors.Default; }
            }
        }

        void CopyPicture()
        {
            if (!ReadyToSave()) return;
            Cursor = Cursors.WaitCursor;
            try
            {
                using (var bmp = Renderer.RenderFull(_p)) Clipboard.SetImage(bmp);
                Status("Copied. Paste it with Ctrl+V in WhatsApp, Word, Facebook…");
            }
            catch (Exception ex) { Log.Write("Copy failed", ex); Status("Could not copy: " + ex.Message); }
            finally { Cursor = Cursors.Default; }
        }

        // ================= keys =================

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool typing = ActiveControl is TextBoxBase || ActiveControl is NumericUpDown || (ActiveControl is ContainerControl cc && (cc.ActiveControl is TextBoxBase));
            if (FindFocused(this) is TextBoxBase) typing = true;
            switch (keyData)
            {
                case Keys.Control | Keys.O: ChoosePhotos(-1); return true;
                case Keys.Control | Keys.Shift | Keys.O: OpenProjectDialog(); return true;
                case Keys.Control | Keys.S: SaveProject(false); return true;
                case Keys.Control | Keys.Shift | Keys.S: SaveProject(true); return true;
                case Keys.Control | Keys.E: SavePicture(); return true;
                case Keys.Control | Keys.N: NewProject(); return true;
            }
            if (!typing && _view.SelectedItem >= 0 && ItemKey(keyData)) return true;
            if (!typing)
            {
                switch (keyData)
                {
                    case Keys.Control | Keys.V: PasteItem(); return true;
                    case Keys.Control | Keys.Z: Undo(); return true;
                    case Keys.Control | Keys.Y: case Keys.Control | Keys.Shift | Keys.Z: Redo(); return true;
                    case Keys.Control | Keys.C: CopyPicture(); return true;
                    case Keys.Delete: RemoveSelected(); return true;
                    case Keys.E: EditPhoto(_view.Selected); return true;
                    case Keys.R: SelAct(x => x.Turns = (x.Turns + 1) % 4, true); return true;
                    case Keys.F: SelAct(x => x.Flip = !x.Flip, false); return true;
                    case Keys.Oemplus: case Keys.Add: SelAct(x => x.Zoom = Math.Min(8f, x.Zoom * 1.25f), false); return true;
                    case Keys.OemMinus: case Keys.Subtract: SelAct(x => x.Zoom = Math.Max(0.3f, x.Zoom / 1.25f), false); return true;
                    case Keys.D0: case Keys.NumPad0: SelAct(x => x.ResetCrop(), false); return true;
                    case Keys.Left: return Nudge(-1, 0);
                    case Keys.Right: return Nudge(1, 0);
                    case Keys.Up: return Nudge(0, -1);
                    case Keys.Down: return Nudge(0, 1);
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        static Control FindFocused(Control c)
        {
            var cc = c as ContainerControl;
            while (cc != null && cc.ActiveControl != null) { c = cc.ActiveControl; cc = c as ContainerControl; }
            return c;
        }

        bool Nudge(int dx, int dy)
        {
            if (!_view.Focused) return false;
            var s = Sel(); if (s == null) return false;
            BeginChange("nudge");
            s.PanX = Math.Max(-1f, Math.Min(1f, s.PanX + dx * 0.05f));
            s.PanY = Math.Max(-1f, Math.Min(1f, s.PanY + dy * 0.05f));
            AfterChange(false);
            return true;
        }

        // ================= updates =================

        void CheckUpdateLater()
        {
            var t = new Timer { Interval = 6000 };
            t.Tick += async (s, e) =>
            {
                t.Stop(); t.Dispose();
                await CheckUpdate();
                var every = new Timer { Interval = 4 * 60 * 60 * 1000 };
                every.Tick += async (s2, e2) => await CheckUpdate();
                every.Start();
            };
            t.Start();
        }

        async Task CheckUpdate()
        {
            string v = await Task.Run(() => Updater.CheckAndDownload());
            if (v != null && !IsDisposed)
            {
                _updateBtn.Text = "Update " + v + " ready: restart";
                _updateBtn.Visible = true;
            }
        }

        void ApplyUpdate()
        {
            // the montage is saved (as its project or a draft) and opens again after the update
            FlushSave();
            AppData.Set("lastOpen", HasPhotos ? (_filePath ?? _draftPath ?? "") : "");
            if (Updater.ApplyPending()) Close();
        }


        // ================= projects, drafts and autosave =================

        bool HasPhotos { get { return _doc.Pages.Any(pg => pg.Slots.Any(x => x.Photo != null) || pg.Items.Count > 0) || _doc.Pages.Count > 1; } }

        void MarkDirty()
        {
            if (!_dirty) _dirtySince = DateTime.UtcNow;
            _dirty = true;
            _changedAt = DateTime.UtcNow;
            UpdateTitle();
        }

        void UpdateTitle()
        {
            string name = _filePath != null ? Path.GetFileNameWithoutExtension(_filePath) : _draftPath != null ? "Draft" : "New montage";
            string state = "";
            if (_filePath != null || _draftPath != null) state = _dirty ? "  (saving…)" : "  (saved)";
            Text = name + state + " · Elhattab Montage";
        }

        /// <summary>Saves a few seconds after the last change (and at least every 20 seconds while changes go on).</summary>
        void AutoSaveTick()
        {
            if (!_dirty || _closing) return;
            if (_saveTask != null && !_saveTask.IsCompleted) return;
            var now = DateTime.UtcNow;
            if ((now - _changedAt).TotalSeconds < 3 && (now - _dirtySince).TotalSeconds < 20) return;
            StartSave(false);
        }

        /// <summary>Writes the montage to its project file, or to a draft when it has no file yet.</summary>
        void StartSave(bool wait)
        {
            if (!HasPhotos && _filePath == null && _draftPath == null) { _dirty = false; UpdateTitle(); return; }
            if (_filePath == null && _draftPath == null) _draftPath = Drafts.NewPath();
            string path = _filePath ?? _draftPath;
            var snap = _doc.Clone();
            Bitmap thumb = null;
            try { thumb = MakeThumb(_doc.Pages[0]); } catch (Exception ex) { Log.Write("Thumbnail failed", ex); }
            _dirty = false;
            UpdateTitle();
            _saveTask = Task.Run(() =>
            {
                try { ProjectFile.Save(snap, path, thumb); _savedAt = DateTime.Now; }
                catch (Exception ex)
                {
                    Log.Write("Autosave failed: " + path, ex);
                    try { BeginInvoke(new Action(() => { _dirty = true; Status("Could not save " + Path.GetFileName(path) + ": " + ex.Message); UpdateTitle(); })); } catch { }
                }
                finally { if (thumb != null) thumb.Dispose(); }
            });
            if (wait) try { _saveTask.Wait(30000); } catch { }
        }

        void FlushSave()
        {
            try { if (_saveTask != null) _saveTask.Wait(30000); } catch { }
            if (_dirty) StartSave(true);
        }

        public static Bitmap MakeThumb(Project p)
        {
            float k = 360f / Math.Max(p.Style.Width, p.Style.Height);
            int w = Math.Max(1, (int)(p.Style.Width * k)), h = Math.Max(1, (int)(p.Style.Height * k));
            var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                Renderer.Draw(g, p, new Renderer.Options { Scale = k });
            }
            return bmp;
        }

        void NewProject()
        {
            FlushSave();
            var st = _p.Style.Clone();
            st.PadTop = st.PadBottom = 0;
            if (MyWatermarkOnNew) UseMyWatermark(st);
            ShowProject(Document.Of(new Project { Style = st, Slots = Enumerable.Range(0, Math.Max(1, _p.Slots.Count)).Select(x => new Slot()).ToList() }), null, null);
            FitLayoutToCount(_p.Layout.Name);
            Status("New montage. The last one is kept: find it under Open.");
        }

        /// <summary>Puts a whole project on screen.</summary>
        void ShowProject(Document d, string file, string draft)
        {
            _view.EndTextEdit();
            _doc = d;
            _page = 0;
            _filePath = file;
            _draftPath = draft;
            _undo.Clear(); _redo.Clear();
            _view.Project = _p;
            _view.Selected = -1;
            _view.SelectedItem = -1;
            _dirty = false;
            RebuildLayouts();
            RebuildPages();
            _view.Redraw();
            SyncControls();
            UpdateTitle();
        }

        void OpenProjectDialog()
        {
            string dir = AppData.Get("projectDir");
            if (!Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            using (var d = new OpenFileDialog { Title = "Open a montage project", Filter = "Montage projects|*" + ProjectFile.Ext, InitialDirectory = dir })
                if (d.ShowDialog(this) == DialogResult.OK) OpenProject(d.FileName);
        }

        public bool OpenProject(string path, bool quiet = false)
        {
            if (string.Equals(path, _filePath ?? _draftPath, StringComparison.OrdinalIgnoreCase)) return true;
            FlushSave();
            var problems = new List<string>();
            Document p;
            Cursor = Cursors.WaitCursor;
            try { p = ProjectFile.Load(path, problems); }
            catch (Exception ex)
            {
                Log.Write("Could not open project " + path, ex);
                if (!quiet) MessageBox.Show(this, "This project could not be opened:\n" + ex.Message, "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            finally { Cursor = Cursors.Default; }
            bool draft = Drafts.IsDraft(path);
            ShowProject(p, draft ? null : path, draft ? path : null);
            if (p.Pages.Count > 1) Status("Opened " + p.Pages.Count + " pages.");
            if (!draft) { Drafts.AddRecent(path); AppData.Set("projectDir", Path.GetDirectoryName(path)); }
            AppData.Set("lastOpen", path);
            if (problems.Count > 0)
            {
                Status(problems.Count + " photo(s) could not be opened: " + string.Join(", ", problems.Take(3)));
                if (!quiet) MessageBox.Show(this, "Opened, but some photos could not be read:\n\n" + string.Join("\n", problems.Take(10)), "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else Status((draft ? "Opened draft from " : "Opened ") + (draft ? File.GetLastWriteTime(path).ToString("ddd d MMM, HH:mm") : Path.GetFileName(path)));
            return true;
        }

        void SaveProject(bool asNew)
        {
            if (!HasPhotos) { MessageBox.Show(this, "Add some photos first.", "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (_filePath != null && !asNew) { StartSave(true); Status("Saved " + Path.GetFileName(_filePath) + ". Changes save by themselves from now on."); return; }
            string dir = AppData.Get("projectDir");
            if (!Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            using (var d = new SaveFileDialog
            {
                Title = "Save the montage as a project",
                Filter = "Montage project|*" + ProjectFile.Ext,
                InitialDirectory = dir,
                FileName = (_filePath != null ? Path.GetFileNameWithoutExtension(_filePath) + " copy" : "Montage " + DateTime.Now.ToString("yyyy-MM-dd HH-mm")),
                AddExtension = true,
                OverwritePrompt = true
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string path = d.FileName;
                if (!path.EndsWith(ProjectFile.Ext, StringComparison.OrdinalIgnoreCase)) path += ProjectFile.Ext;
                try { if (_saveTask != null) _saveTask.Wait(30000); } catch { }
                string oldDraft = _draftPath;
                _filePath = path;
                _draftPath = null;
                StartSave(true);
                if (File.Exists(path))
                {
                    if (oldDraft != null) try { File.Delete(oldDraft); } catch { }
                    Drafts.AddRecent(path);
                    AppData.Set("projectDir", Path.GetDirectoryName(path));
                    AppData.Set("lastOpen", path);
                    _lastSaved = path;
                    _status.IsLink = true;
                    _status.Text = "Project saved: " + path + "   (changes now save by themselves; click to show it in its folder)";
                }
                UpdateTitle();
            }
        }

        void FillOpenMenu()
        {
            var items = _openBtn.DropDownItems;
            foreach (ToolStripItem it in items.Cast<ToolStripItem>().ToList()) { items.Remove(it); if (it.Image != null) it.Image.Dispose(); it.Dispose(); }
            items.Add(new ToolStripMenuItem("Open a project…\tCtrl+Shift+O", null, (s, e) => OpenProjectDialog()) { Font = new Font(Font, FontStyle.Bold) });
            var recent = Drafts.Recent();
            if (recent.Count > 0)
            {
                items.Add(new ToolStripSeparator());
                items.Add(new ToolStripLabel("Recent projects") { ForeColor = Color.Gray });
                foreach (var r in recent) items.Add(ThumbItem(Path.GetFileNameWithoutExtension(r) + "   ·   " + File.GetLastWriteTime(r).ToString("d MMM HH:mm"), r));
            }
            var drafts = Drafts.List().Where(x => ProjectFile.HasContent(x.FullName)).Take(15).ToList();
            items.Add(new ToolStripSeparator());
            items.Add(new ToolStripLabel(drafts.Count > 0 ? "Drafts (saved by themselves)" : "No drafts yet: montages save here by themselves") { ForeColor = Color.Gray });
            foreach (var d in drafts)
            {
                bool current = string.Equals(d.FullName, _draftPath, StringComparison.OrdinalIgnoreCase);
                items.Add(ThumbItem(d.LastWriteTime.ToString("ddd d MMM, HH:mm") + "   ·   " + ProjectFile.PhotoCount(d.FullName) + " photos" + (current ? "   (open now)" : ""), d.FullName));
            }
            items.Add(new ToolStripSeparator());
            items.Add("Show the drafts folder", null, (s, e) => { try { System.Diagnostics.Process.Start("explorer.exe", "\"" + Drafts.Dir + "\""); } catch { } });
        }

        ToolStripMenuItem ThumbItem(string text, string path)
        {
            Image img = null;
            try { img = ProjectFile.Thumb(path); } catch { }
            if (img != null)
            {
                var small = new Bitmap(64, 64);
                using (var g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    float k = Math.Min(64f / img.Width, 64f / img.Height);
                    g.DrawImage(img, (64 - img.Width * k) / 2, (64 - img.Height * k) / 2, img.Width * k, img.Height * k);
                }
                img.Dispose();
                img = small;
            }
            var mi = new ToolStripMenuItem(text, img, (s, e) => OpenProject(path)) { ImageScaling = ToolStripItemImageScaling.None };
            return mi;
        }

        // ================= photo editor =================

        void EditPhoto(int cell)
        {
            if (_view.SelectedItem >= 0 && _view.CurrentItem != null && _view.CurrentItem.Kind == ItemKind.Photo) { EditItemPhoto(); return; }
            if (cell < 0 || cell >= _p.Slots.Count || _p.Slots[cell].Photo == null)
            {
                EditAnyPhoto();
                return;
            }
            var slot = _p.Slots[cell];
            using (var ed = new EditorForm(slot.Photo, slot.Edit, false, _p.Style.JpegQuality))
            {
                if (ed.ShowDialog(this) != DialogResult.OK) return;
                if (ed.Edit.Key == slot.Edit.Key) return;
                BeginChange("edit" + DateTime.Now.Ticks);
                slot.Edit = ed.Edit.Clone();
                AfterChange(false);
                Status("Photo edited. Undo (Ctrl+Z) takes the edit back.");
            }
        }

        /// <summary>Edits any photo or RAW file on its own, to save it as JPG or PNG (or put it in the montage).</summary>
        void EditAnyPhoto()
        {
            string file;
            using (var d = new OpenFileDialog { Title = "Choose a photo or RAW file to edit", InitialDirectory = LastOpenDir,
                Filter = "Photos and RAW|" + string.Join(";", Photo.Extensions.Select(x => "*" + x)) + "|All files|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                file = d.FileName;
                LastOpenDir = Path.GetDirectoryName(file);
            }
            Photo ph;
            Cursor = Cursors.WaitCursor;
            try { ph = Photo.Load(file); }
            catch (Exception ex)
            {
                Log.Write("Could not open " + file, ex);
                MessageBox.Show(this, "This file could not be opened as a photo:\n" + ex.Message, "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            finally { Cursor = Cursors.Default; }
            using (var ed = new EditorForm(ph, new PhotoEdit(), true, _p.Style.JpegQuality))
            {
                ed.ShowDialog(this);
                if (!ed.PutInMontage) { ph.Dispose(); return; }
                int at = _p.Slots.FindIndex(x => x.Photo == null);
                if (at < 0 && _p.Slots.Count >= MaxPhotos) { ph.Dispose(); Status("The montage already has 12 photos."); return; }
                BeginChange("addedit" + DateTime.Now.Ticks);
                string oldName = _p.Layout.Name;
                if (at < 0) { _p.Slots.Add(new Slot()); at = _p.Slots.Count - 1; FitLayoutToCount(oldName); }
                Put(at, ph);
                _p.Slots[at].Edit = ed.Edit.Clone();
                _view.Selected = at;
                AfterChange(false);
            }
        }

        // ================= several sizes =================

        void SaveSeveral()
        {
            if (!ReadyToSave(_doc.Pages)) return;
            var f = new Form { Text = "Save in several sizes", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(470, 560), Font = Font, ShowInTaskbar = false };
            var info = new Label { Text = "Each size is made from the same montage. Photos keep their places; a different shape shows a bit more or less of each photo.", Location = new Point(14, 10), Size = new Size(440, 40) };
            var list = new CheckedListBox { Location = new Point(14, 54), Size = new Size(440, 410), CheckOnClick = true, IntegralHeight = false };
            var picks = Sizes.Where(x => x.Item2 > 0).ToList();
            var saved = AppData.Get("severalSizes", "Instagram · square post|Instagram · portrait post 4:5|Instagram · story or reel 9:16|Facebook · wide post / link").Split('|');
            foreach (var x in picks) list.Items.Add(x.Item1 + "  (" + x.Item2 + " × " + x.Item3 + ")", saved.Contains(x.Item1));
            var png = new CheckBox { Text = "PNG instead of JPG", Location = new Point(14, 474), AutoSize = true, Checked = AppData.Get("saveExt", ".jpg") == ".png" };
            var ok = new Button { Text = "Choose folder and save", Location = new Point(204, 510), Size = new Size(170, 34), DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancel", Location = new Point(380, 510), Size = new Size(74, 34), DialogResult = DialogResult.Cancel };
            f.Controls.AddRange(new Control[] { info, list, png, ok, cancel });
            f.AcceptButton = ok; f.CancelButton = cancel;
            using (f)
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                var chosen = list.CheckedIndices.Cast<int>().Select(i => picks[i]).ToList();
                if (chosen.Count == 0) return;
                AppData.Set("severalSizes", string.Join("|", chosen.Select(x => x.Item1)));
                string dir;
                using (var d = new FolderBrowserDialog { Description = "Choose the folder for the pictures", SelectedPath = Directory.Exists(AppData.Get("saveDir")) ? AppData.Get("saveDir") : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    dir = d.SelectedPath;
                }
                string baseName = _filePath != null ? Path.GetFileNameWithoutExtension(_filePath) : "Montage " + DateTime.Now.ToString("yyyy-MM-dd HH-mm");
                Cursor = Cursors.WaitCursor;
                int done = 0;
                try
                {
                    foreach (var size in chosen)
                        for (int pi = 0; pi < _doc.Pages.Count; pi++)
                        {
                            Status("Saving " + size.Item1 + (_doc.Pages.Count > 1 ? ", page " + (pi + 1) : "") + "…"); Refresh();
                            var copy = SizedCopy(_doc.Pages[pi], size.Item2, size.Item3);
                            string name = baseName + (_doc.Pages.Count > 1 ? " page " + (pi + 1) : "") + " - " + new string(size.Item1.Where(ch => !Path.GetInvalidFileNameChars().Contains(ch)).ToArray()).Replace("·", "-");
                            Renderer.Save(copy, Path.Combine(dir, name + (png.Checked ? ".png" : ".jpg")));
                            done++;
                        }
                    AppData.Set("saveDir", dir);
                    _lastSaved = dir;
                    _status.IsLink = true;
                    _status.Text = "Saved " + done + " pictures in " + dir + "   (click to open the folder)";
                }
                catch (Exception ex)
                {
                    Log.Write("Several sizes failed", ex);
                    Status("Saved " + done + " of " + chosen.Count * _doc.Pages.Count + ". Could not save the rest: " + ex.Message);
                }
                finally { Cursor = Cursors.Default; }
            }
        }

        /// <summary>The same montage at another size (gaps, text and logo scale with it).</summary>
        public static Project SizedCopy(Project p, int w, int h)
        {
            var c = p.Clone();
            c.Style.Width = w; c.Style.Height = h;
            return c;
        }

        // ================= my watermark =================

        static readonly string[] WatermarkFields = { "Watermark", "WatermarkColor", "WatermarkShadow", "WatermarkCorner", "WatermarkSize", "WatermarkOpacity", "LogoPath", "LogoCorner", "LogoSize", "LogoOpacity" };
        static string WatermarkFile { get { return Path.Combine(AppData.Dir, "my-watermark.txt"); } }
        static bool MyWatermarkOnNew { get { return AppData.Get("wmOnNew", "0") == "1"; } }

        void SaveMyWatermark()
        {
            var st = _p.Style;
            if (string.IsNullOrWhiteSpace(st.Watermark) && string.IsNullOrEmpty(st.LogoPath)) { Status("Type your name or pick a logo first, then press Save as my watermark."); return; }
            var lines = WatermarkFields.Select(n => n + "=" + KV.Escape(Convert.ToString(typeof(Style).GetField(n).GetValue(st), System.Globalization.CultureInfo.InvariantCulture)));
            try { File.WriteAllLines(WatermarkFile, lines); Status("Saved as your watermark. Put my watermark on adds it to any montage."); }
            catch (Exception ex) { Status("Could not save the watermark: " + ex.Message); }
        }

        /// <summary>Copies the saved watermark into <paramref name="st"/>. Without one saved yet, puts a starter watermark.</summary>
        public static bool UseMyWatermark(Style st)
        {
            try
            {
                if (File.Exists(WatermarkFile))
                {
                    foreach (var line in File.ReadAllLines(WatermarkFile))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0 && WatermarkFields.Contains(line.Substring(0, eq))) KV.Set(st, line.Substring(0, eq), KV.Unescape(line.Substring(eq + 1)));
                    }
                    return true;
                }
            }
            catch (Exception ex) { Log.Write("Could not read watermark", ex); }
            st.Watermark = "Dr. Yahia Elhattab\n@yahiaelhattab";
            st.WatermarkCorner = Corner.BottomRight;
            st.WatermarkColor = Color.White.ToArgb();
            st.WatermarkShadow = true;
            st.LogoPath = "builtin:mark-white";
            st.LogoCorner = Corner.TopRight;
            st.LogoSize = 110;
            return true;
        }

        // used by the self-test
        public MontageView View { get { return _view; } }
        public Project CurrentProject { get { return _p; } }
        public Document Doc { get { return _doc; } }
        public int PageIndex { get { return _page; } }
        public void SelectCell(int i) { _view.Selected = i; _view.Redraw(); SyncControls(); }
    }

    /// <summary>A small drawing of a layout to click on.</summary>
    sealed class LayoutButton : Control
    {
        public new readonly Layout Layout;
        public bool On;
        bool _hover;

        public LayoutButton(Layout l)
        {
            Layout = l;
            Size = new Size(66, 66);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            new ToolTip().SetToolTip(this, l.Name);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            var box = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var b = new SolidBrush(On ? Color.FromArgb(225, 238, 252) : _hover ? Color.FromArgb(236, 238, 242) : Color.White)) g.FillRectangle(b, box);
            using (var pen = new Pen(On ? Renderer.Accent : Color.FromArgb(205, 208, 215), On ? 2f : 1f)) g.DrawRectangle(pen, box);
            var area = new RectangleF(9, 9, Width - 19, Height - 19);
            var cells = Layout.Place(area, 3);
            using (var b = new SolidBrush(On ? Color.FromArgb(95, 160, 230) : Color.FromArgb(160, 168, 182)))
                foreach (var c in cells) g.FillRectangle(b, c);
        }
    }
}
