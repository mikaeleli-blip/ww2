using WW2.Sim;
using UnityEngine;

namespace WW2.Game
{
    /// <summary>
    /// IMGUI map annotations drawn under the counters: night shade, region names, and cities with level of detail.
    /// </summary>
    public sealed class MapLabels : MonoBehaviour
    {
        GameController gc;
        GUIStyle city1, city2, city3, region, halo;
        Texture2D white;
        bool ready;

        public void Bind(GameController controller) { gc = controller; }

        void Styles()
        {
            if (ready) return;
            white = Texture2D.whiteTexture;
            city1 = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(0, 0, 0, 0) };
            city1.normal.textColor = new Color(0.96f, 0.94f, 0.88f);
            city2 = new GUIStyle(city1) { fontSize = 13 };
            city3 = new GUIStyle(city1) { fontSize = 11, fontStyle = FontStyle.Normal };
            region = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Italic, alignment = TextAnchor.MiddleCenter };
            region.normal.textColor = new Color(0.86f, 0.90f, 0.78f, 0.55f);
            halo = new GUIStyle(city1);
            ready = true;
        }

        void Fill(Rect r, Color c)
        {
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(r, white);
            GUI.color = old;
        }

        Vector2 Gui(float x, float y)
        {
            var s = gc.Cam.KmToScreen(new Vector2(x, y));
            return new Vector2(s.x, Screen.height - s.y);
        }

        void OnGUI()
        {
            GUI.depth = 20;
            if (gc == null || gc.Map == null || gc.Map.Data == null) return;
            Styles();

            float dark = gc.Clock.Darkness;
            if (dark > 0.01f) Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0.03f, 0.05f, 0.14f, 0.32f * dark));

            float kmpp = gc.Cam.KmPerPixel;
            var data = gc.Map.Data;
            var view = gc.Cam.ViewKm;

            if (data.regions != null && kmpp < 1.2f && kmpp > 0.08f)
                foreach (var reg in data.regions)
                {
                    if (reg.pts == null || reg.pts.Length < 6) continue;
                    float sx = 0, sy = 0; int n = reg.pts.Length / 2;
                    for (int i = 0; i < n; i++) { sx += reg.pts[2 * i]; sy += reg.pts[2 * i + 1]; }
                    var p = Gui(sx / n, sy / n);
                    GUI.Label(new Rect(p.x - 140, p.y - 12, 280, 24), reg.name.ToUpperInvariant(), region);
                }

            if (data.cities == null) return;
            foreach (var c in data.cities)
            {
                // Capitals always; cities below ~1.1 km/px; towns below ~0.35 km/px
                if (c.tier == 2 && kmpp > 1.1f) continue;
                if (c.tier == 3 && kmpp > 0.35f) continue;
                if (c.x < view.xMin - 10 || c.x > view.xMax + 10 || c.y < view.yMin - 10 || c.y > view.yMax + 10) continue;
                var p = Gui(c.x, c.y);
                float d = c.tier == 1 ? 8 : c.tier == 2 ? 6 : 4;
                Fill(new Rect(p.x - d / 2 - 1, p.y - d / 2 - 1, d + 2, d + 2), new Color(0, 0, 0, 0.85f));
                Fill(new Rect(p.x - d / 2, p.y - d / 2, d, d), new Color(0.96f, 0.94f, 0.88f));

                var st = c.tier == 1 ? city1 : c.tier == 2 ? city2 : city3;
                var r = new Rect(p.x + d / 2 + 4, p.y - 11, 240, 22);
                halo.fontSize = st.fontSize; halo.fontStyle = st.fontStyle;
                halo.normal.textColor = new Color(0, 0, 0, 0.8f);
                for (int i = 0; i < 4; i++)
                {
                    var o = r; o.x += (i & 1) == 0 ? -1 : 1; o.y += (i & 2) == 0 ? -1 : 1;
                    GUI.Label(o, c.name, halo);
                }
                GUI.Label(r, c.name, st);
            }
        }
    }
}
