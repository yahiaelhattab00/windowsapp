using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Full screen for the monitor on the dental unit: the clinic logo, the doctor's name and details,
    /// and the clock. When an X-ray is taken it is shown big for the patient, then the welcome comes back.</summary>
    public class PatientScreen : Form
    {
        readonly Settings S;
        readonly Timer tick = new Timer { Interval = 1000 };
        Bitmap xray; string xrayTitle = "", xraySub = ""; DateTime xrayUntil = DateTime.MinValue;
        Bitmap logo;
        string lastMinute = "";

        public PatientScreen(Settings s)
        {
            S = s;
            Text = "Elhattab X-Ray – patient screen"; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual; BackColor = Theme.Brand; KeyPreview = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            try { using (var ic = new Icon(MainForm.AppIcon, 256, 256)) logo = ic.ToBitmap(); } catch { }
            PlaceOnScreen();
            tick.Tick += (a, b) =>
            {
                if (xray != null && DateTime.Now > xrayUntil) { ClearXray(); return; }
                string m = DateTime.Now.ToString("HH:mm"); if (m != lastMinute) { lastMinute = m; Invalidate(); }
            };
            tick.Start();
            KeyDown += (a, e) => { if (e.KeyCode == Keys.Escape) Close(); else if (xray != null) ClearXray(); };
            DoubleClick += (a, b) => Close();
            Click += (a, b) => { if (xray != null) ClearXray(); };
        }

        /// <summary>The chosen monitor; by default the one that isn't the main screen.</summary>
        public void PlaceOnScreen()
        {
            var all = Screen.AllScreens;
            Screen sc = S.ScreenMonitor >= 0 && S.ScreenMonitor < all.Length ? all[S.ScreenMonitor] : (all.FirstOrDefault(x => !x.Primary) ?? Screen.PrimaryScreen);
            Bounds = sc.Bounds;
        }

        public void ShowXray(XImage x, Patient p)
        {
            if (!S.ScreenShowXrays || x == null) return;
            Task.Run(() =>
            {
                try { return ImageOps.ToRgb(ImageOps.Render(ImageLoader.Load(x.FullPath), x), x.Filter == 2); }
                catch (Exception ex) { Log.Write("Patient screen could not show the X-ray", ex); return null; }
            }).ContinueWith(t =>
            {
                if (IsDisposed || t.Result == null) return;
                if (xray != null) xray.Dispose();
                xray = t.Result;
                string first = p != null && S.ScreenShowName ? (p.Name ?? "").Trim().Split(' ')[0] : "";
                xrayTitle = first != "" ? "Your X-ray, " + first : "Your X-ray";
                xraySub = Teeth.Describe(x.Teeth);
                xrayUntil = DateTime.Now.AddMinutes(Math.Max(1, S.ScreenXrayMinutes));
                Invalidate();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ClearXray() { if (xray != null) { xray.Dispose(); xray = null; } Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tick.Dispose(); if (xray != null) xray.Dispose(); if (logo != null) logo.Dispose(); }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            int W = ClientSize.Width, H = ClientSize.Height;
            float u = Math.Max(0.5f, Math.Min(W / 1920f, H / 1080f));      // scale for the screen size
            using (var bg = new LinearGradientBrush(ClientRectangle, Color.FromArgb(51, 78, 61), Color.FromArgb(31, 48, 37), 60f)) g.FillRectangle(bg, ClientRectangle);
            // gold square accent, like the logo
            using (var b = new SolidBrush(Color.FromArgb(28, 194, 164, 77))) g.FillRectangle(b, W * 0.62f, H * 0.08f, H * 0.62f, H * 0.62f);

            var gold = Theme.Gold; var cream = Theme.Cream;
            var now = DateTime.Now;
            string clock = now.ToString(Settings.Clock24Now ? "HH:mm" : "h:mm tt");

            if (xray != null)
            {
                // the X-ray, big, with a short caption
                float pad = 40 * u, capW = W * 0.26f;
                var area = new RectangleF(capW + pad, pad, W - capW - 2 * pad, H - 2 * pad);
                float k = Math.Min(area.Width / xray.Width, area.Height / xray.Height);
                float w = xray.Width * k, h = xray.Height * k;
                var r = new RectangleF(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
                using (var p = Theme.Round(new RectangleF(r.X - 6, r.Y - 6, r.Width + 12, r.Height + 12), 18 * u)) using (var b = new SolidBrush(Color.Black)) g.FillPath(b, p);
                g.DrawImage(xray, r);
                if (logo != null) g.DrawImage(logo, pad, pad, 120 * u, 120 * u);
                using (var f1 = new Font("Segoe UI Semibold", 34 * u)) using (var br = new SolidBrush(cream))
                    g.DrawString(xrayTitle, f1, br, new RectangleF(pad, pad + 150 * u, capW - pad, 200 * u));
                using (var f2 = new Font("Segoe UI", 20 * u)) using (var br = new SolidBrush(gold))
                    g.DrawString(xraySub, f2, br, new RectangleF(pad, pad + 330 * u, capW - pad, 200 * u));
                using (var f3 = new Font("Segoe UI Semibold", 18 * u)) using (var br = new SolidBrush(cream))
                    g.DrawString(S.DoctorName, f3, br, new RectangleF(pad, H - pad - 90 * u, capW - pad, 40 * u));
                using (var f4 = new Font("Segoe UI", 16 * u)) using (var br = new SolidBrush(gold))
                    g.DrawString(clock, f4, br, new RectangleF(pad, H - pad - 44 * u, capW - pad, 40 * u));
                return;
            }

            // welcome: logo, doctor, details
            float left = W * 0.08f, y = H * 0.14f;
            float ls = 190 * u;
            if (logo != null) g.DrawImage(logo, left, y, ls, ls);
            y += ls + 50 * u;
            string welcome = string.IsNullOrWhiteSpace(S.ScreenWelcome) ? "Welcome" : S.ScreenWelcome.Trim();
            using (var f = new Font("Segoe UI", 26 * u)) using (var br = new SolidBrush(gold)) { g.DrawString(welcome, f, br, left, y); y += 56 * u; }
            using (var f = new Font("Segoe UI Semibold", 64 * u)) using (var br = new SolidBrush(cream)) { g.DrawString(S.DoctorName, f, br, new RectangleF(left, y, W * 0.84f, 120 * u)); y += 118 * u; }
            using (var pen = new Pen(gold, 4 * u)) g.DrawLine(pen, left + 4 * u, y + 6 * u, left + 160 * u, y + 6 * u);
            y += 34 * u;
            var lines = (S.ScreenLines ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l != "").ToList();
            using (var f = new Font("Segoe UI", 28 * u)) using (var br = new SolidBrush(Color.FromArgb(235, cream)))
                foreach (var l in lines.Take(6)) { g.DrawString(l, f, br, new RectangleF(left, y, W * 0.84f, 60 * u)); y += 52 * u; }
            // clinic and clock at the bottom
            string clinic = string.IsNullOrWhiteSpace(S.ClinicName) ? "Elhattab Dental Clinic" : S.ClinicName.Trim();
            using (var f = new Font("Segoe UI Semibold", 22 * u)) using (var br = new SolidBrush(gold)) g.DrawString(clinic, f, br, left, H - 110 * u);
            using (var f = new Font("Segoe UI Semibold", 54 * u)) using (var br = new SolidBrush(cream))
            {
                var sz = g.MeasureString(clock, f);
                g.DrawString(clock, f, br, W - sz.Width - W * 0.05f, H - sz.Height - 60 * u);
            }
            using (var f = new Font("Segoe UI", 20 * u)) using (var br = new SolidBrush(gold))
            {
                string d = now.ToString("dddd, d MMMM");
                var sz = g.MeasureString(d, f);
                g.DrawString(d, f, br, W - sz.Width - W * 0.05f, H - 64 * u);
            }
        }
    }
}
