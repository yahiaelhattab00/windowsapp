using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// X O (tic-tac-toe): against Hataba (easy or hard) or two players on one PC.
    /// Click a square or press 1 to 9 (1 = top left, 9 = bottom right). Nothing here runs until the game is opened.
    /// </summary>
    public partial class HatabaGames
    {
        // 0 empty, 1 = X, 2 = O. Squares 0..8, read left to right, top to bottom.
        readonly int[] xo = new int[9];
        int xoTurn = 1, xoStarter = 1;      // whose turn (1 X, 2 O), and who started this round
        string xoMode = "";                 // "easy", "hard" (against Hataba) or "two"
        bool xoOver; int[] xoLine;          // the winning three, when there is one
        readonly int[] xoScore = new int[3];// X wins, O wins, ties (this window only)
        const int XoYou = 1, XoHim = 2;     // against Hataba you are X and he is O

        static readonly Color XoX = Color.FromArgb(80, 170, 255), XoO = Color.FromArgb(240, 190, 60);

        /// <summary>Opens X O on its first screen: pick against Hataba (easy / hard) or two players.</summary>
        void StartXO()
        {
            Begin("xo-pick"); after = null; Array.Clear(xo, 0, 9); xoOver = false; xoLine = null;
            if (Light.On) tick.Interval = 100;
            var row = Row();
            RowBtn(row, "🦷  Hataba · Easy", Theme.VPanel, () => XoNew("easy", true), 200);
            RowBtn(row, "😎  Hataba · Hard", Theme.VPanel, () => XoNew("hard", true), 200);
            RowBtn(row, "👥  Two players", Theme.VPanel, () => XoNew("two", true), 200);
            Say("X O! Play me, or play each other. Pick below 👇", "happy", 60);
        }

        /// <summary>A new round. fresh = a new mode was picked, so the score starts again.</summary>
        void XoNew(string mode, bool fresh)
        {
            if (fresh || mode != xoMode) { Array.Clear(xoScore, 0, 3); xoStarter = 1; }
            else xoStarter = xoStarter == 1 ? 2 : 1;   // take turns starting
            xoMode = mode;
            Begin("xo"); after = null;
            if (Light.On) tick.Interval = 100;
            Array.Clear(xo, 0, 9); xoOver = false; xoLine = null; xoTurn = xoStarter;
            if (mode == "two") Say((xoTurn == 1 ? "X" : "O") + " starts. Click a square or press 1 to 9.", "happy", 5);
            else if (xoTurn == XoYou) Say("You're X and you start. Click a square or press 1 to 9.", "happy", 5);
            else { Say("My turn first this time! 🤔", "think", 5); XoHimLater(); }
        }

        bool XoHimsTurn { get { return xoMode != "two" && xoTurn == XoHim && !xoOver; } }

        void XoHimLater()
        {
            Later(500 + rnd.Next(500), () =>
            {
                if (game != "xo" || !XoHimsTurn) return;
                XoPlace(XoBrain.Pick(xo, XoHim, xoMode == "hard", rnd));
            });
        }

        bool XOKey(Keys k)
        {
            int c = k >= Keys.D1 && k <= Keys.D9 ? k - Keys.D1 : k >= Keys.NumPad1 && k <= Keys.NumPad9 ? k - Keys.NumPad1 : -1;
            if (c < 0) return false;
            XoHuman(c); return true;
        }

        RectangleF XoRect()
        {
            var a = board.ClientRectangle;
            float side = Math.Max(150, Math.Min(a.Width - 320, a.Height - 190));
            return new RectangleF(40 + (a.Width - 300 - side) / 2, 70, side, side);
        }

        void XOClick(Point p)
        {
            var r = XoRect(); if (!r.Contains(p)) return;
            float cell = r.Width / 3;
            int cx = Math.Min(2, (int)((p.X - r.X) / cell)), cy = Math.Min(2, (int)((p.Y - r.Y) / cell));
            XoHuman(cy * 3 + cx);
        }

        void XoHuman(int sq)
        {
            if (game != "xo" || xoOver || sq < 0 || sq > 8) return;
            if (XoHimsTurn) { Say("Wait, it's my turn! 🤔", "think", 2); return; }
            if (xo[sq] != 0) { Say("That square is taken! 🙃", "sweat", 2); return; }
            XoPlace(sq);
        }

        void XoPlace(int sq)
        {
            if (sq < 0 || sq > 8 || xo[sq] != 0) return;
            xo[sq] = xoTurn; HatabaSound.Move("Jump");
            var line = XoBrain.Line(xo);
            if (line != null)
            {
                xoOver = true; xoLine = line; xoScore[xoTurn - 1]++;
                if (xoMode == "two") { Say("Three in a row! " + (xoTurn == 1 ? "X" : "O") + " wins 🏆", "party", 60); HatabaSound.Mood(HatabaMood.Party); }
                else if (xoTurn == XoYou) { Say(Hataba.Pick("You got me! 🏆", "Nooo! Well played 👏", "Okay, okay, you win this one 😅"), "party", 60); HatabaSound.Mood(HatabaMood.Party); }
                else { Say(Hataba.Pick("Three in a row! I win 😎", "Hehe, got you! 🦷", "Tooth wins! Again? 😁"), "happy", 60); HatabaSound.Mood(HatabaMood.Happy); }
                XoEnd(); return;
            }
            if (xo.All(v => v != 0))
            {
                xoOver = true; xoScore[2]++;
                Say(xoMode == "two" ? "It's a tie 🤝" : Hataba.Pick("A tie! 🤝", "Nobody wins. Hard to beat a tooth, right? 🦷", "Tie! Play again?"), "think", 60);
                XoEnd(); return;
            }
            xoTurn = xoTurn == 1 ? 2 : 1;
            if (XoHimsTurn) { Say(Hataba.Pick("Hmm… 🤔", "Let me think…", "My turn!"), "think", 3); XoHimLater(); }
            else if (xoMode == "two") Say((xoTurn == 1 ? "X" : "O") + "'s turn", "happy", 30);
            else if (rnd.Next(3) == 0) Say(Hataba.Pick("Your turn 👉", "Your move!", "Go on…"), "happy", 3);
        }

        void XoEnd()
        {
            game = "xo-end";
            board.Controls.Clear();
            var row = Row();
            RowBtn(row, "Play again", Theme.Green, () => XoNew(xoMode, false), 170);
            RowBtn(row, "Change mode", Theme.VPanel, StartXO, 170);
            RowBtn(row, "Other games", Theme.VPanel, Back, 170);
        }

        void PaintXO(Graphics g)
        {
            var r = XoRect(); float cell = r.Width / 3;
            // score and mode at the top left
            string head = xoMode == "" || game == "xo-pick" ? "X O" :
                xoMode == "two" ? "X: " + xoScore[0] + "    O: " + xoScore[1] + "    Ties: " + xoScore[2] :
                "You (X): " + xoScore[0] + "    Hataba (O): " + xoScore[1] + "    Ties: " + xoScore[2] + "    · " + (xoMode == "hard" ? "Hard" : "Easy");
            using (var f = new Font("Segoe UI Semibold", 13f)) g.DrawString(head, f, new SolidBrush(Theme.VText), 20, 16);

            using (var b = new SolidBrush(Theme.VPanel)) g.FillRectangle(b, r);
            using (var p = new Pen(Theme.Gold, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                for (int i = 1; i < 3; i++)
                {
                    g.DrawLine(p, r.X + i * cell, r.Y + 10, r.X + i * cell, r.Bottom - 10);
                    g.DrawLine(p, r.X + 10, r.Y + i * cell, r.Right - 10, r.Y + i * cell);
                }
            using (var num = new Font("Segoe UI", Math.Max(8f, cell / 12f)))
            using (var dim = new SolidBrush(Color.FromArgb(90, Theme.VDim)))
                for (int i = 0; i < 9; i++)
                {
                    float x = r.X + (i % 3) * cell, y = r.Y + (i / 3) * cell, pad = cell * 0.22f;
                    var c = new RectangleF(x + pad, y + pad, cell - 2 * pad, cell - 2 * pad);
                    if (xo[i] == 1)
                        using (var p = new Pen(XoX, Math.Max(4, cell / 11)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        { g.DrawLine(p, c.Left, c.Top, c.Right, c.Bottom); g.DrawLine(p, c.Right, c.Top, c.Left, c.Bottom); }
                    else if (xo[i] == 2)
                        using (var p = new Pen(XoO, Math.Max(4, cell / 11))) g.DrawEllipse(p, c);
                    else if (game == "xo") g.DrawString((i + 1).ToString(), num, dim, x + 8, y + 6);
                }
            if (xoLine != null)
            {
                Func<int, PointF> mid = i => new PointF(r.X + (i % 3) * cell + cell / 2, r.Y + (i / 3) * cell + cell / 2);
                using (var p = new Pen(Color.FromArgb(220, Color.White), Math.Max(5, cell / 14)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(p, mid(xoLine[0]), mid(xoLine[2]));
            }
            // whose turn, beside the board
            if (game == "xo" && !xoOver)
            {
                var c = new RectangleF(r.Right + 20, r.Y, 30, 30);
                if (xoTurn == 1) using (var p = new Pen(XoX, 5)) { g.DrawLine(p, c.Left, c.Top, c.Right, c.Bottom); g.DrawLine(p, c.Right, c.Top, c.Left, c.Bottom); }
                else using (var p = new Pen(XoO, 5)) g.DrawEllipse(p, c);
            }
        }

        /// <summary>Hataba's X O thinking. Hard plays perfectly (never loses); easy often misses.</summary>
        internal static class XoBrain
        {
            static readonly int[][] lines = {
                new[] { 0, 1, 2 }, new[] { 3, 4, 5 }, new[] { 6, 7, 8 },
                new[] { 0, 3, 6 }, new[] { 1, 4, 7 }, new[] { 2, 5, 8 },
                new[] { 0, 4, 8 }, new[] { 2, 4, 6 } };

            /// <summary>The winning three, or null.</summary>
            public static int[] Line(int[] b)
            {
                foreach (var l in lines) if (b[l[0]] != 0 && b[l[0]] == b[l[1]] && b[l[1]] == b[l[2]]) return l;
                return null;
            }

            static IEnumerable<int> Empty(int[] b) { for (int i = 0; i < 9; i++) if (b[i] == 0) yield return i; }

            /// <summary>A square that wins at once for who, or -1.</summary>
            static int WinNow(int[] b, int who)
            {
                foreach (int i in Empty(b).ToList()) { b[i] = who; bool w = Line(b) != null; b[i] = 0; if (w) return i; }
                return -1;
            }

            /// <summary>Score for the player to move: +10-depth win, 0 tie, -(10-depth) loss.</summary>
            static int Search(int[] b, int who, int depth, int alpha, int beta)
            {
                int other = who == 1 ? 2 : 1, best = int.MinValue; bool any = false;
                for (int i = 0; i < 9; i++)
                {
                    if (b[i] != 0) continue;
                    any = true; b[i] = who;
                    int v = Line(b) != null ? 10 - depth : -Search(b, other, depth + 1, -beta, -alpha);
                    b[i] = 0;
                    if (v > best) best = v;
                    if (best > alpha) alpha = best;
                    if (alpha >= beta) break;
                }
                return any ? best : 0;
            }

            /// <summary>Every best square for who (all equally good).</summary>
            public static List<int> Best(int[] b, int who)
            {
                int other = who == 1 ? 2 : 1, top = int.MinValue; var res = new List<int>();
                foreach (int i in Empty(b).ToList())
                {
                    b[i] = who;
                    int v = Line(b) != null ? 10 : -Search(b, other, 1, -1000, 1000);
                    b[i] = 0;
                    if (v > top) { top = v; res.Clear(); }
                    if (v == top) res.Add(i);
                }
                return res;
            }

            public static int Pick(int[] board, int who, bool hard, Random rnd)
            {
                var b = (int[])board.Clone();
                var empty = Empty(b).ToList();
                if (empty.Count == 0) return -1;
                int other = who == 1 ? 2 : 1;
                if (hard)
                {
                    if (empty.Count == 9) { var open = new[] { 4, 0, 2, 6, 8 }; return open[rnd.Next(open.Length)]; } // centre or a corner
                    var best = Best(b, who); return best[rnd.Next(best.Count)];
                }
                // easy: takes a win most of the time, blocks about half the time, otherwise anywhere
                int w = WinNow(b, who); if (w >= 0 && rnd.Next(10) < 7) return w;
                int s = WinNow(b, other); if (s >= 0 && rnd.Next(2) == 0) return s;
                return empty[rnd.Next(empty.Count)];
            }
        }

        /// <summary>Build check: Hataba on Hard never loses X O, whoever starts and whatever the other player does;
        /// Easy always plays a free square. Writes report.txt; 0 = passed.</summary>
        public static int XoSelfTest(string folder)
        {
            var log = new List<string>(); int fails = 0;
            try
            {
                Directory.CreateDirectory(folder);
                var rnd = new Random(7);
                int games = 0, losses = 0;
                // Hataba as O (other player starts) and as X (Hataba starts, any opening square)
                Action<int[], int, int> walk = null;
                walk = (b, toMove, him) =>
                {
                    if (XoBrain.Line(b) != null || b.All(v => v != 0))
                    {
                        games++;
                        var l = XoBrain.Line(b);
                        if (l != null && b[l[0]] != him) losses++;
                        return;
                    }
                    if (toMove == him)
                        foreach (int m in XoBrain.Best(b, him)) { b[m] = him; walk(b, toMove == 1 ? 2 : 1, him); b[m] = 0; }
                    else
                        for (int i = 0; i < 9; i++) if (b[i] == 0) { b[i] = toMove; walk(b, toMove == 1 ? 2 : 1, him); b[i] = 0; }
                };
                walk(new int[9], 1, 2);
                for (int first = 0; first < 9; first++) { var b = new int[9]; b[first] = 1; walk(b, 2, 1); }
                log.Add("Hard: " + games + " games played out, Hataba lost " + losses);
                if (losses > 0 || games == 0) fails++;

                // Hard takes a win when it has one, and blocks when it must
                var t1 = new[] { 2, 2, 0, 1, 1, 0, 0, 0, 0 }; int p1 = XoBrain.Pick(t1, 2, true, rnd);
                log.Add("Hard takes the win: square " + (p1 + 1) + (p1 == 2 ? " ok" : " WRONG")); if (p1 != 2) fails++;
                var t2 = new[] { 1, 1, 0, 0, 2, 0, 0, 0, 0 }; int p2 = XoBrain.Pick(t2, 2, true, rnd);
                log.Add("Hard blocks: square " + (p2 + 1) + (p2 == 2 ? " ok" : " WRONG")); if (p2 != 2) fails++;

                // Easy always plays a free square, and sometimes loses on purpose
                int bad = 0, easyLosses = 0;
                for (int n = 0; n < 2000; n++)
                {
                    var b = new int[9]; int turn = n % 2 == 0 ? 1 : 2;
                    while (XoBrain.Line(b) == null && b.Any(v => v == 0))
                    {
                        int m = turn == 2 ? XoBrain.Pick(b, 2, false, rnd) : XoBrain.Pick(b, 1, true, rnd);
                        if (m < 0 || m > 8 || b[m] != 0) { bad++; break; }
                        b[m] = turn; turn = turn == 1 ? 2 : 1;
                    }
                    var l = XoBrain.Line(b); if (l != null && b[l[0]] == 1) easyLosses++;
                }
                log.Add("Easy: 2000 games, bad moves " + bad + ", lost to a perfect player " + easyLosses + " times");
                if (bad > 0 || easyLosses == 0) fails++;

                // the hard first reply is quick enough for a slow PC
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 9; i++) { var b = new int[9]; b[i] = 1; XoBrain.Pick(b, 2, true, rnd); }
                sw.Stop();
                log.Add("Hard first replies, all 9 openings: " + sw.ElapsedMilliseconds + " ms");
            }
            catch (Exception ex) { log.Add("Error: " + ex); fails++; }
            log.Add(fails == 0 ? "PASSED" : "FAILED (" + fails + ")");
            try { File.WriteAllLines(Path.Combine(folder, "report.txt"), log); } catch { }
            return fails == 0 ? 0 : 1;
        }
    }
}
