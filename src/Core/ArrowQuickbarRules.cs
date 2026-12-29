using System;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-05 箭矢快捷栏纯核心规则（Core 层，离线可测）。
    // 纯 netstandard2.1：不引用 UnityEngine / assembly_valheim / BepInEx / Harmony / Jotunn。
    //
    // 职责：
    //   1) 箭矢槽索引归属（3..5，复用 M6-04 6 格容器）；箭矢类物品判定（Ammo/AmmoNonEquipable）；
    //   2) Alt+左键把箭矢从背包移入快捷栏的拦截决策（与食物 DecideMove 同口径）；
    //   3) 切箭（默认 Alt+4/Alt+5/Alt+6）决策：选中槽箭矢能否成为当前武器弹药（纯字符串/布尔输入，可测）；
    //   4) 同型箭栈合并量 + 同型判定（合并依据 prefab+品质+世界等级，供 05 放入时合并）。
    //
    // 取弹路径取证结论（详见工单 05 Comments）：
    //   * 原版 Inventory.GetAmmoItem(ammoName) 按「背包格位 m_gridPos.y*m_width+m_gridPos.x 最小」
    //     （即背包左上优先）在多叠同型箭中选一叠；
    //   * Attack.HaveAmmo / EquipAmmoItem / UseAmmo 三处都先读 Humanoid.GetAmmoItem()（当前 m_ammoItem），
    //     校验「在背包 + ammoType 匹配」否则回落背包左上优先；
    //   * UseAmmo 最终走 GetInventory().RemoveItem(ammoItem, 1)——不在背包的物品会被 RemoveItem 拒绝、不扣减。
    //   因此快捷栏箭矢（在自定义容器、不在背包）必须「接管取弹路径」而非「改写 m_ammoType」：
    //   改写 m_ammoType 只能切换弹药类型，无法在多叠同型箭中选择具体哪一叠。
    // ================================================================================================

    /// <summary>从背包点击箭矢物品时，「Alt+左键」是否拦截为移入箭矢快捷栏的决策。</summary>
    public enum ArrowQuickbarDecision
    {
        PassThrough = 0,     // 放行给原版处理（拖拽 / 拆分 / 快捷存箱 / 魂骨融合）
        MoveToQuickbar = 1,  // 拦截：把该箭矢移入箭矢快捷栏
    }

    /// <summary>切箭（默认按 Alt+4/Alt+5/Alt+6，可在 [按键] 改绑定）决策结果。</summary>
    public enum ArrowSwitchDecision
    {
        Switch = 0,        // 可切换：选中槽箭矢类型匹配当前武器弹药类型
        EmptySlot = 1,     // 选中槽为空
        NoAmmoType = 2,    // 当前武器无弹药类型（m_ammoType 空：徒手/近战/魂力弓）
        TypeMismatch = 3,  // 选中槽箭矢与当前武器弹药类型不符（箭 vs 弩箭）
    }

    public static class ArrowQuickbarRules
    {
        // ItemDrop.ItemData.ItemType 枚举值（取证 assembly_valheim 1.0.21：Ammo=9、AmmoNonEquipable=23）。
        // Core 层不能引用 assembly_valheim，故以常量锁定；宿主侧仍用 ItemDrop.ItemData.ItemType 直接判定。
        public const int AmmoItemType = 9;
        public const int AmmoNonEquipableItemType = 23;

        /// <summary>槽索引是否属于箭矢区（3..5）。</summary>
        public static bool IsArrowSlot(int slotIndex)
        {
            return slotIndex >= FoodQuickbarRules.ArrowSlotStart && slotIndex < FoodQuickbarRules.TotalSlotCount;
        }

        /// <summary>「箭矢类」判定：Ammo 或 AmmoNonEquipable（宿主把 item.m_shared.m_itemType 的 int 值喂进来）。</summary>
        public static bool IsArrowItemType(int itemType)
        {
            return itemType == AmmoItemType || itemType == AmmoNonEquipableItemType;
        }

        /// <summary>背包点击拦截决策：仅「箭矢 + 玩家自己的背包 + 未拖拽 + 按住 Alt」时拦截。</summary>
        public static ArrowQuickbarDecision DecideMove(bool isArrow, bool insidePlayerInventory, bool hasDraggedItem, bool altHeld)
        {
            if (!isArrow) return ArrowQuickbarDecision.PassThrough;
            if (!insidePlayerInventory) return ArrowQuickbarDecision.PassThrough;
            if (hasDraggedItem) return ArrowQuickbarDecision.PassThrough;
            if (!altHeld) return ArrowQuickbarDecision.PassThrough;
            return ArrowQuickbarDecision.MoveToQuickbar;
        }

        /// <summary>弹药类型匹配：两者都非空且 Ordinal 相等（如 $ammo_arrows vs $ammo_arrows）。</summary>
        public static bool AmmoTypeMatches(string weaponAmmoType, string arrowAmmoType)
        {
            return !string.IsNullOrEmpty(weaponAmmoType)
                && !string.IsNullOrEmpty(arrowAmmoType)
                && string.Equals(weaponAmmoType, arrowAmmoType, StringComparison.Ordinal);
        }

        /// <summary>切箭决策（纯函数）：按下快捷键后，选中槽箭矢能否成为当前武器弹药。</summary>
        public static ArrowSwitchDecision ResolveSwitch(bool slotHasArrow, string weaponAmmoType, string arrowAmmoType)
        {
            if (!slotHasArrow) return ArrowSwitchDecision.EmptySlot;
            if (!AmmoTypeMatches(weaponAmmoType, arrowAmmoType))
            {
                return string.IsNullOrEmpty(weaponAmmoType)
                    ? ArrowSwitchDecision.NoAmmoType
                    : ArrowSwitchDecision.TypeMismatch;
            }
            return ArrowSwitchDecision.Switch;
        }

        /// <summary>把 incoming 并入已有栈时最多能并入多少（超 maxStack 截断）。</summary>
        public static int MergeAmount(int existingStack, int maxStack, int incomingStack)
        {
            if (maxStack <= 0 || existingStack >= maxStack || incomingStack <= 0) return 0;
            return Math.Min(maxStack - existingStack, incomingStack);
        }

        /// <summary>同型栈判定（合并依据）：prefab 名 + 品质 + 世界等级一致。</summary>
        public static bool SameStack(string prefabA, int qualityA, int worldLevelA, string prefabB, int qualityB, int worldLevelB)
        {
            return string.Equals(prefabA, prefabB, StringComparison.OrdinalIgnoreCase)
                && qualityA == qualityB
                && worldLevelA == worldLevelB;
        }
    }
}
