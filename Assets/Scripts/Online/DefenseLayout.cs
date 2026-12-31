using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SiegeLines.Core;
using SiegeLines.Gameplay;
using UnityEngine;

namespace SiegeLines.Online
{
    /// <summary>One building in a published defence. Coordinates are in tenths of a world unit, so they round-trip exactly.</summary>
    [Serializable]
    public struct DefenseBuilding
    {
        public BuildingType type;
        public int x10;   // -40 .. 40
        public int z10;   //   6 .. 69 (the top half of the map; the attacker comes from the bottom)
        public int level; // 1 .. 3

        public DefenseBuilding(BuildingType type, int x10, int z10, int level = 1)
        { this.type = type; this.x10 = x10; this.z10 = z10; this.level = level; }

        public Vector2 Position => new Vector2(x10 / 10f, z10 / 10f);
    }

    /// <summary>
    /// A player's base for online battles: the buildings the defence AI holds when someone attacks.
    /// Stored as a short string ("t,x,z,l;…") so it fits the size caps in the Firestore rules and is
    /// the same bytes on every phone.
    /// </summary>
    [Serializable]
    public class DefenseLayout
    {
        public List<DefenseBuilding> buildings = new List<DefenseBuilding>();

        public DefenseLayout Clone() => new DefenseLayout { buildings = new List<DefenseBuilding>(buildings) };

        public string Encode()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                if (i > 0) sb.Append(';');
                sb.Append((int)b.type).Append(',').Append(b.x10.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(b.z10.ToString(CultureInfo.InvariantCulture)).Append(',').Append(b.level);
            }
            return sb.ToString();
        }

        /// <summary>Parses <see cref="Encode"/> output. Returns null for anything malformed (never throws).</summary>
        public static DefenseLayout Decode(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length > LayoutRules.MaxCodeLength) return null;
            var l = new DefenseLayout();
            foreach (var part in code.Split(';'))
            {
                var f = part.Split(',');
                if (f.Length != 4) return null;
                if (!int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) ||
                    !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ||
                    !int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int z) ||
                    !int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int lv)) return null;
                if (t < 0 || t > (int)BuildingType.Beacon) return null;
                l.buildings.Add(new DefenseBuilding((BuildingType)t, x, z, lv));
                if (l.buildings.Count > LayoutRules.MaxBuildings) return null;
            }
            return l;
        }
    }

    /// <summary>
    /// Build rules for online defences, shared by the editor, publishing, matchmaking and replay
    /// checks: the same spacing, map bounds, "at most two of each new structure" and link-range
    /// connectivity the campaign generator uses, plus a point budget so nobody can stack the map.
    /// </summary>
    public static class LayoutRules
    {
        public const int MinBuildings = 3;
        public const int MaxBuildings = 10;
        public const int Budget = 60;
        public const int MaxTowers = 3;
        public const int MaxEachNewStructure = 2;   // as in Campaign.AddNewStructures
        public const int MinX10 = -40, MaxX10 = 40; // |x| <= 4, as the generators keep
        public const int MinZ10 = 6, MaxZ10 = 69;   // top half only, |z| <= 6.9
        public const int MaxCodeLength = 200;       // also capped in the Firestore rules

        /// <summary>Points a building costs at level 1. The HQ is free (every base has one); its levels are not.</summary>
        public static int BaseCost(BuildingType t)
        {
            switch (t)
            {
                case BuildingType.Headquarters: return 0;
                case BuildingType.Barracks: return 6;
                case BuildingType.Factory: return 9;
                case BuildingType.Tower: return 10;
                case BuildingType.Ballista: return 12;
                case BuildingType.Bastion: return 11;
                case BuildingType.Beacon: return 9;
                default: return 99;
            }
        }

        /// <summary>Level 2 costs half again, level 3 double. HQ levels cost 8 each.</summary>
        public static int Cost(DefenseBuilding b)
        {
            int lv = Mathf.Clamp(b.level, 1, GameConfig.MaxBuildingLevel);
            if (b.type == BuildingType.Headquarters) return 8 * (lv - 1);
            int c = BaseCost(b.type);
            return c * (lv + 1) / 2;
        }

        public static int Points(DefenseLayout l)
        {
            int p = 0;
            if (l != null) foreach (var b in l.buildings) p += Cost(b);
            return p;
        }

        /// <summary>Garrison each defence building starts with: half its capacity (not chosen by the player).</summary>
        public static int StartTroops(BuildingType t, int level) =>
            Mathf.RoundToInt(BuildingStats.For(t).capacity * GameConfig.LevelCapacityMultiplier(Mathf.Clamp(level, 1, GameConfig.MaxBuildingLevel)) * 0.5f);

        /// <summary>Every problem with a layout, in plain words. Empty = valid. <paramref name="tier"/> = the owner's campaign progress.</summary>
        public static List<string> Validate(DefenseLayout l, int tier)
        {
            var errors = new List<string>();
            if (l == null || l.buildings == null) { errors.Add("No layout"); return errors; }
            int n = l.buildings.Count;
            if (n < MinBuildings) errors.Add($"Place at least {MinBuildings} buildings");
            if (n > MaxBuildings) errors.Add($"At most {MaxBuildings} buildings");
            int hq = 0, towers = 0, ballista = 0, bastion = 0, beacon = 0;
            for (int i = 0; i < n; i++)
            {
                var b = l.buildings[i];
                if (b.level < 1 || b.level > GameConfig.MaxBuildingLevel) errors.Add($"Building {i + 1}: level must be 1 to {GameConfig.MaxBuildingLevel}");
                if (b.x10 < MinX10 || b.x10 > MaxX10 || b.z10 < MinZ10 || b.z10 > MaxZ10) errors.Add($"Building {i + 1} is outside your half of the map");
                switch (b.type)
                {
                    case BuildingType.Headquarters: hq++; break;
                    case BuildingType.Tower: towers++; break;
                    case BuildingType.Ballista: ballista++; break;
                    case BuildingType.Bastion: bastion++; break;
                    case BuildingType.Beacon: beacon++; break;
                }
                if (!Unlocks.StructureAt(b.type, tier)) errors.Add($"{b.type} unlocks at campaign level {Unlocks.LevelFor(b.type)}");
                for (int j = 0; j < i; j++)
                {
                    var o = l.buildings[j];
                    float dx = (b.x10 - o.x10) / 10f, dz = (b.z10 - o.z10) / 10f;
                    if (dx * dx + dz * dz < LevelGenerator.MinSpacing * LevelGenerator.MinSpacing)
                    { errors.Add($"Buildings {j + 1} and {i + 1} are too close"); }
                }
            }
            if (hq != 1) errors.Add("A base needs exactly one HQ");
            if (towers > MaxTowers) errors.Add($"At most {MaxTowers} towers");
            if (ballista > MaxEachNewStructure || bastion > MaxEachNewStructure || beacon > MaxEachNewStructure)
                errors.Add($"At most {MaxEachNewStructure} of each ballista, bastion and beacon");
            int pts = Points(l);
            if (pts > Budget) errors.Add($"Over budget: {pts}/{Budget} points");
            if (errors.Count == 0)
            {
                var own = new LevelData();
                foreach (var b in l.buildings) own.buildings.Add(new BuildingSpec(b.type, b.x10 / 10f, b.z10 / 10f, DefenderOwner, 0));
                if (!LevelGenerator.IsConnected(own) || !LevelGenerator.IsConnected(ToLevel(l, 0, 0)))
                    errors.Add("Every building must be within sending range of another (no islands)");
            }
            if (errors.Count == 0 && l.Encode().Length > MaxCodeLength) errors.Add("Layout too large");
            return errors;
        }

        public static bool IsValid(DefenseLayout l, int tier) => Validate(l, tier).Count == 0;

        // ───────────────────────────── the battle map ─────────────────────────────

        /// <summary>Owner of the defending side in an online battle (an AI commander).</summary>
        public const int DefenderOwner = 2;
        /// <summary>How long an attack may last. Online raids are short.</summary>
        public const float TimeLimit = 150f;

        /// <summary>
        /// The attacker's fixed starting kit, the same for everyone: an HQ and two barracks at the
        /// bottom, three neutral buildings in no-man's-land.
        /// </summary>
        static void AddAttackKit(LevelData d)
        {
            d.buildings.Add(new BuildingSpec(BuildingType.Headquarters, 0f, -6.2f, Owners.Player, 40, 2));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, -2.6f, -4.6f, Owners.Player, 12));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 2.6f, -4.6f, Owners.Player, 12));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, -3.0f, -1.7f, Owners.Neutral, 6));
            d.buildings.Add(new BuildingSpec(BuildingType.Factory, 0f, -2.9f, Owners.Neutral, 10));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 3.0f, -1.7f, Owners.Neutral, 6));
        }

        /// <summary>Index of the first defence building in the battle level (the attack kit comes first).</summary>
        public const int FirstDefenseIndex = 6;

        /// <summary>
        /// The battle map for attacking <paramref name="l"/>. Both phones build it from the same
        /// layout string and tiers, so the replay sees the identical map.
        /// </summary>
        public static LevelData ToLevel(DefenseLayout l, int defenderTier, int seed)
        {
            var d = new LevelData { name = "Online battle", seed = seed, tier = Mathf.Clamp(defenderTier, 0, GameConfig.CampaignLevelCount) };
            d.theme = (EnvironmentTheme)((int)((uint)seed % 6u));
            AddAttackKit(d);
            foreach (var b in l.buildings)
                d.buildings.Add(new BuildingSpec(b.type, b.x10 / 10f, b.z10 / 10f, DefenderOwner,
                                                 StartTroops(b.type, b.level), Mathf.Clamp(b.level, 1, GameConfig.MaxBuildingLevel)));
            d.ai.Add(new AiSpec(DefenderOwner, Difficulty.Medium));
            return d;
        }

        // ───────────────────────────── generated layouts ─────────────────────────────

        /// <summary>
        /// A valid layout from a seed: used for the weekly tournament (seeded by the week) and as the
        /// starter base for new players. Tries candidates in a fixed order until one passes
        /// <see cref="Validate"/>; falls back to <see cref="Starter"/>.
        /// </summary>
        public static DefenseLayout Generate(ulong seed, int tier)
        {
            var rng = new DetRandom(seed);
            for (int attempt = 0; attempt < 60; attempt++)
            {
                var l = new DefenseLayout();
                var hq = new DefenseBuilding(BuildingType.Headquarters, rng.Next(-12, 13), rng.Next(58, 66), rng.Next(1, 3));
                l.buildings.Add(hq);
                int want = rng.Next(5, 9);
                for (int guard = 0; guard < 200 && l.buildings.Count < want; guard++)
                {
                    var t = PickType(rng, tier);
                    var b = new DefenseBuilding(t, rng.Next(MinX10, MaxX10 + 1), rng.Next(10, 60), rng.Next(0, 4) == 0 ? 2 : 1);
                    var trial = l.Clone();
                    trial.buildings.Add(b);
                    if (Points(trial) > Budget) continue;
                    if (!SpacedAndCounted(trial)) continue;
                    l = trial;
                }
                if (IsValid(l, tier)) return l;
            }
            return Starter();
        }

        static BuildingType PickType(DetRandom rng, int tier)
        {
            for (int i = 0; i < 8; i++)
            {
                int r = rng.Next(0, 100);
                var t = r < 34 ? BuildingType.Barracks : r < 55 ? BuildingType.Factory : r < 75 ? BuildingType.Tower
                      : r < 84 ? BuildingType.Ballista : r < 92 ? BuildingType.Bastion : BuildingType.Beacon;
                if (Unlocks.StructureAt(t, tier)) return t;
            }
            return BuildingType.Barracks;
        }

        static bool SpacedAndCounted(DefenseLayout l)
        {
            var errs = Validate(l, GameConfig.CampaignLevelCount);
            foreach (var e in errs)
                if (!e.StartsWith("Place at least") && !e.StartsWith("Every building")) return false;
            return true;
        }

        /// <summary>The base every new player starts with: HQ, two barracks, a factory and a tower (31 points).</summary>
        public static DefenseLayout Starter()
        {
            var l = new DefenseLayout();
            l.buildings.Add(new DefenseBuilding(BuildingType.Headquarters, 0, 62));
            l.buildings.Add(new DefenseBuilding(BuildingType.Barracks, -25, 45));
            l.buildings.Add(new DefenseBuilding(BuildingType.Barracks, 25, 45));
            l.buildings.Add(new DefenseBuilding(BuildingType.Factory, 0, 38));
            l.buildings.Add(new DefenseBuilding(BuildingType.Tower, 0, 18));
            return l;
        }
    }
}
