using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ElhattabPortals
{
    public partial class MainForm : Form
    {
        // Where the website goes, in CSS pixels (1.4.0, Elhattab X-Ray's layout drawn by ui/index.html + style.css):
        // the side rail and its gap on the left, the header line on top, and 6 px inside the rounded page card (#frame).
        // Keep in step with --padl, --headh, --padr and --padb in ui/style.css.
        const int LeftCss = 110 + 6, TopCss = 72 + 6, RightCss = 18 + 6, BottomCss = 14 + 6;
        class Tab { public string Id; public LinkItem Link; public WebView2 View; public bool Loading, Offline, Ready; public int Fails; public System.Windows.Forms.Timer Auto; public int Recoveries; public bool IsBoard, IsWa; public int Unread; public DateTime RecoverStart = DateTime.MinValue; }

        readonly AppConfig cfg = AppConfig.Load();
        readonly JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        readonly List<Tab> tabs = new List<Tab>();
        WebView2 shell;
        CoreWebView2Environment env;
        Tab active;
        bool adminOpen, unlocked, full, quitting;
        int fails; DateTime lockUntil = DateTime.MinValue;
        FormWindowState prevState; FormBorderStyle prevBorder;
        System.Windows.Forms.Timer updTimer;

        public MainForm()
        {
            Text = "Elhattab Dental Clinic v" + Updater.CurrentText;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1280, 800); MinimumSize = new Size(820, 540);
            BackColor = Color.FromArgb(0xE4, 0xEA, 0xE2);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); baseIcon = Icon; } catch { }
            RestoreWindow();
            if (string.IsNullOrEmpty(cfg.LaunchId)) { cfg.LaunchId = Guid.NewGuid().ToString("N"); cfg.Save(); }
            shell = new WebView2 { Dock = DockStyle.Fill };
            Controls.Add(shell);
            Load += async (s, e) => await Boot();
            Resize += (s, e) => LayoutViews();
            Activated += (s, e) => { FocusActive(); if (active != null && active.IsBoard && active.Unread > 0) { var pb = BoardPoll(); } };     // back on Messages: mark them read
            DpiChanged += (s, e) => LayoutViews();
            SetupTray();
            SingleInstance.Listen(() => { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)OpenFromTray); });
            // 1.5 activity log: what is used and what fails on this PC, for the doctor's Claude (Activity.cs)
            try
            {
                Activity.IsOff = () => cfg.ActivityOff;
                Activity.Start();
                Shown += (s, e) => { try { Activity.Took("start", (long)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds, 15000); } catch { } };
            }
            catch (Exception ex) { Log.Write("Activity log", ex); }
            // 1.7: the doctor's "Suggest" tab in the right margin of the window (XRay/Suggest.cs); the page's own tab is then not shown
            ElhattabSuggest.Suggest.Wanted = f => f == this;
            ElhattabSuggest.Suggest.ScreenOf = async f =>
            {
                if (adminOpen) return "Admin";
                if (active == null) return "Start";
                if (active.IsBoard) return "Messages";
                if (active.IsWa) return "WhatsApp";
                try { return "page " + (ser.Deserialize<string>(await active.View.CoreWebView2.ExecuteScriptAsync("window.BOOT&&String(BOOT.app||'')||''")) ?? ""); } catch { return "page"; }
            };
            ElhattabSuggest.Suggest.Start("portals", Updater.CurrentText);
            idleTimer = new System.Windows.Forms.Timer { Interval = 30000 };
            idleTimer.Tick += async (s, e) =>
            {
                double sec = IdleSeconds();
                // nobody has used this PC for 2 hours: install a downloaded update now (PCs that are never switched off)
                if (sec >= 7200 && sec < 86400 * 7 && sec != 9999 && !quitting && !idleUpdate && !adminOpen && Updater.PendingVersion() != null)
                {
                    idleUpdate = true;
                    if (Updater.ApplyPending()) { keepLogin = true; quitting = true; Close(); return; }
                }
                if (sec < 60) { idleDone = false; return; }
                if (sec >= 9999 || idleDone || cfg.IdleMinutes <= 0 || quitting) return;
                if (sec >= cfg.IdleMinutes * 60) { idleDone = true; await SignOutAll(); }
            };
            idleTimer.Start();
            FormClosing += (s, e) =>
            {
                if (!quitting && !trayQuit && cfg.TrayOn && tray != null && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true; Hide();                                   // keep running in the tray so pop-ups keep arriving
                    if (!trayHinted) { trayHinted = true; try { tray.ShowBalloonTip(3000, "Still running", "The app keeps running here. Right-click the icon to quit.", ToolTipIcon.Info); } catch { } }
                    return;
                }
                try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { }
                try { if (toast != null) toast.Dispose(); } catch { } BoardSignOutOnExit(); SaveWindow(); if (shellReady) Updater.MarkHealthy(); quitting = true;
            };
        }

        void RestoreWindow()
        {
            try
            {
                if (cfg.WinW < 400 || cfg.WinH < 300) return;
                var r = new Rectangle(cfg.WinX, cfg.WinY, cfg.WinW, cfg.WinH);
                bool visible = false;
                foreach (var sc in Screen.AllScreens) { var i = Rectangle.Intersect(sc.WorkingArea, r); if (i.Width >= 200 && i.Height >= 100) visible = true; }
                if (!visible) return;                                           // saved position is on a screen that is gone
                StartPosition = FormStartPosition.Manual;
                Bounds = r;
                if (cfg.WinMax) WindowState = FormWindowState.Maximized;
            }
            catch { }
        }

        void SaveWindow()
        {
            try
            {
                if (full) return;
                var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                cfg.WinX = b.X; cfg.WinY = b.Y; cfg.WinW = b.Width; cfg.WinH = b.Height;
                cfg.WinMax = WindowState == FormWindowState.Maximized;
                if (active != null) cfg.LastTab = active.IsWa ? "" : active.Link.Url;
                cfg.Save();
            }
            catch { }
        }

        // the display size of the screen the window is on now (DeviceDpi stays at the main screen's value)
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        int Px(int css)
        {
            double d = 0; try { if (IsHandleCreated) d = GetDpiForWindow(Handle); } catch { }
            return (int)Math.Round(css * (d > 0 ? d : DeviceDpi) / 96.0);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x02E0 && IsHandleCreated) try { BeginInvoke((Action)LayoutViews); } catch { }      // moved to a screen with another display size
        }

        void LayoutViews()
        {
            int l = Px(LeftCss), t0 = Px(TopCss), w = Math.Max(0, ClientSize.Width - l - Px(RightCss)), h = Math.Max(0, ClientSize.Height - t0 - Px(BottomCss));
            foreach (var t in tabs)
                t.View.SetBounds(l, t0, w, h);
        }

        // ------------------------------------------------------------------ start
        async Task Boot()
        {
            try
            {
                if (Updater.PendingVersion() != null && Updater.ApplyPending()) { keepLogin = true; quitting = true; Close(); return; }   // install a downloaded update first
                string data = Path.Combine(AppConfig.Dir, "WebView2");
                Directory.CreateDirectory(data);
                try { env = await CoreWebView2Environment.CreateAsync(null, data); }
                catch (Exception first)
                {
                    string folder = FindRuntimeFolder();
                    if (folder == null) throw new Exception(first.Message + "\r\n\r\nSearched: " + string.Join("; ", RuntimeRoots()));
                    env = await CoreWebView2Environment.CreateAsync(folder, data);
                }
                await shell.EnsureCoreWebView2Async(env);
                var cw = shell.CoreWebView2;
                cw.Settings.AreDefaultContextMenusEnabled = false;
                cw.Settings.AreDevToolsEnabled = false;
                cw.Settings.IsStatusBarEnabled = false;
                cw.Settings.IsZoomControlEnabled = false;
                cw.SetVirtualHostNameToFolderMapping("app.local", Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.Allow);
                cw.WebMessageReceived += (s, e) => OnShellMessage(e.WebMessageAsJson);
                cw.NavigationCompleted += async (s, e) => { await InitShell(); };
                cw.ProcessFailed += (s, e) =>
                {
                    Log.Write("Rail process problem: " + e.ProcessFailedKind); if (quitting) return;
                    if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) RestartApp("browser engine stopped");
                    else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited && ++shellReloads <= 3) BeginInvoke((Action)(() => { try { cw.Reload(); } catch { } }));
                };
                cw.Navigate("https://app.local/index.html");
            }
            catch (Exception ex)
            {
                Log.Write("Start failed", ex);
                if (MessageBox.Show("The app could not start. It usually means this PC is missing Microsoft WebView2 (free).\r\n\r\nPress Yes to download it from Microsoft, install it, then open the app again.\r\n\r\n" + ex.Message,
                    "Elhattab Portals", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes) OpenExternal("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
                quitting = true; Close();
            }
        }

        static List<string> RuntimeRoots()
        {
            var l = new List<string>();
            foreach (var sf in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData })
            {
                string b = Environment.GetFolderPath(sf);
                if (!string.IsNullOrEmpty(b)) l.Add(Path.Combine(b, @"Microsoft\EdgeWebView\Application"));
            }
            return l;
        }

        // newest folder that really contains msedgewebview2.exe
        static string FindRuntimeFolder()
        {
            string best = null; Version bestV = null;
            foreach (var root in RuntimeRoots())
            {
                try
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (var d in Directory.GetDirectories(root))
                    {
                        Version v;
                        if (!Version.TryParse(Path.GetFileName(d), out v)) continue;
                        if (!File.Exists(Path.Combine(d, "msedgewebview2.exe"))) continue;
                        if (bestV == null || v > bestV) { bestV = v; best = d; }
                    }
                }
                catch { }
            }
            return best;
        }

        bool shellReady;
        async Task InitShell()
        {
            if (shellReady) { adminOpen = false; unlocked = false; ShowActive(); SendInit(); return; }       // the rail was reloaded
            shellReady = true;
            await BuildTabs(SendInit);
            SendInit();
            if (!cfg.AutoStartSet) { cfg.AutoStartSet = true; cfg.Save(); SetStartup(true); }       // start with Windows by default (can be switched off in Admin)
            if (!cfg.TrayDefaultSet) { cfg.TrayDefaultSet = true; cfg.TrayOn = false; cfg.Save(); try { if (tray != null) tray.Visible = false; } catch { } }     // closing = quit by default
            if (cfg.StartFull && !full) ToggleFull();
            ShowWhatsNew();
            var _ = PullShared();
            StartUpdates();
            StartBoardTimer();
            WarmWa();
            var ok = new System.Windows.Forms.Timer { Interval = 8000 };
            ok.Tick += (s2, e2) => { ok.Stop(); Updater.MarkHealthy(); Updater.SelfRepair(); };      // still running after 8 seconds = the update is good
            ok.Start();
        }

        int shellReloads; bool idleUpdate;
        void SendInit()
        {
            Send(new Dictionary<string, object> { { "t", "init" }, { "tabs", TabList() }, { "active", active == null ? "" : active.Id }, { "version", Updater.CurrentText }, { "firstRun", !cfg.HasPin && cfg.Links.Count == 0 } });
            foreach (var t in tabs) PushTab(t);
            SendWindow(); SendWho();
        }
        void SendWindow() { Send(new Dictionary<string, object> { { "t", "win" }, { "full", full } }); }
        void SendWho() { Send(new Dictionary<string, object> { { "t", "who" }, { "name", string.IsNullOrEmpty(cfg.BoardToken) ? "" : cfg.BoardName } }); }

        void Send(Dictionary<string, object> m)
        {
            try { if (!quitting && shell.CoreWebView2 != null) shell.CoreWebView2.PostWebMessageAsJson(ser.Serialize(m)); } catch { }
        }
        void SendOnUi(Dictionary<string, object> m) { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => Send(m))); }
        void Toast(string msg) { Send(new Dictionary<string, object> { { "t", "toast" }, { "msg", msg } }); }

        List<object> TabList()
        {
            var l = new List<object>();
            foreach (var t in tabs) l.Add(new Dictionary<string, object> { { "id", t.Id }, { "title", t.Link.Title } });
            return l;
        }

        // ------------------------------------------------------------------ tabs
        async Task BuildTabs(Action listed = null)
        {
            string keepUrl = active == null ? cfg.LastTab : active.Link.Url;
            foreach (var t in tabs) { if (t.Auto != null) { t.Auto.Stop(); t.Auto.Dispose(); } Controls.Remove(t.View); t.View.Dispose(); }
            tabs.Clear(); active = null;
            int n = 0;
            foreach (var l in cfg.Links)
            {
                var t = new Tab { Id = "t" + (++n), Link = l };
                t.View = new WebView2 { Visible = false };
                Controls.Add(t.View);
                tabs.Add(t);
            }
            if (BoardEnabled)
            {
                var bt = new Tab { Id = "t" + (++n), Link = new LinkItem("Messages", "about:board"), IsBoard = true };
                bt.View = new WebView2 { Visible = false };
                Controls.Add(bt.View);
                tabs.Add(bt);
            }
            if (cfg.Links.Count > 0)
            {
                var wt = new Tab { Id = "t" + (++n), Link = new LinkItem("WhatsApp", "about:whatsapp"), IsWa = true };      // WhatsApp.cs
                wt.View = new WebView2 { Visible = false };
                Controls.Add(wt.View);
                tabs.Add(wt);
            }
            LayoutViews();
            active = tabs.Find(x => x.Link.Url == keepUrl) ?? (tabs.Count > 0 ? tabs[0] : null);
            if (listed != null) listed();                                  // the rail shows the tabs straight away, before the website answers
            foreach (var t in tabs.ToArray())
            {
                if (t.IsWa && t != active) continue;                       // starts when it is first used
                var tt = t; var slow = new System.Windows.Forms.Timer { Interval = 15000 };     // a slow website: show whatever is there
                slow.Tick += (s, e) => { slow.Stop(); slow.Dispose(); MarkReady(tt); }; slow.Start();
                await StartView(tt);
            }
            ShowActive();
        }

        // the page is shown once it has something to draw; until then the "Opening..." card of ui/index.html is visible
        void MarkReady(Tab t) { if (t.Ready || quitting || !tabs.Contains(t)) return; t.Ready = true; if (t == active) ShowActive(); }

        void ShowActive()
        {
            foreach (var t in tabs) t.View.Visible = !adminOpen && t == active && t.Ready;
            Send(new Dictionary<string, object> { { "t", "active" }, { "id", active == null ? "" : active.Id }, { "admin", adminOpen } });     // a pop-up or a patient link can change the tab too
            if (active != null && !adminOpen && active.Ready) { active.View.BringToFront(); FocusActive(); }
        }

        // keyboard goes to the open page (not the toolbar), so the app's own shortcuts work right away
        void FocusActive()
        {
            try { if (!quitting && active != null && !adminOpen && active.View.Visible) active.View.Focus(); } catch { }
        }

        async Task StartView(Tab t)
        {
            if (t.IsBoard) { await StartBoardView(t); return; }
            if (t.IsWa) { await StartWaView(t); return; }
            try
            {
                await t.View.EnsureCoreWebView2Async(env);
                var cw = t.View.CoreWebView2;
                cw.Settings.AreDevToolsEnabled = false;
                cw.Settings.IsStatusBarEnabled = false;
                HookZoom(t.View);
                await cw.AddScriptToExecuteOnDocumentCreatedAsync("window.__elhSuggest=1");
                await cw.AddScriptToExecuteOnDocumentCreatedAsync(HideBannerJs);
                await cw.AddScriptToExecuteOnDocumentCreatedAsync(BadgeJs);
                await cw.AddScriptToExecuteOnDocumentCreatedAsync(AuthJs.Replace("{{LID}}", cfg.LaunchId).Replace("{{HOSTS}}", ClinicHostsJs));
                cw.DocumentTitleChanged += (s, e) => PushTab(t);
                cw.DOMContentLoaded += (s, e) => MarkReady(t);
                cw.ProcessFailed += (s, e) => OnProcessFailed(t, e);
                SetupAutoRefresh(t);
                cw.NavigationStarting += (s, e) =>
                {
                    Uri u;
                    if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out u)) return;
                    if (u.Scheme == "tel" || u.Scheme == "mailto" || u.Scheme == "sms" || u.Scheme == "whatsapp") { e.Cancel = true; OpenLink(e.Uri); return; }
                    if (u.Scheme != "data") t.Offline = false;
                    t.Loading = true; PushTab(t);
                };
                cw.NavigationCompleted += (s, e) =>
                {
                    t.Loading = false;
                    int code = 0; try { code = e.HttpStatusCode; } catch { }
                    if (!e.IsSuccess && code >= 400 && !t.Offline)
                    {
                        // the website answered, so the internet works: never say "no internet" here
                        t.Fails++;
                        Log.Write("Website answered " + code + " for " + t.Link.Title); Activity.Error("website_answered", "HTTP " + code);
                        if (code != 503)        // 503 = the clinic server's own page (for example "daily limit reached"): show it as it is
                        {
                            t.Offline = true;
                            int wait = Math.Min(300, 15 * (1 << Math.Min(t.Fails - 1, 4)));     // 15 s, 30 s, 1, 2, 4, 5 minutes
                            cw.NavigateToString(ServerErrorHtml.Replace("{{CODE}}", code.ToString()).Replace("{{WAIT}}", wait.ToString()));
                        }
                    }
                    else if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && !t.Offline)
                    {
                        t.Offline = true; t.Fails++;
                        Log.Write("Could not load " + t.Link.Title + " (" + e.WebErrorStatus + ")"); Activity.Error("could_not_load", e.WebErrorStatus.ToString());
                        int wait = Math.Min(60, 5 * (1 << Math.Min(t.Fails - 1, 4)));      // 5, 10, 20, 40, 60 seconds
                        cw.NavigateToString(OfflineHtml.Replace("{{WAIT}}", wait.ToString()));
                    }
                    else if (e.IsSuccess && !t.Offline) { t.Fails = 0; if (t == active && ContainsFocus) FocusActive(); }
                    PushTab(t);
                };
                cw.SourceChanged += (s, e) => PushTab(t);
                cw.HistoryChanged += (s, e) => PushTab(t);
                cw.NewWindowRequested += (s, e) =>
                {
                    e.Handled = true;
                    if (string.IsNullOrEmpty(e.Uri) || e.Uri == "about:blank") { var _ = BlankWindow(e); return; }
                    OpenLink(e.Uri);
                };
                cw.WebMessageReceived += (s, e) =>
                {
                    string m; try { m = e.TryGetWebMessageAsString(); } catch { return; }
                    if (m == "retry") { t.Offline = false; cw.Navigate(t.Link.Url); }
                    else if (m != null && m.StartsWith("clinicAuth:")) OnPortalAuth(m.Substring(11), cw.Source);
                    else if (m != null && m.StartsWith("clinicKey:")) { string ka = m.Substring(10); if (ka == "reload" || ka == "full" || ka == "back" || ka == "forward" || ka == "gear") OnShellMessage("{\"a\":\"" + ka + "\"}"); }
                };
                cw.Navigate(t.Link.Url);
            }
            catch (Exception ex) { Log.Write("Tab failed to start: " + t.Link.Title, ex); t.Loading = false; PushTab(t); }
        }

        // The page opens an empty window first and gives it its address later ("Save + WhatsApp" on a prescription).
        // A hidden window waits for that address, which then opens like any other outside link.
        async Task BlankWindow(CoreWebView2NewWindowRequestedEventArgs e)
        {
            var d = e.GetDeferral(); WebView2 w = null; bool gone = false;
            Action close = () => { if (gone) return; gone = true; try { BeginInvoke((Action)(() => { try { Controls.Remove(w); w.Dispose(); } catch { } })); } catch { } };
            try
            {
                w = new WebView2 { Visible = false, Size = new Size(10, 10) };
                Controls.Add(w);
                await w.EnsureCoreWebView2Async(env);
                w.CoreWebView2.NavigationStarting += (s, a) =>
                {
                    if (a.Uri == "about:blank" || a.Uri == "") return;
                    a.Cancel = true; OpenLink(a.Uri); close();
                };
                w.CoreWebView2.WindowCloseRequested += (s, a) => close();
                e.NewWindow = w.CoreWebView2;
                var tm = new System.Windows.Forms.Timer { Interval = 120000 };         // never used: tidy up
                tm.Tick += (s, a) => { tm.Stop(); tm.Dispose(); close(); }; tm.Start();
            }
            catch (Exception ex) { Log.Write("Blank window", ex); close(); }
            finally { d.Complete(); }
        }

        void PushTab(Tab t)
        {
            if (quitting || t.View.CoreWebView2 == null) return;
            if (t.IsBoard) UpdateBadge(t.Unread);
            string host = "";
            try { Uri u; if (!t.IsBoard && !t.Offline && Uri.TryCreate(t.View.CoreWebView2.Source, UriKind.Absolute, out u) && u.Scheme.StartsWith("http")) host = u.Host; } catch { }
            Send(new Dictionary<string, object> {
                { "t", "tab" }, { "id", t.Id }, { "loading", t.Loading }, { "offline", t.Offline }, { "host", host }, { "badge", BadgeOf(t) },
                { "canBack", t.IsWa || t.View.CoreWebView2.CanGoBack && !t.Offline }, { "canForward", t.View.CoreWebView2.CanGoForward } });
        }

        // "(3) Assistant" or "[3] Assistant" in the page title -> 3
        static readonly System.Text.RegularExpressions.Regex BadgeRx = new System.Text.RegularExpressions.Regex(@"^\s*[\(\[](\d{1,4})\+?[\)\]]");
        static int BadgeOf(Tab t)
        {
            try
            {
                if (t.IsBoard) return t.Unread;
                if (t.Offline) return 0;
                var m = BadgeRx.Match(t.View.CoreWebView2.DocumentTitle ?? "");
                return m.Success ? int.Parse(m.Groups[1].Value) : 0;
            }
            catch { return 0; }
        }

        public static Action<string> OpenHook;             // self-test only: note the link instead of opening it
        static void OpenExternal(string url)
        {
            try
            {
                if (OpenHook != null) { OpenHook(url); return; }
                Uri u;
                if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return;
                var ok = new[] { "http", "https", "tel", "mailto", "sms", "whatsapp" };
                if (Array.IndexOf(ok, u.Scheme) < 0) return;
                Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
            }
            catch { }
        }

        // ------------------------------------------------------------------ messages from the screen
        void OnShellMessage(string json)
        {
            Dictionary<string, object> m;
            try { m = ser.Deserialize<Dictionary<string, object>>(json); } catch { return; }
            string a = Str(m, "a");
            if (a != "") Activity.Use("ui." + a);
            var cw = active == null ? null : active.View.CoreWebView2;
            switch (a)
            {
                case "select":
                    var t = tabs.Find(x => x.Id == Str(m, "id"));
                    if (t != null)
                    {
                        active = t; ShowActive();
                        if (t.IsBoard) { cfg.BoardSeen = Math.Max(cfg.BoardSeen, boardMax); cfg.Save(); t.Unread = 0; var pb = BoardPoll(); }
                        if (t.IsWa) { var sw = StartWaView(t); }
                        PushTab(t);
                    }
                    break;
                case "back": if (active != null && active.IsWa) LeaveWa(); else if (cw != null && cw.CanGoBack) cw.GoBack(); break;
                case "forward": if (cw != null && cw.CanGoForward) cw.GoForward(); break;
                case "reload":
                    if (cw != null) { if (active.Offline) { active.Offline = false; cw.Navigate(active.IsWa ? waWanted ?? WaBase : active.Link.Url); } else cw.Reload(); }
                    break;
                case "home": if (cw != null) { active.Offline = false; cw.Navigate(active.IsBoard ? "https://app.local/board.html" : active.IsWa ? WaBase : active.Link.Url); } break;
                case "full": ToggleFull(); break;
                case "min": WindowState = FormWindowState.Minimized; break;
                case "close": Close(); break;
                case "gear":
                    unlocked = false; adminOpen = true; ShowActive();   // hide the portal views so the PIN box is not covered
                    Send(new Dictionary<string, object> { { "t", "needPin" }, { "hasPin", cfg.HasPin } });
                    break;
                case "pin": OnPin(Str(m, "pin")); break;
                case "cancelAdmin": adminOpen = false; unlocked = false; ShowActive(); break;
                case "saveAdmin": OnSave(m); break;
                case "pull": var p1 = DoPull(Str(m, "url")); break;
                case "publish": var p2 = DoPublish(m); break;
                case "checkUpdate": var p3 = DoCheckUpdate(true); break;
                case "tabMenu": ShowTabMenu(Str(m, "id")); break;
                case "openLog":
                    try { if (!File.Exists(Log.FilePath)) Log.Write("Log opened"); Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + Log.FilePath + "\"") { UseShellExecute = false }); } catch { }
                    break;
                case "applyUpdate":
                    if (Updater.ApplyPending()) { keepLogin = true; quitting = true; Close(); }
                    break;
            }
        }

        static string Str(Dictionary<string, object> m, string k) { object v; return m.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }

        void OnPin(string pin)
        {
            if (DateTime.Now < lockUntil)
            {
                int mins = (int)Math.Ceiling((lockUntil - DateTime.Now).TotalMinutes);
                Send(new Dictionary<string, object> { { "t", "pinResult" }, { "ok", false }, { "msg", "Too many wrong tries. Wait " + mins + " minute(s)." } });
                return;
            }
            bool ok;
            if (!cfg.HasPin) { if ((pin ?? "").Length < 4) ok = false; else { cfg.SetPin(pin); cfg.Save(); ok = true; } }
            else ok = cfg.CheckPin(pin);
            if (!ok)
            {
                if (cfg.HasPin && ++fails >= 5) { fails = 0; lockUntil = DateTime.Now.AddMinutes(5); }
                Send(new Dictionary<string, object> { { "t", "pinResult" }, { "ok", false }, { "msg", "Wrong PIN." } });
                return;
            }
            fails = 0; unlocked = true; adminOpen = true; ShowActive();
            var links = new List<object>();
            foreach (var l in cfg.Links) links.Add(new Dictionary<string, object> { { "title", l.Title }, { "url", l.Url }, { "refresh", l.Refresh } });
            Send(new Dictionary<string, object> { { "t", "pinResult" }, { "ok", true } });
            Send(new Dictionary<string, object> { { "t", "adminData" }, { "links", links }, { "syncUrl", cfg.SyncUrl ?? "" }, { "startWithWindows", GetStartup() }, { "version", Updater.CurrentText }, { "boardOn", !cfg.BoardOff }, { "trayOn", cfg.TrayOn }, { "startFull", cfg.StartFull }, { "idleMin", cfg.IdleMinutes }, { "actOn", !cfg.ActivityOff }, { "actStatus", Activity.Status } });
        }

        static List<LinkItem> ReadLinks(object o)
        {
            var res = new List<LinkItem>();
            var arr = o as System.Collections.IEnumerable;
            if (arr == null) return res;
            foreach (var x in arr)
            {
                var d = x as Dictionary<string, object>; if (d == null) continue;
                string title = Str(d, "title").Trim(), url = Str(d, "url").Trim();
                Uri u;
                if (title.Length == 0 || !Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) continue;
                int rf; int.TryParse(Str(d, "refresh"), out rf);
                if (rf < 0 || rf > 240) rf = 0;
                res.Add(new LinkItem(title, url) { Refresh = rf });
            }
            return res;
        }

        async void OnSave(Dictionary<string, object> m)
        {
            if (!unlocked) return;
            try
            {
                var links = ReadLinks(m.ContainsKey("links") ? m["links"] : null);
                cfg.Links = links; cfg.SyncUrl = Str(m, "syncUrl");
                bool boardWas = cfg.BoardOff;
                cfg.BoardOff = m.ContainsKey("boardOn") && m["boardOn"] is bool && !(bool)m["boardOn"];
                cfg.StartFull = !(m.ContainsKey("startFull") && m["startFull"] is bool && !(bool)m["startFull"]);
                cfg.TrayOn = !(m.ContainsKey("trayOn") && m["trayOn"] is bool && !(bool)m["trayOn"]);
                cfg.ActivityOff = m.ContainsKey("actOn") && m["actOn"] is bool && !(bool)m["actOn"];
                if (tray != null) tray.Visible = cfg.TrayOn;
                int im; if (int.TryParse(Str(m, "idleMin"), out im) && im >= 0 && im <= 600) cfg.IdleMinutes = im;
                string np = Str(m, "newPin"); if (np.Length >= 4) cfg.SetPin(np);
                cfg.Normalize();
                cfg.Save();
                SetStartup(m.ContainsKey("startWithWindows") && m["startWithWindows"] is bool && (bool)m["startWithWindows"]);
                adminOpen = false; unlocked = false;
                if (boardWas != cfg.BoardOff) await BuildTabs();         // only this setting changes the tabs: otherwise the open page stays as it is
                else ShowActive();
                Send(new Dictionary<string, object> { { "t", "tabs" }, { "tabs", TabList() }, { "active", active == null ? "" : active.Id } });
                foreach (var t in tabs) PushTab(t);
                Send(new Dictionary<string, object> { { "t", "saveResult" }, { "ok", true } });
            }
            catch (Exception ex) { Log.Write("Save failed", ex); Send(new Dictionary<string, object> { { "t", "saveResult" }, { "ok", false }, { "msg", ex.Message } }); }
        }

        async Task DoPull(string url)
        {
            try
            {
                var l = await Sync.Pull(url);
                var arr = new List<object>();
                foreach (var x in l) arr.Add(new Dictionary<string, object> { { "title", x.Title }, { "url", x.Url } });
                SendOnUi(new Dictionary<string, object> { { "t", "syncResult" }, { "ok", true }, { "links", arr }, { "msg", arr.Count == 0 ? "The portal has no saved list yet." : "Got " + arr.Count + " link(s). Press Save to keep them." } });
            }
            catch (Exception ex) { SendOnUi(new Dictionary<string, object> { { "t", "syncResult" }, { "ok", false }, { "msg", ex.Message } }); }
        }

        async Task DoPublish(Dictionary<string, object> m)
        {
            try
            {
                var links = ReadLinks(m.ContainsKey("links") ? m["links"] : null);
                string msg = await Sync.Publish(Str(m, "url"), Str(m, "pw"), links);
                SendOnUi(new Dictionary<string, object> { { "t", "syncResult" }, { "ok", true }, { "msg", string.IsNullOrEmpty(msg) ? "Published." : msg } });
            }
            catch (Exception ex) { SendOnUi(new Dictionary<string, object> { { "t", "syncResult" }, { "ok", false }, { "msg", ex.Message } }); }
        }

        // ------------------------------------------------------------------ auto-refresh, auto-recover, right-click menu
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO p);
        static double IdleSeconds()
        {
            var i = new LASTINPUTINFO(); i.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref i)) return 9999;
            return (uint)Environment.TickCount - i.dwTime > int.MaxValue ? 0 : ((uint)Environment.TickCount - i.dwTime) / 1000.0;
        }

        // reloads a portal every N minutes, but only when nobody has used the PC for a minute (so typing is never lost)
        void SetupAutoRefresh(Tab t)
        {
            if (t.Link.Refresh <= 0) return;
            t.Auto = new System.Windows.Forms.Timer { Interval = t.Link.Refresh * 60 * 1000 };
            t.Auto.Tick += (s, e) =>
            {
                try
                {
                    if (adminOpen || t.Offline || t.Loading || t.View.CoreWebView2 == null) return;
                    if (IdleSeconds() < 60) { t.Auto.Interval = 30 * 1000; return; }       // someone is using the PC: try again in 30 s
                    t.Auto.Interval = t.Link.Refresh * 60 * 1000;
                    t.View.CoreWebView2.Reload();
                }
                catch (Exception ex) { Log.Write("Auto-refresh failed", ex); }
            };
            t.Auto.Start();
        }

        void OnProcessFailed(Tab t, CoreWebView2ProcessFailedEventArgs e)
        {
            try
            {
                Log.Write("Portal process problem in " + t.Link.Title + ": " + e.ProcessFailedKind); Activity.Error("portal_process", e.ProcessFailedKind.ToString());
                if (quitting) return;
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) { RestartApp("browser engine stopped"); return; }
                // the graphics and helper processes come back by themselves: reloading would lose what is being typed
                if (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited && e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessUnresponsive
                    && e.ProcessFailedKind != CoreWebView2ProcessFailedKind.FrameRenderProcessExited) return;
                if ((DateTime.Now - t.RecoverStart).TotalMinutes > 2) { t.RecoverStart = DateTime.Now; t.Recoveries = 0; }
                if (++t.Recoveries > 3) { Log.Write("Giving up reloading " + t.Link.Title); Toast("The page keeps stopping. Press Reload."); return; }   // avoid an endless reload loop
                var tm = new System.Windows.Forms.Timer { Interval = 1500 };
                tm.Tick += (s, a) =>
                {
                    tm.Stop(); tm.Dispose();
                    try { t.Offline = false; t.View.CoreWebView2.Reload(); } catch (Exception ex) { Log.Write("Reload after failure failed", ex); }
                };
                tm.Start();
            }
            catch { }
        }

        void RestartApp(string why)
        {
            try
            {
                string f = Path.Combine(AppConfig.Dir, "lastrestart.txt");
                DateTime last; 
                if (File.Exists(f) && DateTime.TryParse(File.ReadAllText(f), out last) && (DateTime.Now - last).TotalMinutes < 5) { Log.Write("Restart skipped (already restarted recently): " + why); return; }
                File.WriteAllText(f, DateTime.Now.ToString("o"));
                Log.Write("Restarting: " + why);
                string exe = Application.ExecutablePath;
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 4 >nul & start \"\" \"" + exe + "\" --restart") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                keepLogin = true; quitting = true; Close();
            }
            catch (Exception ex) { Log.Write("Restart failed", ex); }
        }

        void ShowTabMenu(string id)
        {
            var t = tabs.Find(x => x.Id == id); if (t == null) return;
            string cur = t.Link.Url;
            try { var src = t.View.CoreWebView2.Source; if (!t.Offline && !string.IsNullOrEmpty(src) && src.StartsWith("http")) cur = src; } catch { }
            var menu = new ContextMenuStrip();
            menu.Items.Add("Reload", null, (s, e) => { try { t.Offline = false; t.View.CoreWebView2.Reload(); } catch { } });
            menu.Items.Add("Open in my browser", null, (s, e) => OpenExternal(cur));
            menu.Items.Add("Copy link", null, (s, e) => { try { Clipboard.SetText(cur); Toast("Link copied"); } catch { } });
            menu.Show(Control.MousePosition);
        }

        // pick up the shared list from the portal at start
        async Task PullShared()
        {
            try
            {
                await Task.Delay(0); return;                          // one fixed link (the One App): nothing to pull
#pragma warning disable 0162
                var l = await Sync.Pull(cfg.SyncUrl);
                if (l == null || l.Count == 0) return;
                bool same = l.Count == cfg.Links.Count;
                for (int i = 0; same && i < l.Count; i++) same = l[i].Title == cfg.Links[i].Title && l[i].Url == cfg.Links[i].Url;
                if (same || adminOpen) return;
                foreach (var x in l) { var o = cfg.Links.Find(y => y.Url == x.Url); if (o != null) x.Refresh = o.Refresh; }
                cfg.Links = l; cfg.Save();
                await BuildTabs();
                Send(new Dictionary<string, object> { { "t", "tabs" }, { "tabs", TabList() }, { "active", active == null ? "" : active.Id } });
                foreach (var t in tabs) PushTab(t);
#pragma warning restore 0162
            }
            catch { }
        }

        // ------------------------------------------------------------------ message board (the "Messages" tab)
        bool BoardEnabled { get { return !cfg.BoardOff && !string.IsNullOrWhiteSpace(cfg.SyncUrl); } }
        Tab BoardTab() { return tabs.Find(x => x.IsBoard); }
        System.Windows.Forms.Timer boardTimer;
        bool boardBusy, boardFirst;
        int boardFails, boardWait;
        int boardMax;

        async Task StartBoardView(Tab t)
        {
            try
            {
                await t.View.EnsureCoreWebView2Async(env);
                var cw = t.View.CoreWebView2;
                cw.Settings.AreDevToolsEnabled = false;
                cw.Settings.IsStatusBarEnabled = false;
                cw.Settings.IsZoomControlEnabled = false;
                cw.SetVirtualHostNameToFolderMapping("app.local", Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.Allow);
                cw.WebMessageReceived += (s, e) => OnBoardMessage(e.WebMessageAsJson);
                cw.DOMContentLoaded += (s, e) => MarkReady(t);
                cw.NewWindowRequested += (s, e) => { e.Handled = true; };
                cw.Navigate("https://app.local/board.html");
            }
            catch (Exception ex) { Log.Write("Messages tab failed to start", ex); }
        }

        void ToBoard(Dictionary<string, object> m)
        {
            try { var t = BoardTab(); if (!quitting && t != null && t.View.CoreWebView2 != null) t.View.CoreWebView2.PostWebMessageAsJson(ser.Serialize(m)); } catch { }
        }

        async Task<Dictionary<string, object>> BoardCall(string action, Dictionary<string, object> extra)
        {
            var body = new Dictionary<string, object> { { "action", action }, { "name", cfg.BoardName }, { "pw", "~tk~" + cfg.BoardToken } };
            if (extra != null) foreach (var kv in extra) body[kv.Key] = kv.Value;
            var r = await Sync.Post(cfg.SyncUrl, body);
            object ex;
            if (r != null && r.TryGetValue("expired", out ex) && ex is bool && (bool)ex)
            {
                cfg.BoardToken = ""; cfg.Save(); SendWho();
                await BoardShowState("Please sign in again.");
                throw new Exception("Please sign in again.");
            }
            return r;
        }

        static bool IsOk(Dictionary<string, object> r) { object o; return r != null && r.TryGetValue("ok", out o) && o is bool && (bool)o; }
        static string MsgOf(Dictionary<string, object> r, string def) { object o; return r != null && r.TryGetValue("msg", out o) && o != null ? Convert.ToString(o) : def; }

        async Task BoardShowState(string note)
        {
            if (!BoardEnabled) { ToBoard(new Dictionary<string, object> { { "t", "nolink" } }); return; }
            if (string.IsNullOrEmpty(cfg.BoardToken) || string.IsNullOrEmpty(cfg.BoardName))
            {
                var r = await Sync.Post(cfg.SyncUrl, new Dictionary<string, object> { { "action", "board_names" } });
                object names; r.TryGetValue("names", out names);
                ToBoard(new Dictionary<string, object> { { "t", "login" }, { "names", names ?? new List<object>() }, { "lastName", cfg.BoardName ?? "" }, { "msg", note ?? "" } });
                return;
            }
            await BoardPoll();
        }

        async void OnBoardMessage(string json)
        {
            Dictionary<string, object> m;
            try { m = ser.Deserialize<Dictionary<string, object>>(json); } catch { return; }
            try
            {
                switch (Str(m, "a"))
                {
                    case "init": await BoardShowState(null); break;
                    case "key": { string kk = Str(m, "k"); if (kk == "reload" || kk == "full" || kk == "back" || kk == "forward" || kk == "gear") OnShellMessage("{\"a\":\"" + kk + "\"}"); break; }
                    case "login":
                        {
                            var r = await Sync.Post(cfg.SyncUrl, new Dictionary<string, object> { { "action", "board_login" }, { "name", Str(m, "name") }, { "pw", Str(m, "pw") } });
                            object tk;
                            if (IsOk(r) && r.TryGetValue("token", out tk) && tk != null)
                            {
                                cfg.BoardName = Str(m, "name"); cfg.BoardToken = Convert.ToString(tk); boardFirst = true; cfg.Save(); SendWho();
                                await BoardPoll();
                            }
                            else ToBoard(new Dictionary<string, object> { { "t", "loginResult" }, { "ok", false }, { "msg", MsgOf(r, "Could not sign in.") } });
                            break;
                        }
                    case "logout": try { await BoardCall("board_logout", new Dictionary<string, object> { { "pc", Environment.MachineName } }); } catch { } cfg.BoardToken = ""; cfg.Save(); SendWho(); var bt0 = BoardTab(); if (bt0 != null) { bt0.Unread = 0; PushTab(bt0); } await BoardShowState(null); break;
                    case "patient": { string pid = Str(m, "pid"); if (System.Text.RegularExpressions.Regex.IsMatch(pid, @"^\d{1,8}$")) OpenPatient(pid); break; }
                    case "post":
                        {
                            var r = await BoardCall("board_post", new Dictionary<string, object> { { "text", Str(m, "text") }, { "to", Str(m, "to") }, { "urgent", m.ContainsKey("urgent") && m["urgent"] is bool && (bool)m["urgent"] }, { "remind", m.ContainsKey("remind") && m["remind"] != null ? Convert.ToInt64(m["remind"]) : 0L } });
                            ToBoard(new Dictionary<string, object> { { "t", "postResult" }, { "ok", IsOk(r) }, { "msg", MsgOf(r, "") } });
                            if (IsOk(r)) await BoardPoll();
                            break;
                        }
                    case "done":
                        await BoardCall("board_done", new Dictionary<string, object> { { "id", m["id"] }, { "done", m.ContainsKey("done") && m["done"] is bool && (bool)m["done"] } });
                        await BoardPoll(); break;
                    case "edit":
                        {
                            var r = await BoardCall("board_edit", new Dictionary<string, object> { { "id", m["id"] }, { "text", Str(m, "text") } });
                            ToBoard(new Dictionary<string, object> { { "t", "editResult" }, { "ok", IsOk(r) }, { "msg", MsgOf(r, "") } });
                            if (IsOk(r)) await BoardPoll();
                            break;
                        }
                    case "del":
                        await BoardCall("board_delete", new Dictionary<string, object> { { "id", m["id"] } });
                        await BoardPoll(); break;
                }
            }
            catch (Exception ex)
            {
                Log.Write("Messages", ex);
                ToBoard(new Dictionary<string, object> { { "t", "err" }, { "msg", ex.Message } });
            }
        }

        async Task BoardPoll()
        {
            if (boardBusy || !BoardEnabled || string.IsNullOrEmpty(cfg.BoardToken)) return;
            boardBusy = true;
            try
            {
                boardWait = 0;
                var bt1 = BoardTab();
                bool looking = bt1 != null && active == bt1 && !adminOpen && Visible && Form.ActiveForm == this;
                var r = await BoardCall("board_list", new Dictionary<string, object> { { "pc", Environment.MachineName }, { "ver", Updater.CurrentText }, { "seen", looking } });
                boardFails = 0;
                if (!IsOk(r)) return;
                int maxId = 0, unread = 0;
                var list = r.ContainsKey("msgs") ? r["msgs"] as System.Collections.IEnumerable : null;
                if (list != null)
                    foreach (var x in list)
                    {
                        var d = x as Dictionary<string, object>; if (d == null) continue;
                        int id; int.TryParse(Convert.ToString(d["id"]), out id);
                        if (id > maxId) maxId = id;
                    }
                if (boardFirst) { cfg.BoardSeen = maxId; boardFirst = false; cfg.Save(); }        // old messages are not "new" on a first sign-in
                if (list != null)
                    foreach (var x in list)
                    {
                        var d = x as Dictionary<string, object>; if (d == null) continue;
                        int id; int.TryParse(Convert.ToString(d["id"]), out id);
                        if (id > cfg.BoardSeen && Str(d, "from") != cfg.BoardName) unread++;
                    }
                boardMax = maxId;
                var bt = BoardTab();
                bool viewing = bt != null && active == bt && !adminOpen && Visible && Form.ActiveForm == this;     // minimised or behind another window is not "reading"
                if (viewing) { if (maxId > cfg.BoardSeen) { cfg.BoardSeen = maxId; cfg.Save(); } unread = 0; }
                if (bt != null) { bt.Unread = unread; PushTab(bt); }
                ToBoard(new Dictionary<string, object> { { "t", "list" }, { "me", Str(r, "me") }, { "msgs", r["msgs"] }, { "names", r.ContainsKey("names") ? r["names"] : null }, { "sessions", r.ContainsKey("sessions") ? r["sessions"] : null } });
                BoardNotify(r, viewing);
            }
            catch (Exception ex)
            {
                if (boardFails++ == 0) Log.Write("Message check failed", ex);           // once, not every minute while the internet is down
                boardWait = Math.Min(300000, 30000 * (1 << Math.Min(boardFails, 4)));   // then 1, 2, 4, 5 minutes
                if (!string.IsNullOrEmpty(cfg.BoardToken)) ToBoard(new Dictionary<string, object> { { "t", "offline" }, { "msg", "Could not reach the clinic app. Trying again by itself." } });
            }
            finally { boardBusy = false; }
        }

        // ---- WhatsApp-style alerts: a Windows pop-up + taskbar flash when a note arrives and you are not looking at the Messages tab
        int boardNotified = -1;
        ToastForm toast;
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO p);

        // Closing the app signs you out of Messages (so the next person on this PC must sign in again).
        bool keepLogin;
        void BoardSignOutOnExit()
        {
            if (keepLogin) return;                         // restarting for an update: stay signed in
            cfg.LaunchId = "";                             // next start = new launch id = the website sign-in is cleared too
            try
            {
                string url = cfg.SyncUrl, name = cfg.BoardName, tk = cfg.BoardToken;
                if (!string.IsNullOrEmpty(tk) && !string.IsNullOrWhiteSpace(url))
                {
                    var body = new Dictionary<string, object> { { "action", "board_logout" }, { "name", name }, { "pw", "~tk~" + tk }, { "pc", Environment.MachineName } };
                    Task.Run(() => Sync.Post(url, body)).Wait(2000);          // best effort, never blocks closing for long
                }
            }
            catch { }
            cfg.BoardToken = ""; cfg.Save();
        }

        void ShowBoard()
        {
            try
            {
                if (!Visible) Show();
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
                var bt = BoardTab();
                if (bt == null) return;
                adminOpen = false; active = bt; ShowActive();
                cfg.BoardSeen = Math.Max(cfg.BoardSeen, boardMax); cfg.Save(); bt.Unread = 0; PushTab(bt);
            }
            catch (Exception ex) { Log.Write("Open Messages", ex); }
        }

        static string Clip(string s, int n) { s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); return s.Length > n ? s.Substring(0, n - 1) + "…" : s; }

        void BoardNotify(Dictionary<string, object> r, bool viewing)
        {
            try
            {
                var list = r.ContainsKey("msgs") ? r["msgs"] as System.Collections.IEnumerable : null;
                if (list == null) return;
                int newCount = 0, newest = 0; string who = "", what = ""; bool urgent = false;
                foreach (var x in list)
                {
                    var d = x as Dictionary<string, object>; if (d == null) continue;
                    int id; int.TryParse(Convert.ToString(d["id"]), out id);
                    if (id > newest) newest = id;
                    if (id > boardNotified && id > cfg.BoardSeen && Str(d, "from") != cfg.BoardName) { newCount++; who = Str(d, "from"); what = Str(d, "text"); if (d.ContainsKey("urgent") && d["urgent"] is bool && (bool)d["urgent"]) urgent = true; }
                }
                bool first = boardNotified < 0;
                if (newest > boardNotified) boardNotified = newest;
                Reminders(list);
                if (newCount == 0) return;
                if (viewing && Form.ActiveForm == this) return;                       // you are reading the board right now
                string title = newCount == 1 && !first ? "Message from " + who : newCount + " new message" + (newCount > 1 ? "s" : "") + " in Messages";
                string body = newCount == 1 ? Clip(what, 110) : "Click to open";
                if (toast == null || toast.IsDisposed) toast = new ToastForm();
                if (urgent) title = "URGENT · " + title;
                string rw = newCount == 1 ? who : null;
                toast.Present(title, body, ShowBoard, urgent, rw == null ? (Action)null : () => ReplyTo(rw));
                if (Form.ActiveForm != this)
                {
                    var f = new FLASHWINFO { hwnd = Handle, dwFlags = 14, uCount = 3, dwTimeout = 0 };     // flash taskbar button until you come back
                    f.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(f);
                    FlashWindowEx(ref f);
                }
            }
            catch (Exception ex) { Log.Write("Notification", ex); }
        }

        // ---- reminders: a note with a time pops up (and stays) at that time for the right person
        void Reminders(System.Collections.IEnumerable list)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); bool fired = false;
            foreach (var x in list)
            {
                var d = x as Dictionary<string, object>; if (d == null || !d.ContainsKey("remind") || d["remind"] == null) continue;
                long rm; try { rm = Convert.ToInt64(d["remind"]); } catch { continue; }
                int id; int.TryParse(Convert.ToString(d["id"]), out id);
                bool done = d.ContainsKey("done") && d["done"] is bool && (bool)d["done"];
                string to = Str(d, "to"), from = Str(d, "from");
                bool mine = to == cfg.BoardName || (to == "Everyone" && from == cfg.BoardName);
                if (rm <= 0 || rm > now || now - rm > 12L * 3600 * 1000 || done || !mine || cfg.BoardFired.Contains(id)) continue;
                cfg.BoardFired.Add(id); fired = true;
                if (toast == null || toast.IsDisposed) toast = new ToastForm();
                toast.Present("⏰ Reminder", Clip(Str(d, "text"), 110), ShowBoard, true, null);
            }
            if (fired) { while (cfg.BoardFired.Count > 200) cfg.BoardFired.RemoveAt(0); cfg.Save(); }
        }

        void ReplyTo(string who)
        {
            try
            {
                var f = new ReplyForm(who, async text =>
                {
                    var r = await BoardCall("board_post", new Dictionary<string, object> { { "text", text }, { "to", who } });
                    if (!IsOk(r)) return MsgOf(r, "Could not send.");
                    var pb = BoardPoll(); return "";
                });
                f.Show();
            }
            catch (Exception ex) { Log.Write("Reply", ex); }
        }

        // patient ID in a note -> opens that patient's file in the One App tab
        void OpenPatient(string pid)
        {
            try
            {
                var t = tabs.Find(x => !x.IsBoard && !x.IsWa); if (t == null || t.View.CoreWebView2 == null) return;
                adminOpen = false; active = t; ShowActive(); t.Offline = false;
                t.View.CoreWebView2.Navigate(AppConfig.OneAppUrl + "?app=file&pid=" + pid);
                PushTab(t);
            }
            catch (Exception ex) { Log.Write("Open patient", ex); }
        }

        // ---- tray icon, unread badge, idle sign-out, zoom
        NotifyIcon tray; bool trayQuit, trayHinted, idleDone;
        System.Windows.Forms.Timer idleTimer;
        Icon baseIcon; IntPtr badgeHandle = IntPtr.Zero; int badgeShown = 0;
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        void SetupTray()
        {
            try
            {
                var menu = new ContextMenuStrip();
                menu.Items.Add("Open", null, (s, e) => OpenFromTray());
                menu.Items.Add("Sign out", null, async (s, e) => await SignOutAll());
                menu.Items.Add("Quit", null, (s, e) => { trayQuit = true; Close(); });
                tray = new NotifyIcon { Icon = Icon ?? SystemIcons.Application, Text = "Elhattab One App", ContextMenuStrip = menu, Visible = cfg.TrayOn };
                tray.DoubleClick += (s, e) => OpenFromTray();
            }
            catch (Exception ex) { Log.Write("Tray", ex); }
        }

        void OpenFromTray() { try { if (!Visible) Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); } catch { } }

        void UpdateBadge(int n)
        {
            try
            {
                if (n == badgeShown || baseIcon == null) return;
                badgeShown = n;
                Icon ic; IntPtr h = IntPtr.Zero;
                if (n <= 0) ic = baseIcon;
                else
                {
                    using (var bmp = new Bitmap(32, 32))
                    {
                        using (var g = Graphics.FromImage(bmp))
                        {
                            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                            using (var bi = baseIcon.ToBitmap()) g.DrawImage(bi, 0, 0, 32, 32);
                            var rc = new Rectangle(15, 15, 17, 17);
                            using (var br = new SolidBrush(Color.FromArgb(0xE0, 0x30, 0x30))) g.FillEllipse(br, rc);
                            using (var f = new Font("Segoe UI", 8f, FontStyle.Bold))
                            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                                g.DrawString(n > 9 ? "9+" : n.ToString(), f, Brushes.White, new RectangleF(rc.X - 2, rc.Y, rc.Width + 4, rc.Height), sf);
                        }
                        h = bmp.GetHicon(); ic = Icon.FromHandle(h);
                    }
                }
                Icon = ic; if (tray != null) tray.Icon = ic;
                if (badgeHandle != IntPtr.Zero) DestroyIcon(badgeHandle);
                badgeHandle = h;
            }
            catch (Exception ex) { Log.Write("Badge", ex); }
        }

        void HookZoom(WebView2 v)
        {
            try
            {
                v.ZoomFactor = cfg.Zoom >= 0.25 && cfg.Zoom <= 5 ? cfg.Zoom : 1.0;
                v.ZoomFactorChanged += (s, e) => { try { if (Math.Abs(v.ZoomFactor - cfg.Zoom) > 0.001) { cfg.Zoom = v.ZoomFactor; cfg.Save(); Toast("Zoom " + Math.Round(cfg.Zoom * 100) + "%"); } } catch { } };
            }
            catch (Exception ex) { Log.Write("Zoom", ex); }
        }

        // sign out of Messages and of the main page (idle timeout or tray menu); the page reloads to its sign-in screen
        async Task SignOutAll()
        {
            try
            {
                try { if (toast != null && !toast.IsDisposed) toast.Clear(); } catch { }
                if (active != null && active.IsWa) LeaveWa();                 // nobody is here: do not leave the chats on the screen
                if (!string.IsNullOrEmpty(cfg.BoardToken))
                {
                    try { await BoardCall("board_logout", new Dictionary<string, object> { { "pc", Environment.MachineName } }); } catch { }
                    cfg.BoardToken = ""; cfg.Save(); SendWho();
                }
                foreach (var t in tabs.ToArray())
                    if (!t.IsBoard && !t.IsWa && !t.Offline && t.View.CoreWebView2 != null)
                        try { await t.View.CoreWebView2.ExecuteScriptAsync("window.postMessage({clinicOut:1},'*')"); } catch { }
                await Task.Delay(700);
                foreach (var t in tabs.ToArray())
                    if (!t.IsBoard && !t.IsWa && t.View.CoreWebView2 != null) try { t.View.CoreWebView2.Reload(); } catch { }
                var bt = BoardTab(); if (bt != null) { bt.Unread = 0; PushTab(bt); }
                await BoardShowState(null);
            }
            catch (Exception ex) { Log.Write("Sign out", ex); }
        }

        void StartBoardTimer()
        {
            boardTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            boardTimer.Tick += async (s, e) =>
            {
                var bt = BoardTab();
                boardTimer.Interval = (bt != null && active == bt && !adminOpen) ? 20000 : 60000;     // gentle on the server's daily limit
                await BoardPoll();
                if (boardWait > 0) boardTimer.Interval = boardWait;
            };
            boardTimer.Start();
        }

        // ------------------------------------------------------------------ what's new (shown once after an update)
        void ShowWhatsNew()
        {
            try
            {
                string cur = Updater.CurrentText;
                if (cfg.LastVersion == cur) return;
                bool existing = cfg.HasPin || cfg.Links.Count > 0;
                cfg.LastVersion = cur; cfg.Save();
                string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "whatsnew.txt");
                if (!existing || !File.Exists(f)) return;
                var lines = new List<object>();
                foreach (var ln in File.ReadAllLines(f, System.Text.Encoding.UTF8)) if (ln.Trim().Length > 0) lines.Add(ln.Trim());
                if (lines.Count == 0) return;
                adminOpen = true; ShowActive();                       // hide the portal so the note is visible
                Send(new Dictionary<string, object> { { "t", "whatsnew" }, { "version", cur }, { "lines", lines } });
            }
            catch { }
        }

        // ------------------------------------------------------------------ updates
        void StartUpdates()
        {
            updTimer = new System.Windows.Forms.Timer { Interval = 4 * 60 * 60 * 1000 };
            var _ = DoCheckUpdate(false);
            updTimer.Tick += (s, e) => { var __ = DoCheckUpdate(false); };
            updTimer.Start();
        }

        async Task DoCheckUpdate(bool manual)
        {
            if (manual) SendOnUi(new Dictionary<string, object> { { "t", "update" }, { "state", "downloading" }, { "msg", "Checking..." } });
            var r = await Task.Run(() => Updater.CheckAndDownload());
            if (updTimer != null) updTimer.Interval = r.State == "error" ? 10 * 60 * 1000 : 4 * 60 * 60 * 1000;      // no internet yet (PC just switched on): try again in 10 minutes
            if (r.State == "none" && !manual) return;
            if (r.State == "error") Log.Write("Update check: " + r.Msg);
            if (r.State == "error" && !manual) return;
            SendOnUi(new Dictionary<string, object> { { "t", "update" }, { "state", r.State }, { "version", r.Version ?? "" }, { "msg", r.Msg ?? "" } });
        }

        // ------------------------------------------------------------------ windows
        // ---- one sign-in: the website (One App page) tells the app who is signed in, and when they sign out
        async void OnPortalAuth(string json, string src)
        {
            try
            {
                Uri u; if (!Uri.TryCreate(src, UriKind.Absolute, out u) || !(u.Host.EndsWith("script.google.com", StringComparison.OrdinalIgnoreCase) || string.Equals(u.Host, AppConfig.OneAppHost, StringComparison.OrdinalIgnoreCase) || string.Equals(u.Host, AppConfig.OneAppOldHost, StringComparison.OrdinalIgnoreCase))) return;
                object o = ser.DeserializeObject(json);
                var d = o as Dictionary<string, object>;
                var bt = BoardTab();
                if (d == null)                                                  // signed out on the website
                {
                    if (!string.IsNullOrEmpty(cfg.BoardToken))
                    {
                        cfg.BoardToken = ""; cfg.Save(); SendWho();
                        if (bt != null) { bt.Unread = 0; PushTab(bt); }
                        await BoardShowState(null);
                    }
                    return;
                }
                string name = Str(d, "name"), tk = Str(d, "tk");
                if (name.Length == 0 || tk.Length == 0) return;
                if (cfg.BoardName == name && cfg.BoardToken == tk) return;
                if (cfg.BoardName != name) { cfg.BoardSeen = 0; }
                cfg.BoardName = name; cfg.BoardToken = tk; boardFirst = true; cfg.Save(); SendWho();
                await BoardPoll();
            }
            catch (Exception ex) { Log.Write("Portal sign-in sync", ex); }
        }

        // runs in every frame of the portal page. Top frame: passes the page's messages to the app.
        // Page frame (or the top page on the clinic's own site): clears the saved sign-in once per app launch (so closing the app signs you out)
        // and reports sign-in / sign-out. The clear happens once per launch only, so the One App's section tabs keep the one sign-in.
        static readonly string ClinicHostsJs = "['" + AppConfig.OneAppHost.ToLowerInvariant() + "','" + AppConfig.OneAppOldHost.ToLowerInvariant() + "']";
        const string AuthJs = @"(function(){try{
var LID='{{LID}}',HOSTS={{HOSTS}};
function sendKey(a){try{if(window.top===window)window.chrome.webview.postMessage('clinicKey:'+a);else window.top.postMessage({clinicKey:a},'*');}catch(x){}}
window.addEventListener('keydown',function(e){
  if(e.repeat)return; var k=e.key,a=null;
  if(!e.ctrlKey&&!e.altKey&&!e.shiftKey&&k==='F5')a='reload';
  else if(e.ctrlKey&&!e.altKey&&!e.shiftKey&&(k==='r'||k==='R'))a='reload';
  else if(!e.ctrlKey&&!e.altKey&&!e.shiftKey&&k==='F11')a='full';
  else if(e.altKey&&!e.ctrlKey&&k==='ArrowLeft')a='back';
  else if(e.altKey&&!e.ctrlKey&&k==='ArrowRight')a='forward';
  else if(e.ctrlKey&&e.shiftKey&&!e.altKey&&(k==='a'||k==='A'))a='gear';
  if(!a)return; e.preventDefault(); e.stopPropagation(); sendKey(a);
},true);
window.addEventListener('message',function(e){var d=e.data;if(!d||typeof d!=='object'||!d.clinicOut)return;
  try{['app_nm','app_tk','nm','tk','inv2_nm','inv2_tk'].forEach(function(k){window.localStorage.removeItem(k);});}catch(x){}
  try{var f=document.getElementsByTagName('iframe');for(var i=0;i<f.length;i++)f[i].contentWindow.postMessage({clinicOut:1},'*');}catch(x){}});
var isTop=window.top===window;
if(isTop){
  window.addEventListener('message',function(e){var d=e.data;if(!d||typeof d!=='object')return;
    if(typeof d.clinicKey==='string'){try{window.chrome.webview.postMessage('clinicKey:'+d.clinicKey);}catch(x){}return;}
    if(typeof d.clinicAuth!=='undefined'){try{window.chrome.webview.postMessage('clinicAuth:'+JSON.stringify(d.clinicAuth));}catch(x){}}});
  // On the clinic's own site the One App is the top page and its sections (patient entry, inventory) are frames of the SAME site,
  // so they share one saved sign-in. Clear it here, before the page reads it, so a frame opened later never wipes it again.
  if(HOSTS.indexOf(String(location.hostname).toLowerCase())<0)return;
}
var ls; try{ls=window.localStorage;ls.getItem('x');}catch(e){return;}
if(ls.getItem('clinic_launch')!==LID){['app_nm','app_tk','nm','tk','inv2_nm','inv2_tk'].forEach(function(k){ls.removeItem(k);});ls.setItem('clinic_launch',LID);}
var last='';
function tick(){
  if(!document.getElementById('outb'))return;
  var n=ls.getItem('app_nm')||'',t=ls.getItem('tk')||ls.getItem('app_tk')||'',k=(n&&t)?n+'|'+t:'';
  if(k===last)return; last=k;
  var a=k?{name:n,tk:t}:null;
  try{if(isTop)window.chrome.webview.postMessage('clinicAuth:'+JSON.stringify(a));else window.top.postMessage({clinicAuth:a},'*');}catch(e){}
}
setInterval(tick,1500);tick();
}catch(e){}})();";

        void ToggleFull()
        {
            if (!full) { prevState = WindowState; prevBorder = FormBorderStyle; FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Normal; WindowState = FormWindowState.Maximized; full = true; }
            else { FormBorderStyle = prevBorder; WindowState = prevState; full = false; }
            SendWindow();
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static bool GetStartup() { try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("ElhattabPortals") != null; } catch { return false; } }
        static void SetStartup(bool on)
        {
            if (AppConfig.TestDir != null) return;               // self-test
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue("ElhattabPortals", "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue("ElhattabPortals", false);
                }
            }
            catch { }
        }

        // lets a portal page show a number on its tab:  window.top.postMessage({clinicBadge: 3}, '*')
        const string BadgeJs = @"(function(){try{
if(window.top!==window)return;
var base=null;
window.addEventListener('message',function(e){
  var d=e.data; if(!d||typeof d.clinicBadge!=='number')return;
  if(base===null||!/^\(\d+\)\s/.test(document.title))base=document.title.replace(/^\(\d+\)\s*/,'');
  var n=Math.max(0,Math.floor(d.clinicBadge));
  document.title=n>0?'('+n+') '+base:base;
});
}catch(e){}})();";

        const string HideBannerJs = @"(function(){try{
if(window.top!==window)return;
if(!/(^|\.)script\.google\.com$/i.test(location.hostname))return;
function fix(){
  var f=document.getElementById('sandboxFrame')||document.getElementById('userHtmlFrame');
  if(!f){var fs=document.getElementsByTagName('iframe');var bw=0;for(var k=0;k<fs.length;k++){var r=fs[k].getBoundingClientRect();if(r.width*r.height>bw){bw=r.width*r.height;f=fs[k];}}}
  if(!f)return;
  var n=f;
  while(n&&n!==document.body){
    var p=n.parentNode; if(!p)break;
    for(var i=0;i<p.children.length;i++){var c=p.children[i];
      if(c!==n&&c.tagName!=='SCRIPT'&&c.tagName!=='STYLE'&&c.tagName!=='LINK')c.style.setProperty('display','none','important');}
    n=p;
  }
  var s=f.style;
  s.setProperty('position','fixed','important');s.setProperty('top','0','important');s.setProperty('left','0','important');
  s.setProperty('width','100%','important');s.setProperty('height','100%','important');s.setProperty('border','0','important');
  document.documentElement.style.setProperty('overflow','hidden','important');
  if(document.body)document.body.style.setProperty('margin','0','important');
}
function start(){fix();new MutationObserver(fix).observe(document.documentElement,{childList:true,subtree:true});}
if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',start);else start();
}catch(e){}})();";

        const string ServerErrorHtml = @"<!doctype html><html><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>
<style>body{margin:0;height:100vh;display:flex;align-items:center;justify-content:center;background:#F8F3E4;color:#334E3D;font-family:'Segoe UI',Tahoma,Arial,sans-serif;text-align:center}
.b{max-width:440px;padding:30px}h1{font-size:22px;margin:0 0 8px}p{margin:4px 0;color:#555}
button{margin-top:22px;background:#334E3D;color:#C2A44D;border:0;border-radius:10px;padding:14px 34px;font-size:17px;font-weight:bold;cursor:pointer}
.rule{width:70px;height:3px;background:#C2A44D;margin:16px auto}</style></head><body><div class='b'>
<h1>The website has a problem</h1><h1 dir='rtl'>توجد مشكلة في الموقع</h1><div class='rule'></div>
<p>Your internet is working. The website answered with error {{CODE}}, so the problem is on the website's side.</p>
<p dir='rtl'>الإنترنت يعمل. الموقع رد بالخطأ {{CODE}}، فالمشكلة من جهة الموقع.</p>
<button onclick=""window.chrome.webview.postMessage('retry')"">Retry &nbsp;/&nbsp; إعادة المحاولة</button>
<p id='w' style='margin-top:18px;font-size:13px'></p><p id='wa' dir='rtl' style='font-size:13px'></p></div>
<script>
var left={{WAIT}};
function show(){document.getElementById('w').textContent='Trying again automatically in '+left+' s';document.getElementById('wa').textContent='إعادة المحاولة تلقائيًا بعد '+left+' ث';}
show();setInterval(function(){if(left>0){left--;show();if(left===0)window.chrome.webview.postMessage('retry');}},1000);
</script></body></html>";

        const string OfflineHtml = @"<!doctype html><html><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>
<style>body{margin:0;height:100vh;display:flex;align-items:center;justify-content:center;background:#F8F3E4;color:#334E3D;font-family:'Segoe UI',Tahoma,Arial,sans-serif;text-align:center}
.b{max-width:420px;padding:30px}h1{font-size:22px;margin:0 0 8px}p{margin:4px 0;color:#555}
button{margin-top:22px;background:#334E3D;color:#C2A44D;border:0;border-radius:10px;padding:14px 34px;font-size:17px;font-weight:bold;cursor:pointer}
.rule{width:70px;height:3px;background:#C2A44D;margin:16px auto}</style></head><body><div class='b'>
<h1>No internet connection</h1><h1 dir='rtl'>لا يوجد اتصال بالإنترنت</h1><div class='rule'></div>
<p>Check the internet, then try again.</p><p dir='rtl'>تأكد من الإنترنت ثم حاول مرة أخرى.</p>
<button onclick=""window.chrome.webview.postMessage('retry')"">Retry &nbsp;/&nbsp; إعادة المحاولة</button>
<p id='w' style='margin-top:18px;font-size:13px'></p><p id='wa' dir='rtl' style='font-size:13px'></p></div>
<script>
var N={{WAIT}},left=N;
function show(){document.getElementById('w').textContent='Trying again automatically in '+left+' s';document.getElementById('wa').textContent='إعادة المحاولة تلقائيًا بعد '+left+' ث';}
function go(){window.chrome.webview.postMessage('retry');}
function check(){var c=new AbortController();var t=setTimeout(function(){c.abort();},6000);
  fetch('https://www.gstatic.com/generate_204',{mode:'no-cors',cache:'no-store',signal:c.signal}).then(function(){clearTimeout(t);go();}).catch(function(){clearTimeout(t);left=N;show();});}
window.addEventListener('online',go);
show();setInterval(function(){if(left>0){left--;show();if(left===0){document.getElementById('w').textContent='Checking...';check();}}},1000);
</script></body></html>";
    }
}
