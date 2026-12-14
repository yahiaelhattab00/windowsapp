using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Pages of X-rays: 1 to 6 on a page, portrait or landscape, with the clinic's name, address and logo at the top.
    /// Used for printing and for PDF.</summary>
    public class PrintSheet : IDisposable
    {
        public List<XImage> Items = new List<XImage>();
        public int PerPage = 1;
        public bool Landscape;
        public bool Heading = true;
        /// <summary>Optional picture for an X-ray (the viewer passes its own, with the marks drawn); null = drawn from the file.</summary>
        public Func<XImage, Bitmap> Custom;

        readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();
        Image logo; bool logoTried;

        public int Pages { get { return Math.Max(1, (Items.Count + PerPage - 1) / PerPage); } }

        void Grid(out int cols, out int rows)
        {
            switch (PerPage)
            {
                case 2: cols = Landscape ? 2 : 1; rows = Landscape ? 1 : 2; break;
                case 3: cols = Landscape ? 3 : 1; rows = Landscape ? 1 : 3; break;
                case 4: cols = 2; rows = 2; break;
                case 5: case 6: cols = Landscape ? 3 : 2; rows = Landscape ? 2 : 3; break;
                default: cols = 1; rows = 1; break;
            }
        }

        Bitmap Pic(XImage x)
        {
            Bitmap b;
            if (cache.TryGetValue(x.Id, out b)) return b;
            try { b = Custom != null ? Custom(x) : null; if (b == null) b = Exporter.Rendered(x); }
            catch (Exception ex) { Log.Write("Can't draw X-ray for printing " + x.Id, ex); b = null; }
            if (cache.Count > 18) { foreach (var v in cache.Values) if (v != null) v.Dispose(); cache.Clear(); }
            cache[x.Id] = b;
            return b;
        }

        /// <summary>Draws page number <paramref name="page"/> (from 0) inside the printable area.</summary>
        public void Draw(Graphics g, RectangleF m, int page, float perInch)
        {
            var st = Settings.Current ?? new Settings();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float top = m.Top;
            float unit = Math.Max(0.5f, Math.Min(2f, Math.Min(m.Width, m.Height) / perInch / 6.3f));   // 1 on A4
            float u = perInch / 100f * unit;                      // 1/100 inch on the page, in the page's units
            using (var fBig = new Font("Segoe UI Semibold", 15f * unit, GraphicsUnit.Point))
            using (var fMid = new Font("Segoe UI", 10f * unit, GraphicsUnit.Point))
            using (var fSmall = new Font("Segoe UI", 8.5f * unit, GraphicsUnit.Point))
            using (var fCap = new Font("Segoe UI Semibold", 9f * unit, GraphicsUnit.Point))
            {
                if (Heading)
                {
                    if (!logoTried) { logoTried = true; logo = Settings.LoadLogo(st); }
                    string clinic = (st.ClinicName ?? "").Trim(), dr = (st.Dentist ?? "").Trim(), addr = (st.ClinicAddress ?? "").Trim();
                    if (clinic != "" || dr != "" || addr != "" || logo != null)
                    {
                        float ls = 70 * u, lh = 0;
                        if (logo != null) { float k0 = Math.Min(ls / logo.Width, ls / logo.Height); g.DrawImage(logo, m.Right - logo.Width * k0, top, logo.Width * k0, logo.Height * k0); lh = logo.Height * k0; }
                        float y0 = top, tw = m.Width - (logo != null ? ls + 14 * u : 0);
                        if (clinic != "") { g.DrawString(clinic, fBig, Brushes.Black, new RectangleF(m.Left, y0, tw, fBig.GetHeight(g) * 1.3f)); y0 += fBig.GetHeight(g) * 1.25f; }
                        if (dr != "") { g.DrawString(dr, fMid, Brushes.Black, new RectangleF(m.Left, y0, tw, fMid.GetHeight(g) * 1.3f)); y0 += fMid.GetHeight(g) * 1.2f; }
                        foreach (var line in addr.Replace("\r", "").Split('\n'))
                            if (line.Trim() != "") { g.DrawString(line.Trim(), fSmall, Brushes.DimGray, new RectangleF(m.Left, y0, tw, fSmall.GetHeight(g) * 1.3f)); y0 += fSmall.GetHeight(g) * 1.2f; }
                        top = Math.Max(y0, top + lh) + 6 * u;
                        using (var pen = new Pen(Color.Gray, Math.Max(1f, u))) g.DrawLine(pen, m.Left, top, m.Right, top);
                        top += 8 * u;
                    }
                }

                var items = Items.Skip(page * PerPage).Take(PerPage).ToList();
                var pids = Items.Select(i => i.PatientId).Distinct().ToList();
                bool onePatient = pids.Count == 1;
                if (onePatient)
                {
                    var p = Store.GetPatient(pids[0]);
                    if (p != null)
                    {
                        string line = p.Name + (string.IsNullOrEmpty(p.Code) ? "" : "   ·   #" + p.Code) + (p.AgeText != "" ? "   ·   " + p.AgeText + " years" : "") + (p.Gender != "" ? "   ·   " + p.Gender : "");
                        g.DrawString(line, fCap, Brushes.Black, new RectangleF(m.Left, top, m.Width, fCap.GetHeight(g) * 1.4f));
                        top += fCap.GetHeight(g) * 1.6f;
                    }
                }

                float foot = fSmall.GetHeight(g) * 1.5f;
                string footText = "Printed " + DateTime.Now.ToString("dd/MM/yyyy") + (Pages > 1 ? "   ·   Page " + (page + 1) + " of " + Pages : "");
                g.DrawString(footText, fSmall, Brushes.Gray, new RectangleF(m.Left, m.Bottom - foot, m.Width, foot));

                int cols, rows; Grid(out cols, out rows);
                float gap = 10 * u;
                var area = new RectangleF(m.Left, top, m.Width, m.Bottom - foot - top - 4 * u);
                float cw = (area.Width - gap * (cols - 1)) / cols, ch = (area.Height - gap * (rows - 1)) / rows;
                float capH = fSmall.GetHeight(g) * (onePatient ? 1.4f : 2.6f);
                for (int i = 0; i < items.Count; i++)
                {
                    var x = items[i];
                    int c = i % cols, r = i / cols;
                    var cell = new RectangleF(area.Left + c * (cw + gap), area.Top + r * (ch + gap), cw, ch);
                    var picBox = new RectangleF(cell.Left, cell.Top, cell.Width, cell.Height - capH);
                    var pic = Pic(x);
                    if (pic != null)
                    {
                        float k = Math.Min(picBox.Width / pic.Width, picBox.Height / pic.Height);
                        float w = pic.Width * k, h = pic.Height * k;
                        g.DrawImage(pic, picBox.Left + (picBox.Width - w) / 2, picBox.Top + (picBox.Height - h) / 2, w, h);
                    }
                    else g.DrawString("This X-ray can't be opened.", fSmall, Brushes.Gray, picBox, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
                    string cap = Teeth.Describe(x.Teeth);
                    if (x.TakenAt != DateTime.MinValue) cap = (cap == "" ? "" : cap + "   ·   ") + x.TakenAt.ToString("dd/MM/yyyy");
                    if (!string.IsNullOrEmpty(x.Note)) cap += "   ·   " + x.Note.Replace("\r", " ").Replace("\n", " ");
                    if (!onePatient) { var p = Store.GetPatient(x.PatientId); if (p != null) cap = p.Name + "\n" + cap; }
                    g.DrawString(cap, fSmall, Brushes.Black, new RectangleF(cell.Left, cell.Bottom - capH, cell.Width, capH),
                        new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter });
                }
            }
        }

        /// <summary>A4 page drawn as a picture (200 dots per inch), for PDF.</summary>
        public Bitmap PageBitmap(int page, int dpi, out SizeF points)
        {
            float wIn = Landscape ? 11.69f : 8.27f, hIn = Landscape ? 8.27f : 11.69f;
            points = new SizeF(wIn * 72, hIn * 72);
            var b = new Bitmap((int)(wIn * dpi), (int)(hIn * dpi));
            b.SetResolution(dpi, dpi);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.White);
                g.PageUnit = GraphicsUnit.Pixel;
                float margin = 0.5f * dpi;
                Draw(g, new RectangleF(margin, margin, b.Width - 2 * margin, b.Height - 2 * margin), page, dpi);
            }
            return b;
        }

        public void SavePdf(string path)
        {
            var pics = new List<Bitmap>(); var sizes = new List<SizeF>();
            try
            {
                for (int i = 0; i < Pages; i++) { SizeF s; pics.Add(PageBitmap(i, 200, out s)); sizes.Add(s); }
                Exporter.SavePdf(path, pics, sizes);
            }
            finally { foreach (var b in pics) b.Dispose(); }
        }

        /// <summary>Shows the printer dialog and prints. Returns false if cancelled.</summary>
        public bool Print(IWin32Window owner)
        {
            int next = 0;
            using (var doc = new PrintDocument { DocumentName = "X-rays" })
            using (var dlg = new PrintDialog { Document = doc, UseEXDialog = true, AllowSomePages = false })
            {
                doc.DefaultPageSettings.Landscape = Landscape;
                doc.BeginPrint += (a, e) => next = 0;
                doc.PrintPage += (a, e) =>
                {
                    e.Graphics.PageUnit = GraphicsUnit.Display;
                    Draw(e.Graphics, e.MarginBounds, next, 100f);
                    next++;
                    e.HasMorePages = next < Pages;
                };
                if (dlg.ShowDialog(owner) != DialogResult.OK) return false;
                doc.Print();
                return true;
            }
        }

        public void Dispose()
        {
            foreach (var v in cache.Values) if (v != null) v.Dispose();
            cache.Clear();
            if (logo != null) { logo.Dispose(); logo = null; }
        }
    }

    /// <summary>Print or make a PDF of one or more X-rays: how many on a page, page turn, clinic heading, with a preview.</summary>
    public class PrintForm : Form
    {
        readonly PrintSheet sheet;
        readonly Panel preview;
        readonly Label pageLabel;
        int page;
        Bitmap shown;

        public PrintForm(List<XImage> items, Func<XImage, Bitmap> custom = null, bool pdfFirst = false)
        {
            var st = Settings.Current ?? new Settings();
            sheet = new PrintSheet { Items = items, Custom = custom, PerPage = Math.Max(1, st.PrintPerPage), Landscape = st.PrintLandscape, Heading = !st.PrintNoHeading };
            if (sheet.PerPage < 1 || sheet.PerPage > 6) sheet.PerPage = 1;
            if (items.Count == 1) sheet.PerPage = 1;
            Text = pdfFirst ? "Save X-rays as PDF" : "Print X-rays"; Font = Theme.UiFont; StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false; MinimizeBox = false; AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(900, 680); MinimumSize = new Size(760, 560);
            KeyPreview = true;

            var side = new Panel { Dock = DockStyle.Left, Width = 300, Padding = new Padding(16) };
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            Func<string, Label> cap = t => new Label { Text = t, AutoSize = true, Font = Theme.Bold, Margin = new Padding(2, 12, 0, 4) };
            flow.Controls.Add(new Label { Text = items.Count + (items.Count == 1 ? " X-ray" : " X-rays"), AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), Margin = new Padding(2, 0, 0, 4) });
            flow.Controls.Add(cap("X-rays on each page"));
            var per = new Segmented("1", "2", "3", "4", "5", "6") { Width = 250 };
            per.SetQuiet(sheet.PerPage - 1);
            per.Changed += () => { sheet.PerPage = per.Index + 1; st.PrintPerPage = sheet.PerPage; st.Save(); page = 0; Redraw(); };
            flow.Controls.Add(per);
            flow.Controls.Add(cap("Page"));
            var turn = new Segmented("Portrait", "Landscape") { Width = 250 };
            turn.SetQuiet(sheet.Landscape ? 1 : 0);
            turn.Changed += () => { sheet.Landscape = turn.Index == 1; st.PrintLandscape = sheet.Landscape; st.Save(); Redraw(); };
            flow.Controls.Add(turn);
            var head = new CheckBox { Text = "Clinic name, address and logo at the top", AutoSize = true, Checked = sheet.Heading, Margin = new Padding(2, 14, 0, 0), MaximumSize = new Size(260, 0) };
            head.CheckedChanged += (s, e) => { sheet.Heading = head.Checked; st.PrintNoHeading = !head.Checked; st.Save(); Redraw(); };
            flow.Controls.Add(head);
            flow.Controls.Add(new Label { Text = "The name, address and logo come from Settings → Reports.", AutoSize = true, ForeColor = Theme.Dim, Font = Theme.Small, MaximumSize = new Size(260, 0), Margin = new Padding(20, 2, 0, 0) });

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 150, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            var print = Theme.Btn("Print…", (s, e) => DoPrint(), 250, !pdfFirst); print.Glyph = "";
            var pdf = Theme.Btn("Save as PDF…", (s, e) => DoPdf(), 250, pdfFirst); pdf.Glyph = "";
            var close = Theme.Btn("Close", (s, e) => Close(), 250);
            bar.Controls.Add(print); bar.Controls.Add(pdf); bar.Controls.Add(close);
            side.Controls.Add(flow); side.Controls.Add(bar);

            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 12, 16, 12) };
            var nav = new Panel { Dock = DockStyle.Bottom, Height = 44 };
            var prev = Theme.Btn("‹", (s, e) => { if (page > 0) { page--; Redraw(); } }, 44);
            var nxt = Theme.Btn("›", (s, e) => { if (page < sheet.Pages - 1) { page++; Redraw(); } }, 44);
            pageLabel = new Label { AutoSize = true, Font = Theme.Bold };
            nav.Controls.Add(prev); nav.Controls.Add(nxt); nav.Controls.Add(pageLabel);
            nav.Resize += (s, e) => { prev.Location = new Point(nav.Width / 2 - 110, 4); nxt.Location = new Point(nav.Width / 2 + 66, 4); pageLabel.Location = new Point(nav.Width / 2 - pageLabel.Width / 2, 14); };
            preview = new DoubleBufferedPanel { Dock = DockStyle.Fill, BackColor = Theme.Mix(Theme.Back, Color.Black, 0.12) };
            preview.Paint += PaintPreview;
            preview.Resize += (s, e) => Redraw();
            right.Controls.Add(preview); right.Controls.Add(nav);
            Controls.Add(right); Controls.Add(side);
            Theme.Apply(this);
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
                else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.PageDown) { if (page < sheet.Pages - 1) { page++; Redraw(); } }
                else if (e.KeyCode == Keys.Left || e.KeyCode == Keys.PageUp) { if (page > 0) { page--; Redraw(); } }
            };
            FormClosed += (s, e) => { if (shown != null) shown.Dispose(); sheet.Dispose(); };
            Shown += (s, e) => Redraw();
        }

        class DoubleBufferedPanel : Panel { public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; } }

        void Redraw()
        {
            if (!IsHandleCreated) return;
            if (page >= sheet.Pages) page = sheet.Pages - 1;
            pageLabel.Text = "Page " + (page + 1) + " of " + sheet.Pages;
            pageLabel.Parent.PerformLayout(); pageLabel.Left = pageLabel.Parent.Width / 2 - pageLabel.Width / 2;
            if (shown != null) { shown.Dispose(); shown = null; }
            Cursor = Cursors.WaitCursor;
            try { SizeF pts; shown = sheet.PageBitmap(page, 90, out pts); }
            catch (Exception ex) { Log.Write("Print preview failed", ex); }
            Cursor = Cursors.Default;
            preview.Invalidate();
        }

        void PaintPreview(object s, PaintEventArgs e)
        {
            if (shown == null) return;
            var r = preview.ClientRectangle; r.Inflate(-12, -12);
            float k = Math.Min((float)r.Width / shown.Width, (float)r.Height / shown.Height);
            float w = shown.Width * k, h = shown.Height * k;
            var box = new RectangleF(r.Left + (r.Width - w) / 2, r.Top + (r.Height - h) / 2, w, h);
            using (var sh = new SolidBrush(Color.FromArgb(60, 0, 0, 0))) e.Graphics.FillRectangle(sh, box.X + 4, box.Y + 4, w, h);
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(shown, box);
        }

        void DoPrint()
        {
            try { if (sheet.Print(this)) Close(); }
            catch (Exception ex) { Log.Write("Printing failed", ex); MessageBox.Show(this, "It didn't print: " + ex.Message, "Print"); }
        }

        void DoPdf()
        {
            var x = sheet.Items.FirstOrDefault();
            var p = x == null ? null : Store.GetPatient(x.PatientId);
            string name = Settings.FileName(Settings.Current ?? new Settings(), p != null ? p.Code : "", p != null ? p.Name : "", x != null ? x.TakenAt : DateTime.Now, sheet.Items.Count == 1 && x != null ? x.Teeth : "");
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            using (var d = new SaveFileDialog { Filter = Exporter.PdfFilter, FileName = name, DefaultExt = "pdf" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Cursor = Cursors.WaitCursor;
                try
                {
                    sheet.SavePdf(d.FileName);
                    Cursor = Cursors.Default;
                    try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + d.FileName + "\""); } catch { }
                    Close();
                }
                catch (Exception ex) { Cursor = Cursors.Default; Log.Write("PDF failed", ex); MessageBox.Show(this, "The PDF wasn't saved: " + ex.Message, "Save as PDF"); }
            }
        }
    }
}
