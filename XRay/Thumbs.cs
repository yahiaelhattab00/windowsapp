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
        static readonly ConcurrentDictionary<string, bool> failed = new ConcurrentDictionary<string, bool>();
        static readonly ConcurrentDictionary<string, List<Action>> busy = new ConcurrentDictionary<string, List<Action>>();
        static readonly System.Threading.SemaphoreSlim gate = new System.Threading.SemaphoreSlim(3);   // KP's X-rays are 4 MB each, often on a network drive

        static readonly ConcurrentDictionary<string, double> scales = new ConcurrentDictionary<string, double>();
        static string Key(XImage x) { return x.Id + "|" + x.Rotation + x.FlipH + x.Brightness + "," + x.Contrast + "," + x.Gamma + x.Invert + x.Sharpen + "s" + ImageOps.StyleOf(x) + "x" + Enhance.Extra + "f" + x.Filter + "v5m" + Enhance.ModelVersion; }

        /// <summary>Returns the preview if ready; otherwise starts making it and calls back on the UI thread.</summary>
        public static Bitmap Get(XImage x, Control ui, Action done)
        {
            Bitmap b;
            if (pics.TryGetValue(Key(x), out b)) return b;
            if (failed.ContainsKey(x.Id)) return null;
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
                    pics[Key(copy)] = ImageOps.ToBitmap(ImageOps.Render(g, adj, sc), copy.Filter);
                }
                catch (Exception ex) { failed[copy.Id] = true; Log.Write("No preview for " + copy.FullPath, ex); }
                finally { gate.Release(); }
                List<Action> w; busy.TryRemove(job, out w);
                if (w != null) { List<Action> all; lock (w) all = w.ToList(); foreach (var a in all) a(); }
            });
            return null;
        }

        public static bool Failed(XImage x) { return failed.ContainsKey(x.Id); }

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
            Size = new Size(196, 252); Margin = new Padding(0, 0, 12, 12); Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);
            var box = new RectangleF(2, 2, Width - 4, Height - 4);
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
                var shade = new RectangleF(box.X, box.Bottom - 46, box.Width, 46);
                using (var lg = new LinearGradientBrush(shade, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(190, 0, 0, 0), LinearGradientMode.Vertical)) g.FillRectangle(lg, shade);
                if (Img.Hidden) using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) { g.FillRectangle(b, box); TextRenderer.DrawText(g, "Removed", Theme.Bold, Rectangle.Round(box), Theme.Orange, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); }
                g.Restore(state);
                string time = Img.TakenAt == DateTime.MinValue ? "" : Img.TakenAt.ToString(ShowDate ? "d MMM yy" : Settings.TimeFormat);
                TextRenderer.DrawText(g, time, Theme.Bold, new Rectangle(12, Height - 30, Width / 2, 22), Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                if (Img.Teeth != "")
                    TextRenderer.DrawText(g, Img.Teeth, Theme.Bold, new Rectangle(Width / 2 - 6, Height - 30, Width / 2 - 8, 22), Color.White, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if (Img.Note != "" || (Img.Marks != null && Img.Marks.Count > 0))
                {
                    string tag = (Img.Note != "" ? "✎" : "") + (Img.Marks != null && Img.Marks.Count > 0 ? " ⟷" : "");
                    var r = new RectangleF(Width - 46, 10, 36, 22);
                    using (var p = Theme.Round(r, 11)) using (var b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillPath(b, p);
                    TextRenderer.DrawText(g, tag.Trim(), Theme.Small, Rectangle.Round(r), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                Color edge = Selected ? Theme.Gold : Kb ? Theme.Accent : Newest ? (Dark ? Theme.VAccent : Theme.Accent) : hover ? (Dark ? Theme.VDim : Theme.Primary) : Color.Empty;
                if (edge != Color.Empty) using (var pen = new Pen(edge, Selected || Kb ? 4f : Newest ? 3f : 2f)) g.DrawPath(pen, path);
                if (Kb && Selected) using (var pen = new Pen(Theme.Cream, 1.5f)) g.DrawPath(pen, path);
                if (Selected)
                {
                    using (var b = new SolidBrush(Theme.Gold)) g.FillEllipse(b, 10, 10, 26, 26);
                    TextRenderer.DrawText(g, "\uE73E", new Font("Segoe MDL2 Assets", 10f), new Rectangle(10, 10, 26, 26), Theme.Brand, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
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
}
