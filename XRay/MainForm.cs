using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    public partial class MainForm : Form
    {
        public static readonly Icon AppIcon = LoadIcon();
        static Icon LoadIcon()
        {
            try { using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")) return new Icon(s); }
            catch { return SystemIcons.Application; }
        }

        readonly Settings S = Settings.Load();
        readonly KpLink kp;
        SensorHost sensor;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ToolTip tips = new ToolTip { InitialDelay = 300, ReshowDelay = 80, AutoPopDelay = 20000 };
        HoverPreview preview;       // rest the mouse on a patient for 2 seconds: who it is and the newest X-rays
        HoverPreview Preview { get { return preview ?? (preview = new HoverPreview(tips)); } }

        // ------------------------------------------------------------------ UI (built in BuildUi, rebuilt when the theme changes)
        Panel rail, content, home, page;
        RailButton rbPatients, rbInbox, rbStats, rbClave, rbSettings, rbTheme, rbHataba;
        HatabaBuddy hataba;
        StatsPage statsPage;
        AutoclavePage clavePage;
        ClinicWebPage webPage; RailButton rbWeb; bool onWeb;       // the clinic app inside this window (ClinicWeb.cs)
        RailButton rbScreen;
        bool onStats, onClave;
        // patients page
        StatCard stPatients, stXrays;
        StatusPill homeStatus, pageStatus;
        SearchBox searchBox;
        Segmented sortSeg, viewSeg;
        Pill filterBtn;
        Toggle hideEmptyTgl;
        Action layoutTools;
        PatientListHeader listHeader;
        FlowLayoutPanel grid;
        Label gridNote;
        Panel recentRow;            // "Recently opened": the last patients opened on this PC, one click to get back to them
        Panel scheduleRow;          // "On the schedule today": bookings in the clinic app's schedule, one click to open each patient
        int scheduleShown = -1;     // ClinicSync.ScheduleVersion the row was last filled from
        DateTime scheduleDay;       // the day the row was last filled for
        Pill syncBtn;               // "Sync patients": syncs with the clinic app now (it also syncs by itself every few minutes)
        DateTime syncFlashUntil = DateTime.MinValue, syncManualAt = DateTime.MinValue;
        bool syncManual;
        LinkLabel updateLink, updateLink2;
        // patient page
        Pill codeChip, editBtn, notesBtn, pinBtn, bookBtn, statusBtn, fileBtn, toothBtn, removedBtn, fileAllBtn, chartBtn;
        Label greet, greetSub;
        ClockCard clock, clockSmall;
        CasePill casePill;
        Pill chairPill, chairPill2;
        int homeSel = -1, thumbSel = -1;      // keyboard: highlighted patient card / X-ray
        Panel selBar; Label selLabel; Pill selectBtn;
        readonly HashSet<string> selected = new HashSet<string>();
        bool selectMode; string lastClicked;
        readonly ContextMenuStrip cardMenu = new ContextMenuStrip();
        Avatar.Box headFace;
        Label lName, dInfo, dNotes, dCount, dFirst, dLast, dYear, sensorLine, xTitle, inboxNote;
        Card details, take, inboxCard, xrays;
        Segmented capSeg, seriesSeg, sizeSeg;
        Toggle severalTgl, autoTgl;
        Panel severalRow, seriesRow, toothRow;
        Panel seriesPanel; CaptureGuide guide;
        Label seriesTitle;
        TableLayoutPanel mount;
        FlowLayoutPanel thumbs;
        readonly ContextMenuStrip thumbMenu = new ContextMenuStrip();
        TextBox search { get { return searchBox.Box; } }

        // ------------------------------------------------------------------ state
        Patient current;            // null = none (or Inbox when inboxSelected)
        PhotoStrip photoStrip;
        ToothChartForm chartForm;
        bool inboxSelected, showRemoved, onHome = true, homeDirty;
        string sort = "recent";
        int thumbSize = 1;          // 0 small, 1 medium, 2 large
        int modeIndex;              // 0 single, 1 several in a row, 2+ series templates
        string pendingTeeth = "";
        Series activeSeries; int nextSlot;
        ViewerForm viewer;
        SensorState lastState = SensorState.Unknown;
        DateTime lastXray = DateTime.MinValue;
        bool refreshQueued, reallyExit, updateReady, hintShown;
        string updateText = "";
        long dataMs, builtMs;          // how long opening took until the data was read / the window was built
        readonly Timer kpTimer = new Timer { Interval = 3000 };
        readonly Timer showTimer = new Timer { Interval = 700 }, updTimer = new Timer { Interval = 2 * 60 * 1000 }, applyTimer = new Timer { Interval = 10 * 1000 };
        readonly Timer searchTimer = new Timer { Interval = 250 };

        static string StartHiddenFile { get { return Path.Combine(Settings.Dir, "start-hidden.txt"); } }

        public MainForm()
        {
            Program.Step("settings");
            Settings.Current = S;
            Chairside.S = S;
            Chairside.StateChanged += () => OnUi(ChairsideChanged);
            Theme.Palette = S.Palette; Theme.Use(S.IsDark()); Theme.SetZoom(S.UiZoom == 0 ? 100 : S.UiZoom);
            Settings.DefaultStyleNow = S.DefaultStyle;
            Settings.Clock24Now = S.Clock24;
            Enhance.Extra = S.Sharpen;
            Text = "Elhattab X-Ray"; Icon = AppIcon; Font = Theme.UiFont;
            AutoScaleMode = AutoScaleMode.Dpi; MinimumSize = new Size(1100, 700); Size = new Size(1500, 900); StartPosition = FormStartPosition.CenterScreen;
            WindowState = FormWindowState.Maximized; KeyPreview = true;
            DoubleBuffered = true;

            Program.Step("look");
            Store.Open(S.DataDir, S);
            dataMs = Program.OpenedMs; Program.Step("data");
            UpdateTitle();
            BuildUi();
            Program.Step("screens");

            kp = new KpLink(S);
            kp.NewXray += path => OnUi(() => OnNewXray(path));
            kp.NewKpXray += x => OnUi(() => OnKpXray(x));
            kp.StateChanged += st => OnUi(() => { if (sensor == null) ShowState(st); });
            Program.Step("kplink");
            Guarded("Sensor", () => MakeSensor());
            Program.Step("sensor");
            kp.Problem += msg => OnUi(() => Balloon(msg));
            Store.Changed += () => OnUi(QueueRefresh);
            // the extras: paused in safe mode (after the app closed by itself twice), so the X-rays always keep working
            if (!SafeStart.On)
            {
                Action extras = () =>
                {
                    Guarded("Cloud copy", CloudCopy.Start);
                    Guarded("Clinic app sync", ClinicSync.Start);
                    Guarded("Phone copies", PhoneCopy.Start);
                    Guarded("Backup", UsbBackup.Start);
                    Guarded("X-rays from iCloud", ICloudGet.Start);
                    Guarded("Edits between the X-ray PCs", ClinicEdits.Start);
                };
                if (!Light.On) extras();
                else
                {
                    // light mode (slower PC): the window and the sensor first, these a minute later
                    var later = new Timer { Interval = 60000 };
                    later.Tick += (s, e) => { later.Stop(); later.Dispose(); extras(); };
                    later.Start();
                }
            }
            UsbBackup.Notice += msg => OnUi(() => Balloon(msg));
            ICloudGet.Changed += () => OnUi(UpdateClinicBtns);
            ClinicEdits.InUse = id => { var v = viewer; return v != null && !v.IsDisposed && v.ShownId == id; };
            ClinicEdits.Changed += () => OnUi(ShowWarnings);
            // the recycle bin lets go of what has been there 30 days: shortly after start, then once a day
            var binSweep = new Timer { Interval = 45000 };
            binSweep.Tick += (s, e) => { binSweep.Interval = 24 * 3600 * 1000; Task.Run(() => { try { RecycleBin.Sweep(); } catch (Exception ex) { Log.Write("Recycle bin sweep", ex); } }); };
            binSweep.Start();
            // versions before 2.53.0 saved the sensor's raw levels, which look almost white in Windows and KP Dental: make those clear once
            if (S.FaintFix < 100 && !SafeStart.On)
            {
                var faint = new Timer { Interval = 60000 };
                faint.Tick += (s, e) => { faint.Stop(); faint.Dispose(); Guarded("Faint X-ray fix", FixFaint); };
                faint.Start();
            }
            ClinicSync.Changed += () => OnUi(() =>
            {
                try { foreach (var c in grid.Controls.OfType<PatientCard>()) c.Invalidate(); } catch { }
                ShowSyncState();
                if ((ClinicSync.ScheduleVersion != scheduleShown || scheduleDay != DateTime.Today) && onHome) Guarded("Schedule row", () => FillSchedule(search.Text.Trim() != "", Store.Patients));
                var bn = ClinicSync.BookNote; if (bn != "") { ClinicSync.BookNote = ""; Balloon(bn); }
            });

            tray.Icon = AppIcon; tray.Text = "Elhattab X-Ray"; tray.Visible = true;
            var tm = new ContextMenuStrip();
            tm.Items.Add("Open Elhattab X-Ray", null, (s, e) => ShowMe());
            tm.Items.Add("Sync patients now", null, (s, e) =>
            {
                if (!ClinicSync.Linked) { ShowMe(); SyncPatientsNow(); return; }
                ClinicSync.RunNow().ContinueWith(t => OnUi(() => Balloon(t.Result ?? "Patients are in step with the clinic app.")));
            });
            if (SafeStart.On) tm.Items.Add("Safe mode: turn everything back on", null, (s, e) => LeaveSafeMode());
            tm.Items.Add("Exit", null, (s, e) => { reallyExit = true; Close(); });
            tray.ContextMenuStrip = tm;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowMe(); };
            thumbMenu.Opening += (s, e) => BuildThumbMenu(e);
            searchTimer.Tick += (s, e) => { searchTimer.Stop(); FillPatients(); };

            builtMs = Program.OpenedMs; Program.Step("rest");
            Load += (s, e) => Started();
            FormClosing += Closing_;
        }

        /// <summary>While the app is idle the assistant studies the doctor's labelled X-rays (low priority, a few per second).</summary>
        void OnHatabaSwitched()
        {
            OnUi(() => { if (rbHataba != null) { rbHataba.Active = Hataba.On; rbHataba.Pic = HatabaArt.Still(HatabaArt.CW, HatabaArt.CH, HatabaMood.Happy, false); rbHataba.Invalidate(); } });
        }

        static System.Threading.Timer keepSync, keepStudy, keepBrain;

        void OpenQuiz()
        {
            Activity.Use("hataba.quiz");
            try { using (var f = new TeachForm(true)) f.ShowDialog(this); }
            catch (Exception ex) { Log.Write("Hataba's quiz", ex); }
        }

        void OpenTeaching()
        {
            Activity.Use("hataba.teaching");
            try { using (var f = new TeachForm()) f.ShowDialog(this); }
            catch (Exception ex) { Log.Write("Teaching mode failed", ex); MessageBox.Show(this, "Teaching mode couldn't open: " + ex.Message, "Hataba"); }
            RefreshAfterTeaching();
        }
        void OpenTurning()
        {
            Activity.Use("hataba.turning");
            try { using (var f = new TurnForm()) f.ShowDialog(this); }
            catch (Exception ex) { Log.Write("Turning lessons failed", ex); MessageBox.Show(this, "Turning lessons couldn't open: " + ex.Message, "Hataba"); }
            RefreshAfterTeaching();
        }
        void RefreshAfterTeaching() { try { Store.RaiseChanged(); System.Threading.Tasks.Task.Run(() => Assistant.Sync()); } catch { } }

        /// <summary>"Update ready" sits left of the pills (never under the case timer), measured after its text changes.</summary>
        void PlaceUpdateLinks()
        {
            if (updateLink != null && chairPill != null)
            {
                bool line2 = chairPill.Top == homeStatus.Top;      // Chairside is on the first line: the second line is free
                int right = line2 ? updateLink.Parent.Width - 6 : (clock.Visible && clock.Top == chairPill.Top ? homeRef.Left : chairPill.Left) - 14;
                updateLink.Location = new Point(Math.Max(0, right - updateLink.PreferredWidth), line2 ? homeStatus.Bottom + 12 : chairPill.Top + (chairPill.Height - updateLink.PreferredHeight) / 2);
                updateLink.BringToFront();
            }
            if (updateLink2 != null && chairPill2 != null)
            {
                // short here ("Update 3.5.0 ready"), and only where it's clear of the name and the buttons (the patients page always shows it)
                if (updateLink2.Text != updateText.Split('–')[0].Trim()) { updateLink2.Text = updateText.Split('–')[0].Trim(); tips.SetToolTip(updateLink2, updateText); }
                int left = pinOn ? (!ClinicSync.Linked ? pinBtn : S.ClinicPage ? fileBtn : statusBtn).Right + 12 : lName.Right + 12, right = headRight - 14;
                updateLink2.Location = new Point(right - updateLink2.PreferredWidth, pageRef.Top + (pageRef.Height - updateLink2.PreferredHeight) / 2);
                updateLink2.Visible = updateReady && right - updateLink2.PreferredWidth >= left;
                updateLink2.BringToFront();
            }
        }

        void StudyLater()
        {
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    System.Threading.Thread.Sleep(20000);
                    Assistant.Sync();                                   // what Hataba learned on the other PCs
                    var syncTimer = new System.Threading.Timer(_ => Assistant.Sync(), null, 600000, 600000);
                    keepStudy = new System.Threading.Timer(_ => Study(), null, 3 * 3600000, 3 * 3600000);   // a little more study every 3 hours
                    GC.KeepAlive(syncTimer); keepSync = syncTimer;
                    keepBrain = new System.Threading.Timer(_ => Brain.Tick((m, ok) => Hataba.Say(m, ok ? HatabaMood.Party : HatabaMood.Think, 12, null, "study")), null, 30000, 600000);   // Colab brain arriving, night training
                    System.Threading.Thread.Sleep(Light.On ? 1500000 : 300000);   // 5 minutes after start (25 on a slower PC): not while the doctor is opening the first patients
                    Study();
                }
                catch (Exception ex) { Log.Write("Assistant study stopped", ex); }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.Lowest };
            t.Start();
        }

        static int studying;
        /// <summary>Hataba studies every X-ray the doctor labelled or turned (skips ones he already knows).</summary>
        static void Study()
        {
            if (System.Threading.Interlocked.Exchange(ref studying, 1) == 1) return;
            var th = System.Threading.Thread.CurrentThread; var pri = th.Priority;
            try
            {
                th.Priority = System.Threading.ThreadPriority.Lowest;      // never slows the window or the sensor
                var full = Store.AllImagesFull();
                var todo = full.Where(x => !x.Hidden && (!string.IsNullOrEmpty(x.Teeth) || x.Rotation != 0 || x.FlipH)).OrderByDescending(x => x.Taken).Take(1500).ToList();
                int n = 0;
                foreach (var x in todo)
                {
                    if (Assistant.UpToDate(x)) continue;
                    if (!File.Exists(x.FullPath)) continue;
                    try { var g = ImageLoader.Load(x.FullPath); Assistant.Learn(x, g); n++; } catch { }
                    System.Threading.Thread.Sleep(Assistant.StudyFast ? 60 : Light.On ? 2500 : 600);
                }
                Assistant.Flush();
                // KP's picture processing: learn from KP's own processed copies (40 per run, newest first)
                try
                {
                    KpTeacher.Apply();
                    int k = KpTeacher.Study(full.Where(x => !x.Hidden).OrderByDescending(x => x.Taken), Assistant.StudyFast ? 120 : 40);
                    if (k > 0) Log.Write("Hataba learned KP's picture from " + k + " more X-rays");
                }
                catch (Exception ex) { Log.Write("KP learning stopped", ex); }
                if (n > 0) { Log.Write("Hataba studied " + n + " X-rays"); if (Assistant.StudyFast) Hataba.Say("Done studying! I learned from " + n + " X-rays. Ask me \"report card\" to see how I'm doing.", HatabaMood.Party, 8, null, "study"); }
            }
            catch (Exception ex) { Log.Write("Hataba's study stopped", ex); }      // runs on a helper thread: an error ends the study, never the app
            finally { studying = 0; Assistant.StudyFast = false; try { th.Priority = pri; } catch { } }
        }

        /// <summary>Runs one part of the start; if it fails, the rest of the app still opens (and the details are kept in crash.txt).</summary>
        static void Guarded(string what, Action a)
        {
            try { a(); }
            catch (Exception ex) { Log.Write(what + " could not start", ex); SafeStart.Crashed(what + " could not start (the app went on)", ex, false); }
        }

        void LeaveSafeMode()
        {
            SafeStart.Reset();
            Balloon("Everything is back on from the next start. Close Elhattab X-Ray (right-click the icon → Exit) and open it again.");
        }

        void Started()
        {
            // updates first: whatever fails below, the app still finds and installs a fixed version
            Guarded("Updates", StartUpdates);
            // 2.95 activity log: what is used and what fails on this PC, for the doctor's Claude (Activity.cs)
            Guarded("Activity log", () =>
            {
                Activity.Start();
                Activity.Max("ms.start.window", builtMs); Activity.Max("ms.start.app", Program.OpenedMs);      // which part of a slow start is ours
                Program.Step("shown"); Program.StepsDone();
                foreach (var st in Program.Steps) Activity.Max("ms.open." + st.Key, st.Value);
                Log.Write("Opening: window built after " + builtMs + " ms (data " + dataMs + "), shown after " + Program.OpenedMs + " ms; " + string.Join(", ", Program.Steps.Select(st => st.Key + " " + st.Value)));
                try { Activity.Took("start", (long)(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds, 15000); } catch { }
                if (SafeStart.Level > 0) Activity.Use("safe_start");
                var wt = new Timer { Interval = 20000 }; wt.Tick += (s, e) => Activity.WatchWindows(); wt.Start();
                WatchClicks();
            });
            // Hataba's brain and what he learned are loaded behind the open window (this took most of the opening time),
            // so they are ready for the first X-ray
            new System.Threading.Thread(() =>
            {
                try
                {
                    System.Threading.Thread.Sleep(Light.On ? 60000 : 3000);
                    var w = System.Diagnostics.Stopwatch.StartNew();
                    bool brain = Brain.Ready, eye = Findings.Ready; long loaded = w.ElapsedMilliseconds;
                    Assistant.ReportCard();
                    Activity.Max("ms.warm.brain", loaded); Activity.Max("ms.warm.learned", w.ElapsedMilliseconds - loaded);
                    Log.Write("Hataba is ready behind the window: brain " + loaded + " ms, what he learned " + (w.ElapsedMilliseconds - loaded) + " ms");
                }
                catch (Exception ex) { Log.Write("Hataba could not get ready", ex); }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "Hataba warm-up" }.Start();
            // 2.99: the doctor's "Suggest" tab on every big window, never on the chairside screen patients see (Suggest.cs)
            Guarded("Suggest tab", () =>
            {
                ElhattabSuggest.Suggest.Wanted = f => !(f is PatientScreen) && f.ClientSize.Width >= 640 && f.ClientSize.Height >= 420 &&
                    (f is MainForm || f is ViewerForm || f is CompareForm || f.FormBorderStyle == FormBorderStyle.Sizable);
                ElhattabSuggest.Suggest.ScreenOf = f => Task.FromResult(f != this ? f.GetType().Name : onWeb ? "Clinic app" : onSettings ? "Settings" : onStats ? "Statistics" : onClave ? "Autoclave" : onHome ? "Patients" : inboxSelected ? "Inbox" : "Patient page");
                ElhattabSuggest.Suggest.Start("xray", Updater.CurrentText);
            });
            Guarded("KP Dental link", () => kp.Start());
            // every time Elhattab X-Ray opens it takes the sensor, also from KP Dental: an earlier "give it to KP Dental" lasts
            // only until KP Dental closes or Elhattab X-Ray is opened again (2.73)
            S.SensorChoiceReset272 = true;
            if (S.SensorToKp) { S.SensorToKp = false; Log.Write("Sensor: Elhattab X-Ray opened, so it takes the sensor back from KP Dental"); }
            S.Save();
            if (sensor != null) Guarded("Sensor service", () => sensor.Start());
            ownerTimer.Tick += (s, e) => { try { AutoOwner(); } catch (Exception ex) { Log.Write("Sensor owner check", ex); } };
            ownerTimer.Start();
            if (S.ScreenOn && Screen.AllScreens.Length > 1 && !SafeStart.On) { try { Chairside.Welcome(); } catch (Exception ex) { Log.Write("Chairside screen could not open", ex); } }
            Guarded("Home page", ShowHome);
            Guarded("Sensor status", () => ShowState(kp.State));
            Log.Write("App started" + (SafeStart.On ? " in safe mode " + SafeStart.Level : ""));
            if (Light.On) Log.Write("Light mode on. " + Light.PcLine);
            Guarded("Home folder check", HomeFix.Report);
            if (SafeStart.On)
            {
                Text += "  —  safe mode";
                Balloon(SafeStart.Why + ", so it opened in safe mode: X-rays work, the extras (Hataba, clinic app sync, cloud copy, backups" +
                        (SafeStart.Level >= 2 ? ", and the sensor, which KP Dental drives for now" : "") + ") are paused. A fixed version installs by itself. Right-click the icon → \"Safe mode: turn everything back on\" to try them again.");
            }
            var back = Updater.WentBackFrom();
            if (back != null) Balloon("Version " + back + " kept closing while opening on this PC, so the previous version was put back. A fixed version installs by itself.");
            if (!SafeStart.On) Guarded("Hataba's study", StudyLater);
            if (!SafeStart.On) try
            {
                Hataba.OpenTeaching = () => BeginInvoke((Action)OpenTeaching);
                Hataba.OpenQuiz = () => BeginInvoke((Action)OpenQuiz);
                Hataba.OpenTurning = () => BeginInvoke((Action)OpenTurning);
                Hataba.OpenSettings = () => BeginInvoke((Action)(() => { if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); OpenSettings(); if (onSettings && setPage != null) setPage.ShowHataba(); }));
                Settings.SharedChanged += () => { try { BeginInvoke((Action)(() => { try { Hataba.Restyle(); } catch { } })); } catch { } };
                hataba = Hataba.Attach(this, "main", () => ClientRectangle);
                hataba.Context = () => new HatabaContext { Patient = current, PatientXrays = current != null ? Store.ImagesOf(current.Id).Count : 0,
                    Working = teeth => (string)Invoke((Func<string>)(() => SetWorkingTooth(teeth))) };
            hataba.WhatNow = () =>
                {
                    if (current == null || inboxSelected) return null;
                    var imgs = Store.ImagesOf(current.Id);
                    string first = (current.Name ?? "").Trim().Split(' ')[0];
                    if (imgs.Count == 0) return first + " has no X-rays yet. The sensor is ready — take one and I'll read it.";
                    string lastS = imgs.Select(i => i.Taken ?? "").Max(); DateTime last;
                    string when = DateTime.TryParse(lastS, out last) ? ", the last on " + last.ToString("d MMM yyyy") : "";
                    return first + ": " + imgs.Count + (imgs.Count == 1 ? " X-ray" : " X-rays") + when + ". Open one and I'll read it with you.";
                };
                Hataba.Switched += OnHatabaSwitched;
                if (!string.IsNullOrEmpty(S.LastVersion) && S.LastVersion != Updater.CurrentText)
                    Hataba.Say("Hi! I'm Hataba (حطبة), new in version " + Updater.CurrentText + ". I read your X-rays with you: root filling length, dark areas at root tips, upper/lower. Click me any time; Ctrl+J hides me.", HatabaMood.Wave, 14, null, "greeting");
                else Hataba.Say(Hataba.Greeting(), HatabaMood.Wave, 9, null, "greeting");
            }
            catch (Exception ex) { Log.Write("Hataba could not start", ex); }

            Guarded("Start", StartRest);
        }

        void StartRest()
        {
            if (File.Exists(StartHiddenFile)) { try { File.Delete(StartHiddenFile); } catch { } }   // older versions restarted hidden after an update

            if (S.LastVersion != Updater.CurrentText)
            {
                string note = "";
                try { note = File.ReadAllText(Path.Combine(Updater.AppDir, "whatsnew.txt")).Trim(); } catch { }
                if (S.LastVersion != "") Balloon("Updated to v" + Updater.CurrentText + (note != "" ? ": " + note : ""));
                S.LastVersion = Updater.CurrentText; S.Save();
            }

            showTimer.Tick += (s, e) =>
            {
                try { if (File.Exists(Program.ShowFile)) { File.Delete(Program.ShowFile); ShowMe(); } } catch { }
            };
            showTimer.Start();

            // KP Dental may add patients or X-rays at any time: refresh when its database changes
            kpTimer.Tick += (s, e) =>
            {
                CheckKp();
            };
            kpTimer.Start();
            var health = new Timer { Interval = 30000 }; health.Tick += (s, e) => CheckHealth(false); health.Start(); CheckHealth(false);
            if (Store.OpenError != null) { Balloon("KP Dental's data folder can't be used: " + Store.OpenError); Store.OpenError = null; }
            else if (Store.Lib.IsKp && !S.KpRecoveryAsked) BeginInvoke((Action)(() => AskRecovery(false)));
        }

        void StartUpdates()
        {
            updTimer.Tick += (s, e) => CheckUpdate(false);
            Activated += (s, e) => { if ((DateTime.Now - lastCheck).TotalSeconds > 60) CheckUpdate(false); };
            updTimer.Start();
            var healthy = new Timer { Interval = 8000 };
            healthy.Tick += (s, e) => { healthy.Stop(); healthy.Dispose(); Updater.MarkHealthy(); SafeStart.Healthy(); };   // still running after 8 seconds = the update is good
            healthy.Start();
            var first = new Timer { Interval = 3000 };
            first.Tick += (s, e) => { first.Stop(); first.Dispose(); CheckUpdate(false); };
            first.Start();
            applyTimer.Tick += (s, e) =>
            {
                // a downloaded update installs at the next start, when you click it, or by itself only when nobody has
                // touched the PC for 10 minutes and no X-ray came in the last 10 minutes, and at most once every 6 hours,
                // so a busy day with several new versions doesn't restart the app again and again
                if (OursInFront()) lastUsed = DateTime.Now;
                if (onWeb && Idle.Seconds() >= 600 && webPage != null) LeaveWeb();          // nobody here for 10 minutes: money and files don't stay on a screen patients can see
                if (!updateReady || (DateTime.Now - lastXray).TotalMinutes < 10) return;
                if (ClinicWebPage.Busy) return;                                            // something may be half written in the clinic page
                if (Idle.Seconds() < 600) return;
                if (Capturing() || Store.SaveError != null) return;
                if (!Updater.AutoInstallAllowed()) return;
                Updater.NoteAutoInstall();
                Log.Write("Installing the update while the PC is free");
                InstallUpdate(false);
            };
            applyTimer.Start();
        }

        DateTime lastUsed = DateTime.Now;
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        /// <summary>Is one of this app's windows (main window or viewer) the one being used?</summary>
        static bool OursInFront()
        {
            try { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id; }
            catch { return true; }
        }

        static System.Threading.Timer clickWatch; int clickBusy;
        /// <summary>Once a second: how long would a click wait now? The longest wait and how often it was over a third of a
        /// second go into the activity log, so a slow PC shows up there.</summary>
        void WatchClicks()
        {
            clickWatch = new System.Threading.Timer(_ =>
            {
                if (!IsHandleCreated || IsDisposed || System.Threading.Interlocked.Exchange(ref clickBusy, 1) == 1) return;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        clickBusy = 0; long ms = sw.ElapsedMilliseconds;
                        if (ms > 120000) return;                    // the PC was asleep
                        Activity.Max("ms.click_wait", ms); if (ms > 300) Activity.Use("slow.click_wait");
                    }));
                }
                catch { clickBusy = 0; }
            }, null, 60000, 1000);
        }

        void OnUi(Action a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { } }

        // ------------------------------------------------------------------ layout
        static Label L(string text, Font f, Color c) { return new Label { Text = text, Font = f, ForeColor = c, AutoSize = true, BackColor = Color.Transparent }; }

        /// <summary>A row inside a card: title and helper text on the left, a control on the right.</summary>
        static Panel Row(string title, string sub, Control right, int height = 58)
        {
            var p = new Panel { Dock = DockStyle.Top, Height = height, BackColor = Theme.Panel };
            var t = L(title, Theme.Bold, Theme.Text); t.Location = new Point(0, sub == null ? (height - 20) / 2 : 8);
            p.Controls.Add(t);
            if (sub != null) { var s = L(sub, Theme.Small, Theme.Dim); s.Location = new Point(0, 30); s.MaximumSize = new Size(200, 0); p.Controls.Add(s); }
            if (right != null)
            {
                right.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                p.Controls.Add(right);
                p.Resize += (a, b) => right.Location = new Point(p.Width - right.Width, (p.Height - right.Height) / 2);
            }
            return p;
        }

        static Panel Gap(int h, DockStyle d = DockStyle.Top) { return new Panel { Dock = d, Height = h, Width = h, BackColor = Color.Transparent }; }

        void BuildUi()
        {
            SuspendLayout();
            Controls.Clear();
            BackColor = Theme.Back; ForeColor = Theme.Text; Font = Theme.UiFont;
            Theme.Building = true;
            try { BuildUiParts(); }
            finally { Theme.Building = false; }
            ResumeLayout();
            ShowState(lastState);
        }

        void BuildUiParts()
        {

            // ---- side rail (like Victor Ray): logo, Patients, Inbox, Settings, theme
            rail = new Panel { Dock = DockStyle.Left, Width = 96, Padding = new Padding(14, 14, 6, 14), BackColor = Theme.Back };
            var railCard = new Card { Dock = DockStyle.Fill, Radius = 34, Padding = new Padding(0, 12, 0, 12), Fill = Theme.Rail };
            var logo = new LogoMark { Location = new Point(12, 14) };
            var ver = L("v" + Updater.CurrentText, Theme.Small, Theme.Dim);
            rbPatients = new RailButton("", "Patients: search, open or add a patient", tips);
            rbInbox = new RailButton("", "Inbox – X-rays not filed yet", tips);
            rbStats = new RailButton("\uE9D2", "Statistics: patients, X-rays, busy times, teeth, sensor use and case times", tips);
            rbStats.Click += (s, e) => OpenStats();
            rbClave = new RailButton("thermometer", "Autoclave: read its cycle records from the USB flash, see what failed or needs a check", tips);
            rbClave.Click += (s, e) => OpenClave();
            rbWeb = new RailButton("layout-grid", "Clinic app: schedule, patients, money, stock, messages and everything else on the clinic's website (Ctrl+5)", tips);
            rbWeb.Click += (s, e) => OpenWeb(null);
            rbClinic = new RailButton("cloud", "The clinic's patients and X-rays, brought here from iCloud (read only)", tips) { Visible = false };
            rbClinic.Click += (s, e) => OpenClinic(null);
            rbScreen = new RailButton("\uE7F4", "Chairside screen on the dental unit (F9 welcome · Shift+F9 close · right-click for more)", tips);
            rbScreen.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) ChairMenu(rbScreen, e.Location); else ToggleScreen(); };
            rbScreen.Active = Chairside.IsOpen;
            rbSettings = new RailButton("", "Settings: sensor, look of the X-rays, backup, clinic app and more", tips);
            rbHataba = new RailButton("", "Hataba (حطبة), your AI assistant — click to turn him on or off (Ctrl+J)", tips) { Pic = HatabaArt.Still(HatabaArt.CW, HatabaArt.CH, HatabaMood.Happy, false), Active = Hataba.On };
            rbHataba.Click += (s, e) => Hataba.Toggle();
            var rbHelp = new RailButton("\uE897", "Help, short lessons and Report a problem (Ctrl+F1)", tips);
            rbHelp.Click += (s, e) => ShowHelp();
            rbTheme = new RailButton(Theme.Dark ? "" : "", Theme.Dark ? "Light theme" : "Dark theme", tips);
            rbPatients.Click += (s, e) => ShowHome();
            rbInbox.Click += (s, e) => OpenInbox();
            rbSettings.Click += (s, e) => OpenSettings();
            rbTheme.Click += (s, e) => { S.ThemeMode = Theme.Dark ? 0 : 1; S.DarkTheme = S.ThemeMode == 1; S.Save(); Theme.Palette = S.Palette; Theme.Use(S.IsDark()); RebuildUi(); };
            // hints: names under the icons, when the screen is tall enough for them
            float dpi; using (var sg = Graphics.FromHwnd(IntPtr.Zero)) dpi = sg.DpiY / 96f;
            bool named = S.ShowHints && Screen.FromControl(this).WorkingArea.Height >= 800 * Theme.Zoom * dpi;
            if (named)
            {
                rbPatients.Named("Patients"); rbWeb.Named("Clinic app"); rbInbox.Named("Inbox"); rbStats.Named("Statistics"); rbClave.Named("Autoclave"); rbClinic.Named("Clinic"); rbScreen.Named("Chairside");
                rbSettings.Named("Settings"); rbHataba.Named("Hataba"); rbHelp.Named("Help"); rbTheme.Named(Theme.Dark ? "Light" : "Dark");
            }
            railCard.Controls.Add(logo); railCard.Controls.Add(ver);
            railCard.Controls.Add(rbPatients); railCard.Controls.Add(rbWeb); railCard.Controls.Add(rbInbox); railCard.Controls.Add(rbStats); railCard.Controls.Add(rbClave); railCard.Controls.Add(rbClinic); railCard.Controls.Add(rbScreen); railCard.Controls.Add(rbSettings); railCard.Controls.Add(rbHataba); railCard.Controls.Add(rbHelp); railCard.Controls.Add(rbTheme);
            layRail = () =>
            {
                int w = railCard.Width;
                logo.Left = (w - logo.Width) / 2;
                ver.Location = new Point((w - ver.Width) / 2, logo.Bottom + 4);
                int y = ver.Bottom + 22;
                rbTheme.Location = new Point((w - rbTheme.Width) / 2, railCard.Height - rbTheme.Height - (named ? 22 : 16));        // clear of the bar's round end
                var pages = new Control[] { rbPatients, rbWeb, rbInbox, rbStats, rbClave, rbClinic, rbScreen, rbSettings, rbHataba }.Where(b => b == rbClinic ? ICloudGet.Ready : b != rbWeb || S.ClinicPage).ToArray();
                rbWeb.Visible = S.ClinicPage;
                // on a short window the buttons move closer, so Help and the theme button stay clear of them
                int gap = Math.Max(0, Math.Min(named ? 10 : 12, (rbTheme.Top - y - pages.Sum(b => b.Height) - rbHelp.Height) / (pages.Length + 1)));
                foreach (var b in pages) { b.Location = new Point((w - b.Width) / 2, y); y += b.Height + gap; }
                rbHelp.Location = new Point((w - rbHelp.Width) / 2, Math.Max(y, rbTheme.Top - rbHelp.Height - gap));
            };
            railCard.Resize += (s, e) => layRail();
            rail.Controls.Add(railCard);

            content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 14, 18, 14), BackColor = Theme.Back };
            Program.Step("ui.rail");
            BuildHome(); Program.Step("ui.home");
            BuildPatientPage(); Program.Step("ui.patient");
            BuildSettingsPage(); Program.Step("ui.settings");
            statsPage = new StatsPage(S) { OpenPatient = p => OpenPatient(p) };
            content.Controls.Add(statsPage);
            clavePage = new AutoclavePage(S);
            content.Controls.Add(clavePage);
            webPage = new ClinicWebPage { Taking = () => S.AutoFile && !inboxSelected ? current : null, OpenHere = p => OpenPatient(p), Leave = LeaveWeb };
            content.Controls.Add(webPage);
            content.Controls.Add(setPage); content.Controls.Add(page); content.Controls.Add(home);
            content.Controls.Add(BuildWarnBar());

            Controls.Add(content); Controls.Add(rail);
            // UI size: every box of the window grows or shrinks with the text (built at normal size, then scaled once)
            if (Theme.Zoom != 1f) { content.Scale(new SizeF(Theme.Zoom, Theme.Zoom)); rail.Scale(new SizeF(Theme.Zoom, Theme.Zoom)); }
        }

        RailButton rbClinic; Pill clinicBtn; Action layRail; Patient clinicPatient;

        /// <summary>The Clinic button (left bar) and "From the clinic" on the patient's page: only on a PC that gets the clinic's X-rays from iCloud.</summary>
        void UpdateClinicBtns()
        {
            if (rbClinic == null || layRail == null) return;
            bool on = ICloudGet.Ready;
            rbClinic.Badge = on ? ICloudGet.Unseen(S) : 0;
            rbClinic.Visible = on; layRail();
            UpdateClinicBtn();
        }

        void UpdateClinicBtn()
        {
            if (clinicBtn == null) return;
            int n = 0; clinicPatient = null;
            if (ICloudGet.Ready && current != null && !inboxSelected)
                try { clinicPatient = ICloudGet.Find(current); n = ICloudGet.NotHere(clinicPatient, Store.ImagesOf(current.Id, true)).Count; } catch (Exception ex) { Log.Write("X-rays from the clinic", ex); }
            if (n > 0) { clinicBtn.Text = n + " from the clinic"; clinicBtn.AutoWidth(); }
            clinicBtn.Visible = n > 0;
            clinicBtn.Parent.PerformLayout();
        }

        /// <summary>One patient's X-rays as the clinic has them (edits there are sent to the clinic PC), or the clinic's whole list.</summary>
        void OpenClinic(Patient inClinic)
        {
            var snap = ICloudGet.Snap; if (snap == null) return;
            Activity.Use("clinic.icloud");
            if (inClinic != null) { using (var f = new BackupView(snap, ICloudGet.Root, inClinic, ClinicEdits.CanSend)) f.ShowDialog(this); return; }
            ICloudGet.Seen(S); rbClinic.Badge = 0;
            using (var f = new RestoreForm(ICloudGet.Dir, true)) f.ShowDialog(this);
            ICloudGet.Seen(S); rbClinic.Badge = 0;
        }

        void RebuildUi()
        {
            bool wasHome = onHome, wasSettings = onSettings, wasStats = onStats, wasClave = onClave, wasWeb = onWeb;
            BuildUi();
            if (wasWeb) OpenWeb(null);
            else if (wasSettings) OpenSettings();
            else if (wasStats) OpenStats();
            else if (wasClave) OpenClave();
            else if (wasHome) ShowHome(); else if (inboxSelected) OpenInbox(); else if (current != null) OpenPatient(current); else ShowHome();
            if (viewer != null && !viewer.IsDisposed) viewer.Invalidate(true);
        }

        void BuildHome()
        {
            home = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Back };
            sort = string.IsNullOrEmpty(S.PatientSort) ? "recent" : S.PatientSort;

            // one header: Good morning, Dr. ... and the date on the left; sensor, clock and Chairside on the right
            var hello = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Theme.Back };
            greet = L("", Theme.F("Segoe UI Semibold", 20f), Theme.Text); greet.Location = new Point(0, 2);
            greetSub = L("", Theme.UiFont, Theme.Dim); greetSub.Location = new Point(2, 46);
            hello.Controls.Add(greet); hello.Controls.Add(greetSub);
            UpdateGreeting();
            clock = new ClockCard { Compact = true, Height = 36, Width = 260, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            stPatients = new StatCard("Patients"); stXrays = new StatCard("X-rays");      // totals are on the Statistics page
            homeStatus = new StatusPill { Anchor = AnchorStyles.Top | AnchorStyles.Right, Width = 300 };
            HookSensorPill(homeStatus);
            updateLink = MakeUpdateLink();
            chairPill = MakeChairPill();
            homeUpd = SmallBtn("\uE896", "Check for updates now", () => CheckUpdate(true));
            homeRef = SmallBtn("\uE72C", "Refresh: read patients and X-rays again (F5)", RefreshNow);
            hello.Controls.Add(homeStatus); hello.Controls.Add(clock); hello.Controls.Add(chairPill); hello.Controls.Add(updateLink); hello.Controls.Add(homeUpd); hello.Controls.Add(homeRef);
            layoutHome = () =>
            {
                homeStatus.Location = new Point(hello.Width - homeStatus.Width, 6);
                // one line when the greeting leaves room: Chairside, refresh, updates, clock, sensor; then Chairside goes to the second line, then the clock too
                int free = homeStatus.Left - 6 - clock.PillWidth() - 6 - homeUpd.Width - 4 - homeRef.Width - greet.Right - 24;
                bool wide = free > 0, one = free > chairPill.Width + 8;
                if (!one) chairPill.Location = new Point(hello.Width - chairPill.Width, 50);
                clock.Location = wide ? new Point(homeStatus.Left - clock.Width - 6, 6) : new Point(chairPill.Left - clock.Width - 10, 50);
                bool clockOn = wide || clock.Right - clock.PillWidth() > greetSub.Right + 16;
                clock.Visible = clockOn;
                // check for updates and refresh, just left of the clock (or of the sensor when the clock is hidden)
                // (2.82.0 put them under the clock's wide box, where they couldn't be seen: measured from the drawn pill now)
                // (clock.Visible reads false until the window is shown, which put them over the clock in 2.82.1: use clockOn)
                int bx = clockOn ? clock.Right - clock.PillWidth() : homeStatus.Left, by = clockOn ? clock.Top : homeStatus.Top;
                homeUpd.Location = new Point(bx - homeUpd.Width - 6, by); homeRef.Location = new Point(homeUpd.Left - homeRef.Width - 4, by);
                if (one) chairPill.Location = new Point(homeRef.Left - chairPill.Width - 8, 6);
                homeUpd.BringToFront(); homeRef.BringToFront(); chairPill.BringToFront();
                PlaceUpdateLinks();
            };
            hello.Resize += (s, e) => layoutHome();
            homeStatus.Fitted = layoutHome;

            var searchRow = new Panel { Dock = DockStyle.Top, Height = 62, BackColor = Theme.Back };
            searchBox = new SearchBox("Search by name, code or phone") { Location = new Point(0, 2), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var newBtn = Theme.Btn("New patient", (s, e) => NewPatient(), 0, true);
            newBtn.Glyph = "\uE710"; newBtn.Height = 54; newBtn.Font = Theme.F("Segoe UI Semibold", 11f); newBtn.AutoWidth(); newBtn.Width += 10;
            newBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            syncBtn = Theme.Btn("Sync patients", (s, e) => SyncPatientsNow(), 0, false);
            syncBtn.Glyph = "\uE895"; syncBtn.Height = 54; syncBtn.Font = newBtn.Font; syncBtn.AutoWidth(); syncBtn.Width += 10;
            syncBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tips.SetToolTip(syncBtn, SyncTip());
            tips.SetToolTip(newBtn, "Add a patient who isn't in the list yet. Search first, so nobody is added twice.");
            searchRow.Controls.Add(searchBox); searchRow.Controls.Add(syncBtn); searchRow.Controls.Add(newBtn);
            searchRow.Resize += (s, e) =>
            {
                newBtn.Location = new Point(searchRow.Width - newBtn.Width, 2);
                syncBtn.Location = new Point(newBtn.Left - syncBtn.Width - 8, 2);
                searchBox.Width = syncBtn.Left - 14;
            };
            searchBox.Recolor();
            search.TextChanged += (s, e) => { searchTimer.Stop(); searchTimer.Start(); };
            search.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { var first = grid.Controls.OfType<PatientCard>().FirstOrDefault(); if (first != null) OpenPatient(first.P); e.SuppressKeyPress = true; }
                if (e.KeyCode == Keys.Escape) { search.Text = ""; e.SuppressKeyPress = true; }
            };

            // tools: sort, filter, hide patients with no X-rays, Cards / List
            var tools = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Theme.Back };
            sortSeg = new Segmented("Last X-ray", "A–Z", "Code", "Most X-rays") { Location = new Point(0, 4) };
            sortSeg.SetQuiet(Math.Max(0, Array.IndexOf(SortKeys, sort)));
            sortSeg.Changed += () => SetSort(SortKeys[sortSeg.Index]);
            tips.SetToolTip(sortSeg, "Order of the patients. Last X-ray (the default): whoever had an X-ray most recently is first, and the list re-sorts by itself after each new X-ray.\n(In the List view you can also click a column name.)");
            filterBtn = Theme.Btn("Filter", (s, e) => FilterMenu().Show(filterBtn, 0, filterBtn.Height)); filterBtn.Glyph = "\uE71C";
            filterBtn.Location = new Point(sortSeg.Right + 10, 6);
            tips.SetToolTip(filterBtn, "Show only patients seen lately, or only pinned ones");
            hideEmptyTgl = new Toggle { Checked = S.HideEmptyPatients };
            var hideLbl = L("Hide patients with no X-rays", Theme.UiFont, Theme.Text); hideLbl.Cursor = Cursors.Hand;
            hideLbl.Click += (s, e) => hideEmptyTgl.Checked = !hideEmptyTgl.Checked;
            hideEmptyTgl.Changed += () => { S.HideEmptyPatients = hideEmptyTgl.Checked; S.Save(); FillPatients(); };
            tips.SetToolTip(hideEmptyTgl, "Patients without any X-ray leave the list.\nThey still show when you search, when pinned, and on the day they're added.");
            tips.SetToolTip(hideLbl, "Patients without any X-ray leave the list.\nThey still show when you search, when pinned, and on the day they're added.");
            viewSeg = new Segmented("Cards", "List") { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            viewSeg.SetQuiet(S.PatientView == 1 ? 1 : 0);
            tips.SetToolTip(viewSeg, "Cards show each patient as a box. List shows more patients on the screen.");
            viewSeg.Changed += () => { S.PatientView = viewSeg.Index; S.Save(); FillPatients(); };
            tools.Controls.Add(sortSeg); tools.Controls.Add(filterBtn); tools.Controls.Add(hideEmptyTgl); tools.Controls.Add(hideLbl); tools.Controls.Add(viewSeg);
            layoutTools = () =>
            {
                viewSeg.Location = new Point(tools.Width - viewSeg.Width, 4);
                Func<Control, int> mid = c => sortSeg.Top + (sortSeg.Height - c.Height) / 2;      // all on one line
                filterBtn.Location = new Point(sortSeg.Right + 10, mid(filterBtn));
                hideEmptyTgl.Location = new Point(filterBtn.Right + 18, mid(hideEmptyTgl));
                hideLbl.Location = new Point(hideEmptyTgl.Right + 8, mid(hideLbl));
                const string full = "Hide patients with no X-rays";
                hideLbl.Text = hideLbl.Left + TextRenderer.MeasureText(full, hideLbl.Font).Width < viewSeg.Left - 12 ? full : "Hide no X-rays";
            };
            tools.Resize += (s, e) => layoutTools();

            // a line under the tools: what's shown, then Find duplicates and Recycle bin
            var noteRow = new Panel { Dock = DockStyle.Top, Height = 30, BackColor = Theme.Back };
            gridNote = new Label { AutoSize = false, AutoEllipsis = true, Font = Theme.Small, ForeColor = Theme.Dim, BackColor = Theme.Back, Location = new Point(2, 4), Height = 22, TextAlign = ContentAlignment.MiddleLeft };
            var removedLink = new LinkLabel { Text = "Recycle bin", AutoSize = true, Font = Theme.Small, LinkColor = Theme.Dim, ActiveLinkColor = Theme.Accent, BackColor = Theme.Back, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            removedLink.LinkClicked += (s, e) => ShowRemovedPatients();
            var dupLink = new LinkLabel { Text = "Find duplicates", AutoSize = true, Font = Theme.Small, LinkColor = Theme.Dim, ActiveLinkColor = Theme.Accent, BackColor = Theme.Back, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            dupLink.LinkClicked += (s, e) => ShowDuplicates();
            noteRow.Controls.Add(gridNote); noteRow.Controls.Add(removedLink); noteRow.Controls.Add(dupLink);
            noteRow.Resize += (s, e) =>
            {
                removedLink.Location = new Point(noteRow.Width - removedLink.Width - 4, 6); dupLink.Location = new Point(removedLink.Left - dupLink.Width - 14, 6);
                gridNote.Width = Math.Max(60, dupLink.Left - 16);
            };

            // recently opened patients on this PC (under the search box, hidden while searching)
            recentRow = new Panel { Dock = DockStyle.Top, Height = Theme.Z(80), BackColor = Theme.Back, Visible = false };
            recentRow.Resize += (s, e) => LayoutRecent();

            // today's bookings in the clinic app's schedule (above Recently opened, hidden while searching)
            scheduleRow = new Panel { Dock = DockStyle.Top, Height = Theme.Z(80), BackColor = Theme.Back, Visible = false };
            scheduleRow.Resize += (s, e) => LayoutSchedule();

            listHeader = new PatientListHeader { Dock = DockStyle.Top, Visible = false, BackColor = Theme.Back, Sort = sort };
            listHeader.SortClicked += k => SetSort(k);

            grid = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Back, Padding = new Padding(0, 4, 0, 10) };
            grid.Resize += (s, e) => SizeRows();
            Theme.DarkBars(grid); gridSigs.Clear(); homeSel = -1;

            home.Controls.Add(grid); home.Controls.Add(listHeader); home.Controls.Add(noteRow); home.Controls.Add(tools); home.Controls.Add(recentRow); home.Controls.Add(scheduleRow); home.Controls.Add(searchRow); home.Controls.Add(hello);
        }

        static readonly string[] SortKeys = { "recent", "az", "code", "count" };

        void SetSort(string key)
        {
            sort = key; S.PatientSort = key == "recent" ? null : key; S.Save();
            sortSeg.SetQuiet(Math.Max(0, Array.IndexOf(SortKeys, key)));
            FillPatients();
        }

        /// <summary>Filter: patients with an X-ray in the last N days, pinned only, no X-rays hidden.</summary>
        ContextMenuStrip FilterMenu()
        {
            var m = new ContextMenuStrip();
            m.Items.Add(new ToolStripLabel("Last X-ray") { ForeColor = SystemColors.GrayText });
            foreach (var d in new[] { 0, 1, 7, 30, 365 })
            {
                int days = d;
                string t = days == 0 ? "Any time" : days == 1 ? "Today" : days == 365 ? "In the last 12 months" : "In the last " + days + " days";
                var it = new ToolStripMenuItem(t) { Checked = S.PatientSeenDays == days };
                it.Click += (s, e) => { S.PatientSeenDays = days; S.Save(); FillPatients(); };
                m.Items.Add(it);
            }
            m.Items.Add(new ToolStripSeparator());
            var pin = new ToolStripMenuItem("Only pinned patients") { Checked = S.PatientPinnedOnly };
            pin.Click += (s, e) => { S.PatientPinnedOnly = !S.PatientPinnedOnly; S.Save(); FillPatients(); };
            m.Items.Add(pin);
            var hide = new ToolStripMenuItem("Hide patients with no X-rays") { Checked = S.HideEmptyPatients };
            hide.Click += (s, e) => hideEmptyTgl.Checked = !S.HideEmptyPatients;
            m.Items.Add(hide);
            if (FiltersOn > 0 || S.HideEmptyPatients)
            {
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("Show every patient", null, (s, e) => { S.PatientSeenDays = 0; S.PatientPinnedOnly = false; S.Save(); hideEmptyTgl.Checked = false; FillPatients(); });
            }
            return m;
        }

        int FiltersOn { get { return (S.PatientSeenDays > 0 ? 1 : 0) + (S.PatientPinnedOnly ? 1 : 0); } }

        /// <summary>Width of the patients page's list without its scroll bar (the same whether the bar shows or not).</summary>
        int GridRoom() { return grid.ClientSize.Width - grid.Padding.Horizontal - (grid.VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth) - 4; }
        /// <summary>How many cards sit beside each other: as many as fit at their normal width.</summary>
        int CardsAcross() { return Math.Max(1, (GridRoom() + Theme.Z(14)) / Theme.Z(246)); }

        /// <summary>List rows, and the cards of a row together, fill the width of the patients page.</summary>
        void SizeRows()
        {
            if (grid == null) return;
            int room = GridRoom(), w = Math.Max(500, room), cw = Math.Max(Theme.Z(200), room / CardsAcross() - Theme.Z(14));
            grid.SuspendLayout();
            foreach (var c in grid.Controls.OfType<PatientCard>()) { int want = c.Row ? w : cw; if (c.Width != want) c.Width = want; }
            grid.ResumeLayout();
            if (listHeader != null && listHeader.RowWidth != w) { listHeader.RowWidth = w; listHeader.Invalidate(); }
        }

        Action layoutHome, layoutHead;                 // put the pills of the two headers in their places again
        int headRight; bool pinOn;                     // where the right side of the patient's header starts; Edit / Notes / Pin are shown
        Pill homeUpd, homeRef, pageUpd, pageRef, pageGo, pagePause, pageEnd;
        /// <summary>A small round button with only an icon (beside the clock).</summary>
        Pill SmallBtn(string glyph, string tip, Action click)
        {
            var b = Theme.Btn("", (s, e) => click()); b.Glyph = glyph; b.Width = 36; b.Height = 36; b.Anchor = AnchorStyles.Top | AnchorStyles.Right; b.TabStop = false;
            tips.SetToolTip(b, tip);
            return b;
        }

        /// <summary>F5 / the refresh button: reads KP's patients and X-rays again now, instead of waiting for the next check.</summary>
        void RefreshNow()
        {
            try { var k = Store.Lib as KpLibrary; if (k != null) k.Forget(); } catch (Exception ex) { Log.Write("Refresh", ex); }
            homeDirty = true;
            QueueRefresh();
        }

        LinkLabel MakeUpdateLink()
        {
            var l = new LinkLabel { AutoSize = true, Visible = updateReady, LinkColor = Theme.Orange, ActiveLinkColor = Theme.Orange, BackColor = Color.Transparent, Font = Theme.Bold, Text = updateText, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            l.LinkClicked += (s, e) => InstallUpdate(false);
            return l;
        }

        void BuildPatientPage()
        {
            page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Back, Visible = false };

            // header: ←  CODE 123   Name   [Edit] [Notes]            ● sensor
            var header = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = Theme.Back };
            var back = Theme.Btn("", (s, e) => ShowHome()); back.Glyph = ""; back.Width = 44; back.Height = 44; back.Location = new Point(0, 8);
            tips.SetToolTip(back, "Back to patients (Esc)");
            codeChip = new Pill { Primary = true, Height = 44, Location = new Point(54, 8), Font = Theme.F("Segoe UI Semibold", 13f), TabStop = false };
            lName = L("", Theme.F("Segoe UI Semibold", 18f), Theme.Text); lName.Location = new Point(220, 14);
            editBtn = Theme.Btn("Edit", (s, e) => EditPatient()); editBtn.Glyph = ""; editBtn.AutoWidth();
            tips.SetToolTip(editBtn, "Change the name, age, phone or other details of this patient");
            notesBtn = Theme.Btn("Notes", (s, e) => EditNotes()); notesBtn.Glyph = ""; notesBtn.AutoWidth();
            tips.SetToolTip(notesBtn, "Notes about this patient, for the clinic only");
            pinBtn = Theme.Btn("Pin", (s, e) => TogglePin()); pinBtn.Glyph = "\uE718"; pinBtn.AutoWidth();
            tips.SetToolTip(pinBtn, "Pin this patient to the top of the patients page");
            bookBtn = Theme.Btn("Add to schedule", (s, e) => AddToSchedule(current)); bookBtn.Glyph = "\uE787"; bookBtn.AutoWidth();
            tips.SetToolTip(bookBtn, "Add this patient to the clinic schedule");
            statusBtn = Theme.Btn("Status", (s, e) => { var m = new ContextMenuStrip(); StatusItems(m.Items, current, null); m.Show(statusBtn, new Point(0, statusBtn.Height)); }); statusBtn.Glyph = "\uE73E"; statusBtn.AutoWidth();
            tips.SetToolTip(statusBtn, "Today's visit in the clinic app: Done, Postponed, Cancelled, No show.\nDone also stops the case timer and records the finish time.");
            fileBtn = Theme.Btn("Clinic file", (s, e) => OpenWeb(current)); fileBtn.Glyph = "layout-grid"; fileBtn.AutoWidth();
            tips.SetToolTip(fileBtn, "This patient's file in the clinic app: visits, payments, plan, photos, prescriptions");
            clockSmall = new ClockCard { Compact = true, Height = 36, Width = 260, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            casePill = new CasePill { CurrentPatientId = () => current != null && !inboxSelected ? current.Id : null, Width = 230, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            casePill.Click += (s, e) => { var me = e as MouseEventArgs; if (me == null || me.Button == MouseButtons.Left) CaseClick(); };
            casePill.StartHere = () => { if (current != null && !inboxSelected) Cases.Start(current, false); };
            tips.SetToolTip(casePill, "Case timer: how long you work on this patient.\nStarts with the first X-ray (Settings) or when you click.");
            pageStatus = new StatusPill { Anchor = AnchorStyles.Top | AnchorStyles.Right, Width = 300 };
            HookSensorPill(pageStatus);
            updateLink2 = MakeUpdateLink();
            lName.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right && current != null && !inboxSelected) PatientMenu(lName, e.Location); };
            lName.Cursor = Cursors.Hand; tips.SetToolTip(lName, "Right-click for options (or press the Menu key)");
            headFace = new Avatar.Box { Size = new Size(46, 46), Location = new Point(56, 9), Visible = false, BackColor = Theme.Back };
            headFace.Click += (s, e) => EditPatient(); headFace.Cursor = Cursors.Hand;
            header.Controls.Add(headFace);
            pageUpd = SmallBtn("\uE896", "Check for updates now", () => CheckUpdate(true));
            pageRef = SmallBtn("\uE72C", "Refresh: read this patient's X-rays again (F5)", RefreshNow);
            pageGo = SmallBtn("\uE768", "Case timer: start, or mark a lap while it runs, or carry on after a pause (F6, or 5 on the number pad)", () => CaseKey(Keys.F6));
            pagePause = SmallBtn("\uE769", "Case timer: pause / carry on (F7, or 4 on the number pad)", () => CaseKey(Keys.F7));
            pageEnd = SmallBtn("\uE71A", "Case timer: end the case (F8, or 6 on the number pad)", () => CaseKey(Keys.F8));
            header.Controls.Add(pageUpd); header.Controls.Add(pageRef); header.Controls.Add(pageGo); header.Controls.Add(pagePause); header.Controls.Add(pageEnd);
            header.Controls.Add(back); header.Controls.Add(codeChip); header.Controls.Add(lName); header.Controls.Add(editBtn); header.Controls.Add(notesBtn); header.Controls.Add(pinBtn); header.Controls.Add(bookBtn); header.Controls.Add(statusBtn); header.Controls.Add(fileBtn); header.Controls.Add(casePill); header.Controls.Add(chairPill2 = MakeChairPill()); header.Controls.Add(clockSmall); header.Controls.Add(pageStatus); header.Controls.Add(updateLink2);
            layoutHead = () =>
            {
                Func<Control, int> mid = c => back.Top + (back.Height - c.Height) / 2;
                pinOn = current != null && !inboxSelected;
                lName.Left = !pinOn ? codeChip.Right + 16 : headFace.Right + 12; lName.MaximumSize = Size.Empty;
                var mine = new[] { editBtn, notesBtn, pinBtn, bookBtn, statusBtn, fileBtn }; var words = new[] { "Edit", "Notes", current != null && S.IsPinned(current.Id) ? "Pinned" : "Pin", "Add to schedule", "Status", "Clinic file" };
                bookBtn.Visible = statusBtn.Visible = pinOn && ClinicSync.Linked; if (!ClinicSync.Linked) mine = mine.Take(3).ToArray();
                fileBtn.Visible = pinOn && ClinicSync.Linked && S.ClinicPage; if (!S.ClinicPage) mine = mine.Where(b => b != fileBtn).ToArray();
                // what gives way on a small screen, in this order: Chairside (it's in the side bar too), the words on Edit / Notes / Pin, the clock, the end of a long name
                // (with the clinic app inside, Edit / Notes / Pin lose their words first, so Status and Clinic file keep theirs on a full HD screen)
                bool some = false;
                for (int less = 0; ; less++)
                {
                    for (int i = 0; i < mine.Length; i++) { bool icon = less >= 2 || (some && i < 3); mine[i].Text = icon ? "" : words[i]; if (icon) mine[i].Width = mine[i].Height; else mine[i].AutoWidth(); }
                    int x = header.Width - pageStatus.Width;
                    pageStatus.Location = new Point(x, mid(pageStatus));
                    clockSmall.Visible = less < 3;
                    if (less < 3) { clockSmall.Location = new Point(x - clockSmall.Width - 6, mid(clockSmall)); x = clockSmall.Right - clockSmall.PillWidth(); }
                    x -= pageUpd.Width + 6; pageUpd.Location = new Point(x, mid(pageUpd));
                    x -= pageRef.Width + 4; pageRef.Location = new Point(x, mid(pageRef));
                    x -= 10;
                    foreach (var c in new[] { pageEnd, pagePause, pageGo }) { x -= c.Width + 4; c.Location = new Point(x, mid(c)); }
                    casePill.Location = new Point(x - 4 - casePill.Width, mid(casePill)); x = casePill.Right - casePill.PillWidth();
                    chairPill2.Visible = less < 1;
                    if (less < 1) { x -= chairPill2.Width + 8; chairPill2.Location = new Point(x, mid(chairPill2)); }
                    int buttons = pinOn ? 16 + mine.Sum(c => c.Width + 8) : 0;
                    if (less >= 3) { lName.AutoEllipsis = true; lName.MaximumSize = new Size(Math.Max(60, x - 16 - buttons - lName.Left), lName.Font.Height + 6); }
                    int at = lName.Right + 16;
                    foreach (var c in mine) { c.Location = new Point(at, mid(c)); at += c.Width + 8; }
                    headRight = x;
                    if (less >= 3 || lName.Right + buttons + 16 <= x) break;
                    if (less == 1 && S.ClinicPage && !some) { some = true; less--; }
                }
                pagePause.Quiet = pageEnd.Quiet = Cases.Active == null;
                foreach (var c in new Control[] { pageUpd, pageRef, pageEnd, pagePause, pageGo, chairPill2 }) c.BringToFront();
                PlaceUpdateLinks();
            };
            header.Resize += (s, e) => layoutHead();
            pageStatus.Fitted = casePill.Fitted = layoutHead;

            // left column: Details + Take an X-ray (or the Inbox card)
            var left = new Panel { Dock = DockStyle.Left, Width = 360, BackColor = Theme.Back, Padding = new Padding(0, 6, 14, 0) };

            details = new Card { Dock = DockStyle.Top, Height = 270 };
            dYear = new Label { AutoSize = false, Size = new Size(230, 20), Font = Theme.Small, ForeColor = Theme.Dim, TextAlign = ContentAlignment.MiddleRight };
            tips.SetToolTip(dYear, "X-rays of this patient taken in the last 12 months (removed ones aren't counted)");
            var dHead = Row("Details", null, dYear, 34);
            var ministats = new Panel { Dock = DockStyle.Top, Height = 74, BackColor = Theme.Panel };
            dCount = MiniStat(ministats, 0, "X-rays"); dFirst = MiniStat(ministats, 1, "First X-ray"); dLast = MiniStat(ministats, 2, "Last X-ray");
            ministats.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = Theme.Round(new RectangleF(0, 4, ministats.Width - 1, ministats.Height - 8), 14)) using (var b = new SolidBrush(Theme.Field)) e.Graphics.FillPath(b, p);
            };
            ministats.Resize += (s, e) => ministats.Invalidate();
            dInfo = new Label { Dock = DockStyle.Top, Height = 46, Font = Theme.UiFont, ForeColor = Theme.Text, Padding = new Padding(0, 10, 0, 0), AutoEllipsis = true };
            dNotes = new Label { Dock = DockStyle.Fill, Font = Theme.UiFont, ForeColor = Theme.Orange, AutoEllipsis = true, Cursor = Cursors.Hand };
            dNotes.Click += (s, e) => { if (current != null) EditNotes(); };
            details.Controls.Add(dNotes); details.Controls.Add(dInfo); details.Controls.Add(ministats); details.Controls.Add(dHead);

            take = new Card { Dock = DockStyle.Top, Height = 438 };
            capSeg = new Segmented("Single", "Series");
            capSeg.Changed += () => SetMode();
            tips.SetToolTip(capSeg, "Single: one X-ray. Series: a set, such as bitewings or a full mouth, one box after the other.");
            var takeHead = Row("Take an X-ray", null, capSeg, 46);
            takeHead.Controls[0].Font = Theme.F("Segoe UI Semibold", 12.5f);
            seriesSeg = new Segmented("Bitewings · 2", "Bitewings · 4", "Full mouth · 18");
            seriesSeg.SetQuiet(2);
            seriesSeg.Changed += () => SetMode();
            seriesRow = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Theme.Panel, Visible = false };
            seriesSeg.Location = new Point(0, 6); seriesRow.Controls.Add(seriesSeg);
            seriesRow.Resize += (s, e) => seriesSeg.Width = seriesRow.Width;
            toothBtn = Theme.Btn("Choose", (s, e) => PickTooth()); toothBtn.Glyph = ""; toothBtn.AutoWidth();
            tips.SetToolTip(toothBtn, "Choose the tooth before the X-ray, and the X-ray is named by itself");
            toothRow = Row("Tooth", "Optional — you can label it later", toothBtn);
            severalTgl = new Toggle();
            severalTgl.Changed += () => SetMode();
            tips.SetToolTip(severalTgl, "On: the next X-rays all get the same tooth, until you choose another");
            severalRow = Row("Several in a row", "Keep the tooth for each X-ray", severalTgl);
            autoTgl = new Toggle { Checked = S.AutoFile };
            autoTgl.Changed += () => { S.AutoFile = autoTgl.Checked; S.Save(); ShowReadyFor(); };
            var autoRow = Row("Automatic", "New X-rays go into this patient", autoTgl);
            tips.SetToolTip(autoTgl, "When on, every new X-ray from the sensor goes straight into the patient open here.\nWhen off it goes to the Inbox.");
            sensorLine = new Label { Dock = DockStyle.Top, Height = 40, Font = Theme.Bold, ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft };
            HookSensorPill(sensorLine);
            var hint = takeHint = new Label { Dock = DockStyle.Top, Height = 44, Font = Theme.Small, ForeColor = Theme.Dim, Text = "Take the X-ray with the sensor as usual; it appears here by itself." };
            var kpBtn = Theme.Btn("Open KP acquisition", (s, e) => OpenKpAcquisition()); kpBtn.AutoWidth();
            var kpRow = Row("KP Dental", "Or take it there", kpBtn);
            tips.SetToolTip(kpBtn, "Gives KP Dental the sensor, opens KP Dental and goes to its Acquisition screen.\nWhen KP Dental closes, Elhattab X-Ray takes the sensor back by itself.");
            take.Controls.Add(hint); take.Controls.Add(kpRow); take.Controls.Add(sensorLine); take.Controls.Add(autoRow); take.Controls.Add(severalRow); take.Controls.Add(toothRow); take.Controls.Add(seriesRow); take.Controls.Add(takeHead);

            inboxCard = new Card { Dock = DockStyle.Top, Height = 200, Visible = false };
            inboxNote = new Label { Dock = DockStyle.Top, Height = 92, Font = Theme.UiFont, ForeColor = Theme.Dim, Text = "X-rays land here when no patient is open or Automatic is off. Right-click an X-ray to file it to a patient." };
            fileAllBtn = Theme.Btn("File all to a patient…", (s, e) => FileAll(), 0, true);
            tips.SetToolTip(fileAllBtn, "Moves every X-ray in the Inbox to one patient");
            var fileRow = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Theme.Panel };
            fileRow.Controls.Add(fileAllBtn); fileAllBtn.Location = new Point(0, 6);
            inboxCard.Controls.Add(fileRow); inboxCard.Controls.Add(inboxNote); inboxCard.Controls.Add(Row("Inbox", null, null, 36));

            left.Resize += (s, e) => SizeLeft();
            left.Controls.Add(inboxCard); left.Controls.Add(take); left.Controls.Add(Gap(14)); left.Controls.Add(details);

            // right: X-rays card
            xrays = new Card { Dock = DockStyle.Fill, Padding = new Padding(20, 16, 12, 12) };
            var xHead = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Theme.Panel };
            xTitle = L("X-rays", Theme.F("Segoe UI Semibold", 13f), Theme.Text); xTitle.Location = new Point(0, 10);
            sizeSeg = new Segmented("S", "M", "L") { Width = 130 };
            sizeSeg.SetQuiet(thumbSize);
            tips.SetToolTip(sizeSeg, "Size of the X-rays on this page: small, medium or large");
            sizeSeg.Changed += () => { thumbSize = sizeSeg.Index; ShowThumbs(); };
            removedBtn = Theme.Btn("Show removed", (s, e) => { showRemoved = !showRemoved; removedBtn.Text = showRemoved ? "Hide removed" : "Show removed"; removedBtn.AutoWidth(); xHead.PerformLayout(); ShowThumbs(); });
            tips.SetToolTip(removedBtn, "Removed X-rays are kept. Show them here to bring one back.");
            var importBtn = Theme.Btn("Import…", null); importBtn.Glyph = ""; importBtn.AutoWidth();
            tips.SetToolTip(importBtn, "Bring in X-rays that are already saved as files on this PC");
            var im = new ContextMenuStrip();
            im.Items.Add("X-ray files…", null, (s, e) => ImportFiles());
            im.Items.Add("KP Dental X-rays from the last day → Inbox", null, (s, e) => ImportRecent(1));
            im.Items.Add("KP Dental X-rays from the last 30 days → Inbox", null, (s, e) => ImportRecent(30));
            im.Items.Add("All KP Dental X-rays (archive) → Inbox", null, (s, e) => ImportRecent(0));
            importBtn.Click += (s, e) =>
            {
                bool kpMode = Store.Lib.IsKp;
                for (int i = 1; i < im.Items.Count; i++) im.Items[i].Visible = !kpMode;   // KP's own files are already in the list
                im.Show(importBtn, 0, importBtn.Height);
            };
            selectBtn = Theme.Btn("Select", (s, e) => { selectMode = !selectMode; if (!selectMode) ClearSelection(); UpdateSelBar(); });
            selectBtn.Glyph = "\uE762"; selectBtn.AutoWidth();
            tips.SetToolTip(selectBtn, "Pick several X-rays (or Ctrl+click, Shift+click, Ctrl+A)");
            chartBtn = Theme.Btn("Chart", (s, e) => OpenChart()); chartBtn.Glyph = "\uE80A"; chartBtn.AutoWidth();
            tips.SetToolTip(chartBtn, "Full-mouth chart: drag an X-ray onto a tooth to name it");
            xHead.Controls.Add(xTitle); xHead.Controls.Add(sizeSeg); xHead.Controls.Add(removedBtn); xHead.Controls.Add(importBtn); xHead.Controls.Add(selectBtn); xHead.Controls.Add(chartBtn);
            clinicBtn = Theme.Btn("From the clinic", (s, e) => { if (clinicPatient != null) OpenClinic(clinicPatient); }); clinicBtn.Glyph = "\uE753"; clinicBtn.AutoWidth(); clinicBtn.Visible = false;
            tips.SetToolTip(clinicBtn, "X-rays of this patient that the clinic has and this PC doesn't. Read only.");
            xHead.Controls.Add(clinicBtn);
            xHead.Layout += (s, e) =>
            {
                int x = xHead.Width - sizeSeg.Width; sizeSeg.Location = new Point(x, 4);
                if (chartBtn.Visible) { x -= chartBtn.Width + 10; chartBtn.Location = new Point(x, 4); }
                x -= importBtn.Width + 10; importBtn.Location = new Point(x, 4);
                x -= removedBtn.Width + 10; removedBtn.Location = new Point(x, 4);
                x -= selectBtn.Width + 10; selectBtn.Location = new Point(x, 4);
                if (clinicBtn.Visible) { x -= clinicBtn.Width + 10; clinicBtn.Location = new Point(x, 4); }
            };
            selBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, Visible = false, BackColor = Theme.Panel, WrapContents = false, Padding = new Padding(0, 2, 0, 4) };
            selLabel = L("", Theme.Bold, Theme.Text); selLabel.Margin = new Padding(0, 10, 12, 0);
            selBar.Controls.Add(selLabel);
            foreach (var b in new[]
            {
                SelBtn("All", "\uE8B3", () => SelectAll()),
                SelBtn("Which teeth", "\uE8EC", () => BulkTeeth()),
                SelBtn("Turn", "\uE7AD", () => BulkTurn(90)),
                SelBtn("Move to…", "\uE8DE", () => BulkMove()),
                SelBtn("Export…", "\uE78C", () => BulkExport()),
                SelBtn("Print…", "\uE749", () => PrintImages(SelectedImages())),
                SelBtn("Remove", "\uE74D", () => BulkRemove()),
                SelBtn("Done", "\uE711", () => { selectMode = false; ClearSelection(); UpdateSelBar(); }),
            }) selBar.Controls.Add(b);

            seriesPanel = new Panel { Dock = DockStyle.Top, Height = 360, Visible = false, BackColor = Theme.Panel, Padding = new Padding(0, 4, 8, 10) };
            seriesTitle = L("", Theme.Bold, Theme.Text); seriesTitle.Margin = new Padding(0, 10, 10, 0);
            mount = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Panel };
            var sHead = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, WrapContents = false, BackColor = Theme.Panel };
            sHead.Controls.Add(seriesTitle);
            sHead.Controls.Add(Theme.Btn("New series", (s, e) => { activeSeries = null; nextSlot = 0; ShowSeries(); }));
            var earlier = Theme.Btn("Earlier series ▾", null);
            earlier.Click += (s, e) => EarlierSeriesMenu().Show(earlier, 0, earlier.Height);
            sHead.Controls.Add(earlier);
            sHead.Controls.Add(new Label { Text = "Click a box to (re)take that one next. Double-click to view.", AutoSize = true, ForeColor = Theme.Dim, Font = Theme.Small, Margin = new Padding(10, 14, 0, 0) });
            guide = new CaptureGuide();
            guide.BackBtn.Click += (s, e) => { var t = CurrentTemplate; if (t == null || nextSlot < 0) return; nextSlot = (nextSlot - 1 + t.Slots.Count) % t.Slots.Count; FillMount(); };
            guide.SkipBtn.Click += (s, e) => { if (nextSlot < 0) return; int n = FirstEmpty(nextSlot + 1); if (n >= 0) nextSlot = n; else { var t = CurrentTemplate; if (t != null) nextSlot = (nextSlot + 1) % t.Slots.Count; } FillMount(); };
            guide.PrintBtn.Click += (s, e) => { if (activeSeries != null) PrintImages(Store.ImagesOfSeries(activeSeries.Id).Where(x => x.Slot >= 0).OrderBy(x => x.Slot).ToList()); };
            guide.NewBtn.Click += (s, e) => { activeSeries = null; nextSlot = 0; ShowSeries(); };
            seriesPanel.Controls.Add(mount); seriesPanel.Controls.Add(guide); seriesPanel.Controls.Add(sHead);

            thumbs = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Panel, Padding = new Padding(0, 0, 0, 8) };
            Theme.DarkBars(thumbs);
            photoStrip = new PhotoStrip { Dock = DockStyle.Bottom, Visible = false };
            xrays.Controls.Add(thumbs); xrays.Controls.Add(photoStrip); xrays.Controls.Add(seriesPanel); xrays.Controls.Add(BuildUndoBar()); xrays.Controls.Add(selBar); xrays.Controls.Add(xHead);

            page.Controls.Add(xrays); page.Controls.Add(left); page.Controls.Add(Gap(8)); page.Controls.Add(header);
        }

        static Label MiniStat(Panel host, int col, string caption)
        {
            var v = new Label { Font = Theme.F("Segoe UI Semibold", 11.5f), ForeColor = Theme.Text, BackColor = Theme.Field, TextAlign = ContentAlignment.BottomCenter, AutoSize = false };
            var c = new Label { Text = caption, Font = Theme.Small, ForeColor = Theme.Dim, BackColor = Theme.Field, TextAlign = ContentAlignment.TopCenter, AutoSize = false };
            host.Controls.Add(v); host.Controls.Add(c);
            host.Resize += (s, e) =>
            {
                int w = (host.Width - 16) / 3;
                v.SetBounds(8 + col * w, 10, w, 30); c.SetBounds(8 + col * w, 40, w, 22);
            };
            return v;
        }

        // ------------------------------------------------------------------ navigation
        void ShowHome()
        {
            onHome = true; LeaveSettings();
            home.Visible = true; page.Visible = false;
            rbPatients.Active = true; rbInbox.Active = false; rbPatients.Invalidate(); rbInbox.Invalidate();
            FillPatients();
            BeginInvoke((Action)(() => { try { search.Focus(); } catch { } }));
        }

        void OpenPatient(Patient p)
        {
            Activity.Use("patient.open");
            if (kpAway != null) { ShowWarnings(); return; }
            var before = current;
            Patient fresh;
            try { fresh = Store.GetPatient(p.Id); } catch (Exception ex) when (KpTrouble(ex)) { return; }
            current = fresh ?? p;
            inboxSelected = false;
            if (before == null || before.Id != current.Id) { activeSeries = null; nextSlot = 0; pendingTeeth = Session.WorkingOn(current.Id); showRemoved = false; }
            if (before == null || before.Id != current.Id) { severalTgl.Checked = S.SeveralByDefault; selectMode = false; selected.Clear(); thumbSel = -1; Chairside.Greet(current); }
            onHome = false; LeaveSettings();
            try { S.NoteOpened(current.Id); S.SaveSoon(); homeDirty = true; } catch (Exception ex) { Log.Write("Recent patients", ex); }
            home.Visible = false; page.Visible = true;
            rbPatients.Active = true; rbInbox.Active = false; rbPatients.Invalidate(); rbInbox.Invalidate();
            ShowPatient();
        }

        void OpenInbox()
        {
            Activity.Use("inbox.open");
            current = null; inboxSelected = true; onHome = false; LeaveSettings(); selectMode = false; selected.Clear();
            activeSeries = null; modeIndex = 0; capSeg.SetQuiet(0);
            home.Visible = false; page.Visible = true;
            rbPatients.Active = false; rbInbox.Active = true; rbPatients.Invalidate(); rbInbox.Invalidate();
            ShowPatient();
        }

        void SelectPatient(Patient p) { OpenPatient(p); }
        void SelectInboxOrNone() { ShowHome(); }

        // ------------------------------------------------------------------ patients page
        void FillPatients()
        {
            if (!onHome || kpAway != null) { homeDirty = true; return; }
            try { FillPatientsNow(); }
            catch (Exception ex) when (KpTrouble(ex)) { homeDirty = true; }
        }

        // what the patients page shows now: the same list again (a sync, a new X-ray elsewhere) keeps its cards, scroll place and highlight
        readonly List<string> gridSigs = new List<string>(); string gridKey = ""; bool gridRows; int gridMax;

        void FillPatientsNow()
        {
            homeDirty = false;
            bool searching = search.Text.Trim() != "";
            var list = Store.Search(search.Text, sort == "count" ? "recent" : sort);
            var counts = Store.Counts();
            var last = Store.LastActivity();
            if (sort == "count" && !searching)
                list = list.Select((p, i) => new { p, i }).OrderByDescending(a => { int n; counts.TryGetValue(a.p.Id, out n); return n; }).ThenBy(a => a.i).Select(a => a.p).ToList();

            // filters (off while searching, so a patient is always found by name, code or phone)
            int hiddenEmpty = 0, hiddenOther = 0;
            if (!searching && (S.HideEmptyPatients || FiltersOn > 0))
            {
                DateTime today = DateTime.Today, since = S.PatientSeenDays > 0 ? today.AddDays(1 - S.PatientSeenDays) : DateTime.MinValue;
                var keep = new List<Patient>(list.Count);
                foreach (var p in list)
                {
                    int n; counts.TryGetValue(p.Id, out n);
                    bool pinned = S.IsPinned(p.Id);
                    DateTime made; bool addedToday = Store.TryDateTime(p.Created, out made) && made.Date == today;
                    if (S.PatientPinnedOnly && !pinned) { hiddenOther++; continue; }
                    if (S.HideEmptyPatients && n == 0 && !pinned && !addedToday) { hiddenEmpty++; continue; }
                    if (S.PatientSeenDays > 0)
                    {
                        string t; DateTime d;
                        if (!(last.TryGetValue(p.Id, out t) && Store.TryDateTime(t, out d) && d >= since) && !addedToday) { hiddenOther++; continue; }
                    }
                    keep.Add(p);
                }
                list = keep;
            }
            if (S.Pinned != null && S.Pinned.Count > 0)
            {
                var pins = S.Pinned;
                list = list.Where(p => pins.Contains(p.Id)).OrderBy(p => pins.IndexOf(p.Id)).Concat(list.Where(p => !pins.Contains(p.Id))).ToList();
            }
            var everyone = Store.Patients;
            FillRecent(searching, counts, everyone);
            FillSchedule(searching, everyone);
            UpdateGreeting();
            int total = everyone.Count;
            stPatients.Value = total.ToString("N0"); stPatients.Invalidate();
            stXrays.Value = counts.Where(kv => kv.Key != "").Sum(kv => kv.Value).ToString("N0"); stXrays.Invalidate();
            int inbox; counts.TryGetValue("", out inbox);
            rbInbox.Glyph = "\uE715"; rbInbox.Badge = inbox; tips.SetToolTip(rbInbox, inbox > 0 ? "Inbox – " + inbox + " X-rays not filed yet" : "Inbox");

            bool rows = S.PatientView == 1;
            if (viewSeg != null) viewSeg.SetQuiet(rows ? 1 : 0);
            if (listHeader != null) { listHeader.Visible = rows; listHeader.Sort = sort; listHeader.Invalidate(); }
            if (filterBtn != null)
            {
                int f = FiltersOn;
                filterBtn.Text = f > 0 ? "Filter · " + f : "Filter"; filterBtn.Selected = f > 0; filterBtn.AutoWidth(); filterBtn.Invalidate();
                if (layoutTools != null) layoutTools();
            }
            if (hideEmptyTgl != null && hideEmptyTgl.Checked != S.HideEmptyPatients) hideEmptyTgl.Checked = S.HideEmptyPatients;

            string key = search.Text.Trim() + "|" + sort + "|" + FiltersOn + "|" + S.PatientSeenDays + "|" + S.HideEmptyPatients + "|" + rows;
            bool sameKey = key == gridKey; gridKey = key;
            // cards are added a page at a time; Windows can't place controls lower than about 32,000 pixels, so there is an end to it
            int step = rows ? 400 : 240;
            int across = rows ? 1 : CardsAcross();
            int cap = Math.Max(step / 2, 30000 / (rows ? PatientCard.RowHeight + Theme.Z(4) : Theme.Z(164)) * across);
            if (!sameKey || gridMax < step) gridMax = step;
            int max = Math.Min(gridMax, cap);
            var sigs = new List<string>(Math.Min(max, list.Count));
            foreach (var p in list.Take(max))
            {
                int n; counts.TryGetValue(p.Id, out n); string t; last.TryGetValue(p.Id, out t);
                sigs.Add(string.Join("\u0001", p.Id, p.Name, p.Code, p.Phone1, p.Phone2, p.Gender, p.AgeText, n.ToString(), t, S.IsPinned(p.Id) ? "1" : ""));
            }
            var old = Cards();
            int kept = old.Count > 0 && gridRows == rows && old.Count == gridSigs.Count && sigs.Count >= old.Count && gridSigs.SequenceEqual(sigs.Take(old.Count)) ? old.Count : 0;
            string selId = sameKey && homeSel >= 0 && homeSel < old.Count ? old[homeSel].P.Id : null;
            int scroll = sameKey ? -grid.AutoScrollPosition.Y : 0;
            gridSigs.Clear(); gridSigs.AddRange(sigs); gridRows = rows;
            if (selId == null || kept == 0) { if (homeSel >= 0 && homeSel < old.Count) old[homeSel].Kb = false; homeSel = -1; }
            grid.SuspendLayout();
            foreach (var c in grid.Controls.Cast<Control>().Where(c => kept == 0 || !(c is PatientCard)).ToList()) { grid.Controls.Remove(c); c.Dispose(); }
            for (int i = 0; i < kept; i++) { old[i].P = list[i]; old[i].Invalidate(); }
            foreach (var p in list.Take(max).Skip(kept))
            {
                int n; counts.TryGetValue(p.Id, out n);
                string t; last.TryGetValue(p.Id, out t);
                var card = new PatientCard(p, n, t, rows) { Pinned = S.IsPinned(p.Id) };
                card.MouseUp += (s, e) =>
                {
                    var pc = (PatientCard)s;
                    if (e.Button == MouseButtons.Right || (e.Button == MouseButtons.Left && pc.MoreBounds.Contains(e.Location))) ShowCardMenu(pc, e.Location);
                    else if (e.Button == MouseButtons.Left) OpenPatient(pc.P);
                };
                Preview.Watch(card, () => card.P);
                grid.Controls.Add(card);
            }
            if (list.Count == 0) grid.Controls.Add(EmptyCard(searching, total, hiddenEmpty + hiddenOther));
            else if (list.Count > max && max < cap)
            {
                var more = Theme.Btn("Show more  ·  " + (list.Count - max).ToString("N0") + " left", (s, e) => BeginInvoke((Action)(() => { gridMax += step; search.Focus(); FillPatients(); })));
                more.Glyph = "\uE70D"; more.Height = Theme.Z(44); more.AutoWidth(); more.TabStop = false; more.Margin = new Padding(0, Theme.Z(8), 0, Theme.Z(16));
                grid.Controls.Add(more);
            }
            if (!rows) SizeRows();
            grid.ResumeLayout();
            if (rows) { SizeRows(); grid.PerformLayout(); SizeRows(); }
            if (kept == 0 || !sameKey) try { grid.AutoScrollPosition = new Point(0, scroll); } catch { }
            if (selId != null && kept == 0)
            {
                var now = Cards(); int at = now.FindIndex(c => c.P.Id == selId);
                if (at >= 0) { homeSel = at; now[at].Kb = true; now[at].Invalidate(); }
            }

            string hiddenText = hiddenEmpty + hiddenOther == 0 ? "" :
                (hiddenEmpty > 0 && hiddenOther == 0 ? hiddenEmpty + " with no X-rays hidden" : (hiddenEmpty + hiddenOther) + " hidden by the filter") + " · search finds them";
            string shown = list.Count.ToString("N0") + (list.Count == 1 ? " patient" : " patients");
            if (list.Count == 0)
                gridNote.Text = searching ? "No patient matches \"" + search.Text.Trim() + "\"." : total == 0 ? "No patients yet. Add one with New patient." : "No patients shown · " + hiddenText;
            else if (list.Count > max) gridNote.Text = "Showing " + max + " of " + list.Count.ToString("N0") + (max < cap ? "   ·   Show more is at the end of the list, or type to search" : "   ·   type to search for the rest");
            else if (inbox > 0) gridNote.Text = shown + (hiddenText != "" ? " (" + hiddenText + ")" : "") + "   ·   " + inbox + (inbox == 1 ? " X-ray" : " X-rays") + " waiting in the Inbox";
            else gridNote.Text = shown + (hiddenText != "" ? " (" + hiddenText + ")" : searching ? "" : "   ·   type to search, arrow keys to move, Enter to open, right-click for options");
            gridNote.ForeColor = inbox > 0 && list.Count > 0 && list.Count <= max ? Theme.Orange : Theme.Dim;
        }

        /// <summary>Shown instead of an empty page: why nothing is here and the one button that helps.</summary>
        Control EmptyCard(bool searching, int total, int hidden)
        {
            string q = search.Text.Trim();
            string title = searching ? "No patient matches \u201c" + (q.Length > 40 ? q.Substring(0, 40) + "…" : q) + "\u201d" : total == 0 ? "No patients yet" : "No patients to show";
            string sub = searching ? "Check the spelling, or try part of the name, the code or the phone number. Removed patients are in the Recycle bin."
                       : total == 0 ? "Add your first patient, then take an X-ray: it goes into their file by itself."
                       : hidden + (hidden == 1 ? " patient is" : " patients are") + " hidden by the filter.";
            var card = new Card { Size = new Size(Theme.Z(560), Theme.Z(190)), Margin = new Padding(0, Theme.Z(16), 0, 0) };
            var t = L(title, Theme.F("Segoe UI Semibold", 14f), Theme.Text); t.AutoSize = false; t.AutoEllipsis = true; t.SetBounds(Theme.Z(26), Theme.Z(24), Theme.Z(508), Theme.Z(32));
            var d = L(sub, Theme.UiFont, Theme.Dim); d.AutoSize = false; d.SetBounds(Theme.Z(26), Theme.Z(60), Theme.Z(508), Theme.Z(48));
            Pill b;
            if (!searching && total > 0) { b = Theme.Btn("Show every patient", (s, e) => BeginInvoke((Action)(() => { S.PatientSeenDays = 0; S.PatientPinnedOnly = false; S.HideEmptyPatients = false; S.Save(); FillPatients(); })), 0, true); b.Glyph = "\uE71C"; }
            else { b = Theme.Btn(searching ? "Add as a new patient" : "New patient", (s, e) => BeginInvoke((Action)NewPatient), 0, true); b.Glyph = "\uE710"; }
            b.Height = Theme.Z(42); b.AutoWidth(); b.TabStop = false; b.Location = new Point(Theme.Z(24), Theme.Z(122));
            card.Controls.Add(t); card.Controls.Add(d); card.Controls.Add(b);
            return card;
        }

        // ------------------------------------------------------------------ warnings the doctor must see (2.96)
        // One orange line at the top of every page: changes not on the disk yet, KP Dental's data out of reach, a disk nearly full.
        Panel warnBar; Label warnLabel;
        string kpAway, diskLow; DateTime kpAwayAt; bool kpChecking, healthBusy; int kpMisses, healthTicks;

        Panel BuildWarnBar()
        {
            warnBar = new Panel { Dock = DockStyle.Top, Height = 50, Visible = false, BackColor = Theme.Back, Padding = new Padding(0, 0, 0, 8) };
            var card = new Card { Dock = DockStyle.Fill, Radius = 14, Padding = new Padding(16, 4, 6, 4), Fill = Theme.Mix(Theme.Panel, Theme.Orange, 0.22) };
            warnLabel = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, Font = Theme.Bold, ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft };
            var again = Theme.Btn("Try again", (s, e) =>
            {
                if (Store.SaveError == null && kpAway == null && diskLow == null && ClinicEdits.Question == null && UsbBackup.Late(S, DateTime.Now) != null)
                {
                    warnLabel.Text = "Backing up…";
                    UsbBackup.RunNow().ContinueWith(t => OnUi(() => { ShowWarnings(); Balloon(t.IsFaulted ? "The backup failed." : t.Result); }));
                    return;
                }
                kpAwayAt = DateTime.MinValue; CheckHealth(true);
            }); again.Dock = DockStyle.Right;
            // "See Settings → Backup": a click goes there
            warnLabel.Click += (s, e) => { if (warnLabel.Text == ClinicEdits.Question) { ClinicEdits.AskAll(this); ShowWarnings(); } else if (warnLabel.Text.Contains("Settings → Backup")) { OpenSettings(); setPage.ShowTopic("Backup & cloud"); } };
            card.Controls.Add(warnLabel); card.Controls.Add(again);
            warnBar.Controls.Add(card);
            ShowWarnings();
            return warnBar;
        }

        void ShowWarnings()
        {
            if (warnBar == null) return;
            string save = Store.SaveError;
            string msg = save != null ? "Not on the disk yet: " + save.Trim().TrimEnd('.') + ". Everything is kept in memory and tried again every 30 seconds. Please don't close the app or turn off the PC."
                       : kpAway ?? diskLow ?? ClinicEdits.Question ?? UsbBackup.Late(S, DateTime.Now);
            if (msg != null && warnLabel.Text != msg) { warnLabel.Text = msg; tips.SetToolTip(warnLabel, msg); warnLabel.Cursor = msg.Contains("Settings → Backup") || msg.Contains("Click here") ? Cursors.Hand : Cursors.Default; }
            warnBar.Visible = msg != null;
        }

        /// <summary>True when the error came from KP's database (clinic server off, file locked): said in the bar instead of an error box.</summary>
        bool KpTrouble(Exception ex)
        {
            if (!(Store.Lib is KpLibrary) || !(ex is Microsoft.Data.Sqlite.SqliteException || ex is IOException || ex is UnauthorizedAccessException)) return false;
            Log.Write("KP Dental's data can't be read now", ex);
            SetKpAway();
            return true;
        }

        void SetKpAway()
        {
            kpAwayAt = DateTime.Now;
            if (kpAway == null) Log.Write("KP Dental's data is out of reach: " + ClinicServer.XrayRoot(S));
            kpAway = "KP Dental's patients can't be reached now. Is the clinic server PC on? The list comes back by itself; new X-rays from the sensor are kept.";
            ShowWarnings();
        }

        /// <summary>Is KP's database there, and did it change? Asked on a helper thread: on a dead network this can take half a minute.</summary>
        void CheckKp()
        {
            var kl = Store.Lib as KpLibrary;
            if (kl == null) { if (kpAway != null) { kpAway = null; ShowWarnings(); } return; }
            if (kpChecking) return;
            kpChecking = true;
            Task.Run(() => { bool there = kl.Reachable(); return new[] { there, there && kl.ChangedOnDisk() }; }).ContinueWith(t => OnUi(() =>
            {
                kpChecking = false;
                if (t.IsFaulted || !ReferenceEquals(Store.Lib, kl)) return;
                if (!t.Result[0]) { if (++kpMisses >= 2) SetKpAway(); return; }
                kpMisses = 0;
                bool back = kpAway != null && (DateTime.Now - kpAwayAt).TotalSeconds >= 15;
                if (back) { kpAway = null; Log.Write("KP Dental's data is back"); ShowWarnings(); }
                if (kpAway == null && (back || t.Result[1])) QueueRefresh();
                if (t.Result[1]) ClinicSync.PatientChanged();       // edited in KP Dental itself: sent only if a patient's details really changed
            }));
        }

        /// <summary>Every 30 seconds: failed saves are tried again; every 5 minutes: is there room on the disks?</summary>
        void CheckHealth(bool now)
        {
            if (healthBusy) return;
            healthBusy = true;
            bool disks = now || healthTicks++ % 10 == 0;
            Task.Run(() =>
            {
                if (Store.SaveError != null && Store.RetrySaves()) Log.Write("Saved after all: everything is on the disk again");
                return disks ? new[] { Store.DataDir, S.KpDataDir, Settings.Dir }.Select(LowDisk).FirstOrDefault(m => m != null) : diskLow;
            }).ContinueWith(t => OnUi(() => { healthBusy = false; if (!t.IsFaulted) diskLow = t.Result; ShowWarnings(); }));
            if (now) CheckKp();
        }

        static string LowDisk(string dir)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir) || dir.StartsWith(@"\\")) return null;
                var d = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir)));
                return d.IsReady && d.AvailableFreeSpace < 2L << 30 ? "Only " + DataMove.Gb(d.AvailableFreeSpace) + " left on drive " + d.Name.TrimEnd('\\') + " (free some space soon, or new X-rays may stop saving)." : null;
            }
            catch { return null; }
        }

        /// <summary>The "Recently opened" row: patients opened lately on this PC, newest first (removed ones left out).</summary>
        void FillRecent(bool searching, Dictionary<string, int> counts, List<Patient> everyone)
        {
            if (recentRow == null) return;
            recentRow.SuspendLayout();
            foreach (Control c in recentRow.Controls.Cast<Control>().ToList()) c.Dispose();
            recentRow.Controls.Clear();
            int n = 0;
            var recent = searching ? null : S.Recent();
            var byId = new Dictionary<string, Patient>();
            if (recent != null && recent.Count > 0) foreach (var p in everyone) if (p.Id != null) byId[p.Id] = p;   // one read of the list (KP mode reads its database each time)
            if (recent != null)
                foreach (var r in recent)
                {
                    Patient p;
                    if (!byId.TryGetValue(r.Key, out p) || p.Removed) continue;
                    var chip = new RecentChip(p, r.Value);
                    int x; counts.TryGetValue(p.Id, out x);
                    tips.SetToolTip(chip, p.Name + (string.IsNullOrEmpty(p.Code) ? "" : "  ·  #" + p.Code) + "\n" + x + (x == 1 ? " X-ray" : " X-rays") + "  ·  opened " + RecentChip.Opened(r.Value) + "\nClick to open, right-click for options");
                    chip.MouseUp += (s, e) =>
                    {
                        var rc = (RecentChip)s;
                        if (e.Button == MouseButtons.Left) OpenPatient(rc.P);
                        else if (e.Button == MouseButtons.Right) RecentMenu(rc.P).Show(rc, e.Location);
                    };
                    Preview.Watch(chip, () => chip.P);
                    recentRow.Controls.Add(chip);
                    if (++n >= 10) break;
                }
            if (n > 0)
            {
                var title = new Label { Text = "Recently opened", AutoSize = true, Font = Theme.Bold, ForeColor = Theme.Dim, BackColor = Theme.Back, Location = new Point(2, Theme.Z(2)), Tag = "title" };
                var clear = new LinkLabel { Text = "Clear", AutoSize = true, Font = Theme.Small, LinkColor = Theme.Dim, ActiveLinkColor = Theme.Accent, BackColor = Theme.Back, Tag = "clear" };
                clear.LinkClicked += (s, e) => { S.ForgetOpened(null); FillPatients(); };
                tips.SetToolTip(clear, "Empty the Recently opened row on this PC (no patient is removed)");
                recentRow.Controls.Add(title); recentRow.Controls.Add(clear);
            }
            recentRow.Visible = n > 0;
            recentRow.ResumeLayout();
            LayoutRecent();
        }

        /// <summary>Chips in one line under the title; ones that don't fit wait until the window is wider.</summary>
        void LayoutRecent()
        {
            if (recentRow == null || recentRow.Controls.Count == 0) return;
            var clear = recentRow.Controls.OfType<LinkLabel>().FirstOrDefault();
            if (clear != null) clear.Location = new Point(recentRow.Width - clear.Width - 4, Theme.Z(4));
            int x = 0, y = Theme.Z(26);
            foreach (var chip in recentRow.Controls.OfType<RecentChip>())
            {
                chip.Location = new Point(x, y);
                chip.Visible = x + chip.Width <= recentRow.Width || x == 0;
                x += chip.Width + Theme.Z(10);
            }
        }

        /// <summary>The "On the schedule today" row: today's bookings in the clinic app's schedule (from the last sync), in time order,
        /// with done and no-show ones last. When today has none, tomorrow's. Hidden while searching, or when this PC isn't linked.</summary>
        void FillSchedule(bool searching, List<Patient> everyone)
        {
            if (scheduleRow == null) return;
            scheduleShown = ClinicSync.ScheduleVersion; scheduleDay = DateTime.Today;
            scheduleRow.SuspendLayout();
            foreach (Control c in scheduleRow.Controls.Cast<Control>().ToList()) c.Dispose();
            scheduleRow.Controls.Clear();
            var day = DateTime.Today;
            var list = searching ? new List<ClinicSync.Booking>() : ClinicSync.Schedule(day);
            bool tomorrow = false;
            if (!searching && list.Count == 0) { list = ClinicSync.Schedule(day.AddDays(1)); tomorrow = list.Count > 0; }
            list = list.Where(b => !b.Done && !b.NoShow).Concat(list.Where(b => b.Done || b.NoShow)).ToList();
            foreach (var b in list)
            {
                var p = ClinicSync.Match(b, everyone);
                var chip = new ScheduleChip(b, p);
                tips.SetToolTip(chip, chip.TimeText + "  ·  " + b.Name + (b.Phone != "" ? "  ·  " + ClinicSync.PhoneForHere(b.Phone) : "") + (b.Op != "" ? "\n" + b.Op : "") +
                    (p == null ? "\nNot on this PC yet: click to add as a new patient" : "\nClick to open, right-click for options"));
                chip.MouseUp += (s, e) =>
                {
                    var sc = (ScheduleChip)s;
                    if (e.Button == MouseButtons.Left) OpenBooking(sc.B, sc.P);
                    else if (e.Button == MouseButtons.Right) ScheduleMenu(sc.B, sc.P).Show(sc, e.Location);
                };
                Preview.Watch(chip, () => chip.P);
                scheduleRow.Controls.Add(chip);
            }
            if (list.Count > 0)
            {
                int left = list.Count(b => !b.Done && !b.NoShow);
                var title = new Label { Text = (tomorrow ? "On the schedule tomorrow" : "On the schedule today") + "  ·  " + left + (left == list.Count ? "" : " of " + list.Count) + " to come", AutoSize = true, Font = Theme.Bold, ForeColor = Theme.Dim, BackColor = Theme.Back, Location = new Point(2, Theme.Z(2)), Tag = "title" };
                if (left == list.Count) title.Text = (tomorrow ? "On the schedule tomorrow" : "On the schedule today") + "  ·  " + list.Count;
                var more = new LinkLabel { Text = "", AutoSize = true, Font = Theme.Small, LinkColor = Theme.Accent, ActiveLinkColor = Theme.Accent, BackColor = Theme.Back, Visible = false, Tag = "more" };
                more.LinkClicked += (s, e) => MoreBookings(more);
                tips.SetToolTip(more, "The rest of the schedule");
                scheduleRow.Controls.Add(title); scheduleRow.Controls.Add(more);
            }
            scheduleRow.Visible = list.Count > 0;
            scheduleRow.ResumeLayout();
            LayoutSchedule();
        }

        /// <summary>Chips in one line under the title; the ones that don't fit are under "+N more".</summary>
        void LayoutSchedule()
        {
            if (scheduleRow == null || scheduleRow.Controls.Count == 0) return;
            var more = scheduleRow.Controls.OfType<LinkLabel>().FirstOrDefault();
            int x = 0, y = Theme.Z(26), hidden = 0;
            foreach (var chip in scheduleRow.Controls.OfType<ScheduleChip>())
            {
                chip.Location = new Point(x, y);
                chip.Visible = x + chip.Width <= scheduleRow.Width || x == 0;
                if (!chip.Visible) hidden++;
                x += chip.Width + Theme.Z(10);
            }
            if (more != null)
            {
                more.Text = "+" + hidden + " more";
                more.Visible = hidden > 0;
                more.Location = new Point(scheduleRow.Width - more.Width - 4, Theme.Z(4));
            }
        }

        void MoreBookings(Control at)
        {
            var m = new ContextMenuStrip();
            foreach (var chip in scheduleRow.Controls.OfType<ScheduleChip>().Where(c => !c.Visible))
            {
                var b = chip.B; var p = chip.P;
                m.Items.Add(chip.TimeText + "   " + (p != null ? p.Name : b.Name) + (chip.Line2 != "" ? "   ·   " + chip.Line2 : ""), null, (s, e) => OpenBooking(b, p));
            }
            if (m.Items.Count > 0) m.Show(at, new Point(0, at.Height));
        }

        /// <summary>Opens the booked patient, or (not on this PC yet) New patient with the name and phone from the schedule.</summary>
        void OpenBooking(ClinicSync.Booking b, Patient p)
        {
            Activity.Use("schedule.open_booking");
            if (p != null) { var now = Store.GetPatient(p.Id); if (now != null && !now.Removed) { OpenPatient(now); return; } }
            p = ClinicSync.Match(b, Store.Patients);                 // added since the row was filled
            if (p != null) { OpenPatient(p); return; }
            using (var f = new PatientCardForm(null, b.Name, ClinicSync.PhoneForHere(b.Phone)))
            {
                if (f.ShowDialog(this) != DialogResult.OK) { FillPatients(); return; }
                var np = f.Chosen ?? f.P;
                if (f.Teeth != "" && np != null) Session.Working(np.Id, f.Teeth);
                OpenPatient(np);
                if (f.Booked) Balloon("سيُضاف الموعد إلى جدول العيادة مع المزامنة القادمة.");
            }
        }

        ContextMenuStrip ScheduleMenu(ClinicSync.Booking b, Patient p)
        {
            var m = new ContextMenuStrip();
            m.Items.Add(p != null ? "Open " + p.Name : "Add " + b.Name + " as a new patient", null, (s, e) => OpenBooking(b, p));
            if (p == null) m.Items.Add("Search for " + b.Name, null, (s, e) => { search.Text = b.Name; search.Focus(); });
            if (b.Day == DateTime.Today) { m.Items.Add(new ToolStripSeparator()); StatusItems(m.Items, p, b); m.Items.Add(new ToolStripSeparator()); }
            m.Items.Add("Refresh the schedule", null, (s, e) => SyncPatientsNow());
            return m;
        }

        /// <summary>The clinic app's statuses for a booking of today (only = that one, null = all of this patient's), the current one ticked.</summary>
        void StatusItems(ToolStripItemCollection items, Patient p, ClinicSync.Booking only)
        {
            var list = only != null ? new List<ClinicSync.Booking> { only } : ClinicSync.TodayOf(p);
            if (list.Count == 0)
            {
                items.Add("Not on today's schedule").Enabled = false;
                items.Add("Add to schedule…", null, (s, e) => AddToSchedule(p));
                return;
            }
            foreach (var b in list)
            {
                if (b != list[0]) items.Add(new ToolStripSeparator());
                string t = (b.Time.HasValue ? DateTime.Today.Add(b.Time.Value).ToString(Settings.TimeFormat) : "Today") + (b.Op != "" ? "  ·  " + b.Op : "") + (b.FinText != "" ? "  ·  " + b.FinText : "");
                items.Add(t.Replace("&", "&&")).Enabled = false;
                foreach (var st in PatientCardForm.StatusEn)
                { string v = st; items.Add(new ToolStripMenuItem(v, null, (s, e) => SetCaseStatus(b, p, v)) { Checked = b.Status == v }); }
            }
        }

        void SetCaseStatus(ClinicSync.Booking b, Patient p, string status)
        {
            Activity.Use("schedule.status");
            bool done = status == "Done", again = false;
            if (!done && status == b.Status) return;
            if (done && b.FinText != "")
            {
                again = MessageBox.Show(this, "Already recorded: " + b.FinText + ".\nReplace it with the time now?", "Case status", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                if (!again && b.Done) return;
            }
            ClinicSync.SetStatus(b, p, status, again);
            if (casePill != null) casePill.Invalidate();
            var now = done && p != null ? ClinicSync.TodayOf(p).FirstOrDefault(x => x.Id == b.Id) : null;
            Balloon((p != null ? p.Name : b.Name) + ": " + status + (now != null && now.FinText != "" ? ", " + now.FinText : "") + ". Sent to the clinic app.");
        }

        ContextMenuStrip RecentMenu(Patient p)
        {
            var m = new ContextMenuStrip();
            m.Items.Add("Open", null, (s, e) => OpenPatient(p));
            m.Items.Add("Remove from Recently opened", null, (s, e) => { S.ForgetOpened(p.Id); FillPatients(); });
            m.Items.Add("Clear Recently opened", null, (s, e) => { S.ForgetOpened(null); FillPatients(); });
            return m;
        }

        void UpdateGreeting()
        {
            if (greet == null) return;
            int h = DateTime.Now.Hour;
            string part = h < 5 ? "Good evening" : h < 12 ? "Good morning" : h < 17 ? "Good afternoon" : "Good evening";
            greet.Text = part + ", " + S.DoctorName;
            string clinic = string.IsNullOrWhiteSpace(S.ClinicName) ? "Elhattab Dental Clinic" : S.ClinicName.Trim();
            greetSub.Text = DateTime.Now.ToString("dddd, d MMMM yyyy") + "  ·  " + clinic;
        }

        /// <summary>"Change picture": twelve faces to choose from, or back to the one the app picks.</summary>
        ToolStripMenuItem PictureMenu(Patient p)
        {
            var m = new ToolStripMenuItem("Change picture");
            string own = AvatarChoice.Of(p.Id); char age = Avatar.AgeBand(p); int size = LogicalToDeviceUnits(36);
            Action<string> set = v => { AvatarChoice.Set(p.Id, v); FillPatients(); foreach (var c in Cards()) c.Invalidate(); };
            m.DropDownItems.Add("Pick by itself", null, (s, e) => set("")).Font = new Font(cardMenu.Font, own == "" ? FontStyle.Bold : FontStyle.Regular);
            foreach (var sex in new[] { "m", "f" })
                for (int i = 0; i < 6; i++)
                {
                    string v = sex + i;
                    var it = new ToolStripMenuItem((sex == "m" ? "Man " : "Woman ") + (i + 1), Avatar.Sample(v, age, size), (s, e) => set(v)) { ImageScaling = ToolStripItemImageScaling.None };
                    if (v == own) it.Font = new Font(cardMenu.Font, FontStyle.Bold);
                    m.DropDownItems.Add(it);
                }
            return m;
        }

        /// <summary>The number as WhatsApp wants it (Egyptian mobiles get 20 in front), "" when it isn't a mobile number.</summary>
        public static string WhatsAppNumber(string phone)
        {
            var d = new string((phone ?? "").Select(c => c >= '٠' && c <= '٩' ? (char)(c - '٠' + '0') : c).Where(c => c >= '0' && c <= '9').ToArray());
            if (d.StartsWith("00")) d = d.Substring(2);
            if (d.Length == 11 && d.StartsWith("01")) return "2" + d;
            if (d.Length == 10 && d.StartsWith("1")) return "20" + d;
            return d.Length >= 11 && d.Length <= 15 && !d.StartsWith("0") ? d : "";
        }

        /// <summary>The patient's first number that is a mobile, "" when there is none.</summary>
        public static string WhatsAppNumber(Patient p)
        {
            if (p == null) return "";
            string n = WhatsAppNumber(p.Phone1); return n != "" ? n : WhatsAppNumber(p.Phone2);
        }

        /// <summary>Opens the chat in the WhatsApp program when it is on this PC, so no browser opens; else in the browser.</summary>
        public static bool OpenWhatsApp(string number)
        {
            try
            {
                bool app; using (var k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey("whatsapp")) app = k != null;
                System.Diagnostics.Process.Start(app ? "whatsapp://send?phone=" + number : "https://wa.me/" + number);
                Activity.Use(app ? "whatsapp.app" : "whatsapp.browser");
                return true;
            }
            catch (Exception ex) { Log.Write("WhatsApp", ex); return false; }
        }

        void ShowCardMenu(PatientCard card, Point at)
        {
            cardMenu.Items.Clear();
            var p = card.P;
            cardMenu.Items.Add("Open   (Enter)", null, (s, e) => OpenPatient(p));
            bool pinned = S.IsPinned(p.Id);
            cardMenu.Items.Add((pinned ? "Unpin" : "Pin to the top") + "   (P)", null, (s, e) => { S.Pin(p.Id, !pinned); FillPatients(); });
            cardMenu.Items.Add("Edit details…   (F2)", null, (s, e) => { using (var f = new PatientCardForm(Store.GetPatient(p.Id) ?? p)) if (f.ShowDialog(this) == DialogResult.OK) FillPatients(); });
            cardMenu.Items.Add("Notes…", null, (s, e) => { OpenPatient(p); EditNotes(); });
            if (ClinicSync.Linked) cardMenu.Items.Add("Add to schedule…", null, (s, e) => AddToSchedule(p));
            if (S.ClinicPage) cardMenu.Items.Add("Open in the clinic app", null, (s, e) => OpenWeb(p));
            cardMenu.Items.Add("Import X-ray files…", null, (s, e) => { OpenPatient(p); ImportFiles(); });
            cardMenu.Items.Add(PictureMenu(p));
            string phone = !string.IsNullOrWhiteSpace(p.Phone1) ? p.Phone1.Trim() : (p.Phone2 ?? "").Trim();
            if (phone != "") cardMenu.Items.Add("Copy phone number   " + phone, null, (s, e) => { try { Clipboard.SetText(phone); } catch { } });
            string wa = WhatsAppNumber(p);
            if (wa != "") cardMenu.Items.Add("Open WhatsApp chat", null, (s, e) => OpenWhatsApp(wa));
            cardMenu.Items.Add(new ToolStripSeparator());
            cardMenu.Items.Add("Start the case timer", null, (s, e) => { Cases.Start(p, false); OpenPatient(p); });
            if (Chairside.IsOpen) cardMenu.Items.Add("Greet on the Chairside screen", null, (s, e) => Chairside.Greet(p));
            string cs = ClinicSync.StatusOf(p.Id);
            if (ClinicSync.Linked && cs != "s" && cs != "m") cardMenu.Items.Add("Add to the clinic app", null, (s, e) => { ClinicSync.AddToClinic(p.Id); Balloon(p.Name + " goes to the clinic app with the next sync."); });
            cardMenu.Items.Add("Full-mouth chart…", null, (s, e) => { OpenPatient(p); OpenChart(); });
            cardMenu.Items.Add("Merge with another patient…", null, (s, e) => MergePatient(p));
            cardMenu.Items.Add("Find duplicate patients…", null, (s, e) => ShowDuplicates());
            foreach (var m in Merges.Into(p.Id).Take(3))
            { var rec = m; cardMenu.Items.Add("Undo merge with " + rec.FromName, null, (s, e) => UndoMerge(rec)); }
            cardMenu.Items.Add(new ToolStripSeparator());
            cardMenu.Items.Add("Delete patient…   (Delete)", null, (s, e) => RemovePatient(p));
            cardMenu.Items.Add("Recycle bin…", null, (s, e) => ShowRemovedPatients());
            cardMenu.Show(card, at);
        }

        /// <summary>One patient entered twice: everything of this one moves onto the one chosen, which is kept.</summary>
        void MergePatient(Patient p)
        {
            Activity.Use("patient.merge");
            Patient keep;
            using (var f = new PatientPicker("Merge " + p.Name + " into…"))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Chosen == null) return;
                keep = f.Chosen;
            }
            if (keep.Id == p.Id) { MessageBox.Show(this, "Choose the other copy of this patient.", "Merge"); return; }
            int n = Store.ImagesOf(p.Id, true).Count, k = Store.ImagesOf(keep.Id, true).Count;
            if (MessageBox.Show(this, "Merge \"" + p.Name + "\" (" + n + " X-rays) into \"" + keep.Name + "\" (" + k + " X-rays)?\n\n" +
                "The X-rays move to " + keep.Name + ", no detail is lost, and " + p.Name + " goes to the recycle bin. " +
                "Right-click " + keep.Name + " → Undo merge puts it all back." + (ClinicSync.Linked ? "\n\nThe clinic app keeps both, and neither is removed there." : ""),
                "Merge patients", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Dictionary<string, string> choose;
            if (MergeAsk.For(this, keep, new[] { p }, false, out choose) != DialogResult.OK) return;
            try
            {
                Merges.Rec rec;
                int left = Merges.Merge(p.Id, keep.Id, out rec, choose);
                keep = Store.GetPatient(keep.Id) ?? keep;
                if (current != null && current.Id == p.Id) current = Store.GetPatient(keep.Id);
                FillPatients();
                if (left > 0) MessageBox.Show(this, left + " X-ray(s) could not be moved (files KP Dental keeps in " + p.Name + "'s folder), so " + p.Name + " stays on the list.", "Merge");
                else Balloon(p.Name + " merged into " + keep.Name + ".");
            }
            catch (Exception ex) { Log.Write("Merge failed", ex); MessageBox.Show(this, "The merge didn't finish: " + ex.Message, "Merge"); }
        }

        void UndoMerge(Merges.Rec rec)
        {
            Activity.Use("patient.unmerge");
            if (MessageBox.Show(this, "Put " + rec.FromName + " back as a separate patient with their X-rays?", "Undo merge", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            try { Merges.Undo(rec); FillPatients(); Balloon(rec.FromName + " is back as a separate patient."); }
            catch (Exception ex) { Log.Write("Undo merge failed", ex); MessageBox.Show(this, "Undo didn't finish: " + ex.Message, "Undo merge"); }
        }

        void TogglePin()
        {
            Activity.Use("patient.pin");
            if (current == null) return;
            S.Pin(current.Id, !S.IsPinned(current.Id));
            UpdatePinBtn(); homeDirty = true;
        }

        void UpdatePinBtn()
        {
            if (pinBtn == null) return;
            bool on = current != null && S.IsPinned(current.Id);
            pinBtn.Glyph = on ? "\uE840" : "\uE718"; pinBtn.Selected = on; pinBtn.Invalidate();
            if (layoutHead != null) layoutHead();
        }

        void NewPatient()
        {
            Activity.Use("patient.new");
            // search first, so the same patient isn't added twice
            string typed = search != null ? search.Text.Trim() : "";
            using (var f = new PatientCardForm(null, typed))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                search.Text = "";
                var np = f.Chosen ?? f.P;
                if (f.Teeth != "" && np != null) Session.Working(np.Id, f.Teeth);   // labels the first X-rays of the visit
                OpenPatient(np);
                if (f.Booked) Balloon("سيُضاف الموعد إلى جدول العيادة مع المزامنة القادمة.");
            }
        }

        /// <summary>Puts a patient who is already here on the clinic schedule, without opening the clinic app. Someone who is only on this PC is added there first (ClinicSync.Book).</summary>
        void AddToSchedule(Patient p)
        {
            p = p == null ? null : Store.GetPatient(p.Id);
            if (p == null || !ClinicSync.Linked) return;
            Activity.Use("patient.schedule");
            using (var f = new PatientCardForm(p, null, null, true))
                if (f.ShowDialog(this) == DialogResult.OK && f.Booked) Balloon("سيُضاف الموعد إلى جدول العيادة مع المزامنة القادمة.");
        }

        void EditPatient()
        {
            Activity.Use("patient.edit");
            if (current == null) return;
            using (var f = new PatientCardForm(Store.GetPatient(current.Id)))
                if (f.ShowDialog(this) == DialogResult.OK) { current = f.P; ShowPatient(); }
        }

        // ------------------------------------------------------------------ patient page
        void ShowPatient()
        {
            bool inbox = inboxSelected;
            ShowReadyFor();
            details.Visible = take.Visible = !inbox && current != null;
            inboxCard.Visible = inbox;
            editBtn.Visible = notesBtn.Visible = pinBtn.Visible = !inbox && current != null;
            photoStrip.Visible = chartBtn.Visible = !inbox && current != null;
            if (photoStrip.Visible) photoStrip.ShowFor(current.Id);
            chartBtn.Parent.PerformLayout();
            if (chartForm != null && !chartForm.IsDisposed) { if (inbox || current == null) chartForm.Close(); else chartForm.ShowFor(current); }
            if (inbox)
            {
                codeChip.Text = "INBOX"; codeChip.AutoWidth(); codeChip.Visible = true; headFace.Visible = false;
                lName.Text = "X-rays not filed to a patient";
                xTitle.Text = "X-rays";
            }
            else if (current != null)
            {
                var p = current;
                codeChip.Visible = false;          // the patient code isn't shown
                headFace.Patient = p; headFace.Visible = true; headFace.Invalidate();
                lName.Text = p.Name;
                var bits = new List<string>();
                if (p.AgeText != "") bits.Add(p.AgeText + " years");
                string sx = Genders.Of(p); if (sx != "") bits.Add(sx);
                if (p.Phone1 != "") bits.Add(p.Phone1);
                if (p.Phone2 != "") bits.Add(p.Phone2);
                if (p.Email != "") bits.Add(p.Email);
                if (p.Address != "") bits.Add(p.Address);
                string cs = ClinicSync.StatusOf(p.Id);
                if (cs == "s") bits.Add("✓ In the clinic app"); else if (cs == "m") bits.Add("? Maybe in the clinic app (check it there)"); else if (cs != null) bits.Add("Not in the clinic app");
                dInfo.Text = bits.Count > 0 ? string.Join("  •  ", bits) : "No details added";
                dInfo.ForeColor = bits.Count > 0 ? Theme.Text : Theme.Dim;
                string n = (p.Notes ?? "").Replace("\r", " ").Replace("\n", "  ");
                string h = (p.MedicalHistory ?? "").Replace("\r", " ").Replace("\n", "  ");
                bool none = h == "" && n == "";
                dNotes.Text = none ? "No notes yet. Click to add one." : (h != "" ? "⚕ " + h + "\n" : "") + (n != "" ? "✎ " + n : "");
                dNotes.ForeColor = none ? Theme.Dim : Theme.Orange;
                capSeg.SetQuiet(modeIndex >= 2 ? 1 : 0);
            }
            UpdatePinBtn();
            SetModeUi();
            ShowSeries();
            ShowThumbs();
            UpdateToothButton();
        }

        List<XImage> CurrentImages()
        {
            if (inboxSelected) return Store.ImagesOf("");
            if (current == null) return new List<XImage>();
            var all = Store.ImagesOf(current.Id, showRemoved);
            return showRemoved ? all.Where(x => !x.Hidden || !RecycleBin.IsGone(x.Id)).ToList() : all;
        }

        static readonly Size[] ThumbSizes = { new Size(150, 196), new Size(196, 252), new Size(270, 344) };

        void ShowThumbs()
        {
            if (thumbs == null) return;
            var list = CurrentImages();
            int scroll = thumbs.VerticalScroll.Value;
            thumbs.SuspendLayout();
            foreach (Control c in thumbs.Controls.Cast<Control>().ToList()) c.Dispose();
            thumbs.Controls.Clear();
            if (current != null && !inboxSelected)
            {
                dCount.Text = list.Count(x => !x.Hidden).ToString();
                var dates = list.Where(x => x.TakenAt != DateTime.MinValue).Select(x => x.TakenAt).ToList();
                dFirst.Text = dates.Count > 0 ? dates.Min().ToString("dd/MM/yyyy") : "–";
                int year = Store.InLastYear(list, DateTime.Now);
                dYear.Text = year + (year == 1 ? " X-ray" : " X-rays") + " in the last 12 months";
                dLast.Text = dates.Count > 0 ? dates.Max().ToString("dd/MM/yyyy") : "–";
            }
            xTitle.Text = "X-rays   " + list.Count;
            UpdateClinicBtn();
            if (list.Count == 0)
            {
                thumbs.Controls.Add(new Label
                {
                    AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(4, 10, 4, 4), Font = Theme.UiFont,
                    Text = current != null ? "No X-rays yet. Take one with the sensor: it appears here by itself." : inboxSelected ? "The Inbox is empty." : ""
                });
            }
            // the days follow each other on the same row, each with its date above its first X-ray: a patient with one X-ray a visit
            // used to show one X-ray per row and an empty page beside it
            string lastDay = null; ThumbCtl before = null;
            var size = ThumbSizes[Math.Max(0, Math.Min(2, thumbSize))];
            foreach (var x in list)
            {
                string day = x.TakenAt == DateTime.MinValue ? "No date" : x.TakenAt.ToString("ddd d MMM yyyy");
                var t = new ThumbCtl(x) { ContextMenuStrip = thumbMenu, Newest = (DateTime.Now - x.TakenAt).TotalMinutes < 2, DayRoom = ThumbCtl.DayHeight, Size = new Size(size.Width, size.Height + ThumbCtl.DayHeight), Selected = selected.Contains(x.Id) };
                if (day != lastDay)
                {
                    int count = list.Count(y => y.TakenAt.Date == x.TakenAt.Date);
                    t.Day = day + (count > 1 ? "  ·  " + count : "");
                    if (before != null) before.Margin = new Padding(0, 0, before.Margin.Right + Theme.Z(14), before.Margin.Bottom);
                    lastDay = day;
                }
                before = t;
                t.MouseUp += (s, e) => { if (e.Button == MouseButtons.Left && e.Y >= ((ThumbCtl)s).DayRoom) ThumbClicked((ThumbCtl)s); };
                thumbs.Controls.Add(t);
            }
            thumbs.ResumeLayout();
            try { thumbs.VerticalScroll.Value = Math.Min(scroll, thumbs.VerticalScroll.Maximum); thumbs.PerformLayout(); } catch { }
            var tl = ThumbList();
            if (thumbSel >= tl.Count) thumbSel = tl.Count - 1;
            if (thumbSel >= 0) { tl[thumbSel].Kb = true; }
        }

        void QueueRefresh()
        {
            if (refreshQueued) return;
            refreshQueued = true;
            BeginInvoke((Action)(() =>
            {
                refreshQueued = false;
                ShowWarnings();
                if (kpAway != null) { homeDirty = true; return; }
                try
                {
                if (onHome) FillPatients(); else homeDirty = true;
                if (current != null && !onHome)
                {
                    var fresh = Store.GetPatient(current.Id);
                    if (fresh != null) { current = fresh; ShowPatient(); }
                }
                else if (inboxSelected && !onHome) { int seen = Store.Patients.Count; ShowThumbs(); }     // (reading the patients notes KP's change as seen, or the Inbox was drawn again every 3 seconds)
                if (viewer != null && !viewer.IsDisposed) viewer.Refresh(ViewerList());
                }
                catch (Exception ex) when (KpTrouble(ex)) { homeDirty = true; }
            }));
        }

        // ------------------------------------------------------------------ capture modes
        bool IsSeriesMode { get { return modeIndex >= 2; } }
        Template CurrentTemplate { get { return IsSeriesMode ? Teeth.Templates[modeIndex - 2] : null; } }

        /// <summary>Single / Series, several in a row, and which series, from the Take an X-ray card.</summary>
        void SetMode()
        {
            Activity.Use("view.mode");
            int idx = capSeg.Index == 1 ? 2 + Math.Max(0, Math.Min(Teeth.Templates.Count - 1, seriesSeg.Index)) : (severalTgl.Checked ? 1 : 0);
            if (idx >= 2 && current == null) { capSeg.SetQuiet(0); idx = severalTgl.Checked ? 1 : 0; }
            modeIndex = idx;
            if (activeSeries != null && (CurrentTemplate == null || activeSeries.Template != CurrentTemplate.Id)) activeSeries = null;
            nextSlot = activeSeries == null ? 0 : FirstEmpty(0);
            SetModeUi();
            ShowSeries();
            UpdateToothButton();
        }

        void SetModeUi()
        {
            bool series = IsSeriesMode;
            seriesRow.Visible = series;
            toothRow.Visible = !series;
            severalRow.Visible = !series;
            SizeLeft();
        }

        Label takeHint;
        /// <summary>Details and Take an X-ray share the height of the window, so on a small screen no button of the second card falls off the bottom.</summary>
        void SizeLeft()
        {
            if (take == null || take.Parent == null) return;
            int card = Theme.Z(IsSeriesMode ? 330 : 398), hint = Theme.Z(44), line = Theme.Z(40), least = Theme.Z(190);
            int rest = take.Parent.Height - Theme.Z(20) - card;
            // the last line only explains, and the sensor's state is at the top of the page too
            takeHint.Visible = rest >= least; if (rest < least) { card -= hint; rest += hint; }
            sensorLine.Visible = rest >= least; if (rest < least) { card -= line; rest += line; }
            take.Height = card;
            details.Height = Math.Max(least, Math.Min(Theme.Z(270), rest));
        }

        void SetSeriesTemplate(int templateIndex)
        {
            capSeg.SetQuiet(1); seriesSeg.SetQuiet(templateIndex);
            modeIndex = 2 + templateIndex;
            SetModeUi();
        }

        void ShowSeries()
        {
            Activity.Use("xray.series");
            bool on = IsSeriesMode && current != null && !inboxSelected;
            seriesPanel.Visible = on;
            if (!on) return;
            var tpl = CurrentTemplate;
            seriesPanel.Height = Theme.Z(tpl.Rows == 1 ? 280 : 500) + guide.Height;
            mount.SuspendLayout();
            foreach (Control c in mount.Controls.Cast<Control>().ToList()) c.Dispose();
            mount.Controls.Clear(); mount.ColumnStyles.Clear(); mount.RowStyles.Clear();
            mount.ColumnCount = tpl.Cols; mount.RowCount = tpl.Rows;
            for (int c = 0; c < tpl.Cols; c++) mount.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / tpl.Cols));
            for (int r = 0; r < tpl.Rows; r++) mount.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / tpl.Rows));
            for (int i = 0; i < tpl.Slots.Count; i++)
            {
                var sl = tpl.Slots[i];
                var ctl = new SlotCtl(i, sl);
                ctl.MouseClick += (s, e) => { nextSlot = ((SlotCtl)s).Index; FillMount(); };
                ctl.DoubleClick += (s, e) => { var im = ((SlotCtl)s).Img; if (im != null) OpenViewer(im.Id); };
                mount.Controls.Add(ctl, sl.Col, sl.Row);
            }
            mount.ResumeLayout();
            FillMount();
        }

        void UpdateToothButton()
        {
            if (toothBtn == null) return;
            toothBtn.Text = pendingTeeth == "" ? "Choose" : pendingTeeth;
            toothBtn.Selected = pendingTeeth != "";
            toothBtn.AutoWidth();
            toothBtn.Parent?.PerformLayout();
            if (toothBtn.Parent != null) toothBtn.Location = new Point(toothBtn.Parent.Width - toothBtn.Width, (toothBtn.Parent.Height - toothBtn.Height) / 2);
            toothBtn.Invalidate();
        }

        // ------------------------------------------------------------------ sensor
        string lastStateMsg, driverProblem;

        /// <summary>Starts the direct sensor when KP's driver files are found; otherwise says so in the status.</summary>
        bool MakeSensor()
        {
            if (sensor != null) return true;
            if (SafeStart.Level >= 2) { Log.Write("Safe mode: the sensor is left to KP Dental"); return false; }      // the app kept closing even with the extras paused
            if (S.DirectSensor && SensorHost.Available(S))
            {
                S.StartKpIfClosed = false;
                driverProblem = null;
                sensor = new SensorHost(S);
                sensor.NewXray += (path, older) => OnUi(() => OnSensorShot(path, older));
                sensor.StateChanged += (st, msg) => { SensorStatus.Track(sensor.Raw, DateTime.Now); OnUi(() => ShowState(st, msg)); };
                sensor.Progress += (st, msg) => OnUi(() => SensorProgress(st, msg));
                sensor.OldUnfiled += n => OnUi(() => Balloon(n + " X-ray" + (n == 1 ? "" : "s") + " from the sensor in the last 60 days never reached a patient. They are kept: Settings → Sensor → Sensor shots."));
                return true;
            }
            if (S.DirectSensor) driverProblem = SensorHost.DriverMissing;
            return false;
        }
        void ShowState(SensorState st, string msg)
        {
            lastStateMsg = msg;
            ShowState(st);
        }

        void ShowState(SensorState st)
        {
            lastState = st;
            Color c; string t;
            switch (st)
            {
                case SensorState.Ready: c = Theme.Green; t = "Sensor ready"; break;
                case SensorState.Preparing: c = Theme.Orange; t = "Sensor preparing"; break;
                case SensorState.Captured: c = Theme.Red; t = "X-ray received"; break;
                case SensorState.KpClosed: c = Theme.Grey; t = "KP Dental is closed"; break;
                default: c = Theme.Grey; t = kp != null && kp.Watching ? "Waiting for X-rays" : "Not watching KP Dental"; break;
            }
            if (sensor == null && driverProblem != null) { t = driverProblem; c = Theme.Orange; }
            if (sensor != null && !string.IsNullOrEmpty(lastStateMsg)) t = lastStateMsg;
            if (sensor != null && st == SensorState.KpClosed) c = Theme.Orange;
            foreach (var pill in new[] { homeStatus, pageStatus }) if (pill != null) { pill.Set(c, t); tips.SetToolTip(pill, t + "\n" + SensorHint); }      // a long message is cut in the pill, whole here
            if (setPage != null) setPage.SetStatus(c, t);
            SensorStatus.Set(c, t);
            ShowReadyFor();
            if (S.Sounds && st == SensorState.Ready && lastSoundState != SensorState.Ready && lastSoundState != SensorState.Unknown) { try { System.Media.SystemSounds.Asterisk.Play(); } catch { } }
            lastSoundState = st;
            if (sensorLine != null) { sensorLine.Text = "●  " + t; sensorLine.ForeColor = c == Theme.Grey ? Theme.Dim : c; }
            if (setPage != null) setPage.SetOwner(OwnerText());
        }

        /// <summary>The viewer says who the next X-ray goes to without pressing Take X-ray: the patient open here.</summary>
        void ShowReadyFor()
        {
            if (lastState != SensorState.Ready || switching) return;
            bool to = S.AutoFile && current != null && !inboxSelected;
            SensorStatus.Set(Theme.Green, to ? "Ready for " + (current.Name ?? "").Trim().Split(' ')[0] + " – take the X-ray" : "Sensor ready");
        }

        // ------------------------------------------------------------------ who uses the sensor: KP Dental or this app
        bool switching;
        bool kpForNow;                 // KP Dental has the sensor until it closes (the sensor couldn't connect here); not kept after a restart
        bool autoTried;                // KP Dental was open when Elhattab X-Ray opened: taken once by itself this session
        DateTime kpGoneSince = DateTime.MinValue;
        readonly Timer ownerTimer = new Timer { Interval = 3000 };
        readonly DateTime appStarted = DateTime.Now;

        /// <summary>True when the sensor is with KP Dental (given back, or KP Dental is open and holds it).</summary>
        bool SensorWithKp { get { return sensor == null || S.SensorToKp || kpForNow || lastState == SensorState.KpClosed; } }

        /// <summary>Keeps the sensor with Elhattab X-Ray without a click: KP Dental that opened by itself with Windows is closed,
        /// and once KP Dental closes after the sensor was given to it, the sensor comes back here by itself.</summary>
        void AutoOwner()
        {
            if (sensor == null || switching || !S.DirectSensor) return;
            if (S.SensorToKp || kpForNow)
            {
                if (SensorSwitch.KpRunning()) { kpGoneSince = DateTime.MinValue; return; }
                if (kpGoneSince == DateTime.MinValue) { kpGoneSince = DateTime.Now; return; }
                if ((DateTime.Now - kpGoneSince).TotalSeconds < 15) return;
                kpGoneSince = DateTime.MinValue;
                Log.Write("KP Dental is closed: Elhattab X-Ray takes the sensor back by itself");
                S.SensorToKp = false; kpForNow = false; S.Save();
                SensorHost.SetKpTurn(false);
                sensor.Stop(); sensor.Start();             // connect now instead of after the service's back-off
                ShowState(lastState);
                return;
            }
            if (autoTried || lastState != SensorState.KpClosed) return;       // KpClosed here: the service says KP Dental holds the sensor
            if (!SensorSwitch.KpRunning() || !KpWasOpenFirst()) return;   // KP Dental opened while Elhattab X-Ray was already open: leave it until it closes
            autoTried = true;
            Log.Write("Elhattab X-Ray opened while KP Dental holds the sensor: taking it without asking");
            TakeSensor(true);
        }

        /// <summary>True when KP Dental was already open when Elhattab X-Ray opened (with Windows or by hand), so opening
        /// Elhattab X-Ray takes the sensor from it. KP Dental opened later, while Elhattab X-Ray was open, keeps it until it closes.</summary>
        bool KpWasOpenFirst()
        {
            if (SensorSwitch.KpOpenedWithWindows()) return true;
            DateTime? kpAt = null;
            try { kpAt = SensorSwitch.KpStartedAt(); } catch { }
            if (kpAt != null) return kpAt.Value <= appStarted.AddSeconds(60);
            return (DateTime.Now - appStarted).TotalMinutes <= 3;      // can't read when KP Dental started: take it only just after opening
        }

        string OwnerText()
        {
            if (switching) return "Switching…";
            if (sensor == null) return S.DirectSensor ? "KP Dental (Elhattab X-Ray can't find the sensor driver)" : "KP Dental (Use the sensor directly is off)";
            if (S.SensorToKp) return "KP Dental: you gave it the sensor. X-rays come in through KP Dental. When KP Dental closes, or Elhattab X-Ray is opened again, Elhattab X-Ray takes it back by itself.";
            if (kpForNow) return "KP Dental for now. When KP Dental closes, Elhattab X-Ray takes the sensor back by itself.";
            if (lastState == SensorState.KpClosed) return "KP Dental, because it is open. Press Use it here to close KP Dental and take the sensor.";
            return "Elhattab X-Ray: it drives the sensor itself, KP Dental isn't needed.";
        }

        const string SensorHint = "Click to choose who uses the sensor: Elhattab X-Ray or KP Dental";
        void HookSensorPill(Control c)
        {
            c.Cursor = Cursors.Hand;
            tips.SetToolTip(c, SensorHint);
            c.MouseUp += (s, e) => { if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right) SensorMenu(c, e.Location); };
        }

        void SensorMenu(Control at, Point where)
        {
            var m = new ContextMenuStrip();
            if (switching) m.Items.Add("Switching the sensor…").Enabled = false;
            else if (SensorWithKp) m.Items.Add("Use the sensor in Elhattab X-Ray (closes KP Dental)", null, (s, e) => TakeSensor());
            else m.Items.Add("Give the sensor back to KP Dental", null, (s, e) => GiveSensorBack(null));
            m.Items.Add("Open KP Dental's acquisition", null, (s, e) => OpenKpAcquisition());
            m.Items.Add("Reconnect the sensor", null, (s, e) => { var r = setPage != null ? setPage.Reconnect : null; if (r != null) r(); });
            m.Show(at, where);
        }

        void SwitchStatus(string t)
        {
            if (homeStatus != null) homeStatus.Set(Theme.Orange, t);
            if (pageStatus != null) pageStatus.Set(Theme.Orange, t);
            SensorStatus.Set(Theme.Orange, t);
            if (sensorLine != null) { sensorLine.Text = "●  " + t; sensorLine.ForeColor = Theme.Orange; }
            if (setPage != null) setPage.SetOwner(OwnerText());
        }

        /// <summary>Closes KP Dental so the sensor service can take the sensor. If it can't connect within a minute,
        /// the sensor goes back to KP Dental by itself so the clinic is never left without X-rays.</summary>
        void TakeSensor() { TakeSensor(false); }

        /// <summary>auto: KP Dental opened by itself with Windows, so it is closed without asking.</summary>
        void TakeSensor(bool auto)
        {
            Activity.Use("sensor.take");
            if (switching) return;
            if (!S.DirectSensor) { S.DirectSensor = true; S.Save(); }
            if (sensor == null)
            {
                if (!MakeSensor())
                {
                    if (!auto) MessageBox.Show(this, "Elhattab X-Ray can't use the sensor on this PC because KP's sensor driver (FpdSys.dll) wasn't found. KP Dental keeps the sensor.\n\nSettings → Sensor driver → Check now shows what is missing.", "Use the sensor here", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                sensor.Start();
            }
            bool kpOpen = SensorSwitch.KpRunning();
            if (kpOpen && !auto && MessageBox.Show(this, "KP Dental will close so Elhattab X-Ray can use the sensor. Anything not saved in KP Dental is lost. KP Dental's server and its patients are not touched.\n\nWindows may ask for permission, because KP Dental runs as administrator.\n\nIf Elhattab X-Ray can't connect to the sensor within a minute, KP Dental opens again and keeps the sensor.\n\nClose KP Dental now?",
                "Use the sensor in Elhattab X-Ray", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            switching = true;
            bool wasToKp = S.SensorToKp;
            S.SensorToKp = false; kpForNow = false; S.Save();
            SensorHost.SetKpTurn(false);
            SwitchStatus(kpOpen ? "Closing KP Dental…" : "Taking the sensor…");
            Log.Write("Taking the sensor from KP Dental");
            System.Threading.Tasks.Task.Run(() => kpOpen ? SensorSwitch.CloseKp() : null).ContinueWith(t =>
            {
                string err = t.IsFaulted ? t.Exception.GetBaseException().Message : t.Result;
                OnUi(() =>
                {
                    if (err != null)
                    {
                        switching = false;
                        S.SensorToKp = wasToKp; S.Save(); SensorHost.SetKpTurn(wasToKp);
                        ShowState(lastState);
                        if (auto) Balloon("KP Dental opened with Windows and keeps the sensor: " + err + " Click the sensor status to take it.");
                        else MessageBox.Show(this, err + "\n\nX-rays still come in through KP Dental.", "Use the sensor in Elhattab X-Ray", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    SwitchStatus("Connecting to the sensor…");
                    sensor.Stop(); sensor.Start();                 // start the service now instead of after its back-off
                    WatchTake(DateTime.Now, auto);
                });
            });
        }

        void WatchTake(DateTime started, bool auto)
        {
            int limit = Light.On ? 90 : 60;           // a slower PC takes longer to connect
            var timer = new System.Windows.Forms.Timer { Interval = 1000 };
            timer.Tick += (s, e) =>
            {
                double secs = (DateTime.Now - started).TotalSeconds;
                string raw = sensor != null ? sensor.Raw : null;
                bool ok = raw == "ready" || raw == "busy" || raw == "saving" || raw == "captured";
                if (secs < 3) ok = false;                            // the old state file may still say ready from before
                if (ok)
                {
                    timer.Stop(); timer.Dispose();
                    switching = false;
                    Log.Write("Elhattab X-Ray has the sensor");
                    ShowState(lastState);
                    Balloon(auto ? "KP Dental was open, so Elhattab X-Ray closed it and has the sensor. Take X-rays as usual." : "Elhattab X-Ray has the sensor now. Take X-rays as usual; KP Dental isn't needed.");
                    return;
                }
                if (raw == "inuse" && secs > 10 && SensorSwitch.KpRunning())
                {
                    timer.Stop(); timer.Dispose();
                    switching = false; ShowState(lastState);
                    Balloon("KP Dental opened again, so it has the sensor. Close KP Dental's start-up or KP Sensor Helper, then try again.");
                    return;
                }
                if (secs >= limit || (raw == "error" && secs > 5))
                {
                    timer.Stop(); timer.Dispose();
                    switching = false;
                    // 2.74: keep trying here instead of handing the sensor to KP Dental (that made it switch back and forth on a slow PC)
                    Log.Write("Elhattab X-Ray hasn't connected to the sensor yet (" + (raw ?? "no state") + "): it keeps trying by itself");
                    ShowState(lastState);
                    Balloon("The sensor hasn't connected yet. Elhattab X-Ray keeps trying by itself every few seconds; check the sensor's cable.");
                }
            };
            timer.Start();
        }

        /// <summary>The sensor service lets go of the sensor and KP Dental opens. why: the message to show (null = the usual one).</summary>
        void GiveSensorBack(string why) { GiveSensorBack(why, true); }

        /// <summary>keep: the doctor chose KP Dental (kept, until KP Dental closes). Otherwise only for now.</summary>
        void GiveSensorBack(string why, bool keep)
        {
            Activity.Use("sensor.give_to_kp");
            if (switching) return;
            switching = true;
            if (keep) { S.SensorToKp = true; S.Save(); } else kpForNow = true;
            SensorHost.SetKpTurn(true);
            SwitchStatus("Giving the sensor to KP Dental…");
            Log.Write("Giving the sensor back to KP Dental");
            var host = sensor;
            System.Threading.Tasks.Task.Run(() =>
            {
                // wait until the service has let go (it checks every second; a connect in progress can take up to 20 s)
                for (int i = 0; i < 100; i++)
                {
                    if (host == null || host.Raw == "inuse" || !host.Running) break;
                    System.Threading.Thread.Sleep(250);
                }
                System.Threading.Thread.Sleep(1500);
                return SensorSwitch.StartKp(S);
            }).ContinueWith(t =>
            {
                string err = t.IsFaulted ? t.Exception.GetBaseException().Message : t.Result;
                OnUi(() =>
                {
                    switching = false;
                    ShowState(lastState);
                    string msg = why ?? "KP Dental has the sensor now. X-rays come in through KP Dental, as before.";
                    if (err != null) msg += "\n\n" + err;
                    if (why != null || err != null) MessageBox.Show(this, msg, "Sensor", MessageBoxButtons.OK, why != null ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                    else Balloon(msg);
                });
            });
        }

        bool openingKp;

        /// <summary>The KP acquisition button: KP Dental gets the sensor (until it closes), opens if it isn't open, comes to the
        /// front and goes to its Acquisition screen. KP Dental runs as administrator, so Windows may not let this click inside
        /// it; then the doctor is told to click Acquisition.</summary>
        void OpenKpAcquisition()
        {
            Activity.Use("sensor.kp_acquisition");
            if (openingKp) return;
            if (switching) { Balloon("Switching the sensor… try again in a moment."); return; }
            openingKp = true; autoTried = true;
            bool kpUp = SensorSwitch.KpRunning();
            bool handOver = sensor != null && S.DirectSensor && !S.SensorToKp && !kpForNow;
            Log.Write("KP acquisition button" + (handOver ? ": giving KP Dental the sensor" : "") + (kpUp ? " (KP Dental already open)" : ""));
            if (handOver) GiveSensorBack(null, false);          // also opens KP Dental
            else if (!kpUp) System.Threading.Tasks.Task.Run(() => SensorSwitch.StartKp(S));
            if (!kpUp) SwitchStatus("Opening KP Dental…");
            System.Threading.Tasks.Task.Run(() =>
            {
                var h = KpAcquisition.WaitForWindow(kpUp ? 3 : 120);
                if (h == IntPtr.Zero) return 0;
                if (!kpUp) System.Threading.Thread.Sleep(4000);    // let KP Dental finish drawing its screen
                return KpAcquisition.Open(h) ? 2 : 1;
            }).ContinueWith(t =>
            {
                int r = t.IsFaulted ? 1 : t.Result;
                OnUi(() =>
                {
                    openingKp = false;
                    ShowState(lastState);
                    if (r == 2) Log.Write("KP acquisition is open");
                    else if (r == 1) Balloon("KP Dental is open: click Acquisition in it. Windows didn't let Elhattab X-Ray click inside KP Dental.");
                    else Balloon("KP Dental didn't open. Open it from its icon; it has the sensor until it closes.");
                });
            });
        }

        void FillMount()
        {
            var tpl = CurrentTemplate; if (tpl == null) return;
            var imgs = activeSeries == null ? new List<XImage>() : Store.ImagesOfSeries(activeSeries.Id);
            foreach (SlotCtl c in mount.Controls.OfType<SlotCtl>())
            {
                c.Img = imgs.Where(x => x.Slot == c.Index).OrderByDescending(x => x.Taken).FirstOrDefault();
                c.Next = c.Index == nextSlot;
                c.Invalidate();
            }
            int done = imgs.Select(x => x.Slot).Where(s => s >= 0).Distinct().Count();
            seriesTitle.Text = tpl.Name + ":  " + (activeSeries == null ? "new series – starts with the next X-ray" :
                "started " + StartedText(activeSeries) + "   •   " + done + " of " + tpl.Slots.Count + " taken") +
                (nextSlot < 0 ? "   •   complete" : "");
            guide.Set(tpl, nextSlot, new HashSet<int>(imgs.Select(x => x.Slot).Where(s => s >= 0)), activeSeries != null);
        }

        static string StartedText(Series s) { DateTime d; return Store.TryDateTime(s.Started, out d) ? d.ToString("dd/MM/yyyy h:mm tt") : s.Started; }

        int FirstEmpty(int from)
        {
            var tpl = CurrentTemplate; if (tpl == null) return -1;
            var taken = activeSeries == null ? new HashSet<int>() : new HashSet<int>(Store.ImagesOfSeries(activeSeries.Id).Select(x => x.Slot));
            for (int k = 0; k < tpl.Slots.Count; k++) { int i = (from + k) % tpl.Slots.Count; if (!taken.Contains(i)) return i; }
            return -1;
        }

        ContextMenuStrip EarlierSeriesMenu()
        {
            var m = new ContextMenuStrip();
            if (current == null) return m;
            foreach (var s in Store.SeriesOf(current.Id))
            {
                var tpl = Teeth.Get(s.Template); if (tpl == null) continue;
                var series = s;
                DateTime d; Store.TryDateTime(s.Started, out d);
                m.Items.Add(tpl.Name + "  –  " + d.ToString("dd/MM/yyyy h:mm tt") + "  (" + Store.ImagesOfSeries(s.Id).Count + " X-rays)", null, (a, b) =>
                {
                    activeSeries = series;
                    SetSeriesTemplate(Teeth.Templates.IndexOf(tpl));
                    activeSeries = series;
                    nextSlot = FirstEmpty(0);
                    ShowSeries();
                });
            }
            if (m.Items.Count == 0) m.Items.Add("No earlier series for this patient").Enabled = false;
            return m;
        }

        void PickTooth()
        {
            Activity.Use("xray.pick_tooth");
            if (IsSeriesMode) { MessageBox.Show(this, "In a series the teeth come from the box marked Next. Click another box to change it.", "Tooth"); return; }
            using (var f = new ToothPicker(pendingTeeth, "Tooth for the next X-ray"))
                if (f.ShowDialog(this) == DialogResult.OK) { pendingTeeth = f.Teeth; UpdateToothButton(); if (current != null) Session.Working(current.Id, f.Teeth); }
        }

        /// <summary>The doctor told Hataba the tooth he's working on: it labels the next X-rays of this visit,
        /// and the X-ray he just took (last 15 minutes) is labelled and turned for it.</summary>
        string SetWorkingTooth(string teeth)
        {
            if (current == null) return "Open the patient first, then tell me the tooth.";
            Session.Working(current.Id, teeth);
            if (!IsSeriesMode) { pendingTeeth = teeth; UpdateToothButton(); }
            string extra = "";
            try
            {
                var last = Store.ImagesOf(current.Id).OrderByDescending(i => i.Taken).FirstOrDefault();
                DateTime t;
                if (last != null && DateTime.TryParse(last.Taken, out t) && (DateTime.Now - t).TotalMinutes < 15 && (string.IsNullOrEmpty(last.Teeth) || last.Teeth != teeth))
                {
                    var what = Session.FixWithTooth(last, ImageLoader.Load(last.FullPath), teeth);
                    Store.Update(last); QueueRefresh();
                    extra = " I labelled the X-ray you just took " + teeth + (what != "" ? " and " + what + " it" : "") + ".";
                }
            }
            catch (Exception ex) { Log.Write("Could not fix the last X-ray for the working tooth", ex); }
            return "Got it — working on " + teeth + "." + extra + " The next X-rays of this visit get " + teeth + " and the same turn you give them.";
        }


        /// <summary>Works out the teeth and series box for the next X-ray of this patient.</summary>
        void PlanCapture(Patient p, out string teeth, out bool bw, out string seriesId, out int slot)
        {
            teeth = pendingTeeth; seriesId = ""; slot = -1; bw = false;
            if (teeth == "" && p != null) teeth = Session.WorkingOn(p.Id);          // the tooth of this visit
            var tpl = CurrentTemplate;
            if (p != null && tpl != null && nextSlot >= 0)
            {
                if (activeSeries == null || activeSeries.PatientId != p.Id) activeSeries = Store.NewSeries(p.Id, tpl.Id);
                var sl = tpl.Slots[nextSlot];
                teeth = sl.Teeth; bw = sl.Bitewing; seriesId = activeSeries.Id; slot = nextSlot;
                // a retake: the earlier X-ray of that box stays in the patient's list but leaves the mount
                int s0 = slot;
                foreach (var old in Store.ImagesOfSeries(activeSeries.Id).Where(x => x.Slot == s0).ToList()) { old.Slot = -1; Store.Update(old); }
            }
            else if (tpl != null) teeth = "";
        }

        // ------------------------------------------------------------------ new X-rays, one at a time, off the window's thread
        // Hataba's check, writing KP's files and database (and its backup) used to run on the window's thread and froze the app
        // for seconds after every shot. Now the window only plans the shot and shows the result; the rest runs here, in order.
        readonly System.Collections.Concurrent.BlockingCollection<Action> shotQueue = new System.Collections.Concurrent.BlockingCollection<Action>();
        System.Threading.Thread shotThread;
        void QueueShot(Action work)
        {
            if (shotThread == null)
            {
                shotThread = new System.Threading.Thread(() =>
                {
                    foreach (var a in shotQueue.GetConsumingEnumerable())
                        try { a(); } catch (Exception ex) { Log.Write("New X-ray", ex); }
                }) { IsBackground = true, Name = "New X-rays" };
                shotThread.Start();
            }
            shotQueue.Add(work);
        }
        void Ui(Action a) { if (IsDisposed) throw new ObjectDisposedException("MainForm"); if (InvokeRequired) Invoke(a); else a(); }

        /// <summary>A new X-ray file from KP's folder (KP Dental drives the sensor and saves plain files).</summary>
        void OnNewXray(string path)
        {
            string why; var local = KpShotIsLocal(null, out why);
            if (local == true) kp.MarkCaptured();
            if (local == false) { Log.Write("New file in KP's folder " + path + " is not from this PC's sensor (" + why + "); not taken"); return; }
            if (local == null) { Log.Write("New file in KP's folder " + path + ": can't tell which PC took it (" + why + "), so it goes to the Inbox"); shotFor.TryAdd(path, ""); }
            else NoteShotFor(path);
            QueueShot(() => FileShot(path, false, false));
        }

        // KP Dental's data folder can hold every clinic's X-rays: this PC can be the KP server the other clinics' KP Dental saves to,
        // or KP's folder can be shared. A new file there is then not always from this PC's sensor, and before 2.88 each one was put
        // into (or moved to) the patient open here. true = this PC's KP Dental could have taken it, false = it could not, null = can't tell.
        static readonly string[] HoldingStates = { "ready", "busy", "saving", "captured", "noimage", "savefailed" };
        bool AppHoldsSensor()
        {
            try { return sensor != null && sensor.Running && !System.IO.File.Exists(SensorHost.KpTurnFile) && HoldingStates.Contains(sensor.Raw ?? ""); }
            catch { return false; }
        }
        bool? KpShotIsLocal(XImage x, out string why)
        {
            why = "";
            if (!kp.KpOpenHere) { why = "KP Dental isn't open on this PC"; return false; }
            if (AppHoldsSensor()) { why = "Elhattab X-Ray holds this PC's sensor, so KP Dental here can't take X-rays"; return false; }
            // 2.89: KP writes the logged-in user (the doctor, Clinic 2, Dr. Syagy) into each X-ray. Only this PC's own login
            // (Settings → Sensor → Taken by on this PC, or the KP login learned here) counts; KP's first login or the PC name don't.
            string by = x != null ? (x.TakenBy ?? "").Trim() : "";
            string here = !string.IsNullOrWhiteSpace(S.TakenBy) ? S.TakenBy.Trim() : (S.KpUserHere ?? "").Trim();
            if (by != "" && here != "")
            {
                if (!string.Equals(by, here, StringComparison.OrdinalIgnoreCase)) { why = "taken by KP login \"" + by + "\", and this PC's is \"" + here + "\""; return false; }
                if (!string.IsNullOrWhiteSpace(S.TakenBy)) return true;      // the login set by hand for this PC
            }
            if (kp.AcquisitionSeenWithin(TimeSpan.FromMinutes(10))) return true;
            why = "KP Dental's Acquisition page on this PC wasn't seen in the last 10 minutes";
            return null;
        }

        // The patient open when the X-ray arrived. Filing can wait behind a slow save or a retry; by then the assistant may
        // have opened the next patient, and the X-ray must not follow her there. Kept per picture until it is filed.
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> shotFor = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void NoteShotFor(string path)
        {
            var p = S.AutoFile && !inboxSelected ? current : null;
            shotFor.TryAdd(path, p != null ? p.Id : "");
        }
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> shotCounted = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A picture from the sensor service. Older = found later (taken while the app was closed, or missed): it goes to the Inbox.</summary>
        void OnSensorShot(string path, bool older)
        {
            Activity.Use("xray.sensor_shot");
            if (!older)
            {
                NoteShotFor(path);
                // show the picture at once, before it is filed, so it is clear the X-ray was taken (no retakes while it saves)
                filingShot = path;
                ShowToast(CaptureToast.Step.Filing, "X-ray received ✓", ForWhom());
                if (S.CaptureProgress)
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        var pic = CaptureLog.Preview(path, 200);
                        if (pic == null) return;
                        try { BeginInvoke((Action)(() => { if (filingShot == path) ShowToast(CaptureToast.Step.Filing, "X-ray received ✓", ForWhom(), pic); else pic.Dispose(); })); }
                        catch { pic.Dispose(); }
                    });
            }
            QueueShot(() => FileShot(path, older, true));
        }
        string filingShot;

        // Hataba's turn check runs after the X-ray is on screen, on its own thread, so it never holds up the next shot
        readonly System.Collections.Concurrent.BlockingCollection<Action> turnQueue = new System.Collections.Concurrent.BlockingCollection<Action>();
        System.Threading.Thread turnThread;
        void QueueTurn(Action work)
        {
            if (turnThread == null)
            {
                turnThread = new System.Threading.Thread(() =>
                {
                    foreach (var a in turnQueue.GetConsumingEnumerable())
                        try { a(); } catch (Exception ex) { Log.Write("Hataba's turn check", ex); }
                }) { IsBackground = true, Name = "Hataba turns", Priority = System.Threading.ThreadPriority.BelowNormal };
                turnThread.Start();
            }
            turnQueue.Add(work);
        }

        string ForWhom()
        {
            var p = S.AutoFile && !inboxSelected ? current : null;
            return p != null ? "Putting it in " + p.Name + "'s file…" : "No patient open: it goes to the Inbox.";
        }

        void FileShot(string path, bool older, bool fromSensor)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            long tPlan = 0, tSave = 0;
            Patient p = null; string teeth = "", seriesId = ""; int slot = -1; bool bw = false;
            // a shot seen when it arrived (or on an earlier try) goes to the patient open at that moment, even when it is retried later
            string forId; bool known = shotFor.TryGetValue(path, out forId);
            if (known) older = false;
            bool otherPatient = false;
            // planning (series slot, tooth, turn) must never stop the picture being saved: if it fails, the X-ray is still filed
            try
            {
                Ui(() =>
                {
                    lastXray = DateTime.Now;
                    if (!older)
                    {
                        if (shotCounted.TryAdd(path, 0)) CountShot();
                        var now = S.AutoFile && !inboxSelected ? current : null;
                        p = known ? (forId == "" ? null : Store.GetPatient(forId)) : now;
                        if (known && forId != "" && p == null) Log.Write("The patient open when X-ray " + path + " arrived is gone; it goes to the Inbox");
                        bool same = p == null ? now == null : now != null && now.Id == p.Id;
                        if (!known || same) PlanCapture(p, out teeth, out bw, out seriesId, out slot);
                        else
                        {
                            // the assistant opened another patient meanwhile: no series box or pending tooth from the new one
                            otherPatient = true;
                            teeth = p != null ? Session.WorkingOn(p.Id) : "";
                            Log.Write("X-ray " + path + " stays with the patient open when it arrived, not the one open now");
                        }
                        if (p != null) Session.Xray(p.Id);
                    }
                });
            }
            catch (Exception ex) { Log.Write("Planning the new X-ray failed (it is still saved)", ex); seriesId = ""; slot = -1; }
            // only the turn known at once; Hataba's own check comes after the X-ray is shown
            OrientPlan o;
            try { o = older ? new OrientPlan { Done = true } : QuickOrient(teeth, bw, p != null ? p.Id : null); }
            catch (Exception ex) { Log.Write("Quick turn check failed (the X-ray is still saved)", ex); o = new OrientPlan { Done = true }; }
            tPlan = clock.ElapsedMilliseconds;
            XImage x;
            var taken = older || known ? CaptureLog.TimeOf(path) : DateTime.Now;
            if (taken == DateTime.MinValue) taken = DateTime.Now;
            try
            {
                x = Store.AddImage(path, p != null ? p.Id : "", taken, i => { i.Teeth = teeth; i.SeriesId = seriesId; i.Slot = slot; i.Rotation = o.Asking ? o.BaseRot : o.Rot; i.FlipH = o.Asking ? o.BaseFlip : o.Flip; });
                OrientDone(x, o);
            }
            catch (Exception ex)
            {
                Log.Write("Could not save the new X-ray " + path, ex);
                int tries = fromSensor && sensor != null ? sensor.Done(path, false) : 0;
                if (!fromSensor || tries >= SensorHost.MaxTries) { string _; shotFor.TryRemove(path, out _); }
                string where = p != null ? p.Name + "'s file" : "the Inbox";
                Ui(() =>
                {
                    if (filingShot == path) filingShot = null;
                    if (!fromSensor) { Balloon("A new X-ray could not be saved: " + ex.Message + ". It is still in KP Dental's folder."); return; }
                    ShowToast(CaptureToast.Step.Failed, "The X-ray couldn't go into " + where,
                        ex.Message + (tries < SensorHost.MaxTries ? " The picture is kept and I'll try again in a moment." : " The picture is kept: open Sensor shots to put it in a file."));
                });
                return;
            }
            tSave = clock.ElapsedMilliseconds;
            { string _; shotFor.TryRemove(path, out _); byte __; shotCounted.TryRemove(path, out __); }
            if (fromSensor) { CaptureLog.Mark(path, p != null ? p.Id : "inbox", x.Id); if (sensor != null) sensor.Done(path, true); }
            bool late = !older && !o.Done;
            if (late) OrientFix.LateStart(x.Id);       // before the viewer opens, so it doesn't run the same check on the window's thread
            Bitmap pic = S.CaptureProgress && (older || !fromSensor) ? CaptureLog.Preview(x.FullPath, 200) : null;
            int today = 0;
            if (p != null) try { string d = DateTime.Now.ToString("yyyy-MM-dd"); today = Store.ImagesOf(p.Id).Count(i => (i.Taken ?? "").StartsWith(d)); } catch { }
            Ui(() =>
            {
                if (filingShot == path) filingShot = null;
                if (older)
                {
                    QueueRefresh();
                    Balloon("An X-ray taken at " + taken.ToString(Settings.TimeFormat) + " had not reached a patient: it is now in the Inbox.");
                    ShowToast(CaptureToast.Step.Done, "Found an X-ray from " + taken.ToString("ddd " + Settings.TimeFormat), "It had not reached a patient, so it is in the Inbox now.", pic);
                    return;
                }
                if (p == null)
                    Balloon(current == null || inboxSelected ? "New X-ray put in the Inbox (no patient open)." : "New X-ray put in the Inbox (Automatic is off).");
                else CaseXray(p.Id);
                Arrived(x, p, slot, otherPatient);
                ShowToast(CaptureToast.Step.Done, p != null ? "Saved to " + p.Name + " ✓" : "Saved to the Inbox ✓",
                    otherPatient && p != null ? "It went to " + p.Name + ", who was open when the X-ray was taken." :
                    p != null ? (today <= 1 ? "First X-ray for this patient today." : "X-ray number " + today + " for this patient today.") + (x.Teeth != "" ? " Tooth " + x.Teeth + "." : "")
                              : "No patient was open. Move it from the Inbox to the right patient.", pic);
            });
            Log.Write("New X-ray on screen in " + clock.ElapsedMilliseconds + " ms (plan " + tPlan + ", save " + (tSave - tPlan) + ")" + (fromSensor ? ", " + ShotAge(path) : ""));
            if (late) { var xx = x; QueueTurn(() => { try { LateTurn(xx, path, teeth, bw, o); } finally { OrientFix.LateEnd(xx.Id); } }); }
        }

        /// <summary>How long ago the sensor service wrote the picture, from its file name (taken time), for the log.</summary>
        static string ShotAge(string path)
        {
            var t = CaptureLog.TimeOf(path);
            return t == DateTime.MinValue ? "" : (int)(DateTime.Now - t).TotalMilliseconds + " ms after the sensor sent it";
        }

        /// <summary>The X-ray's KP login is known and is this PC's (set by hand, else the one learned here).</summary>
        internal static bool KpLoginIsHere(string by, string setByHand, string learned)
        {
            string here = !string.IsNullOrWhiteSpace(setByHand) ? setByHand.Trim() : (learned ?? "").Trim();
            return here != "" && string.Equals((by ?? "").Trim(), here, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>KP Dental saved an X-ray into its own folder (KP keeps driving the sensor).
        /// It goes to the patient open here; if none is open here, the patient KP chose is opened.</summary>
        void OnKpXray(XImage x)
        {
            Activity.Use("xray.kp_shot");
            var at = S.AutoFile && !inboxSelected ? current : null;       // the patient open when it arrived, not when its turn comes
            string why; var local = KpShotIsLocal(x, out why);
            bool samePatient = at != null && at.Id == x.PatientId;
            if (local == false || (local == null && !samePatient))
            {
                // another clinic's X-ray: it stays with the patient that clinic chose in KP Dental, and nothing at all happens on
                // this screen (no "X-ray received", no loading card, no reload). Only the patient open here, if it is the same one,
                // gets its list brought up to date quietly.
                Log.Write("KP X-ray " + x.Id + " (KP patient " + x.PatientId + ") is not from this PC's sensor (" + why + "): left with its own patient, nothing shown");
                if (current != null && current.Id == x.PatientId && !onHome) QueueRefresh();
                return;
            }
            // KP's Acquisition page seen here says this PC may have taken it, not that it did: another room can save at the same
            // moment. An X-ray moves from KP's patient to the one open here only when its KP login is this PC's (2.99.3).
            if (at != null && !samePatient && !KpLoginIsHere(x.TakenBy, S.TakenBy, S.KpUserHere))
            {
                Log.Write("KP X-ray " + x.Id + " stays with its KP patient " + x.PatientId + ", not the one open here: its KP login doesn't show that this PC took it");
                return;
            }
            kp.MarkCaptured();
            // KP Dental on this PC took it: remember who is logged in to KP here, for the X-rays this app takes itself
            if (local == true && !string.IsNullOrWhiteSpace(x.TakenBy) && x.TakenBy != S.KpUserHere) { S.KpUserHere = x.TakenBy.Trim(); S.SaveSoon(); Log.Write("KP Dental on this PC is logged in as " + S.KpUserHere); }
            QueueShot(() => FileKpShot(x, at != null ? at.Id : null));
        }

        void FileKpShot(XImage x, string openId = null)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Patient p = null; string teeth = "", seriesId = ""; int slot = -1; bool bw = false; bool otherPatient = false;
            Ui(() =>
            {
                lastXray = DateTime.Now;
                CountShot();
                var now = S.AutoFile && !inboxSelected ? current : null;
                p = openId == null ? null : (now != null && now.Id == openId ? now : Store.GetPatient(openId));
                if (p != null && (now == null || now.Id != p.Id)) Log.Write("KP X-ray " + x.Id + " stays with the patient open when it arrived (" + p.Id + "), not the one open now");
                if (p == null)
                {
                    p = Store.GetPatient(x.PatientId);
                    if (p != null && now == null) OpenPatient(p);        // don't pull the window away from a patient opened since
                }
                else if (x.PatientId != p.Id && !x.Id.StartsWith("kpf:"))
                {
                    var from = Store.GetPatient(x.PatientId);
                    Log.Write("KP saved X-ray " + x.Id + " to patient " + x.PatientId + "; moving it to the patient open here (" + p.Id + ")");
                    Balloon("X-ray moved from KP's patient \"" + (from != null ? from.Name : x.PatientId) + "\" to " + p.Name + ".");
                    x.PatientId = p.Id;
                }
                if (p == null || now == null || now.Id == p.Id) PlanCapture(p, out teeth, out bw, out seriesId, out slot);
                else { otherPatient = true; teeth = Session.WorkingOn(p.Id); }
                if (p != null) Session.Xray(p.Id);
                ShowToast(CaptureToast.Step.Filing, "X-ray received from KP Dental ✓", p != null ? "Putting it in " + p.Name + "'s file…" : "Saving it…");
            });
            bool untouched = x.Rotation == 0 && !x.FlipH;
            OrientPlan o = null;
            if (teeth != "" || untouched)
            {
                // no tooth chosen (no mount): Hataba still looks which way it goes, after the X-ray is shown
                o = QuickOrient(teeth, bw, p != null ? p.Id : x.PatientId);
                if (teeth != "") x.Teeth = teeth;
                if (S.AutoRotate && (teeth != "" || o.Why != "")) ApplyOrient(x, o);
            }
            x.SeriesId = seriesId; x.Slot = slot;
            string err = null;
            try { Store.Update(x); }
            catch (Exception ex) { Log.Write("Could not label the new KP X-ray", ex); err = ex.Message; }
            Bitmap pic = S.CaptureProgress ? CaptureLog.Preview(x.FullPath, 200) : null;
            bool late = o != null && !o.Done && err == null;
            if (late) OrientFix.LateStart(x.Id);
            Ui(() =>
            {
                if (err != null) Balloon("The new X-ray is in KP Dental, but its tooth label couldn't be saved: " + err);
                if (!string.IsNullOrEmpty(x.PatientId)) CaseXray(x.PatientId);
                Arrived(x, p, slot, otherPatient);
                ShowToast(CaptureToast.Step.Done, p != null ? "Saved to " + p.Name + " ✓" : "Saved in KP Dental ✓", err != null ? "Its tooth label couldn't be saved." : "It is in KP Dental and here.", pic);
            });
            Log.Write("New KP X-ray on screen in " + clock.ElapsedMilliseconds + " ms");
            if (late) QueueTurn(() => { try { LateTurn(x, x.FullPath, teeth, bw, o); } finally { OrientFix.LateEnd(x.Id); } });
        }

        // ------------------------------------------------------------------ the capture window
        CaptureToast toast;
        void ShowToast(CaptureToast.Step step, string title, string detail, Bitmap pic = null)
        {
            if (step == CaptureToast.Step.Saving) Hataba.PatientInChair();   // he naps once a picture comes (Receiving may be another room's X-ray)
            if (!S.CaptureProgress) { if (pic != null) pic.Dispose(); return; }
            try
            {
                if (toast == null || toast.IsDisposed) { toast = new CaptureToast(); toast.OnAction = OpenSensorShots; }
                toast.Set(step, title, detail, pic, this, !S.CaptureSmall && step != CaptureToast.Step.Receiving);
            }
            catch (Exception ex) { Log.Write("Capture window", ex); }
        }

        DateTime busyAt = DateTime.MinValue;       // the sensor started receiving; for the activity log: how long pictures take, how often none comes
        /// <summary>What the sensor service says about the shot under way.</summary>
        void SensorProgress(string st, string msg)
        {
            switch (st)
            {
                // "busy" also comes when another room takes an X-ray (with no picture after it). So the small window shows only while a
                // patient's page is open here, closes by itself after 5 s without a picture, and changes nothing else: not the
                // sensor's status, not Hataba. It never covers an X-ray being filed or a failure.
                case "busy":
                    busyAt = DateTime.Now; Activity.Use("sensor.busy");
                    bool own = S.AutoFile && current != null && !inboxSelected && !onHome;
                    Log.Write("Sensor reports receiving (" + msg + "); " + (own ? "small window until the picture comes" : "no patient open, nothing shown"));
                    if (!own || filingShot != null || (toast != null && !toast.IsDisposed && toast.Holding)) break;
                    ShowToast(CaptureToast.Step.Receiving, "X-ray being taken…", "For " + current.Name + ". Waiting for the picture from the sensor.");
                    break;
                case "saving":
                    if (busyAt != DateTime.MinValue) { Activity.Max("ms.sensor.wait", (long)(DateTime.Now - busyAt).TotalMilliseconds); busyAt = DateTime.MinValue; }
                    if (filingShot != null) break;     // the picture is already shown
                    ShowToast(CaptureToast.Step.Saving, "Picture received, saving…", ForWhom().Replace("Putting it in", "It goes into")); break;
                case "noimage": busyAt = DateTime.MinValue; Activity.Use("sensor.no_picture"); Log.Write("Sensor: no picture after receiving (often another clinic's X-ray)"); break;
                case "savefailed": ShowToast(CaptureToast.Step.Saving, "Saving the picture another way…", "The sensor service couldn't write it normally; its raw copy is added in a few seconds."); break;
            }
        }

        public void OpenSensorShots()
        {
            Activity.Use("sensor.shots_list");
            using (var f = new SensorShotsForm(() => inboxSelected ? null : current, (path, p) =>
            {
                try
                {
                    var x = Store.AddImage(path, p != null ? p.Id : "", CaptureLog.TimeOf(path) == DateTime.MinValue ? DateTime.Now : CaptureLog.TimeOf(path), i => { });
                    CaptureLog.Mark(path, p != null ? p.Id : "inbox", x.Id);
                    Log.Write("Sensor shot " + path + " put into " + (p != null ? p.Id : "the Inbox") + " by hand");
                }
                catch (Exception ex) { Log.Write("Could not file sensor shot " + path, ex); MessageBox.Show(this, "That shot couldn't be saved: " + ex.Message, "Sensor shots"); }
            }))
                f.ShowDialog(this);
            QueueRefresh();
        }

        void Arrived(XImage x, Patient p, int slot, bool otherPatient = false)
        {
            Activity.Use("xray.arrived");
            if (!otherPatient)
            {
                if (slot >= 0) nextSlot = FirstEmpty(slot + 1);
                else if (modeIndex == 0) pendingTeeth = p != null ? Session.WorkingOn(p.Id) : "";   // same tooth stays for the next X-ray of the visit
                UpdateToothButton();
                if (slot >= 0) FillMount();
                if (slot >= 0 && nextSlot < 0) Balloon("Series complete.");
            }
            QueueRefresh();
            Chairside.NewXray(x, p);
            var fix = OrientFix.Pending(x); var sug = fix == null ? OrientFix.SuggestionFor(x) : null;
            Hataba.PatientInChair();
            Hataba.Say("New X-ray" + (p != null ? " for " + (p.Name ?? "").Trim().Split(' ')[0] : "") + "! "
                + (fix != null ? "I " + fix.What + " so it reads the right way. Ctrl+Z puts it back."
                   : sug != null ? "I think it should be " + sug.What.Replace("turned it", "turned").Replace("mirrored it", "mirrored") + ". Open it and tell me if I'm right."
                   : p == null ? "It went to the Inbox — pick the patient for it." : "Let me have a look…"), HatabaMood.Think, fix != null || sug != null ? 8 : 5,
                null, fix != null ? "autofix" : p == null ? "unfiled" : "newxray");
            if (S.ShowNewBig) OpenViewer(x.Id);
            if (S.BringToFront)
            {
                if (viewer != null && viewer.Visible) Front(viewer);
                else ShowMe();
            }
            else if (!Visible) Balloon("New X-ray" + (p != null ? " for " + p.Name : ""));
        }

        void UpdateTitle()
        {
            Text = "Elhattab X-Ray" + (Store.Lib != null && Store.Lib.IsKp ? "  —  " + Store.Lib.Title : "");
        }

        void EditNotes()
        {
            Activity.Use("patient.notes");
            if (current == null) return;
            var p = Store.GetPatient(current.Id); if (p == null) return;
            using (var f = new Form { Text = "Notes – " + p.Name, Font = Theme.UiFont, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MinimizeBox = false, ClientSize = new Size(560, 430), AutoScaleMode = AutoScaleMode.Dpi })
            {
                var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(12) };
                t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
                t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
                var med = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = p.MedicalHistory };
                var notes = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = p.Notes };
                t.Controls.Add(new Label { Text = "Medical history (allergies, conditions, medicines)", AutoSize = true });
                t.Controls.Add(med);
                t.Controls.Add(new Label { Text = "Notes", AutoSize = true, Margin = new Padding(0, 8, 0, 0) });
                t.Controls.Add(notes);
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 50, Padding = new Padding(8) };
                var ok = Theme.Btn("Save", (s, e) => f.DialogResult = DialogResult.OK, 100);
                bar.Controls.Add(ok); bar.Controls.Add(Theme.Btn("Cancel", (s, e) => f.DialogResult = DialogResult.Cancel, 100));
                f.Controls.Add(t); f.Controls.Add(bar);
                Theme.Apply(f);
                if (f.ShowDialog(this) != DialogResult.OK) return;
                p.MedicalHistory = med.Text.Trim(); p.Notes = notes.Text.Trim();
                try { Store.SavePatient(p); current = p; ShowPatient(); }
                catch (Exception ex) { Log.Write("Notes not saved", ex); MessageBox.Show(this, "The notes could not be saved: " + ex.Message, "Notes"); }
            }
        }

        /// <summary>Offers to bring back the patients KP Dental lost when it was reinstalled, from KP's own hourly backup.</summary>
        void AskRecovery(bool fromUser)
        {
            Activity.Use("kp.recovery");
            var kl = Store.Lib as KpLibrary; if (kl == null) return;
            Cursor = Cursors.WaitCursor;
            Task.Run(() => kl.PlanRecovery()).ContinueWith(t => OnUi(() =>
            {
                Cursor = Cursors.Default;
                S.KpRecoveryAsked = true; S.Save();
                if (t.IsFaulted) { Log.Write("Recovery check failed", t.Exception.GetBaseException()); if (fromUser) MessageBox.Show(this, "Could not read KP's backups: " + t.Exception.GetBaseException().Message, "Recover"); return; }
                var plan = t.Result;
                if (plan == null || plan.Patients == 0)
                {
                    if (fromUser) MessageBox.Show(this, "KP's database already has every patient from its backups. Nothing to recover.", "Recover");
                    return;
                }
                string q = "KP Dental's own backup (" + plan + ") has " + plan.Patients + " patients and " + plan.Images + " X-rays that KP's current database is missing" +
                           (plan.MissingFiles > 0 ? " (" + plan.MissingFiles + " more X-ray records have no file any more)" : "") +
                           ".\n\nAdd them back into KP Dental, with their names, ages, phones, teeth and notes?\n\nNothing in KP's current data is changed or removed, and KP's database is backed up first.";
                if (MessageBox.Show(this, q, "Recover old KP patients", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Cursor = Cursors.WaitCursor;
                Task.Run(() => kl.Recover(plan)).ContinueWith(t2 => OnUi(() =>
                {
                    Cursor = Cursors.Default;
                    if (t2.IsFaulted) { Log.Write("Recovery failed", t2.Exception.GetBaseException()); MessageBox.Show(this, "Recovery failed, nothing was changed: " + t2.Exception.GetBaseException().Message, "Recover"); return; }
                    FillPatients();
                    MessageBox.Show(this, t2.Result + ".", "Recover");
                }));
            }));
        }

        public void RecoverNow() { AskRecovery(true); }

        // ------------------------------------------------------------------ viewer
        List<XImage> ViewerList()
        {
            return CurrentImages();
        }

        void OpenViewer(string imageId)
        {
            Activity.Use("xray.view");
            var img = Store.GetImage(imageId);
            if (img == null) return;
            List<XImage> list;
            if (img.PatientId == "" ) list = Store.ImagesOf("");
            else list = Store.ImagesOf(img.PatientId, img.Hidden);
            int at = list.FindIndex(i => i.Id == imageId);
            if (at < 0) { list.Insert(0, img); at = 0; }
            if (viewer == null || viewer.IsDisposed)
            {
                viewer = new ViewerForm(S);
                viewer.FormClosed += (s, e) => { viewer = null; Hataba.PatientDone(); };
                viewer.TakeXray = pid =>
                {
                    var p = Store.GetPatient(pid);
                    if (p == null) { Balloon("This X-ray is in the Inbox: open a patient first, then take the X-ray."); return; }
                    if (current == null || current.Id != p.Id || inboxSelected) OpenPatient(p);
                    if (!S.AutoFile) { S.AutoFile = true; S.Save(); if (autoTgl != null) autoTgl.Checked = true; }
                    SensorStatus.Set(lastState == SensorState.Ready ? Theme.Green : Theme.Orange, "Ready for " + p.Name.Split(' ')[0] + " – take the X-ray");
                };
            }
            viewer.Show(list, at);
            if (!viewer.Visible) viewer.Show(this);
            Front(viewer);
        }

        static void Front(Form f)
        {
            if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Maximized;
            f.Activate(); f.BringToFront();
            f.TopMost = true; f.TopMost = false;
        }

        void ShowMe()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Maximized;
            Front(this);
        }

        // ------------------------------------------------------------------ X-ray menu
        XImage MenuImage()
        {
            var t = thumbMenu.SourceControl as ThumbCtl;
            return t == null ? null : Store.GetImage(t.Img.Id);
        }

        void BuildThumbMenu(System.ComponentModel.CancelEventArgs e)
        {
            thumbMenu.Items.Clear();
            var x = MenuImage();
            if (x == null) { e.Cancel = true; return; }
            e.Cancel = false;       // Windows Forms had said "don't open" for a menu that was still empty: the first right-click on an X-ray did nothing
            if (selected.Count > 1 && selected.Contains(x.Id))
            {
                thumbMenu.Items.Add(selected.Count + " X-rays selected").Enabled = false;
                thumbMenu.Items.Add("Which teeth…", null, (s, a) => BulkTeeth());
                thumbMenu.Items.Add("Turn right", null, (s, a) => BulkTurn(90));
                thumbMenu.Items.Add("Turn left", null, (s, a) => BulkTurn(-90));
                thumbMenu.Items.Add("Move to another patient…", null, (s, a) => BulkMove());
                thumbMenu.Items.Add("Export…", null, (s, a) => BulkExport());
                thumbMenu.Items.Add("Print…", null, (s, a) => PrintImages(SelectedImages()));
                thumbMenu.Items.Add(new ToolStripSeparator());
                thumbMenu.Items.Add("Remove from the list…", null, (s, a) => BulkRemove());
                if (showRemoved) thumbMenu.Items.Add("Put back in the list", null, (s, a) => { foreach (var i in SelectedImages()) { i.Hidden = false; Store.Update(i); } ClearSelection(); });
                return;
            }
            thumbMenu.Items.Add("Open", null, (s, a) => OpenViewer(x.Id));
            thumbMenu.Items.Add("Which teeth…", null, (s, a) => LabelImage(x));
            thumbMenu.Items.Add("Note…", null, (s, a) => { string t = Ask.Text(this, "Note", "Note for this X-ray:", x.Note); if (t != null) { x.Note = t.Trim(); Store.Update(x); } });
            thumbMenu.Items.Add("Date taken…", null, (s, a) => { var t = Ask.Taken(this, x); if (t != null) Store.SetTaken(x, t.Value); });
            thumbMenu.Items.Add("Turn right", null, (s, a) => { x.Rotation = Settings.Norm(x.Rotation + 90); Store.Update(x); LearnTurn(x); });
            thumbMenu.Items.Add("Turn left", null, (s, a) => { x.Rotation = Settings.Norm(x.Rotation - 90); Store.Update(x); LearnTurn(x); });
            thumbMenu.Items.Add("Export…", null, (s, a) => ExportImages(new List<XImage> { x }));
            thumbMenu.Items.Add("Print…", null, (s, a) => PrintImages(new List<XImage> { x }));
            thumbMenu.Items.Add(new ToolStripSeparator());
            thumbMenu.Items.Add(x.PatientId == "" ? "File to a patient…" : "Move to another patient…", null, (s, a) => MoveImage(x));
            if (CanUndoMove) thumbMenu.Items.Add("Undo: " + lastMoveText + "   (Ctrl+Z)", null, (s, a) => UndoMove());
            if (x.Hidden) thumbMenu.Items.Add("Put back in the list", null, (s, a) => { x.Hidden = false; Store.Update(x); });
            else thumbMenu.Items.Add("Remove from the list…", null, (s, a) =>
            {
                if (MessageBox.Show(this, "Remove this X-ray from the list?\n\nIt goes to the recycle bin for " + RecycleBin.Days + " days and can be put back from there (or with \"Show removed\").", "Remove", MessageBoxButtons.OKCancel) == DialogResult.OK)
                { x.Hidden = true; Store.Update(x); }
            });
        }

        // ------------------------------------------------------------------ several X-rays at once (like Victor Ray)
        Pill SelBtn(string text, string glyph, Action a)
        {
            var b = Theme.Btn(text, (s, e) => a()); b.Glyph = glyph; b.AutoWidth(); b.Margin = new Padding(0, 4, 8, 0);
            return b;
        }

        void ThumbClicked(ThumbCtl t)
        {
            var id = t.Img.Id;
            int ix = ThumbList().IndexOf(t); if (ix >= 0) { foreach (var c in ThumbList()) if (c.Kb) { c.Kb = false; c.Invalidate(); } thumbSel = ix; t.Kb = true; }
            bool ctrl = (ModifierKeys & Keys.Control) != 0, shift = (ModifierKeys & Keys.Shift) != 0;
            if (shift && lastClicked != null)
            {
                var ids = thumbs.Controls.OfType<ThumbCtl>().Select(c => c.Img.Id).ToList();
                int a = ids.IndexOf(lastClicked), b = ids.IndexOf(id);
                if (a >= 0 && b >= 0) for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) selected.Add(ids[i]);
            }
            else if (ctrl || selectMode || selected.Count > 0)
            {
                if (!selected.Remove(id)) selected.Add(id);
            }
            else { OpenViewer(id); return; }
            lastClicked = id;
            RepaintSelection();
        }

        void RepaintSelection()
        {
            foreach (var c in thumbs.Controls.OfType<ThumbCtl>()) { bool on = selected.Contains(c.Img.Id); if (c.Selected != on) { c.Selected = on; c.Invalidate(); } }
            UpdateSelBar();
        }

        void UpdateSelBar()
        {
            if (selBar == null) return;
            bool on = selectMode || selected.Count > 0;
            selBar.Visible = on;
            selLabel.Text = selected.Count == 0 ? "Click X-rays to pick them" : selected.Count + " selected";
            selectBtn.Selected = on; selectBtn.Invalidate();
            foreach (var b in selBar.Controls.OfType<Pill>()) if (b.Text != "All" && b.Text != "Done") b.Enabled = selected.Count > 0;
        }

        void SelectAll()
        {
            foreach (var c in thumbs.Controls.OfType<ThumbCtl>()) selected.Add(c.Img.Id);
            selectMode = true; RepaintSelection();
        }

        void ClearSelection() { selected.Clear(); lastClicked = null; RepaintSelection(); }

        List<XImage> SelectedImages() { return selected.Select(id => Store.GetImage(id)).Where(x => x != null).ToList(); }

        void BulkTeeth()
        {
            Activity.Use("xray.bulk_teeth");
            var list = SelectedImages(); if (list.Count == 0) return;
            using (var f = new ToothPicker(list.Count == 1 ? list[0].Teeth : "", "Which teeth do these " + list.Count + " X-rays show?"))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                foreach (var x in list)
                {
                    bool untouched = x.Rotation == 0 && !x.FlipH;
                    x.Teeth = f.Teeth;
                    if (untouched && S.AutoRotate) { int r; bool fl; SmartOrient(x.FullPath, x.Teeth, false, out r, out fl, x.PatientId); ApplyOrient(x, r, fl); }
                    Store.Update(x);
                }
            }
        }

        void BulkTurn(int deg) { foreach (var x in SelectedImages()) { x.Rotation = Settings.Norm(x.Rotation + deg); Store.Update(x); LearnTurn(x); } }

        /// <summary>Hataba learns how this X-ray was turned (in the background).</summary>
        static void LearnTurn(XImage x)
        {
            Session.HandTurn(x);
            System.Threading.Tasks.Task.Run(() => { try { System.Threading.Thread.Sleep(1500); Brain.NoteHandTurn(x); Assistant.Learn(x, ImageLoader.Load(x.FullPath), true); } catch (Exception ex) { Log.Write("Hataba could not learn the turn", ex); } });
        }

        void BulkMove()
        {
            Activity.Use("xray.bulk_move");
            var list = SelectedImages(); if (list.Count == 0) return;
            using (var f = new PatientPicker("Move " + list.Count + " X-rays to…"))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Chosen == null) return;
                ClearSelection();
                MoveXrays(list, f.Chosen);
            }
        }

        void BulkRemove()
        {
            Activity.Use("xray.bulk_remove");
            var list = SelectedImages().Where(x => !x.Hidden).ToList(); if (list.Count == 0) return;
            if (MessageBox.Show(this, "Remove " + list.Count + " X-ray(s) from the list?\n\nThey go to the recycle bin for " + RecycleBin.Days + " days and can be put back from there.", "Remove", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            foreach (var x in list) { x.Hidden = true; Store.Update(x); }
            ClearSelection();
        }

        void BulkExport() { ExportImages(SelectedImages()); }

        /// <summary>Saves X-rays as JPEG pictures, full-quality 16-bit TIFF, DICOM, or one PDF.</summary>
        void ExportImages(List<XImage> list)
        {
            Activity.Use("xray.export");
            if (list == null || list.Count == 0) return;
            string kind = Ask.Choice(this, "Export", "Save " + list.Count + (list.Count == 1 ? " X-ray" : " X-rays") + " as:",
                new[] { "JPEG pictures", "TIFF 16-bit (full quality)", "DICOM", "One PDF…" });
            if (kind == null) return;
            if (kind.StartsWith("One PDF")) { using (var f = new PrintForm(list, null, true)) f.ShowDialog(this); return; }
            string ext = kind.StartsWith("TIFF") ? ".tif" : kind == "DICOM" ? ".dcm" : ".jpg";
            using (var d = new FolderBrowserDialog { Description = "Save " + list.Count + " X-rays (" + kind + ") into…" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                int ok = 0, bad = 0;
                Cursor = Cursors.WaitCursor;
                foreach (var x in list)
                {
                    try
                    {
                        var p = Store.GetPatient(x.PatientId);
                        string name = Settings.FileName(S, p != null ? p.Code : "", p != null ? p.Name : "", x.TakenAt, x.Teeth);
                        string path = Exporter.FreeName(d.SelectedPath, name, ext);
                        if (ext == ".tif") Exporter.SaveTiff16(x, path);
                        else if (ext == ".dcm") Exporter.SaveDicom(x, p, path);
                        else
                            using (var b = Exporter.Rendered(x))
                            {
                                var enc = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
                                var ps = new System.Drawing.Imaging.EncoderParameters(1); ps.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 95L);
                                b.Save(path, enc, ps);
                            }
                        ok++;
                    }
                    catch (Exception ex) { bad++; Log.Write("Export failed " + x.Id, ex); }
                }
                Cursor = Cursors.Default;
                MessageBox.Show(this, ok + " X-ray(s) saved." + (bad > 0 ? "\n" + bad + " could not be saved." : ""), "Export");
                try { System.Diagnostics.Process.Start("explorer.exe", "\"" + d.SelectedPath + "\""); } catch { }
            }
        }

        void PrintImages(List<XImage> list)
        {
            Activity.Use("xray.print");
            if (list == null || list.Count == 0) return;
            using (var f = new PrintForm(list)) f.ShowDialog(this);
        }

        // ------------------------------------------------------------------ case timer
        void CaseClick()
        {
            Activity.Use("case_timer.click");
            if (current == null || inboxSelected) { if (Cases.Active != null && MessageBox.Show(this, "Stop the case timer for " + Cases.Active.PatientName + "?", "Case timer", MessageBoxButtons.OKCancel) == DialogResult.OK) Cases.Stop(); casePill.Invalidate(); return; }
            var a = Cases.Active;
            if (a != null && a.PatientId == current.Id)
            {
                Cases.Stop();
                Balloon("Case for " + current.Name + ": " + Cases.Words(a.Length) + (a.Xrays > 0 ? ", " + a.Xrays + " X-ray(s)" : "") + ".");
            }
            else Cases.Start(current, false);
            casePill.Invalidate();
        }

        /// <summary>F6 start (or carry on, or lap), F7 pause / carry on, F8 end: the case timer from the keyboard.</summary>
        void CaseKey(Keys k)
        {
            var a = Cases.Active;
            string msg = null;
            if (k == Keys.F6)
            {
                if (a == null)
                {
                    if (current == null || inboxSelected || onHome) msg = "Open a patient first, then F6 starts the case timer.";
                    else { Cases.Start(current, false); msg = "Case timer started for " + current.Name + ". F6 lap · F7 pause · F8 end."; }
                }
                else if (a.Paused) { Cases.Resume(); msg = "Case timer carries on: " + Cases.Clock(a.Length) + "."; }
                else { var l = Cases.Lap(); if (l != null) msg = "Lap " + a.Laps.Count + ": " + Cases.Clock(l.Value) + " (case " + Cases.Clock(a.Length) + ")."; }
            }
            else if (k == Keys.F7)
            {
                if (a == null) msg = "No case timer is running.";
                else { a = Cases.PauseOrResume(); msg = a.Paused ? "Case timer paused at " + Cases.Clock(a.Length) + ". F7 carries on." : "Case timer carries on."; }
            }
            else if (k == Keys.F8)
            {
                if (a == null) msg = "No case timer is running.";
                else { Cases.Stop(); msg = "Case for " + a.PatientName + ": " + Cases.Words(a.Length) + (a.Xrays > 0 ? ", " + a.Xrays + " X-ray(s)" : "") + (a.Laps != null && a.Laps.Count > 0 ? ", " + (a.Laps.Count + 1) + " laps" : "") + "."; }
            }
            if (casePill != null) casePill.Invalidate();
            if (msg != null) Balloon(msg);
        }

        void CaseXray(string patientId)
        {
            var p = Store.GetPatient(patientId);
            if (p == null) return;
            Cases.OnXray(p, S.CaseAutoStart);
            if (casePill != null) casePill.Invalidate();
        }

        // ------------------------------------------------------------------ removing patients
        void RemovePatient(Patient p)
        {
            Activity.Use("patient.remove");
            if (p == null) return;
            if (MessageBox.Show(this, "Delete " + p.Name + " from the patients list?\n\nNothing is erased: the patient and X-rays are kept" +
                (Store.Lib.IsKp ? " (KP Dental hides them too)" : "") + " and stay in the recycle bin for " + RecycleBin.Days + " days, where you can put them back.", "Delete patient", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            try { Store.SetPatientRemoved(p.Id, true); S.Pin(p.Id, false); }
            catch (Exception ex) { Log.Write("Could not remove patient", ex); MessageBox.Show(this, "The patient could not be removed: " + ex.Message, "Remove patient"); return; }
            if (current != null && current.Id == p.Id) ShowHome(); else FillPatients();
        }

        /// <summary>Patients entered more than once, merged in one click (each merge can be undone).</summary>
        void ShowDuplicates()
        {
            Activity.Use("patient.duplicates");
            using (var f = new DuplicatesForm())
            {
                f.Merged = (from, into) => { if (current != null && current.Id == from) current = Store.GetPatient(into); };
                f.ShowDialog(this);
                if (f.ChangedSomething) FillPatients();
            }
        }

        void ShowRemovedPatients()
        {
            Activity.Use("patient.recycle_bin");
            using (var f = new RecycleBinForm()) f.ShowDialog(this);
        }

        /// <summary>How to turn a new X-ray: upper crowns down, lower crowns up, found from the picture when the tooth
        /// is known (like Victor Ray). Not sure, or no tooth chosen: the turn from Settings (as taken by default).</summary>
        DateTime lastHatabaTurn = DateTime.MinValue;
        /// <summary>What Hataba changed in the last SmartOrient (empty: only the turn from Settings), and the turn from Settings, for Undo.</summary>
        string orientWhy = ""; int orientBaseRot; bool orientBaseFlip;

        /// <summary>Which way a new X-ray goes: the turn from Settings (Base) and Hataba's answer (Rot/Flip, Why when he changed it).</summary>
        class OrientPlan
        {
            public int Rot, BaseRot; public bool Flip, BaseFlip, Done; public string Why = "";
            public bool Asking { get { return Why != "" && OrientFix.AsksAbout(Why); } }
        }

        /// <summary>Works out the turn without touching the window, so it can run on the new X-ray thread.</summary>
        OrientPlan Orient(string file, string teeth, bool bitewing, string pid)
        {
            var o = QuickOrient(teeth, bitewing, pid);
            if (!o.Done) HatabaTurn(file, teeth, bitewing, o);
            return o;
        }

        /// <summary>The turn known at once: Settings' turn for the tooth, or the doctor's own turn from this visit.
        /// Done = Hataba has nothing to add (visit memory used, auto-rotate off, bitewing).</summary>
        OrientPlan QuickOrient(string teeth, bool bitewing, string pid)
        {
            var o = new OrientPlan();
            Teeth.Orientation(teeth, bitewing, S, out o.Rot, out o.Flip);
            o.BaseRot = o.Rot; o.BaseFlip = o.Flip;
            // same visit, same tooth: the doctor's own turn from the X-ray before beats any guess
            int sr; bool sf; string same;
            if (S.AutoRotate && !bitewing && Session.Repeat(pid, teeth, out sr, out sf, out same))
            {
                o.Rot = sr; o.Flip = sf; o.Done = true;
                if (o.Rot != o.BaseRot || o.Flip != o.BaseFlip) { o.Why = OrientFix.Again + same; lastHatabaTurn = DateTime.Now; }
                Log.Write("Visit memory: " + same + " (" + o.Rot + "°" + (o.Flip ? ", mirrored" : "") + ")");
                return o;
            }
            o.Done = !S.AutoRotate || bitewing || !OrientFix.On;
            return o;
        }

        /// <summary>Hataba looks at the picture (crowns, his brain) and may change the turn. Can take a second or more.</summary>
        void HatabaTurn(string file, string teeth, bool bitewing, OrientPlan o)
        {
            o.Done = true;
            if (string.IsNullOrEmpty(file)) return;
            try
            {
                var raw = ImageLoader.Load(file);
                string why, unsure; int rot; bool flip;
                OrientFix.Decide(raw, teeth, bitewing, S, out rot, out flip, out why, out unsure);
                o.Rot = rot; o.Flip = flip;
                if (o.Rot != o.BaseRot || o.Flip != o.BaseFlip) { o.Why = why == "" ? "crowns turned to face the bite" : why; lastHatabaTurn = DateTime.Now; }
            }
            catch (Exception ex) { o.Rot = o.BaseRot; o.Flip = o.BaseFlip; o.Why = ""; Log.Write("Hataba could not check which way the X-ray goes", ex); }
        }

        /// <summary>After the new X-ray is already on screen: Hataba's check, then his turn is applied (unless the doctor turned it meanwhile).</summary>
        void LateTurn(XImage x, string file, string teeth, bool bitewing, OrientPlan o)
        {
            if (o.Done) return;
            var t = System.Diagnostics.Stopwatch.StartNew();
            int savedRot = x.Rotation; bool savedFlip = x.FlipH;
            HatabaTurn(file, teeth, bitewing, o);
            Log.Write("Hataba's turn check took " + t.ElapsedMilliseconds + " ms");
            if (o.Why == "") return;
            var cur = Store.GetImage(x.Id);
            if (cur == null) return;
            if (cur.Rotation != savedRot || cur.FlipH != savedFlip) { Log.Write("Hataba's turn skipped: the X-ray was turned by hand meanwhile"); return; }
            ApplyOrient(cur, o);
            try { Store.Update(cur); }
            catch (Exception ex) { Log.Write("Could not save Hataba's turn", ex); return; }
            Ui(() =>
            {
                var fix = OrientFix.Pending(cur); var sug = fix == null ? OrientFix.SuggestionFor(cur) : null;
                if (fix != null) Hataba.Say("I " + fix.What + " so it reads the right way. Ctrl+Z puts it back.", HatabaMood.Think, 8, null, "autofix");
                else if (sug != null) Hataba.Say("I think it should be " + sug.What.Replace("turned it", "turned").Replace("mirrored it", "mirrored") + ". Open it and tell me if I'm right.", HatabaMood.Think, 8, null, "turnask");
            });
        }

        void SmartOrient(string file, string teeth, bool bitewing, out int rot, out bool flip, string pid = null)
        {
            var o = Orient(file, teeth, bitewing, pid);
            rot = o.Rot; flip = o.Flip; orientWhy = o.Why; orientBaseRot = o.BaseRot; orientBaseFlip = o.BaseFlip;
        }

        static void OrientDone(XImage x, OrientPlan o)
        {
            if (o.Why == "") return;
            if (o.Asking) OrientFix.Suggest(x, o.Rot, o.Flip, o.Why);
            else OrientFix.Did(x, o.BaseRot, o.BaseFlip, o.Why);
        }

        static void ApplyOrient(XImage x, OrientPlan o)
        {
            if (o.Asking) { x.Rotation = o.BaseRot; x.FlipH = o.BaseFlip; }
            else { x.Rotation = o.Rot; x.FlipH = o.Flip; }
            OrientDone(x, o);
        }

        /// <summary>Hataba found a turn and asks before turning (Settings → Hataba): the X-ray keeps the turn from Settings for now.</summary>
        bool OrientAsking { get { return orientWhy != "" && OrientFix.AsksAbout(orientWhy); } }

        /// <summary>After SmartOrient, once the X-ray exists: remembers Hataba's turn as a suggestion, or as a fix that can be undone.</summary>
        void OrientDone(XImage x, int rot, bool flip)
        {
            if (orientWhy == "") return;
            if (OrientFix.AsksAbout(orientWhy)) OrientFix.Suggest(x, rot, flip, orientWhy);
            else OrientFix.Did(x, orientBaseRot, orientBaseFlip, orientWhy);
        }

        /// <summary>Applies SmartOrient's answer to an X-ray and remembers Hataba's part of it for Undo.</summary>
        void ApplyOrient(XImage x, int rot, bool flip)
        {
            if (OrientAsking) { x.Rotation = orientBaseRot; x.FlipH = orientBaseFlip; }
            else { x.Rotation = rot; x.FlipH = flip; }
            OrientDone(x, rot, flip);
        }

        void LabelImage(XImage x)
        {
            using (var f = new ToothPicker(x.Teeth, "Which teeth does this X-ray show?"))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                bool untouched = x.Rotation == 0 && !x.FlipH;
                x.Teeth = f.Teeth;
                if (untouched) { int r; bool fl; SmartOrient(x.FullPath, x.Teeth, false, out r, out fl, x.PatientId); ApplyOrient(x, r, fl); }
                Store.Update(x);
            }
        }

        void ShowHelp() { using (var f = new HelpForm(S, HelpForm.LessonsDoneCount(S) == 0)) f.ShowDialog(this); }

        void OpenChart()
        {
            Activity.Use("patient.tooth_chart");
            if (current == null || inboxSelected) return;
            if (chartForm != null && !chartForm.IsDisposed) { chartForm.ShowFor(current); chartForm.Activate(); return; }
            chartForm = new ToothChartForm(current, (x, teeth) =>
            {
                bool untouched = x.Rotation == 0 && !x.FlipH;
                x.Teeth = teeth;
                if (untouched) { int r; bool fl; SmartOrient(x.FullPath, x.Teeth, false, out r, out fl, x.PatientId); ApplyOrient(x, r, fl); }
                Store.Update(x);
            }, id => OpenViewer(id));
            chartForm.FormClosed += (s, e) => chartForm = null;
            chartForm.Show(this);
        }

        void MoveImage(XImage x)
        {
            Activity.Use("xray.move");
            using (var f = new PatientPicker(x.PatientId == "" ? "File X-ray to…" : "Move X-ray to…"))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Chosen == null) return;
                MoveXrays(new List<XImage> { x }, f.Chosen);
            }
        }

        void FileAll()
        {
            var list = Store.ImagesOf("");
            if (list.Count == 0) return;
            using (var f = new PatientPicker("File all " + list.Count + " Inbox X-rays to…"))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Chosen == null) return;
                MoveXrays(list, f.Chosen, true);
                SelectPatient(f.Chosen);
            }
        }

        // ------------------------------------------------------------------ moving X-rays to another patient, with Undo
        class MovedXray { public string Id, FromPid, SeriesId; public int Slot; public bool CanUndo; }
        List<MovedXray> lastMove; string lastMoveTo = "", lastMoveText = ""; DateTime lastMoveAt;
        Panel undoBar; Label undoLabel; Timer undoTimer;

        /// <summary>Moves (or files from the Inbox) X-rays to a patient and offers Undo: on the bar that appears,
        /// with Ctrl+Z, or right-click an X-ray. Nothing is deleted.</summary>
        void MoveXrays(List<XImage> list, Patient to, bool keepSeries = false)
        {
            var rec = new List<MovedXray>(); int failed = 0; bool filing = list.All(x => x.PatientId == "");
            foreach (var x in list)
            {
                if (x.PatientId == to.Id) continue;
                var m = new MovedXray { Id = x.Id, FromPid = x.PatientId ?? "", SeriesId = x.SeriesId ?? "", Slot = x.Slot };
                // an Inbox X-ray filed to a KP Dental patient becomes a new KP X-ray, so it can't go back to the Inbox by itself
                m.CanUndo = !(Store.Lib.IsKp && m.FromPid == "" && !x.Id.StartsWith("kp"));
                x.PatientId = to.Id;
                if (!keepSeries) { x.SeriesId = ""; x.Slot = -1; }
                try
                {
                    Store.Update(x);
                    var now = Store.GetImage(x.Id);
                    // (in KP mode a filed Inbox X-ray is copied into KP and its Inbox copy is marked "filed-to-kp": that worked)
                    if (now != null && now.PatientId != to.Id && !(Store.Lib.IsKp && now.PatientId == "filed-to-kp")) { failed++; continue; }   // e.g. a loose file KP Dental keeps in the patient's folder
                    rec.Add(m);
                }
                catch (Exception ex) { failed++; Log.Write("Move of X-ray " + x.Id + " failed", ex); }
            }
            Log.Write((filing ? "Filed " : "Moved ") + rec.Count + " X-ray(s) to patient " + to.Id + (failed > 0 ? ", " + failed + " not moved" : ""));
            FillPatients();
            if (current != null || inboxSelected) QueueRefresh();
            if (failed > 0)
                MessageBox.Show(this, failed + " X-ray(s) couldn't be moved (KP Dental keeps those files in the patient's own folder). Move them in KP Dental.", "Move X-rays");
            if (rec.Count == 0) return;
            lastMove = rec; lastMoveAt = DateTime.Now; lastMoveTo = to.Id;
            lastMoveText = (filing ? "Filed " : "Moved ") + (rec.Count == 1 ? "1 X-ray" : rec.Count + " X-rays") + " to " + to.Name;
            ShowUndoBar();
        }

        bool CanUndoMove { get { return lastMove != null && lastMove.Any(m => m.CanUndo) && (DateTime.Now - lastMoveAt).TotalHours < 8; } }

        void ShowUndoBar()
        {
            if (undoBar == null) return;
            undoLabel.Text = lastMoveText + (CanUndoMove ? "" : "  (these can't go back to the Inbox by themselves: move them again if needed)");
            undoBar.Controls.OfType<Pill>().First().Visible = CanUndoMove;
            undoBar.Visible = true; undoBar.BringToFront();
            undoTimer.Stop(); undoTimer.Start();
        }

        void UndoMove()
        {
            Activity.Use("xray.undo_move");
            if (!CanUndoMove) return;
            int back = 0, skipped = 0;
            foreach (var m in lastMove)
            {
                if (!m.CanUndo) { skipped++; continue; }
                var x = Store.GetImage(m.Id);
                if (x == null || x.PatientId != lastMoveTo) { skipped++; continue; }     // moved again since: left where it is
                x.PatientId = m.FromPid; x.SeriesId = m.SeriesId; x.Slot = m.Slot;
                try { Store.Update(x); back++; } catch (Exception ex) { skipped++; Log.Write("Undo move of X-ray " + m.Id + " failed", ex); }
            }
            Log.Write("Undo move: " + back + " X-ray(s) put back" + (skipped > 0 ? ", " + skipped + " left" : ""));
            lastMove = null;
            if (undoBar != null) undoBar.Visible = false;
            FillPatients(); QueueRefresh();
            Balloon((back == 1 ? "1 X-ray is" : back + " X-rays are") + " back where they were." + (skipped > 0 ? " " + skipped + " stayed (moved again since, or filed into KP Dental)." : ""));
        }

        Panel BuildUndoBar()
        {
            undoBar = new Panel { Dock = DockStyle.Top, Height = 46, Visible = false, BackColor = Theme.Panel };
            undoLabel = new Label { AutoSize = false, AutoEllipsis = true, Font = Theme.Bold, ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft, Location = new Point(28, 4), Height = 36 };
            var icon = new Label { Text = "\uE8DE", Font = Theme.F("Segoe MDL2 Assets", 11f), ForeColor = Theme.Accent, AutoSize = false, Size = new Size(24, 36), Location = new Point(0, 4), TextAlign = ContentAlignment.MiddleLeft };
            var undo = Theme.Btn("Undo", (s, e) => UndoMove(), 0, true); undo.Glyph = "\uE7A7"; undo.AutoWidth();
            var close = Theme.Btn("", (s, e) => undoBar.Visible = false, 36); close.Glyph = "\uE711";
            tips.SetToolTip(undo, "Put the X-rays back where they were (Ctrl+Z)");
            undoBar.Controls.Add(icon); undoBar.Controls.Add(undoLabel); undoBar.Controls.Add(undo); undoBar.Controls.Add(close);
            undoBar.Resize += (s, e) =>
            {
                close.Location = new Point(undoBar.Width - close.Width, 5);
                undo.Location = new Point(close.Left - undo.Width - 6, 5);
                undoLabel.Width = Math.Max(60, undo.Left - undoLabel.Left - 10);
            };
            if (undoTimer == null) { undoTimer = new Timer { Interval = 30000 }; undoTimer.Tick += (s, e) => { undoTimer.Stop(); if (undoBar != null) undoBar.Visible = false; }; }
            return undoBar;
        }

        // ------------------------------------------------------------------ import
        void ImportFiles()
        {
            using (var d = new OpenFileDialog { Multiselect = true, Title = "Import X-rays", Filter = "X-ray pictures|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.dcm|All files|*.*", InitialDirectory = Directory.Exists(S.KpFolder) ? S.KpFolder : "" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string pid = current != null && !inboxSelected ? current.Id : "";
                int n = 0, bad = 0;
                foreach (var f in d.FileNames)
                {
                    try
                    {
                        if (!ImageLoader.Supported(f)) { bad++; continue; }
                        ImageLoader.Load(f);           // make sure it opens
                        Store.AddImage(f, pid, File.GetLastWriteTime(f), i => i.TakenBy = "");   // imported: who took it isn't known
                        n++;
                    }
                    catch (Exception ex) { bad++; Log.Write("Import failed " + f, ex); }
                }
                MessageBox.Show(this, n + " X-ray(s) imported" + (pid == "" ? " into the Inbox" : " for " + current.Name) + "." + (bad > 0 ? "\n" + bad + " file(s) could not be opened." : ""), "Import");
            }
        }

        void ImportRecent(int days)
        {
            if (!Directory.Exists(S.KpFolder)) { MessageBox.Show(this, "KP Dental's folder was not found: " + S.KpFolder, "Import"); return; }
            Cursor = Cursors.WaitCursor;
            string kpDir = S.KpFolder, dataDir = Store.DataDir;
            DateTime since = days > 0 ? DateTime.Now.AddDays(-days) : DateTime.MinValue;
            Task.Run(() =>
            {
                var found = new List<string>();
                foreach (var f in SafeFiles(kpDir))
                {
                    if (!ImageLoader.Supported(f) || f.IndexOf("thumb", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (f.StartsWith(dataDir, StringComparison.OrdinalIgnoreCase)) continue;
                    try { if (File.GetLastWriteTime(f) < since) continue; } catch { continue; }
                    if (!Store.HasSource(f)) found.Add(f);
                }
                return found;
            }).ContinueWith(t => OnUi(() =>
            {
                Cursor = Cursors.Default;
                if (t.IsFaulted) { MessageBox.Show(this, "Could not read KP Dental's folder: " + t.Exception.GetBaseException().Message, "Import"); return; }
                var found = t.Result;
                if (found.Count == 0) { MessageBox.Show(this, "No new X-rays found in KP Dental's folder.", "Import"); return; }
                if (MessageBox.Show(this, found.Count + " X-ray file(s) found that aren't here yet. Put them in the Inbox?\n\nKP Dental's files are copied, not moved.", "Import", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                int n = 0;
                foreach (var f in found)
                {
                    try { Store.AddImage(f, "", File.GetLastWriteTime(f), i => i.TakenBy = ""); n++; }
                    catch (Exception ex) { Log.Write("Import failed " + f, ex); }
                }
                OpenInbox();
                MessageBox.Show(this, n + " X-ray(s) put in the Inbox. Right-click them to file each to a patient.", "Import");
            }));
        }

        static IEnumerable<string> SafeFiles(string root)
        {
            var dirs = new Stack<string>(); dirs.Push(root);
            while (dirs.Count > 0)
            {
                string d = dirs.Pop();
                string[] files = new string[0], subs = new string[0];
                try { files = Directory.GetFiles(d); subs = Directory.GetDirectories(d); } catch { }
                foreach (var f in files) yield return f;
                foreach (var s in subs) dirs.Push(s);
            }
        }

        // ------------------------------------------------------------------ settings, updates, closing
        SettingsPage setPage;
        bool onSettings;
        SensorState lastSoundState = SensorState.Unknown;

        void BuildSettingsPage()
        {
            // a problem on the settings page must never stop the app from opening
            setPage = new SettingsPage(S);
            setPage.TeachNow = () => OpenTeaching();
            setPage.TurnNow = () => OpenTurning();
            setPage.StyleChanged = () => { QueueRefresh(); if (viewer != null && !viewer.IsDisposed) viewer.Restyle(); };
            setPage.LookChanged = () => QueueRefresh();
            setPage.StudyNow = () => new System.Threading.Thread(Study) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal }.Start();
            setPage.ClinicPageChanged = () => { if (layRail != null) layRail(); if (layoutHead != null) layoutHead(); };
            setPage.AutoChanged = () => { if (autoTgl != null && autoTgl.Checked != S.AutoFile) autoTgl.Checked = S.AutoFile; };
            setPage.ThemeChanged = () => { S.DarkTheme = S.IsDark(); Theme.Palette = S.Palette; Theme.Use(S.IsDark()); Theme.SetZoom(S.UiZoom == 0 ? 100 : S.UiZoom); RebuildUi(); };
            setPage.OpenShots = OpenSensorShots;
            setPage.OpenPutBack = () =>
            {
                string here = !string.IsNullOrWhiteSpace(S.TakenBy) ? S.TakenBy.Trim() : (S.KpUserHere ?? "").Trim();
                using (var f = new PutBackForm(here)) f.ShowDialog(this);
                QueueRefresh();
            };
            setPage.TakeSensor = () => TakeSensor();
            setPage.GiveSensor = () => GiveSensorBack(null);
            setPage.Reconnect = () =>
            {
                if (sensor == null && MakeSensor()) { sensor.Start(); Balloon("Sensor driver found: connecting…"); }
                else if (sensor != null) { sensor.Stop(); sensor.Start(); Balloon("Reconnecting the sensor…"); }
                else { kp.Restart(); Balloon("Looking for KP Dental again…"); }
            };
            setPage.CheckUpdates = () => CheckUpdate(true);
            setPage.MoveProgram = root =>
            {
                try { S.Save(); Assistant.Flush(); } catch { }
                string err;
                if (!Install.MoveProgram(root, out err)) { MessageBox.Show(this, "The program wasn't moved: " + err, "Move the program", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                reallyExit = true; Close();
            };
            setPage.ScreenOpen = () => OpenScreen();
            setPage.ScreenChanged = () =>
            {
                if (Chairside.IsOpen) Chairside.Refresh();
                else if (S.ScreenOn) OpenScreen();
            };
            setPage.FoldersChanged = (oldData, oldKp, oldKpData, oldMirror, recover) => FoldersChanged(oldData, oldKp, oldKpData, oldMirror, recover);
        }

        void OpenSettings()
        {
            if (!onSettings && !Passcode.Check(this)) return;
            LeaveSettings();
            onSettings = true; onHome = false;
            home.Visible = false; page.Visible = false; setPage.Visible = true; setPage.BringToFront();
            rbPatients.Active = false; rbInbox.Active = false; rbSettings.Active = true;
            rbPatients.Invalidate(); rbInbox.Invalidate(); rbSettings.Invalidate();
            setPage.SetStatus(lastState == SensorState.Ready ? Theme.Green : Theme.Grey, sensorLine != null ? sensorLine.Text.TrimStart('●', ' ') : "");
            setPage.Refresh_();
            ShowState(lastState);
        }

        // ------------------------------------------------------------------ patient screen (dental unit monitor)
        void OpenScreen()
        {
            Chairside.Welcome();
            if (Screen.AllScreens.Length < 2) Balloon("Only one screen is connected: the Chairside screen covers this one. Press Esc on it or Shift+F9 to close it.");
        }

        void ToggleScreen()
        {
            if (Chairside.IsOpen) Chairside.Close(); else OpenScreen();
        }

        /// <summary>Chairside screen choices (rail button right-click, the Chairside pill on each page).</summary>
        void ChairMenu(Control at, Point where)
        {
            var m = new ContextMenuStrip();
            m.Items.Add("Show the welcome   (F9)", null, (s, e) => OpenScreen());
            var x = viewer != null && !viewer.IsDisposed && viewer.Visible ? viewer.CurrentImage : null;
            var item = m.Items.Add("Show the X-ray open in the viewer   (U in the viewer)", null, (s, e) => { if (x != null) Chairside.ShowXray(x, Store.GetPatient(x.PatientId), true); });
            item.Enabled = x != null;
            if (current != null && !inboxSelected) m.Items.Add("Greet " + current.Name.Split(' ')[0], null, (s, e) => { OpenScreen(); Chairside.Greet(current); });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Close it   (Shift+F9)", null, (s, e) => Chairside.Close()).Enabled = Chairside.IsOpen;
            m.Items.Add("Chairside settings…", null, (s, e) => { OpenSettings(); setPage.ShowTopic("Chairside screen"); });
            m.Show(at, where);
        }

        Pill MakeChairPill()
        {
            var p = Theme.Btn(Chairside.IsOpen ? "Chairside: on" : "Chairside", null);
            p.Glyph = "\uE7F4"; p.Selected = Chairside.IsOpen; p.AutoWidth(); p.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tips.SetToolTip(p, "Your welcome screen on the dental unit's monitor (F9). Click for choices.");
            p.Click += (s, e) => ChairMenu(p, new Point(0, p.Height));
            return p;
        }

        void ChairsideChanged()
        {
            if (rbScreen != null) { rbScreen.Active = Chairside.IsOpen; rbScreen.Invalidate(); }
            foreach (var p in new[] { chairPill, chairPill2 }) if (p != null) { p.Text = Chairside.IsOpen ? "Chairside: on" : "Chairside"; p.Selected = Chairside.IsOpen; p.AutoWidth(); p.Invalidate(); }
            if (layoutHome != null) layoutHome();
            if (layoutHead != null) layoutHead();
        }

        void OpenStats()
        {
            LeaveSettings();
            onStats = true; onHome = false;
            home.Visible = false; page.Visible = false; statsPage.Visible = true; statsPage.BringToFront();
            rbPatients.Active = false; rbInbox.Active = false; rbStats.Active = true;
            rbPatients.Invalidate(); rbInbox.Invalidate(); rbStats.Invalidate();
            statsPage.Reload();
        }

        void OpenClave()
        {
            LeaveSettings();
            onClave = true; onHome = false;
            home.Visible = false; page.Visible = false; clavePage.Visible = true; clavePage.BringToFront();
            rbPatients.Active = false; rbInbox.Active = false; rbClave.Active = true;
            rbPatients.Invalidate(); rbInbox.Invalidate(); rbClave.Invalidate();
            clavePage.Open();
        }

        /// <summary>The clinic app's page; with a patient, their file there. Which patient new X-rays go to doesn't change, and the page says who it is.</summary>
        void OpenWeb(Patient p)
        {
            if (!S.ClinicPage) return;
            LeaveSettings();
            onWeb = true;
            home.Visible = false; page.Visible = false; rbWeb.Active = true;
            rbPatients.Active = false; rbInbox.Active = false;
            rbPatients.Invalidate(); rbInbox.Invalidate(); rbWeb.Invalidate();
            webPage.Open(p);
        }

        /// <summary>From the clinic app back to the X-rays: the patient that is open, else the patients page.</summary>
        void LeaveWeb() { if (!onWeb) return; if (inboxSelected) OpenInbox(); else if (current != null) OpenPatient(current); else ShowHome(); }

        void LeaveSettings()
        {
            if (onWeb || (webPage != null && webPage.Visible))
            {
                onWeb = false;
                if (webPage != null) webPage.Closed_();
                if (rbWeb != null) { rbWeb.Active = false; rbWeb.Invalidate(); }
            }
            if (onClave || (clavePage != null && clavePage.Visible))
            {
                onClave = false;
                if (clavePage != null) clavePage.Visible = false;
                if (rbClave != null) { rbClave.Active = false; rbClave.Invalidate(); }
            }
            if (onStats || (statsPage != null && statsPage.Visible))
            {
                onStats = false;
                if (statsPage != null) statsPage.Visible = false;
                if (rbStats != null) { rbStats.Active = false; rbStats.Invalidate(); }
            }
            if (!onSettings && (setPage == null || !setPage.Visible)) return;
            onSettings = false;
            if (setPage != null) setPage.Visible = false;
            if (rbSettings != null) { rbSettings.Active = false; rbSettings.Invalidate(); }
        }

        void CountShot()
        {
            S.SensorShots++; S.SaveSoon();
            if (S.Sounds) { try { System.Media.SystemSounds.Exclamation.Play(); } catch { } }
        }

        void FoldersChanged(string oldData, string oldKp, string oldKpData, bool oldMirror, bool recover)
        {
            if (!string.Equals(oldKp, S.KpFolder, StringComparison.OrdinalIgnoreCase)) kp.Restart();
            if (!string.Equals(oldData, S.DataDir, StringComparison.OrdinalIgnoreCase) || !string.Equals(oldKpData ?? "", S.KpDataDir ?? "", StringComparison.OrdinalIgnoreCase) || oldMirror != S.KpMirrorTeeth)
            {
                Store.Open(S.DataDir, S);
                UpdateTitle();
                kp.Restart();
                if (Store.OpenError != null) { MessageBox.Show(this, "KP Dental's data folder can't be used:\n" + Store.OpenError, "Settings"); Store.OpenError = null; }
                else if (Store.Lib.IsKp && !recover) AskRecovery(true);
                current = null; activeSeries = null; ShowReadyFor();
                homeDirty = true;
            }
            if (recover && Store.Lib.IsKp) AskRecovery(true);
        }

        DateTime lastCheck = DateTime.MinValue;
        async void CheckUpdate(bool fromUser)
        {
            lastCheck = DateTime.Now;
            var r = await Updater.CheckAndDownload();
            if (r.State == "ready")
            {
                if (!updateReady) Log.Write("Update " + r.Version + " downloaded; installing as soon as nobody is using the app");
                updateReady = true; updateText = "Update " + r.Version + " ready – installs when the PC is free or at the next start (click to install now)";
                foreach (var l in new[] { updateLink, updateLink2 }) if (l != null) { l.Text = updateText; l.Visible = true; l.BringToFront(); }
                PlaceUpdateLinks();
            }
            else if (fromUser) MessageBox.Show(this, r.Msg, "Updates");
        }

        void InstallUpdate(bool hidden)
        {
            if (Store.SaveError != null && !Store.RetrySaves()) { ShowWarnings(); return; }      // never restart over changes that aren't on the disk
            // the app always opens again by itself after an update, with its window showing
            if (Updater.ApplyPending()) { reallyExit = true; Close(); }
        }

        void Closing_(object sender, FormClosingEventArgs e)
        {
            if (!reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                // keep running by the clock so new X-rays are still filed
                e.Cancel = true;
                if (viewer != null && !viewer.IsDisposed) viewer.Close();
                Hide();
                if (!hintShown) { hintShown = true; Balloon("Still running by the clock, so new X-rays keep being saved. Right-click the icon → Exit to close."); }
                return;
            }
            if (Store.SaveError != null && !Store.RetrySaves() && e.CloseReason != CloseReason.WindowsShutDown &&
                MessageBox.Show(this, "Some changes are not on the disk yet: " + Store.SaveError + "\n\nClosing now loses them. Close anyway?", "Elhattab X-Ray", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            { e.Cancel = true; reallyExit = false; ShowWarnings(); return; }
            if (!reallyExit && updateReady) Updater.ApplyPending();
            kp.Stop();
            if (sensor != null) sensor.Stop();
            tray.Visible = false;
            try { Assistant.Flush(); } catch { }
            Log.Write("App closed");
        }

        /// <summary>The sensor is getting ready or an X-ray is on its way in: never restart for an update now.</summary>
        bool Capturing()
        {
            try
            {
                if (sensor != null && (sensor.State == SensorState.Preparing || sensor.State == SensorState.Captured || sensor.Raw == "busy")) return true;
                return Application.OpenForms.OfType<CaptureToast>().Any(f => f.Visible);
            }
            catch { return true; }
        }

        internal static class Idle
        {
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
            struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
            [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
            public static double Seconds()
            {
                var i = new LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(LASTINPUTINFO)) };
                if (!GetLastInputInfo(ref i)) return 0;
                return unchecked((uint)Environment.TickCount - i.dwTime) / 1000.0;
            }
        }

        /// <summary>Spreads the levels of X-rays saved faint by earlier versions (old files kept), in the background.</summary>
        void FixFaint()
        {
            if (Store.OpenError != null || Levels.Running) return;
            Task.Run(() => { int failed, looked; int n = Levels.FixOld(null, out failed, out looked); return new[] { n, failed, looked }; })
                .ContinueWith(t => OnUi(() =>
                {
                    if (t.IsFaulted) { Log.Write("Faint X-rays", t.Exception); return; }
                    var r = t.Result;
                    S.FaintFix = r[1] == 0 || S.FaintFix >= 2 ? 100 : S.FaintFix + 1; S.Save();
                    if (r[0] > 0)
                    {
                        Balloon(r[0] + " faint X-ray" + (r[0] == 1 ? " is" : "s are") + " now clear in KP Dental and Windows too. The old files are kept (Settings → Images → Faint X-rays).");
                        Store.RaiseChanged();
                    }
                }));
        }

        /// <summary>The "Sync patients" button: one sync with the clinic app now. Patients also sync by themselves every few
        /// minutes and a minute after one changes here, so this is only for "right now". A sync where nothing changed on
        /// either side costs the clinic app almost nothing; presses within 15 seconds of the last one only show the result.</summary>
        void SyncPatientsNow()
        {
            if (syncBtn == null) return;
            if (!ClinicSync.Linked)
            {
                if (MessageBox.Show(this, "This PC isn't linked to the clinic app yet, so its patients can't sync.\n\nOpen Settings → Clinic app to link it with a code from the clinic app?", "Sync patients", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) OpenSettings();
                return;
            }
            if (ClinicSync.Running) { ShowSyncState(); return; }
            if ((DateTime.Now - syncManualAt).TotalSeconds < 15 && (Settings.Current?.ClinicNote ?? "").IndexOf("Failed", StringComparison.Ordinal) != 0)
            { syncFlashUntil = DateTime.Now.AddSeconds(3); ShowSyncState(); return; }
            syncManualAt = DateTime.Now; syncManual = true; ShowSyncState();
            ClinicSync.RunNow().ContinueWith(t => OnUi(() =>
            {
                syncManual = false;
                if (t.Result == null) { syncFlashUntil = DateTime.Now.AddSeconds(4); FillPatients(); }
                ShowSyncState();
                if (t.Result != null && t.Result != "A sync is already running.")
                    MessageBox.Show(this, t.Result + "\n\nElhattab X-Ray tries again by itself in a few minutes.", "Sync patients", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                var w = new Timer { Interval = 4200 }; w.Tick += (s, e) => { w.Stop(); w.Dispose(); ShowSyncState(); }; w.Start();
            }));
        }

        void ShowSyncState()
        {
            if (syncBtn == null) return;
            string text = ClinicSync.Running || syncManual ? "Syncing…" : DateTime.Now < syncFlashUntil ? "Synced ✓" : "Sync patients";
            if (syncBtn.Text != text) { syncBtn.Text = text; syncBtn.Invalidate(); }
            syncBtn.Enabled = !(ClinicSync.Running || syncManual);
            tips.SetToolTip(syncBtn, SyncTip());
        }

        string SyncTip()
        {
            if (!ClinicSync.Linked) return "Sync patients with the clinic app. This PC isn't linked yet: Settings → Clinic app.";
            if (ClinicSync.Running) return "Syncing patients with the clinic app…";
            var S0 = Settings.Current;
            string last = S0 == null || string.IsNullOrEmpty(S0.ClinicLast) ? "No sync yet." : "Last sync " + S0.ClinicLast + ".";
            return "Sync patients with the clinic app now. " + last + "\nPatients also sync by themselves every few minutes, and a minute after you change one here.";
        }

        void Balloon(string msg)
        {
            try { tray.ShowBalloonTip(5000, "Elhattab X-Ray", msg, ToolTipIcon.Info); } catch { }
        }

        // ------------------------------------------------------------------ menus and the keyboard
        void PatientMenu(Control at, Point where)
        {
            if (current == null) return;
            var p = current;
            var m = new ContextMenuStrip();
            m.Items.Add("Edit details…   (F2)", null, (s, e) => EditPatient());
            m.Items.Add("Notes…   (N)", null, (s, e) => EditNotes());
            m.Items.Add((S.IsPinned(p.Id) ? "Unpin" : "Pin to the top") + "   (P)", null, (s, e) => TogglePin());
            if (ClinicSync.Linked) m.Items.Add("Add to schedule…", null, (s, e) => AddToSchedule(p));
            if (S.ClinicPage) m.Items.Add("Open in the clinic app", null, (s, e) => OpenWeb(p));
            if (ClinicSync.Linked) { var sm = new ToolStripMenuItem("Status of today's visit"); StatusItems(sm.DropDownItems, p, null); m.Items.Add(sm); }
            var a = Cases.Active;
            m.Items.Add((a != null && a.PatientId == p.Id ? "Stop the case timer" : "Start the case timer") + "   (Ctrl+T)", null, (s, e) => CaseClick());
            m.Items.Add("Import X-ray files…   (Ctrl+I)", null, (s, e) => ImportFiles());
            m.Items.Add("Select X-rays   (S)", null, (s, e) => { selectMode = true; UpdateSelBar(); });
            m.Items.Add("Greet on the Chairside screen", null, (s, e) => { OpenScreen(); Chairside.Greet(p); });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Delete patient…   (Ctrl+Delete)", null, (s, e) => RemovePatient(p));
            m.Show(at, where);
        }

        List<PatientCard> Cards() { return grid == null ? new List<PatientCard>() : grid.Controls.OfType<PatientCard>().ToList(); }
        List<ThumbCtl> ThumbList() { return thumbs == null ? new List<ThumbCtl>() : thumbs.Controls.OfType<ThumbCtl>().ToList(); }

        void HighlightCard(int i)
        {
            var cards = Cards();
            if (cards.Count == 0) { homeSel = -1; return; }
            i = Math.Max(0, Math.Min(cards.Count - 1, i));
            if (homeSel >= 0 && homeSel < cards.Count) { cards[homeSel].Kb = false; cards[homeSel].Invalidate(); }
            homeSel = i; cards[i].Kb = true; cards[i].Invalidate();
            grid.ScrollControlIntoView(cards[i]);
            if (search.Focused) grid.Focus();
        }

        void HighlightThumb(int i)
        {
            var t = ThumbList();
            if (t.Count == 0) { thumbSel = -1; return; }
            i = Math.Max(0, Math.Min(t.Count - 1, i));
            foreach (var c in t) if (c.Kb) { c.Kb = false; c.Invalidate(); }
            thumbSel = i; t[i].Kb = true; t[i].Invalidate();
            thumbs.ScrollControlIntoView(t[i]);
        }

        static int PerRow(Control first, Control panel) { return first == null ? 1 : Math.Max(1, (panel.ClientSize.Width - 20) / Math.Max(1, first.Width + first.Margin.Horizontal)); }

        /// <summary>Runs a group action on the ticked X-rays, or on the highlighted one when none are ticked.</summary>
        void OnTargets(Action a)
        {
            if (selected.Count > 0) { a(); return; }
            var t = ThumbList();
            if (thumbSel < 0 || thumbSel >= t.Count) return;
            selected.Add(t[thumbSel].Img.Id);
            try { a(); } finally { selected.Clear(); RepaintSelection(); }
        }

        bool HomeKey(Keys k)
        {
            var cards = Cards();
            bool typing = search.Focused;
            int per = PerRow(cards.FirstOrDefault(), grid);
            switch (k)
            {
                case Keys.Down: HighlightCard(homeSel < 0 ? 0 : homeSel + per); return true;
                case Keys.Up: if (homeSel < per) { if (homeSel >= 0) { cards[homeSel].Kb = false; cards[homeSel].Invalidate(); } homeSel = -1; search.Focus(); } else HighlightCard(homeSel - per); return true;
                case Keys.Right: if (typing && search.Text != "" && homeSel < 0) return false; HighlightCard(homeSel + 1); return true;
                case Keys.Left: if (typing && homeSel < 0) return false; HighlightCard(homeSel - 1); return true;
                case Keys.Home: if (typing) return false; HighlightCard(0); return true;
                case Keys.End: if (typing) return false; HighlightCard(cards.Count - 1); return true;
                case Keys.PageDown: HighlightCard(homeSel + per * 3); return true;
                case Keys.PageUp: HighlightCard(homeSel - per * 3); return true;
                case Keys.Enter:
                    if (homeSel >= 0 && homeSel < cards.Count) { OpenPatient(cards[homeSel].P); return true; }
                    return false;
            }
            if (homeSel < 0 || homeSel >= cards.Count) return false;
            var p = cards[homeSel].P;
            switch (k)
            {
                case Keys.Apps: case Keys.Shift | Keys.F10: ShowCardMenu(cards[homeSel], new Point(30, 30)); return true;
                case Keys.F2: using (var f = new PatientCardForm(Store.GetPatient(p.Id) ?? p)) if (f.ShowDialog(this) == DialogResult.OK) FillPatients(); return true;
                case Keys.Delete: if (typing) return false; RemovePatient(p); return true;
                case Keys.P: if (typing) return false; S.Pin(p.Id, !S.IsPinned(p.Id)); FillPatients(); return true;
            }
            return false;
        }

        bool PageKey(Keys k)
        {
            var t = ThumbList();
            int per = PerRow(t.FirstOrDefault(), thumbs);
            switch (k)
            {
                case Keys.Right: HighlightThumb(thumbSel + 1); return true;
                case Keys.Left: HighlightThumb(thumbSel - 1); return true;
                case Keys.Down: HighlightThumb(thumbSel < 0 ? 0 : thumbSel + per); return true;
                case Keys.Up: HighlightThumb(thumbSel - per); return true;
                case Keys.Home: HighlightThumb(0); return true;
                case Keys.End: HighlightThumb(t.Count - 1); return true;
                case Keys.Enter: if (t.Count > 0) OpenViewer(t[Math.Max(0, Math.Min(t.Count - 1, thumbSel))].Img.Id); return true;
                case Keys.Space: if (thumbSel >= 0 && thumbSel < t.Count) { var id = t[thumbSel].Img.Id; if (!selected.Remove(id)) selected.Add(id); lastClicked = id; RepaintSelection(); } return true;
                case Keys.Back: ShowHome(); return true;
                case Keys.F2: EditPatient(); return true;
                case Keys.N: EditNotes(); return true;
                case Keys.P: TogglePin(); return true;
                case Keys.S: selectMode = !selectMode; if (!selectMode) ClearSelection(); UpdateSelBar(); return true;
                case Keys.Control | Keys.T: CaseClick(); return true;
                case Keys.Control | Keys.I: ImportFiles(); return true;
                case Keys.Control | Keys.Z: if (CanUndoMove) { UndoMove(); return true; } return false;
                case Keys.Control | Keys.Delete: if (current != null && !inboxSelected) RemovePatient(current); return true;
                case Keys.Delete: OnTargets(BulkRemove); return true;
                case Keys.R: OnTargets(() => BulkTurn(90)); return true;
                case Keys.Shift | Keys.R: OnTargets(() => BulkTurn(-90)); return true;
                case Keys.T: OnTargets(BulkTeeth); return true;
                case Keys.M: OnTargets(BulkMove); return true;
                case Keys.X: OnTargets(BulkExport); return true;
                case Keys.Apps: case Keys.Shift | Keys.F10:
                    if (thumbSel >= 0 && thumbSel < t.Count) thumbMenu.Show(t[thumbSel], new Point(30, 30));
                    else if (current != null) PatientMenu(lName, new Point(0, lName.Height));
                    return true;
            }
            return false;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (onWeb && webPage != null && webPage.ContainsFocus && k != (Keys.Control | Keys.D1) && k != (Keys.Control | Keys.D2) && k != (Keys.Control | Keys.D3) && k != (Keys.Control | Keys.D4) && k != Keys.F9 && k != (Keys.Shift | Keys.F9))
                return base.ProcessCmdKey(ref msg, k);                                     // keys belong to the clinic page (numbers typed there never start the case timer)
            // anywhere
            switch (k)
            {
                case Keys.Control | Keys.F1: ShowHelp(); return true;
                case Keys.F1: case Keys.Control | Keys.OemQuestion: Shortcuts.Show(this); return true;
                case Keys.Shift | Keys.OemQuestion: if (Shortcuts.Typing(this)) break; Shortcuts.Show(this); return true;
                case Keys.F9: OpenScreen(); return true;
                case Keys.Control | Keys.J: Hataba.Toggle(); return true;
                case Keys.Control | Keys.Shift | Keys.J: if (hataba != null && Hataba.On) hataba.OpenChat(); return true;
                case Keys.Control | Keys.Shift | Keys.F: OrientFix.Toggle(this); Balloon(OrientFix.On ? "Hataba fixes turned and mirrored X-rays again." : "Hataba stopped fixing X-rays. Ctrl+Shift+F starts him again."); return true;
                case Keys.Shift | Keys.F9: Chairside.Close(); return true;
                case Keys.F6: case Keys.F7: case Keys.F8: CaseKey(k); return true;
                case Keys.F5: RefreshNow(); return true;
                case Keys.Control | Keys.D1: ShowHome(); return true;
                case Keys.Control | Keys.D2: OpenInbox(); return true;
                case Keys.Control | Keys.D3: OpenStats(); return true;
                case Keys.Control | Keys.D5: if (S.ClinicPage) { OpenWeb(null); return true; } break;
                case Keys.Control | Keys.D4: case Keys.Control | Keys.Oemcomma: OpenSettings(); return true;
                case Keys.Control | Keys.D: S.ThemeMode = Theme.Dark ? 0 : 1; S.DarkTheme = S.ThemeMode == 1; S.Save(); Theme.Palette = S.Palette; Theme.Use(S.IsDark()); RebuildUi(); return true;
            }
            if (k == (Keys.Control | Keys.F) || k == (Keys.Control | Keys.K)) { ShowHome(); search.Focus(); search.SelectAll(); return true; }
            if (k == Keys.Escape && (selected.Count > 0 || selectMode) && page != null && page.Visible) { selectMode = false; ClearSelection(); return true; }
            if (k == Keys.Escape && !onHome && !(ActiveControl is TextBox)) { ShowHome(); return true; }
            if (k == Keys.Escape && onHome && search.Focused && search.Text != "") { search.Text = ""; return true; }
            if (k == (Keys.Control | Keys.N)) { NewPatient(); return true; }
            if (k == (Keys.Control | Keys.A) && page != null && page.Visible && !(ActiveControl is TextBox)) { SelectAll(); return true; }
            if (onHome && home.Visible && (ActiveControl == null || ActiveControl == search || !(ActiveControl is TextBox)) && HomeKey(k)) return true;
            Keys ck; if (page != null && page.Visible && !(ActiveControl is TextBox) && Cases.PadKey(k, msg.LParam, out ck)) { if (ck != Keys.None) CaseKey(ck); return true; }
            if (page != null && page.Visible && !(ActiveControl is TextBox) && PageKey(k)) return true;
            return base.ProcessCmdKey(ref msg, k);
        }

        /// <summary>Start typing anywhere on the patients page to search.</summary>
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (onHome && home.Visible && !(ActiveControl is TextBox) && !char.IsControl(e.KeyChar) && e.KeyChar != ' ')
            {
                search.Focus(); search.Text += e.KeyChar; search.SelectionStart = search.Text.Length; e.Handled = true;
                return;
            }
            base.OnKeyPress(e);
        }
    }
}
