using System;
using System.Collections.Generic;
using System.Linq;

namespace ElhattabXRay
{
    /// <summary>
    /// Hataba's memory of the visit in progress: the tooth the doctor says he's working on, and how the doctor turned
    /// this patient's X-rays. Pre-op, working length, master cone, post-op of the same tooth are taken with the sensor
    /// held the same way, so the next X-ray gets the same turn and the same tooth label by itself.
    /// A visit ends after 4 hours without an X-ray of that patient.
    /// </summary>
    public static class Session
    {
        const double Hours = 4;
        class Turn { public string Pid = "", Teeth = "", Id = ""; public int Rot; public bool Flip; public DateTime At; }
        static readonly object gate = new object();
        static readonly List<Turn> turns = new List<Turn>();
        static readonly Dictionary<string, string> working = new Dictionary<string, string>();       // patient -> tooth
        static readonly Dictionary<string, DateTime> lastSeen = new Dictionary<string, DateTime>();   // patient -> last activity
        static readonly HashSet<string> handTurned = new HashSet<string>();                             // X-rays the doctor turned himself

        static bool Fresh(string pid) { DateTime t; lock (gate) return lastSeen.TryGetValue(pid ?? "", out t) && (DateTime.Now - t).TotalHours < Hours; }
        static void Seen(string pid) { lock (gate) lastSeen[pid ?? ""] = DateTime.Now; }
        static int Main(string teeth) { return Anatomy.MainTooth(teeth ?? ""); }

        /// <summary>The doctor said which tooth he's working on (Tooth button, or told Hataba).</summary>
        public static void Working(string pid, string teeth)
        {
            teeth = (teeth ?? "").Trim();
            lock (gate) { if (teeth == "") working.Remove(pid ?? ""); else working[pid ?? ""] = teeth; }
            Seen(pid);
            Log.Write("Visit: working on " + (teeth == "" ? "(no tooth)" : teeth) + " for patient " + pid);
        }

        /// <summary>The tooth of this visit, or "".</summary>
        public static string WorkingOn(string pid)
        {
            if (!Fresh(pid)) return "";
            string t; lock (gate) return working.TryGetValue(pid ?? "", out t) ? t : "";
        }

        /// <summary>An X-ray of this patient came in: the visit goes on.</summary>
        public static void Xray(string pid) { if (!string.IsNullOrEmpty(pid)) Seen(pid); }

        /// <summary>The doctor turned or mirrored this X-ray himself: the next X-rays of this tooth in this visit get the same.</summary>
        public static void HandTurn(XImage x)
        {
            if (x == null || string.IsNullOrEmpty(x.PatientId) || !Recent(x)) return;
            var teeth = !string.IsNullOrEmpty(x.Teeth) ? x.Teeth : WorkingOn(x.PatientId);
            lock (gate)
            {
                handTurned.Add(x.Id);
                turns.RemoveAll(t => t.Id == x.Id || (DateTime.Now - t.At).TotalHours > Hours);
                turns.Add(new Turn { Pid = x.PatientId, Teeth = teeth, Id = x.Id, Rot = Settings.Norm(x.Rotation), Flip = x.FlipH, At = DateTime.Now });
            }
            Seen(x.PatientId);
        }

        public static bool TurnedByHand(XImage x) { if (x == null) return false; lock (gate) return handTurned.Contains(x.Id); }

        /// <summary>How the doctor turned the last X-ray of this tooth (or, with no tooth known, of this patient in the last hour) in this visit.</summary>
        public static bool Repeat(string pid, string teeth, out int rot, out bool flip, out string what)
        {
            rot = 0; flip = false; what = "";
            if (string.IsNullOrEmpty(pid) || !Fresh(pid)) return false;
            if (string.IsNullOrEmpty(teeth)) teeth = WorkingOn(pid);
            int main = Main(teeth);
            Turn hit;
            lock (gate)
            {
                var mine = turns.Where(t => t.Pid == pid && (DateTime.Now - t.At).TotalHours < Hours).OrderByDescending(t => t.At).ToList();
                hit = main > 0 ? mine.FirstOrDefault(t => Main(t.Teeth) == main)
                    : mine.FirstOrDefault(t => (DateTime.Now - t.At).TotalHours < 1 && mine.All(o => Main(o.Teeth) == Main(mine[0].Teeth)));
            }
            if (hit == null) return false;
            rot = hit.Rot; flip = hit.Flip;
            what = "same turn as your last X-ray" + (Main(hit.Teeth) > 0 ? " of " + Main(hit.Teeth) : "") + " this visit";
            return true;
        }

        /// <summary>Taken in the last few hours (part of a visit that can still be going on).</summary>
        public static bool Recent(XImage x)
        {
            DateTime t;
            return x != null && (!DateTime.TryParse(x.Taken, out t) || (DateTime.Now - t).TotalHours < Hours);
        }

        /// <summary>The doctor told Hataba the tooth of this X-ray: label it and turn it the right way for that tooth
        /// (the way he turned this tooth earlier in the visit, else crowns facing the bite). Never undoes his own turn.
        /// Returns what changed ("" = only the label).</summary>
        public static string FixWithTooth(XImage x, GrayImage raw, string teeth)
        {
            if (x == null) return "";
            x.Teeth = teeth;
            if (TurnedByHand(x)) return "";
            int r; bool f; string why, unsure;
            if (!Repeat(x.PatientId, teeth, out r, out f, out why))
            {
                if (raw == null) return "";
                OrientFix.Decide(raw, teeth, false, Settings.Current, out r, out f, out why, out unsure, x.Id);
                if (why == "") return "";
            }
            r = Settings.Norm(r);
            if (r == Settings.Norm(x.Rotation) && f == x.FlipH) return "";
            int r0 = x.Rotation; bool f0 = x.FlipH;
            x.Rotation = r; x.FlipH = f;
            OrientFix.Did(x, r0, f0, why);
            return OrientFix.Words(r0, f0, r, f);
        }
    }
}
