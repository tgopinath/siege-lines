using System;
using System.IO;
using NUnit.Framework;
using SiegeLines.Core;
using SiegeLines.Gameplay;

namespace SiegeLines.Tests
{
    public class WeeklyEventTests
    {
        string dir;

        [SetUp]
        public void Setup()
        {
            dir = Path.Combine(Path.GetTempPath(), "siegelines-weekly-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            SaveSystem.UseDirectory(dir);
            GameEvents.ResetAll();
        }

        [TearDown]
        public void Teardown()
        {
            SaveSystem.UseDirectory(null);
            try { Directory.Delete(dir, true); } catch { }
            GameEvents.ResetAll();
        }

        [Test]
        public void WeekKey_IsTheMonday()
        {
            Assert.AreEqual(20261214, WeeklyEvent.WeekKey(new DateTime(2026, 12, 14)));  // Monday
            Assert.AreEqual(20261214, WeeklyEvent.WeekKey(new DateTime(2026, 12, 20)));  // Sunday
            Assert.AreEqual(20261221, WeeklyEvent.WeekKey(new DateTime(2026, 12, 21)));
            Assert.AreEqual(1, WeeklyEvent.DaysLeft(new DateTime(2026, 12, 20, 18, 0, 0)));
        }

        [Test]
        public void Stages_AreStableWithinAWeek_AndDifferentAcrossWeeks()
        {
            var a = WeeklyEvent.Stage(new DateTime(2026, 12, 15), 2);
            var b = WeeklyEvent.Stage(new DateTime(2026, 12, 19), 2);
            var c = WeeklyEvent.Stage(new DateTime(2026, 12, 22), 2);
            Assert.IsTrue(a.IsWeekly);
            Assert.IsFalse(a.IsDaily);
            Assert.IsFalse(a.IsCampaign);
            Assert.AreEqual(2, a.eventStage);
            Assert.AreEqual(a.seed, b.seed);
            Assert.AreEqual(a.buildings.Count, b.buildings.Count);
            Assert.AreNotEqual(a.seed, c.seed);
            Assert.Greater(a.par, 0f);
        }

        [Test]
        public void Progress_GoesInOrder_PaysOnce_AndResetsNextWeek()
        {
            int wk = WeeklyEvent.WeekKey(new DateTime(2026, 12, 16));
            Assert.AreEqual(0, Progress.WeeklyStage(wk));
            Assert.IsFalse(Progress.RecordWeekly(wk, 2), "stage 2 before stage 1 doesn't count");
            Assert.IsTrue(Progress.RecordWeekly(wk, 1));
            Assert.IsFalse(Progress.RecordWeekly(wk, 1), "a replay pays nothing");
            Assert.IsTrue(Progress.RecordWeekly(wk, 2));
            Assert.IsTrue(Progress.RecordWeekly(wk, 3));
            Assert.AreEqual(3, Progress.WeeklyStage(wk));
            Assert.AreEqual(1, Progress.Lifetime.weeklyClears);
            int next = WeeklyEvent.WeekKey(new DateTime(2026, 12, 23));
            Assert.AreEqual(0, Progress.WeeklyStage(next));
            Assert.IsTrue(Progress.RecordWeekly(next, 1));
        }
    }
}
