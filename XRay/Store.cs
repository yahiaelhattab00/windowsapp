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
        public string Created { get; set; }

        public Patient()
        {
            Id = Guid.NewGuid().ToString("N"); Code = ""; Name = ""; BirthDate = ""; AgeOn = ""; Gender = "";
            Phone1 = ""; Phone2 = ""; Address = ""; Email = ""; Notes = ""; Created = Store.Now();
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

        public override string ToString() { return Name; }
    }

    public class XImage
    {
        public string Id { get; set; }
        public string PatientId { get; set; }      // "" = Inbox (not filed yet)
        public string File { get; set; }           // path inside the data folder
        public string Source { get; set; }         // the original file KP Dental wrote (never touched)
        public string Taken { get; set; }          // yyyy-MM-dd HH:mm:ss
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

        public XImage()
        {
            Id = Guid.NewGuid().ToString("N"); PatientId = ""; File = ""; Source = ""; Taken = Store.Now(); Teeth = "";
            SeriesId = ""; Slot = -1; Gamma = 100; Note = "";
        }

        [ScriptIgnore] public string FullPath { get { return Path.Combine(Store.DataDir, File); } }
        [ScriptIgnore] public DateTime TakenAt { get { DateTime d; return Store.TryDateTime(Taken, out d) ? d : DateTime.MinValue; } }
    }

    public class Series
    {
        public string Id { get; set; }
        public string PatientId { get; set; }
        public string Template { get; set; }
        public string Started { get; set; }
        public Series() { Id = Guid.NewGuid().ToString("N"); PatientId = ""; Template = ""; Started = Store.Now(); }
    }

    class Db
    {
        public List<Patient> Patients { get; set; }
        public List<XImage> Images { get; set; }
        public List<Series> Series { get; set; }
        public int NextCode { get; set; }
        public Db() { Patients = new List<Patient>(); Images = new List<XImage>(); Series = new List<Series>(); NextCode = 1; }
    }

    /// <summary>Patients and X-rays, kept in one JSON file in the data folder with a daily backup.
    /// X-ray files are copied in once and never deleted by the app.</summary>
    public static class Store
    {
        static readonly object L = new object();
        static Db db = new Db();
        public static string DataDir { get; private set; }
        public static event Action Changed;

        static string DbPath { get { return Path.Combine(DataDir, "xray-data.json"); } }
        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

        public static string Now() { return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }
        public static bool TryDate(string s, out DateTime d)
        {
            return DateTime.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }
        public static bool TryDateTime(string s, out DateTime d)
        {
            return DateTime.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        public static void Open(string dataDir)
        {
            lock (L)
            {
                DataDir = dataDir;
                Directory.CreateDirectory(DataDir);
                db = new Db();
                string p = DbPath;
                foreach (var f in new[] { p, p + ".tmp" })
                {
                    try
                    {
                        if (!System.IO.File.Exists(f)) continue;
                        var d = Json().Deserialize<Db>(System.IO.File.ReadAllText(f, Encoding.UTF8));
                        if (d != null)
                        {
                            db = d;
                            if (db.Patients == null) db.Patients = new List<Patient>();
                            if (db.Images == null) db.Images = new List<XImage>();
                            if (db.Series == null) db.Series = new List<Series>();
                            if (db.NextCode < 1) db.NextCode = 1;
                            break;
                        }
                    }
                    catch (Exception ex) { Log.Write("Could not read " + f, ex); }
                }
            }
        }

        public static void WriteAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            System.IO.File.WriteAllText(tmp, text, Encoding.UTF8);
            if (System.IO.File.Exists(path)) System.IO.File.Replace(tmp, path, null);
            else System.IO.File.Move(tmp, path);
        }

        static void Save()
        {
            try
            {
                string text;
                lock (L) text = Json().Serialize(db);
                lock (L)
                {
                    WriteAtomic(DbPath, text);
                    string bdir = Path.Combine(DataDir, "backup");
                    Directory.CreateDirectory(bdir);
                    string today = Path.Combine(bdir, "xray-data-" + DateTime.Today.ToString("yyyyMMdd") + ".json");
                    if (!System.IO.File.Exists(today)) System.IO.File.WriteAllText(today, text, Encoding.UTF8);
                }
            }
            catch (Exception ex) { Log.Write("Could not save the data file", ex); }
            var c = Changed; if (c != null) c();
        }

        // ------------------------------------------------------------------ patients
        public static List<Patient> Patients { get { lock (L) return db.Patients.ToList(); } }
        public static Patient GetPatient(string id) { lock (L) return db.Patients.FirstOrDefault(p => p.Id == id); }

        public static string NewCode() { lock (L) { int n = db.NextCode; while (db.Patients.Any(p => p.Code == n.ToString())) n++; return n.ToString(); } }

        public static void SavePatient(Patient p)
        {
            lock (L)
            {
                var old = db.Patients.FindIndex(x => x.Id == p.Id);
                if (old >= 0) db.Patients[old] = p; else db.Patients.Add(p);
                int n; if (int.TryParse(p.Code, out n) && n >= db.NextCode) db.NextCode = n + 1;
            }
            Save();
        }

        public static string Digits(string s) { return new string((s ?? "").Where(char.IsDigit).ToArray()); }

        /// <summary>Search by name (any words, any order), code, or phone number (digits only, any part).</summary>
        public static List<Patient> Search(string q)
        {
            q = (q ?? "").Trim();
            var all = Patients;
            if (q == "") return all.OrderByDescending(p => LastActivity(p.Id)).ThenBy(p => p.Name).ToList();
            string digits = Digits(q);
            var words = q.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return all.Where(p =>
                    string.Equals(p.Code, q, StringComparison.OrdinalIgnoreCase) ||
                    words.All(w => (p.Name ?? "").ToLowerInvariant().Contains(w)) ||
                    (digits.Length >= 3 && (Digits(p.Phone1).Contains(digits) || Digits(p.Phone2).Contains(digits))))
                .OrderBy(p => string.Equals(p.Code, q, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(p => p.Name).ToList();
        }

        static string LastActivity(string patientId)
        {
            lock (L)
            {
                string best = "";
                foreach (var i in db.Images) if (i.PatientId == patientId && string.CompareOrdinal(i.Taken, best) > 0) best = i.Taken;
                return best;
            }
        }

        // ------------------------------------------------------------------ images
        public static List<XImage> ImagesOf(string patientId, bool includeHidden = false)
        {
            lock (L) return db.Images.Where(i => i.PatientId == (patientId ?? "") && (includeHidden || !i.Hidden))
                                      .OrderByDescending(i => i.Taken).ToList();
        }
        public static XImage GetImage(string id) { lock (L) return db.Images.FirstOrDefault(i => i.Id == id); }
        public static bool HasSource(string source)
        {
            lock (L) return db.Images.Any(i => string.Equals(i.Source, source, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Copies an X-ray file into the data folder (the original is left as it is) and records it.</summary>
        public static XImage AddImage(string sourceFile, string patientId, DateTime taken, Action<XImage> fill)
        {
            string rel = Path.Combine("Images", taken.ToString("yyyy"), taken.ToString("yyyy-MM"));
            Directory.CreateDirectory(Path.Combine(DataDir, rel));
            var img = new XImage { PatientId = patientId ?? "", Source = sourceFile, Taken = taken.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) };
            string name = taken.ToString("yyyyMMdd-HHmmss") + "-" + img.Id.Substring(0, 6) + Path.GetExtension(sourceFile).ToLowerInvariant();
            img.File = Path.Combine(rel, name);
            System.IO.File.Copy(sourceFile, img.FullPath, false);
            if (fill != null) fill(img);
            lock (L) db.Images.Add(img);
            Save();
            return img;
        }

        public static void Update(XImage img)
        {
            lock (L)
            {
                int i = db.Images.FindIndex(x => x.Id == img.Id);
                if (i >= 0) db.Images[i] = img;
            }
            Save();
        }

        // ------------------------------------------------------------------ series
        public static Series NewSeries(string patientId, string template)
        {
            var s = new Series { PatientId = patientId, Template = template };
            lock (L) db.Series.Add(s);
            Save();
            return s;
        }
        public static List<Series> SeriesOf(string patientId) { lock (L) return db.Series.Where(s => s.PatientId == patientId).OrderByDescending(s => s.Started).ToList(); }
        public static Series GetSeries(string id) { lock (L) return db.Series.FirstOrDefault(s => s.Id == id); }
        public static List<XImage> ImagesOfSeries(string seriesId) { lock (L) return db.Images.Where(i => i.SeriesId == seriesId && !i.Hidden).ToList(); }
    }
}
