using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabMontage
{
    /// <summary>The live picture in the middle of the window. Photos in the grid: drag inside one to move it in its place,
    /// drag it onto another place to swap, mouse wheel to zoom. Free items: click to pick, drag to move (it snaps to the
    /// middle and edges of the page and to other items), corner and side handles to resize, the round handle to turn.</summary>
    public sealed class MontageView : Control
    {
        public Project Project;
        public int Selected = -1;               // grid place
        public int SelectedItem = -1;           // free item

        public event Action<int> EmptyCellClicked;            // cell
        public event Action<int> SelectionChanged;
        public event Action ItemSelectionChanged;
        public event Action<string> BeforeChange;             // a change is about to happen (for undo); arg groups repeated changes
        public event Action Changed;                          // something on the page changed
        public event Action<int, int> SwapRequested;          // from, to
        public event Action<int, Point> MenuRequested;        // cell, screen point
        public event Action<int, Point> ItemMenuRequested;    // item, screen point
        public event Action<Point> PageMenuRequested;         // empty part of the page
        public event Action<int, string[]> FilesDropped;      // cell (-1 = none), files
        public event Action<int> CellDoubleClicked;
        public event Action<int> ItemDoubleClicked;

        Bitmap _frame;                 // the drawn montage at screen size
        Rectangle[] _cells = new Rectangle[0];
        Point _origin;                 // where the montage sits in this control
        float _scale = 1f;
        bool _dirty = true;

        // dragging a grid photo
        int _downCell = -1, _target = -1;
        Point _downAt, _last;
        bool _dragging, _swapMode;
        float _startPanX, _startPanY;
        bool _panChanged;

        // working on an item
        enum Op { None, Move, Resize, Rotate, LineEnd }
        Op _op = Op.None;
        int _handle = -1, _hoverItem = -1;
        Item _start;                   // the item as it was when the drag began
        PointF _downPage;
        bool _itemChanged;
        readonly List<Tuple<bool, float>> _guides = new List<Tuple<bool, float>>();   // (vertical?, page coordinate)
        TextBox _editor; int _editing = -1;

        static readonly Color Accent = Renderer.Accent;
        static readonly Color GuideColor = Color.FromArgb(230, 0, 140);

        public MontageView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(58, 60, 66);
            AllowDrop = true;
            TabStop = true;
        }

        /// <summary>Draw again from the project.</summary>
        public void Redraw() { _dirty = true; Invalidate(); }

        public Rectangle CellOnScreen(int i)
        {
            if (i < 0 || i >= _cells.Length) return Rectangle.Empty;
            var r = _cells[i]; r.Offset(_origin); return r;
        }

        public PointF PagePoint(Point screen) { return new PointF((screen.X - _origin.X) / _scale, (screen.Y - _origin.Y) / _scale); }
        public Point ScreenPoint(PointF page) { return new Point((int)Math.Round(page.X * _scale + _origin.X), (int)Math.Round(page.Y * _scale + _origin.Y)); }
        PointF ScreenF(PointF page) { return new PointF(page.X * _scale + _origin.X, page.Y * _scale + _origin.Y); }
        public float ViewScale { get { return _scale; } }

        protected override void OnResize(EventArgs e) { base.OnResize(e); _dirty = true; EndTextEdit(); }

        void Render()
        {
            _dirty = false;
            if (Project == null || Width < 20 || Height < 20) return;
            var st = Project.Style;
            float s = Math.Min((Width - 40f) / st.Width, (Height - 40f) / st.Height);
            if (s <= 0) s = 0.01f;
            _scale = s;
            int w = Math.Max(1, (int)Math.Round(st.Width * s)), h = Math.Max(1, (int)Math.Round(st.Height * s));
            if (_frame == null || _frame.Width != w || _frame.Height != h)
            {
                if (_frame != null) _frame.Dispose();
                _frame = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            }
            using (var g = Graphics.FromImage(_frame))
                _cells = Renderer.Draw(g, Project, new Renderer.Options
                {
                    Scale = s,
                    Selected = SelectedItem >= 0 ? -1 : Selected,
                    Target = _swapMode ? _target : -1,
                    Placeholders = true
                });
            _origin = new Point((Width - w) / 2, (Height - h) / 2);
        }

        Item ItemAt(int i) { return Project != null && i >= 0 && i < Project.Items.Count ? Project.Items[i] : null; }
        public Item CurrentItem { get { return ItemAt(SelectedItem); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (_dirty) Render();
            if (_frame == null) return;
            using (var b = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
                g.FillRectangle(b, _origin.X + 4, _origin.Y + 5, _frame.Width, _frame.Height);
            g.DrawImage(_frame, new Rectangle(_origin, _frame.Size), 0, 0, _frame.Width, _frame.Height, GraphicsUnit.Pixel);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            // guides while moving
            if (_guides.Count > 0)
                using (var pen = new Pen(GuideColor, 1f) { DashStyle = DashStyle.Dash })
                    foreach (var gd in _guides)
                    {
                        if (gd.Item1) { float x = gd.Item2 * _scale + _origin.X; g.DrawLine(pen, x, _origin.Y, x, _origin.Y + _frame.Height); }
                        else { float y = gd.Item2 * _scale + _origin.Y; g.DrawLine(pen, _origin.X, y, _origin.X + _frame.Width, y); }
                    }
            // the item under the mouse
            var hov = ItemAt(_hoverItem);
            if (hov != null && _hoverItem != SelectedItem && _op == Op.None)
                using (var pen = new Pen(Color.FromArgb(160, Accent), 1.5f)) g.DrawPolygon(pen, ScreenCorners(hov));
            // the picked item, with its handles
            var it = CurrentItem;
            if (it != null && _editing < 0)
            {
                var c = ScreenCorners(it);
                using (var pen = new Pen(Accent, 1.6f)) g.DrawPolygon(pen, c);
                if (!it.Locked)
                {
                    foreach (var hp in Handles(it)) DrawHandle(g, hp.Value, hp.Key == 8);
                }
                else
                {
                    var tr = c[1];
                    using (var f = new Font("Segoe UI Semibold", 8f))
                    using (var b = new SolidBrush(Accent))
                        g.DrawString("locked", f, b, tr.X + 4, tr.Y - 14);
                }
            }
            if (_dragging && _swapMode && _downCell >= 0 && _downCell < Project.Slots.Count && Project.Slots[_downCell].Photo != null)
            {
                var pv = Project.Slots[_downCell].Picture;
                float sc = 110f / Math.Max(pv.Width, pv.Height);
                var r = new Rectangle(_last.X + 12, _last.Y + 12, (int)(pv.Width * sc), (int)(pv.Height * sc));
                var cm = new ColorMatrix { Matrix33 = 0.8f };
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(cm);
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(pv, r, 0, 0, pv.Width, pv.Height, GraphicsUnit.Pixel, ia);
                }
                using (var pen = new Pen(Color.White, 2)) g.DrawRectangle(pen, r);
            }
        }

        static void DrawHandle(Graphics g, PointF p, bool round)
        {
            var r = new RectangleF(p.X - 5, p.Y - 5, 10, 10);
            if (round)
            {
                r.Inflate(1.5f, 1.5f);
                g.FillEllipse(Brushes.White, r);
                using (var pen = new Pen(Accent, 1.6f)) g.DrawEllipse(pen, r);
                using (var pen = new Pen(Accent, 1.4f)) g.DrawArc(pen, p.X - 3, p.Y - 3, 6, 6, 200, 250);
            }
            else
            {
                g.FillRectangle(Brushes.White, r);
                using (var pen = new Pen(Accent, 1.6f)) g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
            }
        }

        PointF[] ScreenCorners(Item it) { return ItemRenderer.Corners(it, Project.Style).Select(ScreenF).ToArray(); }

        /// <summary>Handles on screen: 0..7 around the box (top-left, top, top-right, right, bottom-right, bottom, bottom-left, left),
        /// 8 the turning handle. A line has 0 and 1 at its two ends, and 8.</summary>
        List<KeyValuePair<int, PointF>> Handles(Item it)
        {
            var list = new List<KeyValuePair<int, PointF>>();
            var c = ScreenCorners(it);
            Func<PointF, PointF, PointF> mid = (a, b) => new PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            if (it.IsLine)
            {
                list.Add(new KeyValuePair<int, PointF>(0, mid(c[0], c[3])));
                list.Add(new KeyValuePair<int, PointF>(1, mid(c[1], c[2])));
            }
            else
            {
                bool text = it.Kind == ItemKind.Text;
                list.Add(new KeyValuePair<int, PointF>(0, c[0]));
                if (!text) list.Add(new KeyValuePair<int, PointF>(1, mid(c[0], c[1])));
                list.Add(new KeyValuePair<int, PointF>(2, c[1]));
                list.Add(new KeyValuePair<int, PointF>(3, mid(c[1], c[2])));
                list.Add(new KeyValuePair<int, PointF>(4, c[2]));
                if (!text) list.Add(new KeyValuePair<int, PointF>(5, mid(c[2], c[3])));
                list.Add(new KeyValuePair<int, PointF>(6, c[3]));
                list.Add(new KeyValuePair<int, PointF>(7, mid(c[3], c[0])));
            }
            // turning handle above the top edge
            var top = mid(c[0], c[1]);
            var bottom = mid(c[3], c[2]);
            float dx = top.X - bottom.X, dy = top.Y - bottom.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.01f) { dx = 0; dy = -1; len = 1; }
            list.Add(new KeyValuePair<int, PointF>(8, new PointF(top.X + dx / len * 26, top.Y + dy / len * 26)));
            return list;
        }

        int HitHandle(Point p)
        {
            var it = CurrentItem;
            if (it == null || it.Locked || it.Hidden) return -1;
            foreach (var h in Handles(it))
                if (Math.Abs(h.Value.X - p.X) <= 8 && Math.Abs(h.Value.Y - p.Y) <= 8) return h.Key;
            return -1;
        }

        /// <summary>The top item under a screen point (hidden ones are skipped; locked ones only with Alt).</summary>
        public int HitItem(Point screen, bool withLocked = false)
        {
            if (Project == null) return -1;
            var pp = PagePoint(screen);
            float slack = 4 / _scale;
            for (int i = Project.Items.Count - 1; i >= 0; i--)
            {
                var it = Project.Items[i];
                if (it.Hidden || (it.Locked && !withLocked && i != SelectedItem)) continue;
                if (ItemRenderer.Hit(it, Project.Style, pp, slack)) return i;
            }
            return -1;
        }

        public int HitCell(Point p)
        {
            for (int i = 0; i < _cells.Length; i++)
            {
                var r = _cells[i]; r.Offset(_origin);
                if (r.Contains(p)) return i;
            }
            return -1;
        }

        Slot SlotAt(int i) { return Project != null && i >= 0 && i < Project.Slots.Count ? Project.Slots[i] : null; }

        void Select(int i)
        {
            bool itemWas = SelectedItem >= 0;
            if (itemWas) { SelectedItem = -1; if (ItemSelectionChanged != null) ItemSelectionChanged(); }
            if (i == Selected && !itemWas) return;
            Selected = i;
            Redraw();
            if (SelectionChanged != null) SelectionChanged(i);
        }

        public void SelectItem(int i)
        {
            EndTextEdit();
            if (i >= (Project != null ? Project.Items.Count : 0)) i = -1;
            bool cellWas = Selected >= 0;
            Selected = -1;
            if (i == SelectedItem && !cellWas) return;
            SelectedItem = i;
            Redraw();
            if (cellWas && SelectionChanged != null) SelectionChanged(-1);
            if (ItemSelectionChanged != null) ItemSelectionChanged();
        }

        // ---------------- mouse ----------------

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            EndTextEdit();
            Focus();
            bool alt = (ModifierKeys & Keys.Alt) != 0;
            int h = e.Button == MouseButtons.Left ? HitHandle(e.Location) : -1;
            int hi = h >= 0 ? SelectedItem : HitItem(e.Location, alt);
            if (hi >= 0)
            {
                if (hi != SelectedItem) SelectItem(hi);
                if (e.Button == MouseButtons.Right) { if (ItemMenuRequested != null) ItemMenuRequested(hi, PointToScreen(e.Location)); return; }
                if (e.Button != MouseButtons.Left) return;
                var it = CurrentItem;
                _start = it.Clone();
                _downPage = PagePoint(e.Location);
                _downAt = e.Location;
                _itemChanged = false;
                _handle = h;
                _op = h < 0 ? (it.Locked ? Op.None : Op.Move) : h == 8 ? Op.Rotate : it.IsLine ? Op.LineEnd : Op.Resize;
                Capture = true;
                return;
            }

            int i = HitCell(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                if (i >= 0) { Select(i); if (MenuRequested != null) MenuRequested(i, PointToScreen(e.Location)); }
                else { Select(-1); if (PageMenuRequested != null && new Rectangle(_origin, _frame != null ? _frame.Size : Size.Empty).Contains(e.Location)) PageMenuRequested(PointToScreen(e.Location)); }
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (i < 0) { Select(-1); return; }
            Select(i);
            var slot = SlotAt(i);
            _downCell = i; _downAt = _last = e.Location; _dragging = false; _swapMode = false; _target = -1; _panChanged = false;
            if (slot != null) { _startPanX = slot.PanX; _startPanY = slot.PanY; }
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_op != Op.None && (e.Button & MouseButtons.Left) != 0) { DragItem(e.Location); return; }
            if (_downCell < 0 || (e.Button & MouseButtons.Left) == 0)
            {
                Hover(e.Location);
                return;
            }
            var slot = SlotAt(_downCell);
            if (slot == null || slot.Photo == null) return;
            if (!_dragging && (Math.Abs(e.X - _downAt.X) + Math.Abs(e.Y - _downAt.Y)) < 4) return;
            _dragging = true;

            var cellR = CellOnScreen(_downCell);
            if (!_swapMode && !cellR.Contains(e.Location) && _cells.Length > 1)
            {
                // left its own place: now it is a swap
                _swapMode = true;
                if (_panChanged) { slot.PanX = _startPanX; slot.PanY = _startPanY; }
            }

            if (_swapMode)
            {
                int t = HitCell(e.Location);
                if (t == _downCell) t = -1;
                _target = t;
                _last = e.Location;
                Cursor = t >= 0 ? Cursors.Hand : Cursors.No;
                Redraw();
                return;
            }

            // move the photo inside its place
            float dw, dh, ox, oy;
            var r = _cells[_downCell];
            Renderer.Measure(slot, r.Width, r.Height, out dw, out dh, out ox, out oy);
            float dx = e.X - _last.X, dy = e.Y - _last.Y;
            _last = e.Location;
            if (ox <= 0 && oy <= 0) return;
            if (!_panChanged && BeforeChange != null) BeforeChange("pan" + _downCell + "-" + DateTime.Now.Ticks);
            _panChanged = true;
            if (ox > 0) slot.PanX = Math.Max(-1f, Math.Min(1f, slot.PanX + dx / ox));
            if (oy > 0) slot.PanY = Math.Max(-1f, Math.Min(1f, slot.PanY + dy / oy));
            Redraw();
        }

        void Hover(Point p)
        {
            int hh = HitHandle(p);
            if (hh >= 0)
            {
                Cursor = hh == 8 ? Cursors.Hand : CursorFor(hh, CurrentItem);
                SetHover(-1);
                return;
            }
            int hi = HitItem(p, (ModifierKeys & Keys.Alt) != 0);
            SetHover(hi);
            if (hi >= 0) { Cursor = ItemAt(hi).Locked ? Cursors.Default : Cursors.SizeAll; return; }
            int h = HitCell(p);
            Cursor = h >= 0 ? (SlotAt(h) != null && SlotAt(h).Photo != null ? Cursors.SizeAll : Cursors.Hand) : Cursors.Default;
        }

        void SetHover(int i) { if (i != _hoverItem) { _hoverItem = i; Invalidate(); } }

        static Cursor CursorFor(int handle, Item it)
        {
            if (it == null) return Cursors.Default;
            if (it.IsLine) return Cursors.Cross;
            // which way the handle points, turned with the item
            double baseAng = new[] { 225, 270, 315, 0, 45, 90, 135, 180 }[handle];
            double a = ((baseAng + it.Rotation) % 180 + 180) % 180;
            if (a < 22.5 || a >= 157.5) return Cursors.SizeWE;
            if (a < 67.5) return Cursors.SizeNWSE;
            if (a < 112.5) return Cursors.SizeNS;
            return Cursors.SizeNESW;
        }

        void Changing()
        {
            if (!_itemChanged && BeforeChange != null) BeforeChange("item" + SelectedItem + "-" + DateTime.Now.Ticks);
            _itemChanged = true;
        }

        void DragItem(Point p)
        {
            var it = CurrentItem;
            if (it == null || _start == null) return;
            if (_op == Op.Move && Math.Abs(p.X - _downAt.X) + Math.Abs(p.Y - _downAt.Y) < 3 && !_itemChanged) return;
            var st = Project.Style;
            var pp = PagePoint(p);
            bool shift = (ModifierKeys & Keys.Shift) != 0;
            _guides.Clear();
            Changing();
            switch (_op)
            {
                case Op.Move:
                    {
                        float nx = _start.X * st.Width + (pp.X - _downPage.X), ny = _start.Y * st.Height + (pp.Y - _downPage.Y);
                        it.X = nx / st.Width; it.Y = ny / st.Height;
                        Snap(it);
                        break;
                    }
                case Op.Rotate:
                    {
                        var c = ItemRenderer.Centre(it, st);
                        double ang = Math.Atan2(pp.Y - c.Y, pp.X - c.X) * 180 / Math.PI + 90;
                        if (shift) ang = Math.Round(ang / 15) * 15;
                        else foreach (var q in new[] { 0, 90, 180, 270, 360, -90 }) if (Math.Abs(ang - q) < 4) ang = q;
                        ang = ((ang % 360) + 360) % 360;
                        if (ang > 180) ang -= 360;
                        it.Rotation = (float)Math.Round(ang, 1);
                        break;
                    }
                case Op.Resize: Resize(it, pp, shift); break;
                case Op.LineEnd:
                    {
                        // the other end stays put
                        var a = ItemRenderer.Centre(_start, st);
                        double rad = _start.Rotation * Math.PI / 180;
                        float half = _start.W * st.Unit / 2;
                        var fixedEnd = _handle == 0 ? new PointF(a.X + (float)Math.Cos(rad) * half, a.Y + (float)Math.Sin(rad) * half)
                                                    : new PointF(a.X - (float)Math.Cos(rad) * half, a.Y - (float)Math.Sin(rad) * half);
                        var moving = pp;
                        double dx = moving.X - fixedEnd.X, dy = moving.Y - fixedEnd.Y;
                        double ang = Math.Atan2(dy, dx) * 180 / Math.PI;
                        if (_handle == 0) ang += 180;
                        if (shift) ang = Math.Round(ang / 15) * 15;
                        double len = Math.Max(10, Math.Sqrt(dx * dx + dy * dy));
                        double r2 = ang * Math.PI / 180;
                        // centre half way along, the line pointing from start to end
                        float sx = _handle == 0 ? fixedEnd.X - (float)(Math.Cos(r2) * len) : fixedEnd.X;
                        float sy = _handle == 0 ? fixedEnd.Y - (float)(Math.Sin(r2) * len) : fixedEnd.Y;
                        float cx = sx + (float)(Math.Cos(r2) * len / 2), cy = sy + (float)(Math.Sin(r2) * len / 2);
                        ang = ((ang % 360) + 360) % 360; if (ang > 180) ang -= 360;
                        it.Rotation = (float)Math.Round(ang, 1);
                        it.W = (float)(len / st.Unit);
                        it.X = cx / st.Width; it.Y = cy / st.Height;
                        break;
                    }
            }
            Redraw();
        }

        /// <summary>Resizes from a handle. The opposite handle stays where it was. Corners keep the shape
        /// (and scale the letters of text); sides stretch one way (Shift: sides keep the shape too).</summary>
        void Resize(Item it, PointF pp, bool shift)
        {
            var st = Project.Style;
            float u = st.Unit;
            var size0 = ItemRenderer.Size(_start, st);
            float w0 = size0.Width, h0 = size0.Height;
            int[] sxs = { -1, 0, 1, 1, 1, 0, -1, -1 }, sys = { -1, -1, -1, 0, 1, 1, 1, 0 };
            int sx = sxs[_handle], sy = sys[_handle];
            var c0 = ItemRenderer.Centre(_start, st);
            var m = ItemRenderer.ToLocal(_start, st, pp);           // mouse in the item's frame, centre (0,0)
            var anchor = new PointF(-sx * w0 / 2, -sy * h0 / 2);
            float minPx = 12 * u;
            float w = w0, h = h0;
            bool corner = sx != 0 && sy != 0;
            bool text = it.Kind == ItemKind.Text;
            if (corner && !(it.Kind == ItemKind.Shape && shift))
            {
                float kx = (m.X - anchor.X) * sx / w0, ky = (m.Y - anchor.Y) * sy / h0;
                float k = Math.Max(minPx / Math.Min(w0, h0), Math.Max(kx, ky));
                w = w0 * k; h = h0 * k;
            }
            else
            {
                if (sx != 0) w = Math.Max(minPx, (m.X - anchor.X) * sx);
                if (sy != 0) h = Math.Max(minPx, (m.Y - anchor.Y) * sy);
            }
            if (text)
            {
                if (corner) { float k = w / w0; it.FontSize = Math.Max(5, _start.FontSize * k); }
                it.W = w / u;
                h = ItemRenderer.Size(it, st).Height;
            }
            else { it.W = w / u; it.H = h / u; }
            // new centre: from the anchor, half the new size towards the handle
            var lc = new PointF(sx != 0 ? anchor.X + sx * w / 2 : 0, sy != 0 ? anchor.Y + sy * h / 2 : 0);
            var pts = new[] { new PointF(c0.X + lc.X, c0.Y + lc.Y) };
            using (var mx = new Matrix()) { mx.RotateAt(_start.Rotation, c0); mx.TransformPoints(pts); }
            it.X = pts[0].X / st.Width; it.Y = pts[0].Y / st.Height;
        }

        /// <summary>Pulls a moving item onto the page's middle and edges and onto other items' edges and middles.</summary>
        void Snap(Item it)
        {
            var st = Project.Style;
            float tol = 6 / _scale;
            var b = ItemRenderer.Bounds(it, st);
            var xs = new List<float> { 0, st.Width / 2f, st.Width };
            var ys = new List<float> { 0, st.Height / 2f, st.Height };
            float m = st.Margin * st.Unit;
            if (m > 2) { xs.Add(m); xs.Add(st.Width - m); ys.Add(m); ys.Add(st.Height - m); }
            for (int i = 0; i < Project.Items.Count; i++)
            {
                var o = Project.Items[i];
                if (o == it || o.Hidden) continue;
                var ob = ItemRenderer.Bounds(o, st);
                xs.Add(ob.Left); xs.Add(ob.Left + ob.Width / 2); xs.Add(ob.Right);
                ys.Add(ob.Top); ys.Add(ob.Top + ob.Height / 2); ys.Add(ob.Bottom);
            }
            float[] mine = { b.Left, b.Left + b.Width / 2, b.Right };
            float bestDx = 0, bestX = 0, bestD = tol + 1;
            foreach (var x in xs) foreach (var v in mine) { float d = Math.Abs(x - v); if (d < bestD) { bestD = d; bestDx = x - v; bestX = x; } }
            if (bestD <= tol) { it.X += bestDx / st.Width; _guides.Add(Tuple.Create(true, bestX)); }
            float[] mineY = { b.Top, b.Top + b.Height / 2, b.Bottom };
            float bestDy = 0, bestY = 0; bestD = tol + 1;
            foreach (var y in ys) foreach (var v in mineY) { float d = Math.Abs(y - v); if (d < bestD) { bestD = d; bestDy = y - v; bestY = y; } }
            if (bestD <= tol) { it.Y += bestDy / st.Height; _guides.Add(Tuple.Create(false, bestY)); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            Capture = false;
            if (_op != Op.None || _start != null)
            {
                bool changed = _itemChanged;
                _op = Op.None; _start = null; _handle = -1; _itemChanged = false;
                _guides.Clear();
                Redraw();
                if (changed && Changed != null) Changed();
                return;
            }
            int down = _downCell, target = _target;
            bool wasDrag = _dragging, swap = _swapMode;
            _downCell = -1; _target = -1; _dragging = false; _swapMode = false;
            if (swap)
            {
                Redraw();
                if (target >= 0 && SwapRequested != null) SwapRequested(down, target);
                return;
            }
            if (_panChanged) { _panChanged = false; if (Changed != null) Changed(); return; }
            if (!wasDrag && down >= 0)
            {
                var slot = SlotAt(down);
                if ((slot == null || slot.Photo == null) && EmptyCellClicked != null) EmptyCellClicked(down);
            }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(-1); }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            int hi = HitItem(e.Location);
            if (hi >= 0)
            {
                if (ItemAt(hi).Kind == ItemKind.Text && !ItemAt(hi).Locked) BeginTextEdit(hi);
                else if (ItemDoubleClicked != null) ItemDoubleClicked(hi);
                return;
            }
            int i = HitCell(e.Location);
            if (i >= 0 && SlotAt(i) != null && SlotAt(i).Photo != null && CellDoubleClicked != null) CellDoubleClicked(i);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int hi = HitItem(e.Location);
            if (hi >= 0)
            {
                var it = ItemAt(hi);
                if (it.Kind != ItemKind.Photo || it.Slot == null) return;
                if (BeforeChange != null) BeforeChange("izoom" + hi);
                SelectItem(hi);
                it.Slot.Zoom = Math.Max(0.3f, Math.Min(8f, it.Slot.Zoom * (float)Math.Pow(1.12, e.Delta / 120.0)));
                Redraw();
                if (Changed != null) Changed();
                return;
            }
            int i = HitCell(e.Location);
            var slot = SlotAt(i);
            if (slot == null || slot.Photo == null) return;
            if (BeforeChange != null) BeforeChange("zoom" + i);
            Select(i);
            float f = (float)Math.Pow(1.12, e.Delta / 120.0);
            slot.Zoom = Math.Max(0.3f, Math.Min(8f, slot.Zoom * f));
            Redraw();
            if (Changed != null) Changed();
        }

        // ---------------- typing on the page ----------------

        public bool Editing { get { return _editing >= 0; } }

        /// <summary>Puts a text box over a text item so it can be typed into right on the page.</summary>
        public void BeginTextEdit(int i)
        {
            var it = ItemAt(i);
            if (it == null || it.Kind != ItemKind.Text) return;
            EndTextEdit();
            if (SelectedItem != i) SelectItem(i);
            if (BeforeChange != null) BeforeChange("type" + i + "-" + DateTime.Now.Ticks);
            _editing = i;
            var st = Project.Style;
            var b = ItemRenderer.Box(it, st);
            var r = new Rectangle(ScreenPoint(new PointF(b.Left, b.Top)), new Size((int)(b.Width * _scale), (int)(b.Height * _scale)));
            r.Inflate(4, 4);
            r.Height = Math.Max(r.Height, 30); r.Width = Math.Max(r.Width, 120);
            float fpx = Math.Max(9f, Math.Min(40f, it.FontSize * st.Unit * _scale));
            _editor = new TextBox
            {
                Multiline = true, AcceptsReturn = true, WordWrap = true, BorderStyle = BorderStyle.FixedSingle, ScrollBars = ScrollBars.None,
                Text = (it.Text ?? "").Replace("\r", "").Replace("\n", "\r\n"), Bounds = r,
                Font = new Font(ItemRenderer.Family(it.Font), fpx, it.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel),
                TextAlign = it.Align == TextAlign.Left ? HorizontalAlignment.Left : it.Align == TextAlign.Right ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                RightToLeft = ItemRenderer.IsRtl(it.Text) ? RightToLeft.Yes : RightToLeft.No
            };
            _editor.TextChanged += (s, e) =>
            {
                var cur = ItemAt(_editing);
                if (cur == null) return;
                cur.Text = _editor.Text.Replace("\r", "");
                _editor.RightToLeft = ItemRenderer.IsRtl(cur.Text) ? RightToLeft.Yes : RightToLeft.No;
                var nb = ItemRenderer.Box(cur, Project.Style);
                _editor.Height = Math.Max(30, (int)(nb.Height * _scale) + 8);
                Redraw();
            };
            _editor.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape || (e.KeyCode == Keys.Enter && e.Control)) { e.SuppressKeyPress = true; EndTextEdit(); Focus(); }
            };
            _editor.Leave += (s, e) => BeginInvoke(new Action(EndTextEdit));
            Controls.Add(_editor);
            _editor.Focus();
            _editor.SelectAll();
            Invalidate();
        }

        public void EndTextEdit()
        {
            if (_editor == null) return;
            var ed = _editor; _editor = null;
            int was = _editing; _editing = -1;
            try { Controls.Remove(ed); ed.Dispose(); } catch { }
            Redraw();
            if (was >= 0 && Changed != null) Changed();
        }

        // ---------------- files dropped on the page ----------------

        protected override void OnDragEnter(DragEventArgs e)
        {
            base.OnDragEnter(e);
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effect = DragDropEffects.None; return; }
            e.Effect = DragDropEffects.Copy;
            int t = HitCell(PointToClient(new Point(e.X, e.Y)));
            if (t != _target || !_swapMode) { _target = t; _swapMode = t >= 0; Redraw(); }
        }

        protected override void OnDragLeave(EventArgs e)
        {
            base.OnDragLeave(e);
            _target = -1; _swapMode = false; Redraw();
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            int t = HitCell(PointToClient(new Point(e.X, e.Y)));
            _target = -1; _swapMode = false; Redraw();
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0 && FilesDropped != null) FilesDropped(t, files);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down: return true;
            }
            return base.IsInputKey(keyData);
        }

        // ---------------- for the self-test ----------------

        public void EnsureDrawn() { if (_dirty) Render(); }

        public void TestDrag(Point from, Point to)
        {
            EnsureDrawn();
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, from.X, from.Y, 0));
            for (int k = 1; k <= 5; k++)
                OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, from.X + (to.X - from.X) * k / 5, from.Y + (to.Y - from.Y) * k / 5, 0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, to.X, to.Y, 0));
        }

        /// <summary>Where a handle of the picked item is on screen (for the self-test).</summary>
        public Point HandlePoint(int handle)
        {
            var it = CurrentItem;
            if (it == null) return Point.Empty;
            var h = Handles(it).FirstOrDefault(x => x.Key == handle);
            return Point.Round(h.Value);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _frame != null) { _frame.Dispose(); _frame = null; }
            base.Dispose(disposing);
        }
    }
}
