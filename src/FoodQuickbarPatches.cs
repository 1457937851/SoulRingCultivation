using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-04 食物快捷栏 Harmony 补丁：Alt+左键放入 / 死亡随背包进墓碑 / 食物 tooltip 提示。
    // 与魂骨快捷融合 PatchBoneQuickFuse 同挂 InventoryGui.OnSelectedItem：二者互斥
    // （魂骨 != 食物，各自对非目标物品返回 PassThrough），无优先级冲突。
    // ================================================================================================

    [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
    public static class PatchFoodQuickbarPutIn
    {
        private static readonly FieldInfo s_dragItemField = AccessTools.Field(typeof(InventoryGui), "m_dragItem");
        private static readonly FieldInfo s_dragGoField = AccessTools.Field(typeof(InventoryGui), "m_dragGo");

        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(InventoryGui __instance, InventoryGrid grid, ItemDrop.ItemData item, Vector2i pos, InventoryGrid.Modifier mod)
        {
            try
            {
                // 只有「左键拾取（Select）」路径才考虑拦截；Shift 拆分/Ctrl 快捷存箱/拖拽落地一律放行
                if (mod != InventoryGrid.Modifier.Select) return true;
                if (item == null || item.m_shared == null) return true;

                var p = Player.m_localPlayer;
                var inv = p != null ? p.GetInventory() : null;
                bool insidePlayerInventory = grid != null && inv != null && ReferenceEquals(grid.GetInventory(), inv);

                var dragItem = (__instance != null && s_dragItemField != null)
                    ? s_dragItemField.GetValue(__instance) as ItemDrop.ItemData
                    : null;
                var dragGo = (__instance != null && s_dragGoField != null)
                    ? s_dragGoField.GetValue(__instance) as GameObject
                    : null;
                bool hasDraggedItem = dragItem != null || dragGo != null;

                bool altHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);

                bool isFood = FoodQuickbarRuntime.IsQuickbarFood(item);
                if (FoodQuickbarRules.DecideMove(isFood, insidePlayerInventory, hasDraggedItem, altHeld) == FoodQuickbarDecision.PassThrough)
                    return true;

                if (p == null || p.IsDead()) return true;
                FoodQuickbarRuntime.MoveInFromInventory(p, item);
                // 拦截成功：不再走原版 SetupDragItem（不拾起、不拖影）
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[FoodQuickbar] put-in patch failed: " + e.Message);
                return true;
            }
        }
    }

    // 死亡掉落：在 CreateTombStone 前把快捷栏食物倒回背包，随背包统一进墓碑/保留/删除规则
    [HarmonyPatch(typeof(Player), "CreateTombStone")]
    public static class PatchFoodQuickbarDeath
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(Player __instance)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer) return;
                FoodQuickbarRuntime.SpillToInventoryOnDeath(__instance);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[FoodQuickbar] death spill failed: " + e.Message);
            }
        }
    }

    // 食物/蜜酒 tooltip 尾注：Alt+左键放入食物快捷栏（提高发现性）
    [HarmonyPatch(typeof(ItemDrop.ItemData), "GetTooltip", new Type[] { typeof(int) })]
    public static class PatchFoodQuickbarTooltip
    {
        static void Postfix(ItemDrop.ItemData __instance, ref string __result)
        {
            try
            {
                if (__instance == null || __instance.m_shared == null) return;
                if (!FoodQuickbarRuntime.IsQuickbarFood(__instance)) return;
                __result = (__result == null ? "" : __result) + "\n<color=#8C939B>" + L.T("quickbar_putin_tip") + "</color>";
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[FoodQuickbar] tooltip patch failed: " + e.Message);
            }
        }
    }
}
