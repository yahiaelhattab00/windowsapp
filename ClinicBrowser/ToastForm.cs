using System;
using System.Drawing;
using System.Windows.Forms;

namespace ElhattabPortals
{
    // Small WhatsApp-style pop-up in the bottom-right corner. Never steals focus.
    // Urgent / reminder pop-ups stay until clicked or closed. A Reply button opens a small reply box.
    class ToastForm : Form
    {
        string title = "", body = "";
        bool urgent;
        Action onClick, onReply;
        Rectangle rReply = Rectangle.Empty, rClose;
        // a pop-up that must be seen (urgent, reminder) is never replaced: the next ones wait here until it is closed
        readonly System.Collections.Generic.Queue<Action> waiting = new System.Collections.Generic.Queue<Action>();
        float k = 1f;
        int S(int v) { return (int)Math.Round(v * k); }
        Rectangle R(int x, int y, int w, int h) { return new Rectangle(S(x), S(y), S(w), S(h)); }
        /// <summary>1 at 100 % display size, 1.5 at 150 %... (the text already grows by itself).</summary>
        public static float ScreenScale(Control c) { try { using (var g = c.CreateGraphics()) return Math.Max(1f, g.DpiX / 96f); } catch { return 1f; } }
        public string ShownTitle { get { return title; } }
        public int WaitingCount { get { return waiting.Count; } }
        readonly Timer life = new Timer { Interval = 9000 };
        readonly Font fT = new Font("Segoe UI Semibold", 10.5f), fB = new Font("Segoe UI", 10f), fS = new Font("Segoe UI", 8f), fK = new Font("Segoe UI Semibold", 9f);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int a, int b, int c, int d, int e, int f);

        public ToastForm()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            Size = new Size(370, 104); BackColor = Color.FromArgb(0x33, 0x4E, 0x3D); DoubleBuffered = true; Cursor = Cursors.Hand;
            life.Tick += (s, e) => Dismiss();
            MouseClick += (s, e) =>
            {
                if (rClose.Contains(e.Location)) { Dismiss(); return; }
                if (rReply != Rectangle.Empty && rReply.Contains(e.Location)) { var r = onReply; Dismiss(); if (r != null) r(); return; }
                var c = onClick; Dismiss(); if (c != null) c();
            };
        }

        /// <summary>Close this pop-up and show the next waiting one.</summary>
        public void Dismiss() { life.Stop(); Hide(); if (waiting.Count > 0) waiting.Dequeue()(); }
        /// <summary>Signed out: close it and forget the waiting ones.</summary>
        public void Clear() { waiting.Clear(); life.Stop(); Hide(); }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80; return p; }      // NOACTIVATE | TOOLWINDOW
        }

        public void Present(string t, string b, Action click, bool isUrgent = false, Action reply = null)
        {
            if (Visible && urgent) { if (waiting.Count < 20) waiting.Enqueue(() => Present(t, b, click, isUrgent, reply)); return; }
            k = ScreenScale(this); Width = S(370); rClose = R(334, 6, 28, 22);
            title = t; body = b; onClick = click; onReply = reply; urgent = isUrgent;
            Height = S(reply != null ? 132 : 104);
            rReply = reply != null ? R(20, 100, 80, 24) : Rectangle.Empty;
            Region = Region.FromHrgn(CreateRoundRectRgn(0, 0, Width + 1, Height + 1, S(22), S(22)));
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - 16, wa.Bottom - Height - 16);
            Invalidate();
            if (!Visible) Show();
            life.Stop(); if (!urgent) life.Start();                                   // urgent ones stay until clicked
            try
            {
                if (urgent) { System.Media.SystemSounds.Exclamation.Play(); System.Threading.Tasks.Task.Delay(700).ContinueWith(x => { try { System.Media.SystemSounds.Exclamation.Play(); } catch { } }); }
                else System.Media.SystemSounds.Asterisk.Play();
            }
            catch { }
        }

        static bool Arabic(string s) { foreach (char c in s) if (c >= 0x0600 && c <= 0x06FF) return true; return false; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var bar = urgent ? Color.FromArgb(0xE0, 0x4B, 0x3A) : Color.FromArgb(0xC2, 0xA4, 0x4D);
            using (var br = new SolidBrush(bar)) g.FillRectangle(br, 0, 0, S(7), Height);
            TextRenderer.DrawText(g, "Elhattab Dental Clinic · Messages", fS, new Point(S(20), S(9)), Color.FromArgb(0xC2, 0xA4, 0x4D));
            TextRenderer.DrawText(g, "✕", fK, rClose, Color.FromArgb(0xD8, 0xE0, 0xD6), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, title, fT, R(20, 24, 334, 24), urgent ? Color.FromArgb(0xFF, 0xC9, 0xC2) : Color.White, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var fl = TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (Arabic(body)) fl |= TextFormatFlags.RightToLeft | TextFormatFlags.Right;
            TextRenderer.DrawText(g, body, fB, R(20, 50, 334, rReply == Rectangle.Empty ? 46 : 44), Color.FromArgb(0xF8, 0xF3, 0xE4), fl);
            if (rReply != Rectangle.Empty)
            {
                using (var br = new SolidBrush(Color.FromArgb(0xC2, 0xA4, 0x4D))) g.FillRectangle(br, rReply);
                TextRenderer.DrawText(g, "Reply", fK, rReply, Color.FromArgb(0x33, 0x4E, 0x3D), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        protected override void Dispose(bool d) { if (d) { life.Dispose(); fT.Dispose(); fB.Dispose(); fS.Dispose(); fK.Dispose(); } base.Dispose(d); }
    }
}
