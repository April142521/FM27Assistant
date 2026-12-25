using System;
using System.Collections.Generic;

namespace FM27Assistant.TacticCore
{
    public enum AttackLane
    {
        LeftWide = 0,
        LeftHalfSpace = 1,
        Central = 2,
        RightHalfSpace = 3,
        RightWide = 4
    }

    public sealed class IpRoleMeta
    {
        public FmIpRole Role { get; }
        public string ShortName { get; }
        public string ZhName { get; }
        public bool IsRestDefense { get; }
        public bool IsCreator { get; }
        public bool IsBoxThreat { get; }
        public bool ProvidesWidth { get; }
        public bool PrefersInvertedFoot { get; }
        public bool PrefersSameFoot { get; }
        public int LaneOffset { get; } // -1 tuck inside, 0 hold lane, +1 push wider
        public Func<PlayerAttributes, double> ScoreFn { get; }

        public IpRoleMeta(
            FmIpRole role, string shortName, string zhName,
            bool isRestDefense, bool isCreator, bool isBoxThreat, bool providesWidth,
            bool prefersInvertedFoot, bool prefersSameFoot, int laneOffset,
            Func<PlayerAttributes, double> scoreFn)
        {
            Role = role;
            ShortName = shortName;
            ZhName = zhName;
            IsRestDefense = isRestDefense;
            IsCreator = isCreator;
            IsBoxThreat = isBoxThreat;
            ProvidesWidth = providesWidth;
            PrefersInvertedFoot = prefersInvertedFoot;
            PrefersSameFoot = prefersSameFoot;
            LaneOffset = laneOffset;
            ScoreFn = scoreFn;
        }
    }

    public sealed class OopRoleMeta
    {
        public FmOopRole Role { get; }
        public string ShortName { get; }
        public string ZhName { get; }
        public bool IsAggressivePresser { get; }
        public bool IsCoverOrScreen { get; }
        public bool IsSweeperGk { get; }
        public bool IsLineGk { get; }
        public Func<PlayerAttributes, double> ScoreFn { get; }

        public OopRoleMeta(
            FmOopRole role, string shortName, string zhName,
            bool isAggressivePresser, bool isCoverOrScreen, bool isSweeperGk, bool isLineGk,
            Func<PlayerAttributes, double> scoreFn)
        {
            Role = role;
            ShortName = shortName;
            ZhName = zhName;
            IsAggressivePresser = isAggressivePresser;
            IsCoverOrScreen = isCoverOrScreen;
            IsSweeperGk = isSweeperGk;
            IsLineGk = isLineGk;
            ScoreFn = scoreFn;
        }
    }

    /// <summary>
    /// Complete attribute weight profiles, legal position mappings, and tactical synergy tags
    /// for all 50 FM27 In-Possession roles and 39 Out-of-Possession roles.
    /// </summary>
    public static class RoleWeightCatalog
    {
        private static readonly Dictionary<FmIpRole, IpRoleMeta> IpMetaMap = BuildIpMeta();
        private static readonly Dictionary<FmOopRole, OopRoleMeta> OopMetaMap = BuildOopMeta();
        private static readonly Dictionary<FmPositionId, FmIpRole[]> LegalIpByPos = BuildLegalIpByPos();
        private static readonly Dictionary<FmPositionId, FmOopRole[]> LegalOopByPos = BuildLegalOopByPos();

        public static IReadOnlyList<FmIpRole> GetLegalIpRoles(FmPositionId pos)
        {
            return LegalIpByPos.TryGetValue(pos, out var arr) ? arr : Array.Empty<FmIpRole>();
        }

        public static IReadOnlyList<FmOopRole> GetLegalOopRoles(FmPositionId pos)
        {
            return LegalOopByPos.TryGetValue(pos, out var arr) ? arr : Array.Empty<FmOopRole>();
        }

        public static IpRoleMeta GetIpMeta(FmIpRole role)
        {
            return IpMetaMap.TryGetValue(role, out var m) ? m : null;
        }

        public static OopRoleMeta GetOopMeta(FmOopRole role)
        {
            return OopMetaMap.TryGetValue(role, out var m) ? m : null;
        }

        // FM27 Match-Engine high-impact baselines (scaled 0..100)
        private static double OutfieldEngineBaseline(PlayerAttributes a)
        {
            double sum =
                a.Acceleration * 1.8 + a.Pace * 1.8 + a.Agility * 1.3 +
                a.Anticipation * 1.4 + a.Decisions * 1.3 + a.WorkRate * 1.2 +
                a.Stamina * 1.2 + a.Concentration * 1.0;
            return Clamp100((sum / (11.0 * 20.0)) * 100.0);
        }

        private static double GkEngineBaseline(PlayerAttributes a)
        {
            double sum =
                a.Reflexes * 2.0 + a.Agility * 1.6 + a.OneOnOnes * 1.4 +
                a.Handling * 1.4 + a.Positioning * 1.4 + a.AerialReach * 1.2;
            return Clamp100((sum / (9.0 * 20.0)) * 100.0);
        }

        private static double WeightedRoleScore(PlayerAttributes a, bool isGk, int[] keyVals, int[] prefVals)
        {
            double num = 0.0;
            double den = 0.0;
            for (int i = 0; i < keyVals.Length; i++) { num += keyVals[i] * 3.0; den += 3.0; }
            for (int i = 0; i < prefVals.Length; i++) { num += prefVals[i] * 1.5; den += 1.5; }

            double rolePart = den > 0.0 ? (num / (den * 20.0)) * 100.0 : 50.0;
            double basePart = isGk ? GkEngineBaseline(a) : OutfieldEngineBaseline(a);
            // 78% role-specific attributes + 22% FM27 match-engine physical/mental impact baseline
            return Clamp100(rolePart * 0.78 + basePart * 0.22);
        }

        private static double Clamp100(double v) => v < 0.0 ? 0.0 : (v > 100.0 ? 100.0 : v);

        private static Func<PlayerAttributes, double> GkFn(Func<PlayerAttributes, (int[] Key, int[] Pref)> sel)
        {
            return a => { var p = sel(a); return WeightedRoleScore(a, true, p.Key, p.Pref); };
        }

        private static Func<PlayerAttributes, double> OutFn(Func<PlayerAttributes, (int[] Key, int[] Pref)> sel)
        {
            return a => { var p = sel(a); return WeightedRoleScore(a, false, p.Key, p.Pref); };
        }

        private static Dictionary<FmIpRole, IpRoleMeta> BuildIpMeta()
        {
            var d = new Dictionary<FmIpRole, IpRoleMeta>();
            void Add(FmIpRole r, string sn, string zh, bool rest, bool cre, bool box, bool wid, bool invF, bool sameF, int laneOff, Func<PlayerAttributes, double> fn)
                => d[r] = new IpRoleMeta(r, sn, zh, rest, cre, box, wid, invF, sameF, laneOff, fn);

            // Goalkeepers (3)
            Add(FmIpRole.Goalkeeper, "GK", "门将", true, false, false, false, false, false, 0,
                GkFn(a => (new[] { a.Reflexes, a.Handling, a.Positioning, a.AerialReach, a.CommandOfArea, a.Agility },
                           new[] { a.OneOnOnes, a.Communication, a.Concentration, a.Kicking, a.Throwing })));
            Add(FmIpRole.BallPlayingGoalkeeper, "BPGK", "出球门将", true, true, false, false, false, false, 0,
                GkFn(a => (new[] { a.Reflexes, a.GkPassing, a.GkFirstTouch, a.Kicking, a.Vision, a.Composure },
                           new[] { a.Handling, a.Positioning, a.Decisions, a.Throwing, a.RushingOut, a.Agility })));
            Add(FmIpRole.NoNonsenseGoalkeeper, "NNGK", "务实门将", true, false, false, false, false, false, 0,
                GkFn(a => (new[] { a.Reflexes, a.Handling, a.AerialReach, a.Positioning, a.Kicking },
                           new[] { a.CommandOfArea, a.Concentration, a.Bravery, a.Strength })));

            // Center Backs (6)
            Add(FmIpRole.CentreBack, "CB", "中后卫", true, false, false, false, false, false, 0,
                OutFn(a => (new[] { a.Marking, a.Tackling, a.Positioning, a.Heading, a.JumpingReach, a.Strength },
                            new[] { a.Anticipation, a.Concentration, a.Composure, a.Decisions, a.Pace, a.Bravery })));
            Add(FmIpRole.BallPlayingCentreBack, "BPCB", "出球中卫", true, true, false, false, false, false, 0,
                OutFn(a => (new[] { a.Marking, a.Tackling, a.Passing, a.Composure, a.Positioning, a.Decisions },
                            new[] { a.FirstTouch, a.Vision, a.Technique, a.Heading, a.JumpingReach, a.Pace, a.Anticipation })));
            Add(FmIpRole.NoNonsenseCentreBack, "NNCB", "纯粹中卫", true, false, false, false, false, false, 0,
                OutFn(a => (new[] { a.Marking, a.Tackling, a.Heading, a.JumpingReach, a.Strength, a.Bravery },
                            new[] { a.Positioning, a.Aggression, a.Concentration, a.Pace })));
            Add(FmIpRole.WideCentreBack, "WCB", "边中卫", true, false, false, false, false, true, 1,
                OutFn(a => (new[] { a.Marking, a.Tackling, a.Pace, a.Acceleration, a.Positioning, a.Passing },
                            new[] { a.Dribbling, a.Crossing, a.Stamina, a.JumpingReach, a.Composure, a.Decisions })));
            Add(FmIpRole.OverlappingCentreBack, "OCB", "套边中卫", false, false, false, true, false, true, 1,
                OutFn(a => (new[] { a.Pace, a.Stamina, a.Dribbling, a.Crossing, a.Tackling, a.OffTheBall },
                            new[] { a.Passing, a.WorkRate, a.Acceleration, a.Marking, a.Positioning, a.Decisions })));
            Add(FmIpRole.AdvancedCentreBack, "ACB", "前压中卫", false, true, false, false, false, false, 0,
                OutFn(a => (new[] { a.Passing, a.Composure, a.Decisions, a.Tackling, a.Dribbling, a.FirstTouch },
                            new[] { a.Vision, a.Technique, a.Marking, a.Positioning, a.Pace, a.Stamina })));

            // Full Backs & Wing Backs (7)
            Add(FmIpRole.FullBack, "FB", "边后卫", true, false, false, true, false, true, 0,
                OutFn(a => (new[] { a.Tackling, a.Marking, a.Positioning, a.Stamina, a.Pace, a.Crossing },
                            new[] { a.Anticipation, a.Concentration, a.WorkRate, a.Passing, a.Acceleration, a.Teamwork })));
            Add(FmIpRole.NoNonsenseFullBack, "NNFB", "防守边卫", true, false, false, false, false, false, 0,
                OutFn(a => (new[] { a.Marking, a.Tackling, a.Positioning, a.Strength, a.Concentration },
                            new[] { a.Heading, a.Bravery, a.Anticipation, a.Pace, a.Teamwork })));
            Add(FmIpRole.InsideFullBack, "IFB", "内收边后卫", true, false, false, false, false, false, -1,
                OutFn(a => (new[] { a.Marking, a.Tackling, a.Positioning, a.Passing, a.Composure, a.Strength },
                            new[] { a.JumpingReach, a.Heading, a.Concentration, a.Decisions, a.Pace, a.Anticipation })));
            Add(FmIpRole.WingBack, "WB", "进攻型边卫", false, false, false, true, false, true, 0,
                OutFn(a => (new[] { a.Crossing, a.Stamina, a.Pace, a.Acceleration, a.WorkRate, a.Tackling },
                            new[] { a.Dribbling, a.OffTheBall, a.Passing, a.FirstTouch, a.Positioning, a.Teamwork })));
            Add(FmIpRole.AdvancedWingBack, "AWB", "全能翼卫", false, false, true, true, false, true, 0,
                OutFn(a => (new[] { a.Crossing, a.Dribbling, a.Pace, a.Acceleration, a.Stamina, a.OffTheBall },
                            new[] { a.WorkRate, a.Technique, a.FirstTouch, a.Passing, a.Tackling, a.Decisions })));
            Add(FmIpRole.InsideWingBack, "IWB", "内切边翼卫", false, true, false, false, true, false, -1,
                OutFn(a => (new[] { a.Passing, a.FirstTouch, a.Decisions, a.Composure, a.Stamina, a.Tackling },
                            new[] { a.Vision, a.Technique, a.Positioning, a.WorkRate, a.Pace, a.Teamwork })));
            Add(FmIpRole.PlaymakingWingBack, "PWB", "组织边翼卫", false, true, false, true, false, false, -1,
                OutFn(a => (new[] { a.Passing, a.Vision, a.Technique, a.FirstTouch, a.Composure, a.Decisions },
                            new[] { a.Crossing, a.Dribbling, a.Stamina, a.OffTheBall, a.Tackling, a.Teamwork })));

            // Defensive & Central Midfielders (13)
            Add(FmIpRole.DefensiveMidfielder, "DM", "后腰", true, false, false, false, false, false, 0,
                OutFn(a => (new[] { a.Tackling, a.Positioning, a.Anticipation, a.Decisions, a.WorkRate, a.Passing },
                            new[] { a.Marking, a.Concentration, a.Stamina, a.Teamwork, a.Composure, a.Strength })));
            Add(FmIpRole.Anchor, "ANC", "拖后后腰", true, false, false, false, false, false, 0,
                OutFn(a => (new[] { a.Tackling, a.Marking, a.Positioning, a.Anticipation, a.Concentration, a.Decisions },
                            new[] { a.Strength, a.Composure, a.Teamwork, a.Passing, a.Bravery })));
            Add(FmIpRole.HalfBack, "HB", "半中卫后腰", true, false, false, false, false, false, 0,
                OutFn(a => (new[] { a.Marking, a.Tackling, a.Positioning, a.Anticipation, a.Composure, a.Strength },
                            new[] { a.JumpingReach, a.Concentration, a.Decisions, a.Passing, a.FirstTouch, a.WorkRate })));
            Add(FmIpRole.BallWinningMidfielder, "BWM", "抢球机器", false, false, false, false, false, false, 0,
                OutFn(a => (new[] { a.Tackling, a.WorkRate, a.Stamina, a.Aggression, a.Bravery, a.Teamwork },
                            new[] { a.Anticipation, a.Marking, a.Positioning, a.Pace, a.Strength, a.Passing })));
            Add(FmIpRole.DeepLyingPlaymaker, "DLP", "拖后组织核心", true, true, false, false, false, false, 0,
                OutFn(a => (new[] { a.Passing, a.Vision, a.FirstTouch, a.Technique, a.Composure, a.Decisions },
                            new[] { a.Teamwork, a.Positioning, a.Anticipation, a.Tackling, a.Balance })));
            Add(FmIpRole.Regista, "REG", "节拍器", false, true, false, false, false, false, 0,
                OutFn(a => (new[] { a.Passing, a.Vision, a.Technique, a.FirstTouch, a.Composure, a.Flair },
                            new[] { a.Decisions, a.OffTheBall, a.Teamwork, a.Dribbling, a.Balance })));
            Add(FmIpRole.SegundoVolante, "SV", "进攻型后腰", false, false, true, false, false, false, 0,
                OutFn(a => (new[] { a.Stamina, a.WorkRate, a.OffTheBall, a.Passing, a.Tackling, a.Pace },
                            new[] { a.Finishing, a.LongShots, a.Anticipation, a.Decisions, a.Positioning, a.Acceleration })));
            Add(FmIpRole.CentralMidfielder, "CM", "中前卫", false, false, false, false, false, false, 0,
                OutFn(a => (new[] { a.Passing, a.FirstTouch, a.Decisions, a.WorkRate, a.Stamina, a.Teamwork },
                            new[] { a.Tackling, a.Technique, a.Vision, a.OffTheBall, a.Positioning, a.Composure })));
            Add(FmIpRole.BoxToBoxMidfielder, "BBM", "全能中场", false, false, true, false, false, false, 0,
                OutFn(a => (new[] { a.Stamina, a.WorkRate, a.Passing, a.Tackling, a.OffTheBall, a.Teamwork },
                            new[] { a.Dribbling, a.Finishing, a.FirstTouch, a.Anticipation, a.Decisions, a.Pace })));
            Add(FmIpRole.BoxToBoxPlaymaker, "BBP", "全能组织中场", false, true, true, false, false, false, 0,
                OutFn(a => (new[] { a.Passing, a.Vision, a.Stamina, a.WorkRate, a.FirstTouch, a.Decisions },
                            new[] { a.Technique, a.Composure, a.OffTheBall, a.Tackling, a.Teamwork, a.Dribbling })));
            Add(FmIpRole.MidfieldPlaymaker, "MP", "中场组织核心", false, true, false, false, false, false, 0,
                OutFn(a => (new[] { a.Passing, a.Vision, a.FirstTouch, a.Technique, a.Decisions, a.Composure },
                            new[] { a.OffTheBall, a.Teamwork, a.Dribbling, a.Flair, a.Agility })));
            Add(FmIpRole.Mezzala, "MEZ", "伪边锋中场", false, true, true, false, false, false, 1,
                OutFn(a => (new[] { a.Passing, a.Technique, a.Dribbling, a.OffTheBall, a.Decisions, a.WorkRate },
                            new[] { a.Vision, a.FirstTouch, a.Acceleration, a.Stamina, a.LongShots, a.Composure })));
            Add(FmIpRole.ChannelMidfielder, "CHM", "肋部前插中场", false, false, true, false, false, false, 1,
                OutFn(a => (new[] { a.OffTheBall, a.Pace, a.Acceleration, a.Stamina, a.WorkRate, a.Passing },
                            new[] { a.Dribbling, a.Finishing, a.FirstTouch, a.Anticipation, a.Decisions, a.Crossing })));

            // Wide & Attacking Midfielders (13)
            Add(FmIpRole.WideMidfielder, "WM", "边前卫", false, false, false, true, false, true, 0,
                OutFn(a => (new[] { a.Crossing, a.Passing, a.Stamina, a.WorkRate, a.Teamwork, a.Decisions },
                            new[] { a.FirstTouch, a.OffTheBall, a.Tackling, a.Technique, a.Pace })));
            Add(FmIpRole.DefensiveWinger, "DW", "防守型边锋", false, false, false, true, false, true, 0,
                OutFn(a => (new[] { a.WorkRate, a.Stamina, a.Tackling, a.Teamwork, a.Crossing, a.Pace },
                            new[] { a.Dribbling, a.Marking, a.OffTheBall, a.Positioning, a.Acceleration })));
            Add(FmIpRole.Winger, "W", "传统边锋", false, false, false, true, false, true, 0,
                OutFn(a => (new[] { a.Crossing, a.Dribbling, a.Pace, a.Acceleration, a.Technique, a.Agility },
                            new[] { a.FirstTouch, a.OffTheBall, a.Flair, a.Passing, a.Stamina })));
            Add(FmIpRole.InsideWinger, "IW", "内切边锋", false, true, true, false, true, false, -1,
                OutFn(a => (new[] { a.Dribbling, a.Passing, a.Technique, a.Acceleration, a.Agility, a.Crossing },
                            new[] { a.FirstTouch, a.Vision, a.OffTheBall, a.Finishing, a.Pace, a.Flair })));
            Add(FmIpRole.InsideForward, "IF", "内锋", false, false, true, false, true, false, -1,
                OutFn(a => (new[] { a.Dribbling, a.Finishing, a.Acceleration, a.Pace, a.OffTheBall, a.Technique },
                            new[] { a.FirstTouch, a.Composure, a.Agility, a.Anticipation, a.Passing, a.Flair })));
            Add(FmIpRole.WideForward, "WF", "边锋前锋", false, false, true, true, false, false, 0,
                OutFn(a => (new[] { a.Pace, a.Acceleration, a.OffTheBall, a.Finishing, a.Dribbling, a.Composure },
                            new[] { a.Anticipation, a.FirstTouch, a.Crossing, a.Agility, a.Strength })));
            Add(FmIpRole.PlaymakingWinger, "PW", "组织边锋", false, true, false, true, true, false, -1,
                OutFn(a => (new[] { a.Passing, a.Vision, a.Technique, a.FirstTouch, a.Dribbling, a.Decisions },
                            new[] { a.Flair, a.Composure, a.OffTheBall, a.Agility, a.Crossing, a.Acceleration })));
            Add(FmIpRole.WideTargetForward, "WTF", "边路支点", false, false, true, true, false, false, 0,
                OutFn(a => (new[] { a.JumpingReach, a.Heading, a.Strength, a.Bravery, a.OffTheBall, a.Balance },
                            new[] { a.FirstTouch, a.Teamwork, a.Finishing, a.WorkRate, a.Stamina })));
            Add(FmIpRole.WideCentralMidfielder, "WCM", "边中前卫", false, true, false, true, false, false, -1,
                OutFn(a => (new[] { a.Passing, a.Stamina, a.WorkRate, a.Decisions, a.Teamwork, a.FirstTouch },
                            new[] { a.Crossing, a.Vision, a.Technique, a.Tackling, a.OffTheBall })));
            Add(FmIpRole.AttackingMidfielder, "AM", "前腰", false, true, true, false, false, false, 0,
                OutFn(a => (new[] { a.Passing, a.FirstTouch, a.Technique, a.Decisions, a.OffTheBall, a.Vision },
                            new[] { a.Dribbling, a.Finishing, a.LongShots, a.Composure, a.Anticipation, a.Flair })));
            Add(FmIpRole.AdvancedPlaymaker, "AP", "前场组织核心", false, true, false, false, false, false, 0,
                OutFn(a => (new[] { a.Passing, a.Vision, a.FirstTouch, a.Technique, a.Decisions, a.Composure },
                            new[] { a.Dribbling, a.Flair, a.OffTheBall, a.Agility, a.Teamwork })));
            Add(FmIpRole.Enganche, "ENG", "古典前腰", false, true, false, false, false, false, 0,
                OutFn(a => (new[] { a.Passing, a.Vision, a.Technique, a.FirstTouch, a.Composure, a.Decisions },
                            new[] { a.Flair, a.Teamwork, a.Dribbling, a.Balance })));
            Add(FmIpRole.FreeRole, "FREE", "自由人", false, true, true, false, false, false, 0,
                OutFn(a => (new[] { a.Dribbling, a.Flair, a.OffTheBall, a.Vision, a.Passing, a.Technique },
                            new[] { a.FirstTouch, a.Acceleration, a.Agility, a.Composure, a.Finishing, a.Decisions })));

            // Strikers & Second Strikers (8)
            Add(FmIpRole.CentreForward, "CF", "中锋", false, false, true, false, false, false, 0,
                OutFn(a => (new[] { a.Finishing, a.OffTheBall, a.Composure, a.FirstTouch, a.Pace, a.Acceleration },
                            new[] { a.Dribbling, a.Anticipation, a.Heading, a.Strength, a.Technique, a.Decisions })));
            Add(FmIpRole.CompleteForward, "COMPF", "全能前锋", false, true, true, false, false, false, 0,
                OutFn(a => (new[] { a.Finishing, a.Dribbling, a.FirstTouch, a.OffTheBall, a.Composure, a.Strength },
                            new[] { a.Heading, a.JumpingReach, a.Passing, a.Pace, a.Acceleration, a.Anticipation, a.Technique })));
            Add(FmIpRole.DeepLyingForward, "DLF", "拖后前锋", false, true, true, false, false, false, 0,
                OutFn(a => (new[] { a.FirstTouch, a.Passing, a.Composure, a.Decisions, a.OffTheBall, a.Teamwork },
                            new[] { a.Finishing, a.Technique, a.Vision, a.Strength, a.Balance, a.Anticipation })));
            Add(FmIpRole.TargetForward, "TF", "站桩中锋", false, false, true, false, false, false, 0,
                OutFn(a => (new[] { a.JumpingReach, a.Heading, a.Strength, a.Balance, a.Bravery, a.FirstTouch },
                            new[] { a.Finishing, a.OffTheBall, a.Teamwork, a.Composure, a.Aggression })));
            Add(FmIpRole.Poacher, "POA", "抢点型前锋", false, false, true, false, false, false, 0,
                OutFn(a => (new[] { a.Finishing, a.OffTheBall, a.Anticipation, a.Composure, a.Acceleration, a.Pace },
                            new[] { a.FirstTouch, a.Decisions, a.Agility, a.Heading })));
            Add(FmIpRole.ChannelForward, "CHF", "拉边突前前锋", false, false, true, true, false, false, 1,
                OutFn(a => (new[] { a.Pace, a.Acceleration, a.OffTheBall, a.Finishing, a.Dribbling, a.FirstTouch },
                            new[] { a.Composure, a.Anticipation, a.Stamina, a.WorkRate, a.Crossing })));
            Add(FmIpRole.FalseNine, "F9", "伪九号", false, true, true, false, false, false, 0,
                OutFn(a => (new[] { a.Dribbling, a.FirstTouch, a.Passing, a.Vision, a.Technique, a.Composure },
                            new[] { a.Decisions, a.OffTheBall, a.Acceleration, a.Agility, a.Finishing, a.Flair })));
            Add(FmIpRole.SecondStriker, "SS", "影锋", false, false, true, false, false, false, 0,
                OutFn(a => (new[] { a.Finishing, a.OffTheBall, a.Anticipation, a.Acceleration, a.Composure, a.Dribbling },
                            new[] { a.FirstTouch, a.Pace, a.Stamina, a.WorkRate, a.Decisions, a.Passing })));

            return d;
        }

        private static Dictionary<FmOopRole, OopRoleMeta> BuildOopMeta()
        {
            var d = new Dictionary<FmOopRole, OopRoleMeta>();
            void Add(FmOopRole r, string sn, string zh, bool press, bool cover, bool sweepGk, bool lineGk, Func<PlayerAttributes, double> fn)
                => d[r] = new OopRoleMeta(r, sn, zh, press, cover, sweepGk, lineGk, fn);

            // GK (3)
            Add(FmOopRole.OPGoalkeeper, "OP-GK", "标准门将", false, false, false, false,
                GkFn(a => (new[] { a.Reflexes, a.Handling, a.Positioning, a.AerialReach, a.CommandOfArea },
                           new[] { a.OneOnOnes, a.Agility, a.Communication, a.Concentration })));
            Add(FmOopRole.OPSweeperKeeper, "OP-SK", "清道夫门将", true, false, true, false,
                GkFn(a => (new[] { a.Reflexes, a.RushingOut, a.OneOnOnes, a.Anticipation, a.Acceleration, a.Agility },
                           new[] { a.CommandOfArea, a.Positioning, a.Decisions, a.Handling, a.Concentration })));
            Add(FmOopRole.OPLineKeeper, "OP-LK", "门线门将", false, true, false, true,
                GkFn(a => (new[] { a.Reflexes, a.Handling, a.Positioning, a.AerialReach, a.Concentration },
                           new[] { a.Agility, a.CommandOfArea, a.OneOnOnes, a.Bravery })));

            // CB (6)
            Add(FmOopRole.OPCentreBack, "OP-CB", "标准中卫", false, false, false, false,
                OutFn(a => (new[] { a.Marking, a.Tackling, a.Positioning, a.Heading, a.JumpingReach, a.Strength },
                            new[] { a.Anticipation, a.Concentration, a.Decisions, a.Pace, a.Bravery })));
            Add(FmOopRole.OPStoppingCentreBack, "OP-SCB", "上抢中卫", true, false, false, false,
                OutFn(a => (new[] { a.Tackling, a.Marking, a.Aggression, a.Bravery, a.Strength, a.JumpingReach },
                            new[] { a.Heading, a.Anticipation, a.Positioning, a.Decisions })));
            Add(FmOopRole.OPCoveringCentreBack, "OP-CCB", "拖后协防中卫", false, true, false, false,
                OutFn(a => (new[] { a.Pace, a.Acceleration, a.Anticipation, a.Positioning, a.Concentration, a.Marking },
                            new[] { a.Tackling, a.Decisions, a.Agility, a.JumpingReach })));
            Add(FmOopRole.OPWideCentreBack, "OP-WCB", "边中卫", false, false, false, false,
                OutFn(a => (new[] { a.Marking, a.Tackling, a.Pace, a.Positioning, a.JumpingReach, a.Strength },
                            new[] { a.Acceleration, a.Anticipation, a.Concentration, a.Stamina })));
            Add(FmOopRole.OPStoppingWideCentreBack, "OP-SWCB", "上抢边中卫", true, false, false, false,
                OutFn(a => (new[] { a.Tackling, a.Marking, a.Aggression, a.Pace, a.Strength, a.Bravery },
                            new[] { a.Acceleration, a.Positioning, a.Anticipation, a.WorkRate })));
            Add(FmOopRole.OPCoveringWideCentreBack, "OP-CWCB", "补位边中卫", false, true, false, false,
                OutFn(a => (new[] { a.Pace, a.Acceleration, a.Anticipation, a.Positioning, a.Concentration, a.Marking },
                            new[] { a.Tackling, a.Decisions, a.Agility, a.Stamina })));

            // FB & WB (6)
            Add(FmOopRole.OPFullBack, "OP-FB", "标准边卫", false, false, false, false,
                OutFn(a => (new[] { a.Marking, a.Tackling, a.Positioning, a.Pace, a.Stamina, a.Anticipation },
                            new[] { a.Concentration, a.WorkRate, a.Acceleration, a.Teamwork })));
            Add(FmOopRole.OPPressingFullBack, "OP-PFB", "压迫边卫", true, false, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Stamina, a.Tackling, a.Pace, a.Acceleration, a.Aggression },
                            new[] { a.Marking, a.Anticipation, a.Bravery, a.Positioning })));
            Add(FmOopRole.OPHoldingFullBack, "OP-HFB", "留守边卫", false, true, false, false,
                OutFn(a => (new[] { a.Marking, a.Positioning, a.Tackling, a.Concentration, a.Decisions, a.Strength },
                            new[] { a.Anticipation, a.Heading, a.Teamwork, a.Pace })));
            Add(FmOopRole.OPWingBack, "OP-WB", "标准翼卫", false, false, false, false,
                OutFn(a => (new[] { a.Stamina, a.WorkRate, a.Pace, a.Tackling, a.Positioning, a.Marking },
                            new[] { a.Acceleration, a.Anticipation, a.Concentration, a.Teamwork })));
            Add(FmOopRole.OPPressingWingBack, "OP-PWB", "压迫翼卫", true, false, false, false,
                OutFn(a => (new[] { a.Stamina, a.WorkRate, a.Pace, a.Acceleration, a.Tackling, a.Aggression },
                            new[] { a.Anticipation, a.Marking, a.Bravery, a.Teamwork })));
            Add(FmOopRole.OPHoldingWingBack, "OP-HWB", "回收翼卫", false, true, false, false,
                OutFn(a => (new[] { a.Positioning, a.Marking, a.Tackling, a.Concentration, a.Stamina, a.Decisions },
                            new[] { a.Anticipation, a.WorkRate, a.Teamwork, a.Pace })));

            // DM (5)
            Add(FmOopRole.OPDefensiveMidfielder, "OP-DM", "标准后腰", false, false, false, false,
                OutFn(a => (new[] { a.Tackling, a.Positioning, a.Marking, a.Anticipation, a.WorkRate, a.Stamina },
                            new[] { a.Concentration, a.Decisions, a.Strength, a.Teamwork })));
            Add(FmOopRole.OPDroppingDefensiveMidfielder, "OP-DDM", "落位后腰", false, true, false, false,
                OutFn(a => (new[] { a.Positioning, a.Marking, a.Tackling, a.Concentration, a.JumpingReach, a.Strength },
                            new[] { a.Anticipation, a.Decisions, a.Heading, a.Teamwork })));
            Add(FmOopRole.OPPressingDefensiveMidfielder, "OP-PDM", "逼抢后腰", true, false, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Stamina, a.Tackling, a.Aggression, a.Anticipation, a.Pace },
                            new[] { a.Bravery, a.Teamwork, a.Marking, a.Acceleration })));
            Add(FmOopRole.OPScreeningDefensiveMidfielder, "OP-SDM", "屏障后腰", false, true, false, false,
                OutFn(a => (new[] { a.Positioning, a.Anticipation, a.Concentration, a.Decisions, a.Tackling, a.Marking },
                            new[] { a.Teamwork, a.WorkRate, a.Strength, a.Stamina })));
            Add(FmOopRole.OPWideCoverDefensiveMidfielder, "OP-WCDM", "边路补位后腰", false, true, false, false,
                OutFn(a => (new[] { a.Stamina, a.WorkRate, a.Pace, a.Positioning, a.Tackling, a.Anticipation },
                            new[] { a.Marking, a.Acceleration, a.Teamwork, a.Decisions })));

            // CM (4)
            Add(FmOopRole.OPCentralMidfielder, "OP-CM", "标准中场", false, false, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Stamina, a.Positioning, a.Tackling, a.Teamwork, a.Decisions },
                            new[] { a.Anticipation, a.Marking, a.Concentration, a.Pace })));
            Add(FmOopRole.OPPressingCentralMidfielder, "OP-PCM", "压迫中场", true, false, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Stamina, a.Aggression, a.Tackling, a.Anticipation, a.Pace },
                            new[] { a.Acceleration, a.Bravery, a.Teamwork, a.Positioning })));
            Add(FmOopRole.OPScreeningCentralMidfielder, "OP-SCM", "拦截屏障中场", false, true, false, false,
                OutFn(a => (new[] { a.Positioning, a.Anticipation, a.Concentration, a.Tackling, a.Decisions, a.Teamwork },
                            new[] { a.Marking, a.WorkRate, a.Stamina, a.Strength })));
            Add(FmOopRole.OPWideCoverCentralMidfielder, "OP-WCCM", "边路协防中场", false, true, false, false,
                OutFn(a => (new[] { a.Stamina, a.WorkRate, a.Pace, a.Positioning, a.Tackling, a.Teamwork },
                            new[] { a.Acceleration, a.Marking, a.Anticipation, a.Decisions })));

            // AM (4)
            Add(FmOopRole.OPAttackingMidfielder, "OP-AM", "标准前腰", false, false, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Anticipation, a.Decisions, a.Teamwork, a.Stamina },
                            new[] { a.Tackling, a.Positioning, a.Pace, a.OffTheBall })));
            Add(FmOopRole.OPTrackingAttackingMidfielder, "OP-TAM", "回防前腰", true, true, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Stamina, a.Teamwork, a.Tackling, a.Positioning, a.Anticipation },
                            new[] { a.Aggression, a.Marking, a.Pace, a.Concentration })));
            Add(FmOopRole.OPCentralOutletAttackingMidfielder, "OP-COAM", "中路反击支点前腰", false, false, false, false,
                OutFn(a => (new[] { a.OffTheBall, a.FirstTouch, a.Passing, a.Vision, a.Pace, a.Dribbling },
                            new[] { a.Acceleration, a.Composure, a.Anticipation, a.Decisions })));
            Add(FmOopRole.OPSplittingOutletAttackingMidfielder, "OP-SOAM", "分边反击前腰", false, false, false, false,
                OutFn(a => (new[] { a.Pace, a.Acceleration, a.OffTheBall, a.Dribbling, a.Anticipation },
                            new[] { a.FirstTouch, a.Passing, a.Stamina, a.Decisions })));

            // WM (3)
            Add(FmOopRole.OPWideMidfielder, "OP-WM", "标准边前卫", false, false, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Stamina, a.Positioning, a.Teamwork, a.Tackling },
                            new[] { a.Pace, a.Marking, a.Anticipation, a.Decisions })));
            Add(FmOopRole.OPTrackingWideMidfielder, "OP-TWM", "深度回防边前卫", true, true, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Stamina, a.Tackling, a.Marking, a.Positioning, a.Teamwork },
                            new[] { a.Pace, a.Concentration, a.Anticipation, a.Bravery })));
            Add(FmOopRole.OPWideOutletWideMidfielder, "OP-WOWM", "边路反击点边前卫", false, false, false, false,
                OutFn(a => (new[] { a.Pace, a.Acceleration, a.OffTheBall, a.Dribbling, a.Stamina },
                            new[] { a.Crossing, a.FirstTouch, a.Anticipation, a.WorkRate })));

            // Winger (4)
            Add(FmOopRole.OPWinger, "OP-W", "标准边锋", false, false, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Pace, a.Stamina, a.Anticipation, a.Teamwork },
                            new[] { a.Acceleration, a.OffTheBall, a.Tackling, a.Decisions })));
            Add(FmOopRole.OPTrackingWinger, "OP-TW", "回防压迫边锋", true, true, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Stamina, a.Teamwork, a.Pace, a.Tackling, a.Anticipation },
                            new[] { a.Aggression, a.Positioning, a.Marking, a.Acceleration })));
            Add(FmOopRole.OPInsideOutletWinger, "OP-IOW", "内切反击点边锋", false, false, false, false,
                OutFn(a => (new[] { a.Pace, a.Acceleration, a.OffTheBall, a.Dribbling, a.Finishing },
                            new[] { a.Anticipation, a.FirstTouch, a.Composure, a.Agility })));
            Add(FmOopRole.OPWideOutletWinger, "OP-WOW", "边路反击点边锋", false, false, false, false,
                OutFn(a => (new[] { a.Pace, a.Acceleration, a.OffTheBall, a.Dribbling, a.Crossing },
                            new[] { a.Anticipation, a.FirstTouch, a.Agility, a.Stamina })));

            // ST (4)
            Add(FmOopRole.OPCentreForward, "OP-CF", "标准中锋", false, false, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Anticipation, a.OffTheBall, a.Stamina, a.Pace },
                            new[] { a.Teamwork, a.Aggression, a.Strength, a.Acceleration })));
            Add(FmOopRole.OPTrackingCentreForward, "OP-TCF", "逼抢中锋", true, false, false, false,
                OutFn(a => (new[] { a.WorkRate, a.Stamina, a.Aggression, a.Teamwork, a.Anticipation, a.Pace },
                            new[] { a.Acceleration, a.Bravery, a.Tackling, a.Decisions })));
            Add(FmOopRole.OPCentralOutletCentreForward, "OP-COCF", "中路反击支点前锋", false, false, false, false,
                OutFn(a => (new[] { a.OffTheBall, a.Strength, a.JumpingReach, a.FirstTouch, a.Pace, a.Composure },
                            new[] { a.Heading, a.Finishing, a.Anticipation, a.Balance })));
            Add(FmOopRole.OPSplittingOutletCentreForward, "OP-SOCF", "游弋反击前锋", false, false, false, false,
                OutFn(a => (new[] { a.Pace, a.Acceleration, a.OffTheBall, a.Dribbling, a.Anticipation },
                            new[] { a.Finishing, a.FirstTouch, a.Composure, a.Stamina })));

            return d;
        }

        private static Dictionary<FmPositionId, FmIpRole[]> BuildLegalIpByPos()
        {
            var gk = new[] { FmIpRole.Goalkeeper, FmIpRole.BallPlayingGoalkeeper, FmIpRole.NoNonsenseGoalkeeper };
            var fb = new[] { FmIpRole.FullBack, FmIpRole.WingBack, FmIpRole.NoNonsenseFullBack, FmIpRole.InsideFullBack, FmIpRole.InsideWingBack, FmIpRole.PlaymakingWingBack };
            var cbOuter = new[] { FmIpRole.CentreBack, FmIpRole.BallPlayingCentreBack, FmIpRole.NoNonsenseCentreBack, FmIpRole.WideCentreBack, FmIpRole.OverlappingCentreBack };
            var cbCenter = new[] { FmIpRole.CentreBack, FmIpRole.BallPlayingCentreBack, FmIpRole.NoNonsenseCentreBack, FmIpRole.AdvancedCentreBack };
            var wb = new[] { FmIpRole.WingBack, FmIpRole.AdvancedWingBack, FmIpRole.InsideWingBack, FmIpRole.PlaymakingWingBack, FmIpRole.FullBack };
            var dmCenter = new[] { FmIpRole.DefensiveMidfielder, FmIpRole.Anchor, FmIpRole.HalfBack, FmIpRole.DeepLyingPlaymaker, FmIpRole.BallWinningMidfielder, FmIpRole.Regista };
            var dmSide = new[] { FmIpRole.DefensiveMidfielder, FmIpRole.Anchor, FmIpRole.DeepLyingPlaymaker, FmIpRole.BallWinningMidfielder, FmIpRole.Regista, FmIpRole.SegundoVolante };
            var wm = new[] { FmIpRole.WideMidfielder, FmIpRole.Winger, FmIpRole.InsideWinger, FmIpRole.DefensiveWinger, FmIpRole.PlaymakingWinger, FmIpRole.WideCentralMidfielder };
            var cmCenter = new[] { FmIpRole.CentralMidfielder, FmIpRole.DeepLyingPlaymaker, FmIpRole.BoxToBoxMidfielder, FmIpRole.BoxToBoxPlaymaker, FmIpRole.BallWinningMidfielder, FmIpRole.MidfieldPlaymaker, FmIpRole.AdvancedPlaymaker };
            var cmSide = new[] { FmIpRole.CentralMidfielder, FmIpRole.DeepLyingPlaymaker, FmIpRole.BoxToBoxMidfielder, FmIpRole.BoxToBoxPlaymaker, FmIpRole.BallWinningMidfielder, FmIpRole.MidfieldPlaymaker, FmIpRole.AdvancedPlaymaker, FmIpRole.Mezzala, FmIpRole.ChannelMidfielder };
            var amWide = new[] { FmIpRole.Winger, FmIpRole.InsideWinger, FmIpRole.InsideForward, FmIpRole.WideForward, FmIpRole.PlaymakingWinger, FmIpRole.WideTargetForward, FmIpRole.AdvancedPlaymaker, FmIpRole.FreeRole };
            var amCenter = new[] { FmIpRole.AttackingMidfielder, FmIpRole.AdvancedPlaymaker, FmIpRole.SecondStriker, FmIpRole.Enganche, FmIpRole.FreeRole, FmIpRole.ChannelMidfielder };
            var st = new[] { FmIpRole.CentreForward, FmIpRole.CompleteForward, FmIpRole.DeepLyingForward, FmIpRole.TargetForward, FmIpRole.Poacher, FmIpRole.ChannelForward, FmIpRole.FalseNine };

            return new Dictionary<FmPositionId, FmIpRole[]>
            {
                [FmPositionId.GK] = gk,
                [FmPositionId.DL] = fb, [FmPositionId.DR] = fb,
                [FmPositionId.DCL] = cbOuter, [FmPositionId.DCR] = cbOuter, [FmPositionId.DC] = cbCenter,
                [FmPositionId.WBL] = wb, [FmPositionId.WBR] = wb,
                [FmPositionId.DMC] = dmCenter, [FmPositionId.DML] = dmSide, [FmPositionId.DMR] = dmSide,
                [FmPositionId.ML] = wm, [FmPositionId.MR] = wm,
                [FmPositionId.MC] = cmCenter, [FmPositionId.MCL] = cmSide, [FmPositionId.MCR] = cmSide,
                [FmPositionId.AML] = amWide, [FmPositionId.AMR] = amWide,
                [FmPositionId.AMC] = amCenter, [FmPositionId.AMCL] = amCenter, [FmPositionId.AMCR] = amCenter,
                [FmPositionId.ST] = st, [FmPositionId.STL] = st, [FmPositionId.STR] = st
            };
        }

        private static Dictionary<FmPositionId, FmOopRole[]> BuildLegalOopByPos()
        {
            var gk = new[] { FmOopRole.OPGoalkeeper, FmOopRole.OPSweeperKeeper, FmOopRole.OPLineKeeper };
            var fb = new[] { FmOopRole.OPFullBack, FmOopRole.OPPressingFullBack, FmOopRole.OPHoldingFullBack };
            var cbOuter = new[] { FmOopRole.OPCentreBack, FmOopRole.OPStoppingCentreBack, FmOopRole.OPCoveringCentreBack, FmOopRole.OPWideCentreBack, FmOopRole.OPStoppingWideCentreBack, FmOopRole.OPCoveringWideCentreBack };
            var cbCenter = new[] { FmOopRole.OPCentreBack, FmOopRole.OPStoppingCentreBack, FmOopRole.OPCoveringCentreBack };
            var wb = new[] { FmOopRole.OPWingBack, FmOopRole.OPPressingWingBack, FmOopRole.OPHoldingWingBack };
            var dm = new[] { FmOopRole.OPDefensiveMidfielder, FmOopRole.OPDroppingDefensiveMidfielder, FmOopRole.OPPressingDefensiveMidfielder, FmOopRole.OPScreeningDefensiveMidfielder, FmOopRole.OPWideCoverDefensiveMidfielder };
            var wm = new[] { FmOopRole.OPWideMidfielder, FmOopRole.OPTrackingWideMidfielder, FmOopRole.OPWideOutletWideMidfielder };
            var cm = new[] { FmOopRole.OPCentralMidfielder, FmOopRole.OPPressingCentralMidfielder, FmOopRole.OPScreeningCentralMidfielder, FmOopRole.OPWideCoverCentralMidfielder };
            var amWide = new[] { FmOopRole.OPWinger, FmOopRole.OPTrackingWinger, FmOopRole.OPInsideOutletWinger, FmOopRole.OPWideOutletWinger };
            var amCenter = new[] { FmOopRole.OPAttackingMidfielder, FmOopRole.OPTrackingAttackingMidfielder, FmOopRole.OPCentralOutletAttackingMidfielder, FmOopRole.OPSplittingOutletAttackingMidfielder };
            var st = new[] { FmOopRole.OPCentreForward, FmOopRole.OPTrackingCentreForward, FmOopRole.OPCentralOutletCentreForward, FmOopRole.OPSplittingOutletCentreForward };

            return new Dictionary<FmPositionId, FmOopRole[]>
            {
                [FmPositionId.GK] = gk,
                [FmPositionId.DL] = fb, [FmPositionId.DR] = fb,
                [FmPositionId.DCL] = cbOuter, [FmPositionId.DCR] = cbOuter, [FmPositionId.DC] = cbCenter,
                [FmPositionId.WBL] = wb, [FmPositionId.WBR] = wb,
                [FmPositionId.DMC] = dm, [FmPositionId.DML] = dm, [FmPositionId.DMR] = dm,
                [FmPositionId.ML] = wm, [FmPositionId.MR] = wm,
                [FmPositionId.MC] = cm, [FmPositionId.MCL] = cm, [FmPositionId.MCR] = cm,
                [FmPositionId.AML] = amWide, [FmPositionId.AMR] = amWide,
                [FmPositionId.AMC] = amCenter, [FmPositionId.AMCL] = amCenter, [FmPositionId.AMCR] = amCenter,
                [FmPositionId.ST] = st, [FmPositionId.STL] = st, [FmPositionId.STR] = st
            };
        }
    }
}
