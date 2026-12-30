using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FM27Assistant.TacticCore;

namespace FM27Assistant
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

            // Final fallback: any matched slot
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
    /// Pure C# decision engine for FM27Assistant Plan B (Smart Training Suite):
    /// 1. Matches imported custom training schedules against the 5 fixture patterns.
    /// 2. Classifies upcoming weeks (Pre-Season, In-Season 0M, Midweek 1M, Weekend 1M, Double 2+M).
    /// 3. Computes empirically optimal 5-tier intensity and individual training focus (FM27 Meta).
    /// 4. Identifies low-familiarity Starting XI starters needing position training alignment.
    /// </summary>
    public static class SmartTrainingCore
    {
        // Verified FM27 Individual Training Focus IDs (from live PossibleIndividualTrainingTypes)
        public const int FocusNone = -1;
        public const int FocusQuickness = 9;        // 速度 (Pace + Acceleration)
        public const int FocusAgilityBalance = 10;  // 灵活和平衡 (Agility + Balance)
        public const int FocusResistance = 11;      // 抗阻 (Strength + Jumping Reach)
        public const int FocusEndurance = 12;       // 耐力 (Stamina + Work Rate)
        public const int FocusGkShotStopping = 29;  // 门将扑救
        public const int FocusGkHandling = 30;      // 门将手控球

        // Verified FM27 5-Tier Team Training Intensity values (Condition 0..4 left to right):
        // 0 = 不做安排 (No Pitch/Gym Work), 1 = 一半强度, 2 = 普通强度, 3 = 双倍强度
        // Per harvestgreen22 empirical testing: Double Intensity boosts allocation weight without increasing injuries.
        public static readonly int[] OptimalIntensityByCondition = { 0, 0, 0, 3, 3 };
        public static readonly string[] IntensityDisplayLabels = { "不做安排", "一半强度", "普通强度", "双倍强度" };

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

        public static string FocusDefaultName(int focusId)
        {
            switch (focusId)
            {
                case FocusQuickness: return "速度";
                case FocusAgilityBalance: return "灵活和平衡";
                case FocusResistance: return "抗阻";
                case FocusEndurance: return "耐力";
                case FocusGkShotStopping: return "门将扑救";
                case FocusGkHandling: return "门将手控球";
                default: return "无";
            }
        }

        /// <summary>
        /// Auto-matches imported FM27 custom training schedules to the 5 fixture patterns.
        /// Explicitly tests DoubleMatch (both midweek + weekend) before MidweekOnly/WeekendOnly.
        /// Prefers higher UniqueId (newest import) when multiple custom schedules match the same pattern.
        /// </summary>
        public static MatchedScheduleSet MatchCustomSchedules(IReadOnlyList<CustomScheduleEntry> entries)
        {
            var result = new MatchedScheduleSet();
            if (entries == null || entries.Count == 0) return result;

            // Sort descending by UniqueId so newest imports (e.g. 20261211) win ties;
            // also prioritize entries containing "2026" or "1211" or explicit Chinese pattern keywords.
            var ordered = entries
                .Where(e => e != null && e.UniqueId > 0 && !string.IsNullOrWhiteSpace(e.Name))
                .OrderByDescending(e => ScoreRecencyPreference(e.Name))
                .ThenByDescending(e => e.UniqueId)
                .ToList();

            foreach (var e in ordered)
            {
                string norm = NormalizeScheduleName(e.Name);

                // 1. Pre-Season
                if (result.PreSeasonId == 0 && IsPreSeasonName(norm))
                {
                    result.PreSeasonId = e.UniqueId;
                    result.PreSeasonName = e.Name.Trim();
                    continue;
                }

                // 2. In-Season No Match
                if (result.NoMatchId == 0 && IsNoMatchName(norm))
                {
                    result.NoMatchId = e.UniqueId;
                    result.NoMatchName = e.Name.Trim();
                    continue;
                }

                // 3. Double Match (MUST check before single midweek/weekend!)
                if (result.DoubleMatchId == 0 && IsDoubleMatchName(norm))
                {
                    result.DoubleMatchId = e.UniqueId;
                    result.DoubleMatchName = e.Name.Trim();
                    continue;
                }

                // 4. Midweek Single Match (Wednesday)
                if (result.MidweekId == 0 && IsMidweekOnlyName(norm))
                {
                    result.MidweekId = e.UniqueId;
                    result.MidweekName = e.Name.Trim();
                    continue;
                }

                // 5. Weekend Single Match (Saturday)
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
            int dow = (int)date.DayOfWeek; // Sun=0, Mon=1..Sat=6
            int diff = (dow - 1 + 7) % 7;
            return date.Date.AddDays(-diff);
        }

        /// <summary>
        /// Classifies a Monday..Sunday week into one of the 5 schedule patterns.
        /// </summary>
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

            // Pre-season check: never override a week that actually contains an official match!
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

            // Exactly 1 match: Mon/Tue/Wed/Thu => Midweek (周三比赛日); Fri/Sat/Sun => Weekend (周六比赛日)
            DayOfWeek dow = matches[0].Date.DayOfWeek;
            if (dow == DayOfWeek.Monday || dow == DayOfWeek.Tuesday || dow == DayOfWeek.Wednesday || dow == DayOfWeek.Thursday)
                return WeekMatchPattern.MidweekSingleMatch;

            return WeekMatchPattern.WeekendSingleMatch;
        }

        /// <summary>
        /// Produces a week-by-week schedule plan for the upcoming editable weeks.
        /// </summary>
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

            // Deduplicate fixtures by calendar date (keep official over friendly if both somehow exist)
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
                // If FM27 explicitly marked this week non-editable (e.g. already elapsed), skip it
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

        /// <summary>
        /// Empirical FM27 Meta Individual Training Focus selector:
        /// - Goalkeepers: Shot Stopping (29), fallback Handling (30).
        /// - Outfielders (any age): Quickness (9) until Pace >= 19 && Acceleration >= 19,
        ///   then Endurance (12, Stamina+WorkRate) / Resistance (11, Jumping+Strength) / Agility &amp; Balance (10).
        /// </summary>
        public static (int FocusId, string Reason) DecideIndividualFocus(
            bool isGoalkeeper,
            int pace,
            int acceleration,
            int stamina,
            int jumpingReach,
            int strength,
            int agility,
            int balance,
            IReadOnlyCollection<int> availableFocusIds = null)
        {
            bool IsAllowed(int id) => availableFocusIds == null || availableFocusIds.Count == 0 || availableFocusIds.Contains(id);

            if (isGoalkeeper)
            {
                if (IsAllowed(FocusGkShotStopping)) return (FocusGkShotStopping, "GK->ShotStopping");
                if (IsAllowed(FocusGkHandling)) return (FocusGkHandling, "GK->Handling");
                return (FocusNone, "GK->None");
            }

            // Priority 1: Pace & Acceleration until BOTH reach 19+ (age-independent per empirical testing)
            if ((pace < 19 || acceleration < 19) && IsAllowed(FocusQuickness))
                return (FocusQuickness, $"Pace={pace}/Acc={acceleration}<19");

            // Priority 2: Stamina (#3 Meta +31.3%) vs Jumping/Strength (#4/#8 Meta)
            bool needEndurance = stamina < 19 && IsAllowed(FocusEndurance);
            bool needResistance = (jumpingReach < 19 || strength < 18) && IsAllowed(FocusResistance);

            if (needEndurance && (!needResistance || stamina <= jumpingReach))
                return (FocusEndurance, $"Sta={stamina}<19");

            if (needResistance)
                return (FocusResistance, $"Jump={jumpingReach}/Str={strength}");

            if (needEndurance)
                return (FocusEndurance, $"Sta={stamina}<19");

            // Priority 3: Agility & Balance (#9 Meta +12.5%)
            if ((balance < 18 || agility < 18) && IsAllowed(FocusAgilityBalance))
                return (FocusAgilityBalance, $"Bal={balance}/Agi={agility}");

            // Priority 4: Maintain top physicals
            if (IsAllowed(FocusQuickness))
                return (FocusQuickness, "Peak->MaintainSpeed");

            return (FocusNone, "NoValidFocus");
        }

        /// <summary>
        /// Converts an FmPositionId (25-slot) to FM27's 13-bit base TrainingPosition PositionMask.
        /// Returns 0 for Goalkeeper or invalid.
        /// </summary>
        public static uint ToTrainingPositionMask(FmPositionId pos)
        {
            switch (pos)
            {
                case FmPositionId.DR: return 4u;
                case FmPositionId.DL: return 8u;
                case FmPositionId.DCR:
                case FmPositionId.DC:
                case FmPositionId.DCL: return 16u;
                case FmPositionId.WBR: return 32u;
                case FmPositionId.WBL: return 64u;
                case FmPositionId.DMR:
                case FmPositionId.DMC:
                case FmPositionId.DML: return 128u;
                case FmPositionId.MR: return 256u;
                case FmPositionId.ML: return 512u;
                case FmPositionId.MCR:
                case FmPositionId.MC:
                case FmPositionId.MCL: return 1024u;
                case FmPositionId.AMR: return 2048u;
                case FmPositionId.AML: return 4096u;
                case FmPositionId.AMCR:
                case FmPositionId.AMC:
                case FmPositionId.AMCL: return 8192u;
                case FmPositionId.STR:
                case FmPositionId.ST:
                case FmPositionId.STL: return 16384u;
                default: return 0u;
            }
        }

        /// <summary>
        /// Per FM27 Position Proficiency Tests 050-057, outfield Starting XI players below 16 IP familiarity
        /// (especially ST/AMC/AML/AMR) should align individual position training to their tactical IP slot.
        /// </summary>
        public static bool ShouldAlignPositionTraining(EvolvedSlot slot)
        {
            if (slot == null || slot.PlayerUid <= 0) return false;
            if (slot.IpPos == FmPositionId.GK) return false;
            if (ToTrainingPositionMask(slot.IpPos) == 0u) return false;
            if (slot.IpRole == FmIpRole.NoRole || slot.IpRole == FmIpRole.Goalkeeper) return false;
            return slot.IpFamiliarity < 16;
        }
    }
}
