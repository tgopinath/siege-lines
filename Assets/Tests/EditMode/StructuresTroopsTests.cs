using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using SiegeLines.AI;
using SiegeLines.Core;
using SiegeLines.Gameplay;
using UnityEngine;

namespace SiegeLines.Tests
{
    /// <summary>New structure types (Ballista, Bastion, Beacon), troop kinds (Runner, Shield, Ram), their unlocks, the AI's use of them, and old saves.</summary>
    public class StructuresTroopsTests
    {
        string dir;

        [SetUp]
        public void Setup()
        {
            GameEvents.ResetAll();
            dir = Path.Combine(Path.GetTempPath(), "siegelines-units-test-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            SaveSystem.UseDirectory(dir);
        }

        [TearDown]
        public void Teardown()
        {
            SaveSystem.UseDirectory(null);
            try { Directory.Delete(dir, true); } catch { }
            GameEvents.ResetAll();
        }

        static void Run(Match m, float seconds)
        {
            int steps = Mathf.CeilToInt(seconds / Match.Step);
            for (int i = 0; i < steps && !m.Ended; i++) m.Tick(Match.Step);
        }

        /// <summary>Player barracks at the bottom sending up the x = -1 line to a neutral; a guard building at <paramref name="guardX"/>, 0.</summary>
        static Match FiringRange(BuildingType guard, float guardX, int myTroops = 40)
        {
            var d = new LevelData();
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, -1f, -3.4f, Owners.Player, myTroops));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, -1f, 3.4f, Owners.Neutral, 200));
            d.buildings.Add(new BuildingSpec(guard, guardX, 0f, 2, 5));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 4f, 7.5f, 2, 5));
            return new Match(d);
        }

        // ───────────────────────────── structures ─────────────────────────────

        [Test]
        public void Ballista_HitsFromBeyondTowerRange_TwoTroopsPerBolt()
        {
            // the column passes 3.5 from the guard: outside a tower's 2.6, inside a ballista's 3.8
            var tower = FiringRange(BuildingType.Tower, 2.5f);
            int towerShots = 0;
            tower.TowerFired += (t, s) => towerShots++;
            tower.Send(Owners.Player, 0, 1, 1f);
            Run(tower, 6f);
            Assert.AreEqual(0, towerShots, "a tower can't reach that far");

            var m = FiringRange(BuildingType.Ballista, 2.5f);
            int shots = 0, killed = 0;
            m.TowerFired += (t, s) => { shots++; killed += m.LastShotKills; };
            m.Send(Owners.Player, 0, 1, 1f);
            Run(m, 6f);
            Assert.Greater(shots, 0, "the ballista reaches the column");
            Assert.AreEqual(shots * 2, killed, "each bolt takes two troops");
            Assert.AreEqual(2, BuildingStats.For(BuildingType.Ballista).shotDamage);
            Assert.Greater(BuildingStats.For(BuildingType.Ballista).fireRange, BuildingStats.For(BuildingType.Tower).fireRange);
        }

        [Test]
        public void Shields_TakeHalfDamageFromShots()
        {
            int Lost(TroopKind kind)
            {
                var m = FiringRange(BuildingType.Ballista, 2.5f, myTroops: 200); // a long column: several bolts land
                int shots = 0, killed = 0;
                m.TowerFired += (t, s) => { shots++; killed += m.LastShotKills; };
                m.Send(Owners.Player, 0, 1, 1f, kind);
                Run(m, 8f);
                Assert.Greater(shots, 2);
                return killed * 100 / shots; // troops lost per 100 shots
            }
            Assert.AreEqual(200, Lost(TroopKind.Infantry));
            Assert.AreEqual(100, Lost(TroopKind.Shield), "a bolt only takes one shield troop");
        }

        [Test]
        public void Bastion_ShieldsOwnNeighbours_ButNotWhenNeutral()
        {
            var d = new LevelData();
            d.buildings.Add(new BuildingSpec(BuildingType.Bastion, 0f, 0f, 2, 10));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 2.5f, 0f, 2, 10));   // inside the 2.9 ring
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, -3.4f, 0f, 2, 10));  // outside
            d.buildings.Add(new BuildingSpec(BuildingType.Tower, 0f, 2.6f, 2, 10));      // inside: stacks with its own 1.5
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 0f, -6f, Owners.Player, 10));
            var m = new Match(d);
            Assert.AreEqual(1.3f, m.EffectiveDefense(m.Buildings[1]), 1e-4f);
            Assert.AreEqual(1.0f, m.EffectiveDefense(m.Buildings[2]), 1e-4f);
            Assert.AreEqual(1.5f * 1.3f, m.EffectiveDefense(m.Buildings[3]), 1e-4f);
            Assert.AreEqual(1.6f, m.EffectiveDefense(m.Buildings[0]), 1e-4f, "the bastion doesn't shield itself");
            Assert.IsTrue(m.IsShielded(m.Buildings[1]));

            // 12 infantry against 10 shielded defenders: 12 / 1.3 = 9.2, not enough
            m.Resolve(m.Buildings[1], Owners.Player, 12);
            Assert.AreEqual(2, m.Buildings[1].Owner);
            Assert.AreEqual(10f - 12f / 1.3f, m.Buildings[1].Troops, 1e-3f);

            m.Buildings[0].Owner = Owners.Neutral;
            Assert.AreEqual(1.0f, m.EffectiveDefense(m.Buildings[1]), 1e-4f, "a neutral bastion shields nobody");
        }

        [Test]
        public void Beacon_SendsFarther_AndItsTroopsMarchFaster()
        {
            var d = new LevelData();
            d.buildings.Add(new BuildingSpec(BuildingType.Beacon, 0f, -4.5f, Owners.Player, 20));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 3f, -4.5f, Owners.Player, 20));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 0f, 4.5f, Owners.Neutral, 2));  // 9 from the beacon
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 3f, 4.5f, 2, 5));
            var m = new Match(d);
            Assert.AreEqual(SendResult.Ok, m.CanSend(Owners.Player, 0, 2), "9 units is inside a beacon's 10.1");
            Assert.AreEqual(SendResult.OutOfRange, m.CanSend(Owners.Player, 1, 3), "but outside a barracks' 7.5");
            Assert.AreEqual(SendResult.OutOfRange, m.CanSend(2, 3, 0), "the extra reach only works outwards from the beacon");
            Assert.AreEqual(GameConfig.LinkRange * 1.35f, m.Buildings[0].SendRange, 1e-4f);

            m.Send(Owners.Player, 0, 2, 0.25f);
            m.Tick(Match.Step);
            Assert.AreEqual(GameConfig.TroopSpeed * 1.4f, m.Squads[0].Speed, 1e-4f);
        }

        // ───────────────────────────── troop kinds ─────────────────────────────

        [Test]
        public void TroopKinds_MarchAtTheirOwnSpeed()
        {
            var b = new Building(0, BuildingType.Barracks, Vector2.zero, Owners.Player, 10);
            Assert.AreEqual(GameConfig.TroopSpeed, Match.SpeedOf(TroopKind.Infantry, b), 1e-4f);
            Assert.AreEqual(GameConfig.TroopSpeed * 1.6f, Match.SpeedOf(TroopKind.Runner, b), 1e-4f);
            Assert.AreEqual(GameConfig.TroopSpeed * 0.7f, Match.SpeedOf(TroopKind.Shield, b), 1e-4f);
            Assert.AreEqual(GameConfig.TroopSpeed * 0.6f, Match.SpeedOf(TroopKind.Ram, b), 1e-4f);

            float ArrivalTime(TroopKind kind)
            {
                var d = new LevelData();
                d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 0f, -2f, Owners.Player, 5));
                d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 0f, 2f, Owners.Player, 0));
                d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 4f, 7f, 2, 5));
                var m = new Match(d);
                m.Send(Owners.Player, 0, 1, 1f, kind);
                for (int i = 0; i < 30 * 20; i++) { m.Tick(Match.Step); if (i > 2 && m.Squads.Count == 0) return m.Elapsed; }
                return 99f;
            }
            float inf = ArrivalTime(TroopKind.Infantry), run = ArrivalTime(TroopKind.Runner), ram = ArrivalTime(TroopKind.Ram);
            Assert.Less(run, inf * 0.7f, "runners arrive much sooner");
            Assert.Greater(ram, inf * 1.5f, "rams are slow");
        }

        [Test]
        public void ClashMath_WeighsEachSidesStrength()
        {
            void Check(int a, TroopKind ka, int b, TroopKind kb, int lossA, int lossB)
            {
                Match.ClashLosses(a, ka, b, kb, out int la, out int lb);
                Assert.AreEqual(lossA, la, $"{a} {ka} vs {b} {kb}: losses of the first");
                Assert.AreEqual(lossB, lb, $"{a} {ka} vs {b} {kb}: losses of the second");
                Match.ClashLosses(b, kb, a, ka, out int rb, out int ra);
                Assert.AreEqual(la, ra, "the rule is symmetric"); Assert.AreEqual(lb, rb, "the rule is symmetric");
            }
            Check(5, TroopKind.Infantry, 5, TroopKind.Infantry, 5, 5);    // the original one-for-one rule
            Check(5, TroopKind.Infantry, 3, TroopKind.Infantry, 3, 3);
            Check(4, TroopKind.Shield, 5, TroopKind.Infantry, 4, 5);      // 6 vs 5: shields win, losing ceil(5/1.5) = 4
            Check(5, TroopKind.Shield, 5, TroopKind.Infantry, 4, 5);      // 7.5 vs 5: one shield survives
            Check(5, TroopKind.Ram, 2, TroopKind.Infantry, 4, 2);         // 2.5 vs 2: rams lose ceil(2/0.5) = 4
            Check(5, TroopKind.Ram, 3, TroopKind.Infantry, 5, 3);         // 2.5 vs 3: rams wiped, infantry lose ceil(2.5) = 3
            Check(5, TroopKind.Runner, 4, TroopKind.Infantry, 5, 4);      // 3.5 vs 4: runners lose, take ceil(3.5) = 4 with them
            Check(5, TroopKind.Shield, 5, TroopKind.Ram, 2, 5);           // 7.5 vs 2.5
        }

        [Test]
        public void SiegeMath_RamsBreakFortifiedBuildings_RunnersHitLighter()
        {
            var d = new LevelData();
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 0f, -3f, Owners.Player, 30));
            d.buildings.Add(new BuildingSpec(BuildingType.Tower, -2f, 2f, Owners.Neutral, 12));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 2f, 2f, Owners.Neutral, 6));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 4f, 7f, 2, 5));
            var m = new Match(d);
            var tower = m.Buildings[1]; var barracks = m.Buildings[2];
            Assert.AreEqual(1f / 1.5f, m.DamagePerTroop(tower, TroopKind.Infantry), 1e-4f);
            Assert.AreEqual(1.25f, m.DamagePerTroop(tower, TroopKind.Ram), 1e-4f, "rams ignore the tower's 1.5 defence");
            Assert.AreEqual(1.25f, m.DamagePerTroop(barracks, TroopKind.Ram), 1e-4f);
            Assert.AreEqual(0.8f, m.DamagePerTroop(barracks, TroopKind.Runner), 1e-4f);

            m.Resolve(tower, Owners.Player, 10, TroopKind.Infantry);
            Assert.AreEqual(Owners.Neutral, tower.Owner, "10 infantry only kill 6.7 of 12");
            tower.Troops = 12f;
            m.Resolve(tower, Owners.Player, 10, TroopKind.Ram);
            Assert.AreEqual(Owners.Player, tower.Owner, "10 rams deal 12.5");
            Assert.AreEqual(0.5f / 1.25f, tower.Troops, 1e-3f, "the rams still standing garrison it");

            m.Resolve(barracks, Owners.Player, 10, TroopKind.Runner); // 8 damage vs 6
            Assert.AreEqual(Owners.Player, barracks.Owner);
            Assert.AreEqual(2f / 0.8f, barracks.Troops, 1e-3f);
        }

        [Test]
        public void PlainInfantry_KeepsTheOriginalRules()
        {
            // the numbers the original game was balanced on must not move
            var d = new LevelData();
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 0f, -1.5f, Owners.Player, 20));
            d.buildings.Add(new BuildingSpec(BuildingType.Headquarters, 0f, 1.5f, 2, 10));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 4f, 7f, 2, 5));
            var m = new Match(d);
            m.Resolve(m.Buildings[1], Owners.Player, 13);
            Assert.AreEqual(10f - 13f / 1.3f, m.Buildings[1].Troops, 1e-3f);
            Assert.AreEqual(GameConfig.LinkRange, m.Buildings[0].SendRange, 1e-4f);
            Assert.AreEqual(1f, m.Buildings[0].SendSpeed);
            Assert.AreEqual(1, m.Buildings[1].ShotDamage);
        }

        // ───────────────────────────── unlocks ─────────────────────────────

        [Test]
        public void Unlocks_FollowTheCampaign()
        {
            Assert.AreEqual(1, Unlocks.KindMask(1), "infantry only at the start");
            Assert.AreEqual(1, Unlocks.KindMask(11));
            Assert.AreEqual(0b0011, Unlocks.KindMask(12), "runners at 12");
            Assert.AreEqual(0b0111, Unlocks.KindMask(24), "shields at 24");
            Assert.AreEqual(0b1111, Unlocks.KindMask(36), "rams at 36");
            Assert.IsFalse(Unlocks.StructureAt(BuildingType.Ballista, 6));
            Assert.IsTrue(Unlocks.StructureAt(BuildingType.Ballista, 7));
            Assert.IsTrue(Unlocks.StructureAt(BuildingType.Bastion, 18));
            Assert.IsTrue(Unlocks.StructureAt(BuildingType.Beacon, 30));
            Assert.IsTrue(Unlocks.StructureAt(BuildingType.Tower, 1));

            // the player's own progress decides what they can pick
            Assert.AreEqual(1, Unlocks.PlayerTier);
            Progress.UnlockThrough(25);
            Assert.AreEqual(25, Unlocks.PlayerTier);
            Assert.AreEqual(0b0111, Unlocks.KindMask(Unlocks.PlayerTierFor(0)));
            Assert.AreEqual(0b1111, Unlocks.KindMask(Unlocks.PlayerTierFor(60)), "a late daily map lends its troops");
        }

        [Test]
        public void Campaign_NewStructuresAppearOnlyFromTheirUnlockLevel_AndEachHasAShowcase()
        {
            var firstSeen = new Dictionary<BuildingType, int>();
            for (int n = 1; n <= Campaign.Count; n++)
            {
                var d = Campaign.Level(n);
                Assert.AreEqual(n, d.tier, $"level {n} knows its tier");
                foreach (var b in d.buildings)
                {
                    Assert.IsTrue(Unlocks.StructureAt(b.type, n), $"level {n} has a {b.type} before it unlocks");
                    if (!firstSeen.ContainsKey(b.type)) firstSeen[b.type] = n;
                }
            }
            Assert.AreEqual(7, firstSeen[BuildingType.Ballista]);
            Assert.AreEqual(18, firstSeen[BuildingType.Bastion]);
            Assert.AreEqual(30, firstSeen[BuildingType.Beacon]);
            StringAssert.Contains("Ballista", Campaign.Level(7).name);
            StringAssert.Contains("Shield Wall", Campaign.Level(18).name);
            StringAssert.Contains("Beacon", Campaign.Level(30).name);
            Assert.IsTrue(Campaign.IsHandMade(7) && Campaign.IsHandMade(18) && Campaign.IsHandMade(30));
            Assert.IsFalse(Campaign.IsHandMade(6));
        }

        [Test]
        public void IntroCards_ShowOncePerFeature_InUnlockOrder()
        {
            var types = new List<BuildingType> { BuildingType.Headquarters, BuildingType.Beacon, BuildingType.Ballista };
            var pending = Unlocks.PendingIntros(types, Unlocks.KindMask(24));
            CollectionAssert.AreEqual(new[] { Feature.Ballista, Feature.Runner, Feature.Shield, Feature.Beacon }, pending,
                "structures on the map and every unlocked troop kind, in unlock order (no bastion on this map, no rams yet)");
            Unlocks.MarkSeen(Feature.Ballista);
            Unlocks.MarkSeen(Feature.Runner);
            pending = Unlocks.PendingIntros(types, Unlocks.KindMask(24));
            CollectionAssert.AreEqual(new[] { Feature.Shield, Feature.Beacon }, pending);
            SaveSystem.Flush();
            SaveSystem.UseDirectory(dir);
            Assert.IsTrue(Unlocks.Seen(Feature.Ballista), "remembered across launches");
            Assert.IsFalse(Unlocks.Seen(Feature.Ram));
            Assert.AreEqual(0, Unlocks.PendingIntros(new List<BuildingType> { BuildingType.Tower }, 1).Count, "the original game needs no cards");
        }

        // ───────────────────────────── AI ─────────────────────────────

        static Match AiMap()
        {
            var d = new LevelData { tier = 40 };
            d.buildings.Add(new BuildingSpec(BuildingType.Headquarters, 0f, -5f, 2, 40));        // 0: AI
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, -2.5f, -5f, 2, 20));        // 1: AI
            d.buildings.Add(new BuildingSpec(BuildingType.Tower, 0f, 0.5f, Owners.Player, 12)); // 2: fortified
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 3.6f, -1.5f, Owners.Neutral, 4)); // 3: soft
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 2.6f, 4f, Owners.Player, 5));   // 4: player, past the tower
            d.buildings.Add(new BuildingSpec(BuildingType.Headquarters, -2.6f, 5.5f, Owners.Player, 10));
            return new Match(d);
        }

        [Test]
        public void Ai_ChoosesTroopsForTheJob()
        {
            var m = AiMap();
            var ai = new AiController(m, 2, Difficulty.Hard, 1);
            Assert.AreEqual(Unlocks.KindMask(40), ai.KindMask, "the AI fields what the map's tier allows");
            var hq = m.Buildings[0];
            Assert.AreEqual(TroopKind.Ram, ai.ChooseKind(hq, m.Buildings[2]), "rams against a tower");
            Assert.AreEqual(TroopKind.Infantry, ai.ChooseKind(hq, m.Buildings[3]), "plain troops for an easy neutral");
            Assert.IsTrue(ai.RouteUnderFire(hq, m.Buildings[4]), "the path to the far barracks passes the player's tower");
            Assert.AreEqual(TroopKind.Shield, ai.ChooseKind(hq, m.Buildings[4]), "shields through tower fire");
            Assert.AreEqual(TroopKind.Runner, ai.ChooseKind(m.Buildings[1], hq), "runners to reinforce");

            ai.KindMask = Unlocks.KindMask(12);
            Assert.AreEqual(TroopKind.Infantry, ai.ChooseKind(hq, m.Buildings[2]), "no rams before they unlock");
            Assert.AreEqual(TroopKind.Infantry, ai.ChooseKind(hq, m.Buildings[4]), "no shields before they unlock");
            ai.KindMask = 1;
            Assert.AreEqual(TroopKind.Infantry, ai.ChooseKind(m.Buildings[1], hq));
        }

        [Test]
        public void Ai_AttacksWithRams_AndSendsFewerOfThem()
        {
            var m = AiMap();
            m.Buildings[3].Owner = 2; // nothing soft left: the tower is the target in range
            var ai = new AiController(m, 2, Difficulty.Hard, 1);
            var sentKinds = new List<TroopKind>();
            m.SquadSpawned += s => { if (s.Owner == 2) sentKinds.Add(s.Kind); };
            for (int i = 0; i < 30 * 8; i++) { ai.Tick(Match.Step); m.Tick(Match.Step); }
            Assert.Contains(TroopKind.Ram, sentKinds, "the AI broke the tower with rams");
        }

        [Test]
        public void Ai_UsesTheNewTypes_InARealLateLevel_AndNeverEarly()
        {
            HashSet<TroopKind> KindsUsed(int level)
            {
                var m = new Match(Campaign.Level(level));
                var used = new HashSet<TroopKind>();
                m.SquadSpawned += s => used.Add(s.Kind);
                var ais = new List<AiController> { new AiController(m, Owners.Player, Difficulty.Hard, 5) };
                foreach (var a in m.Level.ai) ais.Add(new AiController(m, a.owner, a.difficulty, a.owner));
                for (int i = 0; i < 30 * 240 && !m.Ended; i++) { foreach (var ai in ais) ai.Tick(Match.Step); m.Tick(Match.Step); }
                return used;
            }
            var early = KindsUsed(10);
            CollectionAssert.AreEquivalent(new[] { TroopKind.Infantry }, early, "level 10 is infantry only");
            var late = KindsUsed(60);
            Assert.GreaterOrEqual(late.Count, 3, "a late battle mixes troop types: " + string.Join(",", late));
        }

        [Test]
        public void Ai_UsesBeaconReach()
        {
            var d = new LevelData { tier = 40 };
            d.buildings.Add(new BuildingSpec(BuildingType.Beacon, 0f, -4.6f, 2, 30));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 0f, 4.4f, Owners.Neutral, 3)); // 9 away: only the beacon reaches
            d.buildings.Add(new BuildingSpec(BuildingType.Headquarters, 3.8f, 7.6f, Owners.Player, 30));
            var m = new Match(d);
            var ai = new AiController(m, 2, Difficulty.Hard, 3);
            for (int i = 0; i < 30 * 12; i++) { ai.Tick(Match.Step); m.Tick(Match.Step); }
            Assert.AreEqual(2, m.Buildings[1].Owner, "the AI took the far building through the beacon");
        }

        // ───────────────────────────── saves ─────────────────────────────

        [Test]
        public void OldVersion2Save_Migrates_AndUnlocksFromItsStars()
        {
            // a save written by 1.1.0 (v2): no intro flags at all
            var json = "{\"version\":2,\"stars\":\"" + new string('3', 25) + "\",\"coins\":120,\"color\":\"blue\",\"helmet\":\"basic\",\"ownedColors\":\"blue\",\"ownedHelmets\":\"basic\",\"stats\":{\"battles\":30}}";
            SaveSystem.WriteRawForTests(json);
            Assert.AreEqual(SaveData.CurrentVersion, SaveSystem.Data.version);
            Assert.AreEqual(3, SaveData.CurrentVersion);
            Assert.AreEqual("", SaveSystem.Data.intros);
            Assert.AreEqual(120, Wallet.Coins, "nothing else changes");
            Assert.AreEqual(3, Progress.StarsFor(25));
            Assert.AreEqual(26, Unlocks.PlayerTier);
            Assert.AreEqual(0b0111, Unlocks.KindMask(Unlocks.PlayerTier), "runners and shields are already open for a level-26 player");
            var pending = Unlocks.PendingIntros(new List<BuildingType> { BuildingType.Bastion }, Unlocks.KindMask(Unlocks.PlayerTier));
            CollectionAssert.AreEqual(new[] { Feature.Runner, Feature.Bastion, Feature.Shield }, pending, "their intro cards show once in the next battle");

            // and the migrated save writes and reads back as v3
            Unlocks.MarkSeen(Feature.Runner);
            SaveSystem.Flush();
            SaveSystem.UseDirectory(dir);
            Assert.AreEqual(3, SaveSystem.Data.version);
            Assert.IsTrue(Unlocks.Seen(Feature.Runner));
        }

        [Test]
        public void OldBattleSnapshot_ResumesAsInfantry()
        {
            // a battle saved by 1.1.0: squads and orders without kind or wound
            var level = new LevelData();
            level.buildings.Add(new BuildingSpec(BuildingType.Barracks, 0f, -3f, Owners.Player, 10));
            level.buildings.Add(new BuildingSpec(BuildingType.Barracks, 0f, 3f, 2, 10));
            var old = new MatchSnapshot { level = level, elapsed = 12f, nextSquadId = 9 };
            old.buildings.Add(new MatchSnapshot.BuildingState { owner = 1, level = 1, troops = 4 });
            old.buildings.Add(new MatchSnapshot.BuildingState { owner = 2, level = 1, troops = 6 });
            string json = JsonUtility.ToJson(old)
                .Replace("\"squads\":[]", "\"squads\":[{\"id\":3,\"owner\":1,\"count\":5,\"from\":0,\"to\":1,\"travelled\":1.0,\"lane\":0.0}]")
                .Replace("\"orders\":[]", "\"orders\":[{\"owner\":1,\"from\":0,\"to\":1,\"remaining\":4,\"emitted\":1,\"timer\":0.05}]");
            StringAssert.DoesNotContain("kind", json);
            var snap = JsonUtility.FromJson<MatchSnapshot>(json);
            Assert.AreEqual(MatchSnapshot.Format, snap.format, "the format number didn't change, so old saved battles still offer to resume");
            var m = Match.Restore(snap);
            Assert.AreEqual(1, m.Squads.Count);
            Assert.AreEqual(TroopKind.Infantry, m.Squads[0].Kind);
            Assert.AreEqual(GameConfig.TroopSpeed, m.Squads[0].Speed, 1e-4f);
            Run(m, 0.2f);
            foreach (var q in m.Squads) Assert.AreEqual(TroopKind.Infantry, q.Kind, "the half-sent order also comes out as infantry");
        }

        [Test]
        public void Snapshot_KeepsTroopKindsAndShieldDamage()
        {
            var d = new LevelData();
            d.buildings.Add(new BuildingSpec(BuildingType.Beacon, 0f, -3f, Owners.Player, 30));
            d.buildings.Add(new BuildingSpec(BuildingType.Barracks, 0f, 4f, 2, 10));
            var m = new Match(d);
            m.SendCount(Owners.Player, 0, 1, 10, out _, TroopKind.Ram);
            m.SendCount(Owners.Player, 0, 1, 5, out _, TroopKind.Shield);
            Run(m, 0.4f);
            foreach (var q in m.Squads) if (q.Kind == TroopKind.Shield) q.Wound = 0.5f;
            var json = JsonUtility.ToJson(m.Capture());
            var r = Match.Restore(JsonUtility.FromJson<MatchSnapshot>(json));
            Assert.AreEqual(m.Squads.Count, r.Squads.Count);
            for (int i = 0; i < m.Squads.Count; i++)
            {
                Assert.AreEqual(m.Squads[i].Kind, r.Squads[i].Kind);
                Assert.AreEqual(m.Squads[i].Speed, r.Squads[i].Speed, 1e-4f, "speed comes back from the kind and the beacon");
                Assert.AreEqual(m.Squads[i].Wound, r.Squads[i].Wound, 1e-4f);
            }
            var ram = r.Squads.Find(q => q.Kind == TroopKind.Ram);
            Assert.IsNotNull(ram);
            Assert.AreEqual(GameConfig.TroopSpeed * 0.6f * 1.4f, ram.Speed, 1e-4f, "rams from a beacon");
        }

        // ───────────────────────────── art ─────────────────────────────

        [Test]
        public void EveryNewTypeHasItsOwnMesh()
        {
            var seen = new HashSet<string>();
            foreach (BuildingType t in System.Enum.GetValues(typeof(BuildingType)))
                for (int l = 1; l <= GameConfig.MaxBuildingLevel; l++)
                {
                    var mesh = ArtFactory.Building(t, l);
                    Assert.Greater(mesh.vertexCount, 0);
                    if (l == 1) Assert.IsTrue(seen.Add(mesh.vertexCount + " " + mesh.bounds.size.ToString("F2")), $"{t} looks different from the others");
                }
            var kinds = new HashSet<int>();
            for (int k = 0; k < TroopStats.KindCount; k++) Assert.IsTrue(kinds.Add(ArtFactory.Soldier(0, (TroopKind)k).vertexCount), $"{(TroopKind)k} has its own silhouette");
        }
    }
}
