using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>What Hataba can see right now (filled in by the window he stands in).</summary>
    public class HatabaContext
    {
        public Patient Patient;
        public XImage Image;
        public GrayImage Gray;
        public AiReport Report;
        public Action<AiFinding, bool> Judge;      // ✓ / ✗ on a finding
        public Action Reread;                      // read the X-ray again after learning
        public Action<string> Label;               // label this X-ray's teeth (FDI, e.g. "46")
        public Func<string, string> Working;       // "I'm working on 46": the tooth of this visit (returns what he says)
        public int PatientXrays;
    }

    /// <summary>Hataba's small offline brain: understands simple English (and a few Egyptian Arabic words),
    /// answers about the open X-ray and patient, and learns what the doctor teaches him.</summary>
    public static class HatabaBrain
    {
        [ThreadStatic] public static HatabaBuddy Buddy;   // the Hataba being chatted with (for moves)
        static string Doc()
        {
            var m = Assistant.Mem;
            if (!string.IsNullOrEmpty(m.CallMe)) return m.CallMe;
            return "doctor";
        }

        static bool Has(string t, params string[] words) { return words.Any(w => t.Contains(w)); }

        public static string Reply(string said, HatabaContext c, out HatabaMood mood)
        {
            mood = HatabaMood.Happy;
            string raw = (said ?? "").Trim();
            string t = " " + Store.Norm(raw).ToLowerInvariant() + " ";
            var mem = Assistant.Mem;
            if (raw == "") { mood = HatabaMood.Idle; return "Type something — or 'help' to see what I understand."; }

            // ---- teaching
            var m = Regex.Match(raw, @"^\s*(teach|learn)\s*:?\s*(.+?)\s*=\s*(.+)$", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                lock (mem) mem.Answers[Key(m.Groups[2].Value)] = m.Groups[3].Value.Trim();
                Assistant.Save(true); mood = HatabaMood.Love;
                return "Learned! When you ask \"" + m.Groups[2].Value.Trim() + "\" I'll say: " + m.Groups[3].Value.Trim();
            }
            m = Regex.Match(raw, @"^\s*(remember|note|احفظ|افتكر)\s*:?\s*(.+)$", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                lock (mem) mem.Notes.Add(DateTime.Now.ToString("d MMM") + " · " + m.Groups[2].Value.Trim());
                Assistant.Save(true); mood = HatabaMood.Love;
                return "Saved in my notebook. Ask me \"notes\" any time.";
            }
            m = Regex.Match(raw, @"^\s*call me\s+(.+)$", RegexOptions.IgnoreCase);
            if (m.Success) { mem.CallMe = m.Groups[1].Value.Trim(); Assistant.Save(true); mood = HatabaMood.Love; return "Okay, " + mem.CallMe + "!"; }
            if (Has(t, " forget notes", " clear notes")) { lock (mem) mem.Notes.Clear(); Assistant.Save(true); return "Notebook cleared."; }
            if (Has(t, " notes", " notebook", " what do you remember"))
            {
                if (mem.Notes.Count == 0) return "My notebook is empty. Say \"remember …\" and I'll write it down.";
                return "My notebook:\n" + string.Join("\n", mem.Notes.Skip(Math.Max(0, mem.Notes.Count - 8)).Select(n => "• " + n));
            }

            // ---- "working on 46" / "I'm on lower right 6": the tooth of this visit (labels + turns the X-rays of the visit)
            if (c != null && c.Working != null && Regex.IsMatch(t, @" (working on|work on|i'm on|im on|i am on|we're on|were on|doing|next is|next one is|session|visit|شغال على|شغال علي|بشتغل على|بشتغل علي|شغالين على) "))
            {
                var nums = Regex.Matches(raw, @"(?<![0-9])[1-4][1-8](?![0-9])").Cast<Match>().Select(x => x.Value).Distinct().ToList();
                var w2 = Regex.Match(t, @" (upper|lower|فوق|تحت) (right|left|يمين|شمال|يسار) ([1-8])\b");
                if (nums.Count == 0 && w2.Success)
                {
                    bool up = w2.Groups[1].Value == "upper" || w2.Groups[1].Value == "فوق"; bool right = w2.Groups[2].Value == "right" || w2.Groups[2].Value == "يمين";
                    nums.Add(((up ? (right ? 1 : 2) : (right ? 4 : 3)) * 10 + int.Parse(w2.Groups[3].Value)).ToString());
                }
                if (nums.Count > 0) { mood = HatabaMood.Happy; return c.Working(string.Join(" ", nums)); }
            }

            // ---- "this is 46" / "lower right 6": label the X-ray (the best lesson there is)
            var fdi = Regex.Match(" " + raw + " ", @"[^0-9]([1-4][1-8])(?:\s*(?:,|and|و|-)\s*([1-4][1-8]))*[^0-9]");
            if (fdi.Success && c != null && c.Image != null && c.Label != null && (Has(t, " this is", " it's", " its ", " it is", " ده ", " دي ", " tooth", " سنه", " ضرس") || raw.Trim().Length <= 12))
            {
                var nums = Regex.Matches(raw, @"(?<![0-9])[1-4][1-8](?![0-9])").Cast<Match>().Select(x => x.Value).Distinct().ToList();
                c.Label(string.Join(" ", nums));
                mood = HatabaMood.Party;
                return "Labelled " + string.Join(", ", nums) + " — and I learned from it: crowns, distal side and the tooth's shape. Thanks!";
            }
            var word = Regex.Match(t, @" (upper|lower|فوق|تحت) (right|left|يمين|شمال|يسار) ([1-8])\b");
            if (word.Success && c != null && c.Image != null && c.Label != null)
            {
                bool up = word.Groups[1].Value == "upper" || word.Groups[1].Value == "فوق"; bool right = word.Groups[2].Value == "right" || word.Groups[2].Value == "يمين";
                int q = up ? (right ? 1 : 2) : (right ? 4 : 3);
                c.Label(q + word.Groups[3].Value);
                mood = HatabaMood.Party;
                return "Labelled " + q + word.Groups[3].Value + " — learned from it. Thanks!";
            }
            // ---- X O (tic-tac-toe)
            if (Has(" " + Key(raw) + " ", " x o ", " xo ", " x and o ", " tic tac", " tictac", " noughts", " اكس او ", " اكس و او "))
            {
                HatabaGames.Open("xo"); mood = HatabaMood.Party;
                return Hataba.Pick("X O! I'll be O 😎", "Tic-tac-toe time! Can you beat me? ❌⭕", "X O! Easy or hard? 🦷");
            }
            // ---- his X-ray book
            if (Has(t, " study", " studied", " your book", " x-ray book", " xray book", " textbook", " text book", " what did you read", " كتاب", " ذاكر"))
            {
                if (Has(t, " open", " show", " افتح")) HatabaBook.Open();
                mood = HatabaMood.Think;
                return HatabaBook.Studied();
            }
            if (Has(t, " what is", " what's", " whats", " what are", " what does", " what do ", " look like", " looks like", " signs", " how do i", " how to", " how can i", " where ", " mimic", " confuse", " fool", " tell apart", " difference", " vs ", " explain", " teach me", " ايه هو", " يعني ايه", " ازاي"))
            {
                var page = HatabaBook.Find(t);
                if (page != null && HowTo(t) == null && !(page.Id == "read" && Has(t, " this x-ray", " this one")))
                {
                    mood = HatabaMood.Think;
                    return HatabaBook.Answer(page, t) + " (📖 Right-click me → My X-ray book for the whole page.)";
                }
            }
            if (Has(t, " why", " how do you know", " how did you", " ليه", " عرفت ازاي"))
            {
                if (c == null || c.Report == null) return "Open an X-ray and ask me again.";
                if (c.Report.Reasons.Count == 0) return "I'm not sure where this one is yet. Label it (\"this is 46\") and I'll learn how you know.";
                return "Here's how I worked it out: " + string.Join("; ", c.Report.Reasons) + ".";
            }

            // ---- corrections on what he found
            if (c != null && c.Report != null && c.Judge != null)
            {
                bool no = Has(t, " not ", " no ", " wrong", " isn't", " isnt", " مش ", " غلط", " لا ");
                bool yes = !no && Has(t, " right", " correct", " yes", " true", " صح", " ايوه", " اه ");
                string kind = Has(t, " lesion", " cyst", " dark", " اكياس", " كيس", " خراج") ? "lesion" : Has(t, " void", " فراغ") ? "void"
                    : Has(t, " overhang", " اوفرهانج") ? "overhang" : Has(t, " filling", " endo", " short", " length", " حشو", " عصب") ? "endo" : "";
                if (kind != "" && (no || yes || Has(t, " fine", " good", " ok ", " short", " تمام", " كويس")))
                {
                    var list = c.Report.Findings.Where(f => f.Kind == kind).ToList();
                    if (list.Count == 0) return "I didn't flag any " + (kind == "endo" ? "root filling" : kind) + " on this X-ray.";
                    if (kind == "endo")
                    {
                        bool saysShort = Has(t, " short", " قصير");
                        bool saysFine = Has(t, " fine", " good", " ok ", " تمام", " كويس") && !saysShort;
                        foreach (var f in list.Where(f => f.Gap >= 0))
                        {
                            bool iSaidShort = f.Gap > mem.ShortMm;
                            c.Judge(f, saysShort ? iSaidShort : saysFine ? !iSaidShort : yes);
                        }
                    }
                    else foreach (var f in list) c.Judge(f, yes);
                    mood = yes ? HatabaMood.Party : HatabaMood.Sweat;
                    return yes ? "Yay, thanks! I'll keep doing that." : "Oops — thanks for telling me. I'll be stricter about that next time.";
                }
            }

            // ---- teaching jaw / side ("this is lower right", "تحت يمين")
            string jaw = Has(t, " upper", " maxill", " فوق", " علوي") ? "Upper" : Has(t, " lower", " mandib", " تحت", " سفلي") ? "Lower" : "";
            string side = Has(t, " right", " يمين") ? "Right" : Has(t, " left", " شمال", " يسار") ? "Left" : "";
            if ((jaw != "" || side != "") && (Has(t, " this is", " it's", " its ", " it is", " ده ", " دي ", " هذا") || t.Trim().Split(' ').Length <= 3))
            {
                if (c == null || c.Image == null || c.Gray == null) { mood = HatabaMood.Think; return "Open the X-ray first, then tell me which side it is."; }
                Assistant.Teach(c.Image, c.Gray, jaw, side);
                if (c.Reread != null) c.Reread();
                mood = HatabaMood.Party;
                return "Got it — " + (jaw + " " + side).Trim().ToLower() + "! I now learn from " + Assistant.LearnedCount + " X-rays.";
            }

            // ---- questions about the X-ray
            if (Has(t, " what do you see", " findings", " read ", " report", " summary", " شايف", " ايه رايك", " what's on", " anything"))
            {
                if (c == null || c.Report == null) { mood = HatabaMood.Think; return c != null && c.Image != null ? "Still reading it — one second…" : "Open an X-ray and I'll tell you what I see."; }
                return Describe(c.Report, out mood);
            }
            if (Has(t, " hard", " difficult", " tricky", " easy", " صعب"))
            {
                if (c == null || c.Report == null) return "Open an X-ray and I'll tell you how tricky it looks.";
                var r = c.Report;
                mood = r.Level == "Tricky" ? HatabaMood.Sweat : r.Level == "Easy" ? HatabaMood.Happy : HatabaMood.Think;
                return r.Level + " (" + r.Difficulty.ToString("0") + "/10)" + (r.Why.Count > 0 ? ": " + string.Join(", ", r.Why.Distinct()) + "." : ".");
            }
            if (Has(t, " apex", " length", " short", " طول"))
            {
                if (c == null || c.Report == null) return "Open an X-ray with a root filling and ask me again.";
                var e = c.Report.Findings.Where(f => f.Kind == "endo").ToList();
                if (e.Count == 0) return "I don't see a root filling on this one.";
                return string.Join("\n", e.Select(f => "• " + f.Text));
            }
            if (Has(t, " report card", " how good", " accuracy", " how smart", " what did you learn", " score"))
            { mood = HatabaMood.Happy; return "My report card:\n" + Assistant.ReportCard(); }
            if (Has(t, " density", " d1", " d2", " d3", " bone quality", " كثافه"))
                return "Press D in the viewer, then drag a box over the bone — I'll show the D1–D5 estimate for that box.";

            // ---- patient
            if (Has(t, " patient", " x-rays", " xrays", " how many", " عيان", " مريض"))
            {
                if (c == null || c.Patient == null) return "Open a patient and ask me again.";
                return c.Patient.Name + " has " + c.PatientXrays + (c.PatientXrays == 1 ? " X-ray." : " X-rays.");
            }

            // ---- style and fun
            for (int i = 0; i < HatabaArt.SkinNames.Length; i++)
                if (t.Contains(" " + HatabaArt.SkinNames[i].ToLowerInvariant()) && Has(t, " style", " look", " skin", " wear", " be "))
                {
                    var s = Settings.Current; s.HatabaSkin = i; s.Save(); Hataba.Restyle(); mood = HatabaMood.Party;
                    return "How do I look? " + HatabaArt.SkinNames[i] + " it is!";
                }
            if (Has(t, " style", " skin", " look")) return "I can be: " + string.Join(", ", HatabaArt.SkinNames) + ". Say e.g. \"style game boy\".";
            if (Has(t, " stop fixing", " stop turning", " stop rotating", " don't turn", " dont turn", " don't rotate", " dont rotate", " don't fix", " dont fix", " stop flipping"))
            { OrientFix.Set(false); return "Okay, I'll stop fixing X-rays. They'll stay the way they come in. Say \"fix x-rays\" to have me back on it."; }
            if (Has(t, " fix x-rays", " fix xrays", " start fixing", " start turning", " turn them again", " fix them again", " fix turned"))
            { OrientFix.Set(true); mood = HatabaMood.Happy; return "On it! I'll fix X-rays that come in turned, upside down or mirrored. Ctrl+Z undoes any fix."; }
            if (Has(t, " undo", " put it back", " wrong turn", " you turned it wrong"))
            { if (OrientFix.UndoLast()) { mood = HatabaMood.Sweat; return "Sorry! It's back the way it came in. Turn it how you like and I'll learn."; } }
            if (Has(t, " mute", " be quiet", " no sound", " sound off", " sounds off", " silent", " اسكت"))
            { var st = Settings.Current; st.HatabaSoundLevel = 2; st.Save(); return "Okay, I'll be quiet. Say \"sounds on\" when you miss me."; }
            if (Has(t, " sound on", " sounds on", " unmute", " make sounds", " make a sound", " talk out loud"))
            { var st = Settings.Current; st.HatabaSoundLevel = 0; st.Save(); mood = HatabaMood.Party; return "Beep boop! I'm back to making sounds."; }
            if (Has(t, " softer", " speak softly", " quieter", " lower your voice", " too loud"))
            { var st = Settings.Current; st.HatabaSoundLevel = 1; st.Save(); return "Shh… I'll chirp softly."; }
            if (Has(t, " clean", " wipe", " polish", " نظف", " امسح"))
            {
                if (Settings.Current != null && !Settings.Current.HatabaWipe) return "Screen cleaning is off. Right-click me → Hataba's settings → Screen cleaning turns it on.";
                if (Buddy != null) Buddy.CleanScreen(false);
                mood = HatabaMood.Happy; return Hataba.Pick("On it! 🧽", "Squeaky clean coming up! ✨", "Grab the cloth, here I go! 🧽");
            }
            if (Has(t, " dance", " party", " celebrate", " ارقص")) { mood = HatabaMood.Party; if (Buddy != null) Buddy.DoMove("Dance"); return "♪ ♫ Root canal rock! ♫ ♪"; }
            foreach (var sc in HatabaBuddy.Scenes)
                if (t.Contains(" " + sc) && Buddy != null && !t.Contains(" teach")) { Buddy.StartScene(sc); return Hataba.Pick("Sure!", "Watch me!", "On it!"); }
            if (Has(t, " sleep", " nap", " نام")) { if (Buddy != null) Buddy.StartScene("nap"); return "Just a short nap… zzz"; }
            if (Has(t, " hide", " استخبى", " اتخبى")) { if (Buddy != null) Buddy.StartHide(null); mood = HatabaMood.Idle; return "Okay… *hides* 🙈 Click me to find me."; }
            foreach (var mv in new[] { "jump", "spin", "walk", "wave", "peek" })
                if (t.Contains(" " + mv)) { if (Buddy != null) Buddy.DoMove(mv); return Hataba.Pick("Watch this!", "Ta-da!", "Like this?"); }
            if (Has(t, " weather", " الجو", " temperature", " hot", " cold"))
                return HatabaWardrobe.WeatherText == "" ? "I couldn't check the weather yet (no internet?)." : "It's " + HatabaWardrobe.WeatherText + " in Damietta — dressed for it!";
            if (Has(t, " wear", " clothes", " outfit", " hat", " البس", " لبس"))
            {
                foreach (var c2 in HatabaArt.ClothesNames)
                    if (t.Contains(" " + c2))
                    { var st = Settings.Current; st.HatabaOutfit = c2; st.Save(); Hataba.Restyle(); mood = HatabaMood.Party; return "Looking sharp in my " + c2 + "!"; }
                if (Has(t, " auto", " normal")) { var st = Settings.Current; st.HatabaOutfit = "auto"; st.Save(); Hataba.Restyle(); return "Back to dressing for the weather and the time."; }
                if (Has(t, " nothing", " none", " off")) { var st = Settings.Current; st.HatabaOutfit = "none"; st.Save(); Hataba.Restyle(); return "Fine, no clothes. Brrr."; }
                var now = HatabaWardrobe.Now();
                return (now.Length == 0 ? "Nothing right now." : "Right now: " + string.Join(", ", now) + ".") + " I can wear: " + string.Join(", ", HatabaArt.ClothesNames) + ". Say \"wear sunglasses\" or \"wear auto\".";
            }
            if (Has(t, " super hataba", " super game", " سوبر", " mario", " ماريو"))
            {
                HatabaGames.Open("run"); mood = HatabaMood.Party;
                return Hataba.Pick("Super Hataba! Let's go! 🦷", "Run, jump, stomp those bugs! ⭐", "سوبر حطبة! Here we go!");
            }
            if (Has(t, " play", " game", " العب", " لعبه"))
            {
                HatabaGames.Open(); mood = HatabaMood.Party;
                return Hataba.Pick("Yes! Let's play! 🎮", "Game time! Pick one.", "Finally, some fun! 🎮");
            }
            if (Has(t, " joke", " نكته", " funny"))
            {
                mood = HatabaMood.Party;
                return Hataba.Pick("Why did the tooth get dressed up? It had a dentist appointment… with you!",
                    "What does a dentist call his X-rays? Tooth pics!",
                    "I'm a tooth with loupes. Some say I'm the most magnified tooth in Damietta.",
                    "My favourite music? Anything with good fillings.");
            }
            if (Has(t, " thank", " شكرا", " تسلم", " good job", " well done", " برافو")) { mood = HatabaMood.Love; return Hataba.Pick("Anytime, " + Doc() + "!", "Happy to help! ♥", "You're welcome — that's what a good tooth is for."); }
            if (Has(t, " hi ", " hello", " hey", " salam", " السلام", " ازيك", " اهلا", " صباح", " مساء")) { mood = HatabaMood.Wave; return Hataba.Pick("Ahlan, " + Doc() + "!", "Hello " + Doc() + "! Ready to read some X-rays?", "Salam! Hataba at your service."); }
            if (Has(t, " who are you", " your name", " انت مين", " اسمك")) { mood = HatabaMood.Wave; return "I'm Hataba (حطبة), your retro tooth assistant. I live in Elhattab X-Ray and read X-rays with you — offline, on this PC."; }

            // ---- shortcuts / how to
            string how = HowTo(t);
            if (how != null) return how;

            // ---- taught answers
            string key = Key(raw); string ans;
            lock (mem) ans = mem.Answers.TryGetValue(key, out ans) ? ans : mem.Answers.Where(a => Overlap(a.Key, key) >= 0.6).OrderByDescending(a => Overlap(a.Key, key)).Select(a => a.Value).FirstOrDefault();
            if (ans != null) return ans;

            if (Has(t, " help", " what can you", " ساعدني")) return Help();
            mood = HatabaMood.Think;
            return "Hmm, I didn't get that. You can teach me: \"teach: " + raw + " = your answer\". Or type \"help\".";
        }

        public static string Describe(AiReport r, out HatabaMood mood)
        {
            mood = HatabaMood.Happy;
            var parts = new List<string>();
            if (r.Jaw != "") parts.Add("Looks like the " + (r.Jaw + " " + r.Side).Trim().ToLower() + ".");
            foreach (var f in r.Findings) parts.Add("• " + f.Text);
            parts.Add("Difficulty: " + r.Level.ToLower() + " (" + r.Difficulty.ToString("0") + "/10)" + (r.Why.Count > 0 ? " — " + string.Join(", ", r.Why.Distinct()) : "") + ".");
            mood = Reaction(r);
            return string.Join("\n", parts);
        }

        /// <summary>How Hataba reacts to an X-ray.</summary>
        public static HatabaMood Reaction(AiReport r)
        {
            if (r == null) return HatabaMood.Idle;
            if (r.Findings.Any(f => f.Kind == "lesion")) return HatabaMood.Shock;
            if (r.Level == "Tricky") return HatabaMood.Sweat;
            if (r.Findings.Any(f => f.Kind == "endo" && f.Gap > Assistant.Mem.ShortMm) || r.Findings.Any(f => f.Kind == "void" || f.Kind == "overhang")) return HatabaMood.Alert;
            var endo = r.Findings.Where(f => f.Kind == "endo").ToList();
            if (endo.Count > 0 && endo.All(f => f.HasApex && f.Gap >= 0.3 && f.Gap <= Assistant.Mem.ShortMm)) return HatabaMood.Party;
            return r.Level == "Moderate" ? HatabaMood.Think : HatabaMood.Happy;
        }

        static string HowTo(string t)
        {
            var map = new[]
            {
                new[] { " density| d1| bone", "D + drag a box: D1–D5 density" }, new[] { " measure| ruler| mm", "M: measure a straight line in mm" },
                new[] { " canal| curved", "K: measure a curved canal (double-click to finish)" }, new[] { " angle", "A: measure an angle" },
                new[] { " invert| negative", "I: invert" }, new[] { " rotate| turn", "R / Shift+R: rotate" }, new[] { " flip| mirror", "H: flip" },
                new[] { " label| tooth| teeth", "T: label the teeth" }, new[] { " zoom", "Z or the mouse wheel: zoom · F: fit" },
                new[] { " loupe| magnif", "L: magnifier" }, new[] { " chair| unit| screen", "F9: welcome on the unit screen · U: send this X-ray there" },
                new[] { " phone| share", "P: send to a phone with a QR code" }, new[] { " print", "Ctrl+P: print" }, new[] { " copy", "Ctrl+C: copy the X-ray" },
                new[] { " delete| remove", "Delete: remove this X-ray (it can be restored)" }, new[] { " shortcut| keys| keyboard", "F1 shows every shortcut." },
                new[] { " sharpen| crisp| natural|style", "1 / 2 / 3: Original, Natural, Crisp" },
            };
            if (!(t.Contains(" how") || t.Contains(" shortcut") || t.Contains(" key") || t.Contains(" ازاي"))) return null;
            foreach (var m in map) if (m[0].Split('|').Any(w => t.Contains(w))) return m[1];
            return null;
        }

        static string Help()
        {
            return (OnlineBrain.Ready ? "My online brain is on: anything I don't know goes to it, and \"online: read this X-ray\" asks it directly.\n" : "") + "I understand things like:\n• what do you see? · how hard is it? · apex length?\n• this is lower right  (I learn from it)\n• the lesion is wrong · the filling is fine  (I learn)\n• remember: … · notes · call me …\n• teach: question = answer\n• style game boy · wear sunglasses · weather\n• jump · spin · walk · dance · hide · joke · let's play · super hataba · x o\n• how do I measure?\n• what does caries look like? · what looks like a periapical lesion? · your book";
        }

        static string Key(string s) { return Regex.Replace(Store.Norm(s ?? "").ToLowerInvariant(), @"[^\p{L}\p{N} ]", "").Trim(); }
        static double Overlap(string a, string b)
        {
            var x = new HashSet<string>(a.Split(' ').Where(w => w.Length > 2)); var y = new HashSet<string>(b.Split(' ').Where(w => w.Length > 2));
            if (x.Count == 0 || y.Count == 0) return 0;
            return x.Intersect(y).Count() / (double)Math.Max(x.Count, y.Count);
        }
    }

    /// <summary>A retro chat window with Hataba.</summary>
    public class HatabaChat : Form
    {
        static readonly Font mono = new Font("Consolas", 10.5f, FontStyle.Bold);
        readonly RichTextBox log = new RichTextBox { ReadOnly = true, BorderStyle = BorderStyle.None, ScrollBars = RichTextBoxScrollBars.Vertical, Font = mono };
        readonly TextBox box = new TextBox { BorderStyle = BorderStyle.None, Font = mono };
        readonly Func<HatabaContext> ctx;
        readonly HatabaBuddy buddy;
        readonly PictureBox face = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom };
        static readonly Color ink = Color.FromArgb(38, 30, 28), paper = Color.FromArgb(255, 250, 232), green = Color.FromArgb(51, 96, 66), gold = Color.FromArgb(214, 176, 72);

        public HatabaChat(HatabaBuddy b, Func<HatabaContext> context)
        {
            buddy = b; ctx = context;
            Text = "Chat with Hataba · حطبة"; Font = mono; StartPosition = FormStartPosition.Manual; FormBorderStyle = FormBorderStyle.FixedToolWindow;
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(420, 460); BackColor = ink; ShowInTaskbar = false; KeyPreview = true;
            var head = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = green };
            face.SetBounds(10, 6, 44, 52); face.BackColor = green; SetFace(HatabaMood.Wave);
            var title = new Label { Text = "▶ HATABA · حطبة", ForeColor = gold, Font = new Font("Consolas", 12f, FontStyle.Bold), AutoSize = true, Location = new Point(62, 10), BackColor = green };
            var sub = new Label { Text = "offline · learns from you · type \"help\"", ForeColor = paper, Font = new Font("Consolas", 8.5f), AutoSize = true, Location = new Point(64, 36), BackColor = green };
            head.Controls.AddRange(new Control[] { face, title, sub });
            var inner = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4), BackColor = ink };
            log.Dock = DockStyle.Fill; log.BackColor = paper; log.ForeColor = ink;
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 40, BackColor = ink, Padding = new Padding(4, 4, 4, 4) };
            var send = new Button { Text = "SEND ▶", Dock = DockStyle.Right, Width = 90, FlatStyle = FlatStyle.Flat, BackColor = gold, ForeColor = ink, Font = mono };
            send.FlatAppearance.BorderSize = 0;
            var boxWrap = new Panel { Dock = DockStyle.Fill, BackColor = paper, Padding = new Padding(8, 8, 8, 4) };
            box.Dock = DockStyle.Fill; box.BackColor = paper; box.ForeColor = ink; boxWrap.Controls.Add(box);
            bottom.Controls.Add(boxWrap); bottom.Controls.Add(send);
            var logWrap = new Panel { Dock = DockStyle.Fill, BackColor = paper, Padding = new Padding(10, 8, 6, 8) };
            logWrap.Controls.Add(log);
            inner.Controls.Add(logWrap); inner.Controls.Add(bottom);
            Controls.Add(inner); Controls.Add(head);
            send.Click += (s, e) => Send();
            box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Send(); } };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Shown += (s, e) => box.Focus();
            Add("HATABA", "Ahlan! Ask me about this X-ray, correct me, or teach me something. Type \"help\" for ideas.");
        }

        public void PlaceNear(Form host)
        {
            var scr = Screen.FromControl(host).WorkingArea;
            int x = buddy.Left - Width + buddy.Width, y = buddy.Top - Height - 10;
            Location = new Point(Math.Max(scr.Left, Math.Min(scr.Right - Width, x)), Math.Max(scr.Top, Math.Min(scr.Bottom - Height, y)));
        }

        void SetFace(HatabaMood m)
        {
            var old = face.Image;
            var bmp = new Bitmap(HatabaArt.CW * 4, HatabaArt.CH * 4);
            using (var g = Graphics.FromImage(bmp)) HatabaArt.Draw(g, new RectangleF(0, 0, bmp.Width, bmp.Height), m, false, PointF.Empty, 0, 0, false, HatabaWardrobe.Now(m));
            face.Image = bmp; if (old != null) old.Dispose();
        }

        void Add(string who, string text)
        {
            log.SelectionStart = log.TextLength;
            log.SelectionColor = who == "YOU" ? Color.FromArgb(51, 96, 66) : Color.FromArgb(160, 110, 20);
            log.AppendText((log.TextLength > 0 ? "\n" : "") + who + " ▸ ");
            log.SelectionColor = ink;
            log.AppendText(text + "\n");
            log.ScrollToCaret();
        }

        /// <summary>Asks the online brain (Claude) in the background, with the X-ray when one is open.</summary>
        public void SendOnline(string q, bool echo = true)
        {
            if (echo) Add("YOU", q);
            if (!OnlineBrain.Ready) { Add("HATABA", "My online brain is off. Turn it on in Settings → Hataba and paste a key (Gemini's is free)."); return; }
            var c = ctx != null ? ctx() : null;
            Bitmap pic = null; string notes = null;
            try
            {
                if (c != null && c.Gray != null && c.Image != null) pic = ImageOps.ToBitmap(ImageOps.Render(c.Gray, c.Image), c.Image.Filter);
                if (c != null && c.Report != null) notes = string.Join("; ", c.Report.Findings.Select(f => f.Text)) + (c.Report.Jaw != "" ? "; looks like " + c.Report.Jaw + " " + c.Report.Side : "");
            }
            catch (Exception ex) { Log.Write("Online brain picture", ex); }
            Add("HATABA", pic != null ? "Let me think about this X-ray online… 🧠" : "Thinking online… 🧠");
            SetFace(HatabaMood.Think); buddy.React(HatabaMood.Think);
            System.Threading.Tasks.Task.Run(() =>
            {
                string a = OnlineBrain.Ask(q, pic, notes);
                if (pic != null) pic.Dispose();
                try { if (!IsDisposed) BeginInvoke((Action)(() => { Add("HATABA ☁", a); SetFace(HatabaMood.Happy); buddy.React(HatabaMood.Happy); })); } catch { }
            });
        }

        void Send()
        {
            string q = box.Text.Trim(); if (q == "") return;
            box.Clear();
            var online = System.Text.RegularExpressions.Regex.Match(q, @"^\s*(ask online|online|\?\?|اسأل)\s*:?\s*(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (online.Success) { Add("YOU", q); SendOnline(online.Groups[2].Value.Trim() == "" ? "Please read this X-ray." : online.Groups[2].Value.Trim(), false); return; }
            Add("YOU", q);
            HatabaMood mood; string a;
            try { HatabaBrain.Buddy = buddy; a = HatabaBrain.Reply(q, ctx != null ? ctx() : null, out mood); }
            catch (Exception ex) { Log.Write("Hataba chat", ex); a = "Oops, I got confused. Try again?"; mood = HatabaMood.Sweat; }
            if (a.StartsWith("Hmm, I didn't get that") && OnlineBrain.Ready) { SendOnline(q, false); return; }   // the offline brain doesn't know: ask the online one
            Add("HATABA", a);
            SetFace(mood);
            buddy.React(mood);
        }
    }
}
