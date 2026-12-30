using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ElhattabXRay
{
    public class Patient
    {
        public string Id { get; set; }
        public string Code { get; set; }
        public string Name { get; set; }
        public string BirthDate { get; set; }      // yyyy-MM-dd, or "" when only the age is known
        public int AgeYears { get; set; }          // used when there is no birth date
        public string AgeOn { get; set; }          // yyyy-MM-dd the age was given
        public string Gender { get; set; }         // "", "Male", "Female"
        public string Phone1 { get; set; }
        public string Phone2 { get; set; }
        public string Address { get; set; }
        public string Email { get; set; }
        public string Notes { get; set; }
        public string MedicalHistory { get; set; }
        public string Created { get; set; }
        public bool Removed { get; set; }          // taken off the list (kept, can be put back)

        public Patient()
        {
            Id = Guid.NewGuid().ToString("N"); Code = ""; Name = ""; BirthDate = ""; AgeOn = ""; Gender = "";
            Phone1 = ""; Phone2 = ""; Address = ""; Email = ""; Notes = ""; MedicalHistory = ""; Created = Store.Now();
        }

        [ScriptIgnore]
        public string AgeText
        {
            get
            {
                DateTime b;
                if (Store.TryDate(BirthDate, out b))
                {
                    int y = DateTime.Today.Year - b.Year; if (b.Date > DateTime.Today.AddYears(-y)) y--;
                    return y.ToString();
                }
                if (AgeYears > 0)
                {
                    DateTime on; int add = Store.TryDate(AgeOn, out on) ? (int)((DateTime.Today - on).TotalDays / 365.25) : 0;
                    return (AgeYears + add).ToString();
                }
                return "";
            }
        }

        public Patient Copy() { return (Patient)MemberwiseClone(); }
        public override string ToString() { return Name; }
    }

    /// <summary>A measurement or mark drawn on an X-ray. Points are in the original file's pixels.</summary>
    public class Mark
    {
        public string Type { get; set; }           // line, poly, angle, arrow, text
        public List<double> P { get; set; }        // x0,y0,x1,y1,...
        public string Text { get; set; }
        public Mark() { Type = "line"; P = new List<double>(); Text = ""; }
    }

    public class XImage
    {
        public string Id { get; set; }
        public string PatientId { get; set; }      // "" = Inbox (not filed yet)
        public string File { get; set; }           // path inside the data folder (or full path for KP images)
        public string Source { get; set; }         // the original file KP Dental wrote (never touched)
        public string Taken { get; set; }          // yyyy-MM-dd HH:mm:ss; changed only through Store.SetTaken
        public string TakenWas { get; set; }       // the first date, when it was corrected by hand ("" = never)
        public string Teeth { get; set; }          // FDI numbers, "16 17", or "" if not labelled
        public string SeriesId { get; set; }
        public int Slot { get; set; }              // place in the series mount, -1 = none
        public int Rotation { get; set; }          // 0/90/180/270 clockwise
        public bool FlipH { get; set; }
        public int Brightness { get; set; }        // -100..100
        public int Contrast { get; set; }          // -100..100
        public int Gamma { get; set; }             // 10..300 (100 = none)
        public bool Invert { get; set; }
        public int Sharpen { get; set; }           // 0..3
        public string Note { get; set; }
        public bool Hidden { get; set; }           // "removed" from view; the file is kept
        public double MmPerPixel { get; set; }     // 0 = use the setting
        public int Style { get; set; }             // -1 = the default style (Settings), 0 Original, 1 Natural, 2 Crisp
        public int Filter { get; set; }            // 0 none, 1 Endo (canals and apices), 2 Colour (density colours)
        public int LowDose { get; set; }           // low-dose clean-up: 0 = as Settings say, 1 = on, 2 = off (2.91)
        public List<Mark> Marks { get; set; }
        public string TakenBy { get; set; }        // who took it: KP Dental's login (its createby), or this PC's choice for its own X-rays; "" = not known

        public XImage()
        {
            Id = Guid.NewGuid().ToString("N"); PatientId = ""; File = ""; Source = ""; Taken = Store.Now(); Teeth = "";
            SeriesId = ""; Slot = -1; Gamma = 100; Note = ""; Marks = new List<Mark>(); Style = -1; TakenBy = ""; TakenWas = "";
        }

        [ScriptIgnore] public string FullPath { get { return Path.IsPathRooted(File) ? Store.Moved(File) : Path.Combine(Store.DataDir, File); } }
        [ScriptIgnore] public DateTime TakenAt { get { DateTime d; return Store.TryDateTime(Taken, out d) ? d : DateTime.MinValue; } }
        public XImage Copy() { var c = (XImage)MemberwiseClone(); c.Marks = (Marks ?? new List<Mark>()).ToList(); return c; }
    }

    public class Series
    {
        public string Id { get; set; }
        public string PatientId { get; set; }
        public string Template { get; set; }
        public string Started { get; set; }
        public Series() { Id = Guid.NewGuid().ToString("N"); PatientId = ""; Template = ""; Started = Store.Now(); }
    }

    /// <summary>Where patients and X-rays live: this app's own folder, or KP Dental's data folder.</summary>
    public interface ILibrary
    {
        string Title { get; }
        bool IsKp { get; }
        List<Patient> Patients();
        Patient GetPatient(string id);
        string NewCode();
        void SavePatient(Patient p);
        Dictionary<string, string> LastActivity();
        Dictionary<string, int> Counts();
        List<XImage> ImagesOf(string patientId, bool includeHidden);
        XImage GetImage(string id);
        bool HasSource(string source);
        XImage AddImage(string sourceFile, string patientId, DateTime taken, Action<XImage> fill);
        void Update(XImage img);
        /// <summary>Corrects the date and time an X-ray was taken (the first one is kept in TakenWas). The file isn't touched.</summary>
        void SetTaken(string id, DateTime taken);
        Series NewSeries(string patientId, string template);
        List<Series> SeriesOf(string patientId);
        List<XImage> ImagesOfSeries(string seriesId);
        /// <summary>Every X-ray (not removed), with patient, time and teeth only: for statistics.</summary>
        List<XImage> AllImages();
        void SetPatientRemoved(string id, bool removed);
        List<Patient> RemovedPatients();
    }

    /// <summary>The library the app is using now. All windows go through here.</summary>
    public static class Store
    {
        public static ILibrary Lib { get; private set; }
        public static string DataDir { get; private set; }
        public static event Action Changed;

        public static string Now() { return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }
        public static bool TryDate(string s, out DateTime d)
        {
            return DateTime.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }
        public static bool TryDateTime(string s, out DateTime d)
        {
            return DateTime.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        /// <summary>Writes a file so a crash or power cut never leaves it half written: the text goes to a .tmp file that is
        /// forced onto the disk, then swapped in. With keepPrevious the last good copy stays as .bak (read back if the file is damaged).</summary>
        public static void WriteAtomic(string path, string text, bool keepPrevious = false)
        {
            string tmp = path + ".tmp";
            var bytes = new UTF8Encoding(true).GetBytes(text);
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            if (System.IO.File.Exists(path))
            {
                if (keepPrevious)
                {
                    try { System.IO.File.Replace(tmp, path, path + ".bak"); return; }
                    catch (IOException) { }         // some folders can't keep a .bak: swap without one
                }
                System.IO.File.Replace(tmp, path, null);
            }
            else System.IO.File.Move(tmp, path);
        }

        // ------------------------------------------------------------------ saves that failed (2.96)
        // A disk that is full or a file another program holds used to be only a line in the log, while the screen said "Saved".
        // Now each file that couldn't be written is remembered with how to write it again: the main window says so and retries.
        static readonly Dictionary<string, KeyValuePair<string, Action>> unsaved = new Dictionary<string, KeyValuePair<string, Action>>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Why the newest changes are not on the disk yet, or null when everything is saved.</summary>
        public static string SaveError { get { lock (unsaved) return unsaved.Count == 0 ? null : unsaved.Values.First().Key; } }
        /// <summary>A save of this file worked (ex null) or failed; retry writes it again.</summary>
        public static void NoteSave(string path, Exception ex, Action retry)
        {
            lock (unsaved) { if (ex == null) unsaved.Remove(path); else unsaved[path] = new KeyValuePair<string, Action>(ex.Message, retry); }
            if (ex != null) Log.Write("Could not save " + path, ex);
        }
        /// <summary>Tries the failed saves again. True when everything is on the disk.</summary>
        public static bool RetrySaves()
        {
            List<Action> todo; lock (unsaved) todo = unsaved.Values.Select(v => v.Value).ToList();
            foreach (var a in todo) a();
            return SaveError == null;
        }

        /// <summary>A data file that exists but can't be read is kept as .bad-(time) before anything can write over it.</summary>
        public static void KeepDamaged(string path)
        {
            try
            {
                if (!System.IO.File.Exists(path)) return;
                string bad = path + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                System.IO.File.Copy(path, bad, false);
                Log.Write("Kept a damaged copy of " + Path.GetFileName(path) + " as " + Path.GetFileName(bad));
            }
            catch (Exception ex) { Log.Write("Could not keep a damaged copy of " + path, ex); }
        }

        /// <summary>Opens the app's own folder, and KP Dental's data folder when one is set.</summary>
        public static string MovedFrom { get; private set; }

        /// <summary>A full path inside the folder the data was moved away from points into the new folder.</summary>
        public static string Moved(string path)
        {
            try
            {
                string m = MovedFrom;
                if (string.IsNullOrEmpty(m) || string.IsNullOrEmpty(path) || System.IO.File.Exists(path)) return path;
                m = m.TrimEnd('\\') + "\\";
                if (!path.StartsWith(m, StringComparison.OrdinalIgnoreCase)) return path;
                return Path.Combine(DataDir, path.Substring(m.Length));
            }
            catch { return path; }
        }

        public static void Open(string dataDir, Settings s)
        {
            MovedFrom = s.DataDirMovedFrom;
            Settings_ = s;
            DataDir = dataDir;
            string mf = MovedFrom, dd = dataDir;
            if (!string.IsNullOrEmpty(mf) && Directory.Exists(mf) && !string.Equals(mf.TrimEnd('\\'), dd.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                new System.Threading.Thread(() => { System.Threading.Thread.Sleep(20000); DataMove.FreeOld(mf, dd); }) { IsBackground = true }.Start();   // old files that were in use during a move
            Directory.CreateDirectory(DataDir);
            var local = new LocalLibrary(dataDir); Program.Step("data.own");
            var old = Lib as IDisposable;
            Lib = local;
            if (!string.IsNullOrWhiteSpace(s.KpDataDir))
            {
                try { Lib = new KpLibrary(s.KpDataDir, local, s); }
                catch (Exception ex) { Log.Write("KP data folder can't be used: " + s.KpDataDir, ex); OpenError = ex.Message; }
            }
            if (old != null) old.Dispose();
        }

        public static string OpenError;

        public static void RaiseChanged() { var c = Changed; if (c != null) c(); }

        // ------------------------------------------------------------------ pass-through
        public static List<Patient> Patients { get { return Lib.Patients(); } }
        public static Patient GetPatient(string id) { return string.IsNullOrEmpty(id) ? null : Lib.GetPatient(id); }
        public static string NewCode() { return Lib.NewCode(); }
        public static void SavePatient(Patient p) { Lib.SavePatient(p); RaiseChanged(); ClinicSync.PatientChanged(); }
        public static List<XImage> ImagesOf(string patientId, bool includeHidden = false) { return Lib.ImagesOf(patientId ?? "", includeHidden); }
        public static XImage GetImage(string id) { return Lib.GetImage(id); }
        public static bool HasSource(string source) { return Lib.HasSource(source); }
        public static XImage AddImage(string sourceFile, string patientId, DateTime taken, Action<XImage> fill)
        {
            string who = TakenByHere();
            var x = Lib.AddImage(sourceFile, patientId, taken, i => { i.TakenBy = who; if (fill != null) fill(i); });
            RaiseChanged(); return x;
        }

        /// <summary>Who an X-ray this app takes (or files) on this PC is recorded as, like KP Dental's login on its own X-rays:
        /// the name chosen in Settings → Sensor, else the KP login last seen taking X-rays on this PC, else KP's first login,
        /// else this PC's name.</summary>
        public static string TakenByHere()
        {
            try
            {
                var s = Settings_;
                if (s != null && !string.IsNullOrWhiteSpace(s.TakenBy)) return s.TakenBy.Trim();
                return TakenByAuto();
            }
            catch { return ""; }
        }
        /// <summary>The automatic choice (Settings → Sensor → Taken by on this PC left empty).</summary>
        public static string TakenByAuto()
        {
            try
            {
                var s = Settings_;
                if (s != null && !string.IsNullOrWhiteSpace(s.KpUserHere)) return s.KpUserHere.Trim();
                var kp = Lib as KpLibrary;
                if (kp != null) { string d = kp.FirstLogin(); if (d != "") return d; }
                return Environment.MachineName ?? "";
            }
            catch { return ""; }
        }
        static Settings Settings_;
        public static void Update(XImage img) { var was = ClinicEdits.Before(img.Id); Lib.Update(img); ClinicEdits.Record(was, img); if (img.Hidden) RecycleBin.Note(img.Id); else RecycleBin.Forget(img.Id); RaiseChanged(); }
        public static void SetTaken(XImage img, DateTime taken)
        {
            Lib.SetTaken(img.Id, taken);
            var now = Lib.GetImage(img.Id); if (now != null) { img.Taken = now.Taken; img.TakenWas = now.TakenWas; }
            Log.Write("Date of X-ray " + img.Id + " corrected to " + img.Taken + " (first " + img.TakenWas + ")");
            RaiseChanged();
        }
        public static Series NewSeries(string patientId, string template) { var s = Lib.NewSeries(patientId, template); RaiseChanged(); return s; }
        public static List<Series> SeriesOf(string patientId) { return Lib.SeriesOf(patientId); }
        public static Series GetSeries(string id) { return Lib.SeriesOf(null).FirstOrDefault(s => s.Id == id); }
        public static List<XImage> ImagesOfSeries(string seriesId) { return Lib.ImagesOfSeries(seriesId); }

        public static List<XImage> AllImages() { return Lib.AllImages(); }
        /// <summary>Every X-ray with its file, turn and settings (slower than AllImages, which only has summaries). Removed ones included (Hidden).</summary>
        public static List<XImage> AllImagesFull()
        {
            var list = new List<XImage>();
            foreach (var p in Patients) { try { list.AddRange(Lib.ImagesOf(p.Id, true)); } catch (Exception ex) { Log.Write("Could not list X-rays of " + p.Id, ex); } }
            try { list.AddRange(Lib.ImagesOf("", true)); } catch { }
            return list;
        }
        public static List<Patient> RemovedPatients() { return Lib.RemovedPatients(); }
        public static void SetPatientRemoved(string id, bool removed) { Lib.SetPatientRemoved(id, removed); if (removed) RecycleBin.Note(id); else RecycleBin.Forget(id); RaiseChanged(); ClinicSync.PatientChanged(); }
        public static Dictionary<string, int> Counts() { return Lib.Counts(); }
        public static Dictionary<string, string> LastActivity() { return Lib.LastActivity(); }

        /// <summary>Only the digits, always as 0-9: an Arabic keyboard's ٠١٠ is the same number as 010.</summary>
        public static string Digits(string s) { return new string((s ?? "").Where(char.IsDigit).Select(c => (char)('0' + (int)char.GetNumericValue(c))).ToArray()); }

        /// <summary>How many of these X-rays (not removed) were taken in the 12 months before now.</summary>
        public static int InLastYear(IEnumerable<XImage> list, DateTime now) { return list.Count(x => !x.Hidden && x.TakenAt != DateTime.MinValue && x.TakenAt > now.AddYears(-1)); }

        /// <summary>Search by name (any words, any order), code, or phone number (digits only, any part).</summary>
        public static List<Patient> Search(string q, string sort = "recent")
        {
            q = (q ?? "").Trim();
            var all = Patients;
            if (q == "")
            {
                if (sort == "az") return all.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (sort == "code") return all.OrderByDescending(p => CodeNum(p.Code)).ThenByDescending(p => p.Code).ToList();
                // Last X-ray: whoever had an X-ray taken most recently first; patients with no X-ray yet after them, newest first
                var last = Lib.LastActivity();
                return all.OrderBy(p => { string t; return last.TryGetValue(p.Id, out t) && !string.IsNullOrEmpty(t) ? 0 : 1; })
                          .ThenByDescending(p => { string t; return last.TryGetValue(p.Id, out t) && !string.IsNullOrEmpty(t) ? t : (p.Created ?? ""); }, StringComparer.Ordinal)
                          .ThenBy(p => p.Name).ToList();
            }
            string digits = Digits(q);
            var words = Norm(q).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var forms = KeyboardSwap.WordForms(q);   // also the name typed with the keyboard on the other language ("hpl]" = احمد)
            return all.Where(p =>
                    string.Equals(p.Code, q, StringComparison.OrdinalIgnoreCase) ||
                    words.All(w => Norm(p.Name).Contains(w)) ||
                    KeyboardSwap.NameHas(Norm(p.Name), forms) ||
                    (digits.Length >= 3 && (Digits(p.Phone1).Contains(digits) || Digits(p.Phone2).Contains(digits) || (p.Code ?? "").Contains(digits))))
                .OrderBy(p => string.Equals(p.Code, q, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(p => p.Name).ToList();
        }

        /// <summary>Name made comparable: lower case, Arabic letter forms joined (أ إ آ → ا, ة → ه, ى → ي), marks removed.</summary>
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> normCache = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        public static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string hit;
            if (normCache.TryGetValue(s, out hit)) return hit;
            hit = NormRaw(s);
            if (normCache.Count > 60000) normCache.Clear();
            normCache[s] = hit;
            return hit;
        }
        static string NormRaw(string s)
        {
            var b = new System.Text.StringBuilder(s.Length);
            foreach (char ch in s.ToLowerInvariant())
            {
                if ((ch >= '\u064B' && ch <= '\u0652') || ch == '\u0640') continue;     // tashkeel, tatweel
                char c = ch;
                if (c == 'أ' || c == 'إ' || c == 'آ' || c == 'ٱ') c = 'ا';
                else if (c == 'ة') c = 'ه';
                else if (c == 'ى' || c == 'ئ') c = 'ي';
                else if (c == 'ؤ') c = 'و';
                b.Append(char.IsWhiteSpace(c) ? ' ' : c);
            }
            string r = System.Text.RegularExpressions.Regex.Replace(b.ToString(), " +", " ").Trim();
            // compound names written with or without a space: عبد الله = عبدالله, ابو بكر = ابوبكر
            return System.Text.RegularExpressions.Regex.Replace(r, @"(^| )(عبد|ابو) ", "$1$2");
        }

        public static string PhoneDigits(string s) { return Digits(s); }

        /// <summary>Patients that may be the same person (for "is this patient already here?"), best first.</summary>
        public static List<Patient> Similar(string q, int max = 30)
        {
            q = (q ?? "").Trim();
            if (q.Length < 2) return new List<Patient>();
            string digits = Digits(q);
            bool phone = digits.Length >= 4 && digits.Length * 2 >= q.Replace(" ", "").Length;
            var words = Norm(q).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            // the same words typed with the keyboard on the other language ("hpl]" = احمد), tried when the words as typed don't match
            var swapped = new List<string[]>();
            if (q.Replace(" ", "").Length >= 2)
                foreach (var alt in new[] { KeyboardSwap.ToArabic(q), KeyboardSwap.ToLatin(q), KeyboardSwap.ToLatin(q, true) })
                {
                    var aw = Norm(alt).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (aw.Length > 0 && !aw.SequenceEqual(words) && !swapped.Any(x => x.SequenceEqual(aw))) swapped.Add(aw);
                }
            var scored = new List<KeyValuePair<int, Patient>>();
            foreach (var p in Patients)
            {
                int score = 0;
                if (string.Equals(p.Code, q, StringComparison.OrdinalIgnoreCase)) score = 100;
                if (phone)
                {
                    foreach (var ph in new[] { Digits(p.Phone1), Digits(p.Phone2) })
                        if (ph.Length >= 4 && (ph.Contains(digits) || digits.Contains(ph.Length > 7 ? ph.Substring(ph.Length - 7) : ph))) score = Math.Max(score, 90);
                }
                else if (words.Length > 0)
                {
                    var nameWords = Norm(p.Name).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    int hit = WordHits(nameWords, words);
                    if (hit > 0) score = 10 + hit * 10 / words.Length + (Norm(p.Name) == Norm(q) ? 50 : 0);
                    else
                        foreach (var aw in swapped)
                        {
                            int h = WordHits(nameWords, aw);
                            if (h > 0) { score = Math.Max(score, 10 + h * 10 / aw.Length + (Norm(p.Name) == string.Join(" ", aw) ? 50 : 0)); }
                        }
                }
                if (score > 0) scored.Add(new KeyValuePair<int, Patient>(score, p));
            }
            return scored.OrderByDescending(k => k.Key).ThenBy(k => k.Value.Name).Take(max).Select(k => k.Value).ToList();
        }

        /// <summary>How well the search words fit the name's words (3 = starts a word, 2 = inside one, 1 = one letter off); -1 when a word doesn't fit.</summary>
        static int WordHits(string[] nameWords, string[] words)
        {
            int hit = 0;
            foreach (var w in words)
            {
                if (nameWords.Any(n => n.StartsWith(w))) hit += 3;
                else if (nameWords.Any(n => n.Contains(w))) hit += 2;
                else if (w.Length >= 4 && nameWords.Any(n => Close(n, w))) hit += 1;
                else return -1;
            }
            return hit;
        }

        /// <summary>Same word with one letter different, missing or extra (typing slips).</summary>
        static bool Close(string a, string b)
        {
            if (Math.Abs(a.Length - b.Length) > 1) return false;
            int i = 0, j = 0, diff = 0;
            while (i < a.Length && j < b.Length)
            {
                if (a[i] == b[j]) { i++; j++; continue; }
                if (++diff > 1) return false;
                if (a.Length > b.Length) i++; else if (b.Length > a.Length) j++; else { i++; j++; }
            }
            return diff + (a.Length - i) + (b.Length - j) <= 1;
        }

        static long CodeNum(string c) { long n; return long.TryParse(c, out n) ? n : -1; }
    }

    class LocalDb
    {
        public List<Patient> Patients { get; set; }
        public List<XImage> Images { get; set; }
        public List<Series> Series { get; set; }
        public int NextCode { get; set; }
        public LocalDb() { Patients = new List<Patient>(); Images = new List<XImage>(); Series = new List<Series>(); NextCode = 1; }
    }

    /// <summary>Patients and X-rays kept by this app in one JSON file with a daily backup.
    /// X-ray files are copied in once and never deleted by the app.</summary>
    public class LocalLibrary : ILibrary
    {
        readonly object L = new object();
        LocalDb db = new LocalDb();
        readonly string dir;

        public LocalLibrary(string dataDir)
        {
            dir = dataDir;
            string p = DbPath;
            bool damaged = false;
            foreach (var f in new[] { p, p + ".tmp", p + ".bak" })
            {
                try
                {
                    if (!System.IO.File.Exists(f)) continue;
                    var d = Json().Deserialize<LocalDb>(System.IO.File.ReadAllText(f, Encoding.UTF8));
                    if (d != null)
                    {
                        db = d;
                        if (db.Patients == null) db.Patients = new List<Patient>();
                        if (db.Images == null) db.Images = new List<XImage>();
                        if (db.Series == null) db.Series = new List<Series>();
                        foreach (var i in db.Images) if (i.Marks == null) i.Marks = new List<Mark>();
                        if (db.NextCode < 1) db.NextCode = 1;
                        if (f != p) Log.Write("The data file couldn't be read: using " + Path.GetFileName(f));
                        break;
                    }
                    if (f == p) damaged = true;     // empty or blank file
                }
                catch (Exception ex) { Log.Write("Could not read " + f, ex); if (f == p) damaged = true; }
            }
            if (damaged) Store.KeepDamaged(p);
        }

        readonly object saveGate = new object();

        public string Title { get { return "This PC"; } }
        public bool IsKp { get { return false; } }
        string DbPath { get { return Path.Combine(dir, "xray-data.json"); } }
        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

        void Save()
        {
            try
            {
                string text;
                lock (saveGate)     // one save at a time, each writing the newest copy (an older copy can't land after a newer one)
                {
                    lock (L) text = Json().Serialize(db);
                    Store.WriteAtomic(DbPath, text, true);
                    Store.NoteSave(DbPath, null, null);
                }
            }
            catch (Exception ex) { Store.NoteSave(DbPath, ex, Save); return; }
            try
            {
                lock (saveGate)
                {
                    string bdir = Path.Combine(dir, "backup");
                    Directory.CreateDirectory(bdir);
                    string today = Path.Combine(bdir, "xray-data-" + DateTime.Today.ToString("yyyyMMdd") + ".json");
                    if (!System.IO.File.Exists(today)) System.IO.File.Copy(DbPath, today);
                }
            }
            catch (Exception ex) { Log.Write("Could not keep today's copy of the data file", ex); }
        }

        public List<Patient> Patients() { lock (L) return db.Patients.Where(p => !p.Removed).Select(p => p.Copy()).ToList(); }
        public List<Patient> RemovedPatients() { lock (L) return db.Patients.Where(p => p.Removed).Select(p => p.Copy()).ToList(); }
        public void SetPatientRemoved(string id, bool removed)
        {
            lock (L) { var p = db.Patients.FirstOrDefault(x => x.Id == id); if (p == null) return; p.Removed = removed; }
            Save();
        }
        public List<XImage> AllImages()
        {
            lock (L) return db.Images.Where(i => !i.Hidden).Select(i => new XImage { Id = i.Id, PatientId = i.PatientId, Taken = i.Taken, Teeth = i.Teeth }).ToList();
        }
        public Patient GetPatient(string id) { lock (L) { var p = db.Patients.FirstOrDefault(x => x.Id == id); return p == null ? null : p.Copy(); } }
        public string NewCode() { lock (L) { int n = db.NextCode; while (db.Patients.Any(p => p.Code == n.ToString())) n++; return n.ToString(); } }

        public void SavePatient(Patient p)
        {
            lock (L)
            {
                var old = db.Patients.FindIndex(x => x.Id == p.Id);
                if (old >= 0) db.Patients[old] = p.Copy(); else db.Patients.Add(p.Copy());
                int n; if (int.TryParse(p.Code, out n) && n >= db.NextCode) db.NextCode = n + 1;
            }
            Save();
        }

        public Dictionary<string, string> LastActivity()
        {
            var d = new Dictionary<string, string>();
            lock (L)
                foreach (var i in db.Images)
                {
                    string t; if (!d.TryGetValue(i.PatientId, out t) || string.CompareOrdinal(i.Taken, t) > 0) d[i.PatientId] = i.Taken;
                }
            return d;
        }

        public Dictionary<string, int> Counts()
        {
            var d = new Dictionary<string, int>();
            lock (L) foreach (var i in db.Images) if (!i.Hidden) { int n; d.TryGetValue(i.PatientId, out n); d[i.PatientId] = n + 1; }
            return d;
        }

        public List<XImage> ImagesOf(string patientId, bool includeHidden)
        {
            lock (L) return db.Images.Where(i => i.PatientId == (patientId ?? "") && (includeHidden || !i.Hidden))
                                      .OrderByDescending(i => i.Taken).Select(i => i.Copy()).ToList();
        }
        public XImage GetImage(string id) { lock (L) { var i = db.Images.FirstOrDefault(x => x.Id == id); return i == null ? null : i.Copy(); } }
        public bool HasSource(string source)
        {
            lock (L) return db.Images.Any(i => string.Equals(i.Source, source, StringComparison.OrdinalIgnoreCase));
        }

        public XImage AddImage(string sourceFile, string patientId, DateTime taken, Action<XImage> fill)
        {
            string rel = Path.Combine("Images", taken.ToString("yyyy"), taken.ToString("yyyy-MM"));
            Directory.CreateDirectory(Path.Combine(dir, rel));
            var img = new XImage { PatientId = patientId ?? "", Source = sourceFile, Taken = taken.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) };
            string name = taken.ToString("yyyyMMdd-HHmmss") + "-" + img.Id.Substring(0, 6) + Path.GetExtension(sourceFile).ToLowerInvariant();
            img.File = Path.Combine(rel, name);
            // the sensor's raw 16-bit levels look almost white outside this app: save them spread (the raw file stays in the capture folder)
            if (!Levels.WriteClear(sourceFile, Path.Combine(dir, img.File))) System.IO.File.Copy(sourceFile, Path.Combine(dir, img.File), false);
            if (fill != null) fill(img);
            lock (L) db.Images.Add(img.Copy());
            Save();
            return img;
        }

        public void Update(XImage img)
        {
            lock (L)
            {
                int i = db.Images.FindIndex(x => x.Id == img.Id);
                if (i >= 0) { var c = img.Copy(); c.Taken = db.Images[i].Taken; c.TakenWas = db.Images[i].TakenWas; db.Images[i] = c; }      // an open viewer may still hold the date from before a correction
            }
            Save();
        }

        public void SetTaken(string id, DateTime taken)
        {
            lock (L)
            {
                var i = db.Images.FirstOrDefault(x => x.Id == id);
                if (i == null) return;
                if (string.IsNullOrEmpty(i.TakenWas)) i.TakenWas = i.Taken;
                i.Taken = taken.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }
            Save();
        }

        /// <summary>Takes an image out of this library's list without deleting its file (used after it was filed into KP).</summary>
        public void Forget(string id) { lock (L) { var i = db.Images.FirstOrDefault(x => x.Id == id); if (i != null) { i.Hidden = true; i.PatientId = "filed-to-kp"; } } Save(); }

        public Series NewSeries(string patientId, string template)
        {
            var s = new Series { PatientId = patientId, Template = template };
            lock (L) db.Series.Add(s);
            Save();
            return s;
        }
        public List<Series> SeriesOf(string patientId)
        {
            lock (L) return db.Series.Where(s => patientId == null || s.PatientId == patientId).OrderByDescending(s => s.Started).ToList();
        }
        public List<XImage> ImagesOfSeries(string seriesId) { lock (L) return db.Images.Where(i => i.SeriesId == seriesId && !i.Hidden).Select(i => i.Copy()).ToList(); }
    }
}
