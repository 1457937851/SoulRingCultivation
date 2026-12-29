using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-04 食物快捷栏运行时（宿主层）。
    //
    // 容器口径（spec §3，尘拍板）：
    //   * 6 槽专用容器 = 食物 3（0..2，本单实装）+ 箭矢 3（3..5，05 预留，持久化已含）；
    //   * 物品从背包移入槽内不占背包格；容器随玩家存档持久化（player.m_customData 新键，
    //     默认空，老存档兼容）；死亡掉落 = 随背包进墓碑（详见 SpillToInventoryOnDeath 注释）；
    //   * 联机：本地玩家自有容器，物品存在性走原版 ZDO，无新 RPC。
    //
    // 吃（Eat）：复用原版 Player.ConsumeItem(inventory, item, true) 管道——CanConsumeItem 的门禁
    //   （食物栏已满/同食状态）+ EatFood 加餐 + 本 mod 的魂肴过期/冷却/蜜酒互斥补丁全部原样生效；
    //   因容器物品不在背包 inventory 内，原版 RemoveOneItem 不会动它，故吃成功后由本层手动
    //   槽内数量减 1、堆叠归零清槽。
    //
    // 放入（MoveIn）：Alt+左键拦截（见 FoodQuickbarPatches），把玩家背包里的可食用物品整件
    //   移入第一个空食物槽（不合并同型堆叠；魂肴本就单格上限 1）。取回（Retrieve）：点击槽位
    //   把物品放回背包（背包满则拒绝并提示，物品不丢失）。
    // ================================================================================================
    public static class FoodQuickbarRuntime
    {
        private static readonly FoodQuickbarState State = new FoodQuickbarState();
        private static readonly ItemDrop.ItemData[] Live = new ItemDrop.ItemData[FoodQuickbarRules.TotalSlotCount];
        private static Player s_loadedFor;

        // M6-05 箭矢快捷栏：当前「选中箭槽」指针（3..5，-1=未选）。
        // 会话级偏好，不持久化；切世界/切玩家时重置。选中仅在弹药类型匹配当前武器时生效（见 HasSelectedAmmoFor）。
        private static int s_selectedArrowSlot = -1;

        /// <summary>当前选中箭槽索引（3..5，-1=未选）。</summary>
        public static int SelectedArrowSlot { get { return s_selectedArrowSlot; } }

        /// <summary>当前本地玩家是否已装载容器（懒装载，Player.Load 后首次访问触发）。</summary>
        public static bool IsLoaded { get { return s_loadedFor != null; } }

        /// <summary>「可食用/可饮用」判定（宿主侧把 ItemData 字段喂给 Core 纯规则）。</summary>
        public static bool IsQuickbarFood(ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null) return false;
            return FoodQuickbarRules.IsQuickbarFood(item.m_shared.m_food, item.m_shared.m_consumeStatusEffect != null);
        }

        /// <summary>把 ItemData 的 m_itemType 提为 int（null/无 shared 回退 None=0），供 Core 门禁纯函数喂参。</summary>
        private static int ItemTypeValue(ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null) return (int)ItemDrop.ItemData.ItemType.None;
            return (int)item.m_shared.m_itemType;
        }

        public static ItemDrop.ItemData SlotItem(int slot)
        {
            if (slot < 0 || slot >= Live.Length) return null;
            return Live[slot];
        }

        public static int SlotStack(int slot)
        {
            ItemDrop.ItemData item = SlotItem(slot);
            return (item == null || item.m_stack <= 0) ? 0 : item.m_stack;
        }

        /// <summary>懒装载：切换本地玩家或首次访问时从 m_customData 读回容器。</summary>
        public static void EnsureLoaded(Player player)
        {
            if (player == null) return;
            if (ReferenceEquals(s_loadedFor, player)) return;
            LoadFrom(player);
        }

        public static void LoadFrom(Player player)
        {
            s_loadedFor = player;
            s_selectedArrowSlot = -1;
            State.Clear();
            for (int i = 0; i < Live.Length; i++) Live[i] = null;

            if (player.m_customData == null) return;
            string raw;
            if (!player.m_customData.TryGetValue(FoodQuickbarCodec.KeyFoodQuickbar, out raw)) return;

            List<FoodQuickbarSlotData> slots = FoodQuickbarCodec.Decode(raw);
            for (int i = 0; i < slots.Count && i < Live.Length; i++)
            {
                FoodQuickbarSlotData data = slots[i];
                if (data == null || data.IsEmpty) continue;
                ItemDrop.ItemData item = ToItemData(data);
                if (item == null)
                {
                    DouluoPlugin.Log.LogWarning("[FoodQuickbar] slot " + i + " prefab unresolvable on load, dropped: " + (data.Prefab ?? ""));
                    continue;
                }
                Live[i] = item;
                State.SetSlot(i, data);
            }
        }

        /// <summary>从 Live 活对象重建 State 快照（Live 是权威：吃/移入后 customData 可能被原版管道改动）。</summary>
        private static void SyncStateFromLive()
        {
            for (int i = 0; i < Live.Length; i++)
            {
                State.SetSlot(i, (Live[i] != null && Live[i].m_stack > 0) ? ToSlotData(Live[i]) : null);
            }
        }

        /// <summary>把容器写回 player.m_customData（原版 Player.Save 随档持久化；全空则移除键）。</summary>
        public static void SaveTo(Player player)
        {
            if (player == null) return;
            SyncStateFromLive();
            string enc = FoodQuickbarCodec.Encode(StateSnapshot());
            if (player.m_customData == null) player.m_customData = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(enc)) player.m_customData.Remove(FoodQuickbarCodec.KeyFoodQuickbar);
            else player.m_customData[FoodQuickbarCodec.KeyFoodQuickbar] = enc;
        }

        private static IReadOnlyList<FoodQuickbarSlotData> StateSnapshot()
        {
            var snap = new FoodQuickbarSlotData[FoodQuickbarRules.TotalSlotCount];
            for (int i = 0; i < snap.Length; i++) snap[i] = State.GetSlot(i);
            return snap;
        }

        /// <summary>世界退出 / 玩家切换：清空容器与装载标记（物品早已随档写回，不丢失）。</summary>
        public static void ResetOnExitWorld()
        {
            s_loadedFor = null;
            s_selectedArrowSlot = -1;
            State.Clear();
            for (int i = 0; i < Live.Length; i++) Live[i] = null;
        }

        // ---------- 放入 / 取回 / 吃 ----------

        /// <summary>把一件可食用物品从背包移入第一个空食物槽。返回是否成功。</summary>
        public static bool MoveInFromInventory(Player player, ItemDrop.ItemData item)
        {
            if (player == null || item == null) return false;
            // M6-13 类别门禁（统一入口）：食物格只收可食用/可饮用，拒收箭矢。0 为食物区代表槽（0..2 同门禁）。
            if (!FoodQuickbarRules.CanPlaceInSlot(0, ItemTypeValue(item), IsQuickbarFood(item)))
            {
                DouluoPlugin.ShowMsg(L.T("quickbar_wrong_category"));
                return false;
            }
            EnsureLoaded(player);

            int slot = State.FindEmptyFoodSlot();
            if (slot < 0)
            {
                DouluoPlugin.ShowMsg(L.T("quickbar_full"));
                return false;
            }

            Inventory inv = player.GetInventory();
            if (inv == null) return false;
            if (!inv.ContainsItem(item)) return false;

            Live[slot] = item;
            inv.RemoveItem(item);
            SyncStateFromLive();
            SaveTo(player);
            MarkDirty();
            return true;
        }

        /// <summary>点击槽位取回：把槽内物品放回背包（背包满则拒绝，物品不丢失）。</summary>
        public static bool RetrieveToInventory(Player player, int slot)
        {
            if (player == null || slot < 0 || slot >= Live.Length) return false;
            EnsureLoaded(player);

            ItemDrop.ItemData item = Live[slot];
            if (item == null || item.m_stack <= 0) return false;

            Inventory inv = player.GetInventory();
            if (inv == null) return false;
            if (!inv.AddItem(item))
            {
                DouluoPlugin.ShowMsg(L.T("quickbar_inv_full"));
                return false;
            }

            Live[slot] = null;
            SyncStateFromLive();
            SaveTo(player);
            MarkDirty();
            return true;
        }

        /// <summary>按槽吃：复用原版 ConsumeItem 管道；成功则槽内数量减 1、归零清槽。</summary>
        public static bool Eat(Player player, int slot)
        {
            if (player == null || player.IsDead() || slot < 0 || slot >= FoodQuickbarRules.FoodSlotCount) return false;
            EnsureLoaded(player);

            ItemDrop.ItemData item = Live[slot];
            if (item == null || item.m_stack <= 0)
            {
                DouluoPlugin.ShowMsg(L.F("quickbar_empty", slot + 1));
                return false;
            }

            Inventory inv = player.GetInventory();
            if (inv == null) return false;

            // 真实吃管道：CanConsumeItem 门禁（食物栏满/同食/魂肴过期/冷却/蜜酒互斥）全部保留
            bool ok = player.ConsumeItem(inv, item, true);
            if (!ok) return false;

            item.m_stack--;
            if (item.m_stack <= 0) Live[slot] = null;
            SyncStateFromLive();
            SaveTo(player);
            MarkDirty();
            return true;
        }

        // ---------- 死亡掉落：随背包进墓碑 ----------

        /// <summary>
        /// 死亡掉落口径（施工定，记 Comments）：在 Player.CreateTombStone 之前把快捷栏物品倒回背包，
        /// 使它们与原版背包一起接受统一死亡规则（进墓碑 / DeathKeepInventory 保留 / DeathDeleteItems 删除）。
        /// 背包装不下时按原版溢出语义落到脚下（不静默丢失）。见 FoodQuickbarPatches.PatchFoodQuickbarDeath。
        /// </summary>
        public static void SpillToInventoryOnDeath(Player player)
        {
            if (player == null) return;
            EnsureLoaded(player);

            Inventory inv = player.GetInventory();
            if (inv == null) return;

            for (int i = 0; i < FoodQuickbarRules.TotalSlotCount; i++)
            {
                ItemDrop.ItemData item = Live[i];
                if (item == null || item.m_stack <= 0) continue;
                Live[i] = null;

                if (inv.AddItem(item)) continue;
                // 背包满：落到脚下（原版溢出语义），不静默丢失。
                // 注意 Humanoid.DropItem 要求物品已在背包（先 RemoveItem 再落地），而这里 AddItem 已失败、
                // 物品不在背包中，故改走 ItemDrop.DropItem 静态落地并打 OnPlayerDrop 标记，供复活后拾回。
                Vector3 dropPos = player.transform.position + player.transform.forward + Vector3.up;
                ItemDrop dropped = ItemDrop.DropItem(item, item.m_stack, dropPos, Quaternion.identity);
                if (dropped != null) dropped.OnPlayerDrop();
            }
            SyncStateFromLive();
            SaveTo(player);
            MarkDirty();
        }

        // ---------- 快捷键轮询 ----------

        /// <summary>Update 主循环轮询 FoodQuick1-3（默认 Alt+1/Alt+2/Alt+3）。</summary>
        public static void Tick(Player player, bool typing)
        {
            if (player == null || player.IsDead()) return;
            if (DouluoPlugin.CfgFoodQuickKeys == null) return;
            for (int i = 0; i < DouluoPlugin.CfgFoodQuickKeys.Length && i < FoodQuickbarRules.FoodSlotCount; i++)
            {
                if (ShortcutInput.IsDown(DouluoPlugin.CfgFoodQuickKeys[i], typing))
                {
                    Eat(player, i);
                }
            }
        }

        // ---------- 箭矢区（M6-05）：放入/切箭/取弹接管 ----------

        /// <summary>「箭矢类」判定（宿主侧把 ItemData 喂给 Core 纯规则）。</summary>
        public static bool IsArrowItem(ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null) return false;
            return ArrowQuickbarRules.IsArrowItemType((int)item.m_shared.m_itemType);
        }

        // Humanoid.m_ammoItem（protected）直写：快捷栏箭矢不在背包，原版 EquipItem 会因 ContainsItem 拒绝，
        // 故绕过 EquipItem 直接写入 m_ammoItem 以更新弹药槽显示；射击正确性由 Attack.UseAmmo 补丁独立保证。
        private static readonly System.Reflection.FieldInfo s_humanoidAmmoItemField =
            typeof(Humanoid).GetField("m_ammoItem", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        /// <summary>把 character 的当前弹药直写为 item（供弹药槽显示；失败仅告警不影响射击）。</summary>
        public static void SetEquippedAmmo(Humanoid character, ItemDrop.ItemData item)
        {
            if (character == null) return;
            if (s_humanoidAmmoItemField == null) return;
            try
            {
                s_humanoidAmmoItemField.SetValue(character, item);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[FoodQuickbar] set equipped ammo failed: " + e.Message);
            }
        }

        /// <summary>把一件箭矢物品从背包移入箭矢区（优先合并同型栈，剩余放空槽）。返回是否成功。</summary>
        public static bool MoveInArrowFromInventory(Player player, ItemDrop.ItemData item)
        {
            if (player == null || item == null) return false;
            // M6-13 类别门禁（统一入口）：箭矢格只收 Ammo/AmmoNonEquipable。ArrowSlotStart 为箭矢区代表槽。
            if (!FoodQuickbarRules.CanPlaceInSlot(FoodQuickbarRules.ArrowSlotStart, ItemTypeValue(item), IsQuickbarFood(item)))
            {
                DouluoPlugin.ShowMsg(L.T("quickbar_wrong_category"));
                return false;
            }
            EnsureLoaded(player);

            Inventory inv = player.GetInventory();
            if (inv == null || !inv.ContainsItem(item)) return false;

            int maxStack = (item.m_shared != null) ? Math.Max(1, item.m_shared.m_maxStackSize) : item.m_stack;
            int incoming = item.m_stack;

            // 1) 可合并空间（同型槽）与空槽数预检
            int mergeable = 0;
            for (int s = FoodQuickbarRules.ArrowSlotStart; s < FoodQuickbarRules.TotalSlotCount; s++)
            {
                ItemDrop.ItemData cur = Live[s];
                if (cur == null || cur.m_stack <= 0) continue;
                if (SameArrowStack(cur, item))
                    mergeable += ArrowQuickbarRules.MergeAmount(cur.m_stack, maxStack, incoming);
            }
            int emptySlots = 0;
            for (int s = FoodQuickbarRules.ArrowSlotStart; s < FoodQuickbarRules.TotalSlotCount; s++)
                if (Live[s] == null || Live[s].m_stack <= 0) emptySlots++;

            int leftover = incoming - mergeable;
            if (leftover < 0) leftover = 0;
            if (leftover > 0 && emptySlots == 0)
            {
                DouluoPlugin.ShowMsg(L.T("quickbar_arrow_full"));
                return false;
            }

            // 2) 先合并进同型槽
            int remaining = incoming;
            for (int s = FoodQuickbarRules.ArrowSlotStart; s < FoodQuickbarRules.TotalSlotCount && remaining > 0; s++)
            {
                ItemDrop.ItemData cur = Live[s];
                if (cur == null || cur.m_stack <= 0) continue;
                if (!SameArrowStack(cur, item)) continue;
                int take = ArrowQuickbarRules.MergeAmount(cur.m_stack, maxStack, remaining);
                if (take <= 0) continue;
                cur.m_stack += take;
                remaining -= take;
            }

            // 3) 剩余放第一个空槽（incoming <= maxStack 保证 remaining <= maxStack，单槽足够）
            if (remaining > 0)
            {
                int emptySlot = -1;
                for (int s = FoodQuickbarRules.ArrowSlotStart; s < FoodQuickbarRules.TotalSlotCount; s++)
                {
                    if (Live[s] == null || Live[s].m_stack <= 0) { emptySlot = s; break; }
                }
                if (emptySlot < 0)
                {
                    DouluoPlugin.ShowMsg(L.T("quickbar_arrow_full"));
                    return false;
                }
                if (remaining == incoming)
                    Live[emptySlot] = item; // 未发生合并：整件直移
                else
                    Live[emptySlot] = CloneWithStack(item, remaining);
            }

            // 4) 从背包移除整件（合并/搬移完成后统一移除）
            inv.RemoveItem(item);
            SyncStateFromLive();
            SaveTo(player);
            MarkDirty();
            return true;
        }

        /// <summary>Alt+4/Alt+5/Alt+6 切箭（默认键位）：选中该槽箭栈为当前取弹来源（记录选择 + 若有匹配武器立即 equip）。</summary>
        public static void SwitchArrowToSlot(Player player, int slot)
        {
            if (player == null || player.IsDead()) return;
            EnsureLoaded(player);
            if (!ArrowQuickbarRules.IsArrowSlot(slot)) return;

            ItemDrop.ItemData item = Live[slot];
            bool hasArrow = item != null && item.m_stack > 0 && item.m_shared != null;
            if (!hasArrow)
            {
                DouluoPlugin.ShowMsg(L.F("quickbar_arrow_empty", slot - FoodQuickbarRules.ArrowSlotStart + 1));
                return;
            }

            // 选择总是记录（即使当前武器不匹配，换对武器后即生效）
            s_selectedArrowSlot = slot;

            ItemDrop.ItemData weapon = player.GetCurrentWeapon();
            string weaponAmmoType = (weapon != null && weapon.m_shared != null) ? (weapon.m_shared.m_ammoType ?? "") : "";
            ArrowSwitchDecision decision = ArrowQuickbarRules.ResolveSwitch(true, weaponAmmoType, item.m_shared.m_ammoType ?? "");
            switch (decision)
            {
                case ArrowSwitchDecision.Switch:
                    SetEquippedAmmo(player, item);
                    DouluoPlugin.ShowMsg(L.F("quickbar_arrow_switch", ArrowItemName(item)));
                    break;
                case ArrowSwitchDecision.NoAmmoType:
                    DouluoPlugin.ShowMsg(L.T("quickbar_arrow_no_weapon"));
                    break;
                case ArrowSwitchDecision.TypeMismatch:
                    DouluoPlugin.ShowMsg(L.T("quickbar_arrow_type_mismatch"));
                    break;
            }
            MarkDirty();
        }

        /// <summary>选中槽箭矢是否可充当 weapon 的当前弹药（类型匹配且未耗尽）。</summary>
        public static bool HasSelectedAmmoFor(ItemDrop.ItemData weapon)
        {
            if (s_selectedArrowSlot < FoodQuickbarRules.ArrowSlotStart || s_selectedArrowSlot >= FoodQuickbarRules.TotalSlotCount) return false;
            ItemDrop.ItemData item = Live[s_selectedArrowSlot];
            if (item == null || item.m_stack <= 0 || item.m_shared == null) return false;
            string weaponAmmoType = (weapon != null && weapon.m_shared != null) ? (weapon.m_shared.m_ammoType ?? "") : "";
            return ArrowQuickbarRules.AmmoTypeMatches(weaponAmmoType, item.m_shared.m_ammoType ?? "");
        }

        /// <summary>只读取出选中槽箭矢（不扣减），供 EquipAmmoItem 覆盖 m_ammoItem。</summary>
        public static bool TryGetSelectedAmmo(ItemDrop.ItemData weapon, out ItemDrop.ItemData ammoItem)
        {
            ammoItem = null;
            if (!HasSelectedAmmoFor(weapon)) return false;
            ammoItem = Live[s_selectedArrowSlot];
            return true;
        }

        /// <summary>射出一支选中槽箭矢：扣减快捷栏箭栈 1，返回该箭矢（供 Attack.m_ammoItem 弹道统计）。</summary>
        public static bool ConsumeSelectedAmmo(ItemDrop.ItemData weapon, out ItemDrop.ItemData ammoItem)
        {
            ammoItem = null;
            if (!HasSelectedAmmoFor(weapon)) return false;

            ItemDrop.ItemData item = Live[s_selectedArrowSlot];
            item.m_stack--;
            ammoItem = item;
            if (item.m_stack <= 0)
            {
                Live[s_selectedArrowSlot] = null;
                s_selectedArrowSlot = -1;
                if (Player.m_localPlayer != null) SetEquippedAmmo(Player.m_localPlayer, null);
            }
            SyncStateFromLive();
            if (Player.m_localPlayer != null) SaveTo(Player.m_localPlayer);
            MarkDirty();
            return true;
        }

        /// <summary>Update 主循环轮询 ArrowQuick1-3（默认 Alt+4/Alt+5/Alt+6）。</summary>
        public static void TickArrow(Player player, bool typing)
        {
            if (player == null || player.IsDead()) return;
            if (DouluoPlugin.CfgArrowQuickKeys == null) return;
            for (int i = 0; i < DouluoPlugin.CfgArrowQuickKeys.Length && i < FoodQuickbarRules.ArrowSlotCount; i++)
            {
                if (ShortcutInput.IsDown(DouluoPlugin.CfgArrowQuickKeys[i], typing))
                {
                    SwitchArrowToSlot(player, FoodQuickbarRules.ArrowSlotStart + i);
                }
            }
        }

        private static bool SameArrowStack(ItemDrop.ItemData a, ItemDrop.ItemData b)
        {
            if (a == null || b == null) return false;
            string pa = a.m_dropPrefab != null ? a.m_dropPrefab.name : "";
            string pb = b.m_dropPrefab != null ? b.m_dropPrefab.name : "";
            return ArrowQuickbarRules.SameStack(pa, a.m_quality, a.m_worldLevel, pb, b.m_quality, b.m_worldLevel);
        }

        private static ItemDrop.ItemData CloneWithStack(ItemDrop.ItemData src, int stack)
        {
            ItemDrop.ItemData clone = src.Clone();
            clone.m_stack = Math.Max(1, stack);
            return clone;
        }

        private static string ArrowItemName(ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null) return "";
            string name = item.m_shared.m_name ?? "";
            try
            {
                var loc = Localization.instance;
                if (loc != null)
                {
                    string localized = loc.Localize(name);
                    if (!string.IsNullOrEmpty(localized)) name = localized;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[FoodQuickbar] localize arrow name failed: " + e.Message);
            }
            return name;
        }

        private static void MarkDirty()
        {
            if (CraftingTabHost.Instance != null) CraftingTabHost.Instance.MarkDirty();
        }

        // ---------- ItemData ↔ 快照 ----------

        private static FoodQuickbarSlotData ToSlotData(ItemDrop.ItemData item)
        {
            if (item == null) return null;
            return new FoodQuickbarSlotData
            {
                Prefab = item.m_dropPrefab != null ? item.m_dropPrefab.name : "",
                Stack = Math.Max(1, item.m_stack),
                Quality = Math.Max(1, item.m_quality),
                Variant = item.m_variant,
                CrafterID = item.m_crafterID,
                CrafterName = item.m_crafterName ?? "",
                WorldLevel = Math.Max(0, item.m_worldLevel),
                CustomData = (item.m_customData != null && item.m_customData.Count > 0)
                    ? new Dictionary<string, string>(item.m_customData, StringComparer.OrdinalIgnoreCase)
                    : null,
            };
        }

        private static ItemDrop.ItemData ToItemData(FoodQuickbarSlotData data)
        {
            if (data == null || data.IsEmpty) return null;

            GameObject go = SoulFoodRuntime.GetFoodPrefab(data.Prefab);
            if (go == null)
            {
                DouluoPlugin.Log.LogWarning("[FoodQuickbar] prefab not found on load: " + (data.Prefab ?? ""));
                return null;
            }
            ItemDrop drop = go.GetComponent<ItemDrop>();
            if (drop == null || drop.m_itemData == null)
            {
                DouluoPlugin.Log.LogWarning("[FoodQuickbar] missing ItemDrop for prefab: " + (data.Prefab ?? ""));
                return null;
            }

            ItemDrop.ItemData item = drop.m_itemData.Clone();
            item.m_dropPrefab = go;
            item.m_stack = Math.Max(1, data.Stack);
            item.m_quality = Math.Max(1, data.Quality);
            item.m_variant = data.Variant;
            item.m_crafterID = data.CrafterID;
            item.m_crafterName = data.CrafterName ?? "";
            item.m_worldLevel = Math.Max(0, data.WorldLevel);
            item.m_customData = (data.CustomData != null && data.CustomData.Count > 0)
                ? new Dictionary<string, string>(data.CustomData, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>();

            // 魂肴：重建私有 shared 数据（等级/年份/tier 刻回；缺时间戳由 EvaluateExpiry 保守判过期）
            SoulFoodRuntime.PrepareSoulFoodInstance(item, stampMissingTimestamp: false);
            return item;
        }
    }
}
