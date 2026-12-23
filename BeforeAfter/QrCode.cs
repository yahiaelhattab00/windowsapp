using System;
using System.Collections.Generic;
using System.Text;

namespace ElhattabBeforeAfter
{
    /// <summary>Makes a QR code (byte mode, medium error correction, up to about 210 letters) as a grid of dark squares.</summary>
    public static class QrCode
    {
        // medium level, versions 1..10: error words per block, blocks in group 1, data words in each, blocks in group 2
        static readonly int[,] T = { { 10, 1, 16, 0 }, { 16, 1, 28, 0 }, { 26, 1, 44, 0 }, { 18, 2, 32, 0 }, { 24, 2, 43, 0 }, { 16, 4, 27, 0 }, { 18, 4, 31, 0 }, { 22, 2, 38, 2 }, { 22, 3, 36, 2 }, { 26, 4, 43, 1 } };
        static readonly int[][] Align = { new int[0], new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 }, new[] { 6, 34 }, new[] { 6, 22, 38 }, new[] { 6, 24, 42 }, new[] { 6, 26, 46 }, new[] { 6, 28, 50 } };

        public static bool[,] Make(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text ?? "");
            int v = 0, cap = 0;
            for (int i = 1; i <= 10; i++)
            {
                cap = T[i - 1, 1] * T[i - 1, 2] + T[i - 1, 3] * (T[i - 1, 2] + 1);
                if (4 + (i < 10 ? 8 : 16) + bytes.Length * 8 <= cap * 8) { v = i; break; }
            }
            if (v == 0) throw new ArgumentException("That link is too long for the QR code.");

            var bits = new List<bool>();
            Action<int, int> add = (val, n) => { for (int i = n - 1; i >= 0; i--) bits.Add(((val >> i) & 1) == 1); };
            add(4, 4); add(bytes.Length, v < 10 ? 8 : 16); foreach (var b in bytes) add(b, 8);
            add(0, Math.Min(4, cap * 8 - bits.Count)); while (bits.Count % 8 != 0) bits.Add(false);
            for (int pad = 0xEC; bits.Count < cap * 8; pad ^= 0xEC ^ 0x11) add(pad, 8);
            var data = new byte[cap];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) data[i / 8] |= (byte)(0x80 >> (i % 8));

            // split in blocks, add error words, interleave
            int ecc = T[v - 1, 0], g1 = T[v - 1, 1], w1 = T[v - 1, 2], g2 = T[v - 1, 3], blocks = g1 + g2;
            var gen = Generator(ecc); var dat = new List<byte[]>(); var err = new List<byte[]>(); int at = 0;
            for (int i = 0; i < blocks; i++)
            {
                var d = new byte[i < g1 ? w1 : w1 + 1]; Array.Copy(data, at, d, 0, d.Length); at += d.Length;
                dat.Add(d); err.Add(Remainder(d, gen));
            }
            var all = new List<byte>();
            for (int i = 0; i <= w1; i++) foreach (var d in dat) if (i < d.Length) all.Add(d[i]);
            for (int i = 0; i < ecc; i++) foreach (var e in err) all.Add(e[i]);

            int size = 17 + 4 * v; bool[,] best = null; int bestScore = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                var m = Draw(v, size, all, mask); int sc = Score(m, size);
                if (sc < bestScore) { bestScore = sc; best = m; }
            }
            return best;
        }

        static int Mul(int x, int y) { int z = 0; for (int i = 7; i >= 0; i--) { z = (z << 1) ^ ((z >> 7) * 0x11D); z ^= ((y >> i) & 1) * x; } return z & 0xFF; }
        static byte[] Generator(int n)
        {
            var r = new byte[n]; r[n - 1] = 1; int root = 1;
            for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) { r[j] = (byte)Mul(r[j], root); if (j + 1 < n) r[j] ^= r[j + 1]; } root = Mul(root, 2); }
            return r;
        }
        static byte[] Remainder(byte[] d, byte[] g)
        {
            var r = new byte[g.Length];
            foreach (var b in d) { int f = b ^ r[0]; Array.Copy(r, 1, r, 0, r.Length - 1); r[r.Length - 1] = 0; for (int i = 0; i < r.Length; i++) r[i] ^= (byte)Mul(g[i], f); }
            return r;
        }

        static bool[,] Draw(int v, int n, List<byte> words, int mask)
        {
            var m = new bool[n, n]; var fix = new bool[n, n];   // [row, column]
            Action<int, int, bool> set = (r, c, on) => { m[r, c] = on; fix[r, c] = true; };
            for (int i = 0; i < n; i++) { set(6, i, i % 2 == 0); set(i, 6, i % 2 == 0); }
            foreach (var p in new[] { new[] { 3, 3 }, new[] { 3, n - 4 }, new[] { n - 4, 3 } })
                for (int y = -4; y <= 4; y++) for (int x = -4; x <= 4; x++)
                    { int r = p[0] + y, c = p[1] + x, d = Math.Max(Math.Abs(x), Math.Abs(y)); if (r >= 0 && r < n && c >= 0 && c < n) set(r, c, d != 2 && d != 4); }
            var a = Align[v - 1];
            for (int i = 0; i < a.Length; i++) for (int j = 0; j < a.Length; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == a.Length - 1) || (i == a.Length - 1 && j == 0)) continue;
                    for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++) set(a[i] + y, a[j] + x, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
                }
            // format: medium level (00) + mask
            int f = mask, rem = f; for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int fb = ((f << 10) | rem) ^ 0x5412; Func<int, bool> bit = i => ((fb >> i) & 1) == 1;
            for (int i = 0; i <= 5; i++) set(i, 8, bit(i));
            set(7, 8, bit(6)); set(8, 8, bit(7)); set(8, 7, bit(8)); for (int i = 9; i < 15; i++) set(8, 14 - i, bit(i));
            for (int i = 0; i < 8; i++) set(8, n - 1 - i, bit(i)); for (int i = 8; i < 15; i++) set(n - 15 + i, 8, bit(i));
            set(n - 8, 8, true);
            if (v >= 7)
            {
                int q = v; for (int i = 0; i < 12; i++) q = (q << 1) ^ ((q >> 11) * 0x1F25);
                int vb = (v << 12) | q;
                for (int i = 0; i < 18; i++) { bool on = ((vb >> i) & 1) == 1; int x = n - 11 + i % 3, y = i / 3; set(y, x, on); set(x, y, on); }
            }
            int k = 0;
            for (int right = n - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int s = 0; s < n; s++) for (int j = 0; j < 2; j++)
                    {
                        int c = right - j; bool up = ((right + 1) & 2) == 0; int r = up ? n - 1 - s : s;
                        if (fix[r, c]) continue;
                        bool on = k < words.Count * 8 && ((words[k / 8] >> (7 - k % 8)) & 1) == 1; k++;
                        bool inv = false;
                        switch (mask)
                        {
                            case 0: inv = (c + r) % 2 == 0; break; case 1: inv = r % 2 == 0; break; case 2: inv = c % 3 == 0; break; case 3: inv = (c + r) % 3 == 0; break;
                            case 4: inv = (c / 3 + r / 2) % 2 == 0; break; case 5: inv = c * r % 2 + c * r % 3 == 0; break; case 6: inv = (c * r % 2 + c * r % 3) % 2 == 0; break; case 7: inv = ((c + r) % 2 + c * r % 3) % 2 == 0; break;
                        }
                        m[r, c] = on ^ inv;
                    }
            }
            return m;
        }

        static int Score(bool[,] m, int n)
        {
            int p = 0, dark = 0;
            for (int d = 0; d < 2; d++) for (int i = 0; i < n; i++)
                {
                    int run = 0; bool prev = false; int hist = 0;
                    for (int j = 0; j < n; j++)
                    {
                        bool v = d == 0 ? m[i, j] : m[j, i];
                        if (j > 0 && v == prev) { run++; if (run == 5) p += 3; else if (run > 5) p++; } else run = 1;
                        prev = v; hist = ((hist << 1) | (v ? 1 : 0)) & 0x7FF; if (j >= 10 && (hist == 0x5D0 || hist == 0x05D)) p += 40;
                        if (d == 0 && v) dark++;
                    }
                }
            for (int r = 0; r < n - 1; r++) for (int c = 0; c < n - 1; c++) if (m[r, c] == m[r, c + 1] && m[r, c] == m[r + 1, c] && m[r, c] == m[r + 1, c + 1]) p += 3;
            return p + (int)(Math.Abs(dark * 100.0 / (n * n) - 50) / 5) * 10;
        }
    }
}
