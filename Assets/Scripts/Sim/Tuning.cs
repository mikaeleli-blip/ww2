namespace WW2.Sim
{
    /// <summary>
    /// Every combat and movement number in one place. These are game-balance values, not historical data;
    /// change them freely and run tools/test_sim.sh to see what breaks.
    /// </summary>
    public static class Tuning
    {
        // ---- Quality (doctrine, training, command and control in summer 1941) ----
        public static float Quality(string nation)
        {
            switch (nation)
            {
                case "GER": return 1.0f;
                case "FIN": return 0.95f;
                case "HUN": return 0.7f;
                case "ROM": return 0.65f;
                case "SVK": return 0.6f;
                case "SOV": return 0.55f;   // purged officer corps, poor radios, units out of position
                default: return 0.7f;
            }
        }

        // ---- Firepower: power = men/1000 + guns*GunValue + tanks*TankValue ----
        public const float GunValue = 0.08f;
        public const float TankValue = 0.10f;
        /// <summary>Attacking tanks in forest, marsh or towns count for this much.</summary>
        public const float TanksInCloseTerrain = 0.5f;
        public const float TanksInHills = 0.8f;

        // ---- Air (placeholder until the air war is modelled) ----
        /// <summary>
        /// Daytime attack multiplier from close air support. Summer 1941: the Luftwaffe owns the sky
        /// (the VVS lost ~1,200 aircraft on 22 June alone), so Axis attacks get help and Soviet ones don't.
        /// </summary>
        public static float AirSupport(Side side, float darkness)
        {
            float day = 1f - darkness;
            return side == Side.Axis ? 1f + 0.25f * day : 1f;
        }

        // ---- Modifiers ----
        public const float NightAttack = 0.6f;
        public const float MajorRiverAttack = 0.55f;
        public const float MinorRiverAttack = 0.85f;
        /// <summary>Full entrenchment adds this much to defence.</summary>
        public const float EntrenchBonus = 0.5f;
        public const float RetreatingDefence = 0.6f;
        /// <summary>Both sides attacking each other (meeting engagement): neither gets terrain or entrenchment.</summary>
        public const bool MeetingEngagementNoTerrain = true;

        public static float TerrainDefence(Terrain t)
        {
            switch (t)
            {
                case Terrain.Forest: return 1.25f;
                case Terrain.Hills: return 1.25f;
                case Terrain.ForestHills: return 1.5f;
                case Terrain.Urban: return 1.5f;
                case Terrain.Marsh: return 1.35f;
                default: return 1f;
            }
        }

        // ---- Attrition per 15-minute tick, at a 1:1 force ratio ----
        // Calibration: at 1:1 the attack wears out in ~14 h and the defender holds; at 2:1 the defender breaks in
        // ~13 h; the break-even is about 1.3:1. Several attackers on one defender add up (concentration pays).
        /// <summary>Defender organisation loss per tick = DefOrgLoss * ratio^RatioExp.</summary>
        public const float DefOrgLoss = 0.008f;
        /// <summary>Attacker organisation loss per tick = AttOrgLoss / ratio^RatioExp.</summary>
        public const float AttOrgLoss = 0.012f;
        public const float RatioExp = 0.8f;
        public const float MaxOrgLossPerTick = 0.08f;
        /// <summary>Losing all organisation in a fight costs this share of men, tanks and guns.</summary>
        public const float MenPerOrg = 0.08f, TanksPerOrgAttacker = 0.12f, TanksPerOrgDefender = 0.10f, GunsPerOrg = 0.05f;

        /// <summary>Organisation loss beyond zero (a broken unit still being hit) counts this much towards casualties.</summary>
        public const float PursuitShare = 0.3f;

        // ---- Breaking ----
        /// <summary>A defender under attack retreats when organisation falls below this.</summary>
        public const float RetreatOrg = 0.25f;
        /// <summary>An attacker stops attacking below this, and resumes once back above ResumeOrg.</summary>
        public const float ExhaustedOrg = 0.3f, ResumeOrg = 0.6f;
        /// <summary>A unit that cannot retreat loses this share of men, tanks and guns.</summary>
        public const float TrappedLoss = 0.15f;
        /// <summary>Below this share of its starting men a unit is destroyed.</summary>
        public const float DestroyedBelow = 0.2f;

        // ---- Recovery per tick ----
        /// <summary>Idle: from broken (0) to full in ~1.3 days; moving or in contact much slower.</summary>
        public const float OrgRecoverIdle = 0.008f, OrgRecoverMoving = 0.003f, OrgRecoverContact = 0.002f;
        /// <summary>Fully dug in after ~2.6 days holding still.</summary>
        public const float EntrenchPerTick = 0.004f;

        // ---- Movement ----
        /// <summary>Ticks spent crossing a major river (bridging, ferrying).</summary>
        public const int MajorRiverCrossingTicks = 3;
        /// <summary>Retreating units move at least this fast (km/h), whatever the ground.</summary>
        public const float MinRetreatKmh = 1.2f;
    }
}
