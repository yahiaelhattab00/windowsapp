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

namespace ElhattabPortals
{
    /// <summary>Self-test (ElhattabPortals.exe --selftest folder): opens the real window on a made-up page served by this PC and checks
    /// updates in an Arabic folder, settings recovery, pop-ups, Messages while minimised, links opened late, full screen and saving Admin.
    /// Writes report.txt and pictures in the folder; exit code 0 = passed. Never touches the real settings or the clinic app.</summary>
    static class SelfTest
    {
        static string dir; static int failed;
        static readonly List<string> report = new List<string>();
        public static int NewestId = 1; public static string Said = "";
        public static readonly List<string> Opened = new List<string>();

        public static void Check(string what, bool ok, string more = "")
        {
            if (!ok) failed++;
            report.Add((ok ? "PASS  " : "FAIL  ") + what + (more == "" ? "" : "  [" + more + "]"));
            File.WriteAllLines(Path.Combine(dir, "report.txt"), report, Encoding.UTF8);
        }

        public static void Shot(string name)
        {
            try
            {
                var b = Screen.PrimaryScreen.Bounds;
                using (var bmp = new Bitmap(b.Width, b.Height)) { using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(b.Location, Point.Empty, b.Size); bmp.Save(Path.Combine(dir, name + ".png")); }
            }
            catch (Exception ex) { report.Add("no picture " + name + ": " + ex.Message); }
        }

        public static int Run(string folder)
        {
            dir = Path.GetFullPath(folder); Directory.CreateDirectory(dir);
            AppConfig.TestDir = Path.Combine(dir, "settings");
            try { SwapInArabicFolder(); } catch (Exception ex) { Check("update script", false, ex.Message); }
            try { SettingsRecovery(); } catch (Exception ex) { Check("settings recovery", false, ex.Message); }
            try
            {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                PopUps();
                Window();
            }
            catch (Exception ex) { Check("window", false, ex.ToString()); }
            Check("finished", true, failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        // the Windows user name may be Arabic: the update must still be copied in and the app opened again
        static void SwapInArabicFolder()
        {
            string root = Path.Combine(dir, "عيادة الحطاب"), from = Path.Combine(root, "new"), to = Path.Combine(root, "app"), exe = Path.Combine(to, "open.cmd");
            Directory.CreateDirectory(Path.Combine(from, "ui")); Directory.CreateDirectory(to);
            File.WriteAllText(Path.Combine(from, "ui", "a.txt"), "new"); File.WriteAllText(Path.Combine(from, "open.cmd"), "@echo ok> \"%~dp0opened.txt\"\r\n@exit\r\n");
            string bat = Path.Combine(root, "apply.cmd");
            File.WriteAllText(bat, Updater.SwapScript(from, to, "rd /s /q \"" + from + "\" >nul 2>&1\r\n", exe));
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false });
            for (int i = 0; i < 40 && !File.Exists(Path.Combine(to, "opened.txt")); i++) Thread.Sleep(500);
            Check("update copied in an Arabic folder", File.Exists(Path.Combine(to, "ui", "a.txt")) && !Directory.Exists(from));
            Check("app opened again after the update", File.Exists(Path.Combine(to, "opened.txt")));
        }

        static void SettingsRecovery()
        {
            var c = new AppConfig(); c.SetPin("4321"); c.Save(); c.Zoom = 1.1; c.Save();
            File.WriteAllText(Path.Combine(AppConfig.Dir, "config.json"), "\0\0\0\0");       // what a power cut can leave
            Check("damaged settings: PIN comes back from the last good copy", AppConfig.Load().CheckPin("4321"));
        }

        static void PopUps()
        {
            using (var t = new ToastForm())
            {
                t.Present("⏰ Reminder", "Call the lab", null, true);
                t.Present("URGENT · Message from Doctor", "اتصل بالمعمل الآن من فضلك", null, true, () => { });
                t.Present("Message from Assistant", "Hello", null);
                Check("a reminder is not covered by the next pop-ups", t.ShownTitle == "⏰ Reminder" && t.WaitingCount == 2, t.ShownTitle);
                t.Dismiss(); Application.DoEvents(); Thread.Sleep(200); Application.DoEvents(); Shot("popup");
                Check("the next one shows when it is closed", t.Visible && t.ShownTitle.StartsWith("URGENT") && t.WaitingCount == 1, t.ShownTitle);
                t.Dismiss(); t.Dismiss();
                Check("all closed", !t.Visible && t.WaitingCount == 0);
            }
        }

        static void Window()
        {
            var l = new HttpListener(); l.Prefixes.Add("http://localhost:8793/"); l.Start();
            ThreadPool.QueueUserWorkItem(_ => { while (true) { HttpListenerContext c; try { c = l.GetContext(); } catch { return; } ThreadPool.QueueUserWorkItem(__ => Answer(c)); } });
            AppConfig.TestUrl = "http://localhost:8793/exec";
            MainForm.OpenHook = u => { lock (Opened) Opened.Add(u); };
            var cfg = new AppConfig { AutoStartSet = true, TrayDefaultSet = true, IdleOff1 = true, ActivityOff = true, StartFull = false, BoardName = "Doctor", BoardToken = "test", BoardSeen = 1, LaunchId = "test", LastVersion = Updater.CurrentText, SyncUrl = AppConfig.TestUrl };
            cfg.SetPin("4321"); cfg.Save();
            var f = new MainForm { TopMost = true };
            f.Shown += async (s, e) => { try { await f.TestSteps(); } catch (Exception ex) { Check("window steps", false, ex.ToString()); } f.Close(); };
            Application.Run(f);
            l.Stop();
        }

        static void Answer(HttpListenerContext c)
        {
            try
            {
                string body, type = "text/html; charset=utf-8";
                if (c.Request.HttpMethod == "POST")
                {
                    type = "application/json";
                    if (c.Request.Url.AbsolutePath == "/say")
                    {
                        string sent = new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd(); if (sent.Contains("\"pw\":\"right\"")) Said = sent;
                        var sb = Encoding.UTF8.GetBytes(sent.Contains("\"pw\":\"right\"") ? "{\"ok\":true,\"id\":1}" : "{\"ok\":false,\"pw\":true,\"msg\":\"Wrong password.\"}");
                        c.Response.ContentType = type; c.Response.OutputStream.Write(sb, 0, sb.Length); c.Response.Close(); return;
                    }
                    var msgs = new StringBuilder();
                    for (int i = 1; i <= NewestId; i++) msgs.Append(i > 1 ? "," : "").Append("{\"id\":" + i + ",\"t\":\"21 Dec 10:0" + i + "\",\"from\":\"Assistant\",\"to\":\"Everyone\",\"text\":\"Made-up note " + i + "\",\"done\":" + (i == 1 ? "true,\"doneBy\":\"Doctor\"" : "false") + ",\"urgent\":" + (i == 2 ? "true" : "false") + ",\"remind\":0,\"seen\":[]}");
                    body = "{\"ok\":true,\"me\":\"Doctor\",\"msgs\":[" + msgs + "],\"names\":[\"Assistant\",\"Doctor\"],\"sessions\":[]}";
                }
                else if (c.Request.Url.AbsolutePath.StartsWith("/wa"))      // a made-up WhatsApp: opens a chat by address, or by a clicked whatsapp:// link like the real one
                    body = "<!doctype html><title>(2) WhatsApp</title><body style='font:20px Segoe UI;padding:40px'><div id='pane-side'>Chats</div><div id='main'><h1 id='ph'></h1><div contenteditable='true' id='box'></div></div><script>window.loads=1;function chat(u){var p=new URL(u).searchParams;ph.textContent=p.get('phone')||'';box.textContent=p.get('text')||''}"
                         + "chat(location.href);document.addEventListener('click',function(e){var a=e.target.closest&&e.target.closest('a');if(a&&a.href.indexOf('whatsapp://send')===0&&!window.dead){e.preventDefault();setTimeout(function(){chat(a.href.replace('whatsapp://send','http://x/'))},300)}else if(a&&a.href.indexOf('whatsapp://send')===0)e.preventDefault()})</script>";
                else
                {
                    Thread.Sleep(4000);                                    // a slow website, so the "Opening..." card can be seen
                    body = "<!doctype html><title>Test page</title><body style='font:20px Segoe UI;padding:40px'><h1>Made-up page</h1>";
                }
                var b = Encoding.UTF8.GetBytes(body); c.Response.ContentType = type; c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close();
            }
            catch { }
        }
    }

    public partial class MainForm
    {
        static async Task<bool> Until(Func<bool> ok, int seconds) { for (int i = 0; i < seconds * 5; i++) { if (ok()) return true; await Task.Delay(200); } return ok(); }

        internal async Task TestSteps()
        {
            SelfTest.Check("tabs listed before the website answers", await Until(() => tabs.Count == 3, 30) && !tabs[0].Ready);
            var main = tabs[0];
            await Until(() => main.View.CoreWebView2 != null, 20); await Task.Delay(1500); SelfTest.Shot("1-opening");
            SelfTest.Check("page shown once it is there", await Until(() => main.Ready && main.View.Visible && !main.Loading, 40));
            await Task.Delay(1500); SelfTest.Shot("2-page");

            // the doctor's Suggest tab: there, in the margin beside the page, and it sends only with the right password
            var st = Controls.OfType<ElhattabSuggest.SuggestTab>().FirstOrDefault();
            SelfTest.Check("Suggest tab beside the page", st != null && st.Visible && !st.Bounds.IntersectsWith(main.View.Bounds), st == null ? "none" : st.Bounds + " / " + main.View.Bounds);
            SelfTest.Check("the page's own tab is switched off", await main.View.CoreWebView2.ExecuteScriptAsync("window.__elhSuggest") == "1");
            ElhattabSuggest.Suggest.Endpoint = "http://localhost:8793/say";
            var no = await ElhattabSuggest.Suggest.Send("Made-up", "wrong", "page");
            SelfTest.Check("Suggest: wrong password refused", !no.Ok && no.Password && !ElhattabSuggest.Suggest.Unlocked, no.Msg);
            var yes = await ElhattabSuggest.Suggest.Send("Made-up اقتراح", "right", "page");
            SelfTest.Check("Suggest: sent with the right password, words unchanged", yes.Ok && ElhattabSuggest.Suggest.Unlocked && (string)ser.Deserialize<Dictionary<string, object>>(SelfTest.Said)["text"] == "Made-up اقتراح", yes.Msg);
            using (var sf = new ElhattabSuggest.SuggestForm("page")) { sf.TopMost = true; sf.Show(this); await Task.Delay(800); SelfTest.Shot("2b-suggest"); sf.Close(); }

            // "Save + WhatsApp": an empty window that gets its address a second later
            await main.View.CoreWebView2.ExecuteScriptAsync("window.mark=1;var w=window.open('about:blank','_blank');window.gotWin=!!w;setTimeout(function(){w.location.href='https://example.com/late'},1000)");
            bool late = await Until(() => { lock (SelfTest.Opened) return SelfTest.Opened.Count > 0; }, 15);
            SelfTest.Check("a link given late to an empty window opens outside", late && SelfTest.Opened[0] == "https://example.com/late", late ? SelfTest.Opened[0] : await main.View.CoreWebView2.ExecuteScriptAsync("String(window.gotWin)"));

            // WhatsApp inside the app: right number and words, no browser, quick the second time, never the wrong chat
            SelfTest.Check("WhatsApp links are understood", WaQuery("https://wa.me/201?text=a%20b") == "phone=201&text=a%20b" && WaQuery("https://wa.me/?text=a") == "text=a" && WaQuery("whatsapp://send?phone=+201&text=a") == "phone=201&text=a" && WaQuery("https://wa.me/message/X1") == null && WaQuery("https://example.com/send?phone=1") == null);
            var wt = WaTab();
            Func<Task<string>> chat = async () => { try { return ser.Deserialize<string>(await wt.View.CoreWebView2.ExecuteScriptAsync("ph.textContent+'|'+box.textContent+'|'+(window.stay||0)")) ?? ""; } catch { return ""; } };
            Func<string, Task<string>> chatIs = async want => { string g = ""; for (int i = 0; i < 60; i++) { g = await chat(); if (g == want) break; await Task.Delay(200); } return g; };
            await main.View.CoreWebView2.ExecuteScriptAsync("window.open('https://wa.me/201?text='+encodeURIComponent('😊 أهلًا Test one & two'),'_blank')");
            string g1 = await chatIs("201|😊 أهلًا Test one & two|0");
            SelfTest.Check("WhatsApp opens inside the app with the message", g1 == "201|😊 أهلًا Test one & two|0" && active == wt && wt.View.Visible && SelfTest.Opened.Count == 1, g1);
            await Task.Delay(1200); SelfTest.Shot("2c-whatsapp");
            SelfTest.Check("unread chats counted on the button", await shell.CoreWebView2.ExecuteScriptAsync("document.getElementById('waCnt').textContent+document.getElementById('bWa').className") == "\"2rb on\"");
            await wt.View.CoreWebView2.ExecuteScriptAsync("window.stay=1");
            await OpenWa("phone=202&text=Second%20message"); string g2 = await chatIs("202|Second message|1");
            SelfTest.Check("the next chat opens without loading WhatsApp again", g2 == "202|Second message|1", g2);
            await OpenWa("phone=203&text=Second%20message"); string g3 = await chatIs("203|Second message|0");
            SelfTest.Check("same words left in another chat: opened by its address", g3 == "203|Second message|0", g3);
            await wt.View.CoreWebView2.ExecuteScriptAsync("window.stay=1;window.dead=1");
            await OpenWa("phone=204&text=Fourth%20message"); string g4 = await chatIs("204|Fourth message|0");
            SelfTest.Check("quick way does nothing: opened by its address", g4 == "204|Fourth message|0", g4);
            wt.View.CoreWebView2.Navigate("https://web.whatsapp.com/send?phone=201000000000&text=hi"); await Task.Delay(25000); SelfTest.Shot("probe");
            SelfTest.Check("PROBE", true, wt.View.CoreWebView2.Source + " | " + await wt.View.CoreWebView2.ExecuteScriptAsync("document.title+' | '+document.querySelectorAll('canvas').length+' canvas | '+document.body.innerText.slice(0,500)"));
            OnShellMessage("{\"a\":\"back\"}"); await Task.Delay(500);
            SelfTest.Check("Back returns to the same patient page", active == main && main.View.Visible && await main.View.CoreWebView2.ExecuteScriptAsync("window.mark") == "1");

            OnShellMessage("{\"a\":\"full\"}"); await Task.Delay(1500); SelfTest.Shot("3-full-screen");
            SelfTest.Check("full screen buttons shown", await shell.CoreWebView2.ExecuteScriptAsync("!document.getElementById('bMin').hidden&&!document.getElementById('bClose').hidden") == "true");
            OnShellMessage("{\"a\":\"min\"}"); await Task.Delay(800);
            SelfTest.Check("minimise button", WindowState == FormWindowState.Minimized);
            SingleInstance.ShowOther();
            SelfTest.Check("opening the app again brings the window back", await Until(() => WindowState != FormWindowState.Minimized, 5));
            OnShellMessage("{\"a\":\"full\"}"); await Task.Delay(500);

            // Admin: saving without changing the tabs keeps the open page
            OnShellMessage("{\"a\":\"gear\"}"); OnShellMessage("{\"a\":\"pin\",\"pin\":\"4321\"}"); await Task.Delay(1000); SelfTest.Shot("4-admin");
            OnShellMessage("{\"a\":\"saveAdmin\",\"boardOn\":true,\"trayOn\":false,\"startFull\":false,\"actOn\":false,\"idleMin\":0,\"startWithWindows\":false}"); await Task.Delay(1000);
            SelfTest.Check("saving Admin keeps the page", tabs[0] == main && main.View.Visible && await main.View.CoreWebView2.ExecuteScriptAsync("window.mark") == "1");

            // Messages open, app minimised, an urgent note arrives
            var bt = BoardTab();
            OnShellMessage("{\"a\":\"select\",\"id\":\"" + bt.Id + "\"}"); await Until(() => !boardBusy, 5); await BoardPoll(); await Task.Delay(1500); SelfTest.Shot("5-messages");
            SelfTest.Check("Messages lists the notes", await bt.View.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('.msg').length") == "1");
            OnShellMessage("{\"a\":\"select\",\"id\":\"" + main.Id + "\"}"); ShowBoard(); await Task.Delay(500);
            SelfTest.Check("the rail follows when a pop-up opens Messages", await shell.CoreWebView2.ExecuteScriptAsync("document.getElementById('bMsg').className") == "\"rb on\"");
            WindowState = FormWindowState.Minimized; await Task.Delay(800);
            SelfTest.NewestId = 2; await Until(() => !boardBusy, 5); await BoardPoll(); await Task.Delay(500); SelfTest.Shot("6-popup-minimised");
            SelfTest.Check("urgent note pops up while minimised on Messages", toast != null && toast.Visible && bt.Unread == 1, "unread " + bt.Unread);
            ShowBoard(); if (toast != null) toast.Clear(); await Task.Delay(1500); SelfTest.Shot("7-messages-back");
        }
    }
}
