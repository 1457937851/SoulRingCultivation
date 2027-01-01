using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 角色面板「可吸收魂环」行年份显示单源（2026-12-30 尘拍板；spec §3.7 / §3.9）：
    // 阈值 ≥ 10000 转「万」（AwayFromZero 保留 1 位）；单位段自带「 年」/「 万年」（防「150.0万 年」双单位）。
    public sealed class ShockYearFormatRulesTests
    {
        [Theory]
        [InlineData(0, "0", " 年", "0 年")]
        [InlineData(423, "423", " 年", "423 年")]
        [InlineData(9999, "9999", " 年", "9999 年")]
        [InlineData(10000, "1", " 万年", "1 万年")]
        [InlineData(12500, "1.3", " 万年", "1.3 万年")]
        [InlineData(1500000, "150", " 万年", "150 万年")]
        [InlineData(1234567, "123.5", " 万年", "123.5 万年")]
        public void YearText_UsesWanAtTenThousand_WithSingleUnitToken(int year, string num, string unit, string full)
        {
            Assert.Equal(num, ShockYearFormatRules.NumberText(year));
            Assert.Equal(unit, ShockYearFormatRules.UnitText(year));
            Assert.Equal(full, ShockYearFormatRules.Text(year));
            // 防「150.0万 年」这类双单位/空格断裂：整段只出现一次「年」字
            Assert.Equal(1, CountOf(full, "年"));
            Assert.DoesNotContain("万 年", full);
        }

        [Theory]
        [InlineData(634.5f, 634)]      // 代表例：槽 1 基础上限 423 × +50% = 634.5 ⇒ 显示 634（不是 635）
        [InlineData(634.99f, 634)]     // 向下取整，不四舍五入
        [InlineData(423.0f, 423)]
        [InlineData(1760.4f, 1760)]
        [InlineData(486.45f, 486)]     // 槽 1 +15% cfg 加成：423×1.15 = 486.45 ⇒ 486（旧 0.# 会显示 486.5）
        [InlineData(0.9f, 0)]          // 不足 1 年 ⇒ 0（不会虚报可吸 1 年）
        [InlineData(0f, 0)]
        [InlineData(-5f, 0)]
        [InlineData(float.NaN, 0)]
        [InlineData(float.PositiveInfinity, 0)]
        public void CapYearToInt_AlwaysFloors_NeverRoundsUp(float cap, int expected)
        {
            // 2026-12-30 审察第 1 轮必须改：向上取整会让「当前可扛」多报 1 年（吸那一年必触发震荡，池小时还会震死），
            // 与 O-2(b)「临界年不可承受」冲突 ⇒ 一律 floor。
            Assert.Equal(expected, ShockYearFormatRules.CapYearToInt(cap));
        }

        [Fact]
        public void CapYearToInt_ClampedDynamicCap_MatchesPlanBAcceptableYear()
        {
            // 槽 1 / B=423 / E=B×1.5=634.5 / pool=100（SurvivableYear=542 < E）⇒ 动态上限被 E 钳住 ⇒ 显示 634（= 样图 C）
            float effCap = 423f * 1.5f;
            Assert.Equal(542, SoulShockRules.SurvivableYear(100f, 1, 423f));
            float dynamicCap = SoulShockRules.DynamicAbsorbCap(effCap, 100f, 1, 423f);
            Assert.Equal(634, ShockYearFormatRules.CapYearToInt(dynamicCap));
            Assert.Equal(634, ShockYearFormatRules.CapYearToInt(effCap));
            // 634 年（E=634.5 之下）不触发震荡；635 年在旧「四舍五入」口径下会显示 635 却越过 E（会震荡）
            Assert.False(SoulShockRules.RequiresShock(634, effCap));
            Assert.True(SoulShockRules.RequiresShock(635, effCap));
        }

        [Fact]
        public void Threshold_IsTenThousand_NotOneMillion()
        {
            Assert.Equal(10000, ShockYearFormatRules.WanThreshold);
            Assert.False(ShockYearFormatRules.IsWan(9999));
            Assert.True(ShockYearFormatRules.IsWan(10000));
            // 与成长路线面板的 ≥100 万口径区分（本类不复用 YearNumberText）
            Assert.Equal("1 万年", ShockYearFormatRules.Text(10000));
            Assert.Equal("10000 年", GrowthRoutePreviewRules.FormatYear(10000));
            Assert.NotEqual(GrowthRoutePreviewRules.FormatYear(10000), ShockYearFormatRules.Text(10000));
        }

        private static int CountOf(string s, string token)
        {
            int n = 0;
            int at = 0;
            while (true)
            {
                int i = s.IndexOf(token, at, System.StringComparison.Ordinal);
                if (i < 0) break;
                n++;
                at = i + token.Length;
            }
            return n;
        }
    }
}
