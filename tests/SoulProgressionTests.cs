using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M8-16：注入测试会短暂改写 SoulProgression.ConfiguredTitleThresholds / ConfiguredTitles 静态字段，
    // 与 CharStatsViewModelTests（fallback 走 SoulProgression.Title）同放 StaticRuntimeState collection 串行，
    // 杜绝跨类并行时读到注入残留的假红窗口。
    [Collection("StaticRuntimeState")]
    public sealed class SoulProgressionTests
    {
        [Fact]
        public void ParseCaps_ParsesExactCsv_FallsBackOnGarbageOrInvalidSlots()
        {
            int[] exact = SoulProgression.ParseCaps("423,764,1760,5000,12000,20000,50000,80000,1500000");
            Assert.Equal(new[] { 423, 764, 1760, 5000, 12000, 20000, 50000, 80000, 1500000 }, exact);

            int[] fallback = SoulProgression.ParseCaps("garbage");
            Assert.Equal(new[] { 423, 764, 1760, 5000, 12000, 20000, 50000, 80000, 1500000 }, fallback);

            int[] partial = SoulProgression.ParseCaps("500,-10,2000");
            Assert.Equal(500, partial[0]);
            Assert.Equal(764, partial[1]);
            Assert.Equal(2000, partial[2]);
            Assert.Equal(1500000, partial[8]);
        }

        [Theory]
        [InlineData(1, 423)]
        [InlineData(9, 1500000)]
        [InlineData(0, 423)]
        [InlineData(-3, 423)]
        [InlineData(99, 1500000)]
        public void CapForSlot_ClampsSlotOneToNine(int slot, int expected)
        {
            Assert.Equal(expected, SoulProgression.CapForSlot(slot));
        }

        [Fact]
        public void Need_UsesSchemeACurve320TimesLv090_AndClampsLevelsBelowOne()
        {
            // 前期升级经验折扣（2026-12-19 方案 A）：Lv<20 ×0.45 ⇒ Need(1)=320×0.45=144，20 级起不变。
            Assert.Equal(144f, SoulProgression.Need(1), 2);
            Assert.Equal(144f, SoulProgression.Need(0), 2);
            Assert.Equal(144f, SoulProgression.Need(-5), 2);
            Assert.Equal(268.71f, SoulProgression.Need(2), 1);
            Assert.Equal(1143.83f, SoulProgression.Need(10), 1);
            Assert.Equal(4743.26f, SoulProgression.Need(20), 1);
            Assert.Equal(20008.83f, SoulProgression.Need(99), 1);
            Assert.True(SoulProgression.Need(20) > SoulProgression.Need(10));

            // 显式传曲线参数（默认折扣仍生效）：1 级 80×0.45=36、10 级 1790.98×0.45=805.94
            Assert.Equal(36f, SoulProgression.Need(1, 80f, 1.35f), 2);
            Assert.Equal(805.94f, SoulProgression.Need(10, 80f, 1.35f), 1);
            // 显式关折扣：阈值 1（无等级命中）与倍率 1（不打折）回到旧曲线
            Assert.Equal(80f, SoulProgression.Need(1, 80f, 1.35f, 1, 0.45f), 2);
            Assert.Equal(1790.98f, SoulProgression.Need(10, 80f, 1.35f, 20, 1f), 1);
        }

        // 前期升级经验折扣边界锁（spec §3.2）：19/20 分界、跨 20 边界逐级判、显式关键、非法倍率防御、字段默认单源。
        [Fact]
        public void Need_EarlyLevelDiscount_BoundaryAtLevel20()
        {
            Assert.Equal(2038.17f, SoulProgression.Need(19), 2); // 折（19 < 20）
            Assert.Equal(4743.26f, SoulProgression.Need(20), 1); // 不折（20 起恢复原价）
            Assert.True(SoulProgression.Need(19) < SoulProgression.Need(20));
        }

        [Fact]
        public void NextTenLevelsTotalXp_AppliesDiscountLevelByLevel_AcrossLevel20Boundary()
        {
            // currentLevel=15 ⇒ 窗口 15..24：15..19 折、20..24 不折（防「整段一刀切」错法）
            Assert.Equal(35052.90f, SoulProgression.NextTenLevelsTotalXp(15), 1);
        }

        [Fact]
        public void Need_EarlyLevelDiscount_DisabledByThresholdOneOrMultOne_AndDefendsAgainstInvalidMult()
        {
            // 阈值 ≤ 1 ⇒ 无等级命中（钳后等级判定：阈值=1 时退化输入 level≤0 也不折，B1）
            Assert.Equal(320f, SoulProgression.Need(1, 320f, 0.90f, 1, 0.45f), 2);
            Assert.Equal(320f, SoulProgression.Need(0, 320f, 0.90f, 1, 0.45f), 2);
            // 倍率 = 1 ⇒ 不打折
            Assert.Equal(320f, SoulProgression.Need(1, 320f, 0.90f, 20, 1f), 2);
            // 倍率非法（非有限或 ≤ 0）⇒ 按 1 处理，不得返回 0/负/NaN
            Assert.Equal(320f, SoulProgression.Need(1, 320f, 0.90f, 20, 0f), 2);
            Assert.Equal(320f, SoulProgression.Need(1, 320f, 0.90f, 20, -1f), 2);
            Assert.Equal(320f, SoulProgression.Need(1, 320f, 0.90f, 20, float.NaN), 2);
            Assert.Equal(320f, SoulProgression.Need(1, 320f, 0.90f, 20, float.PositiveInfinity), 2);
            Assert.Equal(320f, SoulProgression.Need(1, 320f, 0.90f, 20, float.NegativeInfinity), 2);
            // 阈值 > 99 合法不抛：1..99 全折
            Assert.Equal(144f, SoulProgression.Need(1, 320f, 0.90f, 200, 0.45f), 2);
            Assert.Equal(9003.97f, SoulProgression.Need(99, 320f, 0.90f, 200, 0.45f), 2);
        }

        [Fact]
        public void WorldMutationLimits_EarlyDiscountDefaults_SameSourceAsCoreConstants()
        {
            var limits = new WorldMutationLimits();
            Assert.Equal(SoulProgression.DefaultEarlyLevelThreshold, limits.XpEarlyLevelThreshold);
            Assert.Equal(SoulProgression.DefaultEarlyMult, limits.XpEarlyMult);
        }

        [Theory]
        [InlineData(1, false, 1, 30f)]
        [InlineData(10, false, 1, 30f)]
        [InlineData(10, true, 1, 75f)]
        [InlineData(10, false, 2, 45f)]
        [InlineData(1, true, 2, 112.5f)]
        [InlineData(100, false, 1, 150f)]
        [InlineData(100, true, 2, 562.5f)]
        [InlineData(1000, false, 1, 270f)]
        [InlineData(1000, true, 3, 1485f)]
        [InlineData(100000, false, 1, 510f)]
        public void KillXp_FollowsLog10YearCurve_WithEliteAndStarMultipliers(float year, bool isElite, int starLevel, float expected)
        {
            Assert.Equal(expected, SoulProgression.KillXp(year, isElite, starLevel), 2);
        }

        [Theory]
        [InlineData(0, 1.0f)]
        [InlineData(1, 1.0f)]
        [InlineData(2, 1.5f)]
        [InlineData(3, 2.2f)]
        [InlineData(4, 2.2f)]
        public void KillXp_MapsValheimCharacterLevelToStarMultiplier(int starLevel, float expectedMultiplier)
        {
            Assert.Equal(30f * expectedMultiplier, SoulProgression.KillXp(10f, false, starLevel), 4);
        }

        [Fact]
        public void KillXp_ClampsAtLeastOnePoint_AndRisesWithYear()
        {
            Assert.Equal(1f, SoulProgression.KillXp(10f, false, 1, -50f), 4);

            float previous = 0f;
            for (int year = 10; year <= 1000000; year *= 10)
            {
                float xp = SoulProgression.KillXp(year, false, 1);
                Assert.True(xp > previous, year + " 年经验未随年份增长");
                previous = xp;
            }
        }

        [Theory]
        [InlineData(0, 6586.09f)]    // 低于 1 级时按 Lv.1 处理（前期折扣下 1..10 全折）
        [InlineData(1, 6586.09f)]
        [InlineData(90, 171867.12f)] // 90..98 只剩 9 个台阶
        [InlineData(95, 78213.54f)]  // 95..98 只剩 4 个台阶
        [InlineData(99, 19826.84f)]  // 已满级：只剩 Lv.98 台阶
        public void NextTenLevelsTotalXp_SumsAtMostTenSteps_AndClampsToMaxLevel(int currentLevel, float expected)
        {
            Assert.Equal(expected, SoulProgression.NextTenLevelsTotalXp(currentLevel), 1);
        }

        [Fact]
        public void NextTenLevelsTotalXp_UsesFirstTenStepsFromLevelOne()
        {
            float manual = 0f;
            for (int i = 1; i <= 10; i++) manual += SoulProgression.Need(i);
            Assert.Equal(manual, SoulProgression.NextTenLevelsTotalXp(1), 2);
        }

        [Fact]
        public void NextTenLevelsTotalXp_HandlesDegenerateMaxLevelWithoutThrowing()
        {
            Assert.Equal(SoulProgression.Need(1), SoulProgression.NextTenLevelsTotalXp(5, 1), 2);
        }

        [Theory]
        // 前期折扣下锚点 NextTenLevelsTotalXp(10)=15952.01（整段 10..19 均 <20）⇒ 五行按 30%/12%/10%钳/45%钳/45%钳重算。
        // 精度保持 1（B4：实值 7178.4058，精度 2 会把 7178.40 判红，不得顺手升精度）。
        [InlineData(423f, 423f, 4785.60f)]    // R=1.0 -> 30% 锚点
        [InlineData(2000f, 5000f, 1914.24f)]  // 0.12
        [InlineData(100f, 5000f, 1595.20f)]   // 0.006 -> 钳到 10%
        [InlineData(1500f, 423f, 7178.40f)]   // 1.064 -> 钳到 45%
        [InlineData(423f, 0f, 7178.40f)]      // 槽位上限 <= 0 时按 1 年计，最终仍是 45% 封顶
        public void OverflowXp_AnchorsAtNextTenLevelsTotal_WithRatioClampedToTenToFortyFivePercent(float year, float slotCap, float expected)
        {
            Assert.Equal(expected, SoulProgression.OverflowXp(year, slotCap, 10), 1);
        }

        [Fact]
        public void OverflowXp_MatchesThirtyPercentOfNextTenLevels_AtFullRatio()
        {
            float expected = SoulProgression.NextTenLevelsTotalXp(50) * 0.30f;
            Assert.Equal(expected, SoulProgression.OverflowXp(5000f, 5000f, 50), 2);
        }

        [Theory]
        [InlineData(0, 99, 10)]
        [InlineData(-1, 99, 10)]
        [InlineData(3, 99, 40)]
        [InlineData(9, 99, 99)]
        [InlineData(6, 55, 55)]
        public void LevelCap_RespectsRingsAndMaxLevel(int rings, int maxLevel, int expected)
        {
            Assert.Equal(expected, SoulProgression.LevelCap(rings, maxLevel));
        }

        [Fact]
        public void ApplyXp_BlocksAtRingCap_AndAllowsOverflowMultiJumpAfterBreakthrough()
        {
            int lv = 10;
            float xp = SoulProgression.Need(10) - 0.01f;   // 略低于 Need(10)（默认折扣下 ≈ 1143.83）
            var levelUps = new List<int>();
            SoulProgression.ApplyXp(99, 0, ref lv, ref xp, levelUps.Add);
            Assert.Equal(10, lv);
            Assert.Equal(SoulProgression.Need(10) - 0.01f, xp, 2);
            Assert.Empty(levelUps);

            // Excess XP at cap is clamped to Need(cap)
            float excessXp = 50000f;
            SoulProgression.ApplyXp(99, 0, ref lv, ref excessXp, levelUps.Add);
            Assert.Equal(10, lv);
            Assert.Equal(SoulProgression.Need(10), excessXp, 2);

            // Ring 1 absorbed: Need(10) + 下一段 10 级总经验×30%（默认折扣下 1143.83 + 15952.01×0.30 = 5929.44）
            // -> 跨 11/12/13/14 四个台阶后停在 Lv.14，余 ≈743.05（断言精度保持 0，B4）
            lv = 10;
            xp = SoulProgression.Need(10) + SoulProgression.NextTenLevelsTotalXp(10) * 0.30f;
            SoulProgression.ApplyXp(99, 1, ref lv, ref xp, levelUps.Add);
            Assert.Equal(14, lv);
            Assert.Equal(new[] { 11, 12, 13, 14 }, levelUps);
            Assert.Equal(743.05f, xp, 0);
        }

        [Fact]
        public void ApplyXp_ClampsRemainingExpAtMaxLevel()
        {
            int lv = 98;
            float xp = 500000f;
            SoulProgression.ApplyXp(99, 9, ref lv, ref xp, null);

            Assert.Equal(99, lv);
            Assert.Equal(20008.83f, xp, 0);
        }

        [Theory]
        [InlineData(1, "魂士")]
        [InlineData(10, "魂士")]
        [InlineData(11, "魂师")]
        [InlineData(21, "大魂师")]
        [InlineData(31, "魂尊")]
        [InlineData(41, "魂宗")]
        [InlineData(51, "魂王")]
        [InlineData(61, "魂帝")]
        [InlineData(71, "魂圣")]
        [InlineData(81, "魂斗罗")]
        [InlineData(91, "封号斗罗")]
        [InlineData(99, "封号斗罗")]
        public void Title_MapsAllTenRankBrackets(int level, string expected)
        {
            Assert.Equal(expected, SoulProgression.Title(level));
        }

        // ---------- M8-16 等阶称号配置化 ----------

        [Fact]
        public void Title_DefaultTablesMatchLegacyHardcodedTitles_WordForWord()
        {
            // 出厂默认表与 0.99 硬编码逐字一致（回归不破坏）：直接用出厂表跑一遍全档位
            int[] thresholds = SoulProgression.DefaultTitleThresholds;
            string[] titles = SoulProgression.DefaultTitles;
            Assert.Equal(9, thresholds.Length);
            Assert.Equal(10, titles.Length);
            Assert.Equal("魂士", SoulProgression.Title(1, thresholds, titles));
            Assert.Equal("魂士", SoulProgression.Title(10, thresholds, titles));
            Assert.Equal("魂师", SoulProgression.Title(11, thresholds, titles));
            Assert.Equal("大魂师", SoulProgression.Title(21, thresholds, titles));
            Assert.Equal("魂尊", SoulProgression.Title(31, thresholds, titles));
            Assert.Equal("魂宗", SoulProgression.Title(41, thresholds, titles));
            Assert.Equal("魂王", SoulProgression.Title(51, thresholds, titles));
            Assert.Equal("魂帝", SoulProgression.Title(61, thresholds, titles));
            Assert.Equal("魂圣", SoulProgression.Title(71, thresholds, titles));
            Assert.Equal("魂斗罗", SoulProgression.Title(81, thresholds, titles));
            Assert.Equal("封号斗罗", SoulProgression.Title(91, thresholds, titles));
            Assert.Equal("封号斗罗", SoulProgression.Title(99, thresholds, titles));
        }

        [Fact]
        public void Title_CustomTablesTakeEffect_AndShuffledOrderConverges()
        {
            // 自定义表生效 + 乱序收敛：匹配取「level ≥ 阈值」的档位中阈值最大者，与表内顺序无关
            int[] thresholds = new int[] { 30, 90, 60 };
            string[] titles = new string[] { "丙", "甲", "乙" };
            Assert.Equal("甲", SoulProgression.Title(95, thresholds, titles));
            Assert.Equal("乙", SoulProgression.Title(75, thresholds, titles));
            Assert.Equal("丙", SoulProgression.Title(31, thresholds, titles));
            Assert.Equal("乙", SoulProgression.Title(5, thresholds, titles)); // 低于最低阈值 → 名称表末项兜底
        }

        [Fact]
        public void Title_OutOfRangeOrMismatchedTablesConverge()
        {
            // 越界档跳过（阈值 <1 或 >99 永不参与匹配），兜底 = 名称表末项
            int[] thresholds = new int[] { 150, 0, 40 };
            string[] titles = new string[] { "越界上", "越界下", "正常" };
            Assert.Equal("正常", SoulProgression.Title(50, thresholds, titles));
            Assert.Equal("正常", SoulProgression.Title(10, thresholds, titles));

            // 长度不一致：按较短侧配对，多余忽略
            Assert.Equal("甲", SoulProgression.Title(99, new int[] { 90, 60, 30 }, new string[] { "甲" }));
            Assert.Equal("甲", SoulProgression.Title(5, new int[] { 90, 60, 30 }, new string[] { "甲" }));
        }

        [Fact]
        public void Title_SingleRankTable_CoversAllLevels()
        {
            // 单档表边界：阈值 1 恒命中，全等级同名
            int[] thresholds = new int[] { 1 };
            string[] titles = new string[] { "魂士" };
            Assert.Equal("魂士", SoulProgression.Title(1, thresholds, titles));
            Assert.Equal("魂士", SoulProgression.Title(99, thresholds, titles));

            // 全空表 → 出厂兜底「魂士」（不崩）
            Assert.Equal("魂士", SoulProgression.Title(50, new int[0], new string[0]));
            Assert.Equal("魂士", SoulProgression.Title(50, null, null));
        }

        [Fact]
        public void Title_ConfiguredTablesOverrideDefaults_AndRestore()
        {
            // 注入生效：改配置表后 Title(level) 全局读新表；finally 恢复原状防污染
            // （本类与 CharStatsViewModelTests 同 StaticRuntimeState collection 串行，无跨类并行窗口）
            int[] prevThresholds = SoulProgression.ConfiguredTitleThresholds;
            string[] prevTitles = SoulProgression.ConfiguredTitles;
            try
            {
                SoulProgression.ConfiguredTitleThresholds = new int[] { 60, 30 };
                SoulProgression.ConfiguredTitles = new string[] { "强者", "中坚", "新人" };
                Assert.Equal("强者", SoulProgression.Title(99));
                Assert.Equal("中坚", SoulProgression.Title(45));
                Assert.Equal("新人", SoulProgression.Title(1));
            }
            finally
            {
                SoulProgression.ConfiguredTitleThresholds = prevThresholds;
                SoulProgression.ConfiguredTitles = prevTitles;
            }
        }

        [Fact]
        public void ParseTitles_ParsesCsv_SupportsFullWidthComma_AndFallsBackOnEmpty()
        {
            string[] parsed = SoulProgression.ParseTitles("封号斗罗,魂斗罗,魂士");
            Assert.Equal(new[] { "封号斗罗", "魂斗罗", "魂士" }, parsed);

            string[] fullWidth = SoulProgression.ParseTitles("封号斗罗，魂斗罗，魂士");
            Assert.Equal(new[] { "封号斗罗", "魂斗罗", "魂士" }, fullWidth);

            Assert.Null(SoulProgression.ParseTitles(""));
            Assert.Null(SoulProgression.ParseTitles("   , ,  "));
            Assert.Null(SoulProgression.ParseTitles(null));
        }

        [Fact]
        public void ParseTitleThresholds_KeepsOnlyInRangeIntegers_AndFallsBackOnEmpty()
        {
            int[] parsed = SoulProgression.ParseTitleThresholds("91,81,71,61,51,41,31,21,11");
            Assert.Equal(new int[] { 91, 81, 71, 61, 51, 41, 31, 21, 11 }, parsed);

            // 全角逗号 + 非整数/越界段跳过（<1 与 >99 都不收）
            int[] filtered = SoulProgression.ParseTitleThresholds("91，abc,150,0,-5,41,,11");
            Assert.Equal(new int[] { 91, 41, 11 }, filtered);

            Assert.Null(SoulProgression.ParseTitleThresholds(""));
            Assert.Null(SoulProgression.ParseTitleThresholds("abc,xyz"));
            Assert.Null(SoulProgression.ParseTitleThresholds(null));
        }

        [Fact]
        public void UnreachableThresholds_ReportsOnlyAboveMaxLevel()
        {
            // MaxLevel 联动：阈值 > 上限的档位永不触发（等级被魂力等级上限封顶）
            int[] thresholds = SoulProgression.DefaultTitleThresholds;
            Assert.Equal(new int[] { 91, 81, 71, 61, 51 }, SoulProgression.UnreachableThresholds(thresholds, 50));
            Assert.Empty(SoulProgression.UnreachableThresholds(thresholds, 99));
            Assert.Empty(SoulProgression.UnreachableThresholds(null, 50));

            // 联动下的实际匹配：MaxLevel=50 时等级封顶 50 → 命中 41 档「魂宗」
            Assert.Equal("魂宗", SoulProgression.Title(50, thresholds, SoulProgression.DefaultTitles));
        }

        [Fact]
        public void CooldownCodec_RoundtripsRemainingSeconds_AndDropsExpiredOrShortEntries()
        {
            var src = new Dictionary<int, float>
            {
                { 1, 105.0f },  // 5.0s left at now=100
                { 2, 100.3f },  // <= 0.5s dropped
                { 3, 95.0f },   // expired
                { 4, 112.5f },  // 12.5s left
            };

            string text = SoulProgression.FormatCooldowns(src, 100f);
            var restored = SoulProgression.ParseCooldowns(text, 200f);

            Assert.Equal(2, restored.Count);
            Assert.Equal(205.0f, restored[1], 1);
            Assert.Equal(212.5f, restored[4], 1);
            Assert.False(restored.ContainsKey(2));
            Assert.False(restored.ContainsKey(3));
        }

        [Fact]
        public void FormatCooldowns_SkipsSyntheticNegativeKeys()
        {
            // G44（12 单 c 片）R4 锁定点：合成负键（-1000-slot）不落盘，防 dd_cd 写脏
            var cds = new Dictionary<int, float> { { -1003, 12.5f }, { 3, 4f } };
            string text = SoulProgression.FormatCooldowns(cds, 0f);
            Assert.Equal("3:4.0", text);
            Assert.DoesNotContain("-1003", text);

            // 非 G44 的负键同样不落（Cooldowns 账本语义只有正 Order；TrueBodyInput 的 -1/-2 自持字典不写本账本）
            var cds2 = new Dictionary<int, float> { { -1, 9f }, { 0, 3f }, { 2, 1f } };
            string text2 = SoulProgression.FormatCooldowns(cds2, 0f);
            Assert.DoesNotContain("-1", text2);
            Assert.Contains("0:3.0", text2);
            Assert.Contains("2:1.0", text2);
        }
    }
}
