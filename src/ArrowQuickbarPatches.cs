using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-05 箭矢快捷栏 Harmony 补丁。
    //
    // 1) Alt+左键放入：与食物 PatchFoodQuickbarPutIn 同挂 InventoryGui.OnSelectedItem，二者互斥
    //    （食物 != 箭矢，各自对非目标物品返回 PassThrough），无优先级冲突。
    // 2) 取弹路径接管（关键）：原版 Attack.HaveAmmo / EquipAmmoItem / UseAmmo 只认「背包内」弹药
    //    （UseAmmo 最终 GetInventory().RemoveItem 对不在背包的物品拒绝扣减），而快捷栏箭矢在自定义容器、
    //    不在背包。故接管这三处，让选中槽箭矢在类型匹配时被当作当前弹药并正确扣减。
    // 3) 箭矢 tooltip 尾注：Alt+左键放入箭矢快捷栏（提高发现性）。
    //
    // 取证见 src/Core/ArrowQuickbarRules.cs 头注释：改写 m_ammoType 无法在多叠同型箭中选具体哪一叠，
    // 故选「接管取弹路径」。
    // ================================================================================================

    // Alt+左键把背包箭矢移入箭矢快捷栏（与食物补丁同口径）。
    [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
    public static class PatchArrowQuickbarPutIn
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

                bool isArrow = FoodQuickbarRuntime.IsArrowItem(item);
                if (ArrowQuickbarRules.DecideMove(isArrow, insidePlayerInventory, hasDraggedItem, altHeld) == ArrowQuickbarDecision.PassThrough)
                    return true;

                if (p == null || p.IsDead()) return true;
                FoodQuickbarRuntime.MoveInArrowFromInventory(p, item);
                // 拦截成功：不再走原版 SetupDragItem（不拾起、不拖影）
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[ArrowQuickbar] put-in patch failed: " + e.Message);
                return true;
            }
        }
    }

    // HaveAmmo：原版在背包无匹配弹药时返回 false 并显示 $msg_outof。若选中槽箭矢匹配，直接判定有弹药。
    [HarmonyPatch(typeof(Attack), "HaveAmmo")]
    public static class PatchArrowHaveAmmo
    {
        static bool Prefix(Humanoid character, ItemDrop.ItemData weapon, ref bool __result)
        {
            try
            {
                if (character == null || character != Player.m_localPlayer) return true;
                if (FoodQuickbarRuntime.HasSelectedAmmoFor(weapon))
                {
                    __result = true;
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[ArrowQuickbar] HaveAmmo patch failed: " + e.Message);
                return true;
            }
        }
    }

    // EquipAmmoItem：原版把背包内弹药 equip 为 m_ammoItem（最终 Humanoid.EquipItem）。
    //
    // M6-12 根因（flash 取证闭环）：原版 EquipAmmoItem 的 IL 在背包无箭时 Inventory.GetAmmoItem 返回 null，
    //   紧接着 ldfld ItemData::m_shared（不判空）→ NRE。M6-05 只挂了 Postfix，故「背包无箭 + 快捷栏有选中箭」
    //   时 HaveAmmo Prefix 先放行返回 true，随后原版 EquipAmmoItem 体在背包无箭处 NRE（端内日志 392 次）。
    //
    // 修复（M6-12）：原 Postfix 的「覆盖 m_ammoItem」职责合并进 Prefix，Postfix 删除——
    //   原 Postfix 只在 TryGetSelectedAmmo 命中（即 HasSelectedAmmoFor 为真）时覆盖，而该前提恰是
    //   本 Prefix 的接管条件，保留 Postfix 会造成双写死代码。Prefix 条件与 HaveAmmo Prefix 完全对称：
    //   * HasSelectedAmmoFor(weapon) 为真（选中槽箭矢类型匹配当前武器）→ 先 __result=true 锁定接管结果，
    //     再直写 m_ammoItem，跳过原版体（避免 NRE + 优先消费快捷栏，与 HaveAmmo 对称口径）；
    //     写入失败由 SetEquippedAmmo 内部 self-catch 兜底（仅告警不影响射击），绝不回退原版体。
    //   * 否则完全放行原版（快捷栏无选中/类型不匹配：背包有箭走原版 equip；背包无箭由原版 HaveAmmo 拦截，
    //     不会走到这里）。
    //
    //   接管分支一旦成立即单向（绝不回退原版体）：catch 用 tookOver 标记区分——已接管异常仍 return false
    //   （__result 已锁定 true）；守卫/未接管路径异常才 return true 放行原版降级。
    //
    // 注意目标方法为 private static bool（sigcheck 复核签名（参数名 character/weapon、返回 Boolean）；private static 经 PE 元数据 MethodAttributes=0x0091 复核），
    //   character/weapon 按参数名注入，Prefix 用 ref bool __result 绑定返回值。
    [HarmonyPatch(typeof(Attack), "EquipAmmoItem")]
    public static class PatchArrowEquipAmmo
    {
        static bool Prefix(Humanoid character, ItemDrop.ItemData weapon, ref bool __result)
        {
            bool tookOver = false;
            try
            {
                if (character == null || character != Player.m_localPlayer) return true;
                if (FoodQuickbarRuntime.HasSelectedAmmoFor(weapon))
                {
                    tookOver = true;
                    // 先锁定接管结果：写入失败由 SetEquippedAmmo 内部 self-catch 兜底，不回退原版体。
                    __result = true;
                    ItemDrop.ItemData arrow;
                    if (FoodQuickbarRuntime.TryGetSelectedAmmo(weapon, out arrow) && arrow != null)
                        FoodQuickbarRuntime.SetEquippedAmmo(character, arrow);
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[ArrowQuickbar] EquipAmmoItem prefix failed: " + e.Message);
                // 已接管（tookOver=true，__result 已锁定 true）→ 仍跳过原版，避免回退 NRE；
                // 守卫/未接管路径 → 放行原版降级。
                return tookOver ? false : true;
            }
        }
    }

    // UseAmmo：原版从背包 RemoveItem(1)。选中槽箭矢匹配时改从快捷栏扣减并把箭矢设为 Attack.m_ammoItem（弹道统计源）。
    //
    // M6-12 复核（out 参数 ref 绑定）：目标签名为 instance bool UseAmmo(ItemData& ammoItem)（sigcheck 复核）。
    //   原版 ammoItem 是 byref 输出参数，Harmony Prefix 用 ref ItemDrop.ItemData ammoItem 绑定 byref 合法
    //   （05 merger 已确认），ConsumeSelectedAmmo 命中时写回 out 参 + 直写 Attack.m_ammoItem，__result=true 跳过原版；
    //   不命中则 return true 放行原版（从背包扣减）。异常路径由外层 try/catch 带 LogWarning 兜底，无空 catch。
    [HarmonyPatch(typeof(Attack), "UseAmmo")]
    public static class PatchArrowUseAmmo
    {
        private static readonly FieldInfo s_characterField = AccessTools.Field(typeof(Attack), "m_character");
        private static readonly FieldInfo s_weaponField = AccessTools.Field(typeof(Attack), "m_weapon");
        private static readonly FieldInfo s_ammoItemField = AccessTools.Field(typeof(Attack), "m_ammoItem");

        static bool Prefix(Attack __instance, ref ItemDrop.ItemData ammoItem, ref bool __result)
        {
            try
            {
                if (__instance == null) return true;
                var character = (s_characterField != null) ? s_characterField.GetValue(__instance) as Humanoid : null;
                if (character == null || character != Player.m_localPlayer) return true;
                var weapon = (s_weaponField != null) ? s_weaponField.GetValue(__instance) as ItemDrop.ItemData : null;

                ItemDrop.ItemData arrow;
                if (FoodQuickbarRuntime.ConsumeSelectedAmmo(weapon, out arrow) && arrow != null)
                {
                    ammoItem = arrow;
                    if (s_ammoItemField != null) s_ammoItemField.SetValue(__instance, arrow);
                    __result = true;
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[ArrowQuickbar] UseAmmo patch failed: " + e.Message);
                return true;
            }
        }
    }

    // 箭矢 tooltip 尾注：Alt+左键放入箭矢快捷栏
    [HarmonyPatch(typeof(ItemDrop.ItemData), "GetTooltip", new Type[] { typeof(int) })]
    public static class PatchArrowQuickbarTooltip
    {
        static void Postfix(ItemDrop.ItemData __instance, ref string __result)
        {
            try
            {
                if (__instance == null || __instance.m_shared == null) return;
                if (!FoodQuickbarRuntime.IsArrowItem(__instance)) return;
                __result = (__result == null ? "" : __result) + "\n<color=#8C939B>" + L.T("quickbar_arrow_putin_tip") + "</color>";
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[ArrowQuickbar] tooltip patch failed: " + e.Message);
            }
        }
    }
}
