using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 片 4c-1（2026-12-09，Q11/A8/B-new-4/B-new-1）：持续区域「时机三分派」与「drain_pct」纯规则。
    //
    // 背景：v4 五层模型把效果块的结算时机落到块级 `timing ∈ {on_cast, per_tick, on_end}`（片 3a 迁移器
    // 已产出、片 4a-2 已承载进 PayloadPlan.Timing 且保留**缺键态**），但运行期一直没有消费者 ——
    // DdPersistentZone 只有一条「每跳把整套 payload 再跑一遍」的老路。本片建三时机分派。
    //
    // 缺省契约（A8 拍死）：**未声明 timing = 每跳全量旧行为**（不是 on_cast！）。
    // 该缺省今天只命中原 zone 行里 6 行 7 块 + 宿主合成域（治疗圈/AOE 云），全部要保旧行为；
    // A6 迁移后的 41 行迁移行全块显式写了 timing，不受缺省影响。
    //
    // 本类是零 Unity 纯规则（真值表可 xUnit 直测）；Unity 侧只在 DdPersistentZone 里按阶段问一次。
    // ============================================================================================

    /// <summary>持续区域的三时机（与 `timing` 线上的三个值一一对应）。</summary>
    public enum SkillPayloadTimingPhase
    {
        /// <summary>
        /// 不过滤（既有全部调用点的缺省）：跑**所有**块。老路径（instant / multihit / empower 命中钩子 …）
        /// 与陷阱引爆都走这一档 —— 它们本来就没有「每跳」概念，过滤只会少跑块。
        /// </summary>
        All = 0,
        /// <summary>施放时结算一次（`timing=on_cast` + 显式声明者）。</summary>
        OnCast = 1,
        /// <summary>每跳结算（`timing=per_tick` 显式声明者 + **缺键态**，后者是缺省契约的旧行为）。</summary>
        PerTick = 2,
        /// <summary>关域时结算一次（`timing=on_end`）。</summary>
        OnEnd = 3,
    }

    /// <summary>
    /// 块级时机分派判据（单源）。判据只看 <c>timing</c> 原文与请求阶段，**不看** kind/delivery
    /// （per_tick 的适用面由 lint <c>payload_timing_invalid</c> 在写侧把关，运行期不再二次裁决：
    /// 静默丢块比按声明执行危险得多）。
    /// </summary>
    public static class SkillZoneTimingRules
    {
        /// <summary>领域脉冲间隔下限（秒；运行期 SkillPrimitiveComponents 与自动描述同源）。</summary>
        public const float MinTickIntervalSeconds = 0.1f;

        /// <summary>领域脉冲间隔缺省（秒；≤0/未写时）。</summary>
        public const float DefaultTickIntervalSeconds = 1f;

        /// <summary>领域生效脉冲间隔：≤0/脏值 ⇒ 1 秒；正但过小钳到 0.1 秒（运行期与自动描述同源）。</summary>
        public static float ResolveTickInterval(float rawSeconds)
        {
            if (float.IsNaN(rawSeconds) || float.IsInfinity(rawSeconds) || rawSeconds <= 0f) return DefaultTickIntervalSeconds;
            return rawSeconds < MinTickIntervalSeconds ? MinTickIntervalSeconds : rawSeconds;
        }

        public const string OnCast = "on_cast";
        public const string PerTick = "per_tick";
        public const string OnEnd = "on_end";

        /// <summary>
        /// 该块在本次结算中是否属于 <paramref name="phase"/>。
        /// <para>
        /// 缺键态（<paramref name="timing"/> 为 null/空）= 旧行为「每跳全量」⇒ **只在 PerTick 阶段执行**，
        /// 施放时与关域时都不跑（B-new-1：缺键 ≠ 显式 on_cast，禁把两者归一）。
        /// </para>
        /// <para>
        /// 未知值（写侧 lint 已红）按缺键态处理 = 每跳 —— 宁可多跑一次，也不静默吞掉一个作者写了的效果块。
        /// </para>
        /// </summary>
        public static bool ShouldRun(string timing, SkillPayloadTimingPhase phase)
        {
            if (phase == SkillPayloadTimingPhase.All) return true;

            bool hasTiming = !string.IsNullOrEmpty(timing);
            if (!hasTiming) return phase == SkillPayloadTimingPhase.PerTick;

            if (string.Equals(timing, OnCast, StringComparison.Ordinal))
            {
                return phase == SkillPayloadTimingPhase.OnCast;
            }
            if (string.Equals(timing, OnEnd, StringComparison.Ordinal))
            {
                return phase == SkillPayloadTimingPhase.OnEnd;
            }
            if (string.Equals(timing, PerTick, StringComparison.Ordinal))
            {
                return phase == SkillPayloadTimingPhase.PerTick;
            }
            // 未知值：lint 已红；运行期按缺键态（每跳）兜底，不吞块。
            return phase == SkillPayloadTimingPhase.PerTick;
        }

        /// <summary>
        /// `per_tick` 允许的效果块种类（判据单源）：只对 damage / heal_resource 开放
        /// （增益/减益/标记块每跳续杯或重放没有语义，防刷新叠层）。
        /// 三处共读同一判据（修复工坊组合摸底 ⑤）：lint <see cref="SkillDefV3Lint.RPayloadTimingInvalid"/> 红、
        /// 面板 timing 下拉过滤 <see cref="ForgePanelLayerNav.AllowedTimingWires"/>、五层写口
        /// <see cref="ForgePanelLayerMap.TryWritePayloadTiming"/> 禁用。
        /// </summary>
        public static bool IsPerTickKindAllowed(SkillPayloadKind kind)
        {
            return kind == SkillPayloadKind.Damage || kind == SkillPayloadKind.HealResource;
        }

        /// <summary>阶段是否值得**发起一次 ExecutePayloads**（全库没有该阶段的块就早退，省一次选敌球查）。</summary>
        public static bool HasAnyPayloadFor(System.Collections.Generic.IReadOnlyList<PayloadPlan> payloads,
            SkillPayloadTimingPhase phase)
        {
            if (payloads == null) return false;
            for (int i = 0; i < payloads.Count; i++)
            {
                PayloadPlan p = payloads[i];
                if (p == null) continue;
                if (ShouldRun(p.Timing, phase)) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 持续区域的百分比扣量规则（片 4c-1 · B8）。
    ///
    /// 数据形态（v4 `delivery.zone`）：`drain_spirit_pct` / `drain_hp_pct` / `drain_stamina_pct`，
    /// 单位 = **每秒消耗「上限」的百分比**（0~10，见 ForgeFieldMetaTable 的 Slider 值域）。
    /// 旧形态 `drain_per_sec`（定值/秒）仍保留在 <see cref="DeliveryPlan.DrainPerSec"/>，两条通道互不覆盖：
    /// 作者写了哪个就扣哪个（v3 用户库仍走定值键，v4 内置库全走 pct 键）。
    /// </summary>
    public static class SkillZoneDrainRules
    {
        /// <summary>每秒消耗 = 上限 × pct/100（脏值/负值/上限非正 ⇒ 0 = 不扣）。</summary>
        public static float PerSecond(float pct, float maxResource)
        {
            if (float.IsNaN(pct) || float.IsInfinity(pct) || pct <= 0f) return 0f;
            if (float.IsNaN(maxResource) || float.IsInfinity(maxResource) || maxResource <= 0f) return 0f;
            return maxResource * (pct / 100f);
        }

        /// <summary>
        /// 这一拍付得起吗：<c>hp</c> 维必须留 <see cref="SkillCostRules.MinHpRemain"/>（绝不扣死 ——
        /// 与施放扣血、开关 drain 同一份地板常量），其余两维只要够扣。
        /// 判据单源 = <see cref="SkillToggleRules.CanAfford"/>（同一张规则表，禁第二份比较式）。
        /// </summary>
        public static bool CanAfford(float need, float available, SkillResourceKind resource)
        {
            return SkillToggleRules.CanAfford(need, available, resource);
        }

        /// <summary>是否声明了任何 pct 扣量通道（早退判据：三条全 0 ⇒ 不发起任何扣减）。</summary>
        public static bool HasAnyPct(float spiritPct, float hpPct, float staminaPct)
        {
            return spiritPct > 0f || hpPct > 0f || staminaPct > 0f;
        }

        /// <summary>脏值/负值归零（解析层只做防御，值域由写侧 Slider 与 lint 负责）。</summary>
        public static float SanitizePct(float pct)
        {
            if (float.IsNaN(pct) || float.IsInfinity(pct) || pct <= 0f) return 0f;
            return pct;
        }
    }
}
