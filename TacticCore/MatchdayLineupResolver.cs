using System;
using System.Collections.Generic;
using System.Linq;

namespace FM27Assistant.TacticCore
{
    public sealed class MatchdayResolution
    {
        public int[] StarterUids { get; set; } = new int[11];
        public List<string> SwapNotes { get; set; } = new List<string>();
        public int PreservedCount { get; set; }
        public int SwappedCount { get; set; }
        public bool Valid { get; set; }
    }

    /// <summary>
    /// Preserves fit evolved starters on matchday and objectively replaces only injured,
    /// suspended, fatigued, or departed players using PlayerEvaluator.
    /// </summary>
    public static class MatchdayLineupResolver
    {
        public static MatchdayResolution Resolve(
            EvolvedTacticState savedState,
            SquadSnapshot liveSquad,
            bool includeYouthAndReserves,
            int minConditionPct = 80)
        {
            var res = new MatchdayResolution();
            if (savedState == null || savedState.Slots == null || savedState.Slots.Length < 11 ||
                liveSquad == null || liveSquad.Players == null || liveSquad.Players.Count == 0)
            {
                return res;
            }

            if (savedState.TeamUid > 0 && liveSquad.FirstTeamUid > 0 && savedState.TeamUid != liveSquad.FirstTeamUid)
            {
                return res; // Club switched -> stale plan must not apply
            }

            var deduped = PlayerEvaluator.DeduplicatePlayers(liveSquad.Players);
            var availablePool = new List<SquadPlayer>();
            var byUid = new Dictionary<int, SquadPlayer>();

            foreach (var p in deduped)
            {
                if (p.IsLoanedOut || p.IsTrialist || p.IsIneligible) continue;
                if (!includeYouthAndReserves && p.Tier != SquadTier.FirstTeam) continue;
                availablePool.Add(p);
                byUid[p.PersonUid] = p;
            }

            if (availablePool.Count < 11)
            {
                // Fallback: include youth if first-team alone has < 11 players
                foreach (var p in deduped)
                {
                    if (p.IsLoanedOut || p.IsTrialist || p.IsIneligible) continue;
                    if (byUid.ContainsKey(p.PersonUid)) continue;
                    availablePool.Add(p);
                    byUid[p.PersonUid] = p;
                }
            }

            if (availablePool.Count < 11)
                return res;

            bool IsMatchFit(SquadPlayer p) =>
                !p.IsInjured && !p.IsSuspended &&
                (minConditionPct <= 0 || (!p.IsHeavyFatigue && p.ConditionPct >= minConditionPct));

            var assigned = new int[11];
            var usedUids = new HashSet<int>();
            var openSlots = new List<int>();

            // Pass 1: lock every saved starter who is still at the club and match-fit
            for (int s = 0; s < 11; s++)
            {
                var slot = savedState.Slots[s];
                if (slot != null && byUid.TryGetValue(slot.PlayerUid, out var p) && IsMatchFit(p) && usedUids.Add(p.PersonUid))
                {
                    assigned[s] = p.PersonUid;
                    res.PreservedCount++;
                }
                else
                {
                    openSlots.Add(s);
                }
            }

            // Pass 2: fill open slots (Slot 0 GK first so GKs are prioritized cleanly)
            openSlots.Sort();
            foreach (int s in openSlots)
            {
                var slot = savedState.Slots[s];
                bool isGkSlot = s == 0 || (slot != null && slot.IpPos == FmPositionId.GK);

                SquadPlayer bestFit = null;
                double bestScore = -1.0;

                // Tier 1: match-fit matching class (GK for Slot 0, outfield for 1..10)
                foreach (var cand in availablePool)
                {
                    if (usedUids.Contains(cand.PersonUid)) continue;
                    if (!IsMatchFit(cand)) continue;
                    bool candIsGk = PlayerEvaluator.IsNaturalGoalkeeper(cand);
                    if (isGkSlot != candIsGk) continue;

                    double sc = slot != null
                        ? PlayerEvaluator.EvaluateDualSlot(cand, slot.IpPos, slot.IpRole, slot.OopPos, slot.OopRole, savedState.UseMetaEngine)
                        : PlayerEvaluator.EvaluateSingle(cand, savedState.UseMetaEngine).BestScore;
                    if (sc > bestScore)
                    {
                        bestScore = sc;
                        bestFit = cand;
                    }
                }

                // Tier 2: degraded fitness/fatigue fallback (still never injured/suspended if possible)
                if (bestFit == null)
                {
                    foreach (var cand in availablePool)
                    {
                        if (usedUids.Contains(cand.PersonUid)) continue;
                        if (cand.IsInjured || cand.IsSuspended) continue;
                        bool candIsGk = PlayerEvaluator.IsNaturalGoalkeeper(cand);
                        if (isGkSlot && !candIsGk) continue;

                        double sc = (slot != null
                            ? PlayerEvaluator.EvaluateDualSlot(cand, slot.IpPos, slot.IpRole, slot.OopPos, slot.OopRole, savedState.UseMetaEngine)
                            : 10.0) * (cand.ConditionPct / 100.0);
                        if (sc > bestScore)
                        {
                            bestScore = sc;
                            bestFit = cand;
                        }
                    }
                }

                // Tier 3: absolute emergency (any unassigned non-injured/non-suspended, then any unassigned)
                if (bestFit == null)
                {
                    bestFit = availablePool
                        .Where(c => !usedUids.Contains(c.PersonUid))
                        .OrderBy(c => c.IsInjured || c.IsSuspended ? 1 : 0)
                        .ThenByDescending(c => c.ConditionPct)
                        .FirstOrDefault();
                }

                if (bestFit == null) return res;

                assigned[s] = bestFit.PersonUid;
                usedUids.Add(bestFit.PersonUid);
                res.SwappedCount++;

                string origName = slot != null ? slot.PlayerName : $"Slot{s}";
                string reason = "unavailable";
                if (slot != null)
                {
                    if (!byUid.TryGetValue(slot.PlayerUid, out var orig)) reason = "departed/missing";
                    else if (orig.IsInjured) reason = $"injured ({orig.InjuryDaysRemaining}d)";
                    else if (orig.IsSuspended) reason = "suspended";
                    else if (orig.IsHeavyFatigue) reason = "heavy fatigue";
                    else reason = $"low cond ({orig.ConditionPct}%)";
                }
                res.SwapNotes.Add($"Slot {s} ({slot?.IpPos}): {origName} [{reason}] -> {bestFit.Name}{bestFit.TierTag()}");
            }

            res.StarterUids = assigned;
            res.Valid = true;
            return res;
        }
    }
}
