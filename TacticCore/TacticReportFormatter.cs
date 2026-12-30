using System;
using System.Collections.Generic;
using System.Text;

namespace FM27Assistant.TacticCore
{
    public static class TacticReportFormatter
    {
        public static string FormatReport(SquadSnapshot snapshot, EvolutionResult result)
        {
            var sb = new StringBuilder();
            sb.AppendLine("========================================================================");
            sb.AppendLine("  FM27Assistant — 自由演化双阶段战术报告 (Dual-Phase Tactic Report)");
            sb.AppendLine("========================================================================");
            sb.AppendLine($"俱乐部 / Club   : {snapshot?.ClubName ?? "Unknown"} (Club:{snapshot?.ClubUid} Team:{snapshot?.FirstTeamUid})");
            sb.AppendLine($"生成时间 / Time : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            if (result != null)
            {
                sb.AppendLine($"演化摘要 / Meta : {result.DiagnosticNote}");
                if (result.Pool != null)
                {
                    sb.AppendLine($"可用球员 / Pool : 门将 {result.Pool.Goalkeepers.Count} 人, 外场 {result.Pool.Outfielders.Count} 人 (排除 {result.Pool.Excluded.Count} 人)");
                }
            }
            sb.AppendLine();

            if (result == null || result.TopCandidates == null || result.TopCandidates.Count == 0)
            {
                sb.AppendLine("未能生成候选战术。");
                return sb.ToString();
            }

            foreach (var t in result.TopCandidates)
            {
                var ipDef = FormationCatalog.Get(t.IpFormation);
                var oopDef = FormationCatalog.Get(t.OopFormation);
                sb.AppendLine("------------------------------------------------------------------------");
                sb.AppendLine($"方案 #{t.Rank}  综合评分: {t.TotalScore:F2} / 100  [{(t.UsedMetaEngine ? "FM27实测引擎 Meta" : "经典角色权重 Classic")}]");
                sb.AppendLine($"  有球阵型 (IP) : {ipDef?.DisplayName ?? t.IpFormation.ToString()}");
                sb.AppendLine($"  无球阵型 (OOP): {oopDef?.DisplayName ?? t.OopFormation.ToString()}");
                sb.AppendLine($"  分项得分      : 战力={t.StarterEffScore:F1} | 核心上场={t.StarPreservationScore:F1} ({t.StarsOnPitch}/{t.TotalTrackedStars}星) | 阵型协同={t.StructureSynergyScore:F1} | 指令匹配={t.TiFitScore:F1}");
                sb.AppendLine($"  首发平均契合度: {t.AvgStarterFitPct:F1}% | 青训提拔人数: {t.YouthPromotedCount} | 客串/低熟练人数: {t.LowFamiliarityCount}");
                sb.AppendLine($"  球队心态      : {ZhMentality(t.Instructions.Mentality)} ({t.Instructions.Mentality})");
                sb.AppendLine();

                sb.AppendLine("  【首发 11 人与双阶段角色 (Starting XI & Dual-Phase Roles)】");
                sb.AppendLine("  槽位 | 球员                  | 有球站位 & 角色               | 无球站位 & 角色               | 速/爆/耐/跳  | 有效分");
                for (int i = 0; i < 11 && i < t.Slots.Length; i++)
                {
                    var s = t.Slots[i];
                    var ipMeta = RoleWeightCatalog.GetIpMeta(s.IpRole);
                    var oopMeta = RoleWeightCatalog.GetOopMeta(s.OopRole);
                    string tag = s.PlayerTier == SquadTier.ReserveOrU21 ? " [U21]" : (s.PlayerTier == SquadTier.YouthU18 ? " [U18]" : "");
                    bool lowFam = i > 0 && (PlayerEvaluator.IsCriticalAttackPos(s.IpPos) ? s.IpFamiliarity < 16 : s.IpFamiliarity < 12);
                    string famWarn = lowFam ? $" !熟{s.IpFamiliarity}" : "";
                    string nameCol = (s.PlayerName + tag + famWarn).PadRight(20);
                    string ipCol = $"{s.IpPos,-4} {ipMeta?.ZhName ?? s.IpRole.ToString()} ({ipMeta?.ShortName})".PadRight(26);
                    string oopCol = $"{s.OopPos,-4} {oopMeta?.ZhName ?? s.OopRole.ToString()} ({oopMeta?.ShortName})".PadRight(26);
                    string attrCol = (s.MetaAttrsTag ?? "").PadRight(12);
                    sb.AppendLine($"   {i,2}  | {nameCol} | {ipCol} | {oopCol} | {attrCol} | {s.CombinedEff,5:F1}");
                }
                sb.AppendLine();

                sb.AppendLine("  【16 项演化球队指令 (Evolved Team Instructions)】");
                foreach (var axis in TacticEvolver.EvolvedTiAxes)
                {
                    var opt = t.Instructions.Get(axis);
                    sb.AppendLine($"    - {ZhAxis(axis),-14}: {ZhOption(opt)} ({opt})");
                }
                sb.AppendLine();

                if (t.BenchedStars != null && t.BenchedStars.Count > 0)
                {
                    sb.AppendLine("  【板凳核心说明 (Benched Top Stars)】");
                    foreach (var b in t.BenchedStars)
                    {
                        string tag = b.Tier == SquadTier.ReserveOrU21 ? " [U21]" : (b.Tier == SquadTier.YouthU18 ? " [U18]" : "");
                        sb.AppendLine($"    * #{b.IntrinsicRank} {b.Name}{tag} (能力分 {b.BestScore:F1}): {b.Reason}");
                    }
                    sb.AppendLine();
                }

                if (t.RecruitmentGaps != null && t.RecruitmentGaps.Count > 0)
                {
                    sb.AppendLine("  【阵容短板与引援建议 (Recruitment Gaps)】");
                    foreach (var g in t.RecruitmentGaps)
                    {
                        sb.AppendLine($"    + 优先补强 {g.ProfileSummary} — 当前首发分 {g.CurrentWeakestScore:F1}，补强后预计整体提升 +{g.EstimatedGain:F1}");
                    }
                    sb.AppendLine();
                }
            }

            return sb.ToString();
        }

        private static string ZhMentality(FmMentality m)
        {
            switch (m)
            {
                case FmMentality.VeryDefensive: return "死守";
                case FmMentality.Defensive: return "防守";
                case FmMentality.Cautious: return "谨慎";
                case FmMentality.Balanced: return "平衡";
                case FmMentality.Positive: return "积极";
                case FmMentality.Attacking: return "进攻";
                case FmMentality.VeryAttacking: return "全力进攻";
                default: return "默认";
            }
        }

        private static string ZhAxis(FmTeamInstruction ax)
        {
            switch (ax)
            {
                case FmTeamInstruction.LineOfEngagement: return "遇敌线";
                case FmTeamInstruction.DefensiveLine: return "防线高度";
                case FmTeamInstruction.DefensiveLineBehaviour: return "防线行为";
                case FmTeamInstruction.PressingTrigger: return "逼抢频率";
                case FmTeamInstruction.DefensiveTransition: return "丢球转换";
                case FmTeamInstruction.Tackling: return "抢断方式";
                case FmTeamInstruction.PassingDirectness: return "传球直接度";
                case FmTeamInstruction.Tempo: return "比赛节奏";
                case FmTeamInstruction.AttackingTransition: return "夺球转换";
                case FmTeamInstruction.TeamWidth: return "进攻宽度";
                case FmTeamInstruction.CreativeFreedom: return "创造自由度";
                case FmTeamInstruction.BuildUpStrategy: return "后场出球";
                case FmTeamInstruction.Dribbling: return "盘带突破";
                case FmTeamInstruction.PassReception: return "接球方式";
                case FmTeamInstruction.Patience: return "禁区耐心";
                case FmTeamInstruction.CrossingStyle: return "传中方式";
                default: return ax.ToString();
            }
        }

        private static string ZhOption(FmTeamInstructionOption opt)
        {
            switch (opt)
            {
                case FmTeamInstructionOption.LineOfEngagementHigh: return "高位逼抢线";
                case FmTeamInstructionOption.LineOfEngagementMid: return "中位逼抢线";
                case FmTeamInstructionOption.LineOfEngagementLow: return "低位防线";
                case FmTeamInstructionOption.DefensiveLineMuchHigher: return "极高防线";
                case FmTeamInstructionOption.DefensiveLineHigherDefensiveLine: return "较高防线";
                case FmTeamInstructionOption.DefensiveLineStandard: return "标准防线";
                case FmTeamInstructionOption.DefensiveLineDeeper: return "较低防线";
                case FmTeamInstructionOption.DefensiveLineMuchDeeper: return "极低防线";
                case FmTeamInstructionOption.HoldLine: return "造越位/前顶";
                case FmTeamInstructionOption.DropOff: return "后撤防身后";
                case FmTeamInstructionOption.PressingIntensityMuchHigher: return "极高逼抢";
                case FmTeamInstructionOption.PressingIntensityHigher: return "更高逼抢";
                case FmTeamInstructionOption.PressingIntensityLower: return "较少逼抢";
                case FmTeamInstructionOption.PressingIntensityMuchLower: return "极少逼抢";
                case FmTeamInstructionOption.DefenceTransitionCounterpress: return "立即反抢";
                case FmTeamInstructionOption.DefenceTransitionRegroup: return "迅速回撤重组";
                case FmTeamInstructionOption.GetStuckIn: return "积极上抢";
                case FmTeamInstructionOption.StayOnFeet: return "尽量站稳脚跟";
                case FmTeamInstructionOption.PassingStyleMuchShorter: return "极短传";
                case FmTeamInstructionOption.PassingStyleShorter: return "短传渗透";
                case FmTeamInstructionOption.PassingStyleMoreDirect: return "更直接传球";
                case FmTeamInstructionOption.PassingStyleMuchMoreDirect: return "长传冲吊";
                case FmTeamInstructionOption.MuchHigherTempo: return "极快节奏";
                case FmTeamInstructionOption.HigherTempo: return "更快节奏";
                case FmTeamInstructionOption.LowerTempo: return "较慢节奏";
                case FmTeamInstructionOption.MuchLowerTempo: return "极慢节奏";
                case FmTeamInstructionOption.AttackTransitionCounter: return "快速反击";
                case FmTeamInstructionOption.AttackTransitionHoldShape: return "保持阵型";
                case FmTeamInstructionOption.SetupMuchNarrowerInPossession: return "极窄";
                case FmTeamInstructionOption.SetupNarrowerInPossession: return "偏窄";
                case FmTeamInstructionOption.SetupWiderInPossession: return "偏宽";
                case FmTeamInstructionOption.SetupMuchWiderInPossession: return "极宽";
                case FmTeamInstructionOption.BeMoreExpressive: return "更富创造力";
                case FmTeamInstructionOption.BeMoreDisciplined: return "严守纪律";
                case FmTeamInstructionOption.PlayThroughPress: return "短传破逼抢";
                case FmTeamInstructionOption.BypassPress: return "长传绕开逼抢";
                case FmTeamInstructionOption.RunAtDefence: return "多带球突破";
                case FmTeamInstructionOption.DribbleLess: return "减少盘带";
                case FmTeamInstructionOption.PassingReceptionIntoSpace: return "多传身后空当";
                case FmTeamInstructionOption.PassingReceptionIntoFeet: return "多传脚下";
                case FmTeamInstructionOption.WorkBallIntoBox: return "耐心打入禁区";
                case FmTeamInstructionOption.HitEarlyCrosses: return "提前传中";
                case FmTeamInstructionOption.LowCrosses: return "低平球传中";
                case FmTeamInstructionOption.WhippedCrosses: return "弧线球传中";
                case FmTeamInstructionOption.FloatCrosses: return "高球吊中";
                default: return "标准/默认";
            }
        }
    }
}
