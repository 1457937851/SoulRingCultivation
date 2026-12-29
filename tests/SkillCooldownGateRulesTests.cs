using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B01/B02 回归修复 · 冷却门纯规则契约（Core 面行为用例）。
    ///
    /// <para>背景：1.0.0 / 1.0.1 / 1.0.2 三版里 `CastSkill` 的「CD 未到 ⇒ 拒绝」语句在 2026-12-12
    /// `27e6a59f` 被连带删掉（与 legacy 连招/预输入同一 if 括号），单层技冷却中仍可无限连放（含嘲讽 6 条技）。
    /// 修复后判据单源在 `SkillCooldownGateRules`（纯 Core 规则）；「宿主门有没有真的接上」由
    /// `tests/SkillCooldownGateWiringTests.cs` 源码锁负责（tests 不引用插件程序集，Unity 宿主行为离线跑不到）。</para>
    /// </summary>
    public sealed class SkillCooldownGateRulesTests
    {
        [Fact]
        public void SingleCharge_OnCooldown_IsRejected_AndFailureSaysOnCooldown()
        {
            // ① 普通 charges=1 技：CD 未到 ⇒ 应被 CD 门拒绝（宿主据此 Report(OnCooldown) + return false）
            Assert.True(SkillCooldownGateRules.ShouldRejectOnCooldown(3f, 1));
            Assert.True(SkillCooldownGateRules.ShouldRejectOnCooldown(0.01f, 1));
            Assert.True(SkillCooldownGateRules.ShouldRejectOnCooldown(21f, 1));

            // 与宿主接线同一口径：extras 缺省（Charges=1）经 MaxChargesOf 得 1 ⇒ 拒
            Assert.Equal(1, SkillCostRules.MaxChargesOf(null));
            Assert.Equal(1, SkillCostRules.MaxChargesOf(new SkillRuntimeExtras()));
            Assert.True(SkillCooldownGateRules.ShouldRejectOnCooldown(4f, SkillCostRules.MaxChargesOf(new SkillRuntimeExtras())));

            // 失败原因/文案单源还在（「技能还在冷却中」），没有在这条回归里被删改
            Assert.Contains("技能还在冷却中", SkillCastFailureRules.Describe(SkillCastFailure.OnCooldown, null));
        }

        [Fact]
        public void CooldownZero_OrNegative_IsNotRejected()
        {
            // ④ CD=0 / 已过（含负数）⇒ 不受影响，照常可放
            Assert.False(SkillCooldownGateRules.ShouldRejectOnCooldown(0f, 1));
            Assert.False(SkillCooldownGateRules.ShouldRejectOnCooldown(-0.5f, 1));
            Assert.False(SkillCooldownGateRules.ShouldRejectOnCooldown(0f, 3));
        }

        [Fact]
        public void MultiCharge_IsNotRejectedByCooldownGate_ChargeSemanticsOwnIt()
        {
            // ③ charges>1（多层充能）：CD 门不拒；交给充能门按剩余层数裁决（既有充能语义不动）
            var two = new SkillRuntimeExtras { Charges = 2 };
            Assert.Equal(2, SkillCostRules.MaxChargesOf(two));
            Assert.False(SkillCooldownGateRules.ShouldRejectOnCooldown(5f, SkillCostRules.MaxChargesOf(two)));
            Assert.False(SkillCooldownGateRules.ShouldRejectOnCooldown(5f, 3));

            // 充能语义本体照旧：还有 1 层 ⇒ 放行；层尽 ⇒ 0（被充能门拒 NoCharge）；CD 到期 ⇒ 回满
            Assert.Equal(1, SkillCostRules.ChargesAvailable(1, 2, 5f));
            Assert.Equal(0, SkillCostRules.ChargesAvailable(0, 2, 5f));
            Assert.Equal(2, SkillCostRules.ChargesAvailable(0, 2, 0f));

            // 单层技在充能门仍恒放行（旧行为）；单层技的闸 = CD 门，不是这道充能门
            Assert.Equal(1, SkillCostRules.ChargesAvailable(0, 1, 5f));
        }

        [Fact]
        public void ChannelRepress_RequiresChannelPlan_Charging_AndSameSlot()
        {
            // ② 引导技充电中的同槽再按 ⇒ 判为「再按」（不是新施放，不得被 CD 门拒）
            Assert.True(SkillCooldownGateRules.IsChannelRepress(true, true, 1, 1));
            Assert.True(SkillCooldownGateRules.IsChannelRepress(true, true, 9, 9));

            // 任一条件不满足都不是再按（防豁免放宽成「所有引导技全免 CD」）
            Assert.False(SkillCooldownGateRules.IsChannelRepress(false, true, 1, 1)); // 非引导计划
            Assert.False(SkillCooldownGateRules.IsChannelRepress(true, false, 1, 1)); // 当前没在引导
            Assert.False(SkillCooldownGateRules.IsChannelRepress(true, true, 1, 2));  // 异槽
            Assert.False(SkillCooldownGateRules.IsChannelRepress(true, false, 1, 2));
            Assert.False(SkillCooldownGateRules.IsChannelRepress(false, false, 1, 1));
            Assert.False(SkillCooldownGateRules.IsChannelRepress(false, true, 1, 2));
        }
    }
}
