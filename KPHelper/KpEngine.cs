using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace KPSensorHelper
{
    /// <summary>Watches KP Dental on a background thread: keeps the sensor open, shows new X-rays
    /// full screen and clears the 6-image view. Never deletes anything.</summary>
    public class KpEngine
    {
        readonly Settings S;
        public event Action<string, bool> Notify;          // message, important
        public event Action<string> StatusChanged;

        public KpEngine(Settings s) { S = s; }

        readonly object gate = new object();               // one UI action at a time (worker vs. menu/shortcut)
        Thread worker;
        volatile bool stop;
        public string Status { get; private set; } = "Starting";

        // sensor button
        AutomationElement btn;
        int pressCount; DateTime lastPress = DateTime.MinValue, lastScan = DateTime.MinValue, lastAppStart = DateTime.MinValue;

        // thumbnails
        AutomationElement container; DateTime lastContainerScan = DateTime.MinValue;
        int lastCount = -1;
        int shownSinceClear;                                // fallback count when Windows can't count thumbnails
        DateTime lastNewImage = DateTime.MinValue, lastClear = DateTime.MinValue;
        DateTime lastSawClose = DateTime.MinValue, pendingNewAt = DateTime.MinValue;
        DateTime lastArm = DateTime.MinValue;
        volatile int fileEvents; DateTime lastFileEvent = DateTime.MinValue;
        FileSystemWatcher watcher;
        public DateTime LastNewImage { get { return lastNewImage; } }

        static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".dcm", ".raw" };

        // tab tracking (so the helper always knows which tab to go back to)
        Tab lastKnownTab = Tab.Patient;                    // KP Dental opens on Patient
        volatile bool selfNav;                             // true while the helper itself is clicking tabs
        System.Drawing.Rectangle kpRect; double kpScale = 1.0;
        DateTime lastTabRead = DateTime.MinValue, lastBtnRead = DateTime.MinValue;
        bool armUseless; int armFails;
        const string SensorAutoId = "MainInterface.widget_maininterface_interface.PatientInterface.PatientInterfaceAcquisition.widget_9.pushButton_collection_2";

        public void Start()
        {
            // a "newest X-ray" spot taught on the Acquisition tab is wrong (the list is on the Viewer tab): forget it
            if (S.Thumb != null && S.Thumb.Mode != 0 && (S.Thumb.ContainerClass ?? "").IndexOf("Acquisition", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Log.Write("Forgetting the newest X-ray spot taught on the Acquisition tab; using the Viewer's top thumbnail");
                S.Thumb = new ThumbInfo(); S.Save();
            }
            StartWatcher();
            worker = new Thread(Loop) { IsBackground = true, Name = "KP engine" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
            new Thread(TrackClicks) { IsBackground = true, Name = "KP tab clicks" }.Start();
        }

        /// <summary>Remembers which KP Dental tab you click, so the helper can bring you back to it.</summary>
        void TrackClicks()
        {
            bool down = false;
            while (!stop)
            {
                bool now = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
                if (now && !down && !selfNav)
                {
                    try
                    {
                        var r = kpRect; double k = kpScale;
                        Native.POINT p; Native.GetCursorPos(out p);
                        if (r.Width > 0 && r.Contains(p.X, p.Y) && p.Y - r.Y < 70 * k)
                        {
                            int cx = r.X + r.Width / 2, best = -1; double bd = 65 * k;
                            for (int i = 0; i < TabIconX.Length; i++)
                            {
                                double d = Math.Abs(p.X - (cx + TabIconX[i] * k));
                                if (d < bd) { bd = d; best = i; }
                            }
                            if (best >= 0) lastKnownTab = (Tab)best;
                        }
                    }
                    catch { }
                }
                down = now;
                Thread.Sleep(25);
            }
        }

        public void Stop() { stop = true; try { if (watcher != null) watcher.Dispose(); } catch { } }

        void SetStatus(string s)
        {
            if (s == Status) return;
            Status = s; Log.Write(s);
            var h = StatusChanged; if (h != null) h(s);
        }

        void Say(string msg, bool important = false) { Log.Write(msg); var h = Notify; if (h != null) h(msg, important); }

        // ------------------------------------------------------------------ helpers
        static string Clean(string s) { return (s ?? "").Replace("&", "").Trim(); }

        Process[] KpProcesses() { try { return Process.GetProcessesByName(S.ProcessName); } catch { return new Process[0]; } }

        List<AutomationElement> KpWindows()
        {
            var list = new List<AutomationElement>();
            foreach (var p in KpProcesses())
            {
                try
                {
                    var c = new PropertyCondition(AutomationElement.ProcessIdProperty, p.Id);
                    foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children, c)) list.Add(w);
                }
                catch { }
            }
            return list;
        }

        AutomationElement mainWin;

        /// <summary>KP Dental's main window. Remembered, so a full-screen viewer window isn't mistaken for it.</summary>
        AutomationElement MainWindow()
        {
            if (mainWin != null)
            {
                try { var r = mainWin.Current.BoundingRectangle; if (!r.IsEmpty) return mainWin; } catch { }
                mainWin = null;
            }
            var wins = KpWindows();
            AutomationElement best = null; double area = 0;
            foreach (var w in wins)
            {
                try
                {
                    var r = w.Current.BoundingRectangle;
                    if (r.IsEmpty) continue;
                    if (r.Width * r.Height > area) { area = r.Width * r.Height; best = w; }
                }
                catch { }
            }
            if (wins.Count == 1) mainWin = best;
            return best;
        }

        bool IsKpPid(int pid) { return pid != 0 && KpProcesses().Any(p => p.Id == pid); }

        AutomationElement FindByName(AutomationElement root, ControlType type, string name, bool prefix = false)
        {
            if (root == null || string.IsNullOrEmpty(name)) return null;
            try
            {
                double top = root.Current.BoundingRectangle.Y;
                var c = new PropertyCondition(AutomationElement.ControlTypeProperty, type);
                foreach (AutomationElement el in root.FindAll(TreeScope.Descendants, c))
                {
                    var cur = el.Current;
                    if (cur.IsOffscreen) continue;
                    if (cur.BoundingRectangle.Y - top < 90) continue;          // skip the window's own title-bar buttons
                    string n = Clean(cur.Name);
                    if (prefix ? n.StartsWith(name, StringComparison.OrdinalIgnoreCase) : string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                        return el;
                }
            }
            catch { }
            return null;
        }

        static void Press(AutomationElement el)
        {
            object p;
            if (el.TryGetCurrentPattern(InvokePattern.Pattern, out p)) { ((InvokePattern)p).Invoke(); return; }
            if (el.TryGetCurrentPattern(TogglePattern.Pattern, out p)) { ((TogglePattern)p).Toggle(); return; }
            var pt = el.GetClickablePoint();
            Native.Click((int)pt.X, (int)pt.Y);
        }

        /// <summary>Real mouse click on KP Dental only: brings it to the front and checks nothing covers the spot.</summary>
        bool SafeClick(AutomationElement win, int x, int y)
        {
            try
            {
                var h = new IntPtr(win.Current.NativeWindowHandle);
                Native.BringToFront(h);
                Thread.Sleep(250);
                if (!IsKpPid(Native.ProcessAt(x, y))) { Log.Write("Click skipped: another window covers KP Dental at " + x + "," + y); return false; }
                Native.Click(x, y);
                return true;
            }
            catch (Exception ex) { Log.Write("Click failed", ex); return false; }
        }

        // ------------------------------------------------------------------ main loop
        void Loop()
        {
            Log.Write("Engine started");
            while (!stop)
            {
                try
                {
                    lock (gate)
                    {
                        RememberTab();
                        SensorTick();
                        ImagesTick();
                    }
                }
                catch (Exception ex) { btn = null; container = null; Log.Write("Engine error", ex); }
                Thread.Sleep(400);
            }
        }

        void RememberTab()
        {
            if ((DateTime.Now - lastTabRead).TotalSeconds < 1) return;
            lastTabRead = DateTime.Now;
            var w = MainWindow();
            if (w == null) { kpRect = System.Drawing.Rectangle.Empty; return; }
            try { kpRect = Frame(w); kpScale = Scale(w); } catch { }
            if (selfNav) return;
            var t = ActiveTab(w);
            if (t != Tab.None) lastKnownTab = t;
        }

        // ------------------------------------------------------------------ 1. keep the sensor open
        string ReadButton()
        {
            if (btn == null) return null;
            try { return Clean(btn.Current.Name); }              // read it even while another tab is showing
            catch { btn = null; return null; }
        }

        bool BtnHidden() { try { return btn != null && btn.Current.IsOffscreen; } catch { return false; } }

        /// <summary>Looks the sensor button up by its exact id (much lighter on KP Dental than walking every control).</summary>
        AutomationElement FindSensorButtonFast(AutomationElement win)
        {
            try
            {
                var el = win.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, SensorAutoId));
                if (el != null) return el;
            }
            catch { }
            return FindSensorButton(win);
        }

        /// <summary>The sensor's Open/Close button on the Acquisition page. Found even while another tab
        /// is showing (Qt keeps the page alive), so the sensor works whichever tab you are on.</summary>
        AutomationElement FindSensorButton(AutomationElement win)
        {
            AutomationElement hidden = null;
            try
            {
                double top = win.Current.BoundingRectangle.Y;
                var c = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
                foreach (AutomationElement el in win.FindAll(TreeScope.Descendants, c))
                {
                    var cur = el.Current;
                    string n = Clean(cur.Name);
                    if (!string.Equals(n, S.OpenName, StringComparison.OrdinalIgnoreCase) && !string.Equals(n, S.OpenedName, StringComparison.OrdinalIgnoreCase)) continue;
                    string id = cur.AutomationId ?? "";
                    if (id.IndexOf("DiagnoseInterface", StringComparison.Ordinal) >= 0) continue;          // Viewer page
                    if (!cur.IsOffscreen)
                    {
                        if (cur.BoundingRectangle.Y - top < 90) continue;                              // window's own title-bar buttons
                        return el;
                    }
                    if (hidden == null && id.IndexOf("widget_maininterface_interface", StringComparison.Ordinal) >= 0) hidden = el;
                }
            }
            catch { }
            return hidden;
        }

        static bool Is(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        void SensorTick()
        {
            if (btn != null && (DateTime.Now - lastBtnRead).TotalSeconds < 1) return;   // reading KP Dental once a second is enough
            lastBtnRead = DateTime.Now;
            string name = ReadButton();
            if (name == null)
            {
                var win = MainWindow();
                if (win == null) { KpClosed(); return; }
                if ((DateTime.Now - lastScan).TotalSeconds < 10) return;           // searching KP Dental is slow for it, so not often
                lastScan = DateTime.Now;
                btn = FindSensorButtonFast(win);
                if (btn == null)
                {
                    // KP Dental only creates the sensor button once Acquisition has been opened:
                    // open it, switch the sensor on, and go back to the tab you were on.
                    SetStatus(S.KeepSensorOpen ? "Sensor not ready - opening Acquisition" : "Sensor button not found (open Acquisition once)");
                    if (S.KeepSensorOpen) ArmSensor(win);
                    return;
                }
                try { Log.Write("Sensor button: " + btn.Current.AutomationId + (btn.Current.IsOffscreen ? " (on a hidden tab)" : "")); } catch { }
                mainWin = win;
                name = ReadButton();
            }
            if (name == null) return;

            if (Is(name, S.OpenedName)) { SetStatus(BtnHidden() ? "Sensor open (another tab showing)" : "Sensor open"); pressCount = 0; armFails = 0; lastSawClose = DateTime.Now; return; }
            if (!Is(name, S.OpenName)) { btn = null; return; }

            // KP Dental closes the sensor after each X-ray: "Close" turning into "Open" means an X-ray was just taken.
            if (lastSawClose != DateTime.MinValue && (DateTime.Now - lastSawClose).TotalSeconds < 10)
            {
                lastSawClose = DateTime.MinValue;
                pendingNewAt = DateTime.Now;
                Log.Write("Sensor closed after an X-ray");
            }

            if (!S.KeepSensorOpen) { SetStatus("Sensor closed (auto-open is off)"); return; }
            bool enabled; try { enabled = btn.Current.IsEnabled; } catch { btn = null; return; }
            if (!enabled) { SetStatus("Open button greyed out (sensor unplugged?)"); return; }

            if (BtnHidden())
            {
                // Another tab is showing. Don't press hidden buttons (that made KP Dental lag): visit Acquisition
                // briefly when nobody is using the PC, then come straight back.
                if (armUseless) { SetStatus("Sensor closed - it opens when you go to Acquisition"); return; }
                SetStatus("Sensor closed (another tab showing)");
                var w = MainWindow(); if (w != null) ArmSensor(w);
                return;
            }

            if (pressCount >= 3) { SetStatus("Sensor did not open after 3 tries"); return; }
            if ((DateTime.Now - lastPress).TotalSeconds < 6) return;   // the sensor needs ~4 s to open; don't interrupt it
            pressCount++; lastPress = DateTime.Now;
            try { Press(btn); }
            catch (Exception ex) { Log.Write("Could not press Open", ex); return; }
            Log.Write("Pressed Open #" + pressCount);
            SetStatus("Opening sensor");
        }

        void KpClosed()
        {
            btn = null; container = null; lastCount = -1; mainWin = null; armUseless = false; armFails = 0; lastKnownTab = Tab.Patient;
            if (!S.StartKpIfClosed || (DateTime.Now - lastAppStart).TotalSeconds < 30) { SetStatus("KP Dental is closed"); return; }
            if (KpProcesses().Length > 0) { SetStatus("Waiting for KP Dental window"); return; }
            lastAppStart = DateTime.Now;
            try
            {
                if (File.Exists(S.ServerExe) && Process.GetProcessesByName(S.ServerProcess).Length == 0)
                {
                    Process.Start(new ProcessStartInfo(S.ServerExe) { WorkingDirectory = Path.GetDirectoryName(S.ServerExe) });
                    Thread.Sleep(4000);
                }
                if (File.Exists(S.AppExe))
                {
                    Process.Start(new ProcessStartInfo(S.AppExe) { WorkingDirectory = Path.GetDirectoryName(S.AppExe) });
                    SetStatus("Starting KP Dental");
                }
            }
            catch (Exception ex) { Log.Write("Could not start KP Dental", ex); }
        }

        /// <summary>Menu / shortcut: press Open now even if auto-open is off.</summary>
        public void OpenSensorNow()
        {
            lock (gate)
            {
                var win = MainWindow();
                var b = win == null ? null : FindByName(win, ControlType.Button, S.OpenName);
                if (b == null) { Say("No Open button on screen. Go to the Acquisition tab (or the sensor is already open).", true); return; }
                Press(b); pressCount = 1; lastPress = DateTime.Now;
            }
        }

        // ------------------------------------------------------------------ 2. new X-ray -> full screen, 3. clear when full
        void StartWatcher()
        {
            try
            {
                if (!Directory.Exists(S.WatchFolder)) return;
                watcher = new FileSystemWatcher(S.WatchFolder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName };
                watcher.Created += (s, e) =>
                {
                    string ext = Path.GetExtension(e.FullPath).ToLowerInvariant();
                    if (Array.IndexOf(ImageExt, ext) < 0) return;
                    if (e.FullPath.IndexOf("thumb", StringComparison.OrdinalIgnoreCase) >= 0) return;
                    if ((DateTime.Now - lastFileEvent).TotalSeconds < 3) return;   // one X-ray can write several files
                    lastFileEvent = DateTime.Now;
                    fileEvents++;
                };
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) { Log.Write("Cannot watch " + S.WatchFolder, ex); }
        }

        AutomationElement FindContainer(AutomationElement win)
        {
            var t = S.Thumb;
            if (t.Mode != 1 || win == null) return null;
            try
            {
                var wr = win.Current.BoundingRectangle;
                var type = ControlType.LookupById(t.ContainerType);
                if (type == null) return null;
                AutomationElement best = null; double bestD = double.MaxValue;
                foreach (AutomationElement el in win.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, type)))
                {
                    var c = el.Current;
                    if (!string.IsNullOrEmpty(t.ContainerAutoId) && c.AutomationId != t.ContainerAutoId) continue;
                    if (string.IsNullOrEmpty(t.ContainerAutoId) && c.ClassName != t.ContainerClass) continue;
                    var r = c.BoundingRectangle; if (r.IsEmpty) continue;
                    double dx = (r.X + r.Width / 2 - wr.X) - t.ContainerRelX, dy = (r.Y + r.Height / 2 - wr.Y) - t.ContainerRelY;
                    double d = dx * dx + dy * dy;
                    if (d < bestD) { bestD = d; best = el; }
                }
                return best;
            }
            catch { return null; }
        }

        List<AutomationElement> Thumbnails(AutomationElement cont)
        {
            var list = new List<AutomationElement>();
            if (cont == null) return list;
            var type = ControlType.LookupById(S.Thumb.ItemType);
            var w = TreeWalker.ControlViewWalker;
            var ch = w.GetFirstChild(cont);
            while (ch != null)
            {
                try { if (type == null || ch.Current.ControlType == type) list.Add(ch); } catch { }
                ch = w.GetNextSibling(ch);
            }
            return list;
        }

        /// <summary>-1 if Windows can't count the thumbnails.</summary>
        int CountThumbs(AutomationElement win)
        {
            if (S.Thumb.Mode != 1) return -1;
            try
            {
                if (container != null) { var _ = container.Current.BoundingRectangle; }
            }
            catch { container = null; }
            if (container == null)
            {
                if ((DateTime.Now - lastContainerScan).TotalSeconds < 1) return -1;
                lastContainerScan = DateTime.Now;
                container = FindContainer(win);
                if (container == null) return -1;
            }
            try { return Thumbnails(container).Count; } catch { container = null; return -1; }
        }

        bool ViewerOpen()
        {
            return S.Thumb.ViewerIsWindow && KpWindows().Count > 1;
        }

        void ImagesTick()
        {
            var win = MainWindow();
            if (win == null) return;

            if (fileEvents > 0)
            {
                fileEvents = 0;
                // a new image file while the sensor was recently open = an X-ray (covers the case where the button flip was missed)
                if (pendingNewAt == DateTime.MinValue && (DateTime.Now - lastNewImage).TotalSeconds > 8 && (DateTime.Now - lastPress).TotalSeconds < 600)
                    pendingNewAt = DateTime.Now;
            }
            bool isNew = false;
            if (pendingNewAt != DateTime.MinValue && (DateTime.Now - pendingNewAt).TotalSeconds >= 1.5)   // give KP Dental time to save it
            {
                pendingNewAt = DateTime.MinValue;
                isNew = true;
            }
            if (!isNew || (DateTime.Now - lastNewImage).TotalSeconds < 8) return;

            lastNewImage = DateTime.Now;
            Log.Write("New X-ray detected");
            if (S.FullScreenNew) ShowNewest(win, false);
        }

        // ------------------------------------------------------------------ KP Dental layout (measured on the X-ray PC, 1920x1080)
        // Positions and colours instead of searching KP Dental's window: searching makes KP Dental lag.
        double Scale(AutomationElement win)
        {
            try { int d = Native.DpiOf(new IntPtr(win.Current.NativeWindowHandle)); return d > 0 ? d / 96.0 : 1.0; } catch { return 1.0; }
        }

        enum Tab { Patient = 0, Acquisition = 1, Viewer = 2, Report = 3, Gallery = 4, Setting = 5, None = -1 }
        static readonly int[] TabIconX = { -217, -77, 63, 202, 342, 482 };       // from the window's centre

        /// <summary>Visible part of KP Dental's window (a maximised window pokes a few pixels off screen).</summary>
        System.Drawing.Rectangle Frame(AutomationElement win)
        {
            var r = win.Current.BoundingRectangle;
            var rect = new System.Drawing.Rectangle((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
            var scr = System.Windows.Forms.Screen.FromRectangle(rect).Bounds;
            return System.Drawing.Rectangle.Intersect(rect, scr);
        }

        System.Drawing.Point TabPoint(AutomationElement win, Tab t, bool icon)
        {
            var f = Frame(win); double k = Scale(win);
            int cx = f.X + f.Width / 2 + (int)(TabIconX[(int)t] * k);
            return new System.Drawing.Point(cx, f.Y + (int)((icon ? 28 : 36) * k));
        }

        /// <summary>The selected tab has a red icon.</summary>
        Tab ActiveTab(AutomationElement win)
        {
            try
            {
                double k = Scale(win);
                for (int i = 0; i < TabIconX.Length; i++)
                {
                    var p = TabPoint(win, (Tab)i, true);
                    int red = 0;
                    foreach (var d in new[] { new[] { -14, -10 }, new[] { 14, -10 }, new[] { -14, 10 }, new[] { 14, 10 }, new[] { 0, -15 } })
                        if (Native.IsRed(p.X + (int)(d[0] * k), p.Y + (int)(d[1] * k))) red++;
                    if (red >= 2) return (Tab)i;
                }
            }
            catch { }
            return Tab.None;
        }

        bool OnViewer(AutomationElement win) { return ActiveTab(win) == Tab.Viewer; }

        bool GoToTab(AutomationElement win, Tab t)
        {
            if (ActiveTab(win) == t) return true;
            var p = TabPoint(win, t, false);
            if (!SafeClick(win, p.X, p.Y)) return false;
            lastKnownTab = t;
            for (int i = 0; i < 16; i++) { Thread.Sleep(200); if (ActiveTab(win) == t) return true; }
            Log.Write(t + " tab did not open");
            return false;
        }

        /// <summary>Clicks a tab. True once the click went in (confirmed by the red icon when it can be seen).</summary>
        bool ClickTab(AutomationElement win, Tab t)
        {
            var p = TabPoint(win, t, false);
            if (!SafeClick(win, p.X, p.Y)) return false;
            for (int i = 0; i < 15; i++) { Thread.Sleep(200); if (ActiveTab(win) == t) return true; }
            Log.Write(t + " tab clicked (could not confirm by colour)");
            return true;
        }

        /// <summary>Goes back to the tab you were on. Tries twice; clicking a tab that is already open does nothing.</summary>
        void ReturnToTab(AutomationElement win, Tab t)
        {
            if (t == Tab.None || t == Tab.Acquisition) return;
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                var p = TabPoint(win, t, false);
                SafeClick(win, p.X, p.Y);
                for (int i = 0; i < 15; i++)
                {
                    Thread.Sleep(200);
                    var now = ActiveTab(win);
                    if (now == t) { Log.Write("Back on " + t); return; }
                    if (now == Tab.None && attempt == 2) { Log.Write("Back on " + t + " (could not confirm by colour)"); return; }
                }
            }
            Log.Write("Could not confirm going back to " + t);
        }

        /// <summary>Opens Acquisition, switches the sensor on, then ALWAYS returns to the tab you were on.</summary>
        void ArmSensor(AutomationElement win)
        {
            if ((DateTime.Now - lastArm).TotalSeconds < 45) return;
            if (armFails >= 3) { SetStatus("Couldn't switch the sensor on by itself - open Acquisition"); return; }
            if (Native.IdleSeconds() < 3) return;                                  // never move KP Dental while you're using the mouse/keyboard
            if ((DateTime.Now - lastNewImage).TotalSeconds < 10) return;           // let you look at a new X-ray first
            lastArm = DateTime.Now;

            var was = ActiveTab(win);
            if (was == Tab.None) was = lastKnownTab;
            Log.Write("Switching the sensor on (you were on " + was + ")");
            bool moved = false, ready = false;
            selfNav = true;
            try
            {
                if (was != Tab.Acquisition)
                {
                    if (!ClickTab(win, Tab.Acquisition)) { armFails++; return; }
                    moved = true;
                }
                for (int i = 0; i < 12 && (btn == null || ReadButton() == null); i++) { Thread.Sleep(400); btn = FindSensorButtonFast(win); }
                if (btn == null) { Log.Write("Sensor button not found on Acquisition"); armFails++; return; }
                mainWin = win;
                if (Is(ReadButton(), S.OpenName))
                {
                    try { Press(btn); lastPress = DateTime.Now; pressCount = 1; } catch (Exception ex) { Log.Write("Could not press Open", ex); }
                    for (int i = 0; i < 20; i++)                                       // the sensor needs ~4 s
                    {
                        Thread.Sleep(400);
                        if (Is(ReadButton(), S.OpenedName)) break;
                    }
                }
                ready = Is(ReadButton(), S.OpenedName);
                Log.Write(ready ? "Sensor is ready" : "Sensor did not get ready");
                if (ready) { lastSawClose = DateTime.Now; pressCount = 0; armFails = 0; } else armFails++;
            }
            catch (Exception ex) { Log.Write("Switching the sensor on failed", ex); armFails++; }
            finally
            {
                if (moved) ReturnToTab(win, was);                                  // whatever happened above
                selfNav = false;
            }
            if (moved && ready)
            {
                Thread.Sleep(1500);
                if (Is(ReadButton(), S.OpenedName)) Log.Write("Sensor still ready on " + was);
                else
                {
                    armUseless = true;   // don't keep flipping tabs for nothing
                    Log.Write("KP Dental switches the sensor off when you leave Acquisition: it will be opened when you go to Acquisition instead");
                }
            }
        }

        bool GoToViewer(AutomationElement win)
        {
            // pass through Acquisition: it reloads the Viewer's image list and lets us switch the sensor back on
            if (GoToTab(win, Tab.Acquisition))
            {
                Thread.Sleep(300);
                if (S.KeepSensorOpen && btn != null && string.Equals(ReadButton(), S.OpenName, StringComparison.OrdinalIgnoreCase))
                {
                    try { Press(btn); lastPress = DateTime.Now; Log.Write("Pressed Open on the way to Viewer"); } catch { }
                }
            }
            return GoToTab(win, Tab.Viewer);
        }

        /// <summary>Newest X-ray = top thumbnail in the Viewer's left list. Clicks the picture, far above its bin icon.</summary>
        bool ClickTopThumbnail(AutomationElement win)
        {
            var f = Frame(win); double k = Scale(win);
            int x = f.X + (int)(190 * k), y = f.Y + (int)(150 * k);
            return SafeClick(win, x, y);
        }

        /// <summary>Opens the Viewer tab and shows the newest X-ray big. Clears first when the view is full.</summary>
        public bool ShowNewest(AutomationElement win, bool fromUser)
        {
            if (win == null) win = MainWindow();
            if (win == null) { if (fromUser) Say("KP Dental is not open.", true); return false; }
            if (!GoToViewer(win)) { if (fromUser) Say("Couldn't open the Viewer tab.", true); return false; }
            Thread.Sleep(1200);                                             // let the image list load
            if (!OnViewer(win)) return false;                               // never click the left list on another tab (it's the patient list there)

            if (S.AutoClear && shownSinceClear >= S.ImageLimit) { ClearView(win, false); Thread.Sleep(500); }

            bool ok;
            var t = S.Thumb;
            if (t.Mode == 2)
            {
                var wr = win.Current.BoundingRectangle;
                ok = SafeClick(win, (int)(wr.X + t.ClickRelX), (int)(wr.Y + t.ClickRelY));
            }
            else ok = ClickTopThumbnail(win);
            if (ok) { shownSinceClear++; Log.Write("Opened newest X-ray in Viewer (" + shownSinceClear + " shown since clear)"); }
            return ok;
        }

        public void ShowNewestNow() { lock (gate) { ShowNewest(null, true); } }

        /// <summary>Presses KP Dental's Clear button (Viewer toolbar). Clear only hides images from the view; they stay saved.</summary>
        public bool ClearView(AutomationElement win, bool fromUser)
        {
            if (win == null) win = MainWindow();
            if (win == null) { if (fromUser) Say("KP Dental is not open.", true); return false; }
            if (!OnViewer(win)) { if (fromUser) Say("Clear is on the Viewer tab. Open Viewer first.", true); return false; }
            var c = S.Clear; var f = Frame(win); double k = Scale(win);
            bool ok = c.Mode == 2
                ? SafeClick(win, (int)(win.Current.BoundingRectangle.X + c.RelX), (int)(win.Current.BoundingRectangle.Y + c.RelY))
                : SafeClick(win, f.X + (int)(793 * k), f.Y + (int)(108 * k));
            lastClear = DateTime.Now;
            if (ok) { shownSinceClear = 0; Log.Write("View cleared"); if (fromUser) Say("View cleared (images are still saved).", true); }
            return ok;
        }

        public void ClearNow() { lock (gate) { ClearView(null, true); } }

        // ------------------------------------------------------------------ teaching
        static bool WaitForClick(int seconds, out int x, out int y)
        {
            x = y = 0;
            var end = DateTime.Now.AddSeconds(seconds);
            while ((Native.GetAsyncKeyState(0x01) & 0x8000) != 0 && DateTime.Now < end) Thread.Sleep(20);   // wait for release first
            while (DateTime.Now < end)
            {
                if ((Native.GetAsyncKeyState(0x01) & 0x8000) != 0)
                {
                    Native.POINT p; Native.GetCursorPos(out p); x = p.X; y = p.Y;
                    return true;
                }
                Thread.Sleep(15);
            }
            return false;
        }

        /// <summary>User clicks the newest X-ray thumbnail; we remember the list it is in.</summary>
        public void TeachThumbnail()
        {
            AutomationElement win; System.Windows.Rect wr; int windowsBefore;
            lock (gate)
            {
                win = MainWindow(); windowsBefore = KpWindows().Count;
                if (win != null) GoToTab(win, Tab.Viewer);
            }
            if (win == null) { Say("Open KP Dental first, then teach again.", true); return; }
            wr = win.Current.BoundingRectangle;
            int x, y;
            if (!WaitForClick(30, out x, out y)) { Say("Teaching cancelled (no click within 30 seconds).", true); return; }
            if (!IsKpPid(Native.ProcessAt(x, y))) { Say("That click wasn't in KP Dental. Try again.", true); return; }
            var tabNow = ActiveTab(win);
            if (tabNow != Tab.Viewer && tabNow != Tab.None) { Say("Please click the X-ray on the Viewer tab (you were on " + tabNow + "). Teach again.", true); return; }

            var t = new ThumbInfo { ClickRelX = x - wr.X, ClickRelY = y - wr.Y };
            try
            {
                // read what is under the mouse right away, before the full-screen view covers it
                var el = AutomationElement.FromPoint(new System.Windows.Point(x, y));
                var walker = TreeWalker.ControlViewWalker;
                AutomationElement item = el;
                for (int depth = 0; depth < 8 && item != null; depth++)
                {
                    var parent = walker.GetParent(item);
                    if (parent == null || Automation.Compare(parent, AutomationElement.RootElement)) break;
                    var itemType = item.Current.ControlType;
                    int same = 0, index = -1;
                    var ch = walker.GetFirstChild(parent);
                    while (ch != null)
                    {
                        if (ch.Current.ControlType == itemType) { if (Automation.Compare(ch, item)) index = same; same++; }
                        ch = walker.GetNextSibling(ch);
                    }
                    var pt = parent.Current.ControlType;
                    if (pt == ControlType.List || pt == ControlType.DataGrid || same >= 2)
                    {
                        var pr = parent.Current.BoundingRectangle;
                        t.Mode = 1;
                        t.ContainerType = pt.Id;
                        t.ContainerAutoId = parent.Current.AutomationId ?? "";
                        t.ContainerClass = parent.Current.ClassName ?? "";
                        t.ContainerRelX = pr.X + pr.Width / 2 - wr.X;
                        t.ContainerRelY = pr.Y + pr.Height / 2 - wr.Y;
                        t.ItemType = itemType.Id;
                        t.NewestLast = !(index == 0 && same > 1);
                        break;
                    }
                    if (Automation.Compare(parent, win)) break;
                    item = parent;
                }
            }
            catch (Exception ex) { Log.Write("Teach: UI Automation failed", ex); }

            Thread.Sleep(2000);                                         // did the click open a separate full-screen window?
            lock (gate)
            {
                t.ViewerIsWindow = KpWindows().Count > windowsBefore;
                t.Mode = 2;                                              // the Viewer flow clicks this exact spot
                S.Thumb = t; S.Save(); container = null; lastCount = -1; mainWin = win;
                Log.Write("Taught thumbnail: mode=" + t.Mode + " container=" + t.ContainerClass + "/" + t.ContainerAutoId + " newestLast=" + t.NewestLast + " viewerWindow=" + t.ViewerIsWindow);
                Say(t.Mode == 1
                    ? "Got it. New X-rays will open full screen" + (t.NewestLast ? "" : " (newest is at the top)") + "."
                    : "Got it. I'll click that same spot for each new X-ray.", true);
            }
        }

        /// <summary>User clicks KP Dental's Clear button.</summary>
        public void TeachClear()
        {
            int x, y;
            if (!WaitForClick(30, out x, out y)) { Say("Teaching cancelled (no click within 30 seconds).", true); return; }
            if (!IsKpPid(Native.ProcessAt(x, y))) { Say("That click wasn't in KP Dental. Try again.", true); return; }
            lock (gate)
            {
                var win = MainWindow(); if (win == null) return;
                var wr = win.Current.BoundingRectangle;
                var b = new ButtonInfo { Mode = 2, RelX = x - wr.X, RelY = y - wr.Y, Name = "" };
                try
                {
                    var el = AutomationElement.FromPoint(new System.Windows.Point(x, y));
                    var walker = TreeWalker.ControlViewWalker;
                    for (int i = 0; i < 3 && el != null; i++)
                    {
                        if (el.Current.ControlType == ControlType.Button && Clean(el.Current.Name) != "") { b.Mode = 1; b.Name = Clean(el.Current.Name); break; }
                        el = walker.GetParent(el);
                    }
                }
                catch { }
                S.Clear = b; S.Save();
                shownSinceClear = 0; lastClear = DateTime.Now;
                Log.Write("Taught Clear: mode=" + b.Mode + " name=" + b.Name);
                Say(b.Mode == 1 ? "Got it: the \"" + b.Name + "\" button." : "Got it: I'll click that spot to clear.", true);
            }
        }

        // ------------------------------------------------------------------ diagnostics
        public string DumpControls()
        {
            var sb = new StringBuilder();
            sb.AppendLine("KP Dental controls - " + DateTime.Now + " - helper v" + Updater.CurrentText);
            lock (gate)
            {
                var wins = KpWindows();
                if (wins.Count == 0) sb.AppendLine("KP Dental is not open.");
                var walker = TreeWalker.ControlViewWalker;
                Action<AutomationElement, int> dump = null;
                dump = (el, d) =>
                {
                    if (d > 30) return;
                    try
                    {
                        var c = el.Current; var r = c.BoundingRectangle;
                        sb.AppendLine(new string(' ', d * 2) + c.ControlType.ProgrammaticName.Replace("ControlType.", "") + " | \"" + c.Name + "\" | id=" + c.AutomationId +
                            " | class=" + c.ClassName + " | " + (r.IsEmpty ? "-" : (int)r.X + "," + (int)r.Y + " " + (int)r.Width + "x" + (int)r.Height) + (c.IsOffscreen ? " | hidden" : ""));
                    }
                    catch { return; }
                    var ch = walker.GetFirstChild(el);
                    while (ch != null) { dump(ch, d + 1); ch = walker.GetNextSibling(ch); }
                };
                foreach (var w in wins) { dump(w, 0); sb.AppendLine(); }
            }
            return sb.ToString();
        }
    }
}
