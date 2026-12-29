using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class SoulModelsTests
    {
        [Theory]
        [InlineData("W01", 8)]
        [InlineData("W18", 14)]
        [InlineData("W15", 5)]
        [InlineData("W16", 1)]
        [InlineData("B01", 0)]
        [InlineData("", 0)]
        [InlineData(null, 0)]
        public void Count_ReturnsExpectedModelCount(string soulId, int expected)
        {
            Assert.Equal(expected, SoulModels.Count(soulId));
        }

        [Fact]
        public void NameAt_ClampsTierBounds_AndReturnsNullForUnknownSoul()
        {
            Assert.Equal("木剑", SoulModels.NameAt("W01", 0));
            Assert.Equal("木剑", SoulModels.NameAt("W01", -10));
            Assert.Equal("金剑", SoulModels.NameAt("W01", 7));
            Assert.Equal("金剑", SoulModels.NameAt("W01", 99));
            Assert.Null(SoulModels.NameAt("B01", 0));
        }

        [Fact]
        public void EffectiveTier_AndCurrentName_ClampTierAndFallbackForNonWeaponSouls()
        {
            Assert.Equal(3, SoulModels.EffectiveTier("W01", 3));
            Assert.Equal(7, SoulModels.EffectiveTier("W01", 99));
            Assert.Equal(0, SoulModels.EffectiveTier("W01", -3));
            Assert.Equal(0, SoulModels.EffectiveTier("W16", 5));

            Assert.Equal("银剑", SoulModels.CurrentName("W01", 3, "剑"));
            Assert.Equal("疾风狼", SoulModels.CurrentName("B01", 2, "疾风狼"));
        }

        [Fact]
        public void RollModelTier_UsesInjectedRngForMultiTier_AndSkipsRngForSingleOrNone()
        {
            int rolled = SoulModels.RollModelTier("W01", count =>
            {
                Assert.Equal(8, count);
                return 5;
            });
            Assert.Equal(5, rolled);

            Assert.Equal(0, SoulModels.RollModelTier("W16", _ => throw new InvalidOperationException("single tier should not roll")));
            Assert.Equal(0, SoulModels.RollModelTier("B01", _ => throw new InvalidOperationException("non-weapon should not roll")));
        }

        [Theory]
        [InlineData("", "", 0, "未觉醒")]
        [InlineData("W01", "weapon", 5, "迷雾行者")]
        [InlineData("W01", "weapon", 0, "木剑")]
        [InlineData("B01", "beast", 0, "疾风狼")]
        [InlineData("S01", "boss", 0, "赤血灵鹿")]
        [InlineData("UNKNOWN_99", "weapon", 0, "UNKNOWN_99")]
        public void ResolveSoulName_DerivesLiveNameFromWuhunIdAndModelTier(
            string soulId, string category, int modelTier, string expected)
        {
            Assert.Equal(expected, SoulModels.ResolveSoulName(soulId, category, modelTier, "未觉醒"));
        }
    }
}
