using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace ElhattabPortals
{
    /// <summary>WhatsApp inside the app (1.9.0): every WhatsApp button of the clinic page opens the chat here, message already written,
    /// instead of the PC's browser. It is WhatsApp's own website (web.whatsapp.com), linked to the phone once with its QR code.
    /// The app only opens the chat; a person always presses Send.</summary>
    public partial class MainForm
    {
        static string WaBase { get { return AppConfig.TestUrl != null ? "http://localhost:8793/wa" : "https://web.whatsapp.com"; } }
        Tab WaTab() { return tabs.Find(x => x.IsWa); }
        string waWanted;                    // the chat to open as soon as WhatsApp has started
        bool waStarting; int waSeq;

        // wa.me/2010…?text=…, api.whatsapp.com/send?…, web.whatsapp.com/send?…, whatsapp://send?… -> "phone=…&text=…"; null = some other link
        internal static string WaQuery(string url)
        {
            Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return null;
            string h = u.Host.ToLowerInvariant(), path = u.AbsolutePath.Trim('/'), phone = "", text = "";
            foreach (var kv in u.Query.TrimStart('?').Split('&'))
            {
                if (kv.StartsWith("phone=")) phone = Digits(Uri.UnescapeDataString(kv.Substring(6)));
                else if (kv.StartsWith("text=")) text = kv.Substring(5);
            }
            if (u.Scheme == "whatsapp") { if (h != "send") return null; }
            else if (u.Scheme != "https" && u.Scheme != "http") return null;
            else if (h == "wa.me") { if (path != Digits(path)) return null; phone = path; }
            else if (h == "api.whatsapp.com" || h == "web.whatsapp.com") { if (path != "send") return null; }
            else return null;
            return string.Join("&", new[] { phone == "" ? "" : "phone=" + phone, text == "" ? "" : "text=" + text }.Where(x => x != ""));
        }
        static string Digits(string s) { return new string(s.Where(c => c >= '0' && c <= '9').ToArray()); }

        // links that leave the page: WhatsApp opens in the app, everything else in the PC's browser
        void OpenLink(string url)
        {
            string q = WaTab() == null ? null : WaQuery(url);
            if (q == null) OpenExternal(url); else { var _ = OpenWa(q); }
        }

        async Task OpenWa(string q)
        {
            try
            {
                var t = WaTab(); int seq = ++waSeq;
                string go = WaBase + "/send?" + q;
                adminOpen = false; active = t; ShowActive(); PushTab(t);
                if (t.View.CoreWebView2 == null || waStarting) { waWanted = go; await StartWaView(t); return; }
                if (!t.Loading && !t.Offline && await WaQuick(t, q, () => seq == waSeq)) return;
                if (seq != waSeq) return;                                   // another chat was asked for meanwhile
                waWanted = go; t.Offline = false; t.View.CoreWebView2.Navigate(go);
            }
            catch (Exception ex) { Log.Write("Open WhatsApp", ex); }
        }

        // WhatsApp is already open: ask the page itself to open the chat, which skips loading WhatsApp again.
        // It counts only when the message is seen in the box; otherwise the chat is opened by its address (slower, always right).
        // A box that already holds the same words (left in another patient's chat) is never taken as proof.
        async Task<bool> WaQuick(Tab t, string q, Func<bool> current)
        {
            int i = q.IndexOf("text="); if (i < 0 || !q.StartsWith("phone=")) return false;
            string key = new string(Uri.UnescapeDataString(q.Substring(i + 5)).Where(char.IsLetterOrDigit).Take(24).ToArray());
            if (key.Length < 4) return false;
            const string has = "function has(k){return [].some.call(document.querySelectorAll('#main [contenteditable=true]'),function(b){return b.innerText.replace(/[^\\p{L}\\p{N}]/gu,'').indexOf(k)>=0})}";
            string k = ser.Serialize(key);
            string js = "(function(){" + has + @"
if(!document.getElementById('pane-side')||has(" + k + @"))return false;
var a=document.createElement('a'),seen=false,done=false;a.href=" + ser.Serialize("whatsapp://send?" + q) + @";a.style.display='none';document.body.appendChild(a);
function f(e){if(e.target!==a)return;seen=true;done=e.defaultPrevented;e.preventDefault()}
window.addEventListener('click',f);var r=a.dispatchEvent(new MouseEvent('click',{bubbles:true,cancelable:true,view:window}));
window.removeEventListener('click',f);a.remove();return seen?done:!r})()";
            var cw = t.View.CoreWebView2;
            if (await cw.ExecuteScriptAsync(js) != "true") return false;
            for (int n = 0; n < 15 && current(); n++)
            {
                await Task.Delay(200);
                if (await cw.ExecuteScriptAsync("(function(){" + has + "return has(" + k + ")})()") == "true") return true;
            }
            return false;
        }

        async Task StartWaView(Tab t)
        {
            if (waStarting || t.View.CoreWebView2 != null) return;
            waStarting = true;
            try
            {
                if (!cfg.WaUsed) { cfg.WaUsed = true; cfg.Save(); }
                await t.View.EnsureCoreWebView2Async(env);
                var cw = t.View.CoreWebView2;
                cw.Settings.AreDevToolsEnabled = false;
                cw.Settings.IsStatusBarEnabled = false;
                cw.DocumentTitleChanged += (s, e) => PushTab(t);             // "(3) WhatsApp" -> the number on the button
                cw.DOMContentLoaded += (s, e) => MarkReady(t);
                cw.ProcessFailed += (s, e) => OnProcessFailed(t, e);
                cw.NavigationStarting += (s, e) =>
                {
                    Uri u; if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out u)) return;
                    if (u.Scheme == "whatsapp") { e.Cancel = true; return; }
                    if (u.Scheme != "data") t.Offline = false;
                    t.Loading = true; PushTab(t);
                };
                cw.NavigationCompleted += (s, e) =>
                {
                    t.Loading = false;
                    if (e.IsSuccess) { if (!t.Offline) t.Fails = 0; }
                    else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && !t.Offline)
                    {
                        t.Offline = true; t.Fails++;
                        Log.Write("Could not load WhatsApp (" + e.WebErrorStatus + ")");
                        cw.NavigateToString(OfflineHtml.Replace("{{WAIT}}", Math.Min(60, 5 * (1 << Math.Min(t.Fails - 1, 4))).ToString()));
                    }
                    PushTab(t);
                };
                cw.WebMessageReceived += (s, e) =>
                {
                    string m; try { m = e.TryGetWebMessageAsString(); } catch { return; }
                    if (m == "retry" && t.Offline) { t.Offline = false; cw.Navigate(waWanted ?? WaBase); }
                };
                cw.NewWindowRequested += (s, e) => { e.Handled = true; OpenLink(e.Uri); };      // links inside chats
                cw.Navigate(waWanted ?? WaBase);
            }
            catch (Exception ex) { Log.Write("WhatsApp failed to start", ex); t.Loading = false; }
            finally { waStarting = false; }
        }

        // this PC uses WhatsApp: have it ready before the first message (after the clinic page, so that one is never slowed down)
        void WarmWa()
        {
            if (!cfg.WaUsed) return;
            var tm = new System.Windows.Forms.Timer { Interval = 15000 };
            tm.Tick += (s, e) => { tm.Stop(); tm.Dispose(); var t = WaTab(); if (t != null && !quitting) { var _ = StartWaView(t); } };
            tm.Start();
        }

        void LeaveWa() { var m = tabs.Find(x => !x.IsBoard && !x.IsWa); if (m != null) { active = m; ShowActive(); PushTab(m); } }
    }
}
