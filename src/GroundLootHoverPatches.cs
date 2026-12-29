using System;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // 工单 07：地面 DdSoulRing / DdSoulBone 状态感知悬停渲染。
    // ItemDrop.GetHoverText / GetHoverName 均为 sealed override，无法子类重写 → 只能 Harmony Postfix 整段替换。
    // 独立补丁文件：不侵入 SoulRing.cs（吸收/震荡主文件）与 DouluoDalu.cs；
    // DouluoDalu.Awake() 会扫描程序集内所有带 [HarmonyPatch] 的类型自动挂接，无需手工注册。
    [HarmonyPatch(typeof(ItemDrop), nameof(ItemDrop.GetHoverText))]
    public static class PatchGroundLootHoverText
    {
        static void Postfix(ItemDrop __instance, ref string __result)
        {
            try
            {
                if (__instance == null || __instance.m_itemData == null) return;
                bool isRing = SoulRing.IsGroundRawRing(__instance);
                bool isBone = SoulBone.IsBoneItem(__instance.m_itemData);
                if (!isRing && !isBone) return;   // 非本 Mod 地面魂环/魂骨：不改动原版悬停

                var player = Player.m_localPlayer;
                if (player == null) return;

                var input = new GroundLootHoverInput
                {
                    State = SoulRing.ReadLootState(__instance),
                    LocalPeerId = CoopSyncManager.PeerIdOf(player),
                    Now = SoulRing.NetNow(),
                    AbsorbKeyLabel = ShortcutInput.Label(DouluoPlugin.CfgAbsorbKey),
                    AbandonKeyLabel = ShortcutInput.Label(DouluoPlugin.CfgAbandonLootKey),
                    InteractKeyLabel = ResolveUseKey(),
                };

                var soul = SoulState.Ensure(player);
                if (soul != null)
                {
                    input.NextRingCap = soul.AbsorbCapWithBonus;
                    input.RingsAbsorbed = soul.RingsAbsorbed;
                    // P2-27 等级门槛展示：与 SoulState.LevelCap / 宿主四道吸收闸同源（cfg [成长]魂力等级上限）
                    input.Level = soul.Level;
                    input.MaxLevel = SoulState.ConfiguredMaxLevel;
                }

                if (isRing)
                {
                    RingItemSaveData ringData;
                    if (SoulSaveCodec.TryReadRingItemData(__instance.m_itemData.m_customData, out ringData))
                    {
                        input.Year = ringData.Year;
                        input.RingAffixCsv = ringData.AffixCsv ?? "";
                    }
                }
                else
                {
                    input.IsBone = true;
                    input.Year = SoulBone.ItemYear(__instance.m_itemData);
                    input.BoneSlot = SoulBone.ItemSlot(__instance.m_itemData) ?? "";
                    input.BoneSpecialIds = SoulBone.ItemAffix(__instance.m_itemData) ?? "";
                    if (soul != null && input.BoneSlot.Length > 0)
                    {
                        var equipped = SoulBoneRules.Get(SoulBone.Parse(soul.Bones), input.BoneSlot);
                        if (equipped != null) input.EquippedSameSlotYear = equipped.Year;
                    }
                }

                // 背包容器持有量（与 SoulRing.EvaluatePackageRequest 同口径：prefab 名或物品名匹配）
                var inv = player.GetInventory();
                if (inv != null)
                {
                    var items = inv.GetAllItems();
                    for (int i = 0; i < items.Count; i++)
                    {
                        var it = items[i];
                        if (it == null) continue;
                        string pName = it.m_dropPrefab != null ? it.m_dropPrefab.name : "";
                        string sName = it.m_shared != null ? it.m_shared.m_name : "";
                        if (pName == JotunnItems.StorageName || sName == "储环器") input.HasStorageDevice = true;
                        else if (pName == JotunnItems.BottleName || sName == "聚环瓶") input.BottleCount += Mathf.Max(1, it.m_stack);
                    }
                }

                string text = GroundLootHoverFormatter.FormatHover(input);
                if (!string.IsNullOrEmpty(text)) __result = text;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[GroundHover] GetHoverText postfix failed: " + e.Message);
            }
        }

        // 原版交互键 $KEY_Use：经 Localization 解析（跟随玩家键位/语言），失败或未注册时回落 E
        private static string ResolveUseKey()
        {
            try
            {
                var loc = Localization.instance;
                if (loc != null)
                {
                    string key = loc.Localize("$KEY_Use");
                    if (!string.IsNullOrEmpty(key) && key != "$KEY_Use") return key;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[GroundHover] resolve $KEY_Use failed: " + e.Message);
            }
            return "E";
        }
    }
}
