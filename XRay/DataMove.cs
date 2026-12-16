using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Moves this app's folder (X-rays, photos, KP backups…) to another folder or drive:
    /// copies every file, checks each copy, then frees the old folder. Nothing is removed until its copy is checked.</summary>
    public static class DataMove
    {
        public static long Size(string dir)
        {
            try { return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => { try { return f.Length; } catch { return 0L; } }); }
            catch { return 0; }
        }

        public static string Gb(long b) { return b >= 1L << 30 ? (b / (double)(1L << 30)).ToString("0.0") + " GB" : (b / (double)(1L << 20)).ToString("0") + " MB"; }

        /// <summary>Copies everything from one folder into the other, with a progress window. Returns null when done, or what went wrong.</summary>
        public static string Copy(IWin32Window owner, string from, string to)
        {
            string error = null;
            var form = new Form
            {
                Text = "Moving Elhattab X-Ray's folder", Width = 520, Height = 150, FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent, ControlBox = false, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false
            };
            var lbl = new Label { Left = 16, Top = 14, Width = 470, Height = 36, Text = "Counting files…" };
            var bar = new ProgressBar { Left = 16, Top = 56, Width = 470, Height = 22, Maximum = 1000 };
            form.Controls.Add(lbl); form.Controls.Add(bar);
            form.Shown += (s, e) => new Thread(() =>
            {
                try { error = CopyAll(from, to, (done, total, name) => form.BeginInvoke((Action)(() =>
                    {
                        bar.Value = total == 0 ? 1000 : (int)Math.Min(1000, done * 1000 / total);
                        lbl.Text = "Copying " + Gb(done) + " of " + Gb(total) + "\n" + name;
                    }))); }
                catch (Exception ex) { error = ex.Message; }
                try { form.BeginInvoke((Action)form.Close); } catch { }
            }) { IsBackground = true }.Start();
            form.ShowDialog(owner);
            return error;
        }

        static string CopyAll(string from, string to, Action<long, long, string> progress)
        {
            var files = new DirectoryInfo(from).EnumerateFiles("*", SearchOption.AllDirectories).ToList();
            long total = files.Sum(f => f.Length), done = 0;
            var root = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(to)));
            if (root.IsReady && root.AvailableFreeSpace < total + (200L << 20))
                return "There isn't enough room on " + root.Name + " (" + Gb(root.AvailableFreeSpace) + " free, " + Gb(total) + " needed).";
            DateTime last = DateTime.MinValue;
            foreach (var f in files)
            {
                string rel = f.FullName.Substring(from.TrimEnd('\\').Length + 1), dest = Path.Combine(to, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                if (!(File.Exists(dest) && new FileInfo(dest).Length == f.Length && File.GetLastWriteTimeUtc(dest) >= f.LastWriteTimeUtc))
                {
                    using (var src = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write))
                        src.CopyTo(dst, 1 << 20);
                    File.SetLastWriteTimeUtc(dest, f.LastWriteTimeUtc);
                    if (new FileInfo(dest).Length != f.Length) return "The copy of " + rel + " came out a different size.";
                }
                done += f.Length;
                if ((DateTime.Now - last).TotalMilliseconds > 150) { last = DateTime.Now; progress(done, total, rel); }
            }
            progress(total, total, "");
            return null;
        }

        /// <summary>Removes each old file whose checked copy is in the new folder. Returns how many stayed (in use or not copied).</summary>
        /// <summary>True when folder a is folder b, or inside it (full paths, case ignored).</summary>
        public static bool SameOrInside(string a, string b)
        {
            try
            {
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
                string fa = Path.GetFullPath(a).TrimEnd('\\') + "\\", fb = Path.GetFullPath(b).TrimEnd('\\') + "\\";
                return fa.StartsWith(fb, StringComparison.OrdinalIgnoreCase);
            }
            catch { return true; }      // can't tell: treat as the same (never delete)
        }

        public static int FreeOld(string from, string to)
        {
            int kept = 0;
            // never remove anything when the two folders are the same or one holds the other: the "copies" would be the files themselves
            if (SameOrInside(from, to) || SameOrInside(to, from)) { Log.Write("Not freeing the old folder: it is the same as (or holds) the new one"); return 0; }
            try
            {
                foreach (var f in new DirectoryInfo(from).EnumerateFiles("*", SearchOption.AllDirectories).ToList())
                {
                    string dest = Path.Combine(to, f.FullName.Substring(from.TrimEnd('\\').Length + 1));
                    try
                    {
                        if (File.Exists(dest) && new FileInfo(dest).Length == f.Length) f.Delete();
                        else kept++;
                    }
                    catch { kept++; }
                }
                foreach (var d in new DirectoryInfo(from).EnumerateDirectories("*", SearchOption.AllDirectories).OrderByDescending(d => d.FullName.Length).ToList())
                    try { if (!d.EnumerateFileSystemInfos().Any()) d.Delete(); } catch { }
                try { if (!Directory.EnumerateFileSystemEntries(from).Any()) Directory.Delete(from); } catch { }
            }
            catch (Exception ex) { Log.Write("Freeing the old folder", ex); }
            return kept;
        }
    }
}
