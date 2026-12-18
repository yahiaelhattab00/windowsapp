using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ElhattabXRay
{
    /// <summary>
    /// Names typed with the wrong keyboard layout: "hpl]" is احمد typed with the keyboard left on English
    /// (standard Arabic 101 layout), and "ؤاشقمثس" is "charles" typed on Arabic. The patient search also tries
    /// the text swapped to the other layout, so either finds the patient.
    /// </summary>
    public static class KeyboardSwap
    {
        // English key -> Arabic letter on the same key (unshifted, Arabic 101).
        static readonly Dictionary<char, string> toArabic = new Dictionary<char, string>
        {
            { 'q', "ض" }, { 'w', "ص" }, { 'e', "ث" }, { 'r', "ق" }, { 't', "ف" }, { 'y', "غ" }, { 'u', "ع" }, { 'i', "ه" }, { 'o', "خ" }, { 'p', "ح" }, { '[', "ج" }, { ']', "د" },
            { 'a', "ش" }, { 's', "س" }, { 'd', "ي" }, { 'f', "ب" }, { 'g', "ل" }, { 'h', "ا" }, { 'j', "ت" }, { 'k', "ن" }, { 'l', "م" }, { ';', "ك" }, { '\'', "ط" },
            { 'z', "ئ" }, { 'x', "ء" }, { 'c', "ؤ" }, { 'v', "ر" }, { 'b', "لا" }, { 'n', "ى" }, { 'm', "ة" }, { ',', "و" }, { '.', "ز" }, { '/', "ظ" }, { '`', "ذ" },
        };

        // Arabic letter -> English key it sits on. Shifted letters (أ إ آ) go to their key too.
        static readonly Dictionary<char, char> toLatin = BuildLatin();
        static Dictionary<char, char> BuildLatin()
        {
            var d = new Dictionary<char, char>();
            foreach (var kv in toArabic) if (kv.Value.Length == 1) d[kv.Value[0]] = kv.Key;
            d['أ'] = 'h'; d['إ'] = 'y'; d['آ'] = 'n'; d['ٱ'] = 'h';
            d['ﻻ'] = 'b'; d['ﻼ'] = 'b'; d['ﻷ'] = 'g'; d['ﻸ'] = 'g'; d['ﻹ'] = 't'; d['ﻺ'] = 't'; d['ﻵ'] = 'b'; d['ﻶ'] = 'b';
            return d;
        }

        static bool IsArabic(char c) { return (c >= '\u0600' && c <= '\u06FF') || (c >= '\uFE70' && c <= '\uFEFF'); }

        /// <summary>English keys read as the Arabic letters on the same keys ("hpl]" → "احمد"). Other characters stay.</summary>
        public static string ToArabic(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var b = new StringBuilder(s.Length + 4);
            foreach (char ch in s.ToLowerInvariant())
            {
                string a;
                b.Append(toArabic.TryGetValue(ch, out a) ? a : ch.ToString());
            }
            return b.ToString();
        }

        /// <summary>Arabic letters read as the English keys they sit on ("ؤاشقمثس" → "charles"). Lam-alef (لا) is the B key.</summary>
        public static string ToLatin(string s, bool lamAlefAsGH = false)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var b = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == 'ل' && i + 1 < s.Length && (s[i + 1] == 'ا' || s[i + 1] == 'أ' || s[i + 1] == 'إ' || s[i + 1] == 'آ'))
                {
                    char n = s[i + 1];
                    // the B key types لا in one press; لأ is Shift+G, لإ Shift+T, لآ Shift+B
                    b.Append(n == 'ا' ? (lamAlefAsGH ? "gh" : "b") : n == 'أ' ? "g" : n == 'إ' ? "t" : "b");
                    i++;
                    continue;
                }
                char l;
                b.Append(toLatin.TryGetValue(ch, out l) ? l : ch);
            }
            return b.ToString();
        }

        /// <summary>
        /// For each word of a search: the ways it can match a name (as typed, swapped to Arabic, swapped to English),
        /// already made comparable with Store.Norm. Words under 2 letters are not swapped, so one letter doesn't
        /// pull in unrelated names.
        /// </summary>
        public static List<string[]> WordForms(string query)
        {
            var result = new List<string[]>();
            foreach (var raw in (query ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var forms = new List<string>();
                string n = Store.Norm(raw);
                if (n != "") forms.Add(n);
                if (raw.Length >= 2)
                {
                    bool hasLatin = raw.Any(c => c < 128 && toArabic.ContainsKey(char.ToLowerInvariant(c)));
                    bool hasArabic = raw.Any(IsArabic);
                    if (hasLatin) forms.Add(Store.Norm(ToArabic(raw)));
                    if (hasArabic)
                    {
                        forms.Add(Store.Norm(ToLatin(raw)));
                        if (raw.Contains("لا")) forms.Add(Store.Norm(ToLatin(raw, true)));
                    }
                }
                var distinct = forms.Where(f => f != "").Distinct().ToArray();
                if (distinct.Length > 0) result.Add(distinct);
            }
            return result;
        }

        /// <summary>True when every search word (in one of its forms) is inside the name. normName comes from Store.Norm.</summary>
        public static bool NameHas(string normName, List<string[]> wordForms)
        {
            if (wordForms.Count == 0) return false;
            normName = normName ?? "";
            foreach (var forms in wordForms)
            {
                bool hit = false;
                foreach (var f in forms) if (normName.Contains(f)) { hit = true; break; }
                if (!hit) return false;
            }
            return true;
        }

        /// <summary>Build check: ElhattabXRay.exe --selftest-keyboard &lt;folder&gt;. Writes report.txt, exit code 0 = passed.</summary>
        public static int SelfTest(string folder)
        {
            var log = new StringBuilder();
            int fails = 0;
            Action<string, bool> check = (what, ok) => { log.AppendLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; };
            Func<string, string, bool> finds = (q, name) => NameHas(Store.Norm(name), WordForms(q));
            try
            {
                check("hpl] -> احمد", ToArabic("hpl]") == "احمد");
                check("HPL] (caps lock) -> احمد", ToArabic("HPL]") == "احمد");
                check("hpl] finds أحمد", finds("hpl]", "أحمد محمود"));
                check("hpl] finds محمد أحمد علي", finds("hpl]", "محمد أحمد علي"));
                check("part 'hp' finds احمد", finds("hp", "احمد"));
                check("lpl] finds محمد", finds("lpl]", "محمد السيد"));
                check("two words 'lpl] ugd' finds محمد علي", finds("lpl] ugd", "محمد علي حسن"));
                check("mixed 'lpl] علي' finds محمد علي", finds("lpl] علي", "محمد علي"));
                check("lam-alef 'sbl' finds سلام (B key = لا)", finds("sbl", "سلام"));
                check("'ubx' finds علاء (B key = لا)", finds("ubx", "علاء"));
                check("Arabic-layout 'ؤاشقمثس' finds Charles", finds("ؤاشقمثس", "Charles Smith"));
                check("'لاشسسثة' finds Bassem (لا = B)", finds("لاشسسثة", "Bassem Ali"));
                check("'لاشيش' (G+H typed as لا) finds Ghada", finds("لاشيش", "Ghada Samir"));
                check("plain Arabic still works", finds("احمد", "أحمد محمود"));
                check("plain English still works", finds("ahmed", "Ahmed Mahmoud"));
                check("no false match: hpl] does not find محمود", !finds("hpl]", "محمود حسن"));
                check("single letter not swapped (a does not find شريف)", !finds("a", "شريف"));
                check("taa marbuta: 'hldvm' finds أميرة", finds("hldvm", "أميرة"));
                check("alef maqsura: 'lw'tn' finds مصطفى", finds("lw'tn", "مصطفى"));
                check("ToLatin round trip of hpl]", ToLatin("احمد") == "hpl]");
            }
            catch (Exception ex) { fails++; log.AppendLine("FAIL crashed: " + ex); }
            log.AppendLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
            try { Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "report.txt"), log.ToString(), Encoding.UTF8); } catch { }
            return fails == 0 ? 0 : 1;
        }
    }
}
