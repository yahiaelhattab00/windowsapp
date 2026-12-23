using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ElhattabBeforeAfter
{
    /// <summary>Settings and log for this Windows user: %LOCALAPPDATA%\ElhattabBeforeAfter.</summary>
    public static class AppData
    {
        public static string Dir
        {
            get
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ElhattabBeforeAfter");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        static string PrefsFile { get { return Path.Combine(Dir, "prefs.txt"); } }

        static Dictionary<string, string> _prefs;
        static Dictionary<string, string> Prefs
        {
            get
            {
                if (_prefs != null) return _prefs;
                _prefs = new Dictionary<string, string>();
                try
                {
                    if (File.Exists(PrefsFile))
                        foreach (var line in File.ReadAllLines(PrefsFile))
                        {
                            int eq = line.IndexOf('=');
                            if (eq > 0) _prefs[line.Substring(0, eq)] = line.Substring(eq + 1);
                        }
                }
                catch { }
                return _prefs;
            }
        }

        public static string Get(string key, string def = "")
        {
            string v; return Prefs.TryGetValue(key, out v) ? v : def;
        }

        public static void Set(string key, string value)
        {
            Prefs[key] = (value ?? "").Replace("\r", "").Replace("\n", " ");
            try
            {
                var lines = new List<string>();
                foreach (var kv in Prefs) lines.Add(kv.Key + "=" + kv.Value);
                File.WriteAllLines(PrefsFile, lines);
            }
            catch { }
        }
    }

    public static class Log
    {
        public static void Write(string msg, Exception ex = null)
        {
            try
            {
                string f = Path.Combine(AppData.Dir, "log.txt");
                if (File.Exists(f) && new FileInfo(f).Length > 512 * 1024) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + (ex != null ? ": " + ex : "") + Environment.NewLine);
            }
            catch { }
            if (ex != null) Activity.Error(msg, ex);
        }
    }

    /// <summary>Lets a double-click on a .ecases file open it in the app (for this Windows user only).</summary>
    public static class FileTypes
    {
        public static void Register()
        {
            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                using (var ext = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProjectFile.Ext))
                    ext.SetValue("", "ElhattabBeforeAfter.Project");
                using (var type = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\ElhattabBeforeAfter.Project"))
                {
                    type.SetValue("", "Elhattab Before After project");
                    using (var icon = type.CreateSubKey("DefaultIcon")) icon.SetValue("", "\"" + exe + "\",0");
                    using (var cmd = type.CreateSubKey(@"shell\open\command"))
                    {
                        string want = "\"" + exe + "\" \"%1\"";
                        if ((cmd.GetValue("") as string) == want) return;
                        cmd.SetValue("", want);
                    }
                }
                SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex) { Log.Write("Could not register .ecases", ex); }
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll")]
        static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
    }
}
