using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class MonsterScalingRulesTests
    {
        [Fact]
        public void ParseRangeAndParsePair_ParseValidRanges_AndRejectMalformed()
        {
            int min, max, emin, emax;
            Assert.True(MonsterScalingRules.ParseRange("10-400,500-900", out min, out max, out emin, out emax));
            Assert.Equal(10, min);
            Assert.Equal(400, max);
            Assert.Equal(500, emin);
            Assert.Equal(900, emax);

            // Clamps inverted or sub-1 bounds cleanly
            Assert.True(MonsterScalingRules.ParseRange("0-0,0-0", out min, out max, out emin, out emax));
            Assert.Equal(1, min);
            Assert.Equal(2, max);
            Assert.Equal(1, emin);
            Assert.Equal(2, emax);

            Assert.False(MonsterScalingRules.ParseRange("bad", out min, out max, out emin, out emax));
            Assert.False(MonsterScalingRules.ParseRange("10-400", out min, out max, out emin, out emax));
            Assert.False(MonsterScalingRules.ParseRange(null, out min, out max, out emin, out emax));

            int a, b;
            Assert.True(MonsterScalingRules.ParsePair(" 50 - 1200 ", out a, out b));
            Assert.Equal(50, a);
            Assert.Equal(1200, b);
            Assert.False(MonsterScalingRules.ParsePair("10-20-30", out a, out b));
        }

        [Fact]
        public void RollWeighted_BiasesTowardLowerYearsWhenSkewExceedsOne()
        {
            // u=0.5, skew=2.2 => 0.5^2.2 ~= 0.2176 => 10 + round(0.2176 * 390) = 95
            int medianBiased = MonsterScalingRules.RollWeighted(10, 400, 2.2f, 0.5f);
            Assert.Equal(95, medianBiased);

            // u=0 -> min, u=1 -> max
            Assert.Equal(10, MonsterScalingRules.RollWeighted(10, 400, 2.2f, 0f));
            Assert.Equal(400, MonsterScalingRules.RollWeighted(10, 400, 2.2f, 1f));
            Assert.Equal(50, MonsterScalingRules.RollWeighted(50, 50, 2.2f, 0.7f));
        }

        // ---------- S17 ③：年份 → 体型（线性到上限；精英取大不叠乘） ----------

        [Theory]
        [InlineData(10, 10, 400, 1.25f, 1.0f)]      // 地区下限年 -> 1.0
        [InlineData(400, 10, 400, 1.25f, 1.25f)]    // 地区上限年 -> 上限 1.25
        [InlineData(205, 10, 400, 1.25f, 1.125f)]   // 中点 -> 1.125（线性）
        [InlineData(5, 10, 400, 1.25f, 1.0f)]       // 年份低于下限 -> 1.0（不缩身）
        [InlineData(1000, 10, 400, 1.25f, 1.25f)]   // 高于上限 -> 钳到上限
        [InlineData(1200, 1200, 4000, 1.25f, 1.0f)]  // S19 沼泽新普通下限 1200 -> 1.0
        [InlineData(4050, 1200, 4000, 1.25f, 1.25f)] // 越界仍钳上限
        public void YearBodyScale_LinearFromLowerBoundToOneToUpperBoundToCap(
            int year, int min, int max, float cap, float expected)
        {
            Assert.Equal(expected, MonsterScalingRules.YearBodyScale(year, min, max, cap), 4);
        }

        [Fact]
        public void YearBodyScale_UpperCapOne_DisablesGrowth_AndDegenerateRangeIsOne()
        {
            // 上限键 = 1.0 ⇒ 年份体型成长关闭（所有年份都是 1.0）
            Assert.Equal(1f, MonsterScalingRules.YearBodyScale(400, 10, 400, 1f), 4);
            Assert.Equal(1f, MonsterScalingRules.YearBodyScale(205, 10, 400, 1f), 4);
            Assert.Equal(1f, MonsterScalingRules.YearBodyScale(10, 10, 400, 1f), 4);
            // 退化区间 min>=max 一律 1.0（防除零）
            Assert.Equal(1f, MonsterScalingRules.YearBodyScale(100, 100, 100, 1.25f), 4);
            // 非法上限（<1 / NaN）回落 1.0，绝不缩身
            Assert.Equal(1f, MonsterScalingRules.YearBodyScale(400, 10, 400, 0.5f), 4);
            Assert.Equal(1f, MonsterScalingRules.YearBodyScale(400, 10, 400, float.NaN), 4);
            Assert.Equal(MonsterScalingRules.DefaultYearScaleMax, 1.25f, 4);
        }

        [Theory]
        [InlineData(1.0f, false, 1.0f)]
        [InlineData(1.125f, false, 1.125f)]
        [InlineData(1.25f, false, 1.25f)]
        [InlineData(1.0f, true, 1.15f)]    // 年份 1.0 + 精英 -> 精英 1.15（不叠乘）
        [InlineData(1.10f, true, 1.15f)]   // 年份 < 精英 -> 取精英 1.15
        [InlineData(1.15f, true, 1.15f)]   // 相等
        [InlineData(1.20f, true, 1.20f)]   // 年份 > 精英 -> 取年份
        [InlineData(1.25f, true, 1.25f)]   // 上限年精英 -> 1.25（非 1.4375）
        public void CombineBodyScale_EliteTakesMax_NotProduct(float yearScale, bool elite, float expected)
        {
            float actual = MonsterScalingRules.CombineBodyScale(yearScale, elite, 1.15f);
            Assert.Equal(expected, actual, 4);
            if (elite)
            {
                Assert.True(actual <= 1.25f, "叠乘会到 1.44 级别；max 语义不该超过年份上限");
            }
        }

        [Theory]
        [InlineData(5, 1.0f, 1.0f)]
        [InlineData(10, 1.0f, 1.0f)]
        [InlineData(100, 1.35f, 1.15f)]
        [InlineData(1000, 1.70f, 1.30f)]
        [InlineData(10000, 2.05f, 1.45f)]
        [InlineData(100000, 2.40f, 1.60f)]
        public void HpAndDmgMult_FollowLog10YearCurve(int year, float expectedHp, float expectedDmg)
        {
            Assert.Equal(expectedHp, MonsterScalingRules.HpMult(year), 3);
            Assert.Equal(expectedDmg, MonsterScalingRules.DmgMult(year), 3);
        }

        [Fact]
        public void DefaultBiomeRanges_ChainFromPreviousUpperBound_S19()
        {
            // S19 生态二批（2026-12-17 尘拍板）：第一个地区（青青草原）不变；后续每地区普通下限 = 上一地区普通上限；
            // 精英区间一律不动（逐地区 emin > max 仍成立）。
            Assert.Equal("10-400,500-900", MonsterScalingRules.DefaultBiomeRanges["Meadows"]);
            Assert.Equal("400-1200,1500-2500", MonsterScalingRules.DefaultBiomeRanges["BlackForest"]);
            Assert.Equal("1200-4000,5000-8000", MonsterScalingRules.DefaultBiomeRanges["Swamp"]);
            Assert.Equal("4000-12000,15000-25000", MonsterScalingRules.DefaultBiomeRanges["Mountain"]);
            Assert.Equal("12000-20000,25000-45000", MonsterScalingRules.DefaultBiomeRanges["Plains"]);
            Assert.Equal("20000-80000,90000-150000", MonsterScalingRules.DefaultBiomeRanges["Mistlands"]);
            Assert.Equal("80000-300000,350000-600000", MonsterScalingRules.DefaultBiomeRanges["Ashlands"]);
            Assert.Equal("12000-20000,25000-35000", MonsterScalingRules.DefaultBiomeRanges["Ocean"]);
            // 极北之地是终局生态：普通 30万~45万年，精英 50万~150万年（精英上限越过百万年档）
            Assert.Equal("300000-450000,500000-1500000", MonsterScalingRules.DefaultBiomeRanges["DeepNorth"]);
            Assert.Equal(9, MonsterScalingRules.DefaultBiomeRanges.Count);
        }

        // 区间衔接锁（S19）：青青草原 10-400 不变；按推进顺序后一地区普通下限 == 上一地区普通上限；
        // 海洋沿平原区间；所有生态精英下限仍严格高于普通上限（精英区间未动）。
        [Fact]
        public void DefaultBiomeRanges_EachRegionStartsAtPreviousRegionUpperBound_AndEliteUnchanged()
        {
            string[] chain = { "Meadows", "BlackForest", "Swamp", "Mountain", "Plains", "Mistlands", "Ashlands", "DeepNorth" };
            int prevMax = 0;
            int[] expectedMax = { 400, 1200, 4000, 12000, 20000, 80000, 300000, 450000 };
            int[] expectedEliteMin = { 500, 1500, 5000, 15000, 25000, 90000, 350000, 500000 };
            int[] expectedEliteMax = { 900, 2500, 8000, 25000, 45000, 150000, 600000, 1500000 };
            for (int i = 0; i < chain.Length; i++)
            {
                int min, max, emin, emax;
                Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange(chain[i], out min, out max, out emin, out emax), chain[i]);
                Assert.Equal(i == 0 ? 10 : prevMax, min);
                Assert.Equal(expectedMax[i], max);
                Assert.Equal(expectedEliteMin[i], emin);
                Assert.Equal(expectedEliteMax[i], emax);
                Assert.True(emin > max, chain[i] + " 精英下限未高于普通上限");
                prevMax = max;
            }
            // 海洋沿平原（监工裁定可推翻）：普通区间与平原一致，精英 25000-35000 不动
            int oMin, oMax, oEmin, oEmax;
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("Ocean", out oMin, out oMax, out oEmin, out oEmax));
            Assert.Equal("12000-20000", oMin + "-" + oMax);
            Assert.Equal("25000-35000", oEmin + "-" + oEmax);
            Assert.True(oEmin > oMax);
        }

        [Fact]
        public void TryGetDefaultBiomeRange_ReturnsParsedBounds_AndRejectsUnknownBiome()
        {
            string spec;
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("DeepNorth", out spec));
            Assert.Equal("300000-450000,500000-1500000", spec);
            Assert.False(MonsterScalingRules.TryGetDefaultBiomeRange("Atlantis", out spec));
            Assert.False(MonsterScalingRules.TryGetDefaultBiomeRange(null, out spec));

            int min, max, emin, emax;
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("DeepNorth", out min, out max, out emin, out emax));
            Assert.Equal(300000, min);
            Assert.Equal(450000, max);
            Assert.Equal(500000, emin);
            Assert.Equal(1500000, emax);

            Assert.False(MonsterScalingRules.TryGetDefaultBiomeRange("Atlantis", out min, out max, out emin, out emax));
        }

        [Fact]
        public void DeepNorth_OutranksAshlands_OnEveryBoundAndLogCurve()
        {
            int dnMin, dnMax, dnEmin, dnEmax;
            int ashMin, ashMax, ashEmin, ashEmax;
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("DeepNorth", out dnMin, out dnMax, out dnEmin, out dnEmax));
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("Ashlands", out ashMin, out ashMax, out ashEmin, out ashEmax));

            // S19 区间重构后：极北普通下限 30万 == 灰烬普通上限 30万（衔接）；极北下限严格高于灰烬下限 8万。
            // 四档均严格大于（保「终局生态最强」原意）。
            Assert.True(dnMin > ashMin);
            Assert.True(dnMin == ashMax);
            Assert.True(dnMax > ashMax);
            Assert.True(dnEmin > ashEmin);
            Assert.True(dnEmax > ashEmax);

            // 年份对数强度：下限档严格高于灰烬下限，上限各档仍必须严格高于灰烬之地
            Assert.True(MonsterScalingRules.HpMult(dnMin) > MonsterScalingRules.HpMult(ashMin));
            Assert.True(MonsterScalingRules.HpMult(dnMax) > MonsterScalingRules.HpMult(ashMax));
            Assert.True(MonsterScalingRules.HpMult(dnEmax) > MonsterScalingRules.HpMult(ashEmax));
            Assert.True(MonsterScalingRules.DmgMult(dnMin) > MonsterScalingRules.DmgMult(ashMin));
            Assert.True(MonsterScalingRules.DmgMult(dnMax) > MonsterScalingRules.DmgMult(ashMax));
            Assert.True(MonsterScalingRules.DmgMult(dnEmax) > MonsterScalingRules.DmgMult(ashEmax));
        }

        [Fact]
        public void DeepNorth_IsTheStrongestEndgame_AmongAllNineBiomes()
        {
            int dnMax, dnEmin, dnEmax;
            int ignore;
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("DeepNorth", out ignore, out dnMax, out dnEmin, out dnEmax));

            foreach (var kv in MonsterScalingRules.DefaultBiomeRanges)
            {
                if (kv.Key == "DeepNorth") continue;
                int min, max, emin, emax;
                Assert.True(MonsterScalingRules.ParseRange(kv.Value, out min, out max, out emin, out emax));
                Assert.True(dnMax > max, kv.Key + " 普通上限未低于极北");
                Assert.True(dnEmax > emax, kv.Key + " 精英上限未低于极北");
                Assert.True(MonsterScalingRules.HpMult(dnEmax) > MonsterScalingRules.HpMult(emax), kv.Key + " 血量强度未低于极北");
                Assert.True(MonsterScalingRules.DmgMult(dnEmax) > MonsterScalingRules.DmgMult(emax), kv.Key + " 伤害强度未低于极北");
            }

            // 终局最强档位：普通上限仍是十万年档；精英下限十万年；精英上限已越过百万年门槛（150 万年）
            Assert.Equal("十万年", MonsterScalingRules.TierName(dnMax));
            Assert.Equal("十万年", MonsterScalingRules.TierName(dnEmin));
            Assert.Equal("百万年", MonsterScalingRules.TierName(dnEmax));
        }

        // 百万年档激活：极北精英上限 150 万年是当前唯一能刷出百万年魂环的年份来源，
        // 其倍率同时被《数值表.md》§1 的 1,500,000 行引用（保留两位小数），两处同改。
        [Fact]
        public void MillionYearBand_MultipliersMatchDocumentedTwoDecimals()
        {
            Assert.Equal(2.81, System.Math.Round(MonsterScalingRules.HpMult(1500000), 2), 2);
            Assert.Equal(1.78, System.Math.Round(MonsterScalingRules.DmgMult(1500000), 2), 2);
            Assert.Equal("百万年", MonsterScalingRules.TierName(1500000));
            Assert.Equal(5, MonsterScalingRules.RingTierIndex(1500000));
        }

        [Theory]
        [InlineData(10, "十年")]
        [InlineData(99, "十年")]
        [InlineData(100, "百年")]
        [InlineData(1000, "千年")]
        [InlineData(10000, "万年")]
        [InlineData(100000, "十万年")]
        [InlineData(1000000, "百万年")]
        public void TierName_AndYearText_FormatAllBrackets(int year, string expectedTier)
        {
            Assert.Equal(expectedTier, MonsterScalingRules.TierName(year));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(50, 0)]
        [InlineData(99, 0)]
        [InlineData(100, 1)]
        [InlineData(500, 1)]
        [InlineData(999, 1)]
        [InlineData(1000, 2)]
        [InlineData(9999, 2)]
        [InlineData(10000, 3)]
        [InlineData(99999, 3)]
        [InlineData(100000, 4)]
        [InlineData(999999, 4)]
        [InlineData(1000000, 5)]
        [InlineData(5000000, 5)]
        public void RingTierIndex_MapsAllSixBracketsWithBoundaries(int year, int expectedTier)
        {
            Assert.Equal(expectedTier, MonsterScalingRules.RingTierIndex(year));
        }

        [Theory]
        [InlineData(50, 0)]
        [InlineData(500, 1)]
        [InlineData(5000, 2)]
        [InlineData(50000, 3)]
        [InlineData(500000, 4)]
        [InlineData(1000000, 5)]
        public void RingTierIndex_MapsExactDropRingTestYears(int year, int expectedTier)
        {
            // 锁定 dd_dropring 端内回归的六个精确年份→档位映射，避免换档材质缓存串档
            Assert.Equal(expectedTier, MonsterScalingRules.RingTierIndex(year));
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(50, false)]
        [InlineData(99, false)]
        [InlineData(100, false)]
        [InlineData(999, false)]
        [InlineData(1000, false)]
        [InlineData(9999, false)]
        [InlineData(10000, true)]
        [InlineData(50000, true)]
        [InlineData(99999, true)]
        [InlineData(100000, false)]
        [InlineData(999999, false)]
        [InlineData(1000000, false)]
        [InlineData(5000000, false)]
        public void RingBodyHasGlow_OnlyBlackTier3(int year, bool expected)
        {
            // 万年黑档本体夜间加色光晕：仅 tier 3 开光晕，其余五档关（防止未来档位边界漂移误开光晕）
            Assert.Equal(expected, MonsterScalingRules.RingBodyHasGlow(year));
        }

        [Fact]
        public void YearText_FormatsNormalAndEliteDeterministically()
        {
            Assert.Equal("8,000年", MonsterScalingRules.YearText(8000, false));
            Assert.Equal("精英 25,000年", MonsterScalingRules.YearText(25000, true));
        }
    }
}
