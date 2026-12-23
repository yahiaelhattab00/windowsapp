using System;
using System.Collections.Generic;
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
        // 20 frames a second while the welcome shows (it moves); once a second while an X-ray shows
        readonly Timer tick = new Timer { Interval = 50 };
        Bitmap xray; string xrayTitle = "", xraySub = ""; DateTime xrayUntil = DateTime.MaxValue;
        Bitmap logo;
        string lastSecond = "", guest = "";
        Patient guestP;
        readonly DateTime born = DateTime.Now;
        DateTime shownAt = DateTime.Now;

        public PatientScreen(Settings s)
        {
            S = s;
            Text = "Elhattab X-Ray – Chairside screen"; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual; BackColor = Color.Black; KeyPreview = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            try { using (var ic = new Icon(MainForm.AppIcon, 256, 256)) logo = ic.ToBitmap(); } catch { }
            PlaceOnScreen();
            tick.Tick += (a, b) =>
            {
                // on a slower PC (Light mode) the welcome moves 5 times a second instead of 20: the whole second screen is redrawn each time
                int every = Light.On ? 200 : 50; if (tick.Interval != every) tick.Interval = every;
                if (xray != null)
                {
                    if (DateTime.Now > xrayUntil) { ClearXray(); return; }
                    string sec = DateTime.Now.ToString("HH:mm"); if (sec != lastSecond) { lastSecond = sec; Invalidate(); }
                    return;
                }
                if (Visible) Invalidate();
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

        public void ShowWelcome() { guest = ""; guestP = null; shownAt = DateTime.Now; ClearXray(); }
        public void Greet(Patient p)
        {
            string g = p != null && S.ScreenShowName ? First(p.Name) : "";
            if (g != guest || (g != "" && guestP != p)) shownAt = DateTime.Now;
            guest = g; guestP = guest != "" ? p : null;
            if (xray == null) Invalidate();
        }
        static string First(string name) { var n = (name ?? "").Trim(); int i = n.IndexOf(' '); return i > 0 ? n.Substring(0, i) : n; }

        public void ShowXray(XImage x, Patient p, bool hold)
        {
            if (x == null) return;
            int sw = 0, sh = 0;
            // what the doctor drew for the patient; measurements and Hataba's lessons stay off this screen
            var marks = (x.Marks ?? new List<Mark>()).Where(m => m.Type == "circle" || m.Type == "pen" || m.Type == "arrow" || m.Type == "text").ToList();
            Task.Run(() =>
            {
                try { var src = ImageLoader.Load(x.FullPath); sw = src.W; sh = src.H; return ImageOps.ToRgb(ImageOps.Render(src, x), x.Filter); }
                catch (Exception ex) { Log.Write("Chairside screen could not show the X-ray", ex); return null; }
            }).ContinueWith(t =>
            {
                if (IsDisposed || t.Result == null) return;
                if (xray != null) xray.Dispose();
                xray = t.Result;
                if (marks.Count > 0)
                    using (var g = Graphics.FromImage(xray))
                    using (var tmp = new ImageCanvas { SrcW = sw, SrcH = sh, Rotation = x.Rotation, Flip = x.FlipH, Marks = marks })
                        tmp.PaintMarksOnto(g);
                string first = p != null && S.ScreenShowName ? First(p.Name) : "";
                xrayTitle = first != "" ? "Your X-ray, " + first : "Your X-ray";
                xraySub = Teeth.Describe(x.Teeth);
                xrayUntil = hold ? DateTime.MaxValue : DateTime.Now.AddMinutes(Math.Max(1, S.ScreenXrayMinutes));
                Invalidate();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ClearXray() { if (xray != null) { xray.Dispose(); xray = null; } shownAt = DateTime.Now; Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tick.Dispose(); if (xray != null) xray.Dispose(); if (logo != null) logo.Dispose();
                if (back != null) back.Dispose(); if (amb != null) amb.Dispose(); if (amb2 != null) amb2.Dispose();
                if (motesArt != null) foreach (var m in motesArt) m.Dispose();
            }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------ art, made once
        Bitmap back; Size backFor;                 // the still background: deep gradient and a soft vignette
        Bitmap amb, amb2;                          // big soft light (gold, and a lighter clinic colour)
        Bitmap[] motesArt;                         // small gold sparks at 8 brightness levels
        class Mote { public float X, Y, R, Speed, Phase; }
        readonly List<Mote> motes = new List<Mote>();
        static readonly Random rnd = new Random();
        static readonly StringFormat typo = MakeTypo();
        static StringFormat MakeTypo() { var f = new StringFormat(StringFormat.GenericTypographic); f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces; return f; }

        static Color Deep { get { return Theme.Mix(Theme.Brand, Color.Black, 0.78); } }

        void MakeArt(int W, int H)
        {
            if (back != null && backFor == new Size(W, H)) return;
            if (back != null) back.Dispose();
            backFor = new Size(W, H);
            back = new Bitmap(Math.Max(1, W), Math.Max(1, H), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(back))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var all = new Rectangle(0, 0, W, H);
                using (var b = new LinearGradientBrush(all, Theme.Mix(Theme.Brand, Color.Black, 0.62), Theme.Mix(Theme.Brand, Color.Black, 0.9), 60f)) g.FillRectangle(b, all);
                // vignette: the edges sink into black
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(-W * 0.25f, -H * 0.35f, W * 1.5f, H * 1.7f);
                    using (var pb = new PathGradientBrush(path) { CenterColor = Color.FromArgb(0, 0, 0, 0), SurroundColors = new[] { Color.FromArgb(170, 0, 0, 0) }, FocusScales = new PointF(0.55f, 0.5f) })
                        g.FillRectangle(pb, all);
                }
            }
            if (amb == null) amb = Glow(160, Theme.Gold, 70);
            if (amb2 == null) amb2 = Glow(160, Theme.Mix(Theme.Brand, Color.White, 0.35), 60);
            if (motesArt == null) { motesArt = new Bitmap[8]; for (int i = 0; i < 8; i++) motesArt[i] = Glow(32, Theme.Mix(Theme.Gold, Color.White, 0.35), 40 + i * 30); }
            if (motes.Count == 0)
                for (int i = 0; i < 46; i++)
                    motes.Add(new Mote { X = (float)rnd.NextDouble(), Y = (float)rnd.NextDouble(), R = 4 + (float)rnd.NextDouble() * 9, Speed = 0.006f + (float)rnd.NextDouble() * 0.014f, Phase = (float)(rnd.NextDouble() * Math.PI * 2) });
        }

        /// <summary>A round soft light: full colour in the middle, gone at the edge.</summary>
        static Bitmap Glow(int size, Color c, int alpha)
        {
            var b = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(b))
            using (var path = new GraphicsPath())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                path.AddEllipse(0, 0, size, size);
                using (var pb = new PathGradientBrush(path) { CenterColor = Color.FromArgb(Math.Min(255, alpha), c), SurroundColors = new[] { Color.FromArgb(0, c) } })
                {
                    var blend = new Blend { Factors = new[] { 0f, 0.25f, 0.7f, 1f }, Positions = new[] { 0f, 0.35f, 0.7f, 1f } };
                    pb.Blend = blend; g.FillEllipse(pb, 0, 0, size, size);
                }
            }
            return b;
        }

        // ------------------------------------------------------------------ helpers
        static float Ease(double t) { t = Math.Max(0, Math.Min(1, t)); return (float)(1 - Math.Pow(1 - t, 3)); }

        /// <summary>Letter-spaced text (for small capitals labels). Returns its width; draws only when b is given.</summary>
        static float Tracked(Graphics g, string s, Font f, Brush b, float x, float y, float track)
        {
            float cx = x;
            foreach (char c in s)
            {
                string cs = c.ToString();
                if (b != null) g.DrawString(cs, f, b, cx, y, typo);
                cx += g.MeasureString(cs, f, PointF.Empty, typo).Width + track;
            }
            return Math.Max(0, cx - x - track);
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

        static string PartOfDay(DateTime n) { return n.Hour < 5 ? "Good evening" : n.Hour < 12 ? "Good morning" : n.Hour < 17 ? "Good afternoon" : "Good evening"; }

        // ------------------------------------------------------------------ paint
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int W = ClientSize.Width, H = ClientSize.Height;
            if (W < 10 || H < 10) return;
            MakeArt(W, H);
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImageUnscaled(back, 0, 0);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float u = Math.Max(0.5f, Math.Min(W / 1920f, H / 1080f));
            double T = (DateTime.Now - born).TotalSeconds;
            var now = DateTime.Now;
            var gold = Theme.Gold; var cream = Theme.Cream;
            float m = 38 * u;

            // a hairline gold frame with brighter corners, like a printed invitation
            using (var p = new Pen(Color.FromArgb(70, gold), Math.Max(1f, 1.2f * u))) g.DrawRectangle(p, m, m, W - 2 * m, H - 2 * m);
            Corners(g, new RectangleF(m - 8 * u, m - 8 * u, W - 2 * m + 16 * u, H - 2 * m + 16 * u), 34 * u, 2.2f * u, Color.FromArgb(210, gold));

            if (xray != null) { PaintXray(g, W, H, u, now); return; }

            // slow drifting light
            g.InterpolationMode = InterpolationMode.Bilinear;
            float big = H * 1.05f;
            g.DrawImage(amb, (float)(W * 0.72 + Math.Sin(T * 0.11) * W * 0.06) - big / 2, (float)(H * 0.45 + Math.Cos(T * 0.09) * H * 0.07) - big / 2, big, big);
            g.DrawImage(amb2, (float)(W * 0.18 + Math.Cos(T * 0.07) * W * 0.05) - big * 0.45f, (float)(H * 0.78 + Math.Sin(T * 0.08) * H * 0.06) - big * 0.45f, big * 0.9f, big * 0.9f);

            // gold sparks rising slowly and twinkling
            foreach (var mo in motes)
            {
                double my = (mo.Y - T * mo.Speed) % 1.0; if (my < 0) my += 1;
                double mx = mo.X + Math.Sin(T * 0.25 + mo.Phase) * 0.012;
                double tw = 0.5 + 0.5 * Math.Sin(T * 1.1 + mo.Phase * 3);
                double edge = Math.Min(1, Math.Min(my, 1 - my) * 6);
                int lvl = (int)Math.Round(tw * edge * 7); if (lvl <= 0) continue;
                float r = mo.R * u;
                g.DrawImage(motesArt[Math.Min(7, lvl)], (float)(mx * W) - r, (float)(my * H) - r, 2 * r, 2 * r);
            }

            string clinic = string.IsNullOrWhiteSpace(S.ClinicName) ? "Elhattab Dental Clinic" : S.ClinicName.Trim();
            float intro = Ease((now - shownAt).TotalSeconds / 1.1);

            // ---- top bar: small logo and the clinic in spaced capitals, the date on the right
            float top = m + 30 * u;
            if (logo != null) g.DrawImage(logo, m + 34 * u, top - 6 * u, 46 * u, 46 * u);
            using (var f = new Font("Segoe UI Semibold", 14 * u)) using (var br = new SolidBrush(Color.FromArgb(230, gold)))
                Tracked(g, clinic.ToUpperInvariant(), f, br, m + 96 * u, top + 6 * u, 5 * u);
            using (var f = new Font("Segoe UI", 14 * u)) using (var br = new SolidBrush(Color.FromArgb(170, cream)))
            {
                string d = now.ToString("dddd  ·  d MMMM yyyy").ToUpperInvariant();
                float w = Tracked(g, d, f, null, 0, 0, 4 * u);
                Tracked(g, d, f, br, W - m - 34 * u - w, top + 6 * u, 4 * u);
            }

            // ---- the emblem on the right: logo in a slowly turning gold ring with second marks, like a fine watch
            float R = Math.Min(H * 0.21f, W * 0.15f);
            var c = new PointF(W * 0.735f, H * 0.5f);
            float breathe = (float)(1 + 0.035 * Math.Sin(T * 0.8));
            g.DrawImage(amb, c.X - R * 1.7f * breathe, c.Y - R * 1.7f * breathe, R * 3.4f * breathe, R * 3.4f * breathe);
            using (var b = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillEllipse(b, c.X - R * 1.08f, c.Y - R * 1.08f, R * 2.16f, R * 2.16f);
            using (var p = new Pen(Color.FromArgb(120, gold), Math.Max(1f, 1.3f * u))) g.DrawEllipse(p, c.X - R * 1.08f, c.Y - R * 1.08f, R * 2.16f, R * 2.16f);
            using (var p = new Pen(Color.FromArgb(38, cream), Math.Max(1f, u))) g.DrawEllipse(p, c.X - R * 1.3f, c.Y - R * 1.3f, R * 2.6f, R * 2.6f);
            float spin = (float)(T * 14 % 360), spin2 = (float)(-T * 8 % 360);
            using (var p = new Pen(gold, 3f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, c.X - R * 1.3f, c.Y - R * 1.3f, R * 2.6f, R * 2.6f, spin, 64);
            using (var p = new Pen(Color.FromArgb(150, gold), 1.6f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, c.X - R * 1.19f, c.Y - R * 1.19f, R * 2.38f, R * 2.38f, spin2 + 180, 38);
            double secNow = now.Second + now.Millisecond / 1000.0;
            for (int i = 0; i < 60; i++)
            {
                double ang = (i * 6 - 90) * Math.PI / 180;
                bool hour = i % 5 == 0, passed = i <= secNow;
                float r1 = R * 1.42f, r2 = R * (hour ? 1.5f : 1.46f);
                int al = passed ? (hour ? 230 : 170) : (hour ? 70 : 34);
                using (var p = new Pen(Color.FromArgb(al, passed ? gold : cream), (hour ? 2.2f : 1.3f) * u))
                    g.DrawLine(p, c.X + (float)Math.Cos(ang) * r1, c.Y + (float)Math.Sin(ang) * r1, c.X + (float)Math.Cos(ang) * r2, c.Y + (float)Math.Sin(ang) * r2);
            }
            if (logo != null)
            {
                float ls = R * 1.45f, fy = (float)Math.Sin(T * 0.9) * 5 * u;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(logo, c.X - ls / 2, c.Y - ls / 2 + fy, ls, ls);
                g.InterpolationMode = InterpolationMode.Bilinear;
            }

            // ---- the words on the left: a small label, the big line, a gold rule, the doctor, then one detail at a time
            float x0 = W * 0.105f, maxW = W * 0.47f;
            float rise = (1 - intro) * 26 * u; int fade = (int)(255 * intro);
            string label = guest != "" ? PartOfDay(now) + "  ·  Welcome" : PartOfDay(now);
            string head = guest != "" ? guest : (string.IsNullOrWhiteSpace(S.ScreenWelcome) ? "Welcome" : S.ScreenWelcome.Trim());
            float hs = (guest != "" ? 128 : 80) * u;
            Font hf = null;
            for (int k = 0; k < 12; k++)
            {
                if (hf != null) hf.Dispose();
                hf = new Font("Segoe UI Light", hs);
                var sz = g.MeasureString(head, hf, (int)maxW);
                if (sz.Height <= hf.GetHeight(g) * (guest != "" ? 1.05f : 2.1f) && g.MeasureString(head.Split(' ').OrderByDescending(w => w.Length).First(), hf).Width <= maxW) break;
                hs *= 0.9f;
            }
            var hsz = g.MeasureString(head, hf, (int)maxW);
            float lh;
            using (var lf = new Font("Segoe UI Semibold", 17 * u)) lh = lf.GetHeight(g);
            float dName = 34 * u;
            float blockH = lh + 22 * u + hsz.Height + 40 * u + dName * 1.4f + 30 * u + 40 * u;
            float y = H * 0.5f - blockH / 2 + rise;

            float lx = x0;
            if (guestP != null)
            {
                Avatar.Draw(g, new RectangleF(x0, y - 14 * u, lh + 28 * u, lh + 28 * u), guestP, true);
                lx = x0 + lh + 44 * u;
            }
            using (var lf = new Font("Segoe UI Semibold", 17 * u)) using (var br = new SolidBrush(Color.FromArgb(fade, gold)))
                Tracked(g, label.ToUpperInvariant(), lf, br, lx, y, 7 * u);
            y += lh + 22 * u;
            using (var br = new SolidBrush(Color.FromArgb(fade, cream))) g.DrawString(head, hf, br, new RectangleF(x0 - hs * 0.06f, y, maxW + hs * 0.1f, hsz.Height + 10 * u));
            hf.Dispose();
            y += hsz.Height + 24 * u;

            // the gold rule grows in, and a soft shine runs along it now and then
            float ruleW = 150 * u * Ease((now - shownAt).TotalSeconds / 1.6 - 0.25);
            if (ruleW > 1)
            {
                using (var p = new Pen(Color.FromArgb(220, gold), 3f * u)) g.DrawLine(p, x0, y, x0 + ruleW, y);
                double sp = (T % 5.5) / 1.1;
                if (sp < 1)
                {
                    float sx = x0 + (float)sp * ruleW, sw = 40 * u;
                    var rr = new RectangleF(sx - sw, y - 3 * u, sw * 2, 6 * u);
                    using (var lb = new LinearGradientBrush(rr, Color.FromArgb(0, Color.White), Color.FromArgb(0, Color.White), 0f))
                    {
                        var cb = new ColorBlend { Colors = new[] { Color.FromArgb(0, Color.White), Color.FromArgb(230, Color.White), Color.FromArgb(0, Color.White) }, Positions = new[] { 0f, 0.5f, 1f } };
                        lb.InterpolationColors = cb;
                        g.SetClip(new RectangleF(x0, y - 3 * u, ruleW, 6 * u));
                        g.FillRectangle(lb, rr);
                        g.ResetClip();
                    }
                }
            }
            y += 40 * u;

            using (var f = new Font("Segoe UI Semilight", dName)) using (var br = new SolidBrush(Color.FromArgb(fade, cream)))
                g.DrawString(S.DoctorName, f, br, x0 - 2 * u, y);
            y += dName * 1.4f + 30 * u;

            var lines = (S.ScreenLines ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l != "").Take(8).ToList();
            if (lines.Count > 0)
            {
                const double each = 5.5;
                double tl = (now - shownAt).TotalSeconds; if (tl < 0) tl = 0;
                int idx = (int)(tl / each) % lines.Count;
                double ph = tl % each;
                double a = lines.Count == 1 ? 1 : Math.Min(1, Math.Min(ph / 0.7, (each - ph) / 0.7));
                a *= intro;
                float dy = lines.Count == 1 ? 0 : (float)((1 - Math.Min(1, ph / 0.7)) * 12 * u);
                using (var f = new Font("Segoe UI", 23 * u)) using (var br = new SolidBrush(Color.FromArgb((int)(220 * Math.Max(0, a)), Theme.Mix(gold, cream, 0.35))))
                    g.DrawString(lines[idx], f, br, new RectangleF(x0, y + dy, maxW, 80 * u));
                // small dots: which detail is showing
                if (lines.Count > 1)
                    for (int i = 0; i < lines.Count; i++)
                        using (var b = new SolidBrush(Color.FromArgb(i == idx ? 220 : 60, gold)))
                            g.FillEllipse(b, x0 + i * 18 * u, y + 58 * u, 7 * u, 7 * u);
            }

            // ---- the time, bottom right, light and large
            string clock = now.ToString(Settings.Clock24Now ? "HH:mm" : "h:mm");
            string ampm = Settings.Clock24Now ? "" : now.ToString("tt").ToUpperInvariant();
            using (var f = new Font("Segoe UI Light", 66 * u)) using (var br = new SolidBrush(Color.FromArgb(235, cream)))
            using (var fa = new Font("Segoe UI Semibold", 15 * u)) using (var ba = new SolidBrush(gold))
            {
                var sz = g.MeasureString(clock, f, PointF.Empty, typo);
                float aw = ampm != "" ? Tracked(g, ampm, fa, null, 0, 0, 3 * u) + 14 * u : 0;
                float cx = W - m - 40 * u - sz.Width - aw, cy = H - m - 40 * u - sz.Height;
                g.DrawString(clock, f, br, cx, cy, typo);
                if (ampm != "") Tracked(g, ampm, fa, ba, cx + sz.Width + 14 * u, cy + sz.Height * 0.62f, 3 * u);
            }
        }

        void PaintXray(Graphics g, int W, int H, float u, DateTime now)
        {
            var gold = Theme.Gold; var cream = Theme.Cream;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float pad = 70 * u, capW = W * 0.27f;
            var area = new RectangleF(capW + pad, pad, W - capW - 2 * pad, H - 2 * pad);
            float k = Math.Min(area.Width / xray.Width, area.Height / xray.Height);
            float w = xray.Width * k, h = xray.Height * k;
            var r = new RectangleF(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
            using (var p = Theme.Round(new RectangleF(r.X - 10 * u, r.Y - 10 * u, r.Width + 20 * u, r.Height + 20 * u), 18 * u)) using (var b = new SolidBrush(Color.Black)) g.FillPath(b, p);
            g.DrawImage(xray, r);
            Corners(g, new RectangleF(r.X - 26 * u, r.Y - 26 * u, r.Width + 52 * u, r.Height + 52 * u), 50 * u, 2.5f * u, gold);
            if (logo != null) g.DrawImage(logo, pad, pad, 90 * u, 90 * u);
            using (var f = new Font("Segoe UI Semibold", 15 * u)) using (var br = new SolidBrush(gold))
                Tracked(g, "YOUR X-RAY", f, br, pad, pad + 140 * u, 6 * u);
            using (var f1 = new Font("Segoe UI Light", 44 * u)) using (var br = new SolidBrush(cream))
                g.DrawString(xrayTitle.StartsWith("Your X-ray, ") ? xrayTitle.Substring(12) : "", f1, br, new RectangleF(pad - 3 * u, pad + 176 * u, capW - pad, 200 * u));
            using (var p = new Pen(gold, 2.5f * u)) g.DrawLine(p, pad, pad + 270 * u, pad + 110 * u, pad + 270 * u);
            using (var f2 = new Font("Segoe UI", 22 * u)) using (var br = new SolidBrush(Theme.Mix(gold, cream, 0.35)))
                g.DrawString(xraySub, f2, br, new RectangleF(pad, pad + 300 * u, capW - pad, 200 * u));
            using (var f3 = new Font("Segoe UI Semilight", 22 * u)) using (var br = new SolidBrush(cream))
                g.DrawString(S.DoctorName, f3, br, new RectangleF(pad, H - pad - 100 * u, capW - pad, 44 * u));
            using (var f4 = new Font("Segoe UI", 17 * u)) using (var br = new SolidBrush(gold))
                g.DrawString(now.ToString(Settings.TimeFormat), f4, br, new RectangleF(pad, H - pad - 52 * u, capW - pad, 40 * u));
        }
    }
}
