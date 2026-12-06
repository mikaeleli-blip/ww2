using System;
using System.Collections.Generic;

namespace WW2.Sim
{
    /// <summary>Size of a formation. The numbers match the count of X's on the NATO size marker.</summary>
    public enum Echelon { Brigade = 1, Division = 2, Corps = 3, Army = 4, ArmyGroup = 5 }

    /// <summary>What the formation fights with; drives the counter symbol and movement speed.</summary>
    public enum UnitKind { Headquarters, Infantry, Mountain, Cavalry, Motorized, Armoured, Mechanized }

    public enum UnitState { Idle, Moving, Contact, Blocked }

    // ---- scenario.json ----

    [Serializable]
    public sealed class ScenarioFile
    {
        public string name;
        public string map;
        /// <summary>ISO local date-time, e.g. 1941-06-22T03:15.</summary>
        public string start;
        public string notes;
        public FormationDef[] formations;
    }

    [Serializable]
    public sealed class FormationDef
    {
        public string id, name, shortName;
        /// <summary>GER, SOV, ROM, HUN, FIN …</summary>
        public string nation;
        /// <summary>Axis or Soviet.</summary>
        public string side;
        /// <summary>ArmyGroup, Front, Army, PanzerGroup, Corps, Division, Brigade.</summary>
        public string echelon;
        /// <summary>Headquarters, Infantry, Mountain, Cavalry, Motorized, Panzer/Armoured, Mechanized.</summary>
        public string kind;
        public string parent;
        public string commander, rank;
        /// <summary>Position in degrees. Leave both at 0 (omit them) for a pure command echelon, which is placed at the centre of its units.</summary>
        public float lon, lat;
        public bool HasPosition { get { return lon != 0 || lat != 0; } }
        /// <summary>True when the position (or other data) is an estimate still to be checked against sources.</summary>
        public bool approx;
        public string note;
    }

    /// <summary>A formation in play: an army group, front, army, corps or division.</summary>
    public sealed class Formation
    {
        public string Id, Name, ShortName, Nation, Commander, Rank, Note;
        public Side Side;
        public Echelon Echelon;
        /// <summary>Panzer groups are army-sized; the flag only changes the label.</summary>
        public bool IsPanzerGroup;
        public UnitKind Kind;
        public bool Approx;

        public Formation Parent;
        public readonly List<Formation> Children = new List<Formation>();

        /// <summary>True when the formation has its own troops on the map (a position it moves). False for pure command echelons.</summary>
        public bool OnMap;
        public float X, Y;
        public float TargetX, TargetY;
        public bool HasOrder;
        public UnitState State;
        /// <summary>0..1, placeholder until equipment and manpower are modelled.</summary>
        public float Strength = 1f;

        /// <summary>Position for display: own position if on the map, else the mean of the subordinate positions.</summary>
        public bool TryGetDisplayPos(out float x, out float y)
        {
            if (OnMap) { x = X; y = Y; return true; }
            float sx = 0, sy = 0; int n = 0;
            foreach (var c in Children)
            {
                float cx, cy;
                if (c.TryGetDisplayPos(out cx, out cy)) { sx += cx; sy += cy; n++; }
            }
            if (n == 0) { x = y = 0; return false; }
            x = sx / n; y = sy / n; return true;
        }

        /// <summary>This formation and every formation below it.</summary>
        public IEnumerable<Formation> SelfAndDescendants()
        {
            yield return this;
            foreach (var c in Children)
                foreach (var d in c.SelfAndDescendants()) yield return d;
        }

        public bool IsDescendantOf(Formation f)
        {
            for (var p = Parent; p != null; p = p.Parent) if (p == f) return true;
            return false;
        }

        public bool IsFast { get { return Kind == UnitKind.Armoured || Kind == UnitKind.Mechanized || Kind == UnitKind.Motorized; } }

        /// <summary>Distance at which this formation engages enemy formations, in km.</summary>
        public float ContactRadiusKm
        {
            get
            {
                switch (Echelon)
                {
                    case Echelon.Brigade: return 4f;
                    case Echelon.Division: return 6f;
                    case Echelon.Corps: return 10f;
                    default: return 14f;
                }
            }
        }

        /// <summary>Radius of ground this formation takes and holds as it advances, in km.</summary>
        public float ControlRadiusKm
        {
            get
            {
                switch (Echelon)
                {
                    case Echelon.Brigade: return 4f;
                    case Echelon.Division: return 6f;
                    case Echelon.Corps: return 11f;
                    default: return 14f;
                }
            }
        }

        /// <summary>Average road-march speed over a full day, km/h, on open ground.</summary>
        public float BaseSpeedKmh
        {
            get
            {
                switch (Kind)
                {
                    case UnitKind.Armoured:
                    case UnitKind.Mechanized:
                    case UnitKind.Motorized: return 3.0f;   // ~70 km/day
                    case UnitKind.Cavalry: return 1.8f;     // ~45 km/day
                    case UnitKind.Mountain: return 1.1f;
                    default: return 1.25f;                  // marching infantry, ~30 km/day
                }
            }
        }

        public override string ToString() { return Name; }

        public static Echelon ParseEchelon(string s, out bool panzerGroup)
        {
            panzerGroup = false;
            switch ((s ?? "").Trim())
            {
                case "ArmyGroup": case "Front": return Echelon.ArmyGroup;
                case "PanzerGroup": panzerGroup = true; return Echelon.Army;
                case "Army": return Echelon.Army;
                case "Corps": return Echelon.Corps;
                case "Brigade": return Echelon.Brigade;
                default: return Echelon.Division;
            }
        }

        public static UnitKind ParseKind(string s)
        {
            switch ((s ?? "").Trim())
            {
                case "Headquarters": case "HQ": return UnitKind.Headquarters;
                case "Mountain": return UnitKind.Mountain;
                case "Cavalry": return UnitKind.Cavalry;
                case "Motorized": return UnitKind.Motorized;
                case "Panzer": case "Armoured": case "Armored": case "Tank": return UnitKind.Armoured;
                case "Mechanized": return UnitKind.Mechanized;
                default: return UnitKind.Infantry;
            }
        }

        public static Side ParseSide(string s) { return s == "Axis" ? Side.Axis : s == "Soviet" ? Side.Soviet : Side.Neutral; }
    }
}
