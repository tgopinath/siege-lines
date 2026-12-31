using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using SiegeLines.AI;
using SiegeLines.Core;
using SiegeLines.Gameplay;
using SiegeLines.Online;
using UnityEngine;

namespace SiegeLines.Tests
{
    /// <summary>Online play: deterministic battles and replays, build rules, Elo, the weekly seed, the command log.</summary>
    public class OnlineTests
    {
        // ───────────────────────────── helpers ─────────────────────────────

        /// <summary>
        /// Plays an online battle with a Hard AI as the attacker ("a player"), recording its commands
        /// the way live play does (through Match.CommandApplied, stamped with the tick).
        /// </summary>
        internal static OnlineBattle PlayWithBot(DefenseLayout layout, ulong seed, int botSeed, int attackerTier = 100, int defenderTier = 100, int surrenderAt = int.MaxValue)
        {
            var b = new OnlineBattle(layout, defenderTier, attackerTier, seed);
            var bot = new AiController(b.Match, Owners.Player, Difficulty.Hard, new DetRandom((ulong)botSeed)) { KindMask = b.AttackerKindMask };
            while (!b.Finished)
            {
                bot.Tick(Match.Step); // between steps, as a player's taps land between frames
                if (b.Tick >= surrenderAt) { b.Surrender(); break; }
                b.Step();
            }
            return b;
        }

        static DefenseLayout Strong() => DefenseLayout.Decode("3,0,64,2;2,-20,40,1;2,20,40,1;5,0,44,1;1,-28,58,1;0,28,58,1");

        static T Run<T>(Task<T> t) { return t.GetAwaiter().GetResult(); }
        static void Run(Task t) { t.GetAwaiter().GetResult(); }

        // ───────────────────────────── determinism ─────────────────────────────

        [Test]
        public void DetRandom_IsAFixedSequence()
        {
            var a = new DetRandom(42); var b = new DetRandom(42); var c = new DetRandom(43);
            bool differs = false;
            for (int i = 0; i < 1000; i++)
            {
                uint x = a.NextUInt();
                Assert.AreEqual(x, b.NextUInt());
                if (x != c.NextUInt()) differs = true;
            }
            Assert.IsTrue(differs);
            // pinned values: if these change, every stored replay breaks
            var p = new DetRandom(1);
            var got = new uint[] { p.NextUInt(), p.NextUInt(), p.NextUInt() };
            Debug.Log($"[OnlineTests] DetRandom(1): {got[0]} {got[1]} {got[2]}");
            CollectionAssert.AreEqual(Pinned, got);
            Assert.AreEqual(0xaf63dc4c8601ec8cUL, DetRandom.Hash("a"), "FNV-1a 64");
        }

        static readonly uint[] Pinned = { 1695105466u, 1423115009u, 634581793u };

        [Test]
        public void SameLayoutAndAttack_GiveIdenticalResults_AcrossRuns()
        {
            var layout = Strong();
            Assert.IsTrue(LayoutRules.IsValid(layout, 100), string.Join("; ", LayoutRules.Validate(layout, 100)));
            ulong seed = OnlineBattle.SeedFor("alice_bob_3");
            var first = PlayWithBot(layout, seed, 7);
            var o1 = first.Outcome();
            Assert.Greater(first.Commands.Count, 5, "the bot actually played");
            for (int run = 0; run < 3; run++)
            {
                var again = PlayWithBot(layout, seed, 7).Outcome();
                Assert.IsTrue(o1.Identical(again), $"run {run}: {o1.hash} vs {again.hash}");
            }
            // and the defender's replay from the command log alone matches bit for bit
            var cmds = CommandLog.Decode(CommandLog.Encode(first.Commands));
            var replayed = OnlineBattle.Replay(layout, 100, 100, seed, cmds, o1.ticks);
            Assert.IsTrue(replayed.valid);
            Assert.IsTrue(o1.Identical(replayed), $"live {o1.stars}★ {o1.destruction}% {o1.hash} vs replay {replayed.stars}★ {replayed.destruction}% {replayed.hash}");
        }

        [Test]
        public void Replay_MatchesLivePlay_ForManyBattles()
        {
            int stars = 0;
            for (int i = 0; i < 6; i++)
            {
                var layout = LayoutRules.Generate((ulong)(1000 + i), 100);
                ulong seed = OnlineBattle.SeedFor("p" + i);
                var live = PlayWithBot(layout, seed, 100 + i, attackerTier: 12 + i * 8);
                var o = live.Outcome();
                stars += o.stars;
                var r = OnlineBattle.Replay(layout, 100, 12 + i * 8, seed, CommandLog.Decode(CommandLog.Encode(live.Commands)), o.ticks);
                Assert.IsTrue(o.Identical(r), $"battle {i}: live {o.hash} replay {r.hash}");
            }
            Debug.Log($"[OnlineTests] 6 bot raids scored {stars} stars in total");
        }

        [Test]
        public void Surrender_ReplaysToTheSameTick()
        {
            var layout = LayoutRules.Starter();
            ulong seed = OnlineBattle.SeedFor("quitter");
            var live = PlayWithBot(layout, seed, 3, surrenderAt: 900);
            var o = live.Outcome();
            Assert.AreEqual(900, o.ticks);
            var r = OnlineBattle.Replay(layout, 100, 100, seed, live.Commands, o.ticks);
            Assert.IsTrue(o.Identical(r));
        }

        [Test]
        public void TamperedLogs_AreCaught()
        {
            var layout = LayoutRules.Starter();
            ulong seed = OnlineBattle.SeedFor("cheat");
            var live = PlayWithBot(layout, seed, 5);
            var o = live.Outcome();
            var cmds = new List<BattleCommand>(live.Commands);
            int i = cmds.FindIndex(c => c.op == MatchCommand.Op.Send);
            var c0 = cmds[i]; c0.count += 500; cmds[i] = c0; // more troops than the building had
            Assert.IsFalse(OnlineBattle.Replay(layout, 100, 100, seed, cmds, o.ticks).valid);

            cmds = new List<BattleCommand>(live.Commands);
            var c1 = cmds[i]; c1.from = LayoutRules.FirstDefenseIndex; cmds[i] = c1; // sending from the defender's HQ
            Assert.IsFalse(OnlineBattle.Replay(layout, 100, 100, seed, cmds, o.ticks).valid);

            cmds = new List<BattleCommand>(live.Commands);
            var c2 = cmds[i]; c2.kind = TroopKind.Ram; cmds[i] = c2; // rams before they are unlocked
            Assert.IsFalse(OnlineBattle.Replay(layout, 100, 1, seed, cmds, o.ticks).valid);

            // a different seed (the attacker can't choose one) changes the defence's play
            var other = OnlineBattle.Replay(layout, 100, 100, seed + 1, live.Commands, o.ticks);
            Assert.IsTrue(!other.valid || other.hash != o.hash);
        }

        [Test]
        public void SimulationHasNoFrameRateDependence()
        {
            // the same commands applied at the same ticks give the same result whatever the frame pacing
            var layout = LayoutRules.Starter();
            ulong seed = OnlineBattle.SeedFor("frames");
            var live = PlayWithBot(layout, seed, 11);
            var o = live.Outcome();
            var b = OnlineBattle.ForReplay(layout, 100, 100, seed, o.ticks);
            var rng = new System.Random(5);
            int next = 0;
            float acc = 0f;
            while (!b.Finished)
            {
                acc += (float)(rng.NextDouble() * 0.05); // 0–50 ms frames, like MatchController with Time.deltaTime
                while (acc >= Match.Step - 1e-5f && !b.Finished) { b.ApplyDue(live.Commands, ref next); b.Step(); acc -= Match.Step; }
            }
            Assert.AreEqual(o.hash, b.Outcome().hash);
        }

        // ───────────────────────────── layouts ─────────────────────────────

        [Test]
        public void Layout_EncodeDecode_RoundTrips()
        {
            var l = Strong();
            var back = DefenseLayout.Decode(l.Encode());
            Assert.AreEqual(l.Encode(), back.Encode());
            Assert.IsNull(DefenseLayout.Decode("3,0,64"));
            Assert.IsNull(DefenseLayout.Decode("9,0,64,1"));
            Assert.IsNull(DefenseLayout.Decode("a,b,c,d"));
            Assert.IsNull(DefenseLayout.Decode(new string('1', 400)));
        }

        [Test]
        public void Layout_Validation()
        {
            Assert.IsEmpty(LayoutRules.Validate(LayoutRules.Starter(), 1));
            Assert.AreEqual(31, LayoutRules.Points(LayoutRules.Starter()));

            string Err(string code, int tier = 100) => string.Join("|", LayoutRules.Validate(DefenseLayout.Decode(code), tier));
            StringAssert.Contains("exactly one HQ", Err("0,0,40,1;0,-20,60,1;0,20,60,1"));
            StringAssert.Contains("exactly one HQ", Err("3,0,64,1;3,-25,45,1;0,25,45,1"));
            StringAssert.Contains("too close", Err("3,0,64,1;0,0,50,1;0,25,45,1"));
            StringAssert.Contains("outside your half", Err("3,0,64,1;0,-25,45,1;0,0,-10,1"));
            StringAssert.Contains("outside your half", Err("3,0,64,1;0,-25,45,1;0,45,45,1"));
            StringAssert.Contains("Over budget", Err("3,0,64,3;2,-25,45,3;2,25,45,3;4,0,20,3"));
            StringAssert.Contains("At most 3 towers", Err("3,0,64,1;2,-30,45,1;2,30,45,1;2,0,40,1;2,0,15,1"));
            StringAssert.Contains("unlocks at campaign level 18", Err("3,0,64,1;5,-25,45,1;0,25,45,1", tier: 10));
            Assert.IsEmpty(LayoutRules.Validate(DefenseLayout.Decode("3,0,64,1;5,-25,45,1;0,25,45,1"), 18));
            StringAssert.Contains("level must be", Err("3,0,64,4;0,-25,45,1;0,25,45,1"));
            StringAssert.Contains("Place at least", Err("3,0,64,1;0,-25,45,1"));
            StringAssert.Contains("At most 2 of each", Err("3,0,64,1;5,-30,45,1;5,30,45,1;5,0,40,1"));
        }

        [Test]
        public void Layout_GeneratedBasesAreAlwaysValid()
        {
            for (int i = 0; i < 40; i++)
            {
                int tier = 1 + i * 3;
                var l = LayoutRules.Generate((ulong)(i * 977 + 1), tier);
                Assert.IsTrue(LayoutRules.IsValid(l, tier), $"seed {i}: {string.Join("; ", LayoutRules.Validate(l, tier))}");
                Assert.AreEqual(l.Encode(), LayoutRules.Generate((ulong)(i * 977 + 1), tier).Encode(), "same seed, same base");
            }
        }

        [Test]
        public void BattleMap_HasTheAttackKitAndTheDefence()
        {
            var level = LayoutRules.ToLevel(LayoutRules.Starter(), 40, 9);
            Assert.AreEqual(LayoutRules.FirstDefenseIndex + 5, level.buildings.Count);
            Assert.AreEqual(Owners.Player, level.buildings[0].owner);
            Assert.AreEqual(LayoutRules.DefenderOwner, level.buildings[LayoutRules.FirstDefenseIndex].owner);
            Assert.IsTrue(LevelGenerator.IsConnected(level));
            Assert.AreEqual(LayoutRules.StartTroops(BuildingType.Headquarters, 1), level.buildings[LayoutRules.FirstDefenseIndex].troops);
        }

        // ───────────────────────────── trophies ─────────────────────────────

        [Test]
        public void Elo_Math()
        {
            Assert.AreEqual(0.5, Trophies.Expected(1000, 1000), 1e-9);
            Assert.AreEqual(1.0 / 11.0, Trophies.Expected(1000, 1400), 1e-9);
            Assert.AreEqual(-16, Trophies.Delta(1000, 1000, 0));
            Assert.AreEqual(-5, Trophies.Delta(1000, 1000, 1));
            Assert.AreEqual(5, Trophies.Delta(1000, 1000, 2));
            Assert.AreEqual(16, Trophies.Delta(1000, 1000, 3));
            Assert.AreEqual(29, Trophies.Delta(1000, 1400, 3), "beating a stronger base pays more");
            Assert.AreEqual(-3, Trophies.Delta(1000, 1400, 0), "losing to it costs little");
            for (int a = 0; a <= 3000; a += 250)
                for (int d = 0; d <= 3000; d += 250)
                    for (int s = 0; s <= 3; s++)
                    {
                        int x = Trophies.Delta(a, d, s);
                        Assert.That(x, Is.InRange(-Trophies.K, Trophies.K));
                        if (s > 0) Assert.GreaterOrEqual(x, Trophies.Delta(a, d, s - 1), "more stars never pay less");
                    }
            Assert.AreEqual(0, Trophies.Apply(10, -16), "never below zero");
        }

        // ───────────────────────────── tournament ─────────────────────────────

        [Test]
        public void Tournament_WeekAndSeed()
        {
            var mon = new DateTime(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc);
            int w = TournamentWeek.Index(mon);
            Assert.AreEqual("2026-W53", TournamentWeek.IsoLabel(w));
            Assert.AreEqual(w, TournamentWeek.Index(new DateTime(2027, 1, 3, 23, 59, 59, DateTimeKind.Utc)), "Sunday night is the same week");
            Assert.AreEqual(w - 1, TournamentWeek.Index(mon.AddSeconds(-1)), "Sunday before is the last week");
            Assert.AreEqual("2027-W01", TournamentWeek.IsoLabel(w + 1));
            Assert.AreEqual("2026-W01", TournamentWeek.IsoLabel(TournamentWeek.Index(new DateTime(2025, 12, 29, 12, 0, 0, DateTimeKind.Utc))));
            Assert.AreEqual("2020-W53", TournamentWeek.IsoLabel(TournamentWeek.Index(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc))));
            Assert.AreEqual(DayOfWeek.Monday, TournamentWeek.StartOf(w).DayOfWeek);
            Assert.AreEqual(mon, TournamentWeek.StartOf(w));

            Assert.AreEqual(TournamentWeek.Seed(w), TournamentWeek.Seed(TournamentWeek.Index(mon.AddDays(3))));
            Assert.AreNotEqual(TournamentWeek.Seed(w), TournamentWeek.Seed(w + 1));
            Assert.AreEqual(TournamentWeek.Layout(w).Encode(), TournamentWeek.Layout(w).Encode(), "everyone gets the same base");
            Assert.AreNotEqual(TournamentWeek.Layout(w).Encode(), TournamentWeek.Layout(w + 1).Encode());
            for (int i = 0; i < 12; i++) Assert.IsTrue(LayoutRules.IsValid(TournamentWeek.Layout(w + i), 100));
        }

        [Test]
        public void Tournament_ScoreOrdersStarsThenDestructionThenSpeed()
        {
            int S(int stars, int d, int ticks) => TournamentWeek.Score(new BattleOutcome { stars = stars, destruction = d, ticks = ticks });
            Assert.Greater(S(2, 60, 4000), S(1, 99, 300));
            Assert.Greater(S(1, 80, 4000), S(1, 60, 300));
            Assert.Greater(S(3, 100, 1500), S(3, 100, 3000));
            Assert.AreEqual(0, S(0, 0, 4500));
            Assert.LessOrEqual(S(3, 100, 1), 3549);
            Assert.Greater(S(1, 60, 4400), S(1, 50, 30), "one more building beats any speed");
        }

        // ───────────────────────────── command log ─────────────────────────────

        [Test]
        public void CommandLog_RoundTripsAndRejectsJunk()
        {
            var cmds = new List<BattleCommand>
            {
                new BattleCommand { tick = 0, op = MatchCommand.Op.Send, from = 0, to = 7, count = 20, kind = TroopKind.Runner },
                new BattleCommand { tick = 31, op = MatchCommand.Op.Upgrade, from = 1, to = 1 },
                new BattleCommand { tick = 4400, op = MatchCommand.Op.Send, from = 2, to = 11, count = 3, kind = TroopKind.Ram },
            };
            var s = CommandLog.Encode(cmds);
            Assert.AreEqual("0.0.7.20.1;u31.1;4400.2.11.3.3", s);
            var back = CommandLog.Decode(s);
            Assert.AreEqual(3, back.Count);
            Assert.AreEqual(cmds[2].kind, back[2].kind);
            Assert.AreEqual(MatchCommand.Op.Upgrade, back[1].op);
            Assert.IsNull(CommandLog.Decode("5.0.7.20.0;3.0.7.20.0"), "out of order");
            Assert.IsNull(CommandLog.Decode("1.2.3"));
            Assert.IsNull(CommandLog.Decode("1.0.7.20.9"), "unknown troop kind");
            Assert.IsEmpty(CommandLog.Decode(""));
        }

        [Test]
        public void Json_RoundTrip()
        {
            var o = Json.Parse("{\"a\":[1,2.5,\"x\\\"y\",true,null,{\"b\":-3}]}") as Dictionary<string, object>;
            var a = (List<object>)o["a"];
            Assert.AreEqual(1L, a[0]); Assert.AreEqual(2.5, a[1]); Assert.AreEqual("x\"y", a[2]); Assert.AreEqual(true, a[3]); Assert.IsNull(a[4]);
            Assert.AreEqual(-3L, ((Dictionary<string, object>)a[5])["b"]);
            Assert.AreEqual(Json.Write(o), Json.Write(Json.Parse(Json.Write(o))));
            var v = FirestoreStore.ToValue(new Dictionary<string, object> { ["n"] = 5L, ["s"] = "x", ["l"] = new List<object> { true } });
            var back = (Dictionary<string, object>)FirestoreStore.FromValue((Dictionary<string, object>)Json.Parse(Json.Write(v)));
            Assert.AreEqual(5L, back["n"]); Assert.AreEqual("x", back["s"]);
        }

        // ───────────────────────────── service flows (in-memory store) ─────────────────────────────

        /// <summary>Two (or more) players sharing one in-memory database.</summary>
        class World
        {
            public readonly MemoryStore Db = new MemoryStore();
            public OnlineService As(string uid, int tier = 40)
            {
                Db.Uid = uid;
                var s = new OnlineService(new SharedStore(Db, uid));
                Run(s.Connect(tier));
                return s;
            }
        }

        /// <summary>A view of the shared store as one player (the uid travels with the service).</summary>
        class SharedStore : IDocStore
        {
            readonly MemoryStore db; readonly string uid;
            public SharedStore(MemoryStore db, string uid) { this.db = db; this.uid = uid; }
            public string Uid => uid;
            public bool SignedIn => true;
            public Task<string> SignIn() => Task.FromResult(uid);
            public Task<Doc> Get(string path) => db.Get(path);
            public Task Commit(params Write[] writes) => db.Commit(writes);
            public Task<List<Doc>> Run(Query q) => db.Run(q);
        }

        [Test]
        public void Service_AttackDefendAndVerify()
        {
            var world = new World();
            var bob = world.As("bob");
            Assert.AreEqual(1, bob.Me.LayoutVersion, "new players publish the starter base");
            Assert.IsEmpty(Run(bob.PublishLayout(Strong())));
            Assert.IsNotEmpty(Run(bob.PublishLayout(DefenseLayout.Decode("3,0,64,1;3,-25,45,1;0,25,45,1"))), "invalid bases are refused");
            var alice = world.As("alice");

            var opp = Run(alice.FindOpponent());
            Assert.IsNotNull(opp);
            Assert.AreEqual("bob", opp.Uid);
            Assert.AreEqual(2, opp.Version);
            var ticket = Run(alice.StartAttack(opp));
            Assert.AreEqual(1000 - 16, alice.Me.Trophies, "the no-star loss is paid up front");
            Assert.IsNull(Run(alice.FindOpponent()), "one attack per layout version");

            var battle = PlayWithBot(opp.Layout, ticket.Seed, 9, attackerTier: ticket.AttackerTier, defenderTier: opp.Tier);
            var o = battle.Outcome();
            int delta = Run(alice.FinishAttack(ticket, o, battle.Commands));
            Assert.AreEqual(Trophies.Delta(1000, 1000, o.stars), delta);
            Assert.AreEqual(1000 + delta, alice.Me.Trophies);

            var log = Run(bob.DefenseLog());
            Assert.AreEqual(1, log.Count);
            Assert.IsTrue(OnlineService.Verify(log[0], out var replayed), "the defender's replay agrees");
            Assert.AreEqual(o.hash, replayed.hash);
            int applied = Run(bob.ApplyDefenses(log, DateTime.UtcNow));
            Assert.AreEqual(-delta, applied);
            Assert.AreEqual(2000, alice.Me.Trophies + bob.Me.Trophies, "Elo is zero-sum");
            Assert.AreEqual(0, Run(bob.ApplyDefenses(Run(bob.DefenseLog()), DateTime.UtcNow)), "applied once");
        }

        [Test]
        public void Service_DisputedAttacksDontMoveTheDefender()
        {
            var world = new World();
            var bob = world.As("bob");
            var alice = world.As("alice");
            var opp = Run(alice.FindOpponent());
            var ticket = Run(alice.StartAttack(opp));
            var battle = PlayWithBot(opp.Layout, ticket.Seed, 4);
            var fake = battle.Outcome();
            fake.destruction = (fake.destruction + 17) % 101; // claims something the replay doesn't show
            Run(alice.FinishAttack(ticket, fake, battle.Commands));
            var log = Run(bob.DefenseLog());
            Assert.IsFalse(OnlineService.Verify(log[0], out _));
            Assert.AreEqual(0, Run(bob.ApplyDefenses(log, DateTime.UtcNow)));
            Assert.IsFalse(Run(bob.DefenseLog())[0].Verified);
            Assert.IsTrue(Run(bob.DefenseLog())[0].Applied);
        }

        [Test]
        public void Service_MatchmakingPrefersNearbyTrophies()
        {
            var world = new World();
            var far = world.As("far");
            world.Db.Docs["sl_layouts/far"].Data["trophies"] = 1700L;
            var near = world.As("near");
            world.Db.Docs["sl_layouts/near"].Data["trophies"] = 1060L;
            var me = world.As("me");
            for (int i = 0; i < 10; i++) Assert.AreEqual("near", Run(me.FindOpponent(null, new System.Random(i))).Uid);
            world.Db.Docs["sl_layouts/near"].Data["code"] = "3,0,64,1;3,-25,45,1;0,25,45,1"; // tampered: never served
            var o = Run(me.FindOpponent());
            Assert.IsNull(o, "the far base is outside every window and the near one is invalid");
        }

        [Test]
        public void Service_Clans()
        {
            var world = new World();
            var lead = world.As("lead");
            var (clan, code) = Run(lead.CreateClan("Iron Wall", open: false, rng: new System.Random(1)));
            Assert.AreEqual(6, code.Length);
            var bob = world.As("bob");
            Assert.Throws<InvalidOperationException>(() => Run(bob.JoinClan(clan.Id)), "closed clans need the code");
            var joined = Run(bob.JoinClan(code));
            Assert.AreEqual(2, joined.Members);
            Assert.AreEqual(2000, joined.Trophies, "clan trophies = sum of members' best");

            // fill to 30
            for (int i = 0; i < 28; i++) { var p = world.As("m" + i); Run(p.JoinClan(code)); }
            var late = world.As("late");
            Assert.Throws<InvalidOperationException>(() => Run(late.JoinClan(code)), "30 members max");

            lead = world.As("lead");
            var members = Run(lead.Members(clan.Id));
            Assert.AreEqual(30, members.Count);
            Assert.AreEqual("leader", members[0].Role);
            Run(lead.SetRole("bob", "co"));
            Assert.Throws<InvalidOperationException>(() => Run(lead.LeaveClan()), "the leader hands over first");
            Run(lead.Kick(members.Find(m => m.Uid == "m0")));
            Assert.AreEqual(29, Run(lead.MyClan()).Members);
            var m0 = world.As("m0");
            Assert.IsNull(Run(m0.MyClan()), "a kicked member finds out and clears their pointer");
            Assert.AreEqual("", m0.Me.ClanId);

            Run(lead.SendEmote(2));
            var emotes = Run(lead.RecentEmotes());
            Assert.AreEqual("Well done", OnlineService.Emotes[emotes[0].Emote]);

            var other = world.As("other");
            Run(other.CreateClan("Open Gates", open: true));
            var ranking = Run(other.ClanRanking());
            Assert.AreEqual("Iron Wall", ranking[0].Name);
            Assert.AreEqual(2, ranking.Count);

            Run(lead.SetRole("bob", "leader"));
            Run(lead.LeaveClan());
            Assert.AreEqual(28, Run(world.As("bob").MyClan()).Members);
        }

        [Test]
        public void Service_Tournament()
        {
            var world = new World();
            int week = TournamentWeek.Index(DateTime.UtcNow);
            var a = world.As("a");
            for (int n = 1; n <= TournamentWeek.Attempts; n++)
            {
                var t = Run(a.StartRun(week));
                Assert.AreEqual(n, t.Attempt);
                var b = PlayWithBot(TournamentWeek.Layout(week), TournamentWeek.BattleSeed(week), n);
                Run(a.FinishRun(t, b.Outcome(), b.Commands));
            }
            Assert.Throws<InvalidOperationException>(() => Run(a.StartRun(week)), "three attempts");
            var bb = world.As("b");
            var tb = Run(bb.StartRun(week));
            Run(bb.FinishRun(tb, new BattleOutcome { stars = 3, destruction = 100, ticks = 300 }, new List<BattleCommand>()));
            var board = Run(bb.Board(week));
            Assert.AreEqual(2, board.Count);
            Assert.AreEqual("b", board[0].Uid);
            Assert.GreaterOrEqual(board[0].Best, board[1].Best);
        }
    }
}
