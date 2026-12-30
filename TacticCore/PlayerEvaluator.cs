using System;
using System.Collections.Generic;
using System.Linq;

namespace FM27Assistant.TacticCore
{
    public sealed class EvaluatedPlayer
    {
        public SquadPlayer Source { get; set; }
        public bool IsGoalkeeper { get; set; }
        public double BestScore { get; set; }
        public FmPositionId BestPosition { get; set; }
        public int IntrinsicRank { get; set; } // 1-based within GKs or Outfielders
        public double[] BestIpByPos { get; set; } = new double[25];
        public double[] BestOopByPos { get; set; } = new double[25];
        public FmIpRole[] BestIpRoleByPos { get; set; } = new FmIpRole[25];
        public FmOopRole[] BestOopRoleByPos { get; set; } = new FmOopRole[25];
    }

    public sealed class EligiblePool
    {
        public List<EvaluatedPlayer> Goalkeepers { get; set; } = new List<EvaluatedPlayer>();
        public List<EvaluatedPlayer> Outfielders { get; set; } = new List<EvaluatedPlayer>();
        public List<SquadPlayer> Excluded { get; set; } = new List<SquadPlayer>();
        public bool UsedFallback { get; set; }
    }

    public static class PlayerEvaluator
    {
        public static bool IsNaturalGoalkeeper(SquadPlayer player)
        {
            if (player == null) return false;
            int gkFam = player.GetFamiliarity(FmPositionId.GK);
            if (gkFam >= 15) return true;
            int maxOut = 0;
            for (int i = 2; i <= 24; i++)
            {
                int f = player.GetFamiliarity((FmPositionId)i);
                if (f > maxOut) maxOut = f;
            }
            return gkFam > 0 && gkFam >= maxOut;
        }

        public static double GetPosFactor(int familiarity, bool playerIsGk, FmPositionId pos)
        {
            if (pos == FmPositionId.None) return 0.0;
            if (playerIsGk && pos != FmPositionId.GK) return 0.0;
            if (!playerIsGk && pos == FmPositionId.GK) return 0.0;

            if (familiarity >= 18) return 1.00;
            if (familiarity >= 15) return 0.95;
            if (familiarity >= 12) return 0.87;
            if (familiarity >= 9) return 0.74;
            if (familiarity >= 5) return 0.58;
            return 0.35; // Makeshift (0..4)
        }

        public static bool IsCriticalAttackPos(FmPositionId pos)
        {
            return pos == FmPositionId.STL || pos == FmPositionId.ST || pos == FmPositionId.STR ||
                   pos == FmPositionId.AMCL || pos == FmPositionId.AMC || pos == FmPositionId.AMCR;
        }

        private static bool IsWideAttackPos(FmPositionId pos)
        {
            return pos == FmPositionId.AML || pos == FmPositionId.AMR;
        }

        private static bool IsDefenderPos(FmPositionId pos)
        {
            return pos == FmPositionId.DR || pos == FmPositionId.DCR || pos == FmPositionId.DC ||
                   pos == FmPositionId.DCL || pos == FmPositionId.DL ||
                   pos == FmPositionId.WBR || pos == FmPositionId.WBL;
        }

        /// <summary>
        /// Empirical FM27 In-Possession position familiarity factor (calibrated to Tests 050-057):
        /// ST/AMC IP are critical (-5..-11pp at fam 1; floor >=16), AML/AMR IP are important (-3.8..-5.8pp),
        /// while MC/DM (floor 12) and defenders (CB/FB/WB) incur minimal single-player loss (-0.1..-2.5pp).
        /// </summary>
        public static double GetIpPosFactor(int familiarity, bool playerIsGk, FmPositionId pos, bool useMetaEngine)
        {
            if (!useMetaEngine || playerIsGk || pos == FmPositionId.GK || pos == FmPositionId.None)
                return GetPosFactor(familiarity, playerIsGk, pos);

            if (IsCriticalAttackPos(pos))
            {
                if (familiarity >= 16) return 1.00;
                if (familiarity >= 14) return 0.94;
                if (familiarity >= 12) return 0.88;
                if (familiarity >= 9) return 0.76;
                if (familiarity >= 5) return 0.62;
                return 0.48;
            }
            if (IsWideAttackPos(pos))
            {
                if (familiarity >= 15) return 1.00;
                if (familiarity >= 12) return 0.95;
                if (familiarity >= 9) return 0.88;
                if (familiarity >= 5) return 0.80;
                return 0.72;
            }
            if (IsDefenderPos(pos))
            {
                if (familiarity >= 12) return 1.00;
                if (familiarity >= 9) return 0.96;
                if (familiarity >= 5) return 0.92;
                return 0.88;
            }
            // Central / Defensive Midfield & Wide Midfield (practical floor = 12)
            if (familiarity >= 12) return 1.00;
            if (familiarity >= 9) return 0.95;
            if (familiarity >= 5) return 0.89;
            return 0.84;
        }

        /// <summary>
        /// Empirical FM27 Out-of-Possession position familiarity factor (calibrated to Tests 050-057):
        /// Forward/winger OOP familiarity has negligible impact (-0.6..+2.6pp); deep mid/defender OOP is mild.
        /// </summary>
        public static double GetOopPosFactor(int familiarity, bool playerIsGk, FmPositionId pos, bool useMetaEngine)
        {
            if (!useMetaEngine || playerIsGk || pos == FmPositionId.GK || pos == FmPositionId.None)
                return GetPosFactor(familiarity, playerIsGk, pos);

            if (IsCriticalAttackPos(pos) || IsWideAttackPos(pos) || pos == FmPositionId.ML || pos == FmPositionId.MR)
            {
                return familiarity >= 9 ? 1.00 : 0.97;
            }
            if (familiarity >= 12) return 1.00;
            if (familiarity >= 8) return 0.96;
            if (familiarity >= 4) return 0.92;
            return 0.88;
        }

        public static double GetFootMod(PlayerAttributes a, FmPositionId pos, IpRoleMeta meta)
        {
            if (a == null || meta == null) return 1.0;
            int left = a.LeftFoot;
            int right = a.RightFoot;
            double mod = 1.0;

            if (left >= 15 && right >= 15)
                mod += 0.015;

            var coord = FormationCatalog.GetCoord(pos);
            bool isLeftSide = coord.Col <= 1 && pos != FmPositionId.GK;
            bool isRightSide = coord.Col >= 3 && pos != FmPositionId.GK;
            if (!isLeftSide && !isRightSide) return mod;

            int sameFoot = isLeftSide ? left : right;
            int oppFoot = isLeftSide ? right : left;

            if (meta.PrefersInvertedFoot)
            {
                if (oppFoot >= 15) mod += 0.025;
                else if (oppFoot < 11) mod -= 0.020;
            }
            else if (meta.PrefersSameFoot)
            {
                if (sameFoot >= 15) mod += 0.020;
                else if (sameFoot < 11) mod -= 0.015;
            }

            return mod;
        }

        public static double EvaluateIpRole(SquadPlayer player, FmPositionId pos, FmIpRole role, bool useMetaEngine = false)
        {
            if (player == null || player.Attrs == null) return 0.0;
            bool isGk = IsNaturalGoalkeeper(player);
            double posFactor = GetIpPosFactor(player.GetFamiliarity(pos), isGk, pos, useMetaEngine);
            if (posFactor <= 0.0) return 0.0;

            var meta = RoleWeightCatalog.GetIpMeta(role);
            if (meta == null) return 0.0;

            double raw = useMetaEngine ? meta.MetaScoreFn(player.Attrs) : meta.ScoreFn(player.Attrs);
            double footMod = GetFootMod(player.Attrs, pos, meta);
            double res = raw * posFactor * footMod;
            return double.IsNaN(res) ? 0.0 : Math.Min(100.0, Math.Max(0.0, res));
        }

        public static double EvaluateOopRole(SquadPlayer player, FmPositionId pos, FmOopRole role, bool useMetaEngine = false)
        {
            if (player == null || player.Attrs == null) return 0.0;
            bool isGk = IsNaturalGoalkeeper(player);
            double posFactor = GetOopPosFactor(player.GetFamiliarity(pos), isGk, pos, useMetaEngine);
            if (posFactor <= 0.0) return 0.0;

            var meta = RoleWeightCatalog.GetOopMeta(role);
            if (meta == null) return 0.0;

            double raw = useMetaEngine ? meta.MetaScoreFn(player.Attrs) : meta.ScoreFn(player.Attrs);
            double res = raw * posFactor;
            return double.IsNaN(res) ? 0.0 : Math.Min(100.0, Math.Max(0.0, res));
        }

        public static double EvaluateDualSlot(SquadPlayer player, FmPositionId ipPos, FmIpRole ipRole, FmPositionId oopPos, FmOopRole oopRole, bool useMetaEngine = false)
        {
            double ip = EvaluateIpRole(player, ipPos, ipRole, useMetaEngine);
            double oop = EvaluateOopRole(player, oopPos, oopRole, useMetaEngine);
            return useMetaEngine ? (0.68 * ip + 0.32 * oop) : (0.55 * ip + 0.45 * oop);
        }

        public static List<SquadPlayer> DeduplicatePlayers(IEnumerable<SquadPlayer> rawPlayers)
        {
            var byUid = new Dictionary<int, SquadPlayer>();
            if (rawPlayers == null) return new List<SquadPlayer>();

            foreach (var p in rawPlayers)
            {
                if (p == null || p.PersonUid <= 0) continue;
                if (!byUid.TryGetValue(p.PersonUid, out var existing))
                {
                    byUid[p.PersonUid] = p;
                }
                else if (p.Tier < existing.Tier)
                {
                    // Prefer FirstTeam over ReserveOrU21 over YouthU18
                    byUid[p.PersonUid] = p;
                }
            }
            return byUid.Values.ToList();
        }

        public static EligiblePool BuildEligiblePool(SquadSnapshot snapshot, EvolutionOptions options = null)
        {
            options = options ?? new EvolutionOptions();
            var pool = new EligiblePool();
            if (snapshot == null || snapshot.Players == null || snapshot.Players.Count == 0)
                return pool;

            var unique = DeduplicatePlayers(snapshot.Players);

            var primaryGk = new List<SquadPlayer>();
            var primaryOut = new List<SquadPlayer>();

            // Fallback buckets (only contracted club players, excluding trialists & loaned-out)
            var fallbackTransferListed = new List<SquadPlayer>();
            var fallbackLongInjured = new List<SquadPlayer>();
            var fallbackOtherContracted = new List<SquadPlayer>();

            foreach (var p in unique)
            {
                if (!options.IncludeYouthAndReserves && p.Tier != SquadTier.FirstTeam)
                {
                    pool.Excluded.Add(p);
                    continue;
                }
                if (p.IsLoanedOut || p.IsTrialist)
                {
                    pool.Excluded.Add(p);
                    continue;
                }

                bool isLongInj = p.IsInjured && p.InjuryDaysRemaining > options.InjuryExcludeDays;
                bool isUnavailStatus = p.IsLeaving || p.IsIneligible;

                if (!isLongInj && !isUnavailStatus && !p.IsTransferListed)
                {
                    if (IsNaturalGoalkeeper(p)) primaryGk.Add(p);
                    else primaryOut.Add(p);
                }
                else
                {
                    pool.Excluded.Add(p);
                    if (p.IsTransferListed && !isLongInj && !isUnavailStatus)
                        fallbackTransferListed.Add(p);
                    else if (isLongInj && !isUnavailStatus)
                        fallbackLongInjured.Add(p);
                    else
                        fallbackOtherContracted.Add(p);
                }
            }

            // Deterministic fallback order if <1 GK or <14 Outfielders:
            // 1) Transfer-listed, 2) >28d injured sorted by shortest remaining recovery, 3) remaining contracted
            fallbackLongInjured.Sort((a, b) => a.InjuryDaysRemaining.CompareTo(b.InjuryDaysRemaining));

            void Refill(List<SquadPlayer> bucket, bool needGk)
            {
                for (int i = 0; i < bucket.Count; i++)
                {
                    var p = bucket[i];
                    bool isGk = IsNaturalGoalkeeper(p);
                    if (needGk && isGk && primaryGk.Count < 1)
                    {
                        primaryGk.Add(p);
                        pool.Excluded.Remove(p);
                        pool.UsedFallback = true;
                    }
                    else if (!needGk && !isGk && primaryOut.Count < 14)
                    {
                        primaryOut.Add(p);
                        pool.Excluded.Remove(p);
                        pool.UsedFallback = true;
                    }
                }
            }

            if (primaryGk.Count < 1)
            {
                Refill(fallbackTransferListed, true);
                if (primaryGk.Count < 1) Refill(fallbackLongInjured, true);
                if (primaryGk.Count < 1) Refill(fallbackOtherContracted, true);
            }

            if (primaryOut.Count < 14)
            {
                Refill(fallbackTransferListed, false);
                if (primaryOut.Count < 14) Refill(fallbackLongInjured, false);
                if (primaryOut.Count < 14) Refill(fallbackOtherContracted, false);
            }

            bool useMeta = options.UseMetaEngine;
            pool.Goalkeepers = primaryGk.Select(p => EvaluateSingle(p, useMeta)).OrderByDescending(e => e.BestScore).ThenBy(e => e.Source.PersonUid).ToList();
            pool.Outfielders = primaryOut.Select(p => EvaluateSingle(p, useMeta)).OrderByDescending(e => e.BestScore).ThenBy(e => e.Source.PersonUid).ToList();

            for (int i = 0; i < pool.Goalkeepers.Count; i++) pool.Goalkeepers[i].IntrinsicRank = i + 1;
            for (int i = 0; i < pool.Outfielders.Count; i++) pool.Outfielders[i].IntrinsicRank = i + 1;

            return pool;
        }

        public static EvaluatedPlayer EvaluateSingle(SquadPlayer p, bool useMetaEngine = false)
        {
            bool isGk = IsNaturalGoalkeeper(p);
            var ev = new EvaluatedPlayer
            {
                Source = p,
                IsGoalkeeper = isGk,
                BestPosition = isGk ? FmPositionId.GK : FmPositionId.MC
            };

            int maxFam = 0;
            for (int i = 1; i <= 24; i++)
            {
                int fam = p.GetFamiliarity((FmPositionId)i);
                if (isGk && i != (int)FmPositionId.GK) continue;
                if (!isGk && i == (int)FmPositionId.GK) continue;
                if (fam > maxFam) maxFam = fam;
            }
            int famGate = maxFam >= 12 ? 12 : maxFam;

            double bestIntrinsic = -1.0;
            FmPositionId bestPos = isGk ? FmPositionId.GK : FmPositionId.MC;
            double ipW = useMetaEngine ? 0.68 : 0.55;
            double oopW = useMetaEngine ? 0.32 : 0.45;

            for (int i = 1; i <= 24; i++)
            {
                var pos = (FmPositionId)i;
                var ipRoles = RoleWeightCatalog.GetLegalIpRoles(pos);
                var oopRoles = RoleWeightCatalog.GetLegalOopRoles(pos);

                double bestIp = 0.0;
                FmIpRole bestIpRole = ipRoles.Count > 0 ? ipRoles[0] : FmIpRole.NoRole;
                for (int r = 0; r < ipRoles.Count; r++)
                {
                    double s = EvaluateIpRole(p, pos, ipRoles[r], useMetaEngine);
                    if (s > bestIp)
                    {
                        bestIp = s;
                        bestIpRole = ipRoles[r];
                    }
                }

                double bestOop = 0.0;
                FmOopRole bestOopRole = oopRoles.Count > 0 ? oopRoles[0] : FmOopRole.OPNoRole;
                for (int r = 0; r < oopRoles.Count; r++)
                {
                    double s = EvaluateOopRole(p, pos, oopRoles[r], useMetaEngine);
                    if (s > bestOop)
                    {
                        bestOop = s;
                        bestOopRole = oopRoles[r];
                    }
                }

                ev.BestIpByPos[i] = bestIp;
                ev.BestOopByPos[i] = bestOop;
                ev.BestIpRoleByPos[i] = bestIpRole;
                ev.BestOopRoleByPos[i] = bestOopRole;

                bool validClass = (isGk && pos == FmPositionId.GK) || (!isGk && pos != FmPositionId.GK);
                if (validClass && p.GetFamiliarity(pos) >= famGate)
                {
                    double combined = ipW * bestIp + oopW * bestOop;
                    if (combined > bestIntrinsic)
                    {
                        bestIntrinsic = combined;
                        bestPos = pos;
                    }
                }
            }

            ev.BestScore = bestIntrinsic < 0.0 ? 0.0 : bestIntrinsic;
            ev.BestPosition = bestPos;
            return ev;
        }

        /// <summary>
        /// Maps FM27's language-independent AttributeTypeInfo.ID (0..46) onto PlayerAttributes.
        /// Verified directly from live FM27 AttributesGoalkeeping / Technical / Mental / Physical dumps.
        /// Returns true if the attribute ID (or localized fallback name) was recognized.
        /// </summary>
        public static bool ApplyAttributeById(PlayerAttributes a, int id, int val, string name, bool isGkList)
        {
            if (a == null) return false;
            int clamped = val < 1 ? 1 : (val > 20 ? 20 : val);
            switch (id)
            {
                // Goalkeeping (0..10)
                case 0: a.AerialReach = clamped; return true;
                case 1: a.CommandOfArea = clamped; return true;
                case 2: a.Communication = clamped; return true;
                case 3: a.Eccentricity = clamped; return true;
                case 4: a.Handling = clamped; return true;
                case 5: a.Kicking = clamped; return true;
                case 6: a.Reflexes = clamped; return true;
                case 7: a.RushingOut = clamped; return true;
                case 8: a.Punching = clamped; return true;
                case 9: a.Throwing = clamped; return true;
                case 10: a.OneOnOnes = clamped; return true;

                // Technical (11..24)
                case 11: a.Crossing = clamped; return true;
                case 12: a.Dribbling = clamped; return true;
                case 13: a.Finishing = clamped; return true;
                case 14: a.Heading = clamped; return true;
                case 15: a.LongShots = clamped; return true;
                case 16: a.LongThrows = clamped; return true;
                case 17: a.Marking = clamped; return true;
                case 18:
                    a.Passing = clamped;
                    if (isGkList) a.GkPassing = clamped;
                    return true;
                case 19: a.PenaltyTaking = clamped; return true;
                case 20: a.FreeKickTaking = clamped; return true;
                case 21: a.Tackling = clamped; return true;
                case 22: a.Technique = clamped; return true;
                case 23:
                    a.FirstTouch = clamped;
                    if (isGkList) a.GkFirstTouch = clamped;
                    return true;
                case 24: a.Corners = clamped; return true;

                // Mental (25..38)
                case 25: a.Aggression = clamped; return true;
                case 26: a.Anticipation = clamped; return true;
                case 27: a.Bravery = clamped; return true;
                case 28: a.Vision = clamped; return true;
                case 29: a.Decisions = clamped; return true;
                case 30: a.Determination = clamped; return true;
                case 31: a.Flair = clamped; return true;
                case 32: a.Leadership = clamped; return true;
                case 33: a.OffTheBall = clamped; return true;
                case 34: a.Positioning = clamped; return true;
                case 35: a.Teamwork = clamped; return true;
                case 36: a.WorkRate = clamped; return true;
                case 37: a.Composure = clamped; return true;
                case 38: a.Concentration = clamped; return true;

                // Physical (39..46)
                case 39: a.Acceleration = clamped; return true;
                case 40: a.Agility = clamped; return true;
                case 41: a.Balance = clamped; return true;
                case 42: a.Pace = clamped; return true;
                case 43: a.Stamina = clamped; return true;
                case 44: a.Strength = clamped; return true;
                case 45: a.JumpingReach = clamped; return true;
                case 46: a.NaturalFitness = clamped; return true;
            }

            string low = (name ?? "").ToLowerInvariant();
            if (low.Contains("交流") || low.Contains("沟通") || low.Contains("指挥防守") || low.Contains("communicat"))
            {
                a.Communication = clamped;
                return true;
            }
            if (low.Contains("制空") || low.Contains("aerial")) { a.AerialReach = clamped; return true; }
            if (low.Contains("拦截传中") || low.Contains("command")) { a.CommandOfArea = clamped; return true; }
            if (low.Contains("预判") || low.Contains("anticipat")) { a.Anticipation = clamped; return true; }
            if (low.Contains("镇定") || low.Contains("composur")) { a.Composure = clamped; return true; }
            return false;
        }

        /// <summary>
        /// Parses a single FM27 PlayerStatusFlagsForTeam entry onto SquadPlayer availability flags.
        /// Explicitly distinguishes Loan-Listed (StatusFlag=7 / "挂牌租借") from Transfer-Listed (StatusFlag=5 / "挂牌出售").
        /// </summary>
        public static void ApplyStatusFlag(SquadPlayer p, int flag, int ineligReason, string shortStr, string fullStr)
        {
            if (p == null) return;
            if (ineligReason > 0) p.IsIneligible = true;

            string s = shortStr ?? "";
            string f = fullStr ?? "";
            string combined = (s + " " + f).ToLowerInvariant();

            bool isLoanListed = flag == 7 || combined.Contains("挂牌租借") || combined.Contains("listed for loan") || combined.Contains("loan listed");
            if (!isLoanListed && (flag == 5 || combined.Contains("挂牌出售") || combined.Contains("转会名单") || combined.Contains("transfer listed") || s == "Lst"))
                p.IsTransferListed = true;

            if (combined.Contains("停赛") || combined.Contains("禁赛") || combined.Contains("suspend") || s == "Sus" || s == "Ban")
                p.IsSuspended = true;

            if (combined.Contains("租出") || combined.Contains("已外租") || combined.Contains("out on loan"))
                p.IsLoanedOut = true;
            else if (!isLoanListed && (combined.Contains("租入") || combined.Contains("租借加盟") || combined.Contains("on loan")))
                p.IsLoanedIn = true;

            if (combined.Contains("试训") || combined.Contains("trial"))
                p.IsTrialist = true;
            if (combined.Contains("即将离队") || combined.Contains("已达成转会") || combined.Contains("leaving"))
                p.IsLeaving = true;
            if (combined.Contains("劳工证") || combined.Contains("work permit") || combined.Contains("未注册") || combined.Contains("unregistered"))
                p.IsIneligible = true;
        }
    }
}
