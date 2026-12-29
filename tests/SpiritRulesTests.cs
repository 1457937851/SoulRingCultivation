using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M2 魂力基线：上限 80 + 2.5×等级、回复 3.0/s（降回复方案 B：+4%/环；F9·D21 魂力回速①：+0.5%/级）
    public sealed class SpiritRulesTests
    {
        [Theory]
        [InlineData(0, 80f)]      // 低于 1 级按 0 级成长处理
        [InlineData(-5, 80f)]
        [InlineData(1, 82.5f)]
        [InlineData(10, 105f)]
        [InlineData(99, 327.5f)]
        public void BaseMax_GrowsTwoAndHalfPerLevel_AndClampsNegativeLevels(int level, float expected)
        {
            Assert.Equal(expected, SpiritRules.BaseMax(level), 3);
        }

        [Fact]
        public void BaseMax_HonoursConfiguredBaseAndGrowth()
        {
            // 宿主读配置时走显式参数
            Assert.Equal(50f, SpiritRules.BaseMax(0, 50f, 2f), 3);
            Assert.Equal(52f, SpiritRules.BaseMax(1, 50f, 2f), 3);
        }

        [Theory]
        [InlineData(0, 0, 3.0f)]
        [InlineData(1, 0, 3.015f)]     // 3.0 × (1 + 0.005)
        [InlineData(10, 0, 3.15f)]     // 3.0 × (1 + 0.05)
        [InlineData(99, 0, 4.485f)]    // 3.0 × (1 + 0.495)
        [InlineData(1, 9, 4.095f)]     // 3.0 × (1 + 0.005 + 0.36)
        [InlineData(10, 9, 4.23f)]     // 3.0 × (1 + 0.05 + 0.36)
        [InlineData(99, 9, 5.565f)]    // 3.0 × (1 + 0.495 + 0.36) ← F9·D21 魂力回速①（原 8.535）
        public void BaseRegenPerSecond_AddsLevelAndRingGrowth(int level, int ringsAbsorbed, float expected)
        {
            Assert.Equal(expected, SpiritRules.BaseRegenPerSecond(level, ringsAbsorbed), 3);
        }

        [Fact]
        public void BaseRegenPerSecond_ClampsNegativeInputsToBaseline()
        {
            Assert.Equal(3.0f, SpiritRules.BaseRegenPerSecond(-5, -3), 3);
        }

        [Fact]
        public void BaseRegenPerSecond_KeepsTenPercentFloor_WhenCurveGoesNonPositive()
        {
            // 1 + 99×(-100%) 远低于 0，必须被 0.1 地板接住而不是变成负回复
            Assert.Equal(0.3f, SpiritRules.BaseRegenPerSecond(99, 0, 3f, -100f, 0f), 3);
        }

        [Fact]
        public void BaseRegenPerSecond_HonoursConfiguredBaseAndCoefficients()
        {
            Assert.Equal(2.0f, SpiritRules.BaseRegenPerSecond(0, 0, 2f, 0.04f, 0.10f), 3);
            Assert.Equal(4.0f, SpiritRules.BaseRegenPerSecond(10, 0, 2f, 0.10f, 0.10f), 3);
        }

        // 降回复方案 B（2026-12-07 尘拍板）+ F9·D21 魂力回速①（2026-12-17 尘批准）：
        // 系数常量必须是 cfg 默认值 / 迁移规则 / getter 兑底的同一份真源
        [Fact]
        public void DefaultRegenCoefficients_MatchApprovedPlanB_AndAreTheDefaultArguments()
        {
            Assert.Equal(0.005f, SpiritRules.DefaultRegenPerLevel, 6);
            Assert.Equal(0.04f, SpiritRules.DefaultRegenPerRing, 6);
            // 不传 perLevel/perRing 时必须等价于显式传常量（防默认参数漂移）
            Assert.Equal(
                SpiritRules.BaseRegenPerSecond(37, 5, 3.0f, SpiritRules.DefaultRegenPerLevel, SpiritRules.DefaultRegenPerRing),
                SpiritRules.BaseRegenPerSecond(37, 5), 6);
        }

        // ---------- ADR-0007：W07 弓 / W08 弩 专享魂力上限 +30%、回蓝 +35% ----------

        [Theory]
        [InlineData("W07", 1.30f)]
        [InlineData("W08", 1.30f)]
        [InlineData("W01", 1.00f)]
        [InlineData("W10", 1.00f)]
        [InlineData("W11", 1.00f)]
        [InlineData("B01", 1.00f)]
        [InlineData("S01", 1.00f)]
        [InlineData("", 1.00f)]
        [InlineData(null, 1.00f)]
        public void MaxMultiplierForSoul_OnlyBowAndCrossbowGetThirtyPercent(string soulId, float expected)
        {
            Assert.Equal(expected, SpiritRules.MaxMultiplierForSoul(soulId), 3);
        }

        [Theory]
        [InlineData("W07", 1.35f)]
        [InlineData("W08", 1.35f)]
        [InlineData("W02", 1.00f)]
        [InlineData("W10", 1.00f)]
        [InlineData("W22", 1.00f)]
        [InlineData(null, 1.00f)]
        public void RegenMultiplierForSoul_OnlyBowAndCrossbowGetThirtyFivePercent(string soulId, float expected)
        {
            Assert.Equal(expected, SpiritRules.RegenMultiplierForSoul(soulId), 3);
        }

        [Fact]
        public void ApplySoulMaxBonus_ScalesTheLevelBaselineByTheSoulMultiplier()
        {
            // Lv.99 基线 327.5，弓武魂 ×1.30 = 425.75
            Assert.Equal(425.75f, SpiritRules.ApplySoulMaxBonus(SpiritRules.BaseMax(99), "W07"), 3);
            Assert.Equal(425.75f, SpiritRules.ApplySoulMaxBonus(SpiritRules.BaseMax(99), "W08"), 3);
            // 非弓弩武魂原样返回
            Assert.Equal(327.5f, SpiritRules.ApplySoulMaxBonus(SpiritRules.BaseMax(99), "W01"), 3);
            Assert.Equal(0f, SpiritRules.ApplySoulMaxBonus(-10f, "W07"), 3);
        }

        [Fact]
        public void ApplySoulRegenBonus_ScalesThePerSecondBaselineByTheSoulMultiplier()
        {
            // Lv.10 / 0 环基线 3.45，弩 ×1.35 = 4.6575
            // F9·D21：BaseRegen(10,0) 3.45 -> 3.15（10 级每级回复 0.015->0.005）
            Assert.Equal(4.2525f, SpiritRules.ApplySoulRegenBonus(SpiritRules.BaseRegenPerSecond(10, 0), "W08"), 3);
            Assert.Equal(3.15f, SpiritRules.ApplySoulRegenBonus(SpiritRules.BaseRegenPerSecond(10, 0), "W03"), 3);
            Assert.Equal(0f, SpiritRules.ApplySoulRegenBonus(-1f, "W07"), 3);
        }

        // ---------- 方向 A「脱战快回 / 战斗慢回」（尘拍板 2026-12-26）：战斗 ×0.5、脱战 ×1.0 ----------

        [Fact]
        public void AutoRegenMultiplier_IsHalfInCombat_AndOneOutOfCombat()
        {
            Assert.Equal(0.5f, SpiritRules.AutoRegenMultiplier(true), 6);
            Assert.Equal(1.0f, SpiritRules.AutoRegenMultiplier(false), 6);
        }

        [Fact]
        public void AutoRegenFactorConstants_ArePinnedToApprovedValues()
        {
            // 尘拍板 2026-12-26：战斗中 ×0.5、脱战 ×1.0（不变）；常量不得漂移
            Assert.Equal(0.5f, SpiritRules.InCombatAutoRegenFactor, 6);
            Assert.Equal(1.0f, SpiritRules.OutOfCombatAutoRegenFactor, 6);
        }

        [Fact]
        public void AutoRegenMultiplier_ScalesLv1BaselineAsApproved()
        {
            // Lv1 无环基线 3.015/s：战斗 ×0.5 = 1.5075/s，脱战保持 3.015/s
            float lv1 = SpiritRules.BaseRegenPerSecond(1, 0);
            Assert.Equal(1.5075f, lv1 * SpiritRules.AutoRegenMultiplier(true), 4);
            Assert.Equal(3.015f, lv1 * SpiritRules.AutoRegenMultiplier(false), 4);
        }

        // ---------- 只折基础（尘 2026-12-27 修正）：战斗中基础段 ×0.5，定值段（flat）照旧 100% 给 ----------

        [Fact]
        public void CombatAutoRegen_HalvesBaseOnly_AndKeepsFlatIntactInCombat()
        {
            // 基础 3.015/s、定值 +11.414/s（W13_P17a 典型值）：战斗 1.5075+11.414，脱战 3.015+11.414
            Assert.Equal(12.9215f, SpiritRules.CombatAutoRegenPerSecond(3.015f, 11.414f, true), 4);
            Assert.Equal(14.429f, SpiritRules.CombatAutoRegenPerSecond(3.015f, 11.414f, false), 4);
        }

        [Fact]
        public void CombatAutoRegen_OutOfCombat_EqualsUnscaledBasePlusFlat()
        {
            // 脱战时结果 == 原 SpiritRegenPerSecond 值（Max(0, base + flat)）
            Assert.Equal(5.565f, SpiritRules.CombatAutoRegenPerSecond(5.565f, 0f, false), 4);
            Assert.Equal(12.3f, SpiritRules.CombatAutoRegenPerSecond(0.886f, 11.414f, false), 4);
            Assert.Equal(0f, SpiritRules.CombatAutoRegenPerSecond(0f, 0f, false), 4);
        }

        [Fact]
        public void CombatAutoRegen_PureFlat_IsUnaffectedByCombat()
        {
            // 基础段为 0 时（无等级基线或全被倍率归零），战斗与脱战都得同一个定值
            Assert.Equal(11.414f, SpiritRules.CombatAutoRegenPerSecond(0f, 11.414f, true), 4);
            Assert.Equal(11.414f, SpiritRules.CombatAutoRegenPerSecond(0f, 11.414f, false), 4);
        }

        [Fact]
        public void CombatAutoRegen_ClampsNegativeTotalsToZero_ConsistentWithGetterFloor()
        {
            // 定值段可能为负（减益）：总值为负时与 getter 的 Mathf.Max(0f, …) 同样钳到 0（不得把魂力往回扣）
            Assert.Equal(0f, SpiritRules.CombatAutoRegenPerSecond(1f, -5f, false), 4);
            Assert.Equal(0f, SpiritRules.CombatAutoRegenPerSecond(1f, -5f, true), 4);
            // 边界：刚好抵消到 0
            Assert.Equal(0f, SpiritRules.CombatAutoRegenPerSecond(4f, -2f, true), 4);
            Assert.Equal(2f, SpiritRules.CombatAutoRegenPerSecond(4f, -2f, false), 4);
        }

        [Fact]
        public void CombatAutoRegen_Lv1NoFlat_MatchesApprovedHalfBaseline()
        {
            float lv1 = SpiritRules.BaseRegenPerSecond(1, 0);
            Assert.Equal(1.5075f, SpiritRules.CombatAutoRegenPerSecond(lv1, 0f, true), 4);
            Assert.Equal(3.015f, SpiritRules.CombatAutoRegenPerSecond(lv1, 0f, false), 4);
        }
    }
}
