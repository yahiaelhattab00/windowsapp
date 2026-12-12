using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Outside images kept with a patient beside the X-rays: a panorama from a centre, intra-oral or face photos,
    /// a scan of a referral. Stored in this app's folder: photos\&lt;patient&gt;\ with a small photos.json list.</summary>
    public class Photo
    {
        public string File { get; set; }      // file name inside the patient's photos folder
        public string Kind { get; set; }      // Photo, Panorama, Other
        public string Added { get; set; }     // yyyy-MM-dd HH:mm:ss
        public string Note { get; set; }
        public Photo() { File = ""; Kind = "Photo"; Added = Store.Now(); Note = ""; }
    }

    public static class Photos
    {
        public static readonly string[] Kinds = { "Photo", "Panorama", "Other" };
        public static readonly string[] Exts = { ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".gif", ".heic", ".webp", ".pdf" };
        public static event Action<string> Changed;
        static readonly object L = new object();

        public static string Root { get { return Path.Combine(Store.DataDir, "photos"); } }
        public static string Dir(string pid) { return Path.Combine(Root, Safe(pid)); }
        static string Safe(string s) { foreach (var c in Path.GetInvalidFileNameChars()) s = (s ?? "").Replace(c, '_'); return s; }
        static string ListPath(string pid) { return Path.Combine(Dir(pid), "photos.json"); }
        public static string FullPath(string pid, Photo p) { return Path.Combine(Dir(pid), p.File); }
        public static bool IsImage(string file) { var e = Path.GetExtension(file).ToLowerInvariant(); return e != ".pdf" && e != ".heic"; }
        public static bool Accepts(string file) { return Exts.Contains(Path.GetExtension(file ?? "").ToLowerInvariant()); }

        public static List<Photo> Of(string pid)
        {
            if (string.IsNullOrEmpty(pid)) return new List<Photo>();
            lock (L)
            {
                try
                {
                    var f = ListPath(pid);
                    if (!System.IO.File.Exists(f)) return new List<Photo>();
                    var list = new JavaScriptSerializer().Deserialize<List<Photo>>(System.IO.File.ReadAllText(f)) ?? new List<Photo>();
                    return list.Where(p => p != null && !string.IsNullOrEmpty(p.File) && System.IO.File.Exists(FullPath(pid, p))).OrderBy(p => p.Added).ToList();
                }
                catch (Exception ex) { Log.Write("Photos list unreadable for " + pid, ex); return new List<Photo>(); }
            }
        }

        static void Save(string pid, List<Photo> list)
        {
            Directory.CreateDirectory(Dir(pid));
            Store.WriteAtomic(ListPath(pid), new JavaScriptSerializer().Serialize(list));
            var c = Changed; if (c != null) c(pid);
        }

        static List<Photo> All(string pid)
        {
            try { var f = ListPath(pid); return System.IO.File.Exists(f) ? new JavaScriptSerializer().Deserialize<List<Photo>>(System.IO.File.ReadAllText(f)) ?? new List<Photo>() : new List<Photo>(); }
            catch { return new List<Photo>(); }
        }

        /// <summary>Copies the file into the patient's photos folder (the original stays where it was).</summary>
        public static Photo Add(string pid, string source, string kind = null)
        {
            lock (L)
            {
                Directory.CreateDirectory(Dir(pid));
                string ext = Path.GetExtension(source).ToLowerInvariant();
                string name = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext;
                System.IO.File.Copy(source, Path.Combine(Dir(pid), name), false);
                if (kind == null) kind = Guess(source);
                var p = new Photo { File = name, Kind = kind, Note = Path.GetFileNameWithoutExtension(source) };
                var list = All(pid); list.Add(p); Save(pid, list);
                Log.Write("Photo added for " + pid + " (" + kind + ")");
                return p;
            }
        }

        /// <summary>A wide picture is most likely a panorama.</summary>
        static string Guess(string file)
        {
            var n = Path.GetFileName(file).ToLowerInvariant();
            if (n.Contains("pano") || n.Contains("opg") || n.Contains("بانو")) return "Panorama";
            if (!IsImage(file)) return "Other";
            try
            {
                using (var fs = System.IO.File.OpenRead(file))
                using (var im = Image.FromStream(fs, false, false))
                    if (im.Width > im.Height * 1.8) return "Panorama";
            }
            catch { }
            return "Photo";
        }

        public static void Update(string pid, Photo p)
        {
            lock (L) { var list = All(pid); int i = list.FindIndex(x => x.File == p.File); if (i >= 0) list[i] = p; else list.Add(p); Save(pid, list); }
        }

        /// <summary>Takes it off the patient: the file moves to a "removed" folder beside it (never erased).</summary>
        public static void Remove(string pid, Photo p)
        {
            lock (L)
            {
                var list = All(pid); list.RemoveAll(x => x.File == p.File);
                try
                {
                    var bin = Path.Combine(Dir(pid), "removed"); Directory.CreateDirectory(bin);
                    var to = Path.Combine(bin, p.File);
                    if (!System.IO.File.Exists(to)) System.IO.File.Move(FullPath(pid, p), to);
                }
                catch (Exception ex) { Log.Write("Photo file not moved to removed", ex); }
                Save(pid, list);
            }
        }

        /// <summary>From a backup: adds the photos this PC doesn't have yet.</summary>
        public static int Restore(string pid, string fromDir, List<Photo> list)
        {
            int n = 0;
            if (list == null || list.Count == 0 || !Directory.Exists(fromDir)) return 0;
            lock (L)
            {
                var have = All(pid);
                Directory.CreateDirectory(Dir(pid));
                foreach (var p in list)
                {
                    if (p == null || string.IsNullOrEmpty(p.File) || have.Any(h => h.File == p.File)) continue;
                    var src = Path.Combine(fromDir, p.File);
                    if (!System.IO.File.Exists(src)) continue;
                    var to = Path.Combine(Dir(pid), p.File);
                    if (!System.IO.File.Exists(to)) System.IO.File.Copy(src, to, false);
                    have.Add(p); n++;
                }
                if (n > 0) Save(pid, have);
            }
            return n;
        }

        static readonly Dictionary<string, Bitmap> thumbs = new Dictionary<string, Bitmap>();
        public static Bitmap Thumb(string path, int size)
        {
            string key = path + "|" + size;
            lock (thumbs)
            {
                Bitmap b;
                if (thumbs.TryGetValue(key, out b)) return b;
                b = new Bitmap(size, size);
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.FromArgb(24, 28, 30)); g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    try
                    {
                        if (!IsImage(path)) throw new Exception("not a picture");
                        using (var fs = System.IO.File.OpenRead(path))
                        using (var im = Image.FromStream(fs, false, false))
                        {
                            float k = Math.Min((float)size / im.Width, (float)size / im.Height);
                            float w = im.Width * k, h = im.Height * k;
                            g.DrawImage(im, (size - w) / 2, (size - h) / 2, w, h);
                        }
                    }
                    catch
                    {
                        TextRenderer.DrawText(g, Path.GetExtension(path).TrimStart('.').ToUpperInvariant(), Theme.Bold, new Rectangle(0, 0, size, size), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }
                }
                if (thumbs.Count > 300) { foreach (var v in thumbs.Values) v.Dispose(); thumbs.Clear(); }
                thumbs[key] = b;
                return b;
            }
        }
    }

    /// <summary>The "Photos and panoramas" strip on the patient page: add, drop files from Explorer, open, note, remove.</summary>
    public class PhotoStrip : Panel
    {
        readonly FlowLayoutPanel flow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true, Padding = new Padding(0, 2, 0, 0) };
        readonly Label title = new Label { Text = "PHOTOS AND PANORAMAS", AutoSize = true, Font = Theme.Caps, Location = new Point(2, 8) };
        readonly Label empty = new Label { AutoSize = true, Font = Theme.Small, Text = "None yet. Drop pictures here from your PC, or press Add." };
        readonly Pill add;
        string pid;
        const int Tile = 96;

        public PhotoStrip()
        {
            Height = 150; Padding = new Padding(0, 34, 0, 4); AllowDrop = true; flow.AllowDrop = true;
            add = Theme.Btn("Add…", (s, e) => AddFiles(null), 0); add.Glyph = ""; add.Height = 30; add.AutoWidth();
            add.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Controls.Add(flow); Controls.Add(title); Controls.Add(add);
            Resize += (s, e) => add.Location = new Point(Width - add.Width - 4, 0);
            DragEnter += OnDragEnter; flow.DragEnter += OnDragEnter;
            DragDrop += OnDrop; flow.DragDrop += OnDrop;
            Photos.Changed += id => { if (id == pid && IsHandleCreated) BeginInvoke((Action)Fill); };
            Recolor();
        }

        public void Recolor()
        {
            BackColor = flow.BackColor = Theme.Panel; title.ForeColor = Theme.Dim; empty.ForeColor = Theme.Dim; empty.BackColor = Theme.Panel;
        }

        public void ShowFor(string patientId) { pid = patientId; Fill(); }

        void Fill()
        {
            flow.SuspendLayout();
            foreach (Control c in flow.Controls.Cast<Control>().ToList()) { flow.Controls.Remove(c); if (c != empty) c.Dispose(); }
            var list = string.IsNullOrEmpty(pid) ? new List<Photo>() : Photos.Of(pid);
            if (list.Count == 0) { empty.Margin = new Padding(2, 4, 0, 0); flow.Controls.Add(empty); }
            Height = list.Count == 0 ? 64 : 150;
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i]; int idx = i;
                var t = new PictureBox { Size = new Size(Tile, Tile), SizeMode = PictureBoxSizeMode.Zoom, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 8, 0), BackColor = Color.FromArgb(24, 28, 30) };
                t.Image = Photos.Thumb(Photos.FullPath(pid, p), Tile);
                var tip = p.Kind + (string.IsNullOrEmpty(p.Note) ? "" : " · " + p.Note) + "\nAdded " + p.Added;
                new ToolTip().SetToolTip(t, tip);
                t.DoubleClick += (s, e) => Open(list, idx);
                t.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) Menu(p, list, idx).Show(t, e.Location); };
                t.Paint += (s, e) =>
                {
                    if (p.Kind == "Photo") return;
                    var r = new Rectangle(4, Tile - 20, TextRenderer.MeasureText(p.Kind, Theme.Small).Width + 8, 16);
                    using (var b = new SolidBrush(Color.FromArgb(180, 0, 0, 0))) e.Graphics.FillRectangle(b, r);
                    TextRenderer.DrawText(e.Graphics, p.Kind, Theme.Small, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                };
                flow.Controls.Add(t);
            }
            flow.ResumeLayout();
        }

        ContextMenuStrip Menu(Photo p, List<Photo> list, int idx)
        {
            var m = new ContextMenuStrip();
            m.Items.Add("Open", null, (s, e) => Open(list, idx));
            m.Items.Add("Open with Windows", null, (s, e) => { try { Process.Start(Photos.FullPath(pid, p)); } catch (Exception ex) { MessageBox.Show(FindForm(), "Couldn't open it: " + ex.Message, "Photos"); } });
            m.Items.Add("Note…", null, (s, e) =>
            {
                var t = Ask.Text(FindForm(), "Note", "A note for this picture:", p.Note ?? "");
                if (t == null) return; p.Note = t.Trim(); Photos.Update(pid, p);
            });
            var kind = new ToolStripMenuItem("Kind");
            foreach (var k in Photos.Kinds) { var kk = k; var it = new ToolStripMenuItem(k, null, (s, e) => { p.Kind = kk; Photos.Update(pid, p); }) { Checked = p.Kind == k }; kind.DropDownItems.Add(it); }
            m.Items.Add(kind);
            m.Items.Add("Show in folder", null, (s, e) => { try { Process.Start("explorer.exe", "/select,\"" + Photos.FullPath(pid, p) + "\""); } catch { } });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Remove from this patient", null, (s, e) =>
            {
                if (MessageBox.Show(FindForm(), "Remove this picture from the patient?\n\nThe file is kept in the patient's photos folder, under \"removed\".", "Photos", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                Photos.Remove(pid, p);
            });
            return m;
        }

        void Open(List<Photo> list, int idx)
        {
            var p = list[idx];
            if (!Photos.IsImage(p.File)) { try { Process.Start(Photos.FullPath(pid, p)); } catch { } return; }
            var f = new PhotoViewer(pid, list.Where(x => Photos.IsImage(x.File)).ToList(), p);
            f.Show(FindForm());
        }

        void OnDragEnter(object s, DragEventArgs e)
        {
            if (string.IsNullOrEmpty(pid) || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Any(Photos.Accepts)) e.Effect = DragDropEffects.Copy;
        }

        void OnDrop(object s, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null) AddFiles(files);
        }

        void AddFiles(string[] files)
        {
            if (string.IsNullOrEmpty(pid)) return;
            if (files == null)
                using (var d = new OpenFileDialog { Title = "Add photos or a panorama", Multiselect = true, Filter = "Pictures and PDF|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif;*.webp;*.heic;*.pdf|All files|*.*" })
                {
                    if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                    files = d.FileNames;
                }
            int n = 0;
            foreach (var f in files.Where(Photos.Accepts))
                try { Photos.Add(pid, f); n++; } catch (Exception ex) { Log.Write("Photo not added", ex); MessageBox.Show(FindForm(), "Couldn't add " + Path.GetFileName(f) + ": " + ex.Message, "Photos"); }
            if (n == 0 && files.Length > 0 && !files.Any(Photos.Accepts)) MessageBox.Show(FindForm(), "Only pictures (JPG, PNG, TIFF, BMP…) and PDF files can be added here. X-rays go in through the Inbox.", "Photos");
        }
    }

    /// <summary>Big view of a photo: zoom with the wheel, drag to move, ← → for the next one, Esc closes.</summary>
    public class PhotoViewer : Form
    {
        readonly string pid; readonly List<Photo> list; int i;
        Image img; float zoom = 0; PointF off; Point drag; bool dragging;
        readonly Label cap = new Label { Dock = DockStyle.Bottom, Height = 30, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.Gainsboro, BackColor = Color.FromArgb(18, 20, 22) };

        public PhotoViewer(string pid, List<Photo> list, Photo start)
        {
            this.pid = pid; this.list = list; i = Math.Max(0, list.FindIndex(x => x.File == start.File));
            Text = "Photo"; BackColor = Color.FromArgb(12, 14, 16); StartPosition = FormStartPosition.CenterParent; Size = new Size(1100, 760); KeyPreview = true; ShowInTaskbar = false;
            DoubleBuffered = true; Font = Theme.UiFont; Controls.Add(cap);
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
                else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.PageDown) Go(1);
                else if (e.KeyCode == Keys.Left || e.KeyCode == Keys.PageUp) Go(-1);
                else if (e.KeyCode == Keys.D0 || e.KeyCode == Keys.Home) { zoom = 0; Invalidate(); }
            };
            MouseWheel += (s, e) =>
            {
                if (img == null) return;
                float z0 = Zoom(); float z1 = Math.Max(0.05f, Math.Min(12f, z0 * (e.Delta > 0 ? 1.2f : 1 / 1.2f)));
                var c = Center(z0);
                float ix = (e.X - c.X) / z0, iy = (e.Y - c.Y) / z0;
                zoom = z1;
                off = new PointF(e.X - ix * z1 - (ClientSize.Width - img.Width * z1) / 2, e.Y - iy * z1 - (ClientSize.Height - cap.Height - img.Height * z1) / 2);
                Invalidate();
            };
            MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { dragging = true; drag = e.Location; Cursor = Cursors.SizeAll; } };
            MouseMove += (s, e) => { if (!dragging) return; if (zoom == 0) zoom = Zoom(); off.X += e.X - drag.X; off.Y += e.Y - drag.Y; drag = e.Location; Invalidate(); };
            MouseUp += (s, e) => { dragging = false; Cursor = Cursors.Default; };
            DoubleClick += (s, e) => { zoom = 0; off = PointF.Empty; Invalidate(); };
            Resize += (s, e) => Invalidate();
            FormClosed += (s, e) => { if (img != null) img.Dispose(); };
            Load_();
        }

        void Go(int d) { if (list.Count < 2) return; i = (i + d + list.Count) % list.Count; Load_(); }

        void Load_()
        {
            if (img != null) { img.Dispose(); img = null; }
            zoom = 0; off = PointF.Empty;
            var p = list[i];
            try { using (var fs = File.OpenRead(Photos.FullPath(pid, p))) img = new Bitmap(Image.FromStream(fs)); }
            catch (Exception ex) { Log.Write("Photo unreadable", ex); }
            cap.Text = p.Kind + (string.IsNullOrEmpty(p.Note) ? "" : " · " + p.Note) + " · added " + p.Added.Substring(0, Math.Min(10, p.Added.Length)) + (list.Count > 1 ? "   (" + (i + 1) + " of " + list.Count + ", ← → for the others)" : "");
            Invalidate();
        }

        float Zoom()
        {
            if (zoom > 0) return zoom;
            if (img == null) return 1;
            return Math.Min((float)ClientSize.Width / img.Width, (float)(ClientSize.Height - cap.Height) / img.Height) * 0.97f;
        }
        PointF Center(float z) { return new PointF((ClientSize.Width - img.Width * z) / 2 + (zoom > 0 ? off.X : 0), (ClientSize.Height - cap.Height - img.Height * z) / 2 + (zoom > 0 ? off.Y : 0)); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (img == null) { TextRenderer.DrawText(e.Graphics, "This picture can't be shown.", Theme.UiFont, ClientRectangle, Color.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
            float z = Zoom(); var c = Center(z);
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(img, c.X, c.Y, img.Width * z, img.Height * z);
        }
    }
}
