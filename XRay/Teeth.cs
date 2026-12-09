using System;
using System.Collections.Generic;
using System.Linq;

namespace ElhattabXRay
{
    public class Slot
    {
        public string Label;
        public string Teeth;        // FDI numbers
        public bool Bitewing;
        public int Row, Col;        // place on the mount (patient's right on the left, as seen from the front)
        public Slot(string label, string teeth, int row, int col, bool bw = false) { Label = label; Teeth = teeth; Row = row; Col = col; Bitewing = bw; }
    }

    public class Template
    {
        public string Id, Name;
        public int Rows, Cols;
        public List<Slot> Slots = new List<Slot>();
    }

    /// <summary>FDI tooth numbers, series templates and the automatic orientation of new X-rays.</summary>
    public static class Teeth
    {
        public static readonly List<Template> Templates = Build();

        static List<Template> Build()
        {
            var bw2 = new Template { Id = "BW2", Name = "Bitewings (2)", Rows = 1, Cols = 2 };
            bw2.Slots.Add(new Slot("Right bitewing", "16 15 14 46 45 44", 0, 0, true));
            bw2.Slots.Add(new Slot("Left bitewing", "24 25 26 34 35 36", 0, 1, true));

            var bw4 = new Template { Id = "BW4", Name = "Bitewings (4)", Rows = 1, Cols = 4 };
            bw4.Slots.Add(new Slot("Right molar BW", "17 16 47 46", 0, 0, true));
            bw4.Slots.Add(new Slot("Right premolar BW", "15 14 45 44", 0, 1, true));
            bw4.Slots.Add(new Slot("Left premolar BW", "24 25 34 35", 0, 2, true));
            bw4.Slots.Add(new Slot("Left molar BW", "26 27 36 37", 0, 3, true));

            var fmx = new Template { Id = "FMX18", Name = "Full mouth (18)", Rows = 3, Cols = 7 };
            fmx.Slots.Add(new Slot("UR molars", "18 17 16", 0, 0));
            fmx.Slots.Add(new Slot("UR premolars", "15 14", 0, 1));
            fmx.Slots.Add(new Slot("UR canine", "13", 0, 2));
            fmx.Slots.Add(new Slot("Upper incisors", "12 11 21 22", 0, 3));
            fmx.Slots.Add(new Slot("UL canine", "23", 0, 4));
            fmx.Slots.Add(new Slot("UL premolars", "24 25", 0, 5));
            fmx.Slots.Add(new Slot("UL molars", "26 27 28", 0, 6));
            fmx.Slots.Add(new Slot("Right molar BW", "17 16 47 46", 1, 1, true));
            fmx.Slots.Add(new Slot("Right premolar BW", "15 14 45 44", 1, 2, true));
            fmx.Slots.Add(new Slot("Left premolar BW", "24 25 34 35", 1, 4, true));
            fmx.Slots.Add(new Slot("Left molar BW", "26 27 36 37", 1, 5, true));
            fmx.Slots.Add(new Slot("LR molars", "48 47 46", 2, 0));
            fmx.Slots.Add(new Slot("LR premolars", "45 44", 2, 1));
            fmx.Slots.Add(new Slot("LR canine", "43", 2, 2));
            fmx.Slots.Add(new Slot("Lower incisors", "42 41 31 32", 2, 3));
            fmx.Slots.Add(new Slot("LL canine", "33", 2, 4));
            fmx.Slots.Add(new Slot("LL premolars", "34 35", 2, 5));
            fmx.Slots.Add(new Slot("LL molars", "36 37 38", 2, 6));

            return new List<Template> { bw2, bw4, fmx };
        }

        public static Template Get(string id) { return Templates.FirstOrDefault(t => t.Id == id); }

        public static List<int> Parse(string teeth)
        {
            var list = new List<int>();
            foreach (var part in (teeth ?? "").Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int n; if (int.TryParse(part, out n) && IsTooth(n) && !list.Contains(n)) list.Add(n);
            }
            return list;
        }

        public static bool IsTooth(int n)
        {
            int q = n / 10, t = n % 10;
            return ((q >= 1 && q <= 4) && t >= 1 && t <= 8) || ((q >= 5 && q <= 8) && t >= 1 && t <= 5);
        }

        static int Quadrant(int n) { int q = n / 10; return q > 4 ? q - 4 : q; }
        public static bool IsUpper(int n) { int q = Quadrant(n); return q == 1 || q == 2; }
        public static bool IsLeft(int n) { int q = Quadrant(n); return q == 2 || q == 3; }

        public static string Describe(string teeth)
        {
            var t = Parse(teeth);
            return t.Count == 0 ? "No tooth" : string.Join(" ", t);
        }

        // KP Dental stores teeth as chart positions: u1..u16 across the upper arch and d1..d16 across the lower,
        // from the patient's right to left (u1 = 18 ... u8 = 11, u9 = 21 ... u16 = 28; d1 = 48 ... d16 = 38).
        static readonly int[] KpUpper = { 18, 17, 16, 15, 14, 13, 12, 11, 21, 22, 23, 24, 25, 26, 27, 28 };
        static readonly int[] KpLower = { 48, 47, 46, 45, 44, 43, 42, 41, 31, 32, 33, 34, 35, 36, 37, 38 };

        static int KpPos(int fdi, bool mirror, out bool upper)
        {
            int q = fdi / 10, t = fdi % 10;
            if (q >= 5) { q -= 4; }                           // primary teeth sit under their permanent neighbours
            upper = q == 1 || q == 2;
            int pos = (q == 1 || q == 4) ? 9 - t : 8 + t;      // 1..16 from the patient's right
            return mirror ? 17 - pos : pos;
        }

        public static string ToKp(string teeth, bool mirror)
        {
            var parts = new List<string>();
            foreach (int n in Parse(teeth)) { bool up; int pos = KpPos(n, mirror, out up); if (pos >= 1 && pos <= 16) parts.Add((up ? "u" : "d") + pos); }
            return string.Join("_", parts.Distinct());
        }

        public static string FromKp(string loc, bool mirror)
        {
            var found = new List<int[]>();     // row (0 upper, 1 lower), position, FDI
            foreach (var part in (loc ?? "").Split(new[] { '_', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = part.Trim().ToLowerInvariant();
                if (p.Length < 2 || (p[0] != 'u' && p[0] != 'd')) continue;
                int pos; if (!int.TryParse(p.Substring(1), out pos) || pos < 1 || pos > 16) continue;
                if (mirror) pos = 17 - pos;
                int row = p[0] == 'u' ? 0 : 1;
                int fdi = (row == 0 ? KpUpper : KpLower)[pos - 1];
                if (!found.Any(f => f[2] == fdi)) found.Add(new[] { row, pos, fdi });
            }
            return string.Join(" ", found.OrderBy(f => f[0]).ThenBy(f => f[1]).Select(f => f[2]));
        }

        /// <summary>Rotation and mirroring for a new X-ray of these teeth, from the settings.</summary>
        public static void Orientation(string teeth, bool bitewing, Settings s, out int rotation, out bool flip)
        {
            rotation = 0; flip = false;
            var t = Parse(teeth);
            if (t.Count == 0) return;
            bool upper = t.Any(IsUpper), lower = t.Any(n => !IsUpper(n));
            if (bitewing || (upper && lower)) rotation = Settings.Norm(s.RotateBitewing);
            else rotation = Settings.Norm(upper ? s.RotateUpper : s.RotateLower);
            if (s.MirrorLeft && t.All(IsLeft)) flip = true;
        }
    }
}
