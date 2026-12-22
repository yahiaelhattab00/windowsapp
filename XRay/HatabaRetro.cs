using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>The retro look of what Hataba says: pixel letters, thick boxes, square buttons.</summary>
    public static class Retro
    {
        public static readonly Color Ink = Color.FromArgb(38, 30, 28), Paper = Color.FromArgb(255, 250, 240),
            Grey = Color.FromArgb(205, 195, 182), Go = Color.FromArgb(65, 171, 82), Green = Color.FromArgb(51, 96, 66);

        // 5 x 7 pixel letters, one byte per row; narrow ones give their width
        static readonly Dictionary<char, byte[]> glyphs = Read(
            "A0E11111F111111 B1E11111E11111E C0E11101010110E D1E11111111111E E1F10101E10101F F1F10101E101010 G0E11101711110E H1111111F111111 I07020202020207 " +
            "J0101010111110E K11121418141211 L1010101010101F M111B1515111111 N11191513111111 O0E11111111110E P1E11111E101010 Q0E11111115120D R1E11111E141211 " +
            "S0F10100E01011E T1F040404040404 U1111111111110E V11111111110A04 W111111151515" + "0A X11110A040A1111 Y11110A04040404 Z1F01020408101F " +
            "00E11131519110E 1040C040404040E 20E11010608101F 31E01010E01011E 402060A121F0202 51F101E0101110E 60E10101E11110E 71F010204040404 80E11110E11110E 90E11110F01010E " +
            ":00010100010100 !01010101010001 ?0E110106040004 .00000000000001 -00000007000000 '01010000000000");
        static Dictionary<char, byte[]> Read(string s)
        {
            var d = new Dictionary<char, byte[]>();
            foreach (var w in s.Split(' ')) d[w[0]] = Enumerable.Range(0, 7).Select(i => Convert.ToByte(w.Substring(1 + i * 2, 2), 16)).ToArray();
            return d;
        }
        static int W(char c) { return c == ' ' ? 3 : c == 'I' || c == '-' ? 3 : c == ':' || c == '!' || c == '.' || c == '\'' ? 1 : 5; }
        public static int Width(string s, int px) { return Math.Max(0, s.Sum(c => W(c) + 1) - 1) * px; }

        /// <summary>Pixel letters (capitals, digits and : ! ? . - '), with an optional hard shadow.</summary>
        public static void Text(Graphics g, string s, int x, int y, int px, Color c, Color? shadow = null)
        {
            if (shadow.HasValue) Text(g, s, x + Math.Max(1, px * 3 / 4), y + Math.Max(1, px * 3 / 4), px, shadow.Value);
            using (var b = new SolidBrush(c))
                foreach (char ch in s.ToUpperInvariant())
                {
                    byte[] rows; int w = W(ch);
                    if (glyphs.TryGetValue(ch, out rows))
                        for (int r = 0; r < 7; r++) for (int i = 0; i < w; i++) if ((rows[r] >> (w - 1 - i) & 1) != 0) g.FillRectangle(b, x + i * px, y + r * px, px, px);
                    x += (w + 1) * px;
                }
        }
        public static void Fill(Graphics g, Color c, Rectangle r) { using (var b = new SolidBrush(c)) g.FillRectangle(b, r); }

        public static void Button(Graphics g, Rectangle r, string text, Font f, Color back, Color fore, int bd)
        {
            var sh = r; sh.Offset(Math.Max(1, bd * 2 / 3), bd); Fill(g, Ink, sh); Fill(g, Ink, r); r.Inflate(-bd, -bd); Fill(g, back, r);
            TextRenderer.DrawText(g, text, f, r, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }
}
