using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ElhattabXRay
{
    /// <summary>
    /// Keeps the app opening even when one of its parts keeps crashing on a PC.
    /// Every start leaves a "starting" mark that is wiped once the app has run 8 seconds; every fatal error is written down
    /// (with its full details in crash.txt). After two starts that died early, or two crashes within 30 minutes, the next start
    /// is a safe start: the extras (Hataba, clinic sync, cloud copy, backups, faint fix, patient screen) stay paused.
    /// If the app still dies in safe mode, the sensor is also left to KP Dental. Updates always keep running.
    /// A new version, or "Turn everything back on", starts afresh.
    /// </summary>
    public static class SafeStart
    {
        static string Dir { get { return Settings.Dir; } }
        static string StartingFile { get { return Path.Combine(Dir, "starting.txt"); } }
        static string CrashesFile { get { return Path.Combine(Dir, "crashes.txt"); } }
        public static string CrashLog { get { return Path.Combine(Dir, "crash.txt"); } }

        /// <summary>0 = normal, 1 = extras paused, 2 = extras paused and the sensor left to KP Dental.</summary>
        public static int Level { get; private set; }
        public static bool On { get { return Level > 0; } }
        public static string Why { get; private set; }

        /// <summary>Called once at start, before the window is made.</summary>
        public static void Begin()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var st = ReadStarting();
                string ver = Updater.CurrentText;
                // a new version starts afresh: it may be the fix
                if (st.Version != ver) st = new Starting { Version = ver };
                var crashes = ReadCrashes().Where(c => c.Version == ver && (DateTime.Now - c.At).TotalMinutes <= 30).ToList();
                int early = st.Early;
                if (early >= 3 || (early >= 2 && st.Level >= 1)) Level = 2;
                else if (early >= 2 || crashes.Count >= 2 || st.Level >= 1) Level = Math.Max(1, st.Level);
                else Level = 0;
                if (st.Level >= 1 && Level < st.Level) Level = st.Level;     // stays in safe mode until a new version or "Turn everything back on"
                if (Level > 0)
                {
                    Why = early >= 2 ? "Elhattab X-Ray closed by itself " + early + " times while opening"
                        : crashes.Count >= 2 ? "Elhattab X-Ray closed by itself " + crashes.Count + " times in the last 30 minutes"
                        : "Elhattab X-Ray had closed by itself before";
                    Log.Write("Safe start (level " + Level + "): " + Why);
                }
                st.Early = early + 1; st.Level = Level;
                WriteStarting(st);
            }
            catch (Exception ex) { Log.Write("Safe start check failed", ex); }
        }

        /// <summary>The app has been open 8 seconds: this start didn't die early.</summary>
        public static void Healthy()
        {
            try { var st = ReadStarting(); st.Early = 0; WriteStarting(st); } catch { }
        }

        /// <summary>Clears everything: the next start is a normal one.</summary>
        public static void Reset()
        {
            try { if (File.Exists(StartingFile)) File.Delete(StartingFile); if (File.Exists(CrashesFile)) File.Delete(CrashesFile); } catch { }
            Level = 0; Why = null;
            Log.Write("Safe mode turned off: everything back on at the next start");
        }

        /// <summary>Writes a fatal error down (full details in crash.txt) so the next start can be a safe one.</summary>
        public static void Crashed(string where, Exception ex, bool count = true)
        {
            if (count) try { Activity.Crash(where, ex); } catch { }
            try
            {
                Directory.CreateDirectory(Dir);
                if (count) File.AppendAllText(CrashesFile, DateTime.Now.ToString("o") + "\t" + Updater.CurrentText + "\r\n");
                if (File.Exists(CrashLog) && new FileInfo(CrashLog).Length > 200000) File.Delete(CrashLog);
                File.AppendAllText(CrashLog, "==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " v" + Updater.CurrentText + " " + where +
                    (Level > 0 ? " (safe mode " + Level + ")" : "") + "\r\n" + (ex != null ? ex.ToString() : "(no details)") + "\r\n\r\n");
            }
            catch { }
        }

        /// <summary>The newest crash, in one line, for the log and the problem report.</summary>
        public static string LastCrash()
        {
            try
            {
                if (!File.Exists(CrashLog)) return null;
                var lines = File.ReadAllLines(CrashLog);
                int i = Array.FindLastIndex(lines, l => l.StartsWith("==== "));
                return i >= 0 && i + 1 < lines.Length ? lines[i].Substring(5) + ": " + lines[i + 1] : null;
            }
            catch { return null; }
        }

        class Starting { public string Version = ""; public int Early; public int Level; }

        static Starting ReadStarting()
        {
            var s = new Starting();
            try
            {
                if (!File.Exists(StartingFile)) return s;
                var p = File.ReadAllText(StartingFile).Trim().Split('|');
                s.Version = p.Length > 0 ? p[0] : "";
                if (p.Length > 1) int.TryParse(p[1], out s.Early);
                if (p.Length > 2) int.TryParse(p[2], out s.Level);
            }
            catch { }
            return s;
        }

        static void WriteStarting(Starting s)
        {
            File.WriteAllText(StartingFile, s.Version + "|" + s.Early + "|" + s.Level);
        }

        class Crash { public DateTime At; public string Version; }
        static List<Crash> ReadCrashes()
        {
            var list = new List<Crash>();
            try
            {
                if (!File.Exists(CrashesFile)) return list;
                foreach (var l in File.ReadAllLines(CrashesFile))
                {
                    var p = l.Split('\t'); DateTime t;
                    if (p.Length >= 2 && DateTime.TryParse(p[0], null, System.Globalization.DateTimeStyles.RoundtripKind, out t)) list.Add(new Crash { At = t, Version = p[1].Trim() });
                }
            }
            catch { }
            return list;
        }
    }
}
