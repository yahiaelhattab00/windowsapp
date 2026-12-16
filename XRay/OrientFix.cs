using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ElhattabXRay
{
    /// <summary>
    /// Hataba fixing X-rays that come in turned, upside down or mirrored — like a dental X-ray technician would.
    /// One switch stops him (Settings → Hataba, his right-click menu, or telling him "stop fixing"), and every fix he
    /// makes can be undone (Ctrl+Z in the viewer, or "Undo my last fix" on his menu).
    /// </summary>
    public static class OrientFix
    {
        public class Fix { public string Id; public int OldRot, NewRot; public bool OldFlip, NewFlip; public string What = ""; public DateTime At; }

        // new X-rays whose turn check is already queued on the "Hataba turns" thread: the viewer doesn't run the same
        // (slow) check again on the window's thread while it waits, so a new X-ray opens at once
        static readonly HashSet<string> late = new HashSet<string>();
        public static void LateStart(string id) { if (id != null) lock (late) late.Add(id); }
        public static void LateEnd(string id) { if (id != null) lock (late) late.Remove(id); }
        public static bool LatePending(string id) { if (id == null) return false; lock (late) return late.Contains(id); }

        static readonly object gate = new object();
        static readonly Dictionary<string, Fix> fixes = new Dictionary<string, Fix>();
        static Fix last;

        /// <summary>Hataba may fix turned and mirrored X-rays (shared by every PC). Off: X-rays keep the turn from Settings only.</summary>
        public static bool On { get { var s = Settings.Current; return s == null || s.HatabaFixesXrays; } }

        /// <summary>The switch changed (from any window): buttons follow it.</summary>
        public static event Action Switched;

        public static void Set(bool on)
        {
            var s = Settings.Current; if (s == null || s.HatabaFixesXrays == on) return;
            s.HatabaFixesXrays = on; s.Save();
            Log.Write(on ? "Hataba may fix turned and mirrored X-rays again" : "Hataba stopped fixing turned and mirrored X-rays");
            var c = Switched; if (c != null) c();
        }

        /// <summary>One press (Ctrl+Shift+F, or the viewer's button): stop or restart his fixing, and he says which.</summary>
        public static void Toggle(System.Windows.Forms.Form where)
        {
            bool on = !On; Set(on);
            Hataba.Say(on ? "Back on it! I'll fix X-rays that come in turned or mirrored." : "Okay, I've stopped fixing X-rays. Press Ctrl+Shift+F to start me again.", on ? HatabaMood.Happy : HatabaMood.Idle, 6, where);
        }

        /// <summary>Words for a change: "turned it 90° clockwise and mirrored it".</summary>
        public static string Words(int oldRot, bool oldFlip, int newRot, bool newFlip)
        {
            var parts = new List<string>();
            // the same picture can be reached two ways; describe the turn as it looks on screen
            int turn = Settings.Norm(oldFlip ? oldRot - newRot : newRot - oldRot);
            if (turn == 180) parts.Add("turned it upside down");
            else if (turn == 90) parts.Add("turned it 90° to the right");
            else if (turn == 270) parts.Add("turned it 90° to the left");
            if (oldFlip != newFlip) parts.Add("mirrored it");
            return parts.Count == 0 ? "" : string.Join(" and ", parts);
        }

        /// <summary>Remembers a fix Hataba made to a new X-ray, so it can be undone.</summary>
        public static void Note(XImage x, int oldRot, bool oldFlip, string why)
        {
            if (x == null) return;
            if (Settings.Norm(oldRot) == Settings.Norm(x.Rotation) && oldFlip == x.FlipH) return;
            var f = new Fix { Id = x.Id, OldRot = Settings.Norm(oldRot), OldFlip = oldFlip, NewRot = Settings.Norm(x.Rotation), NewFlip = x.FlipH, At = DateTime.Now };
            f.What = Words(f.OldRot, f.OldFlip, f.NewRot, f.NewFlip);
            lock (gate) { fixes[x.Id] = f; last = f; if (fixes.Count > 300) foreach (var k in fixes.Values.OrderBy(v => v.At).Take(100).Select(v => v.Id).ToList()) fixes.Remove(k); }
            Log.Write("Hataba " + f.What + " (" + why + ")");
            MarkChecked(x.Id);
        }

        /// <summary>The fix Hataba made to this X-ray, if it's still showing that way.</summary>
        public static Fix Pending(XImage x)
        {
            if (x == null) return null;
            Fix f; lock (gate) if (!fixes.TryGetValue(x.Id, out f)) return null;
            if (Settings.Norm(x.Rotation) != f.NewRot || x.FlipH != f.NewFlip) { lock (gate) fixes.Remove(x.Id); return null; }   // the doctor turned it since
            return f;
        }

        /// <summary>The newest fix still showing, for his menu.</summary>
        public static Fix Last
        {
            get
            {
                Fix f; lock (gate) f = last;
                if (f == null) return null;
                var x = Store.GetImage(f.Id);
                return Pending(x) != null ? f : null;
            }
        }

        /// <summary>Puts the X-ray back the way it was before Hataba's fix. The caller saves the X-ray (viewer) or this does (elsewhere).</summary>
        public static bool Undo(XImage x, bool save)
        {
            var f = Pending(x); if (f == null) return false;
            x.Rotation = f.OldRot; x.FlipH = f.OldFlip;
            lock (gate) { fixes.Remove(x.Id); if (last == f) last = null; }
            MarkChecked(x.Id);   // he won't fix it again when it's opened
            var s = Settings.Current; if (s != null) { s.HatabaFixUndos++; s.Save(); }
            if (save) Store.Update(x);
            Log.Write("Hataba's fix was undone for " + x.Id);
            return true;
        }

        public static bool UndoLast()
        {
            var f = Last; if (f == null) return false;
            var x = Store.GetImage(f.Id);
            return x != null && Undo(x, true);
        }

        /// <summary>
        /// Which way an X-ray should go, as a dental X-ray technician would put it up. raw: the picture as the sensor gave it.
        /// rot/flip start as the turn from Settings. why: what Hataba found himself ("" = nothing, only the Settings turn).
        /// unsure: why he couldn't decide ("" when he could).
        /// No tooth chosen: his trained brain, then the turns the doctor taught him, then upper/lower from the doctor's
        /// labels plus which way the crowns point. Tooth chosen: which way the crowns point, then his brain for mirrors.
        /// </summary>
        public static void Decide(GrayImage raw, string teeth, bool bitewing, Settings s, out int rot, out bool flip, out string why, out string unsure, string id = null)
        {
            teeth = teeth ?? "";
            Teeth.Orientation(teeth, bitewing, s, out rot, out flip);
            int baseRot = rot; bool baseFlip = flip;
            why = ""; unsure = "";
            if (raw == null || bitewing) return;
            string how; char side = CrownFinder.FindSide(raw, out how);
            Think(raw, teeth, side, how, id, baseRot, ref rot, ref flip, ref why, ref unsure);
            // a periapical is always read with the crowns at the top or the bottom, never lying sideways
            if (why != "" && !Upright(side, baseRot, rot))
            {
                Log.Write("Hataba dropped a turn that would leave the teeth sideways (" + why + "; " + how + ")");
                rot = baseRot; flip = baseFlip; why = "";
                unsure = "I can't see which way the teeth point on this one";
            }
            char was = side == '?' ? '?' : CrownFinder.After(side, baseRot, false);
            if (why != "" && (was == 'L' || was == 'R')) why = Stood + why;   // teeth lying sideways: he stands them up without asking
            Log.Write("Hataba's check: crowns " + side + " (" + how + "), turn " + rot + (why != "" ? " — " + why : unsure != "" ? " — " + unsure : ""));
        }

        /// <summary>After this turn the crowns are at the top or the bottom. When he can't see where the crowns are,
        /// he never turns it a quarter turn from how it is (that could lay the teeth sideways).</summary>
        public static bool Upright(char side, int fromRot, int rot)
        {
            if (side == '?') return Settings.Norm(rot - fromRot) % 180 == 0;
            char c = CrownFinder.After(side, rot, false);
            return c == 'T' || c == 'B';
        }

        static void Think(GrayImage raw, string teeth, char side, string how, string id, int baseRot, ref int rot, ref bool flip, ref string why, ref string unsure)
        {
            int r;
            string word = side == 'R' ? "on the right" : side == 'L' ? "on the left" : side == 'T' ? "at the top" : side == 'B' ? "at the bottom" : "not clear";
            if (teeth == "")
            {
                // what the doctor taught on this very X-ray comes first
                string tj, ts;
                if (Assistant.TaughtJawSide(id, out tj, out ts) && tj != "" && CrownFinder.Rotation(tj == "Upper", side, out r))
                { rot = r; flip = false; why = "crowns turned to face the bite (you told me it's the " + tj.ToLower() + " jaw)"; return; }
                int bt = Brain.TurnFor(raw);
                if (bt >= 0) { rot = bt; flip = false; why = "brain turned it " + bt + "°" + Guess; return; }
                // With no tooth chosen he only guesses upper or lower, and a wrong guess turns a good X-ray upside down.
                // So when the crowns already point up or down he leaves it alone: he only fixes X-rays lying sideways.
                char now = side == '?' ? '?' : CrownFinder.After(side, baseRot, false);
                if (now == 'T' || now == 'B')
                {
                    Log.Write("Hataba left an X-ray as it is: crowns already " + (now == 'T' ? "at the top" : "at the bottom") + " (" + how + "), no tooth chosen");
                    return;
                }
                if (now == '?') { unsure = "I can't see which way the teeth point on this one"; Log.Write("Hataba left an X-ray as it is: crowns not clear (" + how + "), no tooth chosen"); return; }
                bool f; double sure;
                if (Assistant.PredictTurn(raw, out r, out f, out sure) && Upright(side, baseRot, r)) { rot = r; flip = f; why = "turned like X-rays the doctor turned (" + Math.Round(sure * 100) + "% sure)" + Guess; return; }
                double js; string jaw = Assistant.GuessJaw(raw, out js);
                if (jaw != "" && CrownFinder.Rotation(jaw == "Upper", side, out r))
                {
                    rot = r; flip = false;
                    why = "crowns turned to face the bite (looks like the " + jaw.ToLower() + " jaw, " + Math.Round(js * 100) + "% sure)" + Guess;
                    return;
                }
                // lying sideways and he can't tell upper from lower: stand it up anyway (lower jaw, crowns up);
                // the doctor gets a Flip button in case it's the upper jaw, and Hataba learns from it
                if (CrownFinder.Rotation(false, side, out r)) { rot = r; flip = false; why = "crowns up, like a lower X-ray" + Guess; return; }
                unsure = "I can't see which way the teeth point on this one";
                Log.Write("Hataba left an X-ray as it is: crowns " + word + " (" + how + "), jaw not known");
                return;
            }
            bool found = CrownFinder.Rotation(teeth, side, out r);
            if (found) { rot = r; why = "crowns turned to face the bite"; }
            Log.Write("Crowns " + word + " (" + how + ") for teeth " + teeth + ": turned " + rot + "°");
            CheckWithBrain(raw, teeth, found, ref rot, ref flip, ref why);
            if (why == "") unsure = "I can't see which way the crowns point on this one";
        }

        // ------------------------------------------------------------------ suggestions: he shows the turn, the doctor says right or wrong
        public class Suggestion { public string Id, Why = "", What = ""; public int FromRot, Rot; public bool FromFlip, Flip; public bool Applied; }

        /// <summary>Marks in why: he stood up teeth that were lying sideways (no asking), and the jaw was his guess.</summary>
        public const string Stood = "stood the teeth up: ", Guess = " (my guess)";
        public static bool StoodUp(string why) { return why != null && why.StartsWith(Stood); }

        /// <summary>Whether this turn waits for the doctor's right / wrong. Teeth lying sideways are always stood up right away.</summary>
        public static bool AsksAbout(string why) { return AsksFirst && !StoodUp(why) && !(why ?? "").StartsWith(Again); }
        /// <summary>Mark in why: the doctor's own turn repeated (same tooth, same visit) — done without asking.</summary>
        public const string Again = "visit: ";

        /// <summary>After he turned an X-ray himself: remembers it for Undo, and when he stood sideways teeth up with a guessed jaw,
        /// asks the doctor whether it's the right way up (Flip turns it over and he learns).</summary>
        public static void Did(XImage x, int oldRot, bool oldFlip, string why)
        {
            if (x == null) return;
            Note(x, oldRot, oldFlip, why);
            if (!StoodUp(why) || why.IndexOf(Guess, StringComparison.Ordinal) < 0) return;
            var g = new Suggestion { Id = x.Id, FromRot = Settings.Norm(x.Rotation), FromFlip = x.FlipH, Rot = Settings.Norm(x.Rotation + 180), Flip = x.FlipH, Why = why, Applied = true, What = "stood it up" };
            lock (gate) { suggestions[x.Id] = g; if (suggestions.Count > 300) suggestions.Remove(suggestions.Keys.First()); }
        }
        static readonly Dictionary<string, Suggestion> suggestions = new Dictionary<string, Suggestion>();

        /// <summary>Hataba suggests the turn and waits for the doctor's right / wrong (shared, on by default).</summary>
        public static bool AsksFirst { get { var s = Settings.Current; return s == null || s.HatabaAsksFirst; } }

        /// <summary>Remembers Hataba's suggested turn for an X-ray that is still as it came in.</summary>
        public static Suggestion Suggest(XImage x, int rot, bool flip, string why)
        {
            if (x == null) return null;
            rot = Settings.Norm(rot);
            if (rot == Settings.Norm(x.Rotation) && flip == x.FlipH) return null;
            var g = new Suggestion { Id = x.Id, FromRot = Settings.Norm(x.Rotation), FromFlip = x.FlipH, Rot = rot, Flip = flip, Why = why ?? "" };
            g.What = Words(g.FromRot, g.FromFlip, g.Rot, g.Flip);
            lock (gate) { suggestions[x.Id] = g; if (suggestions.Count > 300) suggestions.Remove(suggestions.Keys.First()); }
            Log.Write("Hataba suggests: " + g.What + " (" + g.Why + ")");
            return g;
        }

        /// <summary>His suggestion for this X-ray, while it is still the way it was when he made it.</summary>
        public static Suggestion SuggestionFor(XImage x)
        {
            if (x == null) return null;
            Suggestion g; lock (gate) if (!suggestions.TryGetValue(x.Id, out g)) return null;
            if (Settings.Norm(x.Rotation) != g.FromRot || x.FlipH != g.FromFlip) { lock (gate) suggestions.Remove(x.Id); return null; }
            return g;
        }

        /// <summary>The doctor's answer. Right: the X-ray is turned that way and he learns it was the right way.
        /// Wrong: it stays as it is. Either way he won't ask about this X-ray again. The caller saves the X-ray.</summary>
        public static bool Answer(XImage x, bool right)
        {
            var g = SuggestionFor(x); if (g == null) return false;
            lock (gate) suggestions.Remove(x.Id);
            if (g.Applied) { if (!right) { x.Rotation = g.Rot; x.FlipH = g.Flip; } Brain.NoteHandTurn(x); }   // he already stood it up: Flip turns it over
            else if (right) { x.Rotation = g.Rot; x.FlipH = g.Flip; Brain.NoteHandTurn(x); }
            MarkChecked(x.Id);
            try { Assistant.Feedback(null, right); } catch { }
            var s = Settings.Current;
            if (s != null) { if (right) s.HatabaTurnsRight++; else s.HatabaTurnsWrong++; s.Save(); }
            Log.Write("Hataba's suggestion (" + g.What + ") was " + (right ? "right" : "wrong") + " for " + x.Id);
            return true;
        }

        // ------------------------------------------------------------------ X-rays already in the library, checked once
        static string CheckedFile { get { return Path.Combine(Brain.Dir, "checked-by-hataba.txt"); } }
        static HashSet<string> checkedIds; static DateTime checkedAt;

        /// <summary>Hataba already looked at this X-ray (or the doctor undid his fix), so he leaves it alone.</summary>
        public static bool WasChecked(string id)
        {
            if (string.IsNullOrEmpty(id)) return true;
            lock (gate)
            {
                if (checkedIds == null || (DateTime.Now - checkedAt).TotalSeconds > 60)
                {
                    checkedIds = new HashSet<string>();
                    try { if (File.Exists(CheckedFile)) foreach (var l in File.ReadAllLines(CheckedFile)) if (l.Trim() != "") checkedIds.Add(l.Trim()); } catch { }
                    checkedAt = DateTime.Now;
                }
                return checkedIds.Contains(id);
            }
        }

        public static void MarkChecked(string id)
        {
            if (string.IsNullOrEmpty(id) || WasChecked(id)) return;
            lock (gate)
            {
                checkedIds.Add(id);
                try { File.AppendAllText(CheckedFile, id + "\n"); } catch (Exception ex) { Log.Write("Could not note a checked X-ray", ex); }
            }
        }

        /// <summary>
        /// After the crowns check: asks Hataba's trained brain whether the X-ray, as it would be shown, still needs turning
        /// (only when the crowns check wasn't sure) or is mirrored (only when the tooth chosen tells the side).
        /// </summary>
        public static void CheckWithBrain(GrayImage raw, string teeth, bool crownsFound, ref int rot, ref bool flip, ref string why)
        {
            if (raw == null || !Brain.Ready) return;
            var r = Brain.Look(raw, rot, flip);
            if (!crownsFound && r.Turn > 0)
            {
                rot = Settings.Norm(flip ? rot - r.Turn : rot + r.Turn);   // the extra turn as seen on screen
                why = (why == "" ? "" : why + "; ") + "brain turned it " + r.Turn + "° (" + Math.Round(r.TurnSure * 100) + "% sure)";
                r = Brain.Look(raw, rot, flip);
            }
            string jaw, side; Assistant.JawSide(teeth, out jaw, out side);
            if (side == "" || r.Side == "" || r.Side == side) return;
            double acc = Brain.SideAccuracy;
            if (acc < 0.85 || r.SideSure < 0.8 * acc) return;   // only when he's good at this and sure this time
            flip = !flip;
            why = (why == "" ? "" : why + "; ") + "mirrored: the tooth chosen is on the " + side.ToLower() + " but the picture shows the " + r.Side.ToLower() + " (" + Math.Round(r.SideSure * 100) + "% sure)";
        }
    }
}
