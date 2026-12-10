using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// Party games for 2 to 4 players on one PC, in Arabic, with Hataba as the host:
    /// Hataba's quiz, Reaction race, Draw and guess, Connect four, Hataba says.
    /// Each player has one key: player 1 = A, player 2 = L, player 3 = Z, player 4 = M.
    /// </summary>
    public partial class HatabaGames
    {
        int np = 2;
        readonly int[] score = new int[4];
        static readonly Keys[] pkeys = { Keys.A, Keys.L, Keys.Z, Keys.M };
        static readonly Color[] pcol = { Color.FromArgb(240, 190, 60), Color.FromArgb(80, 170, 255), Color.FromArgb(60, 200, 120), Color.FromArgb(235, 110, 200) };
        static string PName(int i) { return "لاعب " + "١٢٣٤"[i] + " (" + pkeys[i] + ")"; }
        int PlayerOf(Keys k) { for (int i = 0; i < np; i++) if (pkeys[i] == k) return i; return -1; }
        static bool IsArabic(string s) { return s != null && s.Any(c => c >= 0x0600 && c <= 0x06FF); }
        static string Num(int n) { return new string(n.ToString().Select(c => char.IsDigit(c) ? (char)('٠' + (c - '0')) : c).ToArray()); }

        static void Rtl(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment al = StringAlignment.Near, StringAlignment line = StringAlignment.Near)
        {
            using (var sf = new StringFormat(StringFormatFlags.DirectionRightToLeft) { Alignment = al, LineAlignment = line })
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, r, sf);
        }

        // something to do a little later (one at a time), run from the game timer
        Action after; DateTime afterAt;
        void Later(int ms, Action a) { after = a; afterAt = DateTime.Now.AddMilliseconds(ms); }

        void BeginParty(string g) { Begin(g); after = null; Array.Clear(score, 0, 4); }

        /// <summary>The party part of the menu: how many players, their keys, and the five games.</summary>
        void PartyMenu(int y)
        {
            var head = new Label { Text = "ألعاب جماعية: من ٢ لـ ٤ لاعبين على نفس الجهاز", Font = new Font("Segoe UI Semibold", 15f), ForeColor = Theme.VText, AutoSize = true, Location = new Point(220, y), RightToLeft = RightToLeft.Yes };
            menu.Controls.Add(head);
            var cnt = new Label { Text = "عدد اللاعبين:", AutoSize = true, ForeColor = Theme.VDim, Location = new Point(220, y + 44), RightToLeft = RightToLeft.Yes };
            menu.Controls.Add(cnt);
            for (int n = 2; n <= 4; n++)
            {
                int k = n;
                var b = new Button { Text = Num(n), Location = new Point(330 + (n - 2) * 56, y + 36), Size = new Size(48, 36), FlatStyle = FlatStyle.Flat, BackColor = np == n ? Theme.Gold : Theme.VPanel, ForeColor = np == n ? Color.Black : Theme.VText, Font = new Font("Segoe UI Semibold", 12f), Cursor = Cursors.Hand };
                b.FlatAppearance.BorderColor = Theme.Gold; b.Click += (s, e) => { np = k; BuildMenu(); };
                menu.Controls.Add(b);
            }
            menu.Controls.Add(new Label { Text = "كل لاعب له زرار: " + string.Join("، ", Enumerable.Range(0, np).Select(i => "لاعب " + "١٢٣٤"[i] + " = " + pkeys[i])), AutoSize = true, ForeColor = Theme.VDim, Location = new Point(510, y + 44), RightToLeft = RightToLeft.Yes });
            int gy = y + 90;
            AddGame(220, gy, "❓  مسابقة حطبة", "أسئلة عامة خفيفة. اللي يدوس زرّه الأول يجاوب. ١٠ أسئلة.", StartQuiz, true); gy += 72;
            AddGame(220, gy, "⚡  مين الأسرع؟", "استنى لما حطبة يقول «دلوقتي!» وادوس قبل الكل. اللي يدوس بدري يخسر نقطة.", StartReact, true); gy += 72;
            AddGame(220, gy, "✏️  ارسم وخمّن", "واحد يرسم كلمة من عند حطبة والباقيين يخمّنوا.", StartDraw, true); gy += 72;
            AddGame(220, gy, "🔴  أربعة في صف", "لاعب ١ ضد لاعب ٢. أول واحد يعمل ٤ في صف يكسب.", () => { Array.Clear(score, 0, 4); StartC4(); }, true); gy += 72;
            AddGame(220, gy, "🗣️  حطبة بيقول", "نفّذ بس لما حطبة يقول «حطبة بيقول». آخر واحد يفضل في اللعبة يكسب.", StartSays, true);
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
            if (game == "draw") { DrawDown(p); return true; }
            return false;
        }

        bool PartyPaint(Graphics g)
        {
            string gm = game.Replace("-end", "");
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
                for (int i = 0; i < n; i++)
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
            Say(win.Count == 1 ? "مبروك يا " + PName(win[0]) + "! كسبت بـ " + Num(best) + " 🏆" : "تعادل! " + string.Join(" و ", win.Select(PName)) + " 🤝", "party", 60);
            HatabaSound.Mood(HatabaMood.Party);
            AgainButtons(again, true);
        }

        FlowLayoutPanel Row()
        {
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 76, Padding = new Padding(20, 10, 20, 0), BackColor = Theme.VBack, FlowDirection = FlowDirection.RightToLeft };
            board.Controls.Add(row); return row;
        }
        Button RowBtn(FlowLayoutPanel row, string text, Color back, Action click, int w = 190)
        {
            var b = new Button { Text = text, Size = new Size(w, 52), FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = back == Theme.VPanel ? Theme.VText : Color.White, Font = new Font("Segoe UI Semibold", 12f), Cursor = Cursors.Hand, RightToLeft = RightToLeft.Yes, TabStop = false };
            b.FlatAppearance.BorderColor = Theme.Gold; b.Click += (s, e) => click(); row.Controls.Add(b); return b;
        }

        // ================================================================ 1. Hataba's quiz
        class Q { public string T; public string[] A; public int C; public Q(string t, int c, params string[] a) { T = t; C = c; A = a; } }
        static readonly Q[] quiz =
        {
            new Q("أي كوكب اسمه الكوكب الأحمر؟", 0, "المريخ", "الزهرة", "المشتري", "زحل"),
            new Q("السنة الكبيسة فيها كام يوم؟", 1, "٣٦٥", "٣٦٦", "٣٦٤", "٣٦٠"),
            new Q("إيه أكبر محيط في العالم؟", 2, "الأطلسي", "الهندي", "الهادئ", "المتجمد الشمالي"),
            new Q("إيه عاصمة اليابان؟", 2, "كيوتو", "أوساكا", "طوكيو", "سول"),
            new Q("فريق كورة القدم فيه كام لاعب في الملعب؟", 2, "٩", "١٠", "١١", "١٢"),
            new Q("النبات بياخد أي غاز من الهوا؟", 1, "الأكسجين", "ثاني أكسيد الكربون", "النيتروجين", "الهيليوم"),
            new Q("٧ × ٨ = ؟", 1, "٥٤", "٥٦", "٥٨", "٦٤"),
            new Q("إيه أكبر حيوان على الأرض؟", 1, "الفيل", "الحوت الأزرق", "الزرافة", "القرش"),
            new Q("أزرق + أصفر = أي لون؟", 0, "أخضر", "بنفسجي", "برتقالي", "بني"),
            new Q("العالم فيه كام قارة؟", 2, "٥", "٦", "٧", "٨"),
            new Q("إيه أصغر عدد أولي؟", 2, "صفر", "١", "٢", "٣"),
            new Q("إيه عاصمة فرنسا؟", 1, "ليون", "باريس", "نيس", "مارسيليا"),
            new Q("ساعتين فيهم كام دقيقة؟", 1, "١٠٠", "١٢٠", "١٤٠", "١٦٠"),
            new Q("المية بتغلي عند كام درجة مئوية (عند سطح البحر)؟", 1, "٩٠", "١٠٠", "١١٠", "١٢٠"),
            new Q("أي آلة موسيقية فيها ٨٨ مفتاح؟", 2, "الجيتار", "الكمان", "البيانو", "الناي"),
            new Q("إيه أسرع حيوان على الأرض؟", 1, "الأسد", "الفهد", "الحصان", "الغزال"),
            new Q("الشكل السداسي له كام ضلع؟", 1, "٥", "٦", "٧", "٨"),
            new Q("أي كوكب أقرب للشمس؟", 2, "الزهرة", "الأرض", "عطارد", "المريخ"),
            new Q("إيه عاصمة إيطاليا؟", 1, "ميلانو", "روما", "فينيسيا", "نابولي"),
            new Q("الأسبوع فيه كام ساعة؟", 2, "١٤٨", "١٥٦", "١٦٨", "١٧٢"),
            new Q("مين رسم الموناليزا؟", 2, "بيكاسو", "فان جوخ", "ليوناردو دافنشي", "مايكل أنجلو"),
            new Q("أي بحر موجود شمال مصر؟", 1, "البحر الأحمر", "البحر المتوسط", "البحر الأسود", "البحر الميت"),
            new Q("١٥ + ٢٧ = ؟", 1, "٤١", "٤٢", "٤٣", "٤٤"),
            new Q("العنكبوت له كام رجل؟", 1, "٦", "٨", "١٠", "١٢"),
            new Q("كأس العالم ٢٠٢٢ اتلعب فين؟", 0, "قطر", "روسيا", "البرازيل", "أمريكا"),
            new Q("أي معدن بيبقى سايل في درجة حرارة الأوضة؟", 1, "الحديد", "الزئبق", "الفضة", "الرصاص"),
            new Q("إيه أصلب مادة طبيعية؟", 2, "الدهب", "الحديد", "الألماس", "الكوارتز"),
            new Q("قوس قزح فيه كام لون؟", 2, "٥", "٦", "٧", "٨"),
            new Q("أي طير رمز للسلام؟", 1, "النسر", "الحمامة", "الغراب", "الببغاء"),
            new Q("إيه عاصمة السعودية؟", 2, "جدة", "مكة", "الرياض", "الدمام"),
            new Q("الكيلو فيه كام جرام؟", 2, "١٠", "١٠٠", "١٠٠٠", "١٠٠٠٠"),
            new Q("أي كوكب مشهور بالحلقات اللي حواليه؟", 1, "المريخ", "زحل", "عطارد", "الزهرة"),
            new Q("النحل بيعمل إيه؟", 1, "لبن", "عسل", "حرير", "قطن"),
            new Q("الجيتار العادي فيه كام وتر؟", 2, "٤", "٥", "٦", "٧"),
            new Q("إيه أكبر دولة في العالم في المساحة؟", 3, "كندا", "الصين", "أمريكا", "روسيا"),
            new Q("أي مدينة اسمها «التفاحة الكبيرة»؟", 2, "لوس أنجلوس", "شيكاغو", "نيويورك", "بوسطن"),
            new Q("إيه أطول نهر في أفريقيا؟", 2, "الكونغو", "النيجر", "النيل", "الزمبيزي"),
            new Q("الإنسان البالغ عنده كام سنّة دائمة (بضروس العقل)؟", 2, "٢٨", "٣٠", "٣٢", "٣٦"),
            new Q("إيه أصلب حاجة في جسم الإنسان؟", 3, "عضم الفخد", "الجمجمة", "الضوافر", "مينا السنان"),
            new Q("أي بلد فيها برج إيفل؟", 0, "فرنسا", "إيطاليا", "إسبانيا", "ألمانيا"),
        };
        List<Q> qs; int qi, buzz = -1, qShown = -1; readonly bool[] qOut = new bool[4]; string qPhase = ""; DateTime qAt; DateTime qNextTease;

        void StartQuiz()
        {
            BeginParty("quiz");
            qs = quiz.OrderBy(_ => rnd.Next()).Take(10).ToList(); qi = -1;
            Say("أهلاً بيكم في مسابقة حطبة! 🎤 اللي يعرف الإجابة يدوس زرّه الأول.", "party", 3);
            Later(2500, NextQ);
        }

        void NextQ()
        {
            qi++;
            if (qi >= qs.Count) { EndParty(StartQuiz); return; }
            buzz = -1; qShown = -1; Array.Clear(qOut, 0, 4); qPhase = "ask"; qAt = DateTime.Now; qNextTease = qAt.AddSeconds(7);
            Say("سؤال " + Num(qi + 1) + " من " + Num(qs.Count) + ". مين يعرف؟", "think", 3);
        }

        bool QuizKey(Keys k, int p)
        {
            if (qPhase != "ask") return p >= 0;
            if (buzz < 0)
            {
                if (p < 0 || qOut[p]) return p >= 0;
                buzz = p; qAt = DateTime.Now; HatabaSound.Mood(HatabaMood.Alert);
                Say(PName(p) + "! اختار ١ أو ٢ أو ٣ أو ٤ 👀", "alert", 8);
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
                Say(Hataba.Pick("صح! برافو يا ", "إجابة عبقرية يا ", "الله عليك يا ") + PName(buzz) + " 🎉", "happy", 3);
                Later(2000, NextQ);
                return;
            }
            score[buzz]--; qOut[buzz] = true; HatabaSound.Mood(HatabaMood.Sweat);
            Say("غلط! نقطة ناقصة يا " + PName(buzz) + " 😬 حد تاني يعرف؟", "sweat", 4);
            buzz = -1; qAt = DateTime.Now;
            if (Enumerable.Range(0, np).All(i => qOut[i])) QuizReveal();
        }

        void QuizReveal()
        {
            var q = qs[qi]; qShown = q.C; qPhase = "show"; buzz = -1;
            Say("الإجابة كانت: " + q.A[q.C], "think", 3);
            Later(2600, NextQ);
        }

        void QuizStep()
        {
            if (qPhase != "ask") return;
            var now = DateTime.Now;
            if (buzz >= 0 && (now - qAt).TotalSeconds > 8) { Say("الوقت خلص يا " + PName(buzz) + "! ⏰", "sweat", 3); qOut[buzz] = true; score[buzz]--; buzz = -1; qAt = now; if (Enumerable.Range(0, np).All(i => qOut[i])) QuizReveal(); }
            else if (buzz < 0 && (now - qAt).TotalSeconds > 15) QuizReveal();
            else if (buzz < 0 && now >= qNextTease) { qNextTease = now.AddSeconds(30); Say(Hataba.Pick("سهلة دي! 😏", "يلا يا جماعة، الوقت بيجري ⏳", "أنا عارفها على فكرة 🤭"), "think", 3); }
        }

        RectangleF QRect(int i)
        {
            var a = board.ClientRectangle; float w = Math.Min(330, (a.Width - 260) / 2f), h = 64, x0 = a.Width / 2f - w - 10, y0 = a.Height / 2f - 10;
            // right to left: option 1 top right, 2 top left, 3 bottom right, 4 bottom left
            return new RectangleF(i % 2 == 0 ? x0 + w + 20 : x0, y0 + (i / 2) * (h + 16), w, h);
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
                string st = qPhase == "ask" ? (buzz >= 0 ? "دور " + PName(buzz) + ": دوس رقم الإجابة أو اضغط عليها" : "ادوس زرّك لو عارف") : "";
                if (game.EndsWith("-end")) st = "";
                Rtl(g, st, f, buzz >= 0 ? pcol[buzz] : Theme.VDim, new RectangleF(120, QRect(2).Bottom + 20, a.Width - 300, 30), StringAlignment.Center);
                var outs = Enumerable.Range(0, np).Where(i => qOut[i]).Select(PName).ToList();
                if (outs.Count > 0 && qPhase == "ask") Rtl(g, "خرجوا من السؤال ده: " + string.Join("، ", outs), f, Theme.VDim, new RectangleF(120, QRect(2).Bottom + 50, a.Width - 300, 30), StringAlignment.Center);
            }
        }

        // ================================================================ 2. Reaction race
        string rPhase = ""; DateTime rGo; int rWin = -1; double rMs; int rFoul = -1;

        void StartReact() { BeginParty("react"); Say("أول واحد يوصل ٥ نقط يكسب. ما تدوسش قبل ما أقول «دلوقتي!» 😉", "think", 3); Later(2800, NextReact); }

        void NextReact()
        {
            rPhase = "wait"; rWin = -1; rFoul = -1;
            rGo = DateTime.Now.AddMilliseconds(1500 + rnd.Next(4000));
            Say(Hataba.Pick("استعدوا…", "استنوا… استنوا…", "ركّزوا… 👀"), "think", 10);
        }

        void ReactStep()
        {
            if (rPhase == "wait" && DateTime.Now >= rGo) { rPhase = "go"; Say("دلوقتي!!! ⚡", "shock", 3); HatabaSound.Mood(HatabaMood.Shock); }
        }

        void ReactKey(int p)
        {
            if (rPhase == "wait")
            {
                score[p]--; rFoul = p; rPhase = "foul"; HatabaSound.Mood(HatabaMood.Sweat);
                Say(PName(p) + " داس بدري! نقطة ناقصة 😅", "sweat", 3);
                Later(2000, NextReact);
            }
            else if (rPhase == "go")
            {
                rWin = p; rMs = (DateTime.Now - rGo).TotalMilliseconds; score[p]++; rPhase = "won"; HatabaSound.Mood(HatabaMood.Happy);
                Say(PName(p) + " الأسرع! " + Num((int)rMs) + " ملّي ثانية 🚀", "happy", 3);
                if (score[p] >= 5) Later(1800, () => EndParty(StartReact)); else Later(2200, NextReact);
            }
        }

        void PaintReact(Graphics g)
        {
            var a = board.ClientRectangle; float d = Math.Min(a.Width, a.Height) * 0.42f;
            var r = new RectangleF(a.Width / 2f - d / 2 - 60, a.Height / 2f - d / 2 + 10, d, d);
            Color c = rPhase == "go" ? Theme.Green : rPhase == "won" ? pcol[Math.Max(0, rWin)] : rPhase == "foul" ? Theme.Grey : Theme.Red;
            using (var b = new SolidBrush(c)) g.FillEllipse(b, r);
            string s = rPhase == "go" ? "دلوقتي!" : rPhase == "won" ? PName(rWin) : rPhase == "foul" ? "بدري!" : rPhase == "wait" ? "استنى" : "";
            using (var f = new Font("Segoe UI Semibold", 26f)) Rtl(g, s, f, Color.White, r, StringAlignment.Center, StringAlignment.Center);
            using (var f = new Font("Segoe UI", 12f)) Rtl(g, "أول واحد يوصل ٥ نقط يكسب", f, Theme.VDim, new RectangleF(r.X - 100, r.Bottom + 14, r.Width + 200, 30), StringAlignment.Center);
        }

        // ================================================================ 3. Draw and guess
        static readonly string[] words =
        {
            "قطة", "بيت", "شمس", "شجرة", "عربية", "سمكة", "عجلة", "جيتار", "بيتزا", "صاروخ", "شمسية", "ساعة", "موبايل", "تفاحة", "موزة",
            "كرسي", "نضارة", "تاج", "كورة", "نجمة", "قمر", "مركب", "طيارة", "جمل", "هرم", "وردة", "تعبان", "آيس كريم", "تورتة", "مفتاح",
            "كتاب", "كوباية", "جزمة", "برنيطة", "قوس قزح", "كوبري", "كلب", "فيل", "فرشة سنان", "سلّم", "شمعة", "طيارة ورق", "قطر", "جبل",
            "سحابة", "قلب", "عنكبوت", "لمبة", "سرير", "فانوس", "ضرس", "نخلة", "بطريق", "زرافة", "مقص", "شنطة", "باب", "شباك", "سمكة قرش", "فراشة"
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
            Say(PName(drawer) + " هيرسم. الباقيين بصّوا بعيد! 🙈", "think", 60);
            var row = Row();
            RowBtn(row, "👁  اعرض كلمتي", Theme.VPanel, () => { if (dPhase != "ready" && dPhase != "peek") return; dPhase = "peek"; dAt = DateTime.Now; });
            RowBtn(row, "✏️  ابدأ الرسم", Theme.Green, StartDrawing);
        }

        void StartDrawing()
        {
            if (dPhase != "ready" && dPhase != "peek") return;
            dPhase = "draw"; dAt = DateTime.Now; dTease = dAt.AddSeconds(12); board.Controls.Clear();
            Say("يلا ارسم! معاك دقيقة ونص ⏳", "happy", 3);
            var row = Row();
            for (int i = 0; i < np; i++) { int k = i; if (k != drawer) RowBtn(row, PName(k) + " عرفها", pcol[k], () => DrawGuessed(k), 180); }
            RowBtn(row, "محدش عرفها", Theme.VPanel, () => DrawGuessed(-1), 140);
            RowBtn(row, "🧽 امسح", Theme.VPanel, () => { strokes.Clear(); stroke = null; }, 110);
        }

        void DrawGuessed(int who)
        {
            if (dPhase != "draw") return;
            dPhase = "done"; board.Controls.Clear();
            if (who >= 0) { score[who]++; score[drawer]++; HatabaSound.Mood(HatabaMood.Party); Say("صح! الكلمة كانت «" + word + "». نقطة لـ " + PName(who) + " ونقطة للرسّام 🎨", "party", 4); }
            else { Say("الكلمة كانت «" + word + "» 😅", "sad", 4); }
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
                else if (now >= dTease) { dTease = now.AddSeconds(14 + rnd.Next(8)); Say(Hataba.Pick("ده جمل ولا سحابة؟ 🤔", "رسم فنان! 🎨", "أنا عارفها… لأ مش عارفها 😅", "قرّبتوا! يمكن…", "بيكاسو بنفسه! 😂"), "think", 3); }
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
                else if (dPhase == "ready") Rtl(g, "الرسّام: " + PName(drawer) + "\nدوس «اعرض كلمتي» والباقيين يبصّوا بعيد", f, Color.FromArgb(90, 90, 100), r, StringAlignment.Center, StringAlignment.Center);
                else if (dPhase == "draw") { int left = Math.Max(0, 90 - (int)(DateTime.Now - dAt).TotalSeconds); Rtl(g, "الرسّام: " + PName(drawer) + "   ⏳ " + Num(left), f, pcol[drawer], new RectangleF(r.X, r.Y + 6, r.Width - 10, 30)); }
                else if (dPhase == "done") Rtl(g, "الكلمة: " + word, f, Theme.Red, new RectangleF(r.X, r.Y + 6, r.Width - 10, 30));
            }
        }

        // ================================================================ 4. Connect four
        readonly int[,] c4 = new int[7, 6]; int c4Turn; bool c4Over; readonly List<Point> c4Line = new List<Point>();

        void StartC4()
        {
            Begin("c4"); after = null; Array.Clear(c4, 0, c4.Length); c4Turn = 0; c4Over = false; c4Line.Clear();
            Say((np > 2 ? "اللعبة دي لاتنين: لاعب ١ ضد لاعب ٢. " : "") + "دور " + PName(0) + ". اضغط على عمود أو دوس رقمه (١ لـ ٧).", "happy", 5);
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
            if (row < 0) { Say("العمود ده مليان! 🙃", "sweat", 2); return; }
            c4[col, row] = c4Turn + 1; HatabaSound.Move("Jump");
            if (C4Win(col, row))
            {
                c4Over = true; score[c4Turn]++; HatabaSound.Mood(HatabaMood.Party);
                Say("أربعة في صف! مبروك يا " + PName(c4Turn) + " 🏆", "party", 60);
                game = "c4-end"; AgainButtons(StartC4, true); return;
            }
            bool full = true; for (int x = 0; x < 7; x++) if (c4[x, 5] == 0) full = false;
            if (full) { c4Over = true; Say("اللوحة اتملت! تعادل 🤝", "think", 60); game = "c4-end"; AgainButtons(StartC4, true); return; }
            c4Turn ^= 1;
            Say(rnd.Next(3) == 0 ? Hataba.Pick("حركة حلوة! 👌", "أوه… خطيرة دي 😮", "متأكد؟ 🤔", "أنا كنت هلعبها برضه!") + " دور " + PName(c4Turn) : "دور " + PName(c4Turn), rnd.Next(2) == 0 ? "think" : "happy", 30);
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
        static readonly string[] pressOrders = { "دوس زرّك!", "اضغط بسرعة!", "يلا دوس!", "دوس دلوقتي!" };
        static readonly string[] stillOrders = { "ما تدوسش!", "ولا حركة!", "اثبت مكانك!", "إيدك بعيد عن الزرار!" };

        void StartSays()
        {
            BeginParty("says"); hRound = 0; hPhase = "intro";
            for (int i = 0; i < 4; i++) alive[i] = i < np;
            Say("لما أقول «حطبة بيقول» نفّذوا. من غيرها؟ ما تعملوش حاجة! 😈", "think", 4);
            Later(4000, NextOrder);
        }

        void NextOrder()
        {
            hRound++; hSays = rnd.Next(3) != 0; hPress = rnd.Next(4) != 0;
            order = (hSays ? "حطبة بيقول: " : "") + (hPress ? pressOrders[rnd.Next(pressOrders.Length)] : stillOrders[rnd.Next(stillOrders.Length)]);
            Array.Clear(pressed, 0, 4); hPhase = "order";
            hEnd = DateTime.Now.AddMilliseconds(Math.Max(1100, 2800 - hRound * 90));
            Say(order, hSays ? "alert" : "think", 4);
        }

        void SaysKey(int p)
        {
            if (hPhase != "order" || !alive[p] || pressed[p]) return;
            pressed[p] = true;
            if (!(hSays && hPress)) Out(p, hSays ? "حطبة قال ما تدوسش! 😂" : "حطبة ما قالش «حطبة بيقول»! 😈");
        }

        void Out(int p, string why) { alive[p] = false; HatabaSound.Mood(HatabaMood.Sweat); Say(PName(p) + " خرج! " + why, "party", 3); }

        void SaysStep()
        {
            if (hPhase != "order" || DateTime.Now < hEnd) return;
            if (hSays && hPress) foreach (var who in Enumerable.Range(0, np).Where(i => alive[i] && !pressed[i]).ToList()) Out(who, "ما داسش في الوقت! ⏰");
            hPhase = "gap";
            int left = Enumerable.Range(0, np).Count(i => alive[i]);
            if (left <= 1)
            {
                Later(1500, () =>
                {
                    int w = Enumerable.Range(0, np).FirstOrDefault(i => alive[i]);
                    if (left == 1) score[w]++;
                    game = "says-end"; after = null;
                    Say(left == 1 ? "مبروك يا " + PName(w) + "! آخر واحد صامد 🏆" : "كلكم خرجتوا! محدش كسب 😂", "party", 60);
                    HatabaSound.Mood(HatabaMood.Party);
                    AgainButtons(StartSays, true);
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
                    var r = new RectangleF(x0 - (i + 1) * (w + 16), a.Height / 2f, w, h);
                    using (var b = new SolidBrush(alive[i] ? Color.FromArgb(70, pcol[i]) : Color.FromArgb(40, 40, 40))) g.FillRectangle(b, r);
                    using (var p = new Pen(alive[i] ? pcol[i] : Theme.Grey, pressed[i] && hPhase == "order" ? 5 : 2)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                    Rtl(g, PName(i) + "\n" + (alive[i] ? (pressed[i] && hPhase == "order" ? "داس ✋" : "في اللعبة") : "خرج ❌"), f, alive[i] ? Color.White : Theme.Grey, r, StringAlignment.Center, StringAlignment.Center);
                }
        }
    }
}
