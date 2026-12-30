using System;
using System.Net.WebSockets;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ElhattabXRay
{
    /// <summary>One quiet connection to the clinic app, so a patient changed on a phone, the website or the other X-ray PC
    /// shows here within seconds. The clinic app only says "something changed" (no names, nothing about the patient);
    /// the normal patient sync (ClinicSync) then runs at once. An idle connection costs nothing of the clinic app's free
    /// daily limit. Without it (no internet, old Windows) the sync every few minutes goes on as before.</summary>
    public class ClinicLive
    {
        readonly string url; readonly Func<string> token; readonly Action pull, edits;
        public int PingMs = 45000, DeadMs = 120000, FirstWaitMs = 5000, RefusedMs = 30 * 60000;
        volatile bool stop;
        /// <summary>True while the clinic app has accepted this PC's connection.</summary>
        public volatile bool On;
        long seen;

        public ClinicLive(string url, Func<string> token, Action pull, Action edits = null) { this.url = url; this.token = token; this.pull = pull; this.edits = edits ?? (() => { }); }
        public void Start() { new Thread(Loop) { IsBackground = true, Name = "Clinic live" }.Start(); }
        public void Stop() { stop = true; }

        void Loop()
        {
            int fails = 0; bool before = false; string refused = ""; DateTime refusedAt = DateTime.MinValue; var rnd = new Random();
            while (!stop)
            {
                string t = ""; try { t = token() ?? ""; } catch { }
                // a refused token (unlinked in the clinic app) is not tried again every few seconds
                if (t == "" || (t == refused && (DateTime.Now - refusedAt).TotalMilliseconds < RefusedMs)) { Thread.Sleep(Math.Min(5000, FirstWaitMs)); continue; }
                try
                {
                    bool welcomed = Session(t, before).GetAwaiter().GetResult();
                    if (welcomed) { before = true; fails = 0; } else { refused = t; refusedAt = DateTime.Now; continue; }
                }
                catch (PlatformNotSupportedException) { Log.Write("Clinic live: this Windows can't keep a live connection; the sync every few minutes goes on"); return; }
                catch (Exception ex) { if (On) { before = true; fails = 0; } if (fails == 0) Log.Write("Clinic live: not connected (" + ex.GetBaseException().Message + "), trying again"); }
                On = false; fails++;
                int wait = (int)Math.Min(300000, FirstWaitMs * Math.Pow(2, Math.Min(fails - 1, 6)));
                Thread.Sleep(wait / 2 + rnd.Next(wait));
            }
        }

        /// <summary>One connection until it ends. False when the clinic app doesn't know this PC (any more).</summary>
        async Task<bool> Session(string t, bool again)
        {
            using (var ws = new ClientWebSocket())
            using (var cts = new CancellationTokenSource())
            {
                Touch();
                cts.CancelAfter(30000);                                  // to connect and be accepted
                await ws.ConnectAsync(new Uri(url), cts.Token).ConfigureAwait(false);
                await Send(ws, "{\"x\":\"" + t.Replace("\\", "").Replace("\"", "") + "\"}", cts.Token).ConfigureAwait(false);
                Timer ping = null;
                try
                {
                    var buf = new byte[4096]; var sb = new StringBuilder();
                    while (!stop)
                    {
                        var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token).ConfigureAwait(false);
                        Touch();
                        if (r.MessageType == WebSocketMessageType.Close)
                        {
                            bool refused = (int?)r.CloseStatus == 4001;
                            try { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", cts.Token).ConfigureAwait(false); } catch { }
                            return refused ? false : Ended();
                        }
                        if (sb.Length < 65536) sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                        if (!r.EndOfMessage) continue;
                        string m = sb.ToString(); sb.Clear();
                        if (m.Contains("\"t\":\"hi\""))
                        {
                            On = true; cts.CancelAfter(Timeout.Infinite);
                            ping = new Timer(_ =>
                            {
                                try
                                {
                                    if (Environment.TickCount - (int)Interlocked.Read(ref seen) > DeadMs) { cts.Cancel(); return; }     // the line is dead (PC slept, Wi-Fi changed)
                                    Send(ws, "ping", cts.Token).ContinueWith(x => { var e = x.Exception; });
                                }
                                catch { }
                            }, null, PingMs, PingMs);
                            if (again) { pull(); edits(); }                          // it was away: something may have changed meanwhile
                        }
                        else if (m.Contains("\"t\":\"c\"")) pull();
                        else if (m.Contains("\"t\":\"e\"")) edits();       // an edit made on the other X-ray PC, or its answer (ClinicEdits)
                    }
                }
                finally { if (ping != null) ping.Dispose(); }
                return true;
            }
        }
        static bool Ended() { throw new Exception("the clinic app closed the connection"); }
        void Touch() { Interlocked.Exchange(ref seen, Environment.TickCount); }
        static Task Send(ClientWebSocket ws, string s, CancellationToken ct) { return ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(s)), WebSocketMessageType.Text, true, ct); }

        /// <summary>Build check (--selftest-live): against a small server on this PC with made-up answers.</summary>
        public static int SelfTest(string dir)
        {
            var rep = new StringBuilder(); int bad = 0;
            Action<bool, string> ok = (c, s) => { if (!c) bad++; lock (rep) rep.AppendLine((c ? "ok    " : "FAIL  ") + s); };
            Func<Func<bool>, int, bool> until = (f, ms) => { for (int i = 0; i < ms / 50; i++) { if (f()) return true; Thread.Sleep(50); } return f(); };
            HttpListener web = null; ClinicLive live = null;
            try
            {
                int port = 18000 + new Random().Next(9000);
                web = new HttpListener(); web.Prefixes.Add("http://localhost:" + port + "/"); web.Start();
                int conns = 0, pulls = 0, pings = 0, edited = 0; string hello = ""; WebSocket cur = null; bool refuse = false;
                Action<WebSocket, string> say = (w, s) => w.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(s)), WebSocketMessageType.Text, true, CancellationToken.None).Wait(5000);
                Task.Run(async () =>
                {
                    while (web.IsListening)
                    {
                        var c = await web.GetContextAsync(); var w = (await c.AcceptWebSocketAsync(null)).WebSocket; cur = w; Interlocked.Increment(ref conns);
                        var z = Task.Run(async () =>
                        {
                            var b = new byte[2048];
                            try
                            {
                                while (w.State == WebSocketState.Open)
                                {
                                    var r = await w.ReceiveAsync(new ArraySegment<byte>(b), CancellationToken.None); if (r.MessageType == WebSocketMessageType.Close) return;
                                    string m = Encoding.UTF8.GetString(b, 0, r.Count);
                                    if (m == "ping") { Interlocked.Increment(ref pings); say(w, "pong"); continue; }
                                    hello = m;
                                    if (refuse) { await w.CloseOutputAsync((WebSocketCloseStatus)4001, "sign in", CancellationToken.None); return; }
                                    say(w, "{\"t\":\"hi\",\"v\":\"1\",\"s\":\"1\"}");
                                }
                            }
                            catch { }
                        });
                    }
                });
                live = new ClinicLive("ws://localhost:" + port + "/_live", () => "tok-1", () => Interlocked.Increment(ref pulls), () => Interlocked.Increment(ref edited)) { PingMs = 300, DeadMs = 5000, FirstWaitMs = 200 };
                live.Start();
                ok(until(() => live.On, 10000), "connects and is accepted");
                ok(hello == "{\"x\":\"tok-1\"}", "signs in with this PC's own token");
                Thread.Sleep(200); ok(pulls == 0, "no extra sync at the first connection");
                say(cur, "{\"t\":\"c\"}"); ok(until(() => pulls == 1, 3000), "a change in the clinic app starts a sync at once");
                say(cur, "{\"t\":\"e\"}"); ok(until(() => edited == 1, 3000) && pulls == 1, "an edit from the other X-ray PC is fetched at once");
                ok(until(() => pings >= 2, 5000), "keeps the line awake"); ok(pulls == 1, "an answered ping starts no sync");
                cur.Abort(); ok(until(() => conns == 2 && live.On && pulls == 2, 10000), "a lost connection comes back by itself and catches up");
                refuse = true; cur.Abort(); ok(until(() => conns == 3, 10000), "asks again"); Thread.Sleep(2500);
                ok(conns == 3 && !live.On, "an unlinked PC stops asking");
            }
            catch (Exception ex) { ok(false, "crashed: " + ex); }
            finally { try { if (live != null) live.Stop(); if (web != null) web.Stop(); } catch { } }
            try { System.IO.Directory.CreateDirectory(dir); System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "report.txt"), rep.ToString()); } catch { }
            return bad == 0 ? 0 : 1;
        }
    }
}
