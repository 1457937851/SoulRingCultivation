using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-07 装备背包行为改造 —— Harmony 补丁层（Unity 层）。
    // 选型：Route A（装备物品保留 m_inventory + 哨兵 m_gridPos 释放背包格），语义破坏最小。
    // 详见 Core/EquipInventoryRules.cs 选型结论与语义保全逐项证据。
    //
    // 补丁点（真实符号均经 assembly_valheim 1.0.21 反编译核实）：
    //   1. Humanoid.EquipItem(ItemData, bool)   Postfix —— 装备物品移到哨兵位 + 回填被换下的旧装备。
    //   2. Humanoid.UnequipItem(ItemData, bool) Postfix —— 卸下物品分配真实格（尽力而为，覆盖死亡/切换等旁路）。
    //   3. Inventory.HaveEmptySlot / GetEmptySlots / SlotsUsedPercentage / CanAddItem —— 空格计数排除哨兵装备，
    //      否则拾取（AutoPickup）、制造（InventoryGui）、墓碑取回（TombStone）会误判背包满。
    //   4. Humanoid.DropInvalidItems —— 跳过哨兵装备（避免重生 OnSpawned→SetInventorySize 时被当非法物品丢弃）。
    //   5. Inventory.MoveInventoryToGrave —— 墓碑格子归一 + 按需扩行（避免满包死亡时装备物品不可见/丢失）。
    // ================================================================================================

    public static class EquipInventoryPatches
    {
        // 标记当前是否处于 Humanoid.EquipItem 调用栈中（装备交换场景：换装时 UnequipItem Postfix 不落地，
        // 交由 EquipItem Postfix 的 ReassignLeftovers 在新物品移到哨兵位、让出格子后统一回填/落地）。
        [ThreadStatic]
        internal static bool s_inEquipItem;

        /// <summary>统计占据真实背包格（非哨兵）的物品数，供空格计数补丁复用。</summary>
        internal static int CountGridItems(Inventory inv)
        {
            int w = inv.GetWidth();
            int h = inv.GetHeight();
            int n = 0;
            foreach (ItemDrop.ItemData item in inv.GetAllItems())
            {
                if (item == null || item.m_shared == null) continue;
                if (EquipInventoryRules.IsInGrid(item.m_gridPos.x, item.m_gridPos.y, w, h)) n++;
            }
            return n;
        }

        /// <summary>
        /// 为卸下（哨兵位）物品分配一个真实空格；无空格时若判定应落地，则落地掉在玩家脚边（绝不滞留哨兵）。
        /// 返回 true=已分配到真实格；false=无空格（已落地，或交死亡/交换/任务物品流程处理）。
        /// </summary>
        internal static bool AssignFreeSlot(Humanoid human, Inventory inv, ItemDrop.ItemData item)
        {
            if (inv == null || item == null) return false;
            int w = inv.GetWidth();
            int h = inv.GetHeight();
            var occupied = new List<GridPos>();
            foreach (ItemDrop.ItemData it in inv.GetAllItems())
            {
                if (it == null) continue;
                if (EquipInventoryRules.IsInGrid(it.m_gridPos.x, it.m_gridPos.y, w, h))
                    occupied.Add(new GridPos(it.m_gridPos.x, it.m_gridPos.y));
            }
            GridPos free = EquipInventoryRules.FindFreeSlot(occupied, w, h);
            if (!EquipInventoryRules.IsSentinel(free))
            {
                item.m_gridPos = new Vector2i(free.X, free.Y);
                return true;
            }

            // 无空格：不得滞留哨兵。无 human 无法落地（防御，实际调用均传 __instance），交后续流程。
            if (human == null) return false;
            bool isQuest = item.m_shared != null && item.m_shared.m_questItem;
            if (EquipInventoryRules.ShouldDropToGround(human.IsDead(), s_inEquipItem, isQuest))
            {
                DropItemAtFeet(human, inv, item);
            }
            return false;
        }

        /// <summary>
        /// 无空格兜底落地：物品从背包移除后经 ItemDrop.DropItem 静态落地在玩家脚边（+forward+up，与
        /// Humanoid.DropItem 同位置口径），并调用 OnPlayerDrop 标记（m_autoPickup=false，玩家丢弃不自动拾取）。
        /// 直接走静态落地而非 Humanoid.DropItem，避免其内部再触发 UnequipItem 造成递归。
        /// </summary>
        private static void DropItemAtFeet(Humanoid human, Inventory inv, ItemDrop.ItemData item)
        {
            if (human == null || inv == null || item == null || item.m_shared == null) return;
            if (item.m_shared.m_questItem)
            {
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[EquipInv] 任务物品不可落地，暂留哨兵位: " + item.m_shared.m_name);
                return;
            }
            if (item.m_dropPrefab == null)
            {
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[EquipInv] 无落地预制体，暂留哨兵位避免丢失: " + item.m_shared.m_name);
                return;
            }
            int stack = item.m_stack;
            if (!inv.RemoveItem(item)) return; // 已不在背包（防御）
            Vector3 pos = human.transform.position + human.transform.forward + human.transform.up;
            ItemDrop drop = ItemDrop.DropItem(item, stack, pos, human.transform.rotation);
            if (drop != null) drop.OnPlayerDrop();
            if (DouluoPlugin.Log != null)
                DouluoPlugin.Log.LogInfo("[EquipInv] 背包满，已卸下物品落地脚边: " + item.m_shared.m_name + " x" + stack);
        }

        /// <summary>回填「已卸下但仍在哨兵位」的旧装备（装备替换时被换下的那件）；无空格时落地兜底。</summary>
        internal static void ReassignLeftovers(Humanoid human, Inventory inv)
        {
            if (inv == null) return;
            // 快照遍历：AssignFreeSlot 兜底落地会 RemoveItem，避免迭代中修改 m_inventory 抛异常。
            var snapshot = new List<ItemDrop.ItemData>(inv.GetAllItems());
            foreach (ItemDrop.ItemData it in snapshot)
            {
                if (it == null || it.m_shared == null) continue;
                if (it.m_equipped) continue;
                if (!EquipInventoryRules.IsSentinel(it.m_gridPos.x, it.m_gridPos.y)) continue;
                AssignFreeSlot(human, inv, it);
            }
        }
    }

    [HarmonyPatch(typeof(Humanoid), "EquipItem")]
    public static class PatchEquipInventoryEquip
    {
        // 前置：标记进入 EquipItem 调用栈，让换装时被 UnequipItem Postfix 卸下的旧装备先不落地，
        // 等本 Postfix 把新物品移到哨兵位、让出格子后由 ReassignLeftovers 统一回填（无空格再落地）。
        static void Prefix()
        {
            EquipInventoryPatches.s_inEquipItem = true;
        }

        static void Postfix(Humanoid __instance, ItemDrop.ItemData item)
        {
            // 先清标记：进入 ReassignLeftovers 前恢复非交换态，无空格时允许落地兑底。
            EquipInventoryPatches.s_inEquipItem = false;
            try
            {
                if (item == null || item.m_shared == null) return;
                if (!item.m_equipped) return; // 装备失败（耐久 0 / 已装备 / 不可装备）不处理
                if (!EquipInventoryRules.IsManagedEquipType((int)item.m_shared.m_itemType)) return;
                item.m_gridPos = new Vector2i(EquipInventoryRules.Sentinel, EquipInventoryRules.Sentinel);
                EquipInventoryPatches.ReassignLeftovers(__instance, __instance.GetInventory());
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[EquipInv] EquipItem postfix failed: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(Humanoid), "UnequipItem")]
    public static class PatchEquipInventoryUnequip
    {
        static void Postfix(Humanoid __instance, ItemDrop.ItemData item)
        {
            try
            {
                if (item == null || item.m_shared == null) return;
                if (item.m_equipped) return; // 仍在装备态（理论上不会）不处理
                if (!EquipInventoryRules.IsSentinel(item.m_gridPos.x, item.m_gridPos.y)) return;
                EquipInventoryPatches.AssignFreeSlot(__instance, __instance.GetInventory(), item);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[EquipInv] UnequipItem postfix failed: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(Inventory), "HaveEmptySlot")]
    public static class PatchEquipInventoryHaveEmptySlot
    {
        static bool Prefix(Inventory __instance, ref bool __result)
        {
            try
            {
                int w = __instance.GetWidth();
                int h = __instance.GetHeight();
                __result = EquipInventoryPatches.CountGridItems(__instance) < w * h;
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[EquipInv] HaveEmptySlot prefix failed: " + e.Message);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(Inventory), "GetEmptySlots")]
    public static class PatchEquipInventoryGetEmptySlots
    {
        static bool Prefix(Inventory __instance, ref int __result)
        {
            try
            {
                int w = __instance.GetWidth();
                int h = __instance.GetHeight();
                __result = w * h - EquipInventoryPatches.CountGridItems(__instance);
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[EquipInv] GetEmptySlots prefix failed: " + e.Message);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(Inventory), "SlotsUsedPercentage")]
    public static class PatchEquipInventorySlotsUsed
    {
        static bool Prefix(Inventory __instance, ref float __result)
        {
            try
            {
                int w = __instance.GetWidth();
                int h = __instance.GetHeight();
                if (w * h <= 0)
                {
                    __result = 0f;
                    return false;
                }
                __result = (float)EquipInventoryPatches.CountGridItems(__instance) / (w * h) * 100f;
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[EquipInv] SlotsUsedPercentage prefix failed: " + e.Message);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(Inventory), "CanAddItem", new[] { typeof(ItemDrop.ItemData), typeof(int) })]
    public static class PatchEquipInventoryCanAddItem
    {
        static bool Prefix(Inventory __instance, ItemDrop.ItemData item, int stack, ref bool __result)
        {
            try
            {
                if (item == null || item.m_shared == null)
                {
                    __result = false;
                    return false;
                }
                int s = stack <= 0 ? item.m_stack : stack;
                int w = __instance.GetWidth();
                int h = __instance.GetHeight();
                int freeStack = __instance.FindFreeStackSpace(item.m_shared.m_name, item.m_worldLevel);
                int freeSlots = w * h - EquipInventoryPatches.CountGridItems(__instance);
                __result = freeStack + freeSlots * item.m_shared.m_maxStackSize >= s;
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[EquipInv] CanAddItem prefix failed: " + e.Message);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(Humanoid), "DropInvalidItems")]
    public static class PatchEquipInventoryDropInvalid
    {
        static bool Prefix(Humanoid __instance)
        {
            try
            {
                Inventory inv = __instance.GetInventory();
                if (inv == null) return false;
                int w = inv.GetWidth();
                int h = inv.GetHeight();
                var toDrop = new List<ItemDrop.ItemData>();
                foreach (ItemDrop.ItemData item in inv.GetAllItems())
                {
                    if (item == null) continue;
                    // 装备物品（哨兵位）是合法隐藏态，不是非法坐标，必须保留。
                    if (EquipInventoryRules.IsSentinel(item.m_gridPos.x, item.m_gridPos.y)) continue;
                    if (!EquipInventoryRules.IsInGrid(item.m_gridPos.x, item.m_gridPos.y, w, h)) toDrop.Add(item);
                }
                foreach (ItemDrop.ItemData item in toDrop) __instance.DropItem(inv, item, item.m_stack);
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[EquipInv] DropInvalidItems prefix failed: " + e.Message);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(Inventory), "MoveInventoryToGrave")]
    public static class PatchEquipInventoryGrave
    {
        static void Postfix(Inventory __instance)
        {
            try
            {
                // 墓碑格子归一：装备物品卸下后仍带哨兵坐标，重排为紧凑布局并按需扩行，避免满包死亡丢装备。
                List<ItemDrop.ItemData> items = __instance.GetAllItems();
                if (items == null || items.Count == 0) return;
                int w = __instance.GetWidth();
                if (w <= 0) w = 1;
                int h = EquipInventoryRules.RequiredGraveHeight(items.Count, w, __instance.GetHeight());
                if (h > __instance.GetHeight()) __instance.SetHeight(h);
                for (int i = 0; i < items.Count; i++)
                {
                    items[i].m_gridPos = new Vector2i(i % w, i / w);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[EquipInv] MoveInventoryToGrave postfix failed: " + e.Message);
            }
        }
    }
}
