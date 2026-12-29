using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 04：InventoryGui.m_crafting 五页签纯规则（切换 / 原版容器显隐快照 / 重开背包复位）
    // 与 9 槽双模式换位状态机（拖拽 BeginDrag→Drop 直接换位、点击两下高亮互换/再点自己取消）。
    // 纯 netstandard2.1，零 Unity 依赖，供离线 xUnit 锁定行为。
    // M8-17：MaxRings 参数化测试会短暂改写 SkillSlotRules.ConfiguredMaxSlots 静态注入点，
    // 本类（断言 SlotCount）同放 StaticRuntimeState collection 串行，杜绝跨类并行读到注入残留的假红窗口。
    [Collection("StaticRuntimeState")]
    public sealed class CraftingTabStateTests
    {
        private static bool[] AllTrue()
        {
            return new bool[] { true, true, true, true, true, true, true, true, true };
        }

        private static bool[] Mixed()
        {
            return new bool[] { true, false, true, true, false, false, true, false, true };
        }

        // ---------- 五页签分类规则 ----------

        [Fact]
        public void FiveTabs_OnlyOverviewRingsBonesAreModTabs()
        {
            Assert.False(CraftingTabRules.IsModTab(CraftingTab.Craft));
            Assert.False(CraftingTabRules.IsModTab(CraftingTab.Upgrade));
            Assert.True(CraftingTabRules.IsModTab(CraftingTab.Overview));
            Assert.True(CraftingTabRules.IsModTab(CraftingTab.Rings));
            Assert.True(CraftingTabRules.IsModTab(CraftingTab.Bones));
            Assert.True(CraftingTabRules.IsVanillaTab(CraftingTab.Craft));
            Assert.True(CraftingTabRules.IsVanillaTab(CraftingTab.Upgrade));
            Assert.False(CraftingTabRules.IsVanillaTab(CraftingTab.Overview));
            Assert.Equal(9, CraftingTabRules.VanillaContainerCount);
            Assert.Equal(CraftingTab.Craft, CraftingTabRules.ReopenDefaultTab);
        }

        // ---------- 页签切换与重开复位 ----------

        [Fact]
        public void SwitchToModTab_RequiresVanillaSuppression_SwitchBackDoesNot()
        {
            var st = new CraftingTabState();
            Assert.Equal(CraftingTab.Craft, st.ActiveTab);
            Assert.False(st.IsModTabActive);

            Assert.True(st.SwitchTo(CraftingTab.Overview));
            Assert.Equal(CraftingTab.Overview, st.ActiveTab);
            Assert.True(st.IsModTabActive);

            Assert.True(st.SwitchTo(CraftingTab.Bones));
            Assert.False(st.SwitchTo(CraftingTab.Craft));
            Assert.Equal(CraftingTab.Craft, st.ActiveTab);
            Assert.False(st.IsModTabActive);
        }

        [Fact]
        public void ReturnToVanillaTab_NonVanillaInput_FallsBackToCraft()
        {
            var st = new CraftingTabState();
            st.SwitchTo(CraftingTab.Bones);
            st.ReturnToVanillaTab(CraftingTab.Upgrade);
            Assert.Equal(CraftingTab.Upgrade, st.ActiveTab);
            // 非法入参（Mod 页签）不允许污染状态
            st.ReturnToVanillaTab(CraftingTab.Rings);
            Assert.Equal(CraftingTab.Craft, st.ActiveTab);
        }

        [Fact]
        public void SuppressSnapshot_SavedOnce_RepeatDoesNotOverwrite()
        {
            var st = new CraftingTabState();
            Assert.False(st.IsVanillaSuppressed);
            st.BeginSuppressVanilla(Mixed());
            Assert.True(st.IsVanillaSuppressed);
            // 重复压制（刷新时逐帧再隐藏）不得覆盖首次快照
            st.BeginSuppressVanilla(AllTrue());
            bool[] restore;
            Assert.True(st.TryTakeVanillaRestoreStates(out restore));
            Assert.Equal(Mixed(), restore);
            Assert.False(st.IsVanillaSuppressed);
        }

        [Fact]
        public void ResetOnInventoryReopen_RestoresSnapshot_AndReturnsToCraftTab()
        {
            var st = new CraftingTabState();
            st.SwitchTo(CraftingTab.Bones);
            st.BeginSuppressVanilla(Mixed());
            bool[] restore;
            Assert.True(st.ResetOnInventoryReopen(out restore));
            Assert.Equal(Mixed(), restore);
            Assert.Equal(CraftingTab.Craft, st.ActiveTab);
            Assert.False(st.IsModTabActive);
            Assert.False(st.IsVanillaSuppressed);
        }

        [Fact]
        public void ResetOnInventoryReopen_WithoutSuppress_ReturnsNoRestoreStates()
        {
            var st = new CraftingTabState();
            st.SwitchTo(CraftingTab.Rings);
            bool[] restore;
            Assert.False(st.ResetOnInventoryReopen(out restore));
            Assert.Null(restore);
            Assert.Equal(CraftingTab.Craft, st.ActiveTab);
        }

        // ---------- M4 切片 A：IA 甲双层模型（SheetMode × CharTab）与旧五页签映射 ----------

        [Fact]
        public void IaDefaults_ModeIsCraft_AndCharTabIsAttributes()
        {
            var st = new CraftingTabState();
            Assert.Equal(SheetMode.Craft, st.Mode);
            Assert.Equal(CharTab.Attributes, st.ActiveCharTab);
            Assert.Equal(CraftingTab.Craft, st.ActiveTab);
            Assert.False(st.IsCharacterMode);
        }

        [Fact]
        public void SwitchToCharTab_EntersCharacterMode_AndMapsLegacyTab()
        {
            var st = new CraftingTabState();
            Assert.True(st.SwitchToCharTab(CharTab.Skills));
            Assert.Equal(SheetMode.Character, st.Mode);
            Assert.Equal(CharTab.Skills, st.ActiveCharTab);
            Assert.Equal(CraftingTab.Rings, st.ActiveTab);
            Assert.True(st.IsCharacterMode);
            Assert.True(st.IsModTabActive);

            Assert.True(st.SwitchToCharTab(CharTab.Attributes));
            Assert.Equal(CraftingTab.Overview, st.ActiveTab);
            Assert.True(st.SwitchToCharTab(CharTab.Appearance));
            Assert.Equal(CraftingTab.Bones, st.ActiveTab);
        }

        [Fact]
        public void SwitchToMode_Craft_ResetsLegacyTab_CharacterKeepsCharTab()
        {
            var st = new CraftingTabState();
            st.SwitchToCharTab(CharTab.Attributes);
            // 切回工艺合成：旧页签复位「制作」，子页签保持粘性
            Assert.False(st.SwitchToMode(SheetMode.Craft));
            Assert.Equal(SheetMode.Craft, st.Mode);
            Assert.Equal(CraftingTab.Craft, st.ActiveTab);
            Assert.Equal(CharTab.Attributes, st.ActiveCharTab);
            Assert.False(st.IsCharacterMode);
            Assert.False(st.IsModTabActive);
            // 再进角色模式：回到上次子页签（属性 → 旧名 Overview）
            Assert.True(st.SwitchToMode(SheetMode.Character));
            Assert.Equal(CraftingTab.Overview, st.ActiveTab);
            Assert.Equal(CharTab.Attributes, st.ActiveCharTab);
        }

        [Fact]
        public void MapLegacyToModeAndCharTab_OldTabsMapToNewIa()
        {
            SheetMode mode;
            CharTab tab;
            CraftingTabMapping.MapLegacyToModeAndCharTab(CraftingTab.Craft, out mode, out tab);
            Assert.Equal(SheetMode.Craft, mode);
            CraftingTabMapping.MapLegacyToModeAndCharTab(CraftingTab.Upgrade, out mode, out tab);
            Assert.Equal(SheetMode.Craft, mode);
            CraftingTabMapping.MapLegacyToModeAndCharTab(CraftingTab.Overview, out mode, out tab);
            Assert.Equal(SheetMode.Character, mode);
            Assert.Equal(CharTab.Attributes, tab);
            CraftingTabMapping.MapLegacyToModeAndCharTab(CraftingTab.Rings, out mode, out tab);
            Assert.Equal(SheetMode.Character, mode);
            Assert.Equal(CharTab.Skills, tab);
            CraftingTabMapping.MapLegacyToModeAndCharTab(CraftingTab.Bones, out mode, out tab);
            Assert.Equal(SheetMode.Character, mode);
            Assert.Equal(CharTab.Appearance, tab);
            // 反向映射（子页签 → 旧五页签名，探针回显与旧断言零破损）
            Assert.Equal(CraftingTab.Overview, CraftingTabMapping.LegacyOf(CharTab.Attributes));
            Assert.Equal(CraftingTab.Rings, CraftingTabMapping.LegacyOf(CharTab.Skills));
            Assert.Equal(CraftingTab.Bones, CraftingTabMapping.LegacyOf(CharTab.Appearance));
        }

        [Fact]
        public void CharSheetTabNames_CanonicalNames_OldNamesAreAliasesOfNewTabs()
        {
            // 新 IA 名
            Assert.Equal("Appearance", CharSheetTabNames.Canonical("appearance"));
            Assert.Equal("Skills", CharSheetTabNames.Canonical("SKILLS"));
            Assert.Equal("Attributes", CharSheetTabNames.Canonical("Attributes"));
            Assert.Equal("Craft", CharSheetTabNames.Canonical("craft"));
            Assert.Equal("Upgrade", CharSheetTabNames.Canonical("Upgrade"));
            // 旧五页签名（别名）
            Assert.Equal("Overview", CharSheetTabNames.Canonical("overview"));
            Assert.Equal("Rings", CharSheetTabNames.Canonical("rings"));
            Assert.Equal("Bones", CharSheetTabNames.Canonical("bones"));
            // 别名语义：Overview→Attributes、Rings→Skills、Bones→Appearance，全部落在 Character 模式
            Assert.True(CharSheetTabNames.IsAlias("Overview"));
            Assert.Equal(CharTab.Attributes, CharSheetTabNames.CharTabOf("Overview"));
            Assert.Equal(SheetMode.Character, CharSheetTabNames.ModeOf("Overview"));
            Assert.True(CharSheetTabNames.IsAlias("Rings"));
            Assert.Equal(CharTab.Skills, CharSheetTabNames.CharTabOf("Rings"));
            Assert.Equal(SheetMode.Character, CharSheetTabNames.ModeOf("Rings"));
            Assert.True(CharSheetTabNames.IsAlias("Bones"));
            Assert.Equal(CharTab.Appearance, CharSheetTabNames.CharTabOf("Bones"));
            Assert.Equal(SheetMode.Character, CharSheetTabNames.ModeOf("Bones"));
            // 新名非别名；Craft/Upgrade 落 Craft 模式
            Assert.False(CharSheetTabNames.IsAlias("Skills"));
            Assert.Equal(CharTab.Skills, CharSheetTabNames.CharTabOf("Skills"));
            Assert.Equal(SheetMode.Craft, CharSheetTabNames.ModeOf("Craft"));
            Assert.Equal(SheetMode.Craft, CharSheetTabNames.ModeOf("Upgrade"));
            Assert.Equal(CraftingTab.Upgrade, CharSheetTabNames.VanillaTabOf("Upgrade"));
            Assert.Equal(CraftingTab.Craft, CharSheetTabNames.VanillaTabOf("Craft"));
            Assert.Equal("Attributes", CharSheetTabNames.CanonicalCharTab(CharTab.Attributes));
            // 未知名 / 空串 → null（探针回显 badTab）
            Assert.Null(CharSheetTabNames.Canonical("nonsense"));
            Assert.Null(CharSheetTabNames.Canonical(null));
            Assert.Null(CharSheetTabNames.Canonical(""));
        }

        [Fact]
        public void LegacySwitchTo_ModTabs_EnterCharacterMode_WithMappedCharTab()
        {
            var st = new CraftingTabState();
            Assert.True(st.SwitchTo(CraftingTab.Overview));
            Assert.Equal(SheetMode.Character, st.Mode);
            Assert.Equal(CharTab.Attributes, st.ActiveCharTab);
            Assert.True(st.SwitchTo(CraftingTab.Rings));
            Assert.Equal(CharTab.Skills, st.ActiveCharTab);
            Assert.True(st.SwitchTo(CraftingTab.Bones));
            Assert.Equal(CharTab.Appearance, st.ActiveCharTab);
            // 旧入口切回原版页签：模式同步复位 Craft
            Assert.False(st.SwitchTo(CraftingTab.Upgrade));
            Assert.Equal(SheetMode.Craft, st.Mode);
            Assert.False(st.IsCharacterMode);
        }

        [Fact]
        public void ResetOnInventoryReopen_ResetsModeToCraft_KeepsCharTabSticky()
        {
            var st = new CraftingTabState();
            st.SwitchToCharTab(CharTab.Skills);
            st.BeginSuppressVanilla(Mixed());
            bool[] restore;
            Assert.True(st.ResetOnInventoryReopen(out restore));
            Assert.Equal(Mixed(), restore);
            Assert.Equal(SheetMode.Craft, st.Mode);
            Assert.Equal(CraftingTab.Craft, st.ActiveTab);
            Assert.False(st.IsCharacterMode);
            Assert.False(st.IsModTabActive);
            // 子页签粘性：重开后进角色模式回到「技能」
            Assert.Equal(CharTab.Skills, st.ActiveCharTab);
            Assert.True(st.SwitchToMode(SheetMode.Character));
            Assert.Equal(CraftingTab.Rings, st.ActiveTab);
        }

        [Fact]
        public void ReturnToVanillaTab_AlsoResetsModeToCraft()
        {
            var st = new CraftingTabState();
            st.SwitchToCharTab(CharTab.Attributes);
            st.ReturnToVanillaTab(CraftingTab.Upgrade);
            Assert.Equal(CraftingTab.Upgrade, st.ActiveTab);
            Assert.Equal(SheetMode.Craft, st.Mode);
            Assert.False(st.IsCharacterMode);
        }

        // ---------- 9 槽点击换位 ----------

        [Fact]
        public void ClickFirst_Selects_ClickSame_Deselects_NoSwap()
        {
            var sw = new SkillSlotSwapState();
            Assert.Equal(9, SkillSlotSwapState.SlotCount);
            Assert.False(sw.TryClick(2).IsValid);
            Assert.Equal(2, sw.Selected);
            Assert.True(sw.HasSelection);
            // 再点自己 = 取消选中（不发换位请求）
            Assert.False(sw.TryClick(2).IsValid);
            Assert.Equal(-1, sw.Selected);
        }

        [Fact]
        public void ClickTwoDifferent_EmitsSwapRequest_AndClearsSelection()
        {
            var sw = new SkillSlotSwapState();
            Assert.False(sw.TryClick(2).IsValid);
            // 单4（truebody-gap）机械更新：原用索引 6 = 1-based 第 7 位 = 真身固定位，该格已禁换位，
            // 改用相邻普通位索引 5（第 6 位）；本用例锁的是「两个不同普通格发出换位请求」语义，不变。
            var req = sw.TryClick(5);
            Assert.True(req.IsValid);
            Assert.Equal(2, req.SlotA);
            Assert.Equal(5, req.SlotB);
            Assert.Equal(-1, sw.Selected);
            // 换位后无残留选中态，下一次点击重新开始选中
            Assert.False(sw.TryClick(0).IsValid);
            Assert.Equal(0, sw.Selected);
        }

        // ---------- 9 槽拖拽换位 ----------

        [Fact]
        public void DragBegin_DropOther_EmitsSwap_AndClearsDragSource()
        {
            var sw = new SkillSlotSwapState();
            Assert.True(sw.TryBeginDrag(1));
            Assert.Equal(1, sw.DragSource);
            Assert.True(sw.IsDragging);
            var req = sw.TryDrop(4);
            Assert.True(req.IsValid);
            Assert.Equal(1, req.SlotA);
            Assert.Equal(4, req.SlotB);
            Assert.Equal(-1, sw.DragSource);
        }

        [Fact]
        public void DragBegin_DropSameSlot_NoSwap_ButClearsSource()
        {
            var sw = new SkillSlotSwapState();
            sw.TryBeginDrag(3);
            Assert.False(sw.TryDrop(3).IsValid);
            Assert.Equal(-1, sw.DragSource);
        }

        [Fact]
        public void DragBegin_EndDragWithoutDrop_ClearsSource_NoSwap()
        {
            var sw = new SkillSlotSwapState();
            sw.TryBeginDrag(5);
            sw.EndDrag();
            Assert.Equal(-1, sw.DragSource);
            Assert.False(sw.TryDrop(0).IsValid);
        }

        [Fact]
        public void ClickSelection_ClearedWhenDragBegins_AndClicksIgnoredWhileDragging()
        {
            var sw = new SkillSlotSwapState();
            sw.TryClick(7);
            Assert.True(sw.TryBeginDrag(0));
            Assert.Equal(-1, sw.Selected);
            // 拖拽未结束期间点击一律忽略（不选中、不发换位）
            Assert.False(sw.TryClick(2).IsValid);
            Assert.Equal(-1, sw.Selected);
        }

        [Fact]
        public void OutOfRangeSlots_AreRejected()
        {
            var sw = new SkillSlotSwapState();
            Assert.False(sw.TryClick(-1).IsValid);
            Assert.False(sw.TryClick(9).IsValid);
            Assert.Equal(-1, sw.Selected);
            Assert.False(sw.TryBeginDrag(9));
            Assert.False(sw.TryBeginDrag(-2));
            sw.TryBeginDrag(0);
            Assert.False(sw.TryDrop(12).IsValid);
            Assert.Equal(0, sw.DragSource); // 非法目标不清除拖拽源
        }

        [Fact]
        public void Cancel_ClearsAllTransientState()
        {
            var sw = new SkillSlotSwapState();
            sw.TryClick(1);
            sw.TryBeginDrag(3);
            sw.Cancel();
            Assert.Equal(-1, sw.Selected);
            Assert.Equal(-1, sw.DragSource);
        }
    }
}
