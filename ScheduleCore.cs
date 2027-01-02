using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FM27TrainingScheduler
{
    public enum WeekMatchPattern
    {
        PreSeason = 0,
        InSeasonNoMatch = 1,
        MidweekSingleMatch = 2,
        WeekendSingleMatch = 3,
        DoubleMatch = 4
    }

    public sealed class CustomScheduleEntry
    {
        public int UniqueId { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class MatchedScheduleSet
    {
        public int PreSeasonId { get; set; }
        public string PreSeasonName { get; set; } = "";

        public int NoMatchId { get; set; }
        public string NoMatchName { get; set; } = "";

        public int MidweekId { get; set; }
        public string MidweekName { get; set; } = "";

        public int WeekendId { get; set; }
        public string WeekendName { get; set; } = "";

        public int DoubleMatchId { get; set; }
        public string DoubleMatchName { get; set; } = "";

        public int MatchedCount =>
            (PreSeasonId > 0 ? 1 : 0) +
            (NoMatchId > 0 ? 1 : 0) +
            (MidweekId > 0 ? 1 : 0) +
            (WeekendId > 0 ? 1 : 0) +
            (DoubleMatchId > 0 ? 1 : 0);

        public bool HasAny => MatchedCount > 0;

        public (int Id, string Name) ResolveFor(WeekMatchPattern pattern)
        {
            switch (pattern)
            {
                case WeekMatchPattern.PreSeason:
                    if (PreSeasonId > 0) return (PreSeasonId, PreSeasonName);
                    if (WeekendId > 0) return (WeekendId, WeekendName);
                    if (NoMatchId > 0) return (NoMatchId, NoMatchName);
                    break;
                case WeekMatchPattern.InSeasonNoMatch:
                    if (NoMatchId > 0) return (NoMatchId, NoMatchName);
                    if (WeekendId > 0) return (WeekendId, WeekendName);
                    if (MidweekId > 0) return (MidweekId, MidweekName);
                    break;
                case WeekMatchPattern.MidweekSingleMatch:
                    if (MidweekId > 0) return (MidweekId, MidweekName);
                    if (WeekendId > 0) return (WeekendId, WeekendName);
                    if (DoubleMatchId > 0) return (DoubleMatchId, DoubleMatchName);
                    break;
                case WeekMatchPattern.WeekendSingleMatch:
                    if (WeekendId > 0) return (WeekendId, WeekendName);
                    if (MidweekId > 0) return (MidweekId, MidweekName);
                    if (DoubleMatchId > 0) return (DoubleMatchId, DoubleMatchName);
                    break;
                case WeekMatchPattern.DoubleMatch:
                    if (DoubleMatchId > 0) return (DoubleMatchId, DoubleMatchName);
                    if (MidweekId > 0) return (MidweekId, MidweekName);
                    if (WeekendId > 0) return (WeekendId, WeekendName);
                    break;
            }

            if (WeekendId > 0) return (WeekendId, WeekendName);
            if (MidweekId > 0) return (MidweekId, MidweekName);
            if (DoubleMatchId > 0) return (DoubleMatchId, DoubleMatchName);
            if (NoMatchId > 0) return (NoMatchId, NoMatchName);
            if (PreSeasonId > 0) return (PreSeasonId, PreSeasonName);
            return (0, "");
        }

        public string FormatCompactSummary()
        {
            return $"Matched {MatchedCount}/5: Pre#{PreSeasonId} 0M#{NoMatchId} Wed#{MidweekId} Sat#{WeekendId} 2M#{DoubleMatchId}";
        }
    }

    public sealed class FixtureBrief
    {
        public DateTime Date { get; set; }
        public bool IsFriendly { get; set; }
        public string CompetitionName { get; set; } = "";
    }

    public sealed class WeekCalendarInfo
    {
        public DateTime WeekMonday { get; set; }
        public bool CanEdit { get; set; }
        public int CurrentScheduleId { get; set; }
        public string CurrentScheduleName { get; set; } = "";
        public bool ExplicitPreSeasonHint { get; set; }
    }

    public sealed class PlannedWeekSchedule
    {
        public DateTime WeekMonday { get; set; }
        public WeekMatchPattern Pattern { get; set; }
        public int TargetScheduleId { get; set; }
        public string TargetScheduleName { get; set; } = "";
        public int CurrentScheduleId { get; set; }
        public int MatchCount { get; set; }
        public string MatchDaysSummary { get; set; } = "";
        public bool NeedsApply { get; set; }
    }

    /// <summary>
    /// Pure C# fixture-aware training schedule matcher and planner (zero Unity/FM dependencies).
    /// </summary>
    public static class ScheduleCore
    {
        public static string PatternShortLabel(WeekMatchPattern p)
        {
            switch (p)
            {
                case WeekMatchPattern.PreSeason: return "Pre";
                case WeekMatchPattern.InSeasonNoMatch: return "0M";
                case WeekMatchPattern.MidweekSingleMatch: return "Wed";
                case WeekMatchPattern.WeekendSingleMatch: return "Sat";
                case WeekMatchPattern.DoubleMatch: return "2M";
                default: return "?";
            }
        }

        public static MatchedScheduleSet MatchCustomSchedules(IReadOnlyList<CustomScheduleEntry> entries)
        {
            var result = new MatchedScheduleSet();
            if (entries == null || entries.Count == 0) return result;

            var ordered = entries
                .Where(e => e != null && e.UniqueId > 0 && !string.IsNullOrWhiteSpace(e.Name))
                .OrderByDescending(e => ScoreRecencyPreference(e.Name))
                .ThenByDescending(e => e.UniqueId)
                .ToList();

            foreach (var e in ordered)
            {
                string norm = NormalizeScheduleName(e.Name);

                if (result.PreSeasonId == 0 && IsPreSeasonName(norm))
                {
                    result.PreSeasonId = e.UniqueId;
                    result.PreSeasonName = e.Name.Trim();
                    continue;
                }

                if (result.NoMatchId == 0 && IsNoMatchName(norm))
                {
                    result.NoMatchId = e.UniqueId;
                    result.NoMatchName = e.Name.Trim();
                    continue;
                }

                // Check double-match before single midweek/weekend to avoid substring collision
                if (result.DoubleMatchId == 0 && IsDoubleMatchName(norm))
                {
                    result.DoubleMatchId = e.UniqueId;
                    result.DoubleMatchName = e.Name.Trim();
                    continue;
                }

                if (result.MidweekId == 0 && IsMidweekOnlyName(norm))
                {
                    result.MidweekId = e.UniqueId;
                    result.MidweekName = e.Name.Trim();
                    continue;
                }

                if (result.WeekendId == 0 && IsWeekendOnlyName(norm))
                {
                    result.WeekendId = e.UniqueId;
                    result.WeekendName = e.Name.Trim();
                    continue;
                }
            }

            return result;
        }

        private static int ScoreRecencyPreference(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            int score = 0;
            if (name.Contains("20261211")) score += 30;
            else if (name.Contains("2026")) score += 10;
            return score;
        }

        private static string NormalizeScheduleName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            return raw.Replace("\u200B", "").Trim().ToLowerInvariant();
        }

        private static bool HasMidweekToken(string n) =>
            n.Contains("周三") || n.Contains("星期三") || n.Contains("周中") || n.Contains("wed") || n.Contains("midweek");

        private static bool HasWeekendToken(string n) =>
            n.Contains("周六") || n.Contains("星期六") || n.Contains("周末") || n.Contains("sat") || n.Contains("weekend");

        private static bool IsPreSeasonName(string n) =>
            n.Contains("准备期") || n.Contains("赛季前") || n.Contains("季前") ||
            n.Contains("pre-season") || n.Contains("preseason") || n.Contains("pre season") ||
            n.Contains("友谊赛");

        private static bool IsNoMatchName(string n) =>
            n.Contains("无比赛") || n.Contains("0赛") || n.Contains("零赛") || n.Contains("无赛") ||
            n.Contains("休赛") || n.Contains("间歇") || n.Contains("no match") || n.Contains("nomatch") ||
            n.Contains("0 match") || n.Contains("bye week");

        private static bool IsDoubleMatchName(string n) =>
            (HasMidweekToken(n) && HasWeekendToken(n)) ||
            n.Contains("双赛") || n.Contains("2赛") || n.Contains("两赛") ||
            n.Contains("2 match") || n.Contains("two match") || n.Contains("double");

        private static bool IsMidweekOnlyName(string n) =>
            HasMidweekToken(n) && !HasWeekendToken(n) && !IsPreSeasonName(n);

        private static bool IsWeekendOnlyName(string n) =>
            HasWeekendToken(n) && !HasMidweekToken(n) && !IsPreSeasonName(n);

        public static bool LooksLikeFriendlyCompetition(string competitionOrTitle)
        {
            if (string.IsNullOrWhiteSpace(competitionOrTitle)) return false;
            string low = competitionOrTitle.Replace("\u200B", "").ToLowerInvariant();
            return low.Contains("友谊") || low.Contains("热身") || low.Contains("教学赛") ||
                   low.Contains("friendly") || low.Contains("testimonial") || low.Contains("exhibition");
        }

        public static bool LooksLikePreSeasonLabel(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return false;
            string low = label.Replace("\u200B", "").ToLowerInvariant();
            return low.Contains("季前") || low.Contains("准备期") || low.Contains("赛季前") ||
                   low.Contains("pre-season") || low.Contains("preseason");
        }

        public static DateTime GetMonday(DateTime date)
        {
            int dow = (int)date.DayOfWeek;
            int diff = (dow - 1 + 7) % 7;
            return date.Date.AddDays(-diff);
        }

        public static WeekMatchPattern ClassifyWeek(
            DateTime weekMonday,
            IReadOnlyList<FixtureBrief> weekFixtures,
            int gamesPlayedThisSeason,
            bool explicitPreSeasonHint,
            DateTime? firstCompetitiveMatchDate)
        {
            DateTime mon = weekMonday.Date;
            DateTime sun = mon.AddDays(6);

            var matches = weekFixtures != null
                ? weekFixtures.Where(f => f != null && f.Date.Date >= mon && f.Date.Date <= sun)
                              .OrderBy(f => f.Date.Date)
                              .ToList()
                : new List<FixtureBrief>();

            bool hasOfficialMatch = matches.Any(m => !m.IsFriendly);
            bool hasFriendlyMatch = matches.Any(m => m.IsFriendly);

            if (!hasOfficialMatch)
            {
                if (explicitPreSeasonHint)
                    return WeekMatchPattern.PreSeason;

                if (gamesPlayedThisSeason == 0)
                {
                    if (firstCompetitiveMatchDate.HasValue && sun < firstCompetitiveMatchDate.Value.Date)
                        return WeekMatchPattern.PreSeason;
                    if (hasFriendlyMatch)
                        return WeekMatchPattern.PreSeason;
                }
            }

            if (matches.Count == 0)
                return WeekMatchPattern.InSeasonNoMatch;

            if (matches.Count >= 2)
                return WeekMatchPattern.DoubleMatch;

            DayOfWeek dow = matches[0].Date.DayOfWeek;
            if (dow == DayOfWeek.Monday || dow == DayOfWeek.Tuesday || dow == DayOfWeek.Wednesday || dow == DayOfWeek.Thursday)
                return WeekMatchPattern.MidweekSingleMatch;

            return WeekMatchPattern.WeekendSingleMatch;
        }

        public static List<PlannedWeekSchedule> PlanWeeklySchedules(
            DateTime currentDate,
            int weeksAhead,
            IReadOnlyList<WeekCalendarInfo> calendarWeeks,
            IReadOnlyList<FixtureBrief> allFixtures,
            int gamesPlayedThisSeason,
            MatchedScheduleSet schedules,
            bool forceReapply = false)
        {
            var plan = new List<PlannedWeekSchedule>();
            if (schedules == null || !schedules.HasAny || weeksAhead <= 0) return plan;

            DateTime baseMonday = GetMonday(currentDate);
            var fixtures = allFixtures ?? Array.Empty<FixtureBrief>();

            var dedupFixtures = fixtures
                .Where(f => f != null)
                .GroupBy(f => f.Date.Date)
                .Select(g => g.OrderBy(x => x.IsFriendly ? 1 : 0).First())
                .OrderBy(f => f.Date.Date)
                .ToList();

            DateTime? firstOfficial = dedupFixtures
                .Where(f => !f.IsFriendly && f.Date.Date >= baseMonday)
                .Select(f => (DateTime?)f.Date.Date)
                .FirstOrDefault();

            var calByMonday = new Dictionary<DateTime, WeekCalendarInfo>();
            if (calendarWeeks != null)
            {
                foreach (var cw in calendarWeeks)
                {
                    if (cw == null) continue;
                    calByMonday[GetMonday(cw.WeekMonday)] = cw;
                }
            }

            for (int i = 0; i < weeksAhead; i++)
            {
                DateTime mon = baseMonday.AddDays(7 * i);
                DateTime sun = mon.AddDays(6);

                calByMonday.TryGetValue(mon, out var cw);
                if (cw != null && !cw.CanEdit) continue;

                var wkMatches = dedupFixtures
                    .Where(f => f.Date.Date >= mon && f.Date.Date <= sun)
                    .ToList();

                bool preHint = cw != null && (cw.ExplicitPreSeasonHint || LooksLikePreSeasonLabel(cw.CurrentScheduleName));
                var pattern = ClassifyWeek(mon, wkMatches, gamesPlayedThisSeason, preHint, firstOfficial);
                var resolved = schedules.ResolveFor(pattern);
                if (resolved.Id <= 0) continue;

                int curId = cw != null ? cw.CurrentScheduleId : 0;
                bool needsApply = forceReapply || curId != resolved.Id;

                var daySb = new StringBuilder();
                for (int m = 0; m < wkMatches.Count; m++)
                {
                    if (m > 0) daySb.Append('+');
                    daySb.Append(wkMatches[m].Date.ToString("ddd"));
                    if (wkMatches[m].IsFriendly) daySb.Append("(F)");
                }

                plan.Add(new PlannedWeekSchedule
                {
                    WeekMonday = mon,
                    Pattern = pattern,
                    TargetScheduleId = resolved.Id,
                    TargetScheduleName = resolved.Name,
                    CurrentScheduleId = curId,
                    MatchCount = wkMatches.Count,
                    MatchDaysSummary = wkMatches.Count == 0 ? "None" : daySb.ToString(),
                    NeedsApply = needsApply
                });
            }

            return plan;
        }
    }
}
