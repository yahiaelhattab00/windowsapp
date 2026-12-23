using System;
using System.IO;
using System.Web.Script.Serialization;

namespace KPSensorHelper
{
    /// <summary>What the helper learned about where the X-ray thumbnails are (set by "Teach").</summary>
    public class ThumbInfo
    {
        public int Mode { get; set; }                 // 0 = not taught, 1 = found by Windows (UI Automation), 2 = fixed position
        public int ContainerType { get; set; }        // UIA ControlType id of the list that holds the thumbnails
        public string ContainerAutoId { get; set; }
        public string ContainerClass { get; set; }
        public double ContainerRelX { get; set; }     // centre of the list, pixels from the window's left / top
        public double ContainerRelY { get; set; }
        public int ItemType { get; set; }             // UIA ControlType id of one thumbnail
        public bool NewestLast { get; set; }          // true = newest thumbnail is the last one in the list
        public double ClickRelX { get; set; }         // position mode: where to click, from the window's left / top
        public double ClickRelY { get; set; }
        public bool ViewerIsWindow { get; set; }      // full screen opens as its own window
        public ThumbInfo() { ContainerAutoId = ""; ContainerClass = ""; NewestLast = true; }
    }

    public class ButtonInfo
    {
        public int Mode { get; set; }                 // 0 = use Name, 1 = taught by Windows name, 2 = fixed position
        public string Name { get; set; }
        public double RelX { get; set; }
        public double RelY { get; set; }
        public ButtonInfo() { Name = ""; }
    }

    public class Settings
    {
        // switches (tray menu + shortcuts)
        public bool KeepSensorOpen { get; set; }
        public bool FullScreenNew { get; set; }
        public bool AutoClear { get; set; }
        public int ImageLimit { get; set; }
        public int ClearAfterSec { get; set; }        // when full screen is inside the main window: wait this long after the last image

        // KP Dental
        public string ProcessName { get; set; }
        public string AppExe { get; set; }
        public string ServerExe { get; set; }
        public string ServerProcess { get; set; }
        public bool StartKpIfClosed { get; set; }
        public string OpenName { get; set; }
        public string OpenedName { get; set; }
        public string OpenedTextPrefix { get; set; }
        public string WatchFolder { get; set; }

        public ThumbInfo Thumb { get; set; }
        public ButtonInfo Clear { get; set; }
        public string LastVersion { get; set; }

        public Settings()
        {
            KeepSensorOpen = true; FullScreenNew = true; AutoClear = true;
            ImageLimit = 6; ClearAfterSec = 60;
            ProcessName = "KP Dental";
            AppExe = @"C:\KP Dental\KP Dental-Client\KP Dental.exe";
            ServerExe = @"C:\KP Dental\KP Dental-Server\kp-dental-server.exe";
            ServerProcess = "kp-dental-server";
            StartKpIfClosed = true;
            OpenName = "Open"; OpenedName = "Close"; OpenedTextPrefix = "SN:";
            WatchFolder = @"C:\KP Dental";
            Thumb = new ThumbInfo();
            Clear = new ButtonInfo { Name = "Clear" };
            LastVersion = "";
        }

        public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KPSensorHelper"); } }
        static string FilePath { get { return Path.Combine(Dir, "settings.json"); } }

        public static Settings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath));
                    if (s != null)
                    {
                        if (s.Thumb == null) s.Thumb = new ThumbInfo();
                        if (s.Clear == null) s.Clear = new ButtonInfo { Name = "Clear" };
                        if (s.ImageLimit < 1) s.ImageLimit = 6;
                        return s;
                    }
                }
            }
            catch (Exception ex) { Log.Write("Settings could not be read, using defaults", ex); }
            return new Settings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch (Exception ex) { Log.Write("Settings could not be saved", ex); }
        }
    }

    /// <summary>Log in C:\ProgramData\KPSensorHelper\log.txt (kept small).</summary>
    public static class Log
    {
        static readonly object L = new object();
        public static string FilePath { get { return Path.Combine(Settings.Dir, "log.txt"); } }

        public static void Write(string msg, Exception ex = null)
        {
            try
            {
                lock (L)
                {
                    Directory.CreateDirectory(Settings.Dir);
                    string f = FilePath;
                    if (File.Exists(f) && new FileInfo(f).Length > 300000)
                    {
                        string o = f + ".old"; if (File.Exists(o)) File.Delete(o); File.Move(f, o);
                    }
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [v" + Updater.CurrentText + "] " + msg +
                        (ex != null ? " :: " + ex.GetType().Name + ": " + ex.Message : "") + "\r\n");
                }
            }
            catch { }
            if (ex != null) Activity.Error(msg, ex);
        }
    }
}
