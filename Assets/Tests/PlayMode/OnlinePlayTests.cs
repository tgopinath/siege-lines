using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using SiegeLines.AI;
using SiegeLines.Core;
using SiegeLines.Gameplay;
using SiegeLines.Online;
using SiegeLines.UI;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace SiegeLines.Tests
{
    /// <summary>
    /// Online screens and battles in the real game, on an in-memory store seeded with other
    /// players. The key check: a battle played through the real frame loop and input path is
    /// replayed bit-for-bit by the defender.
    /// </summary>
    public class OnlinePlayTests
    {
        GameFlow flow;
        MemoryStore db;

        class As : IDocStore
        {
            readonly MemoryStore db; readonly string uid;
            public As(MemoryStore db, string uid) { this.db = db; this.uid = uid; }
            public string Uid => uid;
            public bool SignedIn => true;
            public Task<string> SignIn() => Task.FromResult(uid);
            public Task<Doc> Get(string path) => db.Get(path);
            public Task Commit(params Write[] writes) => db.Commit(writes);
            public Task<List<Doc>> Run(Query q) => db.Run(q);
        }

        static T Wait<T>(Task<T> t) => t.GetAwaiter().GetResult();
        static void Wait(Task t) => t.GetAwaiter().GetResult();

        OnlineService Player(string uid, int tier = 40) { var s = new OnlineService(new As(db, uid)); Wait(s.Connect(tier)); return s; }

        /// <summary>Other players with bases, a few attacks on "me", a clan and a weekly board.</summary>
        void Seed(bool withAttacks)
        {
            db = new MemoryStore("me") { Now = DateTime.UtcNow.AddHours(-6), Tick = TimeSpan.FromMinutes(3) };
            var others = new List<OnlineService>();
            for (int i = 0; i < 5; i++)
            {
                var p = Player("rival" + i, 20 + i * 15);
                Wait(p.PublishLayout(LayoutRules.Generate((ulong)(500 + i), p.Me.Tier)));
                others.Add(p);
            }
            var me = Player("me", 40);
            Wait(me.PublishLayout(DefenseLayout.Decode("3,0,64,2;2,-20,40,1;2,20,40,1;1,0,46,1;0,-28,58,1;0,28,58,1")));
            if (withAttacks)
                for (int i = 0; i < 3; i++)
                {
                    var a = others[i];
                    var opp = new Opponent { Uid = "me", Name = me.Me.Name, Trophies = me.Me.Trophies, Version = me.Me.LayoutVersion, Tier = me.Me.Tier };
                    opp.Code = Wait(db.Get("sl_layouts/me")).Str("code");
                    opp.Layout = DefenseLayout.Decode(opp.Code);
                    var t = Wait(a.StartAttack(opp));
                    var b = new OnlineBattle(opp.Layout, opp.Tier, t.AttackerTier, t.Seed);
                    var bot = new AiController(b.Match, Owners.Player, i == 0 ? Difficulty.Hard : Difficulty.Medium, new DetRandom((ulong)i)) { KindMask = b.AttackerKindMask };
                    while (!b.Finished) { bot.Tick(Match.Step); if (b.Tick > 1800 + i * 600) b.Surrender(); else b.Step(); }
                    Wait(a.FinishAttack(t, b.Outcome(), b.Commands));
                }
            // a clan for the rivals, and one for "me" to be in later
            var (clan, _) = Wait(others[0].CreateClan("Ember Watch", open: true));
            Wait(others[1].JoinClan(clan.Id));
            Wait(others[1].SendEmote(0));
            Wait(others[0].SendEmote(5));
            Wait(others[2].CreateClan("Stone Ring", open: true));
            // weekly board
            int week = TournamentWeek.Index(DateTime.UtcNow);
            for (int i = 0; i < 4; i++)
            {
                var t = Wait(others[i].StartRun(week));
                Wait(others[i].FinishRun(t, new BattleOutcome { stars = 3 - i % 3, destruction = 100 - i * 20, ticks = 2000 + i * 300 }, new List<BattleCommand>()));
            }
            db.Now = DateTime.UtcNow.AddMinutes(-2);
            db.Tick = TimeSpan.FromSeconds(1);
            GameFlow.StoreOverride = new As(db, "me");
            flow.ResetOnline();
        }

        [UnitySetUp]
        public IEnumerator Boot()
        {
            for (int i = 0; i < 120 && GameFlow.Instance == null; i++) yield return null;
            flow = GameFlow.Instance;
            Assert.IsNotNull(flow);
            Time.timeScale = 1f;
            Settings.ResetAll();
            flow.ShowMenu();
            yield return Settle(0.3f);
        }

        [TearDown]
        public void After()
        {
            Time.timeScale = 1f;
            GameFlow.StoreOverride = null;
            flow.ResetOnline();
        }

        static IEnumerator Settle(float s = 0.35f)
        {
            float until = Time.realtimeSinceStartup + s;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        static IEnumerator WaitFor(Func<bool> cond, float seconds = 10f)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < until) yield return null;
        }

        static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root) { var f = Find(c, name); if (f != null) return f; }
            return null;
        }

        static void Tap(Component screen, string name)
        {
            var t = Find(screen.transform, name);
            Assert.IsNotNull(t, $"button '{name}' exists on {screen.name}");
            var b = t.GetComponent<Button>();
            Assert.IsNotNull(b, $"'{name}' is a button");
            Assert.IsTrue(b.IsInteractable() && b.gameObject.activeInHierarchy, $"'{name}' can be tapped");
            b.onClick.Invoke();
        }

        /// <summary>Plays the running online battle with a bot on the player's side, at speed, through the real frame loop.</summary>
        IEnumerator PlayOut(float surrenderAfterGameSeconds = 999f, int botSeed = 3)
        {
            var battle = flow.Matches.Lockstep;
            Assert.IsNotNull(battle, "an online battle is running");
            var bot = new AiController(battle.Match, Owners.Player, Difficulty.Hard, new DetRandom((ulong)botSeed)) { KindMask = battle.AttackerKindMask };
            Time.timeScale = 6f;
            float until = Time.realtimeSinceStartup + 60f;
            while (!battle.Finished && Time.realtimeSinceStartup < until)
            {
                bot.Tick(Time.deltaTime); // commands land between frames, like taps
                if (battle.Tick * Match.Step > surrenderAfterGameSeconds && flow.State == FlowState.Playing) { Time.timeScale = 1f; flow.LeaveBattle(); flow.Confirm.Accept(); }
                yield return null;
            }
            Time.timeScale = 1f;
            Assert.IsTrue(battle.Finished);
        }

        // ───────────────────────────── tests ─────────────────────────────

        [UnityTest]
        public IEnumerator Menu_OpensTheOnlineHub()
        {
            Seed(withAttacks: true);
            Tap(flow.Menu, "Online");
            yield return WaitFor(() => flow.OnlineHub.IsShown && flow.Online.Me != null && !flow.OnlineHub.Busy);
            Assert.AreEqual(FlowState.Online, flow.State);
            StringAssert.Contains(flow.Online.Me.Name, Find(flow.OnlineHub.transform, "Name").GetComponent<Text>().text);
            Assert.IsTrue(Find(flow.OnlineHub.transform, "Badge").gameObject.activeSelf, "new defenses are flagged");
            flow.Back();
            yield return Settle();
            Assert.AreEqual(FlowState.Menu, flow.State);
        }

        [UnityTest]
        public IEnumerator LiveAttack_IsReplayedExactlyByTheDefender()
        {
            Seed(withAttacks: false);
            flow.ShowOnline();
            yield return WaitFor(() => !flow.OnlineHub.Busy);
            Tap(flow.OnlineHub, "FindOpponent");
            yield return WaitFor(() => flow.Opponent.Current != null && !flow.Opponent.Busy);
            var opp = flow.Opponent.Current;
            Assert.IsNotNull(opp, flow.Opponent.Status);
            int before = flow.Online.Me.Trophies;
            Tap(flow.Opponent, "Attack");
            yield return WaitFor(() => flow.InOnlineBattle);
            Assert.AreEqual(FlowState.Playing, flow.State);
            Assert.AreEqual(before + Trophies.LossUpFront(before, opp.Trophies), flow.Online.Me.Trophies, "loss paid up front");
            StringAssert.Contains("Destroyed", flow.Hud.OnlineBanner);
            yield return PlayOut();
            yield return WaitFor(() => flow.OnlineResult.IsShown);
            Assert.IsTrue(flow.OnlineResult.IsShown);
            StringAssert.Contains("trophies", flow.OnlineResult.Change);

            // the defender's phone
            var defender = new OnlineService(new As(db, opp.Uid));
            Wait(defender.Connect(opp.Tier));
            var log = Wait(defender.DefenseLog());
            Assert.AreEqual(1, log.Count);
            Assert.IsTrue(log[0].Done);
            Assert.IsTrue(OnlineService.Verify(log[0], out var replayed), "a battle played through frames and input replays to the same result");
            Assert.AreEqual(flow.LastOnline.hash, replayed.hash, "bit for bit");
            Debug.Log($"[OnlinePlayTests] live attack {flow.LastOnline.stars}★ {flow.LastOnline.destruction}% in {flow.LastOnline.ticks} ticks, {CommandLog.Decode(log[0].Commands).Count} commands, replay hash match");
        }

        [UnityTest]
        public IEnumerator GivingUp_CountsTheResultSoFar()
        {
            Seed(withAttacks: false);
            flow.ShowOpponent();
            yield return WaitFor(() => flow.Opponent.Current != null && !flow.Opponent.Busy);
            Tap(flow.Opponent, "Attack");
            yield return WaitFor(() => flow.InOnlineBattle);
            yield return PlayOut(surrenderAfterGameSeconds: 20f);
            yield return WaitFor(() => flow.OnlineResult.IsShown);
            Assert.Less(flow.LastOnline.ticks, OnlineBattle.TickLimit);
            var opp = flow.Opponent.Current;
            var log = Wait(new OnlineService(new As(db, opp.Uid)).DefenseLog());
            Assert.IsTrue(OnlineService.Verify(log[0], out _), "a surrender replays too");
        }

        [UnityTest]
        public IEnumerator DefenseLog_AppliesVerifiedResults_AndPlaysReplays()
        {
            Seed(withAttacks: true);
            int before = Wait(db.Get("sl_players/me")).Int("trophies");
            flow.ShowDefenseLog();
            yield return WaitFor(() => flow.DefenseLogPanel.Records.Count == 3 && !flow.DefenseLogPanel.Busy);
            Assert.AreEqual(3, flow.DefenseLogPanel.Records.Count);
            int expected = 0;
            foreach (var r in flow.DefenseLogPanel.Records) { Assert.IsTrue(r.Applied && r.Verified, "replayed and checked"); expected += r.DefDelta; }
            Assert.AreEqual(before + expected, flow.Online.Me.Trophies);

            var rec = flow.DefenseLogPanel.Records[0];
            flow.WatchReplay(rec);
            yield return WaitFor(() => flow.InOnlineBattle);
            Assert.IsTrue(flow.Matches.IsReplay);
            Assert.IsFalse(flow.Matches.Controls.enabled, "no input while watching");
            StringAssert.Contains("REPLAY", flow.Hud.OnlineBanner);
            flow.Matches.ReplaySpeed = 8f;
            yield return WaitFor(() => flow.OnlineResult.IsShown, 40f);
            Assert.AreEqual("Matches the attacker's result", flow.OnlineResult.Change);
            Assert.AreEqual(rec.Stars, flow.LastOnline.stars);
        }

        [UnityTest]
        public IEnumerator BaseEditor_EditsValidatesAndPublishes()
        {
            Seed(withAttacks: false);
            flow.ShowBaseEditor();
            yield return WaitFor(() => !flow.BaseEditor.Busy && flow.Online.Me != null);
            int v = flow.Online.Me.LayoutVersion;
            int n = flow.BaseEditor.Layout.buildings.Count;
            Tap(flow.BaseEditor, "Add");
            Assert.AreEqual(n + 1, flow.BaseEditor.Layout.buildings.Count);
            Tap(flow.BaseEditor, "TypeNext");
            Tap(flow.BaseEditor, "LevelUp");
            Assert.AreEqual(2, flow.BaseEditor.Layout.buildings[n].level);
            // move it on top of the HQ: invalid, publishing refuses
            flow.BaseEditor.Select(n);
            var hq = flow.BaseEditor.Layout.buildings.Find(b => b.type == BuildingType.Headquarters).Position;
            Find(flow.BaseEditor.transform, "Map").GetComponent<MiniMap>().TapAt(hq + new Vector2(0.9f, 0f));
            Tap(flow.BaseEditor, "Publish");
            yield return WaitFor(() => !flow.BaseEditor.Busy);
            Assert.AreEqual(v, flow.Online.Me.LayoutVersion, "too close: not published");
            StringAssert.Contains("too close", Find(flow.BaseEditor.transform, "Errors").GetComponent<Text>().text);
            Tap(flow.BaseEditor, "Remove");
            Tap(flow.BaseEditor, "Publish");
            yield return WaitFor(() => !flow.BaseEditor.Busy);
            Assert.AreEqual(v + 1, flow.Online.Me.LayoutVersion);
        }

        [UnityTest]
        public IEnumerator Clan_CreateEmoteAndLeave()
        {
            Seed(withAttacks: false);
            flow.ShowClan();
            yield return WaitFor(() => !flow.ClanPanel.Busy);
            Assert.IsNull(flow.ClanPanel.Clan);
            Find(flow.ClanPanel.transform, "ClanName").GetComponent<InputField>().text = "North Gate";
            Tap(flow.ClanPanel, "Create");
            yield return WaitFor(() => flow.ClanPanel.Clan != null && !flow.ClanPanel.Busy);
            Assert.AreEqual("North Gate", flow.ClanPanel.Clan.Name);
            Assert.AreEqual(1, flow.ClanPanel.MemberList.Count);
            Tap(flow.ClanPanel, "Emote2");
            yield return WaitFor(() => !flow.ClanPanel.Busy);
            StringAssert.Contains("Well done", Find(flow.ClanPanel.transform, "Feed").GetComponent<Text>().text);
            Tap(flow.ClanPanel, "Tabs.Top clans");
            yield return WaitFor(() => !flow.ClanPanel.Busy);
            Tap(flow.ClanPanel, "Leave");
            flow.Confirm.Accept();
            yield return WaitFor(() => flow.ClanPanel.Clan == null && !flow.ClanPanel.Busy);
            Assert.AreEqual("", flow.Online.Me.ClanId);
        }

        [UnityTest]
        public IEnumerator Tournament_ThreeAttemptsAndTheBoard()
        {
            Seed(withAttacks: false);
            flow.ShowTournament();
            yield return WaitFor(() => !flow.TournamentPanel.Busy);
            Assert.AreEqual(3, flow.TournamentPanel.AttemptsLeft);
            Tap(flow.TournamentPanel, "PlayRun");
            yield return WaitFor(() => flow.InOnlineBattle);
            Assert.AreEqual(TournamentWeek.Layout(flow.TournamentPanel.Week).buildings.Count + LayoutRules.FirstDefenseIndex, flow.Matches.Match.Buildings.Count);
            yield return PlayOut(surrenderAfterGameSeconds: 30f);
            yield return WaitFor(() => flow.OnlineResult.IsShown);
            StringAssert.Contains("Score", flow.OnlineResult.Change);
            flow.ShowTournament();
            yield return WaitFor(() => !flow.TournamentPanel.Busy);
            Assert.AreEqual(2, flow.TournamentPanel.AttemptsLeft);
            var board = Wait(flow.Online.Board(flow.TournamentPanel.Week));
            Assert.IsTrue(board.Exists(e => e.Uid == "me"));
        }

        [UnityTest]
        public IEnumerator Screens_CaptureForReview()
        {
            Seed(withAttacks: true);
            foreach (var info in Unlocks.All) Unlocks.MarkSeen(info.feature); // no intro cards over the battle shot
            var cam = GameRoot.Instance.MainCamera;
            flow.ShowOnline();
            yield return WaitFor(() => !flow.OnlineHub.Busy && flow.Online.Me != null);
            yield return Settle(0.5f);
            yield return GameLoopTests.CaptureFrame(cam, 540, 1170, "online-1-hub.png", null);

            flow.ShowOpponent();
            yield return WaitFor(() => flow.Opponent.Current != null && !flow.Opponent.Busy);
            yield return Settle(0.5f);
            yield return GameLoopTests.CaptureFrame(cam, 540, 1170, "online-2-find-opponent.png", null);

            Tap(flow.Opponent, "Attack");
            yield return WaitFor(() => flow.InOnlineBattle);
            var battle = flow.Matches.Lockstep;
            var bot = new AiController(battle.Match, Owners.Player, Difficulty.Hard, new DetRandom(8)) { KindMask = battle.AttackerKindMask };
            Time.timeScale = 3f;
            float until = Time.realtimeSinceStartup + 12f;
            while (battle.Tick < 30 * 28 && Time.realtimeSinceStartup < until) { bot.Tick(Time.deltaTime); yield return null; }
            Time.timeScale = 1f;
            yield return GameLoopTests.CaptureFrame(cam, 540, 1170, "online-3-attack.png", null);
            yield return PlayOut(surrenderAfterGameSeconds: 40f);
            yield return WaitFor(() => flow.OnlineResult.IsShown);
            yield return Settle(0.5f);
            yield return GameLoopTests.CaptureFrame(cam, 540, 1170, "online-4-result.png", null);

            flow.ShowDefenseLog();
            yield return WaitFor(() => flow.DefenseLogPanel.Records.Count > 0 && !flow.DefenseLogPanel.Busy);
            yield return Settle(0.5f);
            yield return GameLoopTests.CaptureFrame(cam, 540, 1170, "online-5-defense-log.png", null);

            flow.ShowBaseEditor();
            yield return WaitFor(() => !flow.BaseEditor.Busy);
            flow.BaseEditor.Select(3);
            yield return Settle(0.5f);
            yield return GameLoopTests.CaptureFrame(cam, 540, 1170, "online-6-base-editor.png", null);

            // join the rivals' clan so the clan page has members and emotes
            Wait(flow.Online.JoinClan(Wait(flow.Online.ClanRanking()).Find(c => c.Name == "Ember Watch").Id));
            Wait(flow.Online.SendEmote(1));
            flow.ShowClan();
            yield return WaitFor(() => flow.ClanPanel.Clan != null && !flow.ClanPanel.Busy);
            yield return Settle(0.5f);
            yield return GameLoopTests.CaptureFrame(cam, 540, 1170, "online-7-clan.png", null);

            flow.ShowTournament();
            yield return WaitFor(() => !flow.TournamentPanel.Busy);
            yield return Settle(0.5f);
            yield return GameLoopTests.CaptureFrame(cam, 540, 1170, "online-8-tournament.png", null);

            // a 360 px wide phone (9:19.5) and a 4:3 tablet, same screens
            yield return GameLoopTests.CaptureFrame(cam, 360, 780, "online-9-tournament-360.png", null);
            yield return GameLoopTests.CaptureFrame(cam, 1200, 1600, "online-10-tournament-tablet.png", null);
            flow.ShowOpponent();
            yield return WaitFor(() => flow.Opponent.Current != null && !flow.Opponent.Busy);
            yield return Settle(0.5f);
            yield return GameLoopTests.CaptureFrame(cam, 360, 780, "online-11-find-opponent-360.png", null);
            yield return GameLoopTests.CaptureFrame(cam, 1200, 1600, "online-12-find-opponent-tablet.png", null);
        }
    }
}
