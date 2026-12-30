using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Scheduled copies to a USB drive (or any folder) that can be brought back: one patient or the whole clinic.
    /// The drive gets a folder "Elhattab X-Ray USB backup" with every X-ray file (copied once, never deleted),
    /// the photos, and a dated list of patients and X-rays for each backup (the newest 60 are kept).</summary>
    public static class UsbBackup
    {
        public const string FolderName = "Elhattab X-Ray USB backup";
        const int KeepSnapshots = 60;
        static int running;
        static System.Threading.Timer timer;
        static DateTime remindedOn = DateTime.MinValue, failedOn = DateTime.MinValue;
        static readonly DateTime[] retryAt = new DateTime[3];       // a place that failed is tried again by itself 3 hours later, not every 10 minutes
        public static string Status = "";
        public static event Action Changed;
        /// <summary>Raised on a background thread with a short message for a tray balloon.</summary>
        public static event Action<string> Notice;
        public static bool Running { get { return running == 1; } }

        public class SnapImage { public XImage X { get; set; } public string File { get; set; } }
        public class Snapshot
        {
            public string Made { get; set; }
            public string Version { get; set; }
            public string Pc { get; set; }
            public string Library { get; set; }
            public List<Patient> Patients { get; set; }
            public List<SnapImage> Images { get; set; }
            public Dictionary<string, List<Photo>> Photos { get; set; }
            public Snapshot() { Patients = new List<Patient>(); Images = new List<SnapImage>(); Photos = new Dictionary<string, List<Photo>>(); }
        }

        public static string Root(string dir) { return string.IsNullOrEmpty(dir) ? "" : Path.Combine(dir, FolderName); }
        /// <summary>The place that holds the app's backup, when the folder chosen is that place, the backup itself, a folder inside it, or the folder just above. Null when there is no backup.</summary>
        public static string FindDir(string chosen)
        {
            if (string.IsNullOrEmpty(chosen)) return null;
            try
            {
                if (Directory.Exists(Root(chosen))) return chosen;
                var d = new DirectoryInfo(chosen);
                for (int up = 0; d != null && up < 3; up++, d = d.Parent)
                    if (d.Parent != null && string.Equals(d.Name, FolderName, StringComparison.OrdinalIgnoreCase)) return d.Parent.FullName;
                foreach (var sub in Directory.GetDirectories(chosen)) if (Directory.Exists(Root(sub))) return sub;
            }
            catch (Exception ex) { Log.Write("Looking for a backup in " + chosen, ex); }
            return null;
        }

        static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        static void Say(string s) { Status = s; var c = Changed; if (c != null) try { c(); } catch { } }

        public static bool DriveThere(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try { var r = Path.GetPathRoot(dir); return Directory.Exists(r) && (Directory.Exists(dir) || Directory.Exists(Path.GetDirectoryName(dir.TrimEnd('\\')) ?? r)); } catch { return false; }
        }

        public static readonly string[] PlaceNames = { "USB drive", "Clinic network", "Google Drive or iCloud" };

        public static string DirOf(Settings S, int place) { return S == null ? "" : (place == 0 ? S.BackupDir : place == 1 ? S.BackupDir2 : S.BackupDir3) ?? ""; }
        public static string LastOf(Settings S, int place) { return S == null ? "" : (place == 0 ? S.BackupLast : place == 1 ? S.BackupLast2 : S.BackupLast3) ?? ""; }
        public static string NoteOf(Settings S, int place) { return S == null ? "" : (place == 0 ? S.BackupNote : place == 1 ? S.BackupNote2 : S.BackupNote3) ?? ""; }
        public static void SetDir(Settings S, int place, string dir) { if (place == 0) S.BackupDir = dir; else if (place == 1) S.BackupDir2 = dir; else S.BackupDir3 = dir; }
        static void SetResult(Settings S, int place, string last, string note)
        {
            if (place == 0) { if (last != null) S.BackupLast = last; S.BackupNote = note; }
            else if (place == 1) { if (last != null) S.BackupLast2 = last; S.BackupNote2 = note; }
            else { if (last != null) S.BackupLast3 = last; S.BackupNote3 = note; }
        }
        /// <summary>Places that are chosen (0 USB, 1 clinic network, 2 Google Drive).</summary>
        public static List<int> Places(Settings S) { return Enumerable.Range(0, 3).Where(i => DirOf(S, i) != "").ToList(); }

        public static bool Due(Settings S) { return S != null && Places(S).Any(i => Due(S, i)); }
        public static bool Due(Settings S, int place)
        {
            if (S == null || S.BackupEvery <= 0 || DirOf(S, place) == "") return false;
            DateTime last;
            return !Store.TryDateTime(LastOf(S, place), out last) || (DateTime.Now - last).TotalHours >= S.BackupEvery * 24 - 1;
        }

        /// <summary>Checks every 10 minutes: backs up each place when it's time and it can be reached, reminds once a day when it can't.
        /// Once a week it also checks that the backups open.</summary>
        public static void Start()
        {
            if (timer != null) return;
            timer = new System.Threading.Timer(_ =>
            {
                try
                {
                    var S = Settings.Current;
                    if (S == null || Running) return;
                    var due = Places(S).Where(i => Due(S, i) && DateTime.Now >= retryAt[i]).ToList();
                    var there = due.Where(i => DriveThere(DirOf(S, i))).ToList();
                    if (there.Count > 0)
                    {
                        RunNow(there).Wait();
                        var bad = there.Where(i => NoteOf(S, i).StartsWith("Failed")).ToList();
                        if (bad.Count > 0 && failedOn.Date != DateTime.Today)
                        {
                            failedOn = DateTime.Today;
                            var n = Notice; if (n != null) n("The backup to " + string.Join(", ", bad.Select(i => PlaceNames[i])) + " failed. See Settings → Backup.");
                        }
                    }
                    var missing = due.Except(there).ToList();
                    if (missing.Count > 0 && remindedOn.Date != DateTime.Today)
                    {
                        remindedOn = DateTime.Today;
                        var n = Notice;
                        if (n != null) n(missing.Contains(0) && missing.Count == 1
                            ? "The USB backup is due. Plug in the backup drive (" + S.BackupDir + ") and it starts by itself."
                            : "A backup is due but can't be reached: " + string.Join(", ", missing.Select(i => PlaceNames[i] + " (" + DirOf(S, i) + ")")) + ".");
                    }
                    NewOnes();
                    if (CheckDue(S) && !Running) { var r = Check(); if (S.BackupCheckBad) { var n = Notice; if (n != null) n("Weekly backup check found a problem: " + r); } }
                }
                catch (Exception ex) { Log.Write("Backup check failed", ex); }
            }, null, TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(10));
            soon = new System.Threading.Timer(_ => { try { Interlocked.Exchange(ref waiting, 0); if (Running) Soon(); else NewOnes(); } catch (Exception ex) { Log.Write("iCloud copy of a new X-ray", ex); } }, null, Timeout.Infinite, Timeout.Infinite);
            Store.Changed += Soon;
        }

        // ------------------------------------------------------------------ iCloud: every new X-ray at once
        static System.Threading.Timer soon; static int waiting;
        static readonly HashSet<string>[] known = new HashSet<string>[3];      // the X-rays each place has, as of its last look
        static readonly Dictionary<string, int> tries = new Dictionary<string, int>();
        static void Soon() { if (Interlocked.Exchange(ref waiting, 1) == 0) soon.Change(60000, Timeout.Infinite); }

        /// <summary>A folder inside iCloud Drive (iCloud for Windows names it iCloudDrive).</summary>
        public static bool InICloud(string dir) { return (dir ?? "").Split('\\', '/').Any(p => p.Equals("iCloudDrive", StringComparison.OrdinalIgnoreCase)); }

        /// <summary>The place that holds a backup in this PC's iCloud Drive, or null.</summary>
        public static string ICloudBackup()
        {
            var at = new List<string> { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
            try { at.AddRange(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName)); } catch { }
            return at.Select(d => Path.Combine(d, "iCloudDrive")).Where(Directory.Exists).Select(FindDir).FirstOrDefault(d => d != null);
        }

        /// <summary>A minute after a change here: when there is an X-ray that iCloud doesn't have yet, it is copied with a new list.
        /// The list of the same day is replaced, so there is one list a day. Null when there was nothing to do.</summary>
        internal static string NewOnes()
        {
            var S = Settings.Current;
            if (S == null || S.BackupEvery <= 0 || Running || Store.Lib == null) return null;
            var places = Places(S).Where(i => InICloud(DirOf(S, i)) && DateTime.Now >= retryAt[i] && DriveThere(DirOf(S, i))).ToList();
            if (places.Count == 0) return null;
            var ids = Store.Lib.AllImages().Select(x => x.Id).ToList();
            Func<int, List<string>> lacks = i => ids.Where(id => { int n; return (known[i] == null || !known[i].Contains(id)) && !(tries.TryGetValue(id, out n) && n >= 3); }).ToList();
            places = places.Where(i => lacks(i).Count > 0).ToList();
            if (places.Count == 0) return null;
            string r = RunNow(places, false, true).Result;
            foreach (var id in places.Where(i => known[i] != null).SelectMany(lacks).Distinct().ToList()) { int n; tries.TryGetValue(id, out n); tries[id] = n + 1; }     // no file to copy: not looked for at every change
            return r;
        }

        /// <summary>When the newest backup at any chosen place that can be reached was made, or null when there is none.</summary>
        public static DateTime? Newest(Settings S)
        {
            DateTime? best = null;
            foreach (var i in Places(S))
            {
                if (!DriveThere(DirOf(S, i))) continue;
                var f = Snapshots(DirOf(S, i)).FirstOrDefault(); if (f == null) continue;
                DateTime d;
                if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f).Replace("backup-", ""), "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)) d = File.GetLastWriteTime(f);
                if (best == null || d > best) best = d;
            }
            return best;
        }

        /// <summary>Backs up to every chosen place that can be reached now (or only the places given).
        /// update: the new backup takes the place of the newest one there, instead of being kept beside it.</summary>
        /// newOnly: writes nothing when the place already has every file.
        public static Task<string> RunNow(List<int> only = null, bool update = false, bool newOnly = false)
        {
            if (Interlocked.Exchange(ref running, 1) == 1) return Task.FromResult("A backup is already running.");
            Say("Backing up…");
            return Task.Run(() =>
            {
                var S = Settings.Current;
                var lines = new List<string>();
                try
                {
                    var places = only ?? Places(S);
                    if (places.Count == 0) return "Choose where the backup goes first.";
                    foreach (var i in places)
                    {
                        try { lines.Add(PlaceNames[i] + ": " + Run(i, update, newOnly)); }
                        catch (Exception ex)
                        {
                            Log.Write("Backup to " + PlaceNames[i] + " failed", ex);
                            retryAt[i] = DateTime.Now.AddHours(3);
                            if (S != null) { SetResult(S, i, null, "Failed " + Store.Now() + ": " + ex.Message); S.Save(); }
                            lines.Add(PlaceNames[i] + ": the backup failed: " + ex.Message);
                        }
                    }
                    Say(places.Count == 1 ? lines[0] : "Done.");
                    return string.Join("\n\n", lines);
                }
                finally { Interlocked.Exchange(ref running, 0); var c = Changed; if (c != null) try { c(); } catch { } }
            });
        }

        static string Run(int place, bool update, bool newOnly = false)
        {
            var S = Settings.Current;
            string dir = DirOf(S, place);
            if (S == null || dir == "") return "Choose the place first.";
            if (!DriveThere(dir)) { SetResult(S, place, null, "Couldn't be reached " + Store.Now() + "."); S.Save(); return place == 0 ? "The backup drive (" + dir + ") isn't plugged in." : dir + " can't be reached now."; }
            Say("Backing up to " + PlaceNames[place] + "…");
            string root = Root(dir);
            Directory.CreateDirectory(Path.Combine(root, "files")); Directory.CreateDirectory(Path.Combine(root, "snapshots"));

            string old = Snapshots(dir).FirstOrDefault();
            if (newOnly) update = old != null && Path.GetFileName(old).StartsWith("backup-" + DateTime.Now.ToString("yyyyMMdd"));     // one list a day, however many X-rays are taken
            if (!update) old = null;

            var snap = new Snapshot { Made = Store.Now(), Version = Updater.Current.ToString(), Pc = Environment.MachineName, Library = Store.Lib != null && Store.Lib.IsKp ? "KP Dental" : "Elhattab X-Ray" };
            var live = Store.Patients; foreach (var p in live) p.Removed = false;
            var gone = new List<Patient>(); try { gone = Store.RemovedPatients(); foreach (var p in gone) p.Removed = true; } catch { }
            snap.Patients = live.Concat(gone).ToList();
            int copied = 0, failed = 0; long bytes = 0; string firstError = null;
            // everything to copy is listed first, so a drive that is too small is refused before it is filled
            var todo = new List<Copying>();
            var ids = snap.Patients.Select(p => p.Id).Concat(new[] { "" }).Distinct().ToList();
            int done = 0;
            foreach (var pid in ids)
            {
                done++;
                if (done % 50 == 0) Say("Looking for new X-rays… " + done + " of " + ids.Count + " patients");
                List<XImage> list;
                try { list = Store.ImagesOf(pid, true); } catch (Exception ex) { failed++; if (firstError == null) firstError = ex.Message; Log.Write("USB backup: X-rays of " + pid + " unreadable", ex); continue; }
                var there = Sizes(Path.Combine(root, "files", Safe(pid == "" ? "inbox" : pid)));
                foreach (var x in list)
                {
                    if (x.PatientId == "filed-to-kp") continue;
                    string rel = FileFor(x, pid);
                    try
                    {
                        var src = new FileInfo(x.FullPath);
                        if (!src.Exists) continue;
                        long size;
                        var si = new SnapImage { X = x, File = rel };
                        if (there.TryGetValue(Path.GetFileName(rel), out size) && size == src.Length) snap.Images.Add(si);
                        else todo.Add(new Copying { From = src.FullName, To = Path.Combine(root, rel), Size = src.Length, Old = size, Image = si });
                    }
                    catch (Exception ex) { failed++; if (firstError == null) { firstError = ex.Message; Log.Write("USB backup: " + rel, ex); } }
                }
                // photos and panoramas
                if (pid == "") continue;
                var photos = Photos.Of(pid);
                if (photos.Count == 0) continue;
                snap.Photos[pid] = photos;
                there = Sizes(Path.Combine(root, "photos", Safe(pid)));
                foreach (var ph in photos)
                    try
                    {
                        var src = new FileInfo(Photos.FullPath(pid, ph));
                        long size;
                        if (there.TryGetValue(ph.File, out size) && size == src.Length) continue;
                        todo.Add(new Copying { From = src.FullName, To = Path.Combine(root, "photos", Safe(pid), ph.File), Size = src.Length, Old = size });
                    }
                    catch (Exception ex) { failed++; if (firstError == null) { firstError = ex.Message; Log.Write("USB backup photo", ex); } }
            }

            if (newOnly && todo.Count == 0 && failed == 0) { known[place] = new HashSet<string>(snap.Images.Select(i => i.X.Id)); return "nothing new."; }
            long need = todo.Sum(t => t.Size - t.Old), free = FreeOn(dir), spare = Spare(dir);
            if (free >= 0 && need > 0 && need + spare > free)
                throw new IOException("not enough space on the drive: " + todo.Count + " files need " + DataMove.Gb(need) + ", and only " + DataMove.Gb(free) + " is free. Free at least " + DataMove.Gb(need + spare - free) + " or choose another place. Nothing was copied, and the older backups there are kept");
            done = 0;
            foreach (var t in todo)
            {
                if (++done % 50 == 0) Say("Backing up to " + PlaceNames[place] + "… " + done + " of " + todo.Count + " files");
                try
                {
                    CopySafe(t.From, t.To); copied++; bytes += t.Size;
                    if (t.Image != null) snap.Images.Add(t.Image);
                }
                catch (Exception ex) { failed++; if (firstError == null) { firstError = ex.Message; Log.Write("USB backup: " + t.To.Substring(root.Length + 1), ex); } }
            }

            // the sensor driver goes along, so a new or repaired PC can get the sensor working again from this backup
            try { string d = DriverBackup.CopyTo(Path.Combine(root, "sensor driver")); if (d != null) Log.Write("Sensor driver copied to the backup: " + d); }
            catch (Exception ex) { Log.Write("USB backup: sensor driver", ex); }

            try { Autoclave.BackUp(Autoclave.LogDir, Path.Combine(root, "autoclave")); }
            catch (Exception ex) { failed++; if (firstError == null) firstError = "autoclave log: " + ex.Message; Log.Write("USB backup: autoclave log", ex); }

            known[place] = new HashSet<string>(snap.Images.Select(i => i.X.Id));
            string name = "backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json";
            string path = Path.Combine(root, "snapshots", name);
            File.WriteAllText(path + ".part", Js().Serialize(snap));
            File.Move(path + ".part", path);
            // update: the old list goes only now, once the new one is written, reads back and holds everything the old one had
            // (a file that couldn't be copied is not in the new list, so it only holds the old one back when the old one had it)
            bool keptOld = false;
            if (old != null)
                try
                {
                    if (Covers(Read(path), Read(old))) File.Delete(old); else keptOld = true;
                }
                catch (Exception ex) { keptOld = true; Log.Write("Backup update: the old one is kept", ex); }
            var olds = Directory.GetFiles(Path.Combine(root, "snapshots"), "backup-*.json").OrderByDescending(f => f).Skip(KeepSnapshots).ToList();
            foreach (var o in olds) try { File.Delete(o); } catch { }
            try { File.WriteAllText(Path.Combine(root, "READ ME.txt"), "Backup made by Elhattab X-Ray. To bring patients back: Elhattab X-Ray > Settings > Backup > Restore…\r\nfiles = the X-rays, photos = photos and panoramas, snapshots = the list of patients and X-rays at each backup, sensor driver = the KP sensor driver (Settings > Sensor > Restore driver).\r\nKeep this drive private: it holds patient records.\r\n"); } catch { }

            string note = snap.Patients.Count + " patients, " + snap.Images.Count + " X-rays (" + copied + " new files, " + (bytes / 1048576.0).ToString("0.#") + " MB)";
            if (failed > 0) note += ". " + failed + " couldn't be copied: " + firstError;
            if (keptOld) note += ". The old backup is kept too, because it couldn't be fully replaced";
            SetResult(S, place, Store.Now(), note); S.Save();
            Say("Done: " + note);
            Log.Write("Backup to " + PlaceNames[place] + " " + root + ": " + note);
            return failed == 0 ? (old != null && !keptOld ? "Old backup updated: " : "Backed up: ") + note + "." : (old != null && !keptOld ? "Old backup updated, with problems: " : "Backed up with problems: ") + note;
        }

        /// <summary>The names and sizes of the files in a folder, read in one go (asking file by file is slow on a USB or network drive).</summary>
        static Dictionary<string, long> Sizes(string dir)
        {
            var d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var di = new DirectoryInfo(dir);
            if (di.Exists) foreach (var f in di.GetFiles()) d[f.Name] = f.Length;
            return d;
        }

        class Copying { public string From, To; public long Size, Old; public SnapImage Image; }

        /// <summary>Build check only: stands in for the free space of the drive.</summary>
        internal static Func<string, long> TestFree;
        /// <summary>Free bytes where a backup goes, or -1 when Windows can't say (a network folder).</summary>
        static long FreeOn(string dir)
        {
            if (TestFree != null) return TestFree(dir);
            try { string r = Path.GetPathRoot(Path.GetFullPath(dir)); return r.StartsWith(@"\\") ? -1 : new DriveInfo(r).AvailableFreeSpace; } catch { return -1; }
        }
        /// <summary>What a backup leaves free: 3 GB on the Windows drive (a full one slows or stops the PC), 100 MB elsewhere.</summary>
        static long Spare(string dir) { return SameDrive(dir, Environment.SystemDirectory) ? 3L << 30 : 100L << 20; }

        /// <summary>Both folders are on the same drive letter: a backup there is lost together with the drive.</summary>
        public static bool SameDrive(string a, string b)
        {
            try { string ra = Path.GetPathRoot(Path.GetFullPath(a)), rb = Path.GetPathRoot(Path.GetFullPath(b)); return ra != "" && !ra.StartsWith(@"\\") && string.Equals(ra, rb, StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }

        /// <summary>For the warning line: scheduled backups are on, but none was finished for over a week (or the first one keeps failing). Null when fine.</summary>
        public static string Late(Settings S, DateTime now)
        {
            if (S == null || S.BackupEvery <= 0) return null;
            var places = Places(S); if (places.Count == 0) return null;
            DateTime best = DateTime.MinValue, d;
            foreach (var i in places) if (Store.TryDateTime(LastOf(S, i), out d) && d > best) best = d;
            if (best == DateTime.MinValue && !places.Any(i => NoteOf(S, i).StartsWith("Failed"))) return null;      // just switched on
            if ((now - best).TotalDays < Math.Max(7, S.BackupEvery + 3)) return null;
            return "No backup " + (best == DateTime.MinValue ? "was finished yet" : "since " + best.ToString("d MMM")) + ". See Settings → Backup.";
        }

        /// <summary>Copies under another name first, so a copy cut short never spoils the file that is already there.</summary>
        static void CopySafe(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            try { File.Copy(from, to + ".part", true); }
            catch { try { File.Delete(to + ".part"); } catch { } throw; }          // half a file only takes up space
            if (File.Exists(to)) File.Delete(to);
            File.Move(to + ".part", to);
        }

        /// <summary>True when every patient, X-ray and photo in the old backup is in the new one too.</summary>
        public static bool Covers(Snapshot now, Snapshot old)
        {
            var p = new HashSet<string>(now.Patients.Select(x => x.Id));
            var im = new HashSet<string>(now.Images.Where(i => i.X != null).Select(i => i.X.Id));
            Func<Snapshot, IEnumerable<string>> photos = s => (s.Photos ?? new Dictionary<string, List<Photo>>()).SelectMany(k => k.Value.Select(f => k.Key + "|" + f.File));
            var ph = new HashSet<string>(photos(now));
            return old.Patients.All(x => p.Contains(x.Id)) && old.Images.Where(i => i.X != null).All(i => im.Contains(i.X.Id)) && photos(old).All(ph.Contains);
        }

        public static bool CheckDue(Settings S)
        {
            if (S == null || S.BackupEvery <= 0 || Places(S).Count == 0) return false;
            if (!Places(S).Any(i => LastOf(S, i) != "")) return false;      // nothing backed up yet
            DateTime last;
            return !Store.TryDateTime(S.BackupCheckLast, out last) || (DateTime.Now - last).TotalDays >= 7;
        }

        /// <summary>Checks that each backup that can be reached opens: its newest list of patients reads, every X-ray file
        /// in it is there with its full size, and a sample of up to 25 X-rays (the newest first, then some at random) opens as a picture.
        /// Changes nothing. Returns one line per place.</summary>
        public static string Check()
        {
            var S = Settings.Current; if (S == null) return "";
            if (Interlocked.Exchange(ref running, 1) == 1) return "A backup is running; the check waits for it.";
            var lines = new List<string>(); bool bad = false;
            try
            {
                foreach (var i in Places(S))
                {
                    string dir = DirOf(S, i);
                    if (!DriveThere(dir)) { lines.Add(PlaceNames[i] + ": not checked (can't be reached now)."); continue; }
                    Say("Checking the backup on " + PlaceNames[i] + "…");
                    string line; bool ok = CheckOne(dir, out line);
                    lines.Add(PlaceNames[i] + ": " + line);
                    if (!ok) bad = true;
                }
                if (lines.Count == 0) return "No backup place chosen.";
                S.BackupCheckLast = Store.Now(); S.BackupCheckNote = string.Join(" ", lines); S.BackupCheckBad = bad; S.Save();
                Log.Write("Backup check: " + S.BackupCheckNote);
                Say(bad ? "Check found a problem." : "Checked: the backups open.");
                return string.Join("\n", lines);
            }
            catch (Exception ex) { Log.Write("Backup check failed", ex); return "The check failed: " + ex.Message; }
            finally { Interlocked.Exchange(ref running, 0); var c = Changed; if (c != null) try { c(); } catch { } }
        }

        public static Task<string> CheckNow() { return Task.Run(() => Check()); }

        static bool CheckOne(string dir, out string line)
        {
            var snaps = Snapshots(dir);
            if (snaps.Count == 0) { line = "no backup there yet."; return false; }
            Snapshot snap;
            try { snap = Read(snaps[0]); }
            catch (Exception ex) { line = "the newest backup list can't be read (" + ex.Message + ")."; return false; }
            string root = RootOf(snaps[0]);
            int missing = 0, broken = 0, opened = 0;
            var present = new List<SnapImage>();
            foreach (var im in snap.Images)
            {
                try
                {
                    var f = new FileInfo(Path.Combine(root, im.File ?? ""));
                    if (!f.Exists || f.Length == 0) { missing++; continue; }
                    present.Add(im);
                }
                catch { missing++; }
            }
            var rnd = new Random();
            var sample = present.OrderByDescending(i => i.X != null ? i.X.Taken ?? "" : "").Take(10)
                .Concat(present.OrderBy(_ => rnd.Next()).Take(15)).Distinct().Take(25).ToList();
            foreach (var im in sample)
            {
                string path = Path.Combine(root, im.File);
                try
                {
                    if (!ImageLoader.Supported(path)) continue;
                    var g = ImageLoader.Load(path);
                    if (g == null || g.W < 8 || g.H < 8) broken++; else opened++;
                }
                catch (Exception ex) { broken++; Log.Write("Backup check: " + path + " doesn't open", ex); }
            }
            DateTime made; string when = Store.TryDateTime(snap.Made, out made) ? made.ToString("d MMM") : snap.Made;
            line = "backup of " + when + ", " + snap.Patients.Count + " patients and " + snap.Images.Count + " X-rays";
            if (missing == 0 && broken == 0) { line += ": all files there, " + opened + " opened fine."; return true; }
            line += ": " + (missing > 0 ? missing + " file(s) missing" : "") + (missing > 0 && broken > 0 ? ", " : "") + (broken > 0 ? broken + " of " + sample.Count + " checked don't open" : "") + "." + (missing > 0 ? " Back up now copies the missing ones again." : "") + (broken > 0 ? " The drive may be failing: use another one." : "");
            return false;
        }

        /// <summary>Where an X-ray goes in the backup. A loose KP file's id ("kpf:12/name.jpg") is not a file name, so it is made safe.</summary>
        internal static string FileFor(XImage x, string pid) { return Path.Combine("files", Safe(pid == "" ? "inbox" : pid), Safe(x.Id) + Path.GetExtension(x.File ?? "").ToLowerInvariant()); }
        static string Safe(string s) { foreach (var c in Path.GetInvalidFileNameChars()) s = (s ?? "").Replace(c, '_'); return s; }

        public static List<string> Snapshots(string dir)
        {
            var d = Path.Combine(Root(dir), "snapshots");
            try { return Directory.Exists(d) ? Directory.GetFiles(d, "backup-*.json").OrderByDescending(f => f).ToList() : new List<string>(); } catch { return new List<string>(); }
        }

        public static Snapshot Read(string file) { return Js().Deserialize<Snapshot>(File.ReadAllText(file)); }

        /// <summary>The backup folder that holds this snapshot file (…\Elhattab X-Ray USB backup).</summary>
        public static string RootOf(string snapshotFile) { return Path.GetDirectoryName(Path.GetDirectoryName(snapshotFile)); }

        /// <summary>Brings one patient back from a backup: finds them here (same record, or same name and phone),
        /// puts them back if removed, adds them if missing, then adds the X-rays and photos this PC doesn't have.
        /// Nothing here is overwritten or deleted.</summary>
        public static string RestorePatient(Snapshot snap, string root, Patient bp, Func<List<Patient>> here)
        {
            var all = here();
            Patient p = all.FirstOrDefault(x => x.Id == bp.Id && Same(x, bp, true));
            if (p == null) p = all.FirstOrDefault(x => Same(x, bp, false));
            bool made = false, back = false;
            if (p == null)
            {
                p = bp.Copy(); p.Removed = false;
                if (!(Store.Lib != null && Store.Lib.IsKp)) { if (all.Any(x => x.Code == p.Code) || string.IsNullOrEmpty(p.Code)) p.Code = Store.NewCode(); }
                else p.Code = "";
                p.Id = Store.Lib != null && Store.Lib.IsKp ? null : p.Id;
                if (all.Any(x => x.Id == p.Id)) p.Id = Guid.NewGuid().ToString("N");
                Store.Lib.SavePatient(p);
                made = true;
            }
            else if (p.Removed) { Store.Lib.SetPatientRemoved(p.Id, false); RecycleBin.Forget(p.Id); back = true; }

            var have = Store.ImagesOf(p.Id, true);
            int added = 0, missing = 0;
            foreach (var si in snap.Images.Where(i => i.X != null && i.X.PatientId == bp.Id))
            {
                var x = si.X;
                if (have.Any(h => h.Id == x.Id || (h.Taken == x.Taken && (h.Teeth ?? "") == (x.Teeth ?? "")))) continue;
                var src = Path.Combine(root, si.File ?? "");
                if (!File.Exists(src)) { missing++; continue; }
                DateTime taken; if (!Store.TryDateTime(x.Taken, out taken)) taken = DateTime.Now;
                Store.Lib.AddImage(src, p.Id, taken, n =>
                {
                    n.Teeth = x.Teeth; n.Rotation = x.Rotation; n.FlipH = x.FlipH; n.Brightness = x.Brightness; n.Contrast = x.Contrast;
                    n.Gamma = x.Gamma; n.Invert = x.Invert; n.Sharpen = x.Sharpen; n.Note = x.Note; n.Hidden = x.Hidden; n.MmPerPixel = x.MmPerPixel;
                    n.Style = x.Style; n.Filter = x.Filter; n.LowDose = x.LowDose; n.Marks = (x.Marks ?? new List<Mark>()).ToList();
                });
                added++;
            }
            int ph = 0;
            List<Photo> photos;
            if (snap.Photos != null && snap.Photos.TryGetValue(bp.Id, out photos)) ph = Photos.Restore(p.Id, Path.Combine(root, "photos", Safe(bp.Id)), photos);
            string r = bp.Name + ": " + (made ? "added back" : back ? "taken out of the recycle bin" : "already here") + ", " + added + " X-rays brought back" + (ph > 0 ? ", " + ph + " photos" : "");
            if (missing > 0) r += " (" + missing + " X-ray files missing on the drive)";
            return r;
        }

        /// <summary>The same person in a backup's list (same record, or same name and phone), or null.</summary>
        internal static Patient MatchIn(Snapshot s, Patient p) { return s.Patients.FirstOrDefault(x => x.Id == p.Id && Same(p, x, true)) ?? s.Patients.FirstOrDefault(x => !x.Removed && Same(p, x, false)); }

        static bool Same(Patient a, Patient b, bool byId)
        {
            if (byId) return Store.Norm(a.Name).Replace(" ", "") == Store.Norm(b.Name).Replace(" ", "") || (a.Code == b.Code && !string.IsNullOrEmpty(a.Code));
            if (Store.Norm(a.Name).Replace(" ", "") != Store.Norm(b.Name).Replace(" ", "")) return false;
            var pa = new[] { a.Phone1, a.Phone2 }.Select(Store.Digits).Where(d => d.Length >= 7);
            var pb = new[] { b.Phone1, b.Phone2 }.Select(Store.Digits).Where(d => d.Length >= 7).ToList();
            return !pa.Any() || !pb.Any() || pa.Any(pb.Contains);
        }

        /// <summary>X-rays that were in the Inbox at the backup and aren't here any more.</summary>
        public static int RestoreInbox(Snapshot snap, string root)
        {
            var have = Store.ImagesOf("", true);
            int n = 0;
            foreach (var si in snap.Images.Where(i => i.X != null && i.X.PatientId == ""))
            {
                var x = si.X;
                if (have.Any(h => h.Id == x.Id || h.Taken == x.Taken) || Store.GetImage(x.Id) != null) continue;
                var src = Path.Combine(root, si.File ?? ""); if (!File.Exists(src)) continue;
                DateTime taken; if (!Store.TryDateTime(x.Taken, out taken)) taken = DateTime.Now;
                Store.Lib.AddImage(src, "", taken, k => { k.Teeth = x.Teeth; k.Rotation = x.Rotation; k.FlipH = x.FlipH; k.Note = x.Note; });
                n++;
            }
            return n;
        }
    }

    /// <summary>Restore from a USB backup: pick a backup, then one patient or the whole clinic.</summary>
    public class RestoreForm : Form
    {
        readonly ComboBox which = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
        readonly TextBox search = new TextBox { Width = 300 };
        readonly ListView lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true, BorderStyle = BorderStyle.None };
        readonly Label info = new Label { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(0, 6, 0, 0) };
        UsbBackup.Snapshot snap; string root;
        List<string> files; readonly bool viewOnly; bool newest;

        /// <summary>viewOnly: only to look (a PC outside the clinic): the buttons that bring patients back are left out.</summary>
        public RestoreForm(string dir, bool viewOnly = false)
        {
            this.viewOnly = viewOnly;
            Text = viewOnly ? "The clinic's X-rays" : "Restore from a backup"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(820, 600); MinimumSize = new Size(640, 440); Padding = new Padding(14);
            files = UsbBackup.Snapshots(dir);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 84, WrapContents = true };
            top.Controls.Add(new Label { Text = "Backup", AutoSize = true, Margin = new Padding(0, 8, 8, 0) });
            foreach (var f in files) which.Items.Add(Nice(f));
            which.SelectedIndexChanged += (s, e) => Load_(files[which.SelectedIndex]);
            top.Controls.Add(which);
            top.Controls.Add(Theme.Btn("Other backup file…", (s, e) => Browse()));
            top.SetFlowBreak(top.Controls[top.Controls.Count - 1], true);
            top.Controls.Add(new Label { Text = "Find", AutoSize = true, Margin = new Padding(0, 8, 22, 0) });
            search.TextChanged += (s, e) => Fill();
            top.Controls.Add(search);
            lv.Columns.Add("Patient", 260); lv.Columns.Add("Phone", 140); lv.Columns.Add("X-rays", 70); lv.Columns.Add(viewOnly ? "Newest X-ray" : "In the backup as", 200);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
            bar.Controls.Add(Theme.Btn("Close", (s, e) => Close(), 100));
            if (!viewOnly)
            {
                bar.Controls.Add(Theme.Btn("Bring back the whole clinic", (s, e) => Restore(true)));
                bar.Controls.Add(Theme.Btn("Bring back this patient", (s, e) => Restore(false), 0, true));
            }
            bar.Controls.Add(Theme.Btn("See X-rays", (s, e) => See(), 0, viewOnly));
            lv.DoubleClick += (s, e) => See();
            Controls.Add(lv); Controls.Add(info); Controls.Add(top); Controls.Add(bar);
            Theme.Apply(this);
            lv.BackColor = Theme.Field; lv.ForeColor = Theme.Text; info.ForeColor = Theme.Dim;
            info.Text = viewOnly ? "Double-click a patient to see the X-rays." : "Nothing here is overwritten or deleted: a restore only adds back patients and X-rays this PC doesn't have, and takes patients out of the recycle bin.";
            KeyPreview = true; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            if (viewOnly)
            {
                Action come = () => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => Newer(dir))); } catch { } };
                ICloudGet.Changed += come; Disposed += (s, e) => ICloudGet.Changed -= come;
            }
            Shown += (s, e) => { if (files.Count > 0) which.SelectedIndex = 0; else { info.Text = "No backup found on " + dir + ". Choose \"Other backup file…\" to pick one."; } };
        }

        /// <summary>A newer list came from iCloud while the window is open: shown at once, unless an older list was chosen.</summary>
        void Newer(string dir)
        {
            var now = UsbBackup.Snapshots(dir);
            if (now.Count == 0 || (files.Count > 0 && now[0] == files[0])) return;
            bool first = which.SelectedIndex <= 0; string was = first ? null : files[which.SelectedIndex];
            files = now; which.Items.Clear(); foreach (var f in files) which.Items.Add(Nice(f));
            if (first) which.SelectedIndex = 0; else { int k = files.IndexOf(was); if (k >= 0) which.SelectedIndex = k; }
        }

        void See()
        {
            if (snap == null || lv.SelectedItems.Count == 0) { MessageBox.Show(this, "Choose a patient in the list first.", Text); return; }
            using (var f = new BackupView(snap, root, (Patient)lv.SelectedItems[0].Tag, newest && ClinicEdits.CanSend)) f.ShowDialog(this);
        }

        static string Nice(string f)
        {
            var n = Path.GetFileNameWithoutExtension(f).Replace("backup-", "");
            DateTime d;
            return DateTime.TryParseExact(n, "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) ? d.ToString("dddd d MMMM yyyy, HH:mm") : n;
        }

        void Browse()
        {
            using (var d = new OpenFileDialog { Title = "Choose a backup list (in the \"snapshots\" folder of the backup)", Filter = "Elhattab X-Ray backup|backup-*.json|All files|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) Load_(d.FileName);
        }

        void Load_(string file)
        {
            try { Cursor = Cursors.WaitCursor; snap = UsbBackup.Read(file); root = UsbBackup.RootOf(file); newest = viewOnly && files.Count > 0 && file == files[0]; if (newest) ClinicEdits.Overlay(snap); Fill(); info.Text = "Backup from " + Nice(file) + " on " + (snap.Pc ?? "a PC") + ": " + snap.Patients.Count + " patients, " + snap.Images.Count + " X-rays."; }
            catch (Exception ex) { Log.Write("Backup unreadable", ex); MessageBox.Show(this, "This backup can't be read: " + ex.Message, "Restore"); }
            finally { Cursor = Cursors.Default; }
        }

        void Fill()
        {
            lv.BeginUpdate(); lv.Items.Clear();
            if (snap != null)
            {
                var q = Store.Norm(search.Text ?? "").Trim(); var qd = Store.Digits(search.Text);
                var qForms = KeyboardSwap.WordForms(search.Text ?? "");
                var counts = snap.Images.Where(i => i.X != null && !(viewOnly && i.X.Hidden)).GroupBy(i => i.X.PatientId).ToDictionary(g => g.Key ?? "", g => g.Count());
                var last = snap.Images.Where(i => i.X != null && !i.X.Hidden).GroupBy(i => i.X.PatientId ?? "").ToDictionary(g => g.Key, g => g.Max(i => i.X.TakenAt));
                Func<Patient, DateTime> newest = p => { DateTime d; return last.TryGetValue(p.Id, out d) ? d : DateTime.MinValue; };
                foreach (var p in viewOnly ? snap.Patients.Where(p => !p.Removed).OrderByDescending(newest).ThenBy(p => p.Name) : snap.Patients.OrderBy(p => p.Name))
                {
                    if (q != "" && !Store.Norm(p.Name).Contains(q) && !KeyboardSwap.NameHas(Store.Norm(p.Name), qForms) && !(qd.Length >= 3 && (Store.Digits(p.Phone1).Contains(qd) || Store.Digits(p.Phone2).Contains(qd)))) continue;
                    int c; counts.TryGetValue(p.Id, out c);
                    lv.Items.Add(new ListViewItem(new[] { p.Name, p.Phone1 ?? "", c.ToString(), viewOnly ? (newest(p) == DateTime.MinValue ? "" : newest(p).ToString("d MMM yyyy, HH:mm")) : p.Removed ? "Removed at the time" : "In the list" }) { Tag = p });
                    if (lv.Items.Count >= 2000) break;
                }
            }
            lv.EndUpdate();
        }

        void Restore(bool all)
        {
            if (snap == null) return;
            var list = all ? snap.Patients.Where(p => !p.Removed).ToList() : lv.SelectedItems.Cast<ListViewItem>().Select(i => (Patient)i.Tag).ToList();
            if (list.Count == 0) { MessageBox.Show(this, "Choose a patient in the list first.", "Restore"); return; }
            if (all && MessageBox.Show(this, "Bring back the whole clinic from this backup?\n\n" + list.Count + " patients are checked. Only what this PC is missing is added: nothing is overwritten or deleted.", "Restore", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            Cursor = Cursors.WaitCursor; Enabled = false;
            var lines = new List<string>(); int fails = 0;
            List<Patient> here = null;
            Func<List<Patient>> herePatients = () =>
            {
                if (here == null) { here = Store.Patients; try { foreach (var r in Store.RemovedPatients()) { r.Removed = true; here.Add(r); } } catch { } }
                return here;
            };
            foreach (var p in list)
            {
                try { lines.Add(UsbBackup.RestorePatient(snap, root, p, herePatients)); here = null; }
                catch (Exception ex) { fails++; Log.Write("Restore of " + p.Id + " failed", ex); lines.Add(p.Name + ": couldn't be brought back (" + ex.Message + ")"); }
                Application.DoEvents();
            }
            int inbox = 0;
            if (all) try { inbox = UsbBackup.RestoreInbox(snap, root); } catch (Exception ex) { Log.Write("Restore of the Inbox failed", ex); }
            Store.RaiseChanged();
            Enabled = true; Cursor = Cursors.Default;
            Log.Write("Restore from " + root + ": " + string.Join(" | ", lines.Take(50)));
            string msg = all ? list.Count + " patients checked" + (fails > 0 ? ", " + fails + " with problems" : "") + (inbox > 0 ? ", " + inbox + " Inbox X-rays brought back" : "") + ".\n\n" + string.Join("\n", lines.Where(l => !l.Contains("already here, 0 X-rays")).Take(15))
                             : string.Join("\n", lines);
            MessageBox.Show(this, msg.Trim(), "Restore");
        }
    }
}
