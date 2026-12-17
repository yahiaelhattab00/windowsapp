using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// Hataba's card (2.76): opens when you click him. What he kept for you (with 👍 / 👎), today's X-rays and
    /// likely retakes, how often he's been right, and Quiz me / Do Not Disturb / Chat. Same retro look as his bubble.
    /// The numbers are counted in the background so the click never waits.
    /// </summary>
    public class HatabaCard : Form
    {
        readonly HatabaBuddy buddy;
        readonly Label note, stats, dnd;
        readonly Button up, down, nap;
        static readonly Font mono = new Font("Consolas", 10f, FontStyle.Bold);
        static readonly Font small = new Font("Consolas", 9f);
        static readonly Font head = new Font("Consolas", 9f, FontStyle.Bold);
        static readonly Color paper = Color.FromArgb(38, 30, 28), ink = Color.FromArgb(246, 238, 220), gold = Color.FromArgb(255, 204, 92), green = Color.FromArgb(70, 120, 88);
        string noteKind;
        float K { get { return buddy.Host.DeviceDpi / 96f; } }
        int P(float v) { return (int)Math.Round(v * K); }

        public HatabaCard(HatabaBuddy b)
        {
            buddy = b;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            BackColor = paper; ForeColor = ink; DoubleBuffered = true; KeyPreview = true;
            int w = P(330), pad = P(12), y = P(30);

            var close = new Label { Text = "✕", Font = head, ForeColor = gold, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(w - P(30), P(2), P(26), P(22)), Cursor = Cursors.Hand, BackColor = green };
            close.Click += (s, e) => Close();
            Controls.Add(close);

            dnd = new Label { Font = small, ForeColor = gold, AutoSize = false, Bounds = new Rectangle(pad, y, w - 2 * pad, P(18)) };
            Controls.Add(dnd); y += P(20);

            note = new Label { Font = mono, ForeColor = ink, AutoSize = false, Bounds = new Rectangle(pad, y, w - 2 * pad, P(20)) };
            Controls.Add(note);
            up = Btn("👍", P(40)); down = Btn("👎", P(40));
            up.Click += (s, e) => Vote(1); down.Click += (s, e) => Vote(-1);

            stats = new Label { Font = small, ForeColor = ink, AutoSize = false, Text = "Counting today's X-rays…" };
            Controls.Add(stats);

            var quiz = Btn("Quiz me", P(86));
            quiz.Click += (s, e) => { Close(); var q = Hataba.OpenQuiz; if (q != null) q(); };
            nap = Btn("", P(128));
            nap.Click += (s, e) => { if (Hataba.Dnd) Hataba.WakeUp(); else Hataba.Nap(TimeSpan.FromHours(1)); Close(); };
            var chat = Btn("Chat", P(70));
            chat.Click += (s, e) => { Close(); buddy.OpenChat(); };

            Fill(w, pad, y);
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Deactivate += (s, e) => { if (!IsDisposed) BeginInvoke((Action)(() => { if (!IsDisposed && !ContainsFocus) Close(); })); };
            Count();

            // lay the bottom row out once the note's height is known
            buttons = new[] { quiz, nap, chat };
        }
        Button[] buttons;

        Button Btn(string text, int width)
        {
            var b = new Button { Text = text, Font = head, ForeColor = Color.White, BackColor = green, FlatStyle = FlatStyle.Flat, Size = new Size(width, P(26)), Cursor = Cursors.Hand, TabStop = false };
            b.FlatAppearance.BorderColor = Color.FromArgb(20, 16, 14); b.FlatAppearance.BorderSize = 1;
            Controls.Add(b);
            return b;
        }

        void Fill(int w, int pad, int y)
        {
            dnd.Text = Hataba.Dnd ? "z z  " + Hataba.DndText : (Hataba.Talks ? "Talking by himself" : "Quiet — he speaks when you click him");
            string n = buddy.Note; noteKind = buddy.NoteKind;
            if (n == null) { n = buddy.WhatNowText(); noteKind = null; }
            if (string.IsNullOrEmpty(n)) n = "Nothing waiting for you.";
            note.Text = n;
            int tw = w - 2 * pad - (noteKind != null ? P(90) : 0);
            using (var g = CreateGraphics())
                note.Size = new Size(tw, Math.Min(P(160), TextRenderer.MeasureText(g, n, mono, new Size(tw, 1000), TextFormatFlags.WordBreak).Height + P(4)));
            up.Visible = down.Visible = noteKind != null;
            up.Location = new Point(w - pad - P(84), y); down.Location = new Point(w - pad - P(40), y);
            y += Math.Max(note.Height, noteKind != null ? P(28) : 0) + P(10);
            stats.Bounds = new Rectangle(pad, y, w - 2 * pad, P(78)); y += P(84);
            nap.Text = Hataba.Dnd ? "Wake him up" : "Do Not Disturb 1 h";
            int x = pad;
            foreach (var b in buttons ?? new Button[0]) { b.Location = new Point(x, y); x += b.Width + P(6); }
            ClientSize = new Size(w, y + P(26) + pad);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Fill(P(330), P(12), P(50));
            Place();
        }

        void Vote(int v)
        {
            if (noteKind == null) return;
            Hataba.SetVote(noteKind, v);
            string k = Hataba.KindName(noteKind);
            buddy.ClearNote();
            noteKind = null; up.Visible = down.Visible = false;
            note.Text = v > 0 ? "👍 I'll keep telling you " + k + ", even when I'm quiet." : "👎 Okay — no more " + k + ". Settings → Hataba brings it back.";
        }

        // ---- numbers, counted off the UI thread (KP's database can be slow)
        void Count()
        {
            Task.Run(() =>
            {
                string text;
                try { text = Numbers(); }
                catch (Exception ex) { Log.Write("Hataba's card numbers", ex); text = "I couldn't count today's X-rays just now."; }
                try { if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)(() => { if (!IsDisposed) stats.Text = text; })); } catch { }
            });
        }

        internal static string Numbers()
        {
            var s = Settings.Current;
            var today = DateTime.Today;
            var list = Store.AllImages().Where(x => x.TakenAt >= today).OrderBy(x => x.TakenAt).ToList();
            int shown = list.Count(x => !x.Hidden);
            int retakes = Retakes(list);
            var lines = new List<string>();
            lines.Add("Today: " + shown + " X-ray" + (shown == 1 ? "" : "s") + (retakes > 0 ? ", about " + retakes + " retake" + (retakes == 1 ? "" : "s") : ", no retakes"));
            var mem = Assistant.Mem;
            int r = mem.Right, wr = mem.Wrong;
            lines.Add(Rate("My findings", r, wr));
            if (s != null) lines.Add(Rate("My turns", s.HatabaTurnsRight, s.HatabaTurnsWrong));
            if (s != null) lines.Add(s.HatabaQuizAsked > 0 ? "Quiz: you and I agreed on " + s.HatabaQuizMatched + " of " + s.HatabaQuizAsked : "Quiz: not tried yet");
            return string.Join("\n", lines);
        }

        static string Rate(string what, int right, int wrong)
        {
            int n = right + wrong;
            if (n < 3) return what + ": not enough marks yet";
            return what + ": right " + (int)Math.Round(100.0 * right / n) + "% (" + right + " of " + n + ")";
        }

        /// <summary>Likely retakes: a shot of the same patient within 3 minutes of the last one, on the same teeth
        /// (or both unlabelled), not part of a series mount; and X-rays removed the same day.</summary>
        internal static int Retakes(List<XImage> today)
        {
            int n = 0;
            XImage last = null;
            foreach (var x in today.Where(x => string.IsNullOrEmpty(x.SeriesId)))
            {
                if (last != null && last.PatientId == x.PatientId && !string.IsNullOrEmpty(x.PatientId)
                    && (x.TakenAt - last.TakenAt).TotalMinutes <= 3 && (last.Teeth ?? "") == (x.Teeth ?? "")) n++;
                else if (x.Hidden) n++;
                last = x;
            }
            return n;
        }

        // ---- beside him, off the X-ray
        void Place()
        {
            var scr = Screen.FromControl(buddy).WorkingArea;
            var b = buddy.Bounds; int w = Width, h = Height, m = P(6);
            var pic = buddy.AvoidOnScreen();
            var tries = new[]
            {
                new Point(b.Left + b.Width / 2 - w + P(46), b.Top - h - m),
                new Point(b.Left - w - m, b.Top + b.Height / 2 - h / 2),
                new Point(b.Right + m, b.Top + b.Height / 2 - h / 2),
                new Point(b.Left + b.Width / 2 - w + P(46), b.Bottom + m),
            };
            Point best = tries[0]; long bestCover = long.MaxValue;
            foreach (var t in tries)
            {
                int x = Math.Max(scr.Left + 4, Math.Min(scr.Right - w - 4, t.X)), y = Math.Max(scr.Top + 4, Math.Min(scr.Bottom - h - 4, t.Y));
                var r = new Rectangle(x, y, w, h);
                var a = Rectangle.Intersect(r, pic); var c = Rectangle.Intersect(r, b);
                long cover = (pic.IsEmpty ? 0 : (long)a.Width * a.Height) + (long)c.Width * c.Height * 2;
                if (cover < bestCover) { bestCover = cover; best = new Point(x, y); }
            }
            Location = best;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics; int bd = P(3);
            using (var hb = new SolidBrush(green)) g.FillRectangle(hb, 0, 0, Width, P(26));
            using (var pen = new Pen(Color.FromArgb(20, 16, 14), bd)) g.DrawRectangle(pen, bd / 2, bd / 2, Width - bd, Height - bd);
            TextRenderer.DrawText(g, "▶ HATABA · حطبة", head, new Rectangle(P(10), 0, Width - P(44), P(26)), gold, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }
    }
}
