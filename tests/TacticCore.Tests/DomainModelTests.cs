using System;
using System.Linq;
using FM27Assistant.TacticCore;
using Xunit;

namespace FM27Assistant.TacticCore.Tests
{
    public class DomainModelTests
    {
        [Fact]
        public void ActiveFormationEnum_HasAll60ActiveFm27Formations_WithExactIds()
        {
            var active = Enum.GetValues<FmFormation>()
                .Where(f => f != FmFormation.NotSet)
                .ToArray();

            Assert.Equal(60, active.Length);
            Assert.Equal(2, (int)FmFormation.Formation532WB);
            Assert.Equal(29, (int)FmFormation.Formation4231DMWide);
            Assert.Equal(50, (int)FmFormation.Formation4141DMAsymmetricAMR);
            Assert.Equal(53, (int)FmFormation.Formation4141DMAsymmetricAML);
            Assert.Equal(65, (int)FmFormation.Formation3241);
        }

        [Fact]
        public void RoleEnums_HaveExact50IpRoles_And39OopRoles_WithExactFm27Bitmasks()
        {
            var ipRoles = Enum.GetValues<FmIpRole>().Where(r => r != FmIpRole.NoRole).ToArray();
            var oopRoles = Enum.GetValues<FmOopRole>().Where(r => r != FmOopRole.OPNoRole).ToArray();

            Assert.Equal(50, ipRoles.Length);
            Assert.Equal(39, oopRoles.Length);
            Assert.Equal(1UL, (ulong)FmIpRole.Goalkeeper);
            Assert.Equal(134217728UL, (ulong)FmIpRole.InsideForward);
            Assert.Equal(144115188075855872UL, (ulong)FmIpRole.MidfieldPlaymaker);
            Assert.Equal(1UL, (ulong)FmOopRole.OPGoalkeeper);
            Assert.Equal(35184372088832UL, (ulong)FmOopRole.OPSplittingOutletCentreForward);
        }

        [Fact]
        public void TeamInstructionOptionEnum_PreservesExactFm27UIntIds()
        {
            Assert.Equal(1146434657u, (uint)FmTeamInstructionOption.PassingStyleShorter);
            Assert.Equal(928473934u, (uint)FmTeamInstructionOption.DefenceTransitionCounterpress);
            Assert.Equal(2033537859u, (uint)FmTeamInstructionOption.LineOfEngagementHigh);
            Assert.Equal(1329018200u, (uint)FmTeamInstructionOption.DefensiveLineHigherDefensiveLine);
            Assert.Equal(542589235u, (uint)FmTeamInstructionOption.LowCrosses);
        }

        [Fact]
        public void SquadPlayer_GetFamiliarity_GuardsInvalidAndOutOfBoundsPositions()
        {
            var p = new SquadPlayer
            {
                PersonUid = 1001,
                Name = "Test Player",
                PositionFamiliarity = new int[25]
            };
            p.PositionFamiliarity[(int)FmPositionId.ST] = 20;

            Assert.Equal(20, p.GetFamiliarity(FmPositionId.ST));
            Assert.Equal(0, p.GetFamiliarity(FmPositionId.None));
            Assert.Equal(0, p.GetFamiliarity((FmPositionId)999));

            p.PositionFamiliarity = null;
            Assert.Equal(0, p.GetFamiliarity(FmPositionId.ST));
        }
    }
}
