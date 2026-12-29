using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// F-06 + F-19（2026-12-20 尘拍板）：按群系的精英倍率规则——
    ///   有下一地区的 7 个群系（进度顺序 Meadows→BlackForest→Swamp→Mountain→Plains→Mistlands→Ashlands）
    ///   精英不再额外乘生命/伤害倍率（×1.0：精英上限年按年份曲线自然落在下一群系普通上限 100~111% 血 / 101~109% 伤）；
    ///   DeepNorth（终局，无下一地区）/ Ocean（无自然下一地区，监工按尘授权暂定）/ 未知或 None 走 cfg 保底（默认 1.5 / 1.3）；
    ///   非精英恒 1；保底分支非法配置回落 1；体型（CombineBodyScale / SummonYearRules.EliteScale）零改动。
    /// </summary>
    public sealed class EliteBiomeScaleRulesTests
    {
        [Theory]
        [InlineData("Meadows", true)]
        [InlineData("BlackForest", true)]
        [InlineData("Swamp", true)]
        [InlineData("Mountain", true)]
        [InlineData("Plains", true)]
        [InlineData("Mistlands", true)]
        [InlineData("Ashlands", true)]
        [InlineData("DeepNorth", false)]
        [InlineData("Ocean", false)]
        [InlineData("None", false)]
        [InlineData("UnknownBiome", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void HasNextRegion_TruthTable(string biomeKey, bool expected)
        {
            Assert.Equal(expected, MonsterScalingRules.HasNextRegion(biomeKey));
        }

        [Theory]
        [InlineData("Meadows", 1.5f)]
        [InlineData("BlackForest", 1.5f)]
        [InlineData("Swamp", 1.3f)]
        [InlineData("Mountain", 1.3f)]
        [InlineData("Plains", 1.5f)]
        [InlineData("Mistlands", 1.3f)]
        [InlineData("Ashlands", 1.5f)]
        public void EliteWithNextRegion_ConfiguredIsIgnored_AlwaysOne(string biomeKey, float configured)
        {
            Assert.Equal(1f, MonsterScalingRules.EliteScaleForBiome(true, biomeKey, configured), 4);
        }

        [Theory]
        [InlineData("DeepNorth", 1.5f, 1.5f)]
        [InlineData("DeepNorth", 1.3f, 1.3f)]
        [InlineData("DeepNorth", 2.0f, 2.0f)]
        [InlineData("Ocean", 1.5f, 1.5f)]
        [InlineData("Ocean", 1.3f, 1.3f)]
        [InlineData("UnknownBiome", 1.5f, 1.5f)]
        [InlineData("None", 1.3f, 1.3f)]
        [InlineData("", 1.5f, 1.5f)]
        [InlineData(null, 1.3f, 1.3f)]
        public void EliteWithoutNextRegion_UsesConfiguredFallback(string biomeKey, float configured, float expected)
        {
            Assert.Equal(expected, MonsterScalingRules.EliteScaleForBiome(true, biomeKey, configured), 4);
        }

        [Theory]
        [InlineData("Meadows")]
        [InlineData("Ashlands")]
        [InlineData("DeepNorth")]
        [InlineData("Ocean")]
        [InlineData("UnknownBiome")]
        [InlineData(null)]
        public void NonElite_AlwaysOne_InEveryBiome(string biomeKey)
        {
            Assert.Equal(1f, MonsterScalingRules.EliteScaleForBiome(false, biomeKey, 1.5f), 4);
            Assert.Equal(1f, MonsterScalingRules.EliteScaleForBiome(false, biomeKey, 1.3f), 4);
            Assert.Equal(1f, MonsterScalingRules.EliteScaleForBiome(false, biomeKey, 2.0f), 4);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(0f)]
        [InlineData(-1.5f)]
        public void FallbackBranches_InvalidConfig_FallBackToOne(float bad)
        {
            foreach (string biomeKey in new[] { "DeepNorth", "Ocean", "UnknownBiome", "None", "", null })
            {
                Assert.Equal(1f, MonsterScalingRules.EliteScaleForBiome(true, biomeKey, bad), 4);
            }
            // 有下一地区的群系不读 cfg，无论配置如何都是 1
            Assert.Equal(1f, MonsterScalingRules.EliteScaleForBiome(true, "Swamp", bad), 4);
        }

        [Fact]
        public void Defaults_Unchanged_FallbackStill1Point5And1Point3()
        {
            Assert.Equal(1.5f, MonsterScalingRules.DefaultEliteHealthMult, 4);
            Assert.Equal(1.3f, MonsterScalingRules.DefaultEliteDamageMult, 4);
            Assert.Equal(MonsterScalingRules.DefaultEliteHealthMult,
                MonsterScalingRules.EliteScaleForBiome(true, "DeepNorth", MonsterScalingRules.DefaultEliteHealthMult), 4);
            Assert.Equal(MonsterScalingRules.DefaultEliteDamageMult,
                MonsterScalingRules.EliteScaleForBiome(true, "Ocean", MonsterScalingRules.DefaultEliteDamageMult), 4);
            // 有下一地区的 7 个群系：即使 cfg 是默认 1.5/1.3，精英系数也是 1
            foreach (string biomeKey in new[] { "Meadows", "BlackForest", "Swamp", "Mountain", "Plains", "Mistlands", "Ashlands" })
            {
                Assert.Equal(1f, MonsterScalingRules.EliteScaleForBiome(true, biomeKey, MonsterScalingRules.DefaultEliteHealthMult), 4);
                Assert.Equal(1f, MonsterScalingRules.EliteScaleForBiome(true, biomeKey, MonsterScalingRules.DefaultEliteDamageMult), 4);
            }
        }

        [Fact]
        public void BodyScale_Untouched_EliteBodyScaleStill1Point15()
        {
            // 「体型不管」：精英体型（×1.15）与年份体型取大不叠乘的既有口径零改动
            Assert.Equal(1.15f, SummonYearRules.EliteScale, 4);
            Assert.Equal(1.15f, MonsterScalingRules.CombineBodyScale(1f, true, SummonYearRules.EliteScale), 4);
        }
    }
}
