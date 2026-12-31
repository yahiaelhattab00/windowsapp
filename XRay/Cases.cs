using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ElhattabXRay
{
    /// <summary>One case: how long you worked on a patient. Started by hand or by the first X-ray.</summary>
    public class CaseRecord
    {
        public string PatientId { get; set; }
        public string PatientName { get; set; }
        public string Start { get; set; }          // yyyy-MM-dd HH:mm:ss
        public string End { get; set; }            // "" while running
        public string FirstXray { get; set; }
        public string LastXray { get; set; }
        public int Xrays { get; set; }
        public bool Auto { get; set; }             // started by the first X-ray
        public string PausedAt { get; set; }       // "" unless paused now
        public double PausedSeconds { get; set; }  // time spent paused before PausedAt
        public List<CaseLap> Laps { get; set; }    // laps: by hand (lap key) and at each X-ray
        public CaseRecord() { PatientId = ""; PatientName = ""; Start = Store.Now(); End = ""; FirstXray = ""; LastXray = ""; PausedAt = ""; Laps = new List<CaseLap>(); }

        [ScriptIgnore] public bool Paused { get { return Running && !string.IsNullOrEmpty(PausedAt); } }
        [ScriptIgnore] public DateTime PausedAtTime { get { DateTime d; return Store.TryDateTime(PausedAt, out d) ? d : DateTime.Now; } }
        /// <summary>Time on the clock at the last lap (0 when none).</summary>
        [ScriptIgnore] public TimeSpan LastLapAt { get { return Laps != null && Laps.Count > 0 ? TimeSpan.FromSeconds(Laps[Laps.Count - 1].At) : TimeSpan.Zero; } }
        /// <summary>The lap running now.</summary>
        [ScriptIgnore] public TimeSpan LapNow { get { var t = Length - LastLapAt; return t > TimeSpan.Zero ? t : TimeSpan.Zero; } }

        [ScriptIgnore] public DateTime StartAt { get { DateTime d; return Store.TryDateTime(Start, out d) ? d : DateTime.MinValue; } }
        [ScriptIgnore] public DateTime EndAt { get { DateTime d; return Store.TryDateTime(End, out d) ? d : DateTime.MinValue; } }
        [ScriptIgnore] public bool Running { get { return string.IsNullOrEmpty(End); } }
        /// <summary>Time on the clock: start to end (or now), without the pauses.</summary>
        [ScriptIgnore] public TimeSpan Length
        {
            get
            {
                var e = Running ? (Paused ? PausedAtTime : DateTime.Now) : EndAt;
                var t = e > StartAt ? e - StartAt : TimeSpan.Zero;
                t -= TimeSpan.FromSeconds(PausedSeconds);
                return t > TimeSpan.Zero ? t : TimeSpan.Zero;
            }
        }
        [ScriptIgnore] public TimeSpan XraySpan
        {
            get { DateTime a, b; return Store.TryDateTime(FirstXray, out a) && Store.TryDateTime(LastXray, out b) && b > a ? b - a : TimeSpan.Zero; }
        }
    }

    /// <summary>One lap of a case: the clock time when it ended (seconds, pauses left out) and what it was.</summary>
    public class CaseLap
    {
        public double At { get; set; }
        public string What { get; set; }
        public CaseLap() { What = ""; }
    }

    /// <summary>Case timer and its history (Settings folder\cases.json, kept on this PC).</summary>
    public static class Cases
    {
        static List<CaseRecord> list;
        static readonly object L = new object();
        static string FilePath { get { return Path.Combine(Settings.Dir, "cases.json"); } }
        public static event Action Changed;

        /// <summary>The case timer from the number pad: 5 start or carry on, 4 pause, 6 end, as the F6 / F7 / F8 it stands for
        /// (None: 5 while it already runs, which must not add a lap). With Num Lock off the same keys arrive as Clear and as
        /// arrows without the "extended" bit that the real arrow keys have.</summary>
        public static bool PadKey(System.Windows.Forms.Keys k, IntPtr lParam, out System.Windows.Forms.Keys timer)
        {
            var a = Active;
            return PadKey(k, (lParam.ToInt64() & (1L << 24)) != 0, a != null && !a.Paused, out timer);
        }
        internal static bool PadKey(System.Windows.Forms.Keys k, bool extended, bool ticking, out System.Windows.Forms.Keys timer)
        {
            timer = System.Windows.Forms.Keys.None;
            if (k == System.Windows.Forms.Keys.NumPad5 || k == System.Windows.Forms.Keys.Clear) { if (!ticking) timer = System.Windows.Forms.Keys.F6; return true; }
            if (k == System.Windows.Forms.Keys.NumPad4 || (k == System.Windows.Forms.Keys.Left && !extended)) { timer = System.Windows.Forms.Keys.F7; return true; }
            if (k == System.Windows.Forms.Keys.NumPad6 || (k == System.Windows.Forms.Keys.Right && !extended)) { timer = System.Windows.Forms.Keys.F8; return true; }
            return false;
        }

        static List<CaseRecord> All_()
        {
            if (list != null) return list;
            list = new List<CaseRecord>();
            try { if (File.Exists(FilePath)) list = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<CaseRecord>>(File.ReadAllText(FilePath)) ?? new List<CaseRecord>(); }
            catch (Exception ex) { Log.Write("Could not read cases.json", ex); }
            // a case left running for hours (app closed, PC off) ends at its last X-ray
            foreach (var c in list.Where(c => c.Running && (DateTime.Now - c.StartAt).TotalHours > 4))
                c.End = c.LastXray != "" ? c.LastXray : c.Start;
            return list;
        }

        public static List<CaseRecord> All() { lock (L) return All_().ToList(); }
        public static CaseRecord Active { get { lock (L) return All_().LastOrDefault(c => c.Running); } }

        static void Save()
        {
            try { Directory.CreateDirectory(Settings.Dir); string t; lock (L) t = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(list); Store.WriteAtomic(FilePath, t); }
            catch (Exception ex) { Log.Write("Could not save cases.json", ex); }
            var c = Changed; if (c != null) c();
        }

        public static CaseRecord Start(Patient p, bool auto)
        {
            lock (L)
            {
                foreach (var c in All_().Where(c => c.Running)) { Unpause(c); c.End = Store.Now(); }
                var n = new CaseRecord { PatientId = p.Id, PatientName = p.Name, Auto = auto };
                list.Add(n);
            }
            Save();
            return Active;
        }

        public static void Stop()
        {
            lock (L) foreach (var c in All_().Where(c => c.Running)) { Unpause(c); c.End = Store.Now(); }
            Save();
        }

        /// <summary>The patient's case is done: stops their timer when it runs (or is paused) and gives the seconds on it, pauses left out.
        /// When it was already ended today, its time; 0 when there was none. Another patient's timer is left alone.</summary>
        public static double Finish(string patientId)
        {
            CaseRecord c;
            lock (L)
            {
                c = All_().LastOrDefault(r => r.PatientId == patientId && (r.Running || r.EndAt.Date == DateTime.Today));
                if (c == null) return 0;
                if (!c.Running) return c.Length.TotalSeconds;
                Unpause(c); c.End = Store.Now();
            }
            Save();
            return c.Length.TotalSeconds;
        }

        static void Unpause(CaseRecord c)
        {
            if (!c.Paused) return;
            c.PausedSeconds += Math.Max(0, (DateTime.Now - c.PausedAtTime).TotalSeconds);
            c.PausedAt = "";
        }

        /// <summary>Pauses the running case, or carries it on when paused. Returns the case (null if none).</summary>
        public static CaseRecord PauseOrResume()
        {
            CaseRecord a;
            lock (L)
            {
                a = All_().LastOrDefault(c => c.Running);
                if (a == null) return null;
                if (a.Paused) Unpause(a); else a.PausedAt = Store.Now();
            }
            Save();
            return a;
        }

        /// <summary>Corrects a case by hand: when it started and, when it has ended, how many minutes it took (null = as it was; pauses stay left out).</summary>
        public static void Edit(CaseRecord c, DateTime start, double? minutes)
        {
            lock (L)
            {
                if (!All_().Contains(c)) return;
                var len = minutes.HasValue ? TimeSpan.FromMinutes(minutes.Value) : c.Length;
                c.Start = start.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                if (!c.Running) c.End = (start + len + TimeSpan.FromSeconds(c.PausedSeconds)).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            }
            Save();
        }

        public static void Delete(CaseRecord c)
        {
            lock (L) if (!All_().Remove(c)) return;
            Save();
        }

        public static void Resume()
        {
            lock (L) { var a = All_().LastOrDefault(c => c.Running); if (a == null || !a.Paused) return; Unpause(a); }
            Save();
        }

        /// <summary>Ends the lap running now. Returns its length, or null when no case runs.</summary>
        public static TimeSpan? Lap(string what = "")
        {
            TimeSpan lap;
            lock (L)
            {
                var a = All_().LastOrDefault(c => c.Running);
                if (a == null) return null;
                if (a.Laps == null) a.Laps = new List<CaseLap>();
                lap = a.LapNow;
                if (lap.TotalSeconds < 1 && what == "") return lap;     // a double press
                a.Laps.Add(new CaseLap { At = Math.Round(a.Length.TotalSeconds), What = what ?? "" });
            }
            Save();
            return lap;
        }

        /// <summary>The case's laps as lines: "Lap 2  03:10  (X-ray)".</summary>
        public static List<string> LapLines(CaseRecord a)
        {
            var o = new List<string>();
            if (a == null || a.Laps == null) return o;
            double prev = 0;
            for (int i = 0; i < a.Laps.Count; i++)
            {
                var l = a.Laps[i];
                o.Add("Lap " + (i + 1) + "   " + Clock(TimeSpan.FromSeconds(Math.Max(0, l.At - prev))) + "   at " + Clock(TimeSpan.FromSeconds(l.At)) + (string.IsNullOrEmpty(l.What) ? "" : "   " + l.What));
                prev = l.At;
            }
            if (a.Running) o.Add("Lap " + (a.Laps.Count + 1) + "   " + Clock(a.LapNow) + (a.Paused ? "   (paused)" : "   (now)"));
            return o;
        }

        /// <summary>A new X-ray for this patient: starts a case when set to (auto), and moves the last-X-ray time.</summary>
        public static void OnXray(Patient p, bool autoStart)
        {
            if (p == null) return;
            var a = Active;
            if (a == null || a.PatientId != p.Id)
            {
                if (!autoStart) return;
                a = Start(p, true);
            }
            lock (L)
            {
                if (a.FirstXray == "") a.FirstXray = Store.Now();
                a.LastXray = Store.Now(); a.Xrays++;
                Unpause(a);                                                     // an X-ray means work is going on
                if (a.Laps == null) a.Laps = new List<CaseLap>();
                a.Laps.Add(new CaseLap { At = Math.Round(a.Length.TotalSeconds), What = "X-ray " + a.Xrays });     // each X-ray ends a lap
            }
            Save();
        }

        public static string Clock(TimeSpan t)
        {
            return t.TotalHours >= 1 ? ((int)t.TotalHours) + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");
        }

        /// <summary>"12:34" or, with laps, "12:34 · L3 01:20".</summary>
        public static string Short(CaseRecord a)
        {
            if (a == null) return "";
            string s = Clock(a.Length);
            if (a.Laps != null && a.Laps.Count > 0) s += "  ·  L" + (a.Laps.Count + 1) + " " + Clock(a.LapNow);
            return s;
        }

        public static string Words(TimeSpan t)
        {
            if (t.TotalMinutes < 1) return (int)t.TotalSeconds + " s";
            if (t.TotalHours < 1) return (int)t.TotalMinutes + " min";
            return (int)t.TotalHours + " h " + t.Minutes + " min";
        }
    }
}
