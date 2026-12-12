using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ElhattabXRay
{
    /// <summary>Merging a patient entered twice: the X-rays of one move to the other, empty details are filled from it,
    /// and the merged patient goes to Removed patients. Each merge is written down so it can be undone.</summary>
    public static class Merges
    {
        public class Moved { public string Id { get; set; } public string SeriesId { get; set; } public int Slot { get; set; } }
        public class Rec
        {
            public string At { get; set; }
            public string From { get; set; }
            public string Into { get; set; }
            public string FromName { get; set; }
            public string IntoName { get; set; }
            public List<Moved> Images { get; set; }
            public Dictionary<string, string> Filled { get; set; }   // field -> value the kept patient had before (empty)
            public string NotesBefore { get; set; }
            public bool Undone { get; set; }
            public Rec() { Images = new List<Moved>(); Filled = new Dictionary<string, string>(); }
        }

        static readonly object L = new object();
        static List<Rec> recs;
        static string FilePath { get { return Path.Combine(Settings.Dir, "merges.json"); } }
        static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        static List<Rec> All()
        {
            lock (L)
            {
                if (recs != null) return recs;
                try { if (File.Exists(FilePath)) recs = Js().Deserialize<List<Rec>>(File.ReadAllText(FilePath)); } catch (Exception ex) { Log.Write("Merges unreadable", ex); }
                if (recs == null) recs = new List<Rec>();
                return recs;
            }
        }
        static void Save() { lock (L) { try { Directory.CreateDirectory(Settings.Dir); Store.WriteAtomic(FilePath, Js().Serialize(recs)); } catch (Exception ex) { Log.Write("Merges not saved", ex); } } }

        /// <summary>Merges that went into this patient and can still be undone, newest first.</summary>
        public static List<Rec> Into(string patientId)
        {
            lock (L) return All().Where(r => !r.Undone && r.Into == patientId).OrderByDescending(r => r.At).ToList();
        }

        /// <summary>True when this patient was merged into another (and the merge wasn't undone): its copy is only kept for Undo.</summary>
        public static bool MergedAway(string id)
        {
            lock (L) return All().Any(r => !r.Undone && r.From == id);
        }

        static readonly string[] Fields = { "Phone1", "Phone2", "BirthDate", "Gender", "Address", "Email", "MedicalHistory" };
        static string Get(Patient p, string f)
        {
            switch (f)
            {
                case "Phone1": return p.Phone1 ?? ""; case "Phone2": return p.Phone2 ?? ""; case "BirthDate": return p.BirthDate ?? "";
                case "Gender": return p.Gender ?? ""; case "Address": return p.Address ?? ""; case "Email": return p.Email ?? "";
                default: return p.MedicalHistory ?? "";
            }
        }
        static void Set(Patient p, string f, string v)
        {
            switch (f)
            {
                case "Phone1": p.Phone1 = v; break; case "Phone2": p.Phone2 = v; break; case "BirthDate": p.BirthDate = v; break;
                case "Gender": p.Gender = v; break; case "Address": p.Address = v; break; case "Email": p.Email = v; break;
                default: p.MedicalHistory = v; break;
            }
        }

        /// <summary>Moves everything of <paramref name="fromId"/> onto <paramref name="intoId"/>. Returns how many X-rays
        /// could not be moved (loose files KP Dental keeps by folder); the merged patient is only taken off when none are left.</summary>
        public static int Merge(string fromId, string intoId, out Rec rec)
        {
            rec = null;
            var from = Store.GetPatient(fromId); var into = Store.GetPatient(intoId);
            if (from == null || into == null || fromId == intoId) throw new Exception("Choose two different patients.");
            rec = new Rec { At = Store.Now(), From = fromId, Into = intoId, FromName = from.Name, IntoName = into.Name, NotesBefore = into.Notes ?? "" };
            foreach (var x in Store.ImagesOf(fromId, true))
            {
                var m = new Moved { Id = x.Id, SeriesId = x.SeriesId ?? "", Slot = x.Slot };
                x.PatientId = intoId; x.SeriesId = ""; x.Slot = -1;
                try { Store.Lib.Update(x); rec.Images.Add(m); } catch (Exception ex) { Log.Write("Merge: X-ray not moved " + x.Id, ex); }
            }
            // details the kept patient doesn't have yet
            DateTime b0; bool hadBirth = Store.TryDate(into.BirthDate, out b0);
            foreach (var f in Fields)
            {
                string a = Get(into, f), b = Get(from, f);
                if (a.Trim() == "" && b.Trim() != "") { rec.Filled[f] = a; Set(into, f, b); }
            }
            if (!hadBirth && rec.Filled.ContainsKey("BirthDate")) { into.AgeYears = 0; into.AgeOn = ""; }
            else if (!hadBirth && into.AgeYears <= 0 && from.AgeYears > 0) { rec.Filled["Age"] = ""; into.AgeYears = from.AgeYears; into.AgeOn = from.AgeOn; }
            if (!string.IsNullOrWhiteSpace(from.Notes) && (into.Notes ?? "").IndexOf(from.Notes.Trim(), StringComparison.Ordinal) < 0)
                into.Notes = string.IsNullOrWhiteSpace(into.Notes) ? from.Notes.Trim() : into.Notes.TrimEnd() + "\r\n" + from.Notes.Trim();
            Store.Lib.SavePatient(into);
            if (rec.Filled.ContainsKey("Gender")) Genders.Confirm(intoId, into.Gender);
            int left = Store.ImagesOf(fromId, true).Count;
            if (left == 0) Store.Lib.SetPatientRemoved(fromId, true);
            lock (L) { All().Add(rec); Save(); }
            if (left == 0) ClinicSync.NoteMerge(fromId, intoId);
            Store.RaiseChanged();
            return left;
        }

        /// <summary>Puts the merged patient back with its X-rays, and takes off the details that were filled from it
        /// (only where nobody changed them since).</summary>
        public static void Undo(Rec rec)
        {
            if (rec == null || rec.Undone) return;
            var into = Store.GetPatient(rec.Into);
            Store.Lib.SetPatientRemoved(rec.From, false);
            foreach (var m in rec.Images)
            {
                var x = Store.Lib.GetImage(m.Id);
                if (x == null || x.PatientId != rec.Into) continue;     // moved again since: left alone
                x.PatientId = rec.From; x.SeriesId = m.SeriesId; x.Slot = m.Slot;
                try { Store.Lib.Update(x); } catch (Exception ex) { Log.Write("Undo merge: X-ray not moved back " + x.Id, ex); }
            }
            var from = Store.GetPatient(rec.From);
            if (into != null && from != null)
            {
                foreach (var kv in rec.Filled)
                {
                    if (kv.Key == "Age") { if (into.AgeYears == from.AgeYears) { into.AgeYears = 0; into.AgeOn = ""; } continue; }
                    if (Get(into, kv.Key) == Get(from, kv.Key)) Set(into, kv.Key, kv.Value);
                }
                if (!string.IsNullOrWhiteSpace(from.Notes) && into.Notes != rec.NotesBefore && (into.Notes ?? "").EndsWith(from.Notes.Trim(), StringComparison.Ordinal)) into.Notes = rec.NotesBefore;
                Store.Lib.SavePatient(into);
            }
            lock (L) { rec.Undone = true; Save(); }
            ClinicSync.NoteUnmerge(rec.From, rec.Into);
            Store.RaiseChanged();
        }
    }
}
