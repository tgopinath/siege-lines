using System.Collections.Generic;
using UnityEngine;

namespace SiegeLines.Core
{
    /// <summary>Content that opens up through the campaign. The order is also the digit order in <see cref="SaveData.intros"/>.</summary>
    public enum Feature { Ballista = 0, Runner = 1, Bastion = 2, Shield = 3, Beacon = 4, Ram = 5 }

    /// <summary>
    /// Progression for the new structure and troop types. Everything is worked out from campaign
    /// progress (the level you have reached), so old saves need no extra data to unlock things;
    /// only "has the player seen the intro card" is stored, one digit per feature.
    ///
    /// Unlock levels: Ballista 7 · Runners 12 · Bastion 18 · Shields 24 · Beacon 30 · Rams 36.
    /// Levels 7, 18 and 30 are hand-made showcases for the structure that opens there.
    /// </summary>
    public static class Unlocks
    {
        public struct Info
        {
            public Feature feature;
            public int level;
            public bool structure;
            public string title;
            public string body;
        }

        public static readonly Info[] All =
        {
            new Info { feature = Feature.Ballista, level = 7, structure = true, title = "Ballista",
                body = "Shoots heavy bolts at enemy columns from far away: 2 troops per bolt, range 3.8. Capture it to guard a wide field." },
            new Info { feature = Feature.Runner, level = 12, structure = false, title = "Runners",
                body = "Pick RUNNER before you drag. 1.6× faster, but lighter: weaker in clashes and against buildings. Great for grabbing empty buildings." },
            new Info { feature = Feature.Bastion, level = 18, structure = true, title = "Bastion",
                body = "A shield wall. Your buildings inside its ring defend 30% better, and the bastion itself is very tough." },
            new Info { feature = Feature.Shield, level = 24, structure = false, title = "Shield troops",
                body = "Pick SHIELD before you drag. Slow, but tower and ballista shots do half damage and they win clashes 1.5 to 1." },
            new Info { feature = Feature.Beacon, level = 30, structure = true, title = "Beacon",
                body = "Troops sent from a beacon reach 35% farther and march 40% faster. Hold one to strike deep." },
            new Info { feature = Feature.Ram, level = 36, structure = false, title = "Rams",
                body = "Pick RAM before you drag. Very slow and weak in the open, but they hit buildings harder and ignore tower, HQ and bastion defence." },
        };

        public const int FeatureCount = 6;

        public static Info InfoOf(Feature f) => All[(int)f];

        /// <summary>Campaign level at which a building kind starts to appear (1 for the original four).</summary>
        public static int LevelFor(BuildingType t)
        {
            switch (t)
            {
                case BuildingType.Ballista: return InfoOf(Feature.Ballista).level;
                case BuildingType.Bastion: return InfoOf(Feature.Bastion).level;
                case BuildingType.Beacon: return InfoOf(Feature.Beacon).level;
                default: return 1;
            }
        }

        public static int LevelFor(TroopKind k)
        {
            switch (k)
            {
                case TroopKind.Runner: return InfoOf(Feature.Runner).level;
                case TroopKind.Shield: return InfoOf(Feature.Shield).level;
                case TroopKind.Ram: return InfoOf(Feature.Ram).level;
                default: return 1;
            }
        }

        public static bool StructureAt(BuildingType t, int tier) => tier >= LevelFor(t);
        public static bool KindAt(TroopKind k, int tier) => k == TroopKind.Infantry || tier >= LevelFor(k);

        /// <summary>Bit mask of the troop kinds usable at a progression tier (bit = (int)kind).</summary>
        public static int KindMask(int tier)
        {
            int m = 0;
            for (int k = 0; k < TroopStats.KindCount; k++) if (KindAt((TroopKind)k, tier)) m |= 1 << k;
            return m;
        }

        public static bool HasKind(int mask, TroopKind k) => (mask & (1 << (int)k)) != 0;

        public static Feature? FeatureOf(BuildingType t)
        {
            switch (t)
            {
                case BuildingType.Ballista: return Feature.Ballista;
                case BuildingType.Bastion: return Feature.Bastion;
                case BuildingType.Beacon: return Feature.Beacon;
                default: return null;
            }
        }

        public static Feature? FeatureOf(TroopKind k)
        {
            switch (k)
            {
                case TroopKind.Runner: return Feature.Runner;
                case TroopKind.Shield: return Feature.Shield;
                case TroopKind.Ram: return Feature.Ram;
                default: return null;
            }
        }

        /// <summary>The level the player has reached (the next one to play, or 100 when all are open).</summary>
        public static int PlayerTier => Progress.HighestUnlocked;

        /// <summary>Tier the player plays a given map at: their own progress, or the map's if that's higher (dailies, weeklies).</summary>
        public static int PlayerTierFor(int levelTier) => Mathf.Max(PlayerTier, levelTier);

        // ───────────────────────────── intro cards ─────────────────────────────

        public static bool Seen(Feature f)
        {
            var s = SaveSystem.Data.intros;
            int i = (int)f;
            return s != null && i < s.Length && s[i] == '1';
        }

        public static void MarkSeen(Feature f)
        {
            if (Seen(f)) return;
            var chars = (SaveSystem.Data.intros ?? "").PadRight(FeatureCount, '0').ToCharArray();
            chars[(int)f] = '1';
            SaveSystem.Data.intros = new string(chars);
            SaveSystem.MarkDirty();
        }

        /// <summary>
        /// Intro cards to show when a battle starts: every new structure on this map and every troop
        /// kind the player can now pick, that hasn't been introduced yet. In unlock order.
        /// </summary>
        public static List<Feature> PendingIntros(IList<BuildingType> mapTypes, int kindMask)
        {
            var list = new List<Feature>();
            foreach (var info in All)
            {
                if (Seen(info.feature)) continue;
                bool present = false;
                if (info.structure)
                {
                    foreach (var t in mapTypes) if (FeatureOf(t) == info.feature) { present = true; break; }
                }
                else
                {
                    for (int k = 1; k < TroopStats.KindCount; k++)
                        if (FeatureOf((TroopKind)k) == info.feature && HasKind(kindMask, (TroopKind)k)) present = true;
                }
                if (present) list.Add(info.feature);
            }
            return list;
        }
    }
}
