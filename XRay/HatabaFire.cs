using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Retro pixel flames that rise up the bottom of a window for a few seconds when Hataba is furious.
    /// Only over the window he stands in (never the patient's screen), clicks go straight through it, and it ends by
    /// itself. Settings → Hataba can turn it off.</summary>
    public class HatabaFire : Form
    {
        static HatabaFire current;

        /// <summary>Flames over the host window, under Hataba and his bubble.</summary>
        public static void Burst(Form host, params Form[] above)
        {
            try
            {
                var s = Settings.Current; if ((s != null && !s.HatabaFire) || Light.On) return;
                if (host == null || host.IsDisposed || !host.Visible || host.WindowState == FormWindowState.Minimized) return;
                if (current != null && !current.IsDisposed) { current.fuelUntil = DateTime.Now.AddSeconds(Seconds); return; }
                current = new HatabaFire(host, above);
                current.Show(host);
                current.Raise();
            }
            catch (Exception ex) { Log.Write("Hataba's fire", ex); }
        }

        const double Seconds = 3.5;
        static readonly Color Key = Color.FromArgb(255, 0, 255);
        readonly Timer tick = new Timer { Interval = 45 };
        readonly Form[] above;
        readonly int gw, gh, cell;
        readonly byte[] heat;
        readonly Bitmap frame;
        readonly int[] pal;
        readonly Random rnd = new Random();
        DateTime fuelUntil, endBy;

        HatabaFire(Form host, Form[] above)
        {
            this.above = above ?? new Form[0];
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            BackColor = Key; TransparencyKey = Key; DoubleBuffered = true;
            Bounds = host.RectangleToScreen(host.ClientRectangle);
            cell = Math.Max(6, (int)Math.Round(8 * host.DeviceDpi / 96f));
            gw = Math.Max(10, Width / cell + 1);
            gh = Math.Max(12, (int)(Height * 0.42) / cell);
            heat = new byte[gw * gh];
            frame = new Bitmap(gw, gh, PixelFormat.Format32bppRgb);
            pal = Palette();
            fuelUntil = DateTime.Now.AddSeconds(Seconds);
            endBy = DateTime.Now.AddSeconds(Seconds + 6);
            tick.Tick += (s, e) => Step();
            tick.Start();
        }

        protected override CreateParams CreateParams
        {
            // see-through to clicks, never takes the focus, no taskbar button
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 /*LAYERED*/ | 0x20 /*TRANSPARENT*/ | 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/; return cp; }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        /// <summary>Keeps Hataba and his bubble in front of the flames.</summary>
        void Raise()
        {
            foreach (var f in above)
                if (f != null && !f.IsDisposed && f.Visible && f.IsHandleCreated)
                    SetWindowPos(f.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // NOSIZE | NOMOVE | NOACTIVATE
        }

        /// <summary>0 is see-through, then dark red, red, orange, yellow, near white.</summary>
        static int[] Palette()
        {
            Color[] stops = { Color.FromArgb(70, 8, 4), Color.FromArgb(150, 20, 6), Color.FromArgb(215, 50, 10), Color.FromArgb(245, 110, 20), Color.FromArgb(255, 175, 40), Color.FromArgb(255, 225, 90), Color.FromArgb(255, 250, 200) };
            var p = new int[37];
            p[0] = Key.ToArgb();
            for (int i = 1; i < p.Length; i++)
            {
                double t = (i - 1) / 35.0 * (stops.Length - 1);
                int a = Math.Min(stops.Length - 2, (int)t); double f = t - a;
                var c0 = stops[a]; var c1 = stops[a + 1];
                p[i] = Color.FromArgb(255, (int)(c0.R + (c1.R - c0.R) * f), (int)(c0.G + (c1.G - c0.G) * f), (int)(c0.B + (c1.B - c0.B) * f)).ToArgb();
            }
            return p;
        }

        void Step()
        {
            var now = DateTime.Now;
            bool fuel = now < fuelUntil;
            int last = (gh - 1) * gw;
            for (int x = 0; x < gw; x++) heat[last + x] = (byte)(fuel ? (rnd.Next(6) == 0 ? 28 : 36) : Math.Max(0, heat[last + x] - 6));
            bool any = false;
            for (int y = 1; y < gh; y++)
                for (int x = 0; x < gw; x++)
                {
                    int src = y * gw + x; int v = heat[src];
                    if (v == 0) { heat[src - gw] = 0; continue; }
                    any = true;
                    int r = rnd.Next(4);
                    int dx = Math.Max(0, Math.Min(gw - 1, x - r + 1));
                    heat[(y - 1) * gw + dx] = (byte)Math.Max(0, v - (r & 1) - (y < gh / 3 ? 1 : 0));
                }
            if ((!fuel && !any) || now > endBy) { Close(); return; }

            var bd = frame.LockBits(new Rectangle(0, 0, gw, gh), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                var row = new int[gw];
                for (int y = 0; y < gh; y++)
                {
                    for (int x = 0; x < gw; x++) row[x] = pal[Math.Min(36, (int)heat[y * gw + x])];
                    Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, gw);
                }
            }
            finally { frame.UnlockBits(bd); }
            Invalidate(new Rectangle(0, Height - gh * cell, Width, gh * cell));
            if (now.Millisecond < 50) Raise();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; g.SmoothingMode = SmoothingMode.None;
            g.DrawImage(frame, new Rectangle(0, Height - gh * cell, gw * cell, gh * cell), new Rectangle(0, 0, gw, gh), GraphicsUnit.Pixel);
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
