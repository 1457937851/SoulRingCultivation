using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeTargetDeliveryMatrix：魂技工坊「目标 × 投送」组合矩阵（7×5 = 35 格：29 通 / 6 禁）
    // 唯一依据 = E:/tools/dd-backlog/skill-rewrite/spec-forge-ui-w2-vocab-2026-12-09.md §4（v1.0 定稿，
    // 表体口径：设计 §31.4 标题「25/28、只屏蔽 4 种」与表体 6 红格矛盾 ⇒ 从表体 22 通）。
    //
    // 本片**无消费点**：lint 黄 / 执行端拒 / 面板下拉过滤分别在片 3 / 4 / 5 接入本谓词。
    // 实现范式照「单源谓词 + 禁因文案表」（禁调用方各写一份；同族先例：已随 R3a2 删除的 falloff 形态谓词）。
    //
    // 运行时取证登记（规格 §4.3，供片 3/4 复核）：
    //   chain/projectile 完全不读 Targeting.Kind；zone 仅 circle_point 改 AimPoint；
    //   PickFirstTarget 选区为空时以 ctx.Origin 球形兜底（self 目标敌人区恒空 ⇒ 兜底必走）。
    //   库内 chain_jump 0 条、enemy_cone 0 条 ⇒ 矩阵是**目标态规则**，不是现役行为描述。
    //
    // 铁律：零行为变化、零 catch（Gate b 棘轮）、禁因文案单源。
    // ============================================================================================

    /// <summary>一格禁用组合 + 禁因（供 lint 黄 / 面板提示复用同一句话）。</summary>
    public sealed class ForgeTargetDeliveryBlock
    {
        public ForgeTargetDeliveryBlock(string target, string delivery, string reason)
        {
            Target = target ?? "";
            Delivery = delivery ?? "";
            Reason = reason ?? "";
        }

        /// <summary>目标层 wire（== target.kind 枚举值）。</summary>
        public string Target { get; }

        /// <summary>投送层 wire（== delivery.common.kind 枚举值）。</summary>
        public string Delivery { get; }

        /// <summary>禁因（说人话；单源）。</summary>
        public string Reason { get; }
    }

    /// <summary>目标 × 投送组合矩阵（单源谓词）。</summary>
    public static class ForgeTargetDeliveryMatrix
    {
        /// <summary>目标 7 值（声明序 = target.kind 枚举序）。</summary>
        public static readonly IReadOnlyList<string> Targets = new[]
        {
            "self",
            "enemy_front_single",
            "enemy_cone",
            "enemy_circle_self",
            "enemy_circle_point",
            "allies_radius",
            "enemy_line"
        };

        /// <summary>投送 5 值（声明序 = delivery.common.kind 枚举序；模块组装化批 B4 恢复 dash_move）。</summary>
        public static readonly IReadOnlyList<string> Deliveries = new[]
        {
            "instant",
            "projectile",
            "persistent_zone",
            "chain_jump",
            "dash_move"
        };

        /// <summary>禁格 6 条（声明序：先扇形三格，后直线三格）。</summary>
        public static readonly IReadOnlyList<ForgeTargetDeliveryBlock> Blocked = new[]
        {
            new ForgeTargetDeliveryBlock("enemy_cone", "projectile",
                "投射物 + 扇形：「扇形/直线选一组人，弹道只要一个方向 ⇒ 选区浪费」"),
            new ForgeTargetDeliveryBlock("enemy_cone", "persistent_zone",
                "持续区域 + 扇形：「区域只要一个位置」"),
            new ForgeTargetDeliveryBlock("enemy_cone", "chain_jump",
                "连锁跳转 + 扇形：「连锁只要一个起点」"),
            new ForgeTargetDeliveryBlock("enemy_line", "projectile",
                "投射物 + 直线：「扇形/直线选一组人，弹道只要一个方向 ⇒ 选区浪费」"),
            new ForgeTargetDeliveryBlock("enemy_line", "persistent_zone",
                "持续区域 + 直线：「区域只要一个位置」"),
            new ForgeTargetDeliveryBlock("enemy_line", "chain_jump",
                "连锁跳转 + 直线：「连锁只要一个起点」")
        };

        /// <summary>
        /// 该组合是否允许（22 通 / 6 禁）。
        /// <para>模块组装化批 B4：投送名单 4 → 5（恢复 `dash_move`），禁格仍 6 条（新值不新禁：
        /// 自身位移对 7 种目标形态都成立——冲过扇形/直线本来就是一个方向）。
        /// ⇒ 7×5−6 = 29 通。</para>
        /// 未知目标/投送 wire 抛 <see cref="ArgumentOutOfRangeException"/>（不静默放行，也不静默禁）：
        /// 调用方必须先过枚举校验（lint / 面板都从 target.kind / delivery.common.kind 取值）。
        /// </summary>
        public static bool Allows(string targetWire, string deliveryWire)
        {
            return ReasonForBlock(targetWire, deliveryWire) == null;
        }

        /// <summary>禁因（允许组合返回 null；未知 wire 抛错，语义同 <see cref="Allows"/>）。</summary>
        public static string ReasonForBlock(string targetWire, string deliveryWire)
        {
            if (!Contains(Targets, targetWire)) throw new ArgumentOutOfRangeException("targetWire", "未知目标 wire：" + (targetWire ?? ""));
            if (!Contains(Deliveries, deliveryWire)) throw new ArgumentOutOfRangeException("deliveryWire", "未知投送 wire：" + (deliveryWire ?? ""));
            for (int i = 0; i < Blocked.Count; i++)
            {
                if (string.Equals(Blocked[i].Target, targetWire, StringComparison.Ordinal)
                    && string.Equals(Blocked[i].Delivery, deliveryWire, StringComparison.Ordinal))
                {
                    return Blocked[i].Reason;
                }
            }
            return null;
        }

        /// <summary>可用格数（28 − 禁格；派生，禁写死）。</summary>
        public static int AllowedCellCount { get { return Targets.Count * Deliveries.Count - Blocked.Count; } }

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
