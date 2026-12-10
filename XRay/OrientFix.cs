using System;
using System.Collections.Generic;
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
