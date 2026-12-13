using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ElhattabMontage
{
    /// <summary>A montage project file (.emontage): one file with the layout, every setting, every photo's place and edits,
    /// and a copy of each photo, so it opens the same on any PC even when the photos have moved.</summary>
    public static class ProjectFile
    {
        public const string Ext = ".emontage";
        const string Header = "Elhattab Montage project 1";

        public static string PhotoCache { get { var d = Path.Combine(AppData.Dir, "photos"); Directory.CreateDirectory(d); return d; } }

        public static string Text(Project p)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Header);
            sb.AppendLine("layout=" + KV.Escape(p.LayoutKey ?? ""));
            sb.AppendLine("[style]");
            sb.AppendLine(p.Style.Save());
            for (int i = 0; i < p.Slots.Count; i++)
            {
                var s = p.Slots[i];
                sb.AppendLine("[slot]");
                if (s.Photo != null)
                {
                    sb.AppendLine("file=photos/" + i + Path.GetExtension(s.Photo.Path).ToLowerInvariant());
                    sb.AppendLine("name=" + KV.Escape(s.Photo.Name));
                    sb.AppendLine("source=" + KV.Escape(s.Photo.Source));
                }
                sb.AppendLine(KV.Write(s));
                sb.AppendLine("[edit]");
                sb.AppendLine(KV.Write(s.Edit ?? new PhotoEdit()));
            }
            return sb.ToString();
        }

        /// <summary>Writes the project. Writes to a side file first, so a cut in power never leaves a broken project.</summary>
        public static void Save(Project p, string path, Bitmap thumb)
        {
            string tmp = path + ".saving";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var e = zip.CreateEntry("project.txt", CompressionLevel.Optimal);
                using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(Text(p));
                if (thumb != null)
                {
                    var t = zip.CreateEntry("thumb.jpg", CompressionLevel.NoCompression);
                    using (var ms = new MemoryStream())
                    {
                        thumb.Save(ms, ImageFormat.Jpeg);
                        using (var ts = t.Open()) ms.WriteTo(ts);
                    }
                }
                for (int i = 0; i < p.Slots.Count; i++)
                {
                    var ph = p.Slots[i].Photo;
                    if (ph == null) continue;
                    var ext = Path.GetExtension(ph.Path).ToLowerInvariant();
                    bool packed = ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".gif" || ext == ".cr3";
                    var pe = zip.CreateEntry("photos/" + i + ext, packed ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
                    using (var src = new FileStream(ph.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var dst = pe.Open()) src.CopyTo(dst);
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Opens a project. Its photos are copied out to this PC's photo folder (once) and read from there.</summary>
        public static Project Load(string path, List<string> problems)
        {
            var p = new Project();
            using (var zip = ZipFile.OpenRead(path))
            {
                var pe = zip.GetEntry("project.txt");
                if (pe == null) throw new Exception("This is not an Elhattab Montage project.");
                string text;
                using (var r = new StreamReader(pe.Open(), Encoding.UTF8)) text = r.ReadToEnd();
                var lines = text.Replace("\r", "").Split('\n');
                if (lines.Length == 0 || !lines[0].StartsWith("Elhattab Montage project")) throw new Exception("This is not an Elhattab Montage project.");

                string section = "";
                var styleLines = new List<string>();
                Slot slot = null;
                string file = null, name = null, source = null;
                Action finish = () =>
                {
                    if (slot == null) return;
                    if (file != null)
                    {
                        try
                        {
                            var entry = zip.GetEntry(file);
                            if (entry == null) throw new Exception("missing from the project");
                            string local = Extract(entry);
                            var ph = Photo.Load(local);
                            ph.Name = string.IsNullOrEmpty(name) ? Path.GetFileName(local) : name;
                            ph.Source = string.IsNullOrEmpty(source) ? local : source;
                            slot.Photo = ph;
                        }
                        catch (Exception ex) { problems.Add((name ?? file) + ": " + ex.Message); }
                    }
                    p.Slots.Add(slot);
                    slot = null; file = name = source = null;
                };

                foreach (var line in lines.Skip(1))
                {
                    if (line == "[style]") { section = "style"; continue; }
                    if (line == "[slot]") { finish(); slot = new Slot(); section = "slot"; continue; }
                    if (line == "[edit]") { section = "edit"; continue; }
                    if (line.Length == 0) continue;
                    if (section == "") { if (line.StartsWith("layout=")) p.LayoutKey = KV.Unescape(line.Substring(7)); }
                    else if (section == "style") styleLines.Add(line);
                    else if (section == "slot" && slot != null)
                    {
                        if (line.StartsWith("file=")) file = line.Substring(5);
                        else if (line.StartsWith("name=")) name = KV.Unescape(line.Substring(5));
                        else if (line.StartsWith("source=")) source = KV.Unescape(line.Substring(7));
                        else KV.Read(slot, new[] { line });
                    }
                    else if (section == "edit" && slot != null) KV.Read(slot.Edit, new[] { line });
                }
                finish();
                p.Style = Style.Load(string.Join("\n", styleLines));
            }
            if (p.Slots.Count == 0) p.Slots.Add(new Slot());
            while (p.Slots.Count > MainForm.MaxPhotos) p.Slots.RemoveAt(p.Slots.Count - 1);
            return p;
        }

        /// <summary>Copies one photo out of a project, named by its content so the same photo is kept only once.</summary>
        static string Extract(ZipArchiveEntry entry)
        {
            byte[] data;
            using (var s = entry.Open())
            using (var ms = new MemoryStream()) { s.CopyTo(ms); data = ms.ToArray(); }
            string hash;
            using (var sha = SHA1.Create()) hash = string.Concat(sha.ComputeHash(data).Take(10).Select(b => b.ToString("x2")));
            string local = Path.Combine(PhotoCache, hash + Path.GetExtension(entry.Name).ToLowerInvariant());
            if (!File.Exists(local) || new FileInfo(local).Length != data.Length) File.WriteAllBytes(local, data);
            else File.SetLastWriteTimeUtc(local, DateTime.UtcNow);
            return local;
        }

        public static Bitmap Thumb(string path)
        {
            try
            {
                using (var zip = ZipFile.OpenRead(path))
                {
                    var e = zip.GetEntry("thumb.jpg");
                    if (e == null) return null;
                    using (var s = e.Open())
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms); ms.Position = 0;
                        using (var img = Image.FromStream(ms)) return new Bitmap(img);
                    }
                }
            }
            catch { return null; }
        }

        public static int PhotoCount(string path)
        {
            try { using (var zip = ZipFile.OpenRead(path)) return zip.Entries.Count(e => e.FullName.StartsWith("photos/")); }
            catch { return 0; }
        }
    }

    /// <summary>Drafts (montages that were never saved as a project) and the list of recent projects.</summary>
    public static class Drafts
    {
        public static string Dir { get { var d = Path.Combine(AppData.Dir, "drafts"); Directory.CreateDirectory(d); return d; } }

        public static string NewPath() { return Path.Combine(Dir, "Draft " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ProjectFile.Ext); }

        public static bool IsDraft(string path)
        {
            try { return path != null && string.Equals(Path.GetFullPath(Path.GetDirectoryName(path)), Path.GetFullPath(Dir), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        public static List<FileInfo> List()
        {
            try
            {
                var all = new DirectoryInfo(Dir).GetFiles("*" + ProjectFile.Ext).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
                // keep the newest 40
                foreach (var old in all.Skip(40)) try { old.Delete(); } catch { }
                return all.Take(40).ToList();
            }
            catch { return new List<FileInfo>(); }
        }

        public static List<string> Recent()
        {
            return AppData.Get("recent").Split('|').Where(x => x.Length > 0 && File.Exists(x)).Take(10).ToList();
        }

        public static void AddRecent(string path)
        {
            if (string.IsNullOrEmpty(path) || IsDraft(path)) return;
            var list = AppData.Get("recent").Split('|').Where(x => x.Length > 0 && !string.Equals(x, path, StringComparison.OrdinalIgnoreCase)).ToList();
            list.Insert(0, path);
            AppData.Set("recent", string.Join("|", list.Take(10)));
        }

        /// <summary>Removes photos copied out of projects that have not been used for 90 days.</summary>
        public static void TidyPhotoCache()
        {
            try
            {
                foreach (var f in new DirectoryInfo(ProjectFile.PhotoCache).GetFiles())
                    if ((DateTime.UtcNow - f.LastWriteTimeUtc).TotalDays > 90) f.Delete();
            }
            catch { }
        }
    }
}
