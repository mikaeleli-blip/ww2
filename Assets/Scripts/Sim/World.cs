using System;
using System.Collections.Generic;
using System.Globalization;

namespace WW2.Sim
{
    /// <summary>A line for the battle log.</summary>
    public struct BattleEvent
    {
        public DateTime Time;
        public string Text;
        public float X, Y;
        public Side Side;   // side that this is good news for
    }

    /// <summary>One attacker–defender pair fighting this tick.</summary>
    public struct Engagement
    {
        public Formation Attacker, Defender;
        public float Ratio;
        public int River;          // 0 none, 1 minor, 2 major
        public bool Meeting;       // both sides attacking each other
        public float X, Y;         // midpoint, km
    }

    /// <summary>
    /// The simulation: map, formations, ground control, combat. Plain C#, no Unity. Advance with Tick() once per clock tick.
    /// Order per tick: movement → combat → breaking (retreat, trapped, destroyed) → recovery → taking ground.
    /// </summary>
    public sealed class World
    {
        public readonly MapFile Map;
        public readonly TerrainGrid Grid;
        public readonly ControlGrid Control;
        public readonly Rivers Rivers;
        public readonly List<Formation> Formations = new List<Formation>();
        /// <summary>Formations on the map (own troops and a position): the things that move, fight and take ground.</summary>
        public readonly List<Formation> Units = new List<Formation>();
        public readonly Dictionary<string, Formation> ById = new Dictionary<string, Formation>();
        public readonly List<Engagement> Engagements = new List<Engagement>();
        public readonly List<BattleEvent> Events = new List<BattleEvent>();
        public string ScenarioName { get; private set; }
        public DateTime Start { get; private set; }
        public DateTime Now { get; private set; }
        public float Darkness { get; private set; }

        public const float ControlCellKm = 2f;
        public const int MaxEvents = 300;

        public World(MapFile map, TerrainGrid grid)
        {
            Map = map; Grid = grid;
            Control = ControlGrid.FromTerrain(grid, map, ControlCellKm);
            Rivers = new Rivers(map);
            Start = Now = GameClock.DefaultStart;
        }

        // ---------- Loading ----------

        /// <summary>Builds formations from a parsed scenario. Returns problems found (unknown parents, off-map units).</summary>
        public List<string> Load(ScenarioFile s)
        {
            var problems = new List<string>();
            ScenarioName = s.name;
            DateTime st;
            if (!string.IsNullOrEmpty(s.start) && DateTime.TryParse(s.start, CultureInfo.InvariantCulture, DateTimeStyles.None, out st)) Start = Now = st;
            if (s.formations == null) return problems;
            var surprised = Formation.ParseSide(s.surpriseSide);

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
                f.Quality = Tuning.Quality(d.nation);
                if (d.HasPosition)
                {
                    float x, y;
                    Map.Project(d.lon, d.lat, out x, out y);
                    if (!Grid.InBounds(x, y)) problems.Add(d.id + " is off the map");
                    f.OnMap = true; f.X = f.TargetX = x; f.Y = f.TargetY = y;
                    int men, tanks, guns;
                    Formation.DefaultStrength(f.Echelon, f.Kind, out men, out tanks, out guns);
                    f.Men = f.Men0 = d.men > 0 ? d.men : men;
                    f.Tanks = f.Tanks0 = d.tanks > 0 ? d.tanks : tanks;
                    f.Guns = f.Guns0 = d.guns > 0 ? d.guns : guns;
                    if (surprised != Side.Neutral && f.Side == surprised)
                    {
                        if (s.surpriseOrg > 0) f.Org = s.surpriseOrg;
                        f.Entrench = s.surpriseEntrench;
                    }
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

        /// <summary>Adds a unit directly (tests, reinforcements). Fills default strength and quality if none set.</summary>
        public Formation AddUnit(Formation f)
        {
            f.OnMap = true;
            f.TargetX = f.X; f.TargetY = f.Y;
            if (f.Men0 == 0)
            {
                int men, tanks, guns;
                Formation.DefaultStrength(f.Echelon, f.Kind, out men, out tanks, out guns);
                if (f.Men == 0) f.Men = men;
                if (f.Tanks == 0) f.Tanks = tanks;
                if (f.Guns == 0) f.Guns = guns;
                f.Men0 = f.Men; f.Tanks0 = f.Tanks; f.Guns0 = f.Guns;
            }
            if (f.Quality == 1f && !string.IsNullOrEmpty(f.Nation)) f.Quality = Tuning.Quality(f.Nation);
            Formations.Add(f); Units.Add(f); ById[f.Id] = f;
            return f;
        }

        public IEnumerable<Formation> TopLevel()
        {
            foreach (var f in Formations) if (f.Parent == null) yield return f;
        }

        // ---------- Orders ----------

        /// <summary>
        /// Move a formation so its display position ends at (x, y). Every unit under it shifts by the same offset,
        /// keeping the formation's shape. Moving into enemy units is an attack. Retreating units ignore orders until they arrive.
        /// </summary>
        public void OrderMove(Formation f, float x, float y)
        {
            float cx, cy;
            if (!f.TryGetDisplayPos(out cx, out cy)) return;
            float dx = x - cx, dy = y - cy;
            foreach (var u in f.SelfAndDescendants())
            {
                if (!u.OnMap || u.Destroyed || u.State == UnitState.Retreating) continue;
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
                if (!u.OnMap || u.Destroyed || u.State == UnitState.Retreating) continue;
                u.TargetX = u.X; u.TargetY = u.Y; u.HasOrder = false; u.State = UnitState.Idle; u.CrossingWait = 0; u.CrossReady = false;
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
        public void Tick(float darkness) { Tick(darkness, Now.AddMinutes(GameClock.MinutesPerTick)); }

        public void Tick(float darkness, DateTime now)
        {
            Now = now;
            Darkness = darkness;
            Move(darkness);
            Fight(darkness);
            Break();
            Recover();
            foreach (var u in Units) TakeGround(u);
            UpdateContactStates();
        }

        // ---------- Movement ----------

        void Move(float darkness)
        {
            float hours = GameClock.HoursPerTick;
            float night = 1f - 0.45f * darkness;

            foreach (var u in Units)
            {
                if (!u.HasOrder) continue;
                bool retreating = u.State == UnitState.Retreating;
                if (u.CrossingWait > 0)
                {
                    if (--u.CrossingWait == 0) u.CrossReady = true;
                    continue;
                }
                float dx = u.TargetX - u.X, dy = u.TargetY - u.Y;
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                if (dist < 0.05f) { Arrive(u); continue; }

                float speed = u.BaseSpeedKmh * TerrainSpeed(Grid.TerrainAt(u.X, u.Y), u.IsFast) * night;
                if (retreating) speed = Math.Max(speed * 1.2f, Tuning.MinRetreatKmh);
                if (speed <= 0) speed = 0.3f;   // never stuck on a water cell edge
                float step = Math.Min(dist, speed * hours);
                float nx = u.X + dx / dist * step, ny = u.Y + dy / dist * step;

                // Impassable: water, neutral countries
                if (!Passable(nx, ny))
                {
                    if (retreating) { Arrive(u); continue; }
                    u.State = UnitState.Blocked; u.HasOrder = false; u.TargetX = u.X; u.TargetY = u.Y; continue;
                }

                // Contact: an enemy unit within the combined radius stops any move that does not open the distance
                if (!retreating)
                {
                    var enemy = NearestEnemyInContact(u, nx, ny);
                    if (enemy != null)
                    {
                        float d0 = Dist(u.X, u.Y, enemy.X, enemy.Y), d1 = Dist(nx, ny, enemy.X, enemy.Y);
                        if (d1 <= d0) { u.State = UnitState.Contact; continue; }
                    }
                }

                // Major rivers take time to cross
                string river;
                if (Rivers.Crossing(u.X, u.Y, nx, ny, out river) == 2 && !u.CrossReady)
                {
                    u.CrossingWait = Tuning.MajorRiverCrossingTicks;
                    continue;
                }
                u.CrossReady = false;

                u.X = nx; u.Y = ny;
                u.Entrench = 0;
                if (!retreating) u.State = UnitState.Moving;
                if (step >= dist - 1e-4f) Arrive(u);
            }
        }

        void Arrive(Formation u)
        {
            u.X = u.TargetX; u.Y = u.TargetY; u.HasOrder = false; u.State = UnitState.Idle; u.CrossReady = false;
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
                if (u.State == UnitState.Moving || u.State == UnitState.Blocked || u.State == UnitState.Retreating) continue;
                u.State = NearestEnemyInContact(u, u.X, u.Y, ContactMarginKm) != null ? UnitState.Contact : u.HasOrder ? UnitState.Moving : UnitState.Idle;
            }
        }

        // ---------- Combat ----------

        bool CanAttack(Formation u)
        {
            return u.HasOrder && u.State != UnitState.Retreating && !u.Exhausted && u.Org >= Tuning.ExhaustedOrg && u.CrossingWait == 0;
        }

        /// <summary>Is u's move order taking it towards e (within 60° of the line to e)?</summary>
        static bool Heading(Formation u, Formation e)
        {
            float tx = u.TargetX - u.X, ty = u.TargetY - u.Y, ex = e.X - u.X, ey = e.Y - u.Y;
            float tl = (float)Math.Sqrt(tx * tx + ty * ty), el = (float)Math.Sqrt(ex * ex + ey * ey);
            if (tl < 0.5f || el < 1e-3f) return false;
            return (tx * ex + ty * ey) / (tl * el) > 0.5f;
        }

        /// <summary>Raw firepower. Attacking tanks lose value in close terrain (the defender's ground).</summary>
        static float Power(Formation u, bool attacking, Terrain ground)
        {
            float tankMod = 1f;
            if (attacking)
            {
                if (ground == Terrain.Forest || ground == Terrain.ForestHills || ground == Terrain.Marsh || ground == Terrain.Urban) tankMod = Tuning.TanksInCloseTerrain;
                else if (ground == Terrain.Hills) tankMod = Tuning.TanksInHills;
            }
            return u.Men / 1000f + u.Guns * Tuning.GunValue + u.Tanks * Tuning.TankValue * tankMod;
        }

        /// <summary>Attack value of a against d with every modifier (terrain for tanks, organisation, night, rivers).</summary>
        public float AttackValue(Formation a, Formation d, float darkness, out int river)
        {
            string rn;
            river = Rivers.Crossing(a.X, a.Y, d.X, d.Y, out rn);
            float v = Power(a, true, Grid.TerrainAt(d.X, d.Y)) * a.Quality * (float)Math.Sqrt(Math.Max(a.Org, 0.05f));
            v *= 1f - (1f - Tuning.NightAttack) * darkness;
            v *= Tuning.AirSupport(a.Side, darkness);
            if (river == 2) v *= Tuning.MajorRiverAttack; else if (river == 1) v *= Tuning.MinorRiverAttack;
            return v;
        }

        /// <summary>Defence value of d with terrain and entrenchment (dropped in a meeting engagement).</summary>
        public float DefenceValue(Formation d, bool meeting)
        {
            float v = Power(d, false, Terrain.Plain) * d.Quality * (float)Math.Sqrt(Math.Max(d.Org, 0.05f));
            if (!meeting || !Tuning.MeetingEngagementNoTerrain)
                v *= Tuning.TerrainDefence(Grid.TerrainAt(d.X, d.Y)) * (1f + Tuning.EntrenchBonus * d.Entrench);
            if (d.State == UnitState.Retreating) v *= Tuning.RetreatingDefence;
            return v;
        }

        /// <summary>Odds a would get attacking d right now (for the UI).</summary>
        public float Odds(Formation a, Formation d)
        {
            int river;
            return AttackValue(a, d, Darkness, out river) / Math.Max(DefenceValue(d, false), 1e-3f);
        }

        readonly Dictionary<Formation, float> orgHit = new Dictionary<Formation, float>();
        readonly Dictionary<Formation, float> tankRate = new Dictionary<Formation, float>();

        void Fight(float darkness)
        {
            Engagements.Clear();
            foreach (var u in Units) { u.Attacking.Clear(); u.AttackedBy.Clear(); }

            // Who attacks whom: a unit with a move order that brings it closer to an enemy in contact
            foreach (var u in Units)
            {
                if (!CanAttack(u)) continue;
                foreach (var e in Units)
                {
                    if (e.Side == u.Side || e.Side == Side.Neutral) continue;
                    float d = Dist(u.X, u.Y, e.X, e.Y);
                    if (d > u.ContactRadiusKm + e.ContactRadiusKm + ContactMarginKm) continue;
                    if (!Heading(u, e)) continue;
                    u.Attacking.Add(e); e.AttackedBy.Add(u);
                }
            }

            orgHit.Clear(); tankRate.Clear();
            foreach (var a in Units)
            {
                foreach (var d in a.Attacking)
                {
                    bool meeting = d.Attacking.Contains(a);
                    int river;
                    // Frontage: each side only brings the part of itself that faces the other
                    float attWidth = 0;
                    foreach (var x in d.AttackedBy) attWidth += x.FrontageKm;
                    float defShare = a.FrontageKm / Math.Max(d.FrontageKm, attWidth);                 // of d, facing a
                    float attShare = Math.Min(1f, d.FrontageKm / a.FrontageKm) / a.Attacking.Count;   // of a, facing d
                    float att = AttackValue(a, d, darkness, out river) * attShare;
                    float def = DefenceValue(d, meeting) * defShare;
                    float ratio = Clamp(att / Math.Max(def, 1e-3f), 0.05f, 20f);
                    float k = (float)Math.Pow(ratio, Tuning.RatioExp);
                    // Organisation loss is spread over the whole unit, so scale it by the share that is fighting
                    Hit(d, Math.Min(Tuning.MaxOrgLossPerTick, Tuning.DefOrgLoss * k) * Math.Min(1f, defShare * d.AttackedBy.Count), Tuning.TanksPerOrgDefender);
                    Hit(a, Math.Min(Tuning.MaxOrgLossPerTick, Tuning.AttOrgLoss / k) * Math.Min(1f, attShare * a.Attacking.Count), Tuning.TanksPerOrgAttacker);
                    a.LastRatio = ratio;
                    Engagements.Add(new Engagement { Attacker = a, Defender = d, Ratio = ratio, River = river, Meeting = meeting,
                                                     X = (a.X + d.X) / 2, Y = (a.Y + d.Y) / 2 });
                }
            }
            foreach (var kv in orgHit)
            {
                var u = kv.Key;
                // Casualties follow the organisation actually lost; once a unit has none left, pursuit costs a fraction more
                float lost = Math.Min(kv.Value, u.Org) + Math.Max(0f, kv.Value - u.Org) * Tuning.PursuitShare;
                u.Org = Math.Max(0f, u.Org - kv.Value);
                u.Men = Math.Max(0, u.Men - u.Men * lost * Tuning.MenPerOrg);
                u.Tanks = Math.Max(0, u.Tanks - u.Tanks * lost * tankRate[u]);
                u.Guns = Math.Max(0, u.Guns - u.Guns * lost * Tuning.GunsPerOrg);
            }
        }

        void Hit(Formation u, float org, float tanksPerOrg)
        {
            float cur;
            orgHit.TryGetValue(u, out cur);
            orgHit[u] = cur + org;
            tankRate[u] = tanksPerOrg;
        }

        // ---------- Breaking ----------

        readonly List<Formation> dead = new List<Formation>();

        void Break()
        {
            dead.Clear();
            foreach (var u in Units)
            {
                if (u.Attacking.Count > 0 && !u.Exhausted && u.Org < Tuning.ExhaustedOrg)
                {
                    u.Exhausted = true;
                    Log(u.ShortName + "'s attack stalls " + Near(u.X, u.Y), u.X, u.Y, Other(u.Side));
                }
                if (u.AttackedBy.Count > 0 && u.State != UnitState.Retreating && u.Org < Tuning.RetreatOrg) Retreat(u);
                if (u.Men < Tuning.DestroyedBelow * u.Men0) dead.Add(u);
            }
            foreach (var u in dead) Destroy(u);
        }

        static float RetreatKm(Formation u)
        {
            switch (u.Echelon)
            {
                case Echelon.Brigade:
                case Echelon.Division: return 6f;
                case Echelon.Corps: return 8f;
                default: return 10f;
            }
        }

        static readonly float[] RetreatAngles = { 0, 30, -30, 60, -60, 90, -90 };

        void Retreat(Formation u)
        {
            // Away from the centre of the attackers
            float ax = 0, ay = 0;
            foreach (var a in u.AttackedBy) { ax += a.X; ay += a.Y; }
            ax /= u.AttackedBy.Count; ay /= u.AttackedBy.Count;
            float dx = u.X - ax, dy = u.Y - ay, len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-3f) { dx = u.Side == Side.Soviet ? 1 : -1; dy = 0; len = 1; }
            dx /= len; dy /= len;
            float dist = RetreatKm(u);

            foreach (var deg in RetreatAngles)
            {
                double r = deg * Math.PI / 180;
                float rx = (float)(dx * Math.Cos(r) - dy * Math.Sin(r)), ry = (float)(dx * Math.Sin(r) + dy * Math.Cos(r));
                float tx = u.X + rx * dist, ty = u.Y + ry * dist;
                if (!SafeGround(u, tx, ty) || !SafeGround(u, u.X + rx * dist * 0.5f, u.Y + ry * dist * 0.5f)) continue;
                u.TargetX = tx; u.TargetY = ty; u.HasOrder = true; u.State = UnitState.Retreating;
                u.Entrench = 0; u.CrossingWait = 0; u.CrossReady = false;
                Log(u.ShortName + " falls back " + Near(u.X, u.Y), u.X, u.Y, Other(u.Side));
                return;
            }

            // Nowhere to go: the unit is trapped and mauled
            u.Men -= u.Men * Tuning.TrappedLoss;
            u.Tanks -= u.Tanks * Tuning.TrappedLoss;
            u.Guns -= u.Guns * Tuning.TrappedLoss;
            u.Org = Math.Max(u.Org, 0.15f);
            Log(u.ShortName + " is trapped " + Near(u.X, u.Y), u.X, u.Y, Other(u.Side));
        }

        /// <summary>Own ground, passable, and not inside an enemy unit's reach.</summary>
        bool SafeGround(Formation u, float x, float y)
        {
            if (!Passable(x, y) || Control.AtKm(x, y) != u.Side) return false;
            foreach (var e in Units)
                if (e.Side != u.Side && e.Side != Side.Neutral && Dist(x, y, e.X, e.Y) < e.ContactRadiusKm + u.ContactRadiusKm * 0.5f) return false;
            return true;
        }

        void Destroy(Formation u)
        {
            u.Destroyed = true;
            u.OnMap = false;
            u.HasOrder = false;
            u.Attacking.Clear(); u.AttackedBy.Clear();
            Units.Remove(u);
            Log(u.Name + " destroyed " + Near(u.X, u.Y), u.X, u.Y, Other(u.Side));
        }

        // ---------- Recovery ----------

        void Recover()
        {
            foreach (var u in Units)
            {
                if (!u.InCombat)
                {
                    float r = u.State == UnitState.Contact ? Tuning.OrgRecoverContact
                            : u.HasOrder ? Tuning.OrgRecoverMoving : Tuning.OrgRecoverIdle;
                    u.Org = Math.Min(1f, u.Org + r);
                }
                if (u.Exhausted && u.Org >= Tuning.ResumeOrg) u.Exhausted = false;
                if (!u.HasOrder && u.State != UnitState.Retreating) u.Entrench = Math.Min(1f, u.Entrench + Tuning.EntrenchPerTick);
            }
        }

        // ---------- Ground ----------

        /// <summary>A unit takes enemy ground within its control radius, except ground an enemy unit is itself holding.</summary>
        void TakeGround(Formation u)
        {
            if (u.Side == Side.Neutral || u.State == UnitState.Retreating) return;
            var enemySide = Other(u.Side);
            float r = u.ControlRadiusKm, c = Control.CellKm;
            int cx0 = (int)((u.X - r) / c), cx1 = (int)((u.X + r) / c);
            int cy0 = (int)((u.Y - r) / c), cy1 = (int)((u.Y + r) / c);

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

        // ---------- Log ----------

        void Log(string text, float x, float y, Side goodFor)
        {
            Events.Add(new BattleEvent { Time = Now, Text = text.Trim(), X = x, Y = y, Side = goodFor });
            if (Events.Count > MaxEvents) Events.RemoveRange(0, Events.Count - MaxEvents);
        }

        /// <summary>"near Grodno" for the closest city within 60 km, else empty.</summary>
        public string Near(float x, float y)
        {
            if (Map.cities == null) return "";
            CityDef best = null; float bd = 60f;
            foreach (var c in Map.cities)
            {
                float d = Dist(x, y, c.x, c.y) + (c.tier - 1) * 6f;   // prefer bigger places at similar distance
                if (d < bd) { bd = d; best = c; }
            }
            return best == null ? "" : "near " + best.name;
        }

        public static Side Other(Side s) { return s == Side.Axis ? Side.Soviet : s == Side.Soviet ? Side.Axis : Side.Neutral; }

        static float Dist(float ax, float ay, float bx, float by)
        {
            float dx = ax - bx, dy = ay - by;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        static float Clamp(float v, float a, float b) { return v < a ? a : v > b ? b : v; }
    }
}
