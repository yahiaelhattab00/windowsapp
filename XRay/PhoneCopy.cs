using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ElhattabXRay
{
    /// <summary>Online copies (2.77 as small phone copies; full size since 3.2.2): a high-quality JPEG of each X-ray, as it looks
    /// in the app, goes to the clinic app, so staff can see it read-only on a phone or a PC elsewhere and send the patient a
    /// private link. The originals never leave this PC and are not changed. Every patient's X-rays that are not removed, within
    /// the chosen range (Settings → Clinic app → Online copies: all, last 12 months, last 3 months, or off). A few copies per run,
    /// at low priority, newest first; it goes on where it stopped when the app opens again.</summary>
    public static class PhoneCopy
    {
        const string Base = "https://app.elhattab.online";
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        static Timer timer;
        static int running;
        static DateTime nextAt = DateTime.MaxValue, soonAt = DateTime.MaxValue, waitUntil = DateTime.MinValue;
        public static string Status = "";
        public static event Action Changed;
        static void Say(string s) { Status = s; var c = Changed; if (c != null) try { c(); } catch { } }

        class Ledger
        {
            public string Digest { get; set; }          // the list the clinic app last took
            public DateTime AskedAt { get; set; }
            public List<string> Need { get; set; }       // copies the clinic app still asks for
            public List<string> Skip { get; set; }       // id|ver that can't be made (missing or too big), not tried again
            public int Sent { get; set; }
            public bool OldFirst { get; set; }           // two PCs with the same X-rays: this one starts from the oldest, so they meet in the middle
            public bool More { get; set; }               // the clinic app took only the newest part of a long list
            public Ledger() { Digest = ""; Need = new List<string>(); Skip = new List<string>(); }
        }
        static Ledger led;
        static readonly object L = new object();
        static string LedgerPath { get { return Path.Combine(Settings.Dir, "phone-copies.json"); } }
        static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        static Ledger Led()
        {
            if (led != null) return led;
            try { if (File.Exists(LedgerPath)) led = Js().Deserialize<Ledger>(File.ReadAllText(LedgerPath)); } catch { }
            if (led == null) led = new Ledger();
            if (led.Need == null) led.Need = new List<string>();
            if (led.Skip == null) led.Skip = new List<string>();
            return led;
        }
        static void SaveLed() { lock (L) { try { Directory.CreateDirectory(Settings.Dir); Store.WriteAtomic(LedgerPath, Js().Serialize(Led())); } catch (Exception ex) { Log.Write("Phone copies list not saved", ex); } } }

        /// <summary>Setting value → months kept (0 = all, -1 = off). 0 Last 12 months, 1 Last 3 months, 2 All (default since 3.2.2), 3 Off.</summary>
        public static int Months(int setting) { return setting == 1 ? 3 : setting == 2 ? 0 : setting == 3 ? -1 : 12; }
        static int PerRun { get { return Light.On ? 8 : 20; } }

        public static void Start()
        {
            if (timer != null) return;
            nextAt = DateTime.Now.AddMinutes(Light.On ? 8 : 5);
            timer = new Timer(_ =>
            {
                try
                {
                    var now = DateTime.Now;
                    if (now < waitUntil || running == 1) return;
                    if (now >= nextAt || now >= soonAt) { soonAt = DateTime.MaxValue; RunNow(); }
                }
                catch (Exception ex) { Log.Write("Phone copies clock", ex); }
            }, null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
            // a new X-ray, a turn or a brightness change: a few minutes later (after the shooting is over)
            Store.Changed += () => { dirty = true; if (soonAt == DateTime.MaxValue) soonAt = DateTime.Now.AddMinutes(3); };
        }

        public static Task RunNow()
        {
            if (Interlocked.Exchange(ref running, 1) == 1) return Task.FromResult(0);
            return Task.Run(() =>
            {
                try
                {
                    Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                    int more = Run();
                    nextAt = DateTime.Now.AddMinutes(more > 0 ? (Light.On ? 3 : 1) : 15);
                }
                catch (Exception ex)
                {
                    Log.Write("Phone copies", ex); Say("Couldn't reach the clinic app: " + ex.Message);
                    nextAt = DateTime.Now.AddMinutes(15);
                }
                finally { Interlocked.Exchange(ref running, 0); }
            });
        }

        /// <summary>Which X-rays should have an online copy now: not removed, in range, file present.</summary>
        internal static List<XImage> Wanted(Settings S, IEnumerable<XImage> all, DateTime now)
        {
            int months = Months(S.PhoneCopies);
            var list = new List<XImage>();
            if (months < 0) return list;
            string from = months == 0 ? "" : now.AddMonths(-months).ToString("yyyy-MM-dd HH:mm:ss");
            foreach (var x in all)
            {
                if (x == null || x.Hidden || string.IsNullOrEmpty(x.PatientId)) continue;
                if (from != "" && string.CompareOrdinal(x.Taken ?? "", from) < 0) continue;
                list.Add(x);
            }
            return list;
        }

        /// <summary>The patients' X-rays with their files and looks. (Store.AllImages has no file for KP Dental's X-rays,
        /// so until 3.2.2 every copy was skipped as "missing".)</summary>
        internal static List<XImage> FilesOf(IEnumerable<string> patientIds, Func<string, List<XImage>> imagesOf)
        {
            var list = new List<XImage>();
            foreach (var id in patientIds.Where(i => !string.IsNullOrEmpty(i)).Distinct()) list.AddRange(imagesOf(id));
            return list;
        }

        /// <summary>The copy's version: changes when the file or its look changes, so the clinic app asks for it again.
        /// Not the default look or sharpness: changing those would send thousands of X-rays again.</summary>
        internal static string Ver(XImage x)
        {
            long len = 0, t = 0;
            try { var fi = new FileInfo(x.FullPath); if (fi.Exists) { len = fi.Length; t = fi.LastWriteTimeUtc.Ticks; } } catch { }
            string s = string.Join("|", len, t, x.Rotation, x.FlipH, x.Brightness, x.Contrast, x.Gamma, x.Invert, x.Sharpen,
                x.Style < 0 ? "d" : x.Style.ToString(), x.Filter) + (x.LowDose != 0 ? "|ld" + x.LowDose : "");     // only when chosen on the X-ray, so the others aren't sent again
            using (var h = SHA1.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s)), 0, 10).Replace("-", "").ToLowerInvariant();
        }

        static string Digest(List<Dictionary<string, object>> items)
        {
            var sb = new StringBuilder();
            foreach (var it in items) sb.Append(it["i"]).Append('|').Append(it["x"]).Append('|').Append(it["t"]).Append('|').Append(it["l"]).Append('|').Append(it["v"]).Append('\n');
            using (var h = SHA256.Create()) return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        // Reading every patient's X-rays takes a while with thousands of them, so the list is kept: made again
        // 15 minutes after a change at the earliest, and every 2 hours.
        static List<Dictionary<string, object>> items;
        static Dictionary<string, XImage> byId;
        static DateTime scanAt;
        static int scanRange;
        static volatile bool dirty;
        static void Scan(Settings S)
        {
            double age = (DateTime.Now - scanAt).TotalMinutes;
            if (items != null && scanRange == S.PhoneCopies && age >= 0 && age < (dirty ? 15 : 120)) return;
            dirty = false;
            var wanted = Months(S.PhoneCopies) < 0 ? new List<XImage>() : Wanted(S, FilesOf(Store.Patients.Select(p => p.Id), id => Store.ImagesOf(id)), DateTime.Now);
            var by = new Dictionary<string, XImage>();
            var list = new List<Dictionary<string, object>>();
            foreach (var x in wanted.OrderBy(w => w.Id, StringComparer.Ordinal))
            {
                if (by.ContainsKey(x.Id)) continue;
                by[x.Id] = x;
                list.Add(new Dictionary<string, object> { { "i", x.Id }, { "x", x.PatientId }, { "t", x.Taken ?? "" }, { "l", x.Teeth ?? "" }, { "v", Ver(x) } });
            }
            byId = by; items = list; scanAt = DateTime.Now; scanRange = S.PhoneCopies;
        }

        /// <summary>One run: tell the clinic app the list when it changed, then send a few of the copies it asks for. Returns how many are left.</summary>
        static int Run()
        {
            var S = Settings.Current;
            string token = ClinicSync.TokenNow();
            if (S == null || token == "") { Say(""); return 0; }
            bool off = Months(S.PhoneCopies) < 0;
            Scan(S);
            var lg = Led();
            string dg = Digest(items);
            // asked again while copies are left: another X-ray PC with the same X-rays may have sent some meanwhile
            double asked = (DateTime.Now - lg.AskedAt).TotalMinutes;
            bool ask = dg != lg.Digest || (lg.More && lg.Need.Count == 0) || (lg.Need.Count > 0 && asked >= 30) || asked < 0 || asked >= 360;
            if (ask)
            {
                var r = Call(HttpMethod.Post, "/_xr/meta", token, Js().Serialize(new Dictionary<string, object> { { "items", items }, { "all", true }, { "range", Months(S.PhoneCopies) } }), null, null);
                if (r == null) return 0;
                var need = new List<string>();
                object n; if (r.TryGetValue("need", out n) && n is System.Collections.ArrayList) foreach (var o in (System.Collections.ArrayList)n) need.Add(Convert.ToString(o));
                lock (L) { lg.Digest = dg; lg.AskedAt = DateTime.Now; lg.Need = need; lg.OldFirst = Yes(r, "rev"); lg.More = Yes(r, "more"); }
                SaveLed();
            }
            if (off) { Say("Online copies are off. The clinic app holds none from this PC."); return 0; }

            // newest first: today's X-rays get online before last year's
            var todo = lg.Need.Where(byId.ContainsKey).OrderByDescending(i => byId[i].Taken ?? "", StringComparer.Ordinal).ToList();
            if (lg.OldFirst) todo.Reverse();
            int done = 0;
            foreach (var id in todo)
            {
                if (done >= PerRun || DateTime.Now < waitUntil) break;
                var x = byId[id]; string key = id + "|" + Ver(x);
                if (lg.Skip.Contains(key)) { lock (L) lg.Need.Remove(id); continue; }
                // somebody is using the PC: wait for a quiet moment, at most two minutes, then send one and stop for now
                int waited = 0;
                while (MainForm.Idle.Seconds() < 10 && waited < 120) { Thread.Sleep(1000); waited++; }
                Copy c = null;
                try { c = Make(x); } catch (Exception ex) { Log.Write("Phone copy of " + id + " not made", ex); }
                if (c == null) { lock (L) { lg.Skip.Add(key); lg.Need.Remove(id); } continue; }
                var body = new byte[c.Thumb.Length + c.Full.Length];
                Buffer.BlockCopy(c.Thumb, 0, body, 0, c.Thumb.Length); Buffer.BlockCopy(c.Full, 0, body, c.Thumb.Length, c.Full.Length);
                var r = Call(HttpMethod.Put, "/_xr/up?i=" + Uri.EscapeDataString(id), token, null, body, new Dictionary<string, string> {
                    { "x-thumb-length", c.Thumb.Length.ToString() }, { "x-width", c.W.ToString() }, { "x-height", c.H.ToString() } });
                if (r == null) { if (lastCode == 413 || lastCode == 415) lock (L) { lg.Skip.Add(key); lg.Need.Remove(id); } else if (lastCode == 404) lock (L) { lg.Need.Remove(id); lg.Digest = ""; } else break; }
                else { lock (L) { lg.Need.Remove(id); lg.Sent++; } done++; Activity.Use("phone_copy.sent"); }
                if (waited >= 120) break;
                Thread.Sleep(Light.On ? 3000 : 1000);
            }
            if (lg.Skip.Count > 2000) lock (L) lg.Skip.RemoveRange(0, lg.Skip.Count - 2000);
            SaveLed();
            int left = lg.Need.Count(byId.ContainsKey);
            if (lastCode == 401 || lastCode == 503 || lastCode == 507) return 0;
            Say(left > 0 ? "Sending online copies: " + left + " to go (" + byId.Count + " X-rays). It goes on by itself while the app is open."
                         : byId.Count + " X-rays can be seen in the clinic app. Last checked " + DateTime.Now.ToString(Settings.TimeFormat) + ".");
            return left;
        }

        static bool Yes(Dictionary<string, object> r, string k) { object v; return r.TryGetValue(k, out v) && v is bool && (bool)v; }

        static int lastCode;
        static Dictionary<string, object> Call(HttpMethod m, string path, string token, string json, byte[] bytes, Dictionary<string, string> headers)
        {
            lastCode = 0;
            using (var req = new HttpRequestMessage(m, Base + path))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (json != null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                else { req.Content = new ByteArrayContent(bytes); req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream"); }
                if (headers != null) foreach (var h in headers) req.Headers.TryAddWithoutValidation(h.Key, h.Value);
                var res = http.SendAsync(req).GetAwaiter().GetResult();
                lastCode = (int)res.StatusCode;
                var text = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                if (lastCode == 401) { Say("The clinic app doesn't know this PC. Link it again (above) to send online copies."); waitUntil = DateTime.Now.AddMinutes(30); return null; }
                if (lastCode == 503) { Say("The clinic app is busy; online copies wait a few minutes."); waitUntil = DateTime.Now.AddMinutes(10); return null; }
                if (lastCode == 507) { Say("The free online space is full, so no more X-rays are sent. Everything stays on this PC."); waitUntil = DateTime.Now.AddHours(6); return null; }
                // the clinic app before the phone copies went live: look again in an hour
                if (lastCode == 404 && path == "/_xr/meta") { Say("The clinic app doesn't take online copies yet. This PC looks again every hour."); waitUntil = DateTime.Now.AddHours(1); return null; }
                if (!res.IsSuccessStatusCode) { if (lastCode != 413 && lastCode != 415 && lastCode != 404) throw new Exception("The clinic app answered " + lastCode + "."); return null; }
                try { return Js().Deserialize<Dictionary<string, object>>(text); } catch { throw new Exception("The clinic app sent an answer this PC can't read."); }
            }
        }

        internal class Copy { public byte[] Thumb, Full; public int W, H; }

        /// <summary>The copy as the X-ray looks in the app: a small picture for the list, and one at full size and high quality.</summary>
        internal static Copy Make(XImage x)
        {
            if (!File.Exists(x.FullPath)) return null;
            ImageOps.Background = true;
            try { using (var b = Exporter.Rendered(x)) return Make(b); }
            finally { ImageOps.Background = false; }
        }
        internal static Copy Make(Bitmap b)
        {
            var c = new Copy();
            foreach (var t in new[] { new[] { 4096, 95 }, new[] { 4096, 88 }, new[] { 3000, 85 }, new[] { 2000, 80 } })
            {
                int w, h; c.Full = Jpeg(b, t[0], t[1], out w, out h); c.W = w; c.H = h;
                if (c.Full.Length < 5 * 1024 * 1024) break;
            }
            int tw, th; c.Thumb = Jpeg(b, 320, 70, out tw, out th);
            if (c.Full.Length + c.Thumb.Length > 6 * 1024 * 1024) return null;
            return c;
        }

        static byte[] Jpeg(Bitmap src, int longSide, long quality, out int w, out int h)
        {
            double k = Math.Min(1.0, longSide / (double)Math.Max(src.Width, src.Height));
            w = Math.Max(1, (int)Math.Round(src.Width * k)); h = Math.Max(1, (int)Math.Round(src.Height * k));
            using (var dst = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            using (var ms = new MemoryStream())
            {
                using (var g = Graphics.FromImage(dst))
                {
                    g.Clear(Color.Black); g.InterpolationMode = k == 1.0 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, w, h));
                }
                var enc = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);
                var ps = new EncoderParameters(1); ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                dst.Save(ms, enc, ps);
                return ms.ToArray();
            }
        }

        /// <summary>Settings line.</summary>
        public static string Text()
        {
            var S = Settings.Current;
            if (!ClinicSync.Linked) return "Link this PC first (above). Then the X-rays can be seen in the clinic app, on a phone or another PC.";
            if (S != null && Months(S.PhoneCopies) < 0) return "Off. Staff can't see this PC's X-rays in the clinic app.";
            return Status != "" ? Status : "Starting a few minutes after the app opens.";
        }
    }
}
