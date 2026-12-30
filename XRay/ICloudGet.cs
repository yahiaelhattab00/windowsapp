using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ElhattabXRay
{
    /// <summary>A PC outside the clinic: brings the clinic's X-rays down from iCloud by itself (iCloud keeps them online until a file is read),
    /// newest first, and keeps the clinic's newest list of patients ready for the Clinic button and the patient page.
    /// It only reads: nothing in iCloud and nothing in this PC's own library is written. It stays off on the PC that makes the backup.</summary>
    public static class ICloudGet
    {
        static System.Threading.Timer timer; static int running;
        static string listFile = ""; static bool complete;
        static readonly HashSet<string> got = new HashSet<string>(StringComparer.OrdinalIgnoreCase);     // read once already, whatever iCloud says about the file
        public static UsbBackup.Snapshot Snap { get; private set; }
        public static string Root { get; private set; }
        public static string Dir { get; private set; }
        public static string Status = "";
        public static event Action Changed;
        const long Spare = 10L << 30;                 // left free on the drive

        /// <summary>Build check only: stands in for "iCloud keeps this file online".</summary>
        internal static Func<string, bool> TestOnline;

        public static bool Ready { get { return Snap != null; } }
        static void Tell() { var c = Changed; if (c != null) try { c(); } catch { } }

        public static void Start()
        {
            if (timer != null) return;
            timer = new System.Threading.Timer(_ => RunNow(), null, TimeSpan.FromSeconds(40), TimeSpan.FromMinutes(5));
        }

        public static Task RunNow()
        {
            if (Interlocked.Exchange(ref running, 1) == 1) return Task.FromResult(0);
            return Task.Run(() =>
            {
                try
                {
                    Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                    var S = Settings.Current;
                    bool writer = S == null || UsbBackup.Places(S).Any(i => UsbBackup.InICloud(UsbBackup.DirOf(S, i)));
                    string at = writer || S.ICloudGetOff ? null : UsbBackup.ICloudBackup();
                    if (at == null) { if (Snap != null) { Snap = null; listFile = ""; complete = false; Tell(); } return; }
                    Pass(at);
                }
                catch (Exception ex) { Status = "Couldn't read iCloud: " + ex.Message; Log.Write("X-rays from iCloud", ex); Tell(); }
                finally { Thread.CurrentThread.Priority = ThreadPriority.Normal; Interlocked.Exchange(ref running, 0); }
            });
        }

        /// <summary>Reads the newest list, then every X-ray that is still only online.</summary>
        internal static void Pass(string dir)
        {
            string newest = UsbBackup.Snapshots(dir).FirstOrDefault();
            if (newest == null) { Status = "No finished backup in iCloud yet."; Tell(); return; }
            if (newest == listFile && complete) return;
            if (newest != listFile)
            {
                var s = UsbBackup.Read(newest);       // half-synced or offline: throws, and is tried again in 5 minutes with the old list kept
                if (s == null || s.Images == null || s.Patients == null) throw new IOException("the newest list isn't complete yet");
                ClinicEdits.Overlay(s);
                Dir = dir; Root = UsbBackup.RootOf(newest); Snap = s; listFile = newest; complete = false;
                Tell();
            }
            var snap = Snap; string root = Root, list = listFile;
            int here = 0, missing = 0, bad = 0, row = 0, n = 0; string stop = null;
            var all = snap.Images.Where(i => i.X != null && !string.IsNullOrEmpty(i.File)).OrderByDescending(i => i.X.Taken, StringComparer.Ordinal).ToList();
            foreach (var i in all)
            {
                string f = Path.Combine(root, i.File);
                try
                {
                    var fi = new FileInfo(f);
                    if (!fi.Exists) { missing++; continue; }          // iCloud hasn't listed it on this PC yet
                    if (got.Contains(f) || !Online(f)) { here++; continue; }
                    if (stop != null) continue;
                    if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(f))).AvailableFreeSpace - fi.Length < Spare) { stop = "stopped: less than 10 GB would be left on the drive"; continue; }
                    Fetch(f); got.Add(f); here++; row = 0;
                    if (++n % 20 == 0)
                    {
                        Status = "Getting the clinic's X-rays from iCloud… " + here + " of " + all.Count; Tell();
                        var S = Settings.Current;
                        if ((S != null && S.ICloudGetOff) || UsbBackup.Snapshots(dir).FirstOrDefault() != list) { Status = "Starting again with the newer list…"; Tell(); return; }     // the newest X-rays go first
                    }
                }
                catch (Exception ex) { bad++; if (bad == 1) Log.Write("X-ray from iCloud: " + i.File, ex); if (++row >= 5) stop = "iCloud isn't answering, tried again in 5 minutes"; }
            }
            complete = here == all.Count;
            Status = here + " of " + all.Count + " clinic X-rays are on this PC" + (missing > 0 ? ", " + missing + " not in iCloud yet" : "") + (stop != null ? "; " + stop : bad > 0 ? ", " + bad + " couldn't be read" : "") + ". Clinic list of " + When(list) + ".";
            if (n > 0) Log.Write("X-rays from iCloud: " + n + " brought down. " + Status);
            Tell();
        }

        static string When(string file)
        {
            DateTime d; string s = Path.GetFileNameWithoutExtension(file).Replace("backup-", "");
            return DateTime.TryParseExact(s, "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) ? d.ToString("d MMM, HH:mm") : s;
        }

        /// <summary>Only the name is on this PC (Windows: offline, recall on open, recall on data access).</summary>
        static bool Online(string f) { return TestOnline != null ? TestOnline(f) : ((int)File.GetAttributes(f) & (0x1000 | 0x40000 | 0x400000)) != 0; }

        /// <summary>Reading a file to its end makes iCloud download it.</summary>
        static void Fetch(string f)
        {
            var buf = new byte[1 << 20];
            using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) while (s.Read(buf, 0, buf.Length) > 0) { }
        }

        /// <summary>This patient in the clinic's list, or null.</summary>
        public static Patient Find(Patient p) { var s = Snap; return s == null || p == null ? null : UsbBackup.MatchIn(s, p); }

        /// <summary>The clinic's X-rays of that patient which this PC doesn't have. Told apart by file name and time: the two PCs give their own numbers.</summary>
        public static List<UsbBackup.SnapImage> NotHere(Patient inClinic, List<XImage> have)
        {
            var s = Snap; if (s == null || inClinic == null) return new List<UsbBackup.SnapImage>();
            var names = new HashSet<string>(have.Select(h => Path.GetFileName(h.File ?? "")).Where(x => x != ""), StringComparer.OrdinalIgnoreCase);
            var times = new HashSet<string>(have.Select(h => h.Taken ?? ""));
            return s.Images.Where(i => i.X != null && i.X.PatientId == inClinic.Id && !i.X.Hidden && !names.Contains(Path.GetFileName(i.X.File ?? "")) && !times.Contains(i.X.Taken ?? "")).ToList();
        }

        static string NewestTaken(UsbBackup.Snapshot s) { return s.Images.Where(i => i.X != null && !i.X.Hidden).Select(i => i.X.Taken ?? "").DefaultIfEmpty("").Max(StringComparer.Ordinal); }
        static string Max(this IEnumerable<string> a, StringComparer c) { string m = ""; foreach (var x in a) if (c.Compare(x, m) > 0) m = x; return m; }

        /// <summary>X-rays taken at the clinic since the Clinic list was last opened here (the button's number).</summary>
        public static int Unseen(Settings S)
        {
            var s = Snap; if (s == null || S == null) return 0;
            if (string.IsNullOrEmpty(S.ICloudSeen)) { S.ICloudSeen = NewestTaken(s); S.Save(); return 0; }      // first time: everything counts as seen
            return s.Images.Count(i => i.X != null && !i.X.Hidden && string.CompareOrdinal(i.X.Taken ?? "", S.ICloudSeen) > 0);
        }
        public static void Seen(Settings S) { var s = Snap; if (s != null && S != null) { S.ICloudSeen = NewestTaken(s); S.Save(); } }
    }
}
