using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ElhattabSuggest
{
    /// <summary>"Suggest" tab (X-Ray 2.99, Portals 1.7; one file used by both): a slim tab on the right edge of each big window. The doctor
    /// writes a suggestion or a problem, types his clinic password, and it goes to the clinic app (/_say/send), where his Claude reads it
    /// and works on it. The password is checked there; here it is only kept in memory for 10 minutes, never written to disk.</summary>
    public static class Suggest
    {
        public static string Endpoint = "https://app.elhattab.online/_say/send";
        public static string App = "", Version = "";
        /// <summary>Which windows get the tab (never the screen patients look at).</summary>
        public static Func<Form, bool> Wanted = f => true;
        /// <summary>Names the screen that is open, for the message. Never a patient's name.</summary>
        public static Func<Form, Task<string>> ScreenOf = f => Task.FromResult(f.GetType().Name);
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        static Timer timer;
        static string key = ""; static DateTime until = DateTime.MinValue;
        internal static string Draft = "";
        internal static bool Unlocked { get { if (DateTime.Now >= until) key = ""; return key != ""; } }

        /// <summary>Call once on the window thread. Looks for new windows every second, and puts the tab back when a window was rebuilt.</summary>
        public static void Start(string app, string version)
        {
            App = app; Version = version;
            if (timer != null) return;
            timer = new Timer { Interval = 1000 };
            timer.Tick += (s, e) => { try { Look(); } catch { } };
            timer.Start();
        }

        public static void Look()
        {
            foreach (Form f in Application.OpenForms.Cast<Form>().ToList())
            {
                if (f.IsDisposed || !f.Visible || f.WindowState == FormWindowState.Minimized || f is SuggestForm) continue;
                var t = f.Controls.OfType<SuggestTab>().FirstOrDefault();
                if (t == null) { if (!Wanted(f)) continue; t = new SuggestTab(); f.Controls.Add(t); }
                t.Place();
            }
        }

        public class Answer { public bool Ok; public bool Password; public string Msg = ""; }

        internal static async Task<Answer> Send(string text, string pw, string screen)
        {
            try
            {
                string use = Unlocked ? key : pw;
                var js = new JavaScriptSerializer();
                string body = js.Serialize(new Dictionary<string, object> { { "pw", use }, { "app", App }, { "screen", screen }, { "ver", Version }, { "pc", Environment.MachineName }, { "text", text } });
                using (var c = new StringContent(body, Encoding.UTF8, "application/json"))
                using (var r = await http.PostAsync(Endpoint, c))
                {
                    var a = Read(await r.Content.ReadAsStringAsync());
                    if (a.Ok) { key = use; until = DateTime.Now.AddMinutes(10); }
                    if (a.Password) key = "";
                    return a;
                }
            }
            catch { return new Answer { Msg = "Not sent. Check the internet and try again." }; }
        }

        public static Answer Read(string json)
        {
            var a = new Answer { Msg = "Not sent. Please try again." };
            try
            {
                var o = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json); object v;
                a.Ok = o.TryGetValue("ok", out v) && v is bool && (bool)v;
                a.Password = o.TryGetValue("pw", out v) && v is bool && (bool)v;
                if (o.TryGetValue("msg", out v) && v != null) a.Msg = v.ToString();
            }
            catch { }
            return a;
        }
    }

    /// <summary>The slim "Suggest" tab itself. It never takes the keyboard from the window.</summary>
    public class SuggestTab : Control
    {
        bool over;
        public SuggestTab()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false; Cursor = Cursors.Hand; Text = "Suggest"; AccessibleName = "Suggest a change"; AccessibleRole = AccessibleRole.PushButton;
        }
        /// <summary>On the right edge, a little below the middle, in front of everything else.</summary>
        public void Place()
        {
            var f = Parent; if (f == null) return;
            int w = LogicalToDeviceUnits(15), h = LogicalToDeviceUnits(74);
            var r = new Rectangle(f.ClientSize.Width - w, f.ClientSize.Height * 58 / 100, w, h);
            if (Bounds != r)
            {
                Bounds = r;
                using (var p = Shape()) { var old = Region; Region = new Region(p); if (old != null) old.Dispose(); }
            }
            if (f.Controls.GetChildIndex(this) != 0) BringToFront();
        }
        GraphicsPath Shape()
        {
            int d = LogicalToDeviceUnits(12); var p = new GraphicsPath();
            p.AddArc(0, 0, d, d, 180, 90); p.AddLine(Width, 0, Width, Height); p.AddArc(0, Height - d, d, d, 90, 90); p.CloseFigure();
            return p;
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(over ? Color.FromArgb(0x3F, 0x8F, 0x62) : Color.FromArgb(0x33, 0x4E, 0x3D));
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var font = new Font("Segoe UI Semibold", LogicalToDeviceUnits(11), GraphicsUnit.Pixel))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.TranslateTransform(Width / 2f, Height / 2f); g.RotateTransform(90);
                g.DrawString(Text, font, Brushes.White, 0, 0, sf);
            }
        }
        protected override async void OnClick(EventArgs e)
        {
            base.OnClick(e);
            var f = FindForm(); if (f == null) return;
            string screen = f.GetType().Name;
            try { screen = await Suggest.ScreenOf(f) ?? screen; } catch { }
            if (f.IsDisposed) return;
            using (var d = new SuggestForm(screen)) d.ShowDialog(f);
        }
    }

    /// <summary>The small window: what to change, the doctor's password, Send.</summary>
    public class SuggestForm : Form
    {
        readonly string screen;
        readonly TextBox box = new TextBox { Multiline = true, AcceptsReturn = true, MaxLength = 2000, ScrollBars = ScrollBars.Vertical, AccessibleName = "What should change" };
        readonly TextBox pw = new TextBox { UseSystemPasswordChar = true, AccessibleName = "Clinic app password" };
        readonly Label pwL = new Label { Text = "Doctor's clinic app password", AutoSize = true }, msg = new Label { AutoSize = false };
        readonly Button send = new Button { Text = "Send" }, close = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
        bool sending;

        public SuggestForm(string screenName)
        {
            screen = screenName;
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Suggestion or problem"; Font = new Font("Segoe UI", 10f); BackColor = Color.White; ForeColor = Color.FromArgb(0x1F, 0x2A, 0x24);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(420, 334);
            var l = new Label { Text = "What should change on this screen?", AutoSize = true, Location = new Point(16, 14), Font = new Font("Segoe UI Semibold", 11f) };
            box.SetBounds(16, 42, 388, 130); box.Text = Suggest.Draft;
            var n = new Label { Text = "Goes to Claude to fix. Please leave out patient names.", AutoSize = true, Location = new Point(16, 178), ForeColor = Color.DimGray, Font = new Font("Segoe UI", 9f) };
            pwL.Location = new Point(16, 206); pw.SetBounds(16, 228, 388, 27);
            msg.SetBounds(16, 262, 388, 22);
            close.SetBounds(212, 290, 92, 32); send.SetBounds(312, 290, 92, 32);
            send.FlatStyle = FlatStyle.Flat; send.FlatAppearance.BorderSize = 0; send.BackColor = Color.FromArgb(0x33, 0x4E, 0x3D); send.ForeColor = Color.White;
            box.TabIndex = 0; pw.TabIndex = 1; send.TabIndex = 2; close.TabIndex = 3;
            Controls.AddRange(new Control[] { l, box, n, pwL, pw, msg, close, send });
            pwL.Visible = pw.Visible = !Suggest.Unlocked;
            CancelButton = close;
            box.TextChanged += (s, e) => Suggest.Draft = box.Text;
            pw.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Go(); } };
            send.Click += (s, e) => Go();
        }

        void Say(string t, bool ok) { msg.ForeColor = ok ? Color.FromArgb(0x2E, 0x7D, 0x4F) : Color.FromArgb(0xB3, 0x26, 0x1E); msg.Text = t; }

        async void Go()
        {
            if (sending) return;
            if (box.Text.Trim() == "") { Say("Write something first.", false); box.Focus(); return; }
            if (!Suggest.Unlocked && pw.Text == "") { pwL.Visible = pw.Visible = true; Say("Type the password.", false); pw.Focus(); return; }
            sending = true; send.Enabled = false; Say("Sending...", true);
            var a = await Suggest.Send(box.Text.Trim(), pw.Text, screen);
            if (a.Ok) Suggest.Draft = "";
            if (IsDisposed) return;
            sending = false; send.Enabled = true;
            if (a.Ok)
            {
                Say("Sent. Claude will work on it.", true); send.Enabled = false; box.ReadOnly = true;
                await Task.Delay(1500);
                if (!IsDisposed) Close();
                return;
            }
            Say(a.Msg, false);
            if (a.Password) { pwL.Visible = pw.Visible = true; pw.Clear(); pw.Focus(); }
        }
    }
}
