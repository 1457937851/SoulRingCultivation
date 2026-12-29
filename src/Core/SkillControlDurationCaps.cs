using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 控制/减益时长帽（2026-12-09 片 3a，Q9 尘拍板：「先这样」；2026-12-17 D27 item10 扩 slow/vuln/armor_break 10s）
    // —— 纯核心层，零 Unity，可单测。
    //
    // 为什么需要（摸底 §7.1/§7.2 实证）：`stun` / `root` / `taunt` 的 `duration` 在语法层只判「> 0」，
    // 运行时三个组件也只有**下限** 0.25 秒、**没有任何上限** ⇒ 作者写 600 秒就是 10 分钟晕。
    // 本类把上限做成与 `block_stun` 同构的两处同源：
    //   ① 运行期钳制：组件 Apply 入口（`DdEnemyStun.Apply` / `DdEnemyTaunt.Apply` / `DdEnemyRoot.Apply`），
    //      同时覆盖 executor 直调与 <c>CoopSyncManager</c> 的两条 RPC 直调路径（钳在路由之前）；
    //   ② lint 黄码 <see cref="SkillDefV3Lint.YControlDurationOverCap"/>（读同一常量，文案说「会被钳」）。
    //
    // 顺序钉死：帽作用于**最终** targetDur（`SkillPayloadExecutor.ExecuteApplyDebuff` 里
    // baseDur × 被动乘区 × DR 之后的那个值）——组件 Apply 是链尾，故被动 >1 把裸值推过帽时同样会被压回。
    //
    // 为什么不在 Core 里按 kind 做映射表：`SkillDebuffKind` 的闭集判定归 lint（要报字段/文案），
    // 本类只给三个纯钳函数，谁调用谁负责判定自己那一路（禁把词表塞进纯数学层）。
    // ============================================================================================

    /// <summary>
    /// 控制/减益时长硬帽 + 纯钳函数（stun / root / taunt + slow / vuln / armor_break）。
    /// <para>拍板值：眩晕 5 秒 / 定身 5 秒 / 嘲讽 15 秒；D27 item10（2026-12-17）新拍：
    /// 减速 / 易伤 / 破甲各 **10 秒**（内置最大值 slow 5 / armor_break 6 / vuln 10 ⇒ 零位移）。
    /// 超限**可保存**（黄码提示），运行期钳到帽。</para>
    /// </summary>
    public static class SkillControlDurationCaps
    {
        /// <summary>眩晕（`apply_debuff:stat=stun`）时长上限·秒。</summary>
        public const float MaxStunSeconds = 5f;

        /// <summary>定身（`apply_debuff:stat=root`，value ≥ 100 走组件路径）时长上限·秒。</summary>
        public const float MaxRootSeconds = 5f;

        /// <summary>嘲讽（`apply_debuff:stat=taunt`）时长上限·秒。</summary>
        public const float MaxTauntSeconds = 15f;

        /// <summary>减速（`apply_debuff:stat=slow`）时长上限·秒（D27 item10）。</summary>
        public const float MaxSlowSeconds = 10f;

        /// <summary>易伤（`apply_debuff:stat=vuln`）时长上限·秒（D27 item10）。</summary>
        public const float MaxVulnSeconds = 10f;

        /// <summary>破甲（`apply_debuff:stat=armor_break`）时长上限·秒（D27 item10）。</summary>
        public const float MaxArmorBreakSeconds = 10f;

        /// <summary>眩晕时长钳制（NaN/±∞/≤0 ⇒ 0 = 不施加；否则钳到 [0, <see cref="MaxStunSeconds"/>]）。</summary>
        public static float ClampStun(float seconds)
        {
            return Clamp(seconds, MaxStunSeconds);
        }

        /// <summary>定身时长钳制（NaN/±∞/≤0 ⇒ 0 = 不施加；否则钳到 [0, <see cref="MaxRootSeconds"/>]）。</summary>
        public static float ClampRoot(float seconds)
        {
            return Clamp(seconds, MaxRootSeconds);
        }

        /// <summary>嘲讽时长钳制（NaN/±∞/≤0 ⇒ 0 = 不施加；否则钳到 [0, <see cref="MaxTauntSeconds"/>]）。</summary>
        public static float ClampTaunt(float seconds)
        {
            return Clamp(seconds, MaxTauntSeconds);
        }

        /// <summary>减速时长钳制（NaN/±∞/≤0 ⇒ 0 = 不施加；否则钳到 [0, <see cref="MaxSlowSeconds"/>]）。</summary>
        public static float ClampSlow(float seconds)
        {
            return Clamp(seconds, MaxSlowSeconds);
        }

        /// <summary>易伤时长钳制（NaN/±∞/≤0 ⇒ 0 = 不施加；否则钳到 [0, <see cref="MaxVulnSeconds"/>]）。</summary>
        public static float ClampVuln(float seconds)
        {
            return Clamp(seconds, MaxVulnSeconds);
        }

        /// <summary>破甲时长钳制（NaN/±∞/≤0 ⇒ 0 = 不施加；否则钳到 [0, <see cref="MaxArmorBreakSeconds"/>]）。</summary>
        public static float ClampArmorBreak(float seconds)
        {
            return Clamp(seconds, MaxArmorBreakSeconds);
        }

        /// <summary>单一实现（各把尺共用；`SkillReactiveRules.EffectiveBlockStunSeconds` 同款口径）。</summary>
        private static float Clamp(float seconds, float cap)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds)) return 0f;
            if (seconds <= 0f) return 0f;
            return seconds > cap ? cap : seconds;
        }
    }
}
