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

                try { Directory.Delete(root, true); } catch { }
            }
            catch (Exception ex) { check(false, "the test itself failed: " + ex); }
            try { File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString()); } catch { }
            return ok ? 0 : 1;
        }
    }
}
