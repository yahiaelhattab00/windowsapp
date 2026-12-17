using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// Teaching mode: unlabelled X-rays one after another, labelled in a few seconds each.
    /// Turn with ← → (or Q/E), mirror with H, type the main tooth (FDI, e.g. 46), Enter saves and goes on,
    /// S skips, Esc closes. Hataba pre-fills his guess, so Enter alone accepts it.
    /// </summary>
    public class TeachForm : Form
    {
        readonly List<XImage> queue;
        int ix = -1, saved;
        XImage x; GrayImage g; Bitmap shown;
        readonly PictureBox pic;
        readonly TextBox teeth;
        readonly Label title, guess, help, count;
        readonly HashSet<string> skipped = new HashSet<string>();
        int unlabelled, baseLabels, newLabels;
        readonly ToothChart chart;
        readonly LabelProgress progress;

        // Quiz (2.76): 5 X-rays, Hataba keeps his guess hidden, you label it, then you see if you agreed. Your label is a lesson.
        readonly bool quiz;
        int quizGuess, quizAsked, quizMatched;
        string lastResult;
        const int QuizSize = 5;

        public TeachForm() : this(false) { }

        public TeachForm(bool quiz)
        {
            this.quiz = quiz;
            Text = quiz ? "Quiz with Hataba" : "Teaching Hataba"; StartPosition = FormStartPosition.CenterScreen; WindowState = FormWindowState.Maximized;
            BackColor = Color.Black; ForeColor = Color.White; KeyPreview = true; Font = Theme.UiFont;
            Icon = MainForm.AppIcon;

            var side = new Panel { Dock = DockStyle.Right, Width = 380, BackColor = Theme.VPanel, Padding = new Padding(22) };
            pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            Controls.Add(pic); Controls.Add(side);

            title = new Label { Dock = DockStyle.Top, Height = 56, Font = Theme.Big, ForeColor = Theme.VText, Text = quiz ? "Quiz with Hataba" : "Teach Hataba" };
            count = new Label { Dock = DockStyle.Top, Height = 46, ForeColor = Theme.VDim };
            var tl = new Label { Dock = DockStyle.Top, Height = 28, Text = "MAIN TOOTH (FDI) — e.g. 46, or 16 17", ForeColor = Theme.VDim, Font = Theme.Caps };
            teeth = new TextBox { Dock = DockStyle.Top, Font = new Font("Segoe UI Semibold", 26f), BackColor = Theme.VField, ForeColor = Theme.VText, BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center };
            teeth.KeyPress += (s, e) => { if (!char.IsDigit(e.KeyChar) && e.KeyChar != ' ' && !char.IsControl(e.KeyChar)) e.Handled = true; };
            guess = new Label { Dock = DockStyle.Top, Height = 90, ForeColor = Theme.Gold, Padding = new Padding(0, 10, 0, 0) };
            chart = new ToothChart { Dock = DockStyle.Top, Height = 104 };
            chart.Toggled += n =>
            {
                var nums = ElhattabXRay.Teeth.Parse(teeth.Text);
                if (nums.Contains(n)) nums.Remove(n); else nums.Add(n);
                teeth.Text = string.Join(" ", nums); teeth.SelectionStart = teeth.Text.Length; teeth.Focus();
            };
            teeth.TextChanged += (s, e) => chart.SetTeeth(ElhattabXRay.Teeth.Parse(teeth.Text));
            progress = new LabelProgress { Dock = DockStyle.Top, Height = 54 };
            help = new Label
            {
                Dock = DockStyle.Fill, ForeColor = Theme.VDim, Font = Theme.Small,
                Text = "Turn it so it looks the way you read it (upper crowns down, patient's right on your left), then type the main tooth or click it on the chart.\n\n"
                     + "←  →   turn 90°   (or Q / E)\nH   mirror\nEnter   save and next\nS   skip\nBackspace   fix the number\nEsc   finish\n\n"
                     + "Every X-ray you label goes into Hataba's training set (only the picture and the tooth number, never names). "
                     + "60 labels let him train; 500+ make him really good."
            };
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, BackColor = Theme.VPanel };
            row.Controls.Add(Btn("Save ⏎", () => Save()));
            row.Controls.Add(Btn("Skip", () => Next()));
            row.Controls.Add(Btn("Finish", () => Close()));
            side.Controls.Add(help); side.Controls.Add(row); side.Controls.Add(guess); side.Controls.Add(chart); side.Controls.Add(teeth); side.Controls.Add(tl); side.Controls.Add(count); side.Controls.Add(progress); side.Controls.Add(title);

            // every X-ray, one by one: unlabelled first (newest first), then the labelled ones to check
            var all = Store.AllImagesFull().Where(i => !i.Hidden).ToList();
            queue = all.Where(i => string.IsNullOrEmpty(i.Teeth)).OrderByDescending(i => i.Taken)
                .Concat(all.Where(i => !string.IsNullOrEmpty(i.Teeth)).OrderByDescending(i => i.Taken)).ToList();
            if (quiz)
            {
                // five: unlabelled first (so each answer is a new lesson), then random labelled ones
                var rnd = new Random();
                queue = all.Where(i => string.IsNullOrEmpty(i.Teeth)).OrderByDescending(i => i.Taken).Take(40).OrderBy(i => rnd.Next())
                    .Concat(all.Where(i => !string.IsNullOrEmpty(i.Teeth)).OrderBy(i => rnd.Next())).Take(QuizSize * 3).ToList();
                help.Text = "Hataba has made his guess and hidden it. Type the main tooth (or click it on the chart) and press Enter — then you'll see if you agreed.\n\n"
                          + "←  →   turn 90°   (or Q / E)\nH   mirror\nEnter   answer and next\nS   skip\nEsc   stop\n\n"
                          + "Your answer is saved as the X-ray's label and becomes one of his lessons.";
            }
            unlabelled = all.Count(i => string.IsNullOrEmpty(i.Teeth));
            baseLabels = Brain.LabelledCount;
            Shown += (s, e) => Next();
            FormClosed += (s, e) => { if (shown != null) shown.Dispose(); if (quiz) { QuizDone(); return; } if (saved > 0) Hataba.Say("Thanks for teaching me " + saved + " X-rays! Train my brain in Settings → Hataba when you have enough.", HatabaMood.Love, 10, null, "thanks"); };
        }

        Button Btn(string t, Action a)
        {
            var b = new Button { Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, ForeColor = Theme.VText, BackColor = Theme.VField, Margin = new Padding(0, 6, 8, 0), TabStop = false };
            b.FlatAppearance.BorderSize = 0; b.Click += (s, e) => { a(); teeth.Focus(); };
            return b;
        }

        void Next()
        {
            if (x != null) skipped.Add(x.Id);
            x = null;
            while (++ix < queue.Count)
            {
                var c = queue[ix];
                if (c == null || c.Hidden || skipped.Contains(c.Id) || string.IsNullOrEmpty(c.File) || !File.Exists(c.FullPath)) continue;
                try { g = ImageLoader.Load(c.FullPath); } catch { g = null; }
                if (g == null) continue;
                x = c; break;
            }
            if (quiz && saved >= QuizSize) x = null;
            if (x == null && quiz) { Close(); return; }
            if (x == null) { MessageBox.Show(this, saved > 0 ? "That's all of them — you taught Hataba " + saved + " X-rays." : queue.Count == 0 ? "I couldn't find any X-rays. Is KP Dental's data folder reachable?" : "That's all the X-rays.", "Teaching Hataba"); Close(); return; }
            var p = Store.GetPatient(x.PatientId);
            bool review = !string.IsNullOrEmpty(x.Teeth);
            title.Text = (p != null ? p.Name : "Inbox");
            count.Text = (review ? "CHECKING A LABELLED ONE" : "NEW — not labelled yet") + "   ·   " + (ix + 1) + " of " + queue.Count + " (" + unlabelled + " unlabelled)\nTaught now: " + saved;
            progress.Set(baseLabels + newLabels);
            if (quiz)
            {
                count.Text = "QUIZ   ·   X-ray " + (saved + 1) + " of " + QuizSize + (lastResult != null ? "\n" + lastResult : "");
                QuizGuess(); Draw(); teeth.Focus(); return;
            }
            if (!review) Suggest();
            else { teeth.Text = x.Teeth; teeth.SelectAll(); guess.Text = "Labelled " + x.Teeth + ". Enter if right, or type the right tooth and turn it if needed. (S skips.)"; }
            Draw();
            teeth.Focus();
        }

        void Suggest()
        {
            teeth.Text = ""; guess.Text = "";
            if (x == null || g == null) return;
            try
            {
                string tj, ts;
                if (Assistant.TaughtJawSide(x.Id, out tj, out ts)) { guess.Text = "You taught me: " + (tj + " " + ts).Trim().ToLower() + ". Type the tooth and press Enter."; teeth.SelectAll(); return; }
                var b = Brain.Look(g, x.Rotation, x.FlipH);
                string how; char side = CrownFinder.FindSide(g, out how);
                int turned = x.FlipH ? Settings.Norm(x.Rotation - b.Turn) : Settings.Norm(x.Rotation + b.Turn);
                if (b.Turn > 0 && OrientFix.Upright(side, x.Rotation, turned))
                {
                    x.Rotation = x.FlipH ? Settings.Norm(x.Rotation - b.Turn) : Settings.Norm(x.Rotation + b.Turn);   // turn it his way first
                    b = Brain.Look(g, x.Rotation, x.FlipH);
                }
                string say = "";
                if (b.Fdi > 0) { teeth.Text = b.Fdi.ToString(); say = "Hataba thinks: tooth " + b.Fdi + " (" + Math.Round(100 * Math.Min(b.JawSure, Math.Min(b.SideSure, b.PosSure))) + "% sure). Enter if right."; }
                else if (b.Any) say = "Hataba thinks: " + (b.Jaw + " " + b.Side).Trim().ToLower() + (b.Pos > 0 ? ", tooth position " + b.Pos : "") + ".";
                else
                {
                    var an = Anatomy.Read(g, x);
                    if (an.Jaw != "" || an.Side != "") say = "Hataba guesses: " + (an.Jaw + " " + an.Side).Trim().ToLower() + (an.Teeth() != "" ? " · " + an.Teeth() : "") + " (not trained yet).";
                }
                guess.Text = say;
                teeth.SelectAll();
            }
            catch (Exception ex) { Log.Write("Teaching: no suggestion", ex); }
        }

        void QuizGuess()
        {
            teeth.Text = ""; quizGuess = 0;
            guess.Text = "Hataba has his guess. What tooth is it?";
            try { var b = Brain.Look(g, x.Rotation, x.FlipH); quizGuess = b.Fdi; }
            catch (Exception ex) { Log.Write("Quiz: no guess", ex); }
            if (quizGuess == 0) guess.Text = "Hataba isn't sure about this one — your answer teaches him.";
        }

        void QuizDone()
        {
            var s = Settings.Current;
            if (s != null)
            {
                s.HatabaQuizAsked += quizAsked; s.HatabaQuizMatched += quizMatched; s.HatabaQuizDay = DateTime.Today.ToString("yyyy-MM-dd");
                try { s.Save(); } catch { }
            }
            if (saved == 0) return;
            Hataba.Say(quizAsked == 0 ? "Thanks — " + saved + " new lessons for me. I wasn't sure about any of them yet."
                : quizMatched == quizAsked ? "We agreed on all " + quizAsked + "! Thanks for the quiz. 🎉"
                : "We agreed on " + quizMatched + " of " + quizAsked + ". I'll learn the ones I missed — thanks!", quizMatched == quizAsked && quizAsked > 0 ? HatabaMood.Party : HatabaMood.Love, 8);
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

        void Save()
        {
            if (x == null) return;
            var nums = ElhattabXRay.Teeth.Parse(teeth.Text);
            if (nums.Count == 0 || nums.Any(n => n % 10 < 1 || n % 10 > 8 || n / 10 < 1 || n / 10 > 4)) { System.Media.SystemSounds.Beep.Play(); guess.Text = "Type the tooth like 46 (adult FDI: 11–48)."; return; }
            if (string.IsNullOrEmpty(x.Teeth)) { newLabels++; unlabelled = Math.Max(0, unlabelled - 1); }
            x.Teeth = string.Join(" ", nums);
            try { Store.Update(x); } catch (Exception ex) { MessageBox.Show(this, "Couldn't save: " + ex.Message, "Teaching Hataba"); return; }
            var xi = x; var gi = g;
            System.Threading.Tasks.Task.Run(() => { try { Assistant.Learn(xi, gi, true); } catch { } });
            saved++;
            if (quiz)
            {
                if (quizGuess > 0)
                {
                    quizAsked++; bool same = nums.Contains(quizGuess); if (same) quizMatched++;
                    lastResult = "Last one: you " + x.Teeth + ", Hataba " + quizGuess + (same ? " — agreed ✓" : " — he'll learn yours");
                }
                else lastResult = "Last one: you " + x.Teeth + " — a new lesson for him";
            }
            Next();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            switch (k)
            {
                case Keys.Left: case Keys.Q: Turn(-90); return true;
                case Keys.Right: case Keys.E: Turn(90); return true;
                case Keys.H: if (x != null) { x.FlipH = !x.FlipH; Draw(); } return true;
                case Keys.Enter: Save(); return true;
                case Keys.S: case Keys.PageDown: Next(); return true;
                case Keys.Escape: Close(); return true;
            }
            return base.ProcessCmdKey(ref msg, k);
        }
    }

    /// <summary>A small FDI chart: click a tooth to add it to the label (click again to take it off).</summary>
    public class ToothChart : Control
    {
        static readonly int[][] Rows = { new[] { 18, 17, 16, 15, 14, 13, 12, 11, 21, 22, 23, 24, 25, 26, 27, 28 }, new[] { 48, 47, 46, 45, 44, 43, 42, 41, 31, 32, 33, 34, 35, 36, 37, 38 } };
        HashSet<int> on = new HashSet<int>();
        int hover;
        public event Action<int> Toggled;
        public ToothChart() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; Font = Theme.Small; }
        public void SetTeeth(IEnumerable<int> teeth) { on = new HashSet<int>(teeth); Invalidate(); }

        RectangleF Cell(int r, int i)
        {
            float gap = 6, w = (Width - gap) / 16f, h = (Height - 30) / 2f;
            return new RectangleF(i * w + (i >= 8 ? gap : 0) + 1, 16 + r * (h + 6), w - 2, h);
        }
        int At(Point p)
        {
            for (int r = 0; r < 2; r++) for (int i = 0; i < 16; i++) if (Cell(r, i).Contains(p)) return Rows[r][i];
            return 0;
        }
        protected override void OnMouseMove(MouseEventArgs e) { int h = At(e.Location); if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { hover = 0; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { int n = At(e.Location); if (n > 0) { var t = Toggled; if (t != null) t(n); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.VPanel);
            TextRenderer.DrawText(g, "PATIENT'S RIGHT", Theme.Small, new Point(0, 0), Theme.VDim);
            var lsz = TextRenderer.MeasureText("LEFT", Theme.Small);
            TextRenderer.DrawText(g, "LEFT", Theme.Small, new Point(Width - lsz.Width, 0), Theme.VDim);
            for (int r = 0; r < 2; r++)
                for (int i = 0; i < 16; i++)
                {
                    int n = Rows[r][i]; var c = Cell(r, i); bool sel = on.Contains(n);
                    using (var b = new SolidBrush(sel ? Theme.Gold : n == hover ? ControlPaint.Light(Theme.VField, 0.4f) : Theme.VField)) g.FillRectangle(b, c);
                    TextRenderer.DrawText(g, n.ToString(), Theme.Small, Rectangle.Round(c), sel ? Color.Black : Theme.VText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            using (var p = new Pen(Theme.VDim)) { float mid = Cell(0, 8).Left - 3.5f; g.DrawLine(p, mid, 14, mid, Height - 2); g.DrawLine(p, 0, Cell(1, 0).Top - 3.5f, Width, Cell(1, 0).Top - 3.5f); }
        }
    }

    /// <summary>How close Hataba is to training: 60 labels to start, 500 to be really good.</summary>
    public class LabelProgress : Control
    {
        int n;
        public LabelProgress() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        public void Set(int labels) { n = labels; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.VPanel);
            int goal = n < 60 ? 60 : n < 500 ? 500 : 1000;
            string text = n < 60 ? n + " of 60 labels — he can train at 60" : n < 500 ? n + " of 500 labels — he's good at 500" : n + " labels — he's well trained 🎓";
            TextRenderer.DrawText(g, text, Theme.Small, new Point(0, 4), Theme.VText);
            var bar = new Rectangle(0, 28, Width - 1, 12);
            using (var b = new SolidBrush(Theme.VField)) g.FillRectangle(b, bar);
            int w = (int)(bar.Width * Math.Min(1.0, n / (double)goal));
            using (var b = new SolidBrush(Theme.Gold)) g.FillRectangle(b, bar.X, bar.Y, w, bar.Height);
            if (goal == 500) { int x60 = (int)(bar.Width * 60 / 500.0); using (var p = new Pen(Theme.VText)) g.DrawLine(p, x60, bar.Y - 2, x60, bar.Bottom + 1); }
        }
    }
}
