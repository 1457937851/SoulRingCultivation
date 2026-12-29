using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class RingAffixDerivationTests
    {
        [Fact]
        public void Compute_SumsHpDmgPhysiqueWithCap05_AndCapsEachResistanceIndividually()
        {
            // stout: RingHp=15, Physique=true
            // sharp: RingDmg=10
            // heavy: RingDmg=15
            // flame: ResFire=5
            // ironwall: ResBlunt=5, Physique=true
            // plated: ResBlunt=5
            // ironscale: ResSlash=5
            // hide: ResPierce=5
            // bark: ResChop=5
            // frost: ResFrost=5
            // thunder: ResLightning=5
            // poison: ResPoison=5
            var rings = new List<AbsorbedRingRecord>
            {
                new AbsorbedRingRecord
                {
                    Slot = 2,
                    Year = 1000,
                    AffixIds = new List<string> { "heavy", "ironwall", "plated", "ironscale", "hide", "bark" }
                },
                new AbsorbedRingRecord
                {
                    Slot = 1,
                    Year = 400,
                    AffixIds = new List<string> { "stout", "sharp", "flame", "frost", "thunder", "poison" }
                }
            };

            // 1) 默认 ResistCap = 60%
            var bonus = RingAffixCalculator.Compute(rings, 60f);
            Assert.Equal(15f, bonus.HpPct, 3);
            Assert.Equal(25f, bonus.DmgPct, 3); // 10 + 15
            Assert.Equal(0.10f, bonus.PhysiqueBonus, 4); // stout + ironwall = 2 * 0.05
            Assert.Equal(10f, bonus.ResBlunt, 3); // ironwall + plated
            Assert.Equal(5f, bonus.ResSlash, 3);
            Assert.Equal(5f, bonus.ResPierce, 3);
            Assert.Equal(5f, bonus.ResChop, 3);
            Assert.Equal(5f, bonus.ResFire, 3);
            Assert.Equal(5f, bonus.ResFrost, 3);
            Assert.Equal(5f, bonus.ResLightning, 3);
            Assert.Equal(5f, bonus.ResPoison, 3);

            // 2) 自定义较低 ResistCap = 8%，逐项封顶（只有 blunt 10 -> 8，其余 5 不受影响）
            var capped = RingAffixCalculator.Compute(rings, 8f);
            Assert.Equal(8f, capped.ResBlunt, 3);
            Assert.Equal(5f, capped.ResFire, 3);
        }

        [Fact]
        public void Compute_CapsPhysiqueBonusAtHalf_AndSkipsUnknownAffixes()
        {
            var rings = new List<AbsorbedRingRecord>();
            // 12 个 Physique 词缀（0.05 * 12 = 0.60），必须封顶在 0.50f
            for (int i = 1; i <= 6; i++)
            {
                rings.Add(new AbsorbedRingRecord
                {
                    Slot = i,
                    Year = 500 * i,
                    AffixIds = new List<string> { "stout", "tough", "unknown_affix_id" }
                });
            }

            var bonus = RingAffixCalculator.Compute(rings, 60f);
            Assert.Equal(90f, bonus.HpPct, 3); // 6 * 15
            Assert.Equal(0.5f, bonus.PhysiqueBonus, 4);
        }

        [Fact]
        public void Compute_ReactsImmediatelyToCatalogBalanceChanges()
        {
            var rings = new List<AbsorbedRingRecord>
            {
                new AbsorbedRingRecord { Slot = 1, Year = 500, AffixIds = new List<string> { "stout", "flame" } }
            };

            // 模拟未来调表：stout RingHp 从 15 改为 25，flame ResFire 从 5 改为 12
            var customTable = new Dictionary<string, AffixDef>
            {
                { "stout", new AffixDef("stout", "壮硕", 40f, 0f, 25f, 0f, null, 0f, true) },
                { "flame", new AffixDef("flame", "烈焰", 0f, 5f, 0f, 0f, "fire", 12f, false) }
            };

            var bonus = RingAffixCalculator.Compute(rings, 60f, id => customTable.TryGetValue(id, out var d) ? d : null);
            Assert.Equal(25f, bonus.HpPct, 3);
            Assert.Equal(12f, bonus.ResFire, 3);
            Assert.Equal(0.05f, bonus.PhysiqueBonus, 4);
        }
    }
}
