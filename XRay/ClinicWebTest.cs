using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Self-test of the clinic app page (ElhattabXRay.exe --selftest-clinicweb folder): a made-up clinic page served by this PC,
    /// never the real clinic app. Writes report.txt and pictures; exit code 0 = passed.</summary>
    static class ClinicWebTest
    {
        static string dir; static int fails; static HttpListener srv; static int answer = 200;
        static readonly List<string> log = new List<string>(), opened = new List<string>();
        static void Ok(bool c, string what, string more = "") { if (!c) fails++; log.Add((c ? "ok   " : "FAIL ") + what + (c || more == "" ? "" : "  [" + more + "]")); File.WriteAllLines(Path.Combine(dir, "report.txt"), log, Encoding.UTF8); }
        static async Task<bool> Until(Func<bool> f, int sec) { for (int i = 0; i < sec * 10; i++) { if (f()) return true; await Task.Delay(100); } return f(); }
        static Task<string> Js(string s) { return ClinicWebPage.TestView.view.CoreWebView2.ExecuteScriptAsync(s); }
        static async Task<bool> JsIs(string s, string want, int sec) { for (int i = 0; i < sec * 5; i++) { if (await Js(s) == want) return true; await Task.Delay(200); } return false; }
        static void Shot(string name)
        {
            try { var b = Screen.PrimaryScreen.Bounds; using (var m = new Bitmap(b.Width, b.Height)) { using (var g = Graphics.FromImage(m)) g.CopyFromScreen(b.Location, Point.Empty, b.Size); m.Save(Path.Combine(dir, name + ".png")); } }
            catch (Exception ex) { log.Add("no picture " + name + ": " + ex.Message); }
        }

        static void Serve()
        {
            srv = new HttpListener(); srv.Prefixes.Add("http://localhost:8795/"); srv.Start(); var l = srv;
            ThreadPool.QueueUserWorkItem(_ => { while (true) { HttpListenerContext c; try { c = l.GetContext(); } catch { return; } try { var b = Encoding.UTF8.GetBytes(c.Request.Url.AbsolutePath == "/frame" ? "<input id=i>" : Page); c.Response.StatusCode = answer; c.Response.ContentType = "text/html; charset=utf-8"; c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); } catch { } } });
        }

        static string Page;
        const string Body = @"<!doctype html><meta charset=utf-8><title>Made-up clinic</title><style>body{font:18px Segoe UI;margin:0;background:#F8F3E4;color:#334E3D}header{background:#334E3D;color:#C2A44D;padding:16px 24px}main{display:block;padding:24px}.hide{display:none}</style>
<header>Made-up clinic page (self-test)</header><main id=main>Sign in</main><iframe id=fr src=/frame style='width:300px;height:60px;border:0'></iframe><script>
var ME=null,PW='',DATA={},BOOT={},UI={},navs=[],asks=0,PEOPLE={7:['Mona Demo','01000000007'],8:['Ahmed Demo','01000000008']},M=document.getElementById('main');
function can(){return window.role||'edit'}
function nav(a,q){navs.push(a+q);if(q){var id=decodeURIComponent(q.split('=')[1]),r=PEOPLE[id];DATA.f={pid:id,name:r[0],phone:r[1]};M.innerHTML='<div class=ph><div class=nm></div></div><p>Visits, payments, plan, photos</p><input id=w>';M.querySelector('.nm').textContent=r[0]}else M.innerHTML='Patients'}
function signin(){ME={name:'Doctor'};localStorage.setItem('app_tk','made-up');M.innerHTML='Home'}
var google={script:{run:{withSuccessHandler:function(f){return{withFailureHandler:function(){return{xrLib:function(){asks++;setTimeout(function(){f({ok:true,list:LIB})},200)}}}}}}}};
var LIB=[{pid:'9',name:'Somebody Else',phone:'01000000009',x:['d2:MONAID']},{pid:'',name:'Not Linked',phone:'',x:['d1:77']},{pid:'7',name:'Mona Demo',phone:'01000000007',x:['d1:MONAID']},{pid:'8',name:'Ahmed Demo',phone:'01000000008',x:['d1:AHMEDID']}];
</script>";

        public static int Run(string folder)
        {
            dir = Path.GetFullPath(folder); Directory.CreateDirectory(dir);
            try
            {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                string data = Path.Combine(dir, "data"); Directory.CreateDirectory(data);
                var s = new Settings { DataDir = data, KpDataDir = "" }; Settings.Current = s; Store.Open(data, s);
                Theme.Use(false); Theme.SetZoom(100);
                var mona = new Patient { Name = "Mona Demo", Code = "12", Phone1 = "01000000007" }; var ahmed = new Patient { Name = "Ahmed Demo", Code = "13", Phone1 = "01000000008" }; var away = new Patient { Name = "Not Linked", Code = "14" };
                foreach (var p in new[] { mona, ahmed, away }) Store.Lib.SavePatient(p);
                Page = Body.Replace("AHMEDID", ahmed.Id).Replace("MONAID", mona.Id);
                ClinicWebView.Address = "http://localhost:8795/exec"; ClinicWebView.Folder = Path.Combine(dir, "web"); ClinicWebView.OpenHook = u => { lock (opened) opened.Add(u); };
                Serve();
                var f = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), ClientSize = new Size(1300, 760), BackColor = Theme.Back, TopMost = true };
                f.Shown += async (a, b) => { try { await Steps(f, mona, ahmed, away); } catch (Exception ex) { Ok(false, ex.ToString()); } f.Close(); };
                Application.Run(f);
                try { srv.Stop(); } catch { }
                // the whole program with the page in it: only on the build machine, because it adds made-up patients to the program's own list
                if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
                {
                    Serve(); ClinicWebPage.TestReset();
                    var m = new MainForm();
                    m.Shown += async (a, b) => { try { await m.ClinicWebSteps((c, w) => Ok(c, w), Shot, id => Page = Body.Replace("AHMEDID", "x").Replace("MONAID", id), Js); } catch (Exception ex) { Ok(false, ex.ToString()); } Ok(true, "finished"); Environment.Exit(fails == 0 ? 0 : 1); };
                    Application.Run(m);
                }
            }
            catch (Exception ex) { Ok(false, ex.ToString()); }
            return fails == 0 ? 0 : 1;
        }

        static async Task Steps(Form f, Patient mona, Patient ahmed, Patient away)
        {
            Patient taking = ahmed, here = null;
            Func<ClinicWebPage> make = () => new ClinicWebPage { Taking = () => taking, OpenHere = p => here = p, Leave = () => { } };
            var page = make(); f.Controls.Add(page);
            Ok(ClinicWebPage.TestView == null, "nothing of the clinic page runs before it is opened");
            page.Open(mona); var v = ClinicWebPage.TestView;
            Ok(page.TestNote.StartsWith("Opening"), "says it is opening", page.TestNote);
            bool ready = await Until(() => v.Now == ClinicWebView.State.Ready && v.view.Visible, 60);
            Ok(ready, "the page opens", v.Now + " " + v.Why); if (!ready) return;
            await Task.Delay(1500);
            Ok(await Js("navs.length") == "0", "no patient file before the sign-in");
            await Js("signin()");
            Ok(await JsIs("navs.join()", "\"file&pid=7\"", 10), "after the sign-in the patient's file opens, the right one of two with the same X-Ray number", await Js("navs.join()"));
            Ok(await Until(() => page.TestOpen.Visible && page.TestOpen.Text == "Open Mona in X-Ray", 6), "the button to open this patient in X-Ray shows", page.TestOpen.Text);
            Ok(page.TestTakes == "New X-rays go to Ahmed Demo, not to the patient on this page", "says new X-rays go to another patient", page.TestTakes);
            Shot("1-other-patient");
            page.TestOpen.PerformClick(); Ok(here != null && here.Id == mona.Id, "Open in X-Ray gives the patient of this PC");
            taking = mona; await Task.Delay(1300); Ok(page.TestTakes == "New X-rays go to Mona Demo", "same patient: no warning", page.TestTakes);
            taking = null; await Task.Delay(1300); Ok(page.TestTakes == "New X-rays go to the Inbox", "no patient open: the Inbox", page.TestTakes);
            page.Open(ahmed); Ok(await JsIs("navs.slice(-1)[0]", "\"file&pid=8\"", 6) && await Js("asks") == "1", "the next file opens without asking the clinic app for the list again", await Js("asks"));
            page.Open(away); Ok(await Until(() => page.TestTakes.StartsWith("Not Linked isn't linked"), 8), "a patient who isn't in the clinic app is said so", page.TestTakes);
            await Js("window.role='none'"); int n = int.Parse(await Js("navs.length")); page.Open(mona); await Task.Delay(1500);
            Ok(await Js("navs.length") == n.ToString() && page.TestTakes.StartsWith("This sign-in may not"), "a sign-in without patient files opens none", page.TestTakes); await Js("window.role='edit'");

            // links
            await Js("window.open('https://wa.me/2010?text=a%20b','_blank')"); await Until(() => opened.Count > 0, 8);
            Ok(opened.Count == 1 && (opened[0] == "https://wa.me/2010?text=a%20b" || opened[0] == "whatsapp://send?phone=2010&text=a%20b"), "a WhatsApp link opens outside with its message", string.Join(" ", opened));
            await Js("window.w2=window.open('about:blank','_blank');setTimeout(function(){w2.location.href='https://example.com/late'},800)"); await Until(() => opened.Count > 1, 10);
            Ok(opened.Count == 2 && opened[1] == "https://example.com/late", "an empty window that gets its address later", string.Join(" ", opened));
            await Js("location.href='https://example.com/away'"); await Until(() => opened.Count > 2, 8); await Task.Delay(500);
            Ok(opened.Count == 3 && await Js("document.title") == "\"Made-up clinic\"", "another website never replaces the clinic page", string.Join(" ", opened));
            await Js("location.href='file:///C:/Windows/win.ini'"); await Task.Delay(800); Ok(opened.Count == 3 && await Js("document.title") == "\"Made-up clinic\"", "files of this PC can't be opened from it");

            // writing, then the window is drawn again (theme, size): nothing is lost
            Ok(!ClinicWebPage.Busy, "nothing written yet: an update may install");
            await Js("nav('file','&pid=7');fr.contentDocument.getElementById('i').value='half';fr.contentDocument.getElementById('i').dispatchEvent(new Event('input',{bubbles:true}));document.getElementById('w').value='written'");
            Ok(await Until(() => ClinicWebPage.Busy, 5), "writing in an inner frame holds an update back");
            f.Controls.Clear(); Theme.Use(true); page = make(); f.Controls.Add(page); page.Open(null); await Task.Delay(1500);
            Ok(await Js("document.getElementById('w').value") == "\"written\"" && v.view.Visible && v.view.Parent != null, "drawn again in dark: what was written is still there");
            Ok(await Until(() => page.TestOpen.Visible, 4), "and the patient of the page is known again"); Shot("2-dark"); Theme.Use(false);
            page.Closed_(); await Task.Delay(300); page.Open(null); await Task.Delay(300); Ok(v.view.Visible && await Js("document.getElementById('w').value") == "\"written\"", "left and opened again: the same page");

            // signed out when X-Ray was closed meanwhile, kept while it runs
            page.Reload_(); await Task.Delay(2500); Ok(await Js("localStorage.getItem('app_tk')") == "\"made-up\"", "a reload keeps the sign-in");
            await Js("localStorage.setItem('xr_launch','yesterday')"); page.Reload_(); await Task.Delay(2500); Ok(await Js("localStorage.getItem('app_tk')") == "null", "after X-Ray was closed and opened: sign in again");

            // trouble
            answer = 500; page.Reload_(); Ok(await Until(() => v.Now == ClinicWebView.State.Failed, 15) && page.TestNote.Contains("error 500") && !v.view.Visible, "a website error is said in words", v.Now + " " + page.TestNote); answer = 200;
            Ok(await Until(() => v.Now == ClinicWebView.State.Ready, 30), "and the page comes back by itself");
            srv.Close(); page.Reload_(); Ok(await Until(() => v.Now == ClinicWebView.State.NoNet, 30) && page.TestNote.StartsWith("No internet"), "no internet is said in words", v.Now + " " + page.TestNote); await Task.Delay(900); Shot("3-no-internet");
            Serve(); Ok(await Until(() => v.Now == ClinicWebView.State.Ready && v.view.Visible, 60), "back by itself when the internet is back", v.Now.ToString());
            System.Diagnostics.Process.GetProcessById((int)v.view.CoreWebView2.BrowserProcessId).Kill();
            Ok(await Until(() => v.Now == ClinicWebView.State.Failed, 20), "the browser part is killed: only this page says so", v.Now.ToString());
            page.Open(null); Ok(await Until(() => v.Now == ClinicWebView.State.Ready, 40), "and it opens again", v.Now + " " + v.Why);
        }
    }

    public partial class MainForm
    {
        /// <summary>Self-test, on the build machine only: the page inside the whole program.</summary>
        internal async Task ClinicWebSteps(Action<bool, string> ok, Action<string> shot, Action<string> serve, Func<string, Task<string>> js)
        {
            await Task.Delay(6000);
            S.ClinicPage = true; TopMost = true; Passcode.Touch(); setPage.ClinicPageChanged();       // switched on as in Settings; in front of the build machine's own window, and Settings open without its passcode window
            var p = new Patient { Name = "Mona Demo", Phone1 = "01000000007", Code = Store.NewCode(), AgeYears = 30 }; Store.SavePatient(p);
            serve(p.Id); await Task.Delay(1000);
            ShowHome(); await Task.Delay(800); ok(rbWeb.Visible && rbWeb.Bottom <= rbInbox.Top, "the Clinic app button is on the left bar, above Inbox"); shot("4-home");
            OpenPatient(p); await Task.Delay(1200); shot("5-patient");
            OpenWeb(p);
            for (int i = 0; i < 300 && ClinicWebPage.TestView.Now != ClinicWebView.State.Ready; i++) await Task.Delay(200);
            ok(onWeb && ClinicWebPage.TestView.Now == ClinicWebView.State.Ready, "the clinic app opens inside the program");
            await js("signin()"); await Task.Delay(2500); shot("6-clinic-app");
            ok(!page.Visible && !home.Visible && current != null && current.Id == p.Id, "X-rays still go to the open patient");
            ok(webPage.TestTakes == "New X-rays go to Mona Demo", "and the page says so (" + webPage.TestTakes + ")");
            await js("window.mark=5"); S.ThemeMode = 1; Theme.Use(true); RebuildUi(); await Task.Delay(2000);
            ok(onWeb && await js("window.mark") == "5", "a theme change keeps the clinic page as it was"); shot("7-clinic-app-dark");
            S.ThemeMode = 0; Theme.Use(false); Theme.SetZoom(120); RebuildUi(); await Task.Delay(2000); shot("8-size-120"); ok(await js("window.mark") == "5", "so does a size change"); Theme.SetZoom(100); RebuildUi(); await Task.Delay(500);
            webPage.TestOpen.PerformClick(); await Task.Delay(800); ok(!onWeb && page.Visible && !webPage.Visible && current.Id == p.Id, "Open in X-Ray goes to the patient's X-rays");
            OpenStats(); await Task.Delay(400); OpenWeb(null); await Task.Delay(400); OpenSettings(); await Task.Delay(400); ok(!webPage.Visible && !onWeb, "Settings takes its place");
            OpenWeb(null); await Task.Delay(300); LeaveWeb(); ok(page.Visible && !onWeb, "Back goes to the open patient");
            S.ClinicPage = false; setPage.ClinicPageChanged(); OpenWeb(null); ok(!rbWeb.Visible && !onWeb, "switched off in Settings: no button, no page"); S.ClinicPage = true; setPage.ClinicPageChanged();
            // linked to the clinic app (made-up link, and only where the build machine can't reach the real one): the patient's buttons fit, also on a small screen
            if (Environment.GetEnvironmentVariable("XR_CLINIC_BLOCKED") != "1") return;
            S.ClinicToken = Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes("made-up"), Encoding.UTF8.GetBytes("ElhattabXRay|clinic"), System.Security.Cryptography.DataProtectionScope.LocalMachine));
            foreach (int w in new[] { 1920, 1366 })
            {
                WindowState = FormWindowState.Normal; Bounds = new Rectangle(0, 0, w, w == 1920 ? 1040 : 728); OpenPatient(p); await Task.Delay(1500);
                var row = new Control[] { editBtn, notesBtn, pinBtn, bookBtn, statusBtn, fileBtn }; bool fit = fileBtn.Visible && fileBtn.Right <= headRight; for (int i = 1; i < row.Length; i++) fit &= row[i].Visible && row[i].Left >= row[i - 1].Right;
                ok(fit, "the patient's buttons fit with Clinic file, window " + w + " wide"); if (w == 1920) ok(fileBtn.Text == "Clinic file" && statusBtn.Text == "Status", "and say what they are in words on a full HD screen"); shot("9-linked-" + w);
            }
            S.ClinicToken = ""; S.Save();
        }
    }
}
