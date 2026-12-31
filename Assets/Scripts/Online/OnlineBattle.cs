using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SiegeLines.AI;
using SiegeLines.Core;
using SiegeLines.Gameplay;
using UnityEngine;

namespace SiegeLines.Online
{
    /// <summary>A player command stamped with the sim step it was applied before.</summary>
    public struct BattleCommand
    {
        public int tick;
        public MatchCommand.Op op;
        public int from, to, count;
        public TroopKind kind;
    }

    /// <summary>
    /// The attacker's commands as a compact string: sends "tick.from.to.count.kind", upgrades
    /// "u tick.id", joined by ';'. Integers only, so it decodes to the same values everywhere.
    /// </summary>
    public static class CommandLog
    {
        public const int MaxCommands = 400;
        public const int MaxLength = 8000; // also capped in the Firestore rules

        public static string Encode(IList<BattleCommand> cmds)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < cmds.Count; i++)
            {
                var c = cmds[i];
                if (i > 0) sb.Append(';');
                if (c.op == MatchCommand.Op.Upgrade) sb.Append('u').Append(I(c.tick)).Append('.').Append(I(c.from));
                else sb.Append(I(c.tick)).Append('.').Append(I(c.from)).Append('.').Append(I(c.to)).Append('.').Append(I(c.count)).Append('.').Append((int)c.kind);
            }
            return sb.ToString();
        }

        static string I(int v) => v.ToString(CultureInfo.InvariantCulture);

        /// <summary>Null when malformed or too long (never throws).</summary>
        public static List<BattleCommand> Decode(string s)
        {
            var list = new List<BattleCommand>();
            if (string.IsNullOrEmpty(s)) return list;
            if (s.Length > MaxLength) return null;
            int lastTick = 0;
            foreach (var part in s.Split(';'))
            {
                bool up = part.StartsWith("u", StringComparison.Ordinal);
                var f = (up ? part.Substring(1) : part).Split('.');
                var c = new BattleCommand();
                if (up)
                {
                    if (f.Length != 2 || !P(f[0], out c.tick) || !P(f[1], out c.from)) return null;
                    c.op = MatchCommand.Op.Upgrade; c.to = c.from;
                }
                else
                {
                    if (f.Length != 5 || !P(f[0], out c.tick) || !P(f[1], out c.from) || !P(f[2], out c.to) || !P(f[3], out c.count) || !P(f[4], out int k)) return null;
                    if (k < 0 || k >= TroopStats.KindCount) return null;
                    c.op = MatchCommand.Op.Send; c.kind = (TroopKind)k;
                }
                if (c.tick < lastTick || c.tick < 0) return null; // in order
                lastTick = c.tick;
                list.Add(c);
                if (list.Count > MaxCommands) return null;
            }
            return list;
        }

        static bool P(string s, out int v) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
    }

    /// <summary>What an attack achieved. Everything a replay re-checks.</summary>
    public struct BattleOutcome
    {
        public int stars;          // 0..3: ≥50% destroyed, HQ taken, everything taken
        public int destruction;    // 0..100, share of the defence's buildings captured
        public bool hqTaken;
        public int ticks;          // sim steps played
        public string hash;        // hex digest of the final state
        public bool valid;         // false when a replayed command could not be applied

        public float Seconds => ticks * Match.Step;

        public bool SameResult(BattleOutcome o) => stars == o.stars && destruction == o.destruction && ticks == o.ticks;
        public bool Identical(BattleOutcome o) => SameResult(o) && hash == o.hash;
    }

    /// <summary>
    /// Lockstep runner for an online attack. The defence is an AI commander on a
    /// <see cref="DetRandom"/> seeded from the battle id, both run on fixed 1/30 s steps, and the
    /// attacker's commands are recorded with the step they happened before. Feed the same layout,
    /// seed and commands to <see cref="Replay"/> and you get the same battle, step for step.
    ///
    /// Sources of non-determinism removed here (the campaign's MatchController has them, harmlessly):
    ///  • AI decisions on frame time: here the AI ticks exactly once per sim step;
    ///  • System.Random: here a portable integer PRNG;
    ///  • fractional sends: here the exact troop count is recorded, not the 25–100% choice;
    ///  • wall-clock limits: the time limit is a step count.
    /// </summary>
    public class OnlineBattle
    {
        public readonly Match Match;
        public readonly AiController Defender;
        public readonly LevelData Level;
        public readonly int AttackerKindMask;
        public int Tick { get; private set; }
        public readonly List<BattleCommand> Commands = new List<BattleCommand>();
        public bool Finished { get; private set; }
        public bool Invalid { get; private set; }

        public static readonly int TickLimit = Mathf.RoundToInt(LayoutRules.TimeLimit / Match.Step);

        readonly int defenseCount;
        readonly int hqIndex;

        public OnlineBattle(DefenseLayout layout, int defenderTier, int attackerTier, ulong seed)
        {
            Level = LayoutRules.ToLevel(layout, defenderTier, (int)(seed & 0x7FFFFFFF));
            Match = new Match(Level);
            AttackerKindMask = Unlocks.KindMask(attackerTier);
            Defender = new AiController(Match, LayoutRules.DefenderOwner, Difficulty.Medium, new DetRandom(seed ^ 0xD3F3A5EUL));
            defenseCount = layout.buildings.Count;
            hqIndex = -1;
            for (int i = 0; i < layout.buildings.Count; i++)
                if (layout.buildings[i].type == BuildingType.Headquarters) { hqIndex = LayoutRules.FirstDefenseIndex + i; break; }
            Match.CommandApplied += Record;
        }

        /// <summary>Seed of the battle between two players over one layout version (the attacker can't pick it).</summary>
        public static ulong SeedFor(string attackId) => DetRandom.Hash("siege-lines/" + attackId);

        void Record(MatchCommand c)
        {
            if (c.Owner != Owners.Player || replaying) return;
            Commands.Add(new BattleCommand { tick = Tick, op = c.Kind, from = c.From, to = c.To, count = c.Count, kind = c.Troops });
        }

        bool replaying;

        /// <summary>Applies an attacker command now (live play goes through the InputController, which calls Match directly).</summary>
        public bool Send(int from, int to, int count, TroopKind kind)
        {
            if (Finished || !Unlocks.HasKind(AttackerKindMask, kind) || Commands.Count >= CommandLog.MaxCommands) return false;
            return Match.SendCount(Owners.Player, from, to, count, out _, kind) == SendResult.Ok;
        }

        /// <summary>Runs one sim step: defence AI, then the match. Returns false once the battle is over.</summary>
        public bool Step()
        {
            if (Finished) return false;
            Defender.Tick(Match.Step);
            Match.Tick(Match.Step);
            Tick++;
            if (Match.Ended || Tick >= TickLimit || Tick >= StopAt || CapturedCount() >= defenseCount) { Finished = true; Match.Locked = true; }
            return !Finished;
        }

        /// <summary>The attacker gives up: the battle ends now with what was taken so far.</summary>
        public void Surrender() { Finished = true; Match.Locked = true; }

        /// <summary>Stops a replay at the tick the attacker's battle ended (it may have been a surrender).</summary>
        public int StopAt = int.MaxValue;

        /// <summary>Runs until the end. Used by replays and tests.</summary>
        public void RunToEnd() { while (Step()) { } }

        int CapturedCount()
        {
            int n = 0;
            for (int i = 0; i < defenseCount; i++)
                if (Match.Buildings[LayoutRules.FirstDefenseIndex + i].Owner == Owners.Player) n++;
            return n;
        }

        public int Destruction => defenseCount == 0 ? 0 : CapturedCount() * 100 / defenseCount;
        public bool HqTaken => hqIndex >= 0 && Match.Buildings[hqIndex].Owner == Owners.Player;

        public BattleOutcome Outcome()
        {
            int d = Destruction;
            int stars = (d >= 50 ? 1 : 0) + (HqTaken ? 1 : 0) + (d >= 100 ? 1 : 0);
            return new BattleOutcome { stars = stars, destruction = d, hqTaken = HqTaken, ticks = Tick, hash = StateHash(), valid = !Invalid };
        }

        /// <summary>FNV-1a over the exact bits of the final state (owners, levels, garrisons, columns).</summary>
        public string StateHash()
        {
            ulong h = 14695981039346656037UL;
            void Mix(int v) { unchecked { for (int i = 0; i < 4; i++) { h ^= (byte)(v >> (8 * i)); h *= 1099511628211UL; } } }
            void MixF(float f) => Mix(BitConverter.SingleToInt32Bits(f));
            Mix(Tick);
            foreach (var b in Match.Buildings) { Mix(b.Owner); Mix(b.Level); MixF(b.Troops); MixF(b.fireCooldown); }
            Mix(Match.Squads.Count);
            foreach (var s in Match.Squads) { Mix(s.Id); Mix(s.Owner); Mix(s.Count); Mix(s.ToId); MixF(s.Travelled); MixF(s.Wound); }
            return h.ToString("x16");
        }

        /// <summary>
        /// Re-runs an attack from its record. Commands are applied before the step they were
        /// recorded at; one that fails (wrong owner, out of range, more troops than the building had,
        /// a troop kind the attacker hasn't unlocked) makes the replay invalid.
        /// </summary>
        public static BattleOutcome Replay(DefenseLayout layout, int defenderTier, int attackerTier, ulong seed, IList<BattleCommand> commands, int stopAt = int.MaxValue)
        {
            var b = new OnlineBattle(layout, defenderTier, attackerTier, seed);
            b.replaying = true;
            b.StopAt = stopAt > 0 ? stopAt : int.MaxValue;
            int i = 0;
            while (!b.Finished)
            {
                while (i < commands.Count && commands[i].tick == b.Tick)
                {
                    if (!b.Apply(commands[i])) { b.Invalid = true; }
                    i++;
                }
                if (i < commands.Count && commands[i].tick < b.Tick) { b.Invalid = true; i++; continue; }
                b.Step();
            }
            if (i < commands.Count) b.Invalid = true; // commands after the end
            return b.Outcome();
        }

        /// <summary>Re-runs an attack for watching: the same as <see cref="Replay"/> but stepped by the caller.</summary>
        public static OnlineBattle ForReplay(DefenseLayout layout, int defenderTier, int attackerTier, ulong seed, int stopAt = int.MaxValue)
        {
            var b = new OnlineBattle(layout, defenderTier, attackerTier, seed) { replaying = true, StopAt = stopAt > 0 ? stopAt : int.MaxValue };
            return b;
        }

        /// <summary>Applies every command due at the current step (replay viewer).</summary>
        public void ApplyDue(IList<BattleCommand> commands, ref int next)
        {
            while (next < commands.Count && commands[next].tick <= Tick)
            {
                if (commands[next].tick < Tick || !Apply(commands[next])) Invalid = true;
                next++;
            }
        }

        bool Apply(BattleCommand c)
        {
            if (c.op == MatchCommand.Op.Upgrade) return Match.Upgrade(Owners.Player, c.from);
            if (!Unlocks.HasKind(AttackerKindMask, c.kind)) return false;
            var from = Match.Get(c.from);
            if (from == null || c.count < 1 || c.count > from.TroopCount) return false;
            return Match.SendCount(Owners.Player, c.from, c.to, c.count, out int sent, c.kind) == SendResult.Ok && sent == c.count;
        }
    }

    /// <summary>Trophies as an Elo rating. Start 1000, K = 32, a star is a third of a win.</summary>
    public static class Trophies
    {
        public const int Start = 1000;
        public const int K = 32;
        /// <summary>Matchmaking looks this far around your trophies first, then wider.</summary>
        public static readonly int[] SearchWindows = { 100, 250, 600 };

        public static double Expected(int mine, int theirs) => 1.0 / (1.0 + Math.Pow(10.0, (theirs - mine) / 400.0));

        /// <summary>Attacker's trophy change for an attack; the defender gets the opposite.</summary>
        public static int Delta(int attacker, int defender, int stars)
        {
            double s = Mathf.Clamp(stars, 0, 3) / 3.0;
            double d = K * (s - Expected(attacker, defender));
            int r = (int)Math.Round(d, MidpointRounding.AwayFromZero);
            return Math.Max(-K, Math.Min(K, r));
        }

        /// <summary>What the attacker pays up front when an attack starts (as if it scored no stars).</summary>
        public static int LossUpFront(int attacker, int defender) => Delta(attacker, defender, 0);

        /// <summary>New rating after a change: never below zero.</summary>
        public static int Apply(int trophies, int delta) => Math.Max(0, trophies + delta);
    }

    /// <summary>
    /// The weekly tournament: one generated enemy base per ISO week (Monday 00:00 UTC to Sunday),
    /// the same for everyone, three attempts, best score counts.
    /// </summary>
    public static class TournamentWeek
    {
        public const int Attempts = 3;
        const long MondayOffsetMs = 345_600_000L;   // 1970-01-05 00:00 UTC was the first Monday
        const long WeekMs = 604_800_000L;

        /// <summary>Weeks since 1970-01-05 (UTC). Also what the Firestore rules compute from request.time.</summary>
        public static int Index(DateTime utc)
        {
            long ms = (long)(utc.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            return (int)Math.Floor((ms - MondayOffsetMs) / (double)WeekMs);
        }

        public static DateTime StartOf(int index) => new DateTime(1970, 1, 5, 0, 0, 0, DateTimeKind.Utc).AddDays(7.0 * index);

        public static string DocId(int index) => "w" + index.ToString(CultureInfo.InvariantCulture);

        /// <summary>ISO 8601 week label, e.g. "2026-W53" (the year is the ISO year of that Monday's Thursday).</summary>
        public static string IsoLabel(int index)
        {
            var thursday = StartOf(index).AddDays(3);
            int week = (thursday.DayOfYear - 1) / 7 + 1;
            return $"{thursday.Year}-W{week:00}";
        }

        public static ulong Seed(int index) => DetRandom.Hash("siege-lines/tournament/" + IsoLabel(index));

        /// <summary>This week's enemy base. Built at the top tier so it may use every structure.</summary>
        public static DefenseLayout Layout(int index) => LayoutRules.Generate(Seed(index), GameConfig.CampaignLevelCount);

        public const int DefenderTier = 60;

        /// <summary>Battle seed: the same map and the same defence AI stream for everyone that week.</summary>
        public static ulong BattleSeed(int index) => Seed(index) ^ 0x5EEDUL;

        /// <summary>
        /// Score of one attempt: stars first (1000 each), then destruction (5 per %), then speed
        /// (0..49, only with a star; less than one building's worth of destruction). 0..3549.
        /// </summary>
        public static int Score(BattleOutcome o)
        {
            int speed = o.stars > 0 ? Mathf.Clamp(Mathf.FloorToInt((OnlineBattle.TickLimit - o.ticks) * 50 / (float)OnlineBattle.TickLimit), 0, 49) : 0;
            return o.stars * 1000 + o.destruction * 5 + speed;
        }
    }
}
