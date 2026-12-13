using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ElhattabXRay
{
    /// <summary>
    /// What the doctor teaches Hataba by drawing on X-rays (the ✎ pen, key G).
    /// Each drawing is a "teach" mark: an outline in original-file pixels with what it is.
    /// Export writes them as a YOLO segmentation dataset (no names, no patient details).
    /// </summary>
    public static class Lessons
    {
        /// <summary>The choices the pen offers, in class order for training ("Other…" asks for a word).</summary>
        public static readonly string[] Names = { "Caries", "Periapical lesion", "Bone loss", "Calculus", "Root filling", "Crown or filling", "Implant",
                                                  "Impacted tooth", "Root fracture", "Resorption", "Other…" };
        static readonly Color[] Colors = { Color.FromArgb(255, 80, 80), Color.FromArgb(255, 150, 40), Color.FromArgb(250, 220, 60), Color.FromArgb(70, 220, 230),
                                           Color.FromArgb(150, 240, 110), Color.FromArgb(190, 130, 255), Color.FromArgb(120, 170, 255),
                                           Color.FromArgb(230, 230, 230), Color.FromArgb(255, 60, 140), Color.FromArgb(40, 200, 160), Color.FromArgb(255, 120, 200) };

        public static Color ColorOf(string label)
        {
            int i = Array.FindIndex(Names, n => string.Equals(n, (label ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            return Colors[i >= 0 ? i : Colors.Length - 1];
        }

        static string Anon(string s) { using (var h = SHA1.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes("hataba-lesson|" + (s ?? "")))).Replace("-", "").Substring(0, 16).ToLowerInvariant(); }

        /// <summary>How many drawings the doctor has made so far.</summary>
        public static int Count()
        {
            return Store.AllImagesFull().Sum(x => x.Marks == null ? 0 : x.Marks.Count(m => m.Type == "teach"));
        }

        /// <summary>Writes images/ + labels/ + data.yaml + README.txt into the folder. Returns how many X-rays had lessons.</summary>
        public static int Export(string folder)
        {
            var list = Store.AllImagesFull().Where(x => !x.Hidden && x.Marks != null && x.Marks.Any(m => m.Type == "teach" && m.P != null && m.P.Count >= 6)
                                                       && !string.IsNullOrEmpty(x.File) && File.Exists(x.FullPath)).ToList();
            if (list.Count == 0) return 0;
            var imgDir = Path.Combine(folder, "images", "train"); var labDir = Path.Combine(folder, "labels", "train");
            Directory.CreateDirectory(imgDir); Directory.CreateDirectory(labDir);

            // class list: the pen's choices, then any words he typed for "Other…"
            var names = Names.Take(Names.Length - 1).ToList();
            foreach (var x in list) foreach (var m in x.Marks.Where(m => m.Type == "teach"))
                {
                    var t = (m.Text ?? "").Trim(); if (t == "") t = "Other";
                    if (!names.Any(n => string.Equals(n, t, StringComparison.OrdinalIgnoreCase))) names.Add(t);
                }

            var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
            var keep = new HashSet<string>(); int n = 0;
            var inv = CultureInfo.InvariantCulture;
            foreach (var x in list)
            {
                try
                {
                    var g = ImageLoader.Load(x.FullPath); if (g == null) continue;
                    string id = Anon(x.Id);
                    var rows = new StringBuilder();
                    foreach (var m in x.Marks.Where(m => m.Type == "teach" && m.P != null && m.P.Count >= 6))
                    {
                        var t = (m.Text ?? "").Trim(); if (t == "") t = "Other";
                        int cls = names.FindIndex(nm => string.Equals(nm, t, StringComparison.OrdinalIgnoreCase));
                        rows.Append(cls);
                        for (int i = 0; i + 1 < m.P.Count; i += 2)
                        {
                            double px = Math.Max(0, Math.Min(1, m.P[i] / g.W)), py = Math.Max(0, Math.Min(1, m.P[i + 1] / g.H));
                            rows.Append(' ').Append(px.ToString("0.000000", inv)).Append(' ').Append(py.ToString("0.000000", inv));
                        }
                        rows.Append('\n');
                    }
                    // the X-ray as the sensor gave it (outside the sensor black), at most 1024 px on the long side
                    var clean = new GrayImage(g.W, g.H);
                    Buffer.BlockCopy(g.Px, 0, clean.Px, 0, g.Px.Length);
                    if (g.Mask != null) for (int i = 0; i < clean.Px.Length; i++) if (g.Mask[i]) clean.Px[i] = 0;
                    var path = Path.Combine(imgDir, id + ".jpg");
                    using (var full = ImageOps.ToRgb(clean))
                    {
                        int big = Math.Max(full.Width, full.Height);
                        double sc = big > 1024 ? 1024.0 / big : 1;
                        int nw = Math.Max(1, (int)Math.Round(full.Width * sc)), nh = Math.Max(1, (int)Math.Round(full.Height * sc));
                        using (var small = new Bitmap(nw, nh, PixelFormat.Format24bppRgb))
                        {
                            using (var gr = Graphics.FromImage(small)) { gr.InterpolationMode = InterpolationMode.HighQualityBicubic; gr.PixelOffsetMode = PixelOffsetMode.Half; gr.DrawImage(full, 0, 0, nw, nh); }
                            small.Save(path + ".tmp", jpeg, ep);
                        }
                    }
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(path + ".tmp", path);
                    File.WriteAllText(Path.Combine(labDir, id + ".txt"), rows.ToString());
                    keep.Add(id); n++;
                }
                catch (Exception ex) { Log.Write("Could not export a lesson", ex); }
            }
            // drawings removed since last time: drop their files
            foreach (var f in Directory.GetFiles(imgDir)) if (!keep.Contains(Path.GetFileNameWithoutExtension(f))) try { File.Delete(f); } catch { }
            foreach (var f in Directory.GetFiles(labDir)) if (!keep.Contains(Path.GetFileNameWithoutExtension(f))) try { File.Delete(f); } catch { }

            var yaml = new StringBuilder();
            yaml.Append("# Hataba's lessons: X-rays Dr. Elhattab drew on in Elhattab X-Ray (no names, no patient details)\n");
            yaml.Append("path: .\ntrain: images/train\nval: images/train\nnames:\n");
            for (int i = 0; i < names.Count; i++) yaml.Append("  " + i + ": \"" + names[i].Replace("\"", "'") + "\"\n");
            File.WriteAllText(Path.Combine(folder, "data.yaml"), yaml.ToString());
            File.WriteAllText(Path.Combine(folder, "README.txt"),
                "Hataba's lessons\r\n================\r\n\r\n" +
                "Every outline you drew with the teach pen (G) is here: images/train has the X-rays, labels/train the outlines.\r\n" +
                "It is a YOLO segmentation dataset. With a few hundred outlines you can train a model that finds the same things.\r\n\r\n" +
                "On Google Colab (free GPU), with this folder in your Google Drive:\r\n" +
                "  from google.colab import drive; drive.mount('/content/drive')\r\n" +
                "  !pip install ultralytics\r\n" +
                "  %cd /content/drive/MyDrive/Hataba/lessons\r\n" +
                "  !yolo segment train data=data.yaml model=yolov8n-seg.pt epochs=100 imgsz=640\r\n" +
                "  !yolo export model=runs/segment/train/weights/best.pt format=onnx\r\n\r\n" +
                "Easier: open Hataba_Study.ipynb (in the Hataba folder) in Colab and press Run all. It studies these outlines\r\n" +
                "(and, if you choose, open dental X-ray datasets) and puts his trained eye in Hataba\\findings, where the app picks it up.\r\n");
            Log.Write("Saved " + n + " X-rays with lessons to " + folder);
            return n;
        }
    }
}
