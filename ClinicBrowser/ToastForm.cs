using System;
using System.Drawing;
using System.Windows.Forms;

namespace ElhattabPortals
{
    // Small WhatsApp-style pop-up in the bottom-right corner. Never steals focus.
    class ToastForm : Form
    {
        string title = "", body = "";
        Action onClick;
        readonly Timer life = new Timer { Interval = 9000 };
        readonly Font fT = new Font("Segoe UI Semibold", 10.5f), fB = new Font("Segoe UI", 10f), fS = new Font("Segoe UI", 8f);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int a, int b, int c, int d, int e, int f);

        public ToastForm()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            Size = new Size(370, 104); BackColor = Color.FromArgb(0x33, 0x4E, 0x3D); DoubleBuffered = true; Cursor = Cursors.Hand;
            Region = Region.FromHrgn(CreateRoundRectRgn(0, 0, Width + 1, Height + 1, 22, 22));
            life.Tick += (s, e) => { life.Stop(); Hide(); };
            Click += (s, e) => { life.Stop(); Hide(); if (onClick != null) onClick(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80; return p; }      // NOACTIVATE | TOOLWINDOW
        }

        public void Present(string t, string b, Action click)
        {
            title = t; body = b; onClick = click;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - 16, wa.Bottom - Height - 16);
            Invalidate();
            if (!Visible) Show();
            life.Stop(); life.Start();
            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
        }

        static bool Arabic(string s) { foreach (char c in s) if (c >= 0x0600 && c <= 0x06FF) return true; return false; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var gold = new SolidBrush(Color.FromArgb(0xC2, 0xA4, 0x4D))) g.FillRectangle(gold, 0, 0, 7, Height);
            TextRenderer.DrawText(g, "Elhattab Dental Clinic · Messages", fS, new Point(20, 9), Color.FromArgb(0xC2, 0xA4, 0x4D));
            TextRenderer.DrawText(g, title, fT, new Rectangle(20, 24, Width - 36, 24), Color.White, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var fl = TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (Arabic(body)) fl |= TextFormatFlags.RightToLeft | TextFormatFlags.Right;
            TextRenderer.DrawText(g, body, fB, new Rectangle(20, 50, Width - 36, 46), Color.FromArgb(0xF8, 0xF3, 0xE4), fl);
        }

        protected override void Dispose(bool d) { if (d) { life.Dispose(); fT.Dispose(); fB.Dispose(); fS.Dispose(); } base.Dispose(d); }
    }
}
