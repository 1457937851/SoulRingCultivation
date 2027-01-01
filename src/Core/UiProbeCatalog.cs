using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // UI 结构探针波（dd_uiprobe）B1：**目录纯数据层**。
    //
    // 职责边界：本文件只回答「有哪些面板键」「每个面板有哪些元素键」「这个族按真源展开几格」，
    // 零状态 / 零 IO / 零本地化读 / **零异常拦截**（新文件不在 Gate b 的异常拦截基线里 ⇒ limit 0/0），
    // 也不引用任何引擎程序集（Core 项目硬约束）。
    //
    // 与 UiProbeRules 的分工：目录 = 数据 + 查表（键归一 / 族解析 / 基数真源）；
    // UiProbeRules = 判定与行拼装（absent / verdict / sortRel / 三种行）。
    //
    // 数字口径（波 1 规格 §2.4/§2.5 + 波 2 规格 §2/§2.3 + 片 5b-1/5b-2 + 片 5c 实测重算 + 成长路线 B4 增量）：
    //   · 面板键 21 个 = 12 实模态 + 1 历史别名 + 4 辅助子画布（skillforge 2 + growth 2）+ 3 非模态（hud/charsheet/shieldbar）；
    //   · 元素键 = **215 总条目** = **158 固定条目** + **57 族**（波 1 46 条 = 31 固定 + 15 族；
    //     波 2 增量 193 条 = 138 固定（含裁决 A-1 补键 `forge.toggle.offpayload.add`）+ 55 族；
    //     片 5b-1/5b-2 再 +2 固定 + 2 族（`forge.split{i}` / `forge.metarow{i}` 运行族）；
    //     数值配置批 b 再 +9 运行族（积分平衡页：`skilllibadmin.page{i}` + balance 八族，全 Deferred 运行族）；
    //     批 C P3a（2026-12-11 单档化）−2 族（`forge.tier{i}` 撤三档 + `forge.split{i}` 撤主动/被动页签））；
    //     批 C P3b（19 编辑器归位）−46 固定（13 假功能 35 + 改判组 11）− 23 族（20 运行族 + 3 常量族）；
    //     成长路线 B4（2026-12-23）：+19 固定（growth 5 + picker 11 + warn 2 + charsheet.entry.growth 1）+ 6 族（2 常量 + 4 运行族）；
    //     成长路线 B7 · T4/N11（2026-12-23）：+13 固定（保存到预设浮层 growth.presetpick 6 行 + 6 清除 + 取消，全 FeatureGated））；
    //     forge-audit（2026-12-27）：+4 固定（admin.tab.audit / admin.audit.shared / admin.audit.approve /
    //     admin.audit.reject）+ 1 运行族（admin.audit.row））；
    //   · `FixedKeyCount()` = 222（218 + forge-audit 4；新族一律 Deferred ⇒ 不计入）；
    //     `IndexedFamilyCount()` = 47（46 + forge-audit 1）、
    //     `FamilySpecCount()` = 57（56 + forge-audit 1）；
    //   · 离线可寻址键展开 = 358（222 + 136 常量族展开）；
    //   · census 的 expect（默认配置，**只算 Presence=Always 子集**）= hud 22 / charsheet 69 /
    //     animbrowser 45 / soundbrowser 45 + skillforge 32 / admin 20 / prestuning 11 / phantomchoice 6 /
    //     prespicker 21 / skilllibadmin 9 / awaken 5 / presexport 4 / alert 1 / growth 23（upgradealert 随 alert）。
    // 以上数字均有 tests/UiProbeRulesTests 互锁；改目录必同批重算（禁只改注释）。
    // ============================================================================================
    public enum UiProbeCategory
    {
        /// <summary>有 Button + 有 onClick 监听（链路 A）。</summary>
        RealButton,

        /// <summary>有 Button + 有 onClick，选中态表达**逐键登记**（规格 §3.3-1）。</summary>
        RealTab,

        /// <summary>NativeSlot 槽位（点击走 Slot.Button.onClick）。</summary>
        RealSlot,

        /// <summary>Button 存在且 interactable=true，但零 onClick（只承载 tooltip/hover）。</summary>
        DecorativeButton,

        /// <summary>Button 存在、interactable=false 且 raycastTarget=false（比装饰按钮更「死」）。</summary>
        DeadSlot,

        /// <summary>无 Button，输入走热键/自绘（HUD 全族 + 容器型 expect=rect_only 变体）。</summary>
        BareKeyArea,

        /// <summary>无 Button，命中靠手写屏幕矩形判定（F6/F7 调试窗）。</summary>
        ManualHit,

        /// <summary>有 Button 但点击走 IPointerClickHandler（onClick 计数为 0 是预期）。</summary>
        PointerClickSlot,
    }

    /// <summary>
    /// 元素条目存在性分类（波 2 规格 §2.3 / §2.2；与「类别」「判据」正交）。
    /// <para>
    /// census 的 <c>expect</c> 与面板行 <c>els=</c> **只统计 <see cref="Always"/> 子集**；
    /// <see cref="FeatureGated"/> 与 <see cref="RuntimeFamily"/> 一律不进 expect（结构性空缺，
    /// 检出靠 <c>els</c> 全量行 + <c>el</c> 单点）。
    /// </para>
    /// </summary>
    public enum UiProbePresence
    {
        /// <summary>恒存在（面板建好即应存在；缺 = 真异常）。</summary>
        Always,

        /// <summary>功能/区段门控（区段未启用时缺 = 合法缺失，见 UiProbeRules.ResolveElementAbsent）。</summary>
        FeatureGated,

        /// <summary>运行时族（基数由宿主报数 <c>ProbeFamilyCount</c> 供给；目录 Count 恒 0，禁写死）。</summary>
        RuntimeFamily,
    }

    /// <summary>族基数类别（波 2 规格 §2.2 三类判据；<see cref="UiProbeCatalog.FamilyCountKind"/> 的取值面）。</summary>
    public enum UiProbeCountKind
    {
        /// <summary>常量族：基数 = 目录 <c>Count</c>（真源在宿主常量/数组长度，<c>CountFrom</c> 点名）。</summary>
        Constant,

        /// <summary>cfg 驱动族（波 1 三族）：基数 = 运行时 <c>configuredMax</c>。</summary>
        CfgDriven,

        /// <summary>运行时族：基数 = 宿主报数（未建 ⇒ 0），<c>hostCount &lt; 0</c> ⇒ 0。</summary>
        Runtime,
    }

    /// <summary>面板类型（输出 <c>kind=</c> 字段的取值面，规格 §1.3）。</summary>
    public enum UiProbePanelKind
    {
        /// <summary>入 UiModalStack 的独立模态窗（11 个）。</summary>
        Modal,

        /// <summary>自建 Canvas 但非模态、不入栈（hud）。</summary>
        Embedded,

        /// <summary>香草子树内嵌（charsheet 挂 InventoryGui、shieldbar 挂原版血条父节点）。</summary>
        Nested,

        /// <summary>工坊的辅助子画布（预览带 / 下拉浮层），随父面板开关，无独立 ModalId。</summary>
        Subcanvas,

        /// <summary>历史别名键（upgradealert → alert，不入栈、仅溯源）。</summary>
        Alias,
    }

    /// <summary>层序期望的来源类别（规格 §2.4 / §4.5）。</summary>
    public enum UiProbeSortMode
    {
        /// <summary>经 <see cref="PhantomChoiceSorting.Raise"/> 反算（margin/fallback 逐面板登记）。</summary>
        Raise,

        /// <summary>绝对值（hud 400 / animbrowser 480 / soundbrowser 481），与原版背包层序无关，不判关系。</summary>
        Absolute,

        /// <summary>无自建 Canvas，层序继承香草子树（charsheet / shieldbar）⇒ sort=inherited。</summary>
        Inherited,

        /// <summary>不适用（别名键，层序随目标键）。</summary>
        None,
    }

    /// <summary>面板目录条目（17 条；16 宿主 + 1 别名）。纯数据，宿主只读。</summary>
    public sealed class UiProbePanelSpec
    {
        public UiProbePanelSpec(string key, UiProbePanelKind kind, string modalId, string host, string aliasKey,
                                UiProbeSortMode sortMode, int sortMargin, int sortFallback, int sortAbsolute,
                                bool hasCfg)
        {
            Key = key;
            Kind = kind;
            ModalId = modalId;
            Host = host;
            AliasKey = aliasKey;
            SortMode = sortMode;
            SortMargin = sortMargin;
            SortFallback = sortFallback;
            SortAbsolute = sortAbsolute;
            HasCfg = hasCfg;
        }

        /// <summary>面板键（目录真键，输出 <c>panel=</c> 用它）。</summary>
        public string Key { get; }

        /// <summary>面板类型。</summary>
        public UiProbePanelKind Kind { get; }

        /// <summary>对应 <see cref="UiModalIds"/> 常量名（非模态/子画布/别名之外的 12 条均有值）。</summary>
        public string ModalId { get; }

        /// <summary>宿主类名（B2 接线面，本文件不解析）。</summary>
        public string Host { get; }

        /// <summary>别名目标键（非别名恒 null；<c>upgradealert</c> → <c>alert</c>）。</summary>
        public string AliasKey { get; }

        /// <summary>层序期望来源类别。</summary>
        public UiProbeSortMode SortMode { get; }

        /// <summary>Raise 的 margin（<see cref="UiProbeSortMode.Raise"/> 时有效）。</summary>
        public int SortMargin { get; }

        /// <summary>Raise 的 fallback（<see cref="UiProbeSortMode.Raise"/> 时有效）。</summary>
        public int SortFallback { get; }

        /// <summary>绝对值层序（<see cref="UiProbeSortMode.Absolute"/> 时有效）。</summary>
        public int SortAbsolute { get; }

        /// <summary>是否有配置开关（charsheet→CfgShowCharSheet、hud→CfgHud；其余 false ⇒ cfg=na）。</summary>
        public bool HasCfg { get; }
    }

    /// <summary>
    /// 元素目录条目。族条目用 <c>{i}</c> 占位（如 <c>appearance.bonecard{i}.strip</c>），
    /// 展开形由 <see cref="UiProbeCatalog.TryParseElementKey"/> 解析（族名 = 去掉占位符的键形）。
    /// </summary>
    public sealed class UiProbeElementSpec
    {
        /// <summary>族占位符（固定键不含它）。</summary>
        public const string IndexPlaceholder = "{i}";

        public UiProbeElementSpec(string key, string panel, UiProbeCategory category, string chains, string expect,
                                 string countFrom, int count, bool cfgDriven, int indexBase, bool deferred, string src,
                                 UiProbePresence presence = UiProbePresence.Always, string featureSection = null)
        {
            Key = key;
            Panel = panel;
            Category = category;
            Chains = chains;
            Expect = expect;
            CountFrom = countFrom;
            Count = count;
            CfgDriven = cfgDriven;
            IndexBase = indexBase;
            Deferred = deferred;
            Src = src;
            Presence = presence;
            FeatureSection = featureSection;

            int at = key == null ? -1 : key.IndexOf(IndexPlaceholder, StringComparison.Ordinal);
            IsFamily = at >= 0;
            if (IsFamily)
            {
                Prefix = key.Substring(0, at);
                Suffix = key.Substring(at + IndexPlaceholder.Length);
                Family = Prefix + Suffix;
            }
            else
            {
                Prefix = key ?? string.Empty;
                Suffix = string.Empty;
                Family = null;
            }
        }

        /// <summary>目录全键形（族含 <c>{i}</c>）。</summary>
        public string Key { get; }

        /// <summary>所属面板键（附录 B 的 panel 归属列）。</summary>
        public string Panel { get; }

        /// <summary>八类别之一。</summary>
        public UiProbeCategory Category { get; }

        /// <summary>源码登记的点击链路掩码（A / B+C / D / none）。</summary>
        public string Chains { get; }

        /// <summary>判据 token（enabled / enabled_gated / tab_selected / tab_selected_inverse / always_enabled / …）。</summary>
        public string Expect { get; }

        /// <summary>族基数真源名（非族恒 null）。</summary>
        public string CountFrom { get; }

        /// <summary>默认配置下的展开基数（非族恒 1）。</summary>
        public int Count { get; }

        /// <summary>基数是否由运行时配置驱动（真源 = 最大魂环数）。</summary>
        public bool CfgDriven { get; }

        /// <summary>族索引基（1 基 ↔ 节点 1 基；0 基族见规格 §2.5 索引基表）。</summary>
        public int IndexBase { get; }

        /// <summary>是否为规格单列的 5 个「索引族」（不计入 95 固定 key）。</summary>
        public bool Deferred { get; }

        /// <summary>宿主创建点 <c>file:line</c>（编译期常量，B6 的 src 锚锁校验它确实含创建语句）。</summary>
        public string Src { get; }

        /// <summary>是否族条目。</summary>
        public bool IsFamily { get; }

        /// <summary>族名（去占位符的键形，如 <c>hud.slot</c>）；非族 null。</summary>
        public string Family { get; }

        /// <summary>占位符前的字面前缀；非族 = 整个键。</summary>
        public string Prefix { get; }

        /// <summary>占位符后的字面后缀（可为空串）。</summary>
        public string Suffix { get; }

        /// <summary>存在性分类（波 2 §2.3）；波 1 的 46 条一律 <see cref="UiProbePresence.Always"/>。</summary>
        public UiProbePresence Presence { get; }

        /// <summary>
        /// 所属区段 id（宿主 <c>ProbeFeatureOff(section)</c> 的入参，波 2 §6.3）。
        /// <see cref="UiProbePresence.FeatureGated"/> 条目必填；<see cref="UiProbePresence.Always"/> 条目一般为 null，
        /// 例外 = awaken 视图门控键（<c>reroll</c>/<c>result</c>，字段恒存故归 Always，但视图不符时 act=0 需
        /// <c>cond=feature_off</c> 证据 —— 规格 §2.4-8 MAJ-2）。
        /// </summary>
        public string FeatureSection { get; }
    }

    /// <summary>面板/元素目录 + 键解析 + 族基数真源（纯数据 / 纯函数）。</summary>
    public static class UiProbeCatalog
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ============================================================================================
        // 一、判据 token 常量（目录数据与 ResolveVerdict 共用的字面真源，禁散落手写）
        // ============================================================================================

        public const string ExpectStructOnly = "struct_only";
        public const string ExpectConditionalVisible = "conditional_visible";
        public const string ExpectRectOnly = "rect_only";
        public const string ExpectAlwaysEnabled = "always_enabled";
        public const string ExpectTabSelected = "tab_selected";
        public const string ExpectTabSelectedInverse = "tab_selected_inverse";
        public const string ExpectEnabled = "enabled";
        public const string ExpectEnabledGated = "enabled_gated";
        public const string ExpectZeroListener = "zero_listener";
        public const string ExpectDead = "dead";
        public const string ExpectClickHandler = "click_handler";
        public const string ExpectHitRect = "hit_rect";

        /// <summary>
        /// 第 13 个判据 token（波 2 §6.1）：<c>interactable</c> **双向都不判**（禁用是合法业务态），
        /// 仍判 <c>act</c>/<c>chains</c>/<c>gate</c>；元素行 <c>interactable=</c> 照出原始值。
        /// 白名单 = 17 条目（12 固定 + 5 族；规格 §6.1 原 13 条目＝10 固定 + 3 族，2026-12-16 夜间批扩入
        /// 外观页 13 键 [appearance.fuseall + appearance.bonecard{i}.strip + appearance.bonecard{i}.fuse] 与 forge.addpayload）。
        /// 新增四条都是「可见态业务置灰」而不是「被条件隐藏」：空骨位/无可融合更优/部位锁/背包满、
        /// 被动无效果块/empower 单槽/上限 8 块 ⇒ interactable 双向不判（证据conditionalHidden 语义不借用于此，见夜间批报告）。
        /// </summary>
        public const string ExpectEnabledConditional = "enabled_conditional";

        // ============================================================================================
        // 二、族基数真源名（族条目的 CountFrom 取值面；B6/测试用它做「真源名有效」锁）
        // ============================================================================================

        /// <summary>HUD 技能槽 / 技能页换位槽 / 魂环槽（配置驱动，默认 <see cref="SkillSlotRules.DefaultMaxSlots"/>）。</summary>
        public const string CountFromMaxSlots = "SkillSlotRules.MaxSlots";

        /// <summary>魂环槽（= 最大魂环数，运行时与 MaxSlots 同源）。</summary>
        public const string CountFromMaxRings = "RingArchiveRules.MaxRings";

        /// <summary>技能页换位槽（= MaxSlots）。</summary>
        public const string CountFromSkillSlotCount = "SkillSlotSwapState.SlotCount";

        /// <summary>六格快捷栏 = 食物 3 + 箭矢 3（编译期常量）。</summary>
        public const string CountFromQuickbarTotal = "FoodQuickbarRules.TotalSlotCount";

        /// <summary>食物槽 3（编译期常量）。</summary>
        public const string CountFromFoodSlots = "FoodQuickbarRules.FoodSlotCount";

        /// <summary>箭矢槽 3（编译期常量）。</summary>
        public const string CountFromArrowSlots = "FoodQuickbarRules.ArrowSlotCount";

        /// <summary>骨卡 6（编译期常量）。</summary>
        public const string CountFromBoneSlots = "BoneCompareRules.MaxBoneSlots";

        /// <summary>装备七槽（宿主循环基数，见 <see cref="EquipSlotCount"/>）。</summary>
        public const string CountFromEquipSlots = "UiProbeCatalog.EquipSlotCount";

        /// <summary>属性页三个明细页签（宿主 <c>for (int i = 0; i &lt; 3; i++)</c>）。</summary>
        public const string CountFromDetailTabs = "UiProbeCatalog.StatsDetailTabCount";

        /// <summary>F6 类别条 13（<c>CatNames.Length</c>）。</summary>
        public const string CountFromAnimCategories = "AnimBrowser.CatNames.Length";

        /// <summary>F6 网格 28（<c>Cols * Rows</c>）。</summary>
        public const string CountFromAnimGrid = "AnimBrowser.Cols*Rows";

        /// <summary>F7 类别条 13（<c>CatNames.Length</c>）。</summary>
        public const string CountFromSoundCategories = "SoundBrowser.CatNames.Length";

        /// <summary>F7 网格 28（<c>PerPage</c>）。</summary>
        public const string CountFromSoundGrid = "SoundBrowser.PerPage";

        /// <summary>工坊分类条 9（8 类 + 「全部」；<c>SkillForgeCategoryLabels.All.Length + 1</c>）。</summary>
        public const string CountFromForgeCategories = "SkillForgeCategoryLabels.All.Length+1";

        // 批 C P3a（2026-12-11 单档化）：档位族常量（原 CountFromForgeTiers）随 forge.tier{i} 族一并退役——
        // 三档切换器已经不存在，再留一个「档位 3」的常量只会诱导后来人把族加回来。

        /// <summary>环境维度 4（<c>SkillForgeEnvironmentDims.All.Count</c>）。</summary>
        public const string CountFromForgeEnvDims = "SkillForgeEditing.SkillForgeEnvironmentDims.All.Count";

        /// <summary>打断源 6（<c>InterruptSourceOptions()</c>；<c>interrupt.on</c>/<c>.still</c> 共用）。</summary>
        public const string CountFromInterruptSources = "SkillForgeEditing.InterruptSourceOptions()";

        /// <summary>资源选择器类别槽 16（含 3 个空槽；<c>PresentationResourcePicker.CategorySlotCount</c>）。</summary>
        public const string CountFromPrespickerCatSlots = "PresentationResourcePicker.CategorySlotCount";

        /// <summary>技能库治理过滤 chip 5（<c>SkillLibraryAdminPanel.FilterChips.Length</c>；S4 新增「内置」档）。</summary>
        public const string CountFromSkilllibChips = "SkillLibraryAdminPanel.FilterChips.Length";

        /// <summary>觉醒奖池卡 3（<c>AwakenRerollRules.AwakenPoolSpecs.Cards.Length</c>）。</summary>
        public const string CountFromAwakenCards = "AwakenRerollRules.AwakenPoolSpecs.Cards.Length";

        /// <summary>成长路线槽数 9（<c>GrowthRouteRules.SlotCount</c>，编译期常量；growth.slot{i} / growth.slot{i}.pick 共用）。</summary>
        public const string CountFromGrowthSlots = "GrowthRouteRules.SlotCount";

        // ============================================================================================
        // 三、编译期基数常量（真源在宿主；Core 侧登记一份供目录展开，禁在判据文本里写死）
        // ============================================================================================

        /// <summary>装备七槽（<c>CraftingTabEquipmentView.cs:93</c> 循环基数，编译期常量）。</summary>
        public const int EquipSlotCount = 7;

        /// <summary>属性页三个明细页签（<c>CraftingTabStatsView.cs:146</c>）。</summary>
        public const int StatsDetailTabCount = 3;

        /// <summary>F6 类别条数（<c>AnimBrowser.cs:45</c> 的 <c>CatNames.Length</c>）。</summary>
        public const int AnimCategoryCount = 13;

        /// <summary>F6 网格格数（<c>AnimBrowser.cs:40</c> 的 <c>Cols * Rows</c>）。</summary>
        public const int AnimGridCount = 28;

        /// <summary>F7 类别条数（<c>SoundBrowser.cs:39</c>）。</summary>
        public const int SoundCategoryCount = 13;

        /// <summary>F7 网格格数（<c>SoundBrowser.cs:36-37</c> 的 <c>PerPage</c>）。</summary>
        public const int SoundGridCount = 28;

        /// <summary>工坊分类条 9（<c>SkillForgePanel.cs:283</c> 的 <c>for (int i = 0; i &lt; 9; i++)</c>，0 = 「全部」）。</summary>
        public const int ForgeCategoryCount = 9;

        /// <summary>工坊档位 3（<c>SkillForgeCatalog.cs:29</c> 的 <c>TierCount</c>）。</summary>
        public const int ForgeTierCount = 3;

        /// <summary>环境维度 4（<c>SkillForgeEditing.cs:2715</c> 的 <c>SkillForgeEnvironmentDims.All</c>）。</summary>
        public const int ForgeEnvDimCount = 4;

        /// <summary>打断源 6（<c>SkillForgeEditing.cs:3430</c> 的 <c>InterruptSourceOptions()</c>）。</summary>
        public const int InterruptSourceCount = 6;

        /// <summary>资源选择器类别槽 16（<c>PresentationResourcePicker.cs</c> 的 <c>CategorySlotCount</c>，含 3 空槽）。</summary>
        public const int PrespickerCategorySlotCount = 16;

        /// <summary>技能库治理过滤 chip 5（<c>SkillLibraryAdminPanel.cs</c> 的 <c>FilterChips.Length</c>）。</summary>
        public const int SkilllibChipCount = 4;

        /// <summary>觉醒奖池卡 3（<c>AwakenRerollRules.cs:245</c> 的 <c>AwakenPoolSpecs.Cards</c>）。</summary>
        public const int AwakenCardCount = 3;

        // ============================================================================================
        // 四、面板目录（18 键 / 17 宿主；规格 §2.4 逐行转录 + 单 C3 精调面板增行）
        // ============================================================================================

        private static readonly UiProbePanelSpec[] PanelTable =
        {
            //                                                  key                    kind                    modalId                             host                          aliasKey  sortMode                       margin fallback abs  cfg
            new UiProbePanelSpec("awaken",              UiProbePanelKind.Modal,     "AwakenPanel",            "AwakenPanel",                null,     UiProbeSortMode.Raise,          50,    501, 0,   false),
            new UiProbePanelSpec("alert",               UiProbePanelKind.Modal,     "AlertModal",             "AlertModal",                 null,     UiProbeSortMode.Raise,          60,    570, 0,   false),
            new UiProbePanelSpec("upgradealert",        UiProbePanelKind.Alias,     "UpgradeAlertModal",      "AlertModal",                 "alert",  UiProbeSortMode.None,           60,    570, 0,   false),
            new UiProbePanelSpec("animbrowser",         UiProbePanelKind.Modal,     "AnimBrowser",            "AnimBrowser",                null,     UiProbeSortMode.Absolute,       0,     0,   480, false),
            new UiProbePanelSpec("soundbrowser",        UiProbePanelKind.Modal,     "SoundBrowser",           "SoundBrowser",               null,     UiProbeSortMode.Absolute,       0,     0,   481, false),
            new UiProbePanelSpec("phantomchoice",       UiProbePanelKind.Modal,     "PhantomChoice",          "PhantomChoicePanel",         null,     UiProbeSortMode.Raise,          50,    560, 0,   false),
            new UiProbePanelSpec("skillforge",          UiProbePanelKind.Modal,     "SkillForge",             "SkillForgePanel",            null,     UiProbeSortMode.Raise,          50,    560, 0,   false),
            new UiProbePanelSpec("skillforge.preview",  UiProbePanelKind.Subcanvas, null,                              "SkillForgePanel",            null,     UiProbeSortMode.Raise,          80,    590, 0,   false),
            new UiProbePanelSpec("skillforge.dropdown", UiProbePanelKind.Subcanvas, null,                              "SkillForgePanel",            null,     UiProbeSortMode.Raise,          90,    600, 0,   false),
            new UiProbePanelSpec("prespicker",          UiProbePanelKind.Modal,     "PresentationPicker",     "PresentationResourcePicker", null,     UiProbeSortMode.Raise,          60,    570, 0,   false),
            new UiProbePanelSpec("prestuning",          UiProbePanelKind.Modal,     "PresentationTuning",     "PresentationTuningPanel",    null,     UiProbeSortMode.Raise,          50,    560, 0,   false),
            new UiProbePanelSpec("presexport",          UiProbePanelKind.Modal,     "PresentationExport",     "PresentationExportPanel",    null,     UiProbeSortMode.Raise,          70,    580, 0,   false),
            new UiProbePanelSpec("skilllibadmin",       UiProbePanelKind.Modal,     "SkillLibraryAdmin",      "SkillLibraryAdminPanel",     null,     UiProbeSortMode.Raise,          50,    560, 0,   false),
            new UiProbePanelSpec("admin",               UiProbePanelKind.Modal,     "AdminPanel",             "AdminPanel",                 null,     UiProbeSortMode.Raise,          50,    560, 0,   false),
            // 单 C3：精调面板（TunePanel）——层序口径与 awaken 同族（读 InventoryGui 真实层序 Raise，
            // 未就绪回退 501），故 fallback/margin 照 awaken 登记；元素键本轮未入目录（零元素条目）⇒
            // census expect 恒 0、els 恒空，面板行只报 present/built/shown/sort。
            new UiProbePanelSpec("tune",                UiProbePanelKind.Modal,     "TunePanel",              "TunePanel",                  null,     UiProbeSortMode.Raise,          50,    501, 0,   false),
            // 成长路线 B4（2026-12-23）：主面板 growth（Modal）+ 两块层内浮层子画布 growth.picker / growth.warn。
            new UiProbePanelSpec("growth",              UiProbePanelKind.Modal,     "GrowthRoute",            "GrowthRoutePanel",           null,     UiProbeSortMode.Raise,          50,    560, 0,   false),
            new UiProbePanelSpec("growth.picker",       UiProbePanelKind.Subcanvas, null,                      "GrowthRoutePanel",           null,     UiProbeSortMode.Raise,          80,    590, 0,   false),
            new UiProbePanelSpec("growth.warn",         UiProbePanelKind.Subcanvas, null,                      "GrowthRoutePanel",           null,     UiProbeSortMode.Raise,          90,    600, 0,   false),
            new UiProbePanelSpec("hud",                 UiProbePanelKind.Embedded,  null,                              "DouluoHud",                  null,     UiProbeSortMode.Absolute,       0,     0,   400, true),
            new UiProbePanelSpec("charsheet",           UiProbePanelKind.Nested,    null,                              "CraftingTabHost",            null,     UiProbeSortMode.Inherited,      0,     0,   0,   true),
            new UiProbePanelSpec("shieldbar",           UiProbePanelKind.Nested,    null,                              "ShieldBarOverlay",           null,     UiProbeSortMode.Inherited,      0,     0,   0,   false),
        };

        // ============================================================================================
        // 五、元素目录（波 1 的 46 条 + 波 2 的 193 条 = 239 条；波 1 规格 §2.5 / 附录 B + 波 2 规格 §2.4 逐行转录）
        // ============================================================================================

        private static readonly UiProbeElementSpec[] ElementTable = BuildElements();

        private static UiProbeElementSpec[] BuildElements()
        {
            var list = new List<UiProbeElementSpec>(64);

            // ---------------- A 区 hud（22 固定：7 非索引 + slot 9 + quick 6） ----------------
            AddFamily(list, "hud.slot{i}", "hud", UiProbeCategory.BareKeyArea, "none", ExpectStructOnly,
                      CountFromMaxSlots, SkillSlotRules.DefaultMaxSlots, true, 1, false, "src/DouluoHud.cs:263");
            AddFamily(list, "hud.quick{i}", "hud", UiProbeCategory.BareKeyArea, "none", ExpectStructOnly,
                      CountFromQuickbarTotal, FoodQuickbarRules.TotalSlotCount, false, 1, false, "src/HudQuickbarView.cs:65");
            AddFixed(list, "hud.badge", "hud", UiProbeCategory.BareKeyArea, "none", ExpectStructOnly, "src/DouluoHud.cs:332");
            AddFixed(list, "hud.status", "hud", UiProbeCategory.BareKeyArea, "none", ExpectStructOnly, "src/DouluoHud.cs:345");
            AddFixed(list, "hud.hint", "hud", UiProbeCategory.BareKeyArea, "none", ExpectConditionalVisible, "src/DouluoHud.cs:353");
            AddFixed(list, "hud.channel", "hud", UiProbeCategory.BareKeyArea, "none", ExpectConditionalVisible, "src/DouluoHud.cs:149");
            AddFixed(list, "hud.absorb", "hud", UiProbeCategory.BareKeyArea, "none", ExpectConditionalVisible, "src/DouluoHud.cs:168");
            AddFixed(list, "hud.xp", "hud", UiProbeCategory.BareKeyArea, "none", ExpectStructOnly, "src/DouluoHud.cs:205");
            AddFixed(list, "hud.spirit", "hud", UiProbeCategory.BareKeyArea, "none", ExpectStructOnly, "src/DouluoHud.cs:434");

            // ---------------- B 区 charsheet 生命周期（14 固定） ----------------
            AddFixed(list, "charsheet.panel", "charsheet", UiProbeCategory.BareKeyArea, "none", ExpectRectOnly, "src/CraftingTabHost.cs:594");
            AddFixed(list, "charsheet.entry", "charsheet", UiProbeCategory.RealTab, "A", ExpectAlwaysEnabled, "src/CraftingTabHost.cs:468");
            AddFixed(list, "charsheet.mode.craft", "charsheet", UiProbeCategory.RealTab, "A", ExpectTabSelected, "src/CraftingTabHost.cs:599");
            AddFixed(list, "charsheet.mode.char", "charsheet", UiProbeCategory.RealTab, "A", ExpectTabSelected, "src/CraftingTabHost.cs:606");
            AddFixed(list, "charsheet.tab.appearance", "charsheet", UiProbeCategory.RealTab, "A", ExpectTabSelected, "src/CraftingTabHost.cs:615");
            AddFixed(list, "charsheet.tab.skills", "charsheet", UiProbeCategory.RealTab, "A", ExpectTabSelected, "src/CraftingTabHost.cs:630");
            AddFixed(list, "charsheet.tab.attributes", "charsheet", UiProbeCategory.RealTab, "A", ExpectTabSelected, "src/CraftingTabHost.cs:636");
            AddFixed(list, "charsheet.entry.forge", "charsheet", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:285");
            AddFixed(list, "charsheet.entry.tuning", "charsheet", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:74");
            AddFixed(list, "charsheet.entry.admin", "charsheet", UiProbeCategory.RealButton, "A", ExpectEnabledGated, "src/AdminPanel.cs:254");
            AddFixed(list, "charsheet.gear", "charsheet", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PhantomChoicePanel.cs:68");
            AddFixed(list, "charsheet.view.appearance", "charsheet", UiProbeCategory.BareKeyArea, "none", ExpectRectOnly, "src/CraftingTabHost.cs:660");
            AddFixed(list, "charsheet.view.skills", "charsheet", UiProbeCategory.BareKeyArea, "none", ExpectRectOnly, "src/CraftingTabHost.cs:662");
            AddFixed(list, "charsheet.view.attributes", "charsheet", UiProbeCategory.BareKeyArea, "none", ExpectRectOnly, "src/CraftingTabHost.cs:664");

            // ---------------- C 区 外观页（29 固定：2 非索引 + ringslot 9 + bonecard 3×6） ----------------
            AddFixed(list, "appearance.summary", "charsheet", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/CraftingTabAppearanceView.cs:179");
            // 夜间批（2026-12-16，探针债停手项 ①）：外观页 13 键（本固定 + 下方 bonecard strip/fuse 两族各 6）
            // 在可见态也会因业务条件置灰（空骨位/无可融合更优/部位锁/背包满 ⇒ interactable=false，act=1 无隐藏证据）
            // ⇒ 判据转 enabled_conditional（interactable 双向都不判；act/chains/gate 照判）。
            AddFixed(list, "appearance.fuseall", "charsheet", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/CraftingTabAppearanceView.cs:449");
            AddFamily(list, "appearance.ringslot{i}", "charsheet", UiProbeCategory.DecorativeButton, "none", ExpectZeroListener,
                      CountFromMaxRings, SkillSlotRules.DefaultMaxSlots, true, 1, false, "src/CraftingTabAppearanceView.cs:277");
            AddFamily(list, "appearance.bonecard{i}.badge", "charsheet", UiProbeCategory.DeadSlot, "none", ExpectDead,
                      CountFromBoneSlots, BoneCompareRules.MaxBoneSlots, false, 0, false, "src/CraftingTabAppearanceView.cs:473");
            // 夜间批（2026-12-16）：同 appearance.fuseall —— 每个骨位的【剥离】仅在「有骨 + 无部位锁 + 背包有空位」
            // 时可点（CraftingTabAppearanceView.cs SetActionButtonState(enabled:false)），可见态业务置灰合法。
            // 2026-12-30 第二批（魂骨被动/同源 UI）：同源区/角标插行后锚行重机（179/277/449/473/550/558）。
            AddFamily(list, "appearance.bonecard{i}.strip", "charsheet", UiProbeCategory.RealButton, "A", ExpectEnabledConditional,
                      CountFromBoneSlots, BoneCompareRules.MaxBoneSlots, false, 0, false, "src/CraftingTabAppearanceView.cs:550");
            // 夜间批（2026-12-16）：同 appearance.fuseall —— 【融合最佳】仅在「存在可融合更优魂骨且部位锁结束」时可点。
            AddFamily(list, "appearance.bonecard{i}.fuse", "charsheet", UiProbeCategory.RealButton, "A", ExpectEnabledConditional,
                      CountFromBoneSlots, BoneCompareRules.MaxBoneSlots, false, 0, false, "src/CraftingTabAppearanceView.cs:558");

            // ---------------- D 区 重建式槽位（13 固定 + 1 族） ----------------
            AddFamily(list, "equip.slot{i}", "charsheet", UiProbeCategory.RealSlot, "A", ExpectEnabled,
                      CountFromEquipSlots, EquipSlotCount, false, 0, false, "src/CraftingTabEquipmentView.cs:93");
            AddFamily(list, "food.slot{i}", "charsheet", UiProbeCategory.RealSlot, "A", ExpectEnabled,
                      CountFromFoodSlots, FoodQuickbarRules.FoodSlotCount, false, 1, false, "src/CraftingTabFoodQuickbarView.cs:66");
            AddFamily(list, "arrow.slot{i}", "charsheet", UiProbeCategory.RealSlot, "A", ExpectEnabled,
                      CountFromArrowSlots, FoodQuickbarRules.ArrowSlotCount, false, 1, false, "src/CraftingTabArrowQuickbarView.cs:67");
            AddFamily(list, "stats.detailtab{i}", "charsheet", UiProbeCategory.RealTab, "A", ExpectTabSelected,
                      CountFromDetailTabs, StatsDetailTabCount, false, 0, true, "src/CraftingTabStatsView.cs:164");

            // ---------------- E 区 技能页换位槽（9 固定） ----------------
            AddFamily(list, "skills.slot{i}", "charsheet", UiProbeCategory.PointerClickSlot, "B+C", ExpectClickHandler,
                      CountFromSkillSlotCount, SkillSlotRules.DefaultMaxSlots, true, 0, false, "src/CraftingTabBoneView.cs:155");

            // ---------------- F 区 F6/F7 自写命中窗（8 固定 + 4 族） ----------------
            AddFixed(list, "anim.panel", "animbrowser", UiProbeCategory.ManualHit, "D", ExpectStructOnly, "src/AnimBrowser.cs:79");
            AddFixed(list, "anim.close", "animbrowser", UiProbeCategory.ManualHit, "D", ExpectHitRect, "src/AnimBrowser.cs:143");
            AddFixed(list, "anim.prev", "animbrowser", UiProbeCategory.ManualHit, "D", ExpectHitRect, "src/AnimBrowser.cs:135");
            AddFixed(list, "anim.next", "animbrowser", UiProbeCategory.ManualHit, "D", ExpectHitRect, "src/AnimBrowser.cs:140");
            AddFamily(list, "anim.cat{i}", "animbrowser", UiProbeCategory.ManualHit, "D", ExpectHitRect,
                      CountFromAnimCategories, AnimCategoryCount, false, 0, true, "src/AnimBrowser.cs:111");
            AddFamily(list, "anim.grid{i}", "animbrowser", UiProbeCategory.ManualHit, "D", ExpectHitRect,
                      CountFromAnimGrid, AnimGridCount, false, 0, true, "src/AnimBrowser.cs:125");
            AddFixed(list, "sound.panel", "soundbrowser", UiProbeCategory.ManualHit, "D", ExpectStructOnly, "src/SoundBrowser.cs:67");
            AddFixed(list, "sound.close", "soundbrowser", UiProbeCategory.ManualHit, "D", ExpectHitRect, "src/SoundBrowser.cs:126");
            AddFixed(list, "sound.prev", "soundbrowser", UiProbeCategory.ManualHit, "D", ExpectHitRect, "src/SoundBrowser.cs:118");
            AddFixed(list, "sound.next", "soundbrowser", UiProbeCategory.ManualHit, "D", ExpectHitRect, "src/SoundBrowser.cs:123");
            AddFamily(list, "sound.cat{i}", "soundbrowser", UiProbeCategory.ManualHit, "D", ExpectHitRect,
                      CountFromSoundCategories, SoundCategoryCount, false, 0, true, "src/SoundBrowser.cs:98");
            AddFamily(list, "sound.grid{i}", "soundbrowser", UiProbeCategory.ManualHit, "D", ExpectHitRect,
                      CountFromSoundGrid, SoundGridCount, false, 0, true, "src/SoundBrowser.cs:109");

            // ==================== 波 2 增量（193 条目 = 138 固定 + 55 族；规格 §2.4 + 裁决 A-1/A-2/A-4） ====================
            // 存在性：A=Always / G=FeatureGated（第三参 = 区段 id）/ R=RuntimeFamily（Count=0，基数取宿主报数）。
            // 族：新 55 族一律 Deferred=true（不计入 FixedKeyCount）；全部 0 基；运行族 CountFrom=null。

            // ---------------- G 区 skillforge 固定 87（规格 §2.4-1 + A-1 补 forge.toggle.offpayload.add） ----------------
            AddFixed(list, "forge.backdrop", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:308");
            AddFixed(list, "forge.close", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:319");
            AddFixed(list, "forge.trial", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/SkillForgePanel.cs:504");
            AddFixed(list, "forge.saveas", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:520");
            // 换皮片 2′（2026-12-07，规格 §片 2.1）：「复制为自定义」——恒可点（未选模板只回状态栏人话，与 saveas 同款）。
            AddFixed(list, "forge.copycustom", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:531");
            // 批 C P4（必填禁保存，2026-12-11）：保存按钮改成**条件可点**——interactable = lint 报告 CanSave
            //（= RedCount==0，非恒 true）。两种都是合法业务态 ⇒ 判据转 enabled_conditional（interactable 双向都不判）。
            AddFixed(list, "forge.save", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/SkillForgePanel.cs:539");
            AddFixed(list, "forge.undo", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/SkillForgePanel.cs:554");
            AddFixed(list, "forge.redo", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/SkillForgePanel.cs:562");
            AddFixed(list, "forge.clear", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/SkillForgePanel.cs:571");
            // 夜间批（2026-12-16，探针债停手项 ②）：「＋效果块」按 ForgePanelLayerNav.EffectBlockAddBlockReason
            // 在可见态业务置灰（被动无效果块 / empower 单槽 / 上限 8 块 ⇒ SkillForgePanel.RefreshAddPayloadGate 置 interactable=false，act=1）
            // ⇒ 判据转 enabled_conditional（interactable 双向都不判；act/chains/gate 照判）。
            AddFixed(list, "forge.addpayload", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/SkillForgePanel.cs:579");
            AddFixed(list, "forge.descauto", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:682");
            AddFixed(list, "forge.share.export", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:691");
            AddFixed(list, "forge.share.import", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:700");
            AddFixed(list, "forge.clearconfirm.yes", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/SkillForgePanel.cs:801");
            AddFixed(list, "forge.clearconfirm.no", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/SkillForgePanel.cs:807");
            AddFixed(list, "forge.dropdown.backdrop", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/SkillForgePanel.cs:2481", UiProbePresence.FeatureGated, "dropdown");
            // D-19 阶段1 诊断探针（2026-12-13）：下拉浮层「当前展开中的触发器」载体——OpenEnumDropdown 展开时写入
            // s_dropdownTrigger、CloseDropdown 原子清 null ⇒ 收起态本元素属**合法缺失**（区段 dropdown.trigger）。
            // 暴露的是当时注册的触发器按钮本体（探针按 activeInHierarchy 判 act）；实例身份 / 浮层与 backdrop 开关态 /
            // Close-Open 调用计数、亚帧调用序与时序戳由只读命令 dd_dropdowndiag 单独打印（元素行不承载数字）。
            // src 锚 = meta 行 Select 按钮创建点（与 forge.metarow{i} 等 5 键同锚，已登记 SameSrcSharedGroups）。
            AddFixed(list, "forge.dropdown.trigger", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible,
                     "src/SkillForgePanel.cs:6270", UiProbePresence.FeatureGated, "dropdown.trigger");
            AddFixed(list, "forge.share.backdrop", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/SkillForgePanel.cs:5162");
            AddFixed(list, "forge.share.close", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/SkillForgePanel.cs:5175");
            AddFixed(list, "forge.share.write", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/SkillForgePanel.cs:5191");
            AddFixed(list, "forge.share.copy", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/SkillForgePanel.cs:5202");
            AddFixed(list, "forge.share.paste", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/SkillForgePanel.cs:5218");
            AddFixed(list, "forge.share.importcode", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/SkillForgePanel.cs:5227");
            AddFixed(list, "forge.pick.anim_spec", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:2120", UiProbePresence.FeatureGated, "controlpick");
            AddFixed(list, "forge.pick.sound_key", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:2120", UiProbePresence.FeatureGated, "controlpick");
            AddFixed(list, "forge.animloop.toggle", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:2143", UiProbePresence.FeatureGated, "animloop");
            // 批 C P3c（2026-12-11 撤专家 raw）：**七个固定锚同批退役**——它们全是旧字典编辑器的载体：
            //   `forge.add.payload.{key,value,add}`（效果块「添加任意参数」行）、
            //   `forge.add.dict.{key,value,add}`（瞄准/投送字典「添加行」）、
            //   `forge.payloadscale.kind`（旧效果块「倍率」行）。
            // 宿主方法（BuildAddKeyValueRow / BuildPayloadScaleRow 等）随专家 raw 整簇删除 ⇒ 锚失去创建点。
            // 这不是「隐藏」：撤掉的是**写入未计价键的能力**（工坊可编辑参数面 = 积分计价面，decision-log 总原则），
            // 额外键改成只读摘要（ExtraKeysSummary「保留中只读」）。
            // 片 4a（2026-12-08）：原 "forge.phase.add" 条目已摘除——相位卡改路由到只读摘要后，
            // 编辑器不再建，但 ProbeGroupOpen(PhaseHooks) 仍只看「卡片被选中」= true ⇒ FeatureGated 会判
            // 「应在场」而实际缺件。xUnit 全绿也拦不住这个端内红，故必须整条摘掉（不是隐藏、不是改档）。
            AddFixed(list, "forge.channel.move", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:6270", UiProbePresence.FeatureGated, "channel");
            AddFixed(list, "forge.channel.release", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:6270", UiProbePresence.FeatureGated, "channel");
            AddFixed(list, "forge.empower.on", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:6270", UiProbePresence.FeatureGated, "empower");
            AddFixed(list, "forge.empower.type", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/SkillForgePanel.cs:6270", UiProbePresence.FeatureGated, "empower");
            AddFixed(list, "forge.controldr.on", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:3508", UiProbePresence.FeatureGated, "controldr");
            AddFixed(list, "forge.finisher.on", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:6293", UiProbePresence.FeatureGated, "finisher");
            AddFixed(list, "forge.toggle.on", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:6293", UiProbePresence.FeatureGated, "toggle");
            AddFixed(list, "forge.animloop.fullpreview", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/SkillForgePanel.cs:3765", UiProbePresence.FeatureGated, "animloop.area");
            AddFixed(list, "forge.animloop.clearseg", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/SkillForgePanel.cs:3772", UiProbePresence.FeatureGated, "animloop.area");

            // 片 1b（换皮规格 §8 P0-8）：左栏模板列表分页的两枚页脚按钮。
            // Presence 刻意是 Always：两枚按钮建面板即恒在（**不随页码隐藏、不置灰**——边界夹持为无操作），
            // 否则要造一个「分页区段」给 FeatureGated 用，探针侧会多一层永远算不清的开关语义。
            AddFixed(list, "forge.page.prev", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:392");
            AddFixed(list, "forge.page.next", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillForgePanel.cs:399");
            // R-s2 s2e：拒收门红字行（有拒收才显示 ⇒ FeatureGated + conditional_visible；探针可读 label 文本）。
            AddFixed(list, "forge.library.reject", "skillforge", UiProbeCategory.RealButton, "A", ExpectConditionalVisible,
                     "src/SkillForgePanel.cs:420", UiProbePresence.FeatureGated, "libraryreject");

            // ---------------- H 区 skillforge 族 42（规格 §2.4-2；A-4 单轴 {i}） ----------------
            AddFamily(list, "forge.cat{i}", "skillforge", UiProbeCategory.RealTab, "A", ExpectTabSelected,
                      CountFromForgeCategories, 9, false, 0, true, "src/SkillForgePanel.cs:362", UiProbePresence.Always, null);
            // 批 C P3a：forge.tier{i} 族退役（撤三档；运行族计数 81→79 的两族之一）
            AddFamily(list, "forge.template{i}", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:1526", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "forge.card{i}.select", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:1853", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "forge.card{i}.remove", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:1881", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "forge.card{i}.movel", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabledConditional,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:1920", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "forge.card{i}.mover", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabledConditional,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:1931", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "forge.ctlcycle{i}", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:2166", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "forge.ctlselect{i}", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabledConditional,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:2176", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "forge.dropdown.option{i}", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:2626", UiProbePresence.RuntimeFamily, null);
            // 批 C P3c：锚从旧编辑器（BuildPayloadEditor 的 kindRow，已删）改指**现役唯一**种类行创建点
            //（BuildEffectKindRow 的 "KindBtn" 行；族容器 s_payloadKindBtns 也在那里 Add）。
            AddFamily(list, "forge.payload{i}.kind", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:6716", UiProbePresence.RuntimeFamily, null);
            // 批 C P3a：forge.split{i} 族退役（撤顶部主动/被动页签，type 归基础卡单入口）
            // meta 行动作按钮族随参数面板重建
            AddFamily(list, "forge.metarow{i}", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:6270", UiProbePresence.RuntimeFamily, null);
            // 批 C P3c（撤专家 raw）：六个运行族随旧字典编辑器整簇退役——
            //   forge.payload.param{i} / .del（效果块「已有参数行」+删键）、forge.dict{i} / .del（瞄准/投送字典行）、
            //   forge.hybrid{i} / .del（lifetime 双控件混合行）。
            // 它们的族容器已无任何 Add 点（宿主方法删除）⇒ 留条目就是「恒 0 基数的假族」，与诚实闸门相反。
            AddFamily(list, "forge.phase{i}", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:3322", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "forge.phase{i}.del", "skillforge", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/SkillForgePanel.cs:3386", UiProbePresence.RuntimeFamily, null);

            // ---------------- I 区 admin 固定 16 + 族 5（规格 §2.4-3；世界档案页签 admin.tab.worlds 为第 16 固定条） ----------------
            // forge-audit §4.6：审核页签 +4 固定（tab.audit / shared / approve / reject）+1 运行族（audit.row）⇒ 固定 20 + 族 6。
            AddFixed(list, "admin.backdrop", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AdminPanel.cs:1182");
            AddFixed(list, "admin.close", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AdminPanel.cs:1193");
            AddFixed(list, "admin.tab.ops", "admin", UiProbeCategory.RealTab, "A", ExpectAlwaysEnabled, "src/AdminPanel.cs:1206");
            AddFixed(list, "admin.tab.templates", "admin", UiProbeCategory.RealTab, "A", ExpectAlwaysEnabled, "src/AdminPanel.cs:1214");
            AddFixed(list, "admin.tab.worlds", "admin", UiProbeCategory.RealTab, "A", ExpectAlwaysEnabled, "src/AdminPanel.cs:1222");
            AddFixed(list, "admin.confirm.yes", "admin", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/AdminPanel.cs:1296");
            AddFixed(list, "admin.confirm.no", "admin", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/AdminPanel.cs:1305");
            AddFixed(list, "admin.switchsoul", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AdminPanel.cs:1379");
            AddFixed(list, "admin.addring", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AdminPanel.cs:1401");
            AddFixed(list, "admin.chip.auto", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AdminPanel.cs:1413");
            AddFixed(list, "admin.chip.active", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AdminPanel.cs:1421");
            AddFixed(list, "admin.chip.passive", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AdminPanel.cs:1429");
            AddFixed(list, "admin.learn", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AdminPanel.cs:1437");
            AddFixed(list, "admin.learnbyname", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AdminPanel.cs:1448");
            AddFixed(list, "admin.clearall", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AdminPanel.cs:1476");
            AddFixed(list, "admin.grantxp", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AdminPanel.cs:1460");
            AddFamily(list, "admin.player{i}", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/AdminPanel.cs:1085", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "admin.soul{i}", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/AdminPanel.cs:1085", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "admin.skill{i}", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/AdminPanel.cs:1085", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "admin.template{i}", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/AdminPanel.cs:1085", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "admin.template{i}.right", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/AdminPanel.cs:1125", UiProbePresence.RuntimeFamily, null);
            AddFixed(list, "admin.tab.audit", "admin", UiProbeCategory.RealTab, "A", ExpectAlwaysEnabled, "src/AdminPanel.cs:1230");
            // forge-audit §4.6：勾选框/通过/拒绝在「无选中 / 已审视图只读」下可见但按业务态置灰 ⇒ enabled_conditional。
            AddFixed(list, "admin.audit.shared", "admin", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/AdminPanelAuditTab.cs:251");
            AddFixed(list, "admin.audit.approve", "admin", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/AdminPanelAuditTab.cs:261");
            AddFixed(list, "admin.audit.reject", "admin", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/AdminPanelAuditTab.cs:271");
            AddFamily(list, "admin.audit.row{i}", "admin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/AdminPanelAuditTab.cs:533", UiProbePresence.RuntimeFamily, null);

            // ---------------- J 区 prestuning 固定 11 + 族 1（规格 §2.4-4） ----------------
            AddFixed(list, "prestuning.backdrop", "prestuning", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:178");
            AddFixed(list, "prestuning.export", "prestuning", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:199");
            AddFixed(list, "prestuning.close", "prestuning", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:208");
            AddFixed(list, "prestuning.anim.pick", "prestuning", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:241");
            AddFixed(list, "prestuning.anim.preview", "prestuning", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:248");
            AddFixed(list, "prestuning.sound.pick", "prestuning", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:261");
            AddFixed(list, "prestuning.sound.preview", "prestuning", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:268");
            AddFixed(list, "prestuning.vfx.pick", "prestuning", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:296");
            AddFixed(list, "prestuning.vfx.preview", "prestuning", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:303");
            AddFixed(list, "prestuning.save", "prestuning", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:333");
            AddFixed(list, "prestuning.delete", "prestuning", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationTuningPanel.cs:344");
            AddFamily(list, "prestuning.skill{i}", "prestuning", UiProbeCategory.RealButton, "A", ExpectAlwaysEnabled,
                      null, 0, false, 0, true, "src/PresentationTuningPanel.cs:499", UiProbePresence.RuntimeFamily, null);

            // ---------------- K 区 phantomchoice 固定 6 + 族 2（规格 §2.4-5） ----------------
            AddFixed(list, "phantomchoice.backdrop", "phantomchoice", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PhantomChoicePanel.cs:88");
            AddFixed(list, "phantomchoice.showtune", "phantomchoice", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PhantomChoicePanel.cs:116");
            AddFixed(list, "phantomchoice.reset", "phantomchoice", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PhantomChoicePanel.cs:140");
            AddFixed(list, "phantomchoice.save", "phantomchoice", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PhantomChoicePanel.cs:148");
            AddFixed(list, "phantomchoice.tunereset", "phantomchoice", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PhantomChoicePanel.cs:288");
            AddFixed(list, "phantomchoice.hidetune", "phantomchoice", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PhantomChoicePanel.cs:295");
            AddFamily(list, "phantomchoice.snd{i}", "phantomchoice", UiProbeCategory.RealTab, "A", ExpectTabSelected,
                      null, 0, false, 0, true, "src/PhantomChoicePanel.cs:613", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "phantomchoice.pose{i}", "phantomchoice", UiProbeCategory.RealTab, "A", ExpectTabSelected,
                      null, 0, false, 0, true, "src/PhantomChoicePanel.cs:613", UiProbePresence.RuntimeFamily, null);

            // ---------------- L 区 prespicker 固定 5 + 族 2（规格 §2.4-6） ----------------
            AddFixed(list, "prespicker.backdrop", "prespicker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationResourcePicker.cs:141");
            AddFixed(list, "prespicker.close", "prespicker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationResourcePicker.cs:152");
            AddFixed(list, "prespicker.confirm", "prespicker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationResourcePicker.cs:236");
            AddFixed(list, "prespicker.none", "prespicker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationResourcePicker.cs:248");
            AddFixed(list, "prespicker.cancel", "prespicker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationResourcePicker.cs:257");
            AddFamily(list, "prespicker.cat{i}", "prespicker", UiProbeCategory.RealTab, "A", ExpectTabSelected,
                      CountFromPrespickerCatSlots, 16, false, 0, true, "src/PresentationResourcePicker.cs:178", UiProbePresence.Always, null);
            AddFamily(list, "prespicker.row{i}", "prespicker", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/PresentationResourcePicker.cs:415", UiProbePresence.RuntimeFamily, null);

            // ---------------- M 区 skilllibadmin 固定 5 + 族 2（规格 §2.4-7） ----------------
            AddFixed(list, "skilllibadmin.entry", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillLibraryAdminPanel.cs:76", UiProbePresence.FeatureGated, "entry");
            AddFixed(list, "skilllibadmin.backdrop", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillLibraryAdminPanel.cs:338");
            AddFixed(list, "skilllibadmin.close", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/SkillLibraryAdminPanel.cs:353");
            AddFixed(list, "skilllibadmin.toggle", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/SkillLibraryAdminPanel.cs:445");
            AddFixed(list, "skilllibadmin.remove", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/SkillLibraryAdminPanel.cs:455");
            AddFamily(list, "skilllibadmin.chip{i}", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      CountFromSkilllibChips, 5, false, 0, true, "src/SkillLibraryAdminPanel.cs:398", UiProbePresence.Always, null);
            AddFamily(list, "skilllibadmin.row{i}", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/SkillLibraryAdminPanel.cs:678", UiProbePresence.RuntimeFamily, null);

            // ---------------- M 区增量（数值配置批 b · spec §19 四 / §20 E7+E11）：积分平衡页 9 族 ----------------
            // 全部 RuntimeFamily（目录 Count 恒 0、基数取宿主 ProbeFamilyCount）⇒ 不动 FixedKeyCount / census expect；
            // 为什么不做常量族：行数真源在 Core（SkillIntegralBalanceRules.LimitRows/QuotaRows/DenominatorRows），
            // 目录再写一份数字就是第二真源（分母键随词表变，写死必漂移）。
            // 为什么每格拆「减/加」两族：一行两个真按钮，共用一族会让 els 行指不清到底哪个按钮。
            AddFamily(list, "skilllibadmin.page{i}", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/SkillLibraryAdminPanel.cs:373", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "skilllibadmin.balance.preset{i}", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/IntegralBalanceView.cs:136", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "skilllibadmin.balance.limit{i}", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/IntegralBalanceView.cs:165", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "skilllibadmin.balance.limitup{i}", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/IntegralBalanceView.cs:166", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "skilllibadmin.balance.quota{i}", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/IntegralBalanceView.cs:202", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "skilllibadmin.balance.quotaup{i}", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/IntegralBalanceView.cs:203", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "skilllibadmin.balance.group{i}", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/IntegralBalanceView.cs:237", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "skilllibadmin.balance.denom{i}", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/IntegralBalanceView.cs:272", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "skilllibadmin.balance.denomup{i}", "skilllibadmin", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/IntegralBalanceView.cs:273", UiProbePresence.RuntimeFamily, null);

            // ---------------- N 区 awaken 固定 5 + 族 1（规格 §2.4-8） ----------------
            AddFixed(list, "awaken.close", "awaken", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AwakenPanel.cs:138");
            AddFixed(list, "awaken.reroll", "awaken", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/AwakenPanel.cs:354", UiProbePresence.Always, "awakened");
            AddFixed(list, "awaken.result", "awaken", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AwakenPanel.cs:400", UiProbePresence.Always, "result");
            AddFixed(list, "awaken.confirm.yes", "awaken", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/AwakenPanel.cs:441");
            AddFixed(list, "awaken.confirm.no", "awaken", UiProbeCategory.RealButton, "A", ExpectConditionalVisible, "src/AwakenPanel.cs:450");
            AddFamily(list, "awaken.card{i}", "awaken", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      CountFromAwakenCards, 3, false, 0, true, "src/AwakenPanel.cs:313", UiProbePresence.FeatureGated, "not_awakened");

            // ---------------- O 区 presexport 固定 4（规格 §2.4-9） ----------------
            AddFixed(list, "presexport.backdrop", "presexport", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationExportPanel.cs:143");
            AddFixed(list, "presexport.close", "presexport", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationExportPanel.cs:154");
            AddFixed(list, "presexport.write", "presexport", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationExportPanel.cs:191");
            AddFixed(list, "presexport.cancel", "presexport", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/PresentationExportPanel.cs:203");

            // ---------------- P 区 alert 固定 1（规格 §2.4-9） ----------------
            AddFixed(list, "alert.close", "alert", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/AlertModal.cs:162");

            // ---------------- Q 区 growth（成长路线 B4，2026-12-23）：固定 19 + 族 6（4 运行族） ----------------
            // 主面板 growth：5 固定（title 矩形 / close / save / savepreset / toast）+ 2 常量族（槽行 9 / 选技钮 9）
            // + 2 运行族（清除钮 / 预设钮，基数由宿主 ProbeFamilyCount 报）；入口按钮 charsheet.entry.growth 归 charsheet。
            AddFixed(list, "charsheet.entry.growth", "charsheet", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:373");
            AddFixed(list, "growth.title", "growth", UiProbeCategory.BareKeyArea, "none", ExpectRectOnly, "src/GrowthRoutePanel.cs:589");
            AddFixed(list, "growth.close", "growth", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:577");
            AddFixed(list, "growth.save", "growth", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/GrowthRoutePanel.cs:585");
            AddFixed(list, "growth.savepreset", "growth", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/GrowthRoutePanel.cs:581");
            AddFixed(list, "growth.toast", "growth", UiProbeCategory.BareKeyArea, "none", ExpectStructOnly, "src/GrowthRoutePanel.cs:606");
            AddFamily(list, "growth.slot{i}", "growth", UiProbeCategory.BareKeyArea, "none", ExpectStructOnly,
                      CountFromGrowthSlots, GrowthRouteRules.SlotCount, false, 1, true, "src/GrowthRoutePanel.cs:649");
            AddFamily(list, "growth.slot{i}.pick", "growth", UiProbeCategory.RealButton, "A", ExpectEnabledConditional,
                      CountFromGrowthSlots, GrowthRouteRules.SlotCount, false, 1, true, "src/GrowthRoutePanel.cs:701");
            AddFamily(list, "growth.slot{i}.clear", "growth", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/GrowthRoutePanel.cs:705", UiProbePresence.RuntimeFamily, null);
            AddFamily(list, "growth.preset{i}", "growth", UiProbeCategory.RealButton, "A", ExpectEnabledConditional,
                      null, 0, false, 0, true, "src/GrowthRoutePanel.cs:1623", UiProbePresence.RuntimeFamily, null);
            // 选技层 growth.picker（子画布；全部条目不参与 census expect，浮层未开 = feature_off / overlay_closed）
            AddFixed(list, "growth.picker.searchbox", "growth.picker", UiProbeCategory.BareKeyArea, "none", ExpectStructOnly, "src/GrowthRoutePanel.cs:780", UiProbePresence.FeatureGated, "picker");
            AddFixed(list, "growth.picker.onlypickable", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:787", UiProbePresence.FeatureGated, "picker");
            AddFixed(list, "growth.picker.tab.official", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:775", UiProbePresence.FeatureGated, "picker");
            AddFixed(list, "growth.picker.tab.custom", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:777", UiProbePresence.FeatureGated, "picker");
            AddFixed(list, "growth.picker.filter.all", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:790", UiProbePresence.FeatureGated, "picker");
            AddFixed(list, "growth.picker.filter.active", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:792", UiProbePresence.FeatureGated, "picker");
            AddFixed(list, "growth.picker.filter.passive", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:794", UiProbePresence.FeatureGated, "picker");
            AddFixed(list, "growth.picker.collapseall", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:797", UiProbePresence.FeatureGated, "picker");
            AddFixed(list, "growth.picker.expandall", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:800", UiProbePresence.FeatureGated, "picker");
            AddFixed(list, "growth.picker.cancel", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:853", UiProbePresence.FeatureGated, "picker");
            AddFixed(list, "growth.picker.confirm", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:856", UiProbePresence.FeatureGated, "picker");
            AddFamily(list, "growth.picker.row{i}", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabledConditional,
                      null, 0, false, 0, true, "src/GrowthRoutePanel.cs:2315", UiProbePresence.RuntimeFamily, "picker");
            AddFamily(list, "growth.picker.tier{i}", "growth.picker", UiProbeCategory.RealButton, "A", ExpectEnabled,
                      null, 0, false, 0, true, "src/GrowthRoutePanel.cs:2238", UiProbePresence.RuntimeFamily, "picker");
            // 年份不匹配弹窗 growth.warn（子画布）
            AddFixed(list, "growth.warn.cancel", "growth.warn", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:980", UiProbePresence.FeatureGated, "warn");
            AddFixed(list, "growth.warn.confirm", "growth.warn", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:983", UiProbePresence.FeatureGated, "warn");
            // 保存到预设浮层 growth.presetpick（B7 · T4/N11，2026-12-23）：13 交互件 = 6 行钮 + 6 清除钮 + 取消。
            // 挂在 growth 面板（层内浮层，同宿主同画布，不另开子画布面板键）；全 FeatureGated + section=presetpick ⇒ 不进 census expect。
            // 行钮只读时置灰 ⇒ enabled_conditional；清除钮空位/只读时 SetActive(false) ⇒ conditionalHidden 证据（preset_clear_hidden，见 ConsoleCommands
            // ComputeConditionalHiddenPanel + GrowthRoutePanel.ProbePresetPickClearHidden，与 RefreshPresetPicker 的 show 同谓词）。
            // 同一 for 循环语句建 6 个行钮 / 6 个清除钮 ⇒ 共锚两行，登记 SameSrcSharedGroups（UiProbeWiringLockTests）。
            AddFixed(list, "growth.presetpick.row1", "growth", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/GrowthRoutePanel.cs:1767", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.row2", "growth", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/GrowthRoutePanel.cs:1767", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.row3", "growth", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/GrowthRoutePanel.cs:1767", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.row4", "growth", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/GrowthRoutePanel.cs:1767", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.row5", "growth", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/GrowthRoutePanel.cs:1767", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.row6", "growth", UiProbeCategory.RealButton, "A", ExpectEnabledConditional, "src/GrowthRoutePanel.cs:1767", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.clear1", "growth", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:1775", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.clear2", "growth", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:1775", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.clear3", "growth", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:1775", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.clear4", "growth", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:1775", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.clear5", "growth", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:1775", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.clear6", "growth", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:1775", UiProbePresence.FeatureGated, "presetpick");
            AddFixed(list, "growth.presetpick.cancel", "growth", UiProbeCategory.RealButton, "A", ExpectEnabled, "src/GrowthRoutePanel.cs:1785", UiProbePresence.FeatureGated, "presetpick");

            return list.ToArray();
        }

        private static void AddFixed(List<UiProbeElementSpec> list, string key, string panel, UiProbeCategory category,
                                     string chains, string expect, string src)
        {
            list.Add(new UiProbeElementSpec(key, panel, category, chains, expect, null, 1, false, 0, false, src));
        }

        private static void AddFixed(List<UiProbeElementSpec> list, string key, string panel, UiProbeCategory category,
                                     string chains, string expect, string src, UiProbePresence presence,
                                     string featureSection)
        {
            list.Add(new UiProbeElementSpec(key, panel, category, chains, expect, null, 1, false, 0, false, src,
                                            presence, featureSection));
        }

        private static void AddFamily(List<UiProbeElementSpec> list, string key, string panel, UiProbeCategory category,
                                      string chains, string expect, string countFrom, int count, bool cfgDriven,
                                      int indexBase, bool deferred, string src)
        {
            list.Add(new UiProbeElementSpec(key, panel, category, chains, expect, countFrom, count, cfgDriven, indexBase, deferred, src));
        }

        /// <summary>
        /// 族条目（波 2 扩展形）：<paramref name="countFrom"/> 为 null ⇔ <see cref="UiProbePresence.RuntimeFamily"/>
        /// （基数真源 = 宿主 <c>ProbeFamilyCount</c>，目录 <paramref name="count"/> 恒 0，规格 §6.4 X-1 禁写死）。
        /// </summary>
        private static void AddFamily(List<UiProbeElementSpec> list, string key, string panel, UiProbeCategory category,
                                      string chains, string expect, string countFrom, int count, bool cfgDriven,
                                      int indexBase, bool deferred, string src, UiProbePresence presence,
                                      string featureSection)
        {
            list.Add(new UiProbeElementSpec(key, panel, category, chains, expect, countFrom, count, cfgDriven, indexBase,
                                            deferred, src, presence, featureSection));
        }

        // ============================================================================================
        // 六、目录查询
        // ============================================================================================

        /// <summary>21 条面板目录（17 宿主 + 1 别名 + 3 子画布），顺序即 panels 子命令的输出顺序。</summary>
        public static IList<UiProbePanelSpec> Panels { get { return PanelTable; } }

        /// <summary>全部元素目录条目（含族占位符）。波 2 广度 = 193 条（138 固定 + 55 族）。</summary>
        public static IList<UiProbeElementSpec> Elements { get { return ElementTable; } }

        /// <summary>按**目录真键**查面板（别名不解析；未命中 null）。用于输出 panel= 与 alias=。</summary>
        public static UiProbePanelSpec FindPanel(string rawKey)
        {
            if (rawKey == null) return null;
            string key = rawKey.Trim();
            if (key.Length == 0) return null;
            for (int i = 0; i < PanelTable.Length; i++)
            {
                if (string.Equals(PanelTable[i].Key, key, StringComparison.Ordinal)) return PanelTable[i];
            }
            return null;
        }

        /// <summary>
        /// 面板键归一（规格 §6.2）：序数精确匹配目录；别名键解析到目标键（<c>upgradealert</c> → <c>alert</c>）；
        /// 未命中 ⇒ null（宿主判 <c>bad_panel</c>）。只 Trim 首尾，内部空格不归一。
        /// </summary>
        public static string NormalizePanelKey(string raw)
        {
            UiProbePanelSpec spec = FindPanel(raw);
            if (spec == null) return null;
            return spec.AliasKey ?? spec.Key;
        }

        /// <summary>
        /// 该面板的元素目录条目（族保留 <c>{i}</c> 形）。子画布 / shieldbar / 其余 10 键恒空
        /// （规格 §2.4 落点块：面板级 17 键，元素级只有 hud/charsheet/animbrowser/soundbrowser）。
        /// </summary>
        public static IList<UiProbeElementSpec> ElementsOf(string panelKey)
        {
            var result = new List<UiProbeElementSpec>();
            string key = NormalizePanelKey(panelKey);
            if (key == null) return result;
            for (int i = 0; i < ElementTable.Length; i++)
            {
                if (string.Equals(ElementTable[i].Panel, key, StringComparison.Ordinal)) result.Add(ElementTable[i]);
            }
            return result;
        }

        /// <summary>
        /// 元素键解析（规格 §6.2）：<c>hud.slot3</c> → family=<c>hud.slot</c> / index=3 / indexed=true。
        /// <para>
        /// 返回 false 的三种情形（宿主判 <c>bad_el</c>，**不是** <c>family_overflow</c>）：键不在目录；
        /// 族名未知；索引段为空 / 含非数字（负数 <c>-1</c> 归此类）。
        /// </para>
        /// <para>族**越界**要运行时基数，由 <see cref="IsFamilyIndexInRange"/> 判（宿主映射 <c>family_overflow</c>）。</para>
        /// </summary>
        public static bool TryParseElementKey(string raw, out string family, out int index, out bool indexed)
        {
            family = null;
            index = 0;
            indexed = false;
            if (string.IsNullOrEmpty(raw)) return false;

            // 固定键：序数精确
            for (int i = 0; i < ElementTable.Length; i++)
            {
                UiProbeElementSpec spec = ElementTable[i];
                if (spec.IsFamily) continue;
                if (string.Equals(spec.Key, raw, StringComparison.Ordinal)) return true;
            }

            // 族：前缀 + 纯数字索引段 + 后缀
            for (int i = 0; i < ElementTable.Length; i++)
            {
                UiProbeElementSpec spec = ElementTable[i];
                if (!spec.IsFamily) continue;
                string prefix = spec.Prefix;
                string suffix = spec.Suffix;
                if (raw.Length <= prefix.Length + suffix.Length) continue;
                if (!raw.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (!raw.EndsWith(suffix, StringComparison.Ordinal)) continue;
                string digits = raw.Substring(prefix.Length, raw.Length - prefix.Length - suffix.Length);
                if (!IsAllDigits(digits)) continue;
                int parsed;
                if (!int.TryParse(digits, NumberStyles.None, Inv, out parsed)) continue;
                family = spec.Family;
                index = parsed;
                indexed = true;
                return true;
            }

            return false;
        }

        /// <summary>族名是否在目录（<c>hud.slot</c> 这类去占位符键形）。</summary>
        public static bool IsKnownFamily(string family)
        {
            return FindFamily(family) != null;
        }

        /// <summary>
        /// 族基数（波 1 §3.6 / MIN-12 + 波 2 §2.2 三类）：未知族 ⇒ 0。
        /// 两参形 = 波 1 契约（运行族按「未建」处理 ⇒ 0），保留并委托三参形（<c>hostCount = -1</c>）。
        /// </summary>
        public static int FamilyCount(string family, int configuredMax)
        {
            return FamilyCount(family, configuredMax, -1);
        }

        /// <summary>
        /// 族基数（波 2 三参形，规格 §2.2）：<see cref="UiProbeCountKind.Runtime"/> ⇒ 宿主报数
        /// <paramref name="hostCount"/>（&lt;0 = 未报/未建 ⇒ 0）；<see cref="UiProbeCountKind.CfgDriven"/> ⇒
        /// <paramref name="configuredMax"/>；<see cref="UiProbeCountKind.Constant"/> ⇒ 目录 <see cref="UiProbeElementSpec.Count"/>。
        /// 禁让运行族回落 <c>spec.Count</c>（目录恒 0 ⇒ 静默 0 会把「未接报数」伪装成「未建」）。
        /// </summary>
        public static int FamilyCount(string family, int configuredMax, int hostCount)
        {
            UiProbeElementSpec spec = FindFamily(family);
            if (spec == null) return 0;
            switch (FamilyCountKindOf(spec))
            {
                case UiProbeCountKind.Runtime: return hostCount >= 0 ? hostCount : 0;
                case UiProbeCountKind.CfgDriven: return configuredMax < 0 ? 0 : configuredMax;
                default: return spec.Count;
            }
        }

        /// <summary>族基数类别（波 2 §2.2 三类判据；未知族 ⇒ <see cref="UiProbeCountKind.Constant"/>）。</summary>
        public static UiProbeCountKind FamilyCountKind(string family)
        {
            UiProbeElementSpec spec = FindFamily(family);
            return spec == null ? UiProbeCountKind.Constant : FamilyCountKindOf(spec);
        }

        private static UiProbeCountKind FamilyCountKindOf(UiProbeElementSpec spec)
        {
            if (spec.Presence == UiProbePresence.RuntimeFamily) return UiProbeCountKind.Runtime;
            return spec.CfgDriven ? UiProbeCountKind.CfgDriven : UiProbeCountKind.Constant;
        }

        /// <summary>族索引基（1 基族从 1 起；0 基族从 0 起）；未知族 ⇒ 0。</summary>
        public static int FamilyIndexBase(string family)
        {
            UiProbeElementSpec spec = FindFamily(family);
            return spec == null ? 0 : spec.IndexBase;
        }

        /// <summary>
        /// 族索引是否落在法定范围 <c>[IndexBase, IndexBase + FamilyCount - 1]</c>。
        /// 越界 ⇒ 宿主判 <c>family_overflow</c>（回显 <c>family=… max=…</c>），与 <c>bad_el</c> 语义互斥（规格 §1.4）。
        /// 三参形 = 波 1 契约（运行族按「未建」处理），保留并委托四参形（<c>hostCount = -1</c>）。
        /// </summary>
        public static bool IsFamilyIndexInRange(string family, int index, int configuredMax)
        {
            return IsFamilyIndexInRange(family, index, configuredMax, -1);
        }

        /// <summary>
        /// 族索引越界判据（波 2 四参形，规格 §6.4 MAJ-5）：运行族必须传宿主报数
        /// <paramref name="hostCount"/>（=<c>ProbeFamilyCount(family)</c>），否则运行族 <c>FamilyCount==0</c>
        /// ⇒ 任何下标都被误判 <c>family_overflow</c>。
        /// </summary>
        public static bool IsFamilyIndexInRange(string family, int index, int configuredMax, int hostCount)
        {
            UiProbeElementSpec spec = FindFamily(family);
            if (spec == null) return false;
            int count = FamilyCount(family, configuredMax, hostCount);
            if (count <= 0) return false;
            int min = spec.IndexBase;
            int max = min + count - 1;
            return index >= min && index <= max;
        }

        /// <summary>族的运行时上限（<c>family_overflow</c> 回显 <c>max=</c> 用），两参形委托三参形。</summary>
        public static int FamilyIndexMax(string family, int configuredMax)
        {
            return FamilyIndexMax(family, configuredMax, -1);
        }

        /// <summary>族的运行时上限（波 2 三参形）：<c>IndexBase + FamilyCount(family, max, hostCount) - 1</c>，与越界判据同源。</summary>
        public static int FamilyIndexMax(string family, int configuredMax, int hostCount)
        {
            int count = FamilyCount(family, configuredMax, hostCount);
            if (count <= 0) return 0;
            return FamilyIndexBase(family) + count - 1;
        }

        /// <summary>
        /// 面板的预期元素数（census 的 <c>expect</c> 与面板行的 <c>els</c> 同源同值，规格 §3.5 + 波 2 §2.3）：
        /// <c>Σ{Presence=Always 的固定条目} + Σ{Presence=Always 的常量族按真源展开}</c>。
        /// <para>
        /// G（FeatureGated）与 R（RuntimeFamily）**一律不进 expect**（结构性空缺，检出靠 <c>els</c> 全量行 +
        /// <c>el</c> 单点）——禁把 <c>census found</c> 抄成 expect（那会把假绿烘进基线，§2.3 分类复核义务）。
        /// </para>
        /// 默认配置：hud 22 / charsheet 68 / animbrowser 45 / soundbrowser 45 / skillforge 33 / admin 14 /
        /// prestuning 11 / phantomchoice 6 / prespicker 21 / skilllibadmin 8 / awaken 5 / presexport 4 / alert 1。
        /// </summary>
        public static int ExpectedElementCount(string panelKey, int configuredMax)
        {
            string key = NormalizePanelKey(panelKey);
            if (key == null) return 0;
            int total = 0;
            for (int i = 0; i < ElementTable.Length; i++)
            {
                UiProbeElementSpec spec = ElementTable[i];
                if (!string.Equals(spec.Panel, key, StringComparison.Ordinal)) continue;
                if (spec.Presence != UiProbePresence.Always) continue;
                total += spec.IsFamily ? FamilyCount(spec.Family, configuredMax) : 1;
            }
            return total;
        }

        /// <summary>默认配置（最大魂环数取出厂默认）下的预期元素数。</summary>
        public static int ExpectedElementCountDefault(string panelKey)
        {
            return ExpectedElementCount(panelKey, SkillSlotRules.DefaultMaxSlots);
        }

        /// <summary>
        /// 「固定 key」口径（波 1 §2.5 合计行 + 波 2 §2.1-4）：固定条目各计 1 + **非 Deferred** 族的目录基数之和。
        /// 波 2 = **233** = 31 波 1 固定 + 64 波 1 非 Deferred 族 + 137 波 2 固定 + **1 裁决 A-1 补键**
        /// （`forge.toggle.offpayload.add`）；波 2 的 55 族一律 <c>Deferred=true</c> ⇒ 不计入。
        /// </summary>
        public static int FixedKeyCount()
        {
            int total = 0;
            for (int i = 0; i < ElementTable.Length; i++)
            {
                UiProbeElementSpec spec = ElementTable[i];
                if (!spec.IsFamily) { total += 1; continue; }
                if (spec.Deferred) continue;
                total += spec.Count;
            }
            return total;
        }

        /// <summary>
        /// <c>Deferred</c> 族条数（语义自波 2 起扩写，规格 §2.1-4）：波 1 = 「规格单列的 5 个索引族」，
        /// 波 2 起 = 「不计入 <see cref="FixedKeyCount"/> 的族」 ⇒ **60** = 5 + 波 2 的 55 族
        /// （stats.detailtab / anim.cat / anim.grid / sound.cat / sound.grid + 波 2 全 55 族）。
        /// </summary>
        public static int IndexedFamilyCount()
        {
            int total = 0;
            for (int i = 0; i < ElementTable.Length; i++)
            {
                if (ElementTable[i].IsFamily && ElementTable[i].Deferred) total++;
            }
            return total;
        }

        /// <summary>族条目总数（片 5c 实测 = **72** = 波 1 的 15 + 波 2 的 55 + 片 5b-2 的 2）。</summary>
        public static int FamilySpecCount()
        {
            int total = 0;
            for (int i = 0; i < ElementTable.Length; i++)
            {
                if (ElementTable[i].IsFamily) total++;
            }
            return total;
        }

        private static UiProbeElementSpec FindFamily(string family)
        {
            if (string.IsNullOrEmpty(family)) return null;
            for (int i = 0; i < ElementTable.Length; i++)
            {
                UiProbeElementSpec spec = ElementTable[i];
                if (!spec.IsFamily) continue;
                if (string.Equals(spec.Family, family, StringComparison.Ordinal)) return spec;
            }
            return null;
        }

        private static bool IsAllDigits(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9') return false;
            }
            return true;
        }
    }
}
