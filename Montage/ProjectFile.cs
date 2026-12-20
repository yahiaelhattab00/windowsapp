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
        const string Header = "Elhattab Montage project 2";

        public static string PhotoCache { get { var d = Path.Combine(AppData.Dir, "photos"); Directory.CreateDirectory(d); return d; } }

        static string ExtOf(Photo ph) { return Path.GetExtension(ph.Path).ToLowerInvariant(); }

        /// <summary>Every photo the project keeps, with its name inside the project file.</summary>
        static IEnumerable<Tuple<string, Photo>> Packed(Document d)
        {
            for (int pi = 0; pi < d.Pages.Count; pi++)
            {
                var p = d.Pages[pi];
                for (int i = 0; i < p.Slots.Count; i++)
                    if (p.Slots[i].Photo != null) yield return Tuple.Create("photos/" + pi + "-" + i + ExtOf(p.Slots[i].Photo), p.Slots[i].Photo);
                for (int j = 0; j < p.Items.Count; j++)
                {
                    var sl = p.Items[j].Slot;
                    if (sl != null && sl.Photo != null) yield return Tuple.Create("photos/" + pi + "-item" + j + ExtOf(sl.Photo), sl.Photo);
                }
            }
        }

        public static string Text(Document d)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Header);
            for (int pi = 0; pi < d.Pages.Count; pi++)
            {
                var p = d.Pages[pi];
                sb.AppendLine("[page]");
                sb.AppendLine("layout=" + KV.Escape(p.LayoutKey ?? ""));
                sb.AppendLine("[style]");
                sb.AppendLine(p.Style.Save());
                for (int i = 0; i < p.Slots.Count; i++)
                {
                    var s = p.Slots[i];
                    sb.AppendLine("[slot]");
                    if (s.Photo != null)
                    {
                        sb.AppendLine("file=photos/" + pi + "-" + i + ExtOf(s.Photo));
                        sb.AppendLine("name=" + KV.Escape(s.Photo.Name));
                        sb.AppendLine("source=" + KV.Escape(s.Photo.Source));
                    }
                    sb.AppendLine(KV.Write(s));
                    sb.AppendLine("[edit]");
                    sb.AppendLine(KV.Write(s.Edit ?? new PhotoEdit()));
                }
                for (int j = 0; j < p.Items.Count; j++)
                {
                    var it = p.Items[j];
                    sb.AppendLine("[item]");
                    sb.AppendLine(KV.Write(it));
                    if (it.Slot != null)
                    {
                        if (it.Slot.Photo != null)
                        {
                            sb.AppendLine("photofile=photos/" + pi + "-item" + j + ExtOf(it.Slot.Photo));
                            sb.AppendLine("photoname=" + KV.Escape(it.Slot.Photo.Name));
                            sb.AppendLine("photosource=" + KV.Escape(it.Slot.Photo.Source));
                        }
                        sb.AppendLine("[itemslot]");
                        sb.AppendLine(KV.Write(it.Slot));
                        sb.AppendLine("[itemedit]");
                        sb.AppendLine(KV.Write(it.Slot.Edit ?? new PhotoEdit()));
                    }
                }
            }
            return sb.ToString();
        }

        public static void Save(Project p, string path, Bitmap thumb) { Save(Document.Of(p), path, thumb); }

        /// <summary>Writes the project. Writes to a side file first, so a cut in power never leaves a broken project.</summary>
        public static void Save(Document d, string path, Bitmap thumb)
        {
            string tmp = path + ".saving";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var e = zip.CreateEntry("project.txt", CompressionLevel.Optimal);
                using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(Text(d));
                if (thumb != null)
                {
                    var t = zip.CreateEntry("thumb.jpg", CompressionLevel.NoCompression);
                    using (var ms = new MemoryStream())
                    {
                        thumb.Save(ms, ImageFormat.Jpeg);
                        using (var ts = t.Open()) ms.WriteTo(ts);
                    }
                }
                foreach (var pk in Packed(d))
                {
                    var ext = ExtOf(pk.Item2);
                    bool packed = ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".gif" || ext == ".cr3";
                    var pe = zip.CreateEntry(pk.Item1, packed ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
                    using (var src = new FileStream(pk.Item2.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var dst = pe.Open()) src.CopyTo(dst);
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Opens a project (2.0 with pages and items, or a 1.x one-page project).
        /// Its photos are copied out to this PC's photo folder (once) and read from there.</summary>
        public static Document Load(string path, List<string> problems)
        {
            var d = new Document();
            using (var zip = ZipFile.OpenRead(path))
            {
                var pe = zip.GetEntry("project.txt");
                if (pe == null) throw new Exception("This is not an Elhattab Montage project.");
                string text;
                using (var r = new StreamReader(pe.Open(), Encoding.UTF8)) text = r.ReadToEnd();
                var lines = text.Replace("\r", "").Split('\n');
                if (lines.Length == 0 || !lines[0].StartsWith("Elhattab Montage project")) throw new Exception("This is not an Elhattab Montage project.");

                Func<string, string, string, Photo> photo = (file, name, source) =>
                {
                    try
                    {
                        var entry = zip.GetEntry(file);
                        if (entry == null) throw new Exception("missing from the project");
                        string local = Extract(entry);
                        var ph = Photo.Load(local);
                        ph.Name = string.IsNullOrEmpty(name) ? Path.GetFileName(local) : name;
                        ph.Source = string.IsNullOrEmpty(source) ? local : source;
                        return ph;
                    }
                    catch (Exception ex) { problems.Add((name ?? file) + ": " + ex.Message); return null; }
                };

                Project page = null;
                var styleLines = new List<string>();
                string section = "";
                Slot slot = null; string file = null, name = null, source = null;
                Item item = null; string ifile = null, iname = null, isource = null;

                Action finishSlot = () =>
                {
                    if (slot == null) return;
                    if (file != null) slot.Photo = photo(file, name, source);
                    page.Slots.Add(slot);
                    slot = null; file = name = source = null;
                };
                Action finishItem = () =>
                {
                    if (item == null) return;
                    if (item.Kind == ItemKind.Photo)
                    {
                        if (item.Slot == null) item.Slot = new Slot();
                        if (ifile != null) item.Slot.Photo = photo(ifile, iname, isource);
                        if (item.Slot.Photo != null) page.Items.Add(item);
                    }
                    else { item.Slot = null; page.Items.Add(item); }
                    item = null; ifile = iname = isource = null;
                };
                Action finishPage = () =>
                {
                    if (page == null) return;
                    finishSlot(); finishItem();
                    page.Style = Style.Load(string.Join("\n", styleLines));
                    styleLines.Clear();
                    while (page.Slots.Count > MainForm.MaxPhotos) page.Slots.RemoveAt(page.Slots.Count - 1);
                    d.Pages.Add(page);
                    page = null;
                };
                Action need = () => { if (page == null) page = new Project(); };

                foreach (var line in lines.Skip(1))
                {
                    if (line == "[page]") { finishPage(); page = new Project(); section = "page"; continue; }
                    if (line == "[style]") { need(); finishSlot(); finishItem(); section = "style"; continue; }
                    if (line == "[slot]") { need(); finishSlot(); finishItem(); slot = new Slot(); section = "slot"; continue; }
                    if (line == "[edit]") { section = "edit"; continue; }
                    if (line == "[item]") { need(); finishSlot(); finishItem(); item = new Item(); section = "item"; continue; }
                    if (line == "[itemslot]") { if (item != null && item.Slot == null) item.Slot = new Slot(); section = "itemslot"; continue; }
                    if (line == "[itemedit]") { section = "itemedit"; continue; }
                    if (line.Length == 0) continue;
                    if (section == "" || section == "page") { if (line.StartsWith("layout=")) { need(); page.LayoutKey = KV.Unescape(line.Substring(7)); } }
                    else if (section == "style") styleLines.Add(line);
                    else if (section == "slot" && slot != null)
                    {
                        if (line.StartsWith("file=")) file = line.Substring(5);
                        else if (line.StartsWith("name=")) name = KV.Unescape(line.Substring(5));
                        else if (line.StartsWith("source=")) source = KV.Unescape(line.Substring(7));
                        else KV.Read(slot, new[] { line });
                    }
                    else if (section == "edit" && slot != null) KV.Read(slot.Edit, new[] { line });
                    else if (section == "item" && item != null)
                    {
                        if (line.StartsWith("photofile=")) ifile = line.Substring(10);
                        else if (line.StartsWith("photoname=")) iname = KV.Unescape(line.Substring(10));
                        else if (line.StartsWith("photosource=")) isource = KV.Unescape(line.Substring(12));
                        else KV.Read(item, new[] { line });
                    }
                    else if (section == "itemslot" && item != null && item.Slot != null) KV.Read(item.Slot, new[] { line });
                    else if (section == "itemedit" && item != null && item.Slot != null) KV.Read(item.Slot.Edit, new[] { line });
                }
                finishPage();
            }
            if (d.Pages.Count == 0) d.Pages.Add(new Project());
            foreach (var p in d.Pages) if (p.Slots.Count == 0 && p.Items.Count == 0) p.Slots.Add(new Slot());
            // every page has the first page's size
            foreach (var p in d.Pages.Skip(1)) { p.Style.Width = d.Pages[0].Style.Width; p.Style.Height = d.Pages[0].Style.Height; p.Style.SizeName = d.Pages[0].Style.SizeName; }
            return d;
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

        /// <summary>True when a project has photos or free items (so it is worth listing as a draft).</summary>
        public static bool HasContent(string path)
        {
            try
            {
                using (var zip = ZipFile.OpenRead(path))
                {
                    if (zip.Entries.Any(e => e.FullName.StartsWith("photos/"))) return true;
                    var pe = zip.GetEntry("project.txt");
                    if (pe == null) return false;
                    using (var r = new StreamReader(pe.Open(), Encoding.UTF8)) return r.ReadToEnd().Contains("\n[item]");
                }
            }
            catch { return false; }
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
