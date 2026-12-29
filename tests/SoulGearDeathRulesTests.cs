using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m8-souldeath「器武魂死亡彻底消失」契约（R1 返工版）：
    ///   A. 纯规则：G1 死亡销毁 / G2 死亡期禁重生成 / G3 源感知搬运裁决表（12 条路径矩阵）；
    ///   B. 源码锁：G1 挂点先于 CreateTombStone 且无条件，G2 两处死亡门禁与 TickTrueBody 顺序，
    ///      G3 守卫落点（拖放 / 两重载点击移动 / MoveAll 暂存归还 / 地面两条）与两条 R1 铁律
    ///      ——「没有任何 AddItem 重载被 patch（读档链零覆盖）」「拖放守卫先于原版 RemoveItem」；
    ///   C. 本地化新键存在且两侧字面量消费（禁经 const 转手绕开键名锁）。
    /// 所有源码锁先 StripComments 再匹配；方法体由 ExtractMethodBody 花括号配平提取，失败显式 Assert.Fail。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SoulGearDeathRulesTests : IDisposable
    {
        private const string PatchesFile = "SoulGearDeathPatches.cs";

        private readonly bool _origEnglish;

        public SoulGearDeathRulesTests()
        {
            _origEnglish = L.UseEnglish;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ============================================================================================
        // A. 规则矩阵
        // ============================================================================================

        [Fact]
        public void Purge_OnlySoulboundItemsAreDestroyedOnDeath()
        {
            Assert.True(SoulGearDeathRules.ShouldPurgeOnDeath(true));
            Assert.False(SoulGearDeathRules.ShouldPurgeOnDeath(false));
        }

        [Fact]
        public void Summon_BlockedOnlyWhileDead()
        {
            Assert.True(SoulGearDeathRules.ShouldBlockSummonWhileDead(true));
            Assert.False(SoulGearDeathRules.ShouldBlockSummonWhileDead(false));
        }

        // ---- G3 搬运裁决矩阵：每一行对应一处端内路径，右侧注释给反编译落点 ----

        [Fact]
        public void Move_InternalSlotSwap_Allowed()
        {
            // InventoryGrid.DropItem 占用格交换分支（:578-585）：源=目标=玩家背包 → 随身整理，必须放行。
            // R1 事故正是这条：旧版在 5 参 AddItem 层探测 ContainsItem，而 :581 已先 RemoveItem ⇒ 恒假 ⇒ 销毁。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.Allow,
                SoulGearDeathRules.EvaluateGearMove(true, true, true, true));
        }

        [Fact]
        public void Move_InternalEmptySlotDrag_Allowed()
        {
            // InventoryGrid.DropItem 末行（:586）同包搬空格。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.Allow,
                SoulGearDeathRules.EvaluateGearMove(true, true, true, true));
        }

        [Fact]
        public void Move_InternalSplitStack_Allowed()
        {
            // 分栈拖拽同包内完成（源=目标），随身整理。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.Allow,
                SoulGearDeathRules.EvaluateGearMove(true, true, true, true));
            // 容器内部分栈（旧版本遗留武魂件在箱内整理）：源=目标=容器，也不是搬运。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.Allow,
                SoulGearDeathRules.EvaluateGearMove(true, true, false, false));
        }

        [Fact]
        public void Move_GearDraggedOutOfGraveOrChest_DeniedAsIntake()
        {
            // InventoryGrid.DropItem（跨包）: 坟墓/箱子 → 玩家背包（含占用格交换的第一段）。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.DenyIntake,
                SoulGearDeathRules.EvaluateGearMove(true, false, false, true));
            // 鼠标点击取回：InventoryGui.cs:976 → MoveItemToThis(from,item)。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.DenyIntake,
                SoulGearDeathRules.EvaluateGearMove(true, false, false, true));
        }

        [Fact]
        public void Move_GearDraggedIntoContainer_DeniedAsContainerMove()
        {
            // 玩家背包 → 箱子（M3 单向陷阱修正：存/取两个方向都拦，与既有 soulbound_no_move 语义统一）。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.DenyIntoContainer,
                SoulGearDeathRules.EvaluateGearMove(true, false, true, false));
            // 点击存柜：InventoryGui.cs:980 → MoveItemToThis(containerInv, item)。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.DenyIntoContainer,
                SoulGearDeathRules.EvaluateGearMove(true, false, true, false));
        }

        [Fact]
        public void Move_TakeAllFromGrave_DeniedAsIntake()
        {
            // Container.RPC_TakeAllResponse:450 / InventoryGui.OnTakeAll:837 → playerInv.MoveAll(containerInv)。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.DenyIntake,
                SoulGearDeathRules.EvaluateGearMove(true, false, false, true));
        }

        [Fact]
        public void Move_ChestDestroyedToLootBag_Allowed()
        {
            // Container.DropAllItems(lootPrefab):114-121 用 `while (NrOfItems>0) lootInv.MoveAll(m_inventory)`
            // 把销毁箱子的物品转进战利品袋。容器→容器没有任何玩家获得，且这里必须搬空，否则原版死循环。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.Allow,
                SoulGearDeathRules.EvaluateGearMove(true, false, false, false));
        }

        [Fact]
        public void Move_GroundPickup_DeniedAsIntake()
        {
            // Humanoid.Pickup:608（自动拾取 Player.AutoPickup:1745 与 E 键 ItemDrop.Interact:1557 共用）。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.DenyIntake,
                SoulGearDeathRules.EvaluateGearMove(true, false, false, true));
        }

        [Fact]
        public void Move_NonSoulboundItemsAreNeverBlocked()
        {
            for (int mask = 0; mask < 8; mask++)
            {
                bool same = (mask & 1) != 0;
                bool srcPlayer = (mask & 2) != 0;
                bool dstPlayer = (mask & 4) != 0;
                Assert.Equal(SoulGearDeathRules.GearMoveVerdict.Allow,
                    SoulGearDeathRules.EvaluateGearMove(false, same, srcPlayer, dstPlayer));
            }
        }

        [Fact]
        public void Move_OnlyBlockedVerdictsAreTerminal()
        {
            Assert.False(SoulGearDeathRules.Blocks(SoulGearDeathRules.GearMoveVerdict.Allow));
            Assert.True(SoulGearDeathRules.Blocks(SoulGearDeathRules.GearMoveVerdict.DenyIntake));
            Assert.True(SoulGearDeathRules.Blocks(SoulGearDeathRules.GearMoveVerdict.DenyIntoContainer));
        }

        // ---- R2 N1：拖放交换分支必须两件一起裁（InventoryGrid.cs:579-585）----

        [Fact]
        public void Drag_CrossInventorySwap_NormalItemOntoSoulWeapon_Denied()
        {
            // 端内场景：把背包容的普通物品拖到箱子里武魂装备占的格子（或反之）。
            // 原版 :581 先 RemoveItem(普通件)、:582 把武魂占位件往玩家背包里搬（被本单禁取守卫拦）、
            // :583 普通件入格被 IsSameType 拒 ⇒ 普通件凭空销毁。必须整体拦。
            // from=玩家背包(dest=箱子)，被拖件普通、占位件武魂。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.DenyIntake,
                SoulGearDeathRules.EvaluateDragDrop(false, true, false, true, false, true));
            // from=箱子(dest=玩家背包)，被拖件普通、占位件武魂（占位件方向=玩家背包→箱子）。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.DenyIntoContainer,
                SoulGearDeathRules.EvaluateDragDrop(false, true, false, false, true, true));
        }

        [Fact]
        public void Drag_CrossInventorySwap_SoulWeaponDragged_Denied()
        {
            // 反向：被拖件就是武魂、占位件普通 → 被拖件自身即被拦（交换分支整体不执行）。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.DenyIntoContainer,
                SoulGearDeathRules.EvaluateDragDrop(true, false, false, true, false, true));
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.DenyIntake,
                SoulGearDeathRules.EvaluateDragDrop(true, false, false, false, true, true));
        }

        [Fact]
        public void Drag_SameInventorySwapWithSoulWeaponOccupant_Allowed()
        {
            // 同包交换（B2 修复的放行面）：占位件是武魂也放行，否则背包内换格又会坏。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.Allow,
                SoulGearDeathRules.EvaluateDragDrop(false, true, true, true, true, true));
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.Allow,
                SoulGearDeathRules.EvaluateDragDrop(true, true, true, true, true, true));
        }

        [Fact]
        public void Drag_NonSwapBranchAndNormalOccupant_Allowed()
        {
            // 非交换分支（原版 :586 直接 MoveItemToThis）不存在 remove-first，不查占位件。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.Allow,
                SoulGearDeathRules.EvaluateDragDrop(false, true, false, true, false, false));
            // 交换分支但两件都不是武魂（普通换普通）→ 零影响。
            Assert.Equal(SoulGearDeathRules.GearMoveVerdict.Allow,
                SoulGearDeathRules.EvaluateDragDrop(false, false, false, true, false, true));
        }

        // ============================================================================================
        // B1. G1 死亡销毁
        // ============================================================================================

        [Fact]
        public void G1_DeathPurgeHookedOnPlayerOnDeathPrefix()
        {
            string patches = StripComments(ReadSource("src", PatchesFile));
            Assert.Contains("[HarmonyPatch(typeof(Player), \"OnDeath\")]", patches);
            string body = ExtractMethodBody(patches, "static void Prefix(Player __instance)");
            Assert.Contains("SkillSystem.PurgeSoulGearOnDeath(__instance);", body);
            Assert.Contains("__instance != Player.m_localPlayer", body);
        }

        [Fact]
        public void G1_PurgeIsUnconditionalAndSilent()
        {
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = ExtractMethodBody(skill, "public static int PurgeSoulGearOnDeath(Player player)");

            Assert.Contains("SoulGearDeathRules.ShouldPurgeOnDeath(", body);
            Assert.Contains("inv.RemoveItem(it, it.m_stack)", body);

            // 无条件：不得读任何死亡保留全局键（否则 DeathKeepInventory 世界会漏掉武魂装备）
            Assert.DoesNotContain("ZoneSystem", body);
            Assert.DoesNotContain("DeathKeepInventory", body);
            Assert.DoesNotContain("DeathKeepEquip", body);
            Assert.DoesNotContain("GlobalKeys", body);

            // 静默：不得复用主动收起的 ShowMsg（会与 $msg_youdied 叠加刷屏）
            Assert.DoesNotContain("ShowMsg", body);
            Assert.DoesNotContain("武魂已收起", body);
        }

        [Fact]
        public void G1_EquippedGearIsUnequippedBeforeRemoval()
        {
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = ExtractMethodBody(skill, "public static int PurgeSoulGearOnDeath(Player player)");

            int iUnequip = body.IndexOf("player.UnequipItem(it, false)", StringComparison.Ordinal);
            int iRemove = body.IndexOf("inv.RemoveItem(it, it.m_stack)", StringComparison.Ordinal);
            Assert.True(iUnequip >= 0, "死亡销毁必须先卸下装备");
            Assert.True(iRemove >= 0, "死亡销毁必须真的移除物品");
            Assert.True(iUnequip < iRemove, "卸载必须发生在移除之前（尾部锚点：RemoveItem 是循环尾动作）");
        }

        // ============================================================================================
        // B2. G2 死亡期零重生成
        // ============================================================================================

        [Fact]
        public void G2_RefreshSoulWeaponGatePrecedesCreationBranch()
        {
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = ExtractMethodBody(skill, "public static void RefreshSoulWeapon(SoulState soul, Player player, bool force, bool equip, bool silent = false)");

            int iGate = body.IndexOf("SoulGearDeathRules.ShouldBlockSummonWhileDead(", StringComparison.Ordinal);
            int iCreate = body.IndexOf("AddSoulItem(inv, soul, want)", StringComparison.Ordinal);
            Assert.True(iGate >= 0, "RefreshSoulWeapon 必须有死亡门禁");
            Assert.True(iCreate >= 0, "AddSoulItem 新建分支锚点缺失");
            Assert.True(iGate < iCreate, "死亡门禁必须早于「背包找不到就新建」分支");
            Assert.Contains("if (SoulGearDeathRules.ShouldBlockSummonWhileDead(player.IsDead()))", body);
            int iGateReturn = body.IndexOf("return;", iGate, StringComparison.Ordinal);
            Assert.True(iGateReturn > iGate && iGateReturn < iCreate, "门禁后必须紧跟 return，防「门后继续执行」假绿");
        }

        [Fact]
        public void G2_RefreshSoulArmorHasItsOwnDeathGate()
        {
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = ExtractMethodBody(skill, "public static void RefreshSoulArmor(SoulState soul, Player player, bool force, bool equip)");
            int iGate = body.IndexOf("SoulGearDeathRules.ShouldBlockSummonWhileDead(", StringComparison.Ordinal);
            int iCreate = body.IndexOf("AddSoulItem(inv, soul, want)", StringComparison.Ordinal);
            Assert.True(iGate >= 0, "RefreshSoulArmor 必须有死亡门禁（防未来 tick/命令路径绕过）");
            Assert.True(iCreate >= 0, "护甲 AddSoulItem 锚点缺失");
            Assert.True(iGate < iCreate, "护甲死亡门禁必须早于新建");
        }

        [Fact]
        public void G2_TickTrueBodyDeathBranchEndsTrueBodyBeforeRefresh()
        {
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = ExtractMethodBody(skill, "public static void TickTrueBody(SoulState soul, Player player)");

            int iEnd = body.IndexOf("EndTrueBody(soul, player);", StringComparison.Ordinal);
            int iRefresh = body.IndexOf("RefreshSoulWeapon(soul, player, false, false);", StringComparison.Ordinal);
            Assert.True(iEnd >= 0, "死亡分支必须收束真身");
            Assert.True(iRefresh >= 0, "死亡分支仍会重刷武器（由 RefreshSoulWeapon 门禁挡下）");
            Assert.True(iEnd < iRefresh, "TickTrueBody 死亡分支必须「先 EndTrueBody 后 RefreshSoulWeapon」");
            int iHasState = body.IndexOf("if (!hasState)", StringComparison.Ordinal);
            Assert.True(iHasState >= 0 && iHasState < iEnd, "死亡/到期分支必须位于 hasState 早退之后");
        }

        // ============================================================================================
        // B3. G3 守卫落点 + R1 两条铁律
        // ============================================================================================

        [Fact]
        public void G3_NoAddItemOverloadIsPatched_ReadChainUncovered()
        {
            // R1 blocker B1 的根治条件：任何 Inventory.AddItem 重载都不得被本单 patch。
            // 读档链 Inventory.Load(:845)→AddItem(prefabHash,itemData,bool)(:956)→13/14 参(:1051)→:1085 5 参，
            // 只有「不碰 AddItem 家族」才能保证新旧 schema 读档都原样保留武魂装备且零提示。
            string patches = StripComments(ReadSource("src", PatchesFile));
            Assert.DoesNotContain("typeof(int), typeof(int), typeof(int), typeof(bool)", patches);
            Assert.DoesNotContain("\"AddItem\"", patches);
            Assert.DoesNotContain("typeof(Inventory), \"Load\"", patches);
            Assert.DoesNotContain("MoveInventoryToGrave", patches);

            // 既有公开 1 参 / (item,pos) 两道补丁仍在（不在本单文件里），且不得新增第三种 AddItem 重载：
            // SkillSystem.cs 里 AddItem 的 HarmonyPatch 属性必须恰好 2 处（计数锁防偷偷加）
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            Assert.Equal(2, CountOf(skill, "[HarmonyLib.HarmonyPatch(typeof(Inventory), \"AddItem\""));
            Assert.Contains("[HarmonyLib.HarmonyPatch(typeof(Inventory), \"AddItem\", new Type[] { typeof(ItemDrop.ItemData) })]", skill);
            Assert.Contains("[HarmonyLib.HarmonyPatch(typeof(Inventory), \"AddItem\", new Type[] { typeof(ItemDrop.ItemData), typeof(Vector2i) })]", skill);
        }

        [Fact]
        public void G3_DragGuardIsPrefixAndPrecedesVanillaRemoveItem()
        {
            // 原版 InventoryGrid.DropItem:572 在**同方法内**先 RemoveItem(:581) 再回搬占位件(:582)；
            // 守卫必须是方法入口 Prefix（返回 false 即整段跳过），否则源已删、物品凭空消失（B2/m1）。
            string patches = StripComments(ReadSource("src", PatchesFile));
            Assert.Contains("[HarmonyPatch(typeof(InventoryGrid), \"DropItem\")]", patches);
            string body = ExtractMethodBody(patches, "static bool Prefix(InventoryGrid __instance, Inventory fromInventory, ItemDrop.ItemData item, int amount, Vector2i pos)");
            Assert.Contains("SoulGearDeathPatches.DragVerdict(__instance, fromInventory, item, amount, pos)", body);
            Assert.Contains("return false;", body);
            // 守卫体内不得自己搬运/删除物品（只裁决 + 提示）
            Assert.DoesNotContain("RemoveItem(", body);
            Assert.DoesNotContain("MoveItemToThis(", body);
            Assert.DoesNotContain("AddItem(", body);
        }

        [Fact]
        public void G3_DragVerdictAdjudicatesOccupantBeforeAnyRemoval()
        {
            // R2 N1：交换分支是两件同时动手（:581 删被拖件、:582 搬占位件、:583 放入），
            // 只看被拖件会漏掉「普通件拖到武魂占位格 ⇒ 普通件凭空销毁」。
            string patches = StripComments(ReadSource("src", PatchesFile));

            // ① 拖放裁决必须真的去目标格取占位件（位置与 :574 同源：pos.x/pos.y）
            string drag = ExtractMethodBody(patches, "internal static SoulGearDeathRules.GearMoveVerdict DragVerdict(InventoryGrid grid, Inventory from,");
            Assert.Contains("dest.GetItemAt(pos.x, pos.y)", drag);
            Assert.Contains("IsVanillaSwapBranch(item, itemAt, amount)", drag);
            Assert.Contains("swap && SkillSystem.IsSoulboundItem(itemAt)", drag);
            // 两件一起交给 Core 裁决（占位件方向由 EvaluateDragDrop 内部对调）
            Assert.Contains("SoulGearDeathRules.EvaluateDragDrop(", drag);

            // ② 占位件裁决早于任何搬运：裁决函数体内不得出现任何搬运/删除动作
            Assert.DoesNotContain("RemoveItem(", drag);
            Assert.DoesNotContain("MoveItemToThis(", drag);
            Assert.DoesNotContain("AddItem(", drag);

            // ③ :579 交换分支条件逐字镜像（任一改动都可能在端内变成「普通件被删」）
            string swap = ExtractMethodBody(patches, "internal static bool IsVanillaSwapBranch(ItemDrop.ItemData item, ItemDrop.ItemData itemAt, int amount)");
            Assert.Contains("itemAt.m_shared.m_name != item.m_shared.m_name", swap);
            Assert.Contains("item.m_shared.m_maxQuality > 1 && itemAt.m_quality != item.m_quality", swap);
            Assert.Contains("itemAt.m_shared.m_maxStackSize == 1", swap);
            Assert.Contains("item.m_stack == amount", swap);
        }

        [Fact]
        public void G3_MoveAllStashRegistersIncrementallyForExceptionSafety()
        {
            // R2 N2 + ADVISORY-2：Stash 由 Prefix 提前创建并传入，StashBlockedGear 只逐件增量写入；
            // 否则循环中途抛异常时已移件无人归还（静默丢失）。
            string patches = StripComments(ReadSource("src", PatchesFile));
            string stash = ExtractMethodBody(patches, "internal static void StashBlockedGear(Inventory dest, Inventory from, Stash stash)");
            // 不得再 new 自己的 Stash（否则异常时局部 stash 丢失，Prefix 拿不到）
            Assert.DoesNotContain("new Stash", stash);
            // 逐件 try + 移除失败回撤登记 + 单件异常先分清「是否真移出」
            Assert.Contains("catch (Exception ie)", stash);
            Assert.Contains("stash.Items.RemoveAt(stash.Items.Count - 1)", stash);
            Assert.Contains("from.ContainsItem(it)) stash.Items.Remove(it)", stash);
            // 无摘除时直接返回（stash.Items 空，Postfix/Finalizer 空转，不骚扰原版）
            Assert.Contains("if (stash.Items.Count == 0) return;", stash);
        }

        [Fact]
        public void G3_BothMoveItemToThisOverloadsAreGuarded()
        {
            string patches = StripComments(ReadSource("src", PatchesFile));
            Assert.Contains("\"MoveItemToThis\", new Type[] { typeof(Inventory), typeof(ItemDrop.ItemData) }", patches);
            Assert.Contains("\"MoveItemToThis\",\n        new Type[] { typeof(Inventory), typeof(ItemDrop.ItemData), typeof(int), typeof(int), typeof(int) }", patches);
        }

        [Fact]
        public void G3_MoveAllRestoreHasFinallyAndFinalizer()
        {
            string patches = StripComments(ReadSource("src", PatchesFile));
            Assert.Contains("[HarmonyPatch(typeof(Inventory), \"MoveAll\")]", patches);

            string prefix = ExtractMethodBody(patches, "static void Prefix(Inventory __instance, Inventory fromInventory, out SoulGearDeathPatches.Stash __state)");
            Assert.Contains("SoulGearDeathPatches.StashBlockedGear(__instance, fromInventory, __state)", prefix);
            string postfix = ExtractMethodBody(patches, "static void Postfix(SoulGearDeathPatches.Stash __state)");
            Assert.Contains("SoulGearDeathPatches.RestoreStashed(__state)", postfix);

            // R3-1：异常安全网 Finalizer（原版 MoveAll 中途抛异常 → Postfix 被跳过 → 靠这里归还）
            Assert.Contains("[HarmonyFinalizer]", patches);
            string finalizer = ExtractMethodBody(patches, "static Exception Finalizer(SoulGearDeathPatches.Stash __state, Exception __exception)");
            Assert.Contains("SoulGearDeathPatches.RestoreStashed(__state)", finalizer);
            Assert.Contains("return __exception", finalizer);

            // 归还必须 try/finally（异常下也不得把放行开关留在置位状态）
            string restore = ExtractMethodBody(patches, "internal static void RestoreStashed(Stash stash)");
            Assert.Contains("finally", restore);
            Assert.Contains("SkillSystem.SuppressSoulboundTransferGuard = prev", restore);
            // R3-1 防重复归还：归还成功即从 stash.Items 移除，Finalizer 再调 RestoreStashed 时 Items 空直接 return
            Assert.Contains("stash.Items.RemoveAt", restore);

            // 容器↔容器提前返回（Container.DropAllItems 的 while 循环必须能搬空）
            string stash = ExtractMethodBody(patches, "internal static void StashBlockedGear(Inventory dest, Inventory from, Stash stash)");
            Assert.Contains("if (!destPlayer && !srcPlayer) return;", stash);
            Assert.Contains("from.RemoveItem(it, it.m_stack)", stash);
            // 必顶快照：GetAllItems() 返回活列表（Inventory.cs:688-691），边迭代边删会跳元素
            Assert.Contains("new List<ItemDrop.ItemData>(from.GetAllItems())", stash);
        }

        [Fact]
        public void G3_MoveAllPrefixCatchDoesNotDropStash()
        {
            // R3-2 + ADVISORY-2：外层 catch 不得 __state=null 丢弃整份暂存；__state 必须早于 StashBlockedGear 调用赋值；
            // 登记后的提示异常必须被 StashBlockedGear 内部 try 包住。
            string patches = StripComments(ReadSource("src", PatchesFile));
            string prefix = ExtractMethodBody(patches, "static void Prefix(Inventory __instance, Inventory fromInventory, out SoulGearDeathPatches.Stash __state)");
            Assert.DoesNotContain("__state = null", prefix);
            Assert.Contains("__state = new SoulGearDeathPatches.Stash", prefix);
            int iState = prefix.IndexOf("__state = new SoulGearDeathPatches.Stash", StringComparison.Ordinal);
            int iCall = prefix.IndexOf("SoulGearDeathPatches.StashBlockedGear(", StringComparison.Ordinal);
            Assert.True(iState >= 0 && iCall > iState, "__state 必须早于 StashBlockedGear 调用赋值（否则登记后异常丢暂存）");

            string stash = ExtractMethodBody(patches, "internal static void StashBlockedGear(Inventory dest, Inventory from, Stash stash)");
            int iNotify = stash.IndexOf("NotifyMoveVerdict(worst);", StringComparison.Ordinal);
            Assert.True(iNotify >= 0, "找不到 NotifyMoveVerdict(worst)");
            // NotifyMoveVerdict 必须被 try 块包住（其前最近的结构块是 try 而非已闭合的 catch）
            string before = stash.Substring(0, iNotify);
            int iTry = before.LastIndexOf("try", StringComparison.Ordinal);
            int iCatch = before.LastIndexOf("catch", StringComparison.Ordinal);
            Assert.True(iTry > iCatch, "NotifyMoveVerdict 必须在 try 块内（登记后抛异常会丢弃已登记暂存）");
        }

        [Fact]
        public void G3_RestoreStashedDoubleFailureNeverSilentlyDrops()
        {
            // R3-3：原格 AddItem 与回落 AddItem 都失败后，不得只 AuditWarn 放弃（静默销毁）——必须走兜底写回。
            string patches = StripComments(ReadSource("src", PatchesFile));
            string restore = ExtractMethodBody(patches, "internal static void RestoreStashed(Stash stash)");
            Assert.Contains("stash.Source.AddItem(it, it.m_gridPos)", restore);
            Assert.Contains("stash.Source.AddItem(it)", restore);
            Assert.Contains("ForceRestoreToSource(stash.Source, it)", restore);

            // 兜底写回不静默：走反射 m_inventory（ItemDrop.DropItem 被 PatchSoulDrop 拦，无干净落地路径）+ catch 直写日志
            string force = ExtractMethodBody(patches, "private static void ForceRestoreToSource(Inventory source, ItemDrop.ItemData item)");
            Assert.Contains("s_inventoryField.GetValue(source)", force);
            Assert.Contains("list.Add(item)", force);
            Assert.Contains("DouluoPlugin.Log.LogWarning", force);
            // MINOR-1：钉死反射目标字面量（与 static ctor 探测目标一字不差），改错任何一处仍会被抓到
            Assert.Contains("\"m_inventory\"", force);
            Assert.Contains("\"Changed\"", force);
        }

        [Fact]
        public void G3_GroundPickupGuardsCoverInteractAndAutoPickup()
        {
            string patches = StripComments(ReadSource("src", PatchesFile));
            // ① E 键：ItemDrop.Interact
            Assert.Contains("[HarmonyPatch(typeof(ItemDrop), \"Interact\")]", patches);
            string interact = ExtractMethodBody(patches, "static bool Prefix(ItemDrop __instance, Humanoid character, bool repeat, ref bool __result)");
            Assert.Contains("__result = false;", interact);
            Assert.Contains("player != Player.m_localPlayer", interact);
            // ② 自动拾取：Humanoid.Pickup（拦在 AddItem 之前，连带省掉原版 $msg_noroom）
            Assert.Contains("\"Pickup\", new Type[] { typeof(GameObject), typeof(bool), typeof(bool) }", patches);
            string pickup = ExtractMethodBody(patches, "static bool Prefix(Humanoid __instance, GameObject go, ref bool __result)");
            Assert.Contains("__result = false;", pickup);
            Assert.Contains("IsSoulboundGroundItem(drop)", pickup);
        }

        [Fact]
        public void G3_NoSourceLayerCannotUseContainsItemCriterion()
        {
            // R1 根因防回归：拿不到来源的公开 AddItem 兜底层，不得再用「物品是否已在目标背包」当判据
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = ExtractMethodBody(skill, "public static bool AllowSoulboundTransfer(Inventory inv, ItemDrop.ItemData item)");
            Assert.DoesNotContain("ContainsItem(", body);
            Assert.DoesNotContain("own.ContainsItem", body);
            // 兜底层仍必须放行自己的归还路径（MoveAll 暂存件原格归还）
            Assert.Contains("SuppressSoulboundTransferGuard", body);
            // 但容器方向仍拦（既有 no_move 语义不许丢）
            Assert.Contains("L.T(\"soulbound_no_move\")", body);
        }

        [Fact]
        public void G3_SingleSourceThrottleAndSoulboundIdentity()
        {
            string patches = StripComments(ReadSource("src", PatchesFile));
            // 提示单源：所有守卫都走 NotifyMoveVerdict，且节流常量只有一处
            Assert.Equal(1, CountOf(patches, "private const float NoticeInterval"));
            Assert.Contains("internal static void NotifyMoveVerdict(SoulGearDeathRules.GearMoveVerdict verdict)", patches);
            Assert.True(CountOf(patches, "SoulGearDeathPatches.NotifyMoveVerdict(") >= 4,
                "四个来源守卫（拖放/两重载移动/MoveAll/地面）都应走同一提示入口");

            // 武魂身份判定单源：不允许 patch 文件再自带一份 dd_soulbound 字符串探测
            Assert.DoesNotContain("ContainsKey(\"dd_soulbound\")", patches);
            Assert.Contains("SkillSystem.IsSoulboundItem(", patches);
        }

        [Fact]
        public void G3_SummonChainIsNotBlockedBecauseItemIsMarkedAfterAdding()
        {
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = ExtractMethodBody(skill, "public static void RefreshSoulWeapon(SoulState soul, Player player, bool force, bool equip, bool silent = false)");
            int iAdd = body.IndexOf("var item = AddSoulItem(inv, soul, want);", StringComparison.Ordinal);
            int iMark = body.IndexOf("item.m_customData[\"dd_soulbound\"] = \"1\";", StringComparison.Ordinal);
            Assert.True(iAdd >= 0, "找不到 AddSoulItem 调用");
            Assert.True(iMark >= 0, "找不到 dd_soulbound 打标");
            Assert.True(iAdd < iMark, "必须「先加物品后打标」，否则新建武魂会被自己的禁取守卫拦下");
        }

        // ============================================================================================
        // C. 本地化
        // ============================================================================================

        [Fact]
        public void Localization_DeathGoneKeyExistsInBothLanguages()
        {
            L.UseEnglish = false;
            Assert.Equal("武魂已随死亡消散，请重新召唤", L.T("soulbound_death_gone"));
            L.UseEnglish = true;
            string en = L.T("soulbound_death_gone");
            Assert.NotEqual("soulbound_death_gone", en);
            Assert.False(string.IsNullOrWhiteSpace(en));
        }

        [Fact]
        public void Localization_KeysDeclaredLiterallyAndConsumedLiterally()
        {
            string loc = ReadSource("src", "Core", "Localization.cs");
            Assert.Contains("{ \"soulbound_death_gone\"", loc);
            Assert.Contains("{ \"soulbound_no_move\"", loc);

            string patches = StripComments(ReadSource("src", PatchesFile));
            Assert.Contains("L.T(\"soulbound_death_gone\")", patches);
            Assert.Contains("L.T(\"soulbound_no_move\")", patches);
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            Assert.Contains("L.T(\"soulbound_no_move\")", skill);
        }

        // ============================================================================================
        // helpers（仿 HudBarAlignLockTests：剔注释 → 花括号配平提取方法体，失败显式 Assert）
        // ============================================================================================

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>按花括号配平切方法体；签名不存在或花括号不闭合时显式失败（不静默返回空串）。</summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
