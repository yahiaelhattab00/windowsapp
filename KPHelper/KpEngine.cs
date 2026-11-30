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
        DateTime lastNewImage = DateTime.MinValue, lastClear = DateTime.MinValue, lastTeachHint = DateTime.MinValue;
        volatile int fileEvents; DateTime lastFileEvent = DateTime.MinValue;
        FileSystemWatcher watcher;
        public DateTime LastNewImage { get { return lastNewImage; } }

        static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".dcm", ".raw" };

        public void Start()
        {
            StartWatcher();
            worker = new Thread(Loop) { IsBackground = true, Name = "KP engine" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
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
                        SensorTick();
                        ImagesTick();
                    }
                }
                catch (Exception ex) { btn = null; container = null; Log.Write("Engine error", ex); }
                Thread.Sleep(250);
            }
        }

        // ------------------------------------------------------------------ 1. keep the sensor open
        string ReadButton()
        {
            if (btn == null) return null;
            try { var c = btn.Current; return c.IsOffscreen ? null : Clean(c.Name); }
            catch { btn = null; return null; }
        }

        void SensorTick()
        {
            string name = ReadButton();
            if (name == null && (DateTime.Now - lastScan).TotalSeconds >= 1)
            {
                lastScan = DateTime.Now;
                var win = MainWindow();
                if (win == null) { KpClosed(); return; }
                btn = FindByName(win, ControlType.Button, S.OpenName) ?? FindByName(win, ControlType.Button, S.OpenedName);
                if (btn == null && FindByName(win, ControlType.Text, S.OpenedTextPrefix, true) != null) { SetStatus("Sensor open"); pressCount = 0; return; }
                if (btn == null) { SetStatus("KP Dental open (not on Acquisition)"); return; }
                mainWin = win;
                name = ReadButton();
            }
            if (name == null) return;

            if (string.Equals(name, S.OpenedName, StringComparison.OrdinalIgnoreCase)) { SetStatus("Sensor open"); pressCount = 0; return; }
            if (!string.Equals(name, S.OpenName, StringComparison.OrdinalIgnoreCase)) { btn = null; return; }

            if (!S.KeepSensorOpen) { SetStatus("Sensor closed (auto-open is off)"); return; }
            bool enabled; try { enabled = btn.Current.IsEnabled; } catch { btn = null; return; }
            if (!enabled) { SetStatus("Open button greyed out (sensor unplugged?)"); return; }
            if (pressCount >= 3) { SetStatus("Sensor did not open after 3 tries"); return; }
            if (pressCount > 0 && (DateTime.Now - lastPress).TotalSeconds < 7) return;   // the sensor can take a few seconds to open
            Press(btn);
            pressCount++; lastPress = DateTime.Now;
            Log.Write("Pressed Open #" + pressCount);
            SetStatus("Opening sensor");
        }

        void KpClosed()
        {
            btn = null; container = null; lastCount = -1; mainWin = null;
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

            int count = CountThumbs(win);
            bool isNew = false;
            if (count >= 0)
            {
                if (lastCount >= 0 && count > lastCount) isNew = true;
                if (count < lastCount) shownSinceClear = count;       // someone cleared
                lastCount = count;
                fileEvents = 0;
            }
            else if (fileEvents > 0)
            {
                fileEvents = 0;
                isNew = (DateTime.Now - lastNewImage).TotalSeconds > 3;
            }

            if (isNew)
            {
                lastNewImage = DateTime.Now;
                shownSinceClear++;
                Log.Write("New X-ray detected" + (count >= 0 ? " (" + count + " on screen)" : ""));
                if (S.FullScreenNew && S.Thumb.Mode == 0 && (DateTime.Now - lastTeachHint).TotalMinutes > 30)
                {
                    lastTeachHint = DateTime.Now;
                    Say("New X-ray, but I can't open it full screen yet. Right-click my icon > Setup > Teach: newest X-ray (one time).", true);
                }
                else if (S.FullScreenNew)
                {
                    Thread.Sleep(700);                                  // let KP Dental finish drawing it
                    ShowNewest(win, false);
                }
            }

            // clear the view when it is full and the doctor has finished looking
            int shown = count >= 0 ? count : shownSinceClear;
            if (S.AutoClear && shown >= S.ImageLimit && (DateTime.Now - lastClear).TotalSeconds > 20)
            {
                double since = (DateTime.Now - lastNewImage).TotalSeconds;
                bool ready = S.Thumb.ViewerIsWindow ? (since > 3 && !ViewerOpen()) : since > S.ClearAfterSec;
                if (ready && Native.IdleSeconds() > 2) ClearView(win, false);
            }
        }

        /// <summary>Clicks the newest thumbnail so KP Dental shows it full screen.</summary>
        public bool ShowNewest(AutomationElement win, bool fromUser)
        {
            var t = S.Thumb;
            if (t.Mode == 0) { if (fromUser) Say("Teach me first: tray icon > Setup > Teach: newest X-ray.", true); return false; }
            if (win == null) win = MainWindow();
            if (win == null) return false;
            var wr = win.Current.BoundingRectangle;
            int x, y;
            if (t.Mode == 1)
            {
                if (container == null) container = FindContainer(win);
                var th = Thumbnails(container);
                if (th.Count == 0) { Log.Write("No thumbnails found to open"); return false; }
                var el = t.NewestLast ? th[th.Count - 1] : th[0];
                var r = el.Current.BoundingRectangle;
                if (r.IsEmpty) return false;
                x = (int)(r.X + r.Width / 2); y = (int)(r.Y + r.Height / 2);
            }
            else { x = (int)(wr.X + t.ClickRelX); y = (int)(wr.Y + t.ClickRelY); }
            bool ok = SafeClick(win, x, y);
            if (ok) Log.Write("Opened newest X-ray full screen");
            return ok;
        }

        public void ShowNewestNow() { lock (gate) { ShowNewest(null, true); } }

        /// <summary>Presses KP Dental's Clear button. Clear only hides images from the view; they stay saved.</summary>
        public bool ClearView(AutomationElement win, bool fromUser)
        {
            if (win == null) win = MainWindow();
            if (win == null) { if (fromUser) Say("KP Dental is not open.", true); return false; }
            var c = S.Clear;
            bool ok = false;
            if (c.Mode == 2)
            {
                var wr = win.Current.BoundingRectangle;
                ok = SafeClick(win, (int)(wr.X + c.RelX), (int)(wr.Y + c.RelY));
            }
            else
            {
                var b = FindByName(win, ControlType.Button, c.Name);
                if (b != null) { Press(b); ok = true; }
            }
            lastClear = DateTime.Now;
            if (ok) { shownSinceClear = 0; Say("View cleared (images are still saved)."); }
            else if (fromUser) Say("Couldn't find the Clear button. Teach it: tray icon > Setup > Teach: Clear button.", true);
            else Log.Write("Clear button not found");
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
            lock (gate) { win = MainWindow(); windowsBefore = KpWindows().Count; }
            if (win == null) { Say("Open KP Dental first, then teach again.", true); return; }
            wr = win.Current.BoundingRectangle;
            int x, y;
            if (!WaitForClick(30, out x, out y)) { Say("Teaching cancelled (no click within 30 seconds).", true); return; }
            if (!IsKpPid(Native.ProcessAt(x, y))) { Say("That click wasn't in KP Dental. Try again.", true); return; }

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
                if (t.Mode == 0) t.Mode = 2;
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
