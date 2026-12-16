using System;
using SiegeLines.AI;
using SiegeLines.Core;
using UnityEngine;

namespace SiegeLines.Gameplay
{
    /// <summary>
    /// Weekly siege: three maps that change every Monday, harder each stage, played in order.
    /// Clearing a stage for the first time that week pays a coin prize; clearing all three
    /// counts towards the Weekly Champion trophy. Everything is worked out from the date, so
    /// it works offline and every player gets the same maps in the same week.
    /// </summary>
    public static class WeeklyEvent
    {
        public const int Stages = 3;
        public static readonly int[] Prizes = { 60, 90, 150 };
        static readonly string[] Names = { "Outskirts", "The Walls", "The Keep" };

        /// <summary>Monday of the week containing <paramref name="date"/>, as yyyymmdd.</summary>
        public static int WeekKey(DateTime date)
        {
            int dow = ((int)date.DayOfWeek + 6) % 7; // Monday = 0
            return Campaign.DayKey(date.Date.AddDays(-dow));
        }

        public static DateTime WeekEnds(DateTime date) => date.Date.AddDays(7 - ((int)date.DayOfWeek + 6) % 7);

        public static int DaysLeft(DateTime date) => Mathf.Max(1, (int)Math.Ceiling((WeekEnds(date) - date).TotalDays));

        /// <summary>Stage 1..3 of this week's event.</summary>
        public static LevelData Stage(DateTime date, int stage)
        {
            stage = Mathf.Clamp(stage, 1, Stages);
            int week = WeekKey(date);
            int pseudoLevel = 25 + 20 * stage + week % 9;            // 46..84: steeper each stage
            var d = Campaign.Generate(pseudoLevel, week * 10 + stage);
            d.campaign = LevelData.WeeklyCampaign;
            d.eventStage = stage;
            d.theme = (EnvironmentTheme)((week / 7 + stage) % 6);
            d.name = $"Weekly siege · {Names[stage - 1]}";
            d.subtitle = $"Stage {stage} of {Stages} · prize {Prizes[stage - 1]} coins";
            var diff = stage == Stages ? Difficulty.Hard : Difficulty.Medium;
            for (int i = 0; i < d.ai.Count; i++) d.ai[i] = new AiSpec(d.ai[i].owner, diff);
            d.par = Campaign.ComputePar(d);
            return d;
        }
    }
}
