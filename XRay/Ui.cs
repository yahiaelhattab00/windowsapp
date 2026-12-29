using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Colours and fonts. Light (default) or dark; the X-ray viewer is always dark.</summary>
    public static class Theme
    {
        public static bool Dark;
        public static int Palette;          // 0 Elhattab (green/gold), 1 Indigo, 2 Clinic blue
        public static readonly string[] PaletteNames = { "Elhattab", "Indigo", "Clinic blue" };
        public static Color Back, Panel, Field, Text, Dim, Accent, Primary, PrimaryText, Border, Rail, Hover;
        public static readonly Color Orange = Color.FromArgb(240, 150, 30), Green = Color.FromArgb(34, 180, 100), Red = Color.FromArgb(226, 72, 72), Grey = Color.FromArgb(140, 150, 156);
        public static readonly Color Male = Color.FromArgb(64, 128, 204), Female = Color.FromArgb(222, 96, 140);
        // viewer (always dark, tinted by the palette)
        public static Color VBack, VPanel, VField, VText, VDim, VAccent;
        // brand colours of the palette: main, second (accent) and soft background
        public static Color Brand, Gold, Cream;

        public static Font UiFont = new Font("Segoe UI", 10f);
        public static Font Bold = new Font("Segoe UI Semibold", 10f);
        public static Font Big = new Font("Segoe UI Semibold", 18f);
        public static Font Huge = new Font("Segoe UI Semibold", 26f);
        public static Font Small = new Font("Segoe UI", 8.5f);
        public static Font Caps = new Font("Segoe UI Semibold", 8f);
        public static Font Icons = new Font("Segoe MDL2 Assets", 13f);

        static Theme() { Use(false); }

        /// <summary>UI size (Settings → Appearance): text and the main window's boxes grow or shrink together. 1 = normal.
        /// Prints, the patient screen and exported files never change with it.</summary>
        public static float Zoom = 1f;
        public static readonly int[] ZoomSteps = { 90, 100, 110, 120 };
        public static readonly string[] ZoomNames = { "Smaller", "Normal", "Larger", "Largest" };
        /// <summary>True while the main window is being built: it is built at normal size and scaled once at the end, so sizes stay as written.</summary>
        public static bool Building;
        public static int Z(int v) { return Building ? v : (int)Math.Round(v * Zoom); }
        /// <summary>A width measured from text (already at the UI size): while building, give it back at normal size, since the whole window is scaled once at the end.</summary>
        public static int Measured(int w) { return Building && Zoom != 1f ? (int)Math.Ceiling(w / Zoom) : w; }
        public static Font F(string family, float size) { return new Font(family, size * Zoom); }
        public static Font F(string family, float size, FontStyle style) { return new Font(family, size * Zoom, style); }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);
        /// <summary>Dark scroll bars on a scrolling panel in the dark theme (they stayed white), or always (the viewer is dark in the light theme too).</summary>
        public static void DarkBars(Control c, bool always = false)
        {
            if (Dark || always) c.HandleCreated += (s, e) => { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
        }

        public static void SetZoom(int percent)
        {
            if (Array.IndexOf(ZoomSteps, percent) < 0) percent = 100;
            Zoom = percent / 100f;
            UiFont = F("Segoe UI", 10f); Bold = F("Segoe UI Semibold", 10f); Big = F("Segoe UI Semibold", 18f); Huge = F("Segoe UI Semibold", 26f);
            Small = F("Segoe UI", 8.5f); Caps = F("Segoe UI Semibold", 8f); Icons = F("Segoe MDL2 Assets", 13f);
        }

        static Color C(int rgb) { return Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

        /// <summary>The three swatch colours shown in Settings for a palette.</summary>
        public static Color[] Swatch(int p)
        {
            if (p == 1) return new[] { C(0x5B57E8), C(0xFF8A65), C(0xF3F4FA) };
            if (p == 2) return new[] { C(0x2F80ED), C(0x27C6A8), C(0xEEF3FB) };
            return new[] { C(0x334E3D), C(0xC2A44D), C(0xF8F3E4) };
        }

        public static void Use(bool dark)
        {
            Dark = dark;
            if (Palette == 1)
            {
                // Indigo — inspired by the "Finance Management Personal Dashboard" shot: airy lavender-grey, white cards, indigo + coral
                Brand = C(0x5B57E8); Gold = C(0xFF8A65); Cream = C(0xF1F0FF);
                if (!dark)
                {
                    Back = C(0xF3F4FA); Panel = C(0xFFFFFF); Field = C(0xF1F2F9); Text = C(0x1E1F36); Dim = C(0x62647F); Accent = Gold;
                    Primary = Brand; PrimaryText = Color.White; Border = C(0xE6E7F2); Rail = C(0xFFFFFF); Hover = C(0xECEBFD);
                }
                else
                {
                    Back = C(0x15162B); Panel = C(0x1F2140); Field = C(0x2A2D52); Text = C(0xECEDFA); Dim = C(0x9A9CC0); Accent = Gold;
                    Primary = C(0x7C78FF); PrimaryText = Color.White; Border = C(0x2F3258); Rail = C(0x1A1B36); Hover = C(0x2B2E55);
                }
                VBack = C(0x0C0D1C); VPanel = C(0x181A33); VField = C(0x262948); VText = C(0xE8E9F8); VDim = C(0x9799BF); VAccent = C(0x8F8BFF);
            }
            else if (Palette == 2)
            {
                // Clinic blue — inspired by the "Patient Management Dashboard" shot: soft sky background, white cards, blue + mint
                Brand = C(0x2F80ED); Gold = C(0x27C6A8); Cream = C(0xEAF3FF);
                if (!dark)
                {
                    Back = C(0xEEF3FB); Panel = C(0xFFFFFF); Field = C(0xF2F6FC); Text = C(0x1B2A41); Dim = C(0x586780); Accent = Gold;
                    Primary = Brand; PrimaryText = Color.White; Border = C(0xE1E8F3); Rail = C(0xFFFFFF); Hover = C(0xE5EEFB);
                }
                else
                {
                    Back = C(0x0F1726); Panel = C(0x18233A); Field = C(0x22304C); Text = C(0xE6EDF8); Dim = C(0x8FA0BC); Accent = Gold;
                    Primary = C(0x4C95F5); PrimaryText = Color.White; Border = C(0x26344F); Rail = C(0x131D31); Hover = C(0x24324F);
                }
                VBack = C(0x0A111D); VPanel = C(0x142036); VField = C(0x1F2E4A); VText = C(0xE3EAF6); VDim = C(0x8C9DB8); VAccent = C(0x4CC9B0);
            }
            else
            {
                // Elhattab One colours: clinic green, gold, cream
                Brand = C(0x334E3D); Gold = C(0xC2A44D); Cream = C(0xF8F3E4);
                if (!dark)
                {
                    Back = Color.FromArgb(228, 234, 226); Panel = Color.FromArgb(252, 252, 249); Field = Color.FromArgb(241, 244, 239);
                    Text = Color.FromArgb(31, 45, 37); Dim = Color.FromArgb(82, 97, 87); Accent = Color.FromArgb(194, 164, 77);
                    Primary = Color.FromArgb(51, 78, 61); PrimaryText = Color.FromArgb(248, 243, 228); Border = Color.FromArgb(215, 222, 213);
                    Rail = Color.FromArgb(248, 243, 228); Hover = Color.FromArgb(225, 233, 222);
                }
                else
                {
                    Back = Color.FromArgb(18, 24, 20); Panel = Color.FromArgb(29, 38, 33); Field = Color.FromArgb(39, 51, 44);
                    Text = Color.FromArgb(232, 238, 233); Dim = Color.FromArgb(147, 163, 152); Accent = Color.FromArgb(194, 164, 77);
                    Primary = Color.FromArgb(194, 164, 77); PrimaryText = Color.FromArgb(31, 45, 37); Border = Color.FromArgb(46, 58, 51);
                    Rail = Color.FromArgb(24, 32, 27); Hover = Color.FromArgb(42, 54, 47);
                }
                VBack = Color.FromArgb(10, 15, 12); VPanel = Color.FromArgb(22, 33, 27); VField = Color.FromArgb(34, 48, 40);
                VText = Color.FromArgb(227, 234, 229); VDim = Color.FromArgb(142, 160, 149); VAccent = Color.FromArgb(194, 164, 77);
            }
        }

        /// <summary>Colours dialogs (and any plain WinForms controls) to the current theme.</summary>
        public static void Apply(Control c)
        {
            if (c is TextBox || c is ComboBox || c is NumericUpDown || c is ListBox) { c.BackColor = Field; c.ForeColor = Text; }
            else if (c is Form) { c.BackColor = Back; c.ForeColor = Text; }
            else if (!(c is Pill) && !(c is Card) && (c.BackColor == SystemColors.Control || c.BackColor == SystemColors.Window)) c.BackColor = Back;
            if (c.ForeColor == SystemColors.ControlText || c.ForeColor == SystemColors.WindowText) c.ForeColor = Text;
            if (c is TextBox && !(c.Parent is UpDownBase)) ((TextBox)c).BorderStyle = BorderStyle.FixedSingle;
            foreach (Control k in c.Controls) Apply(k);
            if (c is Form) WinLook.Dress((Form)c);
        }

        public static Pill Btn(string text, EventHandler click, int w = 0, bool primary = false)
        {
            var b = new Pill { Text = text, Primary = primary, Height = 36, Margin = new Padding(4) };
            if (w > 0) b.Width = w; else b.AutoWidth();
            if (click != null) b.Click += click;
            return b;
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>The thin line around a light button on the page.</summary>
        public static Color Edge { get { return Mix(Border, Text, 0.10); } }

        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
    }

    /// <summary>Rounded pill button (works as AcceptButton / CancelButton too).</summary>
    public class Pill : Button
    {
        public bool Primary, Danger, Selected;
        bool quiet;
        /// <summary>Drawn faint because it has nothing to do now (Pause with no case running); it still shows its hint.</summary>
        public bool Quiet { get { return quiet; } set { if (quiet == value) return; quiet = value; Invalidate(); } }
        public bool OnDark;            // used in the dark viewer panel
        public int Corner = -1;        // round corner in pixels; -1 = fully round (the small windows use a square-ish button like Windows)
        public string Glyph;           // Segoe MDL2 Assets character shown before the text
        bool hover, down;

        public Pill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand; Font = Theme.Bold; Height = 36;
            BackColor = Color.Transparent;
        }

        public void AutoWidth()
        {
            using (var g = CreateGraphics())
                Width = Theme.Measured((int)Math.Ceiling(g.MeasureString(Text ?? "", Font).Width) + 32 + (Glyph != null ? 22 : 0));
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bg = Parent != null ? Parent.BackColor : Theme.Back;
            g.Clear(bg);
            Color fill, fore; bool edged = false;
            if (OnDark)
            {
                fill = Primary ? Theme.Mix(Theme.VAccent, Theme.VField, 0.45) : Selected ? Theme.VAccent : Theme.VField;
                fore = Selected ? Theme.VBack : Theme.VText;
                if (hover && !Selected) fill = Theme.Mix(fill, Color.White, 0.12);
            }
            else if (Primary) { fill = Theme.Primary; fore = Theme.PrimaryText; if (hover) fill = Theme.Mix(fill, Color.White, 0.12); }
            else if (Danger) { fill = Theme.Mix(Theme.Red, Theme.Panel, 0.85); fore = Theme.Red; if (hover) fill = Theme.Mix(Theme.Red, Theme.Panel, 0.7); }
            else if (Selected) { fill = Theme.Primary; fore = Theme.PrimaryText; }
            // on the page itself (not on a card) a light button had almost the page's colour: white with an edge there
            else if (!Theme.Dark && bg == Theme.Back) { fill = hover ? Theme.Hover : Theme.Panel; fore = Theme.Text; edged = true; }
            else { fill = Theme.Mix(Theme.Field, Theme.Text, 0.04); fore = Theme.Text; if (hover) fill = Theme.Hover; }
            if (down) fill = Theme.Mix(fill, Color.Black, 0.08);
            if (Quiet && !hover) fore = Theme.Mix(fore, fill, 0.6);
            if (!Enabled) { fill = Theme.Mix(fill, bg, 0.5); fore = Theme.Mix(fore, bg, 0.5); }
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Round(r, Corner >= 0 ? Corner : Height / 2f))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (edged) using (var pen = new Pen(Theme.Edge)) g.DrawPath(pen, p);
                // reached with the Tab key: a ring shows which button Enter presses
                if (Focused && ShowFocusCues) using (var ring = Theme.Round(new RectangleF(2.5f, 2.5f, Width - 5.5f, Height - 5.5f), Corner >= 0 ? Corner - 2 : Height / 2f - 2)) using (var pen = new Pen(Primary || Selected ? fore : OnDark ? Theme.VAccent : Theme.Accent, 1.6f)) g.DrawPath(pen, ring);
            }
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis;
            if (Glyph != null)
            {
                Size ts = TextRenderer.MeasureText(Text ?? "", Font);
                int total = 18 + (string.IsNullOrEmpty(Text) ? 0 : 6 + ts.Width);
                int x = (Width - total) / 2;
                Icons.Letter(g, Glyph, 10.5f * Theme.Zoom, new Rectangle(x, 0, 18, Height), fore);
                if (!string.IsNullOrEmpty(Text)) TextRenderer.DrawText(g, Text, Font, new Rectangle(x + 24, 0, ts.Width + 4, Height), fore, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }
            else TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), fore, flags);
        }
    }

    /// <summary>Rounded card. Children should use Theme.Panel as their background.</summary>
    public class Card : Panel
    {
        public int Radius = 18;
        Color? fill;
        /// <summary>The card's colour. Also used as BackColor, so controls inside it blend in.</summary>
        public Color? Fill { get { return fill; } set { fill = value; base.BackColor = value ?? Theme.Panel; } }
        public Card()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Padding = new Padding(18);
            base.BackColor = Theme.Panel;
        }
        public override Color BackColor { get { return base.BackColor; } set { } }      // always the card colour
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Radius))
            {
                using (var b = new SolidBrush(fill ?? Theme.Panel)) g.FillPath(b, p);
                bool darkCard = fill.HasValue && fill.Value.GetBrightness() < 0.3f;
                using (var pen = new Pen(darkCard ? Theme.Mix(fill.Value, Color.White, 0.07) : Theme.Border)) g.DrawPath(pen, p);
            }
        }
        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            if (!(e.Control is Card)) e.Control.BackColor = fill ?? Theme.Panel;
        }
    }

    /// <summary>A row of options, one chosen (like Victor Ray's Single / Series).</summary>
    public class Segmented : Control
    {
        string[] opts = new string[0];
        int index;
        public bool OnDark;
        public int Corner = -1;        // as Pill.Corner
        public event Action Changed;
        public Segmented(params string[] options)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            opts = options; Height = 36; Font = Theme.Bold; Cursor = Cursors.Hand; Margin = new Padding(4);
            using (var g = CreateGraphics()) Width = Theme.Measured(opts.Sum(o => (int)g.MeasureString(o, Font).Width + 26) + 8);
        }
        public int Index { get { return index; } set { if (value == index) return; index = value; Invalidate(); var c = Changed; if (c != null) c(); } }
        /// <summary>Every option's name (the search in Settings looks here too).</summary>
        public string Words { get { return string.Join(" ", opts); } }
        public void SetQuiet(int i) { index = i; Invalidate(); }
        /// <summary>Width that fits every option at the current font and screen scale.</summary>
        public int NeededWidth()
        {
            using (var g = CreateGraphics()) return Theme.Measured((int)opts.Sum(o => Math.Max(g.MeasureString(o, Font).Width, TextRenderer.MeasureText(o, Font).Width) + 28) + 10);
        }
        Rectangle[] Cells()
        {
            using (var g = CreateGraphics())
            {
                var widths = opts.Select(o => g.MeasureString(o, Font).Width + 26).ToArray();
                float scale = (Width - 8) / Math.Max(1, widths.Sum());
                var r = new Rectangle[opts.Length]; float x = 4;
                for (int i = 0; i < opts.Length; i++) { float w = widths[i] * scale; r[i] = new Rectangle((int)x, 4, (int)w, Height - 8); x += w; }
                return r;
            }
        }
        int hot = -1;
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Array.FindIndex(Cells(), r => r.Contains(e.Location)); if (h != hot) { hot = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            var c = Cells();
            for (int i = 0; i < c.Length; i++) if (c[i].Contains(e.Location)) { Index = i; return; }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var bg = Parent != null ? Parent.BackColor : Theme.Back;
            g.Clear(bg);
            bool edged = !OnDark && !Theme.Dark && bg == Theme.Back;
            Color track = OnDark ? Theme.VField : edged ? Theme.Panel : Theme.Mix(Theme.Field, Theme.Text, 0.04);
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Corner >= 0 ? Corner : Height / 2f))
            {
                using (var b = new SolidBrush(track)) g.FillPath(b, p);
                if (edged) using (var pen = new Pen(Theme.Edge)) g.DrawPath(pen, p);
            }
            var cells = Cells();
            for (int i = 0; i < opts.Length; i++)
            {
                bool on = i == index;
                if (on)
                    using (var p = Theme.Round(cells[i], Corner >= 0 ? Corner - 2 : cells[i].Height / 2f))
                    using (var b = new SolidBrush(OnDark ? Theme.VAccent : Theme.Primary)) g.FillPath(b, p);
                else if (i == hot)
                    using (var p = Theme.Round(cells[i], Corner >= 0 ? Corner - 2 : cells[i].Height / 2f))
                    using (var b = new SolidBrush(OnDark ? Theme.Mix(Theme.VField, Color.White, 0.08) : Theme.Hover)) g.FillPath(b, p);
                Color fore = on ? (OnDark ? Theme.VBack : Theme.PrimaryText) : (OnDark ? Theme.VText : Theme.Dim);
                TextRenderer.DrawText(g, opts[i], Font, cells[i], fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    /// <summary>On/off switch.</summary>
    public class Toggle : Control
    {
        bool on;
        public event Action Changed;
        public Toggle()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(46, 26); Cursor = Cursors.Hand;
        }
        public bool Checked { get { return on; } set { if (on == value) return; on = value; Invalidate(); var c = Changed; if (c != null) c(); } }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            using (var p = Theme.Round(new RectangleF(1, 1, Width - 2, Height - 2), (Height - 2) / 2f))
            using (var b = new SolidBrush(on ? Theme.Primary : Theme.Mix(Theme.Field, Theme.Text, 0.15))) g.FillPath(b, p);
            float d = Height - 8, x = on ? Width - d - 4 : 4;
            using (var b = new SolidBrush(on ? Theme.PrimaryText : Color.White)) g.FillEllipse(b, x, 4, d, d);
        }
    }

    /// <summary>Flat slider with value text (viewer).</summary>
    public class FlatSlider : Control
    {
        public int Minimum = -100, Maximum = 100, Default;
        int val;
        public Func<int, string> Format = v => v.ToString();
        public event Action ValueChanged;
        bool drag;
        public FlatSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = 26; Cursor = Cursors.Hand; Font = Theme.Bold;
        }
        public int Value { get { return val; } set { int v = Math.Max(Minimum, Math.Min(Maximum, value)); if (v == val) return; val = v; Invalidate(); var c = ValueChanged; if (c != null) c(); } }
        public void SetQuiet(int v) { val = Math.Max(Minimum, Math.Min(Maximum, v)); Invalidate(); }
        RectangleF Track() { return new RectangleF(8, Height / 2f - 2, Width - 60, 4); }
        void SetFrom(int x) { var t = Track(); double f = (x - t.X) / t.Width; Value = (int)Math.Round(Minimum + Math.Max(0, Math.Min(1, f)) * (Maximum - Minimum)); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { drag = true; SetFrom(e.X); } }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) SetFrom(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { drag = false; }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { Value = Default; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.VPanel);
            var t = Track();
            using (var b = new SolidBrush(Theme.VField)) g.FillRectangle(b, t);
            float f = (float)(val - Minimum) / Math.Max(1, Maximum - Minimum);
            float x = t.X + f * t.Width;
            float x0 = t.X + (float)(Default - Minimum) / Math.Max(1, Maximum - Minimum) * t.Width;      // the normal value
            using (var b = new SolidBrush(Theme.Mix(Theme.VField, Theme.VText, 0.35))) g.FillRectangle(b, x0 - 1, Height / 2f - 5, 2, 10);
            using (var b = new SolidBrush(Theme.Mix(Theme.VAccent, Theme.VField, 0.25))) g.FillRectangle(b, Math.Min(x, x0), t.Y, Math.Abs(x - x0), t.Height);
            using (var b = new SolidBrush(val == Default ? Theme.Mix(Theme.VDim, Theme.VText, 0.4) : Theme.VAccent)) g.FillEllipse(b, x - 7, Height / 2f - 7, 14, 14);
            using (var pen = new Pen(Color.FromArgb(60, 255, 255, 255), 3)) g.DrawEllipse(pen, x - 8, Height / 2f - 8, 16, 16);
            TextRenderer.DrawText(g, Format(val), Font, new Rectangle(Width - 48, 0, 48, Height), val == Default ? Theme.VDim : Theme.VText, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>Round icon button for the side rail.</summary>
    public class RailButton : Control
    {
        public string Glyph; public bool Active; bool hover;
        public Image Pic;                 // a picture instead of a glyph (Hataba)
        int badge;
        /// <summary>A small orange number on the button (X-rays waiting in the Inbox); 0 = none.</summary>
        public int Badge { get { return badge; } set { if (badge != value) { badge = value; Invalidate(); } } }
        public RailButton(string glyph, string tip, ToolTip tt)
        {
            Glyph = glyph;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(52, 52); Cursor = Cursors.Hand; Margin = new Padding(12, 6, 12, 6);
            if (tt != null) tt.SetToolTip(this, tip);
        }
        string caption;
        /// <summary>Hints: the button's name right under its icon (call it before the window is scaled).</summary>
        public RailButton Named(string name) { caption = name; Size = new Size(70, 54); return this; }     // narrower than the bar, or it covers the bar's edge
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Rail);
            // the icon's part: a circle, or with a name under it a flat pill as wide as the button
            var box = new RectangleF(2, 2, Width - 5, Height - 5);
            if (caption != null)
            {
                float h = Height * 34 / 54f, w = Width * 58 / 70f;
                box = new RectangleF((Width - w) / 2, 0.5f, w, h - 1);
                TextRenderer.DrawText(g, caption, Theme.Caps, new Rectangle(0, (int)h, Width, Height - (int)h), Active && Pic == null ? Theme.Text : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            // a picture button (Hataba) is a switch, not a page: it never gets the filled mark of the page that is open
            bool page = Active && Pic == null;
            if (page || hover) using (var p = Theme.Round(box, box.Height / 2f)) using (var b = new SolidBrush(page ? Theme.Primary : Theme.Hover)) g.FillPath(b, p);
            if (Pic != null)
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
                int s = Math.Max(1, ((int)box.Height - (caption != null ? 0 : 9)) / Pic.Height), w = Pic.Width * s, h = Pic.Height * s;
                var cm = new System.Drawing.Imaging.ColorMatrix(); cm.Matrix33 = Active ? 1f : 0.4f;
                using (var ia = new System.Drawing.Imaging.ImageAttributes()) { ia.SetColorMatrix(cm); g.DrawImage(Pic, new Rectangle((int)(box.X + (box.Width - w) / 2), (int)(box.Y + (box.Height - h) / 2), w, h), 0, 0, Pic.Width, Pic.Height, GraphicsUnit.Pixel, ia); }
                if (Active)      // on: a green dot, like the sensor's
                {
                    g.PixelOffsetMode = PixelOffsetMode.Default; float d = Theme.Z(8);
                    using (var b = new SolidBrush(Theme.Rail)) g.FillEllipse(b, box.Right - d * 1.9f - 2, box.Bottom - d - 3, d + 4, d + 4);
                    using (var b = new SolidBrush(Theme.Green)) g.FillEllipse(b, box.Right - d * 1.9f, box.Bottom - d - 1, d, d);
                }
                return;
            }
            Icons.Letter(g, Glyph, 14f * Theme.Zoom, Rectangle.Round(box), page ? Theme.PrimaryText : hover ? Theme.Text : Theme.Dim);
            if (badge > 0)
            {
                string t = badge > 99 ? "99+" : badge.ToString();
                int h = Theme.Z(18), w = Math.Max(h, TextRenderer.MeasureText(t, Theme.Caps).Width + 2);
                var r = new Rectangle((int)box.Right - w + (caption != null ? 0 : 1), caption != null ? 0 : 1, w, h);
                using (var p = Theme.Round(r, h / 2f)) using (var b = new SolidBrush(Theme.Orange)) g.FillPath(b, p);
                TextRenderer.DrawText(g, t, Theme.Caps, r, Color.FromArgb(30, 24, 10), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    /// <summary>Big number with a label (Patients / X-rays at the top of the patients page).</summary>
    public class StatCard : Control
    {
        public string Label, Value = "–", Sub = "";
        public StatCard(string label)
        {
            Label = label;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(230, 92); Margin = new Padding(0, 0, 14, 0);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 18))
            {
                using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, p);
                using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Label, Theme.Bold, new Rectangle(18, 12, Width - 30, 22), Theme.Dim, TextFormatFlags.Left);
            if (string.IsNullOrEmpty(Sub))
                TextRenderer.DrawText(g, Value, Theme.Huge, new Rectangle(14, 32, Width - 24, 50), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            else
            {
                TextRenderer.DrawText(g, Value, Value.Length > 9 ? Theme.Big : Theme.Huge, new Rectangle(14, 30, Width - 24, 46), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, Sub, Theme.Small, new Rectangle(18, Height - 28, Width - 30, 20), Theme.Dim, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>Sensor state pill: ● Sensor ready.</summary>
    public class StatusPill : Control
    {
        public Color Dot = Theme.Grey;
        public bool OnDark, Full;          // dark viewer panel; fill the whole width
        public StatusPill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = 36; Width = 220; Font = Theme.Bold;
        }
        public void Set(Color dot, string text) { Dot = dot; Text = text; Fit(); Invalidate(); }
        /// <summary>Called after the pill changed its width, to put its neighbours beside it again.</summary>
        public Action Fitted;
        /// <summary>As wide as the text, between 164 and 300 (the usual states are all 164, so nothing moves while X-rays come in); the right side stays where it is.</summary>
        void Fit()
        {
            if (Full) return;
            int need = Theme.Measured(TextRenderer.MeasureText(Text ?? "", Font).Width + 46), lo = Theme.Building ? 164 : Theme.Z(164), hi = Theme.Building ? 300 : Theme.Z(300);
            int w = Math.Max(lo, Math.Min(hi, need));
            if (w == Width) return;
            SetBounds(Right - w, Top, w, Height);
            var f = Fitted; if (f != null) f();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Round(r, Height / 2f))
            {
                using (var b = new SolidBrush(OnDark ? Theme.VField : Theme.Panel)) g.FillPath(b, p);
                if (!OnDark) using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
            }
            int tw = TextRenderer.MeasureText(Text ?? "", Font).Width;
            float x0 = Math.Max(r.X + 14, r.X + (r.Width - tw - 14) / 2);
            using (var b = new SolidBrush(Dot)) g.FillEllipse(b, x0, Height / 2f - 5, 10, 10);
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)x0 + 16, 0, (int)r.Right - (int)x0 - 26, Height), OnDark ? Theme.VText : Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>A text box with a grey hint in it while it is empty ("Phone number"), with the cursor in it too.
    /// Drawn here: a hint painted behind the box is never seen, and Windows' own one is nearly invisible in the dark theme.</summary>
    public class HintBox : TextBox
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool HideCaret(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowCaret(IntPtr h);
        string hint = ""; bool empty = true;
        public string Hint { get { return hint; } set { hint = value ?? ""; Invalidate(); } }
        protected override void OnTextChanged(EventArgs e)
        {
            if (empty != (TextLength == 0)) { empty = !empty; Invalidate(); }
            base.OnTextChanged(e);
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x000F || hint == "" || TextLength > 0) return;      // WM_PAINT
            var f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | (Multiline ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine)
                | (RightToLeft == RightToLeft.Yes ? TextFormatFlags.Right | TextFormatFlags.RightToLeft : TextFormatFlags.Left);
            HideCaret(Handle);
            using (var g = CreateGraphics()) TextRenderer.DrawText(g, hint, Font, new Rectangle(1, 0, Width - 2, Height), Theme.Mix(BackColor, ForeColor, 0.6), f);
            ShowCaret(Handle);
        }
    }

    /// <summary>Rounded search field with a magnifier and a shortcut hint.</summary>
    public class SearchBox : Card
    {
        public readonly HintBox Box = new HintBox { BorderStyle = BorderStyle.None, Font = Theme.F("Segoe UI", 12f) };
        readonly Label hint = new Label { Text = "Ctrl K", AutoSize = true, Font = Theme.Small };
        public SearchBox(string placeholder, string keys = "Ctrl K")
        {
            hint.Text = keys;
            Radius = 26; Height = 54; Padding = new Padding(0);
            Controls.Add(Box); Controls.Add(hint);
            Box.GotFocus += (s, e) => Invalidate(); Box.LostFocus += (s, e) => Invalidate(); Click += (s, e) => Box.Focus(); Cursor = Cursors.IBeam;
            Box.Hint = placeholder;
            Resize += (s, e) => Layout_();
        }
        void Layout_()
        {
            Box.Location = new Point(52, (Height - Box.Height) / 2); Box.Width = Math.Max(50, Width - 140);
            hint.Location = new Point(Width - hint.Width - 22, (Height - hint.Height) / 2);
        }
        public void Recolor()
        {
            Box.BackColor = hint.BackColor = Theme.Panel;
            Box.ForeColor = Theme.Text; hint.ForeColor = Theme.Dim;
            Invalidate();
        }
        /// <summary>The magnifier, and a ring in the accent colour while you type here.</summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Icons.Letter(e.Graphics, "\uE721", 12f * Theme.Zoom, new Rectangle(18, 0, 28, Height), Box.Focused ? Theme.Text : Theme.Dim);
            if (!Box.Focused) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new RectangleF(1f, 1f, Width - 2.5f, Height - 2.5f), Radius)) using (var pen = new Pen(Theme.Accent, 1.8f)) e.Graphics.DrawPath(pen, p);
        }
    }

    /// <summary>One patient on the patients page.</summary>
    public class PatientCard : Control
    {
        public Patient P; public int Count; public string Last; public bool Pinned, Kb; bool hover;
        /// <summary>Shown as one line of the patient list (List view) instead of a card.</summary>
        public readonly bool Row;
        public static int RowHeight { get { return Theme.Z(56); } }
        /// <summary>The "…" button: opens the card's menu (the same one as a right-click).</summary>
        public Rectangle MoreBounds { get { return Row ? new Rectangle(Width - 78, (Height - 28) / 2, 28, 28) : new Rectangle(Width - Theme.Z(44), Theme.Z(16), Theme.Z(30), Theme.Z(30)); } }
        bool overMore;
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); bool o = MoreBounds.Contains(e.Location); if (o != overMore) { overMore = o; Invalidate(); } }
        void PaintMore(Graphics g)
        {
            var r = MoreBounds;
            if (overMore) using (var b = new SolidBrush(Theme.Mix(Theme.Panel, Theme.Primary, 0.22))) g.FillEllipse(b, r);
            Icons.Letter(g, "\uE712", 12f * Theme.Zoom, r, hover || Kb ? Theme.Text : Theme.Dim);
        }
        public PatientCard(Patient p, int count, string last, bool row = false)
        {
            P = p; Count = count; Last = last; Row = row;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            if (row) { Size = new Size(800, RowHeight); Margin = new Padding(0, 0, 0, Theme.Z(4)); }
            else { Size = new Size(Theme.Z(232), Theme.Z(150)); Margin = new Padding(0, 0, Theme.Z(14), Theme.Z(14)); }
            Cursor = Cursors.Hand;
        }

        /// <summary>Where each column of the List view starts (shared with the header above the list).</summary>
        public static int[] Columns(int width)
        {
            int w = Math.Max(560, width);
            return new[] { 66, (int)(w * 0.42), (int)(w * 0.54), (int)(w * 0.70), (int)(w * 0.80), w - 48 };
        }

        static string LastDate(string when) { DateTime d; return Store.TryDateTime(when, out d) ? d.ToString("dd/MM/yyyy") : ""; }

        void PaintRow(Graphics g)
        {
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 14))
            {
                using (var b = new SolidBrush(hover || Kb ? Theme.Mix(Theme.Panel, Theme.Accent, 0.08) : Theme.Panel)) g.FillPath(b, p);
                using (var pen = new Pen(Kb || hover ? Theme.Accent : Theme.Border, Kb ? 2.5f : 1f)) g.DrawPath(pen, p);
            }
            var c = Columns(Width);
            Avatar.Draw(g, new RectangleF(14, (Height - 36) / 2f, 36, 36), P);
            var mid = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            int nameRight = c[1] - 12, marks = 0;
            if (Pinned) marks += 24;
            string cs = ClinicSync.StatusOf(P.Id);
            if (cs == "s" || cs == "m") marks += 24;
            using (var f = Theme.F("Segoe UI Semibold", 11f))
            {
                int tw = Math.Min(nameRight - c[0] - marks, TextRenderer.MeasureText(P.Name ?? "", f).Width + 4);
                TextRenderer.DrawText(g, P.Name, f, new Rectangle(c[0], 0, Math.Max(20, tw), Height), Theme.Text, mid);
                int mx = c[0] + Math.Max(20, tw) + 4;
                if (Pinned) { Icons.Letter(g, "\uE718", 10f * Theme.Zoom, new Rectangle(mx, 0, 22, Height), Theme.Accent); mx += 24; }
                if (cs == "s" || cs == "m") TextRenderer.DrawText(g, cs == "s" ? "\u2713" : "?", Theme.F("Segoe UI Semibold", 11f), new Rectangle(mx, 0, 22, Height), cs == "s" ? Theme.Green : Theme.Orange, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            TextRenderer.DrawText(g, string.IsNullOrEmpty(P.Code) ? "–" : "#" + P.Code, Theme.UiFont, new Rectangle(c[1], 0, c[2] - c[1] - 8, Height), Theme.Dim, mid);
            string phone = !string.IsNullOrWhiteSpace(P.Phone1) ? P.Phone1 : (P.Phone2 ?? "");
            TextRenderer.DrawText(g, phone == "" ? "–" : phone, Theme.UiFont, new Rectangle(c[2], 0, c[3] - c[2] - 8, Height), Theme.Dim, mid);
            TextRenderer.DrawText(g, Count.ToString(), Theme.F("Segoe UI Semibold", 11f), new Rectangle(c[3], 0, c[4] - c[3] - 8, Height), Count == 0 ? Theme.Dim : Theme.Text, mid);
            string ago = Ago(Last), date = LastDate(Last);
            TextRenderer.DrawText(g, date == "" ? ago : date + "  ·  " + ago, Theme.Small, new Rectangle(c[4], 0, c[5] - c[4] - 38, Height), Theme.Dim, mid);
            PaintMore(g);
            using (var b = new SolidBrush(hover || Kb ? Theme.Primary : Theme.Mix(Theme.Panel, Theme.Primary, 0.18))) g.FillEllipse(b, Width - 42, (Height - 28) / 2, 28, 28);
            Icons.Letter(g, "\uE76C", 9.5f * Theme.Zoom, new Rectangle(Width - 42, (Height - 28) / 2, 28, 28), hover || Kb ? Theme.PrimaryText : Theme.Primary);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = overMore = false; Invalidate(); base.OnMouseLeave(e); }

        public static string Ago(string when)
        {
            DateTime d; if (!Store.TryDateTime(when, out d)) return "No X-rays yet";
            var span = DateTime.Now - d;
            if (span.TotalMinutes < 5) return "just now";
            if (span.TotalMinutes < 60) return (int)span.TotalMinutes + " minutes ago";
            if (span.TotalDays < 1) return (int)span.TotalHours + (span.TotalHours < 2 ? " hour ago" : " hours ago");
            if (span.TotalDays < 2) return "yesterday";
            if (span.TotalDays < 31) return (int)span.TotalDays + " days ago";
            if (span.TotalDays < 365) { int m = (int)(span.TotalDays / 30.4); return m + (m == 1 ? " month ago" : " months ago"); }
            int y = (int)(span.TotalDays / 365); return y + (y == 1 ? " year ago" : " years ago");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            if (Row) { PaintRow(g); return; }
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 20))
            {
                using (var b = new SolidBrush(hover || Kb ? Theme.Mix(Theme.Panel, Theme.Accent, 0.08) : Theme.Panel)) g.FillPath(b, p);
                using (var pen = new Pen(Kb ? Theme.Accent : hover ? Theme.Accent : Theme.Border, Kb ? 3f : 1f)) g.DrawPath(pen, p);
            }
            // profile picture: man / woman / initials
            Avatar.Draw(g, new RectangleF(Theme.Z(15), Theme.Z(10), Theme.Z(46), Theme.Z(46)), P);
            PaintMore(g);
            // pinned mark (the patient code isn't shown)
            if (Pinned)
                Icons.Letter(g, "\uE718", 11f * Theme.Zoom, new Rectangle(Width - Theme.Z(70), Theme.Z(20), Theme.Z(26), Theme.Z(24)), Theme.Accent);
            // clinic app mark: ✓ synced, ? maybe the same patient
            string cs = ClinicSync.StatusOf(P.Id);
            if (cs == "s" || cs == "m")
                TextRenderer.DrawText(g, cs == "s" ? "\u2713" : "?", Theme.F("Segoe UI Semibold", 13f), new Rectangle(Pinned ? Width - Theme.Z(96) : Width - Theme.Z(70), Theme.Z(20), Theme.Z(26), Theme.Z(24)), cs == "s" ? Theme.Green : Theme.Orange, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            // name
            TextRenderer.DrawText(g, P.Name, Theme.F("Segoe UI Semibold", 11.5f), new Rectangle(Theme.Z(16), Theme.Z(56), Width - Theme.Z(30), Theme.Z(26)), Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            // count + when
            TextRenderer.DrawText(g, Count.ToString(), Theme.F("Segoe UI Semibold", 18f), new Point(Theme.Z(14), Theme.Z(86)), Theme.Text);
            int nw = TextRenderer.MeasureText(Count.ToString(), Theme.F("Segoe UI Semibold", 18f)).Width;
            TextRenderer.DrawText(g, Count == 1 ? "X-ray" : "X-rays", Theme.Small, new Point(Theme.Z(12) + nw, Theme.Z(98)), Theme.Dim);
            TextRenderer.DrawText(g, Ago(Last), Theme.Small, new Point(Theme.Z(16), Theme.Z(122)), Theme.Dim);
            // arrow
            // (quiet until the mouse or the keyboard is on this card: a page full of strong buttons hid the names)
            bool on = hover || Kb;
            using (var b = new SolidBrush(on ? Theme.Primary : Theme.Mix(Theme.Panel, Theme.Primary, 0.10))) g.FillEllipse(b, Width - Theme.Z(50), Height - Theme.Z(50), Theme.Z(34), Theme.Z(34));
            Icons.Letter(g, "\uE72A", 10.5f * Theme.Zoom, new Rectangle(Width - Theme.Z(50), Height - Theme.Z(50), Theme.Z(34), Theme.Z(34)), on ? Theme.PrimaryText : Theme.Primary);
        }
    }

    /// <summary>One patient in the "Recently opened" row of the patients page: picture, name and when it was opened.</summary>
    public class RecentChip : Control
    {
        public readonly Patient P; public readonly DateTime When; bool hover;
        static Font nameFont; static float nameZoom;
        static Font NameFont { get { if (nameFont == null || nameZoom != Theme.Zoom) { nameFont = Theme.F("Segoe UI Semibold", 10f); nameZoom = Theme.Zoom; } return nameFont; } }

        public RecentChip(Patient p, DateTime when)
        {
            P = p; When = when;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Height = Theme.Z(46);
            int text = Math.Max(TextRenderer.MeasureText(p.Name ?? "", NameFont).Width, TextRenderer.MeasureText(Opened(when), Theme.Small).Width);
            Width = Theme.Z(54) + Math.Min(Theme.Z(170), text) + Theme.Z(14);
        }

        /// <summary>"just now", "12 min ago", "today 3:40 PM", "yesterday", "Monday", "05/12".</summary>
        public static string Opened(DateTime d)
        {
            if (d == DateTime.MinValue) return "opened before";
            var span = DateTime.Now - d;
            if (span.TotalMinutes < 1) return "just now";
            if (span.TotalMinutes < 60) return (int)span.TotalMinutes + " min ago";
            if (d.Date == DateTime.Today) return "today " + d.ToString(Settings.TimeFormat);
            if (d.Date == DateTime.Today.AddDays(-1)) return "yesterday " + d.ToString(Settings.TimeFormat);
            if (span.TotalDays < 7) return d.ToString("dddd");
            return d.ToString("dd/MM/yyyy");
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            using (var path = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Height / 2f))
            {
                using (var b = new SolidBrush(hover ? Theme.Mix(Theme.Panel, Theme.Accent, 0.08) : Theme.Panel)) g.FillPath(b, path);
                using (var pen = new Pen(hover ? Theme.Accent : Theme.Border)) g.DrawPath(pen, path);
            }
            int a = Theme.Z(32);
            Avatar.Draw(g, new RectangleF(Theme.Z(8), (Height - a) / 2f, a, a), P);
            var flags = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.Bottom;
            int x = Theme.Z(48), w = Width - x - Theme.Z(12);
            TextRenderer.DrawText(g, P.Name, NameFont, new Rectangle(x, 0, w, Height / 2 + Theme.Z(2)), Theme.Text, flags);
            TextRenderer.DrawText(g, Opened(When), Theme.Small, new Rectangle(x, Height / 2 + Theme.Z(1), w, Height / 2 - Theme.Z(2)), Theme.Dim,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.Top);
        }
    }

    /// <summary>One booking from the clinic app's schedule on the home page: the time, the name and the operation.
    /// A patient not on this PC yet says so (a click starts New patient with the name and phone filled in).</summary>
    public class ScheduleChip : Control
    {
        public readonly ClinicSync.Booking B; public readonly Patient P; bool hover;
        static Font nameFont; static float nameZoom;
        static Font NameFont { get { if (nameFont == null || nameZoom != Theme.Zoom) { nameFont = Theme.F("Segoe UI Semibold", 10f); nameZoom = Theme.Zoom; } return nameFont; } }

        public ScheduleChip(ClinicSync.Booking b, Patient p)
        {
            B = b; P = p;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Height = Theme.Z(46);
            int text = Math.Max(TextRenderer.MeasureText(Shown, NameFont).Width, TextRenderer.MeasureText(Line2, Theme.Small).Width);
            Width = TimeWidth + Theme.Z(16) + Math.Min(Theme.Z(170), text) + Theme.Z(14);
        }

        string Shown { get { return P != null ? P.Name : B.Name; } }
        public string TimeText { get { return B.Time.HasValue ? DateTime.Today.Add(B.Time.Value).ToString(Settings.TimeFormat) : "—"; } }
        int TimeWidth { get { return Math.Max(Theme.Z(52), TextRenderer.MeasureText(TimeText, Theme.Small).Width + Theme.Z(12)); } }
        public string Line2
        {
            get
            {
                string state = B.Done ? "✓ Done" : B.NoShow ? "No show" : P == null ? "Not on this PC yet" : "";
                if (state != "" && B.Op != "") return state + " · " + B.Op;
                return state != "" ? state : B.Op != "" ? B.Op : "Booked";
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            bool quiet = B.Done || B.NoShow;
            using (var path = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Height / 2f))
            {
                using (var b = new SolidBrush(hover ? Theme.Mix(Theme.Panel, Theme.Accent, 0.08) : Theme.Panel)) g.FillPath(b, path);
                using (var pen = new Pen(hover ? Theme.Accent : Theme.Border)) g.DrawPath(pen, path);
            }
            // the time, in a pill on the left
            int tw = TimeWidth, th = Theme.Z(26);
            var tr = new RectangleF(Theme.Z(8), (Height - th) / 2f, tw, th);
            Color tc = quiet ? Theme.Grey : P == null ? Theme.Orange : Theme.Accent;
            using (var path = Theme.Round(tr, th / 2f))
            using (var b = new SolidBrush(Theme.Mix(Theme.Panel, tc, 0.16))) g.FillPath(b, path);
            TextRenderer.DrawText(g, TimeText, Theme.Small, Rectangle.Round(tr), quiet ? Theme.Dim : Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            var flags = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.Bottom;
            int x = Theme.Z(8) + tw + Theme.Z(8), w = Width - x - Theme.Z(12);
            TextRenderer.DrawText(g, Shown, NameFont, new Rectangle(x, 0, w, Height / 2 + Theme.Z(2)), quiet ? Theme.Dim : Theme.Text, flags);
            TextRenderer.DrawText(g, Line2, Theme.Small, new Rectangle(x, Height / 2 + Theme.Z(1), w, Height / 2 - Theme.Z(2)), P == null && !quiet ? Theme.Orange : Theme.Dim,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Column names above the List view of patients. Clicking Name, Code, X-rays or Last X-ray sorts by it.</summary>
    public class PatientListHeader : Control
    {
        public string Sort = "recent";
        public event Action<string> SortClicked;
        static readonly string[] Names = { "Name", "Code", "Phone", "X-rays", "Last X-ray" };
        static readonly string[] Sorts = { "az", "code", null, "count", "recent" };
        int hot = -1;
        public PatientListHeader()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = 30;
        }
        /// <summary>Width of the rows below (the list's scroll bar takes the rest).</summary>
        public int RowWidth = 800;
        Rectangle Cell(int i)
        {
            var c = PatientCard.Columns(RowWidth);
            int x0 = c[i], x1 = i + 1 < c.Length ? c[i + 1] - 8 : RowWidth;
            return new Rectangle(x0, 0, Math.Max(10, x1 - x0), Height);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = -1;
            for (int i = 0; i < Names.Length; i++) if (Sorts[i] != null && Cell(i).Contains(e.Location)) h = i;
            if (h != hot) { hot = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            for (int i = 0; i < Names.Length; i++)
                if (Sorts[i] != null && Cell(i).Contains(e.Location)) { var h = SortClicked; if (h != null) h(Sorts[i]); return; }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            for (int i = 0; i < Names.Length; i++)
            {
                bool on = Sorts[i] != null && Sorts[i] == (Sort ?? "recent");
                string t = Names[i] + (on ? (Sorts[i] == "az" ? "  ↑" : "  ↓") : "");
                TextRenderer.DrawText(g, t, on ? Theme.Bold : Theme.Small, Cell(i), on || hot == i ? Theme.Text : Theme.Dim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }
        }
    }

    /// <summary>Case timer: ▶ Start case / ● 12:34 Stop. Ticks while a case is running.</summary>
    public class CasePill : Control
    {
        readonly Timer t = new Timer { Interval = 1000 };
        public Func<string> CurrentPatientId;
        public bool OnDark;              // in the X-ray viewer
        bool hover;
        public CasePill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(190, 36); Cursor = Cursors.Hand; Font = Theme.Bold;
            t.Tick += (s, e) => { if (Cases.Active != null || shownActive) Invalidate(); };
            t.Start();
        }
        bool shownActive; string shape = "";
        /// <summary>Called when a case starts or ends, or the drawn pill gets wider or narrower.</summary>
        public Action Fitted;
        /// <summary>Width of the drawn pill (it sits at the right of the control), in steps so the ticking time doesn't move anything.</summary>
        public int PillWidth() { int step = Theme.Z(24); return Math.Min(Width, (TextRenderer.MeasureText(TextNow(), Font).Width + 30 + step - 1) / step * step); }
        protected override void OnInvalidated(InvalidateEventArgs e)
        {
            base.OnInvalidated(e);
            var f = Fitted; if (f == null) return;
            string now = (Cases.Active != null ? "on" : "off") + (OnDark ? 0 : PillWidth());
            if (now != shape) { shape = now; f(); }
        }
        protected override void Dispose(bool disposing) { if (disposing) t.Dispose(); base.Dispose(disposing); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        /// <summary>Starts the timer for this page's patient (set by the window).</summary>
        public Action StartHere;
        /// <summary>Right-click: the laps, and Lap / Pause / End.</summary>
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Right) return;
            var a = Cases.Active;
            var m = new ContextMenuStrip();
            if (a == null) m.Items.Add("Start case timer   (F6)", null, (s, ev) => { var h = StartHere; if (h != null) h(); Invalidate(); });
            else
            {
                m.Items.Add(a.PatientName + "  ·  " + Cases.Clock(a.Length) + (a.Paused ? "  (paused)" : "")).Enabled = false;
                foreach (var l in Cases.LapLines(a)) m.Items.Add(l).Enabled = false;
                m.Items.Add(new ToolStripSeparator());
                if (!a.Paused) m.Items.Add("Lap   (F6)", null, (s, ev) => { Cases.Lap(); Invalidate(); });
                m.Items.Add(a.Paused ? "Carry on   (F7)" : "Pause   (F7)", null, (s, ev) => { Cases.PauseOrResume(); Invalidate(); });
                m.Items.Add("End case   (F8)", null, (s, ev) => { Cases.Stop(); Invalidate(); });
            }
            m.Show(this, e.Location);
        }
        public string TextNow()
        {
            var a = Cases.Active;
            string me = CurrentPatientId != null ? CurrentPatientId() : null;
            if (a == null) return "\u25B6  Start case";
            if (a.PatientId == me) return (a.Paused ? "\u23F8  " : "\u25CF  ") + Cases.Short(a) + (a.Paused ? "" : "   Stop");
            string n = a.PatientName ?? ""; if (n.Length > 12) n = n.Substring(0, 12) + "…";
            return n + "  " + Cases.Short(a);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            var a = Cases.Active; shownActive = a != null;
            string me = CurrentPatientId != null ? CurrentPatientId() : null;
            bool mine = a != null && a.PatientId == me;
            string s = TextNow();
            if (OnDark)
            {
                g.Clear(Parent != null ? Parent.BackColor : Theme.VPanel);
                var rr = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                Color f2 = mine ? Theme.Mix(Theme.VAccent, Theme.VField, 0.35) : a != null ? Theme.Mix(Theme.VField, Theme.Orange, 0.25) : hover ? Theme.Mix(Theme.VField, Color.White, 0.08) : Theme.VField;
                using (var p = Theme.Round(rr, Height / 2f)) using (var b = new SolidBrush(f2)) g.FillPath(b, p);
                string s2 = a == null ? "\u25B6  Start case timer" : mine ? (a.Paused ? "\u23F8  " : "\u23F1  ") + Cases.Short(a) + (a.Paused ? "" : "   \u25A0") : "\u23F1  " + (a.PatientName ?? "") + "  " + Cases.Short(a);
                TextRenderer.DrawText(g, s2, Font, Rectangle.Round(rr), mine ? Color.White : Theme.VText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                return;
            }
            int w = PillWidth();
            var r = new RectangleF(Width - w + 0.5f, 0.5f, w - 1.5f, Height - 1.5f);
            Color fill = mine ? Theme.Brand : a != null ? Theme.Mix(Theme.Panel, Theme.Orange, 0.15) : hover ? Theme.Hover : Theme.Panel;
            using (var p = Theme.Round(r, Height / 2f))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (!mine) using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, s, Font, Rectangle.Round(r), mine ? Theme.Gold : Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>The sensor's state, shared by every window (main window, viewer).</summary>
    public static class SensorStatus
    {
        public static Color Dot = Theme.Grey;
        public static string Text = "Sensor";
        public static event Action Changed;
        public static void Set(Color c, string t) { if (c == Dot && t == Text) return; Dot = c; Text = t; var h = Changed; if (h != null) h(); }

        static bool had;
        static DateTime lostAt = DateTime.MinValue;
        /// <summary>The sensor service's own word for its state. Only a sensor that worked and then went away counts as lost;
        /// an X-ray on its way, KP Dental holding the sensor, or a PC without a sensor does not.</summary>
        public static void Track(string raw, DateTime now)
        {
            if (raw == "nosensor") { if (had && lostAt == DateTime.MinValue) lostAt = now; }
            else if (raw == "inuse") { had = false; lostAt = DateTime.MinValue; }
            else if (raw != null && raw != "connecting" && raw != "error") { had = true; lostAt = DateTime.MinValue; }
        }
        /// <summary>Lost for 30 seconds: the service reconnects by itself within a few, so a short drop says nothing.</summary>
        public static bool Lost(DateTime now) { return lostAt != DateTime.MinValue && (now - lostAt).TotalSeconds >= 30; }
    }

    /// <summary>The X-ray's note under Label tooth / Note (click to edit), like Victor Ray.</summary>
    public class NoteCard : Control
    {
        public string Note = "";
        bool hover;
        public NoteCard() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.VPanel);
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 10))
            using (var b = new SolidBrush(hover ? Theme.Mix(Theme.VField, Color.White, 0.06) : Theme.VField)) g.FillPath(b, p);
            bool has = !string.IsNullOrWhiteSpace(Note);
            Icons.Letter(g, "\uE70F", 10f * Theme.Zoom, new Rectangle(8, 0, 22, Height), Theme.Gold);
            TextRenderer.DrawText(g, has ? Note.Replace("\r", " ").Replace("\n", " ") : "Add a note…", Theme.UiFont, new Rectangle(32, 0, Width - 40, Height), has ? Theme.VText : Theme.VDim, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>Clock widget: big time, AM/PM and the date. Ticks by itself.</summary>
    public class ClockCard : Control
    {
        readonly Timer t = new Timer { Interval = 1000 };
        string last = "";
        public bool Compact;
        /// <summary>Width of the compact pill (it is drawn at the right of the control).</summary>
        public int PillWidth() { var now = DateTime.Now; return TextRenderer.MeasureText(now.ToString(Settings.TimeFormat) + "  ·  " + now.ToString("ddd d MMM"), Theme.Bold).Width + 30; }
        public ClockCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(260, 92); Margin = new Padding(0, 0, 14, 0);
            t.Tick += (s, e) => { string now = DateTime.Now.ToString("HH:mm"); if (now != last) { last = now; Invalidate(); } };
            t.Start();
        }
        protected override void Dispose(bool disposing) { if (disposing) t.Dispose(); base.Dispose(disposing); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            var now = DateTime.Now;
            string time = now.ToString(Settings.Clock24Now ? "HH:mm" : "h:mm"), ampm = Settings.Clock24Now ? "" : now.ToString("tt");
            if (Compact)
            {
                string s = now.ToString(Settings.TimeFormat) + "  ·  " + now.ToString("ddd d MMM");
                int w = TextRenderer.MeasureText(s, Theme.Bold).Width + 30;
                var r = new RectangleF(Width - w + 0.5f, 0.5f, w - 1.5f, Height - 1.5f);
                using (var p = Theme.Round(r, Height / 2f)) { using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, p); using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p); }
                TextRenderer.DrawText(g, s, Theme.Bold, Rectangle.Round(r), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 18))
            {
                using (var b = new SolidBrush(Theme.Dark ? Theme.Panel : Theme.Brand)) g.FillPath(b, p);
            }
            Color fore = Theme.Dark ? Theme.Text : Theme.Cream;
            var big = Theme.F("Segoe UI Semibold", 26f);
            var sz = TextRenderer.MeasureText(time, big);
            TextRenderer.DrawText(g, time, big, new Point(14, 30), fore);
            if (ampm != "") TextRenderer.DrawText(g, ampm, Theme.Bold, new Point(14 + sz.Width - 6, 50), Theme.Gold);
            TextRenderer.DrawText(g, now.ToString("dddd, d MMMM"), Theme.Bold, new Rectangle(18, 12, Width - 30, 22), Theme.Gold, TextFormatFlags.Left);
        }
    }

    /// <summary>App logo on the rail: the app icon on a rounded dark-teal tile.</summary>
    public class LogoMark : Control
    {
        public LogoMark()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(56, 56);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Rail);
            // the clinic logo (green tile, gold square, white tooth)
            try { using (var ic = new Icon(MainForm.AppIcon, 256, 256)) using (var bmp = ic.ToBitmap()) g.DrawImage(bmp, new Rectangle(0, 0, Width, Height)); } catch { }
        }
    }

    /// <summary>Small square tool button for the viewer's dark panel.</summary>
    public class ToolBtn : Control
    {
        public bool Checked; bool hover, quiet;
        /// <summary>Drawn faint because it has nothing to do now; it still shows its hint.</summary>
        public bool Quiet { get { return quiet; } set { if (quiet == value) return; quiet = value; Invalidate(); } }
        public Font GlyphFont = Theme.F("Segoe UI Symbol", 13f);
        public ToolBtn(string glyph, string tip, ToolTip tt, EventHandler click, int width = 40)
        {
            Text = glyph;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(width, 36); Cursor = Cursors.Hand; Margin = new Padding(0, 0, 4, 4);
            if (tt != null) tt.SetToolTip(this, tip);
            if (click != null) Click += click;
        }
        string caption; static readonly Font CapFont = Theme.F("Segoe UI", 7.5f);
        public const int NameHeight = 13;
        /// <summary>Hints: a short name under the icon.</summary>
        public void Named(string name) { caption = name; Height = 36 + NameHeight; }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.VPanel);
            int Height = this.Height;                          // the button itself, without the name under it
            if (caption != null)
            {
                Height = this.Height * 36 / (36 + NameHeight);
                TextRenderer.DrawText(g, caption, CapFont, new Rectangle(0, Height, Width, this.Height - Height), Checked ? Theme.VAccent : Enabled ? Theme.VDim : Theme.Mix(Theme.VDim, Theme.VPanel, 0.5), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            if (Checked || hover)
                using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 10))
                using (var b = new SolidBrush(Checked ? Theme.VAccent : Theme.VField)) g.FillPath(b, p);
            var ink = !Enabled || (Quiet && !hover) ? Theme.Mix(Theme.VText, Theme.VPanel, 0.65) : Checked ? Theme.VBack : Theme.VText;
            if (Icons.Draw(g, Text, new RectangleF(0, 0, Width, Height), Icons.Px(g, 13.5f * Theme.Zoom), ink)) return;
            var f = Text.Length > 2 ? Theme.Bold : GlyphFont;
            TextRenderer.DrawText(g, Text, f, new Rectangle(0, 0, Width, Height), ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    }
}

namespace ElhattabXRay
{
    using System;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Windows.Forms;

    /// <summary>Scrolls its Content with the mouse wheel (or by dragging the slim bar) and draws a thin dark scrollbar,
    /// instead of Windows' white scrollbars.</summary>
    public class DarkScroller : Panel
    {
        public readonly Panel Content = new Panel { Location = Point.Empty };
        int offset; bool dragging; int dragFrom, offFrom;
        const int Bar = 6;
        public DarkScroller()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoScroll = false;
            Controls.Add(Content);
            Content.SizeChanged += (a, b) => Clamp();
            Content.ControlAdded += (a, b) => Hook(b.Control);
        }
        void Hook(Control c)
        {
            c.MouseWheel += (a, e) => { ScrollBy(-e.Delta); if (e is HandledMouseEventArgs) ((HandledMouseEventArgs)e).Handled = true; };
            c.ControlAdded += (a, b) => Hook(b.Control);
            foreach (Control k in c.Controls) Hook(k);
        }
        int Max { get { return Math.Max(0, Content.Height - ClientSize.Height); } }
        public void ScrollBy(int delta) { offset += delta / 2; Clamp(); }
        void Clamp()
        {
            offset = Math.Max(0, Math.Min(Max, offset));
            if (Content.Top != -offset) Content.Top = -offset;
            Invalidate();
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Clamp(); }
        protected override void OnMouseWheel(MouseEventArgs e) { ScrollBy(-e.Delta); }
        Rectangle Thumb()
        {
            if (Max <= 0) return Rectangle.Empty;
            int h = Math.Max(30, ClientSize.Height * ClientSize.Height / Math.Max(1, Content.Height));
            int y = (int)((ClientSize.Height - h) * (offset / (double)Max));
            return new Rectangle(ClientSize.Width - Bar - 1, y, Bar, h);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            var t = Thumb(); if (t.IsEmpty) return;
            if (e.X >= ClientSize.Width - Bar - 6) { dragging = true; dragFrom = e.Y; offFrom = offset; Capture = true; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!dragging) return;
            var t = Thumb(); int track = ClientSize.Height - t.Height;
            if (track > 0) { offset = offFrom + (int)((e.Y - dragFrom) * Max / (double)track); Clamp(); }
        }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; Capture = false; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor);
            var t = Thumb(); if (t.IsEmpty) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(t, Bar / 2f)) using (var b = new SolidBrush(Color.FromArgb(90, 255, 255, 255))) g.FillPath(b, p);
        }
    }
}

namespace ElhattabXRay
{
    /// <summary>A colour-theme choice in Settings: three swatches and the name; the chosen one has a ring.</summary>
    public class ThemeSwatch : Control
    {
        public int Palette; public bool Chosen; bool hover;
        public ThemeSwatch(int palette)
        {
            Palette = palette;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Size = new Size(150, 92); Cursor = Cursors.Hand; Margin = new Padding(0, 0, 10, 0); TabStop = true;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; } base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);
            var sw = Theme.Swatch(Palette);
            var r = new RectangleF(2, 2, Width - 4, Height - 4);
            using (var p = Theme.Round(r, 14)) using (var b = new SolidBrush(sw[2])) g.FillPath(b, p);
            // mini preview: a rail, a card and an accent dot
            using (var p = Theme.Round(new RectangleF(12, 12, 22, Height - 46), 6)) using (var b = new SolidBrush(sw[0])) g.FillPath(b, p);
            using (var p = Theme.Round(new RectangleF(42, 12, Width - 56, 20), 6)) using (var b = new SolidBrush(Color.White)) g.FillPath(b, p);
            using (var p = Theme.Round(new RectangleF(42, 38, Width - 90, 8), 4)) using (var b = new SolidBrush(Theme.Mix(sw[0], Color.White, 0.55))) g.FillPath(b, p);
            using (var b = new SolidBrush(sw[1])) g.FillEllipse(b, Width - 42, 34, 16, 16);
            TextRenderer.DrawText(g, Theme.PaletteNames[Palette], Theme.Bold, new Rectangle(10, Height - 32, Width - 20, 24), Color.FromArgb(30, 34, 40), TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            if (Chosen || hover || Focused)
                using (var p = Theme.Round(new RectangleF(1.5f, 1.5f, Width - 3, Height - 3), 15))
                using (var pen = new Pen(Chosen ? sw[0] : Theme.Mix(sw[0], Color.White, 0.5), Chosen ? 3f : 1.5f)) g.DrawPath(pen, p);
            if (Chosen)
            {
                using (var b = new SolidBrush(sw[0])) g.FillEllipse(b, Width - 30, Height - 30, 20, 20);
                TextRenderer.DrawText(g, "", Theme.F("Segoe MDL2 Assets", 8f), new Rectangle(Width - 30, Height - 30, 20, 20), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }
}
