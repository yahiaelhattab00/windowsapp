using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ElhattabXRay
{
    /// <summary>Build check for the audit fixes (ElhattabXRay.exe --selftest-safety folder): moving the app's folder never
    /// deletes the files themselves, data files keep their last good copy and a damaged one never empties the library,
    /// and a blank field from the clinic app never wipes a patient's details. Writes report.txt; exit code 0 = passed.</summary>
    public static class SafetyTest
    {
        public static int Run(string folder)
        {
            var report = new StringBuilder(); bool ok = true;
            Action<bool, string> check = (c, what) => { report.AppendLine((c ? "ok   " : "FAIL ") + what); if (!c) ok = false; };
            try
            {
                Directory.CreateDirectory(folder);
                string root = Path.Combine(folder, "work");
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(root);

                // 1. same-folder checks used before moving the app's folder
                string a = Path.Combine(root, "A"), ab = Path.Combine(root, "AB"), aIn = Path.Combine(a, "B");
                check(DataMove.SameOrInside(a, a + "\\"), "a folder is the same as itself (with or without the last \\)");
                check(DataMove.SameOrInside(aIn, a), "a folder inside another counts as inside");
                check(!DataMove.SameOrInside(ab, a), "a folder whose name only starts the same is not inside");
                check(!DataMove.SameOrInside(a, aIn), "the outer folder is not inside the inner one");

                // 2. freeing the old folder when it is the new one removes nothing
                Directory.CreateDirectory(Path.Combine(a, "images"));
                string xr = Path.Combine(a, "images", "x1.png");
                File.WriteAllBytes(xr, new byte[] { 1, 2, 3, 4 });
                DataMove.FreeOld(a, a);
                DataMove.FreeOld(a, a + "\\");
                DataMove.FreeOld(a, aIn);
                check(File.Exists(xr), "moving the app's folder onto itself keeps every X-ray");

                // 3. writes keep the last good copy
                string f = Path.Combine(root, "data.json");
                Store.WriteAtomic(f, "one", true);
                Store.WriteAtomic(f, "two", true);
                check(File.ReadAllText(f) == "two" && File.Exists(f + ".bak") && File.ReadAllText(f + ".bak") == "one", "a save keeps the copy before it as .bak");
                check(!File.Exists(f + ".tmp"), "no half-written .tmp file is left behind");

                // 4. a damaged data file: the library opens from the last good copy, and the damaged file is kept aside
                string lib = Path.Combine(root, "lib");
                Directory.CreateDirectory(lib);
                string db = Path.Combine(lib, "xray-data.json");
                File.WriteAllText(db + ".bak", "{\"Patients\":[{\"Id\":\"p1\",\"Name\":\"Test patient\",\"Phone1\":\"\",\"Phone2\":\"\"}],\"Images\":[],\"Series\":[],\"NextCode\":2}", Encoding.UTF8);
                File.WriteAllBytes(db, new byte[4096]);          // what a power cut can leave: a file full of zeros
                var l = new LocalLibrary(lib);
                check(l.Patients().Any(p => p.Name == "Test patient"), "a damaged data file opens from its last good copy, not empty");
                check(Directory.GetFiles(lib, "xray-data.json.bad-*").Length == 1, "the damaged file is kept aside, not written over");

                // 5. clinic app: empty never wipes
                var pt = new Patient { Id = "p1", Name = "Old name", Phone1 = "0100", Address = "Damietta", MedicalHistory = "allergy note" };
                ClinicSync.Fill(pt, new Dictionary<string, object> { { "n", "" }, { "p1", "" }, { "a", "" }, { "m", "" } });
                check(pt.Name == "Old name" && pt.Phone1 == "0100" && pt.Address == "Damietta" && pt.MedicalHistory == "allergy note", "blank fields from the clinic app don't wipe details here");
                ClinicSync.Fill(pt, new Dictionary<string, object> { { "p1", "0111" }, { "m", "new note" } });
                check(pt.Phone1 == "0111" && pt.MedicalHistory == "new note", "real changes from the clinic app still come in");

                // 6. moving a KP X-ray to another patient is all-or-nothing
                KpMove(Path.Combine(root, "kp"), check);

                // 7. recently opened patients: newest first, no repeats, last 12 kept, a JSON round trip keeps them
                var st = new Settings();
                for (int i = 1; i <= 14; i++) st.NoteOpened("r" + i);
                st.NoteOpened("r5");
                var rec = st.Recent();
                check(rec.Count == 12 && rec[0].Key == "r5" && rec[1].Key == "r14", "the patient opened last is first in Recently opened, and only the last 12 are kept");
                check(rec.Count(x => x.Key == "r5") == 1, "a patient opened twice shows once in Recently opened");
                check(rec[0].Value > DateTime.Now.AddMinutes(-1), "Recently opened keeps when each patient was opened");
                var back = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Settings>(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(st));
                check(back.Recent().Select(x => x.Key).SequenceEqual(rec.Select(x => x.Key)), "Recently opened survives saving the settings");
                st.RecentOpened.Add("bad"); st.RecentOpened.Add("r3|not a date"); st.RecentOpened.Add(null);
                var odd = st.Recent();
                check(odd.Count == 13 && odd.Count(x => x.Key == "r3") == 1 && odd.Last().Key == "bad", "odd lines in Recently opened don't break it");

                try { Directory.Delete(root, true); } catch { }
            }
            catch (Exception ex) { check(false, "the test itself failed: " + ex); }
            try { File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString()); } catch { }
            return ok ? 0 : 1;
        }

        static void KpMove(string kp, Action<bool, string> check)
        {
            Directory.CreateDirectory(Path.Combine(kp, "sqlite"));
            string p1 = Path.Combine(kp, "patients", "1"), p2 = Path.Combine(kp, "patients", "2");
            Directory.CreateDirectory(p1);
            string dbFile = Path.Combine(kp, "sqlite", "ypb.db");
            using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + dbFile + ";Pooling=False"))
            {
                c.Open();
                foreach (var sql in new[] {
                    "create table image(id integer primary key, patientId text, originalImage text, zoomImage text, smallImage text, toothType text, toothLocation text, annotation text, modifyTime text, updatetime text, updateby text, imageTime text, deleteflag text)",
                    "create table processing(id integer primary key, imageId integer, patientId integer, rotate text, flip text, updatetime text, updateby text, hd integer, prehandle integer)",
                    "create table doctor(name text)",
                    "insert into doctor values('Test')",
                    "insert into image(id, patientId, originalImage, zoomImage, smallImage, deleteflag) values(1, '1', 'a.png', 'a-zoom.png', 'a-small.png', '0'), (2, '1', 'b.png', 'b-zoom.png', 'b-small.png', '0')",
                    "insert into processing(imageId, patientId, rotate, flip, hd, prehandle) values(1, 1, '0', '2', 1, 1), (2, 1, '0', '2', 1, 1)" })
                    using (var cmd = c.CreateCommand()) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
            }
            foreach (var f in new[] { "a.png", "a-zoom.png", "a-small.png", "b.png", "b-zoom.png", "b-small.png" }) File.WriteAllBytes(Path.Combine(p1, f), new byte[] { 7, 7, 7 });
            string data = Path.Combine(kp, "app");
            Directory.CreateDirectory(data);
            var dd = typeof(Store).GetProperty("DataDir");
            object before = dd.GetValue(null);
            dd.GetSetMethod(true).Invoke(null, new object[] { data });
            try
            {
                var lib = new KpLibrary(kp, new LocalLibrary(data), new Settings());
                Func<long, string> pidOf = id =>
                {
                    using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + dbFile + ";Pooling=False"))
                    {
                        c.Open();
                        using (var cmd = c.CreateCommand()) { cmd.CommandText = "select patientId from image where id=" + id; return Convert.ToString(cmd.ExecuteScalar()); }
                    }
                };

                lib.Update(new XImage { Id = "kp1", PatientId = "2", Teeth = "", Note = "" });
                check(pidOf(1) == "2" && File.Exists(Path.Combine(p2, "a.png")) && File.Exists(Path.Combine(p2, "a-small.png")) && !File.Exists(Path.Combine(p1, "a.png")),
                    "a KP X-ray moved to another patient: files and records both moved");

                // KP's records refuse the change halfway: nothing may be left half-moved
                using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + dbFile + ";Pooling=False"))
                {
                    c.Open();
                    using (var cmd = c.CreateCommand()) { cmd.CommandText = "create trigger stop_test before update on processing begin select raise(abort, 'test'); end"; cmd.ExecuteNonQuery(); }
                }
                bool threw = false;
                try { lib.Update(new XImage { Id = "kp2", PatientId = "2", Teeth = "", Note = "" }); } catch { threw = true; }
                check(threw && pidOf(2) == "1" && File.Exists(Path.Combine(p1, "b.png")) && File.Exists(Path.Combine(p1, "b-zoom.png")) && !File.Exists(Path.Combine(p2, "b.png")) && !File.Exists(Path.Combine(p2, "b-zoom.png")),
                    "a KP move that fails halfway leaves the X-ray where it was, with no stray copies");
            }
            finally { dd.GetSetMethod(true).Invoke(null, new object[] { before }); }
        }
    }
}
