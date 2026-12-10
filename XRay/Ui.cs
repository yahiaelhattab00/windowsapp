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
        public static Color Back, Panel, Field, Text, Dim, Accent, Primary, PrimaryText, Border, Rail, Hover;
        public static readonly Color Orange = Color.FromArgb(240, 150, 30), Green = Color.FromArgb(34, 180, 100), Red = Color.FromArgb(226, 72, 72), Grey = Color.FromArgb(140, 150, 156);
        // viewer
        public static readonly Color VBack = Color.FromArgb(10, 15, 12), VPanel = Color.FromArgb(22, 33, 27), VField = Color.FromArgb(34, 48, 40),
                                     VText = Color.FromArgb(227, 234, 229), VDim = Color.FromArgb(142, 160, 149), VAccent = Color.FromArgb(194, 164, 77);
        public static readonly Color Brand = Color.FromArgb(51, 78, 61), Gold = Color.FromArgb(194, 164, 77), Cream = Color.FromArgb(248, 243, 228);

        public static Font UiFont = new Font("Segoe UI", 10f);
        public static Font Bold = new Font("Segoe UI Semibold", 10f);
        public static Font Big = new Font("Segoe UI Semibold", 18f);
        public static Font Huge = new Font("Segoe UI Semibold", 26f);
        public static Font Small = new Font("Segoe UI", 8.5f);
        public static Font Caps = new Font("Segoe UI Semibold", 8f);
        public static Font Icons = new Font("Segoe MDL2 Assets", 13f);

        static Theme() { Use(false); }

        public static void Use(bool dark)
        {
            Dark = dark;
            if (!dark)
            {
                // Elhattab One colours: clinic green, gold, cream
                Back = Color.FromArgb(228, 234, 226); Panel = Color.FromArgb(252, 252, 249); Field = Color.FromArgb(241, 244, 239);
                Text = Color.FromArgb(31, 45, 37); Dim = Color.FromArgb(105, 120, 110); Accent = Color.FromArgb(194, 164, 77);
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
        }

        /// <summary>Colours dialogs (and any plain WinForms controls) to the current theme.</summary>
        public static void Apply(Control c)
        {
            if (c is TextBox || c is ComboBox || c is NumericUpDown || c is ListBox) { c.BackColor = Field; c.ForeColor = Text; }
            else if (c is Form) { c.BackColor = Back; c.ForeColor = Text; }
            else if (!(c is Pill) && !(c is Card) && (c.BackColor == SystemColors.Control || c.BackColor == SystemColors.Window)) c.BackColor = Back;
            if (c.ForeColor == SystemColors.ControlText || c.ForeColor == SystemColors.WindowText) c.ForeColor = Text;
            if (c is TextBox) ((TextBox)c).BorderStyle = BorderStyle.FixedSingle;
            foreach (Control k in c.Controls) Apply(k);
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

        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
    }

    /// <summary>Rounded pill button (works as AcceptButton / CancelButton too).</summary>
    public class Pill : Button
    {
        public bool Primary, Danger, Selected;
        public bool OnDark;            // used in the dark viewer panel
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
                Width = (int)Math.Ceiling(g.MeasureString(Text ?? "", Font).Width) + 32 + (Glyph != null ? 22 : 0);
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
            Color fill, fore;
            if (OnDark)
            {
                fill = Primary ? Color.FromArgb(120, 104, 52) : Selected ? Theme.VAccent : Theme.VField;
                fore = Selected ? Theme.VBack : Theme.VText;
                if (hover && !Selected) fill = Theme.Mix(fill, Color.White, 0.12);
            }
            else if (Primary) { fill = Theme.Primary; fore = Theme.PrimaryText; if (hover) fill = Theme.Mix(fill, Color.White, 0.12); }
            else if (Danger) { fill = Theme.Mix(Theme.Red, Theme.Panel, 0.85); fore = Theme.Red; if (hover) fill = Theme.Mix(Theme.Red, Theme.Panel, 0.7); }
            else if (Selected) { fill = Theme.Primary; fore = Theme.PrimaryText; }
            else { fill = Theme.Mix(Theme.Field, Theme.Text, 0.04); fore = Theme.Text; if (hover) fill = Theme.Hover; }
            if (down) fill = Theme.Mix(fill, Color.Black, 0.08);
            if (!Enabled) { fill = Theme.Mix(fill, bg, 0.5); fore = Theme.Mix(fore, bg, 0.5); }
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Round(r, Height / 2f)) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis;
            if (Glyph != null)
            {
                Size ts = TextRenderer.MeasureText(Text ?? "", Font);
                int total = 18 + (string.IsNullOrEmpty(Text) ? 0 : 6 + ts.Width);
                int x = (Width - total) / 2;
                TextRenderer.DrawText(g, Glyph, new Font("Segoe MDL2 Assets", 10.5f), new Rectangle(x, 0, 18, Height), fore, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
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
                using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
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
        public event Action Changed;
        public Segmented(params string[] options)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            opts = options; Height = 36; Font = Theme.Bold; Cursor = Cursors.Hand; Margin = new Padding(4);
            using (var g = CreateGraphics()) Width = opts.Sum(o => (int)g.MeasureString(o, Font).Width + 26) + 8;
        }
        public int Index { get { return index; } set { if (value == index) return; index = value; Invalidate(); var c = Changed; if (c != null) c(); } }
        public void SetQuiet(int i) { index = i; Invalidate(); }
        /// <summary>Width that fits every option at the current font and screen scale.</summary>
        public int NeededWidth()
        {
            using (var g = CreateGraphics()) return (int)opts.Sum(o => Math.Max(g.MeasureString(o, Font).Width, TextRenderer.MeasureText(o, Font).Width) + 28) + 10;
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
            Color track = OnDark ? Theme.VField : Theme.Mix(Theme.Field, Theme.Text, 0.04);
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Height / 2f)) using (var b = new SolidBrush(track)) g.FillPath(b, p);
            var cells = Cells();
            for (int i = 0; i < opts.Length; i++)
            {
                bool on = i == index;
                if (on)
                    using (var p = Theme.Round(cells[i], cells[i].Height / 2f))
                    using (var b = new SolidBrush(OnDark ? Theme.VAccent : Theme.Primary)) g.FillPath(b, p);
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
            using (var b = new SolidBrush(Color.FromArgb(150, 128, 62))) g.FillRectangle(b, t.X, t.Y, x - t.X, t.Height);
            using (var b = new SolidBrush(Theme.VAccent)) g.FillEllipse(b, x - 7, Height / 2f - 7, 14, 14);
            using (var pen = new Pen(Color.FromArgb(60, 255, 255, 255), 3)) g.DrawEllipse(pen, x - 8, Height / 2f - 8, 16, 16);
            TextRenderer.DrawText(g, Format(val), Font, new Rectangle(Width - 48, 0, 48, Height), Theme.VText, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>Round icon button for the side rail.</summary>
    public class RailButton : Control
    {
        public string Glyph; public bool Active; bool hover;
        public RailButton(string glyph, string tip, ToolTip tt)
        {
            Glyph = glyph;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(52, 52); Cursor = Cursors.Hand; Margin = new Padding(12, 6, 12, 6);
            if (tt != null) tt.SetToolTip(this, tip);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Rail);
            if (Active || hover) using (var b = new SolidBrush(Active ? Theme.Primary : Theme.Hover)) g.FillEllipse(b, 2, 2, Width - 5, Height - 5);
            TextRenderer.DrawText(g, Glyph, Theme.Icons, ClientRectangle, Active ? Theme.PrimaryText : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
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
        public void Set(Color dot, string text) { Dot = dot; Text = text; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            int w = Full ? Width : TextRenderer.MeasureText(Text ?? "", Font).Width + 44;
            var r = new RectangleF(Width - w + 0.5f, 0.5f, w - 1.5f, Height - 1.5f);
            using (var p = Theme.Round(r, Height / 2f))
            {
                using (var b = new SolidBrush(OnDark ? Theme.VField : Theme.Panel)) g.FillPath(b, p);
                if (!OnDark) using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
            }
            int tw = TextRenderer.MeasureText(Text ?? "", Font).Width;
            float x0 = Full ? r.X + (r.Width - tw - 18) / 2 : r.X + 14;
            using (var b = new SolidBrush(Dot)) g.FillEllipse(b, x0, Height / 2f - 5, 10, 10);
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)x0 + 16, 0, (int)r.Right - (int)x0 - 16, Height), OnDark ? Theme.VText : Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>Rounded search field with a magnifier and a shortcut hint.</summary>
    public class SearchBox : Card
    {
        public readonly TextBox Box = new TextBox { BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 12f) };
        readonly Label hint = new Label { Text = "Ctrl K", AutoSize = true, Font = Theme.Small };
        readonly Label icon = new Label { Text = "", Font = new Font("Segoe MDL2 Assets", 12f), AutoSize = true };
        readonly Label place = new Label { AutoSize = true, Font = new Font("Segoe UI", 12f) };
        public SearchBox(string placeholder)
        {
            Radius = 26; Height = 54; Padding = new Padding(0);
            place.Text = placeholder;
            Controls.Add(icon); Controls.Add(Box); Controls.Add(hint); Controls.Add(place);
            place.Click += (s, e) => Box.Focus();
            Box.TextChanged += (s, e) => place.Visible = Box.Text == "";
            Resize += (s, e) => Layout_();
        }
        void Layout_()
        {
            icon.Location = new Point(20, (Height - icon.Height) / 2);
            Box.Location = new Point(52, (Height - Box.Height) / 2); Box.Width = Math.Max(50, Width - 140);
            place.Location = new Point(50, (Height - place.Height) / 2);
            hint.Location = new Point(Width - hint.Width - 22, (Height - hint.Height) / 2);
        }
        public void Recolor()
        {
            Box.BackColor = icon.BackColor = hint.BackColor = place.BackColor = Theme.Panel;
            Box.ForeColor = Theme.Text; icon.ForeColor = place.ForeColor = hint.ForeColor = Theme.Dim;
            Invalidate();
        }
    }

    /// <summary>One patient on the patients page.</summary>
    public class PatientCard : Control
    {
        public Patient P; public int Count; public string Last; public bool Pinned, Kb; bool hover;
        public PatientCard(Patient p, int count, string last)
        {
            P = p; Count = count; Last = last;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(232, 150); Margin = new Padding(0, 0, 14, 14); Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }

        public static string Ago(string when)
        {
            DateTime d; if (!Store.TryDateTime(when, out d)) return "No X-rays yet";
            var span = DateTime.Now - d;
            if (span.TotalMinutes < 60) return "just now";
            if (span.TotalDays < 1) return (int)span.TotalHours + " hours ago";
            if (span.TotalDays < 2) return "yesterday";
            if (span.TotalDays < 31) return (int)span.TotalDays + " days ago";
            if (span.TotalDays < 365) { int m = (int)(span.TotalDays / 30.4); return m + (m == 1 ? " month ago" : " months ago"); }
            int y = (int)(span.TotalDays / 365); return y + (y == 1 ? " year ago" : " years ago");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 20))
            {
                using (var b = new SolidBrush(hover || Kb ? Theme.Mix(Theme.Panel, Theme.Accent, 0.08) : Theme.Panel)) g.FillPath(b, p);
                using (var pen = new Pen(Kb ? Theme.Accent : hover ? Theme.Accent : Theme.Border, Kb ? 3f : 1f)) g.DrawPath(pen, p);
            }
            // avatar with the first letter
            string initial = string.IsNullOrEmpty(P.Name) ? "?" : P.Name.Trim().Substring(0, 1);
            using (var b = new SolidBrush(Theme.Mix(Theme.Accent, Theme.Panel, 0.8))) g.FillEllipse(b, 16, 14, 36, 36);
            TextRenderer.DrawText(g, initial, Theme.Bold, new Rectangle(16, 14, 36, 36), Theme.Primary == Color.White ? Theme.Text : Theme.Mix(Theme.Primary, Theme.Text, 0.3), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            // pinned mark (the patient code isn't shown)
            if (Pinned)
                TextRenderer.DrawText(g, "\uE718", new Font("Segoe MDL2 Assets", 11f), new Rectangle(Width - 44, 20, 26, 24), Theme.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            // name
            TextRenderer.DrawText(g, P.Name, new Font("Segoe UI Semibold", 11.5f), new Rectangle(16, 56, Width - 30, 26), Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            // count + when
            TextRenderer.DrawText(g, Count.ToString(), new Font("Segoe UI Semibold", 18f), new Point(14, 86), Theme.Text);
            int nw = TextRenderer.MeasureText(Count.ToString(), new Font("Segoe UI Semibold", 18f)).Width;
            TextRenderer.DrawText(g, "X-rays", Theme.Small, new Point(12 + nw, 98), Theme.Dim);
            TextRenderer.DrawText(g, Ago(Last), Theme.Small, new Point(16, 122), Theme.Dim);
            // arrow
            using (var b = new SolidBrush(Theme.Primary)) g.FillEllipse(b, Width - 50, Height - 50, 34, 34);
            TextRenderer.DrawText(g, "", new Font("Segoe MDL2 Assets", 10f), new Rectangle(Width - 50, Height - 50, 34, 34), Theme.PrimaryText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>Case timer: ▶ Start case / ● 12:34 Stop. Ticks while a case is running.</summary>
    public class CasePill : Control
    {
        readonly Timer t = new Timer { Interval = 1000 };
        public Func<string> CurrentPatientId;
        bool hover;
        public CasePill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(190, 36); Cursor = Cursors.Hand; Font = Theme.Bold;
            t.Tick += (s, e) => { if (Cases.Active != null) Invalidate(); };
            t.Start();
        }
        protected override void Dispose(bool disposing) { if (disposing) t.Dispose(); base.Dispose(disposing); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        public string TextNow()
        {
            var a = Cases.Active;
            string me = CurrentPatientId != null ? CurrentPatientId() : null;
            if (a == null) return "\u25B6  Start case";
            if (a.PatientId == me) return "\u25CF  " + Cases.Clock(a.Length) + "   Stop";
            string n = a.PatientName ?? ""; if (n.Length > 12) n = n.Substring(0, 12) + "…";
            return n + "  " + Cases.Clock(a.Length);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            var a = Cases.Active;
            string me = CurrentPatientId != null ? CurrentPatientId() : null;
            bool mine = a != null && a.PatientId == me;
            string s = TextNow();
            int w = Math.Min(Width, TextRenderer.MeasureText(s, Font).Width + 30);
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
            TextRenderer.DrawText(g, "✎", Theme.Bold, new Rectangle(10, 0, 20, Height), Theme.Gold, TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, has ? Note.Replace("\r", " ").Replace("\n", " ") : "Add a note…", Theme.UiFont, new Rectangle(32, 0, Width - 40, Height), has ? Theme.VText : Theme.VDim, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>Clock widget: big time, AM/PM and the date. Ticks by itself.</summary>
    public class ClockCard : Control
    {
        readonly Timer t = new Timer { Interval = 1000 };
        string last = "";
        public bool Compact;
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
            var big = new Font("Segoe UI Semibold", 26f);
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
        public bool Checked; bool hover;
        public Font GlyphFont = new Font("Segoe UI Symbol", 13f);
        public ToolBtn(string glyph, string tip, ToolTip tt, EventHandler click, int width = 40)
        {
            Text = glyph;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(width, 36); Cursor = Cursors.Hand; Margin = new Padding(0, 0, 4, 4);
            if (tt != null) tt.SetToolTip(this, tip);
            if (click != null) Click += click;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.VPanel);
            if (Checked || hover)
                using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 10))
                using (var b = new SolidBrush(Checked ? Theme.VAccent : Theme.VField)) g.FillPath(b, p);
            var f = Text.Length > 2 ? Theme.Bold : GlyphFont;
            TextRenderer.DrawText(g, Text, f, ClientRectangle, Checked ? Theme.VBack : Theme.VText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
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
