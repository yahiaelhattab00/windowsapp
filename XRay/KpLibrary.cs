using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;

namespace ElhattabXRay
{
    /// <summary>KP Dental's own data folder used directly, so both programs see the same patients, X-rays, teeth and notes.
    /// Layout: sqlite\ypb.db (patients, images, processing), patients\&lt;patient id&gt;\&lt;uuid&gt;.png (+ -zoom.png, -small.png).
    /// Nothing is ever deleted: KP's database is backed up before the first change of each session and then every 20 minutes.</summary>
    public class KpLibrary : ILibrary, IDisposable
    {
        readonly string root, dbPath, patientsDir;
        readonly LocalLibrary local;      // Inbox (X-rays not filed to a patient) stays in this app's own folder
        readonly Settings S;
        readonly object L = new object();
        List<Patient> cache; DateTime cacheStamp = DateTime.MinValue;
        // per-patient X-ray counts and last dates: asked for on every list refresh (each keystroke in search), so read once per database change
        sealed class SqlStats { public Dictionary<string, int> Counts = new Dictionary<string, int>(); public Dictionary<string, string> Last = new Dictionary<string, string>(); public DateTime Stamp, At; }
        SqlStats sqlStats;
        DateTime DbStamp() { try { var a = File.GetLastWriteTime(dbPath); var w = File.GetLastWriteTime(dbPath + "-wal"); return w > a ? w : a; } catch { return DateTime.MinValue; } }
        SqlStats Stats()
        {
            lock (L)
            {
                var st = DbStamp();
                var c = sqlStats;
                if (c != null && c.Stamp == st && (DateTime.Now - c.At).TotalSeconds < 20) return c;
                var n = new SqlStats { Stamp = st, At = DateTime.Now };
                using (var cn = Conn())
                using (var r = Cmd(cn, "select patientId, count(*), max(imageTime) from image where ifnull(deleteflag,'0')='0' group by patientId").ExecuteReader())
                    while (r.Read()) { string id = Str(r[0]); n.Counts[id] = Convert.ToInt32(r[1]); n.Last[id] = Str(r[2]); }
                sqlStats = n;
                return n;
            }
        }
        DateTime lastBackup = DateTime.MinValue;
        Extras extras;
        string doctor;

        class Extra
        {
            public int Brightness { get; set; }
            public int Contrast { get; set; }
            public int Gamma { get; set; }
            public bool Invert { get; set; }
            public int Sharpen { get; set; }
            public int Style { get; set; }
            public int Filter { get; set; }
            public int LowDose { get; set; }
            public bool Hidden { get; set; }
            public string SeriesId { get; set; }
            public int Slot { get; set; }
            public string Teeth { get; set; }      // only for KP files that have no database row
            public string Note { get; set; }
            public int Rotation { get; set; }
            public bool FlipH { get; set; }
            public List<Mark> Marks { get; set; }
            public bool OwnTurn { get; set; }      // KP had no turn record: the turn lives here
            public string Taken { get; set; }      // corrected date of a KP file that has no database row ("" = the file's own)
            public string TakenWas { get; set; }   // the first date, when it was corrected
            public long At { get; set; }           // when it was changed (UTC ticks): the newest wins between PCs
            public Extra() { Style = -1; Gamma = 100; Slot = -1; SeriesId = ""; Teeth = ""; Note = ""; Marks = new List<Mark>(); }
        }
        class Extras
        {
            public Dictionary<string, Extra> Images { get; set; }
            public List<Series> Series { get; set; }
            public Extras() { Images = new Dictionary<string, Extra>(); Series = new List<Series>(); }
        }

        public KpLibrary(string kpRoot, LocalLibrary inbox, Settings s)
        {
            root = kpRoot.TrimEnd('\\');
            dbPath = Path.Combine(root, "sqlite", "ypb.db");
            patientsDir = Path.Combine(root, "patients");
            if (!File.Exists(dbPath)) throw new FileNotFoundException("KP Dental's database was not found at " + dbPath);
            local = inbox; S = s;
            LoadExtras();
            using (var c = Conn()) { }       // fails early if the database can't be opened
            Log.Write("Using KP Dental data folder " + root);
            // a fresh copy of KP's database two minutes after opening, in the background (before the day's first X-ray, usually)
            lock (backupGate)
            {
                backupTimer = new System.Threading.Timer(_ => { try { if ((DateTime.Now - lastBackup).TotalMinutes >= 20) BackupNow(); } catch (Exception ex) { Log.Write("KP database backup", ex); } }, null, 120000, System.Threading.Timeout.Infinite);
            }
        }

        /// <summary>KP's data folder when the folder chosen is that one or its sqlite or patients folder. Null when it isn't.</summary>
        public static string FindRoot(string chosen)
        {
            if (string.IsNullOrEmpty(chosen)) return null;
            if (File.Exists(Path.Combine(chosen, "sqlite", "ypb.db"))) return chosen;
            string up = Path.GetDirectoryName(chosen.TrimEnd('\\')), name = Path.GetFileName(chosen.TrimEnd('\\')).ToLowerInvariant();
            return (name == "sqlite" || name == "patients") && !string.IsNullOrEmpty(up) && File.Exists(Path.Combine(up, "sqlite", "ypb.db")) ? up : null;
        }

        public void Dispose() { }

        // files this app writes into KP's folders, so the folder watcher doesn't treat them as new X-rays
        static readonly Dictionary<string, DateTime> mine = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        internal static void MarkMine(string path) { lock (mine) { mine[path] = DateTime.Now; foreach (var k in mine.Where(kv => (DateTime.Now - kv.Value).TotalMinutes > 5).Select(kv => kv.Key).ToList()) mine.Remove(k); } }
        public static bool IsMine(string path) { lock (mine) return mine.ContainsKey(path); }
        public string Title { get { return "KP Dental (" + root + ")"; } }
        public bool IsKp { get { return true; } }
        public string Root { get { return root; } }
        public string PatientsDir { get { return patientsDir; } }

        SqliteConnection Conn()
        {
            var c = new SqliteConnection("Data Source=" + dbPath + ";Mode=ReadWrite;Default Timeout=15;Pooling=False");
            c.Open();
            using (var cmd = c.CreateCommand()) { cmd.CommandText = "PRAGMA busy_timeout=15000"; cmd.ExecuteNonQuery(); }
            return c;
        }

        static SqliteCommand Cmd(SqliteConnection c, string sql, params object[] args)
        {
            var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            for (int i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("@p" + i, args[i] ?? (object)DBNull.Value);
            return cmd;
        }
        static string Str(object o) { return o == null || o is DBNull ? "" : Convert.ToString(o, CultureInfo.InvariantCulture); }

        /// <summary>Drops what was read, so the next look reads KP's database again.</summary>
        public void Forget() { lock (L) { cache = null; sqlStats = null; cacheStamp = DateTime.MinValue; } }

        /// <summary>Can KP's database be reached now? (The clinic server may be off.) Can take long on a dead network: not for the window's thread.</summary>
        public bool Reachable() { try { return File.Exists(dbPath); } catch { return false; } }

        /// <summary>True when KP Dental (or anyone) changed the database since it was last read.</summary>
        public bool ChangedOnDisk()
        {
            return DbStamp() != cacheStamp;      // the -wal file too: KP's newest patients may only be there yet
        }

        // ------------------------------------------------------------------ backup
        /// <summary>Keeps a recent copy of KP's database. Copying it took seconds and used to run just before a new X-ray was written,
        /// so the first X-ray after a quiet spell appeared late. Now only a forced backup runs at once; the regular one runs in the
        /// background once things are quiet (a minute after the last write), at most every 20 minutes.</summary>
        void BeforeWrite(bool force = false)
        {
            if (force) { BackupNow(); return; }
            if ((DateTime.Now - lastBackup).TotalMinutes < 20) return;
            lock (backupGate)
            {
                if (backupTimer == null) backupTimer = new System.Threading.Timer(_ => { try { if ((DateTime.Now - lastBackup).TotalMinutes >= 20) BackupNow(); } catch (Exception ex) { Log.Write("KP database backup", ex); } }, null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
                backupTimer.Change(60000, System.Threading.Timeout.Infinite);
            }
        }
        readonly object backupGate = new object();
        System.Threading.Timer backupTimer;

        void BackupNow()
        {
            lock (backupGate)
            {
                string dir = Path.Combine(Store.DataDir, "kp-backup");
                Directory.CreateDirectory(dir);
                string dest = Path.Combine(dir, "ypb-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".db");
                using (var c = Conn())
                using (var d = new SqliteConnection("Data Source=" + dest + ";Pooling=False"))
                {
                    d.Open();
                    c.BackupDatabase(d);
                }
                lastBackup = DateTime.Now;
                Log.Write("Backed up KP database to " + dest);
                try { foreach (var old in new DirectoryInfo(dir).GetFiles("ypb-*.db").OrderByDescending(f => f.Name).Skip(80)) old.Delete(); } catch { }
            }
        }

        // ------------------------------------------------------------------ extras kept by this app (display settings, marks, series)
        string ExtrasPath { get { return Path.Combine(Store.DataDir, "kp-extras.json"); } }
        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        void LoadExtras()
        {
            extras = new Extras();
            // the file, else the copy being written, else the last good copy (.bak): a damaged file never empties the removed X-rays, turns and marks
            bool damaged = false;
            foreach (var f in new[] { ExtrasPath, ExtrasPath + ".tmp", ExtrasPath + ".bak" })
            {
                try
                {
                    if (!File.Exists(f)) continue;
                    var e = Json().Deserialize<Extras>(File.ReadAllText(f, Encoding.UTF8));
                    if (e != null) { extras = e; if (f != ExtrasPath) Log.Write("kp-extras.json couldn't be read: using " + Path.GetFileName(f)); break; }
                    if (f == ExtrasPath) damaged = true;
                }
                catch (Exception ex) { Log.Write("Could not read " + f, ex); if (f == ExtrasPath) damaged = true; }
            }
            if (damaged) Store.KeepDamaged(ExtrasPath);
            if (extras.Images == null) extras.Images = new Dictionary<string, Extra>();
            if (extras.Series == null) extras.Series = new List<Series>();
        }
        readonly object extrasSave = new object();
        void SaveExtras()
        {
            // one save at a time, so the same .tmp file isn't written by two threads and an older copy can't land after a newer one
            try { lock (extrasSave) { string t; lock (L) t = Json().Serialize(extras); Store.WriteAtomic(ExtrasPath, t, true); } Store.NoteSave(ExtrasPath, null, null); }
            catch (Exception ex) { Store.NoteSave(ExtrasPath, ex, SaveExtras); }
        }

        // ------------------------------------------------------------------ patients
        public List<Patient> Patients()
        {
            lock (L)
            {
                var stamp = DbStamp();
                if (cache != null && stamp == cacheStamp) return cache.Select(p => p.Copy()).ToList();
                var list = new List<Patient>();
                using (var c = Conn())
                using (var r = Cmd(c, "select id,surname,name,sex,age,birthday,phone,telephone,email,address,annotation,caseIllness,newDate,createtime from patient where ifnull(deleteflag,'0')='0'").ExecuteReader())
                    while (r.Read()) list.Add(ReadPatient(r));
                cache = list; cacheStamp = stamp;
                return list.Select(p => p.Copy()).ToList();
            }
        }

        static Patient ReadPatient(SqliteDataReader r)
        {
            var p = new Patient();
            p.Id = p.Code = Str(r["id"]);
            p.Name = (Str(r["surname"]) + " " + Str(r["name"])).Trim();
            if (p.Name == "") p.Name = p.Code;
            string sex = Str(r["sex"]);
            p.Gender = sex == "0" ? "Male" : sex == "1" ? "Female" : "";
            p.Phone1 = Str(r["phone"]); p.Phone2 = Str(r["telephone"]); p.Email = Str(r["email"]); p.Address = Str(r["address"]);
            p.Notes = Str(r["annotation"]); p.MedicalHistory = Str(r["caseIllness"]);
            p.Created = Str(r["newDate"]); if (p.Created == "") p.Created = Str(r["createtime"]);
            int age; bool hasAge = int.TryParse(Str(r["age"]), out age) && age > 0;
            DateTime made; Store.TryDateTime(p.Created, out made);
            string bd = Str(r["birthday"]);
            DateTime b;
            // KP fills birthday as (year - age)-01-01 when only the age was typed
            bool ageOnly = hasAge && made != DateTime.MinValue && bd == (made.Year - age) + "-01-01";
            if (!ageOnly && Store.TryDate(bd, out b) && !(bd == "2000-01-01" && hasAge)) p.BirthDate = bd;
            else if (hasAge) { p.AgeYears = age; p.AgeOn = made != DateTime.MinValue ? made.ToString("yyyy-MM-dd") : DateTime.Today.ToString("yyyy-MM-dd"); }
            return p;
        }

        public Patient GetPatient(string id)
        {
            var p = Patients().FirstOrDefault(x => x.Id == id);
            return p;
        }

        public string NewCode() { return ""; }   // KP gives the code (its patient number) when the patient is saved

        string Doctor(SqliteConnection c)
        {
            if (doctor != null) return doctor;
            try { doctor = Str(Cmd(c, "select name from doctor order by id limit 1").ExecuteScalar()); } catch { doctor = ""; }
            if (doctor == "") try { doctor = Str(Cmd(c, "select client_id from client_info order by id limit 1").ExecuteScalar()); } catch { }
            return doctor ?? "";
        }

        // ------------------------------------------------------------------ who took each X-ray (2.89)
        // KP Dental has a login per user (here: the doctor, Clinic 2, Dr. Syagy) and writes the logged-in user into each
        // X-ray's createby. Some KP versions may write the user's number instead of the name: then it is looked up in
        // KP's user tables. Older KP databases without the column just show nobody.
        bool? hasCreateBy;
        Dictionary<string, string> logins; DateTime loginsAt;

        string ImageCols(SqliteConnection c)
        {
            if (hasCreateBy == null)
                try { hasCreateBy = Columns(c, "image").Contains("createby"); } catch { hasCreateBy = false; }
            return "id,patientId,toothLocation,imageTime,annotation,originalImage,measurementFactor" + (hasCreateBy == true ? ",createby" : "");
        }

        static HashSet<string> Columns(SqliteConnection c, string table)
        {
            var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var r = Cmd(c, "pragma table_info(\"" + table.Replace("\"", "") + "\")").ExecuteReader())
                while (r.Read()) cols.Add(Str(r["name"]));
            return cols;
        }

        static bool HasField(SqliteDataReader r, string name)
        {
            for (int i = 0; i < r.FieldCount; i++) if (string.Equals(r.GetName(i), name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>KP's user number → name, read from its doctor / user tables (refreshed every 10 minutes).</summary>
        Dictionary<string, string> Logins()
        {
            lock (L)
            {
                if (logins != null && (DateTime.Now - loginsAt).TotalMinutes < 10) return logins;
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    using (var c = Conn())
                    {
                        var tables = new List<string>();
                        using (var r = Cmd(c, "select name from sqlite_master where type='table'").ExecuteReader())
                            while (r.Read()) tables.Add(Str(r[0]));
                        foreach (var t in tables)
                        {
                            string lt = t.ToLowerInvariant();
                            if (!(lt == "doctor" || lt.Contains("user") || lt.Contains("login") || lt == "account" || lt == "operator")) continue;
                            if (lt.Contains("rel") || lt.Contains("log_") || lt.EndsWith("_log")) continue;
                            var cols = Columns(c, t);
                            string idCol = new[] { "id", "user_id", "userid", "doctor_id" }.FirstOrDefault(cols.Contains);
                            string nameCol = new[] { "name", "realname", "real_name", "nickname", "nick_name", "username", "user_name", "loginname", "login_name", "account" }.FirstOrDefault(cols.Contains);
                            if (idCol == null || nameCol == null) continue;
                            string login = new[] { "username", "user_name", "loginname", "login_name", "account" }.FirstOrDefault(k => cols.Contains(k) && k != nameCol);
                            using (var r = Cmd(c, "select \"" + idCol + "\", \"" + nameCol + "\"" + (login != null ? ", \"" + login + "\"" : "") + " from \"" + t.Replace("\"", "") + "\" limit 500").ExecuteReader())
                                while (r.Read())
                                {
                                    string id = Str(r[0]).Trim(), name = Str(r[1]).Trim();
                                    if (name == "") continue;
                                    if (id != "" && !map.ContainsKey(id)) map[id] = name;
                                    if (login != null) { string l = Str(r[2]).Trim(); if (l != "" && !map.ContainsKey(l)) map[l] = name; }
                                }
                        }
                    }
                }
                catch (Exception ex) { Log.Write("KP logins not read", ex); }
                logins = map; loginsAt = DateTime.Now;
                return map;
            }
        }

        /// <summary>The name to show for a createby value (the value itself when KP has no other name for it).</summary>
        public string LoginName(string createBy)
        {
            string v = (createBy ?? "").Trim();
            if (v == "") return "";
            string n; return Logins().TryGetValue(v, out n) ? n : v;
        }

        /// <summary>KP Dental's first login (what this app wrote into KP before 2.89), "" if none.</summary>
        public string FirstLogin()
        {
            try { using (var c = Conn()) return Doctor(c); } catch { return ""; }
        }

        /// <summary>2.99.5, for the put-back list: X-rays taken with another KP login (another clinic) that this app changed
        /// within 3 minutes of KP saving them (before 2.88 it filed each one into the patient open here), sitting on a patient
        /// who also has X-rays taken with this PC's login. The first patient isn't recorded anywhere in KP, so the best guess is
        /// the patient that same login took another X-ray of within 20 minutes; "" when there is none.</summary>
        public List<PutBack.Row> TouchedFromOtherLogins(string hereLogin)
        {
            var rows = new List<PutBack.Row>();
            hereLogin = (hereLogin ?? "").Trim();
            if (hereLogin == "") return rows;
            using (var c = Conn())
            {
                var cols = Columns(c, "image");
                if (!new[] { "createby", "createtime", "updatetime", "updateby" }.All(cols.Contains)) return rows;
                string doc = Doctor(c);
                var all = new List<string[]>();     // id, pid, login, created, updated, updateby
                using (var r = Cmd(c, "select id, patientId, createby, createtime, updatetime, updateby from image where ifnull(deleteflag,'0')='0' and ifnull(createby,'')<>''").ExecuteReader())
                    while (r.Read()) all.Add(new[] { Str(r[0]), Str(r[1]), LoginName(Str(r[2])), Str(r[3]), Str(r[4]), Str(r[5]) });
                var mine = new HashSet<string>(all.Where(a => string.Equals(a[2], hereLogin, StringComparison.OrdinalIgnoreCase)).Select(a => a[1]));
                foreach (var a in all)
                {
                    if (string.Equals(a[2], hereLogin, StringComparison.OrdinalIgnoreCase) || !mine.Contains(a[1])) continue;
                    if (doc == "" || !string.Equals(a[5].Trim(), doc, StringComparison.OrdinalIgnoreCase)) continue;
                    DateTime made, changed;
                    if (!Store.TryDateTime(a[3], out made) || !Store.TryDateTime(a[4], out changed)) continue;
                    double gap = (changed - made).TotalSeconds;
                    if (gap < 1 || gap > 180) continue;           // KP's own record has both times the same
                    var guess = all.Where(o => o[0] != a[0] && o[1] != a[1] && !mine.Contains(o[1]) && string.Equals(o[2], a[2], StringComparison.OrdinalIgnoreCase))
                        .Select(o => { DateTime t; return new { o, ok = Store.TryDateTime(o[3], out t), t }; })
                        .Where(o => o.ok && Math.Abs((o.t - made).TotalMinutes) <= 20)
                        .OrderBy(o => Math.Abs((o.t - made).TotalMinutes)).FirstOrDefault();
                    rows.Add(new PutBack.Row
                    {
                        ImageId = "kp" + a[0], NowPid = a[1], TakenBy = a[2], Taken = a[3], Sure = false,
                        BackPid = guess != null ? guess.o[1] : "",
                        Why = guess != null ? "Best guess: " + a[2] + " took another X-ray of that patient " + (int)Math.Round(Math.Abs((guess.t - made).TotalMinutes)) + " min " + (guess.t >= made ? "later" : "earlier")
                                            : "Taken with " + a[2] + "'s login; pick the patient it belongs to"
                    });
                }
            }
            return rows;
        }

        /// <summary>Everyone who can take X-rays here: KP's logins and whoever KP recorded on its X-rays (newest first).</summary>
        public List<string> KnownLogins()
        {
            var list = new List<string>();
            try
            {
                using (var c = Conn())
                {
                    ImageCols(c);
                    if (hasCreateBy == true)
                        using (var r = Cmd(c, "select createby, max(id) m from image where ifnull(createby,'')<>'' group by createby order by m desc limit 20").ExecuteReader())
                            while (r.Read()) list.Add(LoginName(Str(r[0])));
                    try { using (var r = Cmd(c, "select name from doctor").ExecuteReader()) while (r.Read()) list.Add(Str(r[0]).Trim()); } catch { }
                }
            }
            catch (Exception ex) { Log.Write("KP logins not listed", ex); }
            return list.Where(s => s != "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public void SavePatient(Patient p)
        {
            BeforeWrite();
            string now = Store.Now();
            string sex = p.Gender == "Male" ? "0" : p.Gender == "Female" ? "1" : "0";
            string age, birthday;
            DateTime b;
            if (Store.TryDate(p.BirthDate, out b)) { birthday = p.BirthDate; age = p.AgeText; }
            else if (p.AgeYears > 0) { int a; int.TryParse(p.AgeText, out a); age = a.ToString(); birthday = (DateTime.Today.Year - a) + "-01-01"; }
            else { age = ""; birthday = ""; }
            using (var c = Conn())
            {
                long id;
                bool exists = long.TryParse(p.Id, out id) && Convert.ToInt64(Cmd(c, "select count(*) from patient where id=@p0", id).ExecuteScalar()) > 0;
                if (exists)
                {
                    Cmd(c, "update patient set surname='', name=@p0, sex=@p1, age=@p2, birthday=@p3, phone=@p4, telephone=@p5, email=@p6, address=@p7, annotation=@p8, caseIllness=@p9, updatetime=@p10, updateby=@p11 where id=@p12",
                        p.Name, sex, age, birthday, p.Phone1, p.Phone2, p.Email, p.Address, p.Notes, p.MedicalHistory, now, Doctor(c), id).ExecuteNonQuery();
                }
                else
                {
                    string doc = Doctor(c);
                    Cmd(c, "insert into patient (surname,name,sex,age,birthday,phone,telephone,fax,email,address,country,city,province,regions,newDate,logDate,doctor,caseIllness,annotation,deleteflag,createby,createtime) " +
                           "values ('',@p0,@p1,@p2,@p3,@p4,@p5,'',@p6,@p7,'','','','',@p8,@p8,@p9,@p10,@p11,'0',@p9,@p8)",
                        p.Name, sex, age, birthday, p.Phone1, p.Phone2, p.Email, p.Address, now, doc, p.MedicalHistory, p.Notes).ExecuteNonQuery();
                    id = Convert.ToInt64(Cmd(c, "select last_insert_rowid()").ExecuteScalar());
                    try { Cmd(c, "insert into doc_pat_rel (doctorName, patientId) values (@p0, @p1)", doc, id).ExecuteNonQuery(); } catch (Exception ex) { Log.Write("doc_pat_rel not written", ex); }
                    p.Id = p.Code = id.ToString();
                    Directory.CreateDirectory(Path.Combine(patientsDir, p.Id));
                    Log.Write("Added patient " + id + " to KP Dental");
                }
            }
            lock (L) { cache = null; sqlStats = null; }
        }

        public List<Patient> RemovedPatients()
        {
            var list = new List<Patient>();
            lock (L)
                using (var c = Conn())
                using (var r = Cmd(c, "select id,surname,name,sex,age,birthday,phone,telephone,email,address,annotation,caseIllness,newDate,createtime from patient where ifnull(deleteflag,'0')<>'0'").ExecuteReader())
                    while (r.Read()) { var p = ReadPatient(r); p.Removed = true; list.Add(p); }
            return list;
        }

        /// <summary>KP's own "deleted" flag: the patient leaves the list in both programs, nothing is erased.</summary>
        public void SetPatientRemoved(string id, bool removed)
        {
            long n; if (!long.TryParse(id, out n)) return;
            BeforeWrite();
            using (var c = Conn())
                Cmd(c, "update patient set deleteflag=@p0, updatetime=@p1 where id=@p2", removed ? "1" : "0", Store.Now(), n).ExecuteNonQuery();
            lock (L) { cache = null; sqlStats = null; }
            Log.Write((removed ? "Removed" : "Put back") + " patient " + id + " in KP Dental");
        }

        public List<XImage> AllImages()
        {
            var list = new List<XImage>();
            using (var c = Conn())
            using (var r = Cmd(c, "select id,patientId,toothLocation,imageTime from image where ifnull(deleteflag,'0')='0'").ExecuteReader())
                while (r.Read())
                    list.Add(new XImage { Id = "kp" + Str(r["id"]), PatientId = Str(r["patientId"]), Taken = Str(r["imageTime"]), Teeth = Teeth.FromKp(Str(r["toothLocation"]), S.KpMirrorTeeth) });
            list.AddRange(local.AllImages().Where(x => x.PatientId == ""));
            return list;
        }

        public Dictionary<string, string> LastActivity() { return new Dictionary<string, string>(Stats().Last); }

        public Dictionary<string, int> Counts()
        {
            var d = new Dictionary<string, int>(Stats().Counts);
            foreach (var kv in local.Counts()) if (kv.Key == "") d[""] = kv.Value;
            return d;
        }

        // ------------------------------------------------------------------ images
        static bool IsMainPng(string name)
        {
            string n = name.ToLowerInvariant();
            return n.EndsWith(".png") && !n.EndsWith("-zoom.png") && !n.EndsWith("-small.png");
        }

        public List<XImage> ImagesOf(string patientId, bool includeHidden)
        {
            if (string.IsNullOrEmpty(patientId)) return local.ImagesOf("", includeHidden);
            var list = new List<XImage>();
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var c = Conn())
            {
                var turns = Turns(c, "patientId=@p0", patientId);
                using (var r = Cmd(c, "select " + ImageCols(c) + " from image where patientId=@p0 and ifnull(deleteflag,'0')='0'", patientId).ExecuteReader())
                    while (r.Read()) { var x = ReadImage(r, turns); known.Add(Str(r["originalImage"])); list.Add(x); }
            }
            // X-ray files in the patient's folder that KP's database doesn't list (e.g. after KP was reinstalled)
            try
            {
                string dir = Path.Combine(patientsDir, patientId);
                if (Directory.Exists(dir))
                    foreach (var f in new DirectoryInfo(dir).GetFiles("*.png"))
                        if (IsMainPng(f.Name) && !known.Contains(f.Name)) list.Add(Orphan(patientId, f));
            }
            catch (Exception ex) { Log.Write("Can't list " + patientId, ex); }
            return list.Where(x => includeHidden || !x.Hidden).OrderByDescending(x => x.Taken).ToList();
        }

        /// <summary>How KP Dental shows this X-ray with HD on: {1, 1, nbegin, nend} from its HD processing row; null if none.
        /// (KP keeps three rows per X-ray, written together: hd+prehandle, prehandle only, and neither. The newest is the
        /// "neither" row, so 2.81.0 showed the X-ray with no processing at all.)</summary>
        public int[] ViewOf(XImage x)
        {
            if (x == null || x.Id == null || !x.Id.StartsWith("kp")) return null;
            try
            {
                using (var c = Conn())
                using (var r = Cmd(c, "select prehandle, hd, nbegin, nend from processing where imageId=@p0 and hd=1 and prehandle=1 and ifnull(deleteflag,'0')='0' order by id desc limit 1", x.Id.Substring(2)).ExecuteReader())
                {
                    if (!r.Read()) return null;
                    Func<int, int, int> num = (i, d) => { int n; return int.TryParse(Str(r[i]), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : d; };
                    int pre = num(0, 1), hd = num(1, 1), nb = num(2, 1), ne = num(3, 254);
                    if (nb < 0 || ne > 255 || nb >= ne) { nb = 1; ne = 254; }
                    return new[] { pre == 0 ? 0 : 1, hd == 0 ? 0 : 1, nb, ne };
                }
            }
            catch (Exception ex) { Log.Write("KP's view settings can't be read for " + x.Id, ex); return null; }
        }

        /// <summary>KP's current rotation / mirror for each image (processing row hd=1, prehandle=1).</summary>
        static Dictionary<string, string[]> Turns(SqliteConnection c, string where, object arg)
        {
            var d = new Dictionary<string, string[]>();
            using (var r = Cmd(c, "select imageId, rotate, flip from processing where " + where + " and hd=1 and prehandle=1 and ifnull(deleteflag,'0')='0' order by id", arg).ExecuteReader())
                while (r.Read()) d[Str(r[0])] = new[] { Str(r[1]), Str(r[2]) };
            return d;
        }

        XImage ReadImage(SqliteDataReader r, Dictionary<string, string[]> turns)
        {
            string id = Str(r["id"]), pid = Str(r["patientId"]);
            var x = new XImage
            {
                Id = "kp" + id,
                PatientId = pid,
                File = Path.Combine(patientsDir, pid, Str(r["originalImage"])),
                Taken = Str(r["imageTime"]),
                Teeth = Teeth.FromKp(Str(r["toothLocation"]), S.KpMirrorTeeth),
                Note = Str(r["annotation"]),
            };
            if (HasField(r, "createby")) x.TakenBy = LoginName(Str(r["createby"]));
            double mm; if (double.TryParse(Str(r["measurementFactor"]), NumberStyles.Any, CultureInfo.InvariantCulture, out mm) && mm > 0 && mm < 1) x.MmPerPixel = mm;
            string[] t;
            if (turns.TryGetValue(id, out t)) { int rot; int.TryParse(t[0], out rot); x.Rotation = Settings.Norm(rot); x.FlipH = t[1] == "1"; }
            ApplyExtra(x, false);
            return x;
        }

        XImage Orphan(string pid, FileInfo f)
        {
            var x = new XImage
            {
                Id = "kpf:" + pid + "/" + f.Name, PatientId = pid, File = f.FullName,
                Taken = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), MmPerPixel = 0.02
            };
            ApplyExtra(x, true);
            return x;
        }

        void ApplyExtra(XImage x, bool all)
        {
            Extra e; lock (L) extras.Images.TryGetValue(x.Id, out e);
            if (e == null) return;
            x.Brightness = e.Brightness; x.Contrast = e.Contrast; x.Gamma = e.Gamma == 0 ? 100 : e.Gamma; x.Invert = e.Invert; x.Sharpen = e.Sharpen; x.Style = e.Style; x.Filter = e.Filter; x.LowDose = e.LowDose;
            x.Hidden = e.Hidden; x.SeriesId = e.SeriesId ?? ""; x.Slot = e.Slot; x.Marks = (e.Marks ?? new List<Mark>()).ToList();
            x.TakenWas = e.TakenWas ?? ""; if (all && !string.IsNullOrEmpty(e.Taken)) x.Taken = e.Taken;
            if (all) { x.Teeth = e.Teeth ?? ""; x.Note = e.Note ?? ""; x.Rotation = e.Rotation; x.FlipH = e.FlipH; }
            else if (e.OwnTurn) { x.Rotation = e.Rotation; x.FlipH = e.FlipH; }
        }

        public XImage GetImage(string id)
        {
            if (id == null) return null;
            if (id.StartsWith("kpf:"))
            {
                var rest = id.Substring(4); int slash = rest.IndexOf('/');
                if (slash < 0) return null;
                var f = new FileInfo(Path.Combine(patientsDir, rest.Substring(0, slash), rest.Substring(slash + 1)));
                return f.Exists ? Orphan(rest.Substring(0, slash), f) : null;
            }
            long n;
            if (id.StartsWith("kp") && long.TryParse(id.Substring(2), out n))
                using (var c = Conn())
                {
                    var turns = Turns(c, "imageId=@p0", n);
                    using (var r = Cmd(c, "select " + ImageCols(c) + " from image where id=@p0", n).ExecuteReader())
                        return r.Read() ? ReadImage(r, turns) : null;
                }
            return local.GetImage(id);
        }

        /// <summary>The KP image that a file KP Dental just saved belongs to (null if KP hasn't recorded it yet).</summary>
        public XImage FindByFile(string fullPath)
        {
            string name = Path.GetFileName(fullPath);
            using (var c = Conn())
            {
                var idObj = Cmd(c, "select id from image where originalImage=@p0 order by id desc limit 1", name).ExecuteScalar();
                if (idObj == null || idObj is DBNull) return null;
                return GetImage("kp" + Str(idObj));
            }
        }

        public bool HasSource(string source) { return local.HasSource(source); }

        public XImage AddImage(string sourceFile, string patientId, DateTime taken, Action<XImage> fill)
        {
            if (string.IsNullOrEmpty(patientId)) return local.AddImage(sourceFile, patientId, taken, fill);
            var x = new XImage { PatientId = patientId, Source = sourceFile, Taken = taken.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), MmPerPixel = 0 };
            if (fill != null) fill(x);
            BeforeWrite();
            string dir = Path.Combine(patientsDir, patientId);
            Directory.CreateDirectory(dir);
            string uuid = Guid.NewGuid().ToString("N");
            string main = uuid + ".png", zoom = uuid + "-zoom.png", small = uuid + "-small.png";
            MarkMine(Path.Combine(dir, main));
            // if KP's database can't take the new row (busy, locked), the files just written are taken away again,
            // so a retry doesn't leave a loose duplicate copy in the patient's folder each time
            bool inKp = false;
            try
            {
            WriteKpFiles(sourceFile, Path.Combine(dir, main), Path.Combine(dir, zoom), Path.Combine(dir, small));
            long len = new FileInfo(Path.Combine(dir, main)).Length;
            string t = x.Taken, now = Store.Now();
            using (var c = Conn())
            {
                string doc = string.IsNullOrWhiteSpace(x.TakenBy) ? Doctor(c) : x.TakenBy.Trim();   // KP keeps who took it in createby
                if (string.IsNullOrWhiteSpace(x.TakenBy)) x.TakenBy = doc;
                // copy KP's own defaults from its newest X-ray, so KP treats it like one of its own
                var def = new Dictionary<string, string> {
                    {"voltage","65"},{"source","Sensor"},{"current","2"},{"exposureTime","0"},{"dose","0"},{"imageType","newSensorSDK"},
                    {"patientType","Adult"},{"imageAnalysis","No Analysis"},{"nLuminance","20"},{"measurementFactor","0.02"} };
                using (var r = Cmd(c, "select voltage,source,current,exposureTime,dose,imageType,patientType,imageAnalysis,nLuminance,measurementFactor from image order by id desc limit 1").ExecuteReader())
                    if (r.Read()) foreach (var k in def.Keys.ToList()) { string v = Str(r[k]); if (v != "") def[k] = v; }
                using (var tr = c.BeginTransaction())
                {
                var cmd = Cmd(c, "insert into image (patientId,toothType,toothLocation,voltage,source,current,exposureTime,dose,imageTime,modifyTime,imageType,annotation,instructions,originalImage,zoomImage,patientType,imageAnalysis,deleteflag,createby,createtime,updatetime,nLuminance,measurementFactor,smallImage,fileLength,markJson) " +
                    "values (@p0,'FDI',@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p7,@p8,@p9,'',@p10,@p11,@p12,@p13,'0',@p14,@p15,@p15,@p16,@p17,@p18,@p19,'[]')",
                    patientId, Teeth.ToKp(x.Teeth, S.KpMirrorTeeth), def["voltage"], def["source"], def["current"], def["exposureTime"], def["dose"], t, def["imageType"], x.Note ?? "",
                    main, zoom, def["patientType"], def["imageAnalysis"], doc, now, def["nLuminance"], def["measurementFactor"], small, len);
                cmd.Transaction = tr; cmd.ExecuteNonQuery();
                var idc = Cmd(c, "select last_insert_rowid()"); idc.Transaction = tr;
                long id = Convert.ToInt64(idc.ExecuteScalar());
                foreach (var hp in new[] { new[] { 1, 1 }, new[] { 0, 1 }, new[] { 0, 0 } })
                {
                    string rot = hp[0] == 1 ? Settings.Norm(x.Rotation).ToString() : "0", flip = hp[0] == 1 && x.FlipH ? "1" : "2";
                    var pc = Cmd(c, "insert into processing (rotate,flip,luminance,contrast,gamma,reference,measurementL,measurementA,unit,applyColormap,reverse,time,enhanceEdge,nbegin,nend,emboss,imageId,patientId,deleteflag,createby,createtime,hd,prehandle,auto_sharpen,auto_contrast,denoise,smooth,normalize,zrelief) " +
                        "values (@p0,@p1,'50','50','1','','','',@p2,'False','False',@p3,'0','1','254','0',@p4,@p5,'0',@p6,@p3,@p7,@p8,0,0,0,0,0,0)",
                        rot, flip, hp[0] == 1 ? "mm" : "", t, id, long.Parse(patientId), doc, hp[0], hp[1]);
                    pc.Transaction = tr; pc.ExecuteNonQuery();
                }
                tr.Commit();
                inKp = true;
                x.Id = "kp" + id;
                }
            }
            }
            catch
            {
                if (!inKp)
                    foreach (var f in new[] { main, zoom, small })
                        try { string fp = Path.Combine(dir, f); if (File.Exists(fp)) File.Delete(fp); } catch { }
                throw;
            }
            x.File = Path.Combine(dir, main);
            if (x.MmPerPixel <= 0) x.MmPerPixel = 0.02;
            SaveExtra(x, false);
            Log.Write("Added X-ray " + x.Id + " to KP patient " + patientId);
            return x;
        }

        /// <summary>Writes the X-ray as KP does: 16-bit grey PNG with its levels spread over the whole range (the sensor's
        /// raw levels look almost white everywhere else), plus a 412-pixel and a 130-pixel preview.
        /// The raw file the sensor wrote stays where it was (this app's capture folder).</summary>
        static void WriteKpFiles(string source, string main, string zoom, string small)
        {
            bool copied = false;
            if (Path.GetExtension(source).Equals(".png", StringComparison.OrdinalIgnoreCase) && Levels.IsGray16Png(source))
            {
                MarkMine(main + ".part");
                if (Levels.WriteClear(source, main)) copied = true;
                else
                {
                    try
                    {
                        using (var fs = File.OpenRead(source))
                        {
                            var f = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                            if (f.Format == PixelFormats.Gray16) { fs.Close(); File.Copy(source, main, false); copied = true; }
                        }
                    }
                    catch { }
                }
            }
            var g = ImageLoader.Load(source);
            if (!copied)
            {
                var px = new ushort[g.W * g.H];
                for (int i = 0; i < px.Length; i++) px[i] = (ushort)(g.Px[i] * 257);
                SavePng(BitmapSource.Create(g.W, g.H, 96, 96, PixelFormats.Gray16, null, px, g.W * 2), main);
            }
            SavePng(Preview(g, 412), zoom);
            SavePng(Preview(g, 130), small);
        }

        static BitmapSource Preview(GrayImage g, int longSide)
        {
            double k = (double)longSide / Math.Max(g.W, g.H);
            int w = Math.Max(1, (int)Math.Round(g.W * k)), h = Math.Max(1, (int)Math.Round(g.H * k));
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    byte v = g.Px[Math.Min(g.H - 1, (int)(y / k)) * g.W + Math.Min(g.W - 1, (int)(x / k))];
                    int o = (y * w + x) * 4; px[o] = px[o + 1] = px[o + 2] = v; px[o + 3] = 255;
                }
            return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        }

        static void SavePng(BitmapSource b, string path)
        {
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b));
            using (var fs = new FileStream(path, FileMode.CreateNew)) enc.Save(fs);
        }

        public void Update(XImage img)
        {
            if (img.Id.StartsWith("kpf:")) { SaveExtra(img, true); return; }
            long n;
            if (!(img.Id.StartsWith("kp") && long.TryParse(img.Id.Substring(2), out n)))
            {
                // an Inbox X-ray filed to a KP patient: copy it into KP, then take it out of the Inbox
                if (!string.IsNullOrEmpty(img.PatientId))
                {
                    var src = img;
                    AddImage(img.FullPath, img.PatientId, img.TakenAt == DateTime.MinValue ? DateTime.Now : img.TakenAt, x =>
                    { x.Teeth = src.Teeth; x.Note = src.Note; x.Style = src.Style; x.Rotation = src.Rotation; x.FlipH = src.FlipH; x.Brightness = src.Brightness; x.Contrast = src.Contrast; x.Gamma = src.Gamma; x.Invert = src.Invert; x.Sharpen = src.Sharpen; x.Filter = src.Filter; x.LowDose = src.LowDose; x.Marks = src.Marks; x.TakenBy = src.TakenBy ?? ""; });
                    local.Forget(img.Id);
                }
                else local.Update(img);
                return;
            }
            BeforeWrite();
            string now = Store.Now(); bool ownTurn = false;
            // A move to another patient is all-or-nothing: the files are copied to the new patient's folder first, KP's records
            // change in one step, and only then are the old files removed. If anything fails, the copies are taken away again and
            // KP's records stay as they were, so the X-ray is never left pointing at a folder that doesn't have it.
            var copied = new List<string>(); var oldFiles = new List<string>();
            using (var c = Conn())
            {
                string doc = Doctor(c);
                using (var tr = c.BeginTransaction())
                {
                    try
                    {
                        string oldPid = Str(CmdT(c, tr, "select patientId from image where id=@p0", n).ExecuteScalar());
                        if (oldPid != "" && img.PatientId != "" && oldPid != img.PatientId) MoveFiles(c, tr, n, oldPid, img.PatientId, copied, oldFiles);
                        CmdT(c, tr, "update image set toothType='FDI', toothLocation=@p0, annotation=@p1, modifyTime=@p2, updatetime=@p2, updateby=@p3 where id=@p4",
                            Teeth.ToKp(img.Teeth, S.KpMirrorTeeth), img.Note ?? "", now, doc, n).ExecuteNonQuery();
                        int rows = CmdT(c, tr, "update processing set rotate=@p0, flip=@p1, updatetime=@p2, updateby=@p3 where id=(select max(id) from processing where imageId=@p4 and hd=1 and prehandle=1)",
                            Settings.Norm(img.Rotation).ToString(), img.FlipH ? "1" : "2", now, doc, n).ExecuteNonQuery();
                        if (rows == 0) Log.Write("No KP turn record for image " + n + "; turn kept by this app (shared with the other PCs)");
                        ownTurn = rows == 0;
                        tr.Commit();
                    }
                    catch
                    {
                        foreach (var f in copied) try { File.Delete(f); } catch (Exception ex) { Log.Write("Could not take back a copy after a failed move: " + f, ex); }
                        oldFiles.Clear();
                        throw;
                    }
                }
            }
            foreach (var f in oldFiles)
                try { File.Delete(f); }
                catch (Exception ex) { Log.Write("The old copy of a moved KP X-ray stays (KP Dental may have it open): " + f, ex); }
            SaveExtra(img, false, ownTurn);
        }

        public void SetTaken(string id, DateTime taken)
        {
            bool loose = id.StartsWith("kpf:"); long n = 0;
            if (!loose && !(id.StartsWith("kp") && long.TryParse(id.Substring(2), out n))) { local.SetTaken(id, taken); return; }
            var x = GetImage(id);
            if (x == null) return;
            string t = taken.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), first = string.IsNullOrEmpty(x.TakenWas) ? x.Taken : x.TakenWas;
            if (!loose)
            {
                BeforeWrite();
                using (var c = Conn())
                    Cmd(c, "update image set imageTime=@p0, modifyTime=@p1, updatetime=@p1, updateby=@p2 where id=@p3", t, Store.Now(), Doctor(c), n).ExecuteNonQuery();
            }
            lock (L)
            {
                Extra e;
                if (!extras.Images.TryGetValue(id, out e))
                    extras.Images[id] = e = new Extra { Teeth = loose ? x.Teeth : "", Note = loose ? x.Note : "", Rotation = loose ? x.Rotation : 0, FlipH = loose && x.FlipH };
                e.TakenWas = first; if (loose) e.Taken = t; e.At = DateTime.UtcNow.Ticks;
            }
            ShareExtras();
        }

        static SqliteCommand CmdT(SqliteConnection c, SqliteTransaction tr, string sql, params object[] args)
        {
            var cmd = Cmd(c, sql, args); cmd.Transaction = tr; return cmd;
        }

        /// <summary>Copies the X-ray's files into the new patient's folder and changes KP's records, inside the caller's transaction.
        /// The copies made are listed (taken away if the move fails); the old files are listed for removal once it has worked.</summary>
        void MoveFiles(SqliteConnection c, SqliteTransaction tr, long id, string fromPid, string toPid, List<string> copied, List<string> oldFiles)
        {
            string orig, zoom, small;
            using (var r = CmdT(c, tr, "select originalImage, zoomImage, smallImage from image where id=@p0", id).ExecuteReader())
            {
                if (!r.Read()) return;
                orig = Str(r[0]); zoom = Str(r[1]); small = Str(r[2]);
            }
            string from = Path.Combine(patientsDir, fromPid), to = Path.Combine(patientsDir, toPid);
            Directory.CreateDirectory(to);
            foreach (var f in new[] { orig, zoom, small })
            {
                if (f == "") continue;
                string a = Path.Combine(from, f), b = Path.Combine(to, f);
                if (!File.Exists(a)) continue;
                if (!File.Exists(b))
                {
                    MarkMine(b);
                    try { File.Copy(a, b); }
                    catch { try { if (File.Exists(b)) File.Delete(b); } catch { } throw; }
                    copied.Add(b);
                    oldFiles.Add(a);       // a file already in the new folder is left alone, and so is the old one
                }
            }
            long pid; long.TryParse(toPid, out pid);
            CmdT(c, tr, "update image set patientId=@p0 where id=@p1", toPid, id).ExecuteNonQuery();
            CmdT(c, tr, "update processing set patientId=@p0 where imageId=@p1", pid, id).ExecuteNonQuery();
            Log.Write("Moved KP image " + id + " from patient " + fromPid + " to " + toPid);
        }

        void SaveExtra(XImage x, bool all, bool ownTurn = false)
        {
            bool turn = all || ownTurn;
            lock (L)
            {
                Extra was; extras.Images.TryGetValue(x.Id, out was);
                extras.Images[x.Id] = new Extra
                {
                    Taken = was != null ? was.Taken : "", TakenWas = was != null ? was.TakenWas : "",
                    Brightness = x.Brightness, Contrast = x.Contrast, Gamma = x.Gamma, Invert = x.Invert, Sharpen = x.Sharpen, Style = x.Style, Filter = x.Filter, LowDose = x.LowDose, Hidden = x.Hidden,
                    SeriesId = x.SeriesId ?? "", Slot = x.Slot, Marks = (x.Marks ?? new List<Mark>()).ToList(),
                    Teeth = all ? x.Teeth : "", Note = all ? x.Note : "", Rotation = turn ? x.Rotation : 0, FlipH = turn && x.FlipH, OwnTurn = ownTurn,
                    At = DateTime.UtcNow.Ticks
                };
            }
            ShareExtras();
        }

        void ShareExtras()
        {
            SaveExtras();
            extrasDirty = true;
            System.Threading.Tasks.Task.Run(() => { try { var d = Assistant.SharedDir; if (d != null) SyncExtras(d); } catch { } });
        }

        volatile bool extrasDirty = true;
        readonly Dictionary<string, string> extrasRead = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // the other PCs' files as last read (size and time): unchanged ones aren't read again
        static readonly object extrasSync = new object();
        /// <summary>Shares this PC's X-ray settings (turns the KP database can't hold, looks, marks, series, removed X-rays)
        /// with the other PCs: each PC writes its own file; the newest change to each X-ray wins.</summary>
        public void SyncExtras(string hatabaDir)
        {
            if (!System.Threading.Monitor.TryEnter(extrasSync)) return;
            try
            {
                var dir = Path.Combine(Path.GetDirectoryName(hatabaDir), "extras");
                Directory.CreateDirectory(dir);
                string me = Environment.MachineName;
                bool changed = false;
                foreach (var file in Directory.GetFiles(dir, "*.json"))
                {
                    if (string.Equals(Path.GetFileNameWithoutExtension(file), me, StringComparison.OrdinalIgnoreCase)) continue;
                    var fi = new FileInfo(file); string stamp = fi.Length + ":" + fi.LastWriteTimeUtc.Ticks, seen;
                    if (extrasRead.TryGetValue(file, out seen) && seen == stamp) continue;
                    Extras o;
                    try { o = Json().Deserialize<Extras>(File.ReadAllText(file, Encoding.UTF8)); } catch (Exception ex) { Log.Write("X-ray settings from " + Path.GetFileName(file) + " could not be read", ex); continue; }
                    if (o == null) continue;
                    lock (L)
                    {
                        if (o.Images != null)
                            foreach (var kv in o.Images)
                            {
                                Extra mine;
                                if (kv.Value == null) continue;
                                if (!extras.Images.TryGetValue(kv.Key, out mine) || kv.Value.At > mine.At) { extras.Images[kv.Key] = kv.Value; changed = true; }
                            }
                        if (o.Series != null)
                            foreach (var s in o.Series) if (s != null && !extras.Series.Any(x => x.Id == s.Id)) { extras.Series.Add(s); changed = true; }
                    }
                    extrasRead[file] = stamp;
                }
                if (changed) { SaveExtras(); extrasDirty = true; }
                if (extrasDirty)
                {
                    extrasDirty = false;       // before reading them, so a change made while the file is written goes with the next one
                    try { string t; lock (L) t = Json().Serialize(extras); Store.WriteAtomic(Path.Combine(dir, me + ".json"), t); }
                    catch { extrasDirty = true; throw; }
                }
            }
            finally { System.Threading.Monitor.Exit(extrasSync); }
        }

        // ------------------------------------------------------------------ series (kept by this app)
        public Series NewSeries(string patientId, string template)
        {
            var s = new Series { PatientId = patientId, Template = template };
            lock (L) extras.Series.Add(s);
            SaveExtras();
            return s;
        }
        public List<Series> SeriesOf(string patientId)
        {
            lock (L) return extras.Series.Where(s => patientId == null || s.PatientId == patientId).OrderByDescending(s => s.Started).ToList();
        }
        public List<XImage> ImagesOfSeries(string seriesId)
        {
            var s = Store.GetSeries(seriesId);
            if (s == null) return new List<XImage>();
            return ImagesOf(s.PatientId, false).Where(i => i.SeriesId == seriesId).ToList();
        }

        // ------------------------------------------------------------------ recovering patients lost when KP was reinstalled
        public class RecoveryPlan
        {
            public string BackupZip; public int Patients; public int Images; public int MissingFiles;
            public override string ToString() { return Path.GetFileName(BackupZip); }
        }

        static readonly Regex BackupName = new Regex(@"DB_V[\d.]+-p(\d+)-i(\d+)-(.+)\.zip$", RegexOptions.IgnoreCase);

        /// <summary>Finds KP's own hourly backup with the most X-rays and counts what it has that the live database lacks.</summary>
        public RecoveryPlan PlanRecovery()
        {
            string dbDir = Path.Combine(root, "db");
            if (!Directory.Exists(dbDir)) return null;
            var best = Directory.GetFiles(dbDir, "DB_*.zip", SearchOption.AllDirectories)
                .Select(f => new { f, m = BackupName.Match(Path.GetFileName(f)) })
                .Where(x => x.m.Success)
                .OrderByDescending(x => int.Parse(x.m.Groups[2].Value)).ThenByDescending(x => int.Parse(x.m.Groups[1].Value)).ThenByDescending(x => x.m.Groups[3].Value)
                .Select(x => x.f).FirstOrDefault();
            if (best == null) return null;
            string tmp = ExtractBackup(best);
            try
            {
                using (var c = Conn())
                {
                    Attach(c, tmp);
                    var plan = new RecoveryPlan { BackupZip = best };
                    plan.Patients = Convert.ToInt32(Cmd(c, "select count(*) from old.patient where ifnull(deleteflag,'0')='0' and id not in (select id from main.patient)").ExecuteScalar());
                    int images = 0, missing = 0;
                    using (var r = Cmd(c, "select patientId, originalImage from old.image where ifnull(deleteflag,'0')='0' and id not in (select id from main.image) and cast(patientId as integer) in (select id from main.patient union select id from old.patient where ifnull(deleteflag,'0')='0')").ExecuteReader())
                        while (r.Read()) { if (File.Exists(Path.Combine(patientsDir, Str(r[0]), Str(r[1])))) images++; else missing++; }
                    plan.Images = images; plan.MissingFiles = missing;
                    Cmd(c, "detach database old").ExecuteNonQuery();
                    return plan;
                }
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        static string ExtractBackup(string zip)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "kp-backup-" + Guid.NewGuid().ToString("N") + ".db");
            using (var z = ZipFile.OpenRead(zip))
            {
                var e = z.Entries.FirstOrDefault(x => x.Name.EndsWith(".db", StringComparison.OrdinalIgnoreCase));
                if (e == null) throw new InvalidDataException("No database inside " + zip);
                e.ExtractToFile(tmp);
            }
            return tmp;
        }

        static void Attach(SqliteConnection c, string file) { Cmd(c, "attach database @p0 as old", file).ExecuteNonQuery(); }

        static List<string> CommonColumns(SqliteConnection c, SqliteTransaction tr, string table)
        {
            Func<string, List<string>> cols = schema =>
            {
                var l = new List<string>();
                var cmd = Cmd(c, "pragma " + schema + ".table_info(" + table + ")"); cmd.Transaction = tr;
                using (var r = cmd.ExecuteReader()) while (r.Read()) l.Add(Str(r["name"]));
                return l;
            };
            var oldCols = new HashSet<string>(cols("old"), StringComparer.OrdinalIgnoreCase);
            return cols("main").Where(oldCols.Contains).ToList();
        }

        /// <summary>Copies back patients (with their X-ray records, turns and measurements) that exist in the backup but not in KP now.
        /// Only adds; nothing in KP's current database is changed or removed.</summary>
        public string Recover(RecoveryPlan plan)
        {
            BeforeWrite(true);
            string tmp = ExtractBackup(plan.BackupZip);
            try
            {
                using (var c = Conn())
                {
                    Attach(c, tmp);
                    int p, i, pr, m;
                    using (var tr = c.BeginTransaction())
                    {
                        Func<string, int> exec = sql => { var cmd = Cmd(c, sql); cmd.Transaction = tr; return cmd.ExecuteNonQuery(); };
                        Func<string, string, int> copy = (table, where) =>
                        {
                            var cols = string.Join(",", CommonColumns(c, tr, table).Select(x => "\"" + x + "\""));
                            return exec("insert into main." + table + " (" + cols + ") select " + cols + " from old." + table + " where " + where);
                        };
                        exec("create temp table rp as select id from old.patient where ifnull(deleteflag,'0')='0' and id not in (select id from main.patient)");
                        p = copy("patient", "id in (select id from temp.rp)");
                        exec("create temp table ri as select id from old.image where ifnull(deleteflag,'0')='0' and id not in (select id from main.image) and cast(patientId as integer) in (select id from main.patient)");
                        i = copy("image", "id in (select id from temp.ri)");
                        exec("create temp table rpr as select id from old.processing where imageId in (select id from temp.ri) and id not in (select id from main.processing)");
                        pr = copy("processing", "id in (select id from temp.rpr)");
                        m = copy("measure", "processing_id in (select id from temp.rpr) and id not in (select id from main.measure)");
                        try { exec("insert into main.doc_pat_rel (doctorName, patientId) select doctorName, patientId from old.doc_pat_rel where patientId in (select id from temp.rp)"); }
                        catch (Exception ex) { Log.Write("doc_pat_rel not recovered", ex); }
                        tr.Commit();
                    }
                    Cmd(c, "detach database old").ExecuteNonQuery();
                    lock (L) { cache = null; sqlStats = null; }
                    string msg = "Recovered " + p + " patients and " + i + " X-ray records (" + pr + " turn records, " + m + " measurements) from " + Path.GetFileName(plan.BackupZip);
                    Log.Write(msg);
                    return msg;
                }
            }
            finally { try { File.Delete(tmp); } catch { } }
        }
    }
}
