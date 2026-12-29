using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeTriggerDeliveryMatrix：魂技工坊「触发 × 投送」组合矩阵（4×5 = 20 格：15 通 / 5 禁）
    //
    // 依据：spec-forge-ui-w5-panel-2026-12-10.md §1.3 + §7 S4/M3 + §8（施工绑定文本）。
    //   受理面（摸底 F4 适配器实读；批 B2 后与适配器/语法层/运行期四处对齐）：
    //     instant        × {instant, projectile, persistent_zone, chain_jump}
    //     empower        × {instant（≤1 效果块）, projectile（逆合成 launch_projectile + 单 damage）}
    //     channel_hold   × {instant（无载体，legacy wire）, projectile（引导×齐射，逐 tick 派发）}
    //     reactive_window× {instant, projectile, persistent_zone}   chain **显式拒**（B6 m5 守卫）
    //
    // 铁律：
    //   1) **只对可编辑主动 + 已知 wire 求值**：world_terrain / none / legacy wire（swing_launch/
    //      reactive_window 占槽）**旁路**，不调用会抛异常的目标矩阵（S4 防 ArgumentOutOfRangeException）。
    //      模块组装化批 B4：`dash_move` **不再旁路**（已进闭集）。
    //   2) **统一 chain_jump 词表**：本矩阵不认适配器的 "chain" 字面量（那只是 delivery.kind 的 v4 词，
    //      流入此处属漂移；登记潜在债，甲案不动适配器）。本类不定义 "chain" 常量，防被误用成第二真源。
    //   3) 禁格带中文禁因（供下拉置灰/不显示 + 提示共用一句人话）。
    //   4) 与 <see cref="ForgeTargetDeliveryMatrix"/>（29 通 / 6 禁）串联成「目标 × 触发 × 投送」三维。
    //   5) 零 catch（Gate b 棘轮）。
    //
    // 事实校正（模块组装化批 B1，2026-12-11）：这三条引导禁格的旧禁因写成「引导只结算一次」，**与实现不符**——
    //   `DdPrimitiveChannel` 每 tick 走 `ExecutePulse`，引导是**全周期结算**的（伤害不看弹道、逐脉冲直落）。
    //   真禁因是两条：① v3 投送一槽一载体（引导的载体槽被占，作者选不出第二个载体）；
    //   ② 运行期还没有「引导内逐 tick 派发载体」的派发器。B1 只改真话，不删格。
    //
    // B2 落地（模块组装化批 2，2026-12-11）：两条真禁因都已消失——引导回触发层（投送槽解放）+ `DdPrimitiveChannel`
    //   实装逐 tick 派发器 ⇒ **channel_hold × projectile 开闸**（6 禁 → 5 禁，合法格 10 → 11，派生禁写死）。
    //   channel_hold × persistent_zone / chain_jump **仍然禁**：引导里没有「逐 tick 派发区域/连锁」的语义
    //   （区域/连锁都有瞬发等价替代），语法层与适配器同步拒收——矩阵/语法/适配器/运行期四处同口径。
    //
    // B4 落地（模块组装化批 4，2026-12-11）：投送名单 4 → 5（恢复 `dash_move`，与目标矩阵同源名单）。
    //   **不新增禁格**：`dash_move` 与四种触发都不矛盾——`channel_hold × dash_move`（引导中位移）、
    //   `reactive_window × dash_move`（受击位移）在运行期都是合法的原语组合，无第二条真实禁因可写。
    //   合法格 11 → 15（20 − 5，派生禁写死）。
    // ============================================================================================

    /// <summary>一格禁用的「触发 × 投送」组合 + 禁因（面板提示与 lint 共用同一句话）。</summary>
    public sealed class ForgeTriggerDeliveryBlock
    {
        public ForgeTriggerDeliveryBlock(string trigger, string delivery, string reason)
        {
            Trigger = trigger ?? "";
            Delivery = delivery ?? "";
            Reason = reason ?? "";
        }

        /// <summary>触发层 wire（== trigger.kind 枚举值）。</summary>
        public string Trigger { get; }

        /// <summary>投送层 wire（== delivery.common.kind 枚举值）。</summary>
        public string Delivery { get; }

        /// <summary>禁因（说人话；单源）。</summary>
        public string Reason { get; }
    }

    /// <summary>触发 × 投送组合矩阵（单源谓词；与目标矩阵串联）。</summary>
    public static class ForgeTriggerDeliveryMatrix
    {
        /// <summary>触发 4 值（声明序 = trigger.kind 枚举序）。</summary>
        public static readonly IReadOnlyList<string> Triggers = new[]
        {
            "instant",
            "channel_hold",
            "empower",
            "reactive_window"
        };

        /// <summary>投送 5 值（**转调**目标矩阵的同一份名单，禁复制第二份；B4 后 4 → 5）。</summary>
        public static IReadOnlyList<string> Deliveries { get { return ForgeTargetDeliveryMatrix.Deliveries; } }

        /// <summary>禁格 5 条（声明序：先引导两格，再 empower 两格，最后受击连锁）。</summary>
        public static readonly IReadOnlyList<ForgeTriggerDeliveryBlock> Blocked = new[]
        {
            new ForgeTriggerDeliveryBlock("channel_hold", "persistent_zone",
                "按住引导 + 持续区域：「引导里没有逐 tick 派发区域的语义（区域有瞬发等价替代），运行期/语法层/适配器均不开」"),
            new ForgeTriggerDeliveryBlock("channel_hold", "chain_jump",
                "按住引导 + 连锁跳转：「引导里没有逐 tick 派发连锁的语义（连锁有瞬发等价替代），运行期/语法层/适配器均不开」"),
            new ForgeTriggerDeliveryBlock("empower", "persistent_zone",
                "攻击时附带 + 持续区域：「附带只承载一次命中载荷（单块槽）」"),
            new ForgeTriggerDeliveryBlock("empower", "chain_jump",
                "攻击时附带 + 连锁跳转：「附带只承载一次命中载荷（单块槽）」"),
            new ForgeTriggerDeliveryBlock("reactive_window", "chain_jump",
                "受击时 + 连锁跳转：「受击投送本批只开无载体/投射物/持续区域（连锁显式拒）」")
        };

        /// <summary>empower 的效果块单槽上限（M3：面板「＋效果块」置灰依据）。</summary>
        public const int EmpowerMaxEffectBlocks = 1;

        /// <summary>合法格数（20 − 5 = 15；派生，禁写死）。</summary>
        public static int AllowedCellCount { get { return Triggers.Count * Deliveries.Count - Blocked.Count; } }

        /// <summary>触发 wire 是否在闭集内。</summary>
        public static bool IsKnownTrigger(string triggerWire)
        {
            return Contains(Triggers, triggerWire);
        }

        /// <summary>投送 wire 是否在闭集内（chain_jump 在表；适配器 "chain" 不在 ⇒ 旁路）。</summary>
        public static bool IsKnownDelivery(string deliveryWire)
        {
            return Contains(Deliveries, deliveryWire);
        }

        /// <summary>
        /// 触发 × 投送求值。返回 false = **未求值**（触发或投送 wire 不在闭集：legacy / none / 适配器 "chain"），
        /// 调用方应旁路（不置灰、不提示），不要把它当「允许」。
        /// </summary>
        public static bool TryAllows(string triggerWire, string deliveryWire, out bool allowed, out string reason)
        {
            allowed = true;
            reason = null;
            if (!IsKnownTrigger(triggerWire)) return false;
            if (!IsKnownDelivery(deliveryWire)) return false;
            string blockReason = ReasonForBlock(triggerWire, deliveryWire);
            if (blockReason != null)
            {
                allowed = false;
                reason = blockReason;
            }
            return true;
        }

        /// <summary>
        /// 三维串联（目标 × 触发 × 投送）：任一侧 wire 不在闭集（world_terrain / none / legacy）⇒ 返回 false
        /// = **未求值**（旁路，不抛异常）。两侧都求值时：目标矩阵禁格优先报，再报触发矩阵禁格。
        /// </summary>
        public static bool TryAllowsWithTarget(string targetWire, string triggerWire, string deliveryWire,
            out bool allowed, out string reason)
        {
            allowed = true;
            reason = null;
            if (!IsKnownTrigger(triggerWire)) return false;
            if (!IsKnownDelivery(deliveryWire)) return false;
            if (!IsKnownTarget(targetWire)) return false;

            string targetReason = ForgeTargetDeliveryMatrix.ReasonForBlock(targetWire, deliveryWire);
            if (targetReason != null)
            {
                allowed = false;
                reason = targetReason;
                return true;
            }
            string triggerReason = ReasonForBlock(triggerWire, deliveryWire);
            if (triggerReason != null)
            {
                allowed = false;
                reason = triggerReason;
            }
            return true;
        }

        /// <summary>禁因（允许组合返回 null；未知 wire 也返回 null —— 未知 wire 请先问 <see cref="TryAllows"/>）。</summary>
        public static string ReasonForBlock(string triggerWire, string deliveryWire)
        {
            for (int i = 0; i < Blocked.Count; i++)
            {
                if (string.Equals(Blocked[i].Trigger, triggerWire, StringComparison.Ordinal)
                    && string.Equals(Blocked[i].Delivery, deliveryWire, StringComparison.Ordinal))
                {
                    return Blocked[i].Reason;
                }
            }
            return null;
        }

        /// <summary>
        /// M3 / B4：位移块（effect.dash）只在「instant 触发 × `dash_move` 投送」下才成立。
        /// <para>B4 前本谓词写的是 `instant × instant`：当时投送下拉只剩 4 值（`dash_move` 已删），
        /// 位移块只能挂在「无载体」上。B4 恢复 `dash_move` 后，位移块的真实落点就是 `dash_move` 投送槽
        /// （适配器 `TakeFirst(effects,"dash")` ⇒ `delivery=dash_move` + `delivery_params`）；
        /// `instant` 投送下没有任何承载位移参数的槽位。</para>
        /// <para>非 instant 触发一律不成立：empower 只承载「一次命中载荷」、reactive 的投送对象是攻击者、
        /// channel_hold 的投送槽被引导周期占——三者都没有「自身位移」这个动作的位置。</para>
        /// </summary>
        public static bool AllowsDashBlock(string triggerWire, string deliveryWire)
        {
            return string.Equals(triggerWire, "instant", StringComparison.Ordinal)
                   && string.Equals(deliveryWire, "dash_move", StringComparison.Ordinal);
        }

        private static bool IsKnownTarget(string targetWire)
        {
            return Contains(ForgeTargetDeliveryMatrix.Targets, targetWire);
        }

        private static bool Contains(IReadOnlyList<string> list, string wire)
        {
            if (string.IsNullOrEmpty(wire)) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], wire, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}
