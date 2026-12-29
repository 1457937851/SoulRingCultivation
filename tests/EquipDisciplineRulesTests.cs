using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8 武魂装备纪律波（m8-equipdiscipline，尘 2026-12-01 拍板）测试。
    ///
    /// 裁决 → 锁（①「武器切换自动收起」已随留包门禁 D 片删除，改由技能粒度施法门取代；
    /// 本类留一条删除回归锁 SourceLock_AutoStowChainIsGone 防 ① 回潮）：
    ///   ② 甲三件（W11/W12/W13）开启期间禁手动卸 + 禁同槽换装顶替；盾 W18 自由卸；
    ///   ③ 无新 cfg·ZDO·CSV；HasSoulbound「持有」语义不改。
    ///
    /// 口径（仓库既有教训）：**文本存在性锁 ≠ 行为锁**。核心判定全部抽成
    /// <see cref="EquipDisciplineRules"/> 纯函数并做数值/真值断言，源码锁只负责「宿主真的调了它、
    /// 且调用方向没被反写」两件事。所有源码锁断言前先剔注释（注释里写着同样的字样会误命中）。
    /// </summary>
    // M-1（双轴审查）：本类断言 L.UseEnglish 开关（DisciplineMessages_RenderBothLocales_*），
    // 与 LocalizationTests 等 18 个改语言态的测试类同放 StaticRuntimeState collection 串行，
    // 漏挂会与注入残留互踩出随机红。
    [Collection("StaticRuntimeState")]
    public sealed class EquipDisciplineRulesTests
    {
        private const string SkillSystemFile = "SkillSystem.cs";
        private const string CoreRulesFile = "Core/EquipDisciplineRules.cs";


        // ================================================================================
        // 1. 裁决②：甲三件禁卸 / 禁顶替
        // ================================================================================

        [Theory]
        // 甲系开启 + 手动 + 魂绑 + 头/胸/腿 → 拦
        [InlineData(true,  EquipCallOrigin.Manual,      true,  6,  true)]   // Helmet
        [InlineData(true,  EquipCallOrigin.Manual,      true,  7,  true)]   // Chest
        [InlineData(true,  EquipCallOrigin.Manual,      true,  11, true)]   // Legs
        // 盾 = Shield(5)：尘明确裁决自由卸 → 放行
        [InlineData(true,  EquipCallOrigin.Manual,      true,  5,  false)]
        // 武器类手持件（裁决①走收起、不归禁卸）→ 放行
        [InlineData(true,  EquipCallOrigin.Manual,      true,  3,  false)]   // OneHandedWeapon
        [InlineData(true,  EquipCallOrigin.Manual,      true,  4,  false)]   // Bow（弓/弩）
        [InlineData(true,  EquipCallOrigin.Manual,      true,  14, false)]   // TwoHandedWeapon
        [InlineData(true,  EquipCallOrigin.Manual,      true,  19, false)]   // Tool
        [InlineData(true,  EquipCallOrigin.Manual,      true,  17, false)]   // Shoulder 披风
        [InlineData(true,  EquipCallOrigin.Manual,      true,  18, false)]   // Utility 腰带
        [InlineData(true,  EquipCallOrigin.Manual,      true,  24, false)]   // Trinket 饰品
        // 非魂绑件（自由获得的同名护甲）→ 放行
        [InlineData(true,  EquipCallOrigin.Manual,      false, 7,  false)]
        // 撤销/系统路径 → 放行（U 收起、死亡墓碑、退世界、读档复位、换魂、dd 命令）
        [InlineData(true,  EquipCallOrigin.SystemDriven, true, 7,  false)]
        // 判定不了（第三方直调）→ 保守放行，绝不误伤
        [InlineData(true,  EquipCallOrigin.Unknown,      true, 7,  false)]
        // 甲系未开启 → 放行
        [InlineData(false, EquipCallOrigin.Manual,       true, 7,  false)]
        public void DenyManualUnequip_TruthTable(
            bool armorSoulActive, EquipCallOrigin origin, bool soulbound, int itemType, bool expected)
        {
            Assert.Equal(expected, EquipDisciplineRules.DenyManualUnequip(armorSoulActive, origin, soulbound, itemType));
        }

        [Theory]
        // 魂绑护甲占着该槽 + 手动 + 目标又是护甲 → 拦（槽位锁定，须先 U 收起）
        [InlineData(true,  EquipCallOrigin.Manual,      true,  6,  true)]
        [InlineData(true,  EquipCallOrigin.Manual,      true,  7,  true)]
        [InlineData(true,  EquipCallOrigin.Manual,      true,  11, true)]
        // 目标是盾 / 武器 / 非护甲 → 放行（换武器不打断，盾自由）
        [InlineData(true,  EquipCallOrigin.Manual,      true,  5,  false)]
        [InlineData(true,  EquipCallOrigin.Manual,      true,  3,  false)]
        [InlineData(true,  EquipCallOrigin.Manual,      true,  19, false)]
        // 该槽当前不是魂绑护甲（空槽 / 自由甲）→ 放行：允许往魂绑没占的槽加甲
        [InlineData(true,  EquipCallOrigin.Manual,      false, 6,  false)]
        [InlineData(true,  EquipCallOrigin.SystemDriven, true, 7,  false)]
        [InlineData(true,  EquipCallOrigin.Unknown,      true, 7,  false)]
        [InlineData(false, EquipCallOrigin.Manual,       true, 7,  false)]
        public void DenyEquipOver_TruthTable(
            bool armorSoulActive, EquipCallOrigin origin, bool slotSoulboundArmor, int targetType, bool expected)
        {
            Assert.Equal(expected, EquipDisciplineRules.DenyEquipOver(armorSoulActive, origin, slotSoulboundArmor, targetType));
        }

        [Theory]
        [InlineData("W11", true)]
        [InlineData("W12", true)]
        [InlineData("W13", true)]
        [InlineData("W18", false)]   // 盾：误拦即违令
        [InlineData("W01", false)]
        [InlineData("W07", false)]
        [InlineData("W22", false)]
        [InlineData("B05", false)]
        [InlineData("S01", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void ShouldMonitorArmorSoul_OnlyThreeArmorSouls(string soulId, bool expected)
        {
            Assert.Equal(expected, EquipDisciplineRules.ShouldMonitorArmorSoul(soulId));
        }

        // ================================================================================
        // 2. ItemType 表：甲三件 / 手持武器（含 Tool），且盾两头都不在
        // ================================================================================

        [Theory]
        [InlineData(6)] [InlineData(7)] [InlineData(11)]
        public void ArmorTypes_AreExactlyHelmetChestLegs(int itemType)
        {
            Assert.True(EquipDisciplineRules.IsArmorSlotType(itemType));
        }

        [Theory]
        // 盾 / 手持武器 / 其余全部不得进甲表（盾误拦 = 违令；手持件误入甲表会让收起判据错位）
        [InlineData(5)]  // Shield
        [InlineData(3)]  [InlineData(4)]  [InlineData(14)] [InlineData(15)] [InlineData(22)]
        [InlineData(9)]  [InlineData(17)] [InlineData(18)] [InlineData(19)] [InlineData(24)]
        [InlineData(0)]  [InlineData(1)]  [InlineData(2)]  [InlineData(13)]
        public void NonArmorTypes_AreNotArmor(int itemType)
        {
            Assert.False(EquipDisciplineRules.IsArmorSlotType(itemType));
        }

        [Theory]
        // 原版 IsWeapon() = {OneHanded 3, Bow 4, TwoHanded 14, TwoHandedLeft 22, Torch 15}
        [InlineData(3)] [InlineData(4)] [InlineData(14)] [InlineData(15)] [InlineData(22)]
        // Tool=19：原版 IsWeapon() 不含它，但 W15~W17 的魂绑手持正是 Tool —— 必须计入（取证注释）
        [InlineData(19)]
        public void HeldWeaponTypes_IncludeWeaponsAndTool(int itemType)
        {
            Assert.True(EquipDisciplineRules.IsHeldWeaponType(itemType));
        }

        [Theory]
        [InlineData(5)]   // Shield：盾不是「手持武器武魂」的收起对象
        [InlineData(6)] [InlineData(7)] [InlineData(11)] [InlineData(17)] [InlineData(18)]
        [InlineData(9)] [InlineData(24)] [InlineData(0)] [InlineData(1)] [InlineData(2)]
        public void HeldWeaponTypes_ExcludeShieldArmorAndMisc(int itemType)
        {
            Assert.False(EquipDisciplineRules.IsHeldWeaponType(itemType));
        }

        // ================================================================================
        // 3. 发起方分类（ClassifyFrame / MergeOrigin）——撤销路径永不拦的根据
        // ================================================================================

        [Theory]
        // 系统/撤销帧（原版）
        [InlineData("Player", "Load", false, EquipCallOrigin.SystemDriven)]
        [InlineData("Player", "EquipInventoryItems", false, EquipCallOrigin.SystemDriven)]
        [InlineData("Player", "CreateTombStone", false, EquipCallOrigin.SystemDriven)]
        [InlineData("Player", "UnequipDeathDropItems", false, EquipCallOrigin.SystemDriven)]
        [InlineData("Humanoid", "UnequipAllItems", false, EquipCallOrigin.SystemDriven)]
        [InlineData("Humanoid", "DropItem", false, EquipCallOrigin.SystemDriven)]   // MAJ-2：先 UnequipItem 再无条件 RemoveItem
        // 手动帧（原版）：背包格子/背包界面整类、右键使用、长按装备队列
        [InlineData("InventoryGrid", "DropItem", false, EquipCallOrigin.Manual)]
        [InlineData("InventoryGrid", "OnMouseDown", false, EquipCallOrigin.Manual)]
        [InlineData("InventoryGui", "OnSelectedItem", false, EquipCallOrigin.Manual)]
        [InlineData("InventoryGui", "OnReleasedItem", false, EquipCallOrigin.Manual)]
        [InlineData("Humanoid", "UseItem", false, EquipCallOrigin.Manual)]
        [InlineData("Humanoid", "ToggleEquipped", false, EquipCallOrigin.Manual)]
        [InlineData("Player", "ToggleEquipped", false, EquipCallOrigin.Manual)]
        [InlineData("Player", "UpdateActionQueue", false, EquipCallOrigin.Manual)]
        // 本 Mod 帧：装备列 UI = 手动；其余（撤销/自身重建/测试命令）= 系统
        [InlineData("CraftingTabEquipmentView", "OnSlotClicked", true, EquipCallOrigin.Manual)]
        [InlineData("SkillSystem", "RemoveSoulboundGear", true, EquipCallOrigin.SystemDriven)]
        [InlineData("ConsoleCommands", "DdUnequip", true, EquipCallOrigin.SystemDriven)]
        [InlineData("BeastForm", "Enter", true, EquipCallOrigin.SystemDriven)]
        // 未登记 → Unknown（宿主保守放行）
        [InlineData("SomeOtherMod", "DoThings", false, EquipCallOrigin.Unknown)]
        [InlineData("Player", "Move", false, EquipCallOrigin.Unknown)]
        [InlineData("Attack", "Stop", false, EquipCallOrigin.Unknown)]
        [InlineData("", "Load", false, EquipCallOrigin.Unknown)]
        [InlineData(null, null, false, EquipCallOrigin.Unknown)]
        public void ClassifyFrame_MatchesRegisterTables(
            string typeName, string methodName, bool isMod, EquipCallOrigin expected)
        {
            Assert.Equal(expected, EquipDisciplineRules.ClassifyFrame(typeName, methodName, isMod));
        }

        [Fact]
        public void ClassifyFrame_PlayerLoadIsSystem_PlayerUseItemIsManual()
        {
            // 同一类型 Player 内两种粒度必须分开（登记粒度红线：只写类型名会把读档复位误判成手动）
            Assert.Equal(EquipCallOrigin.SystemDriven, EquipDisciplineRules.ClassifyFrame("Player", "Load", false));
            Assert.Equal(EquipCallOrigin.Manual, EquipDisciplineRules.ClassifyFrame("Player", "ToggleEquipped", false));
            // 取证：UseItem 声明在 **Humanoid**（humanoid_ilspy.cs:889，非虚）——Player 版本不存在；
            // 把登记宿主类型写成 Player.UseItem 就是死条目（拦不到任何调用），本条锁钉住真实宿主类型。
            Assert.Equal(EquipCallOrigin.Manual, EquipDisciplineRules.ClassifyFrame("Humanoid", "UseItem", false));
            Assert.Equal(EquipCallOrigin.Unknown, EquipDisciplineRules.ClassifyFrame("Player", "UseItem", false));
            // ToggleEquipped 是 protected virtual 且 Player 重写（_tmp_player.cs:7274）⇒ 两宿主都登记
            Assert.Equal(EquipCallOrigin.Manual, EquipDisciplineRules.ClassifyFrame("Humanoid", "ToggleEquipped", false));
            // Mod 帧走「默认 SystemDriven」规则（本 Mod 的卸/装调用一律不经纪律拦截），不查原版表
            Assert.Equal(EquipCallOrigin.SystemDriven, EquipDisciplineRules.ClassifyFrame("Player", "Load", true));
        }

        [Fact]
        public void MergeOrigin_ManualWinsThenSystemThenUnknown()
        {
            Assert.Equal(EquipCallOrigin.Manual,
                EquipDisciplineRules.MergeOrigin(EquipCallOrigin.SystemDriven, EquipCallOrigin.Manual));
            Assert.Equal(EquipCallOrigin.Manual,
                EquipDisciplineRules.MergeOrigin(EquipCallOrigin.Manual, EquipCallOrigin.Unknown));
            Assert.Equal(EquipCallOrigin.SystemDriven,
                EquipDisciplineRules.MergeOrigin(EquipCallOrigin.Unknown, EquipCallOrigin.SystemDriven));
            Assert.Equal(EquipCallOrigin.Unknown,
                EquipDisciplineRules.MergeOrigin(EquipCallOrigin.Unknown, EquipCallOrigin.Unknown));
            // 自反 + 幂等（归并是逐帧累加的，重复喂同一帧不得改变结论）
            var o = EquipCallOrigin.Manual;
            Assert.Equal(o, EquipDisciplineRules.MergeOrigin(o, o));
        }

        [Fact]
        public void SystemOverrideFrame_OnlyDropItem_AndBypassesManualPriority()
        {
            // MAJ-2：`Humanoid.DropItem` 先 UnequipItem（void）再**无条件** RemoveItem ⇒ 卸下步若被拦，
            // 物品出包而槽字段仍指向它（脏引用，比放行更坑）。故它是「整链强制系统」帧，宿主预扫命中即短路。
            Assert.True(EquipDisciplineRules.IsSystemOverrideFrame("Humanoid", "DropItem"));
            Assert.False(EquipDisciplineRules.IsSystemOverrideFrame("Humanoid", "UnequipItem"));
            Assert.False(EquipDisciplineRules.IsSystemOverrideFrame("Humanoid", "EquipItem"));
            Assert.False(EquipDisciplineRules.IsSystemOverrideFrame("InventoryGrid", "DropItem"));
            Assert.False(EquipDisciplineRules.IsSystemOverrideFrame(null, null));
            Assert.False(EquipDisciplineRules.IsSystemOverrideFrame("humanoid", "dropitem"));   // Ordinal：不做大小写宽容
            // 归并语义本身不变：手动仍优先（正因如此才需要**绕过归并**的强制门）
            Assert.Equal(EquipCallOrigin.Manual,
                EquipDisciplineRules.MergeOrigin(EquipCallOrigin.Manual,
                    EquipDisciplineRules.ClassifyFrame("Humanoid", "DropItem", false)));
        }

        // ================================================================================
        // 4. 提示去抖（MessageHud 是队列，连发会刷屏）
        // ================================================================================

        [Theory]
        [InlineData(10f, -99f, true)]   // 首次（初值 -99）必发
        [InlineData(10f, 9f, false)]    // 1.0s < 1.2s 窗口 → 吞
        [InlineData(10f, 8.5f, true)]    // 远超窗口 → 发（用可精确表示的数，避开 float 边界噪声）
        [InlineData(10f, 9.5f, false)]   // 0.5s → 吞
        [InlineData(10f, 2f, true)]     // 远超窗口 → 发
        [InlineData(1f, 5f, false)]     // 时钟回拨（换世界/暂停）→ 不发（不刷屏优先）
        public void ShouldShowMessage_UsesCoreDebounceWindow(float now, float last, bool expected)
        {
            Assert.Equal(expected, EquipDisciplineRules.ShouldShowMessage(now, last, EquipDisciplineRules.MessageDebounceSeconds));
        }

        [Fact]
        public void ShouldShowMessage_BoundaryIsExactlyTheWindow()
        {
            // 边界单独测：last=0 时 now==窗 应发，半窗应发不出（用 0 做基准避开减法精度噪声）
            float w = EquipDisciplineRules.MessageDebounceSeconds;
            Assert.True(EquipDisciplineRules.ShouldShowMessage(w, 0f, w));
            Assert.False(EquipDisciplineRules.ShouldShowMessage(w * 0.5f, 0f, w));
        }

        [Fact]
        public void MessageDebounceWindow_IsPositiveAndSane()
        {
            // 去抖窗口必须 >0 且 ≤3s：设成 0 等于没去抖，设得过大则「再次操作无反馈」像 bug
            Assert.InRange(EquipDisciplineRules.MessageDebounceSeconds, 0.1f, 3f);
            Assert.True(EquipDisciplineRules.ShouldShowMessage(0f, 0f, 0f));   // 传 0 = 关闭去抖
        }

        // ================================================================================
        // 5. 文案：本地化键是唯一真源（Core 不存副本）
        // ================================================================================

        [Fact]
        public void DisciplineMessages_AreRegisteredInLocalizationTable()
        {
            string loc = StripComments(ReadSource("src", "Core", "Localization.cs"));
            Assert.Contains("{ \"soul_armor_locked\", new[] { \"武魂开启中，魂绑护甲不可卸下（先按 U 收起）\", \"Soul armor cannot be removed while the soul is active - press U to stow it first\" } }", loc);
        }

        [Fact]
        public void DisciplineMessages_RenderBothLocales_AndKeysMatchHostUsage()
        {
            // 行为锁：走真实 L.T 出口（不是只比字符串），两语都不得退化成键名
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                string zhArmor = L.T("soul_armor_locked");
                Assert.Equal("武魂开启中，魂绑护甲不可卸下（先按 U 收起）", zhArmor);

                L.UseEnglish = true;
                Assert.Equal("Soul armor cannot be removed while the soul is active - press U to stow it first", L.T("soul_armor_locked"));
            }
            finally { L.UseEnglish = orig; }

            // 宿主必须用这个键（写死中文串 = 第二套文案源，违「Core 默认值禁两份」同族教训）
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            Assert.Contains("L.T(\"soul_armor_locked\")", ss);
            Assert.DoesNotContain("ShowMsg(\"武魂开启中", ss);
            string view = StripComments(ReadSource("src", "CraftingTabEquipmentView.cs"));
            Assert.Contains("L.T(\"soul_armor_locked\")", view);
        }

        // ================================================================================
        // 6. 源码锁：手持件判据（C 片施法门依赖）与 ① 删除回归
        // ================================================================================

        [Fact]
        public void SourceLock_AutoStowChainIsGone()
        {
            // D 片（器武魂留包门禁）：①「每帧观测手持 → 0.2s 后删件收起」整条链已删除，改由技能粒度
            // 施法门（SkillCastCapabilityRules.ShouldDenyUnarmedCast）接手「留包即可」。
            // 本锁防回潮：任一被删符号复活即红；同时钉住 C 片依赖的两个手持函数仍在（删了 C 片编译不过）。
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            Assert.DoesNotContain("TickEquipDiscipline", ss);
            Assert.DoesNotContain("s_soulHandEverEquipped", ss);
            Assert.DoesNotContain("s_lastHoldingTime", ss);
            Assert.DoesNotContain("s_lastStowMsg", ss);
            Assert.DoesNotContain("ClearEverEquipped", ss);
            Assert.DoesNotContain("soul_stow_switch_weapon", ss);

            string core = StripComments(ReadSource("src", CoreRulesFile));
            Assert.DoesNotContain("ShouldMonitorHand(", core);
            Assert.DoesNotContain("StowGraceSeconds", core);
            Assert.DoesNotContain("LatchEverEquipped(", core);
            Assert.DoesNotContain("ShouldAutoStow(", core);

            string loc = StripComments(ReadSource("src", "Core", "Localization.cs"));
            Assert.DoesNotContain("soul_stow_switch_weapon", loc);

            string dd = StripComments(ReadSource("src", "DouluoDalu.cs"));
            Assert.DoesNotContain("TickEquipDiscipline", dd);

            // 反面对照（C 片施法门 / HUD 手持判据的依赖，必留）
            Assert.Contains("public static ItemDrop.ItemData FindSoulboundHandItem(Player player)", ss);
            Assert.Contains("private static bool IsHoldingSoulboundHandItem(Player player, ItemDrop.ItemData bound)", ss);
            Assert.Contains("IsHoldingSoulboundHandItem(player, FindSoulboundHandItem(player))", ss);
        }

        [Fact]
        public void SourceLock_SoulboundHandItemLookupIncludesTool_NotReusingFindSoulboundWeapon()
        {
            // 取证要点：原版 ItemData.IsWeapon() 不含 Tool=19，复用 FindSoulboundWeapon 会让 W15~W17 的手持判据落空
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            string body = ExtractMethodBody(ss, "public static ItemDrop.ItemData FindSoulboundHandItem(Player player)");
            Assert.Contains("EquipDisciplineRules.IsHeldWeaponType((int)it.m_shared.m_itemType)", body);
            Assert.DoesNotContain("it.IsWeapon()", body);
            Assert.DoesNotContain("FindSoulboundWeapon(player)", body);
        }

        [Fact]
        public void SourceLock_HoldingCheckUsesHandSlotsAndHiddenSlots_NotGetCurrentWeapon()
        {
            // GetCurrentWeapon() 空手时回落 m_unarmedWeapon（爪/防具态污染读数）⇒ 手持判据禁用
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            string body = ExtractMethodBody(ss, "private static bool IsHoldingSoulboundHandItem(Player player, ItemDrop.ItemData bound)");
            Assert.DoesNotContain("GetCurrentWeapon(", body);
            Assert.Contains("PatchSoulAttackGate.GetRightItem(player) == bound", body);
            Assert.Contains("PatchSoulAttackGate.GetLeftItem(player) == bound", body);
            // 上工作台/上床/游泳的原版 HideHandItems 把手持搬进隐藏槽：漏判会瞬态假阴（施法门误拒 / HUD 瞬灰）
            Assert.Contains("s_hiddenRightItemField", body);
            Assert.Contains("s_hiddenLeftItemField", body);
        }

        // ================================================================================
        // 7. 源码锁：裁决② 两闸门存在、判据齐全、拦截方向钉死
        // ================================================================================

        [Fact]
        public void SourceLock_UnequipGateCallsDenyManualUnequip_AndReturnsFalseWhenDenied()
        {
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            string body = ExtractMethodBody(ss, "static bool Prefix(Humanoid __instance, ItemDrop.ItemData item)");
            // 两条拦截的 Prefix 同名 ⇒ 取第一次出现（卸甲闸门）并验尾部锚点，防花括号截断假绿
            // m8-cleanup（m-7）：甲系武魂前置已提单点，闸门内只剩助手调用（禁再拷一段 if 链）
            Assert.Contains("SkillSystem.TryGetLocalArmorSoul(__instance, out _)", body);
            Assert.DoesNotContain("EquipDisciplineRules.ShouldMonitorArmorSoul", body);
            // m8-cleanup（m-6）：断言的三个前置全传真值（禁再写常量 true 造成「宿主早退 + Core 判据」双门禁）
            Assert.Contains("EquipDisciplineRules.DenyManualUnequip(armorSoulActive, origin, isSoulbound, type)", body);
            Assert.DoesNotContain("DenyManualUnequip(true", body);
            Assert.DoesNotContain("if (!SkillSystem.IsSoulboundItem(item)) return true;", body);
            Assert.DoesNotContain("if (!EquipDisciplineRules.IsArmorSlotType(type)) return true;", body);
            Assert.Contains("return false;", body);
            Assert.True(body.EndsWith("}"), "卸甲闸门方法体花括号不闭合（提取被截断）");
        }

        [Fact]
        public void SourceLock_SwapGateCallsDenyEquipOver_WithSoulboundOccupantCheck()
        {
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            int gate = ss.IndexOf("public static class PatchSoulArmorSwapGate", StringComparison.Ordinal);
            Assert.True(gate > 0, "找不到换装顶替闸门 PatchSoulArmorSwapGate");
            // 补丁属性写在类名**上方**：往回拓 200 字取宿主签名锚点（只往后的 region 偷不到它）
            int head = Math.Max(0, gate - 200);
            Assert.Contains("[HarmonyLib.HarmonyPatch(typeof(Humanoid), \"EquipItem\")]", ss.Substring(head, gate - head));
            // m-8：按花括号配平取类体（原固定 2600 字窗口在类体增长后会截断 → 假绿）
            string region = ExtractMethodBody(ss, "public static class PatchSoulArmorSwapGate", gate);
            Assert.True(region.EndsWith("}"), "换装闸门类体花括号不闭合（提取被截断）");
            // m8-cleanup（m-6）：三前置（甲系武魂 / 槽位占用魂绑 / 槽位类型）全传真值，拦不拦只由 Core 判
            Assert.Contains("EquipDisciplineRules.DenyEquipOver(armorSoulActive, origin, slotCurrentSoulboundArmor, type)", region);
            Assert.DoesNotContain("DenyEquipOver(true", region);
            // 只拦「槽位当前正被魂绑护甲占据」的情况：占用者判定 + 读槽单源复用（禁第二套取值）
            Assert.Contains("SkillSystem.GetArmorSlotItem(p, type)", region);
            Assert.Contains("SkillSystem.IsSoulboundItem(occupant)", region);
            Assert.Contains("bool slotCurrentSoulboundArmor =", region);
            Assert.Contains("return false;", region);
            // m8-cleanup（m-6）：宿主不得再拿 Core 前置提前 return（槽位类型/魂绑判定只属 DenyEquipOver）
            Assert.DoesNotContain("if (!EquipDisciplineRules.IsArmorSlotType(type)) return true;", region);
            Assert.DoesNotContain("if (occupant == null || occupant == item) return true;", region);
        }

        [Fact]
        public void SourceLock_ArmorGatePreconditionIsSinglePoint()
        {
            // m8-cleanup（m-7）：「本地玩家 + 甲系武魂开启」只允许一个实现点（SkillSystem.TryGetLocalArmorSoul）。
            // 去注释后计数恰 3：1 处定义 + 2 处闸门调用；任一侧复写回来（5 连 if 链）都会红。
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            Assert.Equal(3, CountOf(ss, "TryGetLocalArmorSoul("));
            Assert.Equal(1, CountOf(ss, "internal static bool TryGetLocalArmorSoul(Humanoid inst, out SoulState soul)"));
            string helper = ExtractMethodBody(ss, "internal static bool TryGetLocalArmorSoul(Humanoid inst, out SoulState soul)");
            Assert.True(helper.EndsWith("}"), "前置单点助手花括号不闭合（提取被截断）");
            Assert.Contains("inst != Player.m_localPlayer", helper);
            Assert.Contains("SoulState.Local ?? SoulState.Ensure(p)", helper);
            Assert.Contains("s.SoulCategory != \"weapon\"", helper);
            Assert.Contains("EquipDisciplineRules.ShouldMonitorArmorSoul(s.SoulId)", helper);
            // 助手只取名真值，拦截决定必须回 Core（m-6）：助手体内禁出现 Deny* 调用
            Assert.DoesNotContain("DenyManualUnequip", helper);
            Assert.DoesNotContain("DenyEquipOver", helper);
        }

        [Fact]
        public void SourceLock_BothGatesClassifyOrigin()
        {
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            // 两个补丁都必须先归并发起方再判拦（漏掉 origin 就等于把撤销路径一起拦死）。
            // 名字按闸门 m-9 订正（原名 _AndNeverDenyBeforeIt 与实际断言不符）。
            Assert.Equal(2, CountOf(ss, "EquipDisciplineRuntime.ClassifyOrigin(typeof(PatchSoulArmor"));
            // 两个纪律闸门都要 Priority.First（跑在同宿槽位重排补丁之前）；断言与命名对齐为恰 2 处
            Assert.Equal(2, CountOf(ss, "[HarmonyLib.HarmonyPriority(HarmonyLib.Priority.First)]"));
        }

        [Fact]
        public void SourceLock_DropItemChainForcesSystemDriven()
        {
            // MAJ-2 宿主侧：ClassifyOrigin 必须先整栈预扫 IsSystemOverrideFrame，命中即短路归 SystemDriven，
            // 且预扫必须排在 MergeOrigin 之前——否则拖拽丢地链里的 InventoryGrid/InventoryGui 手动帧仍会赢。
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            string body = ExtractMethodBody(ss, "internal static EquipCallOrigin ClassifyOrigin(Type selfType)");
            Assert.Contains("EquipDisciplineRules.IsSystemOverrideFrame(", body);
            int pre = body.IndexOf("IsSystemOverrideFrame(", StringComparison.Ordinal);
            int early = body.IndexOf("return EquipCallOrigin.SystemDriven;", StringComparison.Ordinal);
            int merge = body.IndexOf("EquipDisciplineRules.MergeOrigin(", StringComparison.Ordinal);
            Assert.True(pre > 0, "ClassifyOrigin 缺 DropItem 强制帧预扫（MAJ-2）");
            Assert.True(early > pre, "预扫命中后必须直接 return SystemDriven（不得落入手动优先归并）");
            Assert.True(merge > early, "预扫必须排在 MergeOrigin 之前，否则手动优先仍会赢");
            // N-3②（对抗找茬 id 8787）：预扫实参逐行锁——第二实参必须是 of.Name（方法名）。
            // 变异「改成 (ot.Name, ot.Name)」曾仍绿（拿类型名当方法名喂进去，DropItem 帧永远不命中）；
            // 现在只要第二实参不是 of.Name（或写反成 ot.Name）就红。
            int call = body.IndexOf("EquipDisciplineRules.IsSystemOverrideFrame(", StringComparison.Ordinal);
            Assert.True(call > 0, "找不到预扫调用（N-3② 锁失效：调用点被挪走？）");
            int lineStart = body.LastIndexOf('\n', call) + 1;
            int lineEnd = body.IndexOf('\n', call);
            string callLine = body.Substring(lineStart, lineEnd - lineStart);
            Assert.Contains("IsSystemOverrideFrame(ot == null ? null : ot.Name, of.Name)", callLine);
            Assert.DoesNotContain("ot.Name, ot.Name", callLine);
        }

        [Fact]
        public void SourceLock_DropActionGateBlocksSoulboundWholeAction()
        {
            // N-1（对抗找茬 id 8787）：魂绑装备丢地必须在 `Humanoid.DropItem` 前缀把**整个动作**拒掉。
            // 原版顺序 = UnequipItem → inventory.RemoveItem（物品已出包）→ ItemDrop.DropItem → itemDrop.OnPlayerDrop()；
            // 只靠 PatchSoulDrop 拦落地步 → itemDrop 为 null ⇒ NRE + 物品永久消失 + form:weapon: 残留。
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            Assert.Contains("[HarmonyLib.HarmonyPatch(typeof(Humanoid), \"DropItem\")]", ss);
            string body = ExtractMethodBody(ss, "public static class PatchSoulDropActionGate\n");
            Assert.Contains("SkillSystem.IsSoulboundItem(item)", body);          // 魂绑判定单源
            Assert.DoesNotContain("ContainsKey(\"dd_soulbound\")", body);        // 禁内联复制
            Assert.Contains("__result = false;", body);                          // bool 返回契约（调用方当失败处理）
            Assert.Contains("return false;", body);
            Assert.Contains("__instance != Player.m_localPlayer", body);        // 只拦本机玩家，远程不抢刀
            // 去抖走本波单源时钟（1.2s），防连点刷屏
            Assert.Contains("EquipDisciplineRuntime.ShowDebounced(ref EquipDisciplineRuntime.s_lastDropDeniedMsg", body);
            // 第二层未动：PatchSoulDrop 仍挂 ItemDrop.DropItem 且仍拦成 null
            Assert.Contains("[HarmonyLib.HarmonyPatch(typeof(ItemDrop), \"DropItem\")]", ss);
            string legacy = ExtractMethodBody(ss, "public static class PatchSoulDrop\n");
            Assert.Contains("__result = null;", legacy);
            Assert.Contains("return false;", legacy);
        }

        [Fact]
        public void SourceLock_EquipmentViewGatePassesManualOrigin()
        {
            // 装备列点击卸甲：UI 自带手动语义，直接喂 Manual（不等栈归并），且共用同一 Core 判据
            string view = StripComments(ReadSource("src", "CraftingTabEquipmentView.cs"));
            string body = ExtractMethodBody(view, "private void OnSlotClicked(int idx)");
            Assert.Contains("EquipDisciplineRules.DenyManualUnequip(armorSoulActive, EquipCallOrigin.Manual,", body);
            Assert.Contains("EquipDisciplineRules.ShouldMonitorArmorSoul(dsc.SoulId)", body);
            Assert.Contains("SkillSystem.ShowEquipDisciplineMsg(L.T(\"soul_armor_locked\"));", body);
            // 拦截必须在真正的卸下调用之前（先 return 再 p.UnequipItem）
            Assert.True(body.IndexOf("DenyManualUnequip(", StringComparison.Ordinal)
                        < body.IndexOf("p.UnequipItem(item, true);", StringComparison.Ordinal),
                "装备列闸门必须跑在 UnequipItem 之前");
        }

        // ================================================================================
        // 8. 源码锁：去抖时钟复位（退世界 / 重生）
        // ================================================================================

        [Fact]
        public void SourceLock_DisciplineDebounceClocksResetOnExitWorld()
        {
            // ① 的锁存旗 / 宽限时间戳已随 D 片删除；留下的两个去抖时钟（甲禁卸提示 / 丢地拒绝提示）
            // 仍必须由 Reset() 统一复位，初值走 NoMessageYet 单源（m-5：禁各写裸 -99f）。
            string ss = StripComments(ReadSource("src", SkillSystemFile));

            // 退世界/重生：走 Reset()（两个去抖时钟一起复位）
            string reset = ExtractMethodBody(ss, "public static void ResetOnExitWorld(Player player)");
            Assert.Contains("EquipDisciplineRuntime.Reset();", reset);
            string resetBody = ExtractMethodBody(ss, "internal static void Reset()");
            Assert.Contains("s_lastArmorLockMsg = NoMessageYet;", resetBody);
            Assert.Contains("s_lastDropDeniedMsg = NoMessageYet;", resetBody);   // N-1 丢地拒绝提示去抖位
            Assert.DoesNotContain("s_lastStowMsg", resetBody);

            // m-5：去抖初值单源——运行时类体内除常量声明外不得再出现裸 -99f
            string runtime = ExtractMethodBody(ss, "internal static class EquipDisciplineRuntime");
            Assert.Contains("internal const float NoMessageYet = -99f;", runtime);
            Assert.Equal(1, CountOf(runtime, "-99f"));
            Assert.Contains("s_lastArmorLockMsg = NoMessageYet;", runtime);
            Assert.Contains("s_lastDropDeniedMsg = NoMessageYet;", runtime);
            Assert.DoesNotContain("s_lastStowMsg", runtime);
        }

        [Fact]
        public void SourceLock_RerollAndSetSoulStillRouteThroughRemoveSoulboundGear()
        {
            // 换魂两条路径必须继续走统一撤销（唯一撤销单源）；另开一条撤销 = 第二套撤销逻辑，本锁把它抓住
            string dd = StripComments(ReadSource("src", "DouluoDalu.cs"));
            Assert.Contains("SkillSystem.RemoveSoulboundGear(player);", dd);
            string cc = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            Assert.Contains("SkillSystem.RemoveSoulboundGear(p);", cc);
        }

        // ================================================================================
        // 9. 红线：HasSoulbound 持有语义未改 / 未碰点数池写入循环 / 无新 cfg·ZDO·CSV
        // ================================================================================

        [Fact]
        public void SourceLock_HasSoulboundKeepsHoldingSemantics()
        {
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            string body = ExtractMethodBody(ss, "public static bool HasSoulbound(Player player)");
            // 仍是「扫背包全部物品」的持有语义（裁决③：不改；纪律由两机制执行）
            Assert.Contains("player.GetInventory().GetAllItems()", body);
            Assert.Contains("dd_soulbound", body);
            Assert.DoesNotContain("GetEquippedItems()", body);
            Assert.DoesNotContain("m_equipped", body);
        }

        [Fact]
        public void SourceLock_NoNewConfigKey_ZdoOrCsvIdentity_FromThisWave()
        {
            // 本波零换包边界：不加 cfg 键 / 不写 ZDO / 不动四表
            string core = ReadSource("src", CoreRulesFile);
            Assert.DoesNotContain("ConfigEntry", core);
            Assert.DoesNotContain("ZDO", core);
            Assert.DoesNotContain(".csv", core);
            string diffed = ReadSource("src", SkillSystemFile);
            Assert.DoesNotContain("zdo.Set(\"dd_equip", diffed, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void SourceLock_VitalGuardWriteLoopUntouched()
        {
            // 护栏加固波（m8-vitalguard）区域禁碰：Core 单源写入口径不得被本波复制/改写。
            // 计数断言必须落在「本波纪律新增区」而非全文：main 在 SkillSystem.Apply* 附近本就有一处
            // 合法写入调用（点数池单源，:2819 一带），全文 ==0 会误红、全文 >=0 是恒真空壳（闸门 ADV-3）。
            // D 片后 ① 的 tick 已删，纪律区 = 发起方分类 + 两个手持判定函数。
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            string discipline = ExtractMethodBody(ss, "internal static EquipCallOrigin ClassifyOrigin(Type selfType)")
                + ExtractMethodBody(ss, "public static ItemDrop.ItemData FindSoulboundHandItem(Player player)")
                + ExtractMethodBody(ss, "private static bool IsHoldingSoulboundHandItem(Player player, ItemDrop.ItemData bound)");
            // 纪律新增区写入循环调用数必须恰好 0（真断言，不再是恒真式）
            Assert.Equal(0, CountOf(discipline, "ApplyBonusToLedger("));
            Assert.DoesNotContain("StatusRequest", discipline);
        }

        [Fact]
        public void SourceLock_OriginWalkSkipFramesIsZero()
        {
            // BLK-1（闸门）：ClassifyOrigin 必须从**栈顶第一帧**起走。
            // 自帧（ClassifyOrigin 自己 + 补丁 Prefix + Harmony 中转）由 selfType / DynamicMethod / 匿名类过滤剔除，
            // 任何非 0 的 skipFrames 都会连带吃掉贴近 EquipItem/UnequipItem 的手动帧：
            //   InventoryGui.OnSelectedItem ← InventoryGrid.OnLeftDown（Ctrl+点击「移动到容器」/ 拖拽释放到网格）
            //   只比栈顶高 2 层 → skip=6 时全落在被跳区间 → Unknown → 保守放行 → 裁决②在该路径静默失效。
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            string body = ExtractMethodBody(ss, "internal static EquipCallOrigin ClassifyOrigin(Type selfType)");
            Assert.Contains("new System.Diagnostics.StackTrace(0, false)", body);
            Assert.DoesNotContain("StackTrace(6", body);

            // 泛化锁：全仓任何 StackTrace(skipFrames, …) 的首个实参都必须是字面量 0（禁魔数回潮）。
            int scanned = 0;
            for (int i = 0; i < ss.Length; i++)
            {
                int at = ss.IndexOf("StackTrace(", i, StringComparison.Ordinal);
                if (at < 0) break;
                int arg = at + "StackTrace(".Length;
                while (arg < ss.Length && (ss[arg] == ' ' || ss[arg] == '\t')) arg++;
                Assert.True(arg < ss.Length, "StackTrace( 后缺少实参（源码截断？）");
                string head = ss.Substring(arg, Math.Min(12, ss.Length - arg));
                // 无参 new StackTrace() 等价 skip=0，允许
                if (!head.StartsWith(")", StringComparison.Ordinal))
                {
                    Assert.True(head.StartsWith("0", StringComparison.Ordinal),
                        "StackTrace 首个实参 skipFrames 必须是 0（否则吃掉贴近 EquipItem 的手动帧），实际起始：" + head);
                }
                scanned++;
                i = arg;
            }
            Assert.True(scanned >= 1, "未找到任何 StackTrace 调用（BLK-1 锁失效：调用点被挪走？）");
        }

        [Fact]
        public void SourceLock_EquipmentColumnUsesSoulboundSingleSource()
        {
            // 闸门 ADV-1：装备列 UI 曾内联一份 dd_soulbound 判定（「同语义两处各写」根因）。
            // 本波触碰的文件里魂绑身份只准走 SkillSystem.IsSoulboundItem，禁再拷一份 ContainsKey。
            // （历史遗留的内联判定在其他文件/其他波，不在本锁范围：只钉本波触碰的 UI 文件。）
            string ui = StripComments(ReadSource("src", "CraftingTabEquipmentView.cs"));
            Assert.Contains("SkillSystem.IsSoulboundItem(", ui);
            Assert.DoesNotContain("ContainsKey(\"dd_soulbound\")", ui);
        }

        // ================================================================================
        // 10. 一致性：纪律文件里不得出现「盾」进甲表 / 手写类型号绕过 Core
        // ================================================================================

        [Fact]
        public void SourceLock_ShieldNeverEntersArmorOrHeldTables()
        {
            string core = StripComments(ReadSource("src", CoreRulesFile));
            // 甲表必须恰好头/胸/腿（Shield=5 一旦入表 → 盾被误拦，违反尘明确裁决）
            Assert.Contains("int[] s_armorTypes = { 6, 7, 11 };", core);
            // 手持表必须恰好 IsWeapon() ∪ Tool（盾 5 不得入表；15=Torch / 22=TwoHandedWeaponLeft 不误伤）
            Assert.Contains("int[] s_heldWeaponTypes = { 3, 4, 14, 15, 19, 22 };", core);
        }

        [Fact]
        public void SourceLock_NoHardcodedItemTypeNumbersInHostDiscipline()
        {
            // 宿主纪律代码不得写死 ItemType 数值（表在 Core 单源；写死数字是「同语义两处各写」根因）
            string ss = StripComments(ReadSource("src", SkillSystemFile));
            string find = ExtractMethodBody(ss, "public static ItemDrop.ItemData FindSoulboundHandItem(Player player)");
            string hold = ExtractMethodBody(ss, "private static bool IsHoldingSoulboundHandItem(Player player, ItemDrop.ItemData bound)");
            string joined = find + hold;
            Assert.DoesNotContain("== 6", joined);
            Assert.DoesNotContain("== 7", joined);
            Assert.DoesNotContain("== 11", joined);
            Assert.DoesNotContain("ItemType.Helmet", joined);
            Assert.Contains("EquipDisciplineRules.IsHeldWeaponType", joined);
        }

        // ================================================================================
        // helpers（与仓库源码锁类测试同口径：剔注释 + 花括号配平 + 失败显式）
        // ================================================================================

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <param name="startIndex">从该偏移起找签名（m-8：同一签名可能先出现在注释/别处，或要取指定位置之后的类体）。</param>
        private static string ExtractMethodBody(string text, string signature, int startIndex = 0)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature, startIndex);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
