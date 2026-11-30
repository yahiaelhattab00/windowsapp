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
    public class MainForm : Form
    {
        const int ChromeCss = 52;   // height of the toolbar drawn by ui/index.html (no tab strip any more)
        class Tab { public string Id; public LinkItem Link; public WebView2 View; public bool Loading, Offline; public int Fails; public System.Windows.Forms.Timer Auto; public int Recoveries; public bool IsBoard; public int Unread; public DateTime RecoverStart = DateTime.MinValue; }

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
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            RestoreWindow();
            if (string.IsNullOrEmpty(cfg.LaunchId)) { cfg.LaunchId = Guid.NewGuid().ToString("N"); cfg.Save(); }
            shell = new WebView2 { Dock = DockStyle.Fill };
            Controls.Add(shell);
            Load += async (s, e) => await Boot();
            Resize += (s, e) => LayoutViews();
            DpiChanged += (s, e) => LayoutViews();
            FormClosing += (s, e) => { try { if (toast != null) toast.Dispose(); } catch { } BoardSignOutOnExit(); SaveWindow(); if (shellReady) Updater.MarkHealthy(); quitting = true; };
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
                if (active != null) cfg.LastTab = active.Link.Url;
                cfg.Save();
            }
            catch { }
        }

        int ChromePx { get { return (int)Math.Round(ChromeCss * DeviceDpi / 96.0); } }

        void LayoutViews()
        {
            foreach (var t in tabs)
                t.View.SetBounds(0, ChromePx, ClientSize.Width, Math.Max(0, ClientSize.Height - ChromePx));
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
                HookKeys(shell);
                var cw = shell.CoreWebView2;
                cw.Settings.AreDefaultContextMenusEnabled = false;
                cw.Settings.AreDevToolsEnabled = false;
                cw.Settings.IsStatusBarEnabled = false;
                cw.Settings.IsZoomControlEnabled = false;
                cw.SetVirtualHostNameToFolderMapping("app.local", Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.Allow);
                cw.WebMessageReceived += (s, e) => OnShellMessage(e.WebMessageAsJson);
                cw.NavigationCompleted += async (s, e) => { await InitShell(); };
                cw.Navigate("https://app.local/index.html");
            }
            catch (Exception ex)
            {
                Log.Write("Start failed", ex);
                MessageBox.Show("The app could not start.\r\n\r\nIf this PC says WebView2 is missing, install the 'Microsoft Edge WebView2 Runtime' from Microsoft (free), then open the app again.\r\n\r\n" + ex.Message,
                    "Elhattab Portals", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
            if (shellReady) return;
            shellReady = true;
            await BuildTabs();
            Send(new Dictionary<string, object> { { "t", "init" }, { "tabs", TabList() }, { "active", active == null ? "" : active.Id }, { "version", Updater.CurrentText }, { "firstRun", !cfg.HasPin && cfg.Links.Count == 0 } });
            foreach (var t in tabs) PushTab(t);
            ShowWhatsNew();
            var _ = PullShared();
            StartUpdates();
            StartBoardTimer();
            var ok = new System.Windows.Forms.Timer { Interval = 8000 };
            ok.Tick += (s2, e2) => { ok.Stop(); Updater.MarkHealthy(); };      // still running after 8 seconds = the update is good
            ok.Start();
        }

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
        async Task BuildTabs()
        {
            string keepUrl = active == null ? cfg.LastTab : active.Link.Url;
            foreach (var t in tabs) { if (t.Auto != null) { t.Auto.Stop(); t.Auto.Dispose(); } Controls.Remove(t.View); t.View.Dispose(); }
            tabs.Clear(); active = null;
            int n = 0;
            foreach (var l in cfg.Links)
            {
                var t = new Tab { Id = "t" + (++n), Link = l };
                t.View = new WebView2();
                Controls.Add(t.View);
                tabs.Add(t);
            }
            if (BoardEnabled)
            {
                var bt = new Tab { Id = "t" + (++n), Link = new LinkItem("Messages", "about:board"), IsBoard = true };
                bt.View = new WebView2();
                Controls.Add(bt.View);
                tabs.Add(bt);
            }
            LayoutViews();
            foreach (var t in tabs) { var tt = t; await StartView(tt); }
            active = tabs.Find(x => x.Link.Url == keepUrl) ?? (tabs.Count > 0 ? tabs[0] : null);
            ShowActive();
        }

        void ShowActive()
        {
            foreach (var t in tabs) t.View.Visible = !adminOpen && t == active;
            if (active != null && !adminOpen) { active.View.BringToFront(); }
        }

        async Task StartView(Tab t)
        {
            if (t.IsBoard) { await StartBoardView(t); return; }
            try
            {
                await t.View.EnsureCoreWebView2Async(env);
                var cw = t.View.CoreWebView2;
                cw.Settings.AreDevToolsEnabled = false;
                cw.Settings.IsStatusBarEnabled = false;
                await cw.AddScriptToExecuteOnDocumentCreatedAsync(HideBannerJs);
                await cw.AddScriptToExecuteOnDocumentCreatedAsync(BadgeJs);
                await cw.AddScriptToExecuteOnDocumentCreatedAsync(AuthJs.Replace("{{LID}}", cfg.LaunchId));
                HookKeys(t.View);
                cw.DocumentTitleChanged += (s, e) => PushTab(t);
                cw.ProcessFailed += (s, e) => OnProcessFailed(t, e);
                SetupAutoRefresh(t);
                cw.NavigationStarting += (s, e) =>
                {
                    Uri u;
                    if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out u)) return;
                    if (u.Scheme == "tel" || u.Scheme == "mailto" || u.Scheme == "sms" || u.Scheme == "whatsapp") { e.Cancel = true; OpenExternal(e.Uri); return; }
                    if (u.Scheme != "data") t.Offline = false;
                    t.Loading = true; PushTab(t);
                };
                cw.NavigationCompleted += (s, e) =>
                {
                    t.Loading = false;
                    if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && !t.Offline)
                    {
                        t.Offline = true; t.Fails++;
                        Log.Write("Could not load " + t.Link.Title + " (" + e.WebErrorStatus + ")");
                        int wait = Math.Min(60, 5 * (1 << Math.Min(t.Fails - 1, 4)));      // 5, 10, 20, 40, 60 seconds
                        cw.NavigateToString(OfflineHtml.Replace("{{WAIT}}", wait.ToString()));
                    }
                    else if (e.IsSuccess && !t.Offline) t.Fails = 0;
                    PushTab(t);
                };
                cw.SourceChanged += (s, e) => PushTab(t);
                cw.HistoryChanged += (s, e) => PushTab(t);
                cw.NewWindowRequested += (s, e) => { e.Handled = true; OpenExternal(e.Uri); };
                cw.WebMessageReceived += (s, e) =>
                {
                    string m; try { m = e.TryGetWebMessageAsString(); } catch { return; }
                    if (m == "retry") { t.Offline = false; cw.Navigate(t.Link.Url); }
                    else if (m != null && m.StartsWith("clinicAuth:")) OnPortalAuth(m.Substring(11), cw.Source);
                };
                cw.Navigate(t.Link.Url);
            }
            catch (Exception ex) { Log.Write("Tab failed to start: " + t.Link.Title, ex); t.Loading = false; PushTab(t); }
        }

        void PushTab(Tab t)
        {
            if (quitting || t.View.CoreWebView2 == null) return;
            string host = "";
            try { Uri u; if (!t.IsBoard && !t.Offline && Uri.TryCreate(t.View.CoreWebView2.Source, UriKind.Absolute, out u) && u.Scheme.StartsWith("http")) host = u.Host; } catch { }
            Send(new Dictionary<string, object> {
                { "t", "tab" }, { "id", t.Id }, { "loading", t.Loading }, { "offline", t.Offline }, { "host", host }, { "badge", BadgeOf(t) },
                { "canBack", t.View.CoreWebView2.CanGoBack && !t.Offline }, { "canForward", t.View.CoreWebView2.CanGoForward } });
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

        static void OpenExternal(string url)
        {
            try
            {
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
            var cw = active == null ? null : active.View.CoreWebView2;
            switch (a)
            {
                case "select":
                    var t = tabs.Find(x => x.Id == Str(m, "id"));
                    if (t != null)
                    {
                        active = t; ShowActive();
                        if (t.IsBoard) { cfg.BoardSeen = Math.Max(cfg.BoardSeen, boardMax); cfg.Save(); t.Unread = 0; var pb = BoardPoll(); }
                        PushTab(t);
                    }
                    break;
                case "back": if (cw != null && cw.CanGoBack) cw.GoBack(); break;
                case "forward": if (cw != null && cw.CanGoForward) cw.GoForward(); break;
                case "reload":
                    if (active != null) { if (active.Offline) { active.Offline = false; cw.Navigate(active.Link.Url); } else cw.Reload(); }
                    break;
                case "home": if (active != null) { active.Offline = false; cw.Navigate(active.IsBoard ? "https://app.local/board.html" : active.Link.Url); } break;
                case "full": ToggleFull(); break;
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
            Send(new Dictionary<string, object> { { "t", "adminData" }, { "links", links }, { "syncUrl", cfg.SyncUrl ?? "" }, { "startWithWindows", GetStartup() }, { "version", Updater.CurrentText }, { "boardOn", !cfg.BoardOff } });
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
                cfg.BoardOff = m.ContainsKey("boardOn") && m["boardOn"] is bool && !(bool)m["boardOn"];
                string np = Str(m, "newPin"); if (np.Length >= 4) cfg.SetPin(np);
                cfg.Normalize();
                cfg.Save();
                SetStartup(m.ContainsKey("startWithWindows") && m["startWithWindows"] is bool && (bool)m["startWithWindows"]);
                adminOpen = false; unlocked = false;
                await BuildTabs();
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
                Log.Write("Portal process problem in " + t.Link.Title + ": " + e.ProcessFailedKind);
                if (quitting) return;
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) { RestartApp("browser engine stopped"); return; }
                if ((DateTime.Now - t.RecoverStart).TotalMinutes > 2) { t.RecoverStart = DateTime.Now; t.Recoveries = 0; }
                if (++t.Recoveries > 3) { Log.Write("Giving up reloading " + t.Link.Title); return; }   // avoid an endless reload loop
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
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 4 >nul & start \"\" \"" + exe + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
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
        int boardMax;

        async Task StartBoardView(Tab t)
        {
            try
            {
                await t.View.EnsureCoreWebView2Async(env);
                var cw = t.View.CoreWebView2;
                HookKeys(t.View);
                cw.Settings.AreDevToolsEnabled = false;
                cw.Settings.IsStatusBarEnabled = false;
                cw.Settings.IsZoomControlEnabled = false;
                cw.SetVirtualHostNameToFolderMapping("app.local", Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.Allow);
                cw.WebMessageReceived += (s, e) => OnBoardMessage(e.WebMessageAsJson);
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
                cfg.BoardToken = ""; cfg.Save();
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
                    case "login":
                        {
                            var r = await Sync.Post(cfg.SyncUrl, new Dictionary<string, object> { { "action", "board_login" }, { "name", Str(m, "name") }, { "pw", Str(m, "pw") } });
                            object tk;
                            if (IsOk(r) && r.TryGetValue("token", out tk) && tk != null)
                            {
                                cfg.BoardName = Str(m, "name"); cfg.BoardToken = Convert.ToString(tk); boardFirst = true; cfg.Save();
                                await BoardPoll();
                            }
                            else ToBoard(new Dictionary<string, object> { { "t", "loginResult" }, { "ok", false }, { "msg", MsgOf(r, "Could not sign in.") } });
                            break;
                        }
                    case "logout": try { await BoardCall("board_logout", new Dictionary<string, object> { { "pc", Environment.MachineName } }); } catch { } cfg.BoardToken = ""; cfg.Save(); var bt0 = BoardTab(); if (bt0 != null) { bt0.Unread = 0; PushTab(bt0); } await BoardShowState(null); break;
                    case "post":
                        {
                            var r = await BoardCall("board_post", new Dictionary<string, object> { { "text", Str(m, "text") }, { "to", Str(m, "to") } });
                            ToBoard(new Dictionary<string, object> { { "t", "postResult" }, { "ok", IsOk(r) }, { "msg", MsgOf(r, "") } });
                            if (IsOk(r)) await BoardPoll();
                            break;
                        }
                    case "done":
                        await BoardCall("board_done", new Dictionary<string, object> { { "id", m["id"] }, { "done", m.ContainsKey("done") && m["done"] is bool && (bool)m["done"] } });
                        await BoardPoll(); break;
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
                var r = await BoardCall("board_list", new Dictionary<string, object> { { "pc", Environment.MachineName }, { "ver", Updater.CurrentText } });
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
                bool viewing = bt != null && active == bt && !adminOpen;
                if (viewing) { if (maxId > cfg.BoardSeen) { cfg.BoardSeen = maxId; cfg.Save(); } unread = 0; }
                if (bt != null) { bt.Unread = unread; PushTab(bt); }
                ToBoard(new Dictionary<string, object> { { "t", "list" }, { "me", Str(r, "me") }, { "msgs", r["msgs"] }, { "names", r.ContainsKey("names") ? r["names"] : null }, { "sessions", r.ContainsKey("sessions") ? r["sessions"] : null } });
                BoardNotify(r, viewing);
            }
            catch (Exception ex) { Log.Write("Message check failed", ex); }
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
                int newCount = 0, newest = 0; string who = "", what = "";
                foreach (var x in list)
                {
                    var d = x as Dictionary<string, object>; if (d == null) continue;
                    int id; int.TryParse(Convert.ToString(d["id"]), out id);
                    if (id > newest) newest = id;
                    if (id > boardNotified && id > cfg.BoardSeen && Str(d, "from") != cfg.BoardName) { newCount++; who = Str(d, "from"); what = Str(d, "text"); }
                }
                bool first = boardNotified < 0;
                if (newest > boardNotified) boardNotified = newest;
                if (newCount == 0) return;
                if (viewing && Form.ActiveForm == this) return;                       // you are reading the board right now
                string title = newCount == 1 && !first ? "Message from " + who : newCount + " new message" + (newCount > 1 ? "s" : "") + " in Messages";
                string body = newCount == 1 ? Clip(what, 110) : "Click to open";
                if (toast == null || toast.IsDisposed) toast = new ToastForm();
                toast.Present(title, body, ShowBoard);
                if (Form.ActiveForm != this)
                {
                    var f = new FLASHWINFO { hwnd = Handle, dwFlags = 14, uCount = 3, dwTimeout = 0 };     // flash taskbar button until you come back
                    f.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(f);
                    FlashWindowEx(ref f);
                }
            }
            catch (Exception ex) { Log.Write("Notification", ex); }
        }

        void StartBoardTimer()
        {
            boardTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            boardTimer.Tick += async (s, e) =>
            {
                var bt = BoardTab();
                boardTimer.Interval = (bt != null && active == bt && !adminOpen) ? 20000 : 60000;     // gentle on the Google quota
                await BoardPoll();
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
            var _ = DoCheckUpdate(false);
            updTimer = new System.Windows.Forms.Timer { Interval = 4 * 60 * 60 * 1000 };
            updTimer.Tick += (s, e) => { var __ = DoCheckUpdate(false); };
            updTimer.Start();
        }

        async Task DoCheckUpdate(bool manual)
        {
            if (manual) SendOnUi(new Dictionary<string, object> { { "t", "update" }, { "state", "downloading" }, { "msg", "Checking..." } });
            var r = await Task.Run(() => Updater.CheckAndDownload());
            if (r.State == "none" && !manual) return;
            if (r.State == "error") Log.Write("Update check: " + r.Msg);
            if (r.State == "error" && !manual) return;
            SendOnUi(new Dictionary<string, object> { { "t", "update" }, { "state", r.State }, { "version", r.Version ?? "" }, { "msg", r.Msg ?? "" } });
        }

        // ------------------------------------------------------------------ windows
        // ---- keyboard shortcuts: handled here because the key presses go to whichever page has focus (usually the portal), not to the toolbar
        void HookKeys(WebView2 v)
        {
            try
            {
                v.CoreWebView2Controller.AcceleratorKeyPressed += (s, e) =>
                {
                    try
                    {
                        if (e.KeyEventKind != CoreWebView2KeyEventKind.KeyDown && e.KeyEventKind != CoreWebView2KeyEventKind.SystemKeyDown) return;
                        if (e.PhysicalKeyStatus.WasKeyDown) return;                       // ignore key repeat
                        var k = (Keys)e.VirtualKey;
                        bool ctrl = (Control.ModifierKeys & Keys.Control) != 0, alt = (Control.ModifierKeys & Keys.Alt) != 0, shift = (Control.ModifierKeys & Keys.Shift) != 0;
                        string act = null;
                        if (!ctrl && !alt && !shift && k == Keys.F5) act = "reload";
                        else if (ctrl && !alt && !shift && k == Keys.R) act = "reload";
                        else if (!ctrl && !alt && !shift && k == Keys.F11) act = "full";
                        else if (alt && !ctrl && k == Keys.Left) act = "back";
                        else if (alt && !ctrl && k == Keys.Right) act = "forward";
                        else if (ctrl && shift && !alt && k == Keys.A) act = "gear";
                        if (act == null) return;
                        e.Handled = true;
                        BeginInvoke((Action)(() => OnShellMessage("{\"a\":\"" + act + "\"}")));
                    }
                    catch (Exception ex) { Log.Write("Shortcut", ex); }
                };
            }
            catch (Exception ex) { Log.Write("Shortcuts could not be hooked", ex); }
        }

        // ---- one sign-in: the website (One App page) tells the app who is signed in, and when they sign out
        async void OnPortalAuth(string json, string src)
        {
            try
            {
                Uri u; if (!Uri.TryCreate(src, UriKind.Absolute, out u) || !u.Host.EndsWith("script.google.com", StringComparison.OrdinalIgnoreCase)) return;
                object o = ser.DeserializeObject(json);
                var d = o as Dictionary<string, object>;
                var bt = BoardTab();
                if (d == null)                                                  // signed out on the website
                {
                    if (!string.IsNullOrEmpty(cfg.BoardToken))
                    {
                        cfg.BoardToken = ""; cfg.Save();
                        if (bt != null) { bt.Unread = 0; PushTab(bt); }
                        await BoardShowState(null);
                    }
                    return;
                }
                string name = Str(d, "name"), tk = Str(d, "tk");
                if (name.Length == 0 || tk.Length == 0) return;
                if (cfg.BoardName == name && cfg.BoardToken == tk) return;
                if (cfg.BoardName != name) { cfg.BoardSeen = 0; }
                cfg.BoardName = name; cfg.BoardToken = tk; boardFirst = true; cfg.Save();
                await BoardPoll();
            }
            catch (Exception ex) { Log.Write("Portal sign-in sync", ex); }
        }

        // runs in every frame of the portal page. Top frame: passes the page's messages to the app.
        // Page frame: clears the saved sign-in once per app launch (so closing the app signs you out) and reports sign-in / sign-out.
        const string AuthJs = @"(function(){try{
var LID='{{LID}}';
if(window.top===window){
  window.addEventListener('message',function(e){var d=e.data;if(!d||typeof d!=='object'||typeof d.clinicAuth==='undefined')return;
    try{window.chrome.webview.postMessage('clinicAuth:'+JSON.stringify(d.clinicAuth));}catch(x){}});
  return;
}
var ls; try{ls=window.localStorage;ls.getItem('x');}catch(e){return;}
if(ls.getItem('clinic_launch')!==LID){['app_nm','app_tk','nm','tk','inv2_nm','inv2_tk'].forEach(function(k){ls.removeItem(k);});ls.setItem('clinic_launch',LID);}
var last='';
function tick(){
  if(!document.getElementById('outb'))return;
  var n=ls.getItem('app_nm')||'',t=ls.getItem('tk')||ls.getItem('app_tk')||'',k=(n&&t)?n+'|'+t:'';
  if(k===last)return; last=k;
  try{window.top.postMessage({clinicAuth:k?{name:n,tk:t}:null},'*');}catch(e){}
}
setInterval(tick,1500);tick();
}catch(e){}})();";

        void ToggleFull()
        {
            if (!full) { prevState = WindowState; prevBorder = FormBorderStyle; FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Normal; WindowState = FormWindowState.Maximized; full = true; }
            else { FormBorderStyle = prevBorder; WindowState = prevState; full = false; }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static bool GetStartup() { try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("ElhattabPortals") != null; } catch { return false; } }
        static void SetStartup(bool on)
        {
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
function show(){document.getElementById('w').textContent='Trying again automatically in '+left+' s';document.getElementById('wa').textContent='إعادة المحاولة تلقائياً بعد '+left+' ث';}
function go(){window.chrome.webview.postMessage('retry');}
function check(){var c=new AbortController();var t=setTimeout(function(){c.abort();},6000);
  fetch('https://www.gstatic.com/generate_204',{mode:'no-cors',cache:'no-store',signal:c.signal}).then(function(){clearTimeout(t);go();}).catch(function(){clearTimeout(t);left=N;show();});}
window.addEventListener('online',go);
show();setInterval(function(){if(left>0){left--;show();if(left===0){document.getElementById('w').textContent='Checking...';check();}}},1000);
</script></body></html>";
    }
}
