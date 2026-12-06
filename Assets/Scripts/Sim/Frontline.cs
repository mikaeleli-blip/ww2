using System;
using System.Collections.Generic;

namespace WW2.Sim
{
    /// <summary>
    /// Extracts the frontline (Axis/Soviet boundary) from the control grid as smooth polylines in km.
    /// Marching squares on cell centres over a lightly smoothed ±1 field, so the line follows the
    /// ground held rather than the grid staircase. Coasts, lakes and neutral borders end the line.
    /// </summary>
    public static class Frontline
    {
        public static List<float[]> Extract(ControlGrid g)
        {
            int W = g.W, H = g.H;
            // Field at cell centres: +1 Soviet, -1 Axis, NaN elsewhere; then a 3x3 mean over valid neighbours
            var raw = new float[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    var b = g.Raw(x, y);
                    raw[y * W + x] = b == (byte)Side.Soviet ? 1f : b == (byte)Side.Axis ? -1f : float.NaN;
                }
            var f = new float[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float v0 = raw[y * W + x];
                    if (float.IsNaN(v0)) { f[y * W + x] = float.NaN; continue; }
                    float s = 0; int n = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int yy = y + dy; if (yy < 0 || yy >= H) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx; if (xx < 0 || xx >= W) continue;
                            float v = raw[yy * W + xx];
                            if (!float.IsNaN(v)) { s += v; n++; }
                        }
                    }
                    float m = s / n;
                    // Keep the sign of the cell itself so the line never cuts through a held cell's centre
                    if (v0 > 0 && m <= 0) m = 0.05f; else if (v0 < 0 && m >= 0) m = -0.05f;
                    f[y * W + x] = m;
                }

            // Edge ids: horizontal edge from sample (x,y) to (x+1,y) = 2*(y*W+x); vertical (x,y)->(x,y+1) = 2*(y*W+x)+1
            var pos = new Dictionary<long, float[]>();
            var adj = new Dictionary<long, List<long>>();
            float c = g.CellKm;

            for (int y = 0; y < H - 1; y++)
                for (int x = 0; x < W - 1; x++)
                {
                    float a = f[y * W + x], b = f[y * W + x + 1], d = f[(y + 1) * W + x], e = f[(y + 1) * W + x + 1];
                    if (float.IsNaN(a) || float.IsNaN(b) || float.IsNaN(d) || float.IsNaN(e)) continue;
                    // corners: a=bottom-left, b=bottom-right, e=top-right, d=top-left
                    int code = (a > 0 ? 1 : 0) | (b > 0 ? 2 : 0) | (e > 0 ? 4 : 0) | (d > 0 ? 8 : 0);
                    if (code == 0 || code == 15) continue;

                    long eB = 2L * (y * W + x);            // bottom: a-b
                    long eT = 2L * ((y + 1) * W + x);      // top: d-e
                    long eL = 2L * (y * W + x) + 1;        // left: a-d
                    long eR = 2L * (y * W + x + 1) + 1;    // right: b-e

                    float x0 = (x + 0.5f) * c, y0 = (y + 0.5f) * c;
                    Ensure(pos, eB, x0 + Lerp0(a, b) * c, y0);
                    Ensure(pos, eT, x0 + Lerp0(d, e) * c, y0 + c);
                    Ensure(pos, eL, x0, y0 + Lerp0(a, d) * c);
                    Ensure(pos, eR, x0 + c, y0 + Lerp0(b, e) * c);

                    switch (code)
                    {
                        case 1: case 14: Link(adj, eL, eB); break;
                        case 2: case 13: Link(adj, eB, eR); break;
                        case 3: case 12: Link(adj, eL, eR); break;
                        case 4: case 11: Link(adj, eT, eR); break;
                        case 6: case 9: Link(adj, eB, eT); break;
                        case 7: case 8: Link(adj, eL, eT); break;
                        case 5:
                        case 10:
                            {
                                float centre = (a + b + d + e) * 0.25f;
                                bool joinAE = (code == 5) == (centre > 0);   // a and e connected through the middle
                                if (joinAE) { Link(adj, eL, eT); Link(adj, eB, eR); }
                                else { Link(adj, eL, eB); Link(adj, eT, eR); }
                                break;
                            }
                    }
                }

            // Chain edges into polylines
            var used = new HashSet<long>();
            var lines = new List<float[]>();
            // Start from endpoints (degree 1) first, then close the remaining loops
            foreach (var pass in new[] { 1, 2 })
            {
                foreach (var kv in adj)
                {
                    long start = kv.Key;
                    if (used.Contains(start)) continue;
                    if (pass == 1 && kv.Value.Count != 1) continue;
                    var pts = new List<float>();
                    long cur = start, prev = long.MinValue;
                    while (true)
                    {
                        used.Add(cur);
                        var p = pos[cur]; pts.Add(p[0]); pts.Add(p[1]);
                        long next = long.MinValue;
                        foreach (var nb in adj[cur]) if (nb != prev && !used.Contains(nb)) { next = nb; break; }
                        if (next == long.MinValue)
                        {
                            // Close a loop back to the start
                            if (pass == 2 && adj[cur].Contains(start) && pts.Count >= 6) { var s0 = pos[start]; pts.Add(s0[0]); pts.Add(s0[1]); }
                            break;
                        }
                        prev = cur; cur = next;
                    }
                    if (pts.Count >= 4) lines.Add(pts.ToArray());
                }
            }
            return lines;
        }

        static float Lerp0(float a, float b)
        {
            float d = a - b;
            if (Math.Abs(d) < 1e-6f) return 0.5f;
            float t = a / d;
            return t < 0 ? 0 : t > 1 ? 1 : t;
        }

        static void Ensure(Dictionary<long, float[]> pos, long key, float x, float y)
        {
            if (!pos.ContainsKey(key)) pos[key] = new[] { x, y };
        }

        static void Link(Dictionary<long, List<long>> adj, long a, long b)
        {
            List<long> la, lb;
            if (!adj.TryGetValue(a, out la)) adj[a] = la = new List<long>(2);
            if (!adj.TryGetValue(b, out lb)) adj[b] = lb = new List<long>(2);
            la.Add(b); lb.Add(a);
        }
    }
}
