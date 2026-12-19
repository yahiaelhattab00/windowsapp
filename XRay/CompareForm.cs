using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Compare: up to six X-rays side by side (oldest on the left), each with its date and time under it.
    /// Link on (top right): zoom or move one and they all follow. Link off: each one zooms and moves on its own.
    /// + Add X-ray (or drag from the strip / the viewer's thumbnails) adds one; under each X-ray: swap it for another, open it, take it off.
    /// Wheel = zoom, drag = move, double-click = fit, L = link, A = add, F / F11 = full screen, 0 = fit all,
    /// ← → = another earlier X-ray (with two shown), Esc = close.</summary>
    public class CompareForm : Form
    {
        public const int Most = 6;
        static bool lastLinked = true;      // the Link switch is remembered while the app runs

        /// <summary>Set by the viewer: open this X-ray there (the ↗ button under each X-ray).</summary>
        public Action<string> OpenInViewer;

        internal readonly Font glyphFont = Theme.F("Segoe MDL2 Assets", 10.5f), barGlyphFont = Theme.F("Segoe MDL2 Assets", 11f);

        // ================================================================ one X-ray card
        internal class Pane : Control
        {
            public Bitmap Pic; public XImage Img; public bool IsNow;
            public string When = "", Sub = "";
            public CompareForm Owner_;
            public float Zoom = 1; public PointF Pan;      // Pan = share of the picture box, so linked cards match whatever their size
            public Pane()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                BackColor = Theme.VBack; AllowDrop = true;
            }

            const int Gap = 10, PillH = 46, BtnS = 34;
            internal Rectangle PillR { get { return new Rectangle(Gap, Height - PillH - Gap, Math.Max(10, Width - 2 * Gap), PillH); } }
            internal Rectangle PicR { get { return new Rectangle(Gap, Gap, Math.Max(10, Width - 2 * Gap), Math.Max(10, Height - PillH - 3 * Gap)); } }
            /// <summary>0 swap, 1 open, 2 take off.</summary>
            internal Rectangle Btn(int i)
            {
                var p = PillR;
                return new Rectangle(p.Right - 8 - (3 - i) * BtnS - (2 - i) * 4, p.Y + (PillH - BtnS) / 2, BtnS, BtnS);
            }
            bool Shows(int i) { return i != 2 || Owner_.panes.Count > 1; }
            int HitBtn(Point pt) { for (int i = 0; i < 3; i++) if (Shows(i) && Btn(i).Contains(pt)) return i; return -1; }
            static readonly string[] Glyphs = { "", "", "" };
            static readonly string[] Tips = { "Swap for another X-ray of this patient", "Open this X-ray in the viewer", "Take this X-ray off" };

            internal bool flash;
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(Theme.VBack);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var card = Theme.Mix(Theme.VBack, Theme.VPanel, 0.6);
                using (var path = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 16))
                using (var b = new SolidBrush(card)) g.FillPath(b, path);

                // the picture, clipped to its box
                var pr = PicR;
                if (Pic != null)
                {
                    var state = g.Save();
                    using (var clip = Theme.Round(pr, 10)) g.SetClip(clip);
                    float fit = Math.Min(pr.Width / (float)Pic.Width, pr.Height / (float)Pic.Height);
                    float z = fit * Zoom, w = Pic.Width * z, h = Pic.Height * z;
                    float x = pr.X + (pr.Width - w) / 2 + Pan.X * pr.Width, y = pr.Y + (pr.Height - h) / 2 + Pan.Y * pr.Height;
                    g.InterpolationMode = Zoom > 2 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(Pic, x, y, w, h);
                    g.Restore(state);
                }
                if (IsNow)
                {
                    var r = new Rectangle(pr.X + 10, pr.Y + 10, 52, 22);
                    using (var p = Theme.Round(r, 11)) using (var b = new SolidBrush(Color.FromArgb(200, 0, 0, 0))) g.FillPath(b, p);
                    TextRenderer.DrawText(g, "NOW", Theme.Caps, r, Theme.Gold, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                if (Math.Abs(Zoom - 1) > 0.001f)
                {
                    var r = new Rectangle(pr.Right - 66, pr.Y + 10, 56, 22);
                    using (var p = Theme.Round(r, 11)) using (var b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillPath(b, p);
                    TextRenderer.DrawText(g, Math.Round(Zoom * 100) + "%", Theme.Small, r, Theme.VText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }

                // the date pill with swap, open and take off
                var pill = PillR;
                using (var p = Theme.Round(pill, PillH / 2f)) using (var b = new SolidBrush(Theme.Mix(card, Theme.VText, 0.06))) g.FillPath(b, p);
                int firstBtn = Btn(0).X;
                int left = pill.X + 18, room = Math.Max(0, firstBtn - 8 - left);
                var whenSize = TextRenderer.MeasureText(g, When, Theme.Bold, new Size(room, PillH), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, When, Theme.Bold, new Rectangle(left, pill.Y, room, PillH), IsNow ? Theme.Gold : Theme.VText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                int subX = left + whenSize.Width + 12;
                if (Sub != "" && firstBtn - 8 - subX > 40)
                    TextRenderer.DrawText(g, Sub, Theme.Small, new Rectangle(subX, pill.Y, firstBtn - 8 - subX, PillH), Theme.VDim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                for (int i = 0; i < 3; i++)
                {
                    if (!Shows(i)) continue;
                    var r = Btn(i);
                    if (hoverBtn == i) using (var b = new SolidBrush(Theme.Mix(card, Theme.VText, 0.16))) g.FillEllipse(b, r);
                    TextRenderer.DrawText(g, Glyphs[i], Owner_.glyphFont, r, hoverBtn == i ? Theme.Gold : Theme.VText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                if (dropHere || flash) using (var p = Theme.Round(new RectangleF(1.5f, 1.5f, Width - 3.5f, Height - 3.5f), 16)) using (var pen = new Pen(Theme.Gold, 3)) g.DrawPath(pen, p);
            }

            int hoverBtn = -1; bool dropHere;
            protected override void OnMouseWheel(MouseEventArgs e) { Owner_.ZoomAt(this, e.Location, ZoomFeel.Wheel(e.Delta)); }
            Point down; PointF panAt; bool drag;
            protected override void OnMouseDown(MouseEventArgs e)
            {
                Focus(); Owner_.active = this;
                if (e.Button != MouseButtons.Left) return;
                int b = HitBtn(e.Location);
                if (b == 0) { Owner_.SwapPane(this); return; }
                if (b == 1) { Owner_.OpenPane(this); return; }
                if (b == 2) { Owner_.RemovePane(this); return; }
                if (PillR.Contains(e.Location)) return;
                drag = true; down = e.Location; panAt = Pan; Cursor = Cursors.SizeAll;
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                int hb = HitBtn(e.Location);
                if (hb != hoverBtn)
                {
                    hoverBtn = hb; Invalidate(PillR);
                    Cursor = hb >= 0 ? Cursors.Hand : drag ? Cursors.SizeAll : Cursors.Default;
                    Owner_.tips.SetToolTip(this, hb >= 0 ? Tips[hb] : "");
                }
                if (drag)
                {
                    var pr = PicR;
                    Pan = new PointF(panAt.X + (e.X - down.X) / (float)pr.Width, panAt.Y + (e.Y - down.Y) / (float)pr.Height);
                    Owner_.Follow(this);
                }
            }
            protected override void OnMouseLeave(EventArgs e) { if (hoverBtn >= 0) { hoverBtn = -1; Invalidate(); } base.OnMouseLeave(e); }
            protected override void OnMouseUp(MouseEventArgs e) { drag = false; if (hoverBtn < 0) Cursor = Cursors.Default; }
            protected override void OnMouseDoubleClick(MouseEventArgs e) { if (HitBtn(e.Location) < 0 && !PillR.Contains(e.Location)) Owner_.FitOne(this); }
            protected override void OnDragEnter(DragEventArgs e) { e.Effect = Owner_.CanTake(e.Data) ? DragDropEffects.Copy : DragDropEffects.None; if (e.Effect != DragDropEffects.None) { dropHere = true; Invalidate(); } }
            protected override void OnDragLeave(EventArgs e) { dropHere = false; Invalidate(); }
            protected override void OnDragDrop(DragEventArgs e) { dropHere = false; Invalidate(); Owner_.Take(e.Data, this); }
        }

        // ================================================================ a round (or pill) button in the top bar
        internal class BarBtn : Control
        {
            public string Glyph = "", Caption = ""; public bool On; bool hover;
            readonly Font glyph;
            public BarBtn(string glyph_, string caption, string tip, ToolTip tips, Font glyphFont)
            {
                Glyph = glyph_; Caption = caption; glyph = glyphFont;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                BackColor = Theme.VBack; Cursor = Cursors.Hand;
                Size = new Size(caption == "" ? 44 : 44 + TextRenderer.MeasureText(caption, Theme.Bold).Width + 12, 44);
                tips.SetToolTip(this, tip);
            }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
                var fill = On ? Theme.VAccent : Theme.Mix(Theme.VPanel, Theme.VText, hover ? 0.14 : 0.04);
                using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Height / 2f)) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                var fore = On ? Theme.VBack : hover ? Theme.Gold : Theme.VText;
                var gr = Caption == "" ? new Rectangle(0, 0, Width, Height) : new Rectangle(10, 0, 26, Height);
                TextRenderer.DrawText(g, Glyph, glyph, gr, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                if (Caption != "") TextRenderer.DrawText(g, Caption, Theme.Bold, new Rectangle(38, 0, Width - 44, Height), fore, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
        }

        /// <summary>The patient's initials and name, top left.</summary>
        internal class Chip : Control
        {
            public string Name_ = "", Initials = "";
            public Chip() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); BackColor = Theme.VBack; Height = 44; }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Height / 2f)) using (var b = new SolidBrush(Theme.Mix(Theme.VPanel, Theme.VText, 0.04))) g.FillPath(b, p);
                var c = new Rectangle(6, 6, Height - 12, Height - 12);
                using (var b = new SolidBrush(Theme.Mix(Theme.VPanel, Theme.VAccent, 0.35))) g.FillEllipse(b, c);
                TextRenderer.DrawText(g, Initials, Theme.Caps, c, Theme.VText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, Name_, Theme.Bold, new Rectangle(Height + 2, 0, Math.Max(0, Width - Height - 14), Height), Theme.VText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }

        internal readonly List<Pane> panes = new List<Pane>();
        internal Pane active;
        internal string lastError = "";
        internal bool Linked = lastLinked;
        internal readonly ToolTip tips = new ToolTip();
        readonly TableLayoutPanel grid;
        readonly Panel side;
        readonly FlowLayoutPanel strip;
        readonly Label bar;
        readonly BarBtn linkBtn, fullBtn, addBtn;
        readonly List<XImage> all, others;
        int at;
        readonly XImage now;
        bool full;

        /// <summary>Opens with the X-ray in the viewer and, unless others are given, the best earlier one beside it.</summary>
        public CompareForm(XImage current, GrayImage currentGray, IEnumerable<string> withIds = null)
        {
            now = current;
            Text = "Compare X-rays"; BackColor = Theme.VBack; KeyPreview = true; WindowState = FormWindowState.Maximized; Icon = MainForm.AppIcon;

            grid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.VBack, Padding = new Padding(10, 4, 10, 4), AllowDrop = true };
            grid.DragEnter += (s, e) => e.Effect = CanTake(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
            grid.DragDrop += (s, e) => Take(e.Data, null);

            // top bar: back, patient · Link, fit, + Add X-ray, full screen
            var top = new Panel { Dock = DockStyle.Top, Height = 68, BackColor = Theme.VBack };
            var back = new BarBtn("", "", "Close compare (Esc)", tips, barGlyphFont); back.Click += (s, e) => Close();
            var chip = new Chip();
            var pat = string.IsNullOrEmpty(current.PatientId) ? null : Store.GetPatient(current.PatientId);
            chip.Name_ = pat != null && !string.IsNullOrWhiteSpace(pat.Name) ? pat.Name.Trim() : "Compare";
            chip.Initials = Initials(chip.Name_);
            chip.Width = Math.Min(360, 44 + 16 + TextRenderer.MeasureText(chip.Name_, Theme.Bold).Width);
            linkBtn = new BarBtn("", "", Linked ? "Link on: zoom and move all X-rays together (L)" : "Link off: each X-ray zooms and moves on its own (L)", tips, barGlyphFont) { On = Linked };
            linkBtn.Click += (s, e) => SetLinked(!Linked);
            var fitBtn = new BarBtn("", "", "Fit all X-rays (0). Double-click one to fit it", tips, barGlyphFont); fitBtn.Click += (s, e) => FitAll();
            addBtn = new BarBtn("", "Add X-ray", "Add another X-ray of this patient (A)", tips, barGlyphFont); addBtn.Click += (s, e) => AddFromPicker();
            fullBtn = new BarBtn("", "", "Full screen (F)", tips, barGlyphFont); fullBtn.Click += (s, e) => FullScreen(!full);
            top.Controls.AddRange(new Control[] { back, chip, linkBtn, fitBtn, addBtn, fullBtn });
            top.Resize += (s, e) =>
            {
                int y = (top.Height - 44) / 2;
                back.Location = new Point(14, y); chip.Location = new Point(back.Right + 10, y);
                fullBtn.Location = new Point(top.Width - 14 - fullBtn.Width, y);
                addBtn.Location = new Point(fullBtn.Left - 16 - addBtn.Width, y);
                fitBtn.Location = new Point(addBtn.Left - 16 - fitBtn.Width, y);
                linkBtn.Location = new Point(fitBtn.Left - 8 - linkBtn.Width, y);
            };

            // this patient's other X-rays: drag one onto the pictures to add it (double-click works too)
            side = new Panel { Dock = DockStyle.Left, Width = 132, BackColor = Theme.VPanel };
            var sideTitle = new Label { Dock = DockStyle.Top, Height = 44, Text = "DRAG IN TO\nCOMPARE", ForeColor = Theme.VDim, Font = Theme.Caps, TextAlign = ContentAlignment.MiddleCenter };
            strip = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.VPanel, Padding = new Padding(10, 4, 0, 10) };
            side.Controls.Add(strip); side.Controls.Add(sideTitle);

            bar = new Label { Dock = DockStyle.Bottom, Height = 28, ForeColor = Theme.VDim, BackColor = Theme.VBack, TextAlign = ContentAlignment.MiddleCenter, Font = Theme.Small };
            Controls.Add(grid); Controls.Add(side); Controls.Add(top); Controls.Add(bar);

            all = string.IsNullOrEmpty(current.PatientId) ? new List<XImage>() : Store.ImagesOf(current.PatientId).Where(x => x.Id != current.Id).ToList();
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
                var p = active != null && panes.Contains(active) ? active : panes.FirstOrDefault();
                if (e.KeyCode == Keys.Escape) { if (full) FullScreen(false); else Close(); }
                else if (e.KeyCode == Keys.Right) ShowBefore(at + 1);
                else if (e.KeyCode == Keys.Left) ShowBefore(at - 1);
                else if (e.KeyCode == Keys.L) SetLinked(!Linked);
                else if (e.KeyCode == Keys.A) AddFromPicker();
                else if (e.KeyCode == Keys.F || e.KeyCode == Keys.F11) FullScreen(!full);
                else if (e.KeyCode == Keys.D0 || e.KeyCode == Keys.NumPad0) FitAll();
                else if (p != null && (e.KeyCode == Keys.Oemplus || e.KeyCode == Keys.Add)) ZoomAt(p, Centre(p), ZoomFeel.Step);
                else if (p != null && (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract)) ZoomAt(p, Centre(p), 1f / ZoomFeel.Step);
            };
        }

        static Point Centre(Pane p) { var r = p.PicR; return new Point(r.X + r.Width / 2, r.Y + r.Height / 2); }
        internal static string Initials(string name)
        {
            var words = (name ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return "";
            return (words[0].Substring(0, 1) + (words.Length > 1 ? words[1].Substring(0, 1) : "")).ToUpperInvariant();
        }

        // ---------------------------------------------------------- the panes
        internal Pane AddPane(XImage x, GrayImage g, bool isNow)
        {
            var p = new Pane { Owner_ = this, Img = x, IsNow = isNow, Dock = DockStyle.Fill, Margin = new Padding(6) };
            if (!Fill(p, x, g)) { p.Dispose(); return null; }
            if (Linked && panes.Count > 0) { var src = active != null && panes.Contains(active) ? active : panes[0]; p.Zoom = src.Zoom; p.Pan = src.Pan; }
            panes.Add(p);
            Arrange();
            return p;
        }

        bool Fill(Pane p, XImage x, GrayImage g)
        {
            try
            {
                if (g == null) g = ImageLoader.Load(x.FullPath);
                var bmp = Bmp(x, g);
                var old = p.Pic; p.Pic = bmp; if (old != null) old.Dispose();
                p.Img = x;
                p.When = When(x);
                p.Sub = Teeth(x) + (p.IsNow ? "" : Ago(x));
                p.Invalidate();
                return true;
            }
            catch (Exception ex) { lastError = ex.Message; Log.Write("Compare could not open " + x.Id, ex); bar.Text = "Couldn't open that X-ray."; return false; }
        }

        /// <summary>Adds an X-ray beside the others. Dropped on a card when all six are full, it takes that card's place.</summary>
        void Add(XImage x, Pane onto)
        {
            if (x == null) return;
            var have = panes.FirstOrDefault(p => p.Img != null && p.Img.Id == x.Id);
            if (have != null) { bar.Text = "That X-ray is already here."; Flash(have); return; }
            if (panes.Count >= Most)
            {
                if (onto == null) { bar.Text = Most + " X-rays at most: swap one (⇄ under it) or take one off (✕)."; return; }
                onto.IsNow = false;
                if (Fill(onto, x, null)) Arrange();
                return;
            }
            AddPane(x, null, false);
        }

        internal void RemovePane(Pane p)
        {
            if (panes.Count <= 1) return;
            panes.Remove(p);
            if (active == p) active = null;
            grid.Controls.Remove(p);
            if (p.Pic != null) p.Pic.Dispose();
            p.Dispose();
            Arrange();
        }

        /// <summary>The X-rays of this patient not shown yet, newest first.</summary>
        internal List<XImage> NotShown()
        {
            var shown = new HashSet<string>(panes.Where(p => p.Img != null).Select(p => p.Img.Id));
            var list = all.Where(x => !shown.Contains(x.Id)).ToList();
            if (now != null && !shown.Contains(now.Id)) list.Add(now);
            return list.OrderByDescending(x => x.Taken ?? "", StringComparer.Ordinal).ToList();
        }

        void AddFromPicker()
        {
            if (panes.Count >= Most) { bar.Text = Most + " X-rays at most: swap one (⇄ under it) or take one off (✕)."; return; }
            Pick(addBtn, "Add an X-ray", x => Add(x, null));
        }

        internal void SwapPane(Pane p)
        {
            Pick(p, "Swap for", x =>
            {
                if (p.IsDisposed || panes.Any(q => q != p && q.Img != null && q.Img.Id == x.Id)) return;
                bool wasNow = p.IsNow;
                p.IsNow = now != null && x.Id == now.Id;
                if (Fill(p, x, null)) Arrange(); else p.IsNow = wasNow;
            });
        }

        internal void OpenPane(Pane p)
        {
            if (p.Img == null) return;
            if (OpenInViewer == null) { bar.Text = "Open it from the patient's X-rays."; return; }
            var id = p.Img.Id; var open = OpenInViewer;
            Close();
            open(id);
        }

        /// <summary>A small dark window of this patient's other X-rays, next to the button that opened it; click one to pick it.</summary>
        void Pick(Control near, string title, Action<XImage> pick)
        {
            var list = NotShown();
            if (list.Count == 0) { bar.Text = all.Count == 0 ? "No other X-ray of this patient yet." : "All of this patient's X-rays are already here."; return; }
            var f = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, BackColor = Theme.VPanel, KeyPreview = true };
            bool done = false;
            Action close = () => { if (done) return; done = true; if (!f.IsDisposed) f.Close(); };
            var head = new Label { Dock = DockStyle.Top, Height = 38, Text = "  " + title + "  ·  " + list.Count + (list.Count == 1 ? " X-ray" : " X-rays"), ForeColor = Theme.VText, Font = Theme.Bold, TextAlign = ContentAlignment.MiddleLeft, BackColor = Theme.VPanel };
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.VPanel, Padding = new Padding(12, 2, 2, 8) };
            foreach (var x in list)
            {
                var t = new ThumbCtl(x) { Size = new Size(116, 140), Margin = new Padding(0, 0, 10, 10), Dark = true, ShowDate = true };
                tips.SetToolTip(t, When(x) + (string.IsNullOrEmpty(x.TakenBy) ? "" : "  ·  by " + x.TakenBy) + (string.IsNullOrEmpty(x.Teeth) ? "" : "  ·  Teeth " + x.Teeth));
                t.Click += (s, e) => { close(); pick(x); };
                flow.Controls.Add(t);
            }
            f.Controls.Add(flow); f.Controls.Add(head);
            int cols = Math.Min(5, list.Count), rows = Math.Min(3, (list.Count + cols - 1) / cols);
            bool scroll = list.Count > cols * rows;
            f.ClientSize = new Size(14 + cols * 126 + (scroll ? SystemInformation.VerticalScrollBarWidth : 0), 38 + 12 + rows * 150);
            var sc = near.PointToScreen(Point.Empty);
            var wa = Screen.FromControl(this).WorkingArea;
            int fx = near is Pane ? sc.X + (near.Width - f.Width) / 2 : sc.X + near.Width - f.Width;
            int fy = near is Pane ? sc.Y + near.Height - f.Height - 70 : sc.Y + near.Height + 8;
            f.Location = new Point(Math.Max(wa.Left, Math.Min(wa.Right - f.Width, fx)), Math.Max(wa.Top, Math.Min(wa.Bottom - f.Height, fy)));
            f.Paint += (s, e) => { using (var pen = new Pen(Theme.Mix(Theme.VPanel, Theme.VText, 0.2))) e.Graphics.DrawRectangle(pen, 0, 0, f.Width - 1, f.Height - 1); };
            f.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) close(); };
            f.Deactivate += (s, e) => { if (!IsDisposed) BeginInvoke(close); };
            f.Show(this);
        }

        /// <summary>Oldest on the left, newest on the right; up to four in one row, five or six in two rows of three.</summary>
        void Arrange()
        {
            var order = panes.OrderBy(p => p.Img != null ? p.Img.Taken ?? "" : "", StringComparer.Ordinal).ThenBy(p => p.IsNow ? 1 : 0).ToList();
            panes.Clear(); panes.AddRange(order);
            int n = Math.Max(1, panes.Count), cols = n <= 4 ? n : 3, rows = n <= 4 ? 1 : 2;
            grid.SuspendLayout();
            grid.Controls.Clear();
            grid.ColumnStyles.Clear(); grid.RowStyles.Clear();
            grid.ColumnCount = cols; grid.RowCount = rows;
            for (int c = 0; c < cols; c++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cols));
            for (int r = 0; r < rows; r++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));
            for (int i = 0; i < panes.Count; i++) grid.Controls.Add(panes[i], i % cols, i / cols);
            grid.ResumeLayout();
            Hint();
            Redraw();
        }

        void Hint()
        {
            bar.Text = panes.Count + (panes.Count == 1 ? " X-ray" : " X-rays") + " · Link " + (Linked ? "on: zoom and move together" : "off: each on its own")
                + " · wheel: zoom · drag: move · double-click: fit · ⇄ swap · ↗ open · ✕ take off"
                + (panes.Count == 2 && others.Count > 1 ? " · ← →: another earlier X-ray" : "") + " · Esc: close";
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
            if (Fill(before, x, null)) Arrange();
        }

        async void Flash(Pane p)
        {
            for (int k = 0; k < 2; k++) { p.flash = true; p.Invalidate(); await System.Threading.Tasks.Task.Delay(120); p.flash = false; p.Invalidate(); await System.Threading.Tasks.Task.Delay(120); }
        }

        void FullScreen(bool on)
        {
            full = on;
            SuspendLayout();
            if (on) { FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Normal; WindowState = FormWindowState.Maximized; }
            else { FormBorderStyle = FormBorderStyle.Sizable; WindowState = FormWindowState.Maximized; }
            ResumeLayout();
            fullBtn.Glyph = on ? "" : ""; fullBtn.Invalidate();
            tips.SetToolTip(fullBtn, on ? "Leave full screen (F or Esc)" : "Full screen (F)");
        }

        // ---------------------------------------------------------- dragging X-rays in
        internal bool CanTake(IDataObject d) { return ThumbCtl.DraggedId(d) != ""; }
        internal void Take(IDataObject d, Pane onto) { var id = ThumbCtl.DraggedId(d); if (id != "") Add(Store.GetImage(id), onto); }

        /// <summary>From the viewer: add another X-ray to this compare window.</summary>
        public void AddById(string id) { Add(Store.GetImage(id), null); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Maximized; Activate(); }

        static Bitmap Bmp(XImage x, GrayImage g) { return ImageOps.ToBitmap(ImageOps.Render(g, x), x.Filter); }
        /// <summary>The date and time under each X-ray, e.g. "30/11/2025 · 10:12 PM".</summary>
        internal static string When(XImage x)
        {
            var d = x.TakenAt;
            return d == DateTime.MinValue ? (x.Taken ?? "") : d.ToString("dd/MM/yyyy · " + Settings.TimeFormat, System.Globalization.CultureInfo.InvariantCulture);
        }
        static string Teeth(XImage x) { return string.IsNullOrEmpty(x.Teeth) ? "" : "Teeth " + x.Teeth; }
        string Ago(XImage x)
        {
            DateTime a = x.TakenAt, b = now.TakenAt; if (a == DateTime.MinValue || b == DateTime.MinValue) return "";
            var d = (b - a).TotalDays;
            if (Math.Abs(d) < 1) return "";
            string when = Math.Abs(d) < 60 ? Math.Round(Math.Abs(d)) + " days" : Math.Round(Math.Abs(d) / 30.4) + " months";
            return (string.IsNullOrEmpty(x.Teeth) ? "" : "  ·  ") + when + (d > 0 ? " before" : " after");
        }

        // ---------------------------------------------------------- zoom and move: together (Link on) or one at a time
        internal void ZoomAt(Pane p, Point at_, float k)
        {
            var r = p.PicR;
            float nz = Math.Max(0.5f, Math.Min(8f, p.Zoom * k)); k = nz / p.Zoom;
            float cx = (at_.X - r.X) / (float)r.Width - 0.5f, cy = (at_.Y - r.Y) / (float)r.Height - 0.5f;
            p.Pan = new PointF(cx - (cx - p.Pan.X) * k, cy - (cy - p.Pan.Y) * k);
            p.Zoom = nz;
            Follow(p);
        }
        /// <summary>One card changed: with Link on, the others take the same zoom and place.</summary>
        internal void Follow(Pane p)
        {
            active = p;
            if (!Linked) { p.Invalidate(); return; }
            foreach (var o in panes) if (o != p) { o.Zoom = p.Zoom; o.Pan = p.Pan; }
            Redraw();
        }
        internal void FitOne(Pane p) { p.Zoom = 1; p.Pan = PointF.Empty; Follow(p); }
        internal void FitAll() { foreach (var p in panes) { p.Zoom = 1; p.Pan = PointF.Empty; } Redraw(); }
        /// <summary>Turning Link back on lines every card up with the one used last.</summary>
        internal void SetLinked(bool on)
        {
            Linked = lastLinked = on;
            linkBtn.On = on; linkBtn.Invalidate();
            tips.SetToolTip(linkBtn, on ? "Link on: zoom and move all X-rays together (L)" : "Link off: each X-ray zooms and moves on its own (L)");
            if (on && panes.Count > 0) Follow(active != null && panes.Contains(active) ? active : panes[0]);
            Hint();
        }
        internal void Redraw() { foreach (var p in panes) p.Invalidate(); }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            foreach (var p in panes) if (p.Pic != null) p.Pic.Dispose();
            tips.Dispose(); glyphFont.Dispose(); barGlyphFont.Dispose();
            base.OnFormClosed(e);
        }

        // ---------------------------------------------------------- build check: ElhattabXRay.exe --selftest-compare <folder>
        /// <summary>Opens Compare off screen with made-up X-rays and checks Link, fit, the date under each X-ray and taking one off.</summary>
        public static int SelfTest(string folder)
        {
            var report = new StringBuilder(); bool ok = true;
            Action<bool, string> check = (c, what) => { report.AppendLine((c ? "ok   " : "FAIL ") + what); if (!c) ok = false; };
            bool was = lastLinked;
            try
            {
                Directory.CreateDirectory(folder);
                Func<int, GrayImage> pic = seed => { var g = new GrayImage(300, 200); for (int i = 0; i < g.Px.Length; i++) g.Px[i] = (byte)((i * seed) % 255); return g; };
                var a = new XImage { Id = "a", File = Path.Combine(folder, "a.png"), Style = Settings.OriginalStyle, PatientId = "", Taken = "2025-11-30 22:12:00", Teeth = "36" };
                var b = new XImage { Id = "b", File = Path.Combine(folder, "b.png"), Style = Settings.OriginalStyle, PatientId = "", Taken = "2026-07-17 15:28:00", Teeth = "" };
                var c2 = new XImage { Id = "c", File = Path.Combine(folder, "c.png"), Style = Settings.OriginalStyle, PatientId = "", Taken = "2026-08-03 20:47:00", Teeth = "" };
                lastLinked = true;
                using (var f = new CompareForm(c2, pic(3)))
                {
                    f.WindowState = FormWindowState.Normal; f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-5000, -5000); f.Size = new Size(1600, 900);
                    f.CreateControl(); f.PerformLayout();
                    check(f.panes.Count == 1, "opens with the X-ray from the viewer" + (f.lastError != "" ? " (" + f.lastError + ")" : ""));
                    var pa = f.AddPane(a, pic(5), false); var pb = f.AddPane(b, pic(7), false);
                    check(f.panes.Count == 3 && pa != null && pb != null, "three X-rays side by side");
                    check(f.panes[0].Img.Id == "a" && f.panes[2].Img.Id == "c", "oldest on the left, newest on the right");
                    f.PerformLayout();
                    check(pa.Width > 100 && pa.Height > 100, "cards get room (" + pa.Width + "x" + pa.Height + ")");
                    f.ZoomAt(pa, new Point(pa.Width / 3, pa.Height / 3), 2f);
                    check(f.panes.All(p => Math.Abs(p.Zoom - 2f) < 0.001f && p.Pan == pa.Pan), "Link on: zooming one zooms them all to the same place");
                    f.SetLinked(false);
                    f.ZoomAt(pb, new Point(pb.Width / 2, pb.Height / 2), 1.5f);
                    check(Math.Abs(pb.Zoom - 3f) < 0.001f && Math.Abs(pa.Zoom - 2f) < 0.001f, "Link off: zooming one leaves the others as they were");
                    f.SetLinked(true);
                    check(f.panes.All(p => Math.Abs(p.Zoom - 3f) < 0.001f && p.Pan == pb.Pan), "Link back on: all line up with the one used last");
                    f.FitOne(pa);
                    check(f.panes.All(p => p.Zoom == 1 && p.Pan == PointF.Empty), "double-click fits (all of them with Link on)");
                    f.ZoomAt(pa, new Point(10, 10), 4f); f.FitAll();
                    check(f.panes.All(p => p.Zoom == 1 && p.Pan == PointF.Empty), "Fit button fits them all");
                    var expect = "30/11/2025 · " + new DateTime(2025, 11, 30, 22, 12, 0).ToString(Settings.TimeFormat, System.Globalization.CultureInfo.InvariantCulture);
                    check(pa.When == expect, "date and time under the X-ray: " + pa.When);
                    check(pa.Sub.Contains("Teeth 36") && pa.Sub.Contains("months before"), "teeth and how long before: " + pa.Sub);
                    check(f.NotShown().Count == 0, "nothing left to add when every X-ray is shown");
                    using (var bmp = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height)); bmp.Save(Path.Combine(folder, "compare.png")); }
                    check(File.Exists(Path.Combine(folder, "compare.png")), "draws without errors (compare.png)");
                    f.RemovePane(pb);
                    check(f.panes.Count == 2 && !f.panes.Contains(pb), "the ✕ takes one off");
                    f.RemovePane(f.panes[0]); f.RemovePane(f.panes[0]);
                    check(f.panes.Count == 1, "the last X-ray can't be taken off");
                    check(Initials("ahmed  el sayed") == "AE" && Initials("") == "", "patient initials");
                }
                // gentle zoom: a wheel step follows the size of the scroll, so trackpads don't race in
                float one = ZoomFeel.Wheel(120, 0), tenSmall = 1f;
                for (int i = 0; i < 10; i++) tenSmall *= ZoomFeel.Wheel(12, 0);
                check(Math.Abs(one - 1.08f) < 0.001f, "Gentle: one wheel notch zooms 8% (" + one + ")");
                check(Math.Abs(tenSmall - one) < 0.001f, "ten small trackpad scrolls zoom the same as one notch (" + tenSmall + ")");
                check(Math.Abs(ZoomFeel.Wheel(-120, 0) * one - 1f) < 0.001f, "one notch back undoes one notch in");
                check(Math.Abs(ZoomFeel.Wheel(100000, 2) - (float)Math.Pow(1.2, 3)) < 0.001f, "a huge scroll counts as 3 notches at most");
                check(Math.Abs(ZoomFeel.Wheel(120, 2) - 1.2f) < 0.001f, "Fast is the old 20% per notch");
                using (var cv = new ImageCanvas { Size = new Size(800, 600) })
                {
                    cv.SetImage(new Bitmap(1500, 1000), false);
                    float fit = cv.Zoom;
                    check(Math.Abs(fit - Math.Min(780f / 1500, 580f / 1000)) < 0.001f, "a new X-ray opens fitted to the window (" + Math.Round(fit * 100) + "%)");
                    for (int i = 0; i < 200; i++) cv.ZoomAt(ZoomFeel.Wheel(120, 2), new PointF(400, 300));
                    check(cv.Zoom <= 8.001f, "zooming in stops at 8× the X-ray's own pixels (" + Math.Round(cv.Zoom * 100) + "%)");
                    for (int i = 0; i < 400; i++) cv.ZoomAt(ZoomFeel.Wheel(-120, 2), new PointF(400, 300));
                    check(cv.Zoom >= fit * 0.5f - 0.001f, "zooming out stops at half the fitted size (" + Math.Round(cv.Zoom * 100) + "%)");
                    cv.ZoomAt(1.5f, new PointF(100, 100));
                    var b0 = cv.ImageBounds; float z0 = cv.Zoom;
                    cv.ZoomAt(ZoomFeel.Wheel(120, 0), new PointF(250, 200));
                    float ix0 = (250 - b0.X) / z0, ix1 = (250 - cv.ImageBounds.X) / cv.Zoom;
                    check(Math.Abs(ix0 - ix1) < 2f, "zoom stays around the mouse pointer");
                }
            }
            catch (Exception ex) { check(false, "crashed: " + ex); }
            lastLinked = was;
            report.AppendLine(ok ? "PASS" : "FAIL");
            try { File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString(), Encoding.UTF8); } catch { }
            return ok ? 0 : 1;
        }
    }
}
