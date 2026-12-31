using System.Collections.Generic;
using SiegeLines.Core;
using SiegeLines.Gameplay;
using UnityEngine;

namespace SiegeLines.AI
{
    /// <summary>
    /// Enemy commander for one AI owner. Every few seconds it defends threatened buildings,
    /// upgrades full ones, and launches the attack with the best value for its cost.
    /// Difficulty changes how often it thinks, how much margin it wants and how many
    /// buildings it combines into one attack. Seeded, so a match replays the same way.
    /// </summary>
    public class AiController
    {
        public readonly int Owner;
        public readonly Difficulty Difficulty;
        /// <summary>Troop kinds this commander may field (bit per <see cref="TroopKind"/>); from the map's tier.</summary>
        public int KindMask { get; set; } = 1;

        readonly Match match;
        readonly SiegeLines.Online.IRandomSource rng;
        readonly Profile p;
        float timer;
        int idleThinks;

        readonly List<Building> sources = new List<Building>();

        /// <summary>
        /// Nearest first. An in-place insertion sort: the list holds at most a couple of dozen buildings, and
        /// List.Sort allocates a wrapper on every call in Unity's runtime (found by the allocation test).
        /// </summary>
        void SortByDistance(Vector2 target)
        {
            for (int i = 1; i < sources.Count; i++)
            {
                var item = sources[i];
                float d = (item.Position - target).sqrMagnitude;
                int j = i - 1;
                while (j >= 0 && (sources[j].Position - target).sqrMagnitude > d) { sources[j + 1] = sources[j]; j--; }
                sources[j + 1] = item;
            }
        }

        struct Profile
        {
            public float interval;      // seconds between decisions
            public float jitter;        // random +/- on the interval
            public float margin;        // required attack strength vs. estimated defence
            public float reserve;       // share of each garrison kept at home
            public int maxSources;      // buildings combined into one attack
            public int attacksPerThink;
            public bool defends;
            public float upgradeChance;
            public float hesitate;      // chance to skip a decision entirely
        }

        static Profile For(Difficulty d)
        {
            switch (d)
            {
                case Difficulty.Easy:
                    return new Profile { interval = 3.4f, jitter = 1.0f, margin = 1.6f, reserve = 0.35f, maxSources = 1, attacksPerThink = 1, defends = false, upgradeChance = 0.15f, hesitate = 0.3f };
                case Difficulty.Hard:
                    return new Profile { interval = 1.2f, jitter = 0.3f, margin = 1.12f, reserve = 0.12f, maxSources = 3, attacksPerThink = 2, defends = true, upgradeChance = 0.8f, hesitate = 0f };
                default:
                    return new Profile { interval = 2.2f, jitter = 0.6f, margin = 1.3f, reserve = 0.22f, maxSources = 2, attacksPerThink = 1, defends = true, upgradeChance = 0.45f, hesitate = 0.08f };
            }
        }

        public AiController(Match match, int owner, Difficulty difficulty, int seed)
            : this(match, owner, difficulty, new SiegeLines.Online.SystemRandomSource(seed * 7919 + owner * 31)) { }

        /// <summary>
        /// With an explicit random stream. Online battles pass a <see cref="SiegeLines.Online.DetRandom"/>
        /// so the defence replays identically on the defender's phone.
        /// </summary>
        public AiController(Match match, int owner, Difficulty difficulty, SiegeLines.Online.IRandomSource random)
        {
            this.match = match;
            Owner = owner;
            Difficulty = difficulty;
            rng = random ?? throw new System.ArgumentNullException(nameof(random));
            p = For(difficulty);
            KindMask = Unlocks.KindMask(match.Level.tier);
            timer = p.interval * 0.75f; // a short grace period at the start
        }

        public void Tick(float dt)
        {
            if (match.Ended || !match.IsAlive(Owner)) return;
            timer -= dt;
            if (timer > 0f) return;
            timer = p.interval + ((float)rng.NextDouble() * 2f - 1f) * p.jitter;
            if (rng.NextDouble() < p.hesitate) return;
            Think();
        }

        /// <summary>One decision. Public so tests can drive it directly.</summary>
        public void Think()
        {
            bool acted = false;
            if (p.defends) acted |= Defend();
            acted |= TryUpgrade();
            bool attacked = false;
            for (int i = 0; i < p.attacksPerThink; i++)
            {
                if (!Attack(idleThinks)) break;
                attacked = acted = true;
            }
            // nothing worth attacking yet: move idle troops from full rear buildings to the front
            if (!attacked) acted |= Stage();
            idleThinks = attacked ? 0 : idleThinks + 1;
        }

        // ───────────────────────────── staging ─────────────────────────────

        /// <summary>Distance from a building to the nearest building that isn't ours (the "front").</summary>
        float FrontDistance(Building b)
        {
            float best = float.MaxValue;
            foreach (var o in match.Buildings)
            {
                if (o.Owner == Owner) continue;
                float d = (o.Position - b.Position).sqrMagnitude;
                if (d < best) best = d;
            }
            return Mathf.Sqrt(best);
        }

        bool IsRear(Building b)
        {
            foreach (var o in match.Buildings)
                if (o.Owner != Owner && Match.CanReach(b, o)) return false;
            return true;
        }

        /// <summary>
        /// A full building wastes production. Push its spare troops to the own building in range
        /// that is closest to the front. Reinforcements may exceed capacity, so the front grows
        /// into a stack big enough to break a strong defence.
        /// </summary>
        bool Stage()
        {
            Building from = null, to = null;
            float bestGain = 1.0f; // must get at least this much closer to the front
            foreach (var s in match.Buildings)
            {
                if (s.Owner != Owner || s.TroopCount < 6) continue;
                // full buildings waste production; rear buildings (nothing hostile in range) can't attack anyway
                if (s.Troops < s.Capacity * 0.9f && !IsRear(s)) continue;
                if (match.IncomingThreat(s.Id, Owner) > 0) continue;
                float sFront = FrontDistance(s);
                foreach (var t in match.Buildings)
                {
                    if (t.Owner != Owner || t == s || !Match.CanReach(s, t)) continue;
                    float gain = sFront - FrontDistance(t);
                    if (gain > bestGain) { bestGain = gain; from = s; to = t; }
                }
            }
            if (from == null) return false;
            int amount = Mathf.FloorToInt(from.TroopCount * (1f - p.reserve * 0.5f)) - 1;
            if (amount < 1) return false;
            return match.SendCount(Owner, from.Id, to.Id, amount, out _, ChooseKind(from, to)) == SendResult.Ok;
        }

        // ───────────────────────────── defence ─────────────────────────────

        bool Defend()
        {
            foreach (var b in match.Buildings)
            {
                if (b.Owner != Owner) continue;
                int threat = match.IncomingThreat(b.Id, Owner);
                if (threat <= 0) continue;
                float def = match.EffectiveDefense(b);
                float hold = b.Troops * def + match.IncomingTroops(b.Id, Owner) * def;
                float shortfall = threat - hold + 2f;
                if (shortfall <= 0f) continue;

                Building helper = null; float bestD = float.MaxValue;
                foreach (var h in match.Buildings)
                {
                    if (h.Owner != Owner || h == b || h.TroopCount < 4 || !Match.CanReach(h, b)) continue;
                    if (match.IncomingThreat(h.Id, Owner) > 0) continue; // don't strip another front
                    float d = (h.Position - b.Position).sqrMagnitude;
                    if (d < bestD) { bestD = d; helper = h; }
                }
                if (helper == null) continue;
                int amount = Mathf.Min(helper.TroopCount - 1, Mathf.CeilToInt(shortfall / Mathf.Max(0.01f, def)));
                if (amount < 1) continue;
                match.SendCount(Owner, helper.Id, b.Id, amount, out _, ChooseKind(helper, b));
                return true;
            }
            return false;
        }

        // ───────────────────────────── economy ─────────────────────────────

        bool TryUpgrade()
        {
            foreach (var b in match.Buildings)
            {
                if (b.Owner != Owner || !b.CanUpgrade) continue;
                if (b.Troops < b.Capacity * 0.85f) continue;              // only when it's (nearly) full anyway
                if (match.IncomingThreat(b.Id, Owner) > 0) continue;
                if (rng.NextDouble() > p.upgradeChance) continue;
                return match.Upgrade(Owner, b.Id);
            }
            return false;
        }

        // ───────────────────────────── offence ─────────────────────────────

        static float ValueOf(Building t, int me)
        {
            float v;
            switch (t.Type)
            {
                case BuildingType.Headquarters: v = 3f; break;
                case BuildingType.Factory: v = 2.2f; break;
                case BuildingType.Tower: v = 1.6f; break;
                case BuildingType.Ballista: v = 2.0f; break;   // guards a wide area
                case BuildingType.Bastion: v = 1.9f; break;    // shields its neighbours
                case BuildingType.Beacon: v = 1.9f; break;     // reach and speed
                default: v = 1.5f; break;
            }
            if (t.Owner != Owners.Neutral && t.Owner != me) v *= 1.3f; // taking it also hurts a rival
            return v * (1f + 0.3f * (t.Level - 1));
        }

        /// <summary>Troops an attack must deliver to take the target, counting growth on the way and help already sent.</summary>
        float Required(Building t, float travelSeconds)
        {
            float grow = t.Owner == Owners.Neutral ? 0f : t.ProductionPerSecond * travelSeconds;
            float defenders = Mathf.Min(t.Troops + grow, Mathf.Max(t.Troops, t.Capacity));
            int ownersReinforcing = t.Owner == Owners.Neutral ? 0 : match.IncomingTroops(t.Id, t.Owner);
            float need = (defenders + ownersReinforcing) / match.DamagePerTroop(t, TroopKind.Infantry) + 1f;
            return need - match.IncomingTroops(t.Id, Owner);
        }

        /// <param name="stuck">Decisions in a row without an attack. After 4 the AI combines every building in range;
        /// after 10 it goes all-in at 75% of the estimate, which breaks stand-offs between equal stacks.</param>
        bool Attack(int stuck)
        {
            Building bestTarget = null;
            float bestScore = 0f;
            int bestSources = 0;
            bool desperate = stuck >= 4;
            bool allIn = stuck >= 10;
            float margin = allIn ? 0.75f : desperate ? 1.02f : p.margin;

            foreach (var t in match.Buildings)
            {
                if (t.Owner == Owner) continue;

                // nearest usable sources first
                sources.Clear();
                foreach (var s in match.Buildings)
                    if (s.Owner == Owner && s.TroopCount >= 3 && Match.CanReach(s, t)) sources.Add(s);
                if (sources.Count == 0) continue;
                SortByDistance(t.Position);

                float avail = 0f, farthest = 0f;
                int used = 0;
                int maxSources = desperate ? sources.Count : p.maxSources;
                for (int i = 0; i < sources.Count && used < maxSources; i++)
                {
                    avail += Spare(sources[i]);
                    farthest = Mathf.Max(farthest, Vector2.Distance(sources[i].Position, t.Position));
                    used++;
                }
                float need = Required(t, farthest / GameConfig.TroopSpeed);
                if (need <= 0f) continue;                 // already covered by troops on the way
                if (avail < need * margin) continue;

                float score = ValueOf(t, Owner) / (need + farthest * 0.6f + 1f);
                score *= 0.9f + 0.2f * (float)rng.NextDouble();
                if (score > bestScore) { bestScore = score; bestTarget = t; bestSources = used; }
            }
            if (bestTarget == null) return false;

            // re-collect and send, nearest first, until the requirement is met
            sources.Clear();
            foreach (var s in match.Buildings)
                if (s.Owner == Owner && s.TroopCount >= 3 && Match.CanReach(s, bestTarget)) sources.Add(s);
            SortByDistance(bestTarget.Position);

            float farD = 0f;
            for (int i = 0; i < bestSources && i < sources.Count; i++) farD = Mathf.Max(farD, Vector2.Distance(sources[i].Position, bestTarget.Position));
            float remaining = allIn ? float.MaxValue : Required(bestTarget, farD / GameConfig.TroopSpeed) * margin;

            bool any = false;
            for (int i = 0; i < bestSources && i < sources.Count && remaining > 0f; i++)
            {
                var s = sources[i];
                var kind = ChooseKind(s, bestTarget);
                // the estimate is in infantry; a kind that hits harder needs fewer troops, a lighter one more
                float worth = match.DamagePerTroop(bestTarget, kind) / match.DamagePerTroop(bestTarget, TroopKind.Infantry);
                int amount = Mathf.Min(Mathf.FloorToInt(Spare(s)), Mathf.CeilToInt(Mathf.Min(remaining / worth, 100000f)));
                if (amount < 1) continue;
                if (match.SendCount(Owner, s.Id, bestTarget.Id, amount, out int sent, kind) == SendResult.Ok)
                {
                    remaining -= sent * worth;
                    any = true;
                }
            }
            return any;
        }

        float Spare(Building s) => Mathf.Max(0f, s.TroopCount * (1f - p.reserve) - 1f);

        // ───────────────────────────── troop kinds ─────────────────────────────

        bool Has(TroopKind k) => Unlocks.HasKind(KindMask, k);

        /// <summary>
        /// Which troops to send from <paramref name="from"/> to <paramref name="to"/>:
        ///  • to an own building (defence, staging): runners, because only speed matters;
        ///  • against a fortified target (rams would do at least 40% more damage): rams;
        ///  • along a route covered by hostile towers or ballistas: shields;
        ///  • racing a rival to the same target: runners;
        ///  • otherwise plain infantry. Only kinds this commander has unlocked are used.
        /// </summary>
        public TroopKind ChooseKind(Building from, Building to)
        {
            if (from == null || to == null || KindMask <= 1) return TroopKind.Infantry;
            if (to.Owner == Owner) return Has(TroopKind.Runner) ? TroopKind.Runner : TroopKind.Infantry;
            if (Has(TroopKind.Ram) && match.DamagePerTroop(to, TroopKind.Ram) >= 1.4f * match.DamagePerTroop(to, TroopKind.Infantry))
                return TroopKind.Ram;
            if (Has(TroopKind.Shield) && RouteUnderFire(from, to)) return TroopKind.Shield;
            if (Has(TroopKind.Runner) && RivalHeadingTo(to)) return TroopKind.Runner;
            return TroopKind.Infantry;
        }

        /// <summary>True when the path passes within range of a hostile building that shoots (the target included).</summary>
        public bool RouteUnderFire(Building from, Building to)
        {
            var route = match.RouteBetween(from.Id, to.Id);
            var pts = route.Points;
            foreach (var g in match.Buildings)
            {
                if (g.FireRate <= 0f || g.Owner == Owner || g.Owner == Owners.Neutral) continue;
                float r2 = g.FireRange * g.FireRange;
                for (int i = 0; i < pts.Length - 1; i++)
                    if ((Match.ClosestOnSegment(pts[i], pts[i + 1], g.Position) - g.Position).sqrMagnitude <= r2) return true;
            }
            return false;
        }

        bool RivalHeadingTo(Building t)
        {
            foreach (var sq in match.Squads) if (sq.ToId == t.Id && sq.Owner != Owner && sq.Owner != t.Owner) return true;
            return false;
        }
    }
}
