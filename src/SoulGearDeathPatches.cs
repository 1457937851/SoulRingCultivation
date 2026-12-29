using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // m8-souldeath「器武魂死亡彻底消失」的原版挂点（尘 2026-12-01 拍板；判定单源在 Core/SoulGearDeathRules）。
    //
    // R1 返工的架构原则（两轴打回的根因）：**判据必须带来源**。
    //   上一版把守卫挂在 Inventory 私有 5 参 AddItem 上，并用「调用瞬间 own.ContainsItem(item)」当放行判据，
    //   在原版两条 remove-first / 新建克隆路径上恒假：
    //     - 读档 Inventory.Load(:845-866) → AddItem(prefabHash,itemData,bool)(:956) → 13/14 参(:1051)
    //       → :1085 调同一个 5 参重载（入包是**新建克隆**，Clear() 在前）⇒ 每次进世界武魂装备全被拦丢；
    //     - 背包内占用格交换 InventoryGrid.DropItem(:572-587)：先 fromInventory.RemoveItem(item)(:581)
    //       再把 item 搬回新格(:583→5 参) ⇒ 源已删、目标未加 ⇒ 凭空销毁且 GUI 报成功。
    //   所以本文件**不再 patch 任何 AddItem 重载**（5 参/3 参/13 参全不碰 ⇒ 读档零覆盖），
    //   守卫一律落在「带来源显式入参」或「赶在 remove-first 之前」的语义入口：
    //     ① InventoryGrid.DropItem Prefix        —— 拖放（同包/跨包两个方向），先于原版 :581 RemoveItem
    //     ② Inventory.MoveItemToThis(from,item)  —— 点击移动（InventoryGui.cs:976 取回 / :980 存柜）
    //     ③ Inventory.MoveItemToThis(from,item,amount,x,y) —— 槽级移动（InventoryGrid.cs:582/583/586）
    //     ④ Inventory.MoveAll Prefix/Postfix     —— 一键全取 / 整包搬运：把被拦件暂存后归还来源，其余照常
    //     ⑤ ItemDrop.Interact Prefix             —— 地面 E 键拾取
    //     ⑥ Humanoid.Pickup Prefix               —— 地面自动拾取（早于原版 AddItem，避免再叠 $msg_noroom）
    //     ⑦ Player.OnDeath Prefix                —— G1 死亡即销毁
    //
    // 最高不变量：除 G1 死亡销毁与玩家主动收起外，任何路径都不得静默销毁武魂物品；被拦件必须留在来源。
    public static class SoulGearDeathPatches
    {
        // 提示节流：单源。自动拾取每 FixedUpdate 重试、拖拽每帧可能重入，逐帧 ShowMsg 会灌满 MessageHud。
        // 两类文案各自计一个时间戳，避免「取回」提示把「存柜」提示压掉（反之亦然）。
        private static float s_lastIntakeAt = -99f;
        private static float s_lastContainerAt = -99f;
        private const float NoticeInterval = 1.5f;

        // R3-3 兜底写回：双失败分支反射写回来源 m_inventory（ItemDrop.DropItem 会被 PatchSoulDrop 拦，无干净落地路径）。
        private static readonly System.Reflection.FieldInfo s_inventoryField;
        private static readonly System.Reflection.MethodInfo s_inventoryChanged;

        // ADVISORY-1：反射探测放进显式 static ctor 并 try/catch——GetMethod 未来出重载会 AmbiguousMatchException，
        // 若走字段内联初始化会变 TypeInitializationException 连锁 fail-open 且无定位线索。失败置 null，
        // ForceRestoreToSource 走「兜底禁用」日志分支，不抛。
        static SoulGearDeathPatches()
        {
            try
            {
                s_inventoryField = typeof(Inventory).GetField("m_inventory",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                s_inventoryChanged = typeof(Inventory).GetMethod("Changed",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (s_inventoryField == null || s_inventoryChanged == null)
                {
                    if (DouluoPlugin.Log != null)
                        DouluoPlugin.Log.LogWarning("[SoulDeath] 反射目标缺失 m_inventory/Changed，兜底写回已禁用");
                }
            }
            catch (Exception e)
            {
                s_inventoryField = null;
                s_inventoryChanged = null;
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[SoulDeath] 反射目标探测失败 m_inventory/Changed，兜底写回已禁用: " + e.Message);
            }
        }

        /// <summary>把所有提示路径收口到这里：按裁决选本地化键 + 单源节流。</summary>
        internal static void NotifyMoveVerdict(SoulGearDeathRules.GearMoveVerdict verdict)
        {
            if (verdict == SoulGearDeathRules.GearMoveVerdict.Allow) return;
            float now = Time.time;
            if (verdict == SoulGearDeathRules.GearMoveVerdict.DenyIntake)
            {
                if (now - s_lastIntakeAt < NoticeInterval) return;
                s_lastIntakeAt = now;
                DouluoPlugin.ShowMsg(L.T("soulbound_death_gone"));
                return;
            }
            if (now - s_lastContainerAt < NoticeInterval) return;
            s_lastContainerAt = now;
            DouluoPlugin.ShowMsg(L.T("soulbound_no_move"));
        }

        /// <summary>该背包是否是本机玩家的背包（多人语义：远端玩家的搬运在其自己客户端执行，本客户端只管本机）。</summary>
        internal static bool IsLocalPlayerInventory(Inventory inv)
        {
            if (inv == null) return false;
            var p = Player.m_localPlayer;
            if (p == null) return false;
            return ReferenceEquals(inv, p.GetInventory());
        }

        /// <summary>统一裁决入口：把三个显式上下文折成 Core 规则，宿主只关心「拦不拦 + 提示哪条」。</summary>
        internal static SoulGearDeathRules.GearMoveVerdict VerdictFor(ItemDrop.ItemData item, Inventory source, Inventory dest)
        {
            var verdict = SoulGearDeathRules.EvaluateGearMove(
                SkillSystem.IsSoulboundItem(item),
                ReferenceEquals(source, dest),
                IsLocalPlayerInventory(source),
                IsLocalPlayerInventory(dest));
            return verdict;
        }

        /// <summary>
        /// 拖放裁决（R2 N1）：除了被拖件，还要看目标格上的**占位件**。
        /// 原版交换分支 InventoryGrid.cs:579 成立时，:581 先把被拖件从来源删掉、:582 再把占位件搬回被拖件的
        /// 原格（方向 dest → from）、:583 才把被拖件放进目标格。若只看被拖件，就会出现
        /// 「被拖件已删 + 占位件被槽级守卫拦留原地 ⇒ 普通物品凭空销毁」。所以交换分支必须两件一起裁，
        /// 且整体 return false 必须**早于 :581**——这就是本 Prefix 存在的理由。
        /// 同包（from==dest）交换不查占位件：那是随身整理（B2 修复依赖它放行）。
        /// </summary>
        internal static SoulGearDeathRules.GearMoveVerdict DragVerdict(InventoryGrid grid, Inventory from,
                                                                     ItemDrop.ItemData item, int amount, Vector2i pos)
        {
            if (grid == null || from == null || item == null) return SoulGearDeathRules.GearMoveVerdict.Allow;
            var dest = grid.GetInventory();
            if (dest == null) return SoulGearDeathRules.GearMoveVerdict.Allow;
            bool same = ReferenceEquals(from, dest);

            // :574 原版取占位件的位置同源：(pos.x, pos.y)；:575-578 同格放回不算交换。
            ItemDrop.ItemData itemAt = dest.GetItemAt(pos.x, pos.y);
            bool swap = !same && itemAt != null && !ReferenceEquals(itemAt, item) && IsVanillaSwapBranch(item, itemAt, amount);

            return SoulGearDeathRules.EvaluateDragDrop(
                SkillSystem.IsSoulboundItem(item),
                swap && SkillSystem.IsSoulboundItem(itemAt),
                same,
                IsLocalPlayerInventory(from),
                IsLocalPlayerInventory(dest),
                swap);
        }

        /// <summary>
        /// 原版交换分支条件逐字镜像（InventoryGrid.cs:579）：
        /// itemAt != null &amp;&amp; (itemAt.m_shared.m_name != item.m_shared.m_name
        ///   || (item.m_shared.m_maxQuality &gt; 1 &amp;&amp; itemAt.m_quality != item.m_quality)
        ///   || itemAt.m_shared.m_maxStackSize == 1) &amp;&amp; item.m_stack == amount
        /// itemAt != null 与 itemAt == item 两条已在 DragVerdict 里排除（对应 :574-578）。
        /// 本函数只负责判定「原版会不会走 remove-first 的交换分支」：走才需要两件一起裁。
        /// </summary>
        internal static bool IsVanillaSwapBranch(ItemDrop.ItemData item, ItemDrop.ItemData itemAt, int amount)
        {
            if (item == null || itemAt == null || item.m_shared == null || itemAt.m_shared == null) return false;
            bool differentKind = itemAt.m_shared.m_name != item.m_shared.m_name;
            bool differentQuality = item.m_shared.m_maxQuality > 1 && itemAt.m_quality != item.m_quality;
            bool uniqueStack = itemAt.m_shared.m_maxStackSize == 1;
            bool wholeStack = item.m_stack == amount;
            return (differentKind || differentQuality || uniqueStack) && wholeStack;
        }

        // ---------- ④ 一键全取 / 整包搬运的「暂存-归还」 ----------

        /// <summary>一次 MoveAll 调用期间被摘出的武魂装备（Prefix 产出、Postfix 归还）。</summary>
        internal sealed class Stash
        {
            public Inventory Source;
            public readonly List<ItemDrop.ItemData> Items = new List<ItemDrop.ItemData>();
        }

        /// <summary>
        /// MoveAll Prefix：把「本裁决要拦」的武魂装备从来源背包摘出来，让原版逻辑只搬其余物品；
        /// Postfix 再原格归还。这样既满足「被拦件留在来源、其余照常」，又不复制原版 MoveAll 的搬运逻辑。
        /// 容器→容器（原版 Container.DropAllItems 的 `while (NrOfItems>0) MoveAll` 转战利品袋）判 Allow，
        /// 提前返回（stash.Items 空，Postfix/Finalizer 空转），绝不参与——否则那个 while 会因搬不空而死循环。
        /// </summary>
        internal static void StashBlockedGear(Inventory dest, Inventory from, Stash stash)
        {
            if (dest == null || from == null || stash == null) return;
            bool destPlayer = IsLocalPlayerInventory(dest);
            bool srcPlayer = IsLocalPlayerInventory(from);
            if (!destPlayer && !srcPlayer) return;   // 容器↔容器：Allow（见上）

            // N2 + ADVISORY-2：Stash 由 Prefix 提前创建并传入（Source 已在 Prefix 设好），本方法只**增量写入** stash.Items；
            // 这样即使本方法任何一处抛异常（含内层 catch 体自抛），Prefix 的 __state 仍指向该 stash，
            // 已登记件交给 Postfix/Finalizer 归还（否则被移件无人归还=静默丢失）。
            SoulGearDeathRules.GearMoveVerdict worst = SoulGearDeathRules.GearMoveVerdict.Allow;
            // 必须快照：Inventory.GetAllItems() 返回的就是内部 m_inventory 活列表（Inventory.cs:688-691），
            // 边迭代边 RemoveItem 会跳元素/越界。
            var items = new List<ItemDrop.ItemData>(from.GetAllItems());
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                try
                {
                    var verdict = VerdictFor(it, from, dest);
                    if (!SoulGearDeathRules.Blocks(verdict)) continue;
                    // 先登记再移除：「已登记」⇒ Postfix 一定试图归还；移除失败则回撤登记（物品仍在来源，不需归还）。
                    stash.Items.Add(it);
                    if (!from.RemoveItem(it, it.m_stack))
                    {
                        stash.Items.RemoveAt(stash.Items.Count - 1);
                        AuditWarn("[SoulDeath] MoveAll 暂存失败（物品仍在来源）: " + SafeName(it));
                        continue;
                    }
                    if (verdict == SoulGearDeathRules.GearMoveVerdict.DenyIntake) worst = verdict;
                    else if (worst == SoulGearDeathRules.GearMoveVerdict.Allow) worst = verdict;
                }
                catch (Exception ie)
                {
                    // 单件失败不影响其余件。但必须先分清「到底移出了没有」：
                    // 若物品仍在来源（RemoveItem 内部 Changed 回调抛已移前异常），则撤登记，防 Postfix 重复添加。
                    if (it != null && from.ContainsItem(it)) stash.Items.Remove(it);
                    // catch 内必须直写 Log.LogWarning（Gate b AST 只认直接调用的日志方法，包一层 AuditWarn 会被计成静默 catch）
                    if (DouluoPlugin.Log != null)
                        DouluoPlugin.Log.LogWarning("[SoulDeath] MoveAll 暂存单件失败: " + SafeName(it) + " -> " + ie.Message);
                }
            }
            if (stash.Items.Count == 0) return;
            // R3-2 + ADVISORY-2：提示失败不得影响归还——NotifyMoveVerdict 若抛异常，这里 catch 消化只记日志不向上传播；
            // 即便传播，Prefix 的 __state 也已指向本 stash，Postfix/Finalizer 照常归还已登记件。
            try
            {
                NotifyMoveVerdict(worst);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] MoveAll 提示失败: " + e.Message);
            }
        }

        /// <summary>
        /// 归还暂存件（原格优先，不行退首个空位）。走原版 AddItem 以复用原版 Changed/堆叠/重量语义，
        /// 期间置 SkillSystem.SuppressSoulboundTransferGuard 放过自家「不许进容器」守卫（归还目标可能就是容器）。
        /// </summary>
        internal static void RestoreStashed(Stash stash)
        {
            if (stash == null || stash.Items.Count == 0) return;
            if (stash.Source == null)
            {
                AuditWarn("[SoulDeath] 暂存来源丢失，无法归还 x" + stash.Items.Count);
                stash.Items.Clear();   // 幂等防重：Source 丢失无从归还，清理掉避免 Finalizer 反复空转
                return;
            }
            bool prev = SkillSystem.SuppressSoulboundTransferGuard;
            SkillSystem.SuppressSoulboundTransferGuard = true;
            try
            {
                // 倒序 + 归还成功即 RemoveAt：既是「防 Finalizer 重复归还」的幂等标记，
                // 也是「失败件不残留」的清理——失败件走 ForceRestoreToSource 兜底写回。
                for (int i = stash.Items.Count - 1; i >= 0; i--)
                {
                    var it = stash.Items[i];
                    if (it == null) { stash.Items.RemoveAt(i); continue; }
                    if (stash.Source.AddItem(it, it.m_gridPos)) { stash.Items.RemoveAt(i); continue; }
                    if (stash.Source.AddItem(it)) { stash.Items.RemoveAt(i); continue; }
                    // R3-3：双失败分支不得静默销毁——兜底写回来源（极端时直写日志），绝不只 AuditWarn 放弃。
                    ForceRestoreToSource(stash.Source, it);
                    stash.Items.RemoveAt(i);
                }
            }
            finally
            {
                SkillSystem.SuppressSoulboundTransferGuard = prev;
            }
        }

        /// <summary>
        /// R3-3 兜底：原格位 AddItem 与回落 AddItem 都失败后，绝不静默销毁。
        /// ItemDrop.DropItem 会被 SkillSystem.PatchSoulDrop 拦（dd_soulbound → __result=null 不落地），
        /// 故没有干净落地路径；退而求其次：反射写回来源 m_inventory 并触发 Changed，保证存档不丢。
        /// 该分支实质不可达（MoveAll 只从来源删件，原格必空），纯防御兜底。
        /// </summary>
        private static void ForceRestoreToSource(Inventory source, ItemDrop.ItemData item)
        {
            try
            {
                if (source == null || item == null) return;
                if (s_inventoryField == null || s_inventoryChanged == null)
                {
                    // ADVISORY-1 兜底禁用：static ctor 反射探测失败置 null。这里把探测目标 "m_inventory"/"Changed"
                    // 字面量原样带进日志，供源码锁钉死——改错任何一处探测目标都会被 MINOR-1 锁抓到。
                    AuditWarn("[SoulDeath] 反射目标缺失 " + "m_inventory" + "/" + "Changed" + "，兜底写回已禁用，无法归还: " + SafeName(item));
                    return;
                }
                var list = s_inventoryField.GetValue(source) as List<ItemDrop.ItemData>;
                if (list == null)
                {
                    AuditWarn("[SoulDeath] 反射拿不到 m_inventory，无法兜底归还: " + SafeName(item));
                    return;
                }
                // ADVISORY-3：直写 m_inventory 绕过 AddItem 的格位冲突/堆叠检查——此分支实质不可达
                // （MoveAll 只从来源删件、原格必空，前面两次 AddItem 已兜住所有可达路径），仅作「绝不静默销毁」的最后兜底。
                list.Add(item);
                s_inventoryChanged.Invoke(source, new object[] { true, false });
                AuditWarn("[SoulDeath] 归还原格与回落均失败，已强写回来源（兜底）: " + SafeName(item));
            }
            catch (Exception e)
            {
                // catch 内直写日志（Gate b AST 只认直接调用的日志方法）
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] 强写回来源失败: " + SafeName(item) + " -> " + e.Message);
            }
        }

        private static string SafeName(ItemDrop.ItemData item)
        {
            return item != null && item.m_shared != null ? item.m_shared.m_name : "?";
        }

        private static void AuditWarn(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning(message);
        }
    }

    // ① G3 拖放守卫：InventoryGrid.DropItem(:572) 是拖拽落到格子的唯一入口，
    // 且原版在**同方法内**先 RemoveItem(:581) 再回搬占位件(:582)（占用格交换分支）—— 只有挂在方法入口
    // （Prefix，早于 RemoveItem）才能在拦下时让两件都留在原处。
    // R2 N1：交换分支是两件同时动手（:581 先删被拖件、:582 搬占位件、:583 放入被拖件），
    // 只看被拖件会漏掉「普通件拖到武魂占位格」⇒ 普通件凭空销毁，故裁决交给 DragVerdict（被拖件+占位件）。
    [HarmonyPatch(typeof(InventoryGrid), "DropItem")]
    public static class PatchSoulGearDragGuard
    {
        static bool Prefix(InventoryGrid __instance, Inventory fromInventory, ItemDrop.ItemData item, int amount, Vector2i pos)
        {
            try
            {
                if (__instance == null || fromInventory == null || item == null) return true;
                // R2 N1：去掉了「只拦武魂被拖件」的早退——被拖件是普通物品、目标格上的占位件
                // 才是武魂时同样必须拦（原版 :581 先删被拖件，占位件被槽级守卫拦下 ⇒ 普通件凭空销毁）。
                var verdict = SoulGearDeathPatches.DragVerdict(__instance, fromInventory, item, amount, pos);
                if (!SoulGearDeathRules.Blocks(verdict)) return true;
                SoulGearDeathPatches.NotifyMoveVerdict(verdict);
                // 注意：GUI 在调用本方法前已 UnequipItem（InventoryGui.cs:910-911），
                // 所以被拦后物品仍在背包、只是回到未装备态——不销毁、不消失。
                return false;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] drag guard failed: " + e.Message);
            }
            return true;
        }
    }

    // ② G3 点击移动守卫：InventoryGui.cs:976（容器→背包）/ :980（背包→容器）都走这个重载。
    [HarmonyPatch(typeof(Inventory), "MoveItemToThis", new Type[] { typeof(Inventory), typeof(ItemDrop.ItemData) })]
    public static class PatchSoulGearMoveClickGuard
    {
        static bool Prefix(Inventory __instance, Inventory fromInventory, ItemDrop.ItemData item)
        {
            try
            {
                if (__instance == null || fromInventory == null || item == null) return true;
                if (!SkillSystem.IsSoulboundItem(item)) return true;
                var verdict = SoulGearDeathPatches.VerdictFor(item, fromInventory, __instance);
                if (!SoulGearDeathRules.Blocks(verdict)) return true;
                SoulGearDeathPatches.NotifyMoveVerdict(verdict);
                return false;   // 原版方法体仅在 AddItem 成功后才 RemoveItem，拦在入口 ⇒ 物品留在来源
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] click move guard failed: " + e.Message);
            }
            return true;
        }
    }

    // ③ G3 槽级移动守卫（InventoryGrid.cs:582/583/586）：同包换格 from==dest ⇒ 放行；
    // 跨包（含跨包占用格交换的第二段回搬）按裁决拦，物品留在来源。
    [HarmonyPatch(typeof(Inventory), "MoveItemToThis",
        new Type[] { typeof(Inventory), typeof(ItemDrop.ItemData), typeof(int), typeof(int), typeof(int) })]
    public static class PatchSoulGearMoveSlotGuard
    {
        static bool Prefix(Inventory __instance, Inventory fromInventory, ItemDrop.ItemData item)
        {
            try
            {
                if (__instance == null || fromInventory == null || item == null) return true;
                if (!SkillSystem.IsSoulboundItem(item)) return true;
                var verdict = SoulGearDeathPatches.VerdictFor(item, fromInventory, __instance);
                if (!SoulGearDeathRules.Blocks(verdict)) return true;
                SoulGearDeathPatches.NotifyMoveVerdict(verdict);
                return false;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] slot move guard failed: " + e.Message);
            }
            return true;
        }
    }

    // ④ G3 一键全取 / 整包搬运守卫（Container.RPC_TakeAllResponse:450、InventoryGui.OnTakeAll:837）。
    // 只摘走被拦件、其余照常搬；Postfix 原格归还，保证「被拦件留在来源」。
    [HarmonyPatch(typeof(Inventory), "MoveAll")]
    public static class PatchSoulGearMoveAllGuard
    {
        static void Prefix(Inventory __instance, Inventory fromInventory, out SoulGearDeathPatches.Stash __state)
        {
            // ADVISORY-2：先建 __state（Source 已设）再进 StashBlockedGear，登记后任何异常（含内层 catch 体自抛）
            // 都不丢暂存——Postfix/Finalizer 总能拿到这个 stash 归还已登记件；空 stash 时二者空转（幂等）。
            // R3-2：外层 catch 只记日志，不再 __state=null 丢弃整份暂存。
            __state = new SoulGearDeathPatches.Stash { Source = fromInventory };
            try
            {
                SoulGearDeathPatches.StashBlockedGear(__instance, fromInventory, __state);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] moveall prefix failed: " + e.Message);
            }
        }

        static void Postfix(SoulGearDeathPatches.Stash __state)
        {
            try
            {
                SoulGearDeathPatches.RestoreStashed(__state);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] moveall postfix failed: " + e.Message);
            }
        }

        // R3-1：Harmony 执行序 Prefix→Original→Postfix→Finalizer；原版 MoveAll 中途抛异常时 Postfix 被跳过，
        // 已暂存件只能靠这里归还。RestoreStashed 幂等（归还成功即从 stash.Items 移除），正常路径 Postfix
        // 已归还时 Finalizer 再调 RestoreStashed 会因 Items 空直接 return，不会重复归还。
        [HarmonyFinalizer]
        static Exception Finalizer(SoulGearDeathPatches.Stash __state, Exception __exception)
        {
            try
            {
                SoulGearDeathPatches.RestoreStashed(__state);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] moveall finalizer failed: " + e.Message);
            }
            return __exception;
        }
    }

    // ⑤ G3 地面 E 键拾取守卫（ItemDrop.Interact:1557 → Pickup:1614 → Humanoid.Pickup:608）。
    // 早拦可保住地面物件不消失，并给出「已随死亡消散」专用文案。
    [HarmonyPatch(typeof(ItemDrop), "Interact")]
    public static class PatchSoulGearGroundInteractGuard
    {
        static bool Prefix(ItemDrop __instance, Humanoid character, bool repeat, ref bool __result)
        {
            try
            {
                if (__instance == null || repeat) return true;
                var player = character as Player;
                if (player == null || player != Player.m_localPlayer) return true;
                if (!IsSoulboundGroundItem(__instance)) return true;
                var verdict = SoulGearDeathRules.EvaluateGearMove(true, false, false, true);
                SoulGearDeathPatches.NotifyMoveVerdict(verdict);
                __result = false;
                return false;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] ground interact guard failed: " + e.Message);
            }
            return true;
        }

        /// <summary>地面物件的 customData 可能尚未加载；Load() 幂等（按 ZDO DataRevision 缓存，ItemDrop.cs:1774-1786），缺标记时补读一次。</summary>
        internal static bool IsSoulboundGroundItem(ItemDrop drop)
        {
            if (drop == null || drop.m_itemData == null) return false;
            if (SkillSystem.IsSoulboundItem(drop.m_itemData)) return true;
            drop.Load();
            return SkillSystem.IsSoulboundItem(drop.m_itemData);
        }
    }

    // ⑥ G3 地面自动拾取守卫（Player.AutoPickup:1745 → Humanoid.Pickup:608）。
    // 原版 Pickup 在 AddItem 失败后会弹 $msg_noroom(:644)，自动拾取每 FixedUpdate 重试 ⇒ 若只在
    // AddItem 层拦会出现「noroom + 已消散」双消息灌屏。拦在这里连原版那句也一起省掉，只留单源节流提示。
    [HarmonyPatch(typeof(Humanoid), "Pickup", new Type[] { typeof(GameObject), typeof(bool), typeof(bool) })]
    public static class PatchSoulGearPickupGuard
    {
        static bool Prefix(Humanoid __instance, GameObject go, ref bool __result)
        {
            try
            {
                if (__instance == null || go == null) return true;
                var player = __instance as Player;
                if (player == null || player != Player.m_localPlayer) return true;
                var drop = go.GetComponent<ItemDrop>();
                if (drop == null) return true;
                if (!PatchSoulGearGroundInteractGuard.IsSoulboundGroundItem(drop)) return true;
                var verdict = SoulGearDeathRules.EvaluateGearMove(true, false, false, true);
                SoulGearDeathPatches.NotifyMoveVerdict(verdict);
                __result = false;
                return false;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] pickup guard failed: " + e.Message);
            }
            return true;
        }
    }

    // ⑦ G1：死亡瞬间销毁本机玩家背包内全部 dd_soulbound 物品。
    // 顺序依据（反编译 Player.cs:3323-3433）：OnDeath 内部先 Set(s_dead,true)(:3331)，再 CreateDeathEffects
    // (:3432)，最后 CreateTombStone()(:3433)——本 Prefix 跑在 OnDeath 任何语句之前，坟墓永远拿不到武魂装备；
    // 且 CreateTombStone 在 DeathKeepInventory 下会直接 return(:3291)，挂那里无法做到「无条件销毁」。
    [HarmonyPatch(typeof(Player), "OnDeath")]
    public static class PatchSoulGearPurgeOnDeath
    {
        static void Prefix(Player __instance)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer) return;
                SkillSystem.PurgeSoulGearOnDeath(__instance);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] Purge patch failed: " + e.Message);
            }
        }
    }
}
