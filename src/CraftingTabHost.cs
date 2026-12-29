using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ================================================================================================
    // 工单 04：InventoryGui.m_crafting 同框页签宿主（ADR-0006）。M4 切片 A 升级为 IA 甲双层模型：
    //   1) 顶层「工艺合成 | 角色」模式切换：Craft 模式下原版 m_crafting（570×650）完全正常，页签行
    //      仅追加 1 个原生风格「角色」切入按钮（接可见最右原版页签右侧 +6px，绝不挤占原版页签空间）；
    //      Character 模式下完整隐藏 m_crafting.gameObject，并在 gui.m_inventoryRoot 下显示独立原生
    //      石质大面板 _charSheetPanel（1040×690，右上角点锚 (1,1)、rightPad 40 / topPad 200，
    //      宽按画布自适应 Mathf.Min(1040, invRootW - 680) 防低分辨率与 m_player 重叠）；
    //   2) 面板骨架：左侧常驻容器 _leftCommonRoot（切片 B 放 9 魂环槽/3D 预览/6 魂骨槽 + 金色 ↑ 角标）、
    //      左上模式切换行（工艺合成 | 角色，各 ~188×30，缝 10px，点「工艺合成」即恢复原版 m_crafting）、
    //      右上子页签行（属性 | 技能 | 魂骨，各 ~98×30，缝 4px，NativeTab 暖棕选中/冷灰未选中）、
    //      两条金铜分隔线（顶部横线 + 左右区竖线）与右区三子视图容器（切子页签只切右区，左区常驻不消失）；
    //   3) 重开背包（SetupCrafting）复位回 SheetMode.Craft，原版容器/详情节点按快照 100% 干净还原；
    //      UpdateCraftingPanel Prefix 只在 Craft 模式放行原版刷新，Character 模式压制并确保 m_crafting
    //      不意外复活（Update 兜底 SetActive(false)）；
    //   4) 探针平滑升级：ProbeSwitchTab 接受 Craft/Upgrade 与 Appearance/Skills/Attributes，
    //      旧名别名 Overview→Attributes / Rings→Skills / Bones→Appearance（回显 tabOk=<规范化输入名>
    //      [mapped=…] mode=…），ProbeExportText 同时遍历 TMP_Text 与 Legacy Text，ProbeBadgeInfo
    //      读取常驻区 CharSheetBadge（badgeActive=/badgeText= 输出不变），F11 / -WithOcr 全数兼容。
    // 硬约束：全程复用 InventoryGui 原生 EventSystem；严禁 CursorFreedom / GUIManager.BlockInput /
    // 新建 EventSystem（详见 E:\tools\m3-notes\ui-and-reflection.md §2.5 / §2.7）。
    // ================================================================================================
    public class CraftingTabHost : MonoBehaviour
    {
        public static CraftingTabHost Instance;

        private static readonly bool[] VanillaStatesHidden = new bool[CraftingTabRules.VanillaContainerCount];
        private static readonly MethodInfo s_updateCraftingPanelMethod = AccessTools.Method(
            typeof(InventoryGui), "UpdateCraftingPanel", new Type[] { typeof(bool) });

        // ---------- 右侧详情区节点（工单 10 终审：显式隐藏 + 快照恢复） ----------
        // InventoryGui 右侧详情区（工位名/石斧图标/名称/描述/材料格/质量面板/升级物品等）在 Mod 页签
        // 激活时处于冻结 active 状态且渲染层级高于 Mod 视图底板，仅靠深色底板遮挡无效（实机截图确认），
        // 必须对这批真实节点显式 SetActive(false)，切回原版页签/重开背包时按快照完整还原。
        // 字段名经 assembly_valheim.dll IL 逐一核实（m_recipeDecription 为原版拼写错误，少一个 s）。
        private static readonly FieldInfo[] DetailFieldInfos = BuildDetailFieldInfos();

        private static FieldInfo[] BuildDetailFieldInfos()
        {
            string[] names = new string[]
            {
                "m_craftingStationName", "m_craftingStationIcon", "m_craftingStationLevelRoot",
                "m_craftingStationLevel", "m_recipeIcon", "m_recipeName", "m_recipeDecription",
                "m_itemCraftType", "m_variantButton", "m_qualityPanel", "m_minStationLevelIcon",
                "m_minStationLevelText", "m_upgradeItemIcon", "m_upgradeItemName",
                "m_upgradeItemDurability", "m_upgradeItemQuality", "m_upgradeItemQualityArrow",
                "m_upgradeItemNextQuality", "m_upgradeItemIndex", "m_recipeRequirementList",
            };
            var infos = new FieldInfo[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                infos[i] = AccessTools.Field(typeof(InventoryGui), names[i]);
                if (infos[i] == null && DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[CraftingTabs] detail field missing on InventoryGui: " + names[i]);
            }
            return infos;
        }

        // ---------- IA 甲布局常量（1920×1080 Canvas 基准，世界角点反算，绝不混用模板 anchor/pivot） ----------
        private const float EntryGap = 6f;         // 「角色」按钮接可见最右原版页签右侧 +6px
        private const float EntryTabW = 100f;      // 与原版页签同宽（r19：原版 100×32，照抄不突兀）
        private const float TabFallbackH = 31f;

        private const float CharSheetPanelW = 1040f;
        private const float CharSheetPanelH = 690f;
        private const float CharSheetRightPad = 40f;
        private const float CharSheetTopPad = 200f;
        private const float ModeBtnW = 188f;
        private const float ModeBtnH = 30f;
        private const float ModeGap = 10f;
        private const float CharTabW = 98f;
        private const float CharTabH = 30f;
        private const float CharTabGap = 4f;
        private const float SheetPad = 16f;
        private static readonly Vector3[] s_tabCorners = new Vector3[4];

        // ---------- 状态（纯核心层：旧五页签兼容 + IA 甲双层） ----------
        private readonly CraftingTabState _state = new CraftingTabState();
        private readonly SkillSlotSwapState _swap = new SkillSlotSwapState();

        // ---------- 挂载引用 ----------
        private InventoryGui _gui;
        private Transform _tabParent;
        private bool _built;

        /// <summary>
        /// BuildUi 执行次数（dd_uiprobe lifecycle 的 rebuild 观测面；规格 §4.4）。
        /// **唯一自增点在 BuildUi 首行**（源码锁断言恰 1 处）：普通关/开背包不重建 ⇒ 值不变；
        /// 真实重建只在引用被销毁（退出世界重进）时发生。纯观测 int，零行为影响；判据只读不预设次数。
        /// </summary>
        private int _rebuildCount;

        // 右侧详情区节点缓存与显隐快照（节点缓存只在缺失时构建一次，绝不逐帧 new；
        // _detailSnapshot 每次恢复后清空，下次压制时重新捕获真实状态）
        private GameObject[] _detailNodes;
        private bool[] _detailSnapshot;

        // IA 甲：原版页签行「角色」切入按钮 + 原生石质大面板骨架
        private Button _charEntryButton;
        private TMP_Text _charEntryLabel;
        private Color _entryColorCurrent = Color.white;   // 原版当前页签字色（克隆所得，非写死）
        private Color _entryColorIdle = Color.white;      // 原版非当前页签字色（克隆所得，非写死）
        private RectTransform _charSheetPanel;
        private RectTransform _leftCommonRoot;
        private RectTransform _viewAppearance;
        private RectTransform _viewSkills;
        private RectTransform _viewAttributes;
        private RectTransform _ringsContent;
        private RectTransform _bonesContent;

        private Button _modeCraftBtn;
        private Button _modeCharBtn;
        private TMP_Text _modeCraftLabel;
        private TMP_Text _modeCharLabel;
        private Button _tabAppearanceBtn;
        private Button _tabSkillsBtn;
        private Button _tabAttributesBtn;
        private TMP_Text _tabAppearanceLabel;
        private TMP_Text _tabSkillsLabel;
        private TMP_Text _tabAttributesLabel;
        private Text _badgeText;
        private CharSheetBadge _badgeComp;
        private CraftingTabAppearanceView _appearanceView;
        private CraftingTabStatsView _statsView;
        private DdTooltip _tooltip;

        private float _nextRefresh;

        // ---------- 公开扩展点（工单 05 / M4 切片 B） ----------
        public bool IsModTabActive { get { return _state.IsModTabActive; } }
        public bool IsCharacterModeActive { get { return _state.IsCharacterMode; } }
        public RectTransform RingsViewContent { get { return _ringsContent; } }
        public RectTransform BonesViewContent { get { return _bonesContent; } }
        public RectTransform LeftCommonRoot { get { return _leftCommonRoot; } }
        public TMP_Text RingsTabLabel { get { return _tabSkillsLabel; } }
        public TMP_Text BonesTabLabel { get { return _tabAppearanceLabel; } }
        public Text BonesTabBadge { get { return _badgeText; } }
        public CharSheetBadge Badge { get { return _badgeComp; } }

        // ---------- 生命周期 ----------

        void Awake()
        {
            Instance = this;
        }

        void OnDestroy()
        {
            if (_appearanceView != null) _appearanceView.ReleasePreview();
            CraftingTabBoneView.ResetViewState();
            if (Instance == this) Instance = null;
        }

        /// <summary>幂等创建宿主并通知背包重开（SetupCrafting Postfix 调用）。</summary>
        public static void EnsureHost(InventoryGui gui)
        {
            if (gui == null) return;
            if (Instance == null)
            {
                var go = new GameObject("DouluoDalu_CraftingTabHost");
                DontDestroyOnLoad(go);
                go.AddComponent<CraftingTabHost>();
            }
            if (Instance != null) Instance.OnInventoryReopened(gui);
        }

        // ---------- dd_uiprobe 面板级只读探针（B2；纯读取，绝不触发回调、绝不改状态） ----------
        // 全部走静态入口并对 Instance == null 做空守卫：CfgShowCharSheet=false 整块卸载时访问器仍可安全调用
        // （规格 §4.6-2：返回 null / false，不抛异常、不 NRE）。D-7：这里**不缓存任何 Button 引用**，
        // 每次调用都从当前实例字段取。

        /// <summary>dd_uiprobe panel=charsheet：宿主根节点（原生石质大面板；未建或未挂返回 null）。</summary>
        public static GameObject ProbeRoot
        {
            get
            {
                var inst = Instance;
                return inst != null && inst._charSheetPanel != null ? inst._charSheetPanel.gameObject : null;
            }
        }

        /// <summary>dd_uiprobe panel=charsheet：无自建 Canvas（挂 gui.m_inventoryRoot 子树 ⇒ 层序 inherited）⇒ 恒 null。</summary>
        public static Canvas ProbeCanvas { get { return null; } }

        /// <summary>dd_uiprobe panel=charsheet：内容是否已构建（_built 闩；Instance 为空恒 false）。</summary>
        public static bool ProbeBuilt
        {
            get { var inst = Instance; return inst != null && inst._built; }
        }

        /// <summary>dd_uiprobe panel=charsheet：可见态 = _built &amp;&amp; 面板节点激活（规格 §1.3）。</summary>
        public static bool ProbeShown
        {
            get
            {
                var inst = Instance;
                if (inst == null || !inst._built) return false;
                return inst._charSheetPanel != null && inst._charSheetPanel.gameObject.activeSelf;
            }
        }

        /// <summary>dd_uiprobe panel=charsheet 的 lifecycle rebuild 观测值（Instance 为空恒 0）。</summary>
        public static int ProbeRebuildCount
        {
            get { var inst = Instance; return inst != null ? inst._rebuildCount : 0; }
        }

        /// <summary>dd_uiprobe panel=charsheet：重建后残留的已销毁引用（伪 null）判定（规格 §4.2 / D-7）。</summary>
        public static bool ProbeStaleRef
        {
            get
            {
                var inst = Instance;
                if (inst == null || !inst._built) return false;
                return IsDestroyedButNotNull(inst._charSheetPanel) || IsDestroyedButNotNull(inst._charEntryButton);
            }
        }

        // Unity 伪 null 判据（规格 §4.2）：ReferenceEquals 为假、== null 为真 ⇒ 引用已被销毁而非从未赋值。
        private static bool IsDestroyedButNotNull(UnityEngine.Object target)
        {
            return !ReferenceEquals(target, null) && target == null;
        }

        // ---------- dd_uiprobe 元素级只读访问器（B3；charsheet B 区 10 键） ----------
        // 契约（规格 §2.3 + B2 裁决 §2.4）：每键一个 switch case ⇒ 直接返回**当前实例字段的原始引用**。
        //   · 未知 key / 从未赋值 ⇒ 真 null；
        //   · 已销毁（伪 null：ReferenceEquals 假而 == null 真）⇒ 原样返回伪 null，由 B6a 接线侧分类 btn=stale
        //     （规格 §4.2），访问器内禁归一化；
        //   · 每次调用都从 Instance 新鲜取字段（D-7 禁缓存）；禁写任何状态、禁按路径查找、禁遍历子树。
        // 本面板 10 键 = 6 个 Button 元素（ProbeElement）+ 4 个无 Button 容器（ProbeElementRect）。

        /// <summary>dd_uiprobe 元素级访问器：charsheet 的 6 个 Button 键（未知 key ⇒ null；纯读取，不触发回调）。</summary>
        public static Button ProbeElement(string key)
        {
            var inst = Instance;
            if (inst == null || key == null) return null;
            switch (key)
            {
                case "charsheet.entry": return inst._charEntryButton;
                case "charsheet.mode.craft": return inst._modeCraftBtn;
                case "charsheet.mode.char": return inst._modeCharBtn;
                case "charsheet.tab.appearance": return inst._tabAppearanceBtn;
                case "charsheet.tab.skills": return inst._tabSkillsBtn;
                case "charsheet.tab.attributes": return inst._tabAttributesBtn;
                default: return null;
            }
        }

        /// <summary>dd_uiprobe 元素级访问器：charsheet 的 4 个容器键（无 Button；未知 key ⇒ null；纯读取）。</summary>
        public static RectTransform ProbeElementRect(string key)
        {
            var inst = Instance;
            if (inst == null || key == null) return null;
            switch (key)
            {
                case "charsheet.panel": return inst._charSheetPanel;
                case "charsheet.view.appearance": return inst._viewAppearance;
                case "charsheet.view.skills": return inst._viewSkills;
                case "charsheet.view.attributes": return inst._viewAttributes;
                default: return null;
            }
        }

        /// <summary>dd_uiprobe 只读跳板：外观页视图实例（B6a 单点分派用；未建/已卸载 ⇒ null；禁缓存）。</summary>
        public static CraftingTabAppearanceView ProbeAppearanceView
        {
            get { var inst = Instance; return inst != null ? inst._appearanceView : null; }
        }

        /// <summary>dd_uiprobe 只读跳板：属性页视图实例（B6a 单点分派用；未建/已卸载 ⇒ null；禁缓存）。</summary>
        public static CraftingTabStatsView ProbeStatsView
        {
            get { var inst = Instance; return inst != null ? inst._statsView : null; }
        }

        /// <summary>配置关闭时：卸载 Mod 界面并恢复原版界面（原版零影响）。</summary>
        public void DisableModTabs()
        {
            if (!_built) return;
            if (_appearanceView != null) _appearanceView.ReleasePreview();
            bool[] restore;
            _state.ResetOnInventoryReopen(out restore);
            if (restore != null && _gui != null) ApplyVanillaStates(_gui, restore);
            RestoreDetailObjects();
            _detailNodes = null;
            _swap.Cancel();
            CraftingTabBoneView.RefreshSkillsView();
            HideAllViews();
            if (_charEntryButton != null) _charEntryButton.gameObject.SetActive(false);
            if (_charSheetPanel != null) _charSheetPanel.gameObject.SetActive(false);
            if (_gui != null && _gui.m_crafting != null) _gui.m_crafting.gameObject.SetActive(true);
        }

        /// <summary>背包关闭时立即释放 3D 预览 RT/相机并隐藏 Tooltip（Harmony Hide Postfix 调用）。</summary>
        public void OnInventoryHidden()
        {
            if (_tooltip != null && _tooltip.IsVisible) _tooltip.Hide();
            if (_appearanceView != null) _appearanceView.ReleasePreview();
            // 齿轮r4：背包隐藏（InventoryGui.Hide Postfix）自动关齿轮面板，消残留盖画面；出栈由 HideIfOpen→Close 完成
            PhantomChoicePanel.HideIfOpen();
            // M8-05a：背包隐藏时同步关闭魂技工坊面板（同契约，防残留盖画面）
            SkillForgePanel.HideIfOpen();
            // M8-03：背包隐藏时同步关闭演出三模态（同契约，防残留盖画面）
            PresentationResourcePicker.HideIfOpen();
            PresentationTuningPanel.HideIfOpen();
            PresentationExportPanel.HideIfOpen();
            // M8-02：背包隐藏时同步关闭服主管理面板（同契约，防残留盖画面）
            AdminPanel.HideIfOpen();
            // M8-14e（A-2）：背包隐藏时同步关闭技能库治理面板（14 波「写了没人调」遗留，02 搬入口后收口）
            SkillLibraryAdminPanel.HideIfOpen();
            // 成长路线 B4：背包隐藏时同步关闭成长路线面板（同契约，防残留盖画面）
            GrowthRoutePanel.HideIfOpen();
        }

        void Update()
        {
            if (!_built) return;
            var gui = _gui != null ? _gui : InventoryGui.instance;
            if (gui == null || !InventoryGui.IsVisible())
            {
                if (_tooltip != null && _tooltip.IsVisible) _tooltip.Hide();
                if (_appearanceView != null) _appearanceView.ReleasePreview();
                return;
            }
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.15f;
            try
            {
                // 金色 ↑ 角标：即使切在「制作」「升级」或刚打开背包也要实时准确（工单 05）
                CraftingTabBoneView.RefreshTabsAndBadge(this);
                if (_state.Mode != SheetMode.Character)
                {
                    // Craft 模式：页签布局幂等重摆，「角色」按钮始终贴行不漂移；释放预览 RT
                    if (_appearanceView != null) _appearanceView.ReleasePreview();
                    LayoutTabs();
                    if (_tooltip != null && _tooltip.IsVisible) _tooltip.Hide();
                    return;
                }
                // Character 模式：逐帧补隐藏原版容器，并确保 m_crafting 不意外复活
                EnsureCraftingHidden();
                // M8-02（A-1）：入口显隐随 devcommands 门禁实时刷新（0.15s 循环内），
                // 开背包时 F5 切 devcommands 后不必切页签/重开背包即可见「管理」按钮；刷新后立即重排紧挨。
                AdminPanel.RefreshEntryVisibility();
                EntryButtonStrip.Relayout();
                if (_appearanceView != null) _appearanceView.RefreshLeftCommon();
                switch (_state.ActiveCharTab)
                {
                    case CharTab.Skills:
                        CraftingTabBoneView.RefreshSkillsView();
                        break;
                    case CharTab.Appearance:
                        if (_appearanceView != null) _appearanceView.RefreshAppearance();
                        break;
                    default:
                        if (_statsView != null) _statsView.Refresh();
                        break;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] refresh failed: " + e.Message);
            }
        }

        /// <summary>工单 05：背包物品变更 / 融合 / 剥离 / 吸收 / 快捷融合后调用，下一帧即重刷角标。</summary>
        public void MarkDirty()
        {
            _nextRefresh = 0f;
        }

        // ---------- 重开背包复位 ----------

        private void OnInventoryReopened(InventoryGui gui)
        {
            try
            {
                if (gui == null) return;
                _gui = gui;
                // 惰性缓存原版资产（TMP 模板 + Sprite 字典），必须在构建原生原语之前
                DdUiKit.CaptureVanillaAssets(gui);
                if (NeedsRebuild(gui)) BuildUi(gui);
                bool[] restore;
                _state.ResetOnInventoryReopen(out restore);
                if (restore != null) ApplyVanillaStates(gui, restore);
                RestoreDetailObjects();
                // 界面可能重建：清掉详情节点缓存，下次压制时按当前 gui 重新收集绑定
                _detailNodes = null;
                // 重开复位到 Craft 模式：原版 m_crafting 100% 干净还原，原生面板隐藏，安全释放预览 RT
                if (_appearanceView != null) _appearanceView.ReleasePreview();
                if (gui.m_crafting != null) gui.m_crafting.gameObject.SetActive(true);
                if (_charSheetPanel != null) _charSheetPanel.gameObject.SetActive(false);
                // 上一轮打开时 UpdateCraftingPanel 被 Prefix 拦下，重开必须补刷新
                if (restore != null && s_updateCraftingPanelMethod != null)
                {
                    try { s_updateCraftingPanelMethod.Invoke(gui, new object[] { true }); }
                    catch (Exception e) { DouluoPlugin.Log.LogWarning("[CraftingTabs] reopen refresh failed: " + e.Message); }
                }
                _swap.Cancel();
                HideAllViews();
                if (_charEntryButton != null)
                {
                    _charEntryButton.gameObject.SetActive(true);
                    _charEntryButton.interactable = true;
                }
                LayoutTabs();
                UpdateModeVisuals();
                UpdateCharTabVisuals();
                _nextRefresh = 0f;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] reopen handling failed: " + e.Message);
            }
        }

        private bool NeedsRebuild(InventoryGui gui)
        {
            if (!_built) return true;
            if (_charEntryButton == null || _charEntryButton.transform == null) return true;
            if (_charSheetPanel == null || _charSheetPanel.transform == null) return true;
            if (_leftCommonRoot == null || _leftCommonRoot.transform == null) return true;
            if (_viewAppearance == null || _viewAppearance.transform == null) return true;
            if (_viewSkills == null || _viewSkills.transform == null) return true;
            if (_viewAttributes == null || _viewAttributes.transform == null) return true;
            if (_appearanceView == null) return true;
            if (_statsView == null) return true;
            if (gui.m_tabUpgrade != null && _tabParent != gui.m_tabUpgrade.transform.parent) return true;
            if (gui.m_inventoryRoot != null && _charSheetPanel.parent != gui.m_inventoryRoot.transform) return true;
            return false;
        }

        // ---------- IA 甲构建：页签行「角色」按钮 + 原生石质大面板 ----------

        private void BuildUi(InventoryGui gui)
        {
            _rebuildCount++; // dd_uiprobe lifecycle 的 rebuild 计数（唯一自增点；纯观测，零行为影响）
            var upgrade = gui.m_tabUpgrade;
            if (upgrade == null)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] m_tabUpgrade missing, skip mounting");
                return;
            }
            _tabParent = upgrade.transform.parent;
            var upgradeRt = upgrade.transform as RectTransform;

            // 页签行高：优先取原版「升级」页签真实高度，隐藏/退化时回退固定值（工单 10 终审）
            float tabH = upgradeRt != null && upgradeRt.rect.height > 1f ? upgradeRt.rect.height : TabFallbackH;

            // 尘 2026-12-08（r19）：这个「角色」入口钮是**原版页签行里的一颗**，不能带玻璃风格，
            // 整钮照抄现场原版页签（m_tabUpgrade = Craft 模式下的非当前页签）的视觉参数。
            // 视觉模板取「制作」（在屏可见、字号/autosize 是它自己的真实值）；文字色取「升级」（非当前页签的灰），
            // 这样字形大小与「制作」一致，同时保持“非当前页签”的灰色语义。
            Button entryTemplate = gui.m_tabCraft != null ? gui.m_tabCraft : gui.m_tabUpgrade;
            Button entryColorSrc = gui.m_tabCraft != null ? gui.m_tabUpgrade : gui.m_tabCraft;
            Color entryColorCurrent, entryColorIdle;
            _charEntryButton = BuildVanillaEntryTab(_tabParent, "DdCharEntryTab", ModeLabelCharacter(),
                entryTemplate, entryColorSrc, out entryColorCurrent, out entryColorIdle);
            _entryColorCurrent = entryColorCurrent;   // 当前页签字色（原版「制作」= 金）
            _entryColorIdle = entryColorIdle;         // 非当前页签字色（原版「升级」= 灰）
            if (_charEntryButton != null)
            {
                _charEntryLabel = _charEntryButton.GetComponentInChildren<TMP_Text>(true);
                if (_charEntryLabel != null) _charEntryLabel.text = ModeLabelCharacter();
            }
            _charEntryButton.navigation = new Navigation { mode = Navigation.Mode.None };
            _charEntryButton.onClick.AddListener(delegate { EnterCharacterMode(); });

            BuildCharSheet(gui);
            _built = true;
            LayoutTabs();
        }

        /// <summary>
        /// 「角色」入口钮：整钮照抄原版页签视觉（尘 2026-12-08 r19 拍板：不得突兀）。
        /// 所有视觉参数**现场从原版页签克隆**，一件都不写死：
        ///   Image: sprite=button_tab / type=Sliced / material=lithud / color 原样；
        ///   Button: transition=SpriteSwap + spriteState（悬停/按下变体贴图）+ colors 五色 + fade；
        ///   Text : TMP 字体资产(Valheim-AveriaSerifLibre) + fontSize + autoSize + Bold + 居中 + 非当前色。
        /// Valheim 换 prefab 后自动跟随。只把文字换成「角色」，交互/位置仍由调用方接线。
        /// </summary>
        private static Button BuildVanillaEntryTab(Transform parent, string goName, string label, Button template, Button colorSource,
            out Color currentColor, out Color idleColor)
        {
            var go = new GameObject(goName, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);

            var srcRt = template != null ? template.transform as RectTransform : null;
            var srcImg = template != null ? template.GetComponent<Image>() : null;
            float w = srcRt != null && srcRt.sizeDelta.x > 1f ? srcRt.sizeDelta.x : 100f;
            float hgt = srcRt != null && srcRt.sizeDelta.y > 1f ? srcRt.sizeDelta.y : 32f;
            rt.sizeDelta = new Vector2(w, hgt);
            rt.localScale = Vector3.one;

            var img = go.AddComponent<Image>();
            if (srcImg != null)
            {
                img.sprite = srcImg.sprite;
                img.type = srcImg.type;
                img.material = srcImg.material;
                img.preserveAspect = srcImg.preserveAspect;
                img.fillCenter = srcImg.fillCenter;
                img.color = srcImg.color;
            }
            img.raycastTarget = true;

            var btn = go.AddComponent<Button>();
            if (template != null)
            {
                btn.transition = template.transition;
                btn.colors = template.colors;
                btn.spriteState = template.spriteState;
                btn.animationTriggers = template.animationTriggers;
            }
            btn.targetGraphic = img;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };

            // 文字：克隆原版 TMP 的字体/字号/自适应/样式/对齐/颜色，只换内容
            var srcTmp = template != null ? template.GetComponentInChildren<TMP_Text>(true) : null;
            var labelGo = new GameObject("Label", typeof(RectTransform));
            var labelRt = (RectTransform)labelGo.transform;
            labelRt.SetParent(rt, false);
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = Vector2.zero;
            labelRt.offsetMax = Vector2.zero;
            var tmp = labelGo.AddComponent<TextMeshProUGUI>();
            if (srcTmp != null)
            {
                tmp.font = srcTmp.font;
                tmp.fontSize = srcTmp.fontSize;
                tmp.enableAutoSizing = srcTmp.enableAutoSizing;
                tmp.fontSizeMin = srcTmp.fontSizeMin;
                tmp.fontSizeMax = srcTmp.fontSizeMax;
                tmp.fontStyle = srcTmp.fontStyle;
                tmp.alignment = srcTmp.alignment;
                tmp.color = srcTmp.color;
                var colorTmp = colorSource != null ? colorSource.GetComponentInChildren<TMP_Text>(true) : null;
                if (colorTmp != null) tmp.color = colorTmp.color;
                tmp.characterSpacing = srcTmp.characterSpacing;
                tmp.wordSpacing = srcTmp.wordSpacing;
                tmp.lineSpacing = srcTmp.lineSpacing;
            }
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.raycastTarget = false;
            tmp.text = label ?? "";
            // 两档字色全部克隆自原版页签（不写死）：当前页签字色 ← 模板（m_tabCraft），
            // 非当前页签字色 ← colorSource（m_tabUpgrade）。都没取到就退回自己当前的色，绝不猜。
            currentColor = srcTmp != null ? srcTmp.color : tmp.color;
            idleColor = colorSource != null && colorSource.GetComponentInChildren<TMP_Text>(true) != null
                ? colorSource.GetComponentInChildren<TMP_Text>(true).color
                : currentColor;
            return btn;
        }

        private void BuildCharSheet(InventoryGui gui)
        {
            var invRoot = gui.m_inventoryRoot;
            if (invRoot == null)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] m_inventoryRoot missing, skip building char sheet");
                return;
            }

            // 面板宽自适应：1920 画布下 1040（x=840..1880 与 m_crafting/m_info 右缘对齐），
            // 窄屏按 Mathf.Min(1040, invRootW - 680) 收窄，左侧永远给 m_player 背包留 ≥160px 留白
            var invRootRt = invRoot as RectTransform;
            float invW = invRootRt != null ? invRootRt.rect.width : 1920f;
            float panelW = Mathf.Max(320f, Mathf.Min(CharSheetPanelW, invW - 680f));
            const float panelH = CharSheetPanelH;
            float leftW = Mathf.Round(panelW * 0.46f);
            float rightX = SheetPad + leftW + SheetPad;
            float rightW = panelW - rightX - SheetPad;
            float dividerTopY = SheetPad + Mathf.Max(ModeBtnH, CharTabH) + 10f;
            float contentTop = dividerTopY + 1f + 10f;
            float contentH = panelH - contentTop - SheetPad;

            _charSheetPanel = DdUiKit.NativePlate(invRoot, "_charSheetPanel",
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-CharSheetRightPad, CharSheetTopPad), new Vector2(panelW, panelH));

            // 左上模式切换行：工艺合成 | 角色（各 188×30，缝 10px；NativeTab pos.y 为向下正偏移）
            _modeCraftBtn = DdUiKit.NativeTab(_charSheetPanel, "ModeCraft", ModeLabelCraft(),
                new Vector2(SheetPad, SheetPad), new Vector2(ModeBtnW, ModeBtnH), 13,
                out _modeCraftLabel, DdUiKit.NativePaletteLegacy.TabGlassIdle, DdUiKit.NativePaletteLegacy.TabGlassActive,
                DdUiKit.UiSkinPalette.Legacy);
            _modeCraftBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            _modeCraftBtn.onClick.AddListener(delegate { ExitCharacterMode(); });

            _modeCharBtn = DdUiKit.NativeTab(_charSheetPanel, "ModeChar", ModeLabelCharacter(),
                new Vector2(SheetPad + ModeBtnW + ModeGap, SheetPad), new Vector2(ModeBtnW, ModeBtnH), 13,
                out _modeCharLabel, DdUiKit.NativePaletteLegacy.TabGlassIdle, DdUiKit.NativePaletteLegacy.TabGlassActive,
                DdUiKit.UiSkinPalette.Legacy);
            _modeCharBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            _modeCharBtn.onClick.AddListener(delegate { EnterCharacterMode(); });

            // 右上子页签行：属性 | 技能 | 魂骨（各 ~98×30，缝 4px，紧贴右区左缘，与模式行齐平且下方留足间隙）
            float charTabW = Mathf.Min(CharTabW, Mathf.Max(48f, (rightW - CharTabGap * 2f) / 3f));
            _tabAppearanceBtn = DdUiKit.NativeTab(_charSheetPanel, "CharTabAppearance", CharTabLabel(CharTab.Appearance),
                new Vector2(rightX + (charTabW + CharTabGap) * 2f, SheetPad), new Vector2(charTabW, CharTabH), 12, out _tabAppearanceLabel,
                DdUiKit.UiSkinPalette.Legacy);
            _tabAppearanceBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            _tabAppearanceBtn.onClick.AddListener(delegate { OnCharTabClicked(CharTab.Appearance); });

            // 金色 ↑ 角标（魂骨升级提示，CharSheetBadge 唯一真源）：M6-02 随魂骨收口挂到「魂骨」页签按钮右上角
            _badgeText = DdUiKit.NewTopLeftText(_tabAppearanceBtn.transform, "Badge",
                new Vector2(charTabW - 16f, 2f), new Vector2(14f, 14f), 12,
                DdUiKit.NativePaletteLegacy.Gold, TextAnchor.MiddleCenter, outline: true);
            _badgeText.text = "↑";
            _badgeText.gameObject.SetActive(false);
            _badgeComp = _badgeText.gameObject.AddComponent<CharSheetBadge>();
            _badgeComp.Label = _badgeText;

            _tabSkillsBtn = DdUiKit.NativeTab(_charSheetPanel, "CharTabSkills", CharTabLabel(CharTab.Skills),
                new Vector2(rightX + charTabW + CharTabGap, SheetPad), new Vector2(charTabW, CharTabH), 12, out _tabSkillsLabel,
                DdUiKit.UiSkinPalette.Legacy);
            _tabSkillsBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            _tabSkillsBtn.onClick.AddListener(delegate { OnCharTabClicked(CharTab.Skills); });

            _tabAttributesBtn = DdUiKit.NativeTab(_charSheetPanel, "CharTabAttributes", CharTabLabel(CharTab.Attributes),
                new Vector2(rightX, SheetPad), new Vector2(charTabW, CharTabH), 12, out _tabAttributesLabel,
                DdUiKit.UiSkinPalette.Legacy);
            _tabAttributesBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            _tabAttributesBtn.onClick.AddListener(delegate { OnCharTabClicked(CharTab.Attributes); });

            // 两条金铜分隔线：顶部横线（模式/子页签行下留 10px+）+ 左右区竖线（均传向下正偏移）
            DdUiKit.NativeDivider(_charSheetPanel, "DividerTop",
                new Vector2(SheetPad, dividerTopY), panelW - SheetPad * 2f, DdUiKit.UiSkinPalette.Legacy);
            NewVerticalDivider(_charSheetPanel, "DividerMid",
                new Vector2(rightX - 9f, contentTop), contentH);

            // 左侧常驻容器（M6-02：左列装备占位 / 中央 3D 实时预览 / 预览正下方魂环槽 / 右列快捷栏占位 / 魂骨摘要入口）
            if (_appearanceView != null) _appearanceView.ReleasePreview();
            _leftCommonRoot = DdUiKit.NewRect(_charSheetPanel, "_leftCommonRoot",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            _leftCommonRoot.anchoredPosition = new Vector2(SheetPad, -contentTop);
            _leftCommonRoot.sizeDelta = new Vector2(leftW, contentH);

            _appearanceView = new CraftingTabAppearanceView();
            _appearanceView.BuildLeftCommon(_leftCommonRoot, panelW);
            _statsView = new CraftingTabStatsView();

            // 右区三子视图容器（BuildRightView 内部写 -pos.y，此处传向下正偏移 contentTop）
            _viewAppearance = BuildRightView(_charSheetPanel, "DdViewAppearance",
                new Vector2(rightX, contentTop), new Vector2(rightW, contentH));
            _viewSkills = BuildRightView(_charSheetPanel, "DdViewSkills",
                new Vector2(rightX, contentTop), new Vector2(rightW, contentH));
            _viewAttributes = BuildRightView(_charSheetPanel, "DdViewAttributes",
                new Vector2(rightX, contentTop), new Vector2(rightW, contentH));

            // Tooltip 挂到原版 GUI Canvas 根，ShowAt 的 canvas 局部坐标换算才是精确的
            var canvas = _viewAttributes != null ? _viewAttributes.GetComponentInParent<Canvas>() : null;
            Transform tooltipParent = canvas != null ? canvas.transform : _charSheetPanel;
            _tooltip = DdUiKit.NewTooltip(tooltipParent, "DdSkillTooltip", new Vector2(330f, 220f));
            _appearanceView.AttachTooltip(_tooltip);

            BuildCharViews(panelW);

            // 初始状态：Craft 模式，原生面板隐藏
            _charSheetPanel.gameObject.SetActive(false);
            UpdateModeVisuals();
            UpdateCharTabVisuals();
        }

        // ---------- dd_uiprobe 桥 B1（波 2）：选中态真源（只读，零缓存、零写） ----------

        /// <summary>dd_uiprobe 真源：角色模式当前子页签（CharTab：Appearance=0 / Skills=1 / Attributes=2）。
        /// Instance 未建 ⇒ -1 哨兵（避「空实例选哪个枚举值」歧义）；只读 _state.ActiveCharTab，禁缓存、禁写。</summary>
        public static int ProbeActiveCharTab
        {
            get
            {
                var inst = Instance;
                return inst != null ? (int)inst._state.ActiveCharTab : -1;
            }
        }

        // M4 切片 B/C/D：外观右区由 CraftingTabAppearanceView 构建，技能右区由 CraftingTabBoneView 构建，
        // 属性右区由 CraftingTabStatsView 构建
        private void BuildCharViews(float panelW)
        {
            if (_viewAppearance != null && _appearanceView != null)
            {
                _appearanceView.BuildAppearanceView(_viewAppearance, panelW);
                _bonesContent = _appearanceView.BonesContent;
            }
            if (_viewSkills != null)
            {
                _ringsContent = CraftingTabBoneView.BuildSkillsView(_viewSkills, panelW, _swap, _tooltip, ExecuteSwap);
                // M8-05a：技能子页签右上角挂「魂技工坊」入口（additive，面板自身独立 Canvas，不占右区布局）
                SkillForgePanel.BuildEntry(_viewSkills);
                // M8-03 ui2：技能子页签右上角挂「演出精调」入口（additive，独立 Canvas，管理员门禁）
                PresentationTuningPanel.BuildEntry(_viewSkills);
                // M8-02：技能子页签右上角挂「管理」入口（服主管理面板，门禁关闭时隐藏）；
                // 「技能库治理」入口已随 02 波搬进服主管理面板的模板库页签（SkillLibraryAdminPanel.BuildEntry 搬家）
                AdminPanel.BuildEntry(_viewSkills);
                // 成长路线 B4（Q1=A）：技能子页签右上角挂「成长路线」入口（additive，独立 Canvas；排在前三颗左侧）
                GrowthRoutePanel.BuildEntry(_viewSkills);
                // 精调（魂力投入）：技能子页签右上角挂「魂力投入」入口（additive，独立 Canvas；排在成长路线左侧）
                TunePanel.BuildEntry(_viewSkills);
            }
            if (_viewAttributes != null && _statsView != null) _statsView.Build(_viewAttributes, panelW);
            HideAllViews();
        }

        // 右区子视图容器：固定左上点锚摆位 + 深色薄底（吞掉底层残余点击，raycastTarget）
        private RectTransform BuildRightView(Transform parent, string name, Vector2 pos, Vector2 size)
        {
            var rt = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            rt.anchoredPosition = new Vector2(pos.x, -pos.y);
            rt.sizeDelta = size;
            // 尘 2026-12-08 口径：子页不再自建背景板——统一透出 CraftingTabHost 的 NativePlate 大底。
            // 这里只保留一个全透明射线面（吞掉底层残余点击，外观零影响）。
            var bg = DdUiKit.NewRect(rt, "Bg", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            bg.offsetMin = Vector2.zero;
            bg.offsetMax = Vector2.zero;
            var img = bg.gameObject.AddComponent<Image>();
            img.color = DdUiKit.K(new Color(0f, 0f, 0f, 0f));
            img.raycastTarget = true;
            return rt;
        }

        // 左右区竖向 1px 金铜分隔线（FrameStrong；NewTopLeftImage 内部走纯代码 RoundSprite 零资产依赖）
        private static Image NewVerticalDivider(Transform parent, string name, Vector2 pos, float height)
        {
            return DdUiKit.NewTopLeftImage(parent, name, pos, new Vector2(1f, height),
                DdUiKit.NativePaletteLegacy.FrameStrong, raycastTarget: false);
        }

        // ---------- IA 甲页签行布局：世界角点反算（幂等可重入，工单 10 终审口径） ----------

        /// <summary>把 rt 的四个世界角点换算成相对 space 的真实 left/top/width/height。</summary>
        private static void MeasureLocal(RectTransform rt, RectTransform space, out float left, out float top, out float width, out float height)
        {
            rt.GetWorldCorners(s_tabCorners);
            Vector3 min = space.InverseTransformPoint(s_tabCorners[0]);
            Vector3 max = space.InverseTransformPoint(s_tabCorners[2]);
            left = min.x;
            top = max.y;
            width = max.x - min.x;
            height = max.y - min.y;
        }

        /// <summary>
        /// 按原版「制作/升级」页签的真实世界角点反算「角色」按钮位置：
        /// 行顶/行高以「升级」页签为准，其被隐藏角点退化时回退「制作」页签同行参照；左边界取
        /// 「制作」右缘与可见「升级」右缘的更右者 + 6px，决不左压原版页签。幂等可重入。
        /// </summary>
        public void LayoutTabs()
        {
            try
            {
                if (!_built || _tabParent == null) return;
                if (_state.Mode != SheetMode.Craft) return; // Character 模式 m_crafting 隐藏，无需摆位
                var gui = _gui != null ? _gui : InventoryGui.instance;
                if (gui == null) return;
                var space = _tabParent as RectTransform;
                if (space == null) return;

                var upgRt = gui.m_tabUpgrade != null ? gui.m_tabUpgrade.transform as RectTransform : null;
                var crfRt = gui.m_tabCraft != null ? gui.m_tabCraft.transform as RectTransform : null;

                float upgL, upgT, upgW, upgH;
                if (upgRt != null) MeasureLocal(upgRt, space, out upgL, out upgT, out upgW, out upgH);
                else upgL = upgT = upgW = upgH = 0f;
                float crfL, crfT, crfW, crfH;
                if (crfRt != null) MeasureLocal(crfRt, space, out crfL, out crfT, out crfW, out crfH);
                else crfL = crfT = crfW = crfH = 0f;

                // 行基准：优先「升级」页签真实几何；其被隐藏时角点退化，回退「制作」页签同行参照，再退固定高
                float rowTop = (upgRt != null && upgH > 1f) ? upgT : crfT;
                float rowH = (upgRt != null && upgH > 1f) ? upgH : (crfH > 1f ? crfH : TabFallbackH);

                // 左边界：「制作」右缘起步；「升级」可见且更靠右时取其右缘
                float leftEdge = crfW > 1f ? crfL + crfW : upgL;
                if (gui.m_tabUpgrade != null && gui.m_tabUpgrade.gameObject.activeSelf && upgW > 1f)
                    leftEdge = Mathf.Max(leftEdge, upgL + upgW);

                float ax = -space.pivot.x * space.rect.width;
                float ay = (1f - space.pivot.y) * space.rect.height;
                PlaceNativeTab(_charEntryButton, leftEdge + EntryGap, rowTop, EntryTabW, rowH, ax, ay);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] tab layout failed: " + e.Message);
            }
        }

        /// <summary>点锚 (0,1) / 左上轴心摆放原生页签，并同步根 / Bg / FrameOuter / Label 尺寸。</summary>
        private static void PlaceNativeTab(Button btn, float left, float top, float width, float height, float anchorX, float anchorY)
        {
            if (btn == null) return;
            var rt = btn.transform as RectTransform;
            if (rt == null) return;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = new Vector2(left - anchorX, top - anchorY);
            var bg = rt.Find("Bg") as RectTransform;
            if (bg != null) bg.sizeDelta = new Vector2(width, height);
            var frame = rt.Find("FrameOuter") as RectTransform;
            if (frame != null) frame.sizeDelta = new Vector2(width + 2f, height + 2f);
            var inner = rt.Find("FrameInner") as RectTransform;
            if (inner != null) inner.sizeDelta = new Vector2(width - 4f, 1f);
            var label = rt.Find("Label") as RectTransform;
            if (label != null) label.sizeDelta = new Vector2(width, height);
        }

        // ---------- 模式与子页签切换 ----------

        /// <summary>切入「角色」模式：压制原版内容、隐藏 m_crafting、显示原生石质大面板。</summary>
        public void EnterCharacterMode()
        {
            try
            {
                if (_gui == null) return;
                if (!_state.IsCharacterMode)
                {
                    _state.SwitchToMode(SheetMode.Character);
                    // 与原版选中态一致：原版两页签解除选中（interactable=true），避免双选中视觉
                    if (_gui.m_tabCraft != null) _gui.m_tabCraft.interactable = true;
                    if (_gui.m_tabUpgrade != null) _gui.m_tabUpgrade.interactable = true;
                    SuppressVanillaContent();
                    if (_gui.m_crafting != null) _gui.m_crafting.gameObject.SetActive(false);
                }
                if (_charSheetPanel != null)
                {
                    _charSheetPanel.gameObject.SetActive(true);
                    _charSheetPanel.SetAsLastSibling();
                }
                _swap.Cancel();
                ShowCharViewFor(_state.ActiveCharTab);
                UpdateModeVisuals();
                UpdateCharTabVisuals();
                RefreshActiveViewNow();
                _nextRefresh = 0f;
                DouluoPlugin.Log.LogInfo("[CraftingTabs] entered character sheet (charTab=" + _state.ActiveCharTab + ")");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] enter character mode failed: " + e.Message);
            }
        }

        /// <summary>切角色子页签（外观/技能/属性）；不在角色模式时先隐式切入角色模式。</summary>
        public void OnCharTabClicked(CharTab tab)
        {
            try
            {
                if (_gui == null) return;
                if (_state.IsCharacterMode && _state.ActiveCharTab == tab) return;
                if (!_state.IsCharacterMode) EnterCharacterMode();
                _state.SwitchToCharTab(tab);
                _swap.Cancel();
                ShowCharViewFor(tab);
                UpdateModeVisuals();
                UpdateCharTabVisuals();
                RefreshActiveViewNow();
                _nextRefresh = 0f;
                DouluoPlugin.Log.LogInfo("[CraftingTabs] switched to char tab " + tab);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] char tab switch failed: " + e.Message);
            }
        }

        // 旧五页签入口（探针/兼容适配）：Mod 页签 → 对应角色子页签
        private void OnModTabClicked(CraftingTab tab)
        {
            OnCharTabClicked(CraftingTabMapping.CharTabOf(tab));
        }

        /// <summary>切回「工艺合成」模式：恢复原版容器/详情快照、恢复 m_crafting、隐藏原生面板。</summary>
        public void ExitCharacterMode()
        {
            try
            {
                if (!_built || _gui == null) return;
                if (_appearanceView != null) _appearanceView.ReleasePreview();
                if (!_state.IsCharacterMode)
                {
                    if (_gui.m_crafting != null && !_gui.m_crafting.gameObject.activeSelf)
                        _gui.m_crafting.gameObject.SetActive(true);
                    return;
                }
                _state.ReturnToVanillaTab(CraftingTab.Craft);
                bool[] restore;
                if (_state.TryTakeVanillaRestoreStates(out restore) && restore != null)
                {
                    ApplyVanillaStates(_gui, restore);
                }
                RestoreDetailObjects();
                if (_gui.m_crafting != null) _gui.m_crafting.gameObject.SetActive(true);
                if (_charSheetPanel != null) _charSheetPanel.gameObject.SetActive(false);
                _swap.Cancel();
                HideAllViews();
                if (_charEntryButton != null) _charEntryButton.interactable = true;
                // 补一次原版刷新，保证配方列表按最新工位状态重建
                if (s_updateCraftingPanelMethod != null)
                {
                    try { s_updateCraftingPanelMethod.Invoke(_gui, new object[] { true }); }
                    catch (Exception e) { DouluoPlugin.Log.LogWarning("[CraftingTabs] craft refresh after exit failed: " + e.Message); }
                }
                UpdateModeVisuals();
                UpdateCharTabVisuals();
                LayoutTabs();
                _nextRefresh = 0f;
                DouluoPlugin.Log.LogInfo("[CraftingTabs] exited character sheet");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] exit character mode failed: " + e.Message);
            }
        }

        // 点回原版「制作/升级」（探针 Craft/Upgrade 亦走此路径）：角色模式下先完整恢复原版界面
        public void OnVanillaTabPressed(CraftingTab tab)
        {
            try
            {
                if (!_built || _gui == null) return;
                if (!_state.IsCharacterMode)
                {
                    if (_gui.m_crafting != null && !_gui.m_crafting.gameObject.activeSelf)
                        _gui.m_crafting.gameObject.SetActive(true);
                    return;
                }
                ExitCharacterMode();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] vanilla tab restore failed: " + e.Message);
            }
        }

        /// <summary>Character 模式逐帧兜底：补隐藏原版容器并确保 m_crafting 不意外复活（Harmony Prefix 共用）。</summary>
        public void EnsureCraftingHidden()
        {
            try
            {
                if (_gui == null) return;
                ResuppressVanillaContent();
                if (_gui.m_crafting != null && _gui.m_crafting.gameObject.activeSelf)
                    _gui.m_crafting.gameObject.SetActive(false);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] ensure crafting hidden failed: " + e.Message);
            }
        }

        private void UpdateModeVisuals()
        {
            bool character = _state.IsCharacterMode;
            // 与子页签同一约定（见 UpdateCharTabVisuals）：当前模式页签 interactable=false ⇒ DdTabButton 走
            // Disabled=激活态。旧写法两处都反了：当前模式页签拿到 Idle 色且仍可点，另一颗拿到 Active 色却被禁用。
            if (_modeCraftBtn != null) _modeCraftBtn.interactable = character;
            if (_modeCharBtn != null) _modeCharBtn.interactable = !character;
            SetNativeTabLabel(_modeCraftLabel, !character, DdUiKit.NativePaletteLegacy.TabGlassIdleText, DdUiKit.NativePaletteLegacy.TabGlassActiveText);
            SetNativeTabLabel(_modeCharLabel, character, DdUiKit.NativePaletteLegacy.TabGlassIdleText, DdUiKit.NativePaletteLegacy.TabGlassActiveText);
            // 尘 2026-12-08（r20）：入口钮是原版页签行的第 3 颗，字色必须跟原版「当前/非当前」同约定——
            // 在角色页 = 当前页签（金，#FFB75C 系）／回到工艺合成 = 非当前页签（灰，#D8D8D8 系）。
            // 两档色都是建造时从原版页签克隆落库的，不写死色值；TMP 侧沿用原版口径，不再过 K()。
            if (_charEntryLabel != null) _charEntryLabel.color = character ? _entryColorCurrent : _entryColorIdle;
        }

        private void UpdateCharTabVisuals()
        {
            CharTab active = _state.ActiveCharTab;
            if (_tabAppearanceBtn != null) _tabAppearanceBtn.interactable = active != CharTab.Appearance;
            if (_tabSkillsBtn != null) _tabSkillsBtn.interactable = active != CharTab.Skills;
            if (_tabAttributesBtn != null) _tabAttributesBtn.interactable = active != CharTab.Attributes;
            SetNativeTabLabel(_tabAppearanceLabel, active == CharTab.Appearance, DdUiKit.NativePaletteLegacy.TabGlassIdleText, DdUiKit.NativePaletteLegacy.TabGlassActiveText);
            SetNativeTabLabel(_tabSkillsLabel, active == CharTab.Skills, DdUiKit.NativePaletteLegacy.TabGlassIdleText, DdUiKit.NativePaletteLegacy.TabGlassActiveText);
            SetNativeTabLabel(_tabAttributesLabel, active == CharTab.Attributes, DdUiKit.NativePaletteLegacy.TabGlassIdleText, DdUiKit.NativePaletteLegacy.TabGlassActiveText);
            // M8-02：切页签/切入角色模式时刷新「管理」「演出精调」入口显隐（devcommands / 房主门禁可能刚切换）
            AdminPanel.RefreshEntryVisibility();
            PresentationTuningPanel.RefreshEntryVisibility();
            // 显隐刷新后立即重排：被隐藏的入口不占位，可见入口从右到左贴紧。
            EntryButtonStrip.Relayout();
        }

        private static void SetNativeTabLabel(TMP_Text label, bool selected, Color idle, Color active)
        {
            if (label == null) return;
            label.color = DdUiKit.K(selected ? active : idle);
        }

        private void ShowCharViewFor(CharTab tab)
        {
            // M6-08：切子页签/切入角色模式时隐藏 tooltip，避免左区悬停 tooltip 跨页 pinned 遮挡
            if (_tooltip != null) _tooltip.Hide();
            if (_viewAppearance != null)
            {
                _viewAppearance.gameObject.SetActive(tab == CharTab.Appearance);
                if (tab == CharTab.Appearance) _viewAppearance.SetAsLastSibling();
            }
            if (_viewSkills != null)
            {
                _viewSkills.gameObject.SetActive(tab == CharTab.Skills);
                if (tab == CharTab.Skills) _viewSkills.SetAsLastSibling();
            }
            if (_viewAttributes != null)
            {
                _viewAttributes.gameObject.SetActive(tab == CharTab.Attributes);
                if (tab == CharTab.Attributes) _viewAttributes.SetAsLastSibling();
            }
        }

        private void HideAllViews()
        {
            if (_viewAppearance != null) _viewAppearance.gameObject.SetActive(false);
            if (_viewSkills != null) _viewSkills.gameObject.SetActive(false);
            if (_viewAttributes != null) _viewAttributes.gameObject.SetActive(false);
            if (_tooltip != null) _tooltip.Hide();
        }

        // ---------- 原版容器显隐（固定顺序与 CraftingTabRules.VanillaContainerCount 对应） ----------

        private static bool[] CaptureVanillaStates(InventoryGui gui)
        {
            var s = new bool[CraftingTabRules.VanillaContainerCount];
            s[0] = Active(gui.m_recipeListRoot);
            s[1] = Active(gui.m_recipeListScroll);
            s[2] = Active(gui.m_repairPanel);
            s[3] = Active(gui.m_repairPanelSelection);
            s[4] = Active(gui.m_repairButton);
            s[5] = Active(gui.m_repairButtonGlow);
            s[6] = Active(gui.m_craftProgressPanel);
            s[7] = Active(gui.m_craftButton);
            s[8] = Active(gui.m_craftCancelButton);
            return s;
        }

        private static void ApplyVanillaStates(InventoryGui gui, bool[] states)
        {
            if (gui == null || states == null) return;
            if (states.Length < CraftingTabRules.VanillaContainerCount) return;
            SetActive(gui.m_recipeListRoot, states[0]);
            SetActive(gui.m_recipeListScroll, states[1]);
            SetActive(gui.m_repairPanel, states[2]);
            SetActive(gui.m_repairPanelSelection, states[3]);
            SetActive(gui.m_repairButton, states[4]);
            SetActive(gui.m_repairButtonGlow, states[5]);
            SetActive(gui.m_craftProgressPanel, states[6]);
            SetActive(gui.m_craftButton, states[7]);
            SetActive(gui.m_craftCancelButton, states[8]);
        }

        private void SuppressVanillaContent()
        {
            if (_gui == null) return;
            _state.BeginSuppressVanilla(CaptureVanillaStates(_gui));
            ApplyVanillaStates(_gui, VanillaStatesHidden);
            EnsureDetailNodes();
            if (_detailNodes == null) return;
            if (_detailSnapshot == null)
            {
                _detailSnapshot = new bool[_detailNodes.Length];
                for (int i = 0; i < _detailNodes.Length; i++)
                {
                    var n = _detailNodes[i];
                    _detailSnapshot[i] = n != null && n.activeSelf;
                }
            }
            for (int i = 0; i < _detailNodes.Length; i++)
            {
                var n = _detailNodes[i];
                if (n != null) n.SetActive(false);
            }
        }

        public void ResuppressVanillaContent()
        {
            if (_gui == null || !_state.IsVanillaSuppressed) return;
            ApplyVanillaStates(_gui, VanillaStatesHidden);
            EnsureDetailNodes();
            if (_detailNodes == null) return;
            for (int i = 0; i < _detailNodes.Length; i++)
            {
                var n = _detailNodes[i];
                if (n != null && n.activeSelf) n.SetActive(false);
            }
        }

        // 右侧详情区节点缓存：仅在缺缓存时构建一次（重开背包后由 OnInventoryReopened 清空，
        // 以便按当前 gui 重新收集绑定）。收集动作绝不进入逐帧路径，避免 Update 产生逐帧 GC。
        private void EnsureDetailNodes()
        {
            if (_detailNodes != null || _gui == null) return;
            _detailNodes = CollectDetailObjects(_gui);
        }

        // 收集原版右侧详情区全部真实节点（判空再取 .gameObject；m_recipeRequirementList 展开每个非空元素）。
        // 字段均经 assembly_valheim.dll IL 核实存在（含 m_recipeDecription 原版少一个 s 的拼写）。
        private static GameObject[] CollectDetailObjects(InventoryGui g)
        {
            var list = new List<GameObject>();
            for (int i = 0; i < DetailFieldInfos.Length; i++)
            {
                var fi = DetailFieldInfos[i];
                if (fi == null) continue;
                object value = fi.GetValue(g);
                if (value == null) continue;
                if (value is GameObject) { list.Add((GameObject)value); continue; }
                var comp = value as Component;
                if (comp != null) { list.Add(comp.gameObject); continue; }
                var arr = value as GameObject[];
                if (arr == null) continue;
                for (int k = 0; k < arr.Length; k++)
                {
                    if (arr[k] != null) list.Add(arr[k]);
                }
            }
            return list.ToArray();
        }

        // 按 _detailSnapshot 还原右侧详情区节点并清空快照（下次压制时重新捕获真实状态）
        private void RestoreDetailObjects()
        {
            if (_detailSnapshot == null || _detailNodes == null)
            {
                _detailSnapshot = null;
                return;
            }
            int count = _detailNodes.Length < _detailSnapshot.Length ? _detailNodes.Length : _detailSnapshot.Length;
            for (int i = 0; i < count; i++)
            {
                var n = _detailNodes[i];
                if (n != null) n.SetActive(_detailSnapshot[i]);
            }
            _detailSnapshot = null;
        }

        private static bool Active(Component c)
        {
            return c != null && c.gameObject.activeSelf;
        }

        private static void SetActive(Component c, bool state)
        {
            if (c != null) c.gameObject.SetActive(state);
        }

        // ---------- 9 槽换位与悬停（供探针及切片 D 技能页复用） ----------

        private void ExecuteSwap(int slotA, int slotB)
        {
            var p = Player.m_localPlayer;
            if (p == null) return;
            var soul = SoulState.Ensure(p);
            // 走既有服务端校验路径：只读档/空槽/同槽一律拒绝，成功后落盘
            bool ok = SkillSystem.SwapSlots(soul, slotA + 1, slotB + 1);
            if (ok) DouluoPlugin.ShowMsg(L.T("skill_swap_done"));
        }

        // ---------- 黑盒探针（dd_charsheet 只读输出） ----------

        public static string DebugInfo()
        {
            try
            {
                var inst = CraftingTabHost.Instance;
                if (inst == null)
                {
                    return "mounted=False cfg=" + (DouluoPlugin.CfgShowCharSheet != null
                        ? DouluoPlugin.CfgShowCharSheet.Value.ToString() : "null");
                }
                return inst.InstanceDebugInfo();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] DebugInfo failed: " + e.Message);
                return "debug failed: " + e.Message;
            }
        }

        private string InstanceDebugInfo()
        {
            var sb = new StringBuilder();
            sb.Append("mounted=").Append(_built)
              .Append(" cfg=").Append(DouluoPlugin.CfgShowCharSheet != null ? DouluoPlugin.CfgShowCharSheet.Value.ToString() : "null")
              .Append(" invVisible=").Append(InventoryGui.IsVisible())
              .Append(" mode=").Append(_state.Mode.ToString())
              .Append(" charTab=").Append(_state.ActiveCharTab.ToString())
              .Append(" activeTab=").Append(_state.ActiveTab.ToString())
              .Append(" modTabActive=").Append(_state.IsModTabActive)
              .Append(" suppressed=").Append(_state.IsVanillaSuppressed)
              .Append(" craftingVisible=").Append(_gui != null && _gui.m_crafting != null && _gui.m_crafting.gameObject.activeSelf)
              .Append(" panelVisible=").Append(_charSheetPanel != null && _charSheetPanel.gameObject.activeSelf)
              .Append(" appearanceView=").Append(_viewAppearance != null && _viewAppearance.gameObject.activeSelf)
              .Append(" skillsView=").Append(_viewSkills != null && _viewSkills.gameObject.activeSelf)
              .Append(" attributesView=").Append(_viewAttributes != null && _viewAttributes.gameObject.activeSelf)
              .Append(" swapSelected=").Append(_swap.Selected)
              .Append(" swapDrag=").Append(_swap.DragSource)
              .Append(" previewActive=").Append(_appearanceView != null && _appearanceView.IsPreviewActive);
            return sb.ToString();
        }

        // ---------- 工单 09 黑盒探针（dd_charsheet tab/text/badge/swap；页签切换走真实点击路径，零后门） ----------

        /// <summary>
        /// 切换页签（M4 IA 甲平滑升级，旧名别名零破损）：Craft/Upgrade 走原版恢复路径；
        /// Appearance/Skills/Attributes 走角色子页签点击路径；Overview→Attributes、Rings→Skills、
        /// Bones→Appearance 旧名别名回显 mapped=<新名>，保证回归 F11 / -WithOcr 断言无缝兼容。
        /// </summary>
        public static string ProbeSwitchTab(string name)
        {
            var inst = Instance;
            if (inst == null) return "mounted=False";
            if (!InventoryGui.IsVisible()) return "invVisible=False";
            try
            {
                string canonical = CharSheetTabNames.Canonical(name);
                if (canonical == null) return "badTab=" + name;
                SheetMode mode = CharSheetTabNames.ModeOf(canonical);
                string mapped = null;
                if (mode == SheetMode.Craft)
                {
                    inst.OnVanillaTabPressed(CharSheetTabNames.VanillaTabOf(canonical));
                }
                else
                {
                    CharTab tab = CharSheetTabNames.CharTabOf(canonical);
                    if (CharSheetTabNames.IsAlias(canonical)) mapped = CharSheetTabNames.CanonicalCharTab(tab);
                    inst.OnCharTabClicked(tab);
                }
                return "tabOk=" + canonical + (mapped != null ? " mapped=" + mapped : "")
                    + " mode=" + mode + " " + inst.InstanceDebugInfo();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] probe tab switch failed: " + e.Message);
                return "tabFailed=" + e.Message;
            }
        }

        /// <summary>
        /// 强制刷新当前激活子视图并导出全部可读文本（TMP_Text + Legacy Text，换行替换为 /，供端内断言）。
        /// M6-02 探针扩展：除右区激活视图外，同时扫左区常驻根 _leftCommonRoot（前缀 |L），使左区布局可断言。
        /// </summary>
        public static string ProbeExportText()
        {
            var inst = Instance;
            if (inst == null) return "mounted=False";
            if (!inst._built) return "built=False";
            try
            {
                inst.RefreshActiveViewNow();
                RectTransform view = inst.ActiveViewRect();
                if (view == null) return "noActiveView activeTab=" + inst._state.ActiveTab;
                var sb = new StringBuilder();
                sb.Append("activeTab=").Append(inst._state.ActiveTab);
                int idx = 0;
                AppendRootTexts(sb, "T", view, ref idx);
                if (inst._leftCommonRoot != null)
                {
                    AppendRootTexts(sb, "L", inst._leftCommonRoot, ref idx);
                }
                return sb.ToString();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] probe export failed: " + e.Message);
                return "exportFailed=" + e.Message;
            }
        }

        // 遍历某根节点子树全部激活可见 TMP_Text + Legacy Text，追加为 |<prefix><idx>:<text>（换行替换为 /）
        private static void AppendRootTexts(StringBuilder sb, string prefix, Transform root, ref int idx)
        {
            if (root == null) return;
            var texts = root.GetComponentsInChildren<Text>(true);
            var tmps = root.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < tmps.Length; i++)
            {
                var tx = tmps[i];
                if (tx == null || string.IsNullOrEmpty(tx.text)) continue;
                if (!tx.gameObject.activeInHierarchy) continue;
                sb.Append(" |").Append(prefix).Append(idx).Append(":").Append(tx.text.Replace("\n", " / "));
                idx++;
            }
            for (int i = 0; i < texts.Length; i++)
            {
                var tx = texts[i];
                if (tx == null || string.IsNullOrEmpty(tx.text)) continue;
                if (!tx.gameObject.activeInHierarchy) continue;
                sb.Append(" |").Append(prefix).Append(idx).Append(":").Append(tx.text.Replace("\n", " / "));
                idx++;
            }
        }

        /// <summary>只读回显「魂骨」页签按钮右上角金色 ↑ 角标激活态（读取 CharSheetBadge 组件，强制刷新后不改变状态）。</summary>
        public static string ProbeBadgeInfo()
        {
            var inst = Instance;
            if (inst == null) return "mounted=False";
            try
            {
                CraftingTabBoneView.RefreshTabsAndBadge(inst);
                var comp = inst._badgeComp;
                if (comp != null)
                {
                    return "badgeActive=" + comp.BadgeActive + " badgeText=" + comp.BadgeText;
                }
                var badge = inst.BonesTabBadge;
                bool active = badge != null && badge.gameObject.activeSelf;
                return "badgeActive=" + active + (badge != null ? (" badgeText=" + badge.text) : " badge=null");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] probe badge failed: " + e.Message);
                return "badgeFailed=" + e.Message;
            }
        }

        /// <summary>点击两下高亮互换模式：第 1 击选中 slotA，第 2 击 slotB 产出换位请求并落盘。</summary>
        public static string ProbeSwap(int slotA, int slotB)
        {
            var inst = Instance;
            if (inst == null) return "mounted=False";
            if (slotA < 0 || slotA > 8 || slotB < 0 || slotB > 8) return "badSlot";
            try
            {
                inst._swap.Cancel();
                inst._swap.TryClick(slotA);
                SlotSwapRequest req = inst._swap.TryClick(slotB);
                if (!req.IsValid)
                {
                    inst._swap.Cancel();
                    CraftingTabBoneView.RefreshSkillsView();
                    return "swap=False reason=invalid";
                }
                inst.ExecuteSwap(req.SlotA, req.SlotB);
                inst._swap.Cancel();
                CraftingTabBoneView.RefreshSkillsView();
                if (inst._state.Mode == SheetMode.Character) inst.RefreshActiveViewNow();
                inst._nextRefresh = 0f;
                return "swap=True from=" + req.SlotA + " to=" + req.SlotB + " " + inst.InstanceDebugInfo();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] probe swap failed: " + e.Message);
                return "swapFailed=" + e.Message;
            }
        }

        // ---------- 工单 04 第 0 步：原生 UI 像素级排版只读探针（rect / sprite / tmpl / layers，零状态修改） ----------

        private static InventoryGui ProbeGui()
        {
            var inst = Instance;
            if (inst == null) return null;
            return inst._gui != null ? inst._gui : InventoryGui.instance;
        }

        /// <summary>只读导出关键面板几何：rect/anchoredPosition/activeSelf/世界角点（屏幕 + 画布局部坐标）。</summary>
        public static string ProbeRects()
        {
            var gui = ProbeGui();
            if (gui == null) return "mounted=False";

            // M6-09：AnimBrowser/SoundBrowser 独立 ScreenSpaceOverlay 画布（不同排序域），不依赖 InventoryGui；
            // 背包关闭时也要取证归位，故先于可见性闸门输出。
            var sb = new StringBuilder();
            if (AnimBrowser.Instance != null)
                sb.Append(PanelBackpackAvoidance.Probe("animBrowser", AnimBrowser.Instance.Panel, AnimBrowser.Instance.CanvasComp));
            if (SoundBrowser.Instance != null)
                sb.Append(PanelBackpackAvoidance.Probe("soundBrowser", SoundBrowser.Instance.Panel, SoundBrowser.Instance.CanvasComp));

            if (!InventoryGui.IsVisible()) return sb.Length > 0 ? sb.ToString() : "invVisible=False";
            try
            {
                var canvas = gui.GetComponentInParent<Canvas>();
                var canvasRect = canvas != null ? canvas.transform as RectTransform : null;
                Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
                AppendRectProbe(sb, "canvas", canvasRect, canvasRect, cam);
                AppendRectProbe(sb, "invRoot", gui.m_inventoryRoot as RectTransform, canvasRect, cam);
                AppendRectProbe(sb, "player", gui.m_player, canvasRect, cam);
                AppendRectProbe(sb, "crafting", gui.m_crafting, canvasRect, cam);
                AppendRectProbe(sb, "info", gui.m_info, canvasRect, cam);
                AppendRectProbe(sb, "trophies", gui.m_trophiesPanel != null ? gui.m_trophiesPanel.transform as RectTransform : null, canvasRect, cam);
                if (canvas != null)
                {
                    sb.Append(" |canvasMode=").Append(canvas.renderMode)
                      .Append(" scale=").Append(canvas.scaleFactor.ToString("0.###"));
                }
                return sb.ToString();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] probe rects failed: " + e.Message);
                return "rectsFailed=" + e.Message;
            }
        }

        private static void AppendRectProbe(StringBuilder sb, string key, RectTransform rt, RectTransform canvasRect, Camera cam)
        {
            sb.Append(" |").Append(key).Append('=');
            if (rt == null) { sb.Append("null"); return; }
            sb.Append("w=").Append(rt.rect.width.ToString("0.#"))
              .Append("h=").Append(rt.rect.height.ToString("0.#"))
              .Append(" ap=").Append(rt.anchoredPosition.x.ToString("0.#")).Append('/').Append(rt.anchoredPosition.y.ToString("0.#"))
              .Append(" act=").Append(rt.gameObject.activeSelf ? 1 : 0);
            rt.GetWorldCorners(s_tabCorners);
            sb.Append(" scr=");
            for (int i = 0; i < 4; i++)
            {
                Vector2 sp = RectTransformUtility.WorldToScreenPoint(cam, s_tabCorners[i]);
                if (i > 0) sb.Append(',');
                sb.Append(sp.x.ToString("0.#")).Append('/').Append(sp.y.ToString("0.#"));
            }
            if (canvasRect != null)
            {
                sb.Append(" cvs=");
                for (int i = 0; i < 4; i++)
                {
                    Vector3 lp = canvasRect.InverseTransformPoint(s_tabCorners[i]);
                    if (i > 0) sb.Append(',');
                    sb.Append(lp.x.ToString("0.#")).Append('/').Append(lp.y.ToString("0.#"));
                }
            }
        }

        /// <summary>遍历 m_crafting 与 m_player 子树 Image（最多 35 个不同路径节点），
        /// 打印 (路径, sprite.name, type, pixelsPerUnit, color)；并导出 m_playerName 的 TMP 字体信息。</summary>
        public static string ProbeSprites()
        {
            var gui = ProbeGui();
            if (gui == null) return "mounted=False";
            try
            {
                var sb = new StringBuilder();
                int found = 0;
                var seen = new HashSet<string>();
                AppendSpriteNodes(sb, "crafting", gui.m_crafting, ref found, seen);
                AppendSpriteNodes(sb, "player", gui.m_player, ref found, seen);
                if (found == 0) sb.Append("noImages");
                sb.Append(" |playerName=");
                if (gui.m_playerName != null)
                {
                    sb.Append("act=").Append(gui.m_playerName.gameObject.activeSelf ? 1 : 0)
                      .Append(" font=").Append(gui.m_playerName.font != null ? gui.m_playerName.font.name : "null")
                      .Append(" mat=").Append(gui.m_playerName.fontSharedMaterial != null ? gui.m_playerName.fontSharedMaterial.name : "null")
                      .Append(" size=").Append(gui.m_playerName.fontSize.ToString("0.##"));
                }
                else sb.Append("null");
                return sb.ToString();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] probe sprites failed: " + e.Message);
                return "spritesFailed=" + e.Message;
            }
        }

        private static void AppendSpriteNodes(StringBuilder sb, string rootKey, RectTransform root, ref int found, HashSet<string> seen)
        {
            if (root == null || found >= 35) return;
            var images = root.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < images.Length && found < 35; i++)
            {
                var img = images[i];
                if (img == null || img.transform == null) continue;
                string path = rootKey + "/" + RelPath(img.transform, root);
                if (!seen.Add(path)) continue;
                sb.Append(" |").Append(path)
                  .Append(" spr=").Append(img.sprite != null ? img.sprite.name : "null")
                  .Append(" type=").Append(img.type)
                  .Append(" ppu=").Append(img.pixelsPerUnit.ToString("0.##"))
                  .Append(" rgba=").Append(img.color.r.ToString("0.##")).Append('/')
                  .Append(img.color.g.ToString("0.##")).Append('/')
                  .Append(img.color.b.ToString("0.##")).Append('/')
                  .Append(img.color.a.ToString("0.##"));
                found++;
            }
        }

        private static string RelPath(Transform t, Transform root)
        {
            string p = t.name;
            var cur = t.parent;
            while (cur != null && cur != root)
            {
                p = cur.name + "/" + p;
                cur = cur.parent;
            }
            return p;
        }

        /// <summary>导出 m_playerGrid.m_elementPrefab 层级：节点名、组件类型与所有 Image.sprite.name。</summary>
        public static string ProbeSlotTemplate()
        {
            var gui = ProbeGui();
            if (gui == null) return "mounted=False";
            try
            {
                if (gui.m_playerGrid == null) return "playerGrid=null";
                var prefab = gui.m_playerGrid.m_elementPrefab;
                if (prefab == null) return "elementPrefab=null";
                var sb = new StringBuilder();
                sb.Append("prefab=").Append(prefab.name).Append(" act=").Append(prefab.activeSelf ? 1 : 0);
                AppendPrefabTree(sb, prefab.transform, "", 0);
                return sb.ToString();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] probe slot template failed: " + e.Message);
                return "tmplFailed=" + e.Message;
            }
        }

        private static void AppendPrefabTree(StringBuilder sb, Transform t, string path, int depth)
        {
            if (t == null || depth > 6) return;
            string p = string.IsNullOrEmpty(path) ? t.name : path + "/" + t.name;
            sb.Append(" |").Append(p).Append('{');
            var comps = t.GetComponents<Component>();
            var names = new HashSet<string>();
            bool first = true;
            for (int i = 0; i < comps.Length; i++)
            {
                var c = comps[i];
                if (c == null) continue;
                string tn = c.GetType().Name;
                if (!names.Add(tn)) continue;
                sb.Append(first ? "" : "+").Append(tn);
                first = false;
            }
            sb.Append('}');
            var img = t.GetComponent<Image>();
            if (img != null) sb.Append(" img=").Append(img.sprite != null ? img.sprite.name : "null");
            var tmp = t.GetComponent<TMP_Text>();
            if (tmp != null) sb.Append(" tmp=").Append(tmp.text != null ? tmp.text.Replace("\n", "/") : "null");
            for (int i = 0; i < t.childCount; i++) AppendPrefabTree(sb, t.GetChild(i), p, depth + 1);
        }

        /// <summary>统计 Player.m_localPlayer 视觉子树层名分布与节点数，并导出 Renderer 启用明细（第三人称下核对头/身是否全部启用）。</summary>
        public static string ProbePlayerVisualLayers()
        {
            var p = Player.m_localPlayer;
            if (p == null) return "player=null";
            try
            {
                var layers = new Dictionary<string, int>();
                int nodes = 0;
                CountLayers(p.transform, layers, ref nodes);
                var sb = new StringBuilder();
                sb.Append("nodes=").Append(nodes);
                var keys = new List<string>(layers.Keys);
                keys.Sort();
                for (int i = 0; i < keys.Count; i++)
                    sb.Append(" |L(").Append(keys[i]).Append(")=").Append(layers[keys[i]]);
                var rens = p.GetComponentsInChildren<Renderer>(true);
                int on = 0;
                for (int i = 0; i < rens.Length; i++)
                {
                    if (rens[i] == null) continue;
                    if (rens[i].enabled) on++;
                }
                sb.Append(" |ren=").Append(on).Append('/').Append(rens.Length)
                  .Append(" allOn=").Append(on == rens.Length ? 1 : 0);
                int shown = 0;
                for (int i = 0; i < rens.Length && shown < 24; i++)
                {
                    var r = rens[i];
                    if (r == null) continue;
                    sb.Append(" |R:").Append(r.gameObject.name).Append(':').Append(r.enabled ? 1 : 0)
                      .Append(':').Append(LayerMask.LayerToName(r.gameObject.layer));
                    shown++;
                }
                return sb.ToString();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] probe layers failed: " + e.Message);
                return "layersFailed=" + e.Message;
            }
        }

        private static void CountLayers(Transform t, Dictionary<string, int> layers, ref int nodes)
        {
            if (t == null) return;
            nodes++;
            string ln = LayerMask.LayerToName(t.gameObject.layer);
            int v;
            layers.TryGetValue(ln, out v);
            layers[ln] = v + 1;
            for (int i = 0; i < t.childCount; i++) CountLayers(t.GetChild(i), layers, ref nodes);
        }

        private void RefreshActiveViewNow()
        {
            if (_state.Mode == SheetMode.Character && _appearanceView != null)
            {
                _appearanceView.RefreshLeftCommon();
            }
            switch (_state.ActiveCharTab)
            {
                case CharTab.Appearance:
                    if (_appearanceView != null) _appearanceView.RefreshAppearance();
                    break;
                case CharTab.Skills:
                    CraftingTabBoneView.RefreshSkillsView();
                    break;
                default:
                    if (_statsView != null) _statsView.Refresh();
                    break;
            }
        }

        private RectTransform ActiveViewRect()
        {
            switch (_state.ActiveCharTab)
            {
                case CharTab.Appearance: return _viewAppearance;
                case CharTab.Skills: return _viewSkills;
                default: return _viewAttributes;
            }
        }

        // ---------- M4 切片 A 过渡文案（后续切片收编入 Localization.cs 时替换为 L.T key） ----------

        private static string ModeLabelCraft()
        {
            return L.UseEnglish ? "Crafting" : "工艺合成";
        }

        private static string ModeLabelCharacter()
        {
            return L.UseEnglish ? "Character" : "角色";
        }

        private static string CharTabLabel(CharTab tab)
        {
            switch (tab)
            {
                // M6-02 魂骨收口：原「外观」页签重命名为「魂骨」（内部枚举 CharTab.Appearance 保留，避免大面积改名）
                case CharTab.Appearance: return L.UseEnglish ? "Bones" : "魂骨";
                case CharTab.Skills: return L.UseEnglish ? "Skills" : "技能";
                default: return L.UseEnglish ? "Attributes" : "属性";
            }
        }
    }

    // 槽格点击适配器：IPointerClickHandler + eventData.dragging 守卫（拖拽收尾的抬起绝不当作点击）
    public sealed class SkillSlotClick : MonoBehaviour, IPointerClickHandler
    {
        public int SlotIndex;
        public Action<int, bool> Clicked;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (Clicked != null) Clicked(SlotIndex, eventData != null && eventData.dragging);
        }
    }

    // 角色面板左侧常驻区金色 ↑ 角标组件：ProbeBadgeInfo 的唯一真源（保持 badgeActive=/badgeText= 输出不变）
    public sealed class CharSheetBadge : MonoBehaviour
    {
        public Text Label;

        public bool BadgeActive
        {
            get { return gameObject.activeSelf; }
        }

        public string BadgeText
        {
            get { return Label != null ? Label.text : ""; }
        }
    }

    // ================================================================================================
    // Harmony 补丁：只挂接到已反射核实的 InventoryGui 真实成员（见 E:\tools\m3-notes\ui-and-reflection.md §2.5）
    // ================================================================================================

    // 每次打开背包（SetupCrafting = UpdateCraftingPanel(true) 入口）后挂载/复位 IA 甲界面
    [HarmonyPatch(typeof(InventoryGui), "SetupCrafting")]
    public static class PatchInventorySetupCrafting
    {
        static void Postfix(InventoryGui __instance)
        {
            try
            {
                if (DouluoPlugin.CfgShowCharSheet != null && !DouluoPlugin.CfgShowCharSheet.Value)
                {
                    // 配置关闭：Mod 界面整体不出现，原版界面完全不受影响
                    if (CraftingTabHost.Instance != null) CraftingTabHost.Instance.DisableModTabs();
                    return;
                }
                CraftingTabHost.EnsureHost(__instance);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] SetupCrafting postfix failed: " + e.Message);
            }
        }
    }

    // Character 模式激活时：阻止原版覆写配方与页签 interactable，并确保 m_crafting 不意外复活；
    // Craft 模式完全放行原版刷新（M4 切片 A）
    [HarmonyPatch(typeof(InventoryGui), "UpdateCraftingPanel")]
    public static class PatchInventoryUpdateCraftingPanel
    {
        static bool Prefix()
        {
            try
            {
                var host = CraftingTabHost.Instance;
                if (host == null || !host.IsCharacterModeActive) return true;
                host.EnsureCraftingHidden();
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] UpdateCraftingPanel prefix failed: " + e.Message);
                return true;
            }
        }
    }

    // 点回原版「制作」：角色模式下先恢复原版容器与状态，原版方法随后自行重绘
    [HarmonyPatch(typeof(InventoryGui), "OnTabCraftPressed")]
    public static class PatchInventoryOnTabCraftPressed
    {
        static void Prefix()
        {
            try
            {
                var host = CraftingTabHost.Instance;
                if (host != null) host.OnVanillaTabPressed(CraftingTab.Craft);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] OnTabCraftPressed prefix failed: " + e.Message);
            }
        }
    }

    // 点回原版「升级」：同上
    [HarmonyPatch(typeof(InventoryGui), "OnTabUpgradePressed")]
    public static class PatchInventoryOnTabUpgradePressed
    {
        static void Prefix()
        {
            try
            {
                var host = CraftingTabHost.Instance;
                if (host != null) host.OnVanillaTabPressed(CraftingTab.Upgrade);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] OnTabUpgradePressed prefix failed: " + e.Message);
            }
        }
    }

    // Character 模式激活时：原版 Update() 的 UpdateRecipe / UpdateRepair 路径可能每帧重新点亮 m_craftButton 等
    // 9 件容器或复活 m_crafting，逐帧兜底（视觉与点击永不复活）
    [HarmonyPatch(typeof(InventoryGui), "Update")]
    public static class PatchInventoryUpdate
    {
        static void Postfix()
        {
            try
            {
                var host = CraftingTabHost.Instance;
                if (host != null && host.IsCharacterModeActive) host.EnsureCraftingHidden();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] InventoryGui.Update postfix failed: " + e.Message);
            }
        }
    }

    // 背包关闭时立即释放 3D 预览相机与 RenderTexture（零显存泄漏）
    [HarmonyPatch(typeof(InventoryGui), "Hide")]
    public static class PatchInventoryHide
    {
        static void Postfix()
        {
            try
            {
                var host = CraftingTabHost.Instance;
                if (host != null) host.OnInventoryHidden();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] InventoryGui.Hide postfix failed: " + e.Message);
            }
        }
    }
}
