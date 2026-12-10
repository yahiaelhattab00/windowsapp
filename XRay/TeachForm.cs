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
        int unlabelled;

        public TeachForm()
        {
            Text = "Teaching Hataba"; StartPosition = FormStartPosition.CenterScreen; WindowState = FormWindowState.Maximized;
            BackColor = Color.Black; ForeColor = Color.White; KeyPreview = true; Font = Theme.UiFont;
            Icon = MainForm.AppIcon;

            var side = new Panel { Dock = DockStyle.Right, Width = 380, BackColor = Theme.VPanel, Padding = new Padding(22) };
            pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            Controls.Add(pic); Controls.Add(side);

            title = new Label { Dock = DockStyle.Top, Height = 56, Font = Theme.Big, ForeColor = Theme.VText, Text = "Teach Hataba" };
            count = new Label { Dock = DockStyle.Top, Height = 46, ForeColor = Theme.VDim };
            var tl = new Label { Dock = DockStyle.Top, Height = 28, Text = "MAIN TOOTH (FDI) — e.g. 46, or 16 17", ForeColor = Theme.VDim, Font = Theme.Caps };
            teeth = new TextBox { Dock = DockStyle.Top, Font = new Font("Segoe UI Semibold", 26f), BackColor = Theme.VField, ForeColor = Theme.VText, BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center };
            teeth.KeyPress += (s, e) => { if (!char.IsDigit(e.KeyChar) && e.KeyChar != ' ' && !char.IsControl(e.KeyChar)) e.Handled = true; };
            guess = new Label { Dock = DockStyle.Top, Height = 90, ForeColor = Theme.Gold, Padding = new Padding(0, 10, 0, 0) };
            help = new Label
            {
                Dock = DockStyle.Fill, ForeColor = Theme.VDim, Font = Theme.Small,
                Text = "Turn it so it looks the way you read it (upper crowns down, patient's right on your left), then type the main tooth.\n\n"
                     + "←  →   turn 90°   (or Q / E)\nH   mirror\nEnter   save and next\nS   skip\nBackspace   fix the number\nEsc   finish\n\n"
                     + "Every X-ray you label goes into Hataba's training set (only the picture and the tooth number, never names). "
                     + "60 labels let him train; 500+ make him really good."
            };
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, BackColor = Theme.VPanel };
            row.Controls.Add(Btn("Save ⏎", () => Save()));
            row.Controls.Add(Btn("Skip", () => Next()));
            row.Controls.Add(Btn("Finish", () => Close()));
            side.Controls.Add(help); side.Controls.Add(row); side.Controls.Add(guess); side.Controls.Add(teeth); side.Controls.Add(tl); side.Controls.Add(count); side.Controls.Add(title);

            // every X-ray, one by one: unlabelled first (newest first), then the labelled ones to check
            var all = Store.AllImagesFull().Where(i => !i.Hidden).ToList();
            queue = all.Where(i => string.IsNullOrEmpty(i.Teeth)).OrderByDescending(i => i.Taken)
                .Concat(all.Where(i => !string.IsNullOrEmpty(i.Teeth)).OrderByDescending(i => i.Taken)).ToList();
            unlabelled = all.Count(i => string.IsNullOrEmpty(i.Teeth));
            Shown += (s, e) => Next();
            FormClosed += (s, e) => { if (shown != null) shown.Dispose(); if (saved > 0) Hataba.Say("Thanks for teaching me " + saved + " X-rays! Train my brain in Settings → Hataba when you have enough.", HatabaMood.Love, 10); };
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
            if (x == null) { MessageBox.Show(this, saved > 0 ? "That's all of them — you taught Hataba " + saved + " X-rays." : queue.Count == 0 ? "I couldn't find any X-rays. Is KP Dental's data folder reachable?" : "That's all the X-rays.", "Teaching Hataba"); Close(); return; }
            var p = Store.GetPatient(x.PatientId);
            bool review = !string.IsNullOrEmpty(x.Teeth);
            title.Text = (p != null ? p.Name : "Inbox");
            count.Text = (review ? "CHECKING A LABELLED ONE" : "NEW — not labelled yet") + "   ·   " + (ix + 1) + " of " + queue.Count + " (" + unlabelled + " unlabelled)\nTaught now: " + saved + "   ·   in his training set: " + Brain.LabelledCount;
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
                var b = Brain.Look(g, x.Rotation, x.FlipH);
                if (b.Turn > 0)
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
            x.Teeth = string.Join(" ", nums);
            try { Store.Update(x); } catch (Exception ex) { MessageBox.Show(this, "Couldn't save: " + ex.Message, "Teaching Hataba"); return; }
            var xi = x; var gi = g;
            System.Threading.Tasks.Task.Run(() => { try { Assistant.Learn(xi, gi, true); } catch { } });
            saved++;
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
}
