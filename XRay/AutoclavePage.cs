using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>The Autoclave page: choose the folder on the autoclave's USB flash, see how every cycle went and what to check, search, and save it as PDF or CSV.</summary>
    public class AutoclavePage : Panel
    {
        static int news;                          // how many cycles the last reading added to the log
        static Autoclave.Book book;               // kept while the program is open: a change of theme doesn't read the flash again
        static int turn;                          // the reading that counts; an older one stops by itself
        readonly Settings S;
        readonly Label about, message;
        readonly Pill again, pdf, csv, pick, stop;
        readonly Segmented tabs;
        readonly Panel bar, overview, cycles, empty;
        readonly Card emptyCard;
        readonly ToolTip tips = new ToolTip { AutoPopDelay = 12000 };
        readonly Font titleFont = Theme.F("Segoe UI Semibold", 14f), cardFont = Theme.F("Segoe UI Semibold", 12.5f);
        readonly Timer timer = new Timer { Interval = 150 };
        volatile int done, all;
        bool reading, shown;

        // the Cycles part
        readonly SearchBox search;
        readonly Pill fState, fProgram, fFlag, fClear;
        readonly CycleList list = new CycleList { Dock = DockStyle.Fill };
        readonly CycleDetails details;
        Autoclave.State? state; string program; Autoclave.Flag? flag;

        static float dpi = 1;
        /// <summary>A size on this page: it grows with the screen's scaling and the UI size, as the text does.</summary>
        public static int Z(int v) { return (int)Math.Round(v * dpi * (Theme.Building ? 1 : Theme.Zoom)); }

        public AutoclavePage(Settings s)
        {
            S = s;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiY / 96f;
            Dock = DockStyle.Fill; BackColor = Theme.Back; Visible = false;
            var header = new Panel { Dock = DockStyle.Top, Height = Z(78), BackColor = Theme.Back };
            header.Controls.Add(new Label { Text = "Sterilizing records from the autoclave's USB flash", AutoSize = true, Font = Theme.Small, ForeColor = Theme.Dim, Location = new Point(2, 4), BackColor = Theme.Back });
            header.Controls.Add(new Label { Text = "Autoclave", AutoSize = true, Font = Theme.Big, ForeColor = Theme.Text, Location = new Point(0, Z(22)), BackColor = Theme.Back });
            var choose = Button("Choose folder", "\uE8DE", (a, b) => Choose(), "Choose the folder on the autoclave's USB flash", true);
            again = Button("Read again", "\uE72C", (a, b) => ReadAgain(), "Read the same folder again, for the cycles added since");
            pdf = Button("PDF", "\uEA90", (a, b) => SavePdf(), "Save the cycles shown as a PDF report");
            csv = Button("CSV", "\uE78C", (a, b) => SaveCsv(), "Save the cycles shown as a table for Excel");
            var right = new Control[] { choose, again, pdf, csv };
            header.Controls.AddRange(right);
            header.Resize += (a, b) => { int x = header.Width; foreach (var c in right) { x -= c.Width; c.Location = new Point(x, Z(24)); x -= Z(8); } };

            bar = new Panel { Dock = DockStyle.Top, Height = Z(50), BackColor = Theme.Back, Visible = false };
            tabs = new Segmented("Overview", "Cycles") { Location = new Point(0, 2) };
            tabs.Changed += ShowTab;
            about = new Label { AutoSize = false, Font = Theme.UiFont, ForeColor = Theme.Dim, BackColor = Theme.Back, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            bar.Controls.Add(tabs); bar.Controls.Add(about);
            bar.Resize += (a, b) => about.SetBounds(tabs.Right + Z(14), tabs.Top, Math.Max(10, bar.Width - tabs.Right - Z(14)), tabs.Height);

            overview = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Back, Visible = false }; Theme.DarkBars(overview);
            overview.Resize += (a, b) => Arrange();

            cycles = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Back, Visible = false };
            var filters = new Panel { Dock = DockStyle.Top, Height = Z(62), BackColor = Theme.Back };
            search = new SearchBox("Cycle number, 1200-1250, E9, 134…", "") { Location = new Point(0, 0) };
            search.Recolor();
            search.Box.TextChanged += (a, b) => Narrow();
            fState = Filter(StateMenu); fProgram = Filter(ProgramMenu); fFlag = Filter(FlagMenu);
            fClear = Theme.Btn("Clear", (a, b) => ShowOnly(null, null, null)); fClear.Glyph = "\uE711"; fClear.AutoWidth(); fClear.Height = 40;
            var fs = new Control[] { fState, fProgram, fFlag, fClear };
            filters.Controls.Add(search); filters.Controls.AddRange(fs);
            layoutFilters = () =>
            {
                int x = filters.Width;
                foreach (var c in fs.AsEnumerable().Reverse()) { x -= c.Width; c.Location = new Point(x, (search.Height - c.Height) / 2); x -= Z(8); }
                search.Width = Math.Max(Z(150), x - Z(4));
            };
            filters.Resize += (a, b) => layoutFilters();
            details = new CycleDetails { Dock = DockStyle.Fill, Save = SaveOne };
            var side = new Card { Dock = DockStyle.Right, Width = Z(390), Radius = 22, Padding = new Padding(4, 14, 6, 14) }; side.Controls.Add(details);
            var listCard = new Card { Dock = DockStyle.Fill, Radius = 22, Padding = new Padding(10, 8, 8, 12) }; listCard.Controls.Add(list);
            list.Chosen += c => details.Show_(c);
            cycles.Controls.Add(listCard); cycles.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 14, BackColor = Theme.Back }); cycles.Controls.Add(side); cycles.Controls.Add(filters);
            cycles.Resize += (a, b) => { int w = Math.Min(Z(390), cycles.Width * 42 / 100); if (side.Width != w) side.Width = w; };

            empty = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Back };
            emptyCard = new Card { Radius = 26, Size = new Size(560, 270) };
            emptyCard.Paint += (a, e) =>
            {
                Icons.Letter(e.Graphics, "thermometer", 26f * Theme.Zoom, new Rectangle(0, Z(22), emptyCard.Width, Z(52)), Theme.Accent);
                TextRenderer.DrawText(e.Graphics, reading ? "Reading the records" : "Read the autoclave's records", titleFont, new Rectangle(0, Z(78), emptyCard.Width, Z(32)), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            message = new Label { AutoSize = false, Font = Theme.UiFont, ForeColor = Theme.Dim, TextAlign = ContentAlignment.TopCenter };
            pick = Theme.Btn("Choose folder", (a, b) => Choose(), 0, true); pick.Glyph = "\uE8DE"; pick.Height = 42; pick.AutoWidth();
            stop = Theme.Btn("Stop", (a, b) => { turn++; Ended(); Say(""); }, 110); stop.Height = 42; stop.Visible = false;
            emptyCard.Controls.Add(message); emptyCard.Controls.Add(pick); emptyCard.Controls.Add(stop);
            empty.Controls.Add(emptyCard);
            empty.Resize += (a, b) =>
            {
                emptyCard.SetBounds((empty.Width - emptyCard.Width) / 2, Math.Max(0, (empty.Height - emptyCard.Height) / 3), Math.Min(Z(560), empty.Width), Z(270));
                message.SetBounds(Z(40), Z(114), emptyCard.Width - Z(80), Z(76));
                foreach (var p in new[] { pick, stop }) p.Location = new Point((emptyCard.Width - p.Width) / 2, emptyCard.Height - p.Height - Z(26));
            };

            Controls.Add(overview); Controls.Add(cycles); Controls.Add(empty); Controls.Add(bar); Controls.Add(header);
            timer.Tick += (a, b) => Progress();
            Disposed += (a, b) => { timer.Dispose(); tips.Dispose(); };
            Buttons(); Say("");
        }

        Pill Button(string text, string glyph, EventHandler click, string tip, bool primary = false)
        {
            var b = Theme.Btn(text, click, 0, primary); b.Glyph = glyph; b.AutoWidth();
            tips.SetToolTip(b, tip);
            return b;
        }

        Pill Filter(Func<ContextMenuStrip> menu)
        {
            var p = Theme.Btn("", null); p.Glyph = "\uE70D"; p.Height = 40;
            p.Click += (a, b) => { if (book != null) menu().Show(p, new Point(0, p.Height + 2)); };
            return p;
        }

        // ------------------------------------------------------------------ choosing and reading the folder
        /// <summary>Called each time the page is opened: shows the log kept on this PC, with what is new on the flash when it is plugged in.</summary>
        public void Open()
        {
            if (book != null) { if (!shown) ShowBook(); return; }
            if (reading) return;
            string dir = string.IsNullOrEmpty(S.AutoclaveDir) ? null : Where(S.AutoclaveDir);
            if (dir != null || Directory.Exists(Autoclave.LogDir)) Read_(dir); else if (!string.IsNullOrEmpty(S.AutoclaveDir)) Say(Away);
        }

        string Away { get { return "The flash with the last folder (" + S.AutoclaveDir + ") isn't plugged in. Plug it in and press Read again, or choose another folder."; } }

        /// <summary>The folder, also when Windows gave the flash another letter this time; null when it isn't there.</summary>
        static string Where(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) return dir;
                string root = Path.GetPathRoot(dir) ?? "", rest = dir.Substring(root.Length);
                if (rest == "") return null;
                return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).Select(d => Path.Combine(d.RootDirectory.FullName, rest)).FirstOrDefault(Directory.Exists);
            }
            catch (Exception ex) { Log.Write("Autoclave folder", ex); return null; }
        }

        void Choose()
        {
            string start = string.IsNullOrEmpty(S.AutoclaveDir) ? null : Where(S.AutoclaveDir);
            try { if (start == null) start = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).Select(d => d.RootDirectory.FullName).FirstOrDefault(); } catch { }
            using (var d = new FolderBrowserDialog { Description = "Choose the folder with the autoclave's records on the USB flash (the folders inside it are read too).", SelectedPath = start ?? "", ShowNewFolderButton = false })
                if (d.ShowDialog(this) == DialogResult.OK) Read_(d.SelectedPath);
        }

        void ReadAgain()
        {
            string dir = Where(S.AutoclaveDir ?? "");
            if (dir != null) Read_(dir); else Say(Away);
        }

        /// <summary>Reads the folder, adds its new records to the log on this PC and shows the whole log. No folder = only the log.</summary>
        public void Read_(string dir)
        {
            string log = Autoclave.LogDir; Autoclave.Book flash = null; string unsaved = null; int added = 0;
            int my = ++turn;
            done = all = 0; reading = true; Buttons(); timer.Start(); Progress(); emptyCard.Invalidate();
            Task.Run(() =>
            {
                Action<int, int> tell = (i, n) => { if (my == turn) { done = i; all = n; } };
                if (dir != null)
                {
                    try { flash = Autoclave.Read(dir, tell, () => my != turn); }
                    catch (Exception ex) when (book == null && Directory.Exists(log)) { Log.Write("Autoclave records", ex); unsaved = "The folder couldn't be read: " + ex.Message + " The cycles saved before are shown."; }
                    if (my != turn) return null;
                    if (flash != null && flash.Cycles.Count == 0 && !Directory.Exists(log)) return flash;
                    try { if (flash != null && flash.Cycles.Count > 0) added = Autoclave.Keep(flash, log); }
                    catch (Exception ex) { Log.Write("Autoclave log", ex); unsaved = "The new cycles couldn't be saved on this PC: " + ex.Message + " They are shown from the flash."; return flash; }
                }
                var kept = Autoclave.Read(log, tell, () => my != turn);
                if (kept != null && flash != null) kept.Unreadable += flash.Unreadable;
                return kept;
            }).ContinueWith(t =>
            {
                if (IsDisposed || my != turn) return;
                Ended();
                if (t.IsFaulted) { var ex = t.Exception.GetBaseException(); Log.Write("Autoclave records", ex); Say("The folder couldn't be read: " + ex.Message); return; }
                string none = flash != null && flash.Cycles.Count == 0 ? "There are no autoclave records in " + dir + ". Choose the folder with the TXT files the autoclave saved." : null;
                if (t.Result == null || t.Result.Cycles.Count == 0) { Say(none ?? ""); return; }
                book = t.Result; news = added;
                if (flash != null && none == null)
                {
                    S.AutoclaveDir = dir; S.SaveSoon();
                    Activity.Use("autoclave.read");
                    ClinicSync.ReportAutoclave(flash.Last, flash.Newest(c => c.State == Autoclave.State.Fault), flash.Newest(Autoclave.NoVacuumPass));
                }
                if (book.Folder == log) ClinicSync.SendAutoclaveLog(book.Cycles);
                ShowBook();
                if ((none ?? unsaved) != null) Say(none ?? unsaved);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void Ended() { reading = false; timer.Stop(); Buttons(); emptyCard.Invalidate(); About(); }

        void Progress()
        {
            string t = all > 0 ? "Reading " + done.ToString("N0") + " of " + all.ToString("N0") + "…" : done > 0 ? "Looking for records: " + done.ToString("N0") + " files so far…" : "Looking for records…";
            if (book != null) about.Text = t; else message.Text = t;
        }

        void Buttons()
        {
            again.Enabled = !reading && (book != null || !string.IsNullOrEmpty(S.AutoclaveDir));
            pdf.Enabled = csv.Enabled = !reading && book != null;
            stop.Visible = reading; pick.Visible = !reading;
        }

        /// <summary>Tells something: on the page while nothing is open yet, else in a message.</summary>
        void Say(string text)
        {
            if (book != null) { if (text != "") MessageBox.Show(this, text, "Autoclave"); return; }
            message.Text = text != "" ? text : "Plug the autoclave's USB flash into this PC and choose its folder. The cycles are saved on this PC, so later you can see them without the flash. Nothing on the flash is changed.";
        }

        void About()
        {
            if (book == null || reading) return;
            int n = tabs.Index == 1 ? list.Items.Count : book.Cycles.Count;
            about.Text = (n == book.Cycles.Count ? n.ToString("N0") + " cycles" : n.ToString("N0") + " of " + book.Cycles.Count.ToString("N0") + " cycles") + (book.Folder == Autoclave.LogDir ? " saved on this PC" + (news > 0 ? ", " + news.ToString("N0") + " new" : "") : "  ·  " + book.Folder) + "  ·  read " + book.ReadAt.ToString(book.ReadAt.Date == DateTime.Today ? Settings.TimeFormat : "d MMM " + Settings.TimeFormat);
        }

        void ShowBook()
        {
            shown = true;
            About(); Buttons();
            FillOverview();
            state = null; program = null; flag = null; search.Box.Text = ""; Narrow();
            bar.Visible = true; empty.Visible = false;
            ShowTab();
        }

        void ShowTab()
        {
            overview.Visible = tabs.Index == 0; cycles.Visible = tabs.Index == 1; About();
            (tabs.Index == 0 ? overview : cycles).BringToFront();
            if (tabs.Index == 1) list.Focus();
        }

        // ------------------------------------------------------------------ Overview
        readonly List<Control> tiles = new List<Control>();
        Card chartCard, notesCard, programsCard;

        void FillOverview()
        {
            overview.SuspendLayout();
            overview.AutoScrollPosition = Point.Empty;
            foreach (Control c in overview.Controls.Cast<Control>().ToList()) { overview.Controls.Remove(c); c.Dispose(); }
            tiles.Clear();
            int n = book.Cycles.Count;
            Tile("Cycles", n.ToString("N0"), book.First + " to " + book.Last, null, () => ShowOnly(null, null, null));
            for (int i = 0; i < 4; i++)
            {
                var st = (Autoclave.State)i; int k = book.Cycles.Count(c => c.State == st);
                Tile(Autoclave.StateNames[i], k.ToString("N0"), Share(k, n), StateColor(st), () => ShowOnly(st, null, null));
            }
            Tile("No record", book.Missing.ToString("N0"), "cycle numbers missing", Blank, null);

            chartCard = Titled("Results by cycle number", new CycleBars(book) { Pick = (from, to) => { ShowOnly(null, null, null); search.Box.Text = from + "-" + to; } });
            notesCard = Titled("What to check", new NoteStack(book.Notes.Select(x => new NoteRow(x, x.Show.HasValue || x.Program != null ? () => ShowOnly(null, x.Program, x.Show) : (Action)null)).ToList()));
            programsCard = Titled("Programs", new ProgramBars(book.Cycles) { Pick = p => ShowOnly(null, p, null) });
            overview.Controls.AddRange(tiles.Concat(new[] { chartCard, notesCard, programsCard }).ToArray());
            overview.ResumeLayout();
            Arrange();
        }

        static string Share(int k, int n) { return n == 0 ? "" : k == 0 ? "none" : (k * 100.0 / n).ToString(k * 100 < n * 10 ? "0.0" : "0") + "% of the cycles"; }

        void Tile(string label, string value, string sub, Color? dot, Action click)
        {
            var t = new Total(label) { Value = value, Sub = sub, Margin = Padding.Empty, Dot = dot };
            if (click != null) { t.Cursor = Cursors.Hand; t.Click += (a, b) => click(); tips.SetToolTip(t, "Show these cycles"); }
            tiles.Add(t);
        }

        /// <summary>A number at the top, with its colour in the chart beside the name.</summary>
        class Total : StatCard
        {
            public Color? Dot;
            public Total(string label) : base(label) { }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (!Dot.HasValue) return;
                int d = Z(10);
                using (var b = new SolidBrush(Dot.Value)) e.Graphics.FillEllipse(b, Width - d - Z(18), Z(18), d, d);
            }
        }

        Card Titled(string title, Control inner)
        {
            var c = new Card { Radius = 22, Padding = new Padding(Z(20), Z(50), Z(14), Z(16)) };
            c.Paint += (a, e) => TextRenderer.DrawText(e.Graphics, title, cardFont, new Point(Z(18), Z(16)), Theme.Text);
            inner.Dock = DockStyle.Fill; c.Controls.Add(inner);
            return c;
        }

        void Arrange()
        {
            if (tiles.Count == 0 || overview.Width < 100) return;
            // leave room for the scroll bar only when everything doesn't fit without one
            if (Place(overview.Width, false) > overview.Height) Place(overview.Width - SystemInformation.VerticalScrollBarWidth - Z(6), true); else Place(overview.Width, true);
        }

        /// <summary>Puts everything in this width (or only measures); gives the height it takes.</summary>
        int Place(int avail, bool move)
        {
            int gap = Z(14), th = Z(100), sx = overview.AutoScrollPosition.X, sy = overview.AutoScrollPosition.Y;
            int per = avail >= tiles.Count * Z(150) ? tiles.Count : 3, tw = (avail - gap * (per - 1)) / per;
            if (move) for (int i = 0; i < tiles.Count; i++) tiles[i].SetBounds(sx + i % per * (tw + gap), sy + i / per * (th + gap), tw, th);
            int y = (tiles.Count + per - 1) / per * (th + gap);
            bool two = avail >= Z(880);
            int lw = two ? (avail - gap) * 55 / 100 : avail, rw = two ? avail - gap - lw : avail;
            Func<Card, int, int, int, int> put = (c, x, top, w) =>
            {
                int inner = w - c.Padding.Horizontal, h = c == chartCard ? Z(250) : c == notesCard ? ((NoteStack)c.Controls[0]).Need(inner) : ((ProgramBars)c.Controls[0]).Need;
                if (move) c.SetBounds(sx + x, sy + top, w, h + c.Padding.Vertical);
                return top + h + c.Padding.Vertical + gap;
            };
            if (two) return Math.Max(put(programsCard, 0, put(chartCard, 0, y, lw), lw), put(notesCard, lw + gap, y, rw)) - gap;
            return put(programsCard, 0, put(chartCard, 0, put(notesCard, 0, y, avail), avail), avail) - gap;
        }

        // ------------------------------------------------------------------ Cycles: search and filters
        Action layoutFilters;

        void ShowOnly(Autoclave.State? st, string prog, Autoclave.Flag? fl)
        {
            state = st; program = prog; flag = fl;
            if (search.Box.Text != "") search.Box.Text = ""; else Narrow();
            if (tabs.Index != 1) tabs.Index = 1;
        }

        List<Autoclave.Cycle> Found() { return Autoclave.Search(book, search.Box.Text, state, program, flag); }

        void Narrow()
        {
            if (book == null) return;
            fState.Text = state.HasValue ? Autoclave.StateNames[(int)state.Value] : "All results"; fState.Selected = state.HasValue;
            fProgram.Text = program == null ? "All programs" : program.Replace("&", "&&"); fProgram.Selected = program != null;
            fFlag.Text = flag.HasValue ? Autoclave.Names[(int)flag.Value] : "What to check"; fFlag.Selected = flag.HasValue;
            foreach (var p in new[] { fState, fProgram, fFlag }) { p.AutoWidth(); p.Invalidate(); }
            fClear.Enabled = state.HasValue || program != null || flag.HasValue || search.Box.Text != "";
            layoutFilters();
            var found = Found();
            list.Show_(found, !book.ClockStopped);
            About();
        }

        ContextMenuStrip Menu(string allText, bool isAll, Action pickAll, IEnumerable<Tuple<string, int, bool, Action>> items)
        {
            var m = new ContextMenuStrip();
            ((ToolStripMenuItem)m.Items.Add(allText, null, (a, b) => pickAll())).Checked = isAll;
            foreach (var i in items) { var pick = i.Item4; ((ToolStripMenuItem)m.Items.Add(i.Item1.Replace("&", "&&") + "   (" + i.Item2.ToString("N0") + ")", null, (a, b) => pick())).Checked = i.Item3; }
            return m;
        }

        ContextMenuStrip StateMenu()
        {
            return Menu("All results", !state.HasValue, () => { state = null; Narrow(); }, Enumerable.Range(0, 4).Select(i => (Autoclave.State)i)
                .Select(x => Tuple.Create(Autoclave.StateNames[(int)x], book.Cycles.Count(c => c.State == x), state == x, (Action)(() => { state = x; Narrow(); }))));
        }

        ContextMenuStrip ProgramMenu()
        {
            return Menu("All programs", program == null, () => { program = null; Narrow(); }, book.Cycles.GroupBy(c => c.Program).OrderByDescending(g => g.Count())
                .Select(g => Tuple.Create(g.Key, g.Count(), program == g.Key, (Action)(() => { program = g.Key; Narrow(); }))));
        }

        ContextMenuStrip FlagMenu()
        {
            return Menu("Everything", !flag.HasValue, () => { flag = null; Narrow(); }, ((Autoclave.Flag[])Enum.GetValues(typeof(Autoclave.Flag))).Select(f => new { f, n = book.Cycles.Count(c => c.Has(f)) }).Where(x => x.n > 0)
                .Select(x => Tuple.Create(Autoclave.Names[(int)x.f], x.n, flag == x.f, (Action)(() => { flag = x.f; Narrow(); }))));
        }

        // ------------------------------------------------------------------ saving
        /// <summary>The cycles on the screen: all of them on the Overview, the list as it is searched, filtered and sorted on Cycles.</summary>
        List<Autoclave.Cycle> OnScreen(out string only)
        {
            only = "";
            if (tabs.Index == 0) return book.Cycles;
            only = string.Join(", ", new[] { state.HasValue ? Autoclave.StateNames[(int)state.Value] : null, program, flag.HasValue ? Autoclave.Names[(int)flag.Value] : null, search.Box.Text.Trim() == "" ? null : "\"" + search.Box.Text.Trim() + "\"" }.Where(x => x != null));
            return list.Items;
        }

        void Save(string kind, string filter, string ext, string name, Func<byte[]> make)
        {
            using (var d = new SaveFileDialog { Filter = filter, FileName = name, DefaultExt = ext })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Cursor = Cursors.WaitCursor;
                try
                {
                    var bytes = make();
                    Exporter.WriteVia(d.FileName, fs => fs.Write(bytes, 0, bytes.Length));
                    Activity.Use("autoclave." + ext);
                    try { Process.Start("explorer.exe", "/select,\"" + d.FileName + "\""); } catch { }
                }
                catch (Exception ex) { Log.Write("Autoclave " + kind + " failed", ex); MessageBox.Show(this, "The " + kind + " wasn't saved: " + ex.Message, "Autoclave"); }
                finally { Cursor = Cursors.Default; }
            }
        }

        static string Span(List<Autoclave.Cycle> l) { return l.Count == 0 ? "" : " " + l.Min(c => c.Number) + (l.Count == 1 ? "" : "-" + l.Max(c => c.Number)); }

        void SavePdf()
        {
            string only; var l = OnScreen(out only); int w, h;
            Save("PDF", Exporter.PdfFilter, "pdf", "Autoclave report" + Span(l), () => { var head = Heading(out w, out h); return Autoclave.Pdf(book, l, only, head, w, h); });
        }

        void SaveCsv()
        {
            string only; var l = OnScreen(out only);
            Save("CSV", "Table for Excel (CSV)|*.csv", "csv", "Autoclave cycles" + Span(l), () => new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(Autoclave.Csv(l))).ToArray());
        }

        void SaveOne(Autoclave.Cycle c)
        {
            Save("PDF", Exporter.PdfFilter, "pdf", "Autoclave cycle " + c.Number, () => OnePdf(c));
        }

        /// <summary>One cycle's PDF, with the clinic's heading and the two charts.</summary>
        public static byte[] OnePdf(Autoclave.Cycle c)
        {
            int w, h; var head = Heading(out w, out h);
            using (var b = new Bitmap(1220, 1180))
            {
                using (var g = Graphics.FromImage(b)) { g.Clear(Color.White); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; CycleCurve.Draw(g, new RectangleF(0, 0, b.Width, b.Height), c, 3.4f, Color.White, Color.FromArgb(31, 45, 37), Color.FromArgb(82, 97, 87), Color.FromArgb(215, 222, 213), Color.FromArgb(51, 78, 61), -1); }
                return Autoclave.PdfOne(c, head, w, h, c.Steps.Count == 0 ? null : Exporter.Jpeg(b), b.Width, b.Height);
            }
        }

        /// <summary>The clinic's name, dentist, address and logo as a picture (Arabic names and the logo look right), like the heading of printed X-rays. Null when Settings has none.</summary>
        static byte[] Heading(out int w, out int h)
        {
            w = 1650; h = 0;
            try
            {
                var st = Settings.Current ?? new Settings();
                var lines = new[] { (st.ClinicName ?? "").Trim(), (st.Dentist ?? "").Trim() }.Concat((st.ClinicAddress ?? "").Replace("\r", "").Split('\n').Select(x => x.Trim())).ToList();
                using (var logo = Settings.LoadLogo(st))
                using (var b = new Bitmap(w, 700))
                using (var g = Graphics.FromImage(b))
                using (var big = new Font("Segoe UI Semibold", 46f, GraphicsUnit.Pixel)) using (var mid = new Font("Segoe UI", 32f, GraphicsUnit.Pixel)) using (var small = new Font("Segoe UI", 27f, GraphicsUnit.Pixel))
                {
                    g.Clear(Color.White); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    float y = 0, lw = 0;
                    if (logo != null) { float k = Math.Min(300f / logo.Width, 200f / logo.Height); lw = logo.Width * k; g.DrawImage(logo, w - lw, 0, lw, logo.Height * k); y = logo.Height * k; }
                    float t = 0;
                    for (int i = 0; i < lines.Count && t < 600; i++)
                        if (lines[i] != "") { var f = i == 0 ? big : i == 1 ? mid : small; g.DrawString(lines[i], f, i < 2 ? Brushes.Black : Brushes.DimGray, new RectangleF(0, t, w - lw - 40, f.Height * 1.2f)); t += f.Height * 1.1f; }
                    h = (int)Math.Max(y, t);
                    if (h == 0) return null;
                    h += 14; g.FillRectangle(Brushes.Gray, 0, h - 3, w, 3);
                    using (var cut = b.Clone(new Rectangle(0, 0, w, h), b.PixelFormat)) return Exporter.Jpeg(cut);
                }
            }
            catch (Exception ex) { Log.Write("Autoclave PDF heading", ex); return null; }
        }

        // ------------------------------------------------------------------ colours (checked for colour blindness beside each other, light and dark)
        public static Color StateColor(Autoclave.State s)
        {
            switch (s)
            {
                case Autoclave.State.Passed: return Theme.Dark ? Color.FromArgb(47, 143, 91) : Color.FromArgb(46, 125, 79);
                case Autoclave.State.Check: return Theme.Orange;
                case Autoclave.State.Fault: return Theme.Red;
                default: return Theme.Grey;
            }
        }
        public static Color Blank { get { return Theme.Mix(Theme.Panel, Theme.Text, 0.12); } }

        /// <summary>One bar in parts side by side (passed, check, fault, cut off, no record) with a small gap between them.</summary>
        public static void Parts(Graphics g, RectangleF r, int[] n, int total, bool upright)
        {
            float len = upright ? r.Height : r.Width, at = 0; int last = Array.FindLastIndex(n, v => v > 0);
            for (int i = 0; i < n.Length; i++)
            {
                if (n[i] == 0) continue;
                float w = len * n[i] / Math.Max(1, total), draw = Math.Max(1f, w - (i == last ? 0 : 2));
                using (var b = new SolidBrush(i < 4 ? StateColor((Autoclave.State)i) : Blank))
                    g.FillRectangle(b, upright ? new RectangleF(r.X, r.Bottom - at - draw, r.Width, draw) : new RectangleF(r.X + at, r.Y, draw, r.Height));
                at += w;
            }
        }
    }

    /// <summary>Results along the cycle numbers: one column for each 10, 20, 50 or 100 numbers. Point at a column for its numbers, click it to see its cycles.</summary>
    class CycleBars : Control
    {
        public Action<int, int> Pick;
        readonly int step = 10, first; readonly List<int[]> n = new List<int[]>(); int hot = -1;
        static readonly string[] Names = Autoclave.StateNames.Concat(new[] { "No record" }).ToArray();
        public CycleBars(Autoclave.Book b)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            foreach (int s in new[] { 10, 20, 50, 100, 200, 500, 1000, 5000, 100000 }) { step = s; if (b.Last / s - b.First / s < 40) break; }
            first = b.First / step * step;
            for (int f = first; f <= b.Last; f += step)
            {
                var here = b.Cycles.Where(c => c.Number >= f && c.Number < f + step).ToList();
                var k = new int[5]; foreach (var c in here) k[(int)c.State]++;
                k[4] = Math.Max(0, Math.Min(b.Last, f + step - 1) - Math.Max(b.First, f) + 1 - here.Select(c => c.Number).Distinct().Count());
                n.Add(k);
            }
        }
        RectangleF Plot { get { return new RectangleF(AutoclavePage.Z(34), AutoclavePage.Z(48), Width - AutoclavePage.Z(40), Height - AutoclavePage.Z(48) - AutoclavePage.Z(24)); } }
        int At(Point p) { var r = Plot; int i = (int)Math.Floor((p.X - r.X) / (r.Width / n.Count)); return i >= 0 && i < n.Count && p.Y > r.Y - 6 ? i : -1; }
        protected override void OnMouseMove(MouseEventArgs e) { int h = At(e.Location); if (h != hot) { hot = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e) { int h = At(e.Location); if (h >= 0 && Pick != null) Pick(first + h * step, first + h * step + step - 1); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Panel); g.SmoothingMode = SmoothingMode.AntiAlias;
            // the names of the colours
            int x = 0, d = AutoclavePage.Z(9);
            for (int i = 0; i < 5; i++)
            {
                if (n.All(k => k[i] == 0)) continue;
                using (var b = new SolidBrush(i < 4 ? AutoclavePage.StateColor((Autoclave.State)i) : AutoclavePage.Blank)) g.FillRectangle(b, x, AutoclavePage.Z(5), d, d);
                TextRenderer.DrawText(g, Names[i], Theme.Small, new Point(x + d + AutoclavePage.Z(4), AutoclavePage.Z(1)), Theme.Text);
                x += d + AutoclavePage.Z(20) + TextRenderer.MeasureText(Names[i], Theme.Small).Width;
            }
            // the column under the mouse, in words
            string line = hot < 0 ? "Each column is " + step + " cycle numbers." : (first + hot * step) + " to " + (first + hot * step + step - 1) + ":  " + string.Join(",  ", Enumerable.Range(0, 5).Where(i => n[hot][i] > 0).Select(i => n[hot][i] + " " + Names[i].ToLowerInvariant()));
            TextRenderer.DrawText(g, line, Theme.Small, new Rectangle(0, AutoclavePage.Z(21), Width, AutoclavePage.Z(18)), hot < 0 ? Theme.Dim : Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

            var r = Plot; int max = Math.Max(1, n.Max(k => k.Sum())); float slot = r.Width / n.Count, w = Math.Min(AutoclavePage.Z(24), Math.Max(3, slot - Math.Max(2, slot * 0.25f)));
            using (var pen = new Pen(Theme.Border)) for (int i = 0; i <= 2; i++)
                {
                    float y = r.Bottom - r.Height * i / 2;
                    g.DrawLine(pen, r.X, y, r.Right, y);
                    TextRenderer.DrawText(g, (max * i / 2).ToString("N0"), Theme.Small, new Rectangle(0, (int)y - AutoclavePage.Z(9), (int)r.X - 4, AutoclavePage.Z(18)), Theme.Dim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                }
            int every = Math.Max(1, (int)Math.Ceiling(AutoclavePage.Z(52) / slot));
            for (int i = 0; i < n.Count; i++)
            {
                float cx = r.X + i * slot;
                if (i == hot) using (var b = new SolidBrush(Theme.Hover)) g.FillRectangle(b, cx, r.Y - 4, slot, r.Height + 4);
                int sum = n[i].Sum(); float h = r.Height * sum / max;
                AutoclavePage.Parts(g, new RectangleF(cx + (slot - w) / 2, r.Bottom - h, w, h), n[i], sum, true);
                if (i % every == 0) TextRenderer.DrawText(g, (first + i * step).ToString(), Theme.Small, new Rectangle((int)(cx + slot / 2) - 40, (int)r.Bottom + 4, 80, AutoclavePage.Z(18)), Theme.Dim, TextFormatFlags.HorizontalCenter);
            }
        }
    }

    /// <summary>One line for each program: how many cycles, and how they went. Click one to see its cycles.</summary>
    class ProgramBars : Control
    {
        public Action<string> Pick;
        readonly List<KeyValuePair<string, int[]>> rows; int hot = -1;
        public ProgramBars(List<Autoclave.Cycle> list)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            rows = list.GroupBy(c => c.Program).OrderByDescending(g => g.Count()).Select(g => new KeyValuePair<string, int[]>(g.Key, Enumerable.Range(0, 4).Select(i => g.Count(c => (int)c.State == i)).ToArray())).ToList();
            Cursor = Cursors.Hand;
        }
        static int RowH { get { return AutoclavePage.Z(34); } }
        public int Need { get { return rows.Count * RowH; } }
        protected override void OnMouseMove(MouseEventArgs e) { int h = e.Y / RowH; if (h >= rows.Count) h = -1; if (h != hot) { hot = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e) { int h = e.Y / RowH; if (h >= 0 && h < rows.Count && Pick != null) Pick(rows[h].Key); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Panel); g.SmoothingMode = SmoothingMode.AntiAlias;
            int name = AutoclavePage.Z(120), num = AutoclavePage.Z(150), most = Math.Max(1, rows.Count == 0 ? 1 : rows.Max(r => r.Value.Sum())); float w = Width - name - num - AutoclavePage.Z(12);
            for (int i = 0; i < rows.Count; i++)
            {
                int y = i * RowH, sum = rows[i].Value.Sum(), bad = rows[i].Value[2];
                if (i == hot) using (var p = Theme.Round(new RectangleF(0, y + 1, Width - 1, RowH - 2), 8)) using (var b = new SolidBrush(Theme.Hover)) g.FillPath(b, p);
                TextRenderer.DrawText(g, rows[i].Key, Theme.Bold, new Rectangle(AutoclavePage.Z(6), y, name - AutoclavePage.Z(6), RowH), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                AutoclavePage.Parts(g, new RectangleF(name, y + (RowH - AutoclavePage.Z(12)) / 2, Math.Max(3, w * sum / most), AutoclavePage.Z(12)), rows[i].Value, sum, false);
                TextRenderer.DrawText(g, sum.ToString("N0") + (bad > 0 ? ", " + bad + (bad == 1 ? " fault" : " faults") : ""), Theme.UiFont, new Rectangle(Width - num, y, num - AutoclavePage.Z(6), RowH), Theme.Dim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
        }
    }

    /// <summary>One thing to check: a coloured dot, what, and why. A click shows its cycles.</summary>
    class NoteRow : Control
    {
        readonly Autoclave.Note note; readonly Action click; bool hover;
        public NoteRow(Autoclave.Note n, Action a)
        {
            note = n; click = a; Text = n.Title;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            if (click != null) { Cursor = Cursors.Hand; Click += (s, e) => click(); }
        }
        const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        int TextW(int w) { return Math.Max(40, w - AutoclavePage.Z(22) - AutoclavePage.Z(28)); }
        int TitleH(int w) { return TextRenderer.MeasureText(note.Title, Theme.Bold, new Size(TextW(w), 1000), Wrap).Height; }
        public int Need(int w) { return AutoclavePage.Z(16) + TitleH(w) + (note.Detail == "" ? 0 : AutoclavePage.Z(2) + TextRenderer.MeasureText(note.Detail, Theme.Small, new Size(TextW(w), 1000), Wrap).Height); }
        protected override void OnMouseEnter(EventArgs e) { hover = click != null; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Panel); g.SmoothingMode = SmoothingMode.AntiAlias;
            if (hover) using (var p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), 10)) using (var b = new SolidBrush(Theme.Hover)) g.FillPath(b, p);
            int x = AutoclavePage.Z(22), y = AutoclavePage.Z(8), h = TitleH(Width), d = AutoclavePage.Z(9);
            using (var b = new SolidBrush(note.Serious ? Theme.Red : Theme.Grey)) g.FillEllipse(b, AutoclavePage.Z(6), y + AutoclavePage.Z(5), d, d);
            TextRenderer.DrawText(g, note.Title, Theme.Bold, new Rectangle(x, y, TextW(Width), h), Theme.Text, Wrap);
            if (note.Detail != "") TextRenderer.DrawText(g, note.Detail, Theme.Small, new Rectangle(x, y + h + AutoclavePage.Z(2), TextW(Width), Height), Theme.Dim, Wrap);
            if (click != null) Icons.Letter(g, "\uE76C", 9f * Theme.Zoom, new Rectangle(Width - AutoclavePage.Z(26), y, AutoclavePage.Z(20), AutoclavePage.Z(20)), hover ? Theme.Text : Theme.Dim);
        }
    }

    /// <summary>The things to check, one under the other.</summary>
    class NoteStack : Panel
    {
        readonly List<NoteRow> rows;
        public NoteStack(List<NoteRow> r)
        {
            rows = r;
            foreach (var x in rows) Controls.Add(x);
            Resize += (a, b) => { int y = 0; foreach (var x in rows) { x.SetBounds(0, y, Width, x.Need(Width)); y += x.Height; } };
            Paint += (a, e) => { if (rows.Count == 0) TextRenderer.DrawText(e.Graphics, "Nothing. Every cycle passed with good values.", Theme.UiFont, new Point(0, 4), Theme.Dim); };
        }
        public int Need(int w) { return rows.Count == 0 ? AutoclavePage.Z(30) : rows.Sum(x => x.Need(w)); }
    }

    /// <summary>The list of cycles, the newest first: click a column to sort by it, arrow keys to move, the chosen one is shown beside it.</summary>
    class CycleList : Control
    {
        class Column { public string Name; public int W; public int Drop; public Func<Autoclave.Cycle, string> Text; public Func<Autoclave.Cycle, double> By; }
        public List<Autoclave.Cycle> Items = new List<Autoclave.Cycle>();
        public event Action<Autoclave.Cycle> Chosen;
        readonly VScrollBar scroll = new VScrollBar { Dock = DockStyle.Right, Visible = false };
        readonly List<Column> cols; bool dates, down = true; int sort, sel = -1, hot = -1, hotCol = -1;
        static double Num(Autoclave.Reading r, bool temp) { return r == null ? -99 : temp ? r.Temp : r.Bar; }

        public CycleList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Theme.DarkBars(scroll); Controls.Add(scroll);
            scroll.ValueChanged += (a, b) => Invalidate();
            cols = new List<Column>
            {
                new Column { Name = "Cycle", W = 62, Text = c => c.Number.ToString(), By = c => c.Number },
                new Column { Name = "Date", W = 138, Drop = 3, Text = c => c.When, By = c => c.Date.HasValue ? (c.Date.Value + (c.Start ?? TimeSpan.Zero)).Ticks : 0 },
                new Column { Name = "Program", W = 112, Text = c => c.Program, By = c => c.SetTemp * 1000 + c.HoldMinutes },
                new Column { Name = "Vacuums, bar", W = 134, Drop = 2, Text = c => string.Join("  ", c.Vacuums.Select(v => v.ToString("0.00", CultureInfo.InvariantCulture))), By = c => c.Vacuums.DefaultIfEmpty(9).Max() },
                new Column { Name = "Sterilizing °C", W = 106, Drop = 4, Text = c => Range(c, true), By = c => Num(c.Min, true) },
                new Column { Name = "bar", W = 90, Drop = 1, Text = c => Range(c, false), By = c => Num(c.Min, false) },
                new Column { Name = "Result", W = 116, Text = c => Autoclave.StateNames[(int)c.State], By = c => (int)c.State },
                new Column { Name = "What to check", W = 0, Text = c => c.Short, By = c => c.Flags.Count == 0 ? 99 : (int)c.Flags[0].Key }
            };
        }
        static string Range(Autoclave.Cycle c, bool temp) { return c.Min == null || c.Max == null ? "" : Num(c.Min, temp).ToString(temp ? "0.0" : "0.00", CultureInfo.InvariantCulture) + " – " + Num(c.Max, temp).ToString(temp ? "0.0" : "0.00", CultureInfo.InvariantCulture); }
        static int RowH { get { return AutoclavePage.Z(32); } }
        static int HeadH { get { return AutoclavePage.Z(34); } }
        int Page { get { return Math.Max(1, (Height - HeadH) / RowH); } }

        public void Show_(List<Autoclave.Cycle> items, bool withDates)
        {
            var keep = sel >= 0 && sel < Items.Count ? Items[sel] : null;
            dates = withDates;
            Items = Sorted(items);
            sel = keep == null ? -1 : Items.IndexOf(keep);
            Bar(); if (sel < 0) scroll.Value = 0;
            Pick(sel >= 0 ? sel : Items.Count > 0 ? 0 : -1);
            Invalidate();
        }
        List<Autoclave.Cycle> Sorted(List<Autoclave.Cycle> l) { var by = cols[sort].By; return (down ? l.OrderByDescending(by).ThenByDescending(c => c.Number) : l.OrderBy(by).ThenBy(c => c.Number)).ToList(); }
        void Bar()
        {
            bool need = Items.Count > Page;
            scroll.Maximum = Math.Max(0, Items.Count - 1); scroll.LargeChange = Page; scroll.SmallChange = 1;
            if (!need) scroll.Value = 0; else scroll.Value = Math.Min(scroll.Value, Math.Max(0, Items.Count - Page));
            scroll.Visible = need;
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Bar(); }

        void Pick(int i)
        {
            if (Items.Count == 0) { sel = -1; if (Chosen != null) Chosen(null); Invalidate(); return; }
            sel = Math.Max(0, Math.Min(Items.Count - 1, i));
            if (sel < scroll.Value) scroll.Value = sel; else if (sel >= scroll.Value + Page) scroll.Value = Math.Min(Math.Max(0, Items.Count - Page), sel - Page + 1);
            Invalidate();
            if (Chosen != null) Chosen(Items[sel]);
        }

        /// <summary>The columns that fit: the least needed ones go first when the window is narrow.</summary>
        List<KeyValuePair<Column, Rectangle>> Layout_()
        {
            int w = Width - (scroll.Visible ? scroll.Width : 0) - AutoclavePage.Z(8);
            var show = cols.Where(c => dates || c.Name != "Date").ToList();
            while (show.Sum(c => AutoclavePage.Z(c.W)) + AutoclavePage.Z(120) > w && show.Any(c => c.Drop > 0)) show.Remove(show.Where(c => c.Drop > 0).OrderBy(c => c.Drop).First());
            var l = new List<KeyValuePair<Column, Rectangle>>(); int x = AutoclavePage.Z(8);
            foreach (var c in show) { int cw = c.W == 0 ? Math.Max(20, w - x) : AutoclavePage.Z(c.W); l.Add(new KeyValuePair<Column, Rectangle>(c, new Rectangle(x, 0, cw, HeadH))); x += cw; }
            return l;
        }

        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || k == Keys.PageUp || k == Keys.PageDown || k == Keys.Home || k == Keys.End || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int to = e.KeyCode == Keys.Up ? sel - 1 : e.KeyCode == Keys.Down ? sel + 1 : e.KeyCode == Keys.PageUp ? sel - Page : e.KeyCode == Keys.PageDown ? sel + Page : e.KeyCode == Keys.Home ? 0 : e.KeyCode == Keys.End ? Items.Count - 1 : int.MinValue;
            if (to != int.MinValue) { Pick(to); e.Handled = true; }
        }
        protected override void OnMouseWheel(MouseEventArgs e) { if (scroll.Visible) scroll.Value = Math.Max(0, Math.Min(Math.Max(0, Items.Count - Page), scroll.Value - Math.Sign(e.Delta) * 3)); }
        int RowAt(int y) { int i = y < HeadH ? -1 : (y - HeadH) / RowH + scroll.Value; return i < Items.Count ? i : -1; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = RowAt(e.Y), hc = e.Y >= HeadH ? -1 : Layout_().FindIndex(c => c.Value.Contains(e.Location));
            if (h != hot || hc != hotCol) { hot = h; hotCol = hc; Cursor = h >= 0 || hc >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { hot = hotCol = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Y < HeadH)
            {
                int i = Layout_().FindIndex(c => c.Value.Contains(e.Location)); if (i < 0) return;
                int s = cols.IndexOf(Layout_()[i].Key); down = s == sort && !down; sort = s;
                Show_(Items, dates); return;
            }
            int r = RowAt(e.Y); if (r >= 0) Pick(r);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Panel); g.SmoothingMode = SmoothingMode.AntiAlias;
            const TextFormatFlags F = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            var lay = Layout_(); int w = Width - (scroll.Visible ? scroll.Width : 0);
            for (int i = 0; i < lay.Count; i++)
            {
                bool on = cols.IndexOf(lay[i].Key) == sort; var r = lay[i].Value;
                TextRenderer.DrawText(g, lay[i].Key.Name + (on ? down ? "  ↓" : "  ↑" : ""), on ? Theme.Bold : Theme.Small, r, on || i == hotCol ? Theme.Text : Theme.Dim, F);
            }
            using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, HeadH - 1, w, HeadH - 1);
            if (Items.Count == 0) { TextRenderer.DrawText(g, "No cycles fit this search.", Theme.UiFont, new Rectangle(0, HeadH, w, AutoclavePage.Z(80)), Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
            for (int k = scroll.Value; k < Items.Count; k++)
            {
                int y = HeadH + (k - scroll.Value) * RowH; if (y >= Height) break;
                var c = Items[k];
                if (k == sel || k == hot)
                    using (var p = Theme.Round(new RectangleF(0, y + 1, w - 3, RowH - 3), 8)) using (var b = new SolidBrush(k == sel ? Theme.Mix(Theme.Panel, Theme.Primary, 0.18) : Theme.Hover)) g.FillPath(b, p);
                foreach (var l in lay)
                {
                    var r = new Rectangle(l.Value.X, y, l.Value.Width - AutoclavePage.Z(6), RowH);
                    if (l.Key.Name == "Result")
                    {
                        int d = AutoclavePage.Z(9);
                        using (var b = new SolidBrush(AutoclavePage.StateColor(c.State))) g.FillEllipse(b, r.X + 2, y + (RowH - d) / 2, d, d);
                        r = new Rectangle(r.X + d + AutoclavePage.Z(6), y, r.Width - d - AutoclavePage.Z(6), RowH);
                    }
                    TextRenderer.DrawText(g, l.Key.Text(c), l.Key.Name == "Cycle" ? Theme.Bold : Theme.UiFont, r, l.Key.Name == "What to check" ? Theme.Dim : Theme.Text, F);
                }
            }
        }
    }

    /// <summary>Everything about one cycle: how it went, what to check, temperature and pressure at each step, and the record as the autoclave wrote it.</summary>
    class CycleDetails : Panel
    {
        public Action<Autoclave.Cycle> Save;
        readonly Control view = new Painted(); readonly CycleCurve curve = new CycleCurve(); readonly Pill pdf;
        Autoclave.Cycle c;
        readonly Font big = Theme.F("Segoe UI Semibold", 15f), mono = Theme.F("Consolas", 9f);
        class Painted : Control { public Painted() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); } }

        public CycleDetails()
        {
            AutoScroll = true; Theme.DarkBars(this);
            pdf = Theme.Btn("PDF", (a, b) => { if (c != null && Save != null) Save(c); }); pdf.Glyph = "\uEA90"; pdf.AutoWidth();
            view.Controls.Add(pdf); view.Controls.Add(curve); Controls.Add(view);
            view.Paint += (a, e) => { e.Graphics.Clear(BackColor); Draw(e.Graphics, view.Width); };
            Resize += (a, b) => Fit();
            Show_(null);
        }
        public void Show_(Autoclave.Cycle cycle)
        {
            c = cycle; curve.C = c; pdf.Visible = c != null; curve.Visible = c != null && c.Steps.Count > 0;
            AutoScrollPosition = Point.Empty;
            Fit(); view.Invalidate(); curve.Invalidate();
        }
        void Fit()
        {
            int w = Width; if (w < 60) return;
            int h = Draw(null, w);
            if (h > Height) { w -= SystemInformation.VerticalScrollBarWidth + 2; h = Draw(null, w); }      // room for the scroll bar
            view.BackColor = BackColor; pdf.Location = new Point(w - pdf.Width - AutoclavePage.Z(10), AutoclavePage.Z(2));
            if (view.Width != w || view.Height != h) view.SetBounds(view.Left, view.Top, w, h);
        }

        /// <summary>Draws it (or with no graphics only measures): the height it needs.</summary>
        int Draw(Graphics g, int w)
        {
            int x = AutoclavePage.Z(14), y = AutoclavePage.Z(2), tw = w - x - AutoclavePage.Z(12);
            const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            if (c == null) { if (g != null) TextRenderer.DrawText(g, "Choose a cycle to see its values.", Theme.UiFont, new Point(x, y + AutoclavePage.Z(8)), Theme.Dim); return AutoclavePage.Z(60); }
            if (g != null)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                TextRenderer.DrawText(g, "Cycle " + c.Number, big, new Point(x - 4, y), Theme.Text);
                int d = AutoclavePage.Z(10);
                using (var b = new SolidBrush(AutoclavePage.StateColor(c.State))) g.FillEllipse(b, x, y + AutoclavePage.Z(38), d, d);
                TextRenderer.DrawText(g, Autoclave.StateNames[(int)c.State], Theme.Bold, new Point(x + d + AutoclavePage.Z(4), y + AutoclavePage.Z(33)), Theme.Text);
            }
            y += AutoclavePage.Z(60);
            foreach (var f in c.Flags)
            {
                int h = TextRenderer.MeasureText(f.Value, Theme.UiFont, new Size(tw, 2000), Wrap).Height;
                if (g != null) TextRenderer.DrawText(g, f.Value, Theme.UiFont, new Rectangle(x, y, tw, h), Theme.Text, Wrap);
                y += h + AutoclavePage.Z(6);
            }
            if (c.Steps.Count > 0) { y += AutoclavePage.Z(6); if (g == null) curve.SetBounds(x - AutoclavePage.Z(4), y, tw + AutoclavePage.Z(4), AutoclavePage.Z(290)); y += AutoclavePage.Z(298); }
            int name = AutoclavePage.Z(132), row = AutoclavePage.Z(25);
            foreach (var v in Autoclave.Values(c))
            {
                if (g != null)
                {
                    TextRenderer.DrawText(g, v.Key, Theme.Small, new Rectangle(x, y, name, row), Theme.Dim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(g, v.Value, Theme.UiFont, new Rectangle(x + name, y, tw - name, row), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, x, y + row - 1, x + tw, y + row - 1);
                }
                y += row;
            }
            y += AutoclavePage.Z(16);
            if (g != null) TextRenderer.DrawText(g, "The record as the autoclave wrote it", Theme.Bold, new Point(x - 4, y), Theme.Text);
            y += AutoclavePage.Z(26);
            int ph = TextRenderer.MeasureText(c.Printed, mono, new Size(tw, 5000), TextFormatFlags.Left | TextFormatFlags.NoPadding).Height;
            if (g != null)
            {
                using (var p = Theme.Round(new RectangleF(x, y, tw, ph + AutoclavePage.Z(20)), 10)) using (var b = new SolidBrush(Theme.Field)) g.FillPath(b, p);
                TextRenderer.DrawText(g, c.Printed, mono, new Rectangle(x + AutoclavePage.Z(12), y + AutoclavePage.Z(10), tw - AutoclavePage.Z(16), ph), Theme.Text, TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            return y + ph + AutoclavePage.Z(30);
        }
    }

    /// <summary>Temperature and pressure at each step of one cycle, one chart above the other. The steps are evenly spaced: the records' clock can't be trusted for time.</summary>
    class CycleCurve : Control
    {
        public Autoclave.Cycle C; int hot = -1;
        public CycleCurve() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }

        class Dot { public string Name; public float X; public Autoclave.Reading V, Lo, Hi; }
        /// <summary>The points from left to right (0 to 1): start and end of each vacuum, sterilizing (a band from lowest to highest), drying.</summary>
        static List<Dot> Dots(Autoclave.Cycle c)
        {
            var l = c.Steps.Where(s => s.Value != null).Select(s => new Dot { Name = s.Name, V = s.Value }).ToList();
            if (c.Min != null && c.Max != null) l.Add(new Dot { Name = "Sterilizing", V = c.Ave ?? c.Min, Lo = c.Min, Hi = c.Max });
            if (c.Dry != null) l.Add(new Dot { Name = "Drying start", V = c.Dry });
            for (int i = 0; i < l.Count; i++) l[i].X = (i + 0.5f) / l.Count;
            return l;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (C == null) return;
            var d = Dots(C); float k = AutoclavePage.Z(100) / 100f, x = (e.X - 40 * k) / Math.Max(1, Width - 46 * k);
            int h = d.Count == 0 ? -1 : (int)Math.Max(0, Math.Min(d.Count - 1, Math.Floor(x * d.Count)));
            if (h != hot) { hot = h; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Panel);
            if (C != null) Draw(e.Graphics, new RectangleF(0, 0, Width, Height), C, Theme.Zoom * e.Graphics.DpiY / 96f, Parent != null ? Parent.BackColor : Theme.Panel, Theme.Text, Theme.Dim, Theme.Border, Theme.Dark ? Theme.Mix(Theme.Brand, Color.White, 0.45) : Theme.Brand, hot);
        }

        /// <summary>Also draws the picture in the PDF; k = how much bigger than the screen's normal size.</summary>
        public static void Draw(Graphics g, RectangleF r, Autoclave.Cycle c, float k, Color back, Color text, Color dim, Color grid, Color line, int hot)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var d = Dots(c); if (d.Count == 0) return;
            hot = Math.Min(hot, d.Count - 1);
            float half = r.Height / 2;
            using (var bold = new Font("Segoe UI Semibold", 12f * k, GraphicsUnit.Pixel)) using (var small = new Font("Segoe UI", 11f * k, GraphicsUnit.Pixel))
                for (int part = 0; part < 2; part++)
                {
                    bool temp = part == 0;
                    Func<Autoclave.Reading, double> val = v => temp ? v.Temp : v.Bar;
                    Func<double, string> say = v => v.ToString(temp ? "0.0" : "0.00", CultureInfo.InvariantCulture) + (temp ? " °C" : " bar");
                    double lo = temp ? 0 : -1, hi = temp ? 150 : 2.5;
                    foreach (var p in d) { hi = Math.Max(hi, val(p.Hi ?? p.V)); lo = Math.Min(lo, val(p.Lo ?? p.V)); }
                    float top = r.Y + part * half, foot = 20 * k; var plot = new RectangleF(r.X + 40 * k, top + 24 * k, r.Width - 46 * k, half - 24 * k - foot);
                    Func<double, float> Y = v => plot.Bottom - (float)((v - lo) / (hi - lo)) * plot.Height;
                    string title = temp ? "Temperature" : "Pressure", now = hot < 0 ? (temp ? (c.IsTest ? "" : "- - -  set to " + c.SetTemp.ToString("0.#", CultureInfo.InvariantCulture) + " °C") : "- - -  a good vacuum") : d[hot].Name + ": " + (d[hot].Lo == null ? say(val(d[hot].V)) : say(val(d[hot].Lo)) + " to " + say(val(d[hot].Hi)));
                    using (var tb = new SolidBrush(text)) using (var db = new SolidBrush(dim)) using (var gp = new Pen(grid, Math.Max(1, k))) using (var sp = new Pen(dim, Math.Max(1, k)) { DashStyle = DashStyle.Dash })
                    using (var lp = new Pen(line, 2 * k) { LineJoin = LineJoin.Round }) using (var lb = new SolidBrush(line)) using (var bb = new SolidBrush(back)) using (var end = new StringFormat { Alignment = StringAlignment.Far }) using (var mid = new StringFormat { Alignment = StringAlignment.Center })
                    {
                        g.DrawString(title, bold, tb, r.X, top);
                        g.DrawString(now, small, hot < 0 ? db : tb, new RectangleF(r.X + 90 * k, top, r.Width - 96 * k, 18 * k), end);
                        foreach (double t in temp ? new double[] { 0, 50, 100, 150 } : new double[] { -1, 0, 1, 2 })
                        {
                            g.DrawLine(gp, plot.X, Y(t), plot.Right, Y(t));
                            g.DrawString(t.ToString("0"), small, db, new RectangleF(r.X, Y(t) - 8 * k, 34 * k, 16 * k), end);
                        }
                        if (hot >= 0) using (var hp = new Pen(dim, Math.Max(1, k))) g.DrawLine(hp, plot.X + d[hot].X * plot.Width, plot.Y, plot.X + d[hot].X * plot.Width, plot.Bottom);
                        // the line it was set to: the set temperature, or the vacuum a good step reaches
                        double? aim = temp ? (c.IsTest ? (double?)null : c.SetTemp) : -0.8;
                        if (aim.HasValue) g.DrawLine(sp, plot.X, Y(aim.Value), plot.Right, Y(aim.Value));
                        var pts = d.Select(p => new PointF(plot.X + p.X * plot.Width, Y(val(p.V)))).ToArray();
                        if (pts.Length > 1) g.DrawLines(lp, pts);
                        for (int i = 0; i < d.Count; i++)
                        {
                            if (d[i].Lo != null) { float y1 = Y(val(d[i].Hi)), y2 = Y(val(d[i].Lo)), hw = plot.Width / d.Count * 0.42f; g.FillRectangle(lb, pts[i].X - hw, Math.Min(y1, y2 - 4 * k), hw * 2, Math.Max(4 * k, y2 - y1)); continue; }
                            float s = (i == hot ? 5 : 4) * k; g.FillEllipse(bb, pts[i].X - s - 2 * k, pts[i].Y - s - 2 * k, 2 * s + 4 * k, 2 * s + 4 * k); g.FillEllipse(lb, pts[i].X - s, pts[i].Y - s, 2 * s, 2 * s);
                        }
                        // names under the points: one for each vacuum, then sterilizing and drying
                        for (int i = 0; i < d.Count; i++)
                        {
                            bool start = d[i].Name.EndsWith(" start") && d[i].Name.StartsWith("Vacuum"), pair = start && i + 1 < d.Count && d[i + 1].Name.StartsWith("Vacuum");
                            if (d[i].Name.StartsWith("Vacuum") && !start) continue;
                            float cx = pair ? (pts[i].X + pts[i + 1].X) / 2 : pts[i].X;
                            string t = d[i].Name.StartsWith("Vacuum") ? d[i].Name.Replace(" start", "") : i == d.Count - 1 && d[i].Lo == null ? "Drying" : "Hold";
                            g.DrawString(t, small, db, new RectangleF(cx - 60 * k, plot.Bottom + 3 * k, 120 * k, 16 * k), mid);
                        }
                    }
                }
        }
    }
}
