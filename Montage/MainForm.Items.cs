using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabMontage
{
    /// <summary>2.0: the left tabs (layout, templates, text, elements, layers, background), the item panel on the right,
    /// the pages strip under the picture, and everything done to free items.</summary>
    public sealed partial class MainForm
    {
        FlowLayoutPanel _pageFlow, _itemFlow;
        Panel _rightPanel;
        readonly List<Action> _itemSyncs = new List<Action>();
        FlowLayoutPanel _secText, _secShape, _secIcon, _secPhoto, _secLogo;
        Label _itemTitle;
        Button _lockBtn;
        Item _clip;
        Button _freeBtn;

        static readonly Color[] TextColours = { Color.FromArgb(30, 30, 30), Color.White, Templates.Green, Templates.Gold, Color.FromArgb(190, 30, 45), Color.FromArgb(24, 44, 74) };
        static readonly Color[] FillColours = { Templates.Green, Templates.Gold, Color.White, Color.FromArgb(30, 30, 30), Color.FromArgb(220, 40, 40), Templates.Cream };

        // ================= left tabs =================

        readonly Dictionary<string, Control> _tabs = new Dictionary<string, Control>();
        readonly Dictionary<string, Button> _tabButtons = new Dictionary<string, Button>();
        Panel _tabHost;
        string _tab = "Layout";
        FlowLayoutPanel _templatesFlow, _layersButtons;
        ListBox _layers;

        Panel BuildLeft()
        {
            var left = new Panel { Dock = DockStyle.Left, Width = 304, BackColor = PanelBack };
            var bar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 70, ColumnCount = 3, RowCount = 2, Padding = new Padding(8, 6, 8, 2), BackColor = PanelBack };
            for (int c = 0; c < 3; c++) bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            bar.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); bar.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            _tabHost = new Panel { Dock = DockStyle.Fill, BackColor = PanelBack };
            string[] names = { "Layout", "Templates", "Text", "Elements", "Layers", "Background" };
            for (int i = 0; i < names.Length; i++)
            {
                string n = names[i];
                var b = new Button { Text = n, Dock = DockStyle.Fill, Margin = new Padding(2), FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 9f), Cursor = Cursors.Hand };
                b.FlatAppearance.BorderColor = Color.FromArgb(200, 204, 212);
                b.Click += (s, e) => ShowTab(n);
                _tabButtons[n] = b;
                bar.Controls.Add(b, i % 3, i / 3);
            }
            _tabs["Layout"] = BuildLayoutTab();
            _tabs["Templates"] = BuildTemplatesTab();
            _tabs["Text"] = BuildTextTab();
            _tabs["Elements"] = BuildElementsTab();
            _tabs["Layers"] = BuildLayersTab();
            _tabs["Background"] = BuildBackgroundTab();
            foreach (var t in _tabs.Values) { t.Dock = DockStyle.Fill; t.Visible = false; _tabHost.Controls.Add(t); }
            left.Controls.Add(_tabHost);
            left.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Color.FromArgb(220, 223, 228) });
            left.Controls.Add(bar);
            ShowTab("Layout");
            return left;
        }

        void ShowTab(string n)
        {
            _tab = n;
            foreach (var kv in _tabs) kv.Value.Visible = kv.Key == n;
            foreach (var kv in _tabButtons)
            {
                bool on = kv.Key == n;
                kv.Value.BackColor = on ? Renderer.Accent : Color.White;
                kv.Value.ForeColor = on ? Color.White : Color.FromArgb(40, 40, 40);
            }
            if (n == "Templates") RebuildTemplates();
            if (n == "Layers") RefreshLayers();
        }

        static FlowLayoutPanel TabFlow()
        {
            return new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(12, 6, 8, 16) };
        }

        Control BuildLayoutTab()
        {
            var panel = new Panel { Padding = new Padding(12, 4, 8, 8) };
            var countHead = Head("How many photos");
            var countGrid = new TableLayoutPanel { Dock = DockStyle.Top, Height = 104, ColumnCount = 6, RowCount = 2, Margin = new Padding(0) };
            for (int c = 0; c < 6; c++) countGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 6));
            countGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); countGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            for (int n = 1; n <= MaxPhotos; n++)
            {
                int nn = n;
                var b = new Button { Text = n.ToString(), Dock = DockStyle.Fill, Margin = new Padding(2), FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 11f), Cursor = Cursors.Hand };
                b.FlatAppearance.BorderColor = Color.FromArgb(200, 204, 212);
                b.Click += (s, e) => SetCount(nn);
                _countButtons[n - 1] = b;
                countGrid.Controls.Add(b, (n - 1) % 6, (n - 1) / 6);
            }
            _freeBtn = new Button { Text = "No photo grid (a free page for text and elements)", Dock = DockStyle.Top, Height = 32, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Margin = new Padding(2) };
            _freeBtn.FlatAppearance.BorderColor = Color.FromArgb(200, 204, 212);
            _freeBtn.Click += (s, e) => SetCount(0);
            var layHead = Head("Layout");
            _layoutsPanel.Dock = DockStyle.Fill;
            _layoutsPanel.AutoScroll = true;
            _layoutsPanel.Padding = new Padding(0, 4, 0, 4);
            panel.Controls.Add(_layoutsPanel);
            panel.Controls.Add(layHead);
            panel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6 });
            panel.Controls.Add(_freeBtn);
            panel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 4 });
            panel.Controls.Add(countGrid);
            panel.Controls.Add(countHead);
            return panel;
        }

        // ---------- templates ----------

        Control BuildTemplatesTab()
        {
            _templatesFlow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoScroll = true, Padding = new Padding(10, 6, 6, 16) };
            return _templatesFlow;
        }

        void RebuildTemplates()
        {
            if (_templatesFlow == null) return;
            _templatesFlow.SuspendLayout();
            foreach (Control c in _templatesFlow.Controls.Cast<Control>().ToList()) { _templatesFlow.Controls.Remove(c); c.Dispose(); }
            _templatesFlow.Controls.Add(new Label { Text = "Click a design to use it. Your photos move into it; Undo brings the page back.", Width = 270, Height = 36, ForeColor = Color.Gray, Margin = new Padding(2, 2, 2, 4) });
            _templatesFlow.Controls.Add(new Label { Text = "READY-MADE", Width = 270, Height = 20, ForeColor = HeadColor, Font = new Font("Segoe UI Semibold", 8.5f) });
            foreach (var t in Templates.BuiltIn()) _templatesFlow.Controls.Add(TemplateTile(t));
            _templatesFlow.Controls.Add(new Label { Text = "MY TEMPLATES", Width = 270, Height = 26, ForeColor = HeadColor, Font = new Font("Segoe UI Semibold", 8.5f), TextAlign = ContentAlignment.BottomLeft });
            var own = Templates.Own();
            if (own.Count == 0) _templatesFlow.Controls.Add(new Label { Text = "None yet. Design a page, then save it here.", Width = 270, Height = 22, ForeColor = Color.Gray });
            foreach (var t in own) _templatesFlow.Controls.Add(TemplateTile(t));
            var save = new Button { Text = "Save this page as my template…", Width = 266, Height = 32, Margin = new Padding(2, 8, 2, 2), Cursor = Cursors.Hand };
            save.Click += (s, e) => SaveAsTemplate();
            _templatesFlow.Controls.Add(save);
            _templatesFlow.ResumeLayout();
        }

        Control TemplateTile(Templates.Template t)
        {
            Bitmap thumb = null;
            try { var p = Templates.Apply(t, new Project { Style = _p.Style.Clone() }); thumb = Templates.Thumb(p, 118); }
            catch (Exception ex) { Log.Write("Template " + t.Name, ex); }
            var tile = new TemplateTile(t.Name, thumb) { Margin = new Padding(3) };
            tile.Click += (s, e) =>
            {
                var m = new ContextMenuStrip();
                m.Items.Add(new ToolStripMenuItem("Use on this page", null, (s2, e2) => UseTemplate(t, false)) { Font = new Font(m.Font, FontStyle.Bold) });
                m.Items.Add("Add as a new page", null, (s2, e2) => UseTemplate(t, true));
                if (t.File != null)
                {
                    m.Items.Add(new ToolStripSeparator());
                    m.Items.Add("Delete this template", null, (s2, e2) =>
                    {
                        if (MessageBox.Show(this, "Delete the template \"" + t.Name + "\"?", "Elhattab Montage", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                        try { File.Delete(t.File); } catch { }
                        RebuildTemplates();
                    });
                }
                m.Closed += (s2, e2) => BeginInvoke(new Action(() => m.Dispose()));
                m.Show(tile, new Point(tile.Width / 2, tile.Height / 2));
            };
            return tile;
        }

        public void UseTemplate(Templates.Template t, bool newPage)
        {
            Project made;
            try { made = Templates.Apply(t, newPage ? new Project { Style = _p.Style.Clone() } : _p); }
            catch (Exception ex) { Log.Write("Template failed", ex); Status("Could not use that template: " + ex.Message); return; }
            BeginChange("template" + DateTime.Now.Ticks);
            if (newPage) { _doc.Pages.Insert(_page + 1, made); _page++; }
            else _doc.Pages[_page] = made;
            _view.Project = _p;
            _view.Selected = -1; _view.SelectedItem = -1;
            RebuildLayouts();
            RebuildPages();
            AfterChange(false);
            Status("Template \"" + t.Name + "\" used. Click any text to change it; Undo takes the template back.");
        }

        void SaveAsTemplate()
        {
            var name = Ask("Name for this template", "My template");
            if (string.IsNullOrWhiteSpace(name)) return;
            try { Templates.SaveOwn(_p, name); RebuildTemplates(); Status("Saved as the template \"" + name.Trim() + "\"."); }
            catch (Exception ex) { Log.Write("Save template failed", ex); Status("Could not save the template: " + ex.Message); }
        }

        // ---------- text ----------

        Control BuildTextTab()
        {
            var f = TabFlow();
            SectionHead(f, "Add text");
            BigButton(f, "Add a heading", 22f, () => AddItem(Item.NewText("Add a heading", 90)));
            BigButton(f, "Add a subheading", 15f, () => AddItem(Item.NewText("Add a subheading", 55)));
            BigButton(f, "Add a little body text", 10f, () => AddItem(Item.NewText("Add a little body text", 36, false)));
            SectionHead(f, "Ready-made");
            ButtonRow(f, B("BEFORE tag", () => AddItem(TagItem("BEFORE", Templates.Green))), B("AFTER tag", () => AddItem(TagItem("AFTER", Templates.Gold))));
            ButtonRow(f, B("قبل", () => AddItem(TagItem("قبل", Templates.Green))), B("بعد", () => AddItem(TagItem("بعد", Templates.Gold))), B("Step 1", () => AddItem(TagItem("Step 1", Templates.Green))));
            ButtonRow(f, B("Name and handle", () => { string n, h; Templates.NameAndHandle(out n, out h); var it = Item.NewText(n + "\n" + h, 36); it.Color = Color.White.ToArgb(); it.Shadow = true; AddItem(it); }),
                         B("Phone number", () => AddItem(Item.NewText("01X XXXX XXXX", 46))));
            ButtonRow(f, B("Title with outline", () => { var it = Item.NewText("Case of the week", 80); it.Color = Color.White.ToArgb(); it.Outline = 6; it.OutlineColor = Templates.Green.ToArgb(); AddItem(it); }),
                         B("Text on a box", () => { var it = Item.NewText("Book your visit", 44); it.Color = Color.White.ToArgb(); it.BoxColor = Templates.Green.ToArgb(); AddItem(it); }));
            f.Controls.Add(new Label { Text = "Double-click text on the picture to type in it. Arabic is written right to left by itself.", Width = RowW, Height = 50, ForeColor = Color.Gray, Margin = new Padding(0, 8, 0, 0) });
            return f;
        }

        static Item TagItem(string text, Color box)
        {
            var it = Item.NewText(text, 38);
            it.Color = Color.White.ToArgb();
            it.BoxColor = box.ToArgb();
            it.BoxRound = 34;
            it.W = 38 * text.Length * 0.78f + 60;
            return it;
        }

        void BigButton(FlowLayoutPanel f, string text, float size, Action a)
        {
            var b = new Button { Text = text, Width = RowW, Height = (int)(size * 2.2f + 14), Font = new Font("Segoe UI Semibold", size), Margin = new Padding(0, 2, 0, 4), TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand };
            b.Click += (s, e) => a();
            f.Controls.Add(b);
        }

        // ---------- elements ----------

        Control BuildElementsTab()
        {
            var f = TabFlow();
            SectionHead(f, "Shapes and arrows");
            var shapes = new FlowLayoutPanel { Width = RowW, AutoSize = true, MaximumSize = new Size(RowW, 0), Margin = new Padding(0) };
            foreach (ShapeKind k in Enum.GetValues(typeof(ShapeKind)))
            {
                var kk = k;
                var it = Item.NewShape(k);
                if (!it.IsLine) { it.StrokeWidth = 0; }
                shapes.Controls.Add(new ElementTile(it, ShapeName(k), () => AddItem(Item.NewShape(kk))));
            }
            f.Controls.Add(shapes);
            SectionHead(f, "Icons");
            var icons = new FlowLayoutPanel { Width = RowW, AutoSize = true, MaximumSize = new Size(RowW, 0), Margin = new Padding(0) };
            foreach (IconKind k in Enum.GetValues(typeof(IconKind)))
            {
                var kk = k;
                icons.Controls.Add(new ElementTile(Item.NewIcon(k), k.ToString(), () => AddItem(Item.NewIcon(kk))));
            }
            f.Controls.Add(icons);
            SectionHead(f, "Photos and logos");
            ButtonRow(f, B("Add a photo on top…", AddPhotoItem));
            ButtonRow(f, B("Clinic logo, white", () => AddLogo("builtin:logo-white")), B("Green and gold", () => AddLogo("builtin:logo-colour")));
            ButtonRow(f, B("Tooth mark", () => AddLogo("builtin:mark-white")), B("My own logo picture…", ChooseLogoItem));
            return f;
        }

        static string ShapeName(ShapeKind k)
        {
            switch (k)
            {
                case ShapeKind.Rect: return "Box";
                case ShapeKind.RoundRect: return "Rounded box";
                case ShapeKind.Ellipse: return "Circle";
                case ShapeKind.DoubleArrow: return "Double arrow";
                default: return k.ToString();
            }
        }

        // ---------- layers ----------

        Control BuildLayersTab()
        {
            var panel = new Panel { Padding = new Padding(12, 6, 8, 8) };
            var head = Head("Layers, top first");
            _layers = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 30, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
            _layers.DrawItem += DrawLayer;
            _layers.SelectedIndexChanged += (s, e) =>
            {
                if (_syncing || _layers.SelectedIndex < 0) return;
                int idx = _p.Items.Count - 1 - _layers.SelectedIndex;
                if (idx >= 0 && idx < _p.Items.Count) _view.SelectItem(idx);
            };
            _layers.MouseDoubleClick += (s, e) => { if (_view.CurrentItem != null) ItemDoubleClick(_view.SelectedItem); };
            _layersButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 112, Padding = new Padding(0, 6, 0, 0) };
            foreach (var b in new[]
            {
                B("Up", () => MoveItemLayer(1)), B("Down", () => MoveItemLayer(-1)), B("To top", () => MoveItemLayer(999)), B("To bottom", () => MoveItemLayer(-999)),
                B("Hide / show", ToggleHide), B("Lock / unlock", ToggleLock), B("Delete", DeleteItem)
            })
            {
                var act = b.Item2;
                var btn = new Button { Text = b.Item1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(0, 28), Margin = new Padding(0, 0, 5, 5), Cursor = Cursors.Hand };
                btn.Click += (s, e) => act();
                _layersButtons.Controls.Add(btn);
            }
            var note = new Label { Text = "The photo grid is always under everything. Locked items can't be moved on the picture: pick them here.", Dock = DockStyle.Bottom, Height = 46, ForeColor = Color.Gray };
            panel.Controls.Add(_layers);
            panel.Controls.Add(note);
            panel.Controls.Add(_layersButtons);
            panel.Controls.Add(head);
            return panel;
        }

        void DrawLayer(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            int idx = _p.Items.Count - 1 - e.Index;
            var it = idx >= 0 && idx < _p.Items.Count ? _p.Items[idx] : null;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(sel ? Color.FromArgb(225, 238, 252) : Color.White)) e.Graphics.FillRectangle(b, e.Bounds);
            if (it == null) return;
            // small picture of the item
            var pic = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 3, 24, 24);
            using (var pb = new SolidBrush(Color.FromArgb(236, 238, 242))) e.Graphics.FillRectangle(pb, pic);
            ElementTile.DrawItemIn(e.Graphics, it, pic);
            var text = it.Title + (it.Hidden ? "   (hidden)" : "") + (it.Locked ? "   (locked)" : "");
            TextRenderer.DrawText(e.Graphics, text, _layers.Font, new Rectangle(e.Bounds.X + 34, e.Bounds.Y, e.Bounds.Width - 36, e.Bounds.Height),
                it.Hidden ? Color.Gray : Color.FromArgb(30, 30, 30), TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        void RefreshLayers()
        {
            if (_layers == null || !_layers.Visible && _tab != "Layers") return;
            bool was = _syncing; _syncing = true;
            try
            {
                _layers.BeginUpdate();
                int n = _p.Items.Count;
                while (_layers.Items.Count > n) _layers.Items.RemoveAt(_layers.Items.Count - 1);
                while (_layers.Items.Count < n) _layers.Items.Add("");
                for (int i = 0; i < n; i++) _layers.Items[i] = _p.Items[n - 1 - i].Title + i;
                _layers.SelectedIndex = _view.SelectedItem >= 0 && _view.SelectedItem < n ? n - 1 - _view.SelectedItem : -1;
                _layers.EndUpdate();
                _layers.Invalidate();
            }
            finally { _syncing = was; }
        }

        // ---------- background ----------

        Control BuildBackgroundTab()
        {
            var f = TabFlow();
            Style S() { return _p.Style; }
            SectionHead(f, "Background of this page");
            Combo(f, "Kind", new[] { "One colour", "Two colours blended", "One of the photos, blurred" }, () => S().BackKind, i => S().BackKind = i);
            ColorRow(f, "Colour", () => S().BackColor, v => S().BackColor = v,
                new[] { Color.White, Color.Black, Templates.Cream, Templates.Green, Templates.Gold, Color.FromArgb(24, 44, 74) });
            ColorRow(f, "Second colour (for the blend)", () => S().BackColor2, v => S().BackColor2 = v,
                new[] { Templates.DarkGreen, Templates.Gold, Color.White, Color.Black, Color.FromArgb(24, 44, 74), Color.FromArgb(0, 128, 128) });
            Slider(f, "Blend direction", 0, 359, () => S().BackAngle, v => S().BackAngle = v, v => v + "°");
            Slider(f, "Photo to blur", 1, MaxPhotos, () => S().BlurPhoto + 1, v => S().BlurPhoto = v - 1);
            ButtonRow(f, B("Use this background on all pages", () =>
            {
                BeginChange("allback" + DateTime.Now.Ticks);
                foreach (var pg in _doc.Pages) { pg.Style.BackKind = S().BackKind; pg.Style.BackColor = S().BackColor; pg.Style.BackColor2 = S().BackColor2; pg.Style.BackAngle = S().BackAngle; }
                AfterChange(true);
                RebuildPages();
            }));
            return f;
        }

        // ================= right: the picked item =================

        void BuildItemPanel(FlowLayoutPanel f)
        {
            _itemTitle = new Label { Width = RowW, Height = 26, Font = new Font("Segoe UI Semibold", 11f), AutoEllipsis = true, Margin = new Padding(0, 2, 0, 2) };
            f.Controls.Add(_itemTitle);
            var done = new Button { Text = "← Back to page settings", Width = RowW, Height = 28, Margin = new Padding(0, 0, 0, 6), Cursor = Cursors.Hand };
            done.Click += (s, e) => _view.SelectItem(-1);
            f.Controls.Add(done);
            var row = ButtonRow(f, B("Duplicate", DuplicateItem), B("Delete", DeleteItem), B("Forward", () => MoveItemLayer(1)), B("Back", () => MoveItemLayer(-1)));
            var row2 = ButtonRow(f, B("Lock", ToggleLock));
            _lockBtn = row2.Controls.OfType<Button>().First();
            SectionHead(f, "Line up on the page");
            ButtonRow(f, B("Left", () => AlignItem("left")), B("Centre", () => AlignItem("centre")), B("Right", () => AlignItem("right")));
            ButtonRow(f, B("Top", () => AlignItem("top")), B("Middle", () => AlignItem("middle")), B("Bottom", () => AlignItem("bottom")));
            ISlider(f, "See-through", 10, 100, it => it.Opacity, (it, v) => it.Opacity = v, v => v + "%");
            ISlider(f, "Turn", -180, 180, it => (int)Math.Round(it.Rotation), (it, v) => it.Rotation = v, v => v + "°");

            // text
            _secText = Section(f);
            SectionHead(_secText, "Text");
            IText(_secText, null, it => it.Text, (it, v) => it.Text = v);
            ICombo(_secText, "Font", ItemRenderer.Fonts, it => Array.IndexOf(ItemRenderer.Fonts, it.Font), (it, i) => it.Font = ItemRenderer.Fonts[i]);
            ISlider(_secText, "Size", 10, 400, it => (int)Math.Round(it.FontSize), (it, v) => it.FontSize = v);
            ISlider(_secText, "Box width", 60, 1000, it => (int)Math.Round(it.W), (it, v) => it.W = v);
            ICheck(_secText, "Bold", it => it.Bold, (it, v) => it.Bold = v);
            ICheck(_secText, "Italic", it => it.Italic, (it, v) => it.Italic = v);
            ICombo(_secText, "Line up the lines", new[] { "Left", "Centre", "Right" }, it => (int)it.Align, (it, i) => it.Align = (TextAlign)i);
            ISlider(_secText, "Space between lines", 70, 220, it => it.LineSpacing, (it, v) => it.LineSpacing = v, v => v + "%");
            IColor(_secText, "Colour", it => it.Color, (it, v) => it.Color = v, TextColours, false);
            ISlider(_secText, "Outline", 0, 30, it => (int)Math.Round(it.Outline), (it, v) => it.Outline = v);
            IColor(_secText, "Outline colour", it => it.OutlineColor, (it, v) => it.OutlineColor = v, TextColours, false);
            ICheck(_secText, "Soft shadow", it => it.Shadow, (it, v) => it.Shadow = v);
            IColor(_secText, "Box behind the text", it => it.BoxColor, (it, v) => it.BoxColor = v, FillColours, true);
            ISlider(_secText, "Box corners", 0, 120, it => (int)Math.Round(it.BoxRound), (it, v) => it.BoxRound = v);

            // shape
            _secShape = Section(f);
            SectionHead(_secShape, "Shape");
            var shapeNames = Enum.GetValues(typeof(ShapeKind)).Cast<ShapeKind>().Select(ShapeName).ToArray();
            ICombo(_secShape, "Kind", shapeNames, it => (int)it.Shape, (it, i) => { bool wasLine = it.IsLine; it.Shape = (ShapeKind)i; if (it.IsLine && !wasLine && it.StrokeWidth <= 0) it.StrokeWidth = 12; });
            IColor(_secShape, "Fill", it => it.Fill, (it, v) => it.Fill = v, FillColours, true);
            IColor(_secShape, "Line colour", it => it.Stroke, (it, v) => it.Stroke = v, FillColours, false);
            ISlider(_secShape, "Line width", 0, 60, it => (int)Math.Round(it.StrokeWidth), (it, v) => it.StrokeWidth = v);
            ICheck(_secShape, "Dashed line", it => it.Dashed, (it, v) => it.Dashed = v);
            ISlider(_secShape, "Rounded corners", 0, 200, it => (int)Math.Round(it.Round), (it, v) => it.Round = v);

            // icon
            _secIcon = Section(f);
            SectionHead(_secIcon, "Icon");
            ICombo(_secIcon, "Icon", Enum.GetNames(typeof(IconKind)), it => (int)it.Icon, (it, i) => it.Icon = (IconKind)i);
            IColor(_secIcon, "Colour", it => it.Fill, (it, v) => it.Fill = v, FillColours, false);

            // photo
            _secPhoto = Section(f);
            SectionHead(_secPhoto, "Photo");
            ButtonRow(_secPhoto, B("Edit photo: light, colour, crop…", EditItemPhoto));
            ButtonRow(_secPhoto, B("Zoom +", () => ItemSlot(s => s.Zoom = Math.Min(8f, s.Zoom * 1.25f))), B("Zoom −", () => ItemSlot(s => s.Zoom = Math.Max(0.3f, s.Zoom / 1.25f))),
                                  B("Turn ⟳", () => ItemSlot(s => { s.Turns = (s.Turns + 1) % 4; s.PanX = s.PanY = 0; })), B("Mirror", () => ItemSlot(s => s.Flip = !s.Flip)));
            ButtonRow(_secPhoto, B("Change photo…", ChangeItemPhoto), B("Put it in the grid", PhotoItemToGrid));
            ICombo(_secPhoto, "Frame", new[] { "Box", "Rounded box", "Circle" }, it => it.Shape == ShapeKind.Ellipse ? 2 : it.Shape == ShapeKind.RoundRect ? 1 : 0,
                   (it, i) => it.Shape = i == 2 ? ShapeKind.Ellipse : i == 1 ? ShapeKind.RoundRect : ShapeKind.Rect);
            ISlider(_secPhoto, "Rounded corners", 0, 200, it => (int)Math.Round(it.Round), (it, v) => it.Round = v);
            ISlider(_secPhoto, "Border", 0, 60, it => (int)Math.Round(it.Border), (it, v) => it.Border = v);
            IColor(_secPhoto, "Border colour", it => it.BorderColor, (it, v) => it.BorderColor = v, FillColours, false);
            f.Controls.Add(new Label { Text = "Mouse wheel on the photo zooms it; drag the round handle to turn it.", Width = RowW, Height = 34, ForeColor = Color.Gray });

            // logo
            _secLogo = Section(f);
            SectionHead(_secLogo, "Logo");
            var logoChoices = Renderer.BuiltInLogos.Select(x => x.Item2).Concat(new[] { "My own picture…" }).ToArray();
            ICombo(_secLogo, "Picture", logoChoices, it => { int i = Array.FindIndex(Renderer.BuiltInLogos, x => x.Item1 == it.LogoPath); return i >= 0 ? i : logoChoices.Length - 1; },
                   (it, i) =>
                   {
                       if (i < Renderer.BuiltInLogos.Length) { it.LogoPath = Renderer.BuiltInLogos[i].Item1; it.H = it.W * ItemRenderer.LogoAspect(it.LogoPath); }
                       else BeginInvoke(new Action(ChangeLogoPicture));
                   });
        }

        static FlowLayoutPanel Section(FlowLayoutPanel parent)
        {
            var s = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
            parent.Controls.Add(s);
            return s;
        }

        // item rows: like the page rows, but they change the picked item
        void ItemChange(string key, Action<Item> a)
        {
            var it = _view.CurrentItem;
            if (it == null) return;
            BeginChange(key);
            a(it);
            AfterChange(false);
        }

        void ISlider(FlowLayoutPanel f, string text, int min, int max, Func<Item, int> get, Action<Item, int> set, Func<int, string> show = null)
        {
            var label = new Label { Width = RowW, Height = 18, Margin = new Padding(0, 4, 0, 0) };
            var bar = new TrackBar { Minimum = min, Maximum = max, TickStyle = TickStyle.None, Width = RowW, Height = 30, Margin = new Padding(0), SmallChange = 1, LargeChange = Math.Max(1, (max - min) / 10), AutoSize = false };
            Func<int, string> fmt = show ?? (v => v.ToString());
            bar.ValueChanged += (s, e) =>
            {
                label.Text = text + ": " + fmt(bar.Value);
                if (_syncing) return;
                ItemChange("islider:" + text, it => set(it, bar.Value));
            };
            _itemSyncs.Add(() => { var it = _view.CurrentItem; if (it == null) return; bar.Value = Math.Max(min, Math.Min(max, get(it))); label.Text = text + ": " + fmt(bar.Value); });
            f.Controls.Add(label); f.Controls.Add(bar);
        }

        void ICheck(FlowLayoutPanel f, string text, Func<Item, bool> get, Action<Item, bool> set)
        {
            var c = new CheckBox { Text = text, Width = RowW, Height = 24, Margin = new Padding(0, 2, 0, 0) };
            c.CheckedChanged += (s, e) => { if (_syncing) return; ItemChange("icheck" + DateTime.Now.Ticks, it => set(it, c.Checked)); };
            _itemSyncs.Add(() => { var it = _view.CurrentItem; if (it != null) c.Checked = get(it); });
            f.Controls.Add(c);
        }

        void ICombo(FlowLayoutPanel f, string text, string[] items, Func<Item, int> get, Action<Item, int> set)
        {
            if (text != null) f.Controls.Add(new Label { Text = text, Width = RowW, Height = 18, Margin = new Padding(0, 4, 0, 0) });
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = RowW, Margin = new Padding(0, 2, 0, 2) };
            c.Items.AddRange(items);
            c.SelectedIndexChanged += (s, e) => { if (_syncing || c.SelectedIndex < 0) return; ItemChange("icombo" + DateTime.Now.Ticks, it => set(it, c.SelectedIndex)); };
            _itemSyncs.Add(() => { var it = _view.CurrentItem; if (it == null) return; int i = get(it); c.SelectedIndex = i >= 0 && i < c.Items.Count ? i : -1; });
            f.Controls.Add(c);
        }

        void IText(FlowLayoutPanel f, string text, Func<Item, string> get, Action<Item, string> set)
        {
            if (text != null) f.Controls.Add(new Label { Text = text, Width = RowW, Height = 18, Margin = new Padding(0, 4, 0, 0) });
            var t = new TextBox { Width = RowW, Multiline = true, Height = 62, Margin = new Padding(0, 2, 0, 2), AcceptsReturn = true, ScrollBars = ScrollBars.Vertical };
            t.TextChanged += (s, e) => { if (_syncing) return; ItemChange("itext" + _view.SelectedItem, it => set(it, t.Text.Replace("\r", ""))); };
            _itemSyncs.Add(() =>
            {
                var it = _view.CurrentItem; if (it == null) return;
                string v = (get(it) ?? "").Replace("\r", "").Replace("\n", "\r\n");
                if (t.Text != v) t.Text = v;
                t.RightToLeft = ItemRenderer.IsRtl(v) ? RightToLeft.Yes : RightToLeft.No;
            });
            f.Controls.Add(t);
        }

        void IColor(FlowLayoutPanel f, string text, Func<Item, int> get, Action<Item, int> set, Color[] swatches, bool allowNone)
        {
            f.Controls.Add(new Label { Text = text, Width = RowW, Height = 18, Margin = new Padding(0, 4, 0, 0) });
            var row = new FlowLayoutPanel { Width = RowW, Height = 32, Margin = new Padding(0, 2, 0, 2), WrapContents = false };
            var pick = new Button { Width = 40, Height = 26, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 1, 8, 0), Cursor = Cursors.Hand };
            new ToolTip().SetToolTip(pick, "Choose any colour");
            pick.Click += (s, e) =>
            {
                var it = _view.CurrentItem; if (it == null) return;
                var cur = Color.FromArgb(get(it));
                using (var d = new ColorDialog { Color = Color.FromArgb(255, cur), FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK) ItemChange("icolor" + DateTime.Now.Ticks, x => set(x, d.Color.ToArgb()));
            };
            row.Controls.Add(pick);
            if (allowNone)
            {
                var none = new Button { Width = 24, Height = 24, FlatStyle = FlatStyle.Flat, BackColor = Color.White, Text = "∅", Font = new Font("Segoe UI", 8f), Padding = new Padding(0), Margin = new Padding(2, 2, 2, 0), Cursor = Cursors.Hand };
                new ToolTip().SetToolTip(none, "None");
                none.Click += (s, e) => ItemChange("icolor" + DateTime.Now.Ticks, x => set(x, 0));
                row.Controls.Add(none);
            }
            foreach (var c in swatches.Take(allowNone ? 5 : 6))
            {
                var cc = c;
                var sw = new Button { Width = 24, Height = 24, FlatStyle = FlatStyle.Flat, BackColor = c, Margin = new Padding(2, 2, 2, 0), Cursor = Cursors.Hand };
                sw.FlatAppearance.BorderColor = Color.FromArgb(170, 170, 170);
                sw.Click += (s, e) => ItemChange("icolor" + DateTime.Now.Ticks, x => set(x, cc.ToArgb()));
                row.Controls.Add(sw);
            }
            _itemSyncs.Add(() =>
            {
                var it = _view.CurrentItem; if (it == null) return;
                var col = Color.FromArgb(get(it));
                pick.BackColor = col.A == 0 ? Color.White : Color.FromArgb(255, col);
                pick.Text = col.A == 0 ? "∅" : "";
            });
            f.Controls.Add(row);
        }

        void SyncItemPanel()
        {
            var it = _view.CurrentItem;
            bool has = it != null;
            if (_itemFlow.Visible != has)
            {
                _rightPanel.SuspendLayout();
                _itemFlow.Visible = has;
                _pageFlow.Visible = !has;
                _rightPanel.AutoScrollPosition = new Point(0, 0);
                _rightPanel.ResumeLayout();
            }
            if (has)
            {
                _itemTitle.Text = it.Title;
                _lockBtn.Text = it.Locked ? "Unlock" : "Lock";
                _secText.Visible = it.Kind == ItemKind.Text;
                _secShape.Visible = it.Kind == ItemKind.Shape;
                _secIcon.Visible = it.Kind == ItemKind.Icon;
                _secPhoto.Visible = it.Kind == ItemKind.Photo;
                _secLogo.Visible = it.Kind == ItemKind.Logo;
                foreach (var a in _itemSyncs) { try { a(); } catch { } }
            }
            if (_freeBtn != null)
            {
                bool free = _p.Slots.Count == 0;
                _freeBtn.BackColor = free ? Renderer.Accent : Color.White;
                _freeBtn.ForeColor = free ? Color.White : Color.FromArgb(40, 40, 40);
            }
            RefreshLayers();
        }

        // ================= doing things to items =================

        /// <summary>Adds an item on this page and picks it. New text opens for typing.</summary>
        public void AddItem(Item it)
        {
            _view.EndTextEdit();
            BeginChange("additem" + DateTime.Now.Ticks);
            // a little offset when the middle already has something
            if (Math.Abs(it.X - 0.5f) < 0.001f && Math.Abs(it.Y - 0.5f) < 0.001f)
            {
                int same = _p.Items.Count(o => Math.Abs(o.X - 0.5f) < 0.05f && Math.Abs(o.Y - 0.5f) < 0.05f);
                it.X += 0.03f * (same % 5); it.Y += 0.03f * (same % 5);
            }
            _p.Items.Add(it);
            AfterChange(false);
            _view.SelectItem(_p.Items.Count - 1);
            if (it.Kind == ItemKind.Text && !Program.Testing) _view.BeginTextEdit(_p.Items.Count - 1);
        }

        public void DeleteItem()
        {
            int i = _view.SelectedItem;
            if (i < 0 || i >= _p.Items.Count) return;
            _view.EndTextEdit();
            BeginChange("delitem" + DateTime.Now.Ticks);
            _p.Items.RemoveAt(i);
            _view.SelectedItem = -1;
            AfterChange(false);
            Status("Deleted. Undo (Ctrl+Z) brings it back.");
        }

        public void DuplicateItem()
        {
            var it = _view.CurrentItem; if (it == null) return;
            var c = it.Clone();
            c.X = Math.Min(0.97f, c.X + 0.03f); c.Y = Math.Min(0.97f, c.Y + 0.03f); c.Locked = false;
            _view.EndTextEdit();
            BeginChange("dupitem" + DateTime.Now.Ticks);
            _p.Items.Insert(_view.SelectedItem + 1, c);
            AfterChange(false);
            _view.SelectItem(_view.SelectedItem + 1);
        }

        /// <summary>Moves the picked item up (+) or down (−) in the stack; ±999 to the top or bottom.</summary>
        public void MoveItemLayer(int delta)
        {
            int i = _view.SelectedItem;
            if (i < 0 || i >= _p.Items.Count) return;
            int to = Math.Max(0, Math.Min(_p.Items.Count - 1, i + delta));
            if (to == i) return;
            BeginChange("layer" + DateTime.Now.Ticks);
            var it = _p.Items[i];
            _p.Items.RemoveAt(i);
            _p.Items.Insert(to, it);
            _view.SelectedItem = to;
            AfterChange(false);
        }

        void ToggleLock() { ItemChange("lock" + DateTime.Now.Ticks, it => it.Locked = !it.Locked); }
        void ToggleHide() { ItemChange("hide" + DateTime.Now.Ticks, it => it.Hidden = !it.Hidden); }

        public void AlignItem(string how)
        {
            var it = _view.CurrentItem; if (it == null) return;
            var st = _p.Style;
            var b = ItemRenderer.Bounds(it, st);
            float m = st.Margin * st.Unit;
            ItemChange("align" + DateTime.Now.Ticks, x =>
            {
                switch (how)
                {
                    case "left": x.X += (m - b.Left) / st.Width; break;
                    case "right": x.X += (st.Width - m - b.Right) / st.Width; break;
                    case "centre": x.X = 0.5f; break;
                    case "top": x.Y += (m - b.Top) / st.Height; break;
                    case "bottom": x.Y += (st.Height - m - b.Bottom) / st.Height; break;
                    case "middle": x.Y = 0.5f; break;
                }
            });
        }

        void NudgeItem(int dx, int dy, bool big)
        {
            var it = _view.CurrentItem; if (it == null || it.Locked) return;
            float step = (big ? 10f : 1f) / Math.Max(0.01f, _view.ViewScale);
            ItemChange("inudge", x => { x.X += dx * step / _p.Style.Width; x.Y += dy * step / _p.Style.Height; });
        }

        void CopyItem() { var it = _view.CurrentItem; if (it != null) { _clip = it.Clone(); Status("Copied. Ctrl+V puts it on any page."); } }

        void PasteItem()
        {
            if (_clip == null) return;
            var c = _clip.Clone();
            c.X = Math.Min(0.97f, c.X + 0.02f); c.Y = Math.Min(0.97f, c.Y + 0.02f);
            _clip = c.Clone();
            AddItemQuiet(c);
        }

        void AddItemQuiet(Item c)
        {
            _view.EndTextEdit();
            BeginChange("paste" + DateTime.Now.Ticks);
            _p.Items.Add(c);
            AfterChange(false);
            _view.SelectItem(_p.Items.Count - 1);
        }

        bool ItemKey(Keys k)
        {
            switch (k)
            {
                case Keys.Delete: case Keys.Back: DeleteItem(); return true;
                case Keys.Control | Keys.D: DuplicateItem(); return true;
                case Keys.Control | Keys.C: CopyItem(); return true;
                case Keys.Escape: _view.SelectItem(-1); return true;
                case Keys.Control | Keys.OemCloseBrackets: MoveItemLayer(1); return true;
                case Keys.Control | Keys.OemOpenBrackets: MoveItemLayer(-1); return true;
                case Keys.Control | Keys.L: ToggleLock(); return true;
                case Keys.Enter: case Keys.F2:
                    if (_view.CurrentItem.Kind == ItemKind.Text) { _view.BeginTextEdit(_view.SelectedItem); return true; }
                    return false;
                case Keys.E: if (_view.CurrentItem.Kind == ItemKind.Photo) { EditItemPhoto(); return true; } return true;
                case Keys.Left: NudgeItem(-1, 0, false); return true;
                case Keys.Right: NudgeItem(1, 0, false); return true;
                case Keys.Up: NudgeItem(0, -1, false); return true;
                case Keys.Down: NudgeItem(0, 1, false); return true;
                case Keys.Shift | Keys.Left: NudgeItem(-1, 0, true); return true;
                case Keys.Shift | Keys.Right: NudgeItem(1, 0, true); return true;
                case Keys.Shift | Keys.Up: NudgeItem(0, -1, true); return true;
                case Keys.Shift | Keys.Down: NudgeItem(0, 1, true); return true;
            }
            return false;
        }

        void ShowItemMenu(int i, Point screen)
        {
            var it = i >= 0 && i < _p.Items.Count ? _p.Items[i] : null;
            if (it == null) return;
            var m = new ContextMenuStrip();
            if (it.Kind == ItemKind.Text) m.Items.Add(new ToolStripMenuItem("Type in it\tEnter", null, (s, e) => _view.BeginTextEdit(i)) { Font = new Font(m.Font, FontStyle.Bold) });
            if (it.Kind == ItemKind.Photo) m.Items.Add(new ToolStripMenuItem("Edit photo: light, colour, crop…\tE", null, (s, e) => EditItemPhoto()) { Font = new Font(m.Font, FontStyle.Bold) });
            m.Items.Add("Duplicate\tCtrl+D", null, (s, e) => DuplicateItem());
            m.Items.Add("Copy\tCtrl+C", null, (s, e) => CopyItem());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Bring forward\tCtrl+]", null, (s, e) => MoveItemLayer(1));
            m.Items.Add("Send backward\tCtrl+[", null, (s, e) => MoveItemLayer(-1));
            m.Items.Add("Bring to the top", null, (s, e) => MoveItemLayer(999));
            m.Items.Add("Send to the bottom", null, (s, e) => MoveItemLayer(-999));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Centre on the page", null, (s, e) => { AlignItem("centre"); AlignItem("middle"); });
            m.Items.Add(it.Locked ? "Unlock\tCtrl+L" : "Lock\tCtrl+L", null, (s, e) => ToggleLock());
            m.Items.Add("Hide", null, (s, e) => ToggleHide());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Delete\tDel", null, (s, e) => DeleteItem());
            m.Closed += (s, e) => BeginInvoke(new Action(() => m.Dispose()));
            m.Show(screen);
        }

        void ShowPageMenu(Point screen)
        {
            var at = _view.PagePoint(_view.PointToClient(screen));
            var m = new ContextMenuStrip();
            m.Items.Add(new ToolStripMenuItem("Add text here", null, (s, e) =>
            {
                var it = Item.NewText("Your text", 60);
                it.X = at.X / _p.Style.Width; it.Y = at.Y / _p.Style.Height;
                AddItem(it);
            }) { Font = new Font(m.Font, FontStyle.Bold) });
            var paste = m.Items.Add("Paste\tCtrl+V", null, (s, e) => PasteItem());
            paste.Enabled = _clip != null;
            m.Items.Add("Add a photo on top…", null, (s, e) => AddPhotoItem());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Templates…", null, (s, e) => ShowTab("Templates"));
            m.Items.Add("Background…", null, (s, e) => ShowTab("Background"));
            m.Closed += (s, e) => BeginInvoke(new Action(() => m.Dispose()));
            m.Show(screen);
        }

        void ItemDoubleClick(int i)
        {
            var it = i >= 0 && i < _p.Items.Count ? _p.Items[i] : null;
            if (it == null) return;
            if (it.Kind == ItemKind.Photo) EditItemPhoto();
            else if (it.Kind == ItemKind.Text) _view.BeginTextEdit(i);
            else if (it.Kind == ItemKind.Logo) ChangeLogoPicture();
        }

        void ItemSlot(Action<Slot> a)
        {
            var it = _view.CurrentItem;
            if (it == null || it.Slot == null) return;
            ItemChange("islot" + DateTime.Now.Ticks, x => a(x.Slot));
        }

        void EditItemPhoto()
        {
            var it = _view.CurrentItem;
            if (it == null || it.Slot == null || it.Slot.Photo == null) return;
            using (var ed = new EditorForm(it.Slot.Photo, it.Slot.Edit, false, _p.Style.JpegQuality))
            {
                if (ed.ShowDialog(this) != DialogResult.OK) return;
                if (ed.Edit.Key == it.Slot.Edit.Key) return;
                ItemChange("iedit" + DateTime.Now.Ticks, x => x.Slot.Edit = ed.Edit.Clone());
                Status("Photo edited. Undo (Ctrl+Z) takes the edit back.");
            }
        }

        Photo PickPhoto(string title)
        {
            using (var d = new OpenFileDialog { Title = title, InitialDirectory = LastOpenDir, Filter = "Photos|" + string.Join(";", Photo.Extensions.Select(x => "*" + x)) + "|All files|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return null;
                LastOpenDir = Path.GetDirectoryName(d.FileName);
                Cursor = Cursors.WaitCursor;
                try { return Photo.Load(d.FileName); }
                catch (Exception ex)
                {
                    Log.Write("Could not open " + d.FileName, ex);
                    MessageBox.Show(this, "This file could not be opened as a photo:\n" + ex.Message, "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return null;
                }
                finally { Cursor = Cursors.Default; }
            }
        }

        void AddPhotoItem()
        {
            var ph = PickPhoto("Choose a photo to put on top");
            if (ph != null) AddItem(Item.NewPhoto(ph));
        }

        void ChangeItemPhoto()
        {
            var it = _view.CurrentItem; if (it == null || it.Slot == null) return;
            var ph = PickPhoto("Choose another photo");
            if (ph == null) return;
            ItemChange("iphoto" + DateTime.Now.Ticks, x => { x.Slot.Photo = ph; x.Slot.Edit = new PhotoEdit(); x.Slot.ResetCrop(); x.Slot.Turns = 0; x.Slot.Flip = false; });
        }

        /// <summary>Moves a photo item into the first empty grid place (or a new one).</summary>
        void PhotoItemToGrid()
        {
            var it = _view.CurrentItem; if (it == null || it.Slot == null || it.Slot.Photo == null) return;
            int at = _p.Slots.FindIndex(x => x.Photo == null);
            if (at < 0 && _p.Slots.Count >= MaxPhotos) { Status("The grid already has 12 photos."); return; }
            BeginChange("togrid" + DateTime.Now.Ticks);
            string oldName = _p.Layout.Name;
            if (at < 0) { _p.Slots.Add(new Slot()); at = _p.Slots.Count - 1; FitLayoutToCount(oldName); }
            var s = it.Slot.Clone(); s.ResetCrop(); s.Fit = _p.Style.FitNewPhotos;
            _p.Slots[at] = s;
            _p.Items.RemoveAt(_view.SelectedItem);
            _view.SelectedItem = -1;
            _view.Selected = at;
            AfterChange(false);
        }

        void AddLogo(string path)
        {
            var it = Item.NewLogo(path);
            it.H = it.W * ItemRenderer.LogoAspect(path);
            AddItem(it);
        }

        string PickLogoFile()
        {
            using (var d = new OpenFileDialog { Title = "Choose your logo (a PNG with a clear background looks best)", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif", InitialDirectory = LastOpenDir })
                return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
        }

        void ChooseLogoItem() { var f = PickLogoFile(); if (f != null) AddLogo(f); }

        void ChangeLogoPicture()
        {
            var f = PickLogoFile();
            if (f == null) { SyncControls(); return; }
            ItemChange("ilogo" + DateTime.Now.Ticks, it => { it.LogoPath = f; it.H = it.W * ItemRenderer.LogoAspect(f); });
        }

        // ---------- the 1.x title, name and logo as movable items ----------

        static PointF CornerCentre(Corner c, Style st, float w, float h, float inset)
        {
            float x, y;
            switch (c)
            {
                case Corner.TopLeft: x = inset + w / 2; y = inset + h / 2; break;
                case Corner.TopRight: x = st.Width - inset - w / 2; y = inset + h / 2; break;
                case Corner.BottomLeft: x = inset + w / 2; y = st.Height - inset - h / 2; break;
                case Corner.Center: x = st.Width / 2f; y = st.Height / 2f; break;
                default: x = st.Width - inset - w / 2; y = st.Height - inset - h / 2; break;
            }
            return new PointF(x, y);
        }

        /// <summary>The style's name and logo as free items (the style itself is not changed).</summary>
        public static List<Item> WatermarkItems(Style from, Style page)
        {
            var list = new List<Item>();
            float u = page.Unit;
            if (!string.IsNullOrWhiteSpace(from.Watermark))
            {
                var it = Item.NewText(from.Watermark.Trim().Replace("\r", ""), from.WatermarkSize);
                it.Color = from.WatermarkColor;
                it.Shadow = from.WatermarkShadow;
                it.Opacity = Math.Max(10, from.WatermarkOpacity);
                it.Align = from.WatermarkCorner == Corner.BottomLeft || from.WatermarkCorner == Corner.TopLeft ? TextAlign.Left
                         : from.WatermarkCorner == Corner.Center ? TextAlign.Center : TextAlign.Right;
                it.Name = "My name";
                it.W = Math.Max(200, from.WatermarkSize * from.Watermark.Replace("\r", "").Split('\n').Max(x => x.Length) * 0.62f);
                var size = ItemRenderer.Size(it, page);
                var c = CornerCentre(from.WatermarkCorner, page, size.Width, size.Height, Math.Max(page.Margin * u, 0) + from.WatermarkSize * u * 0.7f);
                it.X = c.X / page.Width; it.Y = c.Y / page.Height;
                list.Add(it);
            }
            if (!string.IsNullOrEmpty(from.LogoPath))
            {
                var lg = Item.NewLogo(from.LogoPath);
                float wpx = from.LogoSize / 1000f * page.Width;
                lg.W = wpx / u;
                lg.H = lg.W * ItemRenderer.LogoAspect(from.LogoPath);
                lg.Opacity = Math.Max(10, from.LogoOpacity);
                var c = CornerCentre(from.LogoCorner, page, wpx, lg.H * u, Math.Max(page.Margin * u, 0) + 20 * u);
                lg.X = c.X / page.Width; lg.Y = c.Y / page.Height;
                list.Add(lg);
            }
            return list;
        }

        void MakeWatermarkMovable()
        {
            var st = _p.Style;
            if (string.IsNullOrWhiteSpace(st.Watermark) && string.IsNullOrEmpty(st.LogoPath)) { Status("There is no name or logo on this page yet."); return; }
            BeginChange("wmitems" + DateTime.Now.Ticks);
            _p.Items.AddRange(WatermarkItems(st, st));
            st.Watermark = ""; st.LogoPath = "";
            AfterChange(true);
            _view.SelectItem(_p.Items.Count - 1);
            Status("Your name and logo can now be moved, resized and turned on the picture.");
        }

        void AddMyWatermarkItems()
        {
            var mine = new Style();
            UseMyWatermark(mine);
            BeginChange("mywm" + DateTime.Now.Ticks);
            _p.Items.AddRange(WatermarkItems(mine, _p.Style));
            AfterChange(false);
            _view.SelectItem(_p.Items.Count - 1);
        }

        void MakeTitleMovable()
        {
            var st = _p.Style;
            if (st.CaptionPlace == TextPlace.None || string.IsNullOrWhiteSpace(st.Caption)) { Status("Type a title first, or add a text box from the Text tab."); return; }
            RectangleF band; float top, bottom;
            Renderer.Area(_p, out band, out top, out bottom);
            float u = st.Unit, fpx = st.CaptionSize * u;
            var it = Item.NewText(st.Caption.Trim().Replace("\r", ""), st.CaptionSize, st.CaptionBold);
            it.Color = st.CaptionColor;
            it.W = (st.Width - 2 * fpx) / u;
            it.X = 0.5f; it.Y = (band.Y + band.Height / 2) / st.Height;
            BeginChange("titleitem" + DateTime.Now.Ticks);
            // keep the room the title had, so the photos stay where they were
            int room = (int)Math.Round(band.Height / u);
            if (st.CaptionPlace == TextPlace.Top) st.PadTop += Math.Max(0, room - st.Margin); else st.PadBottom += Math.Max(0, room - st.Margin);
            st.Caption = ""; st.CaptionPlace = TextPlace.None;
            _p.Items.Add(it);
            AfterChange(true);
            _view.SelectItem(_p.Items.Count - 1);
            Status("The title is now a text box you can move, resize and style.");
        }

        // ================= pages =================

        FlowLayoutPanel _pagesFlow;
        readonly Timer _thumbTimer = new Timer { Interval = 450 };
        readonly List<PageTile> _pageTiles = new List<PageTile>();

        Control BuildPagesBar()
        {
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 128, BackColor = Color.FromArgb(46, 48, 54), Padding = new Padding(8, 6, 8, 4) };
            var tools = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 136, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Padding = new Padding(0, 4, 0, 0) };
            var tip = new ToolTip();
            foreach (var b in new[] { Tuple.Create("+ Page", "Add an empty page after this one", (Action)AddPage), Tuple.Create("Delete", "Delete this page", (Action)DeletePage),
                                      Tuple.Create("Duplicate", "Copy this page", (Action)DuplicatePage), Tuple.Create("◀", "Move this page left", (Action)(() => MovePage(-1))), Tuple.Create("▶", "Move this page right", (Action)(() => MovePage(1))) })
            {
                var act = b.Item3;
                var btn = new Button { Text = b.Item1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(30, 28), Margin = new Padding(0, 0, 4, 5), FlatStyle = FlatStyle.Flat, ForeColor = Color.White, Cursor = Cursors.Hand, BackColor = Color.FromArgb(66, 68, 76) };
                btn.FlatAppearance.BorderColor = Color.FromArgb(90, 92, 100);
                btn.Click += (s, e) => act();
                tip.SetToolTip(btn, b.Item2);
                tools.Controls.Add(btn);
            }
            _pagesFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true, FlowDirection = FlowDirection.LeftToRight };
            bar.Controls.Add(_pagesFlow);
            bar.Controls.Add(tools);
            _thumbTimer.Tick += (s, e) => { _thumbTimer.Stop(); RefreshPageThumb(_page); };
            return bar;
        }

        void PagesChanged() { _thumbTimer.Stop(); _thumbTimer.Start(); }

        void RebuildPages()
        {
            if (_pagesFlow == null) return;
            _pagesFlow.SuspendLayout();
            foreach (var t in _pageTiles) { _pagesFlow.Controls.Remove(t); t.Dispose(); }
            _pageTiles.Clear();
            for (int i = 0; i < _doc.Pages.Count; i++)
            {
                int ii = i;
                var t = new PageTile(i + 1) { Margin = new Padding(0, 0, 8, 0) };
                t.Click += (s, e) => GoPage(ii);
                _pageTiles.Add(t);
                _pagesFlow.Controls.Add(t);
                RefreshPageThumb(i);
            }
            _pagesFlow.ResumeLayout();
            MarkCurrentPage();
        }

        void MarkCurrentPage()
        {
            for (int i = 0; i < _pageTiles.Count; i++) { _pageTiles[i].On = i == _page; _pageTiles[i].Invalidate(); }
            if (_page < _pageTiles.Count) _pagesFlow.ScrollControlIntoView(_pageTiles[_page]);
        }

        void RefreshPageThumb(int i)
        {
            if (i < 0 || i >= _pageTiles.Count || i >= _doc.Pages.Count) return;
            try { _pageTiles[i].SetPicture(Templates.Thumb(_doc.Pages[i], 120)); } catch (Exception ex) { Log.Write("Page thumbnail", ex); }
        }

        public void GoPage(int i)
        {
            if (i < 0 || i >= _doc.Pages.Count) return;
            _view.EndTextEdit();
            if (i != _page) RefreshPageThumb(_page);
            _page = i;
            _view.Project = _p;
            _view.Selected = -1; _view.SelectedItem = -1;
            RebuildLayouts();
            _view.Redraw();
            SyncControls();
            MarkCurrentPage();
        }

        /// <summary>A new empty page after this one, with the same look (size, background, grid count).</summary>
        public void AddPage()
        {
            BeginChange("addpage" + DateTime.Now.Ticks);
            var st = _p.Style.Clone();
            st.Caption = ""; st.CaptionPlace = TextPlace.None;
            var np = new Project { Style = st, LayoutKey = _p.LayoutKey };
            for (int i = 0; i < Math.Max(1, _p.Slots.Count); i++) np.Slots.Add(new Slot());
            if (_p.Slots.Count == 0) np.Slots.Clear();
            _doc.Pages.Insert(_page + 1, np);
            _page++;
            AfterPagesChange();
            Status("Page " + (_page + 1) + " of " + _doc.Pages.Count + " added. Save picture saves every page.");
        }

        void DuplicatePage()
        {
            BeginChange("duppage" + DateTime.Now.Ticks);
            _doc.Pages.Insert(_page + 1, _p.Clone());
            _page++;
            AfterPagesChange();
        }

        void DeletePage()
        {
            if (_doc.Pages.Count <= 1) { Status("A montage needs at least one page. Use Start again to clear it."); return; }
            BeginChange("delpage" + DateTime.Now.Ticks);
            _doc.Pages.RemoveAt(_page);
            _page = Math.Min(_page, _doc.Pages.Count - 1);
            AfterPagesChange();
            Status("Page deleted. Undo brings it back.");
        }

        void MovePage(int d)
        {
            int to = _page + d;
            if (to < 0 || to >= _doc.Pages.Count) return;
            BeginChange("movepage" + DateTime.Now.Ticks);
            var p = _doc.Pages[_page];
            _doc.Pages.RemoveAt(_page);
            _doc.Pages.Insert(to, p);
            _page = to;
            AfterPagesChange();
        }

        void AfterPagesChange()
        {
            _view.EndTextEdit();
            _view.Project = _p;
            _view.Selected = -1; _view.SelectedItem = -1;
            RebuildLayouts();
            RebuildPages();
            AfterChange(false);
        }

        /// <summary>Every page has the picture size (and JPG quality) of the page on screen.</summary>
        void SameSizeAllPages()
        {
            var st = _p.Style;
            foreach (var pg in _doc.Pages)
                if (pg != _p) { pg.Style.Width = st.Width; pg.Style.Height = st.Height; pg.Style.SizeName = st.SizeName; pg.Style.JpegQuality = st.JpegQuality; }
        }

        /// <summary>Saves every page as its own picture: "name 1.jpg", "name 2.jpg"…</summary>
        public static List<string> SavePages(Document d, string dir, string baseName, string ext)
        {
            var list = new List<string>();
            for (int i = 0; i < d.Pages.Count; i++)
            {
                string path = Path.Combine(dir, baseName + " " + (i + 1) + ext);
                Renderer.Save(d.Pages[i], path);
                list.Add(path);
            }
            return list;
        }

        void SaveAllPagesDialog()
        {
            if (!ReadyToSave(_doc.Pages)) return;
            string dir = AppData.Get("saveDir");
            if (!Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            string ext = AppData.Get("saveExt", ".jpg") == ".png" ? ".png" : ".jpg";
            using (var dlg = new SaveFileDialog
            {
                Title = "Save all " + _doc.Pages.Count + " pages (a number is added to each)",
                Filter = "JPG pictures (smaller, for sharing)|*.jpg|PNG pictures (no quality loss)|*.png",
                FilterIndex = ext == ".png" ? 2 : 1,
                InitialDirectory = dir,
                FileName = _filePath != null ? Path.GetFileNameWithoutExtension(_filePath) : "Montage " + DateTime.Now.ToString("yyyy-MM-dd HH-mm"),
                AddExtension = true,
                OverwritePrompt = false
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string chosen = dlg.FileName;
                ext = dlg.FilterIndex == 2 ? ".png" : ".jpg";
                string baseName = Path.GetFileNameWithoutExtension(chosen);
                string folder = Path.GetDirectoryName(chosen);
                Cursor = Cursors.WaitCursor;
                try
                {
                    Status("Saving " + _doc.Pages.Count + " pages…"); Refresh();
                    var files = SavePages(_doc, folder, baseName, ext);
                    AppData.Set("saveDir", folder);
                    AppData.Set("saveExt", ext);
                    _lastSaved = files[0];
                    _status.IsLink = true;
                    _status.Text = "Saved " + files.Count + " pages in " + folder + "   (click to show them)";
                }
                catch (Exception ex)
                {
                    Log.Write("Save pages failed", ex);
                    Status("Could not save.");
                    MessageBox.Show(this, "The pictures could not be saved:\n" + ex.Message, "Elhattab Montage", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally { Cursor = Cursors.Default; }
            }
        }

        // for the self-test
        public void SelectItemForTest(int i) { _view.SelectItem(i); SyncControls(); }
        public void ShowTabForTest(string n) { ShowTab(n); }
    }

    // ================= small controls =================

    /// <summary>A template's picture and name to click on.</summary>
    sealed class TemplateTile : Control
    {
        readonly Bitmap _pic; readonly string _name; bool _hover;
        public TemplateTile(string name, Bitmap pic)
        {
            _name = name; _pic = pic;
            Size = new Size(128, 156);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            new ToolTip().SetToolTip(this, name);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            var box = new Rectangle(1, 1, Width - 3, 124);
            using (var b = new SolidBrush(_hover ? Color.FromArgb(225, 238, 252) : Color.White)) g.FillRectangle(b, box);
            if (_pic != null)
            {
                float k = Math.Min((box.Width - 8f) / _pic.Width, (box.Height - 8f) / _pic.Height);
                int w = (int)(_pic.Width * k), h = (int)(_pic.Height * k);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(_pic, box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
            }
            using (var pen = new Pen(_hover ? Renderer.Accent : Color.FromArgb(205, 208, 215))) g.DrawRectangle(pen, box);
            TextRenderer.DrawText(g, _name, Font, new Rectangle(0, 126, Width, 30), Color.FromArgb(40, 40, 40), TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
        }
        protected override void Dispose(bool disposing) { if (disposing && _pic != null) _pic.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>A shape or icon to click on, drawn by the same code as on the picture.</summary>
    sealed class ElementTile : Control
    {
        readonly Item _item; readonly Action _add; bool _hover;
        public ElementTile(Item it, string name, Action add)
        {
            _item = it; _add = add;
            Size = new Size(62, 62);
            Margin = new Padding(2);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            new ToolTip().SetToolTip(this, name);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
        protected override void OnClick(EventArgs e) { base.OnClick(e); _add(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(_hover ? Color.FromArgb(225, 238, 252) : Color.White);
            using (var pen = new Pen(_hover ? Renderer.Accent : Color.FromArgb(215, 218, 225))) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            DrawItemIn(g, _item, new Rectangle(8, 8, Width - 16, Height - 16));
        }

        /// <summary>Draws an item to fit a small box (for tiles and the layers list).</summary>
        public static void DrawItemIn(Graphics g, Item it, Rectangle r)
        {
            var c = it.Clone();
            c.Hidden = false; c.Rotation = 0; c.Opacity = 100; c.X = 0.5f; c.Y = 0.5f;
            var st = new Style { Width = 1000, Height = 1000 };
            if (c.Kind == ItemKind.Text) { c.W = 1000; c.FontSize = 260; c.Text = (c.Text ?? "T").Length > 0 ? (c.Text.Trim().Length > 0 ? c.Text.Trim().Substring(0, 1) : "T") : "T"; c.Outline = Math.Min(c.Outline, 20); }
            else
            {
                float k = 900f / Math.Max(c.W, c.IsLine ? 1 : c.H);
                c.W *= k; if (!c.IsLine) c.H *= k;
                if (c.IsLine) c.StrokeWidth = Math.Max(c.StrokeWidth, 60);
                if (c.Kind == ItemKind.Shape && !c.IsLine) c.Round = 140;
            }
            float s = Math.Min(r.Width, r.Height) / 1000f;
            var state = g.Save();
            g.TranslateTransform(r.X + (r.Width - 1000 * s) / 2, r.Y + (r.Height - 1000 * s) / 2);
            ItemRenderer.Draw(g, c, st, s, false);
            g.Restore(state);
        }
    }

    /// <summary>One page in the pages strip.</summary>
    sealed class PageTile : Control
    {
        Bitmap _pic; readonly int _n; public bool On;
        public PageTile(int n)
        {
            _n = n;
            Size = new Size(84, 92);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }
        public void SetPicture(Bitmap b) { if (_pic != null) _pic.Dispose(); _pic = b; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Color.Black);
            var box = new Rectangle(2, 2, Width - 4, Height - 20);
            if (_pic != null)
            {
                float k = Math.Min((box.Width - 4f) / _pic.Width, (box.Height - 4f) / _pic.Height);
                int w = (int)(_pic.Width * k), h = (int)(_pic.Height * k);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                var r = new Rectangle(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
                g.DrawImage(_pic, r);
                using (var pen = new Pen(On ? Color.FromArgb(80, 170, 255) : Color.FromArgb(110, 112, 120), On ? 3f : 1f)) g.DrawRectangle(pen, Rectangle.Inflate(r, 1, 1));
            }
            TextRenderer.DrawText(g, _n.ToString(), Font, new Rectangle(0, Height - 18, Width, 18), On ? Color.White : Color.FromArgb(170, 172, 180), TextFormatFlags.HorizontalCenter);
        }
        protected override void Dispose(bool disposing) { if (disposing && _pic != null) _pic.Dispose(); base.Dispose(disposing); }
    }
}
