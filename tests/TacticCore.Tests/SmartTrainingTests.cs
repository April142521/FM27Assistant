using System;
using System.Collections.Generic;
using FM27Assistant.TacticCore;
using Xunit;

namespace FM27Assistant.Tests
{
    public class SmartTrainingTests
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
            // Place DoubleMatch BEFORE single Wed/Sat to ensure order independence
            var list = new List<CustomScheduleEntry>
            {
                new CustomScheduleEntry { UniqueId = 10, Name = "周三,周六比赛日20261211" },
                new CustomScheduleEntry { UniqueId = 8, Name = "周三比赛日20261211" },
                new CustomScheduleEntry { UniqueId = 9, Name = "周六比赛日20261211" },
                new CustomScheduleEntry { UniqueId = 7, Name = "赛季中,无比赛20261211" },
                new CustomScheduleEntry { UniqueId = 6, Name = "赛季前准备期(周六安排1次友谊赛)20261211" },
                new CustomScheduleEntry { UniqueId = 3, Name = "周三比赛日旧版" } // older import must lose to 20261211
            };

            var matched = SmartTrainingCore.MatchCustomSchedules(list);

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

            var matched = SmartTrainingCore.MatchCustomSchedules(partial);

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
            var schedules = SmartTrainingCore.MatchCustomSchedules(Build20261211Pack());

            // Real York City fixtures captured from live FM27 FixtureList (Jan-Feb 2028)
            var fixtures = new List<FixtureBrief>
            {
                new FixtureBrief { Date = new DateTime(2027, 12, 29), IsFriendly = false }, // Wed
                new FixtureBrief { Date = new DateTime(2028, 1, 1), IsFriendly = false },   // Sat
                // Week of 2028-01-03: 0 matches!
                new FixtureBrief { Date = new DateTime(2028, 1, 11), IsFriendly = false },  // Tue
                new FixtureBrief { Date = new DateTime(2028, 1, 14), IsFriendly = false },  // Fri
                new FixtureBrief { Date = new DateTime(2028, 1, 18), IsFriendly = false },  // Tue
                new FixtureBrief { Date = new DateTime(2028, 1, 22), IsFriendly = false },  // Sat
                new FixtureBrief { Date = new DateTime(2028, 1, 26), IsFriendly = false },  // Wed
                new FixtureBrief { Date = new DateTime(2028, 1, 29), IsFriendly = false },  // Sat
                new FixtureBrief { Date = new DateTime(2028, 2, 5), IsFriendly = false },   // Sat
                new FixtureBrief { Date = new DateTime(2028, 2, 12), IsFriendly = false },  // Sat
                new FixtureBrief { Date = new DateTime(2028, 2, 16), IsFriendly = false }   // Wed only
            };

            var calWeeks = new List<WeekCalendarInfo>
            {
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 1, 3), CanEdit = true, CurrentScheduleId = 1 },
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 1, 10), CanEdit = false, CurrentScheduleId = 1 }, // non-editable
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 1, 17), CanEdit = true, CurrentScheduleId = 10 }, // already matched!
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 1, 24), CanEdit = true, CurrentScheduleId = 3 },
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 1, 31), CanEdit = true, CurrentScheduleId = 4 },
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 2, 7), CanEdit = true, CurrentScheduleId = 5 },
                new WeekCalendarInfo { WeekMonday = new DateTime(2028, 2, 14), CanEdit = true, CurrentScheduleId = 1 }
            };

            var plan = SmartTrainingCore.PlanWeeklySchedules(
                new DateTime(2028, 1, 4), 7, calWeeks, fixtures, gamesPlayedThisSeason: 24, schedules, forceReapply: false);

            // 2028-01-10 skipped because CanEdit=false => 6 planned weeks
            Assert.Equal(6, plan.Count);

            Assert.Equal(WeekMatchPattern.InSeasonNoMatch, plan[0].Pattern); // 2028-01-03 (0M)
            Assert.Equal(7, plan[0].TargetScheduleId);
            Assert.True(plan[0].NeedsApply);

            Assert.Equal(WeekMatchPattern.DoubleMatch, plan[1].Pattern);     // 2028-01-17 (Tue+Sat)
            Assert.Equal(10, plan[1].TargetScheduleId);
            Assert.False(plan[1].NeedsApply);                                // Already #10 -> skip redundant write!

            Assert.Equal(WeekMatchPattern.DoubleMatch, plan[2].Pattern);     // 2028-01-24 (Wed+Sat)
            Assert.Equal(10, plan[2].TargetScheduleId);
            Assert.True(plan[2].NeedsApply);

            Assert.Equal(WeekMatchPattern.WeekendSingleMatch, plan[3].Pattern); // 2028-01-31 (Sat)
            Assert.Equal(9, plan[3].TargetScheduleId);

            Assert.Equal(WeekMatchPattern.WeekendSingleMatch, plan[4].Pattern); // 2028-02-07 (Sat)
            Assert.Equal(9, plan[4].TargetScheduleId);

            Assert.Equal(WeekMatchPattern.MidweekSingleMatch, plan[5].Pattern); // 2028-02-14 (Wed)
            Assert.Equal(8, plan[5].TargetScheduleId);
        }

        [Fact]
        public void ClassifyWeek_PreSeasonBeforeFirstOfficialMatchUsesPreSeasonSchedule()
        {
            var schedules = SmartTrainingCore.MatchCustomSchedules(Build20261211Pack());
            var fixtures = new List<FixtureBrief>
            {
                new FixtureBrief { Date = new DateTime(2028, 7, 15), IsFriendly = true, CompetitionName = "俱乐部友谊赛" },
                new FixtureBrief { Date = new DateTime(2028, 7, 22), IsFriendly = true, CompetitionName = "Friendly" },
                new FixtureBrief { Date = new DateTime(2028, 8, 5), IsFriendly = false, CompetitionName = "英甲" }
            };

            var plan = SmartTrainingCore.PlanWeeklySchedules(
                new DateTime(2028, 7, 10), 4, null, fixtures, gamesPlayedThisSeason: 0, schedules);

            Assert.Equal(4, plan.Count);
            Assert.Equal(WeekMatchPattern.PreSeason, plan[0].Pattern); // Jul 10 (Sat friendly)
            Assert.Equal(6, plan[0].TargetScheduleId);
            Assert.Equal(WeekMatchPattern.PreSeason, plan[1].Pattern); // Jul 17 (Sat friendly)
            Assert.Equal(WeekMatchPattern.PreSeason, plan[2].Pattern); // Jul 24 (0 matches, still pre-season before Aug 5!)
            Assert.Equal(WeekMatchPattern.WeekendSingleMatch, plan[3].Pattern); // Jul 31 -> Aug 5 official league match!
            Assert.Equal(9, plan[3].TargetScheduleId);
        }

        [Fact]
        public void DecideIndividualFocus_FollowsEmpiricalFm27MetaPriority()
        {
            // GK always gets Shot Stopping (29)
            var gk = SmartTrainingCore.DecideIndividualFocus(true, 10, 10, 10, 14, 12, 14, 13);
            Assert.Equal(SmartTrainingCore.FocusGkShotStopping, gk.FocusId);

            // Outfield with either Pace < 19 or Accel < 19 gets Quickness (9)
            var fast1 = SmartTrainingCore.DecideIndividualFocus(false, 18, 20, 12, 10, 10, 12, 12);
            Assert.Equal(SmartTrainingCore.FocusQuickness, fast1.FocusId);
            var fast2 = SmartTrainingCore.DecideIndividualFocus(false, 20, 17, 12, 10, 10, 12, 12);
            Assert.Equal(SmartTrainingCore.FocusQuickness, fast2.FocusId);

            // Outfield with Pace=19, Accel=19, Stamina=14, Jump=17 => Endurance (12)
            var staGap = SmartTrainingCore.DecideIndividualFocus(false, 19, 19, 14, 17, 15, 16, 16);
            Assert.Equal(SmartTrainingCore.FocusEndurance, staGap.FocusId);

            // Outfield with Pace=19, Accel=19, Stamina=19, Jump=13 => Resistance (11)
            var jumpGap = SmartTrainingCore.DecideIndividualFocus(false, 19, 19, 19, 13, 14, 16, 16);
            Assert.Equal(SmartTrainingCore.FocusResistance, jumpGap.FocusId);

            // Outfield with Pace/Acc/Sta/Jump/Str maxed, Balance=15 => Agility & Balance (10)
            var balGap = SmartTrainingCore.DecideIndividualFocus(false, 20, 20, 19, 19, 18, 17, 15);
            Assert.Equal(SmartTrainingCore.FocusAgilityBalance, balGap.FocusId);

            // Respects availableFocusIds whitelist
            var restricted = SmartTrainingCore.DecideIndividualFocus(true, 10, 10, 10, 10, 10, 10, 10, new[] { 30, 31 });
            Assert.Equal(SmartTrainingCore.FocusGkHandling, restricted.FocusId);
        }

        [Fact]
        public void ShouldAlignPositionTraining_TargetsOnlyLowFamiliarityOutfieldStarters()
        {
            var gk = new EvolvedSlot { PlayerUid = 1, IpPos = FmPositionId.GK, IpRole = FmIpRole.Goalkeeper, IpFamiliarity = 10 };
            var naturalSt = new EvolvedSlot { PlayerUid = 2, IpPos = FmPositionId.ST, IpRole = FmIpRole.Poacher, IpFamiliarity = 18 };
            var makeshiftSt = new EvolvedSlot { PlayerUid = 3, IpPos = FmPositionId.ST, IpRole = FmIpRole.ChannelForward, IpFamiliarity = 12 };

            Assert.False(SmartTrainingCore.ShouldAlignPositionTraining(gk));
            Assert.False(SmartTrainingCore.ShouldAlignPositionTraining(naturalSt));
            Assert.True(SmartTrainingCore.ShouldAlignPositionTraining(makeshiftSt));
            Assert.Equal(16384u, SmartTrainingCore.ToTrainingPositionMask(FmPositionId.ST));
        }
    }
}
