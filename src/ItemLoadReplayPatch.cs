using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // 本文件除选项3 读档暂存重放外，还承载「魂环跨重登琥珀化」修复的两个载入挂钩：
    //   · PatchInventoryLoadRingVisualSingle/Dual —— Inventory.Load postfix 遍历重建背包/容器魂环视觉；
    //   · PatchItemDropLoadRingVisual —— ItemDrop.Load postfix 重建地面环本体（网格/材质/光晕/组件）；
    // 两路与重放落位分支全部调 SoulRing.TryRebuildItemVisual / GroundRingVisualRebuild 单源，旧档无 dd_year 零干预。
    // 魂骨跨重登视觉回模板修复（债⑪ 同族）复用同一批钩子，零新增 patch 类：
    //   · Inventory.Load handler 内并列调 SoulBone.RebuildInventoryVisuals（魂骨独立遍历，不塞进环循环体）；
    //   · ItemDrop.Load 的 Ensure 在环门 if (!SoulRing.IsRing(...)) return; 之前调 SoulBone.TryRebuildGroundVisual；
    //   · 重放落位两分支各加一行 SoulBone.TryRebuildItemVisual；单源对旧档无 dd_bone / 年份键缺失零干预。
    /// <summary>
    /// 选项3 兜底：读档暂存重放。
    ///
    /// 缺陷本体（已取证）：原版 <c>Inventory.AddItem(int prefabHash, …)</c> 一旦
    /// <c>ObjectDB.GetItemPrefab(hash) == null</c> 就 <c>ZLog「Failed to find item prefab」</c> 并
    /// <c>return false</c>，条目既不进背包也不留孤儿 —— 下一次保存就把该条目写成空，**永久消失**。
    /// 提前注册（选项4，见 JotunnItems.RegisterBareItems）修主因；本类兜住「提前注册仍没赶上」的一切情形：
    /// 哈希查不到 → 把目标背包与全部实参原样入队并跳过原方法（条目暂存不丢）→ 哈希可解析后原位重放，
    /// 原位被占则回落同序首个空位，满格则延缓不消耗尝试次数，owner 失效则 LogError 丢弃（绝不静默）。
    ///
    /// 判定与重放口径全在 Core 的 <see cref="ItemLoadReplayQueue{TOwner}"/> / <see cref="FreeSlotRules"/>（可单测），
    /// 本文件只做「读实参 / 判 owner 是否还活着 / 调原版 / 打日志」。
    /// </summary>
    public static class ItemLoadReplay
    {
        /// <summary>要 patch 的原版私有重载精确签名（对照 ILSpy Inventory.cs:1051 核过）。</summary>
        public static readonly Type[] AddItemByHashSignature = new Type[]
        {
            typeof(int), typeof(int), typeof(float), typeof(Vector2i), typeof(bool), typeof(int), typeof(int),
            typeof(long), typeof(string), typeof(Dictionary<string, string>), typeof(int), typeof(bool), typeof(bool), typeof(bool)
        };

        private static readonly ItemLoadReplayQueue<Inventory> s_queue = new ItemLoadReplayQueue<Inventory>();

        private static bool s_initialized;
        private static bool s_inReplay;
        private static bool s_missingMethodLogged;
        private static float s_nextDrainAt;
        private static MethodBase s_addItemByHash;

        // 世界世代：只在「退出世界」时 +1。新世界里的条目世代必等于当前世代（进世界不加），
        // 因此不会与「进世界那一帧才被拦下的条目」抢跑。
        private static int s_worldEpoch;
        private static bool s_wasInWorld;

        private static FieldInfo s_temporaryField;
        private static bool s_temporaryFieldProbed;

        public static int PendingCount
        {
            get { return s_queue.PendingCount; }
        }

        public static int WorldEpoch
        {
            get { return s_worldEpoch; }
        }

        /// <summary>
        /// 白名单初始化：只有「本 mod 自己的物品哈希」缺失才拦。别家的未知哈希照原版丢弃（不抢原版语义、不积压内存）。
        /// 哈希取自 GameObject 名的 GetStableHashCode（= 存档身份口径），名字清单来自 JotunnItems 真源。
        /// </summary>
        public static void Initialize()
        {
            if (s_initialized) return;
            s_initialized = true;
            try
            {
                var names = JotunnItems.ExpectedItemPrefabNames();
                for (int i = 0; i < names.Count; i++)
                {
                    if (!string.IsNullOrEmpty(names[i])) s_queue.AllowHash(names[i].GetStableHashCode());
                }
                DouluoPlugin.Log.LogInfo("[ItemPersist] replay whitelist prefabs=" + s_queue.KnownHashCount);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogError("[ItemPersist] replay init failed: " + e.Message);
            }
        }

        /// <summary>拦不拦：已初始化 + 不在重放中 + 属于本 mod 白名单 + ObjectDB 此刻确实查不到该哈希。prefab 在场一律零干预。</summary>
        public static bool ShouldIntercept(int prefabHash)
        {
            if (!s_initialized || s_inReplay) return false;
            if (!s_queue.IsKnownPrefab(prefabHash)) return false;
            var db = ObjectDB.instance;
            if (db == null) return false;
            return db.GetItemPrefab(prefabHash) == null;
        }

        /// <summary>
        /// 拦截一次「查不到 prefab」的入包请求：原样入队并返回 false（= 原版那条丢弃分支不会执行，条目暂存不丢）。
        /// 临时背包 / 队列满 / 参数非法时同样返回 false，但打 Log 明账（不静默，也不假装成功）。
        /// </summary>
        internal static bool HandleMiss(
            Inventory inventory, int prefabHash, int stack, float durability, Vector2i pos, bool equipped,
            int quality, int variant, long crafterId, string crafterName, Dictionary<string, string> customData,
            int worldLevel, bool pickedUp, bool cheated, bool skipValidPositionCheck)
        {
            try
            {
                if (inventory == null)
                {
                    DouluoPlugin.Log.LogError("[ItemPersist] intercept with null inventory hash=" + prefabHash);
                    return false;
                }
                if (IsTemporaryInventory(inventory))
                {
                    // 临时背包（new Inventory(true)）走 AddTempItem，条目本就不落档；入队重放只会变成假成功
                    DouluoPlugin.Log.LogWarning("[ItemPersist] temp inventory skipped (not persisted), hash=" + prefabHash);
                    return false;
                }

                var item = new PendingItemLoad
                {
                    PrefabHash = prefabHash,
                    Stack = stack,
                    Durability = durability,
                    PosX = pos.x,
                    PosY = pos.y,
                    Equipped = equipped,
                    Quality = quality,
                    Variant = variant,
                    CrafterId = crafterId,
                    CrafterName = crafterName ?? "",
                    CustomData = new Dictionary<string, string>(StringComparer.Ordinal),
                    WorldLevel = worldLevel,
                    PickedUp = pickedUp,
                    Cheated = cheated,
                    SkipValidPositionCheck = skipValidPositionCheck,
                    WorldEpoch = s_worldEpoch
                };
                if (customData != null)
                {
                    // 原版会把该字典引用直接挂到实例上；这里复制一份，避免重放时与已销毁实例共用可变字典
                    foreach (KeyValuePair<string, string> kv in customData) item.CustomData[kv.Key] = kv.Value;
                }

                var localPlayer = Player.m_localPlayer;
                item.OwnerWasLocalPlayer = localPlayer != null && ReferenceEquals(localPlayer.GetInventory(), inventory);

                ItemLoadReplayQueue<Inventory>.Entry entry;
                ItemReplayEnqueue result = s_queue.TryEnqueue(inventory, item, out entry);
                if (result == ItemReplayEnqueue.Enqueued || result == ItemReplayEnqueue.Duplicate)
                {
                    DouluoPlugin.Log.LogWarning("[ItemPersist] HOLD item (prefab hash " + prefabHash + " not registered yet) -> replay queue, pos="
                        + pos.x + "," + pos.y + " stack=" + stack + " pending=" + s_queue.PendingCount
                        + (result == ItemReplayEnqueue.Duplicate ? " (duplicate ignored)" : ""));
                    return false;
                }
                if (result == ItemReplayEnqueue.Full)
                {
                    DouluoPlugin.Log.LogError("[ItemPersist] replay queue FULL (" + ItemLoadReplayQueue<Inventory>.MaxQueueSize
                        + "), item lost: hash=" + prefabHash + " pos=" + pos.x + "," + pos.y);
                    return false;
                }
                DouluoPlugin.Log.LogError("[ItemPersist] replay enqueue rejected (invalid args), item lost: hash=" + prefabHash);
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogError("[ItemPersist] intercept crashed hash=" + prefabHash + " : " + e.Message);
                return false;
            }
        }

        /// <summary>帧驱动入口（插件 Update 每帧调用；队列空时只有一次世界切换判定）。</summary>
        public static void Tick()
        {
            if (!s_initialized || s_inReplay) return;
            TrackWorldTransition();
            if (s_queue.PendingCount == 0) return;

            // 失效 owner 清理：Inventory 是普通 C# 类（不是 UnityEngine.Object），销毁后引用**不会**变 null，
            // 所以必须靠世界世代 + 玩家背包实例身份来判——否则会重放进孤儿背包并记一条「replay ok」假成功。
            int dropped = s_queue.DropWhere((owner, item) => owner != null && item != null && item.WorldEpoch == s_worldEpoch);
            if (dropped > 0)
            {
                DouluoPlugin.Log.LogError("[ItemPersist] dropped " + dropped
                    + " stale replay entr(y/ies): owner 背包随旧世界卸载，这批物品已无法回到原背包（剩余 pending=" + s_queue.PendingCount + "）");
            }

            if (Time.time < s_nextDrainAt) return;
            s_nextDrainAt = Time.time + 1f;
            DrainIfReady();
        }

        /// <summary>
        /// 哈希可解析后重放（注册完成时由 JotunnItems 直接触发一次，另由 Update 每秒兜一次）：
        /// owner 身份校验 → 原位优先 → 被占则回落同序首个空位 → 满格延缓（不消耗尝试）→ 失败 LogError 并按上限放弃。
        /// </summary>
        public static void DrainIfReady()
        {
            if (!s_initialized || s_inReplay) return;
            if (s_queue.PendingCount == 0) return;
            // 不在世界里就一律不动：既不清也不重放（清会把条目当「owner 已死」丢掉，重放也进不了活背包）
            if (ZNetScene.instance == null) return;
            var db = ObjectDB.instance;
            if (db == null) return;

            List<ItemLoadReplayQueue<Inventory>.Entry> ready = s_queue.CollectReady(hash => db.GetItemPrefab(hash) != null);
            if (ready.Count == 0) return;

            s_inReplay = true;
            try
            {
                for (int i = 0; i < ready.Count; i++)
                {
                    var entry = ready[i];
                    var inventory = entry.Owner;
                    if (!IsOwnerUsable(inventory, entry.Item))
                    {
                        // 不静默 Remove：这是真丢件，必须 LogError 留证
                        s_queue.MarkAbandoned(entry);
                        DouluoPlugin.Log.LogError("[ItemPersist] replay DROPPED (owner inventory gone/stale world) hash=" + entry.Item.PrefabHash
                            + " pos=" + entry.Item.PosX + "," + entry.Item.PosY + " epoch=" + entry.Item.WorldEpoch + "/" + s_worldEpoch
                            + " pending=" + s_queue.PendingCount);
                        continue;
                    }

                    if (entry.Stage == ItemReplayStage.ExactPosition)
                    {
                        // ADV-2：原位一律要求 InBounds（SkipValidPositionCheck 不得豁免越界格位——原版 AddItem 外层无条件
                        // return true 却把内层 x<0||y<0 的落位失败丢掉，豁免会让条目「replay ok」假成功但没落位）。
                        bool inBounds = FreeSlotRules.InBounds(entry.Item.PosX, entry.Item.PosY, inventory.GetWidth(), inventory.GetHeight());
                        if (inBounds && inventory.GetItemAt(entry.Item.PosX, entry.Item.PosY) == null)
                        {
                            if (TryReplay(inventory, entry.Item, entry.Item.PosX, entry.Item.PosY, entry.Item.SkipValidPositionCheck))
                            {
                                // 落位复核：原版 AddItem 内层失败时外层仍 return true，必须亲自确认条目真落位再判成功
                                if (inventory.GetItemAt(entry.Item.PosX, entry.Item.PosY) != null)
                                {
                                    // 视觉重建（跨重登琥珀化修复）：重放条目同样从模板建 m_shared（名字无年份后缀），
                                    // 与读档链重建同一单源函数（旧档无 dd_year / 已定制条目内部幂等跳过）。
                                    SoulRing.TryRebuildItemVisual(inventory.GetItemAt(entry.Item.PosX, entry.Item.PosY));
                                    SoulBone.TryRebuildItemVisual(inventory.GetItemAt(entry.Item.PosX, entry.Item.PosY));
                                    s_queue.MarkSucceeded(entry);
                                    DouluoPlugin.Log.LogInfo("[ItemPersist] replay ok (exact pos) hash=" + entry.Item.PrefabHash
                                        + " pos=" + entry.Item.PosX + "," + entry.Item.PosY + " pending=" + s_queue.PendingCount);
                                    continue;
                                }
                                DouluoPlugin.Log.LogError("[ItemPersist] replay claimed ok but NOT landed (exact pos) hash=" + entry.Item.PrefabHash
                                    + " pos=" + entry.Item.PosX + "," + entry.Item.PosY);
                            }
                        }
                        DouluoPlugin.Log.LogWarning("[ItemPersist] exact pos unusable/occupied, fallback to free slot hash=" + entry.Item.PrefabHash
                            + " pos=" + entry.Item.PosX + "," + entry.Item.PosY);
                        s_queue.EscalateToAnyPosition(entry);
                    }

                    GridSlot slot = FreeSlotRules.FindFirstFree(inventory.GetWidth(), inventory.GetHeight(),
                        (x, y) => inventory.GetItemAt(x, y) != null);
                    if (!slot.Valid)
                    {
                        // 满格是「暂时不可行」不是「不可恢复」：不消耗尝试次数、条目留在队列等玩家腾格。
                        // 满格与参数非法是两条不同的账，日志也分开。
                        bool shouldLog = s_queue.DeferForFullInventory(entry);
                        if (shouldLog)
                        {
                            DouluoPlugin.Log.LogError("[ItemPersist] replay DEFERRED (inventory full, will retry after player frees a slot) hash="
                                + entry.Item.PrefabHash + " stack=" + entry.Item.Stack + " pos=" + entry.Item.PosX + "," + entry.Item.PosY
                                + " deferrals=" + entry.Deferrals + " pending=" + s_queue.PendingCount);
                        }
                        continue;
                    }

                    // 回落空位：装备态物品坐普通格会导致「装备着又在格子里」双算，必须清装备态
                    PendingItemLoad moved = entry.Item.CopyForSlot(slot.X, slot.Y, false, true);
                    if (TryReplay(inventory, moved, slot.X, slot.Y, false))
                    {
                        // 落位复核：回落空位同样要确认真落位（原版外层无条件 true，不亲自查会假成功）
                        if (inventory.GetItemAt(slot.X, slot.Y) != null)
                        {
                            // 视觉重建：与 exact pos 分支同一单源函数（跨重登琥珀化修复）。
                            SoulRing.TryRebuildItemVisual(inventory.GetItemAt(slot.X, slot.Y));
                            SoulBone.TryRebuildItemVisual(inventory.GetItemAt(slot.X, slot.Y));
                            s_queue.MarkSucceeded(entry);
                            DouluoPlugin.Log.LogInfo("[ItemPersist] replay ok (fallback slot) hash=" + entry.Item.PrefabHash
                                + " pos=" + slot.X + "," + slot.Y + " pending=" + s_queue.PendingCount);
                            continue;
                        }
                        DouluoPlugin.Log.LogError("[ItemPersist] replay claimed ok but NOT landed (fallback slot) hash=" + entry.Item.PrefabHash
                            + " pos=" + slot.X + "," + slot.Y);
                    }

                    bool stillQueued = s_queue.MarkAttemptFailed(entry);
                    DouluoPlugin.Log.LogError("[ItemPersist] replay attempt FAILED hash=" + entry.Item.PrefabHash
                        + " pos=" + slot.X + "," + slot.Y + " stillQueued=" + stillQueued);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogError("[ItemPersist] drain crashed: " + e.Message);
            }
            finally
            {
                s_inReplay = false;
            }
        }

        /// <summary>
        /// owner 背包是否还活着可用（drain 前校验）：
        /// 1) 入队时就是本地玩家背包 → 必须仍是**同一个** Inventory 实例（玩家退世界/换角都会换实例）；
        /// 2) 其它（箱子/墓碑）→ 必须同世界世代且尺寸有效。
        /// </summary>
        private static bool IsOwnerUsable(Inventory inventory, PendingItemLoad item)
        {
            if (inventory == null || item == null) return false;
            if (item.WorldEpoch != s_worldEpoch) return false;
            if (ZNetScene.instance == null) return false;
            if (item.OwnerWasLocalPlayer)
            {
                var player = Player.m_localPlayer;
                if (player == null) return false;
                return ReferenceEquals(player.GetInventory(), inventory);
            }
            return inventory.GetWidth() > 0 && inventory.GetHeight() > 0;
        }

        /// <summary>只在「退出世界」时把世代号 +1：新世界的条目世代必等于当前世代，不会与进世界那一帧抢跑。</summary>
        private static void TrackWorldTransition()
        {
            bool inWorld = ZNetScene.instance != null && Hud.instance != null;
            if (inWorld == s_wasInWorld) return;
            s_wasInWorld = inWorld;
            if (inWorld) return;
            s_worldEpoch++;
            DouluoPlugin.Log.LogInfo("[ItemPersist] world left -> epoch=" + s_worldEpoch + " pending=" + s_queue.PendingCount);
        }

        private static bool IsTemporaryInventory(Inventory inventory)
        {
            if (inventory == null) return false;
            if (!s_temporaryFieldProbed)
            {
                s_temporaryFieldProbed = true;
                s_temporaryField = typeof(Inventory).GetField("m_temoraryInventory",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (s_temporaryField == null)
                    DouluoPlugin.Log.LogWarning("[ItemPersist] Inventory.m_temoraryInventory not found — 临时背包无法识别（可能多入队，不会丢档）");
            }
            if (s_temporaryField == null) return false;
            object value = s_temporaryField.GetValue(inventory);
            return value is bool flag && flag;
        }

        private static bool TryReplay(Inventory inventory, PendingItemLoad item, int x, int y, bool skipValidPositionCheck)
        {
            if (s_addItemByHash == null)
            {
                s_addItemByHash = AccessTools.Method(typeof(Inventory), "AddItem", AddItemByHashSignature);
                if (s_addItemByHash == null)
                {
                    LogMissingOverloadOnce();
                    return false;
                }
            }

            try
            {
                object result = s_addItemByHash.Invoke(inventory, new object[]
                {
                    item.PrefabHash, item.Stack, item.Durability, new Vector2i(x, y), item.Equipped, item.Quality,
                    item.Variant, item.CrafterId, item.CrafterName ?? "", item.CustomData, item.WorldLevel,
                    item.PickedUp, item.Cheated, skipValidPositionCheck
                });
                return result is bool added && added;
            }
            catch (Exception e)
            {
                Exception inner = e.InnerException ?? e;
                DouluoPlugin.Log.LogError("[ItemPersist] replay invoke failed hash=" + item.PrefabHash + " : " + inner.Message);
                return false;
            }
        }

        private static void LogMissingOverloadOnce()
        {
            if (s_missingMethodLogged) return;
            s_missingMethodLogged = true;
            DouluoPlugin.Log.LogError("[ItemPersist] Inventory.AddItem(hash…) overload not found — 读档重放不可用（原版会直接丢条目）");
        }
    }

    /// <summary>
    /// 兜底补丁：只挂 <c>Inventory.AddItem(int prefabHash, int stack, float durability, Vector2i pos, bool equipped,
    /// int quality, int variant, long crafterID, string crafterName, Dictionary&lt;string,string&gt; customData,
    /// int worldLevel, bool pickedUp, bool cheated, bool skipValidPositionCheck)</c> 这一个私有重载
    /// （ILSpy Inventory.cs:1051）。
    /// 读档链收口于此：1.0.21 快照里 <c>Inventory.Load</c> 走 string 重载
    /// <c>AddItem(string name, …13 参)</c>，它把名字算成哈希后转调本重载；现代存档的另一条
    /// <c>AddItem(int prefabHash, ItemData, bool)</c> 3 参重载同样转调本重载 —— 两路都覆盖，prefab 在场时零干预。
    /// </summary>
    [HarmonyPatch(typeof(Inventory), "AddItem", new Type[]
    {
        typeof(int), typeof(int), typeof(float), typeof(Vector2i), typeof(bool), typeof(int), typeof(int),
        typeof(long), typeof(string), typeof(Dictionary<string, string>), typeof(int), typeof(bool), typeof(bool), typeof(bool)
    })]
    public static class PatchInventoryAddItemReplay
    {
        static bool Prefix(Inventory __instance, int prefabHash, int stack, float durability, Vector2i pos, bool equipped,
            int quality, int variant, long crafterID, string crafterName, Dictionary<string, string> customData,
            int worldLevel, bool pickedUp, bool cheated, bool skipValidPositionCheck, ref bool __result)
        {
            if (!ItemLoadReplay.ShouldIntercept(prefabHash)) return true;
            __result = ItemLoadReplay.HandleMiss(__instance, prefabHash, stack, durability, pos, equipped, quality, variant,
                crafterID, crafterName, customData, worldLevel, pickedUp, cheated, skipValidPositionCheck);
            return false;
        }
    }

    /// <summary>
    /// 背包/容器读档完成重建（「跨重登琥珀化」修复挂载点①）：Inventory.Load 末尾条目已全部入包，postfix 遍历重建魂环视觉。
    /// 两个重载（单参 / 双参）都挂：玩家背包（Player.Load → m_inventory.Load）与箱子/墓碑（Container/TombStone Load）
    /// 统一覆盖；被选项3暂存重放的条目不经过本方法，由 DrainIfReady 落位分支单独重建（两路调同一单源函数）。
    /// 旧档无 dd_year / 非环条目零干预（TryRebuildItemVisual 内部幂等跳过）。
    /// </summary>
    [HarmonyPatch(typeof(Inventory), "Load", new Type[] { typeof(ZPackage) })]
    public static class PatchInventoryLoadRingVisualSingle
    {
        static void Postfix(Inventory __instance)
        {
            GroundRingVisualRebuild.RebuildInventory(__instance);
        }
    }

    [HarmonyPatch(typeof(Inventory), "Load", new Type[] { typeof(ZPackage), typeof(bool) })]
    public static class PatchInventoryLoadRingVisualDual
    {
        static void Postfix(Inventory __instance)
        {
            GroundRingVisualRebuild.RebuildInventory(__instance);
        }
    }

    /// <summary>
    /// 地面魂环视觉读档重建（「跨重登琥珀化」修复挂载点②）：
    /// 地面物跨重登实例化发生在 Jotunn 完整升级之前（ZNetScene 用裸克隆 instantiate），实例缺程序化环网格与
    /// DdRingItemBodyVisual 组件 → 中心停留琥珀模型。ItemDrop.Load() 是「实例数据从 ZDO 就绪」的权威时机：
    /// Awake（跨重登重建）/ 悬停 GetHoverText / 拾取 Pickup 都会调它且原版幂等（DataRevision 不变即早退），
    /// postfix 读 customData 重建名字/图标/本体。丢弃路径 DropRingItem 不依赖本 patch
    /// （Instantiate 后直接赋定制 m_itemData），本 patch 对其只做幂等跳过（哨兵/名字匹配），不会双份。
    /// </summary>
    [HarmonyPatch(typeof(ItemDrop), "Load")]
    public static class PatchItemDropLoadRingVisual
    {
        static void Postfix(ItemDrop __instance)
        {
            try
            {
                GroundRingVisualRebuild.Ensure(__instance);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[RingVisual] ItemDrop.Load postfix failed: " + e.Message);
            }
        }
    }

    // 地面环「已应用视觉」哨兵：跨重登重建只需一次；每帧悬停都会调 ItemDrop.Load，靠它零成本早退。
    public sealed class DdGroundRingVisualApplied : MonoBehaviour { }

    /// <summary>
    /// 地面重建本体（名字/图标与本体网格/材质/光晕/组件），判据与失败收口全在这：
    /// 只认 attach/model（原版 Amber 克隆必带）；找不到 / 材质模板未就绪时不打哨兵（下次 Load 重试，悬停必触发）；
    /// 符文盘与年份文字仍归 DdRingItemDecorator 0.5s 巡检（本类不重复建，避免双份）。
    /// 告警 once 闩（与 JotunnItems.s_loggedRingMatWait 同范式）：悬停每帧调 ItemDrop.Load，
    /// 长期不就绪时每类只报一次，不刷屏（闸门 2026-12 采纳；闩不跨世代复位，新世界同类问题静默，端内归日志体检）。
    /// 测试局限记债（M4b，闸门 2026-12）：本装配层与 TryRebuildItemVisual 的源码锁只防字符串漂移、
    /// 不防可达性改变（在 dd_year 门禁前插一条早退型 return false 仍全绿——ItemDrop.ItemData 无法在
    /// Core 侧离线构造的固有限制）。门禁语义由端内回归兑底（背包/地面两条载入链端内必验），不得以源码锁替代端内验收。
    /// </summary>
    public static class GroundRingVisualRebuild
    {
        private static bool s_loggedModelMissing;
        private static bool s_loggedRendererMissing;
        private static bool s_loggedMaterialUnavailable;

        public static void Ensure(ItemDrop drop)
        {
            if (drop == null || drop.m_itemData == null) return;
            // 魂骨接地重建必须在环门之前：环门对魂骨一律早退，插到门后等于没插（静默不生效）。
            // 独立 try/catch（微补 C3）：本调用嵌在环的 Ensure 异常边界内，魂骨侧若抛（如实例销毁竞态）
            // 不得连坐跳过下方环本体重建；失败记 Warning 带物品上下文，环路径照常继续。
            try
            {
                SoulBone.TryRebuildGroundVisual(drop);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Bone] ground visual rebuild failed (ring path continues): " + e.Message + " item=" + (drop.m_itemData.m_shared != null ? drop.m_itemData.m_shared.m_name : "?"));
            }
            if (!SoulRing.IsRing(drop.m_itemData)) return;
            if (drop.GetComponent<DdGroundRingVisualApplied>() != null) return;
            int year = SoulRing.RingYear(drop.m_itemData);
            if (year <= 0) return;

            // 名字/图标与背包路径同一单源函数（悬停显示年份后缀）
            SoulRing.TryRebuildItemVisual(drop.m_itemData);

            var model = drop.transform.Find("attach/model");
            if (model == null)
            {
                if (!s_loggedModelMissing)
                {
                    s_loggedModelMissing = true;
                    DouluoPlugin.Log.LogWarning("[RingVisual] ground ring body path attach/model missing, face decor still applies");
                }
                return;
            }
            var mf = model.GetComponent<MeshFilter>();
            var mr = model.GetComponent<MeshRenderer>();
            if (mf == null || mr == null)
            {
                if (!s_loggedRendererMissing)
                {
                    s_loggedRendererMissing = true;
                    DouluoPlugin.Log.LogWarning("[RingVisual] ground ring body renderer missing (mesh/renderer), face decor still applies");
                }
                return;
            }
            mf.sharedMesh = ProcAssets.GetOrCreateSoulRingItemMesh();
            Material mat = ProcAssets.GetOrCreateSoulRingItemMaterial(year);
            if (mat == null)
            {
                // 材质模板探针尚未就绪：不得写 null 材质（同 prefab 期纪律），不打哨兵等下次 Load 重试
                if (!s_loggedMaterialUnavailable)
                {
                    s_loggedMaterialUnavailable = true;
                    DouluoPlugin.Log.LogWarning("[RingVisual] ground ring body material unavailable (probe not ready), retry on next Load");
                }
                return;
            }
            mr.sharedMaterial = mat;
            if (model.Find("dd_soul_ring_body_glow") == null) ProcAssets.CreateSoulRingBodyGlow(model);
            var comp = drop.GetComponent<DdRingItemBodyVisual>();
            if (comp == null) comp = drop.gameObject.AddComponent<DdRingItemBodyVisual>();
            comp.Refresh(); // 幂等：m_appliedYear>0 即早退；失败则其自身 3s 内自愈重试
            drop.gameObject.AddComponent<DdGroundRingVisualApplied>();
            DouluoPlugin.Log.LogInfo("[RingVisual] ground ring visual rebuilt year=" + year);
        }

        public static void RebuildInventory(Inventory inv)
        {
            try
            {
                if (inv == null) return;
                SoulRing.RebuildInventoryVisuals(inv);
                // 魂骨走独立遍历函数（不塞进环循环体：RingVisualRebuildTests 对环遍历核心做全表达式锁）
                SoulBone.RebuildInventoryVisuals(inv);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[RingVisual] inventory load rebuild failed: " + e.Message);
            }
        }
    }
}
