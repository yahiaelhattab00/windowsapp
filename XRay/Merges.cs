using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ElhattabXRay
{
    /// <summary>Merging a patient entered twice: the X-rays of one move to the other, empty details are filled from it,
    /// and the merged patient goes to Removed patients. Where the two differ the doctor chooses (MergeAsk) and the value not
    /// chosen is written in the notes, so nothing is lost. Each merge is written down so it can be undone.</summary>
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
            public Dictionary<string, string> Before { get; set; }   // from 3.13: every detail of the kept patient before the merge, and after it
            public Dictionary<string, string> After { get; set; }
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
        static readonly string[] Kept = { "Name", "Phone1", "Phone2", "BirthDate", "Gender", "Address", "Email", "MedicalHistory", "Notes", "AgeYears", "AgeOn" };
        static Dictionary<string, string> Snap(Patient p) { return Kept.ToDictionary(f => f, f => Get(p, f)); }
        static string Get(Patient p, string f)
        {
            switch (f)
            {
                case "Name": return p.Name ?? ""; case "Notes": return p.Notes ?? ""; case "AgeYears": return p.AgeYears.ToString(); case "AgeOn": return p.AgeOn ?? "";
                case "Phone1": return p.Phone1 ?? ""; case "Phone2": return p.Phone2 ?? ""; case "BirthDate": return p.BirthDate ?? "";
                case "Gender": return p.Gender ?? ""; case "Address": return p.Address ?? ""; case "Email": return p.Email ?? "";
                default: return p.MedicalHistory ?? "";
            }
        }
        static void Set(Patient p, string f, string v)
        {
            switch (f)
            {
                case "Name": p.Name = v; break; case "Notes": p.Notes = v; break; case "AgeYears": { int n; int.TryParse(v, out n); p.AgeYears = n; break; } case "AgeOn": p.AgeOn = v; break;
                case "Phone1": p.Phone1 = v; break; case "Phone2": p.Phone2 = v; break; case "BirthDate": p.BirthDate = v; break;
                case "Gender": p.Gender = v; break; case "Address": p.Address = v; break; case "Email": p.Email = v; break;
                default: p.MedicalHistory = v; break;
            }
        }

        /// <summary>What the doctor is asked about before a merge: the field, its label and the different values, the kept patient's first.</summary>
        public class Question { public string Field; public string Label; public List<string> Values = new List<string>(); }
        static readonly string[][] Asked = { new[] { "Name", "Name" }, new[] { "Phone1", "Main phone" }, new[] { "BirthDate", "Birth date" }, new[] { "Gender", "Gender" }, new[] { "Address", "Address" }, new[] { "Email", "Email" } };

        /// <summary>Two values that say the same: a phone with or without +20, a date written in two ways. A name only when it is written the same.</summary>
        static string Same(string f, string v)
        {
            v = System.Text.RegularExpressions.Regex.Replace((v ?? "").Trim(), @"\s+", " ");
            if (v == "") return "";
            if (f == "Phone1") { string k = Duplicates.PhoneKey(v); return k == "" ? v : k; }
            DateTime d; if (f == "BirthDate" && Store.TryDate(v, out d)) return d.ToString("yyyy-MM-dd");
            return f == "Name" ? v : v.ToLowerInvariant();
        }

        /// <summary>Where these patients differ. Empty = nothing to choose.</summary>
        public static List<Question> Differences(IEnumerable<Patient> people)
        {
            var all = people.Where(p => p != null).ToList(); var outp = new List<Question>();
            foreach (var a in Asked)
            {
                var q = new Question { Field = a[0], Label = a[1] }; var seen = new HashSet<string>();
                foreach (var p in all) { string v = Get(p, a[0]).Trim(); if (v != "" && seen.Add(Same(a[0], v))) q.Values.Add(v); }
                if (q.Values.Count > 1) outp.Add(q);
            }
            return outp;
        }

        /// <summary>The details of the kept patient after the merge. choose = field -> the value the doctor picked; without one the kept
        /// patient's own value stays. Every value that isn't kept goes to the second phone or the notes.</summary>
        public static void Combine(Patient into, Patient from, Dictionary<string, string> choose)
        {
            var left = new List<string>(); string oldNotes = into.Notes ?? "";
            foreach (var a in Asked)
            {
                string f = a[0], x = Get(into, f).Trim(), y = Get(from, f).Trim(), c = null;
                if (choose != null) choose.TryGetValue(f, out c);
                c = (c ?? "").Trim(); if (c == "") c = x != "" ? x : y;
                if (f == "Phone1")
                {
                    // both patients' numbers: the chosen one first, the next in the second box, the rest in the notes
                    var seen = new HashSet<string>(); var ph = new List<string>();
                    foreach (var v in new[] { c, x, (into.Phone2 ?? "").Trim(), y, (from.Phone2 ?? "").Trim() }) if (v != "" && seen.Add(Same("Phone1", v))) ph.Add(v);
                    if (ph.Count > 0 && Same(f, x) != Same(f, ph[0])) into.Phone1 = ph[0];
                    if (ph.Count > 1 && Same(f, into.Phone2) != Same(f, ph[1])) into.Phone2 = ph[1];
                    left.AddRange(ph.Skip(2).Select(v => "phone: " + v));
                    continue;
                }
                foreach (var v in new[] { x, y }) if (v != "" && Same(f, v) != Same(f, c) && !left.Contains(a[1].ToLowerInvariant() + ": " + v)) left.Add(a[1].ToLowerInvariant() + ": " + v);
                if (Same(f, x) != Same(f, c)) Set(into, f, c);
            }
            DateTime b0;
            if (Store.TryDate(into.BirthDate, out b0)) { into.AgeYears = 0; into.AgeOn = ""; }
            else if (into.AgeYears <= 0) { if (from.AgeYears > 0) { into.AgeYears = from.AgeYears; into.AgeOn = from.AgeOn; } }
            else if (from.AgeYears > 0 && from.AgeYears != into.AgeYears) left.Add("age: " + from.AgeYears);
            into.MedicalHistory = Lines(into.MedicalHistory, from.MedicalHistory);
            into.Notes = Lines(oldNotes, from.Notes);
            if (left.Count > 0) into.Notes = (into.Notes.Trim() == "" ? "" : into.Notes.TrimEnd() + "\r\n") + "Merged with " + (from.Name ?? "").Trim() + (string.IsNullOrWhiteSpace(from.Code) ? "" : " #" + from.Code.Trim()) + ". Also written before: " + string.Join("; ", left);
        }

        /// <summary>a, and under it the lines of b that a doesn't have.</summary>
        static string Lines(string a, string b)
        {
            a = a ?? "";
            var have = new HashSet<string>(a.Split('\n').Select(t => Same("", t)));
            var add = (b ?? "").Replace("\r", "").Split('\n').Select(t => t.TrimEnd()).Where(t => t.Trim() != "" && have.Add(Same("", t))).ToList();
            return add.Count == 0 ? a : (a.Trim() == "" ? "" : a.TrimEnd() + "\r\n") + string.Join("\r\n", add);
        }

        /// <summary>Moves everything of <paramref name="fromId"/> onto <paramref name="intoId"/>. Returns how many X-rays
        /// could not be moved (loose files KP Dental keeps by folder); the merged patient is only taken off when none are left.</summary>
        public static int Merge(string fromId, string intoId, out Rec rec, Dictionary<string, string> choose = null)
        {
            rec = null;
            var from = Store.GetPatient(fromId); var into = Store.GetPatient(intoId);
            if (from == null || into == null || fromId == intoId) throw new Exception("Choose two different patients.");
            rec = new Rec { At = Store.Now(), From = fromId, Into = intoId, FromName = from.Name, IntoName = into.Name, NotesBefore = into.Notes ?? "", Before = Snap(into) };
            foreach (var x in Store.ImagesOf(fromId, true))
            {
                var m = new Moved { Id = x.Id, SeriesId = x.SeriesId ?? "", Slot = x.Slot };
                x.PatientId = intoId; x.SeriesId = ""; x.Slot = -1;
                try { Store.Lib.Update(x); rec.Images.Add(m); } catch (Exception ex) { Log.Write("Merge: X-ray not moved " + x.Id, ex); }
            }
            Combine(into, from, choose);
            rec.After = Snap(into); rec.IntoName = into.Name;
            Store.Lib.SavePatient(into);
            if (rec.Before["Gender"] != rec.After["Gender"]) Genders.Confirm(intoId, into.Gender);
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
            if (into != null && rec.Before != null && rec.After != null)
            {
                foreach (var f in Kept)                                  // only what the merge changed and nobody changed since
                { string b, a; if (rec.Before.TryGetValue(f, out b) && rec.After.TryGetValue(f, out a) && a != b && Get(into, f) == a) Set(into, f, b); }
                Store.Lib.SavePatient(into);
            }
            else if (into != null && from != null)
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
