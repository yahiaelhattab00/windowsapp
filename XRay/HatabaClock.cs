using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>
    /// Hataba's work clock: a small pixel bar on the main window that counts the day's work, a Today list under it, and break
    /// popups (stand up, tea, coffee, clinic done). Popups never come up over a patient or an X-ray. Everything is a still
    /// picture drawn by the app itself; the bar redraws once a second at most, and not at all while the clock is stopped.
    /// </summary>
    public static class WorkClock
    {
        public enum State { Off, Working, Ready, Break, Xray, Quiet, Paused, Done }

        /// <summary>One day's work on this PC. No windows in here, so the self-test can run it.</summary>
        public class WorkDay
        {
            public string Day { get; set; }             // yyyy-MM-dd; a day runs from 4 AM to 4 AM (late clinics)
            public double Worked { get; set; }          // seconds
            public double Round { get; set; }           // Worked when this round of breaks began (a new round starts after coffee)
            public int[] Taken { get; set; }            // per break: 0 not yet, 1 taken, 2 skipped
            public int Streak { get; set; }             // days in a row with 30 minutes of work (one day off in between is fine)
            public string LastDay { get; set; }         // the last day that counted for the streak
            public bool Done { get; set; }
            public WorkDay() { Day = ""; Taken = new int[3]; }

            public static DateTime DayOf(DateTime t) { return t.AddHours(-4).Date; }
            public double Pos { get { return Worked - Round; } }

            /// <summary>A new day: the clock starts from zero, the streak stays.</summary>
            public bool Roll(DateTime now)
            {
                string d = DayOf(now).ToString("yyyy-MM-dd");
                if (Day == d) return false;
                Day = d; Worked = Round = 0; Taken = new int[3]; Done = false;
                return true;
            }
            public void Add(double sec)
            {
                Worked += sec;
                if (Worked < 1800 || LastDay == Day) return;
                DateTime was, today; bool near = DateTime.TryParse(LastDay, out was) && DateTime.TryParse(Day, out today) && (today - was).TotalDays <= 2;
                Streak = near ? Streak + 1 : 1; LastDay = Day;
            }
            /// <summary>The break that is ready now (the longest one reached), or -1.</summary>
            public int Due(int[] mins)
            {
                for (int i = 2; i >= 0; i--) if (Taken[i] == 0 && Pos >= mins[i] * 60) return i;
                return -1;
            }
            /// <summary>The next break to come, or -1.</summary>
            public int Next(int[] mins)
            {
                for (int i = 0; i < 3; i++) if (Taken[i] == 0 && Pos < mins[i] * 60) return i;
                return -1;
            }
            /// <summary>Taken (1) or skipped (2). Shorter breaks he never took count as skipped; after coffee a new round starts.</summary>
            public void Mark(int i, int how)
            {
                for (int j = 0; j < i; j++) if (Taken[j] == 0) Taken[j] = 2;
                Taken[i] = how;
                if (i == 2) { Round = Worked; Taken = new int[3]; }
            }
        }

        public class Kind { public string Title, Soon, Ready, English, Arabic; public Color Color; public int BreakMin; }
        public static readonly Kind[] Kinds =
        {
            new Kind { Title = "STAND UP!", Soon = "STAND", Ready = "TIME TO STAND", Color = Color.FromArgb(63, 127, 224), BreakMin = 3, English = "{0} in the chair.\nStretch your back, doctor.", Arabic = "قوم افرد ضهرك شوية يا دكتور" },
            new Kind { Title = "TEA TIME", Soon = "TEA", Ready = "TEA IS READY", Color = Color.FromArgb(214, 52, 60), BreakMin = 10, English = "{0} of work done.\nYour glass of tea is waiting.", Arabic = "وقت كوباية شاي يا دكتور" },
            new Kind { Title = "COFFEE BREAK", Soon = "COFFEE", Ready = "COFFEE IS READY", Color = Color.FromArgb(51, 96, 66), BreakMin = 15, English = "{0} of work. Coffee first,\nthen the next patient.", Arabic = "فنجان قهوة وارجع يا دكتور" },
            new Kind { Title = "CLINIC DONE", Color = Color.FromArgb(201, 70, 127), English = "{0}.\nGo home, doctor!", Arabic = "خلصنا النهارده. روّح يا دكتور!" },
        };

        internal static WorkDay Day = new WorkDay();
        internal static State Now = State.Off;
        internal static int BreakKind = -1; internal static DateTime BreakStart, BreakEnd;
        static DateTime snooze = DateTime.MinValue, last, saved, doneAt;
        static bool dirty, wasPaused;
        static Form host; static Func<bool> homeShown;
        static Timer timer;
        static ClockBar bar; static TodayPanel panel; static BreakPopup popup;

        public static bool On { get { var s = Settings.Current; return s != null && s.HatabaClock && Hataba.On; } }
        public static int[] Mins { get { var s = Settings.Current; return s == null ? new[] { 30, 60, 120 } : new[] { s.HatabaStandMin, s.HatabaTeaMin, s.HatabaCoffeeMin }; } }
        static string FilePath { get { return Path.Combine(Settings.Dir, "hataba-clock.json"); } }

        public static void Start(Form mainWindow, Func<bool> isHomeShown)
        {
            host = mainWindow; homeShown = isHomeShown;
            try { if (File.Exists(FilePath)) Day = new JavaScriptSerializer().Deserialize<WorkDay>(File.ReadAllText(FilePath)) ?? Day; }
            catch (Exception ex) { Log.Write("Hataba's clock file", ex); }
            if (Day.Taken == null || Day.Taken.Length != 3) Day.Taken = new int[3];
            last = saved = doneAt = DateTime.Now;
            timer = new Timer { Interval = 1000 };
            timer.Tick += (s, e) => { try { Tick(); } catch (Exception ex) { timer.Stop(); Log.Write("Hataba's clock stopped", ex); } };
            timer.Start(); Tick();
            host.FormClosed += (s, e) => { timer.Stop(); Save(); };
        }

        /// <summary>The bar on the main window (made again when the window's look changes).</summary>
        public static ClockBar MakeBar()
        {
            var b = bar = new ClockBar();
            b.Click += (s, e) => TogglePanel();
            return b;
        }

        static void Save()
        {
            if (!dirty) return;
            dirty = false; saved = DateTime.Now;
            try { Store.WriteAtomic(FilePath, new JavaScriptSerializer().Serialize(Day)); } catch (Exception ex) { Log.Write("Hataba's clock file", ex); }
        }

        static void Tick()
        {
            var now = DateTime.Now; double dt = Math.Max(0, Math.Min(5, (now - last).TotalSeconds)); last = now;   // the PC slept: that time doesn't count
            if (!On)
            {
                if (Now != State.Off) { Now = State.Off; CloseAll(); Save(); if (bar != null && !bar.IsDisposed) bar.Refit(); }
                return;
            }
            bool wasOff = Now == State.Off;
            if (Day.Roll(now)) { dirty = true; BreakKind = -1; snooze = DateTime.MinValue; }
            bool xray = Hataba.Dnd && !Hataba.NapAsked;
            double idle = HatabaBuddy.IdleMinutes();
            if (Day.Done && xray && Hataba.LastXray > doneAt) { Day.Done = false; dirty = true; }       // one more patient after all
            if (BreakKind >= 0 && (xray || now >= BreakEnd)) EndBreak();
            if (Day.Done) Now = State.Done;
            else if (BreakKind >= 0) Now = State.Break;
            else if (idle >= 10 && !xray) { Now = State.Paused; wasPaused = true; }
            else
            {
                if (wasPaused) { wasPaused = false; int d = Day.Due(Mins); if (d >= 0) Day.Mark(d, 1); }   // he was away 10 minutes: that was the break
                Day.Add(dt); dirty = true;
                Now = xray ? State.Xray : Hataba.NapAsked ? State.Quiet : Day.Due(Mins) >= 0 ? State.Ready : State.Working;
            }
            bool mayShow = MayShow(xray);
            if (popup != null && !popup.Peek && !mayShow) ClosePopup();
            if (panel != null && !HomeVisible()) ClosePanel();
            if (popup != null && popup.Peek && !HomeVisible()) ClosePopup();
            var s = Settings.Current;
            // three quiet seconds first, so it never comes up under a click or while typing a name
            if (Now == State.Ready && s.HatabaBreakPopups && mayShow && popup == null && panel == null && now >= snooze && idle * 60 >= 3) ShowPopup(Day.Due(Mins), false);
            if (dirty && (now - saved).TotalSeconds >= 60) Save();
            if (bar != null && !bar.IsDisposed) { if (wasOff) bar.Refit(); bar.Update_(); }
            if (panel != null) panel.Update_();
        }

        static bool HomeVisible() { return host != null && !host.IsDisposed && host.Visible && host.WindowState != FormWindowState.Minimized && homeShown(); }
        static bool MayShow(bool xray)
        {
            if (xray || Hataba.NapAsked || !HomeVisible()) return false;
            return Form.ActiveForm == host;                   // the viewer, a dialog or another program is in front: wait
        }

        internal static void ShowPopup(int kind, bool peek)
        {
            ClosePopup();
            popup = new BreakPopup(kind, peek, host);
            popup.FormClosed += (s, e) => popup = null;
            popup.Show(host);
            if (!peek) HatabaSound.Mood(HatabaMood.Happy);
        }
        static void ClosePopup() { var p = popup; popup = null; if (p != null && !p.IsDisposed) p.Close(); }
        static void ClosePanel() { var p = panel; panel = null; if (p != null && !p.IsDisposed) p.Close(); }
        static void CloseAll() { ClosePopup(); ClosePanel(); }

        public static void TogglePanel()
        {
            if (panel != null) { ClosePanel(); return; }
            if (!On || !HomeVisible()) return;
            Activity.Use("hataba.clock");
            panel = new TodayPanel(host, bar != null && !bar.IsDisposed && bar.Visible ? bar.RectangleToScreen(bar.ClientRectangle) : Rectangle.Empty);
            panel.FormClosed += (s, e) => panel = null;
            panel.Show(host);
        }

        internal static void StartBreak(int kind)
        {
            ClosePopup();
            BreakKind = kind; BreakStart = DateTime.Now; BreakEnd = BreakStart.AddMinutes(Kinds[kind].BreakMin);
            Day.Mark(kind, 1); Changed();
        }
        internal static void EndBreak() { BreakKind = -1; Changed(); }
        internal static void Skip(int kind) { ClosePopup(); if (Day.Due(Mins) == kind) Day.Mark(kind, 2); Changed(); }
        internal static void Later() { ClosePopup(); snooze = DateTime.Now.AddMinutes(10); }
        internal static void FinishDay() { ClosePanel(); BreakKind = -1; Day.Done = true; doneAt = DateTime.Now; Changed(); ShowPopup(3, false); }
        internal static void BackToWork() { Day.Done = false; Changed(); }
        static void Changed() { dirty = true; Save(); if (timer != null) Tick(); }

        public static string Hms(double sec) { int s = (int)sec; return s / 3600 + ":" + (s / 60 % 60).ToString("00") + ":" + (s % 60).ToString("00"); }
        public static string InText(double sec) { int m = Math.Max(1, (int)Math.Ceiling(sec / 60)); return m >= 60 ? m / 60 + "H" + (m % 60 > 0 ? (m % 60).ToString("00") + "M" : "") : m + "M"; }
        public static string Long(int min) { return min < 60 ? min + " minutes" : min % 60 == 0 ? (min == 60 ? "One hour" : min / 60 + " hours") : min / 60 + "h " + min % 60 + "m"; }

        /// <summary>Patients and X-rays since this morning (read off the window's thread: KP's database can be slow).</summary>
        internal static void Count(Control asker, Action<int, int> done)
        {
            var from = WorkDay.DayOf(DateTime.Now).AddHours(4);
            Task.Run(() =>
            {
                try
                {
                    var l = Store.AllImages().Where(x => !x.Hidden && x.TakenAt >= from).ToList();
                    int pats = l.Where(x => !string.IsNullOrEmpty(x.PatientId)).Select(x => x.PatientId).Distinct().Count();
                    if (!asker.IsDisposed && asker.IsHandleCreated) asker.BeginInvoke((Action)(() => { if (!asker.IsDisposed) done(pats, l.Count); }));
                }
                catch (Exception ex) { Log.Write("Hataba's clock numbers", ex); }
            });
        }
        internal static string Plural(int n, string what) { return n + " " + what + (n == 1 ? "" : "s"); }

        /// <summary>Build check: ElhattabXRay.exe --selftest-clock folder (breaks, rounds, days, streak; saves pictures of every screen).</summary>
        public static int SelfTest(string folder)
        {
            var log = new List<string>(); int fails = 0;
            Action<bool, string> ok = (c, what) => { log.Add((c ? "ok   " : "FAIL ") + what); if (!c) fails++; };
            try
            {
                Directory.CreateDirectory(folder);
                var m = new[] { 30, 60, 120 }; var d = new WorkDay(); var t = new DateTime(2026, 12, 21, 18, 0, 0);
                ok(d.Roll(t) && !d.Roll(t.AddHours(8)), "2 AM still belongs to the evening's clinic");
                d.Add(1799); ok(d.Due(m) == -1 && d.Next(m) == 0 && d.Streak == 0, "29:59: nothing due");
                d.Add(1); ok(d.Due(m) == 0 && d.Streak == 1, "30 min: stand up, streak 1");
                d.Mark(0, 1); ok(d.Due(m) == -1 && d.Next(m) == 1, "taken: tea is next");
                d.Add(5400); ok(d.Due(m) == 2, "2 h: coffee is due, not tea");
                d.Mark(2, 1); ok(d.Pos == 0 && d.Taken.Sum() == 0 && d.Worked == 7200 && d.Next(m) == 0, "after coffee: new round, the day's clock goes on");
                d.Add(1800); d.Mark(0, 2); ok(d.Due(m) == -1 && d.Taken[0] == 2, "skipped: not asked again this round");
                ok(d.Roll(t.AddDays(2)) && d.Worked == 0 && d.Streak == 1, "new day from zero, streak kept");
                d.Add(1800); ok(d.Streak == 2, "one day off keeps the streak");
                d.Roll(t.AddDays(6)); d.Add(1800); ok(d.Streak == 1, "four days off: streak starts again");
                var js = new JavaScriptSerializer(); var back = js.Deserialize<WorkDay>(js.Serialize(d)); ok(back.Worked == d.Worked && back.Taken.Length == 3 && back.Day == d.Day, "saved and read back");
                ok(Hms(4898) == "1:21:38" && InText(2280) == "38M" && InText(5940) == "1H39M" && InText(7200) == "2H" && InText(5) == "1M", "clock texts");

                // pictures of every screen
                Day = new WorkDay { Day = "x", Worked = 4898, Taken = new[] { 1, 1, 0 }, Streak = 4 };
                foreach (State st in Enum.GetValues(typeof(State)))
                {
                    if (st == State.Off) continue;
                    Now = st; BreakKind = st == State.Break ? 1 : -1; BreakStart = DateTime.Now.AddMinutes(-4); BreakEnd = DateTime.Now.AddMinutes(6);
                    using (var b = new ClockBar { Size = new Size(335, 83) }) Shot(b, Path.Combine(folder, "bar-" + st + ".png"));
                }
                Now = State.Working; BreakKind = -1;
                using (var b = new ClockBar { Size = new Size(240, 40) }) Shot(b, Path.Combine(folder, "bar-small.png"));
                using (var p = new TodayPanel(null, Rectangle.Empty)) { p.SetCounts(9, 14); Shot(p, Path.Combine(folder, "today.png")); }
                for (int i = 0; i < 4; i++) using (var p = new BreakPopup(i, i == 1, null)) { p.SetCounts(9, 14); Shot(p, Path.Combine(folder, "popup-" + i + ".png")); }
                using (var f = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(0, 0, 900, 600) })
                {
                    f.Show();
                    using (var b = new HatabaBuddy(f, "main", () => f.ClientRectangle))
                    {
                        b.NoteShot("findings", "I see a darker area at the tip of the root. Please check it, doctor.", HatabaMood.Alert, Path.Combine(folder, "note-look.png"));
                        b.NoteShot("autofix", "I turned it upside down so it reads the right way. Ctrl+Z puts it back.", HatabaMood.Think, Path.Combine(folder, "note-turn.png"));
                    }
                }
                ok(Directory.GetFiles(folder, "*.png").Length >= 14, "every screen drew");
            }
            catch (Exception ex) { log.Add("FAIL " + ex); fails++; }
            try { File.WriteAllLines(Path.Combine(folder, "report.txt"), log); } catch { }
            return fails == 0 ? 0 : 1;
        }
        static void Shot(Control c, string path)
        {
            c.CreateControl(); var h = c.Handle;
            using (var b = new Bitmap(c.Width, c.Height)) { c.DrawToBitmap(b, new Rectangle(0, 0, c.Width, c.Height)); b.Save(path); }
        }
    }

    /// <summary>The retro look shared by Hataba's clock, popups and notes: pixel letters, thick boxes, square buttons.</summary>
    public static class Retro
    {
        public static readonly Color Ink = Color.FromArgb(38, 30, 28), Paper = Color.FromArgb(255, 250, 240), Gold = Color.FromArgb(243, 227, 168),
            GoldDark = Color.FromArgb(220, 194, 116), Grey = Color.FromArgb(205, 195, 182), Go = Color.FromArgb(65, 171, 82), Green = Color.FromArgb(51, 96, 66), Dim = Color.FromArgb(107, 95, 88);

        // 5 x 7 pixel letters, one byte per row; narrow ones give their width
        static readonly Dictionary<char, byte[]> glyphs = Read(
            "A0E11111F111111 B1E11111E11111E C0E11101010110E D1E11111111111E E1F10101E10101F F1F10101E101010 G0E11101711110E H1111111F111111 I07020202020207 " +
            "J0101010111110E K11121418141211 L1010101010101F M111B1515111111 N11191513111111 O0E11111111110E P1E11111E101010 Q0E11111115120D R1E11111E141211 " +
            "S0F10100E01011E T1F040404040404 U1111111111110E V11111111110A04 W111111151515" + "0A X11110A040A1111 Y11110A04040404 Z1F01020408101F " +
            "00E11131519110E 1040C040404040E 20E11010608101F 31E01010E01011E 402060A121F0202 51F101E0101110E 60E10101E11110E 71F010204040404 80E11110E11110E 90E11110F01010E " +
            ":00010100010100 !01010101010001 ?0E110106040004 .00000000000001 -00000007000000 '01010000000000");
        static Dictionary<char, byte[]> Read(string s)
        {
            var d = new Dictionary<char, byte[]>();
            foreach (var w in s.Split(' ')) d[w[0]] = Enumerable.Range(0, 7).Select(i => Convert.ToByte(w.Substring(1 + i * 2, 2), 16)).ToArray();
            return d;
        }
        static int W(char c) { return c == ' ' ? 3 : c == 'I' || c == '-' ? 3 : c == ':' || c == '!' || c == '.' || c == '\'' ? 1 : 5; }
        public static int Width(string s, int px) { return Math.Max(0, s.Sum(c => W(c) + 1) - 1) * px; }

        /// <summary>Pixel letters (capitals, digits and : ! ? . - '), with an optional hard shadow.</summary>
        public static void Text(Graphics g, string s, int x, int y, int px, Color c, Color? shadow = null)
        {
            if (shadow.HasValue) Text(g, s, x + Math.Max(1, px * 3 / 4), y + Math.Max(1, px * 3 / 4), px, shadow.Value);
            using (var b = new SolidBrush(c))
                foreach (char ch in s.ToUpperInvariant())
                {
                    byte[] rows; int w = W(ch);
                    if (glyphs.TryGetValue(ch, out rows))
                        for (int r = 0; r < 7; r++) for (int i = 0; i < w; i++) if ((rows[r] >> (w - 1 - i) & 1) != 0) g.FillRectangle(b, x + i * px, y + r * px, px, px);
                    x += (w + 1) * px;
                }
        }
        public static void Fill(Graphics g, Color c, Rectangle r) { using (var b = new SolidBrush(c)) g.FillRectangle(b, r); }

        public static void Button(Graphics g, Rectangle r, string text, Font f, Color back, Color fore, int bd)
        {
            var sh = r; sh.Offset(Math.Max(1, bd * 2 / 3), bd); Fill(g, Ink, sh); Fill(g, Ink, r); r.Inflate(-bd, -bd); Fill(g, back, r);
            TextRenderer.DrawText(g, text, f, r, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
        public static void Progress(Graphics g, Rectangle r, double part, Color c, Color empty, int bd)
        {
            Fill(g, Ink, r); r.Inflate(-bd, -bd); Fill(g, empty, r);
            Fill(g, c, new Rectangle(r.X, r.Y, (int)(r.Width * Math.Max(0, Math.Min(1, part))), r.Height));
        }
        /// <summary>Sun rays behind the picture of a popup.</summary>
        public static void Rays(Graphics g, Rectangle r, Color c)
        {
            var st = g.Save(); g.SetClip(r); g.SmoothingMode = SmoothingMode.None;
            float d = r.Width + r.Height; var box = new RectangleF(r.X + r.Width / 2f - d, r.Y + r.Height / 2f - d, 2 * d, 2 * d);
            using (var b = new SolidBrush(Theme.Mix(Paper, c, 0.16))) for (int i = 0; i < 14; i += 2) g.FillPie(b, box.X, box.Y, box.Width, box.Height, i * 360f / 14 + 6, 360f / 14);
            g.Restore(st);
        }

        static readonly Dictionary<char, Color> pal = new Dictionary<char, Color>
        {
            { 'K', Ink }, { 'W', Color.FromArgb(255, 252, 240) }, { 'C', Color.FromArgb(226, 211, 174) }, { 'n', Color.FromArgb(90, 52, 32) }, { 'm', Color.FromArgb(140, 90, 50) }, { 's', Color.FromArgb(201, 192, 180) },
            { 'N', Green }, { 'G', Color.FromArgb(214, 176, 72) }, { 'a', Color.FromArgb(181, 56, 28) }, { 'b', Color.FromArgb(217, 85, 42) }, { 'c', Color.FromArgb(140, 36, 19) }, { 'w', Color.FromArgb(238, 247, 248) },
            { 'h', Color.White }, { 'e', Color.FromArgb(233, 228, 216) }, { 'g', Color.FromArgb(63, 154, 76) },
        };
        static readonly string[] tea =
        {
            "......s....s........", "....s....s..........", ".....s....s....gg...", "....s....s....gggg..", "...KKKKKKKKKKKKgg...", "...KwhwwwwwwwwKg....", "...KwhwwwwwwwwK.....", "...KbbbbbbbbbbK.....",
            "...KahbaaaaaacK.....", "...KahbaaaaaacK.....", "....KhbaaaaacK......", "....KhbaaaaacK......", "....KhbaaaaacK......", "...KahbaaaaaacK.....", "...KahbaaaaaacK.....", "...KahbaaaaaacK.....",
            "....KabaaaaccK......", ".....KKKKKKKK.......", "..KKKKKKKKKKKKKK....", ".KGGGeeeeeeeeGGGK...", "..KKKKKKKKKKKKKK....",
        };
        static readonly string[] coffee =
        {
            "......s....s........", ".......s....s.......", "......s....s........", "....................", "..KKKKKKKKKKKK......", ".KnnmmmmmnnnnnK.....", ".KWnnnnnnnnnnCKKKK..", ".KWWWWWWWWWWCCKWWWK.",
            ".KGNGNGNGNGNGCKKKWK.", ".KNGNGNGNGNGNCK.KWK.", ".KWWWWWWWWWWCCKKKWK.", "..KWWWWWWWWCCKWWWK..", "...KWWWWWWCCKKKKK...", "....KKKKKKKK........", "KKKKKKKKKKKKKKKK....", "KWWGGGGGGGGGGCCK....", ".KKKKKKKKKKKKKK.....",
        };

        /// <summary>The picture of a break (0 stand up, 1 tea, 2 coffee, 3 done), as big as fits in whole pixels; grey when it's still to come.</summary>
        public static void Picture(Graphics g, int kind, Rectangle r, bool grey = false)
        {
            if (kind == 0 || kind == 3)
            {
                using (var bmp = new Bitmap(HatabaArt.CW, HatabaArt.CH))
                {
                    using (var q = Graphics.FromImage(bmp)) HatabaArt.Draw(q, new RectangleF(0, 0, bmp.Width, bmp.Height), kind == 0 ? HatabaMood.Happy : HatabaMood.Party, false, PointF.Empty, 0, 0, false, new[] { kind == 0 ? "arms" : "crowned" });
                    Blow(g, bmp, r, grey);
                }
                return;
            }
            var art = kind == 1 ? tea : coffee;
            using (var bmp = new Bitmap(20, art.Length))
            {
                for (int y = 0; y < art.Length; y++) for (int x = 0; x < 20; x++) { Color c; if (pal.TryGetValue(art[y][x], out c)) bmp.SetPixel(x, y, c); }
                Blow(g, bmp, r, grey);
            }
        }
        static void Blow(Graphics g, Bitmap b, Rectangle r, bool grey)
        {
            if (grey)
                for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) { var c = b.GetPixel(x, y); if (c.A == 0) continue; int l = 80 + (int)(0.62 * (0.3 * c.R + 0.59 * c.G + 0.11 * c.B)); b.SetPixel(x, y, Color.FromArgb(c.A, l, l, l)); }
            int px = Math.Max(1, Math.Min(r.Width / b.Width, r.Height / b.Height)), w = b.Width * px, h = b.Height * px;
            var st = g.Save(); g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(b, new Rectangle(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h), new Rectangle(0, 0, b.Width, b.Height), GraphicsUnit.Pixel);
            g.Restore(st);
        }
    }

    /// <summary>The work clock's bar in the main window's header (a small one-line bar when there's little room).</summary>
    public class ClockBar : Control
    {
        string shown = "";
        /// <summary>Set by the window: finds the bar's place, or hides it when there is no room.</summary>
        public Action Fit;
        public ClockBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(335, 83); Cursor = Cursors.Hand; TabStop = false;
        }
        public void Refit() { var f = Fit; if (f != null) f(); }
        public void Update_() { string n = Sig(); if (n == shown || !Visible) return; shown = n; Invalidate(); }
        static string Sig() { Color c; double p; return WorkClock.Now + "|" + Clock() + "|" + Line(out p, out c); }
        static string Clock() { return WorkClock.Now == WorkClock.State.Break ? WorkClock.Hms((DateTime.Now - WorkClock.BreakStart).TotalSeconds) : WorkClock.Hms(WorkClock.Day.Worked); }

        /// <summary>The words under the clock, how full the line is and its colour.</summary>
        static string Line(out double part, out Color c)
        {
            var d = WorkClock.Day; var m = WorkClock.Mins; int due = d.Due(m), next = d.Next(m); var grey = Color.FromArgb(140, 130, 120);
            int k = due >= 0 ? due : next;
            part = k < 0 ? 1 : d.Pos / (m[k] * 60.0); c = k < 0 ? Retro.Green : WorkClock.Kinds[k].Color;
            switch (WorkClock.Now)
            {
                case WorkClock.State.Break: part = (DateTime.Now - WorkClock.BreakStart).TotalSeconds / Math.Max(1, (WorkClock.BreakEnd - WorkClock.BreakStart).TotalSeconds); c = WorkClock.Kinds[WorkClock.BreakKind].Color; return "ON A BREAK";
                case WorkClock.State.Ready: return due >= 0 ? WorkClock.Kinds[due].Ready : "";
                case WorkClock.State.Xray: c = Color.FromArgb(120, 200, 220); return "X-RAY...";
                case WorkClock.State.Quiet: c = grey; return "QUIET";
                case WorkClock.State.Paused: c = grey; return "PAUSED";
                case WorkClock.State.Done: part = 1; c = WorkClock.Kinds[3].Color; return "CLINIC DONE";
                default: return next < 0 ? "" : WorkClock.Kinds[next].Soon + " IN " + WorkClock.InText(m[next] * 60 - d.Pos);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Back); g.SmoothingMode = SmoothingMode.None;
            double part; Color c; string line = Line(out part, out c);
            bool small = Width > Height * 5;       // 240 x 40, against 335 x 83
            float k = small ? Height / 40f : Height / 83f; Func<double, int> P = v => (int)Math.Round(v * k);
            int sh = P(small ? 3 : 5), bd = Math.Max(1, P(small ? 3 : 4)), bw = Width - sh, bh = Height - sh;
            Retro.Fill(g, Retro.Ink, new Rectangle(sh, sh, bw, bh)); Retro.Fill(g, Retro.Ink, new Rectangle(0, 0, bw, bh)); Retro.Fill(g, Retro.Paper, new Rectangle(bd, bd, bw - 2 * bd, bh - 2 * bd));
            var st = WorkClock.Now;
            Color dot = st == WorkClock.State.Ready ? Color.FromArgb(255, 214, 60) : st == WorkClock.State.Break ? WorkClock.Kinds[1].Color : st == WorkClock.State.Xray ? c : st == WorkClock.State.Quiet || st == WorkClock.State.Paused ? c : st == WorkClock.State.Done ? c : Retro.Go;
            if (small)
            {
                int px = Math.Max(1, P(2)), y = (bh - 7 * px) / 2; string ck = Clock();
                Retro.Fill(g, dot, new Rectangle(P(10), (bh - P(9)) / 2, P(9), P(9)));
                Retro.Text(g, ck, P(26), y, px, Retro.Ink, Retro.GoldDark);
                int x = P(26) + Retro.Width(ck, px) + P(12), p1 = Math.Max(1, px - 1);
                if (x + Retro.Width(line, px) < bw - bd - P(4)) p1 = px;
                Retro.Text(g, line, x, (bh - 7 * p1) / 2, p1, Retro.Dim);
                return;
            }
            var tile = new Rectangle(P(14), P(12), P(54), bh - P(24));
            Retro.Fill(g, Retro.Ink, tile); tile.Inflate(-P(3), -P(3)); Retro.Fill(g, Retro.Green, tile);
            var wear = st == WorkClock.State.Ready ? "cup" : st == WorkClock.State.Break ? "sip" : st == WorkClock.State.Xray ? "film" : st == WorkClock.State.Quiet ? "phones" : st == WorkClock.State.Paused ? "nightcap" : st == WorkClock.State.Done ? "crowned" : null;
            // twice its size and cut to the tile: only his face and body show
            int hz = Math.Max(1, P(2)); var clip = g.Save(); g.SetClip(tile);
            HatabaArt.Draw(g, new RectangleF(tile.X + (tile.Width - HatabaArt.CW * hz) / 2, tile.Y - P(11), HatabaArt.CW * hz, HatabaArt.CH * hz), HatabaMood.Happy, false, PointF.Empty, 0, 0, st == WorkClock.State.Paused, wear == null ? null : new[] { wear }, false, st == WorkClock.State.Break ? "sleepy" : st == WorkClock.State.Xray ? "think" : null);
            g.Restore(clip);
            int left = P(80), right = bw - P(16);
            Retro.Text(g, Clock(), left, P(13), Math.Max(1, P(3)), Retro.Ink, Retro.GoldDark);
            Retro.Text(g, line, left, P(40), Math.Max(1, P(1.8)), Retro.Ink);
            Retro.Progress(g, new Rectangle(left, P(59), right - left, P(12)), part, c, Color.White, Math.Max(1, P(3)));
            var dr = new Rectangle(right - P(14), P(11), P(14), P(14)); Retro.Fill(g, Retro.Ink, dr); dr.Inflate(-P(3), -P(3)); Retro.Fill(g, dot, dr);
        }
    }

    /// <summary>A small retro window that never takes the keyboard: thick border, hard shadow, square buttons.</summary>
    public abstract class RetroForm : Form
    {
        protected readonly Form Host; readonly float k;
        protected readonly Font Mono, MonoSmall, Bold, Ar;
        readonly List<KeyValuePair<Rectangle, Action>> hits = new List<KeyValuePair<Rectangle, Action>>();
        protected int P(double v) { return (int)Math.Round(v * k); }
        protected int BoxW { get { return Width - P(5); } }
        protected int BoxH { get { return Height - P(5); } }
        protected int Bd { get { return P(4); } }

        protected RetroForm(Form host, int w, int h)
        {
            Host = host; k = host == null ? 1f : host.DeviceDpi / 96f;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            BackColor = Retro.Ink; DoubleBuffered = true; Text = "Hataba";
            Mono = new Font("Consolas", P(16), FontStyle.Bold, GraphicsUnit.Pixel); Bold = new Font("Consolas", P(15), FontStyle.Bold, GraphicsUnit.Pixel);
            MonoSmall = new Font("Consolas", P(13), FontStyle.Regular, GraphicsUnit.Pixel); Ar = new Font("Segoe UI", P(18), FontStyle.Regular, GraphicsUnit.Pixel);
            Size = new Size(P(w) + P(5), P(h) + P(5));
            var r = new Region(new Rectangle(0, 0, BoxW, BoxH)); r.Union(new Rectangle(P(5), P(5), BoxW, BoxH)); Region = r;
            MouseMove += (s, e) => Cursor = hits.Any(x => x.Key.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
            MouseClick += (s, e) => { foreach (var x in hits.ToList()) if (x.Key.Contains(e.Location)) { x.Value(); return; } };
        }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000; return cp; } }   // tool window, never active
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override void Dispose(bool disposing) { if (disposing) { Mono.Dispose(); MonoSmall.Dispose(); Bold.Dispose(); Ar.Dispose(); } base.Dispose(disposing); }

        protected void PlaceIn(Point p)
        {
            var a = Screen.FromControl(Host).WorkingArea;
            Location = new Point(Math.Max(a.Left, Math.Min(a.Right - Width, p.X)), Math.Max(a.Top, Math.Min(a.Bottom - Height, p.Y)));
        }
        protected void Hit(Rectangle r, Action a) { hits.Add(new KeyValuePair<Rectangle, Action>(r, a)); }
        protected void Btn(Graphics g, Rectangle r, string text, bool go, Action a) { Retro.Button(g, r, text, Bold, go ? Retro.Go : Retro.Grey, go ? Color.White : Retro.Ink, P(3)); Hit(r, a); }
        protected void CloseBox(Graphics g, Action a)
        {
            var x = new Rectangle(BoxW - P(44), P(16), P(28), P(28)); Retro.Fill(g, Retro.Ink, x);
            for (int i = 0; i < 5; i++) { Retro.Fill(g, Color.White, new Rectangle(x.X + P(9) + i * P(2), x.Y + P(9) + i * P(2), P(2), P(2))); Retro.Fill(g, Color.White, new Rectangle(x.X + P(17) - i * P(2), x.Y + P(9) + i * P(2), P(2), P(2))); }
            x.Inflate(P(6), P(6)); Hit(x, a);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.None; hits.Clear();
            g.Clear(Retro.Ink); Retro.Fill(g, Retro.Paper, new Rectangle(Bd, Bd, BoxW - 2 * Bd, BoxH - 2 * Bd));
            Draw(g);
        }
        protected abstract void Draw(Graphics g);
    }

    /// <summary>A break popup: its name, a pixel picture, one line in English and in Arabic, and Nice / In 10 min.</summary>
    public class BreakPopup : RetroForm
    {
        readonly int kind; public readonly bool Peek; int patients = -1, xrays;
        public BreakPopup(int kind, bool peek, Form host) : base(host, 400, 512)
        {
            this.kind = kind; Peek = peek;
            if (host == null) return;
            PlaceIn(new Point(host.Left + (host.Width - Width) / 2, host.Top + (host.Height - Height) / 2));
            if (kind == 3) Shown += (s, e) => WorkClock.Count(this, SetCounts);
        }
        public void SetCounts(int p, int x) { patients = p; xrays = x; Invalidate(); }

        protected override void Draw(Graphics g)
        {
            var w = WorkClock.Kinds[kind]; int px = P(4), mid = BoxW / 2;
            Retro.Fill(g, w.Color, new Rectangle(Bd, Bd, BoxW - 2 * Bd, P(58))); Retro.Fill(g, Retro.Ink, new Rectangle(0, P(62), BoxW, Bd));
            Retro.Text(g, w.Title, Math.Max(P(16), Math.Min(mid - Retro.Width(w.Title, px) / 2, BoxW - P(54) - Retro.Width(w.Title, px))), P(19), px, Color.White, Theme.Mix(w.Color, Color.Black, 0.4));
            var pic = new Rectangle(Bd, P(66), BoxW - 2 * Bd, P(276)); Retro.Rays(g, pic, w.Color);
            pic.Inflate(-P(20), -P(8)); Retro.Picture(g, kind, pic);
            string first = kind < 3 ? WorkClock.Long(WorkClock.Mins[kind]) : patients < 0 ? "Work time " + WorkClock.Hms(WorkClock.Day.Worked) : WorkClock.Plural(patients, "patient") + ", " + WorkClock.Plural(xrays, "X-ray");
            TextRenderer.DrawText(g, string.Format(w.English, first), Mono, new Rectangle(P(12), P(350), BoxW - P(24), P(46)), Retro.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, w.Arabic, Ar, new Rectangle(P(12), P(396), BoxW - P(24), P(32)), Retro.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding);
            int y = P(442), h = P(44);
            if (Peek) Btn(g, new Rectangle(mid - P(60), y, P(120), h), "OK", true, Close);
            else if (kind == 3) Btn(g, new Rectangle(mid - P(80), y, P(160), h), "GOOD NIGHT", true, Close);
            else
            {
                Btn(g, new Rectangle(mid - P(118), y, P(104), h), "NICE", true, () => WorkClock.StartBreak(kind));
                Btn(g, new Rectangle(mid, y, P(118), h), "IN 10 MIN", false, WorkClock.Later);
            }
            CloseBox(g, () => { if (Peek || kind == 3) Close(); else WorkClock.Skip(kind); });
        }
    }

    /// <summary>Today: the day's clock, patients and X-rays, and the breaks taken and still to come.</summary>
    public class TodayPanel : RetroForm
    {
        string counts = "Counting today's X-rays…", shown = "";
        public TodayPanel(Form host, Rectangle under) : base(host, 480, 500)
        {
            if (host == null) return;
            PlaceIn(under.IsEmpty ? new Point(host.Left + (host.Width - Width) / 2, host.Top + P(110)) : new Point(under.Left, under.Bottom + P(10)));
            Shown += (s, e) => WorkClock.Count(this, SetCounts);
        }
        public void SetCounts(int p, int x)
        {
            int n = WorkClock.Day.Streak;
            counts = WorkClock.Plural(p, "patient") + " · " + WorkClock.Plural(x, "X-ray") + (n > 1 ? " · " + n + " days in a row" : ""); Invalidate();
        }
        public void Update_() { string n = WorkClock.Now + WorkClock.Hms(WorkClock.Day.Worked) + string.Join("", WorkClock.Day.Taken) + WorkClock.BreakKind; if (n != shown) { shown = n; Invalidate(); } }

        protected override void Draw(Graphics g)
        {
            var d = WorkClock.Day; var m = WorkClock.Mins; int due = d.Due(m);
            Retro.Fill(g, Retro.Gold, new Rectangle(Bd, Bd, BoxW - 2 * Bd, P(128))); Retro.Fill(g, Retro.Ink, new Rectangle(0, P(132), BoxW, Bd));
            Retro.Text(g, "TODAY", P(24), P(22), P(2), Retro.Ink);
            Retro.Text(g, WorkClock.Hms(d.Worked), P(24), P(46), P(6), Retro.Ink, Retro.GoldDark);
            TextRenderer.DrawText(g, counts, Bold, new Rectangle(P(22), P(102), BoxW - P(44), P(24)), Retro.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            CloseBox(g, Close);
            for (int i = 0; i < 4; i++)
            {
                int y = P(136 + i * 90); var kd = WorkClock.Kinds[i]; int kind = i;
                bool resting = WorkClock.BreakKind == i, taken = i < 3 ? d.Taken[i] != 0 : d.Done;
                Retro.Picture(g, i, new Rectangle(P(14), y + P(10), P(70), P(72)), !taken && !resting && due != i);
                TextRenderer.DrawText(g, kd.Title, Mono, new Point(P(92), y + P(i < 3 ? 14 : 22)), Retro.Ink, TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, i < 3 ? "AT " + (m[i] < 60 ? m[i] + " MIN" : m[i] % 60 == 0 ? m[i] / 60 + (m[i] == 60 ? " HOUR" : " HOURS") : WorkClock.InText(m[i] * 60)) + " · " + kd.BreakMin + " MIN BREAK" : "PRESS DONE WHEN YOU FINISH", MonoSmall, new Point(P(92), y + P(i < 3 ? 34 : 44)), Retro.Dim, TextFormatFlags.NoPadding);
                if (i < 3) Retro.Progress(g, new Rectangle(P(92), y + P(56), P(268), P(14)), taken || resting ? 1 : d.Pos / (m[i] * 60.0), kd.Color, Retro.Ink, P(3));
                var b = new Rectangle(BoxW - P(94), y + P(18), P(74), P(34));
                if (resting) Btn(g, b, "END", false, WorkClock.EndBreak);
                else if (i == 3) { b.Y = y + P(26); if (d.Done) Btn(g, b, "BACK", false, WorkClock.BackToWork); else Btn(g, b, "DONE", true, WorkClock.FinishDay); }
                else if (taken) TextRenderer.DrawText(g, d.Taken[i] == 1 ? "✓ TAKEN" : "SKIPPED", Bold, new Rectangle(BoxW - P(104), y + P(28), P(88), P(24)), d.Taken[i] == 1 ? Color.FromArgb(44, 125, 58) : Retro.Dim, TextFormatFlags.Right | TextFormatFlags.NoPadding);
                else if (due >= i) Btn(g, b, "GO", true, () => WorkClock.StartBreak(kind));
                else
                {
                    Btn(g, b, "PEEK", false, () => WorkClock.ShowPopup(kind, true));
                    TextRenderer.DrawText(g, "IN " + WorkClock.InText(m[i] * 60 - d.Pos), MonoSmall, new Rectangle(BoxW - P(110), y + P(60), P(92), P(20)), Retro.Dim, TextFormatFlags.Right | TextFormatFlags.NoPadding);
                }
                if (i < 3) for (int x = Bd; x < BoxW - Bd; x += P(10)) Retro.Fill(g, Color.FromArgb(216, 207, 186), new Rectangle(x, y + P(88), Math.Min(P(6), BoxW - Bd - x), P(2)));
            }
        }
    }
}
