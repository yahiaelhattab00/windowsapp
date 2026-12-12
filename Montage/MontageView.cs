using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabMontage
{
    /// <summary>The live picture in the middle of the window. Drag inside a photo to move it in its place,
    /// drag it onto another place to swap the two, use the mouse wheel to zoom.</summary>
    public sealed class MontageView : Control
    {
        public Project Project;
        public int Selected = -1;

        public event Action<int> EmptyCellClicked;            // cell
        public event Action<int> SelectionChanged;
        public event Action<string> BeforeChange;             // a change is about to happen (for undo); arg groups repeated changes
        public event Action Changed;                          // a photo's place changed
        public event Action<int, int> SwapRequested;          // from, to
        public event Action<int, Point> MenuRequested;        // cell, screen point
        public event Action<int, string[]> FilesDropped;      // cell (-1 = none), files
        public event Action<int> CellDoubleClicked;

        Bitmap _frame;                 // the drawn montage at screen size
        Rectangle[] _cells = new Rectangle[0];
        Point _origin;                 // where the montage sits in this control
        bool _dirty = true;

        // dragging
        int _downCell = -1, _target = -1;
        Point _downAt, _last;
        bool _dragging, _swapMode;
        float _startPanX, _startPanY;
        bool _panChanged;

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

        protected override void OnResize(EventArgs e) { base.OnResize(e); _dirty = true; }

        void Render()
        {
            _dirty = false;
            if (Project == null || Width < 20 || Height < 20) return;
            var st = Project.Style;
            float s = Math.Min((Width - 40f) / st.Width, (Height - 40f) / st.Height);
            if (s <= 0) s = 0.01f;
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
                    Selected = Selected,
                    Target = _swapMode ? _target : -1,
                    Placeholders = true
                });
            _origin = new Point((Width - w) / 2, (Height - h) / 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (_dirty) Render();
            if (_frame == null) return;
            // soft shadow
            using (var b = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
                e.Graphics.FillRectangle(b, _origin.X + 4, _origin.Y + 5, _frame.Width, _frame.Height);
            e.Graphics.DrawImage(_frame, new Rectangle(_origin, _frame.Size), 0, 0, _frame.Width, _frame.Height, GraphicsUnit.Pixel);

            if (_dragging && _swapMode && _downCell >= 0 && _downCell < Project.Slots.Count && Project.Slots[_downCell].Photo != null)
            {
                var pv = Project.Slots[_downCell].Photo.Preview;
                float sc = 110f / Math.Max(pv.Width, pv.Height);
                var r = new Rectangle(_last.X + 12, _last.Y + 12, (int)(pv.Width * sc), (int)(pv.Height * sc));
                var cm = new ColorMatrix { Matrix33 = 0.8f };
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(cm);
                    e.Graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    e.Graphics.DrawImage(pv, r, 0, 0, pv.Width, pv.Height, GraphicsUnit.Pixel, ia);
                }
                using (var pen = new Pen(Color.White, 2)) e.Graphics.DrawRectangle(pen, r);
            }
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
            if (i == Selected) return;
            Selected = i;
            Redraw();
            if (SelectionChanged != null) SelectionChanged(i);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int i = HitCell(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                if (i >= 0) { Select(i); if (MenuRequested != null) MenuRequested(i, PointToScreen(e.Location)); }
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
            if (_downCell < 0 || (e.Button & MouseButtons.Left) == 0)
            {
                int h = HitCell(e.Location);
                Cursor = h >= 0 ? (SlotAt(h) != null && SlotAt(h).Photo != null ? Cursors.SizeAll : Cursors.Hand) : Cursors.Default;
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

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            Capture = false;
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

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            int i = HitCell(e.Location);
            if (i >= 0 && e.Button == MouseButtons.Left && SlotAt(i) != null && SlotAt(i).Photo != null && CellDoubleClicked != null) CellDoubleClicked(i);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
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

        protected override void Dispose(bool disposing)
        {
            if (disposing && _frame != null) { _frame.Dispose(); _frame = null; }
            base.Dispose(disposing);
        }
    }
}
