using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ElhattabPortals
{
    public class LinkItem
    {
        public string Title { get; set; }
        public string Url { get; set; }
        public int Refresh { get; set; }      // auto-refresh in minutes, 0 = off (kept on this PC only)
        public LinkItem() { Title = ""; Url = ""; }
        public LinkItem(string title, string url) { Title = title; Url = url; }
    }

    public class AppConfig
    {
        public const string OneAppUrl = "https://app.elhattab.online/exec";   // clinic's own domain (v1.3.1); workers.dev is blocked on some Egyptian networks
        public const string OneAppHost = "app.elhattab.online";
        public const string OneAppOldHost = "elhattab-one-app.yahyaelhatab586.workers.dev";
        public const string OneAppTitle = "Elhattab One App";

        // the app now shows ONE page: the Elhattab One App. Old tab lists are replaced by it.
        public void Normalize()
        {
            int refresh = 0;
            if (Links != null) foreach (var l in Links) if (l != null && l.Url == OneAppUrl) refresh = l.Refresh;
            Links = new List<LinkItem> { new LinkItem(OneAppTitle, TestUrl ?? OneAppUrl) { Refresh = refresh } };
            SyncUrl = TestUrl ?? OneAppUrl;
        }

        public List<LinkItem> Links { get; set; }
        public string SyncUrl { get; set; }
        public string PinSalt { get; set; }
        public string PinHash { get; set; }
        public string LastVersion { get; set; }
        public string LastTab { get; set; }
        public bool BoardOff { get; set; }          // hide the Messages tab on this PC
        public string BoardName { get; set; }
        public string BoardToken { get; set; }
        public string LaunchId { get; set; }          // changes on every normal start: the website sign-in is cleared when it changes
        public bool WaUsed { get; set; }              // WhatsApp was opened in the app on this PC: start it early
        public int BoardSeen { get; set; }
        public int IdleMinutes { get; set; } = 0;        // sign out after this many idle minutes (0 = never: stays signed in until the app is closed)
        public bool IdleOff1 { get; set; }               // idle sign-out was switched off once for every existing PC (v1.2.2)
        public bool StartFull { get; set; } = true;      // open in full screen
        public bool ActivityOff { get; set; }            // 1.5 activity log off on this PC (Activity.cs)
        public bool AutoStartSet { get; set; }           // Windows start-up was switched on once automatically
        public bool TrayOn { get; set; } = false;        // closing the window quits the app (admin can switch tray mode on)
        public bool TrayDefaultSet { get; set; }         // closing the window keeps the app running in the tray
        public double Zoom { get; set; } = 1.0;          // page zoom (Ctrl + mouse wheel), remembered
        public List<int> BoardFired { get; set; } = new List<int>();     // reminders already shown on this PC
        public int WinX { get; set; }
        public int WinY { get; set; }
        public int WinW { get; set; }
        public int WinH { get; set; }
        public bool WinMax { get; set; }

        public AppConfig()
        {
            Links = new List<LinkItem>();
            SyncUrl = ""; PinSalt = ""; PinHash = ""; LastVersion = ""; LastTab = ""; BoardName = ""; BoardToken = ""; LaunchId = "";
        }

        public static string TestUrl;                    // self-test only: a made-up page on this PC instead of the clinic app
        public static string TestDir;                    // self-test only: another folder instead of the real one
        public static string Dir
        {
            get { return TestDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ElhattabPortals"); }
        }
        static string FilePath { get { return Path.Combine(Dir, "config.json"); } }

        public static AppConfig Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    string text = File.ReadAllText(FilePath, Encoding.UTF8);
                    try
                    {
                        var c = new JavaScriptSerializer().Deserialize<AppConfig>(text);
                        if (c != null)
                        {
                            if (c.Links == null) c.Links = new List<LinkItem>();
                            if (c.SyncUrl == null) c.SyncUrl = "";
                            if (c.PinSalt == null) c.PinSalt = "";
                            if (c.PinHash == null) c.PinHash = "";
                            if (c.LastVersion == null) c.LastVersion = "";
                            if (c.LastTab == null) c.LastTab = "";
                            if (c.BoardName == null) c.BoardName = "";
                            if (c.BoardToken == null) c.BoardToken = "";
                            if (c.LaunchId == null) c.LaunchId = "";
                            if (c.SyncUrl != (TestUrl ?? OneAppUrl)) { c.BoardToken = ""; c.BoardName = ""; c.BoardSeen = 0; }   // Messages moved to the new sheet: sign in again once
                            if (!c.IdleOff1) { c.IdleMinutes = 0; c.IdleOff1 = true; }
                            c.Normalize();
                            return c;
                        }
                    }
                    catch
                    {
                        File.Copy(FilePath, FilePath + ".bad", true);              // keep the unreadable file, never overwrite it silently
                        if (File.Exists(FilePath + ".bak")) { File.Copy(FilePath + ".bak", FilePath, true); File.Delete(FilePath + ".bak"); return Load(); }     // last good settings (PIN included)
                    }
                }
            }
            catch { }
            var d = new AppConfig(); d.Normalize();
            return d;
        }

        public void Save()
        {
            Directory.CreateDirectory(Dir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this), Encoding.UTF8);
            for (int i = 0; ; i++)
                try
                {
                    if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak"); else File.Move(tmp, FilePath);
                    return;
                }
                catch (Exception ex) when (i < 3 && (ex is IOException || ex is UnauthorizedAccessException)) { System.Threading.Thread.Sleep(60); }     // antivirus may hold the file for a moment
        }

        /* ---------- local admin PIN (stored as a salted hash, never as text) ---------- */
        static string Hash(string salt, string pin)
        {
            using (var kdf = new Rfc2898DeriveBytes(pin, Encoding.UTF8.GetBytes(salt), 10000))
                return Convert.ToBase64String(kdf.GetBytes(32));
        }
        public bool HasPin { get { return !string.IsNullOrEmpty(PinHash); } }
        public void SetPin(string pin)
        {
            var b = new byte[16];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            PinSalt = Convert.ToBase64String(b);
            PinHash = Hash(PinSalt, pin);
        }
        public bool CheckPin(string pin)
        {
            return HasPin && Hash(PinSalt, pin ?? "") == PinHash;
        }
    }

    /// <summary>Talks to AppLinks.gs in the clinic's Apps Script project (optional).</summary>
    public static class Sync
    {
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };

        public static async Task<Dictionary<string, object>> Post(string url, Dictionary<string, object> body)
        {
            var ser = new JavaScriptSerializer();
            using (var content = new StringContent(ser.Serialize(body), Encoding.UTF8, "text/plain"))
            using (var resp = await Http.PostAsync(url, content).ConfigureAwait(false))
            {
                string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                try { return ser.Deserialize<Dictionary<string, object>>(text); }
                catch
                {
                    throw new Exception("The portal did not answer correctly. Check the link, and that AppLinks.gs is added and the script is deployed as a NEW VERSION.");
                }
            }
        }

        static void Require(Dictionary<string, object> r)
        {
            object ok;
            if (r == null || !r.TryGetValue("ok", out ok) || !(ok is bool) || !(bool)ok)
            {
                object m;
                string msg = (r != null && r.TryGetValue("msg", out m)) ? Convert.ToString(m) : "The portal refused the request.";
                throw new Exception(msg);
            }
        }

        public static async Task<List<LinkItem>> Pull(string url)
        {
            var r = await Post(url, new Dictionary<string, object> { { "action", "applinks_get" } }).ConfigureAwait(false);
            Require(r);
            var list = new List<LinkItem>();
            object arrObj;
            var arr = r.TryGetValue("links", out arrObj) ? arrObj as System.Collections.IEnumerable : null;
            if (arr != null)
            {
                foreach (object o in arr)
                {
                    var d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    string t = d.ContainsKey("title") ? Convert.ToString(d["title"]) : "";
                    string u = d.ContainsKey("url") ? Convert.ToString(d["url"]) : "";
                    if (!string.IsNullOrWhiteSpace(u)) list.Add(new LinkItem(t, u));
                }
            }
            return list;
        }

        public static async Task<string> Publish(string url, string adminPassword, List<LinkItem> links)
        {
            var payload = links.Select(l => (object)new Dictionary<string, object> { { "title", l.Title }, { "url", l.Url } }).ToList();
            var r = await Post(url, new Dictionary<string, object>
            {
                { "action", "applinks_save" }, { "pw", adminPassword }, { "links", payload }
            }).ConfigureAwait(false);
            Require(r);
            object m;
            return r.TryGetValue("msg", out m) ? Convert.ToString(m) : "Published.";
        }
    }
}
