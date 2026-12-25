using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using FM27Assistant.TacticCore;
using Xunit;

namespace FM27Assistant.TacticCore.Tests
{
    public class FormationCatalogTests
    {
        [Fact]
        public void All60Formations_HaveExactly11UniquePositions_WithGkAtSlot0()
        {
            var expected = Enum.GetValues<FmFormation>()
                .Where(f => f != FmFormation.NotSet)
                .ToHashSet();

            Assert.Equal(60, FormationCatalog.AllFormations.Count);
            foreach (var fId in expected)
            {
                var def = FormationCatalog.Get(fId);
                Assert.NotNull(def);
                Assert.Equal(fId, def.Id);
                Assert.Equal(11, def.Slots.Length);
                Assert.Equal(FmPositionId.GK, def.Slots[0]);

                var unique = new HashSet<FmPositionId>(def.Slots);
                Assert.Equal(11, unique.Count);
                for (int i = 1; i < 11; i++)
                {
                    Assert.InRange((int)def.Slots[i], (int)FmPositionId.DR, (int)FmPositionId.STL);
                }
            }
        }

        [Fact]
        public void PassesOopDefensiveFloor_RejectsTwoDefenderShapes_AcceptsBack3AndBack4()
        {
            Assert.False(FormationCatalog.Get(FmFormation.Formation235).PassesOopDefensiveFloor);
            Assert.False(FormationCatalog.Get(FmFormation.Formation244).PassesOopDefensiveFloor);

            Assert.True(FormationCatalog.Get(FmFormation.Formation442).PassesOopDefensiveFloor);
            Assert.True(FormationCatalog.Get(FmFormation.Formation4231DMWide).PassesOopDefensiveFloor);
            Assert.True(FormationCatalog.Get(FmFormation.Formation3421).PassesOopDefensiveFloor);
            Assert.True(FormationCatalog.Get(FmFormation.Formation532WB).PassesOopDefensiveFloor);
            Assert.True(FormationCatalog.Get(FmFormation.Formation352).PassesOopDefensiveFloor);
            Assert.True(FormationCatalog.Get(FmFormation.Formation433DMWide).PassesOopDefensiveFloor);
        }

        [Fact]
        public void AsymmetricFormations_AreFlaggedAndFilteredWhenDisabled()
        {
            Assert.True(FormationCatalog.Get(FmFormation.Formation4141DMAsymmetricAMR).IsAsymmetric);
            Assert.True(FormationCatalog.Get(FmFormation.Formation4141DMAsymmetricAML).IsAsymmetric);
            Assert.False(FormationCatalog.Get(FmFormation.Formation442).IsAsymmetric);
            Assert.False(FormationCatalog.Get(FmFormation.Formation4231DMWide).IsAsymmetric);

            var symOnly = FormationCatalog.GetLegalPairs(allowAsymmetric: false);
            Assert.DoesNotContain(symOnly, p => p.Ip.IsAsymmetric || p.Oop.IsAsymmetric);

            var withAsym = FormationCatalog.GetLegalPairs(allowAsymmetric: true);
            Assert.Contains(withAsym, p => p.Ip.IsAsymmetric || p.Oop.IsAsymmetric);
            Assert.True(withAsym.Count > symOnly.Count);
        }

        [Fact]
        public void CanonicalPairLegality_EnforcesTransitionEnvelopeAndOopFloor()
        {
            var f442 = FormationCatalog.Get(FmFormation.Formation442);
            var f4231Dm = FormationCatalog.Get(FmFormation.Formation4231DMWide);
            var f235 = FormationCatalog.Get(FmFormation.Formation235);

            // Identical OOP-valid formations are always legal
            Assert.True(FormationCatalog.IsCanonicalPairLegal(f442, f442));
            Assert.True(FormationCatalog.IsCanonicalPairLegal(f4231Dm, f4231Dm));

            // 2-defender shape is NEVER legal in OOP
            Assert.False(FormationCatalog.IsCanonicalPairLegal(f442, f235));
            Assert.False(FormationCatalog.IsCanonicalPairLegal(f235, f235));

            // Every returned legal pair must satisfy transition envelope (|dRow|<=2, |dCol|<=1, Manhattan<=2) and OOP floor
            foreach (var pair in FormationCatalog.GetLegalPairs(true))
            {
                Assert.True(pair.Oop.PassesOopDefensiveFloor);
                for (int i = 1; i < 11; i++)
                {
                    var a = FormationCatalog.GetCoord(pair.Ip.Slots[i]);
                    var b = FormationCatalog.GetCoord(pair.Oop.Slots[i]);
                    int dRow = Math.Abs(a.Row - b.Row);
                    int dCol = Math.Abs(a.Col - b.Col);
                    Assert.True(dRow <= 2 && dCol <= 1 && (dRow + dCol) <= 2,
                        $"Illegal transition {pair.Ip.CodeName}->{pair.Oop.CodeName} slot {i}: {pair.Ip.Slots[i]}->{pair.Oop.Slots[i]}");
                }
            }
        }

        [Fact]
        public void LegalPairsCount_IsSubstantialAndFast()
        {
            var sw = Stopwatch.StartNew();
            var pairs = FormationCatalog.GetLegalPairs(true);
            sw.Stop();

            Assert.True(pairs.Count >= 120, $"Expected >=120 legal dual-phase pairs, got {pairs.Count}");
            Assert.True(sw.ElapsedMilliseconds < 50, $"Expected <50ms, took {sw.ElapsedMilliseconds}ms");
        }

        [Fact]
        public void Formation4132DMNarrow_And_41311DM_UseFm27RightToLeftNativeSlotOrder()
        {
            var fIp = FormationCatalog.Get(FmFormation.Formation4132DMNarrow);
            var fOop = FormationCatalog.Get(FmFormation.Formation41311DMNarrow);

            // FM27 native right-to-left row order verified from live TacticalPositionsCombined:
            // 0:GK, 1:DR, 2:DCR, 3:DCL, 4:DL, 5:DMC, 6:MCR, 7:MC, 8:MCL, 9:STR/AMC, 10:STL/ST
            Assert.Equal(FmPositionId.DR, fIp.Slots[1]);
            Assert.Equal(FmPositionId.DCR, fIp.Slots[2]);
            Assert.Equal(FmPositionId.DCL, fIp.Slots[3]);
            Assert.Equal(FmPositionId.DL, fIp.Slots[4]);
            Assert.Equal(FmPositionId.MCR, fIp.Slots[6]);
            Assert.Equal(FmPositionId.MCL, fIp.Slots[8]);
            Assert.Equal(FmPositionId.STR, fIp.Slots[9]);
            Assert.Equal(FmPositionId.STL, fIp.Slots[10]);

            Assert.Equal(FmPositionId.AMC, fOop.Slots[9]);
            Assert.Equal(FmPositionId.ST, fOop.Slots[10]);
            Assert.True(FormationCatalog.IsCanonicalPairLegal(fIp, fOop));
        }

        [Fact]
        public void Formation424_UsesFourAttackersNotWideMidfielders()
        {
            var f424 = FormationCatalog.Get(FmFormation.Formation424);
            var f442 = FormationCatalog.Get(FmFormation.Formation442);

            Assert.Contains(FmPositionId.AMR, f424.Slots);
            Assert.Contains(FmPositionId.AML, f424.Slots);
            Assert.Contains(FmPositionId.STR, f424.Slots);
            Assert.Contains(FmPositionId.STL, f424.Slots);
            Assert.NotEqual(f442.ShapeSignature, f424.ShapeSignature);
        }
    }
}
