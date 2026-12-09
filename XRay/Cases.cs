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
        public CaseRecord() { PatientId = ""; PatientName = ""; Start = Store.Now(); End = ""; FirstXray = ""; LastXray = ""; }

        [ScriptIgnore] public DateTime StartAt { get { DateTime d; return Store.TryDateTime(Start, out d) ? d : DateTime.MinValue; } }
        [ScriptIgnore] public DateTime EndAt { get { DateTime d; return Store.TryDateTime(End, out d) ? d : DateTime.MinValue; } }
        [ScriptIgnore] public bool Running { get { return string.IsNullOrEmpty(End); } }
        [ScriptIgnore] public TimeSpan Length { get { var e = Running ? DateTime.Now : EndAt; return e > StartAt ? e - StartAt : TimeSpan.Zero; } }
        [ScriptIgnore] public TimeSpan XraySpan
        {
            get { DateTime a, b; return Store.TryDateTime(FirstXray, out a) && Store.TryDateTime(LastXray, out b) && b > a ? b - a : TimeSpan.Zero; }
        }
    }

    /// <summary>Case timer and its history (Settings folder\cases.json, kept on this PC).</summary>
    public static class Cases
    {
        static List<CaseRecord> list;
        static readonly object L = new object();
        static string FilePath { get { return Path.Combine(Settings.Dir, "cases.json"); } }
        public static event Action Changed;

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
                foreach (var c in All_().Where(c => c.Running)) c.End = Store.Now();
                var n = new CaseRecord { PatientId = p.Id, PatientName = p.Name, Auto = auto };
                list.Add(n);
            }
            Save();
            return Active;
        }

        public static void Stop()
        {
            lock (L) foreach (var c in All_().Where(c => c.Running)) c.End = Store.Now();
            Save();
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
            }
            Save();
        }

        public static string Clock(TimeSpan t)
        {
            return t.TotalHours >= 1 ? ((int)t.TotalHours) + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");
        }

        public static string Words(TimeSpan t)
        {
            if (t.TotalMinutes < 1) return (int)t.TotalSeconds + " s";
            if (t.TotalHours < 1) return (int)t.TotalMinutes + " min";
            return (int)t.TotalHours + " h " + t.Minutes + " min";
        }
    }
}
