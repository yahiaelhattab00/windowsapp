using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// Little games to play with Hataba between patients:
    /// Cavity bugs (zap the bugs before they eat the tooth), Brush · Floss · Bug (rock-paper-scissors, dental style),
    /// Which way up? (you and Hataba race to put your own X-rays the right way up), X O (HatabaXO.cs) and Super Hataba (HatabaRun.cs).
    /// Opened from his right-click menu, or by telling him "let's play".
    /// </summary>
    public partial class HatabaGames : Form
    {
        static HatabaGames open;
        /// <summary>Opens the games window (or brings it forward). Safe to call from any thread.</summary>
        public static void Open() { Open(null); }

        /// <summary>Opens the games window; start = "run" goes straight into Super Hataba, "xo" into X O.</summary>
        public static void Open(string start)
        {
            var host = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f is MainForm) ?? Application.OpenForms.Cast<Form>().FirstOrDefault();
            if (host == null) return;
            Action go = () =>
            {
                if (open != null && !open.IsDisposed) open.Activate();
                else { open = new HatabaGames(); open.Show(); }
                if (start == "run") open.StartRun();
                else if (start == "xo") open.StartXO();
            };
            if (host.InvokeRequired) host.BeginInvoke(go); else go();
        }

        readonly Panel menu = new Panel { Dock = DockStyle.Fill };
        readonly Board board = new Board { Dock = DockStyle.Fill, Visible = false };
        readonly Timer tick = new Timer { Interval = 33 };
        static readonly Random rnd = new Random();

        // what Hataba shows in the corner of the board
        string face = "happy"; string say = ""; DateTime sayUntil; int t;

        HatabaGames()
        {
            Text = "Play with Hataba"; StartPosition = FormStartPosition.CenterScreen; Size = new Size(940, 860); MinimumSize = new Size(800, 600); menu.AutoScroll = true;
            BackColor = Theme.VBack; ForeColor = Theme.VText; Font = Theme.UiFont; KeyPreview = true; Icon = MainForm.AppIcon;
            Controls.Add(board); Controls.Add(menu);
            BuildMenu();
            board.Paint += (s, e) => PaintBoard(e.Graphics);
            board.MouseDown += (s, e) => BoardClick(e.Location);
            board.MouseMove += (s, e) => DrawMove(e.Location, e.Button);
            board.MouseUp += (s, e) => DrawUp();
            tick.Tick += (s, e) => { t++; Step(); board.Invalidate(); };
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) { if (board.Visible) Back(); else Close(); }
                else if (board.Visible && PartyKey(e.KeyCode)) { e.Handled = true; e.SuppressKeyPress = true; }
            };
            FormClosed += (s, e) => { tick.Stop(); open = null; };
        }

        class Board : Panel { public Board() { DoubleBuffered = true; ResizeRedraw = true; } }

        void BuildMenu()
        {
            menu.Controls.Clear();
            var title = new Label { Text = "Play with Hataba", Font = new Font("Segoe UI Semibold", 22f), ForeColor = Theme.VText, AutoSize = true, Location = new Point(40, 30) };
            var pic = new PictureBox { Image = HatabaArt.Still(150, 175, HatabaMood.Party), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(150, 175), Location = new Point(40, 90) };
            menu.Controls.Add(title); menu.Controls.Add(pic);
            var S = Settings.Current;
            AddGame(220, 100, "⭐  Super Hataba", "سوبر حطبة · Run, jump and stomp cavity bugs through 3 levels to the golden tooth. Arrows move, Space jumps." + (S != null && S.HatabaBestRun > 0 ? "  Your best: " + S.HatabaBestRun : ""), StartRun);
            AddGame(220, 200, "🦠  Cavity bugs", "Zap the bugs before they eat the tooth. 30 seconds." + (S != null && S.HatabaBestZap > 0 ? "  Your best: " + S.HatabaBestZap : ""), StartZap);
            AddGame(220, 300, "🪥  Brush · Floss · Bug", "Rock, paper, scissors, dental style. Best of 5 against Hataba." + (S != null && (S.HatabaRpsYou + S.HatabaRpsHim) > 0 ? "  Matches: you " + S.HatabaRpsYou + ", Hataba " + S.HatabaRpsHim : ""), StartRps);
            AddGame(220, 400, "🦷  Which way up?", "Your own labelled X-rays, turned around. You and Hataba race to put each one the right way up. 10 rounds.", StartTurn);
            AddGame(220, 500, "❌⭕  X O", "Tic-tac-toe. Play Hataba (easy or hard) or two players on this PC. Click a square or press 1 to 9.", StartXO);
            PartyMenu(600);
            menu.Controls.Add(new Label { Text = "Esc goes back. Hataba keeps working while you play.", ForeColor = Theme.VDim, AutoSize = true, Location = new Point(220, 1060) });
        }

        void AddGame(int x, int y, string name, string about, Action start, bool ar = false)
        {
            var b = new Button { Text = name, Location = new Point(x, y), Size = new Size(260, 64), FlatStyle = FlatStyle.Flat, BackColor = Theme.VPanel, ForeColor = Theme.VText, Font = new Font("Segoe UI Semibold", 13f), Cursor = Cursors.Hand, TextAlign = ContentAlignment.MiddleLeft };
            b.FlatAppearance.BorderColor = Theme.Gold; b.Click += (s, e) => start();
            var l = new Label { Text = about, Location = new Point(x + 275, y + 6), Size = new Size(360, 56), ForeColor = Theme.VDim };
            if (ar) { b.RightToLeft = RightToLeft.Yes; b.TextAlign = ContentAlignment.MiddleRight; l.RightToLeft = RightToLeft.Yes; l.TextAlign = ContentAlignment.TopRight; }
            menu.Controls.Add(b); menu.Controls.Add(l);
        }

        string game = "";
        void Begin(string g) { tick.Interval = 33; game = g; menu.Visible = false; board.Visible = true; board.Controls.Clear(); board.Focus(); t = 0; tick.Start(); }
        void Back() { tick.Stop(); game = ""; board.Visible = false; board.Controls.Clear(); BuildMenu(); menu.Visible = true; }
        void Say(string text, string f, double seconds = 2.5) { say = text; face = f; sayUntil = DateTime.Now.AddSeconds(seconds); }

        // ================================================================ Cavity bugs
        class Bug { public PointF P; public PointF V; public DateTime Born; public bool Dead; public int DeadT; }
        readonly List<Bug> bugs = new List<Bug>();
        int zapScore, toothHp; DateTime zapEnd, nextBug;
        RectangleF tooth;

        void StartZap()
        {
            Begin("zap"); bugs.Clear(); zapScore = 0; toothHp = 10; zapEnd = DateTime.Now.AddSeconds(30); nextBug = DateTime.Now;
            Say("Protect me from the bugs! Click them!", "alert", 3);
        }

        void StepZap()
        {
            var now = DateTime.Now;
            var a = board.ClientRectangle;
            tooth = new RectangleF(a.Width / 2f - 90, a.Height / 2f - 110, 180, 220);
            if (now >= zapEnd || toothHp <= 0) { EndZap(); return; }
            double left = (zapEnd - now).TotalSeconds;
            if (now >= nextBug)
            {
                // bugs come from the edges and crawl to the tooth, faster as time runs out
                int side = rnd.Next(4); float x, y;
                if (side == 0) { x = rnd.Next(a.Width); y = 40; } else if (side == 1) { x = rnd.Next(a.Width); y = a.Height - 10; } else if (side == 2) { x = 10; y = rnd.Next(60, a.Height); } else { x = a.Width - 10; y = rnd.Next(60, a.Height); }
                var c = new PointF(tooth.X + tooth.Width / 2, tooth.Y + tooth.Height / 2);
                float dx = c.X - x, dy = c.Y - y, d = (float)Math.Sqrt(dx * dx + dy * dy); float sp = 2.2f + (float)(30 - left) * 0.12f;
                bugs.Add(new Bug { P = new PointF(x, y), V = new PointF(dx / d * sp, dy / d * sp), Born = now });
                nextBug = now.AddMilliseconds(Math.Max(280, 900 - (30 - left) * 22));
            }
            foreach (var b in bugs)
            {
                if (b.Dead) { b.DeadT++; continue; }
                b.P = new PointF(b.P.X + b.V.X + (float)Math.Sin(t * 0.4 + b.Born.Millisecond) * 0.8f, b.P.Y + b.V.Y);
                var inner = RectangleF.Inflate(tooth, -30, -40);
                if (inner.Contains(b.P)) { b.Dead = true; b.DeadT = 100; toothHp--; HatabaSound.Mood(HatabaMood.Sweat); Say(Hataba.Pick("Ouch! A cavity!", "Aaah, it bit me!", "Doctor, help!"), "sweat", 1.5); }
            }
            bugs.RemoveAll(b => b.Dead && b.DeadT > 12);
        }

        void ClickZap(Point p)
        {
            var hit = bugs.Where(b => !b.Dead).OrderBy(b => Dist(b.P, p)).FirstOrDefault();
            if (hit != null && Dist(hit.P, p) < 26) { hit.Dead = true; hit.DeadT = 0; zapScore++; HatabaSound.Mood(HatabaMood.Happy); if (zapScore % 10 == 0) Say(Hataba.Pick("Yes! Keep going!", "Bug buster!", "My hero!"), "happy", 1.5); }
        }

        void EndZap()
        {
            tick.Stop(); game = "zap-end";
            var S = Settings.Current; bool best = S != null && zapScore > S.HatabaBestZap;
            if (best) { S.HatabaBestZap = zapScore; S.Save(); }
            Say(toothHp <= 0 ? "The bugs got me… I need a root canal. 😵" : best ? "New record: " + zapScore + " bugs! 🎉" : zapScore + " bugs zapped. Thanks for saving me!", toothHp <= 0 ? "sad" : "party", 30);
            if (toothHp > 0) HatabaSound.Mood(HatabaMood.Party); else HatabaSound.Sad();
            AgainButtons(StartZap);
            board.Invalidate();
        }

        void PaintZap(Graphics g)
        {
            var a = board.ClientRectangle;
            using (var br = new SolidBrush(Color.FromArgb(255, 252, 240)))
            using (var pen = new Pen(Color.FromArgb(38, 30, 28), 4))
            using (var path = ToothPath(tooth))
            {
                g.FillPath(br, path); g.DrawPath(pen, path);
            }
            // cavities: one dark spot per bite
            int bites = 10 - Math.Max(0, toothHp);
            var rs = new Random(7);
            using (var cb = new SolidBrush(Color.FromArgb(90, 60, 40)))
                for (int i = 0; i < bites; i++) g.FillEllipse(cb, tooth.X + 40 + rs.Next((int)tooth.Width - 80), tooth.Y + 30 + rs.Next(90), 18, 14);
            foreach (var b in bugs)
            {
                if (b.Dead) { using (var p = new Pen(Color.Gold, 3)) for (int k = 0; k < 6; k++) { double an = k * Math.PI / 3; float r1 = 6 + b.DeadT * 2, r2 = r1 + 8; g.DrawLine(p, b.P.X + (float)Math.Cos(an) * r1, b.P.Y + (float)Math.Sin(an) * r1, b.P.X + (float)Math.Cos(an) * r2, b.P.Y + (float)Math.Sin(an) * r2); } continue; }
                using (var body = new SolidBrush(Color.FromArgb(70, 170, 70))) g.FillEllipse(body, b.P.X - 13, b.P.Y - 10, 26, 20);
                using (var leg = new Pen(Color.FromArgb(38, 30, 28), 2)) for (int k = -1; k <= 1; k++) { float o = (t / 3 + k) % 2 == 0 ? 3 : -3; g.DrawLine(leg, b.P.X + k * 7, b.P.Y, b.P.X + k * 7 + o, b.P.Y + 14); g.DrawLine(leg, b.P.X + k * 7, b.P.Y, b.P.X + k * 7 - o, b.P.Y - 14); }
                g.FillEllipse(Brushes.White, b.P.X - 8, b.P.Y - 6, 6, 6); g.FillEllipse(Brushes.White, b.P.X + 2, b.P.Y - 6, 6, 6);
                g.FillEllipse(Brushes.Black, b.P.X - 6, b.P.Y - 4, 3, 3); g.FillEllipse(Brushes.Black, b.P.X + 4, b.P.Y - 4, 3, 3);
            }
            double left = Math.Max(0, (zapEnd - DateTime.Now).TotalSeconds);
            using (var f = new Font("Segoe UI Semibold", 16f))
                g.DrawString("Zapped: " + zapScore + "     Tooth: " + new string('♥', Math.Max(0, toothHp)) + "     " + (game == "zap" ? Math.Ceiling(left) + " s" : "done"), f, new SolidBrush(Theme.VText), 20, 14);
        }

        static GraphicsPath ToothPath(RectangleF r)
        {
            var p = new GraphicsPath();
            float x = r.X, y = r.Y, w = r.Width, h = r.Height;
            p.AddBezier(x + w * 0.1f, y + h * 0.15f, x + w * 0.2f, y - h * 0.05f, x + w * 0.4f, y + h * 0.05f, x + w * 0.5f, y + h * 0.08f);
            p.AddBezier(x + w * 0.5f, y + h * 0.08f, x + w * 0.6f, y + h * 0.05f, x + w * 0.8f, y - h * 0.05f, x + w * 0.9f, y + h * 0.15f);
            p.AddBezier(x + w * 0.9f, y + h * 0.15f, x + w * 1.0f, y + h * 0.35f, x + w * 0.9f, y + h * 0.5f, x + w * 0.85f, y + h * 0.6f);
            p.AddBezier(x + w * 0.85f, y + h * 0.6f, x + w * 0.8f, y + h * 0.8f, x + w * 0.78f, y + h * 1.0f, x + w * 0.68f, y + h * 0.98f);
            p.AddBezier(x + w * 0.68f, y + h * 0.98f, x + w * 0.6f, y + h * 0.95f, x + w * 0.6f, y + h * 0.7f, x + w * 0.5f, y + h * 0.68f);
            p.AddBezier(x + w * 0.5f, y + h * 0.68f, x + w * 0.4f, y + h * 0.7f, x + w * 0.4f, y + h * 0.95f, x + w * 0.32f, y + h * 0.98f);
            p.AddBezier(x + w * 0.32f, y + h * 0.98f, x + w * 0.22f, y + h * 1.0f, x + w * 0.2f, y + h * 0.8f, x + w * 0.15f, y + h * 0.6f);
            p.AddBezier(x + w * 0.15f, y + h * 0.6f, x + w * 0.1f, y + h * 0.5f, x + w * 0.0f, y + h * 0.35f, x + w * 0.1f, y + h * 0.15f);
            p.CloseFigure();
            return p;
        }

        // ================================================================ Brush · Floss · Bug
        static readonly string[] rpsNames = { "Brush", "Floss", "Bug" };
        static readonly string[] rpsIcons = { "🪥", "🧵", "🦠" };
        // Brush beats Bug (scrubs it off), Bug beats Floss (chews through it), Floss beats Brush (gets where the brush can't)
        static int Beats(int a) { return a == 0 ? 2 : a == 1 ? 0 : 1; }
        int rpsYou, rpsHim, rpsMine = -1, rpsHis = -1, rpsRound;
        readonly List<int> rpsHistory = new List<int>();

        void StartRps()
        {
            Begin("rps"); rpsYou = rpsHim = rpsRound = 0; rpsMine = rpsHis = -1;
            Say("Best of 5! Brush beats Bug, Bug beats Floss, Floss beats Brush.", "think", 4);
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 90, Padding = new Padding(160, 10, 0, 0), BackColor = Theme.VBack };
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                var b = new Button { Text = rpsIcons[i] + "  " + rpsNames[i], Size = new Size(180, 64), FlatStyle = FlatStyle.Flat, BackColor = Theme.VPanel, ForeColor = Theme.VText, Font = new Font("Segoe UI Semibold", 14f), Cursor = Cursors.Hand };
                b.FlatAppearance.BorderColor = Theme.Gold; b.Click += (s, e) => PlayRps(k);
                row.Controls.Add(b);
            }
            board.Controls.Add(row);
        }

        void PlayRps(int mine)
        {
            if (game != "rps") return;
            // he isn't purely random: sometimes he plays what would have beaten your last move
            int his = rpsHistory.Count > 0 && rnd.Next(3) == 0 ? Array.IndexOf(new[] { 0, 1, 2 }.Select(Beats).ToArray(), rpsHistory.Last()) : rnd.Next(3);
            if (his < 0) his = rnd.Next(3);
            rpsHistory.Add(mine); rpsMine = mine; rpsHis = his; rpsRound++;
            if (mine == his) { Say(Hataba.Pick("Same! Again!", "Great minds…", "Draw!"), "think"); rpsRound--; }
            else if (Beats(mine) == his) { rpsYou++; HatabaSound.Mood(HatabaMood.Sweat); Say(Hataba.Pick("Nooo!", "Lucky shot.", "Hmph. Again."), rpsYou >= 3 ? "sad" : "angry"); }
            else { rpsHim++; HatabaSound.Mood(HatabaMood.Happy); Say(Hataba.Pick("Ha! Got you!", "Too easy, doctor 😎", "Yes!"), "happy"); }
            if (rpsYou >= 3 || rpsHim >= 3)
            {
                var S = Settings.Current;
                if (S != null) { if (rpsYou >= 3) S.HatabaRpsYou++; else S.HatabaRpsHim++; S.Save(); }
                Say(rpsYou >= 3 ? "You win " + rpsYou + "–" + rpsHim + ". Rematch? 😤" : "I win " + rpsHim + "–" + rpsYou + "! 🏆", rpsYou >= 3 ? "sad" : "party", 30);
                if (rpsHim >= 3) HatabaSound.Mood(HatabaMood.Party);
                game = "rps-end"; board.Controls.Clear(); AgainButtons(StartRps);
            }
            board.Invalidate();
        }

        void PaintRps(Graphics g)
        {
            var a = board.ClientRectangle;
            using (var f = new Font("Segoe UI Semibold", 18f)) g.DrawString("You " + rpsYou + "  :  " + rpsHim + " Hataba", f, new SolidBrush(Theme.VText), 20, 14);
            if (rpsMine < 0) return;
            using (var big = new Font("Segoe UI Emoji", 64f))
            using (var cap = new Font("Segoe UI", 13f))
            {
                g.DrawString(rpsIcons[rpsMine], big, Brushes.White, a.Width / 2f - 300, a.Height / 2f - 110);
                g.DrawString("You: " + rpsNames[rpsMine], cap, new SolidBrush(Theme.VDim), a.Width / 2f - 290, a.Height / 2f + 10);
                g.DrawString("vs", cap, new SolidBrush(Theme.VDim), a.Width / 2f - 70, a.Height / 2f - 50);
                g.DrawString(rpsIcons[rpsHis], big, Brushes.White, a.Width / 2f - 10, a.Height / 2f - 110);
                g.DrawString("Hataba: " + rpsNames[rpsHis], cap, new SolidBrush(Theme.VDim), a.Width / 2f, a.Height / 2f + 10);
            }
        }

        // ================================================================ Which way up?
        List<XImage> pool; XImage tx; Bitmap turnPic; int turnWrong, turnRound, turnYou, turnHim, hisAnswer; bool answered;

        void StartTurn()
        {
            Begin("turn"); turnRound = turnYou = turnHim = 0;
            Say("Let me find your X-rays…", "think", 2);
            if (pool == null)
                try { pool = Brain.Labelled().Where(x => { string j, s; Assistant.JawSide(x.Teeth, out j, out s); return j != ""; }).OrderBy(x => rnd.Next()).Take(60).ToList(); }
                catch (Exception ex) { Log.Write("Games: no X-rays", ex); pool = new List<XImage>(); }
            if (pool.Count < 3) { Say("I need a few labelled X-rays for this game. Label some in Teaching and come back!", "sad", 30); game = "turn-end"; AgainButtons(null); return; }
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 84, Padding = new Padding(60, 10, 0, 0), BackColor = Theme.VBack };
            foreach (var o in new[] { Tuple.Create("↺  Turn left", 270), Tuple.Create("↻  Turn right", 90), Tuple.Create("⇅  Upside down", 180), Tuple.Create("✓  It's right", 0) })
            {
                var b = new Button { Text = o.Item1, Size = new Size(180, 60), FlatStyle = FlatStyle.Flat, BackColor = Theme.VPanel, ForeColor = Theme.VText, Font = new Font("Segoe UI Semibold", 13f), Cursor = Cursors.Hand };
                int turn = o.Item2; b.FlatAppearance.BorderColor = Theme.Gold; b.Click += (s, e) => AnswerTurn(turn);
                row.Controls.Add(b);
            }
            board.Controls.Add(row);
            NextTurn();
        }

        void NextTurn()
        {
            answered = false;
            if (turnRound >= 10 || pool.Count == 0) { EndTurn(); return; }
            tx = pool[turnRound % pool.Count]; turnRound++;
            try
            {
                var raw = ImageLoader.Load(tx.FullPath);
                var shown = ImageOps.Render(raw, tx, 0.5);
                turnWrong = new[] { 0, 90, 180, 270 }[rnd.Next(4)];
                var wrong = ImageOps.Orient(shown, turnWrong, false);
                var old = turnPic; turnPic = ImageOps.ToBitmap(wrong); if (old != null) old.Dispose();
                // Hataba's answer: where the crowns are, and the jaw from your label (upper crowns down, lower crowns up)
                string j, s; Assistant.JawSide(tx.Teeth, out j, out s);
                string how; char side = CrownFinder.FindSide(wrong, out how); int need;
                hisAnswer = CrownFinder.Rotation(j == "Upper", side, out need) ? need : -1;
                Say("Round " + turnRound + " of 10. Which way?", "think", 30);
            }
            catch (Exception ex) { Log.Write("Games: could not open " + tx.Id, ex); pool.Remove(tx); turnRound--; NextTurn(); }
            board.Invalidate();
        }

        void AnswerTurn(int turn)
        {
            if (game != "turn" || answered || tx == null) return;
            answered = true;
            int right = Settings.Norm(360 - turnWrong);
            bool you = turn == right, him = hisAnswer == right;
            if (you) turnYou++; if (him) turnHim++;
            string r = right == 0 ? "it was already right" : right == 90 ? "it needed a turn right" : right == 270 ? "it needed a turn left" : "it was upside down";
            if (you && him) Say("We both got it: " + r + ".", "happy");
            else if (you) { Say("You got it, I didn't: " + r + ". 😅", "sweat"); HatabaSound.Mood(HatabaMood.Sweat); }
            else if (him) { Say("Ha! I got it: " + r + ".", "happy"); HatabaSound.Mood(HatabaMood.Happy); }
            else Say("Neither of us! " + char.ToUpper(r[0]) + r.Substring(1) + ".", "shock");
            var w = new Timer { Interval = 1600 }; w.Tick += (s, e) => { w.Stop(); w.Dispose(); if (game == "turn") NextTurn(); }; w.Start();
            board.Invalidate();
        }

        void EndTurn()
        {
            game = "turn-end"; board.Controls.Clear();
            Say(turnYou > turnHim ? "You win " + turnYou + "–" + turnHim + ". Teach me more and I'll beat you! 📚" : turnYou < turnHim ? "I win " + turnHim + "–" + turnYou + "! 🦷🏆" : "A draw, " + turnYou + "–" + turnHim + "!", turnYou >= turnHim ? "shy" : "party", 30);
            AgainButtons(StartTurn);
        }

        void PaintTurn(Graphics g)
        {
            var a = board.ClientRectangle;
            using (var f = new Font("Segoe UI Semibold", 18f)) g.DrawString("You " + turnYou + "  :  " + turnHim + " Hataba", f, new SolidBrush(Theme.VText), 20, 14);
            if (turnPic == null || game != "turn") return;
            var box = new Rectangle(160, 60, a.Width - 340, a.Height - 170);
            float k = Math.Min(box.Width / (float)turnPic.Width, box.Height / (float)turnPic.Height);
            int w = (int)(turnPic.Width * k), h = (int)(turnPic.Height * k);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(turnPic, box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
            if (answered)
                using (var cap = new Font("Segoe UI", 12f))
                    g.DrawString("Hataba said: " + (hisAnswer < 0 ? "not sure" : hisAnswer == 0 ? "it's right" : hisAnswer == 90 ? "turn right" : hisAnswer == 270 ? "turn left" : "upside down"), cap, new SolidBrush(Theme.Gold), box.X, box.Bottom - 22);
        }

        // ================================================================ shared
        void AgainButtons(Action again, bool ar = false)
        {
            board.Controls.Clear();
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 84, Padding = new Padding(200, 10, 0, 0), BackColor = Theme.VBack };
            if (again != null)
            {
                var b = new Button { Text = ar ? "العب تاني" : "Play again", RightToLeft = ar ? RightToLeft.Yes : RightToLeft.No, Size = new Size(180, 56), FlatStyle = FlatStyle.Flat, BackColor = Theme.Green, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 13f), Cursor = Cursors.Hand };
                b.FlatAppearance.BorderSize = 0; b.Click += (s, e) => again(); row.Controls.Add(b);
            }
            var m = new Button { Text = ar ? "ألعاب تانية" : "Other games", RightToLeft = ar ? RightToLeft.Yes : RightToLeft.No, Size = new Size(180, 56), FlatStyle = FlatStyle.Flat, BackColor = Theme.VPanel, ForeColor = Theme.VText, Font = new Font("Segoe UI Semibold", 13f), Cursor = Cursors.Hand };
            m.FlatAppearance.BorderColor = Theme.Gold; m.Click += (s, e) => Back(); row.Controls.Add(m);
            board.Controls.Add(row);
            if (!tick.Enabled) tick.Start();
        }

        void Step() { if (game.StartsWith("run")) { StepRun(); return; } if (game == "zap") StepZap(); else PartyStep(); if (DateTime.Now > sayUntil && game != "" && !game.EndsWith("-end")) { say = ""; face = game == "zap" ? "alert" : "idle"; } }

        void BoardClick(Point p) { if (game.StartsWith("run")) return; if (game == "zap") ClickZap(p); else PartyClick(p); }

        void PaintBoard(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (game.StartsWith("run")) { PaintRun(g); return; }
            if (PartyPaint(g)) { }
            else if (game.StartsWith("zap")) PaintZap(g);
            else if (game.StartsWith("rps")) PaintRps(g);
            else if (game.StartsWith("turn")) PaintTurn(g);
            // Hataba in the corner, with what he says
            var a = board.ClientRectangle;
            var r = new RectangleF(a.Width - 150, a.Height - 290, 130, 152);
            HatabaArt.Draw(g, r, HatabaMood.Happy, (t / 40) % 30 == 0, PointF.Empty, face == "party" || face == "happy" ? (t / 4) % 2 * 2 : 0, 0, face == "sleep", HatabaWardrobe.Now(), false, face, say != "" && (t / 3) % 2 == 0);
            if (say != "")
                using (var f = new Font("Segoe UI", 11f))
                {
                    var sz = IsArabic(say) ? g.MeasureString(say, f, 220, new StringFormat(StringFormatFlags.DirectionRightToLeft)) : g.MeasureString(say, f, 220);
                    var box = new RectangleF(a.Width - 250, r.Y - sz.Height - 24, 236, sz.Height + 14);
                    using (var bg = new SolidBrush(Color.White)) g.FillRectangle(bg, box);
                    g.DrawRectangle(Pens.Black, box.X, box.Y, box.Width, box.Height);
                    if (IsArabic(say)) Rtl(g, say, f, Color.Black, new RectangleF(box.X + 8, box.Y + 7, 222, sz.Height + 4));
                    else g.DrawString(say, f, Brushes.Black, new RectangleF(box.X + 8, box.Y + 7, 222, sz.Height + 4));
                }
        }

        static float Dist(PointF a, PointF b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }
    }
}
