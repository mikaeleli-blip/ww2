using System.Collections.Generic;
using WW2.Sim;
using UnityEngine;

namespace WW2.Game
{
    /// <summary>
    /// Draws formations as NATO counters (IMGUI, screen space) and handles selection and move orders.
    ///
    /// Level of detail follows the zoom, like a staff map: zoomed out you see army groups and fronts, then armies and
    /// panzer groups, then corps. Formations that sit directly under a higher HQ (a Soviet mechanized corps under a front)
    /// show at the level above, and formations with their own troops on the map (a Soviet army) stay visible as you zoom in.
    /// The HQs one level up are drawn as commander plates behind their units.
    ///
    /// Mouse: left-click a counter to select, left-click empty ground to clear. Right-click (without dragging) orders the
    /// selected formation to move there; everything under it moves by the same offset.
    /// </summary>
    public sealed class UnitLayer : MonoBehaviour
    {
        GameController gc;

        public Formation Selected { get; private set; }
        public Formation Hovered { get; private set; }
        public Echelon Level { get; private set; }
        /// <summary>Show commander names under every counter (L).</summary>
        public bool ShowLeaders;
        /// <summary>Manual level offset from Q/E; 0 = follow the zoom.</summary>
        public int LevelBias;

        struct Item
        {
            public Formation F;
            public Vector2 Anchor;   // true position (GUI space)
            public Rect Rect;        // drawn rect after decluttering
            public bool Plate;       // HQ plate rather than a counter
        }

        readonly List<Item> items = new List<Item>();
        Vector2 rightDownPos;
        bool rightDown;

        GUIStyle nameStyle, sizeStyle, plateName, plateLeader, leaderStyle, shadowStyle;
        bool stylesReady;
        Texture2D white;

        static readonly Color AxisBody = new Color(0.16f, 0.17f, 0.18f, 0.96f);
        static readonly Color AxisRomBody = new Color(0.20f, 0.21f, 0.27f, 0.96f);
        static readonly Color SovietBody = new Color(0.47f, 0.08f, 0.07f, 0.96f);
        static readonly Color Ink = new Color(0.95f, 0.93f, 0.87f);
        static readonly Color Accent = new Color(0.98f, 0.78f, 0.30f);
        static readonly Color OrderColor = new Color(0.98f, 0.82f, 0.36f, 0.9f);

        public void Bind(GameController controller) { gc = controller; }

        public void Select(Formation f) { Selected = f; }

        // ---------- Level of detail ----------

        static Echelon AutoLevel(float kmpp)
        {
            if (kmpp > 1.0f) return Echelon.ArmyGroup;
            if (kmpp > 0.30f) return Echelon.Army;
            return Echelon.Corps;
        }

        Echelon CurrentLevel()
        {
            int l = (int)AutoLevel(gc.Cam.KmPerPixel) + LevelBias;
            if (l < (int)Echelon.Corps) l = (int)Echelon.Corps;
            if (l > (int)Echelon.ArmyGroup) l = (int)Echelon.ArmyGroup;
            return (Echelon)l;
        }

        /// <summary>Is this formation drawn as a counter at level L?</summary>
        static bool VisibleAt(Formation f, Echelon L)
        {
            if (f.Echelon == L) return true;
            if (f.Echelon > L) return f.OnMap;   // has its own troops on the map
            return f.Parent == null || f.Parent.Echelon > L;   // nothing at level L represents it
        }

        static Vector2 CounterSize(Echelon e)
        {
            switch (e)
            {
                case Echelon.ArmyGroup: return new Vector2(118, 54);
                case Echelon.Army: return new Vector2(106, 50);
                case Echelon.Corps: return new Vector2(92, 44);
                default: return new Vector2(78, 38);
            }
        }

        // ---------- Input ----------

        void Update()
        {
            if (gc == null || gc.World == null) return;
            var cam = gc.Cam;
            Vector2 m = Input.mousePosition;
            var gui = new Vector2(m.x, Screen.height - m.y);

            Hovered = cam.PointerBlocked ? null : HitTest(gui);

            if (Input.GetMouseButtonDown(0) && !cam.PointerBlocked) Selected = Hovered;

            if (Input.GetMouseButtonDown(1) && !cam.PointerBlocked) { rightDown = true; rightDownPos = m; }
            if (Input.GetMouseButtonUp(1) && rightDown)
            {
                rightDown = false;
                if (Selected != null && (m - rightDownPos).sqrMagnitude < 36f && !cam.PointerBlocked)
                {
                    var km = cam.ScreenToKm(m);
                    gc.World.OrderMove(Selected, km.x, km.y);
                }
            }

            if (Input.GetKeyDown(KeyCode.Escape)) Selected = null;
            if (Input.GetKeyDown(KeyCode.Backspace) && Selected != null) gc.World.OrderHalt(Selected);
            if (Input.GetKeyDown(KeyCode.L)) ShowLeaders = !ShowLeaders;
            if (Input.GetKeyDown(KeyCode.Q)) LevelBias = Mathf.Min(LevelBias + 1, 2);
            if (Input.GetKeyDown(KeyCode.E)) LevelBias = Mathf.Max(LevelBias - 1, -2);
            if (Input.GetKeyDown(KeyCode.R)) LevelBias = 0;
        }

        Formation HitTest(Vector2 gui)
        {
            // Counters are drawn in list order, so the last one under the pointer is on top
            for (int i = items.Count - 1; i >= 0; i--)
                if (items[i].Rect.Contains(gui)) return items[i].F;
            return null;
        }

        // ---------- Drawing ----------

        void Styles()
        {
            if (stylesReady) return;
            white = Texture2D.whiteTexture;
            nameStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip, wordWrap = false, padding = new RectOffset(0, 0, 0, 0) };
            nameStyle.normal.textColor = Ink;
            sizeStyle = new GUIStyle(nameStyle) { fontSize = 8, fontStyle = FontStyle.Bold };
            sizeStyle.normal.textColor = new Color(0.9f, 0.88f, 0.82f, 0.9f);
            plateName = new GUIStyle(nameStyle) { fontSize = 13, alignment = TextAnchor.MiddleLeft };
            plateLeader = new GUIStyle(nameStyle) { fontSize = 10, fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleLeft };
            plateLeader.normal.textColor = new Color(0.85f, 0.82f, 0.74f);
            leaderStyle = new GUIStyle(nameStyle) { fontSize = 10, fontStyle = FontStyle.Normal };
            shadowStyle = new GUIStyle(leaderStyle);
            shadowStyle.normal.textColor = new Color(0, 0, 0, 0.85f);
            stylesReady = true;
        }

        void Fill(Rect r, Color c)
        {
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(r, white);
            GUI.color = old;
        }

        void Frame(Rect r, Color c, float w)
        {
            Fill(new Rect(r.x, r.y, r.width, w), c);
            Fill(new Rect(r.x, r.yMax - w, r.width, w), c);
            Fill(new Rect(r.x, r.y, w, r.height), c);
            Fill(new Rect(r.xMax - w, r.y, w, r.height), c);
        }

        void Line(Vector2 a, Vector2 b, float w, Color c)
        {
            var d = b - a; float len = d.magnitude;
            if (len < 0.5f) return;
            float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            var m = GUI.matrix;
            GUIUtility.RotateAroundPivot(ang, a);
            Fill(new Rect(a.x, a.y - w / 2, len, w), c);
            GUI.matrix = m;
        }

        void Shadowed(Rect r, string text, GUIStyle st)
        {
            shadowStyle.fontSize = st.fontSize; shadowStyle.fontStyle = st.fontStyle; shadowStyle.alignment = st.alignment;
            var o = r; o.x += 1; o.y += 1;
            GUI.Label(o, text, shadowStyle);
            GUI.Label(r, text, st);
        }

        Vector2 Gui(float xKm, float yKm)
        {
            var s = gc.Cam.KmToScreen(new Vector2(xKm, yKm));
            return new Vector2(s.x, Screen.height - s.y);
        }

        void OnGUI()
        {
            GUI.depth = 10;
            if (gc == null || gc.World == null) return;
            Styles();
            if (Event.current.type == EventType.Repaint) Layout();

            DrawOrders();
            DrawBattles();
            foreach (var it in items)
            {
                if ((it.Rect.center - it.Anchor).sqrMagnitude > 64f)
                {
                    Line(it.Anchor, ClosestPoint(it.Rect, it.Anchor), 1.5f, new Color(0, 0, 0, 0.7f));
                    Fill(new Rect(it.Anchor.x - 2.5f, it.Anchor.y - 2.5f, 5, 5), new Color(0, 0, 0, 0.8f));
                }
            }
            foreach (var it in items)
            {
                if (it.Plate) DrawPlate(it);
                else DrawCounter(it);
            }
            DrawOdds();
        }

        static Vector2 ClosestPoint(Rect r, Vector2 p)
        {
            return new Vector2(Mathf.Clamp(p.x, r.xMin, r.xMax), Mathf.Clamp(p.y, r.yMin, r.yMax));
        }

        /// <summary>Builds the item list for this frame: visible counters, HQ plates, then screen-space decluttering.</summary>
        void Layout()
        {
            items.Clear();
            Level = CurrentLevel();
            var view = gc.Cam.ViewKm;
            float kmpp = gc.Cam.KmPerPixel;
            float pad = 80 * kmpp;
            var plates = new HashSet<Formation>();

            foreach (var f in gc.World.Formations)
            {
                if (!VisibleAt(f, Level)) continue;
                float x, y;
                if (!f.TryGetDisplayPos(out x, out y)) continue;
                if (x < view.xMin - pad || x > view.xMax + pad || y < view.yMin - pad || y > view.yMax + pad) continue;
                var a = Gui(x, y);
                var sz = CounterSize(f.Echelon);
                items.Add(new Item { F = f, Anchor = a, Rect = new Rect(a.x - sz.x / 2, a.y - sz.y / 2, sz.x, sz.y) });
                var p = f.Parent;
                if (p != null && !p.OnMap && !VisibleAt(p, Level) && (int)p.Echelon <= (int)Level + 1) plates.Add(p);
            }

            // HQ plates sit behind their units (west of Axis formations, east of Soviet ones)
            foreach (var p in plates)
            {
                float x, y;
                if (!p.TryGetDisplayPos(out x, out y)) continue;
                var a = Gui(x, y);
                float back = p.Side == Side.Soviet ? 1 : -1;
                var c = new Vector2(a.x + back * 150, a.y);
                items.Insert(0, new Item { F = p, Anchor = c, Rect = new Rect(c.x - 105, c.y - 22, 210, 44), Plate = true });
            }

            Declutter();
        }

        void Declutter()
        {
            const float Gap = 3f;
            for (int iter = 0; iter < 8; iter++)
            {
                bool moved = false;
                for (int i = 0; i < items.Count; i++)
                    for (int j = i + 1; j < items.Count; j++)
                    {
                        var a = items[i]; var b = items[j];
                        float ox = Mathf.Min(a.Rect.xMax, b.Rect.xMax) - Mathf.Max(a.Rect.xMin, b.Rect.xMin) + Gap;
                        float oy = Mathf.Min(a.Rect.yMax, b.Rect.yMax) - Mathf.Max(a.Rect.yMin, b.Rect.yMin) + Gap;
                        if (ox <= 0 || oy <= 0) continue;
                        var d = b.Rect.center - a.Rect.center;
                        // Push apart along the axis that needs the smaller move
                        if (ox < oy)
                        {
                            float s = (d.x >= 0 ? 1 : -1) * ox * 0.5f;
                            a.Rect.x -= s; b.Rect.x += s;
                        }
                        else
                        {
                            float s = (d.y >= 0 ? 1 : -1) * oy * 0.5f;
                            a.Rect.y -= s; b.Rect.y += s;
                        }
                        items[i] = a; items[j] = b; moved = true;
                    }
                if (!moved) break;
            }
        }

        Color BodyColor(Formation f)
        {
            if (f.Side == Side.Soviet) return SovietBody;
            return f.Nation == "GER" ? AxisBody : AxisRomBody;
        }

        void DrawCounter(Item it)
        {
            var f = it.F; var r = it.Rect;
            bool sel = Selected != null && (f == Selected || f.IsDescendantOf(Selected));
            bool hov = f == Hovered;

            Fill(new Rect(r.x + 2, r.y + 3, r.width, r.height), new Color(0, 0, 0, 0.45f));
            Fill(r, BodyColor(f));
            Frame(r, sel ? Accent : hov ? Color.white : new Color(1, 1, 1, 0.22f), f == Selected ? 2f : 1f);

            // Top half: flag left, size marker + NATO symbol right
            float pad = 4, topH = r.height * 0.56f;
            var flag = new Rect(r.x + pad, r.y + pad, (topH - pad) * 1.5f, topH - pad);
            GUI.DrawTexture(flag, CounterArt.Flag(f.Nation));
            float sx = flag.xMax + 3, sw = r.xMax - pad - sx;
            GUI.Label(new Rect(sx, r.y + 1, sw, 10), CounterArt.SizeMarker(f.Echelon), sizeStyle);
            float symH = topH - 11, symW = Mathf.Min(sw, symH * 1.58f);
            GUI.DrawTexture(new Rect(sx + (sw - symW) / 2, r.y + 10, symW, symH), CounterArt.Symbol(f.Kind));

            // Name
            nameStyle.fontSize = f.Echelon >= Echelon.Army ? 12 : 11;
            GUI.Label(new Rect(r.x + 2, r.y + topH, r.width - 4, r.height - topH - 7), f.ShortName.ToUpperInvariant(), nameStyle);

            // Bars along the bottom: organisation (green→red) over strength (pale)
            float men, men0, tanks, org;
            Totals(f, out men, out men0, out tanks, out org);
            var bar = new Rect(r.x + 3, r.yMax - 7, r.width - 6, 2.5f);
            Fill(bar, new Color(0, 0, 0, 0.6f));
            Fill(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(org), bar.height), Color.Lerp(new Color(0.9f, 0.25f, 0.15f), new Color(0.45f, 0.85f, 0.35f), org));
            bar.y += 3;
            Fill(bar, new Color(0, 0, 0, 0.6f));
            Fill(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(men0 > 0 ? men / men0 : 0), bar.height), new Color(0.85f, 0.83f, 0.76f));

            // State pip: red = retreating, orange (pulsing) = fighting, amber = in contact, green = moving, grey = blocked
            Color? pip = null;
            bool pulse = Mathf.Repeat(Time.unscaledTime * 2f, 1f) < 0.6f;
            if (HasState(f, UnitState.Retreating)) pip = new Color(0.95f, 0.15f, 0.1f);
            else if (InCombat(f)) pip = pulse ? new Color(1f, 0.45f, 0.05f) : new Color(0.6f, 0.25f, 0.05f);
            else if (HasState(f, UnitState.Contact)) pip = new Color(1f, 0.75f, 0.2f);
            else if (HasState(f, UnitState.Moving)) pip = new Color(0.45f, 0.9f, 0.4f);
            else if (HasState(f, UnitState.Blocked)) pip = new Color(0.6f, 0.6f, 0.6f);
            if (pip.HasValue)
            {
                Fill(new Rect(r.xMax - 9, r.y + 3, 6, 6), new Color(0, 0, 0, 0.7f));
                Fill(new Rect(r.xMax - 8, r.y + 4, 4, 4), pip.Value);
            }

            if ((ShowLeaders || hov || f == Selected) && !string.IsNullOrEmpty(f.Commander))
            {
                var lr = new Rect(r.x - 40, r.yMax + 1, r.width + 80, 14);
                Shadowed(lr, f.Commander, leaderStyle);
            }
        }

        static bool InCombat(Formation f)
        {
            foreach (var u in f.SelfAndDescendants()) if (u.OnMap && u.InCombat) return true;
            return false;
        }

        /// <summary>Sums over the units on the map under f (or f itself). org is the manpower-weighted average.</summary>
        public static void Totals(Formation f, out float men, out float men0, out float tanks, out float org)
        {
            men = men0 = tanks = 0; float ow = 0;
            foreach (var u in f.SelfAndDescendants())
            {
                if (u.Men0 <= 0) continue;
                men += u.Men; men0 += u.Men0; tanks += u.Tanks;
                if (u.OnMap) ow += u.Org * u.Men;
            }
            org = men > 0 ? ow / men : 0;
        }

        /// <summary>A unit, or any unit under a command echelon, is in this state.</summary>
        static bool HasState(Formation f, UnitState s)
        {
            foreach (var u in f.SelfAndDescendants()) if (u.OnMap && u.State == s) return true;
            return false;
        }

        void DrawPlate(Item it)
        {
            var f = it.F; var r = it.Rect;
            bool sel = f == Selected, hov = f == Hovered;
            Fill(new Rect(r.x + 2, r.y + 3, r.width, r.height), new Color(0, 0, 0, 0.4f));
            Fill(r, new Color(0.08f, 0.08f, 0.08f, 0.9f));
            Frame(r, sel ? Accent : hov ? Color.white : new Color(1, 1, 1, 0.18f), sel ? 2f : 1f);

            float h = r.height - 8;
            var flag = new Rect(r.x + 4, r.y + 4, h * 1.5f, h);
            GUI.DrawTexture(flag, CounterArt.Flag(f.Nation));
            float x = flag.xMax + 6, w = r.xMax - 4 - x;
            GUI.Label(new Rect(x, r.y + 3, w, 18), f.ShortName.ToUpperInvariant() + "  " + CounterArt.SizeMarker(f.Echelon), plateName);
            string who = string.IsNullOrEmpty(f.Commander) ? "" : (string.IsNullOrEmpty(f.Rank) ? f.Commander : f.Rank + " " + f.Commander);
            GUI.Label(new Rect(x, r.y + 22, w, 16), who, plateLeader);
        }

        void DrawBattles()
        {
            var eng = gc.World.Engagements;
            if (eng.Count == 0) return;
            var icon = CounterArt.Battle();
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 5f);
            bool lines = Level == Echelon.Corps;
            foreach (var e in eng)
            {
                var a = Gui(e.Attacker.X, e.Attacker.Y); var d = Gui(e.Defender.X, e.Defender.Y);
                if (lines) Line(a, d, 2f, new Color(1f, 0.4f, 0.1f, 0.55f));
                var m = Gui(e.X, e.Y);
                float sz = 26 * pulse;
                // Tint: how well the attack is going (red = badly, yellow = even, white = winning)
                var c = e.Ratio >= 1.5f ? new Color(1f, 0.97f, 0.9f) : e.Ratio >= 1f ? new Color(1f, 0.8f, 0.3f) : new Color(1f, 0.35f, 0.25f);
                var old = GUI.color; GUI.color = c;
                GUI.DrawTexture(new Rect(m.x - sz / 2, m.y - sz / 2, sz, sz), icon);
                GUI.color = old;
            }
        }

        GUIStyle oddsStyle;

        void DrawOdds()
        {
            if (Selected == null || Hovered == null || Hovered.Side == Selected.Side || Hovered.Side == Side.Neutral) return;
            float att = 0, def = 0;
            foreach (var d in Hovered.SelfAndDescendants()) if (d.OnMap) def += gc.World.DefenceValue(d, false);
            foreach (var a in Selected.SelfAndDescendants())
            {
                if (!a.OnMap) continue;
                Formation best = null; float bd = float.MaxValue;
                foreach (var d in Hovered.SelfAndDescendants())
                {
                    if (!d.OnMap) continue;
                    float dist = (a.X - d.X) * (a.X - d.X) + (a.Y - d.Y) * (a.Y - d.Y);
                    if (dist < bd) { bd = dist; best = d; }
                }
                int river;
                if (best != null) att += gc.World.AttackValue(a, best, gc.World.Darkness, out river);
            }
            if (def <= 0) return;
            float odds = att / def;
            if (oddsStyle == null) oddsStyle = new GUIStyle(nameStyle) { fontSize = 13, alignment = TextAnchor.MiddleLeft };
            oddsStyle.normal.textColor = odds >= 1.5f ? new Color(0.6f, 1f, 0.5f) : odds >= 1f ? new Color(1f, 0.85f, 0.35f) : new Color(1f, 0.45f, 0.35f);
            var mp = Event.current.mousePosition;
            var r = new Rect(mp.x + 16, mp.y + 10, 170, 22);
            Fill(r, new Color(0, 0, 0, 0.8f));
            GUI.Label(new Rect(r.x + 8, r.y, r.width - 8, r.height), string.Format("Attack odds {0:0.0} : 1", odds), oddsStyle);
        }

        void DrawOrders()
        {
            if (Selected == null) return;
            foreach (var u in Selected.SelfAndDescendants())
            {
                if (!u.OnMap || !u.HasOrder) continue;
                var a = Gui(u.X, u.Y); var b = Gui(u.TargetX, u.TargetY);
                Line(a, b, 3.5f, new Color(0, 0, 0, 0.5f));
                Line(a, b, 2f, OrderColor);
                var d = (b - a);
                if (d.sqrMagnitude < 1) continue;
                d.Normalize();
                var n = new Vector2(-d.y, d.x);
                Line(b, b - d * 12 + n * 7, 2.5f, OrderColor);
                Line(b, b - d * 12 - n * 7, 2.5f, OrderColor);
            }
        }
    }
}
