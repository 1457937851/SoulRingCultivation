using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-07 装备背包行为改造（尘拍板：装备中隐藏 / 卸下回包 / 满包禁卸）—— 纯核心规则（Core 层，离线可测）。
    // 纯 netstandard2.1：不引用 UnityEngine / assembly_valheim / BepInEx / Harmony / Jotunn。
    //
    // 选型结论（取证 assembly_valheim 1.0.21 反编译）：
    //   两条路线对比 ——
    //   A. GUI 层隐藏 + 格子语义改造：装备物品保留在 m_inventory（沿用原版数据模型），
    //      装备时把 m_gridPos 移到哨兵位 (255,255) 释放背包格，卸下时分配真实格。
    //   B. 装备时物品真移出 m_inventory（独立容器）：破坏面大 —— 负重 IsEncumbered、修理
    //      GetWornItems、肾上腺素全套装 m_fullAdrenalineSE、OnInventoryChanged、死亡墓碑
    //      MoveInventoryToGrave、联机 ZDO 持久化（EquipInventoryItems 回装）全部需要补丁。
    //   选 A：语义破坏最小。装备物品仍留在 m_inventory 里，负重/耐久/修理/死亡掉落/联机同步
    //   天然沿用原版口径（原版本就把装备物品放在 m_inventory 且 MoveInventoryToGrave 跳过 m_equipped），
    //   只需对「格子计数 / 渲染 / 死亡墓碑归一 / 卸下准入」做定点补丁（见 EquipInventoryPatches）。
    //
    // 哨兵位 = (255,255)（byte.MaxValue）：正数避免 InventoryGrid.GetElement 负索引越界；
    //   序列化 (byte) 往返无损；GetElement(255,255) 越界返回 null → 装备物品天然不渲染（背包隐藏）。
    //
    // 无空位兜底（尘拍板第二轮口径）：任何「已卸下但仍在哨兵位」的物品，AssignFreeSlot 找不到空格时
    //   不得滞留哨兵（=背包不可见，等于消失）——改为落地掉在玩家脚边（ItemDrop.DropItem 静态落地 +
    //   OnPlayerDrop 标记），杜绝「unequipped 且哨兵位」滞留态。例外：死亡（墓碑 MoveInventoryToGrave
    //   会重排回填）、装备交换（EquipItem Postfix 的 ReassignLeftovers 会在新物品让出格子后回填）、
    //   任务物品（原版禁丢）。判定收敛为纯函数 ShouldDropToGround（见下）。
    // ================================================================================================

    /// <summary>背包网格坐标（纯 Core 表示，与 UnityEngine/assembly_valheim 解耦）。</summary>
    public readonly struct GridPos
    {
        public readonly int X;
        public readonly int Y;

        public GridPos(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    public static class EquipInventoryRules
    {
        /// <summary>装备物品在背包网格中的哨兵坐标分量（byte.MaxValue=255，序列化无损）。</summary>
        public const int Sentinel = 255;

        // 受管装备槽的 ItemType 值（ItemDrop.ItemData.ItemType，取证 assembly_valheim 反编译）：
        //   Helmet=6 Chest=7 Legs=11 Shoulder=17 Utility=18
        //
        // 尘拍板 A 口径（M6-07 收窄）：只隐藏护甲五件 + 腰带，武器类保持原版不隐藏。
        //   武器类（OneHandedWeapon=3 / Bow=4 / TwoHandedWeapon=14 / Torch=15 / TwoHandedWeaponLeft=22）
        //   剔除理由：武器隐藏影响快捷栏手感 —— 玩家依赖背包格/快捷栏数字键与滚动切换武器，
        //   若装备中的武器从背包格消失，换武器/快捷栏选中的可见性与手感都会被打乱，故武器保持原版占格行为。
        // 盾牌（Shield=5）第二轮口径剔除（尘拍板）：盾被迫卸下（如装双手武器顶掉盾）时若背包满，
        //   旧实现 AssignFreeSlot「无空格保持原样」会让盾滞留哨兵位=背包不可见（消失），故盾也加入
        //   「不隐藏」，保持原版占格行为（盾卸下走原版，无需空位）。
        // 工具(Tool=19)/弹药(Ammo=9,23)/饰品(Trinket=24)/消耗品等不在 7 槽范围，保持原版占格行为。
        private static readonly int[] s_managedTypes =
        {
            6, 7, 11, 17, 18,
        };

        public static bool IsSentinel(int x, int y)
        {
            return x == Sentinel && y == Sentinel;
        }

        public static bool IsSentinel(GridPos pos)
        {
            return pos.X == Sentinel && pos.Y == Sentinel;
        }

        /// <summary>是否属于 M6-07 受管的 7 装备槽类型（装备态背包隐藏）。</summary>
        public static bool IsManagedEquipType(int itemType)
        {
            for (int i = 0; i < s_managedTypes.Length; i++)
            {
                if (s_managedTypes[i] == itemType) return true;
            }
            return false;
        }

        public static bool IsInGrid(int x, int y, int width, int height)
        {
            return x >= 0 && y >= 0 && x < width && y < height;
        }

        /// <summary>统计占据真实背包格（非哨兵）的物品数。</summary>
        public static int CountGridItems(IReadOnlyCollection<GridPos> positions, int width, int height)
        {
            int n = 0;
            foreach (GridPos p in positions)
            {
                if (IsInGrid(p.X, p.Y, width, height)) n++;
            }
            return n;
        }

        /// <summary>是否存在可容纳「卸下物品」的空背包格。</summary>
        public static bool HasFreeSlot(IReadOnlyCollection<GridPos> positions, int width, int height)
        {
            return CountGridItems(positions, width, height) < width * height;
        }

        /// <summary>自顶向下找第一个空格；无则返回哨兵位。</summary>
        public static GridPos FindFreeSlot(IReadOnlyCollection<GridPos> occupied, int width, int height)
        {
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool taken = false;
                    foreach (GridPos o in occupied)
                    {
                        if (o.X == x && o.Y == y)
                        {
                            taken = true;
                            break;
                        }
                    }
                    if (!taken) return new GridPos(x, y);
                }
            }
            return new GridPos(Sentinel, Sentinel);
        }

        /// <summary>墓碑归一：容纳 itemCount 件物品所需的最小行数（不低于现有高度）。</summary>
        public static int RequiredGraveHeight(int itemCount, int width, int currentHeight)
        {
            if (itemCount <= 0) return Math.Max(1, currentHeight);
            int needed = (itemCount + width - 1) / width;
            return Math.Max(currentHeight, needed);
        }

        /// <summary>满包禁卸提示（双语）。</summary>
        public static string InventoryFullMessage(bool en)
        {
            return en ? "Inventory is full — cannot unequip" : "背包已满，无法卸下装备";
        }

        /// <summary>
        /// 无空位兜底判定（纯函数，离线可测）：已卸下且仍在哨兵位的物品，在背包无空格时是否应「落地」而非滞留哨兵。
        /// 例外（返回 false，交对应流程处理）：
        ///   - isQuestItem：任务物品原版禁丢（Humanoid.DropItem 对 m_questItem 直接拒绝）；
        ///   - isDead：死亡期间墓碑 MoveInventoryToGrave 会重排回填，落地会提前把装备撒在地上；
        ///   - inEquipSwap：装备交换期间新物品尚未让出格子，落地会抢跑（EquipItem Postfix 的
        ///     ReassignLeftovers 会在新物品移到哨兵位后回填旧装备）。
        /// </summary>
        public static bool ShouldDropToGround(bool isDead, bool inEquipSwap, bool isQuestItem)
        {
            if (isQuestItem) return false;
            if (isDead) return false;
            if (inEquipSwap) return false;
            return true;
        }
    }
}
