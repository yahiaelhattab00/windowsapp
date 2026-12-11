using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Hataba cleans the screen: pixel smudges and dust appear on the window, a cloth sweeps across in rows
    /// wiping them off, and sparkles twinkle where it's clean. About 4 seconds, only over the window he stands in
    /// (never the patient's screen, never over the X-ray), clicks go straight through it, and it ends by itself.
    /// Settings → Hataba can turn it off.</summary>
    public class HatabaWipe : Form
    {
        static HatabaWipe current;
        public static bool Running { get { return current != null && !current.IsDisposed; } }

        /// <summary>Cleans the host window. avoid (screen pixels, may be empty) stays untouched: the X-ray.</summary>
        public static bool Start(Form host, Rectangle avoid, params Form[] above)
        {
            try
            {
                var s = Settings.Current; if (s != null && !s.HatabaWipe) return false;
                if (host == null || host.IsDisposed || !host.Visible || host.WindowState == FormWindowState.Minimized) return false;
                if (Running) return true;
                current = new HatabaWipe(host, avoid, above);
                current.Show(host);
                current.Raise();
                return true;
            }
            catch (Exception ex) { Log.Write("Hataba's screen cleaning", ex); return false; }
        }

        static readonly Color Key = Color.FromArgb(255, 0, 255);
        static readonly int[] Dirt = { Color.FromArgb(128, 112, 92).ToArgb(), Color.FromArgb(150, 134, 110).ToArgb(), Color.FromArgb(172, 158, 134).ToArgb(), Color.FromArgb(105, 96, 84).ToArgb() };
        readonly Timer tick = new Timer { Interval = 40 };
        readonly Form[] above;
        readonly int gw, gh, cell;
        readonly byte[] dirt;          // 0 clean, 1..4 a smudge shade
        readonly float[] reveal;       // when each dirty cell shows up (0..1 of the first half second)
        readonly Bitmap frame;
        readonly Random rnd = new Random();
        readonly List<float[]> sparks = new List<float[]>();   // x, y, age, life
        readonly DateTime start;
        const double DirtIn = 0.5, Sweep = 3.0, Total = 6.5;
        const int Bands = 3;

        HatabaWipe(Form host, Rectangle avoid, Form[] above)
        {
            this.above = above ?? new Form[0];
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            BackColor = Key; TransparencyKey = Key; DoubleBuffered = true;
            Bounds = host.RectangleToScreen(host.ClientRectangle);
            if (!avoid.IsEmpty)
            {
                // the X-ray stays exactly as it is: nothing is ever drawn over it
                var r = new Rectangle(avoid.X - Left, avoid.Y - Top, avoid.Width, avoid.Height);
                r.Inflate(6, 6);
                var reg = new Region(new Rectangle(0, 0, Width, Height)); reg.Exclude(r); Region = reg;
            }
            cell = Math.Max(5, (int)Math.Round(6 * host.DeviceDpi / 96f));
            gw = Math.Max(16, Width / cell + 1); gh = Math.Max(12, Height / cell + 1);
            dirt = new byte[gw * gh]; reveal = new float[gw * gh];
            MakeDirt();
            frame = new Bitmap(gw, gh, PixelFormat.Format32bppRgb);
            start = DateTime.Now;
            tick.Tick += (s, e) => Step();
            tick.Start();
        }

        /// <summary>Fingerprints, smears and a sprinkle of dust.</summary>
        void MakeDirt()
        {
            int blobs = 7 + rnd.Next(5);
            for (int b = 0; b < blobs; b++)
            {
                int cx = rnd.Next(gw), cy = rnd.Next(gh), rx = 3 + rnd.Next(7), ry = 2 + rnd.Next(5);
                byte shade = (byte)(1 + rnd.Next(4));
                bool print = rnd.Next(3) == 0;          // a fingerprint: rings
                for (int y = cy - ry; y <= cy + ry; y++)
                    for (int x = cx - rx; x <= cx + rx; x++)
                    {
                        if (x < 0 || y < 0 || x >= gw || y >= gh) continue;
                        double dx = (x - cx) / (double)rx, dy = (y - cy) / (double)ry, d = dx * dx + dy * dy;
                        if (d > 1 || rnd.NextDouble() < d * 0.6) continue;           // ragged edges
                        if (print && ((int)(Math.Sqrt(d) * 5)) % 2 == 1) continue;
                        Put(x, y, shade);
                    }
            }
            int specks = gw * gh / 90;
            for (int i = 0; i < specks; i++) Put(rnd.Next(gw), rnd.Next(gh), (byte)(1 + rnd.Next(4)));
        }

        void Put(int x, int y, byte shade) { int i = y * gw + x; dirt[i] = shade; reveal[i] = (float)rnd.NextDouble(); }

        protected override CreateParams CreateParams
        {
            // see-through to clicks, never takes the focus, no taskbar button
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 /*LAYERED*/ | 0x20 /*TRANSPARENT*/ | 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/; return cp; }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        /// <summary>Keeps Hataba and his bubble in front.</summary>
        void Raise()
        {
            foreach (var f in above)
                if (f != null && !f.IsDisposed && f.Visible && f.IsHandleCreated)
                    SetWindowPos(f.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // NOSIZE | NOMOVE | NOACTIVATE
        }

        // the cloth: where it is along its zigzag (cells), and its size
        int clothX = -100, clothY = -100, clothW, clothH; bool clothLeft;

        void Step()
        {
            double t = (DateTime.Now - start).TotalSeconds;
            if (t > Total) { Close(); return; }
            double dirtShown = Math.Min(1, t / DirtIn);

            // the cloth zigzags: band 1 left to right, band 2 back, band 3 across again
            clothH = Math.Max(6, gh / Bands + 2); clothW = Math.Max(10, Math.Min(gw / 4, clothH * 2));
            double sw = (t - DirtIn) / Sweep;
            if (sw >= 0 && sw <= 1)
            {
                double along = sw * Bands; int band = Math.Min(Bands - 1, (int)along); double f = along - band;
                clothLeft = band % 2 == 1;
                int span = gw + clothW;
                clothX = clothLeft ? gw - (int)(f * span) : (int)(f * span) - clothW;
                clothY = band * gh / Bands - 1 + (int)(Math.Sin(f * Math.PI * 6) * 1.5);     // a little wobble, like a hand
                for (int y = Math.Max(0, clothY); y < Math.Min(gh, clothY + clothH); y++)
                    for (int x = Math.Max(0, clothX); x < Math.Min(gw, clothX + clothW); x++)
                    {
                        int i = y * gw + x;
                        if (dirt[i] != 0) { dirt[i] = 0; if (rnd.Next(14) == 0) sparks.Add(new[] { (float)x, (float)y, 0f, 0.5f + (float)rnd.NextDouble() * 0.5f }); }
                    }
                // the band behind the cloth catches the light now and then
                if (rnd.Next(3) == 0) { int bx = clothLeft ? clothX + clothW + rnd.Next(6) : clothX - 1 - rnd.Next(6); int by = clothY + rnd.Next(clothH); if (bx >= 0 && bx < gw && by >= 0 && by < gh) sparks.Add(new[] { (float)bx, (float)by, 0f, 0.6f }); }
            }
            else if (sw > 1) { clothX = -100; if (sparks.Count == 0) { Close(); return; } }

            for (int i = sparks.Count - 1; i >= 0; i--) { sparks[i][2] += 0.04f; if (sparks[i][2] > sparks[i][3]) sparks.RemoveAt(i); }

            var bd = frame.LockBits(new Rectangle(0, 0, gw, gh), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                var px = new int[gw * gh]; int key = Key.ToArgb();
                for (int i = 0; i < px.Length; i++) px[i] = dirt[i] != 0 && reveal[i] <= dirtShown ? Dirt[dirt[i] - 1] : key;
                DrawCloth(px);
                foreach (var s in sparks) DrawSpark(px, (int)s[0], (int)s[1], s[2] / s[3]);
                for (int y = 0; y < gh; y++) Marshal.Copy(px, y * gw, bd.Scan0 + y * bd.Stride, gw);
            }
            finally { frame.UnlockBits(bd); }
            Invalidate();
            if (DateTime.Now.Millisecond < 45) Raise();
        }

        void Set(int[] px, int x, int y, int argb) { if (x >= 0 && y >= 0 && x < gw && y < gh) px[y * gw + x] = argb; }

        /// <summary>A teal microfibre cloth with stitched edges and a lighter stripe, crumpled at the trailing side.</summary>
        void DrawCloth(int[] px)
        {
            if (clothX < -clothW) return;
            int edge = Color.FromArgb(24, 92, 96).ToArgb(), body = Color.FromArgb(48, 170, 170).ToArgb(), light = Color.FromArgb(130, 220, 215).ToArgb(), foam = Color.FromArgb(250, 252, 255).ToArgb();
            for (int y = 0; y < clothH; y++)
                for (int x = 0; x < clothW; x++)
                {
                    bool border = y == 0 || x == 0 || y == clothH - 1 || x == clothW - 1;
                    int c = border ? edge : (y % 4 == 1 ? light : body);
                    if (!border && (x + y) % 7 == 0) c = light;
                    Set(px, clothX + x, clothY + y, c);
                }
            // soap foam spilling off the leading edge
            int lead = clothLeft ? clothX - 1 : clothX + clothW;
            for (int y = 1; y < clothH - 1; y++) if (rnd.Next(3) == 0) Set(px, lead + (clothLeft ? -rnd.Next(2) : rnd.Next(2)), clothY + y, foam);
        }

        /// <summary>A four-point pixel star that grows then fades.</summary>
        void DrawSpark(int[] px, int x, int y, float age)
        {
            int w = Color.White.ToArgb(), yl = Color.FromArgb(255, 236, 140).ToArgb();
            int r = age < 0.3f ? 1 : age < 0.7f ? 2 : 1;
            Set(px, x, y, w);
            for (int k = 1; k <= r; k++) { int c = k == r ? yl : w; Set(px, x + k, y, c); Set(px, x - k, y, c); Set(px, x, y + k, c); Set(px, x, y - k, c); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; g.SmoothingMode = SmoothingMode.None;
            g.DrawImage(frame, new Rectangle(0, 0, gw * cell, gh * cell), new Rectangle(0, 0, gw, gh), GraphicsUnit.Pixel);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            tick.Stop();
            if (current == this) current = null;
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tick.Dispose(); frame.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
