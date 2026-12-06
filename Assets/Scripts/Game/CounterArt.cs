using System;
using System.Collections.Generic;
using WW2.Sim;
using UnityEngine;

namespace WW2.Game
{
    /// <summary>
    /// Procedural counter art: national flags and NATO (APP-6 style) unit symbols, rasterised once with 4x4 supersampling
    /// and cached. Placeholder until hand-made art replaces it; swap a texture here and every counter follows.
    /// </summary>
    public static class CounterArt
    {
        public const int FlagW = 60, FlagH = 40, SymW = 60, SymH = 38;

        static readonly Dictionary<string, Texture2D> flags = new Dictionary<string, Texture2D>();
        static readonly Dictionary<UnitKind, Texture2D> symbols = new Dictionary<UnitKind, Texture2D>();

        // ---------- Rasteriser ----------

        /// <summary>Coverage function in pixel space, y down: returns the colour at (x, y) or null for transparent.</summary>
        delegate Color? Shader2D(float x, float y);

        static Texture2D Rasterise(int w, int h, Shader2D f)
        {
            const int SS = 4;
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float r = 0, g = 0, b = 0, a = 0;
                    for (int sy = 0; sy < SS; sy++)
                        for (int sx = 0; sx < SS; sx++)
                        {
                            var c = f(x + (sx + 0.5f) / SS, y + (sy + 0.5f) / SS);
                            if (!c.HasValue) continue;
                            var v = c.Value;
                            r += v.r * v.a; g += v.g * v.a; b += v.b * v.a; a += v.a;
                        }
                    if (a <= 0) { px[(h - 1 - y) * w + x] = new Color32(0, 0, 0, 0); continue; }
                    px[(h - 1 - y) * w + x] = new Color(r / a, g / a, b / a, a / (SS * SS));
                }
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        static float SegDist(float px, float py, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            float t = ((px - ax) * dx + (py - ay) * dy) / Math.Max(1e-6f, dx * dx + dy * dy);
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            float qx = ax + t * dx - px, qy = ay + t * dy - py;
            return (float)Math.Sqrt(qx * qx + qy * qy);
        }

        static bool InRect(float x, float y, float x0, float y0, float x1, float y1) { return x >= x0 && x < x1 && y >= y0 && y < y1; }

        static bool InPoly(float x, float y, float[] p)
        {
            bool inside = false;
            for (int i = 0, j = p.Length - 2; i < p.Length; j = i, i += 2)
            {
                float xi = p[i], yi = p[i + 1], xj = p[j], yj = p[j + 1];
                if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
            }
            return inside;
        }

        static float[] Star(float cx, float cy, float rOuter, float rInner)
        {
            var p = new float[20];
            for (int i = 0; i < 10; i++)
            {
                double ang = -Math.PI / 2 + i * Math.PI / 5;
                float r = i % 2 == 0 ? rOuter : rInner;
                p[2 * i] = cx + r * (float)Math.Cos(ang);
                p[2 * i + 1] = cy + r * (float)Math.Sin(ang);
            }
            return p;
        }

        static Color C(int r, int g, int b) { return new Color32((byte)r, (byte)g, (byte)b, 255); }

        // ---------- Flags ----------

        public static Texture2D Flag(string nation)
        {
            nation = nation ?? "";
            Texture2D t;
            if (flags.TryGetValue(nation, out t)) return t;
            const float W = FlagW, H = FlagH;
            Shader2D f;
            switch (nation)
            {
                case "GER":
                    {
                        // Field grey with the Balkenkreuz (the Wehrmacht's vehicle and aircraft cross)
                        var field = C(86, 90, 84); var white = C(240, 240, 236); var black = C(16, 16, 16);
                        float cx = W / 2, cy = H / 2, arm = H * 0.42f, bar = H * 0.15f, edge = H * 0.07f;
                        f = (x, y) =>
                        {
                            float dx = Math.Abs(x - cx), dy = Math.Abs(y - cy);
                            bool blackCross = (dx < bar && dy < arm) || (dy < bar && dx < arm);
                            if (blackCross) return black;
                            bool whiteCross = (dx < bar + edge && dy < arm + edge * 0.4f) || (dy < bar + edge && dx < arm + edge * 0.4f);
                            if (whiteCross) return white;
                            return field;
                        };
                        break;
                    }
                case "SOV":
                    {
                        // Red field, simplified hammer and sickle under a small star in the canton
                        var red = C(196, 28, 22); var gold = C(250, 206, 60);
                        float s = H * 0.20f, cx = W * 0.21f, cy = H * 0.50f;
                        var star = Star(cx, cy - s * 1.55f, s * 0.42f, s * 0.17f);
                        f = (x, y) =>
                        {
                            if (InPoly(x, y, star)) return gold;
                            float dx = x - cx, dy = y - cy;
                            float r = (float)Math.Sqrt(dx * dx + dy * dy);
                            double ang = Math.Atan2(-dy, dx) * 180 / Math.PI;   // degrees, y up
                            bool blade = r > s * 0.72f && r < s * 1.0f && !(ang > 20 && ang < 120);
                            bool handle = SegDist(x, y, cx - s * 0.55f, cy + s * 0.75f, cx - s * 0.95f, cy + s * 1.15f) < s * 0.13f;
                            bool shaft = SegDist(x, y, cx - s * 0.75f, cy + s * 0.85f, cx + s * 0.45f, cy - s * 0.45f) < s * 0.11f;
                            bool head = SegDist(x, y, cx + s * 0.15f, cy - s * 0.80f, cx + s * 0.80f, cy - s * 0.15f) < s * 0.16f;
                            return blade || handle || shaft || head ? gold : red;
                        };
                        break;
                    }
                case "ROM":
                    {
                        var blue = C(0, 43, 127); var yellow = C(252, 209, 22); var red = C(206, 17, 38);
                        f = (x, y) => x < W / 3 ? blue : x < 2 * W / 3 ? yellow : red;
                        break;
                    }
                case "HUN":
                    {
                        var red = C(205, 42, 62); var white = C(250, 250, 250); var green = C(67, 111, 77);
                        f = (x, y) => y < H / 3 ? red : y < 2 * H / 3 ? white : green;
                        break;
                    }
                case "SVK":
                    {
                        var white = C(250, 250, 250); var blue = C(11, 78, 162); var red = C(238, 28, 37);
                        f = (x, y) => y < H / 3 ? white : y < 2 * H / 3 ? blue : red;
                        break;
                    }
                case "FIN":
                    {
                        var white = C(250, 250, 250); var blue = C(0, 47, 108);
                        f = (x, y) => (Math.Abs(y - H / 2) < H * 0.14f || Math.Abs(x - W * 0.36f) < H * 0.14f) ? blue : white;
                        break;
                    }
                default:
                    {
                        var grey = C(140, 140, 140);
                        f = (x, y) => grey;
                        break;
                    }
            }
            // Thin dark edge so flags read on any counter colour
            var edgeCol = new Color(0, 0, 0, 0.55f);
            Shader2D framed = (x, y) => (x < 1 || y < 1 || x > W - 1 || y > H - 1) ? edgeCol : f(x, y);
            t = Rasterise(FlagW, FlagH, framed);
            t.name = "Flag_" + nation;
            flags[nation] = t;
            return t;
        }

        // ---------- NATO symbols (white strokes, transparent background) ----------

        public static Texture2D Symbol(UnitKind kind)
        {
            Texture2D t;
            if (symbols.TryGetValue(kind, out t)) return t;
            const float W = SymW, H = SymH, S = 2.4f;   // stroke width
            float x0 = 2, y0 = 2, x1 = W - 2, y1 = H - 2;
            var ink = Color.white;

            Func<float, float, bool> frame = (x, y) =>
                InRect(x, y, x0, y0, x1, y1) && !InRect(x, y, x0 + S, y0 + S, x1 - S, y1 - S);
            Func<float, float, bool> cross = (x, y) =>
                SegDist(x, y, x0, y0, x1, y1) < S / 2 || SegDist(x, y, x0, y1, x1, y0) < S / 2;
            float ecx = W / 2, ecy = H / 2, ea = (x1 - x0) * 0.32f, eb = (y1 - y0) * 0.26f;
            Func<float, float, bool> oval = (x, y) =>
            {
                float nx = (x - ecx) / ea, ny = (y - ecy) / eb;
                float r = (float)Math.Sqrt(nx * nx + ny * ny);
                return Math.Abs(r - 1f) * Math.Min(ea, eb) < S / 2;
            };
            Func<float, float, bool> shape;
            switch (kind)
            {
                case UnitKind.Infantry: shape = cross; break;
                case UnitKind.Armoured: shape = oval; break;
                case UnitKind.Mechanized: shape = (x, y) => cross(x, y) || oval(x, y); break;
                case UnitKind.Motorized: shape = (x, y) => cross(x, y) || Math.Abs(x - W / 2) < S / 2 && y > y0 && y < y1; break;
                case UnitKind.Cavalry: shape = (x, y) => SegDist(x, y, x0, y1, x1, y0) < S / 2; break;
                case UnitKind.Mountain:
                    {
                        var tri = new[] { W / 2, y1 - (y1 - y0) * 0.42f, W / 2 + (y1 - y0) * 0.36f, y1, W / 2 - (y1 - y0) * 0.36f, y1 };
                        shape = (x, y) => cross(x, y) || InPoly(x, y, tri);
                        break;
                    }
                default:
                    {
                        // Headquarters: frame with a filled pennant
                        var pennant = new[] { W * 0.30f, H * 0.28f, W * 0.70f, H * 0.42f, W * 0.30f, H * 0.56f };
                        shape = (x, y) => InPoly(x, y, pennant) || (Math.Abs(x - W * 0.30f) < S / 2 && y > H * 0.26f && y < H * 0.78f);
                        break;
                    }
            }
            t = Rasterise(SymW, SymH, (x, y) => frame(x, y) || (InRect(x, y, x0, y0, x1, y1) && shape(x, y)) ? ink : (Color?)null);
            t.name = "Symbol_" + kind;
            symbols[kind] = t;
            return t;
        }

        static Texture2D battle;

        /// <summary>Crossed swords for battle markers (white, to be tinted).</summary>
        public static Texture2D Battle()
        {
            if (battle != null) return battle;
            const int N = 40;
            Func<float, float, float, float, float, float, float, bool> seg = (x, y, ax, ay, bx, by, w) => SegDist(x, y, ax, ay, bx, by) < w / 2;
            battle = Rasterise(N, N, (x, y) =>
            {
                bool blade1 = seg(x, y, 5, 5, 29, 29, 3f), blade2 = seg(x, y, 35, 5, 11, 29, 3f);
                bool guard1 = seg(x, y, 25, 33, 33, 25, 3f), guard2 = seg(x, y, 7, 25, 15, 33, 3f);
                bool grip1 = seg(x, y, 29, 29, 35, 35, 3.6f), grip2 = seg(x, y, 11, 29, 5, 35, 3.6f);
                bool core = blade1 || blade2 || guard1 || guard2 || grip1 || grip2;
                if (core) return Color.white;
                // dark outline
                bool o = seg(x, y, 5, 5, 29, 29, 5.6f) || seg(x, y, 35, 5, 11, 29, 5.6f) || seg(x, y, 25, 33, 33, 25, 5.5f) ||
                         seg(x, y, 7, 25, 15, 33, 5.5f) || seg(x, y, 29, 29, 35, 35, 6f) || seg(x, y, 11, 29, 5, 35, 6f);
                return o ? new Color(0, 0, 0, 0.85f) : (Color?)null;
            });
            battle.name = "Battle";
            return battle;
        }

        /// <summary>NATO size marker: XXXXX army group/front, XXXX army, XXX corps, XX division, X brigade.</summary>
        public static string SizeMarker(Echelon e)
        {
            switch (e)
            {
                case Echelon.ArmyGroup: return "XXXXX";
                case Echelon.Army: return "XXXX";
                case Echelon.Corps: return "XXX";
                case Echelon.Division: return "XX";
                default: return "X";
            }
        }
    }
}
