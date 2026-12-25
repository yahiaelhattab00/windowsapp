using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Small previews, made in the background and kept in memory.</summary>
    public static class ThumbCache
    {
        static readonly ConcurrentDictionary<string, GrayImage> small = new ConcurrentDictionary<string, GrayImage>();
        static readonly ConcurrentDictionary<string, Bitmap> pics = new ConcurrentDictionary<string, Bitmap>();
        // when a preview couldn't be made (file still being written, network folder asleep) it is tried again 30 s later, not never
        static readonly ConcurrentDictionary<string, DateTime> failed = new ConcurrentDictionary<string, DateTime>();
        static bool FailedNow(string id) { DateTime t; return failed.TryGetValue(id, out t) && (DateTime.Now - t).TotalSeconds < 30; }
        static readonly ConcurrentDictionary<string, List<Action>> busy = new ConcurrentDictionary<string, List<Action>>();
        static readonly System.Threading.SemaphoreSlim gate = new System.Threading.SemaphoreSlim(3);   // KP's X-rays are 4 MB each, often on a network drive

        static readonly ConcurrentDictionary<string, double> scales = new ConcurrentDictionary<string, double>();
        static string Key(XImage x) { return x.Id + "|" + x.Rotation + x.FlipH + x.Brightness + "," + x.Contrast + "," + x.Gamma + x.Invert + x.Sharpen + "s" + ImageOps.StyleOf(x) + "x" + Enhance.Extra + "f" + x.Filter + "v6m" + Enhance.ModelVersion; }

        /// <summary>Returns the preview if ready; otherwise starts making it and calls back on the UI thread.</summary>
        public static Bitmap Get(XImage x, Control ui, Action done)
        {
            Bitmap b;
            if (pics.TryGetValue(Key(x), out b)) return b;
            if (FailedNow(x.Id)) return null;
            var copy = x;
            string job = Key(x);
            Action callback = () => { try { if (ui.IsHandleCreated && !ui.IsDisposed) ui.BeginInvoke(done); } catch { } };
            List<Action> waiting;
            if (busy.TryGetValue(job, out waiting)) { lock (waiting) waiting.Add(callback); return null; }
            waiting = new List<Action> { callback };
            if (!busy.TryAdd(job, waiting)) return null;
            Task.Run(() =>
            {
                gate.Wait();
                try
                {
                    GrayImage g;
                    if (!small.TryGetValue(copy.Id, out g))
                    {
                        var full = ImageLoader.Load(copy.FullPath);
                        g = ImageOps.Downscale(full, 400);
                        small[copy.Id] = g; scales[copy.Id] = (double)g.W / full.W;
                    }
                    var adj = new XImage { Rotation = copy.Rotation, FlipH = copy.FlipH, Brightness = copy.Brightness, Contrast = copy.Contrast, Gamma = copy.Gamma, Invert = copy.Invert, Sharpen = copy.Sharpen, Style = copy.Style, Filter = copy.Filter };
                    double sc; if (!scales.TryGetValue(copy.Id, out sc)) sc = 1.0;
                    string key = Key(copy);
                    pics[key] = ImageOps.ToBitmap(ImageOps.Render(g, adj, sc), copy.Filter);
                    DateTime gone; failed.TryRemove(copy.Id, out gone);
                    Trim(copy.Id, key);
                }
                catch (Exception ex) { failed[copy.Id] = DateTime.Now; Log.Write("No preview for " + copy.FullPath, ex); }
                finally { gate.Release(); }
                List<Action> w; busy.TryRemove(job, out w);
                if (w != null) { List<Action> all; lock (w) all = w.ToList(); foreach (var a in all) a(); }
            });
            return null;
        }

        public static bool Failed(XImage x) { return FailedNow(x.Id); }

        /// <summary>Keeps memory in check while the app runs all day: an X-ray's older previews (before a brightness or turn
        /// change) are let go, and past a few hundred previews the oldest are dropped and made again when needed.
        /// Nothing is disposed here (a preview may be on screen); the memory is freed once nothing shows it.</summary>
        static void Trim(string id, string keep)
        {
            try
            {
                Bitmap b;
                foreach (var k in pics.Keys) if (k != keep && k.StartsWith(id + "|", StringComparison.Ordinal)) pics.TryRemove(k, out b);
                if (pics.Count > 600) foreach (var k in pics.Keys.Take(pics.Count - 450).ToList()) if (k != keep) pics.TryRemove(k, out b);
                if (small.Count > 600) { GrayImage g; double d; foreach (var k in small.Keys.Take(small.Count - 450).ToList()) if (k != id) { small.TryRemove(k, out g); scales.TryRemove(k, out d); } }
            }
            catch { }
        }

        public static void Draw(Graphics g, Bitmap pic, Rectangle box)
        {
            if (pic == null) return;
            float k = Math.Min((float)box.Width / pic.Width, (float)box.Height / pic.Height);
            float w = pic.Width * k, h = pic.Height * k;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(pic, box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        }
    }

    /// <summary>One X-ray in the patient's list: a rounded picture tile with the time and teeth on it.</summary>
    public class ThumbCtl : Control
    {
        public XImage Img;
        public bool Newest;          // also used as "selected" in the viewer's strip
        public bool Dark;            // in the dark viewer
        public bool Selected;        // ticked for a group action
        public bool Kb;              // highlighted by the keyboard
        public bool ShowDate;        // the date instead of the time (in the compare view)
        public bool Draggable;       // can be dragged onto the viewer or the compare view to compare
        public const string DragFormat = "ElhattabXRay.ImageId";
        /// <summary>Day title above the picture (first X-ray of a day), and the room kept for it (every X-ray of the page, so the pictures line up).</summary>
        public string Day; public int DayRoom;
        public static int DayHeight { get { return Theme.Bold.Height + Theme.Z(10); } }
        bool hover;
        Point downAt; bool down;

        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; downAt = e.Location; } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; base.OnMouseUp(e); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!Draggable || !down || e.Button != MouseButtons.Left || Img == null) return;
            var ds = SystemInformation.DragSize;
            if (Math.Abs(e.X - downAt.X) < ds.Width && Math.Abs(e.Y - downAt.Y) < ds.Height) return;
            down = false;
            var data = new DataObject(); data.SetData(DragFormat, Img.Id);
            DoDragDrop(data, DragDropEffects.Copy);
        }

        /// <summary>The X-ray id carried by a drag from a thumbnail ("" if the drag is something else).</summary>
        public static string DraggedId(IDataObject d) { try { return d != null && d.GetDataPresent(DragFormat) ? (d.GetData(DragFormat) as string ?? "") : ""; } catch { return ""; } }
        public ThumbCtl(XImage img)
        {
            Img = img;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Size = new Size(Theme.Z(196), Theme.Z(252)); Margin = new Padding(0, 0, Theme.Z(12), Theme.Z(12)); Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);
            if (Day != null) TextRenderer.DrawText(g, Day, Dark ? Theme.Small : Theme.Bold, new Rectangle(0, 0, Width, DayRoom - Theme.Z(4)), Dark ? Theme.VDim : Theme.Dim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var box = new RectangleF(2, DayRoom + 2, Width - 4, Height - DayRoom - 4);
            using (var path = Theme.Round(box, 14))
            {
                g.FillPath(Brushes.Black, path);
                var state = g.Save();
                g.SetClip(path);
                var pic = ThumbCache.Get(Img, this, Invalidate);
                if (pic != null)
                {
                    // fill the tile (crop the edges), like Victor Ray
                    float k = Math.Max(box.Width / pic.Width, box.Height / pic.Height);
                    float w = pic.Width * k, h = pic.Height * k;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(pic, box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
                }
                else
                    TextRenderer.DrawText(g, ThumbCache.Failed(Img) ? "Can't open" : "Loading…", Theme.Small, Rectangle.Round(box), Color.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                // bottom shade with time and teeth
                bool showBy = !string.IsNullOrWhiteSpace(Img.TakenBy);
                var shade = new RectangleF(box.X, box.Bottom - (showBy ? 62 : 46), box.Width, showBy ? 62 : 46);
                using (var lg = new LinearGradientBrush(shade, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(190, 0, 0, 0), LinearGradientMode.Vertical)) g.FillRectangle(lg, shade);
                if (Img.Hidden) using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) { g.FillRectangle(b, box); TextRenderer.DrawText(g, "Removed", Theme.Bold, Rectangle.Round(box), Theme.Orange, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); }
                g.Restore(state);
                string time = Img.TakenAt == DateTime.MinValue ? "" : Img.TakenAt.ToString(ShowDate ? "d MMM yy" : Settings.TimeFormat);
                // the time gets what the teeth leave; a date that is still too long is written smaller (the narrow pictures of Compare cut it)
                int teethW = Img.Teeth == "" ? 0 : Math.Min(Width / 2 - 8, TextRenderer.MeasureText(g, Img.Teeth, Theme.Bold, Size.Empty, TextFormatFlags.NoPadding).Width + 8), room = Width - 26 - teethW;
                var timeFont = TextRenderer.MeasureText(g, time, Theme.Bold, Size.Empty, TextFormatFlags.NoPadding).Width > room ? Theme.Caps : Theme.Bold;
                TextRenderer.DrawText(g, time, timeFont, new Rectangle(14, Height - 30, room, 22), Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                if (showBy)   // who took it (KP Dental's login, like KP shows it)
                    TextRenderer.DrawText(g, "by " + Img.TakenBy.Trim(), Theme.Small, new Rectangle(12, Height - 48, Width - 24, 18), Color.FromArgb(215, 215, 215), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (Img.Teeth != "")
                    TextRenderer.DrawText(g, Img.Teeth, Theme.Bold, new Rectangle(Width / 2 - 6, Height - 30, Width / 2 - 8, 22), Color.White, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if (Img.Note != "" || (Img.Marks != null && Img.Marks.Count > 0))
                {
                    bool note = Img.Note != "", marks = Img.Marks != null && Img.Marks.Count > 0;       // a pencil, a ruler, or both
                    var r = new RectangleF(Width - (note && marks ? 54 : 34), DayRoom + 10, note && marks ? 44 : 24, 24);
                    using (var p = Theme.Round(r, 12)) using (var b = new SolidBrush(Color.FromArgb(190, 0, 0, 0))) g.FillPath(b, p);
                    if (note) Icons.Draw(g, "pencil", new RectangleF(r.X, r.Y, 24, 24), 13, Color.White, 2.2f);
                    if (marks) Icons.Draw(g, "ruler", new RectangleF(r.Right - 24, r.Y, 24, 24), 13, Color.White, 2.2f);
                }
                Color edge = Selected ? Theme.Gold : Kb ? Theme.Accent : Newest ? (Dark ? Theme.VAccent : Theme.Accent) : hover ? (Dark ? Theme.VDim : Theme.Primary) : Color.Empty;
                if (edge != Color.Empty) using (var pen = new Pen(edge, Selected || Kb ? 4f : Newest ? 3f : 2f)) g.DrawPath(pen, path);
                if (Kb && Selected) using (var pen = new Pen(Theme.Cream, 1.5f)) g.DrawPath(pen, path);
                if (Selected)
                {
                    using (var b = new SolidBrush(Theme.Gold)) g.FillEllipse(b, 10, DayRoom + 10, 26, 26);
                    Icons.Letter(g, "\uE73E", 11f, new Rectangle(10, DayRoom + 10, 26, 26), Theme.Brand);
                }
            }
        }
    }

    /// <summary>One place in a bitewing / full-mouth mount.</summary>
    public class SlotCtl : Control
    {
        public int Index; public Slot Slot; public XImage Img; public bool Next;
        public SlotCtl(int index, Slot slot)
        {
            Index = index; Slot = slot;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Fill; Margin = new Padding(3); Cursor = Cursors.Hand; BackColor = Theme.Panel;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Back);
            var box = new Rectangle(2, 2, Width - 5, Height - 24);
            using (var bg = new SolidBrush(Img != null ? Color.Black : Theme.Panel)) g.FillRectangle(bg, box);
            if (Img != null)
            {
                var pic = ThumbCache.Get(Img, this, Invalidate);
                ThumbCache.Draw(g, pic, Rectangle.Inflate(box, -2, -2));
            }
            else TextRenderer.DrawText(g, Next ? "Next" : "", Theme.UiFont, box, Theme.Orange, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            using (var p = new Pen(Next ? Theme.Orange : Img != null ? Theme.Accent : Theme.Field, Next ? 3 : 1) { DashStyle = Img == null && !Next ? DashStyle.Dash : DashStyle.Solid })
                g.DrawRectangle(p, box);
            TextRenderer.DrawText(g, Slot.Label, Theme.Small, new Rectangle(0, Height - 22, Width, 20), Next ? Theme.Orange : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>
    /// The guide above a series mount (doctor's window only): which shot comes next, where it is in the mouth,
    /// how to hold the sensor, and Back / Skip. When every box is filled it says so and offers Print and New series.
    /// </summary>
    public class CaptureGuide : Control
    {
        public Template Tpl; public int Next = -1; public HashSet<int> Done = new HashSet<int>(); public bool Started;
        public readonly Pill BackBtn, SkipBtn, PrintBtn, NewBtn;
        const int MapW = 196;

        static readonly int[] Upper = { 18, 17, 16, 15, 14, 13, 12, 11, 21, 22, 23, 24, 25, 26, 27, 28 };
        static readonly int[] Lower = { 48, 47, 46, 45, 44, 43, 42, 41, 31, 32, 33, 34, 35, 36, 37, 38 };

        public CaptureGuide()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Top; Height = 92; BackColor = Theme.Panel;
            BackBtn = Theme.Btn("‹  Back", null); SkipBtn = Theme.Btn("Skip  ›", null);
            PrintBtn = Theme.Btn("Print the series", null); NewBtn = Theme.Btn("New series", null, 0, true);
            foreach (var b in new[] { BackBtn, SkipBtn, PrintBtn, NewBtn }) Controls.Add(b);
            Resize += (s, e) => Place();
        }

        public bool Complete { get { return Tpl != null && Next < 0; } }

        public void Set(Template tpl, int next, HashSet<int> done, bool started)
        {
            Tpl = tpl; Next = next; Done = done ?? new HashSet<int>(); Started = started;
            BackBtn.Visible = SkipBtn.Visible = !Complete;
            PrintBtn.Visible = NewBtn.Visible = Complete;
            Place(); Invalidate();
        }

        void Place()
        {
            int y = (Height - 36) / 2, x = Width - 8;
            foreach (var b in new[] { SkipBtn, BackBtn, NewBtn, PrintBtn })
            {
                if (!b.Visible) continue;
                x -= b.Width; b.Location = new Point(x, y); x -= 8;
            }
        }

        int ButtonsLeft { get { int l = Width; foreach (Control b in Controls) if (b.Visible) l = Math.Min(l, b.Left); return l; } }

        /// <summary>How to hold the sensor for this shot (short, the doctor knows the rest).</summary>
        public static string Tip(Slot sl)
        {
            var t = Teeth.Parse(sl.Teeth);
            bool upper = t.Count > 0 && t.All(n => n / 10 == 1 || n / 10 == 2);
            bool lower = t.Count > 0 && t.All(n => n / 10 == 3 || n / 10 == 4);
            if (sl.Bitewing) return "Bitewing  ·  the patient bites on the tab, beam straight across";
            bool front = t.Count > 0 && t.All(n => n % 10 <= 3);
            return "Periapical" + (upper ? ", upper" : lower ? ", lower" : "") + "  ·  sensor " + (front ? "upright (long side up and down)" : "lying sideways (long side along the teeth)");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Panel);
            var card = new Rectangle(0, 2, Width - 1, Height - 6);
            using (var path = Theme.Round(card, 10))
            using (var bg = new SolidBrush(Complete ? Color.FromArgb(28, Theme.Green) : Color.FromArgb(26, Theme.Orange)))
            using (var pen = new Pen(Complete ? Theme.Green : Theme.Orange, 1.5f)) { g.FillPath(bg, path); g.DrawPath(pen, path); }
            if (Tpl == null) return;
            var sl = Next >= 0 && Next < Tpl.Slots.Count ? Tpl.Slots[Next] : null;
            var hot = new HashSet<int>(sl != null ? Teeth.Parse(sl.Teeth) : new List<int>());
            var done = new HashSet<int>();
            foreach (int k in Done) if (k >= 0 && k < Tpl.Slots.Count) foreach (int n in Teeth.Parse(Tpl.Slots[k].Teeth)) done.Add(n);
            DrawMouth(g, new Rectangle(12, 12, MapW, Height - 26), hot, done);

            int tx = 12 + MapW + 16, tw = Math.Max(60, ButtonsLeft - tx - 8);
            if (sl == null)
            {
                TextRenderer.DrawText(g, "ALL " + Tpl.Slots.Count + " TAKEN", Theme.Caps, new Rectangle(tx, 14, tw, 16), Theme.Green, TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, Tpl.Name + " is complete  ✓", Theme.Big, new Rectangle(tx, 30, tw, 34), Theme.Text, TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, "Click a box below to retake one.", Theme.Small, new Rectangle(tx, 64, tw, 18), Theme.Dim, TextFormatFlags.EndEllipsis);
                return;
            }
            string cap = "NEXT SHOT  ·  " + (Next + 1) + " OF " + Tpl.Slots.Count + (Done.Count > 0 ? "  ·  " + Done.Count + " TAKEN" : "") + (Done.Contains(Next) ? "  ·  RETAKE" : "");
            TextRenderer.DrawText(g, cap, Theme.Caps, new Rectangle(tx, 12, tw, 16), Theme.Orange, TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, sl.Label + "   " + sl.Teeth, Theme.Big, new Rectangle(tx, 27, tw, 36), Theme.Text, TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, Tip(sl) + (Started ? "" : "   ·   the next X-ray fills this box"), Theme.Small, new Rectangle(tx, 64, tw, 18), Theme.Dim, TextFormatFlags.EndEllipsis);
        }

        /// <summary>Both arches as the doctor faces the patient: the next shot's teeth orange, teeth already taken green.</summary>
        static void DrawMouth(Graphics g, Rectangle r, HashSet<int> hot, HashSet<int> done)
        {
            float gap = 2f, w = (r.Width - gap * 15) / 16f, h = (r.Height - 8) / 2f;
            for (int row = 0; row < 2; row++)
            {
                var arch = row == 0 ? Upper : Lower;
                for (int i = 0; i < 16; i++)
                {
                    int n = arch[i];
                    float x = r.X + i * (w + gap), y = r.Y + row * (h + 8);
                    // back teeth sit a little lower (upper) or higher (lower), so it reads as a mouth
                    float lift = Math.Abs(i - 7.5f) * 0.9f;
                    var tr = new RectangleF(x, y + (row == 0 ? lift : 0), w, h - lift);
                    Color fill = hot.Contains(n) ? Theme.Orange : done.Contains(n) ? Color.FromArgb(150, Theme.Green) : Color.FromArgb(60, Theme.Dim);
                    using (var p = Theme.Round(tr, Math.Min(4, w / 2)))
                    using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                }
            }
            using (var pen = new Pen(Color.FromArgb(90, Theme.Dim), 1f) { DashStyle = DashStyle.Dot })
                g.DrawLine(pen, r.X + r.Width / 2f, r.Y, r.X + r.Width / 2f, r.Bottom);
        }
    }
}
