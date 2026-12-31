using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ElhattabXRay
{
    /// <summary>Keeps the patients in step with the clinic app (app.elhattab.online). The PC is linked once with a code
    /// the doctor makes in the clinic app, so no password is kept here; the clinic app's answer token is stored encrypted
    /// for this PC. Every few minutes, two seconds after a patient's details change here, and as soon as the clinic app says
    /// something changed there (ClinicLive) this PC sends its patients and does
    /// what the clinic app sends back: add a patient, update details, remove or put back. The clinic app decides who is
    /// the same patient; this PC only keeps which of its patients are linked, for the tick on the cards.</summary>
    public static class ClinicSync
    {
        public const string Url = "https://app.elhattab.online/exec";
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        static Timer timer;
        static int running, applying;
        static DateTime nextAt = DateTime.MinValue, soonAt = DateTime.MaxValue, pullAt = DateTime.MaxValue;
        static ClinicLive live;
        // after a failed sync the PC waits 5, 10, 20, 40, then 60 minutes (an edit here no longer cuts the wait short),
        // so a clinic app that is down or over its free daily limit isn't asked again every minute
        static DateTime failUntil = DateTime.MinValue;
        static int fails, quick;
        public static string Status = "";
        /// <summary>The last booking the clinic app refused, in Arabic for the assistants ("" when none).</summary>
        public static string BookNote = "";
        public static event Action Changed;
        static void Say(string s) { Status = s; var c = Changed; if (c != null) try { c(); } catch { } }

        /// <summary>What this PC remembers between syncs.</summary>
        public class State
        {
            public Dictionary<string, string> St = new Dictionary<string, string>();          // X-Ray patient id -> s (linked), m (maybe), n (not in the clinic app)
            public Dictionary<string, string> Pending = new Dictionary<string, string>();     // clinic patient id -> X-Ray id we made for it, until the clinic app confirms
            public Dictionary<string, string> Hash = new Dictionary<string, string>();        // X-Ray id -> "hash|ms": when its details last changed here
            public List<string> AskAdd = new List<string>();                                  // X-Ray ids to add to the clinic app
            public List<string> Merged = new List<string>();                                  // "from|into" merges to tell the clinic app
            public List<string> Unmerged = new List<string>();                                // "from|into" merges undone here
            public List<Dictionary<string, object>> Acks = new List<Dictionary<string, object>>(); // answers to merges the clinic app asked for
            public List<string> DoneQ = new List<string>();                                   // ids of those already done here (never twice)
            public List<Dictionary<string, object>> Appts = new List<Dictionary<string, object>>(); // bookings from the new-patient form, until the clinic app saves them
            public List<string> Ops = new List<string>();                                     // the clinic app's operations list (for the booking chips)
            public List<Dictionary<string, object>> Today = new List<Dictionary<string, object>>(); // today's and tomorrow's bookings in the clinic app's schedule
            // 3.00: changes from the clinic app that KP Dental's database refused (locked by another PC, ...): kept and tried again
            // at every sync, and sent back as if done, so the clinic app doesn't take this PC's older value for a new edit here.
            // X-Ray id -> { field: value to write, field + "~": the value here when it failed, "~r": "1"/"0" removed, "~t": first failure ms }
            public Dictionary<string, Dictionary<string, string>> Owed = new Dictionary<string, Dictionary<string, string>>();
            public int Every = 180;
        }
        static State state;
        static readonly object L = new object();
        static string StatePath { get { return Path.Combine(Settings.Dir, "clinic-sync.json"); } }
        static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        static State St()
        {
            lock (L)
            {
                if (state != null) return state;
                try { if (File.Exists(StatePath)) state = Js().Deserialize<State>(File.ReadAllText(StatePath)); } catch (Exception ex) { Log.Write("Clinic sync state unreadable", ex); }
                if (state == null) state = new State();
                if (state.St == null) state.St = new Dictionary<string, string>();
                if (state.Pending == null) state.Pending = new Dictionary<string, string>();
                if (state.Hash == null) state.Hash = new Dictionary<string, string>();
                if (state.AskAdd == null) state.AskAdd = new List<string>();
                if (state.Merged == null) state.Merged = new List<string>();
                if (state.Unmerged == null) state.Unmerged = new List<string>();
                if (state.Acks == null) state.Acks = new List<Dictionary<string, object>>();
                if (state.DoneQ == null) state.DoneQ = new List<string>();
                if (state.Owed == null) state.Owed = new Dictionary<string, Dictionary<string, string>>();
                if (state.Appts == null) state.Appts = new List<Dictionary<string, object>>();
                if (state.Ops == null) state.Ops = new List<string>();
                if (state.Today == null) state.Today = new List<Dictionary<string, object>>();
                return state;
            }
        }
        static void SaveState() { lock (L) { if (state == null) return; try { Directory.CreateDirectory(Settings.Dir); Store.WriteAtomic(StatePath, Js().Serialize(state)); } catch (Exception ex) { Log.Write("Clinic sync state not saved", ex); } } }

        public static bool Linked { get { var S = Settings.Current; return S != null && Token(S) != ""; } }

        /// <summary>"s" in the clinic app, "m" maybe (the doctor checks it there), "n" not there, null when not linked.</summary>
        public static string StatusOf(string patientId)
        {
            if (string.IsNullOrEmpty(patientId) || !Linked) return null;
            string v; lock (L) return St().St.TryGetValue(patientId, out v) ? v : null;
        }

        /// <summary>Starts the clock: a first sync half a minute after the app opens.</summary>
        public static void Start()
        {
            if (timer != null) return;
            nextAt = DateTime.Now.AddSeconds(30);
            timer = new Timer(_ =>
            {
                try
                {
                    if (!Linked) return;
                    var now = DateTime.Now;
                    // one is running: what changed meanwhile is looked at right after it
                    if (Running) { if (now >= pullAt || now >= soonAt) Kick(2000); return; }
                    if (now >= nextAt) { soonAt = pullAt = DateTime.MaxValue; RunNow(); }
                    else if (now >= pullAt && now >= failUntil) { pullAt = DateTime.MaxValue; RunNow(); }      // the clinic app said something changed there
                    // a minute after a change here: only when a patient's details really changed (not an X-ray's brightness or turn)
                    else if (now >= soonAt && now >= failUntil) { soonAt = DateTime.MaxValue; if (Dirty()) RunNow(); }
                }
                catch (Exception ex) { Log.Write("Clinic sync clock", ex); }
            }, null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
            Store.Changed += () => { if (applying == 0 && soonAt == DateTime.MaxValue) soonAt = DateTime.Now.AddMinutes(1); };
            live = new ClinicLive(Url.Replace("https://", "wss://").Replace("/exec", "/_live"), () => Linked ? Token(Settings.Current) : "", PullSoon, ClinicEdits.Soon);
            live.Start();
        }
        static void Kick(int ms) { var t = timer; if (t != null) try { t.Change(ms, 10000); } catch { } }

        /// <summary>A patient's details were saved or removed here (or KP Dental changed its patients): the clinic app gets it in two seconds.</summary>
        public static void PatientChanged()
        {
            var t = DateTime.Now.AddSeconds(2); if (soonAt > t) { soonAt = t; Kick(2100); }
        }
        /// <summary>Something changed in the clinic app: sync now (a few changes in a row make one sync).</summary>
        static void PullSoon() { var t = DateTime.Now.AddSeconds(1); if (pullAt > t) { pullAt = t; Kick(1100); } }

        public static bool Running { get { return running == 1; } }

        /// <summary>True when something here is waiting for the clinic app: a patient's details changed since the last sync,
        /// or a new patient, a merge or an answer is queued.</summary>
        static bool Dirty()
        {
            try
            {
                var st = St();
                lock (L) if (st.AskAdd.Count > 0 || st.Merged.Count > 0 || st.Unmerged.Count > 0 || st.Acks.Count > 0 || st.Pending.Count > 0 || st.Appts.Count > 0) return true;
                var all = Store.Patients.Select(p => { p.Removed = false; return p; }).Concat(Store.RemovedPatients().Select(p => { p.Removed = true; return p; }))
                    .Where(p => !string.IsNullOrEmpty(p.Id)).GroupBy(p => p.Id).Select(g => g.First()).ToList();
                lock (L)
                {
                    foreach (var p in all)
                    {
                        string old;
                        if (!st.Hash.TryGetValue(p.Id, out old)) return true;
                        int bar = old.IndexOf('|');
                        if (bar <= 0 || old.Substring(0, bar) != HashOf(p)) return true;
                    }
                    if (st.Hash.Count > all.Count) return true;      // a patient was taken away completely
                }
                return false;
            }
            catch { return true; }
        }

        public static Task<string> RunNow()
        {
            if (Interlocked.Exchange(ref running, 1) == 1) return Task.FromResult("A sync is already running.");
            return Task.Run(() =>
            {
                var t0 = DateTime.Now;
                try { var res = Run(); if (res == null) { fails = 0; failUntil = DateTime.MinValue; Activity.Took("sync.clinic", (long)(DateTime.Now - t0).TotalMilliseconds, 20000); } else Activity.Use("sync.clinic_not_done"); return res; }
                catch (Exception ex)
                {
                    Log.Write("Clinic sync failed", ex); Activity.Use("sync.clinic_failed");
                    var S = Settings.Current; if (S != null) { S.ClinicNote = "Failed " + Store.Now() + ": " + ex.Message; S.Save(); }
                    fails = Math.Min(fails + 1, 10);
                    nextAt = failUntil = DateTime.Now.AddMinutes(Math.Min(60, 5 << Math.Min(fails - 1, 4)));
                    Say("Failed: " + ex.Message); return "The sync failed: " + ex.Message;
                }
                finally { Interlocked.Exchange(ref running, 0); }
            });
        }

        // ------------------------------------------------------------------ link / unlink
        /// <summary>Links this PC with the code from the clinic app. Returns null when it worked, or what went wrong.</summary>
        public static string Link(string code)
        {
            code = new string((code ?? "").Where(char.IsDigit).ToArray());
            if (code.Length != 6) return "Type the 6-digit code from the clinic app.";
            // mid: the same PC linking again keeps its place (and its links) in the clinic app's list of X-ray PCs
            var r = Post(new Dictionary<string, object> { { "action", "xr_link" }, { "code", code }, { "pc", Environment.MachineName }, { "mid", MachineId() }, { "hw", Hw() } });
            if (!Ok(r)) return Msg(r, "The clinic app didn't accept the code.");
            var S = Settings.Current;
            SetToken(S, Str(r, "token"));
            lock (L) { state = new State(); SaveState(); }
            S.ClinicNote = "Linked " + Store.Now(); S.Save();
            nextAt = DateTime.Now; Say("Linked");
            return null;
        }

        /// <summary>A stable ID for this Windows PC (a hash of its MachineGuid, never the GUID itself).</summary>
        static string MachineId()
        {
            string g = "";
            try
            {
                using (var b = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
                using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                    g = k == null ? "" : Convert.ToString(k.GetValue("MachineGuid") ?? "");
            }
            catch { }
            if (g == "") g = Environment.MachineName;
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes("elhattab-xray|" + g))).Replace("-", "").Substring(0, 32).ToLowerInvariant();
        }

        /// <summary>This PC's network cards (MAC addresses), BIOS serial, board serial, model and Windows, sent with each sync
        /// so the doctor can tell the X-ray PCs apart (and lock a link to one PC) in the clinic app. Read once per run.</summary>
        static Dictionary<string, object> hw;
        static Dictionary<string, object> Hw()
        {
            if (hw != null) return hw;
            var d = new Dictionary<string, object>();
            try
            {
                var macs = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ethernet
                             || n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211
                             || n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.GigabitEthernet)
                    .Where(n => !Virt(n.Description) && !Virt(n.Name))
                    .OrderBy(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up ? 0 : 1)
                    .ThenBy(n => n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211 ? 1 : 0)
                    .Select(n => n.GetPhysicalAddress().GetAddressBytes())
                    .Where(b => b.Length == 6 && b.Any(x => x != 0))
                    .Select(b => string.Join("-", b.Select(x => x.ToString("X2"))))
                    .Distinct().Take(6).ToArray();
                d["mac"] = macs;
            }
            catch { d["mac"] = new string[0]; }
            d["serial"] = Wmi("Win32_BIOS", "SerialNumber");
            d["board"] = Wmi("Win32_BaseBoard", "SerialNumber");
            d["model"] = (Wmi("Win32_ComputerSystem", "Manufacturer") + " " + Wmi("Win32_ComputerSystem", "Model")).Trim();
            d["win"] = (Wmi("Win32_OperatingSystem", "Caption") + " " + Wmi("Win32_OperatingSystem", "Version")).Trim();
            return hw = d;
        }
        /// <summary>What the clinic app's doctor screen shows for this PC, for Settings > Clinic app.</summary>
        public static string HwText()
        {
            try
            {
                var h = Hw(); var macs = h["mac"] as string[] ?? new string[0];
                var l = new List<string>();
                l.Add("MAC address: " + (macs.Length == 0 ? "none found" : string.Join(", ", macs)));
                l.Add("Serial: " + (Convert.ToString(h["serial"]) == "" ? "not given by this PC" : Convert.ToString(h["serial"])));
                if (Convert.ToString(h["board"]) != "") l.Add("Board serial: " + h["board"]);
                if (Convert.ToString(h["model"]) != "") l.Add("Model: " + h["model"]);
                return string.Join("\n", l) + "\nThe clinic app's Elhattab X-Ray screen shows the same, so you can tell the PCs apart there.";
            }
            catch { return "Couldn't read this PC's network cards and serial."; }
        }
        static bool Virt(string s)
        {
            s = (s ?? "").ToLowerInvariant();
            return new[] { "virtual", "vmware", "hyper-v", "virtualbox", "vpn", "tap-", "wan miniport", "bluetooth", "loopback", "pseudo" }.Any(s.Contains);
        }
        /// <summary>One WMI value, empty when Windows doesn't know it or it's a placeholder such as "To be filled by O.E.M.".</summary>
        static string Wmi(string cls, string prop)
        {
            try
            {
                using (var q = new System.Management.ManagementObjectSearcher("SELECT " + prop + " FROM " + cls))
                    foreach (System.Management.ManagementObject o in q.Get())
                        using (o)
                        {
                            var v = Convert.ToString(o[prop] ?? "").Trim();
                            var l = v.ToLowerInvariant();
                            if (v == "" || l.Contains("o.e.m") || l.Contains("default string") || l.Contains("system serial") || l.Contains("not applicable")
                                || l == "none" || l == "n/a" || v.Trim('0', ' ', '-', '.') == "") continue;
                            return v.Length > 60 ? v.Substring(0, 60) : v;
                        }
            }
            catch { }
            return "";
        }

        /// <summary>A patient here with the same name (spaces ignored) and phone that isn't linked yet: the clinic app's
        /// "add" then links it instead of making a second one (two PCs sharing one patient database, or a sync that was cut off).</summary>
        static Patient SameHere(Dictionary<string, object> f, State st, List<Patient> here)
        {
            string n = Store.Norm(Str(f, "n")).Replace(" ", ""), ph = Store.PhoneDigits(Str(f, "p1"));
            if (n == "" || ph.Length < 7) return null;
            ph = ph.Substring(Math.Max(0, ph.Length - 10));
            var taken = new HashSet<string>(st.Pending.Values);
            foreach (var p in here)
            {
                if (string.IsNullOrEmpty(p.Id) || taken.Contains(p.Id)) continue;
                string v; if (st.St.TryGetValue(p.Id, out v) && v == "s") continue;
                if (Store.Norm(p.Name).Replace(" ", "") != n) continue;
                foreach (var q in new[] { p.Phone1, p.Phone2 })
                {
                    var d = Store.PhoneDigits(q); if (d.Length < 7) continue;
                    if (d.Substring(Math.Max(0, d.Length - 10)) == ph) return p;
                }
            }
            return null;
        }

        public static void Unlink()
        {
            var S = Settings.Current; if (S == null) return;
            SetToken(S, ""); S.ClinicNote = ""; S.Save();
            lock (L) { state = new State(); SaveState(); }
            Say("Not linked");
            Store.RaiseChanged();
        }

        /// <summary>Asks the clinic app to add this patient there at the next sync (it starts one now).</summary>
        public static void AddToClinic(string patientId)
        {
            if (string.IsNullOrEmpty(patientId)) return;
            lock (L) { var s = St(); if (!s.AskAdd.Contains(patientId)) s.AskAdd.Add(patientId); SaveState(); }
            RunNow();
        }

        /// <summary>The clinic app's operations list, as the last sync sent it (empty until the clinic app knows bookings).</summary>
        public static List<string> Ops { get { lock (L) return St().Ops.ToList(); } }
        /// <summary>Bookings still waiting for the clinic app.</summary>
        public static int BookingsWaiting { get { lock (L) return St().Appts.Count; } }

        /// <summary>Books this patient in the clinic app's schedule with the next sync (it starts one now). A patient who isn't
        /// in the clinic app yet is added there first, in the same sync, so the appointment is under the right patient.
        /// a: date (yyyy-MM-dd), time (HH:mm), op, visit, total, paid, left, status, notes. It waits here until the clinic app saves it.</summary>
        public static void Book(Patient p, Dictionary<string, object> a)
        {
            if (p == null || string.IsNullOrEmpty(p.Id) || a == null) return;
            a["k"] = Guid.NewGuid().ToString("N");
            a["x"] = p.Id; a["patient"] = p.Name ?? ""; a["phone"] = p.Phone1 ?? "";
            if (Str(a, "status") == "Done" && Str(a, "date") == DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)) Finish(a, p);
            lock (L)
            {
                var s = St();
                string v; if (!(s.St.TryGetValue(p.Id, out v) && (v == "s" || v == "m")) && !s.AskAdd.Contains(p.Id)) s.AskAdd.Add(p.Id);
                s.Appts.Add(a); SaveState();
            }
            Log.Write("Clinic sync: booking for " + p.Name + " on " + Str(a, "date") + " " + Str(a, "time") + " waits for the next sync");
            RunNow();
        }

        /// <summary>Marking Done: the finish time is now, a running case timer of this patient stops, and its time goes along.</summary>
        static void Finish(Dictionary<string, object> a, Patient p) { a["sec"] = p == null ? 0 : Math.Round(Cases.Finish(p.Id)); a["at"] = Ms(DateTime.Now); }

        /// <summary>Gives a booking another status in the clinic app (the same five as there), with the next sync (it starts one now).
        /// Done also sends the finish time and the case timer; replace = in place of the ones already recorded there.</summary>
        public static void SetStatus(Booking b, Patient p, string status, bool replace)
        {
            if (b == null || b.Id == "" || !Linked) return;
            var a = new Dictionary<string, object> { { "k", Guid.NewGuid().ToString("N") }, { "id", b.Id }, { "x", p != null ? p.Id : b.XId }, { "patient", b.Name }, { "status", status } };
            if (status == "Done") { Finish(a, p); if (replace) a["re"] = true; }
            lock (L) { St().Appts.Add(a); SaveState(); }
            Interlocked.Increment(ref scheduleVer);
            Log.Write("Clinic sync: a booking set to " + status + " waits for the next sync");
            RunNow();
        }

        /// <summary>The schedule from the last sync, with the statuses set here that the clinic app doesn't have yet.</summary>
        static List<Dictionary<string, object>> Now()
        {
            lock (L) return Overlaid(St().Today, St().Appts);
        }
        internal static List<Dictionary<string, object>> Overlaid(List<Dictionary<string, object>> today, List<Dictionary<string, object>> waiting)
        {
            var list = today.ToList();
            foreach (var a in waiting.Where(w => Str(w, "id") != ""))
            {
                int i = list.FindIndex(d => Str(d, "id") == Str(a, "id")); if (i < 0) continue;
                var d2 = new Dictionary<string, object>(list[i]); d2["s"] = Str(a, "status"); long at; double sec;
                if (a.ContainsKey("at") && (Str(d2, "fin") == "" || a.ContainsKey("re")) && long.TryParse(Str(a, "at"), out at))
                {
                    d2["fin"] = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(at).ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                    d2["dur"] = double.TryParse(Str(a, "sec"), out sec) && sec > 0 ? (object)Math.Max(1, (int)Math.Round(sec / 60)) : "";
                }
                list[i] = d2;
            }
            return list;
        }

        /// <summary>This patient's bookings today, cancelled and postponed ones too.</summary>
        public static List<Booking> TodayOf(Patient p)
        {
            if (p == null || !Linked) return new List<Booking>();
            var here = Store.Patients;
            return Parse(Now()).Where(b => b.Id != "" && b.Day == DateTime.Today).Where(b => { var m = Match(b, here); return m != null && m.Id == p.Id; }).ToList();
        }

        /// <summary>Where this patient already is on the clinic schedule today or tomorrow (or waiting to be sent), "" when nowhere:
        /// shown before booking, so nobody is added twice.</summary>
        public static string AlreadyBooked(Patient p)
        {
            if (p == null || !Linked) return "";
            Dictionary<string, object> w; List<Dictionary<string, object>> raw;
            lock (L) { w = St().Appts.FirstOrDefault(a => Str(a, "x") == p.Id && Str(a, "id") == ""); raw = Now(); }
            if (w != null) return "Already waiting to go on the schedule: " + Str(w, "date") + " " + Str(w, "time") + ".";
            return BookedText(p, Parse(raw), Store.Patients, DateTime.Today);
        }
        internal static string BookedText(Patient p, List<Booking> list, List<Patient> here, DateTime today)
        {
            foreach (var b in list)
            {
                if (b.Day < today || b.Off) continue;                    // the list of an earlier sync
                var m = Match(b, here); if (m == null || m.Id != p.Id) continue;
                return "Already on the schedule " + (b.Day == today ? "today" : b.Day == today.AddDays(1) ? "tomorrow" : b.Day.ToString("dd/MM/yyyy")) +
                    (b.Time.HasValue ? " at " + today.Add(b.Time.Value).ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture) : "") + ".";
            }
            return "";
        }

        /// <summary>What the doctor chose to keep in the clinic app, in this app's field names. Null = no choice came with it.</summary>
        static Dictionary<string, string> ClinicChoice(Dictionary<string, object> o)
        {
            object v; var s = o.TryGetValue("set", out v) ? v as Dictionary<string, object> : null;
            if (s == null) return null;
            var d = new Dictionary<string, string>();
            foreach (var k in new[] { new[] { "name", "Name" }, new[] { "phone", "Phone1" }, new[] { "dob", "BirthDate" }, new[] { "gender", "Gender" }, new[] { "address", "Address" } })
            { string t = Str(s, k[0]); if (!string.IsNullOrWhiteSpace(t)) d[k[1]] = t; }
            return d;
        }

        /// <summary>A patient was merged into another here: the clinic app keeps its ID linked to the kept patient
        /// and never removes it there.</summary>
        public static void NoteMerge(string fromId, string intoId)
        {
            if (!Linked) return;
            string k = fromId + "|" + intoId;
            lock (L) { var s = St(); s.Unmerged.Remove(k); if (!s.Merged.Contains(k)) s.Merged.Add(k); SaveState(); }
            RunNow();
        }
        public static void NoteUnmerge(string fromId, string intoId)
        {
            if (!Linked) return;
            string k = fromId + "|" + intoId;
            lock (L) { var s = St(); if (!s.Merged.Remove(k) && !s.Unmerged.Contains(k)) s.Unmerged.Add(k); SaveState(); }
            RunNow();
        }
        static List<Dictionary<string, object>> Pairs(List<string> l)
        {
            return l.Select(k => k.Split('|')).Where(a => a.Length == 2).Select(a => new Dictionary<string, object> { { "from", a[0] }, { "into", a[1] } }).ToList();
        }

        // ------------------------------------------------------------------ the clinic app's schedule
        static int scheduleVer;
        /// <summary>Goes up each time the schedule list changes, so the home page refills only then.</summary>
        public static int ScheduleVersion { get { return scheduleVer; } }

        /// <summary>One booking in the clinic app's schedule (today or tomorrow), as the clinic app sends it: no money, no notes.</summary>
        public class Booking
        {
            public string Id, Name, Phone, XId, Op, Status, Fin = "", Dur = "";     // Fin: "yyyy-MM-dd HH:mm" when Done was marked here, Dur: minutes on the case timer
            public DateTime Day;
            public TimeSpan? Time;
            public bool Done { get { return Status == "Done"; } }
            public bool NoShow { get { return Status == "No show"; } }
            public bool Off { get { return Status == "Cancelled" || Status == "Postponed"; } }
            /// <summary>"finished 3:10 PM · case 35 min", "" when nothing is recorded.</summary>
            public string FinText
            {
                get
                {
                    DateTime t; if (!DateTime.TryParseExact(Fin, "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t)) return "";
                    return "finished " + t.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture) + (Dur != "" ? " · case " + Dur + " min" : "");
                }
            }
        }

        /// <summary>Bookings for one day (today unless told otherwise) in time order, from the last sync. Empty when not linked.</summary>
        public static List<Booking> Schedule(DateTime day)
        {
            var list = new List<Booking>();
            if (!Linked) return list;
            return Parse(Now()).Where(b => b.Day == day.Date && !b.Off).ToList();
        }

        internal static List<Booking> Parse(IEnumerable<Dictionary<string, object>> raw)
        {
            var list = new List<Booking>();
            foreach (var d in raw ?? new List<Dictionary<string, object>>())
            {
                DateTime day;
                if (!DateTime.TryParseExact(Str(d, "d"), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day)) continue;
                string name = Str(d, "n").Trim(); if (name == "") continue;
                TimeSpan t; TimeSpan? time = null;
                if (TimeSpan.TryParseExact(Str(d, "t"), @"hh\:mm", System.Globalization.CultureInfo.InvariantCulture, out t)) time = t;
                list.Add(new Booking { Id = Str(d, "id"), Day = day.Date, Time = time, Name = name, Phone = Str(d, "p").Trim(), XId = Str(d, "x").Trim(), Op = Str(d, "op").Trim(), Status = Str(d, "s").Trim(), Fin = Str(d, "fin"), Dur = Str(d, "dur") });
            }
            return list.OrderBy(b => b.Day).ThenBy(b => b.Time.HasValue ? b.Time.Value : TimeSpan.MaxValue).ToList();
        }

        /// <summary>The patient on this PC a booking is for: the X-Ray patient the clinic app linked it to, else the same name
        /// and phone, else the only patient with that name. Null when the patient isn't on this PC yet.</summary>
        public static Patient Match(Booking b, List<Patient> here)
        {
            if (b == null || here == null) return null;
            if (b.XId != "") { var p = here.FirstOrDefault(q => q.Id == b.XId && !q.Removed); if (p != null) return p; }
            string n = Store.Norm(b.Name).Replace(" ", ""); if (n == "") return null;
            var same = here.Where(q => !q.Removed && !string.IsNullOrEmpty(q.Id) && Store.Norm(q.Name).Replace(" ", "") == n).ToList();
            string ph = Store.PhoneDigits(b.Phone);
            if (ph.Length >= 7)
            {
                ph = ph.Substring(Math.Max(0, ph.Length - 10));
                foreach (var q in same)
                    foreach (var x in new[] { q.Phone1, q.Phone2 })
                    { var d = Store.PhoneDigits(x); if (d.Length >= 7 && d.Substring(Math.Max(0, d.Length - 10)) == ph) return q; }
            }
            return same.Count == 1 ? same[0] : null;
        }

        /// <summary>The booking's phone as typed on this PC: an Egyptian mobile the clinic sheet keeps without its first 0 gets it back.</summary>
        public static string PhoneForHere(string phone)
        {
            string d = Store.PhoneDigits(phone);
            if (d.Length == 10 && d[0] == '1') return "0" + d;
            return (phone ?? "").Trim();
        }

        // ------------------------------------------------------------------ one sync
        static string G(Patient p)
        {
            // KP Dental keeps "male" and "not set" the same way, so a KP male is sent as "?" and never fills the clinic app
            if (p.Gender == "Female") return "Female";
            if (p.Gender == "Male") return Store.Lib != null && Store.Lib.IsKp ? "?" : "Male";
            return "";
        }
        static string Dob(Patient p) { DateTime b; return Store.TryDate(p.BirthDate, out b) ? p.BirthDate : ""; }
        static string HashOf(Patient p)
        {
            string s = string.Join("\u0001", p.Name ?? "", p.Phone1 ?? "", Dob(p), G(p), p.Address ?? "", p.MedicalHistory ?? "", p.Removed ? "1" : "0");
            using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Substring(0, 16);
        }
        static long Ms(DateTime t) { return (long)(t.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; }

        // ------------------------------------------------------------------ changes KP Dental's database refused (3.00)
        static readonly string[] OwedKeys = { "n", "p1", "dob", "g", "a", "m" };
        /// <summary>A patient field as this PC sends it to the clinic app.</summary>
        static string Cur(Patient p, string k)
        {
            switch (k)
            {
                case "n": return p.Name ?? "";
                case "p1": return p.Phone1 ?? "";
                case "dob": return Dob(p);
                case "g": return p.Gender == "Male" || p.Gender == "Female" ? p.Gender : "";
                case "a": return p.Address ?? "";
                case "m": return p.MedicalHistory ?? "";
            }
            return "";
        }
        /// <summary>The fields Fill would really change (it never writes an empty value or a bad date).</summary>
        static Dictionary<string, string> Wanted(Patient p, Dictionary<string, object> f)
        {
            var w = new Dictionary<string, string>();
            foreach (var k in OwedKeys)
            {
                if (!f.ContainsKey(k)) continue;
                string v = Str(f, k); DateTime b;
                if (k == "g" ? v != "Male" && v != "Female" : k == "dob" ? !Store.TryDate(v, out b) : v == "") continue;
                if (v != Cur(p, k)) w[k] = v;
            }
            return w;
        }
        static Patient Snapshot(Patient p) { return new Patient { Name = p.Name, Phone1 = p.Phone1, BirthDate = p.BirthDate, AgeYears = p.AgeYears, AgeOn = p.AgeOn, Gender = p.Gender, Address = p.Address, MedicalHistory = p.MedicalHistory }; }
        static void Restore(Patient p, Patient b) { p.Name = b.Name; p.Phone1 = b.Phone1; p.BirthDate = b.BirthDate; p.AgeYears = b.AgeYears; p.AgeOn = b.AgeOn; p.Gender = b.Gender; p.Address = b.Address; p.MedicalHistory = b.MedicalHistory; }

        /// <summary>"SQLite 5/5" for the activity log (its error text is hidden there; the code isn't).</summary>
        static string Why(Exception ex)
        {
            var e = ex as Microsoft.Data.Sqlite.SqliteException ?? ex.InnerException as Microsoft.Data.Sqlite.SqliteException;
            return e != null ? "SQLite " + e.SqliteErrorCode + "/" + e.SqliteExtendedErrorCode : ex.GetType().Name;
        }
        /// <summary>A write to KP Dental's database, tried again twice after a short wait when another PC holds it (busy or locked).</summary>
        static void KpWrite(Action a)
        {
            for (int i = 0; ; i++)
            {
                try { a(); return; }
                catch (Microsoft.Data.Sqlite.SqliteException e) when ((e.SqliteErrorCode == 5 || e.SqliteErrorCode == 6) && i < 2) { Thread.Sleep(3000); }
            }
        }
        /// <summary>Keeps a refused change to try again; a newer refused change of the same field replaces it.</summary>
        static void Owe(State st, string x, Dictionary<string, string> want, Patient before, bool? removed, bool wasRemoved)
        {
            lock (L)
            {
                Dictionary<string, string> o;
                if (!st.Owed.TryGetValue(x, out o)) st.Owed[x] = o = new Dictionary<string, string> { { "~t", Ms(DateTime.Now).ToString() } };
                if (want != null) foreach (var kv in want) { if (!o.ContainsKey(kv.Key + "~")) o[kv.Key + "~"] = Cur(before, kv.Key); o[kv.Key] = kv.Value; }
                if (removed.HasValue) { if (!o.ContainsKey("~r~")) o["~r~"] = wasRemoved ? "1" : "0"; o["~r"] = removed.Value ? "1" : "0"; }
                SaveState();
            }
        }
        /// <summary>Before each sync: try the refused changes again. A field edited here since then is dropped (the newer edit wins),
        /// and so is everything older than 7 days.</summary>
        static void PayOwed(State st)
        {
            List<string> keys; lock (L) keys = st.Owed.Keys.ToList();
            foreach (var x in keys)
            {
                Dictionary<string, string> o; lock (L) if (!st.Owed.TryGetValue(x, out o)) continue;
                long t0; long.TryParse(o.ContainsKey("~t") ? o["~t"] : "0", out t0);
                var p = Store.GetPatient(x) ?? Store.RemovedPatients().FirstOrDefault(q => q.Id == x);
                if (p == null || Ms(DateTime.Now) - t0 > 7L * 864e5) { lock (L) { st.Owed.Remove(x); SaveState(); } Log.Write("Clinic sync: gave up a change for patient " + x + (p == null ? " (not on this PC any more)" : " (7 days)")); continue; }
                var f = new Dictionary<string, object>();
                foreach (var k in OwedKeys) if (o.ContainsKey(k)) { if (Cur(p, k) == (o.ContainsKey(k + "~") ? o[k + "~"] : "")) f[k] = o[k]; else lock (L) { o.Remove(k); o.Remove(k + "~"); } }
                try
                {
                    if (f.Count > 0)
                    {
                        var before = Snapshot(p);
                        Fill(p, f);
                        try { KpWrite(() => Store.Lib.SavePatient(p)); }
                        catch { Restore(p, before); throw; }
                        lock (L) { string old; long t = 0; if (st.Hash.TryGetValue(x, out old) && old.Contains("|")) long.TryParse(old.Substring(old.IndexOf('|') + 1), out t); st.Hash[x] = HashOf(p) + "|" + t; foreach (var k in f.Keys) { o.Remove(k); o.Remove(k + "~"); } }
                    }
                    if (o.ContainsKey("~r"))
                    {
                        bool want = o["~r"] == "1";
                        if (p.Removed != want && (p.Removed ? "1" : "0") == (o.ContainsKey("~r~") ? o["~r~"] : "")) KpWrite(() => Store.Lib.SetPatientRemoved(x, want));
                        lock (L) { o.Remove("~r"); o.Remove("~r~"); }
                    }
                    lock (L) { if (!o.Keys.Any(k => !k.StartsWith("~"))) st.Owed.Remove(x); SaveState(); }
                    if (!st.Owed.ContainsKey(x)) Log.Write("Clinic sync: a change refused earlier is now done for patient " + x);
                }
                catch (Exception ex) { lock (L) SaveState(); Log.Write("Clinic sync: owed change still not done (" + Why(ex) + ")", ex); }
            }
        }
        /// <summary>What this PC sends for a patient whose change is still owed: the clinic app's value, as if it were done.</summary>
        static void Overlay(Dictionary<string, object> d, Patient p, State st)
        {
            Dictionary<string, string> o; if (!st.Owed.TryGetValue(p.Id, out o)) return;
            foreach (var k in OwedKeys) if (o.ContainsKey(k) && Cur(p, k) == (o.ContainsKey(k + "~") ? o[k + "~"] : "")) d[k] = o[k];
            if (o.ContainsKey("~r") && (p.Removed ? "1" : "0") == (o.ContainsKey("~r~") ? o["~r~"] : "")) { if (o["~r"] == "1") d["r"] = true; else d.Remove("r"); }
        }

        /// <summary>Build check: ElhattabXRay.exe --selftest-owed &lt;folder&gt;. A change KP Dental's database refuses is kept, sent back as
        /// done (so the clinic app keeps its newer value), dropped when the patient is edited here since, and busy writes are tried again.</summary>
        public static int OwedSelfTest(string dir)
        {
            var rep = new StringBuilder(); int bad = 0;
            Action<bool, string> ok = (c, n) => { rep.AppendLine((c ? "ok   " : "FAIL ") + n); if (!c) bad++; };
            try
            {
                var st = new State();
                var p = new Patient { Id = "7", Name = "Old Name", Phone1 = "0100", Gender = "", Address = "", MedicalHistory = "" };
                var f = new Dictionary<string, object> { { "n", "New Name" }, { "p1", "" }, { "g", "Female" }, { "dob", "not a date" } };
                var want = Wanted(p, f);
                ok(want.Count == 2 && want.ContainsKey("n") && want.ContainsKey("g"), "only the fields that would really change are kept (empty and bad dates never wipe)");
                var q = new Patient { Id = "", Name = "Old Name", Phone1 = "0100" };
                var b = Snapshot(q); Fill(q, f); Restore(q, b);
                ok(q.Name == "Old Name" && q.Gender != "Female", "a refused write puts the patient back as KP Dental has it");
                Owe(st, "7", want, p, null, false);
                var d = new Dictionary<string, object> { { "x", "7" }, { "n", p.Name }, { "g", "" } };
                Overlay(d, p, st);
                ok(Convert.ToString(d["n"]) == "New Name" && Convert.ToString(d["g"]) == "Female", "the owed change is sent as done, so the clinic app keeps its value");
                p.Name = "Edited here";
                var d2 = new Dictionary<string, object> { { "x", "7" }, { "n", p.Name }, { "g", "" } };
                Overlay(d2, p, st);
                ok(Convert.ToString(d2["n"]) == "Edited here" && Convert.ToString(d2["g"]) == "Female", "a field edited here since then is sent as edited (the newer edit wins)");
                Owe(st, "7", null, p, true, false);
                var d3 = new Dictionary<string, object> { { "x", "7" } };
                Overlay(d3, p, st);
                ok(d3.ContainsKey("r") && (bool)d3["r"], "an owed removal is sent as done");
                ok(Why(new Microsoft.Data.Sqlite.SqliteException("database is locked", 5)).StartsWith("SQLite 5/"), "the log names the SQLite error code");
                int n = 0;
                KpWrite(() => { if (++n < 3) throw new Microsoft.Data.Sqlite.SqliteException("database is locked", 5); });
                ok(n == 3, "a busy database is tried again (twice)");
                n = 0;
                try { KpWrite(() => { n++; throw new Microsoft.Data.Sqlite.SqliteException("constraint failed", 19); }); } catch { }
                ok(n == 1, "other errors are not tried again at once");
            }
            catch (Exception ex) { ok(false, "crashed: " + ex); }
            try { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "report.txt"), rep.ToString()); } catch { }
            return bad == 0 ? 0 : 1;
        }

        static string Run()
        {
            var S = Settings.Current;
            if (S == null || Token(S) == "") { Say("Not linked"); return "This PC isn't linked to the clinic app."; }
            Say("Syncing…");
            var st = St();
            bool owed; lock (L) owed = st.Owed.Count > 0;
            if (owed) PayOwed(st);
            var all = Store.Patients.Select(p => { p.Removed = false; return p; }).Concat(Store.RemovedPatients().Select(p => { p.Removed = true; return p; }))
                .Where(p => !string.IsNullOrEmpty(p.Id)).GroupBy(p => p.Id).Select(g => g.First()).ToList();
            long now = Ms(DateTime.Now);
            var list = new List<Dictionary<string, object>>();
            Dictionary<string, int> counts = null;                      // X-rays per patient, so the clinic app can show which copy to keep
            try { counts = Store.Counts(); } catch (Exception ex) { Log.Write("Clinic sync: X-ray counts not read", ex); }
            lock (L)
            {
                // a merged patient isn't sent until the clinic app knows of the merge, so its removal can't reach the clinic app
                var waiting = new HashSet<string>(st.Merged.Select(k => k.Split('|')[0]));
                foreach (var p in all)
                {
                    if (waiting.Contains(p.Id)) continue;
                    string h = HashOf(p), old; long t = 0;
                    if (st.Hash.TryGetValue(p.Id, out old))
                    {
                        int bar = old.IndexOf('|');
                        if (bar > 0 && old.Substring(0, bar) == h) long.TryParse(old.Substring(bar + 1), out t);
                        else t = now;                                     // changed here since the last sync
                    }
                    st.Hash[p.Id] = h + "|" + t;
                    var d = new Dictionary<string, object> { { "x", p.Id }, { "n", p.Name ?? "" }, { "p1", p.Phone1 ?? "" }, { "p2", p.Phone2 ?? "" }, { "dob", Dob(p) }, { "g", G(p) },
                        { "a", p.Address ?? "" }, { "m", p.MedicalHistory ?? "" }, { "u", t } };
                    if (counts != null) { int c; d["i"] = counts.TryGetValue(p.Id, out c) ? c : 0; }
                    if (p.Removed) d["r"] = true;
                    if (st.Owed.Count > 0) Overlay(d, p, st);
                    if (st.AskAdd.Contains(p.Id)) d["add"] = true;
                    list.Add(d);
                }
                var ids = new HashSet<string>(all.Select(p => p.Id));
                foreach (var k in st.Hash.Keys.Where(k => !ids.Contains(k)).ToList()) st.Hash.Remove(k);
            }
            var created = st.Pending.Select(kv => new Dictionary<string, object> { { "x", kv.Value }, { "pid", kv.Key } }).ToList();
            var body = new Dictionary<string, object> { { "action", "xr_sync" }, { "token", Token(S) }, { "ver", Updater.CurrentText }, { "caps", new[] { "drop", "merge", "mergeop", "appt", "today", "stat" } }, { "patients", list }, { "created", created }, { "hw", Hw() } };
            List<string> sentMerged, sentUnmerged;
            lock (L) { sentMerged = st.Merged.ToList(); sentUnmerged = st.Unmerged.ToList(); }
            if (sentMerged.Count > 0) body["merged"] = Pairs(sentMerged);
            if (sentUnmerged.Count > 0) body["unmerged"] = Pairs(sentUnmerged);
            List<Dictionary<string, object>> sentAcks; lock (L) sentAcks = st.Acks.ToList();
            if (sentAcks.Count > 0) body["mgack"] = sentAcks;
            List<Dictionary<string, object>> sentAppts; lock (L) sentAppts = st.Appts.Take(10).ToList();
            if (sentAppts.Count > 0) body["appts"] = sentAppts;
            var r = Post(body);
            if (r != null && r.ContainsKey("unlinked") && r["unlinked"] is bool && (bool)r["unlinked"])
            {
                SetToken(S, ""); S.ClinicNote = "The clinic app unlinked this PC " + Store.Now(); S.Save();
                lock (L) { state = new State(); SaveState(); }
                Say("Not linked"); Store.RaiseChanged();
                return "The clinic app unlinked this PC. Make a new code there to link it again.";
            }
            if (!Ok(r)) throw new Exception(Msg(r, "The clinic app didn't answer."));
            lock (L)
            {
                st.Pending.Clear(); st.AskAdd.Clear();
                if (r.ContainsKey("mgok") && r["mgok"] is bool && (bool)r["mgok"])     // an older clinic app doesn't know merges yet: keep them for later
                { foreach (var k in sentMerged) st.Merged.Remove(k); foreach (var k in sentUnmerged) st.Unmerged.Remove(k); foreach (var a in sentAcks) st.Acks.Remove(a); }
                // bookings: saved ones and refused ones leave the queue (an older clinic app answers neither: they wait)
                var apok = r.ContainsKey("apok") ? r["apok"] as System.Collections.ArrayList : null;
                var apbad = r.ContainsKey("apbad") ? r["apbad"] as System.Collections.ArrayList : null;
                if (apok != null)
                    foreach (var k in apok.Cast<object>().Select(z => Convert.ToString(z)))
                    {
                        var a = st.Appts.FirstOrDefault(z => Str(z, "k") == k);
                        if (a != null) { st.Appts.Remove(a); Log.Write("Clinic sync: " + Str(a, "patient") + " booked in the clinic app schedule"); }
                    }
                if (apbad != null)
                    foreach (var b in apbad.OfType<Dictionary<string, object>>())
                    {
                        var a = st.Appts.FirstOrDefault(z => Str(z, "k") == Str(b, "k"));
                        if (a == null) continue;
                        st.Appts.Remove(a);
                        BookNote = "لم يُحفظ موعد " + Str(a, "patient") + " في الجدول: " + Str(b, "msg");
                        Log.Write("Clinic sync: booking for " + Str(a, "patient") + " not saved: " + Str(b, "msg"));
                    }
                var apops = r.ContainsKey("apops") ? r["apops"] as System.Collections.ArrayList : null;
                if (apops != null) st.Ops = apops.Cast<object>().Select(z => Convert.ToString(z)).Where(o => !string.IsNullOrWhiteSpace(o)).Distinct().Take(20).ToList();
                // the schedule: only a full answer carries it ("nothing new" answers keep the last list)
                var today = r.ContainsKey("today") ? r["today"] as System.Collections.ArrayList : null;
                if (today != null)
                {
                    var fresh = today.OfType<Dictionary<string, object>>().Take(80).ToList();
                    if (Js().Serialize(fresh) != Js().Serialize(st.Today)) { st.Today = fresh; Interlocked.Increment(ref scheduleVer); }
                }
                SaveState();
            }

            int added = 0, updated = 0, removed = 0, merges = 0;
            List<Patient> here = null;
            var ops = r.ContainsKey("ops") ? r["ops"] as System.Collections.ArrayList : null;
            if (ops != null && ops.Count > 0)
            {
                Interlocked.Increment(ref applying);
                try
                {
                    foreach (var o in ops.OfType<Dictionary<string, object>>())
                    {
                        try
                        {
                            string op = Str(o, "o"), x = Str(o, "x");
                            var f = o.ContainsKey("f") ? o["f"] as Dictionary<string, object> : null;
                            if (op == "add" && f != null)
                            {
                                string pid = Str(o, "pid"); if (pid == "") continue;
                                if (here == null) here = Store.Patients;               // read once per sync, outside the lock
                                Patient same; lock (L) same = SameHere(f, st, here);
                                if (same != null)
                                {
                                    lock (L) { st.Pending[pid] = same.Id; st.St[same.Id] = "s"; SaveState(); }
                                    Log.Write("Clinic sync: " + same.Name + " was already here, linked instead of added");
                                    continue;
                                }
                                var p = new Patient { Code = Store.Lib != null && Store.Lib.IsKp ? "" : Store.NewCode() };
                                Fill(p, f);
                                Store.Lib.SavePatient(p);
                                if (p.Gender == "Male" || p.Gender == "Female") Genders.Confirm(p.Id, p.Gender);   // KP gives the patient its id on save
                                lock (L) { st.Pending[pid] = p.Id; st.St[p.Id] = "s"; st.Hash[p.Id] = HashOf(p) + "|0"; SaveState(); }
                                added++;
                            }
                            else if (op == "upd" && f != null)
                            {
                                var p = Store.GetPatient(x); if (p == null) continue;
                                var want = Wanted(p, f); var before = Snapshot(p);
                                Fill(p, f);
                                try { KpWrite(() => Store.Lib.SavePatient(p)); }
                                catch (Exception ex)
                                {
                                    // KP's database refused it: put the patient back as it is in KP, and keep the change to try again
                                    Restore(p, before);
                                    if (want.Count > 0) Owe(st, x, want, before, null, false);
                                    Log.Write("Clinic sync: upd not done, kept to try again (" + Why(ex) + ")", ex);
                                    continue;
                                }
                                lock (L) { if (st.Owed.ContainsKey(x)) { foreach (var k in want.Keys) { st.Owed[x].Remove(k); st.Owed[x].Remove(k + "~"); } if (!st.Owed[x].Keys.Any(k => !k.StartsWith("~"))) st.Owed.Remove(x); } }
                                lock (L) { string old; long t = 0; if (st.Hash.TryGetValue(x, out old) && old.Contains("|")) long.TryParse(old.Substring(old.IndexOf('|') + 1), out t); st.Hash[x] = HashOf(p) + "|" + t; }
                                updated++;
                            }
                            else if (op == "drop")
                            {
                                // the clinic app found an older patient of the same name here: the empty copy it asked for goes
                                // (to Removed patients, so it can be put back); a copy that already has X-rays stays
                                var p = Store.GetPatient(x); if (p == null) continue;
                                if (Store.Lib.ImagesOf(x, true).Count > 0) { Log.Write("Clinic sync: kept " + p.Name + ", it has X-rays"); continue; }
                                Store.Lib.SetPatientRemoved(x, true);
                                lock (L) { st.St.Remove(x); st.Hash.Remove(x); }
                                removed++;
                            }
                            else if (op == "merge" || op == "unmerge")
                            {
                                // the doctor ticked these patients in the clinic app (Elhattab X-Ray screen) and asked to merge or undo
                                string q = Str(o, "q"), into = Str(o, "into");
                                if (q == "") continue;
                                lock (L) if (st.DoneQ.Contains(q)) continue;
                                var ack = new Dictionary<string, object> { { "q", q }, { "ok", true } };
                                try
                                {
                                    if (op == "merge")
                                    {
                                        Merges.Rec rec;
                                        int left = Merges.Merge(x, into, out rec, ClinicChoice(o));
                                        if (left > 0) ack["left"] = left;
                                        Log.Write("Clinic sync: merged " + (rec != null ? rec.FromName + " into " + rec.IntoName : x + " into " + into) + " (asked in the clinic app)");
                                    }
                                    else
                                    {
                                        var rec = Merges.Into(into).FirstOrDefault(m => m.From == x);
                                        if (rec == null) { ack["ok"] = false; ack["msg"] = "That merge isn't on this PC, or it was already undone."; }
                                        else { Merges.Undo(rec); Log.Write("Clinic sync: undid the merge of " + rec.FromName + " (asked in the clinic app)"); }
                                    }
                                }
                                catch (Exception ex) { ack["ok"] = false; ack["msg"] = ex.Message; Log.Write("Clinic sync: " + op + " not done", ex); }
                                lock (L) { st.Acks.Add(ack); st.DoneQ.Add(q); if (st.DoneQ.Count > 300) st.DoneQ.RemoveRange(0, st.DoneQ.Count - 300); SaveState(); }
                                merges++;
                            }
                            else if (op == "rm" || op == "back")
                            {
                                bool rmv = op == "rm";
                                var pr = Store.GetPatient(x) ?? Store.RemovedPatients().FirstOrDefault(q => q.Id == x);
                                try { KpWrite(() => Store.Lib.SetPatientRemoved(x, rmv)); }
                                catch (Exception ex)
                                {
                                    if (pr != null) Owe(st, x, null, pr, rmv, pr.Removed);
                                    Log.Write("Clinic sync: " + op + " not done, kept to try again (" + Why(ex) + ")", ex);
                                    continue;
                                }
                                lock (L) { Dictionary<string, string> ow; if (st.Owed.TryGetValue(x, out ow)) { ow.Remove("~r"); ow.Remove("~r~"); if (!ow.Keys.Any(k => !k.StartsWith("~"))) st.Owed.Remove(x); } }
                                removed++;
                            }
                        }
                        catch (Exception ex) { Log.Write("Clinic sync: one change not done (" + Str(o, "o") + ", " + Why(ex) + ")", ex); }
                    }
                }
                finally { Interlocked.Decrement(ref applying); }
            }
            lock (L)
            {
                var sts = r.ContainsKey("st") ? r["st"] as Dictionary<string, object> : null;
                if (sts != null) { st.St.Clear(); foreach (var kv in sts) st.St[kv.Key] = Convert.ToString(kv.Value); }
                foreach (var v in st.Pending.Values) st.St[v] = "s";
                int every; if (r.ContainsKey("every") && int.TryParse(Convert.ToString(r["every"]), out every) && every >= 30) st.Every = every;
                SaveState();
            }
            // right away again while patients come in, or to tell the clinic app a merge is done (at most 5 quick ones in a row)
            quick = added > 0 || merges > 0 ? quick + 1 : 0;
            nextAt = DateTime.Now.AddSeconds(quick > 0 && quick <= 5 ? 5 : st.Every);
            if (added + updated + removed > 0)
            {
                Interlocked.Increment(ref applying);
                try { Store.RaiseChanged(); } finally { Interlocked.Decrement(ref applying); }
            }
            int linked; lock (L) linked = st.St.Count(kv => kv.Value == "s");
            S.ClinicLast = Store.Now();
            S.ClinicNote = linked + " patients in step with the clinic app" + (added + updated + removed > 0 ? " (last sync: " + added + " added, " + updated + " updated, " + removed + " removed or put back)" : "");
            S.Save();
            Say("Synced");
            return null;
        }

        internal static void Fill(Patient p, Dictionary<string, object> f)
        {
            if (f.ContainsKey("n") && Str(f, "n") != "") p.Name = Str(f, "n");
            // empty never wipes: a field the clinic app sends blank doesn't erase what this PC (and KP Dental) has
            if (f.ContainsKey("p1") && Str(f, "p1") != "") p.Phone1 = Str(f, "p1");
            if (f.ContainsKey("dob")) { string d = Str(f, "dob"); DateTime b; if (Store.TryDate(d, out b)) { p.BirthDate = d; p.AgeYears = 0; p.AgeOn = ""; } }
            if (f.ContainsKey("g"))
            {
                string g = Str(f, "g");
                if (g == "Male" || g == "Female") { p.Gender = g; if (!string.IsNullOrEmpty(p.Id)) Genders.Confirm(p.Id, g); }
            }
            if (f.ContainsKey("a") && Str(f, "a") != "") p.Address = Str(f, "a");
            if (f.ContainsKey("m") && Str(f, "m") != "") p.MedicalHistory = Str(f, "m");
            if (p.Phone2 == null) p.Phone2 = "";
        }

        /// <summary>Tells the clinic app the newest autoclave cycle the newest one that failed and the newest one that passed without a vacuum, so it can notify the assistants. Only these numbers are sent.</summary>
        public static void ReportAutoclave(int last, int bad, int noVacuum)
        {
            if (!Linked || last <= 0) return;
            Task.Run(() =>
            {
                try { var r = Post(new Dictionary<string, object> { { "action", "xr_autoclave" }, { "token", TokenNow() }, { "last", last }, { "bad", bad }, { "novac", noVacuum } }); if (!Ok(r)) Log.Write("Autoclave result not taken by the clinic app: " + Msg(r, "")); }
                catch (Exception ex) { Log.Write("Autoclave result not sent to the clinic app", ex); }
            });
        }

        static int logBusy;
        /// <summary>Sends the clinic app the cycles of this PC's autoclave log that it doesn't have yet (values only, not the printed record). It says first which it has, so nothing is sent twice.</summary>
        public static void SendAutoclaveLog(List<Autoclave.Cycle> cycles)
        {
            if (!Linked || cycles.Count == 0) return;
            Task.Run(() =>
            {
                if (Interlocked.Exchange(ref logBusy, 1) == 1) return;
                try
                {
                    var r = Post(new Dictionary<string, object> { { "action", "xr_clave_log" }, { "token", TokenNow() } });
                    if (!Ok(r) || !r.ContainsKey("have")) { Log.Write("Autoclave log not taken by the clinic app: " + Msg(r, "it is too old")); return; }
                    var have = new HashSet<string>(((System.Collections.IEnumerable)r["have"]).Cast<object>().Select(Convert.ToString));
                    var rows = cycles.Select(Autoclave.LogRow).Where(x => x != null && !have.Contains((string)x[0])).ToList();
                    for (int i = 0; i < rows.Count; i += 400)
                    {
                        r = Post(new Dictionary<string, object> { { "action", "xr_clave_log" }, { "token", TokenNow() }, { "rows", rows.Skip(i).Take(400).ToList() } });
                        if (!Ok(r)) { Log.Write("Autoclave log not taken by the clinic app: " + Msg(r, "")); return; }
                    }
                    if (rows.Count > 0) Log.Write("Autoclave log: " + rows.Count + " cycles sent to the clinic app");
                }
                catch (Exception ex) { Log.Write("Autoclave log not sent to the clinic app", ex); }
                finally { Interlocked.Exchange(ref logBusy, 0); }
            });
        }

        // ------------------------------------------------------------------ the web call
        static Dictionary<string, object> Post(Dictionary<string, object> body)
        {
            var json = Js().Serialize(body);
            using (var content = new StringContent(json, Encoding.UTF8, "application/json"))
            {
                var res = http.PostAsync(Url, content).GetAwaiter().GetResult();
                var text = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                if (!res.IsSuccessStatusCode) throw new Exception("The clinic app answered " + (int)res.StatusCode + ".");
                try { return Js().Deserialize<Dictionary<string, object>>(text); }
                catch { throw new Exception("The clinic app sent an answer this PC can't read."); }
            }
        }
        static bool Ok(Dictionary<string, object> r) { return r != null && r.ContainsKey("ok") && r["ok"] is bool && (bool)r["ok"]; }
        static string Msg(Dictionary<string, object> r, string def) { var m = r == null ? "" : Str(r, "msg"); return m == "" ? def : m; }
        static string Str(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }

        // ------------------------------------------------------------------ the link token, encrypted on this PC
        static void SetToken(Settings S, string plain)
        {
            S.ClinicToken = string.IsNullOrEmpty(plain) ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Encoding.UTF8.GetBytes("ElhattabXRay|clinic"), DataProtectionScope.LocalMachine));
            S.Save();
        }
        /// <summary>The link token for the phone copies (PhoneCopy), "" when not linked.</summary>
        internal static string TokenNow() { return Token(Settings.Current); }
        static string Token(Settings S)
        {
            if (S == null || string.IsNullOrEmpty(S.ClinicToken)) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(S.ClinicToken), Encoding.UTF8.GetBytes("ElhattabXRay|clinic"), DataProtectionScope.LocalMachine)); }
            catch { return ""; }
        }
    }
}
