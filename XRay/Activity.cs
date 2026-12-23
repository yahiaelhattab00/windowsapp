using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Activity log (2.95): counts what is used on this PC and what goes wrong, one day at a time, so the doctor's
    /// Claude can read it and suggest fixes and updates. Kept in activity.json beside the settings (the last 10 days) and
    /// sent about once an hour to the clinic app (app.elhattab.online/_act/pc), which keeps it in its own small Cloudflare
    /// database (elhattab-activity). Only counts, timings, the version, this PC's name and error messages with digits,
    /// quotes, e-mails and file paths masked: never patient names, phone numbers, money or X-rays.
    /// Every error written to log.txt with its exception is counted here too (Log.Write). Settings → About → "Activity log"
    /// turns it off on this PC; the doctor's switch in the clinic app turns it off for every PC.</summary>
    public static class Activity
    {
        public static string App = "xray";
        const string Endpoint = "https://app.elhattab.online/_act/pc";
        const int MaxKeys = 200, MaxErrs = 40, KeepDays = 10;
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };

        public class Err { public string W { get; set; } public string M { get; set; } public int N { get; set; } public string First { get; set; } public string Last { get; set; } }
        public class Day
        {
            public string D { get; set; }
            public string Ver { get; set; }
            public Dictionary<string, long> N { get; set; }
            public List<Err> E { get; set; }
            public bool Done { get; set; }        // sent after the day ended: nothing more to send
            public bool Changed { get; set; }     // something new since the last send
            public Day() { N = new Dictionary<string, long>(); E = new List<Err>(); }
        }
        class Book { public List<Day> Days { get; set; } public bool ClinicOff { get; set; } public Book() { Days = new List<Day>(); } }

        static Book book;
        static readonly object L = new object();
        static System.Threading.Timer timer;
        static bool dirty;
        static int sending;
        static DateTime sendAt = DateTime.MaxValue;
        public static string Status = "";
        static string FilePath { get { return Path.Combine(Settings.Dir, "activity.json"); } }
        static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

        /// <summary>Off when this PC's setting is off (or the clinic app said the doctor turned it off).</summary>
        public static bool On
        {
            get
            {
                var S = Settings.Current;
                if (S != null && S.ActivityOff) return false;
                lock (L) return book == null || !book.ClinicOff;
            }
        }

        static Book B()
        {
            if (book != null) return book;
            try { if (File.Exists(FilePath)) book = Js().Deserialize<Book>(File.ReadAllText(FilePath)); } catch { }
            if (book == null) book = new Book();
            if (book.Days == null) book.Days = new List<Day>();
            foreach (var d in book.Days) { if (d.N == null) d.N = new Dictionary<string, long>(); if (d.E == null) d.E = new List<Err>(); }
            return book;
        }
        static Day Today()
        {
            var b = B(); string d = DateTime.Now.ToString("yyyy-MM-dd");
            var t = b.Days.FirstOrDefault(x => x.D == d);
            if (t == null) { t = new Day { D = d }; b.Days.Add(t); while (b.Days.Count > KeepDays) b.Days.RemoveAt(0); }
            t.Ver = Updater.CurrentText;
            return t;
        }

        static string Key(string s)
        {
            s = Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9._-]+", "_").Trim('_');
            return s.Length > 48 ? s.Substring(0, 48) : s;
        }
        /// <summary>What an error says, with nothing that could be about a patient.</summary>
        public static string Clean(string s)
        {
            s = s ?? "";
            s = Regex.Replace(s, @"SQLite Error \d+: '(.*?)'\.?(?=\s|$)", "SQLite error: $1");      // the database's own words, not data
            s = Regex.Replace(s, @"\S+@\S+", "@");
            s = Regex.Replace(s, @"https?://\S+", "<url>");
            s = Regex.Replace(s, @"[A-Za-z]:\\[^\s""']*|\\\\[^\s""']+", "<path>");
            s = Regex.Replace(s, "([\"'«“‘])[^\"'»”’]{0,120}([\"'»”’])", "\"…\"");
            s = Regex.Replace(s, @"[0-9\u0660-\u0669]", "#");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length > 180 ? s.Substring(0, 180) : s;
        }

        /// <summary>Count something used (n times).</summary>
        public static void Use(string what, long n = 1)
        {
            try
            {
                if (!On) return;
                string k = Key(what); if (k == "") return;
                lock (L)
                {
                    var t = Today();
                    if (!t.N.ContainsKey(k)) { if (t.N.Count >= MaxKeys) return; t.N[k] = 0; }
                    t.N[k] += n; t.Changed = true; dirty = true;
                }
            }
            catch { }
        }
        /// <summary>Keep the largest value seen today (for example the slowest start, in ms).</summary>
        public static void Max(string what, long v)
        {
            try
            {
                if (!On) return;
                string k = "max." + Key(what);
                lock (L)
                {
                    var t = Today(); long old;
                    if (t.N.TryGetValue(k, out old) && old >= v) return;
                    if (!t.N.ContainsKey(k) && t.N.Count >= MaxKeys) return;
                    t.N[k] = v; t.Changed = true; dirty = true;
                }
            }
            catch { }
        }
        /// <summary>Time something: counts it, adds its ms, and counts it as slow when over slowMs.</summary>
        public static void Took(string what, long ms, long slowMs = 3000)
        {
            Use(what); Use("ms." + what, ms); Max("ms." + what, ms);
            if (ms > slowMs) Use("slow." + what);
        }
        /// <summary>Something went wrong (called by Log.Write for every logged exception).</summary>
        public static void Error(string where, Exception ex)
        {
            if (ex == null) { Error(where, ""); return; }
            var i = ex; while (i.InnerException != null) i = i.InnerException;
            Error(where, ex.GetType().Name + ": " + ex.Message + (i != ex ? " < " + i.GetType().Name + ": " + i.Message : ""), At(i));
        }
        /// <summary>Where in the program it went wrong: up to three method names of ours from the stack (names only, no values).</summary>
        static string At(Exception ex)
        {
            try
            {
                var all = Regex.Matches(ex.StackTrace ?? "", @"^\s*at ([^\s(]+)", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value).ToList();
                var ours = all.Where(x => x.StartsWith("Elhattab") || x.StartsWith("KPSensorHelper")).ToList();
                var s = string.Join(" < ", (ours.Count > 0 ? ours : all).Take(3).Select(x => x.Substring(x.IndexOf('.') + 1)));
                return s == "" ? "" : " @ " + (s.Length > 110 ? s.Substring(0, 110) : s);
            }
            catch { return ""; }
        }
        public static void Error(string where, string msg, string at = "")
        {
            try
            {
                if (!On) return;
                string w = Key(Clean(where)), m = Clean(msg) + at; if (w == "") w = "?"; if (m == "") m = "?";
                string now = DateTime.Now.ToString("s");
                lock (L)
                {
                    var t = Today(); long n;
                    t.N.TryGetValue("err", out n); t.N["err"] = n + 1; t.Changed = true; dirty = true;
                    var e = t.E.FirstOrDefault(x => x.W == w && x.M == m);
                    if (e != null) { e.N++; e.Last = now; return; }
                    if (t.E.Count < MaxErrs) t.E.Add(new Err { W = w, M = m, N = 1, First = now, Last = now });
                }
            }
            catch { }
        }
        /// <summary>A crash: counted and saved straight away (the app may be about to close), and sent within minutes if it stays open.</summary>
        public static void Crash(string where, Exception ex) { Use("crash"); Error("crash." + where, ex); Save(); sendAt = DateTime.Now; }

        /// <summary>Starts the clock: saves every 5 minutes when something changed, sends a few minutes after start, then about hourly.</summary>
        public static void Start()
        {
            if (timer != null) return;
            sendAt = DateTime.Now.AddMinutes(4);
            Use("app.start");
            Use("os." + (Environment.Is64BitOperatingSystem ? "64" : "32") + "." + Environment.OSVersion.Version.Major + "_" + Environment.OSVersion.Version.Build);
            Max("cores", Environment.ProcessorCount);
            timer = new System.Threading.Timer(_ =>
            {
                try
                {
                    if (dirty) Save();
                    if (DateTime.Now >= sendAt) { sendAt = DateTime.Now.AddMinutes(60); SendNow(); }
                }
                catch { }
            }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
            try { Application.ApplicationExit += (s, e) => Save(); } catch { }
        }

        static readonly HashSet<Form> seenForms = new HashSet<Form>();
        /// <summary>Counts each window (form) the first time it opens; called from a timer on the window thread.</summary>
        public static void WatchWindows()
        {
            try
            {
                if (!On) return;
                seenForms.RemoveWhere(f => f.IsDisposed);
                foreach (Form f in Application.OpenForms.Cast<Form>().ToList())
                    if (seenForms.Add(f)) Use("window." + f.GetType().Name);
            }
            catch { }
        }

        public static void Save()
        {
            lock (L)
            {
                try { if (book == null) return; Directory.CreateDirectory(Settings.Dir); Store.WriteAtomic(FilePath, Js().Serialize(book)); dirty = false; }
                catch { }
            }
        }

        /// <summary>Sends each day that changed (today, and earlier days not yet sent whole) to the clinic app.</summary>
        public static void SendNow()
        {
            var S = Settings.Current;
            if (S != null && S.ActivityOff) return;
            if (Interlocked.Exchange(ref sending, 1) == 1) return;
            try
            {
                List<Day> todo;
                string today = DateTime.Now.ToString("yyyy-MM-dd");
                lock (L) todo = B().Days.Where(d => !d.Done && (d.Changed || d.D != today)).ToList();
                foreach (var d in todo)
                {
                    string json;
                    lock (L)
                    {
                        json = Js().Serialize(new Dictionary<string, object> {
                            { "app", App }, { "pc", Environment.MachineName }, { "day", d.D }, { "ver", d.Ver ?? Updater.CurrentText },
                            { "n", d.N }, { "e", d.E.Select(e => new Dictionary<string, object> { { "w", e.W }, { "m", e.M }, { "n", e.N }, { "first", e.First }, { "last", e.Last } }).ToList() } });
                        d.Changed = false;
                    }
                    Dictionary<string, object> r;
                    using (var content = new StringContent(json, Encoding.UTF8, "application/json"))
                    {
                        var res = http.PostAsync(Endpoint, content).GetAwaiter().GetResult();
                        if (!res.IsSuccessStatusCode) { lock (L) d.Changed = true; Status = "Not sent: the clinic app answered " + (int)res.StatusCode; break; }
                        r = Js().Deserialize<Dictionary<string, object>>(res.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                    }
                    object off; bool clinicOff = r != null && r.TryGetValue("off", out off) && off is bool && (bool)off;
                    object later; bool wait = r != null && r.TryGetValue("later", out later) && later is bool && (bool)later;
                    lock (L)
                    {
                        B().ClinicOff = clinicOff;
                        if (wait) d.Changed = true;
                        else if (d.D != today) d.Done = true;
                    }
                    Status = clinicOff ? "Off in the clinic app" : "Sent " + DateTime.Now.ToString("HH:mm");
                    if (clinicOff) break;
                }
                Save();
            }
            catch (Exception ex) { Status = "Not sent: " + ex.Message; Log.Write("Activity log not sent: " + ex.Message); }   // no exception passed: would count itself
            finally { Interlocked.Exchange(ref sending, 0); }
        }

        /// <summary>Self-test: counting, masking, the day file and the shape of what is sent (no network).</summary>
        public static int SelfTest(string dir)
        {
            var rep = new StringBuilder(); int bad = 0;
            Action<bool, string> ok = (c, n) => { rep.AppendLine((c ? "ok   " : "FAIL ") + n); if (!c) bad++; };
            try
            {
                Directory.CreateDirectory(dir);
                ok(Clean("No patient \"Ahmed Ali\" 01012345678 at C:\\KP\\patients\\Ahmed\\1.jpg mail a@b.com") == "No patient \"…\" ########### at <path> mail @", "error text masked");
                book = new Book();
                Use("Open patient"); Use("open patient"); Took("start", 5000); Error("Clinic sync failed", new Exception("Answered 503 for \"Mona\""));
                Error("Clinic sync failed", new Exception("Answered 504 for \"Sara\""));
                var t = Today();
                ok(t.N["open_patient"] == 2, "uses counted under one key");
                ok(t.N["slow.start"] == 1 && t.N["max.ms.start"] == 5000, "slow and max kept");
                ok(t.E.Count == 1 && t.E[0].N == 2 && t.E[0].M == "Exception: Answered ### for \"…\"", "same error counted once, masked");
                try { throw new InvalidOperationException("SQLite Error 5: 'database is locked'."); }
                catch (Exception ex) { Error("USB backup: files\\kpf_152122211_de", ex); }
                ok(t.E.Count == 2 && t.E[1].M == "InvalidOperationException: SQLite error: database is locked @ Activity.SelfTest" && !t.E[1].W.Contains("152"), "error says where in the program: " + t.E[1].W + " | " + t.E[1].M);
                for (int i = 0; i < 300; i++) Use("k" + i);
                ok(t.N.Count <= MaxKeys, "keys capped");
                var js = Js().Serialize(book); var back = Js().Deserialize<Book>(js);
                ok(back.Days.Count == 1 && back.Days[0].N["open_patient"] == 2, "day file reads back");
            }
            catch (Exception ex) { ok(false, "exception " + ex); }
            finally { book = null; }
            try { File.WriteAllText(Path.Combine(dir, "report.txt"), rep.ToString()); } catch { }
            Console.WriteLine(rep.ToString());
            return bad == 0 ? 0 : 1;
        }
    }
}
