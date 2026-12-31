using System;
using System.Collections.Generic;
using SiegeLines.AI;
using SiegeLines.Core;
using UnityEngine;

namespace SiegeLines.Gameplay
{
    /// <summary>
    /// Runs one match at a time: builds the simulation, its view, the player's input, effects and
    /// the AI commanders, and steps them every frame. It knows nothing about screens; the UI's
    /// GameFlow decides what to start, pauses it, and reacts to <see cref="Finished"/>.
    /// </summary>
    public class MatchController : MonoBehaviour
    {
        public Match Match { get; private set; }
        public MatchView View { get; private set; }
        public InputController Controls { get; private set; }
        public EffectsView Effects { get; private set; }
        public CameraShake Shake { get; private set; }
        public MatchStats Stats { get; private set; }
        public IReadOnlyList<AiController> Ais => ais;
        public int MatchesPlayed { get; private set; }

        /// <summary>True while an attract-mode match (AI vs AI behind the menu) is running.</summary>
        public bool IsAttract => Match != null && Match.Level.demo;

        /// <summary>Raised once when a player match ends (not for attract matches).</summary>
        public event Action<Match> Finished;
        /// <summary>Raised after every match is built (attract ones too), so services can hook its events.</summary>
        public event Action<Match> Started;

        public bool Paused
        {
            get => paused;
            set
            {
                paused = value;
                Time.timeScale = value ? 0f : 1f;
                if (Controls != null)
                {
                    if (value) Controls.Cancel();
                    Controls.enabled = !value && !IsAttract;
                }
            }
        }

        readonly List<AiController> ais = new List<AiController>();
        GameObject matchRoot;
        bool paused, finishedRaised;

        public void StartMatch(LevelData level) { Lockstep = null; replay = null; Begin(new Match(level), null); }

        /// <summary>The online battle being played or watched (null for campaign, daily and quick battles).</summary>
        public SiegeLines.Online.OnlineBattle Lockstep { get; private set; }
        IList<SiegeLines.Online.BattleCommand> replay;
        int replayNext;
        float lockstepAccumulator;
        /// <summary>Replays can be watched faster.</summary>
        public float ReplaySpeed = 1f;
        public bool IsReplay => Lockstep != null && replay != null;

        /// <summary>
        /// Plays an online battle in lockstep: the defence AI and the match step together on fixed
        /// 1/30 s ticks, and the player's commands are recorded with their tick (see OnlineBattle).
        /// With <paramref name="commands"/>, it is a replay: input is off and the recorded commands are applied.
        /// </summary>
        public void StartLockstep(SiegeLines.Online.OnlineBattle battle, IList<SiegeLines.Online.BattleCommand> commands = null)
        {
            Begin(battle.Match, null, lockstep: true);
            Lockstep = battle;
            replay = commands;
            replayNext = 0;
            lockstepAccumulator = 0f;
            ReplaySpeed = 1f;
            if (Controls != null) Controls.enabled = commands == null;
        }

        /// <summary>Continues a battle saved when the app was closed.</summary>
        public void ResumeMatch(MatchSnapshot snap) => Begin(Match.Restore(snap), snap);

        void Begin(Match match, MatchSnapshot resumed, bool lockstep = false)
        {
            Teardown();
            var level = match.Level;
            var root = GameRoot.Instance;
            var cam = root != null ? root.MainCamera : Camera.main;

            Match = match;
            matchRoot = new GameObject(level.demo ? "Attract" : "Match");
            matchRoot.transform.SetParent(transform, false);

            View = matchRoot.AddComponent<MatchView>();
            View.Build(Match, cam);
            Controls = matchRoot.AddComponent<InputController>();
            Controls.Init(Match, View, cam);
            Controls.SendFraction = Settings.SendFraction;
            Controls.ShowRange = Settings.ShowRange;
            Controls.enabled = !level.demo;
            if (cam != null)
            {
                Shake = cam.GetComponent<CameraShake>();
                if (Shake == null) Shake = cam.gameObject.AddComponent<CameraShake>();
            }
            Effects = matchRoot.AddComponent<EffectsView>();
            Effects.Init(Match, level.demo ? null : Shake); // no camera shake behind the menu
            Stats = new MatchStats(Match);
            if (resumed != null) Stats.Load(resumed.stats);

            if (!lockstep) foreach (var a in level.ai) ais.Add(new AiController(Match, a.owner, a.difficulty, level.seed + MatchesPlayed));

            if (root != null) root.FrameMap(GameConfig.MapHalfWidth, GameConfig.MapHalfDepth + 0.3f);
            if (Shake != null) Shake.SetRest();
            finishedRaised = false;
            paused = false;
            Time.timeScale = 1f;
            Started?.Invoke(Match);
            if (!level.demo) Debug.Log($"[SiegeLines] Match started: {level.name} ({level.buildings.Count} buildings, {level.ai.Count} AI)");
        }

        /// <summary>Fits the map between the HUD bars again (the HUD grows when the troop-type picker is shown).</summary>
        public void Reframe(float bottomMargin)
        {
            var root = GameRoot.Instance;
            if (root == null) return;
            root.FrameMap(GameConfig.MapHalfWidth, GameConfig.MapHalfDepth + 0.3f, bottomMargin: bottomMargin);
            if (Shake != null) Shake.SetRest();
        }

        /// <summary>AI vs AI on a generated map, shown behind the menu. Restarts itself when it ends.</summary>
        public void StartAttract(int seed)
        {
            var level = LevelGenerator.Skirmish(seed, Difficulty.Medium);
            level.demo = true;
            level.name = "Attract";
            level.ai.Clear();
            level.ai.Add(new AiSpec(Owners.Player, Difficulty.Medium));
            level.ai.Add(new AiSpec(2, Difficulty.Hard));
            StartMatch(level);
        }

        public void Stop() => Teardown();

        void UpdateLockstep(float dt)
        {
            var b = Lockstep;
            if (!b.Finished)
            {
                lockstepAccumulator += dt * (replay != null ? ReplaySpeed : 1f);
                int guard = 0;
                while (lockstepAccumulator >= Match.Step - 1e-5f && !b.Finished && guard++ < 64)
                {
                    if (replay != null) b.ApplyDue(replay, ref replayNext);
                    b.Step();
                    lockstepAccumulator -= Match.Step;
                }
                // the command log has a size cap: stop taking orders when it is full
                if (Controls != null && replay == null && b.Commands.Count >= SiegeLines.Online.CommandLog.MaxCommands) Controls.enabled = false;
            }
            if (b.Finished && !finishedRaised)
            {
                finishedRaised = true;
                if (Controls != null) Controls.enabled = false;
                Debug.Log($"[SiegeLines] Online battle over after {b.Tick} ticks: {b.Destruction}% destroyed.");
                Finished?.Invoke(Match);
            }
        }

        /// <summary>Runs the remaining ticks of a lockstep battle at once (the player gave up, or a test).</summary>
        public void FinishLockstepNow()
        {
            if (Lockstep == null) return;
            if (replay != null) while (!Lockstep.Finished) { Lockstep.ApplyDue(replay, ref replayNext); Lockstep.Step(); }
        }

        void Teardown()
        {
            ais.Clear();
            Lockstep = null; replay = null;
            if (matchRoot != null) Destroy(matchRoot);
            matchRoot = null;
            Match = null; View = null; Controls = null; Effects = null; Stats = null;
            paused = false;
            Time.timeScale = 1f;
        }

        void Update()
        {
            if (Match == null || paused) return;
            if (Match.Ended)
            {
                if (IsAttract) StartAttract(Match.Level.seed + 1);
                return;
            }
            float dt = Mathf.Min(Time.deltaTime, 0.25f);
            if (Lockstep != null) { UpdateLockstep(dt); return; }
            foreach (var ai in ais) ai.Tick(dt);
            Match.Advance(dt);
            // attract matches are background decoration: cap them so the scene keeps changing
            if (IsAttract && Match.Elapsed > 150f) { StartAttract(Match.Level.seed + 1); return; }
            if (Match.Ended && !IsAttract && !finishedRaised)
            {
                finishedRaised = true;
                MatchesPlayed++;
                Debug.Log($"[SiegeLines] Match over after {Match.Elapsed:0}s. {(Match.PlayerWon ? "Victory" : "Defeat")}.");
                Finished?.Invoke(Match);
            }
        }
    }
}
