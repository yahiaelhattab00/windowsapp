using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ElhattabXRay
{
    /// <summary>The clinic app (app.elhattab.online) as a page of this window: schedule, patients, money, stock, messages and the
    /// rest, the same live website with the same sign-in and permissions. It starts only when it is first opened, runs in Edge
    /// WebView2's own process, and nothing of the X-ray side waits for it: if it can't open, only this page says so.</summary>
    public class ClinicWebPage : Panel
    {
        /// <summary>The patient new X-rays go to now (null = the Inbox).</summary>
        public Func<Patient> Taking;
        public Action<Patient> OpenHere;
        public new Action Leave;      // back to the X-rays (not the Windows Forms event of that name)
        readonly Panel bar = new Panel { Dock = DockStyle.Top, Height = 54 }, body = new Panel { Dock = DockStyle.Fill };
        readonly Pill back, open, reload, again;
        readonly Label takes, note;
        readonly Timer tick = new Timer { Interval = 1000 };
        static ClinicWebPage latest;
        static ClinicWebView web;            // one page, kept while the colours or the size of this window change
        string told = ""; DateTime toldAt;

        /// <summary>Somebody wrote in the clinic page in the last hour: an update must not close it now.</summary>
        public static bool Busy { get { return web != null && web.InUse && (DateTime.Now - web.Typed).TotalMinutes < 60; } }

        public ClinicWebPage()
        {
            if (latest != null) latest.tick.Dispose(); latest = this;
            Dock = DockStyle.Fill; BackColor = Theme.Back; Visible = false;
            bar.BackColor = body.BackColor = Theme.Back;
            back = Theme.Btn("X-rays", (s, e) => { if (Leave != null) Leave(); }); back.Glyph = "\uE72B"; back.AutoWidth();
            open = Theme.Btn("Open in X-Ray", (s, e) => { var p = Here(); if (p != null && OpenHere != null) OpenHere(p); }, 0, true); open.AutoWidth(); open.Visible = false;
            reload = Theme.Btn("Reload", (s, e) => { Activity.Use("web.reload"); if (web != null) web.Reload(body); }); reload.Glyph = "\uE72C"; reload.AutoWidth();
            takes = new Label { AutoSize = false, AutoEllipsis = true, Height = 36, Font = Theme.Bold, ForeColor = Theme.Dim, BackColor = Theme.Back, TextAlign = ContentAlignment.MiddleRight };
            bar.Controls.Add(back); bar.Controls.Add(reload); bar.Controls.Add(open); bar.Controls.Add(takes);
            bar.Layout += (s, e) => LayBar();
            note = new Label { AutoSize = false, Font = Theme.UiFont, ForeColor = Theme.Text, BackColor = Theme.Back, TextAlign = ContentAlignment.BottomCenter };
            again = Theme.Btn("Try again", (s, e) =>
            {
                if (web != null && web.Now == ClinicWebView.State.Missing) { ClinicWebView.Outside("https://go.microsoft.com/fwlink/p/?LinkId=2124703"); return; }
                Start(null);
            }, 0, true); again.Visible = false;
            body.Controls.Add(note); body.Controls.Add(again);
            body.Layout += (s, e) => { note.SetBounds(20, 0, Math.Max(10, body.Width - 40), body.Height / 2); again.Location = new Point((body.Width - again.Width) / 2, body.Height / 2 + 16); };
            Controls.Add(body); Controls.Add(bar);
            tick.Tick += (s, e) => { if (Visible) Refresh_(); };
            if (web != null) web.MoveTo(body, this);
        }

        protected override void Dispose(bool disposing) { if (disposing) tick.Dispose(); base.Dispose(disposing); }

        void LayBar()
        {
            int x = 0, y = (bar.Height - back.Height) / 2;
            foreach (var b in new[] { back, reload, open }) { if (b == open && !open.Visible) continue; b.Location = new Point(x, y); x += b.Width + Theme.Z(8); }
            takes.SetBounds(x + 8, (bar.Height - takes.Height) / 2, Math.Max(10, bar.Width - x - 14), takes.Height);
        }

        /// <summary>Shows the page; with a patient, also their file in the clinic app.</summary>
        public void Open(Patient p)
        {
            Activity.Use(p == null ? "web.open" : "web.file");
            told = "";
            Visible = true; BringToFront(); tick.Start();
            Start(p);
            Refresh_();
        }

        public void Closed_() { tick.Stop(); Visible = false; if (web != null) try { web.Hidden(); } catch (Exception ex) { Log.Write("Clinic page", ex); } }

        void Start(Patient p)
        {
            try { StartNow(p); }
            catch (Exception ex) { Log.Write("Clinic page can't start", ex); Say("The clinic app can't open inside this window on this PC.\n" + ex.Message, "Try again"); }
        }

        // its own method: the WebView2 files are looked for only here, so a PC where they are missing still opens X-Ray
        [MethodImpl(MethodImplOptions.NoInlining)]
        void StartNow(Patient p)
        {
            if (web == null) web = new ClinicWebView();
            web.Owner = this;
            web.Shown(body);
            if (p != null) web.OpenFile(p);
        }

        internal void Tell(string text) { told = text; toldAt = DateTime.Now; Refresh_(); }

        void Say(string text, string button) { note.Text = text; note.Visible = true; again.Visible = button != null; if (button != null) { again.Text = button; again.AutoWidth(); } body.PerformLayout(); }

        /// <summary>The patient on this PC whose file is open in the clinic page, null when none is open or they aren't here.</summary>
        internal Patient Here()
        {
            var b = web == null ? null : web.On; if (b == null) return null;
            if (!ReferenceEquals(b, hereFor)) { hereFor = b; try { here = ClinicSync.Match(b, Store.Patients); } catch (Exception ex) { here = null; Log.Write("Clinic page patient", ex); } }
            return here;
        }
        ClinicSync.Booking hereFor; Patient here;

        internal void Refresh_()
        {
            try
            {
                var p = Here(); bool was = open.Visible;
                string want = p == null ? "" : "Open " + First(p.Name) + " in X-Ray";
                if (p != null && open.Text != want) { open.Text = want; open.AutoWidth(); was = false; }
                open.Visible = p != null; if (was != open.Visible) bar.PerformLayout();

                // the clinic page can show another patient than the one new X-rays go to: say it in words, in orange
                var to = Taking == null ? null : Taking();
                bool other = to != null && web != null && web.On != null && (p == null || p.Id != to.Id);
                string t = to == null ? "New X-rays go to the Inbox" : "New X-rays go to " + to.Name + (other ? ", not to the patient on this page" : "");
                if (told != "" && (DateTime.Now - toldAt).TotalSeconds < 12) { t = told; other = true; }
                if (takes.Text != t) takes.Text = t;
                var c = other ? Theme.Orange : Theme.Dim; if (takes.ForeColor != c) takes.ForeColor = c;

                if (web == null) return;
                switch (web.Now)
                {
                    case ClinicWebView.State.Ready: note.Visible = again.Visible = false; break;
                    case ClinicWebView.State.Starting: Say("Opening the clinic app…", null); break;
                    case ClinicWebView.State.NoNet: Say("No internet connection. The X-rays keep working.\nThe clinic app opens by itself when the internet is back.", "Try again"); break;
                    case ClinicWebView.State.Missing: Say("This PC needs Microsoft Edge WebView2 (free, from Microsoft) to show the clinic app here.\nInstall it, then press Clinic app again. The X-rays keep working.", "Get it from Microsoft"); break;
                    case ClinicWebView.State.Failed: Say(web.Why + "\nThe X-rays keep working.", "Try again"); break;
                }
            }
            catch (Exception ex) { Log.Write("Clinic page", ex); }
        }

        static string First(string name) { var s = (name ?? "").Trim().Split(' ')[0]; return s.Length > 14 ? s.Substring(0, 14) : s; }

        internal static ClinicWebView TestView { get { return web; } }
        internal string TestTakes { get { return takes.Text; } }
        internal string TestNote { get { return note.Visible ? note.Text : ""; } }
        internal Pill TestOpen { get { return open; } }
        internal void Reload_() { web.Reload(body); }
        internal static void TestReset() { web = null; latest = null; }
    }

    /// <summary>The browser part of the clinic page (ClinicWebPage). Made only when the page is first opened.</summary>
    sealed class ClinicWebView
    {
        public enum State { Off, Starting, Ready, NoNet, Missing, Failed }
        public static string Address = "https://app.elhattab.online/exec";
        public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ElhattabXRay", "web");   // the sign-in, per Windows user; never in X-Ray's shared folder or its backups
        public static Action<string> OpenHook;             // self-test only
        static readonly string Launch = Guid.NewGuid().ToString("N");

        public State Now = State.Off; public string Why = "";
        public ClinicSync.Booking On;                      // the patient file open in the page (name and phone), null = another screen
        public DateTime Typed = DateTime.MinValue;
        public ClinicWebPage Owner;
        public bool InUse { get { return view != null; } }
        internal WebView2 view;
        CoreWebView2Environment env;
        Patient wanted; bool hidden; int fails, crashes, run;
        readonly Timer retry = new Timer(), sleep = new Timer { Interval = 10 * 60 * 1000 };
        static readonly JavaScriptSerializer js = new JavaScriptSerializer();
        static string HostName { get { return new Uri(Address).Host.ToLowerInvariant(); } }

        public ClinicWebView()
        {
            retry.Tick += (s, e) => { retry.Stop(); if (Now == State.NoNet || Now == State.Failed) Go(); };
            // ten minutes on another page: the clinic page rests (no work, less memory) until it is opened again, as it was left
            sleep.Tick += async (s, e) => { sleep.Stop(); try { if (hidden && view != null && view.CoreWebView2 != null && Now == State.Ready) await view.CoreWebView2.TrySuspendAsync(); } catch (Exception ex) { Log.Write("Clinic page rest", ex); } };
        }

        void Set(State s, string why = "") { Now = s; Why = why; if (Owner != null) Owner.Refresh_(); }

        /// <summary>The window was drawn again (colours, size): the same page goes into the new one, nothing written in it is lost.</summary>
        public void MoveTo(Control into, ClinicWebPage owner) { Owner = owner; On = null; if (view != null) { into.Controls.Add(view); view.BringToFront(); } AskPatient(); }
        async void AskPatient() { try { if (view != null && view.CoreWebView2 != null) await view.CoreWebView2.ExecuteScriptAsync("window.__xrAgain&&__xrAgain()"); } catch { } }

        public void Shown(Control into)
        {
            hidden = false; sleep.Stop();
            if (view == null || Now == State.Off || Now == State.Missing || (Now == State.Failed && view.CoreWebView2 == null)) { var _ = Start(into); return; }
            try { if (view.CoreWebView2 != null && view.CoreWebView2.IsSuspended) view.CoreWebView2.Resume(); } catch (Exception ex) { Log.Write("Clinic page wake", ex); }
            if (Now == State.NoNet || Now == State.Failed) Go(); else if (Now == State.Ready) try { view.Focus(); } catch { }
        }
        public void Hidden() { hidden = true; sleep.Stop(); sleep.Start(); }

        public void Reload(Control into)
        {
            if (view == null || view.CoreWebView2 == null) { if (Now != State.Starting) { var _ = Start(into); } return; }
            if (Now == State.Ready) view.CoreWebView2.Reload(); else Go();
        }
        void Go() { if (view == null || view.CoreWebView2 == null) return; Set(State.Starting); view.CoreWebView2.Navigate(Address); }

        async Task Start(Control into)
        {
            if (Now == State.Starting) return;
            int mine = ++run;
            Set(State.Starting);
            try
            {
                if (view == null)
                {
                    view = new WebView2 { Dock = DockStyle.Fill, Visible = false };
                    into.Controls.Add(view); view.BringToFront();
                }
                if (env == null)
                {
                    Directory.CreateDirectory(Folder);
                    try { env = await CoreWebView2Environment.CreateAsync(null, Folder); }
                    catch (Exception first)
                    {
                        string found = Runtime(); if (found == null) { Log.Write("No WebView2 on this PC", first); Drop(); Set(State.Missing); return; }
                        env = await CoreWebView2Environment.CreateAsync(found, Folder);
                    }
                }
                await view.EnsureCoreWebView2Async(env);
                var cw = view.CoreWebView2;
                cw.Settings.AreDevToolsEnabled = false; cw.Settings.IsStatusBarEnabled = false;
                view.ZoomFactor = Theme.Zoom;
                await cw.AddScriptToExecuteOnDocumentCreatedAsync(Script.Replace("{{HOST}}", HostName).Replace("{{LID}}", Launch));
                cw.NavigationStarting += (s, e) =>
                {
                    Uri u; if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out u)) return;
                    if (u.Host.ToLowerInvariant() == HostName || u.Scheme == "about") return;      // the clinic app only: anything else opens outside
                    e.Cancel = true; Outside(e.Uri);
                };
                cw.DOMContentLoaded += (s, e) => { if (Now == State.Starting && Ours()) Ready(); };
                cw.NavigationCompleted += (s, e) =>
                {
                    if (mine != run) return;
                    int code = 0; try { code = e.HttpStatusCode; } catch { }
                    if (e.IsSuccess || code == 503) { fails = 0; Ready(); return; }                 // 503: the clinic app's own page ("daily limit reached")
                    if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                    fails++; On = null; view.Visible = false;
                    Activity.Error("web.page", code > 0 ? "HTTP " + code : e.WebErrorStatus.ToString());
                    retry.Interval = Math.Min(300, 5 * (1 << Math.Min(fails - 1, 6))) * 1000; retry.Start();     // 5 s, 10 s … 5 minutes
                    if (code >= 400) Set(State.Failed, "The clinic app answered with error " + code + ". The internet is working."); else Set(State.NoNet);
                };
                cw.NewWindowRequested += (s, e) =>
                {
                    if (string.IsNullOrEmpty(e.Uri) || e.Uri == "about:blank") { var _ = Blank(e); return; }
                    e.Handled = true; Outside(e.Uri);
                };
                cw.WebMessageReceived += (s, e) => { try { Uri u; if (Uri.TryCreate(e.Source, UriKind.Absolute, out u) && u.Host.ToLowerInvariant() == HostName) Heard(e.TryGetWebMessageAsString()); } catch (Exception ex) { Log.Write("Clinic page message", ex); } };
                cw.ProcessFailed += (s, e) =>
                {
                    Log.Write("Clinic page process: " + e.ProcessFailedKind); Activity.Error("web.process", e.ProcessFailedKind.ToString());
                    if (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited && e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited) return;
                    bool browser = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
                    Owner.BeginInvoke((Action)(() =>
                    {
                        On = null;
                        if (!browser && ++crashes <= 3) { Go(); return; }
                        Drop(); Set(State.Failed, "The clinic page closed by itself.");
                    }));
                };
                cw.Navigate(Address);
            }
            catch (Exception ex) { Log.Write("Clinic page can't start", ex); Drop(); Set(State.Failed, "The clinic app can't open inside this window: " + ex.Message); }
        }

        bool Ours() { Uri u; return Uri.TryCreate(view.CoreWebView2.Source, UriKind.Absolute, out u) && u.Host.ToLowerInvariant() == HostName; }

        void Ready()
        {
            retry.Stop(); bool first = Now != State.Ready;
            view.Visible = true; view.BringToFront(); Set(State.Ready);
            if (first && !hidden) try { view.Focus(); } catch { }
            if (wanted != null) { var p = wanted; wanted = null; OpenFile(p); }
        }

        void Drop()
        {
            run++; On = null;
            try { if (view != null) { if (view.Parent != null) view.Parent.Controls.Remove(view); view.Dispose(); } } catch (Exception ex) { Log.Write("Clinic page closing", ex); }
            view = null; env = null;
        }

        /// <summary>The patient's file in the clinic app. Not signed in yet: it opens right after the sign-in.</summary>
        public async void OpenFile(Patient p)
        {
            try
            {
                if (Now != State.Ready) { wanted = p; return; }
                await view.CoreWebView2.ExecuteScriptAsync("window.__xrOpen&&__xrOpen(" + js.Serialize(new { x = p.Id, n = p.Name ?? "", p = p.Phone1 ?? "", p2 = p.Phone2 ?? "" }) + ")");
            }
            catch (Exception ex) { Log.Write("Clinic file", ex); }
        }

        void Heard(string m)
        {
            var d = string.IsNullOrEmpty(m) ? null : js.DeserializeObject(m) as Dictionary<string, object>; if (d == null) return;
            switch (Convert.ToString(d.ContainsKey("t") ? d["t"] : ""))
            {
                case "typed": Typed = DateTime.Now; break;
                case "pt":
                    var p = d["p"] as Dictionary<string, object>;
                    On = p == null ? null : new ClinicSync.Booking { Id = Convert.ToString(p["pid"]), Name = Convert.ToString(p["n"]), Phone = Convert.ToString(p["p"]), XId = "", Status = "" };
                    Owner.Refresh_(); break;
                case "no":
                    string why = Convert.ToString(d["why"]);
                    Owner.Tell(why == "none" ? Convert.ToString(d["n"]) + " isn't linked with a patient in the clinic app. Search for them here." : why == "role" ? "This sign-in may not open patient files." : "The clinic app didn't answer. Try again.");
                    break;
            }
        }

        // "Save + WhatsApp" opens an empty window first and gives it its address later
        async Task Blank(CoreWebView2NewWindowRequestedEventArgs e)
        {
            var d = e.GetDeferral(); e.Handled = true; WebView2 w = null; bool gone = false;
            Action close = () => { if (gone) return; gone = true; try { Owner.BeginInvoke((Action)(() => { try { if (w.Parent != null) w.Parent.Controls.Remove(w); w.Dispose(); } catch { } })); } catch { } };
            try
            {
                w = new WebView2 { Visible = false, Size = new Size(10, 10) };
                view.Parent.Controls.Add(w);
                await w.EnsureCoreWebView2Async(env);
                w.CoreWebView2.NavigationStarting += (s, a) => { if (a.Uri == "about:blank" || a.Uri == "") return; a.Cancel = true; Outside(a.Uri); close(); };
                w.CoreWebView2.WindowCloseRequested += (s, a) => close();
                e.NewWindow = w.CoreWebView2;
                var t = new Timer { Interval = 120000 }; t.Tick += (s, a) => { t.Stop(); t.Dispose(); close(); }; t.Start();
            }
            catch (Exception ex) { Log.Write("Clinic page window", ex); close(); }
            finally { d.Complete(); }
        }

        /// <summary>Links that leave the clinic app: WhatsApp in its own program when this PC has it, the rest in the browser.</summary>
        public static void Outside(string url)
        {
            try
            {
                Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return;
                if (Array.IndexOf(new[] { "http", "https", "tel", "mailto", "sms", "whatsapp" }, u.Scheme) < 0) return;
                string go = u.AbsoluteUri;
                if (u.Host == "wa.me" && u.AbsolutePath.Trim('/').All(char.IsDigit))
                {
                    bool app; using (var k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey("whatsapp")) app = k != null;
                    if (app) go = "whatsapp://send?phone=" + u.AbsolutePath.Trim('/') + (u.Query.Length > 1 ? "&" + u.Query.Substring(1) : "");
                }
                if (OpenHook != null) { OpenHook(go); return; }
                Process.Start(new ProcessStartInfo(go) { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Write("Link outside", ex); }
        }

        // the newest WebView2 folder that really has the program in it (some PCs don't register it, as in Elhattab Portals)
        static string Runtime()
        {
            string best = null; Version top = null;
            foreach (var sf in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData })
                try
                {
                    string root = Path.Combine(Environment.GetFolderPath(sf), @"Microsoft\EdgeWebView\Application");
                    if (!Directory.Exists(root)) continue;
                    foreach (var d in Directory.GetDirectories(root))
                    { Version v; if (Version.TryParse(Path.GetFileName(d), out v) && File.Exists(Path.Combine(d, "msedgewebview2.exe")) && (top == null || v > top)) { top = v; best = d; } }
                }
                catch { }
            return best;
        }

        // Runs in the clinic app's page before its own code. It changes nothing on the website: it signs out when X-Ray was closed
        // (as Elhattab Portals does), says which patient file is open and that something was written, and opens a file when asked.
        // A patient is taken only when the name is the same too: X-Ray numbers can differ between two PCs.
        internal const string Script = @"(function(){try{
if(location.hostname.toLowerCase()!=='{{HOST}}')return;
window.__elhSuggest=1;
var isTop=window.top===window;
function say(o){try{window.chrome.webview.postMessage(JSON.stringify(o))}catch(e){}}
try{var ls=window.localStorage;if(ls.getItem('xr_launch')!=='{{LID}}'){['app_nm','app_tk','nm','tk','inv2_nm','inv2_tk'].forEach(function(k){ls.removeItem(k)});ls.setItem('xr_launch','{{LID}}')}}catch(e){}
var at=0;document.addEventListener('input',function(){var n=Date.now();if(n-at<15000)return;at=n;if(isTop)say({t:'typed'});else try{window.top.postMessage({xrTyped:1},location.origin)}catch(e){}},true);
if(!isTop)return;
window.addEventListener('message',function(e){if(e.origin===location.origin&&e.data&&e.data.xrTyped)say({t:'typed'})});
var last='null',want=null,lib=null,libAt=0,asked=false;
function plain(s){return String(s||'').replace(/\s/g,'')}
function tail(p){p=String(p||'').replace(/\D/g,'');return p.length>=7?p.slice(-10):''}
function find(q){var a='',b='';(lib||[]).forEach(function(e){if(!e.pid||plain(e.name)!==plain(q.n))return;
 if((e.x||[]).some(function(i){return String(i).slice(String(i).indexOf(':')+1)===String(q.x)}))a=a||e.pid;
 var t=tail(e.phone);if(t&&(t===tail(q.p)||t===tail(q.p2)))b=b||e.pid});return b||a}
function no(w){var n=want?want.n:'';want=null;say({t:'no',why:w,n:n})}
function go(){var q=want;if(!q||asked)return;if(typeof ME==='undefined'||!ME){if(Date.now()-q.at>600000)want=null;return}
 if(can('patients')==='none'){no('role');return}
 var age=Date.now()-libAt,p=lib&&age<600000?find(q):'';
 if(p){want=null;nav('file','&pid='+encodeURIComponent(p));return}
 if(lib&&age<30000){nav('file','');no('none');return}
 asked=true;google.script.run.withSuccessHandler(function(r){asked=false;if(!r||!r.ok){no('err');return}lib=r.list||[];libAt=Date.now();go()}).withFailureHandler(function(){asked=false;no('err')}).xrLib(ME.name,PW)}
window.__xrOpen=function(q){q.at=Date.now();want=q;go()};
window.__xrAgain=function(){last='?'};
setInterval(function(){var p=null;try{var f=DATA.f,m=document.getElementById('main'),n=m&&m.querySelector('.ph .nm');
 if(ME&&f&&f.pid&&n&&!m.classList.contains('hide')&&n.textContent===String(f.name))p={pid:String(f.pid),n:String(f.name||''),p:String(f.phone||'')}}catch(e){}
 var k=JSON.stringify(p);if(k!==last){last=k;say({t:'pt',p:p})}if(want)go()},700);
}catch(e){}})();";
    }
}
