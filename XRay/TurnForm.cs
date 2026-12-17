using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// Turning lessons: X-rays one by one so the doctor shows Hataba the right way up, in a second each.
    /// Its own window: the picture fills the middle, and a turning bar of its own sits along the bottom,
    /// so nothing covers the X-ray, the viewer's bars or Settings. Hataba turns each one his way first;
    /// Space (or Enter) says "this is the right way" and goes on. Every one becomes a turning lesson for his brain.
    /// </summary>
    public class TurnForm : Form
    {
        readonly List<XImage> queue;
        int ix = -1, saved, baseCount;
        XImage x; GrayImage g; Bitmap shown;
        int startRot; bool startFlip;
        readonly PictureBox pic;
        readonly Label title, count, guess;
        readonly TurnProgress progress;
        readonly HashSet<string> skipped = new HashSet<string>();

        public TurnForm()
        {
            Text = "Turning lessons for Hataba"; StartPosition = FormStartPosition.CenterScreen; WindowState = FormWindowState.Maximized;
            BackColor = Color.Black; ForeColor = Color.White; KeyPreview = true; Font = Theme.UiFont; Icon = MainForm.AppIcon;
            MinimumSize = new Size(1100, 640);

            // top strip: who, how many, how close he is
            var top = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = Theme.VPanel, Padding = new Padding(20, 10, 20, 8) };
            title = new Label { Dock = DockStyle.Left, Width = 420, Font = Theme.Big, ForeColor = Theme.VText, Text = "Turning lessons", AutoEllipsis = true };
            progress = new TurnProgress { Dock = DockStyle.Right, Width = 360 };
            count = new Label { Dock = DockStyle.Fill, ForeColor = Theme.VDim, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 12, 0) };
            top.Controls.Add(count); top.Controls.Add(progress); top.Controls.Add(title);

            // bottom: the turning bar (its own space, never over the picture)
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 112, BackColor = Theme.VPanel, Padding = new Padding(20, 8, 20, 10) };
            guess = new Label { Dock = DockStyle.Top, Height = 30, ForeColor = Theme.Gold, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.VPanel, Padding = new Padding(0) };
            row.Controls.Add(Btn("⟲  Left  ←", () => Turn(-90)));
            row.Controls.Add(Btn("⟳  Right  →", () => Turn(90)));
            row.Controls.Add(Btn("180°  ↓", () => Turn(180)));
            row.Controls.Add(Btn("Mirror  H", () => Mirror()));
            row.Controls.Add(Btn("Undo  R", () => Reset()));
            row.Controls.Add(Gap());
            row.Controls.Add(Btn("✓  Right way  (Space)", () => Save(), true));
            row.Controls.Add(Btn("Skip  S", () => Next()));
            row.Controls.Add(Btn("Finish  Esc", () => Close()));
            bar.Controls.Add(row); bar.Controls.Add(guess);

            var hint = new Label
            {
                Dock = DockStyle.Bottom, Height = 26, BackColor = Color.Black, ForeColor = Theme.VDim, Font = Theme.Small, TextAlign = ContentAlignment.MiddleCenter,
                Text = "Turn it the way you read it: upper crowns down, lower crowns up, patient's right on your left. Only the picture and its turn are kept for training, never names."
            };
            pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            Controls.Add(pic); Controls.Add(hint); Controls.Add(bar); Controls.Add(top);

            // X-rays he hasn't learnt the turn of yet (not labelled, not turned by hand), newest first
            var done = Brain.HandTurnedSet();
            queue = Store.AllImagesFull().Where(i => !i.Hidden && string.IsNullOrEmpty(i.Teeth) && !done.Contains(i.Id))
                .OrderByDescending(i => i.Taken).ToList();
            baseCount = Brain.TrainingCount;
            Shown += (s, e) => Next();
            FormClosed += (s, e) =>
            {
                if (shown != null) shown.Dispose();
                if (saved > 0) Hataba.Say("Thanks for " + saved + " turning lessons! Train my brain in Settings → Hataba so I learn them.", HatabaMood.Love, 10, null, "thanks");
            };
        }

        Button Btn(string t, Action a, bool main = false)
        {
            var b = new Button
            {
                Text = t, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlatStyle = FlatStyle.Flat, TabStop = false,
                ForeColor = main ? Color.Black : Theme.VText, BackColor = main ? Theme.Gold : Theme.VField,
                Font = main ? new Font("Segoe UI Semibold", 12f) : new Font("Segoe UI", 11f),
                Padding = new Padding(10, 6, 10, 6), Margin = new Padding(0, 4, 10, 0), MinimumSize = new Size(0, 46)
            };
            b.FlatAppearance.BorderSize = 0;
            b.Click += (s, e) => a();
            return b;
        }

        static Control Gap() { return new Panel { Width = 18, Height = 1, Margin = new Padding(0) }; }

        void Next()
        {
            if (x != null) { x.Rotation = startRot; x.FlipH = startFlip; skipped.Add(x.Id); }   // skipping changes nothing
            x = null;
            while (++ix < queue.Count)
            {
                var c = queue[ix];
                if (c == null || c.Hidden || skipped.Contains(c.Id) || string.IsNullOrEmpty(c.File) || !File.Exists(c.FullPath)) continue;
                try { g = ImageLoader.Load(c.FullPath); } catch { g = null; }
                if (g == null) continue;
                x = c; break;
            }
            if (x == null)
            {
                MessageBox.Show(this, saved > 0 ? "That's all of them. You gave Hataba " + saved + " turning lessons." : queue.Count == 0 ? "Every X-ray here is already a lesson for him (labelled or turned by hand)." : "That's all the X-rays.", "Turning lessons");
                Close(); return;
            }
            startRot = x.Rotation; startFlip = x.FlipH;
            var p = Store.GetPatient(x.PatientId);
            title.Text = p != null ? p.Name : "Inbox";
            count.Text = (ix + 1) + " of " + queue.Count + " still to teach   ·   taught now: " + saved;
            progress.Set(baseCount + saved);
            Suggest();
            Draw();
        }

        /// <summary>Hataba turns it his way first, when his brain is sure, so Space alone accepts it.</summary>
        void Suggest()
        {
            guess.Text = "";
            try
            {
                if (!Brain.Ready) { guess.Text = "Hataba has no trained brain yet, so turn each one yourself. These lessons are what teach him."; return; }
                var b = Brain.Look(g, x.Rotation, x.FlipH);
                if (b.Turn > 0)
                {
                    x.Rotation = x.FlipH ? Settings.Norm(x.Rotation - b.Turn) : Settings.Norm(x.Rotation + b.Turn);
                    guess.Text = "Hataba turned it " + (b.Turn == 180 ? "upside down" : b.Turn == 90 ? "90° right" : "90° left") + " (" + Math.Round(100 * b.TurnSure) + "% sure). Space if that's right, or turn it.";
                }
                else if (b.Turn == 0) guess.Text = "Hataba thinks it's already the right way (" + Math.Round(100 * b.TurnSure) + "% sure). Space if he's right.";
                else guess.Text = "Hataba isn't sure about this one. Turn it the right way, then press Space.";
            }
            catch (Exception ex) { Log.Write("Turning lessons: no suggestion", ex); }
        }

        void Draw()
        {
            if (x == null || g == null) return;
            var old = shown;
            try { shown = ImageOps.ToBitmap(ImageOps.Render(g, x)); } catch { shown = null; }
            pic.Image = shown;
            if (old != null) old.Dispose();
        }

        void Turn(int deg) { if (x == null) return; x.Rotation = Settings.Norm(x.Rotation + deg); Draw(); }
        void Mirror() { if (x == null) return; x.FlipH = !x.FlipH; Draw(); }
        void Reset() { if (x == null) return; x.Rotation = startRot; x.FlipH = startFlip; Suggest(); Draw(); }

        void Save()
        {
            if (x == null) return;
            try { Store.Update(x); } catch (Exception ex) { MessageBox.Show(this, "Couldn't save: " + ex.Message, "Turning lessons"); return; }
            Brain.NoteHandTurn(x);
            Session.HandTurn(x);
            var xi = x; var gi = g;
            System.Threading.Tasks.Task.Run(() => { try { Assistant.Learn(xi, gi, true); } catch { } });
            saved++;
            x = null;   // saved: Next() mustn't put the old turn back
            Next();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            switch (k)
            {
                case Keys.Left: case Keys.Q: Turn(-90); return true;
                case Keys.Right: case Keys.E: Turn(90); return true;
                case Keys.Down: case Keys.Up: Turn(180); return true;
                case Keys.H: Mirror(); return true;
                case Keys.R: Reset(); return true;
                case Keys.Space: case Keys.Enter: Save(); return true;
                case Keys.S: case Keys.PageDown: Next(); return true;
                case Keys.Escape: Close(); return true;
            }
            return base.ProcessCmdKey(ref msg, k);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (x != null) { x.Rotation = startRot; x.FlipH = startFlip; }   // the one on screen wasn't saved: leave it as it was
            base.OnFormClosing(e);
        }
    }

    /// <summary>How many turning lessons he has (labelled X-rays count too): 60 to train, 500 to be good.</summary>
    public class TurnProgress : Control
    {
        int n;
        public TurnProgress() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        public void Set(int lessons) { n = lessons; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.VPanel);
            int goal = n < 60 ? 60 : n < 500 ? 500 : 1000;
            string text = n < 60 ? n + " of 60 lessons: he can train at 60" : n < 500 ? n + " of 500 lessons: he turns well at 500" : n + " lessons: he's well trained";
            TextRenderer.DrawText(g, text, Theme.Small, new Point(0, 6), Theme.VText);
            var bar = new Rectangle(0, 32, Width - 1, 12);
            using (var b = new SolidBrush(Theme.VField)) g.FillRectangle(b, bar);
            int w = (int)(bar.Width * Math.Min(1.0, n / (double)goal));
            using (var b = new SolidBrush(Theme.Gold)) g.FillRectangle(b, bar.X, bar.Y, w, bar.Height);
        }
    }
}
