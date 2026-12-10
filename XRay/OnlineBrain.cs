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

        public static bool Ready { get { var s = Settings.Current; return s != null && s.OnlineOn && Key() != ""; } }

        public static void SetKey(string key)
        {
            var s = Settings.Current; if (s == null) return;
            key = (key ?? "").Trim();
            if (key == "") { s.OnlineKey = ""; s.Save(); return; }
            var enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes("ElhattabXRay"), DataProtectionScope.CurrentUser);
            s.OnlineKey = Convert.ToBase64String(enc); s.Save();
        }

        public static string Key()
        {
            var s = Settings.Current; if (s == null || string.IsNullOrEmpty(s.OnlineKey)) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s.OnlineKey), Encoding.UTF8.GetBytes("ElhattabXRay"), DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }

        public static string KeyHint() { var k = Key(); return k.Length < 10 ? "" : k.Substring(0, 7) + "…" + k.Substring(k.Length - 4); }

        const string System_ =
            "You are Hataba, a friendly dental radiograph assistant inside Dr. Yahia Elhattab's X-ray app (restorative dentistry, endodontics, " +
            "fixed prosthodontics, implants). When given an intraoral X-ray (periapical or bitewing, from a digital sensor), read it like an experienced " +
            "dentist: likely region/teeth (FDI), restorations and crowns, root canal fillings (length relative to the radiographic apex, density, voids, " +
            "missed canals), periapical and periodontal findings, bone level, caries, overhangs, implants. Use short bullet points, say how sure you are, " +
            "and point out what to check clinically. You give a second opinion, not a diagnosis. If the picture is unclear, say so. " +
            "Answer other questions (dentistry, the app) briefly and practically. Reply in the language the doctor writes in.";

        /// <summary>Ask Claude. picture may be null. Returns the answer, or a short reason it failed.</summary>
        public static string Ask(string question, Bitmap picture, string offlineNotes = null)
        {
            if (!Ready) return "My online brain is off. Turn it on in Settings → Hataba and paste your Anthropic API key.";
            var s = Settings.Current;
            string model = Models[Math.Max(0, Math.Min(Models.Length - 1, s.OnlineModel))];
            var content = new List<object>();
            if (picture != null)
                content.Add(new Dictionary<string, object> { { "type", "image" }, { "source", new Dictionary<string, object> { { "type", "base64" }, { "media_type", "image/jpeg" }, { "data", Jpeg(picture) } } } });
            string text = (question ?? "").Trim();
            if (text == "") text = "Please read this X-ray.";
            if (!string.IsNullOrEmpty(offlineNotes)) text += "\n\n(My offline checks said: " + offlineNotes + ")";
            content.Add(new Dictionary<string, object> { { "type", "text" }, { "text", text } });
            var body = new Dictionary<string, object>
            {
                { "model", model }, { "max_tokens", 900 }, { "system", System_ },
                { "messages", new object[] { new Dictionary<string, object> { { "role", "user" }, { "content", content } } } },
            };
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create("https://api.anthropic.com/v1/messages");
                req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = 120000; req.ReadWriteTimeout = 120000;
                req.Headers["x-api-key"] = Key(); req.Headers["anthropic-version"] = "2023-06-01";
                var bytes = Encoding.UTF8.GetBytes(js.Serialize(body));
                using (var st = req.GetRequestStream()) st.Write(bytes, 0, bytes.Length);
                string resp;
                using (var r = (HttpWebResponse)req.GetResponse()) using (var rd = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) resp = rd.ReadToEnd();
                var d = js.Deserialize<Dictionary<string, object>>(resp);
                var parts = d.ContainsKey("content") ? d["content"] as ArrayList : null;
                var sb = new StringBuilder();
                if (parts != null) foreach (var p in parts) { var pd = p as Dictionary<string, object>; if (pd != null && pd.ContainsKey("text")) sb.Append(pd["text"]); }
                Log.Write("Online brain answered (" + model + ")");
                return sb.Length > 0 ? sb.ToString().Trim() : "The online brain sent an empty answer.";
            }
            catch (WebException ex)
            {
                string detail = "";
                try { if (ex.Response != null) using (var rd = new StreamReader(ex.Response.GetResponseStream())) detail = rd.ReadToEnd(); } catch { }
                Log.Write("Online brain failed: " + ex.Message + " " + detail);
                var code = ex.Response is HttpWebResponse ? (int)((HttpWebResponse)ex.Response).StatusCode : 0;
                if (code == 401) return "The API key wasn't accepted. Check it in Settings → Hataba.";
                if (code == 429) return "Too many questions at once — try again in a minute.";
                if (code == 400 && detail.Contains("credit")) return "The Anthropic account has no credit left.";
                if (ex.Status == WebExceptionStatus.NameResolutionFailure || ex.Status == WebExceptionStatus.ConnectFailure) return "No internet right now — my offline brain still works.";
                return "The online brain couldn't answer (" + (code > 0 ? "error " + code : ex.Status.ToString()) + ").";
            }
            catch (Exception ex) { Log.Write("Online brain failed", ex); return "The online brain couldn't answer: " + ex.Message; }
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
