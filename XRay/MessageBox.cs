using System;
using System.Drawing;
using System.Linq;
using System.Media;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Every message and question of the app, in the app's own look. It stands in for Windows' MessageBox (same name, same answers, same keys),
    /// and hands over to it when there is no window thread to draw on (a crash while opening, a helper thread).</summary>
    public static class MessageBox
    {
        internal static bool Always;      // self-test: there is no message loop there
        public static DialogResult Show(string text, string title = "", MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None, MessageBoxDefaultButton first = MessageBoxDefaultButton.Button1)
        { return Show(null, text, title, buttons, icon, first); }

        public static DialogResult Show(IWin32Window owner, string text, string title = "", MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None, MessageBoxDefaultButton first = MessageBoxDefaultButton.Button1)
        {
            var c = owner as Control;
            if ((Application.MessageLoop || Always) && !(c != null && (c.IsDisposed || c.InvokeRequired)))
            {
                Box box = null;
                try { box = new Box(text ?? "", title ?? "", buttons, icon, first); }
                catch (Exception ex) { Log.Write("Message window", ex); }
                if (box != null) using (box) return box.Ask(c != null ? c.FindForm() : Form.ActiveForm);
            }
            return owner == null ? System.Windows.Forms.MessageBox.Show(text, title, buttons, icon, first) : System.Windows.Forms.MessageBox.Show(owner, text, title, buttons, icon, first);
        }

        class Box : Form
        {
            readonly string text; readonly MessageBoxButtons kind; readonly MessageBoxIcon icon;

            public Box(string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton first)
            {
                this.text = text; kind = buttons; this.icon = icon;
                Text = title == "" ? "Elhattab X-Ray" : title; Font = Theme.UiFont; BackColor = Theme.Panel; ForeColor = Theme.Text;
                FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; ShowIcon = false; KeyPreview = true;

                // the first sentence is the message; what follows it is smaller print below
                string say = text.Trim().Replace("\r\n", "\n"), more = "";
                int cut = say.IndexOf("\n\n", StringComparison.Ordinal);
                if (cut > 0 && cut <= 160) { more = say.Substring(cut + 2).Trim(); say = say.Substring(0, cut); }
                var big = Theme.F("Segoe UI Semibold", 11.5f);
                const int left = 24, wide = 420; int x = left + (icon == MessageBoxIcon.None ? 0 : 50), y = 22;
                var how = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
                int w = Math.Max(300, Math.Min(wide, Math.Max(Measure(say, more == "" && say.Length > 160 ? Font : big, wide, how).Width, more == "" ? 0 : Measure(more, Font, wide, how).Width) + 8));
                var body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, AutoScroll = true };
                y = Add(body, say, more == "" && say.Length > 160 ? Font : big, Theme.Text, x, y, w, how) + 8;
                if (more != "") y = Add(body, more, Font, Theme.Dim, x, y, w, how) + 8;
                if (icon != MessageBoxIcon.None) { var mark = new Panel { Bounds = new Rectangle(left, 22, 34, 34), BackColor = Theme.Panel }; mark.Paint += (s, e) => Mark(e.Graphics, mark.ClientRectangle); body.Controls.Add(mark); y = Math.Max(y, 66); }

                var foot = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = Theme.Back };
                var answers = buttons == MessageBoxButtons.OK ? new[] { DialogResult.OK } : buttons == MessageBoxButtons.OKCancel ? new[] { DialogResult.OK, DialogResult.Cancel }
                    : buttons == MessageBoxButtons.YesNo ? new[] { DialogResult.Yes, DialogResult.No } : buttons == MessageBoxButtons.YesNoCancel ? new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel }
                    : buttons == MessageBoxButtons.RetryCancel ? new[] { DialogResult.Retry, DialogResult.Cancel } : new[] { DialogResult.Abort, DialogResult.Retry, DialogResult.Ignore };
                int main = Math.Min(answers.Length - 1, (int)first >> 8);
                int bw = 104, full = Math.Max(x + w + left, answers.Length * (bw + 8) + 2 * left);
                for (int i = 0; i < answers.Length; i++)
                {
                    var b = Theme.Btn(answers[i].ToString(), null, bw, i == main); b.DialogResult = answers[i]; b.TabIndex = i; b.Height = 34;
                    b.Location = new Point(full - left - (answers.Length - i) * (bw + 8) + 8, 15); foot.Controls.Add(b);
                    if (i == main) AcceptButton = b;
                    if (answers[i] == DialogResult.Cancel || answers.Length == 1) CancelButton = b;
                }
                if (CancelButton == null) ControlBox = false;               // Yes or No: Windows' own box can't be closed without an answer either
                int max = Screen.FromPoint(Cursor.Position).WorkingArea.Height * 7 / 10;
                ClientSize = new Size(full + (y + 14 > max ? SystemInformation.VerticalScrollBarWidth : 0), Math.Min(y + 14, max) + foot.Height);
                Controls.Add(body); Controls.Add(foot);
                ActiveControl = (Control)AcceptButton;
                WinLook.Dress(this);
            }

            static Size Measure(string t, Font f, int w, TextFormatFlags how) { return TextRenderer.MeasureText(t, f, new Size(w, int.MaxValue), how); }

            static int Add(Panel to, string t, Font f, Color ink, int x, int y, int w, TextFormatFlags how)
            {
                int h = Measure(t, f, w, how).Height + 2;
                var l = new Label { Bounds = new Rectangle(x, y, w, h), BackColor = Theme.Panel, UseMnemonic = false };
                l.Paint += (s, e) => TextRenderer.DrawText(e.Graphics, t, f, l.ClientRectangle, ink, how);
                l.AccessibleName = t;
                to.Controls.Add(l);
                return y + h;
            }

            void Mark(Graphics g, Rectangle r)
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Color c = icon == MessageBoxIcon.Warning ? Theme.Orange : icon == MessageBoxIcon.Error ? Theme.Red : WinLook.Lead;
                using (var b = new SolidBrush(Theme.Mix(Theme.Panel, c, 0.18))) g.FillEllipse(b, 0, 0, r.Width - 1, r.Height - 1);
                TextRenderer.DrawText(g, icon == MessageBoxIcon.Question ? "?" : icon == MessageBoxIcon.Error ? "×" : icon == MessageBoxIcon.Warning ? "!" : "i", Theme.F("Segoe UI Semibold", 14f), r, Theme.Dark ? c : Theme.Mix(c, Color.Black, 0.2), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            public DialogResult Ask(Form over)
            {
                bool seen = over != null && over.Visible && over.WindowState != FormWindowState.Minimized;
                StartPosition = seen ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
                TopMost = !seen || over.TopMost;
                Shown += (s, e) => Activate();
                if (icon == MessageBoxIcon.Warning) SystemSounds.Exclamation.Play(); else if (icon == MessageBoxIcon.Error) SystemSounds.Hand.Play();
                else if (icon == MessageBoxIcon.Question) SystemSounds.Question.Play(); else if (icon == MessageBoxIcon.Information) SystemSounds.Asterisk.Play();
                var r = seen ? ShowDialog(over) : ShowDialog();
                return kind == MessageBoxButtons.OK ? DialogResult.OK : r;
            }

            /// <summary>The first letter of an answer (Y, N), and Ctrl+C to copy the message, as in Windows' own box.</summary>
            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.Control && e.KeyCode == Keys.C) { try { Clipboard.SetText(Text + "\r\n\r\n" + text.Replace("\r\n", "\n").Replace("\n", "\r\n")); } catch { } e.Handled = true; return; }
                if (e.Control || e.Alt) return;
                var b = Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<Pill>()).FirstOrDefault(p => p.Text.StartsWith(e.KeyCode.ToString(), StringComparison.Ordinal) && e.KeyCode >= Keys.A && e.KeyCode <= Keys.Z);
                if (b != null) { e.Handled = e.SuppressKeyPress = true; b.PerformClick(); }
            }
        }
    }
}
