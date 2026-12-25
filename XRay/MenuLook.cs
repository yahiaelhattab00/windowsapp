using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// How every right-click and drop-down menu looks: the app's own colours (dark over the X-ray viewer and Compare),
    /// roomy rows, the keyboard shortcut in its own column at the right, and Delete / Remove in red.
    /// The menus themselves are not changed: "Name   (Key)" in a menu's text is drawn as a name and a key.
    /// Set once for the whole program (Program.cs).
    /// </summary>
    public class MenuLook : ToolStripProfessionalRenderer
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int what, ref int value, int size);
        static readonly Regex Key = new Regex(@"^(.*\S)\s{2,}\(([^()]+)\)$");
        static readonly Regex Risky = new Regex(@"^(Delete|Remove)\b");
        static bool rounded;       // Windows 11 rounds the corners and draws the edge itself

        /// <summary>True over the viewer and Compare, which are dark in the light theme too.</summary>
        static bool OnDark(ToolStrip t)
        {
            for (int i = 0; i < 6 && t != null; i++)
            {
                var c = t as ContextMenuStrip;
                if (c != null) { var f = c.SourceControl != null ? c.SourceControl.FindForm() : null; return f is ViewerForm || f is CompareForm; }
                var d = t as ToolStripDropDown;
                t = d != null && d.OwnerItem != null ? d.OwnerItem.Owner : null;
            }
            return false;
        }
        static Color Back(ToolStrip t) { return OnDark(t) ? Theme.Mix(Theme.VPanel, Color.White, 0.04) : Theme.Panel; }
        static Color Fore(ToolStrip t) { return OnDark(t) ? Theme.VText : Theme.Text; }
        static Color Quiet(ToolStrip t) { return OnDark(t) ? Theme.VDim : Theme.Dim; }
        static Color Line(ToolStrip t) { return Theme.Mix(Back(t), Fore(t), 0.14); }

        // ---- size: taller rows, but a long menu still fits the screen
        protected override void InitializeItem(ToolStripItem item)
        {
            base.InitializeItem(item);
            try
            {
                var menu = item.Owner as ToolStripDropDownMenu;
                if (menu == null) return;
                if (menu.Items.Count <= 1)
                {
                    menu.Font = Theme.UiFont;
                    menu.HandleCreated -= Round; menu.HandleCreated += Round;
                    if (menu.IsHandleCreated) Round(menu, EventArgs.Empty);
                }
                int n = menu.Items.OfType<ToolStripMenuItem>().Count() + (menu.Items.Contains(item) ? 0 : 1);
                int room = Screen.FromPoint(Cursor.Position).WorkingArea.Height * 9 / 10 / Math.Max(1, n) - Theme.UiFont.Height - 3;
                int pad = Math.Max(1, Math.Min(Theme.Z(6), room / 2));
                foreach (var it in menu.Items.OfType<ToolStripMenuItem>().Concat(new[] { item as ToolStripMenuItem }))
                    if (it != null && it.Padding.Top != pad) it.Padding = new Padding(0, pad, 0, pad);
            }
            catch (Exception ex) { Log.Write("Menu look", ex); }
        }

        static void Round(object sender, EventArgs e)
        {
            try
            {
                var t = (ToolStrip)sender;
                int v = 2;                                                    // DWMWA_WINDOW_CORNER_PREFERENCE = round
                rounded = DwmSetWindowAttribute(t.Handle, 33, ref v, 4) == 0;
                if (rounded) { int c = ColorTranslator.ToWin32(Line(t)); DwmSetWindowAttribute(t.Handle, 34, ref c, 4); }   // DWMWA_BORDER_COLOR
            }
            catch { rounded = false; }                                        // Windows 10: square corners and our own thin edge
        }

        // ---- drawing
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { using (var b = new SolidBrush(Back(e.ToolStrip))) e.Graphics.FillRectangle(b, e.AffectedBounds); }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (rounded) return;
            using (var p = new Pen(Theme.Mix(Back(e.ToolStrip), Fore(e.ToolStrip), 0.22))) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var it = e.Item;
            if (!it.Enabled || !(it.Selected || it.Pressed)) return;
            var g = e.Graphics; var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            Color hot = Risky.IsMatch(it.Text ?? "") ? Red(it.Owner) : OnDark(it.Owner) ? Color.White : Theme.Primary;
            using (var p = Theme.Round(new RectangleF(4.5f, 0.5f, it.Width - 9, it.Height - 2), Theme.Z(8)))
            using (var b = new SolidBrush(Theme.Mix(Back(it.Owner), hot, 0.11))) g.FillPath(b, p);
            g.SmoothingMode = old;
        }

        static Color Red(ToolStrip t) { return OnDark(t) || Theme.Dark ? Color.FromArgb(255, 138, 128) : Color.FromArgb(186, 38, 38); }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var it = e.Item; var own = it.Owner;
            if (e.TextDirection != ToolStripTextDirection.Horizontal || own == null) { base.OnRenderItemText(e); return; }
            Color ink = !it.Enabled || it is ToolStripLabel ? Quiet(own) : Risky.IsMatch(e.Text ?? "") ? Red(own) : Fore(own);
            var m = Key.Match(e.Text ?? "");
            string name = m.Success ? m.Groups[1].Value : e.Text;
            TextRenderer.DrawText(e.Graphics, name, e.TextFont, e.TextRectangle, ink, e.TextFormat);
            if (!m.Success) return;
            var mi = it as ToolStripMenuItem;
            int right = it.Width - Theme.Z(mi != null && mi.HasDropDownItems ? 26 : 14);
            TextRenderer.DrawText(e.Graphics, m.Groups[2].Value, Theme.Small, new Rectangle(e.TextRectangle.X, e.TextRectangle.Y, Math.Max(10, right - e.TextRectangle.X), e.TextRectangle.Height), Quiet(own), e.TextFormat | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var t = e.Item.Owner;
            var r = e.ImageRectangle; r = new Rectangle(r.X, 0, r.Width, e.Item.Height);
            if (e.Item.Image == null) Icons.Letter(e.Graphics, "\uE73E", 11f * Theme.Zoom, r, OnDark(t) ? Theme.VAccent : Theme.Dark ? Theme.Accent : Theme.Primary);
            else base.OnRenderItemCheck(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            if (e.Direction != ArrowDirection.Right || e.Item == null) { e.ArrowColor = e.Item != null ? Quiet(e.Item.Owner) : Theme.Dim; base.OnRenderArrow(e); return; }
            Icons.Letter(e.Graphics, "\uE76C", 9f * Theme.Zoom, new Rectangle(e.ArrowRectangle.X, 0, e.ArrowRectangle.Width, e.Item.Height), Quiet(e.Item.Owner));
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            if (e.Vertical) { base.OnRenderSeparator(e); return; }
            using (var p = new Pen(Line(e.Item.Owner))) e.Graphics.DrawLine(p, 12, e.Item.Height / 2, e.Item.Width - 12, e.Item.Height / 2);
        }
    }
}
