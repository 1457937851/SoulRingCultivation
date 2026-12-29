using System;

namespace DouluoDalu
{
    // ================================================================================================
    // 工单 04：InventoryGui.m_crafting 同框页签的纯核心层（M4 切片 A 升级为 IA 甲双层模型）。
    // 纯 netstandard2.1：不引用 UnityEngine / BepInEx / Harmony / Jotunn，供离线 xUnit 锁定行为。
    // 职责：
    //   1) 旧五页签分类 + 新「SheetMode × CharTab」双层模型与两者静态映射（旧名 Overview/Rings/Bones
    //      分别作为新子页签 Attributes/Skills/Appearance 的别名继续可用）；
    //   2) 原版 9 容器显隐快照（首次压制时记录、恢复时按快照还原、重开背包复位回「制作」）；
    //   3) 9 槽魂技双模式换位状态机：拖拽 BeginDrag→Drop 直接换位；点击两下选中/高亮/互换/再点自己取消。
    // 宿主层（CraftingTabHost）只负责把 Unity GameObject 状态喂进快照、并把换位请求交给
    // 既有服务端校验路径 SkillSystem.SwapSlots（该路径自行拒绝空槽/只读档）。
    // ================================================================================================

    // 旧五页签：前两个为原版页签，后三个为 Mod 页签（M4 IA 甲下作为角色模式子页签的别名继续可用）
    public enum CraftingTab
    {
        Craft = 0,
        Upgrade = 1,
        Overview = 2,
        Rings = 3,
        Bones = 4,
    }

    // M4 IA 甲：顶层大模式（工艺合成 / 角色）
    public enum SheetMode
    {
        Craft = 0,
        Character = 1,
    }

    // M4 IA 甲：角色模式下的三个子页签
    public enum CharTab
    {
        Appearance = 0,
        Skills = 1,
        Attributes = 2,
    }

    // 旧五页签纯分类规则
    public static class CraftingTabRules
    {
        // 切入 Mod 页签时需暂隐的原版容器数量（宿主按固定顺序喂快照/恢复）：
        // m_recipeListRoot / m_recipeListScroll / m_repairPanel / m_repairPanelSelection /
        // m_repairButton / m_repairButtonGlow / m_craftProgressPanel / m_craftButton / m_craftCancelButton
        public const int VanillaContainerCount = 9;

        // 重开背包（SetupCrafting）时的复位目标页签：原版「制作」
        public const CraftingTab ReopenDefaultTab = CraftingTab.Craft;

        public static bool IsModTab(CraftingTab tab)
        {
            return tab == CraftingTab.Overview || tab == CraftingTab.Rings || tab == CraftingTab.Bones;
        }

        public static bool IsVanillaTab(CraftingTab tab)
        {
            return tab == CraftingTab.Craft || tab == CraftingTab.Upgrade;
        }
    }

    // 旧五页签 ⇄ 新 IA 甲双层模型静态映射（M4 切片 A）
    public static class CraftingTabMapping
    {
        // Craft/Upgrade → (Craft, ...)；Overview → (Character, Attributes)；Rings → (Character, Skills)；Bones → (Character, Appearance)
        public static void MapLegacyToModeAndCharTab(CraftingTab legacy, out SheetMode mode, out CharTab tab)
        {
            if (CraftingTabRules.IsModTab(legacy))
            {
                mode = SheetMode.Character;
                tab = CharTabOf(legacy);
            }
            else
            {
                mode = SheetMode.Craft;
                tab = CharTab.Appearance; // Craft 模式下子页签不参与，取默认值
            }
        }

        public static SheetMode ModeOf(CraftingTab legacy)
        {
            return CraftingTabRules.IsModTab(legacy) ? SheetMode.Character : SheetMode.Craft;
        }

        public static CharTab CharTabOf(CraftingTab legacy)
        {
            switch (legacy)
            {
                case CraftingTab.Bones: return CharTab.Appearance;
                case CraftingTab.Rings: return CharTab.Skills;
                default: return CharTab.Attributes; // Overview（及 Craft/Upgrade 的兜底）
            }
        }

        public static CraftingTab LegacyOf(CharTab tab)
        {
            switch (tab)
            {
                case CharTab.Appearance: return CraftingTab.Bones;
                case CharTab.Skills: return CraftingTab.Rings;
                default: return CraftingTab.Overview;
            }
        }
    }

    // 探针页签名规范化：旧五页签名与新 IA 双层名统一映射（纯核心层，端内探针与离线单测共用）。
    // 旧名 Overview/Rings/Bones 作为新子页签 Attributes/Skills/Appearance 的别名（IsAlias=true），
    // 保证 dev/regression.ps1 既有 F11 / -WithOcr 断言（tabOk=Overview 等）无缝兼容。
    public static class CharSheetTabNames
    {
        public static string Canonical(string name)
        {
            switch ((name ?? "").ToLowerInvariant())
            {
                case "craft": return "Craft";
                case "upgrade": return "Upgrade";
                case "overview": return "Overview";
                case "rings": return "Rings";
                case "bones": return "Bones";
                case "appearance": return "Appearance";
                case "skills": return "Skills";
                case "attributes": return "Attributes";
                default: return null;
            }
        }

        public static bool IsAlias(string canonical)
        {
            return canonical == "Overview" || canonical == "Rings" || canonical == "Bones";
        }

        public static SheetMode ModeOf(string canonical)
        {
            return canonical == "Craft" || canonical == "Upgrade" ? SheetMode.Craft : SheetMode.Character;
        }

        public static CraftingTab VanillaTabOf(string canonical)
        {
            return canonical == "Upgrade" ? CraftingTab.Upgrade : CraftingTab.Craft;
        }

        public static CharTab CharTabOf(string canonical)
        {
            switch (canonical)
            {
                case "Appearance":
                case "Bones": return CharTab.Appearance;
                case "Skills":
                case "Rings": return CharTab.Skills;
                default: return CharTab.Attributes; // Attributes / Overview
            }
        }

        public static string CanonicalCharTab(CharTab tab)
        {
            switch (tab)
            {
                case CharTab.Appearance: return "Appearance";
                case CharTab.Skills: return "Skills";
                default: return "Attributes";
            }
        }
    }

    // 页签宿主状态：旧五页签兼容入口 + 新 SheetMode × CharTab 双层模型 + 原版容器压制快照 + 重开背包复位
    public sealed class CraftingTabState
    {
        private CraftingTab _active = CraftingTab.Craft;
        private SheetMode _mode = SheetMode.Craft;
        private CharTab _charTab = CharTab.Attributes;
        private bool _vanillaSuppressed;
        private readonly bool[] _snapshot = new bool[CraftingTabRules.VanillaContainerCount];
        private bool _snapshotValid;

        // 旧五页签兼容属性：始终按「模式 + 子页签」映射回旧名，探针回显与旧测试零破损
        public CraftingTab ActiveTab
        {
            get { return _active; }
        }

        // 新 IA：顶层大模式（重开背包复位到 Craft）
        public SheetMode Mode
        {
            get { return _mode; }
        }

        // 新 IA：角色模式当前子页签（默认 Appearance；按调用切换，重开背包保持粘性）
        public CharTab ActiveCharTab
        {
            get { return _charTab; }
        }

        public bool IsModTabActive
        {
            get { return CraftingTabRules.IsModTab(_active); }
        }

        public bool IsCharacterMode
        {
            get { return _mode == SheetMode.Character; }
        }

        public bool IsVanillaSuppressed
        {
            get { return _vanillaSuppressed; }
        }

        // 旧五页签入口（兼容）：Craft/Upgrade → Craft 模式；Overview/Rings/Bones → 角色模式对应子页签。
        // 返回「切入后是否需要压制原版内容容器」
        public bool SwitchTo(CraftingTab tab)
        {
            _active = tab;
            if (CraftingTabRules.IsModTab(tab))
            {
                _mode = SheetMode.Character;
                _charTab = CraftingTabMapping.CharTabOf(tab);
            }
            else
            {
                _mode = SheetMode.Craft;
            }
            return CraftingTabRules.IsModTab(tab);
        }

        // 新 IA：切顶层模式。Craft 复位旧页签到「制作」；Character 保留当前子页签并映射回旧名。
        // 返回「切入后是否需要压制原版内容容器」
        public bool SwitchToMode(SheetMode mode)
        {
            _mode = mode;
            if (mode == SheetMode.Craft)
            {
                _active = CraftingTabRules.ReopenDefaultTab;
                return false;
            }
            _active = CraftingTabMapping.LegacyOf(_charTab);
            return true;
        }

        // 新 IA：切角色子页签（隐式进入 Character 模式）。返回 true（Mod 页签恒需压制）
        public bool SwitchToCharTab(CharTab tab)
        {
            _charTab = tab;
            _mode = SheetMode.Character;
            _active = CraftingTabMapping.LegacyOf(tab);
            return true;
        }

        // 点回原版页签（制作/升级）；非法入参（Mod 页签）回退为「制作」；同时复位到 Craft 模式
        public void ReturnToVanillaTab(CraftingTab vanillaTab)
        {
            _active = CraftingTabRules.IsVanillaTab(vanillaTab) ? vanillaTab : CraftingTabRules.ReopenDefaultTab;
            _mode = SheetMode.Craft;
        }

        // 进入 Mod 页签时调用：首次记录原版 9 容器当前显隐快照并置压制标记；
        // 刷新期间重复调用（逐帧补隐藏）绝不覆盖首次快照。
        public void BeginSuppressVanilla(bool[] currentStates)
        {
            if (_vanillaSuppressed) return;
            if (currentStates != null && currentStates.Length >= CraftingTabRules.VanillaContainerCount)
            {
                for (int i = 0; i < CraftingTabRules.VanillaContainerCount; i++)
                {
                    _snapshot[i] = currentStates[i];
                }
                _snapshotValid = true;
            }
            _vanillaSuppressed = true;
        }

        // 取回恢复快照并解除压制；从未压制过（或快照缺失）返回 false 并输出 null
        public bool TryTakeVanillaRestoreStates(out bool[] states)
        {
            if (_vanillaSuppressed && _snapshotValid)
            {
                states = (bool[])_snapshot.Clone();
                _vanillaSuppressed = false;
                _snapshotValid = false;
                return true;
            }
            states = null;
            _vanillaSuppressed = false;
            _snapshotValid = false;
            return false;
        }

        // 重开背包：若曾压制则输出原版容器恢复快照，并把模式/页签复位回 Craft 模式「制作」；
        // 角色子页签保持粘性（下次进入角色模式回到原位）
        public bool ResetOnInventoryReopen(out bool[] restoreStates)
        {
            bool restored = TryTakeVanillaRestoreStates(out restoreStates);
            _mode = SheetMode.Craft;
            _active = CraftingTabRules.ReopenDefaultTab;
            return restored;
        }
    }

    // 换位请求：SlotA 与 SlotB 互换；IsValid=false 表示无动作
    public readonly struct SlotSwapRequest
    {
        public static readonly SlotSwapRequest None = new SlotSwapRequest(-1, -1);

        public readonly int SlotA;
        public readonly int SlotB;

        public SlotSwapRequest(int slotA, int slotB)
        {
            SlotA = slotA;
            SlotB = slotB;
        }

        public bool IsValid
        {
            get { return SlotA >= 0 && SlotB >= 0 && SlotA != SlotB; }
        }
    }

    // 魂技槽双模式换位状态机（点击两下互换 + 拖拽直接互换）；槽数随最大魂环数动态化（M8-17）
    public sealed class SkillSlotSwapState
    {
        public static int SlotCount { get { return SkillSlotRules.MaxSlots; } }

        private int _selected = -1;
        private int _dragSource = -1;

        public int Selected
        {
            get { return _selected; }
        }

        public int DragSource
        {
            get { return _dragSource; }
        }

        public bool HasSelection
        {
            get { return _selected >= 0; }
        }

        public bool IsDragging
        {
            get { return _dragSource >= 0; }
        }

        // 点击模式：首次点击选中（高亮）；再点自己取消；点另一格发出换位请求并清空选中。
        // 拖拽进行期间点击一律忽略（宿主另有 eventData.dragging 守卫，这里做第二道防线）。
        public SlotSwapRequest TryClick(int slot)
        {
            if (!IsSlot(slot) || IsDragging) return SlotSwapRequest.None;
            // 单4 §5.2：真身固定位整格禁换入换出——选中与换位请求都不发（命中即清掉半截选中态）
            if (IsReservedSlotIndex(slot)) { _selected = -1; return SlotSwapRequest.None; }
            if (_selected < 0)
            {
                _selected = slot;
                return SlotSwapRequest.None;
            }
            if (_selected == slot)
            {
                _selected = -1;
                return SlotSwapRequest.None;
            }
            var request = new SlotSwapRequest(_selected, slot);
            _selected = -1;
            return request;
        }

        // 拖拽模式：开始拖拽（同时清掉点击选中态，避免两种模式残留纠缠）
        public bool TryBeginDrag(int slot)
        {
            // 单4 §5.2：真身固定位不可作为拖拽源
            if (!IsSlot(slot) || IsReservedSlotIndex(slot)) return false;
            _dragSource = slot;
            _selected = -1;
            return true;
        }

        // 拖拽释放到目标格：同格取消（无动作），异格发出换位请求；两者都清掉拖拽源
        public SlotSwapRequest TryDrop(int targetSlot)
        {
            if (!IsSlot(targetSlot) || !IsDragging) return SlotSwapRequest.None;
            // 单4 §5.2：真身固定位不可作为落点（拒绝但结束本次拖拽，不留悬挂源）
            if (IsReservedSlotIndex(targetSlot)) { _dragSource = -1; return SlotSwapRequest.None; }
            if (_dragSource == targetSlot)
            {
                _dragSource = -1;
                return SlotSwapRequest.None;
            }
            var request = new SlotSwapRequest(_dragSource, targetSlot);
            _dragSource = -1;
            return request;
        }

        // 拖拽结束但未落到任何格子：清除拖拽源（无动作）
        public void EndDrag()
        {
            _dragSource = -1;
        }

        // 取消全部中间态（切页签 / 面板隐藏时调用）
        public void Cancel()
        {
            _selected = -1;
            _dragSource = -1;
        }

        private static bool IsSlot(int slot)
        {
            return slot >= 0 && slot < SlotCount;
        }

        // 真身固定位判定：状态机用 0-based 索引，魂技位是 1-based（真身位 7 → 索引 6），
        // 故先 +1 再交给 Core 单源 SkillSlotRules.IsReservedSlot（禁在本层再写一份硬编码 6）。
        private static bool IsReservedSlotIndex(int index)
        {
            return index >= 0 && SkillSlotRules.IsReservedSlot(index + 1);
        }
    }
}
