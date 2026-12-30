using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ElhattabXRay
{
    /// <summary>Edits made on a PC outside the clinic (turn, look, teeth, note, drawings) reach the clinic PC. Only the fields that changed
    /// travel, each with the value it had before, through the clinic app (/_xr/edits); the X-ray's picture file is never sent or touched.
    /// The clinic PC (the one that backs up to iCloud) applies a field only if it still has the value from before. When it was changed at the
    /// clinic too, the clinic's value stays and the person who made the edit is asked. Removing, moving and dates are never sent.</summary>
    public static class ClinicEdits
    {
        public class Edit
        {
            public string Id { get; set; }
            public string X { get; set; }                                // the clinic's number of the X-ray ("" until its list is here)
            public string F { get; set; }                                // file name: the same on both PCs
            public Dictionary<string, string[]> D { get; set; }          // field -> before, now
            public bool Tried { get; set; }                              // maybe on its way already: later changes go in a new edit
            public bool Sent { get; set; }
        }
        public class Clash { public string X { get; set; } public string F { get; set; } public Dictionary<string, string[]> D { get; set; } }      // field -> the clinic's, yours
        public class Shown { public string X { get; set; } public string Field { get; set; } public string Value { get; set; } public string Done { get; set; } }      // sent, but maybe not in the clinic's list yet
        public class Past { public string At { get; set; } public string X { get; set; } public Dictionary<string, string[]> D { get; set; } }
        public class State
        {
            public bool Sender { get; set; }
            public List<Edit> Out { get; set; }
            public List<string> Seen { get; set; }                       // answers received, still to be confirmed
            public List<Clash> Clashes { get; set; }
            public List<Shown> Shown { get; set; }
            public List<Dictionary<string, object>> Acks { get; set; }   // clinic PC: applied, still to be reported
            public List<Past> Applied { get; set; }                      // clinic PC: the last 500, with the values from before
            public State() { Out = new List<Edit>(); Seen = new List<string>(); Clashes = new List<Clash>(); Shown = new List<Shown>(); Acks = new List<Dictionary<string, object>>(); Applied = new List<Past>(); }
        }

        static readonly object L = new object();
        static State state; static System.Threading.Timer timer; static int running;
        static DateTime due = DateTime.MaxValue;
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        public static event Action Changed;
        /// <summary>Is this X-ray open in the viewer now? Then an edit from the other PC waits, so nothing changes under the doctor's hands.</summary>
        public static Func<string, bool> InUse = id => false;
        /// <summary>Build check only: stands in for the clinic app.</summary>
        internal static Func<string, string> TestPost;

        static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        static string StatePath { get { return Path.Combine(Settings.Dir, "clinic-edits.json"); } }
        static State St()
        {
            if (state != null) return state;
            try { if (File.Exists(StatePath)) state = Js().Deserialize<State>(File.ReadAllText(StatePath)); }
            catch (Exception ex) { Log.Write("Edits for the clinic: list unreadable, kept aside", ex); try { File.Copy(StatePath, StatePath + ".bad", true); } catch { } }
            return state = state ?? new State();
        }
        static void Save() { try { Directory.CreateDirectory(Settings.Dir); Store.WriteAtomic(StatePath, Js().Serialize(St())); } catch (Exception ex) { Log.Write("Edits for the clinic: not saved", ex); } }
        internal static void TestReset() { lock (L) state = null; }
        static void Tell() { var c = Changed; if (c != null) try { c(); } catch { } }

        /// <summary>The clinic PC: it is the one that sends the X-rays to iCloud.</summary>
        static bool IsClinic { get { var S = Settings.Current; return S != null && UsbBackup.Places(S).Any(i => UsbBackup.InICloud(UsbBackup.DirOf(S, i))); } }
        /// <summary>Edits made here go to the clinic PC.</summary>
        public static bool CanSend
        {
            get
            {
                var S = Settings.Current;
                if (S == null || S.ICloudGetOff || (TestPost == null && !ClinicSync.Linked) || IsClinic) return false;
                if (ICloudGet.Ready) return true;
                lock (L) return St().Sender;                  // just started: the clinic's list isn't read yet
            }
        }
        public static int Waiting { get { lock (L) return St().Out.Count; } }
        public static int ClashCount { get { lock (L) return St().Clashes.Count; } }

        // ------------------------------------------------------------------ the fields
        static readonly string[] Look = { "Style", "Filter", "Invert", "Brightness", "Contrast", "Gamma", "Sharpen", "LowDose" };
        static readonly string[] All = new[] { "Rotation", "FlipH", "Teeth", "Note", "Marks" }.Concat(Look).ToArray();

        internal static string Get(XImage x, string f)
        {
            switch (f)
            {
                case "Rotation": return Settings.Norm(x.Rotation).ToString();
                case "FlipH": return x.FlipH ? "1" : "0";
                case "Invert": return x.Invert ? "1" : "0";
                case "Teeth": return (x.Teeth ?? "").Trim();
                case "Note": return (x.Note ?? "").Trim();
                case "Marks": return x.Marks == null || x.Marks.Count == 0 ? "" : Js().Serialize(x.Marks);
                case "Style": return x.Style.ToString();
                case "Filter": return x.Filter.ToString();
                case "Brightness": return x.Brightness.ToString();
                case "Contrast": return x.Contrast.ToString();
                case "Gamma": return x.Gamma.ToString();
                case "Sharpen": return x.Sharpen.ToString();
                case "LowDose": return x.LowDose.ToString();
            }
            return "";
        }

        /// <summary>False when the value makes no sense for that field (nothing is changed then).</summary>
        internal static bool Put(XImage x, string f, string v)
        {
            v = v ?? "";
            if (f == "Note") { x.Note = v; return true; }
            if (f == "Teeth") { x.Teeth = v; return true; }
            if (f == "Marks") { try { x.Marks = v == "" ? new List<Mark>() : Js().Deserialize<List<Mark>>(v); return x.Marks != null; } catch { return false; } }
            int n; if (!int.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n)) return false;
            Func<int, int, bool> ok = (a, b) => n >= a && n <= b;
            switch (f)
            {
                case "Rotation": if (!ok(0, 270) || n % 90 != 0) return false; x.Rotation = n; return true;
                case "FlipH": x.FlipH = n == 1; return true;
                case "Invert": x.Invert = n == 1; return true;
                case "Style": if (!ok(-1, 20)) return false; x.Style = n; return true;
                case "Filter": if (!ok(0, 20)) return false; x.Filter = n; return true;
                case "Brightness": if (!ok(-100, 100)) return false; x.Brightness = n; return true;
                case "Contrast": if (!ok(-100, 100)) return false; x.Contrast = n; return true;
                case "Gamma": if (!ok(10, 300)) return false; x.Gamma = n; return true;
                case "Sharpen": if (!ok(0, 3)) return false; x.Sharpen = n; return true;
                case "LowDose": if (!ok(0, 2)) return false; x.LowDose = n; return true;
            }
            return false;
        }

        static bool Same(string f, string a, string b)
        {
            a = (a ?? "").Replace("\r\n", "\n").Trim(); b = (b ?? "").Replace("\r\n", "\n").Trim();
            if (a == b) return true;
            return f == "Teeth" && Teeth.Parse(a).OrderBy(t => t).SequenceEqual(Teeth.Parse(b).OrderBy(t => t));
        }

        // ------------------------------------------------------------------ the PC outside the clinic: collect
        /// <summary>The X-ray before it is saved here, or null when edits don't go to the clinic from this PC.</summary>
        public static XImage Before(string id) { try { return CanSend ? Store.Lib.GetImage(id) : null; } catch { return null; } }

        /// <summary>An X-ray was changed here. Only X-rays the clinic has too are sent, about 20 seconds after the last change.</summary>
        public static void Record(XImage was, XImage now)
        {
            if (was == null || now == null || string.IsNullOrEmpty(was.PatientId)) return;
            try
            {
                string file = Path.GetFileName(was.File ?? ""); if (file == "") return;
                var d = new Dictionary<string, string[]>();
                foreach (var f in All) { string a = Get(was, f), b = Get(now, f); if (!Same(f, a, b)) d[f] = new[] { a, b }; }
                if (d.Count == 0) return;
                string x = IdAtClinic(file);
                if (x == null) return;                                   // this PC's own X-ray: the clinic doesn't have it
                lock (L) { Queue(x, file, d); Save(); due = DateTime.Now.AddSeconds(20); }
                Tell();
            }
            catch (Exception ex) { Log.Write("Edit for the clinic not kept", ex); }
        }

        /// <summary>null = the clinic doesn't have this X-ray, "" = its list isn't read yet.</summary>
        static string IdAtClinic(string file)
        {
            var s = ICloudGet.Snap; if (s == null) return "";
            var i = s.Images.FirstOrDefault(q => q.X != null && string.Equals(Path.GetFileName(q.X.File ?? ""), file, StringComparison.OrdinalIgnoreCase));
            return i == null ? null : i.X.Id;
        }

        static void Queue(string x, string file, Dictionary<string, string[]> d)
        {
            var S = St();
            var e = S.Out.LastOrDefault(o => string.Equals(o.F, file, StringComparison.OrdinalIgnoreCase));
            if (e == null || e.Tried) S.Out.Add(e = new Edit { Id = Guid.NewGuid().ToString("N"), X = x, F = file, D = new Dictionary<string, string[]>() });
            foreach (var k in d)
            {
                string[] had; string first = e.D.TryGetValue(k.Key, out had) ? had[0] : k.Value[0];
                if (Same(k.Key, first, k.Value[1])) e.D.Remove(k.Key);   // put back before it was sent
                else e.D[k.Key] = new[] { first, k.Value[1] };
                foreach (var c in S.Clashes) if (c.F == file) c.D.Remove(k.Key);      // a new edit of the same thing: the old question is over
                if (x != "") Show(x, k.Key, k.Value[1], "");
            }
            S.Clashes.RemoveAll(c => c.D.Count == 0);
            if (e.D.Count == 0) S.Out.Remove(e);
        }

        static void Show(string x, string field, string value, string done)
        {
            var S = St(); S.Shown.RemoveAll(s => s.X == x && s.Field == field);
            S.Shown.Add(new Shown { X = x, Field = field, Value = value, Done = done });
        }

        /// <summary>The clinic's list is up to a day old: what was sent since is shown on top of it, until a newer list has it.</summary>
        public static void Overlay(UsbBackup.Snapshot snap)
        {
            if (snap == null) return;
            lock (L)
            {
                var S = St(); if (S.Shown.Count == 0) return;
                int n = S.Shown.RemoveAll(s => !string.IsNullOrEmpty(s.Done) && string.CompareOrdinal(snap.Made ?? "", s.Done) > 0);
                if (n > 0) Save();
                foreach (var g in S.Shown.GroupBy(s => s.X)) { var i = snap.Images.FirstOrDefault(q => q.X != null && q.X.Id == g.Key); if (i != null) foreach (var s in g) Put(i.X, s.Field, s.Value); }
            }
        }

        // ------------------------------------------------------------------ the road
        public static void Start()
        {
            if (timer != null) return;
            due = DateTime.Now.AddSeconds(60);
            timer = new System.Threading.Timer(_ => { if (DateTime.Now >= due) RunNow(); }, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }
        /// <summary>The clinic app says an edit or an answer is waiting.</summary>
        public static void Soon() { due = DateTime.Now; }

        public static Task RunNow()
        {
            if (Interlocked.Exchange(ref running, 1) == 1) return Task.FromResult(0);
            return Task.Run(() =>
            {
                try
                {
                    due = DateTime.Now.AddMinutes(10);
                    bool again = Pass(); var soon = DateTime.Now.AddSeconds(again ? 60 : 600); if (due > soon) due = soon;
                }
                catch (Exception ex) { Log.Write("Edits between the X-ray PCs", ex); }        // tried again in 10 minutes
                finally { Interlocked.Exchange(ref running, 0); }
            });
        }

        static Dictionary<string, object> Post(Dictionary<string, object> body)
        {
            string json = Js().Serialize(body), text;
            if (TestPost != null) text = TestPost(json);
            else
                using (var req = new HttpRequestMessage(HttpMethod.Post, "https://app.elhattab.online/_xr/edits"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ClinicSync.TokenNow());
                    req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                    var res = http.SendAsync(req).GetAwaiter().GetResult();
                    if (!res.IsSuccessStatusCode) throw new Exception("the clinic app answered " + (int)res.StatusCode);
                    text = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                }
            return Js().Deserialize<Dictionary<string, object>>(text);
        }

        static IEnumerable<Dictionary<string, object>> Rows(Dictionary<string, object> r, string key) { object v; return r != null && r.TryGetValue(key, out v) && v is System.Collections.IEnumerable && !(v is string) ? ((System.Collections.IEnumerable)v).OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>(); }
        static string Str(Dictionary<string, object> r, string key) { object v; return r.TryGetValue(key, out v) && v != null ? v.ToString() : ""; }

        /// <summary>One round. True when something waits and should be tried again soon.</summary>
        internal static bool Pass()
        {
            if (TestPost == null && !ClinicSync.Linked) return false;
            bool clinic = IsClinic, wait = false;
            for (int round = 0; round < 20; round++)
            {
                List<Edit> send; List<string> seen; List<Dictionary<string, object>> acks;
                lock (L)
                {
                    var S = St();
                    if (ICloudGet.Ready != S.Sender && (ICloudGet.Ready || clinic)) { S.Sender = ICloudGet.Ready; Save(); }
                    if (ICloudGet.Ready)                                     // edits kept before the clinic's list was read
                        foreach (var e in S.Out.Where(o => o.X == "").ToList()) { e.X = IdAtClinic(e.F); if (e.X == null) S.Out.Remove(e); else foreach (var k in e.D) Show(e.X, k.Key, k.Value[1], ""); }
                    send = S.Out.Where(o => !o.Sent && o.X != "").Take(20).ToList();
                    seen = S.Seen.Take(50).ToList(); acks = S.Acks.Take(50).ToList();
                    if (!clinic && send.Count == 0 && seen.Count == 0 && acks.Count == 0 && S.Out.Count == 0) return false;      // nothing to say or to wait for
                    if (send.Count > 0) { foreach (var e in send) e.Tried = true; Save(); }
                }
                var r = Post(new Dictionary<string, object> {
                    { "send", send.Select(e => new Dictionary<string, object> { { "id", e.Id }, { "x", e.X }, { "f", e.F }, { "d", e.D } }).ToList() },
                    { "seen", seen }, { "done", acks }, { "pull", clinic } });
                if (r == null || !r.ContainsKey("edits")) throw new Exception("the clinic app sent an answer this PC can't read");
                object g; var got = r.TryGetValue("got", out g) && g is System.Collections.IEnumerable ? ((System.Collections.IEnumerable)g).Cast<object>().Select(o => "" + o).ToList() : new List<string>();
                bool told = false; int more = 0;
                lock (L)
                {
                    var S = St();
                    S.Seen.RemoveAll(seen.Contains); S.Acks.RemoveAll(acks.Contains);
                    foreach (var e in send)
                        if (got.Contains(e.Id)) e.Sent = true;
                        else { S.Out.Remove(e); S.Shown.RemoveAll(s => s.X == e.X && e.D.ContainsKey(s.Field)); told = true; Log.Write("Edit of X-ray " + e.X + " was too big for the clinic app and not sent: " + string.Join(", ", e.D.Keys)); }
                    foreach (var a in Rows(r, "answers")) { Answered(S, a); told = true; more++; }
                    Save();
                }
                if (told || send.Count > 0) Tell();
                if (clinic) foreach (var e in Rows(r, "edits")) { bool? did = Apply(e); if (did == null) wait = true; else if (did.Value) more++; }
                if (more == 0 && send.Count < 20) return wait;               // otherwise report at once what was done
            }
            return true;
        }

        static void Answered(State S, Dictionary<string, object> a)
        {
            string id = Str(a, "id"); if (!S.Seen.Contains(id)) S.Seen.Add(id);
            var e = S.Out.FirstOrDefault(o => o.Id == id); if (e == null) return;
            S.Out.Remove(e);
            object c; var clash = a.TryGetValue("clash", out c) ? c as Dictionary<string, object> : null;
            bool gone = Str(a, "gone") == "True"; string now = Store.Now();
            if (gone) Log.Write("The clinic PC no longer has X-ray " + e.X + ": the edit wasn't applied");
            foreach (var k in e.D)
            {
                var shown = S.Shown.FirstOrDefault(s => s.X == e.X && s.Field == k.Key);
                bool later = S.Out.Any(o => o.X == e.X && o.D.ContainsKey(k.Key));       // edited again meanwhile: that one decides
                if (clash != null && clash.ContainsKey(k.Key))
                {
                    if (later) continue;
                    string theirs = "" + clash[k.Key];
                    var q = S.Clashes.FirstOrDefault(o => o.X == e.X); if (q == null) S.Clashes.Add(q = new Clash { X = e.X, F = e.F, D = new Dictionary<string, string[]>() });
                    q.D[k.Key] = new[] { theirs, k.Value[1] };
                    Show(e.X, k.Key, theirs, now);
                    PutInList(e.X, k.Key, theirs);
                }
                else if (gone) S.Shown.Remove(shown);
                else if (shown != null && !later) shown.Done = now;
            }
        }
        static void PutInList(string x, string field, string v) { var s = ICloudGet.Snap; var i = s == null ? null : s.Images.FirstOrDefault(q => q.X != null && q.X.Id == x); if (i != null) Put(i.X, field, v); }

        // ------------------------------------------------------------------ the clinic PC: apply
        /// <summary>True = done (an answer is kept for the sender), false = answered before, null = later (open in the viewer, or KP Dental's data can't be reached).</summary>
        internal static bool? Apply(Dictionary<string, object> e)
        {
            string id = Str(e, "id"), x = Str(e, "x"), f = Str(e, "f");
            lock (L) if (St().Acks.Any(a => Str(a, "id") == id)) return false;
            if (InUse(x)) return null;
            try
            {
                var clash = new Dictionary<string, string>(); var old = new Dictionary<string, string[]>();
                var img = Store.GetImage(x);
                bool gone = img == null || !string.Equals(Path.GetFileName(img.File ?? ""), f, StringComparison.OrdinalIgnoreCase);
                object o; var d = e.TryGetValue("d", out o) ? o as Dictionary<string, object> : null;
                if (!gone && d != null)
                {
                    foreach (var k in d)
                    {
                        var v = k.Value is System.Collections.IEnumerable && !(k.Value is string) ? ((System.Collections.IEnumerable)k.Value).Cast<object>().Select(q => "" + q).ToArray() : null;
                        if (v == null || v.Length != 2 || !All.Contains(k.Key)) continue;
                        string cur = Get(img, k.Key);
                        if (Same(k.Key, cur, v[1])) continue;                                  // already so
                        if (!Same(k.Key, cur, v[0])) { clash[k.Key] = cur; continue; }         // changed here too: the clinic's stays
                        var marks = img.Marks;
                        if (Put(img, k.Key, v[1])) old[k.Key] = new[] { cur, v[1] }; else img.Marks = marks;
                    }
                    if (old.Count > 0) Store.Update(img);
                }
                lock (L)
                {
                    var S = St();
                    S.Acks.Add(new Dictionary<string, object> { { "id", id }, { "clash", clash }, { "gone", gone } });
                    if (old.Count > 0) { S.Applied.Add(new Past { At = Store.Now(), X = x, D = old }); if (S.Applied.Count > 500) S.Applied.RemoveRange(0, S.Applied.Count - 500); }
                    Save();
                }
                Log.Write("Edit from another PC, X-ray " + x + ": " + (gone ? "not here any more" : (old.Count > 0 ? "applied " + string.Join(", ", old.Keys) : "nothing to change") + (clash.Count > 0 ? "; kept the clinic's " + string.Join(", ", clash.Keys) : "")));
                return true;
            }
            catch (Exception ex) { Log.Write("Edit from another PC waits", ex); return null; }
        }

        // ------------------------------------------------------------------ both changed it: ask
        /// <summary>The line at the top of the window, or null.</summary>
        public static string Question { get { int n = ClashCount; return n == 0 ? null : "The clinic also changed " + (n == 1 ? "an X-ray" : n + " X-rays") + " you edited, so the clinic's version was kept. Click here to choose."; } }

        static string Group(string f) { return f == "Rotation" || f == "FlipH" ? "turn" : f == "Teeth" ? "teeth" : f == "Note" ? "note" : f == "Marks" ? "drawings" : "look (brightness, style)"; }

        public static void AskAll(System.Windows.Forms.IWin32Window owner)
        {
            List<Clash> all; lock (L) all = St().Clashes.ToList();
            foreach (var c in all)
                foreach (var g in c.D.Keys.ToList().GroupBy(Group).ToList())
                {
                    var s = ICloudGet.Snap; var i = s == null ? null : s.Images.FirstOrDefault(q => q.X != null && q.X.Id == c.X); var p = i == null ? null : s.Patients.FirstOrDefault(q => q.Id == i.X.PatientId);
                    string which = (p == null ? "X-ray " + c.X : p.Name) + (i == null || i.X.TakenAt == DateTime.MinValue ? "" : ", " + i.X.TakenAt.ToString("d MMM yyyy")) + ": the " + g.Key;
                    if (g.Key == "teeth") which += ". Clinic: " + Or(c.D["Teeth"][0]) + ". Yours: " + Or(c.D["Teeth"][1]);
                    const string keep = "Keep the clinic's", mine = "Use mine";
                    string pick = Ask.Choice(owner, "Changed on both PCs", which, new[] { keep, mine });
                    if (pick == null) return;                                   // asked again at the next click
                    Choose(c, g.ToList(), pick == mine);
                }
        }
        static string Or(string s) { return string.IsNullOrEmpty(s) ? "none" : s; }

        internal static void Choose(Clash c, List<string> fields, bool mine)
        {
            lock (L)
            {
                var S = St(); var d = fields.Where(c.D.ContainsKey).ToDictionary(f => f, f => c.D[f]);
                foreach (var f in fields) c.D.Remove(f);
                if (mine) { Queue(c.X, c.F, d); foreach (var k in d) PutInList(c.X, k.Key, k.Value[1]); due = DateTime.Now; }
                S.Clashes.RemoveAll(q => q.D.Count == 0); Save();
            }
            Tell();
        }
        internal static List<Clash> Clashes { get { lock (L) return St().Clashes.ToList(); } }
    }
}
