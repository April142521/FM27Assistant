using System;
using System.Collections.Generic;
using Xunit;

namespace FM27TrainingScheduler.Tests
{
    public class ScheduleCoreTests
    {
        private static List<CustomScheduleEntry> Build20261211Pack() => new List<CustomScheduleEntry>
        {
            new CustomScheduleEntry { UniqueId = 1, Name = "[Zergos] v5 - Realistic #1" },
            new CustomScheduleEntry { UniqueId = 2, Name = "[Zergos] v5 - Realistic #2" },
            new CustomScheduleEntry { UniqueId = 6, Name = "赛季前准备期(周六安排1次友谊赛)20261211" },
            new CustomScheduleEntry { UniqueId = 7, Name = "赛季中,无比赛20261211" },
            new CustomScheduleEntry { UniqueId = 8, Name = "周三比赛日20261211" },
            new CustomScheduleEntry { UniqueId = 9, Name = "周六比赛日20261211" },
            new CustomScheduleEntry { UniqueId = 10, Name = "周三,周六比赛日20261211" }
        };

        [Fact]
        public void MatchCustomSchedules_MatchesAllFive20261211WithoutDoubleCollision()
        {
            var list = new List<CustomScheduleEntry>
            {
                new CustomScheduleEntry { UniqueId = 10, Name = "周三,周六比赛日20261211" },
                new CustomScheduleEntry { UniqueId = 8, Name = "周三比赛日20261211" },
                new CustomScheduleEntry { UniqueId = 9, Name = "周六比赛日20261211" },
                new CustomScheduleEntry { UniqueId = 7, Name = "赛季中,无比赛20261211" },
                new CustomScheduleEntry { UniqueId = 6, Name = "赛季前准备期(周六安排1次友谊赛)20261211" },
                new CustomScheduleEntry { UniqueId = 3, Name = "周三比赛日旧版" }
            };

            var matched = ScheduleCore.MatchCustomSchedules(list);

            Assert.Equal(5, matched.MatchedCount);
            Assert.Equal(6, matched.PreSeasonId);
            Assert.Equal(7, matched.NoMatchId);
            Assert.Equal(8, matched.MidweekId);
            Assert.Equal(9, matched.WeekendId);
            Assert.Equal(10, matched.DoubleMatchId);
        }

        [Fact]
        public void MatchCustomSchedules_FallbackWorksWhenSomeMissing()
        {
            var partial = new List<CustomScheduleEntry>
            {
                new CustomScheduleEntry { UniqueId = 9, Name = "周六比赛日20261211" },
                new CustomScheduleEntry { UniqueId = 10, Name = "周三,周六比赛日20261211" }
            };

            var matched = ScheduleCore.MatchCustomSchedules(partial);

            Assert.Equal(2, matched.MatchedCount);
            Assert.Equal(9, matched.ResolveFor(WeekMatchPattern.PreSeason).Id);
            Assert.Equal(9, matched.ResolveFor(WeekMatchPattern.InSeasonNoMatch).Id);
            Assert.Equal(9, matched.ResolveFor(WeekMatchPattern.MidweekSingleMatch).Id);
            Assert.Equal(9, matched.ResolveFor(WeekMatchPattern.WeekendSingleMatch).Id);
            Assert.Equal(10, matched.ResolveFor(WeekMatchPattern.DoubleMatch).Id);
        }

        [Fact]
        public void PlanWeeklySchedules_MatchesRealYorkCityJanFeb2028Schedule()
        {
            var schedules = ScheduleCore.MatchCustomSchedules(Build20261211Pack());

            var fixtures = new List<FixtureBrief>
            {
                new FixtureBrief { Date = new DateTime(2027, 12, 29), IsFriendly = false },
                new FixtureBrief { Date = new DateTime(2028, 1, 1), IsFriendly = false },
                new FixtureBrief { Date = new DateTime(2028, 1, 11), IsFriendly = false },
                new FixtureBrief { Date = new DateTime(2028, 1, 14), IsFriendly = false },
                new FixtureBrief { Date = new DateTime(2028, 1, 18), IsFriendly = false },
                new FixtureBrief { Date = new DateTime(2028, 1, 22), IsFriendly = false },
                new FixtureBrief { Date = new DateTime(2028, 1, 26), IsFriendly = false },
                new FixtureBrief { Date = new DateTime(2028, 1, 29), IsFriendly = false },
                new FixtureBrief { Date = new DateTime(2028, 2, 5), IsFriendly = false },
                new FixtureBrief { Date = new DateTime(2028, 2, 12), IsFriendly = false },
                new FixtureBrief { Date = new DateTime(2028, 2, 16), IsFriendly = false }
            };

            var calWeeks = new List<WeekCalendarInfo>
            {
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 1, 3), CanEdit = true, CurrentScheduleId = 1 },
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 1, 10), CanEdit = false, CurrentScheduleId = 1 },
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 1, 17), CanEdit = true, CurrentScheduleId = 10 },
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 1, 24), CanEdit = true, CurrentScheduleId = 3 },
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 1, 31), CanEdit = true, CurrentScheduleId = 4 },
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 2, 7), CanEdit = true, CurrentScheduleId = 5 },
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 2, 14), CanEdit = true, CurrentScheduleId = 1 }
            };

            var plan = ScheduleCore.PlanWeeklySchedules(
                new DateTime(2028, 1, 4), 7, calWeeks, fixtures, gamesPlayedThisSeason: 24, schedules, forceReapply: false);

            Assert.Equal(6, plan.Count);

            Assert.Equal(WeekMatchPattern.InSeasonNoMatch, plan[0].Pattern);
            Assert.Equal(7, plan[0].TargetScheduleId);
            Assert.True(plan[0].NeedsApply);

            Assert.Equal(WeekMatchPattern.DoubleMatch, plan[1].Pattern);
            Assert.Equal(10, plan[1].TargetScheduleId);
            Assert.False(plan[1].NeedsApply);

            Assert.Equal(WeekMatchPattern.DoubleMatch, plan[2].Pattern);
            Assert.Equal(10, plan[2].TargetScheduleId);
            Assert.True(plan[2].NeedsApply);

            Assert.Equal(WeekMatchPattern.WeekendSingleMatch, plan[3].Pattern);
            Assert.Equal(9, plan[3].TargetScheduleId);

            Assert.Equal(WeekMatchPattern.WeekendSingleMatch, plan[4].Pattern);
            Assert.Equal(9, plan[4].TargetScheduleId);

            Assert.Equal(WeekMatchPattern.MidweekSingleMatch, plan[5].Pattern);
            Assert.Equal(8, plan[5].TargetScheduleId);
        }

        [Fact]
        public void ClassifyWeek_PreSeasonBeforeFirstOfficialMatchUsesPreSeasonSchedule()
        {
            var schedules = ScheduleCore.MatchCustomSchedules(Build20261211Pack());
            var fixtures = new List<FixtureBrief>
            {
                new FixtureBrief { Date = new DateTime(2028, 7, 15), IsFriendly = true, CompetitionName = "俱乐部友谊赛" },
                new FixtureBrief { Date = new DateTime(2028, 7, 22), IsFriendly = true, CompetitionName = "Friendly" },
                new FixtureBrief { Date = new DateTime(2028, 8, 5), IsFriendly = false, CompetitionName = "英甲" }
            };

            var plan = ScheduleCore.PlanWeeklySchedules(
                new DateTime(2028, 7, 10), 4, null, fixtures, gamesPlayedThisSeason: 0, schedules);

            Assert.Equal(4, plan.Count);
            Assert.Equal(WeekMatchPattern.PreSeason, plan[0].Pattern);
            Assert.Equal(6, plan[0].TargetScheduleId);
            Assert.Equal(WeekMatchPattern.PreSeason, plan[1].Pattern);
            Assert.Equal(6, plan[1].TargetScheduleId);
            Assert.Equal(WeekMatchPattern.PreSeason, plan[2].Pattern);
            Assert.Equal(6, plan[2].TargetScheduleId);
            Assert.Equal(WeekMatchPattern.WeekendSingleMatch, plan[3].Pattern);
            Assert.Equal(9, plan[3].TargetScheduleId);
        }

        [Fact]
        public void PlanWeeklySchedules_DeduplicatesSameDayKeepingOfficialOverFriendly()
        {
            var schedules = ScheduleCore.MatchCustomSchedules(Build20261211Pack());
            var fixtures = new List<FixtureBrief>
            {
                new FixtureBrief { Date = new DateTime(2028, 8, 5), IsFriendly = true, CompetitionName = "Friendly" },
                new FixtureBrief { Date = new DateTime(2028, 8, 5), IsFriendly = false, CompetitionName = "League" }
            };

            var plan = ScheduleCore.PlanWeeklySchedules(
                new DateTime(2028, 7, 31), 1, null, fixtures, gamesPlayedThisSeason: 0, schedules);

            Assert.Single(plan);
            Assert.Equal(1, plan[0].MatchCount);
            Assert.Equal(WeekMatchPattern.WeekendSingleMatch, plan[0].Pattern);
            Assert.Equal(9, plan[0].TargetScheduleId);
            Assert.DoesNotContain("(F)", plan[0].MatchDaysSummary);
        }
    }
}
