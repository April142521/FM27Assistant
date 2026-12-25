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

        public static double EvaluateIpRole(SquadPlayer player, FmPositionId pos, FmIpRole role)
        {
            if (player == null || player.Attrs == null) return 0.0;
            bool isGk = IsNaturalGoalkeeper(player);
            double posFactor = GetPosFactor(player.GetFamiliarity(pos), isGk, pos);
            if (posFactor <= 0.0) return 0.0;

            var meta = RoleWeightCatalog.GetIpMeta(role);
            if (meta == null) return 0.0;

            double raw = meta.ScoreFn(player.Attrs);
            double footMod = GetFootMod(player.Attrs, pos, meta);
            double res = raw * posFactor * footMod;
            return double.IsNaN(res) ? 0.0 : Math.Min(100.0, Math.Max(0.0, res));
        }

        public static double EvaluateOopRole(SquadPlayer player, FmPositionId pos, FmOopRole role)
        {
            if (player == null || player.Attrs == null) return 0.0;
            bool isGk = IsNaturalGoalkeeper(player);
            double posFactor = GetPosFactor(player.GetFamiliarity(pos), isGk, pos);
            if (posFactor <= 0.0) return 0.0;

            var meta = RoleWeightCatalog.GetOopMeta(role);
            if (meta == null) return 0.0;

            double raw = meta.ScoreFn(player.Attrs);
            double res = raw * posFactor;
            return double.IsNaN(res) ? 0.0 : Math.Min(100.0, Math.Max(0.0, res));
        }

        public static double EvaluateDualSlot(SquadPlayer player, FmPositionId ipPos, FmIpRole ipRole, FmPositionId oopPos, FmOopRole oopRole)
        {
            double ip = EvaluateIpRole(player, ipPos, ipRole);
            double oop = EvaluateOopRole(player, oopPos, oopRole);
            return 0.55 * ip + 0.45 * oop;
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

            pool.Goalkeepers = primaryGk.Select(EvaluateSingle).OrderByDescending(e => e.BestScore).ThenBy(e => e.Source.PersonUid).ToList();
            pool.Outfielders = primaryOut.Select(EvaluateSingle).OrderByDescending(e => e.BestScore).ThenBy(e => e.Source.PersonUid).ToList();

            for (int i = 0; i < pool.Goalkeepers.Count; i++) pool.Goalkeepers[i].IntrinsicRank = i + 1;
            for (int i = 0; i < pool.Outfielders.Count; i++) pool.Outfielders[i].IntrinsicRank = i + 1;

            return pool;
        }

        public static EvaluatedPlayer EvaluateSingle(SquadPlayer p)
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

            for (int i = 1; i <= 24; i++)
            {
                var pos = (FmPositionId)i;
                var ipRoles = RoleWeightCatalog.GetLegalIpRoles(pos);
                var oopRoles = RoleWeightCatalog.GetLegalOopRoles(pos);

                double bestIp = 0.0;
                FmIpRole bestIpRole = ipRoles.Count > 0 ? ipRoles[0] : FmIpRole.NoRole;
                for (int r = 0; r < ipRoles.Count; r++)
                {
                    double s = EvaluateIpRole(p, pos, ipRoles[r]);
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
                    double s = EvaluateOopRole(p, pos, oopRoles[r]);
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
                    double combined = 0.55 * bestIp + 0.45 * bestOop;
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
    }
}
