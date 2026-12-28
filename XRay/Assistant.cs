using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ElhattabXRay
{
    /// <summary>One thing the assistant found, in the X-ray file's own pixels (so it stays put when the X-ray is turned).</summary>
    public class AiFinding
    {
        public string Kind;            // endo, lesion, void, overhang, model (his trained eye)
        public string Text;            // what to show
        public Color Color;
        public PointF Crown, Tip, Apex; // endo: filling from Crown to Tip, root apex (Empty when not found)
        public bool HasApex;
        public PointF Center; public float Radius;   // lesion circle
        public double Gap;             // mm from filling tip to apex
        public RectangleF Box;         // model: the box he drew, in file pixels
        public string Label = "";      // model: what it is (a teach-pen name)
        public double Score;           // model: how sure, after his book check
        public string Note = "";       // what his book says to watch for here
    }

    public class AiReport
    {
        public string ImageId;
        public List<AiFinding> Findings = new List<AiFinding>();
        public string Jaw = "", Side = "";          // "Upper"/"Lower", "Right"/"Left" (patient's)
        public double JawSure, SideSure;
        public int Learned;                          // labelled X-rays it learned from
        public double Accuracy;                      // how often it was right on those (leave-one-out)
        public double Noise;
        public double Difficulty;                    // 0 easy … 10 very tricky
        public string Tooth = "", ToothType = "";     // e.g. "46 / 47", "Molar"
        public OnlineBrain.Place Online;
        public Brain.Read Trained;                    // what his own trained brain said (when it's sure)              // what the online brain said about where it is
        public int MainTooth;                         // the main tooth to label with one click (online or offline)
        public List<string> Reasons = new List<string>();   // how he worked out where it is
        public List<string> Why = new List<string>();  // what made it tricky
        public string Level { get { return Difficulty < 3 ? "Easy" : Difficulty < 6 ? "Moderate" : "Tricky"; } }
        public string Summary()
        {
            var l = new List<string>();
            if (Jaw != "") l.Add((Jaw + " " + Side).Trim());
            int e = Findings.Count(f => f.Kind == "endo"), les = Findings.Count(f => f.Kind == "lesion"), mo = Findings.Count(f => f.Kind == "model");
            if (e > 0) l.Add(e + (e == 1 ? " root filling" : " root fillings"));
            if (les > 0) l.Add(les + " dark area" + (les == 1 ? "" : "s") + " to check");
            if (mo > 0) l.Add(mo + " possible finding" + (mo == 1 ? "" : "s"));
            return l.Count == 0 ? "Nothing to flag" : string.Join(" · ", l);
        }
    }

    /// <summary>The offline AI assistant. Everything runs on this PC; nothing is sent anywhere.
    /// It tunes each picture to its own grain, suggests upper/lower and right/left (learned from the doctor's own
    /// labelled X-rays and corrections), checks the length of root fillings and looks for dark areas at the root tips.
    /// Everything it says is a hint for the dentist to confirm.</summary>
    public static class Assistant
    {
        public static bool On { get { var s = Settings.Current; return s != null && s.AssistantOn; } }

        // ------------------------------------------------------------------ memory (what it learned)
        public class Example { public string Id; public string Jaw; public string Side; public string Feat; public bool Taught; public string Rot; public string Thumb; public int Tooth; public long At; }
        public class Memory
        {
            public List<Example> Examples = new List<Example>();
            public Dictionary<string, double> Noise = new Dictionary<string, double>();          // image id -> grain level
            public Dictionary<string, int> StyleVotes = new Dictionary<string, int>();           // "bucket:style" -> count
            public double LesionZ = 1.6;                 // how dark (in local spread) an area must be to be flagged
            public double ShortMm = 2.0;                 // gap counted as "short"
            public int Right, Wrong;                     // feedback count
            public double VoidK = 0.45;                  // how much darker a gap in a filling must be
            public double OverhangMm = 0.3;              // how far a spur must stick out
            public List<string> Notes = new List<string>();              // things the doctor asked Hataba to remember
            public Dictionary<string, string> Answers = new Dictionary<string, string>();   // taught question -> answer
            public string CallMe;                        // how Hataba addresses the doctor
            public long Updated;                         // last time the doctor taught him something on this PC
            public Dictionary<string, string> Places = new Dictionary<string, string>();   // image id|turn -> the online brain's answer (shared, so no PC asks twice)
            public double[] KpXtX = new double[64];      // running sums for learning KP's picture processing
            public double[] KpXty = new double[8];
            public double KpYY; public long KpPx;
            public List<string> KpUsed = new List<string>();
            public long Born;                            // when this memory started (after "forget")
            public string Machine;
            public Dictionary<string, double> FindConf = new Dictionary<string, double>();   // trained eye: how much stricter per finding (from ✓/✗)
        }
        static Memory mem;
        static readonly object gate = new object();
        static string FilePath { get { return Path.Combine(Settings.Dir, "assistant.json"); } }
        public static Memory Mem
        {
            get
            {
                lock (gate)
                {
                    if (mem != null) return mem;
                    try { if (File.Exists(FilePath)) mem = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Memory>(File.ReadAllText(FilePath)); }
                    catch (Exception ex) { Log.Write("Assistant memory could not be read", ex); }
                    if (mem == null) mem = new Memory();
                    if (mem.Examples == null) mem.Examples = new List<Example>();
                    if (mem.Noise == null) mem.Noise = new Dictionary<string, double>();
                    if (mem.StyleVotes == null) mem.StyleVotes = new Dictionary<string, int>();
                    if (mem.Notes == null) mem.Notes = new List<string>();
                    if (mem.KpXtX == null || mem.KpXtX.Length != 64) mem.KpXtX = new double[64];
                    if (mem.KpXty == null || mem.KpXty.Length != 8) mem.KpXty = new double[8];
                    if (mem.KpUsed == null) mem.KpUsed = new List<string>();
                    if (mem.Answers == null) mem.Answers = new Dictionary<string, string>();
                    if (mem.VoidK <= 0) mem.VoidK = 0.45; if (mem.OverhangMm <= 0) mem.OverhangMm = 0.3;
                    return mem;
                }
            }
        }
        static DateTime lastSave = DateTime.MinValue; static bool dirty;
        public static void Save(bool now = false)
        {
            dirty = true;
            if (mem != null) mem.Updated = DateTime.UtcNow.Ticks;
            if (!now && (DateTime.Now - lastSave).TotalSeconds < 20) return;
            lock (gate)
            {
                try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(Mem)); lastSave = DateTime.Now; dirty = false; }
                catch (Exception ex) { Log.Write("Assistant memory could not be saved", ex); }
            }
            System.Threading.Tasks.Task.Run(() => Sync());       // share it with the other PCs
        }
        public static void Flush() { if (dirty) Save(true); }
        public static void Forget()
        {
            lock (gate) { mem = new Memory { Born = DateTime.UtcNow.Ticks }; }
            models = null; Save(true);
            // tell the other PCs to forget too
            try { var d = SharedDir; if (d != null) File.WriteAllText(Path.Combine(d, "reset.txt"), DateTime.UtcNow.Ticks.ToString()); } catch { }
            System.Threading.Tasks.Task.Run(() => Sync());
        }

        // ------------------------------------------------------------------ one memory for every PC in the clinic
        /// <summary>The clinic's shared folder (next to KP Dental's data, which every PC can reach).</summary>
        internal static string SharedDir
        {
            get
            {
                try
                {
                    var kp = Store.Lib as KpLibrary;
                    if (kp == null || string.IsNullOrEmpty(kp.Root) || !Directory.Exists(kp.Root)) return null;
                    var d = Path.Combine(kp.Root, ".elhattab", "hataba");
                    Directory.CreateDirectory(d);
                    return d;
                }
                catch { return null; }
            }
        }

        public static string SyncState = "";
        public static volatile bool StudyFast;
        static readonly object syncGate = new object();

        /// <summary>Shares what Hataba learned on this PC and takes in what he learned on the others.
        /// Each PC writes only its own file, so two PCs never overwrite each other.</summary>
        public static void Sync()
        {
            if (!System.Threading.Monitor.TryEnter(syncGate)) return;
            try
            {
                var dir = SharedDir;
                if (dir == null) { SyncState = "Only on this PC (the clinic's shared KP folder isn't reachable)."; return; }
                var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                long reset = 0; try { var rf = Path.Combine(dir, "reset.txt"); if (File.Exists(rf)) long.TryParse(File.ReadAllText(rf).Trim(), out reset); } catch { }
                string me = Environment.MachineName;
                int pcs = 1;
                var others = new List<Memory>();
                foreach (var file in Directory.GetFiles(dir, "*.json"))
                {
                    if (string.Equals(Path.GetFileNameWithoutExtension(file), me, StringComparison.OrdinalIgnoreCase)) continue;
                    try { var o = js.Deserialize<Memory>(File.ReadAllText(file)); if (o != null && Math.Max(o.Updated, o.Born) >= reset) { others.Add(o); pcs++; } }
                    catch (Exception ex) { Log.Write("Hataba memory from " + Path.GetFileName(file) + " could not be read", ex); }
                }
                lock (gate)
                {
                    var m = Mem;
                    if (reset > 0 && Math.Max(m.Born, m.Updated) < reset) { mem = m = new Memory { Born = reset }; }
                    foreach (var o in others) Merge(m, o);
                    m.Machine = me;
                    models = null;
                    File.WriteAllText(Path.Combine(dir, me + ".json"), js.Serialize(m));
                    File.WriteAllText(FilePath, js.Serialize(m));
                    dirty = false; lastSave = DateTime.Now;
                }
                try { var kl = Store.Lib as KpLibrary; if (kl != null) kl.SyncExtras(dir); } catch (Exception eex) { Log.Write("X-ray settings could not be shared", eex); }
                try { Settings.SyncShared(dir); } catch (Exception sex) { Log.Write("Settings could not be shared", sex); }
                try { OnlineBrain.SyncKeys(dir); } catch (Exception kex) { Log.Write("Online brain keys could not be shared", kex); }
                SyncState = "Shared by " + pcs + (pcs == 1 ? " PC" : " PCs") + " through the clinic's KP folder · last sync " + DateTime.Now.ToString(Settings.TimeFormat);
            }
            catch (Exception ex) { Log.Write("Hataba memory could not be shared", ex); SyncState = "Couldn't reach the shared folder just now."; }
            finally { System.Threading.Monitor.Exit(syncGate); }
        }

        static void Merge(Memory m, Memory o)
        {
            if (o.Examples != null)
                foreach (var e in o.Examples)
                {
                    var mine = m.Examples.FirstOrDefault(x => x.Id == e.Id);
                    if (mine == null) m.Examples.Add(e);
                    else if ((e.Taught && !mine.Taught) || (e.Taught == mine.Taught && e.At > mine.At)) { m.Examples.Remove(mine); m.Examples.Add(e); }   // the latest lesson wins
                }
            if (o.Places != null) { if (m.Places == null) m.Places = new Dictionary<string, string>(); foreach (var kv in o.Places) if (!m.Places.ContainsKey(kv.Key)) m.Places[kv.Key] = kv.Value; }
            if (o.Noise != null) foreach (var kv in o.Noise) if (!m.Noise.ContainsKey(kv.Key)) m.Noise[kv.Key] = kv.Value;
            if (o.StyleVotes != null) foreach (var kv in o.StyleVotes) { int c; m.StyleVotes.TryGetValue(kv.Key, out c); m.StyleVotes[kv.Key] = Math.Max(c, kv.Value); }
            m.Right = Math.Max(m.Right, o.Right); m.Wrong = Math.Max(m.Wrong, o.Wrong);
            if (o.KpPx > m.KpPx && o.KpXtX != null && o.KpXtX.Length == 64 && o.KpXty != null && o.KpXty.Length == 8)
            { m.KpXtX = o.KpXtX; m.KpXty = o.KpXty; m.KpYY = o.KpYY; m.KpPx = o.KpPx; m.KpUsed = o.KpUsed ?? new List<string>(); }
            bool newer = o.Updated > m.Updated;
            if (o.Answers != null) foreach (var kv in o.Answers) if (newer || !m.Answers.ContainsKey(kv.Key)) m.Answers[kv.Key] = kv.Value;
            if (newer)
            {
                // the latest corrections win: thresholds, notes, name
                if (o.LesionZ > 0) m.LesionZ = o.LesionZ; if (o.ShortMm > 0) m.ShortMm = o.ShortMm;
                if (o.VoidK > 0) m.VoidK = o.VoidK; if (o.OverhangMm > 0) m.OverhangMm = o.OverhangMm;
                if (o.Notes != null) m.Notes = o.Notes.ToList();
                if (!string.IsNullOrEmpty(o.CallMe)) m.CallMe = o.CallMe;
                m.Updated = o.Updated;
            }
        }

        // ------------------------------------------------------------------ 1. picture tuning
        static double TypicalNoise()
        {
            List<double> v; lock (gate) v = Mem.Noise.Values.ToList();
            if (v.Count < 5) return 0;
            v.Sort(); return v[v.Count / 2];
        }

        /// <summary>Grain-removal strength for a picture with this grain (Enhance calls it).</summary>
        public static double CleanFor(double noise)
        {
            if (!On || !Settings.Current.AssistantTune) return 2.0;
            double t = TypicalNoise();
            if (t <= 0) return 2.0;
            double r = Math.Max(0.7, Math.Min(1.7, noise / t));
            return 2.0 * Math.Pow(r, 0.45);           // grainier pictures are cleaned harder, clean ones keep more detail
        }

        public static void NoteNoise(string imageId, double noise)
        {
            if (string.IsNullOrEmpty(imageId) || noise <= 0) return;
            lock (gate) Mem.Noise[imageId] = Math.Round(noise, 5);
            Save();
        }

        static string Bucket(double noise)
        {
            double t = TypicalNoise(); if (t <= 0) return "m";
            double r = noise / t; return r < 0.85 ? "low" : r > 1.25 ? "high" : "m";
        }

        /// <summary>The doctor chose a style for this X-ray: remember it for pictures with similar grain.</summary>
        public static void NoteStyle(string imageId, int style)
        {
            double n; bool has; lock (gate) has = Mem.Noise.TryGetValue(imageId ?? "", out n);
            if (string.IsNullOrEmpty(imageId) || !has || style < 0) return;
            string k = Bucket(n) + ":" + style;
            lock (gate) { int c; Mem.StyleVotes.TryGetValue(k, out c); Mem.StyleVotes[k] = c + 1; }
            Save();
        }

        /// <summary>The style the doctor usually picks for pictures like this one, or -1.</summary>
        public static int StyleFor(XImage x)
        {
            if (!On || !Settings.Current.AssistantTune || x == null) return -1;
            lock (gate)
            {
                double n; if (!Mem.Noise.TryGetValue(x.Id ?? "", out n)) return -1;
                string b = Bucket(n);
                int best = -1, bestC = 0, total = 0;
                for (int s = 0; s < 3; s++) { int c; Mem.StyleVotes.TryGetValue(b + ":" + s, out c); total += c; if (c > bestC) { best = s; bestC = c; } }
                return total >= 3 && bestC * 10 >= total * 6 ? best : -1;
            }
        }

        // ------------------------------------------------------------------ 2. upper/lower, right/left (learned)
        const int GW = 8, GH = 11, CW = 3, CH = 4, Bins = 8;

        /// <summary>A small description of the picture's layout (brightness grid + edge directions), raw orientation.</summary>
        public static float[] Features(GrayImage g)
        {
            if (g == null || g.W < 32 || g.H < 32) return null;
            bool tr = g.W > g.H;                     // same shape for every picture: tall
            int W = tr ? g.H : g.W, H = tr ? g.W : g.H;
            Func<int, int, float> px = (x, y) => { int sx = tr ? y : x, sy = tr ? x : y; int i = sy * g.W + sx; return g.Mask != null && g.Mask[i] ? 0.5f : g.Px[i] / 255f; };
            int sw = 32, shh = 44;
            var s = new float[sw * shh];
            for (int y = 0; y < shh; y++)
                for (int x = 0; x < sw; x++)
                {
                    int x0 = x * W / sw, x1 = Math.Max(x0 + 1, (x + 1) * W / sw), y0 = y * H / shh, y1 = Math.Max(y0 + 1, (y + 1) * H / shh);
                    double t = 0; int c = 0;
                    for (int yy = y0; yy < y1; yy += 3) for (int xx = x0; xx < x1; xx += 3) { t += px(xx, yy); c++; }
                    s[y * sw + x] = (float)(t / Math.Max(1, c));
                }
            var f = new List<float>();
            for (int gy = 0; gy < GH; gy++)
                for (int gx = 0; gx < GW; gx++)
                {
                    double t = 0; int c = 0;
                    for (int y = gy * shh / GH; y < (gy + 1) * shh / GH; y++) for (int x = gx * sw / GW; x < (gx + 1) * sw / GW; x++) { t += s[y * sw + x]; c++; }
                    f.Add((float)(t / Math.Max(1, c)));
                }
            var hog = new float[CW * CH * Bins];
            for (int y = 1; y < shh - 1; y++)
                for (int x = 1; x < sw - 1; x++)
                {
                    float gx = s[y * sw + x + 1] - s[y * sw + x - 1], gy = s[(y + 1) * sw + x] - s[(y - 1) * sw + x];
                    double mag = Math.Sqrt(gx * gx + gy * gy); if (mag < 1e-4) continue;
                    double ang = Math.Atan2(gy, gx); if (ang < 0) ang += Math.PI;          // unsigned direction
                    int b = Math.Min(Bins - 1, (int)(ang / Math.PI * Bins));
                    int cx = Math.Min(CW - 1, x * CW / sw), cy = Math.Min(CH - 1, y * CH / shh);
                    hog[(cy * CW + cx) * Bins + b] += (float)mag;
                }
            // normalise each part
            Norm(f, 0, f.Count);
            var hl = hog.ToList(); Norm(hl, 0, hl.Count);
            f.AddRange(hl.Select(v => v * 1.2f));
            double r; char cr = CrownFinder.Find(g, out r);
            f.Add(cr == 'R' ? 1.5f : 0f); f.Add(cr == 'B' ? 1.5f : 0f); f.Add(tr ? 1f : 0f);
            return f.ToArray();
        }

        static void Norm(List<float> v, int a, int b)
        {
            double m = 0, q = 0; int n = b - a;
            for (int i = a; i < b; i++) m += v[i]; m /= n;
            for (int i = a; i < b; i++) q += (v[i] - m) * (v[i] - m);
            double sd = Math.Sqrt(q / n) + 1e-6;
            for (int i = a; i < b; i++) v[i] = (float)((v[i] - m) / sd / Math.Sqrt(n));
        }

        static string Enc(float[] f) { var b = new byte[f.Length * 4]; Buffer.BlockCopy(f, 0, b, 0, b.Length); return Convert.ToBase64String(b); }
        static float[] Dec(string s) { try { var b = Convert.FromBase64String(s); var f = new float[b.Length / 4]; Buffer.BlockCopy(b, 0, f, 0, b.Length); return f; } catch { return null; } }

        public static void JawSide(string teeth, out string jaw, out string side)
        {
            jaw = side = "";
            var t = Teeth.Parse(teeth); if (t.Count == 0) return;
            Func<int, int> q = n => n / 10 % 5 == 0 ? 0 : (n / 10 >= 5 ? n / 10 - 4 : n / 10);
            var qs = t.Select(q).Where(x => x >= 1 && x <= 4).Distinct().ToList(); if (qs.Count == 0) return;
            if (qs.All(x => x == 1 || x == 2)) jaw = "Upper"; else if (qs.All(x => x == 3 || x == 4)) jaw = "Lower";
            if (qs.All(x => x == 1 || x == 4)) side = "Right"; else if (qs.All(x => x == 2 || x == 3)) side = "Left";
        }

        /// <summary>A labelled X-ray: learn from it (called when one is opened, and while the app is idle).</summary>
        static string RotLabel(XImage x) { return Settings.Norm(x.Rotation) + (x.FlipH ? "f" : ""); }

        /// <summary>Learns from an X-ray: its jaw/side (from the teeth label) and, when the doctor has turned it
        /// or labelled it, how it should be turned. rotationSure: the doctor just turned it himself.</summary>
        public static void Learn(XImage x, GrayImage g, bool rotationSure = false)
        {
            if (x == null || g == null) return;
            string jaw, side; JawSide(x.Teeth, out jaw, out side);
            bool rotKnown = rotationSure || jaw != "" || x.Rotation != 0 || x.FlipH;
            string rot = rotKnown ? RotLabel(x) : "";
            lock (gate)
            {
                var old = Mem.Examples.FirstOrDefault(e => e.Id == x.Id);
                if (old != null && old.Taught) { jaw = jaw != "" ? jaw : old.Jaw; side = side != "" ? side : old.Side; }
                if (jaw == "" && side == "" && rot == "") { if (old != null && !old.Taught) { Mem.Examples.Remove(old); models = null; } return; }
                if (old != null && old.Jaw == jaw && old.Side == side && (old.Rot ?? "") == rot) return;
                var f = old != null ? Dec(old.Feat) : Features(g);
                if (f == null) return;
                if (old != null) Mem.Examples.Remove(old);
                string thumb = old != null ? old.Thumb : null;
                if (rot != "" || jaw != "")
                    try { bool dn; double su; thumb = Convert.ToBase64String(Anatomy.Thumb(g, x.Rotation, x.FlipH, out dn, out su)); } catch { }
                Mem.Examples.Add(new Example { Id = x.Id, Jaw = jaw, Side = side, Feat = Enc(f), Taught = old != null && old.Taught, Rot = rot, Thumb = thumb, Tooth = Anatomy.MainTooth(x.Teeth), At = DateTime.UtcNow.Ticks });
                models = null;
            }
            Save(rotationSure);
        }

        /// <summary>How Hataba would turn this X-ray, when he's sure: rotation (clockwise) and mirror.</summary>
        public static bool PredictTurn(GrayImage g, out int rot, out bool flip, out double sure)
        {
            rot = 0; flip = false; sure = 0;
            if (!On || g == null) return false;
            var m = ModelFor("rot");
            if (m.F.Count < 10 || m.Acc < 0.7) return false;
            var f = Features(g); if (f == null) return false;
            string y = Vote(m, f, -1, out sure);
            if (y == "" || sure < 0.7) return false;
            flip = y.EndsWith("f"); int.TryParse(y.TrimEnd('f'), out rot);
            return true;
        }

        /// <summary>What the doctor taught about this very X-ray (its teeth label, or upper/lower and right/left he told Hataba).</summary>
        public static bool TaughtJawSide(string id, out string jaw, out string side)
        {
            jaw = side = "";
            if (string.IsNullOrEmpty(id)) return false;
            lock (gate)
            {
                var e = Mem.Examples.FirstOrDefault(m => m.Id == id && m.Taught);
                if (e == null) return false;
                jaw = e.Jaw ?? ""; side = e.Side ?? "";
            }
            return jaw != "" || side != "";
        }

        /// <summary>Upper or lower jaw for an X-ray with no tooth chosen, from the X-rays the doctor labelled ("" when not sure).</summary>
        public static string GuessJaw(GrayImage g, out double sure)
        {
            sure = 0;
            if (g == null) return "";
            var m = ModelFor("jaw");
            if (m.F.Count < 12 || m.Acc < 0.65) return "";
            var f = Features(g); if (f == null) return "";
            string j = Vote(m, f, -1, out sure);
            return (j == "Upper" || j == "Lower") && sure >= 0.7 ? j : "";
        }

        /// <summary>His report card: how many X-rays he learned from and how often he's right on them.</summary>
        public static string ReportCard()
        {
            var r = ModelFor("rot"); var j = ModelFor("jaw"); var s = ModelFor("side");
            Func<Model, int, string> line = (m, need) => m.F.Count < need ? m.F.Count + " learned (needs " + need + " to start)" : m.F.Count + " learned · right " + Math.Round(100 * m.Acc) + "% of the time";
            var mm = Mem;
            return Anatomy.Report() + "\nTurning X-rays: " + line(r, 10) + "\nUpper / lower: " + line(j, 12) + "\nRight / left: " + line(s, 12)
                + "\nYour ✓/✗: " + mm.Right + " right, " + mm.Wrong + " wrong";
        }

        /// <summary>The doctor told Hataba which jaw/side this X-ray is (in chat or from his menu).</summary>
        public static void Teach(XImage x, GrayImage g, string jaw, string side)
        {
            if (x == null || g == null) return;
            lock (gate)
            {
                var old = Mem.Examples.FirstOrDefault(e => e.Id == x.Id);
                var f = old != null ? Dec(old.Feat) : Features(g);
                if (f == null) return;
                if (old != null) Mem.Examples.Remove(old);
                Mem.Examples.Add(new Example { Id = x.Id, Jaw = jaw ?? "", Side = side ?? "", Feat = Enc(f), Taught = true, At = DateTime.UtcNow.Ticks });
                models = null;
            }
            Save(true);
        }

        /// <summary>Already learned this X-ray as it is now (same labels and turn)?</summary>
        /// <summary>Examples that have the shown-way picture (for the anatomy models).</summary>
        public static List<Example> ThumbExamples() { lock (gate) return Mem.Examples.Where(e => !string.IsNullOrEmpty(e.Thumb)).ToList(); }

        public static bool UpToDate(XImage x)
        {
            string jaw, side; JawSide(x.Teeth, out jaw, out side);
            lock (gate)
            {
                var e = Mem.Examples.FirstOrDefault(o => o.Id == x.Id); if (e == null) return false;
                return (e.Rot ?? "") == RotLabel(x) && !string.IsNullOrEmpty(e.Thumb) && e.Tooth == Anatomy.MainTooth(x.Teeth) && (jaw == "" || e.Jaw == jaw) && (side == "" || e.Side == side);
            }
        }

        public static bool Knows(string imageId) { lock (gate) return Mem.Examples.Any(e => e.Id == imageId); }

        class Model { public List<float[]> F = new List<float[]>(); public List<string> Y = new List<string>(); public double Acc; }
        static Dictionary<string, Model> models;

        static Model Build(Func<Example, string> label)
        {
            var m = new Model();
            lock (gate)
                foreach (var e in Mem.Examples)
                {
                    string y = label(e); if (y == "") continue;
                    var f = Dec(e.Feat); if (f == null || (m.F.Count > 0 && f.Length != m.F[0].Length)) continue;
                    m.F.Add(f); m.Y.Add(y);
                }
            // how often it is right on the doctor's own X-rays (each one predicted from all the others)
            int ok = 0;
            for (int i = 0; i < m.F.Count; i++) { double sure; if (Vote(m, m.F[i], i, out sure) == m.Y[i]) ok++; }
            m.Acc = m.F.Count > 0 ? ok / (double)m.F.Count : 0;
            return m;
        }

        static string Vote(Model m, float[] f, int skip, out double sure)
        {
            sure = 0;
            var d = new List<KeyValuePair<double, string>>();
            for (int i = 0; i < m.F.Count; i++)
            {
                if (i == skip) continue;
                var a = m.F[i]; double s = 0; int n = Math.Min(a.Length, f.Length);
                for (int k = 0; k < n; k++) { double t = a[k] - f[k]; s += t * t; }
                d.Add(new KeyValuePair<double, string>(s, m.Y[i]));
            }
            if (d.Count == 0) return "";
            d.Sort((p, q) => p.Key.CompareTo(q.Key));
            var votes = new Dictionary<string, double>();
            int K = Math.Min(7, d.Count);
            for (int i = 0; i < K; i++) { double w = 1.0 / (0.05 + Math.Sqrt(d[i].Key)); double c; votes.TryGetValue(d[i].Value, out c); votes[d[i].Value] = c + w; }
            var best = votes.OrderByDescending(v => v.Value).First();
            sure = best.Value / votes.Values.Sum();
            return best.Key;
        }

        static Model ModelFor(string what)
        {
            Dictionary<string, Model> set; Model m;
            lock (gate)
            {
                if (models == null) models = new Dictionary<string, Model>();
                set = models; if (set.TryGetValue(what, out m)) return m;
            }
            // worked out without holding the others up (it tests every X-ray he learned); when he learns meanwhile, "models" is a new set
            m = Build(e => (what == "jaw" ? e.Jaw : what == "rot" ? e.Rot : e.Side) ?? "");
            lock (gate) set[what] = m;
            return m;
        }

        /// <summary>The online brain's answer for this X-ray, if any PC asked already.</summary>
        public static OnlineBrain.Place PlaceOf(string key)
        {
            string v; lock (gate) { if (Mem.Places == null || !Mem.Places.TryGetValue(key, out v)) return null; }
            try { return new JavaScriptSerializer().Deserialize<OnlineBrain.Place>(v); } catch { return null; }
        }
        public static void RememberPlace(string key, OnlineBrain.Place p)
        {
            lock (gate) { if (Mem.Places == null) Mem.Places = new Dictionary<string, string>(); Mem.Places[key] = new JavaScriptSerializer().Serialize(p); }
            Save();
        }

        public static int LearnedCount { get { lock (gate) return Mem.Examples.Count; } }

        // ------------------------------------------------------------------ 3 + 4. root fillings and dark areas at the root tips
        public static AiReport Analyze(XImage x, GrayImage g, double mmPerPx)
        {
            var rep = new AiReport { ImageId = x != null ? x.Id : "" };
            var S = Settings.Current;
            if (g == null) return rep;
            try
            {
                // jaw / side
                if (S.AssistantOrient)
                {
                    var f = Features(g);
                    var mj = ModelFor("jaw"); var ms = ModelFor("side");
                    rep.Learned = Math.Max(mj.F.Count, ms.F.Count);
                    double sj, ss;
                    if (f != null && mj.F.Count >= 12 && mj.Acc >= 0.65) { string j = Vote(mj, f, -1, out sj); if (sj >= 0.7) { rep.Jaw = j; rep.JawSure = sj; } }
                    if (f != null && ms.F.Count >= 12 && ms.Acc >= 0.65) { string s = Vote(ms, f, -1, out ss); if (ss >= 0.7) { rep.Side = s; rep.SideSure = ss; } }
                    rep.Accuracy = mj.F.Count >= 12 ? mj.Acc : 0;
                    // Dr. Yahia's way: crowns up/down for the jaw, the distal side for right/left, the middle tooth's shape
                    if (x != null && (x.Rotation != 0 || x.FlipH || !string.IsNullOrEmpty(x.Teeth) || turnedByDoctorOrHataba(x)))
                    {
                        var an = Anatomy.Read(g, x);
                        if (an.Jaw != "") { rep.Jaw = an.Jaw; rep.JawSure = an.JawSure; }
                        if (an.Side != "") { rep.Side = an.Side; rep.SideSure = an.SideSure; }
                        rep.Tooth = an.Teeth(); rep.ToothType = an.Type; rep.Reasons = an.Why;
                    }
                    // his own trained brain beats the rules above when it's sure
                    if (x != null && Brain.Ready)
                    {
                        var b = Brain.Look(g, x.Rotation, x.FlipH);
                        if (b.Any || b.Turn > 0)
                        {
                            rep.Trained = b;
                            if (b.Jaw != "") { rep.Jaw = b.Jaw; rep.JawSure = b.JawSure; }
                            if (b.Side != "") { rep.Side = b.Side; rep.SideSure = b.SideSure; }
                            if (b.Fdi > 0) { rep.MainTooth = b.Fdi; rep.Tooth = b.Fdi.ToString(); }
                            rep.Reasons = new List<string> { "my trained brain (" + Brain.Summary.Split('.')[0].ToLower() + ")" };
                            if (b.Turn > 0) rep.Reasons.Add("it looks like it needs turning " + b.Turn + "° clockwise");
                        }
                    }
                    // what the doctor taught on this very X-ray always wins over his guesses
                    if (x != null)
                    {
                        string tj, ts; JawSide(x.Teeth, out tj, out ts);
                        string kj, ks;
                        if (TaughtJawSide(x.Id, out kj, out ks)) { if (tj == "") tj = kj; if (ts == "") ts = ks; }
                        if (tj != "" || ts != "")
                        {
                            if (tj != "") { rep.Jaw = tj; rep.JawSure = 1; }
                            if (ts != "") { rep.Side = ts; rep.SideSure = 1; }
                            if (!string.IsNullOrEmpty(x.Teeth)) { rep.Tooth = x.Teeth; rep.MainTooth = Anatomy.MainTooth(x.Teeth); }
                            rep.Trained = null;
                            rep.Reasons = new List<string> { "you taught me this one" };
                        }
                    }
                }
                Roots(g, mmPerPx > 0 ? mmPerPx : 0.02, rep, S.AssistantEndo, S.AssistantLesion, S.AssistantVoids, S.AssistantOverhang);
                // his trained eye (Hataba_Study on Colab), each box checked against his X-ray book
                var seen = ElhattabXRay.Findings.Look(g, rep);
                foreach (var f in seen)
                    if (!(f.Label == "Periapical lesion" && rep.Findings.Any(h => h.Kind == "lesion" && Math.Abs(h.Center.X - f.Center.X) < f.Box.Width && Math.Abs(h.Center.Y - f.Center.Y) < f.Box.Height)))
                        rep.Findings.Add(f);
                if (seen.Count > 0) rep.Difficulty = Math.Min(10, rep.Difficulty + seen.Count);
            }
            catch (Exception ex) { Log.Write("Assistant could not read this X-ray", ex); }
            return rep;
        }

        static bool turnedByDoctorOrHataba(XImage x) { return true; }

        public static string JawSideText(AiReport r)
        {
            if (r.Trained != null && r.Trained.Any)
                return "🧠 " + ((r.Jaw + " " + r.Side).Trim().ToLower()) + (r.Trained.Fdi > 0 ? " · tooth " + r.Trained.Fdi : r.Trained.Pos > 0 ? " · position " + r.Trained.Pos : "") + (r.Trained.Turn > 0 ? " · turn " + r.Trained.Turn + "°" : "");
            if (r.Online != null && r.Online.Error == null && (r.Online.Jaw != "" || r.Online.Main > 0))
                return "☁ " + ((r.Online.Jaw + " " + r.Online.Side).Trim().ToLower()) + (r.Online.Main > 0 ? " · tooth " + r.Online.Main : "") + (r.Online.Turn != 0 ? " · turn " + r.Online.Turn + "°" : "") + (r.Online.Mirrored ? " · mirrored?" : "") + "  (" + Math.Round(r.Online.Sure * 100) + "% sure)";
            if (r.Tooth != "") return "Looks like " + (r.Jaw + " " + r.Side).Trim().ToLower() + " · tooth " + r.Tooth + "  (" + (int)Math.Round(100 * Math.Min(r.JawSure, r.SideSure)) + "% sure)";
            if (r.Jaw == "" && r.Side == "")
                return r.Learned < 12 ? "Upper/lower: still learning (" + r.Learned + " of 12 labelled X-rays)" : "Upper/lower: not sure on this one";
            string t = "Looks like " + ((r.Jaw + " " + r.Side).Trim()).ToLower();
            int sure = (int)Math.Round(100 * Math.Max(r.JawSure, r.SideSure));
            return t + "  (" + sure + "% · learned from " + r.Learned + ")";
        }

        static void Roots(GrayImage g, double mm, AiReport rep, bool endo, bool lesion, bool voids, bool overhang)
        {
            int k = 2, W = g.W / k, H = g.H / k, n = W * H;
            if (W < 64 || H < 64) return;
            double px = mm * k;
            // half-size working copy (masked corners = middle grey)
            var f = new float[n]; var mk = new bool[n];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float t = 0; int c = 0; bool m = false;
                    for (int dy = 0; dy < 2; dy++) for (int dx = 0; dx < 2; dx++)
                        {
                            int i = (y * 2 + dy) * g.W + x * 2 + dx;
                            if (g.Mask != null && g.Mask[i]) { m = true; continue; }
                            t += g.F != null ? g.F[i] : g.Px[i] / 255f; c++;
                        }
                    f[y * W + x] = c > 0 ? t / c : float.NaN; mk[y * W + x] = m;
                }
            float med = Pct(f, mk, 50);
            for (int i = 0; i < n; i++) if (float.IsNaN(f[i])) f[i] = med;
            f = Enhance.Gauss(f, W, H, 1.0);
            rep.Noise = 0;

            int r = Math.Max(2, (int)Math.Round(0.9 / px));
            var open = MinMax(MinMax(f, W, H, r, false), W, H, r, true);
            var th = new float[n]; for (int i = 0; i < n; i++) th[i] = f[i] - open[i];
            float hi = Pct(f, mk, 88);
            var cand = new bool[n];
            for (int i = 0; i < n; i++) cand[i] = !mk[i] && th[i] > 0.06f && f[i] > hi;
            cand = BinOpen(cand, W, H, 1);

            // where the crowns are: towards the air between/around the crowns
            float lo = Pct(f, mk, 4);
            var air = new bool[n]; for (int i = 0; i < n; i++) air[i] = !mk[i] && f[i] < lo;
            air = BinOpen(air, W, H, 3);
            double ax = 0, ay = 0; int an = 0;
            for (int i = 0; i < n; i++) if (air[i]) { ax += i % W; ay += i / W; an++; }
            double cvx = an > 50 ? ax / an - W / 2.0 : 0, cvy = an > 50 ? ay / an - H / 2.0 : 1;

            var fs = Enhance.Gauss(f, W, H, 1.5);
            var tips = new List<PointF>();
            double diff = 0; int nFill = 0;
            // picture quality
            float p5 = Pct(f, mk, 5), p95 = Pct(f, mk, 95);
            double tn = TypicalNoise(), nz = 0;
            if (g.F != null) { nz = Enhance.Noise(g.F, g.Mask, g.W, g.H); rep.Noise = nz; }
            if (tn > 0 && nz > 1.3 * tn) { diff += 2; rep.Why.Add("grainy picture"); }
            if (p95 - p5 < 0.45) { diff += 1.5; rep.Why.Add("low contrast"); }
            foreach (var comp in Components(cand, W, H))
            {
                if (comp.Count < 40) continue;
                double mx = 0, my = 0; foreach (int i in comp) { mx += i % W; my += i / W; } mx /= comp.Count; my /= comp.Count;
                double sxx = 0, syy = 0, sxy = 0;
                foreach (int i in comp) { double dx = i % W - mx, dy = i / W - my; sxx += dx * dx; syy += dy * dy; sxy += dx * dy; }
                sxx /= comp.Count; syy /= comp.Count; sxy /= comp.Count;
                double tr = sxx + syy, det = sxx * syy - sxy * sxy, l1 = tr / 2 + Math.Sqrt(Math.Max(0, tr * tr / 4 - det)), l2 = Math.Max(0, tr - l1);
                double ux = sxy, uy = l1 - sxx; if (Math.Abs(ux) + Math.Abs(uy) < 1e-9) { ux = 1; uy = 0; }
                double un = Math.Sqrt(ux * ux + uy * uy); ux /= un; uy /= un;
                double pmin = double.MaxValue, pmax = double.MinValue;
                foreach (int i in comp) { double p = (i % W - mx) * ux + (i / W - my) * uy; if (p < pmin) pmin = p; if (p > pmax) pmax = p; }
                double L = (pmax - pmin) * px, wd = 4 * Math.Sqrt(l2) * px;
                if (L < 3 || L / Math.Max(wd, 0.1) < 3.5 || wd > 2.2) continue;
                double axp = mx + ux * pmin, ayp = my + uy * pmin, bxp = mx + ux * pmax, byp = my + uy * pmax;
                if ((axp - bxp) * cvx + (ayp - byp) * cvy < 0) { var t1 = axp; axp = bxp; bxp = t1; t1 = ayp; ayp = byp; byp = t1; }   // a = crown end, b = towards the apex
                double dxn = bxp - axp, dyn = byp - ayp, dl = Math.Sqrt(dxn * dxn + dyn * dyn); dxn /= dl; dyn /= dl;
                // follow the filling to its real end (canals curve)
                double tx = bxp, ty = byp, d0x = dxn, d0y = dyn;
                var path = new List<PointF>();
                double ext = Follow(th, W, H, px, ref tx, ref ty, ref dxn, ref dyn, path);
                if (L + ext > 32) continue;
                nFill++;
                double bend = Math.Acos(Math.Max(-1, Math.Min(1, d0x * dxn + d0y * dyn))) * 180 / Math.PI;
                if (bend > 25) { diff += 1; if (!rep.Why.Contains("curved canal")) rep.Why.Add("curved canal"); }
                if (tips.Any(p => Math.Sqrt((p.X - tx) * (p.X - tx) + (p.Y - ty) * (p.Y - ty)) * px < 0.6)) continue;
                tips.Add(new PointF((float)tx, (float)ty));
                double ex, ey; double gap = Apex(fs, W, H, px, tx, ty, dxn, dyn, out ex, out ey);
                bool apexOk = gap >= 0 && gap < 5.8 && ex > 0.8 / px && ey > 0.8 / px && ex < W - 0.8 / px && ey < H - 0.8 / px;
                var fd = new AiFinding
                {
                    Kind = "endo", Crown = new PointF((float)(axp * k + 1), (float)(ayp * k + 1)), Tip = new PointF((float)(tx * k + 1), (float)(ty * k + 1)),
                    HasApex = apexOk, Apex = apexOk ? new PointF((float)(ex * k + 1), (float)(ey * k + 1)) : PointF.Empty, Gap = apexOk ? gap : -1
                };
                double shortMm = Mem.ShortMm;
                if (!apexOk) { fd.Text = "Root filling · root tip not clear here"; fd.Color = Color.FromArgb(150, 170, 190); }
                else if (gap < 0.3) { fd.Text = "Root filling reaches the apex · check it isn't over-filled"; fd.Color = Color.FromArgb(240, 150, 30); }
                else if (gap <= shortMm) { fd.Text = "Root filling: good length · ≈" + gap.ToString("0.0") + " mm short of the apex"; fd.Color = Color.FromArgb(46, 204, 113); }
                else { fd.Text = "Root filling looks short · ≈" + gap.ToString("0.0") + " mm from the apex"; fd.Color = Color.FromArgb(235, 77, 75); }
                if (endo) rep.Findings.Add(fd);
                if (!apexOk) diff += 0.5; else if (gap > shortMm) { diff += 1.5; rep.Why.Add("short filling"); }

                // a void: a dark gap inside the filling
                if (voids)
                {
                    var pts = new List<PointF>();
                    double len0 = Math.Sqrt((bxp - axp) * (bxp - axp) + (byp - ayp) * (byp - ayp));
                    for (double q = 0; q < len0; q += 0.1 / px) pts.Add(new PointF((float)(axp + (bxp - axp) * q / len0), (float)(ayp + (byp - ayp) * q / len0)));
                    pts.AddRange(path);
                    PointF vp; double vlen;
                    if (FindVoid(th, W, H, px, pts, out vp, out vlen))
                    {
                        rep.Findings.Add(new AiFinding
                        {
                            Kind = "void", Center = new PointF(vp.X * k + 1, vp.Y * k + 1), Radius = (float)(0.9 / px * k),
                            Text = "Possible void in a root filling (≈" + vlen.ToString("0.0") + " mm gap) · check the condensation", Color = Color.FromArgb(255, 200, 40)
                        });
                        diff += 1; rep.Why.Add("void");
                    }
                }

                // a dark area just past the root tip
                if (lesion)
                {
                    double cx = apexOk ? ex : tx, cy = apexOk ? ey : ty;
                    cx += dxn * 1.0 / px; cy += dyn * 1.0 / px;
                    double z, dk;
                    if (Ring(f, mk, W, H, px, cx, cy, out z, out dk) && z > Mem.LesionZ && dk > 0.06)
                    {
                        var la = HatabaBook.LookAlike("lesion", rep.Jaw, rep.ToothType);
                        rep.Findings.Add(new AiFinding
                        {
                            Kind = "lesion", Center = new PointF((float)(cx * k + 1), (float)(cy * k + 1)), Radius = (float)(1.8 / px * k), Note = la,
                            Text = "Dark area at the root tip · possible lesion or cyst" + (la != "" ? " · " + la : "") + " — please check", Color = Color.FromArgb(255, 90, 160)
                        });
                        diff += 2; rep.Why.Add("dark area at a root tip");
                    }
                }
            }
            if (nFill > 1) { diff += Math.Min(3, nFill - 1); rep.Why.Add(nFill + " root fillings"); }

            // overhangs: a thin spur of restoration sticking out past the side of the restoration, towards the roots, next to a dark gap
            if (overhang)
            {
                foreach (var o in Overhangs(f, mk, th, hi, W, H, px, cvx, cvy))
                {
                    rep.Findings.Add(new AiFinding
                    {
                        Kind = "overhang", Center = new PointF(o.X * k + 1, o.Y * k + 1), Radius = (float)(0.8 / px * k),
                        Text = "Possible overhang at a restoration margin · check the contact and margin", Color = Color.FromArgb(255, 120, 40)
                    });
                    diff += 1; if (!rep.Why.Contains("overhang")) rep.Why.Add("overhang");
                }
            }
            rep.Difficulty = Math.Max(0, Math.Min(10, diff));
        }

        static bool FindVoid(float[] th, int W, int H, double px, List<PointF> pts, out PointF at, out double len)
        {
            at = PointF.Empty; len = 0;
            if (pts.Count < 30) return false;
            var v = new double[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                double best = double.MinValue;
                // strongest point across the canal (±0.2 mm), so a slightly bent canal isn't a "gap"
                for (int a = -2; a <= 2; a++)
                {
                    int j = Math.Max(0, Math.Min(pts.Count - 1, i + 1)), h = Math.Max(0, i - 1);
                    double dx = pts[j].X - pts[h].X, dy = pts[j].Y - pts[h].Y, dn = Math.Sqrt(dx * dx + dy * dy) + 1e-9;
                    double sx = pts[i].X - dy / dn * a * 0.1 / px, sy = pts[i].Y + dx / dn * a * 0.1 / px;
                    best = Math.Max(best, Sample(th, W, H, sx, sy));
                }
                v[i] = best;
            }
            var sorted = v.OrderBy(x => x).ToArray(); double med = sorted[sorted.Length / 2];
            if (med <= 0.02) return false;
            int skipA = (int)(1.0 / 0.1), skipB = (int)(0.8 / 0.1);
            int run = 0, bestRun = 0, bestEnd = -1;
            for (int i = skipA; i < v.Length - skipB; i++)
            {
                if (v[i] < Mem.VoidK * med) { run++; if (run > bestRun) { bestRun = run; bestEnd = i; } } else run = 0;
            }
            len = bestRun * 0.1;
            if (len < 0.2 || len > 1.5) return false;
            at = pts[bestEnd - bestRun / 2];
            return true;
        }

        static List<PointF> Overhangs(float[] f, bool[] mk, float[] th, float canalHi, int W, int H, double px, double cvx, double cvy)
        {
            var res = new List<PointF>();
            int n = W * H;
            double cn = Math.Sqrt(cvx * cvx + cvy * cvy) + 1e-9; double ux = cvx / cn, uy = cvy / cn, qx = -uy, qy = ux;
            float hi = Pct(f, mk, 97), dark = Pct(f, mk, 35);
            var R = new bool[n]; for (int i = 0; i < n; i++) R[i] = !mk[i] && f[i] > hi;
            R = BinOpen(R, W, H, 2);
            int r = Math.Max(2, (int)Math.Round(0.45 / px));
            var Ro = BinOpen(R, W, H, r);
            var near = Dilate(Ro, W, H, (int)Math.Round(0.6 / px));
            var canal = new bool[n]; for (int i = 0; i < n; i++) canal[i] = th[i] > 0.06f && f[i] > canalHi;
            canal = Dilate(canal, W, H, (int)Math.Round(0.5 / px));
            var spur = new bool[n]; for (int i = 0; i < n; i++) spur[i] = R[i] && !Ro[i] && near[i];
            var blobs = Components(Ro, W, H).Where(c => c.Count > 50).Select(c =>
            {
                double mx = c.Average(i => (double)(i % W)), my = c.Average(i => (double)(i / W));
                double pmin = c.Min(i => (i % W - mx) * qx + (i / W - my) * qy), pmax = c.Max(i => (i % W - mx) * qx + (i / W - my) * qy);
                return new { mx, my, pmin, pmax };
            }).ToList();
            int bm = (int)(1.5 / px);
            foreach (var c in Components(spur, W, H))
            {
                double a = c.Count * px * px; if (a < 0.1 || a > 1.0) continue;
                double mx = c.Average(i => (double)(i % W)), my = c.Average(i => (double)(i / W));
                if (mx < bm || my < bm || mx > W - bm || my > H - bm) continue;
                if (canal[(int)my * W + (int)mx]) continue;
                var b = blobs.OrderBy(o => (o.mx - mx) * (o.mx - mx) + (o.my - my) * (o.my - my)).FirstOrDefault(); if (b == null) continue;
                if ((mx - b.mx) * ux + (my - b.my) * uy > 0) continue;                      // must be on the root side
                double smin = c.Min(i => (i % W - b.mx) * qx + (i / W - b.my) * qy), smax = c.Max(i => (i % W - b.mx) * qx + (i / W - b.my) * qy);
                double outMm = Math.Max(smax - b.pmax, b.pmin - smin) * px;
                // thickness across the spur
                double sxx = 0, syy = 0, sxy = 0; foreach (int i in c) { double dx = i % W - mx, dy = i / W - my; sxx += dx * dx; syy += dy * dy; sxy += dx * dy; }
                sxx /= c.Count; syy /= c.Count; sxy /= c.Count;
                double tr = sxx + syy, det = sxx * syy - sxy * sxy, l2 = Math.Max(0, tr / 2 - Math.Sqrt(Math.Max(0, tr * tr / 4 - det)));
                double thick = 4 * Math.Sqrt(l2) * px;
                double side = ((mx - b.mx) * qx + (my - b.my) * qy) > 0 ? 1 : -1;
                double gx = mx + side * qx * 0.4 / px, gy = my + side * qy * 0.4 / px;
                if (gx < 0 || gy < 0 || gx >= W || gy >= H || f[(int)gy * W + (int)gx] > dark) continue;
                if (outMm > Mem.OverhangMm && thick < 0.45) res.Add(new PointF((float)mx, (float)my));
                if (res.Count >= 3) break;
            }
            return res;
        }

        static bool[] Dilate(bool[] b, int W, int H, int r)
        {
            var f = new float[b.Length]; for (int i = 0; i < b.Length; i++) f[i] = b[i] ? 1 : 0;
            f = MinMax(f, W, H, Math.Max(1, r), true);
            var o = new bool[b.Length]; for (int i = 0; i < b.Length; i++) o[i] = f[i] > 0.5f; return o;
        }

        static bool Ring(float[] f, bool[] mk, int W, int H, double px, double cx, double cy, out double z, out double diff)
        {
            z = diff = 0;
            double R1 = 1.2 / px, R2 = 2.0 / px, R3 = 3.5 / px;
            double sd = 0, sa = 0, sa2 = 0; int nd = 0, na = 0;
            int x0 = (int)Math.Max(0, cx - R3), x1 = (int)Math.Min(W - 1, cx + R3), y0 = (int)Math.Max(0, cy - R3), y1 = (int)Math.Min(H - 1, cy + R3);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * W + x; if (mk[i]) continue;
                    double r = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    if (r < R1) { sd += f[i]; nd++; }
                    else if (r > R2 && r < R3) { sa += f[i]; sa2 += f[i] * f[i]; na++; }
                }
            if (nd < 20 || na < 50) return false;
            double md = sd / nd, ma = sa / na, va = Math.Max(1e-6, sa2 / na - ma * ma);
            diff = ma - md; z = diff / Math.Sqrt(va);
            return true;
        }

        static double Follow(float[] th, int W, int H, double px, ref double x, ref double y, ref double dx, ref double dy, List<PointF> path = null)
        {
            double ext = 0;
            for (int s = 0; s < 150; s++)
            {
                double qx = x + dx * 0.1 / px, qy = y + dy * 0.1 / px;
                double nx = -dy, ny = dx, best = double.MinValue, bx = qx, by = qy;
                for (double u = -0.3; u <= 0.3001; u += px * 0.5)
                {
                    double sx = qx + nx * u / px, sy = qy + ny * u / px;
                    double v = Sample(th, W, H, sx, sy);
                    if (v > best) { best = v; bx = sx; by = sy; }
                }
                if (best < 0.036) break;
                double ddx = bx - x, ddy = by - y, dn = Math.Sqrt(ddx * ddx + ddy * ddy); if (dn < 1e-6) break;
                dx = 0.7 * dx + 0.3 * ddx / dn; dy = 0.7 * dy + 0.3 * ddy / dn; dn = Math.Sqrt(dx * dx + dy * dy); dx /= dn; dy /= dn;
                x = bx; y = by; ext += 0.1;
                if (path != null) path.Add(new PointF((float)x, (float)y));
                if (x < 1 || y < 1 || x > W - 2 || y > H - 2) break;
            }
            return ext;
        }

        /// <summary>Walks past the filling tip along the root while both root edges (the dark PDL lines) can still be seen;
        /// where they meet or fade is taken as the radiographic apex. Returns mm from the tip, or -1.</summary>
        static double Apex(float[] fs, int W, int H, double px, double tx, double ty, double dx, double dy, out double ex, out double ey)
        {
            ex = tx; ey = ty;
            double nx = -dy, ny = dx, step = px * 0.5;
            int m = (int)Math.Round(1.6 / step);
            Func<double, double, double[]> prof = (qx, qy) =>
            {
                var p = new double[2 * m + 1];
                for (int i = -m; i <= m; i++) p[i + m] = Sample(fs, W, H, qx + nx * i * step / px, qy + ny * i * step / px);
                return p;
            };
            Func<double[], int, double> grad = (p, i) => (p[Math.Min(p.Length - 1, i + 1)] - p[Math.Max(0, i - 1)]) / (2 * step);
            var p0 = prof(tx, ty);
            // left edge: strongest rise (dark→bright) left of the centre; right edge: strongest fall right of it
            int il = -1, ir = -1; double gl = double.MinValue, gr = double.MaxValue;
            for (int i = 0; i <= 2 * m; i++)
            {
                double u = (i - m) * step;
                if (u < -0.25 && u > -1.6) { double gg = grad(p0, i); if (gg > gl) { gl = gg; il = i; } }
                if (u > 0.25 && u < 1.6) { double gg = grad(p0, i); if (gg < gr) { gr = gg; ir = i; } }
            }
            if (il < 0 || ir < 0) return -1;
            double s0 = gl - gr; if (s0 <= 0) return -1;
            double el = (il - m) * step, er = (ir - m) * step, last = 0;
            for (double s = 0.1; s < 6.0; s += 0.1)
            {
                double qx = tx + dx * s / px, qy = ty + dy * s / px;
                if (qx < 1 || qy < 1 || qx > W - 2 || qy > H - 2) return -1;
                var p = prof(qx, qy);
                int bl = -1, br = -1; double vl = double.MinValue, vr = double.MaxValue;
                for (int i = 0; i <= 2 * m; i++)
                {
                    double u = (i - m) * step;
                    if (u > el - 0.15 && u < Math.Min(el + 0.2, -0.02)) { double gg = grad(p, i); if (gg > vl) { vl = gg; bl = i; } }
                    if (u > Math.Max(er - 0.2, 0.02) && u < er + 0.15) { double gg = grad(p, i); if (gg < vr) { vr = gg; br = i; } }
                }
                if (bl < 0 || br < 0) break;
                if (vl - vr < 0.3 * s0) break;
                el = (bl - m) * step; er = (br - m) * step; last = s;
                if (er - el < 0.3) break;
            }
            ex = tx + dx * last / px; ey = ty + dy * last / px;
            return last;
        }

        // ------------------------------------------------------------------ feedback
        static int streak;
        public static void Feedback(AiFinding f, bool right)
        {
            lock (gate)
            {
                if (right) { Mem.Right++; streak++; if (streak >= 3) { HatabaWardrobe.Crown(); streak = 0; } } else { Mem.Wrong++; streak = 0; }
                if (f != null && f.Kind == "void") Mem.VoidK = Math.Max(0.2, Math.Min(0.7, Mem.VoidK + (right ? 0.02 : -0.05)));
                if (f != null && f.Kind == "overhang") Mem.OverhangMm = Math.Max(0.2, Math.Min(1.0, Mem.OverhangMm + (right ? -0.02 : 0.1)));
                if (f != null && f.Kind == "model") { } // ElhattabXRay.Findings.Judge keeps its own count
                if (f != null && f.Kind == "lesion") Mem.LesionZ = Math.Max(1.2, Math.Min(3.0, Mem.LesionZ + (right ? -0.05 : 0.15)));
                if (f != null && f.Kind == "endo" && f.Gap >= 0 && !right)
                {
                    if (f.Gap > Mem.ShortMm) Mem.ShortMm = Math.Min(3.0, Mem.ShortMm + 0.2);           // called short, the doctor says it's fine
                    else if (f.Gap >= 0.3) Mem.ShortMm = Math.Max(1.0, Mem.ShortMm - 0.2);            // called good, the doctor says it's short
                }
            }
            Save(true);
        }

        // ------------------------------------------------------------------ helpers
        static float Pct(float[] a, bool[] mk, double p)
        {
            var l = new List<float>(a.Length / 5 + 1);
            for (int i = 0; i < a.Length; i += 5) if (!mk[i] && !float.IsNaN(a[i])) l.Add(a[i]);
            if (l.Count == 0) return 0.5f;
            l.Sort(); return l[Math.Min(l.Count - 1, (int)(l.Count * p / 100))];
        }

        static double Sample(float[] a, int W, int H, double x, double y)
        {
            if (x < 0) x = 0; if (y < 0) y = 0; if (x > W - 1.001) x = W - 1.001; if (y > H - 1.001) y = H - 1.001;
            int x0 = (int)x, y0 = (int)y; double fx = x - x0, fy = y - y0; int i = y0 * W + x0;
            return a[i] * (1 - fx) * (1 - fy) + a[i + 1] * fx * (1 - fy) + a[i + W] * (1 - fx) * fy + a[i + W + 1] * fx * fy;
        }

        /// <summary>Square min (erosion) or max (dilation) filter of radius r, by rows then columns.</summary>
        static float[] MinMax(float[] a, int W, int H, int r, bool max)
        {
            var t = new float[a.Length]; var o = new float[a.Length];
            System.Threading.Tasks.Parallel.For(0, H, y => Line(a, t, y * W, 1, W, r, max));
            System.Threading.Tasks.Parallel.For(0, W, x => Line(t, o, x, W, H, r, max));
            return o;
        }

        static void Line(float[] src, float[] dst, int start, int stride, int len, int r, bool max)
        {
            // monotonic queue
            var q = new int[len]; int head = 0, tail = 0;
            for (int i = 0; i < len + r; i++)
            {
                if (i < len)
                {
                    float v = src[start + i * stride];
                    while (tail > head && (max ? src[start + q[tail - 1] * stride] <= v : src[start + q[tail - 1] * stride] >= v)) tail--;
                    q[tail++] = i;
                }
                int c = i - r;
                if (c >= 0)
                {
                    while (q[head] < c - r) head++;
                    dst[start + c * stride] = src[start + q[head] * stride];
                }
            }
        }

        static bool[] BinOpen(bool[] b, int W, int H, int r)
        {
            var f = new float[b.Length]; for (int i = 0; i < b.Length; i++) f[i] = b[i] ? 1 : 0;
            f = MinMax(MinMax(f, W, H, r, false), W, H, r, true);
            var o = new bool[b.Length]; for (int i = 0; i < b.Length; i++) o[i] = f[i] > 0.5f; return o;
        }

        static IEnumerable<List<int>> Components(bool[] b, int W, int H)
        {
            var seen = new bool[b.Length]; var st = new Stack<int>();
            for (int s = 0; s < b.Length; s++)
            {
                if (!b[s] || seen[s]) continue;
                var comp = new List<int>(); seen[s] = true; st.Push(s);
                while (st.Count > 0)
                {
                    int i = st.Pop(); comp.Add(i); int x = i % W, y = i / W;
                    if (x > 0 && b[i - 1] && !seen[i - 1]) { seen[i - 1] = true; st.Push(i - 1); }
                    if (x < W - 1 && b[i + 1] && !seen[i + 1]) { seen[i + 1] = true; st.Push(i + 1); }
                    if (y > 0 && b[i - W] && !seen[i - W]) { seen[i - W] = true; st.Push(i - W); }
                    if (y < H - 1 && b[i + W] && !seen[i + W]) { seen[i + W] = true; st.Push(i + W); }
                }
                yield return comp;
            }
        }
    }
}

namespace ElhattabXRay
{
    using System.Windows.Forms;
    using System.Drawing.Drawing2D;

    /// <summary>The assistant's box in the viewer panel: what it found, with ✓ / ✗ so it learns.</summary>
    public class AiPanel : Control
    {
        public AiReport Report; public bool Busy, Off;
        public event Action<AiFinding, bool> Judged;
        public event Action ApplyTurn, LabelTeeth, LabelMain;
        readonly List<Tuple<Rectangle, Action>> hits = new List<Tuple<Rectangle, Action>>();
        public AiPanel() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Default; }

        public int Needed()
        {
            if (Off || Busy || Report == null) return 34;
            return 46 + 44 * Report.Findings.Count + (Report.Jaw != "" || Report.MainTooth > 0 ? 30 : 0) + 4;
        }

        protected override void OnMouseMove(MouseEventArgs e) { Cursor = hits.Any(h => h.Item1.Contains(e.Location)) ? Cursors.Hand : Cursors.Default; base.OnMouseMove(e); }
        protected override void OnMouseClick(MouseEventArgs e) { var h = hits.FirstOrDefault(t => t.Item1.Contains(e.Location)); if (h != null) h.Item2(); base.OnMouseClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.VPanel); hits.Clear();
            var dim = Theme.VDim; var txt = Theme.VText; float k = Width / 268f; Func<int, int> K = v => (int)Math.Round(v * k);
            if (Off) { TextRenderer.DrawText(g, "Off · turn it on above (J)", Theme.Small, new Rectangle(0, 0, Width, K(30)), dim, TextFormatFlags.VerticalCenter); return; }
            if (Busy || Report == null) { TextRenderer.DrawText(g, "Reading this X-ray…", Theme.Small, new Rectangle(0, 0, Width, K(30)), dim, TextFormatFlags.VerticalCenter); return; }
            int y = 0;
            TextRenderer.DrawText(g, Assistant.JawSideText(Report), Theme.Small, new Rectangle(0, y, Width, K(38)), Report.Jaw != "" ? txt : dim, TextFormatFlags.WordBreak);
            y += K(40);
            if (Report.Jaw != "" || Report.MainTooth > 0)
            {
                var b1 = new Rectangle(0, y, K(128), K(24)); var b2 = new Rectangle(K(136), y, K(128), K(24));
                if (Report.MainTooth > 0) Btn(g, b1, "✓ Right: label " + Report.MainTooth, () => { var a = LabelMain; if (a != null) a(); });
                else Btn(g, b1, "Turn it that way", () => { var a = ApplyTurn; if (a != null) a(); });
                Btn(g, b2, "✗ Wrong: label teeth", () => { var a = LabelTeeth; if (a != null) a(); });
                y += K(30);
            }
            if (Report.Findings.Count == 0) { TextRenderer.DrawText(g, ElhattabXRay.Findings.Ready ? "Nothing found to flag." : "No root fillings or dark root-tip areas found.", Theme.Small, new Rectangle(0, y, Width, K(20)), dim, TextFormatFlags.Left); return; }
            foreach (var f in Report.Findings)
            {
                using (var b = new SolidBrush(f.Color)) g.FillEllipse(b, 0, y + K(5), K(10), K(10));
                TextRenderer.DrawText(g, f.Text, Theme.Small, new Rectangle(K(16), y, Width - K(104), K(42)), txt, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
                var ok = new Rectangle(Width - K(56), y + K(2), K(26), K(24)); var no = new Rectangle(Width - K(28), y + K(2), K(26), K(24));
                var ff = f;
                var page = HatabaBook.For(f.Kind == "model" ? f.Label : f.Kind);
                if (page != null) { var bk = new Rectangle(Width - K(84), y + K(2), K(26), K(24)); var pid = page.Id; Btn(g, bk, "📖", () => HatabaBook.Open(pid, FindForm())); }
                Btn(g, ok, "✓", () => { var j = Judged; if (j != null) j(ff, true); });
                Btn(g, no, "✗", () => { var j = Judged; if (j != null) j(ff, false); });
                y += K(44);
            }
        }

        void Btn(Graphics g, Rectangle r, string t, Action a)
        {
            using (var p = Theme.Round(r, r.Height / 2f)) using (var b = new SolidBrush(Theme.VField)) g.FillPath(b, p);
            TextRenderer.DrawText(g, t, Theme.Small, r, Theme.VText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            hits.Add(Tuple.Create(r, a));
        }
    }
}
