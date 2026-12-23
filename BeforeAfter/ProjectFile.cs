using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace ElhattabBeforeAfter
{
    /// <summary>A project file (.ecases): one zip with project.json and a copy of every photo, so it opens the same on any PC.</summary>
    public static class ProjectFile
    {
        public const string Ext = ".ecases";

        public static void Save(Doc d, string file)
        {
            string tmp = file + ".part";
            if (File.Exists(tmp)) File.Delete(tmp);
            using (var z = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("project.json").Open(), new UTF8Encoding(false))) w.Write(d.ToJson());
                foreach (var id in d.Cases.SelectMany(c => new[] { c.Before.Id, c.After.Id }).Where(x => !string.IsNullOrEmpty(x)).Distinct())
                    if (File.Exists(PhotoStore.PathOf(id))) z.CreateEntryFromFile(PhotoStore.PathOf(id), "photos/" + id, CompressionLevel.NoCompression);
            }
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
        }

        public static Doc Load(string file)
        {
            using (var z = ZipFile.OpenRead(file))
            {
                var e = z.GetEntry("project.json"); if (e == null) throw new InvalidDataException("This is not an Elhattab Before After project.");
                Doc d; using (var r = new StreamReader(e.Open(), Encoding.UTF8)) d = Doc.FromJson(r.ReadToEnd());
                foreach (var p in d.Cases.SelectMany(c => new[] { c.Before, c.After }).Where(x => x.Has))
                {
                    if (p.Id != Path.GetFileName(p.Id) || !PhotoStore.IsPhoto(p.Id)) throw new InvalidDataException("This project has a photo with a wrong name.");
                    var f = z.GetEntry("photos/" + p.Id);
                    if (f != null) using (var s = f.Open()) PhotoStore.Add(p.Id, s); else if (!File.Exists(PhotoStore.PathOf(p.Id))) p.Id = "";
                }
                return d;
            }
        }

        // the work in progress is kept after every change, so closing the app or a power cut loses nothing
        static string Draft { get { return Path.Combine(AppData.Dir, "draft.json"); } }
        public static void SaveDraft(Doc d)
        {
            try { File.WriteAllText(Draft + ".new", d.ToJson(), Encoding.UTF8); if (File.Exists(Draft)) File.Replace(Draft + ".new", Draft, Draft + ".bak"); else File.Move(Draft + ".new", Draft); }
            catch (Exception ex) { Log.Write("Could not keep the draft", ex); }
        }
        public static Doc LoadDraft()
        {
            foreach (var f in new[] { Draft, Draft + ".bak" })
                try
                {
                    if (!File.Exists(f)) continue; var d = Doc.FromJson(File.ReadAllText(f, Encoding.UTF8));
                    foreach (var p in d.Cases.SelectMany(c => new[] { c.Before, c.After })) if (p.Has && !File.Exists(PhotoStore.PathOf(p.Id))) p.Id = "";
                    return d;
                }
                catch (Exception ex) { Log.Write("Could not read " + f, ex); }
            return null;
        }
    }
}
