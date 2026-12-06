using System;
using System.Collections.Generic;
using System.Globalization;

namespace WW2.Sim
{
    /// <summary>
    /// The simulation: map, formations, ground control. Plain C#, no Unity. Advance with Tick() once per clock tick.
    /// M2 scope: move orders, terrain/night speed, contact halts, taking ground. Combat and supply come next.
    /// </summary>
    public sealed class World
    {
        public readonly MapFile Map;
        public readonly TerrainGrid Grid;
        public readonly ControlGrid Control;
        public readonly List<Formation> Formations = new List<Formation>();
        /// <summary>Formations on the map (own troops and a position): the things that move, fight and take ground.</summary>
        public readonly List<Formation> Units = new List<Formation>();
        public readonly Dictionary<string, Formation> ById = new Dictionary<string, Formation>();
        public string ScenarioName { get; private set; }
        public DateTime Start { get; private set; }

        public const float ControlCellKm = 2f;

        public World(MapFile map, TerrainGrid grid)
        {
            Map = map; Grid = grid;
            Control = ControlGrid.FromTerrain(grid, map, ControlCellKm);
            Start = GameClock.DefaultStart;
        }

        // ---------- Loading ----------

        /// <summary>Builds formations from a parsed scenario. Returns problems found (unknown parents, off-map units).</summary>
        public List<string> Load(ScenarioFile s)
        {
            var problems = new List<string>();
            ScenarioName = s.name;
            DateTime st;
            if (!string.IsNullOrEmpty(s.start) && DateTime.TryParse(s.start, CultureInfo.InvariantCulture, DateTimeStyles.None, out st)) Start = st;
            if (s.formations == null) return problems;

            foreach (var d in s.formations)
            {
                if (string.IsNullOrEmpty(d.id)) { problems.Add("formation without id: " + d.name); continue; }
                if (ById.ContainsKey(d.id)) { problems.Add("duplicate id: " + d.id); continue; }
                bool pz;
                var f = new Formation
                {
                    Id = d.id, Name = d.name, ShortName = string.IsNullOrEmpty(d.shortName) ? d.name : d.shortName,
                    Nation = d.nation, Commander = d.commander, Rank = d.rank, Note = d.note,
                    Side = Formation.ParseSide(d.side), Echelon = Formation.ParseEchelon(d.echelon, out pz),
                    Kind = Formation.ParseKind(d.kind), Approx = d.approx,
                };
                f.IsPanzerGroup = pz;
                if (d.HasPosition)
                {
                    float x, y;
                    Map.Project(d.lon, d.lat, out x, out y);
                    if (!Grid.InBounds(x, y)) problems.Add(d.id + " is off the map");
                    f.OnMap = true; f.X = f.TargetX = x; f.Y = f.TargetY = y;
                }
                Formations.Add(f);
                ById[f.Id] = f;
            }
            foreach (var d in s.formations)
            {
                Formation f, p;
                if (string.IsNullOrEmpty(d.parent) || !ById.TryGetValue(d.id, out f)) continue;
                if (!ById.TryGetValue(d.parent, out p)) { problems.Add(d.id + ": unknown parent " + d.parent); continue; }
                if (f.Parent != null) continue;
                f.Parent = p; p.Children.Add(f);
            }
            foreach (var f in Formations)
            {
                if (f.OnMap) Units.Add(f);
                else if (f.Children.Count == 0) problems.Add(f.Id + " has no position and no subordinates");
            }
            return problems;
        }

        public IEnumerable<Formation> TopLevel()
        {
            foreach (var f in Formations) if (f.Parent == null) yield return f;
        }

        // ---------- Orders ----------

        /// <summary>
        /// Move a formation so its display position ends at (x, y). Every unit under it shifts by the same offset,
        /// keeping the formation's shape. Targets are clamped to the map.
        /// </summary>
        public void OrderMove(Formation f, float x, float y)
        {
            float cx, cy;
            if (!f.TryGetDisplayPos(out cx, out cy)) return;
            float dx = x - cx, dy = y - cy;
            foreach (var u in f.SelfAndDescendants())
            {
                if (!u.OnMap) continue;
                u.TargetX = Clamp(u.X + dx, 0.5f, Grid.WidthKm - 0.5f);
                u.TargetY = Clamp(u.Y + dy, 0.5f, Grid.HeightKm - 0.5f);
                u.HasOrder = true;
                u.State = UnitState.Moving;
            }
        }

        public void OrderHalt(Formation f)
        {
            foreach (var u in f.SelfAndDescendants())
            {
                if (!u.OnMap) continue;
                u.TargetX = u.X; u.TargetY = u.Y; u.HasOrder = false; u.State = UnitState.Idle;
            }
        }

        // ---------- Simulation ----------

        /// <summary>Speed multiplier for the terrain under a unit.</summary>
        public static float TerrainSpeed(Terrain t, bool fast)
        {
            switch (t)
            {
                case Terrain.Forest: return fast ? 0.55f : 0.7f;
                case Terrain.Hills: return fast ? 0.7f : 0.8f;
                case Terrain.ForestHills: return fast ? 0.4f : 0.55f;
                case Terrain.Urban: return 0.8f;
                case Terrain.Marsh: return fast ? 0.2f : 0.35f;
                case Terrain.Sea:
                case Terrain.Lake: return 0f;
                default: return 1f;
            }
        }

        /// <summary>Advance one tick (15 minutes). darkness: 0 day … 1 night.</summary>
        public void Tick(float darkness)
        {
            float hours = GameClock.HoursPerTick;
            float night = 1f - 0.45f * darkness;

            foreach (var u in Units)
            {
                if (!u.HasOrder) continue;
                float dx = u.TargetX - u.X, dy = u.TargetY - u.Y;
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                if (dist < 0.05f) { Arrive(u); continue; }

                float speed = u.BaseSpeedKmh * TerrainSpeed(Grid.TerrainAt(u.X, u.Y), u.IsFast) * night;
                if (speed <= 0) speed = 0.3f;   // never stuck on a water cell edge
                float step = Math.Min(dist, speed * hours);
                float nx = u.X + dx / dist * step, ny = u.Y + dy / dist * step;

                // Impassable: water, neutral countries
                if (!Passable(nx, ny)) { u.State = UnitState.Blocked; u.HasOrder = false; u.TargetX = u.X; u.TargetY = u.Y; continue; }

                // Contact: an enemy unit within the combined radius stops any move that does not open the distance
                var enemy = NearestEnemyInContact(u, nx, ny);
                if (enemy != null)
                {
                    float d0 = Dist(u.X, u.Y, enemy.X, enemy.Y), d1 = Dist(nx, ny, enemy.X, enemy.Y);
                    if (d1 <= d0) { u.State = UnitState.Contact; continue; }
                }

                u.X = nx; u.Y = ny;
                u.State = UnitState.Moving;
                if (step >= dist - 1e-4f) Arrive(u);
            }

            foreach (var u in Units) TakeGround(u);
            UpdateContactStates();
        }

        void Arrive(Formation u)
        {
            u.X = u.TargetX; u.Y = u.TargetY; u.HasOrder = false; u.State = UnitState.Idle;
        }

        bool Passable(float x, float y)
        {
            if (!Grid.InBounds(x, y)) return false;
            if (TerrainGrid.IsWater(Grid.TerrainAt(x, y))) return false;
            return Map.SideOf(Grid.CountryAt(x, y)) != Side.Neutral || Control.AtKm(x, y) != Side.Neutral;
        }

        /// <summary>Margin added when checking whether a halted unit is still in contact (a halt stops one step short).</summary>
        const float ContactMarginKm = 1.5f;

        Formation NearestEnemyInContact(Formation u, float x, float y, float margin = 0f)
        {
            Formation best = null; float bestD = float.MaxValue;
            foreach (var e in Units)
            {
                if (e.Side == u.Side || e.Side == Side.Neutral) continue;
                float d = Dist(x, y, e.X, e.Y);
                if (d < u.ContactRadiusKm + e.ContactRadiusKm + margin && d < bestD) { best = e; bestD = d; }
            }
            return best;
        }

        void UpdateContactStates()
        {
            foreach (var u in Units)
            {
                if (u.State == UnitState.Moving || u.State == UnitState.Blocked) continue;
                u.State = NearestEnemyInContact(u, u.X, u.Y, ContactMarginKm) != null ? UnitState.Contact : u.HasOrder ? UnitState.Moving : UnitState.Idle;
            }
        }

        /// <summary>A unit takes enemy ground within its control radius, except ground an enemy unit is itself holding.</summary>
        void TakeGround(Formation u)
        {
            if (u.Side == Side.Neutral) return;
            var enemySide = u.Side == Side.Axis ? Side.Soviet : Side.Axis;
            float r = u.ControlRadiusKm, c = Control.CellKm;
            int cx0 = (int)((u.X - r) / c), cx1 = (int)((u.X + r) / c);
            int cy0 = (int)((u.Y - r) / c), cy1 = (int)((u.Y + r) / c);

            // Enemy units close enough to matter
            var near = new List<Formation>();
            foreach (var e in Units) if (e.Side == enemySide && Dist(u.X, u.Y, e.X, e.Y) < r + e.ControlRadiusKm) near.Add(e);

            for (int cy = Math.Max(0, cy0); cy <= Math.Min(Control.H - 1, cy1); cy++)
                for (int cx = Math.Max(0, cx0); cx <= Math.Min(Control.W - 1, cx1); cx++)
                {
                    if (Control.At(cx, cy) != enemySide) continue;
                    float px = (cx + 0.5f) * c, py = (cy + 0.5f) * c;
                    float d = Dist(px, py, u.X, u.Y);
                    if (d > r) continue;
                    bool held = false;
                    foreach (var e in near) if (Dist(px, py, e.X, e.Y) <= Math.Max(e.ControlRadiusKm, d)) { held = true; break; }
                    if (!held) Control.Set(cx, cy, u.Side);
                }
        }

        static float Dist(float ax, float ay, float bx, float by)
        {
            float dx = ax - bx, dy = ay - by;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        static float Clamp(float v, float a, float b) { return v < a ? a : v > b ? b : v; }
    }
}
