using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>Male / female for each patient. KP Dental saves "male" for everyone unless changed,
    /// so a confirmed choice (made here) wins, then KP's "female", then a guess from the first name.</summary>
    public static class Genders
    {
        static Dictionary<string, string> confirmed;
        static string FilePath { get { return Path.Combine(Settings.Dir, "genders.json"); } }

        static Dictionary<string, string> Map
        {
            get
            {
                if (confirmed != null) return confirmed;
                try { if (File.Exists(FilePath)) confirmed = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)); }
                catch (Exception ex) { Log.Write("Could not read genders", ex); }
                return confirmed ?? (confirmed = new Dictionary<string, string>());
            }
        }

        public static void Confirm(string patientId, string gender)
        {
            if (string.IsNullOrEmpty(patientId)) return;
            if (gender != "Male" && gender != "Female") Map.Remove(patientId); else Map[patientId] = gender;
            try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(Map)); }
            catch (Exception ex) { Log.Write("Could not save genders", ex); }
        }

        public static bool IsConfirmed(Patient p) { return p != null && Map.ContainsKey(p.Id ?? ""); }

        /// <summary>"Male", "Female" or "" (not known).</summary>
        public static string Of(Patient p)
        {
            if (p == null) return "";
            if (string.IsNullOrEmpty(p.Id)) return p.Gender == "Male" || p.Gender == "Female" ? p.Gender : Guess(p.Name);   // live preview while typing
            string c; if (Map.TryGetValue(p.Id ?? "", out c)) return c;
            if (p.Gender == "Female") return "Female";
            string g = Guess(p.Name);
            if (g != "") return g;
            return p.Gender == "Male" && !Store.Lib.IsKp ? "Male" : "";
        }

        static readonly HashSet<string> female = new HashSet<string>(Words(
            "فاطمه مريم نور نورا نوره نورهان نوران هدي مني منه منة ملك هنا هناء هند هبه ايمان اسماء اسراء ايه اية ياسمين ياسمينا ساره سلمي سلوي سعاد سعيده سميره سهام شهد شيماء صفاء عبير علا عايشه عائشه عايده عزه عزيزه فريده فرح فيفي ليلي لينا لين مها مي ميار ميرنا ناديه ناهد نجلاء نجوي نسمه نسرين نعمه نهي نيره هاجر هاله هويدا وفاء ولاء وداد يارا يسرا يمني رحمه رشا رانيا رنا رضوي رقيه روان ريم زينب زهراء جني جنا جميله حنان حنين حبيبه حسناء خديجه دعاء دنيا دينا ديما رباب رحاب بسمه بسمله بثينه تقي تسنيم ثناء جيهان حياه الاء امل امنيه انجي ايناس اعتدال غاده غدير فتحيه فوزيه كريمه لبني لمياء ماجده مروه منار منال مايسه نجاه نرمين نشوي هنادي هيام هيا روضه رواء صافيناز سماح سمر سميه شروق شيرين صباح ضحي عبله عفاف علياء فاديه لوجين ليان مديحه مرفت ميرفت نيفين نيرمين نهال هايدي زينه سندس ساندي سالي جودي جنات تالا تولين حلا بيسان ريتاج ريهام رهف رزان رحيق شذي شمس فجر ليال لارا نسمة هدير بسنت سوزان نانسي ناريمان ميرال ملاك اميره امال ابتسام انتصار احلام اسيل افنان الهام ايات بشري تهاني تغريد جمانه حسنيه حميده حوريه خلود دلال ذكري رجاء رويدا زكيه سحر سلمي سناء سوسن شاديه شاهندا شيري عزيزه عفاف عليه غاليه فايزه فاتن فدوي قمر كوثر لبنه لطيفه ماريا مديحه منيره مني نبيله نجلاء نعمات نوال هانم وجيده وسيله يسريه",
            "mona hoda sara sarah nour noura nora mariam maryam mariem fatma fatema aya eman iman asmaa esraa yasmin yasmine salma shahd shaimaa doaa donia dina reem rana rania nada nadia nermin nesma nesrine heba hend hana hanaa jana jannah malak menna mai mayar mirna randa radwa roqaia rawan rehab samar samah sally sondos tasneem toqa yara yousra zeinab zainab amira amal alaa layla laila lina marwa manar mona mai nehal noha omnia rahma rasha sherine soha walaa wafaa"));
        static readonly HashSet<string> male = new HashSet<string>(Words(
            "محمد احمد محمود مصطفي علي عمر خالد ابراهيم يوسف كريم زياد سيف طارق اسلام اشرف ايمن ايهاب حسام شريف فارس فهد هادي وجدي ضياء علاء بهاء سعيد سيد مسعد طه حمزه اسامه عبيده طلحه معاويه عطيه حذيفه عكرمه عبدالله عبدالرحمن عبد حسن حسين ياسر ياسين يحيي يحي مازن مالك مروان معاذ نادر هشام وليد عادل عاطف عصام عماد فتحي مجدي ممدوح منصور نبيل نصر هاني وائل رامي رضا سامح سامي شادي صلاح عاصم عزت عمرو ماجد مدحت مراد مؤمن مومن ناصر نصار جمال جلال حاتم حازم حمدي خليل رفعت رمضان سمير شعبان صابر صبري عبده عزيز فؤاد فوزي لطفي مختار مصطفى موسي هيثم ادهم انس بلال تامر ثروت جابر حامد زكريا سليمان شوقي عثمان عوض فريد كمال مهدي نور الدين",
            "mohamed mohammed ahmed mahmoud mostafa mustafa ali omar khaled ibrahim youssef yousef karim kareem ziad seif tarek islam ashraf ayman ehab hossam sherif fares hady hadi alaa said sayed taha hamza osama abdallah abdelrahman hassan hussein yasser yassin yehia yahia mazen malek marwan moaz nader hesham walid adel essam emad magdy nabil hany wael ramy reda sameh samy shady salah amr maged medhat mourad moamen nasser gamal hatem hazem hamdy khalil ramadan samir adham anas belal tamer kamal"));

        static IEnumerable<string> Words(params string[] lists) { return lists.SelectMany(l => l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)).Select(Store.Norm); }

        /// <summary>Guess from the first name; "" when not sure.</summary>
        public static string Guess(string name)
        {
            string n = Store.Norm(name ?? "").Trim();
            if (n == "") return "";
            var parts = n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string first = parts[0];
            if (first.StartsWith("عبد") || first == "ابو") return "Male";
            if (female.Contains(first)) return "Female";
            if (male.Contains(first)) return "Male";
            // Arabic names ending in taa marbuta (normalised to ه) are mostly female
            if (first.Length >= 3 && first.EndsWith("ه") && first[0] >= '؀' && first[0] <= 'ۿ') return "Female";
            return "";
        }
    }

    /// <summary>The picture chosen by hand for a patient ("m0".."m5", "f0".."f5"), kept on this PC in avatars.json. None = picked by itself.</summary>
    public static class AvatarChoice
    {
        static Dictionary<string, string> map;
        static string FilePath { get { return Path.Combine(Settings.Dir, "avatars.json"); } }
        static Dictionary<string, string> Map
        {
            get
            {
                if (map != null) return map;
                try { if (File.Exists(FilePath)) map = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)); }
                catch (Exception ex) { Log.Write("Could not read the chosen pictures", ex); }
                return map ?? (map = new Dictionary<string, string>());
            }
        }
        public static bool Valid(string v) { return v != null && v.Length == 2 && (v[0] == 'm' || v[0] == 'f') && v[1] >= '0' && v[1] <= '5'; }
        public static string Of(string id) { string v; return !string.IsNullOrEmpty(id) && Map.TryGetValue(id, out v) && Valid(v) ? v : ""; }
        public static void Set(string id, string v)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (Valid(v)) Map[id] = v; else Map.Remove(id);
            try { Directory.CreateDirectory(Settings.Dir); Store.WriteAtomic(FilePath, new JavaScriptSerializer().Serialize(Map)); }
            catch (Exception ex) { Log.Write("Could not save the chosen picture", ex); }
        }
    }

    /// <summary>Illustrated profile picture: men and women (hijab) with different faces, hair and colours, children and older
    /// patients by their age; initials when man or woman is not known. The same patient always gets the same face.</summary>
    public static class Avatar
    {
        public static void Draw(Graphics g, RectangleF r, Patient p, bool onDark = false)
        {
            string gender = Genders.Of(p);
            if (p != null && AvatarChoice.Of(p.Id) != "") gender = AvatarChoice.Of(p.Id)[0] == 'f' ? "Female" : "Male";     // the picture chosen for this patient
            var oldSm = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            Color baseC = gender == "Female" ? Theme.Female : gender == "Male" ? Theme.Male : Theme.Mix(Theme.Brand, Theme.Gold, 0.35);
            using (var clip = new GraphicsPath())
            {
                clip.AddEllipse(r);
                var oldClip = g.Clip; g.SetClip(clip, CombineMode.Intersect);
                using (var bg = new LinearGradientBrush(r, Theme.Mix(baseC, Color.White, 0.78), Theme.Mix(baseC, Color.White, 0.55), 90f)) g.FillEllipse(bg, r);
                if (gender == "")
                {
                    string ini = Initials(p != null ? p.Name : "");
                    float fs = Math.Max(7f, r.Height * 0.34f);
                    using (var f = new Font("Segoe UI Semibold", fs, GraphicsUnit.Pixel))
                    using (var b = new SolidBrush(Theme.Mix(baseC, Color.Black, 0.35)))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(ini, f, b, r, sf);
                }
                else
                {
                    Look look = LookOf(p, gender);
                    var st = g.Save();
                    g.TranslateTransform(r.X, r.Y); g.ScaleTransform(r.Width / 100f, r.Height / 100f);
                    Face(g, look.Sex == "f", look.N, AgeBand(p));
                    g.Restore(st);
                }
                g.Clip = oldClip;
            }
            using (var pen = new Pen(onDark ? Color.FromArgb(80, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0), 1f)) g.DrawEllipse(pen, r);
            g.SmoothingMode = oldSm;
        }

        // ------------------------------------------------------------------ the faces, drawn in a 100 x 100 box
        const string
            P_shirt = "M8 104 C8 82 28 74 50 74 C72 74 92 82 92 104 Z",
            P_neck = "M42 56 L58 56 L58 73 C58 81 42 81 42 73 Z",
            P_vneck = "M39 74 C43 83 57 83 61 74 L56 73 C54 79 46 79 44 73 Z",
            P_face = "M31 41 C31 22 69 22 69 41 L69 48 C69 61 59 69 50 69 C41 69 31 61 31 48 Z",
            P_h0 = "M29 45 C25 24 38 14 53 16 C68 15 75 28 71 45 C69 39 67 35 64 32 C54 36 42 34 37 30 C33 34 31 39 29 45 Z",
            P_h1 = "M29.5 44 C27 18 73 18 70.5 44 C69 36 66 31 50 31 C34 31 31 36 29.5 44 Z",
            P_h2 = "M29 45 C24 38 25 31 30 28 C29 20 38 17 42 19 C46 13 56 14 58 18 C65 15 72 21 70 28 C76 32 75 39 71 45 C70 39 67 36 63 35 C59 38 55 34 50 35 C45 38 41 34 37 35 C33 37 30 40 29 45 Z",
            P_h3 = "M29 48 C26 36 28 29 34 25 C32 32 33 39 31 48 Z M71 48 C74 36 72 29 66 25 C68 32 67 39 69 48 Z",
            P_beard = "M31 45 C32 63 41 73 50 73 C59 73 68 63 69 45 C67 52 62 53 57 52.5 C53 51.5 47 51.5 43 52.5 C38 53 33 52 31 45 Z",
            P_stache = "M41 55 C44 51 49 52 50 53 C51 52 56 51 59 55 C55 57 52 56 50 55 C48 56 45 57 41 55 Z",
            P_brows = "M37.5 40.5 C39.5 38.5 43 38.5 45 40 M55 40 C57 38.5 60.5 38.5 62.5 40.5",
            P_smile = "M44 58 C47 62 53 62 56 58",
            P_fringe = "M31.5 45 C31 27 42 22 52 23 C64 23 70 32 68.5 45 C65 38 58 34 52 28 C47 35 38 38 31.5 45 Z",
            P_tails = "M27 34 C16 30 11 42 15 56 C18 62 24 58 26 50 Z M73 34 C84 30 89 42 85 56 C82 62 76 58 74 50 Z",
            P_boy = "M28 44 C24 20 42 15 52 17 C70 16 76 28 72 44 C70 38 68 36 66 33 C60 37 56 33 53 30 C48 36 40 34 36 32 C32 36 30 39 28 44 Z",
            P_kface = "M29 43 C29 23 71 23 71 43 L71 50 C71 63 60 69 50 69 C40 69 29 63 29 50 Z",
            // the women and girls
            W_shirt = "M10 104 C10 86 30 77 50 77 C70 77 90 86 90 104 Z",
            W_hood = "M50 9 C27 9 20 29 22.5 48 C24 62 30 73 50 77 C70 73 76 62 77.5 48 C80 29 73 9 50 9 Z",
            W_in = "M50 21.5 C36.5 21.5 31.6 31.5 31.9 43 C32.2 57 41 68.6 50 68.6 C59 68.6 67.8 57 68.1 43 C68.4 31.5 63.5 21.5 50 21.5 Z",
            W_face = "M50 25 C38 25 33.5 33 33.5 43 C33.5 56 41.5 67 50 67 C58.5 67 66.5 56 66.5 43 C66.5 33 62 25 50 25 Z",
            W_band = "M34.2 37 C36.5 21.5 63.5 21.5 65.8 37 C61 28.5 39 28.5 34.2 37 Z",
            W_cowl = "M25 57 C17 66 14 76 17 86 C32 97 68 97 83 86 C86 76 83 66 75 57 C70 68 61 73 50 73 C39 73 30 68 25 57 Z",
            W_cowlf = "M24 68 C36 82 62 84 77 67 M20 78 C36 91 64 92 80 77",
            W_drape = "M76.5 52 C75 66 62 76 40 80 C31 82 25 88 22 104 L52 104 C54 92 66 88 76 80 C84 73 82 60 76.5 52 Z",
            W_drapef = "M76 63 C70 77 52 82 40 87 C35 90 32 96 31 103 M79 70 C72 83 56 86 48 93 C45 96 43 100 42 104",
            W_side = "M23.5 52 C18 62 17 72 24 78 C36 84 52 82 60 76 C48 76 32 70 23.5 52 Z",
            W_ends = "M36 72 C28 80 25 92 25 104 L48 104 C49 94 51 86 54 79 Z M50 79 C54 88 56 96 56 104 L75 104 C74 91 70 79 63 71 Z",
            W_endsf = "M42 80 C37 87 35 95 34 104 M61 79 C65 87 66 95 66 104",
            W_neckw = "M25 56 C24 68 32 82 50 84 C68 82 76 68 75 56 C70 67 60 73 50 73 C40 73 30 67 25 56 Z",
            W_shine = "M31 27 C34 18 41 14 49 13.5",
            W_lid = "M36.8 45.6 C38.4 42 44 41.6 46.3 45.2 M63.2 45.6 C61.6 42 56 41.6 53.7 45.2",
            W_lash = "M36.8 45.6 L35.2 44.3 M63.2 45.6 L64.8 44.3",
            W_brows = "M36.5 38.6 C39 36.2 43 36.2 45.6 37.8 M54.4 37.8 C57 36.2 61 36.2 63.5 38.6",
            W_nose = "M49 53 C49.6 53.8 50.6 53.8 51.2 53",
            W_lips = "M43.6 56.8 C46 57.7 48.6 57.2 50 57.9 C51.4 57.2 54 57.7 56.4 56.8 C54.4 62.4 45.6 62.4 43.6 56.8 Z",
            W_age = "M34.8 50.5 L37 50 M65.2 50.5 L63 50 M41.5 56.5 C40.8 58 40.8 59.5 41.4 61 M58.5 56.5 C59.2 58 59.2 59.5 58.6 61",
            W_long = "M50 12 C28 12 22 29 24 46 C25 58 17 66 19 78 C20 87 28 91 35 89 L65 89 C72 91 80 87 81 78 C83 66 75 58 76 46 C78 29 72 12 50 12 Z",
            W_part = "M32.5 47 C29 27 40 17 54 18 C67 19 71 32 67.5 47 C66 38 62 31 55 25 C51 33 40 36 32.5 47 Z",
            G_bob = "M50 13 C26 13 20 32 22 50 C22.5 60 24 66 30 68 L70 68 C76 66 77.5 60 78 50 C80 32 74 13 50 13 Z",
            G_bang = "M30 44 C28 26 38 19 50 19 C62 19 72 26 70 44 C68 39 66 37 64 36 C55 38.5 45 38.5 36 36 C34 37 32 39 30 44 Z",
            G_bow = "M68 21 C62 13 57 15 58 21 C57 27 62 29 68 21 Z M68 21 C74 13 80 16 79 22 C79 28 73 29 68 21 Z",
            G_braid = "M29 50 C22 54 21 60 25 64 C20 68 21 74 25 77 C22 81 23 87 28 90 C33 87 34 81 31 77 C35 74 36 68 32 64 C36 60 35 55 33 50 Z M71 50 C78 54 79 60 75 64 C80 68 79 74 75 77 C78 81 77 87 72 90 C67 87 66 81 69 77 C65 74 64 68 68 64 C64 60 65 55 67 50 Z";
        static readonly Color[] Skins = { C(0xF6D7BD), C(0xEBC19E), C(0xCF9A72) }, Hairs = { C(0x2E2420), C(0x4A3427), C(0x1F1D22) },
            Shirts = { C(0x3F7CC4), C(0x2F6B5B), C(0x5A6B85), C(0xC08A3E), C(0x7A5AA6), C(0x334E3D) },
            Scarfs = { C(0xD0628C), C(0x8A6BB8), C(0x3E8E8A), C(0xC99A5B), C(0x4E6FA8), C(0xA8505A) },
            Hijabs = { C(0xD9779A), C(0x9A83C9), C(0x4FA197), C(0xD8B384), C(0x5F83BC) }, Dresses = { C(0x6B4A63), C(0x4A4470), C(0x2C5A5C), C(0x7C5A44), C(0x33476B) },
            WHairs = { C(0x3A2A24), C(0x5B3E2C), C(0x2A2628) }, Lips = { C(0xC4545F), C(0xB5505A), C(0xC25A52), C(0xA8443F), C(0xBC4F66), C(0xB8434E) };
        static readonly int[] SkinOf = { 0, 1, 0, 2, 1, 1 };
        static Color C(int rgb) { return Color.FromArgb(255, rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255); }

        struct Look { public string Sex; public int N; }
        static Look LookOf(Patient p, string gender)
        {
            string own = p == null ? "" : AvatarChoice.Of(p.Id);
            if (own != "") return new Look { Sex = own.Substring(0, 1), N = own[1] - '0' };
            uint h = 2166136261; foreach (char ch in p == null ? "" : p.Id ?? "") h = unchecked((h ^ ch) * 16777619);
            h ^= h >> 15;
            bool f = gender == "Female";
            return new Look { Sex = f ? "f" : "m", N = (int)(h % (f ? 5u : 6u)) };      // the woman without hijab (5) only when chosen
        }

        /// <summary>'k' child (under 13), 'o' older (60 and over), 'a' everyone else and when the age isn't known.</summary>
        public static char AgeBand(Patient p)
        {
            int y; if (p == null || !int.TryParse(p.AgeText, out y)) return 'a';
            return y < 13 && (y > 0 || !string.IsNullOrEmpty(p.BirthDate)) ? 'k' : y >= 60 && y < 130 ? 'o' : 'a';
        }

        /// <summary>One of the twelve pictures, for the "Change picture" menu.</summary>
        public static Bitmap Sample(string look, char age, int size)
        {
            var b = new Bitmap(size, size);
            using (var g = Graphics.FromImage(b)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.ScaleTransform(size / 100f, size / 100f); using (var bg = new SolidBrush(look[0] == 'f' ? C(0xF8DCE6) : C(0xD3E3F5))) g.FillEllipse(bg, 0, 0, 100, 100); using (var c = new GraphicsPath()) { c.AddEllipse(0, 0, 100, 100); g.SetClip(c); } Face(g, look[0] == 'f', look[1] - '0', age); }
            return b;
        }

        static readonly Dictionary<string, PointF[][]> parsed = new Dictionary<string, PointF[][]>();
        /// <summary>Reads "M x y C … L … Z" (the letters used above) into a path.</summary>
        static GraphicsPath Shape(string d)
        {
            PointF[][] segs;
            if (!parsed.TryGetValue(d, out segs))
            {
                var l = new List<PointF[]>(); var at = new PointF(); char cmd = 'M'; var t = d.Split(' '); int i = 0;
                Func<PointF> pt = () => new PointF(float.Parse(t[i++], System.Globalization.CultureInfo.InvariantCulture), float.Parse(t[i++], System.Globalization.CultureInfo.InvariantCulture));
                t = System.Text.RegularExpressions.Regex.Replace(d, "([MLCZ])", " $1 ").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                while (i < t.Length)
                {
                    if (char.IsLetter(t[i][0])) cmd = t[i++][0];
                    if (cmd == 'Z') { l.Add(null); continue; }
                    if (cmd == 'M') { at = pt(); l.Add(new[] { at }); cmd = 'L'; }
                    else if (cmd == 'L') { var e = pt(); l.Add(new[] { at, e }); at = e; }
                    else { var a = pt(); var b = pt(); var e = pt(); l.Add(new[] { at, a, b, e }); at = e; }
                }
                segs = l.ToArray(); lock (parsed) parsed[d] = segs;
            }
            var p = new GraphicsPath(FillMode.Winding);
            foreach (var s in segs) if (s == null) p.CloseFigure(); else if (s.Length == 1) p.StartFigure(); else if (s.Length == 2) p.AddLine(s[0], s[1]); else p.AddBezier(s[0], s[1], s[2], s[3]);
            return p;
        }

        static void Face(Graphics g, bool woman, int n, char age)
        {
            bool kid = age == 'k', old = age == 'o', beard = !kid && (n == 1 || n == 4);
            Color skin = Skins[SkinOf[n]], hair = old ? (n % 2 == 1 ? C(0xB9BBBE) : C(0xD9DADB)) : Hairs[n % 3], shirt = Shirts[n], ink = C(0x33261F);
            Func<Color, double, Color> dark = (c, t) => Theme.Mix(c, Color.Black, t);
            Action<string, Color> fill = (d, c) => { using (var p = Shape(d)) using (var b = new SolidBrush(c)) g.FillPath(b, p); };
            Action<string, Color, float> line = (d, c, w) => { using (var p = Shape(d)) using (var pen = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawPath(pen, p); };
            Action<float, float, float, float, Color> dot = (x, y, rx, ry, c) => { using (var b = new SolidBrush(c)) g.FillEllipse(b, x - rx, y - ry, rx * 2, ry * 2); };
            if (woman) { Woman(g, n, age, fill, line, dot); return; }
            fill(P_shirt, shirt); fill(P_neck, dark(skin, 0.1)); fill(P_vneck, dark(shirt, 0.25));
            dot(30, 47, 4.5f, 5.5f, dark(skin, 0.06)); dot(70, 47, 4.5f, 5.5f, dark(skin, 0.06));
            fill(kid ? P_kface : P_face, skin);
            if (beard) fill(P_beard, hair);
            fill(kid ? (n % 2 == 1 ? P_h2 : P_boy) : old && n % 3 == 0 ? P_h3 : n % 3 == 0 ? P_h0 : n % 3 == 1 ? P_h1 : P_h2, hair);
            if (old && !beard) fill(P_stache, hair);
            float ey = kid ? 48 : 46.5f, eh = kid ? 3.2f : 2.9f;
            dot(42, ey, 2.5f, eh, ink); dot(58, ey, 2.5f, eh, ink); dot(42.9f, ey - 1, 0.9f, 0.9f, Color.White); dot(58.9f, ey - 1, 0.9f, 0.9f, Color.White);
            line(P_brows, old ? C(0x8D8D8D) : Hairs[n % 3], 1.8f);
            var blush = Color.FromArgb(70, 226, 110, 100); dot(37.5f, 54, 3.4f, 2.2f, blush); dot(62.5f, 54, 3.4f, 2.2f, blush);
            line(P_smile, beard ? Color.White : C(0x9A4B3F), 2f);
            if (old && n % 2 == 0)
                using (var pen = new Pen(C(0x55585C), 1.7f)) { g.DrawEllipse(pen, 35.6f, 40.1f, 12.8f, 12.8f); g.DrawEllipse(pen, 51.6f, 40.1f, 12.8f, 12.8f); g.DrawLine(pen, 48.4f, 46, 51.6f, 46); }
        }

        /// <summary>Women and girls: three ways of wearing the hijab (the woman without one is number 5), three hair styles for girls.</summary>
        static void Woman(Graphics g, int n, char age, Action<string, Color> fill, Action<string, Color, float> line, Action<float, float, float, float, Color> dot)
        {
            bool kid = age == 'k', old = age == 'o'; int style = n % 3;
            Color skin = Skins[SkinOf[n]], hair = old ? (n % 2 == 1 ? C(0xB9BBBE) : C(0xD9DADB)) : WHairs[style], cloth = Scarfs[n], ink = C(0x33261F);
            Func<Color, double, Color> dark = (c, t) => Theme.Mix(c, Color.Black, t), light = (c, t) => Theme.Mix(c, Color.White, t);
            if (kid)
            {
                fill(style == 0 ? P_tails : G_bob, hair); fill(P_shirt, cloth); fill(P_neck, dark(skin, 0.1));
                if (style == 2) { fill(G_braid, hair); dot(28, 88, 3, 2.4f, cloth); dot(72, 88, 3, 2.4f, cloth); }
                fill(P_kface, skin); fill(style == 0 ? P_fringe : style == 1 ? G_bang : W_part, hair);
                if (style == 0) { dot(26.5f, 36, 3, 3, cloth); dot(73.5f, 36, 3, 3, cloth); }
                if (style == 1) { fill(G_bow, cloth); dot(68, 21, 2.4f, 2.4f, dark(cloth, 0.2)); }
            }
            else if (n < 5)
            {
                Color hijab = Hijabs[n];
                fill(W_shirt, Dresses[n]);
                if (style == 0) { fill(W_cowl, hijab); line(W_cowlf, dark(hijab, 0.14), 1.8f); }
                if (style == 1) fill(W_side, dark(hijab, 0.12));
                if (style == 2) { fill(W_ends, dark(hijab, 0.1)); line(W_endsf, dark(hijab, 0.24), 1.6f); fill(W_neckw, hijab); }
                fill(W_hood, hijab); line(W_shine, light(hijab, 0.28), 2.6f);
                if (style == 1) { fill(W_drape, light(hijab, 0.1)); line(W_drapef, dark(hijab, 0.1), 1.7f); }
                fill(W_in, dark(hijab, 0.17)); fill(W_face, skin); fill(W_band, n % 2 == 1 ? light(hijab, 0.62) : dark(hijab, 0.42));
            }
            else
            {
                fill(W_long, hair); fill(W_shirt, cloth); fill(P_neck, dark(skin, 0.1)); fill(W_face, skin); fill(W_part, hair);
            }
            dot(41.7f, 47, 3, 3.7f, ink); dot(58.3f, 47, 3, 3.7f, ink); dot(42.8f, 45.6f, 1.1f, 1.1f, Color.White); dot(59.4f, 45.6f, 1.1f, 1.1f, Color.White);
            line(W_lid, ink, 1.5f); if (!kid) line(W_lash, ink, 1.3f);
            line(W_brows, old ? C(0x9A9490) : WHairs[style], 1.5f); line(W_nose, dark(skin, 0.25), 1.2f);
            var blush = Color.FromArgb(70, 230, 105, 110); dot(39.6f, 54.3f, 3.4f, 2.3f, blush); dot(60.4f, 54.3f, 3.4f, 2.3f, blush);
            if (kid) line(P_smile, C(0xB0524E), 2f); else fill(W_lips, old ? C(0xB0645C) : Lips[n]);
            if (!old) return;
            line(W_age, dark(skin, 0.2), 1.1f);
            if (n % 2 == 0)
                using (var pen = new Pen(C(0x55585C), 1.5f)) { g.DrawEllipse(pen, 34.9f, 40.2f, 13.6f, 13.6f); g.DrawEllipse(pen, 51.5f, 40.2f, 13.6f, 13.6f); g.DrawLine(pen, 48.5f, 46.4f, 51.5f, 46.4f); }
        }

        public static string Initials(string name)
        {
            var parts = (name ?? "").Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "?";
            if (parts.Length == 1) return parts[0].Substring(0, 1).ToUpper();
            return (parts[0].Substring(0, 1) + parts[1].Substring(0, 1)).ToUpper();
        }

        /// <summary>A small picture box control with the avatar (for dialogs and headers).</summary>
        public class Box : Control
        {
            public Patient Patient; public bool OnDark;
            public Box() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true); Size = new Size(48, 48); }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(BackColor.A == 255 ? BackColor : Parent != null ? Parent.BackColor : Theme.Panel);
                Draw(e.Graphics, new RectangleF(1, 1, Width - 3, Height - 3), Patient, OnDark);
            }
        }
    }
}
