using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// mp-ui-relayout T4′b · J2/Y3（尘拍）：技能页 9 详情卡边框色——万年档边框可读性提亮下限。
    /// 照 ZoneCircleRules.FortuneOuterFloor* 先例（tests/ZoneCircleRulesTests.cs:174-205）三条锁：
    ///   ① 其余五档逐位等于 MonsterYearColorRules.RingBodyRgb（不另存色表）；
    ///   ② 万年档逐通道 max(本体, 下限) 且自证本体暗于下限（否则本锁无意义）；
    ///   ③ 外加 B7 守卫：year &lt;= 0 返回 false（禁把 0 传进 RingBodyRgb——0 落 tier0 E0EDFF 十年近白）。
    /// 另锁视图层（CraftingTabBoneView）只经 Core 规则取色、不直连色源/不硬编码色值。
    /// </summary>
    public sealed class RingCardBorderRulesTests
    {
        private const string BoneViewPath = "src/CraftingTabBoneView.cs";

        [Fact]
        public void TryCardBorderRgb_FiveOtherTiers_EqualRingBodyRgbVerbatim()
        {
            // 十年 / 百年 / 千年 / 十万年 / 百万年：逐位等于 MonsterYearColorRules.RingBodyRgb（零观感变化）
            int[] years = { 10, 100, 1000, 100000, 1000000 };
            foreach (int year in years)
            {
                Assert.NotEqual(RingCardBorderRules.ReadableTierIndex, MonsterScalingRules.RingTierIndex(year));
                MonsterYearColorRules.RingBodyRgb(year, out float er, out float eg, out float eb);
                Assert.True(RingCardBorderRules.TryCardBorderRgb(year, out float r, out float g, out float b));
                Assert.Equal(er, r);
                Assert.Equal(eg, g);
                Assert.Equal(eb, b);
            }
        }

        [Fact]
        public void TryCardBorderRgb_FortuneTier_AppliesFloorOnly_AndBodyIsDarkerThanFloor()
        {
            // 自证：本体色确实暗于下限（否则本测无意义）
            MonsterYearColorRules.RingBodyRgb(50000, out float rawR, out float rawG, out float rawB);
            Assert.True(rawR < RingCardBorderRules.CardBorderFloorR);
            Assert.True(rawG < RingCardBorderRules.CardBorderFloorG);
            Assert.True(rawB < RingCardBorderRules.CardBorderFloorB);

            // 万年档边界两端（10000 与 99999）与中点都走提亮下限
            foreach (int year in new[] { 10000, 50000, 99999 })
            {
                Assert.Equal(RingCardBorderRules.ReadableTierIndex, MonsterScalingRules.RingTierIndex(year));
                Assert.True(RingCardBorderRules.TryCardBorderRgb(year, out float r, out float g, out float b));
                // 逐通道取 max(本体色, 下限)（本体暗于下限 ⇒ 等于下限）
                Assert.Equal(Math.Max(rawR, RingCardBorderRules.CardBorderFloorR), r);
                Assert.Equal(Math.Max(rawG, RingCardBorderRules.CardBorderFloorG), g);
                Assert.Equal(Math.Max(rawB, RingCardBorderRules.CardBorderFloorB), b);
                Assert.Equal(RingCardBorderRules.CardBorderFloorR, r);
                Assert.Equal(RingCardBorderRules.CardBorderFloorG, g);
                Assert.Equal(RingCardBorderRules.CardBorderFloorB, b);
            }

            // 下限确实是「提亮」（三通道在 (本体, 1) 开区间内）
            Assert.InRange(RingCardBorderRules.CardBorderFloorR, 0f, 1f);
            Assert.InRange(RingCardBorderRules.CardBorderFloorG, 0f, 1f);
            Assert.InRange(RingCardBorderRules.CardBorderFloorB, 0f, 1f);
            Assert.True(RingCardBorderRules.CardBorderFloorR > rawR);
            Assert.True(RingCardBorderRules.CardBorderFloorG > rawG);
            Assert.True(RingCardBorderRules.CardBorderFloorB > rawB);
        }

        [Fact]
        public void TryCardBorderRgb_NonPositiveYear_ReturnsFalse_AndNeverFeedsZeroToRingBodyRgb()
        {
            // B7：year <= 0 ⇒ false 且 r=g=b=0（调用方走 J3 灰卡灰边）。
            // 若把 0 传进 RingBodyRgb 会落 tier0 E0EDFF（十年近白）——把空槽画成「十年环」的假信息。
            foreach (int year in new[] { 0, -1, -9999 })
            {
                Assert.False(RingCardBorderRules.TryCardBorderRgb(year, out float r, out float g, out float b));
                Assert.Equal(0f, r);
                Assert.Equal(0f, g);
                Assert.Equal(0f, b);
            }
            // 对照：RingBodyRgb(0) 确实会给出 tier0 的十年近白（证明上面的守卫不是空锁）
            MonsterYearColorRules.RingBodyRgb(0, out float zr, out float zg, out float zb);
            Assert.Equal(0.88f, zr, 4);
            Assert.Equal(0.93f, zg, 4);
            Assert.Equal(1.00f, zb, 4);
        }

        [Fact]
        public void SourceLock_SkillDetailCardBorder_GoesThroughCoreRulesOnly()
        {
            string view = ReadSource(BoneViewPath);

            // 详情卡边框必须经 Core 规则取色（J2 提亮下限在 Core；视图层不得直连色源）
            Assert.Contains("RingCardBorderRules.TryCardBorderRgb(", view);
            Assert.DoesNotContain("MonsterYearColorRules.RingBodyRgb(", view);
            Assert.DoesNotContain("MonsterYearColorRules.RingBodyRgba(", view);
            Assert.DoesNotContain("RingArchiveRules.YearColor(", view);
            // 视图层不得硬编码六档 hex / 下限数值（色值单源）
            Assert.DoesNotContain("09060F", view);
            Assert.DoesNotContain("RingCardBorderRules.CardBorderFloor", view);
        }

        private static string ReadSource(string relPath)
        {
            string path = Path.Combine(RepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
