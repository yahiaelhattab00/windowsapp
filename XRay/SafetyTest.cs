using System;
using System.Collections.Generic;
using System.Drawing;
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

                // 3.10: the date an X-ray was taken can be corrected; the first one is kept
                string dl = Path.Combine(root, "dates"); Directory.CreateDirectory(dl);
                File.WriteAllText(Path.Combine(dl, "xray-data.json"), "{\"Patients\":[],\"Images\":[{\"Id\":\"d1\",\"PatientId\":\"p1\",\"File\":\"Images/a.png\",\"Taken\":\"2026-01-02 10:00:00\"}],\"Series\":[],\"NextCode\":2}", Encoding.UTF8);
                var dll = new LocalLibrary(dl); var open = dll.GetImage("d1");
                dll.SetTaken("d1", new DateTime(2025, 12, 31, 9, 0, 0)); dll.SetTaken("d1", new DateTime(2025, 12, 30, 9, 0, 0));
                open.Note = "still open"; dll.Update(open);
                var d1 = new LocalLibrary(dl).GetImage("d1");
                check(d1.Taken == "2025-12-30 09:00:00" && d1.TakenWas == "2026-01-02 10:00:00" && d1.Note == "still open", "a corrected date stays, the first one is kept, and an X-ray that was open before doesn't bring the old date back");

                // 4b. a save that can't be written (file held by another program, disk full) is noticed, kept in memory and written later
                string held = Path.Combine(root, "held"); Directory.CreateDirectory(held);
                var hl = new LocalLibrary(held);
                hl.SavePatient(new Patient { Id = "h1", Name = "First" });
                check(Store.SaveError == null, "a save that worked leaves no warning");
                using (new FileStream(Path.Combine(held, "xray-data.json"), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    hl.SavePatient(new Patient { Id = "h2", Name = "Second" });
                    check(Store.SaveError != null, "a save that failed is noticed, not only logged");
                    check(!Store.RetrySaves(), "the warning stays while the file still can't be written");
                }
                check(Store.RetrySaves() && Store.SaveError == null, "the failed save works again once the file is free");
                check(new LocalLibrary(held).Patients().Count == 2, "nothing entered while saving failed is lost");

                // 5. clinic app: empty never wipes
                var pt = new Patient { Id = "p1", Name = "Old name", Phone1 = "0100", Address = "Damietta", MedicalHistory = "allergy note" };
                ClinicSync.Fill(pt, new Dictionary<string, object> { { "n", "" }, { "p1", "" }, { "a", "" }, { "m", "" } });
                check(pt.Name == "Old name" && pt.Phone1 == "0100" && pt.Address == "Damietta" && pt.MedicalHistory == "allergy note", "blank fields from the clinic app don't wipe details here");
                ClinicSync.Fill(pt, new Dictionary<string, object> { { "p1", "0111" }, { "m", "new note" } });
                check(pt.Phone1 == "0111" && pt.MedicalHistory == "new note", "real changes from the clinic app still come in");

                // 5b. the clinic schedule on the home page: bookings in time order, each matched to the right patient here
                var raw = new List<Dictionary<string, object>> {
                    new Dictionary<string, object> { { "d", "2026-12-21" }, { "t", "16:00" }, { "n", "Mona Adel" }, { "p", "1000000002" }, { "x", "" }, { "op", "Endo" }, { "s", "Scheduled" } },
                    new Dictionary<string, object> { { "d", "2026-12-21" }, { "t", "09:30" }, { "n", "Someone Else" }, { "p", "" }, { "x", "k7" }, { "op", "" }, { "s", "Done" } },
                    new Dictionary<string, object> { { "d", "2026-12-21" }, { "t", "" }, { "n", "New Walk In" }, { "p", "01055555555" }, { "x", "" }, { "op", "Check" }, { "s", "Scheduled" } },
                    new Dictionary<string, object> { { "d", "bad" }, { "t", "10:00" }, { "n", "Broken" } },
                    new Dictionary<string, object> { { "d", "2026-12-22" }, { "t", "10:00" }, { "n", "" } } };
                var bk = ClinicSync.Parse(raw);
                check(bk.Count == 3 && bk[0].Name == "Someone Else" && bk[1].Name == "Mona Adel" && bk[2].Name == "New Walk In", "schedule bookings come in time order, a booking with no time last, broken lines left out");
                check(bk[0].Done && !bk[1].Done && bk[1].Time == new TimeSpan(16, 0, 0), "a booking keeps its time and whether it is done");
                var here = new List<Patient> {
                    new Patient { Id = "k7", Name = "Ahmed K" },
                    new Patient { Id = "m1", Name = "Mona  Adel", Phone1 = "01000000009" },
                    new Patient { Id = "m2", Name = "Mona Adel", Phone1 = "01000000002" },
                    new Patient { Id = "r1", Name = "New Walk In", Phone1 = "01055555555", Removed = true } };
                check(ClinicSync.Match(bk[0], here) != null && ClinicSync.Match(bk[0], here).Id == "k7", "a booking linked to an X-Ray patient opens that patient, whatever the name");
                var mm = ClinicSync.Match(bk[1], here);
                check(mm != null && mm.Id == "m2", "with two patients of the same name, the phone picks the right one (the clinic sheet's phone has no first 0)");
                check(ClinicSync.Match(bk[2], here) == null, "a removed patient is not offered for a booking (it is added as a new patient)");
                check(ClinicSync.Match(new ClinicSync.Booking { Name = "Mona Adel", Phone = "", XId = "" }, here) == null, "two patients of the same name and no phone: none is guessed");
                check(ClinicSync.Match(new ClinicSync.Booking { Name = "ahmed  k", Phone = "", XId = "" }, here).Id == "k7", "one patient of that name and no phone: that patient");
                var d21 = new DateTime(2026, 12, 21);
                check(ClinicSync.BookedText(here[2], bk, here, d21) == "Already on the schedule today at 4:00 PM." && ClinicSync.BookedText(here[2], bk, here, d21.AddDays(-1)).Contains("tomorrow"), "Add to schedule says when the patient is already booked");
                check(ClinicSync.BookedText(here[1], bk, here, d21) == "" && ClinicSync.BookedText(here[2], bk, here, d21.AddDays(1)) == "", "Add to schedule: another patient of the same name, or yesterday's list, is not taken for this patient's booking");
                // 5c. a status set here shows at once, before the clinic app has it; Done brings the finish time and the case timer
                var day1 = new List<Dictionary<string, object>> { new Dictionary<string, object> { { "id", "A1" }, { "d", "2026-12-21" }, { "t", "10:00" }, { "n", "Ahmed K" }, { "x", "k7" }, { "s", "Scheduled" } } };
                long at = (long)(new DateTime(2026, 12, 21, 15, 10, 0, DateTimeKind.Local).ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                var q1 = new Dictionary<string, object> { { "id", "A1" }, { "status", "Done" }, { "at", at }, { "sec", 2110.0 } };
                var o1 = ClinicSync.Parse(ClinicSync.Overlaid(day1, new List<Dictionary<string, object>> { q1 }))[0];
                check(o1.Done && o1.FinText == "finished 3:10 PM · case 35 min", "a visit marked Done shows its finish time and case time: " + o1.FinText);
                var o2 = ClinicSync.Parse(ClinicSync.Overlaid(day1, new List<Dictionary<string, object>> { q1, new Dictionary<string, object> { { "id", "A1" }, { "status", "Postponed" } } }))[0];
                check(o2.Off && o2.Fin == o1.Fin && ClinicSync.BookedText(here[0], new List<ClinicSync.Booking> { o2 }, here, d21) == "", "another status keeps the finish time; a postponed visit doesn't count as booked");
                check(ClinicSync.Parse(day1)[0].Status == "Scheduled", "the list from the clinic app itself isn't changed");
                var held0 = Cases.All();
                if (held0.Count == 0)
                {
                    var tp = new Patient { Id = "timer1", Name = "Timer" };
                    var tc = Cases.Start(tp, false); tc.Start = DateTime.Now.AddMinutes(-40).ToString("yyyy-MM-dd HH:mm:ss"); tc.PausedSeconds = 300; tc.PausedAt = DateTime.Now.AddMinutes(-5).ToString("yyyy-MM-dd HH:mm:ss");
                    check(Cases.Finish("someone else") == 0 && Cases.Active == tc, "Done on another patient leaves the running timer alone");
                    double s1 = Cases.Finish("timer1");
                    check(Cases.Active == null && Math.Abs(s1 - 1800) < 5, "Done stops a paused timer and leaves the pauses out: " + s1);
                    check(DateTime.Now.Hour == 0 || Math.Abs(Cases.Finish("timer1") - s1) < 1, "a timer ended before Done still gives its time");
                    Cases.Delete(tc);
                }
                check(ClinicSync.PhoneForHere("1055555555") == "01055555555" && ClinicSync.PhoneForHere("01055555555") == "01055555555", "a mobile the clinic sheet kept without its first 0 gets it back on the new patient card");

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

                // 7b. the four looks (2.84): a new X-ray opens in HD; HD, Endo, Inverse and Color each set one clear look,
                // a second press of Endo, Inverse or Color goes back to HD, and the sliders are left alone
                int keepDefault = Settings.DefaultStyleNow; Settings.DefaultStyleNow = Settings.KpStyle;
                try
                {
                    var lx = new XImage { Id = "look", Style = -1, Brightness = 15, Sharpen = 2 };
                    check(Looks.Of(lx) == Looks.HD, "looks: a new X-ray with no look of its own opens in HD");
                    bool each = true;
                    for (int k = Looks.HD; k <= Looks.Color; k++) { Looks.Apply(lx, k); if (Looks.Of(lx) != k) each = false; }
                    check(each, "looks: HD, Endo, Inverse and Color each show as the look that's on");
                    Looks.Apply(lx, Looks.Endo); check(lx.Filter == 1 && !lx.Invert && lx.Style == Settings.KpStyle, "looks: Endo is HD's base with the endo filter");
                    Looks.Apply(lx, Looks.Inverse); check(lx.Filter == 0 && lx.Invert, "looks: Inverse is HD in negative");
                    Looks.Apply(lx, Looks.Color); check(lx.Filter == 2 && !lx.Invert, "looks: Color is HD with the density colours");
                    check(Looks.Toggled(lx, Looks.Color) == Looks.HD && Looks.Toggled(lx, Looks.Endo) == Looks.Endo, "looks: pressing Color again goes back to HD, another look switches to it");
                    check(lx.Brightness == 15 && lx.Sharpen == 2, "looks: brightness and sharpen stay as he set them");
                    lx.Filter = 3; check(Looks.Of(lx) == Looks.Other, "looks: the D1–D5 map lights none of the four");
                    lx.Filter = 0; lx.Invert = false; lx.Style = 1; check(Looks.Of(lx) == Looks.Other, "looks: an older style (Natural) lights none of the four");
                    lx.Style = 2; lx.Filter = 1; check(Looks.Of(lx) == Looks.Endo, "looks: Endo saved on an older style still shows as Endo");
                    var saved = new XImage { Id = "own", Style = Settings.OriginalStyle };
                    check(Looks.Of(saved) == Looks.Other && ImageOps.StyleOf(saved) == Settings.OriginalStyle, "looks: an X-ray with its own saved look keeps it (HD is only the default)");
                }
                finally { Settings.DefaultStyleNow = keepDefault; }

                // 8. phone copies (2.77): every patient, not removed, in range; the version follows the look; copies fit the clinic app
                var ps = new Settings();
                check(PhoneCopy.Months(0) == 12 && PhoneCopy.Months(1) == 3 && PhoneCopy.Months(2) == 0 && PhoneCopy.Months(3) == -1, "online copies: the range setting means 12 months, 3 months, all, or off");
                var now = new DateTime(2026, 12, 17, 12, 0, 0);
                var imgs = new List<XImage> {
                    new XImage { Id = "a", PatientId = "p1", Taken = "2026-12-01 10:00:00" },
                    new XImage { Id = "b", PatientId = "p1", Taken = "2026-12-02 10:00:00", Hidden = true },
                    new XImage { Id = "c", PatientId = "", Taken = "2026-12-03 10:00:00" },
                    new XImage { Id = "d", PatientId = "p2", Taken = "2026-12-04 10:00:00" },
                    new XImage { Id = "e", PatientId = "p1", Taken = "2025-06-01 10:00:00" } };
                check(string.Join(",", PhoneCopy.Wanted(ps, imgs, now).Select(x => x.Id)) == "a,d", "online copies: X-rays of every patient, not removed, filed, and within 12 months");
                ps.PhoneCopies = 2; check(string.Join(",", PhoneCopy.Wanted(ps, imgs, now).Select(x => x.Id)) == "a,d,e", "online copies: All includes older X-rays");
                ps.PhoneCopies = 3; check(PhoneCopy.Wanted(ps, imgs, now).Count == 0, "online copies: Off sends nothing (and the clinic app's copies are taken off)");
                ps.PhoneCopies = 0;
                string pcFile = Path.Combine(Path.GetTempPath(), "phone-copy-" + Guid.NewGuid().ToString("N") + ".png");
                using (var pb = new Bitmap(400, 300)) pb.Save(pcFile, System.Drawing.Imaging.ImageFormat.Png);
                try
                {
                    var full = PhoneCopy.FilesOf(new[] { "p1", "p2", "", "p1" }, id => new List<XImage> { new XImage { Id = "f" + id, PatientId = id, File = pcFile, Taken = "2026-12-01 10:00:00" } });
                    check(string.Join(",", full.Select(x => x.Id)) == "fp1,fp2", "online copies: every patient's X-rays are read, once each");
                    check(PhoneCopy.Make(full[0]) != null, "online copies: a copy is really made from an X-ray file");
                    check(PhoneCopy.Make(new XImage { Id = "n", PatientId = "p1", File = pcFile + ".gone" }) == null, "online copies: an X-ray without its file is left out");
                    check(PhoneCopy.Ver(full[0]) != PhoneCopy.Ver(new XImage { Id = "n", PatientId = "p1" }), "online copies: the version knows the file");
                }
                finally { try { File.Delete(pcFile); } catch { } }
                var vx = new XImage { Id = "v", PatientId = "p1" }; string v1 = PhoneCopy.Ver(vx);
                check(v1 == PhoneCopy.Ver(vx), "online copies: an unchanged X-ray keeps its version (not sent again)");
                vx.Brightness = 20; string v2 = PhoneCopy.Ver(vx); vx.Brightness = 0; vx.Rotation = 90; string v3 = PhoneCopy.Ver(vx);
                check(v2 != v1 && v3 != v1 && v3 != v2, "online copies: a brightness change or a turn makes a new version, so the phone shows it");
                using (var big = new Bitmap(3000, 2000, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    var rnd = new Random(7);
                    using (var g = Graphics.FromImage(big)) for (int i = 0; i < 4000; i++) using (var br = new SolidBrush(Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256)))) g.FillRectangle(br, rnd.Next(3000), rnd.Next(2000), 40, 40);
                    var cp = PhoneCopy.Make(big);
                    check(cp != null && cp.W == 3000 && cp.H == 2000 && cp.Thumb[0] == 0xFF && cp.Thumb[1] == 0xD8 && cp.Full[0] == 0xFF && cp.Full[1] == 0xD8 && cp.Thumb.Length + cp.Full.Length < 6 * 1024 * 1024 && cp.Thumb.Length < cp.Full.Length,
                        "online copies: a full-size JPEG and a small one, together under the clinic app's 6 MB" + (cp == null ? "" : " (" + cp.Thumb.Length / 1024 + " KB + " + cp.Full.Length / 1024 + " KB)"));
                    using (var small = new Bitmap(800, 600)) { var cs = PhoneCopy.Make(small); check(cs != null && cs.W == 800 && cs.H == 600, "online copies: a small X-ray is never made bigger"); }
                }

                ClicksDuringCopies(Path.Combine(root, "clicks"), check);

                string baby; var ct = PatientCardForm.ClinicTeeth("16 36 47 21 55", out baby);
                check(string.Join(",", ct) == "UR6,LL6,LR7,UL1" && baby == "55", "new patient tooth: FDI teeth become the clinic app's codes (baby teeth go in the notes)");

                // phone search with Arabic digits, and the 12-month count
                check(Store.Digits("٠١٠ ١٢٣-٤٥") == "01012345" && Store.Digits("۰۹") == "09" && Store.Digits("010 12") == "01012", "phone digits: ٠١٠ typed on an Arabic keyboard is 010");
                var yNow = new DateTime(2026, 12, 23, 12, 0, 0);
                var yl = new[] { "2026-12-01 10:00:00", "2025-12-24 10:00:00", "2025-12-20 10:00:00", "" }.Select(t => new XImage { Taken = t }).ToList();
                yl.Add(new XImage { Taken = "2026-11-01 10:00:00", Hidden = true });
                check(Store.InLastYear(yl, yNow) == 2, "12-month count: older, undated and removed X-rays aren't counted");

                BackupUpdate(Path.Combine(root, "usb"), check);
                MergeChoices(folder, root, check);

                try { Directory.Delete(root, true); } catch { }
            }
            catch (Exception ex) { check(false, "the test itself failed: " + ex); }
            try { File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString()); } catch { }
            return ok ? 0 : 1;
        }

        /// <summary>3.3.2: while an online copy is being made, a click on the open X-ray must not wait for it, and the copies
        /// must not push the open X-ray's finished picture out of memory.</summary>
        static void ClicksDuringCopies(string dir, Action<bool, string> check)
        {
            Directory.CreateDirectory(dir);
            var made = new List<string>(); var started = new System.Threading.ManualResetEventSlim();
            Func<string, XImage> xray = name =>
            {
                string f = Path.Combine(dir, name + ".png"); var px = new ushort[240 * 180];
                for (int i = 0; i < px.Length; i++) px[i] = (ushort)(i % 240 * 270);
                Levels.WriteGray16(f, px, 240, 180, 96, 96, true);
                return new XImage { Id = name, PatientId = "p", File = f, Style = Settings.KpStyle, LowDose = LowDose.Off };
            };
            try
            {
                KpHd.TestMake = (src, dst) =>
                {
                    string n = Path.GetFileNameWithoutExtension(src);
                    lock (made) made.Add(n);
                    if (n.StartsWith("copy")) { started.Set(); System.Threading.Thread.Sleep(n == "copy0" ? 3000 : 1); }
                    using (var b = new Bitmap(240, 180)) b.Save(dst, System.Drawing.Imaging.ImageFormat.Png);
                    return true;
                };
                var open = xray("open"); var g = ImageLoader.Load(open.FullPath);
                var first = KpHd.For(open, g);
                check(first != null, "clicks during copies: the open X-ray has its HD picture");
                var copies = Enumerable.Range(0, 6).Select(i => xray("copy" + i)).ToList();
                var job = System.Threading.Tasks.Task.Run(() => copies.All(x => PhoneCopy.Make(x) != null));
                started.Wait(20000);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                KpHd.For(open, g);
                long ms = sw.ElapsedMilliseconds;
                check(ms < 1000, "clicks during copies: a click on the open X-ray doesn't wait for the copy (" + ms + " ms)");
                check(job.Result, "clicks during copies: the copies are still made");
                check(ReferenceEquals(KpHd.For(open, g), first), "clicks during copies: the open X-ray's picture stays in memory");
            }
            finally
            {
                KpHd.TestMake = null;
                try { foreach (var n in made.Distinct()) foreach (var f in Directory.GetFiles(KpHd.CacheDir, n + "-*")) File.Delete(f); } catch { }
            }
        }

        /// <summary>Merging two copies of a patient that differ: the chosen name and details stay, nothing of either is lost, and undo
        /// puts both back. Also saves a picture of the window that asks (merge-ask.png).</summary>
        static void MergeChoices(string folder, string root, Action<bool, string> check)
        {
            var home = typeof(Settings).GetField("dir", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var recs = typeof(Merges).GetField("recs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            object oldHome = home.GetValue(null); var oldSettings = Settings.Current;
            try
            {
                string data = Path.Combine(root, "mdata"), hm = Path.Combine(root, "mhome"), pic = Path.Combine(root, "m.png");
                Directory.CreateDirectory(hm); home.SetValue(null, hm); recs.SetValue(null, null);
                using (var b = new Bitmap(20, 20)) b.Save(pic, System.Drawing.Imaging.ImageFormat.Png);
                var s = new Settings { DataDir = data, KpDataDir = "" }; Settings.Current = s; Store.Open(data, s);
                Action fresh = () =>
                {
                    Store.Lib.SavePatient(new Patient { Id = "k", Code = "5", Name = "Sara Nabil Test", Phone1 = "01000000009", Address = "Nine street", MedicalHistory = "Diabetes", Notes = "Keep note" });
                    Store.Lib.SavePatient(new Patient { Id = "o", Code = "8", Name = "Sarah Nabil Test", Phone1 = "+201000000010", Phone2 = "01000000011", BirthDate = "1990-05-01", Address = "Ten street", Email = "a@example.com", MedicalHistory = "diabetes\r\nPenicillin allergy", Notes = "Other note" });
                };
                fresh(); Store.Lib.AddImage(pic, "o", DateTime.Now, null);
                var q = Merges.Differences(new[] { Store.GetPatient("k"), Store.GetPatient("o") });
                check(string.Join(",", q.Select(x => x.Field)) == "Name,Phone1,Address", "merge: asks about the name, phone and address, not about what only one of them has: " + string.Join(",", q.Select(x => x.Field)));
                check(Merges.Differences(new[] { new Patient { Name = "A", Phone1 = "01000000009" }, new Patient { Name = "A", Phone1 = "+20 100 000 0009" } }).Count == 0, "merge: the same phone written in two ways is not asked about");

                using (var f = new MergeAsk(Store.GetPatient("k"), q, true))
                {
                    f.StartPosition = System.Windows.Forms.FormStartPosition.Manual; f.Location = new Point(0, 0); f.Show(); System.Windows.Forms.Application.DoEvents();
                    Func<System.Windows.Forms.Control, IEnumerable<System.Windows.Forms.Control>> all = null; all = c => c.Controls.Cast<System.Windows.Forms.Control>().SelectMany(x => new[] { x }.Concat(all(x)));
                    var go = all(f).OfType<Pill>().Single(x => x.Text == "Merge"); var rb = all(f).OfType<System.Windows.Forms.RadioButton>().ToList();
                    bool none = !go.Enabled && rb.Count == 6 && rb.All(x => !x.Checked);
                    rb[1].Checked = true; rb[3].Checked = true; bool part = !go.Enabled; rb[4].Checked = true;
                    System.Windows.Forms.Application.DoEvents();
                    check(none && part && go.Enabled, "merge: nothing is chosen in advance, and Merge works only after every choice");
                    check(f.Chosen["Name"] == "Sarah Nabil Test" && f.Chosen["Phone1"] == "+201000000010" && f.Chosen["Address"] == "Nine street", "merge: the window gives back what was chosen");
                    check(f.ClientRectangle.Contains(f.RectangleToClient(go.Parent.RectangleToScreen(go.Bounds))), "merge: the Merge button is inside the window");
                    using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(Path.Combine(folder, "merge-ask.png")); }
                    f.Close();
                }

                Merges.Rec rec; int left = Merges.Merge("o", "k", out rec, new Dictionary<string, string> { { "Name", "Sarah Nabil Test" }, { "Phone1", "+201000000010" }, { "Address", "Nine street" } });
                var k = Store.GetPatient("k");
                check(left == 0 && Store.ImagesOf("k", true).Count == 1 && k.Name == "Sarah Nabil Test" && k.Phone1 == "+201000000010" && k.Phone2 == "01000000009" && k.Address == "Nine street" && k.BirthDate == "1990-05-01" && k.Email == "a@example.com", "merge: the chosen values stay, the other phone goes to the second box, empty details are filled");
                check(k.MedicalHistory == "Diabetes\r\nPenicillin allergy" && k.Notes == "Keep note\r\nOther note\r\nMerged with Sarah Nabil Test #8. Also written before: name: Sara Nabil Test; phone: 01000000011; address: Ten street", "merge: medical history is joined and what wasn't chosen is in the notes: " + k.Notes.Replace("\r\n", " | "));
                Merges.Undo(rec); k = Store.GetPatient("k"); var o = Store.GetPatient("o");
                check(k.Name == "Sara Nabil Test" && k.Phone1 == "01000000009" && k.Phone2 == "" && k.BirthDate == "" && k.Email == "" && k.MedicalHistory == "Diabetes" && k.Notes == "Keep note" && o != null && o.Name == "Sarah Nabil Test" && Store.ImagesOf("o", true).Count == 1, "merge: undo puts both patients back as they were");
                Merges.Merge("o", "k", out rec); k = Store.GetPatient("k");
                check(k.Name == "Sara Nabil Test" && k.Phone1 == "01000000009" && k.Notes.Contains("name: Sarah Nabil Test") && k.Notes.Contains("address: Ten street"), "merge: without choices (an older clinic app) the kept patient's own values stay and the others are in the notes");
                k.Address = "Edited later"; Store.Lib.SavePatient(k); Merges.Undo(rec);
                check(Store.GetPatient("k").Address == "Edited later" && Store.GetPatient("k").Notes == "Keep note", "merge: undo leaves what was edited after the merge");
            }
            finally { home.SetValue(null, oldHome); Settings.Current = oldSettings; recs.SetValue(null, null); }
        }

        /// <summary>Back up now: "Update the old one" replaces the newest backup only when nothing would be lost; "Make a new save" keeps both.</summary>
        static void BackupUpdate(string root, Action<bool, string> check)
        {
            var home = typeof(Settings).GetField("dir", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            object oldHome = home.GetValue(null); var oldSettings = Settings.Current;
            try
            {
                string data = Path.Combine(root, "data"), drive = Path.Combine(root, "drive"), pic = Path.Combine(root, "x.png");
                Directory.CreateDirectory(drive); Directory.CreateDirectory(Path.Combine(root, "home"));
                home.SetValue(null, Path.Combine(root, "home"));        // never this PC's own settings
                using (var b = new Bitmap(20, 20)) b.Save(pic, System.Drawing.Imaging.ImageFormat.Png);
                var s = new Settings { DataDir = data, KpDataDir = "", BackupDir = drive }; Settings.Current = s;
                Store.Open(data, s);
                Store.Lib.SavePatient(new Patient { Id = "b1", Name = "Backup One" });
                var x1 = Store.Lib.AddImage(pic, "b1", DateTime.Now.AddDays(-1), null);
                var ph = Photos.Add("b1", pic);
                Func<bool, string> run = u => { System.Threading.Thread.Sleep(1100); return UsbBackup.RunNow(null, u).Result; };   // the lists are named to the second

                check(UsbBackup.Newest(s) == null, "backup: no old backup is found on an empty drive (nothing to ask)");
                run(true);
                string loose = UsbBackup.FileFor(new XImage { Id = "kpf:152/a.jpg", File = "a.jpg" }, "152"), plain = UsbBackup.FileFor(new XImage { Id = "abc", File = "x.PNG" }, "152");
                string to = new FileInfo(Path.Combine(drive, loose)).FullName; Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(pic, to);
                check(File.Exists(to) && Path.GetDirectoryName(loose) == Path.Combine("files", "152") && plain == Path.Combine("files", "152", "abc.png"), "backup: a loose KP file gets a name Windows accepts, other X-rays keep theirs: " + loose);
                var one = UsbBackup.Snapshots(drive);
                check(one.Count == 1 && UsbBackup.Newest(s) != null, "backup: the first one is made and found");
                check(UsbBackup.FindDir(drive) == drive && UsbBackup.FindDir(UsbBackup.Root(drive)) == drive && UsbBackup.FindDir(Path.Combine(UsbBackup.Root(drive), "files")) == drive
                    && UsbBackup.FindDir(root) == drive && UsbBackup.FindDir(data) == null && KpLibrary.FindRoot(drive) == null, "backup: chosen as KP's folder (as from iCloud), it is recognised as a backup, a plain folder isn't");
                string kpf = Path.Combine(root, "kpf"); Directory.CreateDirectory(Path.Combine(kpf, "sqlite")); Directory.CreateDirectory(Path.Combine(kpf, "patients")); File.WriteAllText(Path.Combine(kpf, "sqlite", "ypb.db"), "");
                check(KpLibrary.FindRoot(kpf) == kpf && KpLibrary.FindRoot(Path.Combine(kpf, "sqlite")) == kpf && KpLibrary.FindRoot(Path.Combine(kpf, "patients")) == kpf && KpLibrary.FindRoot(data) == null, "KP's folder: found also from its sqlite or patients folder");
                Store.Lib.AddImage(pic, "b1", DateTime.Now, null);
                string said = run(true);
                var two = UsbBackup.Snapshots(drive);
                check(two.Count == 1 && two[0] != one[0] && UsbBackup.Read(two[0]).Images.Count == 2 && said.Contains("Old backup updated") && said.Contains("(1 new files"), "backup: updating replaces the old one and copies only the new X-ray: " + said);
                run(false);
                check(UsbBackup.Snapshots(drive).Count == 2, "backup: a new save keeps the old one beside it");
                string copy = Directory.GetFiles(Path.Combine(UsbBackup.Root(drive), "photos"), ph.File, SearchOption.AllDirectories).Single();
                File.WriteAllBytes(copy, new byte[] { 1 });              // a copy cut short
                run(true);
                check(new FileInfo(copy).Length == new FileInfo(pic).Length && Directory.GetFiles(drive, "*.part", SearchOption.AllDirectories).Length == 0, "backup: a damaged copy is made again, no half copies left");
                // a drive that is too small: nothing is copied, the old backup stays, and the result says how much is missing
                Store.Lib.AddImage(pic, "b1", DateTime.Now, null);
                int files = Directory.GetFiles(drive, "*", SearchOption.AllDirectories).Length;
                UsbBackup.TestFree = d => 1000;
                try { said = run(true); } finally { UsbBackup.TestFree = null; }
                check(said.Contains("not enough space") && Directory.GetFiles(drive, "*", SearchOption.AllDirectories).Length == files, "backup: a drive that is too small is refused before anything is copied: " + said);
                var late = new Settings { BackupDir = drive, BackupEvery = 1, BackupLast = DateTime.Now.AddDays(-9).ToString("yyyy-MM-dd HH:mm:ss") };
                check(UsbBackup.Late(late, DateTime.Now) != null && UsbBackup.Late(late, DateTime.Now.AddDays(-5)) == null && UsbBackup.Late(new Settings { BackupDir = drive, BackupEvery = 1 }, DateTime.Now) == null, "backup: a week without a finished backup is said, a new one isn't");
                check(UsbBackup.SameDrive(@"C:\a", @"c:\b\c") && !UsbBackup.SameDrive(@"C:\a", @"D:\a") && !UsbBackup.SameDrive(@"\\pc\x", @"\\pc\x"), "backup: the same drive as the X-rays is noticed");
                var ver = new XImage { Id = "v", File = pic }; string plainVer = PhoneCopy.Ver(ver); ver.LowDose = LowDose.On;
                check(PhoneCopy.Ver(ver) != plainVer, "online copy: made again after the grain is cleaned");
                check(MainForm.WhatsAppNumber(new Patient { Phone1 = "02 2345678", Phone2 = "٠١٠ ٠٠٠٠ ٠٠٠١" }) == "201000000001", "WhatsApp: the first number that is a mobile is used");
                var x3 = Store.Lib.AddImage(pic, "b1", DateTime.Now, null);
                int had = UsbBackup.Snapshots(drive).Count;
                using (new FileStream(x3.FullPath, FileMode.Open, FileAccess.Read, FileShare.None)) said = run(true);
                check(UsbBackup.Snapshots(drive).Count == had && said.Contains("Old backup updated, with problems"), "backup: a file that never could be copied is reported, and doesn't stop the update: " + said);
                // iCloud: a new X-ray goes there by itself, with one list a day, and nothing is written when there is nothing new
                string cloud = Path.Combine(root, "iCloudDrive", "X-Ray"); Directory.CreateDirectory(cloud);
                check(UsbBackup.InICloud(cloud) && !UsbBackup.InICloud(drive) && UsbBackup.NewOnes() == null, "iCloud: other places keep to their schedule");
                s.BackupDir3 = cloud; s.BackupEvery = 1;
                said = UsbBackup.NewOnes(); int lists = UsbBackup.Snapshots(cloud).Count; string list1 = UsbBackup.Snapshots(cloud).FirstOrDefault();
                System.Threading.Thread.Sleep(1100);
                var x4 = Store.Lib.AddImage(pic, "b1", DateTime.Now, null);
                string said2 = UsbBackup.NewOnes(); var after = UsbBackup.Snapshots(cloud);
                var snap4 = after.Count > 0 ? UsbBackup.Read(after[0]) : new UsbBackup.Snapshot(); var in4 = snap4.Images.FirstOrDefault(i => i.X.Id == x4.Id);
                check(lists == 1 && after.Count == 1 && after[0] != list1 && in4 != null && File.Exists(Path.Combine(UsbBackup.Root(cloud), in4.File)), "iCloud: a new X-ray is copied at once and listed: " + said + " / " + said2);
                check(UsbBackup.NewOnes() == null && UsbBackup.Snapshots(cloud).SequenceEqual(after), "iCloud: nothing new, nothing written");
                if (in4 != null)
                {
                    var stamp = Directory.GetFiles(cloud, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => File.GetLastWriteTimeUtc(f));
                    using (var seen = BackupView.Picture(in4, UsbBackup.Root(cloud)))
                    using (var bv = new BackupView(snap4, UsbBackup.Root(cloud), snap4.Patients[0]))
                        check(seen != null && seen.Width == 20 && bv.Count == snap4.Images.Count(i => i.X.PatientId == "b1" && !i.X.Hidden), "iCloud: the X-rays open from the backup");
                    check(Directory.GetFiles(cloud, "*", SearchOption.AllDirectories).All(f => stamp.ContainsKey(f) && stamp[f] == File.GetLastWriteTimeUtc(f)), "iCloud: looking changes nothing there");
                }
                // another PC gets them from iCloud by itself: only reads, newest first, and knows what it lacks
                {
                    var asked = new List<string>(); var stamp = Directory.GetFiles(cloud, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => File.GetLastWriteTimeUtc(f));
                    ICloudGet.TestOnline = f => { asked.Add(f); return true; };
                    try { ICloudGet.Pass(cloud); ICloudGet.Pass(cloud); } finally { ICloudGet.TestOnline = null; }
                    check(ICloudGet.Ready && asked.Count == ICloudGet.Snap.Images.Count && asked.Count > 0, "from iCloud: every X-ray is brought down once: " + ICloudGet.Status);
                    check(Directory.GetFiles(cloud, "*", SearchOption.AllDirectories).All(f => stamp.ContainsKey(f) && stamp[f] == File.GetLastWriteTimeUtc(f)), "from iCloud: nothing there is written");
                    var me = new Patient { Id = "other-pc", Name = "backup one" }; var there = ICloudGet.Find(me);
                    var mine = Store.ImagesOf("b1", true);
                    check(there != null && there.Id == "b1" && ICloudGet.Find(new Patient { Id = "b1", Name = "Somebody Else" }) == null, "from iCloud: the patient is found by name, never by number alone");
                    int none = ICloudGet.NotHere(there, mine).Count, one4 = ICloudGet.NotHere(there, mine.Where(x => x.Id != x4.Id).ToList()).Count;
                    check(none == 0 && one4 == 1, "from iCloud: only the X-rays this PC lacks are offered (" + none + ", " + one4 + ")");
                    var seenS = new Settings(); int fresh0 = ICloudGet.Unseen(seenS); seenS.ICloudSeen = "2000-01-01 00:00:00";
                    check(fresh0 == 0 && ICloudGet.Unseen(seenS) > 0, "from iCloud: new X-rays are counted from the first look on");
                }
                // edits made on the other PC reach the clinic PC: the clinic app is played by a small list here
                {
                    var js = new System.Web.Script.Serialization.JavaScriptSerializer(); var rows = new List<Dictionary<string, object>>(); var answers = new List<object>(); bool atClinic = false;
                    ClinicEdits.TestReset();
                    ClinicEdits.TestPost = body =>
                    {
                        var b = js.Deserialize<Dictionary<string, object>>(body); var got = new List<object>();
                        foreach (Dictionary<string, object> e in (System.Collections.IEnumerable)b["send"]) { got.Add(e["id"]); rows.Add(e); }
                        foreach (Dictionary<string, object> a in (System.Collections.IEnumerable)b["done"]) { rows.RemoveAll(q => (string)q["id"] == (string)a["id"]); answers.Add(a); }
                        foreach (var sid in (System.Collections.IEnumerable)b["seen"]) answers.RemoveAll(a => (string)((Dictionary<string, object>)a)["id"] == (string)sid);
                        return js.Serialize(new Dictionary<string, object> { { "ok", true }, { "got", got }, { "edits", (bool)b["pull"] ? rows : new List<Dictionary<string, object>>() }, { "answers", atClinic ? new List<object>() : answers } });
                    };
                    Action home1 = () => { atClinic = false; s.BackupDir3 = ""; ClinicEdits.Pass(); }, clinic1 = () => { atClinic = true; s.BackupDir3 = cloud; ClinicEdits.Pass(); };
                    try
                    {
                        s.BackupDir3 = "";
                        var was = Store.GetImage(x4.Id); var file = File.ReadAllBytes(x4.FullPath);
                        Func<Action<XImage>, XImage> edit = f => { var z = was.Copy(); f(z); return z; };
                        ClinicEdits.Record(was, edit(z => z.Rotation = 90));
                        ClinicEdits.Record(edit(z => z.Rotation = 90), edit(z => { z.Rotation = 180; z.Note = "From home"; z.Marks.Add(new Mark { Text = "a", P = new List<double> { 0.1, 2, 3, 4 } }); }));
                        check(ClinicEdits.Waiting == 1, "edits: several changes of one X-ray are one edit");
                        ClinicEdits.Record(edit(z => z.File = "only-here.png"), edit(z => { z.File = "only-here.png"; z.Rotation = 90; }));
                        check(ClinicEdits.Waiting == 1, "edits: an X-ray the clinic doesn't have isn't sent");
                        home1(); check(rows.Count == 1 && ClinicEdits.Waiting == 1 && Store.GetImage(x4.Id).Rotation == was.Rotation, "edits: sent, and nothing applied outside the clinic PC");
                        ClinicEdits.InUse = q => q == x4.Id; clinic1(); check(rows.Count == 1 && Store.GetImage(x4.Id).Rotation == was.Rotation, "edits: an X-ray open in the viewer waits");
                        ClinicEdits.InUse = q => false; clinic1(); var got4 = Store.GetImage(x4.Id);
                        check(rows.Count == 0 && got4.Rotation == 180 && got4.Note == "From home" && got4.Marks.Count == 1 && got4.Marks[0].P[0] == 0.1 && got4.Taken == was.Taken && got4.PatientId == was.PatientId, "edits: applied on the clinic PC");
                        check(File.ReadAllBytes(x4.FullPath).SequenceEqual(file), "edits: the X-ray's file stays as it was");
                        home1(); check(ClinicEdits.Waiting == 0 && ClinicEdits.ClashCount == 0 && answers.Count == 0, "edits: the answer comes back and ends it");
                        var old4 = UsbBackup.Read(UsbBackup.Snapshots(cloud)[0]); old4.Made = "2000-01-01 00:00:00"; ClinicEdits.Overlay(old4);
                        check(old4.Images.First(i => i.X.Id == x4.Id).X.Rotation == 180, "edits: shown at home before the clinic's next list");
                        // both changed the note; only home changed the teeth
                        was = Store.GetImage(x4.Id); var here2 = was.Copy(); here2.Note = "From the clinic"; Store.Lib.Update(here2);
                        ClinicEdits.Record(was, edit(z => { z.Note = "Mine"; z.Teeth = "16"; }));
                        home1(); clinic1(); got4 = Store.GetImage(x4.Id);
                        check(got4.Note == "From the clinic" && got4.Teeth == "16", "edits: changed on both PCs, the clinic's note stays and the teeth are taken");
                        home1(); check(ClinicEdits.ClashCount == 1 && ClinicEdits.Question != null, "edits: the person outside is asked");
                        ClinicEdits.TestReset(); var cl = ClinicEdits.Clashes.Single();
                        check(cl.D.Count == 1 && cl.D["Note"][0] == "From the clinic" && cl.D["Note"][1] == "Mine", "edits: the question survives a restart, with both notes");
                        ClinicEdits.Choose(cl, new List<string> { "Note" }, true); home1(); clinic1(); home1();
                        check(Store.GetImage(x4.Id).Note == "Mine" && ClinicEdits.ClashCount == 0 && ClinicEdits.Waiting == 0, "edits: \"Use mine\" replaces the clinic's");
                        var junk = new XImage(); check(!ClinicEdits.Put(junk, "Rotation", "45") && !ClinicEdits.Put(junk, "Gamma", "9999") && !ClinicEdits.Put(junk, "Hidden", "1") && !junk.Hidden, "edits: a value that makes no sense, or removing, is refused");
                        using (var bv = new BackupView(ICloudGet.Snap, ICloudGet.Root, ICloudGet.Snap.Patients.First(q => q.Id == "b1"), true)) check(bv.Controls.OfType<System.Windows.Forms.FlowLayoutPanel>().Single().Controls.OfType<System.Windows.Forms.Button>().Count() + bv.Controls.OfType<System.Windows.Forms.FlowLayoutPanel>().Single().Controls.OfType<Pill>().Count() >= 9, "edits: the clinic's X-rays have the edit buttons");
                    }
                    finally { ClinicEdits.TestPost = null; ClinicEdits.InUse = q => false; ClinicEdits.TestReset(); }
                }
                s.BackupDir3 = ""; s.BackupEvery = 0;
                File.Delete(x1.FullPath);                                // the X-ray's file is gone from this PC: the old backup is the one that knows it
                int before = UsbBackup.Snapshots(drive).Count; string newest = UsbBackup.Snapshots(drive)[0];
                said = run(true);
                check(UsbBackup.Snapshots(drive).Count == before + 1 && File.Exists(newest) && said.Contains("kept too"), "backup: an update that would lose an X-ray keeps the old backup: " + said);
            }
            finally { Settings.Current = oldSettings; home.SetValue(null, oldHome); }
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

                // 2.89: who took each X-ray, from KP's createby (a login name, or a user number looked up in KP's user table)
                using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + dbFile + ";Pooling=False"))
                {
                    c.Open();
                    foreach (var sql in new[] {
                        "alter table image add column createby text", "alter table image add column measurementFactor text", "alter table processing add column deleteflag text",
                        "create table sys_user(id integer primary key, username text, realname text)",
                        "insert into sys_user values(7, 'drsyagy', 'Dr. Syagy')",
                        "update image set createby='Clinic 2' where id=1", "update image set createby='7' where id=2" })
                        using (var cmd = c.CreateCommand()) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
                }
                var lib2 = new KpLibrary(kp, new LocalLibrary(data), new Settings());
                var i1 = lib2.GetImage("kp1"); var i2 = lib2.GetImage("kp2");
                check(i1 != null && i1.TakenBy == "Clinic 2", "a KP X-ray shows the KP login that took it (got \"" + (i1 != null ? i1.TakenBy : "none") + "\")");
                check(i2 != null && i2.TakenBy == "Dr. Syagy", "a KP X-ray recorded with a user number shows that user's name (got \"" + (i2 != null ? i2.TakenBy : "none") + "\")");
                check(lib2.KnownLogins().Contains("Clinic 2") && lib2.KnownLogins().Contains("Dr. Syagy"), "KP's logins are listed for Settings → Sensor → Taken by on this PC");

                // 3.10: a corrected date is written in KP's record, the first one is kept, and saving an X-ray that was open before doesn't bring the old date back
                using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + dbFile + ";Pooling=False"))
                {
                    c.Open();
                    using (var cmd = c.CreateCommand()) { cmd.CommandText = "drop trigger stop_test"; cmd.ExecuteNonQuery(); }
                }
                lib2.SetTaken("kp1", new DateTime(2025, 3, 4, 9, 30, 0)); lib2.SetTaken("kp1", new DateTime(2025, 3, 5, 9, 30, 0));
                lib2.Update(new XImage { Id = "kp1", PatientId = "2", Teeth = "", Note = "n", Taken = "2001-01-01 00:00:00" });
                using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + dbFile + ";Pooling=False"))
                {
                    c.Open();
                    using (var cmd = c.CreateCommand()) { cmd.CommandText = "select imageTime || '|' || annotation from image where id=1"; check(Convert.ToString(cmd.ExecuteScalar()) == "2025-03-05 09:30:00|n", "a KP X-ray's date is corrected in KP's record and stays after another change"); }
                }
                string loose = Path.Combine(p2, "loose.png"); File.WriteAllBytes(loose, new byte[] { 7, 7, 7 }); File.SetLastWriteTime(loose, new DateTime(2024, 1, 2, 3, 4, 5));
                lib2.SetTaken("kpf:2/loose.png", new DateTime(2023, 1, 1, 8, 0, 0));
                var lo = lib2.GetImage("kpf:2/loose.png"); lo.Note = "x"; lib2.Update(lo); lo = lib2.GetImage("kpf:2/loose.png");
                check(lo.Taken == "2023-01-01 08:00:00" && lo.TakenWas == "2024-01-02 03:04:05" && lo.Note == "x" && File.GetLastWriteTime(loose).Year == 2024, "a KP file with no record: the date is corrected beside it, the file isn't touched");

                // 2.99.5: the put-back list. The log names the first patient; KP's records only allow a guess.
                string lf; check(PutBack.LogTest(out lf), "put back: automatic moves are read from the log with the first patient" + (lf != "" ? " (" + lf + ")" : ""));
                using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + dbFile + ";Pooling=False"))
                {
                    c.Open();
                    foreach (var sql in new[] {
                        "alter table image add column createtime text",
                        "create table client_info(id integer primary key, client_id text)", "insert into client_info(client_id) values('Test')",     // the test doctor table has no id, so this names the app's writer
                        // kp3: Clinic 2's X-ray, changed by this app (updateby Test) 5 s after KP saved it, now on patient 2 (one of this PC's)
                        "insert into image(id, patientId, originalImage, deleteflag, createby, createtime, updatetime, updateby) values(3, '2', 'c.png', '0', 'Clinic 2', '2026-12-18 10:00:00', '2026-12-18 10:00:05', 'Test')",
                        // kp4: this PC's own X-ray on patient 2, so patient 2 counts as this PC's patient
                        "insert into image(id, patientId, originalImage, deleteflag, createby, createtime, updatetime, updateby) values(4, '2', 'd.png', '0', 'Dr. Yahia', '2026-12-18 09:00:00', '2026-12-18 09:00:00', 'Dr. Yahia')",
                        // kp5: Clinic 2 took patient 9 four minutes later (the retake): the best guess for kp3
                        "insert into image(id, patientId, originalImage, deleteflag, createby, createtime, updatetime, updateby) values(5, '9', 'e.png', '0', 'Clinic 2', '2026-12-18 10:04:00', '2026-12-18 10:04:00', 'Clinic 2')",
                        // kp6: Clinic 2's X-ray on patient 2 that this app never changed: not offered
                        "insert into image(id, patientId, originalImage, deleteflag, createby, createtime, updatetime, updateby) values(6, '2', 'f.png', '0', 'Clinic 2', '2026-12-18 08:00:00', '2026-12-18 08:30:00', 'Clinic 2')" })
                        using (var cmd = c.CreateCommand()) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
                }
                var lib3 = new KpLibrary(kp, new LocalLibrary(data), new Settings());
                var tf = lib3.TouchedFromOtherLogins("Dr. Yahia");
                var g3 = tf.FirstOrDefault(r => r.ImageId == "kp3");
                check(g3 != null && g3.NowPid == "2" && g3.BackPid == "9" && !g3.Sure, "put back: another clinic's X-ray this app filed into this PC's patient is found, with the retake's patient as the guess");
                check(!tf.Any(r => r.ImageId == "kp4" || r.ImageId == "kp5" || r.ImageId == "kp6"), "put back: this PC's own X-rays, other clinics' own patients and untouched X-rays are not offered");
                check(lib3.TouchedFromOtherLogins("").Count == 0, "put back: without this PC's KP login nothing is guessed from KP's records");
            }
            finally { dd.GetSetMethod(true).Invoke(null, new object[] { before }); }
        }
    }
}
