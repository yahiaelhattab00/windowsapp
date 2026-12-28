using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ElhattabXRay
{
    /// <summary>
    /// Hataba's trained eye: a small YOLO detector trained on Google Colab (Hataba_Study.ipynb) from the doctor's own
    /// teach-pen outlines, plus open dental X-ray datasets he chooses. It boxes caries, periapical lesions, bone loss
    /// and the rest; each box is then checked against Hataba's X-ray book (is it where that finding belongs? what could
    /// it be instead?) and shown as a hint to confirm. ✓ turns a box into a lesson; ✗ makes him stricter for that finding.
    /// Shared by every PC through the KP folder (Brain.Dir), like his brain.
    /// </summary>
    public static class Findings
    {
        public class Info
        {
            public long version; public string made = "", where = "", model = "";
            public int imgsz = 640, images, tested; public bool testedOnTraining;
            public List<string> names = new List<string>();
            public Dictionary<string, object> map50, counts;
            public double conf = 0.35;
            public double Map(string n) { object v; if (map50 == null || !map50.TryGetValue(n, out v) || v == null) return -1; try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return -1; } }
            public int Count(string n) { object v; if (counts == null || !counts.TryGetValue(n, out v) || v == null) return 0; try { return Convert.ToInt32(v); } catch { return 0; } }
        }

        /// <summary>Structures he finds but doesn't flag (they're used to judge the findings next to them).</summary>
        static readonly string[] Structures = { "Root filling", "Crown or filling", "Implant" };

        static readonly object gate = new object();
        static InferenceSession session; static Info info; static DateTime loadedStamp, lastLook; static bool cpuOnly;
        public static string State = "";

        static string ModelFile { get { return Path.Combine(Brain.Dir, "hataba-findings.onnx"); } }
        static string InfoFile { get { return Path.Combine(Brain.Dir, "findings.json"); } }
        static string AppTrainer { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "trainer"); } }

        public static bool On { get { var S = Settings.Current; return S == null || S.AssistantModel; } }
        public static bool Ready { get { Look(); lock (gate) return session != null; } }
        public static Info Current { get { Look(); lock (gate) return info; } }

        public static string Summary
        {
            get
            {
                Look();
                lock (gate)
                {
                    if (info == null) return State != "" ? State : "My trained eye for findings isn't trained yet: Settings → Hataba → Prepare his study session, then run Hataba_Study in Google Colab (with DENTEX he can start now; your teach-pen outlines make him better).";
                    DateTime m; string when = DateTime.TryParse(info.made, out m) ? m.ToString("d MMM yyyy") : info.made;
                    var parts = info.names.Where(n => !Structures.Contains(n)).Select(n => { var a = info.Map(n); return n.ToLowerInvariant() + (a >= 0 ? " " + Math.Round(100 * a) + "%" : ""); });
                    return "My trained eye (" + when + ", studied " + info.images + " X-rays) looks for: " + string.Join(", ", parts) + "."
                        + (info.testedOnTraining ? " Those scores are from X-rays he studied, so expect less." : " Scores are how often his boxes matched outlines on X-rays he hadn't seen.");
                }
            }
        }

        // ------------------------------------------------------------------ loading (checked at most once a minute)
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
                if (stamp == loadedStamp && session != null) return;
                var inf = new JavaScriptSerializer().Deserialize<Info>(File.ReadAllText(InfoFile));
                if (inf == null || inf.names == null || inf.names.Count == 0) { State = "The trained eye's notes are empty."; return; }
                var s = Open(File.ReadAllBytes(ModelFile));
                lock (gate) { if (session != null) session.Dispose(); session = s; info = inf; loadedStamp = stamp; State = ""; }
                Log.Write("Hataba's trained eye loaded: " + inf.names.Count + " kinds of finding, " + inf.images + " X-rays");
            }
            catch (Exception ex) { State = "Couldn't load the trained eye: " + ex.Message; Log.Write("Trained eye could not load", ex); }
        }

        static InferenceSession Open(byte[] bytes)
        {
            var S = Settings.Current;
            if (!cpuOnly && (S == null || !S.HatabaCpuOnly) && !Light.On)
            {
                try
                {
                    var g = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL, EnableMemoryPattern = false, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL };
                    g.AppendExecutionProvider_DML(0);
                    return new InferenceSession(bytes, g);
                }
                catch (Exception ex) { cpuOnly = true; Log.Write("The trained eye can't use the graphics card here; using the processor", ex); }
            }
            return new InferenceSession(bytes, new SessionOptions { IntraOpNumThreads = Light.On ? 1 : 2, GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL });
        }

        public static void Reload() { cpuOnly = false; lastLook = DateTime.MinValue; loadedStamp = default(DateTime); Look(); }

        // ------------------------------------------------------------------ reading an X-ray
        /// <summary>The X-ray as saved (file pixels, masked corners black), letterboxed to S×S like YOLO does (grey 114 border).</summary>
        public static float[] Input(GrayImage g, int S, out double sc, out int ox, out int oy)
        {
            sc = Math.Min(S / (double)g.W, S / (double)g.H);
            int nw = Math.Max(1, (int)Math.Round(g.W * sc)), nh = Math.Max(1, (int)Math.Round(g.H * sc));
            ox = (int)Math.Round((S - nw) / 2.0 - 0.1); oy = (int)Math.Round((S - nh) / 2.0 - 0.1);
            var px = new float[g.W * g.H];
            for (int i = 0; i < px.Length; i++) px[i] = g.Mask != null && g.Mask[i] ? 0 : g.Px[i];
            var r = Resize(px, g.W, g.H, nw, nh);
            int plane = S * S;
            var t = new float[3 * plane];
            const float pad = 114f / 255f;
            for (int i = 0; i < plane; i++) t[i] = pad;
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    int yy = y + oy, xx = x + ox; if (yy < 0 || xx < 0 || yy >= S || xx >= S) continue;
                    t[yy * S + xx] = r[y * nw + x] / 255f;
                }
            Array.Copy(t, 0, t, plane, plane); Array.Copy(t, 0, t, 2 * plane, plane);
            return t;
        }

        /// <summary>Area average when shrinking, bilinear when growing.</summary>
        static float[] Resize(float[] s, int W, int H, int nw, int nh)
        {
            var o = new float[nw * nh];
            if (nw >= W && nh >= H)
            {
                double fx = W / (double)nw, fy = H / (double)nh;
                for (int y = 0; y < nh; y++)
                {
                    double sy = Math.Max(0, (y + 0.5) * fy - 0.5); int y0 = Math.Min(H - 1, (int)sy), y1 = Math.Min(H - 1, y0 + 1); double wy = sy - y0;
                    for (int x = 0; x < nw; x++)
                    {
                        double sx = Math.Max(0, (x + 0.5) * fx - 0.5); int x0 = Math.Min(W - 1, (int)sx), x1 = Math.Min(W - 1, x0 + 1); double wx = sx - x0;
                        o[y * nw + x] = (float)((1 - wy) * ((1 - wx) * s[y0 * W + x0] + wx * s[y0 * W + x1]) + wy * ((1 - wx) * s[y1 * W + x0] + wx * s[y1 * W + x1]));
                    }
                }
                return o;
            }
            double ax = W / (double)nw, ay = H / (double)nh;
            var tmp = new double[H * nw];
            for (int x = 0; x < nw; x++)
            {
                double a = x * ax, b = a + ax; int i0 = (int)a, i1 = Math.Min(W, (int)Math.Ceiling(b));
                for (int y = 0; y < H; y++)
                {
                    double sum = 0, ws = 0; int row = y * W;
                    for (int i = i0; i < i1; i++) { double w = Math.Min(b, i + 1) - Math.Max(a, i); if (w <= 0) continue; sum += w * s[row + i]; ws += w; }
                    tmp[y * nw + x] = ws > 0 ? sum / ws : 0;
                }
            }
            for (int y = 0; y < nh; y++)
            {
                double a = y * ay, b = a + ay; int j0 = (int)a, j1 = Math.Min(H, (int)Math.Ceiling(b));
                for (int x = 0; x < nw; x++)
                {
                    double sum = 0, ws = 0;
                    for (int j = j0; j < j1; j++) { double w = Math.Min(b, j + 1) - Math.Max(a, j); if (w <= 0) continue; sum += w * tmp[j * nw + x]; ws += w; }
                    o[y * nw + x] = (float)(ws > 0 ? sum / ws : 0);
                }
            }
            return o;
        }

        public class Box { public int Cls; public string Name; public float Score; public RectangleF R; }

        /// <summary>Turns YOLO's output (1 × (4 + classes [+ mask numbers]) × anchors, or transposed) into boxes in file pixels.</summary>
        public static List<Box> Decode(float[] o, int[] dims, List<string> names, Func<string, double> threshold, double sc, int ox, int oy, int W, int H)
        {
            int nc = names.Count;
            bool tr = dims.Length == 3 && dims[1] > dims[2];        // 1 × anchors × channels
            int C = tr ? dims[2] : dims[1], N = tr ? dims[1] : dims[2];
            if (C < 4 + nc) throw new InvalidDataException("The trained eye's output has " + C + " numbers per box, expected " + (4 + nc));
            Func<int, int, float> at = (c, j) => tr ? o[j * C + c] : o[c * N + j];
            var thr = names.Select(n => threshold(n)).ToArray();
            var all = new List<Box>();
            for (int j = 0; j < N; j++)
            {
                int best = 0; float bs = at(4, j);
                for (int c = 1; c < nc; c++) { float v = at(4 + c, j); if (v > bs) { bs = v; best = c; } }
                if (bs < thr[best]) continue;
                float cx = at(0, j), cy = at(1, j), w = at(2, j), h = at(3, j);
                float x0 = (float)((cx - w / 2 - ox) / sc), y0 = (float)((cy - h / 2 - oy) / sc), x1 = (float)((cx + w / 2 - ox) / sc), y1 = (float)((cy + h / 2 - oy) / sc);
                x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(W, x1); y1 = Math.Min(H, y1);
                if (x1 - x0 < 2 || y1 - y0 < 2) continue;
                all.Add(new Box { Cls = best, Name = names[best], Score = bs, R = RectangleF.FromLTRB(x0, y0, x1, y1) });
            }
            // keep the best box where boxes of the same kind overlap
            var keep = new List<Box>();
            foreach (var b in all.OrderByDescending(b => b.Score))
                if (!keep.Any(k => k.Cls == b.Cls && IoU(k.R, b.R) > 0.45)) keep.Add(b);
            return keep;
        }

        public static double IoU(RectangleF a, RectangleF b)
        {
            var i = RectangleF.Intersect(a, b); if (i.IsEmpty) return 0;
            double ai = i.Width * i.Height; return ai / (a.Width * a.Height + b.Width * b.Height - ai);
        }

        static double Threshold(Info inf, string name)
        {
            double t = inf.conf > 0 ? inf.conf : 0.35, d;
            var m = Assistant.Mem;
            lock (m) if (m.FindConf != null && m.FindConf.TryGetValue(name, out d)) t += d;
            return Math.Max(0.15, Math.Min(0.9, t));
        }

        /// <summary>What the trained eye sees on this X-ray, checked against the book. Empty when he has no trained eye.</summary>
        public static List<AiFinding> Look(GrayImage g, AiReport rep)
        {
            var res = new List<AiFinding>();
            if (g == null || !On || !Ready) return res;
            InferenceSession s; Info inf;
            lock (gate) { s = session; inf = info; }
            if (s == null || inf == null) return res;
            try
            {
                int S = inf.imgsz > 0 ? inf.imgsz : 640; double sc; int ox, oy;
                var input = new DenseTensor<float>(Input(g, S, out sc, out ox, out oy), new[] { 1, 3, S, S });
                float[] o; int[] dims;
                try { Run(s, input, out o, out dims); }
                catch (Exception ex) when (!cpuOnly)
                {
                    Log.Write("The trained eye failed on the graphics card; using the processor", ex);
                    cpuOnly = true; lock (gate) { session = Open(File.ReadAllBytes(ModelFile)); s = session; }
                    Run(s, input, out o, out dims);
                }
                var boxes = Decode(o, dims, inf.names, n => Threshold(inf, n) * 0.7, sc, ox, oy, g.W, g.H);   // a little lower: the book check below decides
                var structures = boxes.Where(b => Structures.Contains(b.Name)).ToList();
                double cx, cy; CrownWay(g, out cx, out cy);
                foreach (var b in boxes.Where(b => !Structures.Contains(b.Name)))
                {
                    string note; double score = BookCheck(b, structures, g, cx, cy, rep, out note);
                    if (score < Threshold(inf, b.Name)) continue;
                    var col = Lessons.ColorOf(b.Name);
                    res.Add(new AiFinding
                    {
                        Kind = "model", Label = b.Name, Score = score, Box = b.R, Color = col, Note = note,
                        Center = new PointF(b.R.X + b.R.Width / 2, b.R.Y + b.R.Height / 2),
                        Text = "Possible " + b.Name.ToLowerInvariant() + " (" + Math.Round(100 * score) + "%)" + (note != "" ? " · " + note : "") + " — please check"
                    });
                    if (res.Count >= 8) break;
                }
            }
            catch (Exception ex) { Log.Write("The trained eye could not read this X-ray", ex); }
            return res;
        }

        static void Run(InferenceSession s, DenseTensor<float> input, out float[] o, out int[] dims)
        {
            lock (s)
                using (var r = s.Run(new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor(s.InputMetadata.Keys.First(), input) }))
                {
                    var t = r.First().AsTensor<float>();
                    dims = t.Dimensions.ToArray(); o = t.ToArray();
                }
        }

        /// <summary>Which way the crowns point in the file (unit vector from the middle), from the dark air around the crowns.</summary>
        static void CrownWay(GrayImage g, out double ux, out double uy)
        {
            ux = 0; uy = 0;
            var vals = new List<byte>(); for (int i = 0; i < g.Px.Length; i += 7) if (g.Mask == null || !g.Mask[i]) vals.Add(g.Px[i]);
            if (vals.Count < 100) return;
            vals.Sort(); byte dark = vals[vals.Count / 25];
            double sx = 0, sy = 0; int n = 0;
            for (int y = 0; y < g.H; y += 3)
                for (int x = 0; x < g.W; x += 3)
                {
                    int i = y * g.W + x; if (g.Mask != null && g.Mask[i]) continue;
                    if (g.Px[i] <= dark) { sx += x - g.W / 2.0; sy += y - g.H / 2.0; n++; }
                }
            if (n < 50) return;
            sx /= n; sy /= n; double l = Math.Sqrt(sx * sx + sy * sy);
            if (l < 0.08 * Math.Min(g.W, g.H)) return;        // air all round: can't tell
            ux = sx / l; uy = sy / l;
        }

        /// <summary>Hataba checks a box against his book: is it where that finding belongs, and what else could it be here?
        /// Returns the score after the check and a short note.</summary>
        static double BookCheck(Box b, List<Box> structures, GrayImage g, double ux, double uy, AiReport rep, out string note)
        {
            double s = b.Score; var notes = new List<string>();
            double mx = b.R.X + b.R.Width / 2 - g.W / 2.0, my = b.R.Y + b.R.Height / 2 - g.H / 2.0;
            // -1 = deep towards the roots, +1 = out at the crowns (when the crowns' side is known)
            double along = (ux == 0 && uy == 0) ? 0 : (mx * ux + my * uy) / (0.5 * Math.Abs(g.W * ux) + 0.5 * Math.Abs(g.H * uy) + 1e-9);
            bool knownWay = !(ux == 0 && uy == 0);
            var onRestoration = structures.FirstOrDefault(r => r.Name == "Crown or filling" && RectangleF.Intersect(r.R, RectangleF.Inflate(b.R, b.R.Width * 0.15f, b.R.Height * 0.15f)) != RectangleF.Empty);
            var rootFilled = structures.FirstOrDefault(r => r.Name == "Root filling" && RectangleF.Intersect(r.R, RectangleF.Inflate(b.R, b.R.Width * 0.3f, b.R.Height * 0.3f)) != RectangleF.Empty);
            string jaw = rep != null ? rep.Jaw : "", type = rep != null ? rep.ToothType : "";
            switch (b.Name)
            {
                case "Periapical lesion":
                    if (knownWay && along > 0.35) { s *= 0.7; notes.Add("near the crowns, not a root tip"); }
                    if (rootFilled != null) notes.Add("next to a root filling");
                    else { var la = HatabaBook.LookAlike(b.Name, jaw, type); if (la != "" && la != "check the lamina dura is lost") notes.Add(la); }
                    break;
                case "Caries":
                    if (knownWay && along < -0.45) { s *= 0.7; notes.Add("deep in the roots, where caries isn't"); }
                    if (onRestoration != null) notes.Add("at a filling's edge: decay or a liner?");
                    break;
                case "Calculus":
                    if (onRestoration != null) notes.Add("could be an overhang");
                    break;
                case "Bone loss":
                    notes.Add("angle changes bone levels");
                    break;
            }
            note = string.Join(", ", notes);
            return s;
        }

        // ------------------------------------------------------------------ ✓ / ✗
        /// <summary>✗ makes him stricter about that finding; ✓ a little less strict. Shared through his memory.</summary>
        public static void Judge(AiFinding f, bool right)
        {
            if (f == null || f.Kind != "model" || string.IsNullOrEmpty(f.Label)) return;
            var m = Assistant.Mem;
            lock (m)
            {
                if (m.FindConf == null) m.FindConf = new Dictionary<string, double>();
                double d; m.FindConf.TryGetValue(f.Label, out d);
                m.FindConf[f.Label] = Math.Max(-0.15, Math.Min(0.4, d + (right ? -0.01 : 0.03)));
            }
            Assistant.Save();
        }

        /// <summary>The box as a teach-pen outline (four corners, file pixels), so a ✓ becomes a lesson.</summary>
        public static Mark AsLesson(AiFinding f)
        {
            var r = f.Box;
            return new Mark { Type = "teach", Text = f.Label, P = new List<double> { r.Left, r.Top, r.Right, r.Top, r.Right, r.Bottom, r.Left, r.Bottom } };
        }

        // ------------------------------------------------------------------ Google Colab
        /// <summary>Puts the study notebook and its script into the Hataba folder in Google Drive.</summary>
        public static void PutNotebook(string hatabaFolder)
        {
            try
            {
                Directory.CreateDirectory(hatabaFolder);
                Directory.CreateDirectory(Path.Combine(hatabaFolder, "study", "extra"));
                foreach (var f in new[] { "study.py", "Hataba_Study.ipynb" })
                {
                    var src = Path.Combine(AppTrainer, f);
                    if (File.Exists(src)) File.Copy(src, Path.Combine(hatabaFolder, f), true);
                }
            }
            catch (Exception ex) { Log.Write("Could not put the study notebook in " + hatabaFolder, ex); }
        }

        /// <summary>A trained eye made on Colab (it arrives through Google Drive): take it if it's newer.</summary>
        public static bool ImportFromColab()
        {
            try
            {
                var S = Settings.Current;
                var dirs = new List<string>();
                if (S != null && !string.IsNullOrEmpty(S.ColabDir)) dirs.Add(Path.Combine(S.ColabDir, "findings"));
                var md = Brain.MyDrive(); if (md != null) dirs.Add(Path.Combine(md, "Hataba", "findings"));
                foreach (var d in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var mi = Path.Combine(d, "findings.json"); var mo = Path.Combine(d, "hataba-findings.onnx");
                    if (!File.Exists(mi) || !File.Exists(mo)) continue;
                    var neu = new JavaScriptSerializer().Deserialize<Info>(File.ReadAllText(mi));
                    Info cur = null; if (File.Exists(InfoFile)) try { cur = new JavaScriptSerializer().Deserialize<Info>(File.ReadAllText(InfoFile)); } catch { }
                    if (neu == null || (cur != null && cur.version >= neu.version)) continue;
                    File.Copy(mo, ModelFile + ".new", true);
                    if (File.Exists(ModelFile)) File.Delete(ModelFile);
                    File.Move(ModelFile + ".new", ModelFile);
                    File.Copy(mi, InfoFile, true);
                    lastLook = DateTime.MinValue;
                    Log.Write("Took the trained eye made on Colab (" + neu.made + ")");
                    return true;
                }
            }
            catch (Exception ex) { Log.Write("Could not take the trained eye from Colab", ex); }
            return false;
        }
    }
}
