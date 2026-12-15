using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// Party games for 2 to 4 players on one PC, in English, with Hataba as the host:
    /// Hataba's quiz, Reaction race, Draw and guess, Connect four, Hataba says.
    /// Each player has one key: player 1 = A, player 2 = L, player 3 = Z, player 4 = M.
    /// </summary>
    public partial class HatabaGames
    {
        int np = 2;
        readonly int[] score = new int[4];
        static readonly Keys[] pkeys = { Keys.A, Keys.L, Keys.Z, Keys.M };
        static readonly Color[] pcol = { Color.FromArgb(240, 190, 60), Color.FromArgb(80, 170, 255), Color.FromArgb(60, 200, 120), Color.FromArgb(235, 110, 200) };
        static string PName(int i) { return "Player " + (i + 1) + " (" + pkeys[i] + ")"; }
        int PlayerOf(Keys k) { for (int i = 0; i < np; i++) if (pkeys[i] == k) return i; return -1; }
        static bool IsArabic(string s) { return s != null && s.Any(c => c >= 0x0600 && c <= 0x06FF); }
        static string Num(int n) { return n.ToString(); }

        static void Rtl(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment al = StringAlignment.Near, StringAlignment line = StringAlignment.Near)
        {
            using (var sf = new StringFormat { Alignment = al, LineAlignment = line })
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, r, sf);
        }

        // something to do a little later (one at a time), run from the game timer
        Action after; DateTime afterAt;
        void Later(int ms, Action a) { after = a; afterAt = DateTime.Now.AddMilliseconds(ms); }

        void BeginParty(string g) { Begin(g); after = null; Array.Clear(score, 0, 4); }

        /// <summary>The party part of the menu: how many players, their keys, and the five games.</summary>
        void PartyMenu(int y)
        {
            var head = new Label { Text = "Party games: 2 to 4 players on one PC", Font = new Font("Segoe UI Semibold", 15f), ForeColor = Theme.VText, AutoSize = true, Location = new Point(220, y) };
            menu.Controls.Add(head);
            var cnt = new Label { Text = "Players:", AutoSize = true, ForeColor = Theme.VDim, Location = new Point(220, y + 44) };
            menu.Controls.Add(cnt);
            for (int n = 2; n <= 4; n++)
            {
                int k = n;
                var b = new Button { Text = Num(n), Location = new Point(330 + (n - 2) * 56, y + 36), Size = new Size(48, 36), FlatStyle = FlatStyle.Flat, BackColor = np == n ? Theme.Gold : Theme.VPanel, ForeColor = np == n ? Color.Black : Theme.VText, Font = new Font("Segoe UI Semibold", 12f), Cursor = Cursors.Hand };
                b.FlatAppearance.BorderColor = Theme.Gold; b.Click += (s, e) => { np = k; BuildMenu(); };
                menu.Controls.Add(b);
            }
            menu.Controls.Add(new Label { Text = "One key each: " + string.Join(", ", Enumerable.Range(0, np).Select(i => "player " + (i + 1) + " = " + pkeys[i])), AutoSize = true, ForeColor = Theme.VDim, Location = new Point(510, y + 44) });
            int gy = y + 90;
            AddGame(220, gy, "❓  Hataba's quiz", "Light general questions. First to press their key answers. 10 questions.", StartQuiz); gy += 72;
            AddGame(220, gy, "⚡  Reaction race", "Wait for Hataba to shout NOW!, then press before everyone else. Pressing early loses a point.", StartReact); gy += 72;
            AddGame(220, gy, "✏️  Draw and guess", "One player draws a word Hataba gives them, the others guess it.", StartDraw); gy += 72;
            AddGame(220, gy, "🔴  Connect four", "Player 1 against player 2. First to get 4 in a row wins.", () => { Array.Clear(score, 0, 4); StartC4(); }); gy += 72;
            AddGame(220, gy, "🗣️  Hataba says", "Only do it when he starts with \"Hataba says\". The last player still in wins.", StartSays);
        }

        /// <summary>Keys during a party game. True when the key was used.</summary>
        bool PartyKey(Keys k)
        {
            int p = PlayerOf(k);
            switch (game)
            {
                case "quiz": return QuizKey(k, p);
                case "react": if (p >= 0) { ReactKey(p); return true; } return false;
                case "says": if (p >= 0) { SaysKey(p); return true; } return false;
                case "xo": return XOKey(k);
                case "c4":
                    { int c = k >= Keys.D1 && k <= Keys.D7 ? k - Keys.D1 : k >= Keys.NumPad1 && k <= Keys.NumPad7 ? k - Keys.NumPad1 : -1; if (c >= 0) { Drop(c); return true; } return false; }
            }
            return false;
        }

        void PartyStep()
        {
            if (after != null && DateTime.Now >= afterAt) { var a = after; after = null; a(); }
            if (game == "quiz") QuizStep();
            else if (game == "react") ReactStep();
            else if (game == "draw") DrawStep();
            else if (game == "says") SaysStep();
        }

        bool PartyClick(Point p)
        {
            if (game == "quiz") { QuizClick(p); return true; }
            if (game == "c4") { C4Click(p); return true; }
            if (game == "xo") { XOClick(p); return true; }
            if (game == "draw") { DrawDown(p); return true; }
            return false;
        }

        bool PartyPaint(Graphics g)
        {
            string gm = game.Replace("-end", "");
            if (gm.StartsWith("xo")) { PaintXO(g); return true; }
            switch (gm)
            {
                case "quiz": PaintQuiz(g); break;
                case "react": PaintReact(g); break;
                case "draw": PaintDraw(g); break;
                case "c4": PaintC4(g); break;
                case "says": PaintSays(g); break;
                default: return false;
            }
            PaintScores(g, gm == "c4" ? 2 : np);
            return true;
        }

        void PaintScores(Graphics g, int n)
        {
            var a = board.ClientRectangle; float x = a.Width - 20;
            using (var f = new Font("Segoe UI Semibold", 13f))
                for (int i = n - 1; i >= 0; i--)
                {
                    string s = PName(i) + ": " + Num(score[i]);
                    var sz = g.MeasureString(s, f);
                    x -= sz.Width + 18;
                    using (var b = new SolidBrush(Color.FromArgb(50, pcol[i]))) g.FillRectangle(b, x - 6, 10, sz.Width + 12, sz.Height + 6);
                    Rtl(g, s, f, pcol[i], new RectangleF(x, 13, sz.Width + 4, sz.Height + 4));
                }
        }

        void EndParty(Action again)
        {
            after = null; game = game + "-end";
            int best = score.Take(np).Max(); var win = Enumerable.Range(0, np).Where(i => score[i] == best).ToList();
            Say(win.Count == 1 ? PName(win[0]) + " wins with " + Num(best) + "! 🏆" : "It's a tie! " + string.Join(" and ", win.Select(PName)) + " 🤝", "party", 60);
            HatabaSound.Mood(HatabaMood.Party);
            AgainButtons(again, false);
        }

        FlowLayoutPanel Row()
        {
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 76, Padding = new Padding(20, 10, 20, 0), BackColor = Theme.VBack, FlowDirection = FlowDirection.LeftToRight };
            board.Controls.Add(row); return row;
        }
        Button RowBtn(FlowLayoutPanel row, string text, Color back, Action click, int w = 190)
        {
            var b = new Button { Text = text, Size = new Size(w, 52), FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = back == Theme.VPanel ? Theme.VText : Color.White, Font = new Font("Segoe UI Semibold", 12f), Cursor = Cursors.Hand, TabStop = false };
            b.FlatAppearance.BorderColor = Theme.Gold; b.Click += (s, e) => click(); row.Controls.Add(b); return b;
        }

        // ================================================================ 1. Hataba's quiz
        class Q { public string T; public string[] A; public int C; public Q(string t, int c, params string[] a) { T = t; C = c; A = a; } }
        static readonly Q[] quiz =
        {
            new Q("Which planet is called the Red Planet?", 0, "Mars", "Venus", "Jupiter", "Saturn"),
            new Q("How many days are in a leap year?", 1, "365", "366", "364", "360"),
            new Q("What is the largest ocean in the world?", 2, "Atlantic", "Indian", "Pacific", "Arctic"),
            new Q("What is the capital of Japan?", 2, "Kyoto", "Osaka", "Tokyo", "Seoul"),
            new Q("How many players does a football team have on the pitch?", 2, "9", "10", "11", "12"),
            new Q("Which gas do plants take from the air?", 1, "Oxygen", "Carbon dioxide", "Nitrogen", "Helium"),
            new Q("7 × 8 = ?", 1, "54", "56", "58", "64"),
            new Q("What is the largest animal on Earth?", 1, "Elephant", "Blue whale", "Giraffe", "Shark"),
            new Q("Blue + yellow = which colour?", 0, "Green", "Purple", "Orange", "Brown"),
            new Q("How many continents are there?", 2, "5", "6", "7", "8"),
            new Q("What is the smallest prime number?", 2, "0", "1", "2", "3"),
            new Q("What is the capital of France?", 1, "Lyon", "Paris", "Nice", "Marseille"),
            new Q("How many minutes are in two hours?", 1, "100", "120", "140", "160"),
            new Q("At how many °C does water boil at sea level?", 1, "90", "100", "110", "120"),
            new Q("Which instrument has 88 keys?", 2, "Guitar", "Violin", "Piano", "Flute"),
            new Q("What is the fastest land animal?", 1, "Lion", "Cheetah", "Horse", "Gazelle"),
            new Q("How many sides does a hexagon have?", 1, "5", "6", "7", "8"),
            new Q("Which planet is closest to the Sun?", 2, "Venus", "Earth", "Mercury", "Mars"),
            new Q("What is the capital of Italy?", 1, "Milan", "Rome", "Venice", "Naples"),
            new Q("How many hours are in a week?", 2, "148", "156", "168", "172"),
            new Q("Who painted the Mona Lisa?", 2, "Picasso", "Van Gogh", "Leonardo da Vinci", "Michelangelo"),
            new Q("Which sea is north of Egypt?", 1, "Red Sea", "Mediterranean", "Black Sea", "Dead Sea"),
            new Q("15 + 27 = ?", 1, "41", "42", "43", "44"),
            new Q("How many legs does a spider have?", 1, "6", "8", "10", "12"),
            new Q("Where was the 2022 World Cup played?", 0, "Qatar", "Russia", "Brazil", "USA"),
            new Q("Which metal is liquid at room temperature?", 1, "Iron", "Mercury", "Silver", "Lead"),
            new Q("What is the hardest natural material?", 2, "Gold", "Iron", "Diamond", "Quartz"),
            new Q("How many colours are in a rainbow?", 2, "5", "6", "7", "8"),
            new Q("Which bird is a symbol of peace?", 1, "Eagle", "Dove", "Crow", "Parrot"),
            new Q("What is the capital of Saudi Arabia?", 2, "Jeddah", "Mecca", "Riyadh", "Dammam"),
            new Q("How many grams are in a kilogram?", 2, "10", "100", "1000", "10000"),
            new Q("Which planet is famous for its rings?", 1, "Mars", "Saturn", "Mercury", "Venus"),
            new Q("What do bees make?", 1, "Milk", "Honey", "Silk", "Cotton"),
            new Q("How many strings does a normal guitar have?", 2, "4", "5", "6", "7"),
            new Q("What is the largest country by area?", 3, "Canada", "China", "USA", "Russia"),
            new Q("Which city is called the Big Apple?", 2, "Los Angeles", "Chicago", "New York", "Boston"),
            new Q("What is the longest river in Africa?", 2, "Congo", "Niger", "Nile", "Zambezi"),
            new Q("How many permanent teeth does an adult have, with wisdom teeth?", 2, "28", "30", "32", "36"),
            new Q("What is the hardest part of the human body?", 3, "Thigh bone", "Skull", "Nails", "Tooth enamel"),
            new Q("Which country has the Eiffel Tower?", 0, "France", "Italy", "Spain", "Germany"),
        };
        List<Q> qs; int qi, buzz = -1, qShown = -1; readonly bool[] qOut = new bool[4]; string qPhase = ""; DateTime qAt; DateTime qNextTease;

        void StartQuiz()
        {
            BeginParty("quiz");
            qs = quiz.OrderBy(_ => rnd.Next()).Take(10).ToList(); qi = -1;
            Say("Welcome to Hataba's quiz! 🎤 Know the answer? Press your key first.", "party", 3);
            Later(2500, NextQ);
        }

        void NextQ()
        {
            qi++;
            if (qi >= qs.Count) { EndParty(StartQuiz); return; }
            buzz = -1; qShown = -1; Array.Clear(qOut, 0, 4); qPhase = "ask"; qAt = DateTime.Now; qNextTease = qAt.AddSeconds(7);
            Say("Question " + Num(qi + 1) + " of " + Num(qs.Count) + ". Who knows it?", "think", 3);
        }

        bool QuizKey(Keys k, int p)
        {
            if (qPhase != "ask") return p >= 0;
            if (buzz < 0)
            {
                if (p < 0 || qOut[p]) return p >= 0;
                buzz = p; qAt = DateTime.Now; HatabaSound.Mood(HatabaMood.Alert);
                Say(PName(p) + "! Pick 1, 2, 3 or 4 👀", "alert", 8);
                return true;
            }
            int n = k >= Keys.D1 && k <= Keys.D4 ? k - Keys.D1 : k >= Keys.NumPad1 && k <= Keys.NumPad4 ? k - Keys.NumPad1 : -1;
            if (n >= 0) { QuizAnswer(n); return true; }
            return p >= 0;
        }

        void QuizClick(Point p)
        {
            if (qPhase != "ask" || buzz < 0) return;
            for (int i = 0; i < 4; i++) if (QRect(i).Contains(p)) { QuizAnswer(i); return; }
        }

        void QuizAnswer(int n)
        {
            var q = qs[qi];
            if (n == q.C)
            {
                score[buzz]++; qShown = q.C; qPhase = "show"; HatabaSound.Mood(HatabaMood.Happy);
                Say(Hataba.Pick("Correct! Well done, ", "Genius answer, ", "Brilliant, ") + PName(buzz) + " 🎉", "happy", 3);
                Later(2000, NextQ);
                return;
            }
            score[buzz]--; qOut[buzz] = true; HatabaSound.Mood(HatabaMood.Sweat);
            Say("Wrong! Minus one point, " + PName(buzz) + " 😬 Anyone else?", "sweat", 4);
            buzz = -1; qAt = DateTime.Now;
            if (Enumerable.Range(0, np).All(i => qOut[i])) QuizReveal();
        }

        void QuizReveal()
        {
            var q = qs[qi]; qShown = q.C; qPhase = "show"; buzz = -1;
            Say("The answer was: " + q.A[q.C], "think", 3);
            Later(2600, NextQ);
        }

        void QuizStep()
        {
            if (qPhase != "ask") return;
            var now = DateTime.Now;
            if (buzz >= 0 && (now - qAt).TotalSeconds > 8) { Say("Time's up, " + PName(buzz) + "! ⏰", "sweat", 3); qOut[buzz] = true; score[buzz]--; buzz = -1; qAt = now; if (Enumerable.Range(0, np).All(i => qOut[i])) QuizReveal(); }
            else if (buzz < 0 && (now - qAt).TotalSeconds > 15) QuizReveal();
            else if (buzz < 0 && now >= qNextTease) { qNextTease = now.AddSeconds(30); Say(Hataba.Pick("This one's easy! 😏", "Come on, time is running ⏳", "I know it, by the way 🤭"), "think", 3); }
        }

        RectangleF QRect(int i)
        {
            var a = board.ClientRectangle; float w = Math.Min(330, (a.Width - 260) / 2f), h = 64, x0 = a.Width / 2f - w - 10, y0 = a.Height / 2f - 10;
            // option 1 top left, 2 top right, 3 bottom left, 4 bottom right
            return new RectangleF(i % 2 == 0 ? x0 : x0 + w + 20, y0 + (i / 2) * (h + 16), w, h);
        }

        void PaintQuiz(Graphics g)
        {
            var a = board.ClientRectangle;
            if (qs == null || qi < 0 || qi >= qs.Count) return;
            var q = qs[qi];
            using (var f = new Font("Segoe UI Semibold", 20f)) Rtl(g, q.T, f, Theme.VText, new RectangleF(120, 70, a.Width - 300, 120), StringAlignment.Center);
            using (var f = new Font("Segoe UI", 15f))
                for (int i = 0; i < 4; i++)
                {
                    var r = QRect(i);
                    Color back = qShown == i ? Theme.Green : Theme.VPanel;
                    using (var b = new SolidBrush(back)) g.FillRectangle(b, r);
                    using (var p = new Pen(buzz >= 0 ? pcol[buzz] : Theme.Gold, 2)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                    Rtl(g, Num(i + 1) + " -  " + q.A[i], f, qShown == i ? Color.White : Theme.VText, new RectangleF(r.X + 10, r.Y, r.Width - 20, r.Height), StringAlignment.Near, StringAlignment.Center);
                }
            using (var f = new Font("Segoe UI", 12f))
            {
                string st = qPhase == "ask" ? (buzz >= 0 ? PName(buzz) + "'s turn: press the answer's number or click it" : "Press your key if you know it") : "";
                if (game.EndsWith("-end")) st = "";
                Rtl(g, st, f, buzz >= 0 ? pcol[buzz] : Theme.VDim, new RectangleF(120, QRect(2).Bottom + 20, a.Width - 300, 30), StringAlignment.Center);
                var outs = Enumerable.Range(0, np).Where(i => qOut[i]).Select(PName).ToList();
                if (outs.Count > 0 && qPhase == "ask") Rtl(g, "Out of this question: " + string.Join(", ", outs), f, Theme.VDim, new RectangleF(120, QRect(2).Bottom + 50, a.Width - 300, 30), StringAlignment.Center);
            }
        }

        // ================================================================ 2. Reaction race
        string rPhase = ""; DateTime rGo; int rWin = -1; double rMs; int rFoul = -1;

        void StartReact() { BeginParty("react"); Say("First to 5 points wins. Don't press before I say NOW! 😉", "think", 3); Later(2800, NextReact); }

        void NextReact()
        {
            rPhase = "wait"; rWin = -1; rFoul = -1;
            rGo = DateTime.Now.AddMilliseconds(1500 + rnd.Next(4000));
            Say(Hataba.Pick("Get ready…", "Wait… wait…", "Focus… 👀"), "think", 10);
        }

        void ReactStep()
        {
            if (rPhase == "wait" && DateTime.Now >= rGo) { rPhase = "go"; Say("NOW!!! ⚡", "shock", 3); HatabaSound.Mood(HatabaMood.Shock); }
        }

        void ReactKey(int p)
        {
            if (rPhase == "wait")
            {
                score[p]--; rFoul = p; rPhase = "foul"; HatabaSound.Mood(HatabaMood.Sweat);
                Say(PName(p) + " pressed too early! Minus one point 😅", "sweat", 3);
                Later(2000, NextReact);
            }
            else if (rPhase == "go")
            {
                rWin = p; rMs = (DateTime.Now - rGo).TotalMilliseconds; score[p]++; rPhase = "won"; HatabaSound.Mood(HatabaMood.Happy);
                Say(PName(p) + " is fastest! " + Num((int)rMs) + " ms 🚀", "happy", 3);
                if (score[p] >= 5) Later(1800, () => EndParty(StartReact)); else Later(2200, NextReact);
            }
        }

        void PaintReact(Graphics g)
        {
            var a = board.ClientRectangle; float d = Math.Min(a.Width, a.Height) * 0.42f;
            var r = new RectangleF(a.Width / 2f - d / 2 - 60, a.Height / 2f - d / 2 + 10, d, d);
            Color c = rPhase == "go" ? Theme.Green : rPhase == "won" ? pcol[Math.Max(0, rWin)] : rPhase == "foul" ? Theme.Grey : Theme.Red;
            using (var b = new SolidBrush(c)) g.FillEllipse(b, r);
            string s = rPhase == "go" ? "NOW!" : rPhase == "won" ? PName(rWin) : rPhase == "foul" ? "Too early!" : rPhase == "wait" ? "Wait…" : "";
            using (var f = new Font("Segoe UI Semibold", 26f)) Rtl(g, s, f, Color.White, r, StringAlignment.Center, StringAlignment.Center);
            using (var f = new Font("Segoe UI", 12f)) Rtl(g, "First to 5 points wins", f, Theme.VDim, new RectangleF(r.X - 100, r.Bottom + 14, r.Width + 200, 30), StringAlignment.Center);
        }

        // ================================================================ 3. Draw and guess
        static readonly string[] words =
        {
            "cat", "house", "sun", "tree", "car", "fish", "bicycle", "guitar", "pizza", "rocket", "umbrella", "clock", "phone", "apple", "banana", "chair", "glasses", "crown", "ball", "star", "moon", "boat", "plane", "camel", "pyramid", "flower", "snake", "ice cream", "cake", "key", "book", "cup", "shoe", "hat", "rainbow", "bridge", "dog", "elephant", "toothbrush", "ladder", "candle", "kite", "train", "mountain", "cloud", "heart", "spider", "lamp", "bed", "lantern", "molar", "palm tree", "penguin", "giraffe", "scissors", "bag", "door", "window", "shark", "butterfly"
        };
        int drawer, dRound, dRounds; string dPhase = "", word = ""; DateTime dAt, dTease;
        readonly List<List<Point>> strokes = new List<List<Point>>(); List<Point> stroke;
        readonly List<string> usedWords = new List<string>();

        void StartDraw()
        {
            BeginParty("draw"); drawer = 0; dRound = 0; dRounds = np * 2; usedWords.Clear();
            NewDraw();
        }

        void NewDraw()
        {
            board.Controls.Clear(); strokes.Clear(); stroke = null;
            var left = words.Where(w => !usedWords.Contains(w)).ToList(); if (left.Count == 0) { usedWords.Clear(); left = words.ToList(); }
            word = left[rnd.Next(left.Count)]; usedWords.Add(word);
            dPhase = "ready";
            Say(PName(drawer) + " draws. Everyone else, look away! 🙈", "think", 60);
            var row = Row();
            RowBtn(row, "👁  Show my word", Theme.VPanel, () => { if (dPhase != "ready" && dPhase != "peek") return; dPhase = "peek"; dAt = DateTime.Now; });
            RowBtn(row, "✏️  Start drawing", Theme.Green, StartDrawing);
        }

        void StartDrawing()
        {
            if (dPhase != "ready" && dPhase != "peek") return;
            dPhase = "draw"; dAt = DateTime.Now; dTease = dAt.AddSeconds(12); board.Controls.Clear();
            Say("Draw! You have a minute and a half ⏳", "happy", 3);
            var row = Row();
            for (int i = 0; i < np; i++) { int k = i; if (k != drawer) RowBtn(row, PName(k) + " got it", pcol[k], () => DrawGuessed(k), 180); }
            RowBtn(row, "Nobody got it", Theme.VPanel, () => DrawGuessed(-1), 140);
            RowBtn(row, "🧽 Clear", Theme.VPanel, () => { strokes.Clear(); stroke = null; }, 110);
        }

        void DrawGuessed(int who)
        {
            if (dPhase != "draw") return;
            dPhase = "done"; board.Controls.Clear();
            if (who >= 0) { score[who]++; score[drawer]++; HatabaSound.Mood(HatabaMood.Party); Say("Correct! The word was \"" + word + "\". A point for " + PName(who) + " and one for the artist 🎨", "party", 4); }
            else { Say("The word was \"" + word + "\" 😅", "sad", 4); }
            Later(3200, () =>
            {
                dRound++; drawer = (drawer + 1) % np;
                if (dRound >= dRounds) EndParty(StartDraw); else NewDraw();
            });
        }

        void DrawStep()
        {
            var now = DateTime.Now;
            if (dPhase == "peek" && (now - dAt).TotalSeconds > 3) dPhase = "ready";
            if (dPhase == "draw")
            {
                if ((now - dAt).TotalSeconds > 90) DrawGuessed(-1);
                else if (now >= dTease) { dTease = now.AddSeconds(14 + rnd.Next(8)); Say(Hataba.Pick("Is that a camel or a cloud? 🤔", "What an artist! 🎨", "I know it… no, I don't 😅", "Getting close! Maybe…", "Picasso himself! 😂"), "think", 3); }
            }
        }

        RectangleF DrawArea() { var a = board.ClientRectangle; return new RectangleF(30, 60, a.Width - 220, a.Height - 150); }
        void DrawDown(Point p) { if (dPhase != "draw" || !DrawArea().Contains(p)) return; stroke = new List<Point> { p }; strokes.Add(stroke); }
        void DrawMove(Point p, MouseButtons b) { if (dPhase == "draw" && stroke != null && b == MouseButtons.Left && DrawArea().Contains(p)) stroke.Add(p); }
        void DrawUp() { stroke = null; }

        void PaintDraw(Graphics g)
        {
            var r = DrawArea();
            g.FillRectangle(Brushes.White, r);
            using (var p = new Pen(Color.FromArgb(30, 30, 40), 5) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                foreach (var s in strokes) { if (s.Count > 1) g.DrawLines(p, s.ToArray()); else if (s.Count == 1) g.FillEllipse(Brushes.Black, s[0].X - 2, s[0].Y - 2, 5, 5); }
            using (var f = new Font("Segoe UI Semibold", 14f))
            {
                if (dPhase == "peek") using (var big = new Font("Segoe UI Semibold", 40f)) Rtl(g, word, big, Theme.Red, r, StringAlignment.Center, StringAlignment.Center);
                else if (dPhase == "ready") Rtl(g, "Artist: " + PName(drawer) + "\nPress Show my word while the others look away", f, Color.FromArgb(90, 90, 100), r, StringAlignment.Center, StringAlignment.Center);
                else if (dPhase == "draw") { int left = Math.Max(0, 90 - (int)(DateTime.Now - dAt).TotalSeconds); Rtl(g, "Artist: " + PName(drawer) + "   ⏳ " + Num(left), f, pcol[drawer], new RectangleF(r.X, r.Y + 6, r.Width - 10, 30)); }
                else if (dPhase == "done") Rtl(g, "The word: " + word, f, Theme.Red, new RectangleF(r.X, r.Y + 6, r.Width - 10, 30));
            }
        }

        // ================================================================ 4. Connect four
        readonly int[,] c4 = new int[7, 6]; int c4Turn; bool c4Over; readonly List<Point> c4Line = new List<Point>();

        void StartC4()
        {
            Begin("c4"); after = null; Array.Clear(c4, 0, c4.Length); c4Turn = 0; c4Over = false; c4Line.Clear();
            Say((np > 2 ? "This one is for two: player 1 against player 2. " : "") + PName(0) + " starts. Click a column or press its number (1 to 7).", "happy", 5);
        }

        RectangleF C4Rect()
        {
            var a = board.ClientRectangle; float cell = Math.Min((a.Width - 260) / 7f, (a.Height - 170) / 6f);
            return new RectangleF(40 + (a.Width - 260 - cell * 7) / 2, 70, cell * 7, cell * 6);
        }

        void C4Click(Point p)
        {
            var r = C4Rect(); if (p.X < r.X || p.X >= r.Right || p.Y < r.Y - 40 || p.Y > r.Bottom) return;
            Drop((int)((p.X - r.X) / (r.Width / 7)));
        }

        void Drop(int col)
        {
            if (game != "c4" || c4Over || col < 0 || col > 6) return;
            int row = -1; for (int y = 0; y < 6; y++) if (c4[col, y] == 0) { row = y; break; }
            if (row < 0) { Say("That column is full! 🙃", "sweat", 2); return; }
            c4[col, row] = c4Turn + 1; HatabaSound.Move("Jump");
            if (C4Win(col, row))
            {
                c4Over = true; score[c4Turn]++; HatabaSound.Mood(HatabaMood.Party);
                Say("Four in a row! " + PName(c4Turn) + " wins 🏆", "party", 60);
                game = "c4-end"; AgainButtons(StartC4, false); return;
            }
            bool full = true; for (int x = 0; x < 7; x++) if (c4[x, 5] == 0) full = false;
            if (full) { c4Over = true; Say("The board is full! It's a tie 🤝", "think", 60); game = "c4-end"; AgainButtons(StartC4, false); return; }
            c4Turn ^= 1;
            Say(rnd.Next(3) == 0 ? Hataba.Pick("Nice move! 👌", "Ooh… dangerous 😮", "Are you sure? 🤔", "I'd have played that too!") + " " + PName(c4Turn) + "'s turn" : PName(c4Turn) + "'s turn", rnd.Next(2) == 0 ? "think" : "happy", 30);
        }

        bool C4Win(int cx, int cy)
        {
            int who = c4[cx, cy];
            foreach (var d in new[] { new Point(1, 0), new Point(0, 1), new Point(1, 1), new Point(1, -1) })
            {
                var line = new List<Point> { new Point(cx, cy) };
                for (int s = -1; s <= 1; s += 2)
                    for (int k = 1; k < 4; k++)
                    {
                        int x = cx + d.X * k * s, y = cy + d.Y * k * s;
                        if (x < 0 || x > 6 || y < 0 || y > 5 || c4[x, y] != who) break;
                        line.Add(new Point(x, y));
                    }
                if (line.Count >= 4) { c4Line.Clear(); c4Line.AddRange(line); return true; }
            }
            return false;
        }

        void PaintC4(Graphics g)
        {
            var r = C4Rect(); float cell = r.Width / 7;
            using (var b = new SolidBrush(Color.FromArgb(30, 70, 160))) g.FillRectangle(b, r);
            for (int x = 0; x < 7; x++)
                for (int y = 0; y < 6; y++)
                {
                    var c = new RectangleF(r.X + x * cell + cell * 0.1f, r.Bottom - (y + 1) * cell + cell * 0.1f, cell * 0.8f, cell * 0.8f);
                    Color col = c4[x, y] == 0 ? Theme.VBack : pcol[c4[x, y] - 1];
                    using (var b = new SolidBrush(col)) g.FillEllipse(b, c);
                    if (c4Over && c4Line.Contains(new Point(x, y))) using (var p = new Pen(Color.White, 4)) g.DrawEllipse(p, c);
                }
            using (var f = new Font("Segoe UI", 11f))
                for (int x = 0; x < 7; x++) g.DrawString(Num(x + 1), f, new SolidBrush(Theme.VDim), r.X + x * cell + cell / 2 - 6, r.Y - 24);
            if (!c4Over)
                using (var b = new SolidBrush(pcol[c4Turn])) g.FillEllipse(b, r.Right + 20, r.Y, 30, 30);
        }

        // ================================================================ 5. Hataba says
        readonly bool[] alive = new bool[4], pressed = new bool[4];
        string hPhase = "", order = ""; bool hSays, hPress; DateTime hEnd; int hRound;
        static readonly string[] pressOrders = { "press your key!", "press it fast!", "go, press!", "press now!" };
        static readonly string[] stillOrders = { "don't press!", "don't move!", "freeze!", "hands off your key!" };

        void StartSays()
        {
            BeginParty("says"); hRound = 0; hPhase = "intro";
            for (int i = 0; i < 4; i++) alive[i] = i < np;
            Say("Do it only when I say \"Hataba says\". Without it? Do nothing! 😈", "think", 4);
            Later(4000, NextOrder);
        }

        void NextOrder()
        {
            hRound++; hSays = rnd.Next(3) != 0; hPress = rnd.Next(4) != 0;
            order = (hSays ? "Hataba says: " : "") + (hPress ? pressOrders[rnd.Next(pressOrders.Length)] : stillOrders[rnd.Next(stillOrders.Length)]);
            if (!hSays) order = char.ToUpper(order[0]) + order.Substring(1);
            Array.Clear(pressed, 0, 4); hPhase = "order";
            hEnd = DateTime.Now.AddMilliseconds(Math.Max(1100, 2800 - hRound * 90));
            Say(order, hSays ? "alert" : "think", 4);
        }

        void SaysKey(int p)
        {
            if (hPhase != "order" || !alive[p] || pressed[p]) return;
            pressed[p] = true;
            if (!(hSays && hPress)) Out(p, hSays ? "Hataba said don't press! 😂" : "Hataba didn't say \"Hataba says\"! 😈");
        }

        void Out(int p, string why) { alive[p] = false; HatabaSound.Mood(HatabaMood.Sweat); Say(PName(p) + " is out! " + why, "party", 3); }

        void SaysStep()
        {
            if (hPhase != "order" || DateTime.Now < hEnd) return;
            if (hSays && hPress) foreach (var who in Enumerable.Range(0, np).Where(i => alive[i] && !pressed[i]).ToList()) Out(who, "didn't press in time! ⏰");
            hPhase = "gap";
            int left = Enumerable.Range(0, np).Count(i => alive[i]);
            if (left <= 1)
            {
                Later(1500, () =>
                {
                    int w = Enumerable.Range(0, np).FirstOrDefault(i => alive[i]);
                    if (left == 1) score[w]++;
                    game = "says-end"; after = null;
                    Say(left == 1 ? PName(w) + " wins, the last one standing! 🏆" : "You're all out! Nobody wins 😂", "party", 60);
                    HatabaSound.Mood(HatabaMood.Party);
                    AgainButtons(StartSays, false);
                });
                return;
            }
            Later(1300, NextOrder);
        }

        void PaintSays(Graphics g)
        {
            var a = board.ClientRectangle;
            using (var f = new Font("Segoe UI Semibold", 30f))
                Rtl(g, hPhase == "order" ? order : "", f, hSays ? Theme.Gold : Theme.VText, new RectangleF(60, 80, a.Width - 260, 120), StringAlignment.Center, StringAlignment.Center);
            float w = 170, h = 90, x0 = (a.Width - 200) / 2f + (np * (w + 16)) / 2f;
            using (var f = new Font("Segoe UI Semibold", 13f))
                for (int i = 0; i < np; i++)
                {
                    var r = new RectangleF(x0 - np * (w + 16) + i * (w + 16), a.Height / 2f, w, h);
                    using (var b = new SolidBrush(alive[i] ? Color.FromArgb(70, pcol[i]) : Color.FromArgb(40, 40, 40))) g.FillRectangle(b, r);
                    using (var p = new Pen(alive[i] ? pcol[i] : Theme.Grey, pressed[i] && hPhase == "order" ? 5 : 2)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                    Rtl(g, PName(i) + "\n" + (alive[i] ? (pressed[i] && hPhase == "order" ? "pressed ✋" : "still in") : "out ❌"), f, alive[i] ? Color.White : Theme.Grey, r, StringAlignment.Center, StringAlignment.Center);
                }
        }
    }
}
