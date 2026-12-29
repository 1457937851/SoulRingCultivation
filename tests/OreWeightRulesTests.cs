using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 小机制片 A · ①矿物重量减半（`ore_weight_pct`）—— Core 判据与算术单元锁
    //
    // 本文件只锁 **Core**（tests 只引用 Core）：矿石白名单、有效百分比钳制、减免后总重的纯函数。
    // 宿主侧真正把减免接到 `Inventory.GetTotalWeight` 的那一段在 tests/MiniAWiringLockTests.cs 里
    // 以源码锁形式钉住（宿主层没有 xUnit 面），两边合起来才算「这条 stat 有消费点」。
    // ============================================================================================
    public sealed class OreWeightRulesTests
    {
        // ---------------------------------------------------------------- 1. 矿石白名单
        [Theory]
        [InlineData("CopperOre", true)]
        [InlineData("TinOre", true)]
        [InlineData("IronScrap", true)]
        [InlineData("BlackMetalScrap", true)]
        [InlineData("Obsidian", true)]
        [InlineData("Stone", true)]
        [InlineData("Crystal", true)]
        // 大小写不敏感（原版 prefab 名首字母大写；探针/手工输入常写小写）
        [InlineData("copperore", true)]
        [InlineData("STONE", true)]
        // 冶炼成品不算矿石（本技的幻想是「搬矿石」，不是「搬成品」）
        [InlineData("Copper", false)]
        [InlineData("Iron", false)]
        [InlineData("Silver", false)]
        [InlineData("Bronze", false)]
        [InlineData("BlackMetal", false)]
        // 非矿物的材料/食物/木材（防「皮革树皮也算矿」这类误收）
        [InlineData("LeatherScraps", false)]
        [InlineData("Wood", false)]
        [InlineData("Coal", false)]
        [InlineData("Flint", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsOreItem_OnlyRawOreAndRock(string prefab, bool expected)
        {
            Assert.Equal(expected, OreWeightRules.IsOreItem(prefab));
        }

        [Fact]
        public void OreWhitelist_IsExactlyThePinnedSet()
        {
            // 白名单是**取证过的字面集合**（valheim_Data/.../manifest_extended 的 Items/materials），
            // 加一个名字 = 悄悄放大玩家收益，删一个 = 悄悄砍掉本技的一半语义 ⇒ 两者都必须是一次显式改动。
            var expected = new[]
            {
                "CopperOre", "TinOre", "IronOre", "SilverOre", "FlametalOre", "FlametalOreNew", "GoldOre",
                "IronScrap", "CopperScrap", "BronzeScrap", "BlackMetalScrap",
                "Obsidian", "Crystal", "Stone", "Grausten", "BlackMarble", "SulfurStone",
            };
            Assert.Equal(
                expected.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                OreWeightRules.OreItems.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            // 无重复（HashSet 去重会把重复掩盖掉，这里直接看原文数组）
            Assert.Equal(OreWeightRules.OreItems.Count, OreWeightRules.OreItems.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        // ---------------------------------------------------------------- 2. 有效百分比钳制
        [Theory]
        [InlineData(50f, 50f)]
        [InlineData(100f, 100f)]
        [InlineData(150f, 100f)]              // 越界上钳（不发明 >100 的「反向负重」）
        [InlineData(0f, 0f)]
        [InlineData(-30f, 0f)]                // 负值 = 中性（不给「越背越重」的能力）
        public void EffectivePct_ClampsIntoZeroToHundred(float raw, float expected)
        {
            Assert.Equal(expected, OreWeightRules.EffectivePct(raw), 4);
        }

        [Fact]
        public void EffectivePct_DirtyValuesAreNeutral()
        {
            Assert.Equal(0f, OreWeightRules.EffectivePct(float.NaN), 4);
            Assert.Equal(OreWeightRules.MaxOreWeightPct, OreWeightRules.EffectivePct(float.PositiveInfinity), 4);
        }

        // ---------------------------------------------------------------- 3. 减免后总重（纯函数）
        [Theory]
        [InlineData(100f, 40f, 50f, 80f)]      // 40 点矿石减半 = 扣 20
        [InlineData(100f, 40f, 100f, 60f)]     // 满减免 = 矿石完全不占重
        [InlineData(100f, 40f, 0f, 100f)]      // 无减免 = 原值
        [InlineData(100f, 0f, 50f, 100f)]      // 没矿可减 ⇒ 不动总重
        [InlineData(12f, 40f, 50f, 0f)]        // 脏数据（矿重 > 总重）⇒ 钳到 0，绝不为负
        public void ComputeReducedTotal_SubtractsOnlyTheOreShare(float total, float ore, float pct, float expected)
        {
            Assert.Equal(expected, OreWeightRules.ComputeReducedTotal(total, ore, pct), 4);
        }

        [Fact]
        public void ComputeReducedTotal_IsMonotoneAndNeverIncreasesWeight()
        {
            // 减免只会变轻：任意 pct 下结果都 ≤ 总重（否则就是「减重 buff 反而让人走不动」这种反向 bug）
            for (float pct = 0f; pct <= 120f; pct += 10f)
            {
                float result = OreWeightRules.ComputeReducedTotal(240f, 120f, pct);
                Assert.True(result <= 240f, "pct=" + pct + " 后总重反而变大: " + result);
                Assert.True(result >= 0f);
            }
            // 单调查：pct 越大结果越小或相等
            float prev = float.MaxValue;
            for (float pct = 0f; pct <= 100f; pct += 25f)
            {
                float result = OreWeightRules.ComputeReducedTotal(240f, 120f, pct);
                Assert.True(result <= prev, "pct 增大后总重反而变大");
                prev = result;
            }
        }

        [Fact]
        public void ComputeReducedTotal_DirtyInputsPassThrough()
        {
            Assert.True(float.IsNaN(OreWeightRules.ComputeReducedTotal(float.NaN, 10f, 50f)));
            Assert.Equal(float.PositiveInfinity, OreWeightRules.ComputeReducedTotal(float.PositiveInfinity, 10f, 50f), 4);
            Assert.Equal(-5f, OreWeightRules.ComputeReducedTotal(-5f, 10f, 50f), 4);
            Assert.Equal(100f, OreWeightRules.ComputeReducedTotal(100f, float.NaN, 50f), 4);
            Assert.Equal(100f, OreWeightRules.ComputeReducedTotal(100f, 40f, float.NaN), 4);
        }

        // ---------------------------------------------------------------- 4. 这条 stat 在词表 / 界面上的四个出口
        [Fact]
        public void WireName_RoundTripsThroughBuffVocabulary()
        {
            Assert.Equal("ore_weight_pct", SkillBuffVocabulary.ToWire(StatusStat.OreWeightPct));
            StatusStat parsed;
            Assert.True(SkillBuffVocabulary.TryParse("ore_weight_pct", out parsed));
            Assert.Equal(StatusStat.OreWeightPct, parsed);
            Assert.Contains("ore_weight_pct", SkillBuffVocabulary.Names);
        }

        [Fact]
        public void FieldLabelAndGridLabel_AreChineseAndCompact()
        {
            Assert.Equal("矿物负重", SkillForgeFieldLabels.Stat("ore_weight_pct"));
            // 2026-12-16 定稿（spec §1）：OreWeightPct 属百分比属性 ⇒ 补「%」（矿重50% = 5 字符，上限 4→5）
            Assert.Equal("矿重50%", StatusGridFormatter.LabelFor(Entry(StatusStat.OreWeightPct, 50f)));
            Assert.True(StatusGridFormatter.LabelFor(Entry(StatusStat.OreWeightPct, 20f)).Length <= 5);
        }

        /// <summary>造一条状态格条目（只看 LabelFor 的 value 分支，其余字段给中性值）。</summary>
        private static StatusHudEntry Entry(StatusStat stat, float value)
        {
            return new StatusHudEntry
            {
                SourceKey = "buff:test",
                DisplayName = "测试",
                SourceLabel = "测试",
                Stat = stat,
                Value = value,
                Stacks = 1,
                RemainingSeconds = 9f,
                IsPermanent = false,
            };
        }
    }
}
