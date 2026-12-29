using System;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-03 装备列纯核心规则（Core 层，离线可测）。
    // 纯 netstandard2.1：不引用 UnityEngine / assembly_valheim / BepInEx / Harmony / Jotunn。
    // 职责：
    //   1) 定义左列 7 个装备槽的固定顺序与槽位角色；
    //   2) 单字段槽位（头盔/胸甲/腿甲/披风/腰带）→ Humanoid 装备字段名的映射（Unity 侧用反射读取 protected 字段）；
    //   3) 空槽/标题/卸下提示文案（双语，经 L.UseEnglish 切换）；
    //   4) 武器/盾的左右手归位判定（原版 m_rightItem / m_leftItem 语义，纯布尔输入）。
    //
    // 原版口径（取证自 assembly_valheim Humanoid/Inventory/ItemData 反编译）：
    //   原版 EquipItem 不搬动 item.m_gridPos——装备物品保留在背包格内，仅置 m_equipped=true；
    //   原版 UnequipItem 只清装备字段 + m_equipped=false，物品仍在原背包格。
    //   因此「点击卸下回背包」天然满足、无需空位保护（物品从未离开背包格）。
    //   spec §4 已按此取证更正（提交 64e7cc5）：装备占格、卸下无需空位。
    //   实机（含腰带 Megingjord 是否占格）待端内复核，见工单 03 首步 Comments。
    // ================================================================================================

    /// <summary>左列 7 个装备槽角色。</summary>
    public enum EquipSlotRole
    {
        Helmet = 0,
        Chest = 1,
        Legs = 2,
        Shoulder = 3,
        Weapon = 4,
        Shield = 5,
        Utility = 6,
    }

    /// <summary>武器/盾可能落于右手或左手的归位结果。</summary>
    public enum EquipHand
    {
        None = 0,
        Right = 1,
        Left = 2,
    }

    public static class EquipmentColumnRules
    {
        public const int SlotCount = 7;

        // 7 槽固定顺序（头盔/胸甲/腿甲/披风/武器/盾/腰带）
        public static readonly EquipSlotRole[] SlotOrder =
        {
            EquipSlotRole.Helmet,
            EquipSlotRole.Chest,
            EquipSlotRole.Legs,
            EquipSlotRole.Shoulder,
            EquipSlotRole.Weapon,
            EquipSlotRole.Shield,
            EquipSlotRole.Utility,
        };

        /// <summary>
        /// 单字段槽位 → Humanoid 装备字段名（Unity 侧经 HarmonyLib.AccessTools.Field 反射读取 protected 字段）。
        /// 武器/盾不是单字段（需结合 m_rightItem + m_leftItem 归位，见 WeaponHand / ShieldHand），故返回空串。
        /// </summary>
        public static string FieldName(EquipSlotRole role)
        {
            switch (role)
            {
                case EquipSlotRole.Helmet: return "m_helmetItem";
                case EquipSlotRole.Chest: return "m_chestItem";
                case EquipSlotRole.Legs: return "m_legItem";
                case EquipSlotRole.Shoulder: return "m_shoulderItem";
                case EquipSlotRole.Utility: return "m_utilityItem";
                case EquipSlotRole.Weapon:
                case EquipSlotRole.Shield:
                default:
                    return "";
            }
        }

        /// <summary>空槽部位名（双语）。</summary>
        public static string DisplayName(EquipSlotRole role, bool en)
        {
            switch (role)
            {
                case EquipSlotRole.Helmet: return en ? "Helmet" : "头盔";
                case EquipSlotRole.Chest: return en ? "Chest" : "胸甲";
                case EquipSlotRole.Legs: return en ? "Legs" : "腿甲";
                case EquipSlotRole.Shoulder: return en ? "Cape" : "披风";
                case EquipSlotRole.Weapon: return en ? "Weapon" : "武器";
                case EquipSlotRole.Shield: return en ? "Shield" : "盾";
                case EquipSlotRole.Utility: return en ? "Utility" : "腰带";
                default: return "";
            }
        }

        /// <summary>左列标题（双语）。</summary>
        public static string ColumnTitle(bool en)
        {
            return en ? "Equipment" : "装备";
        }

        /// <summary>空槽悬停提示（双语）。</summary>
        public static string EmptyHint(EquipSlotRole role, bool en)
        {
            string slot = DisplayName(role, en);
            return en
                ? "Empty " + slot + " slot\nEquip from the backpack right-click menu"
                : "空" + slot + "槽\n从背包右键穿戴";
        }

        /// <summary>已装备槽悬停提示尾注（双语）。</summary>
        public static string UnequipHint(bool en)
        {
            return en ? "Click to unequip" : "点击卸下回背包";
        }

        // 武器归位：优先右手武器，其次左手武器（弓 / 双手左手武器），都无则 None。
        public static EquipHand WeaponHand(bool rightIsWeapon, bool leftIsWeapon)
        {
            if (rightIsWeapon) return EquipHand.Right;
            if (leftIsWeapon) return EquipHand.Left;
            return EquipHand.None;
        }

        // 盾归位：仅左手盾（原版 Shield 永远落 m_leftItem）。
        public static EquipHand ShieldHand(bool leftIsShield)
        {
            return leftIsShield ? EquipHand.Left : EquipHand.None;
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
    }
}
