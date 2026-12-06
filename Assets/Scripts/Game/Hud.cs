using System.Globalization;
using WW2.Sim;
using UnityEngine;

namespace WW2.Game
{
    /// <summary>
    /// IMGUI chrome drawn on top of everything: top bar (date, time controls, map modes, detail level), the selected
    /// formation's panel, cursor readout, scale bar and help. Placeholder look until the real UI pass.
    /// </summary>
    public sealed class Hud : MonoBehaviour
    {
        GameController gc;
        GUIStyle barText, barTextBold, small, smallCenter, btn, btnOn, help, title, body, link, logLine;
        Texture2D white;
        bool stylesReady;
        bool showHelp;
        Rect helpRect, panelRect, logRect;
        bool logOpen = true;
        Vector2 panelScroll;

        static readonly Color Panel = new Color(0.08f, 0.085f, 0.08f, 0.92f);
        static readonly Color Ink = new Color(0.93f, 0.91f, 0.84f);
        static readonly Color Accent = new Color(0.98f, 0.78f, 0.30f);

        const float TopH = 34f;

        public void Bind(GameController controller) { gc = controller; }

        public bool ShowHelp { get { return showHelp; } set { showHelp = value; } }

        void Styles()
        {
            if (stylesReady) return;
            white = Texture2D.whiteTexture;
            barText = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft, normal = { textColor = Ink } };
            barTextBold = new GUIStyle(barText) { fontStyle = FontStyle.Bold, fontSize = 15 };
            small = new GUIStyle(barText) { fontSize = 12 };
            smallCenter = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
            help = new GUIStyle(small) { alignment = TextAnchor.UpperLeft, wordWrap = false, richText = true };
            title = new GUIStyle(barText) { fontSize = 16, fontStyle = FontStyle.Bold, wordWrap = true, alignment = TextAnchor.UpperLeft };
            body = new GUIStyle(small) { wordWrap = true, alignment = TextAnchor.UpperLeft, richText = true };
            btn = new GUIStyle(GUI.skin.button) { fontSize = 13, fontStyle = FontStyle.Bold };
            btn.normal.textColor = Ink; btn.hover.textColor = Color.white;
            btnOn = new GUIStyle(btn);
            btnOn.normal.textColor = Accent; btnOn.hover.textColor = Accent;
            link = new GUIStyle(GUI.skin.button) { fontSize = 12, alignment = TextAnchor.MiddleLeft };
            link.normal.textColor = Ink; link.hover.textColor = Accent;
            logLine = new GUIStyle(GUI.skin.label) { fontSize = 12, richText = true, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            logLine.normal.textColor = Ink;
            stylesReady = true;
        }

        void Fill(Rect r, Color c)
        {
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(r, white);
            GUI.color = old;
        }

        void OnGUI()
        {
            GUI.depth = 0;
            if (gc == null || gc.Map == null || gc.Map.Data == null) return;
            Styles();
            var cam = gc.Cam;
            var mouse = Event.current.mousePosition;

            DrawTopBar();
            DrawSelection();
            DrawLog();
            DrawCursorInfo(cam);
            DrawScaleBar(cam);
            if (showHelp) DrawHelp();

            if (Event.current.type == EventType.Repaint)
                cam.PointerBlocked = mouse.y < TopH || (showHelp && helpRect.Contains(mouse)) ||
                                     (gc.Units.Selected != null && panelRect.Contains(mouse)) || logRect.Contains(mouse);
        }

        // ---------- Top bar ----------

        void DrawTopBar()
        {
            Fill(new Rect(0, 0, Screen.width, TopH), Panel);
            Fill(new Rect(0, TopH, Screen.width, 1), new Color(0, 0, 0, 0.6f));

            var clock = gc.Clock;
            float x = 12;
            GUI.Label(new Rect(x, 0, 200, TopH), "EASTERN FRONT", barTextBold);
            x += 150;

            GUI.Label(new Rect(x, 0, 260, TopH), clock.Now.ToString("ddd d MMM yyyy  HH:mm", CultureInfo.InvariantCulture), barTextBold);
            x += 230;
            string phase = clock.Darkness >= 0.99f ? "Night" : clock.Darkness <= 0.01f ? "Day" : clock.Now.Hour < 12 ? "Dawn" : "Dusk";
            GUI.Label(new Rect(x, 0, 60, TopH), phase, small);
            x += 54;

            if (GUI.Button(new Rect(x, 5, 74, TopH - 10), clock.Paused ? "Play" : "Pause", clock.Paused ? btnOn : btn)) clock.TogglePause();
            x += 80;
            for (int s = 1; s <= GameClock.MaxSpeed; s++)
            {
                if (GUI.Button(new Rect(x, 5, 26, TopH - 10), s.ToString(), clock.Speed == s ? btnOn : btn)) clock.SetSpeed(s);
                x += 28;
            }
            x += 14;

            var map = gc.Map;
            if (GUI.Button(new Rect(x, 5, 78, TopH - 10), "Terrain", map.Mode == MapMode.Terrain ? btnOn : btn)) gc.SetMapMode(MapMode.Terrain);
            x += 80;
            if (GUI.Button(new Rect(x, 5, 78, TopH - 10), "Political", map.Mode == MapMode.Political ? btnOn : btn)) gc.SetMapMode(MapMode.Political);
            x += 80;
            if (GUI.Button(new Rect(x, 5, 56, TopH - 10), "Grid", gc.Cam.ShowGrid ? btnOn : btn)) gc.Cam.ShowGrid = !gc.Cam.ShowGrid;
            x += 58;
            if (GUI.Button(new Rect(x, 5, 74, TopH - 10), "Leaders", gc.Units.ShowLeaders ? btnOn : btn)) gc.Units.ShowLeaders = !gc.Units.ShowLeaders;
            x += 86;

            string lvl = LevelName(gc.Units.Level) + (gc.Units.LevelBias != 0 ? " (manual)" : "");
            GUI.Label(new Rect(x, 0, 220, TopH), "Showing: " + lvl, small);

            if (GUI.Button(new Rect(Screen.width - 40, 5, 30, TopH - 10), "?", showHelp ? btnOn : btn)) showHelp = !showHelp;
        }

        static string LevelName(Echelon e)
        {
            switch (e)
            {
                case Echelon.ArmyGroup: return "army groups & fronts";
                case Echelon.Army: return "armies";
                case Echelon.Corps: return "corps";
                default: return "divisions";
            }
        }

        // ---------- Selection panel ----------

        void DrawSelection()
        {
            var f = gc.Units.Selected;
            if (f == null) { panelRect = new Rect(); return; }

            panelRect = new Rect(10, TopH + 10, 330, Mathf.Min(Screen.height - TopH - 80, 460));
            Fill(panelRect, Panel);
            Fill(new Rect(panelRect.x, panelRect.y, 4, panelRect.height), f.Side == Side.Soviet ? new Color(0.75f, 0.15f, 0.12f) : new Color(0.55f, 0.57f, 0.6f));

            GUILayout.BeginArea(new Rect(panelRect.x + 14, panelRect.y + 10, panelRect.width - 24, panelRect.height - 20));
            panelScroll = GUILayout.BeginScrollView(panelScroll);

            GUILayout.Label(f.Name, title);
            GUILayout.Label(EchelonText(f) + "  ·  " + NationName(f.Nation), small);
            if (!string.IsNullOrEmpty(f.Commander))
                GUILayout.Label("<b>" + (string.IsNullOrEmpty(f.Rank) ? "" : f.Rank + " ") + f.Commander + "</b>", body);

            if (f.Parent != null)
            {
                GUILayout.Space(4);
                GUILayout.Label("Under", small);
                for (var p = f.Parent; p != null; p = p.Parent)
                    if (GUILayout.Button("  " + p.Name, link)) gc.Units.Select(p);
            }

            GUILayout.Space(6);
            float x, y;
            if (f.TryGetDisplayPos(out x, out y))
            {
                double lon, lat;
                gc.Map.Data.Unproject(x, y, out lon, out lat);
                string where = string.Format(CultureInfo.InvariantCulture, "{0:0.00}° N {1:0.00}° E  ·  {2}", lat, lon, TerrainGrid.Name(gc.World.Grid.TerrainAt(x, y)));
                GUILayout.Label(where, small);
            }
            GUILayout.Label("Status: " + StatusText(f), small);
            DrawStrength(f);
            if (f.Approx) GUILayout.Label("<color=#c8b88a>Position is an estimate, still to be checked against sources.</color>", body);
            if (!string.IsNullOrEmpty(f.Note)) GUILayout.Label(f.Note, body);

            if (f.Children.Count > 0)
            {
                GUILayout.Space(6);
                GUILayout.Label("Subordinates (" + f.Children.Count + ")", small);
                foreach (var c in f.Children)
                {
                    string cmd = string.IsNullOrEmpty(c.Commander) ? "" : "  —  " + c.Commander;
                    if (GUILayout.Button("  " + c.Name + cmd, link)) gc.Units.Select(c);
                }
            }

            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Halt", btn, GUILayout.Width(80))) gc.World.OrderHalt(f);
            if (GUILayout.Button("Centre", btn, GUILayout.Width(80)) && f.TryGetDisplayPos(out x, out y)) gc.Cam.LookAt(new Vector2(x, y), gc.Cam.Cam.orthographicSize);
            if (GUILayout.Button("Close", btn, GUILayout.Width(80))) gc.Units.Select(null);
            GUILayout.EndHorizontal();
            GUILayout.Label("Right-click the map to move. Moving into the enemy attacks.", small);

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void DrawStrength(Formation f)
        {
            float men, men0, tanks, org;
            UnitLayer.Totals(f, out men, out men0, out tanks, out org);
            if (men0 <= 0) return;
            float tanks0 = 0, guns = 0, guns0 = 0, ent = 0; int n = 0;
            foreach (var u in f.SelfAndDescendants())
            {
                tanks0 += u.Tanks0; guns += u.Guns; guns0 += u.Guns0;
                if (u.OnMap) { ent += u.Entrench; n++; }
            }
            GUILayout.Space(4);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "<b>Men</b> {0:#,0} / {1:#,0}   <b>Tanks</b> {2:#,0} / {3:#,0}   <b>Guns</b> {4:#,0}",
                                          men, men0, tanks, tanks0, guns), body);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "Organisation {0:0}%   ·   Dug in {1:0}%", org * 100, n > 0 ? ent / n * 100 : 0), small);
            var r = GUILayoutUtility.GetRect(280, 6);
            Fill(r, new Color(0, 0, 0, 0.6f));
            Fill(new Rect(r.x, r.y, r.width * Mathf.Clamp01(org), r.height), Color.Lerp(new Color(0.9f, 0.25f, 0.15f), new Color(0.45f, 0.85f, 0.35f), org));

            foreach (var u in f.SelfAndDescendants())
            {
                if (!u.OnMap) continue;
                string who = u == f ? "" : u.ShortName + ": ";
                foreach (var e in u.Attacking)
                    GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "<color=#f0a050>{0}attacking {1} at {2:0.0}:1</color>", who, e.ShortName, u.LastRatio), body);
                if (u.AttackedBy.Count > 0)
                {
                    var names = new System.Collections.Generic.List<string>();
                    foreach (var a in u.AttackedBy) names.Add(a.ShortName);
                    GUILayout.Label("<color=#f07060>" + who + "under attack by " + string.Join(", ", names.ToArray()) + "</color>", body);
                }
                if (u.Exhausted) GUILayout.Label("<color=#c8b88a>" + who + "attack worn out, recovering</color>", body);
                if (u.CrossingWait > 0) GUILayout.Label(who + "crossing a river", body);
            }
        }

        // ---------- Battle log ----------

        void DrawLog()
        {
            var ev = gc.World.Events;
            const float W = 400;
            int show = logOpen ? Mathf.Min(8, ev.Count) : 0;
            float h = 26 + show * 20;
            logRect = new Rect(Screen.width - W - 10, Screen.height - 58 - h, W, h);
            Fill(logRect, Panel);
            if (GUI.Button(new Rect(logRect.x + 6, logRect.y + 4, W - 12, 18), (logOpen ? "▾ " : "▸ ") + "Battle log" + (ev.Count > 0 ? " (" + ev.Count + ")" : ""), link)) logOpen = !logOpen;
            for (int i = 0; i < show; i++)
            {
                var e = ev[ev.Count - 1 - i];
                string col = e.Side == Side.Axis ? "#c8ccd2" : "#f08070";
                string line = string.Format(CultureInfo.InvariantCulture, "<color=#9a968a>{0:d MMM HH:mm}</color>  <color={1}>{2}</color>", e.Time, col, e.Text);
                if (GUI.Button(new Rect(logRect.x + 6, logRect.y + 24 + i * 20, W - 12, 19), line, logLine))
                    gc.Cam.LookAt(new Vector2(e.X, e.Y), Mathf.Min(gc.Cam.Cam.orthographicSize, 120f));
            }
        }

        static string EchelonText(Formation f)
        {
            if (f.IsPanzerGroup) return "Panzer group";
            switch (f.Echelon)
            {
                case Echelon.ArmyGroup: return f.Side == Side.Soviet ? "Front" : "Army group";
                case Echelon.Army: return "Army";
                case Echelon.Corps: return f.Kind == UnitKind.Mechanized ? "Mechanized corps" : f.Kind == UnitKind.Armoured ? "Motorized (panzer) corps" : "Corps";
                case Echelon.Division: return "Division";
                default: return "Brigade";
            }
        }

        static string NationName(string code)
        {
            switch (code)
            {
                case "GER": return "Germany";
                case "SOV": return "Soviet Union";
                case "ROM": return "Romania";
                case "HUN": return "Hungary";
                case "FIN": return "Finland";
                case "SVK": return "Slovakia";
                default: return code;
            }
        }

        static string StatusText(Formation f)
        {
            int moving = 0, contact = 0, blocked = 0, retreating = 0, units = 0;
            foreach (var u in f.SelfAndDescendants())
            {
                if (!u.OnMap) continue;
                units++;
                if (u.State == UnitState.Moving) moving++;
                else if (u.State == UnitState.Contact) contact++;
                else if (u.State == UnitState.Blocked) blocked++;
                else if (u.State == UnitState.Retreating) retreating++;
            }
            if (units <= 1)
                return f.State == UnitState.Moving ? "moving" : f.State == UnitState.Contact ? "in contact" : f.State == UnitState.Retreating ? "retreating" :
                       f.State == UnitState.Blocked ? "blocked (water or neutral ground)" : f.Destroyed ? "destroyed" : "holding";
            string s = units + " units on the map";
            if (moving > 0) s += ", " + moving + " moving";
            if (contact > 0) s += ", " + contact + " in contact";
            if (blocked > 0) s += ", " + blocked + " blocked";
            if (retreating > 0) s += ", " + retreating + " retreating";
            return s;
        }

        // ---------- Cursor readout ----------

        void DrawCursorInfo(MapCamera cam)
        {
            var km = cam.ScreenToKm(Input.mousePosition);
            var grid = gc.Map.Grid;
            string line1, line2;
            if (grid.InBounds(km.x, km.y))
            {
                var data = gc.Map.Data;
                double lon, lat;
                data.Unproject(km.x, km.y, out lon, out lat);
                var ter = grid.TerrainAt(km.x, km.y);
                var country = data.Country(grid.CountryAt(km.x, km.y));
                var held = gc.World.Control.AtKm(km.x, km.y);
                line1 = string.Format(CultureInfo.InvariantCulture, "{0:0.000}° N  {1:0.000}° E    ({2:0}, {3:0}) km", lat, lon, km.x, km.y);
                line2 = TerrainGrid.Name(ter) + (country != null ? "  ·  " + country.name : "") +
                        (held == Side.Axis ? "  ·  Axis-held" : held == Side.Soviet ? "  ·  Soviet-held" : "");
            }
            else { line1 = "Off map"; line2 = ""; }

            var r = new Rect(10, Screen.height - 54, 420, 44);
            Fill(r, Panel);
            GUI.Label(new Rect(r.x + 10, r.y + 2, r.width - 20, 20), line1, small);
            GUI.Label(new Rect(r.x + 10, r.y + 21, r.width - 20, 20), line2, barText);
        }

        // ---------- Scale bar ----------

        void DrawScaleBar(MapCamera cam)
        {
            float kmpp = cam.KmPerPixel;
            float[] nice = { 1, 2, 5, 10, 20, 25, 50, 100, 200, 250 };
            float km = nice[0];
            foreach (var n in nice) { if (n / kmpp <= 180) km = n; }
            float px = km / kmpp;

            var r = new Rect(Screen.width - px - 36, Screen.height - 46, px + 26, 36);
            Fill(r, Panel);
            float bx = r.x + 13, by = r.y + 24;
            Fill(new Rect(bx, by, px, 3), Ink);
            Fill(new Rect(bx, by - 6, 2, 9), Ink);
            Fill(new Rect(bx + px - 2, by - 6, 2, 9), Ink);
            Fill(new Rect(bx + px / 2 - 1, by - 3, 2, 6), Ink);
            GUI.Label(new Rect(r.x, r.y + 1, r.width, 18), km + " km", smallCenter);
        }

        // ---------- Help ----------

        void DrawHelp()
        {
            const string text =
                "<b>Map</b>\n" +
                "Pan              WASD / arrows, right- or middle-drag\n" +
                "Fast pan         hold Shift\n" +
                "Zoom             mouse wheel, + / −\n" +
                "Map mode         T terrain,  P political\n" +
                "Grid             G          Home view   H\n\n" +
                "<b>Time</b>\n" +
                "Pause            Space      Speed   1 – 5\n\n" +
                "<b>Units</b>\n" +
                "Select           left-click a counter or HQ plate\n" +
                "Move / attack    right-click the map (into the enemy = attack)\n" +
                "Attack odds      hover an enemy with a unit selected\n" +
                "Halt             Backspace\n" +
                "Deselect         Esc\n" +
                "Detail level     Q up,  E down,  R follow zoom\n" +
                "Leader names     L\n" +
                "Help             F1";
            helpRect = new Rect(Screen.width - 460, TopH + 10, 450, 350);
            Fill(helpRect, Panel);
            GUI.Label(new Rect(helpRect.x + 12, helpRect.y + 8, helpRect.width - 24, helpRect.height - 16), text, help);
        }
    }
}
