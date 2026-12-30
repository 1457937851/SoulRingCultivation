using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // 背包里【双击 / Shift(Alt)+左键】魂骨 = 快捷融合（Bug #2：单击不再误融合）
    // 规则：单击完全放行（原版整理 / 存箱 / 丢弃 / 拖拽）；Ctrl 不参与融合，保留原版 Ctrl+左键快捷存箱；
    //       箱子等外部容器网格一律放行；正在拖拽其他物品时不劫持为快捷融合。
    [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
    public static class PatchBoneQuickFuse
    {
        private static readonly BoneDoubleClickTracker s_clicks = new BoneDoubleClickTracker();
        private static readonly FieldInfo s_dragItemField = AccessTools.Field(typeof(InventoryGui), "m_dragItem");
        private static readonly FieldInfo s_dragGoField = AccessTools.Field(typeof(InventoryGui), "m_dragGo");
        private static readonly MethodInfo s_setupDragItemMethod = AccessTools.Method(
            typeof(InventoryGui), "SetupDragItem", new Type[] { typeof(ItemDrop.ItemData), typeof(Inventory), typeof(int) });

        static bool Prefix(InventoryGui __instance, InventoryGrid grid, ItemDrop.ItemData item, Vector2i pos, InventoryGrid.Modifier mod)
        {
            try
            {
                bool isBone = item != null && SoulBone.IsBoneItem(item);
                var p = Player.m_localPlayer;
                var inv = p != null ? p.GetInventory() : null;
                // 只有玩家自己的背包格子允许快捷融合；外部容器网格放行存箱 / 拿取
                bool insidePlayerInventory = grid != null && inv != null && ReferenceEquals(grid.GetInventory(), inv);

                var dragItem = (__instance != null && s_dragItemField != null)
                    ? s_dragItemField.GetValue(__instance) as ItemDrop.ItemData
                    : null;
                var dragGo = (__instance != null && s_dragGoField != null)
                    ? s_dragGoField.GetValue(__instance) as GameObject
                    : null;
                bool hasDraggedItem = dragItem != null || dragGo != null;
                bool draggingSameItem = dragItem != null && ReferenceEquals(dragItem, item);

                bool modifier = isBone && insidePlayerInventory && !hasDraggedItem && BoneQuickFuseRules.IsFuseModifier(
                    Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
                    Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt));

                bool doubleClick = false;
                if (isBone && insidePlayerInventory && !modifier)
                {
                    string key = BoneQuickFuseRules.ItemKey(
                        SoulBone.ItemSlot(item), SoulBone.ItemYear(item), SoulBone.ItemAffix(item), pos.x, pos.y);
                    if (!hasDraggedItem)
                    {
                        doubleClick = s_clicks.Register(key, Time.unscaledTime);
                    }
                    else if (draggingSameItem)
                    {
                        doubleClick = s_clicks.ConfirmDoubleClick(key, Time.unscaledTime);
                    }
                    else
                    {
                        s_clicks.Reset();
                    }
                }
                else
                {
                    s_clicks.Reset();
                }

                if (BoneQuickFuseRules.Decide(isBone, insidePlayerInventory, hasDraggedItem, draggingSameItem, modifier, doubleClick) == BoneFuseDecision.PassThrough)
                    return true;

                if (p == null || p.IsDead()) return true;
                // 首击放行可能已触发原版 SetupDragItem，双击拦截前必须清除光标上的拖影物品
                if (__instance != null && s_setupDragItemMethod != null)
                {
                    s_setupDragItemMethod.Invoke(__instance, new object[] { null, null, 0 });
                }
                var soul = SoulState.Ensure(p);
                string msg;
                SkillSystem.AbsorbBone(soul, item, out msg);
                if (!string.IsNullOrEmpty(msg)) DouluoPlugin.ShowMsg(msg);
                // 快捷融合已生效：触发宿主下一帧重刷魂骨页签与金色 ↑ 角标（工单 05）
                if (CraftingTabHost.Instance != null) CraftingTabHost.Instance.MarkDirty();
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("quick fuse failed: " + e.Message);
                return true;
            }
        }
    }

    // 魂骨物品的悬浮 tooltip：补上特殊增益 / 来源 / 说明
    [HarmonyPatch(typeof(ItemDrop.ItemData), "GetTooltip", new Type[] { typeof(int) })]
    public static class PatchBoneItemTooltip
    {
        static void Postfix(ItemDrop.ItemData __instance, ref string __result)
        {
            try
            {
                if (__instance == null) return;

                // 工单 07：三容器 / 封存魂环的用途、词缀明细与下一环上限预警（纯格式化规则在 GroundLootHoverFormatter）
                Player tipPlayer = Player.m_localPlayer;
                SoulState tipSoul = null;
                float tipCap = 0f;
                int tipRings = 0;
                string tipAbsorbLabel = ShortcutInput.Label(DouluoPlugin.CfgAbsorbKey);
                if (tipPlayer != null)
                {
                    try
                    {
                        tipSoul = SoulState.Ensure(tipPlayer);
                        if (tipSoul != null)
                        {
                            tipCap = tipSoul.AbsorbCapWithBonus;
                            tipRings = tipSoul.RingsAbsorbed;
                        }
                    }
                    catch (Exception se)
                    {
                        DouluoPlugin.Log.LogWarning("[BoneTooltip] soul context failed: " + se.Message);
                    }
                }
                string tipPrefab = __instance.m_dropPrefab != null ? __instance.m_dropPrefab.name : "";
                string tipShared = (__instance.m_shared != null && __instance.m_shared.m_name != null) ? __instance.m_shared.m_name : "";
                if (tipPrefab == JotunnItems.BottleName || tipShared == "聚环瓶")
                {
                    __result = (__result ?? "") + GroundLootHoverFormatter.FormatBottleTooltip(
                        Mathf.Max(1, __instance.m_stack), tipRings, tipCap);
                    return;
                }
                if (tipPrefab == JotunnItems.StorageName || tipShared == "储环器")
                {
                    __result = (__result ?? "") + GroundLootHoverFormatter.FormatStorageTooltip(tipRings, tipCap);
                    return;
                }

                if (SoulRing.IsRing(__instance))
                {
                    RingItemSaveData rData;
                    if (SoulSaveCodec.TryReadRingItemData(__instance.m_customData, out rData) && rData.Year > 0)
                    {
                        // 工单 10 切片 C：移除与物品标题重复的裸「年份：」行（标题已含年份），词缀与容器说明保留
                        string affix = Affix.Display(rData.AffixCsv);
                        string extraR = "";
                        if (affix.Length > 0) extraR += "\n<color=#9BE7FF>词缀：" + affix + "</color>";
                        extraR += SoulRing.IsSealedRing(__instance)
                            ? GroundLootHoverFormatter.FormatSealedRingTooltip(rData.Year, rData.AffixCsv, tipCap, tipRings, tipAbsorbLabel)
                            : "\n<color=#8C939B>地面魂环：按吸收键原地吸收或按 E 容器封装</color>";
                        __result = (__result ?? "") + extraR;
                    }
                    return;
                }
                if (!SoulBone.IsBoneItem(__instance)) return;
                string sp = SoulBone.ItemSpecialText(__instance);
                string itemSource = SoulBone.ItemSource(__instance);
                // 2026-12-30 第二批：来源 token（$enemy_xxx）→ 本地化名，拿不到才回落去掉 $ 的 token
                string srcLine = BoneItemText.SourceLine(BonePassiveRuntime.ResolveSourceDisplayName(itemSource));
                string extra = "";
                if (sp.Length > 0) extra += "\n<color=#C9B98A>" + L.F("bone_tip_special", sp) + "</color>";
                if (srcLine.Length > 0) extra += "\n<color=#8C939B>" + srcLine + "</color>";
                // 2026-12-30 第二批：自带被动行 + 同源三态行（样图 .scratch/mp-bone-passive-ui/mockup-boneui-3-tooltip.png）
                string passiveKey = SoulBone.ItemPassive(__instance);
                if (tipSoul != null && (passiveKey.Length > 0 || itemSource.Length > 0))
                {
                    var boneCtx = PassiveRuntime.BuildContext(tipPlayer, tipSoul, Time.time < tipSoul.TrueBodyUntil);
                    if (passiveKey.Length > 0)
                    {
                        PassiveSkillRowV2 prow;
                        string pLine = PassiveRuntime.TryGetRow(passiveKey, out prow)
                            ? BonePassiveText.SelfPassiveTooltip(prow, SoulBone.ItemYear(__instance), boneCtx)
                            : L.F("bone_tip_passive", passiveKey);
                        if (pLine.Length > 0) extra += "\n<color=#C9B98A>" + pLine + "</color>";
                    }
                    if (itemSource.Length > 0)
                    {
                        // 只数已装备的同源块（悬停的背包物品本身不算）
                        int sameCount = BonePassiveRules.CountSource(SoulBone.Parse(tipSoul.Bones), itemSource);
                        if (sameCount > 0)
                        {
                            var sameGroups = BonePassiveRuntime.EvaluateEquippedSameSource(tipSoul);
                            BoneSynergyTooltipKind synKind;
                            string synLine = BonePassiveText.TooltipSynergy(itemSource, sameCount, sameGroups, boneCtx, out synKind);
                            if (synLine.Length > 0)
                            {
                                string synColor = synKind == BoneSynergyTooltipKind.Enhanced ? "#F0D080"
                                    : (synKind == BoneSynergyTooltipKind.Active ? "#7ED88C" : "#C8C0B0");
                                extra += "\n<color=" + synColor + ">" + synLine + "</color>";
                            }
                        }
                    }
                }
                extra += "\n<color=#8C939B>" + L.T("bone_tip_click") + "</color>";
                __result = (__result == null ? "" : __result) + extra;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[BoneTooltip] tooltip append failed: " + e.Message);
            }
        }
    }
}
