using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace DouluoDalu
{
    public static class SoulBone
    {
        public static readonly string[] Slots = SoulBoneRules.Slots;
        public static readonly string[] SlotNames = SoulBoneRules.SlotNames;

        public static string SlotName(string slot)
        {
            return SoulBoneRules.SlotName(slot);
        }

        // 剥离后的同部位冷却（魂骨不可随意拆卸：剥离后 5 秒内不能再装，并附带超重）
        private static readonly Dictionary<string, float> s_slotReady = new Dictionary<string, float>();

        // 三率非有限值一次性告警标记（年份 issue03① 拍板）：Core 会把 NaN/±Inf 洗白回该档出厂默认，
        // 但「服主配置没生效」必须可见；每会话只告警一次，避免每次掉落刷日志。
        private static bool s_boneRateNonFiniteWarned;

        private static void WarnNonFiniteBoneRatesOnce(float rate10k, float rate100k, float rateBeastKing)
        {
            if (s_boneRateNonFiniteWarned) return;
            string bad = "";
            if (float.IsNaN(rate10k) || float.IsInfinity(rate10k)) bad += " 万年掉落率";
            if (float.IsNaN(rate100k) || float.IsInfinity(rate100k)) bad += " 十万年掉落率";
            if (float.IsNaN(rateBeastKing) || float.IsInfinity(rateBeastKing)) bad += " 魂兽王掉落率";
            if (bad.Length == 0) return;
            s_boneRateNonFiniteWarned = true;
            DouluoPlugin.Log.LogWarning("[Bone] 魂骨掉落率配置含非有限值（NaN/Inf）：" + bad
                + " → 已回落该档出厂默认值，请修正 cfg（[魂骨] 节）后重启生效");
        }

        public static float SlotCooldown(string slot)
        {
            float t;
            if (s_slotReady.TryGetValue(slot, out t)) return Mathf.Max(0f, t - Time.time);
            return 0f;
        }

        public static void ClearCooldowns() { s_slotReady.Clear(); }

        public static float SlotHp(string slot) { return SoulBoneRules.SlotHp(slot); }
        public static float SlotDmg(string slot) { return SoulBoneRules.SlotDmg(slot); }
        public static List<BoneEntry> Parse(string csv) { return SoulBoneRules.Parse(csv); }
        public static string Save(List<BoneEntry> list) { return SoulBoneRules.Save(list); }
        public static BoneEntry Get(List<BoneEntry> list, string slot) { return SoulBoneRules.Get(list, slot); }
        public static float TotalHp(List<BoneEntry> list) { return SoulBoneRules.TotalHp(list); }
        public static float TotalDmg(List<BoneEntry> list) { return SoulBoneRules.TotalDmg(list); }

        // 吸收：槽位为空或新骨年份更高则替换
        public static string Absorb(SoulState soul, string slot, int year, string affix, string source = "", string passive = "")
        {
            if (soul == null) return "";
            if (soul.IsReadOnly) return "只读保护模式：当前存档版本过高，无法融合魂骨，请先升级 Mod";
            float cd = SlotCooldown(slot);
            if (cd > 0f) return L.F("fuse_lock", SlotName(slot), cd.ToString("0.0"));
            var list = Parse(soul.Bones);
            var old = Get(list, slot);
            if (old != null && old.Year >= year) return L.F("fuse_stronger", SlotName(slot), old.Year);
            if (old != null) list.Remove(old);
            var b = new BoneEntry();
            b.Slot = slot;
            b.Year = year;
            b.Affix = affix;
            // 装备态带上来源 token（同源 3 件套判据）与自带被动 skill_id（2026-12-30 拍板）。
            // 空串 = 无（旧物品 / 调试生成的骨），序列化时空列不落盘 ⇒ 旧格式不变。
            b.Source = source ?? "";
            b.Passive = passive ?? "";
            list.Add(b);
            soul.Bones = Save(list);
            soul.Save();
            string sp = BoneSpecial.DisplayCsv(affix, year);
            return L.F("fuse_done", SlotName(slot), year, b.HpPct.ToString("0"), b.DmgPct.ToString("0"), (sp.Length > 0 ? "，" + sp : ""));
        }

        public static bool Unequip(SoulState soul, string slot)
        {
            string ignored;
            return Unequip(soul, slot, out ignored);
        }

        // 剥离魂骨：魂骨必须以完整物品形式退回背包（Bug #1）
        // 前置检查：只读保护 / 槽位存在 / 本地玩家与背包可用 / inv.HaveEmptySlot()
        // 背包满时直接拦截：不删 soul.Bones、不施加 5 秒锁定、不施加 5 秒超重
        public static bool Unequip(SoulState soul, string slot, out string msg)
        {
            msg = "";
            Player p = Player.m_localPlayer;
            Inventory inv = null;
            try
            {
                if (p != null) inv = p.GetInventory();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Bone] get inventory failed: " + e.Message);
            }

            var list = soul != null ? Parse(soul.Bones) : new List<BoneEntry>();
            var b = string.IsNullOrEmpty(slot) ? null : Get(list, slot);

            var req = new BoneStripRequest();
            req.HasSoul = soul != null;
            req.ReadOnly = soul != null && soul.IsReadOnly;
            req.SlotOccupied = b != null;
            req.HasInventory = inv != null;
            req.HaveEmptySlot = inv != null && inv.HaveEmptySlot();

            var outcome = BoneStripRules.Evaluate(req);
            if (outcome != BoneStripOutcome.Proceed)
            {
                msg = BoneStripRules.Message(outcome, SlotName(slot));
                return false;
            }

            // 退包事务：Stored 之前绝不改动 soul.Bones
            var tx = new BoneStripTransaction();
            tx.Begin(b.Slot, b.Year, b.Affix);

            ItemDrop.ItemData returned = null;
            // 退包保留来源 token 与自带被动（2026-12-30）：不保留的话剥离再装就把同源 3 件套 / 自带被动弄丢
            try { returned = BuildBoneItem(b.Slot, b.Year, b.Affix, b.Source ?? "", b.Passive ?? ""); }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Bone] build returned bone failed: " + e.Message);
            }
            if (returned == null)
            {
                tx.Abort();
                msg = BoneStripRules.AbortMessage();
                return false;
            }
            tx.MarkItemReady();

            bool stored = false;
            try { stored = inv.AddItem(returned); }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Bone] return bone to bag failed: " + e.Message);
                stored = false;
            }
            if (!stored)
            {
                // 双重防线：退包失败 => 魂骨仍留在槽位（不删 / 不扔地 / 无锁定 / 无超重）
                tx.Abort();
                DouluoPlugin.Log.LogWarning("[Bone] strip aborted: AddItem returned false, slot kept = " + b.Slot);
                msg = L.T("strip_no_space");
                return false;
            }
            if (!tx.MarkStored() || !tx.CanRemoveEquipped)
            {
                tx.Abort();
                msg = BoneStripRules.AbortMessage();
                return false;
            }

            // 只有退包物品确实进了背包，才清除槽位
            list.Remove(b);
            soul.Bones = Save(list);
            soul.Save();
            soul.RefreshBoneBonus();
            tx.MarkEquippedRemoved();

            float lockSec = DouluoPlugin.CfgBoneLock != null ? DouluoPlugin.CfgBoneLock.Value : 5f;
            float heavySec = DouluoPlugin.CfgBoneOverweight != null ? DouluoPlugin.CfgBoneOverweight.Value : 5f;
            if (tx.ShouldApplyPenalty)
            {
                s_slotReady[slot] = Time.time + lockSec;
                SkillSystem.ApplyOverweight(p, heavySec);
            }
            msg = BoneStripRules.SuccessMessage(SlotName(slot), b.Year);
            return true;
        }

        // 构造一个完整可用的魂骨物品（退包 / 掉落共用）：customData + 名称 + 图标 + 堆叠 + 预制体
        public static ItemDrop.ItemData BuildBoneItem(string slot, int year, string affix, string source)
        {
            return BuildBoneItem(slot, year, affix, source, "");
        }

        // 5 参重载：多带「自带被动 skill_id」（dd_bone_passive，2026-12-30）。4 参签名保留不动（旧调用点/源码锁零改动）。
        public static ItemDrop.ItemData BuildBoneItem(string slot, int year, string affix, string source, string passive)
        {
            var prefab = JotunnItems.GetPrefab(true);
            if (prefab == null) return null;
            var drop = prefab.GetComponent<ItemDrop>();
            if (drop == null || drop.m_itemData == null) return null;
            var data = drop.m_itemData.Clone();
            if (data.m_customData == null) data.m_customData = new Dictionary<string, string>();
            SoulSaveCodec.WriteBoneItemData(data.m_customData, slot, year, affix, source, passive);
            data.m_dropPrefab = prefab;
            data.m_stack = 1;
            data.m_quality = 1;
            // 视觉定制（名字 + 部位图标）走与载入链同一单源（跨重登视觉回模板修复）；
            // 顺序不可颠倒：单源函数读 customData 出名字，数据未写就会静默早退不重建。
            TryRebuildItemVisual(data);
            return data;
        }

        // ---------- 视觉重建单源（「魂骨跨重登视觉回模板」修复） ----------

        /// <summary>
        /// 魂骨物品视觉重建单源：读 customData 的 dd_bone / dd_bone_year / dd_bone_affix 重建 m_name / m_icons。
        /// 生成点（BuildBoneItem / DropBone / dd_bone）与载入点（Inventory.Load postfix / ItemDrop.Load postfix /
        /// 读档暂存重放落位）共用本函数，禁另写一份名字/图标拼装。魂骨无 3D 本体视觉，范围只名字 + 部位图标。
        /// 幂等：当前名字已等于目标名则整套跳过（名字匹配 ⇒ 已走过一次重建，不等于视觉全部成功，见下方图标失败后果）。
        /// 旧档无 dd_bone 键 / 未来 schema / 年份键缺失或非法一律原样返回：不重建、不报错、不撒谎。
        /// 图标失败（极端：程序化回退也抛）只丢图标分支，名字照常保留。失真后果（如实登记，不改行为）：名字既已写下，幂等门会短路后续一切载入，图标永久停留模板 bone_generic 不自愈（与环同族口径）。
        /// </summary>
        public static bool TryRebuildItemVisual(ItemDrop.ItemData item)
        {
            if (item == null || item.m_customData == null || item.m_shared == null) return false;
            BoneItemSaveData boneData;
            if (!SoulSaveCodec.TryReadBoneItemData(item.m_customData, out boneData)) return false;
            if (boneData.IsFutureSchema) return false;
            // 关键差异（勿照抄魂环）：魂骨 codec 缺年份键 / 非数字 / <=0 一律静默回落 10000，
            // 直接按读出的 Year 重建会把「10000年」这个假年份显示给玩家；故先确认存档里真有可用年份值。
            if (!BoneVisualRules.HasUsableYearKey(item.m_customData)) return false;
            if (!BoneVisualRules.NeedsNameRebuild(item.m_shared.m_name, boneData.Slot, boneData.Year, boneData.Affix)) return false;

            ItemDrop.ItemData.SharedData sd;
            try
            {
                sd = SkillSystem.CloneByFields(item.m_shared);
                sd.m_name = BoneVisualRules.DisplayName(boneData.Slot, boneData.Year, boneData.Affix);
                sd.m_teleportable = true;
                sd.m_maxStackSize = 1;
                item.m_shared = sd;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Bone] visual rebuild clone failed: " + e.Message);
                return false;
            }

            try
            {
                sd.m_icons = new Sprite[] { ProcAssets.Resolve(IconKeyRules.BoneIconKey(boneData.Slot), () => ProcAssets.CreateIcon(true, ProcAssets.BoneColor(boneData.Slot))) };
            }
            catch (Exception ie)
            {
                DouluoPlugin.Log.LogWarning("[Bone] visual rebuild icon failed: " + ie.Message);
            }
            return true;
        }

        /// <summary>遍历背包/容器全部条目重建魂骨视觉（Inventory.Load postfix 调用），返回重建件数。</summary>
        /// <remarks>
        /// 独立遍历函数（不塞进 SoulRing.RebuildInventoryVisuals 的同一循环）：那份环循环体被
        /// tests/RingVisualRebuildTests.cs 以全表达式锁钉死，共用循环必然破锁。
        /// </remarks>
        public static int RebuildInventoryVisuals(Inventory inv)
        {
            if (inv == null) return 0;
            int rebuilt = 0;
            try
            {
                var items = inv.GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] != null && IsBoneItem(items[i]) && TryRebuildItemVisual(items[i])) rebuilt++;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Bone] inventory visual rebuild failed: " + e.Message);
            }
            return rebuilt;
        }

        /// <summary>
        /// 地面魂骨视觉重建（ItemDrop.Load postfix 调用）：每帧悬停都会进 Load，故哨兵 + 名字匹配双早退；
        /// 非魂骨条目在确认 dd_bone 键之前零成本返回。魂骨无本体网格/材质，重建范围只有名字 + 部位图标。
        /// </summary>
        public static void TryRebuildGroundVisual(ItemDrop drop)
        {
            if (drop == null || drop.m_itemData == null) return;
            if (drop.GetComponent<DdBoneGroundVisualApplied>() != null) return;
            if (!IsBoneItem(drop.m_itemData)) return;
            bool rebuilt = TryRebuildItemVisual(drop.m_itemData);
            drop.gameObject.AddComponent<DdBoneGroundVisualApplied>();
            if (rebuilt) DouluoPlugin.Log.LogInfo("[Bone] ground bone visual rebuilt slot=" + ItemSlot(drop.m_itemData));
        }


        // ---------- 魂骨融合（从背包把魂骨植入对应部位） ----------

        public static bool IsBoneItem(ItemDrop.ItemData it)
        {
            if (it == null || it.m_customData == null) return false;
            BoneItemSaveData boneData;
            return SoulSaveCodec.TryReadBoneItemData(it.m_customData, out boneData);
        }

        public static string ItemSlot(ItemDrop.ItemData it)
        {
            if (it == null || it.m_customData == null) return null;
            BoneItemSaveData boneData;
            return SoulSaveCodec.TryReadBoneItemData(it.m_customData, out boneData) ? boneData.Slot : null;
        }

        public static string DisplayName(ItemDrop.ItemData it)
        {
            if (it == null || it.m_customData == null) return "魂骨";
            string slot = ItemSlot(it);
            int year = ItemYear(it);
            string sp = ItemAffix(it);
            return BoneVisualRules.DisplayName(slot, year, sp);
        }

        public static string ItemAffix(ItemDrop.ItemData it)
        {
            if (it == null || it.m_customData == null) return "";
            BoneItemSaveData boneData;
            return SoulSaveCodec.TryReadBoneItemData(it.m_customData, out boneData) ? boneData.Affix : "";
        }

        public static string ItemSource(ItemDrop.ItemData it)
        {
            if (it == null || it.m_customData == null) return "";
            BoneItemSaveData boneData;
            return SoulSaveCodec.TryReadBoneItemData(it.m_customData, out boneData) ? boneData.Source : "";
        }

        /// <summary>魂骨物品自带被动 skill_id（2026-12-30：dd_bone_passive；无则空串）。</summary>
        public static string ItemPassive(ItemDrop.ItemData it)
        {
            if (it == null || it.m_customData == null) return "";
            BoneItemSaveData boneData;
            return SoulSaveCodec.TryReadBoneItemData(it.m_customData, out boneData) ? boneData.Passive : "";
        }

        public static string ItemSpecialText(ItemDrop.ItemData it)
        {
            if (it == null) return "";
            return BoneSpecial.DisplayCsv(ItemAffix(it), ItemYear(it));
        }

        public static int ItemYear(ItemDrop.ItemData it)
        {
            if (it == null || it.m_customData == null) return 0;
            BoneItemSaveData boneData;
            return SoulSaveCodec.TryReadBoneItemData(it.m_customData, out boneData) ? boneData.Year : 0;
        }

        // 背包里指定部位的魂骨（按年份从高到低）
        public static List<ItemDrop.ItemData> InventoryBones(Player p, string slot)
        {
            var list = new List<ItemDrop.ItemData>();
            try
            {
                if (p == null) return list;
                var items = p.GetInventory().GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (!IsBoneItem(it)) continue;
                    if (!string.IsNullOrEmpty(slot) && ItemSlot(it) != slot) continue;
                    list.Add(it);
                }
                list.Sort(delegate (ItemDrop.ItemData a, ItemDrop.ItemData b) { return ItemYear(b).CompareTo(ItemYear(a)); });
            }
            catch { }
            return list;
        }

        // 把某个部位最好的魂骨融合进槽位；返回融合后的年份（0=没融合）
        public static int RegisterSlot(Player p, SoulState soul, string slot, out string msg)
        {
            msg = "";
            if (p == null || soul == null) return 0;
            var list = InventoryBones(p, slot);
            if (list.Count == 0) { msg = "背包里没有" + SlotName(slot); return 0; }
            var item = list[0];
            int year = ItemYear(item);
            string absorbMsg;
            bool ok = SkillSystem.AbsorbBone(soul, item, out absorbMsg);
            msg = absorbMsg;
            if (!ok) return 0;
            soul.RefreshBoneBonus();
            return year;
        }

        // 一键融合：每个部位都取背包里最好的一颗；返回成功融合的件数
        public static int RegisterAll(Player p, SoulState soul, out string msg)
        {
            msg = "";
            int n = 0;
            var parts = new List<string>();
            if (p == null || soul == null) return 0;
            for (int i = 0; i < Slots.Length; i++)
            {
                string m;
                int y = RegisterSlot(p, soul, Slots[i], out m);
                if (y > 0) { n++; parts.Add(SlotNames[i] + " +" + y); }
            }
            msg = n > 0 ? ("融合 " + n + " 件：" + string.Join("，", parts.ToArray())) : "没有可融合的魂骨";
            return n;
        }

        public static List<string> DisplayRows(SoulState soul)
        {
            var rows = new List<string>();
            var list = Parse(soul.Bones);
            for (int i = 0; i < Slots.Length; i++)
            {
                var b = Get(list, Slots[i]);
                if (b == null) rows.Add(SlotNames[i] + "：空");
                else rows.Add(SlotNames[i] + "：" + b.Year + " 年  生命+" + b.HpPct.ToString("0") + "%  伤害+" + b.DmgPct.ToString("0") + "%");
            }
            rows.Add("合计：生命+" + TotalHp(list).ToString("0") + "%  伤害+" + TotalDmg(list).ToString("0") + "%");
            return rows;
        }

        public static void DropBone(int year, Vector3 pos)
        {
            DropBone(year, pos, "");
        }

        // 旧重载链零改动（二参/三参调试入口语义 = 无精英上下文：elite=false、affixCount=0 ⇒ 只吃年份档）。
        // 新增 elite/affixCount 可选参供击杀结算传真实精英/有效词缀数（魂兽王档）；掉落物初始化一行不改。
        // lateBiome（2026-12-30 拍板）：灰烬之地 / 极北之地 覆盖年份档（普通怪 3% / 精英 100%），
        // 由调用方用 RingContainerRules.IsLateBiomeKey(info.BiomeKey) 判好再传。
        public static void DropBone(int year, Vector3 pos, string monsterName, long ownerPeerId = 0L, string ownerName = "",
            bool elite = false, int affixCount = 0, bool lateBiome = false)
        {
            try
            {
                // 三率出厂默认单源在 RingContainerRules（Core）：本处只做「cfg 有值取 cfg，否则取默认」，
                // 禁再写 0.03f/1.0f/0.10f 字面量（年份 issue03①：回落值与默认参同源派生）。
                float rate10k = DouluoPlugin.CfgBoneDropRate10k != null ? DouluoPlugin.CfgBoneDropRate10k.Value : RingContainerRules.BoneDropRate10kDefault;
                float rate100k = DouluoPlugin.CfgBoneDropRate100k != null ? DouluoPlugin.CfgBoneDropRate100k.Value : RingContainerRules.BoneDropRate100kDefault;
                float rateBeastKing = DouluoPlugin.CfgBoneDropRateBeastKing != null ? DouluoPlugin.CfgBoneDropRateBeastKing.Value : RingContainerRules.BoneDropRateBeastKingDefault;
                // 非有限值会被 Core 洗白回该档出厂默认，但服主必须知道自己的配置没生效（每会话只告警一次，防刷日志）
                WarnNonFiniteBoneRatesOnce(rate10k, rate100k, rateBeastKing);
                if (!RingContainerRules.ShouldDropBone(year, elite, affixCount, UnityEngine.Random.value,
                        rate10k, rate100k, rateBeastKing, lateBiome)) return;
                var prefab = JotunnItems.GetPrefab(true);
                if (prefab == null) return;
                var drop = prefab.GetComponent<ItemDrop>();
                var data = drop.m_itemData.Clone();
                string slot = Slots[UnityEngine.Random.Range(0, Slots.Length)];
                string special = BoneSpecial.Roll(monsterName, year);
                // 自带被动（2026-12-30 拍板）：每次掉魂骨不论年份都有 5% 概率自带 1 条被动，从全被动池随机抽。
                // 掷骰/池子判据单源在 Core（BonePassiveRules.RollPassive / EligiblePool），随机下标由宿主取。
                string passive = "";
                if (BonePassiveRules.RollPassive(UnityEngine.Random.value))
                {
                    var pool = BonePassiveRules.EligiblePool(PassiveRuntime.AllPassiveRows(), "");
                    if (pool.Count > 0)
                        passive = BonePassiveRules.PickFromPool(pool, UnityEngine.Random.Range(0, pool.Count)).SkillId;
                }
                // 顺序修正（原实现先定制后写数据）：单源读 customData 出名字，必须先写数据再重建，
                // 写反则单源读不到槽位/年份直接早退 = 玩家拿到「魂骨」模板名（静默不重建）。
                SoulSaveCodec.WriteBoneItemData(data.m_customData, slot, year, special, monsterName, passive);
                data.m_dropPrefab = prefab;
                data.m_stack = 1;
                TryRebuildItemVisual(data);
                var dropped = ItemDrop.DropItem(data, 1, pos, Quaternion.identity);
                if (dropped != null)
                {
                    SoulRing.InitLootZdo(dropped, ownerPeerId, ownerName);
                    DouluoPlugin.Log.LogInfo("[Coop] Drop unique soul bone slot=" + slot + " year=" + year + " owner=" + ownerPeerId
                        + (passive.Length > 0 ? " passive=" + passive : ""));
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Bone] DropBone failed: " + e.Message); }
        }

        // 已融合魂骨的特殊增益汇总（HUD/面板用）
        public static string SpecialSummary(SoulState soul)
        {
            if (soul == null) return "";
            var list = Parse(soul.Bones);
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                if (b == null || string.IsNullOrEmpty(b.Affix)) continue;
                string s = BoneSpecial.DisplayCsv(b.Affix, b.Year);
                if (s.Length == 0) continue;
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append(s);
            }
            return sb.ToString();
        }
    }

    // 地面魂骨「已重建视觉」哨兵：跨重登重建只需一次；悬停每帧都会调 ItemDrop.Load，靠它零成本早退。
    // 与魂环 DdGroundRingVisualApplied 同范式但独立类型（魂骨无本体分支，不共享环的生命周期语义）。
    public sealed class DdBoneGroundVisualApplied : MonoBehaviour { }
}
