using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabPortals
{
    // Small reply box opened from a pop-up (type an answer without opening the app).
    class ReplyForm : Form
    {
        readonly TextBox tb = new TextBox { Multiline = true, MaxLength = 500, Font = new Font("Segoe UI", 10.5f), Dock = DockStyle.Top, Height = 78 };
        readonly Button send = new Button { Text = "Send", Width = 84, Height = 30, BackColor = Color.FromArgb(0x33, 0x4E, 0x3D), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        readonly Label err = new Label { AutoSize = false, ForeColor = Color.Firebrick, Height = 20, Dock = DockStyle.Bottom };

        public ReplyForm(string who, Func<string, Task<string>> onSend)     // onSend returns "" when sent, else an error text
        {
            Text = "Reply to " + who; FormBorderStyle = FormBorderStyle.FixedToolWindow; TopMost = true; StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(360, 150); BackColor = Color.FromArgb(0xF8, 0xF3, 0xE4); ShowInTaskbar = false;
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0) };
            send.Location = new Point(276, 8); send.FlatAppearance.BorderSize = 0; pad.Controls.Add(send);
            Controls.Add(pad); Controls.Add(err); Controls.Add(tb);
            float k = ToastForm.ScreenScale(this); if (k != 1f) Scale(new SizeF(k, k));       // bigger on screens set to 125 %, 150 %...
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - 16, wa.Bottom - Height - 16);
            Func<Task> go = async () =>
            {
                var t = tb.Text.Trim(); if (t.Length == 0) return;
                send.Enabled = false; err.Text = "";
                string r; try { r = await onSend(t); } catch (Exception ex) { r = ex.Message; }
                if (string.IsNullOrEmpty(r)) Close(); else { err.Text = r; send.Enabled = true; }
            };
            send.Click += async (s, e) => await go();
            tb.KeyDown += async (s, e) => { if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; await go(); } else if (e.KeyCode == Keys.Escape) Close(); };
            Shown += (s, e) => { Activate(); tb.Focus(); };
        }
    }
}
