using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>The Chairside screen: the monitor on the dental unit. Shows your welcome (logo, name, details, clock),
    /// greets the patient by first name, and shows an X-ray big when you send one. It never takes the keyboard
    /// or mouse from your own screen.</summary>
    public static class Chairside
    {
        static PatientScreen form;
        public static Settings S;
        public static event Action StateChanged;
        public static bool IsOpen { get { return form != null && !form.IsDisposed && form.Visible; } }

        static PatientScreen Ensure()
        {
            if (form == null || form.IsDisposed)
            {
                form = new PatientScreen(S);
                form.FormClosed += (a, b) => { form = null; Raise(); };
            }
            form.PlaceOnScreen();
            if (!form.Visible) form.Show();
            Raise();
            return form;
        }
        static void Raise() { var c = StateChanged; if (c != null) c(); }

        /// <summary>Welcome on the unit (opens it if needed). Clears any X-ray.</summary>
        public static void Welcome() { Ensure().ShowWelcome(); }
        public static void Toggle() { if (IsOpen) Close(); else Welcome(); }
        public static void Refresh() { if (IsOpen) { form.PlaceOnScreen(); form.Invalidate(); } }
        public static void Close() { if (form != null && !form.IsDisposed) form.Close(); form = null; Raise(); }
        /// <summary>"Welcome, Ahmed" when a patient's file is opened (only if the screen is already showing).</summary>
        public static void Greet(Patient p) { if (IsOpen) form.Greet(p); }
        /// <summary>Shows an X-ray big. hold = stays until you go back to the welcome; otherwise for the minutes in Settings.</summary>
        public static void ShowXray(XImage x, Patient p, bool hold) { Ensure().ShowXray(x, p, hold); }
        /// <summary>A new X-ray arrived: shown on the unit if it's open and Settings say so.</summary>
        public static void NewXray(XImage x, Patient p) { if (IsOpen && S.ScreenShowXrays) form.ShowXray(x, p, false); }
    }

    public class PatientScreen : Form
    {
        readonly Settings S;
        readonly Timer tick = new Timer { Interval = 1000 };
        Bitmap xray; string xrayTitle = "", xraySub = ""; DateTime xrayUntil = DateTime.MaxValue;
        Bitmap logo;
        string lastMinute = "", guest = "";

        public PatientScreen(Settings s)
        {
            S = s;
            Text = "Elhattab X-Ray – Chairside screen"; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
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

        // shown without taking the keyboard from the doctor's screen
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; }   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
        }

        public void PlaceOnScreen()
        {
            var all = Screen.AllScreens;
            Screen sc = S.ScreenMonitor >= 0 && S.ScreenMonitor < all.Length ? all[S.ScreenMonitor] : (all.FirstOrDefault(x => !x.Primary) ?? Screen.PrimaryScreen);
            Bounds = sc.Bounds;
        }

        Patient guestP;
        public void ShowWelcome() { guest = ""; guestP = null; ClearXray(); }
        public void Greet(Patient p)
        {
            guest = p != null && S.ScreenShowName ? First(p.Name) : "";
            guestP = guest != "" ? p : null;
            if (xray == null) Invalidate();
        }
        static string First(string name) { var n = (name ?? "").Trim(); int i = n.IndexOf(' '); return i > 0 ? n.Substring(0, i) : n; }

        public void ShowXray(XImage x, Patient p, bool hold)
        {
            if (x == null) return;
            Task.Run(() =>
            {
                try { return ImageOps.ToRgb(ImageOps.Render(ImageLoader.Load(x.FullPath), x), x.Filter); }
                catch (Exception ex) { Log.Write("Chairside screen could not show the X-ray", ex); return null; }
            }).ContinueWith(t =>
            {
                if (IsDisposed || t.Result == null) return;
                if (xray != null) xray.Dispose();
                xray = t.Result;
                string first = p != null && S.ScreenShowName ? First(p.Name) : "";
                xrayTitle = first != "" ? "Your X-ray, " + first : "Your X-ray";
                xraySub = Teeth.Describe(x.Teeth);
                xrayUntil = hold ? DateTime.MaxValue : DateTime.Now.AddMinutes(Math.Max(1, S.ScreenXrayMinutes));
                Invalidate();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ClearXray() { if (xray != null) { xray.Dispose(); xray = null; } Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tick.Dispose(); if (xray != null) xray.Dispose(); if (logo != null) logo.Dispose(); }
            base.Dispose(disposing);
        }

        static void Corners(Graphics g, RectangleF r, float len, float w, Color c)
        {
            using (var p = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLines(p, new[] { new PointF(r.Left, r.Top + len), new PointF(r.Left, r.Top), new PointF(r.Left + len, r.Top) });
                g.DrawLines(p, new[] { new PointF(r.Right - len, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right, r.Top + len) });
                g.DrawLines(p, new[] { new PointF(r.Left, r.Bottom - len), new PointF(r.Left, r.Bottom), new PointF(r.Left + len, r.Bottom) });
                g.DrawLines(p, new[] { new PointF(r.Right - len, r.Bottom), new PointF(r.Right, r.Bottom), new PointF(r.Right, r.Bottom - len) });
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            int W = ClientSize.Width, H = ClientSize.Height;
            float u = Math.Max(0.5f, Math.Min(W / 1920f, H / 1080f));
            var gold = Theme.Gold; var cream = Theme.Cream;
            using (var bg = new LinearGradientBrush(ClientRectangle, Theme.Mix(Theme.Brand, Color.Black, 0.1), Theme.Mix(Theme.Brand, Color.Black, 0.55), 70f)) g.FillRectangle(bg, ClientRectangle);
            var now = DateTime.Now;
            string clock = now.ToString(Settings.Clock24Now ? "HH:mm" : "h:mm");
            string ampm = Settings.Clock24Now ? "" : now.ToString("tt");

            if (xray != null)
            {
                float pad = 48 * u, capW = W * 0.27f;
                var area = new RectangleF(capW + pad, pad, W - capW - 2 * pad, H - 2 * pad);
                float k = Math.Min(area.Width / xray.Width, area.Height / xray.Height);
                float w = xray.Width * k, h = xray.Height * k;
                var r = new RectangleF(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
                using (var p = Theme.Round(new RectangleF(r.X - 10 * u, r.Y - 10 * u, r.Width + 20 * u, r.Height + 20 * u), 22 * u)) using (var b = new SolidBrush(Color.Black)) g.FillPath(b, p);
                g.DrawImage(xray, r);
                Corners(g, new RectangleF(r.X - 26 * u, r.Y - 26 * u, r.Width + 52 * u, r.Height + 52 * u), 60 * u, 6 * u, gold);
                if (logo != null) g.DrawImage(logo, pad, pad, 110 * u, 110 * u);
                using (var f1 = new Font("Segoe UI Semibold", 36 * u)) using (var br = new SolidBrush(cream))
                    g.DrawString(xrayTitle, f1, br, new RectangleF(pad, pad + 150 * u, capW - pad, 220 * u));
                using (var f2 = new Font("Segoe UI", 22 * u)) using (var br = new SolidBrush(gold))
                    g.DrawString(xraySub, f2, br, new RectangleF(pad, pad + 380 * u, capW - pad, 200 * u));
                using (var f3 = new Font("Segoe UI Semibold", 19 * u)) using (var br = new SolidBrush(cream))
                    g.DrawString(S.DoctorName, f3, br, new RectangleF(pad, H - pad - 96 * u, capW - pad, 44 * u));
                using (var f4 = new Font("Segoe UI", 17 * u)) using (var br = new SolidBrush(gold))
                    g.DrawString(now.ToString(Settings.TimeFormat), f4, br, new RectangleF(pad, H - pad - 48 * u, capW - pad, 40 * u));
                return;
            }

            // ---- welcome: logo tile on the left, your name and details on the right, clock card at the bottom
            float leftW = W * 0.36f;
            using (var b = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) g.FillRectangle(b, 0, 0, leftW, H);
            float ls = Math.Min(leftW * 0.62f, H * 0.42f);
            var lr = new RectangleF((leftW - ls) / 2, (H - ls) / 2 - 40 * u, ls, ls);
            using (var b = new SolidBrush(Color.FromArgb(60, Theme.Gold))) g.FillRectangle(b, lr.X + ls * 0.12f, lr.Y + ls * 0.12f, ls, ls);
            if (logo != null) g.DrawImage(logo, lr);
            Corners(g, new RectangleF(lr.X - 34 * u, lr.Y - 34 * u, ls + 68 * u + ls * 0.12f, ls + 68 * u + ls * 0.12f), 54 * u, 5 * u, gold);
            string clinic = string.IsNullOrWhiteSpace(S.ClinicName) ? "Elhattab Dental Clinic" : S.ClinicName.Trim();
            using (var f = new Font("Segoe UI Semibold", 22 * u)) using (var br = new SolidBrush(cream))
            {
                var sz = g.MeasureString(clinic, f);
                g.DrawString(clinic, f, br, (leftW - sz.Width) / 2, lr.Bottom + ls * 0.12f + 70 * u);
            }

            float x0 = leftW + W * 0.06f, tw = W - x0 - W * 0.05f, y = H * 0.17f;
            string welcome = guest != "" ? "Welcome, " + guest : (string.IsNullOrWhiteSpace(S.ScreenWelcome) ? "Welcome" : S.ScreenWelcome.Trim());
            float wx = x0;
            if (guestP != null) { Avatar.Draw(g, new RectangleF(x0, y - 8 * u, 60 * u, 60 * u), guestP, true); wx = x0 + 76 * u; }
            using (var f = new Font("Segoe UI Semibold", 26 * u)) using (var br = new SolidBrush(gold)) { g.DrawString(welcome.ToUpperInvariant(), f, br, new RectangleF(wx, y, tw - (wx - x0), 60 * u)); y += 70 * u; }
            float nameSize = 72 * u;
            using (var f0 = new Font("Segoe UI Semibold", nameSize)) { var sz = g.MeasureString(S.DoctorName, f0); if (sz.Width > tw) nameSize *= tw / sz.Width; }
            using (var f = new Font("Segoe UI Semibold", nameSize)) using (var br = new SolidBrush(cream)) { g.DrawString(S.DoctorName, f, br, x0 - 6 * u, y); y += f.GetHeight(g) + 10 * u; }
            using (var pen = new Pen(gold, 5 * u)) g.DrawLine(pen, x0, y + 6 * u, x0 + 180 * u, y + 6 * u);
            y += 44 * u;
            var lines = (S.ScreenLines ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l != "").Take(6).ToList();
            using (var f = new Font("Segoe UI", 25 * u))
                foreach (var l in lines)
                {
                    // each detail as a soft pill
                    var sz = g.MeasureString(l, f);
                    var pr = new RectangleF(x0, y, Math.Min(tw, sz.Width + 44 * u), sz.Height + 16 * u);
                    using (var p = Theme.Round(pr, pr.Height / 2)) using (var b = new SolidBrush(Color.FromArgb(34, Theme.Cream))) g.FillPath(b, p);
                    using (var br = new SolidBrush(cream)) g.DrawString(l, f, br, pr.X + 22 * u, pr.Y + 8 * u);
                    y += pr.Height + 16 * u;
                }

            // clock card
            var cr = new RectangleF(W - W * 0.05f - 420 * u, H - 210 * u, 420 * u, 150 * u);
            using (var p = Theme.Round(cr, 28 * u)) using (var b = new SolidBrush(Color.FromArgb(46, 0, 0, 0))) g.FillPath(b, p);
            using (var f = new Font("Segoe UI Semibold", 58 * u)) using (var br = new SolidBrush(cream))
            {
                var sz = g.MeasureString(clock, f);
                g.DrawString(clock, f, br, cr.X + 28 * u, cr.Y + 12 * u);
                if (ampm != "") using (var fa = new Font("Segoe UI Semibold", 22 * u)) using (var bg2 = new SolidBrush(gold)) g.DrawString(ampm, fa, bg2, cr.X + 22 * u + sz.Width, cr.Y + 60 * u);
            }
            using (var f = new Font("Segoe UI", 19 * u)) using (var br = new SolidBrush(gold)) g.DrawString(now.ToString("dddd, d MMMM"), f, br, cr.X + 34 * u, cr.Y + 104 * u);
        }
    }
}
