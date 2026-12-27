using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    public enum Tool { Pan, Line, Poly, Angle, Arrow, Text, Calibrate, Density, Teach, Circle, Pen }

    /// <summary>How far one wheel notch, one + / − press or one trackpad swipe zooms an X-ray (Settings → Images → Zoom speed).
    /// A wheel step follows the size of the scroll, so a trackpad or a smooth-scrolling mouse that sends many small
    /// scrolls no longer zooms a whole notch for each of them.</summary>
    public static class ZoomFeel
    {
        public static readonly string[] Names = { "Gentle", "Normal", "Fast" };
        static readonly float[] Notch = { 1.08f, 1.12f, 1.2f };     // one wheel notch (120)
        static readonly float[] Press = { 1.15f, 1.2f, 1.25f };     // one + / − press or button
        public static int Speed { get { var s = Settings.Current; int v = s == null ? 0 : s.ZoomSpeed; return v < 0 || v > 2 ? 0 : v; } }
        /// <summary>Zoom factor for one mouse-wheel event (delta 120 = one notch; at most 3 notches at a time).</summary>
        public static float Wheel(int delta) { return Wheel(delta, Speed); }
        public static float Wheel(int delta, int speed)
        {
            if (delta == 0) return 1f;
            double notches = Math.Max(-3.0, Math.Min(3.0, delta / 120.0));
            return (float)Math.Pow(Notch[Math.Max(0, Math.Min(2, speed))], notches);
        }
        public static float Step { get { return Press[Speed]; } }
    }

    /// <summary>Zoom / pan / measure / mark surface for one X-ray. Marks are kept in the original file's pixels,
    /// so they stay on the right spot when the X-ray is turned or mirrored.</summary>
    public class ImageCanvas : Control
    {
        Bitmap bmp;
        float zoom = 1; PointF origin;
        bool fitMode = true;
        Point dragFrom; PointF originFrom; bool dragging, adjusting;
        Point adjustFrom;
        public Tool Mode = Tool.Pan;
        public double MmPerPixel;
        public bool ShowMarks = true, Loupe;
        /// <summary>When the X-ray was taken, shown in the corner of the viewer (2.84). Empty = not shown.</summary>
        public string Stamp = "";
        public List<Mark> Marks = new List<Mark>();
        List<PointF> drawing;                       // points of the mark being drawn, in shown-image pixels
        Point mouse;
        // original <-> shown (turned / mirrored) pixel mapping
        public int SrcW, SrcH, Rotation; public bool Flip;

        public event Action<double> CalibrationLine;          // length in original pixels
        public event Action ZoomChanged, MarksChanged;
        public event Action<int, int> Adjust;                 // right-drag: dx (contrast), dy (brightness)
        public event Func<string, string> AskText;              // the text now ("" = a new one)
        /// <summary>Teach pen: asks what was drawn (null = cancelled).</summary>
        public event Func<string> TeachLabel;
        public event Action<double, double> PointerAt;
        public event Action<Point> MenuAt;                     // right-click without dragging
        public Func<double, double, double, double, string> DensityBox;   // original-file box -> label
        /// <summary>The assistant's findings, drawn on top for 2 seconds, then faded out and hidden (2.82). The eye button shows them again.</summary>
        public AiReport Ai { get { return ai; } set { ai = value; if (value != null) ShowAiAgain(); } }
        AiReport ai; public bool ShowAi = true;
        DateTime aiShownAt = DateTime.MinValue;
        Timer aiFade;
        const double AiHold = 2.0, AiFadeSecs = 0.6;
        /// <summary>Shows Hataba's marks again for 2 seconds.</summary>
        public void ShowAiAgain()
        {
            aiShownAt = DateTime.Now;
            if (aiFade == null) { aiFade = new Timer { Interval = 40 }; aiFade.Tick += (s, e) => { Invalidate(); if ((DateTime.Now - aiShownAt).TotalSeconds > AiHold + AiFadeSecs + 0.1) aiFade.Stop(); }; }
            aiFade.Start(); Invalidate();
        }
        /// <summary>1 while the marks show, down to 0 as they fade.</summary>
        float AiAlpha()
        {
            double t = (DateTime.Now - aiShownAt).TotalSeconds;
            if (t <= AiHold) return 1f;
            return (float)Math.Max(0, 1 - (t - AiHold) / AiFadeSecs);
        }
        bool adjustMoved;        // original-file pixel under the mouse, (-1,-1) when off the X-ray
        public float Zoom { get { return zoom; } }
        /// <summary>Where the X-ray is drawn in this control.</summary>
        public Rectangle ImageBounds { get { return bmp == null ? Rectangle.Empty : new Rectangle((int)origin.X, (int)origin.Y, (int)(bmp.Width * zoom), (int)(bmp.Height * zoom)); } }

        public ImageCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
        }

        public void SetImage(Bitmap b, bool keepView)
        {
            var old = bmp;
            bool sizeChanged = old == null || b == null || old.Width != b.Width || old.Height != b.Height;
            bmp = b;
            if (old != null && old != b) old.Dispose();
            drawing = null;
            if (!keepView || sizeChanged) Fit();
            Invalidate();
        }

        public void Fit()
        {
            fitMode = true;
            if (bmp == null || Width < 10 || Height < 10) return;
            zoom = Math.Min((Width - 20f) / bmp.Width, (Height - 20f) / bmp.Height);
            origin = new PointF((Width - bmp.Width * zoom) / 2, (Height - bmp.Height * zoom) / 2);
            Invalidate(); var z = ZoomChanged; if (z != null) z();
        }

        public void ZoomAt(float factor, PointF at)
        {
            if (bmp == null) return;
            fitMode = false;
            // no further out than half the fitted size, no closer than 8× the file's own pixels (or 3× fitted for tiny X-rays)
            float fit = Math.Min((Width - 20f) / bmp.Width, (Height - 20f) / bmp.Height);
            if (fit <= 0) fit = zoom;
            float lo = Math.Min(fit * 0.5f, 1f), hi = Math.Max(8f, fit * 3f);
            float nz = Math.Max(lo, Math.Min(hi, zoom * factor));
            if (Math.Abs(nz - zoom) < 0.0001f) return;
            origin = new PointF(at.X - (at.X - origin.X) * nz / zoom, at.Y - (at.Y - origin.Y) * nz / zoom);
            zoom = nz;
            Invalidate(); var z = ZoomChanged; if (z != null) z();
        }

        public void Actual() { ZoomAt(1f / zoom, new PointF(Width / 2f, Height / 2f)); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (fitMode) Fit(); }

        // screen <-> shown image <-> original file
        PointF ToShown(Point p) { return new PointF((p.X - origin.X) / zoom, (p.Y - origin.Y) / zoom); }

        /// <summary>The original-file pixel under a screen point (false when it's off the X-ray).</summary>
        public bool SrcAtScreen(Point screen, out double x, out double y)
        {
            x = y = -1;
            if (bmp == null) return false;
            SrcFromShown(ToShown(PointToClient(screen)), out x, out y);
            return x >= 0 && y >= 0 && x < SrcW && y < SrcH;
        }

        /// <summary>Hataba was dropped here: a measuring line starts at this point and ends where you click next.</summary>
        public void StartLineAt(Point screen)
        {
            if (bmp == null) return;
            var p = ToShown(PointToClient(screen));
            drawing = new List<PointF> { p, p }; seeded = true; Focus(); Invalidate();
        }
        bool seeded;
        PointF ToScreen(PointF p) { return new PointF(origin.X + p.X * zoom, origin.Y + p.Y * zoom); }

        PointF ShownFromSrc(double x, double y)
        {
            double w = SrcW, h = SrcH, nx, ny, nw;
            switch (Settings.Norm(Rotation))
            {
                case 90: nx = h - y; ny = x; nw = h; break;
                case 180: nx = w - x; ny = h - y; nw = w; break;
                case 270: nx = y; ny = w - x; nw = h; break;
                default: nx = x; ny = y; nw = w; break;
            }
            if (Flip) nx = nw - nx;
            return new PointF((float)nx, (float)ny);
        }

        void SrcFromShown(PointF p, out double x, out double y)
        {
            double w = SrcW, h = SrcH;
            int r = Settings.Norm(Rotation);
            double nw = r == 90 || r == 270 ? h : w;
            double nx = Flip ? nw - p.X : p.X, ny = p.Y;
            switch (r)
            {
                case 90: x = ny; y = h - nx; break;
                case 180: x = w - nx; y = h - ny; break;
                case 270: x = w - ny; y = nx; break;
                default: x = nx; y = ny; break;
            }
        }

        Mark ToMark(string type, List<PointF> shown, string text)
        {
            var m = new Mark { Type = type, Text = text ?? "" };
            foreach (var p in shown) { double x, y; SrcFromShown(p, out x, out y); m.P.Add(Math.Round(x, 1)); m.P.Add(Math.Round(y, 1)); }
            return m;
        }

        List<PointF> Shown(Mark m)
        {
            var l = new List<PointF>();
            if (m.P == null) return l;
            for (int i = 0; i + 1 < m.P.Count; i += 2) l.Add(ShownFromSrc(m.P[i], m.P[i + 1]));
            return l;
        }

        static double Dist(PointF a, PointF b) { double dx = a.X - b.X, dy = a.Y - b.Y; return Math.Sqrt(dx * dx + dy * dy); }
        static double PathLen(List<PointF> l) { double s = 0; for (int i = 1; i < l.Count; i++) s += Dist(l[i - 1], l[i]); return s; }

        // turning and mirroring keep distances, so lengths in shown pixels equal lengths in the original file
        string Len(double px) { return MmPerPixel > 0 ? (px * MmPerPixel).ToString("0.0") + " mm" : ((int)px) + " px (calibrate)"; }

        static double AngleAt(PointF a, PointF v, PointF b)
        {
            double a1 = Math.Atan2(a.Y - v.Y, a.X - v.X), a2 = Math.Atan2(b.Y - v.Y, b.X - v.X);
            double d = Math.Abs(a1 - a2) * 180 / Math.PI;
            return d > 180 ? 360 - d : d;
        }

        public void UndoMark() { if (Marks.Count > 0) { Marks.RemoveAt(Marks.Count - 1); Changed(); } }
        public void ClearMarks() { if (Marks.Count > 0) { Marks.Clear(); Changed(); } }
        void Changed() { Invalidate(); var h = MarksChanged; if (h != null) h(); }

        public void FinishPoly()
        {
            if (drawing != null && Mode == Tool.Poly && drawing.Count >= 2) { Marks.Add(ToMark("poly", drawing, "")); drawing = null; Changed(); }
            else { drawing = null; Invalidate(); }
        }

        public bool Drawing { get { return drawing != null; } }
        public void FinishPolyIfReal()
        {
            if (drawing != null && Mode == Tool.Poly && drawing.Count >= 3) { drawing.RemoveAt(drawing.Count - 1); FinishPoly(); }
            else CancelDrawing();
        }
        /// <summary>Esc while measuring: throws away the measurement being drawn.</summary>
        public void CancelDrawing() { drawing = null; Invalidate(); }

        protected override void OnMouseWheel(MouseEventArgs e) { ZoomAt(ZoomFeel.Wheel(e.Delta), e.Location); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (bmp == null) return;
            if (e.Button == MouseButtons.Right)
            {
                if (Mode == Tool.Poly && drawing != null) { FinishPoly(); return; }
                adjusting = true; adjustMoved = false; adjustFrom = e.Location; Cursor = Cursors.SizeAll; return;
            }
            var p = ToShown(e.Location);
            if (e.Button == MouseButtons.Left)
            {
                switch (Mode)
                {
                    case Tool.Line: case Tool.Arrow: case Tool.Calibrate: case Tool.Density: case Tool.Circle:
                        if (seeded && drawing != null && drawing.Count == 2) { seeded = false; drawing[1] = p; return; }   // the line Hataba started: this click ends it
                        seeded = false; drawing = new List<PointF> { p, p }; return;
                    case Tool.Poly:
                        if (drawing == null) drawing = new List<PointF> { p, p }; else drawing.Add(p);
                        if (e.Clicks >= 2) { drawing.RemoveAt(drawing.Count - 1); FinishPoly(); }
                        Invalidate(); return;
                    case Tool.Angle:
                        if (drawing == null) drawing = new List<PointF> { p, p };
                        else if (drawing.Count == 2) drawing.Add(p);
                        Invalidate(); return;
                    case Tool.Teach: case Tool.Pen:
                        drawing = new List<PointF> { p }; Invalidate(); return;
                    case Tool.Text:
                        var ask = AskText; string t = ask != null ? ask("") : null;
                        if (!string.IsNullOrWhiteSpace(t)) { Marks.Add(ToMark("text", new List<PointF> { p }, t.Trim())); Changed(); }
                        return;
                }
            }
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle) { dragging = true; dragFrom = e.Location; originFrom = origin; Cursor = Cursors.SizeAll; }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            if (bmp != null && PointerAt != null)
            {
                double sx, sy; SrcFromShown(ToShown(e.Location), out sx, out sy);
                if (sx >= 0 && sy >= 0 && sx < SrcW && sy < SrcH) PointerAt(sx, sy); else PointerAt(-1, -1);
            }
            if (adjusting)
            {
                int dx = e.X - adjustFrom.X, dy = e.Y - adjustFrom.Y;
                if (Math.Abs(dx) + Math.Abs(dy) >= 3) { adjustMoved = true; adjustFrom = e.Location; var a = Adjust; if (a != null) a(dx, dy); }
                return;
            }
            if (drawing != null && (Mode == Tool.Teach || Mode == Tool.Pen))
            {
                var q = ToShown(e.Location);                      // freehand: a point every few screen pixels
                if (Dist(drawing[drawing.Count - 1], q) * zoom >= 3) { drawing.Add(q); Invalidate(); }
                return;
            }
            if (drawing != null)
            {
                drawing[drawing.Count - 1] = ToShown(e.Location);
                Invalidate(); return;
            }
            if (dragging) { fitMode = false; origin = new PointF(originFrom.X + e.X - dragFrom.X, originFrom.Y + e.Y - dragFrom.Y); Invalidate(); return; }
            if (Loupe) Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (adjusting)
            {
                adjusting = false; Cursor = Mode == Tool.Pan ? Cursors.Default : Cursors.Cross;
                if (!adjustMoved) { var m = MenuAt; if (m != null) m(e.Location); }
                return;
            }
            if (drawing != null && (Mode == Tool.Line || Mode == Tool.Arrow || Mode == Tool.Calibrate || Mode == Tool.Density || Mode == Tool.Circle))
            {
                var l = drawing; drawing = null;
                if (Dist(l[0], l[1]) * zoom >= 3)
                {
                    if (Mode == Tool.Density)
                    {
                        double x0, y0, x1, y1; SrcFromShown(l[0], out x0, out y0); SrcFromShown(l[1], out x1, out y1);
                        var f = DensityBox; string lab = f != null ? f(x0, y0, x1, y1) : "";
                        if (!string.IsNullOrEmpty(lab)) { Marks.Add(ToMark("density", l, lab)); Changed(); }
                    }
                    else if (Mode == Tool.Calibrate)
                    {
                        double x0, y0, x1, y1; SrcFromShown(l[0], out x0, out y0); SrcFromShown(l[1], out x1, out y1);
                        var c = CalibrationLine; if (c != null) c(Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)));
                    }
                    else { Marks.Add(ToMark(Mode == Tool.Arrow ? "arrow" : Mode == Tool.Circle ? "circle" : "line", l, "")); Changed(); }
                }
                Invalidate(); return;
            }
            if (drawing != null && Mode == Tool.Pen)
            {
                var pl = drawing; drawing = null; Invalidate();
                if (pl.Count >= 2 && PathLen(pl) * zoom >= 3) { Marks.Add(ToMark("pen", pl, "")); Changed(); }
                return;
            }
            if (drawing != null && Mode == Tool.Teach)
            {
                var tl = drawing; drawing = null; Invalidate();
                if (tl.Count >= 3 && PathLen(tl) * zoom >= 15)
                {
                    var f = TeachLabel; string lab = f != null ? f() : null;
                    if (!string.IsNullOrWhiteSpace(lab)) { Marks.Add(ToMark("teach", tl, lab.Trim())); Changed(); }
                }
                return;
            }
            if (drawing != null && Mode == Tool.Angle && drawing.Count == 3)
            {
                Marks.Add(ToMark("angle", drawing, "")); drawing = null; Changed(); return;
            }
            dragging = false; Cursor = Mode == Tool.Pan ? Cursors.Default : Cursors.Cross;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e) 
        {
            if (Mode != Tool.Pan || e.Button != MouseButtons.Left) return;
            int i = TextAt(e.Location); if (i >= 0) EditText(i); else Fit();
        }

        /// <summary>The written text under this point (its place in Marks), or -1.</summary>
        public int TextAt(Point at)
        {
            if (bmp == null) return -1;
            using (var g = CreateGraphics()) using (var font = MarkFont())
                for (int i = Marks.Count - 1; i >= 0; i--)
                {
                    if (Marks[i].Type != "text" || string.IsNullOrEmpty(Marks[i].Text)) continue;
                    var s = Shown(Marks[i]); if (s.Count == 0) continue;
                    if (new RectangleF(ToScreen(s[0]), g.MeasureString(Marks[i].Text, font)).Contains(at)) return i;
                }
            return -1;
        }

        /// <summary>Changes a text already written on the X-ray; left empty, it is taken off.</summary>
        public void EditText(int i)
        {
            dragging = false;
            var ask = AskText; var m = Marks[i]; string t = ask != null ? ask(m.Text) : null;
            if (t == null || t.Trim() == m.Text || i >= Marks.Count || Marks[i] != m) return;
            if (t.Trim() == "") Marks.RemoveAt(i); else Marks[i] = new Mark { Type = m.Type, P = m.P, Text = t.Trim() };
            Changed();
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (Loupe) Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (bmp == null) return;
            g.InterpolationMode = zoom >= 3 ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic;   // bicubic up to 300% (sharper than bilinear), bilinear beyond for speed
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(bmp, new RectangleF(origin.X, origin.Y, bmp.Width * zoom, bmp.Height * zoom));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var font = new Font("Segoe UI Semibold", 11f))
            {
                if (ShowMarks) foreach (var m in Marks) DrawMark(g, font, m.Type, Shown(m), m.Text);
                if (drawing != null)
                {
                    string type = Mode == Tool.Arrow ? "arrow" : Mode == Tool.Poly ? "poly" : Mode == Tool.Angle ? "angle" : Mode == Tool.Calibrate ? "cal" : Mode == Tool.Density ? "density" : Mode == Tool.Teach ? "teach" : Mode == Tool.Circle ? "circle" : Mode == Tool.Pen ? "pen" : "line";
                    DrawMark(g, font, type, drawing, "");
                }
            }
            if (ShowAi && Ai != null && AiAlpha() > 0) DrawAi(g);
            if (!string.IsNullOrEmpty(Stamp)) DrawStamp(g);
            if (Loupe && ClientRectangle.Contains(mouse) && !dragging) DrawLoupe(g);
        }

        /// <summary>Date and time taken, in a small dark label at the top left of the viewer (it is not part of the picture,
        /// so copies, exports and prints are unchanged).</summary>
        void DrawStamp(Graphics g)
        {
            using (var font = new Font("Segoe UI Semibold", 10.5f))
            {
                var sz = g.MeasureString(Stamp, font);
                var r = new RectangleF(10, 10, sz.Width + 16, sz.Height + 8);
                using (var p = Theme.Round(r, 8f)) using (var bg = new SolidBrush(Color.FromArgb(165, 0, 0, 0))) g.FillPath(bg, p);
                using (var fg = new SolidBrush(Color.FromArgb(235, 255, 255, 255))) g.DrawString(Stamp, font, fg, r.X + 8, r.Y + 4);
            }
        }

        void DrawAi(Graphics g)
        {
            Func<PointF, PointF> S = p => ToScreen(ShownFromSrc(p.X, p.Y));
            float k = AiAlpha();
            Func<Color, Color> A = c => Color.FromArgb((int)(c.A * k), c);
            using (var font = new Font("Segoe UI Semibold", 9.5f))
                foreach (var f in Ai.Findings)
                {
                    if (f.Kind == "endo")
                    {
                        var a = S(f.Crown); var t = S(f.Tip);
                        using (var pen = new Pen(Color.FromArgb((int)(150 * k), f.Color), 2f) { DashStyle = DashStyle.Dash }) g.DrawLine(pen, a, t);
                        using (var b = new SolidBrush(A(f.Color))) g.FillEllipse(b, t.X - 4, t.Y - 4, 8, 8);
                        if (f.HasApex)
                        {
                            var x = S(f.Apex);
                            using (var pen = new Pen(A(f.Color), 2f)) { g.DrawLine(pen, t, x); g.DrawEllipse(pen, x.X - 6, x.Y - 6, 12, 12); }
                            string lab = f.Gap.ToString("0.0") + " mm";
                            var sz = g.MeasureString(lab, font);
                            using (var bg = new SolidBrush(Color.FromArgb((int)(170 * k), 0, 0, 0))) g.FillRectangle(bg, x.X + 10, x.Y - sz.Height / 2, sz.Width, sz.Height);
                            using (var b = new SolidBrush(A(f.Color))) g.DrawString(lab, font, b, x.X + 10, x.Y - sz.Height / 2);
                        }
                    }
                    else if (f.Kind == "model")
                    {
                        // his trained eye's box (turned and mirrored with the X-ray)
                        var pts = new[] { S(new PointF(f.Box.Left, f.Box.Top)), S(new PointF(f.Box.Right, f.Box.Top)), S(new PointF(f.Box.Right, f.Box.Bottom)), S(new PointF(f.Box.Left, f.Box.Bottom)) };
                        float l = pts.Min(p => p.X), t = pts.Min(p => p.Y), rr = pts.Max(p => p.X), bb = pts.Max(p => p.Y);
                        using (var pen = new Pen(A(f.Color), 2f) { DashStyle = DashStyle.Dash }) g.DrawRectangle(pen, l, t, rr - l, bb - t);
                        string lab = f.Label + " " + Math.Round(100 * f.Score) + "%?";
                        var sz = g.MeasureString(lab, font);
                        float ly = t - sz.Height - 2 < 0 ? bb + 2 : t - sz.Height - 2;
                        using (var bg = new SolidBrush(Color.FromArgb((int)(170 * k), 0, 0, 0))) g.FillRectangle(bg, l, ly, sz.Width, sz.Height);
                        using (var b = new SolidBrush(A(f.Color))) g.DrawString(lab, font, b, l, ly);
                    }
                    else if (f.Radius > 0)
                    {
                        var c = S(f.Center); float r = f.Radius * zoom;
                        using (var pen = new Pen(A(f.Color), 2.5f) { DashStyle = DashStyle.Dot }) g.DrawEllipse(pen, c.X - r, c.Y - r, 2 * r, 2 * r);
                        using (var b = new SolidBrush(A(f.Color))) g.DrawString("?", font, b, c.X + r * 0.75f, c.Y - r);
                    }
                }
        }

        /// <summary>Draws the marks onto a full-size picture of the shown X-ray (for copy, save and print).</summary>
        public void PaintMarksOnto(Graphics g)
        {
            zoom = 1; origin = PointF.Empty;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var font = MarkFont())
                foreach (var m in Marks) DrawMark(g, font, m.Type, Shown(m), m.Text);
        }

        Font MarkFont() { return new Font("Segoe UI Semibold", 11f * Math.Max(1f, Math.Max(SrcW, SrcH) / 900f)); }

        void DrawMark(Graphics g, Font font, string type, List<PointF> shown, string text)
        {
            if (shown.Count == 0) return;
            var pts = shown.Select(ToScreen).ToArray();
            Color col = type == "cal" ? Color.DeepSkyBlue : type == "arrow" || type == "text" || type == "circle" || type == "pen" ? Color.OrangeRed : Color.Gold;
            if (type == "teach") col = Lessons.ColorOf(text);
            if (type == "density")
            {
                int ci = Array.IndexOf(Density.Names, (text ?? "").Split(' ')[0]);
                col = ci >= 0 ? Density.Colors[ci] : Color.White;
            }
            using (var pen = new Pen(col, 2f))
            using (var br = new SolidBrush(col))
            {
                string label = null; PointF at = pts[pts.Length - 1];
                switch (type)
                {
                    case "line": case "cal":
                        if (pts.Length < 2) return;
                        g.DrawLine(pen, pts[0], pts[1]);
                        label = type == "cal" ? "calibrate" : Len(Dist(shown[0], shown[1]));
                        at = new PointF((pts[0].X + pts[1].X) / 2, (pts[0].Y + pts[1].Y) / 2);
                        break;
                    case "poly":
                        if (pts.Length >= 2) g.DrawLines(pen, pts);
                        label = Len(PathLen(shown));
                        break;
                    case "angle":
                        if (pts.Length < 2) return;
                        g.DrawLine(pen, pts[0], pts[1]);
                        if (pts.Length >= 3) { g.DrawLine(pen, pts[1], pts[2]); label = AngleAt(shown[0], shown[1], shown[2]).ToString("0.0") + "°"; at = pts[1]; }
                        break;
                    case "arrow":
                        if (pts.Length < 2) return;
                        using (var ap = new Pen(col, 3f) { CustomEndCap = new AdjustableArrowCap(5, 6) }) g.DrawLine(ap, pts[0], pts[1]);
                        break;
                    case "circle":                                     // two opposite corners of the box around it
                        if (pts.Length < 2) return;
                        using (var cp = new Pen(col, 3f)) g.DrawEllipse(cp, Math.Min(pts[0].X, pts[1].X), Math.Min(pts[0].Y, pts[1].Y), Math.Abs(pts[1].X - pts[0].X), Math.Abs(pts[1].Y - pts[0].Y));
                        break;
                    case "pen":
                        if (pts.Length < 2) return;
                        using (var fp = new Pen(col, 3f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(fp, pts);
                        break;
                    case "text":
                        label = text; at = pts[0];
                        break;
                    case "teach":
                        if (pts.Length < 2) return;
                        using (var fill = new SolidBrush(Color.FromArgb(55, col))) if (pts.Length >= 3) g.FillPolygon(fill, pts);
                        using (var tp = new Pen(col, 2.2f) { LineJoin = LineJoin.Round }) { if (pts.Length >= 3) g.DrawPolygon(tp, pts); else g.DrawLines(tp, pts); }
                        label = text;
                        var top = pts[0]; foreach (var q in pts) if (q.Y < top.Y) top = q;
                        at = new PointF(top.X - 8, top.Y - 14);
                        break;
                    case "density":
                        if (pts.Length < 2) return;
                        var rr = RectangleF.FromLTRB(Math.Min(pts[0].X, pts[1].X), Math.Min(pts[0].Y, pts[1].Y), Math.Max(pts[0].X, pts[1].X), Math.Max(pts[0].Y, pts[1].Y));
                        using (var fill = new SolidBrush(Color.FromArgb(40, col))) g.FillRectangle(fill, rr);
                        g.DrawRectangle(pen, rr.X, rr.Y, rr.Width, rr.Height);
                        label = string.IsNullOrEmpty(text) ? "density" : text; at = new PointF(rr.X - 8, rr.Y - 14);
                        break;
                }
                if (type != "text" && type != "arrow" && type != "density" && type != "teach" && type != "circle" && type != "pen") foreach (var p in pts) g.FillEllipse(br, p.X - 3, p.Y - 3, 6, 6);
                if (!string.IsNullOrEmpty(label))
                {
                    var sz = g.MeasureString(label, font);
                    var m = type == "text" ? at : new PointF(at.X + 8, at.Y - 10);
                    using (var bg = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(bg, m.X - 2, m.Y - 1, sz.Width + 4, sz.Height + 2);
                    g.DrawString(label, font, br, m);
                }
            }
        }

        void DrawLoupe(Graphics g)
        {
            const int R = 110; const float K = 2.5f;
            var src = ToShown(mouse);
            var state = g.Save();
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(mouse.X - R, mouse.Y - R, 2 * R, 2 * R);
                g.SetClip(path);
                g.Clear(Color.Black);
                float z = zoom * K;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(bmp, new RectangleF(mouse.X - src.X * z, mouse.Y - src.Y * z, bmp.Width * z, bmp.Height * z));
                g.Restore(state);
                using (var pen = new Pen(Color.FromArgb(200, 38, 166, 154), 2)) g.DrawEllipse(pen, mouse.X - R, mouse.Y - R, 2 * R, 2 * R);
            }
        }

        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || k == Keys.Enter || base.IsInputKey(k); }
    }

    /// <summary>Big X-ray viewer in the style of Victor Ray: a dark tool panel on the left (image, view, measure, mark,
    /// adjust, filters, export), the X-ray in the middle and the patient's other X-rays on the right.
    /// Changes are saved with the X-ray (the X-ray file itself is never altered).</summary>
    public class ViewerForm : Form
    {
        readonly Settings S;
        List<XImage> list; int index;
        XImage img; GrayImage src;
        readonly ImageCanvas canvas = new ImageCanvas { Dock = DockStyle.Fill };
        readonly ToolTip tips = new ToolTip { InitialDelay = 300, ReshowDelay = 80, AutoPopDelay = 20000 };
        readonly Label info = new Label { Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0), AutoEllipsis = true };
        readonly FlowLayoutPanel strip = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8, 8, 4, 8) };
        readonly FlatSlider sBright = new FlatSlider(), sContrast = new FlatSlider(), sGamma = new FlatSlider { Minimum = 20, Maximum = 300, Default = 100 };
        readonly Segmented styleSeg = new Segmented(Looks.Names) { OnDark = true, Height = 32 };   // HD · Endo · Inverse · Color (2.84)
        readonly Segmented sharpSeg = new Segmented("Off", "1", "2", "3") { OnDark = true, Height = 32 };
        Pill bMoreStyles, bDmap;
        readonly Toggle aiToggle = new Toggle();
        readonly AiPanel aiPanel = new AiPanel();
        HatabaBuddy vbuddy;
        CasePill caseTimer;

        void CaseClick()
        {
            var a = Cases.Active;
            var p = img != null && img.PatientId != "" ? Store.GetPatient(img.PatientId) : null;
            if (a != null && (p == null || a.PatientId == p.Id))
            {
                Cases.Stop();
                info.Text = "Case for " + a.PatientName + ": " + Cases.Words(a.Length) + (a.Xrays > 0 ? ", " + a.Xrays + " X-ray(s)" : "") + ".";
            }
            else if (p != null) { Cases.Start(p, false); info.Text = "Case timer started for " + p.Name + "."; }
            else info.Text = "This X-ray isn't filed to a patient yet.";
            caseTimer.Invalidate();
        }
        /// <summary>F6 start (or carry on, or lap), F7 pause / carry on, F8 end.</summary>
        void CaseKey(Keys k)
        {
            var a = Cases.Active;
            var p = img != null && img.PatientId != "" ? Store.GetPatient(img.PatientId) : null;
            if (k == Keys.F6)
            {
                if (a == null) { if (p != null) { Cases.Start(p, false); info.Text = "Case timer started for " + p.Name + ". F6 lap · F7 pause · F8 end."; } else info.Text = "This X-ray isn't filed to a patient yet."; }
                else if (a.Paused) { Cases.Resume(); info.Text = "Case timer carries on: " + Cases.Clock(a.Length) + "."; }
                else { var l = Cases.Lap(); if (l != null) info.Text = "Lap " + a.Laps.Count + ": " + Cases.Clock(l.Value) + " (case " + Cases.Clock(a.Length) + ")."; }
            }
            else if (k == Keys.F7)
            {
                if (a == null) info.Text = "No case timer is running.";
                else { a = Cases.PauseOrResume(); info.Text = a.Paused ? "Case timer paused at " + Cases.Clock(a.Length) + ". F7 carries on." : "Case timer carries on."; }
            }
            else if (a == null) info.Text = "No case timer is running.";
            else { Cases.Stop(); info.Text = "Case for " + a.PatientName + ": " + Cases.Words(a.Length) + (a.Xrays > 0 ? ", " + a.Xrays + " X-ray(s)" : "") + "."; }
            caseTimer.Invalidate();
        }
        ToolBtn aiEye; int aiTop, aiStackEnd; List<Control> aiBelow; AiReport aiReport; int aiRun;
        public Action<string> TakeXray;           // patient id: get the next X-ray for this patient
        readonly StatusPill sensorPill = new StatusPill { OnDark = true, Full = true };
        readonly NoteCard noteCard = new NoteCard();
        DensityLegend legend;
        readonly Label lSize = new Label { AutoSize = false, Size = new Size(268, 22), Font = Theme.Bold },
                       lMm = new Label { AutoSize = false, Size = new Size(268, 20), Font = Theme.UiFont },
                       lPix = new Label { AutoSize = false, Size = new Size(268, 40), Font = Theme.Small, Text = "Point at the X-ray to read values" };
        readonly Label lWho = new Label { AutoSize = false, Height = 24, Font = new Font("Segoe UI Semibold", 11.5f), AutoEllipsis = true };
        readonly Label lWhen = new Label { AutoSize = false, Height = 20, Font = Theme.Small, AutoEllipsis = true };
        readonly Label lZoom = new Label { AutoSize = false, Size = new Size(48, 36), TextAlign = ContentAlignment.MiddleCenter, Font = Theme.Small };
        readonly Dictionary<Tool, ToolBtn> toolButtons = new Dictionary<Tool, ToolBtn>();
        ToolBtn bInvert, bShowMarks, bLoupe, bLowDose;
        Pill bTooth;
        readonly Timer renderTimer = new Timer { Interval = 60 }, saveTimer = new Timer { Interval = 800 }, hintTimer = new Timer { Interval = 2500 };
        Label saveHint;
        bool loading;
        FormWindowState prevState; bool full;

        public ViewerForm(Settings s)
        {
            S = s;
            Text = "X-ray"; Font = Theme.UiFont; BackColor = Theme.VBack; KeyPreview = true; AutoScaleMode = AutoScaleMode.Dpi;
            Icon = MainForm.AppIcon; StartPosition = FormStartPosition.Manual; WindowState = FormWindowState.Maximized; Size = new Size(1300, 850);
            Padding = new Padding(12);
            info.BackColor = Theme.VBack; info.ForeColor = Theme.VDim;
            lWho.ForeColor = Theme.VText; lWhen.ForeColor = Theme.VDim; lZoom.ForeColor = Theme.VText;
            canvas.BackColor = Color.Black;

            // ---------------------------------------------------------- left tool panel
            var panel = new Card { Dock = DockStyle.Left, Width = 310, Fill = Theme.VPanel, Radius = 22, Padding = new Padding(18, 16, 12, 16) };
            panel.BackColor = Theme.VBack;
            // the tools scroll with the mouse wheel, with a slim dark bar (no white Windows scrollbars)
            var scroller = new DarkScroller { Dock = DockStyle.Fill, BackColor = Theme.VPanel };
            var stack = scroller.Content; stack.BackColor = Theme.VPanel; stack.Width = 268;
            panel.Controls.Add(scroller);
            // the header stays at the top while the tools scroll
            var headBox = new Panel { Dock = DockStyle.Top, Height = 98, BackColor = Theme.VPanel };
            panel.Controls.Add(headBox);
            int y = 0;
            Action<Control, int> put = (c, h) => { c.Location = new Point(0, y); stack.Controls.Add(c); y += h; };
            Func<string, Label> caps = t => new Label { Text = t, Font = Theme.Caps, ForeColor = Theme.VDim, AutoSize = true, BackColor = Theme.VPanel };
            Func<FlowLayoutPanel> row = () => new FlowLayoutPanel { Width = 268, Height = 40, WrapContents = false, BackColor = Theme.VPanel, Margin = new Padding(0) };

            // hints: a short name under every icon of a row (Settings → Appearance → Hints)
            int nh = S.ShowHints ? ToolBtn.NameHeight : 0;
            // every row of tools stands on the same seven columns, so the icons line up from row to row
            Action<FlowLayoutPanel> columns = r => { foreach (Control c in r.Controls) { c.Width = 38; c.Margin = new Padding(0, 0, 0, 4); } };
            Action<FlowLayoutPanel, string[]> names = (r, n) => { if (nh == 0) return; r.Height += nh; int i = 0; foreach (var b in r.Controls.OfType<ToolBtn>()) if (i < n.Length) b.Named(n[i++]); };

            // header: ← name / date
            var back = new ToolBtn("←", "Back (Esc)", tips, (a, b) => Close(), 36);
            back.Location = new Point(0, 2); headBox.Controls.Add(back);
            lWho.SetBounds(44, 0, 186, 24); lWhen.SetBounds(44, 24, 186, 20);
            lWho.BackColor = lWhen.BackColor = Theme.VPanel;
            headBox.Controls.Add(lWho); headBox.Controls.Add(lWhen);
            var del = new ToolBtn("🗑", "Remove this X-ray from the list (Delete)… the file is kept", tips, (a, b) => RemoveThis(), 36);
            del.Location = new Point(232, 2); headBox.Controls.Add(del);
            // case timer (same timer as the patients page)
            caseTimer = new CasePill { OnDark = true, Width = 154, Height = 34, Location = new Point(0, 54), CurrentPatientId = () => img != null && img.PatientId != "" ? img.PatientId : null };
            caseTimer.BackColor = Theme.VPanel;
            tips.SetToolTip(caseTimer, "Case timer: click to start or stop it for this patient");
            caseTimer.Click += (a, b) => { var me = b as MouseEventArgs; if (me == null || me.Button == MouseButtons.Left) CaseClick(); };
            caseTimer.StartHere = () => { var p = img != null && img.PatientId != "" ? Store.GetPatient(img.PatientId) : null; if (p != null) Cases.Start(p, false); };
            headBox.Controls.Add(caseTimer);
            // timer buttons: start / lap / carry on (F6), pause (F7), end (F8)
            int tbx = 158;
            var timerBtns = new[] {
                new ToolBtn("\u25B6", "Case timer: start, or mark a lap while it runs, or carry on after a pause (F6, or 5 on the number pad)", tips, (a, b) => CaseKey(Keys.F6), 36),
                new ToolBtn("\u23F8", "Case timer: pause / carry on (F7, or 4 on the number pad)", tips, (a, b) => CaseKey(Keys.F7), 36),
                new ToolBtn("\u25A0", "Case timer: end the case (F8, or 6 on the number pad)", tips, (a, b) => CaseKey(Keys.F8), 36) };
            foreach (var tb in timerBtns)
            { tb.Height = 34; tb.Location = new Point(tbx, 54); tb.BackColor = Theme.VPanel; headBox.Controls.Add(tb); tbx += 38; }
            caseTimer.Fitted = () => timerBtns[1].Quiet = timerBtns[2].Quiet = Cases.Active == null;      // nothing to pause or end
            caseTimer.Fitted();
            y = 0;
            // sensor state and Take X-ray (like Victor Ray)
            sensorPill.SetBounds(0, y, 268, 36); sensorPill.BackColor = Theme.VPanel; stack.Controls.Add(sensorPill); y += 42;
            var take = new Pill { Text = "Take X-ray", OnDark = true, Primary = true, Glyph = "\uE722", Height = 40, Width = 268 };
            tips.SetToolTip(take, "The sensor is always ready: the next X-ray goes to this patient and opens here");
            take.Click += (a, b) => { var t = TakeXray; if (t != null && img != null) t(img.PatientId); };
            take.Location = new Point(0, y); stack.Controls.Add(take); y += 50;
            var r0 = row();
            bTooth = new Pill { Text = "Label tooth", OnDark = true, Glyph = "", Height = 36 }; bTooth.AutoWidth(); bTooth.Click += (a, b) => LabelTooth();
            var bNote = new Pill { Text = "Note", OnDark = true, Glyph = "", Height = 36 }; bNote.AutoWidth(); bNote.Click += (a, b) => EditNote();
            r0.Controls.Add(bTooth); r0.Controls.Add(bNote);
            tips.SetToolTip(bTooth, "Say which tooth this X-ray shows");
            tips.SetToolTip(bNote, "Write a note that stays with this X-ray");
            put(r0, 46);
            noteCard.SetBounds(0, y, 268, 36); noteCard.Click += (a, b) => EditNote(); stack.Controls.Add(noteCard); y += 44;

            put(caps("IMAGE"), 22);
            var r1 = row();
            r1.Controls.Add(new ToolBtn("↺", "Turn the X-ray to the left", tips, (a, b) => Turn(-90)));
            r1.Controls.Add(new ToolBtn("↻", "Turn right (R)", tips, (a, b) => Turn(90)));
            r1.Controls.Add(new ToolBtn("⇋", "Mirror: swap left and right, for an X-ray taken the wrong way round", tips, (a, b) => { if (img == null) return; img.FlipH = !img.FlipH; Changed(true); TurnTaught(); }));
            r1.Controls.Add(bInvert = new ToolBtn("◐", "Inverse: black and white swapped (I)", tips, (a, b) => SetLook(Looks.Inverse)));
            r1.Controls.Add(new ToolBtn("⟲", "Reset the X-ray to how it was taken", tips, (a, b) => ResetAll()));
            r1.Controls.Add(bLowDose = new ToolBtn("☢", "Low dose: clean the grain of a short exposure, then HD (O)", tips, (a, b) => ToggleLowDose()));
            columns(r1);
            names(r1, new[] { "Left", "Right", "Mirror", "Inverse", "Reset", "Clean" });
            put(r1, 48 + nh);

            put(caps("VIEW"), 22);
            var r2 = row();
            r2.Controls.Add(new ToolBtn("−", "Zoom out (−)", tips, (a, b) => canvas.ZoomAt(1f / ZoomFeel.Step, Mid()), 34));
            r2.Controls.Add(lZoom); lZoom.BackColor = Theme.VPanel;
            r2.Controls.Add(new ToolBtn("+", "Zoom in (+)", tips, (a, b) => canvas.ZoomAt(ZoomFeel.Step, Mid()), 34));
            r2.Controls.Add(new ToolBtn("⛶", "Fit to window (0)", tips, (a, b) => canvas.Fit(), 36));
            r2.Controls.Add(new ToolBtn("1:1", "Actual size: one dot of the X-ray is one dot of the screen", tips, (a, b) => canvas.Actual(), 38));
            r2.Controls.Add(bLoupe = new ToolBtn("🔍", "Magnifier under the mouse (L)", tips, (a, b) => ToggleLoupe(), 36));
            r2.Controls.Add(new ToolBtn("⤢", "Full screen (F11)", tips, (a, b) => ToggleFull(), 34));
            columns(r2);
            names(r2, new[] { "Out", "In", "Fit", "Actual", "Lens", "Full" });
            put(r2, 48 + nh);

            put(caps("MEASURE"), 22);
            var r3 = row();
            r3.Controls.Add(Tb("📏", Tool.Line, "Length in mm (M)", 40));
            r3.Controls.Add(Tb("∿", Tool.Poly, "Canal length: click along the canal, double-click or right-click to finish (K)", 40));
            r3.Controls.Add(Tb("∠", Tool.Angle, "Angle: click one end, the corner, then the other end (A)", 40));
            r3.Controls.Add(Tb("⟷", Tool.Calibrate, "Calibrate: draw over something of known length (e.g. a file), then type its length (Shift+C)", 40));
            r3.Controls.Add(Tb("▣", Tool.Density, "Bone density: drag a box on the bone, D1–D5 estimate (D)", 40));
            r3.Controls.Add(bShowMarks = new ToolBtn("👁", "Show or hide measurements and marks", tips, (a, b) => { canvas.ShowMarks = !canvas.ShowMarks; bShowMarks.Checked = !canvas.ShowMarks; bShowMarks.Invalidate(); canvas.Invalidate(); }, 40));
            columns(r3);
            names(r3, new[] { "Length", "Canal", "Angle", "Scale", "Bone", "Hide" });
            put(r3, 48 + nh);

            put(caps("MARK"), 22);
            var r4 = row();
            r4.Controls.Add(Tb("↗", Tool.Arrow, "Arrow: drag to draw (Q)", 34));
            r4.Controls.Add(Tb("◯", Tool.Circle, "Circle: drag around something to show the patient (Shift+Q)", 34));
            r4.Controls.Add(Tb("✎", Tool.Pen, "Pen: draw freely on the X-ray (Y)", 34));
            r4.Controls.Add(Tb("T", Tool.Text, "Text: click where it goes (X)", 34));
            r4.Controls.Add(Tb("🎓", Tool.Teach, "Teach Hataba: draw around something on the X-ray, then say what it is (G)", 34));
            r4.Controls.Add(new ToolBtn("↶", "Remove the last measurement or mark (Ctrl+Z)", tips, (a, b) => canvas.UndoMark(), 34));
            r4.Controls.Add(new ToolBtn("✕", "Remove all measurements and marks", tips, (a, b) =>
            { if (MessageBox.Show(this, "Remove all measurements and marks from this X-ray?", "Clear marks", MessageBoxButtons.OKCancel) == DialogResult.OK) canvas.ClearMarks(); }, 34));
            columns(r4);
            names(r4, new[] { "Arrow", "Circle", "Pen", "Text", "Teach", "Undo", "Clear" });
            put(r4, 48 + nh);

            put(caps("ADJUST"), 22);
            foreach (var t in new[] { Tuple.Create("Brightness", sBright), Tuple.Create("Contrast", sContrast), Tuple.Create("Gamma", sGamma) })
            {
                var l = new Label { Text = t.Item1, AutoSize = false, Size = new Size(84, 28), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.VText, BackColor = Theme.VPanel, Font = Theme.Bold };
                l.Location = new Point(0, y); stack.Controls.Add(l);
                t.Item2.SetBounds(84, y, 184, 28); t.Item2.BackColor = Theme.VPanel; stack.Controls.Add(t.Item2);
                y += 32;
            }
            sGamma.Format = v => (v / 100.0).ToString("0.00");
            var adjHint = saveHint = new Label { Text = "Right-drag the X-ray", AutoSize = false, Size = new Size(122, 20), AutoEllipsis = true, ForeColor = Theme.VDim, BackColor = Theme.VPanel, Font = Theme.Small };
            adjHint.Location = new Point(0, y + 8); stack.Controls.Add(adjHint);
            hintTimer.Tick += (a, b) => { hintTimer.Stop(); saveHint.Text = "Right-drag the X-ray"; saveHint.ForeColor = Theme.VDim; };
            // presets sit beside Reset, so the panel is no taller than before and Hataba's section stays where it was
            ToolBtn bPresets = null;
            bPresets = new ToolBtn("Presets ▾", "Your presets: use one on this X-ray, or save this X-ray's look as a new one", tips, (a, b) => { var pm = new ContextMenuStrip(); FillPresets(pm.Items); pm.Show(bPresets, 0, bPresets.Height); }, 76);
            bPresets.Location = new Point(128, y); stack.Controls.Add(bPresets);
            var adjReset = new ToolBtn("Reset", "Brightness, contrast and gamma back to normal", tips, (a, b) => { if (img == null) return; img.Brightness = 0; img.Contrast = 0; img.Gamma = 100; LoadSliders(); Changed(true); }, 60);
            adjReset.Location = new Point(208, y); stack.Controls.Add(adjReset);
            y += 48;

            put(caps("FILTERS"), 24);
            // each control gets the full width, so the style names have room to breathe
            var ls = new Label { Text = "Style", AutoSize = false, Size = new Size(268, 22), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.VText, BackColor = Theme.VPanel, Font = Theme.Bold };
            ls.Location = new Point(0, y); stack.Controls.Add(ls); y += 24;
            styleSeg.SetBounds(0, y, 268, 34); styleSeg.BackColor = Theme.VPanel; stack.Controls.Add(styleSeg); y += 44;
            tips.SetToolTip(styleSeg, "The look of the X-ray. HD suits most X-rays, Endo shows canals and files, Inverse swaps black and white, Color adds colours. The original is never changed.");
            var lsh = new Label { Text = "Sharpen", AutoSize = false, Size = new Size(268, 22), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.VText, BackColor = Theme.VPanel, Font = Theme.Bold };
            lsh.Location = new Point(0, y); stack.Controls.Add(lsh); y += 24;
            sharpSeg.SetBounds(0, y, 268, 34); sharpSeg.BackColor = Theme.VPanel; stack.Controls.Add(sharpSeg); y += 46;
            tips.SetToolTip(sharpSeg, "Makes edges clearer. Too much also makes the grain stronger.");
            var rf = row(); rf.Height = 44;
            bDmap = new Pill { Text = "D1–D5", OnDark = true, Height = 36, Width = 85, Margin = new Padding(0, 0, 6, 0) };
            tips.SetToolTip(bDmap, "Bone density map: D1 red · D2 orange · D3 yellow · D4 green · D5 blue (estimate) (Shift+D)");
            bDmap.Click += (a, b) => SetFilter(3);
            bMoreStyles = new Pill { Text = "More styles ▾", OnDark = true, Height = 36, Width = 177, Margin = new Padding(0) };
            tips.SetToolTip(bMoreStyles, "The older styles: Soft, Natural, Crisp and Original (keys 1 to 4)");
            bMoreStyles.Click += (a, b) => { var pm = new ContextMenuStrip(); FillMoreStyles(pm.Items); pm.Show(bMoreStyles, 0, bMoreStyles.Height); };
            rf.Controls.Add(bDmap); rf.Controls.Add(bMoreStyles);
            put(rf, 46);
            legend = new DensityLegend { Size = new Size(268, 40), BackColor = Theme.VPanel, Visible = false };
            put(legend, 0);          // takes room only while D1–D5 is on (see ShowLegend), so there's no empty gap above Hataba
            y += 10;

            // offline AI assistant
            var aiHead = caps("HATABA · AI"); aiHead.Location = new Point(0, y + 4); stack.Controls.Add(aiHead);
            aiToggle.Location = new Point(176, y); aiToggle.BackColor = Theme.VPanel; aiToggle.Checked = S.AssistantOn; stack.Controls.Add(aiToggle);
            aiEye = new ToolBtn("👁", "Show the assistant's marks on the X-ray (J toggles the assistant)", tips, (a, b) => { S.AssistantOverlay = !S.AssistantOverlay; S.SaveSoon(); canvas.ShowAi = S.AssistantOverlay; if (S.AssistantOverlay) canvas.ShowAiAgain(); aiEye.Checked = !S.AssistantOverlay; aiEye.Invalidate(); canvas.Invalidate(); }, 40);
            aiEye.Location = new Point(228, y - 4); aiEye.Checked = !S.AssistantOverlay; stack.Controls.Add(aiEye);
            fixBtn = new ToolBtn("↻", "", tips, (a, b) => { OrientFix.Toggle(this); ShowFixState(); }, 40);
            fixBtn.Location = new Point(132, y - 4); stack.Controls.Add(fixBtn); ShowFixState(false);
            Action fixSwitched = () => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => ShowFixState(false))); } catch { } };
            OrientFix.Switched += fixSwitched; FormClosed += (a, b) => OrientFix.Switched -= fixSwitched;
            canvas.ShowAi = S.AssistantOverlay;
            y += 30;
            aiPanel.SetBounds(0, y, 268, 40); aiPanel.BackColor = Theme.VPanel; aiPanel.Off = !S.AssistantOn; stack.Controls.Add(aiPanel);
            aiTop = y; y += 40 + 8; aiBelow = new List<Control>();
            int firstBelow = stack.Controls.Count;
            aiToggle.Changed += () => { Hataba.Set(aiToggle.Checked); aiPanel.Off = !S.AssistantOn; if (S.AssistantOn) Analyze(); else { canvas.Ai = null; canvas.Invalidate(); } LayoutAi(); };
            aiPanel.Judged += (f, right) => JudgeFinding(f, right);
            aiPanel.ApplyTurn += () => AiTurn();
            aiPanel.LabelTeeth += () => LabelTooth();
            aiPanel.LabelMain += () => LabelAs(aiReport != null ? aiReport.MainTooth : 0);

            put(caps("X-RAY INFO"), 22);
            foreach (var l in new[] { lSize, lMm, lPix }) { l.BackColor = Theme.VPanel; l.ForeColor = l == lSize ? Theme.VText : Theme.VDim; }
            put(lSize, 24); put(lMm, 22); put(lPix, 48);
            for (int i = firstBelow; i < stack.Controls.Count; i++) aiBelow.Add(stack.Controls[i]);
            aiStackEnd = y;
            canvas.PointerAt += (px, py) => ShowPixel(px, py);
            canvas.MenuAt += pt => ViewerMenu(canvas, pt);
            Action onSensor = () => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => { sensorPill.Set(SensorStatus.Dot, SensorStatus.Text); })); } catch { } };
            SensorStatus.Changed += onSensor;
            FormClosed += (a, b) => SensorStatus.Changed -= onSensor;
            turnTimer.Tick += (a, b) => TurnLearnNow();
            FormClosing += (a, b) => { if (turnImg != null) TurnLearnNow(); };
            // Hataba stands in the corner of the X-ray
            try
            {
                vbuddy = Hataba.Attach(this, "viewer", () => RectangleToClient(canvas.RectangleToScreen(canvas.ClientRectangle)));
                if (vbuddy != null) vbuddy.Avoid = () => RectangleToClient(canvas.RectangleToScreen(canvas.ImageBounds));
                vbuddy.WhatNow = HatabaSummary;
                vbuddy.DroppedAt = at => { BeginInvoke((Action)(() => HatabaDropped(at))); return true; };
                canvas.MouseDown += (a1, b1) => vbuddy.Hush();          // you're working on the X-ray: his bubble gets out of the way
                canvas.MouseWheel += (a1, b1) => vbuddy.Hush();
                vbuddy.Context = () => new HatabaContext
                {
                    Patient = img != null ? Store.GetPatient(img.PatientId) : null, Image = img, Gray = src, Report = aiReport,
                    PatientXrays = img != null && img.PatientId != "" ? Store.ImagesOf(img.PatientId).Count : 0,
                    Judge = (f, right) => { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => JudgeFinding(f, right))); },
                    Reread = () => BeginInvoke((Action)Analyze),
                    Working = teeth => (string)Invoke((Func<string>)(() => ViewerWorking(teeth))),
                    Label = teeth => BeginInvoke((Action)(() =>
                    {
                        if (img == null) return;
                        // told the tooth: label it and turn it the right way for that tooth (never undoing his own turn)
                        var turned = Session.FixWithTooth(img, src, teeth);
                        if (Session.Recent(img)) Session.Working(img.PatientId, teeth);
                        SaveNow(); Render(!string.IsNullOrEmpty(turned) ? false : true);
                        if (turned != "" && Hataba.On) Hataba.Say("Labelled " + teeth + " and " + turned + " it for that tooth. Ctrl+Z puts it back.", HatabaMood.Happy, 6, this);
                        var x = img; var g = src;
                        System.Threading.Tasks.Task.Run(() => { try { Assistant.Learn(x, g, true); } catch { } }).ContinueWith(_ => { try { BeginInvoke((Action)Analyze); } catch { } });
                    })),
                };
                vbuddy.TeachSide = (j, sd) => { if (img != null && src != null) { Assistant.Teach(img, src, j, sd); Analyze(); } };
            }
            catch (Exception hx) { Log.Write("Hataba could not join the viewer", hx); }
            Action onSwitch = () => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => { aiToggle.Checked = Hataba.On; })); } catch { } };
            Hataba.Switched += onSwitch;
            FormClosed += (a, b) => Hataba.Switched -= onSwitch;
            sensorPill.Set(SensorStatus.Dot, SensorStatus.Text);
            canvas.DensityBox = (x0, y0, x1, y1) => { if (src == null) return ""; int c; return Density.Box(src, x0, y0, x1, y1, out c); };
            styleSeg.Changed += () => { if (loading || img == null || styleSeg.Index < 0) return; SetLook(styleSeg.Index, false); };
            sharpSeg.Changed += () => { if (loading || img == null) return; img.Sharpen = sharpSeg.Index; Changed(true); };

            // export
            // one tidy row of icon buttons (the name and shortcut show when you point at one)
            int exN = 0;
            Func<string, string, EventHandler, Pill> ex = (t, gl, h) => { var p = new Pill { Text = "", Glyph = gl, OnDark = true, Height = 40, Width = 48, Margin = new Padding(0, 0, exN++ < 4 ? 7 : 0, 0) }; tips.SetToolTip(p, t); if (h != null) p.Click += h; return p; };
            var r5 = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, BackColor = Theme.VPanel, Padding = new Padding(0, 12, 0, 0), WrapContents = false };
            r5.Controls.Add(ex("Copy (Ctrl+C)", "", (a, b) => CopyPic()));
            r5.Controls.Add(ex("Print (Ctrl+P)", "", (a, b) => PrintIt()));
            r5.Controls.Add(ex("Export (Ctrl+S)", "", (a, b) => SaveAs()));
            r5.Controls.Add(ex("Send to phone (P)", "\uE8EA", (a, b) => ToPhone()));
            r5.Controls.Add(ex("Compare (B)", "\uE8A9", (a, b) => CompareIt()));
            var more = new Pill { Text = "More", OnDark = true, Width = 0, Visible = false };
            var moreMenu = new ContextMenuStrip();
            moreMenu.Items.Add("Send on WhatsApp…   (Shift+P)", null, (a, b) => ToWhatsApp());
            moreMenu.Items.Add("Use this turn for all X-rays of this arch", null, (a, b) => UseForArch());
            moreMenu.Items.Add("Make the current style the default for all X-rays", null, (a, b) => { if (img == null) return; S.DefaultStyle = ImageOps.StyleOf(img); Settings.DefaultStyleNow = S.DefaultStyle; S.Save(); MessageBox.Show(this, Enhance.StyleNames[S.DefaultStyle] + " is now the style every X-ray opens with.", "Style"); });
            moreMenu.Items.Add("Save Hataba's lessons (your drawings) for training…", null, (a, b) => SaveLessons());
            moreMenu.Items.Add("Hataba's X-ray book…", null, (a, b) => HatabaBook.Open(null, this));
            moreMenu.Items.Add("Show original file in folder", null, (a, b) => { if (img != null) try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + img.FullPath + "\""); } catch { } });
            more.Click += (a, b) => moreMenu.Show(more, 0, more.Height);
            r5.Controls.Add(more);
            panel.Controls.Add(r5);           // always visible at the bottom, like Victor Ray
            if (nh > 0)
            {
                r5.Height = 54;
                var exNames = new Panel { Dock = DockStyle.Bottom, Height = 15, BackColor = Theme.VPanel };
                var en = new[] { "Copy", "Print", "Export", "Phone", "Compare" };
                for (int i = 0; i < en.Length; i++) exNames.Controls.Add(new Label { Text = en[i], AutoSize = false, Size = new Size(54, 15), Location = new Point(i * 55 - 3, 0), Font = Theme.F("Segoe UI", 7.5f), ForeColor = Theme.VDim, BackColor = Theme.VPanel, TextAlign = ContentAlignment.MiddleCenter });
                panel.Controls.Add(exNames);  // added last, so it sits under the row of buttons
            }
            y += 8;
            stack.Height = y;

            // ---------------------------------------------------------- right strip and centre
            var right = new Panel { Dock = DockStyle.Right, Width = 150, BackColor = Theme.VBack, Padding = new Padding(10, 0, 0, 0) };
            strip.BackColor = Theme.VBack; Theme.DarkBars(strip, true);
            right.Controls.Add(strip);
            var centre = new Panel { Dock = DockStyle.Fill, BackColor = Theme.VBack, Padding = new Padding(12, 0, 0, 0) };
            centre.Controls.Add(canvas); centre.Controls.Add(info); BuildAskBar(); centre.Controls.Add(askBar);

            // the thumbnails always stay in view on the right (the doctor asked for them not to hide)
            Controls.Add(centre); Controls.Add(right); Controls.Add(panel);

            foreach (var sl in new[] { sBright, sContrast, sGamma })
                sl.ValueChanged += () => { if (loading || img == null) return; img.Brightness = sBright.Value; img.Contrast = sContrast.Value; img.Gamma = sGamma.Value; Changed(false); };
            renderTimer.Tick += (a, b) => { renderTimer.Stop(); Render(true); };
            saveTimer.Tick += (a, b) => { saveTimer.Stop(); SaveNow(); };
            canvas.CalibrationLine += Calibrated;
            canvas.AllowDrop = true;
            canvas.DragEnter += (a, b) => { var id = ThumbCtl.DraggedId(b.Data); b.Effect = id != "" && img != null && id != img.Id ? DragDropEffects.Copy : DragDropEffects.None; };
            canvas.DragDrop += (a, b) => CompareDrop(ThumbCtl.DraggedId(b.Data));
            canvas.ZoomChanged += () => { lZoom.Text = Math.Round(canvas.Zoom * 100) + "%"; };
            canvas.MarksChanged += () => { if (img == null) return; img.Marks = canvas.Marks.ToList(); saveTimer.Stop(); saveTimer.Start(); };
            canvas.Adjust += (dx, dy) =>
            {
                if (img == null) return;
                loading = true;
                sContrast.Value = sContrast.Value + dx / 2;
                sBright.Value = sBright.Value - dy / 2;
                loading = false;
                img.Brightness = sBright.Value; img.Contrast = sContrast.Value;
                Changed(false);
            };
            canvas.AskText += now => Ask.Text(this, "Text", "Text to put on the X-ray:", now);
            canvas.TeachLabel += () =>
            {
                string lab = Ask.Choice(this, "Teach Hataba", "What did you draw around?", Lessons.Names);
                if (lab == "Other…") lab = Ask.Text(this, "Teach Hataba", "What is it? (one or two words)", "");
                if (!string.IsNullOrWhiteSpace(lab)) info.Text = "Hataba learned \u201c" + lab.Trim() + "\u201d from your drawing. He studies it next time you train him (More → Save Hataba's lessons). Ctrl+Z removes it.";
                return lab;
            };
            FormClosing += (a, b) => { if (saveTimer.Enabled) { saveTimer.Stop(); SaveNow(); } };
        }

        PointF Mid() { return new PointF(canvas.Width / 2f, canvas.Height / 2f); }

        ToolBtn Tb(string text, Tool tool, string tip, int width)
        {
            var b = new ToolBtn(text, tip, tips, (a, e) => SetTool(canvas.Mode == tool ? Tool.Pan : tool), width);
            toolButtons[tool] = b;
            return b;
        }

        void SaveNow()
        {
            if (img == null) return;
            try
            {
                Store.Update(img);
                if (saveHint != null) { saveHint.Text = "✓ Saved"; saveHint.ForeColor = Theme.VText; hintTimer.Stop(); hintTimer.Start(); }
            }
            catch (Exception ex) { Log.Write("Could not save X-ray changes", ex); info.Text = "Could not save: " + ex.Message; }
        }

        public string ShownId { get { return img == null ? null : img.Id; } }

        /// <summary>From Compare (↗ under an X-ray): show that X-ray here.</summary>
        public void ShowById(string id)
        {
            if (string.IsNullOrEmpty(id) || IsDisposed) return;
            int i = list == null ? -1 : list.FindIndex(x => x.Id == id);
            if (i >= 0) { index = i; LoadImage(); }
            else
            {
                var x = Store.GetImage(id); if (x == null) return;
                var l = Store.ImagesOf(x.PatientId); int k = l.FindIndex(q => q.Id == id); if (k < 0) return;
                Show(l, k);
            }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        public void Show(List<XImage> images, int at)
        {
            list = images; index = Math.Max(0, Math.Min(at, images.Count - 1));
            FillStrip();
            LoadImage();
        }

        /// <summary>The default style changed in Settings: show the X-ray again with it.</summary>
        public void Restyle() { if (img != null && img.Style < 0) { LoadSliders(); Render(true); } }

        /// <summary>Called when the list changes (new X-ray, label…): keeps showing the same image if it's still there.</summary>
        public void Refresh(List<XImage> images)
        {
            if (saveTimer.Enabled || renderTimer.Enabled) return;     // our own change is about to be saved; don't reload over it
            string id = ShownId;
            bool sameList = list != null && list.Count == images.Count && list.Select(x => x.Id).SequenceEqual(images.Select(x => x.Id));
            list = images;
            int i = id == null ? -1 : list.FindIndex(x => x.Id == id);
            if (i >= 0)
            {
                index = i;
                var fresh = list[i];
                bool redraw = img == null || fresh.Rotation != img.Rotation || fresh.FlipH != img.FlipH || ImageOps.StyleOf(fresh) != ImageOps.StyleOf(img);
                img = fresh;
                canvas.Marks = (img.Marks ?? new List<Mark>()).ToList();
                if (redraw) Render(true); else { UpdateInfo(); canvas.Invalidate(); }
            }
            if (!sameList) FillStrip(); else foreach (ThumbCtl t in strip.Controls.OfType<ThumbCtl>()) { var f = list.FirstOrDefault(x => x.Id == t.Img.Id); if (f != null) { t.Img = f; t.Invalidate(); } }
        }

        void FillStrip()
        {
            strip.SuspendLayout();
            foreach (Control c in strip.Controls.Cast<Control>().ToList()) c.Dispose();
            strip.Controls.Clear();
            if (list != null)
                for (int i = 0; i < list.Count; i++)
                {
                    var t = new ThumbCtl(list[i]) { Size = new Size(112, 140), Margin = new Padding(0, 0, 0, 10), Newest = i == index, Dark = true, Draggable = true };
                    // the date above the first X-ray of each day (the pictures only say the time)
                    if (i == 0 || list[i].TakenAt.Date != list[i - 1].TakenAt.Date)
                    {
                        t.Day = list[i].TakenAt == DateTime.MinValue ? "No date" : list[i].TakenAt.ToString("d MMM yyyy");
                        t.DayRoom = Theme.Small.Height + 8; t.Height += t.DayRoom;
                    }
                    t.Click += (a, b) =>
                    {
                        var id = ((ThumbCtl)a).Img.Id;
                        int k = list.FindIndex(x => x.Id == id);
                        if (k < 0 || k == index) return;
                        index = k; LoadImage();
                    };
                    t.MouseUp += (s2, e2) =>
                    {
                        if (e2.Button != MouseButtons.Right) return;
                        var tc = (ThumbCtl)s2; int ix = list.FindIndex(q => q.Id == tc.Img.Id);
                        if (ix >= 0 && ix != index) { index = ix; LoadImage(); }
                        ViewerMenu(tc, e2.Location);
                    };
                    strip.Controls.Add(t);
                }
            strip.ResumeLayout();
            MarkStrip();
        }

        void MarkStrip()
        {
            foreach (ThumbCtl t in strip.Controls.OfType<ThumbCtl>())
            {
                bool on = img != null && t.Img.Id == img.Id;
                if (t.Newest != on) { t.Newest = on; t.Invalidate(); }
                if (on) strip.ScrollControlIntoView(t);
            }
        }

        void Step(int d)
        {
            if (list == null || list.Count == 0) return;
            int n = index + d;
            if (n < 0 || n >= list.Count) return;
            index = n; LoadImage();
        }

        // Opening an X-ray (reading the file from KP's folder, Hataba's brain and the Natural look's filter) used to run on the
        // window's thread and froze the viewer for a second or more on the clinic PC. Now it runs in the background; the window
        // shows "Opening…" and stays free. Only the newest request counts, so paging quickly through X-rays never piles up.
        int loadRun;
        void LoadImage()
        {
            if (list == null || list.Count == 0) return;
            if (saveTimer.Enabled) { saveTimer.Stop(); SaveNow(); }
            if (canvas.Mode == Tool.Poly) canvas.FinishPoly();
            if (turnImg != null && turnImg != list[index]) TurnLearnNow();
            img = list[index];
            canvas.Marks = (img.Marks ?? new List<Mark>()).ToList();
            var x = img; int run = ++loadRun;
            ++aiRun;                                   // a reading of the previous X-ray no longer applies
            src = null; canvas.Ai = null; aiReport = null;
            checkNote = "";
            LoadSliders();
            MarkStrip();
            UseWaitCursor = true;
            info.Text = "Opening the X-ray…";
            string key = RenderKey(x);
            System.Threading.Tasks.Task.Run(() =>
            {
                GrayImage g = null; Bitmap bmp = null; Exception err = null;
                try
                {
                    g = ImageLoader.Load(x.FullPath);
                    if (run == loadRun) bmp = ImageOps.ToBitmap(ImageOps.Render(g, x), x.Filter);
                }
                catch (Exception ex) { err = ex; }
                try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => Loaded(x, run, key, g, bmp, err))); else if (bmp != null) bmp.Dispose(); }
                catch { if (bmp != null) bmp.Dispose(); }
            });
        }

        /// <summary>What the first picture of an X-ray depends on; if any of it changed while it was opening, it is drawn again.</summary>
        static string RenderKey(XImage x)
        {
            return string.Join("|", x.Rotation, x.FlipH, ImageOps.StyleOf(x), x.Brightness, x.Contrast, x.Gamma, x.Invert, x.Sharpen, x.Filter);
        }

        void Loaded(XImage x, int run, string key, GrayImage g, Bitmap bmp, Exception err)
        {
            // the list can be refreshed while it opens (a new X-ray, a label): same X-ray, newer copy of its details
            if (IsDisposed || run != loadRun || img == null || img.Id != x.Id) { if (bmp != null) bmp.Dispose(); return; }
            x = img;
            UseWaitCursor = false;
            if (err != null || g == null)
            {
                if (bmp != null) bmp.Dispose();
                src = null; canvas.SetImage(null, false);
                info.Text = "Can't open this X-ray: " + (err != null ? err.Message : "no picture");
                if (err != null) Log.Write("Can't open " + x.FullPath, err); else Log.Write("Can't open " + x.FullPath);
                return;
            }
            src = g;
            if (bmp != null && RenderKey(x) == key)
            {
                canvas.SrcW = src.W; canvas.SrcH = src.H; canvas.Rotation = x.Rotation; canvas.Flip = x.FlipH;
                canvas.MmPerPixel = S.MmPerPixel > 0 ? S.MmPerPixel : x.MmPerPixel;
                canvas.SetImage(bmp, false);
                bInvert.Checked = x.Invert; bInvert.Invalidate();
                lZoom.Text = Math.Round(canvas.Zoom * 100) + "%";
                UpdateInfo();
            }
            else { if (bmp != null) bmp.Dispose(); Render(false); }
            var fix = OrientFix.Pending(img);
            if (fix != null) info.Text = "Hataba " + fix.What + ". Press Ctrl+Z to put it back. Ctrl+Shift+F stops him fixing X-rays.";
            ShowAsk();
            Analyze();
            CheckTurn();
        }

        /// <summary>The assistant reads the X-ray in the background (it never slows the viewer down).</summary>
        void Analyze()
        {
            var x = img; var g = src;
            if (x == null || g == null) return;
            int run = ++aiRun;
            double mm = S.MmPerPixel > 0 ? S.MmPerPixel : x.MmPerPixel;
            if (!S.AssistantOn)
            {
                // still learn from labelled X-rays, quietly
                System.Threading.Tasks.Task.Run(() => { try { Assistant.Learn(x, g); } catch { } });
                aiPanel.Off = true; LayoutAi(); return;
            }
            aiPanel.Busy = true; aiPanel.Off = false; LayoutAi();
            Hataba.Mood(HatabaMood.Think, this);
            System.Threading.Tasks.Task.Run(() =>
            {
                AiReport rep = null;
                try
                {
                    Assistant.Learn(x, g);
                    if (g.F != null) Assistant.NoteNoise(x.Id, Enhance.Noise(g.F, g.Mask, g.W, g.H));
                    rep = Assistant.Analyze(x, g, mm);
                }
                catch (Exception ex) { Log.Write("Assistant failed on " + x.Id, ex); }
                try
                {
                    if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() =>
                    {
                        if (run != aiRun || img != x) return;
                        aiReport = rep; aiPanel.Busy = false; aiPanel.Report = rep;
                        canvas.Ai = rep; canvas.Invalidate(); LayoutAi();
                        HatabaMood mood; string said = HatabaSays(rep, out mood);
                        mood = HatabaBrain.Reaction(rep);
                        Hataba.Mood(mood == HatabaMood.Sweat || mood == HatabaMood.Shock || mood == HatabaMood.Alert ? HatabaMood.Alert : HatabaMood.Idle, this);
                        if (said != null) Hataba.Say(said, mood, 10, this, "findings");
                        if (rep != null && rep.MainTooth == 0 && rep.Tooth != "") { int mt; if (int.TryParse(rep.Tooth.Split(' ')[0], out mt)) rep.MainTooth = mt; }
                        if (string.IsNullOrEmpty(x.Teeth) && (rep == null || rep.Trained == null || rep.Trained.Fdi == 0)) LocateOnline(x, g, run);   // his own brain unsure: ask online      // not labelled yet: check with the online brain
                        else if (vbuddy != null) vbuddy.React(mood);
                    }));
                }
                catch { }
            });
        }

        /// <summary>✓ / ✗ on something the assistant found (from the panel or from chatting with Hataba).</summary>
        void JudgeFinding(AiFinding f, bool right)
        {
            if (f == null) return;
            Assistant.Feedback(f, right);
            Findings.Judge(f, right);
            if (vbuddy != null) { if (right) { vbuddy.StartScene("love"); HatabaSound.Mood(HatabaMood.Love); } else vbuddy.Sad(); }
            if (f.Kind == "model" && img != null)
            {
                // ✓: his box becomes one of your lessons (shown as your outline); ✗: he's a bit stricter about that finding
                if (right) { canvas.Marks.Add(Findings.AsLesson(f)); img.Marks = canvas.Marks.ToList(); saveTimer.Stop(); saveTimer.Start(); }
                if (aiReport != null) aiReport.Findings.Remove(f);
                canvas.Invalidate(); LayoutAi();
                info.Text = right ? "Thanks — that box is now one of his lessons (" + f.Label + "). Ctrl+Z removes it." : "Thanks — he'll be stricter about " + f.Label.ToLowerInvariant() + ".";
                return;
            }
            info.Text = right ? "Thanks — the assistant will keep doing that." : "Thanks — the assistant will learn from that.";
            if (!right && f.Kind != "endo" && aiReport != null) { aiReport.Findings.Remove(f); canvas.Invalidate(); LayoutAi(); }
        }

        /// <summary>Labels this X-ray with one tooth (from Hataba's ✓) and teaches him.</summary>
        void LabelAs(int fdi)
        {
            if (img == null || fdi <= 0) return;
            var t = fdi.ToString(); if (aiReport != null && aiReport.Online != null && aiReport.Online.Teeth.Contains(t)) t = aiReport.Online.Teeth;
            img.Teeth = t; SaveNow(); Render(true);
            var x = img; var g = src;
            System.Threading.Tasks.Task.Run(() => { try { Assistant.Learn(x, g, true); } catch { } });
            info.Text = "Labelled " + t + " — Hataba learned from it.";
            if (vbuddy != null) vbuddy.StartScene("love");
        }

        /// <summary>Asks the online brain where this X-ray is (once per X-ray; remembered).</summary>
        void LocateOnline(XImage x, GrayImage g, int run)
        {
            if (!OnlineBrain.Ready || !S.OnlineLocate || x == null || g == null) return;
            OnlineBrain.Place cached; lock (placeCache) placeCache.TryGetValue(x.Id + "|" + x.Rotation + x.FlipH, out cached);
            if (cached == null) cached = Assistant.PlaceOf(x.Id + "|" + x.Rotation + x.FlipH);          // another PC already asked
            Bitmap pic = null;
            if (cached == null) try { pic = ImageOps.ToBitmap(ImageOps.Render(g, x)); } catch { return; }
            System.Threading.Tasks.Task.Run(() =>
            {
                var p = cached ?? OnlineBrain.Locate(pic);
                if (pic != null) pic.Dispose();
                if (p.Error == null) { lock (placeCache) placeCache[x.Id + "|" + x.Rotation + x.FlipH] = p; if (cached == null) Assistant.RememberPlace(x.Id + "|" + x.Rotation + x.FlipH, p); }
                try
                {
                    if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() =>
                    {
                        if (run != aiRun || img != x || aiReport == null) return;
                        aiReport.Online = p;
                        if (p.Error != null) { Log.Write("Online locate: " + p.Error); return; }
                        if (p.Jaw != "" && p.Sure >= 0.4) { aiReport.Jaw = p.Jaw; aiReport.JawSure = p.Sure; }
                        if (p.Side != "" && p.Sure >= 0.4) { aiReport.Side = p.Side; aiReport.SideSure = p.Sure; }
                        if (p.Main > 0) aiReport.MainTooth = p.Main;
                        aiPanel.Report = aiReport; aiPanel.Invalidate(); LayoutAi();
                        string where = ((p.Jaw + " " + p.Side).Trim().ToLower() + (p.Main > 0 ? ", tooth " + p.Main : "")).Trim(' ', ',');
                        if (where == "" && p.Turn == 0) { if (Hataba.On) Hataba.Say("My online brain isn't sure where this X-ray is. Label it and I'll learn it.", HatabaMood.Think, 8, this, "online"); return; }
                        string say = where == "" ? "My online brain isn't sure of the tooth." : "My online brain says: " + where + (p.Why != "" ? " — " + p.Why.TrimEnd('.') : "") + ".";
                        if (p.Turn != 0) say += " It also thinks the X-ray should be turned " + p.Turn + "° clockwise.";
                        if (p.Mirrored) say += " It may be mirrored (H).";
                        say += " Press ✓ if right, ✗ if wrong — either way I learn.";
                        if (Hataba.On) Hataba.Say(say, HatabaMood.Think, 12, this, "online");
                    }));
                }
                catch { }
            });
        }
        static readonly Dictionary<string, OnlineBrain.Place> placeCache = new Dictionary<string, OnlineBrain.Place>();

        /// <summary>What Hataba says about this X-ray (null: nothing worth saying out loud).</summary>
        static string HatabaSays(AiReport r, out HatabaMood mood)
        {
            mood = HatabaMood.Happy;
            if (r == null) { mood = HatabaMood.Idle; return null; }
            var parts = new List<string>();
            if (r.Tooth != "") parts.Add("This looks like " + (r.Jaw + " " + r.Side).Trim().ToLower() + ", tooth " + r.Tooth + " — " + string.Join(", ", r.Reasons.Take(2)) + ".");
            else if (r.Jaw != "") parts.Add("This looks like the " + (r.Jaw + " " + r.Side).Trim().ToLower() + ".");
            var endo = r.Findings.Where(f => f.Kind == "endo").ToList();
            int good = endo.Count(f => f.HasApex && f.Gap >= 0.3 && f.Gap <= Assistant.Mem.ShortMm);
            var shortOnes = endo.Where(f => f.HasApex && f.Gap > Assistant.Mem.ShortMm).ToList();
            int atApex = endo.Count(f => f.HasApex && f.Gap < 0.3);
            if (good > 0) parts.Add(good == 1 ? "The root filling has a good length." : good + " root fillings have a good length.");
            foreach (var f in shortOnes) parts.Add("One root filling looks short — about " + f.Gap.ToString("0.0") + " mm from the apex.");
            if (atApex > 0) parts.Add(atApex == 1 ? "One filling reaches the apex — check it isn't over-filled." : atApex + " fillings reach the apex — check for over-filling.");
            int les = r.Findings.Count(f => f.Kind == "lesion");
            if (les > 0) parts.Add(les == 1 ? "I see a dark area at a root tip — could be a lesion or cyst. Have a look at the pink circle." : "I see " + les + " dark areas at root tips — have a look at the pink circles.");
            int vo = r.Findings.Count(f => f.Kind == "void"), oh = r.Findings.Count(f => f.Kind == "overhang");
            if (vo > 0) parts.Add(vo == 1 ? "There may be a void in a filling (yellow circle)." : vo + " possible voids (yellow circles).");
            if (oh > 0) parts.Add(oh == 1 ? "Possible overhang at a margin (orange circle)." : oh + " possible overhangs (orange circles).");
            var seen = r.Findings.Where(f => f.Kind == "model").ToList();
            if (seen.Count > 0) parts.Add("My trained eye boxed " + string.Join(", ", seen.GroupBy(f => f.Label).Select(gq => (gq.Count() > 1 ? gq.Count() + "× " : "") + gq.Key.ToLowerInvariant())) + ". 📖 on the left says what my book warns about.");
            if (r.Level == "Tricky") parts.Insert(0, Hataba.Pick("Phew, a tricky one!", "Ooh, this one's hard.", "Tough X-ray!") + " (" + string.Join(", ", r.Why.Distinct().Take(3)) + ")");
            if (shortOnes.Count > 0 || les > 0) mood = HatabaMood.Alert;
            if (parts.Count == 0) return null;
            parts.Add("(✓/✗ on the left teaches me.)");
            return string.Join(" ", parts);
        }

        // ---------------------------------------------------------- Hataba dropped on the X-ray: what he can honestly do at that spot
        void HatabaDropped(Point at)
        {
            if (img == null || src == null || vbuddy == null) return;
            double sx, sy;
            if (!canvas.SrcAtScreen(at, out sx, out sy)) return;
            var m = new ContextMenuStrip { Font = Theme.UiFont, ShowImageMargin = false };
            m.Items.Add("What's here?", null, (a, b) => vbuddy.Speak(WhatsHere(sx, sy), HatabaMood.Think, 16));
            m.Items.Add("Measure from here", null, (a, b) =>
            {
                SetTool(Tool.Line); canvas.StartLineAt(at);
                vbuddy.Speak("Click where the line should end. " + (canvas.MmPerPixel > 0 ? "I'll show it in mm." : "Calibrate once for mm (the ruler tool)."), HatabaMood.Think, 6);
            });
            m.Items.Add("Earlier X-rays of this tooth", null, (a, b) => EarlierOfTooth());
            m.Items.Add("My X-ray book 📖", null, (a, b) => HatabaBook.Open());
            m.Show(canvas, canvas.PointToClient(at));
        }

        string WhatsHere(double sx, double sy)
        {
            double mmpp = canvas.MmPerPixel;
            double half = mmpp > 0 ? Math.Max(6, 1.5 / mmpp) : 20, near = mmpp > 0 ? 3 / mmpp : 60;
            var parts = new List<string>();
            try
            {
                int c; string d = Density.Box(src, sx - half, sy - half, sx + half, sy + half, out c);
                if (!string.IsNullOrEmpty(d)) parts.Add("This spot: " + d + ".");
            }
            catch (Exception ex) { Log.Write("Hataba: density at spot", ex); }
            var mine = new List<string>();
            if (aiReport != null)
                foreach (var f in aiReport.Findings)
                {
                    double dist = double.MaxValue;
                    Func<PointF, double> D = q => q.IsEmpty ? double.MaxValue : Math.Sqrt((q.X - sx) * (q.X - sx) + (q.Y - sy) * (q.Y - sy));
                    if (!f.Box.IsEmpty) { var r = f.Box; r.Inflate((float)near / 2, (float)near / 2); if (r.Contains((float)sx, (float)sy)) dist = 0; }
                    if (f.Radius > 0) dist = Math.Min(dist, Math.Max(0, D(f.Center) - f.Radius));
                    dist = Math.Min(dist, Math.Min(D(f.Tip), Math.Min(D(f.Crown), f.HasApex ? D(f.Apex) : double.MaxValue)));
                    if (dist <= near) mine.Add((f.Text ?? f.Label ?? "").Trim() + (string.IsNullOrEmpty(f.Note) ? "" : " — " + f.Note.Trim()));
                }
            mine = mine.Where(t => t != "").Distinct().Take(3).ToList();
            if (mine.Count > 0) parts.Add("Near here I marked: " + string.Join("; ", mine) + ".");
            else parts.Add(aiReport == null ? "I haven't read this X-ray yet." : "I didn't mark anything right here.");
            if (!string.IsNullOrEmpty(img.Teeth)) parts.Add("This X-ray is labelled " + img.Teeth + ".");
            parts.Add("I can't diagnose a single spot — that's your call. I can measure from here or show earlier X-rays of this tooth.");
            return string.Join(" ", parts);
        }

        void EarlierOfTooth()
        {
            if (string.IsNullOrEmpty(img.PatientId)) { vbuddy.Speak("File this X-ray to a patient first, then I can find the earlier ones.", HatabaMood.Think, 6); return; }
            var mine = ElhattabXRay.Teeth.Parse(img.Teeth);
            if (mine.Count == 0) { vbuddy.Speak("Label which tooth this is first (the tooth button), then I can find its earlier X-rays.", HatabaMood.Think, 6); return; }
            var cur = img;
            System.Threading.Tasks.Task.Run(() =>
            {
                List<string> ids = null;
                try
                {
                    ids = Store.ImagesOf(cur.PatientId).Where(q => q.Id != cur.Id && !q.Hidden && q.TakenAt < cur.TakenAt && ElhattabXRay.Teeth.Parse(q.Teeth).Intersect(mine).Any())
                        .OrderByDescending(q => q.TakenAt).Take(3).Select(q => q.Id).ToList();
                }
                catch (Exception ex) { Log.Write("Hataba: earlier X-rays", ex); }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed || img != cur) return;
                        if (ids == null || ids.Count == 0) { vbuddy.Speak("No earlier X-rays of " + cur.Teeth + " for this patient.", HatabaMood.Think, 6); return; }
                        if (compare != null && !compare.IsDisposed) compare.Close();
                        compare = new CompareForm(img, src, ids) { OpenInViewer = ShowById }; compare.Show(this);
                    }));
                }
                catch { }
            });
        }

        string HatabaSummary()
        {
            if (!Hataba.On) return null;
            if (aiReport == null) return "Still reading this X-ray…";
            HatabaMood m; return HatabaSays(aiReport, out m) ?? "Nothing worrying that I can see on this one. You're the doctor, though — have a look too!";
        }

        /// <summary>Shows or hides the D1–D5 colour key, moving everything under it so no empty gap is left.</summary>
        void ShowLegend(bool on)
        {
            if (legend == null || legend.Visible == on || legend.Parent == null) return;
            int dy = (on ? 1 : -1) * (legend.Height + (int)Math.Round(legend.Height * 0.2));
            foreach (Control c in legend.Parent.Controls) if (c != legend && c.Top >= legend.Top) c.Top += dy;
            legend.Parent.Height += dy;
            legend.Visible = on;
            var sc = legend.Parent.Parent as DarkScroller; if (sc != null) sc.PerformLayout();
        }

        void LayoutAi()
        {
            if (aiBelow == null) return;
            float k = aiPanel.Width / 268f;
            int h = (int)Math.Round(aiPanel.Needed() * k);
            int want = aiPanel.Top + h + (int)Math.Round(8 * k);
            int dy = want - aiBelow.Select(c => c.Top).DefaultIfEmpty(want).Min();
            aiPanel.Height = h; aiPanel.Invalidate();
            if (dy != 0)
            {
                // keep the gap from the box to the next heading
                foreach (var c in aiBelow) c.Top += dy;
                aiPanel.Parent.Height += dy;
                var sc = aiPanel.Parent.Parent as DarkScroller; if (sc != null) sc.PerformLayout();
            }
        }

        void AiTurn()
        {
            if (img == null || aiReport == null || aiReport.Jaw == "" || src == null) return;
            string pseudo = aiReport.Jaw == "Upper" ? (aiReport.Side == "Left" ? "26" : "16") : (aiReport.Side == "Left" ? "36" : "46");
            string how; char c = CrownFinder.FindSide(src, out how);
            int rot;
            if (!CrownFinder.Rotation(pseudo, c, out rot) || !OrientFix.Upright(c, img.Rotation, rot)) { info.Text = "The assistant can't tell which way the crowns point on this X-ray."; return; }
            img.Rotation = rot; img.FlipH = false; SaveNow(); Render(false); TurnTaught();
            info.Text = "Turned as " + (aiReport.Jaw + " " + aiReport.Side).Trim().ToLower() + ". Label the teeth to teach the assistant.";
        }

        void LoadSliders()
        {
            loading = true;
            sBright.SetQuiet(img.Brightness);
            sContrast.SetQuiet(img.Contrast);
            sGamma.SetQuiet(img.Gamma == 0 ? 100 : img.Gamma);
            sharpSeg.SetQuiet(Math.Max(0, Math.Min(3, img.Sharpen)));
            ShowLookButtons();
            ShowLegend(img.Filter == 3);
            loading = false;
        }

        void Render(bool keepView)
        {
            if (src == null || img == null) return;
            canvas.SrcW = src.W; canvas.SrcH = src.H; canvas.Rotation = img.Rotation; canvas.Flip = img.FlipH;
            canvas.MmPerPixel = S.MmPerPixel > 0 ? S.MmPerPixel : img.MmPerPixel;
            canvas.SetImage(ImageOps.ToBitmap(ImageOps.Render(src, img), img.Filter), keepView);
            ShowLookButtons();
            lZoom.Text = Math.Round(canvas.Zoom * 100) + "%";
            UpdateInfo();
        }

        public XImage CurrentImage { get { return img; } }

        /// <summary>Right-click on the X-ray (or the Menu key): everything for this X-ray in one place.</summary>
        void ViewerMenu(Control at, Point pt)
        {
            if (img == null) return;
            var m = new ContextMenuStrip();
            Action<string, Action> add = (t, a) => m.Items.Add(t, null, (s, e) => a());
            add("Which teeth…   (T)", LabelTooth);
            add("Note…   (N)", EditNote);
            add("Date taken…", () => { var t = Ask.Taken(this, img); if (t != null) { Store.SetTaken(img, t.Value); UpdateInfo(); } });
            int tx = at == canvas ? canvas.TextAt(pt) : -1;
            if (tx >= 0) add("Change this text…", () => canvas.EditText(tx));
            m.Items.Add(new ToolStripSeparator());
            add("Turn right   (R)", () => Turn(90));
            add("Turn left   (Shift+R)", () => Turn(-90));
            add("Mirror   (H)", () => { img.FlipH = !img.FlipH; Changed(true); TurnTaught(); });
            add("Compare   (B)", CompareIt);
            var st = new ToolStripMenuItem("Style");
            string[] lookKeys = { "5", "E", "I", "C" };
            int lookNow = Looks.Of(img);
            for (int i = 0; i < 4; i++) { int k = i; st.DropDownItems.Add(new ToolStripMenuItem(Looks.Names[i] + "   (" + lookKeys[i] + ")", null, (s, e) => SetLook(k, false)) { Checked = lookNow == i }); }
            st.DropDownItems.Add(new ToolStripSeparator());
            FillMoreStyles(st.DropDownItems);
            m.Items.Add(st);
            var sh = new ToolStripMenuItem("Sharpen   (S)");
            for (int i = 0; i < 4; i++) { int k = i; sh.DropDownItems.Add(new ToolStripMenuItem(i == 0 ? "Off" : i.ToString(), null, (s, e) => { img.Sharpen = k; LoadSliders(); Changed(true); }) { Checked = img.Sharpen == i }); }
            m.Items.Add(sh);
            var ldm = new ToolStripMenuItem("Low dose   (O)");
            bool ldOn = LowDose.Use(img);
            ldm.DropDownItems.Add(new ToolStripMenuItem("Clean the grain on this X-ray", null, (s, e) => { img.LowDose = LowDose.On; Changed(true); }) { Checked = img.LowDose == LowDose.On });
            ldm.DropDownItems.Add(new ToolStripMenuItem("Don't clean this X-ray", null, (s, e) => { img.LowDose = LowDose.Off; Changed(true); }) { Checked = img.LowDose == LowDose.Off });
            ldm.DropDownItems.Add(new ToolStripMenuItem("As in Settings (" + (ldOn ? "cleaned now" : "not cleaned now") + ")", null, (s, e) => { img.LowDose = LowDose.FollowSettings; Changed(true); }) { Checked = img.LowDose == LowDose.FollowSettings });
            ldm.DropDownItems.Add(new ToolStripSeparator());
            ldm.DropDownItems.Add(new ToolStripMenuItem("This quality is enough: make it my target", null, (s, e) => SetLowDoseTarget()) { Enabled = LowDose.ReadingOf(img).Ok });
            m.Items.Add(ldm);
            m.Items.Add(new ToolStripMenuItem("Bone density map D1–D5   (Shift+D)", null, (s, e) => SetFilter(3)) { Checked = img.Filter == 3 });
            m.Items.Add("Measure bone density (draw a box)   (D)", null, (s, e) => SetTool(Tool.Density));
            var pre = new ToolStripMenuItem("Presets");
            FillPresets(pre.DropDownItems);
            m.Items.Add(pre);
            m.Items.Add("Teach Hataba: draw around something   (G)", null, (s, e) => SetTool(Tool.Teach));
            add("Reset adjustments   (Backspace)", () => { img.Brightness = 0; img.Contrast = 0; img.Gamma = 100; LoadSliders(); Changed(true); });
            m.Items.Add(new ToolStripSeparator());
            add("Show on the Chairside screen   (U)", ToChairside);
            add("Chairside: back to the welcome   (W)", () => Chairside.Welcome());
            m.Items.Add(new ToolStripSeparator());
            add("Copy   (Ctrl+C)", CopyPic);
            add("Export…   (Ctrl+S)", SaveAs);
            add("Print…   (Ctrl+P)", PrintIt);
            add("To phone…   (P)", ToPhone);
            add("Send on WhatsApp…   (Shift+P)", ToWhatsApp);
            m.Items.Add(new ToolStripSeparator());
            add("Use this turn for all X-rays of this arch", UseForArch);
            add("Make this style the default", () => { S.DefaultStyle = ImageOps.StyleOf(img); Settings.DefaultStyleNow = S.DefaultStyle; S.Save(); });
            m.Items.Add(new ToolStripMenuItem("Show when and by whom it was taken on the X-ray", null, (s, e) => { S.HideTakenStamp = !S.HideTakenStamp; S.SaveSoon(); UpdateInfo(); }) { Checked = !S.HideTakenStamp });
            add("Show the file in its folder", () => { try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + img.FullPath + "\""); } catch { } });
            add("Remove this X-ray from the list…", RemoveThis);
            m.Items.Add(new ToolStripSeparator());
            add("Keyboard shortcuts   (F1)", () => Shortcuts.Show(this));
            m.Show(at, pt);
        }

        void Nudge(ref int field, int by, int min, int max)
        {
            field = Math.Max(min, Math.Min(max, field + by));
        }

        // ------------------------------------------------------------------ presets
        void FillPresets(ToolStripItemCollection items)
        {
            var list = S.Presets ?? new List<FilterPreset>();
            foreach (var p in list)
            {
                var pp = p;
                items.Add(new ToolStripMenuItem(p.Name, null, (s, e) => ApplyPreset(pp)) { Enabled = img != null });
            }
            if (list.Count == 0) items.Add(new ToolStripMenuItem("No presets yet") { Enabled = false });
            items.Add(new ToolStripSeparator());
            items.Add(new ToolStripMenuItem("Save this look as a preset…", null, (s, e) => SavePreset()) { Enabled = img != null });
            if (list.Count > 0)
            {
                var del = new ToolStripMenuItem("Delete a preset");
                foreach (var p in list) { var pp = p; del.DropDownItems.Add(p.Name, null, (s, e) => DeletePreset(pp)); }
                items.Add(del);
            }
        }

        void SavePreset()
        {
            if (img == null) return;
            string name = Ask.Text(this, "Save as preset", "Name for this look (e.g. Endo bright, Bitewing, Implant):", "");
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim(); if (name.Length > 40) name = name.Substring(0, 40);
            if (S.Presets == null) S.Presets = new List<FilterPreset>();
            var old = S.Presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (old != null && MessageBox.Show(this, "You already have a preset called \u201c" + old.Name + "\u201d. Replace it with this look?", "Presets", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            if (old != null) S.Presets.Remove(old);
            S.Presets.Add(FilterPreset.From(img, name));
            S.Save();
            info.Text = "Saved the preset \u201c" + name + "\u201d. Use it on any X-ray from Presets ▾ (under the sliders) or the right-click menu.";
        }

        void ApplyPreset(FilterPreset p)
        {
            if (img == null || p == null) return;
            p.ApplyTo(img);
            LoadSliders(); Changed(true);
            info.Text = "Used the preset \u201c" + p.Name + "\u201d. It's saved with this X-ray.";
        }

        void DeletePreset(FilterPreset p)
        {
            if (S.Presets == null || p == null) return;
            if (MessageBox.Show(this, "Delete the preset \u201c" + p.Name + "\u201d? X-rays that use it keep their look.", "Presets", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            S.Presets.Remove(p); S.Save();
            info.Text = "Deleted the preset \u201c" + p.Name + "\u201d.";
        }

        // ------------------------------------------------------------------ Hataba's lessons (drawings to train on)
        void SaveLessons()
        {
            if (saveTimer.Enabled) { saveTimer.Stop(); SaveNow(); }
            string folder = !string.IsNullOrEmpty(S.ColabDir) && Directory.Exists(S.ColabDir) ? S.ColabDir : null;
            if (folder == null) { var md = Brain.MyDrive(); if (md != null) folder = Path.Combine(md, "Hataba"); }
            if (folder == null)
                using (var fb = new FolderBrowserDialog { Description = "Where should Hataba's lessons go? (a Google Drive folder works best for Colab)" })
                { if (fb.ShowDialog(this) != DialogResult.OK) return; folder = fb.SelectedPath; }
            var dest = Path.Combine(folder, "lessons");
            info.Text = "Saving Hataba's lessons…";
            System.Threading.Tasks.Task.Run(() => { try { var k = Lessons.Export(dest); Findings.PutNotebook(folder); return k; } catch (Exception ex) { Log.Write("Could not save Hataba's lessons", ex); return -1; } })
                .ContinueWith(t => { try { BeginInvoke((Action)(() =>
                {
                    int n = t.Result;
                    if (n < 0) info.Text = "Could not save Hataba's lessons. The log has the reason.";
                    else if (n == 0) info.Text = "No lessons yet. Press G (or ✎ under MARK), draw around something on an X-ray and say what it is.";
                    else { info.Text = "Saved " + n + " X-ray(s) with lessons to " + dest + ". Open Hataba_Study in Google Colab (it's in " + folder + ") and press Run all: he studies them and his trained eye comes back by itself."; try { System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\""); } catch { } }
                })); } catch { } });
        }

        void SetFilter(int f)
        {
            if (img == null) return;
            img.Filter = img.Filter == f ? 0 : f;
            ShowLegend(img.Filter == 3);
            Changed(true);
        }

        /// <summary>One click on HD, Endo, Inverse or Color (or E, I, C, 5). Pressing Endo, Inverse or Color again goes back to HD.</summary>
        void SetLook(int look, bool toggle = true)
        {
            if (img == null) return;
            if (toggle) look = Looks.Toggled(img, look);
            Looks.Apply(img, look);
            Assistant.NoteStyle(img.Id, img.Style);
            ShowLegend(false);
            Changed(true);
            info.Text = Looks.Words[look];
        }

        /// <summary>Lights the look that's on now (none when it's an older style, the D1–D5 map or a mix).</summary>
        void ShowLookButtons()
        {
            if (img == null) return;
            styleSeg.SetQuiet(Looks.Of(img));
            int st = ImageOps.StyleOf(img);
            bMoreStyles.Selected = img.Filter != 3 && st != Settings.KpStyle && img.Filter == 0;
            bMoreStyles.Text = bMoreStyles.Selected ? Enhance.StyleNames[st] + " ▾" : "More styles ▾";
            bDmap.Selected = img.Filter == 3;
            bMoreStyles.Invalidate(); bDmap.Invalidate();
            bInvert.Checked = img.Invert; bInvert.Invalidate();
            bool ld = LowDose.Use(img); if (bLowDose.Checked != ld) { bLowDose.Checked = ld; bLowDose.Invalidate(); }
        }

        /// <summary>O or the ☢ button: the low-dose clean-up on or off for this X-ray (2.91).</summary>
        void ToggleLowDose()
        {
            if (img == null) return;
            if (!LowDose.ReadingOf(img).Ok) { info.Text = "Low dose works on the sensor's own 16-bit X-rays; this picture has no sensor grain to clean."; return; }
            img.LowDose = LowDose.Use(img) ? LowDose.Off : LowDose.On;
            Changed(true);
            info.Text = (img.LowDose == LowDose.On ? "Low dose on: the grain of the short exposure is cleaned, then the look is made. " : "Low dose off: shown as it came from the sensor. ") + LowDose.Words(img);
        }

        void SetLowDoseTarget()
        {
            if (img == null) return;
            if (!LowDose.SetTarget(img)) { info.Text = "This picture has no sensor reading to use as a target."; return; }
            Changed(true);
            info.Text = "Target set: X-rays are now compared with this one. Shorter timers that still reach it are enough; grainier ones are cleaned.";
        }

        /// <summary>Soft, Natural, Crisp and Original: the styles from before 2.84, kept one click away.</summary>
        void FillMoreStyles(ToolStripItemCollection items)
        {
            for (int i = 0; i < 4; i++)
            {
                int k = i;
                items.Add(new ToolStripMenuItem(Enhance.StyleNames[i] + "   (" + (i + 1) + ")", null, (s, e) => UseOldStyle(k))
                { Checked = img != null && img.Filter == 0 && ImageOps.StyleOf(img) == i });
            }
        }

        void UseOldStyle(int k)
        {
            if (img == null) return;
            img.Style = k; img.Filter = 0; img.Invert = false;
            Assistant.NoteStyle(img.Id, img.Style);
            ShowLegend(false); LoadSliders(); Changed(true);
            info.Text = k == Settings.OriginalStyle ? "Original: the X-ray file as it is, with no processing (as Windows shows it)." : Enhance.StyleNames[k] + " style. HD, Endo, Inverse and Color are one click away.";
        }

        void ShowPixel(double x, double y)
        {
            if (src == null || x < 0) { lPix.Text = "Point at the X-ray to read values"; return; }
            int i = (int)y * src.W + (int)x;
            if (i < 0 || i >= src.W * src.H) return;
            if (src.Mask != null && src.Mask[i]) { lPix.Text = "Outside the sensor"; return; }
            // average a few pixels so noise doesn't make the number jump
            double sum = 0; int cnt = 0;
            for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++)
            {
                int xx = (int)x + dx, yy = (int)y + dy;
                if (xx < 0 || yy < 0 || xx >= src.W || yy >= src.H) continue;
                int j = yy * src.W + xx; if (src.Mask != null && src.Mask[j]) continue;
                sum += Density.Rel(src, j); cnt++;
            }
            double rel = cnt > 0 ? sum / cnt : Density.Rel(src, i);
            double mm = canvas.MmPerPixel > 0 ? canvas.MmPerPixel : 0;
            lPix.Text = Density.Describe(rel) + "\n" + (mm > 0 ? "at " + (x * mm).ToString("0.0") + ", " + (y * mm).ToString("0.0") + " mm" : "at " + (int)x + ", " + (int)y + " px");
        }

        void ToPhone()
        {
            if (img == null || src == null) return;
            var p = Store.GetPatient(img.PatientId);
            try
            {
                using (var b = Picture())
                    if (b != null) PhoneShare.Show(this, b, Settings.FileName(S, "", p != null ? p.Name : "", img.TakenAt, img.Teeth));
            }
            catch (Exception ex) { Log.Write("To phone failed", ex); MessageBox.Show(this, "Couldn't send to the phone: " + ex.Message, "To phone"); }
        }

        /// <summary>Sending an X-ray on WhatsApp: the picture (with its marks) is copied and the patient's chat opens; the doctor
        /// pastes it and presses Send, so nothing leaves this PC by itself.</summary>
        void ToWhatsApp()
        {
            if (img == null || src == null) return;
            var p = Store.GetPatient(img.PatientId);
            string wa = MainForm.WhatsAppNumber(p);
            if (wa == "") { MessageBox.Show(this, p == null ? "This X-ray isn't in a patient's file yet." : p.Name + " has no mobile number. Add it with Edit on the patient's page.", "WhatsApp"); return; }
            try { CopyPic(); } catch (Exception ex) { Log.Write("WhatsApp: X-ray not copied", ex); MessageBox.Show(this, "The X-ray couldn't be copied. Please try again.", "WhatsApp"); return; }
            if (MainForm.OpenWhatsApp(wa)) info.Text = "The X-ray is copied. In the WhatsApp chat of " + p.Name + " press Ctrl+V, then Send.";
            else MessageBox.Show(this, "WhatsApp couldn't be opened.", "WhatsApp");
        }

        void UpdateInfo()
        {
            if (img == null || list == null) return;
            noteCard.Note = img.Note ?? ""; noteCard.Invalidate();
            if (src != null)
            {
                lSize.Text = src.W + " × " + src.H + " px";
                double mmpp = canvas.MmPerPixel > 0 ? canvas.MmPerPixel : 0;
                lMm.Text = mmpp > 0 ? (src.W * mmpp).ToString("0.0") + " × " + (src.H * mmpp).ToString("0.0") + " mm" : "Not calibrated";
            }
            var p = Store.GetPatient(img.PatientId);
            string who = p != null ? p.Name : "Inbox (not filed)";
            lWho.Text = who;
            string by = string.IsNullOrWhiteSpace(img.TakenBy) ? "" : "by " + img.TakenBy.Trim();
            lWhen.Text = (img.TakenAt == DateTime.MinValue ? "" : img.TakenAt.ToString("d MMM yyyy · h:mm tt")) + (by == "" ? "" : (img.TakenAt == DateTime.MinValue ? "Taken " : " · ") + by);
            string stamp = img.TakenAt == DateTime.MinValue ? (by == "" ? "" : "Taken " + by) : "Taken " + img.TakenAt.ToString("ddd d MMM yyyy · h:mm tt") + (by == "" ? "" : " · " + by);
            if (S.HideTakenStamp) stamp = "";
            if (canvas.Stamp != stamp) { canvas.Stamp = stamp; canvas.Invalidate(); }
            bTooth.Text = img.Teeth != "" ? img.Teeth : "Label tooth"; bTooth.AutoWidth(); bTooth.Invalidate();
            info.Text = (index + 1) + " of " + list.Count + "    •    " + Teeth.Describe(img.Teeth) +
                        (canvas.MmPerPixel > 0 ? "    •    " + canvas.MmPerPixel.ToString("0.###") + " mm/pixel" : "    •    not calibrated") +
                        (img.Note != "" ? "    •    ✎ " + img.Note : "");
            string exposure = LowDose.Words(img);
            if (exposure != "") info.Text += "    •    " + exposure;
            Text = who + " — " + Teeth.Describe(img.Teeth);
        }

        void Changed(bool now)
        {
            if (img == null) return;
            if (askBar.Visible) ShowAsk();   // turned by hand: his suggestion no longer applies
            if (now) Render(true); else { renderTimer.Stop(); renderTimer.Start(); }
            saveTimer.Stop(); saveTimer.Start();
        }

        void ResetAll()
        {
            if (img == null) return;
            img.Brightness = 0; img.Contrast = 0; img.Gamma = 100; img.Sharpen = 0; img.Invert = false; img.Style = -1; img.LowDose = LowDose.FollowSettings;
            LoadSliders(); Changed(true);
        }

        void CompareIt()
        {
            if (img == null || src == null) return;
            if (string.IsNullOrEmpty(img.PatientId)) { info.Text = "File this X-ray to a patient first to compare it, or drag a thumbnail onto it."; return; }
            compare = new CompareForm(img, src) { OpenInViewer = ShowById }; compare.Show(this);
        }

        // ---------------------------------------------------------- drag a thumbnail onto the X-ray to compare them
        CompareForm compare;
        void CompareDrop(string id)
        {
            if (img == null || src == null || string.IsNullOrEmpty(id) || id == img.Id) return;
            if (compare != null && !compare.IsDisposed) { compare.AddById(id); return; }
            compare = new CompareForm(img, src, new[] { id }) { OpenInViewer = ShowById }; compare.Show(this);
        }

        // ---------------------------------------------------------- Hataba's suggested turn: the doctor says right or wrong
        readonly Panel askBar = new Panel { Dock = DockStyle.Top, Height = 92, Visible = false, Padding = new Padding(8) };
        readonly PictureBox askPic = new PictureBox { Dock = DockStyle.Left, Width = 120, SizeMode = PictureBoxSizeMode.Zoom };
        readonly Label askText = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 6, 0), Font = new Font("Segoe UI", 10.5f) };

        Button askNo;
        void BuildAskBar()
        {
            askBar.BackColor = Theme.VPanel; askText.ForeColor = Theme.VText;
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 250, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 18, 0, 0), BackColor = Theme.VPanel };
            Func<string, Color, Button> mk = (t, c) =>
            {
                var b = new Button { Text = t, Width = 115, Height = 40, FlatStyle = FlatStyle.Flat, BackColor = c, ForeColor = Color.White, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Cursor = Cursors.Hand, TabStop = false };
                b.FlatAppearance.BorderSize = 0; return b;
            };
            var yes = mk("✓  Right", Theme.Green); yes.Click += (a, b) => AnswerTurn(true);
            var no = askNo = mk("✗  Wrong", Theme.Red); no.Click += (a, b) => AnswerTurn(false);
            buttons.Controls.Add(yes); buttons.Controls.Add(no);
            askBar.Controls.Add(askText); askBar.Controls.Add(askPic); askBar.Controls.Add(buttons);
        }

        /// <summary>Shows Hataba's suggestion for this X-ray (a small picture of it turned his way), or hides the bar.</summary>
        void ShowAsk()
        {
            var g = img != null && src != null ? OrientFix.SuggestionFor(img) : null;
            if (g == null) { if (askBar.Visible) askBar.Visible = false; return; }
            try
            {
                var old = askPic.Image;
                var o = ImageOps.Orient(src, g.Rot, g.Flip);
                int k = Math.Max(1, Math.Max(o.W, o.H) / 240);
                var small = new GrayImage(o.W / k, o.H / k);
                for (int y = 0; y < small.H; y++) for (int x = 0; x < small.W; x++) small.Px[y * small.W + x] = o.Px[(y * k) * o.W + x * k];
                askPic.Image = ImageOps.ToBitmap(small);
                if (old != null) old.Dispose();
            }
            catch (Exception ex) { Log.Write("Could not draw Hataba's suggested turn", ex); }
            string what = g.What.Replace("turned it", "turned").Replace("mirrored it", "mirrored");
            askText.Text = g.Applied ? "Hataba: the teeth were lying sideways, so I stood them up. I guessed upper or lower. Is it the right way up? If not, Flip turns it over (the small picture shows how)."
                                     : "Hataba: I think this X-ray should be " + what + ", like the small picture. Am I right?";
            askNo.Text = g.Applied ? "⇅  Flip it" : "✗  Wrong";
            askBar.Visible = true;
        }

        void AnswerTurn(bool right)
        {
            var sg = OrientFix.SuggestionFor(img); bool applied = sg != null && sg.Applied;
            if (img == null || !OrientFix.Answer(img, right)) { askBar.Visible = false; return; }
            askBar.Visible = false;
            if (right || applied) { SaveNow(); Render(true); }
            info.Text = applied ? (right ? "Thanks! Hataba learns which jaw it was." : "Flipped it over. Hataba learns which jaw it was.")
                      : right ? "Thanks! Turned it. Hataba learns from every X-ray you call right."
                              : "Okay, left as it is. Turn it the right way and Hataba will learn from you.";
            if (vbuddy != null && Hataba.On)
            {
                if (right) { vbuddy.StartScene("love"); HatabaSound.Mood(HatabaMood.Love); Hataba.Say(Hataba.Pick("Yes! Got it.", "Knew it!", "Thanks, doc!"), HatabaMood.Happy, 3, this, "thanks"); }
                else { vbuddy.Sad(); Hataba.Say(Hataba.Pick("Oops. Show me how it goes?", "Sorry! I'll learn."), HatabaMood.Sweat, 4, this, "thanks"); }
            }
            canvas.Focus();
        }

        /// <summary>An X-ray still as it came in, opened for the first time since this version: Hataba looks which way it goes,
        /// then asks (or, when he may turn without asking, turns it with Ctrl+Z to undo). He looks at each X-ray once.</summary>
        /// <summary>Hataba looks which way an X-ray he hasn't checked yet goes. The looking runs in the background; the answer
        /// is used only if the same X-ray is still open and nobody turned it meanwhile.</summary>
        void CheckTurn()
        {
            var x = img; var g = src; if (x == null || g == null) return;
            if (!S.AutoRotate || !OrientFix.On || OrientFix.LatePending(x.Id) || OrientFix.Pending(x) != null || OrientFix.SuggestionFor(x) != null || OrientFix.WasChecked(x.Id)) return;
            int br; bool bf; Teeth.Orientation(x.Teeth, false, S, out br, out bf);
            bool asCameIn = (x.Rotation == 0 && !x.FlipH) || (Settings.Norm(x.Rotation) == Settings.Norm(br) && x.FlipH == bf);
            if (!asCameIn) return;
            int run = loadRun, r0 = x.Rotation; bool f0 = x.FlipH; string teeth = x.Teeth;
            System.Threading.Tasks.Task.Run(() =>
            {
                int rot = 0; bool flip = false; string why = "", unsure = ""; Exception err = null;
                try { OrientFix.Decide(g, teeth, false, S, out rot, out flip, out why, out unsure, x.Id); }
                catch (Exception ex) { err = ex; }
                try
                {
                    if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() =>
                    {
                        if (err != null) { Log.Write("Hataba could not check which way this X-ray goes", err); return; }
                        if (run != loadRun || img == null || img.Id != x.Id || src != g) return;
                        x = img;
                        if (x.Rotation != r0 || x.FlipH != f0 || x.Teeth != teeth) return;
                        try
                        {
                            if (why == "" || (Settings.Norm(rot) == Settings.Norm(x.Rotation) && flip == x.FlipH))
                            {
                                if (unsure == "") OrientFix.MarkChecked(x.Id);   // he thinks it's already the right way
                                else { checkNote = "Hataba: " + unsure + ". Choose the tooth and he'll suggest a turn."; info.Text = checkNote; }
                                return;
                            }
                            if (OrientFix.AsksAbout(why)) { OrientFix.Suggest(x, rot, flip, why); ShowAsk(); }
                            else
                            {
                                x.Rotation = Settings.Norm(rot); x.FlipH = flip; OrientFix.Did(x, r0, f0, why); SaveNow();
                                Render(true);
                                var fix = OrientFix.Pending(x);
                                if (fix != null) info.Text = "Hataba " + fix.What + ". Press Ctrl+Z to put it back. Ctrl+Shift+F stops him fixing X-rays.";
                            }
                        }
                        catch (Exception ex) { Log.Write("Hataba could not turn this X-ray", ex); }
                    }));
                }
                catch { }
            });
        }
        string checkNote = "";

        ToolBtn fixBtn;
        /// <summary>The viewer's button for Hataba fixing turned and mirrored X-rays: crossed out while he's stopped.</summary>
        void ShowFixState(bool say = true)
        {
            if (fixBtn == null) return;
            bool on = OrientFix.On;
            fixBtn.Checked = on; fixBtn.Text = on ? "↻" : "⊘"; fixBtn.Invalidate();
            tips.SetToolTip(fixBtn, on ? "Hataba fixes turned and mirrored X-rays. Click to stop him (Ctrl+Shift+F)" : "Hataba is NOT fixing X-rays. Click to start him again (Ctrl+Shift+F)");
            if (say) info.Text = on ? "Hataba fixes turned and mirrored X-rays again." : "Hataba stopped fixing X-rays. New X-rays stay the way they come in.";
        }

        /// <summary>"I'm working on 46" said in the viewer: the tooth of this visit; the open X-ray (if from this visit) is labelled and turned for it.</summary>
        string ViewerWorking(string teeth)
        {
            if (img == null || string.IsNullOrEmpty(img.PatientId)) return "Open the patient's X-ray first, then tell me the tooth.";
            Session.Working(img.PatientId, teeth);
            string extra = "";
            if (Session.Recent(img) && img.Teeth != teeth)
            {
                var turned = Session.FixWithTooth(img, src, teeth);
                SaveNow(); Render(false); Analyze();
                extra = " I labelled this X-ray " + teeth + (turned != "" ? " and " + turned + " it" : "") + ".";
            }
            return "Got it — working on " + teeth + "." + extra + " The next X-rays of this visit get " + teeth + " and the same turn you give them.";
        }

        void Turn(int deg) { if (img == null) return; img.Rotation = Settings.Norm(img.Rotation + deg); Changed(true); TurnTaught(); }

        // Hataba learns how the doctor turns X-rays: a few seconds after the last turn (or when moving on)
        readonly Timer turnTimer = new Timer { Interval = 4000 };
        XImage turnImg; GrayImage turnSrc; int turnsTaught;
        void TurnTaught()
        {
            if (img == null || src == null) return;
            if (turnImg != null && turnImg != img) TurnLearnNow();
            turnImg = img; turnSrc = src;
            turnTimer.Stop(); turnTimer.Start();
        }
        void TurnLearnNow()
        {
            turnTimer.Stop();
            var x = turnImg; var g = turnSrc; turnImg = null; turnSrc = null;
            if (x == null || g == null) return;
            Session.HandTurn(x);
            System.Threading.Tasks.Task.Run(() => { try { Brain.NoteHandTurn(x); Assistant.Learn(x, g, true); } catch (Exception ex) { Log.Write("Hataba could not learn the turn", ex); } });
            turnsTaught++;
            if (vbuddy != null && Hataba.On && (turnsTaught <= 3 || turnsTaught % 10 == 0))
                Hataba.Say(Hataba.Pick("Got it — I'll turn X-rays like this one the same way.", "Noted! Turning lesson learned.", "Thanks, now I know how this one goes."), HatabaMood.Happy, 4, this, "thanks");
        }

        void ToggleLoupe() { canvas.Loupe = !canvas.Loupe; bLoupe.Checked = canvas.Loupe; bLoupe.Invalidate(); canvas.Invalidate(); }

        void SetTool(Tool t)
        {
            // switching tools: keep a canal line only if at least two points were clicked (the last point follows the mouse)
            if (canvas.Mode == Tool.Poly && t != Tool.Poly) canvas.FinishPolyIfReal();
            canvas.Mode = t;
            foreach (var kv in toolButtons) { kv.Value.Checked = kv.Key == t; kv.Value.Invalidate(); }
            canvas.Cursor = t == Tool.Pan ? Cursors.Default : Cursors.Cross;
        }

        void Calibrated(double px)
        {
            string a = Ask.Text(this, "Calibrate", "How long is the line you drew, in mm? (e.g. 21 for a 21 mm file)", "");
            double mm;
            if (a != null && double.TryParse(a.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out mm) && mm > 0)
            {
                S.MmPerPixel = mm / px; S.Save();
                canvas.MmPerPixel = S.MmPerPixel;
                MessageBox.Show(this, "Calibrated: " + S.MmPerPixel.ToString("0.0000") + " mm per pixel. Measurements now use this.", "Calibrate");
            }
            SetTool(Tool.Line);
            canvas.Invalidate(); UpdateInfo();
        }

        void LabelTooth()
        {
            if (img == null) return;
            using (var f = new ToothPicker(img.Teeth, "Which teeth does this X-ray show?"))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                bool untouched = img.Rotation == 0 && !img.FlipH;
                img.Teeth = f.Teeth;
                if (untouched && S.AutoRotate)
                {
                    int br, r; bool bf, fl; string why = "", unsure = "";
                    Teeth.Orientation(img.Teeth, false, S, out br, out bf);
                    r = br; fl = bf;
                    if (OrientFix.On && src != null) try { OrientFix.Decide(src, img.Teeth, false, S, out r, out fl, out why, out unsure, img.Id); } catch (Exception ex) { Log.Write("Hataba could not check which way this X-ray goes", ex); r = br; fl = bf; why = ""; }
                    img.Rotation = br; img.FlipH = bf;
                    if (why != "" && (Settings.Norm(r) != Settings.Norm(br) || fl != bf))
                    {
                        if (OrientFix.AsksAbout(why)) OrientFix.Suggest(img, r, fl, why);
                        else { img.Rotation = Settings.Norm(r); img.FlipH = fl; OrientFix.Did(img, br, bf, why); }
                    }
                }
                SaveNow();
                Render(true);
                ShowAsk();
                Analyze();      // the assistant learns from the label
            }
        }

        void RemoveThis()
        {
            if (img == null || list == null) return;
            if (MessageBox.Show(this, "Remove this X-ray from the list?\n\nThe file is kept and can be put back with \"Show removed\" on the patient's page.", "Remove", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            img.Hidden = true; SaveNow();
            list.RemoveAt(index);
            if (list.Count == 0) { Close(); return; }
            index = Math.Min(index, list.Count - 1);
            FillStrip(); LoadImage();
        }

        void EditNote()
        {
            if (img == null) return;
            string n = Ask.Text(this, "Note", "Note for this X-ray:", img.Note);
            if (n == null) return;
            img.Note = n.Trim(); SaveNow(); UpdateInfo();
        }

        void UseForArch()
        {
            if (img == null) return;
            var t = Teeth.Parse(img.Teeth);
            if (t.Count == 0) { MessageBox.Show(this, "Label the tooth first (Label tooth), so the app knows if it's upper, lower or a bitewing.", "Turn"); return; }
            bool up = t.Any(Teeth.IsUpper), low = t.Any(n => !Teeth.IsUpper(n));
            string what;
            if (up && low) { S.RotateBitewing = img.Rotation; what = "bitewings"; }
            else if (up) { S.RotateUpper = img.Rotation; what = "upper teeth"; }
            else { S.RotateLower = img.Rotation; what = "lower teeth"; }
            S.Save();
            MessageBox.Show(this, "New X-rays of " + what + " will be turned like this one.", "Turn");
        }

        /// <summary>The X-ray as shown, with its marks drawn in, for copying, saving and printing.</summary>
        Bitmap Picture()
        {
            if (src == null || img == null) return null;
            var b = ImageOps.ToRgb(ImageOps.Render(src, img), img.Filter);
            if (canvas.ShowMarks && canvas.Marks.Count > 0)
                using (var g = Graphics.FromImage(b))
                using (var tmp = new ImageCanvas { SrcW = src.W, SrcH = src.H, Rotation = img.Rotation, Flip = img.FlipH, MmPerPixel = canvas.MmPerPixel, Marks = canvas.Marks })
                    tmp.PaintMarksOnto(g);
            return b;
        }

        /// <summary>This X-ray on the patient's screen, with the circles, pen lines, arrows and text drawn on it (unless marks are hidden).</summary>
        void ToChairside()
        {
            if (img == null) return;
            var x = img.Copy(); if (!canvas.ShowMarks) x.Marks.Clear();
            Chairside.ShowXray(x, Store.GetPatient(x.PatientId), true);
        }

        void CopyPic() { using (var b = Picture()) if (b != null) Clipboard.SetImage(b); }

        void SaveAs()
        {
            if (img == null) return;
            var p = Store.GetPatient(img.PatientId);
            string name = Settings.FileName(Settings.Current ?? new Settings(), p != null ? p.Code : "", p != null ? p.Name : "", img.TakenAt, img.Teeth);
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            using (var d = new SaveFileDialog { Filter = "JPEG picture|*.jpg|PNG picture|*.png|" + Exporter.TiffFilter + "|" + Exporter.DicomFilter + "|" + Exporter.PdfFilter, FileName = name })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Cursor = Cursors.WaitCursor;
                try
                {
                    SaveNow();
                    if (d.FilterIndex == 3) Exporter.SaveTiff16(img, d.FileName);
                    else if (d.FilterIndex == 4) Exporter.SaveDicom(img, p, d.FileName);
                    else if (d.FilterIndex == 5)
                    {
                        var me = img;
                        using (var sheet = new PrintSheet { Items = new List<XImage> { img }, Custom = x => x.Id == me.Id ? Picture() : null, Heading = !(Settings.Current ?? new Settings()).PrintNoHeading })
                            sheet.SavePdf(d.FileName);
                    }
                    else
                        using (var b = Picture())
                        {
                            if (b == null) return;
                            if (d.FilterIndex == 1)
                            {
                                var enc = ImageCodecInfo.GetImageEncoders().First(x => x.FormatID == ImageFormat.Jpeg.Guid);
                                var ps = new EncoderParameters(1); ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 95L);
                                b.Save(d.FileName, enc, ps);
                            }
                            else b.Save(d.FileName, ImageFormat.Png);
                        }
                    if (info != null) info.Text = "Saved " + System.IO.Path.GetFileName(d.FileName);
                }
                catch (Exception ex) { Log.Write("Export failed " + img.Id, ex); MessageBox.Show(this, "It wasn't saved: " + ex.Message, "Export"); }
                finally { Cursor = Cursors.Default; }
            }
        }

        void PrintIt()
        {
            if (img == null) return;
            SaveNow();
            var me = img;
            using (var f = new PrintForm(new List<XImage> { img }, x => x.Id == me.Id ? Picture() : null)) f.ShowDialog(this);
        }

        void ToggleFull()
        {
            if (!full) { prevState = WindowState; FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Normal; WindowState = FormWindowState.Maximized; full = true; }
            else { FormBorderStyle = FormBorderStyle.Sizable; WindowState = prevState; full = false; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (ActiveControl is TextBox) return base.ProcessCmdKey(ref msg, k);
            if (k == Keys.F6 || k == Keys.F7 || k == Keys.F8) { CaseKey(k); return true; }
            Keys ck; if (Cases.PadKey(k, msg.LParam, out ck)) { if (ck != Keys.None) CaseKey(ck); return true; }
            if (img == null && k != Keys.Escape && k != Keys.F11) return base.ProcessCmdKey(ref msg, k);
            switch (k)
            {
                case Keys.Left: case Keys.Up: Step(-1); return true;
                case Keys.Right: case Keys.Down: Step(1); return true;
                case Keys.Enter: canvas.FinishPoly(); return true;
                case Keys.Escape:
                    if (canvas.Drawing) { canvas.CancelDrawing(); return true; }
                    if (canvas.Mode != Tool.Pan) SetTool(Tool.Pan);
                    else if (full) ToggleFull();
                    else Close();
                    return true;
                case Keys.F11: ToggleFull(); return true;
                case Keys.D0: case Keys.NumPad0: canvas.Fit(); return true;
                case Keys.Oemplus: case Keys.Add: canvas.ZoomAt(ZoomFeel.Step, Mid()); return true;
                case Keys.OemMinus: case Keys.Subtract: canvas.ZoomAt(1f / ZoomFeel.Step, Mid()); return true;
                case Keys.R: Turn(90); return true;
                case Keys.I: SetLook(Looks.Inverse); return true;
                case Keys.E: SetLook(Looks.Endo); return true;
                case Keys.S: img.Sharpen = (img.Sharpen + 1) % 4; LoadSliders(); Changed(true); return true;
                case Keys.M: SetTool(canvas.Mode == Tool.Line ? Tool.Pan : Tool.Line); return true;
                case Keys.L: ToggleLoupe(); return true;
                case Keys.O: ToggleLowDose(); return true;
                case Keys.B: CompareIt(); return true;
                case Keys.J: case Keys.Control | Keys.J: aiToggle.Checked = !aiToggle.Checked; return true;
                case Keys.Control | Keys.Shift | Keys.J: if (vbuddy != null && Hataba.On) vbuddy.OpenChat(); return true;
                case Keys.Control | Keys.Shift | Keys.F: OrientFix.Toggle(this); ShowFixState(); return true;
                case Keys.T: LabelTooth(); return true;
                case Keys.N: EditNote(); return true;
                case Keys.D1: UseOldStyle(0); return true;
                case Keys.D2: UseOldStyle(1); return true;
                case Keys.D3: UseOldStyle(2); return true;
                case Keys.D4: UseOldStyle(3); return true;
                case Keys.D5: SetLook(Looks.HD, false); return true;
                case Keys.Control | Keys.Z:
                    if (OrientFix.Undo(img, false)) { Changed(true); info.Text = "Put back the way it came in. Hataba will learn from how you turn it."; if (vbuddy != null && Hataba.On) Hataba.Say(Hataba.Pick("Oops, sorry! Back the way it was.", "Undone — show me how it should go and I'll learn."), HatabaMood.Sweat, 5, this, "thanks"); }
                    else canvas.UndoMark();
                    return true;
                case Keys.Control | Keys.C: CopyPic(); return true;
                case Keys.Control | Keys.S: SaveAs(); return true;
                case Keys.Control | Keys.P: PrintIt(); return true;
                case Keys.Shift | Keys.R: case Keys.OemOpenBrackets: Turn(-90); return true;
                case Keys.OemCloseBrackets: Turn(90); return true;
                case Keys.H: img.FlipH = !img.FlipH; Changed(true); TurnTaught(); return true;
                case Keys.C: SetLook(Looks.Color); return true;
                case Keys.D: SetTool(canvas.Mode == Tool.Density ? Tool.Pan : Tool.Density); return true;
                case Keys.Shift | Keys.D: SetFilter(3); return true;
                case Keys.K: SetTool(canvas.Mode == Tool.Poly ? Tool.Pan : Tool.Poly); return true;
                case Keys.A: SetTool(canvas.Mode == Tool.Angle ? Tool.Pan : Tool.Angle); return true;
                case Keys.Q: SetTool(canvas.Mode == Tool.Arrow ? Tool.Pan : Tool.Arrow); return true;
                case Keys.Shift | Keys.Q: SetTool(canvas.Mode == Tool.Circle ? Tool.Pan : Tool.Circle); return true;
                case Keys.Y: SetTool(canvas.Mode == Tool.Pen ? Tool.Pan : Tool.Pen); return true;
                case Keys.G: SetTool(canvas.Mode == Tool.Teach ? Tool.Pan : Tool.Teach); return true;
                case Keys.X: SetTool(canvas.Mode == Tool.Text ? Tool.Pan : Tool.Text); return true;
                case Keys.Shift | Keys.C: SetTool(canvas.Mode == Tool.Calibrate ? Tool.Pan : Tool.Calibrate); return true;
                case Keys.V: canvas.ShowMarks = !canvas.ShowMarks; bShowMarks.Checked = !canvas.ShowMarks; bShowMarks.Invalidate(); canvas.Invalidate(); return true;
                case Keys.Delete: if (canvas.Marks.Count > 0) canvas.UndoMark(); else RemoveThis(); return true;
                case Keys.Home: if (list != null && list.Count > 0) { index = 0; LoadImage(); } return true;
                case Keys.End: if (list != null && list.Count > 0) { index = list.Count - 1; LoadImage(); } return true;
                case Keys.F: ToggleFull(); return true;
                case Keys.Z: canvas.Actual(); return true;
                case Keys.Shift | Keys.Up: { int v = img.Brightness; Nudge(ref v, 5, -100, 100); img.Brightness = v; LoadSliders(); Changed(true); return true; }
                case Keys.Shift | Keys.Down: { int v = img.Brightness; Nudge(ref v, -5, -100, 100); img.Brightness = v; LoadSliders(); Changed(true); return true; }
                case Keys.Shift | Keys.Right: { int v = img.Contrast; Nudge(ref v, 5, -100, 100); img.Contrast = v; LoadSliders(); Changed(true); return true; }
                case Keys.Shift | Keys.Left: { int v = img.Contrast; Nudge(ref v, -5, -100, 100); img.Contrast = v; LoadSliders(); Changed(true); return true; }
                case Keys.Control | Keys.Up: { int v = img.Gamma == 0 ? 100 : img.Gamma; Nudge(ref v, 10, 10, 300); img.Gamma = v; LoadSliders(); Changed(true); return true; }
                case Keys.Control | Keys.Down: { int v = img.Gamma == 0 ? 100 : img.Gamma; Nudge(ref v, -10, 10, 300); img.Gamma = v; LoadSliders(); Changed(true); return true; }
                case Keys.Back: img.Brightness = 0; img.Contrast = 0; img.Gamma = 100; LoadSliders(); Changed(true); return true;
                case Keys.U: ToChairside(); return true;
                case Keys.W: Chairside.Welcome(); return true;
                case Keys.F9: Chairside.Welcome(); return true;
                case Keys.Shift | Keys.F9: Chairside.Close(); return true;
                case Keys.P: ToPhone(); return true;
                case Keys.Shift | Keys.P: ToWhatsApp(); return true;
                case Keys.F1: case Keys.Control | Keys.OemQuestion: Shortcuts.Show(this); return true;
                case Keys.Shift | Keys.OemQuestion: if (Shortcuts.Typing(this)) break; Shortcuts.Show(this); return true;
                case Keys.Apps: case Keys.Shift | Keys.F10: ViewerMenu(canvas, new Point(canvas.Width / 2, canvas.Height / 2)); return true;
            }
            return base.ProcessCmdKey(ref msg, k);
        }
    }
}
