using System;
using System.Collections.Generic;

namespace WW2.Sim
{
    /// <summary>River segments in a coarse bucket grid, for fast "does this line cross a river" checks.</summary>
    public sealed class Rivers
    {
        struct Seg { public float ax, ay, bx, by; public bool major; public int river; }

        const float Bucket = 50f;
        readonly int bw, bh;
        readonly List<Seg>[] buckets;
        readonly string[] names;

        public Rivers(MapFile map)
        {
            bw = Math.Max(1, (int)Math.Ceiling(map.widthKm / Bucket));
            bh = Math.Max(1, (int)Math.Ceiling(map.heightKm / Bucket));
            buckets = new List<Seg>[bw * bh];
            var rv = map.rivers ?? new RiverDef[0];
            names = new string[rv.Length];
            for (int r = 0; r < rv.Length; r++)
            {
                names[r] = rv[r].name;
                var p = rv[r].pts;
                if (p == null) continue;
                for (int i = 0; i + 3 < p.Length; i += 2)
                    Add(new Seg { ax = p[i], ay = p[i + 1], bx = p[i + 2], by = p[i + 3], major = rv[r].major, river = r });
            }
        }

        void Add(Seg s)
        {
            int x0 = Clamp((int)(Math.Min(s.ax, s.bx) / Bucket), bw), x1 = Clamp((int)(Math.Max(s.ax, s.bx) / Bucket), bw);
            int y0 = Clamp((int)(Math.Min(s.ay, s.by) / Bucket), bh), y1 = Clamp((int)(Math.Max(s.ay, s.by) / Bucket), bh);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * bw + x;
                    if (buckets[i] == null) buckets[i] = new List<Seg>();
                    buckets[i].Add(s);
                }
        }

        static int Clamp(int v, int n) { return v < 0 ? 0 : v >= n ? n - 1 : v; }

        /// <summary>0 = no river between a and b, 1 = minor river, 2 = major river. name = the biggest river crossed.</summary>
        public int Crossing(float ax, float ay, float bx, float by, out string name)
        {
            name = null;
            int best = 0;
            int x0 = Clamp((int)(Math.Min(ax, bx) / Bucket), bw), x1 = Clamp((int)(Math.Max(ax, bx) / Bucket), bw);
            int y0 = Clamp((int)(Math.Min(ay, by) / Bucket), bh), y1 = Clamp((int)(Math.Max(ay, by) / Bucket), bh);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var list = buckets[y * bw + x];
                    if (list == null) continue;
                    foreach (var s in list)
                    {
                        int level = s.major ? 2 : 1;
                        if (level <= best) continue;
                        if (Intersects(ax, ay, bx, by, s.ax, s.ay, s.bx, s.by)) { best = level; name = names[s.river]; if (best == 2) return 2; }
                    }
                }
            return best;
        }

        static bool Intersects(float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy)
        {
            float d1 = Cross(cx, cy, dx, dy, ax, ay), d2 = Cross(cx, cy, dx, dy, bx, by);
            float d3 = Cross(ax, ay, bx, by, cx, cy), d4 = Cross(ax, ay, bx, by, dx, dy);
            return ((d1 > 0) != (d2 > 0)) && ((d3 > 0) != (d4 > 0));
        }

        static float Cross(float ax, float ay, float bx, float by, float px, float py)
        {
            return (bx - ax) * (py - ay) - (by - ay) * (px - ax);
        }
    }
}
