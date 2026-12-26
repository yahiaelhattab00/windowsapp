using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ElhattabXRay
{
    public enum HatabaMood { Idle, Happy, Think, Alert, Wave, Sweat, Party, Shock, Love }

    /// <summary>Hataba (حطبة): the AI assistant as a little tooth with loupes. He stands in the corner of the main window
    /// and of the viewer, reads every X-ray with the doctor and tells him what he sees. One switch turns him (and the
    /// assistant) on or off: his right-click menu, Ctrl+J anywhere, J in the viewer, or Settings.</summary>
    public static class Hataba
    {
        public const string Name = "Hataba", Arabic = "حطبة";
        static readonly List<HatabaBuddy> buddies = new List<HatabaBuddy>();
        static Form front;
        public static event Action Switched;

        public static Action OpenTeaching, OpenTurning;
        /// <summary>Opens the app's Settings at Hataba's card (set by the main window).</summary>
        public static Action OpenSettings;
        public static bool On { get { var s = Settings.Current; return s != null && s.AssistantOn && !SafeStart.On; } }

        public static void Set(bool on)
        {
            var s = Settings.Current; if (s == null || s.AssistantOn == on) return;
            s.AssistantOn = on; s.Save();
            foreach (var b in buddies.ToList()) b.UpdateShown();
            if (on) Say(Talks ? Pick("I'm back! I'll read your X-rays with you.", "Hataba here — ready when you are.", "Back at work, doctor!") : "I'm back. I'll stay quiet — click me when you want me.", HatabaMood.Wave, 6);
            var c = Switched; if (c != null) c();
        }
        public static void Toggle() { Set(!On); }

        /// <summary>His look changed: redraw him everywhere.</summary>
        public static void Restyle() { foreach (var b in buddies.ToList()) b.UpdateShown(); var c = Switched; if (c != null) c(); }

        /// <summary>Puts Hataba in the corner of a window. area: where he may stand, in the window's client pixels.</summary>
        public static HatabaBuddy Attach(Form host, string place, Func<Rectangle> area)
        {
            var b = new HatabaBuddy(host, place, area);
            buddies.Add(b);
            host.Activated += (s, e) => { front = host; foreach (var x in buddies.ToList()) x.UpdateShown(); };
            host.FormClosed += (s, e) => { buddies.Remove(b); if (front == host) front = null; b.Dispose(); foreach (var x in buddies.ToList()) x.UpdateShown(); };
            if (front == null) front = host;
            return b;
        }

        internal static bool IsFront(Form host)
        {
            if (front == null || front.IsDisposed || !front.Visible || front.WindowState == FormWindowState.Minimized) return true;
            return front == host;
        }

        /// <summary>Hataba says something (in the window the doctor is using).
        /// kind: null when the doctor asked (always said); otherwise what sort of note it is ("findings", "newxray"…), which
        /// decides whether he says it now, keeps it for when you click him (a gold dot on him), or keeps it to himself.</summary>
        public static void Say(string text, HatabaMood mood = HatabaMood.Idle, int seconds = 8, Form only = null, string kind = null)
        {
            if (!On || string.IsNullOrEmpty(text)) return;
            // called from helper threads too (study, training, the brain timer): the bubble is a window, so it is shown on the window's thread
            if (OnUiThread(() => Say(text, mood, seconds, only, kind))) return;
            string how = Decide(kind);
            if (how == "drop") return;
            foreach (var b in buddies.ToList())
            {
                if (only != null && b.Host != only) continue;
                if (how == "wait") { if (only != null || IsFront(b.Host)) b.Wait(text, mood, kind); continue; }
                if (only == null && !IsFront(b.Host)) { b.Remember(text, mood); continue; }
                b.Speak(text, mood, seconds, kind);
            }
        }

        // ================================================================ quiet by default (2.76)
        /// <summary>True: he chats by himself as before (greetings, comments, weather…). False (the default): he only speaks
        /// when you click or call him, or when something needs you.</summary>
        public static bool Talks { get { var s = Settings.Current; return s != null && s.HatabaTalks; } }
        public static void SetTalks(bool on)
        {
            var s = Settings.Current; if (s == null) return;
            s.HatabaTalks = on; s.Save();
        }

        /// <summary>The kinds of note he makes by himself, as the doctor would call them (for 👍/👎 and Settings).</summary>
        public static readonly Dictionary<string, string> KindNames = new Dictionary<string, string>
        {
            { "findings", "what he sees on an X-ray" }, { "online", "his online brain's reading" }, { "newxray", "comments on new X-rays" },
            { "unfiled", "X-rays that went to the Inbox" }, { "autofix", "when he turns an X-ray" }, { "turnask", "his turn suggestions" },
            { "study", "study and training news" }, { "quiz", "quiz invitations" }, { "sensor", "the sensor not connected" },
            { "sensorok", "the sensor coming back" }, { "greeting", "hello when the app opens" }, { "thanks", "thank-yous" }, { "chitchat", "chit-chat" },
        };
        /// <summary>When he's quiet: show (it needs you), wait (a gold dot until you click him) or drop.</summary>
        static readonly Dictionary<string, string> quietRule = new Dictionary<string, string>
        {
            { "unfiled", "show" }, { "autofix", "show" }, { "sensor", "show" },
            { "findings", "wait" }, { "online", "wait" }, { "turnask", "wait" }, { "newxray", "wait" }, { "study", "wait" }, { "quiz", "wait" },
            { "sensorok", "drop" }, { "greeting", "drop" }, { "thanks", "drop" }, { "chitchat", "drop" },
        };

        public static int Vote(string kind)
        {
            var s = Settings.Current; int v;
            return kind != null && s != null && s.HatabaVotes != null && s.HatabaVotes.TryGetValue(kind, out v) ? v : 0;
        }
        /// <summary>👍 (+1), 👎 (-1) or forget (0) for one kind of note.</summary>
        public static void SetVote(string kind, int v)
        {
            var s = Settings.Current; if (s == null || string.IsNullOrEmpty(kind)) return;
            if (s.HatabaVotes == null) s.HatabaVotes = new Dictionary<string, int>();
            if (v == 0) s.HatabaVotes.Remove(kind); else s.HatabaVotes[kind] = v;
            s.Save();
        }
        public static string KindName(string kind) { string n; return kind != null && KindNames.TryGetValue(kind, out n) ? n : kind ?? ""; }

        /// <summary>"show", "wait" or "drop" for a note of this kind, right now.</summary>
        public static string Decide(string kind) { return kind == null ? "show" : Decide(kind, Vote(kind), NapAsked, Dnd, Talks); }
        internal static string Decide(string kind, int v, bool napAsked, bool dnd, bool talks)
        {
            if (kind == null) return "show";                       // the doctor asked
            if (v < 0) return "drop";                              // 👎: never again
            string rule; if (!quietRule.TryGetValue(kind, out rule)) rule = "wait";
            if (napAsked) return rule == "drop" ? "drop" : "wait"; // Do Not Disturb: nothing out loud
            if (dnd) return rule;                                  // X-ray being taken: only what needs you now
            if (talks || v > 0) return "show";                     // chatty, or 👍 on this kind
            return rule;
        }

        /// <summary>Build check: ElhattabXRay.exe --selftest-quiet folder (quiet rules, Do Not Disturb, retake count).</summary>
        public static int QuietSelfTest(string folder)
        {
            var log = new List<string>(); int fails = 0;
            Action<bool, string> ok = (c, what) => { log.Add((c ? "ok   " : "FAIL ") + what); if (!c) fails++; };
            try
            {
                System.IO.Directory.CreateDirectory(folder);
                ok(Decide(null, 0, true, true, false) == "show", "asked: always answers, even napping");
                ok(Decide("greeting", 0, false, false, false) == "drop", "quiet: no greeting");
                ok(Decide("chitchat", 0, false, false, false) == "drop", "quiet: no chit-chat");
                ok(Decide("findings", 0, false, false, false) == "wait", "quiet: findings wait as a gold dot");
                ok(Decide("unfiled", 0, false, false, false) == "show", "quiet: Inbox X-ray still shown");
                ok(Decide("autofix", 0, false, true, false) == "show", "X-ray being taken: his turn still shown");
                ok(Decide("newxray", 0, false, true, true) == "wait", "X-ray being taken: comments wait, even when chatty");
                ok(Decide("unfiled", 0, true, true, false) == "wait", "Do Not Disturb: even Inbox waits");
                ok(Decide("greeting", 0, false, false, true) == "show", "talks by himself: greeting shown");
                ok(Decide("findings", 1, false, false, false) == "show", "thumbs up: findings shown while quiet");
                ok(Decide("unfiled", -1, false, false, true) == "drop", "thumbs down: never again, even chatty");
                ok(Decide("somethingnew", 0, false, false, false) == "wait", "unknown kind waits");
                var t0 = new DateTime(2026, 1, 1, 10, 0, 0);
                ok(MainForm.KpLoginIsHere("Clinic 2", "", "clinic 2 ") && MainForm.KpLoginIsHere("Dr", "Dr", "Clinic 2"), "KP X-ray with this PC's login: may go to the open patient");
                ok(!MainForm.KpLoginIsHere("Clinic 3", "", "Clinic 2") && !MainForm.KpLoginIsHere("", "", "") && !MainForm.KpLoginIsHere(null, "", "Clinic 2") && !MainForm.KpLoginIsHere("Clinic 2", "", ""), "KP X-ray with another or no login: never moved to the open patient");
                Func<Keys, bool, bool, string> pad = (k, ext, run) => { Keys f; return Cases.PadKey(k, ext, run, out f) ? f.ToString() : "-"; };
                ok(pad(Keys.NumPad5, false, false) == "F6" && pad(Keys.NumPad4, false, true) == "F7" && pad(Keys.NumPad6, false, true) == "F8", "number pad 5 4 6: start, pause, end");
                ok(pad(Keys.NumPad5, false, true) == "None", "number pad 5 while the timer runs: no lap");
                ok(pad(Keys.Clear, false, false) == "F6" && pad(Keys.Left, false, true) == "F7" && pad(Keys.Right, false, true) == "F8", "number pad with Num Lock off");
                ok(pad(Keys.Left, true, true) == "-" && pad(Keys.Right, true, true) == "-" && pad(Keys.D5, false, false) == "-", "arrow keys and the top row keep their own jobs");
                SensorStatus.Track("nosensor", t0); ok(!SensorStatus.Lost(t0.AddMinutes(5)), "PC without a sensor: he never says it isn't connected");
                foreach (var st in new[] { "ready", "busy", "saving", "captured", "noimage", "ready" }) { SensorStatus.Track(st, t0); ok(!SensorStatus.Lost(t0.AddMinutes(5)), "sensor " + st + ": not lost"); }
                SensorStatus.Track("nosensor", t0); SensorStatus.Track("connecting", t0.AddSeconds(5)); ok(!SensorStatus.Lost(t0.AddSeconds(20)), "a short drop says nothing");
                SensorStatus.Track("nosensor", t0.AddSeconds(25)); ok(SensorStatus.Lost(t0.AddSeconds(31)), "unplugged for 30 s: lost");
                SensorStatus.Track("ready", t0.AddSeconds(40)); ok(!SensorStatus.Lost(t0.AddMinutes(5)), "connected again: not lost");
                SensorStatus.Track("nosensor", t0); SensorStatus.Track("inuse", t0); ok(!SensorStatus.Lost(t0.AddMinutes(5)), "KP Dental has the sensor: not lost");
                Func<int, string, string, string, bool, XImage> X = (min, pat, teeth, series, hidden) => new XImage { PatientId = pat, Taken = t0.AddMinutes(min).ToString("yyyy-MM-dd HH:mm:ss"), Teeth = teeth, SeriesId = series, Hidden = hidden };
                var day = new List<XImage> { X(0, "a", "46", "", false), X(1, "a", "46", "", false), X(2, "a", "36", "", false), X(10, "a", "36", "", false), X(11, "b", "11", "s1", false), X(12, "b", "11", "s1", false), X(20, "c", "", "", true) };
                int r = HatabaCard.Retakes(day);
                using (var f = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(0, 0, 900, 600) })
                {
                    f.Show();
                    using (var b = new HatabaBuddy(f, "main", () => f.ClientRectangle))
                    {
                        b.NoteShot("findings", "I see a darker area at the tip of the root. Please check it, doctor.", HatabaMood.Alert, System.IO.Path.Combine(folder, "note-look.png"));
                        b.NoteShot("autofix", "I turned it upside down so it reads the right way. Ctrl+Z puts it back.", HatabaMood.Think, System.IO.Path.Combine(folder, "note-turn.png"));
                        b.NoteShot(null, "Okay, I'll stay quiet. Click me when you want me; a gold dot means I have a note.", HatabaMood.Happy, System.IO.Path.Combine(folder, "talk.png"));
                        b.NoteShot(null, "تمام يا دكتور!", HatabaMood.Happy, System.IO.Path.Combine(folder, "talk-ar.png"));
                    }
                }
                ok(true, "his notes and talk drew");
                var set = Settings.Current ?? (Settings.Current = new Settings()); int was = set.HatabaSkin;
                try
                {
                    set.HatabaSkin = HatabaSmooth.Index;
                    ok(HatabaArt.SkinNames[HatabaSmooth.Index] == "Smooth" && HatabaSmooth.On, "Smooth style: can be chosen");
                    var gone = HatabaSmooth.Sheet(System.IO.Path.Combine(folder, "smooth.png"), HatabaArt.FaceNames, HatabaArt.ThingNames);
                    ok(gone.Count == 0, "Smooth style: a picture for every outfit, prop and pose" + (gone.Count > 0 ? ", missing " + string.Join(", ", gone) : ""));
                    using (var still = HatabaArt.Still(128, 144)) ok(still.GetPixel(64, 60).A > 200 && still.GetPixel(2, 2).A == 0, "Smooth style: he draws, see-through around him");
                    using (var f = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(0, 0, 900, 600) })
                    {
                        f.Show();
                        using (var b = new HatabaBuddy(f, "main", () => f.ClientRectangle))
                        {
                            b.NoteShot("findings", "I see a darker area at the tip of the root. Please check it, doctor.", HatabaMood.Alert, System.IO.Path.Combine(folder, "smooth-note-look.png"));
                            b.NoteShot("autofix", "I turned it upside down so it reads the right way. Ctrl+Z puts it back.", HatabaMood.Think, System.IO.Path.Combine(folder, "smooth-note-turn.png"));
                            b.NoteShot(null, "تمام يا دكتور!", HatabaMood.Happy, System.IO.Path.Combine(folder, "smooth-talk-ar.png"));
                        }
                    }
                    set.HatabaSkin = 0; ok(!HatabaSmooth.On, "back to the pixel Hataba");
                }
                finally { set.HatabaSkin = was; }
                ok(r == 2, "retakes: same tooth within 3 min + a removed one = 2 (got " + r + ")");
            }
            catch (Exception ex) { log.Add("FAIL " + ex); fails++; }
            try { System.IO.File.WriteAllLines(System.IO.Path.Combine(folder, "report.txt"), log); } catch { }
            return fails == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- Do Not Disturb
        static DateTime napUntil = DateTime.MinValue, busyUntil = DateTime.MinValue;
        /// <summary>He naps and says nothing: you asked (Do Not Disturb), or an X-ray is being taken and hasn't been closed yet.</summary>
        public static bool Dnd { get { var s = Settings.Current; var now = DateTime.Now; return now < napUntil || (s != null && s.HatabaAutoNap && now < busyUntil); } }
        public static bool NapAsked { get { return DateTime.Now < napUntil; } }
        /// <summary>An X-ray is being taken: he naps until it is closed (at most 15 minutes after the last one).</summary>
        public static void PatientInChair() { busyUntil = DateTime.Now.AddMinutes(15); LastXray = DateTime.Now; }
        public static DateTime LastXray = DateTime.MinValue;
        static readonly DateTime started = DateTime.Now;
        /// <summary>A quiet moment for the daily quiz offer: you're at the PC, no X-ray for 45 min, app open 20 min, not offered today.</summary>
        public static bool QuizTime(double idleMinutes)
        {
            var s = Settings.Current; var now = DateTime.Now;
            return s != null && !Dnd && idleMinutes < 2 && now - LastXray > TimeSpan.FromMinutes(45) && now - started > TimeSpan.FromMinutes(20)
                && s.HatabaQuizDay != now.ToString("yyyy-MM-dd") && Vote("quiz") >= 0 && now.Hour >= 9 && now.Hour < 22;
        }
        /// <summary>The new X-ray's window was closed: he wakes (unless you asked for Do Not Disturb).</summary>
        public static void PatientDone() { if (busyUntil > DateTime.Now) busyUntil = DateTime.Now; }
        /// <summary>Do Not Disturb for a while (null: until you wake him).</summary>
        public static void Nap(TimeSpan? howLong) { napUntil = howLong.HasValue ? DateTime.Now + howLong.Value : DateTime.MaxValue; }
        public static void WakeUp() { napUntil = DateTime.MinValue; busyUntil = DateTime.MinValue; }
        public static string DndText
        {
            get
            {
                if (!Dnd) return "";
                if (napUntil == DateTime.MaxValue) return "Do Not Disturb until you wake me";
                if (DateTime.Now < napUntil) return "Do Not Disturb until " + napUntil.ToString(Settings.TimeFormat);
                return "Napping while the X-ray is open";
            }
        }

        public static Action OpenQuiz;

        /// <summary>From a helper thread: hands the work to the window's thread and returns true (the caller stops there).</summary>
        static bool OnUiThread(Action work)
        {
            try
            {
                var first = buddies.ToList().FirstOrDefault(b => b.IsHandleCreated && !b.IsDisposed);
                if (first == null || !first.InvokeRequired) return false;
                first.BeginInvoke(work);
                return true;
            }
            catch { return true; }      // closing: nothing to show
        }

        public static void Mood(HatabaMood mood, Form only = null)
        {
            if (OnUiThread(() => Mood(mood, only))) return;
            foreach (var b in buddies.ToList()) if (only == null || b.Host == only) b.SetMood(mood);
        }

        static readonly Random rnd = new Random();
        public static string Pick(params string[] s) { return s[rnd.Next(s.Length)]; }

        public static string Greeting()
        {
            int h = DateTime.Now.Hour;
            string who = "Dr. " + ((Settings.Current != null ? Settings.Current.DoctorName : "") ?? "").Replace("Dr.", "").Replace("Dr ", "").Trim().Split(' ').FirstOrDefault();
            if (who == "Dr. ") who = "doctor";
            string part = h < 12 ? "Good morning" : h < 17 ? "Good afternoon" : "Good evening";
            return part + ", " + who + "! I'm Hataba (حطبة) — I'll read every X-ray with you. Click me any time.";
        }

        public static readonly string[] Tips =
        {
            "Tip: press D and drag a box on the bone for a D1–D5 estimate.",
            "Tip: K measures a curved canal — click along it, double-click to finish.",
            "Tip: J in the viewer switches me on or off. Ctrl+J works everywhere.",
            "Tip: F9 shows your welcome on the unit's screen; U sends the X-ray there.",
            "Tip: label the teeth (T) — every label teaches me upper/lower and right/left.",
            "Tip: ✓ or ✗ next to what I found teaches me what you think.",
            "Tip: press 1, 2 or 3 in the viewer for Original, Natural or Crisp.",
            "Tip: F1 shows every keyboard shortcut.",
        };
    }

    /// <summary>Draws Hataba as a retro 8-bit sprite (24 × 28 pixels, drawn with big square pixels).</summary>
    public static class HatabaArt
    {
        public const int SW = 24, SH = 28;
        public static readonly string[] SkinNames = { "Classic", "Golden", "Game Boy", "Neon night", "Rosy", "Ice", "Smooth" };
        /// <summary>Colour swaps per style (letters not listed keep the classic colour).</summary>
        static readonly Dictionary<char, Color>[] skins =
        {
            new Dictionary<char, Color>(),
            new Dictionary<char, Color> { { 'W', Color.FromArgb(255, 226, 120) }, { 'C', Color.FromArgb(214, 160, 50) }, { 'N', Color.FromArgb(120, 40, 40) }, { 'G', Color.FromArgb(255, 245, 200) }, { 'H', Color.FromArgb(255, 255, 230) } },
            new Dictionary<char, Color> { { 'K', Color.FromArgb(15, 56, 15) }, { 'E', Color.FromArgb(15, 56, 15) }, { 'W', Color.FromArgb(155, 188, 15) }, { 'C', Color.FromArgb(139, 172, 15) }, { 'H', Color.FromArgb(155, 188, 15) },
                                          { 'G', Color.FromArgb(48, 98, 48) }, { 'N', Color.FromArgb(48, 98, 48) }, { 'L', Color.FromArgb(139, 172, 15) }, { 'P', Color.FromArgb(139, 172, 15) }, { 'M', Color.FromArgb(48, 98, 48) } },
            new Dictionary<char, Color> { { 'K', Color.FromArgb(255, 60, 200) }, { 'W', Color.FromArgb(30, 24, 60) }, { 'C', Color.FromArgb(50, 30, 90) }, { 'E', Color.FromArgb(0, 255, 230) }, { 'H', Color.FromArgb(255, 255, 255) },
                                          { 'N', Color.FromArgb(120, 40, 220) }, { 'G', Color.FromArgb(0, 255, 230) }, { 'L', Color.FromArgb(255, 240, 80) }, { 'P', Color.FromArgb(255, 60, 200) }, { 'M', Color.FromArgb(0, 255, 230) } },
            new Dictionary<char, Color> { { 'W', Color.FromArgb(255, 228, 236) }, { 'C', Color.FromArgb(240, 180, 200) }, { 'N', Color.FromArgb(200, 70, 130) }, { 'G', Color.FromArgb(255, 200, 90) }, { 'P', Color.FromArgb(240, 100, 140) } },
            new Dictionary<char, Color> { { 'W', Color.FromArgb(230, 246, 255) }, { 'C', Color.FromArgb(160, 205, 235) }, { 'N', Color.FromArgb(40, 90, 160) }, { 'G', Color.FromArgb(200, 230, 255) }, { 'K', Color.FromArgb(20, 40, 80) }, { 'E', Color.FromArgb(20, 40, 80) } },
            new Dictionary<char, Color>(),      // Smooth: drawn by HatabaSmooth
        };
        public static int Skin { get { var s = Settings.Current; return s == null ? 0 : Math.Max(0, Math.Min(skins.Length - 1, s.HatabaSkin)); } }
        static readonly Dictionary<char, Color> pal = new Dictionary<char, Color>
        {
            { 'K', Color.FromArgb(38, 30, 28) }, { 'W', Color.FromArgb(255, 252, 240) }, { 'C', Color.FromArgb(236, 224, 192) },
            { 'G', Color.FromArgb(214, 176, 72) }, { 'N', Color.FromArgb(51, 96, 66) }, { 'L', Color.FromArgb(120, 200, 220) },
            { 'P', Color.FromArgb(244, 150, 150) }, { 'E', Color.FromArgb(38, 30, 28) }, { 'H', Color.White },
            { 'M', Color.FromArgb(200, 60, 70) }, { 'S', Color.FromArgb(70, 0, 0, 0) }, { 'g', Color.FromArgb(150, 200, 110) },
        };
        static readonly Dictionary<string, string[]> frames = new Dictionary<string, string[]>
        {
            { "idle", new[] {
                "........................",
                "......KKKK....KKKK......",
                ".....KWWWWK..KWWWWK.....",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWHWEEWWWWWWWWEEWWWK..",
                "..KWWWEEWWWWWWWWEEWWWK..",
                "..KWWPPWWWWWWWWWWPPWWK..",
                "..KWWWWWWKWWWWKWWWWWCK..",
                "...KWWWWWWKKKKWWWWWCK...",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "blink", new[] {
                "........................",
                "......KKKK....KKKK......",
                ".....KWWWWK..KWWWWK.....",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWWWEEWWWWWWWWEEWWWK..",
                "..KWWPPWWWWWWWWWWPPWWK..",
                "..KWWWWWWKWWWWKWWWWWCK..",
                "...KWWWWWWKKKKWWWWWCK...",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "happy", new[] {
                "........................",
                "......KKKK....KKKK......",
                ".....KWWWWK..KWWWWK.....",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWHWEEWWWWWWWWEEWWWK..",
                "..KWWEWWEWWWWWWEWWEWWK..",
                "..KWWPPWWWWWWWWWWPPWWK..",
                "..KWWWWWWWKKKKWWWWWWCK..",
                "...KWWWWWWKMMKWWWWWCK...",
                "...KWWWWWWWKKWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "think", new[] {
                ".....................G..",
                "......KKKK....KKKK....G.",
                ".....KWWWWK..KWWWWK....G",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWHWWEEWWWWWWWWEEWWK..",
                "..KWHWWEEWWWWWWWWEEWWK..",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWWPPWWWWWWWWWWPPWWK..",
                "..KWWWWWWWWKKKWWWWWWCK..",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "alert", new[] {
                "......................M.",
                "......KKKK....KKKK....M.",
                ".....KWWWWK..KWWWWK...M.",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK.M.",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWKKWWWWWWWWKKWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWHWEEWWWWWWWWEEWWWK..",
                "..KWWWEEWWWWWWWWEEWWWK..",
                "..KWWPPWWWWWWWWWWPPWWK..",
                "..KWWWWWWWWKKWWWWWWWCK..",
                "...KWWWWWWWMMWWWWWWCK...",
                "...KWWWWWWWKKWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "sleep", new[] {
                "...................NNN..",
                "......KKKK....KKKK..N...",
                ".....KWWWWK..KWWWWKNNN..",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWWWEEWWWWWWWWEEWWWK..",
                "..KWWPPWWWWWWWWWWPPWWK..",
                "..KWWWWWWKWWWWKWWWWWCK..",
                "...KWWWWWWKKKKWWWWWCK...",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "sleepy", new[] {
                "........................",
                "......KKKK....KKKK......",
                ".....KWWWWK..KWWWWK.....",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWHKKKKWWWWWWKKKKWWK..",
                "..KWWWEEWWWWWWWWEEWWWK..",
                "..KWWPPWWWWWWWWWWPPWWK..",
                "..KWWWWWWKWWWWKWWWWWCK..",
                "...KWWWWWWKKKKWWWWWCK...",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "sad", new[] {
                "........................",
                "......KKKK....KKKK......",
                ".....KWWWWK..KWWWWK.....",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWKWWWWWWWWWWWWKWWK..",
                "..KWKWWWWWWWWWWWWWWKWK..",
                "..KWHWEEWWWWWWWWEEWWWK..",
                "..KWWWEEWWWWWWWWEEWWWK..",
                "..KWWPPWWWWWWWWWWLPWWK..",
                "..KWWWWWWWKKKKWWWLWWCK..",
                "...KWWWWWKWWWWKWWWWCK...",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "sick", new[] {
                "........................",
                "......KKKK....KKKK......",
                ".....KWWWWK..KWWWWK.....",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWHEWEWWWWWWWEWEWWWK..",
                "..KWWWEWEWWWWWWWEWEWWK..",
                "..KWWggWWWWWWWWWWggWWK..",
                "..KWWWWWWWKWKWKWWWWWCK..",
                "...KWWWWWKWKWKWWWWWCK...",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "bored", new[] {
                "........................",
                "......KKKK....KKKK......",
                ".....KWWWWK..KWWWWK.....",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWHWKKWWWWWWWWKKWWWK..",
                "..KWWWWEWWWWWWWWWEWWWK..",
                "..KWWPPWWWWWWWWWWPPWWK..",
                "..KWWWWWWWKKKKWWWWWWCK..",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "sweat", new[] {
                "........................",
                "......KKKK....KKKK......",
                ".....KWWWWK..KWWWWK.....",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWL...",
                "..KWWWWWWWWWWWWWWWWLLL..",
                "..KWHWWEEWWWWWWWWEEWLK..",
                "..KWHWWEEWWWWWWWWEEWWK..",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWWPPWWWWWWWWWWPPWWK..",
                "..KWWWWWWWWKKKWWWWWWCK..",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "party", new[] {
                "........................",
                "......KKKK....KKKK....G.",
                ".G...KWWWWK..KWWWWK..G.G",
                "G.GKNNNNNNNNNNNNNNNNK.G.",
                ".G.KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                ".GKWHWEEWWWWWWWWEEWWWK..",
                "..KWWEWWEWWWWWWEWWEWWK..",
                "..KWWPPWWWWWWWWWWPPWWKG.",
                "..KWWWWWWWKKKKWWWWWWCK..",
                "...KWWWWWWKMMKWWWWWCK...",
                "...KWWWWWWWKKWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "shock", new[] {
                "......................M.",
                "......KKKK....KKKK....M.",
                ".....KWWWWK..KWWWWK...M.",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK.M.",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWKKWWWWWWWWKKWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWHWEEWWWWWWWWEEWWWK..",
                "..KWWWEEWWWWWWWWEEWWWK..",
                "..KWWPPWWWWWWWWWWPPWWK..",
                "..KWWWWWWWWKKWWWWWWWCK..",
                "...KWWWWWWKMMKWWWWWCK...",
                "...KWWWWWWWKKWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "love", new[] {
                "........................",
                "......KKKK....KKKK..M.M.",
                ".....KWWWWK..KWWWWKMMMMM",
                "...KNNNNNNNNNNNNNNNNMMM.",
                "...KNKKKKNNNNNNKKKKNKM..",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWHWEEWWWWWWWWEEWWWK..",
                "..KWWEWWEWWWWWWEWWEWWK..",
                "..KWWPPWWWWWWWWWWPPWWK..",
                "..KWWWWWWWKKKKWWWWWWCK..",
                "...KWWWWWWKMMKWWWWWCK...",
                "...KWWWWWWWKKWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "angry", new[] {
                "........................",
                "......KKKK....KKKK......",
                ".....KWWWWK..KWWWWK.....",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWKWWWWWWWWWWWWKWWK..",
                "..KWHWKKWWWWWWWWKKWWWK..",
                "..KWHWEEWWWWWWWWEEWWWK..",
                "..KWWWEEWWWWWWWWEEWWWK..",
                "..KWWMMWWWWWWWWWWMMWWK..",
                "..KWWWWWWWKKKKWWWWWWCK..",
                "...KWWWWWKWWWWKWWWWCK...",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
            { "shy", new[] {
                "........................",
                "......KKKK....KKKK......",
                ".....KWWWWK..KWWWWK.....",
                "...KNNNNNNNNNNNNNNNNK...",
                "...KNKKKKNNNNNNKKKKNK...",
                "...KKGLLGKWWWWKGLLGKK...",
                "...KKGLHGKWWWWKGLHGKK...",
                "...KWKGGKWWWWWWKGGKWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "...KWWWWWWWWWWWWWWWWK...",
                "..KWWWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWHWWWWWWWWWWWWWWWWK..",
                "..KWWWEEWWWWWWWWEEWWWK..",
                "..KWPPPPWWWWWWWWPPPPWK..",
                "..KWWWWWWWWKKWWWWWWWCK..",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KWWWWWWWWWWWWWWWCK...",
                "...KCWWWWWWWWWWWWWCCK...",
                "....KCWWWWWKKWWWWWCK....",
                "....KCWWWWK..KWWWCCK....",
                "....KCWWWWK..KWWWCK.....",
                ".....KCWWK....KWWCK.....",
                ".....KCWWK....KWCK......",
                "......KCK......KCK......",
                ".......K........K.......",
                "........................",
                ".......SSSSSSSSSS......." } },
        };
        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();

        static Bitmap Sprite(string name)
        {
            Bitmap b;
            lock (cache)
            {
                int sk = Skin; string key = name + "#" + sk;
                if (cache.TryGetValue(key, out b)) return b;
                string baseName = name; bool talk = false; int edx = 0, edy = 0;
                int tl = name.IndexOf('~');
                if (tl >= 0)
                {
                    baseName = name.Substring(0, tl);
                    foreach (var part in name.Substring(tl + 1).Split('~'))
                    {
                        if (part == "talk") talk = true;
                        else if (part.StartsWith("eye")) { var xy = part.Substring(3).Split(','); if (xy.Length == 2) { int.TryParse(xy[0], out edx); int.TryParse(xy[1], out edy); } }
                    }
                }
                var rows = frames[baseName];
                if (edx != 0 || edy != 0) rows = ShiftEyes(rows, edx, edy);
                if (talk)
                {
                    // open mouth while he speaks
                    rows = (string[])rows.Clone();
                    string[] mouth = { "WKKKKW", "WKMMKW", "WWKKWW" };
                    for (int i = 0; i < 3; i++) rows[15 + i] = rows[15 + i].Substring(0, 9) + mouth[i] + rows[15 + i].Substring(15);
                }
                b = new Bitmap(SW, SH, PixelFormat.Format32bppArgb);
                for (int y = 0; y < SH; y++)
                    for (int x = 0; x < SW; x++)
                    {
                        Color c; char ch = rows[y][x];
                        if (skins[sk].TryGetValue(ch, out c) || pal.TryGetValue(ch, out c)) b.SetPixel(x, y, c);
                    }
                cache[key] = b;
                return b;
            }
        }

        /// <summary>Moves his round eyes (2 × 2 dark blocks on his face) one pixel toward where he looks.
        /// An eye moves only onto plain face, so brows, blush and glasses stay where they are.</summary>
        static string[] ShiftEyes(string[] src, int dx, int dy)
        {
            var g = src.Select(r => r.ToCharArray()).ToArray();
            var eyes = new List<Point>();
            for (int y = 9; y < 16 && y + 1 < g.Length; y++)
                for (int x = 2; x + 1 < g[y].Length - 1; x++)
                    if (g[y][x] == 'E' && g[y][x + 1] == 'E' && g[y + 1][x] == 'E' && g[y + 1][x + 1] == 'E'
                        && g[y][x - 1] != 'E' && g[y - 1][x] != 'E' && (x + 2 >= g[y].Length || g[y][x + 2] != 'E') && (y + 2 >= g.Length || g[y + 2][x] != 'E'))
                        eyes.Add(new Point(x, y));
            foreach (var e in eyes)
            {
                bool ok = true;
                for (int j = 0; j < 2 && ok; j++)
                    for (int i = 0; i < 2; i++)
                    {
                        int X = e.X + i + dx, Y = e.Y + j + dy;
                        bool own = X >= e.X && X <= e.X + 1 && Y >= e.Y && Y <= e.Y + 1;
                        if (Y < 0 || Y >= g.Length || X < 0 || X >= g[Y].Length || (!own && g[Y][X] != 'W')) { ok = false; break; }
                    }
                if (!ok) continue;
                for (int j = 0; j < 2; j++) for (int i = 0; i < 2; i++) g[e.Y + j][e.X + i] = 'W';
                for (int j = 0; j < 2; j++) for (int i = 0; i < 2; i++) g[e.Y + j + dy][e.X + i + dx] = 'E';
            }
            return g.Select(r => new string(r)).ToArray();
        }

        /// <summary>Everything is drawn on a 32 × 36 pixel canvas: the tooth sits at (4, 6) so hats and umbrellas fit.</summary>
        public const int CW = 32, CH = 36, OX = 4, OY = 6;

        class Part { public int X, Y; public string[] Rows; public Part(int x, int y, params string[] rows) { X = x; Y = y; Rows = rows; } }
        static readonly Dictionary<char, Color> clothPal = new Dictionary<char, Color>
        {
            { 'K', Color.FromArgb(38, 30, 28) }, { 'W', Color.FromArgb(255, 252, 240) }, { 'H', Color.White }, { 'G', Color.FromArgb(214, 176, 72) },
            { 'R', Color.FromArgb(214, 52, 60) }, { 'r', Color.FromArgb(150, 30, 40) }, { 'B', Color.FromArgb(50, 90, 190) }, { 'b', Color.FromArgb(30, 55, 130) },
            { 'Y', Color.FromArgb(255, 214, 60) }, { 'O', Color.FromArgb(240, 130, 40) }, { 'D', Color.FromArgb(70, 70, 80) }, { 'V', Color.FromArgb(130, 70, 190) },
            { 'T', Color.FromArgb(60, 170, 150) }, { 'n', Color.FromArgb(140, 90, 50) }, { 'c', Color.FromArgb(200, 140, 80) }, { 'p', Color.FromArgb(250, 240, 220) },
            { 's', Color.FromArgb(200, 200, 210) }, { 'x', Color.FromArgb(90, 90, 100) }, { 'M', Color.FromArgb(200, 60, 70) }, { 'w', Color.FromArgb(235, 235, 235) }, { 'g', Color.FromArgb(120, 200, 120) }, { 'L', Color.FromArgb(120, 200, 220) },
        };
        static readonly Dictionary<string, Part[]> clothes = new Dictionary<string, Part[]>
        {
            { "sunglasses", new[] { new Part(7, 17, "KKKKKKKKKKKKKKKKKK", "KDDDDDKKKKKKDDDDDK", ".KDHDK......KDHDK.", "..KKK........KKK..") } },
            { "beanie", new[] { new Part(6, 1, "..........WW..........", ".........WRRW.........", "......KKKKKKKKKK......", "....KKRRRRRRRRRRKK....", "...KRRrRRrRRrRRrRRK...", "..KRRRRRRRRRRRRRRRRK..", "..KwwwwwwwwwwwwwwwwK..", "..KwwwwwwwwwwwwwwwwK..", "...KKKKKKKKKKKKKKKK...") } },
            { "scarf", new[] { new Part(6, 21, "..KKKKKKKKKKKKKKKKKK..", ".KRRwwRRwwRRwwRRwwRRK.", ".KRRwwRRwwRRwwRRwwRRK.", "..KKKKKKKKKKKKKKRRwK..", "..............KRRwK...", "..............KwwRK...", "..............KRRwK...", "..............KKKKK...") } },
            { "nightcap", new[] { new Part(5, 0, "......................KYK", "....................KBBK.", "..................KBBBK..", "..............KKKBBbBK...", "..........KKKBBBBBBBK....", ".......KKBBBBbBBBBBK.....", ".....KKBBBBBBBBBBBBK.....", "....KBBBBBBBBBBBBBBBK....", "...KwwwwwwwwwwwwwwwwwK...", "...KKKKKKKKKKKKKKKKKKK...") } },
            { "party", new[] { new Part(11, 0, "....Y....", "...KRK...", "..KYYYK..", "..KRRRK..", ".KYYYYYK.", ".KRRRRRK.", "KYYYYYYYK", "KKKKKKKKK"),
                new Part(3, 3, "R..", "...", "..B"),
                new Part(26, 4, "Y.", "..", ".g") } },
            { "santa", new[] { new Part(6, 0, ".................KwK", "..............KKKwwK", "..........KKKRRRRK..", ".......KKRRRRRRRK...", ".....KKRRRRRRRRRK...", "....KRRRRRRRRRRRRK..", "...KwwwwwwwwwwwwwwK.", "..KwwwwwwwwwwwwwwwwK", "..KKKKKKKKKKKKKKKKKK") } },
            { "scrubs", new[] { new Part(6, 4, "......KKKKKKKKKK......", "....KKTTTTTTTTTTKK....", "...KTTTTTgTTTTgTTTK...", "..KTTgTTTTTTgTTTTTTK..", "..KTTTTTTTTTTTTTTTTK..", "..KKKKKKKKKKKKKKKKKK..") } },
            { "cap", new[] { new Part(6, 4, "......KKKKKKKKKK......", "....KKBBBBBBBBBBKK....", "...KBBBBBBwwBBBBBBK...", "..KBBBBBBBBBBBBBBBBK..", "..KKKKKKKKKKKKKKKKKKKKKK", "..................KbbbbK", "..................KKKKKK") } },
            { "umbrella", new[] { new Part(1, 0, "..........KKKKKKKKKK..........", ".......KKKBBBBBBBBBBKKK.......", ".....KKBBBBBBBBBBBBBBBBKK.....", "...KKBBBBBwBBBBBBwBBBBBBBKK...", "..KBBBBBBwwBBBBBBwwBBBBBBBBK..", ".KBBBBBBBwwBBBBBBwwBBBBBBBBBK.", "KKKKKKKKKKKKKKKKKKKKKKKKKKKKKK", "..............K...............", "..............K..............."),
                new Part(3, 12, "L.", "..", ".L"),
                new Part(27, 10, ".L", "..", "L.") } },
            { "fanoos", new[] { new Part(24, 14, "..KK..", ".KYYK.", "KOYYOK", "KYOOYK", "KOYYOK", ".KYYK.", "..KK..", "...K..") } },
            { "taqiya", new[] { new Part(7, 3, "....KKKKKKKKKK....", "..KKwwwwwwwwwwKK..", ".KwwswwswwswwswwK.", "KwwwwwwwwwwwwwwwwK", "KswwswwswwswwswwsK", "KKKKKKKKKKKKKKKKKK") } },
            { "crescent", new[] { new Part(24, 0, "..KKK...", ".KYYYK..", "KYYK..K.", "KYK..KYK", "KYK...K.", "KYYK....", ".KYYYK..", "..KKK...") } },
            { "crown", new[] { new Part(10, 0, "K...K...K...K", "KK.KYK.KYK.KK", "KYKYYYKYYYKYK", "KYYYRYYYBYYYK", "KYYYYYYYYYYYK", "KKKKKKKKKKKKK") } },
        };
        static readonly Dictionary<string, Part[]> propsArt = new Dictionary<string, Part[]>
        {
            { "book1", new[] { new Part(7, 23, "KKKKKKKKKKKKKKKKKK", "KBBBBBBBKKBBBBBBBK", "KBppppppBBppppppBK", "KBpssspBKKBpssspBK", "KBppppppBBppppppBK", "KBpsspBBKKBBpsspBK", "KKKKKKKKKKKKKKKKKK") } },
            { "book2", new[] { new Part(7, 23, "KKKKKKKKKKKKKKKKKK", "KBBBBBBBKKBBBBBBBK", "KBpsspBBBBppppppBK", "KBppppppKKBpsspBBK", "KBpssspBBBppppppBK", "KBppppppKKBpssspBK", "KKKKKKKKKKKKKKKKKK") } },
            { "cup", new[] { new Part(24, 22, ".KKKKK..", "KwwwwwKK", "KwnnnwK.K", "KwwwwwKK.", "KwwwwwK..", ".KKKKK...") } },
            { "steam1", new[] { new Part(25, 17, ".s..", "s.s.", "..s.", "..s.") } },
            { "steam2", new[] { new Part(25, 17, "..s.", ".s..", ".s.s", "s...") } },
            { "sip", new[] { new Part(17, 21, ".KKKKK..", "KwwwwwKK", "KwnnnwK.K", "KwwwwwKK.", ".KKKKK...") } },
            { "thermo", new[] { new Part(14, 22, "KKKKKKKKKKKKK", "KRwwwwwwwwwwK", "KKKKKKKKKKKKK") } },
            { "z1", new[] { new Part(25, 4, "KKKK", "..K.", ".K..", "KKKK") } },
            { "z2", new[] { new Part(27, 0, "KKK", ".K.", "KKK"),
                new Part(24, 7, "KKKK", "..K.", ".K..", "KKKK") } },
            { "notes1", new[] { new Part(0, 10, ".KK", "K.K", "K.K", "KK.", "K.."),
                new Part(27, 4, "..KK", ".K.K", "KK..", "KK..") } },
            { "notes2", new[] { new Part(1, 7, ".KK", "K.K", "K.K", "KK.", "K.."),
                new Part(26, 8, "..KK", ".K.K", "KK..", "KK..") } },
            { "phones", new[] { new Part(4, 3, "...KKKKKKKKKKKKKKKKKK...", "..K..................K..", ".K....................K.", "K......................K"),
                new Part(2, 7, "KKK", "KRR", "KRR", "KRR", "KKK"),
                new Part(27, 7, "KKK", "RRK", "RRK", "RRK", "KKK") } },
            { "ball1", new[] { new Part(13, 0, ".KKK.", "KRwRK", "KwRwK", ".KKK.") } },
            { "ball2", new[] { new Part(13, 3, ".KKK.", "KRwRK", "KwRwK", ".KKK.") } },
            { "brush1", new[] { new Part(16, 19, "wLwLw.......", "KKKKKKKKKKKK", "......KBBBBK", "......KKKKKK") } },
            { "brush2", new[] { new Part(16, 21, "wLwLw.......", "KKKKKKKKKKKK", "......KBBBBK", "......KKKKKK") } },
            { "foam", new[] { new Part(14, 21, "w.w.w", ".w.w.") } },
            { "sandwich", new[] { new Part(14, 21, ".YYYYYY.", "nccccccn", "gggggggg", "nccccccn") } },
            { "dumb1", new[] { new Part(4, 0, "KK....................KK", "KK.KKKKKKKKKKKKKKKKKK.KK", "KK....................KK") } },
            { "dumb2", new[] { new Part(4, 3, "KK....................KK", "KK.KKKKKKKKKKKKKKKKKK.KK", "KK....................KK") } },
            { "film", new[] { new Part(18, 15, "KKKKKKKKK", "KxxxxxxxK", "KxxwwwxxK", "KxxwwwxxK", "KxxwxwxxK", "KxxwxwxxK", "KxxxxxxxK", "KKKKKKKKK") } },
            { "balloons", new[] { new Part(0, 0, ".KKK......", "KRwRK.....", "KRRRK.KKK.", ".KRK.KBwBK", "..K..KBBBK", "..K...KBK.", "..K....K..", "...K...K..", "...K..K...", "....KK....", "....K.....") } },
            { "kahk", new[] { new Part(14, 22, ".KKKKK.", "KwpwpwK", "KpwpwpK", "KwpwpwK", ".KKKKK.") } },
            { "sheep", new[] { new Part(22, 27, "..KKKKK...", ".KwwwwwKKK", "KwwwwwwKxK", "KwwwwwwKKK", ".KwwwwwK..", "..KK.KK...", "..KK.KK...") } },
            { "flames", new[] { new Part(1, 8, ".R..", "RYR.", "ROYR", "RYOR", ".RR."), new Part(27, 8, "..R.", ".RYR", "RYOR", "ROYR", ".RR."), new Part(14, 0, "R..R", "RY.YR", "ROYOR", ".RRR.") } },
            { "cloth1", new[] { new Part(25, 13, "KKKKKK", "KTTTTK", "KTwTTK", "KTTTTK", ".KKKK.") } },
            { "cloth2", new[] { new Part(25, 17, "KKKKKK", "KTTTTK", "KTTwTK", "KTTTTK", ".KKKK.") } },
            { "heart", new[] { new Part(24, 2, ".MM.MM.", "MMMMMMM", "MMMMMMM", ".MMMMM.", "..MMM..", "...M...") } },
        };
        static readonly string[] clothesOnly = clothes.Keys.ToArray();
        public static IEnumerable<string> ClothesNames { get { return clothesOnly; } }
        internal static IEnumerable<string> FaceNames { get { return frames.Keys; } }
        internal static IEnumerable<string> ThingNames { get { return clothesOnly.Concat(propsArt.Keys); } }

        static string FrameFor(HatabaMood mood, bool blink, bool asleep)
        {
            return asleep ? "sleep" : blink && mood == HatabaMood.Idle ? "blink"
                : mood == HatabaMood.Happy || mood == HatabaMood.Wave ? "happy" : mood == HatabaMood.Think ? "think" : mood == HatabaMood.Alert ? "alert"
                : mood == HatabaMood.Sweat ? "sweat" : mood == HatabaMood.Party ? "party" : mood == HatabaMood.Shock ? "shock" : mood == HatabaMood.Love ? "love" : "idle";
        }

        static readonly Dictionary<string, Bitmap> scenes = new Dictionary<string, Bitmap>();
        /// <summary>The whole 32 × 36 picture: tooth (hopping), shadow (on the floor), clothes; mirrored when he looks the other way.</summary>
        static Bitmap Scene(string frame, string[] wear, int hop, bool flip)
        {
            string key = frame + "|" + Skin + "|" + string.Join(",", wear ?? new string[0]) + "|" + hop + "|" + flip;
            lock (scenes)
            {
                Bitmap b; if (scenes.TryGetValue(key, out b)) return b;
                if (scenes.Count > 300) { foreach (var v in scenes.Values) v.Dispose(); scenes.Clear(); }
                b = new Bitmap(CW, CH, PixelFormat.Format32bppArgb);
                var spr = Sprite(frame);
                for (int y = 0; y < SH; y++)
                    for (int x = 0; x < SW; x++)
                    {
                        var c = spr.GetPixel(x, y); if (c.A == 0) continue;
                        bool shadow = y >= SH - 2;
                        int yy = y + OY - (shadow ? 0 : hop);
                        if (yy >= 0 && yy < CH) b.SetPixel(x + OX, yy, c);
                    }
                if (wear != null)
                    foreach (var w in wear)
                    {
                        Part[] parts; if (!clothes.TryGetValue(w, out parts) && !propsArt.TryGetValue(w, out parts)) continue;
                        foreach (var p in parts)
                            for (int y = 0; y < p.Rows.Length; y++)
                                for (int x = 0; x < p.Rows[y].Length; x++)
                                {
                                    Color c; if (!clothPal.TryGetValue(p.Rows[y][x], out c)) continue;
                                    int X = p.X + x, Y = p.Y + y - hop;
                                    if (X >= 0 && X < CW && Y >= 0 && Y < CH) b.SetPixel(X, Y, c);
                                }
                    }
                if (flip) b.RotateFlip(RotateFlipType.RotateNoneFlipX);
                scenes[key] = b;
                return b;
            }
        }

        public static void Draw(Graphics g, RectangleF r, HatabaMood mood, bool blink, PointF look, float bob, float wave, bool asleep = false, string[] wear = null, bool flip = false, string face = null, bool talk = false)
        {
            string fr = face ?? FrameFor(mood, blink, asleep);
            if (talk && face == null && !asleep) fr += "~talk";
            if (!asleep && fr != "sleep" && (look.X != 0 || look.Y != 0))
            {
                // his eyes follow the mouse
                int ex = look.X > 0.3f ? 1 : look.X < -0.3f ? -1 : 0, ey = look.Y > 0.5f ? 1 : look.Y < -0.35f ? -1 : 0;
                if (flip) ex = -ex;
                if (ex != 0 || ey != 0) fr += "~eye" + ex + "," + ey;
            }
            int hop = Math.Max(0, Math.Min(5, (int)Math.Round(bob)));
            if (HatabaSmooth.On && HatabaSmooth.Draw(g, r, fr, mood == HatabaMood.Wave && face == null && !asleep, wear, hop, flip)) return;
            var spr = Scene(fr, wear, hop, flip);
            int px = Math.Max(1, (int)Math.Floor(Math.Min(r.Width / CW, r.Height / CH)));
            int w = CW * px, h = CH * px;
            float x0 = (float)Math.Round(r.X + (r.Width - w) / 2), y0 = (float)Math.Round(r.Y + r.Height - h);
            var st = g.Save();
            g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; g.SmoothingMode = SmoothingMode.None;
            g.DrawImage(spr, new RectangleF(x0, y0, w, h), new RectangleF(0, 0, CW, CH), GraphicsUnit.Pixel);
            g.Restore(st);
        }

        /// <summary>A still picture of Hataba (for buttons and Settings).</summary>
        public static Bitmap Still(int w, int h, HatabaMood mood = HatabaMood.Happy, bool asleep = false)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp)) Draw(g, new RectangleF(0, 0, w, h), mood, false, PointF.Empty, 0, 0, asleep, HatabaWardrobe.Now());
            return bmp;
        }
    }

    /// <summary>Hataba standing in a window's corner: a see-through window that follows its owner. Drag him anywhere.</summary>
    public class HatabaBuddy : Form
    {
        public readonly Form Host;
        readonly string place;
        readonly Func<Rectangle> area;
        readonly Timer tick = new Timer { Interval = 50 };
        readonly HatabaBubble bubble;
        HatabaMood mood = HatabaMood.Wave, restMood = HatabaMood.Idle;
        DateTime moodUntil = DateTime.Now.AddSeconds(3), nextBlink = DateTime.Now.AddSeconds(2), blinkEnd;
        string lastText = ""; HatabaMood lastMood; internal HatabaMood LastMood { get { return lastMood; } } string pending; HatabaMood pendingMood;
        int t; bool dragging, moved; Point downAt, downLoc;
        int tipIx;
        public Func<string> WhatNow;          // what to say when clicked (host decides)
        public Func<HatabaContext> Context;   // what he can see, for the chat
        public Action<string, string> TeachSide;   // viewer: "this X-ray is upper right"
        HatabaChat chat;
        float K { get { return Host.DeviceDpi / 96f; } }

        public HatabaBuddy(Form host, string place, Func<Rectangle> area)
        {
            Host = host; this.place = place; this.area = area;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            int pz = Math.Max(3, (int)Math.Round(3.5 * K)); Size = new Size(HatabaArt.CW * pz, HatabaArt.CH * pz);
            bubble = new HatabaBubble(this);
            Cursor = Cursors.Hand;
            tick.Tick += (s, e) => Animate();
            host.Move += (s, e) => Place(); host.Resize += (s, e) => { Place(); UpdateShown(); };
            host.VisibleChanged += (s, e) => UpdateShown();
            host.Shown += (s, e) => UpdateShown();
            var menu = new ContextMenuStrip();
            menu.Items.Add("Chat with Hataba…   (Ctrl+Shift+J)", null, (s, e) => OpenChat());
            menu.Items.Add("What do you see?", null, (s, e) => SayWhatNow());
            menu.Items.Add("His card — today and how I'm doing", null, (s, e) => ShowCard());
            menu.Items.Add("Quiz me — 5 X-rays…", null, (s, e) => { var q = Hataba.OpenQuiz; if (q != null) q(); });
            var dnd = new ToolStripMenuItem("Do Not Disturb");
            var dnd1 = new ToolStripMenuItem("For 1 hour", null, (s, e) => { Hataba.Nap(TimeSpan.FromHours(1)); bubble.Hide(); });
            var dndAll = new ToolStripMenuItem("Until I wake him", null, (s, e) => { Hataba.Nap(null); bubble.Hide(); });
            var wake = new ToolStripMenuItem("Wake him up", null, (s, e) => Hataba.WakeUp());
            var autoNap = new ToolStripMenuItem("Nap while an X-ray is being taken", null, (s, e) => { var st = Settings.Current; if (st == null) return; st.HatabaAutoNap = !st.HatabaAutoNap; st.Save(); });
            dnd.DropDownItems.AddRange(new ToolStripItem[] { dnd1, dndAll, wake, new ToolStripSeparator(), autoNap });
            menu.Items.Add(dnd);
            var talks = new ToolStripMenuItem("Talk by himself (greetings, comments, chit-chat)", null, (s, e) =>
            {
                Hataba.SetTalks(!Hataba.Talks);
                Speak(Hataba.Talks ? "Okay, I'll chat again — greetings, comments, the weather. 👎 on anything you don't want." : "Okay, I'll stay quiet. Click me when you want me; a gold dot means I have a note.", HatabaMood.Happy, 6);
            });
            menu.Items.Add(talks);
            menu.Opening += (s, e) =>
            {
                talks.Checked = Hataba.Talks; wake.Enabled = Hataba.Dnd; dnd.Checked = Hataba.Dnd;
                dnd.Text = Hataba.Dnd ? "Do Not Disturb — " + Hataba.DndText.Replace("Do Not Disturb ", "") : "Do Not Disturb";
                autoNap.Checked = Settings.Current != null && Settings.Current.HatabaAutoNap;
            };
            var askOnline = new ToolStripMenuItem("Ask my online brain to read this X-ray ☁", null, (s, e) => { OpenChat(); chat.SendOnline("Please read this X-ray."); });
            menu.Items.Add(askOnline);
            var teach = new ToolStripMenuItem("Teach me: this X-ray is…");
            foreach (var js in new[] { "Upper Right", "Upper Left", "Lower Right", "Lower Left", "Upper", "Lower" })
            {
                var p = js.Split(' ');
                teach.DropDownItems.Add(js, null, (s, e) => { if (TeachSide != null) { TeachSide(p[0], p.Length > 1 ? p[1] : ""); React(HatabaMood.Party); Speak("Got it — " + js.ToLower() + "! Thanks for teaching me.", HatabaMood.Party, 5); } });
            }
            menu.Items.Add(teach);
            var fixing = new ToolStripMenuItem("Fix turned and mirrored X-rays", null, (s, e) =>
            {
                bool on = !OrientFix.On; OrientFix.Set(on);
                Speak(on ? "I'll fix X-rays that come in turned, upside down or mirrored again." : "Okay, I'll stop fixing X-rays. They'll stay the way they come in.", on ? HatabaMood.Happy : HatabaMood.Idle, 6);
            });
            var undoFix = new ToolStripMenuItem("Undo my last fix", null, (s, e) =>
            {
                Speak(OrientFix.UndoLast() ? "Put back the way it came in. Turn it how you like and I'll learn." : "There's nothing of mine to undo.", HatabaMood.Sweat, 5);
            });
            var asks = new ToolStripMenuItem("Ask me before turning", null, (s, e) =>
            {
                var st = Settings.Current; if (st == null) return; st.HatabaAsksFirst = !st.HatabaAsksFirst; st.Save();
                Speak(st.HatabaAsksFirst ? "Okay, I'll show you my turn first and wait for right or wrong." : "Okay, I'll turn X-rays myself. Ctrl+Z puts one back.", HatabaMood.Happy, 6);
            });
            menu.Items.Add(fixing); menu.Items.Add(asks); menu.Items.Add(undoFix);
            menu.Opening += (s, e) => { fixing.Checked = OrientFix.On; asks.Checked = OrientFix.AsksFirst; var lf = OrientFix.Last; undoFix.Enabled = lf != null; undoFix.Text = lf != null ? "Undo my last fix (I " + lf.What + ")" : "Undo my last fix"; };
            menu.Items.Add("Play a game with me…", null, (s, e) => { HatabaGames.Open(); React(HatabaMood.Party); });
            menu.Items.Add("Super Hataba ⭐", null, (s, e) => { HatabaGames.Open("run"); React(HatabaMood.Party); });
            menu.Items.Add("X O ❌⭕", null, (s, e) => { HatabaGames.Open("xo"); React(HatabaMood.Party); });
            menu.Items.Add("Teaching mode — label X-rays fast…", null, (s, e) => { var t = Hataba.OpenTeaching; if (t != null) t(); });
            menu.Items.Add("Turning lessons — show me the right way up…", null, (s, e) => { var t = Hataba.OpenTurning; if (t != null) t(); });
            var style = new ToolStripMenuItem("His style");
            for (int i = 0; i < HatabaArt.SkinNames.Length; i++)
            {
                int ix = i;
                var it = new ToolStripMenuItem(HatabaArt.SkinNames[i]);
                it.Click += (s, e) => { var st = Settings.Current; st.HatabaSkin = ix; st.Save(); Hataba.Restyle(); React(HatabaMood.Party, true); };
                style.DropDownItems.Add(it);
            }
            menu.Items.Add(style);
            var outfit = new ToolStripMenuItem("Clothes");
            foreach (var o in new[] { "auto" }.Concat(HatabaArt.ClothesNames).Concat(new[] { "none" }))
            {
                string on = o;
                var it = new ToolStripMenuItem(on == "auto" ? "Automatic (weather, time, mood)" : on == "none" ? "Nothing" : char.ToUpper(on[0]) + on.Substring(1));
                it.Click += (s, e) => { var st = Settings.Current; st.HatabaOutfit = on; st.Save(); Hataba.Restyle(); React(HatabaMood.Happy, true); };
                outfit.DropDownItems.Add(it);
            }
            menu.Items.Add(outfit);
            var moves = new ToolStripMenuItem("Do a move");
            foreach (var mv in new[] { "Jump", "Spin", "Walk", "Dance", "Wave", "Look", "Peek", "Hide" }) { string n = mv; moves.DropDownItems.Add(n, null, (s, e) => DoMove(n)); }
            menu.Items.Add(moves);
            var scenes = new ToolStripMenuItem("Play a scene");
            foreach (var sc in Scenes) { string n = sc; scenes.DropDownItems.Add(char.ToUpper(n[0]) + n.Substring(1), null, (s, e) => StartScene(n)); }
            menu.Items.Add(scenes);
            menu.Opening += (s, e) =>
            {
                teach.Visible = TeachSide != null; askOnline.Visible = TeachSide != null;
                askOnline.Text = OnlineBrain.Ready ? "Ask my online brain to read this X-ray ☁" : "Online brain is off (Settings → Hataba)"; askOnline.Enabled = OnlineBrain.Ready;
                foreach (ToolStripMenuItem it in style.DropDownItems) it.Checked = it.Text == HatabaArt.SkinNames[HatabaArt.Skin];
                string cur = Settings.Current != null ? (Settings.Current.HatabaOutfit ?? "auto") : "auto";
                foreach (ToolStripMenuItem it in outfit.DropDownItems) it.Checked = it.Text.StartsWith(cur == "auto" ? "Automatic" : cur == "none" ? "Nothing" : char.ToUpper(cur[0]) + cur.Substring(1));
            };
            var sounds = new ToolStripMenuItem("Sounds");
            for (int i = 0; i < HatabaSound.Levels.Length; i++)
            {
                int ix = i;
                sounds.DropDownItems.Add(new ToolStripMenuItem(HatabaSound.Levels[i], null, (s, e) => { var st = Settings.Current; st.HatabaSoundLevel = ix; st.Save(); if (ix < 2) HatabaSound.Mood(HatabaMood.Happy); }));
            }
            menu.Items.Add(sounds);
            menu.Opening += (s, e) => { int cur = Settings.Current != null ? Settings.Current.HatabaSoundLevel : 0; for (int i = 0; i < sounds.DropDownItems.Count; i++) ((ToolStripMenuItem)sounds.DropDownItems[i]).Checked = i == cur; };
            menu.Items.Add("Clean the screen 🧽", null, (s, e) => CleanScreen(true));
            menu.Items.Add("My X-ray book 📖", null, (s, e) => { HatabaBook.Open(); Speak("This is what I studied. Every box I draw gets checked against it.", HatabaMood.Think, 6); });
            menu.Items.Add("Hataba's settings…", null, (s, e) => { var o = Hataba.OpenSettings; if (o != null) o(); });
            menu.Items.Add("A tip, please", null, (s, e) => Speak(Hataba.Tips[tipIx++ % Hataba.Tips.Length], HatabaMood.Happy, 9));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Hide Hataba and turn the assistant off   (Ctrl+J)", null, (s, e) => Hataba.Set(false));
            ContextMenuStrip = menu;
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 /*LAYERED*/ | 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/; return cp; }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        public void UpdateShown()
        {
            if (IsDisposed) return;
            bool show = Hataba.On && Host.Visible && !Host.IsDisposed && Host.WindowState != FormWindowState.Minimized && Hataba.IsFront(Host);
            if (show)
            {
                if (!Visible) { Place(); Show(Host); tick.Start(); Render(); if (pending != null) { var p = pending; pending = null; Speak(p, pendingMood, 8); } }
            }
            else
            {
                if (Visible) { Hide(); tick.Stop(); }
                bubble.Hide();
            }
        }

        /// <summary>Which corner he stands in: TL, TR, BL or BR (never in the middle of the screen).</summary>
        string Corner
        {
            get
            {
                if (place == "viewer") return "TR";     // on X-rays he always stands top-right, beside the thumbnails
                var s = Settings.Current; string v;
                if (s == null || s.HatabaSpots == null || !s.HatabaSpots.TryGetValue(place, out v)) return "BR";
                return v == "TL" || v == "TR" || v == "BL" || v == "BR" ? v : "BR";
            }
            set { var s = Settings.Current; if (s == null) return; if (s.HatabaSpots == null) s.HatabaSpots = new Dictionary<string, string>(); s.HatabaSpots[place] = value; s.SaveSoon(); }
        }

        /// <summary>The X-ray on screen (host client coordinates): he never stands on it when there's room beside it.</summary>
        public Func<Rectangle> Avoid;

        /// <summary>The X-ray on screen in screen pixels (empty when there's none): his bubble never covers it.</summary>
        public Rectangle AvoidOnScreen()
        {
            if (Avoid == null || Host.IsDisposed) return Rectangle.Empty;
            try { var r = Avoid(); return r.IsEmpty ? Rectangle.Empty : Host.RectangleToScreen(r); } catch { return Rectangle.Empty; }
        }

        DateTime quietUntil;
        /// <summary>The doctor is working on the X-ray: his bubble goes away and he keeps his chit-chat to himself for a while.</summary>
        public void Hush()
        {
            quietUntil = DateTime.Now.AddSeconds(30);
            // his words stay long enough to read: they only go at once if they'd be over the X-ray
            if (bubble.Visible)
            {
                var pic = AvoidOnScreen();
                if ((!pic.IsEmpty && pic.IntersectsWith(bubble.Bounds)) || DateTime.Now - bubble.ShownAt > TimeSpan.FromSeconds(4)) bubble.Hide();
            }
        }
        /// <summary>He may chat about himself (weather, naps, sneezes): never on the X-ray viewer, never right after you worked.</summary>
        bool Chatty { get { return place != "viewer" && DateTime.Now >= quietUntil && Hataba.Talks && !Hataba.Dnd && Hataba.Vote("chitchat") >= 0; } }

        /// <summary>The empty black strip beside the X-ray (screen pixels) where he and his bubble live: the right one,
        /// or the left one when the right is too narrow. Empty when there's no room beside the X-ray.</summary>
        public Rectangle Gutter()
        {
            if (Avoid == null || Host.IsDisposed) return Rectangle.Empty;
            try
            {
                var a = AreaOnScreen(); var pic = Rectangle.Intersect(Host.RectangleToScreen(Avoid()), a);
                if (pic.IsEmpty) return Rectangle.Empty;
                int pad = (int)(8 * K), need = Width + (int)(28 * K);
                var right = new Rectangle(pic.Right + pad, a.Top, a.Right - pic.Right - 2 * pad, a.Height);
                var left = new Rectangle(a.Left + pad, a.Top, pic.Left - a.Left - 2 * pad, a.Height);
                if (right.Width >= Math.Max(need, (int)(190 * K)) || (right.Width >= need && right.Width >= left.Width)) return right;
                if (left.Width >= need) return left;
                return Rectangle.Empty;
            }
            catch { return Rectangle.Empty; }
        }

        Point CornerPos(string c)
        {
            var a = AreaOnScreen(); int m = (int)(14 * K);
            int x = c[1] == 'L' ? a.Left + m : a.Right - Width - m;
            int y = c[0] == 'T' ? a.Top + m : a.Bottom - Height - m;
            var gut = Gutter();
            if (!gut.IsEmpty) return new Point(gut.Right - Width - m / 2, a.Top + m);   // always in the black strip beside the X-ray
            if (Avoid != null)
                try
                {
                    var pic = Rectangle.Intersect(Host.RectangleToScreen(Avoid()), a);
                    if (!pic.IsEmpty && pic.IntersectsWith(new Rectangle(x, y, Width, Height)))
                    {
                        int need = Width + 2 * m;
                        if (a.Right - pic.Right >= need) x = pic.Right + (a.Right - pic.Right - Width) / 2;          // in the black space beside the X-ray
                        else if (pic.Left - a.Left >= need) x = a.Left + (pic.Left - a.Left - Width) / 2;
                        else if (pic.Top - a.Top >= Height + 2 * m) y = a.Top + m;
                    }
                }
                catch { }
            return new Point(x, y);
        }

        bool hadPic;
        // walking to a corner after he was dropped somewhere in the way
        Point walkTo; bool walking;

        Rectangle AreaOnScreen()
        {
            var a = area != null ? area() : Host.ClientRectangle;
            return Host.RectangleToScreen(a);
        }

        void Place()
        {
            if (Host.IsDisposed || !Host.IsHandleCreated) return;
            walking = false;
            Location = CornerPos(Corner); basePos = Location;
            bubble.Place();
        }

        // ---------------- moves
        enum Move { None, Look, Jump, Spin, Walk, Wave, Yawn, Dance, Peek, Hide }
        Move move; int moveT; Point basePos; int walkDx; DateTime nextMove = DateTime.Now.AddSeconds(25);
        static readonly Random rnd = new Random();

        /// <summary>Starts a little move (also called from the menu and the chat).</summary>
        public void DoMove(string name) { DoMove(name, true); }

        /// <summary>sound = false for the moves he does by himself, so he isn't noisy all day.</summary>
        void DoMove(string name, bool sound)
        {
            Move m; if (!Enum.TryParse(name, true, out m)) m = (Move)rnd.Next(1, 9);
            if (m == Move.Hide) { StartHide(null); return; }
            move = m; moveT = 0;
            if (sound) HatabaSound.Move(m.ToString());
            if (m == Move.Wave) React(HatabaMood.Wave);
            if (m == Move.Dance) React(HatabaMood.Party);
        }

        void StepMove(out int hop, out bool flip)
        {
            hop = 0; flip = false;
            if (walking)
            {
                int step = Math.Max(3, (int)(6 * K));
                int dx = walkTo.X - basePos.X, dy = walkTo.Y - basePos.Y;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist <= step) { basePos = walkTo; Location = walkTo; walking = false; bubble.Place(); return; }
                basePos = new Point(basePos.X + (int)Math.Round(dx * step / dist), basePos.Y + (int)Math.Round(dy * step / dist));
                flip = dx < 0; hop = (t / 2) % 2;
                bubble.Place();
                return;
            }
            if (move == Move.None)
            {
                if (vig != null || life == "asleep" || life == "sick" || Hataba.Dnd) return;      // busy with a little scene, asleep, ill or napping (Do Not Disturb)
                // now and then he hides by himself for a while: shy, sleepy, cold or bored (more often when sleepy, bored, cold or late)
                if (DateTime.Now >= nextHide && !dragging && !bubble.Visible && DateTime.Now >= moodUntil)
                {
                    nextHide = DateTime.Now.AddSeconds(150 + rnd.Next(300));
                    bool cold = HatabaWardrobe.TempC.HasValue && HatabaWardrobe.TempC.Value < 17, late = DateTime.Now.Hour >= 22 || DateTime.Now.Hour < 6;
                    int chance = life == "sleepy" || life == "bored" || cold || late ? 2 : 4;
                    if (rnd.Next(chance) == 0) { StartHide(null); return; }
                }
                // once in a while, on the main window only, he gives the screen a wipe
                if (place == "main" && DateTime.Now >= nextClean && !dragging && !bubble.Visible && Chatty && DateTime.Now >= moodUntil)
                {
                    nextClean = DateTime.Now.AddMinutes(45 + rnd.Next(60));
                    var st = Settings.Current;
                    if (st != null && st.HatabaWipe && !Light.On && rnd.Next(2) == 0) { CleanScreen(false); return; }
                }
                if (DateTime.Now >= nextMove && !dragging && !bubble.Visible && rnd.Next(2) == 0) { nextMove = DateTime.Now.AddSeconds(40 + rnd.Next(60)); StartScene(null); return; }
                if (DateTime.Now >= nextMove && !dragging && !bubble.Visible)
                {
                    var night = DateTime.Now.Hour >= 22 || DateTime.Now.Hour < 6;
                    var choices = night ? new[] { Move.Yawn, Move.Look, Move.Yawn, Move.Peek } : new[] { Move.Look, Move.Jump, Move.Spin, Move.Walk, Move.Wave, Move.Look, Move.Peek };
                    DoMove(choices[rnd.Next(choices.Length)].ToString(), false);
                    nextMove = DateTime.Now.AddSeconds(35 + rnd.Next(60));
                }
                return;
            }
            moveT++;
            int pz = Math.Max(1, Width / HatabaArt.CW);
            switch (move)
            {
                case Move.Look: flip = moveT > 4 && moveT < 26; if (moveT > 30) move = Move.None; break;
                case Move.Jump: { int[] h = { 1, 3, 5, 5, 4, 2, 0, 0, 1, 0 }; hop = moveT < h.Length ? h[moveT] : 0; if (moveT >= h.Length) move = Move.None; break; }
                case Move.Spin: flip = (moveT / 2) % 2 == 1; hop = moveT < 14 ? 1 : 0; if (moveT > 16) move = Move.None; break;
                case Move.Walk:
                    {
                        int steps = 18;                                  // walk away and come back
                        int dir = moveT <= steps ? -1 : 1;
                        int away = Corner[1] == 'L' ? 1 : -1;            // walk out from his corner and back
                        flip = dir * -away < 0;                          // he faces where he walks
                        hop = (moveT / 2) % 2;
                        walkDx = away * (moveT <= steps ? moveT : (2 * steps - moveT)) * pz;
                        if (moveT >= 2 * steps) { walkDx = 0; move = Move.None; }
                        break;
                    }
                case Move.Wave: if (moveT > 40) move = Move.None; break;
                case Move.Yawn: if (moveT == 2) React(HatabaMood.Shock); if (moveT == 18) React(HatabaMood.Idle); if (moveT > 24) move = Move.None; break;
                case Move.Dance: flip = (moveT / 4) % 2 == 1; hop = (moveT / 2) % 3; if (moveT > 48) move = Move.None; break;
                case Move.Hide: StepHide(out hop, out flip); break;
                case Move.Peek: hop = 0; peek = moveT < 10 ? moveT * 3 : moveT < 26 ? 30 : Math.Max(0, 30 - (moveT - 26) * 3); if (moveT > 36) { peek = 0; move = Move.None; } break;
            }
        }
        string lastWear;

        // ================================================================ his life
        string life = "awake";                 // awake, bored, sleepy, asleep, sick
        DateTime sadUntil = DateTime.MinValue, lifeCheck = DateTime.MinValue;
        Func<int, Beat> vig; int vigT; string vigName;
        struct Beat { public string Face; public string[] Props; public int Hop; public bool Flip; public Beat(string f, int hop = 0, bool flip = false, params string[] p) { Face = f; Props = p; Hop = hop; Flip = flip; } }

        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
        static double IdleMinutes()
        {
            var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (!GetLastInputInfo(ref li)) return 0;
            return unchecked((uint)Environment.TickCount - li.dwTime) / 60000.0;
        }

        public void Sad() { sadUntil = DateTime.Now.AddSeconds(8); vig = null; HatabaSound.Sad(); }

        void Live(ref string face, ref string[] props, ref float bob, ref bool flip)
        {
            var now = DateTime.Now;
            if (now >= lifeCheck)
            {
                lifeCheck = now.AddSeconds(2);
                double idle = IdleMinutes(); int h = now.Hour;
                bool sensorBad = SensorStatus.Lost(now);      // not the red dot: red means an X-ray is coming in
                string was = life;
                life = sensorBad ? "sick" : idle > 60 || ((h >= 0 && h < 6) && idle > 5) ? "asleep" : idle > 25 || (h >= 22 && idle > 3) ? "sleepy" : idle > 8 ? "bored" : "awake";
                if (was == "asleep" && life != "asleep") { vig = null; move = Move.None; React(HatabaMood.Shock); DoMove("Jump"); if (!bubble.Visible && Chatty) bubble.Say(Hataba.Pick("Huh?! I'm awake, I'm awake!", "Zzz… oh! Welcome back, doctor!", "*yawn* …what did I miss?"), 4); }
                else if (life == "sick" && was != "sick") { vig = null; Notice("sensor", "I don't feel well… the sensor isn't connected. 🤒", 6); }
                else if (was == "sick" && life != "sick") { React(HatabaMood.Party, Hataba.Talks && !Hataba.Dnd); if (Note != null && NoteKind == "sensor") ClearNote(); Notice("sensorok", "All better — the sensor is back! 💪", 4); }
                else if (life == "asleep" && was != "asleep") vig = null;
                if (place == "main" && life == "awake" && Note == null && Hataba.QuizTime(idle))
                {
                    var s = Settings.Current; s.HatabaQuizDay = now.ToString("yyyy-MM-dd"); try { s.Save(); } catch { }
                    Hataba.Say("Quiet moment? Quiz me on 5 X-rays — you label them, I learn. Click me → Quiz me.", HatabaMood.Happy, 10, Host, "quiz");
                }
            }
            bool napping = Hataba.Dnd;
            if (wasNapping && !napping) { vig = null; move = Move.None; DoMove("Wave", false); }      // waking up: a quiet stretch and wave
            wasNapping = napping;
            if (napping) { vig = null; face = "sleep"; props = new[] { (t / 14) % 2 == 0 ? "z1" : "z2" }; bob = 0; flip = false; return; }   // Do Not Disturb
            if (now < moodUntil) return;                                     // a reaction is showing: keep his face
            if (now < sadUntil) { face = "sad"; return; }
            if (life == "asleep") { face = "sleep"; props = new[] { (t / 14) % 2 == 0 ? "z1" : "z2" }; bob = 0; flip = false; return; }
            if (life == "sick") { face = "sick"; props = (t / 60) % 3 == 0 ? new[] { "thermo" } : null; bob = (t / 30) % 7 == 0 ? 1 : 0; if ((t / 40) % 12 == 0 && t % 40 == 0) DoSneeze(); return; }
            if (vig != null)
            {
                var b = vig(vigT++);
                if (b.Face == null) { vig = null; return; }
                face = b.Face; props = b.Props; bob = b.Hop; flip = b.Flip; return;
            }
            if (life == "sleepy") { face = "sleepy"; if ((t / 100) % 6 == 0 && move == Move.None) { face = "shock"; } return; }
            if (life == "bored" && move == Move.None && rnd.Next(400) == 0) StartScene(rnd.Next(2) == 0 ? "read" : "ball");
            if (life == "bored") face = "bored";
        }

        bool wasNapping;
        void DoSneeze() { React(HatabaMood.Shock); if (Hataba.Talks) HatabaSound.Sneeze(); if (!bubble.Visible && Chatty) bubble.Say("Achoo! 🤧", 2); }

        public static readonly string[] Scenes = { "read", "coffee", "music", "ball", "brush", "lunch", "workout", "study", "nap", "love" };

        /// <summary>Plays one of his little scenes (null: one that suits the time of day).</summary>
        public void StartScene(string name)
        {
            int h = DateTime.Now.Hour;
            if (name == null)
            {
                var pool = new List<string> { "music", "ball", "brush", "study", "read" };
                if (h >= 6 && h < 12) { pool.Add("coffee"); pool.Add("coffee"); pool.Add("workout"); }
                if (h >= 13 && h < 16) { pool.Add("lunch"); pool.Add("lunch"); }
                if (h >= 21) { pool.Add("nap"); pool.Add("read"); }
                name = pool[rnd.Next(pool.Count)];
            }
            vigName = name; vigT = 0; move = Move.None;
            switch (name)
            {
                case "read":    // reads a book, turns pages, looks up
                    vig = i => i > 220 ? new Beat(null) : new Beat(i % 60 > 50 ? "happy" : "bored", 0, false, (i / 30) % 2 == 0 ? "book1" : "book2"); break;
                case "coffee":  // steaming cup, a sip, aah
                    vig = i => i > 160 ? new Beat(null) : i % 60 < 14 && i > 20 ? new Beat("happy", 0, false, "sip") : new Beat(i % 60 < 20 && i > 20 ? "love" : "happy", 0, false, "cup", (i / 6) % 2 == 0 ? "steam1" : "steam2"); break;
                case "music":   // headphones, bobbing to the beat
                    vig = i => i > 180 ? new Beat(null) : new Beat("happy", (i / 4) % 2, (i / 24) % 2 == 1, "phones", (i / 8) % 2 == 0 ? "notes1" : "notes2"); break;
                case "ball":    // keeps a ball up with his head
                    vig = i => i > 120 ? new Beat(null) : new Beat((i / 6) % 2 == 0 ? "think" : "happy", (i / 6) % 2 == 0 ? 0 : 2, false, (i / 6) % 2 == 0 ? "ball1" : "ball2"); break;
                case "brush":   // brushes himself, of course
                    vig = i => i > 120 ? new Beat(null) : new Beat("happy", 0, false, (i / 3) % 2 == 0 ? "brush1" : "brush2", "foam"); break;
                case "lunch":   // sandwich, chewing
                    vig = i => i > 140 ? new Beat(null) : new Beat((i / 5) % 2 == 0 ? "happy" : "idle", 0, false, i < 110 ? "sandwich" : null); break;
                case "workout": // lifts a dumbbell, sweats
                    vig = i => i > 140 ? new Beat(null) : new Beat(i > 80 ? "sweat" : "alert", (i / 10) % 2 == 0 ? 0 : 1, false, (i / 10) % 2 == 0 ? "dumb1" : "dumb2"); break;
                case "study":   // looks at an X-ray film against the light
                    vig = i => i > 150 ? new Beat(null) : new Beat(i < 120 ? "think" : "happy", 0, i > 60 && i < 100, "film"); break;
                case "nap":     // dozes off, wakes with a start
                    vig = i => i > 200 ? new Beat(null) : i < 40 ? new Beat("sleepy") : i < 170 ? new Beat("sleep", 0, false, (i / 14) % 2 == 0 ? "z1" : "z2") : new Beat("shock", i < 180 ? 3 : 0); break;
                case "love":    // a little heart for the doctor
                    vig = i => i > 60 ? new Beat(null) : new Beat("love", (i / 4) % 2, false, "heart"); break;
                default: vig = null; break;
            }
        }
        int peek;      // sinks down out of sight and pops back up (in canvas pixels)

        // ---- hiding by himself: sinks below the edge and stays there a while, peeking out now and then
        DateTime nextHide = DateTime.Now.AddSeconds(120);
        string hideWhy; int hideFor;
        static readonly string[] hideReasons = { "shy", "sleepy", "cold", "bored" };

        /// <summary>He hides for 20 to 60 seconds. why: shy, sleepy, cold or bored (null: he picks).</summary>
        public void StartHide(string why)
        {
            if (why == null)
            {
                bool cold = HatabaWardrobe.TempC.HasValue && HatabaWardrobe.TempC.Value < 17, late = DateTime.Now.Hour >= 22 || DateTime.Now.Hour < 6;
                why = cold && rnd.Next(2) == 0 ? "cold" : (late || life == "sleepy") && rnd.Next(2) == 0 ? "sleepy" : life == "bored" && rnd.Next(2) == 0 ? "bored" : hideReasons[rnd.Next(hideReasons.Length)];
            }
            hideWhy = why; hideFor = (20 + rnd.Next(40)) * 20; move = Move.Hide; moveT = 0; vig = null;
            if (!bubble.Visible && Chatty)
                bubble.Say(why == "shy" ? Hataba.Pick("Don't look at me… *hides*", "Too shy today 🙈", "I'll just be down here…")
                    : why == "sleepy" ? Hataba.Pick("So sleepy… just a little nap down here. 😴", "*yawn* Wake me if you need me.", "Five minutes… 💤")
                    : why == "cold" ? Hataba.Pick("Brrr, it's cold! Hiding from the draft. 🥶", "Too cold… I'm staying under here.", "*shivers* Brrr.")
                    : Hataba.Pick("Nothing to do… I'll hide for a bit.", "Hide and seek! Find me. 🙈", "Back soon, doctor."), 3);
        }

        /// <summary>Back up (he was found, or something needs him).</summary>
        public void StopHide() { if (move == Move.Hide) { move = Move.None; peek = 0; } }

        void StepHide(out int hop, out bool flip)
        {
            hop = 0; flip = false;
            int deep = 24, eyes = 14;                        // 24: only the top of his head shows; 14: his eyes peek over the edge
            int up = hideFor - 12;                           // last 12 ticks: back up
            if (moveT < 12) peek = moveT * deep / 12;
            else if (moveT >= up) peek = Math.Max(0, deep - (moveT - up) * deep / 12);
            else
            {
                // peeks out now and then to see if the doctor is looking
                int c = (moveT - 12) % 260;
                bool peeking = hideWhy != "sleepy" && c > 200 && c < 240;
                int target = peeking ? eyes : deep;
                peek = peek < target ? Math.Min(target, peek + 2) : Math.Max(target, peek - 2);
                if (hideWhy == "cold") hop = (moveT / 2) % 2;    // shivering
            }
            if (moveT > hideFor) { peek = 0; move = Move.None; nextHide = DateTime.Now.AddSeconds(150 + rnd.Next(300)); }
        }

        void HideFace(ref string face, ref string[] props, ref bool flip)
        {
            if (move != Move.Hide) return;
            switch (hideWhy)
            {
                case "shy": face = "shy"; break;
                case "sleepy": face = peek > 20 ? "sleep" : "sleepy"; props = new[] { (t / 14) % 2 == 0 ? "z1" : "z2" }; break;
                case "cold": face = "sad"; props = new[] { "scarf" }; break;
                default: face = "bored"; flip = (t / 40) % 2 == 0; break;
            }
        }

        /// <summary>A short reaction (hop, sweat, party…) without saying anything.</summary>
        public void React(HatabaMood m, bool sound = false) { mood = m; moodUntil = DateTime.Now.AddSeconds(3.5); if (sound) HatabaSound.Mood(m); }

        public void OpenChat()
        {
            if (chat == null || chat.IsDisposed) { chat = new HatabaChat(this, Context); chat.PlaceNear(Host); chat.Show(Host); }
            else { chat.Show(); chat.Activate(); }
        }

        public void Remember(string text, HatabaMood m) { pending = text; pendingMood = m; }

        public void SetMood(HatabaMood m) { restMood = m; if (DateTime.Now >= moodUntil) mood = m; }

        public void Speak(string text, HatabaMood m, int seconds, string kind = null)
        {
            lastText = text; lastMood = m;
            if (kind != null && waitText == text) waitText = null;
            StopHide();                                       // something to say: he comes back up
            mood = m; moodUntil = DateTime.Now.AddSeconds(Math.Min(seconds, 4));
            if (!Visible) { pending = text; pendingMood = m; return; }
            HatabaSound.Talk(text, m);
            bubble.Say(text, seconds, kind);
        }

        // ---- a note kept for when you click him (quiet, or napping): a small gold dot on him, no words, no sound
        string waitText, waitKind; HatabaMood waitMood; DateTime waitAt;
        public void Wait(string text, HatabaMood m, string kind)
        {
            waitText = text; waitKind = kind; waitMood = m; waitAt = DateTime.Now;
            lastText = text; lastMood = m;
        }
        /// <summary>Self-test: a picture of one of his notes.</summary>
        internal void NoteShot(string kind, string text, HatabaMood m, string path)
        {
            lastMood = m; bubble.Say(text, 30, kind); bubble.ShowAll();
            using (var b = new Bitmap(bubble.Width, bubble.Height)) { bubble.DrawToBitmap(b, new Rectangle(Point.Empty, bubble.Size)); b.Save(path); }
            bubble.Hide();
        }
        /// <summary>His kept note, if it is still fresh (20 minutes).</summary>
        public string Note { get { return waitText != null && DateTime.Now - waitAt < TimeSpan.FromMinutes(20) ? waitText : null; } }
        public string NoteKind { get { return Note != null ? waitKind : null; } }
        public void ClearNote() { waitText = null; }

        /// <summary>A note of his own (the sensor, chit-chat), said or kept by the same rules as Hataba.Say.</summary>
        void Notice(string kind, string text, int seconds)
        {
            string how = Hataba.Decide(kind);
            if (how == "drop") return;
            if (how == "wait") { Wait(text, HatabaMood.Idle, kind); return; }
            if (!bubble.Visible) bubble.Say(text, seconds, kind);
        }

        /// <summary>Viewer: he was dropped on the X-ray at this screen point (true: the window handled it).</summary>
        public Func<Point, bool> DroppedAt;

        // ================================================================ poking him: he decides how he takes it
        readonly List<DateTime> pokes = new List<DateTime>();
        string temper = "";                    // angry, shy, ticklish, dramatic: he picks one for each round of poking
        DateTime sulkUntil = DateTime.MinValue;
        readonly List<DateTime> bother = new List<DateTime>();   // every click, for "you keep clicking me"
        DateTime fireCalm = DateTime.MinValue;                   // no new fire before this
        static string todays; static DateTime todaysDay;

        /// <summary>His mood of the day (changes by itself every day), which he leans to when poked.</summary>
        static string Todays
        {
            get
            {
                if (todays == null || todaysDay != DateTime.Today)
                {
                    var all = new[] { "angry", "shy", "ticklish", "dramatic" };
                    todays = all[new Random(DateTime.Today.DayOfYear * 7 + DateTime.Today.Year).Next(all.Length)]; todaysDay = DateTime.Today;
                }
                return todays;
            }
        }

        /// <summary>Shows one of his faces (angry, shy…) for a few seconds, with props and a hop.</summary>
        void Act(string face, int frames, int hop = 0, bool flip = false, params string[] props)
        {
            moodUntil = DateTime.Now; vigName = "poke"; vigT = 0; move = Move.None;
            vig = i => i > frames ? new Beat(null) : new Beat(face, hop > 0 ? (i / 3) % 2 * hop : 0, flip, props);
        }

        /// <summary>True when the click was a poke he reacted to (so he doesn't also talk about the X-ray).</summary>
        bool Poked()
        {
            var now = DateTime.Now;
            bother.RemoveAll(d => (now - d).TotalSeconds > 8);
            bother.Add(now);
            if (bother.Count >= 9 && now >= fireCalm) { Rage(); return true; }
            if (now < sulkUntil)
            {
                Act("angry", 30, 0, true);
                if (!bubble.Visible) bubble.Say(Hataba.Pick("Hmph.", "I'm not talking to you.", "…", "Still upset. 😤"), 2);
                return true;
            }
            pokes.RemoveAll(d => (now - d).TotalSeconds > 6);
            if (pokes.Count == 0)
            {
                // a new round: he picks how he feels about it, mostly today's mood, sometimes another
                var all = new[] { "angry", "shy", "ticklish", "dramatic" };
                temper = rnd.Next(3) < 2 ? Todays : all[rnd.Next(all.Length)];
                if (life == "sleepy" || life == "bored") temper = rnd.Next(2) == 0 ? "angry" : temper;
            }
            pokes.Add(now);
            int n = pokes.Count;
            if (n < 3) return false;
            if (n > 3 && rnd.Next(8) == 0) temper = new[] { "angry", "shy", "ticklish", "dramatic" }[rnd.Next(4)];   // changes his mind
            string say = null;
            switch (temper)
            {
                case "angry":
                    if (n == 3) { Act("angry", 50); HatabaSound.Mood(HatabaMood.Alert); say = Hataba.Pick("Hey! I'm working here.", "Do you mind?", "Watch the enamel!"); }
                    else if (n == 5) { Act("angry", 60, 2); DoMove("Jump", false); HatabaSound.Mood(HatabaMood.Shock); say = Hataba.Pick("Stop poking me! 😠", "Okay, now I'm angry!", "I bite, you know."); }
                    else if (n >= 7 && now >= fireCalm) { Rage(); return true; }
                    else if (n >= 7) { Act("angry", 80, 0, true); sulkUntil = now.AddSeconds(12); pokes.Clear(); HatabaSound.Sad(); say = Hataba.Pick("That's it. I'm not talking to you. 😤", "Hmph! Turning my back on you.", "Fine! Find another assistant!"); }
                    else Act("angry", 30);
                    break;
                case "shy":
                    if (n == 3) { Act("shy", 60); HatabaSound.Mood(HatabaMood.Love); say = Hataba.Pick("Oh… h-hi. 😳", "W-what is it?", "You're making me nervous…"); }
                    else if (n == 5) { Act("shy", 70); DoMove("Peek", false); say = Hataba.Pick("Don't look at me!", "*hides*", "I'm blushing, stop it!"); }
                    else if (n >= 7) { Act("shy", 80, 0, false, "heart"); pokes.Clear(); say = Hataba.Pick("Okay okay… I like you too. 💕", "You're so annoying… and nice. 😳", "*blushes in Arabic*"); }
                    else Act("shy", 30);
                    break;
                case "ticklish":
                    if (n == 3) { Act("happy", 50, 2); HatabaSound.Mood(HatabaMood.Happy); say = Hataba.Pick("Hehe, that tickles!", "Hihi! Not there!", "Stop, I'm ticklish!"); }
                    else if (n == 5) { DoMove("Dance", false); HatabaSound.Mood(HatabaMood.Party); say = Hataba.Pick("Hahaha stop! 😂", "I can't — hahaha!", "Mercy! Mercy!"); }
                    else if (n >= 7) { Act("sweat", 70, 1); pokes.Clear(); say = Hataba.Pick("I can't breathe… 😂", "You win, you win!", "Okay… I need water."); }
                    else Act("happy", 30, 1);
                    break;
                default:   // dramatic
                    if (n == 3) { Act("shock", 40, 3); HatabaSound.Mood(HatabaMood.Shock); say = Hataba.Pick("Ow!", "Ouch! That's my crown!", "Aah! Careful!"); }
                    else if (n == 5) { Act("sweat", 60); say = Hataba.Pick("Doctor… I think you cracked my enamel.", "I need an X-ray. Now.", "Call an endodontist!"); }
                    else if (n >= 7) { Act("sleep", 70); pokes.Clear(); HatabaSound.Sad(); say = Hataba.Pick("*faints* …", "Tell my roots… I loved them…", "Goodbye, cruel world… 💀"); }
                    else Act("sweat", 30);
                    break;
            }
            if (say != null) bubble.Say(say, 3);
            return true;
        }

        /// <summary>You kept clicking him: he's furious, flames rise up the window for a few seconds, then he sulks.</summary>
        void Rage()
        {
            var now = DateTime.Now;
            bother.Clear(); pokes.Clear();
            fireCalm = now.AddSeconds(20); sulkUntil = now.AddSeconds(15);
            Act("angry", 120, 3, false, "flames");
            HatabaSound.Mood(HatabaMood.Shock);
            HatabaFire.Burst(Host, this, bubble);
            bubble.Say(Hataba.Pick("THAT'S IT! 🔥🔥🔥", "You want fire? Here's fire! 🔥", "I'm so angry I'm on FIRE! 😡🔥", "Stop clicking me!! 🔥", "Do I look like a button to you?! 🔥"), 4);
        }

        DateTime nextClean = DateTime.Now.AddMinutes(40);

        /// <summary>He wipes the screen clean: smudges appear, a cloth sweeps them off, sparkles. Never over the X-ray.</summary>
        public void CleanScreen(bool asked)
        {
            if (Host == null || Host.IsDisposed) return;
            if (!HatabaWipe.Start(Host, AvoidOnScreen(), this, bubble))
            {
                if (asked) bubble.Say("Screen cleaning is off. Right-click me → Hataba's settings → Screen cleaning turns it on.", 5);
                return;
            }
            nextClean = DateTime.Now.AddMinutes(45 + rnd.Next(60));
            StopHide();
            int frames = 100;
            moodUntil = DateTime.Now; vigName = "clean"; vigT = 0; move = Move.None;
            vig = i => i > frames ? new Beat(null) : new Beat(i > frames - 15 ? "party" : "happy", (i / 4) % 2, false, (i / 4) % 2 == 0 ? "cloth1" : "cloth2");
            if (asked || Chatty)
                bubble.Say(Hataba.Pick("Hold on, this screen is filthy! 🧽", "Who left fingerprints everywhere? 🧽", "Cleaning time! ✨", "Let me polish that for you. 🧽", "Squeaky clean in 3… 2… 1… ✨"), 3);
        }

        void Clicked()
        {
            if (Hataba.Dnd) { ShowCard(); return; }            // napping: his card (with Wake up), no fuss
            if (move == Move.Hide)
            {
                string why = hideWhy; StopHide(); React(HatabaMood.Shock); DoMove("Jump", false);
                Speak(why == "shy" ? "Eek! You found me! 🙈" : why == "sleepy" ? "Huh? I'm up, I'm up!" : why == "cold" ? "Okay, okay, I'm out. Still cold though! 🥶" : "You found me! My turn to seek?", HatabaMood.Shock, 4);
                return;
            }
            if (life != "asleep" && Poked()) return;
            if (life == "asleep") { life = "awake"; lifeCheck = DateTime.Now.AddSeconds(30); React(HatabaMood.Shock); DoMove("Jump"); Speak("Wha—?! I wasn't sleeping! …okay, maybe a little.", HatabaMood.Shock, 4); return; }
            ShowCard();
        }

        // ---- his card: what he has for you, today's X-rays and retakes, how often he's right, Quiz / Do Not Disturb / Chat
        HatabaCard card;
        public void ShowCard()
        {
            if (card != null && !card.IsDisposed && card.Visible) { card.Close(); return; }
            bubble.Hide();
            card = new HatabaCard(this);
            card.Show(Host);
        }
        internal string WhatNowText() { try { return WhatNow != null ? WhatNow() : null; } catch { return null; } }

        /// <summary>"What do you see?": he tells you about the X-ray or patient on screen.</summary>
        public void SayWhatNow()
        {
            if (Note != null) { var n = Note; var k = NoteKind; ClearNote(); Speak(n, waitMood, 12, k); return; }
            string say = WhatNow != null ? WhatNow() : null;
            if (string.IsNullOrEmpty(say)) say = lastText;
            if (string.IsNullOrEmpty(say) || (bubble.Visible && bubble.Text == say)) say = Hataba.Tips[tipIx++ % Hataba.Tips.Length];
            Speak(say, say == lastText ? (lastMood == HatabaMood.Wave ? HatabaMood.Happy : lastMood) : HatabaMood.Happy, 10);
        }

        DateTime lastHover = DateTime.MinValue; int hoverN;
        /// <summary>The mouse comes over him: a happy face and a little hop (or a wave, a spin…), at most every 3 seconds.</summary>
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (dragging || (DateTime.Now - lastHover).TotalSeconds < 3) return;
            lastHover = DateTime.Now; hoverN++;
            var moods = new[] { HatabaMood.Happy, HatabaMood.Love, HatabaMood.Wave, HatabaMood.Happy, HatabaMood.Shock };
            React(moods[rnd.Next(moods.Length)]);
            if (move == Move.None) { var mv = new[] { Move.Jump, Move.Jump, Move.Wave, Move.Spin, Move.Look }[rnd.Next(5)]; move = mv; moveT = 0; }
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { dragging = true; moved = false; downAt = Cursor.Position; downLoc = Location; }
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                var c = Cursor.Position; int dx = c.X - downAt.X, dy = c.Y - downAt.Y;
                if (Math.Abs(dx) + Math.Abs(dy) > 4) moved = true;
                if (moved) { Location = new Point(downLoc.X + dx, downLoc.Y + dy); basePos = Location; bubble.Place(); }
            }
            base.OnMouseMove(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging && e.Button == MouseButtons.Left)
            {
                dragging = false;
                if (moved)
                {
                    // viewer: dropped on the X-ray, he looks at that spot (the window shows what he can do there)
                    if (DroppedAt != null) { var at = Cursor.Position; try { DroppedAt(at); } catch (Exception ex) { Log.Write("Hataba drop", ex); } }
                    // he never stays in the way: walk to the nearest corner
                    var a = AreaOnScreen();
                    var mid = new Point(Location.X + Width / 2, Location.Y + Height / 2);
                    string c = (mid.Y < a.Top + a.Height / 2 ? "T" : "B") + (mid.X < a.Left + a.Width / 2 ? "L" : "R");
                    Corner = c; c = Corner;                      // the viewer keeps him top-right
                    walkTo = CornerPos(c);
                    var d = Math.Abs(walkTo.X - Location.X) + Math.Abs(walkTo.Y - Location.Y);
                    if (d > 4 * K) { walking = true; basePos = Location; if (!bubble.Visible && Chatty) bubble.Say(Hataba.Pick("I'll stand over here, out of your way.", "Moving to the corner so you can see!", "Corner it is!"), 3); }
                    else Place();
                }
                else Clicked();
            }
            base.OnMouseUp(e);
        }

        void Animate()
        {
            t++;
            if (t % 4 == 0 && !dragging && Visible && Avoid != null)   // the X-ray just appeared: be beside it straight away (no walk over it)
            {
                bool has = !AvoidOnScreen().IsEmpty;
                if (has && !hadPic) { Place(); hadPic = true; return; }
                hadPic = has;
            }
            if (t % 10 == 0 && !walking && !dragging && Visible)   // the window, panels or zoom changed: walk to his spot
            {
                var p = CornerPos(Corner);
                if (Math.Abs(p.X - basePos.X) + Math.Abs(p.Y - basePos.Y) > 6 * K) { walkTo = p; walking = true; }
            }
            var now = DateTime.Now;
            if (now >= moodUntil && mood != restMood) mood = restMood;
            if (now >= nextBlink) { blinkEnd = now.AddMilliseconds(140); nextBlink = now.AddMilliseconds(2500 + (t * 7919 % 3000)); }
            // he used to redraw his whole see-through window 20 times a second, always; that is what made the app laggy.
            // Hidden or minimised: no drawing. Standing still: about 5 times a second. Moving, talking, blinking: full speed.
            if (Host.WindowState == FormWindowState.Minimized) return;
            bool lively = walking || dragging || mood != restMood || now < blinkEnd || (bubble != null && bubble.Visible);
            if (!lively && t % (Light.On ? 20 : 4) != 0) return;     // light mode (slower PC): about once a second
            if (lively && Light.On && t % 2 != 0) return;              // … and 10 times a second while he moves
            Render();
        }

        void Render()
        {
            if (!IsHandleCreated || Width < 4) return;
            // retro stepping: a one-pixel hop now and then, quick hops when happy or waving
            float bob = mood == HatabaMood.Party ? ((t / 2) % 3 == 0 ? 2 : (t / 2) % 3 == 1 ? 1 : 0) : mood == HatabaMood.Shock ? (t % 2) : mood == HatabaMood.Wave || mood == HatabaMood.Happy || mood == HatabaMood.Love ? ((t / 4) % 2) : ((t / 12) % 8 == 0 ? 1 : 0);
            float wave = mood == HatabaMood.Wave ? (float)(0.5 + 0.5 * Math.Sin(t * 0.45)) : 0f;
            int mh; bool flip; StepMove(out mh, out flip);
            if (mh > 0) bob = mh;
            var wear = HatabaWardrobe.Now(mood);
            // his life: asleep, sleepy, bored, sick, sad… and little scenes (reading, coffee, music…)
            string face = null; string[] props = null;
            Live(ref face, ref props, ref bob, ref flip);
            HideFace(ref face, ref props, ref flip);
            if (mood != HatabaMood.Party)
            {
                string sig = string.Join(",", wear);
                if (lastWear != null && sig != lastWear && Hataba.IsFront(Host))
                {
                    string news = wear.Contains("sheep") ? "Eid al-Adha Mubarak, doctor! 🐑" : wear.Contains("balloons") ? "Eid Mubarak, doctor! Kahk for everyone! 🎈" : wear.Contains("taqiya") ? "Ramadan Kareem, doctor! 🌙" : wear.Contains("crescent") && !(lastWear ?? "").Contains("crescent") ? "Ramadan nights, doctor! 🌙" : wear.Contains("umbrella") ? "It's raining in Damietta — got my umbrella! ☂" : wear.Contains("beanie") ? "Brrr, it's cold today. Beanie on!"
                        : wear.Contains("nightcap") ? "Getting late, doctor… nightcap time. 🌙" : wear.Contains("sunglasses") ? "Hot and sunny out there — shades on! 😎"
                        : wear.Contains("santa") ? "Happy New Year season! 🎅" : wear.Contains("fanoos") ? "Ramadan Kareem! 🏮" : wear.Contains("scrubs") ? "Clinic time — scrubs on!" : wear.Contains("crown") ? "Three right answers in a row — I earned a crown! 👑" : null;
                    if (news != null && !bubble.Visible && Chatty) bubble.Say(news, 6);
                }
                lastWear = sig;
            }
            using (var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    int pz = Math.Max(1, Width / HatabaArt.CW);
                    if (peek > 0) g.SetClip(new Rectangle(0, 0, Width, Height - 2 * pz));
                    var all = props == null ? wear : wear.Concat(props.Where(p => p != null)).ToArray();
                    bool talk = bubble.Visible && DateTime.Now < bubble.TalkUntil && (t / 3) % 2 == 0;   // mouth moves with his chirps
                    HatabaArt.Draw(g, new RectangleF(0, peek * pz, Width, Height), mood, DateTime.Now < blinkEnd, LookAtMouse(pz), bob, 0, false, all, flip, face, talk);
                    if (Note != null && !bubble.Visible && peek == 0)
                    {
                        // he has a note for you: a small square gold dot by his head (click him to read it)
                        int d = 3 * pz, x0 = Width - d - pz, y0 = pz;
                        if (HatabaSmooth.On)
                        {
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            using (var wb = new SolidBrush(Color.White)) g.FillEllipse(wb, x0 - pz / 2f, y0 - pz / 2f, d + pz, d + pz);
                            using (var gb = new SolidBrush(Color.FromArgb(214, 160, 48))) g.FillEllipse(gb, x0, y0, d, d);
                        }
                        else
                        {
                            using (var k = new SolidBrush(Color.FromArgb(38, 30, 28))) g.FillRectangle(k, x0 - pz, y0 - pz, d + 2 * pz, d + 2 * pz);
                            using (var gb = new SolidBrush(Color.FromArgb(214, 176, 72))) g.FillRectangle(gb, x0, y0, d, d);
                        }
                    }
                }
                SetBits(bmp);
            }
        }

        /// <summary>Which way the mouse is from his eyes (a unit vector), or nothing when it's on his face or he's being dragged.</summary>
        PointF LookAtMouse(int pz)
        {
            if (dragging || !Visible) return PointF.Empty;
            var c = Cursor.Position;
            float ex = (basePos.IsEmpty ? Left : basePos.X) + walkDx + (HatabaArt.OX + 12) * pz;
            float ey = (basePos.IsEmpty ? Top : basePos.Y) + (HatabaArt.OY + 13 + peek) * pz;
            float dx = c.X - ex, dy = c.Y - ey, d = (float)Math.Sqrt(dx * dx + dy * dy);
            return d < 5 * pz ? PointF.Empty : new PointF(dx / d, dy / d);
        }

        // ---- per-pixel see-through window
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; public SIZE(int x, int y) { cx = x; cy = y; } }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; public POINT(int a, int b) { x = a; y = b; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLEND pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

        void SetBits(Bitmap bmp)
        {
            IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hb = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hb = bmp.GetHbitmap(Color.FromArgb(0)); old = SelectObject(mem, hb);
                var size = new SIZE(bmp.Width, bmp.Height); var src = new POINT(0, 0); var top = new POINT((basePos.IsEmpty ? Left : basePos.X) + walkDx, basePos.IsEmpty ? Top : basePos.Y);
                var bl = new BLEND { Op = 0, Flags = 0, Alpha = 255, Format = 1 };
                UpdateLayeredWindow(Handle, screen, ref top, ref size, mem, ref src, 0, ref bl, 2 /*ULW_ALPHA*/);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
                if (hb != IntPtr.Zero) { SelectObject(mem, old); DeleteObject(hb); }
                DeleteDC(mem);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tick.Dispose(); if (!bubble.IsDisposed) bubble.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>Hataba's speech bubble, retro style: square box, thick border, hard shadow, words typed out.</summary>
    public class HatabaBubble : Form
    {
        readonly HatabaBuddy buddy;
        readonly Timer hide = new Timer(), type = new Timer { Interval = 18 };
        string text = ""; int shown;
        /// <summary>Until when his mouth moves (about as long as his chirps last).</summary>
        public DateTime TalkUntil;
        static readonly Font mono = new Font("Consolas", 10.5f, FontStyle.Bold);
        static readonly Font head = new Font("Consolas", 8.5f, FontStyle.Bold);
        public HatabaBubble(HatabaBuddy b)
        {
            buddy = b;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(38, 30, 28); DoubleBuffered = true; Cursor = Cursors.Hand;
            hide.Tick += (s, e) => { hide.Stop(); Hide(); };
            type.Tick += (s, e) => { shown = Math.Min(text.Length, shown + 2); Invalidate(); if (shown >= text.Length) type.Stop(); };
            MouseClick += (s, e) =>
            {
                if (kind != null && upBox.Contains(e.Location)) { Thumb(true); return; }
                if (kind != null && downBox.Contains(e.Location)) { Thumb(false); return; }
                if (kind != null && okBox.Contains(e.Location)) { Hide(); return; }
                if (shown < text.Length) { shown = text.Length; Invalidate(); } else Hide();
            };
            MouseMove += (s, e) => { Cursor = kind != null && (okBox.Contains(e.Location) || upBox.Contains(e.Location) || downBox.Contains(e.Location)) ? Cursors.Hand : Cursors.Default; };
        }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000; return cp; } }
        protected override bool ShowWithoutActivation { get { return true; } }
        public new string Text { get { return text; } }
        float K { get { return buddy.Host.DeviceDpi / 96f; } }
        int P(float v) { return (int)Math.Round(v * K); }

        internal void ShowAll() { type.Stop(); shown = text.Length; }
        public DateTime ShownAt { get; private set; }

        public void Say(string s, int seconds, string kind = null)
        {
            try { this.kind = kind; SayNow(s ?? "", seconds); }
            catch (Exception ex) { Log.Write("Hataba's bubble", ex); }
        }

        // 👍 / 👎 on a note he made by himself: he learns which kinds of note you want
        string kind;
        Rectangle upBox, downBox, okBox;
        const int HeadH = 40, FaceW = 84; int noteH; bool face;
        HatabaMood NoteMood { get { return buddy.LastMood; } }
        /// <summary>The big word on top of a note, by its kind.</summary>
        string NoteTitle()
        {
            switch (kind)
            {
                case "findings": return NoteMood == HatabaMood.Alert || NoteMood == HatabaMood.Shock ? "LOOK HERE" : "I READ IT";
                case "online": return "SECOND LOOK"; case "newxray": return "NEW X-RAY"; case "unfiled": return "IN THE INBOX";
                case "autofix": return "TURNED IT"; case "turnask": return "TURN IT?"; case "study": return "STUDY TIME"; case "quiz": return "QUIZ TIME";
                case "sensor": return "THE SENSOR"; default: return "HATABA";
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.None;
            if (HatabaSmooth.On) { PaintSmooth(g); return; }
            int sh = P(5), tail = P(12), bw = Width - sh, bh = Height - sh - tail, bd = P(4);
            bool alert = kind == "sensor" || NoteTitle() == "LOOK HERE"; Color top = alert ? Color.FromArgb(214, 52, 60) : Retro.Green;
            g.Clear(Retro.Ink); Retro.Fill(g, Retro.Paper, new Rectangle(bd, bd, bw - 2 * bd, bh - 2 * bd));
            Retro.Fill(g, top, new Rectangle(bd, bd, bw - 2 * bd, P(HeadH) - 2 * bd)); Retro.Fill(g, Retro.Ink, new Rectangle(0, P(HeadH) - bd, bw, bd));
            int tx = bw - P(46), step = P(4);
            for (int i = 0; i < 2; i++) Retro.Fill(g, Retro.Paper, new Rectangle(tx + bd + i * step, bh - bd + i * step - step, P(16) - i * step - 2 * bd, step + (i == 0 ? bd : 0)));
            string title = NoteTitle(); int px = Math.Max(1, P(3)); while (px > 1 && Retro.Width(title, px) > bw - P(28)) px--;
            Retro.Text(g, title, P(14), bd + (P(HeadH) - 2 * bd - 7 * px) / 2, px, Color.White, Theme.Mix(top, Color.Black, 0.4));
            if (face) HatabaArt.Draw(g, new RectangleF(P(10), P(HeadH), P(FaceW - 8), P(78)), alert ? HatabaMood.Alert : NoteMood == HatabaMood.Think ? HatabaMood.Think : HatabaMood.Happy, false, PointF.Empty, 0, 0, false, kind == "newxray" || kind == "autofix" || kind == "turnask" ? new[] { "film" } : null);
            int x = P(14) + (face ? P(FaceW) : 0);
            TextRenderer.DrawText(g, text.Substring(0, Math.Min(shown, text.Length)) + (shown < text.Length ? "█" : ""), mono, new Rectangle(x, P(HeadH + 8), bw - x - P(12), noteH), Retro.Ink, TextFormatFlags.WordBreak | TextFormatFlags.Left);
            upBox = downBox = okBox = Rectangle.Empty;
            if (kind == null) return;
            int y = P(HeadH) + noteH + P(4), h = P(28);
            okBox = new Rectangle(x, y, P(76), h); upBox = new Rectangle(okBox.Right + P(8), y, P(34), h); downBox = new Rectangle(upBox.Right + P(6), y, P(34), h);
            Retro.Button(g, okBox, "GOT IT", head, Retro.Go, Color.White, P(3)); Retro.Button(g, upBox, "👍", head, Retro.Grey, Retro.Ink, P(3)); Retro.Button(g, downBox, "👎", head, Retro.Grey, Retro.Ink, P(3));
        }
        // ---- the Smooth style: a soft white box with round corners, same places as the pixel one
        static Font Words { get { return HatabaSmooth.On ? Theme.UiFont : mono; } }
        GraphicsPath SoftShape(float inset)
        {
            int tail = P(12), bw = Width - P(5), bh = Height - P(5) - tail; float tx = bw - P(46), y = bh - inset;
            var p = Theme.Round(new RectangleF(inset, inset, bw - 2 * inset, bh - 2 * inset), P(16) - inset);
            p.FillMode = FillMode.Winding;
            p.AddPolygon(new[] { new PointF(tx + inset, y - 1), new PointF(tx + P(18) - inset, y - 1), new PointF(tx + P(14) - inset / 2, y + tail - inset) });
            return p;
        }
        static void Pill(Graphics g, Rectangle r, string text, Color back, Color fore)
        {
            using (var p = Theme.Round(r, r.Height / 2f)) using (var b = new SolidBrush(back)) g.FillPath(b, p);
            TextRenderer.DrawText(g, text, Theme.Bold, r, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
        void PaintSmooth(Graphics g)
        {
            bool alert = kind == "sensor" || NoteTitle() == "LOOK HERE"; Color red = Color.FromArgb(190, 44, 52), paper = Color.FromArgb(255, 253, 248), soft = Color.FromArgb(234, 238, 231);
            int bw = Width - P(5); string t = NoteTitle(); t = t == "HATABA" ? "Hataba" : t.Substring(0, 1) + t.Substring(1).ToLowerInvariant().Replace("x-ray", "X-ray").Replace("i read", "I read");
            g.Clear(Theme.Mix(Retro.Green, Color.White, 0.55)); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = SoftShape(P(1))) using (var b = new SolidBrush(paper)) { p.FillMode = FillMode.Winding; g.FillPath(b, p); }
            int x = P(14) + (face ? P(FaceW) : 0);
            TextRenderer.DrawText(g, t, Theme.Bold, new Rectangle(x, P(10), bw - x - P(12), P(HeadH - 10)), alert ? red : Retro.Green, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            if (face) HatabaArt.Draw(g, new RectangleF(P(10), P(18), P(FaceW - 6), P(88)), alert ? HatabaMood.Alert : NoteMood == HatabaMood.Think ? HatabaMood.Think : HatabaMood.Happy, false, PointF.Empty, 0, 0, false, kind == "newxray" || kind == "autofix" || kind == "turnask" ? new[] { "film" } : null);
            TextRenderer.DrawText(g, text.Substring(0, Math.Min(shown, text.Length)), Words, new Rectangle(x, P(HeadH), bw - x - P(12), noteH), Color.FromArgb(38, 48, 42), TextFormatFlags.WordBreak | TextFormatFlags.Left);
            upBox = downBox = okBox = Rectangle.Empty;
            if (kind == null) return;
            int y = P(HeadH) + noteH + P(4), h = P(30);
            okBox = new Rectangle(x, y, P(76), h); upBox = new Rectangle(okBox.Right + P(8), y, P(38), h); downBox = new Rectangle(upBox.Right + P(6), y, P(38), h);
            Pill(g, okBox, "Got it", Retro.Green, Color.White); Pill(g, upBox, "👍", soft, Retro.Ink); Pill(g, downBox, "👎", soft, Retro.Ink);
        }
        void Thumb(bool up)
        {
            string k = kind; if (k == null) return;
            Hataba.SetVote(k, up ? 1 : -1);
            Say(up ? "👍 Thanks — I'll keep telling you " + Hataba.KindName(k) + ", even when I'm quiet."
                   : "👎 Okay — no more " + Hataba.KindName(k) + ". Settings → Hataba brings it back.", 4);
        }

        void SayNow(string s, int seconds)
        {
            if (IsDisposed || buddy.IsDisposed || buddy.Host == null || buddy.Host.IsDisposed) return;
            text = s; shown = 0; ShownAt = DateTime.Now;
            TalkUntil = DateTime.Now.AddMilliseconds(Math.Max(700, Math.Min(2500, (s ?? "").Length * 30)));
            int w = P(kind != null ? 380 : 340);
            var gut = buddy.Gutter();
            if (!gut.IsEmpty && gut.Width >= P(170)) w = Math.Min(w, gut.Width - P(4));          // as wide as the black strip beside the X-ray
            using (var g = CreateGraphics())
            {
                // title and his face; a note of his own (kind) has buttons too
                face = w >= P(260);
                var sz = TextRenderer.MeasureText(g, s, Words, new Size(w - P(32) - (face ? P(FaceW) : 0), 1000), TextFormatFlags.WordBreak);
                noteH = Math.Max(sz.Height + P(8), face ? P(82) : 0);
                Size = new Size(w, P(HeadH) + noteH + P(kind != null ? 46 : 12) + P(20));
            }
            Region = Shape();
            Place();
            if (!Visible) Show(buddy.Host);
            Invalidate();
            type.Start();
            hide.Stop(); hide.Interval = Math.Max(3, seconds) * 1000 + text.Length * 9; hide.Start();
        }

        // square box with a stepped (pixel) tail, plus room for the hard shadow
        Region Shape()
        {
            if (HatabaSmooth.On) using (var p = SoftShape(0)) return new Region(p);
            int sh = P(5), tail = P(12), bw = Width - sh, bh = Height - sh - tail;
            var r = new Region(new Rectangle(0, 0, bw, bh));
            r.Union(new Rectangle(sh, sh, bw, bh));                                   // shadow
            int tx = bw - P(46), step = P(4);
            for (int i = 0; i < 3; i++) r.Union(new Rectangle(tx + i * step, bh + i * step - step, P(16) - i * step + sh, step + sh));
            return r;
        }

        public void Place()
        {
            if (buddy.IsDisposed) return;
            var scr = Screen.FromControl(buddy).WorkingArea;
            var b = buddy.Bounds; int w = Width, h = Height, m = P(6);
            var pic = buddy.AvoidOnScreen();
            if (!pic.IsEmpty) pic.Inflate(P(8), P(8));
            // places to try, nearest him first: above, below, left, right of him, then beside the X-ray, then the screen's corners
            var gut = buddy.Gutter();
            var tries = new List<Point>();
            if (!gut.IsEmpty && gut.Width >= w) tries.Add(new Point(gut.Right - w, b.Bottom + P(4)));      // under him, in the black strip
            tries.AddRange(new[]
            {
                new Point(b.Left + b.Width / 2 - w + P(46), b.Top - h + P(10)),
                new Point(b.Left + b.Width / 2 - w + P(46), b.Bottom + P(4)),
                new Point(b.Left - w - m, b.Top + b.Height / 2 - h / 2),
                new Point(b.Right + m, b.Top + b.Height / 2 - h / 2),
            });
            if (!pic.IsEmpty)
            {
                int cy = b.Top + b.Height / 2 - h / 2, cx = b.Left + b.Width / 2 - w / 2;
                tries.Add(new Point(pic.Right + m, cy)); tries.Add(new Point(pic.Left - w - m, cy));
                tries.Add(new Point(cx, pic.Top - h - m)); tries.Add(new Point(cx, pic.Bottom + m));
                tries.Add(new Point(pic.Right + m, scr.Top + m)); tries.Add(new Point(pic.Left - w - m, scr.Top + m));
                tries.Add(new Point(pic.Right + m, scr.Bottom - h - m)); tries.Add(new Point(pic.Left - w - m, scr.Bottom - h - m));
            }
            Point best = Point.Empty; double bestScore = double.MaxValue;
            var him = new Point(b.Left + b.Width / 2, b.Top + b.Height / 2);
            foreach (var t in tries)
            {
                int x = Math.Max(scr.Left + 4, Math.Min(scr.Right - w - 4, t.X)), y = Math.Max(scr.Top + 4, Math.Min(scr.Bottom - h - 4, t.Y));
                var r = new Rectangle(x, y, w, h);
                double cover = pic.IsEmpty ? 0 : Area(Rectangle.Intersect(r, pic));
                double onHim = Area(Rectangle.Intersect(r, b));
                double dist = Math.Sqrt(Math.Pow(x + w / 2 - him.X, 2) + Math.Pow(y + h / 2 - him.Y, 2));
                double score = cover * 1000 + onHim * 10 + dist;      // covering the X-ray is worst, covering him is bad, far away is a little bad
                if (score < bestScore) { bestScore = score; best = new Point(x, y); }
            }
            Location = best;
        }
        static double Area(Rectangle r) { return r.IsEmpty ? 0 : (double)r.Width * r.Height; }

        protected override void Dispose(bool disposing) { if (disposing) { hide.Dispose(); type.Dispose(); } base.Dispose(disposing); }
    }
}
