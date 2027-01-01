using UnityEngine;

namespace SiegeLines.Core
{
    /// <summary>Owner ids used everywhere. 0 = neutral, 1 = the player, 2..4 = AI factions.</summary>
    public static class Owners
    {
        public const int Neutral = 0;
        public const int Player = 1;
        public const int Max = 5;

        static readonly Color[] colors =
        {
            new Color(0.82f, 0.80f, 0.74f), // neutral: warm stone
            new Color(0.22f, 0.52f, 0.95f), // player: blue
            new Color(0.93f, 0.27f, 0.27f), // red
            new Color(0.98f, 0.80f, 0.20f), // yellow
            new Color(0.62f, 0.36f, 0.90f), // purple
        };

        static readonly string[] names = { "Neutral", "You", "Crimson", "Gold", "Violet" };

        public static Color ColorOf(int owner) => colors[Mathf.Clamp(owner, 0, Max - 1)];

        /// <summary>The player's team colour is a cosmetic choice (Shop).</summary>
        public static void SetPlayerColor(Color c)
        {
            colors[Player] = c;
            Materials.RefreshOwner(Player);
        }
        public static string NameOf(int owner) => names[Mathf.Clamp(owner, 0, Max - 1)];
    }

    /// <summary>
    /// Building kinds. New kinds are only ever appended, so level files and saved battles keep their numbers.
    /// Ballista, Bastion and Beacon unlock through the campaign (<see cref="Unlocks"/>).
    /// </summary>
    public enum BuildingType { Barracks = 0, Factory = 1, Tower = 2, Headquarters = 3, Ballista = 4, Bastion = 5, Beacon = 6 }

    /// <summary>What a marching column is made of. The player picks one per send; the AI picks per attack.</summary>
    public enum TroopKind { Infantry = 0, Runner = 1, Shield = 2, Ram = 3 }

    /// <summary>
    /// Skills of each troop kind, as multipliers on the plain infantryman (all 1):
    ///  • Runner: 1.6× speed, but light: 0.7 in field clashes and 0.8 against buildings.
    ///  • Shield: 0.7× speed, 1.5 in field clashes, and tower/ballista shots do half damage.
    ///  • Ram: 0.6× speed, 0.5 in field clashes, 1.25 against buildings and ignores fortification
    ///    (tower/HQ/bastion defence above 1 and the bastion's shield have no effect on it).
    /// </summary>
    public struct TroopStats
    {
        public float speed;        // × GameConfig.TroopSpeed
        public float clash;        // strength per troop when columns meet on the field
        public float siege;        // damage per troop against a building (before defence)
        public float shotDamage;   // × damage taken from tower and ballista shots
        public bool ignoresFort;   // defence is capped at 1 (no tower/HQ/bastion bonus)

        public static TroopStats For(TroopKind k)
        {
            switch (k)
            {
                case TroopKind.Runner: return new TroopStats { speed = 1.6f, clash = 0.7f, siege = 0.8f, shotDamage = 1f, ignoresFort = false };
                case TroopKind.Shield: return new TroopStats { speed = 0.7f, clash = 1.5f, siege = 1f, shotDamage = 0.5f, ignoresFort = false };
                case TroopKind.Ram: return new TroopStats { speed = 0.6f, clash = 0.5f, siege = 1.25f, shotDamage = 1f, ignoresFort = true };
                default: return new TroopStats { speed = 1f, clash = 1f, siege = 1f, shotDamage = 1f, ignoresFort = false };
            }
        }

        public const int KindCount = 4;
    }

    public enum Difficulty { Easy = 0, Medium = 1, Hard = 2 }

    public enum GameMode { Campaign = 0, Endless = 1, TimeChallenge = 2, Survival = 3, Daily = 4, Demo = 5 }

    public enum EnvironmentTheme { Grassland = 0, Desert = 1, Snow = 2, Forest = 3, Industrial = 4, Volcanic = 5 }

    /// <summary>Balance numbers for each building type. Tuned in one place.</summary>
    public struct BuildingStats
    {
        public float production;   // troops per second at level 1
        public int capacity;       // production stops at this count (level 1)
        public float defense;      // incoming enemy troops are divided by this
        public float fireRate;     // shots per second at passing enemy squads (0 = none)
        public float fireRange;
        public int shotDamage;     // troops each shot removes (1 for towers and HQs)
        public float auraRadius;   // bastion: own buildings this close get auraDefense (0 = none)
        public float auraDefense;
        public float sendRange;    // × GameConfig.LinkRange for sends that start here
        public float sendSpeed;    // × speed of troops that leave from here

        public static BuildingStats For(BuildingType t)
        {
            var s = Base(t);
            if (s.shotDamage == 0) s.shotDamage = 1;
            if (s.sendRange == 0f) s.sendRange = 1f;
            if (s.sendSpeed == 0f) s.sendSpeed = 1f;
            if (s.auraDefense == 0f) s.auraDefense = 1f;
            return s;
        }

        static BuildingStats Base(BuildingType t)
        {
            switch (t)
            {
                // long-range bolt thrower: slow, but hits from far away and takes two troops per bolt
                case BuildingType.Ballista:     return new BuildingStats { production = 0.4f, capacity = 25, defense = 1.2f,  fireRate = 0.5f, fireRange = 3.8f, shotDamage = 2 };
                // shield wall: tough itself, and own buildings nearby defend 30% better
                case BuildingType.Bastion:      return new BuildingStats { production = 0.6f, capacity = 35, defense = 1.6f,  fireRate = 0f,   fireRange = 0f, auraRadius = 2.9f, auraDefense = 1.3f };
                // signal beacon: sends reach 35% farther and its troops march 40% faster
                case BuildingType.Beacon:       return new BuildingStats { production = 0.8f, capacity = 30, defense = 0.9f,  fireRate = 0f,   fireRange = 0f, sendRange = 1.35f, sendSpeed = 1.4f };
                case BuildingType.Factory:      return new BuildingStats { production = 1.8f, capacity = 30, defense = 0.85f, fireRate = 0f,   fireRange = 0f };
                case BuildingType.Tower:        return new BuildingStats { production = 0.5f, capacity = 30, defense = 1.5f,  fireRate = 1.2f, fireRange = 2.6f };
                case BuildingType.Headquarters: return new BuildingStats { production = 1.4f, capacity = 80, defense = 1.3f,  fireRate = 0.6f, fireRange = 2.2f };
                default:                        return new BuildingStats { production = 1.0f, capacity = 40, defense = 1.0f,  fireRate = 0f,   fireRange = 0f };
            }
        }
    }

    public static class GameConfig
    {
        public const string Version = "1.2.0";
        /// <summary>Android versionCode: bump for every Play upload.</summary>
        public const int VersionCode = 3;
        public const int CampaignLevelCount = 100;
        public const int MaxBuildingLevel = 3;

        // Map space (world units, XZ plane). Portrait: narrow X, tall Z.
        public const float MapHalfWidth = 4.5f;
        public const float MapHalfDepth = 8f;

        public const float LinkRange = 7.5f;        // max distance a building can send troops
        public const float TroopSpeed = 1.6f;       // world units per second
        public const int TroopsPerSquad = 5;        // troops carried by one marching packet
        public const float SquadEmitInterval = 0.1f;
        public const float BuildingRadius = 0.55f;

        public static float LevelProductionMultiplier(int level) => 1f + 0.5f * (level - 1);
        public static float LevelCapacityMultiplier(int level) => 1f + 0.5f * (level - 1);
        public static int UpgradeCost(int fromLevel) => fromLevel == 1 ? 10 : 20;

        public static readonly float[] SendFractions = { 0.25f, 0.5f, 0.75f, 1f };
    }
}
