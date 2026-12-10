using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ElhattabXRay
{
    /// <summary>Hataba's online brain: sends one X-ray picture (no name, no patient details) and the question to
    /// Claude through the doctor's own Anthropic API key, and returns the written reading. Off unless the doctor
    /// turns it on and enters a key. Everything it says is a second opinion, not a diagnosis.</summary>
    public static class OnlineBrain
    {
        public static readonly string[] Models = { "claude-sonnet-5-5", "claude-opus-5-5", "claude-haiku-5-5" };
        public static readonly string[] ModelNames = { "Sonnet (balanced)", "Opus (smartest)", "Haiku (fastest)" };

        // providers: 0 Claude (Anthropic, paid), 1 Gemini (Google, free tier), 2 Groq (free, backup)
        public static readonly string[] Providers = { "Claude", "Gemini (free)", "Groq (free)" };
        public static bool Ready { get { var s = Settings.Current; return s != null && s.OnlineOn && Enumerable.Range(0, 3).Any(p => Key(p) != ""); } }

        static string Raw(int p) { var s = Settings.Current; return s == null ? null : p == 1 ? s.GeminiKey : p == 2 ? s.GroqKey : s.OnlineKey; }

        public static void SetKey(string key) { SetKey(0, key); }
        public static void SetKey(int p, string key)
        {
            var s = Settings.Current; if (s == null) return;
            key = (key ?? "").Trim();
            string v = key == "" ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes("ElhattabXRay"), DataProtectionScope.CurrentUser));
            if (p == 1) s.GeminiKey = v; else if (p == 2) s.GroqKey = v; else s.OnlineKey = v;
            Changed();
        }

        /// <summary>The keys or choices changed on this PC: save and share with the others.</summary>
        public static void Changed()
        {
            var s = Settings.Current; if (s == null) return;
            s.KeysUpdated = DateTime.UtcNow.Ticks; s.Save();
            System.Threading.Tasks.Task.Run(() => { try { var d = Assistant.SharedDir; if (d != null) SyncKeys(d); } catch (Exception ex) { Log.Write("Keys not shared", ex); } });
        }

        // ---- sharing between the clinic's PCs (through the KP data folder every PC already uses)
        class Shared { public long Updated; public string Machine; public bool On; public int Provider; public int Model; public Dictionary<string, string> Keys = new Dictionary<string, string>(); }
        static readonly object keyGate = new object();

        static byte[] SharedKey(string dir)
        {
            // AES key from a clinic secret kept next to the shared memory (made once). Anyone who can open the clinic's
            // KP folder AND has this app could read the keys — fine inside the clinic, never put that folder online.
            string f = Path.Combine(dir, "clinic.secret");
            if (!File.Exists(f)) { var r = new byte[32]; using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(r); File.WriteAllText(f, Convert.ToBase64String(r)); }
            var sec = Convert.FromBase64String(File.ReadAllText(f).Trim());
            using (var kdf = new Rfc2898DeriveBytes(sec, Encoding.UTF8.GetBytes("ElhattabXRay keys v1"), 20000)) return kdf.GetBytes(32);
        }

        static string Seal(byte[] key, string text)
        {
            using (var aes = Aes.Create())
            {
                aes.Key = key; aes.GenerateIV();
                using (var enc = aes.CreateEncryptor()) { var plain = Encoding.UTF8.GetBytes(text); var c = enc.TransformFinalBlock(plain, 0, plain.Length); return Convert.ToBase64String(aes.IV) + ":" + Convert.ToBase64String(c); }
            }
        }
        static string Open(byte[] key, string sealedText)
        {
            var p = sealedText.Split(':'); if (p.Length != 2) return "";
            using (var aes = Aes.Create())
            {
                aes.Key = key; aes.IV = Convert.FromBase64String(p[0]);
                using (var dec = aes.CreateDecryptor()) { var c = Convert.FromBase64String(p[1]); return Encoding.UTF8.GetString(dec.TransformFinalBlock(c, 0, c.Length)); }
            }
        }

        /// <summary>Newest wins: this PC's keys go to the shared file, or the shared ones come to this PC.</summary>
        public static void SyncKeys(string dir)
        {
            var s = Settings.Current; if (s == null || !s.ShareKeys) return;
            lock (keyGate)
            {
                var js = new JavaScriptSerializer();
                string file = Path.Combine(dir, "online-brain.json");
                var key = SharedKey(dir);
                Shared sh = null;
                try { if (File.Exists(file)) sh = js.Deserialize<Shared>(File.ReadAllText(file)); } catch (Exception ex) { Log.Write("Shared keys unreadable", ex); }
                if (sh != null && sh.Updated > s.KeysUpdated)
                {
                    // take the other PC's keys and choices
                    for (int p = 0; p < 3; p++)
                    {
                        string v; string plain = sh.Keys != null && sh.Keys.TryGetValue(p.ToString(), out v) ? Open(key, v) : "";
                        string enc = plain == "" ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Encoding.UTF8.GetBytes("ElhattabXRay"), DataProtectionScope.CurrentUser));
                        if (p == 1) s.GeminiKey = enc; else if (p == 2) s.GroqKey = enc; else s.OnlineKey = enc;
                    }
                    s.OnlineOn = sh.On; s.OnlineProvider = sh.Provider; s.OnlineModel = sh.Model; s.KeysUpdated = sh.Updated; s.Save();
                    Log.Write("Online brain keys taken from " + sh.Machine);
                }
                else if (s.KeysUpdated > 0 && (sh == null || s.KeysUpdated > sh.Updated))
                {
                    var o = new Shared { Updated = s.KeysUpdated, Machine = Environment.MachineName, On = s.OnlineOn, Provider = s.OnlineProvider, Model = s.OnlineModel };
                    for (int p = 0; p < 3; p++) { var k = Key(p); if (k != "") o.Keys[p.ToString()] = Seal(key, k); }
                    File.WriteAllText(file, js.Serialize(o));
                    Log.Write("Online brain keys shared with the other PCs");
                }
            }
        }

        public static string Key() { return Key(0); }
        public static string Key(int p)
        {
            var r = Raw(p); if (string.IsNullOrEmpty(r)) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(r), Encoding.UTF8.GetBytes("ElhattabXRay"), DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }

        public static string KeyHint() { return KeyHint(0); }
        public static string KeyHint(int p) { var k = Key(p); return k.Length < 10 ? "" : k.Substring(0, 6) + "…" + k.Substring(k.Length - 4); }

        const string System_ =
            "You are Hataba, a friendly dental radiograph assistant inside Dr. Yahia Elhattab's X-ray app (restorative dentistry, endodontics, " +
            "fixed prosthodontics, implants). When given an intraoral X-ray (periapical or bitewing, from a digital sensor), read it like an experienced " +
            "dentist: likely region/teeth (FDI), restorations and crowns, root canal fillings (length relative to the radiographic apex, density, voids, " +
            "missed canals), periapical and periodontal findings, bone level, caries, overhangs, implants. Use short bullet points, say how sure you are, " +
            "and point out what to check clinically. You give a second opinion, not a diagnosis. If the picture is unclear, say so. " +
            "Answer other questions (dentistry, the app) briefly and practically. Reply in the language the doctor writes in.";

        /// <summary>Where an X-ray is in the mouth, from the online brain.</summary>
        public class Place { public string Jaw = "", Side = "", Teeth = "", Why = "", By = ""; public int Main, Turn; public bool Mirrored; public double Sure; public string Error; }

        const string LocatePrompt =
            "Locate this dental X-ray. It is shown exactly as on the dentist's screen; the convention is the standard labial view " +
            "(the patient's RIGHT is on the viewer's LEFT; upper teeth crowns point DOWN, lower teeth crowns point UP when correctly turned). " +
            "Reason like a dentist: the main tooth of interest is usually in the middle and treated (root filling, restoration, crown); molars are distal, " +
            "premolars mesial; upper molars have 3 roots and the sinus/zygoma above; lower molars have 2 separate roots and the mandibular canal below. " +
            "If the picture is turned wrongly, say how many degrees CLOCKWISE it must be turned so the crowns point the right way (0, 90, 180 or 270), " +
            "and whether it looks mirrored. Answer with ONLY this JSON, no other text: " +
            "{\"jaw\":\"upper|lower|unsure\",\"side\":\"right|left|unsure\",\"teeth\":[FDI numbers visible],\"main\":FDI number of the main tooth or 0," +
            "\"turn\":0,\"mirrored\":false,\"confidence\":0.0-1.0,\"why\":\"one short sentence\"}";

        public static Place Locate(Bitmap picture)
        {
            var r = new Place();
            if (!Ready || picture == null) { r.Error = "off"; return r; }
            string a = Ask(LocatePrompt, picture, null);
            r.By = a.Contains("answered —") ? "backup" : Providers[Math.Max(0, Math.Min(2, Settings.Current.OnlineProvider))];
            var m = System.Text.RegularExpressions.Regex.Match(a, @"\{[\s\S]*\}");
            if (!m.Success) { r.Error = a; return r; }
            try
            {
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(m.Value);
                Func<string, string> str = k => d.ContainsKey(k) && d[k] != null ? d[k].ToString().Trim().ToLowerInvariant() : "";
                string jaw = str("jaw"), side = str("side");
                r.Jaw = jaw == "upper" ? "Upper" : jaw == "lower" ? "Lower" : "";
                r.Side = side == "right" ? "Right" : side == "left" ? "Left" : "";
                if (d.ContainsKey("teeth") && d["teeth"] is ArrayList) r.Teeth = string.Join(" ", ((ArrayList)d["teeth"]).Cast<object>().Select(o => o.ToString()).Where(t => System.Text.RegularExpressions.Regex.IsMatch(t, "^[1-4][1-8]$")));
                int v; if (int.TryParse(str("main"), out v) && v >= 11 && v <= 48) r.Main = v;
                if (int.TryParse(str("turn"), out v)) r.Turn = ((v % 360) + 360) % 360 / 90 * 90;
                r.Mirrored = str("mirrored") == "true";
                double c; if (double.TryParse(str("confidence"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out c)) r.Sure = Math.Max(0, Math.Min(1, c));
                r.Why = d.ContainsKey("why") && d["why"] != null ? d["why"].ToString() : "";
            }
            catch (Exception ex) { r.Error = "Couldn't read the answer: " + ex.Message; }
            return r;
        }

        class Fail : Exception { public bool TryNext; public Fail(string m, bool next) : base(m) { TryNext = next; } }

        /// <summary>Ask the chosen online brain; if it's busy or down, the next one that has a key. Returns the answer or why it failed.</summary>
        public static string Ask(string question, Bitmap picture, string offlineNotes = null)
        {
            if (!Ready) return "My online brain is off. Turn it on in Settings → Hataba and paste a key (Gemini's is free).";
            var s = Settings.Current;
            string text = (question ?? "").Trim(); if (text == "") text = "Please read this X-ray.";
            if (!string.IsNullOrEmpty(offlineNotes)) text += "\n\n(My offline checks said: " + offlineNotes + ")";
            string img = picture != null ? Jpeg(picture) : null;
            int first = Math.Max(0, Math.Min(2, s.OnlineProvider));
            var order = new[] { first, 1, 2, 0 }.Distinct().Where(p => Key(p) != "").ToList();
            string lastErr = "";
            foreach (var p in order)
            {
                try
                {
                    string a = p == 1 ? AskGemini(text, img) : p == 2 ? AskGroq(text, img) : AskClaude(text, img);
                    if (p != first) a += "\n\n(" + Providers[p] + " answered — " + Providers[first] + " was busy.)";
                    return a;
                }
                catch (Fail f) { lastErr = f.Message; Log.Write("Online brain " + Providers[p] + ": " + f.Message); if (!f.TryNext) break; }
                catch (Exception ex) { lastErr = ex.Message; Log.Write("Online brain " + Providers[p] + " failed", ex); }
            }
            return lastErr == "" ? "The online brain couldn't answer." : lastErr;
        }

        static string Post(string url, Dictionary<string, string> headers, object body, string who)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = 120000; req.ReadWriteTimeout = 120000;
            foreach (var h in headers) req.Headers[h.Key] = h.Value;
            var bytes = Encoding.UTF8.GetBytes(js.Serialize(body));
            try
            {
                using (var st = req.GetRequestStream()) st.Write(bytes, 0, bytes.Length);
                using (var r = (HttpWebResponse)req.GetResponse()) using (var rd = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) return rd.ReadToEnd();
            }
            catch (WebException ex)
            {
                string detail = ""; try { if (ex.Response != null) using (var rd = new StreamReader(ex.Response.GetResponseStream())) detail = rd.ReadToEnd(); } catch { }
                int code = ex.Response is HttpWebResponse ? (int)((HttpWebResponse)ex.Response).StatusCode : 0;
                if (code == 401 || code == 403) throw new Fail("The " + who + " key wasn't accepted. Check it in Settings → Hataba.", true);
                if (code == 429) throw new Fail(who + " is busy (free limit reached) — try again in a minute.", true);
                if (code >= 500) throw new Fail(who + " is down right now.", true);
                if (ex.Status == WebExceptionStatus.NameResolutionFailure || ex.Status == WebExceptionStatus.ConnectFailure) throw new Fail("No internet right now — my offline brain still works.", false);
                throw new Fail(who + " couldn't answer (" + (code > 0 ? "error " + code + " " + Short(detail) : ex.Status.ToString()) + ").", true);
            }
        }
        static string Short(string s) { s = (s ?? "").Replace("\n", " "); return s.Length > 160 ? s.Substring(0, 160) + "…" : s; }

        static string AskGemini(string text, string img)
        {
            var parts = new List<object>();
            if (img != null) parts.Add(new Dictionary<string, object> { { "inline_data", new Dictionary<string, object> { { "mime_type", "image/jpeg" }, { "data", img } } } });
            parts.Add(new Dictionary<string, object> { { "text", text } });
            var body = new Dictionary<string, object>
            {
                { "system_instruction", new Dictionary<string, object> { { "parts", new object[] { new Dictionary<string, object> { { "text", System_ } } } } } },
                { "contents", new object[] { new Dictionary<string, object> { { "role", "user" }, { "parts", parts } } } },
                { "generationConfig", new Dictionary<string, object> { { "maxOutputTokens", 1200 } } },
            };
            string resp = null; Fail last = null;
            foreach (var model in new[] { "gemini-flash-latest", "gemini-2.5-flash" })
            {
                try { resp = Post("https://generativelanguage.googleapis.com/v1beta/models/" + model + ":generateContent", new Dictionary<string, string> { { "x-goog-api-key", Key(1) } }, body, "Gemini"); break; }
                catch (Fail f) { last = f; if (!f.Message.Contains("error 404")) throw; }
            }
            if (resp == null) throw last ?? new Fail("Gemini couldn't answer.", true);
            var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(resp);
            var sb = new StringBuilder();
            var cands = d.ContainsKey("candidates") ? d["candidates"] as ArrayList : null;
            if (cands != null && cands.Count > 0)
            {
                var c0 = cands[0] as Dictionary<string, object>;
                var content = c0 != null && c0.ContainsKey("content") ? c0["content"] as Dictionary<string, object> : null;
                var ps = content != null && content.ContainsKey("parts") ? content["parts"] as ArrayList : null;
                if (ps != null) foreach (var p in ps) { var pd = p as Dictionary<string, object>; if (pd != null && pd.ContainsKey("text")) sb.Append(pd["text"]); }
            }
            if (sb.Length == 0) throw new Fail("Gemini sent an empty answer (it may have refused the picture).", true);
            Log.Write("Online brain answered (Gemini)");
            return sb.ToString().Trim();
        }

        static string AskGroq(string text, string img)
        {
            var content = new List<object> { new Dictionary<string, object> { { "type", "text" }, { "text", text } } };
            if (img != null) content.Add(new Dictionary<string, object> { { "type", "image_url" }, { "image_url", new Dictionary<string, object> { { "url", "data:image/jpeg;base64," + img } } } });
            var body = new Dictionary<string, object>
            {
                { "model", "qwen/qwen3.6-27b" }, { "max_tokens", 1200 },
                { "messages", new object[] { new Dictionary<string, object> { { "role", "system" }, { "content", System_ } }, new Dictionary<string, object> { { "role", "user" }, { "content", content } } } },
            };
            var resp = Post("https://api.groq.com/openai/v1/chat/completions", new Dictionary<string, string> { { "Authorization", "Bearer " + Key(2) } }, body, "Groq");
            var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(resp);
            var ch = d.ContainsKey("choices") ? d["choices"] as ArrayList : null;
            string a = "";
            if (ch != null && ch.Count > 0) { var m = (ch[0] as Dictionary<string, object>)["message"] as Dictionary<string, object>; if (m != null && m.ContainsKey("content")) a = m["content"] as string ?? ""; }
            a = System.Text.RegularExpressions.Regex.Replace(a, "(?s)<think>.*?</think>", "").Trim();      // it may show its thinking first
            if (a == "") throw new Fail("Groq sent an empty answer.", true);
            Log.Write("Online brain answered (Groq)");
            return a;
        }

        static string AskClaude(string text, string img)
        {
            var s = Settings.Current;
            string model = Models[Math.Max(0, Math.Min(Models.Length - 1, s.OnlineModel))];
            var content = new List<object>();
            if (img != null) content.Add(new Dictionary<string, object> { { "type", "image" }, { "source", new Dictionary<string, object> { { "type", "base64" }, { "media_type", "image/jpeg" }, { "data", img } } } });
            content.Add(new Dictionary<string, object> { { "type", "text" }, { "text", text } });
            var body = new Dictionary<string, object>
            {
                { "model", model }, { "max_tokens", 900 }, { "system", System_ },
                { "messages", new object[] { new Dictionary<string, object> { { "role", "user" }, { "content", content } } } },
            };
            var resp = Post("https://api.anthropic.com/v1/messages", new Dictionary<string, string> { { "x-api-key", Key(0) }, { "anthropic-version", "2023-06-01" } }, body, "Claude");
            var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(resp);
            var parts = d.ContainsKey("content") ? d["content"] as ArrayList : null;
            var sb = new StringBuilder();
            if (parts != null) foreach (var p in parts) { var pd = p as Dictionary<string, object>; if (pd != null && pd.ContainsKey("text")) sb.Append(pd["text"]); }
            if (sb.Length == 0) throw new Fail("Claude sent an empty answer.", true);
            Log.Write("Online brain answered (" + model + ")");
            return sb.ToString().Trim();
        }

        static string Jpeg(Bitmap b)
        {
            int max = 1400; double k = Math.Min(1.0, max / (double)Math.Max(b.Width, b.Height));
            using (var s = new Bitmap(b, Math.Max(1, (int)(b.Width * k)), Math.Max(1, (int)(b.Height * k))))
            using (var ms = new MemoryStream())
            {
                var enc = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
                var ps = new EncoderParameters(1); ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
                s.Save(ms, enc, ps);
                return Convert.ToBase64String(ms.ToArray());
            }
        }
    }
}
