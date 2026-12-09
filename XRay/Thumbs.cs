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

        static string Key(XImage x) { return x.Id + "|" + x.Rotation + x.FlipH + x.Brightness + "," + x.Contrast + "," + x.Gamma + x.Invert + x.Sharpen; }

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
                        g = ImageOps.Downscale(ImageLoader.Load(copy.FullPath), 400);
                        small[copy.Id] = g;
                    }
                    var adj = new XImage { Rotation = copy.Rotation, FlipH = copy.FlipH, Brightness = copy.Brightness, Contrast = copy.Contrast, Gamma = copy.Gamma, Invert = copy.Invert, Sharpen = 0 };
                    pics[Key(copy)] = ImageOps.ToBitmap(ImageOps.Render(g, adj));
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

    /// <summary>One X-ray in the patient's list.</summary>
    public class ThumbCtl : Control
    {
        public XImage Img;
        public bool Newest;
        public ThumbCtl(XImage img)
        {
            Img = img;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Size = new Size(190, 230); Margin = new Padding(6); Cursor = Cursors.Hand; BackColor = Theme.Panel; ForeColor = Theme.Text;
        }

        protected override void OnMouseEnter(EventArgs e) { BackColor = Theme.Field; base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { BackColor = Theme.Panel; base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            var box = new Rectangle(6, 6, Width - 12, Height - 56);
            g.FillRectangle(Brushes.Black, box);
            var pic = ThumbCache.Get(Img, this, Invalidate);
            if (pic != null) ThumbCache.Draw(g, pic, box);
            else
                TextRenderer.DrawText(g, ThumbCache.Failed(Img) ? "Can't open" : "Loading…", Theme.Small, box, Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (Newest) using (var p = new Pen(Theme.Accent, 3)) g.DrawRectangle(p, 1, 1, Width - 3, Height - 3);
            if (Img.Hidden) using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) { g.FillRectangle(b, box); TextRenderer.DrawText(g, "Removed", Theme.UiFont, box, Theme.Orange, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); }
            string t1 = Teeth.Describe(Img.Teeth);
            string t2 = Img.TakenAt.ToString("dd/MM/yyyy  h:mm tt") + (Img.Note != "" ? "  ✎" : "");
            TextRenderer.DrawText(g, t1, Theme.UiFont, new Rectangle(6, Height - 48, Width - 12, 22), Img.Teeth == "" ? Theme.Dim : Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, t2, Theme.Small, new Rectangle(6, Height - 26, Width - 12, 20), Theme.Dim, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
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
