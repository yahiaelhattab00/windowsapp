using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Data.Sqlite;

namespace ElhattabXRay
{
    /// <summary>A copy of every X-ray outside the clinic, so a fire, theft or a dead disk never takes them.
    /// Runs on the one PC where it's turned on (the clinic server). Copies only what's new or changed, never deletes
    /// anything in the cloud. Two places: a folder that Google Drive for desktop (or OneDrive) keeps in the cloud,
    /// or a private Cloudflare R2 bucket. Keys, the clinic secret and live database files never leave; the patients'
    /// database goes up as a safe daily snapshot.</summary>
    public static class CloudCopy
    {
        public const string FolderName = "Elhattab X-Ray backup";
        static Timer timer;
        static int running;
        static DateTime soonAt = DateTime.MaxValue;
        public static string Status = "";
        public static event Action Changed;
        static void Say(string s) { Status = s; var c = Changed; if (c != null) try { c(); } catch { } }

        static string ManifestPath { get { return Path.Combine(Settings.Dir, "cloud-copy.json"); } }

        /// <summary>Starts the clock: a first copy two minutes after the app opens, then every 15 minutes.</summary>
        public static void Start()
        {
            if (timer != null) return;
            timer = new Timer(_ =>
            {
                var S = Settings.Current; if (S == null || !S.CopyOn) return;
                DateTime last;
                bool due = DateTime.Now >= soonAt || !Store.TryDateTime(S.CopyLast, out last) || (DateTime.Now - last).TotalMinutes >= 15;
                if (due) { soonAt = DateTime.MaxValue; RunNow(); }
            }, null, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(1));
            Store.Changed += () => { if (soonAt == DateTime.MaxValue) soonAt = DateTime.Now.AddMinutes(1); };
        }

        /// <summary>Copies now in the background. The task's text is the result.</summary>
        public static Task<string> RunNow()
        {
            if (Interlocked.Exchange(ref running, 1) == 1) return Task.FromResult("A copy is already running.");
            return Task.Run(() =>
            {
                try { return Run(); }
                catch (Exception ex) { Log.Write("Cloud copy failed", ex); var S = Settings.Current; if (S != null) { S.CopyNote = "Failed " + Store.Now() + ": " + ex.Message; S.Save(); } Say("Failed: " + ex.Message); return "The copy failed: " + ex.Message; }
                finally { Interlocked.Exchange(ref running, 0); }
            });
        }
        public static bool Running { get { return running == 1; } }

        class Source { public string Label, Root; public string[] SkipDirs; }

        static List<Source> Sources(Settings S)
        {
            var list = new List<Source>();
            if (!string.IsNullOrWhiteSpace(S.KpDataDir) && Directory.Exists(S.KpDataDir))
                list.Add(new Source { Label = "KP Dental", Root = S.KpDataDir, SkipDirs = new[] { "sqlite", "db", "log", "logs", "temp", "tmp" } });
            if (!string.IsNullOrWhiteSpace(S.DataDir) && Directory.Exists(S.DataDir))
                list.Add(new Source { Label = "Elhattab X-Ray", Root = S.DataDir, SkipDirs = new[] { "kp-backup", "temp", "tmp" } });
            return list;
        }

        static bool SkipFile(string path)
        {
            string n = Path.GetFileName(path).ToLowerInvariant(), e = Path.GetExtension(n);
            return n == "clinic.secret" || n == "online-brain.json" || n.StartsWith("~") || e == ".tmp" || e == ".lock" || e == ".secret"
                || n.EndsWith(".db-wal") || n.EndsWith(".db-shm") || n.EndsWith(".db-journal") || n == "desktop.ini" || n == "thumbs.db";
        }

        static IEnumerable<string> Walk(string root, string[] skipDirs)
        {
            var stack = new Stack<string>(); stack.Push(root);
            while (stack.Count > 0)
            {
                string d = stack.Pop();
                string[] files = new string[0], dirs = new string[0];
                try { files = Directory.GetFiles(d); dirs = Directory.GetDirectories(d); } catch (Exception ex) { Log.Write("Cloud copy can't read " + d, ex); }
                foreach (var f in files) if (!SkipFile(f)) yield return f;
                foreach (var s in dirs)
                {
                    string name = Path.GetFileName(s).ToLowerInvariant();
                    if (d == root && skipDirs.Contains(name)) continue;
                    if (name.StartsWith(".")) continue;
                    stack.Push(s);
                }
            }
        }

        static string Run()
        {
            var S = Settings.Current;
            if (S == null || !S.CopyOn) return "The cloud copy is off.";
            var target = Target.For(S);
            if (target == null) { Say("Choose where the copy goes first."); return "Choose where the copy goes first."; }
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            Dictionary<string, string> done = null;
            try { if (File.Exists(ManifestPath)) done = js.Deserialize<Dictionary<string, string>>(File.ReadAllText(ManifestPath)); } catch { }
            if (done == null) done = new Dictionary<string, string>();
            int sent = 0, failed = 0, total = 0; long bytes = 0; string firstError = null;
            Action save = () => { try { Directory.CreateDirectory(Settings.Dir); Store.WriteAtomic(ManifestPath, js.Serialize(done)); } catch { } };
            Say("Copying…");

            foreach (var src in Sources(S))
            {
                foreach (var f in Walk(src.Root, src.SkipDirs))
                {
                    FileInfo fi; try { fi = new FileInfo(f); if (!fi.Exists) continue; } catch { continue; }
                    total++;
                    string rel = src.Label + "/" + f.Substring(src.Root.TrimEnd('\\').Length).TrimStart('\\').Replace('\\', '/');
                    string sig = fi.Length + ":" + fi.LastWriteTimeUtc.Ticks;
                    string key = target.Id + "|" + rel;
                    string had; if (done.TryGetValue(key, out had) && had == sig) continue;
                    try
                    {
                        target.Put(rel, f);
                        done[key] = sig; sent++; bytes += fi.Length;
                        if (sent % 25 == 0) { save(); Say("Copying… " + sent + " files so far"); }
                    }
                    catch (Exception ex)
                    {
                        failed++; if (firstError == null) { firstError = ex.Message; Log.Write("Cloud copy: " + rel, ex); }
                        if (failed >= 20 && sent == 0) break;
                    }
                }
                if (failed >= 20 && sent == 0) break;
            }

            // KP's database: a safe snapshot once a day (the live file can't be copied while KP writes to it)
            if (!string.IsNullOrWhiteSpace(S.KpDataDir))
            {
                string db = Path.Combine(S.KpDataDir, "sqlite", "ypb.db");
                try
                {
                    if (File.Exists(db))
                    {
                        // KP's newest records can be in the -wal file only: its time counts too, or a day's work could wait for the next copy
                        long at = new FileInfo(db).LastWriteTimeUtc.Ticks; var wal = new FileInfo(db + "-wal");
                        if (wal.Exists && wal.Length > 0) at = Math.Max(at, wal.LastWriteTimeUtc.Ticks);
                        string sig = at.ToString();
                        string key = target.Id + "|db-snapshot";
                        string had; done.TryGetValue(key, out had);
                        if (had != sig)
                        {
                            string tmp = Path.Combine(Path.GetTempPath(), "ypb-copy-" + Guid.NewGuid().ToString("N") + ".db");
                            try
                            {
                                using (var c = new SqliteConnection("Data Source=" + db + ";Mode=ReadOnly;Pooling=False"))
                                using (var d = new SqliteConnection("Data Source=" + tmp + ";Pooling=False"))
                                { c.Open(); d.Open(); c.BackupDatabase(d); }
                                target.Put("KP Dental/database/ypb-" + DateTime.Now.ToString("yyyy-MM-dd") + ".db", tmp);
                                done[key] = sig; sent++; bytes += new FileInfo(tmp).Length;
                            }
                            finally { try { File.Delete(tmp); } catch { } }
                        }
                    }
                }
                catch (Exception ex) { failed++; if (firstError == null) firstError = ex.Message; Log.Write("Cloud copy: KP database snapshot", ex); }
            }
            save();

            S.CopyLast = Store.Now();
            string mb = bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0") + " GB" : (bytes / 1048576.0).ToString("0.#") + " MB";
            S.CopyNote = (failed > 0 ? failed + " files failed (" + firstError + "). " : "") + (sent == 0 ? "Up to date" : "Copied " + sent + " new or changed files (" + mb + ")") + " · " + total + " files kept in the cloud copy";
            S.Save();
            Say(S.CopyNote);
            Log.Write("Cloud copy: " + S.CopyNote);
            return S.CopyNote;
        }

        // ------------------------------------------------------------------ where the copy goes
        abstract class Target
        {
            public abstract string Id { get; }
            public abstract void Put(string rel, string file);
            public static Target For(Settings S)
            {
                if (S.CopyKind == 1)
                {
                    if (string.IsNullOrWhiteSpace(S.R2Account) || string.IsNullOrWhiteSpace(S.R2Bucket) || string.IsNullOrWhiteSpace(S.R2KeyId) || string.IsNullOrEmpty(Secret(S))) return null;
                    return new R2(S.R2Account.Trim(), S.R2Bucket.Trim(), S.R2KeyId.Trim(), Secret(S));
                }
                if (string.IsNullOrWhiteSpace(S.CopyDir) || !Directory.Exists(S.CopyDir)) return null;
                return new Folder(S.CopyDir);
            }
        }

        /// <summary>A folder the cloud keeps (Google Drive for desktop's My Drive, OneDrive…), or a USB disk.</summary>
        class Folder : Target
        {
            readonly string root;
            public Folder(string dir) { root = Path.Combine(dir, FolderName); }
            public override string Id { get { return "folder:" + root.ToLowerInvariant(); } }
            public override void Put(string rel, string file)
            {
                string dest = Path.Combine(root, rel.Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                string tmp = dest + ".part";
                using (var a = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var b = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                    a.CopyTo(b);
                File.SetLastWriteTimeUtc(tmp, File.GetLastWriteTimeUtc(file));
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(tmp, dest);
            }
        }

        /// <summary>Cloudflare R2 (S3-compatible), signed with AWS Signature Version 4. The bucket stays private.</summary>
        class R2 : Target
        {
            static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            readonly string account, bucket, keyId, secret;
            public R2(string account, string bucket, string keyId, string secret) { this.account = account; this.bucket = bucket; this.keyId = keyId; this.secret = secret; }
            public override string Id { get { return "r2:" + account + "/" + bucket; } }
            public override void Put(string rel, string file)
            {
                byte[] body;
                using (var a = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var m = new MemoryStream()) { a.CopyTo(m); body = m.ToArray(); }
                Send(FolderName + "/" + rel, body);
            }
            public void Send(string key, byte[] body)
            {
                string host = account + ".r2.cloudflarestorage.com";
                string path = "/" + Uri.EscapeDataString(bucket) + "/" + string.Join("/", key.Split('/').Select(Uri.EscapeDataString));
                var now = DateTime.UtcNow;
                string amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture), date = now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
                string payload = Hex(Sha(body));
                string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
                string canonical = "PUT\n" + path + "\n\nhost:" + host + "\nx-amz-content-sha256:" + payload + "\nx-amz-date:" + amzDate + "\n\n" + signedHeaders + "\n" + payload;
                string scope = date + "/auto/s3/aws4_request";
                string toSign = "AWS4-HMAC-SHA256\n" + amzDate + "\n" + scope + "\n" + Hex(Sha(Encoding.UTF8.GetBytes(canonical)));
                byte[] k = Hmac(Encoding.UTF8.GetBytes("AWS4" + secret), date);
                k = Hmac(k, "auto"); k = Hmac(k, "s3"); k = Hmac(k, "aws4_request");
                string sig = Hex(Hmac(k, toSign));
                using (var req = new HttpRequestMessage(HttpMethod.Put, "https://" + host + path))
                {
                    req.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
                    req.Headers.TryAddWithoutValidation("x-amz-content-sha256", payload);
                    req.Headers.TryAddWithoutValidation("Authorization", "AWS4-HMAC-SHA256 Credential=" + keyId + "/" + scope + ", SignedHeaders=" + signedHeaders + ", Signature=" + sig);
                    req.Content = new ByteArrayContent(body);
                    using (var res = http.SendAsync(req).GetAwaiter().GetResult())
                        if (!res.IsSuccessStatusCode)
                        {
                            string t = ""; try { t = res.Content.ReadAsStringAsync().GetAwaiter().GetResult(); } catch { }
                            var m = System.Text.RegularExpressions.Regex.Match(t ?? "", "<Message>(.*?)</Message>");
                            throw new Exception("Cloudflare said " + (int)res.StatusCode + (m.Success ? ": " + m.Groups[1].Value : ""));
                        }
                }
            }
            static byte[] Sha(byte[] b) { using (var s = SHA256.Create()) return s.ComputeHash(b); }
            static byte[] Hmac(byte[] key, string s) { using (var h = new HMACSHA256(key)) return h.ComputeHash(Encoding.UTF8.GetBytes(s)); }
            static string Hex(byte[] b) { var sb = new StringBuilder(b.Length * 2); foreach (var x in b) sb.Append(x.ToString("x2")); return sb.ToString(); }
        }

        /// <summary>Checks the chosen place works by writing one small file. Returns null when it works, or what's wrong.</summary>
        public static string Test()
        {
            var S = Settings.Current;
            try
            {
                if (S.CopyKind == 1)
                {
                    var t = Target.For(S) as R2;
                    if (t == null) return "Fill in the account ID, bucket, access key ID and secret first.";
                    t.Send(FolderName + "/check.txt", Encoding.UTF8.GetBytes("Elhattab X-Ray can write here. " + Store.Now()));
                    return null;
                }
                var f = Target.For(S) as Folder;
                if (f == null) return "Choose the folder first.";
                string p = Path.Combine(S.CopyDir, FolderName); Directory.CreateDirectory(p);
                File.WriteAllText(Path.Combine(p, "check.txt"), "Elhattab X-Ray can write here. " + Store.Now());
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        // ------------------------------------------------------------------ the R2 secret, encrypted on this PC
        public static void SetSecret(string plain)
        {
            var S = Settings.Current;
            S.R2Secret = string.IsNullOrEmpty(plain) ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Encoding.UTF8.GetBytes("ElhattabXRay"), DataProtectionScope.LocalMachine));
            S.Save();
        }
        static string Secret(Settings S)
        {
            if (string.IsNullOrEmpty(S.R2Secret)) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(S.R2Secret), Encoding.UTF8.GetBytes("ElhattabXRay"), DataProtectionScope.LocalMachine)); }
            catch { return ""; }
        }
        public static string SecretHint { get { var s = Settings.Current; return s == null || string.IsNullOrEmpty(Secret(s)) ? "" : "•••••••• (saved)"; } }
    }

    /// <summary>The clinic server: one PC keeps the X-rays and shares the folder, the others open it over the clinic network.</summary>
    public static class ClinicServer
    {
        public const string ShareName = "ElhattabXRay";

        /// <summary>The folder that holds the X-rays: KP's data folder when KP is used, else this app's folder.</summary>
        public static string XrayRoot(Settings S) { return !string.IsNullOrWhiteSpace(S.KpDataDir) ? S.KpDataDir : S.DataDir; }

        /// <summary>"On this PC", or the server's name when the folder is on another PC.</summary>
        public static string Where(Settings S)
        {
            string r = XrayRoot(S) ?? "";
            if (r.StartsWith(@"\\")) { var parts = r.TrimStart('\\').Split('\\'); return "on the clinic server " + parts[0] + (Directory.Exists(r) ? " (reachable)" : " (can't be reached now)"); }
            try
            {
                var root = Path.GetPathRoot(r);
                if (!string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Network) return "on a network drive " + root + (Directory.Exists(r) ? " (reachable)" : " (can't be reached now)");
            }
            catch { }
            return "on this PC (" + Environment.MachineName + ")";
        }

        /// <summary>The path the other PCs use to reach this PC's X-ray folder once it's shared.</summary>
        public static string SharedPath { get { return @"\\" + Environment.MachineName + @"\" + ShareName; } }

        public static bool IsShared()
        {
            try { return Directory.Exists(SharedPath); } catch { return false; }
        }

        /// <summary>Shares the X-ray folder on the clinic network (Windows asks for permission). True when it worked.</summary>
        public static bool Share(string folder, out string error)
        {
            error = null;
            try
            {
                string cmd = "/c net share " + ShareName + " /delete /y >nul 2>&1 & net share " + ShareName + "=\"" + folder.TrimEnd('\\') + "\" /GRANT:Everyone,FULL /REMARK:\"Elhattab X-Ray X-rays\" /CACHE:None";
                var p = Process.Start(new ProcessStartInfo("cmd.exe", cmd) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                p.WaitForExit(30000);
                if (p.ExitCode != 0) { error = "Windows couldn't share the folder (code " + p.ExitCode + ")."; return false; }
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { error = "Windows' permission request was declined."; return false; }
            catch (Exception ex) { error = ex.Message; return false; }
        }
    }
}
