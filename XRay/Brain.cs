using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ElhattabXRay
{
    /// <summary>
    /// Hataba's trained brain: a small image network trained on the doctor's own labelled X-rays
    /// (on Google Colab or overnight on a clinic PC). It runs offline here, shared by every PC through the KP folder.
    /// Answers: how to turn the X-ray, upper/lower, right/left, tooth position 1–8.
    /// </summary>
    public static class Brain
    {
        public class Read
        {
            public int Turn = -1; public double TurnSure;          // clockwise degrees still needed
            public string Jaw = "", Side = ""; public double JawSure, SideSure;
            public int Pos; public double PosSure;                 // 1..8
            public int Fdi { get { if (Jaw == "" || Side == "" || Pos == 0) return 0; int q = Jaw == "Upper" ? (Side == "Right" ? 1 : 2) : (Side == "Right" ? 4 : 3); return q * 10 + Pos; } }
            public bool Any { get { return Jaw != "" || Side != "" || Pos > 0; } }
        }

        class Info
        {
            public long version; public string made = "", where = ""; public int examples, trained, tested;
            public Dictionary<string, object> acc; public double score;
            public int size = 224; public double mean = 0.5, std = 0.25;
            public string brain = "";                               // "big" (EfficientNet, 320 px) or "small" (MobileNet, 224 px)
            public double Acc(string k) { object v; if (acc == null || !acc.TryGetValue(k, out v) || v == null) return 0; try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return 0; } }
        }

        static readonly object gate = new object();
        static InferenceSession session; static Info info; static DateTime loadedStamp, lastLook;
        public static string State = "";

        // ------------------------------------------------------------------ where things live
        /// <summary>The shared brain (every PC uses it): KP folder\.elhattab\hataba\brain, or this PC only.</summary>
        public static string Dir
        {
            get
            {
                var s = Assistant.SharedDir;
                var d = s != null ? Path.Combine(s, "brain") : Path.Combine(Settings.Dir, "brain");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }
        static string ModelFile { get { return Path.Combine(Dir, "hataba-brain.onnx"); } }
        static string InfoFile { get { return Path.Combine(Dir, "model.json"); } }
        public static string DefaultTrainerDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ElhattabXRay", "trainer"); } }
        public static string TrainerDir { get { string m = Install.Pointer("TrainerDir"); return !string.IsNullOrEmpty(m) ? m : DefaultTrainerDir; } }
        static string Python { get { return Path.Combine(TrainerDir, "python", "tools", "python.exe"); } }
        public static bool TrainerReady { get { return File.Exists(Python) && File.Exists(Path.Combine(TrainerDir, "ready.txt")); } }
        static string AppTrainer { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "trainer"); } }

        public static bool Ready { get { Look(); lock (gate) return session != null; } }

        /// <summary>How often the trained brain tells right from left on X-rays it hasn't seen (0 = no brain). It's also how well he spots a mirrored X-ray.</summary>
        public static double SideAccuracy { get { Look(); lock (gate) return info == null ? 0 : info.Acc("side"); } }

        public static string Summary
        {
            get
            {
                Look();
                lock (gate)
                {
                    if (info == null) return State != "" ? State : "No trained brain yet. Label X-rays in Teaching mode, then train him (Colab or this PC).";
                    Func<string, string> p = k => info.Acc(k) > 0 ? Math.Round(100 * info.Acc(k)) + "%" : "–";
                    DateTime m; string when = DateTime.TryParse(info.made, out m) ? m.ToString("d MMM yyyy") : info.made;
                    return (info.brain == "big" ? "Big brain. " : "") + "Trained " + when + " on " + info.examples + " X-rays (" + (info.where == "colab" ? "Google Colab" : "a clinic PC") + "). Right on new X-rays: turning " + p("turn") + ", upper/lower " + p("jaw") + ", right/left (spots mirrored X-rays) " + p("side") + ", tooth " + p("pos") + "."
                        + (session == null && State != "" ? " · " + State : "");
                }
            }
        }

        // ------------------------------------------------------------------ loading the brain (checked at most once a minute)
        static readonly object lookGate = new object();        // the second one to ask waits until it is loaded
        static void Look() { lock (lookGate) LookNow(); }
        static void LookNow()
        {
            if ((DateTime.Now - lastLook).TotalSeconds < 60) return;
            lastLook = DateTime.Now;
            try
            {
                if (!File.Exists(ModelFile) || !File.Exists(InfoFile)) return;
                var stamp = File.GetLastWriteTimeUtc(InfoFile);
                if (stamp == loadedStamp) return;
                var inf = new JavaScriptSerializer().Deserialize<Info>(File.ReadAllText(InfoFile));
                var bytes = File.ReadAllBytes(ModelFile);
                string dev; var s = Open(bytes, out dev);
                InferenceSession old;
                lock (gate) { old = session; session = s; info = inf; loadedStamp = stamp; Device = dev; State = ""; }
                // the old brain may be busy on another thread (turn check, study): it is closed only once that is done
                if (old != null) lock (old) old.Dispose();
                Log.Write("Hataba's brain loaded: " + inf.examples + " X-rays, score " + inf.score.ToString("0.000") + ", on the " + (dev == "gpu" ? "graphics card" : "processor"));
            }
            catch (Exception ex) { State = "Couldn't load the brain: " + ex.Message; Log.Write("Brain could not load", ex); }
        }

        // ------------------------------------------------------------------ graphics card or processor
        /// <summary>"gpu" when the brain runs on the graphics card, "cpu" on the processor, "" when no brain is loaded.</summary>
        public static string Device = "";
        static bool gpuFailed;
        static string gpuName;

        static bool WantGpu { get { var S = Settings.Current; return (S == null || !S.HatabaCpuOnly) && !Light.On; } }   // light mode: no graphics-card start-up

        /// <summary>Opens the brain on the graphics card (DirectML: any DirectX 12 card, Nvidia, AMD or Intel) when allowed, else on the processor.</summary>
        static InferenceSession Open(byte[] bytes, out string dev)
        {
            if (WantGpu && !gpuFailed)
            {
                try
                {
                    var g = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL, EnableMemoryPattern = false, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL };
                    g.AppendExecutionProvider_DML(0);
                    var gs = new InferenceSession(bytes, g);
                    dev = "gpu"; return gs;
                }
                catch (Exception ex) { gpuFailed = true; Log.Write("Hataba's brain can't use the graphics card here, so he uses the processor", ex); }
            }
            var c = new SessionOptions { IntraOpNumThreads = Light.On ? 1 : 2, GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
            dev = "cpu"; return new InferenceSession(bytes, c);
        }

        /// <summary>Loads the brain again (after the graphics-card setting changes).</summary>
        public static void Reload(bool tryGpuAgain = true)
        {
            if (tryGpuAgain) gpuFailed = false;
            lastLook = DateTime.MinValue; loadedStamp = default(DateTime);
            Look();
        }

        /// <summary>This PC's graphics card, as Windows names it ("" if unknown).</summary>
        public static string GpuName
        {
            get
            {
                if (gpuName != null) return gpuName;
                var names = new List<string>();
                try
                {
                    using (var q = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                        foreach (var o in q.Get()) { var n = Convert.ToString(o["Name"]); if (!string.IsNullOrWhiteSpace(n) && !n.Contains("Basic Display") && !n.Contains("Remote")) names.Add(n.Trim()); }
                }
                catch { }
                return gpuName = string.Join(" + ", names.Distinct());
            }
        }

        /// <summary>One line for Settings: where his brain thinks on this PC.</summary>
        public static string DeviceLine
        {
            get
            {
                Look();
                var card = GpuName == "" ? "this PC's graphics card" : GpuName;
                if (!WantGpu) return "Off: he thinks on the processor.";
                if (Device == "gpu") return "He's thinking on " + card + ".";
                if (gpuFailed) return card + " couldn't run him (it needs DirectX 12), so he thinks on the processor.";
                return "He'll use " + card + " once he has a trained brain.";
            }
        }

        // ------------------------------------------------------------------ reading an X-ray
        /// <summary>The picture as the app shows it, made the same way as for training (masked parts black).</summary>
        static GrayImage Clean(GrayImage g)
        {
            var c = new GrayImage(g.W, g.H);
            Buffer.BlockCopy(g.Px, 0, c.Px, 0, g.Px.Length);
            if (g.Mask != null) for (int i = 0; i < c.Px.Length; i++) if (g.Mask[i]) c.Px[i] = 0;
            return c;
        }

        /// <summary>Area-average resize (matches Pillow's BOX filter).</summary>
        static float[] Box(GrayImage s, int nw, int nh)
        {
            double sx = s.W / (double)nw, sy = s.H / (double)nh;
            var tmp = new double[s.H * nw];
            for (int x = 0; x < nw; x++)
            {
                double a = x * sx, b = a + sx; int i0 = (int)a, i1 = Math.Min(s.W, (int)Math.Ceiling(b));
                for (int y = 0; y < s.H; y++)
                {
                    double sum = 0, wsum = 0; int row = y * s.W;
                    for (int i = i0; i < i1; i++) { double w = Math.Min(b, i + 1) - Math.Max(a, i); if (w <= 0) continue; sum += w * s.Px[row + i]; wsum += w; }
                    tmp[y * nw + x] = wsum > 0 ? sum / wsum : 0;
                }
            }
            var o = new float[nw * nh];
            for (int y = 0; y < nh; y++)
            {
                double a = y * sy, b = a + sy; int j0 = (int)a, j1 = Math.Min(s.H, (int)Math.Ceiling(b));
                for (int x = 0; x < nw; x++)
                {
                    double sum = 0, wsum = 0;
                    for (int j = j0; j < j1; j++) { double w = Math.Min(b, j + 1) - Math.Max(a, j); if (w <= 0) continue; sum += w * tmp[j * nw + x]; wsum += w; }
                    o[y * nw + x] = (float)Math.Round(wsum > 0 ? sum / wsum : 0);
                }
            }
            return o;
        }

        static float[] Input(GrayImage g, Info inf)
        {
            int S = inf.size;
            double sc = S / (double)Math.Max(g.W, g.H);
            int nw = Math.Max(1, (int)Math.Round(g.W * sc)), nh = Math.Max(1, (int)Math.Round(g.H * sc));
            var r = Box(g, nw, nh);
            var t = new float[S * S];
            float zero = (float)((0 - inf.mean) / inf.std);
            for (int i = 0; i < t.Length; i++) t[i] = zero;
            int ox = (S - nw) / 2, oy = (S - nh) / 2;
            for (int y = 0; y < nh; y++) for (int x = 0; x < nw; x++) t[(y + oy) * S + x + ox] = (float)((r[y * nw + x] / 255.0 - inf.mean) / inf.std);
            return t;
        }

        static Dictionary<string, float[]> Run(GrayImage g, bool retry = true)
        {
            InferenceSession s; Info inf; string dev;
            lock (gate) { s = session; inf = info; dev = Device; }
            if (s == null) return null;
            int S = inf.size;
            var tensor = new DenseTensor<float>(Input(g, inf), new[] { 1, 1, S, S });
            var res = new Dictionary<string, float[]>();
            bool replaced = false;
            try
            {
                lock (s)
                {
                    // a newer brain arrived meanwhile and this one is being closed: never run a closed one (that ends the app)
                    lock (gate) replaced = !ReferenceEquals(s, session);
                    if (!replaced)
                        using (var r = s.Run(new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor("image", tensor) }))
                            foreach (var v in r) res[v.Name] = v.AsEnumerable<float>().ToArray();
                }
            }
            catch (Exception ex) when (retry && dev == "gpu")
            {
                // the graphics card failed mid-way (driver reset, card removed): carry on with the processor
                gpuFailed = true; Log.Write("Hataba's brain failed on the graphics card; switching to the processor", ex);
                Reload(false);
                return Run(g, false);
            }
            if (replaced) return Run(g, retry);
            return res;
        }

        static int Arg(float[] p, out double sure) { int b = 0; for (int i = 1; i < p.Length; i++) if (p[i] > p[b]) b = i; sure = p[b]; return b; }

        /// <summary>Reads an X-ray as it is shown (rotation and mirror applied). Only answers it's sure of are filled in.</summary>
        public static Read Look(GrayImage g, int rotation, bool flip)
        {
            var r = new Read();
            if (g == null || !Ready) return r;
            Info inf; lock (gate) inf = info;
            try
            {
                var shown = ImageOps.Orient(Clean(g), rotation, flip);
                var o = Run(shown); if (o == null) return r;
                double s; int k = Arg(o["turn"], out s);
                if (inf.Acc("turn") >= 0.7 && s >= 0.6) { r.Turn = k * 90; r.TurnSure = s; }
                if (r.Turn > 0) { o = Run(ImageOps.Orient(shown, r.Turn, false)) ?? o; }   // read it the right way up
                int j = Arg(o["jaw"], out s); if (inf.Acc("jaw") >= 0.7 && s >= 0.65) { r.Jaw = j == 0 ? "Upper" : "Lower"; r.JawSure = s * inf.Acc("jaw"); }
                int sd = Arg(o["side"], out s); if (inf.Acc("side") >= 0.7 && s >= 0.65) { r.Side = sd == 0 ? "Right" : "Left"; r.SideSure = s * inf.Acc("side"); }
                int p = Arg(o["pos"], out s); if (inf.Acc("pos") >= 0.45 && s >= 0.5) { r.Pos = p + 1; r.PosSure = s * inf.Acc("pos"); }
            }
            catch (Exception ex) { Log.Write("Brain could not read the X-ray", ex); }
            return r;
        }

        /// <summary>The rotation (clockwise, from the file as saved) the brain would give a new X-ray. -1 when unsure.</summary>
        public static int TurnFor(GrayImage raw) { var r = Look(raw, 0, false); return r.Turn; }

        // ------------------------------------------------------------------ the dataset (no names, no patient details)
        static string Anon(string s) { using (var h = SHA1.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes("hataba|" + (s ?? "")))).Replace("-", "").Substring(0, 16).ToLowerInvariant(); }

        /// <summary>X-rays the doctor labelled with teeth (they're turned the right way too).</summary>
        static List<XImage> labelledCache; static DateTime labelledAt;
        /// <summary>How many labelled X-rays (cached for a minute; for the screens).</summary>
        public static int LabelledCount { get { if (labelledCache == null || (DateTime.Now - labelledAt).TotalSeconds > 60) { labelledCache = Labelled(); labelledAt = DateTime.Now; } return labelledCache.Count; } }
        public static List<XImage> Labelled()
        {
            // AllImages gives quick summaries (no file path): open each labelled one fully
            return Store.AllImagesFull().Where(x => !x.Hidden && !string.IsNullOrEmpty(x.Teeth) && !string.IsNullOrEmpty(x.File) && File.Exists(x.FullPath)).ToList();
        }

        // ------------------------------------------------------------------ X-rays the doctor turned by hand (he learns turning from them too)
        static string HandFile { get { return Path.Combine(Dir, "turned-by-hand.txt"); } }
        static readonly object handGate = new object();

        /// <summary>The doctor turned or mirrored this X-ray himself, so it's now the right way: Hataba can learn turning from it without a label.</summary>
        public static void NoteHandTurn(XImage x)
        {
            if (x == null || string.IsNullOrEmpty(x.Id)) return;
            try { lock (handGate) { var have = HandTurnedIds(); if (have.Contains(x.Id)) return; File.AppendAllText(HandFile, x.Id + "\n"); } }
            catch (Exception ex) { Log.Write("Could not note a turned X-ray", ex); }
        }

        /// <summary>The X-rays turned by hand so far (a copy).</summary>
        public static HashSet<string> HandTurnedSet() { lock (handGate) return HandTurnedIds(); }

        static HashSet<string> HandTurnedIds()
        {
            try { if (File.Exists(HandFile)) return new HashSet<string>(File.ReadAllLines(HandFile).Select(l => l.Trim()).Where(l => l != "")); } catch { }
            return new HashSet<string>();
        }

        /// <summary>X-rays turned by hand that have no teeth label (labelled ones are already in the dataset).</summary>
        static List<XImage> TurnedOnly()
        {
            HashSet<string> ids; lock (handGate) ids = HandTurnedIds();
            if (ids.Count == 0) return new List<XImage>();
            return ids.Select(id => Store.GetImage(id)).Where(x => x != null && !x.Hidden && string.IsNullOrEmpty(x.Teeth) && !string.IsNullOrEmpty(x.File) && File.Exists(x.FullPath)).ToList();
        }

        /// <summary>Everything he can train on: labelled X-rays plus X-rays turned by hand (cached for a minute).</summary>
        static int trainCount = -1; static DateTime trainCountAt;
        public static int TrainingCount { get { if (trainCount < 0 || (DateTime.Now - trainCountAt).TotalSeconds > 60) { trainCount = LabelledCount + TurnedOnly().Count; trainCountAt = DateTime.Now; } return trainCount; } }

        /// <summary>Writes the labelled X-rays as small right-way-up JPEGs + labels.csv. Returns how many.</summary>
        public static int Export(string folder, Action<string> progress)
        {
            var imgDir = Path.Combine(folder, "images"); Directory.CreateDirectory(imgDir);
            var rows = new StringBuilder("file,group,jaw,side,pos\n");
            var list = Labelled(); int n = 0, done = 0;
            var turnedOnly = new HashSet<string>(TurnedOnly().Select(t => t.Id));
            list.AddRange(TurnedOnly());
            var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
            var keep = new HashSet<string>();
            foreach (var x in list)
            {
                done++;
                if (progress != null && done % 20 == 0) progress("Preparing X-rays for training… " + done + " / " + list.Count);
                string jaw, side; Assistant.JawSide(x.Teeth, out jaw, out side);
                if (jaw == "" && side == "" && !turnedOnly.Contains(x.Id)) continue;    // e.g. a bitewing with both jaws (turned-by-hand ones teach turning only)
                int main = Anatomy.MainTooth(x.Teeth);
                int pos = jaw != "" && side != "" && main > 0 ? main % 10 : 0;
                string name = Anon(x.Id) + "-" + Settings.Norm(x.Rotation) + (x.FlipH ? "f" : "") + ".jpg";
                keep.Add(name);
                var path = Path.Combine(imgDir, name);
                try
                {
                    if (!File.Exists(path))
                    {
                        var g = ImageLoader.Load(x.FullPath); if (g == null) continue;
                        var up = ImageOps.Orient(Clean(g), x.Rotation, x.FlipH);
                        int big = Math.Max(up.W, up.H);
                        GrayImage small = up;
                        if (big > 320) { double sc = 320.0 / big; int nw = Math.Max(1, (int)Math.Round(up.W * sc)), nh = Math.Max(1, (int)Math.Round(up.H * sc)); var f = Box(up, nw, nh); small = new GrayImage(nw, nh); for (int i = 0; i < f.Length; i++) small.Px[i] = (byte)Math.Max(0, Math.Min(255, f[i])); }
                        using (var b = ImageOps.ToRgb(small)) b.Save(path + ".tmp", jpeg, ep);
                        if (File.Exists(path)) File.Delete(path);
                        File.Move(path + ".tmp", path);
                    }
                    rows.Append(name + "," + Anon(x.PatientId) + "," + jaw + "," + side + "," + pos + "\n");
                    n++;
                }
                catch (Exception ex) { Log.Write("Could not export an X-ray for training", ex); }
            }
            foreach (var f in Directory.GetFiles(imgDir)) if (!keep.Contains(Path.GetFileName(f))) try { File.Delete(f); } catch { }   // labels changed or removed
            File.WriteAllText(Path.Combine(folder, "labels.csv"), rows.ToString());
            return n;
        }

        // ------------------------------------------------------------------ option 1: Google Colab (free GPU)
        /// <summary>Google Drive's "My Drive" on this PC (Google Drive for desktop), or null.</summary>
        public static string MyDrive()
        {
            var tries = new List<string>();
            foreach (var d in DriveInfo.GetDrives()) { try { if (d.IsReady) { tries.Add(Path.Combine(d.RootDirectory.FullName, "My Drive")); tries.Add(Path.Combine(d.RootDirectory.FullName, "Mon Drive")); } } catch { } }
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            tries.Add(Path.Combine(home, "Google Drive", "My Drive")); tries.Add(Path.Combine(home, "My Drive")); tries.Add(Path.Combine(home, "Google Drive"));
            return tries.FirstOrDefault(Directory.Exists);
        }

        /// <summary>Puts the dataset, trainer and notebook into the Hataba folder (in Google Drive). Returns the folder.</summary>
        public static string PrepareColab(string hatabaFolder, Action<string> progress)
        {
            Directory.CreateDirectory(hatabaFolder);
            int n = Export(Path.Combine(hatabaFolder, "dataset"), progress);
            try { Lessons.Export(Path.Combine(hatabaFolder, "lessons")); } catch (Exception ex) { Log.Write("Could not save Hataba's lessons", ex); }
            foreach (var f in new[] { "train.py", "Hataba_Colab.ipynb" }) File.Copy(Path.Combine(AppTrainer, f), Path.Combine(hatabaFolder, f), true);
            Findings.PutNotebook(hatabaFolder);
            Directory.CreateDirectory(Path.Combine(hatabaFolder, "model"));
            var S = Settings.Current; S.ColabDir = hatabaFolder; S.Save();
            Log.Write("Prepared " + n + " X-rays for Colab in " + hatabaFolder);
            return hatabaFolder;
        }

        /// <summary>A brain trained on Colab (it arrives through Google Drive): take it if it's newer.</summary>
        public static bool ImportFromColab()
        {
            try
            {
                var S = Settings.Current; if (S == null || string.IsNullOrEmpty(S.ColabDir)) return false;
                var m = Path.Combine(S.ColabDir, "model"); var mi = Path.Combine(m, "model.json"); var mo = Path.Combine(m, "hataba-brain.onnx");
                if (!File.Exists(mi) || !File.Exists(mo)) return false;
                var neu = new JavaScriptSerializer().Deserialize<Info>(File.ReadAllText(mi));
                Info cur = null; if (File.Exists(InfoFile)) try { cur = new JavaScriptSerializer().Deserialize<Info>(File.ReadAllText(InfoFile)); } catch { }
                if (cur != null && cur.version >= neu.version) return false;
                File.Copy(mo, ModelFile + ".new", true);
                if (File.Exists(ModelFile)) File.Delete(ModelFile);
                File.Move(ModelFile + ".new", ModelFile);
                File.Copy(mi, InfoFile, true);
                lastLook = DateTime.MinValue;
                Log.Write("Took the brain trained on Colab (" + neu.made + ")");
                return true;
            }
            catch (Exception ex) { Log.Write("Could not take the Colab brain", ex); return false; }
        }

        // ------------------------------------------------------------------ option 2: overnight on this PC (CPU)
        public static void SetUpTrainer()
        {
            var ps = Path.Combine(AppTrainer, "setup-trainer.ps1");
            Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + ps + "\" -Target \"" + TrainerDir + "\"") { UseShellExecute = true });
        }

        static int training;
        public static bool Training { get { return training != 0; } }
        public static string LastRun = "";

        /// <summary>Trains a new brain on this PC (background, low priority). done(message, newBrain).</summary>
        public static bool TrainHere(Action<string, bool> done)
        {
            if (!TrainerReady || System.Threading.Interlocked.CompareExchange(ref training, 1, 0) != 0) return false;
            var lockFile = Path.Combine(Dir, "training.lock");
            try
            {
                if (File.Exists(lockFile) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(lockFile)).TotalHours < 6) { training = 0; if (done != null) done("Another PC is training Hataba right now.", false); return false; }
                File.WriteAllText(lockFile, Environment.MachineName);
            }
            catch { }
            var t = new System.Threading.Thread(() =>
            {
                string msg; bool fresh = false;
                try
                {
                    var data = Path.Combine(TrainerDir, "dataset");
                    int n = Export(data, null);
                    var log = Path.Combine(TrainerDir, "train-log.txt");
                    var psi = new ProcessStartInfo(Python, "-u \"" + Path.Combine(AppTrainer, "train.py") + "\" --data \"" + data + "\" --out \"" + Dir + "\" --where pc")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = TrainerDir };
                    var sb = new StringBuilder();
                    using (var p = new Process { StartInfo = psi })
                    {
                        p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) { sb.AppendLine(e.Data); LastRun = e.Data; } };
                        p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                        p.Start(); try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                        p.BeginOutputReadLine(); p.BeginErrorReadLine();
                        p.WaitForExit();
                        lock (sb) File.WriteAllText(log, sb.ToString());
                        fresh = p.ExitCode == 0;
                        msg = p.ExitCode == 0 ? "I trained a new brain on " + n + " X-rays! " + LastRun.Replace("NEW BRAIN SAVED: ", "")
                            : p.ExitCode == 3 ? "I need at least 60 X-rays to train, labelled or turned by you (I have " + n + "). Teach me some more in Teaching mode."
                            : p.ExitCode == 4 ? "I trained on " + n + " X-rays, but the new brain wasn't better than my current one, so I kept the old one."
                            : "Training failed — see " + log;
                    }
                    var S = Settings.Current; S.LastTrain = DateTime.Now.ToString("s"); S.LastTrainLabels = n; S.Save();
                    lastLook = DateTime.MinValue;
                }
                catch (Exception ex) { msg = "Training failed: " + ex.Message; Log.Write("Training failed", ex); }
                finally { try { File.Delete(lockFile); } catch { } training = 0; }
                Log.Write("Brain training: " + msg);
                if (done != null) done(msg, fresh);
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal };
            t.Start();
            return true;
        }

        /// <summary>Called every few minutes: takes a Colab brain, and trains at night when there are enough new labels.</summary>
        public static void Tick(Action<string, bool> told)
        {
            try
            {
                if (ImportFromColab() && told != null) told("My new brain from Google Colab just arrived! " + Summary, true);
                if (Findings.ImportFromColab() && told != null) { Findings.Reload(); told("I finished studying! My trained eye just arrived from Google Colab. " + Findings.Summary + " Everything I box is a hint for you to check.", true); }
                var S = Settings.Current;
                if (S == null || !S.TrainAtNight || !TrainerReady || Training) return;
                if (DateTime.Now.Hour < 1 || DateTime.Now.Hour >= 6) return;
                DateTime last; if (DateTime.TryParse(S.LastTrain, out last) && (DateTime.Now - last).TotalHours < 20) return;
                int n = TrainingCount;
                if (n < 60 || (File.Exists(ModelFile) && n < S.LastTrainLabels + 25)) return;
                TrainHere(told);
            }
            catch (Exception ex) { Log.Write("Brain check stopped", ex); }
        }
    }
}
