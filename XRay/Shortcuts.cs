using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Keyboard shortcuts sheet (F1).</summary>
    public static class Shortcuts
    {
        static readonly string[][] Groups =
        {
            new[] { "Anywhere",
                "F1 or ?|This list", "Ctrl+F1|Help and Report a problem", "Ctrl+K or just type|Search patients", "Ctrl+N|New patient", "Ctrl+1 / 2 / 3 / 4 / 5|Patients · Inbox · Statistics · Settings · Clinic app",
                "F9|Chairside screen: welcome", "Shift+F9|Chairside screen: close", "Ctrl+D|Light / dark", "Ctrl+Shift+F|Hataba fixing X-rays: stop / start", "Esc|Back" },
            new[] { "Patients",
                "Arrow keys|Move between patients", "Enter|Open", "F2|Edit details", "P|Pin / unpin", "Delete|Delete patient", "Menu key|Options" },
            new[] { "A patient's page",
                "Arrow keys, Home, End|Move between X-rays", "Enter|Open in the viewer", "Space|Tick / untick", "Ctrl+A|Tick all", "S|Select mode",
                "R / Shift+R|Turn right / left", "T|Which teeth", "M|Move to another patient", "Ctrl+Z|Undo the last move", "X|Export", "Delete|Remove from the list",
                "F2 · N · P|Edit · Notes · Pin", "5 · 4 · 6 (number pad)|Case timer: start · pause · end", "Ctrl+I|Import files", "Backspace|Back to patients" },
            new[] { "Viewer",
                "← → · Home · End|Previous · next · first · last", "R / Shift+R ( ] / [ )|Turn right / left", "H|Mirror", "I|Inverse (again: back to HD)",
                "5|HD (every X-ray opens in HD)", "1 2 3 4|Soft · Natural · Crisp · Original", "S|Sharpen Off/1/2/3", "O|Low dose: clean the grain of a short exposure", "E · C|Endo · Color (again: back to HD)", "D · Shift+D|Bone density box · D1–D5 map", "+ − 0 Z|Zoom in · out · fit · 1:1",
                "L|Magnifier", "B|Compare (drag thumbnails onto the X-ray to add more)", "J|Hataba on / off", "Ctrl+Shift+J|Chat with Hataba", "F or F11|Full screen", "Shift+↑↓|Brightness", "Shift+←→|Contrast", "Ctrl+↑↓|Gamma", "Backspace|Reset adjustments",
                "M K A|Length · canal · angle", "Shift+C|Calibrate", "Q · Shift+Q · Y · X|Arrow · circle · pen · text", "G|Teach Hataba (draw around something)", "V|Show / hide marks", "Delete · Ctrl+Z|Remove last mark",
                "T · N|Teeth · note", "5 · 4 · 6 (number pad)|Case timer: start · pause · end", "U · W|Show on Chairside · back to welcome", "Ctrl+C · Ctrl+S · Ctrl+P · P|Copy · export · print · to phone", "Shift+P|Send on WhatsApp",
                "Right-click / Menu key|All options", "Right-drag|Brightness and contrast" },
            new[] { "Compare",
                "Wheel · drag · double-click|Zoom · move · fit", "L|Link on / off (zoom and move all together)", "0|Fit all", "A|Add an X-ray of this patient",
                "← →|Another earlier X-ray (with two shown)", "F or F11|Full screen", "Esc|Close" },
        };

        /// <summary>True while a text box has the focus, so typing "?" there stays a question mark.</summary>
        public static bool Typing(ContainerControl f)
        {
            Control c = f.ActiveControl;
            while (c is ContainerControl && ((ContainerControl)c).ActiveControl != null) c = ((ContainerControl)c).ActiveControl;
            return c is TextBoxBase || c is ComboBox;
        }

        /// <summary>Three columns: Compare goes under the patient's page.</summary>
        static int Column(int group) { return group <= 1 ? 0 : group == 4 ? 1 : group - 1; }

        public static void Show(IWin32Window owner)
        {
            using (var f = new Form { Text = "Keyboard shortcuts", StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, KeyPreview = true, AutoScaleMode = AutoScaleMode.Dpi, BackColor = Theme.Back, ClientSize = new Size(1340, 810) })
            {
                f.KeyDown += (a, e) => { if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.F1 || e.KeyCode == Keys.Enter) f.Close(); };
                // as tall as the longest column (the last viewer keys were cut off), or scrolled on a small screen
                int[] tall = { 92, 92, 92 };
                for (int gi = 0; gi < Groups.Length; gi++) tall[Column(gi)] += 44 + (Groups[gi].Length - 1) * 24 + 12 + 14;
                var scroll = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Back, AutoScroll = true }; Theme.DarkBars(scroll);
                var pb = new Panel { Dock = DockStyle.Top, Height = tall.Max() + 14, BackColor = Theme.Back };
                f.Load += (a, e) =>
                {
                    int room = Screen.FromControl(f).WorkingArea.Height - (f.Height - f.ClientSize.Height) - 10;
                    f.ClientSize = new Size(f.ClientSize.Width, Math.Min(pb.Height, room));
                    f.Location = new Point(f.Left, Math.Max(Screen.FromControl(f).WorkingArea.Top + 4, Screen.FromControl(f).WorkingArea.Top + (Screen.FromControl(f).WorkingArea.Height - f.Height) / 2));
                    scroll.Select();
                };
                pb.Paint += (a, e) =>
                {
                    var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                    TextRenderer.DrawText(g, "Keyboard shortcuts", new Font("Segoe UI Semibold", 18f), new Point(28, 18), Theme.Text);
                    TextRenderer.DrawText(g, "Everything in Elhattab X-Ray can be done from the keyboard. Esc closes this.", Theme.UiFont, new Point(30, 56), Theme.Dim);
                    int colW = (pb.Width - 28 * 2 - 40) / 3;
                    int[] ys = { 92, 92, 92 };
                    for (int gi = 0; gi < Groups.Length; gi++)
                    {
                        int col = Column(gi);
                        var grp = Groups[gi];
                        int x = 28 + col * (colW + 20), y = ys[col];
                        int h = 44 + (grp.Length - 1) * 24 + 12;
                        using (var p = Theme.Round(new RectangleF(x, y, colW, h), 16)) { using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, p); using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p); }
                        TextRenderer.DrawText(g, grp[0], Theme.Bold, new Point(x + 16, y + 12), Theme.Text);
                        int yy = y + 40;
                        for (int i = 1; i < grp.Length; i++)
                        {
                            var kv = grp[i].Split('|');
                            var ks = TextRenderer.MeasureText(kv[0], Theme.Small);
                            using (var p = Theme.Round(new RectangleF(x + 16, yy, ks.Width + 12, 20), 6)) using (var b = new SolidBrush(Theme.Field)) g.FillPath(b, p);
                            TextRenderer.DrawText(g, kv[0], Theme.Small, new Point(x + 22, yy + 3), Theme.Text);
                            TextRenderer.DrawText(g, kv[1], Theme.Small, new Point(x + 34 + ks.Width, yy + 3), Theme.Dim);
                            yy += 24;
                        }
                        ys[col] = y + h + 14;
                    }
                };
                scroll.Controls.Add(pb); f.Controls.Add(scroll);
                f.ShowDialog(owner);
            }
        }
    }
}
