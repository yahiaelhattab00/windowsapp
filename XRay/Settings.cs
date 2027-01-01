using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace ElhattabXRay
{
    public class Settings
    {
        // where X-rays and patients are kept (back this folder up)
        public string DataDir { get; set; }
        public string DataDirMovedFrom { get; set; }     // the folder the data was moved from (older records may still name it)

        // KP Dental's data folder (the one with sqlite\ypb.db and patients\). When set, patients and X-rays are KP's own.
        public string KpDataDir { get; set; }
        public bool KpMirrorTeeth { get; set; }          // if KP's tooth chart turns out to run the other way
        public bool KpRecoveryAsked { get; set; }
        public int FaintFix { get; set; }                // X-rays saved faint by versions before 2.53.0: tries so far, 100 = done

        // the sensor, driven directly through KP's driver files (KP Dental doesn't need to be open)
        public bool DirectSensor { get; set; }
        public string KpClientDir { get; set; }
        public string SensorWorkDir { get; set; }        // "" = find it
        public bool SensorInvert { get; set; }
        public bool SensorChoiceReset272 { get; set; }   // 2.72: a "give it to KP" that older versions saved by themselves is cleared once
        public bool SensorToKp { get; set; }             // "Give the sensor back to KP Dental": the sensor service leaves it alone until "Use the sensor here"

        // KP Dental (keeps driving the sensor in the background)
        public string KpFolder { get; set; }              // watched for new X-ray files (sub-folders included)
        public string KpProcess { get; set; }
        public string KpExe { get; set; }
        public string KpServerExe { get; set; }
        public string KpServerProcess { get; set; }
        public bool StartKpIfClosed { get; set; }
        public string SensorButtonId { get; set; }       // KP Dental's sensor Open/Close button
        public string SensorOpenName { get; set; }       // shown when the sensor is closed ("Open")
        public string SensorClosedName { get; set; }     // shown when the sensor is ready ("Close")

        // capture
        public bool AutoFile { get; set; }               // file new X-rays into the open patient automatically
        public bool ShowNewBig { get; set; }             // open each new X-ray in the viewer
        public bool BringToFront { get; set; }           // come to the front when an X-ray arrives
        public bool CaptureSmall { get; set; }           // 2.75: the capture window as the old small strip instead of the big loading screen
        public bool CaptureProgress { get; set; }        // small window that shows each X-ray from the sensor until it is in the patient's file
        public bool AutoRotate { get; set; }             // turn new X-rays by where the tooth is

        // orientation (degrees clockwise, applied to new X-rays by where the tooth is)
        public int RotateUpper { get; set; }
        public int RotateLower { get; set; }
        public int RotateBitewing { get; set; }
        public bool MirrorLeft { get; set; }             // flip X-rays of the patient's left side

        // look
        public int DefaultStyle { get; set; }            // 0 Soft, 1 Natural, 2 Crisp, 3 Original (the file as it is), 4 KP
        public bool DarkTheme { get; set; }
        public bool HideTakenStamp { get; set; }         // 2.84: date and time taken shows at the top left of the viewer unless switched off
        public string TakenBy { get; set; }              // 2.89: who X-rays taken by this app on this PC are recorded as ("" = automatic)
        public string KpUserHere { get; set; }           // 2.89: the KP Dental login last seen taking an X-ray on this PC (learned, used when TakenBy is "")
        public static int DefaultStyleNow = KpStyle;
        public const int OriginalStyle = 3;           // the file's own pixels, no processing
        public const int KpStyle = 4;                 // KP Dental's own look (its copy, or Natural, which is matched to KP)

        // measuring
        public double MmPerPixel { get; set; }           // 0 = not calibrated

        public string LastVersion { get; set; }

        // settings page (like Victor Ray's)
        public bool SuggestCode { get; set; }
        public int Sharpen { get; set; }                 // 0–5 extra sharpening on top of the style
        public int LowDoseMode { get; set; }             // low-dose clean-up: 0 Auto (grainier than the aim), 1 every X-ray, 2 never (2.91)
        public int LowDoseStrength { get; set; }         // 0 Light, 1 Normal, 2 Strong
        public double LowDoseTarget { get; set; }        // exposure reading (CNR) that is "enough quality"; 0 = not set, use this PC's usual
        public bool SeveralByDefault { get; set; }
        public bool Sounds { get; set; }
        public bool ShowHints { get; set; }              // names under the icon buttons (3.3)
        public bool ThumbsAlwaysShown { get; set; }      // false: the viewer's thumbnails slide in when the mouse is near the right edge
        public int SensorLife { get; set; }
        public int SensorShots { get; set; }
        public string NameParts { get; set; }            // exported file names: code,name,date,time,teeth
        public string ClinicName { get; set; }
        public string Dentist { get; set; }
        public string ClinicAddress { get; set; }
        public string Logo { get; set; }
        // offline AI assistant
        public bool AssistantOn { get; set; }             // Hataba (حطبة), the AI assistant
        public Dictionary<string, string> HatabaSpots { get; set; }   // where Hataba stands in each window ("x,y" from the corner)
        public bool AssistantTune { get; set; }          // picks the clean-up strength (and the style the doctor likes) per X-ray
        public bool AssistantOrient { get; set; }        // suggests upper/lower, right/left
        public bool AssistantEndo { get; set; }          // root filling length
        public bool AssistantLesion { get; set; }
        public bool AssistantVoids { get; set; }          // gaps inside root fillings
        public bool AssistantOverhang { get; set; }       // restoration overhangs
        public bool AssistantModel { get; set; }          // his trained eye (findings model from Hataba_Study on Colab)
        public int HatabaSkin { get; set; }
        public bool HatabaWipe { get; set; }              // he wipes the screen clean now and then, or when asked (this PC)
        public bool HatabaFire { get; set; }              // flames on the window when you keep clicking him (this PC)
        public int HatabaSoundLevel { get; set; }        // Hataba's sounds: 0 normal, 1 soft, 2 off (this PC only)
        public bool HatabaTalks { get; set; }             // false (2.76+): he stays quiet unless called or something needs the doctor
        public bool HatabaAutoNap { get; set; }           // he naps (Do Not Disturb) while an X-ray is being taken, until it's closed
        public Dictionary<string, int> HatabaVotes { get; set; }   // 👍 (+1) / 👎 (-1) per kind of note he shows
        public int HatabaQuizAsked { get; set; }          // quiz X-rays where Hataba had a guess (this PC)
        public int HatabaQuizMatched { get; set; }        // … and agreed with the doctor
        public string HatabaQuizDay { get; set; }         // the last day he offered a quiz
        public bool OnlineOn { get; set; }                // Hataba's online brain (Claude), off by default
        public string OnlineKey { get; set; }             // the doctor's Anthropic API key, encrypted for this Windows user
        public int OnlineModel { get; set; }              // 0 Sonnet, 1 Opus, 2 Haiku
        public int OnlineProvider { get; set; }           // 0 Claude, 1 Gemini, 2 Groq (the others are backups)
        public string GeminiKey { get; set; }
        public string GroqKey { get; set; }
        public long KeysUpdated { get; set; }             // when the online-brain keys/choices last changed (for sharing with the other PCs)
        public bool ShareKeys { get; set; }
        public long SharedStamp { get; set; }              // when a shared choice (Hataba, passcode) last changed on any PC
        public string SettingsLock { get; set; }          // hash of the Settings passcode ("" = the doctor's first one)
        public bool SettingsUnlocked { get; set; }        // true = Settings open without a passcode
        public string ColabDir { get; set; }              // the Hataba folder in Google Drive (dataset out, trained brain back)
        public bool HatabaCpuOnly { get; set; }           // false = Hataba's brain uses the graphics card when it can (this PC)
        public bool HatabaFixesXrays { get; set; }        // Hataba fixes turned, upside-down and mirrored X-rays (shared)
        public bool HatabaAsksFirst { get; set; }         // Hataba suggests the turn and waits for right / wrong (shared)
        public int HatabaFixUndos { get; set; }
        public int HatabaTurnsRight { get; set; }          // his suggested turns the doctor called right (this PC)
        public int HatabaBestZap { get; set; }              // best score in the Cavity bugs game (this PC)
        public int HatabaBestRun { get; set; }              // best score in Super Hataba (this PC)
        public int HatabaRpsYou { get; set; }               // Brush · Floss · Bug matches won by the doctor
        public int HatabaRpsHim { get; set; }               // … and by Hataba
        public int HatabaTurnsWrong { get; set; }           // how many of his fixes the doctor undid (this PC)
        public bool TrainAtNight { get; set; }            // this PC trains Hataba's brain between 1 and 6 AM
        public string LastTrain { get; set; }
        public int LastTrainLabels { get; set; }
        public bool OnlineLocate { get; set; }            // ask the online brain where each unlabelled X-ray is               // share them with the clinic's other PCs
        public string HatabaOutfit { get; set; }          // auto, none, or one piece of clothing
        public double WeatherLat { get; set; }
        public double WeatherLon { get; set; }           // for Hataba's weather clothes (0 = Damietta)               // Hataba's look (Classic, Golden, Game Boy…)        // dark areas at root tips
        public bool AssistantOverlay { get; set; }       // draw its findings on the X-ray
        public int SortTuning { get; set; }              // version the patient order was last reset for
        public int ImageTuning { get; set; }             // version of the image look the default style was last set for
        public int LightMode { get; set; }               // light mode for slower PCs: 0 Auto (on by itself on a slow PC), 1 On, 2 Off (this PC)
        public int ZoomSpeed { get; set; }               // X-ray zoom per wheel notch: 0 Gentle (default), 1 Normal, 2 Fast (the old feel)
        public bool ActivityOff { get; set; }            // 2.95 activity log off on this PC (Activity.cs)
        public int PhoneCopies { get; set; }             // 2.77 online copies for the clinic app: 0 Last 12 months, 1 Last 3 months, 2 All (default since 3.2.2), 3 Off
        public int PhoneTuning { get; set; }             // 3.2.2: the range was set to All once
        public int UiZoom { get; set; }                  // UI size in percent: 90, 100 (0 = 100), 110, 120
        public int Palette { get; set; }                 // 0 Elhattab, 1 Indigo, 2 Clinic blue
        public int ThemeMode { get; set; }               // 0 light, 1 dark, 2 follow Windows (-1 = not set yet)
        public bool Clock24 { get; set; }
        public bool CaseAutoStart { get; set; }          // the case timer starts with the first X-ray
        // patient screen on the dental unit's monitor
        public bool ScreenOn { get; set; }
        public int ScreenMonitor { get; set; }           // -1 = the screen that isn't the main one
        public string ScreenWelcome { get; set; }
        public string ScreenLines { get; set; }
        public bool ScreenShowXrays { get; set; }
        public bool ScreenShowName { get; set; }
        public int ScreenXrayMinutes { get; set; }
        public System.Collections.Generic.List<string> Pinned { get; set; }
        public System.Collections.Generic.List<FilterPreset> Presets { get; set; }   // looks he saved by name in the viewer (shared with the other PCs)   // patient ids shown first on the patients page
        // cloud copy of the X-rays (on the one PC where it's turned on: the clinic server)
        public bool CopyOn { get; set; }
        public int CopyKind { get; set; }                 // 0 a folder the cloud keeps (Google Drive for desktop, OneDrive), 1 Cloudflare R2
        public string CopyDir { get; set; }
        public string R2Account { get; set; }
        public string R2Bucket { get; set; }
        public string R2KeyId { get; set; }
        public string R2Secret { get; set; }              // encrypted on this PC
        public string CopyLast { get; set; }
        public string CopyNote { get; set; }
        // patients kept in step with the clinic app (on the one PC that's linked with a code from the clinic app)
        public string ClinicToken { get; set; }           // encrypted on this PC
        public string ClinicLast { get; set; }
        public string ClinicNote { get; set; }
        public bool ClinicPage { get; set; }              // the clinic app as a page of this window (ClinicWeb.cs); off until switched on in Settings
        public int PrintPerPage { get; set; }             // X-rays on each printed page: 1 to 6 (0 = 1)
        public bool PrintLandscape { get; set; }
        public bool PrintNoHeading { get; set; }          // leave out the clinic name, address and logo
        // patients page (this PC)
        public int PatientView { get; set; }              // 0 cards, 1 list
        public string AutoclaveDir { get; set; }          // the folder with the autoclave's records read last (Autoclave.cs)
        public string PatientSort { get; set; }           // "recent" (null), "az", "code", "count"
        public bool HideEmptyPatients { get; set; }       // hide patients with no X-rays (not while searching, not pinned or added today)
        public int PatientSeenDays { get; set; }          // only patients with an X-ray in the last N days (0 = any time)
        public bool PatientPinnedOnly { get; set; }
        public System.Collections.Generic.List<string> RecentOpened { get; set; }   // patients opened lately on this PC, newest first: "id|yyyy-MM-ddTHH:mm:ss"
        public string LessonsDone { get; set; }           // ids of the short lessons in Help the doctor finished, comma separated
        public string BackupDir { get; set; }             // USB backup: the drive or folder it goes to ("" = off)
        public int BackupEvery { get; set; }              // days between USB backups: 0 off, 1 daily, 7 weekly
        public string BackupLast { get; set; }
        public string BackupNote { get; set; }
        // up to two more backup places (same layout as the USB one): 2 the clinic network, 3 Google Drive
        public string BackupDir2 { get; set; }
        public string BackupLast2 { get; set; }
        public string BackupNote2 { get; set; }
        public string BackupDir3 { get; set; }
        public string BackupLast3 { get; set; }
        public string BackupNote3 { get; set; }
        // weekly check that each backup opens (every X-ray file there, a sample decoded)
        public string BackupCheckLast { get; set; }
        public string BackupCheckNote { get; set; }
        public bool BackupCheckBad { get; set; }
        public bool ICloudGetOff { get; set; }          // don't bring the clinic's X-rays down from iCloud on this PC
        public string ICloudSeen { get; set; }          // the newest clinic X-ray when the Clinic list was last opened here
        public static string DefaultDentist = "Dr. Yahia Mohammed Elhattab";

        [ScriptIgnore] public string DoctorName { get { return string.IsNullOrWhiteSpace(Dentist) ? DefaultDentist : Dentist.Trim(); } }
        public bool IsPinned(string id) { return Pinned != null && id != null && Pinned.Contains(id); }
        public void Pin(string id, bool on)
        {
            if (Pinned == null) Pinned = new System.Collections.Generic.List<string>();
            Pinned.Remove(id); if (on) Pinned.Insert(0, id);
            Save();
        }

        /// <summary>Patients opened lately on this PC, newest first, with when (kept to the last 12).</summary>
        public System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, DateTime>> Recent()
        {
            var list = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, DateTime>>();
            if (RecentOpened == null) return list;
            foreach (var e in RecentOpened)
            {
                if (string.IsNullOrEmpty(e)) continue;
                int bar = e.IndexOf('|');
                string id = bar < 0 ? e : e.Substring(0, bar);
                DateTime when;
                if (bar < 0 || !DateTime.TryParseExact(e.Substring(bar + 1), "yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out when)) when = DateTime.MinValue;
                if (id != "" && !list.Exists(x => x.Key == id)) list.Add(new System.Collections.Generic.KeyValuePair<string, DateTime>(id, when));
            }
            return list;
        }
        /// <summary>A patient was just opened: to the front of the recent list (saved a moment later).</summary>
        public void NoteOpened(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (RecentOpened == null) RecentOpened = new System.Collections.Generic.List<string>();
            RecentOpened.RemoveAll(e => e == id || (e != null && e.StartsWith(id + "|", StringComparison.Ordinal)));
            RecentOpened.Insert(0, id + "|" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
            if (RecentOpened.Count > 12) RecentOpened.RemoveRange(12, RecentOpened.Count - 12);
        }
        /// <summary>Takes one patient off the recent list, or all of them (id null).</summary>
        public void ForgetOpened(string id)
        {
            if (RecentOpened == null) return;
            if (id == null) RecentOpened.Clear();
            else RecentOpened.RemoveAll(e => e == id || (e != null && e.StartsWith(id + "|", StringComparison.Ordinal)));
            Save();
        }

        public static Settings Current;
        public static bool Clock24Now;
        public static string TimeFormat { get { return Clock24Now ? "HH:mm" : "h:mm tt"; } }

        /// <summary>Dark colours? (Follows Windows when the theme is System.)</summary>
        public bool IsDark()
        {
            if (ThemeMode == 1) return true;
            if (ThemeMode == 2)
            {
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    { var v = k != null ? k.GetValue("AppsUseLightTheme") : null; return v is int && (int)v == 0; }
                }
                catch { return false; }
            }
            return false;
        }

        /// <summary>A file name for an exported X-ray, from the parts chosen in Settings.</summary>
        public static string FileName(Settings s, string code, string name, DateTime when, string teeth)
        {
            var parts = new System.Collections.Generic.List<string>();
            foreach (var p in (s.NameParts ?? "").Split(','))
            {
                switch (p.Trim().ToLowerInvariant())
                {
                    case "code": if (!string.IsNullOrEmpty(code)) parts.Add(code); break;
                    case "name": if (!string.IsNullOrEmpty(name)) parts.Add(name); break;
                    case "date": if (when != DateTime.MinValue) parts.Add(when.ToString("yyyy-MM-dd")); break;
                    case "time": if (when != DateTime.MinValue) parts.Add(when.ToString("HH.mm.ss")); break;
                    case "teeth": if (!string.IsNullOrEmpty(teeth)) parts.Add(teeth.Trim()); break;
                }
            }
            string n = parts.Count > 0 ? string.Join(" - ", parts) : "X-ray " + when.ToString("yyyy-MM-dd HH.mm");
            foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return n;
        }

        public static System.Drawing.Image LoadLogo(Settings s)
        {
            try
            {
                if (string.IsNullOrEmpty(s.Logo) || !File.Exists(s.Logo)) return null;
                using (var fs = new FileStream(s.Logo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var i = System.Drawing.Image.FromStream(fs)) return new System.Drawing.Bitmap(i);
            }
            catch { return null; }
        }

        System.Windows.Forms.Timer saveTimer;
        /// <summary>Save a second after typing stops.</summary>
        public void SaveSoon()
        {
            if (saveTimer == null) { saveTimer = new System.Windows.Forms.Timer { Interval = 800 }; saveTimer.Tick += (a, b) => { saveTimer.Stop(); Save(); }; }
            saveTimer.Stop(); saveTimer.Start();
        }

        public Settings()
        {
            DataDir = @"C:\Elhattab X-Ray Data";
            KpDataDir = "";
            DirectSensor = true; KpClientDir = @"C:\KP Dental\KP Dental-Client"; SensorWorkDir = ""; SensorInvert = true;
            KpFolder = @"C:\KP Dental";
            KpProcess = "KP Dental";
            KpExe = @"C:\KP Dental\KP Dental-Client\KP Dental.exe";
            KpServerExe = @"C:\KP Dental\KP Dental-Server\kp-dental-server.exe";
            KpServerProcess = "kp-dental-server";
            StartKpIfClosed = true;
            SensorButtonId = "MainInterface.widget_maininterface_interface.PatientInterface.PatientInterfaceAcquisition.widget_9.pushButton_collection_2";
            SensorOpenName = "Open"; SensorClosedName = "Close";
            AutoFile = true; ShowNewBig = true; BringToFront = true; CaptureProgress = true; AutoRotate = true; HatabaFixesXrays = true; HatabaAsksFirst = true; HatabaFire = true; HatabaWipe = true; HatabaAutoNap = true;
            RotateUpper = 0; RotateLower = 0; RotateBitewing = 0; MirrorLeft = false;
            MmPerPixel = 0;
            DefaultStyle = KpStyle; ImageTuning = 0; DarkTheme = false;
            HatabaOutfit = "auto"; ShareKeys = true; OnlineLocate = true; AssistantOn = true; AssistantVoids = true; AssistantOverhang = true; AssistantTune = true; AssistantOrient = true; AssistantEndo = true; AssistantLesion = true; AssistantModel = true; AssistantOverlay = true;
            LastVersion = "";
            SuggestCode = true; Sharpen = 0; LowDoseMode = 0; LowDoseStrength = 1; LowDoseTarget = 0; SeveralByDefault = false; Sounds = true; ShowHints = true; SensorLife = 50000; SensorShots = 0;
            NameParts = "name,date,time,teeth"; ClinicName = ""; Dentist = ""; ClinicAddress = ""; Logo = ""; ThemeMode = -1; Clock24 = false; CaseAutoStart = true;
            ScreenOn = false; ScreenMonitor = -1; ScreenWelcome = "Welcome to Elhattab Dental Clinic";
            ScreenLines = "BDS – Mansoura Manchester Dental Programme (MMDP)\r\nRestorative dentistry  ·  Endodontics\r\nFixed prosthodontics  ·  Implants";
            ScreenShowXrays = true; ScreenShowName = true; ScreenXrayMinutes = 3;
            Pinned = new System.Collections.Generic.List<string>();
        }

        static string dir;
        /// <summary>Settings, updates, capture and Hataba's files: C:\ProgramData\ElhattabXRay, or where "Move the program" put them.</summary>
        public static string Dir
        {
            get
            {
                if (dir != null) return dir;
                string moved = Install.Pointer("HomeDir");
                return dir = !string.IsNullOrEmpty(moved) && Directory.Exists(moved) ? moved
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ElhattabXRay");
            }
        }
        static string FilePath { get { return Path.Combine(Dir, "settings.json"); } }

        public static Settings Load()
        {
            // settings.json, else the copy being written, else the last good copy: a damaged file never sends the app back to
            // its default folders (which would make the library look empty and file new X-rays in a fresh one)
            bool damaged = false;
            foreach (var file in new[] { FilePath, FilePath + ".tmp", FilePath + ".bak" })
            try
            {
                if (File.Exists(file))
                {
                    var s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(file));
                    if (s == null && file == FilePath) damaged = true;
                    if (s != null) { if (file != FilePath) Log.Write("settings.json couldn't be read: using " + Path.GetFileName(file));
                        if (damaged) Store.KeepDamaged(FilePath); if (s.Pinned == null) s.Pinned = new System.Collections.Generic.List<string>(); if (s.ThemeMode < 0) s.ThemeMode = s.DarkTheme ? 1 : 0;
                        if (s.ImageTuning < 214) { s.DefaultStyle = 1; s.ImageTuning = 214; }   // 2.14: the new Natural is the tuned look
                        if (s.ImageTuning < 244) { s.DefaultStyle = OriginalStyle; s.ImageTuning = 244; }   // 2.44: X-rays open exactly as their file, like Windows Photos
                        if (s.ImageTuning < 2452) { s.DefaultStyle = KpStyle; s.ImageTuning = 2452; }   // 2.45.2: X-rays open with KP Dental's look
                        if (s.ImageTuning < 2770) { s.DefaultStyle = OriginalStyle; s.ImageTuning = 2770; }   // 2.77.0: X-rays open exactly as the file does in Windows
                        if (s.ImageTuning < 2800) { s.DefaultStyle = 1; s.ImageTuning = 2800; }   // 2.80.0: X-rays open with the new Natural, matched to Victor Ray
                        if (s.ImageTuning < 2830) { s.DefaultStyle = KpStyle; s.ImageTuning = 2830; }   // 2.83.0: X-rays open in HD (KP Dental's own HD view)
                        if (s.SortTuning < 2820) { s.PatientSort = null; s.SortTuning = 2820; }        // 2.82.0: patients sorted by last X-ray by default
                        if (s.PhoneTuning < 3220) { if (s.PhoneCopies != 3) s.PhoneCopies = 2; s.PhoneTuning = 3220; }   // 3.2.2: the doctor chose all patients' X-rays
                        s.sharedSig = s.SharedSig();
                        return s; }
                }
            }
            catch (Exception ex) { Log.Write("Settings could not be read (" + Path.GetFileName(file) + ")", ex); if (file == FilePath) damaged = true; }
            if (damaged) Store.KeepDamaged(FilePath);
            return new Settings { ThemeMode = 0, ImageTuning = 2830, DefaultStyle = KpStyle, SortTuning = 2820, PhoneCopies = 2, PhoneTuning = 3220 };
        }

        // Hataba's choices and the passcode are the same on every PC (shared through the KP folder)
        static readonly string[] SharedNames = { "AssistantOn", "AssistantTune", "AssistantOrient", "AssistantEndo", "AssistantLesion", "AssistantVoids", "AssistantOverhang", "AssistantModel", "AssistantOverlay",
            "HatabaSkin", "HatabaOutfit", "HatabaSpots", "OnlineLocate", "HatabaFixesXrays", "HatabaAsksFirst", "SettingsLock", "SettingsUnlocked", "Presets" };
        string sharedSig;
        Dictionary<string, object> SharedValues()
        {
            var d = new Dictionary<string, object>();
            foreach (var n in SharedNames) { var p = GetType().GetProperty(n); if (p != null) d[n] = p.GetValue(this, null); }
            return d;
        }
        string SharedSig() { return new JavaScriptSerializer().Serialize(SharedValues()); }
        class SharedFile { public long Stamp; public Dictionary<string, object> Values; }
        public static event Action SharedChanged;

        /// <summary>Takes the other PCs' newer Hataba choices / passcode, or shares this PC's newer ones.</summary>
        public static void SyncShared(string hatabaDir)
        {
            var s = Current; if (s == null) return;
            var js = new JavaScriptSerializer();
            var path = Path.Combine(hatabaDir, "settings-shared.json");
            SharedFile f = null;
            try { if (File.Exists(path)) f = js.Deserialize<SharedFile>(File.ReadAllText(path)); } catch { }
            if (f != null && f.Values != null && f.Stamp > s.SharedStamp)
            {
                foreach (var kv in f.Values)
                {
                    var p = s.GetType().GetProperty(kv.Key);
                    if (p == null || Array.IndexOf(SharedNames, kv.Key) < 0) continue;
                    try { p.SetValue(s, kv.Value == null ? null : js.ConvertToType(kv.Value, p.PropertyType), null); } catch { }
                }
                s.SharedStamp = f.Stamp; s.sharedSig = s.SharedSig(); s.Save();
                var h = SharedChanged; if (h != null) h();
            }
            else if (f == null || s.SharedStamp > f.Stamp)
                Store.WriteAtomic(path, js.Serialize(new SharedFile { Stamp = s.SharedStamp, Values = s.SharedValues() }));
        }

        public void Save()
        {
            try
            {
                var sig = SharedSig();
                if (sharedSig != null && sig != sharedSig) SharedStamp = DateTime.UtcNow.Ticks;
                sharedSig = sig;
                Directory.CreateDirectory(Dir);
                Store.WriteAtomic(FilePath, new JavaScriptSerializer().Serialize(this), true);
            }
            catch (Exception ex) { Log.Write("Settings could not be saved", ex); }
        }

        public static int Norm(int deg) { deg %= 360; if (deg < 0) deg += 360; return deg / 90 * 90; }
    }

    /// <summary>Log in C:\ProgramData\ElhattabXRay\log.txt (kept small).</summary>
    public static class Log
    {
        static readonly object L = new object();
        public static string FilePath { get { return Path.Combine(Settings.Dir, "log.txt"); } }

        /// <summary>Where it went wrong: the first lines of the stack, so a crash on a clinic PC can be traced from the log alone.</summary>
        static string Where(Exception ex)
        {
            try
            {
                var e = ex; while (e.InnerException != null) e = e.InnerException;
                string st = e.StackTrace ?? ""; if (st == "") return "";
                var lines = st.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                return (e != ex ? " (inner " + e.GetType().Name + ": " + e.Message + ")" : "") + " @ " + string.Join(" | ", lines, 0, Math.Min(4, lines.Length)).Replace("   at ", "");
            }
            catch { return ""; }
        }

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
                        (ex != null ? " :: " + ex.GetType().Name + ": " + ex.Message + Where(ex) : "") + "\r\n");
                }
            }
            catch { }
            if (ex != null) Activity.Error(msg, ex);         // 2.95: every logged error is counted in the activity log
        }
    }
    /// <summary>A look saved under a name in the viewer (Presets ▾), usable on any X-ray.</summary>
    public class FilterPreset
    {
        public string Name { get; set; }
        public int Brightness { get; set; }
        public int Contrast { get; set; }
        public int Gamma { get; set; }
        public bool Invert { get; set; }
        public int Sharpen { get; set; }
        public int Style { get; set; }
        public int Filter { get; set; }

        public static FilterPreset From(XImage x, string name)
        {
            return new FilterPreset { Name = name, Brightness = x.Brightness, Contrast = x.Contrast, Gamma = x.Gamma == 0 ? 100 : x.Gamma, Invert = x.Invert, Sharpen = x.Sharpen, Style = x.Style, Filter = x.Filter };
        }

        public void ApplyTo(XImage x)
        {
            x.Brightness = Brightness; x.Contrast = Contrast; x.Gamma = Gamma == 0 ? 100 : Gamma; x.Invert = Invert;
            x.Sharpen = Math.Max(0, Math.Min(3, Sharpen)); x.Style = Style; x.Filter = Filter;
        }
    }
}
