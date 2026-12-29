using System;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 小机制片 A · 矿石负重减免宿主薄壳（`apply_buff:stat=ore_weight_pct` 的唯一消费点）。
    ///
    /// <para><b>为什么挂在 `Inventory.GetTotalWeight()`</b>：先把原版这条读路径读透（本机 assembly_valheim 实读）：
    /// `Inventory.GetTotalWeight()` 的 IL 只有三行 —— `ldarg.0 / ldfld m_totalWeight / ret`，即它**只回一个缓存字段**；
    /// 该字段的唯一写方是 `Inventory.UpdateTotalWeight()`（由 `Inventory.Changed()` 调），而**读这个缓存的仓库里只有
    /// GetTotalWeight 一处**。下游三条玩法面读的都是它：</para>
    /// <list type="bullet">
    ///   <item>`Player.IsEncumbered()`（IL：`m_inventory.GetTotalWeight() &gt; GetMaxCarryWeight()`）—— 超重判定 / 移动惩罚；</item>
    ///   <item>`Player.AutoPickup`（捡东西前先看会不会超重）；</item>
    ///   <item>`InventoryGui.UpdateInventoryWeight` / `RadialInventoryInfo`（重量 UI）。</item>
    /// </list>
    /// <para>所以只在这一处 postfix 里扣掉「矿石那部分按百分比少算的重量」，三条下游同时生效；反过来说，
    /// 若改去挂 `MonoBehaviour.Update` 自己算一份重量，就会与超重判定漂移（UI 显示轻、人却走不动）。</para>
    ///
    /// <para><b>为什么不挂 `ItemData.GetWeight`</b>：`GetWeight` 只在 `UpdateTotalWeight` 里被调用一次，
    /// 其结果被写进 `m_totalWeight` 缓存 ⇒ buff 到期（或中途挂上）时缓存不会自己重算，
    /// 会出现「buff 没了但还轻着」/「buff 挂上了但还重着」的僵态（除了强行 `Changed()` 没人会去刷新）。
    /// 挂读出口则每次读都是实时值。</para>
    ///
    /// <para><b>范围</b>：只作用于**本机玩家的背包**（`Player.m_localPlayer.GetInventory()`）——别人的背包、
    /// 箱子、推车（`Vagon.UpdateMass`）一律原样，避免「客机凭空改容器重量」这类跨端分叉。
    /// 算术与矿石白名单单源在 Core `OreWeightRules`，本类零判据。</para>
    /// </summary>
    [HarmonyPatch(typeof(Inventory), "GetTotalWeight")]
    public static class PatchOreWeightTotal
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Inventory __instance, ref float __result)
        {
            try
            {
                if (__instance == null || __result <= 0f) return;
                Player p = Player.m_localPlayer;
                if (p == null) return;
                if (!ReferenceEquals(p.GetInventory(), __instance)) return;
                var soul = SoulState.Local;
                if (soul == null) return;
                float pct = OreWeightRules.EffectivePct(DdBuffs.Get(soul, StatusStat.OreWeightPct));
                if (pct <= 0f) return;                       // 中性：无减免时一次遍历都不做
                float oreWeight = SumOreWeight(__instance);
                if (oreWeight <= 0f) return;
                __result = OreWeightRules.ComputeReducedTotal(__result, oreWeight, pct);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[OreWeight] GetTotalWeight patch failed: " + e.Message);
            }
        }

        /// <summary>背包里矿石类物品的堆叠重量合计（prefab 名走 `Utils.GetPrefabName`，与 W15 矿脉钩子同口径）。</summary>
        private static float SumOreWeight(Inventory inv)
        {
            float total = 0f;
            var items = inv.GetAllItems();
            if (items == null) return 0f;
            for (int i = 0; i < items.Count; i++)
            {
                ItemDrop.ItemData it = items[i];
                if (it == null || it.m_shared == null || it.m_dropPrefab == null) continue;
                if (!OreWeightRules.IsOreItem(Utils.GetPrefabName(it.m_dropPrefab))) continue;
                total += it.GetWeight(it.m_stack);
            }
            return total;
        }
    }
}
