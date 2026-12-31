using System;
using System.Collections;
using System.Threading.Tasks;
using NUnit.Framework;
using SiegeLines.Online;
using UnityEngine;
using UnityEngine.TestTools;

namespace SiegeLines.Tests
{
    /// <summary>
    /// The REST client (UnityWebRequest → Auth + Firestore emulators, with the real sl_ rules loaded).
    /// Runs when SL_EMULATOR is set, e.g. from firebase/: `npm run test:unity-rest` (see README);
    /// otherwise it is skipped.
    /// </summary>
    public class OnlineRestTests
    {
        static FirestoreStore Store() => new FirestoreStore(new UnityHttp(), "demo-siege-lines", "fake-api-key",
                                                            emulatorHost: "127.0.0.1", firestorePort: 8180, authPort: 9199, persist: false);

        static IEnumerator Await(Task t)
        {
            float until = Time.realtimeSinceStartup + 120f;
            while (!t.IsCompleted && Time.realtimeSinceStartup < until) yield return null;
            Assert.IsTrue(t.IsCompleted, "timed out");
            if (t.IsFaulted) throw t.Exception.InnerException ?? t.Exception;
        }

        [UnityTest]
        public IEnumerator Rest_AttackClanAndTournament_AgainstTheEmulator()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SL_EMULATOR"))) { Assert.Ignore("Set SL_EMULATOR=1 and start the Firestore + Auth emulators to run"); yield break; }
            yield return Await(Flow());
        }

        static async Task Flow()
        {
            var bob = new OnlineService(Store());
            await bob.Connect(40);
            var alice = new OnlineService(Store());
            await alice.Connect(40);
            Assert.AreNotEqual(alice.Uid, bob.Uid, "two anonymous accounts");

            // the rules refuse a hand-edited trophy count
            int status = 0;
            try
            {
                await alice.Store.Commit(Write.Update(OnlineService.PlayerPath(alice.Uid),
                    new System.Collections.Generic.Dictionary<string, object> { ["trophies"] = 5000L, ["best"] = 5000L, ["updatedAt"] = ServerTimestamp.Value }));
            }
            catch (StoreException e) { status = e.Status; }
            Assert.AreEqual(403, status, "trophies can't be edited by hand");

            // attack: find (by trophies), reserve, play, post
            Opponent opp = null;
            for (int i = 0; i < 10 && (opp == null || opp.Uid != bob.Uid); i++) opp = await alice.FindOpponent();
            Assert.IsNotNull(opp);
            Assert.AreEqual(bob.Uid, opp.Uid);
            var ticket = await alice.StartAttack(opp);
            var battle = OnlineTests.PlayWithBot(opp.Layout, ticket.Seed, 21, attackerTier: ticket.AttackerTier, defenderTier: opp.Tier);
            var outcome = battle.Outcome();
            int delta = await alice.FinishAttack(ticket, outcome, battle.Commands);

            // defence: the defender's phone replays it and applies the opposite change
            var log = await bob.DefenseLog();
            Assert.AreEqual(1, log.Count);
            Assert.IsTrue(OnlineService.Verify(log[0], out var replayed));
            Assert.AreEqual(outcome.hash, replayed.hash, "bit-identical replay through the server round trip");
            Assert.AreEqual(-delta, await bob.ApplyDefenses(log, DateTime.UtcNow));
            Assert.AreEqual(2000, alice.Me.Trophies + bob.Me.Trophies);

            // clans: closed clan, join by code, emote, ranking, leave
            var (clan, code) = await bob.CreateClan("Rest Wall", open: false);
            var joined = await alice.JoinClan(code);
            Assert.AreEqual(2, joined.Members);
            await alice.SendEmote(3);
            Assert.AreEqual(3, (await bob.RecentEmotes())[0].Emote);
            var ranking = await alice.ClanRanking();
            Assert.AreEqual(clan.Id, ranking[0].Id);
            await alice.LeaveClan();
            Assert.AreEqual(1, (await bob.MyClan()).Members);

            // tournament: one run, on the board
            int week = TournamentWeek.Index(DateTime.UtcNow);
            var t = await alice.StartRun(week);
            var run = OnlineTests.PlayWithBot(TournamentWeek.Layout(week), TournamentWeek.BattleSeed(week), 5, attackerTier: alice.Me.Tier, defenderTier: TournamentWeek.DefenderTier);
            int score = await alice.FinishRun(t, run.Outcome(), run.Commands);
            var board = await bob.Board(week);
            Assert.AreEqual(score, board[0].Best);
            Debug.Log($"[OnlineRestTests] REST flow ok: attack {outcome.stars}★ {outcome.destruction}% (Δ{delta}), clan {clan.Id}, run score {score}");
        }
    }
}
