using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-04 食物快捷栏纯核心规则（Core 层，离线可测）。
    // 纯 netstandard2.1：不引用 UnityEngine / assembly_valheim / BepInEx / Harmony / Jotunn。
    //
    // 职责：
    //   1) 定义专用容器 6 格 = 食物 3 + 箭矢 3（05 预留扩展位）与槽位索引归属；
    //   2) 「可食用/可饮用」物品判定（纯布尔/浮点输入，宿主把 ItemData 字段喂进来）；
    //   3) Alt+左键从背包移入快捷栏的拦截决策（与魂骨快捷融合 BoneQuickFuseRules.Decide 同口径）；
    //   4) 启动期 3 个食物快捷键主键重复告警（纯字符串，可测）。
    //
    // 联机口径（spec §3）：本地玩家自有容器，物品存在性走原版 ZDO，无新 RPC；
    //   容器数据随玩家存档（player.m_customData 新键，默认空，老存档兼容）。
    // ================================================================================================

    /// <summary>从背包点击食物物品时，「Alt+左键」是否拦截为移入快捷栏的决策。</summary>
    public enum FoodQuickbarDecision
    {
        PassThrough = 0,     // 放行给原版处理（拖拽 / 拆分 / 快捷存箱 / 魂骨融合）
        MoveToQuickbar = 1,  // 拦截：把该食物移入食物快捷栏
    }

    public static class FoodQuickbarRules
    {
        /// <summary>食物快捷栏槽数（默认 Alt+1/Alt+2/Alt+3 对应槽 1/2/3）。</summary>
        public const int FoodSlotCount = 3;

        /// <summary>箭矢快捷栏槽数（M6-05 预留，本单不实现）。</summary>
        public const int ArrowSlotCount = 3;

        /// <summary>专用容器总槽数 = 食物 3 + 箭矢 3（与 05 共享容器与持久化）。</summary>
        public const int TotalSlotCount = FoodSlotCount + ArrowSlotCount;

        /// <summary>箭矢槽起始索引（槽 3..5 归 05 箭矢）。</summary>
        public const int ArrowSlotStart = FoodSlotCount;

        /// <summary>槽索引是否属于食物区（0..2）。</summary>
        public static bool IsFoodSlot(int slotIndex)
        {
            return slotIndex >= 0 && slotIndex < FoodSlotCount;
        }

        /// <summary>
        /// 「可食用/可饮用」判定：原版食物（m_food&gt;0）或带消耗状态效果（蜜酒/特饮等 m_consumeStatusEffect）。
        /// 宿主侧把 <c>item.m_shared.m_food</c> 与 <c>item.m_shared.m_consumeStatusEffect != null</c> 喂进来。
        /// 魂肴正餐 m_food&gt;0；魂肴特饮 m_food==0 但 m_consumeStatusEffect 非空——两者都须可入快捷栏。
        /// </summary>
        public static bool IsQuickbarFood(float foodValue, bool hasConsumeStatusEffect)
        {
            return foodValue > 0f || hasConsumeStatusEffect;
        }

        /// <summary>
        /// 类别门禁（M6-13）：判定某物品能否放入指定快捷栏槽。
        /// * 食物格（0..2）：只收可食用/可饮用（isFood 真）且非箭矢类（双保险拒箭，双向 gate）；
        /// * 箭矢格（3..5）：只收 Ammo(9)/AmmoNonEquipable(23)（itemType 判定，双向 gate）；
        /// * 非法槽（越界/非 6 格容器内）一律 false。
        /// 宿主把 <c>item.m_shared.m_itemType</c> 的 int 值与 <c>IsQuickbarFood</c> 的布尔结果喂进来。
        /// </summary>
        public static bool CanPlaceInSlot(int slot, int itemType, bool isFood)
        {
            if (IsFoodSlot(slot))
            {
                if (ArrowQuickbarRules.IsArrowItemType(itemType)) return false;
                return isFood;
            }
            if (ArrowQuickbarRules.IsArrowSlot(slot)) return ArrowQuickbarRules.IsArrowItemType(itemType);
            return false;
        }

        /// <summary>
        /// 背包点击拦截决策：仅「食物 + 玩家自己的背包 + 未拖拽 + 按住 Alt」时拦截。
        /// Shift 保留给原版拆分、Ctrl 保留给原版快捷存箱、魂骨物品由 BoneQuickFuseRules 先行放行——不冲突。
        /// </summary>
        public static FoodQuickbarDecision DecideMove(bool isFood, bool insidePlayerInventory, bool hasDraggedItem, bool altHeld)
        {
            if (!isFood) return FoodQuickbarDecision.PassThrough;
            if (!insidePlayerInventory) return FoodQuickbarDecision.PassThrough;
            if (hasDraggedItem) return FoodQuickbarDecision.PassThrough;
            if (!altHeld) return FoodQuickbarDecision.PassThrough;
            return FoodQuickbarDecision.MoveToQuickbar;
        }

        /// <summary>
        /// 启动期主键重复告警：返回重复出现的主键名（大小写不敏感；忽略空串与 "None"）。
        /// 仅针对食物 3 键自检；与魂技九槽的跨组冲突不在本单范围。
        /// </summary>
        public static List<string> FindDuplicateKeys(IReadOnlyList<string> mainKeyNames)
        {
            var dup = new List<string>();
            if (mainKeyNames == null || mainKeyNames.Count < 2) return dup;

            var canonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var count = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < mainKeyNames.Count; i++)
            {
                string k = (mainKeyNames[i] ?? "").Trim();
                if (k.Length == 0 || string.Equals(k, "None", StringComparison.OrdinalIgnoreCase)) continue;
                int existing;
                if (count.TryGetValue(k, out existing))
                {
                    if (existing == 1) dup.Add(canonical[k]); // 报首见大小写（canonical）
                    count[k] = existing + 1;
                }
                else
                {
                    canonical[k] = k;
                    count[k] = 1;
                }
            }
            return dup;
        }

        /// <summary>
        /// 悬停物品 tooltip 卡死防护（M6-08）：槽位从「有物品」变为「空」时须隐藏 tooltip。
        /// 纯函数判定：wasShowingItem=tooltip 当前展示的是物品内容（非空槽提示）；
        /// nowHasItem=槽位此刻仍持有物品。两者组合后仅「曾展示物品 + 现已空」返回 true。
        /// </summary>
        public static bool ShouldHideTooltipOnEmpty(bool wasShowingItem, bool nowHasItem)
        {
            return wasShowingItem && !nowHasItem;
        }

        /// <summary>
        /// 快捷栏格右下角「数量/上限」角标文本（M6-10，对齐原版 InventoryGrid.m_amount 口径）：
        /// 仅当 maxStackSize &gt; 1 时返回 "stack/max"（如 "5/20"）；否则返回 null（单格物品不显示，避免 "1/1" 噪声）。
        /// 空槽由宿主侧独立隐藏（不进本函数）；stack 为槽内当前堆叠数（宿主已保证 &gt;0）。
        /// 数字一律经 InvariantCulture 格式化（杜绝系统区域把小数点/分组符带进来，对齐 Core 既有 HudViewModel 口径）。
        /// </summary>
        public static string CountText(int stack, int maxStackSize)
        {
            if (maxStackSize <= 1) return null;
            // 自守契约：宿主已保证 stack > 0（仅持有物品的槽才调用），此处纯函数再兜一层——
            // 非正 stack 视为无内容返回 null（宿主据此隐藏角标），杜绝 "0/20" 噪声与负值误显。
            if (stack <= 0) return null;
            return stack.ToString(CultureInfo.InvariantCulture) + "/" + maxStackSize.ToString(CultureInfo.InvariantCulture);
        }
    }
}
