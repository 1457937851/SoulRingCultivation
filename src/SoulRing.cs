using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // 魂环掉落、世界唯一归属状态机（30s 保护 + 一键放弃 + 吸收占用互斥 + 120s 占用暂停消散）、容器封装与吸收
    public static class SoulRing
    {
        public const string YearKey = "dd_year";
        public const string AffixKey = "dd_affix";
        public const string SealedKey = "dd_sealed";

        public const string ZdoLootOwnerId = "dd_loot_owner_id";
        public const string ZdoLootOwnerName = "dd_loot_owner_name";
        public const string ZdoLootSpawnTime = "dd_loot_spawn_t";
        public const string ZdoLootAbandoned = "dd_loot_abandoned";
        public const string ZdoLootOccId = "dd_loot_occ_id";
        public const string ZdoLootOccName = "dd_loot_occ_name";
        public const string ZdoLootElapsed = "dd_loot_elapsed";
        public const string ZdoLootLastTick = "dd_loot_last_t";
        public const string ZdoLootConsumed = "dd_loot_consumed";

        public sealed class DdConsumedGroundLoot : MonoBehaviour { }

        public static bool IsGroundDropConsumed(ItemDrop drop)
        {
            if (drop == null || drop.gameObject == null) return true;
            if (drop.GetComponent<DdConsumedGroundLoot>() != null) return true;
            var nv = drop.GetComponent<ZNetView>();
            var zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
            return zdo != null && zdo.GetBool(ZdoLootConsumed, false);
        }

        public static void ConsumeAndDestroyGroundDrop(ItemDrop drop)
        {
            if (drop == null || drop.gameObject == null) return;
            var nv = drop.GetComponent<ZNetView>();
            if (nv != null && nv.IsValid())
            {
                if (!nv.IsOwner())
                {
                    bool authoritativeFallback = ZNet.instance == null
                        || ZNet.instance.IsServer()
                        || ZNet.instance.GetPeerConnections() == 0;
                    if (!authoritativeFallback)
                    {
                        DouluoPlugin.Log.LogWarning("[Coop] ConsumeAndDestroyGroundDrop blocked: non-owner client cannot claim/destroy ground ring.");
                        return;
                    }
                    nv.ClaimOwnership();
                }
                if (drop.GetComponent<DdConsumedGroundLoot>() == null)
                {
                    drop.gameObject.AddComponent<DdConsumedGroundLoot>();
                }
                var zdo = nv.GetZDO();
                if (zdo != null) zdo.Set(ZdoLootConsumed, true);
            }
            else if (drop.GetComponent<DdConsumedGroundLoot>() == null)
            {
                drop.gameObject.AddComponent<DdConsumedGroundLoot>();
            }
            if (ZNetScene.instance != null) ZNetScene.instance.Destroy(drop.gameObject);
            else UnityEngine.Object.Destroy(drop.gameObject);
        }

        public static float NetNow()
        {
            if (ZNet.instance != null) return (float)ZNet.instance.GetTimeSeconds();
            return Time.time;
        }

        public static bool IsRing(ItemDrop.ItemData item)
        {
            if (item == null || item.m_customData == null) return false;
            RingItemSaveData ringData;
            if (!SoulSaveCodec.TryReadRingItemData(item.m_customData, out ringData)) return false;
            if (item.m_shared != null && item.m_shared.m_name != null && item.m_shared.m_name.IndexOf("魂环", StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        public static bool IsSealedRing(ItemDrop.ItemData item)
        {
            if (item == null || item.m_customData == null) return false;
            string v;
            if (item.m_customData.TryGetValue(SealedKey, out v) && v == "1") return true;
            return item.m_dropPrefab != null && item.m_dropPrefab.name == JotunnItems.SealedRingName;
        }

        public static bool IsGroundRawRing(ItemDrop drop)
        {
            if (drop == null || drop.m_itemData == null) return false;
            return IsRing(drop.m_itemData) && !IsSealedRing(drop.m_itemData);
        }

        public static int RingYear(ItemDrop.ItemData item)
        {
            if (!IsRing(item)) return 0;
            RingItemSaveData ringData;
            return SoulSaveCodec.TryReadRingItemData(item.m_customData, out ringData) ? ringData.Year : 0;
        }

        // 世界唯一掉落物：统一掉落 1 枚真实 DdSoulRing（禁用悬浮假物体与裸手自动拾取）
        public static ItemDrop DropRing(int year, Vector3 pos, string affixCsv, long ownerPeerId = 0L, string ownerName = "")
        {
            return DropRingItem(year, pos, affixCsv, ownerPeerId, ownerName);
        }

        public static ItemDrop DropRingItem(int year, Vector3 pos, string affixCsv, long ownerPeerId = 0L, string ownerName = "")
        {
            try
            {
                if (ObjectDB.instance == null || year <= 0) return null;
                var prefab = JotunnItems.GetPrefab(DdItemKind.Ring);
                if (prefab == null)
                {
                    DouluoPlugin.Log.LogWarning("[Ring] ring prefab missing");
                    return null;
                }
                var dropTmpl = prefab.GetComponent<ItemDrop>();
                if (dropTmpl == null) return null;

                var data = dropTmpl.m_itemData.Clone();
                SoulSaveCodec.WriteRingItemData(data.m_customData, year, affixCsv);
                data.m_customData.Remove(SealedKey);
                data.m_dropPrefab = prefab;
                data.m_stack = 1;
                TryRebuildItemVisual(data); // 视觉定制单源（名字/图标），与载入路径同一函数

                var dropped = ItemDrop.DropItem(data, 1, pos, Quaternion.identity);
                if (dropped != null)
                {
                    dropped.m_autoPickup = false;
                    InitLootZdo(dropped, ownerPeerId, ownerName);
                    DouluoPlugin.Log.LogInfo("[Coop] Drop unique soul ring year=" + year + " owner=" + ownerPeerId + "(" + ownerName + ")");
                }
                return dropped;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Ring] DropRingItem failed: " + e.Message);
                return null;
            }
        }

        public static void InitLootZdo(ItemDrop drop, long ownerPeerId, string ownerName)
        {
            if (drop == null) return;
            var nv = drop.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
            var zdo = nv.GetZDO();
            if (zdo == null) return;
            float now = NetNow();
            zdo.Set(ZdoLootOwnerId, ownerPeerId);
            zdo.Set(ZdoLootOwnerName, ownerName ?? "");
            zdo.Set(ZdoLootSpawnTime, now);
            zdo.Set(ZdoLootAbandoned, false);
            zdo.Set(ZdoLootOccId, 0L);
            zdo.Set(ZdoLootOccName, "");
            zdo.Set(ZdoLootElapsed, 0f);
            zdo.Set(ZdoLootLastTick, now);
        }

        public static CoopLootStateMachine ReadLootState(ItemDrop drop)
        {
            float protect = DouluoPlugin.CfgLootProtectSeconds != null ? DouluoPlugin.CfgLootProtectSeconds.Value : 30f;
            float despawn = DouluoPlugin.CfgRingDespawnSeconds != null ? DouluoPlugin.CfgRingDespawnSeconds.Value : 120f;
            float now = NetNow();

            var nv = drop != null ? drop.GetComponent<ZNetView>() : null;
            var zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
            if (zdo == null)
            {
                return new CoopLootStateMachine(0L, "", now, protect, despawn);
            }

            long owner = zdo.GetLong(ZdoLootOwnerId, 0L);
            string ownerName = zdo.GetString(ZdoLootOwnerName, "");
            float spawnT = zdo.GetFloat(ZdoLootSpawnTime, now);
            bool abandoned = zdo.GetBool(ZdoLootAbandoned, false);
            long occId = zdo.GetLong(ZdoLootOccId, 0L);
            string occName = zdo.GetString(ZdoLootOccName, "");
            float elapsed = zdo.GetFloat(ZdoLootElapsed, 0f);
            float lastT = zdo.GetFloat(ZdoLootLastTick, spawnT);

            var sm = new CoopLootStateMachine(owner, ownerName, spawnT, protect, despawn);
            sm.SyncExternalState(owner, ownerName, spawnT, abandoned, occId, occName, elapsed, lastT);
            sm.Advance(now);
            return sm;
        }

        public static void WriteLootState(ItemDrop drop, CoopLootStateMachine sm)
        {
            if (drop == null || sm == null) return;
            var nv = drop.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid()) return;
            if (!nv.IsOwner()) nv.ClaimOwnership();
            var zdo = nv.GetZDO();
            if (zdo == null) return;

            zdo.Set(ZdoLootOwnerId, sm.OwnerPeerId);
            zdo.Set(ZdoLootOwnerName, sm.OwnerName ?? "");
            zdo.Set(ZdoLootSpawnTime, sm.SpawnTime);
            zdo.Set(ZdoLootAbandoned, sm.IsAbandoned);
            zdo.Set(ZdoLootOccId, sm.OccupiedByPeerId);
            zdo.Set(ZdoLootOccName, sm.OccupiedByName ?? "");
            zdo.Set(ZdoLootElapsed, sm.ElapsedGroundSeconds);
            zdo.Set(ZdoLootLastTick, NetNow());
        }

        public static ItemDrop FindNearestGroundRing(Vector3 pos, float maxRange)
        {
            ItemDrop best = null;
            float bestDist = maxRange;
            var all = UnityEngine.Object.FindObjectsByType<ItemDrop>(UnityEngine.FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                var d = all[i];
                if (d == null || IsGroundDropConsumed(d) || !IsGroundRawRing(d)) continue;
                float dist = Vector3.Distance(d.transform.position, pos);
                if (dist <= bestDist)
                {
                    bestDist = dist;
                    best = d;
                }
            }
            return best;
        }

        public static bool TryAbandonNearestLoot(Player player, float maxRange = 4.5f)
        {
            if (player == null) return false;
            long myPeer = CoopSyncManager.PeerIdOf(player);
            float now = NetNow();
            var all = UnityEngine.Object.FindObjectsByType<ItemDrop>(UnityEngine.FindObjectsSortMode.None);
            ItemDrop target = null;
            float bestDist = maxRange;

            for (int i = 0; i < all.Length; i++)
            {
                var d = all[i];
                if (d == null || IsGroundDropConsumed(d) || d.m_itemData == null) continue;
                if (!IsGroundRawRing(d) && !SoulBone.IsBoneItem(d.m_itemData)) continue;
                float dist = Vector3.Distance(d.transform.position, player.transform.position);
                if (dist > bestDist) continue;
                var sm = ReadLootState(d);
                if (!sm.IsAbandoned && sm.OwnerPeerId == myPeer && sm.ProtectionRemainingSeconds(now) > 0f)
                {
                    bestDist = dist;
                    target = d;
                }
            }

            if (target == null) return false;
            var state = ReadLootState(target);
            if (!state.TryAbandonOwnership(myPeer)) return false;
            WriteLootState(target, state);
            DouluoPlugin.Log.LogInfo("[Coop] Player " + myPeer + " abandoned loot ownership.");
            DouluoPlugin.ShowMsg("已放弃掉落物归属，队友现在可交互");
            return true;
        }

        private static bool EvaluatePackageRequest(
            Player player,
            ItemDrop groundDrop,
            out long actorPeer,
            out RingPackageDecision decision,
            out RingItemSaveData ringData,
            out ItemDrop.ItemData firstBottle)
        {
            actorPeer = 0L;
            decision = default(RingPackageDecision);
            ringData = default(RingItemSaveData);
            firstBottle = null;

            if (player == null || groundDrop == null || !IsGroundRawRing(groundDrop)) return false;
            if (IsGroundDropConsumed(groundDrop))
            {
                Msg("该魂环已被收取或吸收");
                return false;
            }

            actorPeer = CoopSyncManager.PeerIdOf(player);
            float now = NetNow();
            var sm = ReadLootState(groundDrop);
            if (sm.OccupiedByPeerId != 0L)
            {
                Msg("该魂环正在吸收占用中，无法封装");
                return false;
            }
            string blockReason;
            bool canInteract = sm.CanInteract(actorPeer, now, out blockReason);

            var inv = player.GetInventory();
            if (inv == null) return false;
            var items = inv.GetAllItems();
            bool hasStorage = false;
            int bottleCount = 0;

            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it == null) continue;
                string pName = it.m_dropPrefab != null ? it.m_dropPrefab.name : "";
                string sName = it.m_shared != null ? it.m_shared.m_name : "";
                if (pName == JotunnItems.StorageName || sName == "储环器") hasStorage = true;
                else if (pName == JotunnItems.BottleName || sName == "聚环瓶")
                {
                    bottleCount += Mathf.Max(1, it.m_stack);
                    if (firstBottle == null) firstBottle = it;
                }
            }

            bool hasSlot = inv.HaveEmptySlot();
            decision = RingContainerRules.EvaluatePackage(hasStorage, bottleCount, hasSlot, canInteract, blockReason);
            if (!decision.Allowed)
            {
                Msg(decision.MessageZh);
                return false;
            }

            if (!SoulSaveCodec.TryReadRingItemData(groundDrop.m_itemData.m_customData, out ringData))
            {
                Msg("魂环数据无效，无法封装");
                return false;
            }
            if (ringData.IsFutureSchema)
            {
                Msg("魂环物品扩展数据版本过高（v" + ringData.ItemSchemaVersion + "），请先升级 Mod");
                return false;
            }
            // B6 返工（spec §5.2 盲点 / P2-a）：封装入口出生证门——读「地面掉落环」的出生证（不是瓶的），
            // 本处是本地 + 远端封装（CanStartRemotePackage）的共用单源，位在 TryPackageGroundRing 的
            // WriteRingItemData 重盖之前 ⇒ 堵「外来环丢地→封装重盖本世界 stamp→吸瓶 Match」洗白链。
            if (!WorldStampHost.AllowUse(groundDrop.m_itemData.m_customData, "ring", groundDrop.m_itemData.m_shared != null && !string.IsNullOrEmpty(groundDrop.m_itemData.m_shared.m_name) ? groundDrop.m_itemData.m_shared.m_name : "魂环"))
                return false;
            if (ringData.Year <= 0)
            {
                Msg("魂环数据无效，无法封装");
                return false;
            }
            return true;
        }

        public static bool CanStartRemotePackage(Player player, ItemDrop groundDrop)
        {
            long actorPeer;
            RingPackageDecision decision;
            RingItemSaveData ringData;
            ItemDrop.ItemData firstBottle;
            return EvaluatePackageRequest(player, groundDrop, out actorPeer, out decision, out ringData, out firstBottle);
        }

        public static bool TryPackageGroundRing(Player player, ItemDrop groundDrop)
        {
            long actorPeer;
            RingPackageDecision decision;
            RingItemSaveData ringData;
            ItemDrop.ItemData firstBottle;
            if (!EvaluatePackageRequest(player, groundDrop, out actorPeer, out decision, out ringData, out firstBottle))
                return false;

            var inv = player.GetInventory();
            if (inv == null) return false;

            var sealedPrefab = JotunnItems.GetPrefab(DdItemKind.SealedRing);
            if (sealedPrefab == null) return false;
            var sealedDrop = sealedPrefab.GetComponent<ItemDrop>();
            if (sealedDrop == null) return false;

            var sealedItem = sealedDrop.m_itemData.Clone();
            SoulSaveCodec.WriteRingItemData(sealedItem.m_customData, ringData.Year, ringData.AffixCsv);
            sealedItem.m_customData[SealedKey] = "1";
            sealedItem.m_dropPrefab = sealedPrefab;
            sealedItem.m_stack = 1;
            TryRebuildItemVisual(sealedItem); // 视觉定制单源（封存样式按 IsSealedRing 分支），与载入路径同一函数

            if (IsGroundDropConsumed(groundDrop))
            {
                Msg("该魂环已被收取或吸收");
                return false;
            }

            var nv = groundDrop.GetComponent<ZNetView>();
            bool isRemoteClient = ZNet.instance != null
                && !ZNet.instance.IsServer()
                && ZNet.instance.GetPeerConnections() > 0;
            if (isRemoteClient && nv != null && nv.IsValid() && !nv.IsOwner())
            {
                Msg("归属校验未通过或已被他人拾取，请重试");
                return false;
            }

            if (!inv.AddItem(sealedItem))
            {
                Msg("背包已满，封装取消（未消耗容器）");
                return false;
            }

            if (decision.Action == RingPackageAction.UseBottle && firstBottle != null)
            {
                inv.RemoveItem(firstBottle, 1);
                Msg("已使用【聚环瓶】封存 " + ringData.Year + " 年魂环");
            }
            else
            {
                Msg("已使用【储环器】封存 " + ringData.Year + " 年魂环");
            }

            DouluoPlugin.Log.LogInfo("[Coop] Packaged ground ring year=" + ringData.Year + " via " + decision.Action + " by peer=" + actorPeer);
            ConsumeAndDestroyGroundDrop(groundDrop);
            return true;
        }

        public static GameObject BuildHalo(Transform parent, int year)
        {
            Color color = MonsterYear.TierColor(year);
            var halo = new GameObject("dd_ring_halo");
            halo.transform.SetParent(parent, false);
            halo.transform.localPosition = new Vector3(0f, 0.08f, 0f);

            var main = ProcAssets.CreateRingVisual(halo.transform, 0.62f, 0.045f, color);
            main.name = "main";
            main.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);

            var tilt = ProcAssets.CreateRingVisual(halo.transform, 0.48f, 0.035f, color * 0.9f);
            tilt.name = "tilt";
            tilt.transform.localRotation = Quaternion.Euler(12f, 0f, 14f);
            tilt.transform.localPosition = new Vector3(0f, 0.06f, 0f);

            var inner = ProcAssets.CreateRingVisual(halo.transform, 0.32f, 0.028f, color);
            inner.name = "inner";
            inner.transform.localRotation = Quaternion.Euler(-5f, 0f, 6f);
            inner.transform.localPosition = new Vector3(0f, 0.12f, 0f);

            var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            UnityEngine.Object.Destroy(disc.GetComponent<Collider>());
            disc.name = "disc";
            disc.transform.SetParent(halo.transform, false);
            disc.transform.localScale = new Vector3(1.2f, 0.004f, 1.2f);
            disc.transform.localPosition = Vector3.zero;
            var dmat = ProcAssets.GetGlowMaterial(color * 0.85f);
            if (dmat != null) { var dr = disc.GetComponent<Renderer>(); if (dr != null) dr.material = dmat; }
            ProcAssets.MakeTransparent(disc, 0.07f);

            var spin = halo.AddComponent<DdRingHalo>();
            spin.Main = main.transform;
            spin.Tilt = tilt.transform;
            spin.Inner = inner.transform;
            spin.BaseY = 0.08f;
            return halo;
        }

        /// <summary>
        /// 魂环物品视觉重建单源（「跨重登琥珀化」修复，D-1 丢档波延伸缺陷）：
        /// 读 customData 的 dd_year 重建 m_name / m_icons 到年份定制态。
        /// 生成点（DdRing / DropRingItem / TryPackageGroundRing）与载入点（Inventory.Load postfix /
        /// ItemDrop.Load postfix / 读档暂存重放落位）共用本函数，禁另写一份名字/图标拼装。
        /// 幂等：当前名字已等于目标名则整套跳过（名字与图标同批产出，名字匹配 = 已重建）；
        /// 旧档无 dd_year / 未来 schema / year&lt;=0 一律不改动原样返回（不报错、不重建）。
        /// 图标失败（极端：程序化回退也抛）只丢弃图标分支，名字重建照常保留（与 DdRing 既有容错口径一致）。
        /// </summary>
        public static bool TryRebuildItemVisual(ItemDrop.ItemData item)
        {
            if (item == null || item.m_customData == null || item.m_shared == null) return false;
            RingItemSaveData ringData;
            if (!SoulSaveCodec.TryReadRingItemData(item.m_customData, out ringData)) return false;
            if (ringData.IsFutureSchema || ringData.Year <= 0) return false;
            bool isSealedRing = IsSealedRing(item);
            if (!RingVisualRules.NeedsNameRebuild(item.m_shared.m_name, ringData.Year, isSealedRing)) return false;

            ItemDrop.ItemData.SharedData sd;
            try
            {
                sd = SkillSystem.CloneByFields(item.m_shared);
                sd.m_name = RingVisualRules.DisplayName(ringData.Year, isSealedRing);
                sd.m_teleportable = true;
                sd.m_maxStackSize = 1;
                item.m_shared = sd;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Ring] visual rebuild clone failed: " + e.Message);
                return false;
            }

            try
            {
                Color tier = MonsterYear.TierColor(ringData.Year);
                sd.m_icons = new Sprite[] { isSealedRing
                    ? ProcAssets.ResolveTinted("ring", tier, () => ProcAssets.CreateSealedRingIcon(tier))
                    : ProcAssets.ResolveTinted("ring", tier, () => ProcAssets.CreateIcon(false, tier)) };
            }
            catch (Exception ie)
            {
                DouluoPlugin.Log.LogWarning("[Ring] visual rebuild icon failed: " + ie.Message);
            }
            return true;
        }

        /// <summary>遍历背包/容器全部条目重建魂环视觉（Inventory.Load postfix 调用），返回重建件数。</summary>
        public static int RebuildInventoryVisuals(Inventory inv)
        {
            if (inv == null) return 0;
            int rebuilt = 0;
            try
            {
                var items = inv.GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] != null && IsRing(items[i]) && TryRebuildItemVisual(items[i])) rebuilt++;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Ring] inventory visual rebuild failed: " + e.Message);
            }
            return rebuilt;
        }

        public static string DisplayName(ItemDrop.ItemData item)
        {
            int y = RingYear(item);
            return RingVisualRules.DisplayName(y, IsSealedRing(item));
        }

        public static ItemDrop.ItemData FindRing(Player p)
        {
            try
            {
                var inv = p.GetInventory();
                var items = inv.GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    if (IsRing(items[i])) return items[i];
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Ring] FindRing failed: " + e.Message); }
            return null;
        }

        public static bool Absorb(Player p, SoulState soul, ItemDrop.ItemData ring)
        {
            if (p == null || soul == null || ring == null) return false;
            if (soul.IsReadOnly)
            {
                Msg("只读保护模式：当前存档版本过高，无法吸收魂环，请先升级 Mod");
                return false;
            }
            RingItemSaveData ringData;
            if (!IsRing(ring) || !SoulSaveCodec.TryReadRingItemData(ring.m_customData, out ringData)) return false;
            if (ringData.IsFutureSchema)
            {
                Msg("魂环物品扩展数据版本过高（v" + ringData.ItemSchemaVersion + "），请先升级 Mod");
                return false;
            }
            // B6（spec §5.3/§5.4）：物品世界出生证三值判定——Mismatch/Unstamped 一律硬拒（P2-a）。
            // 位置红线：必须在任何消费动作（RemoveItem / StartShock）之前拦下，否则先扣物再拒＝吞环。
            if (!WorldStampHost.AllowUse(ring.m_customData, "ring", ring.m_shared != null && !string.IsNullOrEmpty(ring.m_shared.m_name) ? ring.m_shared.m_name : "魂环"))
                return false;
            int year = ringData.Year;
            if (year <= 0) return false;
            if (soul.RingsAbsorbed >= SkillSlotRules.MaxSlots)
            {
                Msg("魂环槽已满（" + SkillSlotRules.MaxSlots + "/" + SkillSlotRules.MaxSlots + "）");
                return false;
            }
            // P2-27 等级门槛（背包路径）：第 N 环需先练到当前等级上限 10N（受 [成长]魂力等级上限 封顶）。
            // 位置红线：必须在任何消费动作（RemoveItem / AbsorbYear / StartShock）之前拦下，否则先扣物再拒 = 吞环。
            if (!SoulProgression.CanAbsorbRingAtLevel(soul.Level, soul.RingsAbsorbed, SoulState.ConfiguredMaxLevel))
            {
                MsgRingLevelLocked(soul);
                return false;
            }
            if (IsShocking)
            {
                Msg("灵魂震荡尚未平息，无法再次吸收魂环");
                return false;
            }

            float cap = soul.AbsorbCapWithBonus;
            string affixCsv = ringData.AffixCsv ?? "";
            if (SoulShockRules.RequiresShock(year, cap))
            {
                // 越级强吸：不扣血、不消耗物品，先进入 4 轮灵魂震荡；扛过 4 轮后由 TickShock 结算吸收
                if (!IsRingInInventory(p, ring))
                {
                    Msg("魂环已不在背包中");
                    return false;
                }
                return StartShock(p, soul, year, cap, affixCsv, SoulShockSource.Inventory, ring, null, 0L);
            }

            try
            {
                if (!IsRingInInventory(p, ring)) { Msg("魂环已不在背包中"); return false; }

                var inv = p.GetInventory();
                // 成败判据只能是原版 RemoveItem 的返回值（B2 吞环修复）：
                // 原版 Inventory.RemoveItem(ItemData, int) 在 amount == m_stack（魂环恒为 1 枚/格）时转调
                // RemoveItem(ItemData)，后者只做 m_inventory.Remove(item) + Changed()，**不把 m_stack 归零**，
                // 然后 return true。因此旧写法「移除前后比 m_stack 有没有变小」在成功路径上恒判失败：
                // 环已离包却仍 return false（端内 2/2 复现「移除魂环失败，请重试」+ 环离包 + rings 不增长）。
                // 唯一的失败通道是 item 不在背包（RemoveItem 返回 false 且不改动任何状态），此时环必然仍在包内。
                if (!inv.RemoveItem(ring, 1)) { Msg("移除魂环失败，请重试"); return false; }
                return AbsorbYear(p, soul, year, affixCsv);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("absorb failed: " + e.Message);
                return false;
            }
        }

        public static bool AbsorbGroundDrop(Player p, SoulState soul, ItemDrop drop)
        {
            // 统一兜底：本路径历史上缺 try/catch，震荡改造后掉落物可能被他人收取/销毁，异常必须落日志而非静默吞掉
            try
            {
                return AbsorbGroundDropInner(p, soul, drop);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Ring] ground absorb failed: " + e.Message);
                return false;
            }
        }

        private static bool AbsorbGroundDropInner(Player p, SoulState soul, ItemDrop drop)
        {
            if (p == null || soul == null || drop == null || !IsGroundRawRing(drop)) return false;
            if (IsGroundDropConsumed(drop))
            {
                Msg("该魂环已被收取或吸收");
                return false;
            }
            if (soul.IsReadOnly)
            {
                Msg("只读保护模式：当前存档版本过高，无法吸收魂环，请先升级 Mod");
                return false;
            }
            RingItemSaveData ringData;
            if (!SoulSaveCodec.TryReadRingItemData(drop.m_itemData.m_customData, out ringData)) return false;
            if (ringData.IsFutureSchema)
            {
                Msg("魂环物品扩展数据版本过高（v" + ringData.ItemSchemaVersion + "），请先升级 Mod");
                return false;
            }
            // B6（spec §5.3/§5.4）：地面掉落同口径硬拒（P2-a）；位在占用锁（TryBeginOccupy）/销毁之前。
            if (!WorldStampHost.AllowUse(drop.m_itemData.m_customData, "ring", drop.m_itemData.m_shared != null && !string.IsNullOrEmpty(drop.m_itemData.m_shared.m_name) ? drop.m_itemData.m_shared.m_name : "魂环"))
                return false;
            int year = ringData.Year;
            if (year <= 0) return false;
            if (soul.RingsAbsorbed >= SkillSlotRules.MaxSlots)
            {
                Msg("魂环槽已满（" + SkillSlotRules.MaxSlots + "/" + SkillSlotRules.MaxSlots + "）");
                return false;
            }
            // P2-27 等级门槛（地面路径）：与背包路径同一判据，位在占用锁/震荡/销毁之前——
            // 等级不足时连占用锁都不去抢，地面魂环原地不动（不会白扛 4 轮震荡，也不会被误销毁）。
            if (!SoulProgression.CanAbsorbRingAtLevel(soul.Level, soul.RingsAbsorbed, SoulState.ConfiguredMaxLevel))
            {
                MsgRingLevelLocked(soul);
                return false;
            }
            if (IsShocking)
            {
                Msg("灵魂震荡尚未平息，无法再次吸收魂环");
                return false;
            }

            long myPeer = CoopSyncManager.PeerIdOf(p);
            var sm = ReadLootState(drop);
            string blockReason;
            if (!sm.CanInteract(myPeer, NetNow(), out blockReason))
            {
                Msg(blockReason);
                return false;
            }

            // 统一占用锁契约（工单 03）：命令路径 dd_absorbring ground 与本地 H 键路径同一入口。
            // 普通吸收：锁到 ConsumeAndDestroyGroundDrop 销毁或失败释放；越级震荡：锁由震荡会话持有，完成/中断时释放并写回 ZDO。
            string occupyFail;
            if (!sm.TryBeginOccupy(myPeer, p.GetPlayerName(), NetNow(), out occupyFail))
            {
                Msg(occupyFail);
                return false;
            }
            WriteLootState(drop, sm);

            float cap = soul.AbsorbCapWithBonus;
            string affixCsv = ringData.AffixCsv ?? "";
            if (SoulShockRules.RequiresShock(year, cap))
            {
                // 越级强吸（地面）：掉落物原地保留并继续占用锁，扛过 4 轮震荡才销毁并吸收
                return StartShock(p, soul, year, cap, affixCsv, SoulShockSource.GroundDrop, null, drop, myPeer);
            }

            bool ok = AbsorbYear(p, soul, year, affixCsv);
            if (ok)
            {
                ConsumeAndDestroyGroundDrop(drop);
            }
            else
            {
                // 吸收失败：立即释放占用锁并写回 ZDO，绝不遗留死锁
                try
                {
                    var smRel = ReadLootState(drop);
                    smRel.ReleaseOccupy(myPeer, NetNow());
                    WriteLootState(drop, smRel);
                }
                catch (Exception relEx)
                {
                    DouluoPlugin.Log.LogWarning("[Coop] release occupy after failed ground absorb failed: " + relEx.Message);
                }
            }
            return ok;
        }

        public static bool AbsorbYear(Player p, SoulState soul, int year, string affixCsv)
        {
            if (p == null || soul == null || year <= 0) return false;
            if (soul.IsReadOnly)
            {
                Msg("只读保护模式：当前存档版本过高，无法吸收魂环，请先升级 Mod");
                return false;
            }
            if (soul.RingsAbsorbed >= SkillSlotRules.MaxSlots)
            {
                Msg("魂环槽已满（" + SkillSlotRules.MaxSlots + "/" + SkillSlotRules.MaxSlots + "），无法再吸收");
                return false;
            }
            // P2-27 兜底闸（最后防线）：调用方（Absorb / AbsorbGroundDropInner / CompleteShock）本应在
            // 消费魂环之前就拦下；走到这里已轮不到闸了——此时背包环可能已被 RemoveItem、地面环可能已被
            // 占用/将销毁，因此必须同时写日志锚，便于端内发现「吞环」型事故而不是静默失败。
            if (!SoulProgression.CanAbsorbRingAtLevel(soul.Level, soul.RingsAbsorbed, SoulState.ConfiguredMaxLevel))
            {
                DouluoPlugin.Log.LogWarning("[Ring] AbsorbYear level gate blocked (late defense, item may already be consumed) rings="
                    + soul.RingsAbsorbed + " level=" + soul.Level + " required="
                    + SoulProgression.RequiredLevelForNextRing(soul.RingsAbsorbed, SoulState.ConfiguredMaxLevel));
                MsgRingLevelLocked(soul);
                return false;
            }
            try
            {
                // 溢出锚点必须用「被吸收那枚环所在槽位」的上限：Rings.Add 之后 AbsorbCapWithBonus 已跳到下一槽
                float slotCap = soul.AbsorbCapWithBonus;
                if (soul.Rings == null) soul.Rings = new List<AbsorbedRingRecord>();
                soul.Rings.Add(new AbsorbedRingRecord
                {
                    Slot = soul.Rings.Count + 1,
                    Year = year,
                    AffixIds = Affix.FromCsv(affixCsv)
                });
                soul.RefreshAffixBonus();
                var learned = SkillSystem.GrantFromRing(soul, affixCsv, null, year);
                // 单 C2：吸环后清理精调孤儿条目（授技只增不减，本调用今天恒为 0 改动；
                // 留着是因为「技能列表变动点」就这四个（读档/吸环/换魂/洗练），少挂一处就是以后的漏网）。
                TuneInvestmentRuntime.PruneOrphans(soul);
                float overflow = SoulMath.OverflowXp(year, slotCap, soul.Level);
                soul.Exp += overflow;
                soul.CheckLevelUpPublic();
                soul.Save();
                // 挂点②（M8 点数池波）：吸环成功后重算武魂成长加值。环数**不进池公式**，但它会改变爪击伤害，
                // 且吸环常伴随溢出经验连升级——统一走同一出口（RefreshArchetypeVitals）保持一致口径。
                // 不在此处包 try/catch：RefreshArchetypeVitals 内部已带日志收口（外层 catch 永不可达）。
                SkillSystem.RefreshArchetypeVitals(soul, p);

                string affixText = Affix.Display(affixCsv);
                string skillText = learned != null ? ("，习得「" + learned.DisplayName + "」") : "";
                Msg(string.Format("吸收成功！{0} 年魂环{1} → 第 {2} 环{3}，溢出魂力 +{4:0}，当前 Lv.{5}（上限 Lv.{6}）",
                    year, affixText.Length > 0 ? ("（" + affixText + "）") : "", soul.RingsAbsorbed, skillText, overflow, soul.Level, soul.LevelCap));
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("absorb year failed: " + e.Message);
                return false;
            }
        }

        // P2-27 拒绝提示：等级不足统一走 Localization 键 ring_level_locked（zh/en 各一句），
        // 参数顺序 = 所需等级 / 目标环号 / 当前等级；各闸点共用同一句，不各自拼文案。
        // 可见性：internal 供宿主起步闸（DouluoDalu.HandleAbsorbKeyPress）复用同一拒绝单源，禁止回改 private（会断链）。
        internal static void MsgRingLevelLocked(SoulState soul)
        {
            if (soul == null) return;
            int required = SoulProgression.RequiredLevelForNextRing(soul.RingsAbsorbed, SoulState.ConfiguredMaxLevel);
            Msg(L.F("ring_level_locked", required, soul.RingsAbsorbed + 1, soul.Level));
        }

        // ---------- M2 工单 01：越级强吸的 4 轮灵魂震荡（规则在 Core/SoulShockRules，这里只做调度与施加） ----------
        // 震荡期间：地面魂环保持 CoopLootStateMachine 占用锁（占用中不累计消散时间，120s 计时自然暂停）；
        // 背包魂环只记录物品引用、不提前移除；4 轮全部结算后仍存活才真正写入魂环记录。
        private static SoulShockSession s_shock;
        private static ItemDrop.ItemData s_shockInvRing;
        private static ItemDrop s_shockGroundDrop;
        private static long s_shockGroundPeerId;

        public static bool IsShocking
        {
            get { return s_shock != null; }
        }

        /// <summary>主动中断震荡（超距/翻滚/硬直/取消）：瞬间释放占用锁并写回 ZDO。</summary>
        public static void CancelShockSession(string reason, Player p)
        {
            AbortShock(reason, p);
        }

        /// <summary>
        /// 震荡读条数据快照（供 HUD 中下暗红读条使用，与命令触发路径共用）：
        /// 返回 false 表示当前没有震荡会话。
        /// </summary>
        public static bool TryGetShockHud(out float elapsed, out float maxDuration, out int currentRound, out int totalRounds)
        {
            elapsed = 0f;
            maxDuration = SoulShockRules.RoundCount * SoulShockRules.IntervalSeconds;
            currentRound = 0;
            totalRounds = SoulShockRules.RoundCount;
            if (s_shock == null) return false;
            try
            {
                // 会话不记起始时间：NextTickAt = 起始 + (已推进轮数 + 1) × 1s，反推起始时间戳
                float start = s_shock.NextTickAt - (s_shock.CurrentRound + 1) * SoulShockRules.IntervalSeconds;
                elapsed = Mathf.Clamp(Time.time - start, 0f, maxDuration);
                currentRound = Mathf.Clamp(s_shock.CurrentRound + 1, 1, totalRounds);
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[SoulShock] hud snapshot failed: " + e.Message);
                return false;
            }
        }

        // 只读震荡会话状态行（供端内回归 dd_shockstatus 使用，不修改任何状态）
        public static string ShockStatusLine()
        {
            if (s_shock == null) return "shocking=False";
            float r = s_shock.BaseSlotCap > 0f ? (float)s_shock.RingYear / s_shock.BaseSlotCap : 0f;
            return "shocking=True round=" + s_shock.CurrentRound + "/" + SoulShockRules.RoundCount
                + " slot=" + s_shock.TargetSlot + " year=" + s_shock.RingYear
                + " source=" + (s_shock.SourceType == SoulShockSource.GroundDrop ? "GroundDrop" : "Inventory")
                + " base=" + s_shock.BaseSlotCap.ToString("0") + " cap=" + s_shock.SlotCap.ToString("0")
                + " r=" + r.ToString("0.###") + " perRound=" + s_shock.PerRoundDamage().ToString("0.0");
        }

        // 离开世界 / 回主菜单：清空会话（地面掉落若还在场则先释放占用锁，避免留下永久占用的死锁）
        public static void ResetShock()
        {
            if (s_shock != null)
            {
                ReleaseShockGroundOccupy();
                DouluoPlugin.Log.LogInfo("[SoulShock] session cleared at round " + s_shock.CurrentRound + "/" + SoulShockRules.RoundCount);
            }
            ClearShockState();
        }

        private static void ReleaseShockGroundOccupy()
        {
            var drop = s_shockGroundDrop;
            if (drop == null) return;
            try
            {
                if (IsGroundDropConsumed(drop)) return;
                var sm = ReadLootState(drop);
                sm.ReleaseOccupy(s_shockGroundPeerId, NetNow());
                WriteLootState(drop, sm);
                DouluoPlugin.Log.LogInfo("[Coop] SoulShock -> released occupy lock peer=" + s_shockGroundPeerId);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[SoulShock] release ground occupy failed: " + e.Message);
            }
        }

        private static bool StartShock(
            Player p,
            SoulState soul,
            int year,
            float slotCap,
            string affixCsv,
            SoulShockSource source,
            ItemDrop.ItemData invRing,
            ItemDrop groundDrop,
            long groundPeerId)
        {
            // P2-27 等级门槛（震荡入口）：先拦等级再开震荡——否则玩家白白扛完 4 轮伤害才在
            // CompleteShock -> AbsorbYear 处失败，体验与信任双输。判据与其余三道闸完全相同。
            if (soul == null || !SoulProgression.CanAbsorbRingAtLevel(soul.Level, soul.RingsAbsorbed, SoulState.ConfiguredMaxLevel))
            {
                MsgRingLevelLocked(soul);
                return false;
            }
            if (s_shock != null)
            {
                Msg("灵魂震荡尚未平息，无法再次吸收魂环");
                return false;
            }
            int targetSlot = Mathf.Clamp(soul.RingsAbsorbed + 1, 1, SkillSlotRules.MaxSlots);
            // 正常槽位上限 B（R 的分母，不含体质）——slotCap 形参是有效上限 E（含体质），只做判据/展示，不得当 R 分母
            float baseCap = DouluoPlugin.CapForSlot(targetSlot);
            var session = new SoulShockSession(year, baseCap, slotCap, targetSlot, affixCsv, source, Time.time);
            s_shock = session;
            s_shockInvRing = invRing;
            s_shockGroundDrop = groundDrop;
            s_shockGroundPeerId = groundPeerId;

            float perRound = session.PerRoundDamage();
            float shockR = baseCap > 0f ? (float)year / baseCap : 0f;
            DouluoPlugin.Log.LogInfo("[SoulShock] start source=" + source + " year=" + year
                + " cap=" + slotCap.ToString("0") + " slot=" + targetSlot
                + " perRound=" + perRound.ToString("0.0") + " rounds=" + SoulShockRules.RoundCount
                + " interval=" + SoulShockRules.IntervalSeconds + "s"
                + " baseCap=" + baseCap.ToString("0") + " r=" + shockR.ToString("0.###")
                + " hpBase=" + SoulProgression.ShockHpBaseForSlot(targetSlot).ToString("0"));
            Msg(string.Format("越级强吸！{0} 年魂环超过第 {1} 环上限 {2:0} 年 → 灵魂震荡开始：共 {3} 轮、每轮 1 秒，扛过才吸收",
                year, targetSlot, slotCap, SoulShockRules.RoundCount));
            return true;
        }

        // 由 DouluoPlugin.Update 每帧驱动：到点结算 1 轮（先扣 ShieldHP，再扣无护甲真伤），4 轮后存活才吸收
        public static void TickShock(Player p, SoulState soul)
        {
            if (s_shock == null) return;
            try
            {
                if (p == null || soul == null)
                {
                    AbortShock("玩家或魂师状态缺失", p);
                    return;
                }
                if (p.IsDead() || p.GetHealth() <= 0f)
                {
                    AbortShock("震荡中阵亡，魂环未被吸收", p);
                    return;
                }
                if (s_shock.SourceType == SoulShockSource.GroundDrop
                    && (s_shockGroundDrop == null || IsGroundDropConsumed(s_shockGroundDrop)))
                {
                    AbortShock("地面魂环已消失，震荡中止", p);
                    return;
                }

                int fired = s_shock.Advance(Time.time);
                for (int i = 0; i < fired; i++)
                {
                    // 与 vanilla Character.ApplyDamage 的免疫顺序保持一致：无敌 / 灵魂出体 / 传送中不吃震荡伤害
                    bool immune = p.InGodMode() || p.IsTeleporting();
                    float maxHp = p.GetMaxHealth();   // 仅日志/HUD 展示用（新公式每轮伤害与最大生命无关）
                    float roundDmg = s_shock.PerRoundDamage();
                    float shielded = 0f;
                    float trueDmg = 0f;
                    float hpBefore = p.GetHealth();
                    if (!immune)
                    {
                        var shieldRes = soul.Ledger.AbsorbWithShield(roundDmg, Time.time);
                        shielded = shieldRes.Absorbed;
                        trueDmg = shieldRes.RemainingDamage > 0f ? shieldRes.RemainingDamage : 0f;
                        // 真实伤害：直接改生命值（不经 RPC_Damage → 不吃护甲/抗性，也不会二次触发 ApplyDamage 的护盾吸收）；
                        // SetHealth 归零后由 Character.CustomFixedUpdate → CheckDeath 走原版死亡流程，且全程可被队友治疗抬血。
                        // ⚠ 直接 SetHealth 不写 Character.m_lastHit（唯一写点在 ApplyDamage）⇒ 纯震荡震死时 Player.OnDeath
                        // 的 switch (m_lastHit.m_hitType) 会空引用（黑屏卡死）；依赖 src/DeathHitGuardPatch.cs 的 OnDeath 空值兜底（别再删）。
                        if (trueDmg > 0f) p.SetHealth(Mathf.Max(0f, hpBefore - trueDmg));
                    }
                    float hpAfter = p.GetHealth();

                    DouluoPlugin.Log.LogInfo("[SoulShock] round " + s_shock.CurrentRound + "/" + SoulShockRules.RoundCount
                        + " raw=" + roundDmg.ToString("0.0") + " shieldAbsorb=" + shielded.ToString("0.0")
                        + " trueDmg=" + trueDmg.ToString("0.0") + " hp=" + hpBefore.ToString("0.0") + "->" + hpAfter.ToString("0.0")
                        + "/" + maxHp.ToString("0.0") + (immune ? " (immune)" : ""));
                    Msg(string.Format("灵魂震荡 第 {0}/{1} 轮：护盾吸收 {2:0}，真实伤害 {3:0}，生命 {4:0}/{5:0}",
                        s_shock.CurrentRound, SoulShockRules.RoundCount, shielded, trueDmg, hpAfter, maxHp));

                    if (p.IsDead() || p.GetHealth() <= 0f)
                    {
                        AbortShock("震荡中阵亡，魂环未被吸收", p);
                        return;
                    }
                }

                if (!s_shock.IsComplete) return;
                CompleteShock(p, soul);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[SoulShock] tick failed: " + e.Message);
                AbortShock("震荡结算异常", p);
            }
        }

        // 扛过 4 轮仍存活：校验物品仍在（背包 / 地面未被消耗）后执行真正的吸收
        private static void CompleteShock(Player p, SoulState soul)
        {
            var session = s_shock;
            if (session == null) return;
            if (p.IsDead() || p.GetHealth() <= 0f)
            {
                AbortShock("震荡后未存活，魂环未被吸收", p);
                return;
            }

            if (session.SourceType == SoulShockSource.Inventory)
            {
                var ring = s_shockInvRing;
                if (ring == null || !IsRingInInventory(p, ring))
                {
                    AbortShock("魂环已不在背包中", p);
                    return;
                }
                var inv = p.GetInventory();
                // 与 Absorb 同一判据口径（B2 同型病灶）：原版整栈移除不归零 m_stack，只能用返回值判成败。
                if (!inv.RemoveItem(ring, 1))
                {
                    AbortShock("移除魂环失败", p);
                    return;
                }
                ClearShockState();
                if (!AbsorbYear(p, soul, session.RingYear, session.AffixCsv))
                {
                    DouluoPlugin.Log.LogWarning("[SoulShock] absorb after shock failed, inventory ring already consumed year=" + session.RingYear);
                    return;
                }
            }
            else
            {
                var drop = s_shockGroundDrop;
                if (drop == null || IsGroundDropConsumed(drop))
                {
                    AbortShock("地面魂环已消失", p);
                    return;
                }
                ReleaseShockGroundOccupy();
                ClearShockState();
                if (!AbsorbYear(p, soul, session.RingYear, session.AffixCsv))
                {
                    DouluoPlugin.Log.LogWarning("[SoulShock] absorb after shock failed, ground ring kept in world year=" + session.RingYear);
                    return;
                }
                ConsumeAndDestroyGroundDrop(drop);
            }

            DouluoPlugin.Log.LogInfo("[SoulShock] breakthrough success year=" + session.RingYear + " slot=" + session.TargetSlot
                + " ringsNow=" + soul.RingsAbsorbed + " level=" + soul.Level);
            Msg(string.Format("灵魂震荡扛过 {0} 轮！突破成功：第 {1} 环封入 {2} 年魂环",
                SoulShockRules.RoundCount, session.TargetSlot, session.RingYear));
        }

        private static void AbortShock(string reason, Player p)
        {
            if (s_shock == null) return;
            DouluoPlugin.Log.LogWarning("[SoulShock] aborted at round " + s_shock.CurrentRound + "/" + SoulShockRules.RoundCount + " -> " + reason);
            ReleaseShockGroundOccupy();
            ClearShockState();
            if (p != null) Msg("灵魂震荡失败：" + reason);
        }

        private static void ClearShockState()
        {
            s_shock = null;
            s_shockInvRing = null;
            s_shockGroundDrop = null;
            s_shockGroundPeerId = 0L;
        }

        private static bool IsRingInInventory(Player p, ItemDrop.ItemData ring)
        {
            if (p == null || ring == null) return false;
            try
            {
                var all = p.GetInventory().GetAllItems();
                for (int i = 0; i < all.Count; i++) if (all[i] == ring) return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Ring] inventory scan failed: " + e.Message);
            }
            return false;
        }

        // 拒绝/状态提示的单点（MessageHud.TopLeft = 正式吸收路径的车道）：
        // internal 供 SoulState.DebugAbsorbRing 的拒绝提示复用——同一句、同一车道，禁在调试入口另写一份。
        internal static void Msg(string text)
        {
            if (MessageHud.instance != null)
                MessageHud.instance.ShowMessage(MessageHud.MessageType.TopLeft, text, 0, null, false, false);
        }
    }

    // 地面交互拦截：未封存魂环只能走容器封装（储环器 > 聚环瓶）；归属保护中的魂骨同样拦截非归属者拾取
    [HarmonyPatch(typeof(ItemDrop), "Interact")]
    public static class PatchGroundLootInteract
    {
        static bool Prefix(ItemDrop __instance, Humanoid character, bool repeat, bool alt, ref bool __result)
        {
            if (__instance == null || repeat) return true;
            var player = character as Player;
            if (player == null || player != Player.m_localPlayer) return true;

            try
            {
                if (SoulRing.IsGroundRawRing(__instance))
                {
                    if (alt || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                    {
                        if (SoulRing.TryAbandonNearestLoot(player, 4.5f))
                        {
                            __result = true;
                            return false;
                        }
                    }
                    CoopSyncManager.BeginPackageGroundRing(player, __instance);
                    __result = true;
                    return false;
                }

                if (__instance.m_itemData != null && SoulBone.IsBoneItem(__instance.m_itemData))
                {
                    if (alt || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                    {
                        if (SoulRing.TryAbandonNearestLoot(player, 4.5f))
                        {
                            __result = true;
                            return false;
                        }
                    }
                    long myPeer = CoopSyncManager.PeerIdOf(player);
                    var sm = SoulRing.ReadLootState(__instance);
                    string reason;
                    if (!sm.CanInteract(myPeer, SoulRing.NetNow(), out reason))
                    {
                        DouluoPlugin.ShowMsg(reason);
                        __result = false;
                        return false;
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] PatchGroundLootInteract failed: " + e.Message);
            }
            return true;
        }
    }

    // 地面光环动画
    public class DdRingHalo : MonoBehaviour
    {
        public Transform Main;
        public Transform Tilt;
        public Transform Inner;
        public Transform Pillar;
        public float BaseY = 0.08f;
        private float t0;

        void Start()
        {
            t0 = Time.time;
        }

        void Update()
        {
            float t = Time.time - t0;
            if (Main != null) Main.Rotate(Vector3.up, 28f * Time.deltaTime, Space.Self);
            if (Tilt != null) Tilt.Rotate(Vector3.up, -52f * Time.deltaTime, Space.Self);
            if (Inner != null) Inner.Rotate(Vector3.up, 85f * Time.deltaTime, Space.Self);
            transform.localPosition = new Vector3(0f, BaseY + Mathf.Sin(t * 1.7f) * 0.035f, 0f);
            float s = 1f + Mathf.Sin(t * 1.25f) * 0.025f;
            transform.localScale = new Vector3(s, 1f, s);
            if (Pillar != null)
            {
                float h = 1.15f + Mathf.Sin(t * 2.1f) * 0.12f;
                Pillar.localScale = new Vector3(0.13f, h * 0.62f, 0.13f);
            }
        }
    }
}
