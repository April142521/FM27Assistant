using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace FM27Assistant.TacticCore
{
    public sealed class EvolutionResult
    {
        public List<EvolvedTactic> TopCandidates { get; set; } = new List<EvolvedTactic>();
        public EligiblePool Pool { get; set; }
        public long ElapsedMs { get; set; }
        public int LegalPairsScreened { get; set; }
        public string DiagnosticNote { get; set; } = "";
    }

    /// <summary>
    /// Free Evolutionary Dual-Phase Tactic Synthesizer (Pure Managed C#).
    /// Stage A: Exhaustive canonical 60x60 IP/OOP pair screening via exact Hungarian assignment.
    /// Stage B: Memetic evolutionary co-optimization over 89 IP/OOP roles, Mentality, and 16 high-impact TIs.
    /// Stage C: Diverse Top-3 selection with benched-star explanations and recruitment-gap diagnostics.
    /// </summary>
    public static class TacticEvolver
    {
        public static readonly FmTeamInstruction[] EvolvedTiAxes = new[]
        {
            FmTeamInstruction.LineOfEngagement,
            FmTeamInstruction.DefensiveLine,
            FmTeamInstruction.DefensiveLineBehaviour,
            FmTeamInstruction.PressingTrigger,
            FmTeamInstruction.DefensiveTransition,
            FmTeamInstruction.Tackling,
            FmTeamInstruction.PassingDirectness,
            FmTeamInstruction.Tempo,
            FmTeamInstruction.AttackingTransition,
            FmTeamInstruction.TeamWidth,
            FmTeamInstruction.CreativeFreedom,
            FmTeamInstruction.BuildUpStrategy,
            FmTeamInstruction.Dribbling,
            FmTeamInstruction.PassReception,
            FmTeamInstruction.Patience,
            FmTeamInstruction.CrossingStyle
        };

        public static readonly Dictionary<FmTeamInstruction, FmTeamInstructionOption> NeutralResetTiAxes =
            new Dictionary<FmTeamInstruction, FmTeamInstructionOption>
            {
                [FmTeamInstruction.PreventShortGKDistribution] = FmTeamInstructionOption.PreventShortGKDistributionNone,
                [FmTeamInstruction.TimeWasting] = FmTeamInstructionOption.WasteTimeStandard,
                [FmTeamInstruction.PlayForSetPieces] = FmTeamInstructionOption.PlayForSetPiecesNone,
                [FmTeamInstruction.GoalkeeperUpForAttackingSetPieces] = FmTeamInstructionOption.GoalkeeperUpForAttackingSetPiecesNone,
                [FmTeamInstruction.ProgressThrough] = FmTeamInstructionOption.ProgressThroughNone,
                [FmTeamInstruction.SupportingRunsCombined] = FmTeamInstructionOption.SupportingRunsCombinedBalanced,
                [FmTeamInstruction.GoalKicks] = FmTeamInstructionOption.GoalKicksNone,
                [FmTeamInstruction.GoalkeeperDistributionSpeed] = FmTeamInstructionOption.GKDistributionPaceNone,
                [FmTeamInstruction.GoalkeeperDistributionTarget] = FmTeamInstructionOption.GKDistributionTargetNone,
                [FmTeamInstruction.PressingTrap] = FmTeamInstructionOption.PressingTrapNone,
                [FmTeamInstruction.CrossEngagement] = FmTeamInstructionOption.CrossEngagementNone,
                [FmTeamInstruction.ShotsFromDistance] = FmTeamInstructionOption.ShotsFromDistanceNone
            };

        private static readonly Dictionary<FmTeamInstruction, FmTeamInstructionOption[]> TiDomain =
            new Dictionary<FmTeamInstruction, FmTeamInstructionOption[]>
            {
                [FmTeamInstruction.LineOfEngagement] = new[]
                {
                    FmTeamInstructionOption.LineOfEngagementLow,
                    FmTeamInstructionOption.LineOfEngagementMid,
                    FmTeamInstructionOption.LineOfEngagementHigh
                },
                [FmTeamInstruction.DefensiveLine] = new[]
                {
                    FmTeamInstructionOption.DefensiveLineMuchDeeper,
                    FmTeamInstructionOption.DefensiveLineDeeper,
                    FmTeamInstructionOption.DefensiveLineStandard,
                    FmTeamInstructionOption.DefensiveLineHigherDefensiveLine,
                    FmTeamInstructionOption.DefensiveLineMuchHigher
                },
                [FmTeamInstruction.DefensiveLineBehaviour] = new[]
                {
                    FmTeamInstructionOption.DropOff,
                    FmTeamInstructionOption.DefensiveLineSecondaryStandard,
                    FmTeamInstructionOption.HoldLine
                },
                [FmTeamInstruction.PressingTrigger] = new[]
                {
                    FmTeamInstructionOption.PressingIntensityMuchLower,
                    FmTeamInstructionOption.PressingIntensityLower,
                    FmTeamInstructionOption.PressingIntensityNone,
                    FmTeamInstructionOption.PressingIntensityHigher,
                    FmTeamInstructionOption.PressingIntensityMuchHigher
                },
                [FmTeamInstruction.DefensiveTransition] = new[]
                {
                    FmTeamInstructionOption.DefenceTransitionRegroup,
                    FmTeamInstructionOption.DefensiveTransitionNone,
                    FmTeamInstructionOption.DefenceTransitionCounterpress
                },
                [FmTeamInstruction.Tackling] = new[]
                {
                    FmTeamInstructionOption.StayOnFeet,
                    FmTeamInstructionOption.TacklingNone,
                    FmTeamInstructionOption.GetStuckIn
                },
                [FmTeamInstruction.PassingDirectness] = new[]
                {
                    FmTeamInstructionOption.PassingStyleMuchShorter,
                    FmTeamInstructionOption.PassingStyleShorter,
                    FmTeamInstructionOption.PassingDirectnessNone,
                    FmTeamInstructionOption.PassingStyleMoreDirect,
                    FmTeamInstructionOption.PassingStyleMuchMoreDirect
                },
                [FmTeamInstruction.Tempo] = new[]
                {
                    FmTeamInstructionOption.MuchLowerTempo,
                    FmTeamInstructionOption.LowerTempo,
                    FmTeamInstructionOption.TempoNone,
                    FmTeamInstructionOption.HigherTempo,
                    FmTeamInstructionOption.MuchHigherTempo
                },
                [FmTeamInstruction.AttackingTransition] = new[]
                {
                    FmTeamInstructionOption.AttackTransitionHoldShape,
                    FmTeamInstructionOption.AttackingTransitionNone,
                    FmTeamInstructionOption.AttackTransitionCounter
                },
                [FmTeamInstruction.TeamWidth] = new[]
                {
                    FmTeamInstructionOption.SetupMuchNarrowerInPossession,
                    FmTeamInstructionOption.SetupNarrowerInPossession,
                    FmTeamInstructionOption.TeamWidthNone,
                    FmTeamInstructionOption.SetupWiderInPossession,
                    FmTeamInstructionOption.SetupMuchWiderInPossession
                },
                [FmTeamInstruction.CreativeFreedom] = new[]
                {
                    FmTeamInstructionOption.BeMoreDisciplined,
                    FmTeamInstructionOption.CreativeFreedomNone,
                    FmTeamInstructionOption.BeMoreExpressive
                },
                [FmTeamInstruction.BuildUpStrategy] = new[]
                {
                    FmTeamInstructionOption.BypassPress,
                    FmTeamInstructionOption.BuildUpStrategyNone,
                    FmTeamInstructionOption.PlayThroughPress
                },
                [FmTeamInstruction.Dribbling] = new[]
                {
                    FmTeamInstructionOption.DribbleLess,
                    FmTeamInstructionOption.DribblingNone,
                    FmTeamInstructionOption.RunAtDefence
                },
                [FmTeamInstruction.PassReception] = new[]
                {
                    FmTeamInstructionOption.PassingReceptionIntoFeet,
                    FmTeamInstructionOption.PassReceptionNone,
                    FmTeamInstructionOption.PassingReceptionIntoSpace
                },
                [FmTeamInstruction.Patience] = new[]
                {
                    FmTeamInstructionOption.HitEarlyCrosses,
                    FmTeamInstructionOption.PatienceNone,
                    FmTeamInstructionOption.WorkBallIntoBox
                },
                [FmTeamInstruction.CrossingStyle] = new[]
                {
                    FmTeamInstructionOption.LowCrosses,
                    FmTeamInstructionOption.CrossingNone,
                    FmTeamInstructionOption.WhippedCrosses,
                    FmTeamInstructionOption.FloatCrosses
                }
            };

        private static readonly FmMentality[] AllowedMentalities = new[]
        {
            FmMentality.Defensive,
            FmMentality.Cautious,
            FmMentality.Balanced,
            FmMentality.Positive,
            FmMentality.Attacking
        };

        private sealed class FastRoleCache
        {
            public readonly List<EvaluatedPlayer> PoolPlayers; // index 0..P-1 (GKs first, then Outfielders)
            public readonly Dictionary<int, int> UidToIdx = new Dictionary<int, int>();
            public readonly int GkCount;
            public readonly int OutStart;
            public readonly int OutCount;
            public readonly bool UseMetaEngine;
            public readonly double IpWeight;
            public readonly double OopWeight;
            public readonly double[][][] IpScores;  // [playerIdx][posIdx 1..24][roleIdx]
            public readonly double[][][] OopScores; // [playerIdx][posIdx 1..24][roleIdx]

            public FastRoleCache(List<EvaluatedPlayer> gks, List<EvaluatedPlayer> outs, bool useMetaEngine)
            {
                GkCount = gks.Count;
                OutStart = gks.Count;
                OutCount = outs.Count;
                UseMetaEngine = useMetaEngine;
                IpWeight = useMetaEngine ? 0.68 : 0.55;
                OopWeight = useMetaEngine ? 0.32 : 0.45;
                PoolPlayers = new List<EvaluatedPlayer>(GkCount + OutCount);
                PoolPlayers.AddRange(gks);
                PoolPlayers.AddRange(outs);

                int pCount = PoolPlayers.Count;
                IpScores = new double[pCount][][];
                OopScores = new double[pCount][][];

                for (int pi = 0; pi < pCount; pi++)
                {
                    var ev = PoolPlayers[pi];
                    UidToIdx[ev.Source.PersonUid] = pi;
                    IpScores[pi] = new double[25][];
                    OopScores[pi] = new double[25][];

                    for (int posI = 1; posI <= 24; posI++)
                    {
                        var pos = (FmPositionId)posI;
                        var ipRoles = RoleWeightCatalog.GetLegalIpRoles(pos);
                        var oopRoles = RoleWeightCatalog.GetLegalOopRoles(pos);

                        var ipArr = new double[ipRoles.Count];
                        for (int r = 0; r < ipRoles.Count; r++)
                            ipArr[r] = PlayerEvaluator.EvaluateIpRole(ev.Source, pos, ipRoles[r], useMetaEngine);
                        IpScores[pi][posI] = ipArr;

                        var oopArr = new double[oopRoles.Count];
                        for (int r = 0; r < oopRoles.Count; r++)
                            oopArr[r] = PlayerEvaluator.EvaluateOopRole(ev.Source, pos, oopRoles[r], useMetaEngine);
                        OopScores[pi][posI] = oopArr;
                    }
                }
            }
        }

        private sealed class SeedEntry
        {
            public FormationPair Pair;
            public int[] PlayerIdx = new int[11]; // indices into FastRoleCache.PoolPlayers
            public double CoarseScore;
        }

        private sealed class Genome
        {
            public FormationPair Pair;
            public int[] PlayerIdx = new int[11];
            public int[] IpRoleIdx = new int[11];
            public int[] OopRoleIdx = new int[11];
            public FmMentality Mentality;
            public int[] TiIdx = new int[16]; // index into TiDomain[EvolvedTiAxes[k]]

            public double TotalScore;
            public double StarterEffScore;
            public double StarPreservationScore;
            public double StructureSynergyScore;
            public double TiFitScore;

            public Genome Clone()
            {
                var g = new Genome
                {
                    Pair = Pair,
                    Mentality = Mentality,
                    TotalScore = TotalScore,
                    StarterEffScore = StarterEffScore,
                    StarPreservationScore = StarPreservationScore,
                    StructureSynergyScore = StructureSynergyScore,
                    TiFitScore = TiFitScore
                };
                Array.Copy(PlayerIdx, g.PlayerIdx, 11);
                Array.Copy(IpRoleIdx, g.IpRoleIdx, 11);
                Array.Copy(OopRoleIdx, g.OopRoleIdx, 11);
                Array.Copy(TiIdx, g.TiIdx, 16);
                return g;
            }
        }

        public static EvolutionResult Evolve(SquadSnapshot snapshot, EvolutionOptions options = null)
        {
            options = options ?? new EvolutionOptions();
            var sw = Stopwatch.StartNew();

            var pool = PlayerEvaluator.BuildEligiblePool(snapshot, options);
            var result = new EvolutionResult { Pool = pool };

            if (pool.Goalkeepers.Count == 0 && pool.Outfielders.Count == 0)
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                result.DiagnosticNote = "No eligible players in squad snapshot.";
                return result;
            }

            // Candidate pool: top 3 GKs + top 20 outfielders
            var gks = pool.Goalkeepers.Take(3).ToList();
            var outs = pool.Outfielders.Take(20).ToList();
            // Emergency: if zero GKs exist in the entire club, allow weakest outfielder as emergency GK slot
            if (gks.Count == 0 && outs.Count > 10)
            {
                gks.Add(outs[outs.Count - 1]);
                outs.RemoveAt(outs.Count - 1);
            }
            if (gks.Count == 0 || outs.Count < 10)
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                result.DiagnosticNote = $"Insufficient squad size (GKs={gks.Count}, Outfield={outs.Count}).";
                return result;
            }

            var cache = new FastRoleCache(gks, outs, options.UseMetaEngine);
            int trackedStars = Math.Min(10, outs.Count);
            var legalPairs = FormationCatalog.GetLegalPairs(options.AllowAsymmetric);
            result.LegalPairsScreened = legalPairs.Count;

            // ============================================================
            // STAGE A: Exhaustive Legal Dual-Phase Screening via Hungarian
            // ============================================================
            var allSeeds = new List<SeedEntry>(legalPairs.Count);
            var costMatrix = new double[10, outs.Count];
            var assignedFlags = new bool[outs.Count];

            for (int pIdx = 0; pIdx < legalPairs.Count; pIdx++)
            {
                var pair = legalPairs[pIdx];
                for (int slot = 1; slot <= 10; slot++)
                {
                    int ipPosI = (int)pair.Ip.Slots[slot];
                    int oopPosI = (int)pair.Oop.Slots[slot];
                    for (int oi = 0; oi < outs.Count; oi++)
                    {
                        var ev = outs[oi];
                        double combined = cache.IpWeight * ev.BestIpByPos[ipPosI] + cache.OopWeight * ev.BestOopByPos[oopPosI];
                        double starW = ev.IntrinsicRank <= 3 ? 1.20 : 1.00;
                        costMatrix[slot - 1, oi] = combined * starW;
                    }
                }

                var assign = HungarianSolver.SolveMaxWeight(costMatrix);
                Array.Clear(assignedFlags, 0, assignedFlags.Length);

                var seed = new SeedEntry { Pair = pair };
                seed.PlayerIdx[0] = 0; // Best GK
                double weightedEffSum = cache.IpWeight * gks[0].BestIpByPos[(int)FmPositionId.GK] + cache.OopWeight * gks[0].BestOopByPos[(int)FmPositionId.GK];
                double weightDenom = 1.0;
                double minStarterBest = double.MaxValue;
                int lowFamCount = 0;

                for (int slot = 1; slot <= 10; slot++)
                {
                    int oi = assign.ColForRow[slot - 1];
                    if (oi < 0) continue;
                    assignedFlags[oi] = true;
                    seed.PlayerIdx[slot] = cache.OutStart + oi;

                    var ev = outs[oi];
                    var ipPos = pair.Ip.Slots[slot];
                    double w = ev.IntrinsicRank <= 3 ? 1.20 : 1.00;
                    double combined = cache.IpWeight * ev.BestIpByPos[(int)ipPos] + cache.OopWeight * ev.BestOopByPos[(int)pair.Oop.Slots[slot]];
                    weightedEffSum += combined * w;
                    weightDenom += w;
                    if (ev.BestScore < minStarterBest) minStarterBest = ev.BestScore;

                    if (cache.UseMetaEngine && IsLowIpFamiliarity(ev.Source, ipPos))
                        lowFamCount++;
                }

                double meanEff = weightedEffSum / weightDenom;
                double benchPenalty = 0.0;
                for (int oi = 0; oi < trackedStars; oi++)
                {
                    if (!assignedFlags[oi])
                    {
                        var st = outs[oi];
                        double gap = Math.Max(0.0, st.BestScore - minStarterBest);
                        benchPenalty += (11 - st.IntrinsicRank) * 1.1 + gap * 0.7;
                    }
                }

                double compoundFamPen = cache.UseMetaEngine ? ComputeLowFamCompoundPenalty(lowFamCount) * 0.35 : 0.0;
                // Slight fluidity prior favoring natural transitions
                seed.CoarseScore = meanEff - benchPenalty * 0.25 - compoundFamPen - pair.TotalSlotDistance * 0.12;
                allSeeds.Add(seed);
            }

            allSeeds.Sort((a, b) => b.CoarseScore.CompareTo(a.CoarseScore));

            // Retain Top 24 diverse seeds (cap max 4 per IP or OOP formation)
            var topSeeds = new List<SeedEntry>(24);
            var ipCount = new Dictionary<FmFormation, int>();
            var oopCount = new Dictionary<FmFormation, int>();
            for (int i = 0; i < allSeeds.Count && topSeeds.Count < 24; i++)
            {
                var s = allSeeds[i];
                ipCount.TryGetValue(s.Pair.Ip.Id, out int ic);
                oopCount.TryGetValue(s.Pair.Oop.Id, out int oc);
                if (ic >= 4 || oc >= 4) continue;
                ipCount[s.Pair.Ip.Id] = ic + 1;
                oopCount[s.Pair.Oop.Id] = oc + 1;
                topSeeds.Add(s);
            }
            if (topSeeds.Count == 0 && allSeeds.Count > 0)
                topSeeds.Add(allSeeds[0]);

            // ============================================================
            // STAGE B: Memetic Evolutionary Co-Optimization (Roles + TIs)
            // ============================================================
            var rng = new Random(options.Seed);
            int popSize = Math.Max(24, options.PopulationSize);
            int generations = Math.Max(10, options.Generations);

            var population = new List<Genome>(popSize);
            for (int i = 0; i < popSize; i++)
            {
                var seed = topSeeds[i % topSeeds.Count];
                var genome = CreateSeedGenome(seed, cache, rng, mutateVariant: i >= topSeeds.Count);
                EvaluateGenome(genome, cache, trackedStars);
                population.Add(genome);
            }

            int eliteCount = Math.Max(8, popSize / 5);
            var hallOfFame = new Dictionary<(FmFormation, FmFormation), Genome>();
            void RecordHallOfFame(List<Genome> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var g = list[i];
                    var key = (g.Pair.Ip.Id, g.Pair.Oop.Id);
                    if (!hallOfFame.TryGetValue(key, out var cur) || g.TotalScore > cur.TotalScore)
                        hallOfFame[key] = g.Clone();
                }
            }

            RecordHallOfFame(population);

            for (int gen = 0; gen < generations; gen++)
            {
                population.Sort((a, b) => b.TotalScore.CompareTo(a.TotalScore));

                // Niche-preserving elitism: keep top distinct formation pairs so species don't collapse
                var nextGen = new List<Genome>(popSize);
                var eliteSpecies = new HashSet<(FmFormation, FmFormation)>();
                for (int i = 0; i < population.Count && nextGen.Count < eliteCount; i++)
                {
                    var g = population[i];
                    if (eliteSpecies.Add((g.Pair.Ip.Id, g.Pair.Oop.Id)))
                        nextGen.Add(g.Clone());
                }
                for (int i = 0; i < population.Count && nextGen.Count < eliteCount; i++)
                    nextGen.Add(population[i].Clone());

                while (nextGen.Count < popSize)
                {
                    var p1 = TournamentSelect(population, rng);
                    var p2 = TournamentSelect(population, rng);
                    var child = Crossover(p1, p2, rng);
                    Mutate(child, cache, rng);
                    EvaluateGenome(child, cache, trackedStars);
                    nextGen.Add(child);
                }

                // Local 1-step greedy polish on top 3 distinct species every 7 generations + final gen
                if (gen % 7 == 6 || gen == generations - 1)
                {
                    nextGen.Sort((a, b) => b.TotalScore.CompareTo(a.TotalScore));
                    var polishedSpecies = new HashSet<(FmFormation, FmFormation)>();
                    int polished = 0;
                    for (int i = 0; i < nextGen.Count && polished < 3; i++)
                    {
                        var g = nextGen[i];
                        if (polishedSpecies.Add((g.Pair.Ip.Id, g.Pair.Oop.Id)))
                        {
                            LocalPolish(g, cache, trackedStars);
                            polished++;
                        }
                    }
                }

                RecordHallOfFame(nextGen);
                population = nextGen;
            }

            // Final local polish across top distinct formation candidates from Hall of Fame
            var distinctBest = hallOfFame.Values
                .OrderByDescending(g => g.TotalScore)
                .Take(8)
                .Select(g => g.Clone())
                .ToList();
            for (int i = 0; i < distinctBest.Count; i++)
                LocalPolish(distinctBest[i], cache, trackedStars);
            distinctBest.Sort((a, b) => b.TotalScore.CompareTo(a.TotalScore));

            // ============================================================
            // STAGE C: Diverse Top 3 Selection & Diagnostics
            // Deduplicate by (Ip.ShapeSignature, Oop.ShapeSignature) so enum aliases never repeat an identical shape
            // ============================================================
            var chosenShapes = new HashSet<(string, string)>();
            for (int i = 0; i < distinctBest.Count && result.TopCandidates.Count < 3; i++)
            {
                var g = distinctBest[i];
                var shapeKey = (g.Pair.Ip.ShapeSignature, g.Pair.Oop.ShapeSignature);
                if (!chosenShapes.Add(shapeKey)) continue;
                result.TopCandidates.Add(MaterializeTactic(result.TopCandidates.Count + 1, g, cache, trackedStars));
            }

            sw.Stop();
            result.ElapsedMs = sw.ElapsedMilliseconds;
            result.DiagnosticNote = $"Screened {result.LegalPairsScreened} dual-phase pairs, evolved {generations} gens x {popSize} pop in {result.ElapsedMs}ms" +
                                    (pool.UsedFallback ? " (crisis fallback used)" : "");
            return result;
        }

        private static Genome CreateSeedGenome(SeedEntry seed, FastRoleCache cache, Random rng, bool mutateVariant)
        {
            var g = new Genome { Pair = seed.Pair };
            Array.Copy(seed.PlayerIdx, g.PlayerIdx, 11);

            for (int s = 0; s < 11; s++)
            {
                int pi = g.PlayerIdx[s];
                int ipPosI = (int)seed.Pair.Ip.Slots[s];
                int oopPosI = (int)seed.Pair.Oop.Slots[s];

                g.IpRoleIdx[s] = ArgMax(cache.IpScores[pi][ipPosI]);
                g.OopRoleIdx[s] = ArgMax(cache.OopScores[pi][oopPosI]);
            }

            // Heuristic squad-aware Mentality & 16 TIs seed
            InitializeHeuristicInstructions(g, cache);

            if (mutateVariant)
            {
                Mutate(g, cache, rng);
                Mutate(g, cache, rng);
            }
            return g;
        }

        private static void InitializeHeuristicInstructions(Genome g, FastRoleCache cache)
        {
            var prof = ComputeSquadProfile(g, cache);

            // Mentality
            if (prof.OverallTier >= 14.2) g.Mentality = FmMentality.Positive;
            else if (prof.OverallTier >= 11.2) g.Mentality = FmMentality.Positive;
            else g.Mentality = FmMentality.Balanced;

            // 16 TIs initialized to squad-matched defaults
            SetTi(g, FmTeamInstruction.LineOfEngagement,
                prof.XiPhysicalPress >= 13.5 ? FmTeamInstructionOption.LineOfEngagementHigh : FmTeamInstructionOption.LineOfEngagementMid);
            SetTi(g, FmTeamInstruction.DefensiveLine,
                (prof.CbPace >= 13.0 && prof.XiPhysicalPress >= 13.0)
                    ? FmTeamInstructionOption.DefensiveLineHigherDefensiveLine
                    : (prof.CbPace < 10.0 ? FmTeamInstructionOption.DefensiveLineDeeper : FmTeamInstructionOption.DefensiveLineStandard));
            SetTi(g, FmTeamInstruction.DefensiveLineBehaviour,
                prof.CbPace >= 12.5 ? FmTeamInstructionOption.HoldLine : FmTeamInstructionOption.DefensiveLineSecondaryStandard);
            SetTi(g, FmTeamInstruction.PressingTrigger,
                prof.XiPhysicalPress >= 13.5 ? FmTeamInstructionOption.PressingIntensityHigher
                    : (prof.XiPhysicalPress < 10.5 ? FmTeamInstructionOption.PressingIntensityLower : FmTeamInstructionOption.PressingIntensityNone));
            SetTi(g, FmTeamInstruction.DefensiveTransition,
                prof.XiPhysicalPress >= 12.5 ? FmTeamInstructionOption.DefenceTransitionCounterpress : FmTeamInstructionOption.DefenceTransitionRegroup);
            SetTi(g, FmTeamInstruction.Tackling,
                prof.XiTackling >= 13.0 ? FmTeamInstructionOption.GetStuckIn : FmTeamInstructionOption.TacklingNone);

            SetTi(g, FmTeamInstruction.PassingDirectness,
                prof.XiTech >= 13.5 ? FmTeamInstructionOption.PassingStyleShorter
                    : (prof.XiTech < 10.5 ? FmTeamInstructionOption.PassingStyleMoreDirect : FmTeamInstructionOption.PassingDirectnessNone));
            SetTi(g, FmTeamInstruction.Tempo,
                prof.XiPhysicalPress >= 12.5 ? FmTeamInstructionOption.HigherTempo : FmTeamInstructionOption.TempoNone);
            SetTi(g, FmTeamInstruction.AttackingTransition,
                (prof.FwdPace >= 12.5 || prof.XiTech < 11.5) ? FmTeamInstructionOption.AttackTransitionCounter : FmTeamInstructionOption.AttackingTransitionNone);
            SetTi(g, FmTeamInstruction.TeamWidth,
                prof.WideSlotCount == 0 ? FmTeamInstructionOption.SetupWiderInPossession : FmTeamInstructionOption.TeamWidthNone);
            SetTi(g, FmTeamInstruction.CreativeFreedom,
                prof.XiTech >= 14.0 ? FmTeamInstructionOption.BeMoreExpressive
                    : (prof.XiTech < 11.0 ? FmTeamInstructionOption.BeMoreDisciplined : FmTeamInstructionOption.CreativeFreedomNone));
            SetTi(g, FmTeamInstruction.BuildUpStrategy,
                prof.XiTech >= 13.5 ? FmTeamInstructionOption.PlayThroughPress
                    : (prof.XiTech < 11.0 ? FmTeamInstructionOption.BypassPress : FmTeamInstructionOption.BuildUpStrategyNone));
            SetTi(g, FmTeamInstruction.Dribbling,
                prof.XiDribbling >= 13.5 ? FmTeamInstructionOption.RunAtDefence : FmTeamInstructionOption.DribblingNone);
            SetTi(g, FmTeamInstruction.PassReception,
                prof.FwdPace >= 13.0 ? FmTeamInstructionOption.PassingReceptionIntoSpace : FmTeamInstructionOption.PassReceptionNone);
            SetTi(g, FmTeamInstruction.Patience,
                prof.XiTech >= 13.5 ? FmTeamInstructionOption.WorkBallIntoBox : FmTeamInstructionOption.PatienceNone);
            SetTi(g, FmTeamInstruction.CrossingStyle,
                (prof.FwdAerial >= 13.5 && prof.FwdAerial > prof.FwdPace + 1.0)
                    ? FmTeamInstructionOption.WhippedCrosses
                    : (prof.FwdPace >= 12.5 ? FmTeamInstructionOption.LowCrosses : FmTeamInstructionOption.CrossingNone));
        }

        private static void SetTi(Genome g, FmTeamInstruction axis, FmTeamInstructionOption opt)
        {
            for (int i = 0; i < EvolvedTiAxes.Length; i++)
            {
                if (EvolvedTiAxes[i] != axis) continue;
                var dom = TiDomain[axis];
                for (int j = 0; j < dom.Length; j++)
                {
                    if (dom[j] == opt) { g.TiIdx[i] = j; return; }
                }
            }
        }

        private static FmTeamInstructionOption GetTi(Genome g, int axisIndex)
        {
            var dom = TiDomain[EvolvedTiAxes[axisIndex]];
            int idx = Math.Max(0, Math.Min(dom.Length - 1, g.TiIdx[axisIndex]));
            return dom[idx];
        }

        private static int FindAxisIndex(FmTeamInstruction axis)
        {
            for (int i = 0; i < EvolvedTiAxes.Length; i++)
                if (EvolvedTiAxes[i] == axis) return i;
            return -1;
        }

        private static Genome TournamentSelect(List<Genome> pop, Random rng)
        {
            Genome best = pop[rng.Next(pop.Count)];
            for (int k = 0; k < 2; k++)
            {
                var cand = pop[rng.Next(pop.Count)];
                if (cand.TotalScore > best.TotalScore) best = cand;
            }
            return best;
        }

        private static Genome Crossover(Genome a, Genome b, Random rng)
        {
            var child = a.Clone();
            // Always keep A's formation & player assignment coherent; inherit TIs/mentality and same-position roles from B
            if (rng.NextDouble() < 0.5) child.Mentality = b.Mentality;
            for (int i = 0; i < 16; i++)
            {
                if (rng.NextDouble() < 0.5)
                    child.TiIdx[i] = b.TiIdx[i];
            }
            for (int s = 0; s < 11; s++)
            {
                if (a.Pair.Ip.Slots[s] == b.Pair.Ip.Slots[s] && rng.NextDouble() < 0.4)
                    child.IpRoleIdx[s] = b.IpRoleIdx[s];
                if (a.Pair.Oop.Slots[s] == b.Pair.Oop.Slots[s] && rng.NextDouble() < 0.4)
                    child.OopRoleIdx[s] = b.OopRoleIdx[s];
            }
            return child;
        }

        private static void Mutate(Genome g, FastRoleCache cache, Random rng)
        {
            // 1. Role mutation (IP or OOP)
            int s = rng.Next(11);
            if (rng.NextDouble() < 0.65)
            {
                var ipRoles = RoleWeightCatalog.GetLegalIpRoles(g.Pair.Ip.Slots[s]);
                if (ipRoles.Count > 1) g.IpRoleIdx[s] = rng.Next(ipRoles.Count);
            }
            if (rng.NextDouble() < 0.55)
            {
                var oopRoles = RoleWeightCatalog.GetLegalOopRoles(g.Pair.Oop.Slots[s]);
                if (oopRoles.Count > 1) g.OopRoleIdx[s] = rng.Next(oopRoles.Count);
            }

            // 2. Team Instruction or Mentality mutation
            if (rng.NextDouble() < 0.70)
            {
                int ax = rng.Next(16);
                var dom = TiDomain[EvolvedTiAxes[ax]];
                g.TiIdx[ax] = rng.Next(dom.Length);
            }
            if (rng.NextDouble() < 0.25)
            {
                g.Mentality = AllowedMentalities[rng.Next(AllowedMentalities.Length)];
            }

            // 3. Occasional player swap or benched-star insertion with role repair
            if (rng.NextDouble() < 0.22 && cache.OutCount > 10)
            {
                int slotA = 1 + rng.Next(10);
                if (rng.NextDouble() < 0.5)
                {
                    int slotB = 1 + rng.Next(10);
                    if (slotA != slotB)
                    {
                        int tmp = g.PlayerIdx[slotA];
                        g.PlayerIdx[slotA] = g.PlayerIdx[slotB];
                        g.PlayerIdx[slotB] = tmp;
                        RepairSlotRoles(g, slotA, cache);
                        RepairSlotRoles(g, slotB, cache);
                    }
                }
                else
                {
                    // Try swapping in a currently benched outfielder
                    int candPi = cache.OutStart + rng.Next(cache.OutCount);
                    bool alreadyIn = false;
                    for (int i = 1; i <= 10; i++)
                        if (g.PlayerIdx[i] == candPi) { alreadyIn = true; break; }
                    if (!alreadyIn)
                    {
                        g.PlayerIdx[slotA] = candPi;
                        RepairSlotRoles(g, slotA, cache);
                    }
                }
            }
        }

        private static void RepairSlotRoles(Genome g, int slot, FastRoleCache cache)
        {
            int pi = g.PlayerIdx[slot];
            g.IpRoleIdx[slot] = ArgMax(cache.IpScores[pi][(int)g.Pair.Ip.Slots[slot]]);
            g.OopRoleIdx[slot] = ArgMax(cache.OopScores[pi][(int)g.Pair.Oop.Slots[slot]]);
        }

        private static void LocalPolish(Genome g, FastRoleCache cache, int trackedStars)
        {
            EvaluateGenome(g, cache, trackedStars);

            // Greedy 1-step polish over all 11 IP roles and OOP roles
            for (int s = 0; s < 11; s++)
            {
                var ipRoles = RoleWeightCatalog.GetLegalIpRoles(g.Pair.Ip.Slots[s]);
                int bestR = g.IpRoleIdx[s];
                double bestScore = g.TotalScore;
                for (int r = 0; r < ipRoles.Count; r++)
                {
                    if (r == bestR) continue;
                    g.IpRoleIdx[s] = r;
                    EvaluateGenome(g, cache, trackedStars);
                    if (g.TotalScore > bestScore + 1e-6)
                    {
                        bestScore = g.TotalScore;
                        bestR = r;
                    }
                }
                g.IpRoleIdx[s] = bestR;

                var oopRoles = RoleWeightCatalog.GetLegalOopRoles(g.Pair.Oop.Slots[s]);
                int bestO = g.OopRoleIdx[s];
                for (int r = 0; r < oopRoles.Count; r++)
                {
                    if (r == bestO) continue;
                    g.OopRoleIdx[s] = r;
                    EvaluateGenome(g, cache, trackedStars);
                    if (g.TotalScore > bestScore + 1e-6)
                    {
                        bestScore = g.TotalScore;
                        bestO = r;
                    }
                }
                g.OopRoleIdx[s] = bestO;
            }

            // Greedy 1-step polish over Mentality and all 16 TIs
            FmMentality bestM = g.Mentality;
            EvaluateGenome(g, cache, trackedStars);
            double curBest = g.TotalScore;
            for (int m = 0; m < AllowedMentalities.Length; m++)
            {
                g.Mentality = AllowedMentalities[m];
                EvaluateGenome(g, cache, trackedStars);
                if (g.TotalScore > curBest + 1e-6)
                {
                    curBest = g.TotalScore;
                    bestM = AllowedMentalities[m];
                }
            }
            g.Mentality = bestM;

            for (int ax = 0; ax < 16; ax++)
            {
                var dom = TiDomain[EvolvedTiAxes[ax]];
                int bestOpt = g.TiIdx[ax];
                for (int j = 0; j < dom.Length; j++)
                {
                    if (j == bestOpt) continue;
                    g.TiIdx[ax] = j;
                    EvaluateGenome(g, cache, trackedStars);
                    if (g.TotalScore > curBest + 1e-6)
                    {
                        curBest = g.TotalScore;
                        bestOpt = j;
                    }
                }
                g.TiIdx[ax] = bestOpt;
            }

            EvaluateGenome(g, cache, trackedStars);
        }

        private readonly struct SquadProfile
        {
            public readonly double CbPace;
            public readonly double XiPhysicalPress;
            public readonly double XiTech;
            public readonly double XiTackling;
            public readonly double XiDribbling;
            public readonly double FwdAerial;
            public readonly double FwdPace;
            public readonly double OverallTier;
            public readonly int WideSlotCount;

            public SquadProfile(double cbPace, double xiPhys, double xiTech, double xiTack, double xiDrib, double fwdAir, double fwdPace, double tier, int wideSlots)
            {
                CbPace = cbPace; XiPhysicalPress = xiPhys; XiTech = xiTech; XiTackling = xiTack;
                XiDribbling = xiDrib; FwdAerial = fwdAir; FwdPace = fwdPace; OverallTier = tier; WideSlotCount = wideSlots;
            }
        }

        private static SquadProfile ComputeSquadProfile(Genome g, FastRoleCache cache)
        {
            double cbPaceSum = 0; int cbN = 0;
            double physSum = 0, techSum = 0, tackSum = 0;
            double dribSum = 0; int dribN = 0;
            double fwdAirSum = 0, fwdPaceSum = 0; int fwdN = 0;
            int wideSlots = 0;

            for (int s = 1; s <= 10; s++)
            {
                var a = cache.PoolPlayers[g.PlayerIdx[s]].Source.Attrs;
                var oopPos = g.Pair.Oop.Slots[s];
                var ipPos = g.Pair.Ip.Slots[s];
                var ipCoord = FormationCatalog.GetCoord(ipPos);

                if (oopPos == FmPositionId.DCL || oopPos == FmPositionId.DC || oopPos == FmPositionId.DCR)
                {
                    cbPaceSum += (a.Pace + a.Acceleration) * 0.5;
                    cbN++;
                }

                physSum += (a.Stamina + a.WorkRate + a.Pace + a.Acceleration + a.Anticipation) / 5.0;
                techSum += (a.Passing + a.FirstTouch + a.Vision + a.Technique + a.Decisions) / 5.0;
                tackSum += (a.Tackling + a.Aggression + a.Bravery) / 3.0;

                if (ipCoord.Row >= 3)
                {
                    dribSum += (a.Dribbling + a.Agility + a.Flair) / 3.0;
                    dribN++;
                }
                if (ipCoord.Row >= 4 && (ipCoord.Col >= 1 && ipCoord.Col <= 3))
                {
                    fwdAirSum += (a.JumpingReach + a.Heading) * 0.5;
                    fwdPaceSum += (a.Pace + a.Acceleration + a.OffTheBall) / 3.0;
                    fwdN++;
                }
                if ((ipCoord.Col == 0 || ipCoord.Col == 4) && ipCoord.Row >= 3)
                    wideSlots++;
            }

            double cbPace = cbN > 0 ? cbPaceSum / cbN : 11.0;
            double xiPhys = physSum / 10.0;
            double xiTech = techSum / 10.0;
            double xiTack = tackSum / 10.0;
            double xiDrib = dribN > 0 ? dribSum / dribN : xiTech;
            double fwdAir = fwdN > 0 ? fwdAirSum / fwdN : 11.0;
            double fwdPace = fwdN > 0 ? fwdPaceSum / fwdN : xiPhys;
            double tier = (xiPhys + xiTech) * 0.5;

            return new SquadProfile(cbPace, xiPhys, xiTech, xiTack, xiDrib, fwdAir, fwdPace, tier, wideSlots);
        }

        private static bool IsLowIpFamiliarity(SquadPlayer p, FmPositionId ipPos)
        {
            int fam = p.GetFamiliarity(ipPos);
            return PlayerEvaluator.IsCriticalAttackPos(ipPos) ? fam < 16 : fam < 12;
        }

        // Empirical team-wide compounding penalty (Tests 050-057): 1 makeshift is fine, 3+ risks systemic drop
        private static double ComputeLowFamCompoundPenalty(int lowFamCount)
        {
            if (lowFamCount <= 1) return 0.0;
            if (lowFamCount == 2) return 1.5;
            int excess = lowFamCount - 1;
            return excess * excess * 1.6;
        }

        private static void EvaluateGenome(Genome g, FastRoleCache cache, int trackedStars)
        {
            // 1. Starter Effective Ability (45%)
            double weightedEff = 0.0;
            double weightSum = 0.0;
            double minStarterBest = double.MaxValue;

            int restDefenseCount = 0;
            int creatorCount = 0;
            int boxThreatCount = 0;
            int poacherCount = 0;
            int ipCbCount = 0;
            int lowFamCount = 0;
            bool hasOverlappingCb = false;
            bool leftWidth = false;
            bool rightWidth = false;
            int aggressivePressers = 0;
            int coverOrScreeners = 0;
            int[] laneCount = new int[5];

            for (int s = 0; s < 11; s++)
            {
                int pi = g.PlayerIdx[s];
                var ev = cache.PoolPlayers[pi];
                var ipPos = g.Pair.Ip.Slots[s];
                var oopPos = g.Pair.Oop.Slots[s];
                int ipPosI = (int)ipPos;
                int oopPosI = (int)oopPos;

                var ipRoles = RoleWeightCatalog.GetLegalIpRoles(ipPos);
                var oopRoles = RoleWeightCatalog.GetLegalOopRoles(oopPos);
                int ipRi = Math.Max(0, Math.Min(ipRoles.Count - 1, g.IpRoleIdx[s]));
                int oopRi = Math.Max(0, Math.Min(oopRoles.Count - 1, g.OopRoleIdx[s]));

                double ipEff = cache.IpScores[pi][ipPosI][ipRi];
                double oopEff = cache.OopScores[pi][oopPosI][oopRi];
                double combined = cache.IpWeight * ipEff + cache.OopWeight * oopEff;

                double w = (s > 0 && ev.IntrinsicRank <= 3) ? 1.25 : 1.00;
                weightedEff += combined * w;
                weightSum += w;

                if (s > 0)
                {
                    if (ev.BestScore < minStarterBest) minStarterBest = ev.BestScore;
                    if (cache.UseMetaEngine && IsLowIpFamiliarity(ev.Source, ipPos)) lowFamCount++;

                    var ipMeta = RoleWeightCatalog.GetIpMeta(ipRoles[ipRi]);
                    var oopMeta = RoleWeightCatalog.GetOopMeta(oopRoles[oopRi]);
                    var ipCoord = FormationCatalog.GetCoord(ipPos);

                    if (ipPos == FmPositionId.DCL || ipPos == FmPositionId.DC || ipPos == FmPositionId.DCR) ipCbCount++;
                    if (ipRoles[ipRi] == FmIpRole.OverlappingCentreBack) hasOverlappingCb = true;

                    if (ipMeta.IsRestDefense) restDefenseCount++;
                    if (ipMeta.IsCreator) creatorCount++;
                    if (ipMeta.IsBoxThreat) boxThreatCount++;
                    if (ipRoles[ipRi] == FmIpRole.Poacher) poacherCount++;

                    if (ipCoord.Col == 0 && (ipCoord.Row >= 3 || ipMeta.ProvidesWidth)) leftWidth = true;
                    if (ipCoord.Col == 4 && (ipCoord.Row >= 3 || ipMeta.ProvidesWidth)) rightWidth = true;

                    // 5-lane attacking occupancy (all non-CB or forward-pushing roles)
                    if (!ipMeta.IsRestDefense || ipCoord.Row >= 2)
                    {
                        int lane = ipCoord.Col;
                        if (ipCoord.Col <= 1) lane += (ipMeta.LaneOffset < 0 ? 1 : (ipMeta.LaneOffset > 0 ? -1 : 0));
                        else if (ipCoord.Col >= 3) lane += (ipMeta.LaneOffset < 0 ? -1 : (ipMeta.LaneOffset > 0 ? 1 : 0));
                        lane = Math.Max(0, Math.Min(4, lane));
                        laneCount[lane]++;
                    }

                    if (oopMeta.IsAggressivePresser) aggressivePressers++;
                    if (oopMeta.IsCoverOrScreen) coverOrScreeners++;
                }
            }

            double starterEffScore = Clamp100(weightedEff / weightSum);

            // 2. Star Preservation Score (15%)
            double starPres = 100.0;
            for (int oi = 0; oi < trackedStars; oi++)
            {
                int targetPi = cache.OutStart + oi;
                bool isStarting = false;
                for (int s = 1; s <= 10; s++)
                    if (g.PlayerIdx[s] == targetPi) { isStarting = true; break; }

                if (!isStarting)
                {
                    var st = cache.PoolPlayers[targetPi];
                    double gap = Math.Max(0.0, st.BestScore - minStarterBest);
                    starPres -= (11 - st.IntrinsicRank) * 2.2 + gap * 1.4;
                }
            }
            starPres = Clamp100(starPres);

            // 3. Tactical Structure & Role Synergy (25%)
            // Base 40 + max positive bonuses (14+12+7+8+7+6+5 = 59) = 99.0 -> never saturates at 100
            double syn = 40.0;

            // Rest defense
            if (restDefenseCount >= 3 && restDefenseCount <= 5) syn += 14.0;
            else if (restDefenseCount == 2) syn -= 16.0;
            else if (restDefenseCount <= 1) syn -= 32.0;
            else syn -= 6.0;

            // 5-lane attacking coverage & anti-crowding
            int coveredLanes = 0;
            int crowdedLanes = 0;
            for (int l = 0; l < 5; l++)
            {
                if (laneCount[l] >= 1) coveredLanes++;
                if (laneCount[l] >= 3) crowdedLanes++;
            }
            if (coveredLanes == 5) syn += 12.0;
            else if (coveredLanes == 4) syn += 8.0;
            else if (coveredLanes == 3) syn += 2.0;
            else syn -= 12.0;
            syn -= crowdedLanes * 7.0;

            // Creator / Finisher / Width complementarity
            if (creatorCount >= 1 && creatorCount <= 3) syn += 7.0;
            else if (creatorCount == 0) syn -= 10.0;
            else syn -= 8.0;

            if (boxThreatCount >= 2 && boxThreatCount <= 5) syn += 8.0;
            else if (boxThreatCount == 1) syn -= 4.0;
            else syn -= 18.0;

            if (leftWidth && rightWidth) syn += 7.0;
            else if (leftWidth || rightWidth) syn -= 5.0;
            else syn -= 12.0;

            if (poacherCount >= 2 && creatorCount == 0) syn -= 8.0;
            if (hasOverlappingCb && ipCbCount < 3) syn -= 14.0; // Overlapping CB only belongs in 3-CB/5-back systems!

            // OOP press/cover balance
            if (aggressivePressers >= 1 && coverOrScreeners >= 1) syn += 6.0;
            else if (aggressivePressers == 0 && coverOrScreeners == 0) syn -= 3.0;

            // GK OOP alignment with Defensive Line
            var defLineOpt = GetTi(g, FindAxisIndex(FmTeamInstruction.DefensiveLine));
            var gkOopRole = RoleWeightCatalog.GetLegalOopRoles(FmPositionId.GK)[Math.Max(0, Math.Min(2, g.OopRoleIdx[0]))];
            var gkOopMeta = RoleWeightCatalog.GetOopMeta(gkOopRole);
            bool highDefLine = defLineOpt == FmTeamInstructionOption.DefensiveLineHigherDefensiveLine ||
                               defLineOpt == FmTeamInstructionOption.DefensiveLineMuchHigher;
            bool deepDefLine = defLineOpt == FmTeamInstructionOption.DefensiveLineDeeper ||
                               defLineOpt == FmTeamInstructionOption.DefensiveLineMuchDeeper;
            if (highDefLine && gkOopMeta.IsSweeperGk) syn += 5.0;
            else if (highDefLine && gkOopMeta.IsLineGk) syn -= 6.0;
            else if (deepDefLine && (gkOopMeta.IsLineGk || !gkOopMeta.IsSweeperGk)) syn += 3.0;

            // Transition fluidity prior & empirical team-wide low-familiarity compounding guard
            syn -= g.Pair.TotalSlotDistance * 0.25;
            if (cache.UseMetaEngine)
                syn -= ComputeLowFamCompoundPenalty(lowFamCount);
            syn = Clamp100(syn);

            // 4. Squad-to-Team-Instruction Fit & FM27 Match-Engine Win Alignment (15%)
            double tiFit = EvaluateTiFit(g, cache);

            g.StarterEffScore = starterEffScore;
            g.StarPreservationScore = starPres;
            g.StructureSynergyScore = syn;
            g.TiFitScore = tiFit;
            g.TotalScore = 0.45 * starterEffScore + 0.15 * starPres + 0.25 * syn + 0.15 * tiFit;
        }

        private static double EvaluateTiFit(Genome g, FastRoleCache cache)
        {
            var prof = ComputeSquadProfile(g, cache);
            // Accumulate signed delta across Mentality + all 16 TIs, then scale cleanly into [0, 98]
            // so even elite squads keep live gradients on every single TI axis (no Clamp100 saturation!).
            double delta = 0.0;

            var loe = GetTi(g, 0);
            var defLine = GetTi(g, 1);
            var defBehav = GetTi(g, 2);
            var press = GetTi(g, 3);
            var defTrans = GetTi(g, 4);
            var tack = GetTi(g, 5);
            var passing = GetTi(g, 6);
            var tempo = GetTi(g, 7);
            var atkTrans = GetTi(g, 8);
            var width = GetTi(g, 9);
            var freedom = GetTi(g, 10);
            var buildUp = GetTi(g, 11);
            var drib = GetTi(g, 12);
            var reception = GetTi(g, 13);
            var patience = GetTi(g, 14);
            var crossing = GetTi(g, 15);

            // Mentality fit
            if (prof.OverallTier >= 14.0)
            {
                if (g.Mentality == FmMentality.Positive) delta += 9.0;
                else if (g.Mentality == FmMentality.Attacking) delta += 8.5;
                else if (g.Mentality == FmMentality.Balanced) delta += 1.0;
                else if (g.Mentality == FmMentality.Cautious) delta -= 5.0;
                else delta -= 12.0;
            }
            else if (prof.OverallTier >= 11.0)
            {
                if (g.Mentality == FmMentality.Positive) delta += 7.0;
                else if (g.Mentality == FmMentality.Balanced) delta += 6.0;
                else if (g.Mentality == FmMentality.Defensive) delta -= 7.0;
            }
            else
            {
                if (g.Mentality == FmMentality.Balanced) delta += 6.0;
                else if (g.Mentality == FmMentality.Cautious || g.Mentality == FmMentality.Positive) delta += 4.5;
                else if (g.Mentality == FmMentality.Attacking) delta -= 7.0;
            }

            // Defensive Line vs CB Pace (critical anti-suicide rule!)
            if (prof.CbPace >= 13.0)
            {
                if (defLine == FmTeamInstructionOption.DefensiveLineHigherDefensiveLine) delta += 8.5;
                else if (defLine == FmTeamInstructionOption.DefensiveLineMuchHigher && prof.CbPace >= 14.5) delta += 8.0;
                else if (defLine == FmTeamInstructionOption.DefensiveLineStandard) delta += 2.0;
                else if (defLine == FmTeamInstructionOption.DefensiveLineMuchDeeper) delta -= 9.0;
            }
            else if (prof.CbPace < 10.5)
            {
                if (defLine == FmTeamInstructionOption.DefensiveLineMuchHigher) delta -= 18.0;
                else if (defLine == FmTeamInstructionOption.DefensiveLineHigherDefensiveLine) delta -= 10.0;
                else if (defLine == FmTeamInstructionOption.DefensiveLineStandard || defLine == FmTeamInstructionOption.DefensiveLineDeeper) delta += 7.0;
            }
            else
            {
                if (defLine == FmTeamInstructionOption.DefensiveLineStandard || defLine == FmTeamInstructionOption.DefensiveLineHigherDefensiveLine) delta += 4.0;
                else if (defLine == FmTeamInstructionOption.DefensiveLineMuchHigher) delta -= 6.0;
            }

            // Line of Engagement + Pressing + Counterpress vs XI Physical Press
            if (prof.XiPhysicalPress >= 13.5)
            {
                if (loe == FmTeamInstructionOption.LineOfEngagementHigh) delta += 8.0;
                else if (loe == FmTeamInstructionOption.LineOfEngagementLow) delta -= 7.0;

                if (press == FmTeamInstructionOption.PressingIntensityHigher || press == FmTeamInstructionOption.PressingIntensityMuchHigher) delta += 7.5;
                else if (press == FmTeamInstructionOption.PressingIntensityMuchLower) delta -= 8.0;

                if (defTrans == FmTeamInstructionOption.DefenceTransitionCounterpress) delta += 9.0;
                else if (defTrans == FmTeamInstructionOption.DefenceTransitionRegroup) delta -= 6.0;
            }
            else if (prof.XiPhysicalPress < 10.5)
            {
                if (loe == FmTeamInstructionOption.LineOfEngagementHigh) delta -= 8.0;
                else delta += 4.0;

                if (press == FmTeamInstructionOption.PressingIntensityMuchHigher) delta -= 16.0;
                else if (press == FmTeamInstructionOption.PressingIntensityHigher) delta -= 8.0;
                else delta += 5.0;

                if (defTrans == FmTeamInstructionOption.DefenceTransitionCounterpress) delta -= 7.0;
                else delta += 4.0;
            }
            else
            {
                if (defTrans == FmTeamInstructionOption.DefenceTransitionCounterpress && prof.XiPhysicalPress >= 12.0) delta += 4.5;
                if (press == FmTeamInstructionOption.PressingIntensityNone || press == FmTeamInstructionOption.PressingIntensityHigher) delta += 3.0;
            }

            // Compactness check: avoid huge gap between High LOE and Deep DefLine, or HoldLine with slow CBs
            if (loe == FmTeamInstructionOption.LineOfEngagementHigh &&
                (defLine == FmTeamInstructionOption.DefensiveLineDeeper || defLine == FmTeamInstructionOption.DefensiveLineMuchDeeper))
                delta -= 9.0;
            if (defBehav == FmTeamInstructionOption.HoldLine && prof.CbPace < 10.5) delta -= 6.0;
            else if (defBehav == FmTeamInstructionOption.HoldLine && prof.CbPace >= 12.5) delta += 3.5;
            else if (defBehav == FmTeamInstructionOption.DropOff && defLine == FmTeamInstructionOption.DefensiveLineMuchHigher) delta -= 6.0;

            // Tackling
            if (tack == FmTeamInstructionOption.GetStuckIn && prof.XiTackling >= 13.0) delta += 3.0;
            else if (tack == FmTeamInstructionOption.GetStuckIn && prof.XiTackling < 10.0) delta -= 4.0;

            // Technical build-up / passing / creative freedom (anti-suicide for semi-pro squads!)
            if (prof.XiTech >= 13.5)
            {
                if (buildUp == FmTeamInstructionOption.PlayThroughPress) delta += 5.5;
                if (freedom == FmTeamInstructionOption.BeMoreExpressive) delta += 4.5;
                if (passing == FmTeamInstructionOption.PassingStyleShorter || passing == FmTeamInstructionOption.PassingDirectnessNone) delta += 4.5;
                if (patience == FmTeamInstructionOption.WorkBallIntoBox) delta += 3.5;
            }
            else if (prof.XiTech < 10.8)
            {
                if (buildUp == FmTeamInstructionOption.PlayThroughPress) delta -= 12.0;
                else if (buildUp == FmTeamInstructionOption.BypassPress || buildUp == FmTeamInstructionOption.BuildUpStrategyNone) delta += 5.0;

                if (freedom == FmTeamInstructionOption.BeMoreExpressive) delta -= 10.0;
                else if (freedom == FmTeamInstructionOption.BeMoreDisciplined) delta += 5.0;

                if (passing == FmTeamInstructionOption.PassingStyleMuchShorter) delta -= 8.0;
                else if (passing == FmTeamInstructionOption.PassingStyleMoreDirect || passing == FmTeamInstructionOption.PassingDirectnessNone) delta += 4.0;
            }

            // Tempo & Counter
            if (tempo == FmTeamInstructionOption.HigherTempo && prof.XiPhysicalPress >= 12.0) delta += 4.5;
            else if (tempo == FmTeamInstructionOption.MuchHigherTempo && prof.XiTech < 11.5) delta -= 5.0;
            if (atkTrans == FmTeamInstructionOption.AttackTransitionCounter && prof.FwdPace >= 12.0) delta += 4.0;

            // Width vs formation shape
            if (prof.WideSlotCount == 0 && (width == FmTeamInstructionOption.SetupWiderInPossession || width == FmTeamInstructionOption.TeamWidthNone)) delta += 3.5;
            else if (prof.WideSlotCount == 0 && width == FmTeamInstructionOption.SetupMuchNarrowerInPossession) delta -= 5.0;

            // Dribbling, PassReception, CrossingStyle
            if (drib == FmTeamInstructionOption.RunAtDefence && prof.XiDribbling >= 13.5) delta += 3.5;
            else if (drib == FmTeamInstructionOption.RunAtDefence && prof.XiDribbling < 10.0) delta -= 4.0;

            if (reception == FmTeamInstructionOption.PassingReceptionIntoSpace && prof.FwdPace >= 13.0) delta += 4.0;
            else if (reception == FmTeamInstructionOption.PassingReceptionIntoFeet && prof.XiTech >= 13.5) delta += 3.5;

            if (prof.FwdAerial >= 13.5 && prof.FwdAerial > prof.FwdPace + 1.0)
            {
                if (crossing == FmTeamInstructionOption.FloatCrosses || crossing == FmTeamInstructionOption.WhippedCrosses) delta += 4.0;
                else if (crossing == FmTeamInstructionOption.LowCrosses) delta -= 3.0;
            }
            else if (prof.FwdPace >= 12.5)
            {
                if (crossing == FmTeamInstructionOption.LowCrosses || crossing == FmTeamInstructionOption.WhippedCrosses) delta += 3.5;
            }

            // Max theoretical delta ~ +82 -> 50 + 82 * 0.55 = 95.1 (never hits 100 clamp!)
            return Clamp100(50.0 + delta * 0.55);
        }

        private static EvolvedTactic MaterializeTactic(int rank, Genome g, FastRoleCache cache, int trackedStars)
        {
            var slots = new EvolvedSlot[11];
            double effSum = 0.0;
            int youthCount = 0;
            int lowFamCount = 0;
            var starterUidSet = new HashSet<int>();

            for (int s = 0; s < 11; s++)
            {
                int pi = g.PlayerIdx[s];
                var ev = cache.PoolPlayers[pi];
                var ipPos = g.Pair.Ip.Slots[s];
                var oopPos = g.Pair.Oop.Slots[s];
                var ipRoles = RoleWeightCatalog.GetLegalIpRoles(ipPos);
                var oopRoles = RoleWeightCatalog.GetLegalOopRoles(oopPos);
                int ipRi = Math.Max(0, Math.Min(ipRoles.Count - 1, g.IpRoleIdx[s]));
                int oopRi = Math.Max(0, Math.Min(oopRoles.Count - 1, g.OopRoleIdx[s]));

                double ipEff = cache.IpScores[pi][(int)ipPos][ipRi];
                double oopEff = cache.OopScores[pi][(int)oopPos][oopRi];
                double comb = cache.IpWeight * ipEff + cache.OopWeight * oopEff;
                effSum += comb;

                if (ev.Source.Tier != SquadTier.FirstTeam) youthCount++;
                starterUidSet.Add(ev.Source.PersonUid);
                if (s > 0 && IsLowIpFamiliarity(ev.Source, ipPos)) lowFamCount++;

                var a = ev.Source.Attrs;
                string attrsTag = s == 0
                    ? $"反{a.Reflexes}/手{a.Handling}/制{a.AerialReach}"
                    : $"{a.Pace}/{a.Acceleration}/{a.Stamina}/{a.JumpingReach}";

                slots[s] = new EvolvedSlot
                {
                    SlotIndex = s,
                    PlayerUid = ev.Source.PersonUid,
                    PlayerName = ev.Source.Name,
                    PlayerTier = ev.Source.Tier,
                    IpPos = ipPos,
                    OopPos = oopPos,
                    IpRole = ipRoles[ipRi],
                    OopRole = oopRoles[oopRi],
                    IpEff = Math.Round(ipEff, 1),
                    OopEff = Math.Round(oopEff, 1),
                    CombinedEff = Math.Round(comb, 1),
                    IpFamiliarity = ev.Source.GetFamiliarity(ipPos),
                    OopFamiliarity = ev.Source.GetFamiliarity(oopPos),
                    MetaAttrsTag = attrsTag
                };
            }

            var tiPlan = new TeamInstructionPlan { Mentality = g.Mentality };
            for (int i = 0; i < 16; i++)
                tiPlan.Options[EvolvedTiAxes[i]] = GetTi(g, i);

            // Benched top-10 stars diagnostics
            int starsOnPitch = 0;
            var benchedStars = new List<BenchedStarInfo>();
            for (int oi = 0; oi < trackedStars; oi++)
            {
                var ev = cache.PoolPlayers[cache.OutStart + oi];
                if (starterUidSet.Contains(ev.Source.PersonUid))
                {
                    starsOnPitch++;
                }
                else
                {
                    benchedStars.Add(new BenchedStarInfo
                    {
                        PlayerUid = ev.Source.PersonUid,
                        Name = ev.Source.Name,
                        Tier = ev.Source.Tier,
                        IntrinsicRank = ev.IntrinsicRank,
                        BestScore = Math.Round(ev.BestScore, 1),
                        Reason = $"Rotated to preserve {g.Pair.Oop.DisplayName} defensive balance & slot fit (best pos: {ev.BestPosition})"
                    });
                }
            }

            // Top 2 recruitment gaps: weakest 2 starter slots vs top-starter benchmark
            double topBench = slots.Max(x => x.CombinedEff);
            var gaps = slots
                .OrderBy(x => x.CombinedEff)
                .Take(2)
                .Select(x =>
                {
                    string hint = "";
                    if (x.SlotIndex > 0 && cache.UidToIdx.TryGetValue(x.PlayerUid, out int pi))
                    {
                        var a = cache.PoolPlayers[pi].Source.Attrs;
                        if (a.Pace <= 11 || a.Acceleration <= 11) hint = " [双速短板]";
                        else if (a.Stamina <= 11) hint = " [耐力短板]";
                        else if (a.JumpingReach <= 10) hint = " [弹跳短板]";
                    }
                    return new RecruitmentGap
                    {
                        TargetPos = x.IpPos,
                        ProfileSummary = $"{x.IpPos} ({RoleWeightCatalog.GetIpMeta(x.IpRole).ShortName} / {RoleWeightCatalog.GetOopMeta(x.OopRole).ShortName}){hint}",
                        CurrentWeakestScore = x.CombinedEff,
                        EstimatedGain = Math.Round(Math.Max(0.0, topBench - x.CombinedEff) * 0.09, 1)
                    };
                })
                .ToList();

            string modeTag = cache.UseMetaEngine ? "Meta" : "Classic";
            return new EvolvedTactic
            {
                Rank = rank,
                IpFormation = g.Pair.Ip.Id,
                OopFormation = g.Pair.Oop.Id,
                Slots = slots,
                Instructions = tiPlan,
                TotalScore = Math.Round(g.TotalScore, 2),
                StarterEffScore = Math.Round(g.StarterEffScore, 1),
                StarPreservationScore = Math.Round(g.StarPreservationScore, 1),
                StructureSynergyScore = Math.Round(g.StructureSynergyScore, 1),
                TiFitScore = Math.Round(g.TiFitScore, 1),
                AvgStarterFitPct = Math.Round(effSum / 11.0, 1),
                StarsOnPitch = starsOnPitch,
                TotalTrackedStars = trackedStars,
                YouthPromotedCount = youthCount,
                UsedMetaEngine = cache.UseMetaEngine,
                LowFamiliarityCount = lowFamCount,
                BenchedStars = benchedStars,
                RecruitmentGaps = gaps,
                SummaryLine = $"[{modeTag}] IP:{g.Pair.Ip.DisplayName} | OOP:{g.Pair.Oop.DisplayName} | Score:{g.TotalScore:F1} | Stars:{starsOnPitch}/{trackedStars}"
            };
        }

        private static int ArgMax(double[] arr)
        {
            int best = 0;
            double max = arr.Length > 0 ? arr[0] : 0.0;
            for (int i = 1; i < arr.Length; i++)
            {
                if (arr[i] > max) { max = arr[i]; best = i; }
            }
            return best;
        }

        private static double Clamp100(double v) => v < 0.0 ? 0.0 : (v > 100.0 ? 100.0 : v);
    }
}
