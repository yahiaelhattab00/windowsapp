using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>The Windows 11 look of the app's small windows and lists, in the app's own colours: title bar in the window's colour, tall list rows
    /// with a rounded highlight, text boxes and drop-downs with a thin frame, drawn ticks and dots. Theme.Apply calls Dress for every window;
    /// what the windows do and the controls themselves stay the same.</summary>
    public static class WinLook
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int what, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);
        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr h, IntPtr after, string kind, string name);
        /// <summary>The little up and down arrows inside Windows' time box, dark in the dark theme.</summary>
        internal static void DarkArrows(Control c) { try { var a = FindWindowEx(c.Handle, IntPtr.Zero, "msctls_updown32", null); if (Theme.Dark && a != IntPtr.Zero) SetWindowTheme(a, "DarkMode_Explorer", null); } catch { } }
        internal const int Corner = 6;
        internal const TextFormatFlags OneLine = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping;

        public static void Dress(Form f)
        {
            Frame(f);
            if (!f.ShowInTaskbar) f.ShowIcon = false;                 // it was the empty picture every new window gets
            var main = f.AcceptButton as Pill;
            if (main != null && !Inside(f).OfType<Pill>().Any(p => p.Primary)) main.Primary = true;
            foreach (var c in Inside(f).ToList())
            {
                if (c is Pill) ((Pill)c).Corner = Corner;
                else if (c is Segmented) ((Segmented)c).Corner = Corner;
                else if (c is Field) ((Field)c).Corner = Corner;
                else if (c is CheckBox || c is RadioButton) Tick((ButtonBase)c);
                else if (c.GetType() == typeof(TextBox)) new BoxLook((TextBox)c);
                else if (c is ComboBox) { if (((ComboBox)c).DropDownStyle == ComboBoxStyle.DropDownList) new ComboLook((ComboBox)c); }
                else if (c is ListView) new TableLook((ListView)c);
                else if (c is ListBox) { if (((ListBox)c).DrawMode == DrawMode.Normal) Rows((ListBox)c); else DarkBars(c); }
            }
        }

        static IEnumerable<Control> Inside(Control c)
        {
            foreach (Control k in c.Controls)
            {
                yield return k;
                if (k is Field || k is UpDownBase) continue;          // their inner box is their own
                foreach (var x in Inside(k)) yield return x;
            }
        }

        // ---- the window's frame
        static int Rgb(Color c) { return c.R | c.G << 8 | c.B << 16; }
        /// <summary>Title bar in the window's own colour (Windows 11; older Windows keeps its usual title bar).</summary>
        public static void Frame(Form f)
        {
            EventHandler set = (s, e) =>
            {
                try
                {
                    int dark = Theme.Dark ? 1 : 0, back = Rgb(f.BackColor), text = Rgb(Theme.Text);
                    DwmSetWindowAttribute(f.Handle, 20, ref dark, 4);
                    DwmSetWindowAttribute(f.Handle, 35, ref back, 4);
                    DwmSetWindowAttribute(f.Handle, 36, ref text, 4);
                }
                catch { }
            };
            f.HandleCreated += set;
            f.BackColorChanged += (s, e) => { if (f.IsHandleCreated) set(s, e); };
            if (f.IsHandleCreated) set(f, EventArgs.Empty);
        }

        internal static void DarkBars(Control c)
        {
            EventHandler set = (s, e) => { try { if (Theme.Dark) SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
            c.HandleCreated += set; if (c.IsHandleCreated) set(c, EventArgs.Empty);
        }

        // ---- shared drawing
        /// <summary>The colour of a box to type in: white on the page, a little darker on a white card.</summary>
        internal static Color BoxFill(Control c) { return c.Parent != null && c.Parent.BackColor.ToArgb() == Theme.Panel.ToArgb() ? Theme.Field : Theme.Panel; }
        internal static Color Lead { get { return Theme.Dark ? Theme.Accent : Theme.Primary; } }

        /// <summary>A box to type in: thin frame, a stronger line at the bottom, in the main colour while it has the cursor.</summary>
        internal static void Box(Graphics g, Rectangle r, Color fill, bool focus, bool enabled, float corner = Corner)
        {
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1.5f, r.Height - 1.5f), corner))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                using (var pen = new Pen(Theme.Mix(Theme.Border, Theme.Text, 0.08))) g.DrawPath(pen, p);
                if (enabled)
                {
                    var clip = g.Save();
                    g.SetClip(new Rectangle(r.X, r.Bottom - (focus ? 3 : 2), r.Width, 3), CombineMode.Intersect);
                    using (var pen = new Pen(focus ? Lead : Theme.Mix(Theme.Border, Theme.Text, 0.42), focus ? 3f : 1f)) g.DrawPath(pen, p);
                    g.Restore(clip);
                }
            }
            g.SmoothingMode = old;
        }

        /// <summary>The highlight of a list row: rounded, with a short bar in the main colour when it is chosen.</summary>
        internal static void Row(Graphics g, Rectangle r, bool chosen, bool hot, Color back)
        {
            if (!chosen && !hot) return;
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new RectangleF(r.X + 2.5f, r.Y + 1.5f, r.Width - 6, r.Height - 4), Corner))
            using (var b = new SolidBrush(Theme.Mix(back, Lead, chosen ? 0.14 : 0.06))) g.FillPath(b, p);
            if (chosen)
            {
                float h = Math.Min(20, r.Height * 0.45f);
                using (var p = Theme.Round(new RectangleF(r.X + 3, r.Y + (r.Height - h) / 2f - 0.5f, 3, h), 1.5f)) using (var b = new SolidBrush(Lead)) g.FillPath(b, p);
            }
            g.SmoothingMode = old;
        }

        internal static void TickBox(Graphics g, Rectangle r, bool on, bool round, bool hot, bool enabled, Color back)
        {
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            Color line = on ? Lead : Theme.Mix(back, Theme.Text, hot ? 0.75 : 0.5), fill = on ? Lead : hot ? Theme.Mix(back, Theme.Text, 0.06) : back;
            if (!enabled) { line = Theme.Mix(back, line, 0.4); if (on) fill = line; }
            using (var p = Theme.Round(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), round ? r.Width / 2f : 4))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                using (var pen = new Pen(line, 1.2f)) g.DrawPath(pen, p);
            }
            Color ink = Theme.Dark ? Theme.PrimaryText : Color.White;
            float x = r.X, y = r.Y, k = r.Width / 18f;
            if (on && round) { float d = r.Width * 0.44f; using (var b = new SolidBrush(ink)) g.FillEllipse(b, x + (r.Width - d) / 2, y + (r.Height - d) / 2, d, d); }
            else if (on) using (var pen = new Pen(ink, 1.9f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(x + 4.6f * k, y + 9.4f * k), new PointF(x + 7.8f * k, y + 12.6f * k), new PointF(x + 13.6f * k, y + 6f * k) });
            g.SmoothingMode = old;
        }

        // ---- tick boxes and "choose one" dots. Tag "card": the whole choice is a framed row (the merge questions)
        static void Tick(ButtonBase c)
        {
            var cb = c as CheckBox; var rb = c as RadioButton;
            bool tile = cb != null && cb.Appearance == Appearance.Button, card = Equals(c.Tag, "card"), mouse = false;
            if (!tile && !card) c.Padding = new Padding(8, 3, 4, 3);
            c.MouseDown += (s, e) => mouse = true; c.LostFocus += (s, e) => mouse = false;
            c.MouseEnter += (s, e) => c.Invalidate(); c.MouseLeave += (s, e) => c.Invalidate();
            c.GotFocus += (s, e) => c.Invalidate(); c.LostFocus += (s, e) => c.Invalidate();
            if (cb != null) cb.CheckedChanged += (s, e) => c.Invalidate(); else rb.CheckedChanged += (s, e) => c.Invalidate();
            c.Paint += (s, e) =>
            {
                var g = e.Graphics; bool on = cb != null ? cb.Checked : rb.Checked, hot = c.Enabled && c.ClientRectangle.Contains(c.PointToClient(Cursor.Position)), ring = c.Focused && !mouse;
                var back = c.Parent != null ? c.Parent.BackColor : Theme.Back;
                g.Clear(back); g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = c.ClientRectangle;
                if (tile)
                {
                    using (var p = Theme.Round(new RectangleF(1.5f, 1.5f, r.Width - 4, r.Height - 4), Corner))
                    {
                        using (var b = new SolidBrush(on ? Theme.Primary : hot ? Theme.Hover : Theme.Panel)) g.FillPath(b, p);
                        using (var pen = new Pen(ring ? Theme.Accent : on ? Theme.Primary : Theme.Edge, ring ? 2f : 1f)) g.DrawPath(pen, p);
                    }
                    TextRenderer.DrawText(g, c.Text, on ? Theme.Bold : c.Font, r, on ? Theme.PrimaryText : Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    return;
                }
                int d = Math.Max(18, c.Font.Height), pad = card ? 14 : 2;
                if (card)
                    using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, r.Width - 1.5f, r.Height - 1.5f), Corner))
                    {
                        var fill = on ? Theme.Mix(Theme.Panel, Lead, 0.10) : hot ? Theme.Mix(Theme.Panel, Lead, 0.05) : Theme.Panel;
                        using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                        using (var pen = new Pen(on || ring ? Lead : Theme.Edge, on || ring ? 1.5f : 1f)) g.DrawPath(pen, p);
                        back = fill;
                    }
                bool rtl = c.RightToLeft == RightToLeft.Yes;
                TickBox(g, new Rectangle(rtl ? r.Width - pad - d : pad, (r.Height - d) / 2, d, d), on, rb != null, hot, c.Enabled, back);
                int tx = pad + d + 8;
                var tr = rtl ? new Rectangle(0, 0, r.Width - tx, r.Height) : new Rectangle(tx, 0, r.Width - tx - (card ? 10 : 0), r.Height);
                var how = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | (rtl ? TextFormatFlags.Right | TextFormatFlags.RightToLeft : TextFormatFlags.Left);
                if (r.Height > c.Font.Height * 2) how |= TextFormatFlags.WordBreak; else how |= TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
                TextRenderer.DrawText(g, c.Text, c.Font, tr, c.Enabled ? Theme.Text : Theme.Dim, how);
                if (ring && !card) { int w = Math.Min(tr.Width, TextRenderer.MeasureText(c.Text, c.Font).Width); using (var pen = new Pen(Theme.Accent, 1.4f)) g.DrawLine(pen, rtl ? tr.Right - w : tr.X, r.Height - 2, rtl ? tr.Right : tr.X + w, r.Height - 2); }
            };
        }

        // ---- a plain list of names
        static void Rows(ListBox list)
        {
            int hot = -1;
            list.BorderStyle = BorderStyle.None; list.DrawMode = DrawMode.OwnerDrawFixed; list.ItemHeight = Math.Min(255, list.Font.Height + 18);
            Sheet(list); DarkBars(list);
            Action<int> say = i => { if (i == hot) return; int was = hot; hot = i; foreach (int k in new[] { was, hot }) if (k >= 0 && k < list.Items.Count) list.Invalidate(list.GetItemRectangle(k)); };
            list.MouseMove += (s, e) => { int i = list.IndexFromPoint(e.Location); say(i >= 0 && i < list.Items.Count && list.GetItemRectangle(i).Contains(e.Location) ? i : -1); };
            list.MouseLeave += (s, e) => say(-1);
            list.DrawItem += (s, e) =>
            {
                if (e.Index < 0 || e.Index >= list.Items.Count || e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
                using (var bg = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds))
                {
                    var g = bg.Graphics; bool on = (e.State & DrawItemState.Selected) != 0;
                    using (var b = new SolidBrush(list.BackColor)) g.FillRectangle(b, e.Bounds);
                    Row(g, e.Bounds, on, e.Index == hot, list.BackColor);
                    TextRenderer.DrawText(g, list.GetItemText(list.Items[e.Index]), list.Font, new Rectangle(e.Bounds.X + 16, e.Bounds.Y, e.Bounds.Width - 24, e.Bounds.Height), Theme.Text, OneLine);
                    bg.Render(e.Graphics);
                }
            };
        }

        /// <summary>Puts a list on a white sheet with round corners, in the same place. The list keeps the sheet's colour also when the window colours it later.</summary>
        internal static void Sheet(Control list)
        {
            var home = list.Parent; if (home == null || home is Card) return;
            int at = home.Controls.GetChildIndex(list);
            var card = new Card { Radius = 8, Padding = new Padding(5), Dock = list.Dock, Bounds = list.Bounds, TabIndex = list.TabIndex };
            home.Controls.Remove(list);
            list.Dock = DockStyle.Fill; card.Controls.Add(list);
            home.Controls.Add(card); home.Controls.SetChildIndex(card, at);
            list.HandleCreated += (s, e) => { list.BackColor = Theme.Panel; list.ForeColor = Theme.Text; };
        }
    }

    /// <summary>Draws a table (ListView with columns): tall rows, rounded highlight, own tick boxes and header. The widest column takes the free room.</summary>
    class TableLook
    {
        readonly ListView lv; int hot = -1; int[] widths; bool busy; readonly HeaderLook head = new HeaderLook(); readonly Rest rest = new Rest();
        const int Pad = 12, Mark = 18;

        public TableLook(ListView list)
        {
            lv = list;
            lv.BorderStyle = BorderStyle.None; lv.HeaderStyle = ColumnHeaderStyle.Nonclickable; lv.OwnerDraw = true;
            typeof(Control).GetProperty("DoubleBuffered", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(lv, true, null);
            if (lv.SmallImageList == null) { var tall = new ImageList { ImageSize = new Size(1, Math.Min(200, lv.Font.Height + 22)) }; lv.SmallImageList = tall; lv.Disposed += (s, e) => tall.Dispose(); }
            WinLook.Sheet(lv); WinLook.DarkBars(lv);
            lv.DrawColumnHeader += Header; lv.DrawItem += Item; lv.DrawSubItem += Cell;
            lv.MouseMove += (s, e) => { var it = lv.GetItemAt(Math.Min(e.X, 40), e.Y); Hot(it != null && it.Tag != null ? it.Index : -1); };
            lv.MouseLeave += (s, e) => Hot(-1);
            lv.HandleCreated += (s, e) => { head.Attach(lv); if (Theme.Dark) rest.Attach(lv); lv.BeginInvoke((Action)Fit); };
            lv.HandleDestroyed += (s, e) => { head.ReleaseHandle(); rest.ReleaseHandle(); };
            lv.ClientSizeChanged += (s, e) => Fit();
        }

        void Hot(int i)
        {
            if (i == hot) return;
            int was = hot; hot = i;
            foreach (int k in new[] { was, hot }) if (k >= 0 && k < lv.Items.Count) lv.Invalidate(lv.GetItemRect(k));
        }

        void Fit()
        {
            if (busy || !lv.IsHandleCreated || lv.Columns.Count == 0) return;
            busy = true;
            try
            {
                if (widths == null)
                {
                    widths = lv.Columns.Cast<ColumnHeader>().Select(c => c.Width).ToArray();
                    widths[0] += (lv.CheckBoxes ? 24 : 0) + (lv.SmallImageList.ImageSize.Width > 1 ? 56 : 0);      // room for the box and the picture
                    lv.Columns[0].Width = widths[0];
                }
                int wide = Array.IndexOf(widths, widths.Max());
                int rest = lv.Columns.Cast<ColumnHeader>().Where(c => c.Index != wide).Sum(c => c.Width);
                int w = Math.Max(widths[wide] * 6 / 10, lv.ClientSize.Width - rest);
                if (lv.Columns[wide].Width != w) lv.Columns[wide].Width = w;
            }
            finally { busy = false; }
        }

        int First(ListViewItem it) { return Pad + (lv.CheckBoxes ? Mark + 10 : 0); }

        void Header(object s, DrawListViewColumnHeaderEventArgs e)
        {
            var g = e.Graphics; var r = e.Bounds;
            using (var b = new SolidBrush(Theme.Panel)) g.FillRectangle(b, r);
            int x = r.X + (e.ColumnIndex == 0 ? First(null) : Pad);
            TextRenderer.DrawText(g, e.Header.Text, Theme.Small, new Rectangle(x, r.Y, Math.Max(1, r.Right - x - 4), r.Height), Theme.Dim, WinLook.OneLine);
            using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);
        }

        void Item(object s, DrawListViewItemEventArgs e) { Paint(e.Graphics, e.Item, e.ItemIndex, e.Bounds); }
        /// <summary>Windows paints its own blue highlight after the row: each cell gets its part of the row again.</summary>
        void Cell(object s, DrawListViewSubItemEventArgs e)
        {
            int x = e.Item.Bounds.X; for (int i = 0; i < e.ColumnIndex; i++) x += lv.Columns[i].Width;
            var part = new Rectangle(x, e.Bounds.Y, e.Header.Width, e.Bounds.Height); if (part.Width <= 0) return;
            var was = e.Graphics.Save(); e.Graphics.SetClip(part, CombineMode.Intersect);
            Paint(e.Graphics, e.Item, e.ItemIndex, e.Item.Bounds);
            e.Graphics.Restore(was);
        }

        void Paint(Graphics g, ListViewItem it, int index, Rectangle at)
        {
            var row = new Rectangle(at.X, at.Y, Math.Max(at.Width, lv.ClientSize.Width - at.X), at.Height);
            if (row.Height <= 0) return;
            bool real = it.Tag != null, chosen = real && it.Selected;
            using (var b = new SolidBrush(lv.BackColor)) g.FillRectangle(b, row);
            if (!chosen && index != hot) using (var pen = new Pen(Theme.Mix(lv.BackColor, Theme.Border, 0.6))) g.DrawLine(pen, row.X + Pad, row.Bottom - 1, row.Right - Pad, row.Bottom - 1);
            WinLook.Row(g, row, chosen, real && index == hot, lv.BackColor);
            if (lv.CheckBoxes && real) WinLook.TickBox(g, new Rectangle(row.X + Pad - 2, row.Y + (row.Height - Mark) / 2, Mark, Mark), it.Checked, false, index == hot, true, lv.BackColor);
            // orange marks the last column (what to check, days left) and red the second (not in a patient); the rest of the row stays easy to read
            bool orange = it.ForeColor.ToArgb() == Theme.Orange.ToArgb(), red = it.ForeColor.ToArgb() == Theme.Red.ToArgb();
            Color ink = orange && !Theme.Dark ? Theme.Mix(Theme.Orange, Color.Black, 0.35) : it.ForeColor;
            int x = row.X;
            for (int i = 0; i < lv.Columns.Count; i++)
            {
                int w = lv.Columns[i].Width, tx = x + (i == 0 ? First(it) : Pad);
                if (i == 0 && lv.SmallImageList != null && lv.SmallImageList.ImageSize.Width > 1)
                {
                    int iw = lv.SmallImageList.ImageSize.Width, ih = lv.SmallImageList.ImageSize.Height, no = it.ImageKey != "" ? lv.SmallImageList.Images.IndexOfKey(it.ImageKey) : it.ImageIndex;
                    var box = new Rectangle(tx, row.Y + (row.Height - ih) / 2 + 3, iw - 6, ih - 6);
                    if (no >= 0) using (var pic = lv.SmallImageList.Images[no]) g.DrawImage(pic, box);
                    else using (var b = new SolidBrush(Theme.Field)) g.FillRectangle(b, box);
                    tx += iw + 4;
                }
                if (i < it.SubItems.Count) TextRenderer.DrawText(g, it.SubItems[i].Text, i == 0 && real ? Theme.Bold : lv.Font, new Rectangle(tx, row.Y, Math.Max(1, (real ? x + w : row.Right) - tx - 6), row.Height), (orange && i != lv.Columns.Count - 1) || (red && i != 1) ? Theme.Text : ink, WinLook.OneLine);
                x += w;
            }
        }

        /// <summary>In the dark theme Windows draws column lines in the empty part under the rows: painted over.</summary>
        class Rest : NativeWindow
        {
            ListView lv;
            public void Attach(ListView list) { ReleaseHandle(); lv = list; AssignHandle(list.Handle); }
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg != 0x0F || lv.IsDisposed || lv.Items.Count == 0) return;
                int y = lv.GetItemRect(lv.Items.Count - 1).Bottom;
                if (y < lv.ClientSize.Height) using (var g = Graphics.FromHwnd(m.HWnd)) using (var b = new SolidBrush(lv.BackColor)) g.FillRectangle(b, 0, y, lv.ClientSize.Width, lv.ClientSize.Height - y);
            }
        }

        /// <summary>Makes the row of column names as tall as the new rows need.</summary>
        class HeaderLook : NativeWindow
        {
            [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
            [StructLayout(LayoutKind.Sequential)] struct Hd { public IntPtr Rect, Pos; }
            [StructLayout(LayoutKind.Sequential)] struct Rc { public int L, T, R, B; }
            [StructLayout(LayoutKind.Sequential)] struct Wp { public IntPtr H, After; public int X, Y, Cx, Cy, Flags; }
            int tall;
            public void Attach(ListView lv)
            {
                ReleaseHandle(); tall = lv.Font.Height + 16;
                var h = SendMessage(lv.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero);   // LVM_GETHEADER
                if (h != IntPtr.Zero) AssignHandle(h);
            }
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg != 0x1205 || m.LParam == IntPtr.Zero) return;             // HDM_LAYOUT
                var hd = (Hd)Marshal.PtrToStructure(m.LParam, typeof(Hd));
                var wp = (Wp)Marshal.PtrToStructure(hd.Pos, typeof(Wp)); wp.Cy = tall; Marshal.StructureToPtr(wp, hd.Pos, false);
                var rc = (Rc)Marshal.PtrToStructure(hd.Rect, typeof(Rc)); rc.T = tall; Marshal.StructureToPtr(rc, hd.Rect, false);
            }
        }
    }

    /// <summary>The frame and inner margins of a plain text box, drawn in its border area; typing, selecting and scrolling stay Windows' own.</summary>
    class BoxLook : NativeWindow
    {
        [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, int flags);
        [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr rc, IntPtr rgn, int flags);
        [StructLayout(LayoutKind.Sequential)] struct Rc { public int L, T, R, B; }
        readonly TextBox c;

        public BoxLook(TextBox box)
        {
            c = box;
            if (!c.Multiline) { int h = c.Font.Height + 14; c.AutoSize = false; c.Height = h; }
            c.BorderStyle = BorderStyle.None; c.BackColor = WinLook.BoxFill(c); c.ForeColor = Theme.Text;
            c.ParentChanged += (s, e) => c.BackColor = WinLook.BoxFill(c);
            if (c.Multiline) WinLook.DarkBars(c);
            c.HandleCreated += (s, e) => Attach(); c.HandleDestroyed += (s, e) => ReleaseHandle();
            c.GotFocus += (s, e) => Edge(); c.LostFocus += (s, e) => Edge(); c.EnabledChanged += (s, e) => Edge();
            c.SizeChanged += (s, e) => Edge();
            if (c.IsHandleCreated) Attach();
        }
        void Attach() { ReleaseHandle(); AssignHandle(c.Handle); SetWindowPos(c.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x37); }     // size again: the margins are asked for
        void Edge() { if (Handle != IntPtr.Zero) RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x0401); }                      // the frame only

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x83)                                    // WM_NCCALCSIZE: the first rectangle is the text's place
            {
                var was = (Rc)Marshal.PtrToStructure(m.LParam, typeof(Rc));
                base.WndProc(ref m);
                var r = (Rc)Marshal.PtrToStructure(m.LParam, typeof(Rc));
                int y = c.Multiline ? 7 : Math.Max(2, (was.B - was.T - c.Font.Height) / 2);
                if (r.B - r.T > 2 * y + 4 && r.R - r.L > 30) { r.L += 10; r.R -= c.Multiline && r.R < was.R ? 3 : 10; r.T += y; r.B -= c.Multiline ? y : 2; }
                Marshal.StructureToPtr(r, m.LParam, false);
                return;
            }
            base.WndProc(ref m);
            if (m.Msg != 0x85) return;                            // WM_NCPAINT
            var dc = GetWindowDC(Handle);
            if (dc == IntPtr.Zero) return;
            try
            {
                using (var g = Graphics.FromHdc(dc))
                {
                    var o = c.PointToScreen(Point.Empty); var w = c.Bounds; var top = c.Parent != null ? c.Parent.PointToScreen(w.Location) : o;
                    var text = new Rectangle(o.X - top.X, o.Y - top.Y, c.ClientSize.Width, c.ClientSize.Height);
                    if (c.Multiline && w.Width - text.Right > SystemInformation.VerticalScrollBarWidth) text.Width += SystemInformation.VerticalScrollBarWidth;
                    g.ExcludeClip(text);
                    g.Clear(c.Parent != null ? c.Parent.BackColor : Theme.Back);
                    WinLook.Box(g, new Rectangle(0, 0, w.Width, w.Height), c.BackColor, c.Focused, c.Enabled);
                }
            }
            finally { ReleaseDC(Handle, dc); }
        }
    }

    /// <summary>A drop-down list: the same frame as the text boxes, a small arrow, tall rows.</summary>
    class ComboLook : NativeWindow
    {
        [StructLayout(LayoutKind.Sequential)] struct Ps { public IntPtr Dc; public int Erase, L, T, R, B, Restore, Inc; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Rest; }
        [DllImport("user32.dll")] static extern IntPtr BeginPaint(IntPtr h, ref Ps p);
        [DllImport("user32.dll")] static extern bool EndPaint(IntPtr h, ref Ps p);
        readonly ComboBox c;

        public ComboLook(ComboBox box)
        {
            c = box;
            c.DrawMode = DrawMode.OwnerDrawFixed; c.ItemHeight = c.Font.Height + 8; c.BackColor = Theme.Panel; c.ForeColor = Theme.Text;
            c.DrawItem += (s, e) =>
            {
                if (e.Index < 0 || (e.State & DrawItemState.ComboBoxEdit) != 0) return;
                using (var b = new SolidBrush(Theme.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
                WinLook.Row(e.Graphics, e.Bounds, false, (e.State & DrawItemState.Selected) != 0, Theme.Panel);
                Text(e.Graphics, c.GetItemText(c.Items[e.Index]), new Rectangle(e.Bounds.X + 12, e.Bounds.Y, e.Bounds.Width - 24, e.Bounds.Height));
            };
            c.HandleCreated += (s, e) => { ReleaseHandle(); AssignHandle(c.Handle); }; c.HandleDestroyed += (s, e) => ReleaseHandle();
            EventHandler again = (s, e) => c.Invalidate();
            c.SelectedIndexChanged += again; c.GotFocus += again; c.LostFocus += again; c.MouseEnter += again; c.MouseLeave += again; c.DropDownClosed += again; c.EnabledChanged += again;
            if (c.IsHandleCreated) AssignHandle(c.Handle);
        }
        void Text(Graphics g, string t, Rectangle r)
        {
            bool rtl = c.RightToLeft == RightToLeft.Yes;
            TextRenderer.DrawText(g, t, c.Font, r, c.Enabled ? Theme.Text : Theme.Dim, WinLook.OneLine | TextFormatFlags.NoPadding | (rtl ? TextFormatFlags.Right | TextFormatFlags.RightToLeft : TextFormatFlags.Left));
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x14) { m.Result = (IntPtr)1; return; }      // WM_ERASEBKGND: painted below
            if (m.Msg != 0x0F) { base.WndProc(ref m); return; }
            var ps = new Ps(); var dc = BeginPaint(Handle, ref ps);
            try
            {
                using (var g0 = Graphics.FromHdc(dc)) using (var bg = BufferedGraphicsManager.Current.Allocate(g0, new Rectangle(0, 0, c.Width, c.Height)))
                {
                    var g = bg.Graphics; bool rtl = c.RightToLeft == RightToLeft.Yes;
                    g.Clear(c.Parent != null ? c.Parent.BackColor : Theme.Back);
                    WinLook.Box(g, new Rectangle(0, 0, c.Width, c.Height), WinLook.BoxFill(c), c.Focused, c.Enabled);
                    Icons.Letter(g, "\uE70D", 8.5f * Theme.Zoom, new Rectangle(rtl ? 6 : c.Width - 30, 0, 24, c.Height), Theme.Dim);
                    Text(g, c.SelectedIndex >= 0 ? c.GetItemText(c.SelectedItem) : "", new Rectangle(rtl ? 32 : 12, 0, c.Width - 46, c.Height));
                    bg.Render(g0);
                }
            }
            finally { EndPaint(Handle, ref ps); }
        }
    }

    /// <summary>Windows' date (or time) box in the frame and colours of the other boxes, in the dark theme too. Every date box in the app is this one.</summary>
    public class DateTimePicker : System.Windows.Forms.DateTimePicker
    {
        [StructLayout(LayoutKind.Sequential)] struct Ps { public IntPtr Dc; public int Erase, L, T, R, B, Restore, Inc; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Rest; }
        [DllImport("user32.dll")] static extern IntPtr BeginPaint(IntPtr h, ref Ps p);
        [DllImport("user32.dll")] static extern bool EndPaint(IntPtr h, ref Ps p);
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); WinLook.DarkArrows(this); }
        public DateTimePicker() { SetStyle(ControlStyles.FixedHeight, false); Height = tall; }
        int tall = 34;
        /// <summary>The height. Windows keeps this box as low as its text, so the height is set here.</summary>
        public int Tall { get { return tall; } set { tall = value; Height = value; } }
        protected override void SetBoundsCore(int x, int y, int w, int h, BoundsSpecified what)
        {
            h = Math.Max(tall, Font.Height + 12);
            if (IsHandleCreated) WinLook.SetWindowPos(Handle, IntPtr.Zero, x, y, w, h, 0x14); else UpdateBounds(x, y, w, h);
        }
        protected override void ScaleControl(SizeF by, BoundsSpecified what) { tall = (int)Math.Round(tall * by.Height); base.ScaleControl(by, what); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x14) { m.Result = (IntPtr)1; return; }
            if (m.Msg != 0x0F || Width < 12 || Height < 12) { base.WndProc(ref m); return; }
            var ps = new Ps(); var dc = BeginPaint(Handle, ref ps);
            try
            {
                using (var pic = new Bitmap(Width, Height)) using (var g0 = Graphics.FromHdc(dc)) using (var bg = BufferedGraphicsManager.Current.Allocate(g0, ClientRectangle))
                {
                    using (var pg = Graphics.FromImage(pic))
                    {
                        pg.Clear(Color.White); var h = pg.GetHdc();
                        try { var p = Message.Create(Handle, 0x318, h, (IntPtr)4); base.WndProc(ref p); } finally { pg.ReleaseHdc(h); }   // WM_PRINTCLIENT
                    }
                    var g = bg.Graphics; Color fill = WinLook.BoxFill(this), ink = Theme.Text;
                    g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
                    WinLook.Box(g, ClientRectangle, fill, Focused, Enabled);
                    // white becomes the box's colour and black the text's
                    using (var a = new ImageAttributes())
                    {
                        a.SetColorMatrix(new ColorMatrix(new[] {
                            new[] { (fill.R - ink.R) / 255f, 0f, 0f, 0f, 0f }, new[] { 0f, (fill.G - ink.G) / 255f, 0f, 0f, 0f }, new[] { 0f, 0f, (fill.B - ink.B) / 255f, 0f, 0f },
                            new[] { 0f, 0f, 0f, 1f, 0f }, new[] { ink.R / 255f, ink.G / 255f, ink.B / 255f, 0f, 1f } }));
                        // the text a little further from the frame, the button at the right where Windows puts it
                        int btn = ShowUpDown ? 22 : 40, hh = Height - 6;
                        g.DrawImage(pic, new Rectangle(9, 3, Width - btn - 10, hh), 2, 3, Width - btn - 10, hh, GraphicsUnit.Pixel, a);
                        g.DrawImage(pic, new Rectangle(Width - btn, 3, btn - 4, hh), Width - btn, 3, btn - 4, hh, GraphicsUnit.Pixel, a);
                    }
                    bg.Render(g0);
                }
            }
            finally { EndPaint(Handle, ref ps); }
        }
    }

    /// <summary>Windows' number box in the frame of the other boxes, with small arrows. Every number box in the app is this one.</summary>
    public class NumericUpDown : System.Windows.Forms.NumericUpDown
    {
        public NumericUpDown()
        {
            SetStyle(ControlStyles.FixedHeight, false); BorderStyle = BorderStyle.None; Height = tall;
            var arrows = Controls[0]; var box = Controls[1];
            box.GotFocus += (s, e) => Invalidate(); box.LostFocus += (s, e) => Invalidate();
            arrows.Paint += (s, e) =>
            {
                e.Graphics.Clear(WinLook.BoxFill(this));
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float x = arrows.Width / 2f, up = arrows.Height * 0.27f, down = arrows.Height * 0.73f;
                using (var pen = new Pen(Enabled ? Theme.Dim : Theme.Border, 1.4f))
                {
                    e.Graphics.DrawLines(pen, new[] { new PointF(x - 4, up + 2), new PointF(x, up - 2), new PointF(x + 4, up + 2) });
                    e.Graphics.DrawLines(pen, new[] { new PointF(x - 4, down - 2), new PointF(x, down + 2), new PointF(x + 4, down - 2) });
                }
            };
        }
        int tall = 34;
        /// <summary>The height. Windows keeps this box as low as its text, so the height is set here.</summary>
        public int Tall { get { return tall; } set { tall = value; Height = value; } }
        protected override void SetBoundsCore(int x, int y, int w, int h, BoundsSpecified what)
        {
            h = Math.Max(tall, Font.Height + 12);
            if (IsHandleCreated) WinLook.SetWindowPos(Handle, IntPtr.Zero, x, y, w, h, 0x14); else UpdateBounds(x, y, w, h);
        }
        protected override void ScaleControl(SizeF by, BoundsSpecified what) { tall = (int)Math.Round(tall * by.Height); base.ScaleControl(by, what); }
        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); Place(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Place(); }      // Windows Forms puts them back at its own places here
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Place(); Invalidate(); }
        protected override void OnTextBoxResize(object source, EventArgs e) { }      // it would put them back too
        void Place()
        {
            if (Controls.Count < 2) return;
            Controls[0].SetBounds(Width - 25, 4, 20, Math.Max(8, Height - 8));
            int line = Font.Height + 1;
            Controls[1].SetBounds(8, Math.Max(1, (Height - line) / 2), Math.Max(10, Width - 36), line);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var fill = WinLook.BoxFill(this);
            if (BackColor != fill) { BackColor = fill; ForeColor = Theme.Text; }
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            WinLook.Box(e.Graphics, ClientRectangle, fill, Controls[1].Focused, Enabled);
        }
    }
}
