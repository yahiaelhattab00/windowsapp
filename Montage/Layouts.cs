using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ElhattabMontage
{
    /// <summary>A layout is a tree of splits. A split puts its children side by side (Across)
    /// or on top of each other (Down), sized by weight. Leaves are numbered in reading order.</summary>
    public abstract class LNode
    {
        public abstract int Count { get; }
        public abstract string Key { get; }
    }

    public sealed class LLeaf : LNode
    {
        public override int Count { get { return 1; } }
        public override string Key { get { return "o"; } }
    }

    public sealed class LSplit : LNode
    {
        public bool Across;                       // true: children left to right; false: top to bottom
        public readonly List<LNode> Kids = new List<LNode>();
        public readonly List<float> Weights = new List<float>();

        public override int Count { get { return Kids.Sum(k => k.Count); } }
        public override string Key
        {
            get { return (Across ? "A(" : "D(") + string.Join(",", Kids.Select((k, i) => k.Key + ":" + Weights[i].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))) + ")"; }
        }
    }

    public sealed class Layout
    {
        public string Name;
        public LNode Root;
        public int Count { get { return Root.Count; } }
        public string Key { get { return Root.Key; } }

        /// <summary>Cell rectangles inside <paramref name="area"/>, in reading order.</summary>
        public RectangleF[] Place(RectangleF area, float gap)
        {
            var list = new List<RectangleF>();
            Place(Root, area, gap, list);
            return list.ToArray();
        }

        static void Place(LNode n, RectangleF r, float gap, List<RectangleF> outList)
        {
            var s = n as LSplit;
            if (s == null) { outList.Add(r); return; }
            float total = s.Weights.Sum();
            float avail = (s.Across ? r.Width : r.Height) - gap * (s.Kids.Count - 1);
            if (avail < 1) avail = 1;
            float pos = s.Across ? r.X : r.Y;
            for (int i = 0; i < s.Kids.Count; i++)
            {
                float len = avail * s.Weights[i] / total;
                var kr = s.Across ? new RectangleF(pos, r.Y, len, r.Height) : new RectangleF(r.X, pos, r.Width, len);
                Place(s.Kids[i], kr, gap, outList);
                pos += len + gap;
            }
        }
    }

    public static class Layouts
    {
        static readonly Dictionary<int, List<Layout>> Cache = new Dictionary<int, List<Layout>>();

        public static List<Layout> For(int n)
        {
            n = Math.Max(1, Math.Min(12, n));
            List<Layout> l;
            if (!Cache.TryGetValue(n, out l)) { l = Build(n); Cache[n] = l; }
            return l;
        }

        public static Layout Find(int n, string key)
        {
            return For(n).FirstOrDefault(x => x.Key == key);
        }

        // ---- building blocks ----
        static LNode Leaf() { return new LLeaf(); }

        static LSplit Split(bool across, IEnumerable<LNode> kids, IEnumerable<float> weights = null)
        {
            var s = new LSplit { Across = across };
            s.Kids.AddRange(kids);
            if (weights == null) s.Weights.AddRange(s.Kids.Select(k => 1f));
            else s.Weights.AddRange(weights);
            return s;
        }

        static LNode Line(bool across, int k)
        {
            if (k == 1) return Leaf();
            return Split(across, Enumerable.Range(0, k).Select(i => Leaf()));
        }

        /// <summary>Rows (or columns when transposed) holding the given numbers of photos.</summary>
        static LNode Lines(IList<int> parts, bool transposed)
        {
            if (parts.Count == 1) return Line(!transposed, parts[0]);
            return Split(transposed, parts.Select(p => Line(!transposed, p)));
        }

        /// <summary>k nearly equal parts of n; the bigger parts at the start or at the end.</summary>
        static List<int> Balanced(int n, int k, bool bigFirst)
        {
            int b = n / k, extra = n % k;
            var parts = new List<int>();
            for (int i = 0; i < k; i++) parts.Add(b + ((bigFirst ? i < extra : i >= k - extra) ? 1 : 0));
            return parts;
        }

        /// <summary>A neat block for "the rest" of the photos next to a big one.</summary>
        static LNode Block(int n, bool across)
        {
            if (n <= 4) return Line(across, n);
            int k = n <= 6 ? 2 : 3;
            return Lines(Balanced(n, k, true), across);
        }

        static List<Layout> Build(int n)
        {
            var result = new List<Layout>();
            var seen = new HashSet<string>();
            Action<string, LNode> add = (name, node) =>
            {
                if (node.Count != n) return;
                var lay = new Layout { Name = name, Root = node };
                if (seen.Add(lay.Key)) result.Add(lay);
            };

            if (n == 1) { add("Single", Leaf()); return result; }

            // even grids: the squarest first
            var grids = new List<Tuple<int, int>>();
            for (int r = 1; r <= n; r++)
                if (n % r == 0) { int c = n / r; if (r <= 6 && c <= 6) grids.Add(Tuple.Create(r, c)); }
            foreach (var g in grids.OrderBy(t => Math.Abs(t.Item1 - t.Item2)).ThenBy(t => t.Item1))
                add(g.Item1 + " × " + g.Item2, Lines(Enumerable.Repeat(g.Item2, g.Item1).ToList(), false));

            // one big photo and the rest
            if (n >= 2)
            {
                var rest = n - 1;
                float bw = rest <= 2 ? 1.6f : 2f;
                add("Big left", Split(true, new[] { Leaf(), Block(rest, false) }, new[] { bw, 1f }));
                add("Big top", Split(false, new[] { Leaf(), Block(rest, true) }, new[] { bw, 1f }));
                add("Big right", Split(true, new[] { Block(rest, false), Leaf() }, new[] { 1f, bw }));
                add("Big bottom", Split(false, new[] { Block(rest, true), Leaf() }, new[] { 1f, bw }));
            }

            // rows that are not all the same length
            for (int k = 2; k <= 4; k++)
            {
                if (n % k == 0 || n / k < 1) continue;
                if (Math.Ceiling(n / (double)k) > 5) continue;
                foreach (var bigFirst in new[] { true, false })
                {
                    var parts = Balanced(n, k, bigFirst);
                    string sum = " (" + string.Join("+", parts) + ")";
                    add(k + " rows" + sum, Lines(parts, false));
                    add(k + " columns" + sum, Lines(parts, true));
                }
            }

            // big photo in the middle with the rest on both sides
            if (n >= 3 && (n - 1) % 2 == 0)
            {
                int side = (n - 1) / 2;
                add("Big middle", Split(true, new[] { Line(false, side), Leaf(), Line(false, side) }, new[] { 1f, 2f, 1f }));
                add("Big middle, across", Split(false, new[] { Line(true, side), Leaf(), Line(true, side) }, new[] { 1f, 2f, 1f }));
            }

            // two big photos and the rest (before and after with the steps under them)
            if (n >= 4)
            {
                int rest = n - 2;
                add("Two big top", Split(false, new[] { Line(true, 2), Block(rest, true) }, new[] { 1.6f, 1f }));
                add("Two big left", Split(true, new[] { Line(false, 2), Block(rest, false) }, new[] { 1.6f, 1f }));
            }

            // a single strip
            if (n <= 6)
            {
                add("Strip", Line(true, n));
                add("Strip, down", Line(false, n));
            }

            // the neatest first: places close to square and of similar size
            return result.Select((l, i) => new { l, i, score = Score(l) }).OrderBy(x => Math.Round(x.score, 3)).ThenBy(x => x.i).Select(x => x.l).ToList();
        }

        static double Score(Layout l)
        {
            var cells = l.Place(new RectangleF(0, 0, 1000, 1000), 10);
            double shape = cells.Average(c => Math.Abs(Math.Log(c.Width / c.Height)));
            double big = cells.Max(c => c.Width * c.Height), small = cells.Min(c => c.Width * c.Height);
            return shape + 0.15 * Math.Log(big / small);
        }
    }
}
