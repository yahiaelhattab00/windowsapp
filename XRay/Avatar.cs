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

    /// <summary>Illustrated profile picture: a man (blue) or a woman in hijab (rose); initials when not known.</summary>
    public static class Avatar
    {
        public static void Draw(Graphics g, RectangleF r, Patient p, bool onDark = false)
        {
            string gender = Genders.Of(p);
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
                    float u = r.Width / 100f; float x0 = r.X, y0 = r.Y;
                    Func<float, float, PointF> P = (x, y) => new PointF(x0 + x * u, y0 + y * u);
                    Color skin = Color.FromArgb(241, 205, 176), shirt = Theme.Mix(baseC, Color.Black, 0.05);
                    if (gender == "Male")
                    {
                        using (var b = new SolidBrush(shirt)) g.FillEllipse(b, x0 + 14 * u, y0 + 70 * u, 72 * u, 60 * u);            // shoulders
                        using (var b = new SolidBrush(Theme.Mix(skin, Color.Black, 0.08))) g.FillRectangle(b, x0 + 43 * u, y0 + 58 * u, 14 * u, 16 * u); // neck
                        using (var b = new SolidBrush(skin)) g.FillEllipse(b, x0 + 31 * u, y0 + 22 * u, 38 * u, 44 * u);             // face
                        using (var hair = new GraphicsPath())                                                                       // short hair
                        {
                            hair.AddArc(x0 + 29 * u, y0 + 16 * u, 42 * u, 34 * u, 180, 180);
                            hair.AddLine(P(71, 33), P(66, 36)); hair.AddLine(P(66, 36), P(34, 36)); hair.AddLine(P(34, 36), P(29, 33));
                            hair.CloseFigure();
                            using (var b = new SolidBrush(Color.FromArgb(58, 44, 36))) g.FillPath(b, hair);
                        }
                        using (var pen = new Pen(Color.White, 3 * u)) g.DrawLines(pen, new[] { P(42, 74), P(50, 84), P(58, 74) });   // collar
                    }
                    else
                    {
                        Color scarf = Theme.Mix(baseC, Color.Black, 0.12);
                        using (var b = new SolidBrush(Theme.Mix(scarf, Color.Black, 0.1))) g.FillEllipse(b, x0 + 12 * u, y0 + 70 * u, 76 * u, 60 * u);   // shoulders
                        using (var hijab = new GraphicsPath())
                        {
                            hijab.AddBezier(P(50, 12), P(22, 12), P(18, 44), P(24, 66));
                            hijab.AddBezier(P(24, 66), P(28, 82), P(72, 82), P(76, 66));
                            hijab.AddBezier(P(76, 66), P(82, 44), P(78, 12), P(50, 12));
                            using (var b = new SolidBrush(scarf)) g.FillPath(b, hijab);
                        }
                        using (var b = new SolidBrush(skin)) g.FillEllipse(b, x0 + 34 * u, y0 + 26 * u, 32 * u, 38 * u);              // face
                        using (var pen = new Pen(Theme.Mix(scarf, Color.White, 0.35), 2.2f * u)) g.DrawArc(pen, x0 + 31 * u, y0 + 22 * u, 38 * u, 44 * u, 200, 140);
                    }
                }
                g.Clip = oldClip;
            }
            using (var pen = new Pen(onDark ? Color.FromArgb(80, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0), 1f)) g.DrawEllipse(pen, r);
            g.SmoothingMode = oldSm;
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
