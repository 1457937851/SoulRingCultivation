using System;

namespace DouluoDalu
{
    /// <summary>
    /// B01/B02 回归修复（1.0.0 / 1.0.1 / 1.0.2 三版带病）· 施放冷却门的**纯规则单源**。
    ///
    /// <para>背景：2026-12-12 commit `27e6a59f` 删 legacy 连招/预输入时，把同一个 if 括号里的
    /// 「CD 未到 ⇒ Report(OnCooldown) + return false」一起删掉了；此后 `CastSkill` 的冷却门只剩
    /// 引爆窗口（`DdEntityHandleRuntime.TryConsumeRecastWindow`，`RecastEnabled=false` 恒 false），
    /// 而下面唯一那道充能门对单层技恒放行（`SkillCostRules.ChargesAvailable`：`max == 1 return 1`）
    /// ⇒ 全部 charges=1 的主动魂技在冷却中仍可无限连放（含 6 条嘲讽技）。</para>
    ///
    /// <para>本类只承载两条可离线验证的纯判据（宿主接线由 `tests/SkillCooldownGateWiringTests.cs`
    /// 源码锁钉住；tests 不引用插件程序集）：</para>
    /// <list type="number">
    /// <item><description><see cref="ShouldRejectOnCooldown"/>：单层技（maxCharges ≤ 1）CD 未到 ⇒ 拒绝；
    /// 多层充能技（maxCharges &gt; 1）不在这里拒，留给充能门按剩余层数裁决。</description></item>
    /// <item><description><see cref="IsChannelRepress"/>：同槽引导充电中的再按不是一次新施放
    /// （0.4s 防误触窗忽略 / 过窗提前结算），必须在冷却门之前交给 `SkillProjectiles.TryPressChannel`，
    /// 不得被冷却门拒（v4 新编码引导 W01_A02a / W19_A02a 起手即写 CD，引导中 cooldownRemaining &gt; 0）。</description></item>
    /// </list>
    /// </summary>
    public static class SkillCooldownGateRules
    {
        /// <summary>
        /// 本技在 CD 未到时应否被 CD 门拒绝（宿主据此 <c>Report(v2Name, SkillCastFailure.OnCooldown, null)</c> + <c>return false</c>）：
        /// CD 未到（&gt; 0）∧ 单层技（maxCharges ≤ 1）。
        /// 多层充能技（maxCharges &gt; 1）恒 false —— 由充能门按剩余层数裁决（不打死多充能语义）。
        /// </summary>
        public static bool ShouldRejectOnCooldown(float cooldownRemaining, int maxCharges)
        {
            if (cooldownRemaining <= 0f) return false;   // CD 已到 / 无 CD
            if (maxCharges > 1) return false;            // 多层充能：交给充能门（剩余层数 = 0 才拒 NoCharge）
            return true;                                 // 单层技：CD 未到即拒
        }

        /// <summary>
        /// 引导技「同槽再按」判别：本发计划是引导 ∧ 当前确实在引导 ∧ 引导槽位就是本技槽位（三条全真才是「再按」）。
        /// 命中时这次按键应走引导流程（TryPressChannel），不是一次新的施放，不得被冷却门拒绝。
        /// </summary>
        public static bool IsChannelRepress(bool planIsChannel, bool isCharging, int currentChannelSlot, int skillSlot)
        {
            return planIsChannel && isCharging && currentChannelSlot == skillSlot;
        }
    }
}
