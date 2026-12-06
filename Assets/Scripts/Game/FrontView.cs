using System.Collections.Generic;
using WW2.Sim;
using UnityEngine;

namespace WW2.Game
{
    /// <summary>
    /// Draws who holds the ground: a tint over each side's territory, a red glow along the Soviet side of the front,
    /// and the frontline itself as a white line with a dark edge. Rebuilt a few times a second when the control grid changes.
    /// </summary>
    public sealed class FrontView : MonoBehaviour
    {
        World world;
        MapCamera cam;
        Material spriteMat;
        Texture2D tex;
        Color32[] pixels;
        MeshRenderer overlay;
        int builtVersion = -1;
        float nextCheck;

        readonly List<LineRenderer> shadows = new List<LineRenderer>();
        readonly List<LineRenderer> cores = new List<LineRenderer>();
        Transform lineRoot;

        const int OrderOverlay = 3, OrderFrontShadow = 20, OrderFrontCore = 21;
        const float ShadowPx = 5.0f, CorePx = 2.2f;
        /// <summary>Depth of the glow behind the line, in control cells (2 km each).</summary>
        const int GlowCells = 9;

        static readonly Color32 AxisTint = new Color32(20, 24, 30, 70);
        static readonly Color32 SovietTint = new Color32(176, 34, 26, 62);
        static readonly Color32 SovietGlow = new Color32(220, 40, 28, 165);
        static readonly Color32 AxisShade = new Color32(8, 10, 14, 120);

        public bool ShowOverlay
        {
            get { return overlay != null && overlay.enabled; }
            set { if (overlay != null) overlay.enabled = value; }
        }

        public void Bind(World w, MapCamera camera)
        {
            world = w; cam = camera;
            spriteMat = new Material(Shader.Find("Sprites/Default"));
            var g = w.Control;
            tex = new Texture2D(g.W, g.H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            pixels = new Color32[g.W * g.H];
            BuildQuad(g.WidthKm, g.HeightKm);
            lineRoot = new GameObject("Frontline").transform;
            lineRoot.SetParent(transform, false);
            cam.Zoomed += UpdateWidths;
            Rebuild();
        }

        void BuildQuad(float w, float h)
        {
            var mesh = new Mesh { name = "ControlQuad" };
            mesh.vertices = new[] { new Vector3(0, 0, 0), new Vector3(w, 0, 0), new Vector3(0, h, 0), new Vector3(w, h, 0) };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateBounds();
            var go = new GameObject("ControlOverlay");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            overlay = go.AddComponent<MeshRenderer>();
            overlay.sharedMaterial = new Material(spriteMat) { mainTexture = tex };
            overlay.sortingOrder = OrderOverlay;
            overlay.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            overlay.receiveShadows = false;
        }

        void Update()
        {
            if (world == null || Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.3f;
            if (world.Control.Version != builtVersion) Rebuild();
        }

        public void Rebuild()
        {
            var g = world.Control;
            builtVersion = g.Version;
            BuildOverlay(g);
            BuildLines(g);
        }

        // ---------- Overlay ----------

        void BuildOverlay(ControlGrid g)
        {
            int W = g.W, H = g.H, n = W * H;
            // Distance (in cells) from the front, by multi-source BFS from cells that touch the other side
            var dist = new byte[n];
            for (int i = 0; i < n; i++) dist[i] = 255;
            var queue = new int[n];
            int qh = 0, qt = 0;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    var s = g.Raw(x, y);
                    if (s != (byte)Side.Axis && s != (byte)Side.Soviet) continue;
                    byte other = s == (byte)Side.Axis ? (byte)Side.Soviet : (byte)Side.Axis;
                    if ((x > 0 && g.Raw(x - 1, y) == other) || (x < W - 1 && g.Raw(x + 1, y) == other) ||
                        (y > 0 && g.Raw(x, y - 1) == other) || (y < H - 1 && g.Raw(x, y + 1) == other))
                    {
                        int i = y * W + x; dist[i] = 0; queue[qt++] = i;
                    }
                }
            while (qh < qt)
            {
                int i = queue[qh++];
                int d = dist[i];
                if (d >= GlowCells) continue;
                int x = i % W, y = i / W;
                byte s = g.RawAt(i);
                if (x > 0) Visit(g, dist, queue, ref qt, i - 1, s, d);
                if (x < W - 1) Visit(g, dist, queue, ref qt, i + 1, s, d);
                if (y > 0) Visit(g, dist, queue, ref qt, i - W, s, d);
                if (y < H - 1) Visit(g, dist, queue, ref qt, i + W, s, d);
            }

            for (int i = 0; i < n; i++)
            {
                byte s = g.RawAt(i);
                if (s == (byte)Side.Soviet)
                {
                    float t = dist[i] > GlowCells ? 0f : 1f - dist[i] / (float)(GlowCells + 1);
                    pixels[i] = Color32.Lerp(SovietTint, SovietGlow, t * t);
                }
                else if (s == (byte)Side.Axis)
                {
                    float t = dist[i] > 3 ? 0f : 1f - dist[i] / 4f;
                    pixels[i] = Color32.Lerp(AxisTint, AxisShade, t);
                }
                else pixels[i] = new Color32(0, 0, 0, 0);
            }
            tex.SetPixels32(pixels);
            tex.Apply(false);
        }

        static void Visit(ControlGrid g, byte[] dist, int[] queue, ref int qt, int j, byte side, int d)
        {
            if (dist[j] != 255 || g.RawAt(j) != side) return;
            dist[j] = (byte)(d + 1);
            queue[qt++] = j;
        }

        // ---------- Frontline ----------

        void BuildLines(ControlGrid g)
        {
            var polys = Frontline.Extract(g);
            for (int k = 0; k < polys.Count; k++)
            {
                if (k >= cores.Count)
                {
                    shadows.Add(NewLine("FrontShadow", new Color(0, 0, 0, 0.6f), OrderFrontShadow));
                    cores.Add(NewLine("Front", new Color(0.97f, 0.95f, 0.90f, 1f), OrderFrontCore));
                }
                var p = polys[k];
                int m = p.Length / 2;
                var v = new Vector3[m];
                for (int i = 0; i < m; i++) v[i] = new Vector3(p[2 * i], p[2 * i + 1], 0);
                foreach (var lr in new[] { shadows[k], cores[k] })
                {
                    lr.positionCount = m;
                    lr.SetPositions(v);
                    lr.enabled = true;
                }
            }
            for (int k = polys.Count; k < cores.Count; k++) { cores[k].enabled = false; shadows[k].enabled = false; }
            lastKmpp = -1;
            UpdateWidths();
        }

        LineRenderer NewLine(string name, Color c, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(lineRoot, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.sharedMaterial = spriteMat;
            lr.startColor = lr.endColor = c;
            lr.numCapVertices = 2;
            lr.numCornerVertices = 2;
            lr.alignment = LineAlignment.TransformZ;
            lr.sortingOrder = order;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        float lastKmpp = -1;

        void UpdateWidths()
        {
            float kmpp = cam.KmPerPixel;
            if (Mathf.Abs(kmpp - lastKmpp) < 1e-5f * kmpp) return;
            lastKmpp = kmpp;
            float s = Mathf.Lerp(1f, 0.75f, Mathf.InverseLerp(0.3f, 1.8f, kmpp));
            foreach (var l in shadows) l.widthMultiplier = ShadowPx * s * kmpp;
            foreach (var l in cores) l.widthMultiplier = CorePx * s * kmpp;
        }
    }
}
